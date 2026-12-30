#if UNITY_EDITOR
using System;
using System.Linq;
using FuXuanPet.StarArray;
using NUnit.Framework;
using UnityEngine;

public sealed class StarArrayTests
{
    static StarHandState Hand(bool engaged, bool visible = true)
    {
        return new StarHandState
        {
            Chest = new Vector3(0f, 1.0f, 0f),
            Head = new Vector3(0f, 1.22f, -0.01f),
            Palm = engaged ? new Vector3(0.20f, 0.91f, -0.32f) : new Vector3(0.19f, 0.74f, -0.16f),
            IndexTip = engaged ? new Vector3(0.05f, 1.15f, -0.48f) : new Vector3(0.22f, 0.72f, -0.2f),
            Engaged = engaged,
            Visible = visible
        };
    }

    static StarArrayCommand WeaveCmd(StarArraySwarmEngine e, long seq, StarMotif motif, long? epoch = null)
    {
        return new StarArrayCommand
        {
            seq = seq,
            epoch = epoch ?? e.Epoch,
            basis = e.Revision,
            action = "weave",
            motif = (int)motif,
            palette = (int)StarPalette.AstralJade,
            density = 0.78f,
            radiusScale = 1f,
            spinRate = 0f, // hold spin steady where exact geometry is asserted
            seed = 42
        };
    }

    static void Run(StarArraySwarmEngine e, float seconds, StarHandState hand, long? epoch = null)
    {
        int steps = Mathf.CeilToInt(seconds / (1f / 60f));
        long ep = epoch ?? e.Epoch;
        for (int i = 0; i < steps; i++)
            e.Step(1f / 60f, hand, i * (1.0 / 60.0), ep);
    }

    [Test]
    public void EightMotifsAreDeterministicBoundedAndStructurallyDistinct()
    {
        var plans = new StarFormationPlan[8];
        for (int m = 0; m < 8; m++)
        {
            var motif = (StarMotif)m;
            var p1 = StarFormationLibrary.Generate(motif, 620, 123);
            var p2 = StarFormationLibrary.Generate(motif, 620, 123);
            var p3 = StarFormationLibrary.Generate(motif, 620, 999);
            Assert.Greater(p1.Count, 200, motif.ToString());
            Assert.LessOrEqual(p1.Count, 620, motif.ToString());
            Assert.AreEqual(p1.Count, p1.Positions.Length);
            Assert.AreEqual(p1.Count, p1.Weights.Length);
            for (int i = 0; i < p1.Count; i++)
            {
                Assert.IsTrue(StarArrayContract.IsFinite(p1.Positions[i].x) &&
                    StarArrayContract.IsFinite(p1.Positions[i].y) && StarArrayContract.IsFinite(p1.Positions[i].z));
                Assert.Less(p1.Positions[i].magnitude, 1.6f, motif + " point out of normalized range");
                Assert.AreEqual(p1.Positions[i], p2.Positions[i], "Same seed must be identical");
                Assert.AreEqual(p1.Weights[i], p2.Weights[i]);
            }
            bool seedChanged = Enumerable.Range(0, p1.Count).Any(i => p1.Positions[i] != p3.Positions[i]);
            Assert.IsTrue(seedChanged, motif + " seed must affect jitter/detail");
            Assert.AreEqual(0, p1.Edges.Length % 2, "Edges must be pairs");
            foreach (int idx in p1.Edges) Assert.IsTrue(idx >= 0 && idx < p1.Count, "Edge slot in range");
            Assert.AreEqual(0, p1.BarEdges.Length % 2, "BarEdges must be pairs");
            foreach (int idx in p1.BarEdges) Assert.IsTrue(idx >= 0 && idx < p1.Count, "BarEdge slot in range");
            plans[m] = p1;
        }
        Assert.AreEqual(8, StarFormationLibrary.Trigrams.Length);
        Assert.AreEqual(new[] { 7, 6, 5, 4, 0, 1, 2, 3 }, StarFormationLibrary.Trigrams);
        Assert.IsFalse(plans[0].Positions.SequenceEqual(plans[1].Positions), "Bagua and Rings must differ");
        Assert.IsFalse(plans[2].Positions.SequenceEqual(plans[3].Positions), "Crane and Taiji must differ");
    }

