#if UNITY_EDITOR
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using NUnit.Framework;

public sealed class LifeContinuityTests
{
    static M18Input Quiet => new M18Input {
        Free=true, Stable=true, LeftProgress=.12f, RightProgress=.13f,
        Drives=new CompanionDrives(.3f,.80f,.28f,.15f)
    };
    static M18Plan Hand => new M18Plan {
        Side=1, Reach=.8f, Lift=.3f, Focus=M18Focus.Hand
    };

    [Test]
    public void AttentionCompetesWithInspectionWithoutErasingPhysicalWork()
    {
        var free=new LifeContinuity();
        var seen=new LifeContinuity();
        var s=Quiet;
        for (int i=0;i<120;i++)
        {
            free.Observe(s,1,0,true);
            seen.Observe(s,1,0,true);
        }
        Assert.IsTrue(free.NeedAttention);
        seen.Attend();
        Assert.IsFalse(seen.NeedAttention);
        Assert.Greater(seen.Appraisal,0);
        Assert.AreEqual(free.FamiliarHands,seen.FamiliarHands);
    }

    [Test]
    public void WatchingTheRoomAndRestingHaveDifferentCostsAtTheSamePosition()
    {
        var resting=new LifeContinuity();
        var watching=new LifeContinuity();
        var s=Quiet;
        for (int i=0;i<120;i++)
        {
            s.Activity=CompanionActivity.PerchRest;
            resting.Observe(s,1,0,true);
            s.Activity=CompanionActivity.QuietWatch;
            watching.Observe(s,1,0,true);
        }
        Assert.IsTrue(resting.NeedAttention);
        Assert.IsFalse(watching.NeedAttention);
    }

    static LifeContinuity Attempt(float progress, float verified, float setback)
    {
        var c=new LifeContinuity();
        var s=Quiet;
        c.Measure(Hand,s);
        s.LeftProgress=progress;
        for (int i=0;i<5;i++) c.Measure(Hand,s);
        c.Release(verified,setback);
        return c;
    }

    [Test]
    public void AnOrderIsNotAResult()
    {
        var c=Attempt(.12f,1,0);
        Assert.That(c.Residue, Is.Zero);
        var s=Quiet;
        s.GoalPending=true;
        c.Measure(Hand,s);
        s.LeftProgress=1;
        c.Measure(Hand,s);
        c.Release(1,0);
        Assert.That(c.Confidence, Is.Zero);
        Assert.That(c.Prior, Is.Zero);
        Assert.That(c.Measuring, Is.False);
    }

    [Test]
    public void SameMovementDifferentOutcomeChangesHandPreferenceAndExpression()
    {
        var met=Attempt(.81f,1,0);
        var resisted=Attempt(.81f,0,1);
        Assert.That(met.Ease, Is.GreaterThan(resisted.Ease));
        Assert.That(met.Doubt, Is.LessThan(resisted.Doubt));
        Assert.That(met.PreferredSide, Is.Positive);
        Assert.That(resisted.PreferredSide, Is.Negative);
        Assert.That(Attempt(.81f,0,0).Confidence, Is.Zero);
    }

    [Test]
    public void QuietFaceCanStillRemember()
    {
        var c=Attempt(.31f,0,.7f);
        for(int i=0;i<240;i++) c.Observe(Quiet,.6f,.1f,true);
        Assert.That(c.Residue, Is.LessThan(.01f));
        Assert.That(c.Prior, Is.GreaterThan(.3f));
        c.Interrupt(false);
        Assert.That(c.Prior, Is.Positive);
        Assert.That(c.Interest, Is.Zero);
        c.Interrupt(true);
        Assert.That(c.Prior, Is.Zero);
        Assert.That(c.PreferredSide, Is.Zero);
    }

    [Test]
    public void SameDrivesAdaptToReachableSpaceAndYieldToControl()
    {
        var c=new LifeContinuity();
        var s=Quiet;
        for (int i=0;i<190;i++) c.Observe(s,1,0,true);
        M18Plan p=default;
        Assert.That(c.Explore(ref p,s,1,.24f,0), Is.True);
        Assert.That(p.Side, Is.EqualTo(-1));
        Assert.DoesNotThrow(()=>new M18Goal(p));
        s.Sense=new M14Sense(false,0,0,true);
        c.Observe(s,1,0,true);
        Assert.That(c.Occupied, Is.False);
        Assert.That(c.Explore(ref p,s,1,.24f,0), Is.False);
        Assert.That(c.Residue, Is.Zero);
    }

    [Test]
    public void CrossingIdenticalSpaceTeachesMoreRepetitionThanFreeingAShoulder()
    {
        var middle=new LifeContinuity();
        var edge=new LifeContinuity();
        var turn=new LifeContinuity();
        var s=Quiet;
        s.Speed=.5f;
        s.Walking=true;
        for(int i=0;i<8;i++)
        {
            float dx=i*.10f;
            middle.Observe(s,2+dx,0,true,3-dx);
            edge.Observe(s,.44f+dx,0,true,4.56f-dx);
            turn.Observe(s,2,0,true,3);
        }
        Assert.That(middle.FamiliarView, Is.GreaterThan(.5f));
        Assert.That(edge.FamiliarView, Is.LessThan(.03f));
        Assert.That(turn.FamiliarView, Is.Zero);
        middle.Interrupt(true);
        Assert.That(middle.FamiliarView, Is.Zero);
    }

