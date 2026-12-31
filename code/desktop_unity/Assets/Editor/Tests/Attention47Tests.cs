#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

// The R47 planner previews once per decision. A preview can be ignored when
// another activity wins; only a matching commit may start a real gaze.
public sealed class Attention47Tests
{
    static ContextObservation Frame(double now, float? x = null, bool allowed = true,
        bool region = true, bool ready = true, long epoch = 1, bool flow = false,
        ContextEventKind geometry = ContextEventKind.None)
        => new ContextObservation(now, epoch, allowed, ready, true, .5f, 0, 1f / 63,
            flow, false, 0, 0, false, geometry, .6f, .4f, .25f, .3f,
            geometry == ContextEventKind.None ? 0 : .9f, visualFresh:x.HasValue,
            visualX:x.GetValueOrDefault(), visualY:.4f, visualStrength:.55f,
            visualAuthorized:region);

    static R45Attention Warm()
    {
        var a = new R45Attention();
        for (int i=0; i<8; i++)
            Assert.IsFalse(a.Preview47(Frame(i*.25),0,false,false));
        return a;
    }

    static M18Plan Commit(R45Attention a, long target, double now)
    {
        M18Plan plan = default;
        Assert.IsTrue(a.Commit47(ref plan,target,now));
        Assert.AreEqual(M18Focus.Horizon,plan.Look);
        Assert.AreEqual("glimpse",plan.Motive);
        Assert.IsTrue(plan.Desktop);
        Assert.AreEqual(0,plan.Step);
        Assert.AreEqual(0,plan.Reach);
        return plan;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NewHotspotsShareOneWarmupAndRespectTheNewSpotCooldown(bool flow)
    {
        var a = new R45Attention();
        int looks = 0;
        for (int i=0; i<=20; i++)
        {
            double t = i*.5;
            long target = 1+i;
            float x = i < 20 ? .3f : .7f;
            bool ready = a.Preview47(Frame(t,x,flow:flow),target,true,false);
            Assert.AreEqual(i==4 || i==20,ready,"pulse " + i);
            if (!ready) continue;
            Assert.IsFalse(a.Live(1,t));
            var plan=Commit(a,target,t);
            Assert.That(plan.X,Is.EqualTo(x).Within(.001f));
            looks++;
        }
        Assert.AreEqual(2,looks);
        Assert.AreEqual(0,a.WitnessCount,"Admission alone is not a pose receipt");
    }

    [Test]
    public void SilentTicksRetainSameSpotCooldownAndCannotReviveAnOldPulse()
    {
        var a=Warm();
        Assert.IsTrue(a.Preview47(Frame(2,.32f),1,true,false));
        Commit(a,1,2);
        a.Release47();
        Assert.IsFalse(a.Live(1,2.05));
        Assert.IsFalse(a.Preview47(Frame(2.25),2,true,false));
        for(int i=10; i<112; i++)
            Assert.IsFalse(a.Preview47(Frame(i*.25),0,false,false));
        Assert.IsTrue(a.Preview47(Frame(28,.32f),3,true,false));
        Commit(a,3,28);
    }

    [Test]
    public void LosingTheActivityVoteDoesNotSpendOrRedirectTheNextGlance()
    {
        var a=Warm();
        Assert.IsTrue(a.Preview47(Frame(2,.35f),21,true,false));
        Assert.IsFalse(a.IsPresenting);
        M18Plan wrong=default;
        Assert.IsFalse(a.Commit47(ref wrong,22,2));
        Assert.IsFalse(a.Commit47(ref wrong,21,2));
        Assert.IsFalse(a.Preview47(Frame(2.25),22,true,false));
        Assert.IsTrue(a.Preview47(Frame(2.5,.36f,geometry:ContextEventKind.WindowMove),23,true,false));
        var plan=Commit(a,23,2.5);
        Assert.AreEqual(ContextEventKind.VisualChange,a.ActiveKind);
        Assert.AreEqual(.36f,plan.X,.001f);
        Assert.IsFalse(a.Commit47(ref wrong,23,2.5),"The same tick cannot elect a second writer");
    }

    [Test]
    public void SameTickPrivacyWithdrawalCancelsPendingAndLiveWork()
    {
        var a=Warm();
        Assert.IsTrue(a.Preview47(Frame(2,.3f),11,true,false));
        Assert.IsFalse(a.Preview47(Frame(2,region:false),11,true,false));
        M18Plan plan=default;
        Assert.IsFalse(a.Commit47(ref plan,11,2));
        Assert.IsFalse(a.Preview47(Frame(2.25,.31f),12,true,false));
        Assert.AreEqual("warmup",a.Reason);
        a=Warm();
        Assert.IsTrue(a.Preview47(Frame(2,.3f),11,true,false));
        Commit(a,11,2);
        Assert.IsFalse(a.Preview47(Frame(2,allowed:false),0,false,false));
        Assert.IsFalse(a.Live(1,2));
        Assert.IsFalse(a.Preview47(Frame(2.25,.3f,epoch:2),12,true,false));
        Assert.AreEqual("warmup",a.Reason);
    }

    [Test]
    public void OnlyActualDwellCanProduceOneReceiptAndTargetLossEndsIt()
    {
        var a=Warm();
        Assert.IsTrue(a.Preview47(Frame(2,.32f),3,true,false));
        Commit(a,3,2);
        var aim = new Vector2(.4f,.2f);
        var eyes = new Vector2(4.4f,1.5f);
        var head = new Vector2(5.4f,1.7f);
        Assert.IsFalse(a.Witness(1,2.01,aim,Vector2.zero,Vector2.zero,true));
        Assert.IsFalse(a.Witness(1,2.04,aim,eyes,head,true));
        Assert.IsFalse(a.Witness(1,2.10,aim,eyes,head,true));
        Assert.IsTrue(a.Witness(1,2.16,aim,eyes,head,true));
        Assert.IsFalse(a.Witness(1,2.20,aim,eyes,head,true));
        Assert.IsFalse(a.Preview47(Frame(2.25,.34f),4,true,false));
        Assert.IsFalse(a.Witness(1,2.30,aim,eyes,head,true));
        Assert.AreEqual(1,a.WitnessCount);
    }

    [Test]
    public void ContinuedObservationCannotExtendItsEnvelopeOrOccupyABusyPose()
    {
        var a=Warm();
        for(int i=8;i<13;i++)
        {
            Assert.IsTrue(a.Preview47(Frame(i*.25,i%2==0 ? .33f : (float?)null),3,true,false));
            Commit(a,3,i*.25);
        }
        Assert.IsFalse(a.Live(1,3.25));
        Assert.IsFalse(a.Preview47(Frame(3.25,.33f),3,true,false));
        a=Warm();
        Assert.IsFalse(a.Preview47(Frame(2,.32f,ready:false),3,true,false));
        Assert.IsTrue(a.Preview47(Frame(2.25,.32f),3,true,false));
        var occupied=new M18Plan { Focus=M18Focus.Hand, Reach=.4f };
        Assert.IsFalse(a.Commit47(ref occupied,3,2.25));
        Assert.AreEqual(M18Focus.None,occupied.Look);
        Assert.AreEqual(.4f,occupied.Reach);
        Assert.IsFalse(a.IsPresenting);
    }
}
#endif