    [Test]
    public void CommandValidationRejectsStaleEpochSeqAndBadNumbersWithoutStateChange()
    {
        var e = new StarArraySwarmEngine(7);
        e.Step(1f / 60f, Hand(true), 0, 7);
        Assert.IsTrue(e.ApplyCommand(WeaveCmd(e, 1, StarMotif.BaguaMandala, 7), 7, 0, out string okCode), okCode);
        int rev = e.Revision;
        long seq = e.LastSeq;
        var phase = e.Phase;

        var cases = new StarArrayCommand[]
        {
            new StarArrayCommand { seq = 99, epoch = 6, basis = rev, action = "weave", motif = 1, density = .7f, radiusScale = 1, spinRate = 1, seed = 1 },
            new StarArrayCommand { seq = 98, epoch = 8, basis = rev, action = "weave", motif = 1, density = .7f, radiusScale = 1, spinRate = 1, seed = 1 },
            new StarArrayCommand { seq = 1, epoch = 7, basis = rev, action = "weave", motif = 1, density = .7f, radiusScale = 1, spinRate = 1, seed = 1 },
            new StarArrayCommand { seq = 2, epoch = 7, basis = rev + 5, action = "weave", motif = 1, density = .7f, radiusScale = 1, spinRate = 1, seed = 1 },
            new StarArrayCommand { seq = 2, epoch = 7, basis = rev, action = "weave", motif = 1, density = float.NaN, radiusScale = 1, spinRate = 1, seed = 1 },
            new StarArrayCommand { seq = 2, epoch = 7, basis = rev, action = "weave", motif = 99, density = .7f, radiusScale = 1, spinRate = 1, seed = 1 },
            new StarArrayCommand { seq = 2, epoch = 7, basis = rev, action = "eval_script", motif = 1, density = .7f, radiusScale = 1, spinRate = 1, seed = 1 },
            new StarArrayCommand { seq = 2, epoch = 7, basis = rev, action = "weave", motif = 1, density = .7f, radiusScale = 3f, spinRate = 1, seed = 1 }
        };
        foreach (var c in cases)
        {
            Assert.IsFalse(e.ApplyCommand(c, 7, 1, out string code), c.action + " should be rejected");
            Assert.IsTrue(code != "OK");
            Assert.AreEqual(rev, e.Revision, "Revision must be unchanged on rejection");
            Assert.AreEqual(seq, e.LastSeq);
            Assert.AreEqual(phase, e.Phase);
        }

        string json = JsonUtility.ToJson(WeaveCmd(e, 3, StarMotif.CraneConstellation));
        var back = JsonUtility.FromJson<StarArrayCommand>(json);
        Assert.IsTrue(StarArrayContract.IsValidCommandNumbers(back, out _));
        Assert.AreEqual(StarMotif.CraneConstellation, (StarMotif)back.motif);
    }

    [Test]
    public void HandNotEngagedProducesPalmKindlingOnlyAndNeverExpandsFormation()
    {
        var e = new StarArraySwarmEngine(1);
        var hand = Hand(false);
        Assert.IsTrue(e.ApplyCommand(WeaveCmd(e, 1, StarMotif.BaguaMandala), 1, 0, out string c), c);

        Run(e, 5f, hand, 1);
        Assert.AreEqual(StarArrayPhase.Kindling, e.Phase, "Elapsed time alone must never complete kindling");
        Assert.AreEqual(0f, e.KindleCharge, 1e-5f);
        Assert.AreEqual(0f, e.State.WeaveProgress, 1e-5f);
        Assert.Less(e.State.MeanSpread, 0.065f, "Particles must stay in a tight palm nebula");

        for (int i = 0; i < StarArrayContract.MaxParticles; i++)
            if (e.Alphas[i] > 0.05f)
                Assert.Less(Vector3.Distance(e.Positions[i], hand.Palm), 0.12f, "Active mote strayed from unengaged palm");
    }