    [Test]
    public void AnInspectionCanBorrowAnExistingSupportButCannotInventOne()
    {
        var c=new LifeContinuity();
        var rest=new LifeRepose(617);
        var s=Quiet;
        s.Activity=CompanionActivity.PerchRest;
        M18Plan p=default;
        for (int i=0;i<200;i++) c.Observe(s,1,0,true);
        for (int i=0;i<80 && !rest.Composed;i++)
        {
            p=default;
            rest.Compose(ref p,s,true,false);
        }
        Assert.That(p.Carrying, Is.True);
        Assert.IsTrue(c.Explore(ref p,s,1,1,0));
        int hand=p.Side;
        c.Measure(p,s);
        Assert.IsFalse(c.CanSupport(false,default));
        Assert.IsFalse(c.CanSupport(true,new M18Plan { Look=M18Focus.Cue }));
        for(int i=0;i<20 && c.Occupied;i++)
        {
            s.LeftProgress=hand>0 ? .9f : .18f;
            s.RightProgress=hand<0 ? .9f : .18f;
            p=default;
            rest.Compose(ref p,s,c.CanSupport(rest.Composed,p),false);
            c.Explore(ref p,s,1,1,0);
            c.Measure(p,s);
        }
        Assert.IsFalse(c.Occupied);
        Assert.IsTrue(p.Carrying);
        s.Free=false;
        p=default;
        rest.Compose(ref p,s,c.CanSupport(rest.Composed,p),false);
        Assert.IsFalse(rest.Composed);
        Assert.IsFalse(p.Carrying);
    }

    static LifeContinuity Watch(bool sustained, bool eyes)
    {
        var c=new LifeContinuity();
        var s=Quiet;
        for (int i=0;i<220;i++) c.Observe(s,.85f,0,true);
        M18Plan p=default;
        Assert.IsTrue(c.Explore(ref p,s,.85f,1,0));
        c.Measure(p,s);
        for(int i=1;i<25;i++)
        {
            s.LeftProgress=s.RightProgress=(i==1 || sustained) ? .91f : .13f;
            if (eyes && s.LeftProgress>.4f)
                for (int j=0;j<6;j++)
                    c.Witness(i*.25+j*.03,UnityEngine.Vector2.right,
                        UnityEngine.Vector2.right*11,UnityEngine.Vector2.right*13.5f);
            if (!c.Explore(ref p,s,.85f,1,0)) break;
            c.Measure(p,s);
        }
        Assert.IsFalse(c.Occupied);
        return c;
    }

    [Test]
    public void ReachingOnceOrLookingElsewhereCannotConfirmAnInspection()
    {
        var once=Watch(false,true);
        var missed=Watch(true,false);
        var inspected=Watch(true,true);
        Assert.That(once.Confidence, Is.LessThan(.2f));
        Assert.That(missed.Confidence, Is.Zero);
        Assert.That(inspected.Confidence, Is.GreaterThan(.8f));
        Assert.That(missed.Prior, Is.GreaterThan(inspected.Prior));
    }

    [Test]
    public void SteeringAndTheOldObservationNeverShareAnOutcome()
    {
        var c=new LifeContinuity();
        var s=Quiet;
        for (int i=0;i<220;i++) c.Observe(s,1,0,true);
        M18Plan p=default;
        Assert.IsTrue(c.Explore(ref p,s,1,1,0));
        c.Measure(p,s);
        s.LeftProgress=s.RightProgress=.85f;
        c.Measure(p,s);
        var look=new M18Plan { Side=p.Side, Look=M18Focus.Hand, Focus=M18Focus.Hand };
        Assert.IsTrue(c.SharesAttention(look));
        look.Side=-p.Side;
        Assert.IsFalse(c.SharesAttention(look));
        look.Side=p.Side;
        look.Look=M18Focus.Cue;
        Assert.IsFalse(c.SharesAttention(look));
        look.Look=M18Focus.Hand;
        look.Reach=.1f;
        Assert.IsFalse(c.SharesAttention(look));
        p.Motive="another";
        Assert.That(c.Same(p), Is.False);
        c.Yield();
        c.Release(1,0);
        Assert.That(c.Residue, Is.Zero);
        Assert.That(c.Confidence, Is.Zero);
    }

    [Test]
    public void PurposeTravelDoesNotDependOnCursorAndYieldsToWork()
    {
        var drive = new M14Initiative(613);
        Assert.That(drive.Approach(1.1f,0), Is.False);
        Assert.That(drive.Approach(1.1f,0,true), Is.True);
        drive.Tick(default,-.2f,.4f,false,false,true,false,false,false,false);
        Assert.That(drive.ForPurpose && drive.Walking, Is.True);
        drive.Tick(new M14Sense(true,0,0),-.4f,.3f,false,false,true);
        Assert.That(drive.Command, Is.EqualTo("stop"));
        Assert.That(drive.ForPurpose, Is.False);
    }
}
#endif
