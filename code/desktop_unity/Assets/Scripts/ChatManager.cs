using System;
using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;

/// <summary>
/// 聊天管理器 — 支持 OpenAI 兼容 Function Calling (工具调用)
/// 符玄可以用「法阵术式」操控电脑（打开网页、搜索、截图、调音量等）
/// </summary>
public partial class ChatManager : MonoBehaviour
{
    [Header("API 设置")]
    public string apiUrl = "https://api.deepseek.com";
    [System.NonSerialized] public string apiKey = ChatConfig.ApiKey;
    public string model = "deepseek-v4-flash";

    [Header("工具调用（符玄法阵）")]
    public ToolCallInvoker toolInvoker;
    public bool enableTools = true;

    // ==================================================================
    //  角色设定 — 符玄 + 法阵能力（从 Resources/SystemPrompt.txt 加载）
    // ==================================================================
    private string _systemPromptTemplate;
    private string _defaultFuXuanSystemPrompt;
    private string _lastSwitchedPackId = CharacterPackLoader.DefaultPackId;
    private int _lastSwitchedEpoch = -1;
    /// <summary>法眼 — 行为追踪器</summary>
    public ActivityTracker activityTracker;
    /// <summary>最近一次对话涉及的话题（用于知识库搜索）</summary>
    private string _lastConversationTopic = "";
    /// <summary>藏书阁检索结果缓存（注入 SystemPrompt）</summary>
    private string _cachedKnowledgeContext = "";

    // ==================================================================
    //  测试模式：存在标记文件时跳过所有持久化写入（记忆/人格/反思）
    //  防止自动化测试消息污染符玄的忆境与人格演化。
    //  开启方式：在 DataPathConfig.DataRoot 下创建空文件 .test_mode
    // ==================================================================
    protected void OnDestroy()
    {
        if (CharacterPackLoader.Shared != null)
            CharacterPackLoader.Shared.OnCharacterSwitched -= HandleCharacterSwitched;
    }

    public static bool IsTestMode => System.IO.File.Exists(DataPathConfig.TestModeFile);

    protected void Awake()
    {
        // 官方平台账单无法由桌宠实时读取；记录本进程实际使用的 Key 身份，便于事后核对归属。
        UsageLogger.RecordRuntimeIdentity();
        // ——— 加载 SystemPrompt ———
        var asset = Resources.Load<TextAsset>("SystemPrompt");
        if (asset != null)
            _defaultFuXuanSystemPrompt = asset.text;
        else
            _defaultFuXuanSystemPrompt = "你是符玄，仙舟「罗浮」太卜司之首。";
        _systemPromptTemplate = _defaultFuXuanSystemPrompt;

        activityTracker = ActivityTracker.Instance;
        if (FxRuntime.Current == null)
            BridgeRuntime.Attach(this, typeof(BridgeRuntime));
        CharacterPackLoader.Shared.OnCharacterSwitched += HandleCharacterSwitched;

        // 反思机制已接线：SendRequestCoroutine 每次对话结束后调用
        // PetMemory.CheckReflection() → DoReflection()（DeepSeek 提炼）→ CommitReflection()。
    }

    /// <summary>构建仅含认证技能的身体动作边界提示。</summary>
    public static string BuildCertifiedBodySkillBoundary()
    {
        var builder = new StringBuilder("\n【身体动作边界】仅当用户明确要求桌宠本人做出动作时，才可通过 request_body_skill 请求已认证的语义技能。不得请求或输出 Live2D 原始参数、关键帧或参数映射。可用技能：");
        foreach (var skill in CertifiedMotionLibrary.LlmExposedEntries)
            builder.Append("\n- ").Append(skill.SkillId).Append("：").Append(skill.SemanticBoundary);
        return builder.ToString();
    }

    /// <summary>注入身体参数知识 — 让 AI 理解自己的 Live2D 参数</summary>
    private string InjectParameterKnowledge()
    {
        return BuildCertifiedBodySkillBoundary();
    }

    /// <summary>注入闭环演武能力 — 让 AI 知道演武后可自评自省</summary>
    private string InjectClosedLoopCapability()
    {
        return BuildCertifiedBodySkillBoundary()
            + "旧预设动作与旧生成动作仍在重新认证，不能调用或承诺。\n";
    }

    /// <summary>
    /// T7: 注入多步并行施法能力（Speculative Multi-Action，借鉴 UFO² 减少 51% LLM 调用）
    /// 提示模型：当用户请求包含多个独立子任务时，一次返回多个 tool_call，减少往返。
    /// </summary>
    private string InjectMultiActionCapability()
    {
        return @"

【并行施法 — 多步联动，减少往返】
本座已习得「并行施法」之术（源自 UFO² Speculative Multi-Action）：
1. 若主人一句话中包含多个【相互独立】的子任务，本座应一次请求中同时返回多个 tool_call（并行），而非逐个调用、多轮往返。
   • 例：「打开浏览器并搜索天气」→ 一次返回 open_url + search_web 两个 tool_call
   • 例：「截图并查看磁盘剩余」→ 一次返回 take_screenshot + get_system_info
2. 并行条件：各子任务之间无数据依赖（后一个不需要前一个的结果作为输入）。
3. 若子任务【有依赖】则不可并行（如「先读文件内容，再根据内容修改」→ 必须等前一步结果）。
4. 每个并行 tool_call 独立携带完整参数，互不引用。
5. 并行施法完成后，本座应综合所有结果给出完整汇报。";
    }

    // ==================================================================
    //  数据模型
    // ==================================================================

    [System.Serializable]
    public class Entry
    {
        public string role;    // "system" | "user" | "assistant" | "tool"
        public string content;
        public string tool_call_id;  // tool 角色的回复 id
        public string name;          // tool 角色的函数名
        [System.NonSerialized] internal LocalRoleplayPromptBuilder.MeetingTurn meeting;
        [System.NonSerialized] internal R32Talk.Pair r32;
        [System.NonSerialized] internal bool localOnly;
        [System.NonSerialized]
        public string toolCallsJson; // assistant 消息的 tool_calls JSON（只在 role=assistant 时有意义）
    }

    // ==================================================================
    //  事件
    // ==================================================================

    public enum RequestStage
    {
        Idle,
        Thinking,
        LocalGenerating,
        Connecting,
        Generating,
        RunningTool,
        Retrying,
        Error,
        Cancelled
    }

    /// <summary>AI 开始处理请求时触发（用于显示"思考中…"状态）</summary>
    public System.Action OnRequestStarted;
    /// <summary>收到 AI 文字回复时触发</summary>
    public System.Action<string> OnNewReply;
    /// <summary>开发者本地指令回执；不写入聊天历史，也不进入模型请求。</summary>
    public System.Action<string> OnDeveloperCommandReply;
    /// <summary>回复解析出表情标记时触发（参数 = 标准英文表情名，如 happy/angry/confused）</summary>
    public System.Action<string> OnExpressionTag;
    /// <summary>执行了工具调用时触发（参数 = 工具名）</summary>
    public System.Action<string> OnToolCalled;
    /// <summary>工具调用有结果时触发</summary>
    public System.Action<string, string> OnToolResult; // (toolName, result)
    /// <summary>逐句切换时触发（参数：当前句子, 索引, 总数）</summary>
    public System.Action<string, int, int> OnSentenceChanged;
    /// <summary>API 请求出错时触发（用于显示错误提示）</summary>
    public System.Action<string> OnRequestError;
    public System.Action<string> OnRequestStatusChanged;

    // ==================================================================
    //  状态
    // ==================================================================

    private List<Entry> _history = new List<Entry>();
    private bool _isWaiting = false;
    private RequestStage _requestStage = RequestStage.Idle;
    private string _requestStatusText = "就绪";
    private string _lastReply = "";
    private string _lastError = "";
    // 回复收尾的成功信号：不能用 _lastError 判断，因为云端失败后本地回退可能成功。
    private bool _replyPublished = false;
    private System.Action _onUpdate;

    // ---- T5: 旧史摘要（被裁剪历史的本地 Ollama 摘要，缓存后注入保持上下文连续）----
    private string _historySummary = "";

    // ---- 请求看门狗：防止 API 卡死永久锁住 _isWaiting ----
    private float _requestStartTime = 0f;
    private const float REQUEST_TIMEOUT = 600f; // 600 秒（10分钟）总超时，覆盖多轮工具链（含 GLM-4V 180s）

