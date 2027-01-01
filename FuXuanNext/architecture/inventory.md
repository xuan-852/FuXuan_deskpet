# R51 组件迁移盘点

基线为 [Profiles/r51.yaml](../../code/desktop_unity/Assets/StreamingAssets/Profiles/r51.yaml)，schema 3，共 115 个唯一组件，分为 9 组。
配置文件 SHA-256 为 `caf2e6fd72908485857d999297c811bcec5ff2931d70d6c52b99c9645ce0bfb1`。

序号沿用配置顺序，实际执行顺序由端口依赖和调度阶段决定。注册路径相对 `Assets/Scripts`，测试路径相对 `Assets/Editor`。
脚本核对配置、注册源码线索和测试文件是否存在。机制归属与迁移建议来自人工审阅。这里没有运行测试，也不据此判断实机是否调用或迁移是否完成。

在 `FuXuanNext` 下运行 `python -B tools/inventory.py` 可预览，增加 `--check` 核对本文，增加 `--write` 重新生成。

## 1. 宿主与本机服务（34 项）

**迁移建议**　把窗口、渲染和主线程调度留在 Unity 适配器。对话、任务、记忆、工具通过各自的端口接入，沿用既有存储和审批。

**依赖与风险**　ProductComposition 和 FxUnity 会复用场景组件及单例。重复挂载可能产生第二份服务，项目面板开关也不能证明委托已执行。

**相关测试源码**　[Tests/ProductCompositionTests.cs](../../code/desktop_unity/Assets/Editor/Tests/ProductCompositionTests.cs)、[Tests/R36AssemblyTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R36AssemblyTests.cs)、[Tests/R36SurfaceTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R36SurfaceTests.cs)、[Tests/R46IntegrationTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R46IntegrationTests.cs)

| 序号 | 组件 ID | 注册文件 | 机制归属 |
| ---: | --- | --- | --- |
| 1 | `PerformanceMonitor` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 宿主性能采样 |
| 2 | `MotionMemoryManager` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 动作记忆的本机实例 |
| 3 | `WindowOverlay` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 桌面覆盖窗口与点击穿透 |
| 4 | `MainThreadDispatcher` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 回到 Unity 主线程执行 |
| 5 | `SystemTrayManager` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 系统托盘入口 |
| 6 | `DragHandler` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 角色拖动输入 |
| 7 | `AttentionReactionAdapter` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 注意力反应的宿主适配 |
| 8 | `Live2DRenderer` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | Live2D 表现面 |
| 9 | `Model3DRenderer` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 3D 表现、计划与运动的宿主边界 |
| 10 | `HybridRenderer` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 绑定渲染面和交互输入 |
| 11 | `RightPanel` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 侧栏界面与就绪状态展示 |
| 12 | `ui.projects46` | [Model3DRenderer.R46.cs](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.R46.cs) | 项目委托面板开关 |
| 13 | `TimeWeatherController` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 时间与天气 |
| 14 | `ReminderManager` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 提醒管理 |
| 15 | `PreferencesManager` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 用户偏好 |
| 16 | `TaskTemplateManager` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 任务模板 |
| 17 | `ServerPollService` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 服务端轮询 |
| 18 | `ChatBubble` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 对话气泡 |
| 19 | `IdleChatGenerator` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 空闲话语生成 |
| 20 | `ActivityTracker` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 活动记录 |
| 21 | `PetConfig` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 桌宠配置 |
| 22 | `PetMemory` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 本机记忆与候选召回 |
| 23 | `PersonalityManager` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 人格状态 |
| 24 | `KnowledgeBaseManager` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 知识库 |
| 25 | `LocalLLMAgentService` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 本机模型服务 |
| 26 | `TaskTrajectoryManager` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 历史任务轨迹 |
| 27 | `ChatManager` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 对话请求与上下文组装 |
| 28 | `ToolCallInvoker` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 工具调用入口 |
| 29 | `MotionAgent` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 旧动作代理与渲染器的连接 |
| 30 | `GpuLoadMonitor` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | GPU 负载监测 |
| 31 | `DualModelValidator` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 双模型校验 |
| 32 | `AutoChat` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 自动对话入口 |
| 33 | `ProactiveMessageScheduler` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 主动消息调度 |
| 34 | `VisualHeartbeat` | [ProductComposition.cs](../../code/desktop_unity/Assets/Scripts/ProductComposition.cs) | 视觉心跳入口 |

