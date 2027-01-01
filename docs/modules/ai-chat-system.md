# AI 对话系统 — ChatManager 与 Token 优化

## R51 日用会话边界

在整机装入 `services.authority51` 后，`ProductComposition` 将同一策略交给会话与后台服务。本地记忆和称呼段同时要求已核验的本机陪伴端点及上下文策略许可。构造云端历史时，在本地专用、相识或 R32 私有条目处截断。后台关闭云端反思，轮询消息只作通知。只有被接受的本机快捷键可请求跨客户端中断。这些检查不代表所有第三方通信或独立宿主已经审计。

用 `FxServiceAuthority51Tests` 检查策略组合，回归时用隔离数据和虚构条目，不把正文写入装配报告。

## 2026-12-31 · R36 组件装配

ChatManager 通过装配输入取得当前角色的渲染器、气泡、记忆、偏好、动作、本机模型等服务。chat.context 提供原上下文规则，chat.minimal 可关闭扩展段。bridge.transport 在原授权条件下选用连接实现。独立聊天宿主仍有原兼容入口。 组件入口和验证步骤见[整机装配说明](component-runtime.md)。

## 2026-12-21 日用版的本地模型

默认沿用 Ollama 兼容接口，动作分类使用 `qwen2.5:3b`，对话使用 `qwen3:8b`。模型列表可用只说明已经安装。测试回复需通过实际会话请求，并单独记录首次加载和再次请求的时间。

当设备的 GPU 初始化不可用时，日用账户可选用 `ollama-cpu.flag`。仅原始回环地址的请求改走 Ollama 原生 `/api/chat`，设置零 GPU 层、六个 CPU 线程，保留上下文及生成上限。此模式只接受完成的助手消息。尚无设置的账户在此模式下默认共用小模型，已有模型设置和显式环境变量优先。移除标记并重启可回到兼容接口。无需修改全机 Ollama 配置。

> **点击轻回应集成复验（2026-11-08，审核分支）**：普通点击改为本地低优短句，不创建聊天请求；保留显式装配、缺依赖停用及审批优先。独立工程 EditMode 386 项（382 通过 / 0 失败 / 4 跳过）、Player 构建与专用动态点击/冷却/动作锁/退出验收通过，生产数据零污染；真人观感未验证，尚未推进 main，见 [适配验收](../evidence/click-light-response-integration-20261108.md)。

> **启动装配更新（2026-11-08）**：产品由 `ProductComposition.AttachFeatures()` 在创建 ChatManager 前显式调用 `AttachChatServices()`，提供 ActivityTracker、PetConfig、PetMemory、PersonalityManager、KnowledgeBaseManager、LocalLLMAgentService；`ChatManager.Awake()` 不再触发整组服务创建，只绑定已有活动追踪器并加载提示。独立聊天宿主须在激活组件前显式装配；已有单例/本地子对象的复用策略未改，不改变对话请求和记忆算法。工具注入仍保留调用者显式指定的 toolInvoker。当前混合工作区 Quick、EditMode（457 总数 / 453 通过 / 0 失败 / 4 跳过）、临时 Player 构建及隔离启动冒烟通过；未发送真实聊天，也不代表独立提交树通过，见 [装配所有权与验证边界](../evidence/chat-service-ownership-20261107.md)。

> **文档作用**: 本模块文档描述桌宠「AI 对话」子系统的**代码真相**——ChatManager 对话循环、ApiClient 流式请求、LocalLLMAgentService 本地离线能力、言出法随标记，以及 2026-08-07 的 Token 消耗优化（T1-T8）完整历史。改对话/意图过滤/上下文注入/Token 开销相关代码前必读。
> **基本架构**: 用户输入 → `ChatManager`（本地优先 / 10 轮云端回环 / 意图过滤 / 看门狗）；云端路径使用 `ApiClient`（DeepSeek SSE + Function Calling）→ `ToolEngine/` 插件调度；本地路径使用 `LocalToolRouter`（轻量模型 JSON 规划 + 白名单 + 同一 ToolEngine 执行）→ `LocalLLMAgentService` / `qwen3:8b` 生成最终回复。动作/分类/摘要/工具规划使用轻量 `qwen2.5:3b`，聊天单独使用质量优先的 `qwen3:8b`（均可由环境变量覆盖）；云端与本地聊天都经过同一 `PetMemory` 相关性检索，本地只使用更紧凑的忆境预算；`IdleChatGenerator` + `ProactiveMessageScheduler` 驱动自动闲聊。关键文件：`Assets/Scripts/ChatManager.cs`、`ChatManager.RequestLifecycle.cs`、`ChatManager.ContextBuilder.cs`、`ChatManager.ToolLoop.cs`、`LocalToolRouter.cs`、`ApiClient.cs`、`LocalLLMAgentService.cs`、`LocalLLMClient.cs`。
> **开发历史迭代**: N31-N37 建立意图过滤与本地 LLM；N39 修复反思链路与知识库上下文注入；N40（2026-08-07）完成 T1-T8 Token 优化（缓存命中 98.6%、工具子集 55→27、SystemPrompt -41%）；2026-08-08 修复 T4 竞态、新增 `IsTestMode` 防污染；2026-08-12 P4 曾引入偏好与被动剪贴板注入，后者已于 2026-09-25 关闭；2026-08-12 P5 注入链新增任务轨迹与任务模板；2026-08-18 成本闸门接入云端直连点，新增 `PromptContextBudget` / `ToolResultBudget` / `QualityTelemetry`。
> **编写注意事项**: ①测试必须开测试模式（`D:\DesktopPetData\.test_mode`）否则污染 pet_memory/pet_personality；②`{current_time}` 等动态内容**必须放 system prompt 尾部**（放开头会摧毁 DeepSeek 缓存命中，全价 ¥1/M）；③deepseek-v4-flash 是推理模型，必须显式 `"thinking":{"type":"disabled"}` + `max_tokens:1200` 否则 `content=""`；④历史裁剪须按字符预算且向前对齐最近 user 消息，防止切断 tool_calls↔tool 配对导致 API 400；⑤Ollama model tag（如 `qwen3:8b`）只表示本地服务中已安装的 LLM，不是 Live2D 角色模型、权重文件导入或通用 provider。

