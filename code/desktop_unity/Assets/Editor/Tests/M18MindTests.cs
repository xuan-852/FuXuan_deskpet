#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;

public sealed class M18MindTests
{
    static M18Input Still() => new M18Input
    {
        ActorX = .5f, ActorY = .60f, Height = .43f, Aspect = 16f / 9,
        Stable = true, Free = true, Activity = CompanionActivity.QuietWatch,
        Drives = new CompanionDrives(.48f, .43f, .27f, .32f)
    };

    static M18Input Cue(int column, float strength, float y = .60f)
    {
        var s = Still();
        s.CueY = y;
        s.Sense = new M14Sense(false, 1 - 2f * column / 63, strength);
        return s;
    }

    static void CommitLook(M22AttentionReceipt receipt, M18Focus target = M18Focus.Cue,
        int side = 1, double start = 0, float eyes = 11f, float head = 13.5f, int count = 4)
    {
        for (int i = 0; i < count; i++)
            receipt.Commit(target, side, 3, start + .04 * i, Vector2.right, Vector2.right * eyes,
                Vector2.right * head, true, new Vector2(35f / 63, .60f));
    }

    [Test]
    public void M22RequiresSeveralAlignedSubmissionsAndConsumesOnce()
    {
        var r = new M22AttentionReceipt();
        var s = Cue(35, 1);
        Assert.AreEqual(M18Focus.None, r.Consume(s, 3, 0));
        CommitLook(r, eyes: -11);
        Assert.AreEqual(M18Focus.None, r.Consume(s, 3, .13));
        CommitLook(r, start: .2, head: 0);
        Assert.AreEqual(M18Focus.None, r.Consume(s, 3, .33));
        CommitLook(r, start: .4, count: 1);
        Assert.AreEqual(M18Focus.None, r.Consume(s, 3, .41));
        CommitLook(r, start: .8);
        Assert.AreEqual(M18Focus.Cue, r.Consume(s, 3, .93));
        CommitLook(r, start: 1);
        Assert.AreEqual(M18Focus.None, r.Consume(s, 3, 1.13));
    }

    [TestCase("revoked")]
    [TestCase("cancel")]
    [TestCase("speaking")]
    [TestCase("call")]
    [TestCase("flow")]
    [TestCase("expired")]
    [TestCase("replaced")]
    [TestCase("epoch")]
    public void M22AStaleOrInterruptedLookCannotSatisfyCuriosity(string reason)
    {
        var r = new M22AttentionReceipt();
        CommitLook(r);
        var s = Cue(35, 1);
        if (reason == "revoked") s.Revoked = true;
        if (reason == "cancel") s.Cancel = true;
        if (reason == "speaking") s.Free = false;
        if (reason == "call") s.Sense = new M14Sense(false, s.Sense.Cue, 1, true);
        if (reason == "flow") s.Sense = new M14Sense(true, s.Sense.Cue, 1);
        if (reason == "expired") s.Sense = default;
        if (reason == "replaced") s = Cue(18, 1);
        Assert.AreEqual(M18Focus.None, r.Consume(s, reason == "epoch" ? 4 : 3, .13));
        Assert.AreEqual(M18Focus.None, r.Consume(Cue(35, 1), 3, .14));
    }

    [Test]
    public void M22SameObjectCanReappearWithoutRenewingNoveltyAndHandsAreDistinct()
    {
        var r = new M22AttentionReceipt();
        var s = Still();
        CommitLook(r, M18Focus.Object);
        Assert.AreEqual(M18Focus.None, r.Consume(s, 3, .13));
        s.Item = new M18ObjectSense { Visible = true, Position = Vector3.forward * .3f };
        CommitLook(r, M18Focus.Object, start: .2);
        Assert.AreEqual(M18Focus.Object, r.Consume(s, 3, .33));
        r.Reset();
        CommitLook(r, M18Focus.Object, start: .4);
        Assert.AreEqual(M18Focus.None, r.Consume(s, 3, .53));
        CommitLook(r, M18Focus.Hand, start: .6);
        Assert.AreEqual(M18Focus.Hand, r.Consume(s, 3, .73));
        CommitLook(r, M18Focus.Hand, side: -1, start: .8);
        Assert.AreEqual(M18Focus.Hand, r.Consume(s, 3, .93));
        CommitLook(r, M18Focus.Hand, start: 1);
        Assert.AreEqual(M18Focus.None, r.Consume(s, 3, 1.13));
    }

