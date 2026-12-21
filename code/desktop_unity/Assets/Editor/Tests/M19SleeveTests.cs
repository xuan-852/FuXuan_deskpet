#if FX_DAILY || UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;

public sealed class M19SleeveTests
{
    [Test]
    public void TrimYieldsOnlyToAReachablePartOfTheArm()
    {
        Vector3 a = Vector3.down * .13f, b = -a;
        Vector3 centre = Vector3.forward * .026f;
        Vector3 p = M19SleeveMath.TrimPressure(centre, a, b, .044f, Vector3.right);
        Assert.That(p.z, Is.EqualTo(.018f).Within(.0001f));
        Assert.Zero(p.x);
        Assert.AreEqual(Vector3.zero, M19SleeveMath.TrimPressure(centre + Vector3.up * .2f, a, b, .044f, p));
        Assert.AreEqual(Vector3.zero, M19SleeveMath.TrimPressure(centre * 2, a, b, .044f, p));
        Assert.That(M19SleeveMath.TrimPressure(Vector3.zero, a, b, .044f, Vector3.left).x,
            Is.EqualTo(-.044f).Within(.0001f));
    }

    [Test]
    public void MidspanPassIsSeenEvenWhenBothEndsClearTheForearm()
    {
        Vector3 origin = new Vector3(-.1f, 0, .012f);
        Vector3 rod = Vector3.right * .2f;
        Vector3 a = Vector3.down * .08f, b = Vector3.up * .08f;
        var d = M19SleeveMath.Separation(origin, rod, a, b, out float u);
        Assert.That(u, Is.EqualTo(.5f).Within(1e-5f));
        Assert.That(d.z, Is.EqualTo(.012f).Within(1e-6f));
        Assert.That(d.magnitude, Is.LessThan(.036f));
        Assert.That(Mathf.Min(origin.magnitude, (origin + rod).magnitude), Is.GreaterThan(.036f));
    }

    [Test]
    public void SphereAndPointContactDoNotMoveTheFixedAttachment()
    {
        Vector3 p = Vector3.zero;
        var d = M19SleeveMath.Separation(p, Vector3.right * .08f, p, p, out float u);
        Assert.That(u, Is.EqualTo(.25f));
        Assert.That(d.x, Is.EqualTo(.02f).Within(1e-6f));
        Vector3 centre = new Vector3(.07f, .01f, 0);
        d = M19SleeveMath.Separation(p, Vector3.right * .08f, centre, centre, out u);
        Assert.That(u, Is.EqualTo(.875f).Within(1e-5f));
        Assert.That(d.y, Is.EqualTo(-.01f).Within(1e-6f));
        Assert.That(M19SleeveMath.Separation(p, p, centre, centre, out _), Is.EqualTo(-centre));
    }

    [Test]
    public void RigidArmMeasurementIncludesTheWristEndOfTheCapsule()
    {
        Vector3 p = Vector3.up * .015f;
        var d = M19SleeveMath.Separation(Vector3.zero, Vector3.right * .18f, p, p, out float u, 0f);
        Assert.That(u, Is.Zero);
        Assert.That(d, Is.EqualTo(-p));
    }

    [Test]
    public void FiniteParallelEdgesUseEndpointsAndAllowReversingTheCollider()
    {
        Vector3 a = new Vector3(1.1f, .1f, 0);
        Vector3 b = new Vector3(1.2f, .1f, 0);
        var d = M19SleeveMath.Separation(Vector3.zero, Vector3.right, a, b, out float u);
        var reversed = M19SleeveMath.Separation(Vector3.zero, Vector3.right, b, a, out float v);
        Assert.That(u, Is.EqualTo(1));
        Assert.That(v, Is.EqualTo(1));
        Assert.That((d-reversed).magnitude, Is.LessThan(1e-6f));
        Assert.That(d.magnitude, Is.EqualTo(Mathf.Sqrt(.02f)).Within(1e-6f));
    }

    [Test]
    public void TurningAndTranslatingAllBonesPreservesSeparation()
    {
        Vector3 root = new Vector3(-.08f, .03f, -.11f);
        Vector3 rod = new Vector3(.13f, .11f, .12f);
        Vector3 a = Vector3.down * .12f, b = new Vector3(.04f, .15f, .02f);
        Quaternion q = Quaternion.Euler(17, 93, -11);
        Vector3 shift = new Vector3(-3, .8f, 2);
        var d = M19SleeveMath.Separation(root, rod, a, b, out float u);
        var moved = M19SleeveMath.Separation(shift + q*root, q*rod, shift + q*a, shift + q*b, out float v);
        Assert.That(u, Is.EqualTo(v).Within(1e-5f));
        Assert.That((q*d-moved).magnitude, Is.LessThan(1e-6f));
    }

