#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;

public sealed class RestSupportTests
{
    static RestSupportInput SingleArm(float burden = .7f, float wrist = .9f)
    {
        return new RestSupportInput
        {
            LeftRequest = .7f,
            RightRequest = 0f,
            LeftWrist = wrist,
            RightWrist = 0f,
            BodyBurden = burden
        };
    }

    static RestSupportInput TwoArms(float leftBurden, float rightBurden, float burden = .1f,
        float leftWrist = 1f, float rightWrist = 1f)
    {
        return new RestSupportInput
        {
            LeftRequest = .7f,
            RightRequest = .7f,
            LeftWrist = leftWrist,
            RightWrist = rightWrist,
            BodyBurden = burden,
            LeftBurden = leftBurden,
            RightBurden = rightBurden
        };
    }

    [Test]
    public void RemovingBurdenReleasesRaisedSupportHands()
    {
        RestSupportInput loaded = SingleArm();
        RestSupportDecision held = RestSupport.EvaluateOnce(loaded, RestSupportChoice.LeftOnly);
        Assert.AreEqual(RestSupportChoice.LeftOnly, held.Choice);
        Assert.AreEqual(RestSupportAction.Continue, held.Action);
        Assert.AreEqual(.7f, held.LeftStrength, 1e-5f);
        Assert.IsTrue(held.LeftEffective);

        RestSupportInput unloaded = loaded;
        unloaded.BodyBurden = 0f;
        RestSupportDecision released = RestSupport.EvaluateOnce(unloaded, RestSupportChoice.LeftOnly);
        Assert.AreEqual(RestSupportChoice.BothDown, released.Choice);
        Assert.AreEqual(RestSupportAction.ReleaseBoth, released.Action);
        Assert.Zero(released.LeftStrength);
        Assert.Zero(released.RightStrength);
        Assert.IsFalse(released.LeftEffective);
    }

    [Test]
    public void HoldingConstraintKeepsHandsAndOutranksCostRelease()
    {
        RestSupportInput carried = TwoArms(0f, 0f, 0f);
        carried.Carrying = true;
        RestSupportDecision decision = RestSupport.EvaluateOnce(carried);
        Assert.AreEqual(RestSupportChoice.Both, decision.Choice);
        Assert.AreEqual(RestSupportAction.Continue, decision.Action);
        Assert.AreEqual(.7f, decision.LeftStrength, 1e-5f);
        Assert.AreEqual(.7f, decision.RightStrength, 1e-5f);
        Assert.IsFalse(decision.LeftEffective);
        Assert.IsFalse(decision.RightEffective);

        RestSupportInput oneHeld = TwoArms(0f, 0f, 0f);
        oneHeld.LeftHolding = true;
        RestSupportDecision one = RestSupport.EvaluateOnce(oneHeld);
        Assert.AreEqual(RestSupportChoice.LeftOnly, one.Choice);
        Assert.AreEqual(RestSupportAction.ReleaseRight, one.Action);
        Assert.AreEqual(.7f, one.LeftStrength, 1e-5f);
        Assert.Zero(one.RightStrength);
        Assert.IsFalse(one.LeftEffective);
    }

    [Test]
    public void HeldSideLockDoesNotRetainAFreeZeroBenefitHand()
    {
        RestSupportInput leftHeld = new RestSupportInput
        {
            LeftRequest = .7f,
            RightRequest = .1f,
            LeftWrist = .8f,
            RightWrist = .8f,
            LeftHolding = true
        };
        RestSupportDecision left = RestSupport.EvaluateOnce(leftHeld, RestSupportChoice.Both);
        Assert.AreEqual(RestSupportChoice.LeftOnly, left.Choice);
        Assert.AreEqual(RestSupportAction.ReleaseRight, left.Action);
        Assert.AreEqual(.7f, left.LeftStrength, 1e-5f);
        Assert.Zero(left.RightStrength);
        Assert.IsFalse(left.LeftEffective);
        Assert.IsFalse(left.RightEffective);

        RestSupportInput rightHeld = new RestSupportInput
        {
            LeftRequest = .1f,
            RightRequest = .7f,
            LeftWrist = .8f,
            RightWrist = .8f,
            RightHolding = true
        };
        RestSupportDecision right = RestSupport.EvaluateOnce(rightHeld, RestSupportChoice.Both);
        Assert.AreEqual(RestSupportChoice.RightOnly, right.Choice);
        Assert.AreEqual(RestSupportAction.ReleaseLeft, right.Action);
        Assert.Zero(right.LeftStrength);
        Assert.AreEqual(.7f, right.RightStrength, 1e-5f);
        Assert.IsFalse(right.LeftEffective);
        Assert.IsFalse(right.RightEffective);

        var support = new RestSupport();
        support.Reset(RestSupportChoice.Both);
        for (int round = 0; round < 6; round++)
        {
            RestSupportDecision l = support.Evaluate(leftHeld);
            Assert.AreEqual(RestSupportChoice.LeftOnly, l.Choice);
            Assert.Zero(l.RightStrength);
            Assert.IsFalse(l.RightEffective);
            RestSupportDecision r = support.Evaluate(rightHeld);
            Assert.AreEqual(RestSupportChoice.RightOnly, r.Choice);
            Assert.Zero(r.LeftStrength);
            Assert.IsFalse(r.LeftEffective);
        }
        Assert.AreEqual(RestSupportChoice.RightOnly, support.Previous);
    }

