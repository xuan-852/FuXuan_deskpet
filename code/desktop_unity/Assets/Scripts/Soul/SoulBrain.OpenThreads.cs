#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using FuXuanPet.Core.M4;

namespace FuXuanPet.Soul
{
    [DataContract]
    public sealed class SoulOpenGoalTemplate
    {
        [DataMember] public string Key;
        [DataMember] public int Family;
        [DataMember] public int SuccessKind;
        [DataMember] public int Side;
        [DataMember] public float Reach, Lift, Spread, Pair, Offset, Depth, Bend, Incline, Brace;
        [DataMember] public float HeadTiltRollDeg, HeadNodDeg, Openness, GazeX, GazeY;
        [DataMember] public string ExpressionKey;
        [DataMember] public float TargetWristProgress, TargetStageDelta, ExpectedDuration;
    }

    [DataContract]
    public sealed class SoulOpenThreadBundle
    {
        [DataMember] public int Version = 1;
        [DataMember] public RoomThreadState Threads;
        [DataMember] public List<SoulOpenGoalTemplate> Templates = new List<SoulOpenGoalTemplate>();
    }

    // Unfinished self-initiated goals ("未完心愿线程"): non-decaying open-thread
    // account on top of RoomThread, persisted next to SoulLedger, resumed as soft
    // extra candidates in the exact same planner arena (never force-run, never
    // self-declared complete; completion still requires live measured body state).
    public sealed partial class SoulBrain
    {
        public const string OpenThreadTagPrefix = "open_thread:";
        // Only a host with stable visual ids can re-identify a parked cue.
        // Work has a separate identity/authorization contract.
        public bool BindCueThreads { get; set; }
        public RoomThread OpenGoals { get; private set; }
        public string OpenGoalFilePath { get; set; }
        public int OpenGoalCount => OpenGoals != null ? OpenGoals.UnresolvedCount : 0;
        public int ClosedGoalCount => OpenGoals != null ? OpenGoals.ClosedCount : 0;
        public bool OpenGoalsLoadedFromDisk => _openGoalsLoaded;

        private readonly Dictionary<string, SoulIntentOption> _openTemplates =
            new Dictionary<string, SoulIntentOption>(StringComparer.Ordinal);
        private string _activeOpenKey;
        private double _nextOpenSaveTime;
        private bool _openGoalsLoaded;
        private SoulOpenThreadBundle _pendingOpenBundle;

        public string ActiveOpenGoalKey => _hasCurrent ? _activeOpenKey : null;
        public bool ActiveIsOpenThreadResume => _hasCurrent && !string.IsNullOrEmpty(_current.ReasonTag) &&
            _current.ReasonTag.StartsWith(OpenThreadTagPrefix, StringComparison.Ordinal);

        public string CurrentOpenGoalThreadKey => _activeOpenKey;

        public void PersistOpenGoals() => PersistOpenGoalsInternal(_lastKnownTime, force: true);

