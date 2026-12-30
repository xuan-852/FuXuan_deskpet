using System;
using System.Collections.Generic;

namespace FuXuanPet.Soul
{
    public sealed class SoulWish
    {
        internal SoulWorkInterest Work { get; set; }
        public string Id;
        public string Text;
        public SoulBodyParam Body;
        public SoulAffectParam Affect;
        public SoulIntentFamily Family;
        public double CreatedSec;
        public double ExpiresSec;
        public long ControlEpoch;
        public bool TargetsCue;
    }

    /// <summary>
    /// Pure-C# executive brain of the soul layer. Zero Unity dependency, zero tool
    /// access, zero animation clips. Drives real continuous body goals and learns
    /// only from measured execution receipts supplied back into Tick().
    /// </summary>
    public sealed partial class SoulBrain
    {
        private readonly SoulPlanner _planner;
        private readonly Random _rng;
        private readonly List<SoulWish> _pendingWishes = new List<SoulWish>();
        private readonly List<SoulReceipt> _auditReceipts = new List<SoulReceipt>();

        private double _lastNow;
        private bool _hasTicked;
        private SoulIntentOption _current;
        private bool _hasCurrent;
        private SoulIntentOption _queuedSecond;
        private bool _hasQueuedSecond;
        private double _stepStartTime;
        private double _lastSpeechGestureRefresh;
        private float _initialArmProgress;
        private float _initialStageOffset;
        private float _peakProgress;
        private float _lastProgress01;
        private double _stallDuration;
        private double _goalSatisfiedTime;
        private double _nonSpeakingSince = -1;
        private double _quietFlowAccumSec;
        private double _lastProactiveSpeechTime = -999;
        private float _ouLift, _ouTilt, _ouSpread;

        public SoulDriveState Drives;
        public SoulLedger Ledger { get; }
        public SoulWorldModel WorldModel { get; }
        public SoulPlannerAblation Ablation;
        public bool FreezeLearning;
        internal bool ObserverOnly { get; set; }
        internal bool SuppressWristProgress { get; set; }
        internal bool RequireVisibleCue { set => _planner.RequireVisibleCue = value; }
        internal Func<float,bool> OpeningAvailable { set => _planner.OpeningAvailable = value; }

        // An embodied expression can finish without a tool, a physical
        // task receipt or a reward. The ledger already holds the evidence.
        internal bool FinishShownDisplay(int goal)
        {
            if (!_hasCurrent || goal <= 0 || TotalGoalsStarted != goal ||
                Ledger.LastShownGoal != goal || !SoulPlanner.SpontaneousDisplay(_current) ||
                _planner.CanPresent(_current)) return false;
            _hasCurrent = false;
            if (_hasQueuedSecond && !_planner.CanPresent(_queuedSecond)) _hasQueuedSecond = false;
            return true;
        }
        public long CurrentEpoch { get; private set; }
        public string LastDecisionExplanation { get; private set; } = "init";
        public string LastOutcomeLabel { get; private set; } = "none";
        public int TotalGoalsStarted { get; private set; }
        public int TotalSequencesAdvanced { get; private set; }
        public SoulIntentOption ActiveOption => _current;
        public bool HasActiveOption => _hasCurrent;
        public double CurrentStepElapsed { get; private set; }
        public IList<SoulReceipt> AuditReceipts => _auditReceipts;
        public IList<SoulWish> PendingWishes => _pendingWishes;
        public HashSet<string> AcceptedWishIds { get; } = new HashSet<string>();

        public SoulBodyParam SmoothedBody;
        public SoulAffectParam SmoothedAffect;
        public bool SmoothedInitialized { get; private set; }

        public event Action<string> ProactiveUtterance;

        public SoulBrain(int seed, SoulLedger ledger = null, SoulWorldModel worldModel = null,
            double bodyHeightMetres = 1.47)
        {
            _rng = new Random(seed);
            Ledger = ledger ?? new SoulLedger();
            WorldModel = worldModel ?? new SoulWorldModel();
            _planner = new SoulPlanner(bodyHeightMetres);
            Drives = SoulDriveState.Baseline();
            SmoothedAffect = SoulAffectParam.Calm();
            InitOpenGoals();
        }

        public void ClearActiveForAblationSwitch()
        {
            _hasCurrent = false;
            _hasQueuedSecond = false;
            _pendingWishes.Clear();
            AcceptedWishIds.Clear();
            SmoothedInitialized = false;
            // Reset smoothing immediately on mode toggle
            SmoothedBody = default;
        }

