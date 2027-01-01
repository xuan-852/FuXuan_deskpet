using System;
using System.IO;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using H=UnityEngine.HumanBodyBones;

public sealed class M17BackendTests
{
    GameObject actor;
    BodyPoseCommit body;
    ActionChunkBridge bridge;
    IActionChunkSource original;
    M17TestChannel pipe;
    float[] bind;

    [Test]
    public void OffStageUsesOnlyInputRhythmAndResetsAfterPrivacy()
    {
        using var s = new M15DesktopSense();
        Assert.IsTrue(s.TestAway(0, 100).Flow);
        for (int i=1;i<=9;i++) s.TestAway(i*.25, 100);
        Assert.IsFalse(s.TestAway(2.5, 100).Flow);
        var busy=s.TestAway(2.75, 401);
        Assert.IsTrue(busy.Flow);
        Assert.AreEqual(0f,busy.Strength);
        Assert.AreEqual(0f,busy.Cue);
        Assert.AreEqual(0f,s.TestSample(3, 501, 63, 35).Strength);
        Assert.IsTrue(s.TestSample(3.25, 501, 1, 1, true).Flow);
        Assert.IsTrue(s.TestAway(3.5, 501).Flow);
        Assert.IsTrue(s.TestAway(6, 501).Flow);
    }

