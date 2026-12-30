using FuXuanPet.Core.M4;
using NUnit.Framework;

public class R37ExtensionTests
{
    static void Tick(R37Extension c,float left=.85f,float right=.84f,float opening=155,
        float spine=.96f,bool pending=false)
    {
        c.Observe(left,right,opening,158,spine);
        c.Advance(.25f,pending,.4f);
    }

    static R37Extension ToPeak()
    {
        var c=new R37Extension();
        for (int i=0; i<16 && c.Phase!=R37Extension.Stage.Lengthen; i++)
            Tick(c,-.7f,-.6f);
        Assert.AreEqual(R37Extension.Stage.Lengthen,c.Phase);
        return c;
    }

    [TestCase(0f,0f,156f,.97f,false)]
    [TestCase(.81f,.84f,93f,.97f,false)]
    [TestCase(.9f,-.2f,156f,.97f,false)]
    [TestCase(.9f,.9f,156f,.53f,false)]
    [TestCase(.9f,.9f,156f,.97f,true)]
    public void ShoulderHeightBentElbowOneArmStoopingOrPendingCannotEarnRecovery(
        float left,float right,float elbow,float spine,bool pending)
    {
        var c=ToPeak();
        for(int i=0;i<48;i++) Tick(c,left,right,elbow,spine,pending);
        Assert.True(c.Finished);
        Assert.Zero(c.Credit);
        Assert.False(c.Fulfilled);
    }

    [Test]
    public void PreviousGoodFrameCannotBeSpentTwice()
    {
        var c=ToPeak();
        Tick(c);
        Assert.Greater(c.Credit,0);
        float first=c.Credit;
        for(int i=0;i<48;i++) c.Advance(.25f,false,.4f);
        Assert.AreEqual(first,c.Credit);
        Assert.False(c.Fulfilled);
    }

    [Test]
    public void CreditsActualReturnAfterExtension()
    {
        var c=ToPeak();
        for(int i=0;i<18 && c.Phase!=R37Extension.Stage.Settle;i++) Tick(c);
        Assert.GreaterOrEqual(c.Credit,1.35f);
        Assert.AreEqual(R37Extension.Stage.Settle,c.Phase);
        Assert.False(c.Fulfilled);
        Tick(c,-.75f,.45f);
        Assert.False(c.Fulfilled);
        Tick(c,-.75f,-.80f);
        Assert.True(c.Fulfilled);
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void GoalMaintainsDirectionThroughLoadingAndRelease(int side)
    {
        var c=new R37Extension();
        var p=new M18Plan{ Focus=M18Focus.Hand, Side=side, Motive="stretch" };
        float high=0;
        bool gathered=false, falling=false;
        for (int i=0; i<40 && c.Phase!=R37Extension.Stage.Settle; i++)
        {
            Tick(c);
            c.Shape(ref p,.9f,.4f);
            var goal=new M18Goal(p);
            if (goal.Reach==0) continue;
            Assert.AreEqual(side,goal.Side);
            if (goal.Bend>.15f && goal.Lift<0) gathered=true;
            if (high>.99f && goal.Lift<.3f) falling=true;
            high=System.Math.Max(high,goal.Lift);
        }
        Assert.True(gathered && falling);
        Assert.Zero(p.Reach);
        c.Reset();
        Assert.Zero(c.Credit);
        Assert.Zero(c.Drive);
        Assert.False(c.Fulfilled);
        Assert.AreEqual(R37Extension.Stage.Gather,c.Phase);
    }
}
