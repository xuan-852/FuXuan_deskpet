#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;

public sealed class RestAttentionTests
{
    static RestAttentionCandidate Candidate(int id, float change, float known, float unfinished,
        float expense, bool visible = true)
    {
        return new RestAttentionCandidate
        {
            Id = id,
            Visible = visible,
            Change = change,
            Known = known,
            Unfinished = unfinished,
            Expense = expense
        };
    }

    [Test]
    public void NoStimulusAllowsEmptyAttention()
    {
        var context = RestAttentionContext.Default;
        RestAttentionDecision empty = RestAttention.EvaluateOnce(null, context);
        Assert.AreEqual(RestAttentionMode.None, empty.Mode);
        Assert.AreEqual(-1, empty.TargetId);
        Assert.Zero(empty.Attention);
        Assert.IsFalse(empty.WorthTurning);
        Assert.IsTrue(empty.Observable);
        Assert.IsTrue(empty.KeepSupport);
        Assert.IsFalse(empty.Yielded);

        RestAttentionCandidate quiet = Candidate(4, 0f, 0f, .9f, 0f);
        RestAttentionDecision still = RestAttention.EvaluateOnce(new[] { quiet }, context);
        Assert.AreEqual(RestAttentionMode.None, still.Mode);
        Assert.AreEqual(-1, still.TargetId);
        Assert.Zero(still.Attention);

        RestAttentionCandidate hidden = Candidate(4, .9f, 0f, .9f, 0f, false);
        Assert.AreEqual(RestAttentionMode.None, RestAttention.EvaluateOnce(new[] { hidden }, context).Mode);
        RestAttentionCandidate invalid = Candidate(-1, .9f, 0f, .9f, 0f);
        Assert.AreEqual(RestAttentionMode.None, RestAttention.EvaluateOnce(new[] { invalid }, context).Mode);
    }

    [Test]
    public void SameSlightChangeIsIgnoredWhenFamiliarAndGlancedOnceWhenUnresolved()
    {
        var familiar = Candidate(11, .12f, .9f, 0f, .05f);
        RestAttentionDecision ignored = RestAttention.EvaluateOnce(new[] { familiar }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.None, ignored.Mode);
        Assert.AreEqual(-1, ignored.TargetId);
        Assert.IsTrue(ignored.KeepSupport);

        var unresolved = Candidate(11, .12f, .9f, .9f, .05f);
        var attention = new RestAttention();
        RestAttentionDecision glance = attention.Evaluate(new[] { unresolved }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.Glance, glance.Mode);
        Assert.AreEqual(11, glance.TargetId);
        Assert.Greater(glance.Attention, 0f);
        Assert.Less(glance.Attention, 1f);
        Assert.IsFalse(glance.WorthTurning);
        Assert.IsTrue(glance.KeepSupport);
        Assert.AreEqual(.12f, attention.SeenChange(11), 1e-5f);

        RestAttentionDecision repeated = attention.Evaluate(new[] { unresolved }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.None, repeated.Mode);
        Assert.AreEqual(-1, repeated.TargetId);
        Assert.Zero(repeated.Attention);
    }

    [Test]
    public void RepeatedIdenticalChangeStaysIgnoredButALargerChangeCanAttendAgain()
    {
        var input = Candidate(21, .12f, .9f, .9f, .05f);
        var attention = new RestAttention();
        Assert.AreEqual(RestAttentionMode.Glance, attention.Evaluate(new[] { input }, RestAttentionContext.Default).Mode);
        for (int i = 0; i < 12; i++)
            Assert.AreEqual(RestAttentionMode.None, attention.Evaluate(new[] { input }, RestAttentionContext.Default).Mode);

        var larger = Candidate(21, .30f, .9f, .9f, .05f);
        RestAttentionDecision again = attention.Evaluate(new[] { larger }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.Glance, again.Mode);
        Assert.AreEqual(21, again.TargetId);
        Assert.AreEqual(.30f, attention.SeenChange(21), 1e-5f);
        Assert.AreEqual(RestAttentionMode.None, attention.Evaluate(new[] { larger }, RestAttentionContext.Default).Mode);
    }

