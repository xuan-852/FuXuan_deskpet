#if UNITY_EDITOR
using NUnit.Framework;
using System;
using UnityEngine;

public sealed class R40OrbitTests
{
    static readonly Vector3 Support=new Vector3(0,-.135f,0);
    static readonly Vector3 Exhibit=new Vector3(.9f,.02f,-.42f);
    const float Delta=.02f;
    static void Step(R40Orbit f, int frame, Vector3 tip, bool allowed=true, bool solved=true)
        =>f.Observe(frame,tip,Support,allowed,solved,Delta,Exhibit,.63f);

    static R40Orbit Ready(bool reverse=false)
    {
        var f=new R40Orbit(new[]{Vector3.zero},Vector3.zero,reverse);
        Step(f,0,Vector3.zero);
        Step(f,1,Vector3.zero);
        Assert.That(f.State,Is.EqualTo(R40Orbit.Task.Approach));
        Step(f,2,f.Goal);
        Assert.That(f.State,Is.EqualTo(R40Orbit.Task.Stroke));
        return f;
    }
    static Vector3 Rim(float angle,bool reverse=false)
    {
        float a=(reverse?-1:1)*(angle-.91f);
        return new Vector3(-.130f*Mathf.Cos(a),.133f*Mathf.Sin(a),-.076f);
    }
    static R40Orbit Swept(bool reverse=false)
    {
        var f=Ready(reverse);
        for(int i=1;i<=40;i++) Step(f,i+2,Rim(.04f*i,reverse));
        Assert.That(f.State,Is.EqualTo(R40Orbit.Task.Open));
        return f;
    }

    [Test]
    public void FullArtworkIsAVolumeAndOrderingCarriesNoControl()
    {
        var type=typeof(R40Orbit).Assembly.GetType("R40Orrery",true);
        using(var renderer=(IDisposable)Activator.CreateInstance(type))
        {
            var p=(Vector3[])type.GetProperty("Points").GetValue(renderer);
            var a=new R40Orbit(p,Vector3.zero,false);
            Array.Reverse(p);
            var b=new R40Orbit(p,Vector3.zero,false);
            Vector3 pen=new Vector3(-.36f,-.27f,0);
            var bounds=new Bounds();
            foreach(var point in p) bounds.Encapsulate(point);
            Assert.That(bounds.size.z,Is.GreaterThan(1f));
            for(int i=0;i<10000 && a.State==R40Orbit.Task.Gather;i++)
            {
                Step(a,i,pen);
                Step(b,i,pen);
                Assert.That(a.Goal,Is.EqualTo(b.Goal));
                Assert.That(a.Count,Is.EqualTo(b.Count));
                pen=Vector3.MoveTowards(pen,a.Goal,.004f);
            }
            Assert.That(a.Count,Is.EqualTo(p.Length));
        }
    }

    [Test]
    public void PalmAloneOrWrongDepthCannotLightTheFarSide()
    {
        var f=new R40Orbit(new[]{Vector3.back,Vector3.forward},Vector3.zero,false);
        Step(f,1,Vector3.back*.15f);
        Step(f,2,Vector3.back*.15f,true,false);
        Assert.That(f.Count,Is.Zero);
        Step(f,3,Vector3.back*.15f);
        Step(f,4,Vector3.back*.15f);
        Step(f,4,Vector3.forward*.15f);
        Assert.That(f.Count,Is.EqualTo(1));
    }

    [Test]
    public void LeavingTheWholeVolumeDoesNotBlackListTheRemainingPoints()
    {
        var f=new R40Orbit(new[]{Vector3.left,Vector3.right},Vector3.zero,false);
        Step(f,0,Vector3.left*.15f);
        Step(f,1,Vector3.left*.15f);
        for(int i=2;i<402;i++) Step(f,i,Vector3.left*.46f);
        Assert.That(f.State,Is.EqualTo(R40Orbit.Task.Gather));
        Assert.That(f.Count,Is.EqualTo(1));
        Assert.That(f.Retries,Is.Zero);
        Step(f,402,Vector3.right*.15f);
        Assert.That(f.Count,Is.EqualTo(2));
    }

