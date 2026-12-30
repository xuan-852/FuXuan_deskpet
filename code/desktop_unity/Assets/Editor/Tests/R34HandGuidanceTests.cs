using System.Reflection;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public sealed class R34HandGuidanceTests
{
    const FingerSynergyId Watch = FingerSynergyId.ChinPoise;

    [Test]
    public void LegacyKeepsTheOriginalOwnershipAndFingerSelection()
    {
        foreach (bool available in new[] { false, true })
        foreach (bool flow in new[] { false, true })
        foreach (bool vigil in new[] { false, true })
        {
            var d = HandGuidance.Legacy(available, flow, vigil, default, true, Watch);
            Assert.AreEqual(available && (!flow || vigil), d.Guided);
            Assert.AreEqual(Watch, d.Finger);
        }
    }

    [Test]
    public void AttentionAloneDoesNotChangeRestingFingers()
    {
        foreach (var focus in new[] { M18Focus.None, M18Focus.Cue, M18Focus.Hand, M18Focus.Object })
        foreach (bool flow in new[] { false, true })
        {
            var glance = new M18Plan { Focus = focus, Look = focus, Side = 1 };
            var d = HandGuidance.Steady(true, flow, false, glance, true, Watch);
            Assert.IsFalse(d.Guided);
            Assert.AreEqual(FingerSynergyId.RelaxedCurl, d.Finger);
        }
    }

    [Test]
    public void PurposeAndContactMayGuideButNeverOverrideATakeover()
    {
        var p = new M18Plan { Focus = M18Focus.Object, Side = -1, Reach = .8f };
        Assert.IsFalse(HandGuidance.Steady(true, false, false, p, false, Watch).Guided);
        var reach = HandGuidance.Steady(true, false, false, p, true, Watch);
        Assert.IsTrue(reach.Guided);
        Assert.AreEqual(Watch, reach.Finger);
        Assert.IsFalse(HandGuidance.Steady(true, true, true, p, true, Watch).Guided);
        p.Focus = M18Focus.Cue;
        Assert.IsTrue(HandGuidance.Steady(true, false, false, p, false, Watch).Guided);
        p = new M18Plan { Focus = M18Focus.Object, ContactSide = -1 };
        Assert.IsTrue(HandGuidance.Steady(true, false, false, p, false, Watch).Guided);
        p = new M18Plan { Focus = M18Focus.Hand, Side = 1, Carrying = true };
        Assert.IsTrue(HandGuidance.Steady(true, false, false, p, false, Watch).Guided);
        p = new M18Plan { Focus = M18Focus.Hand, Side = 1, Brace = 1, Reach = .96f, Pair = .98f, Incline = .34f };
        Assert.IsFalse(HandGuidance.Steady(true, true, false, p, false, Watch).Guided);
        Assert.IsTrue(HandGuidance.Steady(true, true, true, p, false, Watch).Guided);
        var revoked = HandGuidance.Steady(false, true, true, p, true, Watch);
        Assert.IsFalse(revoked.Guided);
        Assert.AreEqual(Watch, revoked.Finger);
        var grabbed = HandGuidance.Steady(true, false, false, p, false, FingerSynergyId.GuardedFold);
        Assert.IsFalse(grabbed.Guided);
        Assert.AreEqual(FingerSynergyId.GuardedFold, grabbed.Finger);
    }

    [Test]
    public void CrossingBackFromABusySecondDisplayKeepsBothIdleHandsContinuous()
    {
        using var sensor = new M15DesktopSense();
        var away = sensor.TestAway(0, 100);
        var back = sensor.TestSample(.25, 101, 4, 30);
        Assert.IsTrue(away.Flow);
        Assert.IsFalse(back.Flow);
        Assert.Zero(back.Strength);
        var old = Measure(HandGuidance.Legacy, away, back);
        var steady = Measure(HandGuidance.Steady, away, back);
        TestContext.WriteLine($"Ring joint delta (degrees) legacy L={old.x:F2} R={old.y:F2}, steady L={steady.x:F2} R={steady.y:F2}");
        Assert.Greater(Mathf.Min(old.x, old.y), 8f);
        Assert.Less(Mathf.Max(steady.x, steady.y), 1f);
    }

    [Test]
    public void SameDisplayPassByWithoutAnArmBidDoesNotByItselfToggleTheGuide()
    {
        using var sensor = new M15DesktopSense();
        var before = sensor.TestSample(0,100,40,30);
        var close = sensor.TestSample(.25,101,4,30);
        Assert.IsFalse(before.Flow);
        Assert.IsFalse(close.Flow);
        Assert.Positive(close.Strength);
        var old = Measure(HandGuidance.Legacy, before, close);
        var steady = Measure(HandGuidance.Steady, before, close);
        TestContext.WriteLine($"Same display delta legacy L={old.x:F2} R={old.y:F2}, steady L={steady.x:F2} R={steady.y:F2}");
        Assert.Less(Mathf.Max(old.x, old.y), 1f);
        Assert.Less(Mathf.Max(steady.x, steady.y), 1f);
    }

    // Hold the source posture fixed on the official rig. Only the observation
    // and hand policy change. Sample after the normal BodyPoseCommit pass.
    static Vector2 Measure(HandPolicy policy, M14Sense away, M14Sense back)
    {
        const float dt = 1f / 60;
        var go = Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        try
        {
            var rig = go.GetComponentInChildren<Animator>();
            rig.enabled = false;
            var body = go.AddComponent<BodyPoseCommit>();
            body.Initialize(rig);
            var layer = go.AddComponent<MotionSynergyLayer>();
            layer.Initialize(go.transform, Vector3.forward);
            body.RegisterLayer(layer);
            var guide = typeof(MotionSynergyLayer).GetMethod("GuideHands", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(guide);
            var pose = new PerchPoseSource(go.transform, rig, Vector3.forward, variationSeed: 17);
            pose.SetLiveBias(.5f, .5f, 0f, activityOwnsAttention: true);
            Assert.IsTrue(pose.Start(CompanionActivity.SoloDivine));
            for (int i = 0; i < 105; ++i) pose.Advance(dt);

            void Step(M14Sense s)
            {
                var activity = CompanionActivity.QuietWatch;
                var finger = LabanEffort.SelectFingerSynergy(activity, false, false);
                var d = policy(true, s.Flow, false, default, false, finger);
                guide.Invoke(layer, new object[] { d.Guided, default(M18Plan), Vector3.zero, false, dt, true, Vector2.zero });
                layer.UpdateAutonomousState(activity, LabanEffort.Evaluate(activity, default, s.Flow),
                    d.Finger, false, false, false, true, 0f, dt);
                body.CommitPreparedFrame(pose);
            }

            Quaternion Joint(H bone) => rig.GetBoneTransform(bone).localRotation;
            for (int i = 0; i < 90; ++i) Step(away);
            var left = Joint(H.LeftRingIntermediate);
            var right = Joint(H.RightRingIntermediate);
            Step(back);
            return new Vector2(Quaternion.Angle(left, Joint(H.LeftRingIntermediate)),
                Quaternion.Angle(right, Joint(H.RightRingIntermediate)));
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }
}