---

## 一、文档作用

- **服务对象**: 开发者 + AI 编码代理。任何涉及对话主链路（`ChatManager.cs`）、意图过滤、工具子集、上下文注入、自动闲聊、Token 成本优化的改动。
- **回答的问题**:
  - 对话请求是怎么发出去的？超时/重试规则是什么？
  - 工具回环最多几轮？每轮带哪些工具定义？
  - system prompt 注入了哪些内容？顺序是什么？
  - 本地 Ollama 承担什么角色？挂了会怎样？
  - Token 为什么这么贵？T1-T8 分别做了什么？
- **关联文档**: `code-truth-architecture.md` 三章（AI 核心层真相）｜`modules/tool-engine.md`（工具调度端）｜`modules/memory-personality.md`（记忆/人格注入）｜`modules/action-agent.md`（闭环演武注入）｜`desktop-assistant-roadmap.md` Phase 5（省钱与自学习）

## 二、基本架构

### 2.1 对话主链路

```
用户输入
  → ChatManager.SendMessage (消息入队 _messageQueue，等待时不丢)
    → SendRequestCoroutine
      ├─ 本地模式 → DoOllamaOnlyReply
      │   → qwen2.5:3b 意图分类
      │   → 高置信度规则先行（剪贴板/天气/系统/PDF 等）
      │   → 普通歧义请求由 qwen2.5:3b 规划；PDF/Office/OpenClaw 多步骤请求由 qwen3:8b 规划（不可用时降级 3B）
      │   → 原始用户需求加固后再形成工具参数
      │   → 白名单筛选 + ToolConfirmManager + ToolEngine 执行
      │   → 工具结果压缩后交给 qwen3:8b 生成角色回复
      └─ 云端模式 → 意图过滤 (LocalLLMAgentService.ClassifyIntent, 异步非阻塞)
          → ApiClient 请求 DeepSeek Chat API (SSE 流式 + Function Calling)
            → 若响应含 tool_calls → DoToolLoop (最多 MAX_TOOL_ROUNDS=10 轮)
            → 工具执行结果回填历史 → 再请求
      → 逐句队列显示 (2.5s/句, SentenceVersionId 支持重播)
  → CheckReflection → DoReflection (DeepSeek 提炼) → CommitReflection (N39 接线)
```

### 2.1.1 本地模型与外部工具的信息保真保护（2026-08-25）

- 本地模型只负责意图和工具选择，不再被视为可靠的全文转述器。剪贴板、天气、系统查询、PDF/Office 等高置信度表达先由 `LocalToolRouter.TryBuildKeywordPlan` 生成计划，避免“复制到剪贴板”被误选为 `file_copy`。
- 对未被确定性规则直接处理的请求，工具规划按任务分层：普通歧义请求继续用 `LocalLLMClient.ModelName`（默认 `qwen2.5:3b`）；PDF、Office、OpenClaw、多步骤/网页操作等信息密集请求使用 `LocalLLMClient.ChatModelName`（默认 `qwen3:8b`），8B 不可用时自动降级到 3B。最终角色回复仍使用聊天模型。
- 对 `compile_latex`、Office 生成和无模板 `openclaw_task`，`TryHardenPlanArguments` 将用户原始消息写入 `description/task`，保留模型提取的标题等可选字段；需求超过 60000 字符或 PDF 编译器不在白名单时直接拦截。
- 计划仍必须经过意图白名单、工具注册、危险审批和统一 `ToolEngine`；规则层只生成计划，不绕过执行安全层。
- 2026-09-12 起，意图工具子集统一由 `LocalToolRouter` 提供，避免本地执行链与云端工具子集维护两份白名单。对“打开/搜索/列目录”等非破坏性工具，分类误差会先触发一次确定性关键词修正；参数保护仍失败时会把明确失败原因交给本地回复，不静默伪装为普通对话，也不自动升级到云端/OpenClaw。
- 2026-09-13 起，本地计划执行与云端工具回环会在工具启动前统一写入 `RequestStage.RunningTool`；`GetToolDisplayName()` 将常用工具名映射为“搜索文件”“打开文件夹”等可读状态，聊天标题栏可准确反映当前阶段，不泄露内部工具 ID。
- 2026-09-17 起，用户明确要求桌宠本人做动作会被分类为 `body` 意图；本地规划目录严格只含 `request_body_skill` 与 `stop_action`。`request_body_skill` 不再属于普通 `operation` 或跨意图安全目录，且系统提示词只列出已认证技能并禁止原始 Live2D 参数、关键帧与映射。规划失败按 L4 降级为文字，不猜测执行。
- 2026-09-18 起，身体意图增加确定性路由：`LocalToolRouter.IsExplicitBodyRequest` 用强祈使短语（摇头/笑一个/看左边等）识别明确动作请求，本地规划路径与云端首轮 `_lastIntent` 均确定性置为 `body`，不再依赖 3B 分类器（真人首测中「摇摇头给我看」曾被误判为 knowledge 并规划 `self_review`）。`TryHardenPlanArguments` 对 `request_body_skill` 只放行已认证且已暴露的 `skill_id`，缺失或未暴露时按关键词确定性修复，仍失败即终态拒绝。详见 [L4 身体意图确定性路由](../truth/l4-body-intent-deterministic-routing.md)。
- 2026-09-25 起，本地模式在 Ollama 健康检查前处理明确的身体动作请求：确定性 `body` 计划仍经技能白名单、参数校验和 `ToolCallInvoker` 执行，并把真实工具结果发布为聊天回复。因而 Ollama 离线时仍可请求已认证动作；未匹配认证技能的请求会明确拒绝。隔离 Player 已验证「歪歪头给我看」触发 m06、取消后再次完成，以及「挥挥手给我看」不启动动作。普通聊天及其他工具请求仍按原本地模型链路处理。
- 2026-09-27 起，自研技能 `acknowledge_nod`（v2 曲线通过真实窗口人工评审）开放 `LlmExposed`：「点点头/点头/同意/nod/acknowledge」等明确请求经确定性路由真实执行认证动作并发布回执，形成第一条「自然语言 → 认证身体动作」端到端闭环（隔离 Player 验证：准入/完成/姿态复位/取消/超时/行走冲突拒绝全部通过，见 [acknowledge_nod 认证文档](../truth/l3-acknowledge-nod-certification.md)）。未暴露技能（如 `screen_side_arm_raise`）仍确定性拒绝。

