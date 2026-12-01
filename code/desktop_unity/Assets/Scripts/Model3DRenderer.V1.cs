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
    private bool _desktopGrabPresentedFinalFrame;
    private bool _desktopGrabPoseReturned;
    private bool _desktopTravelWriterWasEnabled;
    private int _desktopTravelStartX, _desktopTravelGoalX, _desktopTravelSign;
    private float _desktopTravelStartWorldX, _desktopTravelPixelsPerMeter;
    private bool _v1ReviewHold;
    private ActionChunkBridge _brain;
    private DesktopGrabLandingPoseSource _desktopGrabLandingPoseSource;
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
        _desktopGrabLandingPoseSource = new DesktopGrabLandingPoseSource(this);
        _brainProfile = Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile");
        var rig = Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile");
        if (_brainProfile != null && rig != null)
        {
            var bridge = new ActionChunkBridge(_animator, rig, _brainProfile);
            if (bridge.TryEnableConfigured(0))
            {
                _brain = bridge;
                if (_bodyPoseCommit != null)
                {
                    bridge.BindFrame(_bodyPoseCommit.Frame);
                    _bodyPoseCommit.Source = bridge;
                }
            }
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
            if (!_desktopGrabPresentedFinalFrame)
            {
                if (!_desktopGrabFinished)
                    _desktopGrabFinished = _m0GrabProbe.Step(Time.realtimeSinceStartupAsDouble, Time.fixedDeltaTime);
                return;
            }
            FinishPresentedGrab(FuXuan3DDefaults.BasePixelHeight * Mathf.Max(.25f, modelScale) /
                Mathf.Max(.5f, _modelHeightMeters));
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
        int direction = !_pet.isPaused && (StageReturnInProgress || (!ScreenOwnsPose && !DialogueOwnsAttention))
            ? System.Math.Sign(_pet.petVx) : 0;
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
            _desktopTravelPixelsPerMeter = FuXuan3DDefaults.BasePixelHeight * Mathf.Max(.25f, modelScale) / _modelHeightMeters;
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
        if (!_desktopGrab || !_desktopActions.Contact.Landed || _desktopActions.LandingOwnsPose) return;

        if (!_desktopGrabPoseReturned)
        {
            _brain?.ResumeVisiblePose(Mathf.DeltaAngle(_frontFacingYaw, _modelRoot.transform.eulerAngles.y));
            _desktopGrabPoseReturned = true;
            if (_v1ReviewHold) Debug.Log("[V1] landing pose returned");
            return;
        }
        _brain?.Source.Advance(Time.deltaTime);
    }

    private void UpdateBodyPoseSource()
    {
        if (_bodyPoseCommit == null) return;

        IPoseSource source = _proceduralMotion;
        if (_desktopGrab && _m0GrabProbe != null)
            source = _desktopActions.LandingOwnsPose || _desktopGrabPoseReturned
                ? _desktopGrabLandingPoseSource : _m0GrabProbe;
        else if (_m0GrabProbe != null)
            source = _m0GrabProbe;
        else if (_m1LandingDemo != null && _m1LandingBridge != null)
            source = _m1LandingBridge;
        else if (_m12Locomotion != null)
            source = _m12Locomotion;
        else if (_desktopActions != null && _desktopActions.HasPose)
            source = _desktopActions;
        else if (_brainActive && _brain != null)
            source = _brain;

        _bodyPoseCommit.Source = source;
    }

    private sealed class DesktopGrabLandingPoseSource : IPoseSource
    {
        private readonly Model3DRenderer _owner;

        public DesktopGrabLandingPoseSource(Model3DRenderer owner) => _owner = owner;

        public void WritePose(PoseFrame frame)
        {
            _owner._m0GrabProbe?.WriteRootPose(frame);
            if (_owner._desktopActions.LandingOwnsPose)
                _owner._desktopActions.WritePose(frame);
            else if (_owner._brain != null)
                _owner._brain.WritePose(frame);
            else
                _owner._proceduralMotion.WritePose(frame);
        }
    }

    private void StepBrain()
    {
        var source = _brain.Source;
        if (!_brainActive)
        {
            SeedBrainPresentation();
            _brainActive = true;
            _brainWriterEnabled = _proceduralMotion.enabled;
            _proceduralMotion.enabled = false;
        }
        var token = _screenAttention?.CurrentControl ?? default;
        source.ObserveControl(token);
        if (_bodyPoseCommit.PresentingSeed) return;
        bool returningToStage = StageReturnInProgress;
        int sign = !_pet.isPaused && (returningToStage || (!ScreenOwnsPose && !DialogueOwnsAttention))
            ? System.Math.Sign(_pet.petVx) : 0;
        if (sign != 0 && (sign != _brainDirection || _stageGoalX.HasValue))
            _brainGoal = _stageGoalX ?? ResolveDesktopTravelGoal(StageSpace, StageCenter, sign);
        bool edgeAdjustment = !returningToStage && sign == 0 && _stageSide != StageSide.Inside && !_stageGoalX.HasValue &&
            _stageReturnSide == StageSide.Inside && !DialogueActive;
        if (edgeAdjustment)
        {
            bool peek = (_screenAttention?.Observing ?? false) && StageSpace.ContainsX(_stageObservationX);
            _brainGoal = StageSpace.OutsideGoal(_stageSide, peek ?
                Mathf.RoundToInt(StageRestDepth * BoundaryProfile.peekDepthRatio) : StageRestDepth);
            sign = System.Math.Sign(_brainGoal - StageCenter);
        }
        _brainDirection = sign;
        float yaw = ScreenOwnsPose && !returningToStage ? _brainObservationYaw : -sign * locomotionProfile.travelFacing;
        Vector3 velocity = sign == 0 ? Vector3.zero : Quaternion.Euler(0, yaw, 0) * Vector3.forward * locomotionProfile.walkSpeed;
        if (edgeAdjustment) velocity = Vector3.left * sign * locomotionProfile.walkSpeed;
        source.Submit(new LocomotionIntent(velocity, yaw, token.Epoch, returningToStage));
        source.Advance(Time.fixedDeltaTime);
        ActionChunk motion = source.Current;
        float ppm = FuXuan3DDefaults.BasePixelHeight * modelScale / _modelHeightMeters;
        _brainPixelRemainder -= motion.Translation.x * ppm;
        _smoothYaw = Mathf.DeltaAngle(0f, _smoothYaw + motion.YawDelta);
        int delta = Mathf.RoundToInt(_brainPixelRemainder);
        _brainPixelRemainder -= delta;
        int x = StageCenter + delta;
        bool arrived = sign != 0 && sign * (x - _brainGoal) >= 0;
        x = Mathf.Clamp(arrived ? _brainGoal : x, StageSpace.Left - StageSpace.CrossDepth,
            StageSpace.CrossDepth == 0 ? StageSpace.Right - 1 : StageSpace.Right + StageSpace.CrossDepth);
        _brain.RebaseSupports(Vector3.left * ((x - StageCenter) / ppm));
        _pet.petX = x - _pet.petWidth / 2;
        _brain.AdvanceFootLocks(_bodyPoseCommit.Frame, new Pose(isolatedWorldOrigin,
            Quaternion.Euler(0f, _smoothYaw, 0f)), Time.fixedDeltaTime);
        if (arrived && !edgeAdjustment)
        {
            _stageGoalX = null;
            _brainDirection = 0;
            _pet.StartGroundTask(DesktopPet.GroundTask.StopTime);
        }
    }

    private void SeedBrainPresentation()
    {
        _brain.ResumeVisiblePose(Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw));
        _bodyPoseCommit.Source = _brain;
        _bodyPoseCommit.PresentingSeed = true;
    }

    private static float FixedFrameRemainder() =>
        Mathf.Clamp((float)(Time.timeAsDouble - Time.fixedTimeAsDouble), 0f, Time.fixedDeltaTime);

    private void EndDesktopGrab()
    {
        if (!_desktopGrab) return;
        _desktopActions.EndGrab();
        _desktopGrab = _desktopGrabFinished = _desktopGrabPresentedFinalFrame = _desktopGrabPoseReturned = false;
        _brainActive = false;
        _smoothYaw = _modelRoot != null ? _modelRoot.transform.eulerAngles.y : _smoothYaw;
        if (_v1ReviewHold) Debug.Log("[V1] desktop grab recovered");
    }

    private void FinishPresentedGrab(float pixelsPerMeter)
    {
        if (_m0GrabProbe.IsMouse)
        {
            float offset = (_m0GrabProbe.PresentedRootPose?.position.x ?? _modelRoot.transform.position.x) -
                isolatedWorldOrigin.x;
            _pet.petX += Mathf.RoundToInt(offset * pixelsPerMeter);
            _pet.isDragging = false;
        }
        _m0GrabProbe.Dispose();
        _m0GrabProbe = null;
        EndDesktopGrab();
    }

}
