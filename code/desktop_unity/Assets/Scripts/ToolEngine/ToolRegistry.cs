using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

/// <summary>
/// 法阵法器 — 工具注册中心
/// 收集所有 IPetTool 实现，提供注册、查询、调度、JSON Schema 生成功能。
/// 例用法：ToolRegistry.Initialize(); var json = ToolRegistry.GetToolsJson();
/// </summary>
public static class ToolRegistry
{
    private static Dictionary<string, IPetTool> _syncTools;
    private static Dictionary<string, IPetTool> _asyncTools;
    private static bool _initialized = false;

    /// <summary>已注册的全部工具数量</summary>
    public static int ToolCount => (_syncTools?.Count ?? 0) + (_asyncTools?.Count ?? 0);

    public enum RiskTier { ReadOnly = 0, ReversibleLocal = 1, ConfirmEachTime = 2 }

    private static readonly HashSet<string> ReadOnlyTools = new HashSet<string>(StringComparer.Ordinal)
    {
        "get_system_info", "get_mouse_pos", "inspect_motion_memory", "inspect_personality",
        "query_preferences", "query_reminders", "query_task_templates", "query_user_status",
        "file_info", "list_files", "search_files", "search_file",
    };

    private static readonly Dictionary<string, string> LocalRollback = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["set_expression"] = "使用 stop_action 清除临时表情。",
        ["request_body_skill"] = "使用 stop_action 取消技能并回到常态。",
        ["stop_action"] = "恢复至常态。需要继续时可重新请求原姿态或表情。",
        ["notify"] = "关闭通知，或等待其自行消失。",
    };

    // Explicit product-boundary denials. A disabled name is neither registered
    // nor emitted in the function schema; callers receive a deterministic
    // explanation instead of falling through to an accidental raw control path.
    private static readonly Dictionary<string, string> DisabledToolReasons =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["control_body"] = "原始 Live2D 参数控制已关闭；仅已认证的语义技能可在后续开放。",
            ["play_action"] = "旧预设身体动作尚未完成四层认证；当前仅保留步行、物理与表情基线。",
            ["generate_motion"] = "旧生成动作尚未完成四层认证；当前仅保留步行、物理与表情基线。",
            ["self_review"] = "旧动作自评未经认证仲裁即播放旧动作模板，已关闭；身体动作一律经 request_body_skill 认证技能执行。"
        };

    public static bool IsDisabled(string name) =>
        !string.IsNullOrEmpty(name) && DisabledToolReasons.ContainsKey(name);

    /// <summary>危险工具是否需要用户确认</summary>
    public static RiskTier GetRiskTier(string name)
    {
        if (name != null && ReadOnlyTools.Contains(name)) return RiskTier.ReadOnly;
        return name != null && LocalRollback.ContainsKey(name) ? RiskTier.ReversibleLocal : RiskTier.ConfirmEachTime;
    }

    public static string GetRollback(string name) =>
        name != null && LocalRollback.TryGetValue(name, out string rollback) ? rollback : null;

    public static bool IsDangerous(string name) => GetRiskTier(name) == RiskTier.ConfirmEachTime;

    /// <summary>危险操作的中文说明（用于确认气泡展示）</summary>
    public static string GetDangerDescription(string name)
    {
        switch (name)
        {
            case "file_read": return "读取本地文件内容（可能包含密钥或私人数据）";
            case "get_clipboard": return "读取剪贴板内容（可能包含密钥或私人数据）";
            case "take_screenshot": return "截取屏幕并发送给云端视觉模型（可能包含私人数据）";
            case "file_delete": return "删除文件/文件夹（permanent=true 时不可恢复）";
            case "power":       return "关机 / 重启 / 睡眠";
            case "lock_screen": return "锁定电脑屏幕";
            case "run_command": return "在系统上执行命令";
            case "set_volume":  return "修改系统音量";
            case "mute":        return "切换静音状态";
            case "openclaw_task": return "外包给 OpenClaw 智能体执行任务（可能涉及浏览器操作、命令执行）";
            case "open_url":     return "打开外部链接，浏览器将访问该网站";
            case "open_app":     return "启动应用或通过系统关联打开指定文件";
            default:            return name;
        }
    }

    /// <summary>自动发现并注册所有 IPetTool</summary>
    public static void Initialize()
    {
        if (_initialized) return;
        _syncTools = new Dictionary<string, IPetTool>();
        _asyncTools = new Dictionary<string, IPetTool>();

        // 通过反射发现所有 IPetTool 的非抽象实现类
        var toolTypes = AppDomain.CurrentDomain.GetAssemblies()
            .SelectMany(a =>
            {
                try { return a.GetTypes(); }
                catch { return Type.EmptyTypes; }
            })
            .Where(t => typeof(IPetTool).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface && t != typeof(IPetTool));

        foreach (var type in toolTypes)
        {
            try
            {
                var instance = (IPetTool)Activator.CreateInstance(type);
                Register(instance);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ToolRegistry] 无法实例化 {type.Name}: {ex.Message}");
            }
        }

        _initialized = true;
        FxRuntime.Report("tools", "registered");
        Debug.Log($"[ToolRegistry] 法阵已载入 {ToolCount} 道术式（同步 {_syncTools.Count} + 异步 {_asyncTools.Count}）");
    }

    /// <summary>手动注册一个工具</summary>
    public static void Register(IPetTool tool)
    {
        if (tool == null || string.IsNullOrEmpty(tool.ToolName))
        {
            Debug.LogError("[ToolRegistry] 试图注册空工具");
            return;
        }

        if (DisabledToolReasons.TryGetValue(tool.ToolName, out var disabledReason))
        {
            Debug.Log($"[ToolRegistry] 术式「{tool.ToolName}」已禁用：{disabledReason}");
            return;
        }

        var dict = tool.IsAsync ? _asyncTools : _syncTools;
        if (dict.ContainsKey(tool.ToolName))
        {
            Debug.LogWarning($"[ToolRegistry] 术式「{tool.ToolName}」重复注册，跳过");
            return;
        }
        dict[tool.ToolName] = tool;
    }

    private static void ReportReturn(string result)
    {
        FxRuntime.Report("tools", string.IsNullOrWhiteSpace(result) ? "empty" :
            result.StartsWith("❌", StringComparison.Ordinal) ? "rejected-or-failed" : "returned");
    }

    /// <summary>判断工具是否需要协程执行</summary>
    public static bool IsAsync(string name) => _asyncTools?.ContainsKey(name) ?? false;

    /// <summary>判断工具是否已注册</summary>
    public static bool HasTool(string name) =>
        (_syncTools?.ContainsKey(name) ?? false) || (_asyncTools?.ContainsKey(name) ?? false);

    /// <summary>同步执行工具</summary>
    public static string Execute(string name, string argsJson) =>
        ExecuteWithReminderReceipt(name, argsJson, null);

    internal static string ExecuteWithReminderReceipt(string name, string argsJson,
        Action<ReminderManager.Reminder> onSaved)
    {
        if (!_initialized) Initialize();

        if (DisabledToolReasons.TryGetValue(name ?? "", out var disabledReason))
            return $"❌ 术式「{name}」已禁用：{disabledReason}";

        if (_syncTools == null || !_syncTools.TryGetValue(name, out var tool))
        {
            return $"❌ 不识此术：「{name}」";
        }
        try
        {
            string result = onSaved != null && tool is SetReminderTool reminder
                ? reminder.ExecuteWithReceipt(argsJson ?? "{}", onSaved)
                : tool.Execute(argsJson ?? "{}");
            ReportReturn(result);
            return result;
        }
        catch (Exception e) { return $"❌ 施法失败：{e.Message}"; }
    }

    /// <summary>异步执行工具（协程），结果通过 onResult 回调返回</summary>
    public static IEnumerator ExecuteAsync(string name, string argsJson, Action<string> onResult)
    {
        if (!_initialized) Initialize();

        if (DisabledToolReasons.TryGetValue(name ?? "", out var disabledReason))
        {
            onResult?.Invoke($"❌ 术式「{name}」已禁用：{disabledReason}");
            yield break;
        }

        if (_asyncTools == null || !_asyncTools.TryGetValue(name, out var tool))
        {
            onResult?.Invoke($"❌ 不识此术：「{name}」");
            yield break;
        }

        IEnumerator routine;
        try
        {
            routine = tool.ExecuteAsync(argsJson ?? "{}", result =>
            {
                ReportReturn(result);
                onResult?.Invoke(result);
            });
        }
        catch (Exception e)
        {
            onResult?.Invoke($"❌ 施法失败：{e.Message}");
            yield break;
        }

        if (routine == null)
        {
            onResult?.Invoke("❌ 施法失败：异步工具未返回执行协程");
            yield break;
        }

        while (true)
        {
            bool hasNext;
            object current = null;
            try
            {
                hasNext = routine.MoveNext();
                if (hasNext) current = routine.Current;
            }
            catch (Exception e)
            {
                onResult?.Invoke($"❌ 施法失败：{e.Message}");
                yield break;
            }

            if (!hasNext) yield break;
            yield return current;
        }
    }

    /// <summary>
    /// 生成所有工具的 OpenAI Function Calling JSON Schema
    /// </summary>
    public static string GetToolsJson()
    {
        if (!_initialized) Initialize();

        var allTools = CollectAllTools();
        return BuildToolsJson(allTools);
    }

    /// <summary>
    /// 仅生成指定工具列表的 JSON Schema（按意图过滤）
    /// </summary>
    public static string GetToolsJson(string[] allowedToolNames)
    {
        if (!_initialized) Initialize();

        var allowedSet = new HashSet<string>(allowedToolNames);
        var allTools = CollectAllTools();
        var filtered = allTools.Where(t => allowedSet.Contains(t.ToolName)).ToList();
        return BuildToolsJson(filtered);
    }

    // Intersect the compiled policy with the existing role/intent selection.
    // Schema objects remain registry-owned and never enter a replacement policy.
    internal static string SelectedToolsJson(string[] allowedToolNames, Predicate<string> selected)
    {
        if (!_initialized) Initialize();
        var allowed = allowedToolNames == null ? null : new HashSet<string>(allowedToolNames, StringComparer.Ordinal);
        return BuildToolsJson(CollectAllTools().Where(t =>
            (allowed == null || allowed.Contains(t.ToolName)) && selected(t.ToolName)).ToList());
    }

    /// <summary>收集全部已注册工具</summary>
    private static List<IPetTool> CollectAllTools()
    {
        var allTools = new List<IPetTool>();
        if (_syncTools != null) allTools.AddRange(_syncTools.Values);
        if (_asyncTools != null) allTools.AddRange(_asyncTools.Values);
        return allTools;
    }

    /// <summary>将工具列表构建为 JSON Schema 字符串</summary>
    private static string BuildToolsJson(List<IPetTool> tools)
    {
        var sb = new StringBuilder();
        sb.Append("[\n");

        // 按名称排序，保证每次生成顺序一致
        tools.Sort((a, b) => string.Compare(a.ToolName, b.ToolName, StringComparison.Ordinal));

        for (int i = 0; i < tools.Count; i++)
        {
            var t = tools[i];
            sb.Append("  {\n");
            sb.Append("    \"type\": \"function\",\n");
            sb.Append("    \"function\": {\n");
            sb.Append($"      \"name\": \"{EscapeJson(t.ToolName)}\",\n");
            sb.Append($"      \"description\": \"{EscapeJson(t.ToolDescription)}\",\n");
            sb.Append($"      \"parameters\": {t.ToolParametersJson}\n");
            sb.Append("    }\n");
            sb.Append("  }");
            if (i < tools.Count - 1) sb.Append(",");
            sb.Append("\n");
        }

        sb.Append("]");
        return sb.ToString();
    }

    /// <summary>JSON 字符串转义</summary>
    private static string EscapeJson(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"")
                .Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");
    }
}
