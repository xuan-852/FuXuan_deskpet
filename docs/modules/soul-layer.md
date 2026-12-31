# 灵魂层（Soul Layer：非脚本心智—账本—身体闭环）

> R47 另有隔离活动决策器 Activity47，按目标、作品身份和票号核对实际回执。短暂停顿可以更换操作票并保留原作。对没有任何进度的限时观察，须等不同目标或明显增强的信号才会再次提议。它不依赖此页所述的旧 Soul 旁观开关，也没有接管日用长期记忆。 另有可替换的 `r47pace` 配置，用实际投入调整重复倾向。详见 [R47 证据和边界](../evidence/r47-activity-and-sight.md)。

> 分支：`research/soul-layer-v1`（隔离 worktree 研发，未接入正式日用安装入口）
> 宏开关：`#if UNITY_EDITOR || FX_DAILY`（需以日常身体栈 `FX_DAILY` 构建；测试可用环境变量 `FU_XUAN_SOUL=1` 或测试模式收件箱命令启用）。

## 一、作用

针对「LLM 说话与身体脱节（一开口手就归零）、动作像播放器（固定片段查表/极窄标签盒子、原地不动）」的木偶感，提供**非脚本的动作生成与目标决策层**：

- **动作不是片名**：所有身体目标都是连续参数（`SoulBodyParam`：Reach/Lift/Spread/Pair/Offset/Depth/Bend/Incline/Brace/Side，`SoulAffectParam`：歪头、点头、前倾、侧倾、扭胸、开放度、视线、Laban Effort 节奏/重量/流动与情绪预设键），经 `M18Goal` 校验后交给 M17 神经动作块（MotionBricks）求解真实骨骼，躯干/头部姿态由 `SoulBodyLayer`（`Order=14`，经 `BodyPoseCommit`）以弹簧阻尼叠加，不播放任何 `AnimationClip` 或固定时间轴。
- **心智与身体共用一本真实账本（`SoulLedger`）**：只有身体执行回执（`SoulReceipt`：完成、部分进度、僵持、受阻、安全否决、被打断、被替代）写入账本与世界模型；模型/LLM 只能往心愿池（`SubmitWish`）投心愿并参与规划器竞争，**无权宣布动作成功**。
- **说话不再清零身体**：软对话（`IsSpeaking`、聊天气泡、等待回复且控制权仍为 `Autonomous`）不再触发 `_m17.SetGoal(default)`；话语语义（`SoulSpeechSemantics`）实时映射为连续情感与手臂目标并随子句节律平滑更新。硬控制权转移（拖拽、暂停、离地、`ControlAuthority != Autonomous`、规则位移、屏幕占用姿态）立即硬抢占清空目标（System 1 本地闭环，不经过 LLM）。
- **跨日习惯与冷却**：账本在隔离 `DataRoot/soul/soul_ledger.json` 持久化 Beta 习惯后验、偏好连续参数均值、受阻/失误指数冷却与未了约定；保存时把冷却剩余秒数和约定剩余 TTL 存为**时长**而非绝对时间戳，下次进程启动首次观测到会话时钟时重锚定（修复 `Time.realtimeSinceStartup` 重启归零导致时间戳错乱的问题）。

## 二、架构

