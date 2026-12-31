using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public sealed class R45PoiseTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly MethodInfo Step = typeof(R45Poise).GetMethod("Step", Private);
    static FieldInfo Field(string name) => typeof(PoseFrame).GetField(name, Private);
    GameObject root;
    PoseFrame frame;
    R45Poise layer;
    Quaternion[] rotations;
    Vector3[] positions;
    int tick;

    [SetUp]
    public void SetUp()
    {
        root = new GameObject("R45 stationary view");
        frame = new PoseFrame();
        layer = new R45Poise();
        tick = 0;
        Field("_root").SetValue(frame, root.transform);
        var bones = (Transform[])Field("_bones").GetValue(frame);
        rotations = (Quaternion[])Field("_rotations").GetValue(frame);
        positions = (Vector3[])Field("_positions").GetValue(frame);
        void Add(H bone, H parent, float x, float y, float z)
        {
            var t = new GameObject(bone.ToString()).transform;
            t.SetParent(parent == H.LastBone ? root.transform : bones[(int)parent], false);
            bones[(int)bone] = t;
            positions[(int)bone] = t.localPosition = new Vector3(x,y,z);
        }
        Add(H.Hips, H.LastBone, 0, .8f, 0);
        Add(H.Spine, H.Hips, 0, .06f, 0);
        Add(H.Chest, H.Spine, 0, .08f, -.02f);
        Add(H.Neck, H.Chest, 0, .09f, 0);
        Add(H.Head, H.Neck, 0, .07f, 0);
        foreach (int sign in new[] { 1, -1 })
        {
            bool left = sign > 0;
            var thigh = left ? H.LeftUpperLeg : H.RightUpperLeg;
            var shin = left ? H.LeftLowerLeg : H.RightLowerLeg;
            var arm = left ? H.LeftUpperArm : H.RightUpperArm;
            var forearm = left ? H.LeftLowerArm : H.RightLowerArm;
            var wrist = left ? H.LeftHand : H.RightHand;
            Add(thigh, H.Hips, sign * .066f, -.08f, 0);
            Add(shin, thigh, sign * .012f, -.34f, -.022f);
            Add(left ? H.LeftFoot : H.RightFoot, shin, sign * .012f, -.36f, .054f);
            Add(arm, H.Chest, sign * .09f, .09f, 0);
            Add(forearm, arm, sign * .07f, -.16f, 0);
            Add(wrist, forearm, 0, -.15f, -.105f);
            Add(left ? H.LeftMiddleProximal : H.RightMiddleProximal, wrist, 0, -.055f, -.01f);
        }
        Source();
    }

    [TearDown]
    public void TearDown() => UnityEngine.Object.DestroyImmediate(root);

    Vector3 At(H bone) => frame.WorldMatrix(bone).GetColumn(3);

    void Source()
    {
        for (int i = 0; i < rotations.Length; i++) rotations[i] = Quaternion.identity;
        frame.HipsLocalPosition = positions[(int)H.Hips];
    }

    float Present(bool free = true, bool glance = false, bool stale = false, bool hands = true, bool soft = false)
    {
        Source();
        tick++;
        Field("PoiseTick37").SetValue(frame, stale ? tick - 1 : tick);
        Field("PoiseFree37").SetValue(frame, free);
        Field("PoiseRest37").SetValue(frame, free && hands);
        Field("PoiseHandsFree37").SetValue(frame, free && hands);
        Field("PoiseGlance45").SetValue(frame, glance);
        Field("PoiseRelease45").SetValue(frame, soft);
        Step.Invoke(layer, new object[] { frame, tick, .05f });
        return (float)Field("PoiseWeight37").GetValue(frame);
    }

    void Settle()
    {
        for (int i = 0; i < 48; i++) Present();
        Assert.That(Present(), Is.GreaterThan(.99f));
    }

    [Test]
    public void DailyCanReplaceJustThePoisePort()
    {
        var yaml = File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "Profiles", "daily.yaml"));
        using var graph = FxRuntime.Compile(yaml.Replace("pose.poise37", "pose.poise45"), true);
        var port = new FxPort<Func<IPoseLayer>>("pose/extra/poise");
        Assert.AreEqual("pose.poise45", graph.Provider(port));
        using var isolated = new FxGraph(graph.Units.Where(u => u.Id == "pose.poise45"));
        isolated.Run(FxDomain.Startup, null);
        Assert.IsInstanceOf<R45Poise>(isolated.Read(port)());
    }

    [TestCase(0f, 1f)]
    [TestCase(-85f, .8f)]
    [TestCase(85f, 1.4f)]
    [TestCase(33f, 1.05f)]
    public void StationaryGlanceKeepsBothAnklesAndLowSeparateSleeves(float yaw, float scale)
    {
        root.transform.localScale = Vector3.one * scale;
        root.transform.rotation = Quaternion.AngleAxis(yaw, Vector3.up);
        var left = At(H.LeftFoot);
        var right = At(H.RightFoot);
        var hip = At(H.Hips);
        Settle();
        var loaded = At(H.Hips);
        Assert.That((loaded - hip).magnitude, Is.GreaterThan(.02f * scale));
        var wrist = At(H.LeftHand);
        for (int i = 0; i < 30; i++)
        {
            // Native gaze owns the eyes and head, then context attention, then quiet.
            Assert.That(Present(free: i >= 9, glance: i < 18), Is.GreaterThan(.99f));
            Assert.That(Vector3.Distance(At(H.Hips), loaded), Is.LessThan(.0001f));
            Assert.That(Vector3.Distance(At(H.LeftFoot), left), Is.LessThan(.0006f));
            Assert.That(Vector3.Distance(At(H.RightFoot), right), Is.LessThan(.0006f));
            Assert.That(At(H.LeftUpperArm).y - At(H.LeftHand).y, Is.GreaterThan(.25f * scale));
            Assert.That(At(H.RightUpperArm).y - At(H.RightHand).y, Is.GreaterThan(.25f * scale));
            Assert.That(Mathf.Abs(At(H.LeftHand).x - At(H.RightHand).x), Is.GreaterThan(.035f * scale));
            Assert.That(Vector3.Distance(At(H.LeftHand), wrist), Is.LessThan(.001f * scale));
            Assert.IsFalse(frame.HasRootPose);
            Assert.AreEqual(Quaternion.identity, frame.GetRotation(H.LeftMiddleProximal));
        }
    }

    [Test]
    public void AGlanceCannotAcquireOrReviveAnExpiredStance()
    {
        Assert.That(Present(false, true), Is.Zero);
        Settle();
        Assert.That(Present(false, true, stale: true), Is.Zero);
        Assert.That(Present(false, true), Is.Zero);
        Settle();
        tick++;
        Assert.That(Present(false, true), Is.Zero);
        Settle();
        Assert.That(Present(false), Is.Zero);
        Assert.That(Present(false, true), Is.Zero);
        Assert.That(Present(), Is.LessThan(.05f));
    }

    [Test]
    public void ASoftIntentReleasesBothSleevesWithWeightWithoutStartingANewPose()
    {
        Assert.That(Present(hands: false, soft: true), Is.Zero);
        Settle();
        var left = At(H.LeftHand);
        var right = At(H.RightHand);
        float last = 1;
        for (int i = 0; i < 20; i++)
        {
            float w = Present(hands: false, soft: true);
            Assert.That(w, Is.LessThanOrEqualTo(last));
            if (i == 0)
            {
                Assert.That(w, Is.GreaterThan(.9f));
                Assert.That(Vector3.Distance(left, At(H.LeftHand)), Is.LessThan(.01f));
                Assert.That(Vector3.Distance(right, At(H.RightHand)), Is.LessThan(.01f));
            }
            last = w;
        }
        Assert.That(last, Is.Zero);
        Assert.AreEqual(Quaternion.identity, frame.GetRotation(H.LeftLowerArm));
        Assert.AreEqual(Quaternion.identity, frame.GetRotation(H.RightLowerArm));
    }

    [Test]
    public void AHandoffDuringSoftReleaseCannotBeUndoneByAnotherPendingIntent()
    {
        Settle();
        Present(hands: false, soft: true);
        Assert.That(Present(hands: false), Is.GreaterThan(0));
        Assert.That(Present(hands: false, soft: true), Is.GreaterThan(0));
        Assert.AreEqual(Quaternion.identity, frame.GetRotation(H.LeftLowerArm));
        Assert.AreEqual(Quaternion.identity, frame.GetRotation(H.RightLowerArm));
        Assert.That(Present(free: false, hands: false, soft: true), Is.Zero);
    }

    [Test]
    public void AnArmTaskOrSupportTransferTakesPriority()
    {
        Settle();
        Assert.That(Present(hands: false), Is.GreaterThan(.9f));
        foreach (var bone in new[] { H.LeftUpperArm, H.LeftLowerArm, H.LeftHand,
                                     H.RightUpperArm, H.RightLowerArm, H.RightHand })
            Assert.AreEqual(Quaternion.identity, frame.GetRotation(bone));
        Settle();
        frame.LeftFootContact = 1;
        Assert.That(Present(false, true), Is.Zero);
        frame.RightFootContact = 1;
        Settle();
        frame.SetHandSupport(true, new PoseFrame.HandSupport(Vector3.zero, Vector3.zero, Vector3.up, 1));
        Assert.That(Present(false, true), Is.Zero);
    }
}
