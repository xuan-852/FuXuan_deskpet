using FuXuanPet.Core.Continuum;
using NUnit.Framework;

public class R32DailyTests
{
    [Test]
    public void RequiresDailyAndResidentAndAllowsExplicitRollback()
    {
        var daily = new[] { "--ollama", "-h42resident", "-r32daily" };
        Assert.IsTrue(R32Daily.Requested(true, daily));
        Assert.IsFalse(R32Daily.Requested(false, daily));
        Assert.IsFalse(R32Daily.Requested(true, null));
        Assert.IsFalse(R32Daily.Requested(true, new[] { "-h42resident" }));
        Assert.IsFalse(R32Daily.Requested(true, new[] { "-r32daily" }));
        foreach (var legacy in new[] { "-r32legacy", "-h42legacy" })
            Assert.IsFalse(R32Daily.Requested(true, new[] { legacy, "-r32daily", "-h42resident" }));
    }

    static FocalContinuum Daily() => new FocalContinuum(75f) { FollowOsIdle = false };

    [Test]
    public void DesktopDoesNotShrinkThroughAnIdleCycle()
    {
        var d = Daily();
        for (int i = 0; i < 2400; i++)
        {
            d.Step(.25f, (i % 1200) * .25f, false);
            Assert.AreEqual(FocalContinuumState.Companion, d.State);
            Assert.AreEqual(0f, d.RetreatAmount);
            Assert.AreEqual(0f, d.MoonAmount);
        }
        Assert.AreEqual(0, d.CompletedReturnCount);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void KeysAloneCannotCancelAnExplicitStay(bool direct)
    {
        var d = Daily();
        d.TriggerAloneNow(0f);
        for (int i = 0; i < 300; i++) d.Step(.25f, 0f, false);
        Assert.AreEqual(FocalContinuumState.InnerWorld, d.State);
        if (direct) Assert.IsTrue(d.ForceReturn());
        else d.Step(.25f, 99f, true);
        for (int i = 0; i < 20; i++) d.Step(.25f, 99f, true);
        Assert.AreEqual(1, d.CompletedReturnCount);
        Assert.AreEqual(FocalContinuumState.Companion, d.State);
    }

    [Test]
    public void TimedStayAndPriorProductStillWork()
    {
        var d = Daily();
        d.TriggerAloneNow(3);
        for (int i = 0; i < 80; i++) d.Step(.25f, 0f, false);
        Assert.AreEqual(1, d.CompletedReturnCount);
        var legacy = new FocalContinuum(75f);
        legacy.Step(.1f, 76f, false);
        Assert.AreEqual(FocalContinuumState.Retreating, legacy.State);
        legacy.Step(.1f, 0f, false);
        Assert.AreEqual(FocalContinuumState.Returning, legacy.State);
    }
}
