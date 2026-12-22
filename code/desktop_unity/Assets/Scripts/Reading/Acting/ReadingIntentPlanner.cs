using System;
using UnityEngine;
using FuXuanPet.Reading.Target;

namespace FuXuanPet.Reading.Acting
{
    /// <summary>
    /// 纯几何与人机工效意图规划器：
    /// 根据 RD10 已校验目标与当前身体上下文计算连续方向角、左右手偏好、遮挡/近距降级及净空指向点，
    /// 绝不写固定关键帧脚本、绝不硬编码特定文本或屏幕分辨率、绝不直写骨骼。
    /// </summary>
    public static class ReadingIntentPlanner
    {
        private const float DefaultNearDistance = 0.28f;
        private const float DefaultReachComfortable = 0.62f;
        private const float TurnBodyYawThresholdDeg = 22f;
        private const float LeanYawThresholdDeg = 10f;
        private const float HandOffsetBackMeters = 0.14f;
        private const float HandOffsetDownMeters = 0.035f;
        private const float HandOffsetSideMeters = 0.045f;
        private const float CrossBodyLimitMeters = 0.16f;
        private const float Rad2Deg = 57.2957795f;

        public static bool TryPlan(
            ReadingResolvedTarget target,
            ReadingBodyContext context,
            long activeControlEpoch,
            out ReadingIntent intent)
        {
            intent = default(ReadingIntent);

            if (target.ControlEpoch != activeControlEpoch || target.SpaceVersion != context.SpaceVersion ||
                !IsFiniteVector3(target.GazePoint) ||
                !IsFiniteVector3(target.BoundsMin) ||
                !IsFiniteVector3(target.BoundsMax) ||
                !IsFiniteVector3(context.HeadPosition) ||
                !IsFiniteVector3(context.AvatarPosition) ||
                !IsFiniteVector3(context.Forward) ||
                !IsFiniteVector3(context.Up))
            {
                return false;
            }

            Vector3 up = NormalizeSafe(context.Up, new Vector3(0f, 1f, 0f));
            Vector3 forward = NormalizeSafe(ProjectOnPlane(context.Forward, up), new Vector3(0f, 0f, 1f));
            // 左手坐标系下 Cross(Up=(0,1,0), Forward=(0,0,1)) = (1,0,0) 即角色右侧
            Vector3 right = NormalizeSafe(Cross(up, forward), new Vector3(1f, 0f, 0f));

            Vector3 delta = Subtract(target.GazePoint, context.HeadPosition);
            float distance = Magnitude(delta);
            if (float.IsNaN(distance) || float.IsInfinity(distance) || distance < 1e-4f)
            {
                return false;
            }

            float lateral = Dot(delta, right);
            float vertical = Dot(delta, up);
            float forwardDist = Dot(delta, forward);
            float planarForward = (float)Math.Sqrt(Math.Max(1e-8f, forwardDist * forwardDist + lateral * lateral));

            float yawDeg = (float)Math.Atan2(lateral, Math.Max(1e-4f, forwardDist)) * Rad2Deg;
            float pitchDeg = (float)Math.Atan2(vertical, planarForward) * Rad2Deg;

            float nearThreshold = IsFinitePositive(context.NearDistanceMeters)
                ? context.NearDistanceMeters
                : DefaultNearDistance;
            float reachComfort = IsFinitePositive(context.ReachComfortableMeters)
                ? context.ReachComfortableMeters
                : DefaultReachComfortable;

            // 选择习惯用侧并判断手部占用、遮挡与近距降级
            ReadingGestureBlockReason blockReason;
            ReadingHandPreference desiredHand = SelectHandForTarget(
                lateral,
                context.LeftHandBusy,
                context.RightHandBusy,
                out blockReason);

            if (blockReason == ReadingGestureBlockReason.None && distance < nearThreshold)
            {
                desiredHand = ReadingHandPreference.None;
                blockReason = ReadingGestureBlockReason.TooClose;
            }

            if (blockReason == ReadingGestureBlockReason.None &&
                IsCorridorOccluded(context.HeadPosition, target.GazePoint, target.Occlusion))
            {
                desiredHand = ReadingHandPreference.None;
                blockReason = ReadingGestureBlockReason.Occluded;
            }

            bool allowHand = desiredHand != ReadingHandPreference.None && blockReason == ReadingGestureBlockReason.None;
            bool needTurnOrStep = distance > reachComfort || Math.Abs(yawDeg) > TurnBodyYawThresholdDeg;
            bool suggestStep = needTurnOrStep && !context.LowerBodyOccupied && distance > reachComfort;

            ReadingEngagementMode mode;
            if (!allowHand)
            {
                mode = Math.Abs(yawDeg) > LeanYawThresholdDeg
                    ? ReadingEngagementMode.GazeAndLean
                    : ReadingEngagementMode.GazeOnly;
            }
            else if (needTurnOrStep)
            {
                mode = ReadingEngagementMode.TurnAndPoint;
            }
            else
            {
                mode = ReadingEngagementMode.GazeAndPoint;
            }

            // 构建不遮挡句子的手势引导点：位于目标前方偏回角色侧，并避开文本包围盒与遮挡区
            Vector3 toTargetUnit = Scale(delta, 1f / distance);
            Vector3 sideShift = desiredHand == ReadingHandPreference.Right
                ? Scale(right, HandOffsetSideMeters)
                : (desiredHand == ReadingHandPreference.Left ? Scale(right, -HandOffsetSideMeters) : default(Vector3));

            float pullBack = Math.Min(HandOffsetBackMeters, distance * 0.42f);
            Vector3 clearancePush = ComputeOcclusionClearance(target.BoundsMin, target.BoundsMax, target.Occlusion, up, toTargetUnit);

            Vector3 handGuide = Subtract(target.GazePoint, Scale(toTargetUnit, pullBack));
            handGuide = Subtract(handGuide, Scale(up, HandOffsetDownMeters));
            handGuide = Add(handGuide, sideShift);
            handGuide = Add(handGuide, clearancePush);

            Vector3 pointVec = Subtract(target.GazePoint, handGuide);
            Vector3 pointDir = NormalizeSafe(pointVec, toTargetUnit);

            Vector3 stanceOffset = default(Vector3);
            if (suggestStep)
            {
                float excess = Math.Max(0f, distance - reachComfort);
                float stepLateral = Clamp(-0.22f, 0.22f, lateral * 0.45f);
                float stepForward = Clamp(-0.12f, 0.18f, excess * 0.55f);
                stanceOffset = Add(Scale(right, stepLateral), Scale(forward, stepForward));
            }

            intent = new ReadingIntent
            {
                Phase = ReadingIntentPhase.Engaged,
                Mode = mode,
                PreferredHand = desiredHand,
                GestureBlockReason = blockReason,
                LastReleaseReason = ReadingReleaseReason.None,
                HasTarget = true,
                AllowHandGesture = allowHand,
                SuggestStanceStep = suggestStep,
                GazePoint = target.GazePoint,
                HandGuidePoint = handGuide,
                PointingDirection = pointDir,
                SuggestedStanceOffset = stanceOffset,
                DistanceMeters = distance,
                YawDegrees = yawDeg,
                PitchDegrees = pitchDeg,
                TargetEngagement = allowHand ? 1.0f : 0.72f,
                VisualBlendWeight = 1.0f,
                ReleaseWhen = new ReadingReleaseCondition
                {
                    RequiredControlEpoch = activeControlEpoch,
                    RequiredSpaceVersion = context.SpaceVersion,
                    RequiredDocId = target.DocId,
                    RequiredRevision = target.Revision,
                    RequestId = target.RequestId,
                    ValidUntilSeconds = target.ValidUntilSeconds,
                    RequiresAuthorization = true,
                    RequiresWindowFocus = true
                }
            };
            return true;
        }

