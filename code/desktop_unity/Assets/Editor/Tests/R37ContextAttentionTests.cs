#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M4;
using FuXuanPet.Core.Perception;
using NUnit.Framework;
using UnityEngine;

public sealed class R37ContextAttentionTests
{
    static M18Input BaseInput(double now, long epoch = 1, bool flow = true, bool free = true)
    {
        return new M18Input
        {
            Sense = new M14Sense(flow, 0, 0),
            Free = free, Stable = true, ActorX = .5f, Aspect = 16f / 9f,
            Height = .45f, CellX = 1f / 63f, CellY = 1f / 35f,
            Drives = new CompanionDrives(.2f, .5f, .3f, .2f),
            Desktop = new DesktopDecisionSample(now, epoch, ResidentView.DesktopEmpty) { OnGround = true, Valid = true }
        };
    }

    static ContextObservation Ctx(double now, long epoch = 1, bool flow = true, bool authorized = true,
        bool ready = true, bool hasCaret = false, float caretX = .8f, bool typing = false,
        ContextEventKind win = ContextEventKind.None, float wx = .8f, float wy = .4f, float ww = .3f, float wh = .4f,
        float ws = .65f)
    {
        return new ContextObservation(now, epoch, authorized, ready, true, .5f, 0, 1f / 63f,
            flow, hasCaret, caretX, .85f, typing, win, wx, wy, ww, wh, ws);
    }

    static bool Offer(ContextAttention37 p, ContextObservation c, out M18Plan plan)
    {
        plan = new M18Plan { Motive = "busy" };
        return p.OfferContext(ref plan, in c);
    }

    [Test]
    public void BaselineSensorDropsTransitionsWhileContextSensorRetainsCoarseKind()
    {
        using var baseline = new M15DesktopSense { ObserveWindows = true };
        using var dyn = (M15DesktopSense)Context37Exports.CreateDynamicSensor();
        dyn.ObserveWindows = true;
        var geom = new DesktopGeometry(new DesktopRect(0, 0, 640, 360), 64, 36);
        VisibleDesktopWindow[] Box(int left, int right, int top = 60, int bottom = 220) => new[]
        {
            new VisibleDesktopWindow(new DesktopRect(left, top, right, bottom), geom)
        };
        VisibleDesktopWindow[] Both(int l1, int r1, int l2, int r2) => new[]
        {
            new VisibleDesktopWindow(new DesktopRect(l1, 60, r1, 220), geom),
            new VisibleDesktopWindow(new DesktopRect(l2, 30, r2, 150), geom)
        };
        for (int i = 0; i < 4; i++)
        {
            baseline.TestSample(.25 * i, 0, 30, 20, false, geom, Box(400, 560), true);
            dyn.TestSample(.25 * i, 0, 30, 20, false, geom, Box(400, 560), true);
        }
        baseline.TestSample(1.0, 1, 30, 20, false, geom, Both(400, 560, 20, 190), true);
        dyn.TestSample(1.0, 1, 30, 20, false, geom, Both(400, 560, 20, 190), true);
        Assert.IsTrue(dyn.Window.Appeared);
        Assert.Greater(dyn.Window.Strength, .5f);
        Assert.AreEqual(0f, baseline.Window.Strength, "baseline M15 drops Appeared when workspace enabled");

        for (int i = 5; i <= 8; i++)
        {
            baseline.TestSample(.25 * i, 0, 30, 20, false, geom, Both(400, 560, 20, 190), true);
            dyn.TestSample(.25 * i, 0, 30, 20, false, geom, Both(400, 560, 20, 190), true);
        }
        var resized = new[]
        {
            new VisibleDesktopWindow(new DesktopRect(400, 60, 560, 220), geom),
            new VisibleDesktopWindow(new DesktopRect(10, 20, 200, 160), geom)
        };
        baseline.TestSample(2.5, 0, 30, 20, false, geom, resized, true);
        dyn.TestSample(2.5, 0, 30, 20, false, geom, resized, true);
        Assert.AreEqual(0f, baseline.Window.Strength);
        Assert.AreEqual(0f, dyn.Window.DX, 1e-6);
        Assert.AreEqual(ContextEventKind.WindowResize, ContextObservation.ClassifyWindow(dyn.Window));

        var onlyFirst = new[] { new VisibleDesktopWindow(new DesktopRect(400, 60, 560, 220), geom) };
        baseline.TestSample(3.0, 0, 30, 20, false, geom, onlyFirst, true);
        dyn.TestSample(3.0, 0, 30, 20, false, geom, onlyFirst, true);
        Assert.AreEqual(ContextEventKind.WindowVanish, ContextObservation.ClassifyWindow(dyn.Window));
        var input = BaseInput(3.0);
        var ctx = ContextObservation.Capture(input, new R32Workspace.Sample(.3f, .8f, 0, 0, 0, false),
            dyn.Window, 0, true, true);
        Assert.IsFalse(ctx.HasWindowTarget);
    }

    [Test]
    public void LocusNeedsStableCaretTypingAndFiresOnceAcrossPausesAndJitter()
    {
        var p = new ContextAttention37();
        int starts = 0;
        bool was = false;
        for (double t = 0; t <= 60.01; t += .25)
        {
            bool burst = (t >= 10 && t < 20) || (t >= 21 && t < 30) || (t >= 31 && t < 40) ||
                         (t >= 41 && t < 50) || (t >= 51 && t <= 60);
            float jitter = Mathf.Sin((float)t * 2f) * .015f;
            var c = Ctx(t, hasCaret: burst, caretX: .8f + jitter, typing: burst);
            bool ok = Offer(p, c, out var plan);
            bool nowActive = ok && plan.Desktop && plan.Look == M18Focus.Horizon;
            if (nowActive && !was) starts++;
            if (nowActive)
            {
                Assert.AreEqual("glimpse", plan.Motive);
                Assert.AreEqual(M18Focus.None, plan.Focus);
                Assert.AreEqual(0, plan.Reach);
                Assert.AreEqual(0, plan.Brace);
                Assert.AreEqual(0, plan.Step);
                Assert.AreEqual(0, plan.Turn);
                Assert.AreEqual(.8f, plan.X, .03f);
            }
            was = nowActive;
        }
        Assert.AreEqual(1, starts, "one stable locus gets one soft acknowledgment, not per-key or pause looks");
        Assert.AreEqual(0f, p.Weight);
        Assert.IsFalse(p.Live(1, 60.5));
    }

