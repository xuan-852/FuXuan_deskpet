#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using System;

public class R41StudyTests
{
    static readonly Vector3 Centre=new Vector3(.72f,.08f,-.32f);
    static readonly Vector3 Eye=new Vector3(0,.24f,0);
    static readonly Vector3 Edge=Centre+Vector3.left*.3f;
    static R41Notice Mind(bool active=true)=>new R41Notice(new[]{Vector3.left*.6f},active);
    static void Step(R41Notice mind,bool allowed=true,float shift=0,float dt=.25f)
    {
        var dx=Vector3.right*shift;
        mind.Think(dt,Centre,.5f,Quaternion.identity,Eye+dx,(Edge-Eye-dx).normalized,
            shift,dx+new Vector3(.1f,-.1f,0),dx-new Vector3(.1f,.1f,0),true,-52,.7f,.1f,-.2f,2.1f,allowed);
    }
    static void Align(R41Notice mind,Vector3 direction)
    {
        for(int i=0;i<8;i++) mind.Witness(direction,Edge-Eye,true,.02f);
    }
    [Test]
    public void PoseProposalCannotConfirmItself()
    {
        var m=Mind();
        Step(m);Step(m);
        Assert.AreEqual(0,m.Id);
        Assert.AreEqual(-1,m.Confirmed);
        Align(m,Vector3.up);Step(m);
        Assert.AreEqual(-1,m.Confirmed);
        Align(m,(Edge-Eye).normalized);Step(m);
        Assert.AreEqual(0,m.Confirmed);
        Step(m);
        Assert.AreEqual(-1,m.Confirmed);
    }
    [Test]
    public void ControlLossDiscardsPendingAttentionAndMotorGoal()
    {
        var m=Mind();
        Step(m);Align(m,(Edge-Eye).normalized);
        Step(m,false);
        Assert.AreEqual(-1,m.Id);
        Assert.AreEqual(-1,m.Reaching);
        Assert.AreEqual(0,m.Move);
        Step(m);
        Assert.AreEqual(-1,m.Confirmed);
        Step(m,true,0,.7f);
        Assert.False(m.Attending);
    }
    [Test]
    public void AVisibleReachableTipCanRecruitAHandWithoutAPlaybackClock()
    {
        var m=Mind();
        for(int i=0;i<24 && m.Reaching<0;i++)
        {
            Step(m);
            Align(m,(Edge-Eye).normalized);
        }
        Assert.AreEqual(0,m.Reaching);
        Assert.AreEqual(1,Math.Abs(m.Side));
        Step(m,false);
        Assert.AreEqual(0,m.Side);
    }
    [Test]
    public void CentreControlCannotMoveOrTap()
    {
        var m=Mind(false);
        for(int i=0;i<120;i++)
        {
            Step(m);
            Assert.AreEqual(-1,m.Id);
            Assert.AreEqual(0,m.Side);
            Assert.AreEqual(0,m.Move);
        }
    }

