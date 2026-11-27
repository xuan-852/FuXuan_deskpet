using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 导入并规范化配置官方 3D 符玄 FBX（Humanoid 骨架 + 69 个 BlendShape + 暖调二次元 Cel 材质 + Prefab）。
/// 注意：官方模型与贴图仅限本地非商用，已被 .gitignore 排除，不进入 Git 分发。
/// </summary>
public static class FuXuanOfficialImporter
{
    public const string FbxPath = "Assets/Models/FuxuanOfficial/FuXuan_Official.fbx";
    public const string MaterialsDir = "Assets/Models/FuxuanOfficial/Materials";
    public const string PrefabPath = "Assets/Models/FuxuanOfficial/FuXuan_Official.prefab";
    public const string ResourcesPrefabPath = "Assets/Models/FuxuanOfficial/Resources/FuXuan_Official.prefab";
    public const string TextureDir = "Assets/Models/Fuxuan/星穹铁道—符玄_by_崩坏：星穹铁道_ec490043e06acfd189c43a5d5453c2d4";

    internal static readonly (string humanBone, string mmdBone)[] HumanBoneMap =
    {
        // 躯干与头部
        ("Hips", "腰"),
        ("Spine", "上半身"),
        ("Chest", "上半身2"),
        ("Neck", "首"),
        ("Head", "頭"),
        ("LeftEye", "目.L"),
        ("RightEye", "目.R"),

        // 上肢
        ("LeftShoulder", "肩.L"),
        ("LeftUpperArm", "腕.L"),
        ("LeftLowerArm", "ひじ.L"),
        ("LeftHand", "手首.L"),
        ("RightShoulder", "肩.R"),
        ("RightUpperArm", "腕.R"),
        ("RightLowerArm", "ひじ.R"),
        ("RightHand", "手首.R"),

        // 下肢：必须绑定带真实蒙皮顶点的 *D 链，不能绑 0 顶点的 IK 骨（足/ひざ/足首）
        ("LeftUpperLeg", "足D.L"),
        ("LeftLowerLeg", "ひざD.L"),
        ("LeftFoot", "足首D.L"),
        ("LeftToes", "足先EX.L"),
        ("RightUpperLeg", "足D.R"),
        ("RightLowerLeg", "ひざD.R"),
        ("RightFoot", "足首D.R"),
        ("RightToes", "足先EX.R"),

        // 左手指
        ("Left Thumb Proximal", "親指０.L"),
        ("Left Thumb Intermediate", "親指１.L"),
        ("Left Thumb Distal", "親指２.L"),
        ("Left Index Proximal", "人指１.L"),
        ("Left Index Intermediate", "人指２.L"),
        ("Left Index Distal", "人指３.L"),
        ("Left Middle Proximal", "中指１.L"),
        ("Left Middle Intermediate", "中指２.L"),
        ("Left Middle Distal", "中指３.L"),
        ("Left Ring Proximal", "薬指１.L"),
        ("Left Ring Intermediate", "薬指２.L"),
        ("Left Ring Distal", "薬指３.L"),
        ("Left Little Proximal", "小指１.L"),
        ("Left Little Intermediate", "小指２.L"),
        ("Left Little Distal", "小指３.L"),

        // 右手指
        ("Right Thumb Proximal", "親指０.R"),
        ("Right Thumb Intermediate", "親指１.R"),
        ("Right Thumb Distal", "親指２.R"),
        ("Right Index Proximal", "人指１.R"),
        ("Right Index Intermediate", "人指２.R"),
        ("Right Index Distal", "人指３.R"),
        ("Right Middle Proximal", "中指１.R"),
        ("Right Middle Intermediate", "中指２.R"),
        ("Right Middle Distal", "中指３.R"),
        ("Right Ring Proximal", "薬指１.R"),
        ("Right Ring Intermediate", "薬指２.R"),
        ("Right Ring Distal", "薬指３.R"),
        ("Right Little Proximal", "小指１.R"),
        ("Right Little Intermediate", "小指２.R"),
        ("Right Little Distal", "小指３.R"),
    };

    private enum MaterialPresetKind
    {
        Dress,
        DressLining,
        Hair,
        FaceSkin,
        MouthInner,
        LegSkin,
        LegGoldAccent,
        Eye,
        EyeLineOrBrow,
        EyeWhite,
        EyeSparkle,
        EyeShadowTransparent,
        FacialDecalTransparent,
        SilkOverlayTransparent,
        MetalOrOrnament,
    }

    [MenuItem("FuXuan/3D/Setup Official FBX + Anime Toon Prefab")]
    public static void SetupMenu()
    {
        SetupInternal(exitWhenDone: false);
    }

    public static void SetupFromCommandLine()
    {
        SetupInternal(exitWhenDone: true);
    }