    [Test]
    public void LocusTransferFiresInNewDirectionAndRapidBackAndForthIsCooldownBound()
    {
        var p = new ContextAttention37();
        var aims = new System.Collections.Generic.List<float>();
        bool was = false;
        for (double t = 0; t <= 70.01; t += .25)
        {
            float caret = t < 12 ? .8f : t < 34 ? .25f : .8f;
            bool active = Offer(p, Ctx(t, hasCaret: true, caretX: caret, typing: true), out var plan) &&
                plan.Desktop && plan.Look == M18Focus.Horizon;
            if (active && !was) aims.Add(plan.X);
            was = active;
        }
        Assert.AreEqual(3, aims.Count, "initial locus + two distant transfers, ignoring sub-cooldown bounce");
        Assert.That(aims[0], Is.EqualTo(.8f).Within(.05f));
        Assert.That(aims[1], Is.EqualTo(.25f).Within(.05f));
        Assert.That(aims[2], Is.EqualTo(.8f).Within(.05f));
    }

    [Test]
    public void TypingWithoutCaretOrWithoutFlowNeverClaimsLocusTarget()
    {
        var p = new ContextAttention37();
        for (double t = 0; t <= 40.01; t += .25)
        {
            var ws = new R32Workspace.Sample(.5f, .85f, 900, 5, 0, true, -1, -1);
            Assert.IsTrue(ws.Typing);
            Assert.IsFalse(ws.HasCaret);
            var input = BaseInput(t);
            var c = ContextObservation.Capture(input, ws, default, 0, true, true);
            var plan = new M18Plan { Motive = "busy" };
            Assert.IsFalse(p.OfferContext(ref plan, in c));
            Assert.IsFalse(p.IsPresenting);
        }
        var p2 = new ContextAttention37();
        for (double t = 0; t <= 20.01; t += .25)
            Assert.IsFalse(Offer(p2, Ctx(t, flow: false, hasCaret: true, caretX: .8f, typing: false), out _));
    }

    [Test]
    public void LatchedOpenGlanceSurvivesVanishOfPulseThenReleasesNaturally()
    {
        var p = new ContextAttention37();
        int starts = 0;
        double totalActive = 0;
        bool was = false;
        for (double t = 0; t <= 12.01; t += .25)
        {
            var kind = Mathf.Abs((float)t - 4f) < .01f ? ContextEventKind.WindowOpen : ContextEventKind.None;
            var c = Ctx(t, flow: false, win: kind, wx: .25f, wy: .45f, ws: kind == ContextEventKind.WindowOpen ? .65f : 0);
            bool active = Offer(p, c, out var plan) && plan.Look == M18Focus.Horizon;
            if (active)
            {
                totalActive += .25;
                Assert.AreEqual(.25f, plan.X, 1e-4);
                Assert.AreEqual(.45f, plan.Y, 1e-4);
                Assert.IsTrue(plan.FollowWithHead);
            }
            if (active && !was) starts++;
            was = active;
        }
        Assert.AreEqual(1, starts, "single one-shot open pulse produces exactly one bounded episode");
        Assert.That(totalActive, Is.InRange(1.0, 1.8));
        Assert.AreEqual(ContextEventKind.None, p.ActiveKind);
    }

    [Test]
    public void ResizeGlanceAndDuplicateLayoutCooldown()
    {
        var p = new ContextAttention37();
        int starts = 0;
        bool was = false;
        for (double t = 0; t <= 30.01; t += .25)
        {
            ContextEventKind kind = ContextEventKind.None;
            if (Mathf.Abs((float)t - 4f) < .01f || Mathf.Abs((float)t - 10f) < .01f ||
                Mathf.Abs((float)t - 25f) < .01f)
                kind = ContextEventKind.WindowResize;
            bool active = Offer(p, Ctx(t, flow: false, win: kind, wx: .3f, wy: .4f,
                ws: kind == ContextEventKind.WindowResize ? 1f : 0), out _);
            if (active && !was)
            {
                starts++;
                Assert.AreEqual(ContextEventKind.WindowResize, p.ActiveKind);
            }
            was = active;
        }
        Assert.AreEqual(2, starts, "t=10 duplicate resize inside cooldown suppressed, t=25 after cooldown allowed");
    }

    [Test]
    public void VanishNeverAimsAndCancelsNearbyActiveGlance()
    {
        var p = new ContextAttention37();
        bool saw = false;
        for (double t = 0; t < 6; t += .25)
        {
            var kind = t >= 4 ? ContextEventKind.WindowMove : ContextEventKind.None;
            var c = Ctx(t, win: kind, wx: .3f, wy: .4f, ws: kind == ContextEventKind.WindowMove ? .8f : 0);
            if (Offer(p, c, out var plan)) { saw = true; Assert.AreEqual(.3f, plan.X, 1e-4); }
        }
        Assert.IsTrue(saw);
        var vanishNear = Ctx(6.25, win: ContextEventKind.WindowVanish, wx: .31f, wy: .41f, ws: .55f);
        Assert.IsFalse(Offer(p, vanishNear, out _));
        Assert.IsFalse(p.IsPresenting);
        Assert.IsFalse(p.Live(1, 6.25));

        var p2 = new ContextAttention37();
        for (double t = 0; t < 10; t += .25)
        {
            var kind = t > 3 && t < 5 ? ContextEventKind.WindowVanish : ContextEventKind.None;
            Assert.IsFalse(Offer(p2, Ctx(t, win: kind, wx: .2f, wy: .2f,
                ws: kind == ContextEventKind.None ? 0 : .55f), out _));
        }
    }

    [Test]
    public void NotReadyStopsActiveGlanceAndLeaseImmediately()
    {
        var p = new ContextAttention37();
        for (double t = 0; t <= 3.01; t += .25) Offer(p, Ctx(t), out _);
        Assert.IsTrue(Offer(p, Ctx(3.25, win: ContextEventKind.WindowOpen), out _));
        Assert.IsTrue(p.Live(1, 3.25));
        Assert.IsFalse(Offer(p, Ctx(3.5, ready: false, win: ContextEventKind.WindowOpen), out _));
        Assert.IsFalse(p.IsPresenting);
        Assert.IsFalse(p.Live(1, 3.5));
    }

