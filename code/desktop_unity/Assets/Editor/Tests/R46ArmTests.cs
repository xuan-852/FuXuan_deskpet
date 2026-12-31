using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public sealed class R46ArmTests
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly R45PoiseTests rig = new R45PoiseTests();
    static FieldInfo Field(string name) => typeof(PoseFrame).GetField(name, Private);
    PoseFrame frame;
    Vector3[] positions;
    Transform root;
    int tick;

    [SetUp]
    public void SetUp()
    {
        // Use the same source skeleton as the R45 comparison.
        rig.SetUp();
        frame = (PoseFrame)typeof(R45PoiseTests).GetField("frame", Private).GetValue(rig);
        positions = (Vector3[])Field("_positions").GetValue(frame);
        root = (Transform)Field("_root").GetValue(frame);
        tick = 0;
    }

    [TearDown] public void TearDown() => rig.TearDown();
    Vector3 At(H bone) => frame.WorldMatrix(bone).GetColumn(3);

    float Present(IPoseLayer layer, bool glance = false, bool soft = false, bool study = false)
    {
        var source = (Quaternion[])Field("_rotations").GetValue(frame);
        for (int i = 0; i < source.Length; i++) source[i] = Quaternion.identity;
        frame.HipsLocalPosition = positions[(int)H.Hips];
        Field("PoiseTick37").SetValue(frame, ++tick);
        Field("PoiseFree37").SetValue(frame, !glance);
        Field("PoiseGlance45").SetValue(frame, glance);
        Field("PoiseHandsFree37").SetValue(frame, !glance && !soft);
        Field("PoiseRest37").SetValue(frame, !glance && !soft);
        Field("PoiseRelease45").SetValue(frame, soft);
        if (study)
        {
            var field = Field("Study41");
            var intent = field.GetValue(frame);
            intent.GetType().GetField("Frame").SetValue(intent, tick);
            field.SetValue(frame, intent);
        }
        layer.GetType().GetMethod("Step", Private).Invoke(layer, new object[] { frame, tick, .05f });
        return (float)Field("PoiseWeight37").GetValue(frame);
    }

    void Settle(IPoseLayer layer)
    {
        for (int i = 0; i < 30; i++) Present(layer);
        Assert.That(Present(layer), Is.GreaterThan(.99f));
    }

    [TestCase(false, false, false)]
    [TestCase(false, true, false)]
    [TestCase(false, false, true)]
    [TestCase(true, false, false)]
    [TestCase(true, true, false)]
    [TestCase(true, false, true)]
    public void OnlyCurrentStudyBorrowsBothArmsWithoutClearingStance(bool next, bool glance, bool soft)
    {
        IPoseLayer layer = next ? (IPoseLayer)new R46Poise() : new R45Poise();
        Settle(layer);
        var hip = frame.HipsLocalPosition;
        var left = At(H.LeftFoot);
        var right = At(H.RightFoot);
        float weight = Present(layer, glance, soft, study: true);
        Assert.That(weight, Is.GreaterThan(.9f));
        if (!soft) Assert.That(Vector3.Distance(hip, frame.HipsLocalPosition), Is.LessThan(.0001f));
        Assert.That(Vector3.Distance(left, At(H.LeftFoot)), Is.LessThan(.0006f));
        Assert.That(Vector3.Distance(right, At(H.RightFoot)), Is.LessThan(.0006f));
        foreach (var bone in new[] { H.LeftUpperArm, H.LeftLowerArm, H.LeftHand,
                                     H.RightUpperArm, H.RightLowerArm, H.RightHand })
            Assert.AreEqual(Quaternion.identity, frame.GetRotation(bone), bone.ToString());

        // The same study stamp is now stale, so both sleeves can settle again.
        Present(layer);
        Assert.AreNotEqual(Quaternion.identity, frame.GetRotation(H.LeftLowerArm));
        Assert.AreNotEqual(Quaternion.identity, frame.GetRotation(H.RightLowerArm));
    }

    [TestCase(0f, 1f)]
    [TestCase(-80f, .8f)]
    [TestCase(85f, 1.35f)]
    public void LoadedShoulderAndElbowSettleWithTheWristWithoutMovingTheFeet(float yaw, float scale)
    {
        root.rotation = Quaternion.AngleAxis(yaw, Vector3.up);
        root.localScale = Vector3.one * scale;
        var bones = (Transform[])Field("_bones").GetValue(frame);
        var collar = new GameObject("collar").transform;
        collar.SetParent(bones[(int)H.Chest], false);
        bones[(int)H.LeftUpperArm].SetParent(collar, false);
        bones[(int)H.LeftShoulder] = collar;
        positions[(int)H.LeftShoulder] = new Vector3(.02f, .06f, 0);
        positions[(int)H.LeftUpperArm] -= positions[(int)H.LeftShoulder];
        positions[(int)H.LeftLowerArm] = new Vector3(.108f, -.125f, -.081f);
        positions[(int)H.LeftHand] = new Vector3(0, -.167f, 0);
        positions[(int)H.LeftMiddleProximal] = new Vector3(0, -.053f, .023f);
        var left = At(H.LeftFoot);
        var right = At(H.RightFoot);
        float Elbow() => Vector3.Angle(At(H.LeftLowerArm) - At(H.LeftUpperArm), Vector3.down);
        float before = Elbow();
        Settle(new R46Poise());
        Assert.AreNotEqual(Quaternion.identity, frame.GetRotation(H.LeftShoulder));
        Assert.That(Elbow(), Is.LessThan(before - 8f));
        var forearm = At(H.LeftHand) - At(H.LeftLowerArm);
        var palm = At(H.LeftMiddleProximal) - At(H.LeftHand);
        Assert.That(Vector3.Angle(palm, forearm), Is.LessThan(16f));
        Assert.That(Vector3.Distance(left, At(H.LeftFoot)), Is.LessThan(.0006f * scale));
        Assert.That(Vector3.Distance(right, At(H.RightFoot)), Is.LessThan(.0006f * scale));
        Assert.IsFalse(frame.HasRootPose);
    }

    [TestCase(1f)]
    [TestCase(-1f)]
    public void WeightFollowsContactAndCameraYawDoesNotChooseAnArm(float side)
    {
        frame.LeftFootContact = .8f + side * .10f;
        frame.RightFootContact = .8f - side * .10f;
        Settle(new R46Poise());
        var wrist = At(H.LeftHand);
        var other = At(H.RightHand);
        Assert.That(At(H.Hips).x * side, Is.GreaterThan(.01f));
        root.rotation = Quaternion.AngleAxis(81f, Vector3.up);
        Settle(new R46Poise());
        Assert.That(Vector3.Distance(wrist, root.InverseTransformPoint(At(H.LeftHand))), Is.LessThan(.001f));
        Assert.That(Vector3.Distance(other, root.InverseTransformPoint(At(H.RightHand))), Is.LessThan(.001f));
    }

    [Test]
    public void AuthoredRaisedHandKeepsItsLocalJoints()
    {
        positions[(int)H.LeftHand] = new Vector3(0, .105f, -.12f);
        Settle(new R46Poise());
        foreach (var bone in new[] { H.LeftUpperArm, H.LeftLowerArm, H.LeftHand })
            Assert.AreEqual(Quaternion.identity, frame.GetRotation(bone));
        Assert.AreNotEqual(Quaternion.identity, frame.GetRotation(H.RightLowerArm));
    }
}
