#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public class M21HandTests
{
    static M18Star Sweep(bool enabled, bool contacts=true,float dt=.04f)
    {
        var star=new M18Star();
        Vector3 chest=Vector3.up,head=1.35f*Vector3.up;
        Vector3 start=new Vector3(.24f,.961f,-.216f);
        void Step(float z)
        {
            Vector3 w=start-Vector3.right*.138f+z*Vector3.forward;
            var palm=new M21Hand(w,w+.072f*Vector3.right,
                w+.13f*Vector3.right+.02f*Vector3.up,w+.138f*Vector3.right,
                w+.125f*Vector3.right-.02f*Vector3.up);
            star.Step(dt,1,chest,head,w-.2f*Vector3.right,w,
                Vector3.left,Vector3.left*.9f,false,contacts,palmL:enabled?palm:default);
        }
        Step(-.074f);
        Step(.035f);
        return star;
    }

    [Test]
    public void FastFingertipContactBeyondWristCountsOnce()
    {
        var star=Sweep(true);
        Assert.That(star.Hits,Is.EqualTo(1));
        Assert.That(star.HitSide,Is.EqualTo(1));
        Assert.That(star.HitSegment,Is.GreaterThan(1));
        Assert.That(star.ImpactDelta.magnitude,Is.Positive);
        Assert.That(Sweep(false).Hits,Is.Zero);
        Assert.That(Sweep(true,false).Hits,Is.Zero);
        Assert.That(Sweep(true,true,.4f).Hits,Is.Zero);
    }

    [Test]
    public void GrazingAnArmOrTheWrongHandDoesNotMeanSuccess()
    {
        var p=new M18Plan { Focus=M18Focus.Object,Reach=.8f,Side=-1 };
        Assert.IsTrue(M21Hand.Intended(p,-1,1));
        Assert.IsFalse(M21Hand.Intended(p,-1,0));
        Assert.IsFalse(M21Hand.Intended(p,1,3));
        p.Pair=.5f;
        Assert.IsTrue(M21Hand.Intended(p,1,3));
        p.Reach=0;
        Assert.IsFalse(M21Hand.Intended(p,1,3));
    }

    [Test]
    public void WristGoalAndFeedbackReferToTheSamePatch()
    {
        var shoulder=new Vector3(.12f,.06f,0);
        var wrist=shoulder+Vector3.down*.4f;
        var measured=wrist+Vector3.down*.06f;
        var palm=new M21ReachOrigin(shoulder,wrist,measured);
        var goal=shoulder+Vector3.forward*.3f;
        Assert.That((goal-palm.WristGoal(goal)).z,Is.EqualTo(.0432f).Within(1e-5f));
        Assert.That(palm.WristGoal(goal).y,Is.EqualTo(goal.y).Within(1e-5f));
        Assert.That(palm.CentreOr(wrist),Is.EqualTo(Vector3.Lerp(wrist,measured,.72f)));
        Assert.That(palm.WristGoal(shoulder),Is.EqualTo(shoulder));
        Assert.That(default(M21ReachOrigin).WristGoal(goal),Is.EqualTo(goal));
        Assert.That(default(M21ReachOrigin).CentreOr(wrist),Is.EqualTo(wrist));
    }

    [Test]
    public void SupportIsLocalAndDoesNotPullTheArm()
    {
        var k=.06f*Vector3.up;
        var s=M21Proximity.Surface(Vector3.zero,k,k+.05f*Vector3.right);
        Assert.That(s.Weight,Is.GreaterThan(.9f));
        Assert.That(s.WristTarget,Is.EqualTo(Vector3.zero));
        Assert.That(s.SurfaceNormal.x,Is.EqualTo(-1).Within(.0001f));
        Assert.That(M21Proximity.Surface(Vector3.zero,k,k+.20f*Vector3.right).Weight,Is.Zero);
        Assert.That(M21Proximity.Surface(Vector3.zero,k,k).Weight,Is.Zero);
        Assert.IsFalse(new M21Hand(Vector3.zero,k,k,k,Vector3.one).Active);
    }
}
#endif
