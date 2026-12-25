#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class EpisodeRecordTests
{
    static EpisodeGateOptions IsolatedInMemory() => EpisodeGateOptions.IsolatedDefault();

    static EpisodeReport BaseReport(EpisodeRecord r, EpisodeLayer layer, string reportId)
    {
        return new EpisodeReport
        {
            ReportId = reportId,
            EpisodeId = r.EpisodeId,
            ThreadGeneration = r.ThreadGeneration,
            SourceLayer = layer,
            ControlEpoch = r.ControlEpoch,
            BaseRevision = r.Revision,
            ReportedAtSeconds = r.UpdatedAtSeconds
        };
    }

    static string ExtractSampleBlock(string md, string key)
    {
        string pattern = "<!-- episode-sample:" + Regex.Escape(key) + " -->\\s*```json\\s*([\\s\\S]*?)\\s*```";
        var m = Regex.Match(md, pattern);
        Assert.IsTrue(m.Success, "Missing episode sample block: " + key);
        return m.Groups[1].Value.Trim();
    }

    static void AssertSampleJsonEquals<T>(string md, string key, T canonical) where T : class
    {
        string raw = ExtractSampleBlock(md, key);
        T fromMd = EpisodeContract.FromJson<T>(raw);
        Assert.IsNotNull(fromMd, "Deserialization failed for sample: " + key);
        string canonicalRoundTrip = EpisodeContract.ToJson(EpisodeContract.FromJson<T>(EpisodeContract.ToJson(canonical)));
        Assert.AreEqual(canonicalRoundTrip, EpisodeContract.ToJson(fromMd), "Sample drift in markdown block: " + key);
    }

    [Test]
    public void FourTerminalAndInProgressSamplesPassValidation()
    {
        var completed = EpisodeContractSamples.CompletedSample();
        var failed = EpisodeContractSamples.FailedSample();
        var cancelled = EpisodeContractSamples.CancelledSample();
        var expired = EpisodeContractSamples.ExpiredSample();
        var inProgress = EpisodeContractSamples.InProgressEpochSample();

        Assert.IsTrue(EpisodeContract.ValidateRecord(completed, out var e1), e1);
        Assert.IsTrue(EpisodeContract.ValidateRecord(failed, out var e2), e2);
        Assert.IsTrue(EpisodeContract.ValidateRecord(cancelled, out var e3), e3);
        Assert.IsTrue(EpisodeContract.ValidateRecord(expired, out var e4), e4);
        Assert.IsTrue(EpisodeContract.ValidateRecord(inProgress, out var e5), e5);

        Assert.AreEqual(EpisodeStatus.Completed, completed.Status);
        Assert.AreEqual(EpisodeStatus.Failed, failed.Status);
        Assert.AreEqual(EpisodeStatus.Cancelled, cancelled.Status);
        Assert.AreEqual(EpisodeStatus.Expired, expired.Status);
        Assert.IsTrue(completed.IsTerminal && failed.IsTerminal && cancelled.IsTerminal && expired.IsTerminal);
        Assert.IsFalse(inProgress.IsTerminal);

        Assert.IsTrue(EpisodeContract.ValidateRecord(EpisodeContractSamples.FailedSample(), out _));
        Assert.AreEqual(42L, completed.ControlEpoch);
        Assert.AreEqual("surface-top-01", completed.ThreadTargetId);
        Assert.AreNotEqual(completed.EpisodeId, failed.EpisodeId);
    }

    [Test]
    public void MarkdownSamplesMatchCanonicalVectorsAndDocumentRequiredSections()
    {
        string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "docs", "evidence", "episode-contract.md"));
        Assert.IsTrue(File.Exists(path), "Contract doc missing at " + path);
        string md = File.ReadAllText(path);

        AssertSampleJsonEquals(md, "completed", EpisodeContractSamples.CompletedSample());
        AssertSampleJsonEquals(md, "failed", EpisodeContractSamples.FailedSample());
        AssertSampleJsonEquals(md, "cancelled", EpisodeContractSamples.CancelledSample());
        AssertSampleJsonEquals(md, "expired", EpisodeContractSamples.ExpiredSample());
        AssertSampleJsonEquals(md, "in-progress-epoch7", EpisodeContractSamples.InProgressEpochSample());
        AssertSampleJsonEquals(md, "stale-report-epoch6", EpisodeContractSamples.StaleEpochReplySample());

        foreach (string required in new[] { "S02", "S03", "S04", "S05", "ControlEpoch", "撤回", "隔离", "thought", "fx.episode.v1" })
            Assert.IsTrue(md.Contains(required), "Contract doc missing required topic: " + required);
    }

    [Test]
    public void CompletionAndProgressGatesRejectFabricationAndEnforceLayerBoundaries()
    {
        var gate = IsolatedInMemory();
        var baseRec = EpisodeContractSamples.InProgressEpochSample();

        // Positive: World verified completion advances progress to 1 and bumps revision once.
        var okComplete = BaseReport(baseRec, EpisodeLayer.World, "r-world-complete");
        okComplete.Status = EpisodeStatus.Completed;
        okComplete.Outcome = EpisodeOutcomeKind.Succeeded;
        okComplete.VerifiedByAuthority = true;
        okComplete.ObservedFact = "陀螺停在目标格内，手已松开";
        var okRes = EpisodeContract.TryApplyReport(baseRec, okComplete, 65d, 7L, gate);
        Assert.IsTrue(okRes.Accepted, okRes.Detail);
        Assert.AreEqual(EpisodeStatus.Completed, okRes.Record.Status);
        Assert.AreEqual(1f, okRes.Record.Progress, 1e-5f);
        Assert.AreEqual(baseRec.Revision + 1, okRes.Record.Revision);
        Assert.AreEqual(65d, okRes.Record.UpdatedAtSeconds, 1e-6);

        // Completion without verifiedByAuthority or observedFact -> UnverifiedCompletion
        var noVerify = BaseReport(baseRec, EpisodeLayer.World, "r-unverified");
        noVerify.Status = EpisodeStatus.Completed;
        noVerify.Outcome = EpisodeOutcomeKind.Succeeded;
        noVerify.VerifiedByAuthority = false;
        Assert.AreEqual(EpisodeRejectReason.UnverifiedCompletion,
            EpisodeContract.TryApplyReport(baseRec, noVerify, 65d, 7L, gate).Reason);

        var emptyFact = BaseReport(baseRec, EpisodeLayer.World, "r-empty-fact");
        emptyFact.Status = EpisodeStatus.Completed;
        emptyFact.Outcome = EpisodeOutcomeKind.Succeeded;
        emptyFact.VerifiedByAuthority = true;
        emptyFact.ObservedFact = "";
        Assert.AreEqual(EpisodeRejectReason.UnverifiedCompletion,
            EpisodeContract.TryApplyReport(baseRec, emptyFact, 65d, 7L, gate).Reason);

        // Unresolved status cannot claim full progress 1.0
        var fakeProgress = BaseReport(baseRec, EpisodeLayer.World, "r-prog-1");
        fakeProgress.Progress = 1f;
        Assert.AreEqual(EpisodeRejectReason.InvalidTransition,
            EpisodeContract.TryApplyReport(baseRec, fakeProgress, 65d, 7L, gate).Reason);

        // Layer boundary matrix for Completed
        foreach (var layer in new[] { EpisodeLayer.Conversation, EpisodeLayer.Soul, EpisodeLayer.Body })
        {
            var r = BaseReport(baseRec, layer, "r-layer-complete-" + layer);
            r.Status = EpisodeStatus.Completed;
            r.Outcome = EpisodeOutcomeKind.Succeeded;
            r.VerifiedByAuthority = true;
            r.ObservedFact = "越权完成尝试";
            Assert.AreEqual(EpisodeRejectReason.LayerForbidden,
                EpisodeContract.TryApplyReport(baseRec, r, 65d, 7L, gate).Reason, layer.ToString());
        }

        // Conversation can ONLY attach hypothesisNote
        var convHyp = BaseReport(baseRec, EpisodeLayer.Conversation, "r-conv-hyp");
        convHyp.HypothesisNote = "我猜它已经停稳了";
        var convHypRes = EpisodeContract.TryApplyReport(baseRec, convHyp, 65d, 7L, gate);
        Assert.IsTrue(convHypRes.Accepted, convHypRes.Detail);
        Assert.AreEqual("我猜它已经停稳了", convHypRes.Record.HypothesisNote);
        Assert.AreEqual(baseRec.Progress, convHypRes.Record.Progress, 1e-5f);
        Assert.AreEqual(baseRec.Status, convHypRes.Record.Status);

        foreach (var badConv in new Func<EpisodeReport, bool>[]
        {
            r => { r.Progress = 0.8f; return true; },
            r => { r.Status = EpisodeStatus.Failed; return true; },
            r => { r.ObservedFact = "编造事实"; return true; },
            r => { r.PlanNote = "替灵魂写计划"; return true; }
        })
        {
            var r = BaseReport(baseRec, EpisodeLayer.Conversation, "r-conv-bad-" + Guid.NewGuid().ToString("N"));
            badConv(r);
            Assert.AreEqual(EpisodeRejectReason.LayerForbidden,
                EpisodeContract.TryApplyReport(baseRec, r, 65d, 7L, gate).Reason);
        }

        // Soul can park (Deferred) or give up (Cancelled non-withdrawn), but not physical outcome/attempts
        var soulDefer = BaseReport(baseRec, EpisodeLayer.Soul, "r-soul-defer");
        soulDefer.Status = EpisodeStatus.Deferred;
        soulDefer.PlanNote = "暂时搁置，等新线索";
        var soulDeferRes = EpisodeContract.TryApplyReport(baseRec, soulDefer, 65d, 7L, gate);
        Assert.IsTrue(soulDeferRes.Accepted, soulDeferRes.Detail);
        Assert.AreEqual(EpisodeStatus.Deferred, soulDeferRes.Record.Status);

        var soulGiveUp = BaseReport(baseRec, EpisodeLayer.Soul, "r-soul-giveup");
        soulGiveUp.Status = EpisodeStatus.Cancelled;
        soulGiveUp.Selection = EpisodeSelectionState.Abandoned;
        var giveUpRes = EpisodeContract.TryApplyReport(baseRec, soulGiveUp, 65d, 7L, gate);
        Assert.IsTrue(giveUpRes.Accepted, giveUpRes.Detail);
        Assert.AreEqual(EpisodeStatus.Cancelled, giveUpRes.Record.Status);
        Assert.IsFalse(giveUpRes.Record.Withdrawn);

        var soulOutcome = BaseReport(baseRec, EpisodeLayer.Soul, "r-soul-outcome");
        soulOutcome.Outcome = EpisodeOutcomeKind.Failed;
        Assert.AreEqual(EpisodeRejectReason.LayerForbidden,
            EpisodeContract.TryApplyReport(baseRec, soulOutcome, 65d, 7L, gate).Reason);

        // Body can report posture phase + BodyPoseCommit count, not completion
        var bodyR = BaseReport(baseRec, EpisodeLayer.Body, "r-body-ok");
        bodyR.BodyPhase = "settle";
        bodyR.BodyCommitDelta = 4;
        bodyR.Status = EpisodeStatus.Deferred;
        var bodyRes = EpisodeContract.TryApplyReport(baseRec, bodyR, 65d, 7L, gate);
        Assert.IsTrue(bodyRes.Accepted, bodyRes.Detail);
        Assert.AreEqual(baseRec.BodyCommitCount + 4, bodyRes.Record.BodyCommitCount);
        Assert.AreEqual("settle", bodyRes.Record.BodyPhase);

        var expiredByReport = BaseReport(baseRec, EpisodeLayer.World, "r-report-expired");
        expiredByReport.Status = EpisodeStatus.Expired;
        Assert.AreEqual(EpisodeRejectReason.InvalidTransition,
            EpisodeContract.TryApplyReport(baseRec, expiredByReport, 65d, 7L, gate).Reason);
    }

    [Test]
    public void StaleEpochFutureEpochAndRevisionReplayAreRefusedWithoutMutation()
    {
        var gate = IsolatedInMemory();
        var baseRec = EpisodeContractSamples.InProgressEpochSample();
        string beforeJson = EpisodeContract.ToJson(baseRec);

        var stale = EpisodeContractSamples.StaleEpochReplySample();
        var res = EpisodeContract.TryApplyReport(baseRec, stale, 65d, 7L, gate);
        Assert.IsFalse(res.Accepted);
        Assert.AreEqual(EpisodeRejectReason.StaleControlEpoch, res.Reason);
        Assert.AreSame(baseRec, res.Record, "Rejected result must reference the exact unchanged record");
        Assert.AreEqual(beforeJson, EpisodeContract.ToJson(baseRec), "Input record was mutated in place");
        Assert.AreEqual(0.4f, baseRec.Progress, 1e-5f);

        // Bridge epoch preemption parks active work; old epoch 7 packet cannot revive/complete it.
        Assert.IsTrue(EpisodeContract.AdvanceEpoch(baseRec, 8L, 61d, out var parked, out var advErr), advErr);
        Assert.AreEqual(8L, parked.ControlEpoch);
        Assert.AreEqual(EpisodeStatus.Deferred, parked.Status);
        Assert.AreEqual(0.4f, parked.Progress, 1e-5f);
        var staleAfterPreempt = BaseReport(parked, EpisodeLayer.World, "r-epoch7-late");
        staleAfterPreempt.ControlEpoch = 7L;
        staleAfterPreempt.Status = EpisodeStatus.Completed;
        staleAfterPreempt.Outcome = EpisodeOutcomeKind.Succeeded;
        staleAfterPreempt.VerifiedByAuthority = true;
        staleAfterPreempt.ObservedFact = "抢占后迟到的完成包";
        var staleRes = EpisodeContract.TryApplyReport(parked, staleAfterPreempt, 62d, 8L, gate);
        Assert.IsFalse(staleRes.Accepted);
        Assert.AreEqual(EpisodeRejectReason.StaleControlEpoch, staleRes.Reason);
        Assert.AreSame(parked, staleRes.Record);

        // Future epoch is not authoritative yet
        var futureR = BaseReport(baseRec, EpisodeLayer.World, "r-future");
        futureR.ControlEpoch = 99L;
        Assert.AreEqual(EpisodeRejectReason.FutureControlEpoch,
            EpisodeContract.TryApplyReport(baseRec, futureR, 65d, 7L, gate).Reason);

        // Local record behind current authority epoch must AdvanceEpoch explicitly
        var currentAlignedReport = BaseReport(baseRec, EpisodeLayer.World, "r-epoch9");
        currentAlignedReport.ControlEpoch = 9L;
        Assert.AreEqual(EpisodeRejectReason.StaleControlEpoch,
            EpisodeContract.TryApplyReport(baseRec, currentAlignedReport, 65d, 9L, gate).Reason);

        // Revision conflict, duplicate report, id/generation mismatch, clock regression, disabled gate
        var conflict = BaseReport(baseRec, EpisodeLayer.World, "r-conflict");
        conflict.BaseRevision = baseRec.Revision + 1;
        Assert.AreEqual(EpisodeRejectReason.RevisionConflict,
            EpisodeContract.TryApplyReport(baseRec, conflict, 65d, 7L, gate).Reason);

        var first = BaseReport(baseRec, EpisodeLayer.Conversation, "r-dup-1");
        first.HypothesisNote = "第一次";
        var firstRes = EpisodeContract.TryApplyReport(baseRec, first, 65d, 7L, gate);
        Assert.IsTrue(firstRes.Accepted);
        var replayed = BaseReport(firstRes.Record, EpisodeLayer.Conversation, "r-dup-1");
        replayed.HypothesisNote = "重复投递";
        Assert.AreEqual(EpisodeRejectReason.DuplicateReport,
            EpisodeContract.TryApplyReport(firstRes.Record, replayed, 66d, 7L, gate).Reason);

        var wrongId = BaseReport(baseRec, EpisodeLayer.World, "r-wrong-id");
        wrongId.EpisodeId = "ep-s01-other";
        Assert.AreEqual(EpisodeRejectReason.MismatchedEpisodeId,
            EpisodeContract.TryApplyReport(baseRec, wrongId, 65d, 7L, gate).Reason);

        var wrongGen = BaseReport(baseRec, EpisodeLayer.World, "r-wrong-gen");
        wrongGen.ThreadGeneration = baseRec.ThreadGeneration + 1;
        Assert.AreEqual(EpisodeRejectReason.MismatchedGeneration,
            EpisodeContract.TryApplyReport(baseRec, wrongGen, 65d, 7L, gate).Reason);

        Assert.AreEqual(EpisodeRejectReason.OutOfOrderTime,
            EpisodeContract.TryApplyReport(baseRec, BaseReport(baseRec, EpisodeLayer.World, "r-regress"), 59d, 7L, gate).Reason);
        Assert.AreEqual(EpisodeRejectReason.Disabled,
            EpisodeContract.TryApplyReport(baseRec, BaseReport(baseRec, EpisodeLayer.World, "r-disabled"), 65d, 7L,
                EpisodeGateOptions.Disabled()).Reason);
    }

    [Test]
    public void DeadlineExpiryAndLateRepliesCannotAdvanceOrOverwriteFacts()
    {
        var gate = IsolatedInMemory();
        var baseRec = EpisodeContractSamples.InProgressEpochSample();

        // Report arriving after deadline is refused and cannot mutate progress
        var lateAtDeadline = BaseReport(baseRec, EpisodeLayer.World, "r-at-deadline");
        lateAtDeadline.Status = EpisodeStatus.Completed;
        lateAtDeadline.Outcome = EpisodeOutcomeKind.Succeeded;
        lateAtDeadline.VerifiedByAuthority = true;
        lateAtDeadline.ObservedFact = "截止后才说完成";
        var deadlineRes = EpisodeContract.TryApplyReport(baseRec, lateAtDeadline, baseRec.ExpiresAtSeconds + 0.5d,
            7L, gate);
        Assert.IsFalse(deadlineRes.Accepted);
        Assert.AreEqual(EpisodeRejectReason.ExpiredDeadline, deadlineRes.Reason);
        Assert.AreSame(baseRec, deadlineRes.Record);

        // Clock transition marks Expired without fabricating progress or attempts
        var expired = EpisodeContract.AdvanceClock(baseRec, baseRec.ExpiresAtSeconds + 0.5d);
        Assert.AreEqual(EpisodeStatus.Expired, expired.Status);
        Assert.AreEqual(baseRec.Progress, expired.Progress, 1e-5f);
        Assert.AreEqual(baseRec.AttemptCount, expired.AttemptCount);
        Assert.IsTrue(EpisodeContract.ValidateRecord(expired, out _));
        var stillUnexpired = EpisodeContract.AdvanceClock(baseRec, 70d);
        Assert.AreEqual(EpisodeStatus.InProgress, stillUnexpired.Status);
        Assert.AreEqual(0.4f, stillUnexpired.Progress, 1e-5f);

        // Late completion after Expired terminal status -> TerminalImmutable
        var afterExpired = BaseReport(expired, EpisodeLayer.World, "r-after-expired");
        afterExpired.Status = EpisodeStatus.Completed;
        afterExpired.Outcome = EpisodeOutcomeKind.Succeeded;
        afterExpired.VerifiedByAuthority = true;
        afterExpired.ObservedFact = "过期后到达的完成回包";
        var afterExpRes = EpisodeContract.TryApplyReport(expired, afterExpired, expired.UpdatedAtSeconds + 1d, 7L, gate);
        Assert.IsFalse(afterExpRes.Accepted);
        Assert.AreEqual(EpisodeRejectReason.TerminalImmutable, afterExpRes.Reason);

        // Every terminal sample refuses contradictory late overwrites
        foreach (var terminal in new[]
        {
            EpisodeContractSamples.CompletedSample(),
            EpisodeContractSamples.FailedSample(),
            EpisodeContractSamples.CancelledSample(),
            EpisodeContractSamples.ExpiredSample()
        })
        {
            string snapshot = EpisodeContract.ToJson(terminal);
            var overwrite = BaseReport(terminal, EpisodeLayer.World, "r-overwrite-" + terminal.Status);
            overwrite.Status = terminal.Status == EpisodeStatus.Completed
                ? EpisodeStatus.Failed : EpisodeStatus.Completed;
            overwrite.Outcome = EpisodeOutcomeKind.Succeeded;
            overwrite.VerifiedByAuthority = true;
            overwrite.ObservedFact = "试图覆盖终态事实";
            var r = EpisodeContract.TryApplyReport(terminal, overwrite,
                terminal.UpdatedAtSeconds + 1d, terminal.ControlEpoch, gate);
            Assert.IsFalse(r.Accepted, terminal.Status.ToString());
            Assert.AreEqual(EpisodeRejectReason.TerminalImmutable, r.Reason);
            Assert.AreSame(terminal, r.Record);
            Assert.AreEqual(snapshot, EpisodeContract.ToJson(terminal));
        }
    }

    [Test]
    public void WithdrawalHidesFromConversationBlocksReportsAndSurvivesDisableSwitch()
    {
        var gate = IsolatedInMemory();
        var completed = EpisodeContractSamples.CompletedSample();
        Assert.IsTrue(EpisodeContract.CanExposeToConversation(completed));

        Assert.IsTrue(EpisodeContract.TryWithdraw(completed, "用户收回", completed.UpdatedAtSeconds + 1d,
            out var withdrawnCompleted, out var wErr), wErr);
        Assert.IsTrue(withdrawnCompleted.Withdrawn);
        Assert.AreEqual(EpisodeStatus.Completed, withdrawnCompleted.Status,
            "Historical completion fact preserved while exposure is gated");
        Assert.IsFalse(EpisodeContract.CanExposeToConversation(withdrawnCompleted));
        Assert.IsTrue(EpisodeContract.ValidateRecord(withdrawnCompleted, out _));

        var afterWithdraw = BaseReport(withdrawnCompleted, EpisodeLayer.World, "r-after-withdraw");
        afterWithdraw.HypothesisNote = "撤回后补充";
        var res = EpisodeContract.TryApplyReport(withdrawnCompleted, afterWithdraw,
            withdrawnCompleted.UpdatedAtSeconds + 1d, withdrawnCompleted.ControlEpoch, gate);
        Assert.IsFalse(res.Accepted);
        Assert.AreEqual(EpisodeRejectReason.EpisodeWithdrawn, res.Reason);
        Assert.AreSame(withdrawnCompleted, res.Record);

        // Non-terminal withdrawal transitions to Cancelled + Withdrawn outcome
        var inProgress = EpisodeContractSamples.InProgressEpochSample();
        Assert.IsTrue(EpisodeContract.TryWithdraw(inProgress, "用户叫停", inProgress.UpdatedAtSeconds + 1d,
            out var cancelled, out _));
        Assert.AreEqual(EpisodeStatus.Cancelled, cancelled.Status);
        Assert.AreEqual(EpisodeOutcomeKind.Withdrawn, cancelled.Outcome);
        Assert.IsTrue(cancelled.Withdrawn);

        // Idempotent withdrawal
        Assert.IsTrue(EpisodeContract.TryWithdraw(cancelled, "重复撤回", cancelled.UpdatedAtSeconds + 1d,
            out var again, out _));
        Assert.AreSame(cancelled, again);

        // Safety withdrawal remains possible even when contract feature switch is disabled
        var disabledGate = EpisodeGateOptions.Disabled();
        Assert.AreEqual(EpisodeRejectReason.Disabled,
            EpisodeContract.TryApplyReport(inProgress, BaseReport(inProgress, EpisodeLayer.World, "r-dis"), 65d, 7L, disabledGate).Reason);
        Assert.IsTrue(EpisodeContract.TryWithdraw(inProgress, "停机保护撤回", 65d, out var safeCancel, out _));
        Assert.IsTrue(safeCancel.Withdrawn);
    }

    [Test]
    public void RoomThreadProjectionReusesAuthorityAndDetectsFabrication()
    {
        var room = new RoomThread(initialNow: 0d, initialEpoch: 42L);
        Assert.IsTrue(room.Open("surface-x", "light-push", 1d, activate: true, expectedEpoch: 42L));
        Assert.IsTrue(room.TryGetThread("surface-x", out var snap1));

        var ep1 = EpisodeContract.ProjectFromThread("ep-x", snap1, 42L, 1d, 120d);
        Assert.IsTrue(EpisodeContract.ValidateRecord(ep1, out var e1), e1);
        Assert.IsTrue(EpisodeContract.ValidateAgainstThread(ep1, snap1, out var v1), v1);
        Assert.AreEqual("surface-x", ep1.ThreadTargetId);
        Assert.AreEqual(snap1.Generation, ep1.ThreadGeneration);

        Assert.IsTrue(room.RecordAttempt("surface-x", "nudge", RoomAttemptOutcome.Progressed, 2d,
            observedProgressDelta: 0.4f, expectedEpoch: 42L));
        Assert.IsTrue(room.TryGetThread("surface-x", out var snap2));
        var ep2 = EpisodeContract.ProjectFromThread("ep-x", snap2, 42L, 2d, 120d, ep1);
        Assert.IsTrue(EpisodeContract.ValidateAgainstThread(ep2, snap2, out var v2), v2);
        Assert.AreEqual(0.4f, ep2.Progress, 1e-4f);
        Assert.AreEqual(1, ep2.AttemptCount);

        // Fabrication counterexamples: internally valid-looking DTOs that RoomThread does NOT confirm
        var fakeCompleted = EpisodeContract.Clone(ep2);
        fakeCompleted.Status = EpisodeStatus.Completed;
        fakeCompleted.Outcome = EpisodeOutcomeKind.Succeeded;
        fakeCompleted.Progress = 1f;
        fakeCompleted.VerifiedByAuthority = true;
        fakeCompleted.ObservedFact = "补演的完成事实";
        Assert.IsTrue(EpisodeContract.ValidateRecord(fakeCompleted, out _), "self-consistent DTO alone passes shape check");
        Assert.IsFalse(EpisodeContract.ValidateAgainstThread(fakeCompleted, snap2, out var ferr));
        Assert.AreEqual("completed-episode-but-thread-unresolved", ferr);

        var fakeAttempts = EpisodeContract.Clone(ep2);
        fakeAttempts.AttemptCount = 9;
        Assert.IsFalse(EpisodeContract.ValidateAgainstThread(fakeAttempts, snap2, out var aerr));
        Assert.AreEqual("attempt-count-differs-from-roomthread", aerr);

        // Authority epoch preemption on RoomThread + epoch projection
        room.SetControlEpoch(43L, 3d);
        Assert.IsTrue(room.TryGetThread("surface-x", out var snapEpoch));
        var epEpoch = EpisodeContract.ProjectFromThread("ep-x", snapEpoch, 43L, 3d, 120d, ep2);
        Assert.AreEqual(43L, epEpoch.ControlEpoch);

        // Resolved in RoomThread projects to verified Completed; Cancel projects to Cancelled
        Assert.IsTrue(room.RecordAttempt("surface-x", "nudge", RoomAttemptOutcome.Resolved, 4d, expectedEpoch: 43L));
        Assert.IsTrue(room.TryGetThread("surface-x", out var snapRes));
        var epDone = EpisodeContract.ProjectFromThread("ep-x", snapRes, 43L, 4d, 120d, epEpoch);
        Assert.AreEqual(EpisodeStatus.Completed, epDone.Status);
        Assert.AreEqual(1f, epDone.Progress, 1e-5f);
        Assert.IsTrue(epDone.VerifiedByAuthority);
        Assert.IsTrue(EpisodeContract.ValidateRecord(epDone, out _));
        Assert.IsTrue(EpisodeContract.ValidateAgainstThread(epDone, snapRes, out _));

        var room2 = new RoomThread(initialNow: 0d, initialEpoch: 7L);
        Assert.IsTrue(room2.Open("surface-y", "cancel-me", 1d, expectedEpoch: 7L));
        Assert.IsTrue(room2.Cancel("surface-y", "user-cancel", 2d, expectedEpoch: 7L));
        Assert.IsTrue(room2.TryGetThread("surface-y", out var snapCancel));
        var epCancel = EpisodeContract.ProjectFromThread("ep-y", snapCancel, 7L, 2d, 120d);
        Assert.AreEqual(EpisodeStatus.Cancelled, epCancel.Status);
        Assert.IsTrue(EpisodeContract.ValidateAgainstThread(epCancel, snapCancel, out _));
    }

    [Test]
    public void IsolationAndPersistenceSwitchMatrixIsPureAndNeverTouchesDisk()
    {
        string tempCandidate = Path.Combine(Path.GetTempPath(),
            "fx-ep-s01-nonexistent-" + Guid.NewGuid().ToString("N"));
        Assert.IsFalse(Directory.Exists(tempCandidate));

        var gate = EpisodeGateOptions.IsolatedDefault();
        Assert.IsFalse(gate.CanPersist(out var whyMissing));
        Assert.AreEqual("missing-data-root", whyMissing);

        gate.DataRoot = tempCandidate;
        Assert.IsTrue(gate.CanPersist(out var okWhy), okWhy);
        Assert.IsFalse(Directory.Exists(tempCandidate), "CanPersist must be a pure check and never create directories");

        gate.IsolationMode = false;
        Assert.IsFalse(gate.CanPersist(out _));
        gate.IsolationMode = true;
        gate.AllowPersistence = false;
        Assert.IsFalse(gate.CanPersist(out _));
        gate.AllowPersistence = true;

        string localApp = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        foreach (string unsafeRoot in new[]
        {
            @"D:\DesktopPetData",
            @"D:\DesktopPetData\episodes",
            localApp != null ? Path.Combine(localApp, "FuXuan", "DesktopPetData") : @"C:\Users\Public\AppData\Local\FuXuan",
            Path.GetPathRoot(tempCandidate),
            ""
        })
        {
            gate.DataRoot = unsafeRoot;
            Assert.IsFalse(gate.CanPersist(out _), "Should reject dataRoot: " + unsafeRoot);
        }

        var disabled = EpisodeGateOptions.Disabled();
        disabled.DataRoot = tempCandidate;
        Assert.IsFalse(disabled.CanPersist(out _));
    }

    [Test]
    public void ContractIsStatelessAndJsonRoundTripsExactlyWithStringEnums()
    {
        foreach (var t in new[] { typeof(EpisodeContract), typeof(EpisodeContractSamples), typeof(EpisodeRecord) })
        {
            var fields = t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (var f in fields)
            {
                Assert.IsTrue(f.IsLiteral || f.IsInitOnly || f.FieldType == typeof(string),
                    t.Name + " has mutable static state field: " + f.Name);
                Assert.IsFalse(typeof(System.Collections.IList).IsAssignableFrom(f.FieldType) &&
                    !f.IsInitOnly, "Mutable static list store found: " + f.Name);
            }
        }

        foreach (var rec in new[]
        {
            EpisodeContractSamples.CompletedSample(),
            EpisodeContractSamples.FailedSample(),
            EpisodeContractSamples.CancelledSample(),
            EpisodeContractSamples.ExpiredSample(),
            EpisodeContractSamples.InProgressEpochSample()
        })
        {
            string json = EpisodeContract.ToJson(rec);
            var back = EpisodeContract.FromJson<EpisodeRecord>(json);
            Assert.IsNotNull(back);
            Assert.IsTrue(EpisodeContract.ValidateRecord(back, out _));
            Assert.AreEqual(json, EpisodeContract.ToJson(back));
        }

        string completedJson = EpisodeContract.ToJson(EpisodeContractSamples.CompletedSample());
        StringAssert.Contains("\"status\":\"completed\"", completedJson);
        StringAssert.Contains("\"controlEpoch\":42", completedJson);
        StringAssert.Contains("\"schemaVersion\":\"fx.episode.v1\"", completedJson);

        string repJson = EpisodeContract.ToJson(EpisodeContractSamples.StaleEpochReplySample());
        var repBack = EpisodeContract.FromJson<EpisodeReport>(repJson);
        Assert.IsNotNull(repBack);
        Assert.AreEqual(repJson, EpisodeContract.ToJson(repBack));
        Assert.AreEqual(EpisodeStatus.Completed, repBack.Status.Value);
        Assert.IsNull(repBack.ThreadGeneration);
        StringAssert.Contains("\"threadGeneration\":2", repJson);
    }
}
#endif
