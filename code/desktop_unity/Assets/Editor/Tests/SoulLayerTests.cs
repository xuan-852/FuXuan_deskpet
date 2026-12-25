using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Random = System.Random;
using UnityEngine;

public sealed class SoulLayerTests
{
    private static SoulStimulus FreeStimulus(double now, long epoch = 1)
    {
        return new SoulStimulus
        {
            TimeSec = now, UserFlow = 0f, NoveltyCue = 0.1f,
            CueOffsetHeights = 0.25f, CueBearing = 0.25f, CueHeight = 0.1f,
            ControlAvailable = true, ControlEpoch = epoch, OnGround = true, SpaceValid = true,
            BodyStable = true, M17Operation = "hold", LeftWristProgress = 0.1f, RightWristProgress = 0.1f,
            RoomLeftMetres = 2.4f, RoomRightMetres = 2.4f, HourOfDay = 14
        };
    }

    [Test]
    public void Sanitize_AlwaysProducesValidM18GoalParametersAndSmoothTransitions()
    {
        var rng = new Random(1234);
        Func<float> rf = () => (float)(rng.NextDouble() * 5.0 - 2.0);
        int nonZeroReach = 0;
        for (int i = 0; i < 5000; i++)
        {
            var raw = new SoulBodyParam
            {
                Side = rng.Next(2) == 0 ? 1 : -1, Reach = rf(), Lift = rf(), Spread = rf(),
                Pair = rf(), Offset = rf(), Depth = rf(), Bend = rf(), Incline = rf(), Brace = rf()
            };
            SoulBodyParam b = raw.Sanitize();
            Assert.IsTrue(b.Reach == 0f || b.Reach >= SoulBodyParam.MinActiveReach);
            Assert.IsTrue(b.Pair >= 0f && b.Pair <= 1f);
            Assert.IsTrue(b.Bend >= 0f && b.Bend <= 1f);
            Assert.IsTrue(b.Incline >= 0f && b.Incline <= 1f);
            Assert.IsTrue(Math.Abs(b.Offset) <= 1f && (b.Pair >= 0.02f || b.Offset == 0f));
            if (b.Reach >= SoulBodyParam.MinActiveReach) nonZeroReach++;

            var plan = new M18Plan
            {
                Focus = b.Reach >= SoulBodyParam.MinActiveReach ? M18Focus.Hand : M18Focus.None,
                Side = b.Side, Reach = b.Reach, Lift = b.Lift, Spread = b.Spread,
                Pair = b.Pair, Offset = b.Pair < 0.02f ? 0f : b.Offset, Depth = b.Depth,
                Bend = b.Bend, Incline = b.Incline, Brace = b.Brace
            };
            var goal = new M18Goal(plan); // must never throw
            Assert.AreEqual(b.Reach, goal.Reach, 1e-5f);
        }
        Assert.Greater(nonZeroReach, 2000, "sanitizer must not collapse valid exploration to zero");

        // Crossing hands interpolates without invalid states or reach spikes
        for (int i = 0; i < 500; i++)
        {
            SoulBodyParam a = new SoulBodyParam { Side = 1, Reach = 0.7f, Lift = 0.6f }.Sanitize();
            SoulBodyParam c = new SoulBodyParam { Side = -1, Reach = 0.7f, Lift = 0.5f }.Sanitize();
            SoulBodyParam mid = SoulBodyParam.Interpolate(a, c, 0.5f);
            Assert.AreEqual(0.7f, mid.Reach, 0.01f, "Interpolate must be pure linear without multiplicative attenuation");
            Assert.IsTrue(mid.Side == 1 || mid.Side == -1);
        }
    }

