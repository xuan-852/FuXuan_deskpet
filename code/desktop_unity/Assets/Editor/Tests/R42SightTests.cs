#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;

public class R42SightTests
{
    [TestCase(22f, 7f)]
    [TestCase(-36f, 8f)]
    [TestCase(13f, -3f)]
    public void ResidualTurnsTowardActualPointWithoutOversteering(float yaw,float pitch)
    {
        var target=Quaternion.Euler(pitch,yaw,0)*Vector3.back;
        var delta=R42Sight.Correction(Vector3.back,target,25);
        var moved=Quaternion.AngleAxis(delta.magnitude,delta.normalized)*Vector3.back;
        Assert.LessOrEqual(delta.magnitude,25.001f);
        Assert.Less(Vector3.Angle(moved,target),Vector3.Angle(Vector3.back,target));
    }
    [Test] public void NoTwistOnLossOrBehind()
    {
        foreach(var bad in new[]{Vector3.zero,Vector3.forward,new Vector3(float.NaN,1,0)})
            Assert.AreEqual(Vector3.zero,R42Sight.Correction(Vector3.back,bad,25));
    }
    [Test] public void BoundedMovementAndTimeBreak()
    {
        var one=R42Sight.Follow(Vector3.zero,Vector3.up*43,.05f,86,.02f);
        Assert.That(one.magnitude,Is.InRange(.1f,1.721f));
        Assert.AreEqual(Vector3.zero,R42Sight.Follow(one,one,.05f,86,.8f));
    }
    [Test] public void SweepMustFitActualArmAndFingers()
    {
        var d=Vector3.right;
        var arm=new R42Reach.Arm(Vector3.zero,d*.2f,d*.42f,d*.5f);
        Assert.Greater(arm.Margin(d*.45f,-d),0);
        Assert.Less(arm.Margin(d*.45f,d),0);
        Assert.Less(default(R42Reach.Arm).Margin(d,d),0);
    }
    [Test] public void EvidenceBelongsToAHandle()
    {
        Assert.Zero(R42Reach.Continue(.8f,false,true,.25f));
        Assert.AreEqual(.8f,R42Reach.Continue(.8f,true,true,.25f));
        Assert.That(R42Reach.Continue(.8f,true,false,.25f),Is.InRange(.1f,.79f));
    }
    [Test] public void ViewDistanceRespectsTheShorterArm()
    {
        var b=new R42Reach();
        Assert.Greater(b.Standoff(.5f),.5f);
        var arm=new R42Reach.Arm(Vector3.zero,.26f*Vector3.right,.48f*Vector3.right,.59f*Vector3.right);
        b.Left=arm;
        float one=b.Standoff(.5f);
        b.Right=arm;
        Assert.Greater(b.Standoff(.5f),one);
    }
    [Test] public void RepositionOnlyForForegroundObstruction()
    {
        var p=new Vector3(-.06f,-.06f,-.23f);
        Assert.Greater(R42Reach.Clearance(Vector3.zero,p,.5f,0,-1,1),0);
        Assert.Zero(R42Reach.Clearance(Vector3.zero,-p,.5f,0,-1,1));
        Assert.Zero(R42Reach.Clearance(Vector3.zero,p,.5f,0,-.18f,.15f));
        Assert.Zero(R42Reach.Clearance(Vector3.zero,p+Vector3.up,.5f,0,-1,1));
    }
    [Test] public void FartherSideFallbackHonoursAvailableWidth()
    {
        var p=new Vector3(-.06f,-.06f,-.23f);
        Assert.Less(R42Reach.Clearance(Vector3.zero,p,.5f,0,-1,.22f),0);
    }
}
#endif
