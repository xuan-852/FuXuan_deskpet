using System.Collections.Generic;
using System.IO;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class M14InitiativeTests
{
    static readonly M14Sense Still = new M14Sense(false, 0, 0);
    static readonly M14Sense Change = new M14Sense(false, .89f, .97f);

    [Test]
    public void IdleStanceCanRemainInProfileUntilInvited()
    {
        var mind = new M14Initiative(6149);
        mind.SetContext(0, default, 0);
        mind.RebaseFacing(91);
        for (int i=0;i<80;i++)
        {
            mind.Tick(Still,0,0,true,false,true,roomToMove:false);
            Assert.IsNull(mind.Command);
        }
        mind.Tick(new M14Sense(false,0,0,true),0,0,true,false,true);
        Assert.AreEqual("face",mind.Command);
        Assert.Zero(mind.Facing);
    }

    [TestCase(151f)]
    [TestCase(-151f)]
    public void ANewPurposeCanTurnInFromTheRear(float heading)
    {
        var mind = new M14Initiative(44);
        mind.SetContext(0,default,0);
        mind.RebaseFacing(heading);
        Assert.IsTrue(mind.Orient(heading,-Mathf.Sign(heading)*68));
        Assert.Less(Mathf.Abs(mind.Facing),Mathf.Abs(heading));
    }

    [Test]
    public void SensorInputCannotNameAnActionOrSkipTime()
    {
        Assert.Throws<InvalidDataException>(() => M14Sense.Parse("8,0,1,1,0,walk", 8));
        Assert.Throws<InvalidDataException>(() => M14Sense.Parse("8,0,1,1,0", 15));
        Assert.Throws<InvalidDataException>(() => M14Sense.Parse("8,0,NaN,1,0", 8));
        Assert.Throws<InvalidDataException>(() => M14Sense.Parse("8,0,0,-1,0", 8));
        Assert.Throws<InvalidDataException>(() => M14Sense.Parse("8,0,0,1,2", 8));
    }

    [Test]
    public void TheSameStimulusCanBeIgnoredDuringFlowAndHabituatesAfterAcceptance()
    {
        var free = new M14Initiative(197);
        var busy = new M14Initiative(197);
        free.Tick(Change, 0, 0, true, false, true);
        busy.Tick(new M14Sense(true,.89f,.97f), 0, 0, true, false, true);
        Assert.IsTrue(free.Offer);
        Assert.IsFalse(busy.Offer);
        float salience = free.Salience;
        free.AcceptLook();
        free.Tick(Change, 0, 0, true, true, true);
        Assert.Less(free.Salience, .5f * salience);
        Assert.IsFalse(free.Offer);
    }

    [Test]
    public void M22PoseFeedbackSatisfiesCuriosityOnceWithoutPenalizingACursorSector()
    {
        var mind = new M14Initiative(197);
        mind.Tick(Change, 0, 0, true, false, true);
        float prior = mind.Drives.Curiosity;
        mind.ObserveNovelty();
        mind.ObserveNovelty();
        mind.Tick(Change, 0, 0, true, true, true);
        Assert.That(mind.Drives.Curiosity, Is.EqualTo(prior * .25f).Within(.002f));
        Assert.That(mind.Salience, Is.EqualTo(Change.Strength));
        float after = mind.Drives.Curiosity;
        mind.Tick(Change, 0, 0, true, true, true);
        Assert.GreaterOrEqual(mind.Drives.Curiosity, after);
    }

    [Test]
    public void M22SuspensionDropsPendingTravelWithoutResettingSlowDrives()
    {
        var mind = new M14Initiative(197);
        mind.Tick(Change, 0, 0, true, false, true);
        mind.AcceptLook();
        mind.Tick(Change, 0, 0, true, true, true);
        float prior = mind.Drives.Curiosity;
        Assert.IsTrue(mind.Approach(.4f, .1f));
        mind.SuspendTravel();
        Assert.IsFalse(mind.Walking || mind.Approaching || mind.Engaged || mind.Offer || mind.Recall);
        Assert.IsNull(mind.Command);
        Assert.AreEqual(0f, mind.Facing);
        Assert.AreEqual(prior, mind.Drives.Curiosity);
        mind.Tick(Change, .9f, 0, true, false, true);
        Assert.IsNull(mind.Command);
        Assert.IsFalse(mind.Walking);
        Assert.Less(mind.Salience, .5f * Change.Strength);
    }

    static M14Initiative PausedRelocation(out int direction, out float remainder)
    {
        var mind = new M14Initiative(197);
        for (int i = 0; i < 800 && !mind.Walking; i++) mind.Tick(Still, 0, 0, true, false, true);
        Assert.IsTrue(mind.Walking);
        direction = mind.Facing > 0 ? 1 : -1;
        remainder = mind.RemainingTravel - .20f;
        mind.Tick(Still, .20f * direction, .30f, false, false, true);
        mind.SuspendTravel(preserveRelocation: true);
        Assert.AreEqual("pause-travel", mind.Reason);
        Assert.That(mind.RemainingTravel, Is.EqualTo(remainder).Within(.0001f));
        Assert.IsTrue(mind.HasSuspendedTravel);
        Assert.IsFalse(mind.Walking);
        Assert.IsNull(mind.Command);
        return mind;
    }

    [Test]
    public void M22PauseRetainsOnlyUntravelledDistanceAndNeedsFreshSupport()
    {
        var mind = PausedRelocation(out int side, out float remainder);
        float origin = -.15f * side;
        mind.RebaseFacing(17);
        mind.Tick(Still, origin, 0, false, false, false);
        for (int i = 0; i < 40; i++)
            mind.Tick(Still, origin, 0, true, false, true, roomToMove: false);
        mind.Tick(Still, origin, 0, true, true, true);
        mind.Tick(Still, origin, 0, false, false, true);
        Assert.AreEqual("review-travel", mind.Reason);
        Assert.AreEqual(17f, mind.Facing);
        Assert.IsNull(mind.Command);
        Assert.IsFalse(mind.Approach(.4f, origin));
        // A missing cursor vetoes an approach, never an independent relocation.
        mind.Tick(Still, origin, 0, true, false, true, lostTarget: true);
        Assert.AreEqual("resume-travel", mind.Reason);
        Assert.AreEqual("walk", mind.Command);
        Assert.AreEqual(90f * side, mind.Facing);
        Assert.IsFalse(mind.HasSuspendedTravel);
        mind.Tick(Still, origin + side * (remainder - .05f), 0, false, false, true);
        Assert.That(mind.RemainingTravel, Is.EqualTo(.05f).Within(.001f));
        mind.Tick(Still, origin + side * (remainder + .01f), 0, false, false, true);
        Assert.AreEqual("stop", mind.Command);
        Assert.AreEqual(0f, mind.RemainingTravel);
    }

    [TestCase("placed")]
    [TestCase("call")]
    [TestCase("flow")]
    [TestCase("cue")]
    [TestCase("edge")]
    public void M22NewEvidenceOrPlacementCanEndAPausedRelocation(string veto)
    {
        var mind = PausedRelocation(out int side, out _);
        if (veto == "placed") mind.SuspendTravel();
        var sample = veto == "cue" ? Change : new M14Sense(veto == "flow", 0, 0, veto == "call");
        mind.Tick(sample, veto == "edge" ? 1.4f * side : 0, 0, true, false, veto != "call");
        if (veto == "call") Assert.AreEqual("face", mind.Command);
        else Assert.IsNull(mind.Command);
        Assert.IsFalse(mind.Walking || mind.HasSuspendedTravel);
        Assert.AreEqual(0f, mind.RemainingTravel);
        for (int i = 0; i < 12; i++)
        {
            mind.Tick(Still, 0, 0, true, false, true);
            Assert.IsFalse(mind.Walking);
        }
    }

    [Test]
    public void M22APauseCannotInventTravelOrResumeAnUnseenCursor()
    {
        var mind = new M14Initiative(197);
        mind.SuspendTravel(preserveRelocation: true);
        Assert.IsFalse(mind.HasSuspendedTravel);
        Assert.IsTrue(mind.Approach(.4f, 0));
        mind.SuspendTravel(preserveRelocation: true);
        mind.Tick(Still, 0, 0, true, false, true, lostTarget: true);
        Assert.IsFalse(mind.Walking || mind.HasSuspendedTravel || mind.Approaching);
        Assert.IsNull(mind.Command);
    }

    [Test]
    public void MeasuredMovementCancelsReadinessUntilQuietForSeveralFrames()
    {
        var feedback = new M14Feedback();
        for (int n = 0; n < 30; n++) feedback.Observe(Vector2.zero,.02f);
        Assert.IsTrue(feedback.Stable);
        feedback.Observe(new Vector2(.08f,0),.02f);
        Assert.IsFalse(feedback.Stable);
        for (int n = 0; n < 40; n++) feedback.Observe(new Vector2(.08f,0),.02f);
        Assert.IsTrue(feedback.Stable);
    }

    static List<string> Trace(int seed, bool stable, CompanionDrives bias = default)
    {
        var trace = new List<string>();
        var mind = new M14Initiative(seed,bias);
        for (int k = 0; k < 800; k++)
        {
            mind.Tick(Still,0,0,stable,false,true);
            if (mind.Command != null) trace.Add(k + "/" + mind.Command + "/" + mind.Facing);
        }
        return trace;
    }

    [Test]
    public void StableFeedbackCanEnableRelocationWithoutExternalStimuli()
    {
        var trace = Trace(197,true);
        Assert.IsTrue(trace.Exists(x => x.Contains("/walk/")));
        CollectionAssert.AreEqual(trace,Trace(197,true));
        CollectionAssert.IsEmpty(Trace(197,false));
        CollectionAssert.AreNotEqual(trace,Trace(718,true));
    }

    [Test]
    public void ADriveChangesTheOutcomeWithTheSameObservationAndSeed()
    {
        var watch = new M14Initiative(197,new CompanionDrives(0,.15f,0,-.15f));
        var rest = new M14Initiative(197,new CompanionDrives(0,-.15f,0,.15f));
        bool diverged = false;
        for (int k = 0; k < 200; k++)
        {
            var cue = k%16==0 ? new M14Sense(false,.8f,.48f) : Still;
            watch.Tick(cue,0,0,true,false,true);
            rest.Tick(cue,0,0,true,false,true);
            diverged |= watch.Offer != rest.Offer;
        }
        Assert.IsTrue(diverged);
    }

    [Test]
    public void SustainedAttentionCanRecruitTheFeetButCannotBorrowAStaleTarget()
    {
        bool Turns(bool tracks, bool keepsTarget, bool stable)
        {
            var mind = new M14Initiative(197);
            for (int k = 0; k < 16; k++) mind.Tick(Still,0,0,true,false,true);
            mind.Tick(Change,0,0,true,false,true);
            Assert.IsTrue(mind.Offer);
            mind.AcceptLook();
            for (int k = 0; k < 5; k++)
            {
                mind.Tick(keepsTarget ? Change : Still,0,0,stable,true,false,tracks);
                if (mind.Command == "face") return true;
            }
            return false;
        }
        Assert.IsTrue(Turns(true,true,true));
        Assert.IsFalse(Turns(false,true,true));
        Assert.IsFalse(Turns(true,false,true));
        Assert.IsFalse(Turns(true,true,false));
    }

    [Test]
    public void TimeAloneCannotForceAReturnToFrontDuringFlow()
    {
        var mind = new M14Initiative(197);
        for (int k = 0; k < 800 && !mind.Walking; k++) mind.Tick(Still,0,0,true,false,true);
        Assert.IsTrue(mind.Walking);
        var focused = new M14Sense(true,0,0);
        mind.Tick(focused,0,.35f,false,false,true);
        Assert.AreEqual("stop",mind.Command);
        for (int k = 0; k < 240; k++)
        {
            mind.Tick(focused,0,0,true,false,true);
            Assert.IsNull(mind.Command);
        }
    }

    [Test]
    public void DirectCallPreemptsTravelOnceAndFlowAfterReleaseVetoesContinuation()
    {
        var mind = new M14Initiative(197);
        for (int k = 0; k < 800 && !mind.Walking; k++) mind.Tick(Still,0,0,true,false,true);
        Assert.IsTrue(mind.Walking);
        var user = new M14Sense(false,0,0,true);
        mind.Tick(user,0,.35f,false,true,false);
        Assert.IsTrue(mind.Recall);
        Assert.AreEqual("face",mind.Command);
        Assert.IsFalse(mind.Walking);
        mind.Tick(user,0,.23f,false,false,false);
        Assert.IsFalse(mind.Recall);
        Assert.IsNull(mind.Command);
        for (int k = 0; k < 40; k++)
        {
            mind.Tick(new M14Sense(true,0,0),0,0,true,false,true);
            Assert.IsNull(mind.Command);
        }
    }
}
