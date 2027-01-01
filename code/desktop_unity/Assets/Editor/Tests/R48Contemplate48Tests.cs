using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public sealed class R48ContemplateTests
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    static FieldInfo Field(string name) => typeof(PoseFrame).GetField(name, Private);
    static readonly MethodInfo Step = typeof(R48Contemplate).GetMethod("Step", Private);
    readonly R45PoiseTests rig = new R45PoiseTests();
    R48Contemplate layer;
    Transform root;
    PoseFrame frame;
    Quaternion[] rotations;
    Vector3[] positions;
    int tick;

    [SetUp]
    public void SetUp()
    {
        // Use the same upright source and anthropometry as the R45/R46 tests.
        rig.SetUp();
        frame = (PoseFrame)typeof(R45PoiseTests).GetField("frame", Private).GetValue(rig);
        root = (Transform)Field("_root").GetValue(frame);
        rotations = (Quaternion[])Field("_rotations").GetValue(frame);
        positions = (Vector3[])Field("_positions").GetValue(frame);
        layer = new R48Contemplate();
        tick = 0;
    }

    [TearDown] public void TearDown() => rig.TearDown();

    Vector3 At(H bone) => frame.WorldMatrix(bone).GetColumn(3);

    float Present(bool glance = false, bool study = false, bool release = false,
        bool busy = false, bool stale = false)
    {
        for (int i = 0; i < rotations.Length; i++) rotations[i] = Quaternion.identity;
        frame.HipsLocalPosition = positions[(int)H.Hips];
        tick++;
        Field("PoiseTick37").SetValue(frame, stale ? tick - 1 : tick);
        Field("PoiseGlance45").SetValue(frame, glance);
        Field("PoiseFree37").SetValue(frame, !glance);
        Field("PoiseRelease45").SetValue(frame, release);
        Field("PoiseRest37").SetValue(frame, !glance && !release && !busy);
        Field("PoiseHandsFree37").SetValue(frame, !glance && !release && !busy);
        if (study)
        {
            var field = Field("Study41");
            var intent = field.GetValue(frame);
            intent.GetType().GetField("Frame").SetValue(intent, tick);
            field.SetValue(frame, intent);
        }
        Step.Invoke(layer, new object[] { frame, tick, .05f });
        return (float)Field("PoiseWeight37").GetValue(frame);
    }

    void Settle()
    {
        for (int i = 0; i < 40; i++) Present();
        Assert.That(Present(), Is.GreaterThan(.99f));
    }

    [TestCase(1, 0f, 1f)]
    [TestCase(-1, 0f, 1f)]
    [TestCase(1, 81f, .8f)]
    [TestCase(-1, -78f, 1.35f)]
    public void FootLoadingSelectsTheSoftElbowWithBothHandsLowAndApart(int side, float yaw, float scale)
    {
        root.rotation = Quaternion.AngleAxis(yaw, Vector3.up);
        root.localScale = Vector3.one * scale;
        frame.LeftFootContact = .8f + side * .1f;
        frame.RightFootContact = .8f - side * .1f;
        var left = At(H.LeftFoot);
        var right = At(H.RightFoot);
        Settle();
        var hips = At(H.Hips);
        var across = (At(H.LeftUpperArm) - At(H.RightUpperArm)).normalized;
        var l = At(H.LeftHand);
        var r = At(H.RightHand);
        Assert.That(Vector3.Dot(l - hips, across), Is.GreaterThan(.025f * scale));
        Assert.That(Vector3.Dot(hips - r, across), Is.GreaterThan(.025f * scale));
        Assert.That(At(H.LeftUpperArm).y - l.y, Is.GreaterThan(.22f * scale));
        Assert.That(At(H.RightUpperArm).y - r.y, Is.GreaterThan(.22f * scale));
        float leftBend = Vector3.Angle(l - At(H.LeftLowerArm), Vector3.down);
        float rightBend = Vector3.Angle(r - At(H.RightLowerArm), Vector3.down);
        Assert.That((rightBend - leftBend) * side, Is.GreaterThan(10f));
        Assert.That(Vector3.Distance(left, At(H.LeftFoot)), Is.LessThan(.0006f));
        Assert.That(Vector3.Distance(right, At(H.RightFoot)), Is.LessThan(.0006f));
        Assert.IsFalse(frame.HasRootPose);
        Assert.AreEqual(Quaternion.identity, frame.GetRotation(H.LeftMiddleProximal));
        Assert.AreEqual(Quaternion.identity, frame.GetRotation(H.RightMiddleProximal));
    }

    [Test]
    public void EstablishedGlanceBorrowsChestWithoutRedirectingHeadOrWalking()
    {
        Assert.That(Present(glance: true), Is.Zero);
        Settle();
        var chest = frame.WorldRotation(H.Chest);
        var head = frame.WorldRotation(H.Head);
        var hips = At(H.Hips);
        for (int i = 0; i < 24; i++) Present(glance: true);
        Assert.That(Quaternion.Angle(chest, frame.WorldRotation(H.Chest)), Is.InRange(2f, 4f));
        Assert.That(Quaternion.Angle(head, frame.WorldRotation(H.Head)), Is.LessThan(.1f));
        Assert.That(Vector3.Distance(hips, At(H.Hips)), Is.LessThan(.0001f));
        Assert.That(Present(glance: true, stale: true), Is.Zero);
        Assert.That(Present(glance: true), Is.Zero);
    }

    [Test]
    public void StudyAndOtherGesturesTakeBothSleevesEvenDuringSoftRelease()
    {
        Settle();
        Assert.That(Present(release: true), Is.GreaterThan(.9f));
        Assert.AreNotEqual(Quaternion.identity, frame.GetRotation(H.RightLowerArm));
        Assert.That(Present(release: true, study: true), Is.GreaterThan(.8f));
        AssertUntouched();
        Settle();
        Assert.That(Present(busy: true), Is.GreaterThan(.9f));
        AssertUntouched();
        Assert.That(Present(release: true), Is.GreaterThan(0));
        AssertUntouched();
    }

    [TestCase(1, 0f)]
    [TestCase(-1, 56f)]
    public void CheekCorrectionFollowsARaisedHandAndCannotSurviveLostPermission(int side,float yaw)
    {
        root.rotation=Quaternion.AngleAxis(yaw,Vector3.up);
        var fore=side>0 ? H.LeftLowerArm : H.RightLowerArm;
        var hand=side>0 ? H.LeftHand : H.RightHand;
        var tip=side>0 ? H.LeftIndexDistal : H.RightIndexDistal;
        var eye=side>0 ? H.LeftEye : H.RightEye;
        var bones=(Transform[])Field("_bones").GetValue(frame);
        void Add(H id,H parent,Vector3 pos)
        {
            var bone=new GameObject(id.ToString()).transform;
            bone.SetParent(bones[(int)parent],false);
            bones[(int)id]=bone;
            positions[(int)id]=bone.localPosition=pos;
        }
        Add(eye,H.Head,new Vector3(.019f*side,.017f,-.04f));
        Add(tip,hand,new Vector3(-.01f*side,.059f,0));
        positions[(int)fore]=new Vector3(.005f*side,-.155f,-.084f);
        positions[(int)hand]=new Vector3(-.013f*side,.117f,-.029f);
        Present(busy:true);
        var cheek=At(eye)+root.rotation*new Vector3(.015f*side,-.038f,-.022f);
        float before=Vector3.Distance(At(tip),cheek);
        Field("ChinSide48").SetValue(frame,side);
        for(int i=0;i<30;i++) Present(busy:true);
        Assert.Less(Vector3.Distance(At(tip),cheek),.75f*before);
        Present(busy:true,study:true);
        AssertUntouched();
        Present(busy:true,stale:true);
        AssertUntouched();
        Field("ChinSide48").SetValue(frame,0);
        Present(busy:true);
        AssertUntouched();
    }

    [TestCase(0f,1f)]
    [TestCase(67f,.84f)]
    public void SettledHandsShareALowRestingAreaWithoutMovingTheFeet(float angle,float scale)
    {
        root.rotation=Quaternion.AngleAxis(angle,Vector3.up);
        root.localScale=Vector3.one*scale;
        Settle();
        Vector3 foot=At(H.LeftFoot);
        float apart=Vector3.Distance(At(H.LeftHand),At(H.RightHand));
        Field("Pensive48").SetValue(frame,true);
        for(int i=0;i<130;i++) Present();
        float distance=Vector3.Distance(At(H.LeftHand),At(H.RightHand));
        Assert.That(distance,Is.InRange(.045f*scale,.80f*apart));
        Assert.Less(At(H.RightHand).y,At(H.Chest).y);
        float Load(H upper,H elbow,H hand)
        {
            float arm=Vector3.Distance(At(upper),At(elbow))+Vector3.Distance(At(elbow),At(hand));
            return 1+(At(hand).y-At(upper).y)/arm;
        }
        Assert.Less(Load(H.LeftUpperArm,H.LeftLowerArm,H.LeftHand),.26f);
        Assert.Less(Load(H.RightUpperArm,H.RightLowerArm,H.RightHand),.26f);
        Assert.Less(Vector3.Distance(foot,At(H.LeftFoot)),.0001f);
        Present(busy:true,study:true);
        AssertUntouched();
    }

    void AssertUntouched()
    {
        foreach (var bone in new[] { H.LeftUpperArm, H.LeftLowerArm, H.LeftHand,
                                     H.RightUpperArm, H.RightLowerArm, H.RightHand })
            Assert.AreEqual(Quaternion.identity, frame.GetRotation(bone), bone.ToString());
    }

    [Test]
    public void APreExistingRaisedArmIsNotBroughtDown()
    {
        positions[(int)H.LeftHand] = new Vector3(0, .105f, -.12f);
        Settle();
        Assert.AreEqual(Quaternion.identity, frame.GetRotation(H.LeftLowerArm));
        Assert.AreEqual(Quaternion.identity, frame.GetRotation(H.LeftHand));
        Assert.AreNotEqual(Quaternion.identity, frame.GetRotation(H.RightLowerArm));
    }
}