    private static void SetupInternal(bool exitWhenDone)
    {
        try
        {
            ConfigureTextures();
            var materials = BuildAnimeToonMaterials();
            ConfigureFbxImporter(materials);
            if (File.Exists("Assets/Models/FuxuanOfficial/Resources/FuXuan_Physics.json"))
                AssetDatabase.ImportAsset("Assets/Models/FuxuanOfficial/Resources/FuXuan_Physics.json");
            FuXuanAnimatorBuilder.BuildLayeredController();
            var prefab = BuildOfficialPrefab(materials);
            ValidateImportedAssets(prefab);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[FuXuanOfficialImporter] 官方 3D 符玄配置完成（Humanoid + 暖调赛璐璐材质 + Prefab）");
            if (exitWhenDone) EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError("[FuXuanOfficialImporter] 失败: " + ex);
            if (exitWhenDone) EditorApplication.Exit(1);
        }
    }

    private static void ConfigureTextures()
    {
        if (!Directory.Exists(TextureDir))
            throw new DirectoryNotFoundException("找不到官方贴图目录: " + TextureDir);

        foreach (string file in Directory.GetFiles(TextureDir, "*.*", SearchOption.TopDirectoryOnly))
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext != ".png" && ext != ".jpg") continue;
            string assetPath = file.Replace('\\', '/');
            var texImporter = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (texImporter == null) continue;

            bool needsReimport = false;
            string name = Path.GetFileName(assetPath);
            bool alphaTransparent = name == "裙3.png" || name == "表情.png" || name == "toon3.png";

            // The PMX places clothing and shoe UV islands in the second U tile.
            // Clamp would flatten the entire island to a single strip of edge pixels.
            bool repeatsHorizontally = name == "裙.png" || name == "裙3.png"
                || name == "下裙.png" || name == "下裙2.png";
            bool clampAll = name == "1.png" || name == "2342.jpg" || name == "met5.png"
                || name == "mc1.png" || name == "mc3.png"
                || name.StartsWith("toon", StringComparison.OrdinalIgnoreCase);
            if (repeatsHorizontally && texImporter.wrapModeU != TextureWrapMode.Repeat)
            {
                texImporter.wrapModeU = TextureWrapMode.Repeat;
                needsReimport = true;
            }
            else if (clampAll && (texImporter.wrapModeU != TextureWrapMode.Clamp || texImporter.wrapModeV != TextureWrapMode.Clamp))
            {
                texImporter.wrapMode = TextureWrapMode.Clamp;
                needsReimport = true;
            }

