using System;
using System.Collections.Generic;
using UnityEngine;

namespace FuXuanPet.Reading.Target
{
    /// <summary>
    /// RD10 — 可撤销空间目标适配器。
    /// 只负责基于宿主注入的空间映射、授权、焦点、文档标识、ControlEpoch 与时效性契约
    /// 输出或清除纯目标数据（ReadingResolvedTarget）；不接传感器、物理引擎、桌面像素或直写骨骼姿态。
    /// </summary>
    public sealed class ReadingTargetAdapter
    {
        private const double DefaultMaxAgeSeconds = 1.5;
        private const double DefaultFutureSkewToleranceSeconds = 0.05;

        private readonly IReadingSpaceMapper _spaceMapper;
        private readonly IReadingHostStateProvider _hostProvider;
        private readonly double _defaultMaxAgeSeconds;
        private readonly double _futureSkewToleranceSeconds;

        private readonly HashSet<string> _retiredRequestsInEpoch = new HashSet<string>(StringComparer.Ordinal);
        private long _retiredBucketEpoch = -1;

        private bool _hasActiveTarget;
        private ReadingResolvedTarget _currentTarget;

        private bool _hasWatermark;
        private long _watermarkEpoch;
        private string _watermarkDocId;
        private string _watermarkRevision;
        private string _watermarkRequestId;
        private long _watermarkFrame;

        private long _lastAcceptedEpoch = -1;
        private long _lastAcceptedFrame;
        private string _lastAcceptedRequestId;
        private ReadingClearReason _lastClearReason = ReadingClearReason.None;
        private long _clearCount;
        private long _mutationVersion;

        public ReadingTargetAdapter(
            IReadingSpaceMapper spaceMapper,
            IReadingHostStateProvider hostProvider,
            double defaultMaxAgeSeconds = DefaultMaxAgeSeconds,
            double futureSkewToleranceSeconds = DefaultFutureSkewToleranceSeconds)
        {
            if (spaceMapper == null) throw new ArgumentNullException("spaceMapper");
            if (hostProvider == null) throw new ArgumentNullException("hostProvider");
            if (!IsFinitePositive(defaultMaxAgeSeconds))
            {
                throw new ArgumentOutOfRangeException("defaultMaxAgeSeconds", "Must be finite and > 0.");
            }
            if (!IsFiniteNonNegative(futureSkewToleranceSeconds))
            {
                throw new ArgumentOutOfRangeException("futureSkewToleranceSeconds", "Must be finite and >= 0.");
            }

            _spaceMapper = spaceMapper;
            _hostProvider = hostProvider;
            _defaultMaxAgeSeconds = defaultMaxAgeSeconds;
            _futureSkewToleranceSeconds = futureSkewToleranceSeconds;
        }

        public ReadingTargetAdapter(
            ReadingSpaceMapFunc mapFunc,
            ReadingHostSnapshotFunc snapshotFunc,
            double defaultMaxAgeSeconds = DefaultMaxAgeSeconds,
            double futureSkewToleranceSeconds = DefaultFutureSkewToleranceSeconds)
            : this(
                new DelegateReadingSpaceMapper(mapFunc),
                new DelegateReadingHostStateProvider(snapshotFunc),
                defaultMaxAgeSeconds,
                futureSkewToleranceSeconds)
        {
        }

        public bool HasActiveTarget
        {
            get { return _hasActiveTarget; }
        }

        public ReadingResolvedTarget CurrentTarget
        {
            get { return _currentTarget; }
        }

        public long LastAcceptedEpoch
        {
            get { return _lastAcceptedEpoch; }
        }

        public long LastAcceptedFrame
        {
            get { return _lastAcceptedFrame; }
        }

        public string LastAcceptedRequestId
        {
            get { return _lastAcceptedRequestId; }
        }

        public ReadingClearReason LastClearReason
        {
            get { return _lastClearReason; }
        }

        public long ClearCount
        {
            get { return _clearCount; }
        }

        public bool TryResolve(ReadingTargetInput input, out ReadingResolvedTarget resolved)
        {
            ReadingTargetRejectReason unused;
            return TryResolve(input, out resolved, out unused);
        }

