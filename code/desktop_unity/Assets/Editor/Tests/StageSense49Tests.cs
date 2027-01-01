using FuXuanPet.Core.M4;
using NUnit.Framework;

public class StageSense49Tests
{
    [Test]
    public void AClockAloneOrAParkedCaretCannotClaimTheStage()
    {
        var meter=new StageSense49();
        Assert.IsFalse(meter.Measure(0,100,.7f,.8f).Valid);
        Assert.IsFalse(meter.Measure(.25,101,.7f,.8f).Valid);
        Assert.IsFalse(meter.Measure(.5,101,.8f,.8f).Valid);
        Assert.IsFalse(meter.Measure(.75,102,-1,-1).Valid);
        Assert.IsFalse(meter.Measure(1,103,.6f,.8f).Valid);
    }

    [Test]
    public void LocalEditsProtectTheCaretWhileThePointerIsElsewhere()
    {
        var meter=new StageSense49();
        meter.Measure(0,1,.4f,.9f);
        var start=meter.Measure(.25,2,.42f,.9f);
        Assert.IsTrue(start.Busy && start.HasCaret && start.MutePointer);
        Assert.IsFalse(start.Typing);
        var edit=meter.Measure(.5,3,.44f,.9f);
        Assert.IsTrue(edit.Typing && edit.FreshInput && edit.MutePointer);
        Assert.IsFalse(meter.Measure(.75,3,.44f,.9f).FreshInput);
        meter.Measure(1.5,4,.44f,.9f);
        Assert.IsFalse(meter.Measure(2.25,5,.44f,.9f).Valid);
    }

    [Test]
    public void ResumeAndLostFocusDiscardTheLocalTrack()
    {
        var meter=new StageSense49();
        meter.Measure(0,1,.4f,.9f);
        Assert.IsTrue(meter.Measure(.25,2,.42f,.9f).Valid);
        meter.Clear();
        Assert.IsFalse(meter.Measure(.5,3,.43f,.9f).Valid);
        Assert.IsFalse(meter.Measure(4,4,.6f,.9f).Valid);
        Assert.IsFalse(meter.Measure(4.25,5,float.NaN,.9f).Valid);
        Assert.IsFalse(meter.Measure(4.50,6,.7f,.9f).Valid);
    }
}
