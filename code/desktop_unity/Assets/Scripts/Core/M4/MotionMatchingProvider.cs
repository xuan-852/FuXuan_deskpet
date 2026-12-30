using System;
using System.Diagnostics;
using FuXuanPet.Core.M0;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    public readonly struct LocomotionIntent
    {
        public readonly Vector3 Velocity;
        public readonly float Facing;
        public readonly long Epoch;
        internal readonly bool IsStageReturn;
        // Signed world-space horizontal distance. No destination means free braking.
        internal readonly float? TargetOffsetX;

        public LocomotionIntent(Vector3 velocity, float facing, long epoch)
            : this(velocity, facing, epoch, false) { }

        public LocomotionIntent(Vector3 velocity, float facing, long epoch, float targetOffsetX)
            : this(velocity, facing, epoch, false, targetOffsetX) { }

        internal LocomotionIntent(Vector3 velocity, float facing, long epoch, bool isStageReturn)
            : this(velocity, facing, epoch, isStageReturn, null) { }

        internal LocomotionIntent(Vector3 velocity, float facing, long epoch, bool isStageReturn, float? targetOffsetX)
        {
            Velocity = new Vector3(velocity.x, 0, velocity.z);
            Facing = facing;
            Epoch = epoch;
            IsStageReturn = isStageReturn;
            TargetOffsetX = targetOffsetX;
        }
    }

    // Reused output buffer. It carries only presentation pose and root motion
    // for the current tick; the host owns the physical root and arbitration.
    public sealed class ActionChunk
    {
        public HumanBodyBones[] Bones { get; }
        public Quaternion[] Rotations { get; }
        public Vector3 Hips { get; internal set; }
        public Vector3 Translation { get; internal set; }
        public float Yaw { get; internal set; }
        public float YawDelta { get; internal set; }
        public byte FootContact { get; internal set; }
        public long ControlEpoch { get; internal set; }
        public ActionChunk(HumanBodyBones[] bones)
        {
            Bones = bones;
            Rotations = new Quaternion[bones.Length];
        }
    }

    public interface IActionChunkSource
    {
        ActionChunk Current { get; }
        bool Settled { get; }
        void Seed(ActionChunk outgoing, float facing);
        bool Submit(LocomotionIntent intent);
        void ObserveControl(ControlToken token);
        void Advance(float deltaTime);
    }

    public enum LocomotionPhase { Moving, StopRequested, Braking, Aligning, Settled }

    public sealed class MotionMatchingProvider : IMotionBackend
    {
        private const float Step = 1f / MotionDatabase.Fps;
        private readonly MotionDatabase _data;
        private readonly MotionBrainProfile _profile;
        private readonly float[] _plannedTrajectory = new float[MotionDatabase.TrajectoryDimensions];
        private readonly float[] _query = new float[MotionDatabase.Dimensions];
        private readonly float[] _weights = new float[MotionDatabase.Dimensions];
        private readonly Quaternion[] _previous;
        private readonly Quaternion[] _idleReference;
        private readonly bool[] _isHeadOrNeck;
        private readonly bool[] _isLegChannel;
        private readonly Vector3[] _angularOffset;
        private readonly Vector3[] _angularOffsetVelocity;
        private Vector3 _previousHips;
        private Vector3 _hipOffset;
        private Vector3 _hipOffsetVelocity;
        private ControlToken _control;
        private long _listeningEpoch = -1;
        private float _listeningYaw;
        private LocomotionIntent _request;
        private float _blendTime;
        private float _switchTime;
        private float _remainder;
        private float _facing;
        private float _yawVelocity;
        private Vector3 _wishVelocity;
        private Vector3 _actualVelocity;
        private int _row;
        private int _framesUntilSearch;
        private bool _forceSearch;
        private bool _recentStart;
        private bool _braking;
        private bool _stopRequested;
        private float? _brakeDistanceX;
        private byte _lastGroundedContact = 3;
        private float[] _stopFootWeights;
        private int _lastSingle = -1;

        // Opt in only on a dedicated provider. During an incoming double
        // support the fresh foot has yet to finish the ankle lock fade.
        public void PreferSupportedStops()
        {
            _stopFootWeights = new float[MotionDatabase.Dimensions];
            // Motion database: trajectory, then left and right ankle XYZ.
            for (int i = MotionDatabase.TrajectoryDimensions; i < MotionDatabase.TrajectoryDimensions + 6; ++i)
                _stopFootWeights[i] = 1;
        }

        public int Row => _row;
        public MotionKind CurrentKind => _data.Kind[_row];
        public ActionChunk Current { get; }
        public float Facing => _facing;
        public Vector3 Velocity => _actualVelocity;
        private long _sampleSequence;
        public MotionBodyState BodyState { get; private set; }
        public BackendStatus Status => BackendStatus.Ready;
        public MotionCapabilities Capabilities => MotionCapabilities.LinearVelocity |
            MotionCapabilities.AngularVelocity | MotionCapabilities.Support |
            MotionCapabilities.Phase | MotionCapabilities.PreciseStop;
        internal ControlToken Control => _control;
        public LocomotionPhase Phase => _stopRequested ? LocomotionPhase.StopRequested :
            _braking ? LocomotionPhase.Braking :
            _request.Velocity.sqrMagnitude > _profile.settledSpeed * _profile.settledSpeed ? LocomotionPhase.Moving :
            _actualVelocity.sqrMagnitude > 1e-8f || Current.Translation.sqrMagnitude > 1e-10f ||
            Mathf.Abs(Current.YawDelta) > .001f || Mathf.Abs(Mathf.DeltaAngle(_facing, _request.Facing)) > .001f
                ? LocomotionPhase.Aligning : LocomotionPhase.Settled;
        public bool Settled => Phase == LocomotionPhase.Settled;
        public long LastSearchTicks { get; private set; }
        public int SearchCount { get; private set; }

        public MotionMatchingProvider(MotionDatabase data, MotionBrainProfile profile)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            int count = data.Bones.Length;
            Current = new ActionChunk(data.Bones);
            _previous = new Quaternion[count];
            _idleReference = ComputeIdleReference(data);
            _isHeadOrNeck = new bool[count];
            _isLegChannel = new bool[count];
            for (int i = 0; i < count; i++)
            {
                HumanBodyBones b = data.Bones[i];
                _isHeadOrNeck[i] = b == HumanBodyBones.Head || b == HumanBodyBones.Neck;
                _isLegChannel[i] = b == HumanBodyBones.LeftUpperLeg || b == HumanBodyBones.LeftLowerLeg
                    || b == HumanBodyBones.LeftFoot || b == HumanBodyBones.LeftToes
                    || b == HumanBodyBones.RightUpperLeg || b == HumanBodyBones.RightLowerLeg
                    || b == HumanBodyBones.RightFoot || b == HumanBodyBones.RightToes;
            }
            _angularOffset = new Vector3[count];
            _angularOffsetVelocity = new Vector3[count];
            Seed(null, 0f);
        }

        private static Quaternion[] ComputeIdleReference(MotionDatabase data)
        {
            int channels = data.Bones.Length;
            var reference = new Quaternion[channels];
            for (int c = 0; c < channels; c++)
            {
                Quaternion anchor = data.Rotation(0, c);
                Vector4 sum = Vector4.zero;
                int idleCount = 0;
                for (int r = 0; r < data.Count; r++)
                {
                    if (data.Kind[r] != MotionKind.Idle) continue;
                    Quaternion q = data.Rotation(r, c);
                    if (Quaternion.Dot(anchor, q) < 0f)
                        q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    sum += new Vector4(q.x, q.y, q.z, q.w);
                    idleCount++;
                }
                if (idleCount > 0 && sum.sqrMagnitude > 1e-8f)
                {
                    sum /= sum.magnitude;
                    reference[c] = new Quaternion(sum.x, sum.y, sum.z, sum.w);
                }
                else
                {
                    reference[c] = anchor;
                }
            }
            return reference;
        }

        public void Seed(ActionChunk outgoing, float facing)
        {
            BodyState = default;
            _facing = facing;
            _request = new LocomotionIntent(Vector3.zero, facing, _control.Epoch);
            _row = 0;
            _lastSingle = -1;
            _actualVelocity = _wishVelocity = Vector3.zero;
            _yawVelocity = _switchTime = _remainder = 0;
            _forceSearch = true;
            _stopRequested = _braking = _recentStart = false;
            _brakeDistanceX = null;
            for (int i = 0; i < _previous.Length; i++)
            {
                int source = outgoing == null ? -1 : Array.IndexOf(outgoing.Bones, Current.Bones[i]);
                Quaternion rotation = source < 0 ? SampleTargetRotation(0, i, false) : outgoing.Rotations[source];
                _previous[i] = Current.Rotations[i] = rotation;
            }
            _previousHips = Current.Hips = outgoing == null ? _data.Hips[0] : outgoing.Hips;
            Current.Translation = Vector3.zero;
            Current.Yaw = _facing;
            Current.YawDelta = 0f;
            Current.FootContact = outgoing == null ? _data.Contacts[0] : outgoing.FootContact;
            _lastGroundedContact = Current.FootContact != 0 ? Current.FootContact : (byte)3;
            Current.ControlEpoch = _control.Epoch;
            BeginInertialization(0);
        }

        // Stage one bounded heading for the next local call. This does not
        // grant control, queue translation or override an active user's call.
        public bool Listen(ControlToken token, float relativeYaw)
        {
            if (token.Authority != ControlAuthority.UserDirectCall || token.Epoch <= _control.Epoch ||
                token.Epoch <= _listeningEpoch || float.IsNaN(relativeYaw) || float.IsInfinity(relativeYaw)) return false;
            _listeningEpoch = token.Epoch;
            _listeningYaw = Mathf.Clamp(relativeYaw, -36f, 36f);
            return true;
        }

        public void ObserveControl(ControlToken token)
        {
            // One BodyControl instance increments its epoch for every transfer.
            // A delayed observation must never re-authorize a rejected intent.
            if (token.Epoch <= _control.Epoch) return;
            _control = token;
            BodyState = default;
            _braking |= _wishVelocity.sqrMagnitude > .003f;
            _stopRequested = _braking;
            _brakeDistanceX = null;
            bool listening = token.Authority == ControlAuthority.UserDirectCall &&
                             token.Epoch == _listeningEpoch;
            _request = new LocomotionIntent(Vector3.zero, listening ? _listeningYaw : 0f, token.Epoch);
            _listeningEpoch = -1;
            _forceSearch = true;
            _recentStart = false;
            Current.ControlEpoch = token.Epoch;
        }

        public bool Submit(LocomotionIntent intent)
        {
            bool authorized = _control.Authority == ControlAuthority.Autonomous ||
                (intent.IsStageReturn && _control.Authority == ControlAuthority.UserDirectCall);
            if (intent.Epoch != _control.Epoch || !authorized)
                return false;
            float speedSquared = intent.Velocity.sqrMagnitude;
            if (float.IsNaN(speedSquared) || float.IsInfinity(speedSquared) ||
                float.IsNaN(intent.Facing) || float.IsInfinity(intent.Facing)) return false;
            float settled = _profile.settledSpeed;
            if (intent.TargetOffsetX is float distance)
            {
                if (float.IsNaN(distance) || float.IsInfinity(distance)) return false;
                // Start a stop before crossing the target. The host advances up to
                // two 60 Hz samples per 50 Hz tick. Re-evaluate on retarget.
                float vx = _actualVelocity.x;
                float range = Mathf.Abs(vx) * (_actualVelocity.magnitude / (2f * _profile.speedBraking) + 2f * Step);
                bool continuing = _brakeDistanceX.HasValue && Mathf.Abs(distance - _brakeDistanceX.Value) < .0001f;
                if (distance == 0f || continuing || (distance * vx > 0f && Mathf.Abs(distance) <= range))
                {
                    _brakeDistanceX = distance;
                    intent = new LocomotionIntent(Vector3.zero, 0f, intent.Epoch, intent.IsStageReturn);
                }
                else _brakeDistanceX = null;
            }
            else if (speedSquared > settled * settled || _brakeDistanceX != 0f || Settled)
                _brakeDistanceX = null;
            bool starting = _request.Velocity.sqrMagnitude <= settled * settled &&
                            intent.Velocity.sqrMagnitude > settled * settled;
            _recentStart |= starting;
            if (intent.Velocity.sqrMagnitude > settled * settled)
                _stopRequested = _braking = false;
            else if (_request.Velocity.sqrMagnitude > settled * settled)
                _stopRequested = _braking = true;
            _forceSearch |= starting || (intent.Velocity - _request.Velocity).sqrMagnitude > .028f ||
                            Mathf.Abs(Mathf.DeltaAngle(_request.Facing, intent.Facing)) > 14f;
            _request = intent;
            return true;
        }

        public void Advance(float deltaTime)
        {
            Current.Translation = Vector3.zero;
            Current.YawDelta = 0f;
            LastSearchTicks = 0;
            if (!(deltaTime > 0f) || float.IsInfinity(deltaTime))
            {
                BodyState = default;
                return;
            }
            _remainder += Mathf.Clamp(deltaTime, 0, .10f);
            int samples = 0;
            while (_remainder + 1e-6f >= Step)
            {
                _remainder -= Step;
                Tick();
                samples++;
            }
            if (samples == 0) return;
            // Publish executed motion, not the requested speed or the yaw limiter.
            // The host applies the root. Clip contacts do not measure stability.
            BodyState = new MotionBodyState(MotionBodyState.Now, ++_sampleSequence, MotionSpace.Locomotion,
                linearVelocity: _actualVelocity,
                angularVelocity: Vector3.up * (Current.YawDelta * Mathf.Deg2Rad / (samples * Step)),
                support: (MotionSupport)Current.FootContact, phase: Phase);
        }

        private void Tick()
        {
            _stopRequested = false;
            _switchTime -= Step;
            _framesUntilSearch--;
            float facingError = Mathf.DeltaAngle(_facing, _request.Facing);
            float targetSpeed = _request.Velocity.magnitude;
            float speed = _actualVelocity.magnitude;
            float threshold = _profile.settledSpeed;
            int next = _data.Next[_row];
            bool committedStop = _braking && (CurrentKind & MotionKind.Stop) != 0;
            bool lastStepInProgress = committedStop && next != _row &&
                ((Current.FootContact & 3) != 3 || (_data.Contacts[next] & 3) != 3);
            bool stopping = _braking && (speed > threshold || lastStepInProgress ||
                (_brakeDistanceX.HasValue && _brakeDistanceX.Value != 0f));
            _braking = stopping;
            bool turning = Mathf.Abs(facingError) > _profile.settledAngle;
            bool preparing = _recentStart && targetSpeed > threshold && Mathf.Abs(facingError) > _profile.walkStartHeadingTolerance;
            bool turningInPlace = !stopping && turning && (preparing || targetSpeed <= threshold);
            MotionKind turn = facingError < 0 ? MotionKind.Left : MotionKind.Right;
            MotionKind desired;
            if (stopping) desired = MotionKind.Stop;
            else if (preparing) desired = turn;
            else if (targetSpeed <= threshold) desired = turning ? turn : MotionKind.Idle;
            else if (_recentStart || (CurrentKind == MotionKind.Start && speed < targetSpeed * .78f))
                desired = MotionKind.Start;
            else desired = turning && Mathf.Abs(facingError) > 19 ? turn | MotionKind.Walk : MotionKind.Walk;

            if (next == _row || (CurrentKind & desired) == 0)
                _forceSearch = true;
            // Preserve the matched deceleration step through its footfall. Reselecting stop
            // frames can restart that step, even when the stage velocity is already zero.
            bool consider = !(stopping && committedStop) && (_forceSearch || (_framesUntilSearch <= 0 && _switchTime <= 0));
            if (consider)
            {
                PredictTrajectory(preparing, stopping);
                int queryPose = _row;
                _data.WriteQuery(queryPose, _plannedTrajectory, _query);
                for (int i = 0; i < _weights.Length; i++)
                    _weights[i] = i < MotionDatabase.TrajectoryDimensions
                        ? _profile.trajectoryWeight : _profile.poseWeight;
                long started = Stopwatch.GetTimestamp();
                int best = _data.Find(_query, _weights, desired, _profile.searchNodeBudget);
                if (desired == MotionKind.Stop && _stopFootWeights != null && _lastSingle >= 0 &&
                    best >= 0 && _data.Contacts[best] == 3)
                {
                    // Also match the preceding support with today's braking
                    // trajectory. Compare both against the current feet, never
                    // rewind playback or rewrite the candidate's contact data.
                    _data.WriteQuery(_lastSingle, _plannedTrajectory, _query);
                    int other = _data.Find(_query, _weights, desired, _profile.searchNodeBudget);
                    _data.WriteQuery(queryPose, _plannedTrajectory, _query);
                    if (CompletesStop(_data, other, _data.Contacts[_lastSingle]) &&
                        _data.Cost(other, _query, _stopFootWeights) < _data.Cost(best, _query, _stopFootWeights))
                        best = other;
                }
                LastSearchTicks += Stopwatch.GetTimestamp() - started;
                SearchCount++;
                bool fits = (_data.Kind[next] & desired) != 0;
                if (best >= 0 && (!fits || next == _row ||
                    _data.Cost(best, _query, _weights) + _profile.switchCost < _data.Cost(next, _query, _weights)))
                    next = best;
                _framesUntilSearch = Mathf.Max(1, _profile.searchEveryFrames);
                _forceSearch = false;
            }
            bool switched = next != _data.Next[_row];
            if (switched || (next != _row && next != _row + 1))
            {
                BeginInertialization(next, turningInPlace);
                if (switched) _switchTime = _profile.switchCooldown;
            }

            _lastSingle = _stopFootWeights != null && CurrentKind == MotionKind.Walk &&
                _data.Kind[next] == MotionKind.Walk && next == _data.Next[_row] &&
                (Current.FootContact == 1 || Current.FootContact == 2) && _data.Contacts[next] == 3
                ? _row : -1;
            _row = next;
            _recentStart = preparing;
            ApplyPose(turningInPlace);
            MoveRoot(stopping ? 0f : facingError, turningInPlace, preparing);
            byte contact = _data.Contacts[_row];
            if (contact != 0)
            {
                _lastGroundedContact = contact;
            }
            else if ((_data.Kind[_row] & (MotionKind.Left | MotionKind.Right)) != 0 || turningInPlace)
            {
                // Avoid double-airborne floating frames during grounded turns by keeping the last pivot foot planted.
                contact = (_lastGroundedContact & 1) != 0 ? (byte)1 : (byte)2;
            }
            Current.FootContact = contact;
        }

        // The old plant must survive the entire landing, including
        // every intermediate frame. A truncated clip cannot promise this.
        public static bool CompletesStop(MotionDatabase data, int row, byte plant)
        {
            if (data == null || (uint)row >= data.Count || (plant != 1 && plant != 2) ||
                data.Contacts[row] != plant) return false;
            for (int i = 0; i < MotionDatabase.Fps && data.Kind[row] == MotionKind.Stop; i++)
            {
                if ((data.Contacts[row] & plant) == 0) return false;
                if (data.Contacts[row] == 3) return true;
                if (data.Next[row] == row) return false;
                row = data.Next[row];
            }
            return false;
        }

        private void PredictTrajectory(bool preparing, bool stopping)
        {
            Quaternion inverse = Quaternion.Euler(0, -_facing, 0);
            Vector3 position = Vector3.zero;
            Vector3 velocity = _wishVelocity;
            float angle = _facing;
            const float predictStep = .05f;
            for (int i = 0; i < 12; i++)
            {
                bool stillPreparing = preparing && Mathf.Abs(Mathf.DeltaAngle(angle, _request.Facing)) > _profile.walkStartHeadingTolerance;
                Vector3 target = stillPreparing ? Vector3.zero : _request.Velocity;
                velocity = Vector3.MoveTowards(velocity, target,
                    Acceleration(target.sqrMagnitude, velocity.sqrMagnitude) * predictStep);
                position += velocity * predictStep;
                if (!stopping || velocity.sqrMagnitude <= _profile.settledSpeed * _profile.settledSpeed)
                    angle = Mathf.MoveTowardsAngle(angle, _request.Facing, _profile.turnSpeed * predictStep);
                if (i % 4 != 3) continue;
                int index = i / 4 * 4;
                Vector3 relative = inverse * position;
                float turn = Mathf.DeltaAngle(_facing, angle) * Mathf.Deg2Rad;
                _plannedTrajectory[index] = relative.x;
                _plannedTrajectory[index + 1] = relative.z;
                _plannedTrajectory[index + 2] = Mathf.Sin(turn);
                _plannedTrajectory[index + 3] = Mathf.Cos(turn);
            }
        }

        private float Acceleration(float targetSquared, float previousSquared) =>
            targetSquared < previousSquared ? _profile.speedBraking : _profile.speedAcceleration;

        private void MoveRoot(float facingError, bool turningInPlace, bool preparing)
        {
            Vector3 requested = preparing ? Vector3.zero : _request.Velocity;
            _wishVelocity = Vector3.MoveTowards(_wishVelocity, requested,
                Acceleration(requested.sqrMagnitude, _wishVelocity.sqrMagnitude) * Step);
            Vector3 authored = _data.RootMotion[_row];
            Vector3 authoredVelocity = Quaternion.Euler(0, _facing, 0) * new Vector3(authored.x, 0, authored.y);
            Vector3 targetVelocity = _wishVelocity;
            if (requested.sqrMagnitude > .002f && Vector3.Dot(authoredVelocity, _wishVelocity) > 0)
            {
                float cap = _wishVelocity.magnitude * 1.20f;
                targetVelocity = Vector3.Lerp(_wishVelocity, Vector3.ClampMagnitude(authoredVelocity, cap),
                    _profile.authoredSpeedWeight);
            }
            if (turningInPlace && !preparing)
                targetVelocity += authoredVelocity * _profile.turningTranslation;
            if (_brakeDistanceX is float remaining)
            {
                // Linear deceleration in discrete steps. D = v * (N - 1) * dt / 2
                // when velocity is integrated after deceleration. Keep the heading.
                float dx = _actualVelocity.x * Step;
                float intervals = remaining * dx > 0f ? remaining / dx : 0f;
                bool last = intervals <= .5f;
                _actualVelocity *= last ? intervals : 1f - 1f / (2f * intervals + 1f);
                _brakeDistanceX = last ? 0f : remaining - _actualVelocity.x * Step;
            }
            else
                _actualVelocity = Vector3.MoveTowards(_actualVelocity, targetVelocity,
                    Acceleration(targetVelocity.sqrMagnitude, _actualVelocity.sqrMagnitude) * Step);
            Current.Translation += _actualVelocity * Step;

            float targetYaw = Mathf.Clamp(facingError * 4f, -_profile.turnSpeed, _profile.turnSpeed);
            float nativeTurn = authored.z * Mathf.Rad2Deg;
            if (targetYaw * nativeTurn > 0f)
                targetYaw = Mathf.Lerp(targetYaw, Mathf.Clamp(nativeTurn, -_profile.turnSpeed, _profile.turnSpeed),
                    _profile.authoredYawWeight);
            if (_data.Contacts[_row] == 3)
            {
                float turnLimit = _profile.doubleSupportTurn;
                if (speedSqBelow(requested, _profile.settledSpeed) && speedSqBelow(_actualVelocity, _profile.settledSpeed))
                {
                    // Once a stationary turn has entered its settled range, complete the small
                    // alignment without dragging out the dual-support slowdown into the response.
                    float turnSize = Mathf.InverseLerp(_profile.settledAngle, _profile.settledAngle * 2f, Mathf.Abs(facingError));
                    turnLimit = Mathf.SmoothStep(1f, turnLimit, turnSize);
                }
                targetYaw *= turnLimit;
            }
            // Finish at the entry speed of the final alignment band, without
            // bypassing angular acceleration to snap the remaining angle.
            if (Mathf.Abs(facingError) < .55f)
                targetYaw = facingError == 0f ? 0f : Mathf.Sign(facingError) * Mathf.Min(4f * .55f, _profile.turnSpeed);
            _yawVelocity = Mathf.MoveTowards(_yawVelocity, targetYaw, _profile.turnAcceleration * Step);
            float delta = Mathf.Sign(facingError) * Mathf.Min(Mathf.Abs(facingError),
                Mathf.Max(0f, Mathf.Sign(facingError) * _yawVelocity) * Step);
            _facing = Mathf.DeltaAngle(0, _facing + delta);
            Current.YawDelta += delta;
            Current.Yaw = _facing;
        }

        private static bool speedSqBelow(Vector3 v, float limit) => v.sqrMagnitude < limit * limit;

        private void BeginInertialization(int target, bool turningInPlace = false)
        {
            int next = _data.Next[target];
            for (int i = 0; i < _previous.Length; i++)
            {
                Quaternion sample = SampleTargetRotation(target, i, turningInPlace);
                _angularOffset[i] = Log(Current.Rotations[i] * Quaternion.Inverse(sample));
                Vector3 fromSpeed = Log(Current.Rotations[i] * Quaternion.Inverse(_previous[i])) / Step;
                Vector3 toSpeed = Log(SampleTargetRotation(next, i, turningInPlace) * Quaternion.Inverse(sample)) / Step;
                _angularOffsetVelocity[i] = fromSpeed - toSpeed;
            }
            _hipOffset = Current.Hips - _data.Hips[target];
            _hipOffsetVelocity = (Current.Hips - _previousHips - _data.Hips[next] + _data.Hips[target]) / Step;
            _blendTime = 0;
        }

        private void ApplyPose(bool turningInPlace)
        {
            float time = _blendTime;
            float decay = .69314718f / Mathf.Max(.01f, _profile.inertializationHalfLife);
            float scale = Mathf.Exp(-decay * time);
            for (int i = 0; i < _previous.Length; i++)
            {
                _previous[i] = Current.Rotations[i];
                Vector3 offset = Spring(_angularOffset[i], _angularOffsetVelocity[i], time, decay, scale);
                Current.Rotations[i] = Exp(offset) * SampleTargetRotation(_row, i, turningInPlace);
            }
            _previousHips = Current.Hips;
            Current.Hips = _data.Hips[_row] + Spring(_hipOffset, _hipOffsetVelocity, time, decay, scale);
            _blendTime += Step;
        }

        private Quaternion SampleTargetRotation(int row, int channel, bool turningInPlace)
        {
            Quaternion raw = _data.Rotation(row, channel);
            MotionKind kind = _data.Kind[row];
            if (kind == MotionKind.Idle && _isHeadOrNeck[channel])
                return Quaternion.Slerp(raw, _idleReference[channel], 0.88f);
            if (turningInPlace && (kind & (MotionKind.Left | MotionKind.Right)) != 0 && _isLegChannel[channel])
                return Quaternion.Slerp(raw, _idleReference[channel], 0.38f);
            return raw;
        }

        private static Vector3 Spring(Vector3 position, Vector3 velocity, float time, float damping, float scale) =>
            (position + (velocity + damping * position) * time) * scale;

        private static Vector3 Log(Quaternion rotation)
        {
            if (rotation.w < 0) rotation = new Quaternion(-rotation.x, -rotation.y, -rotation.z, -rotation.w);
            var vector = new Vector3(rotation.x, rotation.y, rotation.z);
            float sine = vector.magnitude;
            return sine < 1e-6f ? vector * 2f : vector * (2f * Mathf.Atan2(sine, rotation.w) / sine);
        }

        private static Quaternion Exp(Vector3 value)
        {
            float length = value.magnitude;
            return length < 1e-6f ? Quaternion.identity : Quaternion.AngleAxis(length * Mathf.Rad2Deg, value / length);
        }
    }
}