        public bool TryResolve(
            ReadingTargetInput input,
            out ReadingResolvedTarget resolved,
            out ReadingTargetRejectReason rejectReason)
        {
            resolved = default(ReadingResolvedTarget);

            ReadingHostSnapshot host;
            if (!TryReadValidHostSnapshot(out host, out rejectReason))
            {
                return false;
            }

            // 1. 宿主权威边界优先：撤权、失焦、宿主无有效文档立即清除现有目标
            if (!host.IsAuthorized)
            {
                Clear(ReadingClearReason.Revoked);
                rejectReason = ReadingTargetRejectReason.Unauthorized;
                return false;
            }
            if (!host.IsWindowFocused)
            {
                Clear(ReadingClearReason.FocusLost);
                rejectReason = ReadingTargetRejectReason.FocusLost;
                return false;
            }
            if (!IsNonEmptyToken(host.ActiveDocId) || !IsNonEmptyToken(host.ActiveRevision))
            {
                Clear(ReadingClearReason.DocumentSwitched);
                rejectReason = ReadingTargetRejectReason.InvalidHostContext;
                return false;
            }

            // 若当前已持有目标与宿主文档/代际脱节，立即清掉旧目标
            if (_hasActiveTarget &&
                (_currentTarget.ControlEpoch != host.CurrentControlEpoch ||
                 !string.Equals(_currentTarget.DocId, host.ActiveDocId, StringComparison.Ordinal) ||
                 !string.Equals(_currentTarget.Revision, host.ActiveRevision, StringComparison.Ordinal) ||
                 _currentTarget.SpaceVersion != host.SpaceVersion))
            {
                Clear(_currentTarget.ControlEpoch != host.CurrentControlEpoch
                    ? ReadingClearReason.StaleEpoch
                    : ReadingClearReason.DocumentSwitched);
            }

            // 2. 基础输入与非有限数字检验（拒绝 NaN / Infinity / 非正页码 / 非正帧号）
            if (!IsNonEmptyToken(input.RequestId) ||
                !IsNonEmptyToken(input.DocId) ||
                !IsNonEmptyToken(input.Revision))
            {
                rejectReason = ReadingTargetRejectReason.InvalidInput;
                return false;
            }
            if (input.Page < 1 || input.Frame < 1 || input.ControlEpoch < 0)
            {
                rejectReason = ReadingTargetRejectReason.NonFiniteOrInvalidRange;
                return false;
            }
            if (!IsFiniteNonNegative(input.TimestampSeconds) ||
                !IsFiniteNonNegative(input.MaxAgeSeconds))
            {
                rejectReason = ReadingTargetRejectReason.NonFiniteOrInvalidRange;
                return false;
            }

            // 3. Epoch 与文档一致性校验（过期旧包不覆盖当前，也不伪装生效）
            if (input.ControlEpoch != host.CurrentControlEpoch)
            {
                rejectReason = ReadingTargetRejectReason.StaleEpoch;
                return false;
            }
            if (!string.Equals(input.DocId, host.ActiveDocId, StringComparison.Ordinal) ||
                !string.Equals(input.Revision, host.ActiveRevision, StringComparison.Ordinal))
            {
                rejectReason = ReadingTargetRejectReason.DocumentMismatch;
                return false;
            }

            // 4. 时效校验（过期帧与异常未来时间戳均拒绝；若当前目标已超期则顺带清除）
            if (_hasActiveTarget && host.NowSeconds > _currentTarget.ValidUntilSeconds)
            {
                Clear(ReadingClearReason.Expired);
            }
            double effectiveMaxAge = input.MaxAgeSeconds > 0.0 ? input.MaxAgeSeconds : _defaultMaxAgeSeconds;
            if (input.TimestampSeconds > host.NowSeconds + _futureSkewToleranceSeconds)
            {
                rejectReason = ReadingTargetRejectReason.Expired;
                return false;
            }
            double ageSeconds = host.NowSeconds - input.TimestampSeconds;
            if (ageSeconds > effectiveMaxAge)
            {
                rejectReason = ReadingTargetRejectReason.Expired;
                return false;
            }

            // 5. 乱序与重复帧拦截（同 epoch 下旧 requestId 与同 requestId 下回退/重复帧均拒绝）
            EnsureRetiredBucketEpoch(input.ControlEpoch);
            if (!CheckSequenceAndUpdateRetirement(input, false, out rejectReason))
            {
                return false;
            }

            // 6. 目标隐藏（visible == false）：只要身份、代际、文档与帧序均通过，即使携带坏框也必须推进水位并同步清除
            if (!input.Visible)
            {
                CommitWatermark(input);
                Clear(ReadingClearReason.TargetHidden);
                rejectReason = ReadingTargetRejectReason.TargetHidden;
                return false;
            }

            // 可见时几何与有限范围校验：box 存在则四分量有限且宽高 > 0；point 可为负原点但必须有限；不可双空
            if (!input.HasBox && !input.HasPoint)
            {
                rejectReason = ReadingTargetRejectReason.NonFiniteOrInvalidRange;
                return false;
            }
            if (input.HasBox && !input.Box.IsValidPositiveFinite())
            {
                rejectReason = ReadingTargetRejectReason.NonFiniteOrInvalidRange;
                return false;
            }
            if (input.HasPoint && !input.Point.IsFinite())
            {
                rejectReason = ReadingTargetRejectReason.NonFiniteOrInvalidRange;
                return false;
            }

            // 7. 宿主空间映射（禁止缓存真实桌面像素或使用本机屏幕常量）
            long preMapMutation = _mutationVersion;
            ReadingSpatialProjection projection;
            if (!_spaceMapper.TryMapPhysicalToStage(input, host.SpaceVersion, out projection))
            {
                if (_mutationVersion == preMapMutation)
                {
                    CommitWatermark(input);
                    Clear(ReadingClearReason.TargetHidden);
                    rejectReason = ReadingTargetRejectReason.SpatialMappingFailed;
                }
                else
                {
                    rejectReason = _hasActiveTarget
                        ? ReadingTargetRejectReason.OutOfOrderFrame
                        : ReadingTargetRejectReason.Cleared;
                }
                return false;
            }

            // 7b. 映射返回后提交前强制复核：防止映射回调期间发生重入清除、撤权、失焦、切书、换 epoch、空间版本漂移或过期
            if (_mutationVersion != preMapMutation)
            {
                rejectReason = _hasActiveTarget
                    ? ReadingTargetRejectReason.OutOfOrderFrame
                    : ReadingTargetRejectReason.Cleared;
                return false;
            }

            ReadingHostSnapshot postHost;
            if (!TryReadValidHostSnapshot(out postHost, out rejectReason))
            {
                return false;
            }
            if (!postHost.IsAuthorized)
            {
                Clear(ReadingClearReason.Revoked);
                rejectReason = ReadingTargetRejectReason.Unauthorized;
                return false;
            }
            if (!postHost.IsWindowFocused)
            {
                Clear(ReadingClearReason.FocusLost);
                rejectReason = ReadingTargetRejectReason.FocusLost;
                return false;
            }
            if (!IsNonEmptyToken(postHost.ActiveDocId) || !IsNonEmptyToken(postHost.ActiveRevision))
            {
                Clear(ReadingClearReason.DocumentSwitched);
                rejectReason = ReadingTargetRejectReason.InvalidHostContext;
                return false;
            }
            if (input.ControlEpoch != postHost.CurrentControlEpoch)
            {
                Clear(ReadingClearReason.StaleEpoch);
                rejectReason = ReadingTargetRejectReason.StaleEpoch;
                return false;
            }
            if (!string.Equals(input.DocId, postHost.ActiveDocId, StringComparison.Ordinal) ||
                !string.Equals(input.Revision, postHost.ActiveRevision, StringComparison.Ordinal))
            {
                Clear(ReadingClearReason.DocumentSwitched);
                rejectReason = ReadingTargetRejectReason.DocumentMismatch;
                return false;
            }
            if (postHost.SpaceVersion != host.SpaceVersion)
            {
                Clear(ReadingClearReason.InvalidState);
                rejectReason = ReadingTargetRejectReason.SpatialMappingFailed;
                return false;
            }
            if (input.TimestampSeconds > postHost.NowSeconds + _futureSkewToleranceSeconds ||
                (postHost.NowSeconds - input.TimestampSeconds) > effectiveMaxAge)
            {
                Clear(ReadingClearReason.Expired);
                rejectReason = ReadingTargetRejectReason.Expired;
                return false;
            }

            EnsureRetiredBucketEpoch(input.ControlEpoch);
            if (!CheckSequenceAndUpdateRetirement(input, false, out rejectReason))
            {
                return false;
            }

            if (!IsValidProjection(projection, postHost.SpaceVersion))
            {
                Clear(ReadingClearReason.InvalidState);
                rejectReason = ReadingTargetRejectReason.InvalidSpatialOutput;
                return false;
            }

            // 8. 通过全部边界门禁：提交新水位并输出纯目标数据
            CommitWatermark(input);
            _lastAcceptedEpoch = input.ControlEpoch;
            _lastAcceptedFrame = input.Frame;
            _lastAcceptedRequestId = input.RequestId;

            resolved = new ReadingResolvedTarget
            {
                RequestId = input.RequestId,
                DocId = input.DocId,
                Revision = input.Revision,
                Page = input.Page,
                Frame = input.Frame,
                ControlEpoch = input.ControlEpoch,
                SpaceVersion = projection.SpaceVersion,
                GazePoint = projection.GazePoint,
                BoundsMin = projection.BoundsMin,
                BoundsMax = projection.BoundsMax,
                Occlusion = projection.Occlusion,
                ResolvedAtSeconds = input.TimestampSeconds,
                ValidUntilSeconds = input.TimestampSeconds + effectiveMaxAge
            };

            _currentTarget = resolved;
            _hasActiveTarget = true;
            rejectReason = ReadingTargetRejectReason.None;
            return true;
        }

