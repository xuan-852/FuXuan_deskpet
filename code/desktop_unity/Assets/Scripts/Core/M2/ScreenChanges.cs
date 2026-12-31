using System;
using System.Collections.Generic;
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
    public interface IScreenChangeDetector
    {
        RectInt? Region { get; }
        int ProducedCount { get; }
        float AvgSubmitMs { get; }
        float MaxSubmitMs { get; }
        bool Authorize(RectInt region, Vector2Int screen);
        void Revoke();
        void ResetBaseline();
        bool TryBegin(out ScreenChanges.CaptureTicket ticket);
        bool Submit(ScreenChanges.CaptureTicket ticket, byte[] bgra, double now);
        bool TryConsume(double now, out ScreenHotspot hit);
    }

    public sealed class ScreenChanges : IScreenChangeDetector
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
        public float AvgSubmitMs { get; private set; }
        public float MaxSubmitMs { get; private set; }
        private double _msTotal;
        private int _msCount;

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

                var sw = System.Diagnostics.Stopwatch.GetTimestamp();
                SampleBlocks(ticket.Region, bgra);
                if (_baseline && TryHotspot(ticket.Region, out Vector2 pixel, out float strength))
                {
                    _pending = new ScreenHotspot(pixel, strength, now, now + _profile.targetTtlSeconds);
                    ProducedCount++;
                }
                Buffer.BlockCopy(_current, 0, _previous, 0, _current.Length);
                _baseline = true;
                RecordMs(sw);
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

        private void RecordMs(long swStart)
        {
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - swStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            _msTotal += ms; _msCount++;
            AvgSubmitMs = (float)(_msTotal / _msCount);
            if (ms > MaxSubmitMs) MaxSubmitMs = (float)ms;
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


    // General local pixel-change detector. Samples a uniform stride grid and
    // computes PER-PIXEL absolute RGB differences BEFORE averaging per cell, so
    // moving stripes or local scroll that swap bright/dark positions inside a
    // cell do not cancel out in a block mean. Cell activation uses changed-sample
    // ratio at the profile's existing blockDifference pixel threshold. Cluster
    // ties between simultaneous old-position/new-position changes break by
    // novelty distance from the last reported point, not scan order. Zero per-tick
    // allocations after Authorize; measured CPU time exposed for budget audit.
    public sealed class RegionChangeDetector : IScreenChangeDetector
    {
        const int Stride = 3;
        const int Cols = 40, Rows = 28;
        const int CellCount = Cols * Rows;
        const float MinCellRatio = .18f;
        const float MinClusterEnergy = .5f;
        const float TieEnergyFrac = .85f;

        struct Cluster
        {
            public float Energy, SumX, SumY, Avg;
        }

        readonly ScreenPerceptionProfile _profile;
        uint _generation;
        bool _baseline, _hasLastPoint;
        Vector2 _lastPoint;
        ScreenHotspot? _pending;

        int[] _offsets, _cellOf;
        float[] _cellCnt, _sumD, _sumC, _w;
        bool[] _active, _visited;
        int[] _queue;
        byte[] _prevB, _prevG, _prevR;
        readonly List<Cluster> _clusters = new List<Cluster>();
        double _msTotal;
        int _msCount;

        public RectInt? Region { get; private set; }
        public int ProducedCount { get; private set; }
        public float AvgSubmitMs { get; private set; }
        public float MaxSubmitMs { get; private set; }

        public RegionChangeDetector(ScreenPerceptionProfile profile) => _profile = profile;

        public bool Authorize(RectInt region, Vector2Int screen)
        {
            if (region.x < 0 || region.y < 0 || region.width < ColumnsMin || region.height < RowsMin ||
                region.x >= screen.x || region.y >= screen.y ||
                region.width > screen.x - region.x || region.height > screen.y - region.y)
                return false;
            Revoke();
            Region = region;
            PrepareSamples(region);
            return true;
        }

        const int ColumnsMin = 24, RowsMin = 16;

        void PrepareSamples(RectInt region)
        {
            int xs = (region.width - 3) / Stride + 1, ys = (region.height - 3) / Stride + 1;
            if (xs < 2 || ys < 2) { xs = Mathf.Max(1, (region.width - 1) / Stride); ys = Mathf.Max(1, (region.height - 1) / Stride); }
            int n = Mathf.Max(1, xs) * Mathf.Max(1, ys);
            _offsets = new int[n];
            _cellOf = new int[n];
            _prevB = new byte[n]; _prevG = new byte[n]; _prevR = new byte[n];
            _cellCnt = new float[CellCount];
            _sumD = new float[CellCount]; _sumC = new float[CellCount]; _w = new float[CellCount];
            _active = new bool[CellCount]; _visited = new bool[CellCount]; _queue = new int[CellCount];
            int k = 0;
            for (int iy = 0; iy < Mathf.Max(1, ys); ++iy)
            {
                int py = Mathf.Min(region.height - 1, 1 + iy * Stride);
                int bufY = region.height - 1 - py;
                int cr = py * Rows / region.height;
                for (int ix = 0; ix < Mathf.Max(1, xs); ++ix)
                {
                    int px = Mathf.Min(region.width - 1, 1 + ix * Stride);
                    int cc = px * Cols / region.width;
                    if (k >= n) break;
                    _offsets[k] = (bufY * region.width + px) * 4;
                    int cell = cr * Cols + cc;
                    _cellOf[k] = cell;
                    _cellCnt[cell] += 1f;
                    k++;
                }
            }
        }

        public void Revoke()
        {
            _generation++;
            Region = null;
            WipeBuffers();
        }

        // Privacy pause: wipe all three RGB channels and last point once when a
        // baseline exists; repeated paused ticks stay O(1) after the wipe.
        public void ResetBaseline()
        {
            _generation++;
            WipeBuffers();
        }

        void WipeBuffers()
        {
            _pending = null;
            _baseline = false;
            _hasLastPoint = false;
            _lastPoint = default;
            if (_prevB != null) Array.Clear(_prevB, 0, _prevB.Length);
            if (_prevG != null) Array.Clear(_prevG, 0, _prevG.Length);
            if (_prevR != null) Array.Clear(_prevR, 0, _prevR.Length);
        }

        public bool TryBegin(out ScreenChanges.CaptureTicket ticket)
        {
            ticket = default;
            if (!Region.HasValue) return false;
            ticket = new ScreenChanges.CaptureTicket { Generation = _generation, Region = Region.Value };
            return true;
        }

        public bool Submit(ScreenChanges.CaptureTicket ticket, byte[] bgra, double now)
        {
            if (bgra == null) return false;
            long sw = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                var reg = Region;
                if (!reg.HasValue || ticket.Generation != _generation || !ticket.Region.Equals(reg.Value) ||
                    _offsets == null || bgra.LongLength != (long)reg.Value.width * reg.Value.height * 4)
                    return false;
                RectInt r = reg.Value;
                Array.Clear(_sumD, 0, CellCount);
                Array.Clear(_sumC, 0, CellCount);
                int n = _offsets.Length;
                float floor = _profile.blockDifference;
                if (!_baseline)
                {
                    for (int i = 0; i < n; ++i)
                    {
                        int o = _offsets[i];
                        _prevB[i] = bgra[o]; _prevG[i] = bgra[o + 1]; _prevR[i] = bgra[o + 2];
                    }
                    _baseline = true;
                    return true;
                }
                for (int i = 0; i < n; ++i)
                {
                    int o = _offsets[i];
                    int nb = bgra[o], ng = bgra[o + 1], nr = bgra[o + 2];
                    float d = (Mathf.Abs(nb - _prevB[i]) + Mathf.Abs(ng - _prevG[i]) + Mathf.Abs(nr - _prevR[i])) / 765f;
                    int cell = _cellOf[i];
                    _sumD[cell] += d;
                    if (d >= floor) _sumC[cell] += 1f;
                    _prevB[i] = (byte)nb; _prevG[i] = (byte)ng; _prevR[i] = (byte)nr;
                }

                Array.Clear(_active, 0, CellCount);
                for (int c = 0; c < CellCount; ++c)
                {
                    float cnt = Mathf.Max(1f, _cellCnt[c]);
                    float ratio = _sumC[c] / cnt;
                    float meanD = _sumD[c] / cnt;
                    if (ratio >= MinCellRatio || meanD >= floor)
                    {
                        _active[c] = true;
                        _w[c] = Mathf.Clamp01(Mathf.Max(meanD, ratio));
                    }
                    else _w[c] = 0f;
                }

                Array.Clear(_visited, 0, CellCount);
                _clusters.Clear();
                for (int start = 0; start < CellCount; ++start)
                {
                    if (!_active[start] || _visited[start]) continue;
                    int head = 0, tail = 0, count = 0;
                    float energy = 0f, sx = 0f, sy = 0f;
                    _queue[tail++] = start; _visited[start] = true;
                    while (head < tail)
                    {
                        int idx = _queue[head++];
                        int cx = idx % Cols, cy = idx / Cols;
                        float w = _w[idx];
                        energy += w; sx += w * (cx + .5f); sy += w * (cy + .5f); count++;
                        TryPush(cx - 1, cy, ref tail);
                        TryPush(cx + 1, cy, ref tail);
                        TryPush(cx, cy - 1, ref tail);
                        TryPush(cx, cy + 1, ref tail);
                    }
                    float avg = energy / Mathf.Max(1, count);
                    if (count >= 1 && avg >= _profile.hotspotStrength && energy >= MinClusterEnergy)
                        _clusters.Add(new Cluster { Energy = energy, SumX = sx / energy, SumY = sy / energy, Avg = avg });
                }

                if (_clusters.Count > 0)
                {
                    float maxE = 0f;
                    for (int i = 0; i < _clusters.Count; ++i)
                        if (_clusters[i].Energy > maxE) maxE = _clusters[i].Energy;
                    int bestIdx = SelectCluster(r, maxE);
                    var chosen = _clusters[bestIdx];
                    float px = r.x + chosen.SumX * r.width / Cols;
                    float py = r.y + chosen.SumY * r.height / Rows;
                    _lastPoint = new Vector2(px, py);
                    _hasLastPoint = true;
                    _pending = new ScreenHotspot(new Vector2(px, py), Mathf.Clamp01(chosen.Avg), now, now + _profile.targetTtlSeconds);
                    ProducedCount++;
                }
                return true;
            }
            finally
            {
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - sw) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                _msTotal += ms; _msCount++;
                AvgSubmitMs = (float)(_msTotal / _msCount);
                if (ms > MaxSubmitMs) MaxSubmitMs = (float)ms;
                Array.Clear(bgra, 0, bgra.Length);
            }
        }

        int SelectCluster(RectInt r, float maxE)
        {
            int bestIdx = 0;
            if (!_hasLastPoint || _clusters.Count < 2)
            {
                float be = -1f;
                for (int i = 0; i < _clusters.Count; ++i)
                    if (_clusters[i].Energy > be) { be = _clusters[i].Energy; bestIdx = i; }
                return bestIdx;
            }
            // Near-tie clusters (within 15% of max energy) choose novelty (farthest
            // from last reported point), so a simultaneous old-vanish + new-appear
            // jump reports the new position in either direction.
            float bestDist = -1f;
            for (int i = 0; i < _clusters.Count; ++i)
            {
                if (_clusters[i].Energy < maxE * TieEnergyFrac) continue;
                float lx = r.x + _clusters[i].SumX * r.width / Cols;
                float ly = r.y + _clusters[i].SumY * r.height / Rows;
                float dist = (lx - _lastPoint.x) * (lx - _lastPoint.x) + (ly - _lastPoint.y) * (ly - _lastPoint.y);
                if (dist > bestDist) { bestDist = dist; bestIdx = i; }
            }
            return bestIdx;
        }

        void TryPush(int x, int y, ref int tail)
        {
            if (x < 0 || x >= Cols || y < 0 || y >= Rows) return;
            int idx = y * Cols + x;
            if (!_active[idx] || _visited[idx]) return;
            _visited[idx] = true;
            _queue[tail++] = idx;
        }

        public bool TryConsume(double now, out ScreenHotspot hit)
        {
            var pending = _pending;
            _pending = null;
            hit = pending.GetValueOrDefault();
            return Region.HasValue && pending.HasValue && now < hit.ExpiresAt;
        }
    }
}
