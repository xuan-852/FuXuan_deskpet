# 具身动作系统 ActionAgent — 决策-执行-验证闭环

## R51 身体如何跨活动接续

`planner.continuous51` 继续从已装能力中选活动。验证一次行为要分开记录提议、受理、实际发布和结果。上一拍的活动票、控制代、请求与发布代必须吻合，才能用实际姿态回执记功。等待、撤权、被打断和失败分别处理。打字中已有安全站位且没有注意目标时可以保持安静，工作区有冲突时仍优先让位。

`motion.flow51` 复用 M17 与原推理包，在分支切换时使用已提交的脊柱、胸部和双肩局部旋转做短时修正，限于骨架实际包含的通道。不会把整套骨骼回灌模型。`body.coordinator51` 隔离仪态、绘制和注视三项提案，保留站稳时的重心回落并限制手臂、手腕及手指的过渡。只有实际提交后才更新历史。笔尖命中按实际手指位置计算。重新取得控制或更换角色时不沿用旧历史。

验收要同时核对相邻帧手腕位移、移动时间、造物伸手时间、展示和完成数、实际注视与避让。详见[装配与复查](component-runtime.md)。

## 2026-12-31 · R36 组件装配

日用行为通过 FxMind、FxPlan、FxMotion 接收意图并提交运动。姿态来源、已注册姿态层、角色加载部件可通过 FxPose 与 FxAvatar 独立选用。BodyPoseCommit 仍持有最终骨骼提交权。动作到达、授权与成效须分别核验。 组件入口和验证步骤见[整机装配说明](component-runtime.md)。

> **文档作用**: 本模块文档描述桌宠「具身智能」子系统的**代码真相**——ActionAgent 15 文件架构、MotionAgent 决策循环、MotionPlanner 模板 + MotionTranslator LLM 翻译、闭环验证体系（GLM-4V 评分 + MotionMemory 学习）、验证协议与历史成绩。改动作生成/验证/记忆相关代码前必读。
> **基本架构**: `MotionAgent`（tick 驱动决策）→ `MotionPlanner`（10 模板）/ `MotionTranslator`（DeepSeek 自然语言→关键帧，10 规则 + 10 特殊模式）→ `MotionGenerator`（协程插值播放）→ 闭环：截图 → 2×2 拼图 → GLM-4V 评分 → `MotionMemoryManager`（30 条容量）→ VERIFIED FEEDBACK 反馈给下次生成。关键目录：`Assets/Scripts/Live2DFramework/ActionAgent/`（15 文件）。
> **开发历史迭代**: N31 引入 DualModelValidator（名义双模型）；N34（2026-07-07）SPECIAL PATTERNS 优化（捂脸/捂嘴/叉腰/缩团/行礼）；N37 通过率 60%→70%；N38（2026-08-02）代码真相审计修正规则数 11→10、SPECIAL PATTERNS 12→10；N39 修复 BUG-1（睡眠时段判断）/BUG-5（Dual 回调简化）/BUG-7（示例角度制），删除 AutoMotionCollector 死代码；N40 T2 部位裁剪 schema。
> **编写注意事项**: ①验证协议是「历史数据存档」，评分须同步更新 `verification_report_2026-07-07.md` 或本模块文档；②GLM-4V 是唯一评分模型（Qwen-VL 已删除，`DualModelValidator` 名存实亡但文件未改名）；③MotionMemory 容量 30 条、负反馈 ≤2 分入反例（最多 10 条）；④验证截图存 `glm_collages/` 上限 50 张；⑤AI 生成的腿部行走循环仅理论参考（模型无腿部参数）；现有 `DesktopPet` 地面状态机的真实横向位移与身体步态是独立能力。
>
> **质量遥测（2026-08-18）**：`QualityTelemetry` 记录 `motion_decision`、`motion_translation` 和 `motion_validation` 的来源（local/template/cloud/fallback）、解析结果、耗时、关键帧数量和 GLM 分数；不记录动作原文或参数快照。与 `validation_log.json` 的历史动作描述日志分离，统计命令为 `node scripts/log-analysis/summarize_quality.cjs D:\DesktopPetData`。`--cloud-baseline` 会跳过 MotionTranslator 的本地优先路径并暂停自主决策，`@@case:<id>` + `@@motion:<描述>` 可让指定动作结果按案例配对，详细流程见 `docs/quality-comparison-test-guide.md`。

---

## 一、文档作用

- **服务对象**: 开发者 + AI 编码代理。任何涉及动作生成（MotionPlanner/MotionTranslator）、动作验证（闭环演武）、动作记忆（MotionMemory）、表情/空闲动作调度的改动。
- **回答的问题**:
  - ActionAgent 有哪些文件？各自职责？
  - 动作是怎么从自然语言变成 Live2D 关键帧的？
  - 闭环验证怎么跑？评分标准是什么？
  - 历史上动作质量如何迭代的？有哪些已知限制？