    [SetUp]
    public void SetUp()
    {
        actor=UnityEngine.Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        actor.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
        actor.transform.localScale=Vector3.one;
        var rig=actor.GetComponentInChildren<Animator>(true);
        body=actor.AddComponent<BodyPoseCommit>();
        body.Initialize(rig);
        bridge=new ActionChunkBridge(rig,Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile"),
            Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile"));
        Assert.IsTrue(bridge.TryEnableConfigured(0));
        bridge.BindFrame(body.Frame);
        original=bridge.Source;
        // Make a synthetic source whose leg dimensions match this actual
        // avatar. No third-party motion clip or process is required.
        bind=new float[174];
        for (int i=0;i<24;i++) bind[78+4*i]=1;
        H[] legs={ H.Hips,H.LeftUpperLeg,H.LeftLowerLeg,H.LeftFoot,H.LeftToes,
            H.RightUpperLeg,H.RightLowerLeg,H.RightFoot,H.RightToes };
        for (int i=0;i<legs.Length;i++)
        {
            Vector3 p=rig.GetBoneTransform(legs[i]).position;
            bind[6+3*i]=p.z;
            bind[7+3*i]=-p.x;
            bind[8+3*i]=p.y;
        }
    }

    [TearDown]
    public void TearDown()
    {
        pipe?.Dispose();
        if (actor!=null) UnityEngine.Object.DestroyImmediate(actor);
    }

    void Reply(float leftDelta = 0)
    {
        var packet=new float[174*49];
        for (int i=0;i<49;i++)
        {
            Array.Copy(bind,0,packet,i*174,174);
            packet[i*174]=(pipe.RequestedAt+i)*.005f;
            if (i > 0) packet[i*174 + 6 + 17*3] += leftDelta;
        }
        pipe.Complete(packet);
    }

    void StartStream()
    {
        pipe=new M17TestChannel(body,original.Current.Bones,bind);
        Assert.IsFalse(pipe.Warmup());
        Assert.AreSame(original,bridge.Source);
        Reply();
        Assert.IsTrue(pipe.Warmup());
        bridge.SwitchTo(pipe.Source,0);
    }

    void StillReply(float displacement = 0)
    {
        var packet=new float[174*49];
        for(int i=0;i<49;i++)
        {
            Array.Copy(bind,0,packet,i*174,174);
            packet[i*174]=pipe.RequestedX+displacement;
        }
        pipe.Complete(packet);
    }

    sealed class MeasuredLean51 : IPoseLayer
    {
        public float Lean = 9;
        public int Order => 100;
        public void ApplyPose(PoseFrame frame)
        {
            // Apply the same test disturbance to channels the motor must
            // leave alone. These are avatar rotations, never worker samples.
            var rotation = Quaternion.AngleAxis(Lean, Vector3.up);
            foreach (var h in new[] { H.Spine, H.LeftShoulder, H.Head, H.LeftUpperArm, H.LeftHand, H.LeftFoot })
                frame.SetRotation(h, rotation * frame.GetRotation(h));
        }
    }

    [TestCase(false, 2f, "valid", 0f)]
    [TestCase(true, 0f, "valid", 0f)]
    [TestCase(true, 2f, "valid", 1.3f)]
    [TestCase(true, 2f, "fixed-pair", .65f)]
    [TestCase(true, -2f, "valid", -1.3f)]
    [TestCase(true, 20f, "valid", 1.625f)]
    [TestCase(true, 2f, "missing", 0f)]
    [TestCase(true, 2f, "other-avatar", 0f)]
    [TestCase(true, 2f, "invalid-owner", 0f)]
    [TestCase(true, 2f, "interrupted", 1.3f)]
    public void Flow51UsesOnlyConsecutiveCommitsOnceAtTheAcceptedBranch(
        bool enabled, float change, string mode, float expected)
    {
        StartStream();
        int frameNumber = 0;
        if (enabled) pipe.EnableFlow51(body.Frame, () => frameNumber);
        var layer = new MeasuredLean51();
        body.RegisterLayer(layer);
        var source = pipe.Source;
        const float dt = 1f / 30;
        void Present()
        {
            body.CommitPreparedFrame(bridge);
            pipe.ObserveCommitted51(body.Frame);
            frameNumber++;
        }
        for (int i = 0; i < 12; i++) { source.Advance(dt); Present(); }
        pipe.SetGoal(new M18Goal(new M18Plan { Focus = M18Focus.Hand, Side = 1, Reach = .63f }));
        source.Advance(dt);
        Present();
        int at = pipe.RequestedAt;
        Reply();
        for (int i = 0; i < 15 && pipe.Tick < at - 1; i++)
        {
            source.Advance(dt);
            if (mode != "fixed-pair" || pipe.Tick != at - 1) Present();
        }
        Assert.AreEqual(at - 1, pipe.Tick);
        layer.Lean += change;
        source.Advance(dt);
        body.CommitPreparedFrame(bridge);
        if (mode != "missing")
        {
            var frame = mode == "other-avatar" ? new PoseFrame() : body.Frame;
            pipe.ObserveCommitted51(frame, mode != "invalid-owner");
            pipe.ObserveCommitted51(frame, mode != "invalid-owner"); // duplicate is not a second sample
        }
        frameNumber++;
        var chunk = source.Current;
        var prior = (Quaternion[])chunk.Rotations.Clone();
        int spine = Array.IndexOf(chunk.Bones, H.Spine);
        Assert.AreEqual(1, pipe.PlanId);
        source.Advance(dt);
        Assert.AreEqual(2, pipe.PlanId);
        var target = Quaternion.AngleAxis(expected, Vector3.up) * prior[spine];
        Assert.That(Quaternion.Angle(target, chunk.Rotations[spine]), Is.LessThan(.1f));
        Assert.That(chunk.Translation.x, Is.EqualTo(.005f).Within(1e-5f));
        for (int i = 0; i < chunk.Bones.Length; i++)
        {
            if (chunk.Bones[i] == H.Spine || chunk.Bones[i] == H.LeftShoulder) continue;
            Assert.That(Quaternion.Angle(prior[i], chunk.Rotations[i]), Is.LessThan(.1f), chunk.Bones[i].ToString());
        }
        Present();
        if (mode == "interrupted")
        {
            var authority = new BodyControl();
            Assert.IsTrue(authority.TryTakeControl(ControlAuthority.UserDirectCall));
            source.ObserveControl(authority.Current);
            source.Advance(dt);
            Assert.That(Quaternion.Angle(prior[spine], chunk.Rotations[spine]), Is.LessThan(.1f));
            return;
        }
        for (int i = 0; i < 8; i++)
        {
            source.Advance(dt);
            Present();
            if (i >= 3)
                Assert.That(Quaternion.Angle(prior[spine], chunk.Rotations[spine]), Is.LessThan(.1f));
        }
        Assert.AreEqual(2, pipe.PlanId);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ResumeNeverReplaysTheOldMovingPrefix(bool neverSettles)
    {
        StartStream();
        pipe.Suspend();
        bridge.SwitchTo(original, 0);
        Assert.IsFalse(pipe.TryResume(0));
        var packet = new float[174 * 49];
        for (int i = 0; i < 49; i++)
        {
            Array.Copy(bind, 0, packet, i * 174, 174);
            packet[i * 174] = pipe.RequestedX + Mathf.Min(i, 20) * .006f;
            packet[i * 174 + 2] = i < 20 || neverSettles ? 1.3f : 0;
        }
        pipe.Complete(packet);
        if (neverSettles)
        {
            Assert.Throws<InvalidDataException>(() => pipe.TryResume(0));
            Assert.AreSame(original, bridge.Source);
            return;
        }
        Assert.IsTrue(pipe.TryResume(0));
        Assert.Zero(pipe.Tick);
        bridge.SwitchTo(pipe.Source, 0);
        pipe.Source.Advance(.02f);
        Assert.That(pipe.Source.Current.Translation.magnitude, Is.LessThan(.00001f));
        Assert.That(pipe.Source.Current.YawDelta, Is.EqualTo(0).Within(.00001f));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SameTokenHandoffDrainsOldWalkAndResumesFromVisiblePose(bool alreadyReceived)
    {
        StartStream();
        var source=pipe.Source;
        var owner=new BodyControl();
        var walk=new LocomotionIntent(Vector3.right*.36f,90,owner.Current.Epoch);
        Assert.IsTrue(source.Submit(walk));
        source.Advance(.02f);
        Assert.AreEqual("walk",pipe.RequestedOperation);
        if (alreadyReceived)
        {
            Reply();
            source.Advance(.02f);
        }
        for(int i=0;i<6;i++) pipe.Feedback.Observe(Vector2.zero,.1f);
        Assert.IsTrue(pipe.Feedback.Stable);
        int frozen=pipe.Tick;
        pipe.Suspend();
        bridge.SwitchTo(original,0);
        Assert.IsFalse(pipe.Feedback.Stable);
        Assert.IsFalse(source.BodyState.IsValid);
        Assert.IsFalse(source.Submit(walk));
        Assert.IsFalse(pipe.Warmup());
        if (!alreadyReceived)
        {
            Assert.IsFalse(pipe.TryResume(0));
            Assert.AreEqual("walk",pipe.RequestedOperation);
            Reply();
        }
        Assert.IsFalse(pipe.TryResume(0));
        Assert.AreSame(original,bridge.Source);
        Assert.AreEqual(1,pipe.Stale);
        Assert.AreEqual(frozen,pipe.RequestedAt);
        Assert.AreEqual(1,pipe.RequestedParent);
        Assert.AreEqual("hold",pipe.RequestedOperation);
        Assert.That(pipe.RequestedX,Is.EqualTo(.005f*frozen).Within(1e-5f));
        StillReply();
        Assert.IsTrue(pipe.TryResume(0));
        Assert.AreEqual(frozen,pipe.Tick);
        Vector3 seed=original.Current.Hips;
        bridge.SwitchTo(source,0);
        Assert.AreEqual(seed,source.Current.Hips);
        Assert.AreEqual(3,pipe.PlanId);
        Assert.AreEqual(pipe.RequestedGeneration,pipe.PublishedGeneration);
        source.Advance(.02f);
        Assert.That(source.Current.Translation.magnitude,Is.LessThan(.00001f));
        Assert.That(source.BodyState.LinearVelocity.Value.magnitude,Is.LessThan(.00001f));
    }

    [Test]
    public void NewAuthorityAndOrientationRevokePreparedResumeWithoutRevivingWrist()
    {
        StartStream();
        pipe.SetGoal(new M18Goal(new M18Plan { Focus=M18Focus.Object, Side=1, Reach=.73f }));
        pipe.Source.Advance(.02f);
        Assert.AreEqual(1,pipe.RequestedSide);
        pipe.Suspend();
        bridge.SwitchTo(original,0);
        Reply();
        Assert.IsFalse(pipe.TryResume(12));
        Assert.AreEqual(0,pipe.RequestedSide);
        Assert.AreEqual(-12f,pipe.RequestedYaw);
        StillReply();
        Assert.IsFalse(pipe.TryResume(0));
        Assert.AreEqual(0f,pipe.RequestedYaw);
        StillReply();
        var owner=new BodyControl();
        Assert.IsTrue(owner.TryTakeControl(ControlAuthority.UserDirectCall));
        pipe.Source.ObserveControl(owner.Current);
        Assert.IsFalse(pipe.TryResume(0));
        Assert.AreEqual(3,pipe.Stale);
        Assert.AreSame(original,bridge.Source);
        Assert.IsFalse(pipe.InFlight);
        Assert.IsTrue(owner.TryRelease(owner.Current));
        pipe.Source.ObserveControl(owner.Current);
        Assert.IsFalse(pipe.TryResume(0));
        Assert.IsFalse(pipe.InFlight);
        Assert.IsTrue(owner.TryCompleteRecovery(owner.Current));
        pipe.Source.ObserveControl(owner.Current);
        Assert.IsFalse(pipe.TryResume(0));
        Assert.AreEqual(0,pipe.RequestedSide);
        StillReply();
        Assert.IsTrue(pipe.TryResume(0));
        bridge.SwitchTo(pipe.Source,0);
        Assert.AreEqual(owner.Current.Epoch,pipe.Source.Current.ControlEpoch);
        Assert.AreEqual(5,pipe.PlanId);
    }

    [Test]
    public void DiscontinuousResumePacketCannotTakeOverTheLastGoodProvider()
    {
        StartStream();
        pipe.Suspend();
        bridge.SwitchTo(original,0);
        Assert.IsFalse(pipe.TryResume(0));
        StillReply(.04f);
        Assert.Throws<InvalidDataException>(()=>pipe.TryResume(0));
        Assert.AreSame(original,bridge.Source);
        Assert.AreEqual(1,pipe.PlanId);
    }

    [Test]
    public void PlantedWeightMovesHipsWithoutAdvancingTheDesktop()
    {
        StartStream();
        var source=pipe.Source;
        for(int i=0;i<20;i++) source.Advance(.02f);
        float oldHip=source.Current.Hips.x;
        for(int i=0;i<3;i++)
        {
            pipe.Balance.Observe(Vector3.zero,.1f*Vector3.right,.1f*Vector3.left,.25f);
            pipe.Balance.Update(true,true,0,0,false,0);
        }
        Assert.IsTrue(pipe.Balance.Eligible);
        for(int i=0;i<8;i++)
        {
            source.Advance(.02f);
            Assert.That(source.Current.Translation.x,Is.EqualTo(0f).Within(.00001f));
        }
        Assert.That(source.Current.Hips.x-oldHip,Is.EqualTo(-.024f).Within(.0001f));
        Assert.That(source.BodyState.LinearVelocity.Value.x,Is.EqualTo(.15f).Within(.0001f));
        pipe.Balance.Update(false,false,0,0,false,0);
        float previous=source.Current.Hips.x;
        source.Advance(.02f);
        float dx=source.Current.Translation.x;
        Assert.That(dx,Is.InRange(.003f,.0051f),"No catch-up step on release");
        Assert.That(source.Current.Hips.x-previous-dx,Is.EqualTo(-.003f).Within(.0001f));
    }

    [Test]
    public void RawClockIsInterpolatedOnceAndDoesNotMoveOverlayRoot()
    {
        StartStream();
        var source=pipe.Source;
        float total=0;
        for (int i=0;i<25;i++)
        {
            source.Advance(.02f);
            total+=source.Current.Translation.x;
            body.CommitPreparedFrame(bridge);
        }
        Assert.AreEqual(15,pipe.Tick);
        Assert.That(total,Is.EqualTo(.075f).Within(.00001f));
        Assert.IsTrue(source.BodyState.IsValid);
        Assert.That(source.BodyState.LinearVelocity.Value.x,Is.EqualTo(.15f).Within(.0001f));
        Assert.IsNull(source.BodyState.Support);
        Assert.That(actor.transform.position.magnitude,Is.LessThan(.0001f));
        Assert.That(body.Rig.GetBoneTransform(H.Hips).position.x,
            Is.EqualTo(-bind[7]).Within(.0001f),"Planar travel was applied twice");
    }

    [Test]
    public void M19ReservesTimeForAReplacementAfterDiscardingARenewal()
    {
        StartStream();
        pipe.EnableResponseReserve();
        for (int i=0; i<40 && !pipe.InFlight; ++i) pipe.Source.Advance(1f/30);
        Assert.IsTrue(pipe.InFlight);
        Assert.LessOrEqual(pipe.Tick, 16);
        int before = pipe.Tick;
        pipe.SetGoal(new M18Goal(new M18Plan { Focus = M18Focus.Object, Side = -1, Reach = .67f }));
        for (int i=0; i<13; ++i) pipe.Source.Advance(1f/30);
        Reply();
        pipe.Source.Advance(1f/30);
        Assert.IsTrue(pipe.InFlight);
        Assert.AreEqual(-1, pipe.RequestedSide);
        Assert.AreEqual(1, pipe.Stale);
        Assert.Greater(pipe.RequestedAt, before + 13);
        Reply();
        for (int i=0; i<17; ++i) pipe.Source.Advance(1f/30);
        Assert.AreEqual(3, pipe.PlanId);
        Assert.AreEqual(pipe.RequestedGeneration, pipe.PublishedGeneration);
    }

    [Test]
    public void SelfObservationLeavesSpaceForFingertipsAtAnyScale()
    {
        var p=new M18Plan { Focus=M18Focus.Hand, Look=M18Focus.Hand, Reach=.84f, Lift=.72f };
        float high=M18Goal.ViewingLift(p,.16f,.5f,.14f);
        Assert.Less(high,p.Lift);
        Assert.AreEqual(high,M18Goal.ViewingLift(p,.32f,1,.28f),.001f);
        Assert.Less(M18Goal.ViewingLift(p,.16f,.5f,.18f),high);
        Assert.AreEqual(p.Lift,M18Goal.ViewingLift(p,0,.5f,.18f));
        p.Look=M18Focus.Object;
        Assert.AreEqual(p.Lift,M18Goal.ViewingLift(p,.16f,.5f,.18f));
    }

    [TestCase(.38f, 32f, true)]
    [TestCase(0f, -57f, true)]
    [TestCase(.38f, 32f, false)]
    [TestCase(0f, -57f, false)]
    public void PortableEffortTravelsWithoutSendingPlantedConstraints(float speed, float yaw, bool portable)
    {
        StartStream();
        var owner=new BodyControl();
        var plan=new M18Plan { Focus=M18Focus.Hand, Carrying=portable, Side=1,
            Reach=.69f, Pair=.82f, Bend=.28f, Incline=.34f };
        pipe.SetGoal(new M18Goal(plan));
        pipe.Source.Advance(.02f);
        Assert.AreEqual(portable, pipe.Carries);
        Reply();
        for (int i=0;i<16 && pipe.PlanId==1;i++) pipe.Source.Advance(1f/30);
        Assert.Greater(pipe.PlanId,1);
        Assert.IsTrue(pipe.Source.Submit(new LocomotionIntent(Vector3.right*speed,yaw,owner.Current.Epoch)));
        pipe.SetGoal(new M18Goal(plan));
        pipe.Source.Advance(1f/30);
        Assert.AreEqual(portable, pipe.Carries);
        Assert.Zero(pipe.RequestedReach);
        Assert.AreEqual(speed>0 ? "walk" : "face", pipe.RequestedOperation);
        Reply();
        Assert.IsTrue(owner.TryTakeControl(ControlAuthority.UserDirectCall));
        pipe.Source.ObserveControl(owner.Current);
        pipe.Source.Advance(1f/30);
        Assert.IsFalse(pipe.Carries);
        Assert.Zero(pipe.RequestedReach);
    }

    [Test]
    public void DirectCallDiscardsPendingWalkAndAcknowledgesOnlyNewPlan()
    {
        StartStream();
        var owner=new BodyControl();
        var source=pipe.Source;
        var walk=new LocomotionIntent(Vector3.right*.36f,90,owner.Current.Epoch);
        Assert.IsTrue(source.Submit(walk));
        source.Advance(.02f);
        Reply();
        Assert.IsTrue(owner.TryTakeControl(ControlAuthority.UserDirectCall));
        source.ObserveControl(owner.Current);
        Assert.IsFalse(source.Submit(walk));
        source.Advance(.02f);
        Assert.AreEqual(1,pipe.Stale);
        Assert.AreEqual(1,pipe.PlanId);
        Reply();
        for (int i=0;i<9;i++) source.Advance(.02f);
        Assert.AreEqual(3,pipe.PlanId);
        Assert.AreEqual(owner.Current.Epoch,source.Current.ControlEpoch);
    }

    [Test]
    public void HandGoalCanBeWithdrawnBeforeTheWorkerResponds()
    {
        StartStream();
        var goal = new M18Goal(new M18Plan { Focus = M18Focus.Hand, Side = 1, Reach = .65f });
        pipe.SetGoal(goal);
        pipe.Source.Advance(.02f);
        Assert.AreEqual(1, pipe.RequestedSide);
        Assert.AreEqual(.65f, pipe.RequestedReach);
        pipe.SetGoal(default);
        Reply();
        pipe.Source.Advance(.02f);
        Assert.AreEqual(1, pipe.Stale);
        Assert.AreEqual(1, pipe.PlanId);
        Assert.AreEqual(0, pipe.RequestedSide);
        Assert.AreEqual(0, pipe.RequestedReach);
        Reply();
        for (int i = 0; i < 9; ++i) pipe.Source.Advance(.02f);
        Assert.AreEqual(3, pipe.PlanId);
        Assert.IsNull(pipe.Source.BodyState.Support);
    }

    [Test]
    public void SmallFluctuationsDoNotStarveAMovingPrediction()
    {
        StartStream();
        var plan = new M18Plan { Focus = M18Focus.Cue, Side = -1, Reach = .7f };
        pipe.SetGoal(new M18Goal(plan));
        pipe.Source.Advance(.02f);
        plan.Reach += .025f;
        plan.Spread = .035f;
        pipe.SetGoal(new M18Goal(plan));
        Reply();
        int at = pipe.RequestedAt;
        for (int i = 0; i < 18 && pipe.Tick <= at; ++i) pipe.Source.Advance(.02f);
        Assert.Greater(pipe.Tick, at);
        Assert.AreEqual(2, pipe.PlanId);
        Assert.AreEqual(0, pipe.Stale);
        Assert.IsFalse(pipe.InFlight);
    }

    [Test]
    public void NewGoalIsNotCreditedUntilItsBranchIsDisplayed()
    {
        StartStream();
        var plan = new M18Plan { Focus = M18Focus.Object, Side = -1, Reach = .79f };
        pipe.SetGoal(new M18Goal(plan));
        int first = pipe.RequestedGeneration;
        pipe.Source.Advance(.02f);
        plan.Pair = .75f;
        pipe.SetGoal(new M18Goal(plan));
        int revised = pipe.RequestedGeneration;
        Assert.Greater(revised, first);
        Reply();
        pipe.Source.Advance(.02f);
        Assert.AreEqual(1, pipe.Stale);
        Assert.Less(pipe.PublishedGeneration, first);
        Reply();
        int at = pipe.RequestedAt;
        for (int i = 0; i < 16 && pipe.Tick <= at; ++i)
        {
            pipe.Source.Advance(.02f);
            Assert.AreNotEqual(first, pipe.PublishedGeneration);
        }
        Assert.AreEqual(revised, pipe.PublishedGeneration);
    }

    [Test]
    public void MeasuresOnlyTheNewWristDuringTheCommonHorizon()
    {
        StartStream();
        Assert.AreEqual(-1, pipe.LeftDivergenceMm);
        pipe.SetGoal(new M18Goal(new M18Plan { Focus = M18Focus.Hand, Side = 1, Reach = .63f }));
        pipe.Source.Advance(.02f);
        Reply(.03f);
        for (int i = 0; i < 16; ++i) pipe.Source.Advance(.02f);
        Assert.That(pipe.LeftDivergenceMm, Is.EqualTo(30f).Within(.01f));
        Assert.That(pipe.RightDivergenceMm, Is.Zero);
        for (int i = 0; i < 52 && !pipe.InFlight; ++i) pipe.Source.Advance(.02f);
        Assert.IsTrue(pipe.InFlight);
        Reply();
        for (int i = 0; i < 17; ++i) pipe.Source.Advance(.02f);
        Assert.AreEqual(-1, pipe.LeftDivergenceMm);
    }

    [Test]
    public void WorkerTimeoutAllowsReturnToMatchingWithLastGoodPose()
    {
        StartStream();
        Assert.Throws<TimeoutException>(() => {
            for (int i=0;i<100;i++) pipe.Source.Advance(.02f);
        });
        Assert.AreEqual(BackendStatus.Faulted,pipe.Source.Status);
        Vector3 last=pipe.Source.Current.Hips;
        bridge.SwitchTo(original,pipe.Source.Current.Yaw);
        Assert.AreSame(original,bridge.Source);
        Assert.That(Vector3.Distance(last,original.Current.Hips),Is.LessThan(.0001f));
    }

    int ReachDailyBranch()
    {
        StartStream();
        pipe.EnableDailyRecovery();
        for (int i=0; i<48 && !pipe.InFlight; i++) pipe.Source.Advance(1f/30);
        Assert.IsTrue(pipe.InFlight);
        int at = pipe.RequestedAt;
        Assert.That(at, Is.InRange(pipe.Tick, 47));
        for (int i=0; i<48 && pipe.Tick<at; i++) pipe.Source.Advance(1f/30);
        Assert.AreEqual(at, pipe.Tick);
        return at;
    }

    [Test]
    public void DailyShortDelayDoesNotRepeatTravelOrCatchUpAfterTheReply()
    {
        int at = ReachDailyBranch();
        var source = pipe.Source;
        for (int i=0; i<4; i++)
        {
            source.Advance(1f/30);
            Assert.AreEqual(at, pipe.Tick);
            Assert.AreEqual(1, pipe.PlanId);
            Assert.AreEqual(Vector3.zero, source.Current.Translation);
            Assert.AreEqual(Vector3.zero, source.BodyState.LinearVelocity.Value);
            Assert.IsFalse(pipe.YieldToMatching);
        }
        Assert.AreEqual(1, pipe.Late);
        Reply();
        Assert.IsFalse(pipe.Presented());
        source.Advance(1f/30);
        Assert.AreEqual(2, pipe.PlanId);
        Assert.AreEqual(at+1, pipe.Tick);
        Assert.That(source.Current.Translation.x, Is.EqualTo(.005f).Within(1e-5f));
        Assert.Zero(pipe.Recovered);
        body.CommitPreparedFrame(bridge);
        Assert.IsTrue(pipe.Presented());
        Assert.IsFalse(pipe.Presented());
        Assert.AreEqual(1, pipe.Recovered);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DailyWaitYieldsImmediatelyToANewGoalOrDirectCall(bool call)
    {
        int at = ReachDailyBranch();
        pipe.Source.Advance(.02f);
        var owner = new BodyControl();
        if (call)
        {
            Assert.IsTrue(owner.TryTakeControl(ControlAuthority.UserDirectCall));
            pipe.Source.ObserveControl(owner.Current);
        }
        else pipe.SetGoal(new M18Goal(new M18Plan { Focus=M18Focus.Hand, Side=1, Reach=.65f }));
        Reply();
        pipe.Source.Advance(1f/30);
        Assert.Greater(pipe.Tick, at);
        Assert.AreEqual(1, pipe.Stale);
        Assert.AreEqual(1, pipe.PlanId);
        Assert.AreEqual(1, pipe.RequestedParent);
        Assert.AreEqual(call ? "face" : "hold", pipe.RequestedOperation);
        Assert.AreEqual(call ? 0 : 1, pipe.RequestedSide);
        Assert.IsFalse(pipe.Presented());
        Reply();
        for (int i=0; i<16 && pipe.PlanId==1; i++) pipe.Source.Advance(1f/30);
        Assert.AreEqual(3, pipe.PlanId);
        Assert.AreEqual(owner.Current.Epoch, pipe.Source.Current.ControlEpoch);
        Assert.AreEqual(pipe.RequestedGeneration, pipe.PublishedGeneration);
    }

    [Test]
    public void DailyGraceEndsBeforeTheParentAndDoesNotAcceptAMissedBranch()
    {
        int at = ReachDailyBranch();
        for (int i=0; i<7; i++) pipe.Source.Advance(1f/30);
        Assert.Greater(pipe.Tick, at);
        Reply();
        pipe.Source.Advance(1f/30);
        Assert.AreEqual(1, pipe.PlanId);
        Assert.AreEqual(1, pipe.Late);
        Assert.IsFalse(pipe.Degraded);
        Assert.IsTrue(pipe.InFlight);
        Assert.Greater(pipe.RequestedAt, pipe.Tick);
        Reply();
        for (int i=0; i<16 && pipe.PlanId==1; i++) pipe.Source.Advance(1f/30);
        Assert.AreEqual(3, pipe.PlanId);
        Assert.IsTrue(pipe.Presented());
    }

    [Test]
    public void DailyMovingCommandHasAShorterWaitThanAQuietRenewal()
    {
        StartStream();
        pipe.EnableDailyRecovery();
        var source = pipe.Source;
        Assert.IsTrue(source.Submit(new LocomotionIntent(Vector3.right*.36f,90,0)));
        source.Advance(1f/30);
        int at = pipe.RequestedAt;
        for (int i=0; i<12 && pipe.Tick<at; i++) source.Advance(1f/30);
        Assert.AreEqual(at, pipe.Tick);
        for (int i=0; i<2; i++) source.Advance(1f/30);
        Assert.AreEqual(at, pipe.Tick);
        source.Advance(1f/30);
        Assert.Greater(pipe.Tick, at);
        Assert.IsFalse(pipe.Degraded);
    }

    [Test]
    public void DailyChangingFacingCannotCreateAResumeRequestEveryStep()
    {
        StartStream();
        pipe.EnableDailyRecovery();
        pipe.Suspend();
        bridge.SwitchTo(original,0);
        Assert.IsFalse(pipe.TryResume(0));
        StillReply();
        for (int i=0; i<20; i++) Assert.IsFalse(pipe.TryResume(12));
        Assert.IsFalse(pipe.InFlight);
        Assert.AreEqual(1, pipe.Stale);
        pipe.Elapse(.25);
        Assert.IsFalse(pipe.TryResume(12));
        Assert.IsTrue(pipe.InFlight);
        Assert.AreEqual(-12, pipe.RequestedYaw);
        Assert.Zero(pipe.RequestedReach);
        Assert.AreSame(original, bridge.Source);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DailyExhaustionAndInsufficientLeadUseOneNeutralResume(bool arrivesNearEnd)
    {
        ReachDailyBranch();
        var source = pipe.Source;
        for (int i=0; i<48 && pipe.Tick<47; i++) source.Advance(1f/30);
        Assert.AreEqual(47, pipe.Tick);
        if (arrivesNearEnd) Reply();
        for (int i=0; i<3 && !pipe.YieldToMatching; i++) source.Advance(1f/30);
        Assert.IsTrue(pipe.YieldToMatching);
        Assert.IsTrue(pipe.Degraded);
        Assert.AreEqual(BackendStatus.Ready, source.Status);
        Assert.IsFalse(source.BodyState.IsValid);
        Assert.AreEqual(Vector3.zero, source.Current.Translation);
        int frozen = pipe.Tick;
        Vector3 last = source.Current.Hips;
        pipe.Suspend();
        bridge.SwitchTo(original,0);
        Assert.That(Vector3.Distance(last, original.Current.Hips), Is.LessThan(.0001f));
        if (!arrivesNearEnd) Reply();
        for (int i=0; i<30; i++) Assert.IsFalse(pipe.TryResume(0));
        Assert.IsFalse(pipe.InFlight);
        pipe.Elapse(.75);
        Assert.IsFalse(pipe.TryResume(0));
        Assert.AreEqual(frozen, pipe.RequestedAt);
        Assert.AreEqual("hold", pipe.RequestedOperation);
        Assert.AreEqual(1, pipe.RequestedParent);
        Assert.Zero(pipe.RequestedSide);
        StillReply();
        Assert.IsTrue(pipe.TryResume(0));
        bridge.SwitchTo(source,0);
        Assert.IsFalse(pipe.Presented());
        Assert.IsTrue(pipe.Degraded);
        source.Advance(.02f);
        Assert.That(source.Current.Translation.magnitude, Is.LessThan(1e-5f));
        Assert.AreEqual(3, pipe.PlanId);
        Assert.AreEqual(pipe.RequestedGeneration, pipe.PublishedGeneration);
        body.CommitPreparedFrame(bridge);
        Assert.IsTrue(pipe.Presented());
        Assert.AreEqual(1, pipe.Recovered);
        Assert.IsFalse(pipe.Degraded);
    }

    [Test]
    public void DailyParkedResponseExpiresEvenIfTheSourceTickHasNotPassed()
    {
        StartStream();
        pipe.EnableDailyRecovery();
        pipe.SetGoal(new M18Goal(new M18Plan { Focus=M18Focus.Hand, Side=-1, Reach=.77f }));
        pipe.Source.Advance(.02f);
        Reply();
        pipe.Source.Advance(.02f);
        Assert.IsFalse(pipe.InFlight);
        pipe.Elapse(2);
        pipe.Source.Advance(.02f);
        Assert.IsTrue(pipe.YieldToMatching);
        pipe.Suspend();
        bridge.SwitchTo(original,0);
        Assert.AreEqual(1, pipe.Stale);
        Assert.AreEqual(1, pipe.PlanId);
        pipe.Elapse(1);
        Assert.IsFalse(pipe.TryResume(0));
        Assert.Zero(pipe.RequestedReach);
        Assert.Zero(pipe.RequestedSide);
    }

    [Test]
    public void DailyExpiredReentryBacksOffThenStopsWithoutPublishing()
    {
        ReachDailyBranch();
        pipe.Elapse(2);
        pipe.Source.Advance(.02f);
        Assert.IsTrue(pipe.YieldToMatching);
        pipe.Suspend();
        bridge.SwitchTo(original,0);
        Reply();
        foreach (double delay in new[] { .75, 2, 6 })
        {
            pipe.Elapse(delay - .1);
            for (int i=0; i<30; ++i) Assert.IsFalse(pipe.TryResume(0));
            Assert.IsFalse(pipe.InFlight);
            pipe.Elapse(.11);
            Assert.IsFalse(pipe.TryResume(0));
            Assert.IsTrue(pipe.InFlight);
            StillReply();
            pipe.Elapse(1.3);
            if (delay == 6) Assert.Throws<TimeoutException>(() => pipe.TryResume(0));
            else Assert.IsFalse(pipe.TryResume(0));
            Assert.IsFalse(pipe.InFlight);
            Assert.AreSame(original, bridge.Source);
            Assert.AreEqual(1, pipe.PlanId);
            Assert.Zero(pipe.Recovered);
        }
        Assert.AreEqual(BackendStatus.Faulted, pipe.Source.Status);
        Assert.AreEqual(4, pipe.Late);
        Assert.IsTrue(pipe.Degraded);
    }

    [Test]
    public void DailyRecoveryDoesNotMaskDiscontinuity()
    {
        ReachDailyBranch();
        pipe.Source.Advance(.02f);
        StillReply(.25f);
        Assert.Throws<InvalidDataException>(() => pipe.Source.Advance(1f/30));
        Assert.AreEqual(BackendStatus.Faulted, pipe.Source.Status);
        Assert.AreEqual(1, pipe.PlanId);
        Assert.Zero(pipe.Recovered);
    }

    [Test]
    public void InvalidCalibrationNeverTakesOver()
    {
        pipe=new M17TestChannel(body,original.Current.Bones,new float[174]);
        Assert.Throws<InvalidDataException>(()=>pipe.Warmup());
        Assert.AreSame(original,bridge.Source);
    }
}