    // ---- 中止标志：看门狗超时时通知协程尽快退出 ----
    private bool _abortRequested = false;

    // ---- 请求代际：看门狗中止/新消息接管时递增，旧协程恢复后凭代际不符自动退场 ----
    private int _requestGeneration = 0;
    private int _historyRevision;
    private int _knowledgeSearchTicket;
    private int _summaryTicket;
    /// <summary>当前在途的 SendRequestCoroutine（看门狗用于 StopCoroutine 强制中断）</summary>
    private Coroutine _activeRequestCoroutine = null;

    // ---- 成本熔断：本次请求循环中 openclaw_task 已因不可重试错误失败，
    //      则后续轮次禁止再次调用（防 LLM 换说法反复重试烧 token）----
    private bool _openclawTaskFatalSeen = false;

    // ---- 本地意图分类：用于 tools 过滤（由 ClassifyIntent 回调写入）----
    private string _lastIntent = "";
    /// <summary>T4: 意图分类是否就绪（首轮请求前等待，避免用残留/空意图）</summary>
    private bool _intentReady = true;
    /// <summary>T4: 首轮等待意图分类的最长时间（秒），超时回退全量探测</summary>
    private const float INTENT_WAIT_TIMEOUT = 3f;
    /// <summary>当前 tool 轮次，0 = 第一轮</summary>
    private int _toolRound = 0;

    // ---- 消息队列：等待时输入不会丢 ----
    private Queue<(string text, System.Action onUpdate, string caseId, bool explicitTurn)> _messageQueue
        = new Queue<(string, System.Action, string, bool)>();

    // Capture the case at request start. The inbox may advance to the next case
    // while a cloud/tool request is still completing.
    private string _activeRequestCaseId = "";

    // ---- 句子队列：长回复逐句显示 ----
    private List<string> _sentenceList = new List<string>();
    private int _sentenceIdx = -1;
    private float _sentenceTimer = 0f;
    private bool _isSentenceAnimating = false;
    private string _fullReplyText = "";

    // ---- 流式句子积累（每轮 tool loop 重置）----
    private StringBuilder _streamBuf = new StringBuilder();
    private int _streamLastSplit = 0;
    private bool _streamCompleted = false;
    public float sentenceInterval = 2.5f;

    public bool IsWaiting => _isWaiting;
    public RequestStage Stage => _requestStage;
    public string RequestStatusText => _requestStatusText;
    public int QueuedMessageCount => _messageQueue.Count;
    public List<Entry> History => _history;
    public string LastReply => _lastReply;
    public string LastError => _lastError;
    public int HistoryCount => _history.Count;

    // ---- 句子队列公开接口 ----
    public bool IsSentenceAnimating => _isSentenceAnimating;
    public bool HasMultiSentenceReply => _sentenceList.Count > 1;
    public string CurrentSentence { get; private set; }
    public int SentenceIndex => _sentenceIdx + 1;
    public int SentenceCount => _sentenceList.Count;
    public string FullReplyText => _fullReplyText;
    /// <summary>句子列表（只读，供 ContextMenu 独立重播）</summary>
    public List<string> SentenceList => _sentenceList;
    /// <summary>每次新回复递增，用于外部检测是否有新回复</summary>
    public int SentenceVersionId { get; private set; } = 0;

    /// <summary>获取用户和助手的历史记录（不含 system prompt）</summary>
    public List<Entry> GetVisibleHistory()
    {
        return _history.FindAll(e => e.role != "system");
    }

    public void SetConfig(string url, string key, string modelName)
    {
        apiUrl = url;
        apiKey = key;
        model = modelName;
    }

    /// <summary>
    /// 角色切换隔离：立即作废旧角色在途异步请求与队列，清空当前会话缓冲，
    /// 防止旧角色的延迟回复、工具任务或记忆写回污染新角色。
    /// </summary>
    public void ResetSessionForCharacterSwitch(string newPackId, int characterEpoch)
    {
        _abortRequested = true;
        _isWaiting = false;
        _requestStartTime = 0f;
        _requestGeneration++;
        if (_activeRequestCoroutine != null)
        {
            StopCoroutine(_activeRequestCoroutine);
            _activeRequestCoroutine = null;
        }
        _messageQueue.Clear();
        _history.RemoveAll(e => e.role != "system");
        _historyRevision++;
        _conversationSinceSummary = 0;
        _lastConversationTopic = "";
        _historySummary = "";
        _cachedKnowledgeContext = "";
        _isSentenceAnimating = false;
        _sentenceList.Clear();
        _sentenceIdx = 0;
        _lastReply = "";
        _lastError = "";
        ConversationMotion?.emotion?.ClearContactSignal();
        RefreshSystemPromptTemplateForActiveCharacter();
        SetRequestStatus("已切换角色: " + (string.IsNullOrWhiteSpace(newPackId) ? CharacterPackLoader.DefaultPackId : newPackId), RequestStage.Idle);
        _onUpdate?.Invoke();
    }

    private void HandleCharacterSwitched(object sender, CharacterSwitchEventArgs e)
    {
        if (e == null) return;
        if (_lastSwitchedEpoch == e.CharacterEpoch &&
            string.Equals(_lastSwitchedPackId, e.ActivePackId, StringComparison.OrdinalIgnoreCase))
            return;
        _lastSwitchedPackId = e.ActivePackId;
        _lastSwitchedEpoch = e.CharacterEpoch;
        ResetSessionForCharacterSwitch(e.ActivePackId, e.CharacterEpoch);
    }

    private void RefreshSystemPromptTemplateForActiveCharacter()
    {
        if (string.Equals(CharacterCardLoader.ActivePackId, CharacterPackLoader.DefaultPackId, StringComparison.OrdinalIgnoreCase))
            _systemPromptTemplate = _defaultFuXuanSystemPrompt;
        else
            _systemPromptTemplate = CharacterCardLoader.CorePrompt;
    }

    // ==================================================================
    //  测试专用：表情注入（不走 LLM，直接触发左侧气泡 + 表情徽章）
    // ==================================================================

    /// <summary>
    /// 测试模式：直接注入一条"符玄表情回复"到历史。
    /// 内容形如"【表情:xxx】"，经 CleanDisplayText 后气泡显示干净文本，
    /// 同时触发 OnExpressionTag（右上角徽章）与 OnNewReply（形象跳跃）。
    /// 仅供测试脚本通过 inbox 通道触发（@@emote: 前缀），生产环境不可用。
    /// </summary>
    public void InjectEmoteTest(string expName)
    {
        if (!IsTestMode) return; // 仅测试模式允许注入

        string mapped = MapExpName(expName);
        string display = ChatConfig.EmoteDisplayText(mapped) ?? "……";
        // 历史里存带标记的原文（RebuildLog 时 CleanDisplayText 会剥掉标记）
        _history.Add(new Entry { role = "assistant", content = $"【表情:{mapped}】{display}" });
        TrimHistory();
        _lastReply = display;
        _fullReplyText = display;
        OnExpressionTag?.Invoke(mapped); // 徽章
        OnNewReply?.Invoke(display);      // 形象跳跃 + HistoryCount 变化 → RebuildLog
        PlayExpressionUnified(mapped, pulseMouth: true);
        Debug.Log($"[ChatManager] 🎭 测试注入表情: {expName} → {mapped}（{display}）");
    }

    // ==================================================================
    //  核心：API 请求循环（支持多次 tool_call 回环）
    // ==================================================================

    private const int MAX_TOOL_ROUNDS = 10; // 防止无限循环（5->10: 复杂任务如"读文件→改文件→编译"需多轮）
    /// <summary>排队消息上限，超出丢弃最旧（防高并发消息塞爆内存）</summary>
    private const int MAX_QUEUED_MESSAGES = 20;
    /// <summary>历史消息最大条数，超出时裁剪最早的（保留最近 N 条）</summary>
    private const int MAX_HISTORY_ENTRIES = 60;
    /// <summary>T5: 历史字符预算（中文约 1 字符≈1 token），超出部分裁剪并走本地摘要</summary>
    private const int HISTORY_CHAR_BUDGET = 15000;

    /// <summary>API 自动重试计数（每次新消息重置）</summary>
    private int _apiRetryCount = 0;