### 2.1.2 请求生命周期分层（2026-08-26）

- `ChatManager.RequestLifecycle.cs` 负责对外发送入口、消息排队、请求取消、请求状态通知和意图分类启动。
- `ChatManager.cs` 保留请求协程和历史裁剪；`ChatManager.RequestLifecycle.cs`、`ChatManager.ContextBuilder.cs`、`ChatManager.ToolLoop.cs` 与 `ChatManager.ReplyFinalizer.cs` 通过 `partial class ChatManager` 共享既有状态，未改变公开调用签名。
- 继续拆分时优先保持“状态字段集中、纯流程逐块迁移”的节奏；修改请求状态或代际逻辑后必须同时验证取消、超时、排队和本地/云端两条路径。

### 2.1.3 上下文构建分层（2026-08-27）

- `ChatManager.ContextBuilder.cs` 负责 `BuildSystemPrompt()` 及长期记忆、人格、偏好、知识库、Live2D 参数、动作经验、任务轨迹和模板注入；被动桌面内容不进入对话。
- `ChatManager.ToolLoop.cs` 承载 `DoToolLoop()` 主体、本地规划与云端 tool_call 共用的危险操作确认等待、工具执行、`openclaw_task` 熔断、`ToolResultBudget.Compact()` 和 tool history 写回。
- `ChatManager.ReplyFinalizer.cs` 承载最终回复发布、逐句队列触发、明确记忆写入和对话摘要；质量遥测与请求状态收尾仍由原流程负责，便于后续逐项核对。
- `ChatManager.RequestBody.cs` 承载云端请求 JSON、工具子集和最小请求回退；`ChatManager.Memory.cs` 承载工具记忆、反思、人格记录和知识库后台检索；`ChatManager.ReplyActions.cs` 承载回复清洗与内嵌动作标记。三者沿用原请求状态、协程和调用顺序。
- 请求收尾使用 `_replyPublished` 作为成功信号：失败请求保留 `RequestStage.Error`，不启动质量复核、反思、人格演化或知识库后台任务；队列启动前先清理已完成协程引用，避免新请求句柄被旧协程覆盖。
- `PromptContextBudget` 截断规则和动态时间追加到 prompt 尾部的缓存策略保持不变；2026-09-25 移除了被动活动、窗口、标签和剪贴板注入。
- 当前分层只做职责隔离，不宣称已经降低 Token；任何预算或注入顺序调整必须另行测量 usage 和回复质量。

### 2.2 可靠性参数（ChatManager 常量，代码真相）

| 参数 | 值 | 说明 |
|------|-----|------|
| `MAX_TOOL_ROUNDS` | **10** | 工具回环上限（注释"5->10: 复杂任务需多轮"） |
| `MAX_HISTORY_ENTRIES` | **60** | 历史条数上限 |
| `HISTORY_CHAR_BUDGET` | **15000** | 历史字符预算（T5，超预算裁旧 + Ollama 摘要） |
| `REQUEST_TIMEOUT` | **600s** | 看门狗（覆盖 GLM-4V 180s） |
| API 自动重试 | 最多 **3 次** | `ShouldRetry`：400/401/403 **不重试** |
| 句子间隔 | 2.5s/句 | 流式 + 逐句队列 |

### 2.3 系统 Prompt 注入链（BuildSystemPrompt 真实顺序）

1. 基础人格模板（`Resources/SystemPrompt.txt`，兜底"你是符玄…"）
2. `PetMemory.GetFormattedMemories(currentUserQuery)` 长期记忆（云端相关命中最多 3 条，忆境段最多 1400 字符；核心事实最多 3 条）
3. `PersonalityManager.FormatForPrompt()` 人格特质与关系
4. `PreferencesManager.FormatForPrompt()` 主人偏好【本座谨记】（P4.2）
5. 知识库上下文 `_cachedKnowledgeContext`（藏书阁检索缓存）
6. `InjectParameterKnowledge()` → 身体参数知识
7. `InjectClosedLoopCapability()` → 闭环演武系统说明
8. `InjectMultiActionCapability()` → 多步并行施法（T7）
9. `MotionMemoryManager.GetFormattedMemories()` 演武心经经验
10. `TaskTrajectoryManager.FormatForPrompt()` 任务轨迹【太卜手札】（P5.2，空库返回空串）
11. `TaskTemplateManager.FormatForPrompt()` 任务模板【太卜阵法图】（P5.3，含使用说明）
12. 【当前时刻】固定尾部（命中 DeepSeek 上下文缓存）

> ⚠️ 铁则：**动态内容（时间戳等）只允许出现在尾部固定段之后或 prompt 末尾**。前台进程类别仅在用户开启后供本地模式判断；窗口标题、浏览器标签和剪贴板不被动读取或注入。

### 2.4 言出法随 — 内嵌动作标记（StripAndExecuteActions）

