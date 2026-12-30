using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

public class BuildScript
{
    /// <summary>
    /// 完整构建 — 输出可执行文件到 Build/
    /// </summary>
    /// <summary>
    /// 决定是否清理 Library\Bee 缓存（增量构建保护）。
    /// 默认【保留】缓存走增量，仅显式 BEE_CLEAN_CACHE=1/true 才清理。
    /// 抽成纯函数便于单测，防止「每次全量重编译」回归。
    /// </summary>
    public static bool ShouldCleanBeeCache(string value)
    {
        return string.Equals(value, "1", System.StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "true", System.StringComparison.OrdinalIgnoreCase);
    }

    // A cached script assembly can compile even when the imported prefab has
    // lost its script bindings. A daily package must still support Live2D.
    private static void CheckDailyAvatar()
    {
        const string path = "Assets/Live2D/Models/Fuxuan/符玄.prefab";
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) throw new BuildFailedException("Missing Live2D prefab: " + path);
        var roots = prefab.GetComponentsInChildren<Live2D.Cubism.Core.CubismModel>(true);
        int meshes = prefab.GetComponentsInChildren<Live2D.Cubism.Core.CubismDrawable>(true).Length;
        int missing = prefab.GetComponentsInChildren<Component>(true).Count(x => x == null);
        bool moc = roots.Length == 1 && roots[0].Moc != null;
        Debug.Log($"[DailyAvatar] roots={roots.Length} meshes={meshes} moc={moc} missing={missing}");
        if (!moc || meshes == 0 || missing != 0)
            throw new BuildFailedException("Incomplete Cubism rig. Validate the imported model and rebuild in a clean worktree.");
    }

    public static void BuildDesktopPet()
    {
        // ★ P0 构建负载保护：Library\Bee 缓存清理改为显式开关。
        // 默认【保留】缓存走增量构建（避免每次全量重编译导致 CPU 打满/热保护）；
        // 仅当 build.ps1 显式传 -CleanBeeCache（设置 BEE_CLEAN_CACHE=1）时才清一次，
        // 用于确认缓存损坏/构建异常后的强制全量重建。
        bool cleanBeeCache = ShouldCleanBeeCache(
            System.Environment.GetEnvironmentVariable("BEE_CLEAN_CACHE"));
        string beeDir = "Library/Bee";
        if (cleanBeeCache && Directory.Exists(beeDir))
        {
            Debug.Log("[BuildScript] 清理 Bee 缓存（显式 -CleanBeeCache）");
            Directory.Delete(beeDir, true);
        }
        else
        {
            Debug.Log("[BuildScript] 保留 Bee 缓存，增量构建（需全量请在 build.ps1 加 -CleanBeeCache）");
        }

        // 默认沿用正式 Build 目录；自动化验收可通过 build.ps1 的
        // FU_XUAN_BUILD_OUTPUT 写入隔离位置，避免锁定用户正在运行的桌宠。
        string buildDir = System.Environment.GetEnvironmentVariable("FU_XUAN_BUILD_OUTPUT");
        if (string.IsNullOrWhiteSpace(buildDir))
            buildDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "Build"));
        buildDir = Path.GetFullPath(buildDir);
        string buildPath = Path.Combine(buildDir, "DesktopPet.exe");

        if (!Directory.Exists(buildDir))
            Directory.CreateDirectory(buildDir);

        // 查找所有场景
        string[] scenes = EditorBuildSettingsScene.GetActiveSceneList(
            EditorBuildSettings.scenes);

        if (scenes == null || scenes.Length == 0)
        {
            string[] guids = AssetDatabase.FindAssets("t:Scene");
            if (guids.Length > 0)
            {
                scenes = new string[guids.Length];
                for (int i = 0; i < guids.Length; i++)
                    scenes[i] = AssetDatabase.GUIDToAssetPath(guids[i]);
            }
        }

        if (scenes == null || scenes.Length == 0)
        {
            Debug.LogError("[BuildScript] 找不到任何场景!");
            EditorApplication.Exit(1);
            return;
        }

        Debug.Log($"[BuildScript] 场景: {string.Join(", ", scenes)}");
        Debug.Log($"[BuildScript] 输出路径: {buildPath}");

        bool daily = System.Environment.GetEnvironmentVariable("FU_XUAN_BUILD_DAILY") == "1";
        if (daily) CheckDailyAvatar();
        BuildPlayerOptions options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = buildPath,
            targetGroup = BuildTargetGroup.Standalone,
            target = BuildTarget.StandaloneWindows,
            extraScriptingDefines = daily
                ? new[] { "FX_DAILY" } : new string[0],
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;

        Debug.Log($"[BuildScript] 构建完成: {summary.result}, 耗时 {summary.totalTime.TotalSeconds:F1}s");

        if (summary.result != BuildResult.Succeeded)
            EditorApplication.Exit(1);
        else
            EditorApplication.Exit(0);
    }

    /// <summary>
    /// 构建独立 Live2D 参数探测窗口。它只有目标 Prefab 与 ProbeWindowController，
    /// 不包含桌宠场景或桌宠行为链路。
    /// </summary>
    public static void BuildLive2DProbeWindow()
    {
        const string prefabPath = "Assets/Live2D/Models/Fuxuan/符玄.prefab";
        const string scenePath = "Assets/Live2DProbe/ProbeWindow.unity";
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null) throw new FileNotFoundException("Probe prefab not found", prefabPath);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        GameObject host = new GameObject("Live2DProbeWindow");
        ProbeWindowController controller = host.AddComponent<ProbeWindowController>();
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        instance.name = "ProbeModel";
        var field = typeof(ProbeWindowController).GetField("modelRoot",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        field.SetValue(controller, instance);
        Directory.CreateDirectory(Path.GetDirectoryName(scenePath));
        EditorSceneManager.SaveScene(scene, scenePath);

        string output = System.Environment.GetEnvironmentVariable("FU_XUAN_BUILD_OUTPUT");
        if (string.IsNullOrWhiteSpace(output))
            output = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "Build"));
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(output);
        string path = Path.Combine(output, "Live2DProbe.exe");
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = new[] { scenePath }, locationPathName = path,
            targetGroup = BuildTargetGroup.Standalone, target = BuildTarget.StandaloneWindows,
            options = BuildOptions.None
        });
        Debug.Log("[BuildScript] Probe window build: " + report.summary.result + " -> " + path);
        EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
    }

    /// <summary>
    /// 快速编译验证 — 检查脚本编译 + ToolRegistry 初始化 + JSON Schema 合法性
    /// 由 build.ps1 -Quick 调用
    /// </summary>
    public static void VerifyCompile()
    {
        Debug.Log("[BuildScript] 编译验证模式启动...");

        // 1. 初始化 ToolRegistry（触发反射发现所有工具）
        Debug.Log("[BuildScript] 正在初始化 ToolRegistry...");
        ToolRegistry.Initialize();
        Debug.Log($"[BuildScript] ToolRegistry 已加载 {ToolRegistry.ToolCount} 个工具");

        // 2. 收集所有工具
        var allTools = new List<IPetTool>();
        var syncDict = typeof(ToolRegistry)
            .GetField("_syncTools", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var asyncDict = typeof(ToolRegistry)
            .GetField("_asyncTools", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        if (syncDict?.GetValue(null) is Dictionary<string, IPetTool> sync)
            allTools.AddRange(sync.Values);
        if (asyncDict?.GetValue(null) is Dictionary<string, IPetTool> async)
            allTools.AddRange(async.Values);

        // 3. 逐个验证 JSON Schema 合法性
        int passCount = 0;
        int failCount = 0;
        var errors = new List<string>();

        foreach (var tool in allTools.OrderBy(t => t.ToolName))
        {
            string json = tool.ToolParametersJson;
            try
            {
                var parsed = JObject.Parse(json);

                // 额外的健康检查：必须有 type 字段，且为 "object"
                string typeVal = parsed["type"]?.ToString();
                if (typeVal != "object")
                    errors.Add($"[{tool.ToolName}] type 应为 'object'，实际为 '{typeVal}'");

                // properties 如果存在，必须是 JObject
                if (parsed["properties"] != null && parsed["properties"]?.Type != JTokenType.Object)
                    errors.Add($"[{tool.ToolName}] properties 必须是对象");

                passCount++;
            }
            catch (System.Exception ex)
            {
                failCount++;
                errors.Add($"[{tool.ToolName}] JSON 解析失败: {ex.Message}");
            }
        }

        // 4. 报告结果
        Debug.Log($"[BuildScript] Schema 验证完成: {passCount} 通过, {failCount} 失败");
        if (errors.Count > 0)
        {
            foreach (var err in errors)
                Debug.LogError($"[BuildScript] {err}");
            EditorApplication.Exit(1);
            return;
        }

        Debug.Log("[BuildScript] 编译验证模式 — 全部通过 ✓");
        EditorApplication.Exit(0);
    }

    /// <summary>
    /// 运行所有 Editor 测试的入口点。
    /// 实际通过 Unity 命令行 -runTests 参数调用，
    /// 此方法仅用于前置准备和日志。
    /// </summary>
    public static void RunAllTests()
    {
        Debug.Log("[BuildScript] Editor 测试模式启动...");
        Debug.Log("[BuildScript] 测试运行由 Test Runner 框架管理（-runTests 参数）");
        // 此方法作为 -runTests 前的准备工作，保持简单
        EditorApplication.Exit(0);
    }
}
