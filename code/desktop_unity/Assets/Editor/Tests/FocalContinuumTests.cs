#if UNITY_EDITOR
using FuXuanPet.Core.Continuum;
using NUnit.Framework;

public class FocalContinuumTests
{
    [Test]
    public void ReturnDurationIsClampedToHardWindow()
    {
        Assert.AreEqual(1.2f, new FocalContinuum(returnDurationSeconds: 5f).ReturnDurationSeconds, 1e-4f);
        Assert.AreEqual(0.2f, new FocalContinuum(returnDurationSeconds: 0.01f).ReturnDurationSeconds, 1e-4f);
        var nanSafe = new FocalContinuum(returnDurationSeconds: float.NaN);
        Assert.GreaterOrEqual(nanSafe.ReturnDurationSeconds, FocalContinuum.MinReturnSeconds);
        Assert.LessOrEqual(nanSafe.ReturnDurationSeconds, FocalContinuum.MaxReturnSeconds);
    }

    [Test]
    public void IdleThresholdRetreatsSuppressesProactiveAndPresenceCatchesWithinBound()
    {
        var c = new FocalContinuum(retreatAfterIdleSeconds: 10f, returnDurationSeconds: 0.95f);
        c.Step(0.5f, 5f, false);
        Assert.AreEqual(FocalContinuumState.Companion, c.State);
        Assert.IsFalse(c.SuppressProactive);

        c.Step(0.5f, 10.5f, false);
        Assert.AreEqual(FocalContinuumState.Retreating, c.State);
        Assert.IsTrue(c.SuppressProactive);

        for (int i = 0; i < 12; i++) c.Step(0.5f, 20f, false);
        Assert.AreEqual(FocalContinuumState.InnerWorld, c.State);
        Assert.Greater(c.MoonAmount, 0.99f);

        c.Step(0.05f, 0.1f, false); // user moves mouse -> catch begins immediately
        Assert.AreEqual(FocalContinuumState.Returning, c.State);
        float elapsed = 0.05f;
        for (int i = 0; i < 60 && c.State != FocalContinuumState.Companion; i++)
        {
            c.Step(0.05f, 0.1f, false);
            elapsed += 0.05f;
        }
        Assert.AreEqual(FocalContinuumState.Companion, c.State);
        Assert.LessOrEqual(elapsed, 1.2f + 1e-4f);
        Assert.Greater(c.LastReturnDurationSeconds, 0f);
        Assert.LessOrEqual(c.LastReturnDurationSeconds, 1.2f + 1e-4f);
        Assert.AreEqual(0f, c.MoonAmount, 1e-4f);
        Assert.IsFalse(c.SuppressProactive);
    }

    [Test]
    public void ExplicitAloneHoldIgnoresLowOsIdleButRespectsForceReturn()
    {
        var c = new FocalContinuum(returnDurationSeconds: 0.95f);
        c.TriggerAloneNow(18f);
        for (int i = 0; i < 12; i++) c.Step(0.2f, 0f, false); // even while user is active (idle=0)
        Assert.AreEqual(FocalContinuumState.InnerWorld, c.State, "explicit alone hold must not bounce on low OS idle");
        c.Step(0.5f, 0f, false);
        Assert.AreEqual(FocalContinuumState.InnerWorld, c.State);
        Assert.IsTrue(c.ForceReturn());
        for (int i = 0; i < 30 && c.State == FocalContinuumState.Returning; i++) c.Step(0.05f, 0f, false);
        Assert.AreEqual(FocalContinuumState.Companion, c.State);
        Assert.LessOrEqual(c.LastReturnDurationSeconds, 1.2f + 1e-4f);
    }

    [Test]
    public void ContinuousHardInterruptDuringReturningNeverResetsTimer()
    {
        var c = new FocalContinuum(returnDurationSeconds: 0.95f);
        c.TriggerAloneNow(0f);
        for (int i = 0; i < 20; i++) c.Step(0.2f, 30f, false);
        Assert.AreEqual(FocalContinuumState.InnerWorld, c.State);

        c.ForceReturn();
        Assert.AreEqual(FocalContinuumState.Returning, c.State);
        int frames = 0;
        while (c.State == FocalContinuumState.Returning && frames < 100)
        {
            c.Step(0.05f, 0f, true); // user keeps dragging/moving every single frame
            frames++;
        }
        Assert.AreEqual(FocalContinuumState.Companion, c.State, "return must finish despite continuous hardInterrupt");
        Assert.LessOrEqual(frames * 0.05f, 1.25f);
        Assert.LessOrEqual(c.LastReturnDurationSeconds, 1.2f + 1e-4f);
        Assert.AreEqual(1, c.CompletedReturnCount);
    }
}
#endif
