using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace FuXuanPet.Soul
{
    [DataContract]
    public sealed class SoulEpisodeRecord
    {
        [DataMember] public string UtcIso;
        [DataMember] public double TimeSec;
        [DataMember] public string Family;
        [DataMember] public string Outcome;
        [DataMember] public float Progress;
        [DataMember] public float Cost;
        [DataMember] public string Summary;
        [DataMember] public string ContextBucket;
        [DataMember] public float[] BodyVec;
    }

    [DataContract]
    public sealed class SoulHabitCell
    {
        [DataMember] public string Key;
        [DataMember] public double Alpha = 2.0;
        [DataMember] public double Beta = 2.0;
        [DataMember] public double RewardMean = 0.5;
        [DataMember] public int Visits;
        // Learned parameter preference mean (drifts with successful experience)
        [DataMember] public float MeanReach;
        [DataMember] public float MeanLift;
        [DataMember] public float MeanSpread;
        [DataMember] public float MeanPair;
        [DataMember] public float MeanIncline;
        [DataMember] public bool Initialized;

        public double PosteriorMean => Alpha / (Alpha + Beta);
    }

    [DataContract]
    public sealed class SoulCommitmentItem
    {
        [DataMember] public string Id;
        [DataMember] public string Text;
        [DataMember] public string Source; // "user" | "self" | "llm"
        [DataMember] public double CreatedSec;
        [DataMember] public double ExpiresSec;
        [DataMember] public bool Fulfilled;
        [DataMember] public int Family;
        // Observable condition: e.g. stay in QuietPresence during user flow for minutes
        [DataMember] public string ConditionKind;
        [DataMember] public double RemainingTtlSec;
    }

    [DataContract]
    public sealed class SoulLedgerState
    {
        [DataMember] public List<SoulEpisodeRecord> Episodes = new List<SoulEpisodeRecord>();
        [DataMember] public List<SoulHabitCell> Habits = new List<SoulHabitCell>();
        [DataMember] public List<SoulCommitmentItem> Commitments = new List<SoulCommitmentItem>();
        [DataMember] public long TotalReceipts;
        [DataMember] public long TotalInterruptions;
        [DataMember] public List<SoulBackoffRecord> Backoffs = new List<SoulBackoffRecord>();
    }

    [DataContract]
    public sealed class SoulBackoffRecord
    {
        [DataMember] public string FamilyName;
        [DataMember] public double RemainingSec;
        [DataMember] public int Streak;
    }

    /// <summary>
    /// Persistent autobiographical ledger ("心事与经历账本").
    /// Only real body receipts and user responses write outcomes; models and LLMs
    /// can propose wishes/commitments but never mark an action completed.
    /// </summary>
    public sealed class SoulLedger
    {
        public const int MaxEpisodes = 140;
        private readonly SoulLedgerState _state = new SoulLedgerState();
        private readonly Dictionary<string, SoulHabitCell> _habitMap = new Dictionary<string, SoulHabitCell>(StringComparer.Ordinal);
        // Recent parameter shapes for satiation / anti-repetition (not persisted across days)
        private readonly List<Tuple<double, SoulBodyParam, SoulIntentFamily>> _recentShapes = new List<Tuple<double, SoulBodyParam, SoulIntentFamily>>();
        private readonly Dictionary<string, Tuple<double, int>> _backoffUntil = new Dictionary<string, Tuple<double, int>>(StringComparer.Ordinal);

        public long TotalReceipts => _state.TotalReceipts;
        public long TotalInterruptions => _state.TotalInterruptions;
        public IList<SoulEpisodeRecord> Episodes => _state.Episodes;
        public IList<SoulCommitmentItem> Commitments => _state.Commitments;
        public bool PersistenceLoaded { get; private set; }
        private double _lastObservedNow;
        private bool _reanchorPending;
        private List<SoulBackoffRecord> _pendingBackoffs;
        private List<SoulCommitmentItem> _pendingCommitments;

        public SoulLedger(string filePath = null)
        {
            FilePath = filePath;
        }

        public string FilePath { get; }

        public static string MakeHabitKey(string contextBucket, SoulIntentFamily family)
            => contextBucket + ":" + ((int)family).ToString(System.Globalization.CultureInfo.InvariantCulture);

        // Re-anchors persisted relative durations (cooldowns, commitment TTLs) onto this session's
        // monotonic clock the first time this session's nowSec is observed. Survives process restart where
        // Time.realtimeSinceStartup resets to zero. Negative experiences and promises are not forgotten overnight.
        public void EnsureSessionReanchored(double nowSec)
        {
            if (_reanchorPending)
            {
                if (_pendingBackoffs != null)
                    foreach (var b in _pendingBackoffs)
                        if (b != null && b.RemainingSec > 0.1 && !string.IsNullOrEmpty(b.FamilyName))
                            _backoffUntil[b.FamilyName] = Tuple.Create(nowSec + b.RemainingSec, b.Streak);
                if (_pendingCommitments != null)
                    foreach (var c in _pendingCommitments)
                    {
                        double ttl = Math.Max(0.0, c.RemainingTtlSec);
                        c.ExpiresSec = ttl > 0 ? nowSec + ttl : nowSec - 0.1;
                        c.CreatedSec = nowSec;
                    }
                _reanchorPending = false;
                _pendingBackoffs = null;
                _pendingCommitments = null;
            }
            _lastObservedNow = Math.Max(_lastObservedNow, nowSec);
        }

        public double HabitQuality(string contextBucket, SoulIntentFamily family, out int visits, out SoulBodyParam preferred)
        {
            string key = MakeHabitKey(contextBucket, family);
            visits = 0;
            preferred = default;
            SoulHabitCell cell;
            if (!_habitMap.TryGetValue(key, out cell)) return 0.5;
            visits = cell.Visits;
            if (cell.Visits > 0)
            {
                preferred = new SoulBodyParam
                {
                    Side = cell.MeanLift >= 0 ? 1 : -1,
                    Reach = Math.Max(SoulBodyParam.MinActiveReach, cell.MeanReach),
                    Lift = cell.MeanLift, Spread = cell.MeanSpread, Pair = cell.MeanPair,
                    Incline = cell.MeanIncline
                }.Sanitize();
            }
            return cell.PosteriorMean;
        }

        // A displayed posture and a successfully executed arm task are
        // different facts. This short-lived, role-local history is never
        // persisted as an episode, a habit, a wrist receipt or a reward.
        private readonly Queue<Tuple<double,float>> _recentOpenings = new Queue<Tuple<double,float>>();
        private int _showingGoal, _lastShown;
        private double _showingSince, _lastSample = -1;
        private float _openingSum;
        private int _openingSamples;
        public int LastShownGoal => _lastShown;
        public int ShownCount { get; private set; }

        public bool ObserveOpening(double now, int goal, float proposed, float actual)
        {
            if (!(now >= 0 && now < double.PositiveInfinity && now > _lastSample))
                return false;
            bool continuous = _lastSample >= 0 && now - _lastSample <= .30;
            _lastSample = now;
            // Three consecutive samples at the 4 Hz decision rate, using
            // both committed clavicles. No credit from a request or a fade.
            if (goal <= _lastShown || !(Math.Abs(proposed) >= .1f && Math.Abs(proposed) <= 1f &&
                Math.Abs(actual) <= 1f && proposed * actual > 0 &&
                Math.Abs(actual-proposed) <= .3f * Math.Abs(proposed)))
            {
                _showingGoal = 0;
                return false;
            }
            if (!continuous || _showingGoal != goal || _openingSum * actual <= 0)
            {
                _showingSince = now;
                _showingGoal = goal;
                _openingSamples = 0;
                _openingSum = 0;
            }
            _openingSamples++;
            _openingSum += actual;
            if (_openingSamples < 3 || now - _showingSince < .48) return false;
            _recentOpenings.Enqueue(Tuple.Create(now, _openingSum / _openingSamples));
            while (_recentOpenings.Count > 16) _recentOpenings.Dequeue();
            _lastShown = goal;
            ShownCount++;
            return true;
        }

        public float OpeningSatiation(float opening, double now)
        {
            if (!(Math.Abs(opening) <= 1f) || _recentOpenings.Count == 0) return 0;
            float sum = 0;
            foreach (var value in _recentOpenings)
            {
                double age = now - value.Item1;
                if (age < 0 || age > 240 || value.Item2 * opening <= 0) continue;
                float distance = value.Item2 - opening;
                float overlap = Math.Min(Math.Abs(value.Item2), Math.Abs(opening)) /
                                Math.Max(Math.Abs(value.Item2), Math.Abs(opening));
                sum += overlap * (float)Math.Exp(-age/75.0 - distance*distance/.11);
            }
            return Math.Min(3f,sum);
        }

        // Satiation of recently executed shapes (decays over ~75 s). Prevents
        // repeating the exact same gesture attractor even if it is a habit.
        public float Satiation(SoulBodyParam shape, double nowSec)
        {
            float sum = 0f;
            for (int i = _recentShapes.Count - 1; i >= 0; i--)
            {
                double age = nowSec - _recentShapes[i].Item1;
                if (age > 240) break;
                float decay = (float)Math.Exp(-age / 75.0);
                float d = SoulBodyParam.Distance(shape, _recentShapes[i].Item2);
                float close = (float)Math.Exp(-(d * d) / 0.11);
                sum += decay * close;
            }
            return Math.Min(3f, sum);
        }

        public float BackoffPenalty(SoulIntentFamily family, double nowSec)
        {
            EnsureSessionReanchored(nowSec);
            Tuple<double, int> rec;
            if (!_backoffUntil.TryGetValue(family.ToString(), out rec)) return 0f;
            double remain = rec.Item1 - nowSec;
            if (remain <= 0) return 0f;
            // Smoothly decaying penalty during cooldown, zero once cooldown over
            return (float)(Math.Min(1.0, remain / 20.0) * (1.0 + 0.35 * Math.Min(3, rec.Item2)));
        }

        public double BackoffRemaining(SoulIntentFamily family, double nowSec)
        {
            EnsureSessionReanchored(nowSec);
            Tuple<double, int> rec;
            if (!_backoffUntil.TryGetValue(family.ToString(), out rec)) return 0.0;
            return Math.Max(0.0, rec.Item1 - nowSec);
        }

        public void RecordReceipt(SoulReceipt receipt, SoulIntentOption sourceOption)
        {
            EnsureSessionReanchored(receipt.TimeSec);
            _state.TotalReceipts++;
            if (receipt.Outcome == SoulOutcomeKind.InterruptedByUser) _state.TotalInterruptions++;

            bool bodyFaultOrBlocked = receipt.Outcome == SoulOutcomeKind.Blocked ||
                receipt.Outcome == SoulOutcomeKind.Stalled || receipt.Outcome == SoulOutcomeKind.SafetyVeto;
            double reward01 = 0.5;
            switch (receipt.Outcome)
            {
                case SoulOutcomeKind.Completed: reward01 = 0.35 + 0.6 * SoulMath.Clamp01(receipt.Progress); break;
                case SoulOutcomeKind.PartialProgress: reward01 = 0.25 + 0.45 * SoulMath.Clamp01(receipt.Progress); break;
                case SoulOutcomeKind.InterruptedByUser: reward01 = 0.42 + 0.15 * SoulMath.Clamp01(receipt.Progress); break;
                case SoulOutcomeKind.Superseded: reward01 = 0.45; break;
                default: reward01 = 0.15 * SoulMath.Clamp01(receipt.Progress); break;
            }

            string key = MakeHabitKey(receipt.ContextBucket, receipt.Family);
            SoulHabitCell cell;
            if (!_habitMap.TryGetValue(key, out cell))
            {
                cell = new SoulHabitCell { Key = key, MeanReach = 0.3f, MeanLift = 0.1f };
                _habitMap[key] = cell;
                _state.Habits.Add(cell);
            }
            cell.Visits++;
            // Interrupted by user is NOT treated as proof the goal was physically bad;
            // it mainly teaches timing/quietness, whereas Blocked/Stalled/SafetyVeto strongly
            // reduce value of that parameter region.
            double w = bodyFaultOrBlocked ? 2.2 : 1.0;
            cell.Alpha += w * reward01;
            cell.Beta += w * (1.0 - reward01);
            cell.RewardMean = cell.RewardMean * 0.88 + reward01 * 0.12;
            if (receipt.Family != SoulIntentFamily.QuietPresence)
            {
                float blend = bodyFaultOrBlocked ? 0.04f : 0.14f;
                SoulBodyParam p = sourceOption.Body;
                cell.MeanReach = SoulMath.Lerp(cell.MeanReach, p.Reach, blend);
                cell.MeanLift = SoulMath.Lerp(cell.MeanLift, p.Lift, blend);
                cell.MeanSpread = SoulMath.Lerp(cell.MeanSpread, p.Spread, blend);
                cell.MeanPair = SoulMath.Lerp(cell.MeanPair, p.Pair, blend);
                cell.MeanIncline = SoulMath.Lerp(cell.MeanIncline, p.Incline, blend);
            }

            _recentShapes.Add(Tuple.Create(receipt.TimeSec, sourceOption.Body, receipt.Family));
            while (_recentShapes.Count > 48) _recentShapes.RemoveAt(0);

            // Adaptive strategy backoff on real blocks/stalls/interruptions:
            // prevents immediate retry loops without forbidding alternate families.
            string bkey = receipt.Family.ToString();
            if (bodyFaultOrBlocked || receipt.Outcome == SoulOutcomeKind.InterruptedByUser)
            {
                Tuple<double, int> prev;
                int streak = _backoffUntil.TryGetValue(bkey, out prev) ? prev.Item2 + 1 : 1;
                double cooldown = bodyFaultOrBlocked
                    ? Math.Min(42.0, 7.0 * Math.Pow(1.75, Math.Min(4, streak - 1)))
                    : Math.Min(24.0, 5.0 * Math.Pow(1.5, Math.Min(4, streak - 1)));
                _backoffUntil[bkey] = Tuple.Create(receipt.TimeSec + cooldown, streak);
            }
            else if (receipt.Outcome == SoulOutcomeKind.Completed && receipt.Progress > 0.7f)
            {
                _backoffUntil.Remove(bkey);
            }

            _state.Episodes.Add(new SoulEpisodeRecord
            {
                UtcIso = DateTime.UtcNow.ToString("o"),
                TimeSec = receipt.TimeSec,
                Family = receipt.Family.ToString(),
                Outcome = receipt.Outcome.ToString(),
                Progress = SoulMath.Clamp01(receipt.Progress),
                Cost = SoulMath.Clamp01(receipt.EnergyCost),
                Summary = SummarizeReceipt(receipt),
                ContextBucket = receipt.ContextBucket,
                BodyVec = sourceOption.Body.ToVector()
            });
            while (_state.Episodes.Count > MaxEpisodes) _state.Episodes.RemoveAt(0);
        }

        private static string FamilyLabel(SoulIntentFamily f)
        {
            switch (f)
            {
                case SoulIntentFamily.AttendStimulus: return "去注意一个动静";
                case SoulIntentFamily.InvestigateReach: return "伸手探查目标";
                case SoulIntentFamily.ApproachUser: return "往你那边靠一靠";
                case SoulIntentFamily.Reposition: return "换个位置看看";
                case SoulIntentFamily.ExpressAffect: return "舒展一下心情";
                case SoulIntentFamily.SelfSoothe: return "抚平被打断的劲儿";
                case SoulIntentFamily.RestSettle: return "沉降重心歇一歇";
                case SoulIntentFamily.ShareWonder: return "想把发现的趣事分享给你";
                case SoulIntentFamily.SpeechEmbodied: return "说话时配合手势";
                default: return "安静待一会儿";
            }
        }

        public static string SummarizeReceipt(SoulReceipt r)
        {
            string what = FamilyLabel(r.Family);
            switch (r.Outcome)
            {
                case SoulOutcomeKind.Completed:
                    return what + "做到了（实到进度 " + r.Progress.ToString("0.00") + "）";
                case SoulOutcomeKind.PartialProgress:
                    return what + "推进了一半左右（实到进度 " + r.Progress.ToString("0.00") + "）";
                case SoulOutcomeKind.Blocked:
                    return what + "时被挡下/未达条件（进度停在 " + r.Progress.ToString("0.00") + "）";
                case SoulOutcomeKind.Stalled:
                    return what + "僵持不动后主动收住（最高进度 " + r.Progress.ToString("0.00") + "）";
                case SoulOutcomeKind.InterruptedByUser:
                    return what + "时被你打断（当时进度 " + r.Progress.ToString("0.00") + "）";
                case SoulOutcomeKind.SafetyVeto:
                    return what + "触发身体安全收束";
                default:
                    return what + "让位给新的状态";
            }
        }

        public string AddCommitment(string text, string source, int family, string conditionKind, double nowSec, double ttlSec)
        {
            EnsureSessionReanchored(nowSec);
            if (string.IsNullOrWhiteSpace(text)) return null;
            string id = "c" + (nowSec.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Replace(".", "_");
            _state.Commitments.Add(new SoulCommitmentItem
            {
                Id = id, Text = text.Trim(), Source = source ?? "self", Family = family,
                ConditionKind = conditionKind ?? "", CreatedSec = nowSec, ExpiresSec = nowSec + ttlSec, Fulfilled = false
            });
            while (_state.Commitments.Count > 12) _state.Commitments.RemoveAt(0);
            return id;
        }

        // Only called with verified environmental evidence, never by model declaration.
        public int ExpireAndProgressCommitments(double nowSec, bool fulfilledEvidence, string conditionKind, string evidenceNote, out string fulfilledText)
        {
            EnsureSessionReanchored(nowSec);
            fulfilledText = null;
            int removed = 0;
            for (int i = _state.Commitments.Count - 1; i >= 0; i--)
            {
                var c = _state.Commitments[i];
                if (!c.Fulfilled && fulfilledEvidence && !string.IsNullOrEmpty(conditionKind) &&
                    string.Equals(c.ConditionKind, conditionKind, StringComparison.Ordinal))
                {
                    c.Fulfilled = true;
                    fulfilledText = c.Text;
                }
                if (c.ExpiresSec <= nowSec || c.Fulfilled && nowSec - c.CreatedSec > 60)
                {
                    _state.Commitments.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        public string BuildPromptContext(SoulDriveState d, SoulIntentFamily currentFamily, bool activePlan, int worldSamples, double nowSec)
        {
            var sb = new StringBuilder(640);
            sb.Append("【身体与心事账本（真实状态）】当前你主要在");
            sb.Append(FamilyLabel(currentFamily));
            if (!activePlan) sb.Append("（静息待机中）");
            sb.Append("，精力 ").Append((int)(d.Energy * 100)).Append("%，好奇 ").Append((int)(d.Curiosity * 100))
                .Append("%，亲近意愿 ").Append((int)(d.Social * 100)).Append("%，身体紧绷 ").Append((int)(d.Tension * 100)).Append('%');
            if (d.Valence < -0.25f) sb.Append("，心情略低落"); else if (d.Valence > 0.3f) sb.Append("，心情轻快");
            sb.Append("。");
            int shown = 0;
            for (int i = _state.Episodes.Count - 1; i >= 0 && shown < 3; i--)
            {
                double ageMin = Math.Max(0, (nowSec - _state.Episodes[i].TimeSec) / 60.0);
                sb.Append(shown == 0 ? "最近身体真实经历：" : "；早前：");
                sb.Append(_state.Episodes[i].Summary);
                if (ageMin >= 1) sb.Append('（').Append((int)ageMin).Append("分钟前）");
                shown++;
            }
            int openC = 0;
            foreach (var c in _state.Commitments)
            {
                if (c.ExpiresSec > nowSec && !c.Fulfilled && openC < 2)
                {
                    sb.Append(openC == 0 ? "未了心愿：" : "；").Append(c.Text);
                    openC++;
                }
            }
            sb.Append("（以上均来自身体真实执行回执，不可编造未发生的动作结果。）");
            return sb.ToString();
        }

        public bool Save(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string tmp = path + ".tmp";
                _state.Backoffs.Clear();
                foreach (var kv in _backoffUntil)
                {
                    double remain = kv.Value.Item1 - _lastObservedNow;
                    if (remain > 0.05)
                        _state.Backoffs.Add(new SoulBackoffRecord { FamilyName = kv.Key, RemainingSec = remain, Streak = kv.Value.Item2 });
                }
                foreach (var c in _state.Commitments)
                    c.RemainingTtlSec = c.Fulfilled ? 0.0 : Math.Max(0.0, c.ExpiresSec - _lastObservedNow);
                var ser = new DataContractJsonSerializer(typeof(SoulLedgerState));
                using (var fs = File.Open(tmp, FileMode.Create, FileAccess.Write))
                {
                    ser.WriteObject(fs, _state);
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool Load()
        {
            if (string.IsNullOrWhiteSpace(FilePath) || !File.Exists(FilePath)) return false;
            try
            {
                var ser = new DataContractJsonSerializer(typeof(SoulLedgerState));
                SoulLedgerState loaded;
                using (var fs = File.OpenRead(FilePath))
                    loaded = (SoulLedgerState)ser.ReadObject(fs);
                if (loaded == null) return false;
                _state.Episodes.Clear(); _state.Episodes.AddRange(loaded.Episodes ?? new List<SoulEpisodeRecord>());
                _state.Commitments.Clear(); _state.Commitments.AddRange(loaded.Commitments ?? new List<SoulCommitmentItem>());
                _state.Habits.Clear(); _habitMap.Clear();
                if (loaded.Habits != null)
                {
                    foreach (var h in loaded.Habits)
                    {
                        if (h == null || string.IsNullOrEmpty(h.Key)) continue;
                        _state.Habits.Add(h);
                        _habitMap[h.Key] = h;
                    }
                }
                _state.TotalReceipts = loaded.TotalReceipts;
                _state.TotalInterruptions = loaded.TotalInterruptions;
                _backoffUntil.Clear();
                _pendingBackoffs = loaded.Backoffs ?? new List<SoulBackoffRecord>();
                _pendingCommitments = _state.Commitments;
                _reanchorPending = true;
                PersistenceLoaded = true;
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
