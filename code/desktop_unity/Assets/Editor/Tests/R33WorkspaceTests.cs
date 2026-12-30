using FuXuanPet.Core.M4;
using NUnit.Framework;
using Sample = FuXuanPet.Core.M4.R32Workspace.Sample;
using Layout = FuXuanPet.Core.M4.R32Workspace.Layout;
using ExitState = FuXuanPet.Core.M4.R32Workspace.ExitState;

[TestFixture]
public sealed class R33WorkspaceTests
{
    static Layout At(int center) => new Layout {
        Width=1600, Height=900, Center=center, MinCenter=172, MaxCenter=1428,
        Top=560, Bottom=860, HalfWidth=75, PixelsPerMetre=200
    };

    static Sample Typing(bool caret, bool fresh=true) => caret
        ? new Sample(.1f,.1f,1300,4,0,true,.5f,.8f,fresh)
        : new Sample(.5f,.8f,1300,4,0,true,freshInput:fresh);

    static R32Workspace Start(bool caret)
    {
        var workspace=new R32Workspace();
        Assert.Zero(workspace.Evaluate(0,1,Typing(caret),At(800),true,true,0,0).RequestPixels);
        Assert.Greater(workspace.Evaluate(.25,1,Typing(caret),At(800),true,true,0,0).RequestPixels,0);
        Assert.AreEqual(ExitState.Idle,workspace.State);
        workspace.Accepted(caret);
        Assert.AreEqual(ExitState.Moving,workspace.State);
        return workspace;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ClearanceIsObservedOnlyAfterTheBodySettles(bool caret)
    {
        var w=Start(caret);
        Assert.IsTrue(w.Evaluate(.5,1,Typing(caret),At(920),true,false,1,0).Brake);
        Assert.AreEqual(ExitState.Settling,w.State);
        Assert.IsTrue(w.Evaluate(.75,1,Typing(caret),At(920),true,false,0,0,settled:false).Brake);
        Assert.AreEqual(ExitState.Settling,w.State);
        // A newly occupied hand need not prevent the physical result being recorded.
        Assert.Zero(w.Evaluate(1,1,Typing(caret),At(920),true,false,0,0,settled:true).RequestPixels);
        Assert.AreEqual(ExitState.Cleared,w.State);
        Assert.AreEqual(1,w.Attempts);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EarlyStopRequiresTwoNewInputTicksAndAllowsOnlyOneRetry(bool caret)
    {
        var w=Start(caret);
        Assert.IsTrue(w.Evaluate(.5,1,Typing(caret),At(820),true,false,1,0).Clearing);
        Assert.Zero(w.Evaluate(.75,1,Typing(caret),At(825),true,false,0,0).RequestPixels);
        Assert.Zero(w.Evaluate(1,1,Typing(caret),At(825),true,true,0,0).RequestPixels);
        Assert.AreEqual(ExitState.Recheck,w.State);
        Assert.Zero(w.Evaluate(1.25,1,Typing(caret,false),At(825),true,true,0,0).RequestPixels);
        Assert.Zero(w.Evaluate(1.5,1,Typing(caret),At(825),true,true,0,0).RequestPixels);
        var next=w.Evaluate(1.75,1,Typing(caret),At(825),true,true,0,0);
        Assert.Greater(next.RequestPixels,0);
        Assert.Greater(825+next.RequestPixels,900);
        w.Accepted(caret);
        Assert.AreEqual(2,w.Attempts);
        for (int tick=8;tick<=40;tick++)
            Assert.Zero(w.Evaluate(tick*.25,1,Typing(caret),At(840),true,true,0,0).RequestPixels);
        Assert.AreEqual(ExitState.Blocked,w.State);
    }

    [Test]
    public void ANewSourceInterruptedControlOrLostObservationCannotClaimSuccess()
    {
        var w=Start(true);
        Assert.IsTrue(w.Evaluate(.5,1,Typing(false),At(920),true,true,0,0).Brake);
        Assert.AreEqual(ExitState.Lost,w.State);
        Assert.Zero(w.Evaluate(.75,1,Typing(false),At(800),true,true,0,0).RequestPixels);
        w=Start(false);
        Assert.IsTrue(w.Evaluate(.5,2,Typing(false),At(920),true,true,0,0).Brake);
        Assert.AreEqual(ExitState.Idle,w.State);
        Assert.Zero(w.Attempts);
        w=Start(true);
        Assert.IsTrue(w.Evaluate(.5,1,default,At(920),true,true,0,0).Brake);
        Assert.AreEqual(ExitState.Idle,w.State);
        Assert.Zero(w.Attempts);
    }

    [Test]
    public void StaleRollingRateCannotReviveAnExpiredRetry()
    {
        var w=Start(false);
        for (int tick=2;tick<=10;tick++)
            Assert.Zero(w.Evaluate(tick*.25,1,Typing(false,false),At(815),true,true,0,0).RequestPixels);
        Assert.AreEqual(ExitState.Blocked,w.State);
        Assert.Zero(w.Evaluate(2.75,1,Typing(false),At(815),true,true,0,0).RequestPixels);
        Assert.Zero(w.Evaluate(3,1,Typing(false),At(815),true,true,0,0).RequestPixels);
    }

    [Test]
    public void RevokingAndGrantingClearsHistoryWithoutResurrectingDisposedSensors()
    {
        using var sensor=new M15DesktopSense { ObserveWindows=true };
        sensor.TestSample(0,1,10,10,workspaceEnabled:true);
        sensor.TestSample(.25,2,18,10,workspaceEnabled:true);
        int before=sensor.Samples;
        sensor.RevokeObservation();
        Assert.IsFalse(sensor.TestTakeWorkspace().Valid);
        Assert.IsFalse(sensor.ObserveWindows);
        sensor.ObserveWindows=true;
        Assert.IsFalse(sensor.ObserveWindows);
        Assert.IsTrue(sensor.TestSample(.5,3,20,10,workspaceEnabled:true).Flow);
        Assert.IsTrue(sensor.IsSuppressed);
        Assert.IsFalse(sensor.TestTakeWorkspace().Valid);
        Assert.AreEqual(before,sensor.Samples);

        sensor.ResumeAfterAuthorization();
        var resumed=sensor.TestSample(.75,4,30,10,workspaceEnabled:true);
        Assert.Zero(resumed.Strength);
        var sample=sensor.TestTakeWorkspace();
        Assert.IsTrue(sample.Valid);
        Assert.IsFalse(sample.FreshInput);
        Assert.IsFalse(sensor.IsSuppressed);
        Assert.Greater(sensor.TestSample(1,5,40,10).Strength,0);
        sensor.Dispose();
        sensor.ResumeAfterAuthorization();
        Assert.IsTrue(sensor.TestSample(1.25,6,42,12).Flow);
        Assert.AreEqual("disposed",sensor.Status);
    }
}
