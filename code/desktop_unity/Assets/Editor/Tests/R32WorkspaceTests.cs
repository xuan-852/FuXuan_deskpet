using System;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using FuXuanPet.Core.Perception;
using NUnit.Framework;
using Sample = FuXuanPet.Core.M4.R32Workspace.Sample;
using Layout = FuXuanPet.Core.M4.R32Workspace.Layout;

[TestFixture]
public sealed class R32WorkspaceTests
{
    static Layout At(int center = 800) => new Layout {
        Width=1600, Height=900, Center=center, MinCenter=172, MaxCenter=1428,
        Top=560, Bottom=860, HalfWidth=75, PixelsPerMetre=200
    };

    static Sample Typing(float x=.5f, float y=.8f) => new Sample(x,y,1300,4,0,true);

    static int Request(Layout body, Sample input)
    {
        var workspace=new R32Workspace();
        Assert.Zero(workspace.Evaluate(0,1,input,body,true,true,0,0).RequestPixels);
        return workspace.Evaluate(.25,1,input,body,true,true,0,0).RequestPixels;
    }

    [Test]
    public void SamplesAreSingleUseAndDisappearOnPrivacyOrMonitorExit()
    {
        using var sensor=new M15DesktopSense();
        sensor.TestSample(0,0,28,30);
        Assert.IsFalse(sensor.TestTakeWorkspace().Valid);
        for (uint tick=1;tick<=4;tick++)
            sensor.TestSample(.25*tick,tick,28,30,workspaceEnabled:true);
        var sample=sensor.TestTakeWorkspace();
        Assert.IsTrue(sample.Typing && sample.Flow && !sample.HasCaret);
        Assert.AreEqual(28.5f/64,sample.X);
        Assert.AreEqual(30.5f/36,sample.Y);
        Assert.IsFalse(sensor.TestTakeWorkspace().Valid);
        sensor.TestSample(1.25,5,28,30,workspaceEnabled:true);
        sensor.TestSample(1.5,6,28,30,true,workspaceEnabled:true);
        Assert.IsFalse(sensor.TestTakeWorkspace().Valid);
        sensor.TestSample(1.75,7,28,30,workspaceEnabled:true);
        sensor.TestAway(2,8);
        Assert.IsFalse(sensor.TestTakeWorkspace().Valid);
    }