- **关联文档**: `code-truth-architecture.md` 五章（具身智能层真相）｜`modules/ai-chat-system.md`（闭环演武注入 prompt）｜`modules/live2d-rendering.md`（参数执行端）｜`modules/tool-engine.md`（动作工具 set_expression/play_action 等）

## 二、基本架构

### 同宿主依赖解析（2026-11-08）

MotionAgent.ResolveComponents 的 Live2DRenderer、ChatManager、DualModelValidator 改为同宿主 GetComponent，移除三处全场景查找。产品装配保证三者同宿主；独立宿主须显式提供，不再借用其他场景对象。ActivityTracker 的全局服务语义及动作交接查找未改。当前混合工作区 Quick、EditMode（457 总数 / 453 通过 / 0 失败 / 4 跳过）、临时 Player 与隔离启动冒烟通过；独立提交树和外部跨宿主集成未验证，详见 [解析收口证据](../evidence/action-host-dependencies-20261108.md)。

### 动作依赖所有权收口（2026-11-07）

删除 MotionAgent 自建验证器、验证器自建动作记忆、MotionAgent 自建 GPU 监控器三处隐藏创建分支，以及验证器无用渲染器字段和全局查找。验证器和 GPU 监控器由 ProductComposition 显式装配，动作记忆由 DesktopPet 提供；独立宿主须自行提供所需服务。评分、暂停和冷却算法未改。隔离源码编译、Player 构建及启动冒烟通过；EditMode 354 项中 348 通过、2 失败、4 跳过，两项失败为基线动作资源缺失/哈希不匹配，不宣称节点全绿。见 [检查点与验证限制](../evidence/slimming-ownership-checkpoint-20261107.md)。

### 2.0 L3 认证技能基础（2026-09-16）

2026-09-25 隔离 Player 复验：`scripts/test/request_body_skill_runtime_drive.cjs` 经测试 inbox 调用 `request_body_skill`，m06 在 `BehaviorCoordinator` 中从 `Executing` 到 `Completed` 保持同一 intent、execution、correlation 和 request ID；认证准入只发生一次，完成后姿势还原、准入与输入租约释放。聊天自然语言「歪歪头给我看」也可触发认证曲线；停止后再次请求能完成，未知技能被拒绝。测试模式的超时推进得到 `Expired`，Renderer 禁用再启用得到 `Cancelled` 且随后能再次完成，活动中销毁模型得到 `RecoveryFailed`；`RightPanel` 对每个 execution ID 只记录一次终态。后续同一驱动已验证模型自动重建、待恢复参数重试和新认证动作再次完成；这些属于隔离 Player 故障注入，不等于真实设备故障。

`Assets/Scripts/Embodied/CertifiedSkillFoundation.cs` 提供四层认证骨架：`SkillCertificationRecord → CertifiedSkillRegistry → EmbodiedActionRequest → EmbodiedCoordinator`。注册要求机械、视觉、语义、自然度、模型版本和映射版本均完整，且自然度不少于首版默认 75；请求没有原始参数字段，只能按技能声明资源占用。2026-09-17 `EmbodiedRuntimeAdmission` 作为生产准入汇点接线；认证工具 `request_body_skill` 仅可从 `body` 意图选择认证技能。协调器为已接受请求登记 ID、UTC 开始时间、终态原因，并提供确定性取消/超时释放；当前 `Live2DRenderer.Update()` 已在认证动作活动期间执行超时扫描。主动行为开放属后续任务包。详见 [L3 认证技能基础](../truth/l3-certified-skill-foundation.md)、[L3 LLM 接入](../truth/l3-llm-embodied-integration.md) 与 [协调器生命周期真相](../truth/l3-coordinator-lifecycle-timeout.md)。

2026-09-25 表情只有在输入租约授予且播放成功后登记执行意图；停止、切换和安全恢复写回 `Cancelled`，租约释放失败写回 `RecoveryFailed`。随后 `Live2DInputCoordinatorHost` 将 walking、idle/legacy action、generated motion、desktop physics 和 drag-response 租约映射到 `BehaviorCoordinator`：准入失败不登记，租约释放或原子交接写终态。逐帧物理租约合并为连续执行记录，且不改写 `LifeState` 的动作状态；原子交接时旧终态不能覆盖新动作的活动状态。行为账本超过 512 条时从最早终态开始裁剪，活动记录不会被裁剪，查询索引保持递增。拖拽 Player 验证 walking 交接为 `Cancelled`、拖拽释放为 `Completed`、旧动作中断为 `Cancelled`，拖拽中 `LifeState=Active`。这些旧路径仍由输入协调器的单全局租约仲裁，不具备认证技能请求对象或资源级并行；表情租约释放失败分支尚未 Player 验收。