    static M18Plan Revisit(M18Mind mind, int column = 35, float y = .60f)
    {
        mind.Tick(Cue(column, 1, y));
        mind.Tick(Cue(column, .8f, y));
        return mind.Tick(Cue(column + 1, .1f, y));
    }

    static void Withdrawn(M18Plan p)
    {
        Assert.AreEqual(M18Focus.None, p.Focus);
        Assert.AreEqual(0, p.Side);
        Assert.AreEqual(0, p.Reach);
        Assert.AreEqual(0, p.Step);
        Assert.IsFalse(p.HoldTravel);
        Assert.AreEqual(0, p.X);
        Assert.AreEqual(0, p.Y);
    }

    [Test]
    public void ADecayingPulseCanDrawAttentionButCannotEarnAReachOrStep()
    {
        var mind = new M18Mind(197);
        using var sense = new M15DesktopSense();
        sense.TestSample(0, 0, 10, 21);
        var s = Still();
        s.CueY = 21f / 35;
        for (int i = 1; i <= 7; i++)
        {
            s.Sense = sense.TestSample(.25 * i, 100, 35, 21);
            var p = mind.Tick(s);
            if (i == 1) Assert.AreEqual(M18Focus.Cue, p.Focus);
            if (i >= 6) Withdrawn(p);
            Assert.AreEqual(0, p.Reach);
            Assert.AreEqual(0, p.Step);
        }
    }

    [Test]
    public void APredictedPassByCanLeadTheEyesWithoutRecruitingTheLimbs()
    {
        var mind = new M18Mind(42);
        for (int column = 25; column < 44; column++)
        {
            var p = mind.Tick(Cue(column, .9f));
            if (column == 26) Assert.Greater(p.X, column / 63f);
            Assert.AreEqual(0, p.Reach);
            Assert.AreEqual(0, p.Step);
        }
    }

