using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 3D 符玄分层 Animator 构建器 + 原生 MMD 无损 DirectClip 烘焙管线（Phase B）：
/// - 对放入 Assets/Models/FuxuanOfficial/Animations/ 的 MMD 骨架 .fbx（经 scripts/blender/convert_vmd_to_fbx.py 导出），
///   以 Generic 模式保留全部中间骨骼（下半身/腕捩/手捩/肩P/肩C/30根手指），在世界空间按静止对齐偏移精确采样到
///   FuXuan_Official.prefab 骨架（同时执行脚底贴地校准与合并伴生 .morphs.json 表情轨），生成零损
///   Resources/CustomMotions/<name>.fxanim.bytes；
/// - 对非 MMD 第三方 Mixamo Humanoid .fbx 仍自动装配进双层 FuXuanAnimatorController（Base Layer + UpperBody AvatarMask）。
/// </summary>
public static class FuXuanAnimatorBuilder
{
    public const string OfficialFbxPath = "Assets/Models/FuxuanOfficial/FuXuan_Official.fbx";
    public const string OfficialPrefabPath = "Assets/Models/FuxuanOfficial/FuXuan_Official.prefab";
    public const string AnimationsDir = "Assets/Models/FuxuanOfficial/Animations";
    public const string ResourcesDir = "Assets/Models/FuxuanOfficial/Resources";
    public const string DirectMotionsDir = ResourcesDir + "/" + FuXuanDirectClip.ResourceSubdir;
    public const string MaskAssetPath = ResourcesDir + "/FuXuanUpperBodyMask.mask";
    public const string ControllerAssetPath = ResourcesDir + "/FuXuanAnimatorController.controller";
    public const string ManifestAssetPath = ResourcesDir + "/FuXuanCustomClipManifest.json";

    // 无损 DirectClip 采样的全身非物理骨骼白名单（绝不写入头发/裙摆/袖带链，让 FuXuanSpringBone 420 骨物理全程实时生效）
    private static readonly string[] DirectBodyBones =
    {
        "腰", "下半身", "上半身", "上半身2", "首", "頭",
        "肩P.L", "肩.L", "肩C.L", "腕.L", "腕捩.L", "ひじ.L", "手捩.L", "手首.L",
        "肩P.R", "肩.R", "肩C.R", "腕.R", "腕捩.R", "ひじ.R", "手捩.R", "手首.R",
        "足D.L", "ひざD.L", "足首D.L", "足先EX.L",
        "足D.R", "ひざD.R", "足首D.R", "足先EX.R",
        "親指０.L", "親指１.L", "親指２.L",
        "人指１.L", "人指２.L", "人指３.L",
        "中指１.L", "中指２.L", "中指３.L",
        "薬指１.L", "薬指２.L", "薬指３.L",
        "小指１.L", "小指２.L", "小指３.L",
        "親指０.R", "親指１.R", "親指２.R",
        "人指１.R", "人指２.R", "人指３.R",
        "中指１.R", "中指２.R", "中指３.R",
        "薬指１.R", "薬指２.R", "薬指３.R",
        "小指１.R", "小指２.R", "小指３.R",
    };

    [Serializable]
    private class ManifestFile
    {
        public List<ClipRecord> clips = new List<ClipRecord>();
    }

    [Serializable]
    private class ClipRecord
    {
        public string name;
        public string stateName;
        public float length;
        public bool upperBody;
        public bool loop;
        public bool directClip;
    }

    [Serializable]
    private class MorphJsonPayload
    {
        public float fps;
        public int frameCount;
        public MorphJsonTrack[] tracks;
    }

    [Serializable]
    private class MorphJsonTrack
    {
        public string name;
        public int[] frames;
        public float[] weights;
    }

