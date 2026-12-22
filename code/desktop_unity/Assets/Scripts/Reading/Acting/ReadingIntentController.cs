using System;
using UnityEngine;
using FuXuanPet.Core.M0;
using FuXuanPet.Reading.Target;

namespace FuXuanPet.Reading.Acting
{
    /// <summary>
    /// RD11 可撤销身体引导控制器：
    /// - 从 RD10 ReadingTargetAdapter 获取有效目标，规划 ReadingIntent；
    /// - 在停讲、失焦、撤权、换书或 ControlEpoch/用户抢占时立即退出权威生效，
    ///   同时保持 VisualBlendWeight 平滑回落（身体连续性），直到回归 Idle；
    /// - 可生成 ObservationProposal 交由 FuXuanPet.Core.M0.BodyControl 仲裁，绝不直接写入骨骼。
    /// </summary>
    public sealed class ReadingIntentController
    {
        private const float DefaultBlendInDurationSeconds = 0.16f;
        private const float DefaultReleaseDurationSeconds = 0.28f;

        private readonly ReadingTargetAdapter _targetAdapter;
        private readonly float _blendInDurationSeconds;
        private readonly float _releaseDurationSeconds;

        private ReadingIntent _currentIntent;
        private ReadingIntentPhase _phase = ReadingIntentPhase.Idle;
        private ReadingReleaseReason _lastReleaseReason = ReadingReleaseReason.None;
        private float _blendWeight;
        private long _committedEpoch = -1;
        private long _lastObservedReadVersion;
        private long _plannedFrame;
        private Vector3 _lastGazePoint;
        private Vector3 _lastHandGuidePoint;
        private Vector3 _lastPointingDirection;
        private float _lastYawDegrees;
        private float _lastPitchDegrees;

        public ReadingIntentController(
            ReadingTargetAdapter targetAdapter,
            float blendInDurationSeconds = DefaultBlendInDurationSeconds,
            float releaseDurationSeconds = DefaultReleaseDurationSeconds)
        {
            if (targetAdapter == null) throw new ArgumentNullException("targetAdapter");
            if (float.IsNaN(blendInDurationSeconds) || float.IsInfinity(blendInDurationSeconds) || blendInDurationSeconds <= 0f)
            {
                throw new ArgumentOutOfRangeException("blendInDurationSeconds", "Must be finite and > 0.");
            }
            if (float.IsNaN(releaseDurationSeconds) || float.IsInfinity(releaseDurationSeconds) || releaseDurationSeconds <= 0f)
            {
                throw new ArgumentOutOfRangeException("releaseDurationSeconds", "Must be finite and > 0.");
            }

            _targetAdapter = targetAdapter;
            _blendInDurationSeconds = blendInDurationSeconds;
            _releaseDurationSeconds = releaseDurationSeconds;
        }

        public ReadingIntent CurrentIntent
        {
            get { return _currentIntent; }
        }

        public ReadingIntentPhase Phase
        {
            get { return _phase; }
        }

        public float VisualBlendWeight
        {
            get { return _blendWeight; }
        }

        public ReadingReleaseReason LastReleaseReason
        {
            get { return _lastReleaseReason; }
        }