    [Test]
    public void MidKindleWithdrawalAbortsAndMidWeaveDropPausesWithoutTimerCompletion()
    {
        // A. Withdraw hand during kindle -> aborts with zero formed result
        var a = new StarArraySwarmEngine(3);
        Assert.IsTrue(a.ApplyCommand(WeaveCmd(a, 1, StarMotif.BaguaMandala), 3, 0, out _));
        Run(a, 0.52f, Hand(true), 3);
        Assert.AreEqual(StarArrayPhase.Kindling, a.Phase);
        Assert.Greater(a.KindleCharge, 0.3f);
        Assert.Less(a.KindleCharge, 0.9f);

        Run(a, 0.7f, Hand(false), 3);
        Assert.Contains(a.Phase, new[] { StarArrayPhase.Releasing, StarArrayPhase.Idle });
        Assert.GreaterOrEqual(a.State.WithdrawalAbortedCount, 1);

        Run(a, 3f, Hand(false), 3);
        Assert.AreEqual(StarArrayPhase.Idle, a.Phase);
        Assert.AreEqual(0, a.State.ActiveCount);
        Assert.AreEqual(0f, a.State.WeaveProgress, 1e-5f);

        // B. Drop hand mid-Weaving -> flight clock pauses; re-engage resumes to completion
        var b = new StarArraySwarmEngine(3);
        Assert.IsTrue(b.ApplyCommand(WeaveCmd(b, 1, StarMotif.OrbitalRings), 3, 0, out _));
        Run(b, 1.25f, Hand(true), 3);
        Assert.AreEqual(StarArrayPhase.Weaving, b.Phase);
        Run(b, 0.25f, Hand(true), 3);
        float wBefore = b.State.WeaveProgress;
        Assert.Greater(wBefore, 0.05f);
        Assert.Less(wBefore, 0.8f);

        Run(b, 2.0f, Hand(false), 3);
        Assert.AreEqual(StarArrayPhase.Weaving, b.Phase);
        Assert.AreEqual(wBefore, b.State.WeaveProgress, 1e-5f, "Weave progress advanced without engaged hand");

        Run(b, 4.5f, Hand(true), 3);
        Assert.AreEqual(StarArrayPhase.Sustaining, b.Phase);
        Assert.AreEqual(1f, b.State.WeaveProgress, 1e-5f);
    }

    [Test]
    public void ThirtyMinutesOcclusionFreezesClockAndPositionsWithZeroRevealJump()
    {
        var e = new StarArraySwarmEngine(5);
        Assert.IsTrue(e.ApplyCommand(WeaveCmd(e, 1, StarMotif.BaguaMandala), 5, 0, out _));
        Run(e, 1.6f, Hand(true), 5); // in Weaving
        Assert.AreEqual(StarArrayPhase.Weaving, e.Phase);
        float wBefore = e.State.WeaveProgress;
        Vector3[] snapshot = e.Positions.ToArray();

        var occHand = Hand(true, visible: false);
        double t = 10;
        for (int i = 0; i < 36000; i++) // 1800 simulated seconds = 30 minutes at dt=0.05
        {
            e.Step(0.05f, occHand, t += 0.05, 5);
            if (i % 5000 == 0) Assert.AreEqual(wBefore, e.State.WeaveProgress, 1e-6f);
        }
        Assert.IsTrue(e.State.IsOccludedHold);
        Assert.AreEqual(0f, e.State.MaxMoteStep, 1e-6f);
        float maxDrift = 0f;
        for (int i = 0; i < StarArrayContract.MaxParticles; i++)
            if (e.Alphas[i] > 0.01f)
                maxDrift = Mathf.Max(maxDrift, Vector3.Distance(snapshot[i], e.Positions[i]));
        Assert.Less(maxDrift, 1e-4f, "Occluded particles moved while unobserved");

        e.Step(1f / 60f, Hand(true, visible: true), t + 0.016, 5);
        Assert.LessOrEqual(e.State.MaxMoteStep, 2.8f * (1f / 60f) + 1e-4f, "Reveal caused a teleport jump");
    }