    [Test]
    public void OccupiedArmAndPlanFieldsAreNeverBorrowed()
    {
        var p = new ContextAttention37();
        for (double t = 0; t <= 3.01; t += .25) Offer(p, Ctx(t), out _);
        var c = Ctx(3.25, win: ContextEventKind.WindowOpen, wx: .85f);
        var plan = new M18Plan { Motive = "reach", Look = M18Focus.Hand, Focus = M18Focus.Hand, Reach = .5f };
        var copy = plan;
        Assert.IsFalse(p.OfferContext(ref plan, in c));
        Assert.AreEqual(copy.Reach, plan.Reach);
        Assert.AreEqual(copy.Look, plan.Look);
        Assert.AreEqual(copy.Motive, plan.Motive);
        Assert.IsFalse(p.IsPresenting);

        Assert.IsTrue(Offer(p, Ctx(3.5, win: ContextEventKind.WindowOpen, wx: .88f), out var okPlan));
        Assert.IsTrue(okPlan.Desktop);
        Assert.IsFalse(Offer(p, Ctx(3.75, ready: false), out var stopPlan));
        Assert.IsFalse(stopPlan.Desktop);
    }

    [Test]
    public void RevokeWipesLocusMemoryAndEpochChangeInvalidatesLease()
    {
        var leaseProbe = new ContextAttention37();
        double activeAt = -1, lastT = 0;
        for (double t = 0; t <= 6.01; t += .25)
        {
            lastT = t;
            if (Offer(leaseProbe, Ctx(t, hasCaret: true, caretX: .8f, typing: true), out _))
            { activeAt = t; break; }
        }
        Assert.Greater(activeAt, 0);
        double mid = lastT + .5;
        for (double t = lastT + .25; t < mid; t += .25)
            Offer(leaseProbe, Ctx(t, hasCaret: true, caretX: .8f, typing: true), out _);
        Offer(leaseProbe, Ctx(mid, hasCaret: true, caretX: .8f, typing: true), out _);
        Assert.IsTrue(leaseProbe.IsPresenting);
        Assert.IsTrue(leaseProbe.Live(1, mid));
        Assert.IsFalse(leaseProbe.Live(2, mid));
        Assert.IsFalse(Offer(leaseProbe, Ctx(mid + .25, epoch: 2, hasCaret: true, caretX: .8f, typing: true), out _));
        Assert.IsFalse(leaseProbe.IsPresenting);

        var p = new ContextAttention37();
        for (double t = 0; t <= 6.01; t += .25)
            Offer(p, Ctx(t, hasCaret: true, caretX: .78f, typing: true), out _);
        Assert.IsFalse(Offer(p, Ctx(6.25, authorized: false), out _));
        Assert.IsFalse(p.IsPresenting);
        int starts = 0; bool was = false;
        for (double t = 6.5; t <= 14; t += .25)
        {
            bool active = Offer(p, Ctx(t, hasCaret: true, caretX: .78f, typing: true), out _);
            if (active && !was) starts++;
            was = active;
        }
        Assert.AreEqual(1, starts, "revocation wipes previous locus familiarity, warmup + stability re-learns cleanly");
    }

    [Test]
    public void TimeGapOrBackwardClockResetsWithoutCrash()
    {
        var p = new ContextAttention37();
        Offer(p, Ctx(5, win: ContextEventKind.WindowOpen), out _);
        Assert.IsFalse(Offer(p, Ctx(4.0, win: ContextEventKind.WindowOpen), out _));
        Assert.AreEqual("reset", p.Reason);
        Assert.IsFalse(p.IsPresenting);
        Assert.IsFalse(Offer(p, Ctx(10.0, win: ContextEventKind.WindowOpen), out _));
        Assert.AreEqual("reset", p.Reason);
    }

    [Test]
    public void RepeatedSalientEventsAreBoundedByBudget()
    {
        var p = new ContextAttention37();
        double activeTime = 0;
        for (double t = 0; t <= 30.01; t += .25)
        {
            ContextEventKind kind = ContextEventKind.None;
            float wx = .2f;
            double cycle = t - 3.0;
            if (cycle >= 0 && Math.Abs(cycle % 2.0) < .01)
            {
                kind = ContextEventKind.WindowOpen;
                wx = ((int)(cycle / 2.0) % 2 == 0) ? .22f : .78f;
            }
            if (Offer(p, Ctx(t, flow: false, win: kind, wx: wx), out _)) activeTime += .25;
        }
        Assert.That(activeTime, Is.LessThan(15.0), "attention budget prevents continuous staring under event spam");
    }

    [Test]
    public void WitnessRequiresSameEpochAlignedAnglesAndConsumesOnce()
    {
        var p = new ContextAttention37();
        bool started = false;
        double tStart = 0;
        for (double t = 0; t < 6 && !started; t += .25)
        {
            if (Offer(p, Ctx(t, win: ContextEventKind.WindowOpen), out var plan))
            {
                started = true;
                tStart = t;
                Assert.IsTrue(plan.FollowWithHead);
            }
        }
        Assert.IsTrue(started);
        var aim = new Vector2(.5f, .2f);
        var eyes = new Vector2(5.5f, 2.25f);
        var head = new Vector2(6.75f, 2.55f);
        Assert.IsFalse(p.Witness(2, tStart + .01, aim, eyes, head, true));
        Assert.IsFalse(p.Witness(1, tStart + .01, aim, Vector2.zero, head, true));
        Assert.IsFalse(p.Witness(1, tStart + .08, aim, eyes, head, true));
        Assert.IsFalse(p.Witness(1, tStart + .15, aim, eyes, head, true));
        Assert.IsTrue(p.Witness(1, tStart + .22, aim, eyes, head, true));
        Assert.IsFalse(p.Witness(1, tStart + .25, aim, eyes, head, true));
        Assert.AreEqual(1, p.WitnessCount);
    }

