#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    private RoomSeatSkill _roomSeat;
    private RoomSeatFeedback _seatFeedback;
    private float _seatClock;
    private float _seatNextLog;
    private RoomSeatPhase _seatPrevPhase = RoomSeatPhase.Idle;
    private bool _seatStartPlaced;
    private bool _seatInterruptFired;
    private bool _seatEntered, _seatLooked, _seatFreed, _seatResettle, _seatShifted, _seatExited;
    private float _seatEdgeWorldX;
    private float _seatTopWorldY;
    private float _seatUnitScale;
    private float _seatLastActorScreenX;
    private bool _seatHasGeom;
    private bool _seatModeActive;
    private bool _seatUsable;
    private float _seatDistance;
    private bool AutonomousSeat => LifeReview.SeatEnabled && LifeReview.Balance &&
        LifeReview.SeatMode == "auto" && _roomSeat != null;

    // R07 public skill API surface (forwarded to RoomSeatSkill).
    internal RoomSeatFeedback CurrentSeatFeedback => _seatFeedback;
    internal void ConfigureRoomSeat(RoomSeatGeometry geometry) => _roomSeat?.Configure(geometry);
    internal void RequestRoomSeat(RoomSeatIntent intent)
    {
        if (_roomSeat == null) return;
        _seatModeActive = intent.Active || _roomSeat.Active;
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        // Use existing room feedback when available. Keep injected comparisons independent.
        if (_court?.Balance != null && !IsSeatDemo(LifeReview.SeatMode))
            intent.Ease = Mathf.Max(_court.Balance.Settled, _court.Balance.Ease) * (1f - _court.Balance.Focus);
#endif
        _roomSeat.Request(intent);
    }

    public static bool IsSeatDemo(string mode) =>
        mode == "cycle" || mode == "interrupt" || mode == "compare_back" ||
        mode == "compare_lap" || mode == "compare_chin";

    private void InitRoomSeat()
    {
        if (_roomSeat != null) return;
        _roomSeat = new RoomSeatSkill
        {
            Composure = Environment.GetEnvironmentVariable("FX_SEAT_COMPOSED") == "0" ? 0f : 1f
        };
        _roomSeat.SetFrontFacingYaw(_frontFacingYaw);
        _roomSeat.BindHips(_bodyPoseCommit?.Rig?.GetBoneTransform(HumanBodyBones.Hips));
        _bodyPoseCommit?.RegisterLayer(_roomSeat, FxPose.Role.Seat);
        if (LifeReview.SeatEnabled && IsSeatDemo(LifeReview.SeatMode))
        {
            _seatModeActive = true;
            _seatClock = 0f;
            Debug.Log($"[RoomSeat] init mode={LifeReview.SeatMode} height={LifeReview.SeatHeightSet:F3} startOffPx={LifeReview.SeatStartOffsetPx:F0}");
        }
    }

    private void DisposeRoomSeat()
    {
        if (_roomSeat != null && _bodyPoseCommit != null)
            _bodyPoseCommit.UnregisterLayer(_roomSeat);
        if (_m17 != null) _m17.SuppressFootLock = false;
        _roomSeat = null;
        _seatHasGeom = false;
        _seatModeActive = false;
    }

    internal void ControlRoomSeat(string command)
    {
        if (_roomSeat == null || string.IsNullOrEmpty(command)) return;
        // Format: seat:enter:<back|lap|chin>, seat:shift:<back|lap|chin>, seat:look:<yaw>,<pitch>,
        //         seat:free:<left|right|none>, seat:exit, seat:cancel
        var parts = command.Split(':');
        if (parts.Length < 2) return;
        string op = parts[1];
        SeatSilhouette ParseSil(string s) => s == "back" ? SeatSilhouette.BackLeanHands
            : s == "chin" ? SeatSilhouette.ChinProp : SeatSilhouette.ForwardHandsOnLap;

        if (op == "enter" && parts.Length >= 3)
            RequestRoomSeat(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Enter, Silhouette = ParseSil(parts[2]), ViewTurnDeg = -16f });
        else if (op == "shift" && parts.Length >= 3)
            RequestRoomSeat(new RoomSeatIntent { Active = true, Action = RoomSeatAction.ShiftSupport, Silhouette = ParseSil(parts[2]), ViewTurnDeg = -16f });
        else if (op == "free" && parts.Length >= 3)
        {
            int side = parts[2] == "left" ? 1 : parts[2] == "right" ? -1 : 0;
            RequestRoomSeat(new RoomSeatIntent
            {
                Active = true, Action = RoomSeatAction.Hold, Silhouette = _roomSeat.CurrentSilhouette,
                FreeHandSide = side, ViewTurnDeg = -16f
            });
        }
        else if (op == "look" && parts.Length >= 3)
        {
            var xy = parts[2].Split(',');
            float ly = 0f, lp = 0f;
            if (xy.Length >= 1) float.TryParse(xy[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ly);
            if (xy.Length >= 2) float.TryParse(xy[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lp);
            RequestRoomSeat(new RoomSeatIntent
            {
                Active = true, Action = RoomSeatAction.Hold, Silhouette = _roomSeat.CurrentSilhouette,
                LookAway = Mathf.Abs(ly) > 0.5f || Mathf.Abs(lp) > 0.5f,
                LookOffsetDeg = new Vector2(ly, lp), ViewTurnDeg = -16f
            });
        }
        else if (op == "exit")
            RequestRoomSeat(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Exit });
        else if (op == "cancel")
            RequestRoomSeat(new RoomSeatIntent { Active = false, Action = RoomSeatAction.Cancel });
        Debug.Log("[RoomSeat] cmd " + command);
    }

    internal void UpdateRoomSeatFromCourtyard(float actorCenterUv, float targetHeightPx, float ledgeHeightSet, float benchFrontXSet, float benchDepthSet, float benchHalfZSet)
    {
        if (_roomSeat == null) return;
        float body = CourtyardProjection.Body;
        _seatUnitScale = _modelHeightMeters / (9f * body);
        float uvEdgeX = (benchFrontXSet + 8f) / 16f;
        float uvToWorldX = (_modelHeightMeters * 16f) / (9f * body);
        _seatEdgeWorldX = (uvEdgeX - actorCenterUv) * uvToWorldX;
        _seatTopWorldY = isolatedWorldOrigin.y + ledgeHeightSet * _seatUnitScale;
        _seatLastActorScreenX = StageCenter;
        _seatHasGeom = targetHeightPx > 10f && _seatUnitScale > 1e-4f;
        if (!_seatHasGeom) { _seatUsable = false; _roomSeat.CancelImmediate(); return; }

        var geom = new RoomSeatGeometry(
            new Vector3(_seatEdgeWorldX, _seatTopWorldY, 0f),
            _seatTopWorldY,
            benchDepthSet * _seatUnitScale,
            benchHalfZSet * 2f * _seatUnitScale,
            Vector3.left,
            isolatedWorldOrigin.y,
            _modelHeightMeters);
        _roomSeat.Configure(geom);
        _seatUsable = geom.Valid && _seatHasGeom;
        _seatDistance = _seatEdgeWorldX / Mathf.Max(.5f, _modelHeightMeters);

        // One-time initial placement strictly inside isolated FX_COURTYARD_SEAT review sessions.
        if (LifeReview.SeatEnabled && IsSeatDemo(LifeReview.SeatMode) && !_seatStartPlaced && _pet != null)
        {
            _seatStartPlaced = true;
            float ppm = targetHeightPx / Mathf.Max(0.5f, _modelHeightMeters);
            string mode = LifeReview.SeatMode;
            if (mode == "compare_back" || mode == "compare_lap" || mode == "compare_chin")
            {
                // Place actor right at the bench front edge so all 3 silhouettes share identical framing.
                float offsetPx = (_seatEdgeWorldX - 0.14f) * ppm;
                _pet.petX = Mathf.RoundToInt(_pet.petX + offsetPx);
                float nextCenter = CourtyardProjection.Centre + (StageCenter - Screen.width * 0.5f) * (body * 9f / (16f * targetHeightPx));
                float nextEdgeWorldX = (uvEdgeX - nextCenter) * uvToWorldX;
                _roomSeat.Configure(new RoomSeatGeometry(
                    new Vector3(nextEdgeWorldX, _seatTopWorldY, 0f),
                    _seatTopWorldY, benchDepthSet * _seatUnitScale, benchHalfZSet * 2f * _seatUnitScale,
                    Vector3.left, isolatedWorldOrigin.y, _modelHeightMeters));
                var sil = mode == "compare_back" ? SeatSilhouette.BackLeanHands
                    : mode == "compare_chin" ? SeatSilhouette.ChinProp : SeatSilhouette.ForwardHandsOnLap;
                _roomSeat.SnapSeatedForComparison(sil);
                _roomSeat.Request(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Hold, Silhouette = sil, ViewTurnDeg = -16f });
            }
            else
            {
                // Start cleanly away from the bench (offset customizable via FX_SEAT_START for alternate-start test).
                float startDistM = 0.55f;
                float shiftPx = (_seatEdgeWorldX - startDistM) * ppm + LifeReview.SeatStartOffsetPx;
                _pet.petX = Mathf.RoundToInt(_pet.petX + shiftPx);
            }
            _m17NextSense = Time.realtimeSinceStartupAsDouble + 1000.0; // review drives explicit skill input only
        }
    }

    private void DriveSeatReviewSchedule()
    {
        if (!LifeReview.SeatEnabled || !IsSeatDemo(LifeReview.SeatMode) || _roomSeat == null || !_seatHasGeom) return;
        string mode = LifeReview.SeatMode;
        if (mode == "compare_back" || mode == "compare_lap" || mode == "compare_chin")
        {
            if (_seatClock >= 0.1f && !_seatEntered)
            {
                _seatEntered = true;
                var sil = mode == "compare_back" ? SeatSilhouette.BackLeanHands
                    : mode == "compare_chin" ? SeatSilhouette.ChinProp : SeatSilhouette.ForwardHandsOnLap;
                _roomSeat.SnapSeatedForComparison(sil);
            }
            return;
        }
        if (mode == "interrupt")
        {
            if (!_seatEntered && _seatClock >= 0.4f)
            {
                _seatEntered = true;
                _roomSeat.Request(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Enter, Silhouette = SeatSilhouette.ForwardHandsOnLap, ViewTurnDeg = -16f });
            }
            if (_seatEntered && !_seatInterruptFired && _seatFeedback.Phase == RoomSeatPhase.Lowering && _seatFeedback.SeatWeight >= 0.45f)
            {
                _seatInterruptFired = true;
                Debug.Log($"[RoomSeat] interrupt trigger t={_seatClock:F2} weight={_seatFeedback.SeatWeight:F2}");
                _roomSeat.Request(new RoomSeatIntent { Active = false, Action = RoomSeatAction.Cancel });
            }
            return;
        }
        // Full lifecycle: cycle / cycle_low / cycle_high / cycle_start2 (specified input for skill validation).
        if (!_seatEntered && _seatClock >= 0.4f)
        {
            _seatEntered = true;
            _roomSeat.Request(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Enter, Silhouette = SeatSilhouette.ForwardHandsOnLap, ViewTurnDeg = -16f });
        }
        else if (_seatEntered && !_seatLooked && _seatFeedback.Phase == RoomSeatPhase.Seated && _seatFeedback.PhaseTime >= 1.4f)
        {
            _seatLooked = true;
            _roomSeat.Request(new RoomSeatIntent
            {
                Active = true, Action = RoomSeatAction.Hold, Silhouette = SeatSilhouette.ForwardHandsOnLap,
                LookAway = true, LookOffsetDeg = new Vector2(36f, -6f), ViewTurnDeg = -16f
            });
        }
        else if (_seatLooked && !_seatFreed && _seatFeedback.Phase == RoomSeatPhase.Seated && _seatFeedback.PhaseTime >= 3.2f)
        {
            _seatFreed = true;
            _roomSeat.Request(new RoomSeatIntent
            {
                Active = true, Action = RoomSeatAction.Hold, Silhouette = SeatSilhouette.ForwardHandsOnLap,
                LookAway = true, LookOffsetDeg = new Vector2(18f, -4f), FreeHandSide = 1, ViewTurnDeg = -16f
            });
        }
        else if (_seatFreed && !_seatResettle && _seatFeedback.Phase == RoomSeatPhase.Seated && _seatFeedback.PhaseTime >= 5.2f)
        {
            _seatResettle = true;
            _roomSeat.Request(new RoomSeatIntent
            {
                Active = true, Action = RoomSeatAction.Hold, Silhouette = SeatSilhouette.ForwardHandsOnLap,
                LookAway = false, FreeHandSide = 0, ViewTurnDeg = -16f
            });
        }
        else if (_seatResettle && !_seatShifted && _seatFeedback.Phase == RoomSeatPhase.Seated && _seatFeedback.PhaseTime >= 6.8f)
        {
            _seatShifted = true;
            _roomSeat.Request(new RoomSeatIntent
            {
                Active = true, Action = RoomSeatAction.ShiftSupport, Silhouette = SeatSilhouette.ChinProp,
                ViewTurnDeg = -16f
            });
        }
        else if (_seatShifted && !_seatExited && _seatFeedback.Phase == RoomSeatPhase.Seated && _seatFeedback.PhaseTime >= 2.2f)
        {
            _seatExited = true;
            _roomSeat.Request(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Exit });
        }
    }

    private bool StepRoomSeat(float dt, float ppm, ControlToken token)
    {
        if (_roomSeat == null || !_seatModeActive) return false;
        _seatClock += dt;
        DriveSeatReviewSchedule();

        if (!_seatHasGeom && !_roomSeat.Active) return false;
        float currentYaw = Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw);
        float actorSpeedX = (_m17 != null && _m17.BodyState.IsValid && _m17.BodyState.LinearVelocity.HasValue)
            ? Mathf.Abs(_m17.BodyState.LinearVelocity.Value.x) : 0f;
        _seatFeedback = _roomSeat.Step(dt, Vector3.zero, currentYaw, actorSpeedX);
        if (_m17 != null) _m17.SuppressFootLock = _seatFeedback.SuppressesFootLock;

        if (!_roomSeat.Active)
        {
            if (_m17 != null) _m17.SuppressFootLock = false;
            if (AutonomousSeat && _seatModeActive)
            {
                _seatModeActive = false;
                _m17Facing = -currentYaw;
                _m17Drive.RebaseFacing(_m17Facing);
            }
            return false;
        }

        // Convert RoomSeat heading (offset from _frontFacingYaw, +90=left, -90=right)
        // into M17Backend's LocomotionIntent.Facing convention (+90=right, -90=left).
        bool wantsWalk = (_seatFeedback.Phase == RoomSeatPhase.Approaching || _seatFeedback.Phase == RoomSeatPhase.Departing)
                         && _seatFeedback.WalkVelocity.sqrMagnitude > 1e-4f;
        float m17Yaw = -_seatFeedback.DesiredFacingYaw;
        float speed = wantsWalk ? Mathf.Clamp(_seatFeedback.WalkVelocity.magnitude, 0.30f, 0.42f) : 0f;
        Vector3 m17Velocity = wantsWalk ? Quaternion.Euler(0f, m17Yaw, 0f) * Vector3.forward * speed : Vector3.zero;
        var intent = new LocomotionIntent(m17Velocity, m17Yaw, token.Epoch);
        var frame = _motion.AdvanceLocomotion(intent, dt);
        float trX = 0f;
        if (frame != null)
        {
            _smoothYaw = Mathf.DeltaAngle(0f, _smoothYaw + frame.YawDelta);
            trX = frame.Translation.x;
            // Translate ONLY from MotionBricks' real root motion while walking or finishing its braking turn.
            // Zero manual _pet.petX pushing anywhere (eliminates glued-foot horizontal sliding).
            bool allowRootShift = _seatFeedback.Phase == RoomSeatPhase.Approaching
                               || _seatFeedback.Phase == RoomSeatPhase.Departing
                               || _seatFeedback.Phase == RoomSeatPhase.Turning;
            if (allowRootShift && Mathf.Abs(trX) > 1e-6f)
            {
                _brainPixelRemainder -= trX * ppm;
                int stepPx = Mathf.RoundToInt(_brainPixelRemainder);
                _brainPixelRemainder -= stepPx;
                int center = StageCenter;
                var stage = StageSpace;
                int x = stage.LimitWalk(center, center + stepPx, null, out _, false, M19Clearance);
                _pet.petX = x - _pet.petWidth / 2;
                if (_m17 != null && _m17.BodyState.IsValid && _m17.BodyState.LinearVelocity.HasValue)
                    _clothStageMotion = new ClothStageMotion(stage, x, false, M19Clearance,
                        _m17.BodyState.LinearVelocity.Value, _brainProfile.settledSpeed);
            }
            else if (!allowRootShift)
            {
                _brainPixelRemainder = 0f;
            }
        }

        if (_seatFeedback.Phase != _seatPrevPhase || _seatClock >= _seatNextLog)
        {
            _seatPrevPhase = _seatFeedback.Phase;
            _seatNextLog = _seatClock + 0.25f;
            float lfx = _animator?.GetBoneTransform(HumanBodyBones.LeftFoot)?.position.x ?? 0f;
            float rfx = _animator?.GetBoneTransform(HumanBodyBones.RightFoot)?.position.x ?? 0f;
            Debug.Log(
                $"[RoomSeat] t={_seatClock:F2} phase={_seatFeedback.Phase} sil={_seatFeedback.Silhouette} " +
                $"op={_m17?.Operation ?? "none"} w={_seatFeedback.SeatWeight:F2} pelvis={_seatFeedback.PelvisOnLedge:F2} " +
                $"foot=({_seatFeedback.LeftFootPlanted:F2},{_seatFeedback.RightFootPlanted:F2}) " +
                $"hand=({_seatFeedback.LeftHandContact:F2},{_seatFeedback.RightHandContact:F2}) " +
                $"avail={_seatFeedback.AvailableHand} lockOff={_seatFeedback.SuppressesFootLock} " +
                $"petX={_pet.petX} walkV={speed:F2} trX={trX:F4} strideX={Mathf.Abs(lfx - rfx):F3} " +
                $"edgeX={_seatEdgeWorldX:F3} seatY={_seatTopWorldY:F3} hipsY={_roomSeat.LastHipsWorld.y:F3}");
        }
        return true;
    }
}
#endif
