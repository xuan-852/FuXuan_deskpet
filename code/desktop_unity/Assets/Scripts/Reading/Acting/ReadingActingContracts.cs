using System;
using UnityEngine;
using FuXuanPet.Reading.Target;

namespace FuXuanPet.Reading.Acting
{
    public enum ReadingEngagementMode
    {
        None = 0,
        GazeOnly = 1,
        GazeAndLean = 2,
        GazeAndPoint = 3,
        TurnAndPoint = 4
    }

    public enum ReadingHandPreference
    {
        None = 0,
        Left = 1,
        Right = 2
    }

    public enum ReadingGestureBlockReason
    {
        None = 0,
        HandsBusy = 1,
        Occluded = 2,
        TooClose = 3,
        NoTarget = 4,
        Released = 5
    }

    public enum ReadingIntentPhase
    {
        Idle = 0,
        Engaged = 1,
        Releasing = 2
    }

    public enum ReadingReleaseReason
    {
        None = 0,
        ManualStop = 1,
        FocusLost = 2,
        Unauthorized = 3,
        DocumentSwitched = 4,
        EpochPreempted = 5,
        UserPreempted = 6,
        TargetLostOrHidden = 7,
        Expired = 8,
        InvalidContext = 9
    }

    /// <summary>
    /// 下游身体与注意力层注入的当前身体情境（只读快照，不直写骨骼）。
    /// </summary>
    public struct ReadingBodyContext
    {
        public Vector3 AvatarPosition;
        public Vector3 HeadPosition;
        public Vector3 Forward;
        public Vector3 Up;
        public bool LeftHandBusy;
        public bool RightHandBusy;
        public bool LowerBodyOccupied;
        public float NearDistanceMeters;
        public float ReachComfortableMeters;
        public double NowSeconds;
        public int SpaceVersion;

        public static ReadingBodyContext CreateDefault(
            Vector3 avatarPosition,
            Vector3 headPosition,
            Vector3 forward,
            double nowSeconds,
            int spaceVersion)
        {
            return new ReadingBodyContext
            {
                AvatarPosition = avatarPosition,
                HeadPosition = headPosition,
                Forward = forward,
                Up = new Vector3(0f, 1f, 0f),
                LeftHandBusy = false,
                RightHandBusy = false,
                LowerBodyOccupied = false,
                NearDistanceMeters = 0.28f,
                ReachComfortableMeters = 0.62f,
                NowSeconds = nowSeconds,
                SpaceVersion = spaceVersion
            };
        }
    }

    /// <summary>
    /// 明确的意图撤销边界条件：当任一条件满足时，已有 ReadingIntent 立即退出权威生效并平滑撤回。
    /// </summary>
    public struct ReadingReleaseCondition
    {
        public long RequiredControlEpoch;
        public int RequiredSpaceVersion;
        public string RequiredDocId;
        public string RequiredRevision;
        public string RequestId;
        public double ValidUntilSeconds;
        public bool RequiresAuthorization;
        public bool RequiresWindowFocus;
    }

    /// <summary>
    /// RD11 核心输出契约：由 RD10 有效空间目标生成的纯语义、可撤销身体引导意图。
    /// 不包含固定动作关键帧、不包含 PDF 特判，由既有身体控制链与 BodyPoseCommit 决定具体姿态提交。
    /// </summary>
    public struct ReadingIntent
    {
        public ReadingIntentPhase Phase;
        public ReadingEngagementMode Mode;
        public ReadingHandPreference PreferredHand;
        public ReadingGestureBlockReason GestureBlockReason;
        public ReadingReleaseReason LastReleaseReason;

        public bool HasTarget;
        public bool AllowHandGesture;
        public bool SuggestStanceStep;

        public Vector3 GazePoint;
        public Vector3 HandGuidePoint;
        public Vector3 PointingDirection;
        public Vector3 SuggestedStanceOffset;

        public float DistanceMeters;
        public float YawDegrees;
        public float PitchDegrees;
        public float TargetEngagement;
        public float VisualBlendWeight;

        public ReadingReleaseCondition ReleaseWhen;
    }
}