        public void OnUtterance(string text, string actionHint = null)
        {
            var profile = SoulSpeechSemantics.Analyze(text, actionHint);
            _speechProfile = profile;
            _speechProfileValid = true;
            // Instant inner-state modulation from semantics (System 1, no LLM roundtrip)
            Drives.Valence = SoulMath.Clamp(Drives.Valence * 0.65f + profile.Valence * 0.5f, -1f, 1f);
            Drives.Arousal = SoulMath.Clamp01(Drives.Arousal * 0.65f + profile.Arousal * 0.45f);
            Drives.Warmth = SoulMath.Clamp01(Drives.Warmth * 0.8f + profile.Warmth * 0.3f);
            Drives.Tension = SoulMath.Clamp01(Drives.Tension * 0.75f + profile.Tension * 0.4f);
            // Also propose a small expressive gesture via real wish pool so words move body promptly
            SoulBodyParam ub = new SoulBodyParam { Side = 1, Reach = profile.ReachMean, Lift = profile.LiftMean, Spread = profile.SpreadMean, Pair = profile.PairMean, Incline = profile.InclineMean, Bend = profile.BendMean, Depth = 0.12f }.Sanitize();
            SubmitWish(ub, AffectFromProfile(profile), SoulIntentFamily.ExpressAffect, text ?? "utterance", 18.0, CurrentEpoch, SoulSuccessKind.HoldAttitude);
        }

        private SoulSpeechSemantics.TextProfile _speechProfile;
        private bool _speechProfileValid;

        // Parses continuous wish fields (e.g. from local Ollama JSON) without trusting them blindly.
        public string SubmitWish(SoulBodyParam body, SoulAffectParam affect, SoulIntentFamily family,
            string text, double ttlSec, long epoch, SoulSuccessKind successKind, bool targetsCue = false)
        {
            string id = "w" + (_wishSeq++).ToString(System.Globalization.CultureInfo.InvariantCulture);
            _pendingWishes.Add(new SoulWish
            {
                Id = id, Text = text ?? "", Body = body.Sanitize(), Affect = affect.Sanitize(),
                Family = family, CreatedSec = _lastNow, ExpiresSec = _lastNow + Math.Max(2.0, ttlSec),
                ControlEpoch = epoch, TargetsCue = targetsCue
            });
            while (_pendingWishes.Count > 8) _pendingWishes.RemoveAt(0);
            return id;
        }

        public string SubmitTextWish(string text, double ttlSec, long epoch)
        {
            var p = SoulSpeechSemantics.Analyze(text, text);
            SoulIntentFamily fam = p.ReachMean > 0.4f ? SoulIntentFamily.InvestigateReach : SoulIntentFamily.ExpressAffect;
            SoulSuccessKind sk = fam == SoulIntentFamily.InvestigateReach ? SoulSuccessKind.WristReach : SoulSuccessKind.HoldAttitude;
            SoulBodyParam body = new SoulBodyParam
            {
                Side = 1, Reach = p.ReachMean, Lift = p.LiftMean, Spread = p.SpreadMean,
                Pair = p.PairMean, Incline = p.InclineMean, Bend = p.BendMean, Depth = 0.12f
            }.Sanitize();
            var aff = AffectFromProfile(p);
            return SubmitWish(body, aff, fam, text, ttlSec, epoch, sk);
        }

        private int _wishSeq;

        private static SoulAffectParam AffectFromProfile(SoulSpeechSemantics.TextProfile p)
        {
            var a = SoulAffectParam.Calm();
            a.ExpressionKey = p.ExpressionKey;
            a.HeadTiltRollDeg = p.HeadTilt * 8f;
            a.HeadNodDeg = p.HeadNod * 6f;
            a.LeanForwardDeg = p.LeanForward * 7f;
            a.Openness = p.Openness;
            a.EffortTime = SoulMath.Clamp01(0.25f + p.Arousal * 0.5f);
            a.EffortWeight = SoulMath.Clamp01(0.25f + p.Tension * 0.4f);
            a.EffortFlow = SoulMath.Clamp01(0.65f - p.Tension * 0.3f);
            a.GazeX = SoulMath.Clamp(p.HeadTilt * 0.25f, -0.7f, 0.7f);
            return a.Sanitize();
        }

        private double _lastKnownTime;

