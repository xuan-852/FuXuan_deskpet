#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace FuXuanPet.StarArray
{
    // Read outlines from the selected Windows typeface. No screen pixels, texture,
    // character-specific art, ink samples or copy of the font go into the project.
    internal static class StarNameCloud
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Metrics { public uint Width, Height; public int X, Y; public short Advance, Vertical; }
        [StructLayout(LayoutKind.Sequential)]
        struct Matrix { public int XX, XY, YX, YY; }

        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr reference);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateFontW(int h, int w, int angle, int orientation, int weight,
            uint italic, uint underline, uint strike, uint charset, uint output, uint clip,
            uint quality, uint family, string face);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern uint GetGlyphIndicesW(IntPtr dc, string text, int count, [Out] ushort[] ids, uint flags);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern uint GetGlyphOutlineW(IntPtr dc, uint index, uint format,
            out Metrics metrics, uint bytes, [Out] byte[] pixels, ref Matrix transform);

        public static StarFormationPlan Create(string address)
        {
            if (string.IsNullOrWhiteSpace(address) || address.Length > 40) return null;
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return null;
            IntPtr font = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                font = CreateFontW(-64, 0, 0, 0, 500, 0, 0, 0, 1, 0, 0, 4, 0, "Microsoft YaHei");
                if (font == IntPtr.Zero) return null;
                old = SelectObject(dc, font);
                if (old == IntPtr.Zero) return null;
                ushort[] ids = new ushort[address.Length];
                if (GetGlyphIndicesW(dc, address, ids.Length, ids, 1) != ids.Length) return null;
                var matrix = new Matrix { XX = 65536, YY = 65536 };
                var pixels = new byte[128 * 128];
                var dots = new List<Vector2>();
                int lineWidth = 0;
                int columns = ids.Length <= 4 ? ids.Length : Mathf.CeilToInt(Mathf.Sqrt(ids.Length * 1.6f));
                for (int i = 0; i < ids.Length; i++)
                {
                    if (ids[i] == 0xffff || char.IsControl(address[i]) || char.IsSurrogate(address[i])) return null;
                    if (i % columns == 0) lineWidth = 0;
                    if (char.IsWhiteSpace(address[i])) { lineWidth += 30; continue; }
                    // GGO_GRAY8_BITMAP | GGO_GLYPH_INDEX. Padded rows hold coverage 0..64.
                    uint bytes = GetGlyphOutlineW(dc, ids[i], 6 | 128, out var m, (uint)pixels.Length, pixels, ref matrix);
                    if (bytes == 0 || bytes > pixels.Length || m.Width > 128 || m.Height > 128) return null;
                    int stride = ((int)m.Width + 3) & ~3;
                    if (stride * m.Height > bytes) return null;
                    int before = dots.Count;
                    for (int y = 0; y < m.Height; y++)
                        for (int x = 0; x < m.Width; x++)
                            if (pixels[y * stride + x] >= 27)
                                dots.Add(new Vector2(lineWidth + x + m.X, m.Y - y - (i / columns) * 73));
                    if (before == dots.Count) return null;
                    lineWidth += m.Advance + 5;
                }
                if (dots.Count == 0) return null;
                Vector2 lo = dots[0], hi = lo;
                foreach (Vector2 p in dots) { lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
                float scale = Mathf.Min(1.94f / Mathf.Max(1, hi.x-lo.x), 1.20f / Mathf.Max(1, hi.y-lo.y));
                Vector2 center = (lo + hi) * .5f;
                int count = Mathf.Clamp(dots.Count, 72, StarArrayContract.MaxParticles);
                var plan = new StarFormationPlan { Count = count, Positions = new Vector3[count],
                    Weights = new float[count], Groups = new int[count] };
                // Stratified front surface, sparkling interior and a cool rear surface.
                for (int i = 0; i < count; i++)
                {
                    var p = (dots[(int)((i + .5f) * dots.Count / count)] - center) * scale;
                    float h = Mathf.Repeat(i * .618034f, 1f);
                    float z = i % 5 == 0 ? .115f : i % 5 == 1 ? (h - .5f) * .2f : -.096f + .024f*h;
                    plan.Positions[i] = new Vector3(p.x, p.y, z + .07f * p.x * p.x);
                    plan.Weights[i] = .78f + h * .70f;
                }
                return plan;
            }
            finally
            {
                if (old != IntPtr.Zero) SelectObject(dc, old);
                if (font != IntPtr.Zero) DeleteObject(font);
                DeleteDC(dc);
            }
        }
    }
}
#endif