    private static bool OracleReachable(double minD, double maxD, double targetD, double stepH,
        List<Tuple<double, double>> blocked)
    {
        Func<double, bool> valid = d =>
        {
            if (d < minD - 1e-6 || d > maxD + 1e-6) return false;
            if (blocked != null)
                foreach (var seg in blocked)
                    if (d > seg.Item1 && d < seg.Item2) return false;
            return true;
        };
        if (!valid(0) || !valid(targetD)) return false;
        int k0 = (int)Math.Ceiling((minD - 1e-6) / stepH);
        int k1 = (int)Math.Floor((maxD + 1e-6) / stepH);
        int targetK = (int)Math.Round(targetD / stepH);
        // Independent 2D boolean flood array
        bool[] seen = new bool[k1 - k0 + 1];
        var queue = new Queue<int>();
        if (!valid(0)) return false;
        seen[0 - k0] = true; queue.Enqueue(0);
        while (queue.Count > 0)
        {
            int k = queue.Dequeue();
            if (Math.Abs(k - targetK) <= 0) return true;
            foreach (int nk in new[] { k - 1, k + 1 })
            {
                if (nk < k0 || nk > k1 || seen[nk - k0]) continue;
                if (!valid(nk * stepH)) continue;
                seen[nk - k0] = true;
                queue.Enqueue(nk);
            }
        }
        return false;
    }

    [Test]
    public void TopologicalBfs_MatchesIndependentFloodOracleAcross200RandomRooms()
    {
        var rng = new Random(777);
        int reachableCount = 0;
        for (int i = 0; i < 200; i++)
        {
            double minD = -(0.2 + rng.NextDouble() * 2.0);
            double maxD = 0.2 + rng.NextDouble() * 2.0;
            double target = (rng.NextDouble() * 2.0 - 1.0) * 2.0;
            double step = 0.2;
            var blocked = new List<Tuple<double, double>>();
            int segs = rng.Next(3);
            for (int b = 0; b < segs; b++)
            {
                double c = (rng.NextDouble() * 2.0 - 1.0) * 1.5;
                double half = 0.05 + rng.NextDouble() * 0.35;
                blocked.Add(Tuple.Create(c - half, c + half));
            }
            bool oracle = OracleReachable(minD, maxD, target, step, blocked);
            bool bfs = SoulPlanner.IsTopologicallyReachable(0, target, minD, maxD, 0.45, step, blocked);
            Assert.AreEqual(oracle, bfs, "mismatch at case " + i + " min=" + minD + " max=" + maxD + " target=" + target);
            if (oracle) reachableCount++;
        }
        Assert.Greater(reachableCount, 20);
        Assert.Less(reachableCount, 195, "blocked intervals and walls must render some targets unreachable");
    }

    [Test]
    public void MultiStepLookahead_MovesWithinReachBeforeReaching_UnlikeSingleStepGreedy()
    {
        var planner = new SoulPlanner(1.47);
        var s = FreeStimulus(10.0);
        s.CueOffsetHeights = 0.92f; s.CueBearing = 0.9f; s.NoveltyCue = 0.25f;
        var d = SoulDriveState.Baseline();
        d.Curiosity = 0.78f; d.Energy = 0.88f; d.RestNeed = 0.2f; d.Social = 0.45f;

        var ledger = new SoulLedger();
        var wm = new SoulWorldModel();
        SoulPlanProposal multi = planner.Propose(s, d, "test", ledger, wm, SoulPlannerAblation.None,
            null, SoulSpeechSemantics.Analyze("看那边那个亮亮的东西", null), default, false, 0, new Random(42));
        SoulPlanProposal single = planner.Propose(s, d, "test", ledger, wm, SoulPlannerAblation.SingleStepOnly,
            null, SoulSpeechSemantics.Analyze("看那边那个亮亮的东西", null), default, false, 0, new Random(42));

        TestContext.Out.WriteLine(multi.TopAlternatives + " || single:" + single.TopAlternatives); TestContext.Out.WriteLine($"multi first={multi.First.Family} hop={multi.First.TargetStageDelta:F2} second={multi.Second.Family} seqV={multi.SequenceValue:F3} | single first={single.First.Family}");
        Assert.AreEqual(SoulIntentFamily.Reposition, multi.First.Family, "far reachable cue should trigger approach first step");
        Assert.Greater(multi.First.TargetStageDelta, 0.2f, "first hop must move toward positive cue offset");
        Assert.AreEqual(SoulIntentFamily.InvestigateReach, multi.Second.Family, "second step after closing distance must be cue-directed reach");
        Assert.IsTrue(multi.HasSecondStep);
        Assert.IsFalse(single.First.Family == SoulIntentFamily.Reposition && single.HasSecondStep && single.Second.Family == SoulIntentFamily.InvestigateReach, "single-step greedy cannot combine move-then-reach into a sequence (got first=" + single.First.Family + ")");
    }