        /// <summary>
        /// 在每帧消费已有目标前校验宿主权限、焦点、文档、Epoch、空间版本与有效期；任一失效立即清除。
        /// </summary>
        public bool TryValidateActive(out ReadingResolvedTarget active, out ReadingTargetRejectReason invalidReason)
        {
            active = default(ReadingResolvedTarget);

            if (!_hasActiveTarget)
            {
                invalidReason = ReadingTargetRejectReason.Cleared;
                return false;
            }

            ReadingHostSnapshot host;
            if (!TryReadValidHostSnapshot(out host, out invalidReason))
            {
                Clear(ReadingClearReason.InvalidState);
                return false;
            }

            if (!host.IsAuthorized)
            {
                Clear(ReadingClearReason.Revoked);
                invalidReason = ReadingTargetRejectReason.Unauthorized;
                return false;
            }
            if (!host.IsWindowFocused)
            {
                Clear(ReadingClearReason.FocusLost);
                invalidReason = ReadingTargetRejectReason.FocusLost;
                return false;
            }
            if (host.CurrentControlEpoch != _currentTarget.ControlEpoch)
            {
                Clear(ReadingClearReason.StaleEpoch);
                invalidReason = ReadingTargetRejectReason.StaleEpoch;
                return false;
            }
            if (!string.Equals(host.ActiveDocId, _currentTarget.DocId, StringComparison.Ordinal) ||
                !string.Equals(host.ActiveRevision, _currentTarget.Revision, StringComparison.Ordinal))
            {
                Clear(ReadingClearReason.DocumentSwitched);
                invalidReason = ReadingTargetRejectReason.DocumentMismatch;
                return false;
            }
            if (host.SpaceVersion != _currentTarget.SpaceVersion)
            {
                Clear(ReadingClearReason.InvalidState);
                invalidReason = ReadingTargetRejectReason.SpatialMappingFailed;
                return false;
            }
            if (host.NowSeconds > _currentTarget.ValidUntilSeconds)
            {
                Clear(ReadingClearReason.Expired);
                invalidReason = ReadingTargetRejectReason.Expired;
                return false;
            }

            active = _currentTarget;
            invalidReason = ReadingTargetRejectReason.None;
            return true;
        }

