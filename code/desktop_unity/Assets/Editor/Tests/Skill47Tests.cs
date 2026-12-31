#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using NUnit.Framework;
using UnityEngine;
using Id = FuXuanPet.Soul.Activity47Ids;

[TestFixture]
public sealed class Skill47Tests
{
    static Activity47Choice Choose(string id, long ticket = 1) =>
        new Activity47Choice { Id = id, Ticket = ticket, Active = true, Authoritative = true };

    static M18Input Body(double time, float left = .12f, float right = .12f, long epoch = 3) =>
        new M18Input
        {
            Desktop = new DesktopDecisionSample(time, epoch, ResidentView.DesktopEmpty)
                { Valid = true, OnGround = true, Operation = "hold" },
            Height = .2f, Aspect = 1.6f, ActorX = .4f, ActorY = .8f,
            LeftProgress = left, RightProgress = right, Stable = true, Free = true
        };

    [Test]
    public void QuietDoesNotRaiseHandsAndRestOnlyCreditsMeasuredLowEffort()
    {
        var skill = new Skill47();
        var still = skill.Step(Choose(Id.Quiet), Body(0), 1, 1, true);
        Assert.Zero(still.Travel);
        Assert.Zero(still.Plan.Reach);
        Assert.Zero(still.Receipt.Recovery);
        var grant = Choose(Id.Rest, 2);
        Assert.Zero(skill.Step(grant, Body(.25), 1, 1, true).Receipt.Recovery);
        Assert.Zero(skill.Step(grant, Body(.5, .6f), 1, 1, true).Receipt.Recovery);
        var rest = skill.Step(grant, Body(.75), 1, 1, true);
        Assert.AreEqual(.0045f, rest.Receipt.Recovery, .00001f);
        Assert.Zero(skill.Step(grant, Body(.75), 1, 1, true).Receipt.Recovery);
        Assert.AreEqual(.0045f, skill.Step(grant, Body(1), 1, 1, true).Receipt.Recovery, .00001f);
    }

    [Test]
    public void GrantIsRequiredAndGazeAndStudioRemainWithTheirOwnExecutors()
    {
        var skill = new Skill47();
        var shadow = Choose(Id.Stretch);
        shadow.Authoritative = false;
        Assert.True(skill.Step(shadow, Body(0), 1, 1, true).Receipt.Failed);
        Assert.True(skill.Step(Choose(Id.Observe, 2), Body(.25), 1, 1, true).Receipt.Failed);
        Assert.True(skill.Step(Choose(Id.Starlight, 3), Body(.5), 1, 1, true).Receipt.Failed);
        Assert.Zero(skill.Step(default, Body(.75), 1, 1, true).Plan.Reach);
        Assert.Zero(skill.Ticket);
    }

    [Test]
    public void CoverChoosesLessLoadedHandAndCorrectsOnlyOneSettledMiss()
    {
        var skill = new Skill47();
        var grant = Choose(Id.Cover);
        var start = skill.Step(grant, Body(0, .1f, .36f), 1, 1, false);
        Assert.AreEqual(1, start.Plan.Side);
        var miss = new Vector2(0, .09f);
        skill.ObserveFace(miss, Vector2.zero);
        var rising = skill.Step(grant, Body(.25, .95f), 1, 1, false);
        Assert.AreEqual(start.Plan.Lift, rising.Plan.Lift);
        skill.ObserveFace(miss, Vector2.zero);
        var adjusted = skill.Step(grant, Body(.5, .95f), 1, 1, false);
        Assert.True(new M18Goal(start.Plan).Differs(new M18Goal(adjusted.Plan)));
        skill.ObserveFace(new Vector2(0, -.11f), Vector2.zero);
        var revised = skill.Step(grant, Body(.75, .95f), 1, 1, false);
        Assert.AreEqual(adjusted.Plan.Lift, revised.Plan.Lift);
        Assert.Zero(skill.Breath);
        for (int i = 1; i <= 6; i++)
        {
            skill.ObserveFace(Vector2.zero, miss);
            var pose = skill.Step(grant, Body(.75 + i * .25, .95f), 1, 1, false);
            Assert.Zero(pose.Receipt.Recovery);
            Assert.Zero(pose.Receipt.Relief);
            Assert.AreEqual(i == 6, pose.Receipt.Finished);
        }
    }

