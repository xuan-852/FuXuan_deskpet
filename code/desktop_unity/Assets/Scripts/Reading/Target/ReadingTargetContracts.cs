using System;
using UnityEngine;

namespace FuXuanPet.Reading.Target
{
    public enum ReadingTargetRejectReason
    {
        None = 0,
        InvalidHostContext = 1,
        Unauthorized = 2,
        FocusLost = 3,
        InvalidInput = 4,
        NonFiniteOrInvalidRange = 5,
        DocumentMismatch = 6,
        StaleEpoch = 7,
        TargetHidden = 8,
        Expired = 9,
        OutOfOrderFrame = 10,
        DuplicateFrame = 11,
        SpatialMappingFailed = 12,
        InvalidSpatialOutput = 13,
        Cleared = 14
    }

    public enum ReadingClearReason
    {
        None = 0,
        Manual = 1,
        Revoked = 2,
        FocusLost = 3,
        DocumentSwitched = 4,
        StaleEpoch = 5,
        TargetHidden = 6,
        Expired = 7,
        InvalidState = 8
    }

    public struct ReadingPhysicalRect
    {
        public float X;
        public float Y;
        public float Width;
        public float Height;

        public ReadingPhysicalRect(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public bool IsFinite()
        {
            return IsFiniteFloat(X) && IsFiniteFloat(Y) && IsFiniteFloat(Width) && IsFiniteFloat(Height);
        }

        public bool IsValidPositiveFinite()
        {
            return IsFinite() && Width > 0f && Height > 0f;
        }

        private static bool IsFiniteFloat(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }

    public struct ReadingPhysicalPoint
    {
        public float X;
        public float Y;

        public ReadingPhysicalPoint(float x, float y)
        {
            X = x;
            Y = y;
        }

        public bool IsFinite()
        {
            return !float.IsNaN(X) && !float.IsInfinity(X) && !float.IsNaN(Y) && !float.IsInfinity(Y);
        }
    }

    /// <summary>
    /// 来自上游 RD04/RD05 契约的目标帧输入：
    /// Target = { requestId, docId, revision, page, box, point, visible, frame }，
    /// 附带发送时的 ControlEpoch 与宿主单调时间戳用于跨端代际与时效校验。
    /// </summary>
    public struct ReadingTargetInput
    {
        public string RequestId;
        public string DocId;
        public string Revision;
        public int Page;
        public bool HasBox;
        public ReadingPhysicalRect Box;
        public bool HasPoint;
        public ReadingPhysicalPoint Point;
        public bool Visible;
        public long Frame;
        public long ControlEpoch;
        public double TimestampSeconds;
        public double MaxAgeSeconds;
    }

    /// <summary>
    /// 宿主注入的权威状态快照：包含授权、焦点、当前文档标识、Bridge ControlEpoch、空间版本与单调时钟。
    /// </summary>
    public struct ReadingHostSnapshot
    {
        public bool IsAuthorized;
        public bool IsWindowFocused;
        public string ActiveDocId;
        public string ActiveRevision;
        public long CurrentControlEpoch;
        public long SpaceVersion;
        public double NowSeconds;
    }

    /// <summary>
    /// 纯几何遮挡/安全净空约束，不包含物理参数、摩擦力或碰撞探针。
    /// </summary>
    public struct ReadingOcclusionConstraint
    {
        public bool HasOccluder;
        public Vector3 BoundsMin;
        public Vector3 BoundsMax;
        public float MinClearanceMeters;
    }

    /// <summary>
    /// 由宿主空间映射器转换后的角色可见空间目标（纯数据，不含设备像素或硬编码显示器常量）。
    /// </summary>
    public struct ReadingSpatialProjection
    {
        public Vector3 GazePoint;
        public Vector3 BoundsMin;
        public Vector3 BoundsMax;
        public ReadingOcclusionConstraint Occlusion;
        public long SpaceVersion;
    }

    /// <summary>
    /// 供下游意图层消费的已校验可撤销目标数据，严禁在此直写骨骼或姿态提交。
    /// </summary>
    public struct ReadingResolvedTarget
    {
        public string RequestId;
        public string DocId;
        public string Revision;
        public int Page;
        public long Frame;
        public long ControlEpoch;
        public long SpaceVersion;
        public Vector3 GazePoint;
        public Vector3 BoundsMin;
        public Vector3 BoundsMax;
        public ReadingOcclusionConstraint Occlusion;
        public double ResolvedAtSeconds;
        public double ValidUntilSeconds;
    }

    /// <summary>
    /// 宿主注入的空间坐标映射契约：将物理屏幕框/点转换为当前角色空间目标。
    /// </summary>
    public interface IReadingSpaceMapper
    {
        bool TryMapPhysicalToStage(ReadingTargetInput input, long expectedSpaceVersion, out ReadingSpatialProjection projection);
    }

    /// <summary>
    /// 宿主注入的授权、焦点、文档与 ControlEpoch 状态源。
    /// </summary>
    public interface IReadingHostStateProvider
    {
        bool TryGetSnapshot(out ReadingHostSnapshot snapshot);
    }

    public delegate bool ReadingSpaceMapFunc(ReadingTargetInput input, long expectedSpaceVersion, out ReadingSpatialProjection projection);
    public delegate bool ReadingHostSnapshotFunc(out ReadingHostSnapshot snapshot);

    public sealed class DelegateReadingSpaceMapper : IReadingSpaceMapper
    {
        private readonly ReadingSpaceMapFunc _mapFunc;

        public DelegateReadingSpaceMapper(ReadingSpaceMapFunc mapFunc)
        {
            if (mapFunc == null) throw new ArgumentNullException("mapFunc");
            _mapFunc = mapFunc;
        }

        public bool TryMapPhysicalToStage(ReadingTargetInput input, long expectedSpaceVersion, out ReadingSpatialProjection projection)
        {
            return _mapFunc(input, expectedSpaceVersion, out projection);
        }
    }

    public sealed class DelegateReadingHostStateProvider : IReadingHostStateProvider
    {
        private readonly ReadingHostSnapshotFunc _snapshotFunc;

        public DelegateReadingHostStateProvider(ReadingHostSnapshotFunc snapshotFunc)
        {
            if (snapshotFunc == null) throw new ArgumentNullException("snapshotFunc");
            _snapshotFunc = snapshotFunc;
        }

        public bool TryGetSnapshot(out ReadingHostSnapshot snapshot)
        {
            return _snapshotFunc(out snapshot);
        }
    }
}
