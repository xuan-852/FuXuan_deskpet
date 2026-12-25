#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

namespace FuXuanPet.Core.M4
{
    public enum SeatSilhouette
    {
        BackLeanHands = 0,
        ForwardHandsOnLap = 1,
        ChinProp = 2
    }

    public enum RoomSeatAction
    {
        None = 0,
        Enter = 1,
        Hold = 2,
        ShiftSupport = 3,
        Exit = 4,
        Cancel = 5
    }

    public enum RoomSeatPhase
    {
        Idle = 0,
        Approaching = 1,
        Turning = 2,
        Lowering = 3,
        Seated = 4,
        Shifting = 5,
        Rising = 6,
        Departing = 7,
        Cancelling = 8
    }

    public enum HandSupportKind
    {
        None = 0,
        LedgeTop = 1,
        Thigh = 2,
        Chin = 3
    }

    public enum SeatAvailableHand
    {
        Both = 0,
        Left = 1,
        Right = 2,
        None = 3
    }

    // Pure spatial geometry for one horizontal ledge edge in actor world space.
    // Contains NO semantic state such as IsSeated or HasSupport.
    public readonly struct RoomSeatGeometry
    {
        public readonly Vector3 EdgeWorldPos;
        public readonly float SurfaceTopY;
        public readonly float Depth;
        public readonly float Width;
        public readonly Vector3 OutwardNormal;
        public readonly float FloorY;
        public readonly float ActorHeight;
        public readonly bool Valid;

        public RoomSeatGeometry(
            Vector3 edgeWorldPos,
            float surfaceTopY,
            float depth,
            float width,
            Vector3 outwardNormal,
            float floorY,
            float actorHeight)
        {
            Vector3 flat = new Vector3(outwardNormal.x, 0f, outwardNormal.z);
            float mag = flat.magnitude;
            OutwardNormal = mag > 1e-4f ? flat / mag : Vector3.left;
            EdgeWorldPos = new Vector3(edgeWorldPos.x, surfaceTopY, edgeWorldPos.z);
            SurfaceTopY = surfaceTopY;
            Depth = Mathf.Max(0f, depth);
            Width = Mathf.Max(0f, width);
            FloorY = floorY;
            ActorHeight = Mathf.Max(0f, actorHeight);
            Valid = Depth >= 0.14f && Width >= 0.24f && ActorHeight >= 0.5f &&
                    SurfaceTopY > FloorY + 0.12f * ActorHeight &&
                    SurfaceTopY < FloorY + 0.52f * ActorHeight;
        }

        // Seated pelvis center sits behind the front edge along -OutwardNormal
        // so thighs rest on the bench top and knees clear the lip cleanly.
        public Vector3 SeatAnchor(float thighLength, float sideOffset = 0f)
        {
            float inset = Mathf.Clamp(thighLength * 0.62f, 0.15f, Mathf.Max(0.15f, Depth - 0.12f));
            Vector3 tangent = Vector3.Cross(Vector3.up, OutwardNormal).normalized;
            float clampedSide = Width > 0.2f ? Mathf.Clamp(sideOffset, -Width * 0.35f, Width * 0.35f) : 0f;
            return new Vector3(
                EdgeWorldPos.x - OutwardNormal.x * inset + tangent.x * clampedSide,
                SurfaceTopY,
                EdgeWorldPos.z - OutwardNormal.z * inset + tangent.z * clampedSide);
        }

        // Standing approach spot in front of the ledge lip.
        public Vector3 StandAnchor(float clearance, float sideOffset = 0f)
        {
            Vector3 tangent = Vector3.Cross(Vector3.up, OutwardNormal).normalized;
            float clampedSide = Width > 0.2f ? Mathf.Clamp(sideOffset, -Width * 0.35f, Width * 0.35f) : 0f;
            return new Vector3(
                EdgeWorldPos.x + OutwardNormal.x * Mathf.Max(0.08f, clearance) + tangent.x * clampedSide,
                FloorY,
                EdgeWorldPos.z + OutwardNormal.z * Mathf.Max(0.08f, clearance) + tangent.z * clampedSide);
        }
    }

    public struct RoomSeatIntent
    {
        public bool Active;
        public RoomSeatAction Action;
        public SeatSilhouette Silhouette;
        public bool LookAway;
        public Vector2 LookOffsetDeg; // x = yaw (-55..55), y = pitch (-25..25)
        public Vector2 HandOffset;    // normalized offset in the working plane, only for a free hand
        public int FreeHandSide;      // +1 left, -1 right, 0 none
        public float SideOffset;      // lateral shift along ledge width
        public float Ease; // 0 = composed, 1 = fully at ease. Independent of support selection.
        public float ViewTurnDeg;     // slight 3/4 yaw bias toward viewer so silhouette stays open
    }

    public readonly struct RoomSeatFeedback
    {
        public readonly RoomSeatPhase Phase;
        public readonly SeatSilhouette Silhouette;
        public readonly bool Active;
        public readonly bool Settled;
        public readonly bool CanInterrupt;
        public readonly float SeatWeight;
        public readonly float PelvisOnLedge;
        public readonly float LeftFootPlanted;
        public readonly float RightFootPlanted;
        public readonly float LeftHandContact;
        public readonly float RightHandContact;
        public readonly HandSupportKind LeftHandSupport;
        public readonly HandSupportKind RightHandSupport;
        public readonly SeatAvailableHand AvailableHand;
        public readonly bool SuppressesFootLock;
        public readonly float DesiredFacingYaw;
        public readonly Vector3 WalkVelocity;
        public readonly float PhaseTime;
        public readonly Vector3 TargetSeatWorld;

        public RoomSeatFeedback(
            RoomSeatPhase phase,
            SeatSilhouette silhouette,
            bool active,
            bool settled,
            bool canInterrupt,
            float seatWeight,
            float pelvisOnLedge,
            float leftFootPlanted,
            float rightFootPlanted,
            float leftHandContact,
            float rightHandContact,
            HandSupportKind leftHandSupport,
            HandSupportKind rightHandSupport,
            SeatAvailableHand availableHand,
            bool suppressesFootLock,
            float desiredFacingYaw,
            Vector3 walkVelocity,
            float phaseTime,
            Vector3 targetSeatWorld)
        {
            Phase = phase;
            Silhouette = silhouette;
            Active = active;
            Settled = settled;
            CanInterrupt = canInterrupt;
            SeatWeight = seatWeight;
            PelvisOnLedge = pelvisOnLedge;
            LeftFootPlanted = leftFootPlanted;
            RightFootPlanted = rightFootPlanted;
            LeftHandContact = leftHandContact;
            RightHandContact = rightHandContact;
            LeftHandSupport = leftHandSupport;
            RightHandSupport = rightHandSupport;
            AvailableHand = availableHand;
            SuppressesFootLock = suppressesFootLock;
            DesiredFacingYaw = desiredFacingYaw;
            WalkVelocity = walkVelocity;
            PhaseTime = phaseTime;
            TargetSeatWorld = targetSeatWorld;
        }
    }