2026-09-16 的运行时迁移决策采用 A：在首个认证技能出现前，`MotionAgent` 的旧生成、组合生成和生成式表情回退只允许隔离 `.test_mode` 离线复核；生产运行时拒绝。`play_action` 与 `generate_motion` 同时从 LLM 工具入口移除。步行、物理与表情基线未改动。详见 [L3 运行时认证准入审计](../truth/l3-runtime-admission-gap-audit.md)。

`VirtualSkeletonCandidateLedger` 将当前 Root、头部、躯干和画面侧单臂证据结构化为 `Supporting/Conditional` 候选节点；2026-09-17 的 `torso.physics-lean` 引用 Z 轴保守物理扫动和裁剪双模型复核，提升为 `Supporting`，但测试断言其仍不可作为运行时节点。只有未来 `Certified` 节点可被读取为运行时骨架。它不保存正式参数映射，也不把画面侧定义转成模型人体左右。

2026-09-17 新增 `EmbodiedPoseState` 最小集与统一安全收束：具身执行器的参数写入全部登记还原记录，`FinishTestParam94Gesture` 收束点依次执行姿势还原（`[EmbodiedSafeRecovery] pose-restored`）→ 租约释放 → 准入释放 → 移动锁解除，完成/取消/禁用/退出同路径收束。运行时帧对照确认执行协程复现评审包视觉（基线-抬臂-复位）。详见 [L3 动作生命周期与安全收束](../truth/l3-action-lifecycle-recovery.md)。

2026-09-17 LLM 接入具身控制 MVP：`CertifiedMotionLibrary` 登记 6 个认证动作技能（官方示例重定向，双模型 82–92 分），生产执行器 `Live2DRenderer.PlayCertifiedMotion`（准入→租约→曲线播放→姿势还原→收束），LLM 工具 `request_body_skill`（只接受认证白名单，拒绝即终态）入 operation 意图白名单。隔离真机驱动验证 23 参数播放与全量还原。认证执行器的开始、完成、取消和超时已同步到只读版本化 `EmbodiedPoseSnapshot`；取消不再被记作完成。详见 [L3 LLM 接入具身控制](../truth/l3-llm-embodied-integration.md)、[L3 姿势状态快照运行时接线](../truth/l3-pose-state-runtime-wiring.md) 与 [Hiyori m06 认证](../truth/l3-hiyori-m06-certification.md)。

2026-09-17 运行时复验门禁补强：认证动作测试必须先停止行走并读取 `@@sim:status`，仅在 `velocity=(0,0)` 后触发。动作时长与安全超时之间保留 0.25 秒的受控收尾窗口，防止最后一帧被误判超时；姿态恢复和资源释放仍必须出现 `certified-motion-completed` 日志。m06 已按此门禁完成隔离真机复验。详见 [L3 认证动作静止门禁](../truth/l3-runtime-motion-static-gate.md)。

2026-09-17 步行—动作边界复验：`external_Hiyori_Hiyori_m06` 在 `velocity=(1,0)` 时被生产静止门禁拒绝且未启动；独立步行基线连续采集 17 帧后正常停止。详见 [L3 步行与认证动作边界](../truth/l3-walk-action-boundary-runtime-verification.md)。

2026-09-17 躯干 Z 候选运行时连续性：仅在隔离 `.test_mode` 下，`@@sim:gesture:torso-z` 以 1.2 秒保守曲线驱动 `ParamBodyAngleZ` 0→0.75→0，路径复用输入租约、动作移动锁与统一姿势还原收束；行走中请求被 `rejected-static-gate` 拒绝，中段取消后强制步行成功证明未遗留动作锁。该候选仍为 `Supporting`，未认证、未注册、未向 AI 开放。详见 [L3 躯干 Z 运行时连续性](../truth/l3-torso-z-runtime-continuity.md)。

2026-09-18 协调器优先级抢占仲裁：`EmbodiedCoordinator.TryBegin` 在资源冲突时仅允许严格更高优先级的请求经正常取消路径（终态原因 `preempted`）抢占相交资源持有者；同级/更低维持拒绝，不相交资源并行不受影响。生产准入请求固定 `Priority=0`，运行时行为不变。延迟排队与旧动作入口迁移仍未实现。详见 [L3 协调器优先级抢占仲裁](../truth/l3-coordinator-priority-preemption.md)。