    [Test]
    public void IndependentPlannerReachability_GatesUnreachableRoomEdgeReposition()
    {
        var s = FreeStimulus(10.0);
        s.RoomLeftMetres = 0.35f; s.RoomRightMetres = 0.35f; // narrow shelf: <0.35m room after 0.12m margin
        var planner = new SoulPlanner(1.47);
        double minDH, maxDH;
        SoulPlanner.ComputeRoomBoundsHeights(s, 1.47, out minDH, out maxDH);
        Assert.IsFalse(SoulPlanner.IsTopologicallyReachable(0, 1.0, minDH, maxDH, 0.45, 0.1));
        Assert.IsFalse(SoulPlanner.IsTopologicallyReachable(0, -1.0, minDH, maxDH, 0.45, 0.1));
        // Blocked middle wall makes far target unreachable even inside wide bounds
        var wall = new List<Tuple<double, double>> { Tuple.Create(-0.2, 0.2) };
        Assert.IsFalse(SoulPlanner.IsTopologicallyReachable(0, 0.8, -2, 2, 0.45, 0.1, wall));
    }

    [Test]
    public void CausalWorldModel_RealLabelsPredictOutcomesBetterThanScrambledLabels()
    {
        var wmReal = new SoulWorldModel();
        var wmCopy = new SoulWorldModel();
        var rng = new Random(99);
        // Ground truth causal law: high reach with low depth/incline (overextension without body support) stalls;
        // supported moderate reach succeeds.
        Func<SoulBodyParam, double> trueSuccessProb = b =>
        {
            double overextend = b.Reach * 0.9 + b.Lift * 0.35 - (b.Incline * 0.6 + b.Bend * 0.4 + b.Pair * 0.3);
            return Math.Max(0.08, Math.Min(0.95, 0.92 - 1.15 * Math.Max(0.0, overextend - 0.28)));
        };

        for (int i = 0; i < 360; i++)
        {
            var s = FreeStimulus(i * 3.0);
            s.NoveltyCue = (float)rng.NextDouble();
            var b = new SoulBodyParam
            {
                Side = 1, Reach = 0.08f + 0.85f * (float)rng.NextDouble(),
                Lift = -0.3f + 0.9f * (float)rng.NextDouble(),
                Incline = (float)rng.NextDouble() * 0.4f, Bend = (float)rng.NextDouble() * 0.3f,
                Pair = (float)rng.NextDouble() * 0.5f
            }.Sanitize();
            var opt = new SoulIntentOption { Family = SoulIntentFamily.InvestigateReach, Body = b, SuccessKind = SoulSuccessKind.WristReach };
            double p = trueSuccessProb(b);
            bool success = rng.NextDouble() < p;
            var r = new SoulReceipt
            {
                Outcome = success ? SoulOutcomeKind.Completed : SoulOutcomeKind.Stalled,
                Progress = success ? (float)(0.75 + rng.NextDouble() * 0.2) : (float)(rng.NextDouble() * 0.25),
                EnergyCost = 0.25f, TimeSec = i * 3.0
            };
            wmReal.Learn(s, opt, 0.8f, r, s.TimeSec);
            wmCopy.Learn(s, opt, 0.8f, r, s.TimeSec);
        }
        wmCopy.ScrambleOutcomeLabels(4242);
        Assert.IsTrue(wmCopy.PermutedAblation);

        double errReal = 0, errScrambled = 0;
        for (int i = 0; i < 120; i++)
        {
            var s = FreeStimulus(2000 + i * 3.0);
            var b = new SoulBodyParam
            {
                Side = 1, Reach = 0.08f + 0.85f * (float)rng.NextDouble(),
                Lift = -0.3f + 0.9f * (float)rng.NextDouble(),
                Incline = (float)rng.NextDouble() * 0.4f, Bend = (float)rng.NextDouble() * 0.3f,
                Pair = (float)rng.NextDouble() * 0.5f
            }.Sanitize();
            var opt = new SoulIntentOption { Family = SoulIntentFamily.InvestigateReach, Body = b };
            double expected = trueSuccessProb(b) * 0.85 + 0.12 * 0.15;
            errReal += Math.Abs(wmReal.Predict(s, opt, 0.8f).ExpectedProgress - expected);
            errScrambled += Math.Abs(wmCopy.Predict(s, opt, 0.8f).ExpectedProgress - expected);
        }
        errReal /= 120; errScrambled /= 120;
        TestContext.Out.WriteLine($"mean abs progress prediction error: real={errReal:F4}, scrambledLabels={errScrambled:F4}");
        Assert.Less(errReal, errScrambled * 0.85, "world model must learn real causal parameter->outcome structure, not noise");
    }