    [Test]
    public void FittedClearanceRespectsTheInitialOverlapAndFabricWidthLimit()
    {
        Assert.That(M19SleeveMath.Clearance(.036f, .04f, 0), Is.Zero);
        Assert.That(M19SleeveMath.Clearance(.036f, .04f, .025f), Is.EqualTo(.0245f).Within(1e-6f));
        Assert.That(M19SleeveMath.Clearance(.036f, .052f, 1), Is.EqualTo(.048f).Within(1e-6f));
    }

    [Test]
    public void InwardVelocitySlidesWithoutReboundAndOutwardMotionIsFree()
    {
        Vector3 tangent = new Vector3(.1f, 0, -.2f);
        Vector3 outward = tangent + .4f * Vector3.up;
        Assert.That(M19SleeveMath.Slide(tangent - .4f * Vector3.up, Vector3.up), Is.EqualTo(tangent));
        Assert.That(M19SleeveMath.Slide(outward, Vector3.up), Is.EqualTo(outward));
    }

    [Test]
    public void BendLimitTravelsWithTheArmAndLeavesOrdinaryBendsAlone()
    {
        var limit = new M19SleeveMath.BendLimit(.08f);
        var parent = Quaternion.Euler(37, 94, -16);
        Vector3 last = parent * Vector3.right;
        Vector3 ordinary = parent * (Quaternion.Euler(0, 0, 10) * Vector3.right);
        Assert.That(limit.Project(last, ordinary, Vector3.zero), Is.EqualTo(ordinary));
        Vector3 large = parent * (Quaternion.Euler(0, 0, 55) * Vector3.right);
        var bounded = limit.Project(last, large, Vector3.zero);
        Assert.That(Vector3.Angle(last, bounded), Is.InRange(17f, 18f));
        Assert.That(bounded.magnitude, Is.EqualTo(1f).Within(1e-5f));
    }

    [Test]
    public void LargeSingleLinkReversalsReceiveAdditionalDamping()
    {
        var limit = new M19SleeveMath.BendLimit(.075f);
        Vector3 last = Vector3.right, turned = Quaternion.Euler(0, 0, -45) * last;
        Vector3 back = last - turned;
        Assert.That(M19SleeveMath.Reverses(back, -back), Is.True);
        Assert.That(M19SleeveMath.Reverses(back, back), Is.False);
        Assert.That(M19SleeveMath.Reverses(back, -.1f * back), Is.False);
        var damped = limit.Project(last, turned, back);
        Assert.That(Vector3.Angle(last, damped), Is.InRange(7f, 8f));
    }

    [Test]
    public void TipSweepIgnoresIdleNoiseAndInvalidStepsAndReleasesGradually()
    {
        Assert.That(M19SleeveMath.Motion(0, .004f, 2, .016f), Is.Zero);
        Assert.That(M19SleeveMath.Motion(0, 2, 2, .1f), Is.GreaterThan(.8f));
        Assert.That(M19SleeveMath.Motion(1, 2, 2, .25f), Is.Zero);
        Assert.That(M19SleeveMath.Motion(1, 2, 0, .016f), Is.Zero);
        float signal = 0;
        for (int i = 0; i < 10; i++) signal = M19SleeveMath.Motion(signal, 2, 2, .016f);
        Assert.That(signal, Is.InRange(.95f, 1f));
        Assert.That(M19SleeveMath.Motion(signal, 0, 2, .016f), Is.InRange(.8f, signal));
    }

    [Test]
    public void OnlyDecelerationAddsDampingAndTheEnvelopeIsTimeBased()
    {
        Vector3 v = Vector3.right;
        Assert.That(M19SleeveMath.Braking(v, v, .02f), Is.Zero);
        Assert.That(M19SleeveMath.Braking(v, Vector3.up, .02f), Is.Zero);
        Assert.That(M19SleeveMath.Braking(Vector3.zero, -v, .02f), Is.Zero);
        float one = 1 - M19SleeveMath.Braking(v, -.2f*v, .04f);
        float half = 1 - M19SleeveMath.Braking(v, -.1f*v, .02f);
        Assert.That(one, Is.InRange(.5f, .99f));
        Assert.That(one, Is.EqualTo(half*half).Within(1e-6f));
    }
}
#endif