        private static ReadingHandPreference SelectHandForTarget(
            float lateral,
            bool leftBusy,
            bool rightBusy,
            out ReadingGestureBlockReason blockReason)
        {
            blockReason = ReadingGestureBlockReason.None;
            if (leftBusy && rightBusy)
            {
                blockReason = ReadingGestureBlockReason.HandsBusy;
                return ReadingHandPreference.None;
            }

            bool preferRight = lateral >= 0f;
            if (preferRight)
            {
                if (!rightBusy) return ReadingHandPreference.Right;
                // 右手忙时若目标未大幅偏右，可用左手代指；否则退回纯注视避免大幅跨身挡字
                if (lateral <= CrossBodyLimitMeters) return ReadingHandPreference.Left;
                blockReason = ReadingGestureBlockReason.HandsBusy;
                return ReadingHandPreference.None;
            }

            if (!leftBusy) return ReadingHandPreference.Left;
            if (lateral >= -CrossBodyLimitMeters) return ReadingHandPreference.Right;
            blockReason = ReadingGestureBlockReason.HandsBusy;
            return ReadingHandPreference.None;
        }

        private static bool IsCorridorOccluded(
            Vector3 headPos,
            Vector3 gazePoint,
            ReadingOcclusionConstraint occlusion)
        {
            if (!occlusion.HasOccluder) return false;
            // 若遮挡物在水平和垂直上严格包住注视中心近场通道，且净空门限大于安全余量则保守回退纯注视
            bool centerInsideX = gazePoint.x >= occlusion.BoundsMin.x && gazePoint.x <= occlusion.BoundsMax.x;
            bool centerInsideY = gazePoint.y >= occlusion.BoundsMin.y && gazePoint.y <= occlusion.BoundsMax.y;
            float zSpan = Math.Abs(gazePoint.z - headPos.z);
            bool blocksFront = occlusion.BoundsMax.z <= gazePoint.z + 0.01f && occlusion.BoundsMin.z >= Math.Min(headPos.z, gazePoint.z) - 0.02f;
            return centerInsideX && centerInsideY && blocksFront && zSpan > 0.05f && occlusion.MinClearanceMeters >= 0.04f;
        }