    [Test]
    public void Ledger_BackoffAndCommitmentSemantics_AreCausalAndPersistAcrossRestart()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "soul_ledger_test_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var ledger = new SoulLedger(tmp);
            var optBlocked = new SoulIntentOption { Family = SoulIntentFamily.InvestigateReach, Body = new SoulBodyParam { Side = 1, Reach = 0.5f, Lift = 0.3f }.Sanitize() };
            for (int k = 0; k < 3; k++)
            {
                ledger.RecordReceipt(new SoulReceipt
                {
                    Family = SoulIntentFamily.InvestigateReach, Outcome = SoulOutcomeKind.Blocked,
                    Progress = 0.05f, ContextBucket = "b", TimeSec = 100 + k * 5, BodyAtEnd = optBlocked.Body
                }, optBlocked);
            }
            float pNear = ledger.BackoffPenalty(SoulIntentFamily.InvestigateReach, 116f);
            Assert.Greater(pNear, 0.4f, "repeated blocked attempts must induce backoff");

            // Planner score of same option drops under backoff ledger vs fresh ledger
            var planner = new SoulPlanner();
            var s = FreeStimulus(116);
            var fresh = new SoulLedger();
            var wm = new SoulWorldModel();
            double scBackoff = planner.ScoreOption(s, SoulDriveState.Baseline(), optBlocked, "b", ledger, wm, SoulPlannerAblation.None);
            double scFresh = planner.ScoreOption(s, SoulDriveState.Baseline(), optBlocked, "b", fresh, wm, SoulPlannerAblation.None);
            Assert.Less(scBackoff, scFresh - 0.05);

            // User interruption incurs gentler, shorter backoff than body fault
            var ledger2 = new SoulLedger();
            for (int k = 0; k < 3; k++)
                ledger2.RecordReceipt(new SoulReceipt { Family = SoulIntentFamily.ExpressAffect, Outcome = SoulOutcomeKind.InterruptedByUser, TimeSec = 100 }, new SoulIntentOption { Family = SoulIntentFamily.ExpressAffect });
            Assert.Less(ledger2.BackoffRemaining(SoulIntentFamily.ExpressAffect, 100.1), ledger.BackoffRemaining(SoulIntentFamily.InvestigateReach, 100.1));

            // Commitment only fulfilled on verified evidence
            ledger.AddCommitment("你专心工作时我安静陪着", "user", (int)SoulIntentFamily.QuietPresence, "QuietFlowStay", 100, 600);
            string ftxt;
            Assert.AreEqual(0, ledger.ExpireAndProgressCommitments(120, false, "QuietFlowStay", "", out ftxt));
            Assert.IsFalse(ledger.Commitments[ledger.Commitments.Count - 1].Fulfilled);

            // Habit learning on positive outcomes updates preferred continuous body parameters
            for (int k = 0; k < 6; k++)
            {
                var body = new SoulBodyParam { Side = 1, Reach = 0.42f, Lift = 0.31f }.Sanitize();
                ledger.RecordReceipt(new SoulReceipt
                {
                    Family = SoulIntentFamily.ExpressAffect, Outcome = SoulOutcomeKind.Completed,
                    Progress = 0.9f, ContextBucket = "hab", TimeSec = 200 + k * 10, BodyAtEnd = body
                }, new SoulIntentOption { Family = SoulIntentFamily.ExpressAffect, Body = body });
            }