| 文件 | 职责 |
|------|------|
| `Assets/Scripts/Soul/SoulCoreTypes.cs` | 参数与意图枚举、清洗规则 `Sanitize()`（严格满足 `M18Goal` 与 `worker.py` 不变量）、跨手插值自然降低 Reach |
| `SoulLedger.cs` | 有界经历（140 条）、Beta 习惯格（参数滑动偏好）、形状饱和核（75s 时间衰减）、分族退避（区分身体受阻与用户打断）、约定（如 `QuietFlowStay` 需真实连续专注陪伴才达成）、持久化与重锚定、注入 LLM 的账本上下文 |
| `SoulWorldModel.cs` | 在线各向异性高斯核（Nadaraya–Watson）结果预测器：预测期望进度、代价、受阻风险与认知不确定度；含因果标签打乱消融接口 `ScrambleOutcomeLabels` |
| `SoulSpeechSemantics.cs` | 自然话语→连续情感与动作吸引子采样（词库+标点修辞+动作提示词），输出连续参数而非片段名 |
| `SoulPlanner.cs` | BFS 拓扑可达性门禁（`IsTopologicallyReachable` / `FindFirstHopDelta`）、多样 beam + 深度 2 前瞻（在模拟下一步状态重新生成候选）、几何空间可供性加性项、习惯/饱和/退避/约定效用与同尺度 `ContinueValue` 承诺迟滞；`TopAlternatives` 记录候选分解供审计 |
| `SoulBrain.cs` | System 1 纯 C# 主脑：驱动 ODE、多步队列在实测到位后推进第二段、实测手腕/舞台/视线进度、基于世界模型不确定度的耐心、承诺最小保持期、TTL/epoch 过期心愿丢弃、平滑趋近+有界 OU 微漂移、基于账本回执的主动话语事件 |
| `SoulBodyLayer.cs` | `BodyPoseCommit` 第 14 层叠加（脊柱/胸/颈/头二阶弹簧），不直写 Transform |
| `SoulInnerVoice.cs` | 可选本地 Ollama 内心小愿望生成器：后台 `HttpClient(UseProxy=false)` 非阻塞请求、18s 超时、**请求 JSON 从不包含 tools/tool_choice**、epoch 过期丢弃、只把心愿交给规划器竞争；用户对话/专注时主动安静避免争抢本地推理 |
| `Model3DRenderer.Soul.cs` | Unity 桥接层：M17/M18 钩子、光标网格映射到 `CueOffsetHeights/CueBearing`、空间位移请求、Laban 手指协同与眉眼/表情、收件箱 `soul:*` 控制命令 |
| `Model3DRenderer.SoulProbe.cs` | 被动证据采集（测试模式专用，绝不改骨骼与决策）：20Hz 写 `soul_trace.jsonl` 与标记事件、从 `_overlayRT` 直采原始 RGBA 帧与双精度时间戳、支持 `recstart/recstop/mark:/speak:/pos:/status` |

现有文件接线点（均做最小侵入保护）：

- `Model3DRenderer.M17.cs`：`SoulFastPreemptCheck()` 在每帧位移步进前执行；`called` 拆为 `soulSoft` 与 `hardCall`，仅 `hardCall` 清零目标与复位朝向；`SoulBridgeEnabled` 时拦截 `ThinkM18` 改调 `ThinkSoulM18`（内部 try-catch，防止灵魂层异常触发 `EndM17` 回退到 M4）。
- `Model3DRenderer.M18.cs` / `.M18Affect.cs`：`PresentM18Gaze` 委托给 `TrySoulGaze`（说话期间也有效，沿用 `SetScreenObservation` 原生坐标约定），`PresentM18Activity` 委托给 `PresentSoulSynergy`，`PresentM18Face` 委托给 `SoulPresentFace`（说话时只覆盖眉眼轨道，不抢音节口型）。
- `ChatManager.ReplyActions.cs`：被拦截的 `【动作:xxx】` 与未认证 `（自然动作）` 不再仅丢弃，而是作为**自然语言心愿**转交 `NotifySoulActionHint`（仍绝不调用 `PlayAction`）。
- `ChatManager.ContextBuilder.cs`：系统提示末尾注入真实账本摘要（含「不可编造未发生动作结果」声明）。
- `LocalLLMClient.cs`：健康检查与 `ChatAsync` 改为 `HttpClient(new HttpClientHandler { UseProxy = false })` 直连本地回环——修复 Windows WinINET 系统代理拦截 `127.0.0.1:11434` 返回 502 导致本地对话失败的问题。
- `WindowOverlay.cs` / `NativeLive2DOverlay.cs`：仅在测试环境变量 `FU_XUAN_SOUL_SILENT=1` 下关闭原生置顶覆盖窗与恢复协程，配合外部离屏窗口停放实现**后台静默测试**（生产未设该变量时行为不变）。

## 三、迭代（已验证记录）

### 离线 / EditMode（`build.ps1 -RunTests`，`logs/build/test_results.xml`）

