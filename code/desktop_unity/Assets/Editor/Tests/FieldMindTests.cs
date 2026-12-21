#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class FieldMindTests
{
    static M18Input Body => new M18Input { Stable=true, Free=true, LeftProgress=.1f, RightProgress=.1f };
    static FieldSample State => new FieldSample
    {
        Left=new Vector2(.13f,-.21f), Right=new Vector2(-.13f,-.21f),
        Reserve=1, FreeLeft=.9f, FreeRight=.55f
    };
    FieldMind q;
    M18Input body;
    FieldSample f;
    double now;
    [SetUp] public void Start()
    {
        q=new FieldMind();body=Body;f=State;now=1;
    }

    M18Plan Observe(bool movement=true,bool witness=true,float level=.33f)
    {
        f.Point=new Vector3(.31f,movement ? .04f*Mathf.Sin((float)now*2) : .03f,level);
        f.Relative=f.Point;
        var p=new M18Plan();
        q.Tick(ref p,body,f,now,true);
        if (witness && p.Look==M18Focus.Horizon)
            for(int i=0;i<5;i++) q.Witness(now+i*.04,1,Vector2.right,Vector2.right*11,Vector2.right*13,true);
        now+=.25;
        return p;
    }

    [Test]
    public void AStaticFieldDoesNotPromptAReach()
    {
        for(int i=0;i<500;i++) Assert.Zero(Observe(false).Reach);
        Assert.Zero(q.Attempts);
    }

    [Test]
    public void NoCommitNoExperiment()
    {
        for(int i=0;i<95;i++) Assert.Zero(Observe(true,false).Reach);
        Assert.Zero(q.Attempts);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void AnInterruptionNeverCountsAsFeedback(int kind)
    {
        for(int i=0;i<40 && q.Choice<0;i++) Observe();
        Assert.GreaterOrEqual(q.Choice,0);
        if (kind==0) body.Revoked=true;
        if (kind==1) body.Sense=new M14Sense(true,0,0);
        if (kind==2) body.Free=false;
        if (kind==3) body.Away=true;
        Assert.Zero(Observe().Reach);
        Assert.False(q.Engaged);
        Assert.Zero(q.Attempts);
    }

    [Test]
    public void IndependentMotionDoesNotBecomeAnAbility()
    {
        bool single=false, both=false;
        for(int i=0;i<175;i++)
        {
            var p=Observe();
            f=State;
            if (p.Reach>0)
            {
                single|=p.Pair==0;
                both|=p.Pair>0;
                if (p.Side==1) f.Left+=Vector2.up*.22f;
                else f.Right+=Vector2.up*.22f;
            }
        }
        Assert.IsTrue(single && both);
        Assert.Zero(q.Repeatable);
        Assert.Zero(q.Uses);
        Assert.LessOrEqual(q.Attempts,4);
    }

    [Test]
    public void ConsistentOutcomeNeedsAnotherSuccessfulActionBeforeReuse()
    {
        int active=0;
        bool asked=false;
        for(int i=0;i<240 && q.Uses==0;i++)
        {
            // A reversible discontinuity followed by passive decay.
            var p=Observe(level:active==1 ? .95f : active>1 ? .66f : .22f);
            f=State;
            active=p.Reach>0 ? active+1 : 0;
            if (active>0)
            {
                if (p.Side>0) f.Left+=Vector2.up*.2f;
                else f.Right+=Vector2.up*.2f;
            }
            if (q.Seeking)
            {
                Assert.GreaterOrEqual(q.Attempts,2);
                asked=true;
            }
            if (q.Attempts<3) Assert.Zero(q.Uses);
        }
        Assert.IsTrue(asked);
        Assert.Greater(q.Uses,0);
    }

    [Test]
    public void PendingWristCannotSupplyEvidence()
    {
        for(int i=0;i<40 && q.Choice<0;i++) Observe();
        Assert.GreaterOrEqual(q.Choice,0);
        body.GoalPending=true;
        f.Left=Vector2.up*.3f;
        for(int i=0;i<22;i++) Observe();
        Assert.Zero(q.Repeatable);
        Assert.Zero(q.Evidence);
    }

    [Test]
    public void UnavailableSpaceLosesTheBid()
    {
        FieldBody.Bid(0,new Vector2(.42f,.1f),default,.8f,.24f,0,.18f,1,out float cramped);
        FieldBody.Bid(0,new Vector2(.42f,.1f),default,.8f,.24f,0,1,1,out float free);
        Assert.Less(cramped,0);
        Assert.Greater(free,cramped);
    }

    [Test]
    public void WholeBodyGoalsStayInsideTheModelContract()
    {
        for(int i=0;i<FieldBody.Count;i++)
        for(int x=-6;x<8;x++)
        for(int y=-6;y<5;y++)
        {
            var p=FieldBody.Bid(i,new Vector2(.1f*x,.1f*y),Vector2.one,1,.4f,.2f,.55f,.92f,out _);
            Assert.Greater(new M18Goal(p).Reach,0);
            FieldBody.Refine(ref p,p.Reach,.8f,.56f,true);
            Assert.Greater(new M18Goal(p).Reach,0);
        }
    }
}
#endif