2026-09-18 认证技能接入行为层：空闲槽位（原 `PickNextIdleAction` 触发点）优先从 `LlmExposedEntries` 随机挑选认证技能，经 `PlayCertifiedMotion` 生产执行器播放；成功冷却 90 秒、失败 30 秒、启动延迟 45 秒。行为层不调 LLM、不写原始参数、只复用已认证且已暴露的技能。2026-09-27 起旧硬编码空闲动作回退已按产品决策退役：认证层冷却或不可用时保持安静基线，空闲不再播旧预设动作。对话触发的确定性身体意图路由见 [L4 身体意图确定性路由](../truth/l4-body-intent-deterministic-routing.md)。详见 [L3 认证技能行为层接入](../truth/l3-certified-skill-behavior-layer.md)。

2026-09-18 认证曲线完整性绑定：六项外部认证技能的评审包指纹与运行时曲线 SHA-256 分离登记；`PlayCertifiedMotion` 在反序列化前校验曲线，缺失、读取失败或哈希不匹配均拒绝执行。篡改夹具 EditMode 与六项隔离真机复验通过，详见 [L3 认证曲线完整性绑定](../truth/l3-certified-curve-integrity.md)。

2026-09-18 不可执行候选暴露修正：`screen_side_arm_raise` 虽保留认证记录和仅测试的 Param94 执行器，但没有生产曲线部署，故不再列入 `request_body_skill` 的提示或可接收白名单。LLM 现在只看见具有生产曲线执行器的 `CertifiedMotionLibrary.LlmExposedEntries`；专项 EditMode 断言与全量回归均通过。详见 [L3 不可执行候选的 AI 暴露修正](../truth/l3-nonexecutable-skill-exposure-correction.md)。

2026-09-18 统一控制闭环 Phase A：认证执行器的只读姿态快照补齐请求 ID、来源、关联 ID 和终态原因；`BodyWriterInventory` 显式区分认证协调、仅输入租约和待迁移旧写入路径。该清册只建立迁移边界，尚不表示表情、空闲、步行、物理、视线或拖拽已通过协调器。Quick 和 EditMode（232 total、231 passed、failed=0、1 ignored）通过。详见 [统一生命控制闭环 Phase A](../truth/unified-life-control-loop-phase-a.md)。

2026-09-18 统一控制闭环 Phase B-1：`Live2DInputCoordinator` 的单租约现绑定注册写入者、资源和控制等级；认证动作显式以 `certified-motion` 取得租约，未知写入者被拒绝。原单租约互斥不变，表情/旧动作/生成动作仍是 `InputLeaseOnly`，其余身体路径仍待迁移。Quick 和 EditMode（234 total、233 passed、failed=0、1 ignored）通过。详见 [Phase B-1 输入写入者所有权](../truth/unified-life-control-loop-phase-b-input-ownership.md)。

2026-09-18 统一控制闭环 Phase B-2：`idle-action` 接入注册输入租约；`ForceIdleAction` 在启动前收束旧空闲/表情，`ResetIdleAction` 释放租约，认证和旧预设动作在接管前也会收束当前空闲动作。Quick、EditMode（234 total、233 passed、failed=0、1 ignored）与隔离 Player 驱动均通过。步行、物理、视线和拖拽仍待迁移。详见 [Phase B-2 空闲动作租约](../truth/unified-life-control-loop-phase-b-idle-action-lease.md)。

2026-09-18 统一控制闭环 Phase B-3：鼠标注视作为低优先级 Face 叠加层，任何活动表情/动作/认证输入租约均会抑制其 LateUpdate 覆盖；租约释放后才恢复平滑注视。未引入资源级并行。Quick 和 EditMode（235 total、234 passed、failed=0、1 ignored）通过。详见 [Phase B-3 鼠标注视优先级门控](../truth/unified-life-control-loop-phase-b-mouse-gaze-priority.md)。

2026-09-19 表情生命周期入口收束与冲突验收：`Live2DRenderer.StopAllActionsAndExpressions` 成为 Renderer 层的停止网关，工具、生成动作前置和自检路径不再直接绕过 Renderer 清理表情租约；`TryPlayExpression` 的未知表情回滚、停止后复用、生成动作/旧动作双向冲突和 test-exit 清理均在隔离 Player `AC-EXPRESSION-LIFECYCLE` / `AC-INPUT-04` 驱动中通过。旧动作停止仍由 Renderer 维护 owner lease，单全局租约语义保持不变。Quick、EditMode（249 total、248 passed、failed=0、1 ignored）和新鲜 Player 均通过。该历史证据日期时步行、物理、拖拽、Renderer 重建、资源级并行和执行器自动纠偏仍未完成；后续 Phase B-4 已覆盖步行与桌面物理租约边界，拖拽、Renderer 重建、资源级并行和执行器自动纠偏仍未完成。

