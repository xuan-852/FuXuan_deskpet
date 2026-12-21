using FuXuanPet.Core.M4;
using NUnit.Framework;

public sealed class M15DesktopSenseTests
{
    [Test]
    public void SmallPersistentBiasDoesNotTriggerAFullSideChange()
    {
        var balance = new M15Balance();
        float low=0, high=0;
        for (int i=0;i<320;i++)
        {
            balance.Observe(UnityEngine.Vector3.right*.008f, UnityEngine.Vector3.right*.1f,
                UnityEngine.Vector3.left*.1f, .25f);
            balance.Update(true,true,.5f,.3f,false,0);
            low=System.Math.Min(low,balance.GoalMetres);
            high=System.Math.Max(high,balance.GoalMetres);
        }
        Assert.Greater(high,0);
        Assert.Less(low,0);
        Assert.Less(high-low,.008f);
        for (int i=0;i<12;i++) balance.Update(true,true,.5f,.3f,false,1);
        Assert.Greater(balance.GoalMetres,.009f,"An actual gaze cue must still shift support");
    }

    [Test]
    public void GravityBiasNeedsMeasuredAsymmetryAndMustYieldToControl()
    {
        var balance = new M15Balance();
        void Observe(float x, bool available = true, bool stable = true)
        {
            balance.Observe(UnityEngine.Vector3.right*x,UnityEngine.Vector3.right*.1f,
                UnityEngine.Vector3.left*.1f,.25f);
            balance.Update(available,stable,.5f,.3f,false,0);
        }
        for(int i=0;i<600;i++) Observe(0);
        Assert.AreEqual(0,balance.Lean);
        for(int i=0;i<20;i++) Observe(.03f);
        Assert.Greater(balance.Lean,0);
        for(int i=0;i<44;i++) Observe(.03f);
        Assert.Less(balance.Lean,0);
        for(int i=0;i<10;i++) Observe(.03f,true,false);
        Assert.IsFalse(balance.Eligible);
        Assert.AreEqual(0,balance.Lean);
        for(int i=0;i<10;i++) Observe(.03f);
        Assert.Less(balance.Lean,0);
        Observe(.03f,false);
        Assert.AreEqual(0,balance.Lean);
    }

    [Test]
    public void AShortInputGapCannotLaunchAWalk()
    {
        var balance = new M15Balance();
        var quiet = new M14Sense(false,0,0);
        for (int repeat=0;repeat<3;repeat++)
        {
            Assert.IsFalse(balance.RoomToMove(new M14Sense(true,0,0)));
            for (int i=0;i<19;i++) Assert.IsFalse(balance.RoomToMove(quiet));
        }
        Assert.IsTrue(balance.RoomToMove(quiet));
        Assert.IsFalse(balance.RoomToMove(new M14Sense(false,.8f,.5f)));
    }

    [Test]
    public void ParkedCursorIsNotAnInteraction()
    {
        using var sensor = new M15DesktopSense();
        for (int i = 0; i < 40; i++)
        {
            var sample = sensor.TestSample(.25 * i, 100, 60, 20);
            Assert.IsFalse(sample.Call || sample.Flow);
            Assert.AreEqual(0, sample.Strength);
            Assert.AreEqual(0, sample.Cue);
        }
        Assert.AreEqual("quiet", sensor.Status);
        Assert.AreEqual(40, sensor.ValidSamples);
        Assert.AreEqual(0, sensor.Changes);
    }

    [Test]
    public void InputMotionHasDirectionAndExpiresWithoutRetriggering()
    {
        using var sensor = new M15DesktopSense();
        sensor.TestSample(0, uint.MaxValue, 40, 20);
        var left = sensor.TestSample(.25, 0, 0, 20);
        Assert.Greater(left.Cue, 0);
        Assert.Greater(left.Strength, 0);
        Assert.IsFalse(left.Call);
        var right = sensor.TestSample(.5, 1, 63, 20);
        Assert.Less(right.Cue, 0);
        Assert.Less(sensor.TestSample(.75, 1, 63, 20).Strength, right.Strength);
        Assert.AreEqual(0, sensor.TestSample(1.75, 1, 63, 20).Strength);
        Assert.AreEqual(2, sensor.Changes);
    }

    [Test]
    public void SustainedActivityYieldsWithoutCallingOrWatching()
    {
        using var sensor = new M15DesktopSense();
        for (uint i = 0; i < 3; i++)
            Assert.AreEqual(0, sensor.TestSample(.25 * i, i, 15, 5).Strength);
        var busy = sensor.TestSample(.75, 3, 15, 5);
        Assert.IsTrue(busy.Flow);
        Assert.IsFalse(busy.Call);
        Assert.AreEqual(0, sensor.TestSample(1, 4, 40, 20).Strength);
        Assert.AreEqual("flow", sensor.Status);
        for (int i = 5; i <= 16; i++) sensor.TestSample(.25 * i, 4, 40, 20);
        Assert.AreEqual("quiet", sensor.Status);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SuppressionDropsHistoryAndResumeCannotInventMovement(bool privacy)
    {
        using var sensor = new M15DesktopSense();
        sensor.TestSample(0, 1, 0, 0);
        sensor.TestSample(.25, 2, 48, 0);
        var hidden = sensor.TestSample(.5, 3, -1, 0, privacy);
        Assert.IsTrue(hidden.Flow);
        Assert.AreEqual(0, hidden.Strength);
        Assert.AreEqual(privacy ? "private" : "unavailable", sensor.Status);
        Assert.AreEqual(0, sensor.TestSample(.75, 4, 1, 2).Strength);
        Assert.AreEqual(0, sensor.TestSample(8, 5, 63, 27).Strength);
        Assert.AreEqual(1, sensor.Changes);
        Assert.AreEqual(5, sensor.Samples);
        Assert.AreEqual(4, sensor.ValidSamples);
        sensor.Dispose();
        Assert.IsTrue(sensor.Read().Flow);
        Assert.AreEqual("disposed", sensor.Status);
        Assert.AreEqual(5, sensor.Samples);
    }
}
