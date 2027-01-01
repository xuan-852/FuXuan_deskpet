using System;
using System.IO;
using System.Collections.Generic;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public sealed class R48MotorRecoveryTests
{
    GameObject actor;
    BodyPoseCommit body;
    ActionChunkBridge bridge;
    IActionChunkSource matching;
    M17TestChannel channel;
    readonly float[] bind = new float[174];

    // Match the live avatar's leg calibration. The test transport has exactly
    // one in-flight request and never starts a worker or reads resident data.
    void Park(float visible, bool legacy = false)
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
        using var graph = new FxGraph(new[] { legacy ? ResidentRecovery.Recovery() : R48Recovery.Recovery() });
        FxRuntime.ValidateRecovery(graph);
        graph.Run(FxDomain.Startup,null);
        Assert.AreEqual(legacy ? "motion.recovery" : "motion.recovery48",graph.Provider(FxRuntime.MotorRecovery));
        channel.EnableDailyRecovery(graph.Read(FxRuntime.MotorRecovery));
        channel.Suspend();
        bridge.SwitchTo(matching,visible);
        Assert.IsFalse(channel.TryResume(visible));
        Assert.IsTrue(channel.InFlight);
    }

    [TearDown]
    public void Stop()
    {
        channel?.Dispose();
        channel = null;
        if (actor != null) UnityEngine.Object.DestroyImmediate(actor);
    }

    // The direct worker packet is signed opposite the requested heading.
    // Model only that convention here. A synthetic packet cannot establish
    // whether the live worker will settle, or how the result will look.
    void Reply(bool moving = false, float extraDegrees = 0, float offset = 0)
    {
        var packet = new float[174*49];
        for (int i=0; i<49; i++)
        {
            int k = i*174;
            Array.Copy(bind,0,packet,k,174);
            packet[k] = channel.RequestedX + offset + (moving ? i*.006f : 0f);
            packet[k+2] = (-channel.RequestedYaw + extraDegrees) * Mathf.Deg2Rad;
        }
        channel.Complete(packet);
    }

    [TestCase(57f)]
    [TestCase(-84f)]
    [TestCase(179f)]
    public void DirectWorkerPacketMatchesTheVisibleFacing(float visible)
    {
        Park(visible);
        Assert.AreEqual(visible,channel.RequestedYaw);
        Reply();
        Assert.IsTrue(channel.TryResume(visible));
        Assert.Zero(channel.Attempts);
        Assert.AreSame(matching,bridge.Source);
        bridge.SwitchTo(channel.Source,visible);
        channel.Source.Advance(.02f);
        Assert.That(Mathf.Abs(channel.Source.Current.YawDelta),Is.LessThan(.01f));
    }

    [Test]
    public void OldPolicyStillSendsTheLegacyHeading()
    {
        Park(55,true);
        Assert.AreEqual(-55f,channel.RequestedYaw);
        Reply();
        Assert.IsFalse(channel.TryResume(55));
        Assert.AreEqual(MotorRecoveryCause.Unsettled,channel.LastCause);
    }

    [Test]
    public void UnsettledProbeChangesTheRequestWithoutAcceptingAnUnseenParent()
    {
        Park(55);
        float first = channel.RequestedYaw;
        Reply(true);
        Assert.IsFalse(channel.TryResume(55));
        channel.Elapse(.74);
        Assert.IsFalse(channel.TryResume(55));
        Assert.IsFalse(channel.InFlight);
        channel.Elapse(.02);
        Assert.IsFalse(channel.TryResume(55));
        Assert.AreNotEqual(first,channel.RequestedYaw);
        Assert.AreEqual(1,channel.RequestedParent);
        Assert.Zero(channel.RequestedAt);
        Assert.Zero(channel.RequestedReach);
        Assert.AreEqual("hold",channel.RequestedOperation);
        Reply();
        Assert.IsTrue(channel.TryResume(55));
        Assert.AreSame(matching,bridge.Source);
        Assert.IsFalse(channel.Presented());
        bridge.SwitchTo(channel.Source,55);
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
    public void SearchCannotMoveTheAcceptanceConeOrExceedTheSharedBudget()
    {
        Park(55);
        var requests = new HashSet<float> { channel.RequestedYaw };
        foreach (double delay in new[] { .75, 2, 6 })
        {
            // Probe 1 aims toward the frozen branch. This packet would pass
            // against that probe but lies outside the actual visible cone.
            Reply(moving: delay != 2, extraDegrees: delay == 2 ? 14f : 0f);
            Assert.IsFalse(channel.TryResume(55));
            Assert.AreEqual(1,channel.PlanId);
            Assert.Zero(channel.Tick);
            Assert.IsFalse(channel.Source.BodyState.IsValid);
            channel.Elapse(delay+.01);
            Assert.IsFalse(channel.TryResume(55));
            Assert.IsTrue(channel.InFlight);
            Assert.IsTrue(requests.Add(channel.RequestedYaw));
            Assert.AreEqual(1,channel.RequestedParent);
            Assert.Zero(channel.RequestedAt);
        }
        Reply(true);
        Assert.Throws<InvalidDataException>(() => channel.TryResume(55));
        Assert.AreEqual(3,channel.Attempts);
        Assert.AreSame(matching,bridge.Source);
        Assert.AreEqual(BackendStatus.Faulted,channel.Source.Status);
        Assert.Zero(channel.Recovered);
    }

    [Test]
    public void PreemptionDropsSearchOffsetsButDoesNotRefundAttempts()
    {
        Park(-45);
        Reply(true);
        Assert.IsFalse(channel.TryResume(-45));
        var owner = new BodyControl();
        Assert.IsTrue(owner.TryTakeControl(ControlAuthority.UserDirectCall));
        channel.Source.ObserveControl(owner.Current);
        channel.Elapse(2);
        Assert.IsFalse(channel.TryResume(-45));
        Assert.IsFalse(channel.InFlight);
        Assert.IsTrue(owner.TryRelease(owner.Current));
        channel.Source.ObserveControl(owner.Current);
        Assert.IsTrue(owner.TryCompleteRecovery(owner.Current));
        channel.Source.ObserveControl(owner.Current);
        Assert.IsFalse(channel.TryResume(-45));
        Assert.AreEqual(-45f,channel.RequestedYaw);
        Assert.AreEqual(1,channel.Attempts);
        Reply(offset: .04f);
        Assert.Throws<InvalidDataException>(() => channel.TryResume(-45));
        Assert.AreSame(matching,bridge.Source);
    }
}
