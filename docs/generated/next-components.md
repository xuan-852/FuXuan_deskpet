# NextFlow 组件与写权地图

由 [catalog.py](../../scripts/governance/catalog.py) 生成。当前 [装配清单](../../code/desktop_unity/Assets/StreamingAssets/Profiles/nextflow.yaml) 包含 122 项、126 个具名输出、9 个阶段。按编译后的拓扑顺序列出。[静态接线](../../scripts/governance/catalog.json) 仅含报告中的结构字段。[职责说明](../../scripts/governance/catalog-roles.json) 由开发者维护。各端口在本图仅允许所在行的提供者写入。

## 先找决策者和执行者

- **活动选择**　[FxNextResident](../../code/desktop_unity/Assets/Scripts/FxNextResident.cs) 按外层清单生成 [ResidentProfile](../../FuXuanNext/Host/Core/ResidentProfile.cs)。`planner.next` 交由内图 `live.policy51` 做选择，活动历史由 [ActivityLedger](../../FuXuanNext/Components/Selection/ActivityLedger.cs) 维护。`live.evidence` 核对上次派发的许可和后续观测。`live.submit` 只能提案。
- **估价与执行**　8 项候选通过 `/activities/bids` 估价。改动造物意愿时查内图 `ability.stars48`。外层同名提供者保留执行目录、能力键及旧策略兼容，单改旧 `Craft.Offer` 无法改变 Next 估价。`plan.activity47` 与 [Model3DRenderer.Activity47](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.Activity47.cs) 负责执行适配。
- **否决与移动**　[Adapter](../../FuXuanNext/Components/WorkHost/Adapter.cs) 连接 [Workspace](../../FuXuanNext/Components/Workspace/Workspace.cs)。[FxPlan](../../code/desktop_unity/Assets/Scripts/FxPlan.cs) 限制自主移动，[Model3DRenderer.PlanFlow](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.PlanFlow.cs) 负责工作区准入和让位流程。用下一拍实际反馈判断结果。
- **身体写权**　`motion.flow51` 接入 M17。常规姿态层依次作用于草稿。三项 `pose/extra/*` 提案由 [FxBody51](../../code/desktop_unity/Assets/Scripts/FxBody51.cs) 按权限合并。[BodyPoseCommit](../../code/desktop_unity/Assets/Scripts/Model3D/BodyPoseCommit.cs) 唯一提交，`body.commit51` 登记呈现。装入角色工厂不能证明某一角色或动作已启用。
- **服务边界**　动作与观察组件无工具调用权。工具由会话入口、审批和服务权限共同约束。存储权威见[工程约束](../governance/AGENT_CONSTRAINTS.md)。

## 内图读写关系

下表从 Next 组件的显式端口声明提取。左列是宿主角色，第二列是角色选择的内图提供者。`planner.continuous51` 在此对应 Next 内图的 Selector。上拍输入仅接受曾成功派发的提案。内图端口不计入外层具名输出数。

| 清单角色 | 内图导出 | 读取 | 提供 |
| --- | --- | --- | --- |
| `live.facts` | `live.facts` | 宿主采样 | `/host/observed` (ResidentObservation) |
| `live.project` | `live.project` | `/host/observed` | `/local/activity` (ActivitySample) |
| `live.evidence` | `live.evidence` | `/host/observed`<br>`/local/activity`<br>上拍 `/host/permit` | `/activities/frame` (ActivityFrame) |
| `live.policy51` | `planner.continuous51` | 按键查询 `/activities/bids`<br>`/activities/frame` | `/activities/decision` (ActivityDecision) |
| `live.submit` | `live.submit` | `/host/observed`<br>`/activities/frame`<br>`/activities/decision` | `/host/permit` (ResidentPermit) |

## 外层装配与复核

输入列列出上游组件，`?` 表示可选。下游由输入反查。`—` 表示无显式连线，宿主回调、跨阶段快照和内图调用另查源码。◆ 是引擎报告的 boundary 标记。Startup 也可登记运行时工厂，不代表仅执行一次业务。表中不包含用户活动、运行次数和效果判断。

