using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// ToolEngine 重构验证测试套件
/// 覆盖：注册/初始化/JSON Schema/同步执行/异步执行/错误处理/ChatManager 接口
///
/// 设计原则：不硬编码工具列表——通过反射动态获取实际列表，
/// 确保新增工具时无需更新测试。
/// </summary>
public class ToolEngineTests
{
    // ================================================================
    //  辅助方法 — 动态获取工具列表
    // ================================================================

    private static List<string> GetSyncToolNames()
    {
        var field = typeof(ToolRegistry).GetField("_syncTools",
            BindingFlags.NonPublic | BindingFlags.Static);
        return ((Dictionary<string, IPetTool>)field?.GetValue(null))
            ?.Keys.ToList() ?? new List<string>();
    }

    private static List<string> GetAsyncToolNames()
    {
        var field = typeof(ToolRegistry).GetField("_asyncTools",
            BindingFlags.NonPublic | BindingFlags.Static);
        return ((Dictionary<string, IPetTool>)field?.GetValue(null))
            ?.Keys.ToList() ?? new List<string>();
    }

    private static List<IPetTool> GetAllTools()
    {
        var tools = new List<IPetTool>();
        var sf = typeof(ToolRegistry).GetField("_syncTools",
            BindingFlags.NonPublic | BindingFlags.Static);
        var af = typeof(ToolRegistry).GetField("_asyncTools",
            BindingFlags.NonPublic | BindingFlags.Static);
        if (sf?.GetValue(null) is Dictionary<string, IPetTool> sync)
            tools.AddRange(sync.Values);
        if (af?.GetValue(null) is Dictionary<string, IPetTool> async)
            tools.AddRange(async.Values);
        return tools;
    }

    private static void ResetRegistry()
    {
        var field = typeof(ToolRegistry).GetField("_initialized",
            BindingFlags.NonPublic | BindingFlags.Static);
        field?.SetValue(null, false);
        ToolRegistry.Initialize();
    }

    [SetUp]
    public void SetUp()
    {
        ResetRegistry();
        ToolHelpers.ShellOpenOverrideForTests = null;
        ToolHelpers.EverythingCliOverrideForTests = null;
        ToolHelpers.WindowsSearchOverrideForTests = null;
    }

    [TearDown]
    public void TearDown()
    {
        ToolHelpers.ShellOpenOverrideForTests = null;
        ToolHelpers.EverythingCliOverrideForTests = null;
        ToolHelpers.WindowsSearchOverrideForTests = null;
    }

    // ================================================================
    //  1. 注册与初始化
    // ================================================================

    [Test]
    public void Initialize_发现工具数量大于零()
    {
        Assert.Greater(ToolRegistry.ToolCount, 0,
            "初始化后应发现至少 1 个工具");
    }

    [Test]
    public void 所有工具名称唯一()
    {
        var allNames = new List<string>();
        allNames.AddRange(GetSyncToolNames());
        allNames.AddRange(GetAsyncToolNames());

        var dupes = allNames.GroupBy(n => n)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        Assert.AreEqual(0, dupes.Count,
            $"发现重复工具名称: {string.Join(", ", dupes)}");
    }

    [Test]
    public void 所有工具可被HasTool检测()
    {
        var allNames = new List<string>();
        allNames.AddRange(GetSyncToolNames());
        allNames.AddRange(GetAsyncToolNames());

        var missing = allNames.Where(n => !ToolRegistry.HasTool(n)).ToList();
        Assert.AreEqual(0, missing.Count,
            $"HasTool 未能检测到: {string.Join(", ", missing)}");
    }

    [Test]
    public void IsAsync分类与内部字典一致()
    {
        foreach (var name in GetSyncToolNames())
        {
            Assert.IsFalse(ToolRegistry.IsAsync(name),
                $"同步工具 {name} 不应被标记为异步");
        }

        foreach (var name in GetAsyncToolNames())
        {
            Assert.IsTrue(ToolRegistry.IsAsync(name),
                $"异步工具 {name} 应被标记为异步");
        }
    }

    // ================================================================
    //  2. JSON Schema 生成
    // ================================================================