    [Test]
    public void MorphFlightIsSmoothDeterministicAcrossInstancesAndExpandsToTargetScale()
    {
        var e1 = new StarArraySwarmEngine(9);
        var e2 = new StarArraySwarmEngine(9);
        var hand = Hand(true);
        float dt = 1f / 60f;

        foreach (var e in new[] { e1, e2 }) Assert.IsTrue(e.ApplyCommand(WeaveCmd(e, 1, StarMotif.BaguaMandala), 9, 0, out _));
        for (int frame = 0; frame < 400; frame++)
        {
            e1.Step(dt, hand, frame * dt, 9);
            e2.Step(dt, hand, frame * dt, 9);
            Assert.LessOrEqual(e1.State.MaxMoteStep, 2.8f * dt + 1e-4f, "Per-frame jump exceeded smooth speed cap");
            for (int i = 0; i < e1.ActiveTargetCount; i++)
                Assert.Less(Vector3.Distance(e1.Positions[i], e2.Positions[i]), 1e-5f, "Determinism diverged");
        }
        Assert.AreEqual(StarArrayPhase.Sustaining, e1.Phase);

        // Morph in place to CraneConstellation
        var morph1 = WeaveCmd(e1, 2, StarMotif.CraneConstellation);
        var morph2 = WeaveCmd(e2, 2, StarMotif.CraneConstellation);
        Assert.IsTrue(e1.ApplyCommand(morph1, 9, 8, out string mc), mc);
        Assert.IsTrue(e2.ApplyCommand(morph2, 9, 8, out _), mc);
        Vector3[] preMorph = e1.Positions.ToArray();
        e1.Step(dt, hand, 8.016, 9);
        float firstFrameMax = 0f;
        for (int i = 0; i < e1.ActiveTargetCount; i++)
            firstFrameMax = Mathf.Max(firstFrameMax, Vector3.Distance(preMorph[i], e1.Positions[i]));
        Assert.Less(firstFrameMax, 0.05f, "Morph command caused instantaneous position jump");

        for (int frame = 0; frame < 360; frame++)
        {
            e1.Step(dt, hand, 8.1 + frame * dt, 9);
            Assert.LessOrEqual(e1.State.MaxMoteStep, 2.8f * dt + 1e-4f);
        }
        Assert.AreEqual(StarArrayPhase.Sustaining, e1.Phase);

        // Geometric spread matches normalized plan scale (not a crumpled clump)
        var plan = e1.Plan;
        Vector3 centroid = Vector3.zero;
        for (int i = 0; i < plan.Count; i++) centroid += plan.Positions[i];
        centroid /= plan.Count;
        float expectedSpread = 0f;
        for (int i = 0; i < plan.Count; i++) expectedSpread += (plan.Positions[i] - centroid).magnitude;
        expectedSpread = expectedSpread / plan.Count * e1.WorldRadius;
        Assert.AreEqual(expectedSpread, e1.State.MeanSpread, expectedSpread * 0.25f);
    }

    [Test]
    public void EpochPreemptionAbortsChoreographyAndBlocksOldEpochHigherSeqPackets()
    {
        var e = new StarArraySwarmEngine(11);
        Assert.IsTrue(e.ApplyCommand(WeaveCmd(e, 1, StarMotif.BaguaMandala), 11, 0, out _));
        Run(e, 1.4f, Hand(true), 11);
        Assert.AreEqual(StarArrayPhase.Weaving, e.Phase);

        e.Step(1f / 60f, Hand(true), 2, 12);
        Assert.AreEqual(12L, e.Epoch);
        Assert.AreEqual(StarArrayPhase.Preempted, e.Phase);
        Assert.GreaterOrEqual(e.PreemptCount, 1);

        // Old epoch packet with much newer seq and correct current Revision must still fail
        var oldPacket = WeaveCmd(e, 999, StarMotif.CraneConstellation, 11);
        Assert.IsFalse(e.ApplyCommand(oldPacket, 12, 3, out string code));
        Assert.AreEqual("STALE_EPOCH", code);

        Run(e, 3f, Hand(true), 12);
        Assert.AreEqual(StarArrayPhase.Idle, e.Phase);
        Assert.AreEqual(0, e.State.ActiveCount);
    }

    [Test]
    public void FingertipProximityRepelsStarsAndRelaxesBackToFormation()
    {
        var e = new StarArraySwarmEngine(15);
        var hand = Hand(true);
        Assert.IsTrue(e.ApplyCommand(WeaveCmd(e, 1, StarMotif.OrbitalRings), 15, 0, out _));
        Run(e, 4.2f, hand, 15);
        Assert.AreEqual(StarArrayPhase.Sustaining, e.Phase);
        Run(e, 1.5f, hand, 15);

        float spreadBefore = e.State.MeanSpread;
        Vector3 tipProbe = e.FormationCenter + new Vector3(0.12f, 0.02f, 0f);
        var cohort = new System.Collections.Generic.List<int>();
        for (int i = 0; i < StarArrayContract.MaxParticles; i++)
            if (e.Alphas[i] > 0.5f && Vector3.Distance(e.Positions[i], tipProbe) < 0.09f)
                cohort.Add(i);
        Assert.Greater(cohort.Count, 20, "Expected stars near probe point for fingertip test");

        float DistOfCohortToTip(Vector3 tipPos)
        {
            float sum = 0f;
            foreach (int idx in cohort) sum += Vector3.Distance(e.Positions[idx], tipPos);
            return sum / cohort.Count;
        }

        float meanDistBefore = DistOfCohortToTip(tipProbe);
        var touching = hand;
        touching.IndexTip = tipProbe;
        Run(e, 0.8f, touching, 15);
        float meanDistDuring = DistOfCohortToTip(tipProbe);
        Assert.Greater(meanDistDuring, meanDistBefore + 0.008f,
            "Fingertip placed inside star band did not gently push nearby stars aside");

        hand.IndexTip = new Vector3(0.05f, 1.15f, -0.48f);
        Run(e, 2.5f, hand, 15);
        Assert.AreEqual(spreadBefore, e.State.MeanSpread, 0.018f, "Formation did not relax back after fingertip left");
    }