    /// <summary>
    /// Reusable ledge-sitting animation skill submitted exclusively through BodyPoseCommit.
    /// Supports three silhouettes (BackLeanHands, ForwardHandsOnLap, ChinProp), full
    /// approach -> turn -> lower -> seated -> shift/look/free-hand -> rise (re-plant feet first) -> depart
    /// lifecycle, and smooth mid-transition cancel. Animation presentation only: no physics force claims.
    /// </summary>
    public sealed class RoomSeatSkill : IPoseLayer
    {
        public int Order => 14;

        private const float TurnDuration = 1.05f;
        private const float LowerDuration = 0.90f;
        private const float ShiftDuration = 0.65f;
        private const float RisePlantDuration = 0.42f;
        private const float RiseStandDuration = 0.72f;
        private const float CancelDuration = 0.48f;
        private const float DepartDuration = 1.65f;
        private const float WalkSpeedMps = 0.36f;

        private RoomSeatGeometry _geometry;
        private RoomSeatIntent _intent;
        private RoomSeatPhase _phase = RoomSeatPhase.Idle;
        private SeatSilhouette _silhouette = SeatSilhouette.ForwardHandsOnLap;
        private SeatSilhouette _fromSilhouette = SeatSilhouette.ForwardHandsOnLap;
        private float _phaseTime;
        private float _seatWeight;
        private float _shiftBlend = 1f;
        private float _cancelStartWeight;
        private float _pelvisOnLedge;
        private float _leftFootPlanted = 1f;
        private float _rightFootPlanted = 1f;
        private float _leftHandContact;
        private float _rightHandContact;
        private float _leftHandRelease;
        private float _rightHandRelease;
        private Vector2 _lookDeg;
        private float _breathPhase;
        private float _ease;
        private float _torsoTurn;
        private Vector2 _handOffset;
        public float Composure { get; set; }
        public float CurrentEase => _ease;
        public float TorsoTurn => _torsoTurn;
        private float _pendulumAngle;
        private float _pendulumVel;
        private float _lastActorSpeed;
        private float _thighLength = 0.36f;
        private float _shinLength = 0.36f;
        private float _ankleHeight = 0.06f;
        private float _frontFacingYaw = 180f;
        private bool _measured;
        private bool _exitRequested;
        private Transform _hipsBone;
        private Vector3 _departDir;
        private float _desiredYaw;
        private Vector3 _walkVelocity;

        // Exposed pose metrics for diagnostics/tests (in last ApplyPose frame).
        public Vector3 LastHipsWorld { get; private set; }
        public Vector3 LastLeftFootWorld { get; private set; }
        public Vector3 LastRightFootWorld { get; private set; }
        public Vector3 LastLeftHandWorld { get; private set; }
        public Vector3 LastRightHandWorld { get; private set; }

        public RoomSeatPhase Phase => _phase;
        public SeatSilhouette CurrentSilhouette => _silhouette;
        public bool Active => _phase != RoomSeatPhase.Idle;
        public bool SuppressesFootLock =>
            _phase == RoomSeatPhase.Lowering ||
            _phase == RoomSeatPhase.Seated ||
            _phase == RoomSeatPhase.Shifting ||
            (_phase == RoomSeatPhase.Rising && _phaseTime < RisePlantDuration * 0.65f);

        public void SetFrontFacingYaw(float yaw) => _frontFacingYaw = yaw;
        public void BindHips(Transform hipsBone) => _hipsBone = hipsBone;

        public void Configure(RoomSeatGeometry geometry)
        {
            _geometry = geometry;
            if (!geometry.Valid && Active && _phase != RoomSeatPhase.Cancelling)
                BeginCancel();
        }

        public void Request(RoomSeatIntent intent)
        {
            // Sparse cancellation and exit commands carry no new support frame.
            if (Active && (!intent.Active || intent.Action == RoomSeatAction.Exit || intent.Action == RoomSeatAction.Cancel))
            {
                intent.ViewTurnDeg = _intent.ViewTurnDeg;
                intent.SideOffset = _intent.SideOffset;
                intent.Ease = _intent.Ease;
            }
            _intent = intent;
            if (!intent.Active || intent.Action == RoomSeatAction.Cancel)
            {
                if (Active && _phase != RoomSeatPhase.Cancelling) BeginCancel();
                return;
            }
            if (!_geometry.Valid)
            {
                if (Active && _phase != RoomSeatPhase.Cancelling) BeginCancel();
                return;
            }
            if (intent.Action == RoomSeatAction.Exit)
            {
                _exitRequested = true;
                if (_phase == RoomSeatPhase.Seated || _phase == RoomSeatPhase.Shifting)
                    EnterPhase(RoomSeatPhase.Rising);
                else if (_phase == RoomSeatPhase.Approaching || _phase == RoomSeatPhase.Turning || _phase == RoomSeatPhase.Lowering)
                    BeginCancel();
                return;
            }
            _exitRequested = false;
            if (intent.Action == RoomSeatAction.Enter && _phase == RoomSeatPhase.Idle)
            {
                _silhouette = _fromSilhouette = intent.Silhouette;
                _shiftBlend = 1f;
                EnterPhase(RoomSeatPhase.Approaching);
                return;
            }
            if ((intent.Action == RoomSeatAction.ShiftSupport || intent.Silhouette != _silhouette) &&
                (_phase == RoomSeatPhase.Seated || _phase == RoomSeatPhase.Shifting))
            {
                if (intent.Silhouette != _silhouette)
                {
                    _fromSilhouette = _silhouette;
                    _silhouette = intent.Silhouette;
                    _shiftBlend = 0f;
                    EnterPhase(RoomSeatPhase.Shifting);
                }
            }
            else if (intent.Action == RoomSeatAction.Enter && _phase == RoomSeatPhase.Cancelling)
            {
                _silhouette = _fromSilhouette = intent.Silhouette;
                _shiftBlend = 1f;
                EnterPhase(RoomSeatPhase.Lowering);
            }
        }