    [Test]
    public void ContinuousWindDoesNotPeriodicallyGrabAttention()
    {
        var wind = Candidate(31, .25f, .1f, .1f, 0f);
        var attention = new RestAttention();
        int total = 0;
        int afterFirstCycle = 0;
        for (int frame = 0; frame < 120; frame++)
        {
            wind.Change = frame % 10 == 5 ? .45f : .25f;
            RestAttentionDecision decision = attention.Evaluate(new[] { wind }, RestAttentionContext.Default);
            if (decision.TargetId == 31) total++;
            if (frame >= 10 && decision.TargetId == 31) afterFirstCycle++;
        }
        Assert.Greater(total, 0);
        Assert.IsTrue(total <= 2);
        Assert.AreEqual(0, afterFirstCycle);
    }

    [Test]
    public void StrongNovelChangeMayTurnWhileViewingCostCanSuppressIt()
    {
        var strong = Candidate(41, .60f, .1f, .3f, .1f);
        RestAttentionDecision turn = RestAttention.EvaluateOnce(new[] { strong }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.Turn, turn.Mode);
        Assert.AreEqual(41, turn.TargetId);
        Assert.IsTrue(turn.WorthTurning);
        Assert.IsFalse(turn.KeepSupport);
        Assert.Greater(turn.Attention, RestAttention.TurnThreshold);
        Assert.IsTrue(turn.Attention <= 1f);

        var slight = Candidate(42, .15f, .8f, .4f, 0f);
        RestAttentionDecision cheap = RestAttention.EvaluateOnce(new[] { slight }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.Glance, cheap.Mode);
        Assert.IsFalse(cheap.WorthTurning);

        slight.Expense = 1f;
        RestAttentionDecision expensive = RestAttention.EvaluateOnce(new[] { slight }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.None, expensive.Mode);
        Assert.AreEqual(-1, expensive.TargetId);
    }

    [Test]
    public void CheaperOfTwoSimilarObjectsWinsByViewingCost()
    {
        var cheap = Candidate(51, .30f, .2f, .5f, .1f);
        var costly = Candidate(52, .30f, .2f, .5f, .8f);
        RestAttentionDecision decision = RestAttention.EvaluateOnce(new[] { costly, cheap }, RestAttentionContext.Default);
        Assert.AreEqual(51, decision.TargetId);
        Assert.AreEqual(RestAttentionMode.Turn, decision.Mode);
        Assert.Greater(decision.Value, 0f);

        RestAttentionDecision costlyAlone = RestAttention.EvaluateOnce(new[] { costly }, RestAttentionContext.Default);
        Assert.Less(costlyAlone.Value, decision.Value);
        Assert.IsFalse(costlyAlone.WorthTurning);
    }

    [Test]
    public void OcclusionDoesNotFabricateAnObservation()
    {
        var input = Candidate(61, .50f, .1f, .2f, 0f);
        var attention = new RestAttention();
        var covered = new RestAttentionContext { Occluded = true };
        RestAttentionDecision hidden = attention.Evaluate(new[] { input }, covered);
        Assert.AreEqual(RestAttentionMode.None, hidden.Mode);
        Assert.AreEqual(-1, hidden.TargetId);
        Assert.Zero(hidden.Attention);
        Assert.IsFalse(hidden.Observable);
        Assert.IsFalse(hidden.Yielded);
        Assert.IsTrue(hidden.KeepSupport);
        Assert.Zero(attention.SeenChange(61));
        Assert.Zero(attention.RememberedCount);

        RestAttentionDecision revealed = attention.Evaluate(new[] { input }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.Turn, revealed.Mode);
        Assert.AreEqual(61, revealed.TargetId);
        Assert.IsTrue(revealed.Observable);
        Assert.AreEqual(.50f, attention.SeenChange(61), 1e-5f);

        var unseen = Candidate(62, .50f, .1f, .2f, 0f, false);
        var attention2 = new RestAttention();
        Assert.AreEqual(RestAttentionMode.None, attention2.Evaluate(new[] { unseen }, RestAttentionContext.Default).Mode);
        Assert.Zero(attention2.SeenChange(62));
        unseen.Visible = true;
        Assert.AreEqual(62, attention2.Evaluate(new[] { unseen }, RestAttentionContext.Default).TargetId);
    }

