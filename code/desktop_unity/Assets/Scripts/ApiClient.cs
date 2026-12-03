using System;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

/// <summary>
/// 共享 API 客户端 — 统一的 HTTP 请求与 JSON 解析工具
///
/// 整合了 ChatManager 和 IdleChatGenerator 中曾各自维护的重复代码，
/// 提供 PostRequest / StreamRequest 及 JSON 解析辅助方法。
///
/// 用法:
///   yield return ApiClient.PostRequest(url, key, json, timeout,
///       json => { /* 成功 */ },
///       err => { /* 失败 */ });
/// </summary>
public static class ApiClient
{
    /// <summary>
    /// ★ 测试模式禁云端（2026-08-16）：测试/调试时每次启动 AutoChat 问候、主动消息、
    ///   动作翻译等都会调 DeepSeek/GLM（一次问候就 1.1 万输入 tokens），烧钱。
    ///   为 true 时所有云端调用（走本类 Post/Stream 的）直接短路，不发起 HTTP；
    ///   本地 Ollama（LocalLLMClient，免费）不受影响。
    ///   默认跟随 IsTestMode：测试模式自动开启，生产模式可手动开（如"只测 UI 不想烧钱"）。
    /// </summary>
    public static bool BlockCloudInTestMode { get; set; } = true;

    /// <summary>当前是否应短路云端调用（测试模式 + 开关打开）；供非 ApiClient 的直接 UnityWebRequest 调用方检查</summary>
    public static bool ShouldBlockCloudPublic() => !ChatConfig.CloudRequestsEnabled
        || ChatConfig.UseOllamaMode
        || (ChatManager.IsTestMode && BlockCloudInTestMode);

    /// <summary>内部短路判断</summary>
    private static bool ShouldBlockCloud() => ShouldBlockCloudPublic();

    /// <summary>
    /// 发送 POST 请求到 OpenAI 兼容的 /v1/chat/completions 端点
    /// </summary>
    /// <param name="baseUrl">API 基础地址，例如 "https://api.deepseek.com"</param>
    /// <param name="apiKey">Bearer token，为空则不传 Authorization 头</param>
    /// <param name="jsonBody">请求体 JSON</param>
    /// <param name="timeout">超时秒数</param>
    /// <param name="onSuccess">HTTP 200 时回调，参数为完整响应 JSON</param>
    /// <param name="onError">失败时回调，参数为人类可读错误描述</param>
    public static IEnumerator PostRequest(
        string baseUrl, string apiKey, string jsonBody, int timeout,
        Action<string> onSuccess, Action<string> onError,
        string source = "chat")
    {
        // ★ 测试模式禁云端：直接短路，不烧 token
        if (ShouldBlockCloud())
        {
            string reason = !ChatConfig.CloudRequestsEnabled
                ? "云端调用已关闭（--no-cloud / FU_XUAN_NO_CLOUD）"
                : (ChatConfig.UseOllamaMode ? "本地模式已锁定云端调用" : "测试模式已拦截云端调用");
            UnityEngine.Debug.Log($"[ApiClient] cloud blocked ({source}): {reason}");
            onError?.Invoke(reason);
            yield break;
        }

        if (!TokenBudgetManager.TryAcquire(source, out string budgetReason))
        {
            UnityEngine.Debug.LogWarning($"[ApiClient] 🧾 成本闸门拦截云端调用（{source}）：{budgetReason}");
            onError?.Invoke(TokenBudgetManager.BUDGET_ERROR_PREFIX + budgetReason);
            yield break;
        }

        string fullUrl = baseUrl.TrimEnd('/') + "/v1/chat/completions";

        using (UnityWebRequest req = new UnityWebRequest(fullUrl, "POST"))
        {
            byte[] bodyBytes = Encoding.UTF8.GetBytes(jsonBody);
            req.uploadHandler = new UploadHandlerRaw(bodyBytes);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = timeout;

            if (!string.IsNullOrEmpty(apiKey))
                req.SetRequestHeader("Authorization", "Bearer " + apiKey);

            yield return req.SendWebRequest();

            if (req.result == UnityWebRequest.Result.Success)
            {
                onSuccess?.Invoke(req.downloadHandler.text);
                LogUsage(req.downloadHandler.text, source);
            }
            else
            {
                string errBody = req.downloadHandler?.text ?? "";
                string errMsg = !string.IsNullOrEmpty(errBody)
                    ? ExtractErrorMessage(errBody)
                    : req.error;
                onError?.Invoke(errMsg);
            }
        }
    }

