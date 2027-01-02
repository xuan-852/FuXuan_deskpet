using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public sealed class R52ShutdownTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    GameObject _host;
    DesktopPet _pet;
    Model3DRenderer _stage;

    [SetUp]
    public void SetUp()
    {
        _host = new GameObject("shutdown host");
        _host.SetActive(false);
        _pet = _host.AddComponent<DesktopPet>();
        _stage = _host.AddComponent<Model3DRenderer>();
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_host);

    // 只进入退出边界，不调用外置窗口、任务取消、进程互斥量等清理。
    bool Begin() => (bool)typeof(DesktopPet).GetMethod("TryBeginShutdown", Private).Invoke(_pet, null);

    sealed class HandSource : IPoseSource
    {
        public int Calls;
        public System.Action DuringWrite;
        public void WritePose(PoseFrame frame)
        {
            frame.SetRotation(HumanBodyBones.RightHand, Quaternion.Euler(0, 0, ++Calls * 30f));
            DuringWrite?.Invoke();
        }
    }

    BodyPoseCommit Bind(out Transform hand)
    {
        // 单骨骼替身，在未激活的宿主下验证真实的根与手部提交，不依赖特定角色包。
        var model = new GameObject("actor");
        model.transform.SetParent(_host.transform);
        hand = new GameObject("right hand").transform;
        hand.SetParent(model.transform);
        var body = model.AddComponent<BodyPoseCommit>();
        typeof(BodyPoseCommit).GetProperty("Rig").SetValue(body, model.AddComponent<Animator>());
        typeof(PoseFrame).GetField("_root", Private).SetValue(body.Frame, model.transform);
        var bones = (Transform[])typeof(PoseFrame).GetField("_bones", Private).GetValue(body.Frame);
        bones[(int)HumanBodyBones.RightHand] = hand;
        typeof(Model3DRenderer).GetField("_bodyPoseCommit", Private).SetValue(_stage, body);
        body.Source = new HandSource();
        return body;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ShutdownRetainsCommittedRootAndHandEvenWhenRequestedDuringWrite(bool duringWrite)
    {
        var hybrid = _host.AddComponent<HybridRenderer>();
        hybrid.model3DRenderer = _stage;
        typeof(DesktopPet).GetField("_renderer", Private).SetValue(_pet, hybrid);
        var body = Bind(out Transform hand);
        var source = (HandSource)body.Source;
        int presented = 0;
        System.Action<IPoseSource> receipt = _ => ++presented;
        typeof(BodyPoseCommit).GetField("PoseCommitted", Private).SetValue(body, receipt);
        body.CommitPreparedFrame(rootPose: new Pose(Vector3.left, Quaternion.identity));
        var rotation = hand.localRotation;
        Assert.That(Quaternion.Angle(rotation, Quaternion.identity), Is.GreaterThan(20f));
        if (duringWrite) source.DuringWrite = () => Assert.IsTrue(Begin());
        else Assert.IsTrue(Begin());
        body.CommitPreparedFrame(rootPose: new Pose(Vector3.right, Quaternion.identity));
        Assert.IsFalse(Begin());
        body.enabled = false;
        body.enabled = true;
        body.CommitPreparedFrame(rootPose: new Pose(Vector3.zero, Quaternion.identity));
        Assert.AreEqual(duringWrite ? 2 : 1, source.Calls);
        Assert.AreEqual(1, presented);
        Assert.AreEqual(Vector3.left, body.transform.position);
        Assert.That(Quaternion.Angle(rotation, hand.localRotation), Is.LessThan(.1f));
    }

    [Test]
    public void PauseResumeAndReplacementLeaveOtherBodiesUsable()
    {
        var previous = Bind(out _);
        _pet.isPaused = true;
        previous.CommitPreparedFrame();
        _pet.isPaused = false;
        previous.CommitPreparedFrame();
        Assert.AreEqual(2, ((HandSource)previous.Source).Calls);
        var current = Bind(out _);
        current.CommitPreparedFrame();
        Assert.IsTrue(Begin());
        current.CommitPreparedFrame();
        previous.CommitPreparedFrame();
        Assert.AreEqual(1, ((HandSource)current.Source).Calls);
        Assert.AreEqual(3, ((HandSource)previous.Source).Calls);
    }
}
