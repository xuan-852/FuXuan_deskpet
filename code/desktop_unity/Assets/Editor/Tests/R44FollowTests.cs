#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Observer=R44Follow.Observer;
using Point=R44Follow.Point;

public sealed class R44FollowTests
{
    R44Follow subject;
    Observer viewer;
    Point particle;
    int frame;

    static R42Reach.Arm Chain(float side,Vector3 pad)
    {
        var shoulder=new Vector3(side*.132f,-.147f,0);
        var wrist=pad-(pad-shoulder).normalized*.093f;
        var hinge=Vector3.Cross(wrist-shoulder,Vector3.right).normalized;
        float bend=Mathf.Sqrt(Mathf.Max(0,.20f*.20f-(shoulder-wrist).sqrMagnitude*.25f));
        return new R42Reach.Arm(shoulder,.5f*(shoulder+wrist)+hinge*bend,wrist,pad);
    }

    [SetUp] public void SetUp()
    {
        subject=new R44Follow();
        frame=0;
        particle=new Point { Id=57,P=new Vector3(.17f,-.11f,-.336f),V=new Vector3(.01f,.013f,.04f),
            Light=.93f,Separation=.34f,Visible=true };
        viewer=new Observer { Owns=true,Still=true, Available=true,Eyes=true,Eye=Vector3.zero,
            Ray=particle.P.normalized, Centre=new Vector3(.76f,-.26f,-.47f),
            Left=Chain(1,new Vector3(.13f,-.48f,-.07f)),
            Right=Chain(-1,new Vector3(-.13f,-.48f,-.07f)) };
    }

    void Steps(int count=1,bool quiet=false)
    {
        for(int i=0;i<count;i++) subject.Update(++frame,.025f,viewer,particle,quiet);
    }
    void FirstReach()
    {
        Steps(28);
        Assert.IsTrue(subject.Following && subject.Seen);
        Assert.AreEqual(1,subject.Side);
        Assert.IsFalse(subject.Landed);
    }
    void Land()
    {
        FirstReach();
        viewer.Hand=1;viewer.Applied=true;
        viewer.Left=Chain(1,particle.P+Vector3.down*.017f);
        Steps();
        Assert.IsTrue(subject.Landed);
    }

    [Test] public void AStillShapeOrAHiddenSampleIsNotASubject()
    {
        particle.Separation=.004f;
        Steps(22);
        Assert.IsFalse(subject.Following);
        particle.Separation=.33f; particle.Visible=false;
        Steps(29);
        Assert.IsFalse(subject.Following);
        particle.Visible=true;particle.P=-particle.P;
        Steps(26);
        Assert.IsFalse(subject.Following);
    }

    [Test] public void LookingAwayDoesNotProveObservation()
    {
        viewer.Ray=Quaternion.AngleAxis(24,Vector3.up)*viewer.Ray;
        Steps(32);
        Assert.IsTrue(subject.Following);
        Assert.IsFalse(subject.Seen);
        Assert.AreEqual(0,subject.Side);
        viewer.Ray=particle.P.normalized;
        Steps(3);
        Assert.IsFalse(subject.Seen);
        Steps(7);
        Assert.IsTrue(subject.Seen);
    }

    [Test] public void TooFarCanStillBeWatched()
    {
        particle.P*=2.8f;
        Steps(48);
        Assert.IsTrue(subject.Following && subject.Seen);
        Assert.AreEqual(0,subject.Side);
    }

    [Test] public void ARecedingPointCannotRequestAHand()
    {
        particle.V=particle.P.normalized*.52f;
        Steps(35);
        Assert.IsTrue(subject.Seen);
        Assert.AreEqual(0,subject.Side);
    }

    [Test] public void NoHandDuringLocomotion()
    {
        viewer.Still=false;
        Steps(44);
        Assert.AreEqual(0,subject.Side);
        Assert.IsFalse(subject.Landed);
    }

    [Test] public void WrongHandOrMissingReceiptCannotLand()
    {
        FirstReach();
        viewer.Left=Chain(1,particle.P);
        viewer.Hand=1;
        Steps(5);
        Assert.IsFalse(subject.Landed);
        viewer.Hand=-1;viewer.Applied=true;
        Steps();
        Assert.IsFalse(subject.Following || subject.Landed);
    }