    // ================================================================
    //  用量观测（T8）— 解析 usage 缓存命中信息并打日志
    // ================================================================

    /// <summary>从 DeepSeek 响应中提取 usage 缓存命中摘要；无 usage 字段时返回 null</summary>
    public static string ExtractUsageSummary(string json, string source = "chat", string model = "")
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            var root = JObject.Parse(json);
            var usage = root["usage"];
            if (usage == null || usage.Type == JTokenType.Null) return null;

            long hit = usage["prompt_cache_hit_tokens"]?.Value<long>() ?? 0;
            long miss = usage["prompt_cache_miss_tokens"]?.Value<long>() ?? 0;
            long prompt = usage["prompt_tokens"]?.Value<long>() ?? (hit + miss);
            long completion = usage["completion_tokens"]?.Value<long>() ?? 0;
            double hitRate = (hit + miss) > 0 ? (double)hit / (hit + miss) * 100.0 : 0.0;

            if (string.IsNullOrEmpty(model))
                model = root["model"]?.ToString() ?? "";

            // ★ 2026-08-15：同步累计到 UsageStats（「消耗」面板数据源）
            // ★ 2026-08-16：持久化到 UsageLogger（跨重启保留，定位消耗来源）
            UsageStats.Record((int)prompt, (int)hit, (int)completion);
            UsageLogger.Record(source, model, prompt, hit, completion);

