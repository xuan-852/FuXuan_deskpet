#if UNITY_EDITOR
using System.IO;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class R45AttentionTests
{
    static ContextObservation Frame(double now, float? visual = null, bool granted = true,
        bool region = true, bool ready = true, long epoch = 1, bool flow = true,
        ContextEventKind window = ContextEventKind.None, float wx = .3f, float width = .25f,
        float wy = .4f, float vy = .4f, float nose = 0f)
        => new ContextObservation(now, epoch, granted, ready, true, .50f, 0f, 1f / 63f,
            flow, false, 0f, 0f, false, window, wx, wy, width, .4f,
            window == ContextEventKind.None ? 0f : .70f, visualFresh: visual.HasValue,
            visualX: visual.GetValueOrDefault(), visualY: vy, visualStrength: .66f,
            visualAuthorized: region, noseBearingDeg: nose);

    static bool Offer(IContextAttention37 policy, ContextObservation c, out M18Plan plan)
    {
        plan = default;
        return policy.OfferContext(ref plan, in c);
    }

    static void Warm(IContextAttention37 policy)
    {
        for (int i = 0; i < 9; ++i) Assert.IsFalse(Offer(policy, Frame(i * .25), out _));
    }

    [Test]
    public void ReplacesOnlyTheAttentionProvider()
    {
        string yaml = File.ReadAllText(Path.Combine(Application.streamingAssetsPath,
            "Profiles", "r37dyn.yaml")).Replace("attention.context37", "attention.context45");
        using var graph = FxRuntime.Compile(yaml, true);
        Assert.AreEqual("attention.context45", graph.Provider(FxRuntime.R37AttentionPort));
        Assert.AreEqual("sensor.m15dyn", graph.Provider(FxRuntime.SensorFactory));
        Assert.AreEqual("workspace.priority37", graph.Provider(FxRuntime.Clearance));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void AdmittedPixelGlanceFollowsMeasuredChangeWithoutExtendingTheBudget(bool flow)
    {
        var old = new ContextAttention37();
        var next = new R45Attention();
        Warm(old);
        Warm(next);
        var onset = Frame(2.25, .25f, flow: flow);
        Assert.IsTrue(Offer(old, onset, out _));
        Assert.IsTrue(Offer(next, onset, out var start));
        var shift = Frame(2.75, .32f, flow: flow, vy: .45f);
        Assert.IsTrue(Offer(old, shift, out var locked));
        Assert.IsTrue(Offer(next, shift, out var tracked));
        Assert.AreEqual(locked.X, start.X);
        Assert.That(tracked.X, Is.GreaterThan(locked.X).And.LessThan(.32f));
        Assert.That(tracked.Y, Is.GreaterThan(locked.Y).And.LessThan(.45f));
        Assert.AreEqual(M18Focus.Horizon, tracked.Look);
        Assert.IsTrue(tracked.Desktop);
        Assert.AreEqual(0, tracked.Reach);
        Assert.AreEqual(0, tracked.Step);
        Assert.AreEqual(0, tracked.Turn);
        Assert.AreEqual(old.Weight, next.Weight);
        Assert.IsTrue(Offer(next, Frame(3), out var held));
        Assert.AreEqual(tracked.X, held.X, "a stale pulse must not push the aim onward");
        Assert.IsTrue(Offer(next, Frame(3.25, .35f), out _));
        Assert.IsFalse(next.Live(1, 3.50), "a late receipt must not extend this glance");
        Assert.IsFalse(Offer(next, Frame(3.50, .35f), out _));
        Assert.IsFalse(Offer(next, Frame(3.75, .35f), out _));
    }

    [Test]
    public void NoRedirectToAnotherSourceOrThroughAStaleGap()
    {
        var next = new R45Attention();
        Warm(next);
        Assert.IsTrue(Offer(next, Frame(2.25, .30f), out var origin));
        foreach (var sample in new[] {
            Frame(2.50, window: ContextEventKind.WindowMove, wx: .36f),
            Frame(2.75, .84f),
            Frame(3.00, .37f, nose: 83f),
            Frame(3.25, .37f)
        })
        {
            Assert.IsTrue(Offer(next, sample, out var plan));
            Assert.AreEqual(origin.X, plan.X);
        }
    }

    [Test]
    public void MatchingGeometryFollowsButChangesInExtentDoNotRetarget()
    {
        var next = new R45Attention();
        Warm(next);
        const ContextEventKind move = ContextEventKind.WindowMove;
        Assert.IsTrue(Offer(next, Frame(2.25, window: move), out var origin));
        Assert.IsTrue(Offer(next, Frame(2.50, window: move, wx: .39f), out var shifted));
        Assert.That(shifted.X, Is.GreaterThan(origin.X).And.LessThan(.39f));
        Assert.IsTrue(Offer(next, Frame(2.75, window: move, wx: .42f, width: .60f), out var held));
        Assert.AreEqual(shifted.X, held.X);
        Assert.IsFalse(Offer(next, Frame(3, window: ContextEventKind.WindowVanish, wx: .39f), out _));
        Assert.IsFalse(next.IsPresenting);
    }

    [TestCase(false, true, 1)]
    [TestCase(true, false, 1)]
    [TestCase(true, true, 2)]
    public void SameTickRevocationOrEpochChangeInvalidatesReceipt(bool granted, bool region, int epoch)
    {
        var next = new R45Attention();
        Warm(next);
        Assert.IsTrue(Offer(next, Frame(2.25, .31f), out _));
        Assert.IsTrue(next.Live(1, 2.25));
        Assert.IsFalse(Offer(next, Frame(2.25, granted: granted, region: region, epoch: epoch), out _));
        Assert.IsFalse(next.IsPresenting);
        Assert.IsFalse(next.Live(1, 2.25));
        Assert.IsFalse(next.Witness(1, 2.26, Vector2.one, Vector2.one, Vector2.one, false));
        Assert.IsFalse(Offer(next, Frame(2.5, epoch: epoch), out _));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void VanishCancelsActiveOrQueuedVisualChange(bool ready)
    {
        var next = new R45Attention();
        Warm(next);
        Assert.AreEqual(ready, Offer(next, Frame(2.25, .30f, ready: ready), out _));
        Assert.IsFalse(Offer(next, Frame(2.50, window: ContextEventKind.WindowVanish), out _));
        Assert.IsFalse(Offer(next, Frame(2.75), out _));
        Assert.IsFalse(next.Live(1, 2.75));
    }

    [Test]
    public void ABrieflyOccupiedSlotRetainsTheFreshCueButNeverTakesTheArm()
    {
        var next = new R45Attention();
        Warm(next);
        var occupied = new M18Plan { Reach = .4f, Focus = M18Focus.Hand, X = .89f };
        var c = Frame(2.25, .3f);
        Assert.IsFalse(next.OfferContext(ref occupied, in c));
        Assert.AreEqual(.4f, occupied.Reach);
        Assert.AreEqual(.89f, occupied.X);
        Assert.IsTrue(Offer(next, Frame(2.5), out var glanced));
        Assert.AreEqual(.30f, glanced.X);
        Assert.AreEqual(ContextEventKind.VisualChange, next.ActiveKind);
        var repeated = Frame(2.5, .35f);
        Assert.IsFalse(next.OfferContext(ref occupied, in repeated));
        Assert.IsFalse(next.Live(1, 2.5));
    }
}
#endif
