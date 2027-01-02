using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public class R52ContinuityTests
{
    [Test]
    public void ADelayedHandCanNeverPushTheExhibit()
    {
        var wheel = new R41Swivel(Vector3.up * .38f);
        var hit = Vector3.forward * .2f;
        void Touch(float dx) => wheel.Advance(.02f,2,1,hit+Vector3.right*dx,hit,Vector3.zero,Vector3.right,true);
        Touch(0); Touch(.012f);
        Assert.IsTrue(wheel.Contact);
        Assert.Greater(wheel.Push.sqrMagnitude,0);
        float a = wheel.Angles.y, v = wheel.Spin.y;
        Assert.IsTrue(ExhibitClock52.Coast(wheel,.09f));
        Assert.Greater(wheel.Angles.y,a);
        Assert.Less(wheel.Spin.y,v);
        Assert.IsFalse(wheel.Contact);
        Assert.AreEqual(-1,wheel.Handle);
        Assert.Zero(wheel.Sweep);
        Touch(.019f);
        Assert.AreEqual(Vector3.zero,wheel.Push);
    }

    [TestCase(-.01f)]
    [TestCase(0)]
    [TestCase(2)]
    [TestCase(float.NaN)]
    public void PauseDoesNotReplayElapsedTime(float gap)
    {
        var wheel = new R41Swivel(Vector3.up);
        Assert.IsFalse(ExhibitClock52.Coast(wheel,gap));
        Assert.AreEqual(Vector3.zero,wheel.Angles);
    }

    [Test]
    public void SameTimeSamePassiveSpinAcrossRates()
    {
        var a = new R41Swivel(Vector3.up);
        var b = new R41Swivel(Vector3.up);
        for (int i=0;i<30;i++) ExhibitClock52.Coast(a,1f/30);
        for (int i=0;i<120;i++) ExhibitClock52.Coast(b,1f/120);
        Assert.AreEqual(a.Angles.y,b.Angles.y,.001f);
    }

    [TestCase(.052f)]
    [TestCase(.12f)]
    public void OneLateFrameDoesNotSpendAWholeRelease(float dt)
    {
        var rig = new R45PoiseTests();
        rig.SetUp();
        try
        {
            var f = (PoseFrame)typeof(R45PoiseTests).GetField("frame",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(rig);
            var solver = new R52ArmSolver();
            const H upper = H.RightUpperArm;
            Quaternion start = Quaternion.AngleAxis(75,Vector3.right);
            f.SetRotation(upper,start);
            solver.Observe(f);
            f.SetRotation(upper,Quaternion.identity);
            solver.Apply(f,dt);
            float travel = Quaternion.Angle(start,f.GetRotation(upper));
            Assert.That(travel,Is.InRange(.001f,350f/30+.01f));
            solver.Observe(f);
            for (int i=0;i<60;i++)
            {
                f.SetRotation(upper,Quaternion.identity);
                solver.Apply(f,1f/60);
                solver.Observe(f);
            }
            Assert.Less(Quaternion.Angle(Quaternion.identity,f.GetRotation(upper)),.1f);
            solver.Reset();
            f.SetRotation(upper,start);
            solver.Apply(f,1f/60);
            Assert.Less(Quaternion.Angle(start,f.GetRotation(upper)),.1f);
        }
        finally { rig.TearDown(); }
    }

    [Test]
    public void RemovingATwistCannotMoveBothHandsInOneStep()
    {
        var rig = new R45PoiseTests();
        rig.SetUp();
        try
        {
            var f = (PoseFrame)typeof(R45PoiseTests).GetField("frame", BindingFlags.Instance |
                BindingFlags.NonPublic).GetValue(rig);
            var driver = new R52ArmSolver();
            f.SetRotation(H.Spine, Quaternion.AngleAxis(7, Vector3.up));
            f.SetRotation(H.Chest, Quaternion.AngleAxis(12, Vector3.up));
            driver.Observe(f);
            Quaternion untouched = Quaternion.AngleAxis(35, Vector3.right);
            for (int i = 0; i < 15; ++i)
            {
                f.SetRotation(H.Spine, Quaternion.identity);
                f.SetRotation(H.Chest, Quaternion.identity);
                f.SetRotation(H.Hips, untouched);
                f.SetRotation(H.Head, untouched);
                driver.Apply(f, .025f);
                if (i == 0)
                    Assert.AreEqual(16.375f, Quaternion.Angle(Quaternion.identity,
                        f.GetRotation(H.Spine) * f.GetRotation(H.Chest)), .02f);
                Assert.AreEqual(untouched, f.GetRotation(H.Hips));
                Assert.AreEqual(untouched, f.GetRotation(H.Head));
                driver.Observe(f);
            }
            Assert.IsFalse(driver.Following);
            Assert.AreEqual(Quaternion.identity, f.GetRotation(H.Chest));
        }
        finally { rig.TearDown(); }
    }

    [Test]
    public void OnlyVisibleSameDisplayActorMayKeepItsWindow()
    {
        Assert.IsTrue(Presentation52.Reuse(true,true,true,true,false,false));
        for (int i=0;i<6;i++)
            Assert.IsFalse(Presentation52.Reuse(i!=0,i!=1,i!=2,i!=3,i==4,i==5));
    }

#if FX_NEXT
    [TestCase("nextflow", PoseSourceId.Locomotion, true, false, true)]
    [TestCase("nextflow", PoseSourceId.Locomotion, true, true, true)]
    [TestCase("nextflow", PoseSourceId.Locomotion, false, false, false)]
    [TestCase("nextflow", PoseSourceId.Physical, true, false, false)]
    [TestCase("next", PoseSourceId.Locomotion, true, false, false)]
    public void HandoffNeedsPermissionAndCannotManufactureAMotorSample(
        string profile, PoseSourceId source, bool permitted, bool seed, bool carry)
    {
        const BindingFlags local = BindingFlags.Instance | BindingFlags.NonPublic;
        using var graph = FxRuntime.Compile(FxProfile.Read(Path.Combine(Application.streamingAssetsPath,
            "Profiles"), profile), true);
        var host = new GameObject("R52 handoff");
        host.SetActive(false);
        try
        {
            graph.Run(FxDomain.Startup, host);
            var model = Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"), host.transform);
            var body = model.AddComponent<BodyPoseCommit>();
            body.Initialize(model.GetComponentInChildren<Animator>(true));
            typeof(BodyPoseCommit).GetMethod("BindPoseGraph", local).Invoke(body, new object[] { graph });
            var coordinator = typeof(BodyPoseCommit).GetField("_coordinator", local).GetValue(body);
            var type = coordinator.GetType();
            using var motor = new MotionCerebellum(body, null, null, Vector3.forward, 0);
            typeof(MotionCerebellum).GetProperty("ActivePoseSourceId").SetValue(motor, source);
            System.Func<bool, long?> gate = isSeed =>
            {
                Assert.AreEqual(seed, isSeed);
                return permitted ? 12L : (long?)null;
            };
            type.GetMethod("Resolve", local).Invoke(coordinator, new object[] { body.Frame, motor, seed, gate });
            Assert.AreEqual(carry, type.GetField("measuring", local).GetValue(coordinator));
            Assert.AreEqual(-1, typeof(PoseFrame).GetField("MotionTick51", local).GetValue(body.Frame));
            type.GetMethod("Committed", local).Invoke(coordinator, new object[] { body.Frame });
            Assert.AreEqual(carry ? Time.frameCount : -1, type.GetField("observedAt", local).GetValue(coordinator));
        }
        finally { Object.DestroyImmediate(host); }
    }

    [TestCase("nextflow","body.coordinator52",true)]
    [TestCase("next","body.coordinator51",false)]
    public void IndependentProfileKeepsSingleSubmitter(string profile, string coordinator, bool retained)
    {
        string yaml = FxProfile.Read(Path.Combine(Application.streamingAssetsPath,"Profiles"),profile);
        using var g = FxRuntime.Compile(yaml,true);
        Assert.AreEqual(coordinator, g.Provider(FxBody51.Coordinator));
        Assert.AreEqual("body.commit51",g.Provider(FxRuntime.Pose));
        Assert.AreEqual("motion.flow51",g.Provider(FxRuntime.Worker));
        var host = new GameObject("R52 inactive host");
        host.SetActive(false);
        try
        {
            g.Run(FxDomain.Startup, host);
            Assert.AreEqual(retained,Presentation52.Enabled(g));
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }
#endif
}
