using System;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class MotionCerebellumTests
{
    [Test]
    public void RecallDuringDescentCompletesTheSameSeatAndKeepsOnePoseWriter()
    {
        WithMotion((body, motion, _) =>
        {
            motion.SetPostureGoal(CompanionActivity.PerchRest, false, true, false, 0);
            motion.SetPostureGoal(CompanionActivity.PerchRest, false, true, false, .3f);
            Assert.That(motion.PosturePhase, Is.EqualTo(PerchPhase.Enter));
            float phaseBeforeRecall = motion.PostureWeight;

            motion.SetPostureGoal(null, true, false, false, .25f);
            body.CommitPreparedFrame();
            Assert.That(body.Source, Is.SameAs(motion));
            Assert.That(motion.SeatSupport, Is.True);
            Assert.That(motion.PostureWeight, Is.GreaterThan(phaseBeforeRecall));
            Assert.That(motion.ResponseWeight, Is.EqualTo(1));

            motion.SetPostureGoal(null, true, false, false, .5f);
            body.CommitPreparedFrame();
            Assert.That(motion.PosturePhase, Is.EqualTo(PerchPhase.Loop));
            Assert.That(body.Frame.LeftFootContact, Is.Zero);
            Assert.That(body.Frame.RightFootContact, Is.Zero);
            Assert.That(motion.HandoffCount, Is.Zero);
        });
    }

    [Test]
    public void LocomotionWaitsForTheSeatedExitAndReceivesTheCommittedSupportAndPose()
    {
        WithMotion((body, motion, bridge) =>
        {
            motion.SetPostureGoal(CompanionActivity.PerchRest, false, true, false, 0);
            motion.SetPostureGoal(CompanionActivity.PerchRest, false, true, false, 1);
            body.CommitPreparedFrame();
            var walk = new LocomotionIntent(Vector3.forward * .32f, 0, 0);
            Assert.That(motion.BeginLocomotionStep(default, 0), Is.False);
            Assert.That(motion.AdvanceLocomotion(walk, .02f), Is.Null);

            motion.SetPostureGoal(null, false, true, false, 1);
            Assert.That(motion.PosturePhase, Is.EqualTo(PerchPhase.Handoff));
            body.CommitPreparedFrame();
            Assert.That(body.Source, Is.SameAs(motion));
            Assert.That(motion.HandoffCount, Is.EqualTo(1));
            Assert.That(motion.LastHandoffContacts, Is.EqualTo(3));
            Assert.That(bridge.Source.Current.FootContact, Is.EqualTo(3));
            Quaternion outgoing = body.Frame.GetRotation(HumanBodyBones.LeftUpperLeg);

            Assert.That(motion.BeginLocomotionStep(default, 0), Is.False);
            body.CommitPreparedFrame();
            Assert.That(Quaternion.Angle(outgoing, body.Frame.GetRotation(HumanBodyBones.LeftUpperLeg)), Is.LessThan(.1f));
            Assert.That(motion.BeginLocomotionStep(default, 0), Is.True);
            Assert.That(motion.AdvanceLocomotion(walk, .02f), Is.SameAs(bridge.Source.Current));
        });
    }

    [Test]
    public void MidReplyTheNormalPostureSelectionCannotReplaceTheSeatedBase()
    {
        WithMotion((body, motion, _) =>
        {
            motion.SetPostureGoal(CompanionActivity.PerchRest, false, true, false, 0);
            motion.SetPostureGoal(CompanionActivity.PerchRest, false, true, false, 1);
            motion.SetPostureGoal(CompanionActivity.QuietWatch, true, true, false, .3f);
            body.CommitPreparedFrame();
            Assert.That(motion.Posture, Is.EqualTo(CompanionActivity.PerchRest));
            Assert.That(motion.ResponseWeight, Is.EqualTo(1));
            motion.SetPostureGoal(CompanionActivity.QuietWatch, false, true, false, .25f);
            Assert.That(motion.PosturePhase, Is.EqualTo(PerchPhase.Exit));
            motion.SetPostureGoal(CompanionActivity.QuietWatch, false, true, false, .75f);
            body.CommitPreparedFrame();
            Assert.That(motion.ResponseWeight, Is.Zero);
            Assert.That(motion.MaintainsPosture, Is.False);
        });
    }

    private static void WithMotion(Action<BodyPoseCommit, MotionCerebellum, ActionChunkBridge> run)
    {
        GameObject model = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        try
        {
            var animator = model.GetComponentInChildren<Animator>(true);
            var body = model.AddComponent<BodyPoseCommit>();
            body.Initialize(animator);
            var bridge = new ActionChunkBridge(animator, Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile"),
                Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile"));
            Assert.That(bridge.TryEnableConfigured(0), Is.True);
            body.CommitPreparedFrame(bridge);
            using var motion = new MotionCerebellum(body, bridge, bridge, Vector3.forward, 0);
            motion.BeginLocomotionStep(default, 0);
            body.CommitPreparedFrame();
            run(body, motion, bridge);
        }
        finally { UnityEngine.Object.DestroyImmediate(model); }
    }
}
