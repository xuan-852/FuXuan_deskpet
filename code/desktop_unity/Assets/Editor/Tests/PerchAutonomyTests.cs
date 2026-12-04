using System;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class PerchAutonomyTests
{
    [Test]
    public void UserOverridesLockWithoutDiscardingRestingActivity()
    {
        var utility = new CompanionUtility(17);
        var initial = utility.BaseActivity;
        var bias = new CompanionDrives(-.15f, .15f, .15f, .15f);
        Assert.That(utility.Tick(70, new CompanionContext(false, false, true, true, false, 1, bias)), Is.EqualTo(initial));
        Assert.That(utility.Tick(1, new CompanionContext(false, true, false, true, false, 1)), Is.EqualTo(CompanionActivity.EngageUser));
        Assert.That(utility.Drives.SocialDrive, Is.Zero);
        Assert.That(utility.Tick(1, new CompanionContext(false, false, false, true, false, 1)), Is.EqualTo(initial));
    }

    [Test]
    public void AffordancesAndTimeBudgetKeepMovementUnderTwentyPercent()
    {
        var utility = new CompanionUtility(7);
        int movement = 0;
        var occurred = new System.Collections.Generic.HashSet<CompanionActivity>();
        for (int sec = 0; sec < 20_000; sec++)
        {
            bool flow = sec % 300 < 90;
            var context = new CompanionContext(flow, false, sec % 200 == 80, true, false, sec % 3600 / 3600f);
            var activity = utility.Tick(1, context);
            occurred.Add(activity);
            if (activity != CompanionActivity.Relocate) continue;
            Assert.That(flow, Is.False);
            movement++;
        }
        Assert.That(movement, Is.GreaterThan(0));
        Assert.That(occurred, Does.Contain(CompanionActivity.PerchRest));
        Assert.That(occurred, Does.Contain(CompanionActivity.QuietWatch));
        Assert.That(utility.RelocationShare, Is.LessThanOrEqualTo(.20));
    }

    [Test]
    public void NoveltyAndNightAffectDifferentDrives()
    {
        var night = new CompanionUtility(6);
        var day = new CompanionUtility(6);
        float originalCuriosity = night.Drives.Curiosity;
        night.Tick(.1, new CompanionContext(false, false, true, false, false, 1));
        Assert.That(night.Drives.Curiosity, Is.LessThan(originalCuriosity * .3f));
        night.Tick(100, new CompanionContext(false, false, false, false, false, 1));
        day.Tick(100, new CompanionContext(false, false, false, false, false, 0));
        Assert.That(night.Drives.RestDrive, Is.GreaterThan(day.Drives.RestDrive));
        Assert.That(night.Drives.Absorption, Is.EqualTo(day.Drives.Absorption).Within(.001));
    }

    [Test]
    public void ExpressionFunnelSilencesFlowAndEnforcesSpeechCooldown()
    {
        var utility = new CompanionUtility(4);
        Assert.That(utility.Expression(0, true, true, .999), Is.EqualTo(CompanionExpression.Presence));
        Assert.That(utility.Expression(0, false, true, .89), Is.EqualTo(CompanionExpression.Presence));
        Assert.That(utility.Expression(0, false, true, .98), Is.EqualTo(CompanionExpression.Accent));
        Assert.That(utility.Expression(0, false, true, .999), Is.EqualTo(CompanionExpression.Speech));
        Assert.That(utility.Expression(899, false, true, .999), Is.EqualTo(CompanionExpression.Accent));
        Assert.That(utility.Expression(1501, false, true, .999), Is.EqualTo(CompanionExpression.Speech));
    }

    [Test]
    public void EquivalentQuietLaunchesCanBeginAtDifferentPostures()
    {
        var context = new CompanionContext(false, false, false, true, true, .5f);
        var choices = new System.Collections.Generic.HashSet<CompanionActivity>();
        for (int seed = 0; seed < 32; seed++)
        {
            var a = new CompanionUtility(seed);
            var b = new CompanionUtility(seed);
            a.BeginPresence(context);
            b.BeginPresence(context);
            Assert.That(a.Activity, Is.EqualTo(b.Activity));
            Assert.That(a.Activity, Is.Not.EqualTo(CompanionActivity.Relocate));
            choices.Add(a.Activity);
            Assert.That(a.Tick(10, context), Is.EqualTo(b.Tick(10, context)));
        }
        Assert.That(choices.Count, Is.EqualTo(3));
    }

    [TestCase(CompanionActivity.PerchRest)]
    [TestCase(CompanionActivity.SoloDivine)]
    [TestCase(CompanionActivity.QuietWatch)]
    public void PerchSamplesEnterLoopExitAndSeedsVisibleStandingPose(CompanionActivity activity)
    {
        WithRig((commit, brain) =>
        {
            var pose = new PerchPoseSource(commit.transform, commit.Rig, Vector3.forward, variationSeed: 17);
            commit.CommitPreparedFrame(brain);
            Quaternion thigh = commit.Frame.GetRotation(HumanBodyBones.LeftUpperLeg);
            Quaternion leftForearm = commit.Frame.GetRotation(HumanBodyBones.LeftLowerArm);
            Quaternion rightForearm = commit.Frame.GetRotation(HumanBodyBones.RightLowerArm);
            Assert.That(pose.Start(activity), Is.True);
            Assert.That(pose.Phase, Is.EqualTo(PerchPhase.Enter));
            pose.Advance(.45f);
            commit.CommitPreparedFrame(pose);
            Assert.That(pose.Weight, Is.InRange(.3f, .55f));
            pose.Advance(.6f);
            commit.CommitPreparedFrame(pose);
            Assert.That(pose.Phase, Is.EqualTo(PerchPhase.Loop));
            Assert.That(pose.Seated, Is.EqualTo(activity == CompanionActivity.PerchRest));
            if (pose.Seated)
            {
                Assert.That(commit.Frame.LeftFootContact, Is.Zero);
                Assert.That(Quaternion.Angle(commit.Frame.GetRotation(HumanBodyBones.LeftUpperLeg), thigh), Is.GreaterThan(45f));
            }
            else
            {
                Assert.That(commit.Frame.LeftFootContact, Is.EqualTo(1));
                float leftTurn = Quaternion.Angle(commit.Frame.GetRotation(HumanBodyBones.LeftLowerArm), leftForearm);
                float rightTurn = Quaternion.Angle(commit.Frame.GetRotation(HumanBodyBones.RightLowerArm), rightForearm);
                Assert.That(Mathf.Max(leftTurn, rightTurn), Is.GreaterThan(15f));
            }
            pose.Respond(true);
            pose.Advance(.3f);
            Assert.That(pose.Seated, Is.EqualTo(activity == CompanionActivity.PerchRest));
            Assert.That(pose.ResponseWeight, Is.EqualTo(1));
            pose.Exit();
            pose.Advance(.5f);
            Assert.That(pose.Phase, Is.EqualTo(PerchPhase.Exit));
            Assert.That(pose.Weight, Is.EqualTo(.5f).Within(.001f));
            pose.Advance(.5f);
            commit.CommitPreparedFrame(pose);
            Assert.That(pose.Phase, Is.EqualTo(PerchPhase.Handoff));
            brain.SeedVisiblePose(commit.Frame, 0);
            pose.Release();
            commit.CommitPreparedFrame(brain);
            Assert.That(pose.Active, Is.False);
            Assert.That(Quaternion.Angle(commit.Frame.GetRotation(HumanBodyBones.LeftUpperLeg), thigh), Is.LessThan(.5f));
        });
    }

    [Test]
    public void GrabCanReclaimStandingPhysicsSeedWithoutWaitingForExit()
    {
        WithRig((commit, brain) =>
        {
            commit.CommitPreparedFrame(brain);
            Vector3 hips = commit.Frame.HipsLocalPosition;
            var pose = new PerchPoseSource(commit.transform, commit.Rig, Vector3.forward);
            pose.Start(CompanionActivity.PerchRest);
            pose.Advance(2);
            commit.CommitPreparedFrame(pose);
            Assert.That(Vector3.Distance(hips, commit.Frame.HipsLocalPosition), Is.GreaterThan(.1f));
            pose.Release();
            pose.WriteStandingPose(commit.Frame);
            Assert.That(pose.Phase, Is.EqualTo(PerchPhase.Inactive));
            Assert.That(Vector3.Distance(hips, commit.Frame.HipsLocalPosition), Is.LessThan(.001f));
        });
    }

    [TestCase(CompanionActivity.QuietWatch, false)]
    [TestCase(CompanionActivity.PerchRest, true)]
    public void FullBodyObservationReleasesStandingSupportAndPreservesTheSeat(CompanionActivity activity, bool seated)
    {
        WithRig((commit, brain) =>
        {
            commit.CommitPreparedFrame(brain);
            using var motion = new MotionCerebellum(commit, brain, brain, Vector3.forward, 0f);
            motion.SetPostureGoal(activity, responding: false, canEnter: true, accent: false, dt: .10f);
            motion.SetPostureGoal(activity, responding: false, canEnter: true, accent: false, dt: 1.10f);
            commit.CommitPreparedFrame();
            Assert.That(motion.PosturePhase, Is.EqualTo(PerchPhase.Loop));

            motion.SetPostureGoal(activity, responding: false, canEnter: false, accent: false, dt: .40f,
                observationNeedsFeet: false);
            Assert.That(motion.PosturePhase, Is.EqualTo(PerchPhase.Loop));
            motion.SetPostureGoal(activity, responding: false, canEnter: false, accent: false, dt: .40f,
                observationNeedsFeet: true);
            Assert.That(motion.PosturePhase, Is.EqualTo(seated ? PerchPhase.Loop : PerchPhase.Exit));
            motion.SetPostureGoal(activity, responding: false, canEnter: false, accent: false, dt: .65f,
                observationNeedsFeet: true);
            commit.CommitPreparedFrame();
            Assert.That(motion.MaintainsPosture, Is.EqualTo(seated));
            Assert.That(motion.HandoffCount, Is.EqualTo(seated ? 0 : 1));
            if (!seated)
            {
                Assert.That(motion.LastHandoffContacts, Is.EqualTo(3));
                Assert.That(motion.BeginLocomotionStep(default, 0f), Is.False);
                commit.CommitPreparedFrame();
                Assert.That(motion.BeginLocomotionStep(default, 0f), Is.True);
            }
        });
    }

    [Test]
    public void SeatedIdleVariesAfterQuietTimeAndYieldsToAttention()
    {
        WithRig((commit, brain) =>
        {
            commit.CommitPreparedFrame(brain);
            var pose = new PerchPoseSource(commit.transform, commit.Rig, Vector3.forward, variationSeed: 17);
            pose.Start(CompanionActivity.PerchRest);
            pose.Advance(1.1f);
            commit.CommitPreparedFrame(pose);
            Quaternion rest = commit.Frame.GetRotation(HumanBodyBones.LeftLowerLeg);
            Vector3 originalHips = commit.Frame.HipsLocalPosition;

            pose.SetLiveBias(.75f, .5f, 0f, activityOwnsAttention: true);
            for (int step = 0; step < 36; step++) pose.Advance(.25f);
            commit.CommitPreparedFrame(pose);
            Assert.That(Quaternion.Angle(rest, commit.Frame.GetRotation(HumanBodyBones.LeftLowerLeg)), Is.LessThan(.1f));

            pose.SetLiveBias(.75f, .5f, 0f, activityOwnsAttention: false);
            float largestKneeChange = 0f;
            bool hasQuietInterval = false;
            Vector3 priorHips = originalHips;
            int settledFrames = 0;
            bool heldAnotherSeat = false;
            for (int step = 0; step < 500; step++)
            {
                pose.Advance(.20f);
                commit.CommitPreparedFrame(pose);
                float difference = Quaternion.Angle(rest, commit.Frame.GetRotation(HumanBodyBones.LeftLowerLeg));
                largestKneeChange = Mathf.Max(largestKneeChange, difference);
                hasQuietInterval |= difference < .1f;
                Vector3 hips = commit.Frame.HipsLocalPosition;
                bool steadyOnNewSide = Vector3.Distance(hips, originalHips) > .012f &&
                    Vector3.Distance(hips, priorHips) < .001f;
                settledFrames = steadyOnNewSide ? settledFrames + 1 : 0;
                heldAnotherSeat |= settledFrames >= 20;
                priorHips = hips;
                Assert.That(commit.Frame.LeftFootContact, Is.Zero);
            }
            Assert.That(hasQuietInterval, Is.True);
            Assert.That(largestKneeChange, Is.GreaterThan(5f));
            Assert.That(heldAnotherSeat, Is.True);
        });
    }

    [Test]
    public void StandingWatchCanChangeAndHoldArmSupportWithoutMovingItsFeet()
    {
        WithRig((commit, brain) =>
        {
            commit.CommitPreparedFrame(brain);
            var pose = new PerchPoseSource(commit.transform, commit.Rig, Vector3.forward, variationSeed: 17);
            Assert.That(pose.Start(CompanionActivity.QuietWatch), Is.True);
            pose.Advance(1.1f);
            commit.CommitPreparedFrame(pose);
            Vector3 leftFoot = commit.Frame.WorldMatrix(HumanBodyBones.LeftFoot).GetColumn(3);
            Vector3 rightFoot = commit.Frame.WorldMatrix(HumanBodyBones.RightFoot).GetColumn(3);
            Vector3 leftHand = commit.Frame.WorldMatrix(HumanBodyBones.LeftHand).GetColumn(3);
            Vector3 rightHand = commit.Frame.WorldMatrix(HumanBodyBones.RightHand).GetColumn(3);
            Vector3 supportAxis = Vector3.ProjectOnPlane(leftFoot - rightFoot, Vector3.up).normalized;
            Vector3 hip = commit.Frame.WorldMatrix(HumanBodyBones.Hips).GetColumn(3);
            Quaternion leftSole = commit.Frame.WorldRotation(HumanBodyBones.LeftFoot);
            Quaternion rightSole = commit.Frame.WorldRotation(HumanBodyBones.RightFoot);
            int heldFrames = 0;
            bool tookAnotherRestingPose = false;
            float leftTransfer = 0f;
            float rightTransfer = 0f;
            for (int step = 0; step < 750; step++)
            {
                pose.Advance(.20f);
                commit.CommitPreparedFrame(pose);
                Assert.That(Vector3.Distance(commit.Frame.WorldMatrix(HumanBodyBones.LeftFoot).GetColumn(3), leftFoot), Is.LessThan(.001f));
                Assert.That(Vector3.Distance(commit.Frame.WorldMatrix(HumanBodyBones.RightFoot).GetColumn(3), rightFoot), Is.LessThan(.001f));
                Assert.That(commit.Frame.LeftFootContact, Is.EqualTo(1));
                Assert.That(commit.Frame.RightFootContact, Is.EqualTo(1));
                Assert.That(Quaternion.Angle(commit.Frame.WorldRotation(HumanBodyBones.LeftFoot), leftSole), Is.LessThan(.12f));
                Assert.That(Quaternion.Angle(commit.Frame.WorldRotation(HumanBodyBones.RightFoot), rightSole), Is.LessThan(.12f));
                Vector3 offset = (Vector3)commit.Frame.WorldMatrix(HumanBodyBones.Hips).GetColumn(3) - hip;
                float towardLeft = Vector3.Dot(offset, supportAxis);
                leftTransfer = Mathf.Max(leftTransfer, towardLeft);
                rightTransfer = Mathf.Max(rightTransfer, -towardLeft);

                Vector3 currentLeft = commit.Frame.WorldMatrix(HumanBodyBones.LeftHand).GetColumn(3);
                Vector3 currentRight = commit.Frame.WorldMatrix(HumanBodyBones.RightHand).GetColumn(3);
                float restHeightChange = Mathf.Max(Mathf.Abs(currentLeft.y - leftHand.y), Mathf.Abs(currentRight.y - rightHand.y));
                heldFrames = restHeightChange > .050f ? heldFrames + 1 : 0;
                tookAnotherRestingPose |= heldFrames >= 20;
            }

            Assert.That(tookAnotherRestingPose, Is.True);
            Assert.That(leftTransfer, Is.GreaterThan(.009f));
            Assert.That(rightTransfer, Is.GreaterThan(.009f));
            pose.Exit();
            pose.Advance(1.05f);
            commit.CommitPreparedFrame(pose);
            Assert.That(Vector3.Distance(hip, commit.Frame.WorldMatrix(HumanBodyBones.Hips).GetColumn(3)), Is.LessThan(.001f));
        });
    }

    private static void WithRig(Action<BodyPoseCommit, ActionChunkBridge> check)
    {
        var model = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        try
        {
            var animator = model.GetComponentInChildren<Animator>(true);
            var commit = model.AddComponent<BodyPoseCommit>();
            commit.Initialize(animator);
            var brain = new ActionChunkBridge(animator, Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile"),
                Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile"));
            Assert.That(brain.TryEnableConfigured(0), Is.True);
            brain.BindFrame(commit.Frame);
            check(commit, brain);
        }
        finally { UnityEngine.Object.DestroyImmediate(model); }
    }
}
