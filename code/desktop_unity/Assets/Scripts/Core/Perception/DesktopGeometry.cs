using System;
using System.Runtime.InteropServices;

namespace FuXuanPet.Core.Perception
{
    [StructLayout(LayoutKind.Sequential)]
    public readonly struct DesktopRect : IEquatable<DesktopRect>
    {
        public readonly int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public bool Valid => Width > 0 && Height > 0;

        public DesktopRect(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
        public bool Intersects(DesktopRect other) => Valid && other.Valid && Left < other.Right && other.Left < Right &&
            Top < other.Bottom && other.Top < Bottom;
        public DesktopRect Expand(int cells) => new DesktopRect(Left - cells, Top - cells, Right + cells, Bottom + cells);
        public DesktopRect Union(DesktopRect other) => new DesktopRect(Math.Min(Left, other.Left), Math.Min(Top, other.Top),
            Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
        public bool Equals(DesktopRect other) => Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;
        public override bool Equals(object other) => other is DesktopRect rect && Equals(rect);
        public override int GetHashCode() => HashCode.Combine(Left, Top, Right, Bottom);
    }

    public readonly struct DesktopGeometry
    {
        public readonly DesktopRect PhysicalStage;
        public readonly int StageWidth, StageHeight;

        public DesktopGeometry(DesktopRect physicalStage, int stageWidth, int stageHeight)
        {
            PhysicalStage = physicalStage;
            StageWidth = stageWidth;
            StageHeight = stageHeight;
        }

        public bool Valid => PhysicalStage.Valid && StageWidth > 0 && StageHeight > 0;

        public DesktopRect ToStage(DesktopRect rect) => new DesktopRect(
            Scale(rect.Left - PhysicalStage.Left, StageWidth, PhysicalStage.Width),
            Scale(rect.Top - PhysicalStage.Top, StageHeight, PhysicalStage.Height),
            Scale(rect.Right - PhysicalStage.Left, StageWidth, PhysicalStage.Width),
            Scale(rect.Bottom - PhysicalStage.Top, StageHeight, PhysicalStage.Height));

        public DesktopRect ToPhysical(DesktopRect rect) => new DesktopRect(
            PhysicalStage.Left + Scale(rect.Left, PhysicalStage.Width, StageWidth),
            PhysicalStage.Top + Scale(rect.Top, PhysicalStage.Height, StageHeight),
            PhysicalStage.Left + Scale(rect.Right, PhysicalStage.Width, StageWidth),
            PhysicalStage.Top + Scale(rect.Bottom, PhysicalStage.Height, StageHeight));

        public bool TryStageCenter(DesktopRect physicalRegion, out int x, out int y)
        {
            x = y = 0;
            if (!Valid || !PhysicalStage.Intersects(physicalRegion)) return false;
            int cx = Math.Max(physicalRegion.Left, PhysicalStage.Left) +
                (Math.Min(physicalRegion.Right, PhysicalStage.Right) - Math.Max(physicalRegion.Left, PhysicalStage.Left)) / 2;
            int cy = Math.Max(physicalRegion.Top, PhysicalStage.Top) +
                (Math.Min(physicalRegion.Bottom, PhysicalStage.Bottom) - Math.Max(physicalRegion.Top, PhysicalStage.Top)) / 2;
            x = Math.Min(StageWidth - 1, Scale(cx - PhysicalStage.Left, StageWidth, PhysicalStage.Width));
            y = Math.Min(StageHeight - 1, Scale(cy - PhysicalStage.Top, StageHeight, PhysicalStage.Height));
            return true;
        }

        private static int Scale(int value, int target, int source) => source <= 0 ? 0 :
            (int)Math.Round((double)value * target / source, MidpointRounding.AwayFromZero);
    }
}
