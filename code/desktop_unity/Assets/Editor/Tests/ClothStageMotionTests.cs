using FuXuanPet.Core.M3;
using NUnit.Framework;
using UnityEngine;

public class ClothStageMotionTests
{
    private readonly DesktopStageSpace _stage = new DesktopStageSpace(1000, 0f, 1f, 100, true);

    private ClothStageMotion Sample(float speed, int center = 500, bool peek = false)
        => new ClothStageMotion(_stage, center, peek, 20, Vector3.left * speed, .055f);

    [TestCase(.22f)]
    [TestCase(-.22f)]
    public void CruiseIsIndependentOfPixelRoundingAndDrawRate(float speed)
    {
        var sample = Sample(speed);
        for (int i = 0; i < 90; ++i)
        {
            float dt = i % 2 == 0 ? 1f / 120 : 1f / 40;
            var delta = new Vector2(Mathf.Sign(speed) * (i % 3) / 200f, .1f * dt);
            var measured = ClothStageMotion.Measure(delta, dt, sample);
            Assert.AreEqual(speed, measured.x, 1e-6f);
            Assert.AreEqual(.1f, measured.y, 1e-6f);
        }
    }

    [Test]
    public void WalkWeightTracksActualBrakingInsteadOfStopCommand()
    {
        Assert.True(Sample(.12f).Walking);
        Assert.False(Sample(.02f).Walking);
        Assert.AreEqual(.02f, Sample(.02f).SpeedX);
        Assert.False(Sample(0).Walking);
    }

    [Test]
    public void BoundaryRejectsOnlyOutwardSpeedAndRespectsPeek()
    {
        int edge = _stage.InsideGoal(StageSide.Right, 20);
        Assert.AreEqual(0f, Sample(.22f, edge).SpeedX);
        Assert.False(Sample(-.22f, 20).Walking);
        Assert.AreEqual(-.22f, Sample(-.22f, edge).SpeedX);
        Assert.AreEqual(.22f, Sample(.22f, edge, true).SpeedX);
        Assert.AreEqual(0f, Sample(-.22f, -100, true).SpeedX);
        Assert.AreEqual(.22f, Sample(.22f, -100).SpeedX);
    }

    [Test]
    public void RelocationInvalidatesSampleAndUnownedMotionRetainsOriginalLimits()
    {
        Assert.False(Sample(.22f).Matches(490));
        Assert.True(Sample(.22f).Matches(500));
        Assert.AreEqual(Vector2.left, ClothStageMotion.Measure(Vector2.left * .02f, .02f, null));
        Assert.AreEqual(4f, ClothStageMotion.Measure(Vector2.up, .01f, null).magnitude);
        Assert.AreEqual(Vector2.zero, ClothStageMotion.Measure(Vector2.up, 0f, Sample(.22f)));
    }
}
