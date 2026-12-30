#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
    // An isolated displacement probe may offer two ordinary walk goals.
    // The normal stability, occupancy, boundary and cancellation checks still own them.
    int _visitTravelStep;
    static readonly bool traceArrival = Environment.GetEnvironmentVariable("FX_H30_ARRIVAL_DIAG") == "1";

    void TraceArrival(double now, int sequence, string outcome)
    {
        if (!traceArrival || sequence > 2 || !DailyMotion.ArrivalReview || !LifeReview.Enabled ||
            !ChatManager.IsTestMode || Environment.GetEnvironmentVariable("FU_XUAN_NO_CLOUD") != "1") return;
        string gate = _m17Sense.Gate;
        Debug.Log(FormattableString.Invariant($"[H30Arrival] {now:F3} {sequence} {gate} {outcome}"));
    }

    int VisitTravelGoal(out string outcome)
    {
        outcome = "disabled";
        if (_visitTravelStep >= 2 || !DailyMotion.ArrivalReview || !ChatManager.IsTestMode ||
            _m17Sense.Status != "quiet" || Environment.GetEnvironmentVariable("FX_H29_TRAVEL_DESKTOP") == null ||
            Environment.GetEnvironmentVariable("FX_H29_TRAVEL") != "1" ||
            Environment.GetEnvironmentVariable("FU_XUAN_NO_CLOUD") != "1") return 0;
        var dir = new DirectoryInfo(DataPathConfig.DataRoot);
        if (dir.Name != "data" || dir.Parent?.Parent?.FullName != @"E:\FuXuanLab\scratch\20261228-H29-A" ||
            !dir.Parent.Name.StartsWith("host-h27-", StringComparison.Ordinal) ||
            !File.Exists(Path.Combine(dir.FullName, "h27-opt-in")) ||
            !File.Exists(Path.Combine(dir.FullName, "MANIFEST.json"))) return 0;
        try
        {
            var f = new FileInfo(Path.Combine(dir.FullName, "travel.request"));
            if (!f.Exists) { outcome = "missing"; return 0; }
            if (f.Length > 12 || (f.Attributes & FileAttributes.ReparsePoint) != 0)
            { outcome = "invalid"; return 0; }
            if ((DateTime.UtcNow - f.LastWriteTimeUtc).TotalSeconds > 4)
            { outcome = "expired"; return 0; }
            string command = File.ReadAllText(f.FullName).Trim();
            outcome = "other-request";
            if (_visitTravelStep == 0 && command == "1 right") return 1;
            if (_visitTravelStep == 1 && command == "2 left") return -1;
        }
        catch (IOException) { outcome = "unreadable"; }
        catch (UnauthorizedAccessException) { outcome = "unreadable"; }
        return 0;
    }
#endif
    private CompanionRuntime _companionRuntime;
    private bool _residentDaily;
    private M18Mind _m18;
    private bool _guideHands;
    HandPolicy _handGuidance;
    string _lastHandStatus;
    bool _personalTrip, _personalDrive;

    private void ClearHandGuide()
    {
        if (_guideHands) _motionSynergy?.GuideHands(false, default, default, false, 0);
    }
    private M19Affect _m19;
    private M19Attention _m19Attention;
    private M18Plan _m18Plan;
    private float _m18Left = -1, _m18Right = -1;
    private bool _m18Flow, _m18Cancel, _m18Gaze;
    private M22AttentionReceipt _m22Attention;
    private int _m22AimFrame = -1;
    private long _m22AimEpoch;
    private Vector2 _m22Aim;
    private M18Focus _m22Focus;
    private int _m19Clearance;
    private int M19Clearance => Mathf.Max(StageSafeClearance, _m19Clearance);

    private void InitializeM18(string root, int seed)
    {
        OpenM18Object();
        _m19 = new M19Affect();
        _m19Attention = new M19Attention();
        _residentDaily = CompanionBody.ResidentRequested || R32DailyActive || FxRuntime.Policy != ResidentPolicy.A;
        _companionRuntime = new CompanionRuntime(seed, FxRuntime.Strategy, -1, shadow: FxRuntime.Shadow,
            continuity: FxRuntime.CreateContinuity());
        _companionRuntime.EnterSpace(0);
        _m18 = _companionRuntime.Mind;
        _guideHands = true;
        OpenLife(seed);
        OpenField(root,seed);
        _m22Attention = _companionRuntime.Attention;
    }

    private bool R32DesktopPlacement => R32DailyActive &&
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        !CourtyardRequested &&
#endif
        !LifeReview.Geometry && !LifeReview.Threshold && !LifeReview.Balance && !LifeReview.SeatEnabled &&
        _reader==null && _bodyReview==null && _glance==null && _replyLook==null;

