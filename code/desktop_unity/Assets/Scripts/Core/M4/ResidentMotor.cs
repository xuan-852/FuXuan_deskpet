#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // FirstStar and stance layers can observe the active source without
    // submitting goals, handing off control or managing the worker.
    internal interface IResidentMotorState : IMotionStateSource
    {
        M15Balance Balance { get; }
        long ControlEpoch { get; }
        Vector3 Position { get; }
        string Operation { get; }
        bool Suspended { get; }
        double SourceSeconds { get; }
    }

    internal interface IResidentMotorSetup
    {
        bool ExtendedHold { set; }
        bool MeasureChanges { set; }
        bool ReserveResponse { set; }
        M17Recovery Recovery { set; }
        bool DirectFacingGate { set; }
        bool EaseFirstArms { set; }
        bool EaseLaunch { set; }
    }

    // Optional isolated gait diagnostics. A provider without decoded packet
    // metrics returns null for GaitTrace and still supports daily motion.
    internal interface IResidentGaitTrace
    {
        PoseFrame BeforeSupport { get; }
        void ObserveRetarget(BodyPoseCommit metric);
        Vector3 ObservedJoint(int index);
        int Tick { get; }
        bool ObservedPlant { get; }
        float RequestedSpeed { get; }
        int LastRequestId { get; }
        float LastRequestSpeed { get; }
        float RigScale { get; }
        float PacketYaw0Rad { get; }
        float PacketYaw1Rad { get; }
        float SampleYawRad { get; }
    }

    internal interface IResidentMotor : IMotionBackend, IDisposable, IResidentMotorState, IResidentMotorSetup
    {
        M14Feedback Feedback { get; }
        bool SuppressFootLock { get; set; }
        bool Carrying { get; }
        float RequestedHeading { get; }
        int PlanId { get; }
        int RequestedGeneration { get; }
        int PublishedGeneration { get; }
        bool Declined { get; }
        double InferenceMs { get; }
        IResidentGaitTrace GaitTrace { get; }

        bool Warmup();
        void Suspend();
        bool TryResume(float visibleFacing);
        void Listen(long epoch, float visibleYaw);
        void SetGoal(M18Goal proposed);
    }

    internal delegate IResidentMotor ResidentMotorFactory(BodyPoseCommit body, float frontYaw,
        HumanBodyBones[] channels, string root, FirstStarBody review);

    internal static class ResidentMotors
    {
        internal static IResidentMotor M17(BodyPoseCommit body, float frontYaw,
            HumanBodyBones[] channels, string root, FirstStarBody review)
        {
            // The signed sample layout belongs to this provider only.
            if (string.IsNullOrWhiteSpace(root) || !File.Exists(Path.Combine(root,"stance.json")) ||
                !File.Exists(Path.Combine(root,".m17_sample_free")))
                throw new InvalidOperationException("Unavailable or incompatible worker");
            return review == null
                ? new M17Backend(body,frontYaw,channels,root)
                : new M17Backend(body,frontYaw,channels,review);
        }
    }
}
#endif
