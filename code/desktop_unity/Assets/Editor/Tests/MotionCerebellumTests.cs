using System;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class MotionCerebellumTests
{
    private const System.Reflection.BindingFlags InternalInstance =
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

    private sealed class CountingSource : IPoseSource
    {
        public int Writes;
        public void WritePose(PoseFrame frame) => ++Writes;
    }

    [UnityEngine.TestTools.UnityTest]
    public System.Collections.IEnumerator ActualWriterTracksOwnershipAcrossGrabDiagnosticPostureTravelAndRealtime()
    {
        // Grab allocates a separate physics scene. Run it under the real play-mode lifecycle.
        yield return new UnityEngine.TestTools.EnterPlayMode();
        WithMotion((body, motion, _) =>
        {
            void Expect(PoseSourceId id)
            {
                body.CommitPreparedFrame();
                Assert.That(body.Source, Is.SameAs(motion));
                Assert.That(motion.ActivePoseSourceId, Is.EqualTo(id));
            }
            void Call(string method, params object[] args) =>
                typeof(MotionCerebellum).GetMethod(method, InternalInstance).Invoke(motion, args);

            var diagnostic = new CountingSource();
            int attempts = 0;
            bool accept = true;
            Func<PoseFrame, Action<PoseFrame>, bool> realtime = (frame, local) =>
            {
                attempts++;
                if (accept) local(frame);
                return accept;
            };
            typeof(MotionCerebellum).GetProperty("L2RealtimeWriter", InternalInstance).SetValue(motion, realtime);

            // Drive the real internal chunk/physics paths without adding runtime test switches.
            var assembly = typeof(MotionCerebellum).Assembly;
            var chunksType = assembly.GetType("FuXuanPet.Core.M1.DesktopActionChunks", true);
            var demo = assembly.GetType("FuXuanPet.Core.M1.M1LocomotionDemo", true);
            var landing = Resources.Load<M1LandingProfile>("M1/LandingProfile");
            using var chunks = (IDisposable)Activator.CreateInstance(chunksType, body.Rig, landing);
            Call("BindDesktopChunks", chunks);
            var feet = demo.GetMethod("CaptureRestFeet").Invoke(null, new object[] { body.transform, body.Rig });
            chunksType.GetMethod("BeginTravel").Invoke(chunks, new object[] { body.transform,
                Resources.Load<LocomotionProfile>("M1/LocomotionProfile"), Vector3.forward, feet, .5f, false });
            Call("SetDiagnosticPose", diagnostic);
            var anchor = body.Rig.GetBoneTransform(HumanBodyBones.Chest).position;
            Call("BeginGrab", anchor, 0d, (Action<string>)(_ => { }), .55f, 38f);
            try
            {
                Expect(PoseSourceId.Physical);
                Assert.That(diagnostic.Writes, Is.Zero);
            }
            finally { Call("EndGrab", false, 0f); }

            motion.SetPostureGoal(CompanionActivity.PerchRest, false, true, false, 0);
            Assert.That(motion.MaintainsPosture, Is.True);
            Expect(PoseSourceId.Diagnostic);
            Assert.That(diagnostic.Writes, Is.EqualTo(1));
            Call("SetDiagnosticPose", (object)null);
            Expect(PoseSourceId.Posture);
            motion.ClearPosture();
            Expect(PoseSourceId.DesktopChunk);
            Assert.That(attempts, Is.Zero);
            chunksType.GetMethod("EndTravel").Invoke(chunks, null);
            Expect(PoseSourceId.L2Realtime);
            accept = false;
            Expect(PoseSourceId.Locomotion);
            Call("SuspendLocomotion");
            Expect(PoseSourceId.Fallback);
            Assert.That(attempts, Is.EqualTo(3));
        });
        yield return new UnityEngine.TestTools.ExitPlayMode();
    }

    [Test]
    public void RealtimeBlendsOrDeclinesWithoutDoubleWritingTheFallback()
    {
        WithMotion((body, original, _) =>
        {
            var fallback = new CountingSource();
            using (var motion = new MotionCerebellum(body, fallback, null, Vector3.forward, 0))
            {
                Assert.That(motion.ActivePoseSourceId, Is.EqualTo(PoseSourceId.None));
                bool blend = true;
                Func<PoseFrame, Action<PoseFrame>, bool> realtime = (frame, local) =>
                {
                    if (blend) local(frame);
                    return blend;
                };
                typeof(MotionCerebellum).GetProperty("L2RealtimeWriter", InternalInstance).SetValue(motion, realtime);
                motion.WritePose(body.Frame);
                Assert.That(motion.ActivePoseSourceId, Is.EqualTo(PoseSourceId.L2Realtime));
                Assert.That(fallback.Writes, Is.EqualTo(1));
                blend = false;
                motion.WritePose(body.Frame);
                Assert.That(motion.ActivePoseSourceId, Is.EqualTo(PoseSourceId.Fallback));
                Assert.That(fallback.Writes, Is.EqualTo(2));
            }
            using var empty = new MotionCerebellum(body, null, null, Vector3.forward, 0);
            empty.WritePose(body.Frame);
            Assert.That(empty.ActivePoseSourceId, Is.EqualTo(PoseSourceId.None));
        });
    }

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
