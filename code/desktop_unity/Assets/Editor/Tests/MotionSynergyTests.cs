using System.Reflection;
using FuXuanPet.Core.Autonomy;
using NUnit.Framework;
using UnityEngine;

public class MotionSynergyTests
{
    [Test]
    public void LabanEffortModulatesByActivityAndDrives()
    {
        var drives = new CompanionDrives(0.8f, 0.2f, 0.1f, 0.5f);
        LabanEffort divine = LabanEffort.Evaluate(CompanionActivity.SoloDivine, drives, inFlow: true);
        LabanEffort relocate = LabanEffort.Evaluate(CompanionActivity.Relocate, drives, inFlow: false);

        Assert.Greater(divine.Sustain, relocate.Sustain);
        Assert.Greater(divine.Boundness, relocate.Boundness);
        Assert.That(divine.Weight, Is.InRange(0f, 1f));
        Assert.That(divine.Directness, Is.InRange(0f, 1f));
    }

    [Test]
    public void BasalGangliaGateSuppressesContrappostoDuringLocomotionAndGrab()
    {
        BasalGangliaGate idle = BasalGangliaGate.Compute(
            hasPhysicalControl: false, usesLocomotion: false, seated: false, maintainsPosture: true, responseWeight: 0f);
        BasalGangliaGate walk = BasalGangliaGate.Compute(
            hasPhysicalControl: false, usesLocomotion: true, seated: false, maintainsPosture: false, responseWeight: 0f);
        BasalGangliaGate grab = BasalGangliaGate.Compute(
            hasPhysicalControl: true, usesLocomotion: false, seated: false, maintainsPosture: false, responseWeight: 0f);

        Assert.Greater(idle.ContrappostoGate, 0.7f);
        Assert.Greater(idle.UpperSynergyGate, 0.8f);
        Assert.AreEqual(0f, walk.ContrappostoGate, 1e-4f);
        Assert.AreEqual(0f, grab.ContrappostoGate, 1e-4f);
        Assert.AreEqual(1f, grab.GrabGuardGate, 1e-4f);
    }

    [Test]
    public void FingerSynergiesProduceDistinctPhysiologicalCurls()
    {
        LabanEffort effort = LabanEffort.FuXuanBaseline;
        MotionSynergyLayer.EvaluateFingerTargets(FingerSynergyId.DivinerPoint, effort, out float[] divL, out float[] divR);
        MotionSynergyLayer.EvaluateFingerTargets(FingerSynergyId.GuardedFold, effort, out float[] guardL, out float[] guardR);

        Assert.Less(divR[0], divR[3]); // Index poised straighter than ring/little
        Assert.Greater(guardL[0], divL[0]); // Guarded fold curls tighter than relaxed/diviner
        Assert.AreEqual(4, guardR.Length);
    }

