#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    private M17Backend _m17;
    private M21Garment _m21Fit;
    private M14Initiative _m17Drive;
    private M15DesktopSense _m17Sense;
    private ChatManager _dailyChat;
    private bool _dailyUserBusy;
    private ChatBubble _dailyBubble;
    private bool DailyUserActive => DialogueOwnsAttention || ToolConfirmManager.HasPending ||
        (_dailyChat != null && _dailyChat.IsWaiting) ||
        (_dailyBubble != null && _dailyBubble.IsShowingHighPriority) ||
        (_expressionController?.IsSpeaking ?? false);
    private bool _m17DirectorIdle, _m17Presented, _m17Call;
    private double _m17NextSense;
    private float _m17Facing;
    private bool M17Active => _m17!=null && _brain?.Source==_m17;
    private bool M17Walking => M17Active && (_m17.Operation=="walk" || _m17.Feedback.Speed>.16f);

    // The existing M4 provider continues to own the stage during worker warm-up.
    private void InitializeM17()
    {
        if (Application.isEditor || Application.isBatchMode || !DailyMotion.Enabled) return;
        try
        {
            string root = Path.Combine(DailyMotion.Root, "sample");
            if (_brain==null || _brain.Source!=_matchingSource || _watchMotionModel ||
                _l2Realtime!=null || _pet==null || !File.Exists(Path.Combine(root,"stance.json")))
                throw new InvalidOperationException("Missing M4 fallback, conflicting controller or missing stance data");
            int seed = LifeReview.Seed(new System.Random().Next(1, int.MaxValue));
            _m17Drive = new M14Initiative(seed, BuildRtosDriveBias());
            InitializeM18(root, seed);
            AttachReadingStage();
            AttachStarArrayStage();
            InitRoomSeat();
            _m17Sense = new M15DesktopSense { ActivityOutsideStage = true };
            _m17DirectorIdle = _motionDirector.enableAutonomousIdle;
            _m17 = new M17Backend(_bodyPoseCommit, _frontFacingYaw, _brain.Source.Current.Bones, root)
                { ExtendedHold = true, MeasureChanges = true, ReserveResponse = true };
            _m21Fit = M21Garment.Fit(_bodyPoseCommit.Rig);
            if (_m21Fit == null) throw new InvalidDataException("Missing garment binding");
            _m21Fit.IsActive = () => M17Active;
            _bodyPoseCommit.RegisterLayer(_m21Fit);
            _motionDirector.enableAutonomousIdle=false;
            _bodyPoseCommit.PoseCommitted+=ObserveM17;
            Debug.Log("[DailyMotion] MotionBricks loading, M4 ready");
        }
        catch (Exception error) { EndM17(error); }
    }

    private M14Sense NextM17Observation()
    {
        bool shown = !LifeReview.Threshold;
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (LifeReview.Threshold) shown = LifeReview.Geometry && !_courtFailed && _court?.Study==true &&
            !_pet.isDragging && !_motion.HasPhysicalControl && !DialogueActive && !_screenAttention.Busy;
#endif
        _m17Sense.ObserveWindows = shown && _lifeEnabled && _observer == null &&
            LifeReminder.CanObserveWindows && !_lifeQuiet && !DailyUserActive;
        return _m17Sense.Read();
    }

    private bool M17Eligible()
    {
        var gate=new BodyDriveGate {
            OverlayActive=_overlayOwnerActive, HasPet=_pet!=null,
            OnGround=_pet!=null && _pet.onGround, Paused=_pet!=null && _pet.isPaused,
            Dragging=_pet!=null && _pet.isDragging, RuleTravel=RuleTravel,
            // This adapter becomes the locomotion owner. Its own motion must
            // not trip the guard that excludes another provider's footsteps.
            BrainMoving=!M17Active && _brainActive && !_brain.Source.Settled,
            PlayingAction=_motionDirector.IsPlayingAction, ImportedMovementLock=_ownsImportedMovementLock,
            DesktopGrab=_desktopGrab, GrabProbe=_m0GrabProbe!=null, LandingDemo=_m1LandingDemo!=null,
            LocomotionDemo=_m12Locomotion!=null, MicroLifeInspection=_microLifeInspection,
            StageReview=_stageReview, MaintainingPosture=_motion.MaintainsPosture
        };
        return gate.AllowsDrive(out _) && !_pet.IsActionMovementLocked && _screenAttention!=null &&
            !_debugYawOffsetDeg.HasValue && _m0AttentionProbe==null && BoundaryProfile!=null &&
            !StageReturnInProgress && !_stageGoalX.HasValue;
    }

    // A temporary loss of authority retires a prediction generation, not the
    // calibrated model. The normal desktop path owns the entire grab and landing.
    private bool M22CanRetainTravel() =>
        _pet != null && _pet.onGround && !_pet.isDragging && !_desktopGrab && _overlayOwnerActive &&
        !_m17Call && !DailyUserActive && !ScreenOwnsPose && !(_m17Sense?.IsSuppressed ?? false) &&
        _screenAttention?.CurrentControl.Authority == ControlAuthority.Autonomous;

    private void SuspendM17()
    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        _court?.Mind?.Clear();