## 2. 服务策略（6 项）

**迁移建议**　把上下文过滤、记忆排序、工具筛选和轨迹排序抽成值输入的策略。桥接和就绪检查先保留现有服务适配器。

**依赖与风险**　FxServicePolicies 的后两项依赖具体 MonoBehaviour。候选筛选不能放宽工具审批、记忆授权或端点限制。

**相关测试源码**　[Tests/R36ServiceTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R36ServiceTests.cs)、[Tests/FxServiceAuthority51Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/FxServiceAuthority51Tests.cs)

| 序号 | 组件 ID | 注册文件 | 机制归属 |
| ---: | --- | --- | --- |
| 35 | `chat.context` | [FxServicePolicies.cs](../../code/desktop_unity/Assets/Scripts/FxServicePolicies.cs) | 对话上下文分段过滤 |
| 36 | `memory.rank` | [FxServicePolicies.cs](../../code/desktop_unity/Assets/Scripts/FxServicePolicies.cs) | 按相关性给记忆候选评分 |
| 37 | `tools.selection` | [FxServicePolicies.cs](../../code/desktop_unity/Assets/Scripts/FxServicePolicies.cs) | 筛选已注册的可用工具 |
| 38 | `tasks.rank` | [FxServicePolicies.cs](../../code/desktop_unity/Assets/Scripts/FxServicePolicies.cs) | 按相似度给轨迹候选评分 |
| 39 | `bridge.transport` | [FxServicePolicies.cs](../../code/desktop_unity/Assets/Scripts/FxServicePolicies.cs) | 选择 BridgeRuntime 实现 |
| 40 | `runtime.readiness` | [FxServicePolicies.cs](../../code/desktop_unity/Assets/Scripts/FxServicePolicies.cs) | 选择 RuntimeReadinessService 实现 |

## 3. 角色与骨架绑定（13 项）

**迁移建议**　保留角色资产和每个角色独立创建实例的方式。通过角色包声明骨架、尺度和能力，让通用层只持有数值与身份。

**依赖与风险**　FxAvatar 的十二个挂件依赖 GameObject 和具体组件类型。小脑工厂另依赖 BodyPoseCommit、朝向与注视控制器。换角时需重新绑定。

**相关测试源码**　[Tests/R36AssemblyTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R36AssemblyTests.cs)、[Tests/TrialAvatar47Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/TrialAvatar47Tests.cs)

| 序号 | 组件 ID | 注册文件 | 机制归属 |
| ---: | --- | --- | --- |
| 41 | `avatar.expression` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 表情控制器 |
| 42 | `avatar.look` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 视线控制器 |
| 43 | `avatar.procedural` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 程序化动作 |
| 44 | `avatar.director` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 运动导演 |
| 45 | `avatar.cloth` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 弹簧骨与衣发 |
| 46 | `avatar.micro` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 细微动作层 |
| 47 | `avatar.synergy` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 动作协同层 |
| 48 | `avatar.dialogue` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 对话面部表现 |
| 49 | `avatar.support` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 观察时的足部支撑 |
| 50 | `avatar.boundary` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 边界倚靠 |
| 51 | `avatar.soul` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 心智表现的身体层 |
| 52 | `avatar.overlay` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 原生 Live2D 覆盖层 |
| 53 | `avatar.cerebellum` | [FxAvatar.cs](../../code/desktop_unity/Assets/Scripts/FxAvatar.cs) | 每个角色的运动小脑工厂 |

## 4. 姿态提议与最终提交（22 项）

**迁移建议**　提取 R51ArmSolver 的连续控制逻辑，逐层把写入改为带关节范围的提议。保留 Model3D/BodyPoseCommit.cs 作为骨骼提交边界。

**依赖与风险**　FxBody51 只对 poise、brush39、fixation 三个额外层做掩码合并。FxPose 的十五个标准角色仍可转发旧写入器。body.commit51 接收呈现标识，真正写骨骼的是 Frame.Commit()。

**相关测试源码**　[Tests/R51BodyFlowTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R51BodyFlowTests.cs)、[Tests/R51ArmSolverTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R51ArmSolverTests.cs)、[Tests/R48Contemplate48Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/R48Contemplate48Tests.cs)、[Tests/R42SightTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R42SightTests.cs)、[Tests/R37IntegrationTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R37IntegrationTests.cs)

