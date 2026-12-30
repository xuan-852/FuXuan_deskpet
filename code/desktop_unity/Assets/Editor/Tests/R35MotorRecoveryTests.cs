using System;
using System.IO;
using System.Linq;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public sealed class R35MotorRecoveryTests
{
    GameObject actor;
    BodyPoseCommit body;
    ActionChunkBridge bridge;
    IActionChunkSource matching;
    M17TestChannel channel;
    readonly float[] bind = new float[174];

    static ResidentRecoveryPolicy Select(string id)
    {
        string yaml = File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"Profiles","daily.yaml"));
        using var profile = FxRuntime.Compile(yaml.Replace("motion.recovery",id),true);
        Assert.AreEqual(id, profile.Provider(FxRuntime.MotorRecovery));
        using var onlyPolicy = new FxGraph(profile.Units.Where(unit => unit.Id == id));
        onlyPolicy.Run(FxDomain.Startup,null);
        return onlyPolicy.Read(FxRuntime.MotorRecovery);
    }

    [Test]
    public void OnlyOneStartupPolicyIsAllowed()
    {
        Assert.AreEqual(.75, Select("motion.recovery")(MotorRecoveryCause.Unsettled,0));
        var old = Select("motion.legacy-recovery");
        Assert.IsNull(old(MotorRecoveryCause.Unsettled,0));
        Assert.AreEqual(2d,old(MotorRecoveryCause.Expired,1));
        Assert.Throws<InvalidOperationException>(() => new FxGraph(
            new[] { ResidentRecovery.Recovery(), ResidentRecovery.Original() }));
        using var wrongClock = new FxGraph(new[] { FxUnit.Provide("bad",FxDomain.Think,
            FxRuntime.MotorRecovery,_ => (ResidentRecoveryPolicy)ResidentRecovery.Bounded) });
        Assert.Throws<InvalidDataException>(() => FxRuntime.ValidateRecovery(wrongClock));
    }

    // Match the live avatar's leg calibration. The test transport has exactly
    // one in-flight request and never starts a worker or reads resident data.
    void Park(ResidentRecoveryPolicy policy)
    {
        actor = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        actor.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
        actor.transform.localScale = Vector3.one;
        var rig = actor.GetComponentInChildren<Animator>(true);
        body = actor.AddComponent<BodyPoseCommit>();
        body.Initialize(rig);
        bridge = new ActionChunkBridge(rig,Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile"),
            Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile"));
        Assert.IsTrue(bridge.TryEnableConfigured(0));
        bridge.BindFrame(body.Frame);
        matching = bridge.Source;
        for (int i=0; i<24; i++) bind[78+4*i] = 1;
        H[] legs = { H.Hips,H.LeftUpperLeg,H.LeftLowerLeg,H.LeftFoot,H.LeftToes,
            H.RightUpperLeg,H.RightLowerLeg,H.RightFoot,H.RightToes };
        for (int i=0; i<legs.Length; i++)
        {
            Vector3 p = rig.GetBoneTransform(legs[i]).position;
            bind[6+3*i] = p.z;
            bind[7+3*i] = -p.x;
            bind[8+3*i] = p.y;
        }
        channel = new M17TestChannel(body,matching.Current.Bones,bind);
        Assert.IsFalse(channel.Warmup());
        Reply();
        Assert.IsTrue(channel.Warmup());
        bridge.SwitchTo(channel.Source,0);
        channel.EnableDailyRecovery(policy);
        channel.Suspend();
        bridge.SwitchTo(matching,0);
        Assert.IsFalse(channel.TryResume(0));
        Assert.IsTrue(channel.InFlight);
    }

    [TearDown]
    public void Stop()
    {
        channel?.Dispose();
        channel = null;
        if (actor != null) UnityEngine.Object.DestroyImmediate(actor);
    }

    void Reply(bool moving = false, float offset = 0)
    {
        var packet = new float[174*49];
        for (int i=0; i<49; i++)
        {
            Array.Copy(bind,0,packet,i*174,174);
            packet[i*174] = channel.RequestedX + offset + (moving ? i*.006f : 0f);
        }
        channel.Complete(packet);
    }

    [Test]
    public void UnsettledCandidateRetainsMatchingAndOnlyAPresentedNeutralRetryRecovers()
    {
        Park(ResidentRecovery.Bounded);
        int oldGeneration = channel.RequestedGeneration;
        Reply(true);
        Assert.IsFalse(channel.TryResume(0));
        Assert.AreEqual(1,channel.Attempts);
        Assert.AreEqual(MotorRecoveryCause.Unsettled,channel.LastCause);
        Assert.IsTrue(channel.Degraded);
        Assert.AreEqual(1,channel.PlanId);
        Assert.AreEqual(0,channel.Tick);
        Assert.IsFalse(channel.Source.BodyState.IsValid);
        Assert.IsFalse(channel.InFlight);
        channel.Elapse(.74);
        Assert.IsFalse(channel.TryResume(0));
        Assert.IsFalse(channel.InFlight);
        channel.Elapse(.02);
        Assert.IsFalse(channel.TryResume(0));
        Assert.IsTrue(channel.InFlight);
        Assert.Greater(channel.RequestedGeneration,oldGeneration);
        Assert.AreEqual(1,channel.RequestedParent);
        Assert.Zero(channel.RequestedAt);
        Assert.Zero(channel.RequestedReach);
        Assert.AreEqual("hold",channel.RequestedOperation);
        Reply();
        Assert.IsTrue(channel.TryResume(0));
        Assert.AreSame(matching,bridge.Source);
        Assert.IsFalse(channel.Presented());
        bridge.SwitchTo(channel.Source,0);
        channel.Source.Advance(.02f);
        Assert.IsTrue(channel.Degraded);
        body.CommitPreparedFrame(bridge);
        Assert.IsTrue(channel.Presented());
        Assert.AreEqual(1,channel.Recovered);
        Assert.IsFalse(channel.Degraded);
        Assert.AreEqual(1,channel.Attempts);
        Assert.AreEqual(3,channel.PlanId);
    }

    [Test]
    public void ExpiredAndUnsettledCandidatesShareThreeDeferrals()
    {
        Park(ResidentRecovery.Bounded);
        foreach (double delay in new[] { .75, 2, 6 })
        {
            bool expiry = delay == 2;
            Reply(!expiry);
            if (expiry) channel.Elapse(1.3);
            Assert.IsFalse(channel.TryResume(0));
            Assert.AreEqual(expiry ? MotorRecoveryCause.Expired : MotorRecoveryCause.Unsettled,channel.LastCause);
            channel.Elapse(delay - .1);
            Assert.IsFalse(channel.TryResume(0));
            Assert.IsFalse(channel.InFlight);
            channel.Elapse(.11);
            Assert.IsFalse(channel.TryResume(0));
            Assert.IsTrue(channel.InFlight);
            Assert.AreEqual(1,channel.RequestedParent);
        }
        Reply(true);
        Assert.Throws<InvalidDataException>(() => channel.TryResume(0));
        Assert.AreEqual(3,channel.Attempts);
        Assert.AreEqual(BackendStatus.Faulted,channel.Source.Status);
        Assert.AreSame(matching,bridge.Source);
        Assert.IsFalse(channel.InFlight);
        Assert.AreEqual(1,channel.PlanId);
        Assert.Zero(channel.Recovered);
    }

    [Test]
    public void ADiscontinuousParentCannotBeTreatedAsAnUnsettledPose()
    {
        Park(ResidentRecovery.Bounded);
        Reply(true,.04f);
        Assert.Throws<InvalidDataException>(() => channel.TryResume(0));
        Assert.Zero(channel.Attempts);
        Assert.AreSame(matching,bridge.Source);
    }

    [Test]
    public void ACallPreemptsTheNextProbe()
    {
        Park(ResidentRecovery.Bounded);
        Reply(true);
        Assert.IsFalse(channel.TryResume(0));
        var control = new BodyControl();
        Assert.IsTrue(control.TryTakeControl(ControlAuthority.UserDirectCall));
        channel.Source.ObserveControl(control.Current);
        channel.Elapse(8);
        Assert.IsFalse(channel.TryResume(0));
        Assert.IsFalse(channel.InFlight);
        Assert.AreSame(matching,bridge.Source);
        Assert.AreEqual(1,channel.Attempts);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void LegacyOrInvalidPolicyFailsClosed(bool legacy)
    {
        ResidentRecoveryPolicy policy = ResidentRecovery.Legacy;
        if (!legacy) policy = (cause,used) => double.NaN;
        Park(policy);
        Reply(true);
        Assert.Throws<InvalidDataException>(() => channel.TryResume(0));
        Assert.AreSame(matching,bridge.Source);
        Assert.Zero(channel.Attempts);
    }
}
