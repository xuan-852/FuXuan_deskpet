using System;
using System.IO;
using System.Text;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public class MotionMatchingProviderTests
{
    private const float Step = 1f / 60f;
    private MotionBrainProfile _profile;

    [SetUp]
    public void SetUp() => _profile = ScriptableObject.CreateInstance<MotionBrainProfile>();

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_profile);

    private sealed class FixedState : IMotionStateSource
    {
        public MotionBodyState BodyState { get; set; }
    }

    [Test]
    public void MotionStateKeepsUnknownSeparateFromStationaryAndUnsupported()
    {
        var provider = new FixedState();
        Assert.IsFalse(provider.BodyState.IsValid);
        provider.BodyState = new MotionBodyState(10, 1, MotionSpace.Locomotion);
        Assert.IsTrue(provider.BodyState.IsValid);
        Assert.IsNull(provider.BodyState.RootPosition);
        Assert.IsNull(provider.BodyState.Support);
        Assert.IsNull(provider.BodyState.Stable);
        Assert.IsNull(provider.BodyState.AngularVelocity);
        Assert.IsNull(provider.BodyState.Phase);
        Assert.IsNull(MotionBodyState.ReadLocomotionVelocity(provider, 10));
        provider.BodyState = new MotionBodyState(10, 2, MotionSpace.Locomotion,
            linearVelocity: Vector3.zero, support: MotionSupport.None, stable: false);
        Assert.AreEqual(Vector3.zero, MotionBodyState.ReadLocomotionVelocity(provider, 10.01));
        Assert.AreEqual(MotionSupport.None, provider.BodyState.Support);
        Assert.AreEqual(false, provider.BodyState.Stable);
        Assert.IsNull(MotionBodyState.ReadLocomotionVelocity(provider, 10.081));
        Assert.IsNull(MotionBodyState.ReadLocomotionVelocity(provider, 9.99));
        Assert.IsNull(MotionBodyState.ReadLocomotionVelocity(provider, double.NaN));
        Assert.IsNull(MotionBodyState.ReadLocomotionVelocity(null, 10));
        provider.BodyState = new MotionBodyState(10, 3, MotionSpace.Stage, linearVelocity: Vector3.right);
        Assert.IsNull(MotionBodyState.ReadLocomotionVelocity(provider, 10));
    }

    [Test]
    public void MotionStateRejectsNonFiniteOrUnframedSamples()
    {
        var invalid = new Vector3(float.NaN, 0f, float.PositiveInfinity);
        Assert.IsFalse(new MotionBodyState(double.NaN, 1, MotionSpace.Stage).IsValid);
        Assert.IsFalse(new MotionBodyState(1, 0, MotionSpace.Stage).IsValid);
        Assert.IsFalse(new MotionBodyState(1, 1, MotionSpace.Unknown).IsValid);
        Assert.IsFalse(new MotionBodyState(1, 1, MotionSpace.Stage, rootPosition: invalid).IsValid);
        Assert.IsFalse(new MotionBodyState(1, 1, MotionSpace.Stage, linearVelocity: invalid).IsValid);
        Assert.IsFalse(new MotionBodyState(1, 1, MotionSpace.Stage, angularVelocity: invalid).IsValid);
        Assert.IsFalse(new MotionBodyState(1, 1, MotionSpace.Stage, support: (MotionSupport)8).IsValid);
    }

    [Test]
    public void MatchingPublishesOnlyExecutedSamplesAndInvalidatesOnHandoff()
    {
        var provider = new MotionMatchingProvider(Fixture(), _profile);
        IMotionBackend source = provider;
        Assert.IsFalse(source.BodyState.IsValid);
        source.Submit(new LocomotionIntent(Vector3.right * .36f, 36f, 0));
        source.Advance(2 * Step);
        var first = source.BodyState;
        Assert.IsTrue(first.IsValid);
        Assert.AreEqual(source.Phase, first.Phase);
        Assert.AreEqual(provider.Velocity, first.LinearVelocity);
        Assert.AreEqual(Vector3.zero, first.LinearVelocity, "Still turning before the first step");
        Assert.AreEqual(source.Current.YawDelta * Mathf.Deg2Rad / (2 * Step),
            first.AngularVelocity.Value.y, 1e-5f);
        Assert.AreEqual((MotionSupport)source.Current.FootContact, first.Support);
        Assert.IsNull(first.RootPosition);
        Assert.IsNull(first.Stable);
        source.Advance(Step * .25f);
        Assert.AreEqual(first.Sequence, source.BodyState.Sequence);
        Assert.AreEqual(first.Timestamp, source.BodyState.Timestamp);
        source.Advance(Step);
        Assert.Greater(source.BodyState.Sequence, first.Sequence);
        source.Advance(float.NaN);
        Assert.IsFalse(source.BodyState.IsValid);
        source.Advance(Step);
        var control = new BodyControl();
        Assert.IsTrue(control.TryTakeControl(ControlAuthority.UserDirectCall));
        source.ObserveControl(control.Current);
        Assert.IsFalse(source.BodyState.IsValid);
        source.Advance(Step);
        Assert.IsTrue(source.BodyState.IsValid);
        source.Seed(null, 0f);
        Assert.IsFalse(source.BodyState.IsValid);
    }

    [Test]
    public void ClothVelocityFollowsActiveBackendAcrossNeuralHandoff()
    {
        var prefab = Resources.Load<GameObject>(Model3DRenderer.OfficialPrefabResourceName);
        if (prefab == null)
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(Model3DRenderer.OfficialPrefabEditorPath);
        var model = Object.Instantiate(prefab);
        var matching = new MotionMatchingProvider(Fixture(), _profile);
        var type = typeof(MotionMatchingProvider).Assembly.GetType("FuXuanPet.Core.M4.NeuralActionChunkSource", true);
        const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var neural = (IMotionBackend)Activator.CreateInstance(type, fields, null,
            new object[] { matching, IntPtr.Zero, false, null }, null);
        try
        {
            var bridge = new ActionChunkBridge(model.GetComponentInChildren<Animator>(true),
                Resources.Load<FuXuanPet.Core.M1.CharacterRigProfile>("M1/CharacterRigProfile"), _profile);
            var stage = new FuXuanPet.Core.M3.DesktopStageSpace(1000, 0f, 1f, 100, true);
            Assert.AreEqual(BackendStatus.Unseeded, neural.Status);
            Assert.IsTrue((matching.Capabilities & MotionCapabilities.PreciseStop) != 0);
            Assert.AreEqual(MotionCapabilities.None, neural.Capabilities & MotionCapabilities.PreciseStop);
            foreach (IMotionBackend next in new IMotionBackend[] { matching, neural, matching })
            {
                bridge.SwitchTo(next, 0f);
                Assert.AreEqual(BackendStatus.Ready, next.Status);
                Assert.IsFalse(next.BodyState.IsValid);
                // Hold prediction pending. No native model is loaded by this EditMode test.
                if (next == neural)
                {
                    var pending = new System.Threading.Tasks.TaskCompletionSource<(float[], float[], long)>();
                    type.GetField("_job", fields).SetValue(neural, pending.Task);
                    type.GetField("_started", fields).SetValue(neural, System.Diagnostics.Stopwatch.GetTimestamp());
                }
                var source = bridge.Source;
                Assert.IsTrue(source.Submit(new LocomotionIntent(Vector3.left * .36f, 0f, 0)));
                source.Advance(5 * Step);
                var speed = MotionBodyState.ReadLocomotionVelocity(source as IMotionStateSource, MotionBodyState.Now);
                Assert.AreEqual(matching.Velocity, speed);
                var sample = new ClothStageMotion(stage, 500, false, 0, speed.Value, _profile.settledSpeed);
                Assert.IsTrue(sample.Walking);
                Assert.AreEqual(-matching.Velocity.x, ClothStageMotion.Measure(Vector2.zero, Step, sample).x);
            }
        }
        finally
        {
            ((IDisposable)neural).Dispose();
            Object.DestroyImmediate(model);
        }
        Assert.AreEqual(BackendStatus.Disposed, neural.Status);
        Assert.IsFalse(neural.BodyState.IsValid);
        Assert.IsFalse(neural.Submit(new LocomotionIntent(Vector3.zero, 0f, 0)));
    }

    [Test]
    public void CancelAcknowledgesThenBrakesLocallyBeforeSettling()
    {
        var source = new MotionMatchingProvider(Fixture(), _profile);
        source.Submit(new LocomotionIntent(Vector3.right * .36f, 36f, 0));
        for (int i = 0; i < 150; i++) source.Advance(Step);
        Assert.That(source.Phase, Is.EqualTo(LocomotionPhase.Moving));
        var cancel = new LocomotionIntent(Vector3.zero, 0f, 0);
        Assert.IsTrue(source.Submit(cancel));
        Assert.That(source.Phase, Is.EqualTo(LocomotionPhase.StopRequested));
        source.Advance(Step * .4f);
        Assert.That(source.Phase, Is.EqualTo(LocomotionPhase.StopRequested));
        source.Advance(Step * .6f);
        Assert.That(source.Phase, Is.EqualTo(LocomotionPhase.Braking));
        float x = source.Current.Translation.x;
        bool aligned = false;
        for (int i = 0; i < 240; i++)
        {
            source.Submit(cancel);
            source.Advance(Step);
            Assert.That(source.Current.Translation.x, Is.GreaterThanOrEqualTo(0f));
            x += source.Current.Translation.x;
            aligned |= source.Phase == LocomotionPhase.Aligning;
            if (source.Settled)
                Assert.That(Mathf.Abs(source.Current.YawDelta), Is.LessThan(.0011f));
        }
        Assert.IsTrue(aligned);
        Assert.That(x, Is.InRange(.01f, .09f));
        Assert.IsTrue(source.Settled);
    }

    [TestCase(1, 50, .75f)]
    [TestCase(-1, 50, .75f)]
    [TestCase(1, 60, .037f)]
    [TestCase(-1, 30, .19f)]
    [TestCase(1, 120, .52f)]
    public void PreciseStopUsesRemainingDistanceWithoutReversing(int direction, int hz, float target)
    {
        var source = new MotionMatchingProvider(Fixture(), _profile);
        float facing = direction * 36f;
        var velocity = Quaternion.Euler(0f, facing, 0f) * Vector3.forward * .36f;
        float x = 0f;
        bool braked = false;
        for (int i = 0; i < hz * 10; ++i)
        {
            float left = target - x;
            var intent = left > 1e-6f || source.Velocity.magnitude > .0001f
                ? new LocomotionIntent(velocity, facing, 0, left * direction)
                : new LocomotionIntent(Vector3.zero, 0f, 0);
            Assert.IsTrue(source.Submit(intent));
            source.Advance(1f / hz);
            float dx = direction * source.Current.Translation.x;
            Assert.That(dx, Is.GreaterThanOrEqualTo(-1e-6f));
            x += dx;
            Assert.That(x, Is.LessThanOrEqualTo(target + 1e-5f));
            braked |= source.Phase == LocomotionPhase.Braking && x < target;
        }
        Assert.IsTrue(braked);
        Assert.That(x, Is.EqualTo(target).Within(1e-5f));
        Assert.IsTrue(source.Settled);
    }

    [Test]
    public void PreciseBrakeAcceptsNewGoalAndRejectsInvalidDistance()
    {
        var source = new MotionMatchingProvider(Fixture(), _profile);
        var velocity = Vector3.right * .36f;
        source.Submit(new LocomotionIntent(velocity, 0f, 0));
        for (int i = 0; i < 90; i++) source.Advance(Step);
        source.Submit(new LocomotionIntent(velocity, 0f, 0, .025f));
        source.Advance(Step);
        Assert.That(source.Phase, Is.EqualTo(LocomotionPhase.Braking));
        Assert.IsFalse(source.Submit(new LocomotionIntent(velocity, 0f, 0, float.NaN)));
        Assert.IsFalse(source.Submit(new LocomotionIntent(velocity, 0f, 1, 1f)));
        Assert.IsTrue(source.Submit(new LocomotionIntent(velocity, 0f, 0, 1f)));
        source.Advance(Step);
        Assert.That(source.Phase, Is.EqualTo(LocomotionPhase.Moving));
        Assert.That(source.Velocity.x, Is.GreaterThan(.2f));
    }

    [Test]
    public void SearchUsesDeterministicFrameOrderAndIntentMask()
    {
        MotionDatabase library = Fixture();
        var query = new float[MotionDatabase.Dimensions];
        var weights = new float[MotionDatabase.Dimensions];
        Array.Fill(weights, 1f);
        Assert.That(library.Find(query, weights, MotionKind.Left | MotionKind.Right, 20), Is.EqualTo(2));
        Assert.That(library.Find(query, weights, MotionKind.Start, 20), Is.EqualTo(4));
        Assert.That(library.Find(query, weights, 0, 20), Is.EqualTo(-1));
    }

    [Test]
    public void DelayedOwnershipSnapshotCannotRestoreAnOlderAutonomousEpoch()
    {
        var control = new BodyControl();
        var source = new MotionMatchingProvider(Fixture(), _profile);
        var old = control.Current;
        Assert.IsTrue(control.TryTakeControl(ControlAuthority.UserGrab));
        source.ObserveControl(control.Current);
        source.ObserveControl(old);
        Assert.IsFalse(source.Submit(new LocomotionIntent(Vector3.left, 30f, old.Epoch)));
        Assert.AreEqual(control.Current.Epoch, source.Current.ControlEpoch);
        Assert.IsTrue(control.TryRelease(control.Current));
        source.ObserveControl(control.Current);
        var recovering = control.Current;
        Assert.IsTrue(control.TryCompleteRecovery(recovering));
        source.ObserveControl(control.Current);
        source.ObserveControl(recovering);
        Assert.IsTrue(source.Submit(new LocomotionIntent(Vector3.right, -30f, control.Current.Epoch)));
    }

    [Test]
    public void InvalidLocomotionSamplesCannotPoisonTheFollowingFrame()
    {
        var source = new MotionMatchingProvider(Fixture(), _profile);
        Assert.IsFalse(source.Submit(new LocomotionIntent(new Vector3(float.NaN, 0, .1f), 0, 0)));
        Assert.IsFalse(source.Submit(new LocomotionIntent(Vector3.zero, float.PositiveInfinity, 0)));
        source.Advance(float.NaN);
        Assert.IsTrue(source.Submit(new LocomotionIntent(Vector3.forward * .3f, 0, 0)));
        for (int i = 0; i < 90; i++) source.Advance(Step);
        Assert.Greater(source.Velocity.z, .1f);
    }

    [Test]
    public void UserControlRejectsStaleIntentAndSettlesFacingFront()
    {
        var body = new BodyControl();
        var provider = new MotionMatchingProvider(Fixture(), _profile);
        Assert.That(provider.Submit(new LocomotionIntent(Vector3.right * .44f, 58f, 0)), Is.True);
        for (int i = 0; i < 140; i++) provider.Advance(Step);
        Assert.That(provider.Velocity.magnitude, Is.GreaterThan(.25f));
        Assert.That(provider.Facing, Is.GreaterThan(40f));

        Assert.That(body.TryTakeControl(ControlAuthority.UserDirectCall), Is.True);
        provider.ObserveControl(body.Current);
        Assert.That(provider.Submit(new LocomotionIntent(Vector3.left, -50f, 0)), Is.False);
        Assert.That(provider.Submit(new LocomotionIntent(Vector3.left, -50f, body.Current.Epoch)), Is.False);
        provider.Advance(Step);
        Assert.That(provider.Current.ControlEpoch, Is.EqualTo(body.Current.Epoch));
        Assert.That(provider.CurrentKind, Is.EqualTo(MotionKind.Stop));
        Assert.That(provider.Velocity.magnitude, Is.GreaterThan(.25f));
        for (int i = 0; i < 250; i++) provider.Advance(Step);
        Assert.That(provider.Settled, Is.True);
        Assert.That(provider.Velocity.magnitude, Is.LessThan(.02f));
        Assert.That(provider.Facing, Is.EqualTo(0f).Within(.7f));
    }

    [Test]
    public void ActionChunkSupportsPoseSeedingAndInertialTransitions()
    {
        var source = new MotionMatchingProvider(Fixture(), _profile);
        var replacement = new MotionMatchingProvider(Fixture(), _profile);
        ActionChunk chunk = source.Current;
        Assert.That(source.Submit(new LocomotionIntent(Vector3.forward * .4f, 0f, 0)), Is.True);
        source.Advance(Step);
        Assert.That(Quaternion.Angle(Quaternion.identity, chunk.Rotations[0]), Is.LessThan(.02f));
        for (int i = 0; i < 36; i++) source.Advance(Step);
        Assert.That(source.Current, Is.SameAs(chunk));
        Assert.That(source.Current.Bones, Is.EqualTo(new[] { HumanBodyBones.Hips }));
        replacement.Seed(source.Current, source.Facing);
        Assert.That(Quaternion.Angle(replacement.Current.Rotations[0], chunk.Rotations[0]), Is.LessThan(.02f));
        Assert.That(replacement.Current.Hips, Is.EqualTo(chunk.Hips));
        Assert.That(replacement.Current.Translation, Is.EqualTo(Vector3.zero));
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void WalkingTurnsBeforeMovingAndBrakesBeforeTurningBack(int direction)
    {
        var source = new MotionMatchingProvider(Fixture(), _profile);
        float heading = 46f * direction;
        Vector3 path = Quaternion.Euler(0f, heading, 0f) * Vector3.forward;
        Assert.That(source.Submit(new LocomotionIntent(path * .36f, heading, 0)), Is.True);
        for (int i = 0; i < 10; i++)
        {
            source.Advance(Step);
            Assert.That(source.Current.Translation.sqrMagnitude, Is.LessThan(1e-7f));
        }
        Assert.That(source.Facing * direction, Is.GreaterThan(1f));
        for (int i = 0; i < 140; i++) source.Advance(Step);
        Assert.That(source.Velocity.magnitude, Is.GreaterThan(.25f));

        float headingAtStop = source.Facing;
        Assert.That(source.Submit(new LocomotionIntent(Vector3.zero, 0f, 0)), Is.True);
        for (int i = 0; i < 10; i++) source.Advance(Step);
        Assert.That(source.Velocity.magnitude, Is.InRange(_profile.settledSpeed, .26f));
        Assert.That(Mathf.Abs(Mathf.DeltaAngle(headingAtStop, source.Facing)), Is.LessThan(.1f));
        for (int i = 0; i < 250; i++) source.Advance(Step);
        Assert.That(source.Settled, Is.True);
    }

    [Test]
    public void BrakingCarriesTheSelectedStepThroughItsFootfallBeforeTurning()
    {
        var source = new MotionMatchingProvider(Fixture(), _profile);
        const float heading = 38f;
        Vector3 path = Quaternion.Euler(0f, heading, 0f) * Vector3.forward;
        source.Submit(new LocomotionIntent(path * .36f, heading, 0));
        for (int i = 0; i < 180; i++) source.Advance(Step);
        Assert.That(source.Velocity.magnitude, Is.GreaterThan(.25f));
        float headingAtStop = source.Facing;

        // The desktop can come to rest before the selected stop pose completes its last step.
        _profile.speedBraking = 30f;
        source.Submit(new LocomotionIntent(Vector3.zero, 0f, 0));
        source.Advance(Step);
        Assert.That(source.Velocity.sqrMagnitude, Is.Zero);
        Assert.That(source.CurrentKind, Is.EqualTo(MotionKind.Stop));
        Assert.That(source.Current.FootContact, Is.EqualTo(1));
        int matchedFrame = source.Row;

        source.Advance(Step);
        Assert.That(source.Row, Is.EqualTo(matchedFrame + 1));
        Assert.That(source.Current.FootContact, Is.EqualTo(1));
        Assert.That(source.Facing, Is.EqualTo(headingAtStop).Within(.01f));
        source.Advance(Step);
        Assert.That(source.Current.FootContact, Is.EqualTo(3));
        Assert.That(source.Facing, Is.EqualTo(headingAtStop).Within(.01f));

        for (int i = 0; i < 250; i++) source.Advance(Step);
        Assert.That(source.Settled, Is.True);
    }

    [TestCase(4.4f)]
    [TestCase(-4.4f)]
    public void SmallFacingCorrectionFinishesWhileBothFeetRemainGrounded(float yaw)
    {
        var source = new MotionMatchingProvider(Fixture(), _profile);
        source.Seed(null, yaw);
        var control = new BodyControl();
        Assert.That(control.TryTakeControl(ControlAuthority.UserDirectCall), Is.True);
        source.ObserveControl(control.Current);
        for (int i = 0; i < 27; i++)
        {
            source.Advance(Step);
            Assert.That(source.Current.FootContact, Is.EqualTo(3));
            Assert.That(source.Current.Translation.sqrMagnitude, Is.Zero);
        }
        Assert.That(Mathf.Abs(source.Facing), Is.LessThan(2f));
    }

    [Test]
    public void AirborneSwingFootRejectsSideRollWhileKeepingToeLift()
    {
        var model = Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        var options = Object.Instantiate(Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile"));
        try
        {
            Animator animator = model.GetComponentInChildren<Animator>(true);
            var commit = model.AddComponent<BodyPoseCommit>();
            commit.Initialize(animator);
            var bridge = new ActionChunkBridge(animator,
                Resources.Load<FuXuanPet.Core.M1.CharacterRigProfile>("M1/CharacterRigProfile"), options);
            Assert.That(bridge.TryEnableConfigured(0f), Is.True);
            bridge.BindFrame(commit.Frame);
            Transform ankle = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform toes = animator.GetBoneTransform(HumanBodyBones.LeftToes);
            var root = new Pose(model.transform.position, model.transform.rotation);
            Vector3 forward = Vector3.ProjectOnPlane(toes.position - ankle.position, Vector3.up).normalized;
            Assert.That(forward.sqrMagnitude, Is.GreaterThan(.95f));
            Vector3 localForward = ankle.InverseTransformDirection(forward);
            Vector3 localUp = ankle.InverseTransformDirection(Vector3.up);
            Vector3 localRight = Vector3.Cross(localUp, localForward);
            bridge.ResumeVisiblePose(0f, 0);
            ActionChunk outgoing = bridge.Source.Current;
            int index = Array.IndexOf(outgoing.Bones, HumanBodyBones.LeftFoot);
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            outgoing.Rotations[index] *= Quaternion.AngleAxis(-27f, localRight) * Quaternion.AngleAxis(56f, localForward);
            bridge.AdvanceFootLocks(commit.Frame, root, Step);
            commit.CommitPreparedFrame(bridge, root);

            Vector3 toeAxis = ankle.TransformDirection(localForward);
            Vector3 normal = Vector3.ProjectOnPlane(Vector3.up, toeAxis);
            float roll = Vector3.SignedAngle(normal, ankle.TransformDirection(localUp), toeAxis);
            Assert.That(roll, Is.EqualTo(options.maxLateralSoleTilt).Within(.2f));
            Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(toeAxis, Vector3.up), toeAxis), Is.EqualTo(27f).Within(.2f));
            Assert.That(commit.Frame.LeftFootContact, Is.Zero);
        }
        finally
        {
            Object.DestroyImmediate(model);
            Object.DestroyImmediate(options);
        }
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void NeuralWalkingKeepsTheSameLimbPhaseAsDesktopTranslation(int direction)
    {
        var fallback = new MotionMatchingProvider(Fixture(), _profile);
        var type = typeof(MotionMatchingProvider).Assembly.GetType("FuXuanPet.Core.M4.NeuralActionChunkSource", true);
        const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var source = (IActionChunkSource)Activator.CreateInstance(type, fields, null,
            new object[] { fallback, IntPtr.Zero, false, null }, null);
        float yaw = -direction * 32f;
        source.Seed(null, yaw);
        Assert.That(source.Submit(new LocomotionIntent(Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * .36f, yaw, 0)), Is.True);

        // Simulate a prediction that would raise a knee, displace the hips and break arm timing.
        var future = new float[8 * 134];
        var exaggerated = Quaternion.Euler(87f, 0f, 0f);
        Vector3 x = exaggerated * Vector3.right;
        Vector3 y = exaggerated * Vector3.up;
        for (int frame = 0; frame < 8; frame++)
        {
            for (int joint = 0; joint < source.Current.Bones.Length; joint++)
            {
                int offset = frame * 134 + joint * 6;
                future[offset] = x.x; future[offset + 1] = x.y; future[offset + 2] = x.z;
                future[offset + 3] = y.x; future[offset + 4] = y.y; future[offset + 5] = y.z;
            }
            future[frame * 134 + 127] = .16f;
        }
        type.GetField("_future", fields).SetValue(source, future);
        type.GetField("_blend", fields).SetValue(source, .92f);
        var inFlight = new System.Threading.Tasks.TaskCompletionSource<(float[], float[], long)>();
        type.GetField("_job", fields).SetValue(source, inFlight.Task);
        type.GetField("_started", fields).SetValue(source, System.Diagnostics.Stopwatch.GetTimestamp());
        source.Advance(Step);

        Quaternion Rotation(HumanBodyBones bone) => source.Current.Rotations[Array.IndexOf(source.Current.Bones, bone)];
        Assert.That(source.Current.Translation.x * direction, Is.LessThan(0f));
        Assert.That(source.Current.Translation, Is.EqualTo(fallback.Current.Translation));
        Assert.That(source.Current.FootContact, Is.EqualTo(fallback.Current.FootContact));
        Assert.That(source.Current.Hips, Is.EqualTo(fallback.Current.Hips));
        Assert.That(Quaternion.Angle(Rotation(HumanBodyBones.LeftUpperLeg), Quaternion.identity), Is.LessThan(.1f));
        Assert.That(Quaternion.Angle(Rotation(HumanBodyBones.RightUpperLeg), Quaternion.identity), Is.LessThan(.1f));
        Assert.That(Quaternion.Angle(Rotation(HumanBodyBones.LeftUpperArm), Quaternion.identity), Is.LessThan(.1f));
        Assert.That(Quaternion.Angle(Rotation(HumanBodyBones.RightUpperArm), Quaternion.identity), Is.LessThan(.1f));
        Assert.That(Quaternion.Angle(Rotation(HumanBodyBones.Chest), Quaternion.identity), Is.GreaterThan(20f));

        type.GetField("_frame", fields).SetValue(source, 8);
        for (int frame = 0; frame < 16; frame++) source.Advance(Step);
        Assert.That(Quaternion.Angle(Rotation(HumanBodyBones.Chest), Quaternion.identity), Is.LessThan(.1f),
            "While the next chunk is late, the expired prediction must fade away");
        Assert.That(source.Current.Translation.x * direction, Is.LessThan(0f));
    }

    [Test]
    public void VisibleHumanoidPoseAndYawSeedTheMotionBrainAfterControlHandoff()
    {
        var prefab = Resources.Load<GameObject>(Model3DRenderer.OfficialPrefabResourceName);
        if (prefab == null)
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(Model3DRenderer.OfficialPrefabEditorPath);
        Assert.That(prefab, Is.Not.Null);
        var model = Object.Instantiate(prefab);
        try
        {
            Animator animator = model.GetComponentInChildren<Animator>(true);
            var commit = model.AddComponent<BodyPoseCommit>();
            commit.Initialize(animator);
            var bridge = new ActionChunkBridge(animator,
                Resources.Load<FuXuanPet.Core.M1.CharacterRigProfile>("M1/CharacterRigProfile"), _profile);
            bridge.SwitchTo(new MotionMatchingProvider(Fixture(), _profile), 0f);
            bridge.BindFrame(commit.Frame);

            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Quaternion visibleRotation = Quaternion.Euler(7f, -14f, 3f);
            Vector3 visiblePosition = hips.localPosition + new Vector3(.025f, .018f, -.01f);
            hips.SetLocalPositionAndRotation(visiblePosition, visibleRotation);
            commit.CaptureVisiblePose();
            bridge.SeedVisiblePose(commit.Frame, 23f);

            Assert.That(Quaternion.Angle(bridge.Source.Current.Rotations[0], visibleRotation), Is.LessThan(.01f));
            Assert.That(Vector3.Distance(bridge.Source.Current.Hips, visiblePosition), Is.LessThan(.0001f));
            Assert.That(((MotionMatchingProvider)bridge.Source).Facing, Is.EqualTo(23f).Within(.001f));
            Assert.That(bridge.Source.Current.FootContact, Is.EqualTo(0));
        }
        finally { Object.DestroyImmediate(model); }
    }

    [UnityEngine.TestTools.UnityTest]
    public System.Collections.IEnumerator TurningGrabHoverReleaseAndLandingCommitBeforeBrainResumes()
    {
        yield return new UnityEngine.TestTools.EnterPlayMode();
        var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(Model3DRenderer.OfficialPrefabEditorPath)
            ?? Resources.Load<GameObject>(Model3DRenderer.OfficialPrefabResourceName);
        Assert.That(prefab, Is.Not.Null);
        var model = Object.Instantiate(prefab);
        var animator = model.GetComponentInChildren<Animator>(true);
        var commit = model.AddComponent<BodyPoseCommit>();
        commit.Initialize(animator);
        var profile = Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile");
        var bridge = new ActionChunkBridge(animator,
            Resources.Load<FuXuanPet.Core.M1.CharacterRigProfile>("M1/CharacterRigProfile"), profile);
        var provider = new MotionMatchingProvider(Fixture(), profile);
        bridge.SwitchTo(provider, 0f);
        bridge.BindFrame(commit.Frame);
        provider.Submit(new LocomotionIntent(Vector3.forward * .36f, 36f, 0));
        for (int i = 0; i < 25; i++) provider.Advance(Step);
        Assert.That(provider.Facing, Is.GreaterThan(5f));
        Assert.That(provider.Velocity.magnitude, Is.GreaterThan(.05f));
        commit.CommitPreparedFrame(bridge, new Pose(Vector3.zero, Quaternion.Euler(0, provider.Facing, 0)));

        var landingProfile = Resources.Load<FuXuanPet.Core.M1.M1LandingProfile>("M1/LandingProfile");
        var feed = new FuXuanPet.Core.M1.DesktopLandingFeed(landingProfile);
        feed.Reset();
        var motion = new FuXuanPet.Core.M1.M1AnimationBridge(animator, feed, landingProfile.landingCushionClip,
            landingProfile.fadeIn, landingProfile.fadeOut, landingProfile.blendCurve);
        const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var sample = (GameObject)motion.GetType().GetField("_sampleRoot", fields).GetValue(motion);
        var grabType = typeof(Model3DRenderer).Assembly.GetType("FuXuanPet.Core.M0.M0GrabProbe", true);
        object grab = Activator.CreateInstance(grabType, model.transform, animator,
            Enum.Parse(grabType.GetNestedType("Scenario", System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic), "Mouse"), 0d, (Action<string>)(_ => { }), null,
            (Vector3?)animator.GetBoneTransform(HumanBodyBones.Chest).position, .55f, 85f);
        try
        {
            grabType.GetEvent("SnapshotCommitted").AddEventHandler(grab,
                (Action<FuXuanPet.Core.M0.BodyStateSnapshot, float>)feed.Read);
            var step = grabType.GetMethod("Step");
            var present = grabType.GetMethod("PresentDesktop");
            var current = grabType.GetProperty("Current");
            var presentedRoot = grabType.GetProperty("PresentedRootPose");
            for (int i = 0; i < 55; i++)
            {
                grabType.GetMethod("MoveMouse").Invoke(grab, new object[] { Vector3.up * Mathf.Min(.42f, i * .016f) });
                step.Invoke(grab, new object[] { i * (double)Step, Step });
                present.Invoke(grab, new object[] { 0f, false });
                commit.CommitPreparedFrame((IPoseSource)grab);
            }
            Assert.That(((FuXuanPet.Core.M0.BodyStateSnapshot)current.GetValue(grab)).ActiveGrab.HasValue, Is.True);
            Assert.That(model.transform.position.y, Is.GreaterThan(.12f));
            grabType.GetMethod("ReleaseMouse").Invoke(grab, null);
            bool finished = false, cushioned = false;
            for (int i = 55; i < 400; i++)
            {
                finished |= (bool)step.Invoke(grab, new object[] { i * (double)Step, Step });
                present.Invoke(grab, new object[] { 0f, feed.Landed });
                if (feed.Landed) motion.UpdatePose(Step);
                cushioned |= (bool)motion.GetType().GetProperty("IsPlaying", fields).GetValue(motion);
                commit.CommitPreparedFrame(feed.Landed ? (IPoseSource)motion : (IPoseSource)grab,
                    (Pose?)presentedRoot.GetValue(grab));
                if (finished && !(bool)motion.GetType().GetProperty("IsPlaying", fields).GetValue(motion)) break;
            }
            Assert.That(feed.Landed && finished && cushioned, Is.True);
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Pose visibleHips = new Pose(hips.localPosition, hips.localRotation);
            float visibleYaw = model.transform.eulerAngles.y;
            using var executor = new MotionCerebellum(commit, bridge, bridge, Vector3.forward, 0f);
            Assert.That(executor.BeginLocomotionStep(default, visibleYaw), Is.False);
            commit.CommitPreparedFrame();
            Assert.That(commit.Source, Is.SameAs(executor));
            Assert.That(Quaternion.Angle(visibleHips.rotation, hips.localRotation), Is.LessThan(.01f));
            Assert.That(Vector3.Distance(visibleHips.position, hips.localPosition), Is.LessThan(.0001f));
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(visibleYaw, provider.Facing)), Is.LessThan(.01f));
            Assert.That(provider.Current.YawDelta, Is.Zero);
        }
        finally
        {
            Object.DestroyImmediate(sample);
            motion.Dispose();
            ((IDisposable)grab).Dispose();
            Object.DestroyImmediate(model);
        }
        yield return new UnityEngine.TestTools.ExitPlayMode();
    }

    [Test]
    public void MasksOutFacialAndAccessoryChannels()
    {
        Assert.That(() => Fixture("LeftEye"), Throws.TypeOf<InvalidDataException>());
        Assert.That(() => Fixture("Hair"), Throws.TypeOf<InvalidDataException>());
        Assert.That(_profile.enableMotionMatching, Is.False);
    }

    [TestCase(24f)]
    [TestCase(-24f)]
    public void ReturningFromObservationDoesNotLatchSoleTilt(float observationYaw)
    {
        var prefab = Resources.Load<GameObject>("FuXuan_Official");
        var model = Object.Instantiate(prefab);
        var options = Object.Instantiate(Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile"));
        try
        {
            Animator animator = model.GetComponentInChildren<Animator>(true);
            var commit = model.AddComponent<BodyPoseCommit>();
            commit.Initialize(animator);
            var bridge = new ActionChunkBridge(animator,
                Resources.Load<FuXuanPet.Core.M1.CharacterRigProfile>("M1/CharacterRigProfile"), options);
            Assert.That(bridge.TryEnableConfigured(0f), Is.True);
            bridge.BindFrame(commit.Frame);
            var source = (MotionMatchingProvider)bridge.Source;
            Transform left = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform right = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            Vector3 leftSole = left.InverseTransformDirection(Vector3.up);
            Vector3 rightSole = right.InverseTransformDirection(Vector3.up);
            bridge.ResumeVisiblePose(0f);

            const float delta = 0.02f;
            Pose Advance()
            {
                source.Advance(delta);
                var root = new Pose(Vector3.zero, Quaternion.Euler(0f, 180f + source.Facing, 0f));
                bridge.AdvanceFootLocks(commit.Frame, root, delta);
                commit.CommitPreparedFrame(bridge, root);
                return root;
            }

            for (int i = 0; i < 25; i++) Advance();
            Assert.That(source.Submit(new LocomotionIntent(Vector3.zero, observationYaw, 0L)), Is.True);
            for (int i = 0; i < 63; i++) Advance();
            var control = new BodyControl();
            Assert.That(control.TryTakeControl(ControlAuthority.UserDirectCall), Is.True);
            source.ObserveControl(control.Current);
            Pose settledRoot = default;
            float doubleSupportTime = 0f;
            float maxPlantedTilt = 0f;
            for (int i = 0; i < 500; i++)
            {
                settledRoot = Advance();
                doubleSupportTime = source.Current.FootContact == 3 ? doubleSupportTime + delta : 0f;
                if (doubleSupportTime < options.footPinFade) continue;
                maxPlantedTilt = Mathf.Max(maxPlantedTilt,
                    Mathf.Max(Vector3.Angle(Vector3.up, left.TransformDirection(leftSole)),
                              Vector3.Angle(Vector3.up, right.TransformDirection(rightSole))));
            }

            Assert.That(source.Settled, Is.True, $"Facing {source.Facing:F2}, velocity {source.Velocity}");
            Assert.That(source.CurrentKind, Is.EqualTo(MotionKind.Idle));
            Assert.That(source.Current.FootContact, Is.EqualTo(3));
            Assert.That(maxPlantedTilt, Is.LessThanOrEqualTo(options.maxPlantedSoleTilt + 0.2f),
                "The supported pose should reject excessive roll or pitch from a turning transition");
            Quaternion pinnedLeft = left.rotation;
            Quaternion pinnedRight = right.rotation;
            options.pinSupportFeet = false;
            commit.CommitPreparedFrame(bridge, settledRoot);
            float rawLeft = Vector3.Angle(Vector3.up, left.TransformDirection(leftSole));
            float rawRight = Vector3.Angle(Vector3.up, right.TransformDirection(rightSole));
            Assert.That(Mathf.Max(rawLeft, rawRight), Is.LessThan(5f), "The matched idle should have both soles down");
            Assert.That(Quaternion.Angle(left.rotation, pinnedLeft), Is.LessThan(1f), "Left plant must release an old heading");
            Assert.That(Quaternion.Angle(right.rotation, pinnedRight), Is.LessThan(1f), "Right plant must release an old heading");
        }
        finally
        {
            Object.DestroyImmediate(model);
            Object.DestroyImmediate(options);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DesktopAssetSelectsConfiguredSource(bool enabled)
    {
        var asset = Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile");
        Assert.That(asset.enableMotionMatching, Is.True);
        var options = Object.Instantiate(asset);
        var prefab = Resources.Load<GameObject>("FuXuan_Official");
        var model = Object.Instantiate(prefab);
        try
        {
            options.enableMotionMatching = enabled;
            var bridge = new ActionChunkBridge(model.GetComponentInChildren<Animator>(),
                Resources.Load<FuXuanPet.Core.M1.CharacterRigProfile>("M1/CharacterRigProfile"), options);
            Assert.That(bridge.TryEnableConfigured(0), Is.EqualTo(enabled));
            Assert.That(bridge.Source is MotionMatchingProvider, Is.EqualTo(enabled));
        }
        finally { Object.DestroyImmediate(model); Object.DestroyImmediate(options); }
    }

    private static MotionDatabase Fixture(string bone = "Hips")
    {
        const int firstStop = 5;
        const int frames = 9;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(0x4432344d);
        writer.Write(1);
        writer.Write(60);
        writer.Write(frames);
        writer.Write(1);
        writer.Write(MotionDatabase.Dimensions);
        writer.Write((ushort)bone.Length);
        writer.Write(Encoding.ASCII.GetBytes(bone));
        for (int i = 0; i < MotionDatabase.Dimensions; i++) writer.Write(0f);
        for (int i = 0; i < MotionDatabase.Dimensions; i++) writer.Write(1f);
        for (int i = 0; i < frames; i++) writer.Write(i >= firstStop ? Mathf.Min(i + 1, frames - 1) : i);
        for (int i = 0; i < frames; i++) writer.Write(1 << Mathf.Min(i, firstStop));
        for (int i = 0; i < frames; i++) writer.Write((byte)(i == 0 || i >= firstStop + 2 ? 3 : 1));
        for (int i = 0; i < frames * MotionDatabase.Dimensions; i++) writer.Write(0f);
        for (int i = 0; i < frames; i++)
        {
            Quaternion q = Quaternion.Euler(i == 0 ? 0f : 28f, 0, 0);
            writer.Write(q.x);
            writer.Write(q.y);
            writer.Write(q.z);
            writer.Write(q.w);
        }
        for (int i = 0; i < frames * 6; i++) writer.Write(0f);
        for (int i = 0; i < frames; i++)
        {
            writer.Write(i);
            writer.Write(i + 1 < frames ? i + 1 : -1);
            writer.Write(-1);
            writer.Write(0);
            writer.Write((1 << (firstStop + 1)) - (1 << Mathf.Min(i, firstStop)));
        }
        return MotionDatabase.Load(stream.ToArray());
    }
}