#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
    private bool _r32Presented;

    // The profile and the pet's saved position are both known by the first
    // visible frame. Consume this chance even on a drag or a cancelled start.
    private void PlaceR32OnFirstFrame(float height)
    {
        if (_r32Presented) return;
        _r32Presented=true;
        if (!R32DesktopPlacement || _m18==null || _observer!=null || SoulBridgeEnabled ||
            _m0GrabProbe!=null || _m0AttentionProbe!=null || _m0GazeTurn!=null ||
            _m1LandingDemo!=null || _m12Locomotion!=null || _microLifeInspection ||
            BoundaryProfile==null || Screen.width<=0 || _pet.petWidth<=0 || _pet.petHeight<=0 ||
            _pet.HasPlacedPet || _pet.petX!=_pet.startX || _pet.petVx!=0 ||
            _pet.isDragging || _desktopGrab || _pet.isPaused || _pet.IsActionMovementLocked || RuleTravel ||
            _stageReview || _stageGoalX.HasValue || HasPeekIntent || StageReturnInProgress) return;
        var stage=StageSpace;
        int center=StageCenter;
        if (!stage.ContainsX(center)) return;
        // The scene can seed startY above the taskbar. Restored positions
        // are already grounded by DesktopPet and a live release owns its fall.
        int floor=_pet.GetGroundFloor();
        if (floor<_pet.petHeight || floor>Screen.height) return;
        _pet.petY=floor-_pet.petHeight;
        _pet.petVy=0;
        _pet.onGround=true;
        _m19Clearance=Mathf.CeilToInt(.57f*height);
        int placed=stage.InsideClamp(center,M19Clearance);
        if (placed!=center) _pet.petX=placed-StageSafeClearance;
    }