    /// <summary>判断是否应该自动重试 API 请求</summary>
    private bool ShouldRetry(string error, out int attempt)
    {
        attempt = _apiRetryCount + 1;
        if (string.IsNullOrEmpty(error) || attempt > 3) return false;

        // 成本闸门是本地预算决策，不是网络故障；重试只会再次撞闸，不能绕过预算。
        if (TokenBudgetManager.IsBudgetRejection(error))
        {
            _lastError = error;
            return false;
        }

        // 400 Bad Request → 请求格式错误，重试无意义；附加友好诊断信息
        if (error.Contains("400"))
        {
            _lastError = DiagnoseBadRequest(error);
            return false;
        }
        // 401/403 → 鉴权错误，重试无意义
        if (error.Contains("401") || error.Contains("403")) return false;

        _apiRetryCount = attempt;
        return true;
    }

    /// <summary>对 400 Bad Request 生成友好诊断（消息过长 / 工具参数损坏 / 模型限制）</summary>
    private string DiagnoseBadRequest(string rawError)
    {
        int histCount = _history?.Count ?? 0;
        int bodyLen = 0;
        try { bodyLen = System.Text.Encoding.UTF8.GetByteCount(BuildRequestBody()); } catch { }

        string extra;
        if (bodyLen > 180000)
            extra = "消息体过大（约 " + (bodyLen / 1024) + "KB），建议缩短上下文或清理记忆";
        else if (bodyLen > 60000)
            extra = "消息体较大（约 " + (bodyLen / 1024) + "KB），可能超过模型上下文限制";
        else
            extra = "工具参数 JSON 可能格式错误，或请求包含模型不支持的字段";

        return $"{rawError} | 诊断: 历史 {histCount} 条 / 请求体约 {bodyLen / 1024}KB，{extra}";
    }

    private IEnumerator SendRequestCoroutine(int generation, string requestCaseId)
    {
        if (ChatConfig.UseOllamaMode || LocalLLMClient.IsolatedArrival)
            yield return StartCoroutine(DoOllamaOnlyReply());
        else
            yield return StartCoroutine(DoToolLoop());

        // ★ 代际守卫：请求已被看门狗中止，或新请求已接管 → 旧协程立即退场，
        //   不再执行 _isWaiting/队列/记忆等收尾，避免与新模式并发污染状态
        if (generation != _requestGeneration || _abortRequested)
        {
            _activeRequestCoroutine = null;
            yield break;
        }

        bool replyPublished = _replyPublished;
        FxRuntime.Report("chat", replyPublished ? "published" : "no-reply");
        _isWaiting = false;
        _requestStartTime = 0f; // 请求完成，停止看门狗
        if (replyPublished)
            SetRequestStatus("就绪", RequestStage.Idle);
        else if (string.IsNullOrEmpty(_lastError))
        {
            _lastError = "请求未生成有效回复";
            SetRequestStatus("请求失败", RequestStage.Error);
        }
        _onUpdate?.Invoke();
        // A listener may have switched roles or started another turn synchronously.
        if (generation != _requestGeneration || _abortRequested) yield break;

        // 只在带 case_id 的质量测试中启动裁判；日常运行零额外评分开销。
        if (replyPublished && !LocalLLMClient.IsolatedArrival && !string.IsNullOrEmpty(requestCaseId) && !string.IsNullOrEmpty(_lastReply))
        {
            string judgeInput = GetLastUserMessage();
            string judgeReply = _lastReply;
            string judgeCaseId = requestCaseId;
            string replySource = ChatConfig.UseOllamaMode ? "local" : "cloud";
            string replyModel = ChatConfig.UseOllamaMode
                ? LocalRoleplayPromptBuilder.TelemetryModelName(LocalLLMClient.ChatModelName)
                : model;
            QualityReviewStore.Record(judgeCaseId, replySource, replyModel, judgeInput, judgeReply);
            StartCoroutine(ReplyQualityJudge.EvaluateAsync(judgeInput, judgeReply, result =>
            {
                QualityTelemetry.RecordChatQuality(
                    replySource, replyModel, result, judgeCaseId);
            }));
        }

        // 当前协程已经完成，先清理自身引用，再启动队列中的下一条消息。
        // 否则 SendMessageInternal 会写入新协程引用，随后被旧协程末尾的 null 覆盖。
        _activeRequestCoroutine = null;

        // 失败请求不触发反思、人格演化和知识库后台检索，避免把失败状态写成有效交互。
        if (ServiceAuthority?.AllowsCloudReflection != false &&
            replyPublished && _explicitToolTurn && !_sawPrivateToolData && ConversationMemory != null &&
            !IsTestMode && !ApiClient.ShouldBlockCloudPublic() && !LocalLLMClient.IsolatedArrival)
        {
            var candidates = ConversationMemory.CheckReflection();
            if (candidates != null && candidates.Count >= 2)
            {
                StartCoroutine(DoReflection(candidates));
            }
        }

        if (replyPublished && _explicitToolTurn && !_sawPrivateToolData && !LocalLLMClient.IsolatedArrival)
        {
            // 完成当前轮记录之后才能出队。下一条消息会覆盖用户、回复与授权状态。
            if (!IsTestMode && !string.IsNullOrWhiteSpace(_lastReply) && ConversationMotion != null &&
                ConversationMotion.emotion != null)
            {
                ConversationMotion.emotion.NoteConversation();
                FxRuntime.Report("emotion", "conversation");
            }

            // ——— 人格演化：记录本次交互 ———
            RecordPersonalityInteraction();

            // ——— 知识库：针对对话话题进行后台检索（缓存结果供下次对话使用）———
            StartCoroutine(BackgroundKnowledgeSearch());
        }

        // ——— 处理队列中的下一条消息 ———
        if (_messageQueue.Count > 0)
        {
            var next = _messageQueue.Dequeue();
            SendMessageInternal(next.text, next.onUpdate, next.caseId, next.explicitTurn);
        }
    }

    /// <summary>
    /// 本地模式：先由轻量模型判断是否需要工具，再执行本地法阵，最后由聊天模型生成角色回复。
    /// 不进入云端工具循环，也不在本地失败时回退云端。
    /// </summary>
    private string GetLastUserMessage()
    {
        for (int i = _history.Count - 1; i >= 0; i--)
        {
            if (_history[i].role == "user") return _history[i].content ?? "";
        }
        return "";
    }