        public void SnapSeatedForComparison(SeatSilhouette silhouette)
        {
            if (!_geometry.Valid) return;
            _silhouette = _fromSilhouette = silhouette;
            _intent = new RoomSeatIntent
            {
                Active = true,
                Action = RoomSeatAction.Hold,
                Silhouette = silhouette,
                ViewTurnDeg = _intent.ViewTurnDeg
            };
            _phase = RoomSeatPhase.Seated;
            _phaseTime = 0f;
            _seatWeight = 1f;
            _shiftBlend = 1f;
            _pelvisOnLedge = 1f;
            _leftFootPlanted = 0f;
            _rightFootPlanted = 0f;
        }

        public void CancelImmediate()
        {
            if (Active && _phase != RoomSeatPhase.Cancelling) BeginCancel();
        }

        public void Reset()
        {
            _phase = RoomSeatPhase.Idle;
            _phaseTime = 0f;
            _seatWeight = 0f;
            _shiftBlend = 1f;
            _cancelStartWeight = 0f;
            _pelvisOnLedge = 0f;
            _leftFootPlanted = 1f;
            _rightFootPlanted = 1f;
            _leftHandContact = 0f;
            _rightHandContact = 0f;
            _leftHandRelease = 0f;
            _rightHandRelease = 0f;
            _lookDeg = Vector2.zero;
            _ease = _torsoTurn = 0f;
            _handOffset = Vector2.zero;
            _pendulumAngle = 0f;
            _pendulumVel = 0f;
            _exitRequested = false;
            _walkVelocity = Vector3.zero;
        }

        private void BeginCancel()
        {
            _cancelStartWeight = _seatWeight;
            _exitRequested = false;
            _walkVelocity = Vector3.zero;
            EnterPhase(RoomSeatPhase.Cancelling);
        }

        private void EnterPhase(RoomSeatPhase next)
        {
            _phase = next;
            _phaseTime = 0f;
        }

        public float TargetSitYaw()
        {
            Vector3 fwd = _geometry.OutwardNormal;
            if (Mathf.Abs(_intent.ViewTurnDeg) > 0.01f)
                fwd = Quaternion.Euler(0f, _intent.ViewTurnDeg, 0f) * fwd;
            // Relative to model _frontFacingYaw (so 0 = facing viewer -Z).
            float worldYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            return Mathf.DeltaAngle(_frontFacingYaw, worldYaw);
        }