2026-09-21 统一控制闭环 Phase B-4 步行与桌面物理输入租约边界：`walk-pose` 与 `desktop-physics` 已登记为 `InputLeaseOnly`；`Live2DRenderer` 通过共享桌面对象上的全局单租约协调器维持步行期间及停止淡出期间的所有权，`DesktopPet` 为 PhysicsRoot 步进登记短生命周期物理租约，冲突时仍继续原有物理步进。新鲜隔离 Player 已验证 `Walking` 状态、暂停期间快照版本冻结、恢复，以及 `desktop-physics` 被 walking 拒绝时 PhysicsRoot 仍推进；test-exit 也出现安全恢复和清理日志。新增协调器测试验证步行/物理元数据、互斥、stale release、显式停止后的更高 `requestId` 重取得和 teardown；不迁移 `drag-response`，不开放原始参数，不引入资源级并行或抢占。

2026-09-21 认证动作 action handoff 验收：新鲜隔离 Player 在 walking 状态拒绝 `external_Hiyori_Hiyori_m06`，停止 walking 后同一实例恢复静止并成功取得 `certified-motion` 准入，动作自然完成后姿态、准入、租约和 cleanup 均收束；独立 test-exit 驱动验证动作中取消与安全恢复。该证据不覆盖认证动作 Player timeout、真实拖拽 handoff、Renderer 重建或拖拽租约的真实 OS 输入验收。

2026-09-21 拖拽与桌面物理生命周期收束：`drag-response` 已登记为 `InputLeaseOnly`，`DragHandler` 在正常释放、失焦、禁用、销毁和退出路径释放租约，`Live2DRenderer.SafeRecoverExternalActions` 也主动调用拖拽恢复入口；`DesktopPet` 在系统挂起和重复 Pause 时释放物理租约、取消旧 Resume 调用，并在 shutdown 后拒绝延迟 Resume。新鲜隔离 Player 的 idle lease、desktop physics、模拟拖拽和认证 handoff 均通过；真实 OS 鼠标、Renderer 重建、Windows 关机/注销、资源级并行和完整 PoseState 仍未验收。
- 2026-09-20 生命状态 Attention 只读摘要：`@@sim:life-state` 仅输出 `AttentionTarget` 与其来源/置信度/原因的脱敏字段；Attention 仍只是 LifeState 的字符串目标和 metadata，不包含坐标、强度或主动策略，也不获得 Live2D 写入权。EditMode TTL 边界与当前源码隔离 Player 查询均通过。详见 [统一生命控制闭环 Phase A](../truth/unified-life-control-loop-phase-a.md)。

- 2026-09-25 首条项目自有认证点头技能 `acknowledge_nod` 已完成垂直生命周期验证：固定 `ParamAngleY` 两次轻微点头曲线（2 秒、`0→8→0→6→0`）经 `certified-motion` 单租约、`EmbodiedRuntimeAdmission`、单个 `BehaviorIntent`、姿态恢复和终态写回；新鲜隔离 Player 已验证 `Executing/Active → Completed`、取消 `Cancelled`、测试超时 `Expired`、走路租约冲突拒绝和确定性自然语言隐藏路由。该证据不等于真人/双模型视觉自然度认证，`LlmExposed` 仍为 `false`。详见 [L3 acknowledge_nod 认证具身技能](../truth/l3-acknowledge-nod-certification.md)。

### 2.1 ActionAgent 文件清单（15 个 .cs）

| 文件 | 职责 |
|------|------|
| `MotionAgent.cs` | 自主动作决策引擎（tick 驱动） |
| `MotionPlanner.cs` | 10 模板 + 6 曲线 + 3 阶段 |
| `MotionTranslator.cs` | LLM 自然语言→关键帧（10 规则 + 10 特殊模式） |
| `MotionGenerator.cs` | 协程插值播放；`GenerateMotionTool` 先取得 `Live2DRenderer` 的 `GeneratedMotion` 统一输入租约，再执行 Renderer 交接；租约拒绝不会停止当前表情，成功取得租约后的交接与播放由同一 `finally` 释放。`MotionAgent`、`VisionMotionVerifier` 等其他调用者也必须遵守统一输入租约边界；本次证据只覆盖隔离测试下的接管顺序与释放，不扩展生产语义技能认证 |
| `MotionMemoryManager.cs` | 闭环学习核心 |
| `DualModelValidator.cs` | GLM-4V 拼图评分（**单模型**，Qwen-VL 已删） |
| `VisionMotionVerifier.cs` | GLM-4V 视觉验证（10 测试序列） |
| `SafetyValidator.cs` | 参数安全校验 |
| `PersonalityManager.cs` | 人格演化 |
| `EmotionState.cs` | 情绪模型 |
| `IdleActionScheduler.cs` | 空闲动作调度 |
| `MotionVerifier.cs` | 参数一致性校验 |
| `LocalLLMClient.cs` | Ollama 本地决策回退 |
| `GpuLoadMonitor.cs` | GPU 负载检测 |
| `ActionReferenceManager.cs` | 动作引用管理 |