- 离线核对使用 `python -B scripts/governance/catalog.py --check`。附加 `--report <报告>` 比对实机静态接线。新鲜度、构建身份和使用效果须[单独核验](../modules/component-runtime.md)。
- 调整装配后用同一构建的隔离报告执行 `python -B scripts/governance/catalog.py --update --report <报告>`，逐项评审端口和职责变化。仅更新源码导航时使用 `--write`。禁止手改生成表。

### Startup · 75

| 组件 | 职责 | 上游 | 输出写权 | 下游 | 源码入口 |
| --- | --- | --- | --- | --- | --- |
| `PerformanceMonitor` ◆ | 性能采样 | — | `unity/PerformanceMonitor` | — | [PerformanceMonitor](../../code/desktop_unity/Assets/Scripts/PerformanceMonitor.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `MotionMemoryManager` ◆ | 运动记忆 | — | `unity/MotionMemoryManager` | ChatManager | [MotionMemoryManager](../../code/desktop_unity/Assets/Scripts/Live2DFramework/ActionAgent/MotionMemoryManager.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `chat.context` | 对话上下文筛选 | — | `chat/context` | services.authority51<br>ChatManager | [FxServicePolicies](../../code/desktop_unity/Assets/Scripts/FxServicePolicies.cs) |
| `tools.selection` | 工具筛选 | — | `tools/selection` | services.authority51<br>ToolCallInvoker | [FxServicePolicies](../../code/desktop_unity/Assets/Scripts/FxServicePolicies.cs) |
| `services.authority51` | 服务权限绑定 | chat.context<br>tools.selection | `services/authority` | Model3DRenderer<br>ReminderManager<br>ServerPollService<br>IdleChatGenerator<br>ChatManager | [FxServiceAuthority51](../../code/desktop_unity/Assets/Scripts/FxServiceAuthority51.cs) |
| `runtime.readiness` | 运行就绪策略 | — | `runtime/readiness` | RightPanel | [FxServicePolicies](../../code/desktop_unity/Assets/Scripts/FxServicePolicies.cs) |
| `ui.projects46` | 项目委托面板 | — | `ui/project-delegation` | — | [Model3DRenderer.R46](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.R46.cs) |
| `memory.rank` | 记忆排序 | — | `memory/rank` | PetMemory | [FxServicePolicies](../../code/desktop_unity/Assets/Scripts/FxServicePolicies.cs) |
| `tasks.rank` | 任务排序 | — | `tasks/rank` | TaskTrajectoryManager | [FxServicePolicies](../../code/desktop_unity/Assets/Scripts/FxServicePolicies.cs) |
| `bridge.transport` | 桥接传输 | — | `bridge/transport` | ChatManager | [FxServicePolicies](../../code/desktop_unity/Assets/Scripts/FxServicePolicies.cs) |
| `avatar.expression` ◆ | 角色表情 | — | `avatar/FuXuanExpressionController` | — | [FuXuanExpressionController](../../code/desktop_unity/Assets/Scripts/Model3D/FuXuanExpressionController.cs)<br>挂载 [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `avatar.look` ◆ | 角色视线控制 | — | `avatar/FuXuanLookAtController` | — | [FuXuanLookAtController](../../code/desktop_unity/Assets/Scripts/Model3D/FuXuanLookAtController.cs)<br>挂载 [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `avatar.procedural` ◆ | 程序运动 | — | `avatar/FuXuanProceduralMotion` | — | [FuXuanProceduralMotion](../../code/desktop_unity/Assets/Scripts/Model3D/FuXuanProceduralMotion.cs)<br>挂载 [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `avatar.director` ◆ | 角色动作调度 | — | `avatar/FuXuanMotionDirector` | — | [FuXuanMotionDirector](../../code/desktop_unity/Assets/Scripts/Model3D/FuXuanMotionDirector.cs)<br>挂载 [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `avatar.cloth` ◆ | 发袖弹性 | — | `avatar/FuXuanSpringBone` | — | [FuXuanSpringBone](../../code/desktop_unity/Assets/Scripts/Model3D/FuXuanSpringBone.cs)<br>挂载 [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `avatar.micro` ◆ | 微动层 | — | `avatar/MicroLifeLayer` | — | [MicroLifeLayer](../../code/desktop_unity/Assets/Scripts/Core/M1/MicroLifeLayer.cs)<br>挂载 [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `avatar.synergy` ◆ | 动作协同 | — | `avatar/MotionSynergyLayer` | — | [MotionSynergyLayer](../../code/desktop_unity/Assets/Scripts/Model3D/MotionSynergyLayer.cs)<br>挂载 [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `avatar.dialogue` ◆ | 对话表情 | — | `avatar/DialogueFace` | — | [DialogueFace](../../code/desktop_unity/Assets/Scripts/Core/M2/DialogueFace.cs)<br>挂载 [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `avatar.support` ◆ | 脚部支撑 | — | `avatar/ObservationFootSupport` | — | [ObservationFootSupport](../../code/desktop_unity/Assets/Scripts/Core/M2/ObservationFootSupport.cs)<br>挂载 [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `avatar.boundary` ◆ | 边缘倚靠 | — | `avatar/BoundaryLean` | — | [BoundaryLean](../../code/desktop_unity/Assets/Scripts/Core/M3/BoundaryLean.cs)<br>挂载 [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `avatar.soul` ◆ | 灵魂身体表现层 | — | `avatar/SoulBodyLayer` | — | [SoulBodyLayer](../../code/desktop_unity/Assets/Scripts/Soul/SoulBodyLayer.cs)<br>挂载 [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `avatar.overlay` ◆ | 原生覆盖窗口 | — | `avatar/NativeLive2DOverlay` | — | [NativeLive2DOverlay](../../code/desktop_unity/Assets/Scripts/NativeLive2DOverlay.cs)<br>挂载 [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `avatar.cerebellum` | 运动小脑工厂 | — | `avatar/cerebellum` | — | [FxAvatar](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) |
| `pose.source` | 源姿态写入工作帧 | — | `pose/source` | — | [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.contemplate48` | 仪态提案 | — | `pose/extra/poise` | body.coordinator52 | [R48Contemplate](../../code/desktop_unity/Assets/Scripts/R48Contemplate.cs) |
| `pose.gather44` | 伸手提案 | — | `pose/extra/brush39` | body.coordinator52 | [R44Gather](../../code/desktop_unity/Assets/Scripts/R44Gather.cs) |
| `pose.near42` | 注视提案 | — | `pose/extra/fixation` | body.coordinator52 | [R42Sight](../../code/desktop_unity/Assets/Scripts/R42Sight.cs) |
| `body.coordinator52` ◆ | 身体交接与提案合并 | pose.contemplate48<br>pose.gather44<br>pose.near42 | `body/coordination` | body.commit51 | [R52ArmSolver](../../code/desktop_unity/Assets/Scripts/R52ArmSolver.cs) |
| `pose.gaze` | 视线层 | — | `pose/layer/Gaze` | — | 接入 [Model3DRenderer](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.microlife` | 微动层 | — | `pose/layer/MicroLife` | — | 接入 [Model3DRenderer](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.synergy` | 协同层 | — | `pose/layer/Synergy` | — | 接入 [Model3DRenderer](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.garment` | 衣物适配层 | — | `pose/layer/Garment` | — | 接入 [Model3DRenderer.M17](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.M17.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.stance` | 站姿层 | — | `pose/layer/Stance` | — | 接入 [Model3DRenderer.M17](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.M17.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `body.bearing37` | 静态仪态策略 | — | `body/rest-bearing` | — | [Model3DRenderer.R37Bearing](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.R37Bearing.cs) |
| `pose.proximity` | 近距离接触层 | — | `pose/layer/Proximity` | — | 接入 [Model3DRenderer.M18Object](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.M18Object.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.footsupport` | 足底支撑层 | — | `pose/layer/FootSupport` | — | 接入 [Model3DRenderer.ScreenAttention](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.ScreenAttention.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.boundarylean` | 边缘倚靠层 | — | `pose/layer/BoundaryLean` | — | 接入 [Model3DRenderer.Stage](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.Stage.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.soul` | 灵魂表现层 | — | `pose/layer/Soul` | — | 接入 [Model3DRenderer.Soul](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.Soul.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.seat` | 坐姿层 | — | `pose/layer/Seat` | — | 接入 [Model3DRenderer.RoomSeat](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.RoomSeat.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.reply` | 回应层 | — | `pose/layer/Reply` | — | 接入 [Model3DRenderer.ReplyLook](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.ReplyLook.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.reading` | 阅读层 | — | `pose/layer/Reading` | — | 接入 [Model3DRenderer.Reading](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.Reading.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.stararray` | 星阵层 | — | `pose/layer/StarArray` | — | 接入 [Model3DRenderer.StarArray](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.StarArray.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.glance` | 扫视层 | — | `pose/layer/Glance` | — | 接入 [Model3DRenderer.Glance](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.Glance.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `pose.firststar` | 第一颗星表现层 | — | `pose/layer/FirstStar` | — | 接入 [FirstStarBody](../../code/desktop_unity/Assets/Scripts/Model3D/FirstStarBody.cs)<br>工厂 [FxPose](../../code/desktop_unity/Assets/Scripts/FxPose.cs) |
| `surface.retained52` | 显示范围变化时保持角色窗口 | — | `presentation/retain-actor-window` | — | [FxContinuity52](../../code/desktop_unity/Assets/Scripts/FxContinuity52.cs) |
| `sensor.stage49` | 桌面采样工厂 | — | `desktop/sensor-factory` | sense.desktop | [StageSense49](../../code/desktop_unity/Assets/Scripts/Core/M4/StageSense49.cs) |
| `continuity.space49` | 空间与行程连续性 | — | `life/continuity-factory` | — | [FxActivity49](../../code/desktop_unity/Assets/Scripts/FxActivity49.cs) |
| `hands.r33` | 手部引导策略 | — | `body/hand-policy` | — | [FxRuntime.Daily](../../code/desktop_unity/Assets/Scripts/FxRuntime.Daily.cs) |
| `attention.context51` | 跨来源注意力 | — | `attention/shared-factory` | — | [R51Attention](../../code/desktop_unity/Assets/Scripts/R51Attention.cs) |
| `workspace.next` | 工作区预留与通行评估 | — | `desktop/clearance` | — | [FxNextWorkspace](../../code/desktop_unity/Assets/Scripts/FxNextWorkspace.cs) |
| `ability.cover47` | 掩口 | — | `activity/offer/cover` | opportunity.collect47 | 估价 [Offers](../../FuXuanNext/Components/Activities/Offers.cs)<br>外层登记 [FxActivity47](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) |
| `ability.room48` | 移动 | — | `activity/offer/move` | opportunity.collect47 | 估价 [Offers](../../FuXuanNext/Components/Activities/Offers.cs)<br>外层登记 [FxActivity48](../../code/desktop_unity/Assets/Scripts/FxActivity48.cs) |
| `ability.observe47` | 观察 | — | `activity/offer/observe` | opportunity.collect47 | 估价 [Offers](../../FuXuanNext/Components/Activities/Offers.cs)<br>外层登记 [FxActivity47](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) |
| `ability.quiet47` | 安静 | — | `activity/offer/quiet` | opportunity.collect47 | 估价 [Offers](../../FuXuanNext/Components/Activities/Offers.cs)<br>外层登记 [FxActivity47](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) |
| `ability.rest47` | 休息 | — | `activity/offer/rest` | opportunity.collect47 | 估价 [Offers](../../FuXuanNext/Components/Activities/Offers.cs)<br>外层登记 [FxActivity47](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) |
| `ability.stars48` | 星光造物 | — | `activity/offer/starlight` | opportunity.collect47 | 估价 [Offers](../../FuXuanNext/Components/Activities/Offers.cs)<br>外层登记 [FxActivity48](../../code/desktop_unity/Assets/Scripts/FxActivity48.cs) |
| `ability.stretch47` | 舒展 | — | `activity/offer/stretch` | opportunity.collect47 | 估价 [Offers](../../FuXuanNext/Components/Activities/Offers.cs)<br>外层登记 [FxActivity47](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) |
| `ability.ponder48` | 托腮 | — | `activity/offer/support` | opportunity.collect47 | 估价 [Offers](../../FuXuanNext/Components/Activities/Offers.cs)<br>外层登记 [FxActivity48](../../code/desktop_unity/Assets/Scripts/FxActivity48.cs) |
| `opportunity.collect47` | 聚合已装配活动 | ability.cover47<br>ability.room48<br>ability.observe47<br>ability.quiet47<br>ability.rest47<br>ability.stars48<br>ability.stretch47<br>ability.ponder48 | `activity/abilities` | planner.next | [FxActivity47](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) |
| `live.facts` | 接收观测 | — | `next/source` | planner.next | 内图 [Resident](../../FuXuanNext/Components/Embodied/Resident.cs)<br>映射 [FxNextResident](../../code/desktop_unity/Assets/Scripts/FxNextResident.cs) |
| `live.project` | 投影活动输入 | — | `next/project` | planner.next | 内图 [Resident](../../FuXuanNext/Components/Embodied/Resident.cs)<br>映射 [FxNextResident](../../code/desktop_unity/Assets/Scripts/FxNextResident.cs) |
| `live.evidence` | 核销上一拍派发结果 | — | `next/feedback` | planner.next | 内图 [Resident](../../FuXuanNext/Components/Embodied/Resident.cs)<br>映射 [FxNextResident](../../code/desktop_unity/Assets/Scripts/FxNextResident.cs) |
| `live.policy51` | 活动选择与续接 | — | `next/policy` | planner.next | 内图 [Selector](../../FuXuanNext/Components/Selection/Selector.cs)<br>映射 [FxNextResident](../../code/desktop_unity/Assets/Scripts/FxNextResident.cs) |
| `live.submit` | 提交活动许可提案 | — | `next/submit` | planner.next | 内图 [Resident](../../FuXuanNext/Components/Embodied/Resident.cs)<br>映射 [FxNextResident](../../code/desktop_unity/Assets/Scripts/FxNextResident.cs) |
| `executor.phased` | 启用九阶段调度 | — | `machine/phase-clock` | planner.next | [FxGraph.Next](../../code/desktop_unity/Assets/Scripts/FxGraph.Next.cs) |
| `planner.next` | 持有活动决定权 | opportunity.collect47<br>live.facts<br>live.project<br>live.evidence<br>live.policy51<br>live.submit<br>executor.phased | `self/strategy`<br>`self/soul-owner`<br>`activity/owner`<br>`activity/enabled` | resident.decide<br>plan.activity47 | [FxNextResident](../../code/desktop_unity/Assets/Scripts/FxNextResident.cs) |
| `observer.none` | 关闭旁观策略 | — | `self/shadow` | resident.decide | [FxRuntime.Daily](../../code/desktop_unity/Assets/Scripts/FxRuntime.Daily.cs) |
| `stage.exhibit49` | 展示侧选择 | — | `stage/exhibit-side` | — | [FxExhibit49](../../code/desktop_unity/Assets/Scripts/FxExhibit49.cs) |
| `ink.inertia52` | 造物余光与转动惯性 | — | `trial/ink41` | — | [FxContinuity52](../../code/desktop_unity/Assets/Scripts/FxContinuity52.cs) |
| `notice.resume44` | 注意力接续 | — | `trial/attention41` | — | [R44Return](../../code/desktop_unity/Assets/Scripts/R44Return.cs) |
| `life.extension37` | 自主行为扩展策略 | — | `life/extension-policy` | — | [Model3DRenderer.R37Extension](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.R37Extension.cs) |
| `motion.flow51` | 运动后端工厂 | — | `motion/worker` | motion.startup50<br>health.startup50<br>body.submit | [FxMotor51](../../code/desktop_unity/Assets/Scripts/Core/M4/FxMotor51.cs) |
| `motion.recovery48` | 运动恢复策略 | — | `motion/recovery` | — | [R48Recovery](../../code/desktop_unity/Assets/Scripts/Core/M4/R48Recovery.cs) |
| `motion.startup50` | 运动启动策略 | motion.flow51 | `motion/startup` | — | [Startup50](../../code/desktop_unity/Assets/Scripts/Core/M4/Startup50.cs) |
| `health.startup50` | 启动健康检查 | motion.flow51 | `health/startup` | — | [StartupHealth50](../../code/desktop_unity/Assets/Scripts/Core/M4/StartupHealth50.cs) |

### Window · 3

| 组件 | 职责 | 上游 | 输出写权 | 下游 | 源码入口 |
| --- | --- | --- | --- | --- | --- |
| `WindowOverlay` ◆ | 桌面覆盖窗口 | — | `unity/WindowOverlay` | — | [WindowOverlay](../../code/desktop_unity/Assets/Scripts/WindowOverlay.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `MainThreadDispatcher` ◆ | 主线程分发 | — | `unity/MainThreadDispatcher` | — | [MainThreadDispatcher](../../code/desktop_unity/Assets/Scripts/MainThreadDispatcher.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `SystemTrayManager` ◆ | 系统托盘 | — | `unity/SystemTrayManager` | — | [SystemTrayManager](../../code/desktop_unity/Assets/Scripts/SystemTrayManager.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |

### Services · 28

| 组件 | 职责 | 上游 | 输出写权 | 下游 | 源码入口 |
| --- | --- | --- | --- | --- | --- |
| `DragHandler` ◆ | 拖动交互 | — | `unity/DragHandler` | HybridRenderer | [DragHandler](../../code/desktop_unity/Assets/Scripts/DragHandler.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `AttentionReactionAdapter` ◆ | 注意反应适配 | — | `unity/AttentionReactionAdapter` | HybridRenderer | [AttentionReactionAdapter](../../code/desktop_unity/Assets/Scripts/Embodied/AttentionReactionAdapter.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `Live2DRenderer` ◆ | 二维角色渲染 | — | `unity/Live2DRenderer` | HybridRenderer | [Live2DRenderer](../../code/desktop_unity/Assets/Scripts/Live2DRenderer.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `Model3DRenderer` ◆ | 三维角色宿主 | services.authority51? | `unity/Model3DRenderer` | HybridRenderer | [Model3DRenderer](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `HybridRenderer` ◆ | 混合渲染选择 | DragHandler<br>AttentionReactionAdapter<br>Live2DRenderer?<br>Model3DRenderer? | `unity/HybridRenderer` | RightPanel<br>MotionAgent<br>ChatManager | [HybridRenderer](../../code/desktop_unity/Assets/Scripts/HybridRenderer.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `RightPanel` ◆ | 侧面板 | HybridRenderer<br>runtime.readiness? | `unity/RightPanel` | — | [RightPanel](../../code/desktop_unity/Assets/Scripts/RightPanel.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `TimeWeatherController` ◆ | 时间气象 | — | `unity/TimeWeatherController` | — | [TimeWeatherController](../../code/desktop_unity/Assets/Scripts/TimeWeatherController.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `ReminderManager` ◆ | 提醒 | services.authority51? | `unity/ReminderManager` | — | [ReminderManager](../../code/desktop_unity/Assets/Scripts/ReminderManager.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `PreferencesManager` ◆ | 偏好 | — | `unity/PreferencesManager` | ChatManager | [PreferencesManager](../../code/desktop_unity/Assets/Scripts/PreferencesManager.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `TaskTemplateManager` ◆ | 任务模板 | — | `unity/TaskTemplateManager` | ChatManager | [TaskTemplateManager](../../code/desktop_unity/Assets/Scripts/TaskTemplateManager.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `ServerPollService` ◆ | 服务轮询 | services.authority51? | `unity/ServerPollService` | — | [ServerPollService](../../code/desktop_unity/Assets/Scripts/ServerPollService.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `ChatBubble` ◆ | 聊天气泡 | — | `unity/ChatBubble` | IdleChatGenerator<br>ChatManager | [ChatBubble](../../code/desktop_unity/Assets/Scripts/ChatBubble.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `IdleChatGenerator` ◆ | 空闲对话 | ChatBubble<br>services.authority51? | `unity/IdleChatGenerator` | — | [IdleChatGenerator](../../code/desktop_unity/Assets/Scripts/IdleChatGenerator.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `ActivityTracker` ◆ | 活动记录 | — | `unity/ActivityTracker` | ChatManager | [ActivityTracker](../../code/desktop_unity/Assets/Scripts/ActivityTracker.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `PetConfig` ◆ | 桌宠配置 | — | `unity/PetConfig` | ChatManager | [PetConfig](../../code/desktop_unity/Assets/Scripts/PetConfig.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `PetMemory` ◆ | 本地记忆 | memory.rank? | `unity/PetMemory` | TaskTrajectoryManager<br>ChatManager | [PetMemory](../../code/desktop_unity/Assets/Scripts/PetMemory.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `PersonalityManager` ◆ | 人格 | — | `unity/PersonalityManager` | MotionAgent<br>ChatManager | [PersonalityManager](../../code/desktop_unity/Assets/Scripts/Live2DFramework/ActionAgent/PersonalityManager.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `KnowledgeBaseManager` ◆ | 知识库 | — | `unity/KnowledgeBaseManager` | ChatManager | [KnowledgeBaseManager](../../code/desktop_unity/Assets/Scripts/KnowledgeBaseManager.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `LocalLLMAgentService` ◆ | 本地模型服务 | — | `unity/LocalLLMAgentService` | ChatManager | [LocalLLMAgentService](../../code/desktop_unity/Assets/Scripts/LocalLLMAgentService.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `TaskTrajectoryManager` ◆ | 任务轨迹 | PetMemory<br>tasks.rank? | `unity/TaskTrajectoryManager` | ChatManager | [TaskTrajectoryManager](../../code/desktop_unity/Assets/Scripts/TaskTrajectoryManager.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `MotionAgent` ◆ | 动作代理 | HybridRenderer<br>PersonalityManager | `unity/MotionAgent` | ChatManager | [MotionAgent](../../code/desktop_unity/Assets/Scripts/Live2DFramework/ActionAgent/MotionAgent.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `ChatManager` ◆ | 对话协调 | ActivityTracker<br>PetConfig<br>PetMemory<br>PersonalityManager<br>KnowledgeBaseManager<br>LocalLLMAgentService<br>ChatBubble<br>TaskTrajectoryManager<br>chat.context?<br>HybridRenderer<br>PreferencesManager<br>TaskTemplateManager<br>MotionMemoryManager<br>MotionAgent<br>bridge.transport?<br>services.authority51? | `unity/ChatManager` | ToolCallInvoker<br>AutoChat<br>ProactiveMessageScheduler<br>VisualHeartbeat | [ChatManager](../../code/desktop_unity/Assets/Scripts/ChatManager.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `ToolCallInvoker` ◆ | 工具调用入口 | ChatManager<br>tools.selection? | `unity/ToolCallInvoker` | — | [ToolCallInvoker](../../code/desktop_unity/Assets/Scripts/ToolCallInvoker.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `GpuLoadMonitor` ◆ | 显卡负载 | — | `unity/GpuLoadMonitor` | — | [GpuLoadMonitor](../../code/desktop_unity/Assets/Scripts/Live2DFramework/ActionAgent/GpuLoadMonitor.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `DualModelValidator` ◆ | 双模型校验 | — | `unity/DualModelValidator` | — | [DualModelValidator](../../code/desktop_unity/Assets/Scripts/Live2DFramework/ActionAgent/DualModelValidator.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `AutoChat` ◆ | 自动聊天 | ChatManager | `unity/AutoChat` | — | [AutoChat](../../code/desktop_unity/Assets/Scripts/AutoChat.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `ProactiveMessageScheduler` ◆ | 主动消息调度 | ChatManager | `unity/ProactiveMessageScheduler` | — | [ProactiveMessageScheduler](../../code/desktop_unity/Assets/Scripts/ProactiveMessageScheduler.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |
| `VisualHeartbeat` ◆ | 视觉心跳 | ChatManager | `unity/VisualHeartbeat` | — | [VisualHeartbeat](../../code/desktop_unity/Assets/Scripts/VisualHeartbeat.cs)<br>挂载 [ProductComposition](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) |

### Observe · 1

| 组件 | 职责 | 上游 | 输出写权 | 下游 | 源码入口 |
| --- | --- | --- | --- | --- | --- |
| `sense.desktop` ◆ | 读取桌面观测 | sensor.stage49 | `desktop/sense` | — | [FxRuntime.Daily](../../code/desktop_unity/Assets/Scripts/FxRuntime.Daily.cs) |

### Think · 4

| 组件 | 职责 | 上游 | 输出写权 | 下游 | 源码入口 |
| --- | --- | --- | --- | --- | --- |
| `resident.sample` ◆ | 冻结角色输入 | — | `resident/observed`<br>`resident/instance` | body.feedback<br>world.local<br>resident.decide | [FxRuntime.Machine](../../code/desktop_unity/Assets/Scripts/FxRuntime.Machine.cs) |
| `body.feedback` | 提取身体观测 | resident.sample | `body/measured` | world.local | [FxRuntime.Machine](../../code/desktop_unity/Assets/Scripts/FxRuntime.Machine.cs) |
| `world.local` | 形成局部世界 | resident.sample<br>body.feedback | `world/observation` | resident.decide | [FxRuntime.Machine](../../code/desktop_unity/Assets/Scripts/FxRuntime.Machine.cs) |
| `resident.decide` | 调用已选策略 | world.local<br>planner.next<br>observer.none<br>resident.sample<br>resident.sample | `intent/proposal` | — | [FxRuntime.Machine](../../code/desktop_unity/Assets/Scripts/FxRuntime.Machine.cs) |

### Resolve · 5

| 组件 | 职责 | 上游 | 输出写权 | 下游 | 源码入口 |
| --- | --- | --- | --- | --- | --- |
| `plan.snapshot` ◆ | 冻结规划输入 | — | `plan/snapshot` | plan.activity47<br>plan.workspace<br>plan.locomotion<br>plan.goal | [FxRuntime.PlanFlow](../../code/desktop_unity/Assets/Scripts/FxRuntime.PlanFlow.cs) |
| `plan.activity47` | 将获准活动转为空间目标草案 | plan.snapshot<br>planner.next | `plan/life` | plan.workspace | [FxActivity47](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) |
| `plan.workspace` ◆ | 工作区准入与否决 | plan.snapshot<br>plan.activity47 | `plan/workspace` | plan.locomotion | [FxRuntime.PlanFlow](../../code/desktop_unity/Assets/Scripts/FxRuntime.PlanFlow.cs) |
| `plan.locomotion` ◆ | 移动规划 | plan.snapshot<br>plan.workspace | `plan/locomotion` | plan.goal | [FxRuntime.PlanFlow](../../code/desktop_unity/Assets/Scripts/FxRuntime.PlanFlow.cs) |
| `plan.goal` ◆ | 解析身体目标 | plan.snapshot<br>plan.locomotion | `plan/goal` | — | [FxRuntime.PlanFlow](../../code/desktop_unity/Assets/Scripts/FxRuntime.PlanFlow.cs) |

### Command · 3

| 组件 | 职责 | 上游 | 输出写权 | 下游 | 源码入口 |
| --- | --- | --- | --- | --- | --- |
| `control.goal` ◆ | 接收本拍身体目标 | — | `body/goal` | body.submit | [FxRuntime.Daily](../../code/desktop_unity/Assets/Scripts/FxRuntime.Daily.cs) |
| `body.submit` ◆ | 向运动后端提交 | control.goal<br>motion.flow51 | `body/submitted` | body.receipt | [FxRuntime.Daily](../../code/desktop_unity/Assets/Scripts/FxRuntime.Daily.cs) |
| `body.receipt` ◆ | 生成派发回执 | body.submit | `body/dispatch` | — | [FxRuntime.Machine](../../code/desktop_unity/Assets/Scripts/FxRuntime.Machine.cs) |

### Present · 1

| 组件 | 职责 | 上游 | 输出写权 | 下游 | 源码入口 |
| --- | --- | --- | --- | --- | --- |
| `body.commit51` ◆ | 记录身体呈现，骨骼由 BodyPoseCommit 提交 | body.coordinator52 | `body/presented` | — | [FxBody51](../../code/desktop_unity/Assets/Scripts/FxBody51.cs) |

### ServiceResult · 2

| 组件 | 职责 | 上游 | 输出写权 | 下游 | 源码入口 |
| --- | --- | --- | --- | --- | --- |
| `services.feed` ◆ | 接收服务回执 | — | `services/receipt` | services.results | [FxRuntime.Services](../../code/desktop_unity/Assets/Scripts/FxRuntime.Services.cs) |
| `services.results` | 转换服务事件 | services.feed | `services/event` | — | [FxRuntime](../../code/desktop_unity/Assets/Scripts/FxRuntime.cs) |
