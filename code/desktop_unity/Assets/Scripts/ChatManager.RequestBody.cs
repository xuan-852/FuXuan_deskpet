using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

public partial class ChatManager
{
    // ==================================================================
    //  构建请求 JSON（含 tools 参数）
    // ==================================================================

    private string BuildRequestBody()
    {
        // ★ 本轮准入清单默认清空：只有真正把工具写进 tools 字段后才置位。
        //   构建失败（走下方 catch 的最小请求体）时保持为空 → 本轮不允许任何 tool_call。
        _roundAdmittedToolNames = null;
        // ★ C4 修复：整个构建过程包 try/catch，任何异常都返回最小可用请求体，
        //   防止协程内未捕获异常导致 _isWaiting 永久卡死
        try { return BuildRequestBodyCore(); }
        catch (Exception e)
        {
            Debug.LogError($"[ChatManager] ❌ 构建请求体失败：{e.Message}");
            _lastError = "请求体构建失败: " + e.Message;
            return $"{{\"model\":\"{model}\",\"messages\":[{{\"role\":\"system\",\"content\":\"出现内部错误，请简要说明问题并建议检查网络与本地服务。\"}}]}}";
        }
    }

    // Start at a user boundary, never in the middle of a tool exchange. The
    // visible conversation can contain both local and cloud turns.
    private int CloudHistoryStart()
    {
        if (ServiceAuthority == null) return 0;
        int start = _history.Count;
        for (int i = _history.Count - 1; i >= 0; --i)
        {
            var entry = _history[i];
            if (entry.localOnly || entry.meeting != null || entry.r32 != null) break;
            if (entry.role == "user") start = i;
        }
        return start;
    }

    private string BuildRequestBodyCore()
    {
        var body = new JObject();
        body["model"] = model;

        var msgs = new JArray();

        // system prompt
        string sysPrompt = BuildSystemPrompt();
        msgs.Add(new JObject
        {
            ["role"] = "system",
            ["content"] = sysPrompt
        });

        // T5: 旧史摘要（被裁剪历史的本地摘要）作为独立 system 消息注入
        // 位置固定、内容缓存 → 不破坏前缀缓存命中
        if (!string.IsNullOrEmpty(_historySummary) && UsesContext(FxServicePolicies.Section.Summary))
        {
            msgs.Add(new JObject
            {
                ["role"] = "system",
                ["content"] = "【旧事纪要】此前对话的摘要（非当前输入，仅作背景）：" + _historySummary
            });
        }

        // history
        for (int i = CloudHistoryStart(); i < _history.Count; i++)
        {
            var e = _history[i];
            var msg = new JObject { ["role"] = e.role };

            if (e.role == "tool")
            {
                msg["tool_call_id"] = e.tool_call_id ?? "";
                msg["name"] = e.name ?? "";
                msg["content"] = _readOnlyToolResults.TryGetValue(e.tool_call_id ?? "", out string observation)
                    ? observation : e.content ?? "";
            }
            else if (e.role == "assistant" && !string.IsNullOrEmpty(e.toolCallsJson))
            {
                // ★ DeepSeek API 要求：assistant 带 tool_calls 时 content 必须为 null
                msg["content"] = null;
                if (!string.IsNullOrEmpty(e.toolCallsJson))
                    msg["tool_calls"] = JArray.Parse(e.toolCallsJson);
            }
            else
            {
                msg["content"] = e.content ?? "";
            }

            msgs.Add(msg);
        }

        body["messages"] = msgs;

        // ——— 附加 tools 定义（按意图过滤 + 回环子集，控制体积） ———
        if (ToolAccessGranted && toolInvoker != null)
        {
            string toolsJson;
            string[] subset = BuildToolSubsetForRound();

            if (subset != null && subset.Length > 0)
            {
                toolsJson = toolInvoker.GetToolsJson(subset);
                Debug.Log($"[ChatManager] 🎯 round={_toolRound} 意图「{_lastIntent}」→ 仅发 {subset.Length} 道术式");
            }
            else if (subset != null) // 空数组 = 纯对话
            {
                toolsJson = "[]"; // 闲聊/情感 → 不发任何工具
                Debug.Log($"[ChatManager] 💬 意图「{_lastIntent}」→ 纯对话，不发 tools");
            }
            else // null = 首轮无分类，发全量保留探测能力
            {
                toolsJson = toolInvoker.GetToolsJson();
            }

            var toolsArray = JArray.Parse(toolsJson);
            body["tools"] = toolsArray;
            // ★ 记录本轮「实际提供过」的工具名，供 DoToolLoop 准入门禁精确核对。
            _roundAdmittedToolNames = ExtractAdmittedToolNames(toolsArray);
        }

        body["stream"] = true;
        return body.ToString(Newtonsoft.Json.Formatting.None);
    }

    // ==================================================================
    //  T4: 工具子集构建（回环瘦身，不再全量 55 工具）
    // ==================================================================

    /// <summary>
    /// 构建当前轮次的工具子集：
    /// - 首轮有意图 → 意图候选（空 = 纯对话）
    /// - 后续回环 → 已用工具 ∪ 意图候选 ∪ 核心工具（不再全量 55，体积 -60%）
    /// - 首轮无意图 → null（全量探测，且全量列表按名排序固定 → 缓存可命中）
    /// </summary>
    private string[] BuildToolSubsetForRound()
    {
        // 首轮有意图：按意图过滤（原有逻辑）
        if (_toolRound == 0
            && LocalToolRouter.TryGetStrictIntentTools(_lastIntent, out string[] allowed))
        {
            return allowed;
        }

        // 首轮无意图：null = 全量
        if (_toolRound == 0)
        {
            return null;
        }

        // 后续回环：已用工具 + 意图候选 + 核心工具
        var names = new HashSet<string>(CoreToolSubset);

        foreach (var e in _history)
        {
            if (e.role == "tool" && !string.IsNullOrEmpty(e.name))
                names.Add(e.name);
        }
        if (LocalToolRouter.TryGetStrictIntentTools(_lastIntent, out string[] allowed2))
        {
            foreach (var n in allowed2) names.Add(n);
        }

        // 只保留已注册工具，避免 schema 引用不存在的工具
        var result = new List<string>();
        foreach (var n in names)
        {
            if (ToolRegistry.HasTool(n)) result.Add(n);
        }
        return result.ToArray();
    }
}