        public void Tick(SoulStimulus s)
        {
            if (_hasTicked && s.ControlEpoch < CurrentEpoch) return;
            double now = s.TimeSec;
            double dt = !_hasTicked ? 0.02 : Math.Max(0.0, Math.Min(0.5, now - _lastNow));
            _hasTicked = true;
            _lastNow = now;
            _lastKnownTime = now;
            Ledger.EnsureSessionReanchored(now);
            bool pauseWork = false;
            TickOpenGoalsPre(s, now, ref pauseWork);

            // Expire wishes on TTL or epoch mismatch (stale LLM/user turn responses silently discarded)
            for (int i = _pendingWishes.Count - 1; i >= 0; i--)
            {
                var w = _pendingWishes[i];
                if (w.ExpiresSec <= now || w.ControlEpoch != s.ControlEpoch ||
                    (w.Work != null && !WorkValid(w.Work, now)))
                    _pendingWishes.RemoveAt(i);
            }
            if (CurrentEpoch != s.ControlEpoch) _hasQueuedSecond = false;
            if (CurrentEpoch != s.ControlEpoch || s.VisualId == 0) _lastViewOffer = 0;
            CurrentEpoch = s.ControlEpoch;

            // Safety / hard authority preemption: immediate local release (<1 tick, never waits for LLM)
            bool hardVeto = pauseWork || !s.ControlAvailable || !s.SpaceValid || !s.OnGround || s.Dragging || s.Paused ||
                            s.MotionLocked || s.HardInterrupt || s.ScreenOwnsPose;
            if (hardVeto)
            {
                if (_hasCurrent)
                {
                    EmitTerminalReceipt(s, SoulOutcomeKind.InterruptedByUser, Math.Max(0f, _lastProgress01),
                        "hard_preempt", now);
                }
                _hasCurrent = false; _hasQueuedSecond = false;
                _nonSpeakingSince = -1;
                UpdateDrivesIdle(s, dt, interrupted: true);
                return;
            }

            if (_planner.RequireVisibleCue && _hasCurrent && _current.TargetsCue &&
                (s.NoveltyCue <= .02f || s.VisualId != _attemptContext.VisualId))
            {
                EmitTerminalReceipt(s, SoulOutcomeKind.Superseded, 0f, "lost_cue", now);
                _hasCurrent = _hasQueuedSecond = false;
            }

            // Worker safety decline is an environmental verdict (not model self-report)
            if (s.M17Declined && _hasCurrent && _current.Body.Reach > 0)
            {
                EmitTerminalReceipt(s, SoulOutcomeKind.SafetyVeto, Math.Max(0f, _lastProgress01),
                    "m17_declined", now);
                _hasCurrent = false; _hasQueuedSecond = false;
            }

            UpdateDrivesIdle(s, dt, interrupted: false);

            CurrentStepElapsed = _hasCurrent ? now - _stepStartTime : 0.0;

            // Speech-bound lifecycle: stay expressive until speech actually finishes
            if (_hasCurrent && _current.SuccessKind == SoulSuccessKind.SpeechBound)
            {
                if (!s.UserSpeaking)
                {
                    if (_nonSpeakingSince < 0) _nonSpeakingSince = now;
                    double nonSpeakDur = now - _nonSpeakingSince;
                    if (nonSpeakDur > 0.65)
                    {
                        EmitTerminalReceipt(s, SoulOutcomeKind.Completed, Math.Max(0.4f, _lastProgress01),
                            "speech_finished", now);
                        _hasCurrent = false; _hasQueuedSecond = false;
                    }
                }
                else
                {
                    _nonSpeakingSince = -1;
                    // Refresh gesture target at clause-ish rhythm (~2.4-3.4s, modulated by text/arousal) while speaking
                    double refreshEvery = 3.2 - 0.9 * _speechArousal(s);
                    if (now - _lastSpeechGestureRefresh > refreshEvery)
                    {
                        var prof = GetSpeechProfile(s);
                        SoulIntentOption fresh = SoulSpeechSemantics.SampleSpeechCandidate(prof, Drives, _rng, "speech_clause_refresh");
                        // Preserve family but update target parameters/affect continuously
                        _current.Body = fresh.Body;
                        _current.Affect = fresh.Affect;
                        _lastSpeechGestureRefresh = now;
                    }
                }
            }
            else
            {
                _nonSpeakingSince = -1;
            }

            // Monitor measured progress & stall for active non-speech step
            bool stepEnded = false;
            SoulOutcomeKind endKind = SoulOutcomeKind.Completed;
            string endReason = "horizon";
            float endProgress = 0f;

            if (_hasCurrent && _current.SuccessKind != SoulSuccessKind.SpeechBound)
            {
                float p01 = MeasureProgress01(s, _current);
                _lastProgress01 = p01;
                if (p01 > _peakProgress + 0.03f)
                {
                    _peakProgress = p01;
                    _stallDuration = 0;
                }
                else
                {
                    _stallDuration += dt;
                }

                double minCommit = (Ablation & SoulPlannerAblation.Impatient) != 0 ? 0.7 : Math.Min(2.8, _current.ExpectedDuration * 0.42);
                double horizon = (Ablation & SoulPlannerAblation.Impatient) != 0
                    ? Math.Min(2.8, _current.ExpectedDuration * 0.5) : _current.ExpectedDuration;

                if ((_current.Work == null || WorkProgress == null) &&
                    _current.SuccessKind == SoulSuccessKind.WristReach && p01 >= 0.95f && CurrentStepElapsed > 1.2)
                {
                    _goalSatisfiedTime += dt;
                    if (_goalSatisfiedTime > 0.3)
                    { stepEnded = true; endKind = SoulOutcomeKind.Completed; endProgress = Math.Max(0.8f, _peakProgress); endReason = "measured_wrist_goal"; }
                }
                else _goalSatisfiedTime = 0;

                if (!stepEnded && _current.SuccessKind == SoulSuccessKind.RelocateStage)
                {
                    double moved = s.StageOffsetHeights - _initialStageOffset;
                    double dirProg = _current.TargetStageDelta != 0 ? moved / _current.TargetStageDelta : 1.0;
                    if (dirProg >= 0.78 && (s.BodySpeed < 0.14f || s.M17Operation == "hold") && CurrentStepElapsed > 1.2)
                    { stepEnded = true; endKind = SoulOutcomeKind.Completed; endProgress = (float)Math.Min(1.0, Math.Max(0.6, dirProg)); endReason = "measured_stage_arrival"; }
                }

                if (!stepEnded && _current.SuccessKind == SoulSuccessKind.OrientGaze)
                {
                    float gp = p01;
                    if (gp > _peakProgress) _peakProgress = gp;
                    _lastProgress01 = gp;
                    if ((s.VisualId > 0 ? gp >= 1f : gp > 0.65f) &&
                        CurrentStepElapsed > 1.4 && now - _stepStartTime > 1.4)
                    {
                        // Hold gaze success for a comfortable dwell rather than instant switch
                        if (CurrentStepElapsed > Math.Min(_current.ExpectedDuration, 2.6))
                        { stepEnded = true; endKind = SoulOutcomeKind.Completed; endProgress = gp; endReason = "gaze_dwell_done"; }
                    }
                }

                double stallLimit = (Ablation & SoulPlannerAblation.Impatient) != 0 ? 0.75 :
                    (3.0 + 1.6 * WorldModel.Predict(s, _current, Drives.Energy).Uncertainty);
                if (!stepEnded && CurrentStepElapsed >= minCommit && _stallDuration >= stallLimit && _peakProgress < 0.5f)
                {
                    stepEnded = true;
                    endKind = _peakProgress < 0.15f ? SoulOutcomeKind.Blocked : SoulOutcomeKind.Stalled;
                    endProgress = _peakProgress;
                    endReason = "calibrated_stall";
                }
                if (!stepEnded && CurrentStepElapsed >= horizon)
                {
                    stepEnded = true;
                    float pk = _current.SuccessKind == SoulSuccessKind.WristReach ? _peakProgress : Math.Max(p01, _peakProgress * 0.8f);
                    endProgress = pk;
                    endKind = pk >= 0.68f ? SoulOutcomeKind.Completed : (pk >= 0.25f ? SoulOutcomeKind.PartialProgress : SoulOutcomeKind.Stalled);
                    endReason = "horizon_reached";
                }
            }

            if (stepEnded)
            {
                EmitTerminalReceipt(s, endKind, endProgress, endReason, now);
                AdvanceOrReplan(s, now);
            }
            else if (_hasCurrent)
            {
                // Periodic competition between current commitment and newly emerging desires
                double replanEvery = _current.Family == SoulIntentFamily.QuietPresence ? 4.2 : 3.4;
                // A new, measured viewing opportunity may enter the normal
                // competition before an attitude expires. A forecast grants
                // neither the body nor any success credit.
                bool freshView = s.VisualId > 0 && s.VisualId != _lastViewOffer &&
                    s.VisualGain > 0 && _current.SuccessKind == SoulSuccessKind.HoldAttitude;
                if (freshView) _lastViewOffer = s.VisualId;
                if (freshView || CurrentStepElapsed >= Math.Min(_current.ExpectedDuration * 0.55, replanEvery))
                    TryReplan(s, now, forceNew: false);
            }
            else
            {
                AdvanceOrReplan(s, now);
            }

            SmoothTowardCurrent(s, dt);
            MaybeProposeProactiveSpeech(s, now);
        }

