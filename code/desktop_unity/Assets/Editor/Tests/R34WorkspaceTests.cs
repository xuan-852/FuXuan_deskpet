using FuXuanPet.Core.M4;
using NUnit.Framework;
using ExitState = FuXuanPet.Core.M4.R32Workspace.ExitState;
using Layout = FuXuanPet.Core.M4.R32Workspace.Layout;
using Sample = FuXuanPet.Core.M4.R32Workspace.Sample;

[TestFixture]
public sealed class R34WorkspaceTests
{
    static Layout At(int center) => new Layout {
        Width=1600, Height=900, Center=center, MinCenter=172, MaxCenter=1428,
        Top=560, Bottom=860, HalfWidth=75, PixelsPerMetre=200
    };

    static Sample Typing(bool caret) => caret
        ? new Sample(.1f,.1f,1300,4,0,true,.5f,.8f)
        : new Sample(.5f,.8f,1300,4,0,true);

    static int Start(IWorkspacePolicy policy, bool caret)
    {
        var input=Typing(caret);
        Assert.Zero(policy.Evaluate(0,1,input,At(800),true,true,0,0).RequestPixels);
        var request=policy.Evaluate(.25,1,input,At(800),true,true,0,0);
        Assert.Greater(request.RequestPixels,0);
        policy.Accepted(caret);
        Assert.AreEqual(ExitState.Moving,policy.State);
        Assert.AreEqual(1,policy.Attempts);
        return request.RequestPixels;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SameObstructionOnlyVerifiedRechecksAfterStoppingShort(bool caret)
    {
        var original=WorkspaceProviders.Original();
        var verified=WorkspaceProviders.Verified();
        Assert.AreEqual(Start(original,caret),Start(verified,caret));
        var input=Typing(caret);
        foreach (var w in new[]{original,verified})
        {
            Assert.IsTrue(w.Evaluate(.5,1,input,At(810),true,false,1,0).Clearing);
            Assert.Zero(w.Evaluate(.75,1,input,At(825),true,true,0,0,settled:true).RequestPixels);
            Assert.Zero(w.Evaluate(1,1,input,At(825),true,true,0,0).RequestPixels);
        }
        Assert.AreEqual(ExitState.Idle,original.State);
        Assert.AreEqual(ExitState.Recheck,verified.State);
        Assert.Zero(original.Evaluate(1.25,1,input,At(825),true,true,0,0).RequestPixels);
        Assert.Greater(verified.Evaluate(1.25,1,input,At(825),true,true,0,0).RequestPixels,0);
    }

    [Test]
    public void OnlyVerifiedCanReportClearance()
    {
        var original=WorkspaceProviders.Original();
        var verified=WorkspaceProviders.Verified();
        foreach (var w in new[]{original,verified})
        {
            Start(w,true);
            Assert.IsTrue(w.Evaluate(.5,1,Typing(true),At(920),true,false,1,0).Brake);
            Assert.AreNotEqual(ExitState.Cleared,w.State);
            w.Evaluate(.75,1,Typing(true),At(920),true,true,0,0,settled:true);
        }
        Assert.AreEqual(ExitState.Idle,original.State);
        Assert.AreEqual(ExitState.Cleared,verified.State);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void InstancesAndControlLeasesDoNotShareInput(bool verified)
    {
        IWorkspacePolicy Create() => verified ? WorkspaceProviders.Verified() : WorkspaceProviders.Original();
        var a=Create();
        var b=Create();
        Start(a,true);
        Assert.Zero(b.Attempts);
        Assert.Zero(b.Evaluate(.5,1,Typing(true),At(800),true,true,0,0).RequestPixels);
        a.Interrupt(null,true);
        Assert.Zero(a.Attempts);
        Assert.Zero(a.Evaluate(.5,2,Typing(true),At(800),true,true,0,0).RequestPixels);
        Assert.Greater(b.Evaluate(.75,1,Typing(true),At(800),true,true,0,0).RequestPixels,0);
    }
}