| 序号 | 组件 ID | 注册文件 | 机制归属 |
| ---: | --- | --- | --- |
| 54 | `pose.source` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 从 IPoseSource 写入基础姿态 |
| 55 | `body.coordinator51` | [FxBody51.cs](../../code/desktop_unity/Assets/Scripts/FxBody51.cs) | 三路候选合并与手臂连续控制 |
| 56 | `pose.gaze` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 注视层写入器 |
| 57 | `pose.microlife` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 细微动作层写入器 |
| 58 | `pose.synergy` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 协同层写入器 |
| 59 | `pose.garment` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 衣装层写入器 |
| 60 | `pose.stance` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 站姿层写入器 |
| 61 | `pose.contemplate48` | [R48Contemplate.cs](../../code/desktop_unity/Assets/Scripts/R48Contemplate.cs) | 仪态候选 poise |
| 62 | `pose.gather44` | [R44Gather.cs](../../code/desktop_unity/Assets/Scripts/R44Gather.cs) | 手部候选 brush39 |
| 63 | `pose.near42` | [R42Sight.cs](../../code/desktop_unity/Assets/Scripts/R42Sight.cs) | 近距注视候选 fixation |
| 64 | `body.bearing37` | [Model3DRenderer.R37Bearing.cs](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.R37Bearing.cs) | 休息朝向建议与手部支撑判定 |
| 65 | `pose.proximity` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 近距交互层写入器 |
| 66 | `pose.footsupport` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 足部支撑层写入器 |
| 67 | `pose.boundarylean` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 边界倚靠层写入器 |
| 68 | `pose.soul` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 心智表现层写入器 |
| 69 | `pose.seat` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 坐姿层写入器 |
| 70 | `pose.reply` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 回应层写入器 |
| 71 | `pose.reading` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 阅读层写入器 |
| 72 | `pose.stararray` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 星阵层写入器 |
| 73 | `pose.glance` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 短暂注视层写入器 |
| 74 | `pose.firststar` | [FxPose.cs](../../code/desktop_unity/Assets/Scripts/FxPose.cs) | 第一颗星表现层写入器 |
| 75 | `body.commit51` | [FxBody51.cs](../../code/desktop_unity/Assets/Scripts/FxBody51.cs) | 呈现标识入口与协调器依赖校验 |

## 5. 服务权限与结果（3 项）

**迁移建议**　保留本机上下文授权、服务白名单和有界回执队列。只跨线程传递脱敏结果，消费端独立核对来源与顺序。

**依赖与风险**　services.feed 仅传递服务、状态和序号，services.results 只取状态。完整任务结果和审批仍由原服务持有，不能从状态字符串恢复。

**相关测试源码**　[Tests/FxServiceAuthority51Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/FxServiceAuthority51Tests.cs)、[Tests/R36ServiceTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R36ServiceTests.cs)

| 序号 | 组件 ID | 注册文件 | 机制归属 |
| ---: | --- | --- | --- |
| 76 | `services.authority51` | [FxServiceAuthority51.cs](../../code/desktop_unity/Assets/Scripts/FxServiceAuthority51.cs) | 统一约束后台上下文、工具及唤回 |
| 77 | `services.feed` | [FxRuntime.Services.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.Services.cs) | 接收脱敏的异步服务回执 |
| 78 | `services.results` | [FxRuntime.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.cs) | 从回执取出状态 |

## 6. 桌面感知与决策入口（10 项）

**迁移建议**　隔离原生采集，复用目标身份、跨屏归属和工作区判定。向决策器传递同一时刻的观测，保留时间、权限和控制代次校验。

**依赖与风险**　world.local 使用 M18Input，body.feedback 从当次输入提取测量。Model3DRenderer.Activity47 与 PlanFlow 中仍按 FxActivity49 的具体类型决定部分跨屏行为。

**相关测试源码**　[Tests/StageSense49Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/StageSense49Tests.cs)、[Tests/R51AttentionTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R51AttentionTests.cs)、[Tests/R37IntegrationTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R37IntegrationTests.cs)、[Tests/R36BrainTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R36BrainTests.cs)、[Tests/Travel49Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/Travel49Tests.cs)