> N39 已删除：`AutoMotionCollector.cs` 死代码（文件 + meta + 自动添加逻辑一并移除）。

### 2.2 决策循环

```
MotionAgent tick (High 4s / Med 8s / Low 15s / Sleep 30s)
  → ShouldDecide (密度/空闲/专注检测)
  → GatherContext (宠物状态/情绪/时间/用户活动)
  → DecideWithLLM / FallbackDecide (Ollama 失败≤3 次回退概率)
    → ExecuteDecision → 动作/表情/等待
```

> N39 BUG-1 修复：`IsSleepTime()` 按真实凌晨 1~7 点判断（`testMode` 下跳过）。

### 2.3 MotionTranslator（自然语言 → 关键帧）

- DeepSeek API，temp=0.3
- **10 条通用规则 + 10 种 SPECIAL PATTERNS**（9 种独特姿势，捂脸出现两次）
- 身体分组 Schema：HEAD / EYES / BROWS / MOUTH / ARMS / HANDS / FINGERS / LEGS / BODY
- 参数富化：自动补全关联肢体
- VERIFIED FEEDBACK：上次失败案例自动反馈给 LLM（MotionMemory 反例 TOP-3）
- N40 T2：body schema 按描述关键词裁剪部位（~16k→~5k tokens）

### 2.4 MotionPlanner（硬编码模板）

- 10 种模板：挥手 / 点头 / 摇头 / 鞠躬 / 伸懒腰 / 叉腰 / 捂脸 / 指 / 招手 / 合十
- 6 种插值曲线（`InterpolationType`）：**Linear / Smooth / EaseOut / EaseIn / Hold / Bounce**
- 3 阶段计划：淡入 → 保持 → 回归
- 6 种表情模板（happy/sad 等）

### 2.5 闭环验证体系（完整闭环）

```
generate_motion → 播放动作 → 截图 (20/40/60/80%)
  → 2×2 拼图 (存 glm_collages/, 上限 50)
  → GLM-4V 评分 (1-5, passThreshold=3)
  → 写入 MotionMemory
  → 下次生成参考高分案例 (TOP-3)
  → VERIFIED FEEDBACK 注入失败案例 (反例 TOP-3)
```

### 2.6 MotionMemoryManager 参数

| 机制 | 参数 |
|------|------|
| 容量 | 30 条（高分覆盖低分） |
| 淘汰 | 最低分 / 最久远 |
| 负反馈 | ≤2 分记入反例（最多 10 条） |
| 无望检测 | ≥5 次且最高分≤2 优先淘汰 |
| 冷却 | 120s 防复读 |

### 2.7 验证等级与通过标准

| 等级 | 定义 | 判定方法 |
|------|------|---------|
| PASS ✨ | 动作可被肉眼识别且符合语义 | 人类观察 + GLM-4V 2×2 拼图 |
| PASS ✅ | 参数序列物理合理 | 自动校验（范围/对称/平滑） |
| FAIL ❌ | 越界/抖动/不符合语义 | 自动校验 |

通过标准：🥇 完全通过（自动全达标 + 人类平均 ≥4）/ 🥈 基本通过（≥80% + 平均 ≥3）/ 🥉 需改进（≥60%）/ ❌ 未通过（<60% 或有崩溃）

### 2.8 空闲动作

9 种 JSON 配置驱动（id 1--9：歪头 / 微笑 / 挑眉 / 星辉* / 伸懒腰 / 委屈 / 法阵* / 害羞 / 困惑；*为硬编码特效）。7 种普通动作使用语义参数键，由 `Live2DParameterMapper` 写入；调度器用 Newtonsoft.Json 读取字典目标并复用逐帧目标缓冲。天气/时段动态调整权重：夜晚微笑×0.3 / 雨哭×1.8 / 雪微笑×1.5；冷却系统防复读。

#### 3D 自主栖息与姿态续接

