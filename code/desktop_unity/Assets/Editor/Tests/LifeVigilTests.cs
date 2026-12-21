#if UNITY_EDITOR
using System.IO;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public class LifeVigilTests
{
    static M18Input Calm => new M18Input {
        Height=.23f, Aspect=1.6f, ActorX=.4f, ActorY=.78f,
        Activity=CompanionActivity.PerchRest, Stable=true, Free=true,
        LeftProgress=.11f, RightProgress=.12f
    };

    static LifeVigil Begin(bool typing, float lean=.032f)
    {
        var watch = new LifeVigil(55);
        var s = Calm;
        s.Sense = new M14Sense(typing,0,0);
        for (int i=0; i<100 && !watch.Active; ++i)
            watch.Sense(s,true,.3f,0,lean,1,1);
        Assert.IsTrue(watch.Active);
        return watch;
    }

    [TestCase(true,.026f,1)]
    [TestCase(false,-.027f,-1)]
    public void SupportedWeightHasOneConditionAndReleasesOnCall(bool flow, float lean, int expected)
    {
        var w = Begin(flow,lean);
        var p = default(M18Plan);
        var s = Calm;
        w.Offer(ref p,s);
        var g = new M18Goal(p);
        Assert.AreEqual(expected,g.Side);
        Assert.AreEqual(1,g.Brace);
        Assert.AreEqual(M18Focus.Horizon,p.Look);
        Assert.IsTrue(p.HoldTravel);
        p.Brace=0;
        Assert.IsTrue(g.Differs(new M18Goal(p)));
        s.Sense = new M14Sense(flow,0,0,true);
        w.Sense(s,true,.3f,0,lean,1,1);
        Assert.IsFalse(w.Active);
    }

    [TestCase(.74f,true)]
    [TestCase(.26f,false)]
    public void RestingHandsHaveAnEffectEvenWithNoTimerOrTyping(float rest,bool expected)
    {
        var w=new LifeVigil(2);
        var s=Calm;
        s.Drives=new CompanionDrives(.34f,.23f,.11f,rest);
        s.LeftProgress=.46f; s.RightProgress=.39f;
        for(int i=0;i<100 && !w.Active;i++)
            w.Sense(s,true,-1,0,.01f,1,1);
        Assert.AreEqual(expected,w.Active);
        w.Sense(s,false,-1,0,.01f,1,1);
        Assert.False(w.Active);
    }

    [Test]
    public void UnfinishedArmsOrFarFingersCannotProduceSleep()
    {
        foreach(bool reached in new[] {false,true})
        {
            var w = Begin(false);
            var s = Calm;
            if (reached) { s.LeftProgress=.9f; s.RightProgress=.6f; }
            for (int i=0; i<240; ++i)
            {
                w.Sense(s,true,.3f,0,.02f,1,1);
                w.Observe(reached ? Vector2.one : Vector2.zero,false);
                Assert.AreEqual(0,w.Closing);
            }
            if(!reached) Assert.Zero(w.Rests);
        }
    }

    [Test]
    public void ShiftingWeightBrieflyDoesNotCancelTheOfferButItCannotStartOne()
    {
        var w=Begin(false);
        var s=Calm;
        s.Stable=false;
        s.Speed=.12f;
        w.Sense(s,true,.4f,0,.02f,1,1);
        Assert.IsTrue(w.Active);
        s.Stable=true;
        w.Sense(s,true,.4f,0,.02f,1,1);
        Assert.IsTrue(w.Active);
        s.Stable=false;
        for(int i=0;i<5;++i) w.Sense(s,true,.4f,0,.02f,1,1);
        Assert.IsFalse(w.Active);
        w=new LifeVigil(1);
        for(int i=0;i<110;++i) w.Sense(s,true,.4f,0,.02f,1,1);
        Assert.IsFalse(w.Active);
    }

    [TestCase(.042f,.94f,true)]
    [TestCase(.12f,.94f,false)]
    [TestCase(.04f,.51f,false)]
    public void ASlowingHipAndAHighHandCanWaitOneTickForQuiet(float speed,float wrist,bool expected)
    {
        var w=Begin(false,-.032f);
        var s=Calm;
        s.LeftProgress=.33f;
        s.Stable=false;
        s.Speed=.13f;
        for(int i=0;i<2;i++) w.Sense(s,true,.4f,0,-.03f,1,1);
        s.RightProgress=wrist;
        s.Speed=speed;
        w.Sense(s,true,.4f,0,-.03f,1,1);
        Assert.AreEqual(expected,w.Active);
        w.Sense(s,true,.4f,0,-.03f,1,1);
        Assert.False(w.Active);
    }

    [Test]
    public void NearPointerPrivacyAndDeadlineHavePrecedence()
    {
        for (int reason=0;reason<6;++reason)
        {
            var w=Begin(true);
            var s=Calm;
            s.Revoked=reason==1;
            s.Walking=reason==2;
            s.Free=reason!=3;
            if(reason==4) s.Sense=new M14Sense(false,.2f,.9f);
            w.Sense(s,reason!=0,reason==5 ? .96f : .2f,reason==4 ? .54f : 0,.03f,1,1);
            Assert.IsFalse(w.Active);
        }
    }

    [Test]
    public void RealWristArrivalLetsEyesCloseAndAChangeWakesHer()
    {
        var w=Begin(false);
        var s=Calm;
        s.LeftProgress=.95f;
        s.RightProgress=.54f;
        float most=0;
        for(int i=0; i<170 && w.Active; ++i)
        {
            w.Sense(s,true,.6f,0,.02f,1,1);
            w.Observe(Vector2.zero,false);
            most=Mathf.Max(most,w.Closing);
        }
        Assert.Greater(most,.15f);
        w.Leave(true);
        Assert.Zero(w.Closing);
        Assert.IsFalse(w.Active);
    }

    [Test]
    public void InvalidArmSupportDoesNotEnterTheWorker()
    {
        var missing = new M18Plan {Brace=.3f,Focus=M18Focus.Hand,Side=1};
        Assert.Throws<InvalidDataException>(()=>new M18Goal(missing));
        missing.Reach=.8f;
        missing.Incline=.54f;
        Assert.Throws<InvalidDataException>(()=>new M18Goal(missing));
        missing.Pair=.8f;
        missing.Brace=float.NaN;
        Assert.Throws<InvalidDataException>(()=>new M18Goal(missing));
    }
}
#endif
