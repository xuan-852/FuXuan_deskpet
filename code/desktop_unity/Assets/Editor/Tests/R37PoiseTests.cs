using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public sealed class R37PoiseTests
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    static readonly MethodInfo Shape = typeof(R37Poise).GetMethod("Shape", Private);
    static readonly FieldInfo Weight = typeof(PoseFrame).GetField("PoiseWeight37",Private);
    static readonly FieldInfo Tick = typeof(PoseFrame).GetField("PoiseTick37",Private);
    static readonly FieldInfo Free = typeof(PoseFrame).GetField("PoiseFree37",Private);
    GameObject root;
    PoseFrame f;
    R37Poise poise;
    Transform[] bones;
    Vector3[] positions;
    Quaternion[] rotations;

    [SetUp]
    public void SetUp()
    {
        poise = new R37Poise();
        f = new PoseFrame();
        root = new GameObject("R37 visual stance fixture");
        typeof(PoseFrame).GetField("_root",Private).SetValue(f,root.transform);
        bones = (Transform[])typeof(PoseFrame).GetField("_bones",Private).GetValue(f);
        positions = (Vector3[])typeof(PoseFrame).GetField("_positions",Private).GetValue(f);
        rotations = (Quaternion[])typeof(PoseFrame).GetField("_rotations",Private).GetValue(f);
        Bone(H.Hips,H.LastBone,0,.8f,0);
        Bone(H.Spine,H.Hips,0,.06f,0);
        Bone(H.Chest,H.Spine,0,.08f,-.02f);
        Bone(H.Neck,H.Chest,0,.09f,0);
        Bone(H.Head,H.Neck,0,.07f,0);
        foreach(bool left in new[]{true,false})
        {
            int side = left ? 1 : -1;
            var hip = left ? H.LeftUpperLeg : H.RightUpperLeg;
            var knee = left ? H.LeftLowerLeg : H.RightLowerLeg;
            var upper = left ? H.LeftUpperArm : H.RightUpperArm;
            var lower = left ? H.LeftLowerArm : H.RightLowerArm;
            Bone(hip,H.Hips,.066f*side,-.08f,0);
            Bone(knee,hip,.012f*side,-.34f,-.022f);
            Bone(left ? H.LeftFoot : H.RightFoot,knee,.012f*side,-.36f,.054f);
            Bone(upper,H.Chest,.09f*side,.09f,0);
            Bone(lower,upper,.07f*side,-.16f,0);
            Bone(left ? H.LeftHand : H.RightHand,lower,0,-.15f,-.105f);
        }
        ResetSource();
    }

    void Bone(H id, H parent, float x, float y, float z)
    {
        var t = new GameObject(id.ToString()).transform;
        t.SetParent(parent==H.LastBone ? root.transform : bones[(int)parent],false);
        bones[(int)id] = t;
        positions[(int)id] = t.localPosition = new Vector3(x,y,z);
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(root);

    void ResetSource()
    {
        for(int i=0;i<rotations.Length;i++) rotations[i] = Quaternion.identity;
        f.HipsLocalPosition = positions[(int)H.Hips];
        Weight.SetValue(f,0f);
    }

    Vector3 Position(H h) => f.WorldMatrix(h).GetColumn(3);

    float Step(bool rest = true, bool hands = true)
    {
        ResetSource();
        Shape.Invoke(poise,new object[]{f,.05f,rest,hands});
        return (float)Weight.GetValue(f);
    }

    [TestCase(0f,1f)]
    [TestCase(74f,.8f)]
    [TestCase(-86f,1.4f)]
    [TestCase(25f,1.05f)]
    public void BothAnklesStayPlantedAsWeightTransfersAndReleases(float yaw, float scale)
    {
        root.transform.localScale = Vector3.one*scale;
        root.transform.rotation = Quaternion.AngleAxis(yaw,Vector3.up);
        root.transform.position = new Vector3(0,-200,.25f);
        var left = Position(H.LeftFoot);
        var right = Position(H.RightFoot);
        var hips = Position(H.Hips);
        var forward = f.WorldRotation(H.LeftFoot);
        var last = hips;
        for(int i=0;i<50;i++)
        {
            float value = Step(i<28);
            if(i==33) Assert.That(value,Is.InRange(.61f,.84f),"avoid snapping the pelvis back at reach onset");
            if(i==25)
            {
                Assert.That(value, Is.GreaterThan(.99f));
                Assert.That(Vector3.Distance(Position(H.Hips),hips), Is.GreaterThan(.022f*scale));
                Assert.That(Quaternion.Angle(f.GetRotation(H.Chest),Quaternion.identity),Is.GreaterThan(2f));
            }
            Assert.That(Vector3.Distance(Position(H.Hips),last),Is.LessThan(.020f*scale));
            last=Position(H.Hips);
            Assert.That(Vector3.Distance(Position(H.LeftFoot),left), Is.LessThan(.0006f));
            Assert.That(Vector3.Distance(Position(H.RightFoot),right), Is.LessThan(.0006f));
            Assert.That(Quaternion.Angle(f.WorldRotation(H.LeftFoot),forward), Is.LessThan(.15f));
            Assert.That(Quaternion.Angle(f.WorldRotation(H.RightFoot),forward), Is.LessThan(.15f));
            Assert.IsFalse(f.HasRootPose);
        }
        Assert.That(last, Is.EqualTo(hips));
    }

    [Test]
    public void StaleOrRevokedPermissionCannotWriteAndClearsMomentum()
    {
        for(int i=0;i<25;i++) Step();
        Assert.That((float)Weight.GetValue(f), Is.GreaterThan(.99f));
        ResetSource();
        Tick.SetValue(f,Time.frameCount-1);
        Free.SetValue(f,true);
        poise.ApplyPose(f);
        Assert.That((float)Weight.GetValue(f), Is.Zero);
        Assert.That(Step(), Is.LessThan(.05f));
        Tick.SetValue(f,Time.frameCount);
        Free.SetValue(f,false);
        poise.ApplyPose(f);
        Assert.That((float)Weight.GetValue(f), Is.Zero);
    }

    [Test]
    public void OccupiedHandsAndSingleSupportHavePriority()
    {
        for(int i=0;i<24;i++) Step(true,false);
        Assert.That((float)Weight.GetValue(f),Is.GreaterThan(.99f));
        Assert.AreEqual(Quaternion.identity,f.GetRotation(H.LeftLowerArm));
        Assert.AreEqual(Quaternion.identity,f.GetRotation(H.RightUpperArm));
        f.LeftFootContact = 1;
        Assert.That(Step(), Is.Zero);
        f.RightFootContact = 1;
        f.SetHandSupport(false,new PoseFrame.HandSupport(Vector3.zero,Vector3.zero,Vector3.up,1));
        Assert.That(Step(), Is.Zero);
        Assert.That(f.HipsLocalPosition, Is.EqualTo(positions[(int)H.Hips]));
    }
}