| 序号 | 组件 ID | 注册文件 | 机制归属 |
| ---: | --- | --- | --- |
| 79 | `sensor.stage49` | [Core/M4/StageSense49.cs](../../code/desktop_unity/Assets/Scripts/Core/M4/StageSense49.cs) | 跨屏工作归属与桌面传感器工厂 |
| 80 | `continuity.space49` | [FxActivity49.cs](../../code/desktop_unity/Assets/Scripts/FxActivity49.cs) | 独立空间内的活动接续与行走限制 |
| 81 | `hands.r33` | [FxRuntime.Daily.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.Daily.cs) | 手部引导策略选择 |
| 82 | `sense.desktop` | [FxRuntime.Daily.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.Daily.cs) | 桌面单次采样入口 |
| 83 | `attention.context51` | [R51Attention.cs](../../code/desktop_unity/Assets/Scripts/R51Attention.cs) | 桌面目标、指针与插入点的注意力选择 |
| 84 | `resident.sample` | [FxRuntime.Machine.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.Machine.cs) | 冻结当前角色与本拍输入 |
| 85 | `body.feedback` | [FxRuntime.Machine.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.Machine.cs) | 提取速度、步态、视线与手部进度 |
| 86 | `world.local` | [FxRuntime.Machine.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.Machine.cs) | 按控制代次与时钟合并测量 |
| 87 | `workspace.priority37` | [R37Workspace.cs](../../code/desktop_unity/Assets/Scripts/R37Workspace.cs) | 预留让行优先权与 R32Workspace 避让 |
| 88 | `resident.decide` | [FxRuntime.Machine.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.Machine.cs) | 核对角色与权限后请求决策 |

## 7. 计划执行与造物（8 项）

**迁移建议**　复用展位几何、未完目标身份和工作区准入规则。把活动执行、步行许可、目标生成及实际接触测量分开。

**依赖与风险**　plan.activity47 依赖宿主 IActivityBody47。FxPlan 的工作区与移动阶段仍需宿主边界。造物画面出现不能证明手指接触，续接需要同一件作品的证据。

**相关测试源码**　[Tests/R36PlanTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R36PlanTests.cs)、[Tests/Exhibit49Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/Exhibit49Tests.cs)、[Tests/R44ReturnTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R44ReturnTests.cs)、[Tests/R44FollowTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R44FollowTests.cs)、[Tests/ActivityGraph47Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/ActivityGraph47Tests.cs)

| 序号 | 组件 ID | 注册文件 | 机制归属 |
| ---: | --- | --- | --- |
| 89 | `plan.snapshot` | [FxRuntime.PlanFlow.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.PlanFlow.cs) | 读取计划初稿 |
| 90 | `stage.exhibit49` | [FxExhibit49.cs](../../code/desktop_unity/Assets/Scripts/FxExhibit49.cs) | 按左右空间和锁定侧选择展位 |
| 91 | `ink.stars48` | [Ink48.cs](../../code/desktop_unity/Assets/Scripts/Ink48.cs) | 本机星光造物的作品工厂 |
| 92 | `notice.resume44` | [R44Return.cs](../../code/desktop_unity/Assets/Scripts/R44Return.cs) | 保留并重新核对未完成观察的锚点 |
| 93 | `plan.activity47` | [FxActivity47.cs](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) | 把获准活动交给身体执行适配器 |
| 94 | `plan.workspace` | [FxRuntime.PlanFlow.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.PlanFlow.cs) | 工作区准入与计划约束 |
| 95 | `plan.locomotion` | [FxRuntime.PlanFlow.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.PlanFlow.cs) | 受约束的移动与转向 |
| 96 | `plan.goal` | [FxRuntime.PlanFlow.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.PlanFlow.cs) | 生成 M18Goal |

## 8. 活动候选与持续决策（12 项）

**迁移建议**　优先复用 Soul/Activity47.cs、Activity47Contracts.cs 和 Activity47Offers.cs 中的选择、饱和度及打断逻辑。把新增候选和每个角色的历史分开。

**依赖与风险**　FxActivity48 提供三个替换候选。Model3DRenderer.Activity47 的外部扩展有独立回执路径，私有场景还会排除外部候选。选中能力后仍要核对实际执行。

**相关测试源码**　[Tests/Activity47Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/Activity47Tests.cs)、[Tests/ActivityGraph47Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/ActivityGraph47Tests.cs)、[Tests/Activity51Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/Activity51Tests.cs)、[Tests/Resident48Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/Resident48Tests.cs)、[Tests/R37ExtensionTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R37ExtensionTests.cs)