    [Test]
    public void EffectiveBurdenStillKeepsHeldSideAndEffectiveFreeSide()
    {
        RestSupportInput input = new RestSupportInput
        {
            LeftRequest = .7f,
            RightRequest = .7f,
            LeftWrist = .8f,
            RightWrist = .8f,
            BodyBurden = .7f,
            LeftHolding = true
        };
        RestSupportDecision sticky = RestSupport.EvaluateOnce(input, RestSupportChoice.Both);
        Assert.AreEqual(RestSupportChoice.Both, sticky.Choice);
        Assert.AreEqual(RestSupportAction.Continue, sticky.Action);
        Assert.AreEqual(.7f, sticky.LeftStrength, 1e-5f);
        Assert.AreEqual(.7f, sticky.RightStrength, 1e-5f);
        Assert.IsFalse(sticky.LeftEffective);
        Assert.IsTrue(sticky.RightEffective);

        RestSupportDecision fresh = RestSupport.EvaluateOnce(input);
        Assert.AreEqual(RestSupportChoice.Both, fresh.Choice);
        Assert.IsTrue(fresh.RightEffective);
        Assert.IsFalse(fresh.LeftEffective);
    }

    [Test]
    public void UnreadyFreeHandIsNotHeldByHysteresisOverManyRounds()
    {
        RestSupportInput input = SingleArm(.9f, .2f);
        var support = new RestSupport();
        support.Reset(RestSupportChoice.LeftOnly);
        for (int round = 0; round < 8; round++)
        {
            RestSupportDecision decision = support.Evaluate(input);
            Assert.AreEqual(RestSupportChoice.BothDown, decision.Choice);
            Assert.Zero(decision.LeftStrength);
            Assert.IsFalse(decision.LeftEffective);
        }
        Assert.AreEqual(RestSupportChoice.BothDown, support.Previous);
    }

    [Test]
    public void SwappingLeftAndRightBurdenChangesChosenSide()
    {
        RestSupportInput leftHeavy = TwoArms(.6f, 0f);
        RestSupportDecision left = RestSupport.EvaluateOnce(leftHeavy);
        Assert.AreEqual(RestSupportChoice.LeftOnly, left.Choice);
        Assert.AreEqual(RestSupportAction.ReleaseRight, left.Action);
        Assert.AreEqual(1, left.PrimarySide);
        Assert.AreEqual(.7f, left.LeftStrength, 1e-5f);
        Assert.Zero(left.RightStrength);
        Assert.IsTrue(left.LeftEffective);
        Assert.IsFalse(left.RightEffective);

        RestSupportInput rightHeavy = leftHeavy;
        rightHeavy.LeftBurden = 0f;
        rightHeavy.RightBurden = .6f;
        RestSupportDecision right = RestSupport.EvaluateOnce(rightHeavy);
        Assert.AreEqual(RestSupportChoice.RightOnly, right.Choice);
        Assert.AreEqual(RestSupportAction.ReleaseLeft, right.Action);
        Assert.AreEqual(-1, right.PrimarySide);
        Assert.AreEqual(.7f, right.RightStrength, 1e-5f);
        Assert.Zero(right.LeftStrength);
        Assert.IsTrue(right.RightEffective);
        Assert.IsFalse(right.LeftEffective);
    }

    [Test]
    public void WristOutOfPositionEarnsNoRecovery()
    {
        Assert.Zero(RestSupport.WristReadiness(0f));
        Assert.Zero(RestSupport.WristReadiness(.2f));
        Assert.Zero(RestSupport.WristReadiness(RestSupport.ReadyLow - .01f));
        Assert.Greater(RestSupport.WristReadiness(.5f), 0f);
        Assert.Less(RestSupport.WristReadiness(.5f), 1f);
        Assert.AreEqual(1f, RestSupport.WristReadiness(RestSupport.ReadyHigh), 1e-6f);
        Assert.AreEqual(1f, RestSupport.WristReadiness(.95f), 1e-6f);

        RestSupportInput high = SingleArm(.9f, .9f);
        RestSupportDecision up = RestSupport.EvaluateOnce(high, RestSupportChoice.LeftOnly);
        Assert.AreEqual(RestSupportChoice.LeftOnly, up.Choice);
        Assert.IsTrue(up.LeftEffective);

        RestSupportInput low = high;
        low.LeftWrist = .2f;
        RestSupportDecision notArrived = RestSupport.EvaluateOnce(low, RestSupportChoice.LeftOnly);
        Assert.AreEqual(RestSupportChoice.BothDown, notArrived.Choice);
        Assert.AreEqual(RestSupportAction.ReleaseBoth, notArrived.Action);
        Assert.IsFalse(notArrived.LeftEffective);
        Assert.Zero(notArrived.LeftStrength);
    }