        /// <summary>
        /// 同步清除当前持有目标（幂等），供停讲、撤权、切书、失焦与销毁路径立即释放关注点。
        /// </summary>
        public void Clear()
        {
            Clear(ReadingClearReason.Manual);
        }

        public void Clear(ReadingClearReason reason)
        {
            _hasActiveTarget = false;
            _currentTarget = default(ReadingResolvedTarget);
            _lastClearReason = reason;
            _clearCount += 1;
            _mutationVersion += 1;
        }

        private bool TryReadValidHostSnapshot(out ReadingHostSnapshot host, out ReadingTargetRejectReason rejectReason)
        {
            host = default(ReadingHostSnapshot);
            if (!_hostProvider.TryGetSnapshot(out host))
            {
                Clear(ReadingClearReason.InvalidState);
                rejectReason = ReadingTargetRejectReason.InvalidHostContext;
                return false;
            }
            if (!IsFiniteNonNegative(host.NowSeconds) ||
                host.CurrentControlEpoch < 0 ||
                host.SpaceVersion < 0)
            {
                Clear(ReadingClearReason.InvalidState);
                rejectReason = ReadingTargetRejectReason.InvalidHostContext;
                return false;
            }
            rejectReason = ReadingTargetRejectReason.None;
            return true;
        }