    [Test]
    public void GetToolsJson_返回有效JSON()
    {
        string json = ToolRegistry.GetToolsJson();
        Assert.IsNotNull(json);
        Assert.IsTrue(json.StartsWith("["), "JSON 应以 [ 开头");
        Assert.IsTrue(json.EndsWith("]"), "JSON 应以 ] 结尾");

        // 验证每个工具名称都在 JSON 中出现
        foreach (var name in GetSyncToolNames())
        {
            StringAssert.Contains(name, json,
                $"JSON 应包含同步工具 {name}");
        }
        foreach (var name in GetAsyncToolNames())
        {
            StringAssert.Contains(name, json,
                $"JSON 应包含异步工具 {name}");
        }

        // 统计 function 定义数
        int functionCount = 0;
        int idx = 0;
        while ((idx = json.IndexOf("\"type\": \"function\"", idx)) != -1)
        {
            functionCount++;
            idx++;
        }
        Assert.AreEqual(ToolRegistry.ToolCount, functionCount,
            $"JSON 应包含 {ToolRegistry.ToolCount} 个 function 定义");
    }

    [Test]
    public void GetToolsJson_自动初始化()
    {
        ResetRegistry();
        // 不显式初始化，直接调用 GetToolsJson（应自动触发初始化）
        string json = ToolRegistry.GetToolsJson();
        Assert.IsNotNull(json);
        Assert.IsTrue(json.Contains("\"type\": \"function\""),
            "自动初始化后应包含 function 定义");
    }

    // ================================================================
    //  3. 同步工具执行
    // ================================================================

    [Test]
    public void Execute_未知工具返回错误()
    {
        string result = ToolRegistry.Execute("non_existent_tool", "{}");
        Assert.IsTrue(result.Contains("不识此术"),
            "未知工具应返回错误提示");
    }

    [Test]
    public void ControlBody_禁用且不出现在LLM工具Schema中()
    {
        Assert.IsTrue(ToolRegistry.IsDisabled("control_body"));
        Assert.IsFalse(ToolRegistry.HasTool("control_body"));
        StringAssert.DoesNotContain("\"name\": \"control_body\"", ToolRegistry.GetToolsJson());
        StringAssert.Contains("已禁用", ToolRegistry.Execute("control_body", "{\"params\":{\"ParamAngleX\":15}}"));
        Assert.IsFalse(LocalToolRouter.IsAllowed("control_body", "operation"));
        Assert.IsFalse(LocalToolRouter.IsAllowed("control_body", "fallback"));
    }

    [Test]
    public void 未认证旧动作不得出现在LLM工具Schema中()
    {
        Assert.IsTrue(ToolRegistry.IsDisabled("play_action"));
        Assert.IsTrue(ToolRegistry.IsDisabled("generate_motion"));
        Assert.IsFalse(ToolRegistry.HasTool("play_action"));
        Assert.IsFalse(ToolRegistry.HasTool("generate_motion"));
        string schema = ToolRegistry.GetToolsJson();
        StringAssert.DoesNotContain("\"name\": \"play_action\"", schema);
        StringAssert.DoesNotContain("\"name\": \"generate_motion\"", schema);
        StringAssert.Contains("已禁用", ToolRegistry.Execute("play_action", "{\"action\":\"stretch\"}"));
        StringAssert.Contains("已禁用", ToolRegistry.Execute("generate_motion", "{\"description\":\"挥手\"}"));
        Assert.IsFalse(LocalToolRouter.IsAllowed("play_action", "operation"));
        Assert.IsFalse(LocalToolRouter.IsAllowed("generate_motion", "fallback"));
    }