- `CompanionUtility.BeginPresence` 根据当前驱动从站立思考、静观与坐歇选择开场，并为活动取样驻留时间。继续使用现有走位预算和用户抢占。
- `IdlePostureVariation` 在驻留时取样短动作的方向、强度、时长和安静间隔。悬腿摆动限于坐歇，坐姿换重心可以留在新的支撑侧。扶撑时，端详或轻晃由另一侧执行。屏幕观察、用户回应或专注模式接管时，正在发生的短动作平滑收住。
- 站立停留也保留调整后的手位与重心。观察时由当前手位决定前臂抬起多少，另一只手根据抬起的肘部位置逐步转为托扶。重心移动量取决于当前双脚间距，双腿解算保留各自的踝部位置和鞋底朝向。走位接管前，重心平滑还原到原站姿。
- `PerchPoseSource` 将变化叠在当前栖息姿态上。眼动仍经 `FuXuanLookAtController`，外部视线目标有优先权。思考时的表情随注视变化，眨眼沿用微生命层。坐姿衣料投影允许跟随下垂，入坐及起身阶段降低丝带惯性，身体的接触标签继续由姿态和交接路径提交。
- 自主走位在离开当前姿态前先注视目的地，显式注视保留优先级。`MotionMatchingProvider` 在起步朝向偏差较大时先过转身段。停步先沿行进方向减速，沿选定的停步片段继续至双脚支撑或片段结束，再允许回身。`ActionChunkBridge` 按脚掌自身的前向轴收敛侧翻，保留抬脚尖和蹬地的俯仰。
- 站立中的全身观察先让眼、头对准，再经 `MotionCerebellum` 把当前双脚支撑交给转身动作。坐歇及眼头观察保留现有姿态。回身进入小角度对齐后逐步退出双支撑的转向减速，先回正再归还控制权。
- `PerchAutonomyTests` 使用固定种子覆盖不同开场、无输入时的姿态变化、新支撑的保持，以及外部注意力接管时的让位。

## 三、开发历史迭代

- 2026-09-17：认证技能库新增独立的 `LlmExposed` 白名单。运行时认证不再自动等于 AI 可调用；聊天提示和 `request_body_skill` 均只展示并接受显式公开的语义技能，未公开内部候选保持不可见。

| 版本 | 日期 | 变更 |
|------|------|------|
| N31 | — | 引入 DualModelValidator（名义双模型 Qwen-VL+GLM-4V，拒绝 <2.5 分动作） |
| N34 | 2026-07-07 | SPECIAL PATTERNS 优化：捂脸（arm_mid 升面部）、捂嘴（ONE_HAND + mouth_open_y=0）、叉腰（arm_lower 0.15→≥0.4）、缩团（body_angle_y 弓身前倾）、行礼（body_angle_x→body_angle_y） |
| N37 | 2026-07-13 | 通过率 60%→~70%，平均分 2.7→3.2/5.0 |
| N38 | 2026-08-02 | 代码真相审计：通用规则 11→**10 条**、SPECIAL PATTERNS 12→**10 种**（捂脸重复）；`validation_log.json` 未实现（实际 Debug.Log 输出） |
| N39 | 2026-08-02 | BUG-1 睡眠时段按真实凌晨 1~7 点；BUG-5 DualModelValidator 回调签名 4 参删除恒 0 qwenScore；BUG-7 示例参数改角度制（20~28°）；删除 AutoMotionCollector |
| N40 | 2026-08-08 | T2 body schema 部位裁剪（-70% 请求体）；验证协议结构与历史评分保留 |
| 2026-08-29 | 2026-08-29 | 普通空闲动作迁移到语义参数键；修复 Unity `JsonUtility` 不支持字典目标的问题；复用目标/冷却缓冲并修复 `star_spin.json` 重复尾段；Quick/完整构建、隔离冒烟和 `@@idle:1` 截图闭环通过 |

### 历史成绩（v1 基线 2026-07-07，考官 glm-4.6v）

| ID | 动作 | 基线分 | 优化后(07-13) |
|----|------|--------|---------------|
| T1 | 害羞捂脸 | ⭐⭐ | ⭐⭐⭐ |
| T2 | 挺胸叉腰 | ⭐ | ⭐⭐⭐ |
| T3 | 惊讶捂嘴 | ⭐⭐ | ⭐⭐⭐ |
| T4 | 忧郁远望 | ⭐⭐⭐⭐ | ⭐⭐⭐⭐ |
| T5 | 俏皮眨眼 | — | ⭐⭐（眼不对称仍困难） |
| T6 | 行礼 | ⭐⭐⭐⭐ | ⭐⭐⭐⭐ |
| T7 | 吓到缩团 | ⭐ | ⭐⭐ |
| T8 | 骄傲抬头 | ⭐⭐⭐ | ⭐⭐⭐⭐ |
| T9 | 歪头思考 | ⭐⭐ | ⭐⭐（手托下巴难模拟） |
| T10 | 合十祈祷 | ⭐⭐⭐⭐ | ⭐⭐⭐⭐ |