    [Test]
    public void EffectiveSupportOutranksAnUnreadyRequestOnTheOtherSide()
    {
        RestSupportInput input = TwoArms(.3f, 0f, .5f, .9f, .2f);
        RestSupportDecision decision = RestSupport.EvaluateOnce(input);
        Assert.AreEqual(RestSupportChoice.LeftOnly, decision.Choice);
        Assert.AreEqual(RestSupportAction.ReleaseRight, decision.Action);
        Assert.IsTrue(decision.LeftEffective);
        Assert.IsFalse(decision.RightEffective);
        Assert.Zero(decision.RightStrength);
    }

    [Test]
    public void ThresholdNeighbourhoodDoesNotFlipBackAndForth()
    {
        RestSupportInput input = SingleArm(.7f, .9f);
        var lamp = new RestSupport();
        RestSupportDecision start = lamp.Evaluate(input);
        Assert.AreEqual(RestSupportChoice.LeftOnly, start.Choice);

        float[] nearThreshold = { .30f, .34f, .30f, .34f, .30f, .34f };
        for (int i = 0; i < nearThreshold.Length; i++)
        {
            input.BodyBurden = nearThreshold[i];
            Assert.AreEqual(RestSupportChoice.LeftOnly, lamp.Evaluate(input).Choice);
        }

        input.BodyBurden = .2f;
        Assert.AreEqual(RestSupportChoice.BothDown, lamp.Evaluate(input).Choice);
        float[] upperSide = { .34f, .30f, .34f, .30f, .34f };
        for (int i = 0; i < upperSide.Length; i++)
        {
            input.BodyBurden = upperSide[i];
            Assert.AreEqual(RestSupportChoice.BothDown, lamp.Evaluate(input).Choice);
        }
    }

    [Test]
    public void BurdenCurveIsMonotonicForAFixedRequest()
    {
        RestSupportInput input = SingleArm(0f, .9f);
        bool supported = false;
        float engageAt = -1f;
        for (int step = 0; step <= 20; step++)
        {
            float burden = step * .05f;
            input.BodyBurden = burden;
            RestSupportDecision decision = RestSupport.EvaluateOnce(input);
            bool keeps = decision.Choice == RestSupportChoice.LeftOnly;
            if (keeps && !supported)
            {
                supported = true;
                engageAt = burden;
            }
            Assert.AreEqual(supported, keeps, "choice changed at burden " + burden);
            Assert.AreEqual(keeps ? .7f : 0f, decision.LeftStrength, 1e-5f);
        }
        Assert.Greater(engageAt, 0f);
        Assert.Less(engageAt, 1f);

        input.BodyBurden = 1f;
        RestSupportDecision full = RestSupport.EvaluateOnce(input);
        Assert.AreEqual(RestSupportChoice.LeftOnly, full.Choice);
        Assert.AreEqual(.7f, full.Strength, 1e-5f);
    }

    [Test]
    public void NoRequestNeverInventsSupportAndInvalidInputsStayFinite()
    {
        RestSupportInput none = new RestSupportInput
        {
            LeftWrist = 1f, RightWrist = 1f, BodyBurden = 1f
        };
        RestSupportDecision idle = RestSupport.EvaluateOnce(none);
        Assert.AreEqual(RestSupportChoice.BothDown, idle.Choice);
        Assert.AreEqual(RestSupportAction.None, idle.Action);
        Assert.Zero(idle.PrimarySide);
        Assert.Zero(idle.Strength);

        RestSupportInput bad = new RestSupportInput
        {
            LeftRequest = float.NaN,
            RightRequest = -2f,
            LeftWrist = float.PositiveInfinity,
            RightWrist = float.NaN,
            BodyBurden = float.NaN
        };
        RestSupportDecision safe = new RestSupport().Evaluate(bad);
        Assert.AreEqual(RestSupportChoice.BothDown, safe.Choice);
        Assert.AreEqual(RestSupportAction.None, safe.Action);
        Assert.IsFalse(float.IsNaN(safe.Cost) || float.IsInfinity(safe.Cost));
    }

    [Test]
    public void EvaluateTracksPreviousChoiceAndResetReturnsToDown()
    {
        var support = new RestSupport();
        Assert.AreEqual(RestSupportChoice.BothDown, support.Previous);
        support.Evaluate(SingleArm(.9f, .9f));
        Assert.AreEqual(RestSupportChoice.LeftOnly, support.Previous);
        support.Reset();
        Assert.AreEqual(RestSupportChoice.BothDown, support.Previous);
    }
}
#endif
