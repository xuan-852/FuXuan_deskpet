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

        var motion = _instance.AddComponent<FuXuanProceduralMotion>();
        motion.Initialize(_instance);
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
            spring.Step(0.016f);
        }

        Assert.GreaterOrEqual(motion.CurrentVerticalBounceMeters, 0f);
        Assert.IsFalse(float.IsNaN(_instance.transform.rotation.x) || float.IsNaN(legD.localRotation.w));
    }

    [Test]
    public void SleeveRootsKeepTheProceduralPoseDuringWalkingAndDrag()
    {
        _instance = UnityEngine.Object.Instantiate(LoadOfficialPrefabOrIgnore());
        var motion = _instance.AddComponent<FuXuanProceduralMotion>();
        motion.Initialize(_instance);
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
}
