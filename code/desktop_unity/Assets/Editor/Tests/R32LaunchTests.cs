#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;

public sealed class R32LaunchTests
{
    [Test]
    public void OnlyTurnFromRestReducesTheFirstTravelRequest()
    {
        Assert.AreEqual(.26f, R32Launch.Speed(.36f, .035f, -2, 90), 1e-5f);
        Assert.AreEqual(.26f, R32Launch.Speed(.36f, 0, 2, -90), 1e-5f);
        Assert.AreEqual(.36f, R32Launch.Speed(.36f, .20f, 0, -90));
        Assert.AreEqual(.36f, R32Launch.Speed(.36f, 0, -178, 176));
        Assert.AreEqual(.36f, R32Launch.Speed(.36f, 0, 70, 90));
    }

    [Test]
    public void NoDirectionBiasOrArtificialMotionFromSlowInputs()
    {
        float previous = .36f;
        for (int turn = 0; turn <= 180; ++turn)
        {
            float speed = R32Launch.Speed(.36f, .1f, 0, turn);
            Assert.That(speed, Is.InRange(.26f, previous + .00001f));
            Assert.AreEqual(speed, R32Launch.Speed(.36f, .1f, 0, -turn), 1e-5f);
            Assert.AreEqual(.18f, R32Launch.Speed(.18f, 0, 0, turn));
            Assert.AreEqual(0, R32Launch.Speed(0, 0, 0, turn));
            previous = speed;
        }
        Assert.That(previous, Is.InRange(.261f, .359f));
    }

    [Test]
    public void NoAssumedRestWithInvalidObservations()
    {
        Assert.AreEqual(.36f, R32Launch.Speed(.36f, float.NaN, 0, 90));
        Assert.AreEqual(.36f, R32Launch.Speed(.36f, -1, 0, 90));
        Assert.AreEqual(.36f, R32Launch.Speed(.36f, 0, float.PositiveInfinity, 90));
        Assert.AreEqual(.36f, R32Launch.Speed(.36f, 0, 0, float.NaN));
    }
}
#endif