    [Test] public void LossOfTheExactIdentityCannotTransferAReceipt()
    {
        Land();
        particle.Id++;
        Steps(2);
        Assert.IsFalse(subject.Following || subject.Landed);
        Assert.AreEqual(0,subject.Side);
        Assert.AreEqual(1,subject.Landings);
    }

    [Test] public void NewEventRequiresQuietAfterPreemption()
    {
        Land();
        viewer.Owns=false;Steps();
        Assert.IsFalse(subject.Landed || subject.Seen || subject.Following);
        viewer.Owns=true;viewer.Hand=0;viewer.Applied=false;
        Steps(40);
        Assert.AreEqual(1,subject.Count);
        Steps(15,true);
        particle.Id=121;Steps(20);
        Assert.AreEqual(121,subject.Id);
        Assert.AreEqual(2,subject.Count);
    }

    [Test] public void MissingFrameBreaksPadContinuity()
    {
        Land();
        frame++;
        Steps();
        Assert.IsFalse(subject.Following || subject.Landed);
    }

    [Test] public void RepeatedReceiptDoesNotIntegrateTwice()
    {
        Land();
        float hold=subject.Hold;
        subject.Update(frame,.025f,viewer,particle,false);
        Assert.AreEqual(hold,subject.Hold);
        int releases=0;
        for(int i=0;i<56;i++)
        {
            Steps();
            if(subject.Launched) releases++;
        }
        Assert.AreEqual(1,releases);
        Assert.AreEqual(0,subject.Side);
        Assert.AreEqual(1,subject.Landings);
    }

    [Test] public void SlowRenderKeepsOnlyVisualIdentity()
    {
        Steps(21);
        Assert.IsTrue(subject.Following);
        Assert.AreEqual(0,subject.Side);
        subject.Update(++frame,.071f,viewer,particle,false);
        Assert.AreEqual(57,subject.Id);
        Assert.AreEqual(0,subject.Dwell);
        Assert.IsFalse(subject.Seen);
        Steps(10);
        Assert.AreEqual(1,subject.Side);
        viewer.Hand=1;viewer.Applied=true;
        viewer.Left=Chain(1,particle.P);
        Steps();
        Assert.IsTrue(subject.Landed);
        subject.Update(++frame,.071f,viewer,particle,false);
        Assert.IsFalse(subject.Landed || subject.Following);
    }

    [Test] public void AReturningLightCannotStartANewPursuit()
    {
        particle.Outward=-.27f;
        Steps(42);
        Assert.IsFalse(subject.Following);
    }

    [Test] public void CoastingNeedsAnImpulseAndFadesWithoutAnObserver()
    {
        var l=new R43Flight.Light();
        var init=new R43Flight.Input { Dt=.02f };
        R43Flight.Advance(ref l,Vector3.zero,Vector3.up,.8f,.95f,false,in init,out _);
        R44Float.Coast(ref l,1,false,0,.02f);
        Assert.AreEqual(0,l.Freedom);
        Assert.AreEqual(0,R44Float.Intensity(1,in l));
        l.Charge=.95f;l.Velocity=Vector3.right*.42f;l.Excursion=.23f;
        R44Float.Coast(ref l,1,true,0,.02f);
        Assert.Greater(l.Freedom,2.5f);
        Assert.Greater(R44Float.Intensity(1,in l),.94f);
        var input=new R43Flight.Input { Dt=.02f };
        for(int i=0;i<460;i++)
        {
            R43Flight.Advance(ref l,Vector3.zero,Vector3.up,.8f,.95f,false,in input,out _);
            R44Float.Coast(ref l,1,false,0,.02f);
        }
        Assert.AreEqual(0,l.Freedom);
        Assert.AreEqual(0,R44Float.Intensity(1,in l));
        Assert.AreEqual(Vector3.zero,l.Position);
    }

    [Test] public void NoPullAcrossAGapOrRepositionOnTouch()
    {
        var l=new R43Flight.Light{Position=particle.P};
        var pad=l.Position+Vector3.up*.2f;
        R44Landing.Exchange(ref l,pad,false,.03f);
        Assert.AreEqual(Vector3.zero,l.Velocity);
        Assert.AreEqual(0,l.Charge);
        R44Landing.Exchange(ref l,l.Position+Vector3.right*.022f,false,.03f);
        Assert.AreEqual(particle.P,l.Position);
        Assert.Greater(l.Velocity.x,0);
        Assert.Less(l.Velocity.magnitude,.54f);
    }
}
#endif