            return $"prompt={prompt} (cache_hit={hit} miss={miss} 命中率={hitRate:F1}%) completion={completion}";
        }
        catch
        {
            return null;
        }
    }

    /// <summary>响应中带 usage 时打日志 + 记录长效消耗（Debug.Log，用于观察缓存命中）</summary>
    public static void LogUsage(string responseJson, string source = "chat")
    {
        string summary = ExtractUsageSummary(responseJson, source);
        if (summary != null)
            Debug.Log($"[ApiClient] 💰 usage: {summary}");
    }

    // ================================================================
    //  JSON 解析
    // ================================================================

    /// <summary>从 DeepSeek/OpenAI 兼容响应中提取 content 字段文本</summary>
    public static string ExtractContent(string json)
    {
        if (string.IsNullOrEmpty(json)) return "";
        try
        {
            var root = JObject.Parse(json);
            var choices = root["choices"] as JArray;
            if (choices == null || choices.Count == 0) return "";
            var delta = choices[0]["message"]?["content"];
            return delta?.ToString() ?? "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>从错误响应 JSON 中提取 message 字段（人类可读错误描述）</summary>
    public static string ExtractErrorMessage(string json)
    {
        if (string.IsNullOrEmpty(json)) return "未知错误";
        try
        {
            var root = JObject.Parse(json);
            var msg = root["error"]?["message"] ?? root["message"];
            return msg?.ToString() ?? json;
        }
        catch
        {
            return json;
        }
    }

    // ================================================================
    //  SSE 流式请求 — 逐 token 接收，边收边显示句子
    // ================================================================

    /// <summary>
    /// 自定义 DownloadHandler — 实时缓存原始响应数据，供轮询读取
    /// </summary>
    public class SSEDownloadHandler : DownloadHandlerScript
    {
        private readonly StringBuilder _buffer = new StringBuilder();

        protected override bool ReceiveData(byte[] data, int dataLength)
        {
            if (data == null || dataLength == 0) return false;
            _buffer.Append(Encoding.UTF8.GetString(data, 0, dataLength));
            return true;
        }

        /// <summary>读取并清空缓冲区</summary>
        public string Drain()
        {
            string s = _buffer.ToString();
            _buffer.Clear();
            return s;
        }

        public string Peek() => _buffer.ToString();
    }

    /// <summary>一条 SSE 数据行的解析结果</summary>
    public struct StreamDelta
    {
        public string content;       // delta.content（可能为 null）
        public string toolCallId;    // tool_call id（新增 tool_call 时有值）
        public string toolName;      // function.name
        public string toolArgsPart;  // function.arguments 片段
        public int toolCallIndex;    // T7: tool_calls 数组下标（并行多 tool_call 时区分），-1 = 无
    }

    /// <summary>SSE 流式请求 — 实时接收 token，边收边回调</summary>
    public static IEnumerator StreamRequest(
        string baseUrl, string apiKey, string jsonBody, int timeout,
        Action<string> onContentDelta,   // 每段 content delta
        Action<string, string> onFinish, // (fullContent, toolCallsJsonOrNull)
        Action<string> onError,
        string source = "chat",
        Func<bool> cancelled = null)
    {
        // ★ 测试模式禁云端：直接短路，不烧 token
        if (ShouldBlockCloud())
        {
            string reason = !ChatConfig.CloudRequestsEnabled
                ? "云端调用已关闭（--no-cloud / FU_XUAN_NO_CLOUD）"
                : (ChatConfig.UseOllamaMode ? "本地模式已锁定云端调用" : "测试模式已拦截云端调用");
            UnityEngine.Debug.Log($"[ApiClient] cloud blocked streaming ({source}): {reason}");
            onError?.Invoke(reason);
            yield break;
        }

        if (!TokenBudgetManager.TryAcquire(source, out string budgetReason))
        {
            UnityEngine.Debug.LogWarning($"[ApiClient] 🧾 成本闸门拦截云端流式调用（{source}）：{budgetReason}");
            onError?.Invoke(TokenBudgetManager.BUDGET_ERROR_PREFIX + budgetReason);
            yield break;
        }

        string fullUrl = baseUrl.TrimEnd('/') + "/v1/chat/completions";
        var handler = new SSEDownloadHandler();
        string errorMsg = null;

        using (UnityWebRequest req = new UnityWebRequest(fullUrl, "POST"))
        {
            byte[] bodyBytes = Encoding.UTF8.GetBytes(jsonBody);
            req.uploadHandler = new UploadHandlerRaw(bodyBytes);
            req.downloadHandler = handler;
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = timeout;
            if (!string.IsNullOrEmpty(apiKey))
                req.SetRequestHeader("Authorization", "Bearer " + apiKey);

            var asyncOp = req.SendWebRequest();

            // SSE 解析状态
            var lineBuf = new StringBuilder();
            string accumulatedContent = "";
            var toolCallAcc = new List<ToolCallAccumulator>();

            while (!asyncOp.isDone)
            {
                if (cancelled?.Invoke() == true) { req.Abort(); yield break; }
                string raw = handler.Drain();
                if (raw.Length > 0)
                    ProcessStreamData(raw, lineBuf, ref accumulatedContent, toolCallAcc, onContentDelta, source);
                yield return null;
            }

            // 最后一轮
            if (cancelled?.Invoke() == true) yield break;
            string final = handler.Drain();
            if (final.Length > 0)
                ProcessStreamData(final, lineBuf, ref accumulatedContent, toolCallAcc, onContentDelta, source);

            if (req.result == UnityWebRequest.Result.Success)
            {
                string toolCallsJson = BuildToolCallsJson(toolCallAcc);
                onFinish?.Invoke(accumulatedContent, toolCallsJson);
            }
            else
            {
                errorMsg = req.error;
                string errBody = handler.Peek();
                if (!string.IsNullOrEmpty(errBody))
                    errorMsg = ExtractErrorMessage(errBody);
                onError?.Invoke(errorMsg);
            }
        }
    }

    // ---- SSE 流式辅助类型 ----

    private class ToolCallAccumulator
    {
        public string id;
        public string name;
        public StringBuilder args = new StringBuilder();
    }

    private static readonly char[] _newlineChars = { '\n', '\r' };

    /// <summary>处理一块原始 SSE 数据，解析出完整的行</summary>
    private static void ProcessStreamData(
        string raw, StringBuilder lineBuf,
        ref string accumulatedContent,
        List<ToolCallAccumulator> toolCallAcc,
        Action<string> onContentDelta,
        string source)
    {
        lineBuf.Append(raw);
        string buf = lineBuf.ToString();

        while (true)
        {
            int idx = buf.IndexOfAny(_newlineChars);
            if (idx < 0) break;

            string line = buf.Substring(0, idx);
            buf = buf.Substring(idx + 1);

            if (line.Length == 0) continue;

            if (line.StartsWith("data: "))
            {
                string data = line.Substring(6).Trim();
                if (data == "[DONE]") continue;

                var delta = ParseStreamDelta(data);

                // T8：流式最后一块常带 usage（choices 为空），记录缓存命中
                if (data.IndexOf("\"usage\"", StringComparison.Ordinal) >= 0)
                    LogUsage(data, source);

                if (!string.IsNullOrEmpty(delta.content))
                {
                    accumulatedContent += delta.content;
                    onContentDelta?.Invoke(delta.content);
                }

                if (delta.toolCallIndex >= 0)
                {
                    // T7: 并行多 tool_calls 按 index 累积，缺失位置补空累加器
                    while (toolCallAcc.Count <= delta.toolCallIndex)
                        toolCallAcc.Add(new ToolCallAccumulator { id = null, name = null, args = new StringBuilder() });

                    var acc = toolCallAcc[delta.toolCallIndex];
                    if (!string.IsNullOrEmpty(delta.toolCallId))
                        acc.id = delta.toolCallId;
                    if (!string.IsNullOrEmpty(delta.toolName))
                        acc.name = delta.toolName;
                    if (delta.toolArgsPart != null)
                        acc.args.Append(delta.toolArgsPart);
                }
            }
        }

        lineBuf.Clear();
        lineBuf.Append(buf);
    }

    /// <summary>解析 SSE data 行中的 delta 字段</summary>
    private static StreamDelta ParseStreamDelta(string dataJson)
    {
        var result = new StreamDelta();

        try
        {
            var root = JObject.Parse(dataJson);
            var choice = root["choices"]?[0];
            if (choice == null) return result;

            var delta = choice["delta"];
            if (delta == null) return result;

            // content
            var content = delta["content"];
            if (content != null)
                result.content = content.Type == JTokenType.Null ? null : content.ToString();
            else
                result.content = null;

            // tool_calls（T7: 解析 index，支持并行多 tool_call）
            var toolCalls = delta["tool_calls"] as JArray;
            if (toolCalls != null && toolCalls.Count > 0)
            {
                var tc = toolCalls[0];
                result.toolCallIndex = tc["index"]?.Value<int>() ?? 0;
                result.toolCallId = tc["id"]?.ToString();
                var fn = tc["function"];
                if (fn != null)
                {
                    result.toolName = fn["name"]?.ToString();
                    result.toolArgsPart = fn["arguments"]?.ToString();
                }
            }
            else
            {
                result.toolCallIndex = -1;
            }
        }
        catch
        {
            // 单个 data 行解析失败不影响整体流
        }

        return result;
    }

    /// <summary>将流式积累的 tool_calls 重建为 JSON 数组</summary>
    private static string BuildToolCallsJson(List<ToolCallAccumulator> acc)
    {
        if (acc.Count == 0) return null;

        var arr = new JArray();
        for (int i = 0; i < acc.Count; i++)
        {
            var t = acc[i];
            if (string.IsNullOrEmpty(t.name)) continue;

            arr.Add(new JObject
            {
                ["id"] = t.id,
                ["type"] = "function",
                ["function"] = new JObject
                {
                    ["name"] = t.name,
                    ["arguments"] = t.args.ToString()
                }
            });
        }

        return arr.Count == 0 ? null : arr.ToString(Newtonsoft.Json.Formatting.None);
    }
}
