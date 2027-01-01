using System;
using System.IO;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public sealed class Startup50Tests
{
    GameObject actor;
    ActionChunkBridge bridge;
    M17TestChannel pipe;
    Startup50 startup;
    readonly float[] bind = new float[174];

    // Real rig and bridge, synthetic startup packets. Never launch a child.
    void Open(bool enabled = true)
    {
        actor = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        actor.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        actor.transform.localScale = Vector3.one;
        var rig = actor.GetComponentInChildren<Animator>(true);
        var body = actor.AddComponent<BodyPoseCommit>();
        body.Initialize(rig);
        bridge = new ActionChunkBridge(rig, Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile"),
            Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile"));
        Assert.IsTrue(bridge.TryEnableConfigured(0));
        bridge.BindFrame(body.Frame);
        for (int i = 0; i < 24; i++) bind[78+4*i] = 1;
        H[] legs = { H.Hips, H.LeftUpperLeg, H.LeftLowerLeg, H.LeftFoot, H.LeftToes,
            H.RightUpperLeg, H.RightLowerLeg, H.RightFoot, H.RightToes };
        for (int i = 0; i < legs.Length; i++)
        {
            Vector3 p = rig.GetBoneTransform(legs[i]).position;
            bind[6+3*i] = p.z;
            bind[7+3*i] = -p.x;
            bind[8+3*i] = p.y;
        }
        startup = enabled ? new Startup50() : null;
        pipe = new M17TestChannel(body, bridge.Source.Current.Bones, bind, startup);
        pipe.EnableDailyRecovery();
    }

    [TearDown]
    public void Stop()
    {
        pipe?.Dispose();
        pipe = null;
        if (actor != null) UnityEngine.Object.DestroyImmediate(actor);
    }

    void FirstPacket()
    {
        var packet = new float[174*49];
        for (int i = 0; i < 49; i++) Array.Copy(bind, 0, packet, 174*i, 174);
        pipe.Complete(packet);
        Assert.IsTrue(pipe.Warmup());
        Assert.AreEqual("ready", startup.Phase);
    }

    [Test]
    public void StartupFactoryIsOptionalAndNeverSharesRetryState()
    {
        var motor = FxUnit.Provide("motion.stub", FxDomain.Startup, FxRuntime.Worker,
            _ => default(FxRuntime.MotorBinding));
        using var previous = new FxGraph(new[] { motor });
        Assert.IsFalse(previous.HasPort(Startup50.Factory));
        using var selected = new FxGraph(new[] { motor, Startup50.Install() });
        selected.Run(FxDomain.Startup, null);
        Assert.AreEqual("motion.startup50", selected.Provider(Startup50.Factory));
        var create = selected.Read(Startup50.Factory);
        Assert.AreNotSame(create(), create());
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RetiresOnePipeAndReusesTheSameRigAndSource(bool afterCalibration)
    {
        Open();
        var owner = bridge.Source;
        var backend = pipe.Source;
        if (afterCalibration) Assert.IsFalse(pipe.Warmup());
        pipe.FailPoll = new TimeoutException();
        Assert.IsFalse(pipe.Warmup());
        Assert.AreEqual("retry-wait", startup.Phase);
        Assert.IsTrue(pipe.Drain());
        Assert.AreEqual(1, pipe.Closed);
        pipe.Elapse(1.9);
        Assert.IsFalse(pipe.Warmup());
        Assert.AreEqual(1, pipe.Connections);
        pipe.Elapse(.2);
        Assert.IsFalse(pipe.Warmup());
        Assert.AreEqual("first-packet", startup.Phase);
        Assert.AreEqual(1, pipe.RequestedSequence);
        Assert.Zero(pipe.RequestedParent);
        FirstPacket();
        Assert.AreSame(owner, bridge.Source);
        Assert.AreSame(backend, pipe.Source);
        Assert.Zero(pipe.Attempts);
        Assert.AreEqual(1, startup.Retries);
        Assert.AreEqual("worker-timeout", startup.Failure);
        bridge.SwitchTo(backend, 0);
        backend.Advance(.02f);
        Assert.IsTrue(backend.BodyState.IsValid);
        pipe.Dispose();
        pipe.Dispose();
        Assert.AreEqual(2, pipe.Connections);
        Assert.AreEqual(2, pipe.Closed);
    }

    [Test]
    public void RepeatedChannelFailureFallsBackWithoutAThirdWorker()
    {
        Open();
        pipe.FailPoll = new EndOfStreamException();
        Assert.IsFalse(pipe.Warmup());
        Assert.IsTrue(pipe.Drain());
        pipe.Elapse(3);
        pipe.FailPoll = new TimeoutException();
        Assert.Throws<TimeoutException>(() => pipe.Warmup());
        Assert.AreEqual(1, startup.Retries);
        Assert.AreEqual(2, pipe.Connections);
        Assert.AreEqual(1, pipe.Closed);
        Assert.Zero(pipe.Attempts);
    }

    [Test]
    public void DisposingDuringCooldownCannotSpawnAnotherWorker()
    {
        Open();
        pipe.FailPoll = new TimeoutException();
        Assert.IsFalse(pipe.Warmup());
        pipe.Dispose();
        pipe.Elapse(10);
        Assert.Throws<ObjectDisposedException>(() => pipe.Warmup());
        Assert.AreEqual(1, pipe.Connections);
        Assert.AreEqual(1, pipe.Closed);
    }

    [Test]
    public void RecalibrationWithADifferentBindIsRejected()
    {
        Open();
        Assert.IsFalse(pipe.Warmup());
        pipe.FailPoll = new TimeoutException();
        Assert.IsFalse(pipe.Warmup());
        Assert.IsTrue(pipe.Drain());
        bind[6] += .01f;
        pipe.Elapse(3);
        Assert.Throws<InvalidDataException>(() => pipe.Warmup());
        Assert.AreEqual(2, pipe.Connections);
    }

    [Test]
    public void BadPacketNeverSpendsRetryBudget()
    {
        Open();
        pipe.FailPoll = new InvalidDataException();
        Assert.Throws<InvalidDataException>(() => pipe.Warmup());
        Assert.Zero(startup.Retries);
        Assert.AreEqual(1, pipe.Connections);
    }

    [Test]
    public void ProfileWithoutPolicyPropagatesTheFirstTimeout()
    {
        Open(false);
        pipe.FailPoll = new TimeoutException();
        Assert.Throws<TimeoutException>(() => pipe.Warmup());
        Assert.AreEqual(1, pipe.Connections);
    }

    [TestCase("paused")]
    [TestCase("dragging")]
    [TestCase("hidden")]
    [TestCase("user-control")]
    public void HeldAuthorityCannotExpireOrConsumeAnAttempt(string reason)
    {
        Open();
        var owner = bridge.Source;
        Assert.IsFalse(pipe.Warmup());
        FirstPacket();
        startup.ObserveBlock("seed", 0);
        startup.ObserveBlock(reason, 12);
        startup.ObserveBlock(reason, 1200);
        startup.ObserveBlock(null, 1201);
        Assert.AreEqual("none", startup.Block);
        Assert.AreEqual(reason, startup.LastBlock);
        Assert.IsTrue(pipe.Warmup());
        Assert.AreSame(owner, bridge.Source);
        Assert.Zero(startup.Retries);
        Assert.Zero(pipe.Attempts);
    }

    [Test]
    public void StalledHandoffOnAFreeBodyFailsWithoutForcingAPose()
    {
        Open();
        var owner = bridge.Source;
        Assert.IsFalse(pipe.Warmup());
        FirstPacket();
        startup.ObserveBlock("m4-settling", 0);
        Assert.Throws<InvalidOperationException>(() => startup.ObserveBlock("m4-settling", 15));
        Assert.AreEqual("handoff-timeout", startup.Failure);
        Assert.Zero(startup.Retries);
        Assert.AreSame(owner, bridge.Source);
    }
}