    [Test]
    public void UserPreemptionYieldsImmediatelyWithoutConsumingObservation()
    {
        var input = Candidate(71, .60f, .1f, .3f, .05f);
        var attention = new RestAttention();
        var preempted = new RestAttentionContext { UserPreempted = true };
        RestAttentionDecision yield = attention.Evaluate(new[] { input }, preempted);
        Assert.AreEqual(RestAttentionMode.None, yield.Mode);
        Assert.AreEqual(-1, yield.TargetId);
        Assert.Zero(yield.Attention);
        Assert.IsFalse(yield.WorthTurning);
        Assert.IsTrue(yield.Yielded);
        Assert.IsTrue(yield.KeepSupport);
        Assert.Zero(attention.SeenChange(71));
        Assert.Zero(attention.RememberedCount);

        var revoked = new RestAttentionContext { Revoked = true };
        Assert.IsTrue(attention.Evaluate(new[] { input }, revoked).Yielded);
        Assert.Zero(attention.SeenChange(71));

        RestAttentionDecision active = attention.Evaluate(new[] { input }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.Turn, active.Mode);
        Assert.AreEqual(71, active.TargetId);
        Assert.IsFalse(active.Yielded);

        // Preemption returns at once even if the object was previously attended.
        Assert.IsTrue(attention.Evaluate(new[] { input }, preempted).Yielded);
        Assert.AreEqual(RestAttentionMode.None, attention.Evaluate(new[] { input }, preempted).Mode);
    }

    [Test]
    public void SameIntensityNewEventAfterCalmAttendsAgainWhileContinuousRepeatStaysIgnored()
    {
        var input = Candidate(8, 1f, 0f, 1f, 0f);
        var tracker = new RestAttention();
        RestAttentionDecision first = tracker.Evaluate(new[] { input }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.Turn, first.Mode);
        Assert.AreEqual(8, first.TargetId);
        Assert.AreEqual(1f, tracker.SeenChange(8), 1e-5f);

        input.Change = 0f;
        input.Unfinished = 0f;
        Assert.AreEqual(RestAttentionMode.None, tracker.Evaluate(new[] { input }, RestAttentionContext.Default).Mode);
        Assert.AreEqual(1f, tracker.SeenChange(8), 1e-5f);
        Assert.AreEqual(RestAttentionMode.None, tracker.Evaluate(new[] { input }, RestAttentionContext.Default).Mode);
        // A quiet trough alone is not new evidence and must not rewrite SeenChange.
        Assert.AreEqual(1f, tracker.SeenChange(8), 1e-5f);

        input.Change = 1f;
        input.Unfinished = 1f;
        RestAttentionDecision sameStrength = tracker.Evaluate(new[] { input }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.Turn, sameStrength.Mode);
        Assert.AreEqual(8, sameStrength.TargetId);
        Assert.AreEqual(first.Attention, sameStrength.Attention, 1e-5f);
        for (int i = 0; i < 6; i++)
            Assert.AreEqual(RestAttentionMode.None, tracker.Evaluate(new[] { input }, RestAttentionContext.Default).Mode);

        var continuous = new RestAttention();
        var steady = Candidate(8, 1f, 0f, 1f, 0f);
        Assert.AreEqual(RestAttentionMode.Turn, continuous.Evaluate(new[] { steady }, RestAttentionContext.Default).Mode);
        for (int i = 0; i < 6; i++)
            Assert.AreEqual(RestAttentionMode.None, continuous.Evaluate(new[] { steady }, RestAttentionContext.Default).Mode);
    }

