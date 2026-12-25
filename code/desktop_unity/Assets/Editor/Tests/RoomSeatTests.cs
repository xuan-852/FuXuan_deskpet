#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public class RoomSeatTests
{
    static RoomSeatGeometry StandardLedge(float height = 0.42f) =>
        new RoomSeatGeometry(new Vector3(0.45f, height, 0f), height, 0.42f, 0.80f, Vector3.left, 0f, 1.48f);

    [Test]
    public void SeatBidRespondsToWorkDistanceAndLoad()
    {
        Assert.IsTrue(RoomBalance.PreferSeat(.55f,.4f,0,.45f));
        Assert.IsFalse(RoomBalance.PreferSeat(.55f,.4f,1,.45f));
        Assert.IsFalse(RoomBalance.PreferSeat(.55f,.4f,0,2f));
        Assert.IsFalse(RoomBalance.PreferSeat(.35f,.05f,0,.45f));
    }

    [TestCase("", false)]
    [TestCase("autonomy", false)]
    [TestCase("cycle", true)]
    [TestCase("interrupt", true)]
    [TestCase("compare_lap", true)]
    public void SeatReviewOnlyOwnsExplicitDemonstrations(string mode, bool expected)
    {
        Assert.AreEqual(expected, Model3DRenderer.IsSeatDemo(mode));
    }

    [Test]
    public void AttentionLeadsTorsoAndSparseExitKeepsSeatFrame()
    {
        var skill = new RoomSeatSkill { Composure = 1f };
        skill.Configure(StandardLedge());
        skill.SnapSeatedForComparison(SeatSilhouette.ForwardHandsOnLap);
        skill.Request(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Hold,
            Silhouette = SeatSilhouette.ForwardHandsOnLap, ViewTurnDeg = -16f,
            LookAway = true, LookOffsetDeg = new Vector2(36f, 0f), Ease = 1f });
        var first = skill.Step(.02f, Vector3.zero, 0f);
        Assert.That(skill.TorsoTurn, Is.InRange(0.001f, 1f));
        for (int i = 0; i < 70; ++i) skill.Step(.02f, Vector3.zero, 0f);
        Assert.Greater(skill.TorsoTurn, 8f);
        Assert.Greater(skill.CurrentEase, .9f);
        skill.Request(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Exit });
        var rising = skill.Step(.02f, Vector3.zero, 0f);
        Assert.AreEqual(first.DesiredFacingYaw, rising.DesiredFacingYaw, .01f);
        Assert.AreEqual(RoomSeatPhase.Rising, rising.Phase);
        skill.Reset();
        Assert.AreEqual(0f, skill.TorsoTurn);
        Assert.AreEqual(0f, skill.CurrentEase);
    }

    [Test]
    public void InvalidGeometryRejectsAndCancelsSafely()
    {
        var skill = new RoomSeatSkill();
        skill.Configure(StandardLedge());
        skill.Request(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Enter, Silhouette = SeatSilhouette.ForwardHandsOnLap });
        var f1 = skill.Step(0.05f, new Vector3(0f, 0f, 0f), 0f);
        Assert.AreEqual(RoomSeatPhase.Approaching, f1.Phase);

        // Invalid height (> 0.52 * actorHeight) triggers safe smooth cancel instead of snapping.
        skill.Configure(new RoomSeatGeometry(Vector3.zero, 0.95f, 0.4f, 0.8f, Vector3.left, 0f, 1.48f));
        var f2 = skill.Step(0.05f, new Vector3(0f, 0f, 0f), 0f);
        Assert.AreEqual(RoomSeatPhase.Cancelling, f2.Phase);
        for (int i = 0; i < 20; i++) f2 = skill.Step(0.05f, Vector3.zero, 0f);
        Assert.AreEqual(RoomSeatPhase.Idle, f2.Phase);
        Assert.IsFalse(f2.SuppressesFootLock);
    }

    [Test]
    public void FullCycleSwitchesFootLockOnlyDuringNonStandingPhases()
    {
        var skill = new RoomSeatSkill();
        skill.Configure(StandardLedge(0.45f));
        var actor = new Vector3(-0.35f, 0f, 0f);
        skill.Request(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Enter, Silhouette = SeatSilhouette.ForwardHandsOnLap });

        bool sawApproach = false, sawTurn = false, sawLower = false, sawSeated = false, sawRise = false, sawDepart = false;
        RoomSeatFeedback fb = default;
        for (int i = 0; i < 260; i++)
        {
            fb = skill.Step(0.05f, actor, fb.DesiredFacingYaw);
            actor += fb.WalkVelocity * 0.05f;
            if (fb.Phase == RoomSeatPhase.Approaching) { sawApproach = true; Assert.IsFalse(fb.SuppressesFootLock); }
            if (fb.Phase == RoomSeatPhase.Turning) { sawTurn = true; Assert.IsFalse(fb.SuppressesFootLock); }
            if (fb.Phase == RoomSeatPhase.Lowering) { sawLower = true; Assert.IsTrue(fb.SuppressesFootLock); }
            if (fb.Phase == RoomSeatPhase.Seated)
            {
                sawSeated = true;
                Assert.IsTrue(fb.SuppressesFootLock);
                Assert.IsTrue(fb.Settled);
                Assert.Greater(fb.PelvisOnLedge, 0.99f);
                Assert.AreEqual(SeatAvailableHand.None, fb.AvailableHand);
                skill.Request(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Exit });
            }
            if (fb.Phase == RoomSeatPhase.Rising)
            {
                sawRise = true;
                // Feet re-plant before hips finish rising.
                if (fb.PhaseTime > 0.45f) Assert.IsFalse(fb.SuppressesFootLock);
            }
            if (fb.Phase == RoomSeatPhase.Departing) { sawDepart = true; Assert.IsFalse(fb.SuppressesFootLock); }
            if (sawDepart && fb.Phase == RoomSeatPhase.Idle) break;
        }
        Assert.IsTrue(sawApproach && sawTurn && sawLower && sawSeated && sawRise && sawDepart);
        Assert.AreEqual(RoomSeatPhase.Idle, fb.Phase);
    }

    [Test]
    public void FreeHandAndShiftSupportUpdateAvailableHandFeedback()
    {
        var skill = new RoomSeatSkill();
        skill.Configure(StandardLedge());
        skill.SnapSeatedForComparison(SeatSilhouette.ForwardHandsOnLap);

        // Request left free hand while seated.
        skill.Request(new RoomSeatIntent
        {
            Active = true, Action = RoomSeatAction.Hold,
            Silhouette = SeatSilhouette.ForwardHandsOnLap, FreeHandSide = 1, LookAway = true,
            LookOffsetDeg = new Vector2(30f, -5f)
        });
        RoomSeatFeedback fb = default;
        for (int i = 0; i < 20; i++) fb = skill.Step(0.05f, Vector3.zero, 0f);
        Assert.AreEqual(SeatAvailableHand.Left, fb.AvailableHand);
        Assert.Greater(fb.RightHandContact, 0.9f);
        Assert.Less(fb.LeftHandContact, 0.1f);
        Assert.Greater(fb.PelvisOnLedge, 0.99f);

        // Release free hand and shift to ChinProp.
        skill.Request(new RoomSeatIntent
        {
            Active = true, Action = RoomSeatAction.ShiftSupport,
            Silhouette = SeatSilhouette.ChinProp, FreeHandSide = 0
        });
        for (int i = 0; i < 20; i++) fb = skill.Step(0.05f, Vector3.zero, 0f);
        Assert.AreEqual(SeatSilhouette.ChinProp, fb.Silhouette);
        Assert.AreEqual(HandSupportKind.Chin, fb.LeftHandSupport);
        Assert.AreEqual(HandSupportKind.Thigh, fb.RightHandSupport);
        Assert.AreEqual(SeatAvailableHand.None, fb.AvailableHand);
    }

    [Test]
    public void MidTransitionCancelReturnsSmoothlyToIdle()
    {
        var skill = new RoomSeatSkill();
        skill.Configure(StandardLedge());
        skill.Request(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Enter, Silhouette = SeatSilhouette.BackLeanHands });
        var standPos = StandardLedge().StandAnchor(0.26f);
        RoomSeatFeedback fb = default;
        for (int i = 0; i < 30; i++)
        {
            fb = skill.Step(0.05f, standPos, fb.DesiredFacingYaw);
            if (fb.Phase == RoomSeatPhase.Lowering && fb.SeatWeight > 0.35f) break;
        }
        float before = fb.SeatWeight;
        Assert.Greater(before, 0.2f);
        skill.Request(new RoomSeatIntent { Active = false, Action = RoomSeatAction.Cancel });
        fb = skill.Step(0.05f, standPos, fb.DesiredFacingYaw);
        Assert.AreEqual(RoomSeatPhase.Cancelling, fb.Phase);
        Assert.Less(fb.SeatWeight, before + 0.05f);
        for (int i = 0; i < 20; i++) fb = skill.Step(0.05f, standPos, fb.DesiredFacingYaw);
        Assert.AreEqual(RoomSeatPhase.Idle, fb.Phase);
        Assert.AreEqual(0f, fb.SeatWeight);
        Assert.AreEqual(1f, fb.LeftFootPlanted);
        Assert.AreEqual(1f, fb.RightFootPlanted);
    }

    [Test]
    public void DifferentLedgeHeightsAdjustTargetHipsProportionally()
    {
        var low = new RoomSeatSkill();
        low.Configure(StandardLedge(0.34f));
        low.SnapSeatedForComparison(SeatSilhouette.ForwardHandsOnLap);
        var lowFb = low.Step(0.05f, Vector3.zero, 0f);

        var high = new RoomSeatSkill();
        high.Configure(StandardLedge(0.50f));
        high.SnapSeatedForComparison(SeatSilhouette.ForwardHandsOnLap);
        var highFb = high.Step(0.05f, Vector3.zero, 0f);

        Assert.AreEqual(0.16f, highFb.TargetSeatWorld.y - lowFb.TargetSeatWorld.y, 0.001f);
        Assert.Greater(lowFb.LeftFootPlanted, 0.99f);
        Assert.AreEqual(0f, highFb.LeftFootPlanted);
    }

    [Test]
    public void NonWalkingPhasesEmitZeroWalkVelocity()
    {
        var skill = new RoomSeatSkill();
        skill.Configure(StandardLedge(0.42f));
        var standPos = StandardLedge(0.42f).StandAnchor(0.26f);
        skill.Request(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Enter, Silhouette = SeatSilhouette.ForwardHandsOnLap });

        RoomSeatFeedback fb = default;
        bool sawTurn = false, sawLower = false, sawSeated = false, sawRise = false, sawDepartWalk = false, sawDepartBrake = false;
        for (int i = 0; i < 200; i++)
        {
            fb = skill.Step(0.05f, standPos, fb.DesiredFacingYaw);
            if (fb.Phase == RoomSeatPhase.Turning) { sawTurn = true; Assert.AreEqual(0f, fb.WalkVelocity.magnitude, 1e-5f); }
            if (fb.Phase == RoomSeatPhase.Lowering) { sawLower = true; Assert.AreEqual(0f, fb.WalkVelocity.magnitude, 1e-5f); }
            if (fb.Phase == RoomSeatPhase.Seated)
            {
                sawSeated = true;
                Assert.AreEqual(0f, fb.WalkVelocity.magnitude, 1e-5f);
                skill.Request(new RoomSeatIntent { Active = true, Action = RoomSeatAction.Exit });
            }
            if (fb.Phase == RoomSeatPhase.Rising) { sawRise = true; Assert.AreEqual(0f, fb.WalkVelocity.magnitude, 1e-5f); }
            if (fb.Phase == RoomSeatPhase.Departing)
            {
                if (fb.WalkVelocity.magnitude > 0.1f) sawDepartWalk = true;
                else sawDepartBrake = true;
            }
            if (sawDepartWalk && fb.Phase == RoomSeatPhase.Idle) break;
        }
        Assert.IsTrue(sawTurn && sawLower && sawSeated && sawRise && sawDepartWalk && sawDepartBrake);
    }
}
#endif