    [Test]
    public void PermanentlyMissingToolDoesNotPursueInkForever()
    {
        var f=new R40Orbit(new[]{Vector3.right},Vector3.zero,false);
        for(int i=0;i<650;i++) Step(f,i,Vector3.left*.46f);
        Assert.That(f.State,Is.EqualTo(R40Orbit.Task.Rest));
        Assert.That(f.Count,Is.Zero);
    }

    [Test]
    public void IdleAndRadialMotionNeverStartSpin()
    {
        var f=Ready();
        for(int i=3;i<78;i++) Step(f,i,Rim(0)*(i%2==0?1f:1.04f));
        Assert.That(f.Travel,Is.LessThan(.0001f));
        Assert.That(f.Radius,Is.EqualTo(R40Orbit.Small));
    }

    [Test]
    public void TeleportAndResumingAfterPauseCannotInjectTorque()
    {
        var f=Ready();
        Step(f,3,Rim(1.4f));
        Step(f,4,Rim(.5f),false);
        Step(f,5,Rim(.56f));
        Assert.That(f.Travel,Is.Zero);
        Assert.That(f.Impulse,Is.EqualTo(Vector3.zero));
    }

    [Test]
    public void ReversingStrokeReversesAngularMomentum()
    {
        var a=Swept();
        var b=Swept(true);
        Assert.That(a.Spin.z*b.Spin.z,Is.LessThan(-.1f));
        Assert.That(a.Spin.x*b.Spin.x,Is.LessThan(0));
    }

    [Test]
    public void DisplayRequiresAnActualSpanAndReleasedObjectCoasts()
    {
        var f=Swept();
        Step(f,43,Rim(1.61f));
        Assert.That(f.State,Is.EqualTo(R40Orbit.Task.Open));
        Step(f,44,Vector3.left*.56f);
        Assert.That(f.State,Is.EqualTo(R40Orbit.Task.Show));
        var speed=f.Spin.magnitude;
        float old=f.Travel;
        for(int i=45;i<380;i++) Step(f,i,Vector3.up*2,true,false);
        Assert.That(f.Travel,Is.GreaterThan(old+.1f));
        Assert.That(f.Spin.magnitude,Is.LessThan(speed));
        Assert.That(f.Impulse,Is.EqualTo(Vector3.zero));
        Assert.That(Vector3.Distance(f.Centre,Exhibit),Is.LessThan(.002f));
        Assert.That(f.Radius,Is.EqualTo(.63f).Within(.002f));
    }

    [Test]
    public void DroppedHandCannotBeMistakenForAnInvitation()
    {
        var f=Swept();
        Step(f,43,new Vector3(-.45f,-.33f,.1f));
        Assert.That(f.State,Is.EqualTo(R40Orbit.Task.Open));
        Step(f,44,Vector3.zero,false,false);
        Step(f,45,Vector3.left*.56f);
        Assert.That(f.State,Is.EqualTo(R40Orbit.Task.Approach));
        Assert.That(f.Opened,Is.Zero);
        Assert.That(f.Radius,Is.EqualTo(R40Orbit.Small));
    }

    [Test]
    public void InvalidExhibitSpaceReleasesControl()
    {
        var f=Swept();
        Step(f,43,Vector3.left*.56f);
        f.Observe(44,Vector3.zero,Support,true,false,Delta,Vector3.zero,float.NaN);
        Assert.That(f.State,Is.EqualTo(R40Orbit.Task.Rest));
    }

    [Test]
    public void RejectInvalidOrUnboundedVolumes()
    {
        Assert.Throws<ArgumentException>(()=>new R40Orbit(Array.Empty<Vector3>(),Vector3.zero,false));
        Assert.Throws<ArgumentException>(()=>new R40Orbit(new[]{Vector3.one},Vector3.zero,false));
    }
}
#endif
