using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;
using FuXuanPet.Core.M0;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    internal sealed class NeuralActionChunkSource : IMotionBackend, IDisposable
    {
        private const int PoseSize = 134, HistoryFrames = 8, FutureFrames = 16;
        private const float FrameSeconds = 1f / 30f;
        private static readonly HumanBodyBones[] Bones = {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes
        };

        [Serializable]
        private sealed class Manifest
        {
            public int schema_version, fps, pose_dim, cond_dim, hist_len, fut_len, exec_len;
            public bool normalization_baked_in;
            public string model_file, sha256, condition_schema, execution_policy;
            public string[] bone_order;
            public float[] daily_defaults;
            public bool heading_feedback_v1;
        }

        private readonly MotionMatchingProvider _fallback;
        private System.Random _random = new System.Random();
        private float[] _auditCondition;
        internal float[] AuditHistory { get; private set; }
        internal float[] AuditNoise { get; private set; }
        internal float[] AuditPreviousDisplay { get; private set; }
        internal int AuditRevision => _jobRevision;
        // Research-only observation. Never change acceptance or consume a job early.
        internal int AuditStarts, AuditCompleted, AuditLate, AuditAccepted, AuditDiscarded;
        internal double AuditLastMs;
        internal float AuditMix => _blend;
        internal float AuditArmMix => _blend * _idleArmWeight;
        internal bool AuditHasFuture => _future != null;
        // Optional read-only comparison for a recorded V1 tick. Never supply
        // the alternate arm pose to Current, the model history or its seed.
        private Quaternion?[] _auditArms;
        private bool _auditArmsCurrent;
        internal void ObserveArmGate()
        {
            if (AuditV1) _auditArms ??= new Quaternion?[(int)HumanBodyBones.LastBone];
        }

        internal bool TryUngatedArm(HumanBodyBones bone, out Quaternion q)
        {
            q = default;
            if (_disposed || !_auditArmsCurrent || (uint)bone >= (uint)_auditArms.Length ||
                !_auditArms[(int)bone].HasValue) return false;
            q = _auditArms[(int)bone].Value;
            return true;
        }

        private float[] _auditInitialHistory;
        private float[][] _auditReplayNoise;
        private int _auditAcceptedBlocks;
        internal void SetAuditReplay(float[] history, float[][] noise)
        {
            _auditInitialHistory = history;
            _auditReplayNoise = noise;
            _auditAcceptedBlocks = 0;
        }
        internal float LocalTurnRate { get; set; }
        internal bool UseExplicitTurnRate { get; set; }
        private LocomotionIntent _auditIntent;
        internal Action<float[], float[], LocomotionIntent> AuditChunk;
        internal void SetAuditSeed(int seed) => _random = new System.Random(seed);
        private readonly float[] _history = new float[HistoryFrames * PoseSize];
        private readonly bool _headingFeedback;
        private readonly float[] _dailyDefaults;
        private float _headingError, _plannedHistoryYaw, _historyTargetYaw, _nominalYawRate;
        private bool _reportedHeadingCorrection;
        private Task<(float[] Pose, float[] Feedback, long Completed)> _job;
        private IntPtr _model;
        private ControlToken _control;
        // A study may explicitly stage a single stationary listening turn.
        // Default direct calls still relinquish the entire pose to matching.
        private long _auditListenEpoch = -1;
        private float _auditListenYaw;
        private bool AuditListening => _control.Authority == ControlAuthority.UserDirectCall &&
            _control.Epoch == _auditListenEpoch;
        internal bool AuditV1 => _dailyDefaults == null;

        internal bool StageAuditListener(ControlToken token, float yaw)
        {
            if (_disposed || !AuditV1 || !_fallback.Listen(token, yaw)) return false;
            _auditListenEpoch = token.Epoch;
            _auditListenYaw = Mathf.Clamp(yaw, -36f, 36f);
            return true;
        }

        private LocomotionIntent _intent;
        private float[] _future;
        private float[] _ready;
        private float[] _futureFeedback, _readyFeedback;
        private int _frame;
        private int _revision, _jobRevision;
        private float _carry, _blend, _idleArmWeight;
        private long _started;
        private bool _reported;
        private int _presentedChunks;
        public string Fault { get; private set; }
        public ActionChunk Current { get; } = new ActionChunk(Bones);
        public bool Settled => _fallback.Settled;
        // Neural pose layers leave root motion and support with the matching source.
        // Precise target conditioning is not part of the neural input contract.
        public MotionCapabilities Capabilities => _fallback.Capabilities & ~MotionCapabilities.PreciseStop;
        public LocomotionPhase Phase => _fallback.Phase;
        private bool _seeded, _disposed;
        public BackendStatus Status => _disposed ? BackendStatus.Disposed : Fault != null ? BackendStatus.Faulted :
            _seeded ? BackendStatus.Ready : BackendStatus.Unseeded;
        private MotionBodyState _bodyState;
        public MotionBodyState BodyState => Status == BackendStatus.Ready ? _bodyState : default;

        private NeuralActionChunkSource(MotionMatchingProvider fallback, IntPtr model, bool headingFeedback,
            float[] dailyDefaults)
        {
            _fallback = fallback;
            _control = fallback.Control;
            _model = model;
            _headingFeedback = headingFeedback;
            _dailyDefaults = dailyDefaults;
        }

        public static NeuralActionChunkSource Load(string directory, MotionMatchingProvider fallback)
        {
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Path.Combine(directory, "model_manifest.json")));
            bool v1 = manifest?.cond_dim == 12 && manifest.condition_schema == "local-trajectory-0.2-0.4-0.6-v1";
            bool v2 = manifest?.cond_dim == 18 && manifest.condition_schema == "local-trajectory-daily-v2" &&
                manifest.execution_policy == "stationary_root_pose_continuity_v1" && ValidDailyDefaults(manifest.daily_defaults);
            if (manifest == null || manifest.schema_version != 1 || manifest.fps != 30 ||
                manifest.hist_len != HistoryFrames || manifest.fut_len != FutureFrames || manifest.exec_len != HistoryFrames ||
                manifest.pose_dim != PoseSize || !(v1 || v2) || !manifest.normalization_baked_in ||
                manifest.bone_order == null || manifest.bone_order.Length != Bones.Length ||
                string.IsNullOrEmpty(manifest.model_file) || Path.GetFileName(manifest.model_file) != manifest.model_file)
                throw new InvalidDataException("Unsupported motion model manifest.");
            for (int i = 0; i < Bones.Length; i++)
                if (manifest.bone_order[i] != Bones[i].ToString()) throw new InvalidDataException("Motion bone order mismatch.");
            string path = Path.Combine(directory, manifest.model_file);
            long length = new FileInfo(path).Length;
            if (length <= 0 || length > 128 * 1024 * 1024) throw new InvalidDataException("Unsupported motion model size.");
            byte[] bytes = File.ReadAllBytes(path);
            using (SHA256 sha = SHA256.Create())
                if (!string.Equals(BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", ""), manifest.sha256,
                    StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Motion model SHA-256 mismatch.");
            IntPtr model = v2 ? FxMotionOpenStabilizedV2(bytes, bytes.Length) : FxMotionOpen(bytes, bytes.Length);
            if (model == IntPtr.Zero) throw new InvalidDataException("ONNX Runtime could not open the motion model.");
            return new NeuralActionChunkSource(fallback, model, manifest.heading_feedback_v1,
                v2 ? manifest.daily_defaults : null);
        }

        private static bool ValidDailyDefaults(float[] values)
        {
            if (values == null || values.Length != 6) return false;
            for (int i = 0; i < values.Length; i++)
                if (!(values[i] >= (i == 3 || i == 4 ? -1f : 0f) && values[i] <= (i == 0 ? 1.2f : 1f)))
                    return false;
            return true;
        }

        public void Seed(ActionChunk outgoing, float facing)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(NeuralActionChunkSource));
            _bodyState = default;
            _fallback.Seed(outgoing, facing);
            _intent = new LocomotionIntent(Vector3.zero, facing, _control.Epoch);
            Invalidate();
            if (outgoing != Current) WriteFallback();
            Current.Yaw = facing;
            Current.YawDelta = 0f;
            Current.Translation = Vector3.zero;
            Current.FootContact = 0;
            if (outgoing != null && outgoing != Current)
            {
                CopyRotations(outgoing);
                Current.Hips = outgoing.Hips;
            }
            FillHistory();
            _seeded = true;
        }

        public bool Submit(LocomotionIntent intent)
        {
            if (_disposed || AuditListening) return false;
            if (!_fallback.Submit(intent)) return false;
            if ((intent.Velocity - _intent.Velocity).sqrMagnitude > .025f ||
                Mathf.Abs(Mathf.DeltaAngle(_intent.Facing, intent.Facing)) > 12f) Invalidate();
            _intent = intent;
            return true;
        }

        public void ObserveControl(ControlToken token)
        {
            if (_disposed) return;
            _fallback.ObserveControl(token);
            token = _fallback.Control;
            if (token.Epoch == _control.Epoch) return;
            _bodyState = default;
            _control = token;
            Current.ControlEpoch = token.Epoch;
            _intent = new LocomotionIntent(Vector3.zero, AuditListening ? _auditListenYaw : 0f, token.Epoch);
            Invalidate();
        }

        public void Advance(float deltaTime)
        {
            _auditArmsCurrent = false;
            if (_disposed) return;
            _fallback.Advance(deltaTime);
            _bodyState = _fallback.BodyState;
            if (!(deltaTime > 0f) || float.IsInfinity(deltaTime))
            {
                Current.Translation = Vector3.zero;
                Current.YawDelta = 0f;
                return;
            }
            if (_job != null && _job.IsCompleted)
            {
                var result = _job.GetAwaiter().GetResult();
                AuditCompleted++;
                AuditLastMs = (result.Completed - _started) * 1000d / Stopwatch.Frequency;
                if (_jobRevision != _revision) AuditLate++;
                _job = null;
                if (_jobRevision == _revision)
                {
                    if ((result.Completed - _started) / (double)Stopwatch.Frequency > .25)
                        Fault = "inference deadline exceeded";
                    else if (result.Pose == null)
                        Fault = "inference failed or returned an invalid pose";
                    else
                    {
                        _ready = result.Pose;
                        _readyFeedback = result.Feedback;
                    }
                }
            }
            if (_job != null && (Stopwatch.GetTimestamp() - _started) / (double)Stopwatch.Frequency > .25)
                Fault = "inference deadline exceeded";
            WriteFallback();
            if (Fault != null || (_control.Authority != ControlAuthority.Autonomous && !AuditListening)) return;

            if ((_future == null || _frame >= HistoryFrames) && _ready != null)
            {
                _future = _ready;
                _futureFeedback = _readyFeedback;
                _ready = null;
                _readyFeedback = null;
                _frame = 0;
                _presentedChunks++;
                AuditAccepted++;
                AuditChunk?.Invoke(_auditCondition, _future, _auditIntent);
                if (_auditReplayNoise != null) _auditAcceptedBlocks++;
                if (ChatManager.IsTestMode && _presentedChunks % 60 == 0)
                    UnityEngine.Debug.Log($"[NeuralMotion] presented {_presentedChunks} chunks");
            }

            if (_future != null)
            {
                bool predictionCurrent = _frame < HistoryFrames;
                _blend = Mathf.MoveTowards(_blend, predictionCurrent ? .92f : 0f, deltaTime * 4f);
                bool travelling = _intent.Velocity.sqrMagnitude > 0f ||
                    !_fallback.Settled || _fallback.CurrentKind != MotionKind.Idle;
                _idleArmWeight = Mathf.MoveTowards(_idleArmWeight, travelling ? 0f : 1f, deltaTime * 8f);
                int offset = Mathf.Min(_frame, HistoryFrames - 1) * PoseSize;
                _auditArmsCurrent = _auditArms != null && predictionCurrent && _blend > 0f;
                BlendNeuralPose(offset);
                if (!_reported)
                {
                    _reported = true;
                    UnityEngine.Debug.Log("[NeuralMotion] neural pose committed");
                }
                _carry += deltaTime;
                while (_carry >= FrameSeconds && _frame < HistoryFrames)
                {
                    _carry -= FrameSeconds;
                    _frame++;
                }
            }
            if (_job == null && _ready == null && (_future == null || _frame >= 6)) Schedule();
        }

        private void BlendNeuralPose(int offset)
        {
            // Keep pelvis, legs and support in the same phase as the provider moving
            // the desktop root. Moving arms share that gait's counter-swing.
            float arms = _blend * _idleArmWeight;
            for (int joint = 0; joint < Bones.Length; joint++)
            {
                switch (Bones[joint])
                {
                    case HumanBodyBones.Spine:
                    case HumanBodyBones.Chest:
                    case HumanBodyBones.Neck:
                    case HumanBodyBones.Head:
                        BlendJoint(joint, offset, _blend);
                        break;
                    case HumanBodyBones.LeftShoulder:
                    case HumanBodyBones.LeftUpperArm:
                    case HumanBodyBones.LeftLowerArm:
                    case HumanBodyBones.LeftHand:
                    case HumanBodyBones.RightShoulder:
                    case HumanBodyBones.RightUpperArm:
                    case HumanBodyBones.RightLowerArm:
                    case HumanBodyBones.RightHand:
                        if (_auditArmsCurrent)
                            _auditArms[(int)Bones[joint]] = Quaternion.Slerp(Current.Rotations[joint],
                                DecodeRotation(_future, offset + joint * 6), _blend);
                        BlendJoint(joint, offset, arms);
                        break;
                }
            }
        }

        private void BlendJoint(int joint, int offset, float weight)
        {
            if (weight <= 0f) return;
            Current.Rotations[joint] = Quaternion.Slerp(Current.Rotations[joint],
                DecodeRotation(_future, offset + joint * 6), weight);
        }

        private void CopyRotations(ActionChunk from)
        {
            for (int i = 0; i < Bones.Length; i++)
            {
                int index = Array.IndexOf(from.Bones, Bones[i]);
                Current.Rotations[i] = index >= 0 ? from.Rotations[index] : Quaternion.identity;
            }
        }

        private void WriteFallback()
        {
            var chunk = _fallback.Current;
            CopyRotations(chunk);
            Current.Hips = chunk.Hips;
            Current.Yaw = chunk.Yaw;
            Current.YawDelta = chunk.YawDelta;
            Current.Translation = chunk.Translation;
            Current.FootContact = chunk.FootContact;
            Current.ControlEpoch = chunk.ControlEpoch;
        }

        private void FillHistory()
        {
            for (int f = 0; f < HistoryFrames; f++)
            {
                int offset = f * PoseSize;
                for (int i = 0; i < Bones.Length; i++)
                {
                    Vector3 x = Current.Rotations[i] * Vector3.right, y = Current.Rotations[i] * Vector3.up;
                    int b = offset + i * 6;
                    _history[b] = x.x; _history[b + 1] = x.y; _history[b + 2] = x.z;
                    _history[b + 3] = y.x; _history[b + 4] = y.y; _history[b + 5] = y.z;
                }
                _history[offset + 126] = Current.Hips.x;
                _history[offset + 127] = Current.Hips.y;
                _history[offset + 128] = Current.Hips.z;
                _history[offset + 129] = _history[offset + 130] = _history[offset + 131] = 0f;
                _history[offset + 132] = (Current.FootContact & 1) != 0 ? 1f : 0f;
                _history[offset + 133] = (Current.FootContact & 2) != 0 ? 1f : 0f;
            }
        }

        private void Schedule()
        {
            if (_future != null)
            {
                Array.Copy(_futureFeedback ?? _future, _history, _history.Length);
                if (_headingFeedback)
                {
                    for (int frame = 0; frame < HistoryFrames; frame++)
                    {
                        int yawIndex = frame * PoseSize + 131;
                        _headingError += (_history[yawIndex] - _nominalYawRate) * FrameSeconds;
                        _plannedHistoryYaw = Mathf.MoveTowards(_plannedHistoryYaw, _historyTargetYaw, 3f * FrameSeconds);
                        _history[yawIndex] = Mathf.Clamp(_history[yawIndex], _plannedHistoryYaw - .15f, _plannedHistoryYaw + .15f);
                    }
                }
            }
            else FillHistory();
            if (_auditInitialHistory != null && _auditAcceptedBlocks == 0)
                Array.Copy(_auditInitialHistory, _history, _history.Length);
            float[] previousDisplay = null;
            if (_dailyDefaults != null)
            {
                previousDisplay = new float[PoseSize];
                // Inference can start before the current chunk finishes. Its
                // final committed frame anchors the next presentation chunk.
                Array.Copy(_future ?? _history, (HistoryFrames - 1) * PoseSize, previousDisplay, 0, PoseSize);
            }
            float[] history = (float[])_history.Clone();
            float[] condition = BuildCondition();
            if (AuditChunk != null)
            {
                _auditCondition = condition;
                _auditIntent = _intent;
            }
            float[] noise = new float[FutureFrames * PoseSize];
            for (int i = 0; i < noise.Length; i += 2)
            {
                double radius = Math.Sqrt(-2 * Math.Log(1 - _random.NextDouble()));
                double angle = 2 * Math.PI * _random.NextDouble();
                noise[i] = (float)(radius * Math.Cos(angle));
                noise[i + 1] = (float)(radius * Math.Sin(angle));
            }
            if (_auditReplayNoise != null && _auditAcceptedBlocks < _auditReplayNoise.Length)
                noise = _auditReplayNoise[_auditAcceptedBlocks];
            if (AuditChunk != null)
            {
                AuditHistory = history;
                AuditNoise = noise;
                AuditPreviousDisplay = previousDisplay;
            }
            _jobRevision = _revision;
            AuditStarts++;
            _started = Stopwatch.GetTimestamp();
            IntPtr model = _model;
            _job = Task.Run(() =>
            {
                var result = Infer(model, history, condition, noise, previousDisplay);
                return (result.Pose, result.Feedback, Stopwatch.GetTimestamp());
            });
        }

        private float[] BuildCondition()
        {
            var condition = new float[12 + (_dailyDefaults?.Length ?? 0)];
            if (_dailyDefaults != null) Array.Copy(_dailyDefaults, 0, condition, 12, _dailyDefaults.Length);
            Quaternion toLocal = Quaternion.Euler(0f, -Current.Yaw, 0f);
            Vector3 velocity = toLocal * _fallback.Velocity;
            Vector3 target = toLocal * _intent.Velocity;
            float yawRate = Current.YawDelta * Mathf.Deg2Rad / Time.fixedDeltaTime;
            float targetRate = Mathf.Clamp(Mathf.DeltaAngle(Current.Yaw, _intent.Facing) * Mathf.Deg2Rad * 2f, -2f, 2f);
            if (_headingFeedback)
            {
                float nominalRate = UseExplicitTurnRate
                    ? LocalTurnRate
                    : (Mathf.Abs(Mathf.DeltaAngle(Current.Yaw, _intent.Facing)) > 6f
                        ? Mathf.Clamp(Mathf.DeltaAngle(Current.Yaw, _intent.Facing) * Mathf.Deg2Rad * 2f, -1.2f, 1.2f)
                        : 0f);
                bool straightWalk = Mathf.Abs(nominalRate) < .001f && target.sqrMagnitude > .0025f;
                _nominalYawRate = nominalRate;
                float correction = straightWalk ? Mathf.Clamp(-.25f * _headingError, -.5f, .5f) : 0f;
                targetRate = _nominalYawRate + correction;
                _historyTargetYaw = targetRate;
                // Plan from the same observation that the model receives.
                int root = (HistoryFrames - 1) * PoseSize + 129;
                velocity = new Vector3(_history[root], 0f, _history[root + 1]);
                yawRate = _history[root + 2];
                if (_future == null) _plannedHistoryYaw = yawRate;
                if (ChatManager.IsTestMode && !_reportedHeadingCorrection && Mathf.Abs(correction) > .001f)
                {
                    _reportedHeadingCorrection = true;
                    UnityEngine.Debug.Log("[NeuralMotion] straight-walk heading feedback applied");
                }
            }
            float yaw = 0f, x = 0f, z = 0f;
            for (int frame = 1; frame <= 18; frame++)
            {
                velocity = Vector3.MoveTowards(velocity, target, 1.5f * FrameSeconds);
                yawRate = Mathf.MoveTowards(yawRate, targetRate, 3f * FrameSeconds);
                float middle = yaw + yawRate * FrameSeconds * .5f;
                x += (velocity.x * Mathf.Cos(middle) + velocity.z * Mathf.Sin(middle)) * FrameSeconds;
                z += (velocity.z * Mathf.Cos(middle) - velocity.x * Mathf.Sin(middle)) * FrameSeconds;
                yaw += yawRate * FrameSeconds;
                if (frame % 6 != 0) continue;
                int index = (frame / 6 - 1) * 4;
                condition[index] = x;
                condition[index + 1] = z;
                condition[index + 2] = Mathf.Sin(yaw);
                condition[index + 3] = Mathf.Cos(yaw);
            }
            return condition;
        }

        private static Quaternion DecodeRotation(float[] values, int index)
        {
            var x = new Vector3(values[index], values[index + 1], values[index + 2]);
            var y = new Vector3(values[index + 3], values[index + 4], values[index + 5]);
            Vector3 z = Vector3.Cross(x, y);
            return z.sqrMagnitude > .0001f ? Quaternion.LookRotation(z, Vector3.Cross(z, x)) : Quaternion.identity;
        }

        private static (float[] Pose, float[] Feedback) Infer(IntPtr model, float[] history, float[] condition,
            float[] noise, float[] previousDisplay)
        {
            var raw = new float[FutureFrames * PoseSize];
            try
            {
                if (previousDisplay == null)
                    return FxMotionRun(model, history, condition, noise, raw) != 0 && ValidPose(raw)
                        ? (raw, null) : (null, null);
                var presented = new float[FutureFrames * PoseSize];
                return FxMotionRunStabilizedV2(model, history, condition, noise, previousDisplay, raw, presented) != 0 &&
                    ValidPose(raw) && ValidPose(presented) ? (presented, raw) : (null, null);
            }
            catch (Exception) { return (null, null); }
        }

        private static bool ValidPose(float[] pose)
        {
            foreach (float value in pose)
                if (!(Mathf.Abs(value) <= 20f)) return false;
            return true;
        }

        private void Invalidate()
        {
            _auditArmsCurrent = false;
            if (_ready != null) AuditDiscarded++;
            _revision++;
            _future = null;
            _ready = null;
            _futureFeedback = null;
            _readyFeedback = null;
            _blend = 0f;
            _idleArmWeight = 0f;
            _carry = 0f;
            _headingError = _plannedHistoryYaw = _historyTargetYaw = _nominalYawRate = 0f;
        }

        public void Dispose()
        {
            _disposed = true;
            IntPtr model = _model;
            _model = IntPtr.Zero;
            if (model == IntPtr.Zero) return;
            if (_job == null) FxMotionClose(model);
            else _job.ContinueWith(_ => FxMotionClose(model), TaskScheduler.Default);
        }

        [DllImport("FuXuanMotionOrt", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr FxMotionOpen(byte[] bytes, int length);
        [DllImport("FuXuanMotionOrt", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr FxMotionOpenStabilizedV2(byte[] bytes, int length);
        [DllImport("FuXuanMotionOrt", CallingConvention = CallingConvention.Cdecl)]
        private static extern int FxMotionRun(IntPtr model, float[] history, float[] condition, float[] noise, [Out] float[] output);
        [DllImport("FuXuanMotionOrt", CallingConvention = CallingConvention.Cdecl)]
        private static extern int FxMotionRunStabilizedV2(IntPtr model, float[] history, float[] condition, float[] noise,
            float[] previousDisplay, [Out] float[] raw, [Out] float[] presented);
        [DllImport("FuXuanMotionOrt", CallingConvention = CallingConvention.Cdecl)]
        private static extern void FxMotionClose(IntPtr model);
    }
}
