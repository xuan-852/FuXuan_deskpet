using FuXuanPet.Core.M0;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    private DesktopActionChunks _desktopActions;
    private bool _desktopGrab;
    private bool _desktopGrabFinished;
    private bool _desktopTravelWriterWasEnabled;
    private int _desktopTravelStartX, _desktopTravelGoalX, _desktopTravelSign;
    private float _desktopTravelStartWorldX, _desktopTravelPixelsPerMeter;
    private bool _v1ReviewHold;
    private ActionChunkBridge _brain;
    private MotionBrainProfile _brainProfile;
    private bool _brainActive, _brainWriterEnabled;
    private float _brainPixelRemainder, _brainObservationYaw;
    private int _brainDirection, _brainGoal;
    private bool RuleTravel => _desktopActions?.Travel != null;
    internal bool OwnsDesktopTravel => RuleTravel || _brainActive;
    internal bool HoldsDesktopGroundIntent => RuleTravel || _brainDirection != 0 || _v1ReviewHold;
    private static bool LegacyMouseProbe => ChatManager.IsTestMode &&
        System.Environment.GetEnvironmentVariable("FU_XUAN_M0_MOUSE") == "1";

    private void InitializeDesktopActions()
    {
        if (!M0GrabProbe.CanBind(_animator)) return;
        if (landingProfile == null) landingProfile = Resources.Load<M1LandingProfile>("M1/LandingProfile");
        if (locomotionProfile == null) locomotionProfile = Resources.Load<LocomotionProfile>("M1/LocomotionProfile");
        if (landingProfile == null || landingProfile.landingCushionClip == null ||
            landingProfile.landingCushionClip.legacy || landingProfile.landingCushionClip.length <= 0f) return;
        _m12RestFeet = M1LocomotionDemo.CaptureRestFeet(_modelRoot.transform, _animator);
        _desktopActions = new DesktopActionChunks(_animator, landingProfile);
        _brainProfile = Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile");
        var rig = Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile");
        if (_brainProfile != null && rig != null)
        {
            var bridge = new ActionChunkBridge(_animator, rig, _brainProfile);
            if (bridge.TryEnableConfigured(0)) _brain = bridge;
            if (_brain != null) _springBone.TurnTuning = _brainProfile;
        }
        Debug.Log(_brain == null ? "[DesktopMotion] V1 rules" : "[DesktopMotion] MotionMatchingProvider");
        _desktopActions.Contact.OnLanded += impact =>
        {
            if (_v1ReviewHold)
                Debug.Log($"[V1] desktop touchdown speed={impact.ImpactSpeed:F2} weight={impact.ImpactIntensity:F2}");
        };
        Debug.Log("[V1] desktop actions ready");
    }

    private void StepDesktopActions()
    {
        if (!_overlayOwnerActive || _desktopActions == null) return;
        if (_desktopGrab)
        {
            if (!_desktopGrabFinished)
                _desktopGrabFinished = _m0GrabProbe.Step(Time.realtimeSinceStartupAsDouble, Time.fixedDeltaTime);
            return;
        }

        if (_stageReview || _m0GrabProbe != null || _m0AttentionProbe != null ||
            _m1LandingDemo != null || _m12Locomotion != null || _microLifeInspection || BoundaryProfile == null)
            return;

        bool canStep = _pet.onGround && !_pet.isDragging && !_ownsImportedMovementLock &&
            !_pet.IsActionMovementLocked && !_debugYawOffsetDeg.HasValue;
        if (!canStep)
        {
            EndDesktopTravel();
            return;
        }

        if (_brain != null && !_stageReview)
        {
            StepBrain();
            return;
        }

        var travel = _desktopActions.Travel;
        int direction = !_pet.isPaused && !ScreenOwnsPose && !DialogueOwnsAttention ?
            System.Math.Sign(_pet.petVx) : 0;
        if (travel == null)
        {
            if (direction == 0 || locomotionProfile == null) return;
            int center = StageCenter;
            var stage = StageSpace;
            int goal = _stageGoalX ?? ResolveDesktopTravelGoal(stage, center, direction);
            if (direction * (goal - center) <= 0)
            {
                _stageGoalX = null;
                _pet.StartGroundTask(DesktopPet.GroundTask.StopTime);
                return;
            }

            _desktopTravelGoalX = goal;
            _desktopTravelStartX = center;
            _desktopTravelSign = direction;
            _desktopTravelPixelsPerMeter = BASE_PIXEL_HEIGHT * Mathf.Max(.25f, modelScale) / _modelHeightMeters;
            _modelRoot.transform.SetPositionAndRotation(isolatedWorldOrigin, Quaternion.Euler(0f, _frontFacingYaw, 0f));
            _desktopTravelStartWorldX = _modelRoot.transform.position.x;
            _desktopTravelWriterWasEnabled = _proceduralMotion.enabled;
            _proceduralMotion.enabled = false;
            _desktopActions.BeginTravel(_modelRoot.transform, locomotionProfile, _proceduralMotion.LocalCharacterForward,
                _m12RestFeet, (goal - center) / _desktopTravelPixelsPerMeter, _v1ReviewHold);
            travel = _desktopActions.Travel;
        }
        else if (direction != _desktopTravelSign)
        {
            travel.StopDesktop();
        }

        travel.AdvanceFixed(Time.fixedDeltaTime);
        _pet.petX = Mathf.RoundToInt(DesktopTravelScreenX(travel.DesktopFixedX)) - _pet.petWidth / 2;
        if (!travel.Finished) return;

        EndDesktopTravel();
        if (_stageGoalX == _desktopTravelGoalX) _stageGoalX = null;
        if (direction == _desktopTravelSign)
            _pet.StartGroundTask(DesktopPet.GroundTask.StopTime);
    }

    private int ResolveDesktopTravelGoal(DesktopStageSpace stage, int center, int direction)
    {
        bool edgeTask = _pet.currentTask == DesktopPet.GroundTask.MoveLeftEdge ||
            _pet.currentTask == DesktopPet.GroundTask.MoveRightEdge;
        if (edgeTask)
        {
            StageSide side = direction < 0 ? StageSide.Left : StageSide.Right;
            return stage.CrossDepth == 0 ? stage.InsideGoal(side, 0) : stage.OutsideGoal(side, StageRestDepth);
        }

        int distance = _pet.RemainingTimedWalkPixels;
        float target = center + direction * distance;
        bool outside = stage.SideOf(center) != StageSide.Inside;
        return Mathf.Clamp(Mathf.RoundToInt(target),
            outside ? stage.Left - stage.CrossDepth : stage.Left,
            outside && stage.CrossDepth > 0 ? stage.Right + stage.CrossDepth : stage.Right - 1);
    }

    private float DesktopTravelScreenX(float worldX) =>
        Mathf.Clamp(_desktopTravelStartX + (worldX - _desktopTravelStartWorldX) * _desktopTravelPixelsPerMeter,
            Mathf.Min(_desktopTravelStartX, _desktopTravelGoalX), Mathf.Max(_desktopTravelStartX, _desktopTravelGoalX));

    private void EndDesktopTravel()
    {
        if (_brainActive)
        {
            _brainActive = false;
            _brainDirection = 0;
            _brainPixelRemainder = _brainObservationYaw = 0;
            if (_proceduralMotion != null) _proceduralMotion.enabled = _brainWriterEnabled;
        }
        if (!RuleTravel) return;
        _desktopActions.EndTravel();
        _lastWalkFacingSign = 0f;
        _proceduralMotion.enabled = _desktopTravelWriterWasEnabled;
    }

    private void PresentDesktopActions()
    {
        if (!_overlayOwnerActive || _desktopActions == null) return;
        _desktopActions.UpdatePose(Time.deltaTime, FixedFrameRemainder(), Time.realtimeSinceStartupAsDouble);
        if (_brainActive && !_desktopGrab && !_pet.isDragging && _pet.onGround)
        {
            _smoothYaw = _frontFacingYaw + _brain.Source.Current.Yaw;
            _modelRoot.transform.SetPositionAndRotation(isolatedWorldOrigin, Quaternion.Euler(0, _smoothYaw, 0));
            _brain.Present(_modelRoot.transform.TransformDirection(_proceduralMotion.LocalCharacterForward), Time.deltaTime);
        }
    }

    private void StepBrain()
    {
        var source = _brain.Source;
        if (!_brainActive)
        {
            _brain.ResumeVisiblePose(Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw));
            _brainActive = true;
            _brainWriterEnabled = _proceduralMotion.enabled;
            _proceduralMotion.enabled = false;
        }
        var token = _screenAttention?.CurrentControl ?? default;
        source.ObserveControl(token);
        int sign = _pet.isPaused || ScreenOwnsPose || DialogueOwnsAttention ? 0 : System.Math.Sign(_pet.petVx);
        if (sign != 0 && (sign != _brainDirection || _stageGoalX.HasValue))
            _brainGoal = _stageGoalX ?? ResolveDesktopTravelGoal(StageSpace, StageCenter, sign);
        bool edgeAdjustment = sign == 0 && _stageSide != StageSide.Inside && !_stageGoalX.HasValue &&
            _stageReturnSide == StageSide.Inside && !DialogueActive;
        if (edgeAdjustment)
        {
            bool peek = (_screenAttention?.Observing ?? false) && StageSpace.ContainsX(_stageObservationX);
            _brainGoal = StageSpace.OutsideGoal(_stageSide, peek ? Mathf.RoundToInt(StageRestDepth * _brainProfile.peekDepthRatio) : StageRestDepth);
            sign = System.Math.Sign(_brainGoal - StageCenter);
        }
        _brainDirection = sign;
        float yaw = ScreenOwnsPose ? _brainObservationYaw : -sign * locomotionProfile.travelFacing;
        Vector3 velocity = sign == 0 ? Vector3.zero : Quaternion.Euler(0, yaw, 0) * Vector3.forward * locomotionProfile.walkSpeed;
        if (edgeAdjustment) velocity = Vector3.left * sign * locomotionProfile.walkSpeed;
        source.Submit(new LocomotionIntent(velocity, yaw, token.Epoch));
        source.Advance(Time.fixedDeltaTime);
        var chunk = source.Current;
        float ppm = BASE_PIXEL_HEIGHT * modelScale / _modelHeightMeters;
        _brainPixelRemainder -= chunk.Translation.x * ppm;
        int delta = Mathf.RoundToInt(_brainPixelRemainder);
        _brainPixelRemainder -= delta;
        int x = StageCenter + delta;
        bool arrived = sign != 0 && sign * (x - _brainGoal) >= 0;
        x = Mathf.Clamp(arrived ? _brainGoal : x, StageSpace.Left - StageSpace.CrossDepth,
            StageSpace.CrossDepth == 0 ? StageSpace.Right - 1 : StageSpace.Right + StageSpace.CrossDepth);
        _brain.RebaseSupports(Vector3.left * ((x - StageCenter) / ppm));
        _pet.petX = x - _pet.petWidth / 2;
        if (arrived && !edgeAdjustment)
        {
            _stageGoalX = null;
            _brainDirection = 0;
            _pet.StartGroundTask(DesktopPet.GroundTask.StopTime);
        }
    }

    private static float FixedFrameRemainder() =>
        Mathf.Clamp((float)(Time.timeAsDouble - Time.fixedTimeAsDouble), 0f, Time.fixedDeltaTime);

    private void EndDesktopGrab()
    {
        if (!_desktopGrab) return;
        _desktopActions.EndGrab();
        _desktopGrab = _desktopGrabFinished = false;
        if (_v1ReviewHold) Debug.Log("[V1] desktop grab recovered");
    }

    internal bool PositionV1Review()
    {
        if (!ChatManager.IsTestMode || _desktopActions == null || !_pet.onGround || _pet.isDragging)
            return false;
        EndDesktopTravel();
        _v1ReviewHold = true;
        _stageEvent = null;
        _pet.petX = Mathf.RoundToInt(Screen.width * .18f) - _pet.petWidth / 2;
        _pet.Resume();
        _pet.petVx = 0;
        StopAction(immediate: true);
        if (_motionDirector != null) _motionDirector.enableAutonomousIdle = false;
        _screenTracePath = System.IO.Path.Combine(DataPathConfig.DataRoot, "v1-main-integration.jsonl");
        return true;
    }

    internal bool TryGetV1LiftReview(out Vector2 start, out Vector2 end)
    {
        if (!TryGetM0MouseReplay(false, out start, out end) || !_v1ReviewHold) return false;
        float pixelsPerMeter = BASE_PIXEL_HEIGHT * modelScale / _modelHeightMeters;
        end.y = start.y - pixelsPerMeter * landingProfile.maxMouseLift * .82f;
        return true;
    }

    internal bool WalkV1ReviewEdge(bool right)
    {
        if (!ChatManager.IsTestMode || !_v1ReviewHold || !_pet.onGround || _pet.isDragging) return false;
        _pet.StartGroundTask(right ? DesktopPet.GroundTask.MoveRightEdge : DesktopPet.GroundTask.MoveLeftEdge);
        return true;
    }
}