- 全套测试：`total=1147, passed=1142, failed=1, skipped=4`；唯一失败为既有 `LocalToolRouterTests.KeywordFallbackResolvesProjectAndKnownFolderSearchRoots` 第 97 行硬编码 `StringAssert.Contains("Desktop_per_pro", projectRoot)`（工程目录名不含该字符串的任意 worktree 都会失败，与本次改动无关）。
- 新增 `Assets/Editor/Tests/SoulLayerTests.cs` **11/11 通过**：
  - `Sanitize` 5000 随机样本 100% 满足 `M18Goal` 构造不变量，跨手插值中点 Reach 安全下凹；
  - 200 组随机房间边界+障碍区间下 `IsTopologicallyReachable` 与独立数组泛洪 oracle 100% 一致；
  - 多步前瞻（状态条件候选重生成 + 空间可供性）在 `CueOffsetHeights=0.92` 远端刺激下选「先位移靠近 `Reposition`（0.165）→ 第二步 `InvestigateReach`（序列价值 0.466 > 原地看 0.415）」，单步贪心 `SingleStepOnly` 选原地看（0.271 > 位移单步 0.165）；
  - 因果世界模型：真实标签预测进度误差 0.0643 vs 打乱标签 0.1132（降低 43%）；
  - 退避因果有效性（受阻后 `InvestigateReach` 规划分显著下降，用户打断退避短于身体故障退避）；冷却剩余时长与约定 TTL 跨进程重载保留且不受单调时钟归零污染；
  - 旧 epoch 心愿与超 TTL 心愿从不进入身体执行；拖拽/非 `Autonomous` 控制权同帧硬清空活动目标；
  - 说话耦合产生 `SpeechEmbodied` 连续手臂目标，`NoSpeechCoupling` 消融完全关闭该族；
  - 600s 无 LLM 自主仿真产生 94 个目标、多种结局（`Completed/PartialProgress/Superseded/Stalled/Blocked`）与 93 个世界模型样本；
  - 红线源码静态扫描：`Soul/` 与桥接文件不含 `AnimationClip`、`PlayAction(`、`MotionDirector`、`ToolRegistry`、`IPetTool` 及工具请求字段，内心 LLM 请求 JSON 无 `tools`/`tool_choice`。

### 隔离 Player 实机（离屏 RenderTexture 直采，静音、原速、未剪辑，非桌面置顶实窗）

测试包：`Player_Isolated_silent_v2`（基线）与 `Player_Isolated_soul5`（灵魂层，`FU_XUAN_SOUL=1`，内心 LLM `FU_XUAN_SOUL_LLM=1`）。同一确定性外部日程（内部收件箱消费握手投递，**6 组全部 `missingMarks=[]`**，关键标记零丢失）：45s 自由自主 → 4 段不同情绪话语（共 44s 说话窗） → 两次自然动作心愿（舒展、好奇探查） → 因果干预窗口 → 内部暂停 `@@sim:pause:2` 硬抢占与恢复 → 25s 经历后自主；每个 Soul 条件结束后执行 `rebirth`（保存→新建账本对象从磁盘加载）。

| 说话实测指标（`is_speaking` 帧，20Hz 探针） | 基线 `exp_base` | 完整灵魂层 `exp_soul` |
|---|---|---|
| 说话帧样本数 n | 302 | 293 |
| 手腕目标 Reach 均值 | 0.0 | 0.3975 |
| Reach≥0.06 活跃占比 | 0.0% | 100.0% |
| 左/右腕垂直标准差 (mm) | 0.68 / 2.1 | 60.24 / 77.09 |
| 骨骼角速度均值 (°/s) | 7.75 | 20.81 |
| Reach 不同取值数（0.01 粒度） | 1 | 19 |

5s 时间块非配对 Bootstrap（10000 次，分母为块数而非世界数）：说话 Reach 均值差 0.4105（95% CI [0.359, 0.4748]，块数 7 vs 7）；说话左腕 Y 标准差差 28.811mm（CI [18.0614, 40.3986]）。**负结果（保留）**：P1 自主段 Reach 活跃占比基线本身不低（基线独自自嗨时 M18 也会做动作），Soul−基线差值 CI 跨 0（0.095，CI [-0.2845, 0.4735]）——本次改善的核心是**话语/交互期间身体不再被切断且有语义驱动**，而不是「让原本完全不动的人动起来」。

