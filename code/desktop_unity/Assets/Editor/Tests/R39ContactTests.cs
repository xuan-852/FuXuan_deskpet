#if UNITY_EDITOR
using System;
using UnityEngine;
using NUnit.Framework;

public sealed class R39ContactTests
{
    static readonly Vector3 Left = new Vector3(-.09f,.03f,.005f);
    static readonly Vector3 Right = new Vector3(.09f,.03f,-.003f);

    [Test]
    public void OnlyObservedTipMayWriteAndOnlyOncePerFrame()
    {
        var c=new R39Canvas(new[]{Left,Right});
        c.Observe(1,Left,true,true,.016f);
        Assert.That(c.Goal,Is.EqualTo(Left));
        Assert.That(c.Count,Is.Zero);
        Assert.That(c.Observe(2,Right,true,true,.016f),Is.EqualTo(1));
        Assert.That(c.Filled(0),Is.False);
        Assert.That(c.Filled(1),Is.True);
        Assert.That(c.Observe(2,Left,true,true,.02f),Is.Zero);
        Assert.That(c.Observe(1,Left,true,true,.02f),Is.Zero);
        Assert.That(c.Count,Is.EqualTo(1));
    }

    [Test]
    public void NoWriteThroughDepthOrDuringLossOfOwnership()
    {
        var c=new R39Canvas(new[]{Right,Left});
        c.Observe(1,Right,true,true,.016f);
        c.Observe(2,Right+Vector3.forward*.019f,true,true,.016f);
        c.Observe(3,Right,false,true,.016f);
        c.Observe(4,Right,true,false,.016f);
        c.Observe(5,new Vector3(float.NaN,0,0),true,true,.016f);
        Assert.That(c.Count,Is.Zero);
        Assert.That(c.Target,Is.EqualTo(-1));
        c.Observe(6,Right,true,true,.016f);
        c.Observe(7,Right+Vector3.back*.011f,true,true,.016f);
        Assert.That(c.Count,Is.EqualTo(1));
        Assert.That(c.MaxHit,Is.InRange(.0109f,.0111f));
    }

    [Test]
    public void NoAutomaticCompletionWhenPenIsOutOfRange()
    {
        var c=new R39Canvas(new[]{Left,Right});
        for(int i=0;i<9600;i++) c.Observe(i,Vector3.down,true,true,.017f);
        Assert.That(c.Exhausted,Is.True);
        Assert.That(c.Retries,Is.GreaterThan(0));
        Assert.That(c.Done,Is.False);
        Assert.That(c.Count,Is.Zero);
    }

    [Test]
    public void SuccessfulStrokeReopensPreviouslyBlockedPatches()
    {
        var c=new R39Canvas(new[]{Left,Right});
        var far=Left+new Vector3(0,-.025f,0);
        int i=0;
        for(;i<120 && c.Retries<2;i++) c.Observe(i,far,true,true,.08f);
        Assert.That(c.Count,Is.Zero);
        Assert.That(c.Retries,Is.EqualTo(2));
        Assert.That(c.Goal,Is.EqualTo(Right));
        Assert.That(c.Observe(i++,Right,true,true,.02f),Is.EqualTo(1));
        Assert.That(c.Exhausted,Is.False);
        Assert.That(c.Goal,Is.EqualTo(Left));
        Assert.That(c.Observe(i,Left,true,true,.02f),Is.EqualTo(1));
        Assert.That(c.Done,Is.True);
    }

    [Test]
    public void ResumeUsesRemainingShapeAndCurrentFinger()
    {
        var c=new R39Canvas(new[]{Left,Right,Vector3.zero});
        c.Observe(1,Left,true,true,.02f);
        c.Observe(2,Left,true,true,.02f);
        Assert.That(c.Goal,Is.EqualTo(Vector3.zero));
        c.Observe(3,Right,false,true,.02f);
        c.Observe(4,Right,true,true,.02f);
        Assert.That(c.Filled(0),Is.True);
        Assert.That(c.Goal,Is.EqualTo(Right));
        Assert.That(c.Count,Is.EqualTo(1));
    }

    [Test]
    public void SymmetricGoalsDoNotDependOnSourceOrder()
    {
        var a=new R39Canvas(new[]{Vector3.left,Vector3.right});
        var b=new R39Canvas(new[]{Vector3.right,Vector3.left});
        a.Observe(1,Vector3.zero,true,true,.02f);
        b.Observe(1,Vector3.zero,true,true,.02f);
        Assert.That(a.Goal,Is.EqualTo(b.Goal));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void IdealPenReplayIndependentOfPointOrder(bool moon)
    {
        var type=typeof(R39Canvas).Assembly.GetType("R39Ink",true);
        var pts=(Vector3[])type.GetMethod("Outline").Invoke(null,new object[]{moon});
        var a=new R39Canvas(pts);
        Array.Reverse(pts);
        var b=new R39Canvas(pts);
        var pen=new Vector3(-.34f,-.27f,.1f);
        for(int i=0;i<12000 && !a.Done;i++)
        {
            a.Observe(i,pen,true,true,.02f);
            b.Observe(i,pen,true,true,.02f);
            Assert.That(a.Goal,Is.EqualTo(b.Goal));
            Assert.That(a.Count,Is.EqualTo(b.Count));
            pen=Vector3.MoveTowards(pen,a.Goal,.0018f);
        }
        Assert.That(a.Count,Is.EqualTo(pts.Length));
        Assert.That(a.MaxHit,Is.LessThanOrEqualTo(R39Canvas.Radius));
    }

    [Test]
    public void RejectInvalidGeometry()
    {
        Assert.Throws<ArgumentException>(()=>new R39Canvas(Array.Empty<Vector3>()));
        Assert.Throws<ArgumentException>(()=>new R39Canvas(new[]{new Vector3(float.NaN,0,0)}));
    }
}
#endif