    [Test]
    public void YamlSwapsPreserveDailyShellAndSingleCommit()
    {
        (string name, int size, string sensor, string attention)[] cases =
        {
            ("daily", 102, "sensor.m15", "attention.shared37"),
            ("r37ctx", 102, "sensor.m15", "attention.context37"),
            ("r37dyn", 102, "sensor.m15dyn", "attention.context37"),
            ("r37dynoff", 102, "sensor.off", "attention.context37"),
        };
        foreach (var item in cases)
        {
            using var graph = FxRuntime.Compile(File.ReadAllText(Path.Combine(
                Application.streamingAssetsPath, "Profiles", item.name + ".yaml")), true);
            var ids = graph.Units.Select(u => u.Id).ToArray();
            Assert.AreEqual(item.size, ids.Length, item.name);
            Assert.AreEqual(item.sensor, graph.Provider(FxRuntime.SensorFactory), item.name);
            Assert.AreEqual(item.attention, graph.Provider(FxRuntime.R37AttentionPort), item.name);
            Assert.AreEqual("planner.m18", graph.Provider(FxRuntime.Brain));
            Assert.AreEqual("motion.m17", graph.Provider(FxRuntime.Worker));
            Assert.AreEqual(1, ids.Count(id => id == "body.commit"));
            Assert.AreEqual("workspace.priority37", graph.Provider(FxRuntime.Clearance));
        }
    }

    static ContextObservation VCtx(double now, bool visualAuth, bool fresh, float vx = .2f, float vy = .4f, float strength = .5f) =>
        new ContextObservation(now, 1, true, true, true, .06f, 0, 1f / 63f, false, false, 0, .85f, false,
            ContextEventKind.None, 0, 0, 0, 0, 0, .5f, .2f, .2f, fresh, vx, vy, strength, visualAuth);

    static bool OfferOccupied(ContextAttention37 p, in ContextObservation c, bool occupied, out M18Plan plan)
    {
        plan = new M18Plan { Motive = "busy" };
        if (occupied) plan.Look = M18Focus.Hand;
        return p.OfferContext(ref plan, in c);
    }

    [Test]
    public void LocusLongAbsenceResumeSurvivesStableWindowAndFiresOnce()
    {
        var p = new ContextAttention37();
        var starts = new System.Collections.Generic.List<double>();
        bool was = false;
        for (double t = 0; t <= 100.001; t += .13)
        {
            bool typing = (t >= 5 && t < 15) || (t >= 78 && t < 96);
            bool ok = Offer(p, Ctx(t, hasCaret: typing, caretX: .8f, typing: typing), out var plan);
            bool active = ok && plan.Desktop && plan.Look == M18Focus.Horizon;
            if (active && !was) starts.Add(t);
            was = active;
        }
        Assert.AreEqual(2, starts.Count, "initial locus + one bounded re-look after 63s absence, not repeated looks");
        Assert.That(starts[0], Is.InRange(5.5, 7.5));
        Assert.That(starts[1], Is.InRange(78.5, 80.5), "resume latch must survive the .75s stable window");
        Assert.IsFalse(p.IsPresenting);

        // Shorter 20s absence to the same spot must NOT trigger a same-region return.
        var p2 = new ContextAttention37();
        int starts2 = 0;
        bool was2 = false;
        for (double t = 0; t <= 60.001; t += .13)
        {
            bool typing = (t >= 5 && t < 15) || (t >= 35 && t < 50);
            bool ok = Offer(p2, Ctx(t, hasCaret: typing, caretX: .8f, typing: typing), out var plan);
            bool active = ok && plan.Desktop && plan.Look == M18Focus.Horizon;
            if (active && !was2) starts2++;
            was2 = active;
        }
        Assert.AreEqual(1, starts2, "20s absence is not a long-absence return and same locus stays cooldown-limited");
    }

    [Test]
    public void PendingOpenInvalidatedByVanishEvenWhileOccupied()
    {
        ContextObservation Frame(double t, bool withVanish, out bool openPulse)
        {
            ContextEventKind kind = ContextEventKind.None;
            float wx = 0, wy = 0, ws = 0;
            openPulse = false;
            if (t >= 2.5 && t < 2.56) { kind = ContextEventKind.WindowMove; wx = .2f; wy = .4f; ws = .7f; }
            else if (t >= 3.4 && t < 3.45) { kind = ContextEventKind.WindowOpen; wx = .25f; wy = .4f; ws = .7f; openPulse = true; }
            else if (withVanish && t >= 3.8 && t < 3.86) { kind = ContextEventKind.WindowVanish; wx = .25f; wy = .4f; ws = .55f; }
            return Ctx(t, flow: false, ready: true, win: kind, wx: wx, wy: wy, ws: ws);
        }
        var p = new ContextAttention37();
        var p2 = new ContextAttention37();
        int pAfter = 0, p2After = 0, pNewSide = 0;
        for (int step = 0; step <= 160; step++)
        {
            double t = step * .05;
            bool occupied = t >= 3.6 && t < 4.05;
            var c1 = t >= 5.0 && t < 5.1
                ? Ctx(t, flow: false, win: ContextEventKind.WindowOpen, wx: .78f, wy: .45f, ws: .7f)
                : Frame(t, true, out _);
            OfferOccupied(p, c1, occupied, out var plan1);
            if (t >= 4.05 && t < 5.0 && plan1.Motive == "glimpse" && plan1.Desktop) pAfter++;
            if (t >= 5.0 && plan1.Motive == "glimpse" && Mathf.Abs(plan1.X - .78f) < .02f) pNewSide++;

            var c2 = Frame(t, false, out _);
            OfferOccupied(p2, c2, occupied, out var plan2);
            if (t >= 4.05 && t < 5.0 && plan2.Motive == "glimpse" && plan2.Desktop) p2After++;
        }
        Assert.AreEqual(0, pAfter, "vanished queued target must never be glanced after occupancy clears");
        Assert.Greater(p2After, 0, "control without Vanish still consumes the valid pending Open within its .8s TTL");
        Assert.Greater(pNewSide, 0, "later genuine Open on the opposite side still earns one glance");
    }

