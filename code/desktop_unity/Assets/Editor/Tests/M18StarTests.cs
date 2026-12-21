#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class M18StarTests
{
    const float Dt = 1f / 60;
    static readonly Vector3 Far = new Vector3(.3f, -.5f, .3f);

    static void Rest(M18Star star, float dt = Dt, int side = 1, float x = 0)
    {
        var chest = Vector3.right * x;
        star.Step(dt, side, chest, chest + Vector3.up * .28f,
            chest + Far, chest + Far + Vector3.down * .15f, chest - Far, chest - Far + Vector3.down * .15f);
    }

    // Translate one measured forearm across the star, including passes which
    // overlap the silhouette but deliberately miss in depth.
    static void Sweep(M18Star star, Vector3 hand, float dt, bool wind = false, bool contacts = true,
        bool right = false)
    {
        var l = right ? Far : hand;
        var r = right ? hand : Far;
        star.Step(dt, 1, Vector3.zero, Vector3.up * .28f,
            l + Vector3.up * .21f, l, r + Vector3.up * .21f, r, wind, contacts);
    }

    static Vector3 StartingPoint()
    {
        var s = new M18Star();
        Rest(s);
        return s.Position;
    }

    [Test]
    public void UnopposedFieldClearsTheCheekOnBothSidesAfterAChangeOfSlope()
    {
        // Cross both sides of the torso rather than jittering around x=0.
        // Short head-to-chest distances and an adjacent edge used to pin
        // the field even without disturbances. No moving limbs in this test.
        int longest = 0;
        float closest = float.PositiveInfinity;
        foreach (float y in new[] { .181f, .192f, .21f, .245f, .28f })
        foreach (float x in new[] { -.02f, 0, .02f })
        foreach (int side in new[] { -1, 1 })
        foreach (int vertical in new[] { -1, 0, 1 })
        foreach (int delay in new[] { 0, 180, 375 })
        {
            var star = new M18Star();
            var head = new Vector3(x, y, -.02f);
            int previous = 0, last = 0;
            for (int i = 0; i < delay + 1800; i++)
            {
                bool gust = i > delay && i <= delay + 2;
                star.Step(Dt, side, Vector3.zero, head, Far, Far * 1.1f, -Far, -Far * 1.1f,
                    true, false, side > 0 ? -.288f : -9, side > 0 ? 9 : .288f,
                    gust ? Vector2.up * (vertical * .36f) : Vector2.zero);
                if (i <= delay) continue;
                var p = star.Position;
                closest = Mathf.Min(closest, new Vector2(p.x - x, p.y - y).magnitude);
                int zone = p.x > .09f ? 1 : p.x < -.09f ? -1 : 0;
                if (zone != 0 && zone != previous) { previous = zone; last = i - delay; }
                longest = Mathf.Max(longest, i - delay - last);
            }
        }
        Assert.LessOrEqual(longest * Dt, 12);
        Assert.Greater(closest, .18f);
    }

    [Test]
    public void FreeOrbitRemainsLocalAndClearOfTheFace()
    {
        var star = new M18Star();
        Rest(star);
        float excursion = 0, minX = 1, maxX = -1;
        var origin = star.Position;
        for (int i = 0; i < 1800; i++)
        {
            Rest(star);
            excursion = Mathf.Max(excursion, (star.Position - origin).magnitude);
            minX = Mathf.Min(minX, star.Position.x);
            maxX = Mathf.Max(maxX, star.Position.x);
            Vector3 offset = star.Position - star.Anchor;
            Assert.Less(Mathf.Abs(offset.x), .26f);
            Assert.Less(Mathf.Abs(offset.y), .08f);
            Assert.Less(Mathf.Abs(offset.z), .06f);
            Assert.Less(star.Position.y + M18Star.Radius, .1f);
        }
        Assert.Greater(excursion, .39f);
        Assert.Less(minX, -.16f);
        Assert.Greater(maxX, .21f);
        Assert.AreEqual(0, star.Hits);
        Assert.AreEqual(Vector3.zero, star.WindDelta);
    }

    [Test]
    public void NearAnEdgeTheOrbitDeflectsInsteadOfClippingOrTeleporting()
    {
        var star = new M18Star();
        const float edge = -.27f;
        float min = float.PositiveInfinity;
        for (int i = 0; i < 900; ++i)
        {
            var p = star.Position;
            star.Step(Dt, 1, Vector3.zero, Vector3.up * .28f, Far, Far + Vector3.down * .15f,
                -Far, -Far + Vector3.down * .15f, stageLeft: edge, stageRight: 5);
            min = Mathf.Min(min, star.Position.x);
            if (i > 0) Assert.Less((star.Position - p).magnitude, .01f);
        }
        Assert.Greater(min, edge + M18Star.Radius + .01f);
        Assert.Less(min, -.08f);
        Assert.AreEqual(0, star.Hits);
    }

    [Test]
    public void InwardPreferencesMirrorAndScaleIndependentlyOfFrameRate()
    {
        var a = new M18Star();
        var b = new M18Star();
        Rest(a);
        Rest(b, side: -1);
        for (int i = 0; i < 120; i++)
        {
            Rest(a, 1f / 30);
            for (int j = 0; j < 4; j++) Rest(b, 1f / 120, -1);
        }
        var mirror = new Vector3(-a.Position.x, a.Position.y, a.Position.z);
        Assert.Less((b.Position - mirror).magnitude, .001f);
    }

    [Test]
    public void MovingBodyLeavesTheFieldBehindThenSettles()
    {
        var star = new M18Star();
        var resting = new M18Star();
        Rest(star);
        Rest(resting);
        float start = star.Anchor.x;
        for (int i = 1; i <= 60; i++)
        {
            Rest(star, x: i * .006f);
            Rest(resting);
        }
        Assert.Less(star.Anchor.x - start, .35f);
        Assert.Greater(star.Anchor.x - start, .24f);
        // Subtract the unforced motion at the same phase. The star can be
        // ahead of its anchor while still lagging the actual translation.
        Assert.Less(star.Position.x - resting.Position.x, .36f);
        Assert.Greater(star.WindDelta.x, 0);
        for (int i = 0; i < 360; i++) Rest(star, x: .36f);
        Assert.AreEqual(start + .36f, star.Anchor.x, 1e-4f);
        var rest = star.Position - star.Anchor;
        Assert.Less(Mathf.Abs(rest.x), .26f);
        Assert.Less(Mathf.Abs(rest.y), .08f);
        Assert.Less(Mathf.Abs(rest.z), .06f);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void CrossingWithNoEndpointOverlapTransfersNormalVelocity(bool right)
    {
        var star = new M18Star();
        Vector3 p = StartingPoint();
        Sweep(star, p - Vector3.right * .18f, Dt, right: right);
        Sweep(star, p + Vector3.right * .18f, .08f, right: right);
        Assert.AreEqual(right ? -1 : 1, star.HitSide);
        Assert.AreEqual(1, star.Hits);
        Assert.Greater(star.ImpactDelta.x, 0);
        Assert.GreaterOrEqual(right ? star.RightGap : star.LeftGap, -1e-5f);
        Assert.AreEqual(Vector3.zero, star.WindDelta);
    }

    [Test]
    public void TangentialSlipTurnsTheGemAndDragDissipatesIt()
    {
        var star = new M18Star();
        var control = new M18Star();
        Vector3 p = StartingPoint();
        foreach (var body in new[] { star, control })
        {
            Sweep(body, p - new Vector3(.12f, .02f, 0), Dt);
            Sweep(body, p + new Vector3(.08f, .07f, 0), .10f, contacts: body == star);
        }
        Assert.That(star.Hits, Is.GreaterThan(0));
        Assert.Zero(control.Spin);
        float peak = Mathf.Abs(star.Spin);
        Assert.Greater(peak, .1f);
        float roll = star.Roll;
        for (int i = 0; i < 90; i++) Sweep(star, Far, Dt, contacts: false);
        Assert.Less(Mathf.Abs(star.Spin), peak * .05f);
        Assert.Greater(Mathf.Abs(star.Roll - roll), .02f);
    }

    [Test]
    public void ALocalSweepHasADirectionButOneCellAndATeleportHaveNone()
    {
        var draft = new M18Draft();
        var cell = new Vector2(3, 26);
        var pitch = new Vector2(.13f, .14f);
        var target = cell + Vector2.right * .5f;
        Assert.AreEqual(Vector2.zero, draft.Sample(true, cell, target, pitch));
        Assert.AreEqual(Vector2.zero, draft.Sample(true, cell + Vector2.right * .34f, target, pitch));
        var forward = draft.Sample(true, cell + Vector2.right, target, pitch);
        Assert.Greater(forward.x, .1f);
        Assert.AreEqual(-forward, draft.Sample(true, cell, target, pitch));
        var up = draft.Sample(true, cell - Vector2.up, cell, pitch);
        Assert.Greater(up.y, 0);
        Assert.Zero(up.x);
        Assert.AreEqual(Vector2.zero, draft.Sample(true, cell + 8 * Vector2.right, target, pitch));
        Assert.AreEqual(Vector2.zero, draft.Sample(true, cell + 7 * Vector2.right, target, pitch));
        Assert.AreEqual(Vector2.zero, draft.Sample(false, cell, target, pitch));
        Assert.AreEqual(Vector2.zero, draft.Sample(true, cell + Vector2.right, target, pitch));
    }

    [Test]
    public void OpposingTangentialMomentumCanPersistWithoutAContactOrTimer()
    {
        var strong = new M18Star();
        var weak = new M18Star();
        var same = new M18Star();
        var across = new M18Star();
        foreach (var s in new[] { strong, weak, same, across })
        {
            Rest(s);
            Vector2 gust = s == strong ? Vector2.down * .36f : s == weak ? Vector2.down * .045f :
                s == same ? Vector2.up * .36f : Vector2.left * .36f;
            s.Step(Dt, 1, Vector3.zero, Vector3.up * .28f,
                Far, Far + Vector3.down * .15f, -Far, -Far + Vector3.down * .15f, draft: gust);
            for (int i = 0; i < 15 * 60; i++) Rest(s);
            Assert.AreEqual(0, s.Hits);
            Assert.Zero(s.Spin);
            Assert.AreEqual(s == strong ? -.74f : .74f, s.Circulation, .001f);
            Assert.Less((s.Position - s.Anchor).magnitude, .28f);
        }
        Assert.Greater(Vector3.Distance(strong.Position, weak.Position), .025f);
    }

    [Test]
    public void AWristMayExchangeMomentumWithTheOrbitWhileControlKeepsDrifting()
    {
        var star = new M18Star();
        var free = new M18Star();
        Vector3 p = StartingPoint();
        // The elbow is above the wrist. Sweep from above the inset, with
        // matched air movement and with/without a solid inset.
        foreach (var s in new[] { star, free })
        {
            Sweep(s, p + Vector3.up * .14f, Dt);
            Sweep(s, p - Vector3.up * .08f, .10f, contacts: s == star);
        }
        Assert.Greater(star.Hits, 0);
        Assert.Less(star.Circulation, 0);
        Assert.Greater(free.Circulation, 0);
        Assert.AreEqual(0, free.Hits);
    }

    [Test]
    public void OffCentrePressureCanLiftOneSideBeyondTheFreePathAndThenFade()
    {
        var stars = new[] { new M18Star(), new M18Star() };
        float high = 0;
        foreach (var s in stars)
        {
            Rest(s);
            var delta = s == stars[0] ? Vector2.up : Vector2.down;
            for (int i = 0; i < 2; i++)
                s.Step(Dt, 1, Vector3.zero, Vector3.up * .28f, Far, Far + Vector3.down * .15f,
                    -Far, -Far + Vector3.down * .15f, draft: delta * .36f);
            Assert.Greater(s.Slope * delta.y, .6f);
            for (int i = 0; i < 900; i++)
            {
                Rest(s);
                if (i > 120) high = Mathf.Max(high, s.Position.y);
                var offset = s.Position - Vector3.up * .28f;
                Assert.Greater(new Vector2(offset.x, offset.y).magnitude, .15f);
                Assert.Less((s.Position - s.Anchor).magnitude, .43f);
            }
            Assert.Less(Mathf.Abs(s.Slope), .45f);
            Assert.Zero(s.Hits);
            s.Reset();
            Assert.Zero(s.Slope);
        }
        Assert.Greater(high, .08f);
    }

    [Test]
    public void AirFromTheScreenCanMoveAnUnattendedObjectButNeverCountsAsAHit()
    {
        var a = new M18Star();
        var b = new M18Star();
        Rest(a);
        Rest(b);
        foreach (var body in new[] { a, b })
        {
            body.Step(Dt, 1, Vector3.zero, Vector3.up * .28f, Far, Far, -Far, -Far,
                wind: body == a, draft: new Vector2(.35f, -.05f));
            Assert.Zero(body.Hits);
            Assert.Zero(body.Spin);
            Assert.Zero(body.ImpactDelta.sqrMagnitude);
        }
        Assert.Greater(a.Velocity.x - b.Velocity.x, .25f);
    }

    [Test]
    public void NearMissCanMoveAirButDoesNotCreditContact()
    {
        Vector3 p = StartingPoint() + Vector3.forward * .12f;
        var calm = new M18Star();
        var moving = new M18Star();
        foreach (var star in new[] { calm, moving })
        {
            Sweep(star, p - Vector3.right * .08f, Dt);
            Sweep(star, p + Vector3.right * .08f, .1f, wind: star == moving);
            Assert.AreEqual(0, star.Hits);
            Assert.Greater(star.LeftGap, 0f);
        }
        Assert.Greater(moving.WindDelta.x, .01f);
        Assert.Greater(moving.Position.x, calm.Position.x);
        Assert.AreEqual(Vector3.zero, calm.WindDelta);
    }

    [Test]
    public void SeparationCannotApplyAttractionOrClaimAHit()
    {
        var star = new M18Star();
        Vector3 p = StartingPoint();
        Sweep(star, p + Vector3.right * .032f, Dt);
        Sweep(star, p + Vector3.right * .15f, .07f);
        Assert.AreEqual(0, star.Hits);
        Assert.AreEqual(0, star.HitSide);
        Assert.AreEqual(Vector3.zero, star.ImpactDelta);
        Assert.Less((star.Position - p).magnitude, .03f);
    }

    [Test]
    public void DisabledCouplingCannotFollowTheWrist()
    {
        var star = new M18Star();
        var baseline = new M18Star();
        Vector3 p = StartingPoint();
        Sweep(star, p - Vector3.right * .12f, Dt);
        Sweep(star, p + Vector3.right * .12f, .1f, contacts: false);
        Sweep(baseline, Far, Dt);
        Sweep(baseline, Far, .1f);
        Assert.Less((baseline.Position - star.Position).magnitude, .0005f);
        Assert.AreEqual(0, star.Hits);
    }

    [Test]
    public void PausedOrMissingMeasurementsCannotCreateAnImpulse()
    {
        var star = new M18Star();
        Vector3 p = StartingPoint();
        Sweep(star, p - Vector3.right * .1f, Dt);
        Sweep(star, p + Vector3.right * .1f, 1f, wind: true);
        Assert.AreEqual(Vector3.zero, star.WindDelta);
        Assert.AreEqual(0, star.Hits);
        Sweep(star, new Vector3(0, float.NaN, 0), Dt);
        Assert.IsFalse(star.Ready);
        Rest(star);
        Assert.AreEqual(p, star.Position);
        star.Reset();
        Assert.IsFalse(star.Ready);
    }
}
#endif