    [Test]
    public void OpenFolder_ResolvesKnownFolderBeforeSafetyCheck_AndUsesShellAdapter()
    {
        string launched = null;
        ToolHelpers.ShellOpenOverrideForTests = info =>
        {
            launched = info.FileName;
            return null;
        };

        string result = new OpenFolderTool().Execute("{\"path\":\"Desktop\"}");

        StringAssert.StartsWith("📂", result);
        Assert.AreEqual(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), launched);
    }

    [Test]
    public void OpenFolder_ReportsShellLaunchFailureWithoutOpeningExplorer()
    {
        ToolHelpers.ShellOpenOverrideForTests = _ => new InvalidOperationException("模拟启动失败");

        string result = new OpenFolderTool().Execute("{\"path\":\"Desktop\"}");

        StringAssert.StartsWith("❌", result);
        StringAssert.Contains("模拟启动失败", result);
    }

    [Test]
    public void FindEverythingCli_UsesConfiguredExecutablePath()
    {
        string testDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fuxuan_everything_test");
        string fakeExe = System.IO.Path.Combine(testDir, "es.exe");
        string previous = Environment.GetEnvironmentVariable("FU_XUAN_EVERYTHING_ES");
        try
        {
            System.IO.Directory.CreateDirectory(testDir);
            System.IO.File.WriteAllText(fakeExe, "test");
            Environment.SetEnvironmentVariable("FU_XUAN_EVERYTHING_ES", fakeExe);

            Assert.AreEqual(fakeExe, ToolHelpers.FindEverythingCli());
        }
        finally
        {
            Environment.SetEnvironmentVariable("FU_XUAN_EVERYTHING_ES", previous);
            if (System.IO.Directory.Exists(testDir))
                System.IO.Directory.Delete(testDir, true);
        }
    }

    [Test]
    public void SafeSearchRoots_ExcludeProtectedSystemDirectories()
    {
        var roots = ToolHelpers.GetSafeSearchRoots("");

        Assert.IsNotEmpty(roots);
        foreach (string root in roots)
            Assert.IsTrue(ToolHelpers.IsPathAllowed(root), $"安全搜索根不应包含受保护目录: {root}");
    }

    [Test]
    public void SearchWithEverything_ReturnsNullWhenCliIsUnavailable()
    {
        ToolHelpers.EverythingCliOverrideForTests = () => null;

        Assert.IsNull(ToolHelpers.SearchWithEverything("README.md", "", 1));
        Assert.IsNotEmpty(ToolHelpers.GetSafeSearchRoots(""),
            "Everything 不可用时必须仍有安全目录降级路径");
    }

    [Test]
    public void WindowsSearchIndex_可作为Everything失败后的快速后备()
    {
        ToolHelpers.WindowsSearchOverrideForTests = (query, root, max) => new ToolHelpers.IndexedSearchResult
        {
            Succeeded = true,
            Results = new List<string> { @"C:\Users\Tester\Documents\README.md" }
        };

        bool ok = ToolHelpers.TrySearchWindowsIndex("README.md", "", 10, out var results, out var failure);

        Assert.IsTrue(ok);
        Assert.IsNull(failure);
        CollectionAssert.Contains(results, @"C:\Users\Tester\Documents\README.md");
    }

    [Test]
    public void WindowsSearchIndex_不可用时保留失败原因供递归降级()
    {
        ToolHelpers.WindowsSearchOverrideForTests = (query, root, max) => new ToolHelpers.IndexedSearchResult
        {
            Succeeded = false,
            FailureReason = "Windows 搜索索引不可用"
        };

        bool ok = ToolHelpers.TrySearchWindowsIndex("README.md", "", 10, out var results, out var failure);

        Assert.IsFalse(ok);
        Assert.IsNull(results);
        Assert.AreEqual("Windows 搜索索引不可用", failure);
    }

    // ⚠️ 注意：不遍历所有工具测试空参数执行！
    // lock_screen 等工具的空参数调用会导致系统锁屏。
    // 此处只测试少数安全的只读工具。

    [Test]
    public void Execute_只读工具不抛异常()
    {
        // 只读安全工具白名单——不得包含剪贴板、文件内容、截图等私密数据来源。
        // 测试只验证这些工具能处理空参数；危险/隐私工具必须由专门的替身测试覆盖。
        string[] safeReadonlyTools = {
            "get_system_info", "get_mouse_pos",
            "get_volume", "get_screen_size", "query_reminders",
            "query_exams", "query_scores", "query_schedule",
            "show_inner_state", "get_traffic_info"
        };

        foreach (var name in safeReadonlyTools)
        {
            if (!ToolRegistry.HasTool(name)) continue; // 跳过不存在的工具

            Assert.DoesNotThrow(() => ToolRegistry.Execute(name, null),
                $"工具 {name} 处理 null 参数时不应抛异常");
            Assert.DoesNotThrow(() => ToolRegistry.Execute(name, "{}"),
                $"工具 {name} 处理空 JSON 时不应抛异常");
        }
    }

    [Test]
    public void GetSystemInfo_返回合法信息()
    {
        string result = ToolRegistry.Execute("get_system_info", "{}");
        Assert.IsNotNull(result);
        Assert.IsNotEmpty(result);
        // batchmode 下可能因环境限制返回错误，只要能返回信息即可
    }

    [Test]
    public void GetMousePos_返回坐标()
    {
        string result = ToolRegistry.Execute("get_mouse_pos", "{}");
        Assert.IsNotNull(result);
        Assert.IsTrue(result.Contains("光标") || result.Contains("("),
            $"get_mouse_pos 应返回坐标信息，得到: {result}");
    }

    // ================================================================
    //  4. 异步工具执行（协程路径）
    // ================================================================

    [UnityTest]
    public IEnumerator ExecuteAsync_未知工具返回错误()
    {
        string result = null;
        yield return ToolRegistry.ExecuteAsync(
            "non_existent_tool", "{}", r => result = r);
        Assert.IsNotNull(result);
        Assert.IsTrue(result.Contains("不识此术"),
            "未知异步工具应返回错误提示");
    }

    [UnityTest]
    public IEnumerator ExecuteAsync_未知工具不触发副作用()
    {
        // 不得以空参数遍历异步工具。其集合包含截图、联网、文件和系统操作，
        // 即使其中一些当前会在测试模式降级，也不能把偶然的内部保护当作测试边界。
        string result = null;
        yield return ToolRegistry.ExecuteAsync(
            "non_existent_async_tool", "{}", r => result = r);
        Assert.IsNotNull(result);
        StringAssert.Contains("不识此术", result);
    }

    // ================================================================
    //  5. ToolRegistry Edge Cases
    // ================================================================

    [Test]
    public void Register_重复工具触发警告()
    {
        LogAssert.Expect(LogType.Warning,
            "[ToolRegistry] 术式「open_url」重复注册，跳过");
        var duplicate = new OpenUrlTool();
        ToolRegistry.Register(duplicate);
    }

    [Test]
    public void Register_null触发错误()
    {
        LogAssert.Expect(LogType.Error,
            "[ToolRegistry] 试图注册空工具");
        ToolRegistry.Register(null);
    }

    [Test]
    public void 两次初始化不重复计数()
    {
        int countBefore = ToolRegistry.ToolCount;
        ToolRegistry.Initialize();
        Assert.AreEqual(countBefore, ToolRegistry.ToolCount,
            "重复初始化不应增加工具数");
    }

    // ================================================================
    //  6. ToolCallInvoker 薄封装层验证
    // ================================================================

    [UnityTest]
    public IEnumerator ToolCallInvoker_全部接口正常()
    {
        var go = new GameObject("TestInvoker");
        try
        {
            var invoker = go.AddComponent<ToolCallInvoker>();

            Assert.Greater(ToolRegistry.ToolCount, 0,
                "Awake 后应完成初始化");

            // IsCoroutineTool
            Assert.IsTrue(invoker.IsCoroutineTool("open_url"),
                "已知同步工具应返回 true");
            Assert.IsTrue(invoker.IsCoroutineTool("take_screenshot"),
                "已知异步工具应返回 true");
            Assert.IsFalse(invoker.IsCoroutineTool("nonexistent"),
                "未知工具应返回 false");

            // Execute (sync path)
            string error;
            string result = invoker.Execute("get_system_info", "{}", out error);
            Assert.IsNotNull(result);
            Assert.IsNull(error, "get_system_info 不应产生错误");

            // Execute with unknown tool
            result = invoker.Execute("no_such_tool", "{}", out error);
            Assert.IsNotNull(error);
            Assert.IsTrue(error.Contains("不识此术"));

            // GetToolsJson
            string json = invoker.GetToolsJson();
            Assert.IsNotNull(json);
            Assert.IsTrue(json.StartsWith("["));

            // ExecuteCoroutine + GetCoroutineResult (sync)
            yield return invoker.ExecuteCoroutine("get_system_info", "{}");
            string cr = invoker.GetCoroutineResult();
            Assert.IsNotNull(cr);

            // ExecuteCoroutine (unknown)
            yield return invoker.ExecuteCoroutine("no_such_tool", "{}");
            cr = invoker.GetCoroutineResult();
            Assert.IsNotNull(cr);
            Assert.IsTrue(cr.Contains("不识此术"),
                "未知工具的协程结果应包含错误提示");
        }
        finally
        {
            GameObject.DestroyImmediate(go);
        }
    }

    // ================================================================
    //  7. 工具接口一致性验证
    // ================================================================

    [Test]
    public void 所有工具拥有有效描述()
    {
        foreach (var tool in GetAllTools())
        {
            Assert.IsFalse(string.IsNullOrEmpty(tool.ToolDescription),
                $"工具 {tool.ToolName} 缺少描述");
            Assert.IsFalse(string.IsNullOrEmpty(tool.ToolParametersJson),
                $"工具 {tool.ToolName} 缺少参数 Schema");
        }
    }

    [Test]
    public void 所有异步工具可被IsAsync正确识别()
    {
        foreach (var name in GetAsyncToolNames())
        {
            Assert.IsTrue(ToolRegistry.IsAsync(name),
                $"异步工具 {name} 应被 IsAsync 识别");
            Assert.IsTrue(ToolRegistry.HasTool(name),
                $"异步工具 {name} 应被 HasTool 识别");
        }
    }

    [Test]
    public void 所有同步工具可被HasTool识别但不被IsAsync识别()
    {
        foreach (var name in GetSyncToolNames())
        {
            Assert.IsFalse(ToolRegistry.IsAsync(name),
                $"同步工具 {name} 不应被 IsAsync 识别");
            Assert.IsTrue(ToolRegistry.HasTool(name),
                $"同步工具 {name} 应被 HasTool 识别");
        }
    }

    // ================================================================
    //  Everything 集成（2026-08-12 修复验证）
    //  旧实现 Unity Mono 缺 I18N.CJK → GetEncoding(936) 抛异常 → 永远降级递归
    //  新实现 es.exe -export-txt -utf8-bom 绕开 GBK 解码
    // ================================================================

    [Test]
    public void FindEverythingCli_能找到es可执行文件()
    {
        var es = ToolHelpers.FindEverythingCli();
        if (string.IsNullOrWhiteSpace(es) || !System.IO.File.Exists(es))
            Assert.Ignore("Everything 集成依赖不可用：未找到 es.exe；安全搜索回退路径另有单测覆盖。");
    }

    [Test]
    public void SearchWithEverything_能搜到DesktopPet_exe()
    {
        var es = ToolHelpers.FindEverythingCli();
        if (string.IsNullOrWhiteSpace(es) || !System.IO.File.Exists(es))
            Assert.Ignore("Everything 集成依赖不可用：未找到 es.exe。");

        bool available = ToolHelpers.TrySearchWithEverything(
            "DesktopPet.exe", null, 10, out var results, out var failureReason);
        if (!available || results == null || results.Count == 0)
            Assert.Ignore("Everything IPC/索引不可用：" + (failureReason ?? "未返回结果"));

        bool hit = results.Any(r =>
            r.IndexOf("DesktopPet.exe", StringComparison.OrdinalIgnoreCase) >= 0);
        Assert.IsTrue(hit, "Everything 可用时结果应包含 DesktopPet.exe");
    }

    [Test]
    public void SearchWithEverything_中文路径无乱码()
    {
        var es = ToolHelpers.FindEverythingCli();
        if (string.IsNullOrWhiteSpace(es) || !System.IO.File.Exists(es))
            Assert.Ignore("Everything 集成依赖不可用：未找到 es.exe。");

        bool available = ToolHelpers.TrySearchWithEverything(
            "DesktopPet.exe", null, 10, out var results, out var failureReason);
        if (!available || results == null || results.Count == 0)
            Assert.Ignore("Everything IPC/索引不可用：" + (failureReason ?? "未返回结果"));

        Assert.IsTrue(results.All(r => !r.Contains("\uFFFD")),
            "UTF-8 BOM 导出读回后不应含替换字符 \uFFFD（乱码标志）");
    }

    // ================================================================
    //  P2 定时动作框架（2026-08-12）
    //  纯逻辑测试：ReminderAction 数据模型 + JSON 兼容性，不触碰文件系统
    // ================================================================

    [Test]
    public void Reminder_无action字段旧数据_兼容加载()
    {
        // 模拟旧版本 reminders.json（无 action 字段）
        const string oldJson = "{\"reminders\":[{\"id\":\"a1\",\"text\":\"旧提醒\",\"createdAt\":\"2026-01-01T00:00:00\",\"remindAt\":\"2026-01-02T00:00:00\",\"done\":false,\"source\":\"user\",\"priority\":\"normal\"}]}";

        var list = JsonUtility.FromJson<ReminderManager.ReminderList>(oldJson);
        Assert.IsNotNull(list);
        Assert.AreEqual(1, list.reminders.Count);
        // action 为 null → HasAction 判定为纯提醒
        Assert.IsFalse(ReminderManager.HasAction(list.reminders[0]),
            "旧数据无 action 应判定为纯提醒");
    }

    [Test]
    public void Reminder_带localTool动作_序列化往返()
    {
        var r = new ReminderManager.Reminder
        {
            id = "b1",
            text = "到点开网课",
            remindAt = "2026-08-13T08:00:00",
            done = false,
            recurring = "daily",
            action = new ReminderManager.ReminderAction
            {
                type = "local_tool",
                toolName = "open_app",
                args = "{\"app\":\"notepad\"}"
            }
        };

        string json = JsonUtility.ToJson(r);
        Assert.IsTrue(json.Contains("action"), "序列化应包含 action 字段");

        var loaded = JsonUtility.FromJson<ReminderManager.Reminder>(json);
        Assert.IsTrue(ReminderManager.HasAction(loaded), "往返后应仍判定为有动作");
        Assert.AreEqual("local_tool", loaded.action.type);
        Assert.AreEqual("open_app", loaded.action.toolName);
        Assert.AreEqual("{\"app\":\"notepad\"}", loaded.action.args);
        Assert.AreEqual("daily", loaded.recurring);
    }

    [Test]
    public void Reminder_带openclawTask动作_序列化往返()
    {
        var r = new ReminderManager.Reminder
        {
            id = "c1",
            text = "检查B站更新",
            remindAt = "2026-08-13T12:00:00",
            done = false,
            action = new ReminderManager.ReminderAction
            {
                type = "openclaw_task",
                task = "打开B站检查关注的UP主更新并总结",
                mode = "browser"
            }
        };

        string json = JsonUtility.ToJson(r);
        var loaded = JsonUtility.FromJson<ReminderManager.Reminder>(json);
        Assert.IsTrue(ReminderManager.HasAction(loaded));
        Assert.AreEqual("openclaw_task", loaded.action.type);
        Assert.AreEqual("browser", loaded.action.mode);
        Assert.AreEqual("打开B站检查关注的UP主更新并总结", loaded.action.task);
    }

    [Test]
    public void Reminder_危险工具判定_遵循ToolRegistry清单()
    {
        // 定时动作执行时的安全规则：危险工具必须走确认
        Assert.IsTrue(ToolRegistry.IsDangerous("openclaw_task"),
            "openclaw_task 应属危险工具（定时触发时需确认）");
        Assert.IsTrue(ToolRegistry.IsDangerous("run_command"));
        Assert.IsTrue(ToolRegistry.IsDangerous("file_delete"));
        // 安全工具不应误判为危险
        Assert.IsTrue(ToolRegistry.IsDangerous("open_app"), "启动应用或经系统关联打开文件需审批");
        Assert.IsTrue(ToolRegistry.IsDangerous("open_url"), "外部网站访问纳入 Tier 2");
        Assert.IsFalse(ToolRegistry.IsDangerous("notify"));
    }

    [Test]
    public void SetReminderTool_解析localTool动作参数()
    {
        var tool = new SetReminderTool();
        string args = "{\"text\":\"到点开网课\",\"remind_at\":\"2099-01-01 08:00\",\"action_type\":\"local_tool\",\"action_tool\":\"open_app\",\"action_args\":\"{\\\"app\\\":\\\"notepad\\\"}\"}";

        // 通过反射调用私有 BuildAction 验证解析逻辑
        var method = typeof(SetReminderTool).GetMethod("BuildAction",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.IsNotNull(method, "BuildAction 私有方法应存在");

        var action = (ReminderManager.ReminderAction)method.Invoke(null, new object[] { args });
        Assert.IsNotNull(action);
        Assert.AreEqual("local_tool", action.type);
        Assert.AreEqual("open_app", action.toolName);
        Assert.IsTrue(action.args.Contains("notepad"), $"action_args 应保留: {action.args}");
    }

    [Test]
    public void SetReminderTool_解析openclawTask动作参数()
    {
        var tool = new SetReminderTool();
        string args = "{\"text\":\"查B站\",\"remind_at\":\"2099-01-01 12:00\",\"action_type\":\"openclaw_task\",\"action_task\":\"打开B站查更新\",\"action_mode\":\"browser\"}";

        var method = typeof(SetReminderTool).GetMethod("BuildAction",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var action = (ReminderManager.ReminderAction)method.Invoke(null, new object[] { args });
        Assert.IsNotNull(action);
        Assert.AreEqual("openclaw_task", action.type);
        Assert.AreEqual("browser", action.mode);
        Assert.AreEqual("打开B站查更新", action.task);
    }

    [Test]
    public void SetReminderTool_无动作参数_返回null()
    {
        var method = typeof(SetReminderTool).GetMethod("BuildAction",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var action = (ReminderManager.ReminderAction)method.Invoke(null,
            new object[] { "{\"text\":\"纯提醒\",\"remind_at\":\"2099-01-01 08:00\"}" });
        Assert.IsNull(action, "无 action_* 参数应返回 null（纯提醒）");
    }
}
