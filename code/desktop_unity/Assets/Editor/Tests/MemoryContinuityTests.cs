using System;
using System.IO;
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using NUnit.Framework;
using UnityEngine;

public class MemoryContinuityTests
{
    [Test]
    public void EarnedStudyProgressDoesNotDecayByClockButFactChangeStillResetsIt()
    {
        var m = new StudyMemory(4);
        m.Discover(1, 0.2f);
        for (int i = 0; i < 6; i++) m.Study(1, 0.25f, 1f, 0.5f);
        float p0 = m.Progress(1);
        Assert.That(p0, Is.GreaterThan(0.05f));
        Assert.False(m.Complete(1));
        // 30 minutes of pure elapsed time
        for (int i = 0; i < 15; i++) m.Tick(120f);
        Assert.AreEqual(p0, m.Progress(1), 1e-5f, "Earned progress must not erode by pure time");

        m.Discover(1, 0.95f); // world fact changed -> real invalidation
        Assert.Zero(m.Progress(1));
    }

    [Test]
    public void BookmarkSurvivesHalfHourAndHelpsNonPortableWorkReturn()
    {
        var m = new RoomAttention(10);
        m.EnableStudy();
        m.Begin(0.25f, true, 0.5f);
        m.Consider(3, Vector2.right, 0.5f, 1f, true, 0.5f, 0.4f, 0.2f);
        Assert.True(m.Choose());
        m.Memory.Discover(3, 0.1f);
        for (int i = 0; i < 4; i++) m.Memory.Study(3, 0.25f, 1f, 0.6f);
        Assert.False(m.Finished);
        for (int i = 0; i < 5; i++) m.Witness(i * 0.035, 41, Vector2.right, Vector2.right * 11, Vector2.right * 13.5f, 12);
        Assert.True(m.Observe(0.15, 41, new StubSurface { Value = 0.1f }), "Expected a valid observed receipt");
        bool recons = m.ReconsiderWork(1f, 1f, 0f);
        Assert.True(recons, "Expected ReconsiderWork to bookmark an in-progress studied target");
        int bm = m.Unfinished;
        Assert.GreaterOrEqual(bm, 0);

        // 30 minutes of ticks with no active target: bookmark must not expire on clock
        for (int i = 0; i < 7200; i++) m.Begin(0.25f, true, 0.4f);
        Assert.AreEqual(bm, m.Unfinished, "Unfinished bookmark must not expire after 30 minutes");

        // Non-portable unfinished target receives bookmark bonus and can win candidate choice
        m.Consider(bm, Vector2.left, 0.4f, 1f, false, 0.5f, 0.5f, 0.1f);
        Assert.True(m.Choose());
        Assert.AreEqual(bm, m.Target);
    }

    private sealed class StubSurface : IStudySurface
    {
        public float Value = 0.2f;
        public Vector2 Anchor(int id) => Vector2.left;
        public float Sample(int id) => Value;
    }

    [Test]
    public void RoomThreadPersistenceRoundtripRebasesClockAndKeepsProgressAndCancelTombstones()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "fx_room_state_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var t = new RoomThread(0d);
            Assert.True(t.Open("A", "study", 0, "c1"));
            Assert.True(t.Open("X", "why", 0, "cx"));
            Assert.True(t.RecordAttempt("A", "look", RoomAttemptOutcome.Progressed, 10d,
                observedProgressDelta: 0.42f,
                nextRetry: RoomRetryCondition.AfterDelay(7200d)));
            Assert.True(t.Cancel("X", "explicit_user", 20d));
            t.AdvanceTo(1800d);
            double remainingBefore = t.EvaluateRetry("A", 1800d, true).RemainingWaitSeconds;
            Assert.That(remainingBefore, Is.EqualTo(5410d).Within(1e-3));

            Assert.True(RoomThreadStateStore.SaveObject(tmp, t.ExportState()));
            var loaded = RoomThreadStateStore.LoadObject<RoomThreadState>(tmp);
            Assert.NotNull(loaded);

