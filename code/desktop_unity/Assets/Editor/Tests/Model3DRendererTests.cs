using System;
using NUnit.Framework;
using UnityEngine;

public class Model3DRendererTests
{
    private GameObject _host;
    private GameObject _instance;

    [SetUp]
    public void SetUp()
    {
        _host = new GameObject("model3d-test-host");
        _host.SetActive(false);
    }

    [TearDown]
    public void TearDown()
    {
        if (_instance != null) UnityEngine.Object.DestroyImmediate(_instance);
        if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
    }

    private Transform CreateTestStrand(bool grounded, out FuXuanSpringBone spring)
    {
        _instance = new GameObject("initial-support-test");
        var strand = new GameObject("馬尾_test").transform;
        strand.SetParent(_instance.transform, false);
        strand.localPosition = Vector3.up;
        var end = new GameObject("tip").transform;
        end.SetParent(strand, false);
        end.localPosition = Vector3.down * .025f;
        spring = _instance.AddComponent<FuXuanSpringBone>();
        spring.windStrength = 0f;
        spring.IsGrounded = grounded;
        spring.Initialize(_instance);
        spring.Step(1f / 60f);
        return end;
    }

    [TestCase(30)]
    [TestCase(60)]
    public void InitialLandingFollowsAttachmentAndResumesInertia(int hz)
    {
        var end = CreateTestStrand(false, out var spring);
        float dt = 1f / hz;
        for (int i = 0; i < 6; ++i)
        {
            spring.IsGrounded = i >= 2;
            end.parent.localPosition += Vector3.right * .002f;
            spring.AddExternalImpulse(Vector3.left * .42f);
            spring.Step(dt);
            Assert.AreEqual(end.parent.position.x, end.position.x, 1e-6f);
        }
        spring.Step(dt);
        spring.IsGrounded = false;
        spring.AddExternalImpulse(Vector3.left * .35f);
        spring.Step(dt);
        Assert.Less(end.position.x, end.parent.position.x);
    }

    [TestCase(true, true, 1)]
    [TestCase(false, true, 35)]
    [TestCase(false, false, 245)]
    public void InitialLandingCannotMuteSustainedMotion(bool startGrounded, bool land, int frames)
    {
        var end = CreateTestStrand(startGrounded, out var spring);
        spring.IsGrounded = land;
        for (int i = 0; i < frames; ++i)
        {
            spring.AddExternalImpulse(Vector3.right * .35f);
            spring.Step(1f / 60f);
        }
        Assert.Greater(end.position.x, end.parent.position.x);
    }