    static float MeanDistanceToTip(StarArraySwarmEngine e, Vector3 tip)
    {
        float sum = 0f;
        int n = 0;
        for (int i = 0; i < StarArrayContract.MaxParticles; i++)
            if (e.Alphas[i] > 0.2f) { sum += Vector3.Distance(e.Positions[i], tip); n++; }
        return n > 0 ? sum / n : 0f;
    }

    [Test]
    public void CondenseCoreOnlyMaterializesWithRealHandSupport()
    {
        // Supported run: reaches full CoreReveal
        var a = new StarArraySwarmEngine(21);
        var hand = Hand(true);
        Assert.IsTrue(a.ApplyCommand(WeaveCmd(a, 1, StarMotif.BaguaMandala), 21, 0, out _));
        Run(a, 4.2f, hand, 21);
        Assert.IsTrue(a.ApplyCommand(new StarArrayCommand
        {
            seq = 2, epoch = 21, basis = a.Revision, action = "condense",
            motif = 7, palette = 1, density = 0.7f, radiusScale = 1f, spinRate = 1f, seed = 77
        }, 21, 10, out string cc), cc);
        Run(a, 2.2f, hand, 21);
        Assert.AreEqual(StarArrayPhase.Condensing, a.Phase);
        Assert.Greater(a.CoreReveal, 0.95f);
        Assert.Greater(a.CoreWorldPosition.y, hand.Palm.y);

        // Unsupported run: withdraw hand after brief condense -> core never completes
        var b = new StarArraySwarmEngine(21);
        Assert.IsTrue(b.ApplyCommand(WeaveCmd(b, 1, StarMotif.BaguaMandala), 21, 0, out _));
        Run(b, 4.2f, hand, 21);
        Assert.IsTrue(b.ApplyCommand(new StarArrayCommand
        {
            seq = 2, epoch = 21, basis = b.Revision, action = "condense",
            motif = 7, palette = 1, density = 0.7f, radiusScale = 1f, spinRate = 1f, seed = 77
        }, 21, 10, out _), "condense should be accepted");
        Run(b, 0.35f, hand, 21);
        float partial = b.CoreReveal;
        Assert.Greater(partial, 0.05f);
        Assert.Less(partial, 0.6f);

        float peak = partial;
        var dropped = Hand(false);
        for (int i = 0; i < 150; i++) // 2.5s without support
        {
            b.Step(1f / 60f, dropped, 11 + i / 60.0, 21);
            peak = Mathf.Max(peak, b.CoreReveal);
        }
        Assert.Less(b.CoreReveal, 0.02f, "Unsupported condensed core failed to dissolve");
        Assert.Less(peak, partial + 0.02f, "Core continued growing after support removed");
    }

    [Test]
    public void SafeAnchorKeepsFormationClearOfMeasuredHeadAndInFrontOfChest()
    {
        Vector3 chest = new Vector3(0f, 1.0f, 0f);
        for (int k = 0; k < 20; k++)
        {
            Vector3 head = new Vector3(0.02f * (k % 5), 1.22f + 0.01f * k, -0.02f * (k % 3));
            Vector3 palm = new Vector3(-0.1f + 0.02f * k, 0.92f + 0.01f * (k % 4), -0.32f);
            Vector3 anchor = StarArrayContract.ComputeSafeAnchor(chest, head, palm, 0.175f, 1f);
            Assert.GreaterOrEqual(anchor.x - head.x, 0.175f + 0.085f - 1e-4f);
            Assert.LessOrEqual(anchor.z, Mathf.Min(chest.z, head.z) - 0.30f - 0.175f * 0.35f + 1e-4f);
        }
    }
}
#endif