**单条件消融与因果干预（每条件 1 次连续会话，n 非独立世界，作机制方向证据而非大样本定论）**：

- `greedy_impatient`（单步贪心+极短耐心）：P1 45s 启动 **18 个目标**（完整版 Soul **5 个**），多步序列第二段实测推进 **0 次**（完整版 **2 次**），全程身体回执 churn 74 次（完整版账本保存时约 30 次，约 2.5 倍）。支持「多步前瞻+承诺迟滞抑制短视目标抖动」的因果作用。
- `no_ledger`（关闭习惯/饱和/退避/约定效用项，仍写回执）：P1 `QuietPresence` 占比升至 ['QuietPresence', 555]，说话左腕 Y 标准差降至 37.9mm（完整版 60.24mm），外部心愿被规划器选中 10 次（完整版 2 次）。说明账本效用项在维持主动表达丰富度、不被单一安静吸引子吸住方面起实质作用。
- `no_speech` 消融设计与边界：代码中 `NoSpeechCoupling` 只关闭 `SpeechEmbodied` 候选生成器，仍保留「M17 软说话不清零」和 `OnUtterance` 的 `ExpressAffect` 心愿通道。实测说话 Reach 仍 100% 活跃（`reachMean=0.4369），且 `ExpressAffect` 占比增大。这说明**「开口手不没」的主因是解除了 M17 在 `DailyUserActive` 下 `SetGoal(default)` 的硬切断并让话语情感驱动持续候选**，`SpeechEmbodied` 专属族是增量增强而非唯一来源。不能把它当成「全部话语具身」的完全消融。
- **因果打乱（`scramble`）负结果（诚实保留）**：离线/单元测试中世界模型真实标签预测误差 0.0643 显著低于打乱标签 0.1132；但在在线 Player 于 `intervention_point` 执行一次 `ScrambleOutcomeLabels` 后，干预后 20s 窗口 `reach_mean` 为 0.678 vs 未打乱对照同时段 0.667，`seq_delta` 1 vs 2，**未观察到明显行为退化**。原因判断：当前账本回执多为 Completed/Superseded，结局标签方差偏低，稀疏样本下核预测接近先验，且规划器给世界模型预测分的权重相对内驱/空间项偏小。**结论：世界模型已经能学，但尚未成为在线行为的强因果杠杆**，是下一阶段要改的重点。
- **空间位移（`Reposition`）负结果**：`soul5` 各实机条件 `walk=0`（未发出真实走路位移指令），`Reposition` 未进入活动意图族。原因：宠物被放在屏幕左侧且测试中真实光标静止，拓扑/可供性与安静效用下原地手势/陪伴效用更高；离线单测里远端刺激下 `Reposition→InvestigateReach` 前瞻机制成立，但实机光标调度下未触发实走。不伪造位移成果。

**硬抢占、持久化与隔离红线**：
- 内部 `@@sim:pause:2` 触发后，从 `pre_pause_mark`（含两次收件箱指令投递间隔）到 `m17_active` 变为 False 为 0.27s，身体 `plan_reach` 相对 M17 停止时刻的额外滞后为 **0.0s**（物理动作立即停止）。大脑内部 `soul_family` 指针在 M17 挂起期间暂停 Tick 直到恢复后清除（实测约 2.09s，对应 2s 暂停时长），属于安全挂起而非继续执行。
- 全部 5 个 Soul 条件 `rebirth` 日志均为 `ledgerLoaded=True ... habitsPersisted=True`（持久化每 30s 落盘一次，重载回执数略低于会话最终内存计数属正常落盘窗口）。全 6 条件执行后所有测试标记 `missingMarks=[]`，`m4_fallback_count=0`、`soul_think_exception_count=0`、`m18_sanitize_reject_count=0`。
- 全时段生产目录保护：`C:\Users\25295\AppData\Local\FuXuan\DailyData` 与 `DesktopPetData` 共 311 个文件，套件前后快照对比 **0 修改、0 新增、0 删除**；6 个条件 `hidden_visible_window_hits_after_init=0`、`hidden_foreground_steals=0`（不弹桌面窗、不抢用户焦点、不碰真实鼠标键盘）。
- **本地 LLM 内心链路审计**：`exp_soul` 中真实 Ollama `qwen2.5:3b` 内心请求 4 次全部 `submitted`（进心愿池竞争），平均耗时 **0.514s**（后台 `HttpClient` 异步，不阻塞主线程），请求 JSON 中 `any_request_with_tools=False`（零工具权）；提示词携带真实账本经历，模型产出如「伸个懒腰放松一下」由规划器决定是否执行。`LocalLLMClient` 修复系统代理 502 后本地 Ollama 对话恢复健康检查与请求可用（本地工具规划多轮串行链在 40s 测试窗内仍偏慢，本次未将慢工具链得分当作灵魂层效果）。
- **证据与复算位置**：长期证据归档 `E:\_FuXuan_Archive\20261225-soul-layer-evidence\`（6 组完整 AVI 均通过容器块数核对与 25/25 抽检 JPEG 真实解码、完整 `soul_trace.jsonl`、参数与统计 JSON、EditMode 最终 XML、复算脚本）；最终 EditMode 测试 XML 时间戳 2026-12-25 18:44:16，`total=1147, passed=1142, failed=1（仅既有目录名硬编码断言）, skipped=4`，Soul 11/11 全过。评审交互页位于主站 `#journal` 内 `scripts/daily/soul_embodied_live.html`（统一入口 `docs/site/dist/index.html`）。