    [Test]
    public void MotionSynergyLayerAppliesAndGatesOnStateChange()
    {
        var go = new GameObject("SynergyTestRig");
        try
        {
            var layer = go.AddComponent<MotionSynergyLayer>();
            layer.Initialize(go.transform, Vector3.forward);

            // Step in SoloDivine standing posture -> Contrapposto & Finger gates open
            for (int i = 0; i < 30; i++)
            {
                layer.UpdateAutonomousState(
                    CompanionActivity.SoloDivine, LabanEffort.FuXuanBaseline, FingerSynergyId.DivinerPoint,
                    hasPhysicalControl: false, usesLocomotion: false, seated: false, maintainsPosture: true, responseWeight: 0f, dt: 0.05f);
            }
            Assert.Greater(layer.ContrappostoGate, 0.7f);
            Assert.AreEqual(0f, layer.GrabGuardGate, 0.05f);

            // Transition to Grab -> GrabGuard opens & Contrapposto shuts down
            for (int i = 0; i < 30; i++)
            {
                layer.UpdateAutonomousState(
                    CompanionActivity.EngageUser, LabanEffort.FuXuanBaseline, FingerSynergyId.GuardedFold,
                    hasPhysicalControl: true, usesLocomotion: false, seated: false, maintainsPosture: false, responseWeight: 0f, dt: 0.05f);
            }
            Assert.Greater(layer.GrabGuardGate, 0.9f);
            Assert.Less(layer.ContrappostoGate, 0.05f);
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void FingerCurlDependsOnIndividualClearanceAndSurfaceReach()
    {
        var near = new PoseFrame.HandSupport(Vector3.zero, Vector3.zero, Vector3.up, 1f);
        MethodInfo influence = typeof(MotionSynergyLayer).GetMethod("SupportInfluence", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo conform = typeof(MotionSynergyLayer).GetMethod("ConformCurl", BindingFlags.NonPublic | BindingFlags.Static);
        float Influence(Vector3 wrist) => (float)influence.Invoke(null, new object[] { near, wrist, .06f });
        float Curl(float clearance, float weight) => (float)conform.Invoke(null, new object[] { 28f, clearance, .06f, weight });
        Assert.That(Influence(Vector3.zero), Is.EqualTo(1f));
        Assert.That(Influence(Vector3.right * .06f), Is.InRange(.1f, .8f));
        Assert.That(Influence(Vector3.right * .10f), Is.Zero);
        float tight = Curl(.005f, 1f);
        float loose = Curl(.045f, 1f);
        Assert.That(tight, Is.LessThan(6f));
        Assert.That(loose, Is.GreaterThan(tight + 12f));
        Assert.That(Curl(.005f, 0f), Is.EqualTo(28f));
    }

    [Test]
    public void OfficialWristAdaptsToOneSupportAndReleasesWithoutChangingTheOtherHand()
    {
        var prefab = Resources.Load<GameObject>("FuXuan_Official");
        Assert.That(prefab, Is.Not.Null);
        var go = Object.Instantiate(prefab);
        try
        {
            var rig = go.GetComponentInChildren<Animator>();
            rig.enabled = false;
            var body = go.AddComponent<BodyPoseCommit>();
            body.Initialize(rig);
            var layer = go.AddComponent<MotionSynergyLayer>();
            layer.Initialize(go.transform, Vector3.forward);
            body.RegisterLayer(layer);
            var support = new LeftSupportSource();
            void Step()
            {
                layer.UpdateAutonomousState(CompanionActivity.PerchRest, LabanEffort.FuXuanBaseline,
                    FingerSynergyId.SleeveGather, false, false, true, true, 0f, 1f / 60f);
                body.CommitPreparedFrame(support);
            }

            for (int i = 0; i < 100; i++) Step();
            Quaternion leftRest = body.Frame.GetRotation(HumanBodyBones.LeftHand);
            Quaternion rightRest = body.Frame.GetRotation(HumanBodyBones.RightHand);
            support.Roll = 30f;
            for (int i = 0; i < 90; i++) Step();
            Quaternion leaned = body.Frame.GetRotation(HumanBodyBones.LeftHand);
            Assert.That(Quaternion.Angle(leftRest, leaned), Is.GreaterThan(15f));
            Assert.That(Quaternion.Angle(rightRest, body.Frame.GetRotation(HumanBodyBones.RightHand)), Is.LessThan(5f));
            support.Roll = -30f;
            for (int i = 0; i < 90; i++) Step();
            Quaternion otherSide = body.Frame.GetRotation(HumanBodyBones.LeftHand);
            Assert.That(Quaternion.Angle(leaned, otherSide), Is.GreaterThan(35f));

            support.Roll = 0f;
            Step();
            Assert.That(body.Frame.LeftHandSupport.Weight, Is.Zero);
            Assert.That(Quaternion.Angle(otherSide, body.Frame.GetRotation(HumanBodyBones.LeftHand)), Is.LessThan(9f));
            for (int i = 0; i < 90; i++) Step();
            Assert.That(Quaternion.Angle(leftRest, body.Frame.GetRotation(HumanBodyBones.LeftHand)), Is.LessThan(5f));
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }

    [TestCase(0f)]
    [TestCase(32f)]
    public void QuietStandingHandsHangAtTheSidesWithAlignedWristsAndLooselyCurledFingers(float yaw)
    {
        var go = Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        try
        {
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            var rig = go.GetComponentInChildren<Animator>();
            rig.enabled = false;
            var body = go.AddComponent<BodyPoseCommit>();
            body.Initialize(rig);
            var layer = go.AddComponent<MotionSynergyLayer>();
            Vector3 localForward = Vector3.forward;
            layer.Initialize(go.transform, localForward);
            body.RegisterLayer(layer);
            var posture = new PerchPoseSource(go.transform, rig, localForward, variationSeed: 17);
            posture.SetLiveBias(.5f, .5f, 0f, activityOwnsAttention: true);
            Assert.That(posture.Start(CompanionActivity.SoloDivine), Is.True);
            var restRingLeft = rig.GetBoneTransform(HumanBodyBones.LeftRingIntermediate).localRotation;
            var restRingRight = rig.GetBoneTransform(HumanBodyBones.RightRingIntermediate).localRotation;
            for (int i = 0; i < 105; i++)
            {
                posture.Advance(1f / 60f);
                layer.UpdateAutonomousState(CompanionActivity.SoloDivine, LabanEffort.FuXuanBaseline,
                    FingerSynergyId.DivinerPoint, false, false, false, true, 0f, 1f / 60f);
                body.CommitPreparedFrame(posture);
            }
            Vector3 Position(HumanBodyBones bone) => body.Frame.WorldMatrix(bone).GetColumn(3);
            Vector3 hips = Position(HumanBodyBones.Hips);
            Vector3 facing = go.transform.forward;
            foreach (bool left in new[] { true, false })
            {
                var wristBone = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
                var elbow = left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
                var middle = left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal;
                var ring = left ? HumanBodyBones.LeftRingIntermediate : HumanBodyBones.RightRingIntermediate;
                Vector3 wrist = Position(wristBone);
                Assert.That(wrist.y - hips.y, Is.LessThan(.06f), $"{wristBone} should hang near the hip.");
                Assert.That(Vector3.Dot(wrist - hips, facing), Is.LessThan(.14f));
                Assert.That(Vector3.Angle(wrist - Position(elbow), Position(middle) - wrist), Is.LessThan(30f));
                Assert.That(Quaternion.Angle(left ? restRingLeft : restRingRight, body.Frame.GetRotation(ring)),
                    Is.LessThan(18f), "An unsupported hand should not curl into a grip.");
            }
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }

    private sealed class LeftSupportSource : IPoseSource
    {
        public float Roll;

        public void WritePose(PoseFrame frame)
        {
            if (Roll == 0f) return;
            Vector3 wrist = frame.WorldMatrix(HumanBodyBones.LeftHand).GetColumn(3);
            Vector3 middle = frame.WorldMatrix(HumanBodyBones.LeftMiddleProximal).GetColumn(3);
            Vector3 index = frame.WorldMatrix(HumanBodyBones.LeftIndexProximal).GetColumn(3);
            Vector3 little = frame.WorldMatrix(HumanBodyBones.LeftLittleProximal).GetColumn(3);
            Vector3 direction = (middle - wrist).normalized;
            Vector3 normal = Quaternion.AngleAxis(Roll, direction) * Vector3.Cross(direction, index - little).normalized;
            frame.SetHandSupport(true, new PoseFrame.HandSupport(wrist, wrist - normal * .01f, normal, 1f));
        }
    }
}
