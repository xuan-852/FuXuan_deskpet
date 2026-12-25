#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace FuXuanPet.Core.M4
{
    // S01 shared minimal episode contract for the four layers (S02 World, S03 Soul,
    // S04 Body, S05 Conversation). Pure value DTOs + pure validators/reducers.
    // No file I/O, no static mutable collections, no parallel memory store:
    // authority stays in Bridge (ControlEpoch), RoomBalance.Questions (RoomThread),
    // BodyPoseCommit (posture), and C04 ArtifactStore (consented artifacts).

    [DataContract]
    public enum EpisodeLayer
    {
        [EnumMember(Value = "world")] World = 0,
        [EnumMember(Value = "soul")] Soul = 1,
        [EnumMember(Value = "body")] Body = 2,
        [EnumMember(Value = "conversation")] Conversation = 3
    }

    [DataContract]
    public enum EpisodeStatus
    {
        [EnumMember(Value = "planned")] Planned = 0,
        [EnumMember(Value = "in-progress")] InProgress = 1,
        [EnumMember(Value = "deferred")] Deferred = 2,
        [EnumMember(Value = "completed")] Completed = 3,
        [EnumMember(Value = "failed")] Failed = 4,
        [EnumMember(Value = "cancelled")] Cancelled = 5,
        [EnumMember(Value = "expired")] Expired = 6
    }

    [DataContract]
    public enum EpisodeOutcomeKind
    {
        [EnumMember(Value = "none")] None = 0,
        [EnumMember(Value = "succeeded")] Succeeded = 1,
        [EnumMember(Value = "unchanged")] Unchanged = 2,
        [EnumMember(Value = "failed")] Failed = 3,
        [EnumMember(Value = "withdrawn")] Withdrawn = 4
    }

    [DataContract]
    public enum EpisodeSelectionState
    {
        [EnumMember(Value = "selected")] Selected = 0,
        [EnumMember(Value = "not-selected")] NotSelected = 1,
        [EnumMember(Value = "preempted")] Preempted = 2,
        [EnumMember(Value = "abandoned")] Abandoned = 3
    }

    [DataContract]
    public sealed class EpisodeRecord
    {
        [DataMember(Order = 1, Name = "schemaVersion")] public string SchemaVersion = EpisodeContract.SchemaVersion;
        [DataMember(Order = 2, Name = "episodeId")] public string EpisodeId = string.Empty;
        [DataMember(Order = 3, Name = "threadTargetId")] public string ThreadTargetId = string.Empty;
        [DataMember(Order = 4, Name = "threadGeneration")] public int ThreadGeneration = 1;
        [DataMember(Order = 5, Name = "supersedesEpisodeId")] public string SupersedesEpisodeId = string.Empty;
        [DataMember(Order = 6, Name = "controlEpoch")] public long ControlEpoch;
        [DataMember(Order = 7, Name = "revision")] public int Revision;
        [DataMember(Order = 8, Name = "status")] public EpisodeStatus Status = EpisodeStatus.Planned;
        [DataMember(Order = 9, Name = "outcome")] public EpisodeOutcomeKind Outcome = EpisodeOutcomeKind.None;
        [DataMember(Order = 10, Name = "withdrawn")] public bool Withdrawn;
        [DataMember(Order = 11, Name = "reason")] public string Reason = string.Empty;
        [DataMember(Order = 12, Name = "expectedOutcome")] public string ExpectedOutcome = string.Empty;
        [DataMember(Order = 13, Name = "planNote")] public string PlanNote = string.Empty;
        [DataMember(Order = 14, Name = "hypothesisNote")] public string HypothesisNote = string.Empty;
        [DataMember(Order = 15, Name = "attitudeTag")] public string AttitudeTag = string.Empty;
        [DataMember(Order = 16, Name = "engagement")] public float Engagement = 0.5f;
        [DataMember(Order = 17, Name = "selection")] public EpisodeSelectionState Selection = EpisodeSelectionState.Selected;
        [DataMember(Order = 18, Name = "progress")] public float Progress;
        [DataMember(Order = 19, Name = "attemptCount")] public int AttemptCount;
        [DataMember(Order = 20, Name = "blocker")] public string Blocker = string.Empty;
        [DataMember(Order = 21, Name = "bodyPhase")] public string BodyPhase = "idle";
        [DataMember(Order = 22, Name = "bodyCommitCount")] public int BodyCommitCount;
        [DataMember(Order = 23, Name = "observedFact")] public string ObservedFact = string.Empty;
        [DataMember(Order = 24, Name = "beforeSignature")] public string BeforeSignature = string.Empty;
        [DataMember(Order = 25, Name = "afterSignature")] public string AfterSignature = string.Empty;
        [DataMember(Order = 26, Name = "artifactId")] public string ArtifactId = string.Empty;
        [DataMember(Order = 27, Name = "verifiedByAuthority")] public bool VerifiedByAuthority;
        [DataMember(Order = 28, Name = "openedAtSeconds")] public double OpenedAtSeconds;
        [DataMember(Order = 29, Name = "updatedAtSeconds")] public double UpdatedAtSeconds;
        [DataMember(Order = 30, Name = "expiresAtSeconds")] public double ExpiresAtSeconds = 300d;
        [DataMember(Order = 31, Name = "recentReportIds")] public List<string> RecentReportIds = new List<string>();

        [IgnoreDataMember]
        public bool IsTerminal => EpisodeContract.IsTerminal(Status);
    }

    // Layer report packet. Null optional fields leave the corresponding field untouched.
    [DataContract]
    public sealed class EpisodeReport
    {
        [DataMember(Order = 1, Name = "reportId")] public string ReportId = string.Empty;
        [DataMember(Order = 2, Name = "episodeId")] public string EpisodeId = string.Empty;
        [DataMember(Order = 3, Name = "threadGeneration")] public int? ThreadGeneration;
        [DataMember(Order = 4, Name = "sourceLayer")] public EpisodeLayer SourceLayer = EpisodeLayer.World;
        [DataMember(Order = 5, Name = "controlEpoch")] public long ControlEpoch;
        [DataMember(Order = 6, Name = "baseRevision")] public int BaseRevision;
        [DataMember(Order = 7, Name = "reportedAtSeconds")] public double ReportedAtSeconds;
        [DataMember(Order = 8, Name = "status")] public EpisodeStatus? Status;
        [DataMember(Order = 9, Name = "outcome")] public EpisodeOutcomeKind? Outcome;
        [DataMember(Order = 10, Name = "progress")] public float? Progress;
        [DataMember(Order = 11, Name = "attemptDelta")] public int? AttemptDelta;
        [DataMember(Order = 12, Name = "blocker")] public string Blocker;
        [DataMember(Order = 13, Name = "planNote")] public string PlanNote;
        [DataMember(Order = 14, Name = "hypothesisNote")] public string HypothesisNote;
        [DataMember(Order = 15, Name = "attitudeTag")] public string AttitudeTag;
        [DataMember(Order = 16, Name = "engagement")] public float? Engagement;
        [DataMember(Order = 17, Name = "selection")] public EpisodeSelectionState? Selection;
        [DataMember(Order = 18, Name = "bodyPhase")] public string BodyPhase;
        [DataMember(Order = 19, Name = "bodyCommitDelta")] public int? BodyCommitDelta;
        [DataMember(Order = 20, Name = "observedFact")] public string ObservedFact;
        [DataMember(Order = 21, Name = "beforeSignature")] public string BeforeSignature;
        [DataMember(Order = 22, Name = "afterSignature")] public string AfterSignature;
        [DataMember(Order = 23, Name = "artifactId")] public string ArtifactId;
        [DataMember(Order = 24, Name = "verifiedByAuthority")] public bool? VerifiedByAuthority;
    }

    public enum EpisodeRejectReason
    {
        None = 0,
        Disabled = 1,
        InvalidInput = 2,
        EpisodeWithdrawn = 3,
        MismatchedEpisodeId = 4,
        MismatchedGeneration = 5,
        StaleControlEpoch = 6,
        FutureControlEpoch = 7,
        RevisionConflict = 8,
        DuplicateReport = 9,
        OutOfOrderTime = 10,
        ExpiredDeadline = 11,
        TerminalImmutable = 12,
        UnverifiedCompletion = 13,
        LayerForbidden = 14,
        InvalidTransition = 15
    }

    public sealed class EpisodeApplyResult
    {
        public readonly bool Accepted;
        public readonly EpisodeRecord Record;
        public readonly EpisodeRejectReason Reason;
        public readonly string Detail;

        public EpisodeApplyResult(bool accepted, EpisodeRecord record, EpisodeRejectReason reason, string detail)
        {
            Accepted = accepted;
            Record = record;
            Reason = reason;
            Detail = detail ?? string.Empty;
        }
    }

    // Master switch, isolation and persistence/withdrawal gates. Pure checks: never touches disk.
    public sealed class EpisodeGateOptions
    {
        public bool Enabled { get; set; }
        public bool IsolationMode { get; set; }
        public bool AllowPersistence { get; set; }
        public string DataRoot { get; set; }

        public static EpisodeGateOptions Disabled() => new EpisodeGateOptions
        {
            Enabled = false,
            IsolationMode = true,
            AllowPersistence = false,
            DataRoot = string.Empty
        };

        // Default for tests and experiments: in-memory only until an isolated DataRoot is explicitly supplied.
        public static EpisodeGateOptions IsolatedDefault() => new EpisodeGateOptions
        {
            Enabled = true,
            IsolationMode = true,
            AllowPersistence = true,
            DataRoot = string.Empty
        };

        public bool CanPersist(out string why) => EpisodeContract.CanPersist(this, out why);
    }

    public static class EpisodeContract
    {
        public const string SchemaVersion = "fx.episode.v1";
        public const int MaxRecentReportIds = 16;
        public const int MaxShortTextLen = 120;
        public const int MaxLongTextLen = 240;

        public static bool IsTerminal(EpisodeStatus status) =>
            status == EpisodeStatus.Completed || status == EpisodeStatus.Failed ||
            status == EpisodeStatus.Cancelled || status == EpisodeStatus.Expired;

        public static bool IsSafeToken(string value, int maxLen = 48)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > maxLen) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                    (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '.';
                if (!ok) return false;
            }
            return true;
        }

        public static bool IsSafeText(string value, int maxLen)
        {
            if (value == null) return true;
            if (value.Length > maxLen) return false;
            for (int i = 0; i < value.Length; i++)
            {
                if (char.IsControl(value[i]) || value[i] == '\0') return false;
            }
            return true;
        }

        public static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        public static string NormalizeText(string value) => value == null ? string.Empty : value.Trim();

        // Pure path screening against production pet memory directories and unsafe roots.
        public static bool IsProtectedOrUnsafeDataRoot(string path, out string why)
        {
            why = string.Empty;
            if (string.IsNullOrWhiteSpace(path))
            {
                why = "missing-data-root";
                return true;
            }
            string full;
            try { full = Path.GetFullPath(path); }
            catch
            {
                why = "invalid-data-root-path";
                return true;
            }
            string root = Path.GetPathRoot(full);
            if (string.Equals(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                why = "filesystem-root";
                return true;
            }

            var protectedRoots = new List<string>();
            string localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!string.IsNullOrWhiteSpace(localAppData)) protectedRoots.Add(Path.Combine(localAppData, "FuXuan"));
            string appData = Environment.GetEnvironmentVariable("APPDATA");
            if (!string.IsNullOrWhiteSpace(appData)) protectedRoots.Add(Path.Combine(appData, "FuXuan"));
            protectedRoots.Add(@"D:\DesktopPetData");
            string fuData = Environment.GetEnvironmentVariable("FU_XUAN_DATA");
            if (!string.IsNullOrWhiteSpace(fuData)) protectedRoots.Add(fuData);

            string fullNorm = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string pr in protectedRoots)
            {
                if (string.IsNullOrWhiteSpace(pr)) continue;
                string prFull = Path.GetFullPath(pr)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(fullNorm, prFull, StringComparison.OrdinalIgnoreCase) ||
                    fullNorm.StartsWith(prFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    why = "protected-production-memory-root";
                    return true;
                }
            }
            return false;
        }

        public static bool CanPersist(EpisodeGateOptions gate, out string why)
        {
            why = string.Empty;
            if (gate == null || !gate.Enabled) { why = "contract-disabled"; return false; }
            if (!gate.IsolationMode) { why = "isolation-mode-required"; return false; }
            if (!gate.AllowPersistence) { why = "persistence-switch-off"; return false; }
            if (IsProtectedOrUnsafeDataRoot(gate.DataRoot, out why)) return false;
            return true;
        }

        // Withdrawn items (including previously completed ones) are never exposed to F2/context builders.
        public static bool CanExposeToConversation(EpisodeRecord record)
            => record != null && !record.Withdrawn;

        public static bool ValidateRecord(EpisodeRecord r, out string error)
        {
            error = string.Empty;
            if (r == null) { error = "null-record"; return false; }
            if (!string.Equals(r.SchemaVersion, SchemaVersion, StringComparison.Ordinal))
            { error = "schema-version-mismatch"; return false; }
            if (!IsSafeToken(r.EpisodeId)) { error = "invalid-episode-id"; return false; }
            if (r.ThreadTargetId.Length > 0 && !IsSafeToken(r.ThreadTargetId, 64))
            { error = "invalid-thread-target-id"; return false; }
            if (r.ThreadGeneration < 1 || r.Revision < 0 || r.ControlEpoch < 0 || r.AttemptCount < 0 || r.BodyCommitCount < 0)
            { error = "negative-counter-or-epoch"; return false; }
            if (!IsFinite(r.Engagement) || r.Engagement < 0f || r.Engagement > 1f)
            { error = "engagement-out-of-range"; return false; }
            if (!IsFinite(r.Progress) || r.Progress < 0f || r.Progress > 1f)
            { error = "progress-out-of-range"; return false; }
            if (!IsFinite(r.OpenedAtSeconds) || r.OpenedAtSeconds < 0d ||
                !IsFinite(r.UpdatedAtSeconds) || !IsFinite(r.ExpiresAtSeconds) ||
                r.ExpiresAtSeconds <= r.OpenedAtSeconds || r.UpdatedAtSeconds < r.OpenedAtSeconds)
            { error = "invalid-time-window"; return false; }
            if (!r.IsTerminal && r.UpdatedAtSeconds >= r.ExpiresAtSeconds)
            { error = "non-terminal-past-deadline"; return false; }

            if (r.Status == EpisodeStatus.Completed)
            {
                if (r.Outcome != EpisodeOutcomeKind.Succeeded || Math.Abs(r.Progress - 1f) > 1e-5f ||
                    !r.VerifiedByAuthority || string.IsNullOrWhiteSpace(r.ObservedFact))
                { error = "unverified-completion-fields"; return false; }
            }
            else if (r.Progress > RoomThread.MaxUnresolvedProgress)
            {
                error = "unresolved-progress-above-roomthread-cap";
                return false;
            }

            if (r.Status == EpisodeStatus.Planned && r.AttemptCount != 0)
            { error = "planned-status-with-attempts"; return false; }

            if (!IsSafeText(r.Reason, MaxShortTextLen) || !IsSafeText(r.ExpectedOutcome, MaxShortTextLen) ||
                !IsSafeText(r.PlanNote, MaxLongTextLen) || !IsSafeText(r.HypothesisNote, MaxLongTextLen) ||
                !IsSafeText(r.AttitudeTag, 48) || !IsSafeText(r.Blocker, MaxShortTextLen) ||
                !IsSafeText(r.BodyPhase, 32) || !IsSafeText(r.ObservedFact, MaxLongTextLen) ||
                !IsSafeText(r.BeforeSignature, 80) || !IsSafeText(r.AfterSignature, 80) ||
                !IsSafeText(r.ArtifactId, 32) || !IsSafeText(r.SupersedesEpisodeId, 48))
            { error = "unsafe-or-overlong-text"; return false; }

            if (r.RecentReportIds != null)
            {
                if (r.RecentReportIds.Count > MaxRecentReportIds)
                { error = "too-many-recent-report-ids"; return false; }
                for (int i = 0; i < r.RecentReportIds.Count; i++)
                    if (!IsSafeToken(r.RecentReportIds[i], 64)) { error = "invalid-report-id-in-cache"; return false; }
            }
            return true;
        }

        public static EpisodeRecord Clone(EpisodeRecord r)
        {
            if (r == null) return null;
            return new EpisodeRecord
            {
                SchemaVersion = r.SchemaVersion,
                EpisodeId = r.EpisodeId,
                ThreadTargetId = r.ThreadTargetId,
                ThreadGeneration = r.ThreadGeneration,
                SupersedesEpisodeId = r.SupersedesEpisodeId,
                ControlEpoch = r.ControlEpoch,
                Revision = r.Revision,
                Status = r.Status,
                Outcome = r.Outcome,
                Withdrawn = r.Withdrawn,
                Reason = r.Reason,
                ExpectedOutcome = r.ExpectedOutcome,
                PlanNote = r.PlanNote,
                HypothesisNote = r.HypothesisNote,
                AttitudeTag = r.AttitudeTag,
                Engagement = r.Engagement,
                Selection = r.Selection,
                Progress = r.Progress,
                AttemptCount = r.AttemptCount,
                Blocker = r.Blocker,
                BodyPhase = r.BodyPhase,
                BodyCommitCount = r.BodyCommitCount,
                ObservedFact = r.ObservedFact,
                BeforeSignature = r.BeforeSignature,
                AfterSignature = r.AfterSignature,
                ArtifactId = r.ArtifactId,
                VerifiedByAuthority = r.VerifiedByAuthority,
                OpenedAtSeconds = r.OpenedAtSeconds,
                UpdatedAtSeconds = r.UpdatedAtSeconds,
                ExpiresAtSeconds = r.ExpiresAtSeconds,
                RecentReportIds = r.RecentReportIds != null
                    ? new List<string>(r.RecentReportIds)
                    : new List<string>()
            };
        }

        public static string ToJson<T>(T value) where T : class
        {
            if (value == null) return string.Empty;
            var ser = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, value);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static T FromJson<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var ser = new DataContractJsonSerializer(typeof(T));
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                using (var ms = new MemoryStream(bytes))
                    return ser.ReadObject(ms) as T;
            }
            catch
            {
                return null;
            }
        }

        // Explicit Bridge epoch preemption: bumps epoch, invalidates in-flight old-epoch work and
        // parks active execution to Deferred without fabricating progress (mirrors RoomThread.SetControlEpoch).
        public static bool AdvanceEpoch(EpisodeRecord current, long newEpoch, double nowSeconds,
            out EpisodeRecord next, out string error)
        {
            next = null;
            if (!ValidateRecord(current, out error)) return false;
            if (newEpoch <= current.ControlEpoch) { error = "new-epoch-must-be-greater"; return false; }
            if (!IsFinite(nowSeconds) || nowSeconds < current.UpdatedAtSeconds)
            { error = "invalid-or-regressed-time"; return false; }

            var n = Clone(current);
            n.ControlEpoch = newEpoch;
            n.UpdatedAtSeconds = nowSeconds;
            n.Revision = current.Revision + 1;
            if (!n.IsTerminal && n.Status == EpisodeStatus.InProgress)
            {
                n.Status = EpisodeStatus.Deferred;
                if (string.IsNullOrEmpty(n.Blocker)) n.Blocker = "control-epoch-preempted";
            }
            next = n;
            return ValidateRecord(next, out error);
        }

        // Monotonic clock / deadline evaluation. Elapsed time never adds progress or attempts;
        // non-terminal episodes at/past deadline transition only to Expired.
        public static EpisodeRecord AdvanceClock(EpisodeRecord current, double nowSeconds)
        {
            if (current == null || !IsFinite(nowSeconds) || nowSeconds < current.UpdatedAtSeconds) return current;
            if (current.IsTerminal)
            {
                if (nowSeconds == current.UpdatedAtSeconds) return current;
                var c = Clone(current);
                c.UpdatedAtSeconds = nowSeconds;
                return c;
            }
            if (nowSeconds >= current.ExpiresAtSeconds)
            {
                var n = Clone(current);
                n.Status = EpisodeStatus.Expired;
                n.UpdatedAtSeconds = nowSeconds;
                n.Revision = current.Revision + 1;
                if (string.IsNullOrEmpty(n.Blocker)) n.Blocker = "deadline-expired";
                return n;
            }
            if (nowSeconds == current.UpdatedAtSeconds) return current;
            var upd = Clone(current);
            upd.UpdatedAtSeconds = nowSeconds;
            return upd;
        }

        public static EpisodeApplyResult Rejected(EpisodeRecord current, EpisodeRejectReason reason, string detail)
            => new EpisodeApplyResult(false, current, reason, detail);

        public static EpisodeApplyResult TryApplyReport(EpisodeRecord current, EpisodeReport report,
            double nowSeconds, long currentControlEpoch, EpisodeGateOptions gate)
        {
            if (gate == null || !gate.Enabled)
                return Rejected(current, EpisodeRejectReason.Disabled, "contract-switch-disabled");
            if (!ValidateRecord(current, out var currentError))
                return Rejected(current, EpisodeRejectReason.InvalidInput, currentError);
            if (report == null || !IsSafeToken(report.ReportId, 64) || !IsSafeToken(report.EpisodeId, 48) ||
                !IsFinite(report.ReportedAtSeconds) || report.BaseRevision < 0)
                return Rejected(current, EpisodeRejectReason.InvalidInput, "malformed-report");
            if (current.Withdrawn)
                return Rejected(current, EpisodeRejectReason.EpisodeWithdrawn, "withdrawn-items-accept-no-reports");
            if (!string.Equals(report.EpisodeId, current.EpisodeId, StringComparison.Ordinal))
                return Rejected(current, EpisodeRejectReason.MismatchedEpisodeId, "episode-id-mismatch");
            if (report.ThreadGeneration.HasValue && report.ThreadGeneration.Value != current.ThreadGeneration)
                return Rejected(current, EpisodeRejectReason.MismatchedGeneration, "thread-generation-mismatch");

            if (report.ControlEpoch < current.ControlEpoch || report.ControlEpoch < currentControlEpoch)
                return Rejected(current, EpisodeRejectReason.StaleControlEpoch,
                    "report-epoch=" + report.ControlEpoch + " current=" + current.ControlEpoch);
            if (report.ControlEpoch > currentControlEpoch || report.ControlEpoch > current.ControlEpoch)
                return Rejected(current, EpisodeRejectReason.FutureControlEpoch,
                    "report-epoch-not-yet-authoritative");
            if (current.ControlEpoch != currentControlEpoch)
                return Rejected(current, EpisodeRejectReason.StaleControlEpoch,
                    "local-record-epoch-behind-authority; run AdvanceEpoch first");

            if (current.RecentReportIds != null && current.RecentReportIds.Contains(report.ReportId))
                return Rejected(current, EpisodeRejectReason.DuplicateReport, "report-id-already-applied");
            if (report.BaseRevision != current.Revision)
                return Rejected(current, EpisodeRejectReason.RevisionConflict,
                    "baseRevision=" + report.BaseRevision + " current=" + current.Revision);
            if (!IsFinite(nowSeconds) || nowSeconds < current.UpdatedAtSeconds)
                return Rejected(current, EpisodeRejectReason.OutOfOrderTime, "arrival-time-regressed");
            if (current.IsTerminal)
                return Rejected(current, EpisodeRejectReason.TerminalImmutable,
                    "terminal-status=" + current.Status);
            if (nowSeconds >= current.ExpiresAtSeconds || report.ReportedAtSeconds >= current.ExpiresAtSeconds)
                return Rejected(current, EpisodeRejectReason.ExpiredDeadline,
                    "deadline-reached; apply AdvanceClock to mark expired, late facts refused");

            // Layer authority boundaries: Conversation never writes world facts or completion;
            // Soul never writes physical attempts/world outcomes; Body never declares world success.
            if (report.Status.HasValue && report.Status.Value == EpisodeStatus.Expired)
                return Rejected(current, EpisodeRejectReason.InvalidTransition, "expired-status-only-via-AdvanceClock");
            if (ViolatesLayerBoundary(report.SourceLayer, report, out var layerDetail))
                return Rejected(current, EpisodeRejectReason.LayerForbidden, layerDetail);

            var next = Clone(current);
            if (report.PlanNote != null) next.PlanNote = report.PlanNote;
            if (report.HypothesisNote != null) next.HypothesisNote = report.HypothesisNote;
            if (report.AttitudeTag != null) next.AttitudeTag = report.AttitudeTag;
            if (report.Engagement.HasValue) next.Engagement = report.Engagement.Value;
            if (report.Selection.HasValue) next.Selection = report.Selection.Value;
            if (report.Blocker != null) next.Blocker = report.Blocker;
            if (report.BodyPhase != null) next.BodyPhase = report.BodyPhase;

            if (report.BodyCommitDelta.HasValue)
            {
                if (report.BodyCommitDelta.Value < 0)
                    return Rejected(current, EpisodeRejectReason.InvalidTransition, "negative-body-commit-delta");
                next.BodyCommitCount += report.BodyCommitDelta.Value;
            }
            if (report.AttemptDelta.HasValue)
            {
                if (report.AttemptDelta.Value < 0)
                    return Rejected(current, EpisodeRejectReason.InvalidTransition, "negative-attempt-delta");
                next.AttemptCount += report.AttemptDelta.Value;
            }

            if (report.ObservedFact != null) next.ObservedFact = report.ObservedFact;
            if (report.BeforeSignature != null) next.BeforeSignature = report.BeforeSignature;
            if (report.AfterSignature != null) next.AfterSignature = report.AfterSignature;
            if (report.ArtifactId != null) next.ArtifactId = report.ArtifactId;
            if (report.VerifiedByAuthority.HasValue) next.VerifiedByAuthority = report.VerifiedByAuthority.Value;
            if (report.Outcome.HasValue) next.Outcome = report.Outcome.Value;
            if (report.Progress.HasValue) next.Progress = report.Progress.Value;

            if (report.Status.HasValue)
            {
                var s = report.Status.Value;
                if (s == EpisodeStatus.Completed)
                {
                    if (next.Outcome != EpisodeOutcomeKind.Succeeded || !next.VerifiedByAuthority ||
                        string.IsNullOrWhiteSpace(next.ObservedFact))
                        return Rejected(current, EpisodeRejectReason.UnverifiedCompletion,
                            "completion-requires-succeeded+verifiedByAuthority+observedFact");
                    next.Progress = 1f;
                }
                else if (s == EpisodeStatus.Failed)
                {
                    if (next.Outcome == EpisodeOutcomeKind.None || next.Outcome == EpisodeOutcomeKind.Succeeded)
                        next.Outcome = EpisodeOutcomeKind.Failed;
                    next.Progress = Math.Min(next.Progress, RoomThread.MaxUnresolvedProgress);
                }
                else if (s == EpisodeStatus.Cancelled)
                {
                    next.Progress = Math.Min(next.Progress, RoomThread.MaxUnresolvedProgress);
                }
                else if (s == EpisodeStatus.Planned)
                {
                    if (next.AttemptCount != 0)
                        return Rejected(current, EpisodeRejectReason.InvalidTransition, "cannot-revert-tried-to-planned");
                    next.Progress = 0f;
                }
                next.Status = s;
            }

            // Derived consistency from real attempts.
            if (next.Status == EpisodeStatus.Planned && next.AttemptCount > 0)
                next.Status = EpisodeStatus.InProgress;
            if (next.Status != EpisodeStatus.Completed && next.Progress > 0f && next.AttemptCount == 0)
                return Rejected(current, EpisodeRejectReason.InvalidTransition, "progress-without-any-attempt");

            next.Revision = current.Revision + 1;
            next.UpdatedAtSeconds = nowSeconds;
            next.RecentReportIds.Add(report.ReportId);
            while (next.RecentReportIds.Count > MaxRecentReportIds) next.RecentReportIds.RemoveAt(0);

            if (!ValidateRecord(next, out var validationError))
                return Rejected(current, EpisodeRejectReason.InvalidTransition, validationError);
            return new EpisodeApplyResult(true, next, EpisodeRejectReason.None, string.Empty);
        }

        static bool ViolatesLayerBoundary(EpisodeLayer layer, EpisodeReport r, out string detail)
        {
            detail = string.Empty;
            if (layer == EpisodeLayer.Conversation)
            {
                // Conversation may only attach hypothesis notes; facts and state come from other layers.
                bool forbidden = r.Status.HasValue || r.Outcome.HasValue || r.Progress.HasValue ||
                    r.AttemptDelta.HasValue || r.Blocker != null || r.PlanNote != null ||
                    r.AttitudeTag != null || r.Engagement.HasValue || r.Selection.HasValue ||
                    r.BodyPhase != null || r.BodyCommitDelta.HasValue || r.ObservedFact != null ||
                    r.BeforeSignature != null || r.AfterSignature != null || r.ArtifactId != null ||
                    r.VerifiedByAuthority.HasValue;
                if (forbidden) detail = "conversation-layer-may-only-attach-hypothesis-note";
                return forbidden;
            }
            if (layer == EpisodeLayer.Soul)
            {
                bool forbidden = r.Outcome.HasValue || r.Progress.HasValue || r.AttemptDelta.HasValue ||
                    r.BodyCommitDelta.HasValue || r.BodyPhase != null || r.ObservedFact != null ||
                    r.BeforeSignature != null || r.AfterSignature != null || r.ArtifactId != null ||
                    r.VerifiedByAuthority.HasValue ||
                    (r.Status.HasValue && (r.Status.Value != EpisodeStatus.Deferred &&
                        r.Status.Value != EpisodeStatus.Cancelled));
                if (forbidden) detail = "soul-layer-sets-purpose-plan-not-world-outcome";
                return forbidden;
            }
            if (layer == EpisodeLayer.Body)
            {
                bool forbidden = r.Outcome.HasValue || r.ObservedFact != null || r.AfterSignature != null ||
                    r.VerifiedByAuthority.HasValue ||
                    (r.Status.HasValue && r.Status.Value != EpisodeStatus.InProgress &&
                        r.Status.Value != EpisodeStatus.Deferred);
                if (forbidden) detail = "body-layer-commits-posture-not-world-completion";
                return forbidden;
            }
            return false;
        }

        // User withdrawal is a safety action: allowed even when the contract feature switch is disabled.
        // Non-terminal work becomes Cancelled + Withdrawn; already-terminal facts keep their historical
        // status but are hidden from F2 and persistence via Withdrawn=true. Idempotent.
        public static bool TryWithdraw(EpisodeRecord current, string reason, double nowSeconds,
            out EpisodeRecord next, out string error)
        {
            next = null;
            if (!ValidateRecord(current, out error)) return false;
            if (current.Withdrawn) { next = current; return true; }
            if (!IsFinite(nowSeconds) || nowSeconds < current.UpdatedAtSeconds)
            { error = "invalid-or-regressed-withdraw-time"; return false; }

            var n = Clone(current);
            n.Withdrawn = true;
            if (!n.IsTerminal)
            {
                n.Status = EpisodeStatus.Cancelled;
                n.Outcome = EpisodeOutcomeKind.Withdrawn;
                n.Progress = Math.Min(n.Progress, RoomThread.MaxUnresolvedProgress);
            }
            string note = NormalizeText(reason);
            if (!IsSafeText(note, MaxShortTextLen)) { error = "unsafe-withdraw-reason"; return false; }
            if (!string.IsNullOrEmpty(note)) n.Blocker = note;
            else if (string.IsNullOrEmpty(n.Blocker)) n.Blocker = "user-withdrawn";
            n.Revision = current.Revision + 1;
            n.UpdatedAtSeconds = nowSeconds;
            next = n;
            return ValidateRecord(next, out error);
        }

        // Projects L02 RoomThread authority into an EpisodeRecord envelope. Preserves Soul fields from
        // baseRecord if supplied. RoomThread remains the authority for thread status/attempts/progress.
        public static EpisodeRecord ProjectFromThread(string episodeId, RoomThreadSnapshot snap,
            long currentControlEpoch, double nowSeconds, double expiresAtSeconds, EpisodeRecord baseRecord = null)
        {
            var r = baseRecord != null ? Clone(baseRecord) : new EpisodeRecord();
            r.EpisodeId = episodeId;
            r.ThreadTargetId = snap.TargetId ?? string.Empty;
            r.ThreadGeneration = Math.Max(1, snap.Generation);
            r.ControlEpoch = currentControlEpoch;
            r.AttemptCount = snap.AttemptCount;
            r.Progress = Math.Min(snap.Progress, RoomThread.MaxUnresolvedProgress);
            r.Blocker = !string.IsNullOrEmpty(snap.DeferralReason) ? snap.DeferralReason : (r.Blocker ?? string.Empty);

            switch (snap.Status)
            {
                case RoomThreadStatus.Resolved:
                    r.Status = EpisodeStatus.Completed;
                    r.Outcome = EpisodeOutcomeKind.Succeeded;
                    r.Progress = 1f;
                    r.VerifiedByAuthority = true;
                    if (string.IsNullOrWhiteSpace(r.ObservedFact))
                        r.ObservedFact = string.IsNullOrWhiteSpace(snap.LastAttempt.Observation)
                            ? "room-thread-resolved:" + r.ThreadTargetId
                            : snap.LastAttempt.Observation;
                    break;
                case RoomThreadStatus.Cancelled:
                    r.Status = EpisodeStatus.Cancelled;
                    break;
                case RoomThreadStatus.Deferred:
                    r.Status = EpisodeStatus.Deferred;
                    break;
                case RoomThreadStatus.Active:
                    r.Status = EpisodeStatus.InProgress;
                    break;
                default:
                    r.Status = r.AttemptCount > 0 ? EpisodeStatus.InProgress : EpisodeStatus.Planned;
                    break;
            }

            double t = Math.Max(snap.UpdatedAt, IsFinite(nowSeconds) ? nowSeconds : 0d);
            r.UpdatedAtSeconds = t < r.OpenedAtSeconds ? r.OpenedAtSeconds : t;
            if (r.ExpiresAtSeconds <= r.UpdatedAtSeconds && !r.IsTerminal)
                r.ExpiresAtSeconds = r.UpdatedAtSeconds + 1d;
            else if (r.ExpiresAtSeconds <= r.OpenedAtSeconds)
                r.ExpiresAtSeconds = r.OpenedAtSeconds + Math.Max(1d, expiresAtSeconds - r.OpenedAtSeconds);
            if (r.ExpiresAtSeconds <= r.OpenedAtSeconds) r.ExpiresAtSeconds = r.OpenedAtSeconds + 60d;
            if (r.RecentReportIds == null) r.RecentReportIds = new List<string>();
            return r;
        }

        // Cross-checks an EpisodeRecord against the RoomThread authority so a parallel record cannot
        // fabricate attempts, progress or completion that RoomThread does not confirm.
        public static bool ValidateAgainstThread(EpisodeRecord ep, RoomThreadSnapshot snap,
            out string error)
        {
            error = string.Empty;
            if (!ValidateRecord(ep, out error)) return false;
            if (ep.ThreadTargetId != (snap.TargetId ?? string.Empty))
            { error = "thread-target-id-mismatch"; return false; }
            if (ep.ThreadGeneration != snap.Generation)
            { error = "thread-generation-mismatch"; return false; }
            if (ep.AttemptCount != snap.AttemptCount)
            { error = "attempt-count-differs-from-roomthread"; return false; }
            if (ep.Status == EpisodeStatus.Completed)
            {
                if (snap.Status != RoomThreadStatus.Resolved || Math.Abs(snap.Progress - 1f) > 1e-4f)
                { error = "completed-episode-but-thread-unresolved"; return false; }
                return true;
            }
            if (snap.Status == RoomThreadStatus.Resolved && ep.Status != EpisodeStatus.Completed)
            { error = "thread-resolved-but-episode-not-completed"; return false; }
            if (Math.Abs(ep.Progress - Math.Min(snap.Progress, RoomThread.MaxUnresolvedProgress)) > 1e-4f)
            { error = "progress-differs-from-roomthread"; return false; }
            return true;
        }
    }

    // Canonical sanitized test vectors shared by S01..S07 (and mirrored in docs/evidence/episode-contract.md).
    public static class EpisodeContractSamples
    {
        static readonly string SigA = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        static readonly string SigB = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";

        public static EpisodeRecord CompletedSample() => new EpisodeRecord
        {
            EpisodeId = "ep-s01-completed",
            ThreadTargetId = "surface-top-01",
            ThreadGeneration = 1,
            ControlEpoch = 42,
            Revision = 4,
            Status = EpisodeStatus.Completed,
            Outcome = EpisodeOutcomeKind.Succeeded,
            Reason = "想让圆台上的陀螺稳定立住",
            ExpectedOutcome = "陀螺在浅色圆垫内连续自转且手能松开",
            PlanNote = "先轻推两次观察偏摆，再决定是否收手",
            HypothesisNote = "底座较宽时轻微偏摆会自行收敛（仅为推测）",
            AttitudeTag = "calm-focused",
            Engagement = 0.8f,
            Selection = EpisodeSelectionState.Selected,
            Progress = 1f,
            AttemptCount = 2,
            BodyPhase = "settle",
            BodyCommitCount = 18,
            ObservedFact = "第二次轻推后陀螺在圆垫内自转，右手已离开台面",
            BeforeSignature = SigA,
            AfterSignature = SigB,
            ArtifactId = "gyro_01",
            VerifiedByAuthority = true,
            OpenedAtSeconds = 100d,
            UpdatedAtSeconds = 118.5d,
            ExpiresAtSeconds = 400d,
            RecentReportIds = new List<string> { "r-open", "r-try-1", "r-try-2", "r-done" }
        };

        public static EpisodeRecord FailedSample() => new EpisodeRecord
        {
            EpisodeId = "ep-s01-failed",
            ThreadTargetId = "surface-top-02",
            ThreadGeneration = 1,
            ControlEpoch = 42,
            Revision = 3,
            Status = EpisodeStatus.Failed,
            Outcome = EpisodeOutcomeKind.Failed,
            Reason = "想把窄底摆件推立稳",
            ExpectedOutcome = "摆件留在圆垫中央不倒",
            PlanNote = "两次短推均失败后停止盲目重试",
            HypothesisNote = "可能重心偏高，需换支撑面再试（推测）",
            AttitudeTag = "cautious",
            Engagement = 0.55f,
            Progress = 0.35f,
            AttemptCount = 2,
            BodyPhase = "recover",
            BodyCommitCount = 11,
            ObservedFact = "两次短推后摆件均滑到圆垫右侧，未立稳",
            BeforeSignature = SigA,
            AfterSignature = SigA,
            Blocker = "圆垫表面偏滑，新线索前不再盲试",
            VerifiedByAuthority = true,
            OpenedAtSeconds = 200d,
            UpdatedAtSeconds = 232d,
            ExpiresAtSeconds = 500d,
            RecentReportIds = new List<string> { "r-f-open", "r-f-try1", "r-f-try2" }
        };

        public static EpisodeRecord CancelledSample() => new EpisodeRecord
        {
            EpisodeId = "ep-s01-cancelled",
            ThreadTargetId = "surface-top-03",
            ThreadGeneration = 1,
            ControlEpoch = 43,
            Revision = 3,
            Status = EpisodeStatus.Cancelled,
            Outcome = EpisodeOutcomeKind.Withdrawn,
            Withdrawn = true,
            Reason = "摆平衡木小桥",
            ExpectedOutcome = "桥板两端落在两个支点上",
            PlanNote = "先放左支点再放右支点",
            AttitudeTag = "neutral",
            Engagement = 0.4f,
            Progress = 0.2f,
            AttemptCount = 1,
            BodyPhase = "withdraw",
            BodyCommitCount = 6,
            Blocker = "用户收回许可",
            VerifiedByAuthority = false,
            OpenedAtSeconds = 300d,
            UpdatedAtSeconds = 318d,
            ExpiresAtSeconds = 600d,
            RecentReportIds = new List<string> { "r-c-open", "r-c-try1" }
        };

        public static EpisodeRecord ExpiredSample() => new EpisodeRecord
        {
            EpisodeId = "ep-s01-expired",
            ThreadTargetId = "surface-top-04",
            ThreadGeneration = 1,
            ControlEpoch = 41,
            Revision = 3,
            Status = EpisodeStatus.Expired,
            Outcome = EpisodeOutcomeKind.None,
            Reason = "搭一座三节纸塔",
            ExpectedOutcome = "三节纸塔竖直叠放不倒",
            PlanNote = "窗口期内先立底节再叠中节",
            AttitudeTag = "curious",
            Engagement = 0.6f,
            Progress = 0.2f,
            AttemptCount = 1,
            BodyPhase = "idle",
            BodyCommitCount = 4,
            Blocker = "超过有效时间窗口，停止按旧计划执行",
            VerifiedByAuthority = false,
            OpenedAtSeconds = 300d,
            UpdatedAtSeconds = 380d,
            ExpiresAtSeconds = 360d,
            RecentReportIds = new List<string> { "r-e-open", "r-e-try1", "r-e-expire" }
        };

        public static EpisodeRecord InProgressEpochSample() => new EpisodeRecord
        {
            EpisodeId = "ep-s01-epoch7",
            ThreadTargetId = "surface-top-05",
            ThreadGeneration = 2,
            ControlEpoch = 7,
            Revision = 2,
            Status = EpisodeStatus.InProgress,
            Outcome = EpisodeOutcomeKind.None,
            Reason = "把陀螺挪到靠里一格",
            ExpectedOutcome = "陀螺停在靠里一格且不碰倒摆件",
            PlanNote = "先试一次短推，看是否到位",
            HypothesisNote = "短推一次大约能挪半格（推测）",
            AttitudeTag = "focused",
            Engagement = 0.7f,
            Progress = 0.4f,
            AttemptCount = 1,
            BodyPhase = "act",
            BodyCommitCount = 9,
            VerifiedByAuthority = false,
            OpenedAtSeconds = 50d,
            UpdatedAtSeconds = 60d,
            ExpiresAtSeconds = 200d,
            RecentReportIds = new List<string> { "r-e7-open", "r-e7-try1" }
        };

        public static EpisodeReport StaleEpochReplySample() => new EpisodeReport
        {
            ReportId = "r-late-epoch6",
            EpisodeId = "ep-s01-epoch7",
            ThreadGeneration = 2,
            SourceLayer = EpisodeLayer.World,
            ControlEpoch = 6,
            BaseRevision = 2,
            ReportedAtSeconds = 55d,
            Status = EpisodeStatus.Completed,
            Outcome = EpisodeOutcomeKind.Succeeded,
            Progress = 1f,
            ObservedFact = "迟到回包声称陀螺已挪到位",
            VerifiedByAuthority = true
        };
    }
}
#endif
