using System;
using System.IO;
using FuXuan.Wallpaper;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 独立洞天壁纸 Player 构建器（与桌宠 Build/DesktopPet.exe 完全隔离）。
/// 通过环境变量 FU_XUAN_WALLPAPER_OUTPUT 指定输出 exe 路径（默认落到 E:\FuXuanLab\scratch 下的独立目录）。
/// </summary>
public static class WallpaperBuild
{
    public static void BuildStandalone()
    {
        ConfigureTextures();

        var shader = Resources.Load<Shader>("Wallpaper/DongtianWallpaper");
        if (shader == null)
        {
            Debug.LogError("[WallpaperBuild] Shader not found: Resources/Wallpaper/DongtianWallpaper");
            EditorApplication.Exit(2);
            return;
        }
        if (ShaderUtil.ShaderHasError(shader))
        {
            foreach (var msg in ShaderUtil.GetShaderMessages(shader))
                Debug.LogError("[WallpaperBuild] Shader msg: " + msg.message + "\n" + msg.messageDetails);
            EditorApplication.Exit(3);
            return;
        }

        // 保存并还原 PlayerSettings，避免污染桌宠主项目设置。
        // 不改动 ScriptingBackend / ApiCompatibilityLevel：Standalone 默认即 Mono2x + .NET 4.8，
        // 改这两项会在恢复时触发脚本重编译，导致批处理退出码变成 1 并留下配置差异。
        bool prevRunBg = PlayerSettings.runInBackground;
        bool prevResize = PlayerSettings.resizableWindow;
        int prevW = PlayerSettings.defaultScreenWidth;
        int prevH = PlayerSettings.defaultScreenHeight;
        FullScreenMode prevFmode = PlayerSettings.fullScreenMode;
        string prevProduct = PlayerSettings.productName;
        string prevCompany = PlayerSettings.companyName;

        string scenePath = "Assets/Scenes/DongtianWallpaper.unity";
        string buildPath = Environment.GetEnvironmentVariable("FU_XUAN_WALLPAPER_OUTPUT");
        if (string.IsNullOrWhiteSpace(buildPath))
            buildPath = @"E:\FuXuanLab\scratch\20261226-dongtian-wallpaper\player\DongtianWallpaper.exe";
        buildPath = Path.GetFullPath(buildPath);
        Directory.CreateDirectory(Path.GetDirectoryName(buildPath));
        Directory.CreateDirectory("Assets/Scenes");

        int exitCode = 1;
        try
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var host = new GameObject("DongtianWallpaper");
            host.AddComponent<DongtianWallpaperHost>();
            EditorSceneManager.SaveScene(scene, scenePath);

            PlayerSettings.runInBackground = true;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.productName = "FuXuanDongtianWallpaper";
            PlayerSettings.companyName = "FuXuanLab";

            var options = new BuildPlayerOptions
            {
                scenes = new[] { scenePath },
                locationPathName = buildPath,
                targetGroup = BuildTargetGroup.Standalone,
                target = BuildTarget.StandaloneWindows64,
                extraScriptingDefines = new string[0],
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log("[WallpaperBuild] result=" + report.summary.result + " size=" + report.summary.totalSize +
                      " time=" + report.summary.totalTime.TotalSeconds.ToString("F1") + "s -> " + buildPath);
            exitCode = report.summary.result == BuildResult.Succeeded ? 0 : 1;
        }
        finally
        {
            PlayerSettings.runInBackground = prevRunBg;
            PlayerSettings.resizableWindow = prevResize;
            PlayerSettings.defaultScreenWidth = prevW;
            PlayerSettings.defaultScreenHeight = prevH;
            PlayerSettings.fullScreenMode = prevFmode;
            PlayerSettings.productName = prevProduct;
            PlayerSettings.companyName = prevCompany;
            AssetDatabase.SaveAssets();
        }
        // 注意：必须在 finally 还原完 PlayerSettings 之后再退出，EditorApplication.Exit 会直接终止进程。
        EditorApplication.Exit(exitCode);
    }

    private static void ConfigureTextures()
    {
        string[] names = { "WallFar", "WallRoom", "WallBranch_Spring", "WallBranch_Summer", "WallBranch_Autumn", "WallBranch_Winter" };
        foreach (string n in names)
        {
            string path = "Assets/Resources/Wallpaper/" + n + ".png";
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null)
            {
                Debug.LogError("[WallpaperBuild] TextureImporter not found: " + path);
                continue;
            }
            ti.textureType = TextureImporterType.Default;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.filterMode = FilterMode.Bilinear;
            ti.maxTextureSize = 2048;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.sRGBTexture = true;
            ti.SaveAndReimport();
        }
        AssetDatabase.Refresh();
    }
}
