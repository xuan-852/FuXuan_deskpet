using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using ControlAuthority = FuXuanPet.Core.M0.ControlAuthority;
using GrabBodySnapshot = FuXuanPet.Core.M0.BodyStateSnapshot;
using FuXuanPet.Core.M1;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class M5A1RegressionTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const float Tick = 1f / 60f;
    private GameObject _host;
    private GameObject _rig;

    [TearDown]
    public void TearDown()
    {
        if (_host != null) Object.DestroyImmediate(_host);
        if (_rig != null) Object.DestroyImmediate(_rig);
    }

    [Test]
    public void NonCollarDragFallsBackWithoutDispatchingClick()
    {
        var pet = CreateHost(out var renderer);
        var drag = _host.AddComponent<DragHandler>();
        var landing = Resources.Load<M1LandingProfile>("M1/LandingProfile");
        var chunks = NewInternal("FuXuanPet.Core.M1.DesktopActionChunks", null, landing);
        Field(renderer, "_desktopActions", chunks);
        Field(renderer, "_overlayOwnerActive", true);
        Assert.That(Property<bool>(renderer, "UsesM0MouseGrab"), Is.True);
        Field(drag, "_renderer", renderer);
        Field(drag, "_pet", pet);
        int clicks = 0;
        drag.OnPetClicked = () => clicks++;

        Invoke(drag, "BeginPointerInteraction", new Vector2(160, 130));
        Invoke(drag, "ApplyPointerPosition", new Vector2(192, 137));
        Assert.That(pet.isDragging, Is.True);
        Assert.That(pet.petX, Is.GreaterThan(0));
        Invoke(drag, "EndPointerInteraction", false);
        Assert.That(pet.isDragging, Is.False);
        Assert.That(clicks, Is.Zero);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MissingNativeMouseUpClearsPointerAndReopensPassThrough(bool shoulderGrab)
    {
        var pet = CreateHost(out var renderer);
        var drag = _host.AddComponent<DragHandler>();
        Field(drag, "_pet", pet);
        Field(drag, "_mouseOverPet", true);
        Field(drag, "_isClickCandidate", true);
        if (shoulderGrab) Field(drag, "_m0PointerModel", renderer);
        else Field(drag, "_isDragging", true);
        pet.isDragging = true;
        int clicks = 0;
        drag.OnPetClicked = () => clicks++;

        Assert.That(Invoke(drag, "RecoverLostLeftButtonUp", true, false), Is.False);
        Assert.That(Invoke(drag, "RecoverLostLeftButtonUp", false, true), Is.False);
        Assert.That(Invoke(drag, "RecoverLostLeftButtonUp", false, false), Is.True);
        Assert.That(Property<bool>(drag, "HasPointerInteraction"), Is.False);
        Assert.That(FieldValue<bool>(drag, "_mouseOverPet"), Is.False);
        Assert.That(pet.isDragging, Is.False);
        Invoke(drag, "EndPointerInteraction", true);
        Assert.That(clicks, Is.Zero);
    }

    [Test]
    public void ExposedRecallHoldsPeekAndStartsReturnDuringDialogue()
    {
        var pet = CreateHost(out var renderer);
        var stage = ScriptableObject.CreateInstance<StageBoundaryProfile>();
        var perception = Resources.Load<ScreenPerceptionProfile>("M2/ScreenPerceptionProfile");
        var expression = Resources.Load<ExpressionProfile>("M2/ExpressionProfile");
        try
        {
            stage.leftEdge = .24f;
            stage.rightEdge = .79f;
            pet.petWidth = 120;
            pet.petX = Mathf.RoundToInt(Screen.width * stage.leftEdge) - pet.petWidth / 2 - 22;
            Field(renderer, "_overlayOwnerActive", true);
            Field(renderer, "stageBoundaryProfile", stage);
            Field(renderer, "_stageSide", StageSide.Left);
            var lean = _host.AddComponent(typeof(Model3DRenderer).Assembly.GetType("FuXuanPet.Core.M3.BoundaryLean", true));
            lean.GetType().GetProperty("Angle", Instance).SetValue(lean, -8f);
            Field(renderer, "_boundaryLean", lean);
            var attention = new ScreenAttention(perception, _ => { }, 62);
            Field(renderer, "_screenAttention", attention);
            var dialogue = new DialoguePerformance(expression);
            Field(renderer, "expressionProfile", expression);
            Field(renderer, "_dialogue", dialogue);
            Field(renderer, "_dialogueBubble", _host.AddComponent<ChatBubble>());
            Field(renderer, "_lookAtController", _host.AddComponent<FuXuanLookAtController>());

            Assert.That(Invoke(renderer, "TryScreenRecall", "test click"), Is.True);
            Assert.That(dialogue.Active, Is.True);
            Invoke(renderer, "TickStageGeometry");
            Assert.That(FieldValue<float>(lean, "_target"), Is.EqualTo(-8f));

            Assert.That(attention.CurrentControl.Authority, Is.EqualTo(ControlAuthority.UserDirectCall));
            Assert.That(pet.currentTask, Is.EqualTo(DesktopPet.GroundTask.MoveRightTime));
            Assert.That(pet.petVx, Is.GreaterThan(0));

            var rig = LoadRig();
            var profile = Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile");
            var bridge = new ActionChunkBridge(rig, Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile"), profile);
            Assert.That(bridge.TryEnableConfigured(0f), Is.True);
            var source = bridge.Source;
            var token = attention.CurrentControl;
            source.ObserveControl(token);
            Assert.That(source.Submit(new LocomotionIntent(Vector3.forward, 0f, token.Epoch)), Is.False);
            Assert.That(source.Submit((LocomotionIntent)Activator.CreateInstance(
                typeof(LocomotionIntent), Instance, null,
                new object[] { Vector3.forward, 0f, token.Epoch - 1, true }, null)), Is.False);
            Assert.That(source.Submit((LocomotionIntent)Activator.CreateInstance(
                typeof(LocomotionIntent), Instance, null,
                new object[] { Vector3.forward, 0f, token.Epoch, true }, null)), Is.True);

            pet.petX += 4;
            Invoke(renderer, "TickStageGeometry");
            Assert.That(FieldValue<float>(lean, "_target"), Is.EqualTo(-8f));
            pet.petX += 32;
            Invoke(renderer, "TickStageGeometry");
            Assert.That(FieldValue<float>(lean, "_target"), Is.Zero);
        }
        finally { Object.DestroyImmediate(stage); }
    }

    [Test]
    public void CommittedMotionBrainArmsKeepSleevesClearAndStandingSkirtFlared()
    {
        var animator = LoadRig();
        var commit = _rig.AddComponent<BodyPoseCommit>();
        commit.Initialize(animator);
        var upper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        Transform sleeve = Named("袖_0_1.L");
        Transform segment = Named("裙_1_6");
        Transform skirtRoot = Named("裙_0_6");
        Transform brooch = Named("胸星盤1");
        Vector3 rawSkirt = segment.position - skirtRoot.position;
        Vector3 broochStart = brooch.localPosition;

        var procedural = _rig.AddComponent<FuXuanProceduralMotion>();
        procedural.Initialize(_rig);
        procedural.enabled = false;
        var spring = _rig.AddComponent<FuXuanSpringBone>();
        spring.Initialize(_rig);
        var profile = Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile");
        var bridge = new ActionChunkBridge(animator, Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile"), profile);
        Assert.That(bridge.TryEnableConfigured(0f), Is.True);
        var chunk = bridge.Source.Current;
        int arm = Array.IndexOf(chunk.Bones, HumanBodyBones.LeftUpperArm);
        Assert.That(arm, Is.GreaterThanOrEqualTo(0));
        Quaternion original = chunk.Rotations[arm];
        commit.CommitPreparedFrame(bridge);
        Quaternion compensated = sleeve.localRotation;
        Quaternion upperRotation = upper.rotation;
        Vector3 outward = _rig.transform.TransformDirection(procedural.LocalCharacterLeft);
        Vector3 raise = Vector3.Cross(outward, Vector3.up);
        chunk.Rotations[arm] = Quaternion.AngleAxis(48f, upper.parent.InverseTransformDirection(raise)) * original;
        commit.CommitPreparedFrame(bridge);
        Assert.That(Quaternion.Angle(upperRotation, upper.rotation), Is.GreaterThan(24f));
        Assert.That(Quaternion.Angle(compensated, sleeve.localRotation), Is.GreaterThan(2f));
        chunk.Rotations[arm] = original;
        commit.CommitPreparedFrame(bridge);
        Quaternion sleeveBeforeSpring = sleeve.localRotation;
        for (int i = 0; i < 48; i++) spring.Step(Tick);
        Vector3 finalSkirt = segment.position - skirtRoot.position;
        Assert.That(Vector3.Angle(rawSkirt, finalSkirt), Is.GreaterThan(3f));
        Assert.That(Vector3.Dot(finalSkirt.normalized, _rig.transform.TransformDirection(procedural.LocalCharacterLeft)), Is.GreaterThan(.09f));
        Assert.That(Vector3.Distance(broochStart, brooch.localPosition), Is.GreaterThan(.003f));
        Assert.That(Quaternion.Angle(sleeveBeforeSpring, sleeve.localRotation), Is.LessThan(.1f));
    }

    [UnityTest]
    public IEnumerator DesktopLiftRecoversPhysicallyAndCushionReleasesPoseOnLastFrame()
    {
        yield return new EnterPlayMode();
        var animator = LoadRig();
        animator.enabled = false;
        var profile = Resources.Load<M1LandingProfile>("M1/LandingProfile");
        object chunks = NewInternal("FuXuanPet.Core.M1.DesktopActionChunks", animator, profile);
        var grabType = typeof(Model3DRenderer).Assembly.GetType("FuXuanPet.Core.M0.M0GrabProbe", true);
        var grab = Activator.CreateInstance(grabType, _rig.transform, animator,
            Enum.Parse(grabType.GetNestedType("Scenario", BindingFlags.Public | BindingFlags.NonPublic), "Mouse"),
            0d, (Action<string>)(_ => { }), null, (Vector3?)animator.GetBoneTransform(HumanBodyBones.Chest).position, .55f, 65f);
        try
        {
            Invoke(chunks, "BeginGrab");
            var feed = Property<DesktopLandingFeed>(chunks, "Contact");
            grabType.GetEvent("SnapshotCommitted").AddEventHandler(grab, (Action<GrabBodySnapshot, float>)feed.Read);
            int frames = 55;
            for (int i = 0; i < frames; i++)
            {
                Invoke(grab, "MoveMouse", new Vector3(.05f, Mathf.Min(.41f, i * .016f), 0f));
                Invoke(grab, "Step", i * (double)Tick, Tick);
            }
            Assert.That(Property<GrabBodySnapshot>(grab, "Current").ActiveGrab.HasValue, Is.True);
            Invoke(grab, "ReleaseMouse");
            int touchdown = -1, recovered = -1;
            bool cushionOwned = false, releasedPose = false;
            var settling = new System.Collections.Generic.List<string>();
            for (int i = frames; i < frames + 84; i++)
            {
                if ((bool)Invoke(grab, "Step", i * (double)Tick, Tick) && recovered < 0) recovered = i;
                if (feed.Landed && touchdown < 0) touchdown = i;
                if (touchdown >= 0 && (i - touchdown) % 6 == 0)
                {
                    var state = Property<GrabBodySnapshot>(grab, "Current");
                    settling.Add($"t={(i - touchdown) * Tick:F2} ({state.LeftFoot.HasContact},{state.RightFoot.HasContact}) tilt={Vector3.Angle(state.RootPose.rotation * Vector3.up, Vector3.up):F1} vel={state.LinearVelocity.magnitude:F2} spin={state.AngularVelocity.magnitude:F2}");
                }
                cushionOwned |= Property<bool>(chunks, "LandingOwnsPose");
                Invoke(chunks, "UpdatePose", Tick, 0f, i * (double)Tick);
                if (cushionOwned && !Property<bool>(chunks, "LandingPlaying"))
                {
                    Assert.That(Property<bool>(chunks, "LandingOwnsPose"), Is.False);
                    releasedPose = true;
                }
                if (recovered >= 0 && releasedPose) break;
            }
            Assert.That(touchdown, Is.GreaterThanOrEqualTo(0));
            Assert.That(recovered, Is.GreaterThanOrEqualTo(touchdown), string.Join(" | ", settling));
            Assert.That((recovered - touchdown) * Tick, Is.LessThan(1f));
            Assert.That(releasedPose, Is.True);
        }
        finally
        {
            ((IDisposable)grab).Dispose();
            ((IDisposable)chunks).Dispose();
            Object.DestroyImmediate(_rig);
        }
        yield return new ExitPlayMode();
    }

    [Test]
    public void IdleMotionMatchingSuppressesContinuousHeadNodding()
    {
        var profile = Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile");
        var bytes = Resources.Load<TextAsset>(profile.databaseResource);
        Assert.That(bytes, Is.Not.Null);
        var db = MotionDatabase.Load(bytes.bytes);
        var provider = new MotionMatchingProvider(db, profile);
        int headIdx = Array.IndexOf(db.Bones, HumanBodyBones.Head);
        Assert.That(headIdx, Is.GreaterThanOrEqualTo(0));

        // Let initial inertialization settle, then sample 4 seconds (>5 idle loop wraps).
        for (int i = 0; i < 30; i++) provider.Advance(Tick);
        Quaternion baseline = provider.Current.Rotations[headIdx];
        Quaternion prev = baseline;
        float maxDriftDeg = 0f;
        float maxStepDeg = 0f;
        for (int i = 0; i < 240; i++)
        {
            provider.Advance(Tick);
            Quaternion cur = provider.Current.Rotations[headIdx];
            maxDriftDeg = Mathf.Max(maxDriftDeg, Quaternion.Angle(baseline, cur));
            maxStepDeg = Mathf.Max(maxStepDeg, Quaternion.Angle(prev, cur));
            prev = cur;
        }
        Assert.That(maxDriftDeg, Is.LessThan(2.5f), "待机头部不应持续大幅点头");
        Assert.That(maxStepDeg, Is.LessThan(0.8f), "待机循环边界不应出现头部跳变");
    }

    [Test]
    public void InPlaceTurnMaintainsGroundedFootContactWithoutDoubleFlight()
    {
        var profile = Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile");
        var bytes = Resources.Load<TextAsset>(profile.databaseResource);
        Assert.That(bytes, Is.Not.Null);
        var db = MotionDatabase.Load(bytes.bytes);
        var provider = new MotionMatchingProvider(db, profile);
        Assert.That(provider.Submit(new LocomotionIntent(Vector3.zero, 72f, 0)), Is.True);

        int airborneFrames = 0;
        for (int i = 0; i < 90; i++)
        {
            provider.Advance(Tick);
            if (provider.Current.FootContact == 0) airborneFrames++;
        }
        Assert.That(airborneFrames, Is.EqualTo(0), "原地转向期间不应出现双脚离地飘动帧");
        Assert.That(provider.Facing, Is.GreaterThan(30f), "转向应平滑推进朝向");
    }

    [Test]
    public void TwintailSpringBoneStaysBehindChestDuringSharpTurns()
    {
        LoadRig();
        var spring = _rig.AddComponent<FuXuanSpringBone>();
        spring.Initialize(_rig);
        // Warm up dressed pose
        spring.Step(Tick);

        Transform chest = Named("上半身2");
        Vector3 localBack = FieldValue<Vector3>(spring, "_chestLocalBack");
        Assert.That(FieldValue<bool>(spring, "_hasChestBackGuard"), Is.True);

        // Spin rapidly with forward impulse to stress-test twintail chest clipping
        for (int i = 0; i < 60; i++)
        {
            _rig.transform.Rotate(0f, 9f, 0f, Space.World);
            Vector3 chestBackWorld = Vector3.ProjectOnPlane(chest.TransformDirection(localBack), _rig.transform.up).normalized;
            spring.AddExternalImpulse(-chestBackWorld * 0.55f);
            spring.Step(Tick);
        }

        Vector3 finalBack = Vector3.ProjectOnPlane(chest.TransformDirection(localBack), _rig.transform.up).normalized;
        Transform[] twintailBones = _rig.GetComponentsInChildren<Transform>(true)
            .Where(t => t.name.StartsWith("馬尾_", StringComparison.Ordinal) && t.childCount > 0)
            .ToArray();
        Assert.That(twintailBones.Length, Is.GreaterThan(10));

        foreach (Transform bone in twintailBones)
        {
            Vector3 tip = bone.GetChild(0).position;
            Vector3 fromChest = tip - chest.position;
            float vertical = Vector3.Dot(fromChest, _rig.transform.up);
            if (vertical > 0.24f || vertical < -0.58f) continue;
            float backCoord = Vector3.Dot(fromChest, finalBack);
            float lateral = (fromChest - finalBack * backCoord - _rig.transform.up * vertical).magnitude;
            if (lateral < 0.16f)
                Assert.That(backCoord, Is.GreaterThan(0.015f), $"双马尾 {bone.name} 不应穿入胸前身体");
        }
    }

    private DesktopPet CreateHost(out Model3DRenderer renderer)
    {
        _host = new GameObject("M5-A.1 test");
        _host.SetActive(false);
        var pet = _host.AddComponent<DesktopPet>();
        pet.onGround = true;
        renderer = _host.AddComponent<Model3DRenderer>();
        Field(renderer, "_pet", pet);
        return pet;
    }

    private Animator LoadRig()
    {
        GameObject prefab = Resources.Load<GameObject>(Model3DRenderer.OfficialPrefabResourceName)
            ?? UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(Model3DRenderer.OfficialPrefabEditorPath);
        Assert.That(prefab, Is.Not.Null);
        _rig = Object.Instantiate(prefab);
        return _rig.GetComponentInChildren<Animator>(true);
    }

    private Transform Named(string name) => _rig.GetComponentsInChildren<Transform>(true).First(bone => bone.name == name);
    private static object NewInternal(string name, params object[] args) =>
        Activator.CreateInstance(typeof(Model3DRenderer).Assembly.GetType(name, true), args);
    private static T Property<T>(object target, string name) => (T)target.GetType().GetProperty(name, Instance).GetValue(target);
    private static T FieldValue<T>(object target, string name) => (T)target.GetType().GetField(name, Instance).GetValue(target);
    private static void Field(object target, string name, object value) => target.GetType().GetField(name, Instance).SetValue(target, value);
    private static object Invoke(object target, string name, params object[] args) => target.GetType().GetMethod(name, Instance).Invoke(target, args);
}