#endif
        CancelM18();
        ReleaseM18Face();
        _m17Drive.SuspendTravel(_pet != null && _pet.isPaused && M22CanRetainTravel());
        _m17Call = false;
        _m17.Suspend();
        _m21Fit?.ResetContact();
        _m22Pinned = _m18Visible && _m18Star != null;
        if (_m22Pinned) _m22PinnedPixel = M0AnchorScreenPoint(_m18StarWorld);
        _m18Visible = _m18HaveRelative = false;
        _m18Item = default;
        _m18Left = _m18Right = -1;
        _m18ResetSweep = true;
        float facing = Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw);
        _brain.SwitchTo(_matchingSource, facing);
        if (!_desktopGrab) _motion.SeedLocomotion(facing);
        _brainDirection = 0;
        _brainPixelRemainder = 0;
    }

    private bool StepM17()
    {
        try
        {
            bool resuming = _m17.Suspended;
            if (resuming && _m17Drive.HasSuspendedTravel && !M22CanRetainTravel())
                _m17Drive.SuspendTravel();
            bool ready = !resuming && _m17.Warmup();
            if (!M17Eligible())
            {
                if (M17Active) SuspendM17();
                return false;
            }
            // M4 can otherwise start a long autonomous walk during calibration.
            // Never stop a user gesture or landing to shorten this wait.
            if (_pet.petVx!=0) _pet.StartGroundTask(DesktopPet.GroundTask.StopTime);
            if (!ready && !resuming) return false;
            if (!M17Active)
            {
                if (_brain.Source!=_matchingSource || _bodyPoseCommit.PresentingSeed) return false;
                // The spring layer binds on its first LateUpdate, after the
                // renderer has already started the worker.
                if (_springBone == null || !_springBone.HasLifeSleeves)
                    throw new InvalidOperationException("Missing layered sleeve binding");
                float facing=Mathf.DeltaAngle(_frontFacingYaw,_smoothYaw);
                if (resuming)
                {
                    _m17.ObserveControl(_screenAttention.CurrentControl);
                    if (!_m17.TryResume(facing)) return false;
                    _m17Facing = -facing;
                    _m17Drive.RebaseFacing(_m17Facing);
                    _m17NextSense = 0;
                }
                _brain.SwitchTo(_m17,facing);
                if (_m18!=null && !resuming) ApplyM18Scale();
                _motion.SeedLocomotion(facing);
                _brainDirection=0;
                _brainPixelRemainder=0;
                return true;
            }
            if (SoulBridgeEnabled) SoulFastPreemptCheck();
            var token=_screenAttention.CurrentControl;
            if (!_motion.BeginLocomotionStep(token,Mathf.DeltaAngle(_frontFacingYaw,_smoothYaw))) return true;
            // The chat service is attached after the renderer is created. Let it
            // preempt a pending reach immediately, even between perception samples.
            if (_dailyChat == null) _dailyChat = GetComponent<ChatManager>();
            if (_dailyBubble == null) _dailyBubble = GetComponent<ChatBubble>();
            bool called = DailyUserActive || token.Authority == ControlAuthority.UserDirectCall;
            bool soulSoft = called && SoulAllowsBodyDuringSoftSpeech();
            bool hardCall = called && !soulSoft;
            if (called && !_dailyUserBusy && !soulSoft)
            {
                CancelM18();
                ReleaseM18Face();
            }
            _dailyUserBusy = called;
            if (hardCall) _m17.SetGoal(default);
            _m17Call |= hardCall;
            float ppm=FuXuan3DDefaults.BasePixelHeight*modelScale/_modelHeightMeters;
            double now=Time.realtimeSinceStartupAsDouble;
            if (_reader != null)
            {
                // Keep the same observation cadence as M18 and cancel immediately.
                if (called || !_reader.Engaged) _m17.SetGoal(default);
                else if (now >= _m17NextSense)
                {
                    _m17.SetGoal(_reader.Goal());
                    _m17NextSense = now + .25;
                }
                _m17Facing = -_reader.Facing;
            }
            else if (now >= _m17NextSense)
            {
                _m17NextSense = now + .25;
                ThinkM18(now, ppm);
                _m17Call=false;
            }
            float yaw=hardCall ? 0 : -_m17Facing;
            if ((!hardCall || (AutonomousSeat && _roomSeat.Active)) && StepRoomSeat(Time.fixedDeltaTime, ppm, token)) return true;
            Vector3 velocity=_m17Drive.Walking && !hardCall
                ? Quaternion.Euler(0,yaw,0)*Vector3.forward*.36f : Vector3.zero;
            var frame=_motion.AdvanceLocomotion(new LocomotionIntent(velocity,yaw,token.Epoch),Time.fixedDeltaTime);
            if (frame==null) return true;
            _smoothYaw=Mathf.DeltaAngle(0,_smoothYaw+frame.YawDelta);
            _brainPixelRemainder-=frame.Translation.x*ppm;
            int delta=Mathf.RoundToInt(_brainPixelRemainder);
            _brainPixelRemainder-=delta;
            int center=StageCenter;
            var stage=StageSpace;
            int x=stage.LimitWalk(center,center+delta,null,out _,false,M19Clearance);
            _pet.petX=x-_pet.petWidth/2;
            _clothStageMotion=new ClothStageMotion(stage,x,false,M19Clearance,
                _m17.BodyState.LinearVelocity.Value,_brainProfile.settledSpeed);
            return true;
        }
        catch (Exception error)
        {
            EndM17(error);
            return false;
        }
    }

    private void ObserveM17(IPoseSource source)
    {
        if (SystemTrayManager.LifeHidden) return;
        if (_m22Pinned) PresentSuspendedItem();
        if (!M17Active || source!=_motion || !_m17.BodyState.IsValid ||
            _motion.ActivePoseSourceId!=PoseSourceId.Locomotion) return;
        var p=_animator.GetBoneTransform(HumanBodyBones.Hips).position;
        var position=_m17.Position;
        float dt=Mathf.Clamp(Time.deltaTime,.001f,.1f);
        _m17.Feedback.Observe(new Vector2(p.x-position.x,p.z-position.z),dt);
        _m17.Balance.Observe(p,_animator.GetBoneTransform(HumanBodyBones.LeftFoot).position,
            _animator.GetBoneTransform(HumanBodyBones.RightFoot).position,dt);
        _m22Pinned = false;
        if (_m18!=null) ObserveM18();
        if (!_m17Presented)
        {
            _m17Presented=true;
            if (_lifeEnabled) _lifeArrival = Time.realtimeSinceStartup;
            LifeReminder.BodyShown();
            Debug.Log("[DailyMotion] MotionBricks pose committed, hands and layered sleeves ready");
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            StartLifeCapture();
#endif
        }
    }

    private void EndM17(Exception error, bool quitting=false)
    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        StopLifeCapture();
