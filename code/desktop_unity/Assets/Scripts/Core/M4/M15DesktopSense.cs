#if UNITY_EDITOR || FX_DAILY
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using FuXuanPet.Core.Perception;

namespace FuXuanPet.Core.M4
{
    // Read only at M14's 4 Hz decision boundary. No hooks, button state or clipboard.
    public sealed class M15DesktopSense : IDisposable
    {
        const int Columns = 64, Rows = 36;
        public const float CellX = 1f / (Columns - 1), CellY = 1f / (Rows - 1);
        readonly Stopwatch clock = Stopwatch.StartNew();
        InputRhythmMeter meter;
        int previousX, previousY;
        uint previousTick;
        double previousTime, pulseTime;
        float pulse, cue;
        bool disposed;
        // The native desktop review can receive input on a second display.
        // Use only a change in last-input time, never a bearing off stage.
        internal bool ActivityOutsideStage { get; set; }
        bool remote;
        double lastChange;

        LifeWindowMotion windowMotion;
        public LifeWindowPulse Window { get; private set; }
        public LifeWindowPulse ContinueWindow(float x, float y, float width, float height) =>
            windowMotion?.Continuation(x,y,width,height) ?? default;
        public bool ContainsWindow(float x, float y, float width, float height) =>
            windowMotion != null && windowMotion.Contains(x,y,width,height);

        public bool ObserveWindows
        {
            get => windowMotion != null;
            set
            {
                if (disposed || value == ObserveWindows) return;
                ClearWindows();
                windowMotion = value ? new LifeWindowMotion() : null;
            }
        }

        void ClearWindows()
        {
            Window = default;
            windowMotion?.Reset();
        }

        public string Status { get; private set; } = "ready";
        // Current coarse cell, never a raw screen position or a cached target.
        public float CueY => Status == "active" ? previousY / (float)(Rows - 1) : .5f;
        public bool IsAway => Status == "away-quiet" || Status == "away-busy";
        public bool IsSuppressed => !IsAway && Status != "active" && Status != "quiet" && Status != "flow";
        public int Samples { get; private set; }
        public int ValidSamples { get; private set; }
        public int Changes { get; private set; }

        public M14Sense Read()
        {
            if (disposed) return Suppress("disposed");
            Samples++;
            if (LifeReview.Empty && !LifeReview.Geometry)
            {
                // No external data or pointer clock in a no-input run.
                ClearWindows();
                Status = "quiet";
                return default;
            }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            IntPtr dpi = IntPtr.Zero;
            try
            {
                dpi = WindowsDesktopState.UsePhysicalCoordinates();
                // Use the existing desktop-wide privacy check, never ReadInput (buttons,
                // clipboard). Keep window metadata and the native title buffer local.
                var desktop = new WindowsDesktopState().ReadDesktop(Columns, Rows, false);
                if (desktop.PrivacyProtected) return Suppress("private");
                if (desktop.HostPaused) return Suppress("paused");
                if (LifeReview.Geometry)
                    return Observe(clock.Elapsed.TotalSeconds,0,0,0,desktop.Geometry,desktop.Windows);
                var bounds = desktop.Geometry.PhysicalStage;
                var input = new LastInput { Size = Marshal.SizeOf<LastInput>() };
                if (!GetLastInputInfo(ref input)) return Suppress("no-input-clock");
                if (!GetCursorPos(out Point cursor)) return Suppress("no-pointer");
                if (!bounds.Contains(cursor.X,cursor.Y))
                {
                    if (!ActivityOutsideStage || !desktop.VirtualDesktop.Contains(cursor.X,cursor.Y))
                        return Suppress("unavailable");
                    return ObserveAway(clock.Elapsed.TotalSeconds,input.Ticks);
                }
                int x = (cursor.X - bounds.Left) * Columns / bounds.Width;
                int y = (cursor.Y - bounds.Top) * Rows / bounds.Height;
                return Observe(clock.Elapsed.TotalSeconds, input.Ticks, x, y, desktop.Geometry, desktop.Windows);
            }
            catch (Exception error) when (error is DllNotFoundException || error is EntryPointNotFoundException ||
                error is System.ComponentModel.Win32Exception || error is InvalidOperationException ||
                error is UnauthorizedAccessException)
            {
                return Suppress("unavailable");
            }
            finally { WindowsDesktopState.RestoreCoordinates(dpi); }
#else
            return Suppress("unavailable");
#endif
        }