        private static Vector3 ComputeOcclusionClearance(
            Vector3 boundsMin,
            Vector3 boundsMax,
            ReadingOcclusionConstraint occlusion,
            Vector3 up,
            Vector3 toTarget)
        {
            float boxHalfHeight = Math.Max(0.01f, (boundsMax.y - boundsMin.y) * 0.5f);
            float clearance = occlusion.HasOccluder ? Math.Max(0.01f, occlusion.MinClearanceMeters) : 0.01f;
            // 将指向点额外微落于文本框底缘下方，防止指尖压住阅读文字行
            Vector3 dropBelowText = Scale(up, -(boxHalfHeight + clearance));
            Vector3 stepBack = Scale(toTarget, -clearance);
            return Add(dropBelowText, stepBack);
        }

        private static Vector3 Add(Vector3 a, Vector3 b)
        {
            return new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        }

        private static Vector3 Subtract(Vector3 a, Vector3 b)
        {
            return new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        }

        private static Vector3 Scale(Vector3 v, float s)
        {
            return new Vector3(v.x * s, v.y * s, v.z * s);
        }

        private static float Dot(Vector3 a, Vector3 b)
        {
            return a.x * b.x + a.y * b.y + a.z * b.z;
        }

        private static Vector3 Cross(Vector3 a, Vector3 b)
        {
            return new Vector3(
                a.y * b.z - a.z * b.y,
                a.z * b.x - a.x * b.z,
                a.x * b.y - a.y * b.x);
        }

        private static float Magnitude(Vector3 v)
        {
            return (float)Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
        }

        private static Vector3 NormalizeSafe(Vector3 v, Vector3 fallback)
        {
            float m = Magnitude(v);
            if (float.IsNaN(m) || float.IsInfinity(m) || m < 1e-5f) return fallback;
            return Scale(v, 1f / m);
        }

        private static Vector3 ProjectOnPlane(Vector3 v, Vector3 planeNormal)
        {
            float d = Dot(v, planeNormal);
            return Subtract(v, Scale(planeNormal, d));
        }

        private static float Clamp(float min, float max, float val)
        {
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }

        private static bool IsFiniteVector3(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
                   !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
                   !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        private static bool IsFinitePositive(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v) && v > 0f;
        }
    }
}