        private float _speechArousal(SoulStimulus s)
        {
            return _speechProfileValid ? _speechProfile.Arousal : 0.3f;
        }

        private SoulSpeechSemantics.TextProfile GetSpeechProfile(SoulStimulus s)
        {
            if (!_speechProfileValid)
            {
                _speechProfile = SoulSpeechSemantics.Analyze(null, null);
                _speechProfile.Valence = Drives.Valence; _speechProfile.Arousal = Drives.Arousal;
                _speechProfile.Warmth = Drives.Warmth;
                _speechProfileValid = true;
            }
            return _speechProfile;
        }

        private void AdvanceOrReplan(SoulStimulus s, double now)
        {
            // Follow planned second step only if preconditions verified by real state and sequence still competitive
            if (_hasQueuedSecond)
            {
                SoulIntentOption next = _queuedSecond;
                bool spatialArrived = _current.Family != SoulIntentFamily.Reposition ||
                    Math.Abs(s.StageOffsetHeights - _initialStageOffset - _current.TargetStageDelta) < 0.28f;
                bool precondOk = s.ControlAvailable && s.SpaceValid && s.OnGround && spatialArrived &&
                                 (next.Family != SoulIntentFamily.InvestigateReach || !s.M17Declined) &&
                                 (!next.TargetsCue || (s.VisualId == _attemptContext.VisualId &&
                                     (!_planner.RequireVisibleCue || s.NoveltyCue > .02f) &&
                                     Math.Abs(s.CueOffsetHeights) < 0.62f)) &&
                                 (next.Family != SoulIntentFamily.SpeechEmbodied || s.UserSpeaking);

                CheckQueuedThread(next, s, now, ref precondOk);
                precondOk &= _planner.CanPresent(next);
                if (precondOk)
                {
                    _hasQueuedSecond = false;
                    StartOption(s, next, now, true);
                    TotalSequencesAdvanced++;
                    return;
                }
                _hasQueuedSecond = false;
            }
            StartFreshSequence(s, now);
        }