        private void EnsureRetiredBucketEpoch(long epoch)
        {
            if (_retiredBucketEpoch != epoch)
            {
                _retiredRequestsInEpoch.Clear();
                _retiredBucketEpoch = epoch;
            }
        }

        private bool CheckSequenceAndUpdateRetirement(
            ReadingTargetInput input,
            bool commitNewRequest,
            out ReadingTargetRejectReason rejectReason)
        {
            if (_retiredRequestsInEpoch.Contains(input.RequestId))
            {
                rejectReason = ReadingTargetRejectReason.OutOfOrderFrame;
                return false;
            }

            if (_hasWatermark &&
                _watermarkEpoch == input.ControlEpoch &&
                string.Equals(_watermarkDocId, input.DocId, StringComparison.Ordinal) &&
                string.Equals(_watermarkRevision, input.Revision, StringComparison.Ordinal) &&
                string.Equals(_watermarkRequestId, input.RequestId, StringComparison.Ordinal))
            {
                if (input.Frame == _watermarkFrame)
                {
                    rejectReason = ReadingTargetRejectReason.DuplicateFrame;
                    return false;
                }
                if (input.Frame < _watermarkFrame)
                {
                    rejectReason = ReadingTargetRejectReason.OutOfOrderFrame;
                    return false;
                }
            }

            if (commitNewRequest && _hasWatermark && !string.Equals(_watermarkRequestId, input.RequestId, StringComparison.Ordinal))
            {
                _retiredRequestsInEpoch.Add(_watermarkRequestId);
            }

            rejectReason = ReadingTargetRejectReason.None;
            return true;
        }

        private void CommitWatermark(ReadingTargetInput input)
        {
            if (_hasWatermark &&
                _watermarkEpoch == input.ControlEpoch &&
                !string.Equals(_watermarkRequestId, input.RequestId, StringComparison.Ordinal))
            {
                _retiredRequestsInEpoch.Add(_watermarkRequestId);
            }

            _hasWatermark = true;
            _watermarkEpoch = input.ControlEpoch;
            _watermarkDocId = input.DocId;
            _watermarkRevision = input.Revision;
            _watermarkRequestId = input.RequestId;
            _watermarkFrame = input.Frame;
            _mutationVersion += 1;
        }

        private static bool IsValidProjection(ReadingSpatialProjection projection, long expectedSpaceVersion)
        {
            if (projection.SpaceVersion != expectedSpaceVersion) return false;
            if (!IsFiniteVector3(projection.GazePoint)) return false;
            if (!IsFiniteVector3(projection.BoundsMin) || !IsFiniteVector3(projection.BoundsMax)) return false;
            if (projection.BoundsMax.x < projection.BoundsMin.x ||
                projection.BoundsMax.y < projection.BoundsMin.y ||
                projection.BoundsMax.z < projection.BoundsMin.z)
            {
                return false;
            }
            if (projection.Occlusion.HasOccluder)
            {
                if (!IsFiniteVector3(projection.Occlusion.BoundsMin) ||
                    !IsFiniteVector3(projection.Occlusion.BoundsMax))
                {
                    return false;
                }
                if (projection.Occlusion.BoundsMax.x < projection.Occlusion.BoundsMin.x ||
                    projection.Occlusion.BoundsMax.y < projection.Occlusion.BoundsMin.y ||
                    projection.Occlusion.BoundsMax.z < projection.Occlusion.BoundsMin.z)
                {
                    return false;
                }
                if (float.IsNaN(projection.Occlusion.MinClearanceMeters) ||
                    float.IsInfinity(projection.Occlusion.MinClearanceMeters) ||
                    projection.Occlusion.MinClearanceMeters < 0f)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsFiniteVector3(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
                   !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
                   !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        private static bool IsNonEmptyToken(string value)
        {
            return !string.IsNullOrEmpty(value) && value.Trim().Length > 0;
        }

        private static bool IsFinitePositive(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0;
        }

        private static bool IsFiniteNonNegative(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0.0;
        }
    }
}
