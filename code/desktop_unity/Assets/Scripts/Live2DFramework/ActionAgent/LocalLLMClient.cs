using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// 本地轻量 LLM 客户端 — 连接 Ollama (OpenAI-compatible API)
///
/// 用于 MotionAgent 的实时动作决策和聊天回退：动作/摘要使用轻量模型，
/// 聊天请求可通过独立 ChatModelName 使用质量更高的本地模型。
///
/// 兼容 OpenAI /chat/completions 格式：
///   POST http://localhost:11434/v1/chat/completions
///   {
///     "model": "qwen2.5:3b",
///     "messages": [...],
///     "temperature": 0.7,
///     "max_tokens": 128
///   }
/// </summary>
public static class LocalLLMClient
{
    private const string DEFAULT_BASE_URL = "http://127.0.0.1:11434/v1";
    private const int DEFAULT_TIMEOUT = 75;
    private const int MAX_RETRY = 2;

    // The isolated first meeting can use a physically local Ollama model only.
    // A requested review with a rejected host must not fall back to the account.
    internal static bool IsolatedArrival => DailyMotion.ArrivalReview ||
        Environment.GetEnvironmentVariable("FX_FIRST_STAR_ARRIVAL") == "1";

    internal static bool AllowArrivalEndpoint() => DailyMotion.ArrivalReview &&
        Environment.GetEnvironmentVariable("FU_XUAN_NO_CLOUD") == "1" && BaseUrl == DEFAULT_BASE_URL;

