using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;

public partial class ChatManager
{
    // ==================================================================
    //  长期记忆记录
    // ==================================================================

    /// <summary>根据工具调用自动生成长期记忆</summary>
    private void RecordMemoryForTool(string toolName, string args, string result)
    {
        if (PetMemory.Instance == null) return;

        // 只记录有意义的结果，跳过空/错误结果
        if (string.IsNullOrEmpty(result) || result.StartsWith("❌") || result == "法阵未就绪")
            return;

        string summary = "";
        string topic = "";

        switch (toolName)
        {
            case "set_reminder":
                topic = "提醒";
                summary = "主人设置了提醒";
                break;
            default:
                // 天气、搜索、截图、课表查询等都是一次性事件，不进入长期忆境。
                break;
        }

        if (!string.IsNullOrEmpty(summary) && !IsTestMode)
        {
            PetMemory.Instance.AddMemoryWithMetadata(
                summary, topic, "tool", 7, "tool", 0.90f, 14);
        }
    }

    // ==================================================================
    //  记忆反思（后台调 DeepSeek 提炼高层次洞察）
    // ==================================================================

    /// <summary>反思协程：将候选记忆发给 DeepSeek 做高层提炼</summary>
    private IEnumerator DoReflection(List<PetMemory.MemoryEntry> candidates)
    {
        var owner = CompanionOwnership.Capture();
        var memory = PetMemory.Instance;
        int history = _historyRevision;
        if (!owner.CanWrite(memory)) yield break;
        string prompt = memory.BuildReflectionPrompt(candidates);
        string reply = null;

        // 使用 DeepSeek API（不占对话历史，纯粹后台调用）
        var reqBody = new JObject
        {
            ["model"] = model,
            ["messages"] = new JArray
            {
                new JObject
                {
                    ["role"] = "user",
                    ["content"] = prompt
                }
            },
            ["stream"] = false
        };
        string jsonBody = reqBody.ToString(Newtonsoft.Json.Formatting.None);

        yield return StartCoroutine(
            ApiClient.PostRequest(apiUrl, apiKey, jsonBody, 30,
                json => reply = json,
                err => { },
                "reflect"));

        if (string.IsNullOrEmpty(reply)) yield break;
        if (history != _historyRevision || !owner.CanWrite(memory))
        {
            Debug.Log("[ChatManager] 角色已切换，丢弃过期反思写回");
            yield break;
        }

        // 从响应 JSON 中提取 content
        string reflectionContent = ApiClient.ExtractContent(reply);
        if (string.IsNullOrEmpty(reflectionContent)) yield break;

        // 逐行写入 reflection 记忆
        string[] lines = reflectionContent.Split(new[] { '\n', '\r' },
            StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (trimmed.Length > 5)
            {
                memory.CommitReflection(trimmed);
            }
        }

        Debug.Log($"[ChatManager] 🧠 记忆反思完成，产生 {lines.Length} 条洞察");
    }

    // ==================================================================
    //  ★ 人格演化记录
    // ==================================================================

    /// <summary>
    /// 记录本轮交互到 PersonalityManager，触发人格微调
    /// </summary>
    private void RecordPersonalityInteraction()
    {
        if (IsTestMode) return; // 测试模式：不写人格演化
        if (PersonalityManager.Instance == null) return;

        // 取用户最后一条消息
        string userMsg = "";
        for (int i = _history.Count - 1; i >= 0; i--)
        {
            if (_history[i].role == "user")
            {
                userMsg = _history[i].content;
                break;
            }
        }
        if (string.IsNullOrEmpty(userMsg)) return;

        // 取当前活动分类（从 ActivityTracker 获取当前窗口信息）
        string activity = "";
        if (activityTracker != null)
        {
            string proc = activityTracker.CurrentProcessName;
            if (!string.IsNullOrEmpty(proc))
            {
                // 根据进程名映射到活动分类
                string p = proc.ToLower();
                if (p.Contains("code") || p.Contains("devenv") || p.Contains("vim")) activity = "coding";
                else if (p.Contains("chrome") || p.Contains("msedge") || p.Contains("firefox")) activity = "browsing";
                else if (p.Contains("unity") || p.Contains("blender")) activity = "creative";
                else if (p.Contains("spotify") || p.Contains("wmplayer")) activity = "music";
                else activity = "other";
            }
        }

        // 收集本轮工具调用结果
        var toolResults = new List<string>();
        for (int i = _history.Count - 1; i >= 0; i--)
        {
            if (_history[i].role == "tool")
                toolResults.Add(_history[i].content);
            else if (_history[i].role == "user" && i != _history.Count - 1)
                break; // 越过本轮的 user → 本轮的最后一个 tool
        }

        PersonalityManager.Instance.RecordInteraction(
            userMsg, _lastReply, activity, toolResults);

        // 提取关键词作为知识库搜索话题
        _lastConversationTopic = ExtractSearchTopic(userMsg);
    }

    // ==================================================================
    //  ★ 知识库后台检索
    // ==================================================================

    /// <summary>
    /// 后台检索知识库，将结果缓存到 _cachedKnowledgeContext 供下次 SystemPrompt 注入
    /// </summary>
    private IEnumerator BackgroundKnowledgeSearch()
    {
        var kb = KnowledgeBaseManager.Instance;
        if (kb == null || kb.DocumentCount == 0) yield break;
        if (string.IsNullOrEmpty(_lastConversationTopic)) yield break;

        // 搜索前先清除旧缓存，避免搜索失败时仍使用过时结果
        _cachedKnowledgeContext = "";

        var owner = CompanionOwnership.Capture();
        int history = _historyRevision;
        int ticket = ++_knowledgeSearchTicket;
        string result = "";
        yield return kb.SearchAndFormat(_lastConversationTopic, kb.maxContextResults, r => result = r);
        if (history != _historyRevision || ticket != _knowledgeSearchTicket || !owner.Current) yield break;

        if (!string.IsNullOrEmpty(result))
        {
            _cachedKnowledgeContext = result;
            Debug.Log($"[ChatManager] 藏书阁检索完毕，结果 {result.Length} 字符");
        }
    }

    /// <summary>
    /// 从用户消息中提取检索关键词（去掉常见无意义词后取前 50 字）
    /// </summary>
    private string ExtractSearchTopic(string userMsg)
    {
        if (string.IsNullOrEmpty(userMsg)) return "";

        // 去掉常见的非信息性问句前缀
        var noise = new[] { "帮我", "请问", "能不能", "看一下", "查一下", "搜一下", "看看", "我想", "我要", "你知不知道", "你了解", "你记得" };
        string cleaned = userMsg;
        foreach (var n in noise)
        {
            cleaned = Regex.Replace(cleaned, "^" + Regex.Escape(n), "", RegexOptions.IgnoreCase);
        }

        cleaned = cleaned.Trim().Trim('？', '?', '！', '!', '，', ',', '。', '.', '、');
        if (cleaned.Length > 50) cleaned = cleaned.Substring(0, 50);

        return cleaned;
    }

}
