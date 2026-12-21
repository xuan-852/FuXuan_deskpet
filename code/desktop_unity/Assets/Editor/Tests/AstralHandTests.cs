#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public class AstralHandTests
{
    static M18Plan Aim(int side, float pair = 0) =>
        new M18Plan { Focus = M18Focus.Object, Side = side, Reach = .94f, Pair = pair };

    static void Sample(AstralHand h, M18Plan plan, bool left, Vector3 offset, bool visible = true,
        float y = 0f, Vector3 translation = default, float dt = 1f / 60)
    {
        // Anatomical left is +X. Palms face inwards on raised, parallel arms.
        float sign = left ? 1f : -1f;
        var shoulder = translation + new Vector3(.13f * sign, 1f, 0f);
        var wrist = shoulder + new Vector3(0, y, -.38f);
        var elbow = shoulder + new Vector3(0, -.18f, -.18f);
        h.Observe(left, plan, wrist, shoulder, elbow, .062f * Vector3.back,
            Vector3.left * sign, wrist + offset, visible, dt);
    }

    static AstralHand Settle(M18Plan plan, bool left = true, bool visible = true, float y = 0f)
    {
        var h = new AstralHand();
        for (int i = 0; i < 90; ++i) Sample(h, plan, left, .08f * Vector3.up, visible, y);
        return h;
    }

    [Test]
    public void GatheringWithoutAnObjectRelaxesThePointingFingers()
    {
        var plan=Aim(1);
        plan.Focus=M18Focus.Hand;
        var hand=new AstralHand();
        void Hold()
        {
            for (int i=0;i<90;i++) hand.Observe(true,plan,new Vector3(.1f,.95f,-.28f),
                new Vector3(.12f,1f,0),new Vector3(.2f,.7f,-.08f),
                .064f*Vector3.back,Vector3.left,default,false,1f/60,true);
        }
        Hold();
        float before=hand.Curl(0,12);
        plan.Carrying=true;
        Hold();
        Assert.Greater(hand.Curl(0,12),before+3);
        Assert.Greater(hand.Curl(3,12),hand.Curl(0,12));
        Assert.Less(Mathf.Abs(hand.Fan(0)),2f);
    }

    [Test]
    public void FineAndSharedTargetsRecruitDigitsDifferently()
    {
        var fine = Settle(Aim(1));
        var open = Settle(Aim(1, 1));
        var other = Settle(Aim(-1));
        Assert.Greater(fine.Curl(3, 12) - fine.Curl(0, 9), 20f);
        Assert.Greater(fine.Curl(3, 12), other.Curl(3, 12) + 15f);
        Assert.Greater(open.Fan(0), fine.Fan(0));
        Assert.Less(open.Fan(3), 0);
        Assert.Less(open.ThumbOpposition, fine.ThumbOpposition);
    }

    [Test]
    public void MirroredReachReversesTwistAndKeepsFlexion()
    {
        var left = Settle(Aim(1), true);
        var right = Settle(Aim(-1), false);
        Assert.Greater(Mathf.Abs(left.Roll), 30f);
        Assert.That(left.Roll, Is.EqualTo(-right.Roll).Within(.001f));
        Assert.That(left.Bend, Is.EqualTo(right.Bend).Within(.001f));
        Assert.That(left.Curl(2, 13), Is.EqualTo(right.Curl(2, 13)).Within(.001f));
        Assert.That(left.Fan(0), Is.EqualTo(right.Fan(0)).Within(.001f));
    }

    [Test]
    public void HiddenStarDoesNotSteerTheWrist()
    {
        var a = new AstralHand();
        var b = new AstralHand();
        for (int i = 0; i < 30; ++i)
        {
            Sample(a, Aim(1), true, .08f * Vector3.down, false);
            Sample(b, Aim(1), true, .08f * Vector3.forward, false);
        }
        Assert.AreEqual(a.Roll, b.Roll);
        Assert.AreEqual(a.Bend, b.Bend);
        Assert.AreEqual(a.ThumbOpposition, b.ThumbOpposition);
    }

    [Test]
    public void FingerFollowThroughDependsOnWristMotionRelativeToShoulder()
    {
        var a = Settle(default);
        var b = Settle(default);
        var c = Settle(default);
        for (int i = 1; i <= 10; i++)
        {
            Sample(a, default, true, Vector3.zero, y: -.007f * i);
            Sample(b, default, true, Vector3.zero, translation: Vector3.down * (.007f * i));
            Sample(c, default, true, Vector3.zero);
        }
        Assert.Greater(a.Curl(2, 12), b.Curl(2, 12) + 4f);
        Assert.That(b.Curl(2, 12), Is.EqualTo(c.Curl(2, 12)).Within(.01f));
    }

    [Test]
    public void ResetYieldsAllDigitsToNextPoseOwner()
    {
        var h = Settle(Aim(1));
        h.Reset();
        Assert.AreEqual(0f, h.Roll);
        Assert.AreEqual(0f, h.Bend);
        Assert.AreEqual(0f, h.ThumbFlexion);
        for (int i = 0; i < 4; i++)
        {
            Assert.AreEqual(0f, h.Fan(i));
            Assert.AreEqual(9f, h.Curl(i, 9));
        }
    }

    [Test]
    public void SharedReachPreservesDifferentLeadAndCradleEvenAtFullPair()
    {
        var lead = Settle(Aim(1, 1));
        var cradle = Settle(Aim(1, 1), false);
        var swapped = Settle(Aim(-1, 1), false);
        Assert.Greater(lead.Curl(2, 10), cradle.Curl(2, 10) + 5f);
        Assert.Greater(lead.ThumbOpposition, cradle.ThumbOpposition + 8f);
        Assert.That(swapped.Curl(2, 10), Is.EqualTo(lead.Curl(2, 10)).Within(.01f));
    }

    [Test]
    public void UlnarTargetSharesFineReachWithMiddleFinger()
    {
        var radial = Settle(Aim(1));
        var ulnar = new AstralHand();
        for (int i = 0; i < 90; i++) Sample(ulnar, Aim(1), true, .08f * Vector3.down);
        Assert.Greater(ulnar.Curl(0, 9), radial.Curl(0, 9) + 8f);
        Assert.Less(ulnar.Curl(1, 9), radial.Curl(1, 9) - 8f);
        Assert.Greater(ulnar.Curl(3, 9), ulnar.Curl(2, 9));
    }

    [Test]
    public void LosingTargetLeavesADecreasingUlnarTailThenRelaxes()
    {
        var h = Settle(Aim(1));
        var baseline = Settle(default);
        float middle = h.Curl(1, 0), little = h.Curl(3, 0);
        for (int i = 0; i < 6; ++i)
        {
            float before = h.Curl(3, 0);
            Sample(h, default, true, Vector3.zero, false);
            Assert.That(before - h.Curl(3, 0), Is.InRange(0f, 4.1f));
        }
        Assert.Greater(h.Curl(3, 0) / little, h.Curl(1, 0) / middle + .12f);
        for (int i = 0; i < 100; ++i) Sample(h, default, true, Vector3.zero, false);
        Assert.That(h.Curl(3, 12), Is.EqualTo(baseline.Curl(3, 12)).Within(.01f));
        Assert.That(h.Fan(0), Is.EqualTo(baseline.Fan(0)).Within(.01f));
    }

    static void ObserveBody(AstralHand hand, float yaw, float distance, float gap)
    {
        var basis = Quaternion.AngleAxis(yaw, Vector3.up);
        var shoulder = Vector3.up + basis * (.13f * Vector3.right);
        var wrist = shoulder + basis * (distance * Vector3.back);
        var elbow = shoulder + basis * new Vector3(0, -.18f, -.18f);
        var plan = new M18Plan { Side = 1, Reach = .76f, Pair = .86f, Carrying = true };
        hand.Observe(true, plan, wrist, shoulder, elbow, basis * (.062f * Vector3.back),
            basis * Vector3.left, default, false, 1f / 60, true, basis,
            wrist + basis * (gap * Vector3.left));
    }

    [Test]
    public void SharedBodyMotionDoesNotInventGripOrReleaseDuringAReach()
    {
        var still = new AstralHand();
        var moving = new AstralHand();
        for (int i = 0; i < 75; i++)
        {
            float distance = .38f - Mathf.Clamp(i - 44, 0, 12) * .008f;
            ObserveBody(still, 0, distance, .19f);
            ObserveBody(moving, i * 3f, distance, .19f);
            Assert.AreEqual(still.Curl(3, 12), moving.Curl(3, 12), .01f);
            Assert.AreEqual(still.ThumbOpposition, moving.ThumbOpposition, .01f);
        }
    }

    [Test]
    public void ApproachingHandsRoundTheOuterDigitsAndEaseApartWithoutLatching()
    {
        var close = new AstralHand();
        var wide = new AstralHand();
        for (int i = 0; i < 90; ++i)
        {
            ObserveBody(close, 0, .38f, .09f);
            ObserveBody(wide, 0, .38f, .36f);
        }
        float little = close.Curl(3, 12) - wide.Curl(3, 12);
        Assert.Greater(little, close.Curl(0, 9) - wide.Curl(0, 9) + 6f);
        Assert.Greater(close.ThumbOpposition, wide.ThumbOpposition + 5f);
        for (int i = 0; i < 8; ++i) ObserveBody(close, 0, .38f, .36f);
        Assert.That(close.Curl(3, 12) - wide.Curl(3, 12), Is.InRange(.25f * little, .95f * little));
        for (int i = 0; i < 130; ++i) ObserveBody(close, 0, .38f, .36f);
        Assert.AreEqual(wide.Curl(3, 12), close.Curl(3, 12), .01f);
        ObserveBody(close, 0, .38f, .09f);
        close.Reset();
        Assert.AreEqual(0f, close.ThumbOpposition);
    }

    [Test]
    public void AFreeHandSoftensNearTheBodyWithoutChangingTheActivity()
    {
        AstralHand At(float distance)
        {
            var h=new AstralHand();
            var p=new M18Plan { Focus=M18Focus.Hand, Side=1, Reach=.86f, Pair=.77f };
            for (int i=0; i<80; ++i)
                h.Observe(true,p,Vector3.up+distance*Vector3.back,Vector3.up,
                    new Vector3(.16f,.8f,-.17f),.062f*Vector3.back,Vector3.left,
                    default,false,1f/60,true);
            return h;
        }
        var near=At(.19f);
        var outstretched=At(.55f);
        Assert.Less(near.Fan(0),outstretched.Fan(0)-3f);
        Assert.Greater(near.Curl(0,10),outstretched.Curl(0,10)+3f);
        Assert.Greater(near.Curl(3,12),near.Curl(0,10));
    }

    [Test]
    public void OnlyAHandUnderInspectionOrientsTowardsTheViewpoint()
    {
        float Facing(float side, M18Focus look)
        {
            var h=new AstralHand();
            var p=new M18Plan { Focus=M18Focus.Hand, Look=look, Side=1, Reach=.83f };
            for(int i=0;i<75;i++)
                h.Observe(true,p,new Vector3(0,1,-.30f),Vector3.up,
                    new Vector3(.1f,.8f,-.15f),.06f*Vector3.back,Vector3.up,default,false,
                    1f/60,true,viewpoint:new Vector3(side,1.08f,0));
            return h.Roll;
        }
        Assert.AreEqual(Facing(-.14f,M18Focus.None),Facing(.14f,M18Focus.None));
        Assert.Greater(Mathf.Abs(Facing(-.14f,M18Focus.Hand)-Facing(.14f,M18Focus.Hand)),20);
    }

    [Test]
    public void HorizontalWithdrawalFoldsDigitsEvenAtConstantHeight()
    {
        var pull = Settle(Aim(1, 1));
        var rest = Settle(Aim(1, 1));
        for (int i = 1; i <= 12; ++i)
        {
            var shoulder = Vector3.up + .13f * Vector3.right;
            var wrist = shoulder + (.38f - .008f * i) * Vector3.back;
            pull.Observe(true, Aim(1, 1), wrist, shoulder, shoulder + new Vector3(0, -.18f, -.18f),
                .062f * Vector3.back, Vector3.left, wrist + .08f * Vector3.up, true, 1f / 60);
        }
        Assert.Greater(pull.Curl(0, 9), rest.Curl(0, 9) + 3f);
        Assert.Less(pull.Fan(0), rest.Fan(0) - 3f);
    }
}
#endif
