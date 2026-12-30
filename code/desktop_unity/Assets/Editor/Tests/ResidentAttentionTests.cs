#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class ResidentAttentionTests
{
    static ResidentObservation Cue(int id, float change, float x = 0) =>
        new ResidentObservation { Id=id, Visible=true, Change=change, Position=Vector3.right*x, Near=1 };

    [Test]
    public void ChoiceAloneAndAReplayedReceiptCannotBuyFamiliarity()
    {
        var mind = new ResidentAttention();
        var cues = new[] { Cue(7,.5f) };
        for (int i=0; i<120; i++) mind.Step(3,.02f,cues,default);
        Assert.AreEqual(7,mind.TargetId);
        Assert.AreEqual(0,mind.Familiarity(7));
        long ticket = mind.Ticket;
        mind.Step(3,.02f,cues,default,7,ticket,1);
        float observed = mind.Familiarity(7);
        Assert.Greater(observed,0);
        mind.Step(3,.02f,cues,default,7,ticket,1);
        Assert.AreEqual(observed,mind.Familiarity(7));
    }

    [Test]
    public void SpaceChangeKeepsOnlyAttentionCarry()
    {
        var mind = new ResidentAttention();
        var cues = new[] { Cue(5,.64f) };
        mind.Step(1,.05f,cues,default);
        mind.Step(1,.05f,cues,default,5,mind.Ticket);
        long stale = mind.Ticket;
        mind.EnterSpace(2);
        Assert.AreEqual(-1,mind.TargetId);
        Assert.Greater(mind.Carry,0);
        mind.Step(2,.05f,cues,default,5,stale);
        Assert.AreEqual(0,mind.Familiarity(5));
        Assert.AreEqual(-1,mind.ConfirmedId);
    }

    [Test]
    public void ResumeRequiresFreshVisibleEvidenceAndNeverCountsTheCaller()
    {
        var mind = new ResidentAttention();
        var cues = new[] { Cue(0,.48f) };
        mind.Step(1,.05f,cues,default);
        var voice = new RestAttentionContext { UserPreempted=true };
        Assert.IsTrue(mind.Step(1,.05f,cues,voice,0,mind.Ticket).Yielded);
        Assert.AreEqual(-1,mind.TargetId);
        mind.Step(1,.05f,cues,default,0,mind.Ticket);
        Assert.AreEqual(0,mind.TargetId);
        Assert.AreEqual(0,mind.Familiarity(0));
        cues[0].Visible=false;
        mind.Step(1,.05f,cues,default,0,mind.Ticket);
        Assert.AreEqual(-1,mind.TargetId);
        Assert.AreEqual(0,mind.Familiarity(0));
        cues[0]=Cue(0,0);
        Assert.AreEqual(-1,mind.Step(1,.05f,cues,default).TargetId);
    }

    [Test]
    public void TeleportReplacementAndRevocationInvalidateReceipts()
    {
        var mind = new ResidentAttention();
        var cues = new[] { Cue(4,.4f) };
        mind.Step(1,.04f,cues,default);
        cues[0]=Cue(4,.4f,1);
        mind.Step(1,.04f,cues,default,4,mind.Ticket);
        Assert.AreEqual(-1,mind.ConfirmedId);
        cues[0]=Cue(5,.5f);
        mind.Step(1,.04f,cues,default,4,mind.Ticket);
        Assert.AreEqual(-1,mind.ConfirmedId);
        mind.Step(1,.04f,cues,new RestAttentionContext { Revoked=true },5,mind.Ticket);
        Assert.AreEqual(-1,mind.TargetId);
        Assert.AreEqual(0,mind.Carry);
    }

    [Test]
    public void ANewMovingViewCanRecruitAttentionAfterTheOldViewWasSatisfied()
    {
        var mind = new ResidentAttention();
        var cues = new[] { Cue(8,.62f) };
        for (int i=0;i<340;i++) mind.Step(1,.05f,cues,default,mind.TargetId,mind.Ticket,1);
        Assert.AreEqual(-1,mind.TargetId);
        float old = mind.Familiarity(8);
        cues[0] = Cue(8,0,1);
        mind.Step(1,.05f,cues,default);
        Assert.AreEqual(-1,mind.TargetId);
        Assert.AreEqual(old,mind.Familiarity(8));
        cues[0] = Cue(8,.62f,1.01f);
        Assert.AreEqual(8,mind.Step(1,.05f,cues,default).TargetId);
        Assert.Less(mind.Familiarity(8),old);
        Assert.AreEqual(-1,mind.ConfirmedId);
    }

    [Test]
    public void QuietCanStayEmptyAndARealUnfinishedClueReopensAnObservedCue()
    {
        var mind = new ResidentAttention();
        var cues = new[] { Cue(2,0) };
        for (int i=0; i<120; ++i) Assert.AreEqual(-1,mind.Step(0,.05f,cues,default).TargetId);
        cues[0].Change=.54f;
        for (int i=0; i<200; ++i) mind.Step(0,.05f,cues,default,mind.TargetId,mind.Ticket,1);
        Assert.AreEqual(-1,mind.TargetId);
        cues[0].Unfinished=.5f;
        Assert.AreEqual(2,mind.Step(0,.05f,cues,default).TargetId);
    }
}
#endif