| 格式 | 示例 | 效果 |
|------|------|------|
| `【表情:开心】` | `【表情:开心】今天天气真好` | PlayExpression |
| `【动作:伸懒腰】` | `【动作:伸懒腰】活动一下~` | ForceAction |
| `（自然描述）` | `（害羞捂脸）人家才没有` | TryMatchKnown 模糊匹配 |

### 2.5 本地 LLM 能力（LocalLLMAgentService，Ollama 分层模型 @ 127.0.0.1:11434）

| 能力 | 方法 | 作用 |
|------|------|------|
| 意图/情绪分类 | `ClassifyIntent` | 异步非阻塞，写 `_lastIntent` 供工具过滤 |
| 本地工具规划 | `PlanLocalTool` | 普通请求用 qwen2.5:3b；PDF/Office/OpenClaw 等复杂请求用 qwen3:8b，失败降级 3B；均只输出单个 JSON 计划，不直接执行工具 |
| 本地角色回复 | `GenerateFallbackReply` | qwen3:8b 结合忆境和实际工具结果生成最终回复 |
| 对话摘要 | `SummarizeConversation` | T5 旧史压缩【旧事纪要】 |
| 记忆提取 | `ExtractMemory` | 仅对明确长期信号做结构化筛选；importance/confidence/type/原话交叉闸门 |

模型路由：`LocalLLMClient.ModelName` 默认用于动作、意图分类、摘要和记忆提取（`qwen2.5:3b`），也用于普通歧义工具规划；`LocalLLMClient.ChatModelName` 默认用于最终聊天回复和 PDF/Office/OpenClaw 等信息密集工具规划（`qwen3:8b`）。8B 规划失败时回退到 3B，避免模型缺失导致工具链中断。`FU_XUAN_LOCAL_CHAT_MODEL` 可单独覆盖质量模型，`FU_XUAN_LOCAL_MODEL` 可覆盖轻量模型。

> ★ `LocalLLMClient.cs` 是**手写 JSON 构造**（非 Newtonsoft/JsonUtility），重试 2 次。

### 2.6 工具子集（N40 T4，BuildToolSubsetForRound）

- 首轮**有意图** → 意图候选子集（**27 个**）
- 首轮**无意图** → 纯对话（不发 tools）
- 回环轮 → 已用工具 ∪ 意图候选 ∪ `CoreToolSubset`（play_action/set_expression/stop_action/generate_motion/get_system_info/get_mouse_pos），只保留 `ToolRegistry.HasTool` 存在项
- 竞态防护：`_intentReady` 标志 + 3s 超时兜底全量（首轮等待分类结果，防上轮 command 意图跨消息残留污染）

### 2.6.1 云端回环工具准入（2026-10-10）

- `BuildRequestBodyCore()` 在真正把工具写入请求体 `tools` 字段后，用 `ExtractAdmittedToolNames()` 记录本轮**实际提供过**的工具名到 `_roundAdmittedToolNames`；`BuildRequestBody()` 入口先清空该字段，构建失败走最小请求体时保持为空。
- `DoToolLoop()` 在执行每个 `tool_call` 前先调用 `TryAdmitToolCallForRound()` 做准入判定，位于 `SetRequestStatus(RunningTool)`、`OnToolCalled`、危险工具审批和 `ToolCallInvoker` 执行**之前**；名称精确匹配（`StringComparer.Ordinal`）。
- 拒绝时**不**产生“正在执行”的状态或事件、**不**发起 `ToolConfirmManager` 审批、**不**执行工具，只按原 `tool_call_id` 写入一条 `role="tool"` 的简短错误结果（`ToolNotAdmittedResult`，不含参数原文），供模型退化为文字作答；随后 `continue` 处理下一个调用。
- `tools` 缺失或为空数组 → 本轮不允许任何 `tool_call`；未列入本轮 `tools` 的名称（含本轮未提供的未知名称）同样被拒绝。当前 `tools` 由 `ToolRegistry` 生成、只含已注册工具，门禁本身不额外校验注册状态。
- 已提供的工具行为不变：危险工具仍走既有用户审批，普通工具照常执行；取消、回环上限（`MAX_TOOL_ROUNDS`）和 `ToolResultBudget.Compact()` 结果写入路径均未改动。
- 该门禁只依据本轮实际发送的 `tools` 清单，**不**代替 `LocalToolRouter` 的意图白名单（本地规划路径仍由后者负责）。
- 回归覆盖：`Assets/Editor/Tests/CloudToolCallAdmissionTests.cs`（12 项），覆盖 tools 缺失/为空、仅提供只读工具却调用未提供工具、未提供危险工具不得进入审批、已提供工具照常准入、未列入本轮 tools 的未知名称一律拒绝、名称精确匹配、拒绝结果形状与「拒绝先于执行与审批」。

### 2.7 本地工具路由（2026-08-22）

本地 Ollama 的 OpenAI 兼容接口当前不依赖模型原生 `tools` 字段，而采用两阶段本地链路：

```text
用户请求
  → qwen2.5:3b ClassifyIntent
  → LocalToolRouter 按 command/knowledge/operation/body 选择小型工具目录
  → qwen2.5:3b 输出 {action, tool, arguments, reason}
  → ChatManager 校验工具名、意图白名单和参数 JSON
  → ToolConfirmManager（危险工具）
  → ToolCallInvoker / ToolRegistry 执行
  → ToolResultBudget.Compact
  → qwen3:8b 根据真实结果生成符玄回复
```

- 本地规划器每次只看到当前意图的工具目录，不接收全部 65 个工具，控制上下文和误调用概率。
- `LocalToolRouter` 当前覆盖常用的打开、搜索、读取、查询、办公生成、动作和系统信息工具；明确“打开课表”会直接路由到本地课表 Web 看板，普通“查看/查询课表”仍走只读数据查询。
  `run_command`、`openclaw_task` 等危险/高影响工具仍会进入既有确认流程。