- **未完目标跨重启续接（2026-12-25 记忆连续性迭代，详见 `memory-personality.md` 同名节）**：`SoulBrain` 现挂接 `OpenGoals`（`RoomThread` 非时间衰减账本）并落盘 `soul_open_threads.json`，硬打断挂起保留进度与目标参数、重启后以 `open_thread:` 软候选进入规划器同一竞技场；完成仍只由实测身体回执判定。隔离离屏 Player 实测：恢复后 `open_resuming` 94 帧（单段 5.59s 连续抬手），真实杀进程重启后找回 `InvestigateReach` 线程并在 t=21.91 以 `Completed:InvestigateReach` 完成关闭；`no_open` 消融全为 0。负结果：续接非排他锁定、两组预暂停时长不完全配对；书阁外壳 `FX_ROOM_CONTINUITY` 在线测试因非静默覆盖层可见/抢焦点且未开出线程**未验证**。长期证据归档：`E:\_FuXuan_Archive\20261225-memory-continuity-evidence\`。

## 四、注意

- **不是动作播放器**：规划器只输出连续参数与空间步进目标，骨骼由 M17 神经动作块实时生成；任何新增候选族都不得引入片段名或固定关键帧时间轴。
- **测试隔离与后台静默**：测试必须设独立 `FU_XUAN_DATA`（含 `.test_mode` 空文件、无祖先 ReparsePoint），错误 `BRIDGE_TOKEN` 保证不会通过生产桥鉴权，`FU_XUAN_NO_CLOUD=1` 关闭云端。后台离屏测试需 `FU_XUAN_SOUL_SILENT=1` + 将窗口 `SetWindowPos` 到虚拟屏幕包围盒之外（创建后可由外部 10ms `SetWindowPos` 驻外停放且不隐藏主窗，保持 D3D11 交换链不被标遮挡；初始 `STARTUPINFO.wShowWindow=0` 仅防首帧闪屏实测亦不影响后续 RT 出图。另：Player 输出目录必须有官方 `InstallMotion.ps1` 安装且哈希匹配的 `Motion` 文件夹，否则 M17 因缺 `stance.json`/worker 哈希不符退回 M4）。
- **M17 激活依赖 `Motion` 哈希一致**：`M13Link.CheckInstall` 逐文件核对 `python`/`sample`/`worker` SHA256，且 `worker` 必须恰好 11 个条目、无符号链接；Player 的 `Motion` 需与当前 worktree `scripts/motion` 哈希对齐（测试包用同盘硬链接零额外空间对齐）。
- **额度与上下文**：本轮在隔离 worktree 开发，主仓脏工作区与他人未提交的 `docs/site/` 保持不动；成果展示收敛进主仓唯一 `docs/site` 的 `#journal`（`scripts/daily/` 收录机制），大视频只存 scratch 原路径不复制进 `dist/`。
