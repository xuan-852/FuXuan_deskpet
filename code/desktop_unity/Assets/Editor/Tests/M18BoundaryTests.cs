using System.IO;
using FuXuanPet.Core.M4;
using NUnit.Framework;

public sealed class M18BoundaryTests
{
    [Test]
    public void TestInputNeverAcceptsActionLabelsOrFutureRows()
    {
        Assert.Throws<InvalidDataException>(() =>
            new M18Observations(new StringReader("sample,flow,x,y,action")));
        using var tape = new M18Observations(new StringReader(
            M18Observations.Header + "\n0,0,.25,.1,1\n2,0,.5,.5,1"));
        Assert.AreEqual(.5f, tape.Read().Cue);
        Assert.AreEqual(.1f, tape.Y);
        Assert.Throws<InvalidDataException>(() => tape.Read());
    }

    [TestCase("0,2,.5,.5,1")]
    [TestCase("0,0,NaN,.5,1")]
    [TestCase("0,0,.5,-.1,1")]
    [TestCase("0,0,.5,.5,1.1")]
    [TestCase("0,0,.5,.5,.9,walk")]
    public void LabInputsAreBounded(string row)
    {
        using var tape = new M18Observations(new StringReader(M18Observations.Header + "\n" + row));
        Assert.Throws<InvalidDataException>(() => tape.Read());
    }

    [Test]
    public void BusyAndEndEraseTheTargetAndNeverReturnTheLastValue()
    {
        using var tape = new M18Observations(new StringReader(
            M18Observations.Header + "\n0,0,.7,.8,1\n1,1,.7,.8,1"));
        Assert.AreEqual(1, tape.Read().Strength);
        Assert.AreEqual(0, tape.Read().Strength);
        Assert.AreEqual(.5f, tape.Y);
        Assert.IsFalse(tape.Ended);
        Assert.IsTrue(tape.Read().Flow);
        Assert.IsTrue(tape.Ended);
        Assert.AreEqual(0, tape.Read().Strength);
    }

    [Test]
    public void NewInputRevokesAnApproachBeforeItsNormalStoppingPoint()
    {
        var drive = new M14Initiative(73);
        var cue = new M14Sense(false, .2f, .8f);
        drive.SetContext(15f, default, .25f);
        drive.Tick(cue, .15f, 0, true, true, true);
        Assert.IsFalse(drive.Approach(.2f, .15f));
        Assert.IsTrue(drive.Approach(.35f, .15f));
        Assert.AreEqual(-90, drive.Facing);
        Assert.IsTrue(drive.Approaching);
        drive.Tick(cue, .10f, .15f, false, false, true, lostTarget: false);
        Assert.IsTrue(drive.Walking);
        drive.Tick(default, .05f, .15f, false, false, true, lostTarget: true);
        Assert.AreEqual("stop", drive.Command);
        Assert.IsFalse(drive.Walking);
        Assert.IsFalse(drive.Approaching);
    }

    [Test]
    public void UnknownLocationsAndUnmeasuredSignalsCannotFormGoal()
    {
        var p = new M18Plan { Focus = M18Focus.Cue, Side = 0, Reach = .5f };
        Assert.Throws<InvalidDataException>(() => new M18Goal(p));
        p.Side = 1;
        p.Spread = float.NaN;
        Assert.Throws<InvalidDataException>(() => new M18Goal(p));
        p.Reach = 0;
        Assert.IsFalse(default(M18Goal).Differs(new M18Goal(p)));
    }

    [Test]
    public void ExplicitlyRetiredSensorCannotResumeAtTheNextReadOrMonitorTransition()
    {
        var sensor = new M15DesktopSense();
        sensor.TestSample(0, 1, 6, 8);
        sensor.TestSample(.25, 2, 7, 7);
        int count = sensor.Samples;
        sensor.Dispose();
        Assert.IsTrue(sensor.Read().Flow);
        Assert.Zero(sensor.TestAway(.5, 3).Strength);
        Assert.Zero(sensor.TestSample(.75, 4, 8, 6).Strength);
        Assert.AreEqual(count, sensor.Samples);
        Assert.AreEqual(.5f, sensor.CueY);
        Assert.IsTrue(sensor.IsSuppressed);
        Assert.IsFalse(sensor.IsAway);
        Assert.DoesNotThrow(sensor.Dispose);
    }

    [Test]
    public void LosingPrivacyConsentClearsBothAxes()
    {
        using var sensor = new M15DesktopSense();
        sensor.TestSample(0, 1, 6, 8);
        sensor.TestSample(.25, 2, 7, 7);
        Assert.IsFalse(sensor.IsSuppressed);
        Assert.AreEqual(.2f, sensor.CueY, .001f);
        Assert.AreEqual(0, sensor.TestSample(.5, 3, 8, 6, true).Strength);
        Assert.IsTrue(sensor.IsSuppressed);
        Assert.AreEqual(.5f, sensor.CueY);
        Assert.AreEqual(0, sensor.TestAway(.75, 4).Strength);
        Assert.IsTrue(sensor.IsAway);
        Assert.IsFalse(sensor.IsSuppressed);
        Assert.AreEqual(.5f, sensor.CueY);
    }
}
