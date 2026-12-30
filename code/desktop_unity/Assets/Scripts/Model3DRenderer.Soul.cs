#if UNITY_EDITOR || FX_DAILY
using System;
using System.Globalization;
using System.IO;
using System.Text;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using Newtonsoft.Json.Linq;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    private SoulLedger _soulLedger;
    private SoulWorldModel _soulWorldModel;
    private SoulBrain _soulBrain;
    private SoulBodyLayer _soulBodyLayer;
    private SoulInnerVoice _soulInnerVoice;
    private bool _soulBridgeInitialized;
    private bool _soulBridgeOn;
    private bool _soulLlmEnabled;
    private string _soulLedgerPath, _soulLlmLogPath;
    private int _soulSeed = 12345;
    private long _soulLastSeenGoalCount = -1;
    private int _soulWalkAttemptsThisStep;
    private bool _soulWalkStartedThisStep;
    private int _soulWalkRequestsTotal;
    private long _soulLastEpoch = -1;
    private double _soulLastCursorSampleSec = -1;
    private float _soulLastCursorX, _soulLastCursorY, _soulNoveltyMemory;
    private string _soulLastExprKey = "";
    private double _soulNextFaceTrackAt;
    private double _soulLastLedgerSave;
    private SoulStimulus _soulLastStimulus;
    private float _soulBodyHeightMeters = 1.47f;

    public bool SoulBridgeEnabled => _soulBridgeOn && _soulBrain != null;
    public string SoulLedgerPath => _soulLedgerPath;

    private void StartSoulBridgeIfConfigured(bool explicitlyRequested = false)
    {
        if (_soulBridgeInitialized) return;
        // Historical ablation owns a separate ledger, pose layer and direct
        // path. Never let a legacy flag silently bypass a daily profile.
        if (!ChatManager.IsTestMode || (!explicitlyRequested &&
            Environment.GetEnvironmentVariable("FU_XUAN_SOUL") != "1")) return;
        _soulBridgeInitialized = true;
        _soulBodyHeightMeters = Mathf.Max(0.8f, _modelHeightMeters);
        int seed = _soulSeed;
        string envSeed = Environment.GetEnvironmentVariable("FU_XUAN_SOUL_SEED");
        if (int.TryParse(envSeed, out int parsedSeed)) seed = parsedSeed;
        _soulSeed = seed;

        _soulLedgerPath = Path.Combine(DataPathConfig.DataRoot, "soul", "soul_ledger.json");
        _soulLlmLogPath = Path.Combine(DataPathConfig.DataRoot, "soul_inner_voice.jsonl");
        InitSoulBrainObjects(seed);

        _soulBodyLayer = FxAvatar.Add<SoulBodyLayer>(gameObject);
        _soulBodyLayer.enabled = false;

        _soulLlmEnabled = Environment.GetEnvironmentVariable("FU_XUAN_SOUL_LLM") == "1";
        if (_soulLlmEnabled)
            _soulInnerVoice = new SoulInnerVoice();

        if (Environment.GetEnvironmentVariable("FU_XUAN_SOUL") == "1")
            SetSoulEnabled(true, "startup_env");

        Debug.Log($"[Soul] bridge initialized envEnabled={SoulBridgeEnabled} llmEnabled={_soulLlmEnabled} seed={seed} ledgerLoaded={_soulLedger.PersistenceLoaded}");
    }

    private void InitSoulBrainObjects(int seed)
    {
        _soulLedger = new SoulLedger(_soulLedgerPath);
        _soulLedger.Load();
        _soulWorldModel = new SoulWorldModel();
        _soulBrain = new SoulBrain(seed, _soulLedger, _soulWorldModel, _soulBodyHeightMeters);
        _soulBrain.ProactiveUtterance += OnSoulProactiveUtterance;
        _soulLastSeenGoalCount = _soulBrain.TotalGoalsStarted;
        _soulLastExprKey = "";
    }

    private void DisposeSoulBridge()
    {
        if (!_soulBridgeInitialized) return;
        try
        {
            if (_soulLedger != null && _soulLedgerPath != null) _soulLedger.Save(_soulLedgerPath);
            if (_soulBrain != null) _soulBrain.PersistOpenGoals();
        }
        catch { }
        if (_soulBodyLayer != null)
        {
            if (_bodyPoseCommit != null) _bodyPoseCommit.UnregisterLayer(_soulBodyLayer);
            _soulBodyLayer.enabled = false;
        }
        if (_soulBrain != null) _soulBrain.ProactiveUtterance -= OnSoulProactiveUtterance;
        _soulInnerVoice?.Dispose();
    }

    internal void SetSoulEnabled(bool on, string reason)
    {
        if (!_soulBridgeInitialized)
        {
            if (!on) return;
            StartSoulBridgeIfConfigured(true);
            if (!_soulBridgeInitialized) return;
        }
        if (on == _soulBridgeOn) return;
        _soulBridgeOn = on;
        if (on)
        {
            if (_soulBodyLayer != null && _bodyPoseCommit != null)
            {
                _bodyPoseCommit.RegisterLayer(_soulBodyLayer, FxPose.Role.Soul);
                _soulBodyLayer.enabled = true;
            }
            _motionSynergy?.GuideHands(false, default, Vector3.zero, false, 0f);
            _soulBrain.ClearActiveForAblationSwitch();
            _soulLastExprKey = "";
            Debug.Log($"[Soul] ENABLED ({reason}) m17Active={M17Active}");
        }
        else
        {
            if (_soulBodyLayer != null)
            {
                _bodyPoseCommit?.UnregisterLayer(_soulBodyLayer);
                _soulBodyLayer.enabled = false;
            }
            SubmitBodyGoal(default);
            _motion?.SetGaze(null, true);
            try { _soulLedger?.Save(_soulLedgerPath); } catch { }
            Debug.Log($"[Soul] DISABLED ({reason})");
        }
    }

    // Hooked from StepM17: soft speech (IsSpeaking / chat bubble / LLM waiting while authority is
    // still Autonomous) must NOT zero the body goal when Soul is active. Hard authority/drag/pause
    // preemption still releases immediately per architecture redlines.
    private bool SoulAllowsBodyDuringSoftSpeech()
    {
        if (!SoulBridgeEnabled || _pet == null || !_pet.onGround || _pet.isDragging || _pet.isPaused) return false;
        if (_desktopGrab || RuleTravel || ScreenOwnsPose || _motionDirector?.IsPlayingAction == true) return false;
        if (_screenAttention == null || _screenAttention.CurrentControl.Authority != ControlAuthority.Autonomous) return false;
        return true;
    }

    private void SoulFastPreemptCheck()
    {
        if (!SoulBridgeEnabled || _soulBrain == null || !_soulBrain.HasActiveOption) return;
        bool bad = _pet == null || !_pet.onGround || _pet.isDragging || _pet.isPaused ||
                   _desktopGrab || ScreenOwnsPose || RuleTravel ||
                   _screenAttention == null || _screenAttention.CurrentControl.Authority != ControlAuthority.Autonomous;
        if (bad) { SubmitBodyGoal(default); _m18Plan.Reach = 0f; _m18Plan.Focus = M18Focus.None; }
    }

    private void ThinkSoulM18(double now, float ppm, M18Input input, M14Sense s14)
    {
        try
        {
            ThinkSoulM18Inner(now, ppm, input, s14);
        }
        catch (Exception ex)
        {
            // Never allow a Soul logic exception to reach StepM17's outer catch (which would EndM17 fallback).
            Debug.LogWarning("[Soul] ThinkSoul caught exception (safe hold goal): " + ex.Message);
            try { SubmitBodyGoal(default); } catch { }
        }
    }

    private void ThinkSoulM18Inner(double now, float ppm, M18Input input, M14Sense s14)
    {
        var stage = StageSpace;
        var feedback = _m17.Feedback;
        var support = _m17.Balance;
        float heightPx = Mathf.Max(80f, ppm * _modelHeightMeters);

        // Real M15 desktop cursor rhythm/cue observation (screen-grid normalized, independent of window position)
        var chestT = _animator.GetBoneTransform(H.Chest) ?? _animator.GetBoneTransform(H.Spine);
        Vector2 actorPx = chestT != null ? M0AnchorScreenPoint(chestT.position) : new Vector2(StageCenter, Screen.height * 0.7f);
        float cueNormX = (1f - s14.Cue) * 0.5f; // M15: cue=+1 means screen left, so (1-cue)/2 is screen-right fraction
        float cueOffsetH = Mathf.Clamp(((cueNormX * Screen.width) - actorPx.x) / heightPx, -4f, 4f);
        float cueBearingVal = Mathf.Clamp(cueOffsetH / 0.9f, -1f, 1f);
        float cueHeightVal = Mathf.Clamp((actorPx.y - input.CueY * Screen.height) / heightPx, -2f, 2f);
        float instantNovelty = Mathf.Clamp01(input.Sense.Strength);
        float decay = (float)Math.Exp(-0.25 / 2.8); // ~2.8s attention memory decay on 4Hz ticks
        _soulNoveltyMemory = Mathf.Max(instantNovelty, _soulNoveltyMemory * decay);
        if (feedback.Speed > 0.25f || _pet.isDragging) _soulNoveltyMemory *= 0.5f;

        bool soulControlAut = _screenAttention != null && _screenAttention.CurrentControl.Authority == ControlAuthority.Autonomous;
        bool soulFree = soulControlAut && !ScreenOwnsPose && !_pet.isDragging && _pet.onGround && !_pet.isPaused &&
                        !_motionDirector.IsPlayingAction && !_desktopGrab && !RuleTravel;

        bool userSpeaking = _expressionController != null && _expressionController.IsSpeaking;
        bool away = _m17Sense?.IsAway ?? false;
        var ctrl = _screenAttention.CurrentControl;

        var s = new SoulStimulus
        {
            TimeSec = now,
            UserFlow = s14.Flow ? 1f : 0f,
            NoveltyCue = _soulNoveltyMemory,
            CueOffsetHeights = cueOffsetH,
            CueBearing = cueBearingVal,
            CueHeight = cueHeightVal,
            UserEngaged = DialogueOwnsAttention || (_dailyChat != null && _dailyChat.IsWaiting),
            UserSpeaking = userSpeaking,
            SpeechProgress = EstimateSpeechProgress(),
            TextValence = _soulBrain.Drives.Valence,
            TextArousal = _soulBrain.Drives.Arousal,
            HardInterrupt = false, // handled immediately in SoulFastPreemptCheck and hardVeto flags below
            ControlAvailable = soulControlAut,
            ControlEpoch = ctrl.Epoch,
            OnGround = _pet.onGround,
            Dragging = _pet.isDragging,
            Paused = _pet.isPaused,
            MotionLocked = _pet.IsActionMovementLocked || RuleTravel || _motionDirector.IsPlayingAction,
            ScreenOwnsPose = ScreenOwnsPose,
            SpaceValid = BoundaryProfile != null && _stageSide == StageSide.Inside && !StageReturnInProgress && !_stageGoalX.HasValue,
            M17Operation = _m17.Operation,
            M17Declined = _m17.Declined,
            StageOffsetHeights = (StageCenter - Screen.width * 0.5f) / heightPx,
            RoomLeftMetres = Mathf.Max(0, StageCenter - stage.Left) / Mathf.Max(1f, ppm),
            RoomRightMetres = Mathf.Max(0, stage.Right - StageCenter) / Mathf.Max(1f, ppm),
            HourOfDay = DateTime.Now.Hour
        };
        CompanionRuntime.BodyReceipt(ref s, input,
            _lookAtController != null ? _lookAtController.CurrentEyeAnglesDeg.x / 11f : 0f,
            _lookAtController != null ? _lookAtController.CurrentEyeAnglesDeg.y / 7.5f : 0f);
        if (!_residentDaily) s.BodyStable = feedback.Stable;
        _starArray?.BeforeSoul(ref s);
        _soulLastStimulus = s;
        _soulLastEpoch = ctrl.Epoch;

        // Inner-voice local LLM wish proposer (non-blocking background HttpClient, zero tools)
        _soulInnerVoice?.Tick(now, ctrl.Epoch, _soulBrain.BuildPromptBlock(s), s.UserFlow > 0.6f || s.UserEngaged || userSpeaking, _soulBrain, AppendSoulLlmLog);

        _soulBrain.Tick(s);
        _starArray?.AfterSoul(s);

        // Map continuous body parameter attractor into M18Plan for neural MotionBricks continuation
        SoulBodyParam b = _soulBrain.SmoothedBody;
        SoulAffectParam aff = _soulBrain.SmoothedAffect;
        if (_soulBodyLayer != null)
        {
            _soulBodyLayer.SetBodyForward(Quaternion.Euler(0f, _smoothYaw, 0f) * Vector3.back);
            _soulBodyLayer.SetTarget(aff);
        }

        var p = new M18Plan
        {
            Focus = b.Reach >= SoulBodyParam.MinActiveReach ? M18Focus.Hand : M18Focus.None,
            Look = M18Focus.None,
            FollowWithHead = true,
            Carrying = b.Reach >= SoulBodyParam.MinActiveReach,
            Side = b.Reach >= SoulBodyParam.MinActiveReach ? b.Side : 0,
            Reach = b.Reach,
            Lift = b.Lift,
            Spread = b.Spread,
            Pair = b.Pair,
            Offset = b.Pair < 0.02f ? 0f : b.Offset,
            Depth = b.Depth,
            Bend = b.Bend,
            Incline = b.Incline,
            Brace = b.Brace,
            HoldTravel = true, // M18 locomotion veto stays on; Soul explicitly commands purposeful moves below
            Motive = "soul_" + (_soulBrain.HasActiveOption ? _soulBrain.ActiveOption.Family.ToString() : "idle"),
            Result = "active"
        };
        _m18Plan = p;
        _m18Cancel = false;

        // M14 locomotion drive: advance its internal walk/face lifecycle with attending=true so it
        // never self-initiates random idle walks; only Soul's explicit spatial goals issue travel.
        float xStage = ((stage.Left + stage.Right) * 0.5f - StageCenter) / ppm;
        bool awayLocal = away;
        _m17Drive.Tick(s14, xStage, feedback.Speed, feedback.Stable,
            attending: true, free: soulFree, following: false, returning: false,
            roomToMove: support.RoomToMove(s14) && soulFree, lostTarget: !soulFree || awayLocal || s14.Flow);

        // Issue Soul spatial step once per brain step when measured body is ready to travel
        if (_soulBrain.TotalGoalsStarted != _soulLastSeenGoalCount)
        {
            _soulLastSeenGoalCount = _soulBrain.TotalGoalsStarted;
            _soulWalkIssuedForStep = false;
            _soulWalkAttemptsThisStep = 0;
            LogWishSelectionIfAny();
        }

        if (_soulBrain.HasActiveOption &&
            _soulBrain.ActiveOption.SuccessKind == SoulSuccessKind.RelocateStage &&
            !_soulWalkStartedThisStep && !_soulWalkIssuedForStep &&
            !userSpeaking && soulFree && !awayLocal && !s14.Flow &&
            _m17.Operation == "hold" && !_m17Drive.Walking && _m17Drive.Command == null &&
            feedback.Stable && _m17.Settled && _soulWalkAttemptsThisStep < 3)
        {
            _soulWalkAttemptsThisStep++;
            float dxPx = _soulBrain.ActiveOption.TargetStageDelta * heightPx;
            int desired = StageCenter + Mathf.RoundToInt(dxPx);
            int bounded = stage.LimitWalk(StageCenter, desired, null, out _, false, M19Clearance);
            float metresRight = (bounded - StageCenter) / ppm;
            if (Math.Abs(metresRight) >= 0.25f &&
                _m17Drive.Approach(Mathf.Clamp(metresRight, -1.55f, 1.55f), xStage, true))
            {
                _soulWalkStartedThisStep = true;
                _soulWalkRequestsTotal++;
                Debug.Log($"[Soul] relocate step issued TargetStageDelta={_soulBrain.ActiveOption.TargetStageDelta:F2}mBody metresRight={metresRight:F2}");
            }
            if (!_soulWalkStartedThisStep) Debug.Log($"[Soul] relocate attempt {_soulWalkAttemptsThisStep} returned false (mRight={metresRight:F2}, m14Walking={_m17Drive.Walking})");
            if (_soulWalkAttemptsThisStep >= 3 || _soulWalkStartedThisStep) _soulWalkIssuedForStep = true;
        }
        // Reset per-step flag whenever a NEW relocate option begins (handled via TotalGoalsStarted above;
        // also ensure flag cleared when option no longer relocate)
        if (!_soulBrain.HasActiveOption || _soulBrain.ActiveOption.SuccessKind != SoulSuccessKind.RelocateStage)
            _soulWalkStartedThisStep = false;

        // Orientation handled smoothly through gaze + FollowWithHead; do not interrupt M17 hold with frequent face turns.

        bool canArmGoal = soulControlAut && !ScreenOwnsPose && !_pet.isDragging && _pet.onGround &&
                          _m17 != null && !_m17.Suspended && !_m17.Declined &&
                          _m17.Operation == "hold" && !M17Walking && !_m17Drive.Walking &&
                          (feedback.Stable || _m17.RequestedGeneration != _m17.PublishedGeneration);
        M18Goal goal;
        try { goal = canArmGoal ? new M18Goal(p) : default; }
        catch (Exception ex)
        {
            goal = default;
            if (Time.frameCount % 120 == 0) Debug.LogWarning("[Soul] M18Goal sanitize rejected -> default: " + ex.Message);
        }
        SubmitBodyGoal(goal);

        var d = _m17Drive.Drives;
        support.Update(soulFree && !M17Walking, feedback.Stable, d.RestDrive, d.Curiosity, s14.Flow, 0f);
        _soulLastSupportOk = support.RoomToMove(s14);
        _soulLastCanArmGoal = canArmGoal && goal.Reach > 0;

        // Periodic ledger persistence in isolated account (never touches production data)
        if (now - _soulLastLedgerSave > 30.0)
        {
            _soulLastLedgerSave = now;
            try { _soulLedger.Save(_soulLedgerPath); } catch { }
        }
    }

    private bool _soulWalkIssuedForStep, _soulLastSupportOk, _soulLastCanArmGoal;

    private float EstimateSpeechProgress()
    {
        if (_expressionController == null || !_expressionController.IsSpeaking) return 0f;
        return -1f; // unknown exact fraction without touching private queue; planner handles speech end via flag
    }

    private bool TrySoulGaze()
    {
        if (!SoulBridgeEnabled || _motion == null || _lookAtController == null) return false;
        try
        {
            if (ScreenOwnsPose || _desktopGrab || _pet == null || _pet.isDragging ||
                _screenAttention == null || _screenAttention.CurrentControl.Authority != ControlAuthority.Autonomous)
                return false;
            SoulAffectParam aff = _soulBrain.SmoothedAffect;
            Vector2 gaze = new Vector2(Mathf.Clamp(aff.GazeX, -1f, 1f), Mathf.Clamp(aff.GazeY, -1f, 1f));
            _motion.SetGaze(gaze, true);
            return true;
        }
        catch (Exception ex)
        {
            if (Time.frameCount % 120 == 0) Debug.LogWarning("[Soul] TrySoulGaze error: " + ex.Message);
            return false;
        }
    }

    private void PresentSoulSynergy(float dt)
    {
        if (_motionSynergy == null) return;
        try
        {
            SoulAffectParam a = _soulBrain.SmoothedAffect;
            CompanionActivity act;
            switch (_soulBrain.HasActiveOption ? _soulBrain.ActiveOption.Family : SoulIntentFamily.QuietPresence)
            {
                case SoulIntentFamily.RestSettle: act = CompanionActivity.PerchRest; break;
                case SoulIntentFamily.SpeechEmbodied: act = CompanionActivity.EngageUser; break;
                case SoulIntentFamily.ApproachUser: case SoulIntentFamily.ShareWonder: act = CompanionActivity.EngageUser; break;
                case SoulIntentFamily.InvestigateReach: case SoulIntentFamily.ExpressAffect: act = CompanionActivity.SoloDivine; break;
                default: act = CompanionActivity.QuietWatch; break;
            }
            var effort = new LabanEffort(a.EffortWeight, 1f - a.EffortTime, 0.62f, 1f - a.EffortFlow);
            FingerSynergyId finger = LabanEffort.SelectFingerSynergy(act, _motion.HasPhysicalControl, DialogueOwnsAttention);
            _motionSynergy.UpdateAutonomousState(act, effort, finger,
                _motion.HasPhysicalControl, _motion.UsesLocomotion, _motion.SeatSupport,
                _motion.MaintainsPosture, _motion.ResponseWeight, Mathf.Min(0.1f, dt));
            _motionSynergy.StepExpression(_expressionController, true);
            PresentM18Face(false, act, Mathf.Min(0.1f, Time.deltaTime));
        }
        catch (Exception ex)
        {
            if (Time.frameCount % 120 == 0) Debug.LogWarning("[Soul] PresentSoulSynergy error: " + ex.Message);
        }
    }

    private void SoulPresentFace()
    {
        if (_expressionController == null || _soulBrain == null) return;
        try
        {
            ReleaseM18Face();
            SoulAffectParam a = _soulBrain.SmoothedAffect;
            bool speaking = _expressionController.IsSpeaking;
            string key = string.IsNullOrEmpty(a.ExpressionKey) ? "neutral" : a.ExpressionKey;
            double now = Time.realtimeSinceStartupAsDouble;

            if (speaking)
            {
                // During speech keep mouth track for syllable visemes; drive brow/eye tracks continuously
                if (now >= _soulNextFaceTrackAt)
                {
                    _soulNextFaceTrackAt = now + 0.9;
                    _expressionController.SetTrackOverride(FuXuanExpressionController.FacialTrack.Brow, key, 1.8f);
                    _expressionController.SetTrackOverride(FuXuanExpressionController.FacialTrack.Eye, key, 1.8f);
                }
            }
            else if (key != _soulLastExprKey)
            {
                _soulLastExprKey = key;
                _expressionController.ClearTrackOverrides();
                _expressionController.PlayExpression(key, 4.0f + 3f * a.EffortTime);
            }
        }
        catch (Exception ex)
        {
            if (Time.frameCount % 120 == 0) Debug.LogWarning("[Soul] SoulPresentFace error: " + ex.Message);
        }
    }

    private void NotifySoulUtterance(string text)
    {
        if (!SoulBridgeEnabled || string.IsNullOrWhiteSpace(text)) return;
        _soulBrain.OnUtterance(text, null);
        _soulNextFaceTrackAt = 0;
    }

    internal void NotifySoulActionHint(string hint)
    {
        if (!SoulBridgeEnabled || string.IsNullOrWhiteSpace(hint)) return;
        // Natural action description -> continuous wish proposal, NEVER PlayAction clip playback
        _soulBrain.SubmitTextWish(hint, 30.0, _soulLastEpoch >= 0 ? _soulLastEpoch : (_screenAttention?.CurrentControl.Epoch ?? 0));
        Debug.Log($"[Soul] received natural action hint as wish (not clip): {hint}");
    }

    // Bridge Soul prompt context into ChatManager BuildSystemPrompt.
    internal string SoulPromptContextBlock()
    {
        if (!SoulBridgeEnabled || _soulBrain == null) return null;
        string p = _soulBrain.BuildPromptBlock(_soulLastStimulus);
        return p + " 当前说话带动作倾向时可以用自然括号描写，你的身体会按连续参数去理解尝试，不会播放固定片段。";
    }

    private void OnSoulProactiveUtterance(string line)
    {
        if (!SoulBridgeEnabled || string.IsNullOrWhiteSpace(line)) return;
        try
        {
            Debug.Log("[Soul] proactive utterance (grounded in ledger): " + line);
            _expressionController?.SpeakText(line, -1f);
            _soulBrain.OnUtterance(line, null);
            var bubble = GetComponent<ChatBubble>();
            if (bubble != null && !"1".Equals(Environment.GetEnvironmentVariable("FU_XUAN_SOUL_SILENT"))) bubble.ShowMessage(line, 6f);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Soul] proactive utterance error: " + ex.Message);
        }
    }

    private void LogWishSelectionIfAny()
    {
        if (_soulBrain == null) return;
        foreach (string wid in _soulBrain.AcceptedWishIds)
        {
            if (_soulLoggedWishes.Contains(wid)) continue;
            _soulLoggedWishes.Add(wid);
            Debug.Log($"[Soul] wish SELECTED by planner for body attempt: {wid}");
        }
    }

    private readonly System.Collections.Generic.HashSet<string> _soulLoggedWishes = new System.Collections.Generic.HashSet<string>();

    private void AppendSoulLlmLog(string jsonLine)
    {
        try
        {
            string dir = Path.GetDirectoryName(_soulLlmLogPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.AppendAllText(_soulLlmLogPath, jsonLine + "\n", new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Soul] llm log write error: " + ex.Message);
        }
    }

    private static string SNum(float v)
        => (double.IsNaN(v) || double.IsInfinity(v) ? 0.0 : v).ToString("0.###", CultureInfo.InvariantCulture);

    partial void SoulProbeAppendExtra(StringBuilder sb)
    {
        if (_soulBrain == null) { sb.Append(",\"soul_on\":false"); return; }
        sb.Append(",\"soul_on\":").Append(SoulBridgeEnabled ? "true" : "false");
        sb.Append(",\"soul_family\":\"").Append(_soulBrain.HasActiveOption ? _soulBrain.ActiveOption.Family.ToString() : "None").Append('"');
        sb.Append(",\"soul_goals_started\":").Append(_soulBrain.TotalGoalsStarted);
        sb.Append(",\"soul_seq_advanced\":").Append(_soulBrain.TotalSequencesAdvanced);
        sb.Append(",\"soul_receipts\":").Append(_soulLedger != null ? _soulLedger.TotalReceipts : 0);
        sb.Append(",\"soul_wm_samples\":").Append(_soulWorldModel != null ? _soulWorldModel.Count : 0);
        sb.Append(",\"soul_energy\":").Append(SNum(_soulBrain.Drives.Energy));
        sb.Append(",\"soul_valence\":").Append(SNum(_soulBrain.Drives.Valence));
        sb.Append(",\"soul_last_outcome\":\"").Append((_soulBrain.LastOutcomeLabel ?? "none").Replace("\"", "")).Append('"');
        sb.Append(",\"soul_can_arm_goal\":").Append(_soulLastCanArmGoal ? "true" : "false");
        sb.Append(",\"open_goals\":").Append(_soulBrain.OpenGoalCount);
        sb.Append(",\"open_closed\":").Append(_soulBrain.ClosedGoalCount);
        sb.Append(",\"open_key\":\"").Append((_soulBrain.ActiveOpenGoalKey ?? "").Replace("\"", "")).Append("\"");
        sb.Append(",\"open_loaded\":").Append(_soulBrain.OpenGoalsLoadedFromDisk ? "true" : "false");
        sb.Append(",\"open_resuming\":").Append(_soulBrain.ActiveIsOpenThreadResume ? "true" : "false");
    }

    partial void SoulExtraInbox(string body)
    {
        string arg = body.StartsWith("soul:", StringComparison.Ordinal) ? body.Substring(5) : body;
        if (arg.StartsWith("soul:", StringComparison.Ordinal)) arg = arg.Substring(5);
        try
        {
            if (arg.Equals("on", StringComparison.OrdinalIgnoreCase)) { SetSoulEnabled(true, "inbox"); return; }
            if (_soulBrain == null) return;
            if (arg.Equals("off", StringComparison.OrdinalIgnoreCase)) { SetSoulEnabled(false, "inbox"); return; }
            if (arg.Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                Debug.Log($"[Soul] status on={SoulBridgeEnabled} family={(_soulBrain.HasActiveOption ? _soulBrain.ActiveOption.Family.ToString() : "None")} goals={_soulBrain.TotalGoalsStarted} seqAdv={_soulBrain.TotalSequencesAdvanced} receipts={_soulLedger.TotalReceipts} wmSamples={_soulWorldModel.Count} walks={_soulWalkRequestsTotal} epoch={_soulLastEpoch} pendingWishes={_soulBrain.PendingWishes.Count}");
                return;
            }
            if (arg.StartsWith("ablate:", StringComparison.OrdinalIgnoreCase))
            {
                string mode = arg.Substring(7).Trim();
                SoulPlannerAblation a = SoulPlannerAblation.None;
                bool scramble = false;
                switch (mode.ToLowerInvariant())
                {
                    case "none": a = SoulPlannerAblation.None; break;
                    case "no_ledger": a = SoulPlannerAblation.NoLedger; break;
                    case "no_wm": a = SoulPlannerAblation.NoWorldModel; break;
                    case "no_multistep": a = SoulPlannerAblation.SingleStepOnly; break;
                    case "impatient": a = SoulPlannerAblation.Impatient; break;
                    case "greedy_impatient": a = SoulPlannerAblation.SingleStepOnly | SoulPlannerAblation.Impatient; break;
                    case "no_speech": a = SoulPlannerAblation.NoSpeechCoupling; break;
                    case "no_open": a = SoulPlannerAblation.NoOpenThread; break;
                    case "shuffle_causal": a = SoulPlannerAblation.None; scramble = true; break;
                    default: break;
                }
                _soulBrain.Ablation = a;
                _soulBrain.ClearActiveForAblationSwitch();
                if (scramble) _soulWorldModel.ScrambleOutcomeLabels(_soulSeed + _soulBrain.TotalGoalsStarted);
                Debug.Log($"[Soul] ablation set to {a} scrambleNow={scramble} wmSamples={_soulWorldModel.Count}");
                return;
            }
            if (arg.StartsWith("wish:", StringComparison.Ordinal))
            {
                string text = arg.Substring(5);
                string id = _soulBrain.SubmitTextWish(text, 40.0, _screenAttention != null ? _screenAttention.CurrentControl.Epoch : 0);
                Debug.Log($"[Soul] wish submitted id={id} text={text}");
                return;
            }
            if (arg.StartsWith("commit:", StringComparison.Ordinal))
            {
                string text = arg.Substring(7);
                string cid = _soulLedger.AddCommitment(text, "user", (int)SoulIntentFamily.QuietPresence, "QuietFlowStay", Time.realtimeSinceStartupAsDouble, 600);
                Debug.Log($"[Soul] commitment stored id={cid} text={text} (verified condition: QuietFlowStay)");
                return;
            }
            if (arg.Equals("scramble", StringComparison.OrdinalIgnoreCase))
            {
                _soulWorldModel.ScrambleOutcomeLabels(_soulSeed + 17);
                Debug.Log("[Soul] world model outcome labels scrambled (causal ablation)");
                return;
            }
            if (arg.Equals("reset_ledger", StringComparison.OrdinalIgnoreCase))
            {
                _soulLedger.Save(_soulLedgerPath); // backup current first
                string bak = _soulLedgerPath + ".bak";
                try { if (File.Exists(_soulLedgerPath)) File.Copy(_soulLedgerPath, bak, true); } catch { }
                _soulBrain.ProactiveUtterance -= OnSoulProactiveUtterance;
                int seed = _soulSeed;
                InitSoulBrainObjects(seed);
                try { if (File.Exists(bak)) File.Delete(bak); } catch { }
                Debug.Log("[Soul] ledger and brain reset to fresh priors");
                return;
            }
            if (arg.Equals("save_open", StringComparison.OrdinalIgnoreCase))
            {
                _soulBrain.PersistOpenGoals();
                Debug.Log($"[Soul] open goals persisted count={_soulBrain.OpenGoalCount}");
                return;
            }
            if (arg.Equals("rebirth", StringComparison.OrdinalIgnoreCase))
            {
                // Simulate tomorrow's restart: save, create fresh ledger from disk, fresh world model, same seed
                _soulLedger.Save(_soulLedgerPath);
                _soulBrain.PersistOpenGoals();
                _soulBrain.ProactiveUtterance -= OnSoulProactiveUtterance;
                bool wasOn = SoulBridgeEnabled;
                SetSoulEnabled(false, "rebirth");
                InitSoulBrainObjects(_soulSeed);
                if (wasOn) SetSoulEnabled(true, "rebirth");
                Debug.Log($"[Soul] rebirth completed ledgerLoaded={_soulLedger.PersistenceLoaded} receipts={_soulLedger.TotalReceipts} habitsPersisted={_soulLedger.TotalReceipts > 0}");
                return;
            }
            if (arg.StartsWith("llm:", StringComparison.Ordinal))
            {
                bool on = arg.Substring(4).Equals("on", StringComparison.OrdinalIgnoreCase);
                _soulLlmEnabled = on;
                if (on && _soulInnerVoice == null) _soulInnerVoice = new SoulInnerVoice();
                Debug.Log($"[Soul] inner voice LLM toggled {_soulLlmEnabled}");
                return;
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Soul] inbox command error: " + ex.Message);
        }
    }
}
#endif