- 本地模型只能调用当前目录中的工具；未知工具、未授权工具或格式错误计划会被拒绝，不会直接执行。
- 普通闲聊不会额外调用规划模型；只有意图为 command/knowledge/operation/body，或消息包含明确操作关键词时才规划。`body` 只接受用户明确的桌宠动作请求。
- 测试模式下可以执行只读本地工具，但所有记忆、人格和反思持久化仍被阻断。

补充：本地规划输出无效时会以低温度短提示重试；若模型仍返回 `none` 或坏 JSON，`LocalToolRouter` 只对高置信度的日常表达做受限复核（系统信息、文件搜索、打开文件夹、剪贴板、办公生成、动作），最终仍经过同一意图白名单和 `ToolCallInvoker`。固定的“打开课表”导航在进入 Ollama 规划前就已确定为 `open_url`，避免轻量模型误选 `query_schedule`。办公生成属于慢任务，触发后还需等待 Node 桥接器和内容生成服务返回，不应按普通聊天的秒级延迟验收。

2026-08-22 隔离验收 `scripts/test/local_tool_acceptance.cjs`：系统信息、文件搜索、打开文件夹、剪贴板均真实执行成功；Excel 请求已正确进入 `generate_xlsx`，办公桥接生成超过短验收窗口，单独按慢任务记录。

### 2.8 测试模式（IsTestMode）

存在 `D:\DesktopPetData\.test_mode` 标记文件 → 跳过记忆/人格/反思全部持久化写入。**自动化测试必须开启**，否则污染忆境与人格演化计数。

### 2.8.1 桌宠开发者指令集（2026-08-22）

`Assets/Scripts/DeveloperCommandSet.cs` 是桌宠内部开发指令的唯一登记处。`ChatManager.SendMessage` 在排队、写入历史和启动模型请求之前先调用它；识别到开发指令后只执行本地逻辑，不消耗 token，不写入聊天历史、忆境、人格或质量案例。

当前指令：

| 指令 | 作用 |
|---|---|
| `/mode set test` | 创建当前 `DataPathConfig.DataRoot/.test_mode`，启用测试保护 |
| `/mode set normality` | 删除同一个 `.test_mode` 标记，恢复正常模式 |
| `/tell mode` | 返回当前是测试模式还是正常模式 |
| `/tell theme <主题ID>` | 本地切换节日主题；支持 5 个主题、`off`、`auto`、`list`、`status` |

指令回执通过 `ChatManager.OnDeveloperCommandReply` 交给 `RightPanel`，仅作为当前界面的 `[dev]` 动态日志显示，不进入会话历史；主题快捷命令的用法也固定显示在设置页的“节日皮肤”说明区域。模式状态只有 `.test_mode` 一个事实源，不会创建第二个模式文件。

### 2.9 本地聊天质量护栏（2026-08-19～2026-08-21）

本地 Ollama 回退链路不直接复用云端完整 system prompt，而由 `LocalRoleplayPromptBuilder` 生成短角色卡和短句组合约束；同时调用同一 `PetMemory.GetFormattedMemories(userMessage)`，以不超过 700 字符的【相关忆境】背景注入本地 system prompt：

1. 聊天模型使用 `qwen3:8b`，保留最近两轮对话（最多 1600 字符）和当前输入（最多 900 字符），增加连贯性；长期信息由上层摘要/记忆系统承担。
2. 普通回复目标为 3～6 句、90～180 字，详细问题为 5～9 句、180～320 字；每句只表达一个意思，禁止为了凑长度重复。计划类请求必须给具体步骤，明确总时长时各段时间必须加总，详细问题先回答再追问。
3. `LocalContextAnswer` 直接处理时间、天气和符玄偏好类固定问题：时间读 `DateTime.Now`，天气只读 `TimeWeatherController.weatherFetched` 后的数据，未取得天气时明确返回未知，不让模型猜测。
4. `LocalReplyPostProcessor` 在回复入历史、显示和复核前执行零 Token 护栏：去除“将军”、限制“主人”重复、将普通自称“我”改为“本座”，但保留“自我”等固定词；用户明确要求“一句/三句”时只做确定性句数裁剪，不进行第二次模型重写。
5. 质量测试用 `FU_XUAN_LOCAL_PROMPT_VARIANT=micro_v1`，遥测模型名带 `/fu_card_v2` 角色卡版本后缀；`baseline` 和 `card_v1` 保留用于消融对照。
6. 本地和云端都只接收与当前问题相关的忆境；本地忆境段额外使用 `PromptContextBudget.LocalMemoryChars=700`，并明确提示模型记忆可能过时、无关时忽略。

### 2.10 分层符玄角色卡（2026-08-19）

`FuXuanCharacterCard.cs` 将角色卡拆成四层，避免把完整世界观重复塞进每次本地请求：

1. 常驻核心：太卜司身份、直接聪慧且实际关心他人的性格、使用“本座”、对用户使用“你/偶尔主人”、不称“将军”。
2. 按问题选择的示例：计划、情绪支持、一般判断分别使用短示例，帮助低能力模型学习回答结构。
3. 关键词 Lorebook：仅在出现青雀、景元、太卜司/穷观阵、宿命/未来等关键词时注入相关背景，最多两条。
4. 历史末尾护栏：当前问题优先，禁止复制上一轮安慰语/邀约/反问；事实解释、推荐和计划完成后不追加无关追问。

角色事实取自公开剧情与台词资料：符玄是罗浮太卜司之首，擅长推演，强调推演用于看清选择而非用宿命论逃避；青雀、景元关系作为按需背景使用。角色卡采用分层字段的做法，结构参考 SillyTavern V2 的 system prompt、示例消息与可选 character book 思路，不复制第三方完整角色卡。

