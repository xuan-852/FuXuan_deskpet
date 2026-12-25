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
                    if (t == null || string.IsNullOrEmpty(t.Key)) continue;
                    if (!OpenGoals.TryGetThread(t.Key, out var q) || !q.IsUnresolved) continue;
                    _openTemplates[t.Key] = OptionFromTemplate(t);
                }
            _activeOpenKey = null; // nothing is executing before first fresh Tick resumes it
            _openGoalsLoaded = true;
            return true;
        }

        partial void TickOpenGoalsPre(SoulStimulus s, double now)
        {
            if (OpenGoals == null) return;
            if (_pendingOpenBundle != null)
            {
                var b = _pendingOpenBundle;
                _pendingOpenBundle = null;
                ImportOpenBundle(b, now);
            }
            OpenGoals.AdvanceTo(now);
            if (!_hasCurrent || string.IsNullOrEmpty(_activeOpenKey) ||
                (Ablation & SoulPlannerAblation.NoOpenThread) != 0) return;
            if (s.Paused || !s.ControlAvailable) return;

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
                        nextRetry: RoomRetryCondition.Immediate(true), observation: "measured_peak"))
                    {
                        PersistOpenGoalsInternal(now, force: false);
                    }
                }
            }
        }

        partial void OnOpenGoalStart(SoulStimulus s, SoulIntentOption opt, double now)
        {
            _activeOpenKey = null;
            if (OpenGoals == null || (Ablation & SoulPlannerAblation.NoOpenThread) != 0) return;

            string key;
            if (opt.ReasonTag != null && opt.ReasonTag.StartsWith(OpenThreadTagPrefix, StringComparison.Ordinal))
                key = opt.ReasonTag.Substring(OpenThreadTagPrefix.Length);
            else
            {
                if (!IsTrackableOpenGoal(opt)) return;
                key = OpenGoalKeyFor(opt);
            }
            if (string.IsNullOrEmpty(key)) return;
            _openTemplates[key] = opt;

            if (OpenGoals.Open(key, opt.Family.ToString(), now, clue: BodyClue(opt),
                    initialRetry: RoomRetryCondition.Immediate(true), activate: false))
            {
                _activeOpenKey = key;
                PersistOpenGoalsInternal(now, force: false);
            }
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
                            nextRetry: RoomRetryCondition.Immediate(true), observation: "measured_peak");
                }
            }

            OpenGoals.RecordAttempt(key, "soul_exec", outcome, now, observation: reason ?? "");
            if (!keepOpen) _openTemplates.Remove(key);
            PersistOpenGoalsInternal(now, force: true);
        }

        partial void AppendOpenThreadCandidates(List<SoulIntentOption> target, SoulStimulus s, double now)
        {
            var cands = GetOpenThreadCandidates(s, now);
            if (target == null || cands == null) return;
            target.AddRange(cands);
        }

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
                if (!_openTemplates.TryGetValue(q.TargetId, out var tpl)) continue;
                var eval = OpenGoals.EvaluateRetry(q.TargetId, now, targetVisible: true);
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
            foreach (var kv in _openTemplates)
            {
                if (OpenGoals.TryGetThread(kv.Key, out var q) && q.IsUnresolved)
                    bundle.Templates.Add(TemplateFromOption(kv.Key, kv.Value));
            }
            RoomThreadStateStore.SaveObject(OpenGoalFilePath, bundle);
        }
    }
}
#endif
