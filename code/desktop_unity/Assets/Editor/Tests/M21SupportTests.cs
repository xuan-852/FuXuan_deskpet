using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public class M21SupportTests
{
    static Pose At(float x,float y=0,float yaw=0) =>
        new Pose(new Vector3(x,y,0),Quaternion.Euler(0,yaw,0));

    [Test]
    public void HandoffRequiresFreshFootMeasurementsAndQuietTime()
    {
        var b=new M15Balance();
        for(int i=0;i<20;i++)
        {
            b.Observe(Vector3.right*.05f,Vector3.right*.1f,Vector3.left*.1f,.25f);
            b.Update(true,true,0,0,false,1);
            b.RoomToMove(default);
        }
        Assert.IsTrue(b.Eligible);
        Assert.IsTrue(b.RoomToMove(default));
        Assert.AreNotEqual(0f,b.Measured);
        b.Reset();
        Assert.IsFalse(b.Eligible);
        Assert.IsFalse(b.RoomToMove(default));
        Assert.AreEqual(0f,b.Measured);
        Assert.AreEqual(0f,b.GoalMetres);
        for(int i=0;i<4;i++) b.Update(true,true,0,0,false,0);
        Assert.IsFalse(b.Eligible);
        for(int i=0;i<3;i++)
        {
            b.Observe(Vector3.zero,Vector3.right*.1f,Vector3.left*.1f,.25f);
            b.Update(true,true,0,0,false,0);
        }
        Assert.IsTrue(b.Eligible);
        Assert.AreEqual(0f,b.GoalMetres);
    }

    [Test]
    public void PredictionAcknowledgementDoesNotPlantDuringTheTurn()
    {
        var gate=new M15Balance.FacingGate();
        const float dt=1f/30;
        Assert.IsTrue(gate.Ready(0,0,dt));
        gate.Begin();
        for(int i=0;i<20;i++) Assert.IsFalse(gate.Ready(53,0,dt));
        for(int i=0;i<24;i++) Assert.IsFalse(gate.Ready(48-2*i,2,dt));
        for(int i=0;i<6;i++) Assert.IsFalse(gate.Ready(.5f,.01f,dt));
        Assert.IsTrue(gate.Ready(.5f,.01f,dt));
        Assert.IsTrue(gate.Ready(15,2,dt));
    }

    [Test]
    public void BentKneeDoesNotRebaseAtFiftyMillimetres()
    {
        var foot=new M15Balance.FootPlant();
        foot.Resolve(At(.095f),.70f,.033f,true);
        foreach(float x in new[]{.142f,.1449f,.1451f,.147f,.196f,.106f})
        {
            float weight=foot.Resolve(At(x,.003f,9),.70f,.033f,false);
            Assert.That(weight,Is.EqualTo(1));
            Assert.That(foot.Anchor.position.x,Is.EqualTo(.095f).Within(1e-6f));
        }
    }

    [TestCase(.053f,.04f,0f)]
    [TestCase(.16f,.01f,0f)]
    [TestCase(.02f,0f,71f)]
    public void ReleaseBeforeReplantEvenIfThresholdReverses(float x,float y,float yaw)
    {
        var foot=new M15Balance.FootPlant();
        foot.Resolve(At(0),.7f,.033f,true);
        float prev=1;
        for(int i=0;i<12 && prev>0;i++)
        {
            float w=foot.Resolve(i==0 ? At(x,y,yaw) : At(.02f),.7f,.025f,false);
            Assert.That(w,Is.LessThan(prev));
            Assert.That(prev-w,Is.LessThanOrEqualTo(.126f));
            Assert.That(foot.Anchor.position.x,Is.Zero);
            prev=w;
        }
        Assert.That(prev,Is.Zero);
        Assert.That(foot.Resolve(At(.02f),.7f,.033f,false),Is.EqualTo(1));
        Assert.That(foot.Anchor.position.x,Is.EqualTo(.02f).Within(1e-6f));
    }
}