    [MenuItem("FuXuan/Build Layered Animator & Bake VMD Clips")]
    public static void BuildMenu()
    {
        BuildLayeredController();
        Debug.Log("[FuXuanAnimatorBuilder] 分层 Animator 与无损 VMD 动作烘焙完成！");
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            BuildLayeredController();
            Debug.Log("[FuXuanAnimatorBuilder] CLI 构建成功！");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError("[FuXuanAnimatorBuilder] CLI 构建失败: " + ex);
            EditorApplication.Exit(1);
        }
    }

    public static AnimatorController BuildLayeredController()
    {
        EnsureFolder("Assets/Models/FuxuanOfficial");
        EnsureFolder(AnimationsDir);
        EnsureFolder(ResourcesDir);
        EnsureFolder(DirectMotionsDir);

        AvatarMask upperMask = BuildOrUpdateUpperBodyMask();

        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerAssetPath) != null)
            AssetDatabase.DeleteAsset(ControllerAssetPath);

        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerAssetPath);

        // Layer 0: Base Layer (全身动作，含默认 Empty 待机态)
        AnimatorStateMachine baseSm = controller.layers[0].stateMachine;
        AnimatorState baseEmpty = baseSm.AddState("Empty");
        baseSm.defaultState = baseEmpty;

        // Layer 1: UpperBody Layer (带 AvatarMask，仅覆盖腰以上，默认权重 0，仅播放上半身动作时由 MotionDirector 拉升至 1)
        var upperSm = new AnimatorStateMachine
        {
            name = "UpperBody",
            hideFlags = HideFlags.HideInHierarchy
        };
        AssetDatabase.AddObjectToAsset(upperSm, controller);
        AnimatorState upperEmpty = upperSm.AddState("UpperEmpty");
        upperSm.defaultState = upperEmpty;

        var upperLayer = new AnimatorControllerLayer
        {
            name = "UpperBody",
            stateMachine = upperSm,
            avatarMask = upperMask,
            blendingMode = AnimatorLayerBlendingMode.Override,
            defaultWeight = 0.0f
        };
        controller.AddLayer(upperLayer);

        var manifest = new ManifestFile();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1) 优先处理 MMD 原生骨架 FBX -> 无损采样烘焙 .fxanim.bytes（保留 下半身/腕捩/手捩/30指/VMD面部Morph）
        int directCount = BakeMmdDirectClips(manifest, usedNames);

        // 2) 其余非 MMD 的第三方 Humanoid FBX / .anim 装配进双层 AnimatorController
        var discoveredClips = DiscoverAnimationClips();
        foreach (var (clipKey, clip, isUpper) in discoveredClips)
        {
            string safeName = SanitizeStateName(clipKey);
            if (!usedNames.Add(safeName)) continue;

            string stateName = (isUpper ? "Upper_" : "Full_") + safeName;
            AnimatorStateMachine targetSm = isUpper ? upperSm : baseSm;
            AnimatorState st = targetSm.AddState(stateName);
            st.motion = clip;

            manifest.clips.Add(new ClipRecord
            {
                name = clipKey,
                stateName = stateName,
                length = Mathf.Max(0.25f, clip.length),
                upperBody = isUpper,
                loop = clip.isLooping,
                directClip = false
            });
        }

        string json = JsonUtility.ToJson(manifest, true);
        string fullManifestPath = Path.GetFullPath(ManifestAssetPath);
        File.WriteAllText(fullManifestPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log($"[FuXuanAnimatorBuilder] 已生成分层 Controller ({ControllerAssetPath}) | layers={controller.layers.Length} | directClips={directCount} | totalCustom={manifest.clips.Count}");
        return controller;
    }

    private static int BakeMmdDirectClips(ManifestFile manifest, HashSet<string> usedNames)
    {
        if (!AssetDatabase.IsValidFolder(AnimationsDir)) return 0;
        GameObject officialPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(OfficialPrefabPath);
        if (officialPrefab == null) return 0;

        int bakedCount = 0;
        string[] guids = AssetDatabase.FindAssets("t:Model", new[] { AnimationsDir });
        foreach (string guid in guids)
        {
            string fbxPath = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(fbxPath) || !fbxPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                continue;

            var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (importer == null) continue;

            var probeGo = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (probeGo == null) continue;
            var probeTransforms = probeGo.GetComponentsInChildren<Transform>(true);
            bool isMmdRig = probeTransforms.Any(t => t.name == "腰") && probeTransforms.Any(t => t.name == "足D.L");
            if (!isMmdRig) continue;

            // 确保以 Generic 模式导入，防止 Humanoid 重定向丢弃 下半身/腕捩/手捩 或截断 MMD 屈肘轴
            if (importer.animationType != ModelImporterAnimationType.Generic)
            {
                importer.animationType = ModelImporterAnimationType.Generic;
                importer.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
                importer.sourceAvatar = null;
                importer.SaveAndReimport();
            }

            AnimationClip genericClip = AssetDatabase.LoadAllAssetsAtPath(fbxPath)
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase));
            if (genericClip == null || genericClip.length < 0.05f) continue;

            string clipName = Path.GetFileNameWithoutExtension(fbxPath);
            string safeName = SanitizeStateName(clipName);
            if (!usedNames.Add(safeName)) continue;

            FuXuanDirectClip baked = SampleGenericClipToDirectClip(clipName, fbxPath, genericClip, officialPrefab);
            if (baked == null) continue;

            string outAssetPath = DirectMotionsDir + "/" + clipName + ".fxanim.bytes";
            File.WriteAllBytes(Path.GetFullPath(outAssetPath), FuXuanDirectClip.Serialize(baked));
            AssetDatabase.ImportAsset(outAssetPath);

            bool isUpper = clipName.StartsWith("upper_", StringComparison.OrdinalIgnoreCase);
            manifest.clips.Add(new ClipRecord
            {
                name = clipName,
                stateName = "Direct_" + safeName,
                length = baked.Duration,
                upperBody = isUpper,
                loop = clipName.StartsWith("idle", StringComparison.OrdinalIgnoreCase)
                    || clipName.StartsWith("sit", StringComparison.OrdinalIgnoreCase),
                directClip = true
            });
            bakedCount++;
            Debug.Log($"[FuXuanAnimatorBuilder] 无损烘焙 MMD DirectClip: {outAssetPath} | frames={baked.FrameCount} ({baked.Duration:F2}s) | bones={baked.BoneNames.Length} | morphs={baked.MorphNames.Length}");
        }
        return bakedCount;
    }

    private static FuXuanDirectClip SampleGenericClipToDirectClip(
        string clipName, string fbxPath, AnimationClip genericClip, GameObject officialPrefab)
    {
        var srcPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (srcPrefab == null) return null;

        GameObject srcWrapper = new GameObject("SrcAlignWrapper");
        GameObject srcRoot = UnityEngine.Object.Instantiate(srcPrefab, srcWrapper.transform, false);
        GameObject dstRoot = UnityEngine.Object.Instantiate(officialPrefab);
        try
        {
            // 严禁清零 srcRoot.localRotation！Blender bake_space_transform=False 导出的 FBX 根节点自带 (-90,0,0) Z-up→Y-up 旋转，
            // 必须保留 srcRoot 原始局部旋转，只在外层 srcWrapper 上做水平前向对齐。
            srcWrapper.transform.position = Vector3.zero;
            srcWrapper.transform.rotation = Quaternion.identity;
            srcWrapper.transform.localScale = Vector3.one;
            dstRoot.transform.position = Vector3.zero;
            dstRoot.transform.rotation = Quaternion.identity;
            dstRoot.transform.localScale = Vector3.one;

            var srcMap = BuildBoneMap(srcRoot.transform);
            var dstMap = BuildBoneMap(dstRoot.transform);

            // 1) 先采样 Frame 0（convert_vmd_to_fbx.py 显式写入的精确 PMX 静止姿态），
            //    在保留 Z-up→Y-up 的前提下用外层 srcWrapper 对齐前向，并校验 srcUp 与世界 +Y 一致！
            const float sampleFps = 30f;
            genericClip.SampleAnimation(srcRoot, 0f);
            if (srcMap.TryGetValue("頭", out Transform sHead) && srcMap.TryGetValue("腰", out Transform sHipsCheck))
            {
                Vector3 srcUp = (sHead.position - sHipsCheck.position).normalized;
                if (Vector3.Dot(srcUp, Vector3.up) < 0.85f)
                {
                    Quaternion fixUp = Quaternion.FromToRotation(srcUp, Vector3.up);
                    srcWrapper.transform.rotation = fixUp * srcWrapper.transform.rotation;
                }
            }
            Vector3 srcFwd = MeasureFacingForward(srcMap);
            Vector3 dstFwd = MeasureFacingForward(dstMap);
            float alignYaw = Vector3.SignedAngle(srcFwd, dstFwd, Vector3.up);
            srcWrapper.transform.rotation = Quaternion.Euler(0f, alignYaw, 0f) * srcWrapper.transform.rotation;

            // 2) 建立父级优先的骨骼列表与每根骨骼在精确静止姿态下的对齐偏移 align[b] = Inverse(srcRestWorld) * dstRestWorld
            var orderedDst = dstRoot.GetComponentsInChildren<Transform>(true);
            var whitelist = new HashSet<string>(DirectBodyBones, StringComparer.Ordinal);
            var matchedNames = new List<string>();
            var srcBones = new List<Transform>();
            var dstBones = new List<Transform>();
            var restAlign = new List<Quaternion>();

            foreach (Transform dstTr in orderedDst)
            {
                if (!whitelist.Contains(dstTr.name)) continue;
                if (!srcMap.TryGetValue(dstTr.name, out Transform srcTr) || srcTr == null) continue;

                matchedNames.Add(dstTr.name);
                srcBones.Add(srcTr);
                dstBones.Add(dstTr);
                restAlign.Add(Quaternion.Inverse(srcTr.rotation) * dstTr.rotation);
            }

            if (matchedNames.Count == 0) return null;

            srcMap.TryGetValue("腰", out Transform srcHips);
            dstMap.TryGetValue("腰", out Transform dstHips);
            dstMap.TryGetValue("足首D.L", out Transform dstAnkleL);
            dstMap.TryGetValue("足首D.R", out Transform dstAnkleR);
            dstMap.TryGetValue("足先EX.L", out Transform dstToeL);
            dstMap.TryGetValue("足先EX.R", out Transform dstToeR);
            dstMap.TryGetValue("手首.L", out Transform dstHandL);
            dstMap.TryGetValue("手首.R", out Transform dstHandR);

            Vector3 srcHipsRestWorld = srcHips != null ? srcHips.position : Vector3.zero;
            float dstMinFootRestY = GetLowestFootWorldY(dstAnkleL, dstAnkleR, dstToeL, dstToeR);
            Vector3 dstHipsRestWorld = dstHips != null ? dstHips.position : Vector3.zero;

            // Frame 0 为标定静止帧，正式 VMD 舞蹈从 Frame 1 (1/30s) 起采样
            int totalClipFrames = Mathf.Max(2, Mathf.RoundToInt(genericClip.length * sampleFps) + 1);
            int startFrame = totalClipFrames > 2 ? 1 : 0;
            int frameCount = totalClipFrames - startFrame;
            int boneCount = matchedNames.Count;

            var rootOffsets = new Vector3[frameCount];
            var boneRots = new Quaternion[frameCount * boneCount];

            // 用舞蹈首帧（Frame 1）的水平位置归零开场舞台偏移，同时保留真实垂直高度与全部局部舞步
            genericClip.SampleAnimation(srcRoot, startFrame / sampleFps);
            Vector3 srcHipsStart = srcHips != null ? srcHips.position : srcHipsRestWorld;

            for (int f = 0; f < frameCount; f++)
            {
                float t = Mathf.Min(genericClip.length, (f + startFrame) / sampleFps);
                genericClip.SampleAnimation(srcRoot, t);

                // 按父先子后的拓扑序写入世界旋转并回读精准 localRotation
                for (int b = 0; b < boneCount; b++)
                {
                    dstBones[b].rotation = srcBones[b].rotation * restAlign[b];
                    boneRots[f * boneCount + b] = dstBones[b].localRotation;
                }

                // 脚底贴地根位移计算（防止双鞋穿入任务栏，同时完整保留蹲起、弹跳与侧移律动）
                Vector3 rawDelta = srcHips != null ? (srcHips.position - srcHipsStart) : Vector3.zero;
                float clampedX = Mathf.Clamp(rawDelta.x, -0.24f, 0.24f);
                float clampedZ = Mathf.Clamp(rawDelta.z, -0.20f, 0.20f);
                float rawY = srcHips != null ? (srcHips.position.y - srcHipsRestWorld.y) : 0f;

                if (dstHips != null)
                    dstHips.position = dstHipsRestWorld + new Vector3(clampedX, rawY, clampedZ);
                float curMinFootY = GetLowestFootWorldY(dstAnkleL, dstAnkleR, dstToeL, dstToeR);
                float groundLift = curMinFootY < dstMinFootRestY ? (dstMinFootRestY - curMinFootY) : 0f;
                rootOffsets[f] = new Vector3(clampedX, rawY + groundLift, clampedZ);

                if (f == 60 || f == 270 || f == 645)
                {
                    Debug.Log($"[FuXuanAnimatorBuilder] 标志拍校验 F{f} ({f / 30f:F1}s): LH={dstHandL?.position:F2} RH={dstHandR?.position:F2} minFootY={curMinFootY + groundLift:F3} (rest={dstMinFootRestY:F3})");
                }

                if (dstHips != null)
                    dstHips.position = dstHipsRestWorld;
            }

            // 3) 加载伴生 .morphs.json（原版 VMD 面部表情曲线，自动剔除 SDEF 与不存在键）
            LoadMorphCurves(fbxPath, dstRoot, frameCount, sampleFps, out string[] morphNames, out float[] morphWeights);

            return new FuXuanDirectClip
            {
                Name = clipName,
                Fps = sampleFps,
                FrameCount = frameCount,
                BoneNames = matchedNames.ToArray(),
                RootOffsets = rootOffsets,
                BoneRotations = boneRots,
                MorphNames = morphNames,
                MorphWeights = morphWeights
            };
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(srcWrapper);
            UnityEngine.Object.DestroyImmediate(dstRoot);
        }
    }

    private static void LoadMorphCurves(
        string fbxPath, GameObject dstRoot, int frameCount, float fps,
        out string[] morphNames, out float[] morphWeights)
    {
        morphNames = Array.Empty<string>();
        morphWeights = Array.Empty<float>();

        string jsonFullPath = Path.ChangeExtension(Path.GetFullPath(fbxPath), ".morphs.json");
        if (!File.Exists(jsonFullPath)) return;

        var smr = dstRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
        Mesh mesh = smr != null ? smr.sharedMesh : null;
        if (mesh == null) return;

        var validShapes = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < mesh.blendShapeCount; i++)
        {
            string s = mesh.GetBlendShapeName(i);
            if (!s.StartsWith("mmd_sdef_", StringComparison.OrdinalIgnoreCase))
                validShapes.Add(s);
        }

        try
        {
            var payload = JsonUtility.FromJson<MorphJsonPayload>(File.ReadAllText(jsonFullPath, Encoding.UTF8));
            if (payload?.tracks == null || payload.tracks.Length == 0) return;

            var kept = new List<MorphJsonTrack>();
            foreach (var tr in payload.tracks)
            {
                if (tr == null || string.IsNullOrEmpty(tr.name) || tr.frames == null || tr.weights == null || tr.frames.Length == 0)
                    continue;
                if (validShapes.Contains(tr.name))
                    kept.Add(tr);
            }
            if (kept.Count == 0) return;

            int mCount = kept.Count;
            morphNames = new string[mCount];
            morphWeights = new float[frameCount * mCount];
            for (int m = 0; m < mCount; m++)
            {
                morphNames[m] = kept[m].name;
                int[] kFrames = kept[m].frames;
                float[] kVals = kept[m].weights;
                int cursor = 0;
                for (int f = 0; f < frameCount; f++)
                {
                    while (cursor + 1 < kFrames.Length && kFrames[cursor + 1] <= f)
                        cursor++;
                    float val;
                    if (f <= kFrames[0])
                        val = kVals[0];
                    else if (cursor + 1 >= kFrames.Length)
                        val = kVals[kVals.Length - 1];
                    else
                    {
                        float denom = Mathf.Max(1f, kFrames[cursor + 1] - kFrames[cursor]);
                        float alpha = Mathf.Clamp01((f - kFrames[cursor]) / denom);
                        val = Mathf.Lerp(kVals[cursor], kVals[cursor + 1], alpha);
                    }
                    morphWeights[f * mCount + m] = Mathf.Clamp(val, 0f, 100f);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[FuXuanAnimatorBuilder] 解析伴生表情文件失败 ({jsonFullPath}): {ex.Message}");
        }
    }

    private static float GetLowestFootWorldY(Transform ankleL, Transform ankleR, Transform toeL, Transform toeR)
    {
        float minY = float.MaxValue;
        if (ankleL != null) minY = Mathf.Min(minY, ankleL.position.y);
        if (ankleR != null) minY = Mathf.Min(minY, ankleR.position.y);
        if (toeL != null) minY = Mathf.Min(minY, toeL.position.y);
        if (toeR != null) minY = Mathf.Min(minY, toeR.position.y);
        return minY < float.MaxValue ? minY : 0f;
    }

    private static Vector3 MeasureFacingForward(Dictionary<string, Transform> map)
    {
        if (map.TryGetValue("頭", out Transform head) && map.TryGetValue("目.L", out Transform eyeL))
        {
            Vector3 eyePos = map.TryGetValue("目.R", out Transform eyeR)
                ? 0.5f * (eyeL.position + eyeR.position)
                : eyeL.position;
            Vector3 fwd = eyePos - head.position;
            fwd.y = 0f;
            if (fwd.sqrMagnitude > 1e-5f) return fwd.normalized;
        }
        if (map.TryGetValue("腕.L", out Transform armL) && map.TryGetValue("腕.R", out Transform armR))
        {
            Vector3 left = armL.position - armR.position;
            left.y = 0f;
            Vector3 fwd = Vector3.Cross(left, Vector3.up);
            if (fwd.sqrMagnitude > 1e-5f) return fwd.normalized;
        }
        return Vector3.forward;
    }

    private static Dictionary<string, Transform> BuildBoneMap(Transform root)
    {
        var map = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform tr in root.GetComponentsInChildren<Transform>(true))
        {
            if (!map.ContainsKey(tr.name))
                map[tr.name] = tr;
        }
        return map;
    }

    private static AvatarMask BuildOrUpdateUpperBodyMask()
    {
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskAssetPath);
        if (mask == null)
        {
            mask = new AvatarMask();
            AssetDatabase.CreateAsset(mask, MaskAssetPath);
        }

        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Root, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFootIK, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFootIK, false);

        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Body, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftHandIK, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightHandIK, true);

        EditorUtility.SetDirty(mask);
        return mask;
    }

    private static List<(string key, AnimationClip clip, bool isUpper)> DiscoverAnimationClips()
    {
        var result = new List<(string, AnimationClip, bool)>();
        if (!AssetDatabase.IsValidFolder(AnimationsDir)) return result;

        string[] guids = AssetDatabase.FindAssets("t:AnimationClip", new[] { AnimationsDir });
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path)) continue;

            UnityEngine.Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(path);
            foreach (var obj in subAssets)
            {
                if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase))
                {
                    string fileBase = Path.GetFileNameWithoutExtension(path);
                    bool isUpper = fileBase.StartsWith("upper_", StringComparison.OrdinalIgnoreCase);
                    result.Add((fileBase, clip, isUpper));
                    break;
                }
            }
        }
        return result;
    }

    private static string SanitizeStateName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Clip";
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw.Trim())
        {
            if (char.IsLetterOrDigit(c) || c == '_' || c >= 0x4E00)
                sb.Append(c);
            else
                sb.Append('_');
        }
        return sb.Length > 0 ? sb.ToString() : "Clip";
    }

    private static void EnsureFolder(string assetFolder)
    {
        if (AssetDatabase.IsValidFolder(assetFolder)) return;
        string parent = Path.GetDirectoryName(assetFolder)?.Replace('\\', '/');
        string name = Path.GetFileName(assetFolder);
        if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, name);
    }
}

