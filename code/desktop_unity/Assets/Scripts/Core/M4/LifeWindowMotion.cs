#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.Perception;

namespace FuXuanPet.Core.M4
{
    // Screen fractions, top left origin. Delta is net travel since the last
    // significant change, not velocity. Zero strength means no event.
    public struct LifeWindowPulse
    {
        public float X, Y, DX, DY, Strength, Width, Height;
        public bool Gone, Appeared;
    }

    // Match coarse rectangles only. The desktop feed is bounded and can reorder
    // at any sample, so a pulse describes a changed region, not a window identity.
    internal sealed class LifeWindowMotion
    {
        const int Limit = WorldStateSnapshot.MaxWindows;
        readonly DesktopRect[] previous = new DesktopRect[Limit];
        readonly DesktopRect[] current = new DesktopRect[Limit];
        // Only the most recent comparison. Preserve a match even when a
        // different rectangle won the salience contest on the same tick.
        readonly DesktopRect[] origins = new DesktopRect[Limit];
        readonly LifeWindowPulse[] movements = new LifeWindowPulse[Limit];
        DesktopGeometry stage;
        int previousCount;

        internal void Reset()
        {
            Array.Clear(previous, 0, Limit);
            Array.Clear(current, 0, Limit);
            previousCount = 0;
            Array.Clear(origins,0,Limit);
            Array.Clear(movements,0,Limit);
            stage = default;
        }

        internal LifeWindowPulse Sample(DesktopGeometry geometry, VisibleDesktopWindow[] windows)
        {
            if (!geometry.Valid || windows == null)
            {
                Reset();
                return default;
            }

            int count = 0;
            for (int i = 0; i < Math.Min(Limit, windows.Length); ++i)
            {
                var r = windows[i].Stage;
                var visible = new DesktopRect(Math.Max(0, r.Left), Math.Max(0, r.Top),
                    Math.Min(geometry.StageWidth, r.Right), Math.Min(geometry.StageHeight, r.Bottom));
                if (visible.Width >= 2 && visible.Height >= 2) current[count++] = visible;
            }

            bool sameStage = geometry.PhysicalStage.Equals(stage.PhysicalStage) &&
                geometry.StageWidth == stage.StageWidth && geometry.StageHeight == stage.StageHeight;
            Array.Clear(origins,0,Limit);
            Array.Clear(movements,0,Limit);
            var result = sameStage ? Compare(count) : default;
            stage = geometry;
            Array.Copy(current, previous, count);
            Array.Clear(previous, count, Limit - count);
            Array.Clear(current, 0, count);
            previousCount = count;
            return result;
        }

        // Exact matches first, then nearest similar shapes. A 3x2 cell paper
        // moving five cells per tick can have no overlap with its previous box.
        static int Cost(DesktopRect a, DesktopRect b)
        {
            int dx = Math.Abs(a.Left + a.Right - b.Left - b.Right);
            int dy = Math.Abs(a.Top + a.Bottom - b.Top - b.Bottom);
            int dw = Math.Abs(a.Width - b.Width), dh = Math.Abs(a.Height - b.Height);
            if (dw > Math.Min(a.Width, b.Width) || dh > Math.Min(a.Height, b.Height) ||
                (!a.Intersects(b) && Math.Max(dx, dy) > 16)) return int.MaxValue;
            return dx + dy + 2 * (dw + dh);
        }

        LifeWindowPulse Compare(int count)
        {
            int usedOld = 0, usedNew = 0;
            LifeWindowPulse winner = default;
            while (true)
            {
                int from = -1, to = -1, best = int.MaxValue;
                for (int i = 0; i < previousCount; ++i)
                {
                    if ((usedOld & (1 << i)) != 0) continue;
                    for (int j = 0; j < count; ++j)
                    {
                        if ((usedNew & (1 << j)) != 0) continue;
                        int cost = Cost(previous[i], current[j]);
                        if (cost >= best) continue;
                        best = cost;
                        from = i;
                        to = j;
                    }
                }
                if (from < 0) break;
                usedOld |= 1 << from;
                usedNew |= 1 << to;
                var a = previous[from];
                var b = current[to];
                float dx = (b.Left + b.Right - a.Left - a.Right) * .5f;
                float dy = (b.Top + b.Bottom - a.Top - a.Bottom) * .5f;
                int resize = Math.Max(Math.Abs(a.Width - b.Width), Math.Abs(a.Height - b.Height));
                float motion = Math.Max(resize, Math.Max(Math.Abs(dx), Math.Abs(dy)));
                if (motion <= 1)
                {
                    // Carry this matched box's anchor into its new slot. A one-cell
                    // rebound cancels, while another step in the same direction adds up.
                    current[to] = a;
                    continue;
                }
                float strength = Math.Min(1f, .4f + .1f * motion);
                origins[to]=a;
                movements[to]=At(b,strength,dx,dy);
                if (strength > winner.Strength) winner = movements[to];
            }

            if (winner.Strength > 0) return winner;
            // In a full list the foremost change can push a rear box past the
            // limit or uncover one. Prefer that first change over the tail.
            for (int i = 0; i < Math.Max(count, previousCount); ++i)
            {
                if (i < count && (usedNew & (1 << i)) == 0)
                {
                    winner = At(current[i], .65f);
                    winner.Appeared = true;
                    break;
                }
                if (i < previousCount && (usedOld & (1 << i)) == 0)
                {
                    winner = At(previous[i], .55f);
                    winner.Gone = true;
                    break;
                }
            }
            return winner;
        }

        internal LifeWindowPulse Continuation(float x, float y, float w, float h)
        {
            if (!stage.Valid || !(w>0 && h>0)) return default;
            for (int i=0;i<previousCount;i++)
            {
                var a=origins[i];
                if (movements[i].Strength>0 &&
                    Math.Abs(.5f*(a.Left+a.Right)-x*stage.StageWidth)<.1f &&
                    Math.Abs(.5f*(a.Top+a.Bottom)-y*stage.StageHeight)<.1f &&
                    Math.Abs(a.Width-w*stage.StageWidth)<.1f &&
                    Math.Abs(a.Height-h*stage.StageHeight)<.1f)
                    return movements[i];
            }
            return default;
        }

        // An absence of change is not an absence of the rectangle. Require a
        // matching current coarse box; a larger window underneath is no match.
        internal bool Contains(float x, float y, float w, float h)
        {
            if (!stage.Valid || !(w>0 && h>0)) return false;
            for (int i=0;i<previousCount;i++)
            {
                var a=previous[i];
                if (Math.Abs(.5f*(a.Left+a.Right)-x*stage.StageWidth)<.6f &&
                    Math.Abs(.5f*(a.Top+a.Bottom)-y*stage.StageHeight)<.6f &&
                    Math.Abs(a.Width-w*stage.StageWidth)<1.1f &&
                    Math.Abs(a.Height-h*stage.StageHeight)<1.1f) return true;
            }
            return false;
        }

        LifeWindowPulse At(DesktopRect rect, float strength, float dx = 0, float dy = 0) => new LifeWindowPulse
        {
            X = .5f * (rect.Left + rect.Right) / stage.StageWidth,
            Y = .5f * (rect.Top + rect.Bottom) / stage.StageHeight,
            DX = dx / stage.StageWidth,
            DY = dy / stage.StageHeight,
            Width = rect.Width/(float)stage.StageWidth,
            Height = rect.Height/(float)stage.StageHeight,
            Strength = strength
        };
    }
}
#endif
