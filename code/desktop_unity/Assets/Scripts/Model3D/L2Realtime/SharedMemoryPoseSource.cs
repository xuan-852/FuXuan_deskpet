// Unity-compatible IPoseSource consuming 60 Hz SharedMemory double-buffered physics poses
// with non-blocking staleness/epoch protection and smoothstep fallback to local idle source.
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace FuXuan.RealtimeBridgePoc
{
    public enum BridgeConsumerState
    {
        FallbackLocal = 0,
        BlendingIn = 1,
        Live = 2,
        BlendingOut = 3
    }

    public sealed class LocalIdlePoseSource : IPoseSource
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public void WritePose(PoseFrame frame)
        {
            // Gentle local breathing idle standing pose (System 1 safe fallback).
            float t = (float)_clock.Elapsed.TotalSeconds;
            float breath = (float)Math.Sin(t * 2.0) * 0.02f;
            frame.SetRootPose(new Vec3(0f, 0.85f, 0f), Quat.Identity);
            frame.SetRotation(HumanBodyBones.Chest, Quat.FromEulerXyzRad(breath, 0f, 0f));
            frame.SetRotation(HumanBodyBones.LeftUpperArm, Quat.FromEulerXyzRad(0.05f, 0f, -0.18f));
            frame.SetRotation(HumanBodyBones.RightUpperArm, Quat.FromEulerXyzRad(0.05f, 0f, 0.18f));
            frame.LeftFootContact = 1f;
            frame.RightFootContact = 1f;
            frame.LeftPalmContact = 0f;
        }
    }

    public sealed class SharedMemoryPoseSource : IPoseSource
    {
        // Map 21 of the 23 MuJoCo 3-DOF hinge triplets directly to Unity HumanBodyBones.
        // (Torso + Spine map to Spine/Chest/UpperChest chain; L_Hand/R_Hand fold into Wrist/Hand.)
        private static readonly (int TripletIndex, HumanBodyBones Bone)[] BoneMap =
        {
            (0, HumanBodyBones.LeftUpperLeg),   // L_Hip
            (1, HumanBodyBones.LeftLowerLeg),   // L_Knee
            (2, HumanBodyBones.LeftFoot),       // L_Ankle
            (3, HumanBodyBones.LeftToes),       // L_Toe
            (4, HumanBodyBones.RightUpperLeg),  // R_Hip
            (5, HumanBodyBones.RightLowerLeg),  // R_Knee
            (6, HumanBodyBones.RightFoot),      // R_Ankle
            (7, HumanBodyBones.RightToes),      // R_Toe
            (8, HumanBodyBones.Spine),          // Torso
            (9, HumanBodyBones.Chest),          // Spine
            (10, HumanBodyBones.UpperChest),    // Chest
            (11, HumanBodyBones.Neck),          // Neck
            (12, HumanBodyBones.Head),          // Head
            (13, HumanBodyBones.LeftShoulder),  // L_Thorax
            (14, HumanBodyBones.LeftUpperArm),  // L_Shoulder
            (15, HumanBodyBones.LeftLowerArm),  // L_Elbow
            (16, HumanBodyBones.LeftHand),      // L_Wrist
            (18, HumanBodyBones.RightShoulder), // R_Thorax
            (19, HumanBodyBones.RightUpperArm), // R_Shoulder
            (20, HumanBodyBones.RightLowerArm), // R_Elbow
            (21, HumanBodyBones.RightHand),     // R_Wrist
        };

        private readonly SharedMemoryPoseReader _reader;
        private readonly IPoseSource _fallback;
        private readonly PoseSampleBuffer _sample = new PoseSampleBuffer();
        private readonly PoseFrame _remoteFrame = new PoseFrame();
        private readonly PoseFrame _lastValidRemote = new PoseFrame();
        private readonly PoseFrame _fallbackScratch = new PoseFrame();

        public ulong ExpectedControlEpoch { get; set; }
        public double StaleTimeoutMs { get; set; } = 80.0;
        public double BlendOutDurationMs { get; set; } = 200.0;
        public double BlendInDurationMs { get; set; } = 120.0;
        public bool UseExactJointAxes { get; set; }

        public BridgeConsumerState State { get; private set; } = BridgeConsumerState.FallbackLocal;
        public string LastFallbackReason { get; private set; } = "initial_waiting";
        public ulong LastSeq { get; private set; }
        internal void BeginGeneration(ulong epoch)
        {
            if (State != BridgeConsumerState.FallbackLocal)
                throw new InvalidOperationException("Publisher replacement requires the local fallback");
            ExpectedControlEpoch=epoch;
            LastSeq=0;
        }
        public long LastAcceptedPublishQpc { get; private set; }
        public bool HasValidSample => _hasLastValidRemote;
        internal void CopyLastValidPose(PoseFrame pose) => pose.CopyFrom(_lastValidRemote);
        public long LastValidReadQpc { get; private set; }
        public long FallbackTriggerQpc { get; private set; }
        public double LastFallbackDetectLatencyMs { get; private set; }
        public double LastStaleDetectLatencyMs { get; private set; }

        public int LiveNewFrames { get; private set; }
        public int DuplicatePolls { get; private set; }
        public long DroppedSequences { get; private set; }
        public int EpochRejects { get; private set; }
        public int StaleTransitions { get; private set; }
        public int EofTransitions { get; private set; }
        public int SafetyRejects { get; private set; }
        public List<double> NewFrameLatencyMs { get; } = new List<double>(MaxTimingSamples);
        public List<double> AllLiveAgeMs { get; } = new List<double>(MaxTimingSamples);

        private bool _hasLastValidRemote;
        private ulong _mappedEpoch;
        private long _blendStartQpc;
        private const int MaxTimingSamples = 4096;
        private readonly double _qpcToMs = 1000.0 / SharedMemoryPoseReader.QpcFrequency;

        public SharedMemoryPoseSource(SharedMemoryPoseReader reader, IPoseSource fallback, ulong expectedEpoch = 1)
        {
            _reader = reader;
            _fallback = fallback;
            ExpectedControlEpoch = expectedEpoch;
        }

        public void WritePose(PoseFrame frame)
        {
            ShmReadResult status = _reader.TryReadLatest(_sample);
            long nowQpc = SharedMemoryPoseReader.ReadQpc();

            bool acceptable = false;
            string rejectReason = null;

            if (status == ShmReadResult.Ok)
            {
                bool isValid = (_sample.StatusFlags & SharedMemoryPoseReader.SlotFlagValid) != 0;
                bool isEof = (_sample.StatusFlags & SharedMemoryPoseReader.SlotFlagEof) != 0
                             || (_sample.HeaderFlags & SharedMemoryPoseReader.HdrFlagStoppedCleanly) != 0;
                bool isFallen = (_sample.StatusFlags & SharedMemoryPoseReader.SlotFlagFallen) != 0;
                bool isSafe = (_sample.StatusFlags & SharedMemoryPoseReader.SlotFlagSafetyOk) != 0;

                if (!isValid)
                {
                    rejectReason = "invalid_flag";
                }
                else if (_sample.ControlEpoch != ExpectedControlEpoch)
                {
                    EpochRejects++;
                    rejectReason = "epoch_mismatch";
                }
                else if (isEof)
                {
                    rejectReason = "clean_eof";
                }
                else if (isFallen || !isSafe)
                {
                    SafetyRejects++;
                    rejectReason = isFallen ? "fallen" : "safety_gate_failed";
                }
                else if (_sample.SampleAgeMs < 0.0)
                {
                    rejectReason = "future_publish_timestamp";
                }
                else if (_sample.SampleAgeMs > StaleTimeoutMs)
                {
                    rejectReason = "stale";
                }
                else
                {
                    acceptable = true;
                }
            }

            if (acceptable)
            {
                if (!_hasLastValidRemote || _sample.FrameSeq != LastSeq || _sample.ControlEpoch != _mappedEpoch)
                {
                    MapSampleToPoseFrame(_sample, _remoteFrame, UseExactJointAxes);
                    _lastValidRemote.CopyFrom(_remoteFrame);
                    _hasLastValidRemote = true;
                    _mappedEpoch = _sample.ControlEpoch;
                }
                LastValidReadQpc = nowQpc;
                if (AllLiveAgeMs.Count < MaxTimingSamples)
                    AllLiveAgeMs.Add(_sample.SampleAgeMs);

                if (_sample.FrameSeq > LastSeq)
                {
                    if (LastSeq > 0 && _sample.FrameSeq > LastSeq + 1)
                        DroppedSequences += (long)(_sample.FrameSeq - LastSeq - 1);
                    LastSeq = _sample.FrameSeq;
                    LastAcceptedPublishQpc = _sample.PublishQpc;
                    LiveNewFrames++;
                    if (NewFrameLatencyMs.Count < MaxTimingSamples)
                        NewFrameLatencyMs.Add(_sample.SampleAgeMs);
                }
                else
                {
                    DuplicatePolls++;
                }

                if (State == BridgeConsumerState.FallbackLocal || State == BridgeConsumerState.BlendingOut)
                {
                    State = BridgeConsumerState.BlendingIn;
                    _blendStartQpc = nowQpc;
                }

                if (State == BridgeConsumerState.BlendingIn)
                {
                    double elapsedMs = (nowQpc - _blendStartQpc) * _qpcToMs;
                    float alpha = SmoothStep(elapsedMs / BlendInDurationMs);
                    if (alpha >= 1f)
                    {
                        State = BridgeConsumerState.Live;
                        frame.CopyFrom(_remoteFrame);
                    }
                    else
                    {
                        _fallbackScratch.CaptureRestPose();
                        _fallback.WritePose(_fallbackScratch);
                        frame.CopyFrom(_fallbackScratch);
                        frame.BlendLocalPoseFrom(_remoteFrame, alpha);
                    }
                }
                else
                {
                    frame.CopyFrom(_remoteFrame);
                }
                return;
            }

            // Unacceptable or missing frame -> non-blocking smoothstep fallback!
            if (State == BridgeConsumerState.Live || State == BridgeConsumerState.BlendingIn)
            {
                State = _hasLastValidRemote ? BridgeConsumerState.BlendingOut : BridgeConsumerState.FallbackLocal;
                _blendStartQpc = nowQpc;
                FallbackTriggerQpc = nowQpc;
                LastFallbackReason = rejectReason ?? status.ToString();
                if (rejectReason == "stale")
                {
                    LastFallbackReason = $"stale({_sample.SampleAgeMs:F1}ms>{StaleTimeoutMs:F0}ms)";
                    StaleTransitions++;
                    LastStaleDetectLatencyMs = _sample.SampleAgeMs;
                    LastFallbackDetectLatencyMs = LastStaleDetectLatencyMs;
                }
                else if (rejectReason == "clean_eof")
                {
                    EofTransitions++;
                    LastFallbackDetectLatencyMs = (nowQpc - _sample.PublishQpc) * _qpcToMs;
                }
                else
                {
                    LastFallbackDetectLatencyMs = _sample.PublishQpc > 0
                        ? (nowQpc - _sample.PublishQpc) * _qpcToMs
                        : 0.0;
                }
            }

            if (State == BridgeConsumerState.BlendingOut && _hasLastValidRemote)
            {
                double elapsedMs = (nowQpc - _blendStartQpc) * _qpcToMs;
                float alpha = SmoothStep(elapsedMs / BlendOutDurationMs);
                _fallbackScratch.CaptureRestPose();
                _fallback.WritePose(_fallbackScratch);
                if (alpha >= 1f)
                {
                    State = BridgeConsumerState.FallbackLocal;
                    frame.CopyFrom(_fallbackScratch);
                }
                else
                {
                    frame.CopyFrom(_lastValidRemote);
                    frame.BlendLocalPoseFrom(_fallbackScratch, alpha);
                }
                return;
            }

            State = BridgeConsumerState.FallbackLocal;
            _fallback.WritePose(frame);
        }

        private static void MapSampleToPoseFrame(PoseSampleBuffer s, PoseFrame dst, bool exactJointAxes)
        {
            dst.CaptureRestPose();
            // Right-handed MuJoCo Z-up (x, y, z) -> Left-handed Unity Y-up (-y, z, x)
            var rootPosUnity = new Vec3(-s.RootPosMuJoCo.Y, s.RootPosMuJoCo.Z, s.RootPosMuJoCo.X);
            var rq = s.RootQuatMuJoCo;
            var rootRotUnity = Quat.Normalize(new Quat(rq.Y, -rq.Z, -rq.X, rq.W));
            dst.SetRootPose(rootPosUnity, rootRotUnity);

            float[] q = s.JointQpos;
            for (int i = 0; i < BoneMap.Length; i++)
            {
                int baseIdx = BoneMap[i].TripletIndex * 3;
                // Convert local joint axis angles into Unity left-handed bone space
                float rx = q[baseIdx];
                float ry = q[baseIdx + 1];
                float rz = q[baseIdx + 2];
                if (exactJointAxes)
                {
                    var local = Quat.FromEulerXyzRad(rx, ry, rz);
                    dst.SetRotation(BoneMap[i].Bone, new Quat(local.Y, -local.Z, -local.X, local.W));
                }
                else
                {
                    dst.SetRotation(BoneMap[i].Bone, Quat.FromEulerXyzRad(ry, -rz, -rx));
                }
            }

            dst.LeftFootContact = Clamp01(s.LeftFootLoadN / 25f);
            dst.RightFootContact = Clamp01(s.RightFootLoadN / 25f);
            dst.LeftPalmContact = Clamp01(s.LeftPalmLoadN / 25f);
        }

        private static float SmoothStep(double x)
        {
            if (x <= 0.0) return 0f;
            if (x >= 1.0) return 1f;
            float t = (float)x;
            return t * t * (3f - 2f * t);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