/// <summary>
/// 放入 Assets/Models/FuxuanOfficial/Animations/ 的动画 FBX 自动导入配置：
/// - 含 MMD 骨骼的动作 FBX 保留 Generic 供无损 DirectClip 烘焙；
/// - 第三方 Mixamo 等 Humanoid FBX 自动配置 Humanoid 与贴地锁。
/// </summary>
public class FuXuanAnimationAutoImporter : AssetPostprocessor
{
    private void OnPreprocessModel()
    {
        if (string.IsNullOrEmpty(assetPath)) return;
        string norm = assetPath.Replace('\\', '/');
        if (!norm.StartsWith(FuXuanAnimatorBuilder.AnimationsDir + "/", StringComparison.OrdinalIgnoreCase))
            return;
        if (!norm.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
            return;

        var importer = assetImporter as ModelImporter;
        if (importer == null) return;

        importer.importAnimation = true;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
    }

    private void OnPreprocessAnimation()
    {
        if (string.IsNullOrEmpty(assetPath)) return;
        string norm = assetPath.Replace('\\', '/');
        if (!norm.StartsWith(FuXuanAnimatorBuilder.AnimationsDir + "/", StringComparison.OrdinalIgnoreCase))
            return;

        var importer = assetImporter as ModelImporter;
        if (importer == null) return;

        ModelImporterClipAnimation[] clips = importer.clipAnimations;
        if (clips == null || clips.Length == 0)
            clips = importer.defaultClipAnimations;

        if (clips != null && clips.Length > 0)
        {
            string baseName = Path.GetFileNameWithoutExtension(norm);
            for (int i = 0; i < clips.Length; i++)
            {
                clips[i].name = i == 0 ? baseName : $"{baseName}_{i}";
                clips[i].lockRootRotation = true;
                clips[i].lockRootHeightY = true;
                clips[i].lockRootPositionXZ = true;
                clips[i].keepOriginalOrientation = false;
                clips[i].keepOriginalPositionY = false;
                clips[i].heightFromFeet = true;
                clips[i].keepOriginalPositionXZ = false;
                clips[i].loopTime = baseName.StartsWith("idle", StringComparison.OrdinalIgnoreCase)
                                 || baseName.StartsWith("sit", StringComparison.OrdinalIgnoreCase);
            }
            importer.clipAnimations = clips;
        }
    }
}