    [Test]
    public void ActiveWindowGlanceCancelsOnlyOnMatchingVanish()
    {
        var p = new ContextAttention37();
        for (int step = 0; step <= 50; step++)
        {
            double t = step * .05;
            var kind = step == 50 ? ContextEventKind.WindowOpen : ContextEventKind.None;
            Offer(p, Ctx(t, flow: false, win: kind, wx: .30f, wy: .45f, ws: kind == ContextEventKind.WindowOpen ? .7f : 0), out _);
        }
        Assert.IsTrue(p.IsPresenting);
        Offer(p, Ctx(2.8, flow: false, win: ContextEventKind.WindowVanish, wx: .85f, wy: .45f, ws: .55f), out _);
        Assert.IsTrue(p.IsPresenting, "vanish at a distant unrelated spot must not cancel this glance");
        Offer(p, Ctx(3.0, flow: false, win: ContextEventKind.WindowVanish, wx: .32f, wy: .45f, ws: .55f), out _);
        Assert.IsFalse(p.IsPresenting, "vanish at the looked-at source cancels immediately");
        Assert.AreEqual(ContextEventKind.None, p.ActiveKind);
    }

    [Test]
    public void VisualChangeRequiresVisualAuthorizationAndAdaptsToRepeatedFlicker()
    {
        var p = new ContextAttention37();
        for (double t = 2; t <= 20.01; t += .5)
            Assert.IsFalse(Offer(p, VCtx(t, false, true), out _), "revoked visual authorization never triggers visual glance");

        var p2 = new ContextAttention37();
        int starts = 0, flickerOffers = 0;
        bool was = false, checkedUncertainty = false;
        for (double t = 2; t <= 24.001; t += .25)
        {
            bool fresh = flickerOffers++ % 2 == 0; // 2 Hz fresh pixel-diff hotspots
            bool ok = Offer(p2, VCtx(t, true, fresh), out var plan);
            bool active = ok && plan.Desktop && plan.Look == M18Focus.Horizon;
            if (active && !was) starts++;
            if (active)
            {
                Assert.AreEqual(ContextEventKind.VisualChange, p2.ActiveKind);
                if (!checkedUncertainty)
                {
                    Assert.AreEqual(.05f, p2.AimUncertainty, 1e-4f, "coarse pixel cluster carries larger aim uncertainty than caret");
                    Assert.AreEqual(0, plan.Step);
                    Assert.AreEqual(0, plan.Turn);
                    checkedUncertainty = true;
                }
            }
            was = active;
        }
        Assert.IsTrue(checkedUncertainty);
        Assert.AreEqual(1, starts, "22s of repeated 2Hz flicker produces one bounded glance, never chasing every change");
    }

    [Test]
    public void VisualRevokeCancelsActiveVisualGlanceImmediately()
    {
        var p = new ContextAttention37();
        for (double t = 0; t <= 2.001; t += .25) Offer(p, VCtx(t, true, false), out _);
        Offer(p, VCtx(2.2, true, true), out _);
        Assert.IsTrue(p.IsPresenting);
        Offer(p, VCtx(2.3, false, false), out _);
        Assert.IsFalse(p.IsPresenting, "losing visual region authorization cancels active visual glance at once");
    }

    [Test]
    public void ScreenChangesRealPixelDiffAndRevokeBaseline()
    {
        var profile = ScriptableObject.CreateInstance<ScreenPerceptionProfile>();
        profile.blockDifference = .22f;
        profile.hotspotStrength = .28f;
        profile.sampleHz = 2f;
        profile.targetTtlSeconds = 5f;
        try
        {
            var sc = new ScreenChanges(profile);
            var region = new RectInt(0, 0, 640, 384);
            var screen = new Vector2Int(1280, 800);
            Assert.IsTrue(sc.Authorize(region, screen));
            byte[] Pattern(int leftMode, int rightMode) => MakeBgraPattern(region.width, region.height, leftMode, rightMode);

            Assert.IsTrue(sc.TryBegin(out var t1));
            Assert.IsTrue(sc.Submit(t1, Pattern(0, 0), .25));
            Assert.IsFalse(sc.TryConsume(.3, out _), "first frame after Authorize only sets baseline");

            Assert.IsTrue(sc.TryBegin(out var t2));
            Assert.IsTrue(sc.Submit(t2, Pattern(0, 0), .75));
            Assert.IsFalse(sc.TryConsume(.8, out _), "unchanged static image emits no hotspot");

            Assert.IsTrue(sc.TryBegin(out var t3));
            Assert.IsTrue(sc.Submit(t3, Pattern(0, 1), 1.25));
            Assert.IsTrue(sc.TryConsume(1.3, out var hitRight), "local pixel change produces a real ScreenChanges hotspot");
            Assert.That(hitRight.Pixel.x, Is.GreaterThan(350), "right patch hotspot lies on the right of region");
            Assert.That(hitRight.Pixel.y, Is.InRange(110, 250), "bottom-up BGRA row order maps hotspot to logical vertical band");

            sc.Revoke();
            Assert.IsFalse(sc.Region.HasValue);
            Assert.IsFalse(sc.TryBegin(out _));

            Assert.IsTrue(sc.Authorize(region, screen));
            Assert.IsTrue(sc.TryBegin(out var t4));
            Assert.IsTrue(sc.Submit(t4, Pattern(1, 2), 5.0));
            Assert.IsFalse(sc.TryConsume(5.05, out _), "re-authorize baseline must not diff against pre-revoke pixels");

            Assert.IsTrue(sc.TryBegin(out var t5));
            Assert.IsTrue(sc.Submit(t5, Pattern(2, 2), 5.5));
            Assert.IsTrue(sc.TryConsume(5.55, out var hitLeft), "fresh change after re-authorize is detected");
            Assert.That(hitLeft.Pixel.x, Is.LessThan(150), "left patch hotspot lies on the left of region");

            // Temporary ResetBaseline keeps Region grant, invalidates pending and old baseline.
            Assert.IsTrue(sc.TryBegin(out var t6));
            Assert.IsTrue(sc.Submit(t6, Pattern(2, 1), 6.0));
            Assert.IsTrue(sc.TryConsume(6.05, out _), "control: right change before baseline reset produces hotspot");
            Assert.IsTrue(sc.TryBegin(out var prePauseTicket), "ticket issued before pause for generation check");
            sc.ResetBaseline();
            Assert.IsTrue(sc.Region.HasValue, "ResetBaseline preserves the region grant unlike Revoke");
            Assert.IsFalse(sc.Submit(prePauseTicket, Pattern(2, 0), 6.2),
                "ticket issued before ResetBaseline is invalidated by generation bump");
            Assert.IsTrue(sc.TryBegin(out var t7));
            Assert.IsTrue(sc.Submit(t7, Pattern(2, 0), 6.5));
            Assert.IsFalse(sc.TryConsume(6.55, out _), "after ResetBaseline first capture only builds new baseline");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(profile);
        }
    }