    private IEnumerator DoOllamaOnlyReply()
    {
        string userMessage = GetLastUserMessage();
        if (LocalLLMClient.IsolatedArrival && LocalContextAnswer.TryAddressChange(userMessage, out string newName))
        {
            yield return StartCoroutine(ChangeMeetingAddress(userMessage, newName));
            yield break;
        }
        if (R32Talk.BlockRemote)
        {
            _lastError = "本地陪伴仅连接这台电脑的 Ollama（127.0.0.1:11434），没有发送本条消息。";
            SetRequestStatus("请检查本地模型地址", RequestStage.Error);
            OnRequestError?.Invoke(_lastError);
            yield break;
        }
        bool mayPlan = !R32Talk.Local || R32Talk.MayPlan(userMessage);
        if (R32Talk.Review) Debug.Log($"[R32TalkRoute] planner={mayPlan}");
        if (ToolAccessGranted && mayPlan && LocalToolRouter.IsExplicitBodyRequest(userMessage))
        {
            // 明确身体请求先走确定性认证路由；聊天模型不可用时也能执行真实技能。
            // 仍复用原有白名单、参数加固和 ToolCallInvoker，不开放原始参数入口。
            LocalToolPlan bodyPlan;
            if (!LocalToolRouter.TryBuildKeywordPlan("body", userMessage, out bodyPlan)
                || bodyPlan.ToolName != "request_body_skill"
                || !LocalToolRouter.IsAllowed(bodyPlan.ToolName, "body"))
            {
                PublishDeterministicBodyReply("目前没有与这个请求匹配的已认证身体动作，本座不会随意尝试未经验证的动作。");
                yield break;
            }

            string hardenedArgs;
            string hardeningError;
            if (!LocalToolRouter.TryHardenPlanArguments(bodyPlan.ToolName, userMessage,
                bodyPlan.ArgumentsJson, out hardenedArgs, out hardeningError))
            {
                PublishDeterministicBodyReply("身体动作请求未通过认证校验：" + hardeningError);
                yield break;
            }
            bodyPlan.ArgumentsJson = hardenedArgs;
            string bodyResult = null;
            yield return StartCoroutine(ExecuteLocalPlannedToolCoroutine(bodyPlan, result => bodyResult = result));
            if (_abortRequested) yield break;
            PublishDeterministicBodyReply(bodyResult ?? "身体动作请求没有返回结果，请稍后重试。");
            yield break;
        }

        SetRequestStatus("检查本地模型…", RequestStage.Thinking);
        // 桌宠可能先于 Ollama 启动；启动阶段的一次健康检查失败不能永久锁死聊天。
        // 发送消息时主动重试，确保 Ollama 后启动或模型刚加载完成后仍能恢复对话。
        bool chatReady = ConversationModel != null
            && ConversationModel.CanProcessChat;
        string healthDetail = LocalLLMClient.LastHealthMessage ?? "";
        float deadline = Time.realtimeSinceStartup + 20f;
        while (!chatReady && Time.realtimeSinceStartup < deadline)
        {
            bool checkedNow = false;
            yield return LocalLLMClient.CheckHealthAsync((ok, msg) =>
            {
                checkedNow = true;
                healthDetail = msg ?? "";
                chatReady = ok && ConversationModel != null
                    && !LocalLLMClient.Paused;
                if (!string.IsNullOrEmpty(msg))
                    Debug.Log("[ChatManager] 本地聊天健康检查: " + msg);
            }, LocalLLMClient.ChatModelName);

            if (chatReady) break;
            // 避免服务不可用时忙等；下一轮允许服务在后台完成启动。
            yield return new WaitForSecondsRealtime(checkedNow ? 1f : 0.25f);
        }

        if (!chatReady)
        {
            _lastError = string.IsNullOrEmpty(healthDetail) ? "本地模型不可用" : healthDetail;
            SetRequestStatus("本地模型不可用", RequestStage.Error);
            OnRequestError?.Invoke(DescribeLocalModelFailure(healthDetail));
            yield break;
        }

        SetRequestStatus("本地灵识判断中…", RequestStage.LocalGenerating);
        string localToolContext = null;

        // 本地模型不直接接收 65 个 Function Calling schema。
        // 先用轻量模型分类，再按意图注入小型术式目录，减少上下文和误调用。
        if (ToolAccessGranted && mayPlan && toolInvoker != null && ConversationModel != null
            && ConversationModel.CanProcess)
        {
            LocalLLMAgentService.IntentResult intent = new LocalLLMAgentService.IntentResult
            {
                intent = "chat", success = false
            };
            bool intentDone = false;
            ConversationModel.ClassifyIntent(userMessage, result =>
            {
                intent = result;
                intentDone = true;
            });

            float intentDeadline = Time.time + 10f;
            while (!intentDone && Time.time < intentDeadline)
                yield return null;

            string intentName = intent.success ? intent.intent : "";
            // 确定性身体意图覆盖（L4 BodyIntent）：3B 分类器对祈使式动作请求可能
            // 误判为 knowledge/chat；用户用强祈使语气明确要求身体动作时不依赖概率，
            // 后续技能选择仍由白名单、参数加固与认证准入三道校验兜底。
            if (intentName != "body" && LocalToolRouter.IsExplicitBodyRequest(userMessage))
            {
                intentName = "body";
                Debug.Log("[ChatManager] 🎯 确定性身体意图：用户明确要求身体动作");
            }
            if (LocalToolRouter.ShouldAttempt(intentName, userMessage))
            {
                string[] allowedTools = LocalToolRouter.GetAllowedTools(intentName);
                string catalog = LocalToolRouter.BuildCompactCatalog(toolInvoker.GetToolsJson(allowedTools));
                LocalToolPlan plan = new LocalToolPlan { Success = false, Error = "本地术式规划超时" };
                bool planDone = false;
                float plannerStartedAt = Time.realtimeSinceStartup;

                ConversationModel.PlanLocalTool(userMessage, catalog, result =>
                {
                    plan = result;
                    planDone = true;
                });

                float planDeadline = Time.time + 35f;
                while (!planDone && Time.time < planDeadline)
                    yield return null;

                QualityTelemetry.RecordChat(
                    "local", LocalRoleplayPromptBuilder.TelemetryModelName(LocalLLMClient.ModelName),
                    planDone && plan.Success, planDone && plan.ShouldExecute,
                    Mathf.RoundToInt((Time.realtimeSinceStartup - plannerStartedAt) * 1000f),
                    planDone && plan.ShouldExecute ? "local_tool_plan" : "local_tool_none",
                    0, planDone && plan.ShouldExecute, _activeRequestCaseId);

                if (planDone && plan.Success && plan.ShouldExecute)
                {
                    if (!LocalToolRouter.IsAllowed(plan.ToolName, intentName))
                    {
                        // 意图分类属于概率判断；对已匹配到明确关键词的请求，允许用
                        // 确定性计划修正一次，而不是静默退回普通聊天。
                        if (LocalToolRouter.TryBuildKeywordPlan(intentName, userMessage, out LocalToolPlan repairedPlan)
                            && LocalToolRouter.IsAllowed(repairedPlan.ToolName, intentName))
                        {
                            plan = repairedPlan;
                            Debug.LogWarning($"[ChatManager] 🔄 本地术式白名单修正: {plan.ToolName}");
                        }
                        else
                        {
                            localToolContext = "❌ 本地安全路由拒绝了术式：「"
                                + plan.ToolName + "」。请换一种明确说法，或检查工具是否已安装。";
                            Debug.LogWarning($"[ChatManager] 🛡️ 本地术式不在白名单: {plan.ToolName}");
                        }
                    }

                    if (localToolContext == null)
                    {
                        string hardenedArgs;
                        string hardeningError;
                        if (!LocalToolRouter.TryHardenPlanArguments(plan.ToolName, userMessage,
                            plan.ArgumentsJson, out hardenedArgs, out hardeningError))
                        {
                            if (LocalToolRouter.TryBuildKeywordPlan(intentName, userMessage, out LocalToolPlan repairedPlan)
                                && LocalToolRouter.IsAllowed(repairedPlan.ToolName, intentName)
                                && LocalToolRouter.TryHardenPlanArguments(repairedPlan.ToolName, userMessage,
                                    repairedPlan.ArgumentsJson, out hardenedArgs, out hardeningError))
                            {
                                plan = repairedPlan;
                                Debug.LogWarning($"[ChatManager] 🔄 本地术式参数修正: {plan.ToolName}");
                            }
                            else
                            {
                                localToolContext = "❌ 本地术式参数保护已拦截：" + hardeningError
                                    + "。请提供明确路径或参数后重试。";
                                Debug.LogWarning("[ChatManager] 🛡️ 本地术式参数保护: " + hardeningError);
                            }
                        }

                        if (localToolContext == null)
                        {
                            plan.ArgumentsJson = hardenedArgs;
                            string localToolResult = null;
                            yield return StartCoroutine(ExecuteLocalPlannedToolCoroutine(plan,
                                result => localToolResult = result));
                            localToolResult = localToolResult ?? "❌ 本地术式没有返回结果";
                            localToolContext = "术式：「" + plan.ToolName + "」\n"
                                + FormatToolContext(plan.ToolName, localToolResult);
                        }
                    }
                }
                else if (planDone && !plan.Success)
                {
                    Debug.LogWarning($"[ChatManager] 本地术式规划未采用: {plan.Error}");
                }
            }
        }

        SetRequestStatus(localToolContext == null ? "本地模型生成中…" : "整理术式结果…", RequestStage.LocalGenerating);
        bool handled = false;
        yield return StartCoroutine(OfflineFallbackCoroutine(
            ok => handled = ok, "ollama_mode", localToolContext));
        if (!handled)
        {
            _lastError = "本地模型生成失败";
            SetRequestStatus("生成失败，请重试", RequestStage.Error);
            OnRequestError?.Invoke("⚠ 本地模型这次没有完成生成。请稍后重试；若持续失败，请在设置 → 模型中点击“检查连接”。");
        }
    }