            Assert.IsTrue(ledger.Save(tmp));
            var loaded = new SoulLedger(tmp);
            Assert.IsTrue(loaded.Load(), "saved ledger must deserialize");
            Assert.AreEqual(ledger.TotalReceipts, loaded.TotalReceipts);
            int visits0, visits1;
            SoulBodyParam pref0, pref1;
            loaded.HabitQuality("hab", SoulIntentFamily.ExpressAffect, out visits1, out pref1);
            ledger.HabitQuality("hab", SoulIntentFamily.ExpressAffect, out visits0, out pref0);
            Assert.AreEqual(visits0, visits1);
            Assert.AreEqual(pref0.Reach, pref1.Reach, 1e-4f);
            Assert.AreEqual(1, loaded.Commitments.Count);
            Assert.IsFalse(loaded.Commitments[0].Fulfilled);
            // Dedicated cooldown ledger saved BEFORE cooldown expires, restarted on a fresh session monotonic clock
            string tmpB = Path.Combine(Path.GetTempPath(), "soul_backoff_test_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var lb = new SoulLedger(tmpB);
                for (int k = 0; k < 3; k++)
                    lb.RecordReceipt(new SoulReceipt { Family = SoulIntentFamily.InvestigateReach, Outcome = SoulOutcomeKind.Blocked, Progress = 0.05f, ContextBucket = "b", TimeSec = 100 + k * 5, BodyAtEnd = optBlocked.Body }, optBlocked);
                double beforeRemain = lb.BackoffRemaining(SoulIntentFamily.InvestigateReach, 111.0);
                Assert.Greater(beforeRemain, 10.0);
                Assert.IsTrue(lb.Save(tmpB));
                var lbReload = new SoulLedger(tmpB);
                Assert.IsTrue(lbReload.Load());
                // New process monotonic clock is near 0 (e.g. 12.3s after process start)
                double afterRemain = lbReload.BackoffRemaining(SoulIntentFamily.InvestigateReach, 12.3);
                Assert.AreEqual(beforeRemain, afterRemain, 0.2, "cooldown duration must survive restart without monotonic clock reset corruption");
            }
            finally { if (File.Exists(tmpB)) File.Delete(tmpB); }
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Test]
    public void Commitment_QuietFlowStay_ShiftsPlannerUtilityTowardQuietCompany()
    {
        var planner = new SoulPlanner();
        var s = FreeStimulus(200);
        s.UserFlow = 0.85f;
        var d = SoulDriveState.Baseline();
        var optQuiet = new SoulIntentOption { Family = SoulIntentFamily.QuietPresence, Body = default, Affect = SoulAffectParam.Calm(), ExpectedDuration = 8f };
        var optMove = new SoulIntentOption { Family = SoulIntentFamily.Reposition, Body = default, Affect = SoulAffectParam.Calm(), SuccessKind = SoulSuccessKind.RelocateStage, TargetStageDelta = 0.4f, ExpectedDuration = 6f };
        var l0 = new SoulLedger();
        var l1 = new SoulLedger();
        l1.AddCommitment("陪我安静做事", "user", (int)SoulIntentFamily.QuietPresence, "QuietFlowStay", 190, 600);
        var wm = new SoulWorldModel();
        double diff0 = planner.ScoreOption(s, d, optQuiet, "b", l0, wm, SoulPlannerAblation.None) - planner.ScoreOption(s, d, optMove, "b", l0, wm, SoulPlannerAblation.None);
        double diff1 = planner.ScoreOption(s, d, optQuiet, "b", l1, wm, SoulPlannerAblation.None) - planner.ScoreOption(s, d, optMove, "b", l1, wm, SoulPlannerAblation.None);
        Assert.Greater(diff1, diff0 + 0.35, "active user commitment must raise quiet-company utility relative to walking away");
    }

    [Test]
    public void Brain_EpochMismatchAndTtlWishes_AreDiscardedWithoutBodyExecution()
    {
        var brain = new SoulBrain(5);
        var s = FreeStimulus(10.0, epoch: 10);
        brain.Tick(s);
        brain.SubmitTextWish("我想伸手摸摸光", 30.0, epoch: 9); // stale epoch
        brain.Tick(FreeStimulus(10.25, epoch: 10));
        Assert.AreEqual(0, brain.PendingWishes.Count, "stale-epoch wish must be dropped immediately");
        Assert.AreEqual(0, brain.AcceptedWishIds.Count);

        brain.SubmitTextWish("我想伸个懒腰", 2.0, epoch: 10);
        Assert.AreEqual(1, brain.PendingWishes.Count);
        brain.Tick(FreeStimulus(11.0, epoch: 10));
        Assert.AreEqual(1, brain.PendingWishes.Count, "fresh wish survives before TTL");
        brain.Tick(FreeStimulus(13.5, epoch: 10));
        Assert.AreEqual(0, brain.PendingWishes.Count, "TTL-expired wish removed");

        // Hard preemption clears active goal immediately without waiting for LLM
        var active = brain.ActiveOption;
        s = FreeStimulus(14.0, epoch: 11); // epoch change also invalidates stale proposals
        s.Dragging = true;
        brain.Tick(s);
        Assert.IsFalse(brain.HasActiveOption, "dragging hard-preempts active intention on same tick");
        s = FreeStimulus(14.25, epoch: 11); s.ControlAvailable = false;
        brain.Tick(s);
        Assert.IsFalse(brain.HasActiveOption, "loss of Autonomous control never yields active autonomous goal");
    }

    [Test]
    public void Brain_SpeechCoupling_GeneratesNonScriptedBodyWhileSpeaking_NoSpeechAblationSuppressesIt()
    {
        var brain = new SoulBrain(2026);
        brain.OnUtterance("太棒了！我就想跟你讲讲今天看到的星星，真的特别好看！", null);
        double minR = 10, maxR = -10;
        int speechTicks = 0, speechFamilyTicks = 0, reachBodyTicks = 0;
        var families = new HashSet<SoulIntentFamily>();
        for (int i = 0; i < 120; i++) // 30s of speech
        {
            double now = 100 + i * 0.25;
            var s = FreeStimulus(now);
            s.UserSpeaking = true; s.UserEngaged = true;
            if (i == 50) brain.OnUtterance("嘿嘿，这么一说我都想手舞足蹈啦，你快看这边！", null);
            brain.Tick(s);
            minR = Math.Min(minR, brain.SmoothedBody.Reach);
            maxR = Math.Max(maxR, brain.SmoothedBody.Reach);
            if (brain.HasActiveOption)
            {
                speechTicks++;
                families.Add(brain.ActiveOption.Family);
                if (brain.ActiveOption.Family == SoulIntentFamily.SpeechEmbodied) speechFamilyTicks++;
                if (brain.ActiveOption.Body.Reach >= SoulBodyParam.MinActiveReach) reachBodyTicks++;
            }
        }
        TestContext.Out.WriteLine($"speech ticks={speechTicks} speechFamily={speechFamilyTicks} reachBodyTicks={reachBodyTicks} families={string.Join(",", families)} reachRange={minR:F3}..{maxR:F3}");
        Assert.Greater(speechFamilyTicks, 20, "during speech embodied family must compete and win meaningful share");
        Assert.Greater(reachBodyTicks, 25, "speech must be accompanied by real continuous arm parameters");
        Assert.Greater(maxR - minR, 0.03f, "speech gestures refresh to different continuous targets, not one frozen pose");

        var abl = new SoulBrain(2026) { Ablation = SoulPlannerAblation.NoSpeechCoupling };
        for (int i = 0; i < 80; i++)
        {
            var s = FreeStimulus(200 + i * 0.25);
            s.UserSpeaking = true; s.UserEngaged = true;
            abl.Tick(s);
            Assert.AreNotEqual(SoulIntentFamily.SpeechEmbodied, abl.HasActiveOption ? abl.ActiveOption.Family : SoulIntentFamily.QuietPresence);
        }
    }

    [Test]
    public void Brain_SixHundredSecondAutonomy_ProducesDiverseGoalsAndLedgerLearningWithoutLLM()
    {
        var brain = new SoulBrain(31415);
        var rng = new Random(2718);
        float novelty = 0;
        float cueOff = 0.2f;
        for (int i = 0; i < 2400; i++) // 600 s at 4 Hz
        {
            double now = i * 0.25;
            if (i % 160 == 0) { novelty = 0.5f + (float)rng.NextDouble() * 0.4f; cueOff = (float)(rng.NextDouble() * 1.6 - 0.8); }
            novelty *= 0.985f;
            var s = FreeStimulus(now, epoch: 1);
            s.NoveltyCue = novelty; s.CueOffsetHeights = cueOff; s.CueBearing = Math.Sign(cueOff) * 0.5f;
            s.UserFlow = (i > 800 && i < 1300) ? 0.8f : 0.1f;
            // Synthetic environment feedback responding to active goal (measured outcomes, not scripted labels)
            if (brain.HasActiveOption)
            {
                var opt = brain.ActiveOption;
                if (opt.SuccessKind == SoulSuccessKind.WristReach)
                {
                    float target = 0.08f + 0.3f * opt.Body.Reach;
                    if (opt.Body.Side > 0) s.LeftWristProgress = target * 0.8f;
                    else s.RightWristProgress = target * 0.8f;
                }
            }
            brain.Tick(s);
        }
        var outcomes = new HashSet<SoulOutcomeKind>();
        var fams = new HashSet<SoulIntentFamily>();
        foreach (var r in brain.AuditReceipts) { outcomes.Add(r.Outcome); fams.Add(r.Family); }
        TestContext.Out.WriteLine($"600s sim: goalsStarted={brain.TotalGoalsStarted} totalReceipts={brain.Ledger.TotalReceipts} auditOutcomes={string.Join(",", outcomes)} wmSamples={brain.WorldModel.Count} promptChars={brain.BuildPromptBlock(FreeStimulus(600)).Length}");
        Assert.Greater(brain.TotalGoalsStarted, 25, "must continuously re-evaluate and propose rather than freeze");
        Assert.GreaterOrEqual(outcomes.Count, 2, "not all outcomes can be identical in a real stochastic closed loop");
        Assert.Greater(brain.WorldModel.Count, 10, "world model learns from measured receipts");
        Assert.IsTrue(brain.BuildPromptBlock(FreeStimulus(600)).Contains("经历") || brain.BuildPromptBlock(FreeStimulus(600)).Length > 30);
    }

    [Test]
    public void Redline_SourceScan_AndInnerVoiceJson_HaveZeroToolsOrFixedClips()
    {
        string soulDir = Path.Combine(Application.dataPath, "Scripts", "Soul");
        Assert.IsTrue(Directory.Exists(soulDir), soulDir);
        string[] forbidden = { "AnimationClip", "PlayAction(", "MotionDirector", "ToolRegistry", "IPetTool", "\"tools\"", "\"tool_choice\"" };
        foreach (string file in Directory.GetFiles(soulDir, "*.cs"))
        {
            string src = File.ReadAllText(file);
            foreach (string tok in forbidden)
                Assert.IsFalse(src.Contains(tok), $"{Path.GetFileName(file)} contains forbidden token {tok}");
        }
        // Also verify bridge partial class contains no fixed-clip invocation
        string bridgeSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "Model3DRenderer.Soul.cs"));
        foreach (string tok in forbidden)
            Assert.IsFalse(bridgeSrc.Contains(tok), "Soul bridge contains forbidden token " + tok);

        string json = new SoulInnerVoice("qwen2.5:3b").BuildRequestJson("测试账本上下文");
        JObject jo = JObject.Parse(json);
        foreach (var p in jo.Properties())
        {
            Assert.AreNotEqual("tools", p.Name);
            Assert.AreNotEqual("tool_choice", p.Name);
        }
    }
}