    static byte[] MakeBgraPattern(int rw, int rh, int leftMode, int rightMode)
    {
        byte[] bgra = new byte[rw * rh * 4];
        for (int py = 0; py < rh; ++py)
        {
            int bufRow = rh - 1 - py;
            for (int px = 0; px < rw; ++px)
            {
                int c = px * 24 / rw, r = py * 16 / rh;
                int mode = c < 3 && r >= 5 && r < 11 ? leftMode : c >= 16 && c < 20 && r >= 5 && r < 11 ? rightMode : 0;
                int o = (bufRow * rw + px) * 4;
                bgra[o] = mode == 1 ? (byte)40 : mode == 2 ? (byte)240 : (byte)40;
                bgra[o + 1] = mode == 1 ? (byte)230 : mode == 2 ? (byte)225 : (byte)44;
                bgra[o + 2] = mode == 1 ? (byte)240 : mode == 2 ? (byte)45 : (byte)48;
                bgra[o + 3] = 255;
            }
        }
        return bgra;
    }

    static ContextObservation VisFrame(double t, bool fresh, bool ready = true, bool vAuth = true,
        float vx = .22f, float noseDeg = 0f, float hx = .06f) =>
        new ContextObservation(t, 1, true, ready, true, hx, 0, 1f / 63f, false, false, 0, .85f, false,
            ContextEventKind.None, 0, 0, 0, 0, 0, .5f, .2f, .2f, fresh, vx, .3f, .55f, vAuth, noseDeg, hx);

    static ContextObservation ArcFrame(double t, bool open, float wx, float noseDeg, float hx) =>
        new ContextObservation(t, 1, true, true, true, hx, 0, 1f / 63f, false, false, 0, .85f, false,
            open ? ContextEventKind.WindowOpen : ContextEventKind.None, wx, .4f, .25f, .3f, open ? .6f : 0f,
            .5f, .2f, .2f, false, 0, 0, 0, false, noseDeg, hx);

    [Test]
    public void PendingVisualSurvivesTransientNotReadyTickAndClearsOnAuthLoss()
    {
        var p1 = new ContextAttention37();
        for (int step = 0; step <= 20; step++) Offer(p1, VisFrame(step * .1, false), out _);
        Assert.IsFalse(Offer(p1, VisFrame(2.1, true, ready: false), out _), "not-ready tick cannot fire yet");
        Assert.IsTrue(Offer(p1, VisFrame(2.2, false, ready: true), out var planA), "fresh visual held .1s survives not-ready");
        Assert.AreEqual("glimpse", planA.Motive);
        Assert.AreEqual(.22f, planA.X, 1e-4f);

        var p2 = new ContextAttention37();
        for (int step = 0; step <= 20; step++) Offer(p2, VisFrame(step * .1, false), out _);
        Assert.IsFalse(Offer(p2, VisFrame(2.1, true, ready: false), out _));
        Assert.IsFalse(Offer(p2, VisFrame(2.6, false, ready: false), out _), "still not-ready at .5s does not fire");
        Assert.IsFalse(Offer(p2, VisFrame(3.0, false, ready: true), out _), "pending visual older than .8s must expire");

        var p3 = new ContextAttention37();
        for (int step = 0; step <= 20; step++) Offer(p3, VisFrame(step * .1, false), out _);
        Assert.IsFalse(Offer(p3, VisFrame(2.1, true, ready: false), out _));
        Assert.IsFalse(Offer(p3, VisFrame(2.2, false, ready: true, vAuth: false), out _));
        Assert.IsFalse(Offer(p3, VisFrame(2.3, false, ready: true, vAuth: true), out _), "visual auth loss wipes pending visual");
    }

    [Test]
    public void OutOfArcSkipsTargetBehindNoseDirection()
    {
        var p = new ContextAttention37();
        for (int step = 0; step <= 20; step++) Offer(p, ArcFrame(step * .1, false, .1f, 80f, .5f), out _);
        Assert.IsFalse(Offer(p, ArcFrame(2.1, true, .1f, 80f, .5f), out _), "left target far behind right-facing nose is out of arc");
        Assert.AreEqual("out-of-arc", p.Reason);
        Assert.IsTrue(Offer(p, ArcFrame(2.3, true, .1f, 0f, .5f), out var plan), "same target fires once nose faces back within arc");
        Assert.AreEqual(.1f, plan.X, 1e-3f);

        var ctrl = new ContextAttention37();
        for (int step = 0; step <= 20; step++) Offer(ctrl, ArcFrame(step * .1, false, .1f, 0f, .5f), out _);
        Assert.IsTrue(Offer(ctrl, ArcFrame(2.1, true, .1f, 0f, .5f), out var plan2));
        Assert.AreEqual(.1f, plan2.X, 1e-3f);
    }

    static byte[] MakeLocalFrame(int rw, int rh, System.Action<byte[], int, int> paint)
    {
        byte[] b = new byte[rw * rh * 4];
        for (int i = 0; i < b.Length; i += 4) { b[i] = 40; b[i + 1] = 44; b[i + 2] = 48; b[i + 3] = 255; }
        paint(b, rw, rh);
        return b;
    }

    static void PutLocal(byte[] b, int rw, int rh, int x, int y, byte blue, byte green, byte red)
    {
        if (x < 0 || x >= rw || y < 0 || y >= rh) return;
        int o = ((rh - 1 - y) * rw + x) * 4;
        b[o] = blue; b[o + 1] = green; b[o + 2] = red; b[o + 3] = 255;
    }

    static bool FeedDetector(IScreenChangeDetector d, byte[] bgra, double now, out ScreenHotspot hit)
    {
        Assert.IsTrue(d.TryBegin(out var ticket));
        Assert.IsTrue(d.Submit(ticket, bgra, now));
        return d.TryConsume(now, out hit);
    }