    [Test]
    public void NewEvidenceOrNewUnfinishedRoundReattendsSameIntensity()
    {
        var input = Candidate(9, 1f, .2f, .2f, 0f);
        var tracker = new RestAttention();
        Assert.AreEqual(RestAttentionMode.Turn, tracker.Evaluate(new[] { input }, RestAttentionContext.Default).Mode);
        for (int i = 0; i < 3; i++)
            Assert.AreEqual(RestAttentionMode.None, tracker.Evaluate(new[] { input }, RestAttentionContext.Default).Mode);

        input.Unfinished = .9f;
        RestAttentionDecision newClue = tracker.Evaluate(new[] { input }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.Turn, newClue.Mode);
        Assert.AreEqual(9, newClue.TargetId);
        Assert.AreEqual(RestAttentionMode.None, tracker.Evaluate(new[] { input }, RestAttentionContext.Default).Mode);

        input.Unfinished = 0f;
        Assert.AreEqual(RestAttentionMode.None, tracker.Evaluate(new[] { input }, RestAttentionContext.Default).Mode);
        input.Unfinished = .9f;
        RestAttentionDecision newRound = tracker.Evaluate(new[] { input }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.Turn, newRound.Mode);
        Assert.AreEqual(9, newRound.TargetId);

        input.Unfinished = .93f;
        Assert.AreEqual(RestAttentionMode.None, tracker.Evaluate(new[] { input }, RestAttentionContext.Default).Mode);
    }

    [Test]
    public void NewEvidenceRearmIsPerObjectAndDoesNotResetOtherObjects()
    {
        var a = Candidate(11, .5f, .1f, .3f, 0f);
        var b = Candidate(12, .5f, .1f, .3f, .4f);
        var tracker = new RestAttention();
        RestAttentionDecision first = tracker.Evaluate(new[] { a, b }, RestAttentionContext.Default);
        Assert.AreEqual(11, first.TargetId);
        Assert.AreEqual(RestAttentionMode.Turn, first.Mode);
        RestAttentionDecision second = tracker.Evaluate(new[] { a, b }, RestAttentionContext.Default);
        Assert.AreEqual(12, second.TargetId);
        Assert.AreEqual(RestAttentionMode.Turn, second.Mode);
        Assert.AreEqual(RestAttentionMode.None, tracker.Evaluate(new[] { a, b }, RestAttentionContext.Default).Mode);

        // Only A receives new evidence / a new unresolved round; B keeps its
        // existing high-water mark and must not be globally reset.
        a.Unfinished = .9f;
        RestAttentionDecision again = tracker.Evaluate(new[] { a, b }, RestAttentionContext.Default);
        Assert.AreEqual(11, again.TargetId);
        Assert.AreEqual(RestAttentionMode.Turn, again.Mode);
        Assert.AreEqual(.5f, tracker.SeenChange(12), 1e-5f);

        Assert.AreEqual(RestAttentionMode.None, tracker.Evaluate(new[] { a, b }, RestAttentionContext.Default).Mode);
        Assert.AreEqual(.5f, tracker.SeenChange(11), 1e-5f);
        Assert.AreEqual(.5f, tracker.SeenChange(12), 1e-5f);
    }

    [Test]
    public void PeriodicWaveformWithMultiFrameLowTroughsDoesNotRetrigger()
    {
        var wave = Candidate(8, .2f, 0f, 0f, 0f);
        var tracker = new RestAttention();
        float[] pattern = { .2f, 0f, 0f };
        int peaks = 0;
        int attends = 0;
        int afterFirstPeak = 0;
        for (int frame = 0; frame < 36; frame++)
        {
            wave.Change = pattern[frame % pattern.Length];
            RestAttentionDecision decision = tracker.Evaluate(new[] { wave }, RestAttentionContext.Default);
            if (frame % pattern.Length == 0) peaks++;
            if (decision.TargetId == 8)
            {
                attends++;
                if (frame > 0) afterFirstPeak++;
            }
        }
        Assert.AreEqual(12, peaks);
        Assert.AreEqual(1, attends);
        Assert.AreEqual(0, afterFirstPeak);
        Assert.AreEqual(.2f, tracker.SeenChange(8), 1e-5f);
    }

