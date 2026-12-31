#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;

public class R44ArcTests
{
    static readonly Vector3 Rest=new Vector3(.05f,-.26f,-.13f);
    static readonly Vector3 Target=new Vector3(.37f,.12f,-.26f);
    readonly R44Arc arc=new R44Arc();
    [SetUp] public void Reset()=>arc.Clear();

    [Test] public void StaysAtRestWithoutAGoal()
    {
        for(int i=0;i<100;i++) arc.Step(0,Target,Rest,Rest,.41f,true,true,.026f);
        Assert.IsFalse(arc.Live || arc.Returning || arc.Start);
        Assert.AreEqual(Vector3.zero,arc.Point);
    }

    [Test] public void LargerReachesTakeLongerAndCanChangeCourse()
    {
        var close=new R44Arc();
        for(int i=0;i<22;i++)
        {
            close.Step(1,Rest+.07f*Vector3.right,Rest,Rest,.41f,false,false,.025f);
            arc.Step(-1,Target,Rest,Rest,.41f,true,false,.025f);
        }
        Assert.AreEqual(1,close.Progress);
        Assert.Less(arc.Progress,.95f);
        Assert.Greater(arc.Cup,.95f);
        Assert.AreEqual(0,close.Cup);
        var newGoal=Target+Vector3.down*.085f;
        arc.Step(-1,newGoal,Rest,Rest,.41f,true,false,.025f);
        Assert.Less(arc.Point.y,Target.y);
        Assert.Greater(arc.Point.y,newGoal.y);
        for(int i=0;i<18;i++) arc.Step(-1,newGoal,Rest,Rest,.41f,true,true,.025f);
        Assert.Less(Vector3.Distance(arc.Point,newGoal),.001f);
        Assert.Greater(arc.Gather,.9f);
    }

    [Test] public void CannotHandOffAnOldGoal()
    {
        for(int i=0;i<29;i++) arc.Step(-1,Target,Rest,Rest,.41f,true,false,.025f);
        arc.Step(1,Target,Target,Rest,.41f,true,true,.025f);
        Assert.IsTrue(arc.Returning && arc.Release);
        Assert.IsFalse(arc.Live);
        Assert.AreEqual(Vector3.zero,arc.Point);
        for(int i=0;i<42;i++) arc.Step(0,Target,Target,Rest,.41f,true,false,.025f);
        Assert.AreEqual(0,arc.Side);
        Assert.AreEqual(0,arc.Gather);
        arc.Step(1,Rest,Rest,Rest,.41f,false,false,.025f);
        Assert.IsTrue(arc.Start);
        Assert.AreEqual(1,arc.Side);
        Assert.AreEqual(0,arc.Cup);
    }

    [Test] public void LostInputCannotMaintainContact()
    {
        for(int i=0;i<33;i++) arc.Step(1,Target,Rest,Rest,.41f,true,true,.023f);
        arc.Step(1,Target,Rest,Rest,.41f,true,true,.091f);
        Assert.IsFalse(arc.Live || arc.Returning);
        arc.Step(1,Target*float.NaN,Rest,Rest,.41f,false,false,.02f);
        Assert.AreEqual(0,arc.Side);
    }

    [Test] public void AConfirmedSurfaceStrokeCannotJumpToItsEndpoint()
    {
        for(int i=0;i<36;i++) arc.Step(1,Target,Rest,Rest,.41f,false,false,.025f);
        var end=Target+Vector3.right*.07f;
        for(int i=0;i<40;i++)
        {
            var before=arc.Point;
            arc.Step(1,end,Target,Rest,.41f,false,true,.025f);
            Assert.LessOrEqual(Vector3.Distance(arc.Point,before),.00513f);
            if(i<9) Assert.Greater(Vector3.Distance(arc.Point,end),.019f);
        }
        Assert.Less(Vector3.Distance(arc.Point,end),.001f);
    }

    [Test] public void ANewBidCanStartMidReturnWithoutInheritingTheLastContact()
    {
        for(int i=0;i<40;i++) arc.Step(1,Target,Rest,Rest,.41f,false,true,.025f);
        for(int i=0;i<31;i++) arc.Step(0,Target,Target,Rest,.41f,false,false,.025f,i>19);
        Assert.IsTrue(arc.Returning);
        var point=Target+.06f*Vector3.right;
        arc.Step(1,point,Rest,Rest,.41f,true,false,.025f);
        Assert.IsTrue(arc.Start && arc.Live && arc.Rejoined);
        Assert.AreEqual(0,arc.Gather);
        Assert.Less(arc.Progress,.10f);
        Assert.AreEqual(point,arc.Point);
    }

    [Test] public void InterestCannotHoldAnArmForeverOrCrossPreemption()
    {
        for(int i=0;i<32;i++) arc.Step(1,Target,Rest,Rest,.41f,false,true,.025f);
        for(int i=0;i<80;i++) arc.Step(0,Target,Target,Rest,.41f,false,false,.025f,true);
        Assert.AreEqual(0,arc.Side);
        for(int i=0;i<32;i++) arc.Step(1,Target,Rest,Rest,.41f,false,true,.025f);
        for(int i=0;i<24;i++) arc.Step(1,Target,Target,Rest,.41f,false,true,.025f,true,false);
        Assert.AreEqual(0,arc.Side);
        Assert.AreEqual(Vector3.zero,arc.Point);
    }

    [Test] public void IndependentOfDisplayRate()
    {
        var other=new R44Arc();
        for(int i=0;i<18;i++) arc.Step(1,Target,Rest,Rest,.41f,true,true,1f/30);
        for(int i=0;i<36;i++) other.Step(1,Target,Rest,Rest,.41f,true,true,1f/60);
        Assert.That(arc.Arrival,Is.EqualTo(other.Arrival).Within(.0001f));
        Assert.That(arc.Gather,Is.EqualTo(other.Gather).Within(.0001f));
    }
}
#endif
