using System;
using System.Text;

namespace FuXuanPet.Core.Perception
{
    public sealed class FocusRoiAuthorization
    {
        public const int MaxDimension = 512;
        public const int MaxSummaryLength = 300;
        private readonly object _gate = new object();
        private Ticket _active;
        private bool _begun;
        private string _summary;
        private double _summaryUntil;

        public sealed class Ticket
        {
            internal Ticket(DesktopRect region, IntPtr foreground, double until)
            { Region = region; Foreground = foreground; Until = until; }
            public DesktopRect Region { get; }
            public IntPtr Foreground { get; }
            internal double Until { get; }
        }

        public Ticket Authorize(DesktopRect region, IntPtr foreground, double now, bool explicitlyAuthorized, bool privacyProtected)
        {
            lock (_gate)
            {
                Clear();
                if (!explicitlyAuthorized || privacyProtected || foreground == IntPtr.Zero || !region.Valid ||
                    region.Width > MaxDimension || region.Height > MaxDimension) return null;
                return _active = new Ticket(region, foreground, now + 12);
            }
        }

        public bool TryTake(Ticket ticket, double now, bool privacyProtected)
        {
            lock (_gate)
            {
                if (!Valid(ticket, now, privacyProtected) || _begun) return false;
                _begun = true;
                return true;
            }
        }

        public bool IsInFlight(Ticket ticket, double now, bool privacyProtected)
        {
            lock (_gate) return Valid(ticket, now, privacyProtected) && _begun && _summary == null;
        }

        internal bool IsPending(double now)
        {
            lock (_gate) return _active != null && now <= _active.Until && _summary == null;
        }

        internal void AbandonUnfinished(Ticket ticket)
        {
            lock (_gate)
                if (ReferenceEquals(_active, ticket) && string.IsNullOrEmpty(_summary)) Clear();
        }

        public bool Complete(Ticket ticket, string text, double now, bool privacyProtected)
        {
            lock (_gate)
            {
                if (!Valid(ticket, now, privacyProtected) || !_begun || _summary != null) return false;
                _summary = CompactText(text);
                _summaryUntil = now + 20;
                return _summary.Length > 0;
            }
        }

        public string ReadSummary(IntPtr foreground, double now, bool privacyProtected)
        {
            lock (_gate)
            {
                if (privacyProtected || (_active != null && foreground != _active.Foreground) ||
                    (_summary != null && now >= _summaryUntil)) Clear();
                return string.IsNullOrEmpty(_summary) ? null : _summary;
            }
        }

        public void Revoke()
        {
            lock (_gate) Clear();
        }

        private bool Valid(Ticket ticket, double now, bool privacyProtected)
        {
            if (privacyProtected) Clear();
            return ticket != null && ReferenceEquals(ticket, _active) && now <= ticket.Until;
        }

        private void Clear()
        {
            _active = null; _begun = false; _summary = null; _summaryUntil = 0;
        }

        internal static string CompactText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var clean = new StringBuilder(Math.Min(text.Length, MaxSummaryLength));
            bool space = false;
            foreach (char ch in text)
            {
                if (char.IsWhiteSpace(ch)) { space = clean.Length > 0; continue; }
                if (char.IsControl(ch) || char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.Format) continue;
                if (space) clean.Append(' ');
                clean.Append(ch);
                space = false;
                if (clean.Length >= MaxSummaryLength) break;
            }
            if (clean.Length > 0 && char.IsHighSurrogate(clean[clean.Length - 1])) clean.Length--;
            return WorldStateSnapshot.Bound(clean.ToString(), MaxSummaryLength).Trim();
        }

        public static DesktopRect Around(int x, int y, DesktopRect monitor)
        {
            if (!monitor.Contains(x, y)) return default;
            int width = Math.Min(MaxDimension, monitor.Width), height = Math.Min(MaxDimension, monitor.Height);
            int left = Math.Max(monitor.Left, Math.Min(x - width / 2, monitor.Right - width));
            int top = Math.Max(monitor.Top, Math.Min(y - height / 2, monitor.Bottom - height));
            return new DesktopRect(left, top, left + width, top + height);
        }
    }
}