        /// <summary>
        /// 按渲染/决策步更新阅读意图与平滑权重。
        /// bodyControl: 由宿主提供的当前 BodyControl 仲裁态（可传入 ControlToken 快照）。
        /// </summary>
        public ReadingIntent EvaluateFrame(
            float dtSeconds,
            ReadingBodyContext context,
            ControlToken bodyControlToken,
            bool manualStopRequested = false)
        {
            float safeDt = (!float.IsNaN(dtSeconds) && !float.IsInfinity(dtSeconds) && dtSeconds > 0f)
                ? dtSeconds
                : 0f;

            // 1. 显式停讲或用户抢占（UserGrab / UserDirectCall / Recovering）优先释放权威
            if (manualStopRequested)
            {
                _targetAdapter.Clear(ReadingClearReason.Manual);
                BeginOrStepRelease(ReadingReleaseReason.ManualStop, safeDt);
                return _currentIntent;
            }

            if (bodyControlToken.Authority != ControlAuthority.Autonomous)
            {
                BeginOrStepRelease(ReadingReleaseReason.UserPreempted, safeDt);
                return _currentIntent;
            }

            if (_phase == ReadingIntentPhase.Engaged &&
                _committedEpoch >= 0 &&
                bodyControlToken.Epoch != _committedEpoch)
            {
                BeginOrStepRelease(ReadingReleaseReason.EpochPreempted, safeDt);
                return _currentIntent;
            }

            // 2. 向 RD10 核对当前目标是否仍然合法（权限/焦点/文档/Epoch/有效期）
            ReadingResolvedTarget resolved;
            ReadingTargetRejectReason invalidReason;
            if (!_targetAdapter.TryValidateActive(out resolved, out invalidReason))
            {
                ReadingReleaseReason releaseReason = MapRejectToRelease(invalidReason);
                BeginOrStepRelease(releaseReason, safeDt);
                return _currentIntent;
            }

            // 3. 规划纯几何身体引导意图
            ReadingIntent planned;
            if (!ReadingIntentPlanner.TryPlan(resolved, context, bodyControlToken.Epoch, out planned))
            {
                BeginOrStepRelease(ReadingReleaseReason.InvalidContext, safeDt);
                return _currentIntent;
            }

            // 4. 连续渐入（保持从之前释放残留或新目标起点的平滑衔接，无突跳）
            float stepIn = safeDt / _blendInDurationSeconds;
            _blendWeight = Math.Min(1f, _blendWeight + (safeDt > 0f ? stepIn : 1f));
            _phase = ReadingIntentPhase.Engaged;
            _lastReleaseReason = ReadingReleaseReason.None;
            _committedEpoch = bodyControlToken.Epoch;
            _lastObservedReadVersion += 1;
            _plannedFrame = resolved.Frame;

            _lastGazePoint = planned.GazePoint;
            _lastHandGuidePoint = planned.HandGuidePoint;
            _lastPointingDirection = planned.PointingDirection;
            _lastYawDegrees = planned.YawDegrees;
            _lastPitchDegrees = planned.PitchDegrees;

            planned.Phase = ReadingIntentPhase.Engaged;
            planned.VisualBlendWeight = _blendWeight;
            _currentIntent = planned;
            return _currentIntent;
        }

        /// <summary>
        /// 显式触发释放（例如停讲、切书或宿主关闭面板），立即撤销目标权威并进入平滑回落态。
        /// </summary>
        public ReadingIntent RequestRelease(ReadingReleaseReason reason = ReadingReleaseReason.ManualStop)
        {
            if (reason == ReadingReleaseReason.DocumentSwitched)
            {
                _targetAdapter.Clear(ReadingClearReason.DocumentSwitched);
            }
            else if (reason == ReadingReleaseReason.FocusLost)
            {
                _targetAdapter.Clear(ReadingClearReason.FocusLost);
            }
            else if (reason == ReadingReleaseReason.Unauthorized)
            {
                _targetAdapter.Clear(ReadingClearReason.Revoked);
            }
            else
            {
                _targetAdapter.Clear(ReadingClearReason.Manual);
            }

            BeginOrStepRelease(reason, 0f);
            return _currentIntent;
        }

        /// <summary>
        /// 将当前合法 ReadingIntent 转换为提交给 FuXuanPet.Core.M0.BodyControl 的可撤销 ObservationProposal。
        /// 若当前非 Engaged（如已停讲/正在平滑退出），返回 false 防止向身体通道继续下发新目标。
        /// </summary>
        public bool TryBuildObservationProposal(int spaceVersion, out ObservationProposal proposal)
        {
            proposal = default(ObservationProposal);
            if (_phase != ReadingIntentPhase.Engaged || !_currentIntent.HasTarget)
            {
                return false;
            }

            // Never relabel an intent after a reflow, revoke, or authority change.
            var expected = _currentIntent.ReleaseWhen;
            ReadingResolvedTarget active;
            ReadingTargetRejectReason reason;
            if (spaceVersion != expected.RequiredSpaceVersion ||
                !_targetAdapter.TryValidateActive(out active, out reason) ||
                active.ControlEpoch != expected.RequiredControlEpoch ||
                active.SpaceVersion != spaceVersion || active.Frame != _plannedFrame ||
                active.RequestId != expected.RequestId || active.DocId != expected.RequiredDocId ||
                active.Revision != expected.RequiredRevision)
            {
                BeginOrStepRelease(ReadingReleaseReason.InvalidContext, 0f);
                return false;
            }

            ObservationMode obsMode;
            switch (_currentIntent.Mode)
            {
                case ReadingEngagementMode.TurnAndPoint:
                    obsMode = _currentIntent.SuggestStanceStep
                        ? ObservationMode.Walk
                        : ObservationMode.TurnBody;
                    break;
                case ReadingEngagementMode.GazeAndLean:
                case ReadingEngagementMode.GazeAndPoint:
                    obsMode = Math.Abs(_currentIntent.YawDegrees) > 12f
                        ? ObservationMode.TurnHead
                        : ObservationMode.Glance;
                    break;
                default:
                    obsMode = ObservationMode.Glance;
                    break;
            }

            proposal = new ObservationProposal(
                new StagePoint(_currentIntent.GazePoint, spaceVersion),
                obsMode,
                _currentIntent.ReleaseWhen.ValidUntilSeconds,
                _currentIntent.ReleaseWhen.RequiredControlEpoch,
                _lastObservedReadVersion);
            return true;
        }