#endif

    private void ApplyM18Scale()
    {
        if (LifeReview.Wings && Screen.width>0)
        {
            float unit=FuXuan3DDefaults.BasePixelHeight;
            modelScale=WingSpace.Fit(Screen.width,unit*modelScale)/unit;
        }
        // Include both outstretched arms, ribbons and the moving lights.
        _m19Clearance = Mathf.CeilToInt(.57f * FuXuan3DDefaults.BasePixelHeight * modelScale);
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        // Acquiring the worker can update future walk limits, never teleport
        // an already visible pet (including a drag during warmup).
        if (R32DesktopPlacement) return;
#endif
        int center = LifeReview.Threshold && !_reviewPlaced ?
            (LifeReview.East ? StageSpace.Right - M19Clearance : StageSpace.Left + M19Clearance) :
            LifeReview.Geometry && !_reviewPlaced ? (StageSpace.Left+StageSpace.Right)/2 : StageCenter;
        _reviewPlaced=true;
        _pet.petX = StageSpace.InsideClamp(center, M19Clearance) - _pet.petWidth / 2;
    }

    private void DisposeM18()
    {
        _workspace?.Reset();
        _personalTrip = _personalDrive = false;
        _lastHandStatus = null;
        _r32Travel.Retire();
        _thought.Clear();
        ClearDesktopLook();
        _desktopLook=null;
        _reviewPlaced=false;
        CloseField();
        _lifeScene?.Dispose();
        _lifeScene = null;
        _lifeWing.Clear();
        _lifeEnabled = _lifeLit = _lifeQuiet = false;
        _continuity = null;
        _life = null;
        _repose = null;
        _lifeLight = 0;
        ClearHandGuide();
        _guideHands = false;
        ReleaseM18Face();
        CloseM18Object();
        _m19Clearance = 0;
        ResetM22Attention();
        _m22Attention = null;
        _m18Gaze = _m18Cancel = _m18Flow = false;
        _m18 = null;
        _companionRuntime = null;
        _residentDaily = false;
        _m19 = null;
        _m19Attention = null;
        _m18Plan = default;
    }

    private void CancelM18(bool controlLost = true)
    {
        _personalTrip = _personalDrive = false;
        _workspace?.Interrupt(_companionRuntime?.Focus,controlLost && R32DesktopPlacement);
        _r32Travel.Retire();
        if (_m18 == null) return;
        if (_lifeEnabled)
        {
            _continuity?.Interrupt(false);
            _life.Pause(false);
            _repose.Release();
            _vigil.Leave(true);
            HideLifeLight();
            HideLifeScene();
        }
        if (_m17Drive != null && _m17Drive.HasSuspendedTravel)
            _m17Drive.SuspendTravel();
        ClearHandGuide();
        _m18.Reading?.Interrupt();
        _astralEngagement = _astralAccord = 0;
        _m18Cancel = true;
        SubmitBodyGoal(default);
        _m18Plan = default;
        _m19?.Clear();
        _m19Attention?.Clear();
        _observer?.Interrupt();
        _inquiry?.Interrupt();
        ClearDesktopLook();
        ResetM22Attention();
    }

    private void ResetM22Attention()
    {
        ResetR32Acting();
        _m22Attention?.Reset();
        _m22AimFrame = -1;
        _m22Aim = default;
        _m22Focus = M18Focus.None;
        if (_m18Gaze && !ScreenOwnsPose) _motion?.SetGaze(null, true);
        _m18Gaze = false;
    }

    // Feedback comes from the pose submitted to the avatar. A planned endpoint
    // and an expired request are never treated as a successful movement.
    private float ArmProgress(H upper, H lower, H wrist)
    {
        var a = _animator.GetBoneTransform(upper);
        var b = _animator.GetBoneTransform(lower);
        var c = _animator.GetBoneTransform(wrist);
        if (a == null || b == null || c == null) return -1;
        float length = Vector3.Distance(a.position, b.position) + Vector3.Distance(b.position, c.position);
        return length < .01f ? -1 : Mathf.Clamp01(1 + (c.position.y - a.position.y) / length);
    }

    private void ObserveM18()
    {
        _m18Left = ArmProgress(H.LeftUpperArm, H.LeftLowerArm, H.LeftHand);
        _m18Right = ArmProgress(H.RightUpperArm, H.RightLowerArm, H.RightHand);
        MeasureM18Object();
        PresentLifeScene();
        AdvanceField();
        var control = _screenAttention.CurrentControl;
        ObserveR32Travel(control);
        if (_m22AimFrame == Time.frameCount && _m22AimEpoch == control.Epoch &&
            control.Authority == ControlAuthority.Autonomous && _m18Gaze && !_m18Cancel &&
            !DailyUserActive && !ScreenOwnsPose &&
            _lookAtController != null && _lookAtController.isActiveAndEnabled &&
            _lookAtController.HasExternalTarget && !_lookAtController.BenchmarkEyeOwned &&
            (_m22Focus != M18Focus.Object || _m18Item.InSight))
        {
            if (_m22Focus==M18Focus.Hand && (_continuity?.Occupied ?? false) &&
                _m17.RequestedGeneration==_m17.PublishedGeneration &&
                (_m18Plan.Side>0 ? _m18Left : _m18Right)>.42f)
                _continuity.Witness(Time.realtimeSinceStartupAsDouble, _m22Aim,
                    _lookAtController.CurrentEyeAnglesDeg, _lookAtController.CurrentHeadAnglesDeg);
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            WitnessRoomRest(control.Epoch);
            if (_m22Focus==M18Focus.Horizon && _court?.Study==true && _m18Plan.Motive=="recall")
                _thought.Witness(Time.realtimeSinceStartupAsDouble,control.Epoch,_m22Aim,
                    _lookAtController.CurrentEyeAnglesDeg,_lookAtController.CurrentHeadAnglesDeg);
            if (_m22Focus==M18Focus.Horizon && _court?.Study==true && _m18Plan.Motive=="inspect")
            {
                if (_court.Balance!=null)
                    _court.Balance.Witness(Time.realtimeSinceStartupAsDouble,control.Epoch,_m22Aim,
                        _lookAtController.CurrentEyeAnglesDeg,_lookAtController.CurrentHeadAnglesDeg,_desktopResidual);
                else _court.Mind.Witness(Time.realtimeSinceStartupAsDouble,control.Epoch,_m22Aim,
                    _lookAtController.CurrentEyeAnglesDeg,_lookAtController.CurrentHeadAnglesDeg,_desktopResidual);
            }
#endif
            if (_m22Focus==M18Focus.Horizon)
                _observer?.Witness(Time.realtimeSinceStartupAsDouble, control.Epoch, _m22Aim,
                    _lookAtController.CurrentEyeAnglesDeg, _lookAtController.CurrentHeadAnglesDeg, _m18Plan.FollowWithHead);
            if (_m18Plan.Desktop)
                _desktopLook?.Witness(Time.realtimeSinceStartupAsDouble, _desktopResidual, _m22Aim,
                    _lookAtController.CurrentEyeAnglesDeg, _lookAtController.CurrentHeadAnglesDeg, _m18Plan.FollowWithHead);
            if (!_m18Plan.Desktop || _desktopLook==null ||
                (!_desktopLook.Visual && Mathf.Abs(_desktopResidual)<=32))
                _inquiry?.Witness(Time.realtimeSinceStartupAsDouble, control.Epoch, _m22Aim,
                    _lookAtController.CurrentEyeAnglesDeg, _lookAtController.CurrentHeadAnglesDeg, _m18Plan.FollowWithHead);
            _m22Attention.Commit(_m22Focus, _m18Plan.Side, control.Epoch, Time.realtimeSinceStartupAsDouble,
                _m22Aim, _lookAtController.CurrentEyeAnglesDeg, _lookAtController.CurrentHeadAnglesDeg,
                _m18Plan.FollowWithHead, new Vector2(_m18Plan.X, _m18Plan.Y));
            ObserveR32Acting(control.Epoch);
        }
        else _m22Attention.Reset();
        _inquiry?.Cloth(_springBone?.LeftSleeveMotion ?? 0f, _springBone?.RightSleeveMotion ?? 0f);
        _m19Attention?.Sense(Time.unscaledDeltaTime,
            _springBone?.LeftSleeveMotion ?? 0f, _springBone?.RightSleeveMotion ?? 0f);
    }

    // The graph has one decision writer. All three providers see the same
    // tick, control generation, visual track and measured body state.
    internal M18Plan PlanDesktopInput(M18Input input)
    {
        var resident = _companionRuntime;
        var plan = resident.DecideDesktop(input);
        if (resident.ShadowTicks > 0) FxRuntime.Report("observer","sampled");
        FxRuntime.Report("attention",input.Desktop.View.VisualId > 0 ? "tracked" : "no-target");
        FxRuntime.Report("decision", resident.Policy == ResidentPolicy.B ? "Soul" :
            resident.Policy == ResidentPolicy.C ? "Soul+M18" :
            resident.ShadowTicks > 0 ? "M18+shadow" : "M18");
        return plan;
    }

    DesktopDecisionSample SenseDesktopDecision(M18Input input, bool available,
        float height, double now, long epoch)
    {
        var bounds = StageSpace;
        float pixels = Mathf.Max(1, height);
        bool eyes = _lookAtController != null && _lookAtController.isActiveAndEnabled;
        bool valid = eyes && BoundaryProfile != null && _stageSide == StageSide.Inside &&
            !StageReturnInProgress && !_stageGoalX.HasValue && !_pet.isDragging && !_pet.isPaused;
        var view = ReadDesktopView(input, available && valid, epoch, now);
        return new DesktopDecisionSample(now, epoch, view) {
            LeftRoom = Mathf.Max(0, StageCenter - bounds.Left)/pixels,
            RightRoom = Mathf.Max(0, bounds.Right - StageCenter)/pixels,
            Offset = (StageCenter - Screen.width * .5f)/pixels,
            GazeX = eyes ? _lookAtController.CurrentEyeAnglesDeg.x / 11f : 0,
            GazeY = eyes ? _lookAtController.CurrentEyeAnglesDeg.y / 7.5f : 0,
            Stature = _modelHeightMeters, OnGround = _pet.onGround,
            Valid = valid, Declined = _m17.Declined, Operation = _m17.Operation
        };
    }

    private void ObserveDailyResident(ref M18Plan plan, M18Input sensed, double now, long epoch)
    {
        bool valid = sensed.Desktop.Valid;
        bool busy = !valid || !_pet.onGround || _lifeQuiet || !_lifeEnabled || _life.Responding ||
            _life.Pending || _life.Active || _lifeWing.Flying || _vigil.Active || _repose.Active ||
            _screenAttention.Observing || _screenAttention.Busy || ViewingDesktop ||
            _m17Drive.Engaged || (_observer?.Engaged ?? _inquiry.Handling) ||
            (_expressionController?.IsSpeaking ?? false);
        _companionRuntime.AttendDesktop(ref plan, sensed, now, epoch, busy);
        if (_companionRuntime.Ticks == 1 || _companionRuntime.Ticks % 40 == 0)
            Debug.Log($"[H42] resident {_companionRuntime.Summary} attention={_companionRuntime.AttentionTicks} target={_companionRuntime.Focus.TargetId} confirmed={_companionRuntime.Focus.ConfirmedId}");
    }

    private void ThinkM18(double now, float ppm)
    {
        if (_lifeEnabled && _m17.Declined)
        {
            // A guarded retreat is feedback. Repeating the same condition
            // would make her alternately reach and pull back every second.
            // A declined reach leaves the same resident in control.
            CancelM18(controlLost:false);
            _life.Pause(true);
        }
        _m17Sense.WorkspaceEnabled = R32CanSample;
        var raw = NextM17Observation();
        var workspace = _m17Sense.TakeWorkspace();
        bool mutePointer = R32WorkspaceActive && workspace.MutePointer;
        var s = new M14Sense(raw.Flow, mutePointer ? 0 : raw.Cue, mutePointer ? 0 : raw.Strength, _m17Call);
        _m18Flow = s.Flow;
        var attention = _screenAttention;
        if (s.Flow && attention.Observing) attention.Cancel(now, "desktop suppressed");
        bool free = attention.CurrentControl.Authority == ControlAuthority.Autonomous &&
            !DailyUserActive && !ScreenOwnsPose && !_m17Call && !_m18Cancel;
        var stage = StageSpace;
        float x = ((stage.Left + stage.Right) * .5f - StageCenter) / ppm;
        float viewer = -Mathf.Atan2(x * ppm, 1.1f * Screen.width) * Mathf.Rad2Deg;
        _m17Drive.SetContext(viewer, BuildRtosDriveBias(), NightWeight(DateTime.Now.Hour));
        var feedback = _m17.Feedback;
        var support = _m17.Balance;
        var chest = _animator.GetBoneTransform(H.Chest) ?? _animator.GetBoneTransform(H.Spine);
        var actor = M0AnchorScreenPoint(chest.position);
        float height = ppm * _modelHeightMeters;
        float yaw = Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw);
        float y = mutePointer ? .5f : _m17Sense.CueY;
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (!LifeReview.Balance && free && !_m17Sense.IsSuppressed && !_m17Sense.IsAway && !_lifeQuiet &&
            !attention.Observing && !attention.Busy) _court?.Offer(ref s, ref y);
