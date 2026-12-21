#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public class RoomAttentionTests
{
    sealed class Surface : IStudySurface
    {
        internal int reads;
        internal float value=1;
        internal Vector2 point=new Vector2(.1f,.4f);
        public float Sample(int id) { ++reads; return value; }
        public Vector2 Anchor(int id) => point;
    }

    static RoomAttention Begin(int id)
    {
        var mind=new RoomAttention(12);
        mind.Begin(.25f,true,1);
        mind.Bid(id,new Vector2(.1f,.4f),.6f,.93f);
        Assert.True(mind.Choose());
        return mind;
    }
    static void Look(RoomAttention mind,long epoch,double t,float angle=12)
    {
        for (int i=0;i<5;i++)
            mind.Witness(t+.035*i,epoch,Vector2.right,Vector2.right*11,Vector2.right*13.5f,angle);
    }

    [TestCase(0)]
    [TestCase(7)]
    [TestCase(11)]
    public void UnseenChangeWaitsForNewAuthorityAndActualPose(int slot)
    {
        var surface=new Surface();
        var m=Begin(slot);
        Assert.False(m.Observe(.15,1,surface));
        Look(m,1,0);
        Assert.True(m.Observe(.15,1,surface));
        Assert.AreEqual(1,m.Expected);
        Look(m,1,1);
        m.Interrupt(57,.6f,.8f);
        surface.value=0;
        surface.point=Vector2.one;
        m.Begin(.25f,false,1);
        Assert.False(m.Observe(1.15,1,surface));
        Look(m,1,2);
        Assert.False(m.Observe(2.15,2,surface));
        Look(m,2,3,84);
        Assert.False(m.Observe(3.15,2,surface));
        Look(m,2,4);
        Assert.False(m.Observe(4.4,2,surface));
        Assert.AreEqual(1,surface.reads);
        Assert.AreEqual(1,m.Expected);
        Assert.Zero(m.Difference);
        Assert.AreNotEqual(surface.point,m.Point);
        Assert.Zero(m.Interest);
        m.Begin(.25f,true,1);
        Look(m,2,5);
        Assert.True(m.Observe(5.15,2,surface));
        Assert.AreEqual(-1,m.Difference);
        Assert.AreEqual(0,m.Expected);
        Assert.AreEqual(surface.point,m.Point);
        Assert.False(m.Observe(5.16,2,surface));
        Assert.AreEqual(2,surface.reads);
        m.Clear();
        Assert.AreEqual(-1,m.Target);
        Assert.Zero(m.Carry.Retention);
        Assert.Zero(m.Carry.Yaw);
    }

    [Test]
    public void CandidateCompetitionIsSpatialAndUnfinishedWorkExpires()
    {
        var m=new RoomAttention(20);
        m.Begin(.25f,true,.5f);
        m.Bid(1,Vector2.left,2,1);
        m.Bid(16,Vector2.right,.3f,1);
        Assert.True(m.Choose());
        Assert.AreEqual(16,m.Target);
        m.Interrupt(-60,.7f,.8f);
        for(int i=0;i<120;i++) m.Begin(.25f,false,.5f);
        Assert.AreEqual(-1,m.Target);
        Assert.False(m.Choose());
    }

    [TestCase(1f,true)]
    [TestCase(.05f,true)]
    [TestCase(.05f,false)]
    public void RevisionUsesEvidenceAndRecentCompany(float after,bool called)
    {
        var m=Begin(8);
        var surface=new Surface();
        Look(m,1,0);
        Assert.True(m.Observe(.15,1,surface));
        if(called) m.Interrupt(-45,.6f,.8f);
        surface.value=after;
        for(int i=0;i<5;i++)
        {
            m.Begin(.25f,true,.6f);
            Look(m,2,i+1);
            Assert.True(m.Observe(i+1.15,2,surface));
            if (i==0) Assert.Zero(m.SocialBid);
        }
        Assert.AreEqual(after<.2f,m.Interest<.1f);
        Assert.AreEqual(after<.2f && called,m.SocialBid>.29f);
    }

    [Test]
    public void NearTieCannotFlipTheGazeBackOnTheNextTick()
    {
        var m=Begin(6);
        var surface=new Surface();
        Look(m,1,0);
        Assert.True(m.Observe(.15,1,surface));
        m.Interrupt(35,.5f,.8f);
        surface.value=0;
        for(int i=1;i<=3;i++)
        {
            m.Begin(.25f,true,1);
            Look(m,2,i);
            Assert.True(m.Observe(i+.15,2,surface));
        }
        Assert.True(m.PreferCompany(1));
        m.Begin(.25f,true,0);
        Assert.True(m.PreferCompany(0));
        m.Begin(.25f,false,1);
        Assert.False(m.PreferCompany(1));
    }

    [Test]
    public void CarryCannotInventDirectionOrSurviveRevocation()
    {
        var a=new AttentionCarry();
        var b=new AttentionCarry();
        a.Capture(0,1,1);
        Assert.Zero(a.Yaw);
        a.Capture(68,0,0);
        Assert.Zero(a.Yaw);
        a.Capture(68,.3f,.8f);
        b.Capture(-68,.3f,.8f);
        Assert.Greater(a.Yaw,0);
        Assert.AreEqual(a.Yaw,-b.Yaw,.001f);
        for (int i=0;i<60;i++) a.Step(1f/60,.5f,0);
        b.Step(1,.5f,0);
        Assert.AreEqual(a.Yaw,-b.Yaw,.001f);
        b.Step(.25f,1,1);
        Assert.Greater(b.Surprise,.8f);
        Assert.Less(b.Retention,a.Retention);
        b.Clear();
        Assert.Zero(b.Surprise);
        Assert.Zero(b.Retention);
        Assert.Zero(b.Yaw);
    }
}
#endif
