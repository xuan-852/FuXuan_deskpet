using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public sealed class R38QuietPoiseTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly MethodInfo Compose = typeof(R38QuietPoise).GetMethod("Compose",Private);
    static readonly FieldInfo Hands = typeof(PoseFrame).GetField("PoiseHandsFree37",Private);
    static readonly FieldInfo Weight = typeof(PoseFrame).GetField("PoiseWeight37",Private);
    GameObject root;
    R38QuietPoise layer;
    PoseFrame frame;
    Transform[] bones;
    Vector3[] positions;
    Quaternion[] rotations;

    [SetUp]
    public void SetUp()
    {
        root = new GameObject("R38 folding fixture");
        frame = new PoseFrame();
        layer = new R38QuietPoise();
        object Read(string name) => typeof(PoseFrame).GetField(name,Private).GetValue(frame);
        typeof(PoseFrame).GetField("_root",Private).SetValue(frame,root.transform);
        bones = (Transform[])Read("_bones");
        positions = (Vector3[])Read("_positions");
        rotations = (Quaternion[])Read("_rotations");
        Bone(H.Hips,H.LastBone,0,.77f,0);
        Bone(H.Chest,H.Hips,0,.16f,0);
        Bone(H.Neck,H.Chest,0,.14f,0);
        Bone(H.Head,H.Neck,0,.06f,0);
        foreach (int sign in new[]{1,-1})
        {
            bool left = sign > 0;
            var leg = left ? H.LeftUpperLeg : H.RightUpperLeg;
            var upper = left ? H.LeftUpperArm : H.RightUpperArm;
            var elbow = left ? H.LeftLowerArm : H.RightLowerArm;
            var wrist = left ? H.LeftHand : H.RightHand;
            Bone(leg,H.Hips,sign*.07f,-.08f,0);
            Bone(left ? H.LeftFoot : H.RightFoot,leg,sign*.03f,-.65f,0);
            Bone(upper,H.Chest,sign*.11f,.07f,0);
            Bone(elbow,upper,sign*.046f,-.182f,-.01f);
            Bone(wrist,elbow,sign*.016f,-.176f,-.06f);
            Bone(left ? H.LeftIndexProximal : H.RightIndexProximal,wrist,0,-.061f,-.02f);
            Bone(left ? H.LeftMiddleProximal : H.RightMiddleProximal,wrist,0,-.064f,0);
            Bone(left ? H.LeftLittleProximal : H.RightLittleProximal,wrist,0,-.055f,.02f);
        }
        frame.HipsLocalPosition = positions[(int)H.Hips];
    }

    [TearDown]
    public void TearDown() => UnityEngine.Object.DestroyImmediate(root);

    void Bone(H bone, H parent, float x, float y, float z)
    {
        var t = new GameObject(bone.ToString()).transform;
        t.SetParent(parent == H.LastBone ? root.transform : bones[(int)parent],false);
        bones[(int)bone] = t;
        positions[(int)bone] = t.localPosition = new Vector3(x,y,z);
    }

    Vector3 Local(H bone) => root.transform.InverseTransformPoint(frame.WorldMatrix(bone).GetColumn(3));

    // Feed the accepted displacement directly. R37PoiseTests covers the
    // upstream two-foot solver, including stale authority and sliding bounds.
    void Step(int side, float weight = 1, bool free = true)
    {
        for (int i=0;i<rotations.Length;i++) rotations[i] = Quaternion.identity;
        Weight.SetValue(frame,weight);
        Hands.SetValue(frame,free);
        var before = root.transform.TransformPoint(frame.HipsLocalPosition-Vector3.right*(side*.035f));
        Compose.Invoke(layer,new object[]{frame,before,.06f});
    }

    [Test]
    public void SwapsOnlyThePoiseProvider()
    {
        var yaml = File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"Profiles","daily.yaml"));
        using var graph = FxRuntime.Compile(yaml.Replace("pose.poise37","pose.poise38"),true);
        var port = new FxPort<Func<IPoseLayer>>("pose/extra/poise");
        Assert.AreEqual("pose.poise38",graph.Provider(port));
        using var isolated = new FxGraph(graph.Units.Where(u => u.Id == "pose.poise38"));
        isolated.Run(FxDomain.Startup,null);
        Assert.IsInstanceOf<R38QuietPoise>(isolated.Read(port)());
    }

    [TestCase(1,0f,1f)]
    [TestCase(-1,-70f,.8f)]
    [TestCase(1,35f,1.4f)]
    public void RestsLowWithSeparateWristsAndNoRepeatingHandAction(int side, float yaw, float scale)
    {
        root.transform.rotation = Quaternion.AngleAxis(yaw,Vector3.up);
        root.transform.localScale = Vector3.one*scale;
        Step(side,0);
        var feet = new[]{Local(H.LeftFoot),Local(H.RightFoot)};
        Step(side);
        var lower = Local(side > 0 ? H.LeftHand : H.RightHand);
        var upper = Local(side > 0 ? H.RightHand : H.LeftHand);
        Assert.That(lower.x*side,Is.InRange(.03f,.065f));
        Assert.That(upper.x*side,Is.InRange(-.04f,-.012f));
        Assert.That(upper.y-lower.y,Is.InRange(.02f,.05f));
        Assert.That(lower.y,Is.InRange(.72f,.79f));
        Assert.That(lower.z,Is.LessThan(-.11f));
        Assert.That(lower.z-upper.z,Is.GreaterThan(.028f));
        for (int i=0;i<80;i++) Step(side);
        Assert.That((Local(side > 0 ? H.LeftHand : H.RightHand)-lower).magnitude,Is.LessThan(.0001f));
        Assert.That((Local(side > 0 ? H.RightHand : H.LeftHand)-upper).magnitude,Is.LessThan(.0001f));
        Assert.AreEqual(feet[0],Local(H.LeftFoot));
        Assert.AreEqual(feet[1],Local(H.RightFoot));
        Assert.IsFalse(frame.HasRootPose);
    }

    [Test]
    public void RelinquishesBothArmsOnLossOfPermissionSupportOrPlant()
    {
        Step(1);
        Assert.That(Quaternion.Angle(Quaternion.identity,frame.GetRotation(H.LeftLowerArm)),Is.GreaterThan(10f));
        void NoWrites()
        {
            foreach (var q in rotations) Assert.AreEqual(Quaternion.identity,q);
        }
        Step(1,1,false);
        NoWrites();
        Step(1,0);
        NoWrites();
        frame.SetHandSupport(true,new PoseFrame.HandSupport(Vector3.zero,Vector3.zero,Vector3.up,1));
        Step(1);
        NoWrites();
    }
}