最终构建后的 `qwen3:8b + micro_v1 + fu_card_v2` 本地 10 条聊天复测：10/10 成功，平均延迟 1017ms，自动质量均分 4.70/5，persona 4.60、relevance 5.00、constraint 5.00；`chat_006` 的“三句话”已被确定性护栏稳定为三句。该批次 `usage_log` 仅有 local 记录，成本 ¥0。

2026-08-19 `qwen2.5:3b` 30 条本地聊天回归：30/30 成功，平均延迟 681ms，平均回复 97.80 字，平均 3.33 句，`将军` 0 次；质量规则裁判 4.13/5。规则裁判会把“今天/幸运日”等语义误判为时间问题，不能替代人工复核。

2026-08-21 质量优先路由已落地：聊天请求使用 `qwen3:8b`、`max_tokens=640`、本地等待上限 75s，并显式关闭默认 thinking 预算；动作/分类/摘要仍使用 `qwen2.5:3b`。本机真实请求实测返回 131 个中文字符、8 个短句、约 1.84s（单次冷/热状态会波动），说明更长回复预算和分层模型路由已生效。

### 2.11 Qwen3 模型切换与推理预算（2026-08-19）

- `FU_XUAN_LOCAL_MODEL`：覆盖动作/分类/摘要等通用本地模型；未设置时保持 `qwen2.5:3b`。
- `FU_XUAN_LOCAL_CHAT_MODEL`：只覆盖聊天模型；未设置时默认使用已安装的 `qwen3:8b`。聊天请求的质量预算与动作请求分离。
- `FU_XUAN_LOCAL_REASONING_EFFORT`：支持 `none/low/medium/high/max`。未设置时，模型名以 `qwen3` 开头则自动发送 Ollama OpenAI 兼容接口的 `reasoning_effort: "none"`；其他模型保持原行为。
- 原因：Ollama `/v1/chat/completions` 对 Qwen3 默认启用 thinking，`max_tokens` 可能被思考过程消耗，导致最终 `message.content` 为空。日常聊天关闭推理，复杂任务可按路由设置 `low/medium/high`。
- `qwen3:8b` 隔离回归（`FU_XUAN_LOCAL_PROMPT_VARIANT=micro_v1`）：30/30 成功，平均 1141ms，P50 1242ms，P95 1842ms，规则质量 4.80/5；单模型驻留约 5.6GB 显存，测试结束已执行 `ollama stop qwen3:8b` 释放显存。
- 与 `qwen2.5:3b` 的同批次基线相比：平均延迟增加约 460ms，规则质量由 4.13 提升至 4.80，适合作为聊天模型候选；动作/摘要等实时能力仍应保留轻量模型。

### 2.12 模型设置页与真实本地样例（2026-08-21）

`RightPanel` 新增独立 `ModelSettings` 子面板：聊天模型可在 `qwen3:8b`、`qwen2.5:3b`、`qwen2.5:1.5b`、`qwen2.5:0.5b` 之间选择，应用后只改变 `LocalLLMClient.ChatModelName`，不改变动作/摘要模型。选择结果写入 `PetConfig.ConfigData.chatLocalModel`，重启后恢复。

模型页右侧展示的是 2026-08-21 使用临时 `FU_XUAN_DATA` + `.test_mode` 真实请求 `qwen3:8b` 得到的样例：

| 案例 | 输入 | 完成耗时 | 回复字数 | 规则评分 |
|---|---|---:|---:|---:|
| `chat_001` | 你好，今天过得怎么样？ | 4.1s | 36 | 4/5 |
| `chat_002` | 你觉得我今天看起来有点累吗？ | 1.4s | 76 | 4/5 |
| `chat_003` | 用简单的话解释什么是缓存。 | 2.0s | 153 | 5/5 |

`qwen3:8b` 的上述结果作为首屏基准样例保存在 `Assets/Scripts/LocalModelDemoData.cs`；切换到其他本地模型后，`RightPanel` 会用同一组问题在运行时重新请求当前模型，并按模型名缓存本次进程内的真实回复、耗时、字数和规则评分。未完成生成前显示“尚未完成本地测评”，不会复用 qwen3 回复冒充其他模型。样例生成只调用本地 Ollama，不写入忆境或聊天历史；本批次仍属于小样本，不能替代后续人工复核。

模型页保留“云端对话 · DeepSeek”选项，但当前仅显示安全占位，不接收或保存明文 API Key，也不伪造云端对照文本。云端选项要在专属 Key 的安全存储、日志脱敏、归属记录和消耗核验完成后再启用。

模型策略不再对所有本地模型使用同一套预算：

| 模型 | 温度 | 最大输出 | 超时 | 历史预算 | 回复取向 |
|---|---:|---:|---:|---:|---|
| `qwen3:8b` | 0.64 | 640 | 75s | 1600 字 | 质量优先，允许完整展开 |
| `qwen2.5:3b` | 0.62 | 576 | 55s | 1400 字 | 均衡，3–5 句、先结论 |
| `qwen2.5:1.5b` | 0.58 | 384 | 45s | 900 字 | 短而完整，2–4 句 |
| `qwen2.5:0.5b` | 0.55 | 256 | 35s | 600 字 | 只答核心，1–3 句 |

策略定义位于 `Assets/Scripts/LocalChatModelProfiles.cs`，由 `LocalLLMAgentService`、`LocalRoleplayPromptBuilder` 和模型设置页样例生成共同使用。2026-08-21 最终隔离实测 `qwen2.5:3b` 三条样例耗时 0.47/0.62/0.48 秒，回复 10/69/40 字，规则评分 3/4/4；这说明“时间换质量”是能力上限和预算控制，不是强制延迟，低能力模型不会因等待更久自动变成 8B。

### 2.13 自动问候时段一致性（2026-08-30）

