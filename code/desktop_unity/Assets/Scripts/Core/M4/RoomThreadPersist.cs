#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace FuXuanPet.Core.M4
{
    [DataContract]
    public sealed class RoomRetryConditionState
    {
        [DataMember] public int Trigger;
        [DataMember] public double MinWaitSeconds;
        [DataMember] public bool RequireVisible;
        [DataMember] public bool AllowEarlyOnNewClue;
        [DataMember] public string Note;

        public static RoomRetryConditionState From(RoomRetryCondition c) => new RoomRetryConditionState
        {
            Trigger = (int)c.Trigger,
            MinWaitSeconds = c.MinWaitSeconds,
            RequireVisible = c.RequireVisible,
            AllowEarlyOnNewClue = c.AllowEarlyOnNewClue,
            Note = c.Note ?? string.Empty
        };

        public RoomRetryCondition ToCondition() =>
            new RoomRetryCondition((RoomRetryTrigger)Trigger, MinWaitSeconds, RequireVisible,
                AllowEarlyOnNewClue, Note ?? string.Empty);
    }

    [DataContract]
    public sealed class RoomAttemptRecordState
    {
        [DataMember] public int Index;
        [DataMember] public string ActionTag;
        [DataMember] public int Outcome;
        [DataMember] public float ProgressDelta;
        [DataMember] public float ProgressAfter;
        [DataMember] public double Timestamp;
        [DataMember] public long ControlEpoch;
        [DataMember] public string Observation;
        [DataMember] public RoomRetryConditionState NextRetry;
    }

    [DataContract]
    public sealed class RoomThreadEntryState
    {
        [DataMember] public string TargetId;
        [DataMember] public int Generation;
        [DataMember] public int Status;
        [DataMember] public string Reason;
        [DataMember] public string InitialClue;
        [DataMember] public string LatestClue;
        [DataMember] public int ClueRevision;
        [DataMember] public float Progress;
        [DataMember] public int AttemptCount;
        [DataMember] public bool HasAttempt;
        [DataMember] public RoomAttemptRecordState LastAttempt;
        [DataMember] public List<RoomAttemptRecordState> Attempts;
        [DataMember] public RoomRetryConditionState RetryCondition;
        [DataMember] public double RetryAnchorTime;
        [DataMember] public int RetryAnchorClueRevision;
        [DataMember] public long RetryAnchorContextVersion;
        [DataMember] public double OpenedAt;
        [DataMember] public double UpdatedAt;
        [DataMember] public double LastAttemptAt;
        [DataMember] public double LastProgressAt;
        [DataMember] public double LastClueAt;
        [DataMember] public double ClosedAt;
        [DataMember] public double OccludedSeconds;
        [DataMember] public string DeferralReason;
    }

    [DataContract]
    public sealed class RoomTargetMetaState
    {
        [DataMember] public string TargetId;
        [DataMember] public int Generation;
        [DataMember] public bool Cancelled;
    }

    [DataContract]
    public sealed class RoomThreadState
    {
        [DataMember] public int Version = 1;
        [DataMember] public double SavedNow;
        [DataMember] public long ContextVersion;
        [DataMember] public List<RoomThreadEntryState> Unresolved = new List<RoomThreadEntryState>();
        [DataMember] public List<RoomThreadEntryState> Closed = new List<RoomThreadEntryState>();
        [DataMember] public List<string> ClosedOrder = new List<string>();
        [DataMember] public List<RoomTargetMetaState> Generations = new List<RoomTargetMetaState>();
    }

    [DataContract]
    public sealed class RoomBalanceState
    {
        [DataMember] public RoomThreadState Threads;
        [DataMember] public List<float> Known = new List<float>();
    }

    // Lossless persistence + monotonic clock rebasing. Facts (progress, attempts,
    // cancellation tombstones) survive; transient focus/occlusion/epoch locks do not.
    public sealed partial class RoomThread
    {
        public RoomThreadState ExportState()
        {
            var s = new RoomThreadState
            {
                Version = 1,
                SavedNow = _now,
                ContextVersion = _contextVersion
            };
            foreach (var kv in _unresolved) s.Unresolved.Add(ToEntryState(kv.Value));
            foreach (var kv in _closed) s.Closed.Add(ToEntryState(kv.Value));
            s.ClosedOrder.AddRange(_closedOrder);
            foreach (var kv in _generations)
                s.Generations.Add(new RoomTargetMetaState
                {
                    TargetId = kv.Key, Generation = kv.Value.Generation, Cancelled = kv.Value.Cancelled
                });
            return s;
        }

        public bool ImportState(RoomThreadState state, double now)
        {
            if (state == null || state.Version != 1 || !IsFinite(now) || now < 0d ||
                !IsFinite(state.SavedNow) || state.SavedNow < 0d || state.Unresolved == null)
                return false;

            double shift = now - state.SavedNow;
            _unresolved.Clear();
            _closed.Clear();
            _closedOrder.Clear();
            _generations.Clear();
            _contextVersion = state.ContextVersion;
            _totalOccludedSeconds = 0d;
            _clockRegressed = false;
            _occluded = false; // current visibility is applied by caller right after import
            ClearFocusInternal();

            int activeCount = 0;
            foreach (var es in state.Unresolved)
            {
                if (es == null || NormalizeId(es.TargetId) == null) continue;
                string id = NormalizeId(es.TargetId);
                if (_unresolved.ContainsKey(id)) continue;
                if (_unresolved.Count >= _maxUnresolved) break;
                ThreadEntry e = FromEntryState(es, shift, id);
                if (e.Status == RoomThreadStatus.Cancelled)
                {
                    e.Status = RoomThreadStatus.Deferred;
                    e.DeferralReason = "restored-unresolved-cancel-status";
                }
                if (e.Status == RoomThreadStatus.Active)
                {
                    if (activeCount++ > 0)
                    {
                        e.Status = RoomThreadStatus.Deferred;
                        e.DeferralReason = "restored-multi-active";
                    }
                }
                e.Progress = Clamp01(Math.Min(MaxUnresolvedProgress, Math.Max(0f, e.Progress)));
                _unresolved[id] = e;
                _generations[id] = new TargetMeta { Generation = e.Generation, Cancelled = false };
            }

            if (state.Closed != null)
            {
                foreach (var es in state.Closed)
                {
                    if (es == null || NormalizeId(es.TargetId) == null) continue;
                    string id = NormalizeId(es.TargetId);
                    if (_closed.ContainsKey(id)) continue;
                    if (_closed.Count >= _maxClosed) break;
                    ThreadEntry e = FromEntryState(es, shift, id);
                    _closed[id] = e;
                    if (!_generations.ContainsKey(id))
                        _generations[id] = new TargetMeta
                        {
                            Generation = e.Generation,
                            Cancelled = e.Status == RoomThreadStatus.Cancelled
                        };
                }
            }

            var ordered = new List<string>();
            if (state.ClosedOrder != null)
                foreach (var id in state.ClosedOrder)
                    if (id != null && _closed.ContainsKey(id) && !ordered.Contains(id))
                        ordered.Add(id);
            foreach (var kv in _closed)
                if (!ordered.Contains(kv.Key)) ordered.Add(kv.Key);
            while (ordered.Count > _maxClosed)
            {
                string oldest = ordered[0];
                ordered.RemoveAt(0);
                _closed.Remove(oldest);
            }
            _closedOrder.AddRange(ordered);

            if (state.Generations != null)
            {
                foreach (var gm in state.Generations)
                {
                    if (gm == null || NormalizeId(gm.TargetId) == null) continue;
                    string id = NormalizeId(gm.TargetId);
                    if (_generations.TryGetValue(id, out var cur) && gm.Generation < cur.Generation) continue;
                    // Never revive an explicitly cancelled target via a stale entry row.
                    if (_generations.TryGetValue(id, out var ex) && ex.Cancelled && !gm.Cancelled) continue;
                    _generations[id] = new TargetMeta { Generation = gm.Generation, Cancelled = gm.Cancelled };
                    if (gm.Cancelled && _unresolved.TryGetValue(id, out var un))
                    {
                        _unresolved.Remove(id);
                        un.Status = RoomThreadStatus.Cancelled;
                        un.RetryCondition = RoomRetryCondition.Never("cancelled-restored");
                        if (!un.ClosedAt.Equals(-1d)) un.ClosedAt = now;
                    }
                }
            }

            _now = now;
            return true;
        }

        static double ShiftEventTime(double t, double shift) => t == -1d ? -1d : t + shift;

        RoomThreadEntryState ToEntryState(ThreadEntry e)
        {
            var s = new RoomThreadEntryState
            {
                TargetId = e.TargetId, Generation = e.Generation, Status = (int)e.Status,
                Reason = e.Reason ?? "", InitialClue = e.InitialClue ?? "", LatestClue = e.LatestClue ?? "",
                ClueRevision = e.ClueRevision, Progress = e.Progress, AttemptCount = e.AttemptCount,
                HasAttempt = e.HasAttempt,
                RetryCondition = RoomRetryConditionState.From(e.RetryCondition),
                RetryAnchorTime = e.RetryAnchorTime,
                RetryAnchorClueRevision = e.RetryAnchorClueRevision,
                RetryAnchorContextVersion = e.RetryAnchorContextVersion,
                OpenedAt = e.OpenedAt, UpdatedAt = e.UpdatedAt, LastAttemptAt = e.LastAttemptAt,
                LastProgressAt = e.LastProgressAt, LastClueAt = e.LastClueAt, ClosedAt = e.ClosedAt,
                OccludedSeconds = e.OccludedSeconds, DeferralReason = e.DeferralReason ?? "",
                Attempts = new List<RoomAttemptRecordState>()
            };
            if (e.HasAttempt) s.LastAttempt = ToAttemptState(e.LastAttempt);
            foreach (var a in e.Attempts) s.Attempts.Add(ToAttemptState(a));
            return s;
        }

        static RoomAttemptRecordState ToAttemptState(RoomAttemptRecord a) => new RoomAttemptRecordState
        {
            Index = a.Index, ActionTag = a.ActionTag ?? "", Outcome = (int)a.Outcome,
            ProgressDelta = a.ProgressDelta, ProgressAfter = a.ProgressAfter,
            Timestamp = a.Timestamp, ControlEpoch = a.ControlEpoch,
            Observation = a.Observation ?? "",
            NextRetry = RoomRetryConditionState.From(a.NextRetry)
        };

        static RoomAttemptRecord FromAttemptState(RoomAttemptRecordState a, double shift) =>
            new RoomAttemptRecord(a.Index, a.ActionTag ?? "", (RoomAttemptOutcome)a.Outcome,
                a.ProgressDelta, a.ProgressAfter, ShiftEventTime(a.Timestamp, shift), a.ControlEpoch,
                a.Observation ?? "",
                a.NextRetry != null ? a.NextRetry.ToCondition() : RoomRetryCondition.Immediate(true));

        ThreadEntry FromEntryState(RoomThreadEntryState es, double shift, string id)
        {
            var cond = es.RetryCondition != null
                ? es.RetryCondition.ToCondition()
                : RoomRetryCondition.Immediate(true);
            var e = new ThreadEntry
            {
                TargetId = id, Generation = Math.Max(1, es.Generation),
                Status = (RoomThreadStatus)es.Status,
                Reason = es.Reason ?? "", InitialClue = es.InitialClue ?? "", LatestClue = es.LatestClue ?? "",
                ClueRevision = Math.Max(0, es.ClueRevision), Progress = es.Progress,
                AttemptCount = Math.Max(0, es.AttemptCount), HasAttempt = es.HasAttempt,
                RetryCondition = cond,
                RetryAnchorTime = ShiftEventTime(es.RetryAnchorTime, shift),
                RetryAnchorClueRevision = es.RetryAnchorClueRevision,
                RetryAnchorContextVersion = es.RetryAnchorContextVersion,
                OpenedAt = ShiftEventTime(es.OpenedAt, shift),
                UpdatedAt = ShiftEventTime(es.UpdatedAt, shift),
                LastAttemptAt = ShiftEventTime(es.LastAttemptAt, shift),
                LastProgressAt = ShiftEventTime(es.LastProgressAt, shift),
                LastClueAt = ShiftEventTime(es.LastClueAt, shift),
                ClosedAt = ShiftEventTime(es.ClosedAt, shift),
                OccludedSeconds = Math.Max(0d, es.OccludedSeconds),
                DeferralReason = es.DeferralReason ?? ""
            };
            e.Attempts.Clear();
            if (es.Attempts != null)
                foreach (var a in es.Attempts)
                    if (a != null) e.Attempts.Add(FromAttemptState(a, shift));
            if (e.Attempts.Count > _maxAttemptsPerThread)
                e.Attempts.RemoveRange(0, e.Attempts.Count - _maxAttemptsPerThread);
            if (es.HasAttempt && es.LastAttempt != null) e.LastAttempt = FromAttemptState(es.LastAttempt, shift);
            else if (e.Attempts.Count > 0) { e.LastAttempt = e.Attempts[e.Attempts.Count - 1]; e.HasAttempt = true; }
            else e.HasAttempt = false;
            return e;
        }
    }

    public static class RoomThreadStateStore
    {
        public static bool SaveBalance(string path, RoomBalance balance)
        {
            if (balance == null || balance.Questions == null) return false;
            var s = new RoomBalanceState
            {
                Threads = balance.Questions.ExportState(),
                Known = new List<float>(balance.ExportKnowledge())
            };
            return SaveObject(path, s);
        }

        public static bool LoadBalance(string path, RoomBalance balance)
        {
            if (balance == null || balance.Questions == null) return false;
            var s = LoadObject<RoomBalanceState>(path);
            if (s == null || s.Threads == null) return false;
            if (!balance.Questions.ImportState(s.Threads, balance.Questions.Now)) return false;
            balance.RestoreKnowledge(s.Known != null ? s.Known.ToArray() : null);
            return true;
        }

        public static bool SaveObject<T>(string path, T obj) where T : class
        {
            if (string.IsNullOrWhiteSpace(path) || obj == null) return false;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            var ser = new DataContractJsonSerializer(typeof(T));
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                ser.WriteObject(fs, obj);
                fs.Flush(true);
            }
            ReplaceAtomic(tmp, path);
            return true;
        }

        public static T LoadObject<T>(string path) where T : class
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            try
            {
                var ser = new DataContractJsonSerializer(typeof(T));
                using (var fs = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    return ser.ReadObject(fs) as T;
            }
            catch
            {
                return null;
            }
        }

        public static void WriteAllTextAtomic(string path, string text)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text ?? "", new UTF8Encoding(false));
            ReplaceAtomic(tmp, path);
        }

        static void ReplaceAtomic(string tmp, string path)
        {
            if (!File.Exists(path))
            {
                File.Move(tmp, path);
                return;
            }
            try { File.Replace(tmp, path, null); }
            catch
            {
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
        }
    }
}
#endif
