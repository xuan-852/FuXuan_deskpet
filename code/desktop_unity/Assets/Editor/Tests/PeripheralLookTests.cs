using NUnit.Framework;
using UnityEngine;

public sealed class PeripheralLookTests
{
    readonly Vector3 right = new Vector3(.55f,.08f,-.62f);

    [Test]
    public void SampleRequiresCurrentAuthorityFreshnessAndVisibleGeometry()
    {
        var q = new PeripheralPoint(right,1,1.5,9);
        Assert.That(q.TryBearing(default,1.10,9,out var angle));
        Assert.That(angle.x,Is.InRange(-42f,-41f));
        Assert.That(angle.y,Is.LessThan(0));
        Assert.IsFalse(q.TryBearing(default,1.1,10,out _));
        Assert.IsFalse(q.TryBearing(default,.99,9,out _));
        Assert.IsFalse(q.TryBearing(default,1.31,9,out _));
        Assert.IsFalse(new PeripheralPoint(right,1,1.1,9).TryBearing(default,1.1,9,out _));
        foreach (var x in new[]{Vector3.zero,Vector3.forward,new Vector3(1,0,-.2f),
            new Vector3(0,float.NaN,-1),new Vector3(0,0,float.NegativeInfinity)})
            Assert.IsFalse(new PeripheralPoint(x,1,2,9).TryBearing(default,1,9,out _));
    }

    static void Tick(PeripheralResponse state, Vector3? target, float dt = .02f,
        long epoch = 1, bool permission = true)
    {
        PeripheralPoint? point = target.HasValue ?
            new PeripheralPoint(target.Value,0,.15,epoch) : (PeripheralPoint?)null;
        state.Step(point,default,state.Head,state.Aim-state.Head,0,epoch,permission,dt);
    }

    [Test]
    public void GlintExpiresBeforeFollow()
    {
        var r = new PeripheralResponse();
        for (int i=0; i<4; ++i) Tick(r,right);
        Assert.AreEqual(-1f,r.EyeDrive(default).x);
        Assert.AreEqual(Vector2.zero,r.Head);
        Tick(r,null);
        Assert.IsFalse(r.Seeing);
        Assert.AreEqual(0,r.Load);
        Assert.AreEqual(0,r.Wrist);
        Assert.AreEqual(0,r.EyeDrive(default).x);
    }

    [TestCase(.01f)]
    [TestCase(.033333f)]
    [TestCase(.05f)]
    public void MeasuredPointDrivesSerialFollowThenReturn(float dt)
    {
        var r = new PeripheralResponse();
        int h=-1,c=-1,e=-1,w=-1;
        for (int i=0; i<2/dt; ++i)
        {
            Tick(r,right,dt);
            if (h<0 && r.Head.x < -3) h=i;
            if (c<0 && r.Torso.x < -3) c=i;
            if (e<0 && r.Elbow > .1f) e=i;
            if (w<0 && r.Wrist > .1f) w=i;
        }
        Assert.IsTrue(h>0 && c>h && e>c && w>e);
        Assert.Greater(r.Dwell,1f);
        Assert.That(r.Head.x,Is.InRange(-35f,-33f));
        Assert.That(r.EyeDrive(r.Head).x,Is.InRange(-.8f,-.5f));
        Tick(r,null,dt);
        Assert.IsFalse(r.Seeing);
        Assert.That(r.Wrist,Is.GreaterThan(.6f));
        for (int i=0; i<3/dt; ++i) Tick(r,null,dt);
        Assert.Less(r.Head.magnitude+r.Load+Mathf.Abs(r.Wrist),.001f);
    }

    [Test]
    public void LeftPointChangesSideAndAuthorityLossRevokesEveryJoint()
    {
        var r = new PeripheralResponse();
        for (int i=0; i<60; ++i) Tick(r,right);
        Assert.Less(r.Head.x,-30);
        for (int i=0; i<80; ++i) Tick(r,new Vector3(-right.x,right.y,right.z));
        Assert.Greater(r.Head.x,30);
        Assert.Less(r.Wrist,-.5f);
        Tick(r,right,epoch:2);
        Assert.AreEqual(0,r.Weight);
        Assert.AreEqual(0,r.Wrist);
        Tick(r,right,epoch:1);
        Assert.IsFalse(r.Seeing);
        for (int i=0; i<60; ++i) Tick(r,right,epoch:2);
        Tick(r,right,epoch:2,permission:false);
        Assert.AreEqual(Vector2.zero,r.Aim);
        Assert.AreEqual(0,r.Weight);
        Assert.AreEqual(0,r.Wrist);
        Tick(r,right,.25f,epoch:2);
        Assert.IsFalse(r.Seeing);
    }

    [Test]
    public void ReleasingTrackedHandSeedsOnlyThePreviouslyVisibleRoll()
    {
        float old = 24.48f;
        float seed = MotionSynergyLayer.WristSeed(old,0f,1f);
        Assert.AreEqual(0,seed);
        Assert.Less(Mathf.Lerp(seed,old,1-Mathf.Exp(-12f/60)),5f);
        Assert.AreEqual(-old*.25f,MotionSynergyLayer.WristSeed(-old,.25f,.5f)*.5f);
        Assert.AreEqual(old,MotionSynergyLayer.WristSeed(old,1f,1f));
        Assert.AreEqual(old,MotionSynergyLayer.WristSeed(old,1f,.1f));
        Assert.AreEqual(old,MotionSynergyLayer.WristSeed(old,0f,0f));
    }

    [Test]
    public void ContactAndCallKeepDefaultHandPath()
    {
        Assert.AreEqual(1f,MotionSynergyLayer.FreeWrist(0,0,0,false));
        Assert.AreEqual(0f,MotionSynergyLayer.FreeWrist(1,0,0,false));
        Assert.AreEqual(.25f,MotionSynergyLayer.FreeWrist(.75f,0,0,false));
        Assert.AreEqual(1f,MotionSynergyLayer.FreeWrist(1,.01f,0,false));
        Assert.AreEqual(1f,MotionSynergyLayer.FreeWrist(1,0,.04f,false));
        Assert.AreEqual(1f,MotionSynergyLayer.FreeWrist(1,0,0,true));
        Assert.AreEqual(1f,MotionSynergyLayer.FreeWrist(float.NaN,0,0,false));
    }
}