        public RoomSeatFeedback Step(float dt, Vector3 actorWorldPos, float actorFacingYaw, float actorSpeed = 0f)
        {
            dt = Mathf.Clamp(dt, 0f, 0.1f);
            _phaseTime += dt;
            _breathPhase += dt;
            _walkVelocity = Vector3.zero;

            // Damped passive inertia on dangling shins (zero periodic oscillation!).
            float accel = dt > 1e-4f ? (actorSpeed - _lastActorSpeed) / dt : 0f;
            _lastActorSpeed = actorSpeed;
            float targetPendulum = Mathf.Clamp(-accel * 0.4f, -6f, 6f);
            float k = 18f, d = 6.5f;
            _pendulumVel += ((targetPendulum - _pendulumAngle) * k - _pendulumVel * d) * dt;
            _pendulumAngle = Mathf.Clamp(_pendulumAngle + _pendulumVel * dt, -10f, 10f);

            // Smooth gaze lead while seated.
            Vector2 desiredLook = (_phase == RoomSeatPhase.Seated || _phase == RoomSeatPhase.Shifting) && _intent.LookAway
                ? new Vector2(Mathf.Clamp(_intent.LookOffsetDeg.x, -55f, 55f), Mathf.Clamp(_intent.LookOffsetDeg.y, -25f, 25f))
                : Vector2.zero;
            _lookDeg = Vector2.Lerp(_lookDeg, desiredLook, 1f - Mathf.Exp(-dt * 5.2f));

            // The head leads. The chest follows sustained attention without rotating the seat anchor.
            _torsoTurn = Mathf.Lerp(_torsoTurn, _lookDeg.x * 0.27f, 1f - Mathf.Exp(-dt * 3.2f));
            _ease = Mathf.Lerp(_ease, Mathf.Clamp01(_intent.Ease), 1f - Mathf.Exp(-dt * 2.8f));

            _handOffset = Vector2.Lerp(_handOffset, Vector2.ClampMagnitude(_intent.HandOffset, .7f),
                1f - Mathf.Exp(-dt * 8f));
            // Smooth free-hand lift & re-settle.
            float wantLeftFree = (_phase == RoomSeatPhase.Seated || _phase == RoomSeatPhase.Shifting) && _intent.FreeHandSide > 0 ? 1f : 0f;
            float wantRightFree = (_phase == RoomSeatPhase.Seated || _phase == RoomSeatPhase.Shifting) && _intent.FreeHandSide < 0 ? 1f : 0f;
            _leftHandRelease = Mathf.MoveTowards(_leftHandRelease, wantLeftFree, dt * 3.0f);
            _rightHandRelease = Mathf.MoveTowards(_rightHandRelease, wantRightFree, dt * 3.0f);

            float standClearance = Mathf.Clamp(_thighLength * 0.72f, 0.22f, 0.34f);
            Vector3 standPos = _geometry.Valid ? _geometry.StandAnchor(standClearance, _intent.SideOffset) : actorWorldPos;
            Vector3 seatPos = _geometry.Valid ? _geometry.SeatAnchor(_thighLength, _intent.SideOffset) : actorWorldPos;
            float sitYaw = _geometry.Valid ? TargetSitYaw() : actorFacingYaw;
            _desiredYaw = actorFacingYaw;

            switch (_phase)
            {
                case RoomSeatPhase.Idle:
                    _seatWeight = 0f;
                    _pelvisOnLedge = 0f;
                    _leftFootPlanted = 1f;
                    _rightFootPlanted = 1f;
                    _leftHandContact = 0f;
                    _rightHandContact = 0f;
                    break;

                case RoomSeatPhase.Approaching:
                {
                    Vector3 to = standPos - actorWorldPos;
                    to.y = 0f;
                    float dist = to.magnitude;
                    _seatWeight = 0f;
                    _pelvisOnLedge = 0f;
                    _leftFootPlanted = 1f;
                    _rightFootPlanted = 1f;
                    if (dist <= 0.08f)
                    {
                        _walkVelocity = Vector3.zero;
                        EnterPhase(RoomSeatPhase.Turning);
                    }
                    else
                    {
                        Vector3 dir = to / dist;
                        // Keep commanded speed inside MotionBricks' real walk range (avoid stalled glide).
                        _walkVelocity = dir * WalkSpeedMps;
                        _desiredYaw = Mathf.DeltaAngle(_frontFacingYaw, Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg);
                    }
                    break;
                }

                case RoomSeatPhase.Turning:
                {
                    float t = Mathf.Clamp01(_phaseTime / TurnDuration);
                    // Discrete target heading so M17Backend plans ONE smooth turn without thrashing generation++.
                    _desiredYaw = sitYaw;
                    _seatWeight = 0f;
                    _pelvisOnLedge = 0f;
                    _leftFootPlanted = 1f;
                    _rightFootPlanted = 1f;
                    if (t >= 1f || (Mathf.Abs(Mathf.DeltaAngle(actorFacingYaw, sitYaw)) < 8f && _phaseTime > 0.55f))
                        EnterPhase(RoomSeatPhase.Lowering);
                    break;
                }

                case RoomSeatPhase.Lowering:
                {
                    float u = Mathf.Clamp01(_phaseTime / LowerDuration);
                    _desiredYaw = sitYaw;
                    _seatWeight = Mathf.SmoothStep(0f, 1f, u);
                    _pelvisOnLedge = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.30f, 0.90f, u));
                    bool feetReach = SeatAllowsFloorPlant();
                    float release = feetReach ? 1f : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 0.95f, u));
                    _leftFootPlanted = release;
                    _rightFootPlanted = release;
                    if (u >= 1f)
                    {
                        EnterPhase(_exitRequested ? RoomSeatPhase.Rising : RoomSeatPhase.Seated);
                    }
                    break;
                }

                case RoomSeatPhase.Seated:
                {
                    _desiredYaw = sitYaw;
                    _seatWeight = 1f;
                    _shiftBlend = 1f;
                    _pelvisOnLedge = 1f;
                    float plant = SeatAllowsFloorPlant() ? 1f : 0f;
                    _leftFootPlanted = plant;
                    _rightFootPlanted = plant;
                    break;
                }

                case RoomSeatPhase.Shifting:
                {
                    _desiredYaw = sitYaw;
                    _seatWeight = 1f;
                    _shiftBlend = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_phaseTime / ShiftDuration));
                    _pelvisOnLedge = 1f;
                    float plant = SeatAllowsFloorPlant() ? 1f : 0f;
                    _leftFootPlanted = plant;
                    _rightFootPlanted = plant;
                    if (_phaseTime >= ShiftDuration)
                    {
                        _shiftBlend = 1f;
                        _fromSilhouette = _silhouette;
                        EnterPhase(_exitRequested ? RoomSeatPhase.Rising : RoomSeatPhase.Seated);
                    }
                    break;
                }

                case RoomSeatPhase.Rising:
                {
                    _desiredYaw = sitYaw;
                    if (_phaseTime < RisePlantDuration)
                    {
                        // Phase 1 of stand-up: re-establish BOTH feet on the floor BEFORE lifting hips.
                        float p = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_phaseTime / RisePlantDuration));
                        _seatWeight = Mathf.Lerp(1f, 0.85f, p);
                        _pelvisOnLedge = Mathf.Lerp(1f, 0.72f, p);
                        _leftFootPlanted = Mathf.Lerp(_leftFootPlanted, 1f, p);
                        _rightFootPlanted = Mathf.Lerp(_rightFootPlanted, 1f, p);
                    }
                    else
                    {
                        float r = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((_phaseTime - RisePlantDuration) / RiseStandDuration));
                        _seatWeight = Mathf.Lerp(0.85f, 0f, r);
                        _pelvisOnLedge = Mathf.Lerp(0.72f, 0f, Mathf.InverseLerp(0f, 0.45f, r));
                        _leftFootPlanted = 1f;
                        _rightFootPlanted = 1f;
                        if (r >= 1f)
                        {
                            _departDir = _geometry.OutwardNormal;
                            EnterPhase(RoomSeatPhase.Departing);
                        }
                    }
                    break;
                }

                case RoomSeatPhase.Departing:
                {
                    float dU = Mathf.Clamp01(_phaseTime / DepartDuration);
                    _seatWeight = 0f;
                    _pelvisOnLedge = 0f;
                    _leftFootPlanted = 1f;
                    _rightFootPlanted = 1f;
                    Vector3 fwd = _departDir.sqrMagnitude > 0.01f ? _departDir.normalized : _geometry.OutwardNormal;
                    // Command steady MotionBricks walk (stop cleanly before Reset so braking settles on planted feet).
                    _walkVelocity = dU < 0.85f ? fwd * WalkSpeedMps : Vector3.zero;
                    _desiredYaw = Mathf.DeltaAngle(_frontFacingYaw, Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg);
                    if (dU >= 1f)
                    {
                        Reset();
                    }
                    break;
                }

                case RoomSeatPhase.Cancelling:
                {
                    float cU = Mathf.Clamp01(_phaseTime / CancelDuration);
                    float ease = Mathf.SmoothStep(0f, 1f, cU);
                    _desiredYaw = sitYaw;
                    _seatWeight = Mathf.Lerp(_cancelStartWeight, 0f, ease);
                    _pelvisOnLedge = Mathf.Lerp(_pelvisOnLedge, 0f, ease);
                    _leftFootPlanted = Mathf.Lerp(_leftFootPlanted, 1f, ease);
                    _rightFootPlanted = Mathf.Lerp(_rightFootPlanted, 1f, ease);
                    if (cU >= 1f)
                    {
                        Reset();
                    }
                    break;
                }
            }

            UpdateHandFeedback();
            return new RoomSeatFeedback(
                _phase, _silhouette, Active,
                _phase == RoomSeatPhase.Seated && _leftHandRelease < 0.05f && _rightHandRelease < 0.05f,
                _phase != RoomSeatPhase.Idle && _phase != RoomSeatPhase.Cancelling,
                _seatWeight, _pelvisOnLedge,
                _leftFootPlanted, _rightFootPlanted,
                _leftHandContact, _rightHandContact,
                HandKind(true), HandKind(false),
                ComputeAvailableHand(),
                SuppressesFootLock,
                _desiredYaw, _walkVelocity, _phaseTime, seatPos);
        }

        private bool SeatAllowsFloorPlant()
        {
            if (!_geometry.Valid) return true;
            float seatDrop = _geometry.SurfaceTopY - _geometry.FloorY;
            return seatDrop <= _shinLength + _ankleHeight + 0.03f;
        }

        private HandSupportKind HandKind(bool left)
        {
            if (_seatWeight < 0.5f) return HandSupportKind.None;
            float rel = left ? _leftHandRelease : _rightHandRelease;
            if (rel > 0.35f) return HandSupportKind.None;
            switch (_silhouette)
            {
                case SeatSilhouette.BackLeanHands: return HandSupportKind.LedgeTop;
                case SeatSilhouette.ForwardHandsOnLap: return HandSupportKind.Thigh;
                case SeatSilhouette.ChinProp: return left ? HandSupportKind.Chin : HandSupportKind.Thigh;
                default: return HandSupportKind.None;
            }
        }

        private void UpdateHandFeedback()
        {
            float baseW = Mathf.InverseLerp(0.55f, 1.0f, _seatWeight);
            _leftHandContact = baseW * (1f - _leftHandRelease);
            _rightHandContact = baseW * (1f - _rightHandRelease);
        }

        private SeatAvailableHand ComputeAvailableHand()
        {
            bool lFree = _leftHandContact < 0.35f;
            bool rFree = _rightHandContact < 0.35f;
            if (lFree && rFree) return SeatAvailableHand.Both;
            if (lFree) return SeatAvailableHand.Left;
            if (rFree) return SeatAvailableHand.Right;
            return SeatAvailableHand.None;
        }

        private struct PoseParams
        {
            public float SpinePitch, ChestPitch, HeadPitch, HeadRoll;
            public float ShoulderDropDeg;
            public float HipSetbackOffset;
        }

        private static PoseParams ParamsFor(SeatSilhouette s)
        {
            switch (s)
            {
                case SeatSilhouette.BackLeanHands:
                    return new PoseParams
                    {
                        SpinePitch = -15f,
                        ChestPitch = -10f,
                        HeadPitch = 6f,
                        HeadRoll = -4f,
                        ShoulderDropDeg = 8f,
                        HipSetbackOffset = 0.02f
                    };
                case SeatSilhouette.ChinProp:
                    return new PoseParams
                    {
                        SpinePitch = 14f,
                        ChestPitch = 9f,
                        HeadPitch = -10f,
                        HeadRoll = -8f,
                        ShoulderDropDeg = 8f,
                        HipSetbackOffset = -0.02f
                    };
                default: // ForwardHandsOnLap (relaxed slump per R01 Sintel 11:36)
                    return new PoseParams
                    {
                        SpinePitch = 18f,
                        ChestPitch = 11f,
                        HeadPitch = -19f,
                        HeadRoll = 3f,
                        ShoulderDropDeg = 12f,
                        HipSetbackOffset = -0.01f
                    };
            }
        }

        private static PoseParams LerpParams(PoseParams a, PoseParams b, float t) => new PoseParams
        {
            SpinePitch = Mathf.Lerp(a.SpinePitch, b.SpinePitch, t),
            ChestPitch = Mathf.Lerp(a.ChestPitch, b.ChestPitch, t),
            HeadPitch = Mathf.Lerp(a.HeadPitch, b.HeadPitch, t),
            HeadRoll = Mathf.Lerp(a.HeadRoll, b.HeadRoll, t),
            ShoulderDropDeg = Mathf.Lerp(a.ShoulderDropDeg, b.ShoulderDropDeg, t),
            HipSetbackOffset = Mathf.Lerp(a.HipSetbackOffset, b.HipSetbackOffset, t)
        };

        public void ApplyPose(PoseFrame frame)
        {
            if (frame == null || !_geometry.Valid || _seatWeight <= 0.001f) return;
            if (!frame.HasBone(H.Hips)) return;

            MeasureRig(frame);

            float w = Mathf.Clamp01(_seatWeight);
            PoseParams pA = ParamsFor(_fromSilhouette);
            PoseParams pB = ParamsFor(_silhouette);
            PoseParams pr = LerpParams(pA, pB, _shiftBlend);

            float style = Mathf.Clamp01(Composure);
            float lap = Mathf.Lerp(_fromSilhouette == SeatSilhouette.ForwardHandsOnLap ? 1f : 0f,
                _silhouette == SeatSilhouette.ForwardHandsOnLap ? 1f : 0f, _shiftBlend);
            float upright = style * lap;
            pr.SpinePitch = Mathf.Lerp(pr.SpinePitch, 6f + 5f * _ease, upright);
            pr.ChestPitch = Mathf.Lerp(pr.ChestPitch, 1f + 4f * _ease, upright);
            pr.HeadPitch = Mathf.Lerp(pr.HeadPitch, -7f + 2f * _ease, upright);
            pr.ShoulderDropDeg = Mathf.Lerp(pr.ShoulderDropDeg, 5f, upright);

            // Subtle breathing micro-motion (NOT leg swing, NOT idle timer): exhale drops shoulders gently.
            float breath = Mathf.Sin(_breathPhase * 1.15f) * 0.5f + 0.5f;
            float breathDrop = breath * 1.2f * w;

            Vector3 fwd = _geometry.OutwardNormal;
            if (Mathf.Abs(_intent.ViewTurnDeg) > 0.01f)
                fwd = Quaternion.Euler(0f, _intent.ViewTurnDeg, 0f) * fwd;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized; // left-handed Unity: up × fwd = right side of facing dir

            // 1. Place pelvis onto the real ledge top surface (relative to FloorY, NEVER moving the floor).
            Matrix4x4 hipsBase = frame.WorldMatrix(H.Hips);
            Vector3 baseHipsPos = hipsBase.GetColumn(3);
            Quaternion baseHipsRot = hipsBase.rotation;

            Vector3 seatSpot = _geometry.SeatAnchor(_thighLength, _intent.SideOffset);
            float pelvisClearance = Mathf.Clamp(_geometry.ActorHeight * 0.058f, 0.072f, 0.11f);
            Vector3 targetHips = seatSpot + Vector3.up * pelvisClearance - fwd * pr.HipSetbackOffset;
            // During Cancel, hold horizontal pelvis at current vertical projection above standing feet
            // so ankles straighten in place instead of skating sideways across the floor.
            if (_phase == RoomSeatPhase.Cancelling)
                targetHips = new Vector3(baseHipsPos.x, targetHips.y, baseHipsPos.z);
            // Pre-rise lean forward over planted feet so rising looks physically motivated.
            if (_phase == RoomSeatPhase.Rising)
            {
                float prep = _phaseTime < RisePlantDuration
                    ? Mathf.SmoothStep(0f, 1f, _phaseTime / RisePlantDuration)
                    : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.5f, (_phaseTime - RisePlantDuration) / RiseStandDuration));
                targetHips += fwd * (0.09f * prep) - Vector3.up * (0.01f * prep);
            }

            Vector3 blendedHips = Vector3.Lerp(baseHipsPos, targetHips, w);
            // Keep standing feet anchored vertically during transition; pelvis tilts naturally with silhouette.
            Quaternion hipsPitch = Quaternion.AngleAxis(pr.SpinePitch * 0.25f * w, right);
            Quaternion hipsRot = Quaternion.Slerp(baseHipsRot, hipsPitch * baseHipsRot, w);
            ApplyHipsAndUpper(frame, blendedHips, hipsRot, fwd, right, pr, w, breathDrop);
        }

        private void MeasureRig(PoseFrame frame)
        {
            if (_measured) return;
            if (!frame.HasBone(H.LeftUpperLeg) || !frame.HasBone(H.LeftLowerLeg) || !frame.HasBone(H.LeftFoot)) return;
            Vector3 hip = frame.WorldMatrix(H.LeftUpperLeg).GetColumn(3);
            Vector3 knee = frame.WorldMatrix(H.LeftLowerLeg).GetColumn(3);
            Vector3 ankle = frame.WorldMatrix(H.LeftFoot).GetColumn(3);
            float t = Vector3.Distance(hip, knee);
            float s = Vector3.Distance(knee, ankle);
            if (t > 0.1f && s > 0.1f)
            {
                _thighLength = t;
                _shinLength = s;
                _ankleHeight = Mathf.Max(0.035f, ankle.y - _geometry.FloorY);
                _measured = true;
            }
        }

        private void ApplyHipsAndUpper(
            PoseFrame frame, Vector3 hipsWorld, Quaternion hipsRot,
            Vector3 fwd, Vector3 right, PoseParams pr, float w, float breathDrop)
        {
            // Write hips via PoseFrame.SetWorldPose so any intermediate Armature/scale/origin is handled exactly.
            if (_hipsBone != null)
            {
                frame.SetWorldPose(_hipsBone, hipsWorld, hipsRot);
            }
            else
            {
                Vector3 rootPos = frame.HasRootPose ? frame.RootWorldPosition : Vector3.zero;
                Quaternion rootRot = frame.HasRootPose ? frame.RootWorldRotation : Quaternion.identity;
                frame.HipsLocalPosition = Quaternion.Inverse(rootRot) * (hipsWorld - rootPos);
                frame.SetRotation(H.Hips, Quaternion.Inverse(rootRot) * hipsRot);
            }

            // 2. Spine, Chest, Shoulders, Neck & Head (unloaded silhouette + LookAway gaze lead).
            float prepForward = _phase == RoomSeatPhase.Rising
                ? (_phaseTime < RisePlantDuration
                    ? Mathf.SmoothStep(0f, 1f, _phaseTime / RisePlantDuration) * 18f
                    : (1f - Mathf.SmoothStep(0f, 1f, (_phaseTime - RisePlantDuration) / RiseStandDuration)) * 18f)
                : 0f;

            if (frame.HasBone(H.Spine))
                frame.AddWorldRotation(H.Spine, right, (pr.SpinePitch + prepForward * 0.6f) * w);
            if (frame.HasBone(H.Chest))
                frame.AddWorldRotation(H.Chest, right, (pr.ChestPitch + prepForward * 0.4f + breathDrop) * w);
            float style = Mathf.Clamp01(Composure);
            float follow = style * _torsoTurn * w;
            if (frame.HasBone(H.Chest))
            {
                frame.AddWorldRotation(H.Chest, Vector3.up, follow - 12f * style * w);
                frame.AddWorldRotation(H.Chest, fwd, (2f + _ease * 3f) * style * w);
            }
            if (frame.HasBone(H.UpperChest))
                frame.AddWorldRotation(H.UpperChest, right, breathDrop * 0.5f * w);

            // Shoulders drop relaxed rather than shrugging up.
            if (frame.HasBone(H.LeftShoulder))
                frame.AddWorldRotation(H.LeftShoulder, fwd, pr.ShoulderDropDeg * w);
            if (frame.HasBone(H.RightShoulder))
                frame.AddWorldRotation(H.RightShoulder, fwd, -pr.ShoulderDropDeg * w);

            // Gaze leads body: head yaw/pitch responds to LookAway without shifting pelvis or hands.
            float lookYaw = _lookDeg.x * w - follow;
            float lookPitch = _lookDeg.y * w;
            if (frame.HasBone(H.Neck))
            {
                frame.AddWorldRotation(H.Neck, Vector3.up, lookYaw * 0.35f);
                frame.AddWorldRotation(H.Neck, right, (pr.HeadPitch * 0.35f + lookPitch * 0.35f) * w);
            }
            if (frame.HasBone(H.Head))
            {
                frame.AddWorldRotation(H.Head, Vector3.up, lookYaw * 0.65f);
                frame.AddWorldRotation(H.Head, right, (pr.HeadPitch * 0.65f + lookPitch * 0.65f) * w);
                frame.AddWorldRotation(H.Head, fwd, pr.HeadRoll * w);
            }

            // 3. Legs: thighs rest along bench top, knees clear edge, calves dangle cleanly OR plant on floor.
            Vector3 leftKnee = Vector3.zero, rightKnee = Vector3.zero;
            bool plantForRise = _phase == RoomSeatPhase.Rising || SeatAllowsFloorPlant();
            for (int side = 0; side < 2; side++)
            {
                float sgn = side == 0 ? -1f : 1f; // -right = left
                H upper = side == 0 ? H.LeftUpperLeg : H.RightUpperLeg;
                H foot = side == 0 ? H.LeftFoot : H.RightFoot;
                if (!frame.HasBone(upper) || !frame.HasBone(foot)) continue;

                Vector3 hipJoint = frame.WorldMatrix(upper).GetColumn(3);
                // Slight natural leg asymmetry (break symmetry!).
                float spread = 0.03f * sgn + (side == 1 ? 0.015f : 0f);
                float gather = style * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, w));
                spread = Mathf.Lerp(spread, -sgn * _thighLength * 0.085f, gather);
                Vector3 kneeGoal = hipJoint + fwd * (_thighLength * 0.92f) + right * spread - Vector3.up * (_thighLength * 0.05f);
                if (side == 0) leftKnee = kneeGoal;
                else rightKnee = kneeGoal;

                Vector3 ankleGoal;
                Quaternion ankleRot;
                if (plantForRise && (_phase == RoomSeatPhase.Rising || _phase == RoomSeatPhase.Seated || _phase == RoomSeatPhase.Shifting || _phase == RoomSeatPhase.Lowering))
                {
                    float stand = _phase == RoomSeatPhase.Rising
                        ? Mathf.SmoothStep(0f, 1f, _phaseTime / RisePlantDuration) : 0f;
                    float tuck = Mathf.Lerp(0.04f + (side == 0 ? _shinLength * .2f * gather : 0f), .14f, stand);
                    float plantY = _geometry.FloorY + _ankleHeight;
                    ankleGoal = new Vector3(
                        kneeGoal.x - fwd.x * tuck,
                        Mathf.Max(plantY, kneeGoal.y - _shinLength),
                        kneeGoal.z - fwd.z * tuck);
                    ankleRot = Quaternion.LookRotation(fwd, Vector3.up);
                }
                else
                {
                    // Natural dangling shin off ledge edge with damped inertia (zero periodic swing!).
                    float swayDeg = _pendulumAngle + (side == 0 ? -3f : 2f); // subtle resting offset
                    Vector3 shinDir = Quaternion.AngleAxis(swayDeg, right) * Vector3.down;
                    float dangleY = Mathf.Max(_geometry.FloorY + _ankleHeight, kneeGoal.y + shinDir.y * _shinLength);
                    ankleGoal = new Vector3(
                        kneeGoal.x + shinDir.x * _shinLength,
                        dangleY,
                        kneeGoal.z + shinDir.z * _shinLength);
                    // Relaxed plantar-flexed hanging foot.
                    ankleRot = Quaternion.AngleAxis(18f, right) * Quaternion.LookRotation(fwd, Vector3.up);
                }

                // Stagger hanging shoes only. Ease back to double support before the rise.
                float suspended = 1f - (side == 0 ? _leftFootPlanted : _rightFootPlanted);
                ankleGoal += (right * 0.15f - fwd * (side == 0 ? 0.29f : 0.025f))
                    * (_shinLength * gather * suspended);

                // Online 2-bone IK through PoseFrame.
                frame.SolveLeg(side, ankleGoal, fwd, w, ankleRot);
                Vector3 solvedFoot = frame.WorldMatrix(foot).GetColumn(3);
                if (side == 0) LastLeftFootWorld = solvedFoot;
                else LastRightFootWorld = solvedFoot;
            }

            // 4. Arms & palms: solve exact contact anchors for each silhouette via 2-bone IK.
            LastHipsWorld = frame.WorldMatrix(H.Hips).GetColumn(3);
            Vector3 headWorld = frame.HasBone(H.Head) ? (Vector3)frame.WorldMatrix(H.Head).GetColumn(3) : LastHipsWorld + Vector3.up * 0.55f;
            float handPad = Mathf.Clamp(_geometry.ActorHeight * 0.022f, 0.024f, 0.042f);

            for (int side = 0; side < 2; side++)
            {
                bool isLeft = side == 0;
                float sgn = isLeft ? -1f : 1f;
                H upperArm = isLeft ? H.LeftUpperArm : H.RightUpperArm;
                H foreArm = isLeft ? H.LeftLowerArm : H.RightLowerArm;
                H hand = isLeft ? H.LeftHand : H.RightHand;
                if (!frame.HasBone(upperArm) || !frame.HasBone(foreArm) || !frame.HasBone(hand)) continue;

                float release = isLeft ? _leftHandRelease : _rightHandRelease;
                Vector3 kneeRef = isLeft ? leftKnee : rightKnee;
                Vector3 hipJoint = frame.WorldMatrix(isLeft ? H.LeftUpperLeg : H.RightUpperLeg).GetColumn(3);
                Vector3 thighMid = Vector3.Lerp(hipJoint, kneeRef, 0.58f);

                Vector3 targetA = ArmTarget(_fromSilhouette, isLeft, sgn, LastHipsWorld, headWorld, thighMid, kneeRef, fwd, right, handPad, out Vector3 poleA, out HandSupportKind kindA);
                Vector3 targetB = ArmTarget(_silhouette, isLeft, sgn, LastHipsWorld, headWorld, thighMid, kneeRef, fwd, right, handPad, out Vector3 poleB, out HandSupportKind kindB);
                Vector3 restTarget = Vector3.Lerp(targetA, targetB, _shiftBlend);
                Vector3 pole = Vector3.Slerp(poleA, poleB, _shiftBlend);

                // Let go of the cheek before standing, while the pelvis still has support.
                float lapWeight = Mathf.Lerp(kindA == HandSupportKind.Thigh ? 1f : 0f,
                    kindB == HandSupportKind.Thigh ? 1f : 0f, _shiftBlend);
                if (_phase == RoomSeatPhase.Rising && kindB == HandSupportKind.Chin)
                {
                    float down = Mathf.SmoothStep(0f, 1f, _phaseTime / RisePlantDuration) * style;
                    Vector3 thigh = ArmTarget(SeatSilhouette.ForwardHandsOnLap, isLeft, sgn,
                        LastHipsWorld, headWorld, thighMid, kneeRef, fwd, right, handPad, out var elbow, out _);
                    restTarget = Vector3.Lerp(restTarget, thigh, down) + fwd * (down * (1f - down) * .38f);
                    pole = Vector3.Slerp(pole, elbow, down);
                    lapWeight = Mathf.Lerp(lapWeight, 1f, down);
                }

                // Free-hand lift target: moves cleanly away from body in open space without breaking pelvis anchor.
                Vector3 freeTarget = headWorld + _geometry.ActorHeight * (
                    fwd * .245f + right * (.078f * sgn) - Vector3.up * .096f
                    + .265f * (Vector3.right * _handOffset.x + Vector3.up * _handOffset.y));
                pole=Vector3.Slerp(pole,(right*sgn*.65f-Vector3.up).normalized,release);
                Vector3 armTarget = Vector3.Lerp(restTarget, freeTarget, release);

                float armWeight = w;
                frame.SolveTwoBone(upperArm, foreArm, hand, armTarget, pole, armWeight);

                // Align the wrist with the receiving thigh using the actual rig, never a fixed local axis.
                H knuckle = isLeft ? H.LeftMiddleProximal : H.RightMiddleProximal;
                if (style > 0f && frame.HasBone(knuckle))
                {
                    Vector3 fingers = (Vector3)frame.WorldMatrix(knuckle).GetColumn(3)
                        - (Vector3)frame.WorldMatrix(hand).GetColumn(3);
                    Vector3 along = fwd - right * (sgn * .65f) - Vector3.up * .13f;
                    along=Vector3.Slerp(along,fwd + Vector3.up*(.18f+.52f*_handOffset.y),release);
                    Vector3 axis = Vector3.Cross(fingers, along);
                    if (axis.sqrMagnitude > 1e-8f)
                        frame.AddWorldRotation(hand, axis.normalized,
                            Mathf.Min(85f, Vector3.Angle(fingers, along)) * style * Mathf.Lerp(lapWeight,1f,release) * w);
                }

                // Expose visual support metadata on PoseFrame for downstream garment/review layers.
                if (w > 0.5f && release < 0.35f && kindB != HandSupportKind.None)
                {
                    frame.SetHandSupport(isLeft, new PoseFrame.HandSupport(armTarget, armTarget - Vector3.up * handPad, Vector3.up, w * (1f - release)));
                }
                else
                {
                    frame.SetHandSupport(isLeft, default);
                }

                Vector3 solvedHand = frame.WorldMatrix(hand).GetColumn(3);
                if (isLeft) LastLeftHandWorld = solvedHand;
                else LastRightHandWorld = solvedHand;
            }
        }

        private Vector3 ArmTarget(
            SeatSilhouette sil, bool isLeft, float sgn,
            Vector3 hips, Vector3 head, Vector3 thighMid, Vector3 knee,
            Vector3 fwd, Vector3 right, float handPad,
            out Vector3 pole, out HandSupportKind kind)
        {
            switch (sil)
            {
                case SeatSilhouette.BackLeanHands:
                    // Both palms press flat onto the ledge top behind hips, elbows pointing back-out.
                    kind = HandSupportKind.LedgeTop;
                    pole = (-fwd - Vector3.up * 0.25f + right * (0.45f * sgn)).normalized;
                    return new Vector3(
                        hips.x - fwd.x * 0.25f + right.x * (0.18f * sgn),
                        _geometry.SurfaceTopY + handPad * 1.15f,
                        hips.z - fwd.z * 0.25f + right.z * (0.18f * sgn));

                case SeatSilhouette.ChinProp:
                    if (isLeft)
                    {
                        // Near (left) hand cups under chin; elbow angles down onto left thigh.
                        kind = HandSupportKind.Chin;
                        pole = (fwd * 0.75f - Vector3.up * 0.90f + right * (-0.25f)).normalized;
                        return head - Vector3.up * 0.025f + fwd * 0.055f + right * (-0.03f);
                    }
                    kind = HandSupportKind.Thigh;
                    pole = (-fwd * 0.25f + right * 0.85f - Vector3.up * 0.25f).normalized;
                    return Vector3.Lerp(thighMid, knee, 0.22f) + Vector3.up * (handPad * (2.4f + .55f * Mathf.Clamp01(Composure)));

                default: // ForwardHandsOnLap
                    kind = HandSupportKind.Thigh;
                    pole = (-fwd * 0.20f + right * (0.85f * sgn) - Vector3.up * 0.25f).normalized;
                    Vector3 lap = Vector3.Lerp(thighMid, knee, 0.30f) + Vector3.up * (handPad * 2.5f);
                    Vector3 across = Vector3.Lerp(thighMid, knee, isLeft ? 0.08f : 0.32f)
                        + Vector3.up * (handPad * (isLeft ? 3.85f : 2.8f))
                        - right * (sgn * _thighLength * 0.17f);
                    return Vector3.Lerp(lap, across, Composure);
            }
        }

    }
}
#endif
