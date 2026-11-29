using UnityEngine;

namespace FuXuanPet.Core.M3
{
    public enum StageSide { Inside, Left, Right }

    // Desktop coordinates are Win32 screen pixels, with positive X pointing right.
    public readonly struct DesktopStageSpace
    {
        public readonly int Left;
        public readonly int Right;
        public readonly int CrossDepth;

        public DesktopStageSpace(int screenWidth, float leftEdge, float rightEdge, int maxCrossDepth, bool allowCrossing)
        {
            int width = Mathf.Max(1, screenWidth);
            Left = Mathf.Clamp(Mathf.RoundToInt(width * leftEdge), 0, width - 1);
            Right = Mathf.Clamp(Mathf.RoundToInt(width * rightEdge), Left + 1, width);
            CrossDepth = allowCrossing ? Mathf.Max(0, maxCrossDepth) : 0;
        }

        public StageSide SideOf(float center) =>
            center < Left ? StageSide.Left : center >= Right ? StageSide.Right : StageSide.Inside;

        public int OutsideGoal(StageSide side, int requestedDepth = int.MaxValue)
        {
            int depth = Mathf.Clamp(requestedDepth, 0, CrossDepth);
            return side == StageSide.Left ? Left - depth : Right + depth;
        }
        public int InsideGoal(StageSide side, int clearance)
        {
            int margin = Mathf.Clamp(clearance, 0, (Right - Left - 1) / 2);
            return side == StageSide.Left ? Left + margin : Right - 1 - margin;
        }

        public bool ContainsX(float x) => x >= Left && x < Right;
        public bool IsExposed(float x, byte alpha, int alphaThreshold) =>
            ContainsX(x) && alpha >= Mathf.Clamp(alphaThreshold, 1, 255);

        public int LimitWalk(int oldCenter, int newCenter, int? destination, out bool arrived)
        {
            int maximum = CrossDepth == 0 ? Right - 1 : Right + CrossDepth;
            int clamped = Mathf.Clamp(newCenter, Left - CrossDepth, maximum);
            arrived = false;
            if (!destination.HasValue) return clamped;

            int goal = Mathf.Clamp(destination.Value, Left - CrossDepth, maximum);
            arrived = oldCenter == goal || (oldCenter < goal ? clamped >= goal : clamped <= goal);
            return arrived ? goal : clamped;
        }
    }
}