#endif
        bool revoked = _m17Sense?.IsSuppressed ?? false;
        bool away = _m17Sense?.IsAway ?? false;
        var sensedItem = ReadM18Object();
        var input = new M18Input
        {
            Sense = s, Item = sensedItem, ActorX = actor.x / Screen.width, ActorY = actor.y / Screen.height,
            Aspect = (float)Screen.width / Screen.height, Height = height / Screen.height, CueY = y,
            CellX = _m17Sense.CellX, CellY = _m17Sense.CellY,
            Facing = -Mathf.Sin(Mathf.Clamp(yaw,-90,90) * Mathf.Deg2Rad), Speed = feedback.Speed,
            LeftProgress = _m18Left, RightProgress = _m18Right,
            GoalPending = _m17.RequestedGeneration != _m17.PublishedGeneration,
            GoalLeadSeconds = Mathf.Clamp((float)_m17.InferenceMs * .001f + .10f, .25f, .70f),
            Stable = feedback.Stable && _m17.Operation == "hold", Walking = M17Walking,
            Free = free, Away = away, Revoked = revoked, Cancel = _m18Cancel,
            Activity = _m17Drive.Activity, Drives = _m17Drive.Drives
        };
        var receipt = SoulBridgeEnabled && !_residentDaily ? M18Focus.None :
            _companionRuntime.Receive(input, attention.CurrentControl.Epoch, now);
        if (SoulBridgeEnabled)
        {
            // Keep sensory receipts on the same per-resident account. Only
            // this policy may submit a motor goal while the switch is on.
            if (receipt != M18Focus.None)
            {
                _m17Drive.ObserveNovelty();
                _continuity?.Attend();
            }
            if (_residentDaily)
                _continuity?.Observe(input, (StageCenter-stage.Left)/Mathf.Max(1,height),
                    Mathf.Clamp01(Mathf.Abs(support.Measured)*14), false,
                    (stage.Right-StageCenter)/Mathf.Max(1,height));
            ThinkSoulM18(now, ppm, input, s);
            FxRuntime.Report("decision", "isolated-legacy");
            return;
        }
        // Life may suppress only the generic M18 bid while another autonomous
        // activity owns the hands. Preserve the original control and sense.
        var observation = input;
        bool available = free && !s.Flow && !revoked;
        // Never change the desktop sample or grant a local activity control
        // of a previous window, workspace exit, reach or user command.
        var personal = PersonalActivity.Resolve(input, _continuity);
        bool separate = personal.Independent;
        bool room = support.RoomToMove(personal.Input.Sense) && (available || separate);
        _personalDrive = false;
        bool minimal = false;
        M18Plan p = default;
        float travel=0;
        M18Plan bid=default;
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        float? roomFacing;
        float approach;
        minimal=LifeReview.Balance && _lifeEnabled && _court?.Balance!=null && _court.Open;
        if (minimal)
            BalanceRoom(ref p,observation,available,now,yaw,out roomFacing,out approach);
        else