    static void Tap(R41Swivel s,Vector3 offset,int id=0,bool fresh=true)=>s.Advance(.02f,id,1,
        Edge+offset,Edge,Centre,Vector3.up,fresh);
    [Test]
    public void RadialMotionFreeAirAndTeleportDoNotTurnTheObject()
    {
        var s=new R41Swivel(Vector3.zero);
        Tap(s,Vector3.zero);
        Tap(s,Vector3.right*.017f);
        Tap(s,Vector3.up*.085f);
        Tap(s,Vector3.up*.103f);
        Assert.AreEqual(Vector3.zero,s.Spin);
        Assert.Zero(s.Sweep);
    }
    [Test]
    public void InterruptOrDifferentPetalCannotBorrowPreviousContact()
    {
        var s=new R41Swivel(Vector3.zero);
        Tap(s,Vector3.zero);
        Tap(s,Vector3.up*.02f,1);
        Tap(s,Vector3.up*.03f,1,false);
        Assert.False(s.Contact);
        Tap(s,Vector3.up*.02f,1);
        Assert.Zero(s.Sweep);
        Assert.AreEqual(Vector3.zero,s.Push);
    }
    [Test]
    public void ActualOppositeSweepsYieldOppositeImpulseAndCoast()
    {
        var a=new R41Swivel(Vector3.zero);
        var b=new R41Swivel(Vector3.zero);
        Tap(a,Vector3.zero);Tap(b,Vector3.zero);
        Tap(a,Vector3.up*.02f);Tap(b,Vector3.down*.02f);
        Assert.Less(a.Push.z,0);
        Assert.AreEqual(-a.Push.z,b.Push.z,1e-6);
        var old=a.Angles;
        Tap(a,Vector3.zero,-1,false);
        Assert.AreNotEqual(old,a.Angles);
        Assert.AreEqual(Vector3.zero,a.Push);
    }
    [Test]
    public void DetailsBelongToRenderableGeometryAndFitTheBrushDomain()
    {
        var type=typeof(R41Notice).Assembly.GetType("R41Bloom",true);
        using (var flower=(IDisposable)Activator.CreateInstance(type))
        {
            var pts=(Vector3[])type.GetProperty("Points").GetValue(flower);
            var ids=(Vector3[])type.GetProperty("Details").GetValue(flower);
            Assert.Greater(ids.Length,3);
            foreach(var p in pts) Assert.LessOrEqual(p.sqrMagnitude,1.0001f);
            foreach(var id in ids) Assert.True(Array.IndexOf(pts,id)>=0);
        }
    }
    [Test]
    public void LostTouchMustReenterInnerRadius()
    {
        var s=new R41Swivel(Vector3.zero);
        Tap(s,Vector3.zero);
        Tap(s,Vector3.up*.10f);
        Tap(s,Vector3.up*.08f);
        Tap(s,Vector3.up*.07f);
        Assert.False(s.Contact);
        Assert.Zero(s.Sweep);
        Assert.AreEqual(Vector3.zero,s.Push);
    }
    [Test]
    public void BackAndForthDoesNotAccumulateACompletedStroke()
    {
        var s=new R41Swivel(Vector3.zero);
        for(int i=0;i<8;i++)
        {
            Tap(s,Vector3.zero);
            Tap(s,Vector3.up*.01f);
        }
        Assert.Less(s.Sweep,.02f);
    }
    [Test]
    public void OppositeDetailsRequireOppositeSweepsOnSameHandle()
    {
        var toward=Vector3.back;
        var grip=Vector3.forward;
        var a=R41Notice.TurnFor(Vector3.left,grip,toward);
        var b=R41Notice.TurnFor(Vector3.right,grip,toward);
        Assert.Less(Vector3.Dot(a,b),-.95f);
        var next=Quaternion.AngleAxis(5,Vector3.Cross(grip,a))*Vector3.left;
        Assert.Greater(Vector3.Dot(next,toward),0);
    }

    [Test]
    public void MissingEyesDoNotFabricateKnowledgeAndCostlyViewCanYield()
    {
        var m=new R41Notice(new[]{Vector3.left*.6f, Vector3.up*.5f},true);
        int first=-1;
        bool changed=false;
        for(int i=0;i<48;i++)
        {
            var p=new Vector3(.73f,.06f,-.81f);
            m.Think(.25f,p,.45f,Quaternion.identity,Eye,Vector3.up,
                0,Vector3.zero,Vector3.zero,true,-40,.6f,.2f,0,0,true);
            if(i==0) first=m.Id;
            if(m.Id!=first && m.Id>=0) changed=true;
            m.Witness(Vector3.up,p-Eye,true,.02f);
            Assert.AreEqual(-1,m.Confirmed);
        }
        Assert.True(changed);
    }

    [Test]
    public void CoolingDownAloneCannotRearmTheSameUnchangedPair()
    {
        var m=Mind();
        int attempts=0;
        for(int i=0;i<240;i++)
        {
            Step(m);
            Align(m,(Edge-Eye).normalized);
            if(m.Reaching<0) continue;
            attempts++;
            m.EndReach(true);
        }
        Assert.AreEqual(1,attempts);
        Assert.False(R41Notice.NewView(Edge,Edge+Vector3.up*.03f));
        Assert.True(R41Notice.NewView(Edge,Edge+Vector3.right*.5f));
    }

    [Test]
    public void RejectNonFiniteAndEmptyFeatures()
    {
        Assert.Throws<ArgumentException>(()=>new R41Notice(Array.Empty<Vector3>(),true));
        Assert.Throws<ArgumentException>(()=>new R41Notice(new []{Vector3.positiveInfinity},true));
    }
}
#endif
