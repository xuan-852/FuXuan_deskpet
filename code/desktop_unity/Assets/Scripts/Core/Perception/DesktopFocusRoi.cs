using System;
using System.Threading;
using System.Threading.Tasks;

namespace FuXuanPet.Core.Perception
{
    internal sealed partial class DesktopPerceptionService
    {
        private readonly FocusRoiAuthorization _focusRoi = new FocusRoiAuthorization();

        public bool RequestFocusRoi(DesktopRect requested)
        {
            Request request = Volatile.Read(ref _request);
            WorldStateSnapshot state = Latest;
            if (request == null || !request.Consent || state == null || state.RadarPaused ||
                state.PrivacyProtected || (DateTime.UtcNow - state.TimestampUtc).TotalSeconds > .9 ||
                !Contains(state.Geometry.PhysicalStage, requested)) return false;

            var ticket = _focusRoi.Authorize(requested, state.ForegroundWindow, _clock.Elapsed.TotalSeconds,
                explicitlyAuthorized: true, privacyProtected: false);
            if (ticket == null) return false;
            _ = Task.Run(() => ReadFocusRoi(request, ticket));
            return true;
        }

        public void RevokeFocusRoi() => _focusRoi.Revoke();

        private void ReadFocusRoi(Request request, FocusRoiAuthorization.Ticket ticket)
        {
            if (!_focusRoi.TryTake(ticket, _clock.Elapsed.TotalSeconds, false)) return;
            IntPtr dpi = IntPtr.Zero;
            byte[] raw = null, topDown = null;
            try
            {
                if (Revoked()) return;
                dpi = WindowsDesktopState.UsePhysicalCoordinates();
                var desktop = new WindowsDesktopState();
                DesktopReading before = desktop.ReadDesktop(request.Width, request.Height);
                DesktopRect region = ticket.Region;
                if (!Usable(before, ticket) || !Contains(before.Geometry.PhysicalStage, region) || Revoked()) return;

                if (!WindowOverlay.TryCaptureScreenRegion(region.Left, region.Top, region.Width, region.Height, out raw)) return;
                DesktopReading after = desktop.ReadDesktop(request.Width, request.Height);
                if (!Usable(after, ticket) || !SameView(before, after) || Revoked()) return;

                topDown = ToTopDown(raw, region);
                Mask(topDown, region, before.SelfMasks);
                Mask(topDown, region, after.SelfMasks);
                Array.Clear(raw, 0, raw.Length);

                string result = WinRtFocusOcr.Recognize(topDown, region.Width, region.Height, Revoked);
                if (string.IsNullOrEmpty(result) || Revoked()) return;
                DesktopReading final = desktop.ReadDesktop(request.Width, request.Height);
                if (!Usable(final, ticket) || !SameView(before, final) || Revoked()) return;
                _focusRoi.Complete(ticket, result, _clock.Elapsed.TotalSeconds, privacyProtected: false);
            }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }
            finally
            {
                if (raw != null) Array.Clear(raw, 0, raw.Length);
                if (topDown != null) Array.Clear(topDown, 0, topDown.Length);
                _focusRoi.AbandonUnfinished(ticket);
                WindowsDesktopState.RestoreCoordinates(dpi);
            }

            bool Revoked()
            {
                if (!ReferenceEquals(request, Volatile.Read(ref _request))) return true;
                var current = Volatile.Read(ref _latest)?.Snapshot;
                return current == null || current.ForegroundWindow != ticket.Foreground || current.RadarPaused ||
                    !_focusRoi.IsInFlight(ticket, _clock.Elapsed.TotalSeconds, current.PrivacyProtected);
            }
        }

        private static bool Usable(DesktopReading reading, FocusRoiAuthorization.Ticket ticket) =>
            reading.ForegroundWindow == ticket.Foreground && !reading.PrivacyProtected && !reading.HostPaused;

        private static bool SameView(DesktopReading before, DesktopReading after) =>
            before.Geometry.PhysicalStage.Equals(after.Geometry.PhysicalStage) && before.App?.Title == after.App?.Title;

        private static bool Contains(DesktopRect outer, DesktopRect inner) => inner.Valid &&
            inner.Left >= outer.Left && inner.Top >= outer.Top && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;

        private static byte[] ToTopDown(byte[] raw, DesktopRect region)
        {
            byte[] pixels = new byte[raw.Length];
            int stride = region.Width * 4;
            for (int row = 0; row < region.Height; row++)
                Buffer.BlockCopy(raw, (region.Height - row - 1) * stride, pixels, row * stride, stride);
            return pixels;
        }

        private static void Mask(byte[] pixels, DesktopRect region, DesktopRect[] masks)
        {
            foreach (var mask in masks)
            {
                if (!region.Intersects(mask)) continue;
                int left = Math.Max(0, mask.Left - region.Left), right = Math.Min(region.Width, mask.Right - region.Left);
                int top = Math.Max(0, mask.Top - region.Top), bottom = Math.Min(region.Height, mask.Bottom - region.Top);
                for (int y = top; y < bottom; y++)
                    Array.Clear(pixels, (y * region.Width + left) * 4, (right - left) * 4);
            }
        }
    }
}