#endif
        {
            PrepareLife(ref input, height);
            observation.Desktop = SenseDesktopDecision(observation, available, height, now, attention.CurrentControl.Epoch);
            input.Desktop = observation.Desktop;
            p = bid = FxRuntime.Plan(input, PlanDesktopInput);
            if (_m19Attention != null && _observer==null)
                _m19Attention.Offer(ref p, available && !_thought.Active && !_lifeQuiet && !s.Call && s.Strength <= .02f &&
                    !attention.Observing && !attention.Busy &&
                    !(_expressionController?.IsSpeaking ?? false),
                    _springBone?.LeftSleeveMotion ?? 0f, _springBone?.RightSleeveMotion ?? 0f,
                    _m18Left, _m18Right, input.Item, M17Walking);
            ReflectLife(ref p, available, input, yaw);
            if (_observer!=null) AttendField(ref p,input,available,now);
            else ProposeInquiry(ref p,input,available,now);
            ObserveDesktop(ref p,observation,available,yaw,now);
            bool acquired = _desktopLook?.ConsumeAcquisition(now) == true;
            if (acquired || receipt != M18Focus.None)
            {
                _m17Drive.ObserveNovelty();
                _continuity?.Attend();
            }
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            LookInRoom(ref p,observation,available,now,yaw,out roomFacing,out approach);
#endif
            if (_residentDaily)
                ObserveDailyResident(ref p, observation, now, attention.CurrentControl.Epoch);
            if (separate)
            {
                // A new bid must come from her own body and space. No stale
                // desktop proposal may acquire the new authority.
                if (p.Look == M18Focus.None && p.Focus == M18Focus.None &&
                    p.Reach <= 0 && !p.Carrying && p.Brace <= 0 && p.Step == 0 && p.Turn == 0 &&
                    !_lifeQuiet && !_life.Responding && !attention.Observing && !attention.Busy &&
                    !(_expressionController?.IsSpeaking ?? false))
                {
                    var localPlan = default(M18Plan);
                    travel = ContinueLife(ref localPlan,personal.Input,true,room,height,yaw);
                    p = localPlan;
                    _personalDrive = true;
                }
                else _continuity.Interrupt(false);
            }
            else travel = ContinueLife(ref p,observation,available,room,height,yaw);
            FxRuntime.Report("life", _personalDrive ? "independent" : revoked ? "revoked" :
                away ? "interrupted" : available ? "available" : "occupied");
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            _court?.ObserveAir(ref p,available && !_lifeQuiet && !away && !s.Call &&
                s.Strength <= .02f && !attention.Observing && !attention.Busy && !ViewingDesktop &&
                !_life.Responding && !M17Walking && travel == 0, now);
#endif
        }
        var workspaceDecision = AssessWorkspace(workspace,observation,now,ppm,height,ref p,ref travel);
        _m18Cancel = false;
        if (_lifeEnabled && p.Look==M18Focus.Hand && p.Focus==M18Focus.Hand && p.Lift>0)
            ReserveSightline(ref p);
        _m18Plan = p;
        _m19?.Assess(p, available);
        AppraiseM18(p);
        bool localTrip = _personalDrive && _personalTrip && _m17Drive.ForPurpose;
        var driveSense = localTrip ? personal.Input.Sense : s;
        _m17Drive.Tick(driveSense, x, feedback.Speed, feedback.Stable, minimal || workspaceDecision.Brake || attention.Observing ||
            p.Look != M18Focus.None || ViewingDesktop || !free, free, false, attention.Busy,
            !minimal && room && !p.HoldTravel && _continuity == null, (!available || away) && !localTrip ||
            (_m17Drive.ForPurpose ? s.Strength > .02f || _lifeQuiet || LifeReminder.StayNearby || _observer!=null : s.Strength <= .02f),
            brakeTravel: workspaceDecision.Brake, clearingWorkspace: workspaceDecision.Clearing);
        // Retire a previous unobserved trip before a new owner can take the same direction.
        if (!_m17Drive.Walking || !_m17Drive.ForPurpose || workspaceDecision.Brake)
        {
            _personalTrip = false;
            _r32Travel.Retire();
        }
        OfferWorkspaceExit(workspaceDecision,workspace.HasCaret,ppm,x);
        // Losing access erases the target immediately. Only return a
        // previously borrowed heading when no other activity has taken it.
        if (_desktopLook?.NeedsNeutral==true)
        {
            if (_m17Drive.Command!=null || _m17Drive.Walking || _m17Drive.Recall)
                _desktopLook.YieldFacing();
            else if (free && !M17Walking && _m17.Settled && p.Turn==0 && p.Step==0 &&
                (Mathf.Abs(_m17Drive.Facing)<16 || _m17Drive.FacePoint(_m17Drive.Facing,0)))
                _desktopLook.YieldFacing();
        }
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (AutonomousSeat && _roomSeat.Active)
        {
            TraceArrival(now, _visitTravelStep + 1, "seated");
            // No background standing task may move the root or claim the occupied hands.
            SubmitBodyGoal(default);
            return;
        }
        int visitSequence = _visitTravelStep + 1;
        string travelOutcome = "gated";
        if (available && !away && !s.Call && !attention.Busy && feedback.Stable &&
            !M17Walking && _m17Drive.Command == null && _m17.Operation == "hold")
        {
            int side = VisitTravelGoal(out travelOutcome);
            if (side != 0)
            {
                int target = StageCenter + Mathf.RoundToInt(side * 1.05f * ppm);
                int safe = stage.LimitWalk(StageCenter, target, null, out _, false, M19Clearance);
                if (_m17Drive.Approach((safe-StageCenter)/ppm, x, true))
                {
                    travelOutcome = "accepted";
                    Debug.Log($"[H29Travel] accepted {++_visitTravelStep} from={StageCenter} goal={safe}");
                }
                else travelOutcome = "declined";
            }
        }
        TraceArrival(now, visitSequence, travelOutcome);
        if (RoomListening && _m17Drive.Recall) _m17Drive.RebaseFacing(_listeningBearing);
        if (roomFacing.HasValue && !M17Walking && _m17.Settled && available)
        {
            if (approach!=0 && feedback.Stable && _m17Drive.Command==null)
            {
                int desired=StageCenter+Mathf.RoundToInt(approach*height);
                int bounded=stage.LimitWalk(StageCenter,desired,null,out _,false,M19Clearance);
                if (_m17Drive.Approach(Mathf.Clamp((bounded-StageCenter)/ppm,-1.55f,1.55f),x,true) &&
                    _court?.Mind!=null && _court.Subject<0) _court.LeftPosition();
            }
            _m17Drive.FacePoint(yaw,roomFacing.Value);
        }