        partial void InitOpenGoals()
        {
            OpenGoals = new RoomThread(0d);
            if (string.IsNullOrWhiteSpace(OpenGoalFilePath) &&
                Ledger != null && !string.IsNullOrWhiteSpace(Ledger.FilePath))
            {
                string dir = Path.GetDirectoryName(Ledger.FilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                    OpenGoalFilePath = Path.Combine(dir, "soul_open_threads.json");
            }
            if (!string.IsNullOrWhiteSpace(OpenGoalFilePath) && File.Exists(OpenGoalFilePath))
            {
                var bundle = RoomThreadStateStore.LoadObject<SoulOpenThreadBundle>(OpenGoalFilePath);
                if (bundle != null && bundle.Threads != null)
                {
                    _pendingOpenBundle = bundle;
                    _openGoalsLoaded = true; // imported on first TickOpenGoalsPre with real session monotonic now
                }
            }
        }

        public bool LoadOpenGoalsFromDiskNow(double nowSec)
        {
            if (OpenGoals == null || string.IsNullOrWhiteSpace(OpenGoalFilePath)) return false;
            var bundle = RoomThreadStateStore.LoadObject<SoulOpenThreadBundle>(OpenGoalFilePath);
            if (bundle == null || bundle.Threads == null) return false;
            return ImportOpenBundle(bundle, nowSec);
        }

        bool ImportOpenBundle(SoulOpenThreadBundle bundle, double nowSec)
        {
            if (!OpenGoals.ImportState(bundle.Threads, Math.Max(0d, nowSec))) return false;
            _openTemplates.Clear();
            if (bundle.Templates != null)
                foreach (var t in bundle.Templates)
                {
                    if (t == null || string.IsNullOrEmpty(t.Key) || SessionKey(t.Key)) continue;
                    if (!OpenGoals.TryGetThread(t.Key, out var q) || !q.IsUnresolved) continue;
                    _openTemplates[t.Key] = OptionFromTemplate(t);
                }
            _activeOpenKey = null; // nothing is executing before first fresh Tick resumes it
            _openGoalsLoaded = true;
            return true;
        }

        // An offer enters normal competition. It neither starts an action nor writes memory.
        public string OfferWork(string role, int characterEpoch, string eventId, string receipt,
            long controlEpoch, double ttlSec, SoulBodyParam body, SoulAffectParam affect)
        {
            if (string.IsNullOrWhiteSpace(role) || string.IsNullOrWhiteSpace(eventId) ||
                string.IsNullOrWhiteSpace(receipt) || !(ttlSec > 0) || double.IsInfinity(ttlSec) ||
                (_hasTicked && controlEpoch != CurrentEpoch) ||
                (Ablation & SoulPlannerAblation.NoOpenThread) != 0) return null;
            var work = new SoulWorkInterest(role, characterEpoch, eventId, receipt, _lastNow + ttlSec);
            if (!WorkValid(work, _lastNow)) return null;
            if (OpenGoals.TryGetThread(work.Key, out var existing) &&
                (existing.IsUnresolved || existing.Status == RoomThreadStatus.Cancelled)) return null;
            foreach (var pending in _pendingWishes)
                if (pending.Work?.Key == work.Key) return null;
            string id = SubmitWish(body, affect, SoulIntentFamily.InvestigateReach, string.Empty,
                ttlSec, controlEpoch, SoulSuccessKind.WristReach, targetsCue: true);
            _pendingWishes[_pendingWishes.Count - 1].Work = work;
            return id;
        }

        // Check immediately before handing a selection to the host. Never replay a saved command.
        public SoulWorkInterest SelectedWork(SoulStimulus s)
        {
            var work = _current.Work;
            return _hasCurrent && work != null && s.TimeSec >= _lastNow &&
                s.ControlEpoch == CurrentEpoch && OpenGoals.ControlEpoch == CurrentEpoch &&
                _activeOpenKey == work.Key && OpenGoals.TryGetThread(work.Key, out var q) &&
                q.IsUnresolved && WorkAvailable(work, s) ? work : null;
        }

        partial void CheckQueuedThread(SoulIntentOption next, SoulStimulus s, double now, ref bool allowed)
        {
            // A second step cannot borrow an anonymous or newly appeared
            // cue, even when both projected offsets happen to be zero.
            if (BindCueThreads && next.TargetsCue && next.Work == null &&
                (!RealCue(s) || _attemptContext.ControlEpoch != s.ControlEpoch ||
                 _attemptContext.VisualId != s.VisualId)) allowed = false;
            if (!allowed || next.ReasonTag == null ||
                !next.ReasonTag.StartsWith(OpenThreadTagPrefix, StringComparison.Ordinal)) return;
            string key = next.ReasonTag.Substring(OpenThreadTagPrefix.Length);
            allowed = OpenGoals != null && CompatibleCue(key, next, s) &&
                OpenGoals.EvaluateRetry(key, now, targetVisible: CueVisible(next,s)).CanRetry;
        }

        partial void TickOpenGoalsPre(SoulStimulus s, double now, ref bool pauseWork)
        {
            if (OpenGoals == null) return;
            if (_pendingOpenBundle != null)
            {
                var b = _pendingOpenBundle;
                _pendingOpenBundle = null;
                ImportOpenBundle(b, now);
            }
            OpenGoals.SetControlEpoch(s.ControlEpoch, now);
            // Invalidation closes the intent. Busy or interrupted merely parks it.
            List<string> retired = null;
            foreach (var pair in _openTemplates)
            {
                var work = pair.Value.Work;
                // Desktop ids are transient tracks. Once retired, an id will
                // never be reissued. Do not keep an unbounded list of them.
                bool expiredView = s.VisualOnlyCue && pair.Value.TargetsCue &&
                    !CompatibleCue(pair.Key, pair.Value, s);
                if (work == null && !expiredView) continue;
                if (OpenGoals.TryGetThread(pair.Key, out var thread) && thread.IsUnresolved)
                {
                    if (!expiredView && WorkValid(work, now)) continue;
                    OpenGoals.Cancel(pair.Key, expiredView ? "lost_cue" : "work_invalid", now, s.ControlEpoch);
                }
                if (retired == null) retired = new List<string>();
                retired.Add(pair.Key);
            }
            if (retired != null)
                foreach (string key in retired) _openTemplates.Remove(key);
            if (_hasCurrent && _current.Work != null)
                pauseWork = CurrentEpoch != s.ControlEpoch || !WorkIdle(s);
            // A terminal thread cannot keep driving the current body or its queued follow-up.
            if (_hasCurrent && !string.IsNullOrEmpty(_activeOpenKey) &&
                (!OpenGoals.TryGetThread(_activeOpenKey, out var active) || !active.IsUnresolved))
            {
                _activeOpenKey = null;
                _current = default;
                _hasCurrent = _hasQueuedSecond = false;
                return;
            }
            if (!_hasCurrent || string.IsNullOrEmpty(_activeOpenKey) ||
                (Ablation & SoulPlannerAblation.NoOpenThread) != 0) return;
            if (pauseWork || s.Paused || !s.ControlAvailable) return;

            // Only physically measured progress kinds bank open progress (never HoldAttitude elapsed time).
            if (_current.SuccessKind != SoulSuccessKind.WristReach &&
                _current.SuccessKind != SoulSuccessKind.RelocateStage &&
                _current.SuccessKind != SoulSuccessKind.OrientGaze) return;

            if (OpenGoals.TryGetThread(_activeOpenKey, out var q) && q.IsUnresolved)
            {
                float measured = Math.Max(_peakProgress, _lastProgress01);
                // Progress tracks best verified completion fraction so far (monotonic, non-summing).
                float delta = measured - q.Progress;
                if (delta >= 0.05f)
                {
                    if (OpenGoals.RecordAttempt(_activeOpenKey, "soul_progress",
                        RoomAttemptOutcome.Progressed, now, observedProgressDelta: delta,
                        nextRetry: RoomRetryCondition.Immediate(true), observation: "measured_peak", expectedEpoch: s.ControlEpoch))
                    {
                        PersistOpenGoalsInternal(now, force: false);
                    }
                }
            }
        }

        // The camera, image and set of other visible objects are never needed.
        // Use the single observed id only in the space where it was earned.
        static string CuePrefix(SoulStimulus s) =>
            FormattableString.Invariant($"cue:{s.ControlEpoch}:{s.VisualId}:");

        static bool RealCue(SoulStimulus s) =>
            s.ControlEpoch >= 0 && s.VisualId > 0 && s.NoveltyCue > .02f && s.SpaceValid && s.OnGround;

        bool CueVisible(SoulIntentOption opt, SoulStimulus s) =>
            !opt.TargetsCue || opt.Work != null || !BindCueThreads || RealCue(s);

        bool CompatibleCue(string key, SoulIntentOption opt, SoulStimulus s)
        {
            if (opt.Work != null) return true;
            if (key.StartsWith("cue:", StringComparison.Ordinal))
                return BindCueThreads && opt.TargetsCue && RealCue(s) && s.ControlEpoch == CurrentEpoch &&
                    key.StartsWith(CuePrefix(s), StringComparison.Ordinal);
            // A legacy body signature cannot prove which target it belonged to.
            return !BindCueThreads || !opt.TargetsCue;
        }

        partial void OnOpenGoalStart(SoulStimulus s, SoulIntentOption opt, double now)
        {
            _activeOpenKey = null;
            if (OpenGoals == null || (Ablation & SoulPlannerAblation.NoOpenThread) != 0)
            {
                if (opt.Work != null) _hasCurrent = false;
                return;
            }

            string key;
            if (opt.ReasonTag != null && opt.ReasonTag.StartsWith(OpenThreadTagPrefix, StringComparison.Ordinal))
                key = opt.ReasonTag.Substring(OpenThreadTagPrefix.Length);
            else
            {
                if (!IsTrackableOpenGoal(opt)) return;
                key = opt.Work?.Key ?? OpenGoalKeyFor(opt);
                if (BindCueThreads && opt.Work == null && opt.TargetsCue)
                {
                    // An unnumbered live stimulus can still drive this attempt.
                    // It is not an address that can be looked up after a break.
                    if (!RealCue(s)) return;
                    key = CuePrefix(s) + key;
                }
            }
            if (string.IsNullOrEmpty(key) || !CompatibleCue(key, opt, s)) return;

            if (OpenGoals.Open(key, opt.Family.ToString(), now, clue: BodyClue(opt),
                    initialRetry: RoomRetryCondition.Immediate(true), activate: false, expectedEpoch: s.ControlEpoch))
            {
                _openTemplates[key] = opt;
                _activeOpenKey = key;
                PersistOpenGoalsInternal(now, force: false);
            }
            else if (opt.Work != null) _hasCurrent = false;
        }

        partial void OnOpenGoalTerminal(SoulStimulus s, SoulOutcomeKind kind, string reason, double now)
        {
            if (OpenGoals == null || string.IsNullOrEmpty(_activeOpenKey)) return;
            string key = _activeOpenKey;
            _activeOpenKey = null;

            RoomAttemptOutcome outcome;
            bool keepOpen;
            switch (kind)
            {
                case SoulOutcomeKind.Completed:
                    outcome = RoomAttemptOutcome.Resolved; keepOpen = false; break;
                case SoulOutcomeKind.Blocked:
                case SoulOutcomeKind.SafetyVeto:
                    outcome = RoomAttemptOutcome.Blocked; keepOpen = true; break;
                case SoulOutcomeKind.Stalled:
                    outcome = RoomAttemptOutcome.Failed; keepOpen = true; break;
                default:
                    // InterruptedByUser / Superseded / horizon-drop: park with progress kept, never cancel.
                    outcome = RoomAttemptOutcome.Interrupted; keepOpen = true; break;
            }

            if (keepOpen && !s.Paused && s.ControlAvailable &&
                (_current.SuccessKind == SoulSuccessKind.WristReach ||
                 _current.SuccessKind == SoulSuccessKind.RelocateStage ||
                 _current.SuccessKind == SoulSuccessKind.OrientGaze))
            {
                float measured = Math.Max(_peakProgress, _lastProgress01);
                if (OpenGoals.TryGetThread(key, out var q))
                {
                    float delta = measured - q.Progress;
                    if (delta >= 0.04f)
                        OpenGoals.RecordAttempt(key, "soul_progress", RoomAttemptOutcome.Progressed, now,
                            observedProgressDelta: delta,
                            nextRetry: RoomRetryCondition.Immediate(true), observation: "measured_peak", expectedEpoch: s.ControlEpoch);
                }
            }

            OpenGoals.RecordAttempt(key, "soul_exec", outcome, now, observation: reason ?? "", expectedEpoch: s.ControlEpoch);
            if (!keepOpen) _openTemplates.Remove(key);
            PersistOpenGoalsInternal(now, force: true);
        }

        partial void AppendOpenThreadCandidates(List<SoulIntentOption> target, SoulStimulus s, double now)
        {
            var cands = GetOpenThreadCandidates(s, now);
            if (target == null || cands == null) return;
            target.AddRange(cands);
        }

        // A parked palm work restarts from kindling. Allow for charge (1 / .92),
        // unfolding (up to 2.37 / 1.02), and a short visible hold. Admission only:
        // never extend the original authorization or cut off an active display.
        const double PalmResumeWindowSec = 4.0;

        // Public for both planner injection and deterministic EditMode assertions.
        public List<SoulIntentOption> GetOpenThreadCandidates(SoulStimulus s, double now)
        {
            var result = new List<SoulIntentOption>();
            if (OpenGoals == null || (Ablation & SoulPlannerAblation.NoOpenThread) != 0) return result;
            if (s.Paused || !s.ControlAvailable || s.HardInterrupt || s.Dragging || s.MotionLocked) return result;
            OpenGoals.AdvanceTo(now);
            var threads = OpenGoals.GetUnresolvedThreads();
            foreach (var q in threads)
            {
                if (!_openTemplates.TryGetValue(q.TargetId, out var tpl) ||
                    !CompatibleCue(q.TargetId, tpl, s)) continue;
                if (tpl.Work != null && (s.ControlEpoch != CurrentEpoch || tpl.Work.Until - now < PalmResumeWindowSec ||
                    !WorkAvailable(tpl.Work, s))) continue;
                var eval = OpenGoals.EvaluateRetry(q.TargetId, now, targetVisible: CueVisible(tpl,s));
                if (!eval.CanRetry) continue; // obey cooldown / new-clue / context-change / occlusion gates
                if (q.Status == RoomThreadStatus.Active) continue;
                if (_hasCurrent && string.Equals(ActiveOpenGoalKey, q.TargetId, StringComparison.Ordinal)) continue;
                // Skip if identical family+body already currently active (avoid self-duplication)
                if (_hasCurrent && _current.Family == (SoulIntentFamily)tpl.Family &&
                    SoulBodyParam.Distance(_current.Body, tpl.Body) < 0.06) continue;

                var opt = tpl;
                opt.ReasonTag = OpenThreadTagPrefix + q.TargetId;
                double invested = q.Progress;
                double restDiscount = 1.0 - 0.55 * Drives.RestNeed;
                double energyDiscount = 1.0 - 0.35 * (1.0 - Drives.Energy);
                // Bounded open-loop pull: real unfinished progress pulls back, but never overrides
                // safety, user flow, fresh salience or explicit cooldown gates.
                opt.OpenThreadScoreBonus = (float)((0.22 + 0.30 * invested) * restDiscount * energyDiscount);
                result.Add(opt);
            }
            return result;
        }

        static bool IsTrackableOpenGoal(SoulIntentOption opt)
        {
            if (opt.SuccessKind == SoulSuccessKind.SpeechBound ||
                opt.Family == SoulIntentFamily.SpeechEmbodied ||
                opt.Family == SoulIntentFamily.QuietPresence ||
                opt.Family == SoulIntentFamily.RestSettle ||
                opt.Family == SoulIntentFamily.SelfSoothe) return false;
            return opt.SuccessKind != SoulSuccessKind.HoldAttitude || opt.FromLlmWish ||
                (opt.ReasonTag != null && opt.ReasonTag.StartsWith("wish:", StringComparison.Ordinal));
        }

        static string OpenGoalKeyFor(SoulIntentOption opt)
        {
            int r = (int)Math.Round(opt.Body.Reach / 0.2);
            int l = (int)Math.Round(opt.Body.Lift / 0.25);
            int sp = (int)Math.Round(opt.Body.Spread / 0.25);
            int st = (int)Math.Round(opt.TargetStageDelta / 0.4);
            return "ot_" + (int)opt.Family + "_" + opt.Body.Side + "_" + r + "_" + l + "_" + sp + "_" + st;
        }

        static string BodyClue(SoulIntentOption opt) =>
            ((int)opt.Family).ToString() + ":" + opt.Body.Side + ":" +
            Math.Round(opt.Body.Reach, 2).ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
            Math.Round(opt.Body.Lift, 2).ToString(System.Globalization.CultureInfo.InvariantCulture);

        static SoulOpenGoalTemplate TemplateFromOption(string key, SoulIntentOption opt) => new SoulOpenGoalTemplate
        {
            Key = key, Family = (int)opt.Family, SuccessKind = (int)opt.SuccessKind,
            Side = opt.Body.Side, Reach = opt.Body.Reach, Lift = opt.Body.Lift, Spread = opt.Body.Spread,
            Pair = opt.Body.Pair, Offset = opt.Body.Offset, Depth = opt.Body.Depth, Bend = opt.Body.Bend,
            Incline = opt.Body.Incline, Brace = opt.Body.Brace,
            HeadTiltRollDeg = opt.Affect.HeadTiltRollDeg, HeadNodDeg = opt.Affect.HeadNodDeg,
            Openness = opt.Affect.Openness, GazeX = opt.Affect.GazeX, GazeY = opt.Affect.GazeY,
            ExpressionKey = opt.Affect.ExpressionKey ?? "neutral",
            TargetWristProgress = opt.TargetWristProgress, TargetStageDelta = opt.TargetStageDelta,
            ExpectedDuration = opt.ExpectedDuration
        };

        static SoulIntentOption OptionFromTemplate(SoulOpenGoalTemplate t)
        {
            return new SoulIntentOption
            {
                Family = (SoulIntentFamily)t.Family,
                SuccessKind = (SoulSuccessKind)t.SuccessKind,
                Body = new SoulBodyParam
                {
                    Side = t.Side, Reach = t.Reach, Lift = t.Lift, Spread = t.Spread, Pair = t.Pair,
                    Offset = t.Offset, Depth = t.Depth, Bend = t.Bend, Incline = t.Incline, Brace = t.Brace
                }.Sanitize(),
                Affect = new SoulAffectParam
                {
                    HeadTiltRollDeg = t.HeadTiltRollDeg, HeadNodDeg = t.HeadNodDeg,
                    Openness = t.Openness, GazeX = t.GazeX, GazeY = t.GazeY,
                    ExpressionKey = string.IsNullOrEmpty(t.ExpressionKey) ? "neutral" : t.ExpressionKey,
                    LeanForwardDeg = 2f, EffortTime = 0.35f, EffortWeight = 0.35f, EffortFlow = 0.5f
                }.Sanitize(),
                TargetWristProgress = t.TargetWristProgress > 0.01f ? t.TargetWristProgress : 0.2f,
                TargetStageDelta = t.TargetStageDelta,
                ExpectedDuration = t.ExpectedDuration > 0.5f ? t.ExpectedDuration : 5f,
                NoveltySignature = (t.Reach * 31 + t.Lift * 17 + t.Spread * 13 + t.Side) % 1f
            };
        }

        // Visual ids and authorized work both expire with the live session.
        static bool SessionKey(string key) => key.StartsWith("work:", StringComparison.Ordinal) ||
            key.StartsWith("cue:", StringComparison.Ordinal);

        void PersistOpenGoalsInternal(double now, bool force)
        {
            if (OpenGoals == null || string.IsNullOrWhiteSpace(OpenGoalFilePath)) return;
            if (!force && now - _nextOpenSaveTime < 2.0) return;
            _nextOpenSaveTime = now;
            var bundle = new SoulOpenThreadBundle
            {
                Version = 1,
                Threads = OpenGoals.ExportState(),
                Templates = new List<SoulOpenGoalTemplate>()
            };
            // Monotonic deadlines and execution context are session-local. Never downgrade
            // these intents to anonymous body templates on a later login.
            bundle.Threads.Unresolved.RemoveAll(t => SessionKey(t.TargetId));
            bundle.Threads.Closed.RemoveAll(t => SessionKey(t.TargetId));
            bundle.Threads.Generations.RemoveAll(t => SessionKey(t.TargetId));
            bundle.Threads.ClosedOrder.RemoveAll(SessionKey);
            foreach (var kv in _openTemplates)
            {
                if (kv.Value.Work == null && !SessionKey(kv.Key) &&
                    OpenGoals.TryGetThread(kv.Key, out var q) && q.IsUnresolved)
                    bundle.Templates.Add(TemplateFromOption(kv.Key, kv.Value));
            }
            RoomThreadStateStore.SaveObject(OpenGoalFilePath, bundle);
        }
    }
}
#endif