    internal static bool InstalledLocally(string tags, string model)
    {
        if (string.IsNullOrWhiteSpace(model) || model.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase)
            || model.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            if (!(Newtonsoft.Json.Linq.JObject.Parse(tags)["models"] is Newtonsoft.Json.Linq.JArray entries))
                return false;
            foreach (var entry in entries)
            {
                if (!(entry is Newtonsoft.Json.Linq.JObject row) || (string)row["name"] != model) continue;
                return string.IsNullOrEmpty((string)row["remote_model"]) &&
                    string.IsNullOrEmpty((string)row["remote_host"]) &&
                    row["size"]?.Type == Newtonsoft.Json.Linq.JTokenType.Integer && (long)row["size"] > 0;
            }
        }
        catch (Newtonsoft.Json.JsonException) { }
        catch (ArgumentException) { }
        catch (OverflowException) { }
        return false;
    }

    /// <summary>
    /// 当前使用的 base URL（可通过 SetBaseUrl 修改）
    /// </summary>
    public static string BaseUrl { get; private set; } = DEFAULT_BASE_URL;

    /// <summary>
    /// 当前使用的模型名（可通过 SetModel 修改）
    /// 由 PetConfig 应用持久化配置；默认值用于独立客户端。
    /// </summary>
    public static string ModelName { get; private set; } = ResolveConfiguredModel("qwen2.5:3b");

    /// <summary>聊天专用模型。未显式覆盖时使用已安装的 qwen3:8b，和动作/摘要模型分离。</summary>
    public static string ChatModelName { get; private set; } = ResolveConfiguredChatModel("qwen3:8b");

    /// <summary>
    /// 是否就绪（上次连接成功则 true）
    /// </summary>
    public static bool IsReady { get; private set; } = false;
    private static readonly HashSet<string> ReadyModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 是否被暂停（游戏检测暂停时设为 true，此时不发起新请求）
    /// </summary>
    public static bool Paused { get; set; } = false;

    /// <summary>
    /// 最后一次检查的结果描述
    /// </summary>
    public static string LastHealthMessage { get; private set; } = "";

    private static DateTime _lastOllamaLaunchAttemptUtc = DateTime.MinValue;
    private static readonly TimeSpan OllamaLaunchCooldown = TimeSpan.FromSeconds(60);

    /// <summary>
    /// 设置 API 地址
    /// </summary>
    public static void SetBaseUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        string normalized = url.Trim().TrimEnd('/');
        if (!normalized.EndsWith("/v1")) normalized += "/v1";
        if (string.Equals(BaseUrl, normalized, StringComparison.Ordinal)) return;
        BaseUrl = normalized;
        ReadyModels.Clear();
        IsReady = false;
        LastHealthMessage = "";
    }

    /// <summary>
    /// 设置模型名
    /// </summary>
    public static void SetModel(string model)
    {
        if (string.IsNullOrWhiteSpace(model)) return;
        model = model.Trim();
        if (string.Equals(ModelName, model, StringComparison.OrdinalIgnoreCase)) return;
        ModelName = model;
        IsReady = IsModelReady(model);
    }

    /// <summary>
    /// 设置聊天专用模型。聊天和动作模型分开切换，避免为了提高对话质量而抬高动作循环的资源占用。
    /// </summary>
    public static void SetChatModel(string model)
    {
        if (string.IsNullOrWhiteSpace(model)) return;
        model = model.Trim();
        if (string.Equals(ChatModelName, model, StringComparison.OrdinalIgnoreCase)) return;
        ChatModelName = model;
    }

    /// <summary>
    /// 返回当前进程配置的本地模型。
    /// FU_XUAN_LOCAL_MODEL 只用于实验/部署覆盖，未设置时保持生产默认模型。
    /// </summary>
    public static string ResolveConfiguredModel(string fallback)
    {
        string configured = Environment.GetEnvironmentVariable("FU_XUAN_LOCAL_MODEL");
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();
        return fallback;
    }

    /// <summary>
    /// 解析聊天模型：专用环境变量优先，其次沿用全局本地模型覆盖，最后使用聊天质量默认值。
    /// </summary>
    public static string ResolveConfiguredChatModel(string fallback)
    {
        string configured = Environment.GetEnvironmentVariable("FU_XUAN_LOCAL_CHAT_MODEL");
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();
        configured = Environment.GetEnvironmentVariable("FU_XUAN_LOCAL_MODEL");
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();
        return fallback;
    }

    public static bool IsModelReady(string model)
    {
        return !string.IsNullOrWhiteSpace(model) && ReadyModels.Contains(model);
    }

    /// <summary>
    /// 重置就绪状态（连接失败时调用）
    /// </summary>
    public static void MarkUnready()
    {
        IsReady = false;
        ReadyModels.Remove(ModelName ?? "");
    }

    // ──────────────────────────────────────────────
    //  健康检查
    // ──────────────────────────────────────────────

    /// <summary>检测本地 LLM 是否可用（协程）</summary>
    public static IEnumerator CheckHealthAsync(Action<bool, string> onResult, string modelOverride = null)
    {
        string modelToCheck = string.IsNullOrWhiteSpace(modelOverride) ? ModelName : modelOverride;
        bool firstOk = false;
        bool firstServiceReachable = false;
        string firstMessage = "";

        yield return CheckHealthOnce(modelToCheck, (ok, message, serviceReachable) =>
        {
            firstOk = ok;
            firstServiceReachable = serviceReachable;
            firstMessage = message ?? "";
        });

        if (firstOk || firstServiceReachable)
        {
            onResult?.Invoke(firstOk, firstMessage);
            yield break;
        }

        string launchMessage;
        if (!TryStartOllama(out launchMessage))
        {
            onResult?.Invoke(false, firstMessage);
            yield break;
        }

        Debug.LogWarning($"[LocalLLMClient] {launchMessage}，等待本地 API 就绪后重试");
        yield return new WaitForSecondsRealtime(2f);

        bool retryOk = false;
        string retryMessage = "";
        yield return CheckHealthOnce(modelToCheck, (ok, message, _) =>
        {
            retryOk = ok;
            retryMessage = message ?? "";
        });

        if (!retryOk && !string.IsNullOrEmpty(launchMessage))
            retryMessage = $"{retryMessage}；{launchMessage}";
        onResult?.Invoke(retryOk, retryMessage);
    }

    private static IEnumerator CheckHealthOnce(
        string modelToCheck,
        Action<bool, string, bool> onResult)
    {
        if (R32Talk.BlockRemote)
        {
            onResult?.Invoke(false, "本地陪伴仅连接本机 Ollama（127.0.0.1:11434）", true);
            yield break;
        }
        if (IsolatedArrival && !AllowArrivalEndpoint())
        {
            onResult?.Invoke(false, "隔离初遇只允许本机 Ollama", true);
            yield break;
        }
        string endpoint = BaseUrl;
        string url = endpoint.Substring(0, endpoint.Length - 3) + "/api/tags";
        var healthTask = DirectGetAsync(url, 5);
        while (!healthTask.IsCompleted) yield return null;
        LocalHttpResult health = healthTask.Status == TaskStatus.RanToCompletion
            ? healthTask.Result : LocalHttpResult.Fail("健康检查任务异常终止");
        if (!string.Equals(endpoint, BaseUrl, StringComparison.Ordinal))
        {
            onResult?.Invoke(false, "本地 API 地址已更改，请重新检查", true);
            yield break;
        }

        if (health.Ok)
        {
            // Ollama service availability is not model availability.
            // The exact configured model must be present before requests are allowed.
            string body = health.Body ?? "";
            // 检查模型是否存在
            bool modelFound = (IsolatedArrival || R32Talk.Local) ? InstalledLocally(body, modelToCheck)
                : body.Contains(modelToCheck) || body.Contains(modelToCheck.Replace(":latest", ""));
            ReadyModels.RemoveWhere(m => string.Equals(m, modelToCheck, StringComparison.OrdinalIgnoreCase));
            if (modelFound) ReadyModels.Add(modelToCheck);
            if (string.Equals(modelToCheck, ModelName, StringComparison.OrdinalIgnoreCase))
                IsReady = modelFound;
            string msg = modelFound
                ? $"✅ 本地 LLM 就绪（{modelToCheck}）"
                : $"⚠️ Ollama 在线，但模型「{modelToCheck}」未找到，需运行: ollama pull {modelToCheck}";
            LastHealthMessage = msg;
            onResult?.Invoke(modelFound, msg, true);
        }
        else
        {
            ReadyModels.Remove(modelToCheck ?? "");
            if (string.Equals(modelToCheck, ModelName, StringComparison.OrdinalIgnoreCase))
                IsReady = false;
            string err = $"❌ 本地 LLM 不可达: {health.Error}（请确保 Ollama 已启动）";
            LastHealthMessage = err;
            onResult?.Invoke(false, err, false);
        }
    }

    /// <summary>
    /// 在桌宠先于 Ollama 启动时拉起本机 Ollama。
    /// 测试模式和 Unity Editor 禁止启动真实外部进程。
    /// </summary>
    private static bool TryStartOllama(out string message)
    {
        message = "";
        if (IsolatedArrival || Application.isEditor || ChatManager.IsTestMode)
            return false;

        DateTime now = DateTime.UtcNow;
        if (now - _lastOllamaLaunchAttemptUtc < OllamaLaunchCooldown)
            return false;
        _lastOllamaLaunchAttemptUtc = now;

        string executablePath = FindOllamaExecutable();
        if (string.IsNullOrEmpty(executablePath))
        {
            message = "未找到 Ollama 可执行文件";
            return false;
        }

        bool isApp = executablePath.EndsWith("ollama app.exe", StringComparison.OrdinalIgnoreCase);
        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = executablePath,
                WorkingDirectory = System.IO.Path.GetDirectoryName(executablePath),
                UseShellExecute = isApp,
                CreateNoWindow = !isApp,
                WindowStyle = isApp
                    ? System.Diagnostics.ProcessWindowStyle.Minimized
                    : System.Diagnostics.ProcessWindowStyle.Hidden
            };
            if (!isApp)
                startInfo.Arguments = "serve";

            System.Diagnostics.Process process = System.Diagnostics.Process.Start(startInfo);
            process?.Dispose();
            message = isApp ? "已启动 Ollama 应用" : "已启动 Ollama serve";
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[LocalLLMClient] 启动 Ollama 失败: {ex.Message}");
            message = "启动 Ollama 失败";
            return false;
        }
    }

    private static string FindOllamaExecutable()
    {
        string configured = Environment.GetEnvironmentVariable("OLLAMA_EXE");
        string[] candidates =
        {
            configured,
            CombineIfSet(Environment.GetEnvironmentVariable("LOCALAPPDATA"), "Programs", "Ollama", "ollama app.exe"),
            CombineIfSet(Environment.GetEnvironmentVariable("LOCALAPPDATA"), "Programs", "Ollama", "ollama.exe"),
            CombineIfSet(Environment.GetEnvironmentVariable("ProgramFiles"), "Ollama", "ollama app.exe"),
            CombineIfSet(Environment.GetEnvironmentVariable("ProgramFiles"), "Ollama", "ollama.exe")
        };

        foreach (string candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && System.IO.File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static string CombineIfSet(string root, params string[] parts)
    {
        if (string.IsNullOrWhiteSpace(root))
            return null;

        string path = root;
        foreach (string part in parts)
            path = System.IO.Path.Combine(path, part);
        return path;
    }

    // ──────────────────────────────────────────────
    //  核心请求
    // ──────────────────────────────────────────────

    /// <summary>
    /// 发送聊天请求到本地 LLM（协程，支持重试）
    /// </summary>
    /// <param name="messages">OpenAI 格式消息列表</param>
    /// <param name="onResult">完成回调（success, content）</param>
    /// <param name="temperature">采样温度</param>
    /// <param name="maxTokens">最大 token 数</param>
    /// <param name="timeout">超时秒数</param>
    public static IEnumerator ChatAsync(
        List<ChatMessage> messages,
        Action<bool, string> onResult,
        float temperature = 0.7f,
        int maxTokens = 256,
        int timeout = DEFAULT_TIMEOUT,
        string modelOverride = null)
    {
        // 被游戏模式暂停时直接跳过
        if (Paused)
        {
            onResult?.Invoke(false, "本地 LLM 已暂停（游戏模式）");
            yield break;
        }

        string requestModel = string.IsNullOrWhiteSpace(modelOverride) ? ModelName : modelOverride;
        if (!IsModelReady(requestModel))
        {
            // 首次使用前先做健康检查
            bool healthOk = false;
            yield return CheckHealthAsync((ok, _) => healthOk = ok, requestModel);
            if (!healthOk)
            {
                onResult?.Invoke(false, "本地 LLM 未就绪");
                yield break;
            }
        }

        string content = "";
        bool success = false;

        int retryLimit = IsolatedArrival ? 0 : MAX_RETRY;
        for (int retry = 0; retry <= retryLimit; retry++)
        {
            if (retry > 0)
                yield return new WaitForSeconds(0.5f);

            // Settings can change while a coroutine waits. Never replay a private
            // request to the new endpoint, including a local proxy or cloud alias.
            if (R32Talk.BlockRemote || (R32Talk.Local && !IsModelReady(requestModel)) ||
                (IsolatedArrival && (!AllowArrivalEndpoint() || !IsModelReady(requestModel))))
            {
                onResult?.Invoke(false, "本机模型连接已失效");
                yield break;
            }
            // Opt-in per account on machines where GPU initialization hangs. Never change a
            // custom OpenAI-compatible endpoint, the system proxy or Ollama's global preferences.
            bool cpu = DailyMotion.Enabled && BaseUrl == DEFAULT_BASE_URL &&
                System.IO.File.Exists(System.IO.Path.Combine(DataPathConfig.DataRoot, "ollama-cpu.flag"));
            string jsonBody = cpu ? BuildCpuRequest(messages, temperature, maxTokens, requestModel)
                                  : BuildChatRequestBody(messages, temperature, maxTokens, requestModel);
            string url = cpu ? "http://127.0.0.1:11434/api/chat" : BaseUrl + "/chat/completions";

            var postTask = DirectPostAsync(url, jsonBody, timeout);
            while (!postTask.IsCompleted) yield return null;
            LocalHttpResult res = postTask.Status == TaskStatus.RanToCompletion
                ? postTask.Result : LocalHttpResult.Fail("本地请求任务异常终止");

            if (res.Ok)
            {
                string responseText = res.Body ?? "";
                string extracted = cpu ? ExtractCpuContent(responseText) : ExtractContent(responseText);
                if (!string.IsNullOrEmpty(extracted))
                {
                    content = extracted;
                    success = true;
                    // ★ 2026-08-16：本地调用也记录（免费，供消耗对比分析）
                    UsageLogger.Record("local", requestModel, 0, 0, 0, 0);
                    break;
                }
                Debug.LogWarning($"[LocalLLM] 解析响应为空 (retry={retry}, length={responseText.Length})");
            }
            else
            {
                string errBody = res.Body ?? "";
                string errMsg = ExtractErrorMessage(errBody) ?? res.Error;
                Debug.LogWarning($"[LocalLLM] 请求失败 (retry={retry}): {errMsg}");
                if (retry >= retryLimit)
                {
                    // 连续失败 → 标记不可用
                    ReadyModels.Remove(requestModel);
                    if (string.Equals(requestModel, ModelName, StringComparison.OrdinalIgnoreCase))
                        IsReady = false;
                    content = errMsg;
                }
            }
        }

        onResult?.Invoke(success, content);
    }

    // ──────────────────────────────────────────────

    // An account can have other backends. No conversation or memory is built
    // for this lane until the named model has been verified on loopback.
    internal static IEnumerator CompanionAsync(R32Talk.Turn turn, Func<List<ChatMessage>> prepare,
        Action<bool, string> completed)
    {
        if (!turn.Current() || !IsModelReady(turn.Model))
        {
            completed(false, "");
            yield break;
        }
        var tags = DirectGetAsync("http://127.0.0.1:11434/api/tags", 5);
        while (!tags.IsCompleted) yield return null;
        if (tags.Status != TaskStatus.RanToCompletion || !tags.Result.Ok ||
            !InstalledLocally(tags.Result.Body, turn.Model) || !turn.Current())
        {
            completed(false, "");
            yield break;
        }
        var full = prepare();
        var cpu = System.IO.File.Exists(System.IO.Path.Combine(DataPathConfig.DataRoot, "ollama-cpu.flag"));
        string text = "";
        var reading = turn.Reading;
        // At most one correction, inside the same local request. A changed
        // session, cancellation, connection failure or redirect stops here.
        var messages = reading ?? full;
        bool recall = reading != null;
        string safeFallback = "";
        for (int attempt = 0; attempt < 2; ++attempt)
        {
            var options = new Dictionary<string, object>
            {
                ["num_ctx"] = 6144, ["num_predict"] = recall ? 144 : 384,
                ["temperature"] = recall ? 0f : turn.Model == R32Talk.VPet ? .24f : .56f,
                ["top_p"] = .9f, ["num_thread"] = 6, ["num_gpu"] = cpu ? 0 : -1
            };
            if (!recall && turn.Model == R32Talk.VPet)
            {
                options["repeat_penalty"] = 1.06f;
                options["repeat_last_n"] = 192;
            }
            string request = Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                model = turn.Model, messages, stream = false, think = false, keep_alive = "90s", options
            });
            if (!turn.Current()) { completed(false, ""); yield break; }
            var post = DirectPostAsync("http://127.0.0.1:11434/api/chat", request, 60);
            while (!post.IsCompleted) yield return null;
            if (post.Status != TaskStatus.RanToCompletion || !post.Result.Ok || !turn.Current())
            {
                completed(false, "");
                yield break;
            }
            text = R32Talk.Extract(post.Result.Body, turn.Owner);
            if (recall && R32Talk.Review)
                Debug.Log("[R32Recall] source=user accepted=" + !string.IsNullOrEmpty(text));
            bool needsText = R32Talk.NeedsTextOnlyReply(text);
            bool receipt = R32Talk.RetryUnpromptedReceipt(text, full[full.Count - 1].content);
            bool loop = !recall && R32Talk.Echoed(text, full);
            if (needsText || receipt || R32Talk.PromisesExternalAction(text))
            {
                turn.Owner.SafeExpression = "";
                text = safeFallback = needsText ? R32Talk.NoPicture :
                    (receipt ? R32Talk.NoReceipt : R32Talk.NoPromise);
                if (attempt != 0) break;
                messages = needsText ? R32Talk.TextOnlyRetry(full) : R32Talk.ConversationRetry(full);
            }
            else if (loop)
            {
                turn.Owner.SafeExpression = "";
                text = safeFallback = R32Talk.LostThread;
                if (attempt != 0) break;
                messages = R32Talk.EchoRetry(full);
            }
            else if (string.IsNullOrEmpty(text) && recall)
                messages = full;
            else break;
            recall = false;
        }
        if (!string.IsNullOrEmpty(safeFallback))
        {
            if (string.IsNullOrEmpty(text)) text = safeFallback;
            if (R32Talk.Review) Debug.Log((safeFallback == R32Talk.NoPicture ? "[R32TextOnly]" :
                "[R32CompanionOnly]") + " revised=" + (text != safeFallback));
        }
        if (string.IsNullOrEmpty(text))
        {
            completed(false, "");
            yield break;
        }
        UsageLogger.Record("local", turn.Model, 0, 0, 0, 0);
        if (R32Talk.Review)
            Debug.Log("[R32TalkProbe] pairs=" + (full.Count - 2) / 2 + " model=" + turn.Model);
        completed(true, text);
    }

    //  简化接口：单一 system + user prompt
    // ──────────────────────────────────────────────

    /// <summary>发送一轮 system+user 对话（最常用）</summary>
    public static IEnumerator PromptAsync(
        string systemPrompt,
        string userPrompt,
        Action<bool, string> onResult,
        float temperature = 0.7f,
        int maxTokens = 256,
        int timeout = DEFAULT_TIMEOUT,
        string modelOverride = null)
    {
        var messages = new List<ChatMessage>
        {
            new ChatMessage { role = "system", content = systemPrompt },
            new ChatMessage { role = "user", content = userPrompt }
        };
        return ChatAsync(messages, onResult, temperature, maxTokens, timeout, modelOverride);
    }

    /// <summary>仅发送 user prompt（无 system）</summary>
    public static IEnumerator SimplePromptAsync(
        string prompt,
        Action<bool, string> onResult,
        float temperature = 0.7f,
        int maxTokens = 256)
    {
        var messages = new List<ChatMessage>
        {
            new ChatMessage { role = "user", content = prompt }
        };
        return ChatAsync(messages, onResult, temperature, maxTokens);
    }

    // ──────────────────────────────────────────────
    //  消息模型
    // ──────────────────────────────────────────────

    [Serializable]
    public class ChatMessage
    {
        public string role;
        public string content;
    }

    // ──────────────────────────────────────────────
    //  请求构建
    // ──────────────────────────────────────────────

    [Serializable]
    private sealed class CpuOptions
    {
        public int num_gpu = 0;
        public int num_thread = 6;
        public int num_ctx = 8192;
        public int num_predict;
        public float temperature;
    }

    [Serializable]
    private sealed class CpuRequest
    {
        public string model;
        public bool stream = false;
        public bool think;
        public List<ChatMessage> messages;
        public CpuOptions options;
    }

    [Serializable]
    private sealed class CpuReply
    {
        public ChatMessage message = null;
        public bool done = false;
    }

    private static string BuildCpuRequest(List<ChatMessage> messages, float temperature, int maxTokens, string modelName)
    {
        string effort = ResolveReasoningEffort(modelName);
        return JsonUtility.ToJson(new CpuRequest
        {
            model = modelName, messages = messages, think = effort != null && effort != "none",
            options = new CpuOptions { num_predict = maxTokens, temperature = temperature }
        });
    }

    private static string ExtractCpuContent(string json)
    {
        try
        {
            CpuReply reply = JsonUtility.FromJson<CpuReply>(json);
            return reply?.done == true && reply.message?.role == "assistant" ? reply.message.content : null;
        }
        catch (ArgumentException) { return null; }
    }

    private static string BuildChatRequestBody(List<ChatMessage> messages, float temperature, int maxTokens, string modelName)
    {
        var sb = new StringBuilder();
        sb.Append('{');
        sb.Append("\"model\":\"").Append(EscapeJson(modelName)).Append("\",");
        sb.Append("\"temperature\":").Append(temperature.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(',');
        sb.Append("\"max_tokens\":").Append(maxTokens).Append(',');
        // Qwen3 等推理模型在 Ollama /v1 兼容接口默认会开启 thinking。
        // 日常桌宠回复需要把预算留给最终 content；复杂任务可通过环境变量重新开启。
        string reasoningEffort = ResolveReasoningEffort(modelName);
        if (!string.IsNullOrEmpty(reasoningEffort))
            sb.Append("\"reasoning_effort\":\"").Append(EscapeJson(reasoningEffort)).Append("\",");
        // ★ 2026-08-15：显式扩展上下文窗口到 8K——动作翻译/闲话 prompt 较大（schema 可达 5K 字符），
        //   默认 4K 上下文会截断导致本地模型 JSON 解析失败回退云端。Ollama 支持按请求覆盖 num_ctx。
        sb.Append("\"options\":{\"num_ctx\":8192},");
        sb.Append("\"messages\":[");
        for (int i = 0; i < messages.Count; i++)
        {
            if (i > 0) sb.Append(',');
            var m = messages[i];
            sb.Append("{\"role\":\"");
            sb.Append(EscapeJson(m.role));
            sb.Append("\",\"content\":\"");
            sb.Append(EscapeJson(m.content));
            sb.Append("\"}");
        }
        sb.Append("]");
        sb.Append('}');
        return sb.ToString();
    }

    /// <summary>
    /// 解析本地模型的推理开关。
    /// FU_XUAN_LOCAL_REASONING_EFFORT 支持 none/low/medium/high/max；
    /// 未设置时仅对 qwen3 系列默认关闭，保持 qwen2.5 等非推理模型原行为。
    /// </summary>
    private static string ResolveReasoningEffort(string modelName)
    {
        string configured = Environment.GetEnvironmentVariable("FU_XUAN_LOCAL_REASONING_EFFORT");
        if (string.IsNullOrWhiteSpace(configured))
        {
            if (!modelName.StartsWith("qwen3", StringComparison.OrdinalIgnoreCase))
                return null;
            return "none";
        }

        string value = configured.Trim().ToLowerInvariant();
        return value == "none" || value == "low" || value == "medium"
            || value == "high" || value == "max" ? value : null;
    }

    // ──────────────────────────────────────────────
    //  响应解析
    // ──────────────────────────────────────────────

    /// <summary>从 OpenAI 响应中提取 content 字段</summary>
    private static string ExtractContent(string responseJson)
    {
        try
        {
            // 定位到 choices[0].message.content
            int choicesIdx = responseJson.IndexOf("\"choices\"");
            if (choicesIdx < 0) return null;

            int msgIdx = responseJson.IndexOf("\"message\"", choicesIdx);
            if (msgIdx < 0) return null;

            int contentIdx = responseJson.IndexOf("\"content\"", msgIdx);
            if (contentIdx < 0) return null;

            int colon = responseJson.IndexOf(':', contentIdx + 9);
            if (colon < 0) return null;

            int valStart = colon + 1;
            while (valStart < responseJson.Length && responseJson[valStart] == ' ') valStart++;
            if (valStart >= responseJson.Length || responseJson[valStart] != '"') return null;

            valStart++;
            int valEnd = valStart;
            bool escaped = false;
            while (valEnd < responseJson.Length)
            {
                if (escaped) { escaped = false; valEnd++; continue; }
                if (responseJson[valEnd] == '\\') { escaped = true; valEnd++; continue; }
                if (responseJson[valEnd] == '"') break;
                valEnd++;
            }
            if (valEnd >= responseJson.Length) return null;

            string raw = responseJson.Substring(valStart, valEnd - valStart);
            return raw.Replace("\\\"", "\"").Replace("\\n", "\n").Replace("\\r", "\r").Replace("\\t", "\t").Replace("\\\\", "\\");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[LocalLLM] 解析响应异常: {e.Message}");
            return null;
        }
    }

    /// <summary>从错误响应中提取 error.message</summary>
    private static string ExtractErrorMessage(string errorJson)
    {
        try
        {
            int errIdx = errorJson.IndexOf("\"error\"");
            if (errIdx < 0) return null;
            int msgIdx = errorJson.IndexOf("\"message\"", errIdx);
            if (msgIdx < 0) return null;
            int colon = errorJson.IndexOf(':', msgIdx + 9);
            if (colon < 0) return null;
            int start = colon + 1;
            while (start < errorJson.Length && errorJson[start] == ' ') start++;
            if (start >= errorJson.Length || errorJson[start] != '"') return null;
            start++;
            int end = start;
            bool esc = false;
            while (end < errorJson.Length)
            {
                if (esc) { esc = false; end++; continue; }
                if (errorJson[end] == '\\') { esc = true; end++; continue; }
                if (errorJson[end] == '"') break;
                end++;
            }
            if (end >= errorJson.Length) return null;
            return errorJson.Substring(start, end - start).Replace("\\\"", "\"");
        }
        catch { return null; }
    }

    /// <summary>JSON 转义（简化版）</summary>
    private static string EscapeJson(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\n", "\\n")
                .Replace("\r", "\\r")
                .Replace("\t", "\\t");
    }

    private sealed class LocalHttpResult
    {
        public bool Ok;
        public string Body;
        public string Error;
        public static LocalHttpResult Success(string body) => new LocalHttpResult { Ok = true, Body = body };
        public static LocalHttpResult Fail(string error, string body = "") => new LocalHttpResult { Ok = false, Error = error, Body = body };
    }

    // Direct loopback transport: UnityWebRequest on Windows can route through the user's
    // system proxy (which answers 502 for 127.0.0.1 Ollama). HttpClient with UseProxy=false
    // bypasses the system proxy while keeping requests strictly non-blocking on the main thread.
    private static readonly System.Net.Http.HttpClient LocalDirectClient = new System.Net.Http.HttpClient(
        new System.Net.Http.HttpClientHandler
        {
            UseProxy = false, AllowAutoRedirect = false, UseCookies = false
        })
    { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

    private static async Task<LocalHttpResult> DirectGetAsync(string url, int timeoutSec)
    {
        using (var cts = new System.Threading.CancellationTokenSource(timeoutSec * 1000))
        {
            try
            {
                using (var resp = await LocalDirectClient.GetAsync(url, cts.Token).ConfigureAwait(false))
                {
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return resp.IsSuccessStatusCode ? LocalHttpResult.Success(body)
                        : LocalHttpResult.Fail($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}", body);
                }
            }
            catch (OperationCanceledException) { return LocalHttpResult.Fail("Request timeout"); }
            catch (Exception ex) { return LocalHttpResult.Fail(ex.Message); }
        }
    }

    private static async Task<LocalHttpResult> DirectPostAsync(string url, string jsonBody, int timeoutSec)
    {
        using (var cts = new System.Threading.CancellationTokenSource(timeoutSec * 1000))
        {
            try
            {
                using (var content = new System.Net.Http.StringContent(jsonBody, Encoding.UTF8, "application/json"))
                using (var resp = await LocalDirectClient.PostAsync(url, content, cts.Token).ConfigureAwait(false))
                {
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return resp.IsSuccessStatusCode ? LocalHttpResult.Success(body)
                        : LocalHttpResult.Fail($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}", body);
                }
            }
            catch (OperationCanceledException) { return LocalHttpResult.Fail("Request timeout"); }
            catch (Exception ex) { return LocalHttpResult.Fail(ex.Message); }
        }
    }
}