- `AutoChat.PickGreeting()` 在 `TimeWeatherController.debugHourOverride` 为 0–23 时使用调试小时，否则使用同一次采样得到的 `DateTime.Now`；周末判断仍使用该次采样的日期。这样问候语与界面时间调试值保持同一时段，不再出现界面显示时段与问候语错位。
- `IdleChatGenerator` 为异步问候结果绑定时段和生成代际；跨时段或缓存清理后的旧协程/旧 API 回调会被丢弃，避免旧的“早安/晚安”迟到写入队列。入队前还会拦截明显不匹配当前时段的固定问候词，作为模型输出的确定性兜底。
- 本轮 Quick、完整构建和隔离运行时冒烟均通过；调试小时分支和自然语言观感仍建议在可见播放器中按早/午/晚各验收一次。

## 三、开发历史迭代

| 版本 | 日期 | 变更 | 提交 |
|------|------|------|------|
| N31-N37 | — | 意图过滤（IntentToolMap）、本地 LLM 4 能力接入 | — |
| N39 | 2026-08-02 | 反思链路接线（CheckReflection→DoReflection→CommitReflection），删除 `OnReflectRequest` 死回调；知识库上下文 `GetFormattedContext()` 返回缓存真正注入 | — |
| N40 T1 | 2026-08-07 | 时间戳挪 system prompt 尾部 → DeepSeek 缓存命中 | `a78e62c` |
| N40 T2 | 2026-08-07 | MotionTranslator body schema 按描述裁剪部位（~13k→~5k tokens） | `a78e62c` |
| N40 T3 | 2026-08-07 | `max_tokens:1200` + 超时 30→60s；**追加**：显式 `"thinking":{"type":"disabled"}`（deepseek-v4-flash 推理模式吃满 max_tokens 致 `content=""`） | `52f9cec` |
| N40 T8 | 2026-08-07 | `usage.prompt_cache_hit_tokens` 打日志（可观测缓存命中率） | `a78e62c` |
| N43 | 2026-08-15 | **本地模型优先（成本优化）**：动作翻译/闲话问候/天气语录先走本地 Ollama（qwen2.5:3b，免费），失败才回退 DeepSeek——动作翻译占 API 调用 78%（实测 677/869），改造后本地成功率 100%（num_ctx 8192 解决大 schema 截断）；DeepSeek 调用量预计降 90%+（DeepSeek 8-17 起峰谷涨价，峰值输出 ¥27/M，本次优化正当其时） | — |
| N40 T4 | 2026-08-07 | 工具回环只带相关工具子集（首轮 55→27，-51%） | `bad7487` |
| N40 T5 | 2026-08-07 | 历史 15000 字符预算 + 被裁旧史 Ollama 摘要注入【旧事纪要】 | `5f0a048` |
| N40 T7 | 2026-08-07 | Speculative Multi-Action（一次预测 2-3 步 tool_call，实测一次响应双工具） | `77645d4` |
| N40 T6 | 2026-08-07 | SystemPrompt.txt 5012→2972 字符（-41%，工具表与硬性铁则原样保留） | `77645d4` |
| N40 | 2026-08-08 | **T4 竞态修复**（`_intentReady` + 3s 兜底）；**新增 IsTestMode** 防测试污染（实测 3 条测试消息后 pet_memory 28 条无新增、人格 totalInteractions 56 无变化） | — |
| N44 | 2026-08-16 | **测试模式禁云端 + 长效消耗日志**：`ApiClient.BlockCloudInTestMode`（默认跟随 IsTestMode）短路所有云端调用，绕过 ApiClient 的直连方（GLM 视觉×6、DeepSeek 兜底×2）补 `ShouldBlockCloudPublic` 拦截，本地 Ollama 不受影响；新增 `UsageLogger` JSONL 持久化（`DataRoot/usage_log.jsonl`，2MB/2 万行封顶，按 source 记录 chat/motion/idle/weather/reflect/glm/local），面板「来源明细」按源统计——用于定位费用来源（实测 45s 测试运行 usage_log 零云端行，仅 local 免费调用） | `08494dd` `51cbecb` |
| 2026-08-26 | **请求生命周期 partial 拆分**：将发送、取消、排队入口、状态通知和意图分类启动迁移至 `ChatManager.RequestLifecycle.cs`；请求循环与上下文构建仍由 `ChatManager.cs` 负责，Quick、完整构建和隔离运行时冒烟验证通过。 | — |
| 2026-08-27 | **上下文构建 partial 拆分**：将 `BuildSystemPrompt()` 及长期记忆、人格、偏好、知识库、活动、Live2D 参数、轨迹和模板注入迁移至 `ChatManager.ContextBuilder.cs`；注入顺序、预算截断和动态时间尾部保持不变，Quick、完整构建和隔离运行时冒烟验证通过。 | — |
| 2026-08-27 | **工具确认协程 partial 拆分**：将危险工具的确认提示、60 秒自动拒绝和确认回执抽到 `ChatManager.ToolLoop.cs`，本地/云端共用；工具白名单、回环轮数、结果压缩和历史顺序不变，Quick、完整构建和隔离运行时冒烟验证通过。 | — |
| 2026-08-27 | **工具回环主体 partial 拆分**：将 `DoToolLoop()` 主体、工具执行、`openclaw_task` 致命失败熔断、结果压缩和 tool history 写回迁移至 `ChatManager.ToolLoop.cs`；工具轮数、审批、重试、流式显示和历史顺序不变，Quick、完整构建和隔离运行时冒烟验证通过。 | — |
| 2026-08-27 | **回复发布 partial 拆分**：将最终回复通知与逐句队列触发抽到 `ChatManager.ReplyFinalizer.cs`，保持云端、工具循环上限和本地回退的原有调用顺序；Quick、完整构建和隔离运行时冒烟验证通过。 | — |
| 2026-08-27 | **对话记忆 partial 拆分**：将明确记忆提取、确定性兜底和周期性摘要迁移至 `ChatManager.ReplyFinalizer.cs`；测试模式隔离、记忆治理和异步摘要回退行为不变，Quick、完整构建和隔离运行时冒烟验证通过。 | — |
| 2026-08-27 | **请求收尾状态修复**：增加 `_replyPublished` 成功信号，避免失败状态被无条件覆盖为「就绪」，并在队列启动前清理旧协程引用；失败请求不再触发成功专属质量/记忆后台任务，Quick、完整构建和隔离运行时冒烟验证通过。 | — |
| 2026-08-30 | **自动问候时段修复**：`AutoChat` 与 `TimeWeatherController` 共用有效小时；`IdleChatGenerator` 丢弃跨时段旧生成结果，并过滤明显时段不匹配的问候句，避免问候语与当前时间错位。Quick、完整构建和隔离运行时冒烟验证通过；自然语言观感待人工抽查。 | — |
| 2026-09-17 | **认证身体意图收口**：新增 `body` 意图闭集，只允许认证技能请求与停止动作；移除身体技能在普通 operation/跨意图路径的可达性，系统提示词同步为认证技能语义边界。Quick、EditMode（215 total、214 passed、failed=0、1 ignored）与隔离认证动作驱动通过。 | — |
| 2026-10-12 | **普通点击不再进入对话链路**：`AutoChat.HandleClick()` 移除对 `ChatManager.SendMessage` 的调用（原「戳戳额头」注入），改为纯本地短句轻回应，因此点击不再消耗 token、不再写会话记录、不再依赖本地/云端 LLM。`SendMessage` 本身、消息队列、意图过滤、工具回环、审批与记忆写入路径均未改动；拖拽自动聊天策略本轮未改造。EditMode（354 total、350 passed、failed=0、4 ignored，新增 `ClickLightResponseTests` 12 项）与隔离运行时 `scripts/test/click_light_response_drive.cjs` 通过。 | — |
| 2026-10-10 | **云端回环工具准入修复**：`DoToolLoop` 执行 `tool_call` 前核对本轮请求体实际提供的 `tools` 清单，未提供的调用在状态/事件/审批/执行之前被拒绝，并按原 `tool_call_id` 回写简短工具错误结果供模型退化为文字；`tools` 缺失或为空则本轮不允许任何工具调用。既有危险工具审批、取消、回环上限与结果写入路径不变。Quick 与 EditMode（**来源分支历史值** `exploration/live2d-action-platform` @ `2662e71`，2026-10-10：343 total、339 passed、failed=0、4 ignored；**候选分支新实测** `codex/main-backport-ready` @ 2026-10-14，命令 `.\build.ps1 -RunTests`：342 total、338 passed、failed=0、4 ignored，新增 `CloudToolCallAdmissionTests` 12 项全部通过）验证通过。 | — |

