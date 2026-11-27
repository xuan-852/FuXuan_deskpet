using System;
using System.IO;
using UnityEngine;

/// <summary>
/// 3D 符玄实机可调视觉与比例配置（可选从 {DataRoot}/visual_profile_3d.json 热加载）。
/// 所有字段默认值均严格对齐已验收的二次元五头身与 HSR NPR 基准，缺失文件或字段时安全回落。
/// </summary>
[Serializable]
public class FuXuanVisualProfile
{
    public const string FileName = "visual_profile_3d.json";

    // 取景、清晰度与光学
    public float modelScale = 1.0f;
    public float verticalOffset = 0f;
    public float cameraFov = 18f;
    public int msaaLevel = 4; // 1 / 2 / 4

    // 描边与英雄光
    public float outlineWidthScale = 1.0f;
    public float cameraLightBlend = 0.65f;

    // 色彩微调（仅在 overrideColors = true 时覆盖 52 材质预设）
    public bool overrideColors = false;
    public float hairHueShift = 0.005f;
    public float hairBrightness = 1.01f;
    public float skinWarmth = 0.16f;

    // 动漫骨骼比例与站姿微调（等比无剪切，保留官方原模匀称头身与自然臂长）
    public float headScaleX = 1.05f;
    public float headScaleY = 1.05f;
    public float headScaleZ = 1.05f;
    public float legHeightScale = 1.00f;
    public float armIdleSpreadOffsetDeg = 0f;

    public void ClampSafe()
    {
        modelScale = Mathf.Clamp(modelScale, 0.4f, 3.0f);
        verticalOffset = Mathf.Clamp(verticalOffset, -400f, 400f);
        cameraFov = Mathf.Clamp(cameraFov, 10f, 40f);
        msaaLevel = msaaLevel >= 4 ? 4 : (msaaLevel >= 2 ? 2 : 1);
        outlineWidthScale = Mathf.Clamp(outlineWidthScale, 0.25f, 2.5f);
        cameraLightBlend = Mathf.Clamp01(cameraLightBlend);
        hairHueShift = Mathf.Clamp(hairHueShift, -0.15f, 0.15f);
        hairBrightness = Mathf.Clamp(hairBrightness, 0.6f, 1.35f);
        skinWarmth = Mathf.Clamp(skinWarmth, -0.35f, 0.45f);
        headScaleX = Mathf.Clamp(headScaleX, 0.85f, 1.45f);
        headScaleY = Mathf.Clamp(headScaleY, 0.85f, 1.55f);
        headScaleZ = Mathf.Clamp(headScaleZ, 0.85f, 1.45f);
        legHeightScale = Mathf.Clamp(legHeightScale, 0.78f, 1.10f);
        armIdleSpreadOffsetDeg = Mathf.Clamp(armIdleSpreadOffsetDeg, -14f, 14f);
    }

    public static FuXuanVisualProfile LoadOrDefault(out bool loadedFromDisk, out string resolvedPath)
    {
        loadedFromDisk = false;
        resolvedPath = "";
        var profile = new FuXuanVisualProfile();
        try
        {
            string root = DataPathConfig.DataRoot;
            if (!string.IsNullOrEmpty(root))
            {
                resolvedPath = Path.Combine(root, FileName);
                if (File.Exists(resolvedPath))
                {
                    string json = File.ReadAllText(resolvedPath);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        JsonUtility.FromJsonOverwrite(json, profile);
                        loadedFromDisk = true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[FuXuanVisualProfile] 读取失败，回退默认基准: {ex.Message}");
        }

        profile.ClampSafe();
        return profile;
    }
}
