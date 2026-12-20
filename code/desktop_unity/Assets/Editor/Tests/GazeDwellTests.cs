using FuXuanPet.Core.M2;
using NUnit.Framework;
using UnityEngine;

public sealed class GazeDwellTests
{
    private GazeDwell dwell;
    private void Sample(double time, bool head = true, bool follows = true)
    {
        dwell.Commit(time, Vector2.right, Vector2.right * 11, head ? Vector2.right * 12 : Vector2.zero, follows);
    }

    [SetUp] public void Reset() => dwell = default;

    [Test]
    public void RequestsAndRepeatedFrameAreNotProgress()
    {
        Assert.IsFalse(dwell.TryConsume(0));
        Sample(0); Sample(0); Sample(.11);
        Assert.IsFalse(dwell.TryConsume(.11));
    }

    [Test]
    public void OnlyOneReceiptUntilRetarget()
    {
        Sample(0); Sample(.06); Sample(.11);
        Assert.IsTrue(dwell.TryConsume(.14));
        Sample(.2); Sample(.26); Sample(.31);
        Assert.IsFalse(dwell.TryConsume(.31));
        dwell = default;
        Sample(.37);
        Assert.IsFalse(dwell.TryConsume(.37));
    }

    [Test]
    public void LosingDirectionOrAuthorityInvalidatesTheStreak()
    {
        Sample(0); Sample(.06);
        dwell.Commit(.08, Vector2.right, Vector2.left * 11, Vector2.right * 12, true);
        Sample(.11); Sample(.17);
        Assert.IsFalse(dwell.TryConsume(.18));
        dwell = default;
        Sample(.22);
        Assert.IsFalse(dwell.TryConsume(.22));
    }

    [Test]
    public void AnEyeOnlyGlanceDoesNotRequireHeadMotion()
    {
        Sample(0, false); Sample(.06, false); Sample(.11, false);
        Assert.IsFalse(dwell.TryConsume(.12));
        Sample(.2, false, false); Sample(.26, false, false); Sample(.31, false, false);
        Assert.IsTrue(dwell.TryConsume(.32));
    }

    [Test]
    public void NoCreditAcrossStallsOrFromStaleFrames()
    {
        Sample(0); Sample(.06); Sample(.3);
        Assert.IsFalse(dwell.TryConsume(.31));
        Sample(.36); Sample(.41);
        Assert.IsFalse(dwell.TryConsume(.6));
    }
}