            var t2 = new RoomThread(0d);
            Assert.True(t2.ImportState(loaded, 0.25d)); // new process monotonic clock near zero
            Assert.True(t2.TryGetThread("A", out var a));
            Assert.True(a.IsUnresolved);
            Assert.AreEqual(0.42f, a.Progress, 1e-4f);
            double remainingAfter = t2.EvaluateRetry("A", 0.25d, true).RemainingWaitSeconds;
            Assert.AreEqual(remainingBefore, remainingAfter, 1e-3d);

            // Cancellation tombstone survives restart: explicit Open must not resurrect
            Assert.False(t2.Open("X", "stale_reopen", 1d, "old"));
            Assert.AreEqual(RoomRetryBlockReason.Cancelled, t2.EvaluateRetry("X", 1d, true).BlockReason);

            // Occlusion guard still refuses progress credit after import
            t2.SetOccluded(true, 1.5d);
            Assert.False(t2.RecordAttempt("A", "look", RoomAttemptOutcome.Progressed, 1.6d, 0.2f));
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Test]
    public void RoomBalanceInterruptFalseParksWhereasTrueExplicitlyWithdraws()
    {
        var b = new RoomBalance(2);
        b.EnableChoice(0f);
        b.Questions.Open("surface-0", "study", 0, "clue");
        b.Questions.RecordAttempt("surface-0", "look", RoomAttemptOutcome.Progressed, 0.25d, 0.3f,
            RoomRetryCondition.Immediate(true));

        b.Interrupt(false);
        Assert.True(b.Questions.TryGetThread("surface-0", out var q1));
        Assert.True(q1.IsUnresolved, "Transient interruption must park, not cancel");
        Assert.AreEqual(0.3f, q1.Progress, 1e-4f);

        b.Interrupt(true);
        Assert.False(b.Questions.TryGetThread("surface-0", out var q2) && q2.IsUnresolved);
    }

    private static SoulStimulus FreeSoul(double now, long epoch = 1)
    {
        return new SoulStimulus
        {
            TimeSec = now, ControlAvailable = true, SpaceValid = true, OnGround = true,
            ControlEpoch = epoch,
            LeftWristProgress = 0f, RightWristProgress = 0f,
            MeasuredGazeX = 0f, MeasuredGazeY = 0f, StageOffsetHeights = 0f,
            RoomLeftMetres = 1.2f, RoomRightMetres = 1.2f, BodyStable = true,
            HourOfDay = 14
        };
    }

    [Test]
    public void SoulOpenGoalSurvivesInterruptHalfHourAndRestartWithAntiWallBangGate()
    {
        string dir = Path.Combine(Path.GetTempPath(), "fx_soul_cont_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string ledgerPath = Path.Combine(dir, "soul_ledger.json");
        try
        {
            var ledger1 = new SoulLedger(ledgerPath);
            var brain1 = new SoulBrain(123, ledger1, null, 1.47);

            var body = new SoulBodyParam { Side = 1, Reach = 0.62f, Lift = 0.35f, Spread = 0.1f, Bend = 0.3f, Incline = 0.2f }.Sanitize();
            brain1.SubmitWish(body, SoulAffectParam.Calm(), SoulIntentFamily.InvestigateReach,
                "研究这个亮点", 400.0, 1, SoulSuccessKind.WristReach);

            double now = 0.0;
            var s = FreeSoul(now);
            int guard = 0;
            while (brain1.ActiveOpenGoalKey == null && guard++ < 600)
            {
                now += 0.2;
                s.TimeSec = now;
                brain1.Tick(s);
            }
            Assert.NotNull(brain1.ActiveOpenGoalKey, "Expected a trackable open goal to start");
            string key = brain1.ActiveOpenGoalKey;

            // Within first ~0.6s (<1.2s minimum completion horizon), bank partial measured wrist progress
            // below satisfaction threshold (p01 < 0.95), so goal cannot complete before our interrupt.
            float target = brain1.ActiveOption.TargetWristProgress > 0.05f ? brain1.ActiveOption.TargetWristProgress : 0.2f;
            for (int i = 0; i < 3 && brain1.ActiveOpenGoalKey == key; i++)
            {
                s.LeftWristProgress = 0.52f * target * 0.6f;
                now += 0.2;
                s.TimeSec = now;
                brain1.Tick(s);
            }
            if (brain1.ActiveOpenGoalKey == null || brain1.ActiveOpenGoalKey != key)
            {
                // Fall back to clean fresh tracked wish if first goal switched
                key = brain1.ActiveOpenGoalKey ?? key;
            }

            bool gotBefore = brain1.OpenGoals.TryGetThread(key, out RoomThreadSnapshot beforePark);
            Assert.True(brain1.HasActiveOption && gotBefore,
                "Expected active goal still running at partial progress");
            Assert.True(beforePark.IsUnresolved);

            // Hard interrupt (user call / pause) parks goal without losing progress
            s.Paused = true; s.HardInterrupt = true; s.ControlAvailable = false;
            now += 0.05; s.TimeSec = now;
            brain1.Tick(s);
            Assert.False(brain1.HasActiveOption);
            Assert.True(brain1.OpenGoals.TryGetThread(key, out var parked));
            Assert.True(parked.IsUnresolved);
            float pParked = parked.Progress;
            Assert.Greater(pParked, 0.05f, "Expected non-zero banked measured partial progress before interrupt");

            // 30 minutes paused: zero time decay of unfinished goal existence or progress
            for (int i = 0; i < 3600; i++) { now += 0.5; s.TimeSec = now; brain1.Tick(s); }
            Assert.True(brain1.OpenGoals.TryGetThread(key, out var after30));
            Assert.True(after30.IsUnresolved);
            Assert.AreEqual(pParked, after30.Progress, 1e-5f);

            // Persist to disk and simulate a brand-new process (fresh Brain + Ledger, clock reset near 0)
            int openBeforeSave = brain1.OpenGoalCount;
            Assert.GreaterOrEqual(openBeforeSave, 1);
            ledger1.Save(ledgerPath);
            brain1.PersistOpenGoals();

            var ledger2 = new SoulLedger(ledgerPath);
            ledger2.Load();
            var brain2 = new SoulBrain(123, ledger2, null, 1.47);
            double t2 = 0.5;
            var s2 = FreeSoul(t2, epoch: 7);
            brain2.Tick(s2);
            Assert.True(brain2.OpenGoalsLoadedFromDisk, "Open thread bundle should load from disk on startup");
            Assert.GreaterOrEqual(brain2.OpenGoalCount, openBeforeSave, "No restored unfinished thread may be lost");
            Assert.True(brain2.OpenGoals.TryGetThread(key, out var qRestored));
            Assert.AreEqual(pParked, qRestored.Progress, 1e-4f);

            // Resume candidate participates in normal arena with bounded positive bonus
            t2 += 0.2; s2.TimeSec = t2;
            var cands = brain2.GetOpenThreadCandidates(s2, t2);
            bool found = false;
            foreach (var c in cands)
                if (c.ReasonTag == SoulBrain.OpenThreadTagPrefix + key && c.OpenThreadScoreBonus > 0f) found = true;
            Assert.True(found, "Interrupted open goal must appear as a scored resume candidate once free");

            // Ablation removes open-thread resumption cleanly
            brain2.Ablation = SoulPlannerAblation.NoOpenThread;
            Assert.Zero(brain2.GetOpenThreadCandidates(s2, t2).Count);
            brain2.Ablation = SoulPlannerAblation.None;

            // Anti-wall-bang: NoProgress gates retry behind NewClue until real new clue arrives
            Assert.True(brain2.OpenGoals.RecordAttempt(key, "probe", RoomAttemptOutcome.NoProgress, t2 + 0.2));
            t2 += 0.4; s2.TimeSec = t2;
            brain2.GetOpenThreadCandidates(s2, t2).ForEach(c =>
                Assert.AreNotEqual(SoulBrain.OpenThreadTagPrefix + key, c.ReasonTag));
            Assert.True(brain2.OpenGoals.RecordClue(key, "fresh_angle", t2 + 0.1));
            t2 += 0.3; s2.TimeSec = t2;
            bool reEligible = false;
            foreach (var c in brain2.GetOpenThreadCandidates(s2, t2))
                if (c.ReasonTag == SoulBrain.OpenThreadTagPrefix + key) reEligible = true;
            Assert.True(reEligible, "New clue from environment should re-enable retry without resetting progress");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Test]
    public void RoomBalanceThirtyMinuteOcclusionKeepsProgressWithoutFabricatingAndPersists()
    {
        double seconds = 0d;
        var wallStart = new DateTime(2026, 12, 25, 20, 0, 0);
        var clock = new RoomClock(() => wallStart.AddSeconds(seconds), () => seconds);
        var elapsed = new RoomElapsed();
        var b = new RoomBalance(3, false);
        b.EnableChoice(0f);

        // Visible warmup steps
        for (int i = 0; i < 8; i++)
        {
            seconds += 0.25d;
            var s = clock.Sample();
            b.SampleQuestions(s.ElapsedSeconds);
            b.Advance(elapsed.Step(s, 0.0));
        }
        Assert.True(b.CanObserve);

        // Real unresolved thread with observed progress 0.4 and active status
        Assert.True(b.Questions.Open("surface-0", "study", b.Questions.Now, "c1", null, activate: true));
        Assert.True(b.Questions.RecordAttempt("surface-0", "look", RoomAttemptOutcome.Progressed,
            b.Questions.Now, observedProgressDelta: 0.4f, nextRetry: RoomRetryCondition.Immediate(true)));

        // Enter full occlusion for a full 30 minutes (1800s simulated via monotonic clock)
        clock.SetOccluded(true);
        for (int i = 0; i < 7200; i++)
        {
            seconds += 0.25d;
            var s = clock.Sample();
            b.SampleQuestions(s.ElapsedSeconds);
            b.Advance(elapsed.Step(s, 1.0));
        }
        Assert.True(b.Questions.Occluded, "RoomThread must be marked occluded during full cover");
        Assert.False(b.CanObserve);
        Assert.AreEqual(1, b.Questions.UnresolvedCount);
        Assert.True(b.Questions.TryGetThread("surface-0", out var qOcc));
        Assert.True(qOcc.IsUnresolved);
        Assert.AreEqual(0.4f, qOcc.Progress, 1e-5f, "Occluded 30min must neither decay nor fabricate progress");
        var evalOcc = b.Questions.EvaluateRetry("surface-0", b.Questions.Now, targetVisible: false);
        Assert.False(evalOcc.CanRetry, "Occluded target must not be retry-eligible while still covered");

        // Reveal: gates become eligible again, progress intact
        clock.SetOccluded(false);
        for (int i = 0; i < 4; i++)
        {
            seconds += 0.25d;
            var s = clock.Sample();
            b.SampleQuestions(s.ElapsedSeconds);
            b.Advance(elapsed.Step(s, 0.0));
        }
        Assert.False(b.Questions.Occluded);
        Assert.True(b.Questions.EvaluateRetry("surface-0", b.Questions.Now, targetVisible: true).CanRetry);
        Assert.True(b.Questions.TryGetThread("surface-0", out var qRev));
        Assert.AreEqual(0.4f, qRev.Progress, 1e-5f);

        // Persist RoomBalance state and restore into a fresh RoomBalance
        string tmp = Path.Combine(Path.GetTempPath(), "fx_rb_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Assert.True(RoomThreadStateStore.SaveBalance(tmp, b));
            var b2 = new RoomBalance(3, false);
            b2.EnableChoice(0f);
            Assert.True(RoomThreadStateStore.LoadBalance(tmp, b2));
            Assert.True(b2.Questions.TryGetThread("surface-0", out var q2));
            Assert.True(q2.IsUnresolved);
            Assert.AreEqual(0.4f, q2.Progress, 1e-5f);
            Assert.AreEqual(b.Knowledge(0), b2.Knowledge(0), 1e-5f);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