        private void StartFreshSequence(SoulStimulus s, double now)
        {
            string bucket = Drives.ContextBucket(s.UserFlow > 0.45f, s.HourOfDay);
            var wishes = BuildWishCandidates(s, now);
            AppendOpenThreadCandidates(wishes, s, now);
            var proposal = _planner.Propose(s, Drives, bucket, Ledger, WorldModel, Ablation,
                wishes, GetSpeechProfile(s), _current, false, 0, _rng);
            LastDecisionExplanation = proposal.Explanation;
            SoulIntentOption chosen = proposal.First;
            if (chosen.Family == SoulIntentFamily.SpeechEmbodied && !s.UserSpeaking && !s.UserEngaged)
            {
                // Guard against speech family lingering when nobody is speaking
                foreach (var alt in wishes) { chosen = alt; break; }
                if (chosen.Family == SoulIntentFamily.SpeechEmbodied)
                {
                    chosen = new SoulIntentOption
                    {
                        Family = SoulIntentFamily.QuietPresence, Body = default,
                        Affect = SoulAffectParam.Calm(), SuccessKind = SoulSuccessKind.HoldAttitude,
                        ExpectedDuration = 8f, ReasonTag = "safe_quiet"
                    };
                }
            }
            StartOption(s, chosen, now, false);
            _hasQueuedSecond = _hasCurrent && _current.Work == null && proposal.Second.Work == null &&
                proposal.HasSecondStep && proposal.SequenceValue > proposal.ContinueValue + 0.02;
            _queuedSecond = _hasQueuedSecond ? proposal.Second : default;
        }

        private void TryReplan(SoulStimulus s, double now, bool forceNew)
        {
            string bucket = Drives.ContextBucket(s.UserFlow > 0.45f, s.HourOfDay);
            var wishes = BuildWishCandidates(s, now);
            AppendOpenThreadCandidates(wishes, s, now);
            var proposal = _planner.Propose(s, Drives, bucket, Ledger, WorldModel, Ablation,
                wishes, GetSpeechProfile(s), _current, _hasCurrent, CurrentStepElapsed, _rng);
            LastDecisionExplanation = proposal.Explanation;
            if (!forceNew && proposal.SequenceValue <= proposal.ContinueValue + 0.08)
                return;
            // Do not thrash away from SpeechBound while user speaking unless new sequence clearly better
            if (_current.Family == SoulIntentFamily.SpeechEmbodied && s.UserSpeaking &&
                proposal.First.Family != SoulIntentFamily.SpeechEmbodied)
                return;

            if (_hasCurrent)
                EmitTerminalReceipt(s, SoulOutcomeKind.Superseded, Math.Max(0f, _lastProgress01), "replan_switch", now);
            StartOption(s, proposal.First, now, false);
            _hasQueuedSecond = _hasCurrent && _current.Work == null && proposal.Second.Work == null &&
                proposal.HasSecondStep;
            _queuedSecond = _hasQueuedSecond ? proposal.Second : default;
        }

        // A world lookup is mandatory for work-bound options, never inferred from a pose.
        public Func<string, int, string, string, bool> CanRecallWork { get; set; }
        // Fresh authority gates selection separately from the lifetime of the unresolved goal.
        internal Func<long, bool> WorkAuthorized { get; set; }
        internal Func<SoulWorkInterest, float> WorkProgress { get; set; }
        internal void TraceWorkScores() { _planner.TraceWork = true; _planner.WorkScores = null; }
        internal string WorkScores => _planner.WorkScores;

        bool WorkValid(SoulWorkInterest work, double now) =>
            now < work.Until && CanRecallWork != null &&
            CanRecallWork(work.Role, work.CharacterEpoch, work.EventId, work.Receipt);

        bool WorkIdle(SoulStimulus s) =>
#if UNITY_EDITOR || FX_DAILY
            OpenGoals != null && !OpenGoals.Occluded &&
#endif
            (Ablation & SoulPlannerAblation.NoOpenThread) == 0 &&
            s.ControlAvailable && s.OnGround && s.SpaceValid && !s.HardInterrupt && !s.Paused &&
            !s.Dragging && !s.ScreenOwnsPose && !s.MotionLocked && !s.M17Declined &&
            !s.UserEngaged && !s.UserSpeaking && s.UserFlow <= 0.45f &&
            (WorkAuthorized == null || WorkAuthorized(s.ControlEpoch));

        bool WorkAvailable(SoulWorkInterest work, SoulStimulus s) =>
            WorkIdle(s) && WorkValid(work, s.TimeSec);