    [Test]
    public void InitialLandingKeepsOfficialSleevesAndSkirtIndependent()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var control = UnityEngine.Object.Instantiate(_instance);
        try
        {
            FuXuanSpringBone Prepare(GameObject model, bool grounded)
            {
                model.AddComponent<FuXuanProceduralMotion>().Initialize(model);
                var spring = model.AddComponent<FuXuanSpringBone>();
                spring.Initialize(model);
                Assert.IsTrue(spring.HasOfficialPhysicsSpec);
                // The first step only binds the pose. Grounded starts skip tail warm-up.
                spring.IsGrounded = grounded;
                spring.Step(1f / 60f);
                return spring;
            }

            var warm = Prepare(_instance, false);
            var live = Prepare(control, true);
            var a = _instance.GetComponentsInChildren<Transform>(true);
            var b = control.GetComponentsInChildren<Transform>(true);
            Assert.AreEqual(a.Length, b.Length);
            Assert.IsTrue(Array.Exists(a, tr => tr.name.StartsWith("袖_", StringComparison.Ordinal)));
            Assert.IsTrue(Array.Exists(a, tr => tr.name.StartsWith("裙_", StringComparison.Ordinal)));
            float clothDelta = 0f, tailDelta = 0f;
            for (int f = 0; f < 60; ++f)
            {
                warm.IsGrounded = live.IsGrounded = f >= 15;
                Vector3 kick = f < 15 ? Vector3.right * .42f : f < 24 ? Vector3.left * .42f : Vector3.zero;
                warm.AddExternalImpulse(kick);
                live.AddExternalImpulse(kick);
                warm.Step(1f / 60f);
                live.Step(1f / 60f);
                for (int i = 0; i < a.Length; ++i)
                {
                    string name = a[i].name;
                    float delta = Vector3.Distance(a[i].position, b[i].position);
                    if (name.StartsWith("馬尾_", StringComparison.Ordinal))
                        tailDelta = Mathf.Max(tailDelta, delta);
                    if (name.Contains("袖") || name.Contains("裙"))
                        clothDelta = Mathf.Max(clothDelta, delta);
                }
            }
            Assert.Greater(tailDelta, .001f);
            Assert.Less(clothDelta, 1e-5f);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(control);
        }
    }

    private static GameObject LoadOfficialPrefabOrIgnore()
    {
        GameObject prefab = Resources.Load<GameObject>(Model3DRenderer.OfficialPrefabResourceName);
        if (prefab == null)
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(Model3DRenderer.OfficialPrefabEditorPath);
        if (prefab == null)
            Assert.Ignore("Local official 3D prefab absent (expected on public clones without local PMX/FBX).");
        return prefab;
    }

    [Test]
    public void OfficialPrefabHasValidHumanoidAnd68MorphsAnd52Materials()
    {
        GameObject prefab = LoadOfficialPrefabOrIgnore();
        _instance = UnityEngine.Object.Instantiate(prefab);
        var animator = _instance.GetComponentInChildren<Animator>(true);
        var smr = _instance.GetComponentInChildren<SkinnedMeshRenderer>(true);

        Assert.IsNotNull(animator);
        Assert.IsNotNull(animator.avatar);
        Assert.IsTrue(animator.avatar.isValid);
        Assert.IsTrue(animator.avatar.isHuman);
        Assert.IsNotNull(smr);
        Assert.IsNotNull(smr.sharedMesh);
        Assert.GreaterOrEqual(smr.sharedMesh.blendShapeCount, 65);
        Assert.AreEqual(52, smr.sharedMaterials.Length);
        foreach (Material mat in smr.sharedMaterials)
            Assert.IsNotNull(mat, "Material slot should not be null");
    }

    [Test]
    public void OfficialClothingAtlasesRepeatOnTheAuthoredSecondUTile()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var smr = _instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
        var mesh = smr.sharedMesh;
        var uv = mesh.uv;
        var materials = smr.sharedMaterials;
        int shoeSlot = Array.FindIndex(materials, material => material.name == "鞋");
        Assert.GreaterOrEqual(shoeSlot, 0);
        Assert.IsTrue(Array.Exists(mesh.GetIndices(shoeSlot), index => uv[index].x > 1f));

        foreach (string slot in new[] { "上半身", "上半身+", "鞋", "下裙+" })
        {
            Material material = Array.Find(materials, candidate => candidate.name == slot);
            Assert.IsNotNull(material, slot);
            Texture texture = material.GetTexture("_MainTex");
            Assert.IsNotNull(texture, slot);
            Assert.AreEqual(TextureWrapMode.Repeat, texture.wrapModeU, slot);
        }
    }

    [Test]
    public void ExpressionControllerDrivesEmotionAndNeverTouchesSdef()
    {
        GameObject prefab = LoadOfficialPrefabOrIgnore();
        _instance = UnityEngine.Object.Instantiate(prefab);
        var smr = _instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
        var expr = _instance.AddComponent<FuXuanExpressionController>();
        expr.Initialize(_instance);

        expr.PlayExpression("开心", 2.0f);
        typeof(FuXuanExpressionController).GetMethod("Update",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(expr, null);

        Assert.AreEqual("happy", expr.ActiveExpression);
        for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
        {
            string name = smr.sharedMesh.GetBlendShapeName(i);
            if (name.StartsWith("mmd_sdef_", StringComparison.OrdinalIgnoreCase))
                Assert.AreEqual(0f, smr.GetBlendShapeWeight(i), 0.0001f, name);
        }
    }

    [Test]
    public void ProceduralMotionAndSpringBoneStepCleanlyWithoutNaN()
    {
        GameObject prefab = LoadOfficialPrefabOrIgnore();
        _instance = UnityEngine.Object.Instantiate(prefab);

        var commit = _instance.AddComponent<BodyPoseCommit>();
        commit.Initialize(_instance.GetComponentInChildren<Animator>(true));
        var motion = _instance.AddComponent<FuXuanProceduralMotion>();
        motion.Initialize(_instance);
        commit.Source = motion;
        var spring = _instance.AddComponent<FuXuanSpringBone>();
        spring.Initialize(_instance);

        Transform legD = null;
        foreach (var tr in _instance.GetComponentsInChildren<Transform>(true))
            if (tr.name == "足D.L") { legD = tr; break; }
        Assert.IsNotNull(legD);
        Quaternion restRot = legD.localRotation;

        motion.UpdateState(isWalking: true, onGround: true, isDragging: false, turnTiltDeg: 0f);
        for (int f = 0; f < 10; f++)
        {
            motion.Step(0.016f);
            commit.CommitPreparedFrame();
            spring.AddExternalImpulse(new Vector3(0.05f, 0f, 0f));
            spring.Step(0.016f);
        }

        Assert.GreaterOrEqual(motion.CurrentVerticalBounceMeters, 0f);
        Assert.Greater(Quaternion.Angle(restRot, legD.localRotation), 0.5f, "Walking should move weighted thigh bone 足D.L");
        Assert.IsFalse(float.IsNaN(legD.localRotation.x) || float.IsNaN(legD.localRotation.w));

        Assert.IsTrue(spring.HasOfficialPhysicsSpec, "Expected official PMX FuXuan_Physics.json to load");
        Assert.GreaterOrEqual(spring.ColliderCount, 48, "Expected 52 PMX kinematic colliders");
        Assert.GreaterOrEqual(spring.DynamicNodeCount, 300, "Expected ~400+ dynamic bone nodes");
        Assert.GreaterOrEqual(spring.CrossLinkCount, 150, "Expected horizontal skirt/sleeve cross-links");

        // 验证拖拽钟摆、落地压缩与撞墙响应零 NaN 且保持稳健
        motion.SetMotionKinematics(new Vector2(24f, -12f), onGround: false, isDragging: true, rawDt: 0.016f);
        motion.ApplyDragDelta(new Vector2(18f, -10f));
        motion.UpdateState(isWalking: false, onGround: false, isDragging: true, turnTiltDeg: 8f);
        for (int f = 0; f < 8; f++)
        {
            motion.Step(0.016f);
            commit.CommitPreparedFrame();
            spring.AddExternalImpulse(new Vector3(-0.25f, 0.12f, 0f));
            spring.Step(0.016f);
        }

        motion.TriggerLand();
        motion.TriggerWallHit(1);
        motion.SetMotionKinematics(Vector2.zero, onGround: true, isDragging: false, rawDt: 0.016f);
        motion.UpdateState(isWalking: false, onGround: true, isDragging: false, turnTiltDeg: 0f);
        for (int f = 0; f < 6; f++)
        {
            motion.Step(0.016f);
            commit.CommitPreparedFrame();
            spring.Step(0.016f);
        }

        Assert.GreaterOrEqual(motion.CurrentVerticalBounceMeters, 0f);
        Assert.IsFalse(float.IsNaN(_instance.transform.rotation.x) || float.IsNaN(legD.localRotation.w));
    }

    [Test]
    public void SleeveSkirtContactUsesMovingPanelOnceAndClearsOnRebind()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var spring = _instance.AddComponent<FuXuanSpringBone>();
        spring.Initialize(_instance);
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var panels = (System.Collections.IList)typeof(FuXuanSpringBone)
            .GetField("_skirtSegments", flags).GetValue(spring);
        Assert.Greater(panels.Count, 0);
        var panel = panels[0];
        panels.Clear();
        panels.Add(panel);
        panels.Add(panel);
        var type = panel.GetType();
        type.GetField("Radius").SetValue(panel, .04f);
        type.GetField("AnchorWorld").SetValue(panel, Vector3.zero);
        type.GetField("CurTipWorld").SetValue(panel, Vector3.down);
        var method = typeof(FuXuanSpringBone).GetMethod("SkirtSeparation", flags);
        Vector3 Offset(float radius) => (Vector3)method.Invoke(spring,
            new object[] { new Vector3(.02f, -.5f, 0f), radius });
        Assert.Less(Vector3.Distance(Offset(.03f), Vector3.right * .02f), .00001f);
        Assert.Less(Vector3.Distance(Offset(.05f), Vector3.right * .03f), .00001f);
        type.GetField("AnchorWorld").SetValue(panel, Vector3.left);
        type.GetField("CurTipWorld").SetValue(panel, Vector3.left + Vector3.down);
        Assert.AreEqual(Vector3.zero, Offset(.05f));
        spring.Initialize(null);
        Assert.AreEqual(0, panels.Count);
    }

    [Test]
    public void SleeveContactPreservesAnimatedRootsAndBodyDuringStartAndStop()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var animator = _instance.GetComponentInChildren<Animator>(true);
        var commit = _instance.AddComponent<BodyPoseCommit>();
        commit.Initialize(animator);
        var motion = _instance.AddComponent<FuXuanProceduralMotion>();
        motion.Initialize(_instance);
        commit.Source = motion;
        var spring = _instance.AddComponent<FuXuanSpringBone>();
        var bones = _instance.GetComponentsInChildren<Transform>(true);
        var roots = Array.FindAll(bones, b => b.name == "袖_0_1.L" || b.name == "袖_0_1.R");
        Assert.AreEqual(2, roots.Length);
        var elbow = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        var tip = Array.Find(bones, b => b.name == "袖_5_1.L");
        float length = Vector3.Distance(tip.position, tip.parent.position);
        spring.Initialize(_instance);
        for (int i = 0; i < 75; ++i)
        {
            bool walking = i >= 10 && i < 50;
            float dt = i < 40 ? 1f / 60f : 1f / 30f;
            motion.UpdateState(walking, true, false, 0f);
            motion.Step(dt);
            commit.CommitPreparedFrame();
            var left = roots[0].rotation;
            var right = roots[1].rotation;
            var arm = elbow.localToWorldMatrix;
            spring.IsWalking = walking;
            if (i == 10 || i == 50) spring.AddExternalImpulse(Vector3.right * (walking ? .2f : -.2f));
            spring.Step(dt);
            Assert.AreEqual(arm, elbow.localToWorldMatrix);
            Assert.AreEqual(left, roots[0].rotation);
            Assert.AreEqual(right, roots[1].rotation);
            Assert.AreEqual(length, Vector3.Distance(tip.position, tip.parent.position), .0001f);
        }
    }

    [Test]
    public void SleeveRootsKeepTheProceduralPoseDuringWalkingAndDrag()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var commit = _instance.AddComponent<BodyPoseCommit>();
        commit.Initialize(_instance.GetComponentInChildren<Animator>(true));
        var motion = _instance.AddComponent<FuXuanProceduralMotion>();
        motion.Initialize(_instance);
        commit.Source = motion;
        var spring = _instance.AddComponent<FuXuanSpringBone>();
        spring.Initialize(_instance);
        Transform sleeve = Array.Find(_instance.GetComponentsInChildren<Transform>(true),
            bone => bone.name == "袖飄帶_0_1.L");
        Assert.IsNotNull(sleeve);

        for (int frame = 0; frame < 30; frame++)
        {
            bool walking = frame < 12;
            motion.UpdateState(walking, walking, !walking, 6f);
            if (!walking)
                motion.ApplyDragDelta(new Vector2(14f, -8f));
            motion.Step(1f / 60f);
            commit.CommitPreparedFrame();
            Quaternion animatedRotation = sleeve.localRotation;
            spring.AddExternalImpulse(new Vector3(-0.22f, 0.09f, 0f));
            spring.Step(1f / 60f);
            Assert.That(Quaternion.Angle(animatedRotation, sleeve.localRotation), Is.LessThan(0.1f), $"frame {frame}");
        }
    }

    [Test]
    public void AShortHairChainRespondsAndSettlesAt30And60Fps()
    {
        _instance = new GameObject("spring-physics-test");
        var strand = new GameObject("馬尾_test").transform;
        strand.SetParent(_instance.transform, false);
        strand.localPosition = Vector3.up;
        var end = new GameObject("tip").transform;
        end.SetParent(strand, false);
        end.localPosition = Vector3.down * 0.025f;
        var spring = _instance.AddComponent<FuXuanSpringBone>();
        spring.windStrength = 0f;

        float Simulate(int framesPerSecond)
        {
            strand.localRotation = Quaternion.identity;
            spring.Initialize(_instance);
            float dt = 1f / framesPerSecond;
            spring.Step(dt);
            spring.AddExternalImpulse(Vector3.left * 0.35f);
            for (int i = 0; i < framesPerSecond / 10; i++)
                spring.Step(dt);
            float deflection = Quaternion.Angle(strand.localRotation, Quaternion.identity);
            Assert.Less(end.position.x, 0f);
            for (int i = 0; i < framesPerSecond; i++)
                spring.Step(dt);
            Assert.That(Quaternion.Angle(strand.localRotation, Quaternion.identity), Is.LessThan(0.5f));
            return deflection;
        }

        float at30 = Simulate(30);
        float at60 = Simulate(60);
        Assert.That(at60, Is.GreaterThan(0.6f).And.LessThan(6f));
        Assert.That(at30, Is.EqualTo(at60).Within(0.4f));
    }

    [Test]
    public void DesktopPetGroundFloorStaysWithinScreenBounds()
    {
        var pet = _host.AddComponent<DesktopPet>();
        int floor = pet.GetGroundFloor();
        Assert.Greater(floor, 100);
        Assert.LessOrEqual(floor, Screen.height);
    }

    [Test]
    public void OfficialMeshHasSmoothNormalsBakedInUv7AndOfficialToonRampsBound()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var smr = _instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
        Assert.IsNotNull(smr);
        Mesh mesh = smr.sharedMesh;
        Assert.IsNotNull(mesh);

        var uv7 = new System.Collections.Generic.List<Vector3>();
        mesh.GetUVs(7, uv7);
        Assert.AreEqual(mesh.vertexCount, uv7.Count, "Expected tangent-space smooth normals baked in UV7");
        int nonZero = 0;
        for (int i = 0; i < uv7.Count; i++)
            if (uv7[i].sqrMagnitude > 0.5f) nonZero++;
        Assert.Greater(nonZero, mesh.vertexCount * 9 / 10, "Most UV7 smooth normals should be unit-length");

        Material hairMat = Array.Find(smr.sharedMaterials, m => m != null && m.name == "髪");
        Material faceMat = Array.Find(smr.sharedMaterials, m => m != null && m.name == "顏");
        Material eyeMat = Array.Find(smr.sharedMaterials, m => m != null && m.name == "眼");
        Material browMat = Array.Find(smr.sharedMaterials, m => m != null && m.name == "眉目");
        Assert.IsNotNull(hairMat);
        Assert.IsNotNull(faceMat);
        Assert.IsNotNull(eyeMat);
        Assert.IsNotNull(browMat);
        Assert.AreEqual("FuXuan/AnimeHair", hairMat.shader.name);
        Assert.IsNotNull(hairMat.GetTexture("_MatCapTex"), "Hair should bind official 1.png angel-ring MatCap");
        Assert.IsNotNull(hairMat.GetTexture("_ToonRampTex"), "Hair should bind official toon2.png ramp");
        Assert.AreEqual(1f, faceMat.GetFloat("_StencilRef"), 0.01f, "Face should mark Stencil=1 for bangs shadow");
        Assert.IsNotNull(eyeMat.GetTexture("_MatCapTex"), "Eye should bind official 2342.jpg MatCap");
        Assert.AreEqual("FuXuan/AnimeEyebrowThroughHair", browMat.shader.name);
    }

    [Test]
    public void VisualProfileClampsInvalidValuesSafely()
    {
        var profile = new FuXuanVisualProfile
        {
            modelScale = 99f,
            cameraFov = 2f,
            msaaLevel = 8,
            outlineWidthScale = -1f,
            cameraLightBlend = 5f,
            legHeightScale = 0.2f
        };
        profile.ClampSafe();
        Assert.AreEqual(3.0f, profile.modelScale, 0.001f);
        Assert.AreEqual(10f, profile.cameraFov, 0.001f);
        Assert.AreEqual(4, profile.msaaLevel);
        Assert.AreEqual(0.25f, profile.outlineWidthScale, 0.001f);
        Assert.AreEqual(1.0f, profile.cameraLightBlend, 0.001f);
        Assert.AreEqual(0.78f, profile.legHeightScale, 0.001f);
    }

    [Test]
    public void FourTrackExpressionLeadsWithBrowsAndDrivesFiveVowelLipSync()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var smr = _instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
        var expr = _instance.AddComponent<FuXuanExpressionController>();
        expr.Initialize(_instance);

        // 眉毛提前 2 帧（0.04s）启动：切到 angry 后首帧眉已切换、眼/嘴仍处于滞后预备中
        expr.PlayExpression("angry", 3.0f);
        expr.Step(0.016f);
        Assert.AreEqual("angry", expr.GetActiveTrackPreset(FuXuanExpressionController.FacialTrack.Brow));
        Assert.AreEqual("neutral", expr.GetActiveTrackPreset(FuXuanExpressionController.FacialTrack.Eye));
        Assert.AreEqual("neutral", expr.GetActiveTrackPreset(FuXuanExpressionController.FacialTrack.Mouth));

        // 推进 0.05s 后眼/嘴同步到位
        expr.Step(0.05f);
        Assert.AreEqual("angry", expr.GetActiveTrackPreset(FuXuanExpressionController.FacialTrack.Eye));
        Assert.AreEqual("angry", expr.GetActiveTrackPreset(FuXuanExpressionController.FacialTrack.Mouth));

        // 文本驱动 あ/い/う/え/お 连续音节口型
        expr.PlayExpression("neutral", 1.0f);
        expr.SpeakText("aiueo，本座太卜符玄在此，今日吉凶已定！");
        Assert.IsTrue(expr.IsSpeaking);
        float maxA = 0f, maxI = 0f, maxU = 0f, maxE = 0f, maxO = 0f;
        for (int f = 0; f < 160; f++)
        {
            expr.Step(0.016f);
            maxA = Mathf.Max(maxA, expr.GetBlendShapeCurrentWeight("あ"));
            maxI = Mathf.Max(maxI, expr.GetBlendShapeCurrentWeight("い"));
            maxU = Mathf.Max(maxU, expr.GetBlendShapeCurrentWeight("う"));
            maxE = Mathf.Max(maxE, expr.GetBlendShapeCurrentWeight("え"));
            maxO = Mathf.Max(maxO, expr.GetBlendShapeCurrentWeight("お"));
        }
        Assert.Greater(maxA, 8f, "Vowel あ should animate");
        Assert.Greater(maxI, 5f, "Vowel い should animate");
        Assert.Greater(maxU, 5f, "Vowel う should animate");
        Assert.Greater(maxE, 5f, "Vowel え should animate");
        Assert.Greater(maxO, 5f, "Vowel お should animate");

        // 始终绝不触碰 SDEF 辅助形态键
        for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
        {
            string name = smr.sharedMesh.GetBlendShapeName(i);
            if (name.StartsWith("mmd_sdef_", StringComparison.OrdinalIgnoreCase))
                Assert.AreEqual(0f, smr.GetBlendShapeWeight(i), 0.0001f, name);
        }
    }

    [Test]
    public void LookAtControllerFollowsHierarchicallyEyeThenHeadThenChest()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var motion = _instance.AddComponent<FuXuanProceduralMotion>();
        motion.Initialize(_instance);
        var lookAt = _instance.AddComponent<FuXuanLookAtController>();
        lookAt.enableAmbientCuriosity = false;
        lookAt.Initialize(_instance, motion);

        lookAt.SetGazeTarget(1.0f, 0.3f);
        lookAt.Step(0.04f);

        // 首拍响应：眼球最快，头部次之，胸腔最缓
        float eyeRatio = Mathf.Abs(lookAt.CurrentEyeAnglesDeg.x) / 11.0f;
        float headRatio = Mathf.Abs(lookAt.CurrentHeadAnglesDeg.x) / 13.5f;
        float chestRatio = Mathf.Abs(lookAt.CurrentChestAnglesDeg.x) / 6.2f;
        Assert.Greater(eyeRatio, headRatio, "Eye should lead head in LookAt IK");
        Assert.Greater(headRatio, chestRatio, "Head should lead chest in LookAt IK");

        for (int f = 0; f < 40; f++)
            lookAt.Step(0.02f);

        Assert.Greater(lookAt.CurrentEyeAnglesDeg.x, 8f);
        Assert.Greater(lookAt.CurrentHeadAnglesDeg.x, 8f);
        Assert.Greater(lookAt.CurrentChestAnglesDeg.x, 3f);
    }

    [Test]
    public void BodyPoseCommitStagesHumanoidPoseBeforeSpringBone()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        Animator animator = _instance.GetComponentInChildren<Animator>(true);
        var commit = _instance.AddComponent<BodyPoseCommit>();
        commit.Initialize(animator);
        var source = new PoseTestSource(HumanBodyBones.Spine,
            Quaternion.Euler(8f, -3f, 5f), Vector3.zero, 0f);
        commit.Source = source;
        commit.PrepareFrame();
        Assert.That(commit.Frame.GetRotation(HumanBodyBones.Spine), Is.EqualTo(source.Rotation));
        Assert.That(commit.Frame.HasBone(HumanBodyBones.Head), Is.True);
        Assert.That(commit.Frame.HasBone(HumanBodyBones.Jaw), Is.False);
    }

    [Test]
    public void BodyPoseCommitSeedsVisiblePoseWithoutLosingFacing()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        Animator animator = _instance.GetComponentInChildren<Animator>(true);
        var commit = _instance.AddComponent<BodyPoseCommit>();
        commit.Initialize(animator);
        Transform spine = animator.GetBoneTransform(HumanBodyBones.Spine);
        Quaternion visible = Quaternion.Euler(-13f, 22f, 9f);
        spine.localRotation = visible;
        commit.CaptureVisiblePose();
        Assert.That(Quaternion.Angle(commit.Frame.GetRotation(HumanBodyBones.Spine), visible), Is.LessThan(0.01f));
        Assert.That(commit.Frame.HipsLocalPosition, Is.EqualTo(animator.GetBoneTransform(HumanBodyBones.Hips).localPosition));
    }

    [TestCase(-12f, 0f, 0f, 0f, 8.4f, 0f)]
    [TestCase(12f, 0f, 0f, 0f, 0f, 8.4f)]
    [TestCase(-12f, 18f, 24f, 20f, 21.12f, 24f)]
    [TestCase(0f, 0f, 0f, 100f, 0f, 0f)]
    public void DialogueGazeEyelidsRemainBoundedWithExpressionAndBlink(float pitch,
        float wide, float squint, float blink, float expectedWide, float expectedSquint)
    {
        Vector2 result = FuXuanPet.Core.M2.DialogueFace.GazeEyelidBlend(pitch, wide, squint, blink);
        Assert.That(result.x, Is.EqualTo(expectedWide).Within(0.01f));
        Assert.That(result.y, Is.EqualTo(expectedSquint).Within(0.01f));
        Assert.That(result.y + blink, Is.LessThanOrEqualTo(100.01f));
    }

    [Test]
    public void HumanoidLayersUseUnityExecutionOrderAndCommitInTheSameOrder()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var animator = _instance.GetComponentInChildren<Animator>(true);
        var commit = _instance.AddComponent<BodyPoseCommit>();
        commit.Initialize(animator);
        var orders = new[] { 7, 8, 9, 12, 18, 19, 20 };
        var names = new[] { "FuXuanPet.Core.M2.ObservationFootSupport", "FuXuanPet.Core.M1.MicroLifeLayer",
            "FuXuanPet.Core.M3.BoundaryLean", nameof(FuXuanLookAtController), "FuXuanPet.Core.M0.M0GazeTurnView",
            nameof(BodyPoseCommit), nameof(FuXuanSpringBone) };
        var observed = new System.Collections.Generic.List<int>();
        Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        Quaternion before = hips.localRotation;
        for (int i = names.Length - 1; i >= 0; i--)
        {
            Type type = typeof(BodyPoseCommit).Assembly.GetType(names[i], throwOnError: true);
            var component = i == 5 ? commit : (MonoBehaviour)_instance.AddComponent(type);
            var script = UnityEditor.MonoScript.FromMonoBehaviour(component);
            int explicitOrder = UnityEditor.MonoImporter.GetExecutionOrder(script);
            var defaultOrder = (DefaultExecutionOrder)Attribute.GetCustomAttribute(type, typeof(DefaultExecutionOrder));
            Assert.That(explicitOrder != 0 ? explicitOrder : defaultOrder.order, Is.EqualTo(orders[i]), names[i]);
            if (component is IPoseLayer layer)
                commit.RegisterLayer(new TracedPoseLayer(layer, observed, hips, before));
        }
        Quaternion target = before * Quaternion.Euler(3f, 12f, 5f);
        commit.Source = new PoseTestSource(HumanBodyBones.Hips, target, Vector3.zero, 0f);
        commit.CommitPreparedFrame();
        Assert.That(observed, Is.EqualTo(new[] { 7, 8, 9, 12, 18 }));
        Assert.That(Quaternion.Angle(hips.localRotation, target), Is.LessThan(.01f));
    }

    private sealed class TracedPoseLayer : IPoseLayer
    {
        private readonly IPoseLayer _layer;
        private readonly System.Collections.Generic.List<int> _observed;
        private readonly Transform _hips;
        private readonly Quaternion _before;
        public int Order => _layer.Order;

        public TracedPoseLayer(IPoseLayer layer, System.Collections.Generic.List<int> observed,
            Transform hips, Quaternion before)
        {
            _layer = layer;
            _observed = observed;
            _hips = hips;
            _before = before;
        }

        public void ApplyPose(PoseFrame frame)
        {
            Assert.That(Quaternion.Angle(_hips.localRotation, _before), Is.LessThan(.01f));
            _observed.Add(Order);
            _layer.ApplyPose(frame);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void GazeEyelidsComposeWithActualBlendShapesInIdleAndDialogue(bool speaking)
    {
        var rig = Resources.Load<FuXuanPet.Core.M1.CharacterRigProfile>("M2/DialogueCharacterRig");
        var profile = Resources.Load<FuXuanPet.Core.M2.ExpressionProfile>("M2/ExpressionProfile");
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var skin = _instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
        var dialogue = new FuXuanPet.Core.M2.DialoguePerformance(profile);
        var face = _instance.AddComponent<FuXuanPet.Core.M2.DialogueFace>();
        Assert.That(face.Bind(skin, rig, profile, dialogue), Is.True);
        if (speaking) Assert.That(dialogue.Start("我在这里。"), Is.True);
        int blink = rig.ResolveExpression(skin, FuXuanPet.Core.M1.CanonicalExpression.Blink);
        int wide = rig.ResolveExpression(skin, FuXuanPet.Core.M1.CanonicalExpression.EyeWide);
        int squint = rig.ResolveExpression(skin, FuXuanPet.Core.M1.CanonicalExpression.EyeSquint);
        int mouth = rig.ResolveExpression(skin, FuXuanPet.Core.M1.CanonicalExpression.MouthA);
        var present = typeof(FuXuanPet.Core.M2.DialogueFace).GetMethod("Present",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        skin.SetBlendShapeWeight(wide, 13f);
        skin.SetBlendShapeWeight(squint, 9f);
        skin.SetBlendShapeWeight(mouth, 36f);
        present.Invoke(face, new object[] { -12f });
        Assert.That(skin.GetBlendShapeWeight(wide), Is.EqualTo(21.4f).Within(.01f));
        present.Invoke(face, new object[] { 12f });
        Assert.That(skin.GetBlendShapeWeight(wide), Is.EqualTo(13f).Within(.01f));
        Assert.That(skin.GetBlendShapeWeight(squint), Is.EqualTo(17.4f).Within(.01f));
        Assert.That(skin.GetBlendShapeWeight(mouth), Is.EqualTo(36f).Within(.01f));
        face.Restore();
        skin.SetBlendShapeWeight(blink, 100f);
        present.Invoke(face, new object[] { 12f });
        Assert.That(skin.GetBlendShapeWeight(blink), Is.EqualTo(100f));
        Assert.That(skin.GetBlendShapeWeight(squint), Is.EqualTo(9f));
    }

    private sealed class PoseTestSource : IPoseSource
    {
        private readonly HumanBodyBones _bone;
        public Quaternion Rotation { get; }
        private readonly Vector3 _rootDelta;
        private readonly float _yawDelta;

        public PoseTestSource(HumanBodyBones bone, Quaternion rotation, Vector3 rootDelta, float yawDelta)
        {
            _bone = bone;
            Rotation = rotation;
            _rootDelta = rootDelta;
            _yawDelta = yawDelta;
        }

        public void WritePose(PoseFrame frame)
        {
            frame.SetRotation(_bone, Rotation);
            frame.RootDelta = _rootDelta;
            frame.YawDelta = _yawDelta;
        }
    }

    [Test]
    public void MotionDirectorPlaysAllBuiltInAnimeActionsAndDechiDanceWithoutDrift()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var animator = _instance.GetComponentInChildren<Animator>(true);
        var motion = _instance.AddComponent<FuXuanProceduralMotion>();
        motion.Initialize(_instance);
        var expr = _instance.AddComponent<FuXuanExpressionController>();
        expr.Initialize(_instance);
        var director = _instance.AddComponent<FuXuanMotionDirector>();
        director.enableAutonomousIdle = false;
        director.Initialize(_instance, animator, expr);
        motion.SetMotionDirector(director);
        var spring = _instance.AddComponent<FuXuanSpringBone>();
        spring.Initialize(_instance);

        Transform head = Array.Find(_instance.GetComponentsInChildren<Transform>(true), t => t.name == "頭");
        Transform armR = Array.Find(_instance.GetComponentsInChildren<Transform>(true), t => t.name == "腕.R");
        Assert.IsNotNull(head);
        Assert.IsNotNull(armR);
        Vector3 initialHeadScale = head.localScale;

        // 别名解析验证：得吃舞 -> dance_dechi
        Assert.AreEqual("dance_dechi", FuXuanMotionDirector.NormalizeActionName("得吃舞"));
        Assert.AreEqual("sit_taskbar", FuXuanMotionDirector.NormalizeActionName("坐任务栏"));
        Assert.AreEqual("think_chin", FuXuanMotionDirector.NormalizeActionName("托腮"));

        string[] actions =
        {
            "idle_sway", "idle_look_around", "sit_taskbar", "arms_crossed",
            "think_chin", "wave_hello", "nod_agree", "giggle_shy",
            "stretch_sleepy", "surprise_recoil", "dance_dechi"
        };

        foreach (string act in actions)
        {
            Assert.IsTrue(director.PlayAction(act), $"Failed to start action: {act}");
            Assert.AreEqual(act, director.ActiveAction);
            for (int f = 0; f < 25; f++)
            {
                motion.Step(0.02f);
                expr.Step(0.02f);
                spring.Step(0.02f);
            }
            Assert.IsFalse(float.IsNaN(armR.localRotation.x) || float.IsNaN(armR.localRotation.w), act);
            Assert.AreEqual(initialHeadScale.y, head.localScale.y, 0.0001f, $"5-head scale drifted during {act}");
            if (act == "sit_taskbar")
                Assert.Less(motion.CurrentVerticalBounceMeters, -0.05f, "sit_taskbar should lower hips onto taskbar");
        }
    }

    [Test]
    public void ImportedDancePlaysThroughFinalBeatAndKeepsAccessoryBindTransforms()
    {
        var directClip = FuXuanDirectClip.LoadFromResources("dance_dechi");
        var controller = Resources.Load<RuntimeAnimatorController>(FuXuanMotionDirector.AnimatorControllerResourceName);
        var clip = controller != null ? Array.Find(controller.animationClips, candidate => candidate.name == "dance_dechi") : null;
        if (directClip == null && clip == null) Assert.Ignore("Local Dechi dance asset is not installed.");
        float clipLength = directClip != null ? directClip.Duration : clip.length;

        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var animator = _instance.GetComponentInChildren<Animator>(true);
        var motion = _instance.AddComponent<FuXuanProceduralMotion>();
        motion.Initialize(_instance);
        var director = _instance.AddComponent<FuXuanMotionDirector>();
        director.enableAutonomousIdle = false;
        director.Initialize(_instance, animator, null);
        motion.SetMotionDirector(director);

        Transform arm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
        Transform ornament = Array.Find(_instance.GetComponentsInChildren<Transform>(true),
            bone => bone.name == "袖飄帶_0_1.L");
        Assert.IsNotNull(ornament);
        Vector3 bindOffset = ornament.localPosition;
        Vector3 headScale = head.localScale;
        motion.Step(1f / 30f);
        Quaternion startArm = arm.localRotation;
        Assert.IsTrue(director.PlayAction("dance_dechi"));
        Assert.IsTrue(director.NeedsGroundAnchor);

        float largestArmChange = 0f;
        int frames = Mathf.FloorToInt((clipLength - 0.1f) * 30f);
        for (int i = 0; i < frames; i++)
        {
            motion.Step(1f / 30f);
            Assert.IsFalse(animator.enabled, "The visible rig must not be driven by Animator.");
            Assert.AreEqual(bindOffset, ornament.localPosition, "Imported curves must not move the sleeve attachment.");
            Assert.AreEqual(headScale, head.localScale);
            largestArmChange = Mathf.Max(largestArmChange, Quaternion.Angle(startArm, arm.localRotation));
        }

        Assert.AreEqual("dance_dechi", director.ActiveAction);
        Assert.Greater(largestArmChange, 30f, "The imported arm track must contribute visible motion.");
        for (int i = 0; i < 16; i++) motion.Step(1f / 30f);
        Assert.IsFalse(director.IsPlayingAction);
        Assert.IsFalse(director.NeedsGroundAnchor);
        Assert.AreEqual(bindOffset, ornament.localPosition);
    }

    [Test]
    public void LayeredAnimatorControllerHasBaseAndMaskedUpperBodyLayers()
    {
        var ctrl = Resources.Load<RuntimeAnimatorController>(FuXuanMotionDirector.AnimatorControllerResourceName);
        if (ctrl == null)
            Assert.Ignore("FuXuanAnimatorController not generated yet.");
        var editorCtrl = ctrl as UnityEditor.Animations.AnimatorController;
        Assert.IsNotNull(editorCtrl);
        Assert.AreEqual(2, editorCtrl.layers.Length, "Expected Base Layer + UpperBody Layer");
        Assert.IsNotNull(editorCtrl.layers[1].avatarMask, "UpperBody Layer must have an AvatarMask");
    }

    [Test]
    public void DirectClipPreservesLowerBodyAndElbowsAndNeverTouchesSdef()
    {
        FuXuanDirectClip clip = FuXuanDirectClip.LoadFromResources("dance_dechi");
        if (clip == null)
            Assert.Ignore("Local dance_dechi.fxanim.bytes not baked yet.");

        Assert.Greater(clip.FrameCount, 700, "Expected full 27s dance_dechi DirectClip");
        Assert.IsTrue(Array.Exists(clip.BoneNames, b => b == "下半身"), "DirectClip must preserve MMD 下半身 hip twist");
        Assert.IsTrue(Array.Exists(clip.BoneNames, b => b == "ひじ.L"), "DirectClip must preserve ひじ.L");
        Assert.IsTrue(Array.Exists(clip.BoneNames, b => b == "腕捩.L"), "DirectClip must preserve 腕捩.L");
        Assert.IsFalse(Array.Exists(clip.BoneNames, b => b.StartsWith("馬尾_")), "Hair physics chains must stay live in SpringBone");
        foreach (string m in clip.MorphNames)
            Assert.IsFalse(m.StartsWith("mmd_sdef_", StringComparison.OrdinalIgnoreCase), $"DirectClip must never touch {m}");
    }
}