    // Never ask a model to decide whose name to save. Use the same per-turn
    // permission, whitelist, confirmation and invoker as other local tools.
    private IEnumerator ChangeMeetingAddress(string text, string newName)
    {
        int generation = _requestGeneration;
        int epoch = CharacterPackLoader.Shared.CharacterEpoch;
        var owner = new LocalRoleplayPromptBuilder.MeetingTurn(() =>
            generation == _requestGeneration && !_abortRequested && ToolAccessGranted);
        string tool = newName == null ? "remove_preference" : "set_preference";
        var args = new JObject { ["key"] = "call_me" };
        if (newName != null) { args["value"] = newName; args["source"] = "user"; }
        _sawPrivateToolData = true;
        string result = null;
        if (IsTestMode && owner.Pending() && ConversationMemory?.ArrivalMeetingReady == true &&
            LocalToolRouter.IsAllowed(tool, "operation") &&
            LocalToolRouter.TryHardenPlanArguments(tool, text, args.ToString(), out string hardened, out _))
        {
            var plan = new LocalToolPlan { Success = true, ShouldExecute = true, ToolName = tool, ArgumentsJson = hardened };
            yield return StartCoroutine(ExecuteLocalPlannedToolCoroutine(plan, value => result = value, owner));
        }

        if (_abortRequested || generation != _requestGeneration || epoch != CharacterPackLoader.Shared.CharacterEpoch)
            yield break;
        bool applied = result != null && result.StartsWith("✅", StringComparison.Ordinal) &&
            LocalLLMClient.AllowArrivalEndpoint() && ConversationMemory?.ArrivalMeetingReady == true &&
            ConversationPreferences != null && ConversationPreferences.GetPreference("call_me") == newName;
        // Do not echo the value into a log, shared transcript or another history.
        string reply = !applied ? "这次没有确认更改称呼。" :
            newName == null ? "好，之后就不用原来的称呼了。初见记录仍在。" : "好，往后就叫你「" + newName + "」。";
        _fullReplyText = reply;
        PublishFinalReply(reply, reply);
    }

    private void PublishDeterministicBodyReply(string reply)
    {
        string display = CleanDisplayText(reply);
        _history.Add(new Entry { role = "assistant", content = reply });
        TrimHistory();
        _fullReplyText = display;
        PublishFinalReply(display, reply);
        Debug.Log("[ChatManager] 确定性身体请求回执已发布");
    }

    private static string DescribeLocalModelFailure(string detail)
    {
        string model = LocalLLMClient.ChatModelName;
        if (!string.IsNullOrEmpty(detail) && detail.IndexOf("未找到", StringComparison.OrdinalIgnoreCase) >= 0)
            return $"⚠ 聊天模型“{model}”尚未安装。请在命令行运行：ollama pull {model}，完成后到设置 → 模型点击“检查连接”。";
        return $"⚠ 本地 Ollama 服务未启动或暂不可达。请启动 Ollama 后，在设置 → 模型点击“检查连接”。{(string.IsNullOrEmpty(detail) ? "" : " 原因：" + detail)}";
    }

    /// <summary>
    /// 执行本地模型提出的单个工具计划。危险工具复用云端同一套确认机制。
    /// </summary>
    private IEnumerator ExecuteLocalPlannedToolCoroutine(LocalToolPlan plan, System.Action<string> onResult,
        LocalRoleplayPromptBuilder.MeetingTurn addressOwner = null)
    {
        if (addressOwner == null && LocalLLMClient.IsolatedArrival &&
            (plan.ToolName == "set_preference" || plan.ToolName == "remove_preference"))
        {
            // Model guesses cannot initiate an address edit, even when the
            // planner supplies the correct key. Other preferences are unchanged.
            string key = null;
            try
            {
                JToken value = JObject.Parse(plan.ArgumentsJson ?? "")["key"];
                if (value?.Type == JTokenType.String) key = (string)value;
            }
            catch (Newtonsoft.Json.JsonException) { }
            if (string.IsNullOrWhiteSpace(key) || key.Trim() == "call_me")
            {
                onResult?.Invoke("未更改称呼，需要明确的本人请求。");
                yield break;
            }
        }
        if (!ToolAccessGranted)
        {
            onResult?.Invoke("当前轮次仅允许文字回复。");
            yield break;
        }
        string result;
        if (toolInvoker == null || !toolInvoker.IsCoroutineTool(plan.ToolName))
        {
            result = "❌ 本地法阵未找到术式：「" + plan.ToolName + "」";
            onResult?.Invoke(result);
            yield break;
        }

        // 本地规划此前只在工具结束后写日志，标题栏会长时间停在“本地灵识判断中”。
        // 与云端工具回环共用同一用户可读状态，避免把内部 tool id 暴露给用户。
        SetRequestStatus("正在" + GetToolDisplayName(plan.ToolName) + "…", RequestStage.RunningTool);
        OnToolCalled?.Invoke(plan.ToolName);

        string approvalId = null;
        if (ToolRegistry.IsDangerous(plan.ToolName))
        {
            bool confirmed = false;
            string desc = ToolRegistry.GetDangerDescription(plan.ToolName);
            string confirmation = $"⚠️ 本地模型欲施「{plan.ToolName}」——{desc}。\n点一下本座 = 允许，按 ESC = 拒绝。";
            if (addressOwner != null)
            {
                string proposed = (string)JObject.Parse(plan.ArgumentsJson)["value"];
                confirmation = proposed != null ? $"允许当前角色以后叫你「{proposed}」吗？" :
                    "允许当前角色停用这个称呼吗？初见记录会保留。";
            }
            yield return StartCoroutine(WaitForDangerousToolConfirmation(
                plan.ToolName, plan.ArgumentsJson, confirmation, ok => confirmed = ok, id => approvalId = id));

            if (!confirmed)
            {
                result = "❌ 用户拒绝了此操作";
                Debug.Log($"[ChatManager] 🚫 用户拒绝本地术式: {plan.ToolName}");
                if (addressOwner == null)
                {
                    OnToolResult?.Invoke(plan.ToolName, result);
                    RecordMemoryForTool(plan.ToolName, plan.ArgumentsJson, result);
                }
                onResult?.Invoke(result);
                yield break;
            }

        }

        if (_abortRequested || !ToolAccessGranted || (addressOwner != null && !addressOwner.Pending())) yield break;
        yield return StartCoroutine(toolInvoker.ExecuteForTurn(plan.ToolName, plan.ArgumentsJson, approvalId));
        if (_abortRequested) yield break;
        result = toolInvoker.GetCoroutineResult() ?? "❌ 本地术式没有返回结果";
        if (addressOwner == null) ReportToolResult(plan.ToolName, plan.ArgumentsJson, result);
        onResult?.Invoke(result);
    }

    /// <summary>将内部工具标识转换为聊天状态栏的用户可读动作。</summary>
    public static string GetToolDisplayName(string toolName)
    {
        switch (toolName)
        {
            case "search_files":
            case "search_file": return "搜索文件";
            case "search":
            case "search_web": return "搜索网页";
            case "open_folder": return "打开文件夹";
            case "open_app": return "打开应用";
            case "open_url": return "打开链接";
            case "file_open": return "打开文件";
            case "list_files": return "查看文件列表";
            case "openclaw_task": return "执行复杂任务";
            default: return "执行「" + (string.IsNullOrEmpty(toolName) ? "本地工具" : toolName) + "」";
        }
    }

    protected void Update()
    {
        // ——— 请求看门狗：如果 _isWaiting 超过总超时时间，强制释放 ———
        if (_isWaiting && _requestStartTime > 0f && Time.time - _requestStartTime > REQUEST_TIMEOUT)
        {
            Debug.LogWarning($"[ChatManager] ⏰ 请求总超时 ({REQUEST_TIMEOUT}s)，强制释放 _isWaiting");
            string errMsg = $"⏰ 术式施放过久（>{REQUEST_TIMEOUT}秒），本座已收阵。请检查网络或 API 状态";
            _lastError = errMsg;
            SetRequestStatus("请求失败", RequestStage.Error);
            OnRequestError?.Invoke(errMsg);
            // ★ 设置中止标志，通知正在执行协程工具的 DoToolLoop 立即退出
            _abortRequested = true;
            _isWaiting = false;
            _requestStartTime = 0f;
            // ★ 代际递增 + 强制停止在途协程：彻底终结旧请求，防其恢复后继续写共享状态
            _requestGeneration++;
            if (_activeRequestCoroutine != null)
            {
                StopCoroutine(_activeRequestCoroutine);
                _activeRequestCoroutine = null;
            }
            _onUpdate?.Invoke();
            // 继续处理队列中的消息
            if (_messageQueue.Count > 0)
            {
                var next = _messageQueue.Dequeue();
                SendMessageInternal(next.text, next.onUpdate, next.caseId, next.explicitTurn);
            }
            return;
        }

        if (!_isSentenceAnimating || _sentenceList.Count == 0) return;

        _sentenceTimer += Time.deltaTime;
        if (_sentenceTimer >= sentenceInterval)
        {
            _sentenceTimer = 0f;
            _sentenceIdx++;

            if (_sentenceIdx < _sentenceList.Count)
            {
                string sentence = _sentenceList[_sentenceIdx];
                CurrentSentence = sentence;
                OnSentenceChanged?.Invoke(sentence, _sentenceIdx, _sentenceList.Count);
            }
            else
            {
                // 全部播完 — 保持最后一句不变，不替换为全文
                _isSentenceAnimating = false;
            }
        }
    }

