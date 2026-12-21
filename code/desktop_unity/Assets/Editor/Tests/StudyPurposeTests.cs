#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public class StudyPurposeTests
{
    [Test]
    public void JumpsInClockAndFirstSightDoNotCompleteAnyStudy()
    {
        var memory=new StudyMemory(5);
        memory.Study(4,100,1,1);
        Assert.Zero(memory.Progress(4));
        memory.Discover(4,.2f);
        memory.Study(4,100,1,1);
        Assert.That(memory.Progress(4),Is.InRange(.01f,.15f));
        for (int i=0;i<80;i++) memory.Study(4,.25f,.3f,1);
        Assert.False(memory.Complete(4));
    }

    [TestCase(1)]
    [TestCase(4)]
    public void IdenticalSceneCarriesOnlyTheObservedConsequence(int id)
    {
        var a=new StudyMemory(6);
        var b=new StudyMemory(6);
        a.Discover(id,.15f);
        b.Discover(id,.15f);
        for (int n=0;n<18;n++)
        {
            a.Study(id,.25f,1,.5f);
            b.Study(id,.25f,n<6 ? 1 : 0,.5f);
        }
        a.Leave(id);
        b.Leave(id);
        Assert.True(a.Complete(id));
        Assert.False(b.Complete(id));
        Assert.Greater(b.Progress(id),.12f);
        a.Tick(51); b.Tick(51);
        Assert.Greater(b.Want(id,.5f,.6f,.1f),a.Want(id,.5f,.6f,.1f));
        Assert.AreEqual(a.Want(0,.5f,.6f,.1f),b.Want(0,.5f,.6f,.1f));
        a.Discover(id,.23f);
        Assert.True(a.Complete(id));
        a.Discover(id,.8f);
        Assert.False(a.Complete(id));
        Assert.Zero(a.Progress(id));
        Assert.Greater(a.Want(id,.7f,1,0),a.Want(id,.3f,0,1));
        b.Clear();
        Assert.Zero(b.Progress(id));
    }

    [TestCase(1,-1)]
    [TestCase(9,1)]
    public void AuthorityAndArmGateMotionAndReleaseReturnsTheSameObject(int id,int side)
    {
        var lift=new StudyLift();
        Vector2 initial=new Vector2(.5f+side*.3f,.26f);
        Vector2 palm=new Vector2(.5f+side*.05f,.43f);
        var head=new Vector2(.5f,.55f);
        lift.Request(id,side,.8f,0);
        lift.Advance(0,.02f,initial,palm,head,.1f,true);
        Assert.AreEqual(-1,lift.Payload);
        for (int i=0;i<175;i++)
        {
            lift.Request(id,side,.8f,i*.02f);
            lift.Advance(i*.02f,.02f,initial,palm,head,.61f,true);
        }
        Assert.AreEqual(id,lift.Payload);
        Assert.AreEqual(1,lift.Stability);
        Assert.Greater(lift.Position.y,palm.y);
        Assert.Greater((lift.Position.x-.5f)*side,.07f);
        lift.Release();
        lift.Advance(3.51f,.02f,initial,palm,head,.61f,false);
        Assert.Zero(lift.Stability);
        for(int i=0;i<180;i++) lift.Advance(3.53f+i*.02f,.02f,initial,palm,head,.61f,false);
        Assert.AreEqual(-1,lift.Payload);
        Assert.Zero(lift.Amount);
    }

    sealed class TestSurface : IStudySurface
    {
        public Vector2 Anchor(int id) => Vector2.one;
        public float sample=.6f;
        public float Sample(int id) => sample;
    }

    [Test]
    public void HiddenContentDoesNotInheritAContainerReceipt()
    {
        var c=new RoomAttention(7);
        c.EnableStudy();
        c.Begin(.25f,true,1);
        c.Consider(6,Vector2.left,.5f,1,true,.5f,.4f,0);
        Assert.True(c.Choose());
        for(int i=0;i<5;i++) c.Witness(i*.035,41,Vector2.right,Vector2.right*11,Vector2.right*13.5f,12);
        Assert.False(c.Observe(.15,41,new TestSurface { sample=float.NaN }));
        Assert.AreEqual(-1,c.Target);
        Assert.Zero(c.Memory.Confidence(6));
    }

    [Test]
    public void StaleEvidenceCanWinAGlanceAndNoMore()
    {
        var c=new RoomAttention(8);
        c.EnableStudy();
        c.Memory.Discover(4,.1f);
        for(int i=0;i<18;i++) c.Memory.Study(4,.25f,1,.6f);
        for(int i=0;i<1260;i++) c.Begin(.25f,true,.85f);
        c.Consider(4,Vector2.one,.8f,0,true,.85f,.6f,.2f);
        Assert.True(c.Choose());
        for(int i=0;i<5;i++) c.Witness(i*.035,41,Vector2.right,Vector2.right*11,Vector2.right*13.5f,12);
        Assert.True(c.Observe(.15,41,new TestSurface { sample=.1f }));
        Assert.True(c.Finished);
        Assert.Zero(c.Memory.Want(4,1,1,0));
        c.Begin(.25f,true,.85f);
        Assert.AreEqual(-1,c.Target);
    }

    [Test]
    public void OnlyAConfirmedImprovementTransfersToANewGoal()
    {
        var c=new RoomAttention(6);
        c.EnableStudy();
        c.Begin(.25f,true,1);
        c.Consider(5,Vector2.left,.5f,1,true,.5f,.4f,0);
        Assert.True(c.Choose());
        c.Examine(.25f,1,true,.5f);
        Assert.Zero(c.Practice);
        for(int i=0;i<5;i++) c.Witness(i*.035,41,Vector2.right,Vector2.right*11,Vector2.right*13.5f,12);
        Assert.True(c.Observe(.15,41,new TestSurface()));
        float original=c.ComfortableRange(.5f,0);
        c.Examine(.25f,.02f,false,.6f);
        c.Examine(.25f,1,true,.6f); // same receipt cannot be reused
        Assert.Zero(c.Practice);
        for(int j=1;j<=8;j++)
        {
            c.Begin(.25f,true,.5f);
            for(int i=0;i<5;i++) c.Witness(j+i*.035,41,Vector2.right,Vector2.right*11,Vector2.right*13.5f,12);
            Assert.True(c.Observe(j+.15,41,new TestSurface()));
            c.Examine(.25f,.98f,true,.6f);
        }
        Assert.Greater(c.ComfortableRange(.5f,0),original+.8f);
        Assert.Zero(c.Memory.Progress(2));
        c.Clear();
        Assert.Zero(c.Practice);
    }

    [Test]
    public void ObservedWorkHasPriorityOnlyWhileItStillTeachesSomething()
    {
        var c=new RoomAttention(5);
        c.EnableStudy();
        for(int i=0;i<20;i++) c.Begin(.25f,true,.4f);
        c.Memory.Discover(1,.2f);
        for (int i=0;i<20;i++) c.Memory.Study(1,.25f,1,.5f);
        c.Consider(1,Vector2.left,.15f,0,true,.4f,.6f,.2f);
        c.Consider(3,Vector2.right,1.7f,0,true,.4f,.6f,.2f);
        Assert.True(c.Choose());
        Assert.AreEqual(3,c.Target);
        Assert.True(c.Investigating);
        c.Clear();
        Assert.False(c.Memory.Complete(1));
    }
}
#endif