### 实测数据（2026-08-08，Player.log）

- 缓存命中率：23.9% → 33.9% → **98.6%** → 98.5%
- 工具子集：`🎯 round=0 意图「command」→ 仅发 27 道术式` / `round=1 → 仅发 31 道术式`
- T5 裁剪：`✂️ 历史超字符预算(15000)，裁剪 6 条旧消息` → `📜 旧史摘要: 搜索今日天气和最近考试成绩...`
- T7 双工具：单次响应 `completion=7902` 返回 2 个并行 tool_call

## 四、编写注意事项

1. **测试必须开测试模式**：建空文件 `D:\DesktopPetData\.test_mode`（防污染 pet_memory/pet_personality），测后删除 + `scripts/openclaw/clean_test_pollution.cjs` 清理（备份→删测试记忆→回退人格计数→重算 familiarity）
2. **动态内容位置铁则**：`{current_time}` 等每分钟变化的占位符**只能放 system prompt 尾部**；放在开头会摧毁 DeepSeek Context Caching（全价 ¥1/M，50x 差价）
3. **deepseek-v4-flash 是推理模型**：所有 DeepSeek 调用点必须显式 `"thinking":{"type":"disabled"}`；不加会占满 max_tokens 导致 `content=""`（曾导致 MotionTranslator 全挂）
4. **历史裁剪安全**：`TrimHistory()` 双策略（60 条上限 + 15000 字符预算），cutEnd 必须向前对齐最近 user 消息——切断 tool_calls↔tool 配对会触发 API 400
5. **意图分类竞态**：首轮工具子集依赖 `_intentReady` + 3s 超时兜底；改动 `DoToolLoop` 时保持该防护，否则上轮意图跨消息残留
6. **日志验证**：改 Token 相关代码后查 Player.log——`prompt_cache_hit_tokens` 占比高 = T1 生效；`[MotionTranslator] API 请求失败` 不出现 = T2/T3 生效
7. **构建验证**：`.\build.ps1 -Quick`（C# 编译）；重启带 `DESKTOP_TOKEN` / `BRIDGE_TOKEN` 环境变量
8. **本地 LLM 客户端**：`LocalLLMClient.cs` 是手写 JSON 构造，改字段时同步检查所有调用点，无强类型保障
9. **质量遥测**：`QualityTelemetry` 将聊天按 `local/cloud` 记录成功、采用、耗时和回退原因，写入 `DataRoot/quality_log.jsonl`，不包含用户原文。全 Ollama 模式现在支持受白名单约束的本地工具规划与执行；工具规划、执行和最终回复仍分别记录为本地调用。统计命令：`node scripts/log-analysis/summarize_quality.cjs D:\DesktopPetData`。
10. **质量对照**：`--cloud-baseline` 强制纯云端聊天并禁用云端失败后的本地回退；`@@case:<id>` 可在隔离目录给后续遥测标记案例编号。两组日志按 `task + case_id` 配对，使用 `docs/quality-comparison-test-guide.md` 和 `scripts/log-analysis/compare_quality.cjs`，不要用默认混合模式冒充纯云端基线。