| 序号 | 组件 ID | 注册文件 | 机制归属 |
| ---: | --- | --- | --- |
| 98 | `ability.quiet47` | [FxActivity47.cs](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) | 安静陪伴候选 |
| 99 | `ability.rest47` | [FxActivity47.cs](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) | 放松休息候选 |
| 100 | `ability.observe47` | [FxActivity47.cs](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) | 观察目标候选 |
| 101 | `ability.room48` | [FxActivity48.cs](../../code/desktop_unity/Assets/Scripts/FxActivity48.cs) | 为造物腾出空间的移动候选 |
| 102 | `ability.stars48` | [FxActivity48.cs](../../code/desktop_unity/Assets/Scripts/FxActivity48.cs) | 结合兴趣与未完作品的造物候选 |
| 103 | `life.extension37` | [Model3DRenderer.R37Extension.cs](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.R37Extension.cs) | 舒展的准备、用力与回收控制 |
| 104 | `ability.stretch47` | [FxActivity47.cs](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) | 舒展候选 |
| 105 | `ability.cover47` | [FxActivity47.cs](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) | 掩口候选 |
| 106 | `ability.ponder48` | [FxActivity48.cs](../../code/desktop_unity/Assets/Scripts/FxActivity48.cs) | 依赖实测支撑的沉思候选 |
| 107 | `opportunity.collect47` | [FxActivity47.cs](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) | 收集配置选中的活动能力 |
| 108 | `planner.continuous51` | [FxActivity47.cs](../../code/desktop_unity/Assets/Scripts/FxActivity47.cs) | 持有活动决策权并推进 Activity47 |
| 109 | `observer.none` | [FxRuntime.Daily.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.Daily.cs) | 关闭独立旁观者 |

## 9. 运动派发、恢复与健康检查（7 项）

**迁移建议**　保留 M17 后端、校准与恢复判据。显式区分目标派发、姿态发布和实际呈现，用 Core/M4/ActivityExecution51.cs 的票据、控制代次、运动代次核对结果。

**依赖与风险**　Model3DRenderer.M17 仍通过 M17Backend 的具体类型接入启动策略和呈现反馈。body.receipt 记录派发时的状态，仅凭提交成功无法判定动作完成。

**相关测试源码**　[Tests/M17BackendTests.cs](../../code/desktop_unity/Assets/Editor/Tests/M17BackendTests.cs)、[Tests/R48MotorRecoveryTests.cs](../../code/desktop_unity/Assets/Editor/Tests/R48MotorRecoveryTests.cs)、[Tests/Startup50Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/Startup50Tests.cs)、[Tests/StartupHealth50Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/StartupHealth50Tests.cs)、[Tests/Activity51Tests.cs](../../code/desktop_unity/Assets/Editor/Tests/Activity51Tests.cs)

| 序号 | 组件 ID | 注册文件 | 机制归属 |
| ---: | --- | --- | --- |
| 97 | `control.goal` | [FxRuntime.Daily.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.Daily.cs) | 目标命令入口与否决边界 |
| 110 | `motion.flow51` | [Core/M4/FxMotor51.cs](../../code/desktop_unity/Assets/Scripts/Core/M4/FxMotor51.cs) | M17 运动后端与新分支的躯干、肩部衔接 |
| 111 | `motion.recovery48` | [Core/M4/R48Recovery.cs](../../code/desktop_unity/Assets/Scripts/Core/M4/R48Recovery.cs) | 恢复等待与朝向试探 |
| 112 | `motion.startup50` | [Core/M4/Startup50.cs](../../code/desktop_unity/Assets/Scripts/Core/M4/Startup50.cs) | 首次接管前的重试预算 |
| 113 | `health.startup50` | [Core/M4/StartupHealth50.cs](../../code/desktop_unity/Assets/Scripts/Core/M4/StartupHealth50.cs) | 按端口检查启动状态 |
| 114 | `body.submit` | [FxRuntime.Daily.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.Daily.cs) | 把获准目标或撤回交给运动后端 |
| 115 | `body.receipt` | [FxRuntime.Machine.cs](../../code/desktop_unity/Assets/Scripts/FxRuntime.Machine.cs) | 读取派发序号、拒绝状态和请求及发布代次 |