**总体**: 通过率 60% → ~70%，平均分 2.7 → 3.2/5.0

## 四、编写注意事项

1. **验证协议文档定位**：`embodied-ai-verification.md`（现并入本文档三章）是**验证方法与历史数据存档**，协议结构不因 N39/N40 改变；改 MotionTranslator/SPECIAL PATTERNS/SafetyValidator/MotionPlanner 模板后必须跑回归验证
2. **GLM-4V 是唯一评分模型**：`DualModelValidator.cs` 文件仍叫 Dual 但实际仅 GLM-4V（付费 glm-4.6v，免费 glm-4v-flash 回退），`qwenScore` 恒 0——**不要**为它加回 Qwen 逻辑，除非明确要双模型
3. **验证截图管理**：2×2 拼图存 `glm_collages/` 上限 50 张，超限需清理
4. **`validation_log.json` 不存在**：早期文档声称写入该文件，代码未实现——验证报告经 `Debug.Log` 输出，不要找这个文件
5. **行走循环研究未落地**：`walk_cycle_research.md`（Animator Island / 《动画师生存手册》理论）是纯研究笔记，Live2D 模型无腿部参数，不能把它当作 AI 生成的腿部走路能力；但 `DesktopPet` 已有独立的地面状态机，会做真实横向位移并由渲染器提供身体步态。当前采用用户确认的原始节奏：24px/s、单次移动 2–4 秒、静止 6–15 秒；设置页保存的仅是任务权重，不覆盖这组默认节奏。
6. **验证运行方式**：聊天输入 `\verify` 运行完整验证套件，或输入动作描述（如"害羞地捂脸"）触发自动播放+验证
7. **测试模式**：验证套件涉及 GLM 截图与 Memory 写入，测试须开 `.test_mode` 防污染 MotionMemory 高分/反例
8. **动作时冻结行走**：动作播放期间调用 `_pet.Pause/Resume()` 防冲突，勿在动作中修改物理状态

### AI 动作与走路交接修复（2026-08-22）

- `MotionAgent` 的参数动作/复合动作统一经过 AI 动作交接：先锁定地面移动并暂停宠物，再启用 `Live2DRenderer` AI 控制锁；动作结束按相反顺序恢复。
- `Live2DRenderer.Update/LateUpdate` 在 AI 控制锁期间不再补写走路淡出帧，避免动作第一帧被走路姿态覆盖，减少身体与后发丝的卡顿。
- 释放 AI 锁后保留既有走路淡入机制，让物理系统从稳定中性姿态恢复到走路姿态，而不是在同一帧叠加两套参数。
- 验证：`build.ps1 -Quick` 和隔离运行冒烟测试通过；动作视觉连续性仍需用户在真实 Live2D 窗口中复核。

### 外部动作参考边界（2026-09-18）

- 外部 `.motion3.json` 不可直接移植为符玄动作：官方样例离线审计中，78 个动作没有一个实现参数完全覆盖，且有 2,376 条未匹配曲线与 720 个范围钳制采样点。
- 可用 `scripts/live2d-probe/extract_motion_features.cjs` 将本地外部动作提取为只读 `l3-motion-feature-packet/v1`，仅供节奏、相位和高层运动方向参考；它不生成候选曲线、不建立符玄参数映射。
- 从特征参考到候选动作仍必须遵循已批准的 `guides/approved/external-motion-reference-retargeting.md`，经能力约束、认证完整性和人工验收后才可进入运行时。
- 首个受约束重定向计划以官方 Hiyori `m07` 建立了“单臂抬起—短暂停顿—回落”的归一化时间参考，但保持 `NeedsEvidence` 与 `targetParameterMapping=unassigned`；它不等同于招手或新增认证动作。

### 招手组合能力普查（2026-09-18）

- 隔离 Live2DProbe 已确认：抬臂 `Param94`、腕部候选 `Param99` 与手型候选 `Param92` 可以同帧组合、三轮后稳定复位；这只证明制作候选的底层通道，不是“招手”认证。
- 普通手指 `Param102`、手指旋转 `Param110` 及单眼/口型候选的单参数正面变化较弱，不能在未经组合与人工观看的情况下赋予友好招手语义。静态映射中的范围还与运行时范围存在不一致，后续必须采用运行时范围。
- 后续顺序固定为：离线候选（准备→抬臂→定向手型→至少两次小幅腕部往返→表情→回落）→ 隔离真机完整人工观看 → 再决定是否认证；候选始终不向 LLM 暴露。详见 [L3 招手组合能力普查](../truth/l3-wave-composite-capability-census.md)。