    private List<string> SplitSentences(string text)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text)) return result;
        var separators = new char[] { '。', '！', '？', '.', '!', '?', '\n' };
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (ContainsAny(separators, text[i]))
            {
                string seg = text.Substring(start, i - start + 1).Trim();
                if (!string.IsNullOrEmpty(seg)) result.Add(seg);
                start = i + 1;
            }
        }
        if (start < text.Length)
        {
            string tail = text.Substring(start).Trim();
            if (!string.IsNullOrEmpty(tail)) result.Add(tail);
        }
        return result;
    }

    private bool ContainsAny(char[] arr, char c)
    {
        for (int i = 0; i < arr.Length; i++)
            if (arr[i] == c) return true;
        return false;
    }

    // ==================================================================
    //  流式句子处理 — 边收 token 边检测句子边界
    // ==================================================================

    /// <summary>SSE 每个 delta 到达时调用</summary>
    private void ProcessStreamContent(string delta)
    {
        _streamBuf.Append(delta);
        ExtractSentencesFromBuffer();
    }

    /// <summary>流结束时刷新剩余内容</summary>
    private void FlushStreamBuffer()
    {
        if (_streamLastSplit >= _streamBuf.Length) return;
        string remaining = _streamBuf.ToString(_streamLastSplit, _streamBuf.Length - _streamLastSplit);
        if (!string.IsNullOrWhiteSpace(remaining))
            AddStreamSentence(remaining.Trim());
    }

    private static readonly char[] _sentenceSeps = new[] { '。', '！', '？', '.', '!', '?', '\n' };

    /// <summary>从积累缓冲区中提取完整句子（★ 直接用 StringBuilder 索引器，避免每 token 全量 ToString 的 O(n²)）</summary>
    private void ExtractSentencesFromBuffer()
    {
        for (int i = _streamLastSplit; i < _streamBuf.Length; i++)
        {
            if (ContainsAny(_sentenceSeps, _streamBuf[i]))
            {
                int len = i - _streamLastSplit + 1;
                string rawSentence = _streamBuf.ToString(_streamLastSplit, len).Trim();
                _streamLastSplit = i + 1;
                if (!string.IsNullOrEmpty(rawSentence))
                    AddStreamSentence(rawSentence);
            }
        }
    }

    /// <summary>将一条完整句子加入队列并触发显示</summary>
    private void AddStreamSentence(string rawSentence)
    {
        // ★ 剥离内嵌动作标记并执行（★ 只调用一次：原实现调两次导致动作双重执行）
        string cleanSentence = StripAndExecuteActions(rawSentence);
        if (string.IsNullOrWhiteSpace(cleanSentence))
            return; // 纯动作句：动作已执行完毕，不再展示裸标签/原文

        _fullReplyText += cleanSentence;

        // 更新 _lastReply（累积）
        _lastReply = _fullReplyText;

        _sentenceList.Add(cleanSentence);

        // ★ 第一句立即显示，不等 2.5s 动画
        if (_sentenceList.Count == 1)
        {
            _isSentenceAnimating = true;
            _sentenceIdx = 0;
            _sentenceTimer = 0f;
            CurrentSentence = cleanSentence;
            SentenceVersionId++;
            OnSentenceChanged?.Invoke(cleanSentence, 0, int.MaxValue); // total=未知，动画层自己处理
        }
    }

    /// <summary>收到完整回复后启动逐句队列</summary>
    private void StartSentenceQueue(string fullText)
    {
        // ★ 剥离内嵌动作/表情标记，气泡只显示纯净对话
        string cleanText = StripAndExecuteActions(fullText);
        if (string.IsNullOrEmpty(cleanText))
            cleanText = fullText;

        _fullReplyText = cleanText;
        _sentenceList = SplitSentences(cleanText);
        SentenceVersionId++; // 标记新回复

        if (_sentenceList.Count <= 1)
        {
            _isSentenceAnimating = false;
            CurrentSentence = cleanText;
            OnSentenceChanged?.Invoke(cleanText, 0, 1);
        }
        else
        {
            _isSentenceAnimating = true;
            _sentenceIdx = 0;
            _sentenceTimer = 0f;
            CurrentSentence = _sentenceList[0];
            OnSentenceChanged?.Invoke(CurrentSentence, 0, _sentenceList.Count);
        }
    }

    /// <summary>跳过逐句动画，直接显示完整文本</summary>
    public void SkipSentenceAnimation()
    {
        if (!_isSentenceAnimating) return;
        _isSentenceAnimating = false;
        CurrentSentence = _fullReplyText;
        _sentenceIdx = _sentenceList.Count;
        OnSentenceChanged?.Invoke(_fullReplyText, _sentenceList.Count, _sentenceList.Count);
    }

    // ==================================================================
    //  HTTP POST
    // ==================================================================

    private IEnumerator PostRequest(string jsonBody, System.Action<string> onResult)
    {
        yield return StartCoroutine(
            ApiClient.PostRequest(apiUrl, apiKey, jsonBody, 90,
                json => onResult(json),
                err => {
                    _lastError = err;
                    onResult(null);
                }));
    }

    /// <summary>回环核心工具：任何对话/动作收尾都可能需要，始终保留</summary>
    private static readonly string[] CoreToolSubset =
    {
        "set_expression", "stop_action",
        "get_system_info", "get_mouse_pos"
    };


    // ==================================================================
    //  云端回环：本轮工具准入（只执行本轮请求体实际提供过的工具）
    // ==================================================================

    /// <summary>
    /// 本轮请求体实际写入 tools 字段的工具名（精确匹配）。null 或空集合表示本轮
    /// 未向模型提供任何工具，此时任何 tool_call 都必须被拒绝。
    /// 由 BuildRequestBodyCore 在真正写入 tools 后赋值，保证与发送给模型的内容一致。
    /// </summary>
    private HashSet<string> _roundAdmittedToolNames;

    /// <summary>未提供该工具时的简短拒绝结果（不含参数原文）。</summary>
    public const string ToolNotAdmittedResult =
        "❌ 本轮未向模型提供该术式，调用已被拒绝。请改用本轮已提供的工具，或直接以文字作答。";

    /// <summary>从请求体 tools 字段提取工具名，用于精确匹配准入。</summary>
    public static HashSet<string> ExtractAdmittedToolNames(JArray tools)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (tools == null) return names;
        foreach (var item in tools)
        {
            string name = item?["function"]?["name"]?.ToString();
            if (!string.IsNullOrEmpty(name)) names.Add(name);
        }
        return names;
    }

    /// <summary>
    /// 本轮是否允许执行该工具调用。名称精确匹配；清单缺失或为空一律拒绝。
    /// 本判定只依赖本轮实际发送的 tools，不代替 LocalToolRouter 的意图白名单。
    /// </summary>
    public static bool IsToolAdmittedThisRound(HashSet<string> admittedToolNames, string toolName)
    {
        if (string.IsNullOrEmpty(toolName)) return false;
        if (admittedToolNames == null || admittedToolNames.Count == 0) return false;
        return admittedToolNames.Contains(toolName);
    }

    /// <summary>
    /// 云端回环的单次调用准入门禁。
    /// 返回 true：调用方可继续走「状态 → OnToolCalled → 危险工具审批 → 执行」。
    /// 返回 false：已把简短错误结果按原 tool_call_id 写入历史，调用方必须立即
    /// continue——不得产生“正在执行”的状态或事件，也不得发起审批或执行。
    /// </summary>
    public static bool TryAdmitToolCallForRound(HashSet<string> admittedToolNames,
        string toolName, string callId, List<Entry> history, out string rejection)
    {
        if (IsToolAdmittedThisRound(admittedToolNames, toolName))
        {
            rejection = null;
            return true;
        }

        rejection = ToolNotAdmittedResult;
        if (history != null)
        {
            history.Add(new Entry
            {
                role = "tool",
                content = rejection,
                tool_call_id = callId ?? "",
                name = toolName ?? ""
            });
        }
        return false;
    }

    // ==================================================================
    //  响应解析
    // ==================================================================

    /// <summary>提取 tool_calls JSON 块</summary>
    private string ExtractToolCalls(string json)
    {
        try
        {
            var root = JObject.Parse(json);
            var choices = root["choices"] as JArray;
            if (choices == null || choices.Count == 0) return "[]";
            var delta = choices[0]["delta"];
            var calls = delta?["tool_calls"] as JArray;
            if (calls == null || calls.Count == 0) return "[]";
            return calls.ToString(Newtonsoft.Json.Formatting.None);
        }
        catch
        {
            return "[]";
        }
    }

    private struct ToolCallInfo
    {
        public string id;
        public string name;
        public string arguments;
    }

    private List<ToolCallInfo> ParseToolCalls(string callsJson)
    {
        var list = new List<ToolCallInfo>();
        try
        {
            JArray arr = JArray.Parse(callsJson);
            foreach (var item in arr)
            {
                var tc = new ToolCallInfo
                {
                    id = item["id"]?.ToString() ?? "",
                    name = item["function"]?["name"]?.ToString() ?? "",
                    arguments = item["function"]?["arguments"]?.ToString() ?? ""
                };
                list.Add(tc);
            }
        }
        catch (Exception ex)
        {
            Debug.LogError($"[ChatManager] ⚠ ParseToolCalls 失败: {ex.Message}");
        }
        return list;
    }

    // ==================================================================
    //  🔄 功能2：离线回退协程
    // ==================================================================

    /// <summary>
    /// 当 DeepSeek API 不可用时，用本地模型生成回复
    /// </summary>
    private IEnumerator OfflineFallbackCoroutine(
        Action<bool> onHandled,
        string telemetryReason,
        string toolResultContext = null)
    {
        float localStartedAt = Time.realtimeSinceStartup;
        if (ConversationModel == null || !ConversationModel.CanProcessChat)
        {
            QualityTelemetry.RecordChat(
                "local", LocalRoleplayPromptBuilder.TelemetryModelName(LocalLLMClient.ChatModelName), false, false,
                Mathf.RoundToInt((Time.realtimeSinceStartup - localStartedAt) * 1000f),
                "not_ready", 0, false, _activeRequestCaseId);
            onHandled?.Invoke(false);
            yield break;
        }

        // 获取角色设定（仅性格人设，不包含工具定义）
        string characterDesc = _systemPromptTemplate;
        if (characterDesc.Length > 200)
            characterDesc = characterDesc.Substring(0, 200) + "…";

        // The current user turn is sent separately. Only accepted turns under
        // the same meeting, address, model and character epoch can supply history.
        int generation = _requestGeneration;
        var meeting = LocalLLMClient.IsolatedArrival
            ? new LocalRoleplayPromptBuilder.MeetingTurn(() => !_abortRequested && generation == _requestGeneration)
            : null;
        int current = -1;
        string userMessage = "";
        for (int i = _history.Count - 1; i >= 0; i--)
        {
            if (_history[i].role == "user")
            {
                userMessage = _history[i].content;
                current = i;
                break;
            }
        }
        if (string.IsNullOrEmpty(userMessage))
        {
            onHandled?.Invoke(false);
            yield break;
        }

        // Preserve complete, authenticated local pairs without replaying a tool
        // result, a cloud fallback, an ambient remark or the current message twice.
        var entry = _history[current];
        R32Talk.Turn companion = R32Talk.Local && meeting == null && _explicitToolTurn &&
            telemetryReason == "ollama_mode" && string.IsNullOrEmpty(toolResultContext) && !_sawPrivateToolData
            ? new R32Talk.Turn(() => !_abortRequested && _requestGeneration == generation &&
                current < _history.Count && ReferenceEquals(_history[current], entry))
            : null;
        var recentEntries = new List<string>();
        int first = Math.Max(0, current - 6);
        if (ServiceAuthority != null && !R32Talk.IsCompanionEndpoint(LocalLLMClient.BaseUrl))
            first = Math.Max(first, CloudHistoryStart());
        for (int i = current - 1; companion == null && i >= first; i--)
        {
            var e = _history[i];
            if (meeting != null && e.meeting?.Current() != true) break;
            if (e.role == "user" || e.role == "assistant")
                recentEntries.Add($"{e.role}: {e.content}");
        }
        recentEntries.Reverse();
        string recentHistory = string.Join("\n", recentEntries);

        bool fallbackSuccess = false;
        string fallbackReply = "";
        string deterministicReply = "";

        // 时间/天气属于实时事实，不交给本地小模型猜测；有明确数据时直接回答，
        // 没有天气数据时也明确返回“未知”，避免生成看似合理的伪事实。
        bool recalled = meeting != null && meeting.TryRecall(userMessage, out deterministicReply);
        if (recalled || (companion != null
            ? LocalContextAnswer.TryPresentQuestion(userMessage, out deterministicReply)
            : LocalContextAnswer.TryBuild(userMessage, out deterministicReply)))
        {
            fallbackSuccess = true;
            fallbackReply = deterministicReply;
        }

        // 非实时事实才交给本地模型生成（通过队列，不阻塞太久）
        bool gotResult = fallbackSuccess;
        if (!fallbackSuccess)
        {
            // 本地聊天质量优先：允许 qwen3:8b 用更长时间完成完整回复，不再用动作模型的低延迟上限截断。
            float timeout = 75f;
            float startTime = Time.time;
            Action<bool, string> received = (ok, reply) =>
            {
                gotResult = true;
                fallbackSuccess = ok;
                fallbackReply = reply;
            };
            if (companion != null)
                ConversationModel.CompanionReply(companion,
                    () => companion.Build(_history, current, ConversationMemory, ConversationPreferences,
                        UsesContext(FxServicePolicies.Section.LocalMemory),
                        UsesContext(FxServicePolicies.Section.LocalAddress)), received);
            else
                ConversationModel.GenerateFallbackReply(characterDesc, recentHistory,
                    userMessage, received, toolResultContext, meeting, ConversationMemory, ConversationPreferences,
                    UsesContext(FxServicePolicies.Section.LocalMemory),
                    UsesContext(FxServicePolicies.Section.LocalAddress));

            // 等待结果或超时
            while (!gotResult)
            {
                if (Time.time - startTime > timeout)
                {
                    Debug.LogWarning("[ChatManager] ⏰ 离线回退超时");
                    break;
                }
                yield return new WaitForSeconds(0.1f);
            }
        }

        if (_abortRequested || generation != _requestGeneration) yield break;
        if (meeting != null && !meeting.Current()) fallbackSuccess = false;
        if (companion != null && !companion.Current()) fallbackSuccess = false;
        if (!fallbackSuccess || string.IsNullOrEmpty(fallbackReply))
        {
            QualityTelemetry.RecordChat(
                "local", LocalRoleplayPromptBuilder.TelemetryModelName(LocalLLMClient.ChatModelName), false, false,
                Mathf.RoundToInt((Time.realtimeSinceStartup - localStartedAt) * 1000f),
                "local_generation_failed", 0, false, _activeRequestCaseId);
            Debug.LogWarning("[ChatManager] 离线回退未能生成有效回复");
            onHandled?.Invoke(false);
            yield break;
        }

        // 成功：先做零 Token 人设护栏，再加入历史和遥测，保证 UI/复核看到的是最终文本
        if (companion == null)
            fallbackReply = LocalReplyPostProcessor.Process(fallbackReply, userMessage);
        else
            entry.r32 = companion.Owner;
        if (meeting != null) _history[current].meeting = meeting;
        // A cloud error may have fallen back to local memory. Never replay that
        // answer or the associated user turn when the cloud becomes available.
        entry.localOnly = true;
        _history.Add(new Entry { role = "assistant", meeting = meeting, r32 = companion?.Owner, localOnly = true,
            content = _sawPrivateToolData ? "已回答授权读取的内容。" : fallbackReply });
        // Deliver the visible answer but prevent ordinary Bridge transcript persistence.
        if (meeting != null) _sawPrivateToolData = true;
        // ★ 清洗后再赋值，避免 markdown/表情标记泄漏到 UI
        _lastReply = CleanDisplayText(fallbackReply);
        _fullReplyText = _lastReply;

        // 触发显示（使用流式路径的显示机制）
        PublishFinalReply(_lastReply, fallbackReply);
        if (companion != null)
        {
            R32Talk.ReviewVisible(_lastReply);
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            // SpeakText has already started through the active renderer. A label
            // can colour that utterance, never queue an independent performance.
            var preset = R32Talk.ReplyPreset(companion.Owner.SafeExpression);
            if (preset != null && companion.Current())
            {
                var actor = ConversationRenderer;
                if (actor != null && actor.IsUsing3D && actor.model3DRenderer != null)
                    actor.model3DRenderer.BeginR32Reply(preset);
            }
#endif
        }

        // 记录记忆
        RecordConversationMemory(fallbackReply);

        QualityTelemetry.RecordChat(
            "local", LocalRoleplayPromptBuilder.TelemetryModelName(LocalLLMClient.ChatModelName), true, true,
            Mathf.RoundToInt((Time.realtimeSinceStartup - localStartedAt) * 1000f),
            recalled ? "local_meeting_record" : telemetryReason ?? "local_reply",
            fallbackReply.Length, false, _activeRequestCaseId);

        Debug.Log($"[ChatManager] 🔄 离线回退成功（{fallbackReply.Length} 字）");
        onHandled?.Invoke(true);
    }

    // ==================================================================
    //  对话记忆记录 & 摘要
    // ==================================================================

    private int _conversationSinceSummary = 0;
    private const int SUMMARY_INTERVAL = 15; // 每 15 次对话更新摘要

    /// <summary>从 tool 参数 JSON 中提取 query/keyword 字段</summary>
    private static string ExtractSearchKeyword(string args)
    {
        if (string.IsNullOrEmpty(args)) return "未知";
        try
        {
            var obj = JObject.Parse(args);
            string q = obj["query"]?.ToString() ?? obj["keyword"]?.ToString() ?? "";
            return string.IsNullOrEmpty(q) ? "未知" : q;
        }
        catch
        {
            return "未知";
        }
    }

    // ==================================================================
    //  颜文字兜底：模型未守规输出颜文字时，翻译为表情动作并从文本移除
    //  （Live2D 脸部表情 + 像素画表情帧，正是用户想要的接收表情信息后的表现）
    // ==================================================================

    /// <summary>常见颜文字 → 表情名（顺序敏感：love 的 ♡ 需先于 happy 的 (´▽｀)）</summary>
    private static readonly (string[] patterns, string emote)[] KAOMOJI_MAP = new (string[], string)[]
    {
        (new[] { "♡", "♥", "❤", "(´▽｀)♡" }, "love"),
        (new[] { "(T_T)", "(T-T)", "(;_;)", "(;﹏;)", "QAQ", "ToT", "TAT" }, "sad"),
        (new[] { "(T﹏T)", "(´;ω;`)", "(;ω;)" }, "tear"),
        (new[] { "(^▽^)", "(^_^)", "(^-^)", "(≧▽≦)", "(*^▽^*)", "(＾▽＾)", "(≧ω≦)", "(◕‿◕)" }, "happy"),
        (new[] { "(╬▔皿▔)", "(>_<)", "(｀⌒´)", "(╬￣皿￣)", "(σ-`д´σ)" }, "angry"),
        (new[] { "(⊙o⊙)", "(o_O)", "(°Д°)", "(°口°)" }, "surprise"),
        (new[] { "(・_・?)", "(?_?)" }, "confused"),
        (new[] { "(´-ω-`)", "(￣o￣)", "(´～｀)" }, "sleepy"),
        (new[] { "(⁄ ⁄•⁄ω⁄•⁄ ⁄)", "(//▽//)", "(〃∀〃)" }, "blush"),
    };


    // ==================================================================
    //  工具
    // ==================================================================

    /// <summary>裁剪旧历史：双重策略（条数上限 + 字符预算），被裁部分走本地摘要</summary>
    private void TrimHistory()
    {
        // ── 策略 1：条数上限（保留最近 N 条，防止 token 无限增长）──
        if (_history.Count > MAX_HISTORY_ENTRIES)
        {
            int removeCount = _history.Count - MAX_HISTORY_ENTRIES;
            _history.RemoveRange(0, removeCount);
            Debug.Log($"[ChatManager] ✂️ 历史已达上限({MAX_HISTORY_ENTRIES})，裁剪了 {removeCount} 条旧消息");
        }

        // ── 策略 2：字符预算（超出 HISTORY_CHAR_BUDGET 时裁掉最旧的并摘要）──
        // 遍历统计累计字符数；超过预算时，将「之前的所有完整轮次」裁掉。
        // 安全边界：裁剪点对齐到最近一个 user 消息（保留区从 user 开始），
        // 避免切断 assistant tool_calls ↔ tool 结果配对导致 API 400。
        int totalChars = 0;
        int cutEnd = 0; // 安全裁剪终点（此索引之前全部移除），0 = 不裁
        for (int i = 0; i < _history.Count; i++)
        {
            var e = _history[i];
            totalChars += (e.content?.Length ?? 0) + (e.toolCallsJson?.Length ?? 0);
            if (totalChars > HISTORY_CHAR_BUDGET)
            {
                cutEnd = i;
                break;
            }
        }

        if (cutEnd > 1)
        {
            // 向前对齐到最近的 user 消息：保留区从 user 开始，其之前的 tool 链完整留在被裁部分
            int safe = cutEnd;
            while (safe > 0 && _history[safe - 1].role != "user") safe--;
            // 极端情况（裁剪点附近全是工具链、没有 user）：对齐到最近 assistant 之后
            if (safe == 0)
            {
                safe = cutEnd;
                while (safe > 0 && _history[safe - 1].role != "assistant") safe--;
            }
            cutEnd = safe;

            if (cutEnd > 1)
            {
                // 收集被裁的用户消息做摘要（只取 user，避免重复/过长）
                var trimmedTexts = new List<string>();
                for (int i = 0; i < cutEnd; i++)
                {
                    if (_history[i].role == "user")
                        trimmedTexts.Add(_history[i].content ?? "");
                }

                _history.RemoveRange(0, cutEnd);
                Debug.Log($"[ChatManager] ✂️ 历史超字符预算({HISTORY_CHAR_BUDGET})，裁剪 {cutEnd} 条旧消息");

                // 异步本地摘要（免费 Ollama），更新缓存；失败则回退为简单截断
                if (!LocalLLMClient.IsolatedArrival &&
                    (ServiceAuthority == null || R32Talk.IsCompanionEndpoint(LocalLLMClient.BaseUrl)))
                    SummarizeTrimmedHistory(trimmedTexts);
            }
        }
    }

    /// <summary>用本地模型（如可用）把被裁剪的旧历史压成一句摘要，失败则简单截断</summary>
    private void SummarizeTrimmedHistory(List<string> trimmedTexts)
    {
        if (trimmedTexts == null || trimmedTexts.Count == 0) return;

        // 只取最近几条，控制摘要输入体积
        int take = Math.Min(trimmedTexts.Count, 8);
        var recent = trimmedTexts.GetRange(trimmedTexts.Count - take, take);
        string text = string.Join(" | ", recent);
        if (text.Length > 600) text = text.Substring(text.Length - 600);

        if (ConversationModel != null && ConversationModel.CanProcess)
        {
            var owner = CompanionOwnership.Capture();
            int history = _historyRevision;
            int ticket = ++_summaryTicket;
            ConversationModel.SummarizeConversation(text, (ok, summary) =>
            {
                if (this == null || history != _historyRevision || ticket != _summaryTicket || !owner.Current) return;
                if (ok && !string.IsNullOrEmpty(summary))
                {
                    _historySummary = summary;
                }
            });
        }
        else
        {
            // 回退：简单截断
            _historySummary = text.Length > 80 ? text.Substring(0, 80) + "…" : text;
        }
    }

    /// <summary>清空对话历史</summary>
    public void ClearHistory()
    {
        if (LocalLLMClient.IsolatedArrival) CancelCurrentRequest();
        _history.Clear();
        _historyRevision++;
        _conversationSinceSummary = 0;
        _lastConversationTopic = "";
        _historySummary = "";
        _cachedKnowledgeContext = "";
        _lastReply = "";
        _lastError = "";
    }
}
