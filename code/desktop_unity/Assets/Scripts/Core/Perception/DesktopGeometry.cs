using System;
using System.Runtime.InteropServices;
using UnityEngine;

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

    public enum G0LineState : byte { Unknown = 0, Absent, Valid }
    public static class G0PresentationIdentity
    {
        public static bool Matches(long captured, long presented) => captured > 0 && captured == presented;
    }

    public enum G0Occlusion : byte { Unknown = 0, Clear, Occluded }

    public enum G0Reason : byte
    {
        None, NoOverlayOwner, NoCurrentPresentation, CaptureMismatch, InvalidPresentation,
        NativeUnavailable, DpiContextUnavailable, UnsupportedDesktop, MonitorUnavailable,
        TaskbarNotFound, TaskbarMonitorMismatch, DwmUnavailable, TaskbarHidden,
        TaskbarGeometryUnconfirmed, AutoHideUnconfirmed, ClipUnconfirmed,
        OcclusionUnconfirmed, ProjectionUnconfirmed
    }

    public readonly struct G0PixelLine
    {
        public readonly G0LineState State;
        public readonly G0Reason Reason;
        public readonly Vector2Int? Left, Right;

        private G0PixelLine(G0LineState state, G0Reason reason, Vector2Int? left, Vector2Int? right)
        {
            State = state;
            Reason = reason;
            Left = left;
            Right = right;
        }

        public static G0PixelLine Unknown(G0Reason reason) => new G0PixelLine(G0LineState.Unknown, reason, null, null);
        public static G0PixelLine Absent(G0Reason reason) => new G0PixelLine(G0LineState.Absent, reason, null, null);

        // Physical desktop pixels in Win32 coordinates; right and bottom rectangle edges are exclusive.
        public static G0PixelLine Horizontal(int left, int right, int y) => left < right
            ? new G0PixelLine(G0LineState.Valid, G0Reason.None, new Vector2Int(left, y), new Vector2Int(right, y))
            : Unknown(G0Reason.ClipUnconfirmed);

        // Use the inverse of Camera.projectionMatrix * Camera.worldToCameraMatrix.
        public G0WorldLine ProjectToStage(DesktopRect window, Matrix4x4 inverseViewProjection, Plane stageReferencePlane)
        {
            if (State != G0LineState.Valid)
                return new G0WorldLine(State, Reason, null, null);

            if (!window.Valid || !Left.HasValue || !Right.HasValue ||
                !TryProjectEndpoint(Left.Value, window, inverseViewProjection, stageReferencePlane, out var left) ||
                !TryProjectEndpoint(Right.Value, window, inverseViewProjection, stageReferencePlane, out var right))
                return new G0WorldLine(G0LineState.Unknown, G0Reason.ProjectionUnconfirmed, null, null);

            return new G0WorldLine(G0LineState.Valid, G0Reason.None, left, right);
        }

        private static bool TryProjectEndpoint(Vector2Int pixel, DesktopRect window,
            Matrix4x4 inverseViewProjection, Plane stageReferencePlane, out Vector3 point)
        {
            point = default;
            float x = (float)(2.0 * ((double)pixel.x - window.Left) / window.Width - 1.0);
            float y = (float)(1.0 - 2.0 * ((double)pixel.y - window.Top) / window.Height);

            // CPU clip space starts at -1. An interior sample also works with an infinite far plane.
            Vector4 near = inverseViewProjection * new Vector4(x, y, -1f, 1f);
            Vector4 interior = inverseViewProjection * new Vector4(x, y, 0f, 1f);
            if (!IsFinite(near.w) || !IsFinite(interior.w) || near.w == 0f || interior.w == 0f ||
                (near.w > 0f) != (interior.w > 0f))
                return false;

            var origin = new Vector3(near.x / near.w, near.y / near.w, near.z / near.w);
            var sample = new Vector3(interior.x / interior.w, interior.y / interior.w, interior.z / interior.w);
            if (!IsFinite(origin) || !IsFinite(sample)) return false;

            Vector3 direction = sample - origin;
            float denominator = Vector3.Dot(stageReferencePlane.normal, direction);
            if (!IsFinite(denominator) || denominator == 0f) return false;

            float distance = -stageReferencePlane.GetDistanceToPoint(origin) / denominator;
            if (!IsFinite(distance) || distance < 0f) return false;

            point = origin + direction * distance;
            return IsFinite(point);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
    }

    public readonly struct G0WorldLine
    {
        public readonly G0LineState State;
        public readonly G0Reason Reason;
        public readonly Vector3? Left, Right;

        internal G0WorldLine(G0LineState state, G0Reason reason, Vector3? left, Vector3? right)
        {
            State = state;
            Reason = reason;
            Left = left;
            Right = right;
        }
    }

    public readonly struct G0NativeLines
    {
        public readonly IntPtr Monitor;
        public readonly DesktopRect MonitorBounds;
        public readonly G0PixelLine ScreenBottom, TaskbarTop;
        public G0Occlusion Occlusion => G0Occlusion.Unknown;

        internal G0NativeLines(IntPtr monitor, DesktopRect bounds, G0PixelLine screenBottom, G0PixelLine taskbarTop)
        {
            Monitor = monitor;
            MonitorBounds = bounds;
            ScreenBottom = screenBottom;
            TaskbarTop = taskbarTop;
        }

        internal static G0NativeLines Unknown(G0Reason reason) =>
            new G0NativeLines(IntPtr.Zero, default, G0PixelLine.Unknown(reason), G0PixelLine.Unknown(reason));
    }

    public readonly struct G0StageObservation
    {
        public readonly long Sequence, StopwatchTicks;
        public readonly int ObservationFrame;
        public readonly int? CaptureFrame, CameraInstanceId;
        public readonly G0NativeLines Native;
        public readonly G0PixelLine ClipBottom, EffectiveSupport;
        public readonly long PresentationToken;
        public readonly int? PresentedTextureInstanceId;
        public readonly DesktopRect PresentedWindow, PresentedRegion;
        public readonly Matrix4x4? InverseViewProjection;
        public readonly Plane? StageReferencePlane;
        public readonly G0WorldLine GroundWorld, SeatWorld, ClipWorld;
        public string StageReferencePlaneSource => StageReferencePlane.HasValue ? "authored renderer stage plane" : null;
        public G0LineState WorldProjectionState => GroundWorld.State == G0LineState.Valid ||
            SeatWorld.State == G0LineState.Valid || ClipWorld.State == G0LineState.Valid
            ? G0LineState.Valid : G0LineState.Unknown;
        public G0Reason WorldProjectionReason => WorldProjectionState == G0LineState.Valid
            ? G0Reason.None : G0Reason.ProjectionUnconfirmed;

        internal G0StageObservation(long sequence, long ticks, int frame, int? captureFrame, int? cameraId,
            G0NativeLines native, G0PixelLine clipBottom, G0PixelLine effectiveSupport,
            long presentationToken = 0, int? textureId = null, DesktopRect presentedWindow = default,
            DesktopRect presentedRegion = default, Matrix4x4? inverseViewProjection = null, Plane? stageReferencePlane = null)
        {
            Sequence = sequence;
            StopwatchTicks = ticks;
            ObservationFrame = frame;
            CaptureFrame = captureFrame;
            CameraInstanceId = cameraId;
            Native = native;
            ClipBottom = clipBottom;
            EffectiveSupport = effectiveSupport;
            PresentationToken = presentationToken;
            PresentedTextureInstanceId = textureId;
            PresentedWindow = presentedWindow;
            PresentedRegion = presentedRegion;
            InverseViewProjection = inverseViewProjection;
            StageReferencePlane = stageReferencePlane;

            // An empty window prevents projection when presentation evidence is incomplete.
            var projectionWindow = presentationToken != 0 && inverseViewProjection.HasValue && stageReferencePlane.HasValue
                ? presentedWindow : default;
            var inverse = inverseViewProjection.GetValueOrDefault();
            var plane = stageReferencePlane.GetValueOrDefault();
            GroundWorld = native.ScreenBottom.ProjectToStage(projectionWindow, inverse, plane);
            SeatWorld = native.TaskbarTop.ProjectToStage(projectionWindow, inverse, plane);
            ClipWorld = clipBottom.ProjectToStage(projectionWindow, inverse, plane);
        }
    }
}