    [Test]
    public void AStaleRollingInputRateCannotMoveANewPlacement()
    {
        using var sensor=new M15DesktopSense();
        for (uint tick=0;tick<=4;tick++)
            sensor.TestSample(.25*tick,tick,32,30,workspaceEnabled:true);
        var workspace=new R32Workspace();
        var fresh=sensor.TestTakeWorkspace();
        Assert.IsTrue(fresh.FreshInput);
        workspace.Evaluate(1,2,fresh,At(),true,true,0,0);
        sensor.TestSample(1.25,4,32,30,workspaceEnabled:true);
        var stale=sensor.TestTakeWorkspace();
        Assert.IsTrue(stale.Typing && !stale.FreshInput);
        Assert.Zero(workspace.Evaluate(1.25,2,stale,At(),true,true,0,0).RequestPixels);
        workspace.Reset();
        Assert.Zero(workspace.Evaluate(1.5,3,stale,At(),true,true,0,0).RequestPixels);
        Assert.Zero(workspace.Evaluate(1.75,3,fresh,At(),true,true,0,0).RequestPixels);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OpeningAWindowAndMovingTheWindowAreDifferentEvidence(bool enabled)
    {
        using var sensor=new M15DesktopSense { ObserveWindows=true };
        var geometry=new DesktopGeometry(new DesktopRect(0,0,640,360),64,36);
        VisibleDesktopWindow[] Box(int x) => new[] {
            new VisibleDesktopWindow(new DesktopRect(x,100,x+180,210),geometry)
        };
        sensor.TestSample(0,0,20,20,false,geometry,Array.Empty<VisibleDesktopWindow>(),enabled);
        sensor.TestSample(.25,0,20,20,false,geometry,Box(100),enabled);
        Assert.AreEqual(!enabled,sensor.Window.Appeared);
        Assert.AreEqual(!enabled,sensor.Window.Strength>0);
        sensor.TestSample(.5,0,20,20,false,geometry,Box(140),enabled);
        Assert.Greater(sensor.Window.DX,0);
        Assert.Greater(sensor.Window.Strength,0);
    }

    [Test]
    public void PointerMotionAndParkingAloneNeverStartAnExit()
    {
        Assert.IsFalse(new Sample(.5f,.8f,0,0,1,false).MutePointer);
        Assert.IsTrue(new Sample(.5f,.8f,0,0,3,false).MutePointer);
        Assert.IsTrue(new Sample(.5f,.8f,2200,0,0,false).MutePointer);
        foreach (var sample in new[] {
            new Sample(.5f,.8f,0,0,4,false), new Sample(.5f,.8f,5000,0,0,false),
            new Sample(.5f,.8f,15000,4,0,true), new Sample(.5f,.8f,250,4,0,true),
            new Sample(.5f,.8f,600,2,0,false), new Sample(.5f,.8f,500,1,0,false), default
        })
            Assert.Zero(Request(At(),sample));
    }

    [Test]
    public void PreferNativeInsertionPointAndDoNotCrossASecondOccupiedArea()
    {
        Assert.Zero(Request(At(),Typing(.5f,.3f)));
        Assert.Zero(Request(At(),new Sample(.5f,.8f,500,3,0,true,.5f,.2f)));
        Assert.Greater(Request(At(),new Sample(.1f,.2f,500,4,0,true,.48f,.8f)),0);
        // The shorter right exit would cover the independently parked pointer.
        Assert.Less(Request(At(),new Sample(.61f,.8f,500,4,0,true,.48f,.8f)),0);
        Assert.Greater(Request(At(),Typing(.48f)),0);
        Assert.Less(Request(At(),Typing(.52f)),0);
    }

    [Test]
    public void RequestMustFitBothTheStageAndTheLocomotorWithoutClipping()
    {
        var tight=At();
        tight.MinCenter=750; tight.MaxCenter=850;
        Assert.Zero(Request(tight,Typing()));
        tight=At(); tight.PixelsPerMetre=50;
        Assert.Zero(Request(tight,Typing()));
        tight=At(); tight.Top=float.NaN;
        Assert.Zero(Request(tight,Typing()));
        Assert.Greater(Request(At(175),Typing(.13f)),0);
        Assert.Less(Request(At(1425),Typing(.87f)),0);
        for (int center=172;center<=1428;center+=17)
        for (int dx=-90;dx<=90;dx+=10)
        {
            int exit=Request(At(center),Typing((center+dx)/1600f));
            Assert.That(Math.Abs(exit),Is.InRange(50,310));
            Assert.That(center+exit,Is.InRange(172,1428));
            Assert.Greater(Math.Abs(exit-dx),100);
        }
    }

    [TestCase(55,1)]
    [TestCase(105,1)]
    [TestCase(1495,-1)]
    [TestCase(1545,-1)]
    public void ParkingNearAnEdgePreservesTheCentreAndCanStillClearTextInward(int center, int inward)
    {
        var stage=new DesktopStageSpace(1600,0,1,100,true);
        var body=new Layout(stage,center,168) {
            Width=1600, Height=900, Top=560, Bottom=860, HalfWidth=75, PixelsPerMetre=200
        };
        Assert.IsTrue(body.Valid);
        Assert.AreEqual(center,inward>0 ? body.MinCenter : body.MaxCenter);
        Assert.AreEqual(center,stage.LimitWalk(center,center-50*inward,null,out _,false,168));
        var workspace=new R32Workspace();
        Assert.IsFalse(workspace.Evaluate(0,1,new Sample(.5f,.2f,1500,0,0,false),
            body,true,true,0,50*inward).Brake);
        int exit=Request(body,Typing(center/1600f));
        Assert.AreEqual(inward,Math.Sign(exit));
        Assert.AreEqual(center+exit,stage.LimitWalk(center,center+exit,null,out _,false,168));
        // An offstage peek does not become a new permit for desktop roaming.
        var inset=new DesktopStageSpace(1600,.1f,.9f,100,true);
        var outside=new Layout(inset,center,168) {
            Width=1600, Height=900, Top=560, Bottom=860, HalfWidth=75, PixelsPerMetre=200
        };
        Assert.IsFalse(outside.Valid);
        Assert.Zero(Request(outside,Typing(center/1600f)));
    }

    [Test]
    public void RovingCannotCrossTextEvenWhenBothEndpointsAreClear()
    {
        var workspace=new R32Workspace();
        var parked=new Sample(.5f,.8f,5000,0,0,false);
        Assert.IsTrue(workspace.Evaluate(0,1,parked,At(600),true,true,0,400).Brake);
        Assert.IsFalse(workspace.Evaluate(.25,1,parked,At(600),true,true,0,-200).Brake);
        Assert.IsTrue(workspace.Evaluate(.5,1,parked,At(670),true,false,1,0).Brake);
        Assert.IsFalse(workspace.Evaluate(.75,1,parked,At(670),true,false,-1,0).Brake);
        var above=new Sample(.5f,.2f,5000,0,0,false);
        Assert.IsFalse(workspace.Evaluate(1,1,above,At(600),true,true,0,400).Brake);
    }

    [Test]
    public void EvidenceCannotSpanAControlHandoffMissingFrameOrManualHold()
    {
        var workspace=new R32Workspace();
        int Offer(double now, long control, bool free=true, bool ready=true) =>
            workspace.Evaluate(now,control,Typing(),At(),free,ready,0,0).RequestPixels;
        Assert.Zero(Offer(0,1));
        Assert.Zero(Offer(.25,2));
        Assert.Zero(Offer(.5,2));
        Assert.Zero(Offer(2,2));
        Assert.Zero(Offer(2.25,2));
        Assert.Zero(Offer(2.5,2,false));
        Assert.Zero(Offer(2.75,2));
        Assert.Zero(Offer(3,2,true,false));
        Assert.AreNotEqual(0,Offer(3.25,2));
        // Rejection must not be counted as movement.
        Assert.AreNotEqual(0,Offer(3.5,2));
        workspace.Accepted(false);
        Assert.IsTrue(workspace.Evaluate(3.75,2,Typing(),At(),false,false,1,0).Brake);
        Assert.Zero(Offer(4,2));
    }

    [Test]
    public void StopOnMeasuredClearanceAndNeverChainExitsDuringOneTypingBurst()
    {
        var workspace=new R32Workspace();
        workspace.Evaluate(0,1,Typing(),At(),true,true,0,0);
        Assert.Greater(workspace.Evaluate(.25,1,Typing(),At(),true,true,0,0).RequestPixels,0);
        workspace.Accepted(false);
        Assert.IsTrue(workspace.Evaluate(.5,1,Typing(),At(830),true,false,1,0).Clearing);
        var clear=workspace.Evaluate(.75,1,Typing(),At(914),true,false,1,0);
        Assert.IsTrue(clear.Brake && !clear.Clearing);
        for (int i=4;i<60;i++)
            Assert.Zero(workspace.Evaluate(i*.25,1,Typing(.57f),At(914),true,true,0,0).RequestPixels);
        for (int i=60;i<70;i++)
            Assert.IsFalse(workspace.Evaluate(i*.25,1,new Sample(.2f,.2f,3000,0,0,false),
                At(914),true,true,0,100).Brake);
        workspace.Evaluate(17.5,1,Typing(.57f),At(914),true,true,0,0);
        Assert.AreNotEqual(0,workspace.Evaluate(17.75,1,Typing(.57f),At(914),true,true,0,0).RequestPixels);
    }

    [Test]
    public void OnlyControlLossRetiresTheResidentsFocusBeforeTheNextSample()
    {
        var focus=new ResidentAttention();
        var cue=new[] { new ResidentObservation { Id=7, Visible=true, Change=.65f, Near=1 } };
        focus.Step(0,.25f,cue,default);
        focus.Step(0,.25f,cue,default,7,focus.Ticket);
        long ticket=focus.Ticket;
        float familiarity=focus.Familiarity(7);
        Assert.Greater(familiarity,0);
        var workspace=new R32Workspace();
        for (int i=0;i<8;i++)
            workspace.Evaluate(.25*i,1,new Sample(.5f,.2f,2800,0,0,false),At(),true,true,0,0);
        workspace.Interrupt(focus,controlLost:false);
        Assert.AreEqual(ticket,focus.Ticket);
        Assert.AreEqual(7,focus.ConfirmedId);
        Assert.AreEqual(familiarity,focus.Familiarity(7));

        workspace.Evaluate(2,1,Typing(),At(),true,true,0,0);
        workspace.Interrupt(focus,controlLost:true);
        Assert.AreEqual(-1,focus.TargetId);
        Assert.AreEqual(-1,focus.ConfirmedId);
        Assert.Greater(focus.Ticket,ticket);
        Assert.Zero(focus.Carry);
        Assert.Zero(workspace.Evaluate(2.25,2,Typing(),At(),true,true,0,0).RequestPixels);
        focus.Step(0,.25f,cue,default,7,ticket);
        Assert.Zero(focus.Familiarity(7));
        Assert.AreEqual(-1,focus.ConfirmedId);
    }

    [TestCase(55,false)]
    [TestCase(105,false)]
    [TestCase(168,false)]
    [TestCase(1280,false)]
    [TestCase(2392,false)]
    [TestCase(2504,false)]
    [TestCase(2505,false)]
    [TestCase(168,true)]
    public void FourHertzTypingClearsOnceAndThenReleasesTravel(int start, bool nativeCaret)
    {
        // Daily desktop geometry. The input clock and optional insertion
        // point are synthetic. Step the centre at M17's nominal .36 m/s.
        const int width=2560, ppm=200, step=18, clearance=168;
        int center=start, column=start/40, exits=0, stops=0;
        var stage=new DesktopStageSpace(width,0,1,160,true);
        using var sensor=new M15DesktopSense();
        var workspace=new R32Workspace();
        var drive=new M14Initiative(24);
        drive.SetContext(0,default,0);
        for (int i=0;i<=36;i++)
        {
            double now=.25*i;
            var sense=sensor.TestSample(now,(uint)Math.Min(i,20),nativeCaret ? 30 : column,
                nativeCaret ? 4 : 31,workspaceEnabled:true);
            var sample=sensor.TestTakeWorkspace();
            if (nativeCaret)
                sample=new Sample(sample.X,sample.Y,sample.StillMs,sample.Keys,sample.Moves,
                    sample.Flow,(column+.5f)/64,31.5f/36,sample.FreshInput);
            var body=new Layout(stage,center,clearance) {
                Width=width, Height=1600, Top=1234, Bottom=1528, HalfWidth=73.5f, PixelsPerMetre=ppm
            };
            int direction=drive.Walking ? -Math.Sign(drive.Facing) : 0;
            var decision=workspace.Evaluate(now,1,sample,body,true,!drive.Walking,direction,0);
            float x=(width*.5f-center)/ppm;
            drive.Tick(sense,x,drive.Walking ? .36f : 0,!drive.Walking,decision.Brake,true,
                roomToMove:false,lostTarget:sense.Flow,brakeTravel:decision.Brake,clearingWorkspace:decision.Clearing);
            if (decision.RequestPixels!=0)
            {
                Assert.AreEqual(nativeCaret ? 3 : 4,i);
                Assert.IsNull(drive.Command);
                int goal=center+decision.RequestPixels;
                Assert.AreEqual(goal,stage.LimitWalk(center,goal,null,out _,false,clearance));
                Assert.IsTrue(drive.Approach(decision.RequestPixels/(float)ppm,x,true));
                workspace.Accepted(sample.HasCaret);
                ++exits;
            }
            if (drive.Command=="stop") ++stops;
            if (drive.Walking)
                center=stage.LimitWalk(center,center-Math.Sign(drive.Facing)*step,null,out _,false,clearance);
            if (i==36) Assert.IsFalse(decision.Brake || decision.Clearing);
        }
        Assert.AreEqual(1,exits);
        Assert.AreEqual(1,stops);
        Assert.IsFalse(drive.Walking);
        Assert.Greater(Math.Abs(center-(column+.5f)*40),73.5f+40);
    }

    [Test]
    public void FlowOnlyLetsTheAcceptedPurposeFinishAndCallsStillPreemptIt()
    {
        var drive=new M14Initiative(22);
        var flow=new M14Sense(true,0,0);
        Assert.IsTrue(drive.Approach(.65f,0,true));
        drive.Tick(flow,0,0,false,false,true,lostTarget:true,clearingWorkspace:true);
        Assert.IsTrue(drive.Walking);
        drive.Tick(flow,-.1f,.25f,false,false,true,brakeTravel:true,clearingWorkspace:true);
        Assert.IsFalse(drive.Walking);
        Assert.IsTrue(drive.Approach(.65f,0,true));
        drive.Tick(flow,0,0,false,false,true);
        Assert.IsFalse(drive.Walking);
        Assert.IsTrue(drive.Approach(.65f,0));
        drive.Tick(flow,0,0,false,false,true,clearingWorkspace:true);
        Assert.IsFalse(drive.Walking);
        Assert.IsTrue(drive.Approach(.65f,0,true));
        drive.Tick(new M14Sense(true,0,0,true),0,0,false,false,false,clearingWorkspace:true);
        Assert.IsTrue(drive.Recall && !drive.Walking);
    }
}
