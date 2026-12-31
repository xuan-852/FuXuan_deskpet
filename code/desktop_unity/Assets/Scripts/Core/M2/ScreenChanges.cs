using System;
using UnityEngine;

namespace FuXuanPet.Core.M2
{
    public readonly struct ScreenHotspot
    {
        public readonly Vector2 Pixel;
        public readonly float Strength;
        public readonly double CapturedAt;
        public readonly double ExpiresAt;

        public ScreenHotspot(Vector2 pixel, float strength, double capturedAt, double expiresAt)
        {
            Pixel = pixel;
            Strength = strength;
            CapturedAt = capturedAt;
            ExpiresAt = expiresAt;
        }
    }

    // Unity owns the synchronous capture. Tickets invalidate any later delivery across permission changes.
    public sealed class ScreenChanges
    {
        public struct CaptureTicket
        {
            internal uint Generation;
            public RectInt Region { get; internal set; }
        }

        private const int Columns = 24;
        private const int Rows = 16;
        private readonly ScreenPerceptionProfile _profile;
        private readonly byte[] _previous = new byte[Columns * Rows * 3];
        private readonly byte[] _current = new byte[Columns * Rows * 3];
        private readonly float[] _changes = new float[Columns * Rows];
        private readonly int[] _queue = new int[Columns * Rows];
        private uint _generation;
        private bool _baseline;
        private ScreenHotspot? _pending;
        public int ProducedCount { get; private set; }

        public RectInt? Region { get; private set; }

        public ScreenChanges(ScreenPerceptionProfile profile) => _profile = profile;

        public bool Authorize(RectInt region, Vector2Int screen)
        {
            if (region.x < 0 || region.y < 0 || region.width < Columns || region.height < Rows ||
                region.x >= screen.x || region.y >= screen.y ||
                region.width > screen.x - region.x || region.height > screen.y - region.y)
                return false;
            Revoke();
            Region = region;
            return true;
        }

        // Temporary privacy pause without user revoke: invalidate tickets,
        // drop pending hotspot and rebuild baseline on next capture.
        public void ResetBaseline()
        {
            _generation++;
            _pending = null;
            _baseline = false;
            Array.Clear(_previous, 0, _previous.Length);
            Array.Clear(_current, 0, _current.Length);
            Array.Clear(_changes, 0, _changes.Length);
        }

        public void Revoke()
        {
            _generation++;
            Region = null;
            _pending = null;
            _baseline = false;
            Array.Clear(_previous, 0, _previous.Length);
            Array.Clear(_current, 0, _current.Length);
            Array.Clear(_changes, 0, _changes.Length);
        }

        public bool TryBegin(out CaptureTicket ticket)
        {
            ticket = default;
            if (!Region.HasValue) return false;
            ticket = new CaptureTicket { Generation = _generation, Region = Region.Value };
            return true;
        }

        public bool Submit(CaptureTicket ticket, byte[] bgra, double now)
        {
            if (bgra == null) return false;
            try
            {
                if (!Region.HasValue || ticket.Generation != _generation || !ticket.Region.Equals(Region.Value) ||
                    bgra.LongLength != (long)ticket.Region.width * ticket.Region.height * 4)
                    return false;

                SampleBlocks(ticket.Region, bgra);
                if (_baseline && TryHotspot(ticket.Region, out Vector2 pixel, out float strength))
                {
                    _pending = new ScreenHotspot(pixel, strength, now, now + _profile.targetTtlSeconds);
                    ProducedCount++;
                }
                Buffer.BlockCopy(_current, 0, _previous, 0, _current.Length);
                _baseline = true;
                return true;
            }
            finally
            {
                Array.Clear(bgra, 0, bgra.Length);
            }
        }

        public bool TryConsume(double now, out ScreenHotspot hit)
        {
            var pending = _pending;
            _pending = null;
            hit = pending.GetValueOrDefault();
            return Region.HasValue && pending.HasValue && now < hit.ExpiresAt;
        }

        private void SampleBlocks(RectInt region, byte[] bgra)
        {
            for (int row = 0; row < Rows; row++)
            for (int col = 0; col < Columns; col++)
            {
                int blue = 0, green = 0, red = 0;
                for (int y = 0; y < 4; y++)
                for (int x = 0; x < 4; x++)
                {
                    int sx = ((col * 8 + 2 * x + 1) * region.width) / (Columns * 8);
                    int sy = ((row * 8 + 2 * y + 1) * region.height) / (Rows * 8);
                    int offset = ((region.height - 1 - sy) * region.width + sx) * 4;
                    blue += bgra[offset];
                    green += bgra[offset + 1];
                    red += bgra[offset + 2];
                }
                int index = (row * Columns + col) * 3;
                _current[index] = (byte)(blue / 16);
                _current[index + 1] = (byte)(green / 16);
                _current[index + 2] = (byte)(red / 16);
            }
        }

        private bool TryHotspot(RectInt region, out Vector2 pixel, out float strength)
        {
            for (int i = 0; i < _changes.Length; i++)
            {
                int c = i * 3;
                float diff = (Mathf.Abs(_current[c] - _previous[c]) + Mathf.Abs(_current[c + 1] - _previous[c + 1]) +
                    Mathf.Abs(_current[c + 2] - _previous[c + 2])) / 765f;
                _changes[i] = diff >= _profile.blockDifference ? diff : 0f;
            }

            float best = 0f;
            strength = 0f;
            pixel = default;
            for (int i = 0; i < _changes.Length; i++)
            {
                int end = 0;
                float energy = 0f;
                Vector2 center = Vector2.zero;
                AddBlock(i % Columns, i / Columns, ref end, ref energy, ref center);
                for (int start = 0; start < end; start++)
                {
                    int x = _queue[start] % Columns;
                    int y = _queue[start] / Columns;
                    AddBlock(x - 1, y, ref end, ref energy, ref center);
                    AddBlock(x + 1, y, ref end, ref energy, ref center);
                    AddBlock(x, y - 1, ref end, ref energy, ref center);
                    AddBlock(x, y + 1, ref end, ref energy, ref center);
                }
                if (end == 0 || energy <= best || energy / end < _profile.hotspotStrength) continue;
                best = energy;
                strength = energy / end;
                center /= energy;
                pixel = new Vector2(region.x + center.x * region.width / Columns,
                    region.y + center.y * region.height / Rows);
            }
            return best > 0f;
        }

        private void AddBlock(int x, int y, ref int end, ref float energy, ref Vector2 center)
        {
            if (x < 0 || x >= Columns || y < 0 || y >= Rows) return;
            int index = y * Columns + x;
            float value = _changes[index];
            if (value <= 0f) return;
            _changes[index] = 0f;
            _queue[end++] = index;
            energy += value;
            center += new Vector2(x + .5f, y + .5f) * value;
        }
    }
}