#endif
        if (_desktopLook?.RequestedFacing is float desiredYaw && available && !M17Walking && _m17.Settled &&
            !R32WindowAlreadyTurning && _m17Drive.FacePoint(yaw,desiredYaw))
            _desktopLook.Committed(desiredYaw,now);
        if (travel != 0 && _m17Drive.Command == null && !M17Walking && feedback.Stable)
        {
            int desired = StageCenter + Mathf.RoundToInt(travel * height);
            int bounded = stage.LimitWalk(StageCenter, desired, null, out _, false, M19Clearance);
            if (_m17Drive.Approach(Mathf.Clamp((bounded-StageCenter)/ppm,-1.55f,1.55f),x,true))
            {
                _personalTrip = _personalDrive;
                if (R32TravelActive)
                    _r32Travel.Issue(attention.CurrentControl.Epoch,_m17.PublishedGeneration,StageCenter,
                        Screen.width,height,Math.Sign(bounded-StageCenter));
                else _continuity.Accepted(travel);
            }
        }
        // RoomToMove gates idle wandering after input has gone quiet. An
        // approach requires the opposite evidence and an unobstructed step.
        bool soulStep = _companionRuntime.Expressing && bid.Step == p.Step && p.Motive == "step" &&
            room && !workspaceDecision.Brake && !workspaceDecision.Clearing;
        if (p.Step != 0 && available && !_lifeQuiet && !away && (s.Strength > .02f || soulStep) &&
            _m17.Operation == "hold" && feedback.Stable && !M17Walking && _m17Drive.Command == null)
        {
            int desired = StageCenter + Mathf.RoundToInt(p.Step * height);
            int bounded = stage.LimitWalk(StageCenter, desired, null, out _, false, M19Clearance);
            if (_m17Drive.Approach((bounded - StageCenter) / ppm, x) && soulStep)
                _companionRuntime.StepIssued();
        }
        if (p.Turn != 0 && (available || _personalDrive) && (!_lifeQuiet || p.Motive == "remind") &&
            _m17.Operation == "hold" && feedback.Stable && !M17Walking)
            _m17Drive.Orient(yaw, p.Turn);
        if (_m17Drive.Command != null) _m17Facing = _m17Drive.Facing;
        bool holding = _m17.Operation == "hold" && !_m17Drive.Walking && !_m17Drive.Engaged;
        // An undisturbed watch or an accepted workspace exit can continue
        // across typing. No competing reach, light or cursor tracking.
        // A suppression, call or control transfer always drops the goal.
        bool vigil = QuietVigil && free && !revoked && !s.Call;
        bool offering = _lifeEnabled && _lifeWing.Receiving && p.Look==M18Focus.Wing && !M17Walking;
        bool portable = p.Carrying && p.Focus==M18Focus.Hand && p.Brace==0 &&
            available && free && !away && !revoked && !s.Call && !s.Flow;
        var goal = portable || holding && ((available || _personalDrive) && (feedback.Stable || offering) || vigil)
            ? new M18Goal(p) : default;
        SubmitBodyGoal(goal);
        // Credit only the resident's own admitted wrist bid, never a hand
        // reserved by the workspace, a shared activity or a later override.
        _companionRuntime.Presented(goal.Reach > 0 && _companionRuntime.ArmPurpose == ResidentArmPurpose.Wrist &&
            bid.Focus == M18Focus.Hand && bid.Side == p.Side && bid.Motive == p.Motive && bid.Reach == p.Reach &&
            !_m17.Declined && _m17.RequestedGeneration == _m17.PublishedGeneration, p.Side);
        if (LifeReview.Enabled) ReviewChoice(p, input, now, yaw, _continuity==null ? "" :
            FormattableString.Invariant($"{_continuity.Appraisal:F2}/{_continuity.Residue:F2}/{_continuity.Prior:F2}/{_continuity.Ease:F2}/{_continuity.Doubt:F2}"));
        var d = _m17Drive.Drives;
        support.Update(free && holding, feedback.Stable, d.RestDrive, d.Curiosity, s.Flow,
            p.Focus == M18Focus.Cue ? s.Cue : 0);
    }

    private void ReserveSightline(ref M18Plan p)
    {
        bool left = p.Side>0;
        var eye = _animator.GetBoneTransform(left ? H.LeftEye : H.RightEye);
        var shoulder = _animator.GetBoneTransform(left ? H.LeftUpperArm : H.RightUpperArm);
        var elbow = _animator.GetBoneTransform(left ? H.LeftLowerArm : H.RightLowerArm);
        var wrist = _animator.GetBoneTransform(left ? H.LeftHand : H.RightHand);
        var baseJoint = _animator.GetBoneTransform(left ? H.LeftMiddleProximal : H.RightMiddleProximal);
        var end = _animator.GetBoneTransform(left ? H.LeftMiddleDistal : H.RightMiddleDistal);
        if (!eye || !shoulder || !elbow || !wrist || !baseJoint || !end) return;
        float arm = Vector3.Distance(shoulder.position,elbow.position) + Vector3.Distance(elbow.position,wrist.position);
        float hand = Vector3.Distance(wrist.position,baseJoint.position) + 1.3f * Vector3.Distance(baseJoint.position,end.position);
        p.Lift = M18Goal.ViewingLift(p,eye.position.y-shoulder.position.y,arm,hand);
    }

    private void PresentM18Gaze(bool available)
    {
        if (_replyLook?.Present(available) == true) return;
        if (ReviewGaze(available)) return;
        if (_bodyReview != null && available && !ScreenOwnsPose && !DailyUserActive &&
            _screenAttention.CurrentControl.Authority == ControlAuthority.Autonomous)
        {
            _bodyReview.Aim(_motion, _m17);
            return;
        }
        if (SoulBridgeEnabled && TrySoulGaze()) return;
        bool allowedLook = _personalDrive ? PersonalActivity.CanLook(_m18Plan) : !_m18Flow || QuietAttention;
        bool permitted = available && allowedLook && !DailyUserActive && !ScreenOwnsPose &&
            _screenAttention.CurrentControl.Authority == ControlAuthority.Autonomous;
        bool lingering = !_personalDrive && permitted && (!_lifeEnabled || _life.Active) && _m19 != null && !M17Walking &&
            _m19.CanLookAgain(_m18Plan, _m18Item.InSight);
        bool item = _m18Plan.Look == M18Focus.Object || lingering;
        if (!permitted || !lingering && _m18Plan.Look == M18Focus.None || item && !_m18Item.InSight)
        {
            ResetM22Attention();
            return;
        }
        var head = _animator.GetBoneTransform(H.Head);
        if (head == null) { ResetM22Attention(); return; }
        Vector2 target = new Vector2(_m18Plan.X * Screen.width, _m18Plan.Y * Screen.height);
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (_court?.Study==true && _m18Plan.Motive=="inspect" && _court.Subject>=0 &&
            _court.Set.Lift.Payload==_court.Subject)
            target=_court.World(_court.At(_court.Subject));
#endif
        bool hand = _m18Plan.Look == M18Focus.Hand;
        float yaw = Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw);
        Vector3 toward;
        if (_m18Plan.Look == M18Focus.Wing)
        {
            if (!_lifeWing.Seen) { ResetM22Attention(); return; }
            Vector3 delta = isolatedWorldOrigin + _lifeWing.Point - head.position;
            toward = new Vector3(delta.x, delta.y, Mathf.Min(-.39f,delta.z));
        }
        else if (_m18Plan.Look == M18Focus.Viewer)
            toward = new Vector3(.07f, .11f, -.69f);
        else if (hand || item)
        {
            var wrist = _animator.GetBoneTransform(_m18Plan.Side > 0 ? H.LeftHand : H.RightHand);
            if (hand && wrist == null) { ResetM22Attention(); return; }
            toward = (item ? _m18StarWorld : wrist.position) - head.position;
            // At rest the hand can be directly underneath the eyes.
            // Do not turn the head backwards as it crosses the shoulder.
            Vector3 forward = Quaternion.Euler(0, yaw, 0) * Vector3.back;
            float behind = Vector3.Dot(toward, forward);
            if (behind < .13f) toward += forward * (.13f - behind);
        }
        else
        {
            Vector2 delta = (target - M0AnchorScreenPoint(head.position)) / (FuXuan3DDefaults.BasePixelHeight * modelScale);
            toward = _m18Plan.Desktop && _desktopLook!=null ?
                new Vector3(delta.x*_modelHeightMeters,-delta.y*_modelHeightMeters,DesktopDepth) :
                new Vector3(delta.x, -delta.y, -.65f);
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (AutonomousSeat && _seatFeedback.PelvisOnLedge>.9f && _thought.Active &&
                _m18Plan.Motive=="recall")
                toward.z=-.095f; // A wrist-length target, not the far wall.
#endif
        }
        float bearing = _m18Plan.Desktop && _desktopLook!=null ?
            DesktopAttention.Bearing(toward.x,DesktopDepth,yaw) : Mathf.Atan2(-toward.x, -toward.z) * Mathf.Rad2Deg;
        _desktopResidual = Mathf.DeltaAngle(yaw,bearing);
        float pitch = Mathf.Atan2(-toward.y, new Vector2(toward.x, toward.z).magnitude) * Mathf.Rad2Deg;
        // The gaze rig adds local rotation to a body which may already be
        // leaning. Read its actual inclination, independent of the stimulus.
        if (LifeReview.Wings && !item && _m18Plan.FollowWithHead &&
            _m18Plan.Look==M18Focus.Horizon && _m18Plan.Motive=="inspect")
        {
            var hips=_animator.GetBoneTransform(H.Hips);
            if (hips!=null)
            {
                var axis=head.position-hips.position;
                var ahead=Quaternion.Euler(0,yaw,0)*Vector3.back;
                float tilt=Mathf.Atan2(Vector3.Dot(axis,ahead),Mathf.Max(.1f,axis.y))*Mathf.Rad2Deg;
                pitch-=Mathf.Clamp((tilt-3f)*1.65f,0,18);
            }
        }
        // Looking screen-right from Vector3.back is a negative turn about
        // world up. The rig consumes a yaw, not a screen-space x offset.
        var gaze = new Vector2(Mathf.Clamp(Mathf.DeltaAngle(yaw, bearing) / 25f, -1, 1),
            Mathf.Clamp(pitch / 29f, -1, 1));
        if (_m18Plan.Desktop && !LifeReview.Threshold && _desktopLook!=null && Mathf.Abs(_desktopResidual)>32)
            gaze*=_desktopLook.Glance;
        _m22Aim = ClampBoundaryGaze(gaze);
        _m22AimFrame = _bodyPoseCommit.PresentingSeed ? -1 : Time.frameCount;
        _m22AimEpoch = _screenAttention.CurrentControl.Epoch;
        _m22Focus = item ? M18Focus.Object : _m18Plan.Look;
        _motion.SetGaze(_m22Aim, _m18Plan.FollowWithHead);
        if (_m18Plan.FollowWithHead && (hand || item || _m18Plan.Motive=="inspect" && _m18Plan.Look==M18Focus.Horizon))
            _lookAtController?.SetNearElevation(pitch);
        AimR32Acting(toward);
        _m18Gaze = true;
    }

    private void PresentM18Activity()
    {
        if (SoulBridgeEnabled) { PresentSoulSynergy(Mathf.Min(.1f, Time.deltaTime)); return; }
        bool user = DailyUserActive || DialogueActive ||
            _screenAttention.CurrentControl.Authority == ControlAuthority.UserDirectCall;
        var activity = user ? CompanionActivity.EngageUser :
            _m18Plan.Focus == M18Focus.Hand || _m18Plan.Focus == M18Focus.Object ? CompanionActivity.SoloDivine :
            _m18Plan.Focus == M18Focus.Cue ? CompanionActivity.QuietWatch : _m17Drive.Activity;
        _lookAtController?.SetTravelLook(M17Walking && !user ?
            new Vector2(.26f * Mathf.Sin(_m17Facing * Mathf.Deg2Rad), .06f) : Vector2.zero);
        if (_motionSynergy == null) return;
        var finger = LabanEffort.SelectFingerSynergy(activity, _motion.HasPhysicalControl,
            user || _motion.ResponseWeight > .25f);
        if (_guideHands)
        {
            bool owned = M17Active && !user && !_m18Cancel && !_m17Call &&
                !ScreenOwnsPose && !_motion.HasPhysicalControl && !_bodyPoseCommit.PresentingSeed &&
                _screenAttention.CurrentControl.Authority == ControlAuthority.Autonomous;
            bool visible = _m18Visible && _m18Item.InSight;
            bool flow = _m18Flow && !_personalDrive;
            var hand = _handGuidance(owned, flow, QuietVigil, _m18Plan, visible, finger);
            bool guided = owned && (!flow || QuietVigil) && hand.Guided;
            if (owned) finger = hand.Finger;
            _motionSynergy.GuideHands(guided, _m18Plan, _m18StarWorld,
                visible, Time.deltaTime, _lifeEnabled, ReviewWrist);
            string status = !owned ? "released" : guided ? "guided" : "base";
            if (_lastHandStatus != status)
            {
                _lastHandStatus = status;
                FxRuntime.Report("hands", status);
                FxRuntime.Report("hand-context", flow ? "flow" : _m18Plan.Reach > 0 ? "reach" :
                    _m18Plan.Brace > 0 ? "support" : "rest");
            }
        }
        _motionSynergy.UpdateAutonomousState(activity, LabanEffort.Evaluate(activity, _m17Drive.Drives, _m18Flow && !_personalDrive),
            finger, _motion.HasPhysicalControl, _motion.UsesLocomotion, _motion.SeatSupport,
            _motion.MaintainsPosture, _motion.ResponseWeight, Mathf.Min(.1f, Time.deltaTime));
        // Only one owner of external facial tracks, including on handoff.
        _motionSynergy.StepExpression(_expressionController, true);
        PresentM18Face(user, activity, Mathf.Min(.1f, Time.deltaTime));
    }
}
#endif