    [Test]
    public void SupportNeedsBothHandsAndFreshFeedbackOnTheCorrectSide()
    {
        var skill = new Skill47();
        var grant = Choose(Id.Support);
        var start = skill.Step(grant, Body(0, .32f, .1f), 1, 1, true);
        Assert.AreEqual(-1, start.Plan.Side);
        Assert.Greater(new M18Goal(start.Plan).Brace, 0f);
        skill.ObserveFace(Vector2.zero, Vector2.zero);
        Assert.Zero(skill.Step(grant, Body(.25, .1f, .9f), 1, 1, true).Receipt.Recovery);
        skill.ObserveFace(Vector2.zero, new Vector2(.2f, 0));
        Assert.Zero(skill.Step(grant, Body(.5, .5f, .9f), 1, 1, true).Receipt.Recovery);
        var pending = Body(.75, .5f, .9f);
        pending.GoalPending = true;
        skill.ObserveFace(Vector2.zero, Vector2.zero);
        Assert.Zero(skill.Step(grant, pending, 1, 1, true).Receipt.Recovery);
        Assert.Zero(skill.Step(grant, Body(1, .5f, .9f), 1, 1, true).Receipt.Recovery);
        skill.ObserveFace(Vector2.zero, Vector2.zero);
        var held = skill.Step(grant, Body(1.25, .5f, .9f), 1, 1, true);
        Assert.True(skill.Supported);
        Assert.Greater(held.Receipt.Recovery, 0f);
        var called = Body(1.5, .5f, .9f);
        called.Sense = new M14Sense(false, 0, 0, true);
        skill.ObserveFace(Vector2.zero, Vector2.zero);
        var stopped = skill.Step(grant, called, 1, 1, true);
        Assert.True(stopped.Receipt.Failed);
        Assert.Zero(stopped.Plan.Reach);
        Assert.Zero(stopped.Receipt.Recovery);
        Assert.False(skill.Supported);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ConfiguredUpperBodyUsesOnlyObservedLengtheningAndSettling(bool aligned)
    {
        var extension=new R37Extension();
        var skill=new Skill47 { Extension=extension };
        var grant=Choose(Id.Stretch);
        var s=new Activity47State { Energy=.8f, Stiffness=.68f };
        var result=skill.Step(grant,Body(0),1,1,false,s);
        for(int i=1; i<=48 && !result.Receipt.Finished && !result.Receipt.Failed; ++i)
        {
            bool raised=extension.Drive>.7f;
            float length=raised ? .87f : -.82f;
            skill.ObserveExtension(length,length,160,aligned ? 160 : 80,.99f);
            float arm=raised ? 1 : .10f;
            result=skill.Step(grant,Body(i*.25,arm,arm),1,1,false,s);
        }
        Assert.AreEqual(aligned,result.Receipt.Finished);
        Assert.AreEqual(aligned,result.Receipt.Relief>0);
        Assert.AreEqual(!aligned,result.Receipt.Failed);
        skill.Reset();
        Assert.Zero(extension.Credit);
    }

    [Test]
    public void StretchRequiresBothElbowsAndActualReleaseForRelief()
    {
        var skill = new Skill47();
        var grant = Choose(Id.Stretch);
        var start = skill.Step(grant, Body(0, .32f, .13f), 1, 1, false);
        Assert.AreEqual(1, start.Plan.Side);
        Assert.Greater(new M18Goal(start.Plan).Pair, .9f);
        Assert.Zero(start.Receipt.Progress);
        skill.ObserveExtension(.9f, .9f, 160, 80, .97f);
        skill.Step(grant, Body(.25, 1, 1), 1, 1, false);
        Assert.Zero(skill.Unwind);
        for (int i = 1; i <= 6; i++)
        {
            skill.ObserveExtension(.9f, .9f, 160, 156, .97f);
            var result = skill.Step(grant, Body(.25 + i * .25, 1, 1), 1, 1, false);
            Assert.Zero(result.Receipt.Relief);
            Assert.False(result.Receipt.Finished);
            Assert.AreEqual(i == 6, result.Plan.Reach == 0);
        }
        Assert.Zero(skill.Step(grant, Body(2, .1f, .7f), 1, 1, false).Receipt.Relief);
        var settled = skill.Step(grant, Body(2.25), 1, 1, false);
        Assert.True(settled.Receipt.Finished);
        Assert.AreEqual(.35f, settled.Receipt.Relief);
        Assert.Zero(skill.Step(grant, Body(2.5), 1, 1, false).Receipt.Relief);
    }

    [Test]
    public void SaturatedWristHeightDoesNotProveAStretchOrRenewItForever()
    {
        var skill = new Skill47();
        var grant = Choose(Id.Stretch);
        skill.Step(grant, Body(0), 1, 1, false);
        for (int i = 1; i < 24; i++)
        {
            var result = skill.Step(grant, Body(i * .25, 1, 1), 1, 1, false);
            Assert.Zero(result.Receipt.Relief);
            if (result.Receipt.Failed) return;
        }
        Assert.Fail("The unsupported extension never released its lease.");
    }

    [Test]
    public void LosingRoomOrAuthorityDropsTheProposalAndCannotPayAnotherTicket()
    {
        var skill = new Skill47();
        var grant = Choose(Id.Stretch);
        skill.Step(grant, Body(0), 1, 1, false);
        skill.ObserveExtension(.9f, .9f, 160, 156, .97f);
        Assert.True(skill.Step(grant, Body(.25, 1, 1), 1, .1f, false).Receipt.Failed);
        var cover = Choose(Id.Cover, 2);
        skill.Step(cover, Body(.5), 1, 1, false);
        skill.ObserveFace(Vector2.zero, Vector2.zero);
        var interrupted = skill.Step(cover, Body(.75, 1, 1, 4), 1, 1, false);
        Assert.True(interrupted.Receipt.Failed);
        Assert.Zero(interrupted.Plan.Reach);
        Assert.Zero(interrupted.Receipt.Progress);
        var next = skill.Step(Choose(Id.Cover, 3), Body(1, .3f, .1f, 4), 1, 1, false);
        Assert.AreEqual(-1, next.Plan.Side);
        Assert.Zero(next.Receipt.Progress);
    }

    [Test]
    public void TravelIsIssuedOnceAndRequiresWalkingThenMeasuredArrival()
    {
        var skill = new Skill47();
        var grant = Choose(Id.Move);
        var start = skill.Step(grant, Body(0), .6f, 1.5f, true);
        Assert.Greater(start.Travel, 0f);
        var turn = skill.Step(grant, Body(.25), .6f, 1.5f, false);
        Assert.Zero(turn.Travel);
        Assert.Zero(turn.Receipt.Progress);
        for (int i = 1; i <= 2; i++)
        {
            var walking = Body(.25 + i * .25);
            walking.Stable = false;
            walking.Walking = true;
            float dx = i * .25f;
            var step = skill.Step(grant, walking, .6f + dx, 1.5f - dx, false);
            Assert.Zero(step.Travel);
            Assert.Greater(step.Receipt.Progress, 0f);
            Assert.Zero(step.Receipt.Relief);
        }
        var arrival = skill.Step(grant, Body(1), 1.1f, 1f, false);
        Assert.True(arrival.Receipt.Finished);
        Assert.Greater(arrival.Receipt.Relief, 0f);
        Assert.Zero(skill.Step(grant, Body(1.25), 1.1f, 1f, true).Travel);
    }

    [Test]
    public void PendingRejectedOrStaleFeedbackCannotAdvanceTheNewGoal()
    {
        var skill = new Skill47();
        var grant = Choose(Id.Stretch);
        skill.Step(grant, Body(0), 1, 1, false);
        var pending = Body(.25, 1, 1);
        pending.GoalPending = true;
        skill.ObserveExtension(.94f, .93f, 160, 160, .96f);
        var waiting = skill.Step(grant, pending, 1, 1, false);
        Assert.Zero(waiting.Receipt.Progress);
        Assert.Zero(skill.Unwind);
        var rejected = Body(.5, 1, 1);
        rejected.Desktop.Declined = true;
        var abort = skill.Step(grant, rejected, 1, 1, false);
        Assert.True(abort.Receipt.Failed);
        Assert.Zero(abort.Receipt.Progress);
        Assert.Zero(abort.Plan.Reach);
        var next = Choose(Id.Support, 2);
        skill.Step(next, Body(.75), 1, 1, false);
        skill.ObserveFace(Vector2.zero, Vector2.zero);
        var stale = skill.Step(next, Body(2, .9f, .9f), 1, 1, false);
        Assert.True(stale.Receipt.Failed);
        Assert.Zero(stale.Receipt.Recovery);
        Assert.Zero(skill.Side);
    }

    [Test]
    public void ChangingBoundariesAndDeniedTravelCannotEarnMovement()
    {
        var skill = new Skill47();
        var grant = Choose(Id.Move);
        Assert.True(skill.Step(grant, Body(0), 1, 2, false).Receipt.Failed);
        grant = Choose(Id.Move, 2);
        skill.Step(grant, Body(.25), 1, 2, true);
        var walking = Body(.5);
        walking.Walking = true;
        var changed = skill.Step(grant, walking, 1.3f, 2, false);
        Assert.True(changed.Receipt.Failed);
        Assert.Zero(changed.Receipt.Relief);
    }
}
#endif