#endif
        if (_m21Fit!=null && _bodyPoseCommit!=null) _bodyPoseCommit.UnregisterLayer(_m21Fit);
        _m21Fit=null;
        DisposeRoomSeat();
        DisposeM18();
        if (error != null)
            Debug.LogWarning("[DailyMotion] M4 fallback (" + error.GetType().Name + ": " + error.Message + ")");
        if (_m17!=null)
        {
            if (!quitting && M17Active)
            {
                float facing=Mathf.DeltaAngle(_frontFacingYaw,_smoothYaw);
                _brain.SwitchTo(_matchingSource,facing);
                _motion.SeedLocomotion(facing);
                _brainPixelRemainder=0;
                _brainDirection=0;
            }
            if (_bodyPoseCommit!=null) _bodyPoseCommit.PoseCommitted-=ObserveM17;
            if (_motionDirector!=null) _motionDirector.enableAutonomousIdle=_m17DirectorIdle;
            var retiring=_m17;
            _m17=null;
            // Closing a stalled worker must not hold the desktop frame.
            if (quitting) retiring.Dispose();
            else System.Threading.Tasks.Task.Run(retiring.Dispose);
        }
        _m17Sense?.Dispose();
        _m17Sense=null;
        _dailyChat = null;
        _dailyBubble = null;
        _dailyUserBusy = false;
        _m17Drive = null;
        _m17Presented = _m17Call = false;
    }
}
#endif
