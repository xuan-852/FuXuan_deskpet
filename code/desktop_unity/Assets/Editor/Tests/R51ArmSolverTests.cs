using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public sealed class R51ArmSolverTests
{
    const float Dt = 1f / 60f;
    const H Upper = H.LeftUpperArm, Fore = H.LeftLowerArm;
    const H Hand = H.LeftHand, Finger = H.LeftMiddleProximal;
    readonly R45PoiseTests rig = new R45PoiseTests();
    R51ArmSolver solver;
    PoseFrame frame;
    Transform root;

    static T Read<T>(object obj, string name) =>
        (T)obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(obj);

    [SetUp]
    public void SetUp()
    {
        // Same two-sided skeleton used for the poise and sleeve tests.
        // Only the middle finger is bound, as on a partial hand rig.
        rig.SetUp();
        frame = Read<PoseFrame>(rig, "frame");
        root = Read<Transform>(frame, "_root");
        solver = new R51ArmSolver();
    }

    [TearDown] public void TearDown() => rig.TearDown();

    static Quaternion Turn(float degrees) => Quaternion.AngleAxis(degrees, Vector3.right);
    Vector3 At(H bone) => frame.WorldMatrix(bone).GetColumn(3);
    float Angle(H bone) => Quaternion.Angle(Quaternion.identity, frame.GetRotation(bone));

    void Request(float upper, float fore = 0, float wrist = 0, float finger = 0)
    {
        frame.SetRotation(Upper, Turn(upper));
        frame.SetRotation(Fore, Turn(fore));
        frame.SetRotation(Hand, Turn(wrist));
        frame.SetRotation(Finger, Turn(finger));
    }

    [TestCase(30, .6f)]
    [TestCase(60, 1f)]
    [TestCase(120, 1.4f)]
    public void AbruptRaiseAndReleaseRespectReachAndConverge(int fps, float scale)
    {
        root.localScale = Vector3.one * scale;
        float dt = 1f / fps;
        float reach = Vector3.Distance(At(Upper), At(Fore)) + Vector3.Distance(At(Fore), At(Hand));
        var foot = At(H.LeftFoot);
        var hips = At(H.Hips);
        solver.Observe(frame);
        foreach (int direction in new[] { 1, 0 })
        {
            int count = 0;
            do
            {
                var oldHand = At(Hand);
                var oldElbow = At(Fore);
                var oldWrist = frame.GetRotation(Hand);
                var oldFinger = frame.GetRotation(Finger);
                Request(78 * direction, 102 * direction, 85 * direction, 65 * direction);
                solver.Apply(frame, dt);
                if (count == 0) Assert.IsTrue(solver.Following);
                Assert.Less(Vector3.Distance(oldHand, At(Hand)), 7.1f * dt * reach);
                Assert.Less(Vector3.Distance(oldElbow, At(Fore)), 6.2f * dt * reach);
                Assert.Less(Quaternion.Angle(oldWrist, frame.GetRotation(Hand)), 541 * dt);
                Assert.Less(Quaternion.Angle(oldFinger, frame.GetRotation(Finger)), 681 * dt);
                Assert.AreEqual(foot, At(H.LeftFoot));
                Assert.AreEqual(hips, At(H.Hips));
                Assert.AreEqual(Quaternion.identity, frame.GetRotation(H.Head));
                Assert.AreEqual(Quaternion.identity, frame.GetRotation(H.RightHand));
                Assert.IsFalse(frame.HasRootPose);
                solver.Observe(frame);
                count++;
            } while (solver.Following && count < fps);
            Assert.That(count * dt, Is.InRange(.28f, .54f));
            Assert.AreEqual(Turn(78 * direction), frame.GetRotation(Upper));
            Assert.AreEqual(Turn(102 * direction), frame.GetRotation(Fore));
            Assert.AreEqual(Turn(85 * direction), frame.GetRotation(Hand));
            Assert.AreEqual(Turn(65 * direction), frame.GetRotation(Finger));
        }
    }

    [Test]
    public void ReleasingGripAtThirtyFpsKeepsTheExactCruiseStep()
    {
        const float dt = 1f / 30;
        Request(0, finger: 65);
        solver.Observe(frame);
        solver.Apply(frame, dt);
        solver.Observe(frame);
        for (int i = 0; i < 2; ++i)
        {
            Request(0);
            solver.Apply(frame, dt);
            solver.Observe(frame);
        }
        // 35.533 degrees remain. Normalized lerp at t = .638 would move
        // 22.703 degrees instead of the 22.667 degree cruise step.
        var before = frame.GetRotation(Finger);
        Request(0);
        solver.Apply(frame, dt);
        Assert.That(Quaternion.Angle(before, frame.GetRotation(Finger)), Is.EqualTo(680 * dt).Within(.002f));
    }

    [Test]
    public void OrdinarySamplesAndStageTurnsPassThroughUnchanged()
    {
        solver.Observe(frame);
        for (int i = 1; i <= 12; ++i)
        {
            frame.SetRootPose(Vector3.left * i, Quaternion.Euler(0, i * 17, 0));
            Request(3 * i, 4 * i, 5 * i, 6 * i);
            solver.Apply(frame, 1f / 120);
            Assert.IsFalse(solver.Following);
            Assert.AreEqual(Turn(3 * i), frame.GetRotation(Upper));
            Assert.AreEqual(Turn(4 * i), frame.GetRotation(Fore));
            Assert.AreEqual(Turn(5 * i), frame.GetRotation(Hand));
            Assert.AreEqual(Turn(6 * i), frame.GetRotation(Finger));
            Assert.AreEqual(Vector3.left * i, frame.RootWorldPosition);
            Assert.AreEqual(Quaternion.Euler(0, i * 17, 0), frame.RootWorldRotation);
            solver.Observe(frame);
        }
    }

    [Test]
    public void ReversalStartsAtTheObservedPoseAndImmediatelyReleasesTheOldTarget()
    {
        solver.Observe(frame);
        Request(110);
        solver.Apply(frame, Dt);
        Assert.Less(Angle(Upper), 5f);
        // A later safety correction won this frame. It is the only valid seed.
        Request(30);
        solver.Observe(frame);
        Request(-60);
        solver.Apply(frame, Dt);
        Assert.That(Angle(Upper), Is.InRange(25f, 29.99f));
        solver.Observe(frame);
        for (int i = 0; i < 45; ++i)
        {
            Request(-60);
            solver.Apply(frame, Dt);
            solver.Observe(frame);
        }
        Assert.IsFalse(solver.Following);
        Assert.AreEqual(Turn(-60), frame.GetRotation(Upper));
    }

    [Test]
    public void AlignedVelocityAcceleratesTheNextReachOnlyOnThatSide()
    {
        solver.Observe(frame);
        Request(4);
        solver.Apply(frame, Dt);
        solver.Observe(frame);
        Request(90);
        frame.SetRotation(H.RightUpperArm, Turn(86));
        solver.Apply(frame, Dt);
        Assert.That(Angle(Upper) - 4, Is.GreaterThan(Angle(H.RightUpperArm) + 2));
        Assert.Greater(Angle(H.RightUpperArm), 0);
    }

    [Test]
    public void AGripChangeDoesNotDelaySupportedContact()
    {
        solver.Observe(frame);
        var support = new PoseFrame.HandSupport(At(Hand), At(Finger), Vector3.up, 1);
        frame.SetHandSupport(true, support);
        Request(9, 3, 8, 70);
        frame.SetRotation(H.RightUpperArm, Turn(9));
        solver.Apply(frame, Dt);
        Assert.AreEqual(Turn(9), frame.GetRotation(Upper));
        Assert.AreEqual(Turn(3), frame.GetRotation(Fore));
        Assert.AreEqual(Turn(8), frame.GetRotation(Hand));
        Assert.That(Angle(Finger), Is.InRange(.1f, 20f));
        Assert.Less(Angle(H.RightUpperArm), 8);
        Assert.AreEqual(support, frame.LeftHandSupport);
    }

    [TestCase(0f)]
    [TestCase(-.01f)]
    [TestCase(.3f)]
    [TestCase(float.NaN)]
    public void InvalidClockDropsHistory(float dt)
    {
        solver.Observe(frame);
        Request(105);
        solver.Apply(frame, dt);
        Assert.IsFalse(solver.Following);
        Assert.AreEqual(Turn(105), frame.GetRotation(Upper));
        Request(-55);
        solver.Apply(frame, Dt);
        Assert.AreEqual(Turn(-55), frame.GetRotation(Upper));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ResetOrMissingCommitCannotReplayOldMotion(bool reset)
    {
        solver.Observe(frame);
        Request(100);
        solver.Apply(frame, Dt);
        Assert.IsTrue(solver.Following);
        if (reset) solver.Reset();
        Request(-87);
        solver.Apply(frame, Dt);
        Assert.IsFalse(solver.Following);
        Assert.AreEqual(Turn(-87), frame.GetRotation(Upper));
    }
}
