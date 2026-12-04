using System;
using System.IO;
using System.Reflection;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M4;
using FuXuanPet.Core.Perception;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class PerchRtosRegressionTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void EmotionHasTwoHourHalfLifeForAllFourChannels()
    {
        var emotion = new EmotionState { valence = 1f, arousal = .9f, warmth = -.5f, energy = .1f };
        Assert.That(emotion.decayHalfLife, Is.EqualTo(7200f));
        emotion.TickDecay(0f);
        emotion.TickDecay(7200f);
        Assert.That(emotion.valence, Is.EqualTo(.65f).Within(1e-6f));
        Assert.That(emotion.arousal, Is.EqualTo(.6f).Within(1e-6f));
        Assert.That(emotion.warmth, Is.EqualTo(-.1f).Within(1e-6f));
        Assert.That(emotion.energy, Is.EqualTo(.3f).Within(1e-6f));
        emotion.TickDecay(14400f);
        Assert.That(emotion.valence, Is.EqualTo(.475f).Within(1e-6f));
    }

    [Test]
    public void EmotionDecayDoesNotDependOnTickSizeOrAcceptInvalidTime()
    {
        var coarse = new EmotionState { valence = .9f };
        var fine = new EmotionState { valence = .9f };
        coarse.TickDecay(0f);
        fine.TickDecay(0f);
        coarse.TickDecay(14400f);
        for (int second = 60; second <= 14400; second += 60) fine.TickDecay(second);
        Assert.That(fine.valence, Is.EqualTo(coarse.valence).Within(1e-5f));
        fine.TickDecay(float.NaN);
        fine.TickDecay(float.PositiveInfinity);
        fine.TickDecay(100f);
        Assert.That(fine.valence, Is.EqualTo(coarse.valence).Within(1e-5f));
        fine.TickDecay(21600f);
        Assert.That(fine.valence, Is.EqualTo(.375f).Within(1e-5f));
    }

    [Test]
    public void PersonalityHalvesFiveTraitsInFiveDaysWithoutErasingRelationship()
    {
        WithPersonality(manager =>
        {
            DateTime now = new DateTime(2026, 12, 4, 12, 0, 0);
            var data = new PersonalityData
            {
                lastInteractionDate = now.AddDays(-5).ToString("O"),
                totalInteractions = 64,
                traits = new PersonalityTraits { diligence = .9f, warmth = .2f, playfulness = .1f, confidence = .9f, curiosity = 1f },
                relationship = new RelationshipState { trust = .8f, intimacy = .7f, familiarity = .9f }
            };
            Set(manager, "_data", data);
            Invoke(manager, "ApplyMultiDayBaselineDecay", now);
            Assert.That(manager.Traits.diligence, Is.EqualTo(.7f).Within(1e-6f));
            Assert.That(manager.Traits.warmth, Is.EqualTo(.4f).Within(1e-6f));
            Assert.That(manager.Traits.playfulness, Is.EqualTo(.3f).Within(1e-6f));
            Assert.That(manager.Traits.confidence, Is.EqualTo(.7f).Within(1e-6f));
            Assert.That(manager.Traits.curiosity, Is.EqualTo(.8f).Within(1e-6f));
            Assert.That(manager.Relationship.intimacy, Is.EqualTo(.7f));
            Assert.That(manager.Relationship.trust, Is.EqualTo(.8f));
            Assert.That(manager.Relationship.familiarity, Is.EqualTo(.9f));
            Assert.That(manager.TotalInteractions, Is.EqualTo(64));
            Assert.That(data.lastInteractionDate, Is.EqualTo(now.AddDays(-5).ToString("O")));
            Invoke(manager, "ApplyMultiDayBaselineDecay", now);
            Assert.That(manager.Traits.diligence, Is.EqualTo(.7f).Within(1e-6f));
            Invoke(manager, "ApplyMultiDayBaselineDecay", now.AddDays(5));
            Assert.That(manager.Traits.diligence, Is.EqualTo(.6f).Within(1e-6f));
        });
    }

    [Test]
    public void SavingAndReloadingAnAlreadyDecayedPersonalityDoesNotChargeTheSameDays()
    {
        string priorRoot = Environment.GetEnvironmentVariable("FU_XUAN_DATA");
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Temp", "opencode", "fuxuan_rtos_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, ".test_mode"), "");
        try
        {
            Environment.SetEnvironmentVariable("FU_XUAN_DATA", root);
            DateTime now = DateTime.Now;
            WithPersonality(first =>
            {
                var data = new PersonalityData { lastInteractionDate = now.AddDays(-5).ToString("O") };
                data.traits.diligence = .9f;
                Set(first, "_data", data);
                Invoke(first, "ApplyMultiDayBaselineDecay", now);
                first.Save();
            });
            WithPersonality(second =>
            {
                second.Load();
                Assert.That(second.Traits.diligence, Is.EqualTo(.7f).Within(1e-5f));
                Invoke(second, "ApplyMultiDayBaselineDecay", now.AddDays(5));
                Assert.That(second.Traits.diligence, Is.EqualTo(.6f).Within(1e-5f));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("FU_XUAN_DATA", priorRoot);
            Directory.Delete(root, true);
        }
    }

    [TestCase("not-a-date")]
    [TestCase("2027-01-01T00:00:00")]
    [TestCase("")]
    public void MissingInvalidAndFutureInteractionDatesDoNotAmplifyTraits(string date)
    {
        WithPersonality(manager =>
        {
            var data = new PersonalityData { lastInteractionDate = date };
            data.traits.diligence = .9f;
            Set(manager, "_data", data);
            Invoke(manager, "ApplyMultiDayBaselineDecay", new DateTime(2026, 12, 4));
            Assert.That(manager.Traits.diligence, Is.EqualTo(.9f));
        });
    }

    [TestCase(0f, 0f)]
    [TestCase(1f, 1f)]
    public void QuietSeatedHandsStayNearThighsAndLiveBiasRemainsBounded(float energy, float pulse)
    {
        WithRig((body, bridge) =>
        {
            body.CommitPreparedFrame(bridge);
            float height = Position(body.Frame, HumanBodyBones.Head).y - body.transform.position.y;
            var pose = new PerchPoseSource(body.transform, body.Rig, Vector3.forward, variationSeed: 17);
            pose.SetLiveBias(energy, .5f, pulse, activityOwnsAttention: true);
            Assert.That(pose.Start(CompanionActivity.PerchRest), Is.True);
            pose.Advance(1.1f);
            body.CommitPreparedFrame(pose);
            Quaternion lastHead = body.Frame.WorldRotation(HumanBodyBones.Head);
            Quaternion initialHead = lastHead;
            float largestStep = 0f;
            float largestExcursion = 0f;
            for (int tick = 0; tick < 180; tick++)
            {
                pose.Advance(1f / 30f);
                body.CommitPreparedFrame(pose);
                foreach (bool left in new[] { true, false })
                {
                    var thigh = left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg;
                    var knee = left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg;
                    var hand = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
                    Vector3 lap = Vector3.Lerp(Position(body.Frame, thigh), Position(body.Frame, knee), .46f);
                    Vector3 wrist = Position(body.Frame, hand);
                    Assert.That((wrist.y - lap.y) / height, Is.InRange(-.02f, .065f), $"{hand} must rest on the lap.");
                    Assert.That(Vector3.Distance(wrist, lap) / height, Is.LessThan(.13f));
                }
                Quaternion head = body.Frame.WorldRotation(HumanBodyBones.Head);
                largestStep = Mathf.Max(largestStep, Quaternion.Angle(head, lastHead));
                largestExcursion = Mathf.Max(largestExcursion, Quaternion.Angle(head, initialHead));
                lastHead = head;
                Assert.That(body.Frame.LeftFootContact, Is.Zero);
                Assert.That(body.Frame.RightFootContact, Is.Zero);
            }
            Assert.That(largestStep, Is.LessThan(2f), "Head motion must remain continuous at 30 Hz.");
            Assert.That(largestExcursion, Is.InRange(.1f, 12f), "Live motion must remain visible within a quiet physiological range.");
        });
    }

    [Test]
    public void RuntimeScaledSeatTransitionRemainsSlowerThanTheOneSecondSourceContract()
    {
        WithRig((body, bridge) =>
        {
            body.CommitPreparedFrame(bridge);
            var direct = new PerchPoseSource(body.transform, body.Rig, Vector3.forward);
            direct.Start(CompanionActivity.PerchRest);
            direct.Advance(.99f);
            Assert.That(direct.Phase, Is.EqualTo(PerchPhase.Enter));
            direct.Advance(.02f);
            Assert.That(direct.Phase, Is.EqualTo(PerchPhase.Loop));

            var slowed = new PerchPoseSource(body.transform, body.Rig, Vector3.forward);
            slowed.Start(CompanionActivity.PerchRest);
            for (int frame = 0; frame < 90; frame++) slowed.Advance(.58f / 60f);
            Assert.That(slowed.Phase, Is.EqualTo(PerchPhase.Enter));
            for (int frame = 0; frame < 15; frame++) slowed.Advance(.58f / 60f);
            Assert.That(slowed.Phase, Is.EqualTo(PerchPhase.Loop));
            slowed.Exit();
            for (int frame = 0; frame < 90; frame++) slowed.Advance(.66f / 60f);
            Assert.That(slowed.Phase, Is.EqualTo(PerchPhase.Exit));
            for (int frame = 0; frame < 3; frame++) slowed.Advance(.66f / 60f);
            Assert.That(slowed.Phase, Is.EqualTo(PerchPhase.Handoff));
        });
    }

    [TestCase(false, 0, false, 0d, true)]
    [TestCase(false, 2, false, 0d, false)]
    [TestCase(true, 0, false, 0d, false)]
    [TestCase(false, 0, true, 0d, false)]
    [TestCase(false, 0, false, 2d, false)]
    public void AmbientObservationRejectsTypingFlowPrivacyAndStaleSnapshots(bool flow, int keys, bool privacy, double age, bool allowed)
    {
        var geometry = new DesktopGeometry(new DesktopRect(0, 0, 1920, 1080), 1920, 1080);
        var world = new WorldStateSnapshot(DateTime.UtcNow.AddSeconds(-age), privacy, ApertureMode.Companion,
            null, Array.Empty<VisibleDesktopWindow>(), default, new InputRhythm(100, 200, 0, 0, keys, false, flow),
            Array.Empty<RadarHotspot>(), geometry, false);
        MethodInfo canObserve = typeof(Model3DRenderer).GetMethod("CanObserveNonRadar", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(canObserve.Invoke(null, new object[] { world }), Is.EqualTo(allowed));
        Assert.That(canObserve.Invoke(null, new object[] { null }), Is.False);
    }

    [Test]
    public void HeadBubbleAnchorTracksProjectedHeadAndRejectsUnavailableOrBehindCameraHeads()
    {
        var host = new GameObject("RTOS anchor test");
        host.SetActive(false);
        var renderer = host.AddComponent<Model3DRenderer>();
        var model = new GameObject("anchor head");
        var cameraHost = new GameObject("anchor camera");
        var camera = cameraHost.AddComponent<Camera>();
        camera.orthographic = true;
        camera.orthographicSize = 2f;
        camera.aspect = 1f;
        camera.transform.position = new Vector3(0f, 0f, -5f);
        try
        {
            object[] output = { Vector2.zero };
            Assert.That(Invoke(renderer, "TryGetHeadBubbleAnchor", output), Is.False);
            Set(renderer, "_modelRoot", model);
            Set(renderer, "_loaded", true);
            Set(renderer, "_overlayOwnerActive", true);
            Set(renderer, "_overlayCamera", camera);
            Set(renderer, "_dialogueHead", model.transform);
            Set(renderer, "_overlayDrawRect", new Rect(100f, 200f, 400f, 400f));
            Assert.That(Invoke(renderer, "TryGetHeadBubbleAnchor", output), Is.True);
            Vector2 standing = (Vector2)output[0];
            model.transform.position += Vector3.down * .4f;
            Assert.That(Invoke(renderer, "TryGetHeadBubbleAnchor", output), Is.True);
            Vector2 seated = (Vector2)output[0];
            Assert.That(seated.x, Is.EqualTo(standing.x).Within(.001f));
            Assert.That(seated.y - standing.y, Is.EqualTo(40f).Within(.01f));
            model.transform.position = new Vector3(0f, 0f, -6f);
            Assert.That(Invoke(renderer, "TryGetHeadBubbleAnchor", output), Is.False);
            model.transform.position = Vector3.zero;
            Set(renderer, "_dialogueHead", null);
            Assert.That(Invoke(renderer, "TryGetHeadBubbleAnchor", output), Is.False);
        }
        finally
        {
            Set(renderer, "_modelRoot", null);
            Set(renderer, "_overlayCamera", null);
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(model);
            Object.DestroyImmediate(cameraHost);
        }
    }

    private static void WithPersonality(Action<PersonalityManager> run)
    {
        var host = new GameObject("RTOS personality test");
        host.SetActive(false);
        try { run(host.AddComponent<PersonalityManager>()); }
        finally { Object.DestroyImmediate(host); }
    }

    private static void WithRig(Action<BodyPoseCommit, ActionChunkBridge> run)
    {
        var prefab = Resources.Load<GameObject>("FuXuan_Official");
        Assert.That(prefab, Is.Not.Null, "The official local rig is required for physical regression.");
        var model = Object.Instantiate(prefab);
        try
        {
            var animator = model.GetComponentInChildren<Animator>(true);
            var body = model.AddComponent<BodyPoseCommit>();
            body.Initialize(animator);
            var brain = new ActionChunkBridge(animator, Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile"),
                Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile"));
            Assert.That(brain.TryEnableConfigured(0), Is.True);
            brain.BindFrame(body.Frame);
            run(body, brain);
        }
        finally { Object.DestroyImmediate(model); }
    }

    private static Vector3 Position(PoseFrame frame, HumanBodyBones bone) => frame.WorldMatrix(bone).GetColumn(3);
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, PrivateInstance).SetValue(target, value);
    private static object Invoke(object target, string name, params object[] args) =>
        target.GetType().GetMethod(name, PrivateInstance).Invoke(target, args);
}