            if (!texImporter.sRGBTexture)
            {
                texImporter.sRGBTexture = true;
                needsReimport = true;
            }
            if (texImporter.alphaIsTransparency != alphaTransparent)
            {
                texImporter.alphaIsTransparency = alphaTransparent;
                needsReimport = true;
            }
            if (texImporter.mipmapEnabled)
            {
                // 桌面二次元贴图关闭 Mipmap 可显著减少远缩桌宠时的线条糊化
                texImporter.mipmapEnabled = false;
                needsReimport = true;
            }
            if (texImporter.filterMode != FilterMode.Bilinear)
            {
                texImporter.filterMode = FilterMode.Bilinear;
                needsReimport = true;
            }
            if (needsReimport)
                texImporter.SaveAndReimport();
        }
    }

    private static Texture2D LoadOfficialTexture(string fileName)
    {
        string path = $"{TextureDir}/{fileName}";
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (tex == null)
            Debug.LogWarning($"[FuXuanOfficialImporter] 贴图未找到: {path}");
        return tex;
    }

    private static Dictionary<string, Material> BuildAnimeToonMaterials()
    {
        if (!AssetDatabase.IsValidFolder(MaterialsDir))
        {
            if (!AssetDatabase.IsValidFolder("Assets/Models/FuxuanOfficial"))
                AssetDatabase.CreateFolder("Assets/Models", "FuxuanOfficial");
            AssetDatabase.CreateFolder("Assets/Models/FuxuanOfficial", "Materials");
        }

        Shader opaqueShader = Shader.Find("FuXuan/AnimeToon");
        Shader transShader = Shader.Find("FuXuan/AnimeToonTransparent");
        Shader hairShader = Shader.Find("FuXuan/AnimeHair");
        Shader eyebrowShader = Shader.Find("FuXuan/AnimeEyebrowThroughHair");
        if (opaqueShader == null || transShader == null || hairShader == null || eyebrowShader == null)
            throw new InvalidOperationException("找不到 FuXuan/AnimeToon、AnimeToonTransparent、AnimeHair 或 AnimeEyebrowThroughHair Shader");

        var importer = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
        if (importer == null)
            throw new FileNotFoundException("找不到官方 FBX: " + FbxPath);

        // 先按 Generic 导入确保可读到 52 个原始材质名
        if (importer.animationType == ModelImporterAnimationType.None || !importer.importBlendShapes)
        {
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.importBlendShapes = true;
            importer.SaveAndReimport();
        }

        var importedRoot = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (importedRoot == null)
            throw new InvalidOperationException("无法加载 FBX GameObject: " + FbxPath);

        var renderer = importedRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (renderer == null || renderer.sharedMesh == null)
            throw new InvalidOperationException("FBX 缺少 SkinnedMeshRenderer");

        var slotNames = renderer.sharedMaterials.Select(m => m != null ? m.name : "").Distinct().Where(n => !string.IsNullOrEmpty(n)).ToList();
        var result = new Dictionary<string, Material>(StringComparer.Ordinal);

        foreach (string slotName in slotNames)
        {
            string matPath = $"{MaterialsDir}/{SanitizeFileName(slotName)}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            (MaterialPresetKind kind, string texName) spec = ClassifyMaterialSlot(slotName);
            Shader targetShader = opaqueShader;
            if (spec.kind == MaterialPresetKind.EyeShadowTransparent || spec.kind == MaterialPresetKind.FacialDecalTransparent)
                targetShader = transShader;
            else if (spec.kind == MaterialPresetKind.Hair)
                targetShader = hairShader;
            else if (spec.kind == MaterialPresetKind.EyeLineOrBrow)
                targetShader = eyebrowShader;
            if (mat == null)
            {
                mat = new Material(targetShader);
                mat.name = slotName;
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else if (mat.shader != targetShader)
            {
                mat.shader = targetShader;
            }

            ApplyWarmAnimePreset(mat, spec.kind, LoadOfficialTexture(spec.texName));
            EditorUtility.SetDirty(mat);
            result[slotName] = mat;
        }

        return result;
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }

    private static (MaterialPresetKind kind, string texName) ClassifyMaterialSlot(string name)
    {
        // 半透明与脸部表情叠层
        if (name == "上半身+") return (MaterialPresetKind.SilkOverlayTransparent, "裙3.png");
        if (name == "目影") return (MaterialPresetKind.EyeShadowTransparent, "脸.png");
        if (name == "表情") return (MaterialPresetKind.FacialDecalTransparent, "表情.png");

        // 脸部与眼睛
        if (name == "顏")
            return (MaterialPresetKind.FaceSkin, "脸.png");
        if (name == "口齒")
            return (MaterialPresetKind.MouthInner, "脸.png");
        if (name == "眉目" || name == "二重")
            return (MaterialPresetKind.EyeLineOrBrow, "脸.png");
        if (name == "眼")
            return (MaterialPresetKind.Eye, "脸.png");
        if (name == "白目")
            return (MaterialPresetKind.EyeWhite, "脸.png");
        if (name == "目光")
            return (MaterialPresetKind.EyeSparkle, "脸.png");

        // 头发
        if (name == "髪" || name == "馬尾")
            return (MaterialPresetKind.Hair, "髪.png");

        // 双腿与袜子（下裙.png 中包含皮肤+白袜细节；足七星为贴身金丝装饰，禁外描边防白袜噪点）
        if (name == "足")
            return (MaterialPresetKind.LegSkin, "下裙.png");
        if (name == "足七星")
            return (MaterialPresetKind.LegGoldAccent, "下裙.png");

        // 金属与发/胸饰品
        if (name == "髮飾" || name == "髮飾穗" || name == "星盤金屬" || name == "星盤al"
            || name == "額飾" || name == "額飾al" || name == "耳墜")
            return (MaterialPresetKind.MetalOrOrnament, "裙.png");

        // 带 + 号的服装内衬（法线朝内，禁用外扩描边防重影）
        if (name.EndsWith("+"))
        {
            if (name == "頸飾+" || name == "腕花邊+" || name == "上衣花邊+" || name == "外袖+" || name == "裙下擺+")
                return (MaterialPresetKind.DressLining, "裙1.png");
            if (name == "下裙+")
                return (MaterialPresetKind.DressLining, "下裙2.png");
            if (name == "鞋+" || name == "裙飾2+" || name == "右袖2+" || name == "左袖2+")
                return (MaterialPresetKind.DressLining, "下裙.png");
            return (MaterialPresetKind.DressLining, "裙.png");
        }

        // 外层主服装（下裙.png / 裙.png）
        if (name == "右袖2" || name == "左袖2" || name == "下裙" || name == "裙飾2" || name == "鞋")
            return (MaterialPresetKind.Dress, "下裙.png");

        return (MaterialPresetKind.Dress, "裙.png");
    }

    private static void ApplyWarmAnimePreset(Material mat, MaterialPresetKind kind, Texture2D mainTex)
    {
        if (mainTex != null) mat.SetTexture("_MainTex", mainTex);

        // 默认基础值：锐利二次元二阶赛璐璐 + 暖暗紫红细描边
        mat.SetColor("_Color", new Color(1.00f, 0.99f, 1.00f, 1f));
        mat.SetFloat("_HueShift", 0.0f);
        mat.SetFloat("_Saturation", 1.22f);
        mat.SetFloat("_Warmth", 0.06f);
        mat.SetFloat("_ValueScale", 1.05f);
        mat.SetFloat("_FlatFace", 0.0f);
        mat.SetColor("_ShadowColor", new Color(0.88f, 0.78f, 0.91f, 1f));
        mat.SetFloat("_ShadowThreshold", 0.02f);
        mat.SetFloat("_ShadowSmooth", 0.018f);
        mat.SetFloat("_FaceWarmShadow", 0.04f);
        if (mat.HasProperty("_FaceBlush")) mat.SetFloat("_FaceBlush", 0.0f);
        if (mat.HasProperty("_HairStylize")) mat.SetFloat("_HairStylize", 0.0f);
        if (mat.HasProperty("_HairHaloStrength")) mat.SetFloat("_HairHaloStrength", 0.0f);
        if (mat.HasProperty("_EyeGlow")) mat.SetFloat("_EyeGlow", 0.0f);
        if (mat.HasProperty("_MatCapTex")) mat.SetTexture("_MatCapTex", null);
        if (mat.HasProperty("_MatCapStrength")) mat.SetFloat("_MatCapStrength", 0.0f);
        if (mat.HasProperty("_ToonRampTex")) mat.SetTexture("_ToonRampTex", LoadOfficialTexture("toon2.png"));
        if (mat.HasProperty("_ToonRampStrength")) mat.SetFloat("_ToonRampStrength", 0.50f);
        if (mat.HasProperty("_CameraLightBlend")) mat.SetFloat("_CameraLightBlend", 0.65f);
        if (mat.HasProperty("_StencilRef")) mat.SetFloat("_StencilRef", 0.0f);
        if (mat.HasProperty("_DepthBias")) mat.SetFloat("_DepthBias", 0.0f);
        if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", new Color(1.00f, 0.90f, 0.96f, 1f));
        if (mat.HasProperty("_RimStrength")) mat.SetFloat("_RimStrength", 0.20f);
        if (mat.HasProperty("_OutlineEnable")) mat.SetFloat("_OutlineEnable", 1.0f);
        if (mat.HasProperty("_OutlineColor")) mat.SetColor("_OutlineColor", new Color(0.28f, 0.13f, 0.22f, 1f));
        if (mat.HasProperty("_OutlineWidth")) mat.SetFloat("_OutlineWidth", 0.0022f);
        if (mat.HasProperty("_CullMode")) mat.SetFloat("_CullMode", 2.0f);
        if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.0f);
        if (mat.HasProperty("_AlphaScale")) mat.SetFloat("_AlphaScale", 1.0f);

        switch (kind)
        {
            case MaterialPresetKind.Hair:
                // HSR 标准头发：清透樱粉受光面（正面刘海不落入暗灰带）+ 保留 髪.png 发丝笔触 + 官方 1.png 分段天使环 + toon2.png 阶调 + Stencil 额头柔影
                mat.SetColor("_Color", new Color(1.00f, 0.86f, 0.93f, 1f));
                mat.SetFloat("_HueShift", 0.005f);
                mat.SetFloat("_Saturation", 1.24f);
                mat.SetFloat("_Warmth", 0.12f);
                mat.SetFloat("_ValueScale", 1.01f);
                if (mat.HasProperty("_HairStylize")) mat.SetFloat("_HairStylize", 0.65f);
                if (mat.HasProperty("_MatCapTex")) mat.SetTexture("_MatCapTex", LoadOfficialTexture("1.png"));
                if (mat.HasProperty("_MatCapStrength")) mat.SetFloat("_MatCapStrength", 1.15f);
                if (mat.HasProperty("_ToonRampTex")) mat.SetTexture("_ToonRampTex", LoadOfficialTexture("toon2.png"));
                if (mat.HasProperty("_ToonRampStrength")) mat.SetFloat("_ToonRampStrength", 0.55f);
                if (mat.HasProperty("_CameraLightBlend")) mat.SetFloat("_CameraLightBlend", 0.70f);
                mat.SetColor("_ShadowColor", new Color(0.86f, 0.65f, 0.81f, 1f));
                mat.SetFloat("_ShadowThreshold", -0.02f);
                mat.SetFloat("_ShadowSmooth", 0.045f);
                if (mat.HasProperty("_FaceShadowColor")) mat.SetColor("_FaceShadowColor", new Color(0.92f, 0.80f, 0.87f, 1f));
                if (mat.HasProperty("_HairShadowOffsetY")) mat.SetFloat("_HairShadowOffsetY", 0.009f);
                if (mat.HasProperty("_HairShadowOffsetX")) mat.SetFloat("_HairShadowOffsetX", 0.002f);
                mat.SetColor("_OutlineColor", new Color(0.46f, 0.20f, 0.30f, 1f));
                mat.SetFloat("_OutlineWidth", 0.0018f);
                mat.SetFloat("_RimStrength", 0.16f);
                break;

            case MaterialPresetKind.FaceSkin:
                // 脸部写 Stencil=1 接收刘海额头投影 + 官方 toon3.png 柔桃粉阴影 + 细腻轮廓描边
                mat.SetColor("_Color", new Color(1.00f, 0.96f, 0.95f, 1f));
                mat.SetFloat("_HueShift", -0.004f);
                mat.SetFloat("_Saturation", 1.08f);
                mat.SetFloat("_Warmth", 0.16f);
                mat.SetFloat("_ValueScale", 1.00f);
                mat.SetFloat("_FlatFace", 1.0f);
                if (mat.HasProperty("_ToonRampTex")) mat.SetTexture("_ToonRampTex", LoadOfficialTexture("toon3.png"));
                if (mat.HasProperty("_ToonRampStrength")) mat.SetFloat("_ToonRampStrength", 0.60f);
                if (mat.HasProperty("_StencilRef")) mat.SetFloat("_StencilRef", 1.0f);
                if (mat.HasProperty("_FaceBlush")) mat.SetFloat("_FaceBlush", 0.10f);
                mat.SetColor("_ShadowColor", new Color(0.94f, 0.80f, 0.82f, 1f));
                mat.SetFloat("_FaceWarmShadow", 0.06f);
                mat.SetFloat("_RimStrength", 0.0f);
                mat.SetColor("_OutlineColor", new Color(0.48f, 0.25f, 0.30f, 1f));
                mat.SetFloat("_OutlineWidth", 0.0014f);
                break;

            case MaterialPresetKind.MouthInner:
                // 嘴唇折线与口腔：轻微视角前推防 Z-fighting，加深暖红棕唇线让小尺寸下小嘴清晰可爱，禁描边防下巴黑斑
                mat.SetColor("_Color", new Color(0.76f, 0.48f, 0.52f, 1f));
                mat.SetFloat("_FlatFace", 1.0f);
                mat.SetFloat("_Saturation", 1.28f);
                mat.SetFloat("_Warmth", 0.12f);
                mat.SetFloat("_ValueScale", 0.70f);
                mat.SetFloat("_FaceWarmShadow", 0.08f);
                if (mat.HasProperty("_DepthBias")) mat.SetFloat("_DepthBias", 1.0f);
                mat.SetFloat("_RimStrength", 0.0f);
                mat.SetFloat("_OutlineEnable", 0.0f);
                break;

            case MaterialPresetKind.EyeLineOrBrow:
                // HSR 标准眉眼透刘海 Shader：未遮挡实色，被刘海 (Stencil=2) 遮挡时 56% 半透显形
                mat.SetColor("_Color", new Color(0.56f, 0.32f, 0.42f, 1f));
                mat.SetFloat("_Saturation", 1.24f);
                mat.SetFloat("_Warmth", 0.08f);
                mat.SetFloat("_ValueScale", 0.54f);
                if (mat.HasProperty("_ThroughHairAlpha")) mat.SetFloat("_ThroughHairAlpha", 0.56f);
                break;

            case MaterialPresetKind.LegSkin:
                mat.SetColor("_Color", new Color(1.00f, 0.98f, 1.00f, 1f));
                mat.SetFloat("_HueShift", 0.0f);
                mat.SetFloat("_Saturation", 1.06f);
                mat.SetFloat("_Warmth", 0.05f);
                mat.SetFloat("_ValueScale", 1.10f);
                if (mat.HasProperty("_ToonRampTex")) mat.SetTexture("_ToonRampTex", LoadOfficialTexture("toon4.png"));
                if (mat.HasProperty("_ToonRampStrength")) mat.SetFloat("_ToonRampStrength", 0.60f);
                mat.SetColor("_ShadowColor", new Color(0.92f, 0.84f, 0.92f, 1f));
                mat.SetFloat("_ShadowThreshold", 0.01f);
                mat.SetFloat("_ShadowSmooth", 0.022f);
                mat.SetColor("_OutlineColor", new Color(0.46f, 0.30f, 0.44f, 1f));
                mat.SetFloat("_OutlineWidth", 0.0017f);
                break;

            case MaterialPresetKind.LegGoldAccent:
                // 白袜表面金色星纹装饰：保留暖金二阶明暗，禁用背面挤出描边防止白袜黑斑
                mat.SetColor("_Color", new Color(1.00f, 0.98f, 0.98f, 1f));
                mat.SetFloat("_Saturation", 1.16f);
                mat.SetFloat("_Warmth", 0.12f);
                mat.SetFloat("_ValueScale", 1.08f);
                mat.SetColor("_ShadowColor", new Color(0.90f, 0.82f, 0.88f, 1f));
                mat.SetFloat("_OutlineEnable", 0.0f);
                break;

            case MaterialPresetKind.Eye:
                // 符玄星晶眼眸：柔深紫霞上虹膜 + 柔香槟粉金下月牙 + 官方 2342.jpg 星晶 MatCap（避免刺眼橘红）
                mat.SetColor("_Color", new Color(1.00f, 0.97f, 1.00f, 1f));
                mat.SetFloat("_FlatFace", 1.0f);
                if (mat.HasProperty("_EyeGlow")) mat.SetFloat("_EyeGlow", 0.82f);
                if (mat.HasProperty("_MatCapTex")) mat.SetTexture("_MatCapTex", LoadOfficialTexture("2342.jpg"));
                if (mat.HasProperty("_MatCapStrength")) mat.SetFloat("_MatCapStrength", 0.48f);
                mat.SetFloat("_Saturation", 1.14f);
                mat.SetFloat("_Warmth", 0.04f);
                mat.SetFloat("_ValueScale", 0.96f);
                mat.SetFloat("_FaceWarmShadow", 0.0f);
                mat.SetFloat("_RimStrength", 0.0f);
                mat.SetFloat("_OutlineEnable", 0.0f);
                break;

            case MaterialPresetKind.EyeWhite:
                // 通透冷白眼白（禁止泛黄暗灰）
                mat.SetColor("_Color", new Color(0.99f, 0.99f, 1.02f, 1f));
                mat.SetFloat("_FlatFace", 1.0f);
                mat.SetFloat("_Saturation", 0.88f);
                mat.SetFloat("_Warmth", -0.04f);
                mat.SetFloat("_ValueScale", 1.06f);
                mat.SetFloat("_FaceWarmShadow", 0.0f);
                mat.SetFloat("_RimStrength", 0.0f);
                mat.SetFloat("_OutlineEnable", 0.0f);
                break;

            case MaterialPresetKind.EyeSparkle:
                // 纯白高光星点自发光增强（关闭 _EyeGlow 染色以保持纯白星点锐度）
                mat.SetColor("_Color", Color.white);
                mat.SetFloat("_FlatFace", 1.0f);
                if (mat.HasProperty("_EyeGlow")) mat.SetFloat("_EyeGlow", 0.0f);
                mat.SetFloat("_Saturation", 0.50f);
                mat.SetFloat("_Warmth", 0.0f);
                mat.SetFloat("_ValueScale", 1.35f);
                mat.SetFloat("_FaceWarmShadow", 0.0f);
                mat.SetFloat("_RimStrength", 0.0f);
                mat.SetFloat("_OutlineEnable", 0.0f);
                break;

            case MaterialPresetKind.EyeShadowTransparent:
                // 压轻上眼睑阴影透明度并转为轻柔浅紫，防止眼瞳发暗空洞
                mat.SetColor("_Color", new Color(0.96f, 0.86f, 0.98f, 1f));
                mat.SetFloat("_FlatFace", 1.0f);
                mat.SetFloat("_Saturation", 1.05f);
                mat.SetFloat("_Warmth", 0.04f);
                mat.SetFloat("_ValueScale", 1.12f);
                mat.SetFloat("_AlphaScale", 0.12f);
                mat.SetFloat("_CullMode", 0.0f);
                break;

            case MaterialPresetKind.FacialDecalTransparent:
                // 柔和淡玫瑰粉红晕（仅 blush/happy 显露，避免过饱和橘红块）
                mat.SetColor("_Color", new Color(1.00f, 0.72f, 0.82f, 0.78f));
                mat.SetFloat("_FlatFace", 1.0f);
                mat.SetFloat("_Saturation", 1.10f);
                mat.SetFloat("_Warmth", 0.00f);
                mat.SetFloat("_ValueScale", 1.00f);
                mat.SetFloat("_AlphaScale", 1.0f);
                mat.SetFloat("_CullMode", 0.0f);
                break;

            case MaterialPresetKind.SilkOverlayTransparent:
                mat.SetFloat("_FlatFace", 0.0f);
                mat.SetFloat("_Saturation", 1.20f);
                mat.SetFloat("_Warmth", 0.07f);
                mat.SetFloat("_Cutoff", 1.01f);
                mat.SetFloat("_AlphaScale", 1.0f);
                mat.SetFloat("_CullMode", 2.0f);
                mat.SetFloat("_OutlineEnable", 0.0f);
                break;

            case MaterialPresetKind.MetalOrOrnament:
                mat.SetFloat("_Saturation", 1.24f);
                mat.SetFloat("_Warmth", 0.14f);
                mat.SetFloat("_ValueScale", 1.06f);
                if (mat.HasProperty("_MatCapTex")) mat.SetTexture("_MatCapTex", LoadOfficialTexture("met5.png"));
                if (mat.HasProperty("_MatCapStrength")) mat.SetFloat("_MatCapStrength", 0.55f);
                if (mat.HasProperty("_ToonRampTex")) mat.SetTexture("_ToonRampTex", LoadOfficialTexture("toon5.png"));
                if (mat.HasProperty("_ToonRampStrength")) mat.SetFloat("_ToonRampStrength", 0.65f);
                mat.SetColor("_ShadowColor", new Color(0.86f, 0.74f, 0.86f, 1f));
                mat.SetFloat("_RimStrength", 0.24f);
                mat.SetFloat("_OutlineWidth", 0.0016f);
                break;

            case MaterialPresetKind.DressLining:
                mat.SetFloat("_OutlineEnable", 0.0f);
                break;
        }
    }

    private static void ConfigureFbxImporter(Dictionary<string, Material> materials)
    {
        var importer = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
        if (importer == null)
            throw new FileNotFoundException("找不到官方 FBX: " + FbxPath);

        importer.globalScale = 1.0f;
        importer.useFileScale = true;
        importer.importBlendShapes = true;
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;

        // 绑定所有 52 个外置暖调赛璐璐材质，防止覆盖
        foreach (var kv in materials)
        {
            var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), kv.Key);
            importer.AddRemap(id, kv.Value);
        }

        // 先确保用 Generic 读取完整原始骨骼姿态来构建 SkeletonBone 表
        if (importer.animationType != ModelImporterAnimationType.Generic)
        {
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.SaveAndReimport();
        }

        var root = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (root == null)
            throw new InvalidOperationException("无法加载 FBX 以读取骨骼表: " + FbxPath);

        var transforms = root.GetComponentsInChildren<Transform>(true);
        var byName = new Dictionary<string, Transform>(StringComparer.Ordinal);
        var skeletonBones = new List<SkeletonBone>(transforms.Length);
        foreach (var tr in transforms)
        {
            if (!byName.ContainsKey(tr.name))
                byName[tr.name] = tr;
            skeletonBones.Add(new SkeletonBone
            {
                name = tr.name,
                position = tr.localPosition,
                rotation = tr.localRotation,
                scale = tr.localScale
            });
        }

        var humanBones = new List<HumanBone>(HumanBoneMap.Length);
        foreach (var (humanName, mmdName) in HumanBoneMap)
        {
            if (!byName.ContainsKey(mmdName))
            {
                Debug.LogWarning($"[FuXuanOfficialImporter] 缺少预期骨骼: {humanName} -> {mmdName}");
                continue;
            }
            humanBones.Add(new HumanBone
            {
                humanName = humanName,
                boneName = mmdName,
                limit = new HumanLimit { useDefaultValues = true }
            });
        }

        var hd = new HumanDescription
        {
            human = humanBones.ToArray(),
            skeleton = skeletonBones.ToArray(),
            upperArmTwist = 0.5f,
            lowerArmTwist = 0.5f,
            upperLegTwist = 0.5f,
            lowerLegTwist = 0.5f,
            armStretch = 0.05f,
            legStretch = 0.05f,
            feetSpacing = 0.0f,
            hasTranslationDoF = false
        };

        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.animationType = ModelImporterAnimationType.Human;
        importer.humanDescription = hd;
        importer.SaveAndReimport();

        var so = new SerializedObject(importer);
        var rigErr = so.FindProperty("m_RigImportErrors")?.stringValue ?? "";
        var rigWarn = so.FindProperty("m_RigImportWarnings")?.stringValue ?? "";
        Debug.Log($"[FuXuanOfficialImporter] Rig 诊断: errors='{rigErr}' warnings='{rigWarn}'");
    }

    private static GameObject BuildOfficialPrefab(Dictionary<string, Material> materials)
    {
        var fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (fbxAsset == null)
            throw new InvalidOperationException("FBX 加载失败: " + FbxPath);

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset);
        try
        {
            instance.name = "FuXuan_Official";
            var animator = instance.GetComponent<Animator>();
            if (animator == null)
                animator = instance.AddComponent<Animator>();

            var avatar = AssetDatabase.LoadAllAssetsAtPath(FbxPath).OfType<Avatar>().FirstOrDefault();
            if (avatar != null)
                animator.avatar = avatar;

            // 不再挂载旧版破损 Generic FuXuanController（其无 RootT.y 曲线会导致 Humanoid 臀骨归零下沉）；
            // 动作由 FuXuanProceduralMotion 驱动，后续若挂载新制作的标准 Humanoid 控制器会自动生效。
            animator.runtimeAnimatorController = null;
            animator.applyRootMotion = false;

            var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr != null)
            {
                var assigned = new Material[smr.sharedMaterials.Length];
                for (int i = 0; i < assigned.Length; i++)
                {
                    var oldMat = smr.sharedMaterials[i];
                    if (oldMat != null && materials.TryGetValue(oldMat.name, out var customMat))
                        assigned[i] = customMat;
                    else
                        assigned[i] = oldMat;
                }
                smr.sharedMaterials = assigned;
            }

            if (!AssetDatabase.IsValidFolder("Assets/Models/FuxuanOfficial/Resources"))
                AssetDatabase.CreateFolder("Assets/Models/FuxuanOfficial", "Resources");

            var prefab = PrefabUtility.SaveAsPrefabAsset(instance, PrefabPath);
            PrefabUtility.SaveAsPrefabAsset(instance, ResourcesPrefabPath);
            return prefab;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    private static void ValidateImportedAssets(GameObject prefab)
    {
        var avatar = AssetDatabase.LoadAllAssetsAtPath(FbxPath).OfType<Avatar>().FirstOrDefault();
        var smr = prefab != null ? prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
        var mesh = smr != null ? smr.sharedMesh : null;
        var anim = prefab != null ? prefab.GetComponent<Animator>() : null;
        var head = anim != null ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
        var leftEye = anim != null ? anim.GetBoneTransform(HumanBodyBones.LeftEye) : null;
        var rightEye = anim != null ? anim.GetBoneTransform(HumanBodyBones.RightEye) : null;
        string facingInfo = (head != null && leftEye != null && rightEye != null)
            ? (0.5f * (leftEye.position + rightEye.position) - head.position).ToString("F3")
            : "unknown";

        var uv7 = new List<Vector3>();
        if (mesh != null) mesh.GetUVs(7, uv7);

        Debug.Log(
            $"[FuXuanOfficialImporter] 校验结果: avatarValid={(avatar != null && avatar.isValid)}, " +
            $"avatarHuman={(avatar != null && avatar.isHuman)}, " +
            $"verts={(mesh != null ? mesh.vertexCount : -1)}, " +
            $"blendShapes={(mesh != null ? mesh.blendShapeCount : -1)}, " +
            $"uv7SmoothNormals={uv7.Count}, " +
            $"materials={(smr != null ? smr.sharedMaterials.Length : -1)}, " +
            $"bounds={(smr != null ? smr.bounds.ToString() : "none")}, " +
            $"eyeFromHead={facingInfo}, " +
            $"prefabAnimator={(anim != null && anim.avatar != null)}"
        );

        if (avatar == null || !avatar.isValid || !avatar.isHuman)
            throw new InvalidOperationException("Humanoid Avatar 构建失败，请检查骨骼映射日志！");
        if (mesh == null || mesh.blendShapeCount < 60)
            throw new InvalidOperationException($"BlendShape 数量异常: {(mesh != null ? mesh.blendShapeCount : -1)}");
        if (uv7.Count != mesh.vertexCount)
            throw new InvalidOperationException($"平滑法线 UV7 烘焙缺失: {uv7.Count}/{mesh.vertexCount}");
    }
}