    [Test]
    public void RegionChangeDetectorGeneralScrollThinJumpAndNoise()
    {
        var profile = ScriptableObject.CreateInstance<ScreenPerceptionProfile>();
        profile.blockDifference = .22f;
        profile.hotspotStrength = .28f;
        profile.sampleHz = 2f;
        profile.targetTtlSeconds = 5f;
        try
        {
            IScreenChangeDetector region = new ContextAttention37().CreatePixelDetector(profile);
            Assert.IsInstanceOf<RegionChangeDetector>(region);
            var legacy = new ScreenChanges(profile);
            var rect = new RectInt(0, 0, 960, 640);
            var screen = new Vector2Int(1920, 1080);
            Assert.IsTrue(region.Authorize(rect, screen));
            Assert.IsTrue(legacy.Authorize(rect, screen));

            // 1. Continuous internal scroll (11px and 12px step) across 29 phases.
            int regionScroll = 0, legacyScroll = 0;
            bool scrollInside = true;
            foreach (int stepPx in new[] { 11, 12 })
            {
                for (int phase = 0; phase < 29; phase++)
                {
                    byte[] Frame(int off) => MakeLocalFrame(960, 640, (b, w, h) =>
                    {
                        for (int y = 150; y < 450; y++)
                            if (((y + off) % 29 + 29) % 29 < 14)
                                for (int x = 200; x < 500; x++) PutLocal(b, w, h, x, y, 240, 225, 45);
                    });
                    region.ResetBaseline(); legacy.ResetBaseline();
                    double t0 = 100 + phase * 2 + (stepPx - 11) * 100;
                    FeedDetector(region, Frame(phase), t0, out _);
                    FeedDetector(legacy, Frame(phase), t0, out _);
                    bool rHit = FeedDetector(region, Frame(phase + stepPx), t0 + .5, out var rhit);
                    bool lHit = FeedDetector(legacy, Frame(phase + stepPx), t0 + .5, out _);
                    if (rHit) { regionScroll++; if (Mathf.Abs(rhit.Pixel.x - 350) > 120 || Mathf.Abs(rhit.Pixel.y - 300) > 120) scrollInside = false; }
                    if (lHit) legacyScroll++;
                }
            }
            TestContext.Out.WriteLine($"[B5] scroll internal detected: region={regionScroll}/58 legacy={legacyScroll}/58");
            Assert.GreaterOrEqual(regionScroll, 50, "general detector catches internal scroll movement");
            Assert.Greater(regionScroll, legacyScroll);
            Assert.IsTrue(scrollInside, "scroll hotspot stays inside scrolling rectangle");

            // 2. Thin 320x12 bar at 31 arbitrary y positions.
            int regionThin = 0, legacyThin = 0;
            var missedR = new System.Collections.Generic.List<int>();
            for (int y0 = 70; y0 <= 100; y0++)
            {
                byte[] WithBar(bool on) => MakeLocalFrame(960, 640, (b, w, h) =>
                {
                    if (on) for (int y = y0; y < y0 + 12; y++) for (int x = 200; x < 520; x++) PutLocal(b, w, h, x, y, 40, 230, 240);
                });
                region.ResetBaseline(); legacy.ResetBaseline();
                double t0 = 500 + (y0 - 70) * 2;
                FeedDetector(region, WithBar(false), t0, out _);
                FeedDetector(legacy, WithBar(false), t0, out _);
                if (FeedDetector(region, WithBar(true), t0 + .5, out _)) regionThin++; else missedR.Add(y0);
                if (FeedDetector(legacy, WithBar(true), t0 + .5, out _)) legacyThin++;
            }
            TestContext.Out.WriteLine($"[B5] thin bar detected: region={regionThin}/31 legacy={legacyThin}/31 missedY=[{string.Join(",", missedR)}]");
            Assert.GreaterOrEqual(regionThin, 25);
            Assert.Greater(regionThin, legacyThin);

            // 3. Equal-brightness jumps: both removal and appearance happen in one frame.
            byte[] JumpBlock(int bx) => MakeLocalFrame(960, 640, (b, w, h) =>
            {
                for (int y = 200; y < 280; y++) for (int x = bx; x < bx + 160; x++) PutLocal(b, w, h, x, y, 40, 230, 240);
            });
            byte[] BaseOnly() => MakeLocalFrame(960, 640, (b, w, h) => { });
            region.ResetBaseline(); legacy.ResetBaseline();
            FeedDetector(region, BaseOnly(), 1000, out _);
            FeedDetector(legacy, BaseOnly(), 1000, out _);
            Assert.IsTrue(FeedDetector(region, JumpBlock(80), 1000.5, out var app));
            Assert.AreEqual(160f, app.Pixel.x, 75f);
            FeedDetector(legacy, JumpBlock(80), 1000.5, out _);
            Assert.IsTrue(FeedDetector(region, JumpBlock(720), 1001.0, out var j1));
            Assert.IsTrue(FeedDetector(region, JumpBlock(80), 1001.5, out var j2));
            Assert.IsTrue(FeedDetector(region, JumpBlock(720), 1002.0, out var j3));
            float lhx = 0, lhx2 = 0;
            // Fresh legacy pass on identical sequence for honest comparison log.
            legacy.ResetBaseline();
            FeedDetector(legacy, BaseOnly(), 2000, out _);
            FeedDetector(legacy, JumpBlock(80), 2000.5, out _);
            if (legacy.TryBegin(out var tj1)) { legacy.Submit(tj1, JumpBlock(720), 2001.0); legacy.TryConsume(2001.0, out var lh1); lhx = lh1.Pixel.x; }
            if (legacy.TryBegin(out var tj2)) { legacy.Submit(tj2, JumpBlock(80), 2001.5); legacy.TryConsume(2001.5, out var lh2); lhx2 = lh2.Pixel.x; }
            TestContext.Out.WriteLine($"[B5] jumps region x: {j1.Pixel.x:F1}, {j2.Pixel.x:F1}, {j3.Pixel.x:F1}; legacy jump x: {lhx:F1}, {lhx2:F1}");
            Assert.AreEqual(800f, j1.Pixel.x, 80f, "L->R jump points to new R position");
            Assert.AreEqual(160f, j2.Pixel.x, 80f, "R->L jump points to new L position");
            Assert.AreEqual(800f, j3.Pixel.x, 80f, "second L->R jump points to new R position");

            // 4. Static negative and sparse random noise negative.
            region.ResetBaseline();
            FeedDetector(region, BaseOnly(), 3000, out _);
            int staticFalse = 0;
            for (int i = 1; i <= 20; i++) if (FeedDetector(region, BaseOnly(), 3000 + i * .5, out _)) staticFalse++;
            Assert.AreEqual(0, staticFalse);
            region.ResetBaseline(); legacy.ResetBaseline();
            byte[] NoiseFrame(int frame) => MakeLocalFrame(960, 640, (b, w, h) =>
            {
                var rng = new System.Random(1234 + frame * 7919);
                for (int k = 0; k < 960 * 640; k++)
                    if (rng.NextDouble() < .005) PutLocal(b, w, h, k % 960, k / 960, 240, 230, 240);
            });
            FeedDetector(region, NoiseFrame(0), 4000, out _);
            FeedDetector(legacy, NoiseFrame(0), 4000, out _);
            int rNoise = 0, lNoise = 0;
            for (int i = 1; i <= 60; i++)
            {
                if (FeedDetector(region, NoiseFrame(i), 4000 + i * .5, out _)) rNoise++;
                if (FeedDetector(legacy, NoiseFrame(i), 4000 + i * .5, out _)) lNoise++;
            }
            TestContext.Out.WriteLine($"[B5] sparse 0.5% noise hotspots in 60 frames: region={rNoise} legacy={lNoise}; region avgMs={region.AvgSubmitMs:F3} maxMs={region.MaxSubmitMs:F3}");
            Assert.LessOrEqual(rNoise, lNoise);
            Assert.AreEqual(0, rNoise, "uniform sparse noise below cell threshold produces zero hotspots");
            Assert.Less(region.AvgSubmitMs, 15f, "pixel diff stays within CPU budget");

            // 5. Revoke and ResetBaseline invalidate tickets and suppress cross-boundary diff.
            Assert.IsTrue(FeedDetector(region, JumpBlock(80), 4100, out _));
            region.Revoke();
            Assert.IsFalse(region.TryBegin(out _));
            Assert.IsFalse(region.TryConsume(4100.1, out _));
            Assert.IsTrue(region.Authorize(rect, screen));
            Assert.IsTrue(region.TryBegin(out var stale));
            region.ResetBaseline();
            Assert.IsFalse(region.Submit(stale, BaseOnly(), 4100.5), "pre-reset ticket rejected");
            Assert.IsTrue(region.TryBegin(out var freshT));
            Assert.IsTrue(region.Submit(freshT, JumpBlock(720), 4101.0));
            Assert.IsFalse(region.TryConsume(4101.1, out _), "first frame after ResetBaseline only rebuilds baseline");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(profile);
        }
    }