        private List<SoulIntentOption> BuildWishCandidates(SoulStimulus s, double now)
        {
            var list = new List<SoulIntentOption>();
            foreach (var w in _pendingWishes)
            {
                if (w.Work != null && !WorkAvailable(w.Work, s)) continue;
                // Sample slight continuous variation around wish parameters so repeated wishes never replay identical trajectories
                var body = new SoulBodyParam
                {
                    Side = w.Body.Side,
                    Reach = w.Body.Reach > 0 ? w.Body.Reach + (float)(_rng.NextDouble() - 0.5) * 0.1f : 0f,
                    Lift = w.Body.Lift + (float)(_rng.NextDouble() - 0.5) * 0.1f,
                    Spread = w.Body.Spread + (float)(_rng.NextDouble() - 0.5) * 0.08f,
                    Pair = w.Body.Pair, Offset = w.Body.Offset, Depth = w.Body.Depth,
                    Bend = w.Body.Bend, Incline = w.Body.Incline, Brace = w.Body.Brace
                }.Sanitize();
                var opt = new SoulIntentOption
                {
                    Family = w.Family, Body = body, Affect = w.Affect,
                    SuccessKind = w.Family == SoulIntentFamily.InvestigateReach ? SoulSuccessKind.WristReach : SoulSuccessKind.HoldAttitude,
                    TargetWristProgress = 0.14f + 0.22f * body.Reach,
                    ExpectedDuration = 5.5f,
                    Work = w.Work,
                    FromLlmWish = w.Work == null,
                    TargetsCue = w.TargetsCue,
                    ReasonTag = "wish:" + w.Id
                };
                list.Add(opt);
            }
            return list;
        }

        private void StartOption(SoulStimulus s, SoulIntentOption opt, double now, bool fromSequence)
        {
            if (opt.Work != null && !WorkAvailable(opt.Work, s))
            {
                _hasCurrent = _hasQueuedSecond = false;
                return;
            }
            opt.Body = opt.Body.Sanitize();
            opt.Affect = opt.Affect.Sanitize();
            _current = opt;
            _hasCurrent = true;
            _stepStartTime = now;
            _attemptContext = s;
            _energyAtAttempt = Drives.Energy;
            CurrentStepElapsed = 0;
            _initialArmProgress = opt.Body.Side > 0 ? Math.Max(0f, s.LeftWristProgress) : Math.Max(0f, s.RightWristProgress);
            _initialStageOffset = s.StageOffsetHeights;
            _peakProgress = 0f; _lastProgress01 = 0f; _stallDuration = 0; _goalSatisfiedTime = 0;
            _lastSpeechGestureRefresh = now;
            OnOpenGoalStart(s, opt, now);
            if (!_hasCurrent) return;
            TotalGoalsStarted++;
            if (!string.IsNullOrEmpty(opt.ReasonTag) && opt.ReasonTag.StartsWith("wish:"))
            {
                string wid = opt.ReasonTag.Substring(5);
                AcceptedWishIds.Add(wid);
                for (int i = _pendingWishes.Count - 1; i >= 0; i--)
                    if (_pendingWishes[i].Id == wid) _pendingWishes.RemoveAt(i);
            }
        }

        private float MeasureProgress01(SoulStimulus s, SoulIntentOption opt)
        {
            if (opt.Work != null && WorkProgress != null)
                return SoulMath.Clamp01(WorkProgress(opt.Work));
            switch (opt.SuccessKind)
            {
                case SoulSuccessKind.WristReach:
                {
                    float arm = opt.Body.Side > 0 ? s.LeftWristProgress : s.RightWristProgress;
                    if (SuppressWristProgress || (_planner.RequireVisibleCue && arm < 0)) return 0;
                    if (arm < 0) arm = s.LeftWristProgress >= s.RightWristProgress ? s.LeftWristProgress : s.RightWristProgress;
                    float gain = Math.Max(0f, arm - _initialArmProgress);
                    return SoulMath.Clamp01(gain / Math.Max(0.08f, opt.TargetWristProgress));
                }
                case SoulSuccessKind.RelocateStage:
                {
                    float moved = s.StageOffsetHeights - _initialStageOffset;
                    if (Math.Abs(opt.TargetStageDelta) < 1e-4f) return 1f;
                    return SoulMath.Clamp01(moved / opt.TargetStageDelta);
                }
                case SoulSuccessKind.OrientGaze:
                {
                    // For a measured scene the eyes alone are not a gaze
                    // receipt. Turning the whole body can leave both eyes
                    // centred while the visible landmark is perfectly held.
                    if (s.VisualId > 0)
                        return s.VisualId == _attemptContext.VisualId ? SoulMath.Clamp01(s.VisualDwell / 1.4f) : 0;
                    double dx = s.MeasuredGazeX - opt.Affect.GazeX, dy = s.MeasuredGazeY - opt.Affect.GazeY;
                    return SoulMath.Clamp01(1f - (float)Math.Sqrt(dx * dx + dy * dy) / 1.2f);
                }
                case SoulSuccessKind.HoldAttitude:
                {
                    // Homeostasis families genuinely make progress as tension drops / energy recovers over real time
                    float t = SoulMath.Clamp01((float)(CurrentStepElapsed / Math.Max(2.0, opt.ExpectedDuration)));
                    return SoulMath.Clamp01(0.35f + 0.65f * t);
                }
                default:
                    return 0.5f;
            }
        }

        partial void CheckQueuedThread(SoulIntentOption next, SoulStimulus s, double now, ref bool allowed);
        partial void InitOpenGoals();
        partial void TickOpenGoalsPre(SoulStimulus s, double now, ref bool pauseWork);
        partial void AppendOpenThreadCandidates(List<SoulIntentOption> target, SoulStimulus s, double now);
        partial void OnOpenGoalStart(SoulStimulus s, SoulIntentOption opt, double now);
        partial void OnOpenGoalTerminal(SoulStimulus s, SoulOutcomeKind kind, string reason, double now);