        private void BeginOrStepRelease(ReadingReleaseReason reason, float dtSeconds)
        {
            _lastReleaseReason = reason;
            _committedEpoch = -1;

            if (_phase == ReadingIntentPhase.Idle || _blendWeight <= 0f)
            {
                _phase = ReadingIntentPhase.Idle;
                _blendWeight = 0f;
                _currentIntent = new ReadingIntent
                {
                    Phase = ReadingIntentPhase.Idle,
                    Mode = ReadingEngagementMode.None,
                    PreferredHand = ReadingHandPreference.None,
                    GestureBlockReason = ReadingGestureBlockReason.Released,
                    LastReleaseReason = reason,
                    HasTarget = false,
                    AllowHandGesture = false,
                    SuggestStanceStep = false,
                    TargetEngagement = 0f,
                    VisualBlendWeight = 0f
                };
                return;
            }

            float stepOut = dtSeconds / _releaseDurationSeconds;
            _blendWeight = Math.Max(0f, _blendWeight - stepOut);

            if (_blendWeight <= 1e-4f)
            {
                _blendWeight = 0f;
                _phase = ReadingIntentPhase.Idle;
                _currentIntent = new ReadingIntent
                {
                    Phase = ReadingIntentPhase.Idle,
                    Mode = ReadingEngagementMode.None,
                    PreferredHand = ReadingHandPreference.None,
                    GestureBlockReason = ReadingGestureBlockReason.Released,
                    LastReleaseReason = reason,
                    HasTarget = false,
                    AllowHandGesture = false,
                    SuggestStanceStep = false,
                    TargetEngagement = 0f,
                    VisualBlendWeight = 0f
                };
                return;
            }

            // 保持最后的注视与引导方向连续衰减，供下游动作小脑/LookAt 平滑收手回眸，不发生一帧突跳
            _phase = ReadingIntentPhase.Releasing;
            _currentIntent = new ReadingIntent
            {
                Phase = ReadingIntentPhase.Releasing,
                Mode = ReadingEngagementMode.None,
                PreferredHand = ReadingHandPreference.None,
                GestureBlockReason = ReadingGestureBlockReason.Released,
                LastReleaseReason = reason,
                HasTarget = false,
                AllowHandGesture = false,
                SuggestStanceStep = false,
                GazePoint = _lastGazePoint,
                HandGuidePoint = _lastHandGuidePoint,
                PointingDirection = _lastPointingDirection,
                YawDegrees = _lastYawDegrees,
                PitchDegrees = _lastPitchDegrees,
                TargetEngagement = 0f,
                VisualBlendWeight = _blendWeight
            };
        }

        private static ReadingReleaseReason MapRejectToRelease(ReadingTargetRejectReason reason)
        {
            switch (reason)
            {
                case ReadingTargetRejectReason.Unauthorized:
                    return ReadingReleaseReason.Unauthorized;
                case ReadingTargetRejectReason.FocusLost:
                    return ReadingReleaseReason.FocusLost;
                case ReadingTargetRejectReason.DocumentMismatch:
                    return ReadingReleaseReason.DocumentSwitched;
                case ReadingTargetRejectReason.StaleEpoch:
                    return ReadingReleaseReason.EpochPreempted;
                case ReadingTargetRejectReason.Expired:
                    return ReadingReleaseReason.Expired;
                case ReadingTargetRejectReason.TargetHidden:
                case ReadingTargetRejectReason.Cleared:
                case ReadingTargetRejectReason.SpatialMappingFailed:
                    return ReadingReleaseReason.TargetLostOrHidden;
                default:
                    return ReadingReleaseReason.InvalidContext;
            }
        }
    }
}
