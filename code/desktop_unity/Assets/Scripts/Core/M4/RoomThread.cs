#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FuXuanPet.Core.M4
{
    public enum RoomThreadStatus
    {
        Open = 0,
        Active = 1,
        Deferred = 2,
        Resolved = 3,
        Cancelled = 4
    }

    public enum RoomAttemptOutcome
    {
        None = 0,
        Resolved = 1,
        Progressed = 2,
        NoProgress = 3,
        Blocked = 4,
        Interrupted = 5,
        Failed = 6
    }

    public enum RoomRetryTrigger
    {
        Immediate = 0,
        Cooldown = 1,
        NewClue = 2,
        ContextChange = 3,
        VisibilityRestored = 4,
        Never = 5
    }

    public enum RoomRetryBlockReason
    {
        None = 0,
        NotFound = 1,
        Resolved = 2,
        Cancelled = 3,
        Occluded = 4,
        TargetNotVisible = 5,
        CooldownRemaining = 6,
        WaitingForNewClue = 7,
        WaitingForContextChange = 8,
        RetryDisabled = 9
    }

    // Explicit, inspectable retry gate. Waiting out a cooldown can only restore
    // eligibility to try again; elapsed time never adds progress or resolves work.
    public readonly struct RoomRetryCondition
    {
        public readonly RoomRetryTrigger Trigger;
        public readonly double MinWaitSeconds;
        public readonly bool RequireVisible;
        public readonly bool AllowEarlyOnNewClue;
        public readonly string Note;

        public RoomRetryCondition(RoomRetryTrigger trigger, double minWaitSeconds = 0d,
            bool requireVisible = true, bool allowEarlyOnNewClue = false, string note = null)
        {
            if (double.IsNaN(minWaitSeconds) || double.IsInfinity(minWaitSeconds) || minWaitSeconds < 0d)
                throw new ArgumentOutOfRangeException(nameof(minWaitSeconds));
            Trigger = trigger;
            MinWaitSeconds = trigger == RoomRetryTrigger.Cooldown ? minWaitSeconds : 0d;
            RequireVisible = trigger == RoomRetryTrigger.VisibilityRestored ? true : requireVisible;
            AllowEarlyOnNewClue = allowEarlyOnNewClue;
            Note = string.IsNullOrWhiteSpace(note) ? string.Empty : note.Trim();
        }

        public static RoomRetryCondition Immediate(bool requireVisible = true, string note = null)
            => new RoomRetryCondition(RoomRetryTrigger.Immediate, 0d, requireVisible, false, note);

        public static RoomRetryCondition AfterDelay(double minWaitSeconds,
            bool requireVisible = true, bool allowEarlyOnNewClue = true, string note = null)
            => new RoomRetryCondition(RoomRetryTrigger.Cooldown, minWaitSeconds, requireVisible,
                allowEarlyOnNewClue, note);

        public static RoomRetryCondition OnNewClue(bool requireVisible = true, string note = null)
            => new RoomRetryCondition(RoomRetryTrigger.NewClue, 0d, requireVisible, true, note);

        public static RoomRetryCondition OnContextChange(bool requireVisible = true,
            bool allowEarlyOnNewClue = true, string note = null)
            => new RoomRetryCondition(RoomRetryTrigger.ContextChange, 0d, requireVisible,
                allowEarlyOnNewClue, note);

        public static RoomRetryCondition OnVisible(string note = null)
            => new RoomRetryCondition(RoomRetryTrigger.VisibilityRestored, 0d, true, false, note);

        public static RoomRetryCondition Never(string note = null)
            => new RoomRetryCondition(RoomRetryTrigger.Never, 0d, false, false, note);

        public string Describe()
        {
            string baseText;
            switch (Trigger)
            {
                case RoomRetryTrigger.Immediate:
                    baseText = RequireVisible ? "immediate-when-visible" : "immediate";
                    break;
                case RoomRetryTrigger.Cooldown:
                    baseText = string.Format(CultureInfo.InvariantCulture,
                        "cooldown({0:0.##}s{1}{2})",
                        MinWaitSeconds,
                        AllowEarlyOnNewClue ? "|new-clue" : string.Empty,
                        RequireVisible ? ",visible" : string.Empty);
                    break;
                case RoomRetryTrigger.NewClue:
                    baseText = RequireVisible ? "new-clue(visible)" : "new-clue";
                    break;
                case RoomRetryTrigger.ContextChange:
                    baseText = AllowEarlyOnNewClue ? "context-change|new-clue" : "context-change";
                    if (RequireVisible) baseText += "(visible)";
                    break;
                case RoomRetryTrigger.VisibilityRestored:
                    baseText = "visibility-restored";
                    break;
                default:
                    baseText = "never";
                    break;
            }
            return string.IsNullOrEmpty(Note) ? baseText : baseText + ":" + Note;
        }
    }

    public readonly struct RoomAttemptRecord
    {
        public readonly int Index;
        public readonly string ActionTag;
        public readonly RoomAttemptOutcome Outcome;
        public readonly float ProgressDelta;
        public readonly float ProgressAfter;
        public readonly double Timestamp;
        public readonly long ControlEpoch;
        public readonly string Observation;
        public readonly RoomRetryCondition NextRetry;

        internal RoomAttemptRecord(int index, string actionTag, RoomAttemptOutcome outcome,
            float progressDelta, float progressAfter, double timestamp, long controlEpoch,
            string observation, RoomRetryCondition nextRetry)
        {
            Index = index;
            ActionTag = actionTag;
            Outcome = outcome;
            ProgressDelta = progressDelta;
            ProgressAfter = progressAfter;
            Timestamp = timestamp;
            ControlEpoch = controlEpoch;
            Observation = observation;
            NextRetry = nextRetry;
        }
    }

    // Momentary attention is kept strictly separate from unresolved threads.
    // Glancing away or losing focus never deletes or completes pending work.
    public readonly struct RoomFocusSnapshot
    {
        public readonly bool Active;
        public readonly string TargetId;
        public readonly string Reason;
        public readonly bool IsLinkedThread;
        public readonly double Since;
        public readonly double ElapsedSeconds;
        public readonly long ControlEpoch;

        public static readonly RoomFocusSnapshot None = default;

        internal RoomFocusSnapshot(bool active, string targetId, string reason,
            bool isLinkedThread, double since, double elapsedSeconds, long controlEpoch)
        {
            Active = active;
            TargetId = targetId ?? string.Empty;
            Reason = reason ?? string.Empty;
            IsLinkedThread = isLinkedThread;
            Since = since;
            ElapsedSeconds = elapsedSeconds;
            ControlEpoch = controlEpoch;
        }
    }

    public readonly struct RoomRetryEvaluation
    {
        public readonly string TargetId;
        public readonly bool CanRetry;
        public readonly RoomRetryBlockReason BlockReason;
        public readonly double RemainingWaitSeconds;
        public readonly bool HasNewClueSinceAnchor;
        public readonly bool HasContextChangeSinceAnchor;
        public readonly string Explanation;

        internal RoomRetryEvaluation(string targetId, bool canRetry,
            RoomRetryBlockReason blockReason, double remainingWaitSeconds,
            bool hasNewClueSinceAnchor, bool hasContextChangeSinceAnchor, string explanation)
        {
            TargetId = targetId ?? string.Empty;
            CanRetry = canRetry;
            BlockReason = blockReason;
            RemainingWaitSeconds = remainingWaitSeconds;
            HasNewClueSinceAnchor = hasNewClueSinceAnchor;
            HasContextChangeSinceAnchor = hasContextChangeSinceAnchor;
            Explanation = explanation ?? string.Empty;
        }
    }

    public readonly struct RoomThreadSnapshot
    {
        public readonly string TargetId;
        public readonly int Generation;
        public readonly RoomThreadStatus Status;
        public readonly string Reason;
        public readonly string InitialClue;
        public readonly string LatestClue;
        public readonly int ClueRevision;
        public readonly float Progress;
        public readonly int AttemptCount;
        public readonly bool HasAttempt;
        public readonly RoomAttemptRecord LastAttempt;
        public readonly RoomRetryCondition RetryCondition;
        public readonly double OpenedAt;
        public readonly double UpdatedAt;
        public readonly double LastAttemptAt;
        public readonly double LastProgressAt;
        public readonly double LastClueAt;
        public readonly double ClosedAt;
        public readonly double ElapsedSinceOpened;
        public readonly double ElapsedWithoutProgress;
        public readonly double ElapsedSinceLastAttempt;
        public readonly double OccludedSecondsWhileUnresolved;
        public readonly string DeferralReason;
        public readonly bool IsFocused;

        public bool IsUnresolved => Status == RoomThreadStatus.Open ||
            Status == RoomThreadStatus.Active || Status == RoomThreadStatus.Deferred;

        internal RoomThreadSnapshot(string targetId, int generation, RoomThreadStatus status,
            string reason, string initialClue, string latestClue, int clueRevision,
            float progress, int attemptCount, bool hasAttempt, RoomAttemptRecord lastAttempt,
            RoomRetryCondition retryCondition, double openedAt, double updatedAt,
            double lastAttemptAt, double lastProgressAt, double lastClueAt, double closedAt,
            double elapsedSinceOpened, double elapsedWithoutProgress,
            double elapsedSinceLastAttempt, double occludedSecondsWhileUnresolved,
            string deferralReason, bool isFocused)
        {
            TargetId = targetId;
            Generation = generation;
            Status = status;
            Reason = reason;
            InitialClue = initialClue;
            LatestClue = latestClue;
            ClueRevision = clueRevision;
            Progress = progress;
            AttemptCount = attemptCount;
            HasAttempt = hasAttempt;
            LastAttempt = lastAttempt;
            RetryCondition = retryCondition;
            OpenedAt = openedAt;
            UpdatedAt = updatedAt;
            LastAttemptAt = lastAttemptAt;
            LastProgressAt = lastProgressAt;
            LastClueAt = lastClueAt;
            ClosedAt = closedAt;
            ElapsedSinceOpened = elapsedSinceOpened;
            ElapsedWithoutProgress = elapsedWithoutProgress;
            ElapsedSinceLastAttempt = elapsedSinceLastAttempt;
            OccludedSecondsWhileUnresolved = occludedSecondsWhileUnresolved;
            DeferralReason = deferralReason;
            IsFocused = isFocused;
        }
    }

    // Separates momentary attention from unresolved questions/threads keyed by
    // opaque generic target identifiers (never object/prop names). Retains the
    // reason, real attempts and outcomes, explicit retry conditions, new clues,
    // and cancellations. Elapsed or occluded time never fabricates progress or
    // marks a thread resolved.
    public sealed partial class RoomThread
    {
        public const int DefaultMaxUnresolvedThreads = 16;
        public const int DefaultMaxClosedHistory = 32;
        public const int DefaultMaxAttemptsPerThread = 8;
        public const float MaxUnresolvedProgress = 0.99f;

        sealed class ThreadEntry
        {
            public string TargetId;
            public int Generation;
            public RoomThreadStatus Status;
            public string Reason;
            public string InitialClue;
            public string LatestClue;
            public int ClueRevision;
            public float Progress;
            public int AttemptCount;
            public bool HasAttempt;
            public RoomAttemptRecord LastAttempt;
            public readonly List<RoomAttemptRecord> Attempts = new List<RoomAttemptRecord>();
            public RoomRetryCondition RetryCondition;
            public double RetryAnchorTime;
            public int RetryAnchorClueRevision;
            public long RetryAnchorContextVersion;
            public double OpenedAt;
            public double UpdatedAt;
            public double LastAttemptAt = -1d;
            public double LastProgressAt = -1d;
            public double LastClueAt;
            public double ClosedAt = -1d;
            public double OccludedSeconds;
            public string DeferralReason = string.Empty;
        }

        struct TargetMeta
        {
            public int Generation;
            public bool Cancelled;
        }

        readonly int _maxUnresolved;
        readonly int _maxClosed;
        readonly int _maxAttemptsPerThread;
        readonly Dictionary<string, ThreadEntry> _unresolved =
            new Dictionary<string, ThreadEntry>(StringComparer.Ordinal);
        readonly Dictionary<string, ThreadEntry> _closed =
            new Dictionary<string, ThreadEntry>(StringComparer.Ordinal);
        readonly List<string> _closedOrder = new List<string>();
        readonly Dictionary<string, TargetMeta> _generations =
            new Dictionary<string, TargetMeta>(StringComparer.Ordinal);

        double _now;
        long _controlEpoch;
        long _contextVersion;
        bool _occluded;
        double _totalOccludedSeconds;
        bool _clockRegressed;

        bool _focusActive;
        string _focusTargetId = string.Empty;
        string _focusReason = string.Empty;
        double _focusSince;
        long _focusEpoch;

        public double Now => _now;
        public long ControlEpoch => _controlEpoch;
        public long ContextVersion => _contextVersion;
        public bool Occluded => _occluded;
        public double TotalOccludedSeconds => _totalOccludedSeconds;
        public bool ClockRegressed => _clockRegressed;
        public int UnresolvedCount => _unresolved.Count;
        public int ClosedCount => _closed.Count;

        public string ActiveThreadTargetId
        {
            get
            {
                foreach (var kv in _unresolved)
                {
                    if (kv.Value.Status == RoomThreadStatus.Active)
                        return kv.Key;
                }
                return null;
            }
        }

        public RoomFocusSnapshot CurrentFocus
        {
            get
            {
                if (!_focusActive) return RoomFocusSnapshot.None;
                double elapsed = _now > _focusSince ? _now - _focusSince : 0d;
                bool linked = _unresolved.ContainsKey(_focusTargetId);
                return new RoomFocusSnapshot(true, _focusTargetId, _focusReason, linked,
                    _focusSince, elapsed, _focusEpoch);
            }
        }

        public RoomThread(double initialNow = 0d, long initialEpoch = 0L,
            int maxUnresolvedThreads = DefaultMaxUnresolvedThreads,
            int maxClosedHistory = DefaultMaxClosedHistory,
            int maxAttemptsPerThread = DefaultMaxAttemptsPerThread)
        {
            if (!IsFinite(initialNow) || initialNow < 0d)
                throw new ArgumentOutOfRangeException(nameof(initialNow));
            if (maxUnresolvedThreads <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxUnresolvedThreads));
            if (maxClosedHistory <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxClosedHistory));
            if (maxAttemptsPerThread <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxAttemptsPerThread));

            _now = initialNow;
            _controlEpoch = initialEpoch;
            _maxUnresolved = maxUnresolvedThreads;
            _maxClosed = maxClosedHistory;
            _maxAttemptsPerThread = maxAttemptsPerThread;
        }

        // Advance monotonic time only. Never increments progress, never resolves
        // unresolved threads, and never fabricates attempts.
        public void AdvanceTo(double now)
        {
            if (!IsFinite(now)) return;
            if (now < _now)
            {
                _clockRegressed = true;
                return;
            }
            _clockRegressed = false;
            double delta = now - _now;
            _now = now;
            if (delta > 0d && _occluded)
            {
                _totalOccludedSeconds += delta;
                foreach (var entry in _unresolved.Values)
                    entry.OccludedSeconds += delta;
            }
        }

        public void AdvanceBy(double dt)
        {
            if (!IsFinite(dt) || dt <= 0d)
            {
                if (IsFinite(dt) && dt < 0d) _clockRegressed = true;
                return;
            }
            AdvanceTo(_now + dt);
        }

        // Visibility change only alters whether direct observation can proceed.
        // Becoming occluded parks any active thread without losing history and
        // clears transient visual focus; revealing never replays missed work.
        public void SetOccluded(bool occluded, double now)
        {
            if (!IsFinite(now)) return;
            AdvanceTo(now);
            if (_occluded == occluded) return;
            _occluded = occluded;
            if (occluded)
            {
                ClearFocusInternal();
                ParkActiveThread("occluded", RoomRetryCondition.OnVisible("occluded"));
            }
        }

        // Authority preemption immediately clears transient focus and parks any
        // active thread without cancelling it or fabricating progress.
        public void SetControlEpoch(long newEpoch, double now,
            string reason = "control-epoch-changed")
        {
            if (!IsFinite(now)) return;
            AdvanceTo(now);
            if (newEpoch == _controlEpoch) return;
            _controlEpoch = newEpoch;
            ClearFocusInternal();
            string note = NormalizeOrDefault(reason, "control-epoch-changed");
            ParkActiveThread(note, null);
        }

        public void NotifyContextChanged(double now)
        {
            if (!TryAdvanceWriteTime(now)) return;
            _contextVersion++;
        }

        public bool SetTransientFocus(string targetId, string reason, double now,
            long? expectedEpoch = null)
        {
            if (!EpochMatches(expectedEpoch) || !TryAdvanceWriteTime(now)) return false;
            string id = NormalizeId(targetId);
            if (id == null || _occluded) return false;

            string activeId = ActiveThreadTargetId;
            if (activeId != null && !string.Equals(activeId, id, StringComparison.Ordinal))
                ParkActiveThread("transient-focus", null);

            _focusActive = true;
            _focusTargetId = id;
            _focusReason = NormalizeOrDefault(reason, "transient-focus");
            _focusSince = _now;
            _focusEpoch = _controlEpoch;
            return true;
        }

        public void ClearFocus(double now)
        {
            if (!TryAdvanceWriteTime(now)) return;
            ClearFocusInternal();
        }

        // External interruption separates momentary redirection from unresolved
        // work: active work is parked with its reason/attempts preserved.
        public bool Interrupt(string reason, double now, string transientTargetId = null,
            long? expectedEpoch = null, RoomRetryCondition? overrideRetry = null)
        {
            if (!EpochMatches(expectedEpoch) || !TryAdvanceWriteTime(now)) return false;
            string note = NormalizeOrDefault(reason, "interrupted");
            ParkActiveThread(note, overrideRetry);

            string focusId = NormalizeId(transientTargetId);
            if (focusId != null && !_occluded)
            {
                _focusActive = true;
                _focusTargetId = focusId;
                _focusReason = note;
                _focusSince = _now;
                _focusEpoch = _controlEpoch;
            }
            else
            {
                ClearFocusInternal();
            }
            return true;
        }

        // Open a generic target thread. If the target is already unresolved,
        // existing attempts and progress are preserved (and a distinct clue
        // updates ClueRevision). If the target was cancelled, Open refuses to
        // resurrect it; callers must explicitly call Reopen for a new generation.
        public bool Open(string targetId, string reason, double now, string clue = null,
            RoomRetryCondition? initialRetry = null, bool activate = false,
            long? expectedEpoch = null)
        {
            return OpenInternal(targetId, reason, now, clue, initialRetry, activate,
                expectedEpoch, allowCancelledReopen: false);
        }

        public bool Reopen(string targetId, string reason, double now, string clue = null,
            RoomRetryCondition? initialRetry = null, bool activate = false,
            long? expectedEpoch = null)
        {
            return OpenInternal(targetId, reason, now, clue, initialRetry, activate,
                expectedEpoch, allowCancelledReopen: true);
        }

        bool OpenInternal(string targetId, string reason, double now, string clue,
            RoomRetryCondition? initialRetry, bool activate, long? expectedEpoch,
            bool allowCancelledReopen)
        {
            if (!EpochMatches(expectedEpoch) || !TryAdvanceWriteTime(now)) return false;
            string id = NormalizeId(targetId);
            string why = NormalizeId(reason);
            if (id == null || why == null) return false;
            string cleanClue = NormalizeOrDefault(clue, string.Empty);

            if (_unresolved.TryGetValue(id, out var existing))
            {
                if (!string.IsNullOrEmpty(cleanClue) &&
                    !string.Equals(cleanClue, existing.LatestClue, StringComparison.Ordinal))
                {
                    existing.LatestClue = cleanClue;
                    existing.ClueRevision++;
                    existing.LastClueAt = _now;
                    existing.UpdatedAt = _now;
                }
                if (activate && !_occluded)
                {
                    if (EvaluateEntryRetry(existing, _now, true).CanRetry)
                        ActivateEntry(existing);
                }
                return true;
            }

            if (_generations.TryGetValue(id, out var meta) && meta.Cancelled && !allowCancelledReopen)
                return false;

            if (_closed.TryGetValue(id, out var closedEntry))
            {
                if (closedEntry.Status == RoomThreadStatus.Cancelled && !allowCancelledReopen)
                    return false;
                RemoveClosed(id);
            }

            if (_unresolved.Count >= _maxUnresolved)
                return false;

            int gen = meta.Generation + 1;
            _generations[id] = new TargetMeta { Generation = gen, Cancelled = false };

            var retry = initialRetry ?? RoomRetryCondition.Immediate(requireVisible: true);
            var entry = new ThreadEntry
            {
                TargetId = id,
                Generation = gen,
                Status = RoomThreadStatus.Open,
                Reason = why,
                InitialClue = cleanClue,
                LatestClue = cleanClue,
                ClueRevision = string.IsNullOrEmpty(cleanClue) ? 0 : 1,
                Progress = 0f,
                RetryCondition = retry,
                RetryAnchorTime = _now,
                RetryAnchorClueRevision = string.IsNullOrEmpty(cleanClue) ? 0 : 1,
                RetryAnchorContextVersion = _contextVersion,
                OpenedAt = _now,
                UpdatedAt = _now,
                LastClueAt = string.IsNullOrEmpty(cleanClue) ? -1d : _now
            };
            _unresolved[id] = entry;

            if (activate && !_occluded)
                ActivateEntry(entry);
            return true;
        }

        public bool TryResume(string targetId, double now, bool targetVisible,
            out RoomRetryEvaluation evaluation, long? expectedEpoch = null)
        {
            if (!IsFinite(now))
            {
                evaluation = new RoomRetryEvaluation(targetId, false,
                    RoomRetryBlockReason.NotFound, 0d, false, false, "non-finite timestamp");
                return false;
            }
            if (!TryAdvanceWriteTime(now))
            {
                evaluation = new RoomRetryEvaluation(NormalizeId(targetId), false,
                    RoomRetryBlockReason.RetryDisabled, 0d, false, false, "stale timestamp");
                return false;
            }
            string id = NormalizeId(targetId);
            if (!EpochMatches(expectedEpoch))
            {
                evaluation = new RoomRetryEvaluation(id, false,
                    RoomRetryBlockReason.RetryDisabled, 0d, false, false, "stale control epoch");
                return false;
            }
            evaluation = EvaluateRetry(id, _now, targetVisible);
            if (!evaluation.CanRetry || id == null || !_unresolved.TryGetValue(id, out var entry))
                return false;

            ActivateEntry(entry);
            return true;
        }

        public bool Defer(string targetId, string reason, double now,
            RoomRetryCondition retryCondition, long? expectedEpoch = null)
        {
            if (!EpochMatches(expectedEpoch) || !TryAdvanceWriteTime(now)) return false;
            string id = NormalizeId(targetId);
            if (id == null || !_unresolved.TryGetValue(id, out var entry)) return false;

            entry.Status = RoomThreadStatus.Deferred;
            entry.DeferralReason = NormalizeOrDefault(reason, "deferred");
            entry.RetryCondition = retryCondition;
            entry.RetryAnchorTime = _now;
            entry.RetryAnchorClueRevision = entry.ClueRevision;
            entry.RetryAnchorContextVersion = _contextVersion;
            entry.UpdatedAt = _now;
            if (_focusActive && string.Equals(_focusTargetId, id, StringComparison.Ordinal))
                ClearFocusInternal();
            return true;
        }

        // Records a real attempt and its observed outcome. While occluded,
        // Progressed and Resolved outcomes are refused so unobserved work
        // cannot be fabricated.
        public bool RecordAttempt(string targetId, string actionTag, RoomAttemptOutcome outcome,
            double now, float observedProgressDelta = 0f, RoomRetryCondition? nextRetry = null,
            string observation = null, long? expectedEpoch = null)
        {
            if (!IsFinite(observedProgressDelta) || observedProgressDelta < 0f ||
                !EpochMatches(expectedEpoch) || !TryAdvanceWriteTime(now))
                return false;
            if (outcome == RoomAttemptOutcome.None) return false;

            string id = NormalizeId(targetId);
            string tag = NormalizeId(actionTag);
            if (id == null || tag == null || !_unresolved.TryGetValue(id, out var entry))
                return false;

            if (_occluded && (outcome == RoomAttemptOutcome.Progressed ||
                outcome == RoomAttemptOutcome.Resolved))
                return false;

            float appliedDelta = 0f;
            if (outcome == RoomAttemptOutcome.Resolved)
            {
                appliedDelta = Math.Max(0f, 1f - entry.Progress);
                entry.Progress = 1f;
                entry.LastProgressAt = _now;
            }
            else if (outcome == RoomAttemptOutcome.Progressed)
            {
                float clamped = Clamp01(observedProgressDelta);
                float next = Math.Min(MaxUnresolvedProgress, entry.Progress + clamped);
                appliedDelta = Math.Max(0f, next - entry.Progress);
                entry.Progress = next;
                if (appliedDelta > 0f) entry.LastProgressAt = _now;
            }

            RoomRetryCondition retry = nextRetry ?? DefaultRetryAfter(outcome);
            string obs = NormalizeOrDefault(observation, string.Empty);

            entry.AttemptCount++;
            var record = new RoomAttemptRecord(entry.AttemptCount, tag, outcome,
                appliedDelta, entry.Progress, _now, _controlEpoch, obs, retry);
            entry.HasAttempt = true;
            entry.LastAttempt = record;
            entry.LastAttemptAt = _now;
            entry.UpdatedAt = _now;
            entry.Attempts.Add(record);
            if (entry.Attempts.Count > _maxAttemptsPerThread)
                entry.Attempts.RemoveAt(0);

            if (outcome == RoomAttemptOutcome.Resolved)
            {
                entry.Status = RoomThreadStatus.Resolved;
                entry.RetryCondition = RoomRetryCondition.Never("resolved");
                entry.ClosedAt = _now;
                entry.DeferralReason = obs;
                _generations[id] = new TargetMeta { Generation = entry.Generation, Cancelled = false };
                if (_focusActive && string.Equals(_focusTargetId, id, StringComparison.Ordinal))
                    ClearFocusInternal();
                MoveToClosed(entry);
                return true;
            }

            entry.RetryCondition = retry;
            entry.RetryAnchorTime = _now;
            entry.RetryAnchorClueRevision = entry.ClueRevision;
            entry.RetryAnchorContextVersion = _contextVersion;

            if (outcome == RoomAttemptOutcome.Progressed &&
                retry.Trigger == RoomRetryTrigger.Immediate && !_occluded)
            {
                entry.Status = entry.Status == RoomThreadStatus.Active
                    ? RoomThreadStatus.Active
                    : RoomThreadStatus.Open;
                entry.DeferralReason = string.Empty;
            }
            else
            {
                entry.Status = RoomThreadStatus.Deferred;
                entry.DeferralReason = string.IsNullOrEmpty(obs)
                    ? outcome.ToString().ToLowerInvariant()
                    : obs;
            }
            return true;
        }

        // Updates a thread with a new clue. Identical clues do not increment
        // ClueRevision so stale repeats cannot bypass OnNewClue retry gates.
        // Out-of-order past timestamps are rejected. Clues never add progress
        // and never resurrect cancelled or resolved work.
        public bool RecordClue(string targetId, string clue, double now,
            string reasonUpdate = null, long? expectedEpoch = null)
        {
            if (!EpochMatches(expectedEpoch) || !TryAdvanceWriteTime(now)) return false;
            string id = NormalizeId(targetId);
            string cleanClue = NormalizeId(clue);
            if (id == null || cleanClue == null || !_unresolved.TryGetValue(id, out var entry))
                return false;

            bool changed = !string.Equals(cleanClue, entry.LatestClue, StringComparison.Ordinal);
            if (changed)
            {
                entry.LatestClue = cleanClue;
                entry.ClueRevision++;
                entry.LastClueAt = _now;
                entry.UpdatedAt = _now;
            }
            string cleanReason = NormalizeId(reasonUpdate);
            if (cleanReason != null)
            {
                entry.Reason = cleanReason;
                entry.UpdatedAt = _now;
            }
            return changed;
        }

        // Explicitly cancels a target thread so it is never chased again, even
        // after bounded closed-history eviction. Clears matching transient focus.
        public bool Cancel(string targetId, string reason, double now, long? expectedEpoch = null)
        {
            if (!EpochMatches(expectedEpoch) || !TryAdvanceWriteTime(now)) return false;
            string id = NormalizeId(targetId);
            if (id == null) return false;

            if (_focusActive && string.Equals(_focusTargetId, id, StringComparison.Ordinal))
                ClearFocusInternal();

            if (!_unresolved.TryGetValue(id, out var entry))
                return false;

            entry.Status = RoomThreadStatus.Cancelled;
            entry.RetryCondition = RoomRetryCondition.Never("cancelled");
            entry.ClosedAt = _now;
            entry.UpdatedAt = _now;
            entry.DeferralReason = NormalizeOrDefault(reason, "cancelled");
            _generations[id] = new TargetMeta { Generation = entry.Generation, Cancelled = true };
            MoveToClosed(entry);
            return true;
        }

        public int CancelAll(string reason, double now, long? expectedEpoch = null)
        {
            if (!EpochMatches(expectedEpoch) || !TryAdvanceWriteTime(now)) return 0;
            string note = NormalizeOrDefault(reason, "cancelled");
            ClearFocusInternal();
            if (_unresolved.Count == 0) return 0;

            var list = new List<ThreadEntry>(_unresolved.Values);
            for (int i = 0; i < list.Count; i++)
            {
                var entry = list[i];
                entry.Status = RoomThreadStatus.Cancelled;
                entry.RetryCondition = RoomRetryCondition.Never("cancelled");
                entry.ClosedAt = _now;
                entry.UpdatedAt = _now;
                entry.DeferralReason = note;
                _generations[entry.TargetId] = new TargetMeta
                {
                    Generation = entry.Generation,
                    Cancelled = true
                };
                MoveToClosed(entry);
            }
            return list.Count;
        }

        public bool TryGetThread(string targetId, out RoomThreadSnapshot snapshot)
        {
            string id = NormalizeId(targetId);
            if (id != null)
            {
                if (_unresolved.TryGetValue(id, out var open))
                {
                    snapshot = ToSnapshot(open, _now);
                    return true;
                }
                if (_closed.TryGetValue(id, out var closed))
                {
                    snapshot = ToSnapshot(closed, _now);
                    return true;
                }
            }
            snapshot = default;
            return false;
        }

        public bool TryGetAttemptHistory(string targetId, out RoomAttemptRecord[] attempts)
        {
            string id = NormalizeId(targetId);
            if (id != null)
            {
                if (_unresolved.TryGetValue(id, out var open))
                {
                    attempts = open.Attempts.ToArray();
                    return true;
                }
                if (_closed.TryGetValue(id, out var closed))
                {
                    attempts = closed.Attempts.ToArray();
                    return true;
                }
            }
            attempts = Array.Empty<RoomAttemptRecord>();
            return false;
        }

        public RoomThreadSnapshot[] GetUnresolvedThreads()
        {
            if (_unresolved.Count == 0) return Array.Empty<RoomThreadSnapshot>();
            var list = new List<ThreadEntry>(_unresolved.Values);
            list.Sort((a, b) =>
            {
                int activeCmp = (b.Status == RoomThreadStatus.Active ? 1 : 0)
                    .CompareTo(a.Status == RoomThreadStatus.Active ? 1 : 0);
                if (activeCmp != 0) return activeCmp;
                int updCmp = b.UpdatedAt.CompareTo(a.UpdatedAt);
                if (updCmp != 0) return updCmp;
                return string.CompareOrdinal(a.TargetId, b.TargetId);
            });
            var result = new RoomThreadSnapshot[list.Count];
            for (int i = 0; i < list.Count; i++)
                result[i] = ToSnapshot(list[i], _now);
            return result;
        }

        public RoomRetryEvaluation EvaluateRetry(string targetId, double now,
            bool targetVisible = true)
        {
            double evalNow = IsFinite(now) && now > _now ? now : _now;
            string id = NormalizeId(targetId);
            if (id == null)
            {
                return new RoomRetryEvaluation(string.Empty, false, RoomRetryBlockReason.NotFound,
                    0d, false, false, "invalid target id");
            }
            if (_unresolved.TryGetValue(id, out var open))
                return EvaluateEntryRetry(open, evalNow, targetVisible);
            if (_closed.TryGetValue(id, out var closed))
            {
                var block = closed.Status == RoomThreadStatus.Cancelled
                    ? RoomRetryBlockReason.Cancelled
                    : RoomRetryBlockReason.Resolved;
                string why = closed.Status == RoomThreadStatus.Cancelled
                    ? "target cancelled (" + closed.DeferralReason + "); do not pursue"
                    : "target already resolved";
                return new RoomRetryEvaluation(id, false, block, 0d, false, false, why);
            }
            if (_generations.TryGetValue(id, out var meta) && meta.Cancelled)
            {
                return new RoomRetryEvaluation(id, false, RoomRetryBlockReason.Cancelled,
                    0d, false, false, "target cancelled (archived); do not pursue");
            }
            return new RoomRetryEvaluation(id, false, RoomRetryBlockReason.NotFound,
                0d, false, false, "thread not found");
        }

        // Selects the best retry-eligible unresolved thread without ever
        // selecting cancelled, resolved, occluded, or gate-blocked entries.
        public bool TrySelectNextCandidate(double now, Func<string, bool> isTargetVisible,
            out RoomThreadSnapshot candidate, out RoomRetryEvaluation evaluation)
        {
            if (!IsFinite(now))
            {
                candidate = default;
                evaluation = default;
                return false;
            }
            AdvanceTo(now);
            ThreadEntry best = null;
            RoomRetryEvaluation bestEval = default;
            double bestScore = double.NegativeInfinity;

            foreach (var entry in _unresolved.Values)
            {
                bool visible = isTargetVisible == null || isTargetVisible(entry.TargetId);
                var eval = EvaluateEntryRetry(entry, _now, visible);
                if (!eval.CanRetry) continue;

                double score = 0d;
                if (eval.HasNewClueSinceAnchor) score += 100d;
                if (entry.Status == RoomThreadStatus.Active) score += 20d;
                score += entry.Progress * 10d;
                if (!entry.HasAttempt) score += 5d;
                else score -= entry.AttemptCount * 0.5d;

                if (best == null || score > bestScore ||
                    (Math.Abs(score - bestScore) < 1e-9 && entry.OpenedAt < best.OpenedAt) ||
                    (Math.Abs(score - bestScore) < 1e-9 && entry.OpenedAt == best.OpenedAt &&
                        string.CompareOrdinal(entry.TargetId, best.TargetId) < 0))
                {
                    best = entry;
                    bestEval = eval;
                    bestScore = score;
                }
            }

            if (best == null)
            {
                candidate = default;
                evaluation = default;
                return false;
            }
            candidate = ToSnapshot(best, _now);
            evaluation = bestEval;
            return true;
        }

        public string Explain(string targetId, double now, bool targetVisible = true)
        {
            double evalNow = IsFinite(now) && now > _now ? now : _now;
            string id = NormalizeId(targetId);
            if (id == null) return "target=<invalid> status=NotFound";

            ThreadEntry entry;
            if (!_unresolved.TryGetValue(id, out entry) && !_closed.TryGetValue(id, out entry))
            {
                if (_generations.TryGetValue(id, out var meta) && meta.Cancelled)
                    return "target=" + id + " gen=" + meta.Generation +
                        " status=Cancelled note=archived canRetry=false(Cancelled)";
                return "target=" + id + " status=NotFound";
            }

            var snap = ToSnapshot(entry, evalNow);
            var eval = EvaluateRetry(id, evalNow, targetVisible);
            var sb = new StringBuilder(192);
            sb.Append("target=").Append(snap.TargetId);
            sb.Append(" gen=").Append(snap.Generation);
            sb.Append(" status=").Append(snap.Status);
            sb.Append(" reason=").Append(snap.Reason);
            if (!string.IsNullOrEmpty(snap.LatestClue))
                sb.Append(" clue=").Append(snap.LatestClue).Append("(r").Append(snap.ClueRevision).Append(')');
            sb.AppendFormat(CultureInfo.InvariantCulture, " progress={0:0.##}", snap.Progress);
            sb.Append(" attempts=").Append(snap.AttemptCount);
            if (snap.HasAttempt)
            {
                sb.Append(" last=").Append(snap.LastAttempt.ActionTag)
                    .Append("->").Append(snap.LastAttempt.Outcome);
                if (!string.IsNullOrEmpty(snap.LastAttempt.Observation))
                    sb.Append('(').Append(snap.LastAttempt.Observation).Append(')');
            }
            if (!string.IsNullOrEmpty(snap.DeferralReason))
                sb.Append(" note=").Append(snap.DeferralReason);
            sb.AppendFormat(CultureInfo.InvariantCulture, " noProgress={0:0.#}s occluded={1:0.#}s",
                snap.ElapsedWithoutProgress, snap.OccludedSecondsWhileUnresolved);
            sb.Append(" retry=").Append(snap.RetryCondition.Describe());
            sb.Append(" canRetry=").Append(eval.CanRetry ? "true" : "false(" + eval.BlockReason + ")");
            return sb.ToString();
        }

        public string ExplainSummary(double now)
        {
            double evalNow = IsFinite(now) && now > _now ? now : _now;
            var sb = new StringBuilder(256);
            sb.AppendFormat(CultureInfo.InvariantCulture,
                "now={0:0.#}s occluded={1} focus={2} unresolved={3}",
                evalNow,
                _occluded ? "true" : "false",
                _focusActive ? _focusTargetId + "(" + _focusReason + ")" : "none",
                _unresolved.Count);
            var list = GetUnresolvedThreads();
            for (int i = 0; i < list.Length; i++)
            {
                sb.Append(" | ").Append(Explain(list[i].TargetId, evalNow, !_occluded));
            }
            return sb.ToString();
        }

        RoomRetryEvaluation EvaluateEntryRetry(ThreadEntry entry, double evalNow,
            bool targetVisible)
        {
            var cond = entry.RetryCondition;
            bool hasNewClue = entry.ClueRevision > entry.RetryAnchorClueRevision;
            bool hasContextChange = _contextVersion > entry.RetryAnchorContextVersion;

            if (cond.Trigger == RoomRetryTrigger.Never)
            {
                return new RoomRetryEvaluation(entry.TargetId, false,
                    RoomRetryBlockReason.RetryDisabled, 0d, hasNewClue, hasContextChange,
                    "retry disabled (" + cond.Describe() + ")");
            }

            if (cond.RequireVisible)
            {
                if (_occluded)
                {
                    return new RoomRetryEvaluation(entry.TargetId, false,
                        RoomRetryBlockReason.Occluded, 0d, hasNewClue, hasContextChange,
                        "occluded; cannot observe target");
                }
                if (!targetVisible)
                {
                    return new RoomRetryEvaluation(entry.TargetId, false,
                        RoomRetryBlockReason.TargetNotVisible, 0d, hasNewClue, hasContextChange,
                        "target not visible");
                }
            }

            switch (cond.Trigger)
            {
                case RoomRetryTrigger.Immediate:
                case RoomRetryTrigger.VisibilityRestored:
                    return new RoomRetryEvaluation(entry.TargetId, true,
                        RoomRetryBlockReason.None, 0d, hasNewClue, hasContextChange,
                        "ready to retry");

                case RoomRetryTrigger.Cooldown:
                    if (cond.AllowEarlyOnNewClue && hasNewClue)
                    {
                        return new RoomRetryEvaluation(entry.TargetId, true,
                            RoomRetryBlockReason.None, 0d, true, hasContextChange,
                            "new clue arrived; eligible before cooldown");
                    }
                    double elapsed = evalNow > entry.RetryAnchorTime ? evalNow - entry.RetryAnchorTime : 0d;
                    double remaining = cond.MinWaitSeconds - elapsed;
                    if (remaining > 1e-9)
                    {
                        return new RoomRetryEvaluation(entry.TargetId, false,
                            RoomRetryBlockReason.CooldownRemaining, remaining, hasNewClue,
                            hasContextChange,
                            string.Format(CultureInfo.InvariantCulture,
                                "cooldown {0:0.#}s remaining", remaining));
                    }
                    return new RoomRetryEvaluation(entry.TargetId, true,
                        RoomRetryBlockReason.None, 0d, hasNewClue, hasContextChange,
                        "cooldown elapsed; eligible to retry (unresolved until observed)");

                case RoomRetryTrigger.NewClue:
                    if (hasNewClue)
                    {
                        return new RoomRetryEvaluation(entry.TargetId, true,
                            RoomRetryBlockReason.None, 0d, true, hasContextChange,
                            "new clue arrived; eligible to retry");
                    }
                    return new RoomRetryEvaluation(entry.TargetId, false,
                        RoomRetryBlockReason.WaitingForNewClue, 0d, false, hasContextChange,
                        "waiting for a new clue");

                case RoomRetryTrigger.ContextChange:
                    if (hasContextChange || (cond.AllowEarlyOnNewClue && hasNewClue))
                    {
                        return new RoomRetryEvaluation(entry.TargetId, true,
                            RoomRetryBlockReason.None, 0d, hasNewClue, hasContextChange,
                            hasContextChange ? "context changed; eligible to retry"
                                : "new clue arrived; eligible to retry");
                    }
                    return new RoomRetryEvaluation(entry.TargetId, false,
                        RoomRetryBlockReason.WaitingForContextChange, 0d, false, false,
                        "waiting for context change");

                default:
                    return new RoomRetryEvaluation(entry.TargetId, false,
                        RoomRetryBlockReason.RetryDisabled, 0d, hasNewClue, hasContextChange,
                        "retry disabled");
            }
        }

        void ActivateEntry(ThreadEntry entry)
        {
            foreach (var other in _unresolved.Values)
            {
                if (!ReferenceEquals(other, entry) && other.Status == RoomThreadStatus.Active)
                {
                    other.Status = RoomThreadStatus.Deferred;
                    other.DeferralReason = "yielded-to-other-thread";
                    other.UpdatedAt = _now;
                }
            }
            entry.Status = RoomThreadStatus.Active;
            entry.DeferralReason = string.Empty;
            entry.UpdatedAt = _now;
            _focusActive = true;
            _focusTargetId = entry.TargetId;
            _focusReason = entry.Reason;
            _focusSince = _now;
            _focusEpoch = _controlEpoch;
        }

        void ParkActiveThread(string reason, RoomRetryCondition? overrideRetry)
        {
            foreach (var entry in _unresolved.Values)
            {
                if (entry.Status != RoomThreadStatus.Active) continue;
                entry.Status = RoomThreadStatus.Deferred;
                entry.DeferralReason = reason;
                entry.UpdatedAt = _now;
                if (overrideRetry.HasValue)
                {
                    entry.RetryCondition = overrideRetry.Value;
                    entry.RetryAnchorTime = _now;
                    entry.RetryAnchorClueRevision = entry.ClueRevision;
                    entry.RetryAnchorContextVersion = _contextVersion;
                }
            }
        }

        void ClearFocusInternal()
        {
            _focusActive = false;
            _focusTargetId = string.Empty;
            _focusReason = string.Empty;
            _focusSince = 0d;
            _focusEpoch = _controlEpoch;
        }

        void MoveToClosed(ThreadEntry entry)
        {
            _unresolved.Remove(entry.TargetId);
            RemoveClosed(entry.TargetId);
            _closed[entry.TargetId] = entry;
            _closedOrder.Add(entry.TargetId);
            while (_closedOrder.Count > _maxClosed)
            {
                string oldest = _closedOrder[0];
                _closedOrder.RemoveAt(0);
                _closed.Remove(oldest);
            }
        }

        void RemoveClosed(string id)
        {
            if (_closed.Remove(id))
                _closedOrder.Remove(id);
        }

        RoomThreadSnapshot ToSnapshot(ThreadEntry entry, double evalNow)
        {
            double refEnd = entry.ClosedAt != -1d ? entry.ClosedAt : evalNow;
            double sinceOpened = refEnd > entry.OpenedAt ? refEnd - entry.OpenedAt : 0d;
            double progressAnchor = entry.LastProgressAt != -1d ? entry.LastProgressAt : entry.OpenedAt;
            double withoutProgress = refEnd > progressAnchor ? refEnd - progressAnchor : 0d;
            double sinceAttempt = entry.HasAttempt
                ? (refEnd > entry.LastAttemptAt ? refEnd - entry.LastAttemptAt : 0d)
                : -1d;
            bool isFocused = _focusActive &&
                string.Equals(_focusTargetId, entry.TargetId, StringComparison.Ordinal);

            double extraOccluded = (_occluded && entry.ClosedAt < 0d && evalNow > _now)
                ? (evalNow - _now)
                : 0d;

            return new RoomThreadSnapshot(
                entry.TargetId, entry.Generation, entry.Status, entry.Reason,
                entry.InitialClue, entry.LatestClue, entry.ClueRevision,
                entry.Progress, entry.AttemptCount, entry.HasAttempt, entry.LastAttempt,
                entry.RetryCondition, entry.OpenedAt, entry.UpdatedAt,
                entry.LastAttemptAt, entry.LastProgressAt, entry.LastClueAt, entry.ClosedAt,
                sinceOpened, withoutProgress, sinceAttempt, entry.OccludedSeconds + extraOccluded,
                entry.DeferralReason, isFocused);
        }

        static RoomRetryCondition DefaultRetryAfter(RoomAttemptOutcome outcome)
        {
            switch (outcome)
            {
                case RoomAttemptOutcome.Progressed:
                    return RoomRetryCondition.Immediate(requireVisible: true);
                case RoomAttemptOutcome.Interrupted:
                    return RoomRetryCondition.Immediate(requireVisible: true, "interrupted");
                case RoomAttemptOutcome.Blocked:
                    return RoomRetryCondition.OnContextChange(requireVisible: true,
                        allowEarlyOnNewClue: true, "blocked");
                case RoomAttemptOutcome.NoProgress:
                case RoomAttemptOutcome.Failed:
                    return RoomRetryCondition.OnNewClue(requireVisible: true,
                        outcome.ToString().ToLowerInvariant());
                default:
                    return RoomRetryCondition.Never();
            }
        }

        bool TryAdvanceWriteTime(double now)
        {
            if (!IsFinite(now)) return false;
            if (now < _now)
            {
                _clockRegressed = true;
                return false;
            }
            AdvanceTo(now);
            return true;
        }

        bool EpochMatches(long? expectedEpoch)
            => !expectedEpoch.HasValue || expectedEpoch.Value == _controlEpoch;

        static string NormalizeId(string value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        static string NormalizeOrDefault(string value, string fallback)
            => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

        static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        static float Clamp01(float v) => v <= 0f ? 0f : (v >= 1f ? 1f : v);
    }
}
#endif