    [Test]
    public void PixelDetectorRevokeResetWipesAllChannelsAndOldTickets()
    {
        var profile = ScriptableObject.CreateInstance<ScreenPerceptionProfile>();
        profile.blockDifference = .22f; profile.hotspotStrength = .28f; profile.sampleHz = 2f; profile.targetTtlSeconds = 5f;
        try
        {
            IScreenChangeDetector d = new RegionChangeDetector(profile);
            var rect = new RectInt(10, 12, 480, 360);
            var screen = new Vector2Int(1920, 1080);
            byte[] Frame(int mode) => MakeLocalFrame(480, 360, (b, w, h) =>
            {
                // Non-zero RGB everywhere (40,44,48 base; patch has distinct non-zero B,G,R).
                if (mode == 1) for (int y = 80; y < 200; y++) for (int x = 60; x < 200; x++) PutLocal(b, w, h, x, y, 40, 230, 240);
                if (mode == 2) for (int y = 150; y < 280; y++) for (int x = 260; x < 420; x++) PutLocal(b, w, h, x, y, 240, 225, 45);
            });
            Assert.IsTrue(d.Authorize(rect, screen));
            Assert.IsFalse(FeedDetector(d, Frame(0), 1.0, out _));
            Assert.IsTrue(FeedDetector(d, Frame(1), 1.5, out _));
            Assert.IsTrue(d.TryBegin(out var preRevokeTicket));

            // Revoke wipes everything; stale ticket rejected; re-auth against Frame(0)
            // must only build baseline even though Frame(0) differs from pre-revoke frame.
            d.Revoke();
            Assert.IsNull(d.Region);
            Assert.IsFalse(d.TryBegin(out _));
            Assert.IsFalse(d.TryConsume(1.6, out _));
            int producedBefore = d.ProducedCount;
            Assert.IsFalse(d.Submit(preRevokeTicket, Frame(2), 1.7));
            Assert.AreEqual(producedBefore, d.ProducedCount);
            Assert.IsTrue(d.Authorize(rect, screen));
            Assert.IsFalse(FeedDetector(d, Frame(0), 2.0, out _), "re-auth first frame only builds fresh baseline");
            Assert.IsFalse(FeedDetector(d, Frame(0), 2.5, out _), "no residual RGB survives Revoke/Authorize");
            Assert.IsTrue(FeedDetector(d, Frame(2), 3.0, out _), "new baseline works after revoke");

            // ResetBaseline (privacy pause) repeated every frame wipes once and is idempotent.
            Assert.IsTrue(d.TryBegin(out var prePause));
            d.ResetBaseline();
            d.ResetBaseline();
            Assert.IsFalse(d.Submit(prePause, Frame(1), 3.2), "ticket from before ResetBaseline is invalid");
            Assert.IsFalse(FeedDetector(d, Frame(0), 3.3, out _), "first post-pause frame builds baseline without hotspot");
            Assert.IsFalse(FeedDetector(d, Frame(0), 3.6, out _), "post-pause baseline matches current pixels, not pre-pause RGB");

            // Region change (Authorize different rect) also wipes baseline & last point.
            var rect2 = new RectInt(30, 40, 480, 360);
            Assert.IsTrue(d.Authorize(rect2, screen));
            Assert.IsFalse(FeedDetector(d, Frame(1), 4.0, out _), "region change first frame only builds baseline");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(profile);
        }
    }

    [Test]
    public void ContextSensorInstanceIsIsolatedPerFactoryCall()
    {
        using var a = Context37Exports.CreateDynamicSensor();
        using var b = Context37Exports.CreateDynamicSensor();
        Assert.AreNotSame(a, b);
        a.RevokeObservation();
        ((M15DesktopSense)b).TestSample(.25, 1, 30, 20, false, default, new VisibleDesktopWindow[0], true);
        Assert.IsTrue(a.IsSuppressed);
        Assert.IsFalse(b.IsSuppressed);
    }
}
#endif