    [Test]
    public void ContinuousWindWithBriefZeroTroughStillStaysSuppressed()
    {
        var wind = Candidate(13, .5f, .1f, .1f, 0f);
        var tracker = new RestAttention();
        float[] pattern = { .5f, .3f, .05f, 0f, .05f, .3f };
        int attends = 0;
        int afterFirstFrame = 0;
        for (int frame = 0; frame < 96; frame++)
        {
            wind.Change = pattern[frame % pattern.Length];
            RestAttentionDecision decision = tracker.Evaluate(new[] { wind }, RestAttentionContext.Default);
            if (decision.TargetId == 13)
            {
                attends++;
                if (frame > 0) afterFirstFrame++;
            }
        }
        Assert.Greater(attends, 0);
        Assert.AreEqual(0, afterFirstFrame);
    }

    [Test]
    public void ExistingSupportCanStayWhenAttentionIsEmptyOrGlanceOnly()
    {
        RestAttentionDecision empty = RestAttention.EvaluateOnce(
            new[] { Candidate(81, 0f, 0f, .9f, 0f) }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.None, empty.Mode);
        Assert.IsTrue(empty.KeepSupport);

        RestAttentionDecision glance = RestAttention.EvaluateOnce(
            new[] { Candidate(82, .12f, .9f, .9f, .05f) }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.Glance, glance.Mode);
        Assert.IsFalse(glance.WorthTurning);
        Assert.IsTrue(glance.KeepSupport);

        RestAttentionDecision turn = RestAttention.EvaluateOnce(
            new[] { Candidate(83, .60f, .1f, .3f, .1f) }, RestAttentionContext.Default);
        Assert.AreEqual(RestAttentionMode.Turn, turn.Mode);
        Assert.IsTrue(turn.WorthTurning);
        Assert.IsFalse(turn.KeepSupport);

        RestAttentionDecision occluded = RestAttention.EvaluateOnce(
            new[] { Candidate(84, .60f, .1f, .3f, .1f) },
            new RestAttentionContext { Occluded = true });
        Assert.IsTrue(occluded.KeepSupport);

        RestAttentionDecision yielded = RestAttention.EvaluateOnce(
            new[] { Candidate(85, .60f, .1f, .3f, .1f) },
            new RestAttentionContext { UserPreempted = true });
        Assert.IsTrue(yielded.KeepSupport);
    }

    [Test]
    public void RenamingAndSwappingOpaqueObjectIdsDoesNotChangeTheChoice()
    {
        var first = Candidate(7, .60f, .1f, .3f, .1f);
        var second = Candidate(42, .15f, .7f, .1f, .5f);
        RestAttentionDecision a = RestAttention.EvaluateOnce(new[] { first, second }, RestAttentionContext.Default);
        Assert.AreEqual(7, a.TargetId);
        Assert.AreEqual(RestAttentionMode.Turn, a.Mode);

        var renamedFirst = first;
        renamedFirst.Id = 900;
        var renamedSecond = second;
        renamedSecond.Id = 3;
        RestAttentionDecision b = RestAttention.EvaluateOnce(new[] { renamedSecond, renamedFirst }, RestAttentionContext.Default);
        Assert.AreEqual(900, b.TargetId);
        Assert.AreEqual(a.Mode, b.Mode);
        Assert.AreEqual(a.WorthTurning, b.WorthTurning);
        Assert.AreEqual(a.Attention, b.Attention, 1e-5f);

        var swappedFirst = first;
        swappedFirst.Id = 42;
        var swappedSecond = second;
        swappedSecond.Id = 7;
        RestAttentionDecision c = RestAttention.EvaluateOnce(new[] { swappedSecond, swappedFirst }, RestAttentionContext.Default);
        Assert.AreEqual(42, c.TargetId);
        Assert.AreEqual(a.Mode, c.Mode);
        Assert.AreEqual(a.Attention, c.Attention, 1e-5f);
    }
}
#endif