        private void EmitTerminalReceipt(SoulStimulus s, SoulOutcomeKind kind, float progress, string reason, double now)
        {
            // Observer options can expire, but the actor did not execute them.
            // Do not reward the observer, penalize it or update its habit ledger.
            if (ObserverOnly) return;
            OnOpenGoalTerminal(s, kind, reason, now);
            string bucket = Drives.ContextBucket(s.UserFlow > 0.45f, s.HourOfDay);
            var r = new SoulReceipt
            {
                Family = _current.Family, Outcome = kind,
                Progress = SoulMath.Clamp01(progress),
                EnergyCost = SoulMath.Clamp01(0.05f + 0.35f * _current.Body.Reach + 0.2f * Math.Abs(_current.TargetStageDelta) + (float)CurrentStepElapsed * 0.01f),
                DurationSec = (float)Math.Max(0.05, now - _stepStartTime),
                TimeSec = now, Reason = reason, BodyAtEnd = _current.Body,
                ContextBucket = bucket
            };
            LastOutcomeLabel = kind.ToString() + ":" + _current.Family.ToString();
            _auditReceipts.Add(r);
            while (_auditReceipts.Count > 64) _auditReceipts.RemoveAt(0);

            Ledger.RecordReceipt(r, _current);
            if (!FreezeLearning && (Ablation & SoulPlannerAblation.NoWorldModel) == 0)
            {
                // Learn causal model from real body outcome, not from self-declaration
                WorldModel.Learn(_attemptContext, _current, _energyAtAttempt, r, now);
            }

            // Affective consequence of real outcome
            switch (kind)
            {
                case SoulOutcomeKind.Completed: Drives.Valence = SoulMath.Clamp(Drives.Valence + 0.06f, -1f, 1f); Drives.Tension = SoulMath.Clamp01(Drives.Tension - 0.04f); break;
                case SoulOutcomeKind.Stalled: Drives.Tension = SoulMath.Clamp01(Drives.Tension + 0.05f); break;
                case SoulOutcomeKind.Blocked: case SoulOutcomeKind.SafetyVeto: Drives.Tension = SoulMath.Clamp01(Drives.Tension + 0.09f); Drives.Valence = SoulMath.Clamp(Drives.Valence - 0.04f, -1f, 1f); break;
            }
            Drives.ClampAll();
        }

        private SoulStimulus _attemptContext;
        private int _lastViewOffer;
        private float _energyAtAttempt;

        public void CaptureAttemptContext(SoulStimulus s, SoulIntentOption opt)
        {
            // Called implicitly when starting options through Tick context
        }

        private void UpdateDrivesIdle(SoulStimulus s, double dt, bool interrupted)
        {
            float flow = SoulMath.Clamp01(s.UserFlow);
            float night = (s.HourOfDay >= 22 || s.HourOfDay < 7) ? 1f : 0f;
            bool resting = _hasCurrent && (_current.Family == SoulIntentFamily.QuietPresence || _current.Family == SoulIntentFamily.RestSettle);

            float absTarget = 0.36f + 0.5f * flow;
            float curTarget = 0.32f + 0.4f * (1 - flow) + 0.18f * s.NoveltyCue;
            float socTarget = s.UserEngaged || s.UserSpeaking ? 0.62f : (0.42f + 0.25f * (1 - flow) - 0.15f * flow);
            float restTarget = 0.22f + 0.2f * night + (resting ? -0.05f : 0.12f);

            Drives.Absorption = Drift(Drives.Absorption, absTarget, dt, 95.0);
            Drives.Curiosity = Drift(Drives.Curiosity, curTarget, dt, 120.0);
            Drives.Social = Drift(Drives.Social, socTarget, dt, 140.0);
            Drives.RestNeed = Drift(Drives.RestNeed, restTarget, dt, 110.0);
            Drives.Energy = Drift(Drives.Energy, resting ? 0.85f : 0.78f, dt, resting ? 90.0 : 220.0);
            if (interrupted) Drives.Tension = SoulMath.Clamp01(Drives.Tension + (float)dt * 0.08f);
            Drives.Tension = Drift(Drives.Tension, s.UserFlow > 0.6f ? 0.16f : 0.12f, dt, 28.0);
            Drives.Arousal = Drift(Drives.Arousal, 0.28f + 0.2f * s.NoveltyCue + (s.UserSpeaking ? 0.15f : 0f), dt, 24.0);
            Drives.ClampAll();

            // Track verified quiet-company commitment ("陪你安静专注")
            if (flow > 0.45f && _hasCurrent && _current.Family == SoulIntentFamily.QuietPresence)
                _quietFlowAccumSec += dt;
            else
                _quietFlowAccumSec = Math.Max(0, _quietFlowAccumSec - dt * 0.5);

            bool fulfilledNow = _quietFlowAccumSec >= 28.0;
            string ftext;
            Ledger.ExpireAndProgressCommitments(s.TimeSec, fulfilledNow, "QuietFlowStay", "", out ftext);
            if (fulfilledNow) _quietFlowAccumSec = 0;

        }

