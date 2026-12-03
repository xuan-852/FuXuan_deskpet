using System;
using System.Collections.Generic;

namespace FuXuanPet.Core.Perception
{
    public enum RadarTransition { Appeared, Habituated }

    public readonly struct RadarHotspot
    {
        public readonly long Id;
        public readonly DesktopRect Region;
        public readonly double AreaRatio;
        public readonly RadarTransition Transition;
        public readonly double At;

        public RadarHotspot(long id, DesktopRect region, double areaRatio, RadarTransition transition, double at)
        {
            Id = id; Region = region; AreaRatio = areaRatio; Transition = transition; At = at;
        }
    }

    public sealed class ChangeRadar
    {
        public const int Width = 160, Height = 100, PixelCount = Width * Height;
        private const int MinArea = PixelCount / 100;
        private const int LumaThreshold = 22;
        private const double HabituationSeconds = 4.0, TrackQuietSeconds = 1.55;
        private sealed class Track
        {
            public DesktopRect Bounds;
            public double Since, LastSeen;
            public bool Muted;
        }

        private readonly byte[] _baseline = new byte[PixelCount];
        private readonly bool[] _oldMask = new bool[PixelCount], _mask = new bool[PixelCount], _changed = new bool[PixelCount];
        private readonly int[] _queue = new int[PixelCount];
        private readonly List<Track> _tracks = new List<Track>();
        private DesktopRect _region;
        private bool _hasBaseline;
        private long _sequence;

        public RadarHotspot[] Compare(byte[] gray, DesktopRect region, IReadOnlyList<DesktopRect> selfMasks, double now)
        {
            if (gray == null || gray.Length != PixelCount || !region.Valid) return Array.Empty<RadarHotspot>();
            if (!_region.Equals(region)) { Reset(); _region = region; }
            ForgetQuiet(now);
            Array.Clear(_mask, 0, _mask.Length);
            foreach (DesktopRect mask in selfMasks) MarkMask(mask, region);
            for (int i = 0; i < PixelCount; i++)
            {
                if (_mask[i]) gray[i] = 0;
                _changed[i] = _hasBaseline && !_mask[i] && !_oldMask[i] && Math.Abs(gray[i] - _baseline[i]) >= LumaThreshold;
                _baseline[i] = gray[i];
                _oldMask[i] = _mask[i];
            }
            _hasBaseline = true;

            var events = new List<RadarHotspot>(3);
            for (int i = 0; i < PixelCount; i++)
            {
                if (!_changed[i]) continue;
                DesktopRect bounds = Collect(i, out int area);
                if (area < MinArea) continue;
                Track track = _tracks.Find(t => t.Bounds.Expand(3).Intersects(bounds));
                if (track == null)
                {
                    track = new Track { Bounds = bounds, Since = now, LastSeen = now };
                    _tracks.Add(track);
                    events.Add(ToEvent(track, region, area, RadarTransition.Appeared, now));
                    continue;
                }
                track.Bounds = bounds;
                track.LastSeen = now;
                if (track.Muted || now - track.Since < HabituationSeconds) continue;
                track.Muted = true;
                events.Add(ToEvent(track, region, area, RadarTransition.Habituated, now));
            }
            events.Sort((a, b) => b.AreaRatio.CompareTo(a.AreaRatio));
            if (events.Count > 3) events.RemoveRange(3, events.Count - 3);
            return events.ToArray();
        }

        public void ForgetQuiet(double now) => _tracks.RemoveAll(t => now - t.LastSeen > TrackQuietSeconds);

        public void Reset()
        {
            Array.Clear(_baseline, 0, PixelCount);
            Array.Clear(_oldMask, 0, PixelCount);
            _tracks.Clear();
            _hasBaseline = false;
        }

        private void MarkMask(DesktopRect mask, DesktopRect region)
        {
            if (!mask.Intersects(region)) return;
            int left = Math.Max(0, CellFloor(mask.Left, region.Left, region.Width, Width) - 1);
            int right = Math.Min(Width, CellCeiling(mask.Right, region.Left, region.Width, Width) + 1);
            int top = Math.Max(0, CellFloor(mask.Top, region.Top, region.Height, Height) - 1);
            int bottom = Math.Min(Height, CellCeiling(mask.Bottom, region.Top, region.Height, Height) + 1);
            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++) _mask[y * Width + x] = true;
        }

        private DesktopRect Collect(int index, out int area)
        {
            int left = Width, top = Height, right = 0, bottom = 0;
            area = 0;
            Enqueue(index, ref area);
            for (int item = 0; item < area; item++)
            {
                int cell = _queue[item], x = cell % Width, y = cell / Width;
                left = Math.Min(left, x); top = Math.Min(top, y);
                right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1);
                if (x > 0) Enqueue(cell - 1, ref area);
                if (x + 1 < Width) Enqueue(cell + 1, ref area);
                if (y > 0) Enqueue(cell - Width, ref area);
                if (y + 1 < Height) Enqueue(cell + Width, ref area);
            }
            return new DesktopRect(left, top, right, bottom);
        }

        private void Enqueue(int index, ref int area)
        {
            if (!_changed[index]) return;
            _changed[index] = false;
            _queue[area++] = index;
        }

        private RadarHotspot ToEvent(Track track, DesktopRect region, int area, RadarTransition transition, double now)
        {
            DesktopRect b = track.Bounds;
            var physical = new DesktopRect(region.Left + b.Left * region.Width / Width, region.Top + b.Top * region.Height / Height,
                region.Left + b.Right * region.Width / Width, region.Top + b.Bottom * region.Height / Height);
            return new RadarHotspot(++_sequence, physical, (double)area / PixelCount, transition, now);
        }

        private static int CellFloor(int pixel, int origin, int extent, int count) => (int)Math.Floor((pixel - origin) * (double)count / extent);
        private static int CellCeiling(int pixel, int origin, int extent, int count) => (int)Math.Ceiling((pixel - origin) * (double)count / extent);
    }
}