        M14Sense ObserveAway(double now, uint tick)
        {
            // A transition between monitors never creates a synthetic sweep.
            ClearWindows();
            meter = null;
            pulse = cue = 0;
            ValidSamples++;
            if (!remote || now < previousTime || now - previousTime > 1)
                lastChange = now;
            else if (previousTick != tick)
            {
                Changes++;
                lastChange = now;
            }
            remote = true;
            previousTick = tick;
            previousTime = now;
            bool busy = now - lastChange < 2;
            Status = busy ? "away-busy" : "away-quiet";
            return new M14Sense(busy,0,0);
        }

        M14Sense Observe(double now, uint tick, int x, int y, DesktopGeometry geometry, VisibleDesktopWindow[] windows)
        {
            remote = false;
            ValidSamples++;
            // Do not connect two observations across a pause, lost focus or sleep.
            bool continuous = meter != null && now >= previousTime && now - previousTime <= 1;
            if (!continuous)
            {
                ClearWindows();
                meter = new InputRhythmMeter();
                pulse = cue = 0;
            }
            if (windowMotion != null) Window = windowMotion.Sample(geometry, windows);
            bool changed = continuous && tick != previousTick;
            if (changed) Changes++;
            // RhythmMeter's movement threshold is 3 units. Feed it cells only.
            var rhythm = meter.Update(now, x * 3, y * 3, false, tick, 0);
            int distance = Math.Max(Math.Abs(x - previousX), Math.Abs(y - previousY));
            previousX = x; previousY = y; previousTick = tick; previousTime = now;
            if (rhythm.InFlow)
            {
                pulse = cue = 0;
                Status = "flow";
                return new M14Sense(true, 0, 0);
            }

            // A timestamp alone is never a gaze target. Let a recent motion decay
            // instead of repeatedly promoting a parked cursor to a new event.
            if (changed && distance > 0)
            {
                cue = 1f - 2f * x / (Columns - 1);
                pulse = Math.Min(1f, distance / 10f);
                pulseTime = now;
            }
            float strength = pulse * Math.Max(0f, 1f - (float)(now - pulseTime) / 1.25f);
            Status = strength > 0 ? "active" : "quiet";
            return new M14Sense(false, strength > 0 ? cue : 0, strength);
        }

        M14Sense Suppress(string reason)
        {
            ClearWindows();
            remote = false;
            Status = reason;
            meter = null;
            previousX = previousY = 0;
            previousTick = 0;
            previousTime = pulseTime = 0;
            pulse = cue = 0;
            return new M14Sense(true, 0, 0);
        }

        public void Dispose()
        {
            ObserveWindows = false;
            disposed = true;
            clock.Stop();
            Suppress("disposed");
        }

#if UNITY_EDITOR
        public M14Sense TestAway(double now, uint tick)
            => disposed ? Suppress("disposed") : ObserveAway(now,tick);

        // Deterministic coarse samples for EditMode. Absent from the review player.
        public M14Sense TestSample(double now, uint tick, int column, int row, bool privacy = false,
            DesktopGeometry geometry = default, VisibleDesktopWindow[] windows = null)
        {
            if (disposed) return Suppress("disposed");
            Samples++;
            if (privacy) return Suppress("private");
            if (column < 0 || column >= Columns || row < 0 || row >= Rows) return Suppress("unavailable");
            return Observe(now, tick, column, row, geometry, windows);
        }
#endif
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct LastInput { public int Size; public uint Ticks; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput input);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
#endif
    }
}
#endif
