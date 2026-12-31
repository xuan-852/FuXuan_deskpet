#if UNITY_EDITOR
using System;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using Light = Flight38.Light;
using Draft = FxRuntime.PlanDraft;
using Frame = FxRuntime.PlanFrame;

public sealed class R38LightPolicyTests
{
    // Bind the internal policy from the player assembly once per test.
    delegate Draft Decide(Frame f, Draft draft, int count, Light a, Light b,
        Vector2 sa, Vector2 sb, Vector3 chest, Vector3 left, Vector3 right);
    Decide decide;
    Func<int> target;
    Action reset;
    M18Input sense;
    Vector3 left, right;
    float yaw;
    double clock;

    [SetUp]
    public void Setup()
    {
        var type = typeof(FxRuntime).Assembly.GetType("R38LightPolicy", true);
        var policy = Activator.CreateInstance(type, true);
        decide = (Decide)Delegate.CreateDelegate(typeof(Decide), policy, type.GetMethod("Decide"));
        target = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), policy, type.GetProperty("TargetId").GetMethod);
        reset = (Action)Delegate.CreateDelegate(typeof(Action), policy, type.GetMethod("Reset"));
        sense = new M18Input { Free = true, Stable = true, GoalLeadSeconds = .25f };
        left = new Vector3(.19f, -.37f, .04f);
        right = new Vector3(-.19f, -.37f, .04f);
        yaw = 0;
        clock = 0;
    }

    static Light At(float x, float y = -.05f, int id = 1, float z = .29f) =>
        new Light { Id = id, Position = new Vector3(x, y, z) };

    static Vector2 ScreenOf(Light l) =>
        new Vector2(.5f + .4f * l.Position.x, .5f - .4f * l.Position.y);

    Draft Tick(Light a, Light b = default, int count = 1, Draft draft = default)
    {
        var f = new Frame(default, default, sense, sense, default, default, default, default,
            true, true, true, false, 0, 300, 435, yaw, clock);
        clock += .25;
        return decide(f, draft, count, a, b, ScreenOf(a), ScreenOf(b), default, left, right);
    }

    M18Plan Follow(Light light)
    {
        var p = Tick(light).Plan;
        for (int i = 1; i < 5; ++i) p = Tick(light).Plan;
        return p;
    }

    [Test]
    public void FocusSurvivesSlotSwapButNotLossOrReplacement()
    {
        var near = At(.16f);
        var far = At(-.69f, .35f, 2);
        Assert.IsFalse(Tick(far, near, 2).Plan.FollowWithHead);
        Assert.AreEqual(1, target());
        var p = Tick(near, far, 2).Plan;
        Assert.IsTrue(p.FollowWithHead);
        Assert.AreEqual(ScreenOf(near).x, p.X);
        Assert.Greater(Follow(near).Reach, 0);
        p = Tick(At(.16f, id: 3)).Plan;
        Assert.AreEqual(3, target());
        Assert.IsFalse(p.FollowWithHead);
        Assert.Zero(p.Reach);
        var empty = Tick(near, count: 0, draft: new Draft { Travel = .18f });
        Assert.AreEqual(-1, target());
        Assert.AreEqual(.18f, empty.Travel);
        Assert.AreEqual(M18Focus.None, empty.Plan.Look);
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void NearAndFarGiveDifferentMotorGoals(int sign)
    {
        var far = At(.69f * sign, .38f);
        Assert.Zero(Tick(far).Plan.Reach);
        var d = Tick(far);
        Assert.AreEqual(M18Focus.Horizon, d.Plan.Look);
        Assert.Less(d.RoomFacing.Value * sign, -22);
        Assert.Zero(d.Plan.Reach);
        reset();
        var high = new M18Goal(Follow(At(.16f * sign, .08f)));
        reset();
        clock = 84284;
        var low = new M18Goal(Follow(At(.16f * sign, -.18f)));
        Assert.AreEqual(sign, low.Side);
        Assert.AreEqual(sign, high.Side);
        Assert.Greater(low.Reach, 0);
        Assert.Greater(high.Lift, low.Lift);
        Assert.Greater(low.Bend, high.Bend);
        Assert.IsFalse(high.Portable);
    }

    [Test]
    public void TurnsUseTheCurrentChestFrameAndNeverLaunchAnOppositeHand()
    {
        yaw = -35;
        var point = At(.16f, z: .39f);
        // The light appears on the right of the screen but the torso
        // already faces farther right. Her anatomical right hand is nearer.
        Assert.AreEqual(-1, Follow(point).Side);
        sense.SupportSide = -1;
        Assert.Zero(Tick(point).Plan.Reach);
        Assert.Zero(Follow(point).Reach);
    }

    [Test]
    public void NoCreditForAStalledOrNearbyWristAndNoRepeatAtTheSameSpot()
    {
        var light = At(.16f);
        Assert.Greater(Follow(light).Reach, 0);
        for (int i = 0; i < 16; ++i) Tick(light);
        Assert.Zero(Follow(light).Reach);
        reset();
        Assert.Greater(Follow(light).Reach, 0);
        left = light.Position;
        var p = Tick(light).Plan;
        Assert.Zero(p.Reach);
        Assert.Zero(p.ContactSide);
        Assert.AreEqual("none", p.Result);
        Assert.Zero(Follow(light).Reach);
    }

    [Test]
    public void FastPassAndPendingWorkerNeverRenewAnExpiredTarget()
    {
        for (int i = 0; i < 8; ++i)
            Assert.Zero(Tick(At(i % 2 == 0 ? .16f : -.16f)).Plan.Reach);
        var point = At(.16f);
        Assert.Greater(Follow(point).Reach, 0);
        sense.GoalPending = true;
        var p = Tick(At(-.17f)).Plan;
        Assert.Zero(p.Reach);
        Assert.AreEqual(M18Focus.Horizon, p.Look);
        sense.Sense = new M14Sense(false, 0, 0, true);
        Assert.AreEqual(M18Focus.None, Tick(point).Plan.Look);
        Assert.AreEqual(-1, target());
    }

    [Test]
    public void NoStaleEvidenceAfterRevocationInvalidInputOrWalking()
    {
        var point = At(.16f);
        Assert.Greater(Follow(point).Reach, 0);
        sense.Revoked = true;
        Assert.Zero(Tick(point).Plan.Reach);
        Assert.AreEqual(-1, target());
        sense.Revoked = false;
        Assert.IsFalse(Tick(point).Plan.FollowWithHead);
        Assert.AreEqual(M18Focus.None, Tick(At(float.NaN)).Plan.Look);
        Assert.AreEqual(M18Focus.None, Tick(At(1.6f)).Plan.Look);
        Assert.AreEqual(M18Focus.None, Tick(At(.16f, z: -.15f)).Plan.Look);
        sense.Walking = true;
        Assert.Zero(Follow(point).Reach);
        Assert.IsNull(Tick(At(.75f)).RoomFacing);
    }
}
#endif
