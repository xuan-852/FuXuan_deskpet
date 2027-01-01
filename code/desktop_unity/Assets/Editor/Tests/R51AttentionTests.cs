#if UNITY_EDITOR
using System.IO;
using System.Linq;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using Source = FuXuanPet.Core.M4.FocusSource51;

public sealed class R51AttentionTests
{
    const long Caret = (1L << 32) + 1;

    static ContextObservation Frame(double now, bool ready = true, bool typing = true,
        bool authorized = true, bool window = true, bool pixel = false, float x = .68f)
        => new ContextObservation(now, 1, authorized, ready, true, .5f, 0, 1f/63,
            typing, typing, x, .37f, typing, window ? ContextEventKind.WindowMove : ContextEventKind.None,
            .3f, .4f, .25f, .3f, window ? .92f : 0,
            visualFresh:pixel, visualX:.3f, visualY:.4f, visualStrength:.94f, visualAuthorized:pixel);

    static ResidentView Track(DesktopAttention tracker, double now, bool pixel = false, bool fresh = true)
    {
        var sample = new DesktopAttention.Sample {
            Visible=true, Visual=pixel, Fresh=fresh, Continuation=true, Change=.92f,
            Position=new Vector2(.3f,.4f), Size=new Vector2(.25f,.3f)
        };
        return tracker.Track(ref sample,1,now);
    }

    static Source Pick(R51Attention policy, ContextObservation c, ResidentView view,
        float pointer = 0) => policy.Select(in c,view,c.VisualAuthorized,false,c.Flow,pointer,
            c.HasCaret ? Caret : 0,out _);