/// <summary>
/// 每次导入 FuXuan_Official.fbx 时自动烘焙切线空间平滑法线至 UV7（TEXCOORD7），
/// 解决硬边接缝处倒置外壳描边断裂与噪点问题（兼容蒙皮与 BlendShape 变形）。
/// </summary>
public class FuXuanSmoothNormalPostprocessor : AssetPostprocessor
{
    private void OnPostprocessModel(GameObject root)
    {
        if (root == null || string.IsNullOrEmpty(assetPath)) return;
        if (!assetPath.EndsWith("FuXuan_Official.fbx", StringComparison.OrdinalIgnoreCase)) return;

        int bakedMeshes = 0;
        foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr != null && smr.sharedMesh != null)
            {
                BakeTangentSpaceSmoothNormalsToUv7(smr.sharedMesh);
                bakedMeshes++;
            }
        }
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf != null && mf.sharedMesh != null)
            {
                BakeTangentSpaceSmoothNormalsToUv7(mf.sharedMesh);
                bakedMeshes++;
            }
        }
        if (bakedMeshes > 0)
            Debug.Log($"[FuXuanSmoothNormalPostprocessor] 已为 {assetPath} 烘焙切线空间平滑法线至 UV7 (meshes={bakedMeshes})");
    }

    public static void BakeTangentSpaceSmoothNormalsToUv7(Mesh mesh)
    {
        if (mesh == null) return;
        Vector3[] verts = mesh.vertices;
        Vector3[] normals = mesh.normals;
        if (verts == null || normals == null || verts.Length == 0 || normals.Length != verts.Length) return;

        Vector4[] tangents = mesh.tangents;
        if (tangents == null || tangents.Length != verts.Length)
        {
            mesh.RecalculateTangents();
            tangents = mesh.tangents;
        }
        if (tangents == null || tangents.Length != verts.Length) return;

        // 按 0.1mm 量化位置聚合共享顶点法线，计算平滑外扩方向
        var sumByPos = new Dictionary<(int, int, int), Vector3>(verts.Length / 2);
        for (int i = 0; i < verts.Length; i++)
        {
            var key = (
                Mathf.RoundToInt(verts[i].x * 10000f),
                Mathf.RoundToInt(verts[i].y * 10000f),
                Mathf.RoundToInt(verts[i].z * 10000f)
            );
            if (sumByPos.TryGetValue(key, out Vector3 acc))
                sumByPos[key] = acc + normals[i];
            else
                sumByPos[key] = normals[i];
        }

        var uv7 = new List<Vector3>(verts.Length);
        for (int i = 0; i < verts.Length; i++)
        {
            var key = (
                Mathf.RoundToInt(verts[i].x * 10000f),
                Mathf.RoundToInt(verts[i].y * 10000f),
                Mathf.RoundToInt(verts[i].z * 10000f)
            );
            Vector3 n = normals[i].sqrMagnitude > 1e-8f ? normals[i].normalized : Vector3.up;
            Vector3 smoothOS = sumByPos[key].sqrMagnitude > 1e-8f ? sumByPos[key].normalized : n;

            Vector4 tan = tangents[i];
            Vector3 t = new Vector3(tan.x, tan.y, tan.z);
            if (t.sqrMagnitude < 1e-8f)
            {
                uv7.Add(Vector3.forward);
                continue;
            }
            t.Normalize();
            // Gram-Schmidt 正交化保证 TBN 严格正交
            t = (t - n * Vector3.Dot(n, t));
            t = t.sqrMagnitude > 1e-8f ? t.normalized : Vector3.right;
            Vector3 b = Vector3.Cross(n, t) * (tan.w >= 0f ? 1f : -1f);

            Vector3 smoothTS = new Vector3(
                Vector3.Dot(smoothOS, t),
                Vector3.Dot(smoothOS, b),
                Vector3.Dot(smoothOS, n)
            );
            uv7.Add(smoothTS.sqrMagnitude > 1e-8f ? smoothTS.normalized : Vector3.forward);
        }

        mesh.SetUVs(7, uv7);
    }
}