    [Test]
    public void AnUnresolvedCueChangesTheNextChoiceButCannotManufactureATarget()
    {
        var same = new M18Mind(197);
        var opposite = new M18Mind(197);
        var away = new M18Mind(197);
        same.Tick(Cue(35, 1));
        opposite.Tick(Cue(28, 1));
        away.Tick(Cue(35, 1));
        var absent = Still();
        absent.Away = true;
        for (int i = 0; i < 5; i++)
        {
            Withdrawn(same.Tick(Still()));
            Withdrawn(opposite.Tick(Still()));
            Withdrawn(away.Tick(absent));
        }
        var weak = Cue(34, .05f);
        var response = same.Tick(weak);
        Assert.AreEqual(M18Focus.Cue, response.Focus);
        Assert.Less(Math.Abs(response.X - 34f / 63), .00001f);
        Assert.AreEqual(0, response.Reach);
        Withdrawn(opposite.Tick(weak));
        Withdrawn(away.Tick(weak));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AGridSizedRevisitAtDesktopScaleCanRecruitTheNearArm(bool vertical)
    {
        using var sensor = new M15DesktopSense();
        var mind = new M18Mind(197);
        var s = Still();
        // M17 desktop review geometry. Values here are observation fixtures,
        // not a runtime calibration or a prescribed height.
        s.Height = 294f / 1600;
        s.Aspect = 2560f / 1600;
        s.ActorX = 104f / 2560;
        s.ActorY = 1324.4f / 1600;
        s.CellX = 1f / 63;
        s.CellY = 1f / 35;
        int[] cells = { 2, 3, 3, 4, 4, 3, 3, 4, 4, 3, 3 };
        bool reached = false;
        for (int i = 0; i < cells.Length; i++)
        {
            int x = vertical ? 3 : cells[i];
            int y = vertical ? 26 + cells[i] : 29;
            s.Sense = sensor.TestSample(.25 * i, (uint)((i + 1) / 2 * 500), x, y);
            s.CueY = sensor.CueY;
            var p = mind.Tick(s);
            Assert.AreEqual(0, p.Step);
            if (p.Reach > 0)
            {
                Assert.AreEqual(1, p.Side);
                Assert.AreEqual(M18Focus.Cue, p.Focus);
                reached = true;
            }
        }
        Assert.IsTrue(reached);
    }

    [Test]
    public void GridCorrectionDoesNotTurnASlowMonotonicSweepIntoAReach()
    {
        using var sensor = new M15DesktopSense();
        var mind = new M18Mind(197);
        var s = Still();
        s.Height = .18f;
        s.Aspect = 1.6f;
        s.ActorX = 3.5f / 63;
        s.CellX = 1f / 63;
        s.CellY = 1f / 35;
        for (int i = 0; i < 20; i++)
        {
            s.Sense = sensor.TestSample(.25 * i, (uint)(i / 2 * 500), i / 2, 21);
            s.CueY = sensor.CueY;
            var p = mind.Tick(s);
            Assert.AreEqual(0, p.Step);
            Assert.AreEqual(0, p.Reach);
        }
    }

    [Test]
    public void OnlyFeedbackAfterAMeasuredLiftCanConfirmTheForecast()
    {
        M18Plan Compare(bool renewed, bool moved, out M18Plan outcome)
        {
            var mind = new M18Mind(197);
            Assert.Greater(Revisit(mind).Reach, 0);
            outcome = default;
            for (int i = 0; i < 8; i++)
            {
                var s = i < 4 ? Cue(renewed && i >= 1 ? 35 : 36, .10f - .02f * i) : Still();
                s.LeftProgress = moved ? .7f : 0;
                var p = mind.Tick(s);
                if (i == 0)
                {
                    if (moved) Assert.Greater(p.Expectation, 0);
                    Assert.AreEqual(0, p.Surprise);
                }
                if (p.Result != "none") outcome = p;
            }
            for (int i = 0; i < 24; i++) mind.Tick(Still());
            return mind.Tick(Cue(35, .05f));
        }

        var interested = Compare(true, true, out var answer);
        var quiet = Compare(false, true, out var missed);
        Assert.AreEqual("raised", answer.Result);
        Assert.AreEqual("raised", missed.Result);
        Assert.AreEqual(answer.Expectation, missed.Expectation);
        Assert.Greater(answer.Surprise, 0);
        Assert.Less(missed.Surprise, 0);
        Assert.AreEqual(M18Focus.Cue, interested.Focus);
        Withdrawn(quiet);
        Compare(true, false, out var refused);
        Assert.AreEqual(0, refused.Expectation);
        Assert.AreEqual(0, refused.Surprise);
    }

    [Test]
    public void RepetitiveEventsLosePriorityLocally()
    {
        var mind = new M18Mind(197);
        var p = default(M18Plan);
        for (int i = 0; i < 12; i++)
        {
            p = mind.Tick(Cue(35, 1));
            if (i == 0) Assert.AreEqual(M18Focus.Cue, p.Focus);
            for (int j = 0; j < 5; j++) mind.Tick(Still());
        }
        Withdrawn(p);
        Assert.AreEqual(M18Focus.Cue, mind.Tick(Cue(28, 1)).Focus);
    }

    [Test]
    public void NewlyRaisedWristCanDrawOnlyTheEyes()
    {
        var mind = new M18Mind(197);
        var s = Still();
        mind.Tick(s);
        s.RightProgress = .31f;
        var p = mind.Tick(s);
        Assert.AreEqual(M18Focus.Hand, p.Focus);
        Assert.AreEqual(-1, p.Side);
        Assert.AreEqual(0, p.Reach);
        Assert.AreEqual(0, p.Step);
        for (int i = 0; i < 6; i++) p = mind.Tick(s);
        Withdrawn(p);

        mind = new M18Mind(197);
        mind.Tick(Still());
        s.LeftProgress = s.RightProgress;
        Withdrawn(mind.Tick(s));
    }

    static M18Mind Inspect(int side, out M18Input s)
    {
        var mind = new M18Mind(197);
        s = Still();
        // A side view keeps deliberate interception out of the choice.
        s.Facing = -.85f * side;
        M18Plan p = default;
        for (int i = 0; i < 240 && p.Reach == 0; i++) p = mind.Tick(s);
        Assert.AreEqual(M18Focus.Hand, p.Focus);
        Assert.Greater(p.Reach, 0);
        Assert.AreEqual(side, p.Side);
        s.Item = new M18ObjectSense { Visible = true, HitSide = side, Impulse = .45f,
            Position = new Vector3(.17f * side, -.06f, .22f) };
        if (side > 0) s.LeftProgress = .65f;
        else s.RightProgress = .65f;
        return mind;
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void AReleasedGoalCanStillHaveARealConsequenceWhileTheWristDescends(int side)
    {
        var mind = Inspect(side, out var s);
        s.Item.HitSide = 0;
        s.Item.Impulse = 0;
        var p = mind.Tick(s);
        for (int i = 0; i < 8 && p.Reach > 0; i++) p = mind.Tick(s);
        Assert.AreEqual("raised", p.Result);
        if (side > 0) s.LeftProgress = .36f;
        else s.RightProgress = .36f;
        s.Item.HitSide = side;
        s.Item.Impulse = .21f;
        p = mind.Tick(s);
        Assert.IsTrue(p.Incidental);
        Assert.AreEqual(0, p.Reach);
        Assert.Greater(side > 0 ? p.LeftRisk : p.RightRisk, .5f);
        s.LeftProgress = s.RightProgress = .04f;
        Assert.IsFalse(mind.Tick(s).Incidental);
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void InterestInAnAccidentCanResolveALocalChoiceButCannotCreateASequence(int side)
    {
        M18Plan Next(bool touched, bool moved, bool busy)
        {
            var mind = Inspect(side, out var s);
            if (!touched) s.Item.Impulse = 0;
            var p = mind.Tick(s);
            Assert.AreEqual(touched, p.Incidental);
            s.Item.Impulse = 0;
            s.Item.HitSide = 0;
            for (int i = 0; i < 8 && p.Reach > 0; i++) p = mind.Tick(s);
            Assert.AreEqual("raised", p.Result);
            s.Facing = 0;
            s.RightProgress = s.LeftProgress = .04f;
            s.Drives = new CompanionDrives(.48f, .19f, .27f, .32f);
            if (moved) s.Item.Position.y += .23f;
            if (busy) s.Sense = new M14Sense(true, 0, 0);
            for (int i = 0; i < 60; i++)
            {
                p = mind.Tick(s);
                if (p.Reach == 0) continue;
                if (p.ProbeDecisive)
                {
                    Assert.AreEqual(M18Focus.Object, p.Focus);
                    Assert.AreEqual(side, p.Side);
                    Assert.Greater(p.ProbeValue, .05f);
                    s.Item.HitSide = side;
                    s.Item.Impulse = .16f;
                    Assert.AreEqual("deflected", mind.Tick(s).Result);
                    s.Item.HitSide = 0;
                    s.Item.Impulse = 0;
                    s.Drives = new CompanionDrives(.1f, .88f, .4f, .1f);
                    for (int k = 0; k < 80; k++) Assert.Zero(mind.Tick(s).ProbeValue);
                }
                break;
            }
            return p;
        }
        Assert.IsTrue(Next(true, false, false).ProbeDecisive);
        Assert.Zero(Next(false, false, false).Reach);
        Assert.Zero(Next(true, true, false).Reach);
        Assert.Zero(Next(true, false, true).Reach);
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void AnIncidentalImpactChangesSelfInspectionOnlyNearTheSamePlace(int side)
    {
        int NextSide(bool hit, bool moved)
        {
            var mind = Inspect(side, out var s);
            if (!hit) s.Item.Impulse = 0;
            var p = mind.Tick(s);
            Assert.AreEqual(hit, p.Incidental);
            Assert.AreEqual(0, side > 0 ? p.RightRisk : p.LeftRisk);
            float risk = side > 0 ? p.LeftRisk : p.RightRisk;
            if (hit) Assert.Greater(risk, .9f);
            else Assert.AreEqual(0, risk);
            for (int i = 0; i < 8 && p.Result == "none"; i++)
            {
                p = mind.Tick(s);
                Assert.IsFalse(p.Incidental);
                // Repeated impacts in one sweep cannot refresh the memory.
                if (hit) Assert.Less(side > 0 ? p.LeftRisk : p.RightRisk, risk);
            }
            Assert.AreEqual("raised", p.Result);
            s.Item.HitSide = 0;
            s.Item.Impulse = 0;
            if (moved) s.Item.Position.x -= .30f * side;
            for (int i = 0; i < 720; i++)
            {
                // Identical passive motion makes the same arm worth revisiting.
                float lift = i == 22 ? .88f : 0;
                s.LeftProgress = side > 0 ? lift : 0;
                s.RightProgress = side < 0 ? lift : 0;
                p = mind.Tick(s);
                if (p.Reach <= 0) continue;
                Assert.AreEqual(M18Focus.Hand, p.Focus);
                Assert.AreEqual(hit && !moved, p.LeftRisk + p.RightRisk > 0);
                return p.Side;
            }
            return 0;
        }

        Assert.AreEqual(side, NextSide(false, false));
        Assert.AreEqual(side, NextSide(false, true));
        Assert.AreEqual(side, NextSide(true, true));
        Assert.AreEqual(-side, NextSide(true, false));
    }

    [Test]
    public void AHitNeedsAnActualLiftOfTheInspectingArm()
    {
        var mind = Inspect(1, out var s);
        s.LeftProgress = 0;
        Assert.IsFalse(mind.Tick(s).Incidental);
        s.LeftProgress = .65f;
        s.Item.HitSide = -1;
        var p = mind.Tick(s);
        Assert.IsFalse(p.Incidental);
        Assert.AreEqual(0, p.LeftRisk + p.RightRisk);

        mind = new M18Mind(197);
        Assert.Greater(Revisit(mind).Reach, 0);
        var cue = Cue(36, .25f);
        cue.LeftProgress = .65f;
        cue.Item = s.Item;
        cue.Item.HitSide = 1;
        p = mind.Tick(cue);
        Assert.AreEqual(M18Focus.Cue, p.Focus);
        Assert.IsFalse(p.Incidental);
        Assert.AreEqual(0, p.LeftRisk + p.RightRisk);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void IncidentalRiskNeedsAPresentObjectAndFadesUntilCleared(bool revoked)
    {
        var mind = Inspect(1, out var s);
        Assert.IsTrue(mind.Tick(s).Incidental);
        s.Item.HitSide = 0;
        s.Item.Impulse = 0;
        s.Item.Visible = false;
        for (int i = 0; i < 720; i++) Assert.AreEqual(0, mind.Tick(s).LeftRisk);
        s.Item.Visible = true;
        float remaining = mind.Tick(s).LeftRisk;
        Assert.Greater(remaining, 0);
        Assert.Less(remaining, .15f);
        s.Revoked = revoked;
        s.Cancel = !revoked;
        var p = mind.Tick(s);
        Withdrawn(p);
        Assert.AreEqual(0, p.LeftRisk);
        s.Revoked = s.Cancel = false;
        Assert.AreEqual(0, mind.Tick(s).LeftRisk);
    }

    [Test]
    public void RepeatedEvidenceIsEvaluatedRelativeToTheBodyInBothAxes()
    {
        var high = Revisit(new M18Mind(197), 35, .55f);
        var low = Revisit(new M18Mind(197), 35, .65f);
        var left = Revisit(new M18Mind(197), 28, .55f);
        var far = Revisit(new M18Mind(197), 35, .21f);
        Assert.AreEqual(M18Focus.Cue, high.Focus);
        Assert.IsTrue(high.HoldTravel);
        Assert.Greater(high.Reach, 0);
        Assert.Greater(low.Reach, 0);
        Assert.Greater(left.Reach, 0);
        Assert.AreEqual(1, high.Side);
        Assert.AreEqual(-1, left.Side);
        Assert.Greater(high.Lift, low.Lift);
        Assert.Less(high.Y, low.Y);
        Assert.AreEqual(0, far.Reach);
        Assert.AreEqual(0, far.Step);
    }

    [Test]
    public void AShortAdjustmentIsProposedOnceAndNeverTracksTheCursor()
    {
        var mind = new M18Mind(197);
        Assert.AreEqual(0, Revisit(mind, 40).Step);
        Assert.AreEqual(0, mind.Tick(Cue(41, .08f)).Step);
        var p = mind.Tick(Cue(40, .10f));
        Assert.Greater(p.Step, 0);
        Assert.LessOrEqual(p.Step, .28f);
        Assert.AreEqual(0, p.Reach);
        Assert.IsFalse(p.HoldTravel);
        for (int i = 0; i < 32; i++)
        {
            p = mind.Tick(Cue(40 + i % 2, .1f));
            Assert.AreEqual(0, p.Step);
            Assert.AreEqual(0, p.Reach);
        }
    }

    [TestCase("revoked")]
    [TestCase("interrupted")]
    [TestCase("cancelled")]
    [TestCase("busy")]
    [TestCase("moving")]
    [TestCase("unstable")]
    [TestCase("away")]
    [TestCase("expired")]
    [TestCase("moved")]
    [TestCase("invalid")]
    [TestCase("unmeasured")]
    public void AnInvalidatedQuestionDropsItsTargetImmediately(string reason)
    {
        var mind = new M18Mind(197);
        Assert.Greater(Revisit(mind).Reach, 0);
        var s = Cue(36, .9f);
        switch (reason)
        {
            case "revoked": s.Revoked = true; s.CueY = float.NaN; break;
            case "interrupted": s.Sense = new M14Sense(false, 0, .1f, true); break;
            case "cancelled": s.Cancel = true; break;
            case "busy": s.Sense = new M14Sense(true, 0, .1f); break;
            case "moving": s.Walking = true; break;
            case "unstable": s.Speed = .29f; break;
            case "away": s.Away = true; break;
            case "expired": s = Still(); break;
            case "moved": s = Cue(21, .9f); break;
            case "invalid": s.Height = float.NaN; break;
            case "unmeasured": s.LeftProgress = -1; break;
        }
        var p = mind.Tick(s);
        Withdrawn(p);
        Assert.AreEqual(reason, p.Result);
        for (int i = 0; i < 8; i++) Withdrawn(mind.Tick(Still()));
    }

    [Test]
    public void LosingAuthorityReleasesAnUnfinishedProposalWithoutACall()
    {
        var mind = new M18Mind(197);
        Assert.Greater(Revisit(mind).Reach, 0);
        var s = Cue(36, .9f);
        s.Free = false;
        var interrupted = mind.Tick(s);
        Withdrawn(interrupted);
        Assert.AreEqual("interrupted", interrupted.Result);
        s.Free = true;
        for (int i = 0; i < 7; i++) Withdrawn(mind.Tick(s));
    }

    [Test]
    public void AnUnconfirmedCommandAndAOneSampleSpikeCannotClaimAnOutcome()
    {
        var mind = new M18Mind(197);
        Assert.Greater(Revisit(mind).Reach, 0);
        var s = Cue(36, .8f);
        s.LeftProgress = .67f;
        Assert.AreEqual("none", mind.Tick(s).Result);
        s.LeftProgress = 0;
        s.RightProgress = .80f;
        var p = default(M18Plan);
        for (int i = 0; i < 14; i++)
        {
            p = mind.Tick(s);
            if (p.Result != "none") break;
        }
        Assert.AreEqual("blocked", p.Result);
        Withdrawn(p);
    }

    // Three minutes of closed-loop test observations. The response is a
    // deterministic fixture, not evidence of the live actor's motion.
    static List<int> Trace(int seed, M18Input s, bool blocked, out int active)
    {
        var mind = new M18Mind(seed);
        var trace = new List<int>();
        active = 0;
        bool lifting = false;
        for (int i = 0; i < 720; i++)
        {
            var p = mind.Tick(s);
            Assert.AreEqual(0, p.Step);
            if (p.Result != "none") Assert.AreEqual(blocked ? "blocked" : "raised", p.Result);
            if (p.Reach > 0)
            {
                Assert.AreEqual(M18Focus.Hand, p.Focus);
                Assert.IsTrue(p.HoldTravel);
                if (!lifting) trace.Add((i + 1) * p.Side);
                active++;
            }
            lifting = p.Reach > 0;
            s.LeftProgress = !blocked && p.Side == 1 ? p.Reach * .68f : 0;
            s.RightProgress = !blocked && p.Side == -1 ? p.Reach * .68f : 0;
        }
        return trace;
    }

    [Test]
    public void QuietSelfInspectionCanSaturateWithoutNewEvidence()
    {
        var s = Still();
        s.Away = true;
        s.CueY = float.NaN;
        s.Sense = new M14Sense(false, -.85f, .9f);
        var attempts = Trace(197, s, false, out int active);
        Assert.IsNotEmpty(attempts);
        Assert.LessOrEqual(attempts.Count, 2);
        Assert.Less(active, 72);
        CollectionAssert.AreEqual(attempts, Trace(197, s, false, out _));
        CollectionAssert.AreNotEqual(attempts, Trace(718, s, false, out _));

        s.Drives = new CompanionDrives(.85f, .01f, .1f, .9f);
        Assert.IsEmpty(Trace(197, s, false, out _));
    }

    [Test]
    public void ABlockedArmIsNotRetriedOnATimer()
    {
        var attempts = Trace(197, Still(), true, out _);
        Assert.IsNotEmpty(attempts);
        Assert.LessOrEqual(attempts.Count, 2);
        if (attempts.Count > 1) Assert.Less(attempts[0] * attempts[1], 0);
    }

    [Test]
    public void FocusedWorkAndUnknownPostureNeverAccumulateABurst()
    {
        var mind = new M18Mind(197);
        var s = Still();
        s.Sense = new M14Sense(true, .65f, .90f);
        for (int i = 0; i < 720; i++) Withdrawn(mind.Tick(s));
        for (int i = 0; i < 8; i++) Withdrawn(mind.Tick(Still()));
        s = Still();
        s.Stable = false;
        for (int i = 0; i < 720; i++) Withdrawn(mind.Tick(s));
        s.Stable = true;
        s.LeftProgress = -1;
        s.RightProgress = float.NaN;
        for (int i = 0; i < 720; i++) Withdrawn(mind.Tick(s));
    }
}
#endif