    [Test]
    public void ComponentSwapsWithoutChangingTheSensorOrClearancePolicy()
    {
        string yaml=File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"Profiles","r50.yaml"));
        using var all=FxRuntime.Compile(yaml.Replace("attention.context45","attention.context51"),true);
        using var graph=new FxGraph(all.Units.Where(u =>
            !u.Output.Name.StartsWith("unity/",System.StringComparison.Ordinal)),3);
        graph.Run(FxDomain.Startup,null);
        Assert.AreEqual("attention.context51",graph.Provider(FxRuntime.R37AttentionPort));
        Assert.IsInstanceOf<R51Attention>(graph.Read(FxRuntime.R37AttentionPort)());
        Assert.AreEqual("sensor.stage49",graph.Provider(FxRuntime.SensorFactory));
        Assert.AreEqual("workspace.priority37",graph.Provider(FxRuntime.Clearance));
    }

    [Test]
    public void AStillObservedCaretCanWinAfterSixSecondsOfWindowMotionAndOccupation()
    {
        var eye=new DesktopAttention();
        var old=new R45Attention();
        var next=new R51Attention();
        for (int n=0; n<32; n++)
        {
            double t=n*.25;
            var c=Frame(t,ready:false);
            var window=Track(eye,t);
            Assert.IsFalse(old.Preview47(in c,window.VisualId,false,false));
            Assert.AreEqual(Source.None,Pick(next,c,window));
        }
        var now=Frame(8);
        Assert.IsFalse(old.Preview47(in now,Caret,false,true),"R50 keeps its original six-second limit");
        Assert.AreEqual(Source.Caret,Pick(next,now,Track(eye,8)));
        Assert.IsFalse(next.Live(1,8),"a bid is not a gaze");
        M18Plan plan=default;
        Assert.IsTrue(next.Commit47(ref plan,Caret,8));
        Assert.AreEqual(ContextEventKind.WorkLocus,next.ActiveKind);
        Assert.AreEqual(.68f,plan.X);
        Assert.AreEqual(.37f,plan.Y);
        Assert.AreEqual(M18Focus.Horizon,plan.Look);
        Assert.Zero(plan.Step);
        Assert.Zero(plan.Turn);
        Assert.Zero(plan.Reach);
        Assert.IsFalse(next.Commit47(ref plan,Caret,8));
        var aim=Vector2.right;
        Assert.IsFalse(next.Witness(1,8.01,aim,aim*11,aim*13.5f,true));
        Assert.IsFalse(next.Witness(1,8.07,aim,aim*11,aim*13.5f,true));
        Assert.IsTrue(next.Witness(1,8.13,aim,aim*11,aim*13.5f,true));
        Assert.AreEqual(Source.Caret,Pick(next,Frame(8.25),Track(eye,8.25)));
        Assert.AreEqual(Source.None,Pick(next,Frame(8.50,authorized:false),Track(eye,8.50)));
        Assert.IsFalse(next.Live(1,8.50));
    }

    [Test]
    public void LosingTheCaretOrChangingItsRegionRetiresTheLiveLook()
    {
        foreach (bool missing in new[]{true,false})
        {
            var policy=new R51Attention();
            for (int n=0; n<=8; n++) Pick(policy,Frame(.25*n),ResidentView.DesktopEmpty);
            M18Plan p=default;
            Assert.IsTrue(policy.Commit47(ref p,Caret,2));
            var changed=Frame(2.25,typing:!missing,x:.2f);
            Assert.AreEqual(Source.None,Pick(policy,changed,ResidentView.DesktopEmpty));
            Assert.IsFalse(policy.Live(1,2.25));
            Assert.IsFalse(policy.Commit47(ref p,Caret,2.25));
        }
    }

    [Test]
    public void AVisualCooldownDoesNotConsumeAnUnchosenWorkOpportunity()
    {
        var policy=new R51Attention();
        var eye=new DesktopAttention();
        for (int n=0; n<8; n++) Pick(policy,Frame(.25*n),ResidentView.DesktopEmpty);
        var region=Track(eye,2,true);
        Assert.AreEqual(Source.Desktop,Pick(policy,Frame(2,pixel:true),region));
        M18Plan p=default;
        Assert.IsTrue(policy.Commit47(ref p,region.VisualId,2));
        Assert.AreEqual(ContextEventKind.VisualChange,policy.ActiveKind);
        policy.Release47();
        Assert.AreEqual(Source.Caret,Pick(policy,Frame(2.25,pixel:true),Track(eye,2.25,true)));
        p=default;
        Assert.IsFalse(policy.Commit47(ref p,region.VisualId,2.25),"wrong identity must not inherit the preview");
        Assert.AreEqual(Source.Caret,Pick(policy,Frame(2.5,pixel:true),Track(eye,2.5,true)));
    }

    [Test]
    public void ARecheckedBoxCanYieldToFreshPointerMotionOutsideWork()
    {
        var policy=new R51Attention();
        var eye=new DesktopAttention();
        Assert.AreEqual(Source.Desktop,Pick(policy,Frame(0,typing:false),Track(eye,0),.45f));
        Assert.AreEqual(Source.Pointer,Pick(policy,Frame(.25,typing:false,window:false),
            Track(eye,.25,fresh:false),.45f));
        Assert.AreEqual(Source.None,Pick(policy,Frame(.50),ResidentView.DesktopEmpty,.96f));
    }

    [Test]
    public void UnverifiedSpaceAndActiveClearanceNeverGrantAWorkPose()
    {
        var body=new R32Workspace.Layout { Width=1200, Height=800, Center=600, Top=420, Bottom=800,
            HalfWidth=50, MinCenter=55, MaxCenter=1145, PixelsPerMetre=250 };
        var clear=new R32Workspace.Sample(.1f,.2f,500,3,0,true,.75f,.85f);
        var overlap=new R32Workspace.Sample(.1f,.2f,500,3,0,true,.51f,.85f);
        Assert.IsTrue(ActivityExecution51.ClearForWork(body,clear,R32Workspace.ExitState.Idle));
        Assert.IsTrue(ActivityExecution51.ClearForWork(body,clear,R32Workspace.ExitState.Cleared));
        Assert.IsFalse(ActivityExecution51.ClearForWork(body,overlap,R32Workspace.ExitState.Cleared));
        Assert.IsFalse(ActivityExecution51.ClearForWork(default,clear,R32Workspace.ExitState.Idle));
        Assert.IsFalse(ActivityExecution51.ClearForWork(body,default,R32Workspace.ExitState.Idle));
        foreach (var state in new[]{R32Workspace.ExitState.Moving,R32Workspace.ExitState.Settling,
            R32Workspace.ExitState.Recheck,R32Workspace.ExitState.Blocked,R32Workspace.ExitState.Lost})
            Assert.IsFalse(ActivityExecution51.ClearForWork(body,clear,state));
    }
}
#endif