        private static float Drift(float v, float target, double dt, double tau)
            => v + (target - v) * (float)(1.0 - Math.Exp(-dt / tau));

        private void SmoothTowardCurrent(SoulStimulus s, double dt)
        {
            SoulBodyParam targetBody = _hasCurrent ? _current.Body : default;
            SoulAffectParam targetAffect = _hasCurrent ? _current.Affect : SoulAffectParam.Calm();
            if (!_hasCurrent || (Ablation & SoulPlannerAblation.NoSpeechCoupling) != 0 && targetAffect.ExpressionKey == null)
                targetAffect.ExpressionKey = "neutral";

            if (!SmoothedInitialized)
            {
                SmoothedBody = targetBody;
                SmoothedAffect = targetAffect;
                SmoothedInitialized = true;
                return;
            }

            float tempo = _hasCurrent ? (0.25f + 0.75f * targetAffect.EffortTime) : 0.4f;
            float rate = 2.2f + 3.5f * tempo;
            float alpha = 1f - (float)Math.Exp(-dt * rate);
            float affAlpha = 1f - (float)Math.Exp(-dt * 4.2f);

            SoulBodyParam next = SoulBodyParam.Interpolate(SmoothedBody, targetBody, alpha);
            // Bounded non-periodic physiological tone drift (Ornstein-Uhlenbeck) — tiny amplitude, never a script
            float ouScale = _hasCurrent ? (0.6f + 0.6f * Drives.Arousal) * (1f - 0.4f * targetAffect.EffortFlow * 0f) : 0.5f;
            _ouLift = _ouLift * (float)Math.Exp(-dt * 0.9) + (float)(NextGaussian() * 0.022 * ouScale * Math.Sqrt(Math.Max(0.001, dt)));
            _ouTilt = _ouTilt * (float)Math.Exp(-dt * 1.1) + (float)(NextGaussian() * 1.4 * ouScale * Math.Sqrt(Math.Max(0.001, dt)));
            _ouSpread = _ouSpread * (float)Math.Exp(-dt * 1.0) + (float)(NextGaussian() * 0.018 * ouScale * Math.Sqrt(Math.Max(0.001, dt)));
            _ouLift = SoulMath.Clamp(_ouLift, -0.035f, 0.035f);
            _ouTilt = SoulMath.Clamp(_ouTilt, -1.8f, 1.8f);
            _ouSpread = SoulMath.Clamp(_ouSpread, -0.03f, 0.03f);

            if (next.Reach >= SoulBodyParam.MinActiveReach)
            {
                next.Lift += _ouLift; next.Spread += _ouSpread;
                next = next.Sanitize();
            }
            targetAffect.HeadTiltRollDeg += _ouTilt;
            SmoothedBody = next;
            SmoothedAffect = SoulAffectParam.Lerp(SmoothedAffect, targetAffect.Sanitize(), affAlpha);
        }

        private double NextGaussian()
        {
            double u1 = 1.0 - _rng.NextDouble(), u2 = _rng.NextDouble();
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        }

        private void MaybeProposeProactiveSpeech(SoulStimulus s, double now)
        {
            if (ProactiveUtterance == null || s.UserSpeaking || s.UserEngaged || s.UserFlow > 0.55f) return;
            if (now - _lastProactiveSpeechTime < 75.0) return;
            if (!_hasCurrent || _current.Family != SoulIntentFamily.ShareWonder) return;
            if (CurrentStepElapsed < 1.2) return;
            _lastProactiveSpeechTime = now;

            // Grounded in actual ledger episodes / real current state, never invented events
            string line;
            if (Ledger.Episodes.Count > 0)
            {
                var ep = Ledger.Episodes[Ledger.Episodes.Count - 1];
                if (ep.Outcome == "InterruptedByUser" || ep.Outcome == "Blocked" || ep.Outcome == "Stalled")
                    line = "方才" + ep.Summary + "……我就先缓缓啦。";
                else
                    line = "刚才我还" + ShortenSummary(ep.Summary) + "，这会儿在想要不要再试一次。";
            }
            else
            {
                line = s.NoveltyCue > 0.2f ? "嗯？刚才好像有动静，让我多看两眼。" : "这会儿安安静静的，我就守在这儿陪你呀。";
            }
            ProactiveUtterance(line);
        }

        private static string ShortenSummary(string s)
        {
            if (string.IsNullOrEmpty(s)) return "在这边待着";
            return s.Length > 14 ? s.Substring(0, 14) : s;
        }

        public string BuildPromptBlock(SoulStimulus s)
        {
            string fam = _hasCurrent ? _current.Family.ToString() : "None";
            return Ledger.BuildPromptContext(Drives, _hasCurrent ? _current.Family : SoulIntentFamily.QuietPresence, _hasCurrent, WorldModel.Count, s.TimeSec) + " 当前意图标签:" + fam;
        }
    }
}
