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
    private IResidentMotor _m17;
    private R32Stance _r32Stance;
    private bool MayKeepR32Landing() =>
        M17Active && !M17Degraded && !_m17.SuppressFootLock && !_seatModeActive &&
        !SystemTrayManager.LifeHidden && _pet != null && _pet.onGround && !_pet.isPaused &&
        !_pet.isDragging && !_desktopGrab && _motion.ActivePoseSourceId == PoseSourceId.Locomotion &&
        _screenAttention != null && _screenAttention.CurrentControl.Authority == ControlAuthority.Autonomous &&
        _screenAttention.CurrentControl.Epoch == _m17.Current.ControlEpoch;
    private M17Recovery _m17Recovery;
    private int _m17ReportedLate;
    internal int M17LateCount => _m17Recovery?.Late ?? 0;
    internal int M17RecoveredCount => _m17Recovery?.Recovered ?? 0;
    internal bool M17Unavailable { get; private set; }
    internal bool M17Degraded => M17Unavailable || _m17Recovery?.Degraded == true;
    private FirstStarBody _bodyReview;
    private M21Garment _m21Fit;
    private M14Initiative _m17Drive;
    private IDesktopSense _m17Sense;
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

    private string _motorState, _motorOwner, _motorReason;
    private int _motorAttempts;
    private Startup50 _startup50;
    private string _startupPhase, _startupBlock;

    private void ReportStartup50()
    {
        var startup = _startup50;
        if (startup == null || (_startupPhase == startup.Phase && _startupBlock == startup.Block)) return;
        _startupPhase = startup.Phase;
        _startupBlock = startup.Block;
        FxRuntime.Report("motor-startup", startup.Phase);
        FxRuntime.Report("motor-startup-block", startup.Block);
        FxRuntime.Report("motor-startup-last", startup.LastBlock);
        FxRuntime.Report("motor-startup-failure", startup.Failure);
        FxRuntime.Report("motor-startup-retries", startup.Retries.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!startup.Acquired && startup.Phase != "failed")
            ReportMotorState(startup.Block != "none" ? "waiting-control" :
                startup.Phase == "retry-wait" ? "retry-wait" : "loading");
    }

    private void ReportHiddenStartup50()
    {
        if (_startup50 == null || _startup50.Acquired) return;
        _startup50.ObserveBlock("hidden", MotionBodyState.Now);
        ReportStartup50();
    }

    // The configured backend, current locomotion source and most recent
    // presented pose have different lifetimes. Publish transitions only.
    private void ReportMotorState(string state, Exception failure = null)
    {
        string owner = M17Active ? (_m17 is M17Backend ? "m17" : "provider") :
            _matchingSource != null && _brain?.Source == _matchingSource ? "m4" : "none";
        int attempts = _m17Recovery?.Attempts ?? 0;
        string cause = ResidentRecovery.Reason(_m17Recovery, failure);
        if (state == _motorState && owner == _motorOwner &&
            attempts == _motorAttempts && cause == _motorReason) return;
        _motorState = state;
        _motorOwner = owner;
        _motorAttempts = attempts;
        _motorReason = cause;
        FxRuntime.Report("motor-owner", owner);
        FxRuntime.Report("motor-state", state);
        FxRuntime.Report("motor-reason", cause);
        FxRuntime.Report("motor-attempts", attempts.ToString(System.Globalization.CultureInfo.InvariantCulture));
        FxRuntime.Report("motor-capability", M17Active && state == "presented" ? "execute" :
            owner == "m4" && _m17 == null && _m17Sense != null && _companionRuntime != null ?
                "observe-only" : "suspended");
    }

    // The existing M4 provider continues to own the stage during worker warm-up.
    // The renderer owns one resident across motor failures. No backend owns
    // the sensor, the policy, the attention history or the control epoch.
    private void InitializeResidentRuntime()
    {
        if (Application.isEditor || Application.isBatchMode || !DailyMotion.Enabled) return;
        _motorState = null;
        _m17Recovery = null;
        _startup50 = null;
        _startupPhase = _startupBlock = null;
        M17Unavailable = false;
        string root = Path.Combine(DailyMotion.Root, "sample");
        try
        {
            int seed = LifeReview.Seed(new System.Random().Next(1, int.MaxValue));
            _m17Drive = new M14Initiative(seed, BuildRtosDriveBias());
            _m17Sense = FxRuntime.CreateSensor();
            _workspace = FxRuntime.CreateWorkspace();
            _handGuidance = FxRuntime.SelectHands();
            if (_desktopObservationRevoked) _m17Sense.RevokeObservation();
            InitializeM18(root, seed);
            AttachReadingStage();
            AttachStarArrayStage();
            InitRoomSeat();
        }
        catch (Exception failure)
        {
            DisposeResidentRuntime();
            FxRuntime.Report("resident","unavailable");
            ReportMotorState("resident-unavailable",failure);
            Debug.LogWarning("[Fx] resident unavailable: " + failure.GetType().Name);
            return;
        }
        if (FxRuntime.UseWorker) InitializeM17(root);
        else
        {
            FxRuntime.Report("motor","m4-selected");
            ReportMotorState("matching");
        }
    }

    private void DisposeResidentRuntime()
    {
        DisposeRoomSeat();
        DisposeM18();
        _m17Sense?.Dispose();
        _m17Sense = null;
        _workspace = null;
        _handGuidance = null;
        _m17Drive = null;
        _dailyChat = null;
        _dailyBubble = null;
        _dailyUserBusy = false;
    }

    private bool SubmitBodyGoal(M18Goal goal) => FxRuntime.Submit(goal,_m17);

    private void InitializeM17(string root)
    {
        _m17ReportedLate = 0;
        try
        {
            if (_brain==null || _brain.Source!=_matchingSource || _watchMotionModel ||
                _l2Realtime!=null || _pet==null)
                throw new InvalidOperationException("Unavailable or incompatible worker");
            if (R32DailyActive && FxRuntime.Current?.HasPort(Startup50.Factory) == true)
                _startup50 = FxRuntime.Current.Read(Startup50.Factory)();
            _m17DirectorIdle = _motionDirector.enableAutonomousIdle;
            _bodyReview = FirstStarBody.Open(_bodyPoseCommit, _frontFacingYaw, _brain.Source.Current.Bones);
            _m17 = FxRuntime.CreateMotor(_bodyPoseCommit, _frontFacingYaw, _brain.Source.Current.Bones, root, _bodyReview);
            _glance = GlanceReview.Open(this);
            _replyLook = ReplyLook.Open(this);
            if (_m17 is IResidentMotorSetup setup)
            {
                setup.ExtendedHold = setup.MeasureChanges = setup.ReserveResponse = true;
                if (R32DailyActive && _bodyReview == null && _glance == null && _replyLook == null)
                    setup.Recovery = _m17Recovery =
                        new M17Recovery(() => MotionBodyState.Now, FxRuntime.RecoveryPolicy());
                setup.DirectFacingGate = _m17Recovery != null &&
                    Array.IndexOf(Environment.GetCommandLineArgs(),"-r32facing") >= 0;
                if (EnhancedReview) setup.EaseFirstArms = true;
            }
            if (_m17Recovery != null && _m17 is M17Backend backend) backend.Startup = _startup50;
            else _startup50 = null;
            if (_bodyReview != null) _bodyPoseCommit.PoseCommitted += RecordBodyReview;
            _m21Fit = _avatar47Slots == null ? M21Garment.Fit(_bodyPoseCommit.Rig) : M21Garment.Fit(_bodyPoseCommit.Rig, _avatar47Slots);
            if (_m21Fit == null) throw new InvalidDataException("Missing garment binding");
            if (_avatar47Slots != null) _springBone.BindTrialSleeves(_bodyPoseCommit, _meshRenderer);
            _m21Fit.IsActive = () => M17Active;
            ConfigureR32Stride();
            _bodyPoseCommit.RegisterLayer(_m21Fit, FxPose.Role.Garment);
            if (_m17Recovery != null && _meshRenderer &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"-r32stance") >= 0)
            {
                try
                {
                    _r32Stance = new R32Stance(_bodyPoseCommit,_meshRenderer,_m17,
                        _proceduralMotion.LocalCharacterForward,isolatedWorldOrigin.y,MayKeepR32Landing);
                    _bodyPoseCommit.RegisterLayer(_r32Stance, FxPose.Role.Stance);
                }
                catch (Exception error) { Debug.LogWarning("[R32Stance] unavailable " + error.GetType().Name); }
            }
            _motionDirector.enableAutonomousIdle=false;
            _bodyPoseCommit.PoseCommitted+=ObserveM17;
            ReportMotorState("loading");
            if (SystemTrayManager.LifeHidden) ReportHiddenStartup50();
            else ReportStartup50();
            Debug.Log("[DailyMotion] MotionBricks loading, M4 ready");
            if (_m17Recovery != null) LogM17State("loading");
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
        return FxRuntime.Sample(_m17Sense);
    }

    private string M17Block(bool firstHandoff)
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
        bool clear = gate.AllowsDrive(out var blocks);
        if (!clear && !firstHandoff) return "body";
        if ((blocks & ~BodyDriveBlock.BrainMoving) != 0) return Startup50.BodyBlock(blocks);
        if (_pet.IsActionMovementLocked) return "movement-lock";
        if (_screenAttention == null) return "attention-missing";
        if (firstHandoff && _screenAttention.CurrentControl.Authority != ControlAuthority.Autonomous)
            return "user-control";
        if (_debugYawOffsetDeg.HasValue || _m0AttentionProbe != null) return "inspection";
        if (StageReturnInProgress || _stageGoalX.HasValue) return "stage-travel";
        if (BoundaryProfile == null) return "boundary-missing";
        if (firstHandoff && _brain.Source != _matchingSource) return "other-source";
        if (firstHandoff && _bodyPoseCommit.PresentingSeed) return "seed";
        return clear ? null : "m4-settling";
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
        _replyLook?.Revoke();
        _glance?.Look.Release();
        CancelM18();
        ReleaseM18Face();
        _m17Drive.SuspendTravel(_pet != null && _pet.isPaused && M22CanRetainTravel());
        _m17Call = false;
        _r32Stance?.Reset();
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
        ReportMotorState(M17Degraded ? "recovering" : "suspended");
        FxRuntime.Report("motor",M17Degraded ? "m4-temporary" : "m4-suspended");
        if (!_desktopGrab) _motion.SeedLocomotion(facing);
        _brainDirection = 0;
        _brainPixelRemainder = 0;
    }

    private void RecordBodyReview(IPoseSource source)
    {
        if (_m17Presented && source == _motion && _overlayCamera != null)
            _bodyReview.Record(_m17, M17Active, _motion.ActivePoseSourceId, _overlayCamera,
                _lookAtController, _springBone.LeftSleeveMotion);
    }

    private void LogM17State(string state)
    {
        Debug.Log($"[DailyMotion] M17 state={state} late={M17LateCount} recovered={M17RecoveredCount} " +
            $"attempts={_m17Recovery?.Attempts ?? 0} active={M17Active} m18={_m18 != null}");
    }

    private bool CheckM17Handoff()
    {
        if (_m17Recovery == null) return true;
        if (_m17Recovery.YieldToMatching)
        {
            // Keep the calibrated worker, attention and M18 alive. The usual
            // grab/pause path revokes travel, hand targets and this generation.
            SuspendM17();
            _m17ReportedLate = M17LateCount;
            LogM17State("m4-temporary");
            return false;
        }
        if (_m17ReportedLate != M17LateCount)
        {
            _m17ReportedLate = M17LateCount;
            if (!M17Degraded && (_m17ReportedLate <= 3 || _m17ReportedLate % 100 == 0)) LogM17State("late");
        }
        return true;
    }

    private bool StepM17()
    {
        try
        {
            if ((_bodyReview != null && _bodyReview.Interrupt(_m17.SourceSeconds)) ||
                _glance?.Interrupted == true)
            {
                if (M17Active) SuspendM17();
                return false; // M4 owns the interruption, including its visible pose.
            }
            if (_avatar47Slots != null) _springBone.SampleTrialSleeves(_meshRenderer, M17Active);
            bool resuming = _m17.Suspended;
            if (resuming && _m17Drive.HasSuspendedTravel && !M22CanRetainTravel())
                _m17Drive.SuspendTravel();
            bool ready = !resuming && _m17.Warmup();
            // The matching database stores the original rig's local rotations
            // and hip translation. Leave a different verified skeleton on its
            // own procedural rest pose until the measured worker can take it.
            bool trialWaiting = _avatar47Slots != null && !_m17Presented && !M17Active &&
                !_desktopGrab && !_motion.HasPhysicalControl && _pet && _pet.onGround && !_pet.isDragging;
            bool firstHandoff = _startup50 != null && !_startup50.Acquired;
            string block = M17Block(firstHandoff);
            if (firstHandoff)
            {
                _startup50.ObserveBlock(block, MotionBodyState.Now);
                ReportStartup50();
            }
            if (block != null)
            {
                if (M17Active) SuspendM17();
                return trialWaiting;
            }
            // M4 can otherwise start a long autonomous walk during calibration.
            // Never stop a user gesture or landing to shorten this wait.
            if (_pet.petVx!=0) _pet.StartGroundTask(DesktopPet.GroundTask.StopTime);
            if (!ready && !resuming) return trialWaiting;
            if (!M17Active)
            {
                if (_brain.Source!=_matchingSource || _bodyPoseCommit.PresentingSeed) return false;
                // The spring layer binds on its first LateUpdate, after the
                // renderer has already started the worker.
                if (_avatar47Slots != null)
                {
                    if (!_springBone || !_springBone.TrialSleevesReady(_bodyPoseCommit))
                        throw new InvalidOperationException("Missing trial spring sleeve binding");
                    FxRuntime.Report("sleeves47", "basic-springs");
                }
                else if (_springBone == null || !_springBone.HasLifeSleeves)
                    throw new InvalidOperationException("Missing layered sleeve binding");
                float facing=Mathf.DeltaAngle(_frontFacingYaw,_smoothYaw);
                if (resuming)
                {
                    _m17.ObserveControl(_screenAttention.CurrentControl);
                    int attempts = _m17Recovery?.Attempts ?? 0;
                    if (!_m17.TryResume(facing))
                    {
                        if (_m17Recovery != null && attempts != _m17Recovery.Attempts)
                        {
                            ReportMotorState("recovering");
                            LogM17State("m4-cooldown");
                        }
                        return false;
                    }
                    _m17Facing = -facing;
                    _m17Drive.RebaseFacing(_m17Facing);
                    _m17NextSense = 0;
                }
                _brain.SwitchTo(_m17,facing);
                if (firstHandoff)
                {
                    _startup50.Handoff();
                    ReportStartup50();
                }
                ReportMotorState("awaiting-pose");
                if (_m18!=null && !resuming) ApplyM18Scale();
                if (trialWaiting && !_motion.UsesLocomotion)
                    _motion.BeginLocomotionStep(_screenAttention.CurrentControl, facing);
                else _motion.SeedLocomotion(facing);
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
            if (hardCall) SubmitBodyGoal(default);
            _m17Call |= hardCall;
            float ppm=FuXuan3DDefaults.BasePixelHeight*modelScale/_modelHeightMeters;
            double now=Time.realtimeSinceStartupAsDouble;
            if (_reader != null)
            {
                // Keep the same observation cadence as M18 and cancel immediately.
                if (called || !_reader.Engaged) SubmitBodyGoal(default);
                else if (now >= _m17NextSense)
                {
                    SubmitBodyGoal(_reader.Goal());
                    _m17NextSense = now + .25;
                }
                _m17Facing = -_reader.Facing;
            }
            else if (now >= _m17NextSense)
            {
                _m17NextSense = now + .25;
                if (_bodyReview == null && _glance == null) ThinkM18(now, ppm);
                else
                {
                    // The controlled trial skips ThinkM18. Re-arm its free-hand
                    // layer only after an authorized reacquisition.
                    if ((EnhancedReview || _glance?.HasMarker == true) && !called && !ScreenOwnsPose &&
                        token.Authority == ControlAuthority.Autonomous) _m18Cancel = false;
                    _m17.Balance.Update(true, _m17.Feedback.Stable, .5f, .5f, false, 0);
                }
                _m17Call=false;
            }
            float yaw=hardCall ? 0 : -_m17Facing;
            if ((!hardCall || (AutonomousSeat && _roomSeat.Active)) && StepRoomSeat(Time.fixedDeltaTime, ppm, token))
                return CheckM17Handoff();
            Vector3 velocity=_m17Drive.Walking && !hardCall
                ? Quaternion.Euler(0,yaw,0)*Vector3.forward*.36f : Vector3.zero;
            var frame=_motion.AdvanceLocomotion(new LocomotionIntent(velocity,yaw,token.Epoch),Time.fixedDeltaTime);
            if (!CheckM17Handoff()) return false;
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
        if (_avatar47Slots != null) SampleTrialGaze47();
        FxRuntime.Report("motor",_m17 is M17Backend ? "m17-presented" : "provider-presented");
        bool restoring = M17Degraded;
        bool current = _screenAttention != null && _screenAttention.CurrentControl.Epoch == _m17.ControlEpoch;
        if (_m17 is M17Backend motor51)
            motor51.ObserveCommitted51(_bodyPoseCommit.Frame, current && !M17Degraded && !_seatModeActive);
        if (current && _m17Recovery?.Presented() == true && (restoring || M17RecoveredCount <= 3 || M17RecoveredCount % 100 == 0))
            LogM17State("recovered");
        ReportMotorState(current && !M17Degraded ? "presented" : "awaiting-pose");
        if (_startup50 != null && current && !M17Degraded)
        {
            _startup50.Presented();
            ReportStartup50();
            _startup50 = null;
        }
        ObserveActivity51(current);
#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
        TraceCommittedPose(current);
#endif
        _r32Stance?.Committed(Time.unscaledDeltaTime);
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
            if (_avatar47Slots != null) _springBone.TrialPresented();
            if (_lifeEnabled) _lifeArrival = Time.realtimeSinceStartup;
            LifeReminder.BodyShown();
            Debug.Log(_avatar47Slots == null
                ? "[DailyMotion] MotionBricks pose committed, hands and layered sleeves ready"
                : "[DailyMotion] MotionBricks pose committed, hands and basic spring sleeves (no layered solve)");
            if (_m17Recovery != null) LogM17State("ready");
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            StartLifeCapture();
#endif
        }
    }

    private void EndM17(Exception error, bool quitting=false)
    {
        if (error != null && !quitting && _startup50 != null)
        {
            _startup50.Failed(error);
            ReportStartup50();
        }
        _startup50 = null;
        if (error != null && R32DailyActive && !quitting)
        {
            M17Unavailable = true;
            if (error is TimeoutException) _m17Recovery?.Miss();
            if (_motionDirector != null) _motionDirector.enableAutonomousIdle = false;
        }
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        StopLifeCapture();
#endif
        _replyLook?.Dispose();
        _replyLook = null;
        _glance?.Dispose();
        _glance = null;
        if (_bodyReview != null)
        {
            if (_bodyPoseCommit != null) _bodyPoseCommit.PoseCommitted -= RecordBodyReview;
            _bodyReview.Dispose();
            _bodyReview = null;
        }
        if (_r32Stance != null && _bodyPoseCommit != null) _bodyPoseCommit.UnregisterLayer(_r32Stance);
        _r32Stance = null;
        if (_m21Fit!=null && _bodyPoseCommit!=null) _bodyPoseCommit.UnregisterLayer(_m21Fit);
        _m21Fit=null;
        if (_avatar47Slots != null && _springBone) _springBone.EndTrialSleeves();
        if (error != null)
        {
            FxRuntime.Report("motor","m4-fallback");
            _workspace?.Reset();
            ClearDesktopLook();
            _m17NextSense = Time.realtimeSinceStartupAsDouble + .25;
        }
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
            if (_motionDirector!=null && !M17Unavailable) _motionDirector.enableAutonomousIdle=_m17DirectorIdle;
            var retiring=_m17;
            _m17=null;
            // Closing a stalled worker must not hold the desktop frame.
            if (quitting) retiring.Dispose();
            else System.Threading.Tasks.Task.Run(retiring.Dispose);
        }
        _m17Presented = _m17Call = false;
        if (error != null && !quitting)
            ReportMotorState(_m17Recovery?.Stopped == true ? "recovery-stopped" : "unavailable", error);
        if (M17Unavailable && !quitting) LogM17State("m4-unavailable");
    }
}
#endif
