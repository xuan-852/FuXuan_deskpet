#if UNITY_EDITOR
using System;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using Draft = FxRuntime.PlanDraft;
using Frame = FxRuntime.PlanFrame;

public sealed class R38WorkshopTests
{
    delegate void Propose(Frame f,ref Draft d,Vector2 projected);
    Propose propose;
    Action<Vector3,Vector3,float> observe;
    Func<float> bloom, detail;
    Func<bool> active;
    static readonly Vector3 Hold = new Vector3(.3f,0,-.18f);
    static readonly Vector3 Low = new Vector3(.16f,-.43f,0);

    [SetUp]
    public void Prepare()
    {
        var type = typeof(FxRuntime).Assembly.GetType("R38Workshop",true);
        var studio = Activator.CreateInstance(type,true);
        propose = (Propose)Delegate.CreateDelegate(typeof(Propose),studio,type.GetMethod("Propose"));
        observe = (Action<Vector3,Vector3,float>)Delegate.CreateDelegate(
            typeof(Action<Vector3,Vector3,float>),studio,type.GetMethod("Observe"));
        Func<T> Read<T>(string name) => (Func<T>)Delegate.CreateDelegate(
            typeof(Func<T>),studio,type.GetProperty(name).GetMethod);
        bloom=Read<float>("Bloom");
        detail=Read<float>("Revise");
        active=Read<bool>("Active");
    }

    Draft Goal(bool revoked=false)
    {
        var sense = new M18Input { Free=true,Stable=true,Revoked=revoked };
        var frame = new Frame(default,default,sense,sense,default,default,default,default,
            true,true,true,false,0,200,294,0,0);
        var d = new Draft();
        propose(frame,ref d,Vector2.one*.5f);
        return d;
    }
    void Sample(int seconds,Vector3 lead,Vector3 other)
    {
        for(int i=0;i<seconds*30;i++) observe(lead,other,1f/30);
    }

    [Test]
    public void GoalCannotReplaceMissingSupport()
    {
        Assert.Greater(Goal().Plan.Reach,0);
        Sample(16,Low,Low);
        Assert.AreEqual(0,bloom());
        Sample(8,Hold,Low);
        Assert.AreEqual(1,bloom(),.001);
        Sample(5,Low,Low);
        Assert.AreEqual(0,bloom());
    }

    [Test]
    public void RevisionRequiresTheFreeHandAndTheStudyEnds()
    {
        Goal();
        Sample(24,Hold,Low);
        Assert.AreEqual(0,detail());
        Sample(11,Hold,Hold);
        Assert.AreEqual(1,detail(),.001);
        Sample(32,Hold,Hold);
        Assert.IsFalse(active());
        Assert.AreEqual(0,Goal().Plan.Reach);
        Assert.AreEqual(0,bloom());
    }

    [Test]
    public void LosingAuthorityReleasesWithoutAnotherProposal()
    {
        Goal();
        Sample(10,Hold,Low);
        Assert.AreEqual(0,Goal(true).Plan.Reach);
        Sample(7,Hold,Hold);
        Assert.AreEqual(0,bloom());
        Assert.IsFalse(active());
    }
}
#endif
