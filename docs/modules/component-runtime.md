# 整机组件装配、替换与运行核验

## R52 日用发布

[发布脚本](../../scripts/daily/publish_daily.ps1) 使用 `-NextFlow` 显式选择 [nextflow.yaml](../../code/desktop_unity/Assets/StreamingAssets/Profiles/nextflow.yaml)。从已通过隔离验证的 `engine-<32位十六进制标识>\Player` 发布，核对任务清单、构建完成标记中的内核摘要、仓内清单和运动依赖。仅将安装包的 `daily.yaml` 映射到该配置，排除隔离场景的 `StreamingAssets\Ink47.bytes`，保留 Resources 内置造物和旧版发布路径。

以下示例使用已验证的 R52 参数。`$Player` 指向上述构建目录，默认只读对照。此命令只核对已安装的历史包。新构建按[同源构建与发布](../governance/next-development.md#同源构建与发布)提供隔离启动报告并预检。使用原启动器选择最新完整版本，无需改登录开关。

```powershell
.\scripts\daily\publish_daily.ps1 -Player $Player -Version 52 -Hash 2007396f -NextFlow -QuietStartRelease R51-03de2bf8
$release = 'E:\FuXuanDaily\R52-2007396f'
& 'E:\FuXuanDaily\FuXuanLatest.exe' --check
python -B scripts/test/component_runtime_report.py --profiles "$release\DesktopPet_Data\StreamingAssets\Profiles" --live --require-activity
```

日用启动后核对实际进程路径、[构建标识和阶段计数](../../FuXuanNext/architecture/host.md#r52-日用接入)。本次核验覆盖 7,138 个安装文件和 12 项运动包哈希。运行报告中应同时看到 `executor.phased`、`planner.next`、`workspace.next`、`body.coordinator52`、`ink.inertia52` 和 `surface.retained52`。查看运动实际呈现及提交结果时，使用安装目录的清单核对报告。

## Next 整机

[整机接线、复现与对照记录](../../FuXuanNext/architecture/host.md)。清单中选择 executor.phased 时，Next 编译端口和阶段拓扑，调度九个阶段，FxGraph 保留引擎绑定、写权和清理。nextcheck 在同一输入上比较两次选择，只让原策略进入执行链。next 把选择权交给新控制器，工作区仍可否决。r51 不装载新执行器。实际清单和运行报告必须对应同一份 Player，核对两类构建标识并验证装配、执行、提交与后续观测。

## 连续性组件

[配置 nextflow](../../code/desktop_unity/Assets/StreamingAssets/Profiles/nextflow.yaml) 复用 next 的决策、工作区、小脑与唯一姿态提交者。选择 `body.coordinator52` 约束手臂与胸肩的交接，`ink.inertia52` 在等待手部测量时只保留造物惯性，`surface.retained52` 在显示范围变动时保留已显示的角色窗口。换回 next 可分别对照原算法。退出保护由宿主共享。定位突然收手时同时查活动切换与同一张票据内的伸手目标撤回，测量见 [整机连续性对照](../../FuXuanNext/architecture/host.md#桌面连续性对照)。

## R51 新组件如何进入整机

用 [r50.yaml](../../code/desktop_unity/Assets/StreamingAssets/Profiles/r50.yaml) 与 [r51.yaml](../../code/desktop_unity/Assets/StreamingAssets/Profiles/r51.yaml) 比较。两份配置同属 schema 3，分别选择 113 和 115 个组件。装配顺序由具名端口依赖决定。相同输出只有一个提供者。一个活动集合可以有任意多个独立能力，各自提供唯一端口，由集合组件读入后交给一位规划器。

| 职责 | R50 | R51 | 互换约束 |
| --- | --- | --- | --- |
| 注意来源 | `attention.context45` | `attention.context51` | 使用已有感知和工作区。实现 `IFocusSelection51` 可参与跨来源选择，未实现时走原注意接口 |
| 活动选择 | `planner.spaced47` | `planner.continuous51` | 同一个能力集合。空闲、等待执行、被打断与失败单独记账 |
| 运动 | `motion.m17` | `motion.flow51` | 同一 `motion/worker` 端口和原有推理包。只有后者使用选定通道的提交历史 |
| 附加姿态与呈现 | `body.commit` | `body.coordinator51` 接 `body.commit51` | 两项一起换。缺依赖、竞争提交或绕过协调器均应拒绝。只换过渡算法可用 `FxBody51.Assemble` 注册新协调器 |
| 助手边界 | 无该可选端口 | `services.authority51` | 读取上下文和工具筛选器。移除该项会退回旧策略，不能再声称有相同隔离保证 |

### 开发一个替代组件

1. 在同类位置添加编入程序的实现。声明独立的 `[FxExport]` 标识，复用目标端口的名字、类型和执行阶段，明确依赖。YAML 选择已编译实现。新增 C# 类型要重新构建。
2. 复制配置并仅替换选中的提供者。例见 `Activity51Tests.PlannerCanBeReplacedWithoutRequiringAnyOtherNewProvider`，它在 R50 清单中单换规划器。另一例见 `R51BodyFlowTests`，只换身体提交组合。
3. 按阶段测试。编译图后先运行 Startup，再读取工厂。每个角色实例独立创建可变状态。窗口和服务按自己的生命周期工作。感知、思考、裁决、命令与逐帧呈现分开计时，服务回执独立消费。上一拍已提交的结果允许影响下一拍。不得在一次求解中反向调用决策层。
4. 当前 `pose/extra/poise`、`pose/extra/brush39`、`pose/extra/fixation` 在候选副本上运算。协调器按职责合并关节，保留支撑约束。新增第四种额外端口需声明授权范围并加拒绝测试。其余常规层仍按顺序处理工作帧，不能据此宣称所有旧层都已隔离。协作边界不等同于对不可信插件的安全沙箱。
5. 单独验证缺件、双写、撤权、迟到回执、换角色、无目标及 R50 兼容。若只减少动作次数，手腕跳变也可能减少，因此对照要同时报告出手量、可见时长和完成度。视线掠过、确实看清和实际接触分开计量。

### 从配置核对到实机

用隔离数据目录和私有桌面，固定机位、原速、种子、起始位置与外界输入。两段各 155 秒，分别执行 `ceiling_run.py` 和 `ceiling_film.py`。完成后运行以下命令，变量指向同一构建的两段隔离记录和待验包。

```powershell
python -B scripts/daily/review_r51.py $baseline $candidate
python -B scripts/test/component_runtime_report.py "$candidate/runtime-assembly.json" --require-activity
python -B scripts/test/component_runtime_report.py --live --require-activity --profiles "$release/DesktopPet_Data/StreamingAssets/Profiles"
```

检查 `sameBuild`、`differentInputs` 和决策时间缺口。实时报告还要核实进程路径、构建标识、随包配置及两次心跳。启动工厂的运行次数只证明执行过装配。身体协调和三项姿态提案应有实际使用计数，`body-transition` 证明提交后的跟踪状态，`motor-flow51` 只在发生有效衔接时出现。活动和注视要读对应票据。真实应用不必每次都能提供光标位置，隔离样本不能代替用户体验判断。

同构建的隔离实测见[身体交接和工作区避让](../lessons/pose-handoff.md)。发布时可显式指定 `-QuietStartRelease` 重用已安装并且匹配固定哈希的启动器。该参数只选择启动器，运动包、主程序、资源及版本配置仍须逐项校验。

## R36 与 R47 历史接口

> R47 的隔离配置增设活动提供者集合和单一决策权。原来的具名输出仍只允许一个提供者。隔离配置 r47eyes 和 r47dragon 分别选择 rig.eyes47 和 rig.dragon47，不能同时占用一个角色端口。它在私有测试桌面验证，未替换日用入口。 另有可替换的 `r47pace` 配置，用实际投入调整重复倾向。详见 [R47 证据和边界](../evidence/r47-activity-and-sight.md)。

## 作用

同一份 Windows 日用程序可以在启动时选定组件组合。新实现可以注册独立的组件名，提供与旧实现相同的具名端口。每个输出端口只允许一个提供者，允许多个读取者。策略只提出计划。打断、窗口注意、工作区让位、身体提交和工具审批保留各自的职责。

源码配置在 [StreamingAssets/Profiles](../../code/desktop_unity/Assets/StreamingAssets/Profiles)。按 RMCS 的方式，整机 YAML 仅选择已编译的组件，组件声明输入和输出。执行器在启动时按名称绑定、检查类型，拓扑排序后在每个时钟内依次执行。安装包读取自身 `DesktopPet_Data/StreamingAssets/Profiles` 下的文件。修改源码目录不会改变已安装的旧程序。

| 配置 | 决策 | 运动 | 适用范围 |
| --- | --- | --- | --- |
| `daily` | M18 主控，Soul 旁观 | M17，M4 后备 | 兼容 R32 日用入口 |
| `independent` | M18 主控，Soul 旁观 | M17，M4 后备 | 与 daily 同一套桌面权限和工作区策略，使用独立生活和稳定手型 |
| `soul` | Soul 主控 | M17，M4 后备 | 与 daily 共享桌面输入和让位 |
| `hybrid` | Soul 选意图，M18 协助执行 | M17，M4 后备 | 组合策略 |
| `matching` | M18 和旁观者继续采样 | M4 | 缺少手部目标通道，决策只观察 |
| `standard` | 原标准模式 | 原标准模式 | 普通构建及兼容入口 |
| `palm` | 受限掌中回忆审阅 | 专项审阅 | 仅原有隔离条件触发，禁止附加聊天或工具 |

带 `FX_DAILY` 的构建可用 `DesktopPet.exe -fx-profile daily` 选择日用配置。旧的 `-h42resident -r32daily` 仍有效。保持原有本地模型、禁云、站姿等独立设置。配置名只能使用小写字母开头的安全文件名。插件和模型须已随程序发布。切换配置要重启，旧版本复现还要保留对应代码、权重、Bridge 和角色资源。

### 如何换一套配置

从 [daily.yaml](../../code/desktop_unity/Assets/StreamingAssets/Profiles/daily.yaml) 另存一份 `trial.yaml`，例如只将 `motion.recovery` 换成 `motion.legacy-recovery`，在隔离数据目录用 `-fx-profile trial` 启动。保留旧版实现与清单。配置文件不包含编辑指令、程序集路径、工具参数或访问令牌。

`FxProfile` 支持一个严格的 YAML 子集。前两行有效内容依次为 `schema: 3` 与 `components:`，列表每项以两个空格、短横和空格开头。ID 最长 64 字符，使用英文字母或下划线起头，后续允许数字、点和短横。支持空行与空格分隔的 # 注释。拒绝其他键、重复 ID、锚点、脚本、隐式布尔、超过 64 KiB 或 256 个组件的清单。只在同名 YAML 缺失时读取历史 JSON。损坏的 YAML 不能悄悄退回 JSON。

## R46 同一日用装配（2027-01-01）

[配置 r46.yaml](../../code/desktop_unity/Assets/StreamingAssets/Profiles/r46.yaml) 共有 107 项。安装目录把这份配置映射为 `daily.yaml`，适配现有「最新日用」启动器。仓内原有日用配置和 R37 安装包继续保留。复现实验时选 `-fx-profile r46`，使用独立数据目录。

- `sensor.m15dyn`、`attention.context45` 和 `plan.desktop` 处理桌面动态。窗口内部变化需要已授权的感知输入。画面变化本身不能说明用户正在打字。
- `plan.starlight46` 在生活规划时机接入 `ink.daily46` 与 `notice.resume44`。它接收现有注意和工作区状态。忙碌时让出控制，短暂停顿中至少连续安静 1.4 秒，才可能在 3.5 秒内接回原来的光点。条件不满足时结束本次造物。空闲后的新一次造物仍需合适的朝向、稳定性和右侧空间。
- `workspace.priority37` 和工作区规划仍有优先权。M18 决策、Soul 旁观，M17 执行。角色的换位沿用身体执行链。聚光和靠近由 `pose.gather44` 与 `pose.near42` 配合。`pose.poise46` 随承重和上肢姿态调节肩肘腕，操作星光时让出双臂。验收关注全身配合、视线与动作起因。
- `ui.projects46` 在 WebView 宿主开启项目委托。运行条件和限制见[桥接通信](bridge-communication.md)。

[隔离实录与实际日用回执](../evidence/r46-integrated.md) 记录了两者共用的程序集标识、模拟输入范围和仍需实机判断的情况。

## R45 隔离组合（2027-01-01）

[`r45.yaml`](../../code/desktop_unity/Assets/StreamingAssets/Profiles/r45.yaml) 在 `r37dyn` 的基础上替换两项。仍使用 `sensor.m15dyn`、`body.bearing37`、`workspace.priority37`、`plan.desktop`、M18、旁观 Soul 和 M17。保留旧配置。没有把隔离星光实验的 `plan.follow44` 接入这条桌面主线。

- `attention.context45` 沿用 R37 的候选、冷却和回执。已获准的一次注视中，继续用时空接近的新线索修正落点，不延长这次注视。撤权、控制权变化和不兼容任务会清空追踪。窗口内变化需要授权感知，局部差分无法标识具体对象。
- `pose.poise45` 复用原站姿与脚锁，单独启用小角度修正。稳定且双手空闲时允许已有站姿延续到短暂注视，按承重和屏幕投影微调自然下垂的双臂。行走、交互和手部占用优先。沿用统一姿态提交。
- 隔离 C 探针新增 `pixtrail`，在固定窗口内控制差分，不注入身体动作。用 `scripts/daily/r45_response.py` 分开核对目标、身体回执和工作区解除，用 `scripts/daily/r45_still.py` 复核停步、站姿参与和双腕投影。详见[对照、边界与复核时间](../evidence/r45-presence.md)。

## R36 的替换范围

日用清单选择 98 个组件。33 个是 Unity 服务和渲染器，6 个提供服务策略与延迟安装的基础设施，13 个负责模型加载后的角色部件，16 个负责姿态来源和姿态层，另有 30 个负责感知、决策、运动、回执及呈现。窗口、拖拽、二维与三维渲染由装配器安装。场景保留桌宠入口和原二维角色资源引用。旧清单同时缺少两种渲染器端口时走兼容装配，只提供其中一个会拒绝启动。旧清单可以整体省略服务策略、角色部件或姿态组，启用任一组后须提供该组的完整契约。

### 新增一个实现

在随 Player 编译的 Scripts 目录中新建文件。下面的决策器只在看得见且可以行动时关注有身份的视觉目标。它不需要引用渲染器、旧决策器或动作后端。

```csharp
#if UNITY_EDITOR || FX_DAILY
public sealed class NewComponent : IMindPlanner
{
    [FxExport("planner.new_component")]
    static FxUnit Export() =>
        FxMind.Planner("planner.new_component", _ => new NewComponent());

    public MindProposal Decide(MindObservation view)
    {
        if (!view.CanAct || !view.View.Desktop || view.View.VisualId <= 0)
            return default;
        return new MindProposal { Look = MindTarget.Desktop,
            VisualId = view.View.VisualId, FollowWithHead = true };
    }
}
#endif
```

编译一次。用副本 `trial.yaml` 把 `planner.m18` 换成 `planner.new_component`，保留其他组件，用 `-fx-profile trial` 重启。要直接试随包示例，可选 [planner.attentive](../../code/desktop_unity/Assets/Scripts/FxMind.Attentive.cs)。新实现能保留原输入输出时无需修改宿主注册表。同一端口的新旧提供者不能同时选择。需要多个上游时用一个显式节点读取它们，发布汇总结果。

| 负责范围 | 新代码入口 | 如何验证 |
|---|---|---|
| Unity 组件 | `FxUnity.Replace<T,TNew>` 按原契约挂载派生类，继承依赖、位置和必要绑定。新增独立服务用 `FxUnity.Add<T>` | 用 `chat.quiet-click` 代替 `AutoChat`，核对实现类、依赖和唯一实例 |
| 服务和工具 | `FxServicePolicies.Provide`、`Component`。聊天读取已挂载的记忆、人格、模型、动作和渲染服务 | 可换 `chat.minimal`、`memory.confirmed`、`tasks.success`、`tools.readonly`。工具筛选仅缩小对话可用范围，审批与其他调用路径仍各自生效 |
| 角色加载 | `FxAvatar.Part<T,TNew>` 或 `FxAvatar.Cerebellum` 端口 | 检查 `implementation` 和 `applied`。角色未加载、功能未触发时可为零 |
| 姿态 | `FxPose.Source`、`FxPose.Layer`、`FxPose.Extra`。每个实例绑定自己的写入函数，附加层按 Order 执行 | 用 `pose.quiet` 替代 `pose.microlife` 可省略该层的微动修正。最终骨骼提交仍只经 BodyPoseCommit |
| 感知与世界 | `FxPerception.Sensor/Sense` 和 `FxRuntime.SampleNode/FeedbackNode/WorldNode` | 过滤可缩小心智输入。整体撤权由感知层执行，工作区保留独立的输入与避让检查 |
| 决策与旁观 | `FxMind.Planner/Observer`、`FxRuntime.DecisionNode` | `IMindPlanner` 返回提案，`IMindObserver` 只能观察。角色间不共享实例，核对 `decision`、`observer-provider` 与实际采样 |
| 计划 | `FxPlan.Snapshot/Stage/Workspace/Locomotion/Goal` | 11 个阶段均可换 ID。工作区实际让位和移动仍由有权的执行端处理。可用 `plan.goal.conservative` 缩小未支撑的伸手请求 |
| 运动 | `FxMotion.Motor/Command/Submit/Receipt` | 自定义 `IBodyMotor` 接收布局、命令与控制代次。主机检查运动采样新鲜度和姿态有效性。`motion.soft-entry` 仍用 M17，自定义后端需自行实现恢复和步态能力 |
| 回执 | `FxRuntime.Presentation/ServiceInput` 与 `ServiceEvent` 输出 | 允许观察真实结果，受控入口保留单一提交者。房间、生活连续性、手型、工作区和运动恢复沿用下表所列策略接口 |

### 如何判断替换已经生效

1. 核对报告时间、构建 MVID、配置名及实际提供者。确认替换后旧 ID 已退出。挂载次数 `runs`、端口读取次数 `readers` 和角色部件、姿态层的执行次数 `applied` 分开记录。模型载入一次和每帧运行是不同的计数。
2. 确认 `motor-provider` 与 `motor-request`，再确认 `motor-owner`、`motor-capability` 和 `motor-state`。更换实现名后，核验脚本仍通过 `plan/goal`、`body/submitted`、`body/dispatch` 和 `body/presented` 追踪结果。提交数相符只证明请求得到回执。
3. [整机替换测试](../../code/desktop_unity/Assets/Editor/Tests/R36AssemblyTests.cs) 为每个日用条目分别构造替代节点，再全部替换、倒序构图并在不活动宿主上核对依赖和挂载。部分测试复用同一类并改变其初始化。独立的决策、运动、计划、服务和渲染测试验证具体行为。真实场景效果需要另做原速观察。

## 架构

| 时机 | 输入和输出 | 负责代码 |
| --- | --- | --- |
| 启动、窗口、服务 | 先验证整张图，再按三个时机安装 Unity 组件。单个图只挂载一次 | `DesktopPet`、`ProductComposition`、`FxRuntime` |
| 约 4 Hz 观察 | M15 读取本地信号。撤权后丢弃旧历史并暂停，显式再授权后恢复 | `sense.desktop`、`Model3DRenderer.ScreenAttention` |
| 决策 | 用同一角色、空间、控制代次和单调时间，采样上一阶段的真实腕部、速度、步行、眼角与拒绝状态 | `resident.sample`、`body.feedback`、`world.local`、`resident.decide` |
| 计划处理 | 将当前提案冻结成快照，依次交给配置选中的处理节点。保留工作区、实际移动和目标检查 | `FxRuntime.PlanFlow`、`Model3DRenderer.PlanFlow` |
| 执行 | 只有受信提交节点写运动目标，命令序号、拒绝及请求和发布代次单独记录 | `control.goal`、`body.submit`、`body.receipt` |
| 逐帧呈现 | 小脑和姿态层继续走 BodyPoseCommit。实际提交后才记录呈现 | `body.commit` |
| 异步结果 | Bridge、聊天、情绪、工具、记忆与轨迹的脱敏结果按序进入 128 项有界队列，在 Unity 主线程逐条消费 | `services.feed`、`services.results`、`FxRuntime.Services` |

`FxGraph` 按名称和类型配对，检查缺失、重复、环和未经采样的跨时钟依赖。运行时输入只能读取声明过的端口。失败时下游不能再读到该轮之前的值。快时钟可以消费启动阶段的已安装对象。跨轮共享数据由宿主明确采样，避免把前一轮的愿望当作本轮的身体结果。

### 单向执行与跨拍反馈

```text
Observe         sense.desktop
Think           resident.sample → body.feedback → world.local → resident.decide
Resolve         plan.snapshot → attention → reflect → inquiry → desktop → room
                → resident → life → workspace → locomotion → goal
Command         control.goal → body.submit → body.receipt
Present         body.commit
ServiceResult   services.feed → services.results
```

这是随包日用配置的执行关系。每行由原来的时钟驱动。跨域状态通过宿主截取快照，姿态实测在下次采样时进入 Think。不能跨域直接读上一条命令来替代实测。动态节点只能通过声明过的输入读取数据，不能在更新中再次调度或借宿主读取。普通算法没有宿主样本入口。每个组件可以有多个输出，本轮必须每个恰好写一次。某个输出缺失或出错时，该组件的全部输出失效。图释放时逆序调用组件提供的清理函数。

`Resolve` 中部允许整段替换。新子图要把 `plan/snapshot` 接到 `plan/life`，删去已无路通往该出口的旧处理器。最后仍须经过工作区、移动及身体目标适配器，避免旁路控制。不同提议者要融合时由显式组件汇合，不预设并行仲裁器。兼容 JSON 使用同一组旧行为适配器单独构图，其 Resolve 节点不会计入 JSON 原始清单。

### 组件版本与状态归属

`daily` 选择 R33 生活与手型策略。用 `-fx-profile independent` 选择新组合。两者只差 `continuity.independent` 和 `hands.steady`。如需单独比较手型，复制一份 daily 配置，仅将 `hands.r33` 换成 `hands.steady`，再用新文件名启动。组件名由发布包内的注册表解析。换已编译的组件只需重启。新 C# 实现要随程序重新编译一次。

| 职责 | 可选组件名 | 约定 |
|---|---|---|
| 桌面感知 | `sensor.m15`、`sensor.off` | 每个角色单独创建 `IDesktopSense`，退出释放。关闭态不调用原生读入，授权变化也不会开启 |
| 生活连续性 | `continuity.r33`、`continuity.independent` | 每个角色单独创建 `ILifeContinuity`。桌面输入和自主活动各自取样 |
| 手型 | `hands.r33`、`hands.steady` | `HandPolicy` 在原有姿态链中决定手部引导与手指协同，不能抢占控制权或另写骨骼 |
| 工作区 | `workspace.r32`、`workspace.verify`、`workspace.off` | 分别为 6007aa5e 的单次让位策略、停稳复核与有限重选、关闭。仅改变此项不会还原整个 R32 |
| 决策 | `planner.m18`、`planner.soul`、`planner.soul-m18` | `ResidentStrategy` 绑定每个角色的决策函数。角色宿主核对控制代次与观察时间，旁观单独装配 |
| 运动恢复 | `motion.recovery`、`motion.legacy-recovery` | 新策略允许未找到稳定接入段时有限退避，旧策略保留直接退出 |
| 运动 | `motion.m17`、`motion.m4` | 日用程序集内用 `ResidentMotorFactory` 创建工作进程适配器。M4 沿用匹配路径，决策只观察。步态诊断可选 |

日用 YAML 采用 schema 3。JSON schema 2 沿用原有组件名。缺少必需端口、多个提供者、类型或时钟冲突均应在装配时失败。为了读取历史 R33 配置，带 `sense.desktop` 的 schema 1 列表会明确补入 `sensor.m15`、`continuity.r33` 和 `hands.r33`，运行清单列出实际名称。旧配置本身不会被改写。标准与掌中审阅入口保持既有装配限制。

`away` 表示光标位于主屏舞台之外。独立生活仅允许本人在仍拥有身体控制权时使用一份去掉指针、窗口、工作区和外部注意线索的输入。外界观察、Soul、工作区让位仍读原始权限状态。个人注视只接收本人的手或自主选择的空间方向。呼唤、撤权、取消和失去控制权始终优先。仅隔离无输入审阅可注册 `review.remote`，模拟副屏持续忙碌，不能读取真实桌面或指定动作。

### 添加可替换实现

把静态无参工厂放到与 FxRuntime 一起构建的程序集，标注 `[FxExport]`。运行时只对这个程序集发现一次，按实际清单调用所选工厂。ID 不能重复，返回的节点名必须一致。工厂只构造声明和私有状态，外部副作用留到运行时。下例演示如何添加一个新手型提供者，随后只需在新 YAML 中用 `hands.example` 换掉 `hands.r33`。

```csharp
#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;

public static class ExampleHands
{
    [FxExport("hands.example")]
    static FxUnit Create() => FxUnit.Provide("hands.example", FxDomain.Startup,
        FxRuntime.Hands, _ => HandGuidance.Steady);
}
#endif
```

`FxUnit.Define` 用于多输出和带清理回调的实现。用 `new FxPort<T>(name, optional: true)` 声明可选输入，读取时用 `TryRead`。可选只允许提供者缺席，同名类型不匹配或引入循环仍然报错。旧的 `FxRuntime.RegisterComponents` 扩展点保留。参见 [执行器测试](../../code/desktop_unity/Assets/Editor/Tests/R35ExecutorTests.cs) 和 [替换子图测试](../../code/desktop_unity/Assets/Editor/Tests/R35PlanFlowTests.cs)。

现有决策策略通过 `self/strategy` 和 `self/shadow` 组装。Soul 主控配置使用 `observer.none`，防止同一策略同时主控和旁观。原有算法及兼容适配器仍使用 M18Input、M18Plan 和 M18Goal。独立心智实现使用 MindObservation 和 MindProposal。运动执行器专有的校准、接触与恢复仍由 M17 适配层处理。M4 能保持感知、观察和基础身体更新，不提供与 M17 等价的全身技能。新增运动后端仍需实现对应的能力适配。

## 核验

Player 在自身数据根目录持续覆写 `runtime-assembly.json`。日用默认位置为 `%LOCALAPPDATA%/FuXuan/DailyData`。报告包含 UTC 时间、程序集 MVID、运行配置、节点顺序、端口、执行计数及有限的状态字段。使用诊断时先检查时间，关机后保留的快照只代表上次运行。

```powershell
python scripts/test/component_runtime_report.py --live --require-activity
```

检查其他构建时传入报告路径，并用 `--profiles` 指定该构建的配置目录。省略 `--live` 可复核历史快照。显式要求 M17 时，退回 M4 会使活动检查失败。保留该差异有助于定位配置与实际能力不一致的原因。

- `components[].runs` 只计成功执行。启动组件通常为 1，不能由此断言它已做成一次任务。
- `signals` 记录最后状态和上报次数。累计次数不表示这些采样都处于当前状态。手型的 `hands` 与 `hand-context` 按引导状态切换上报，后者描述切换时的输入。它们不含骨骼角度。`life` 描述本轮活动能否参加决策。窗口身份只在本地短期几何跟踪中使用。报告不写入标题、键入内容、影像、审批参数或对话。
- 感知 `suppressed` 时没有可用桌面线索。允许安静，不把零偏移当成目标就在手边。
- 让位的 `accepted` 表示请求被接收。停稳后仍须用有效证据确认 `cleared`。仍遮挡且有新输入时只允许一次重选。失效、打断、失败各自结算。
- 工具注册、审批、任务返回、产物存在、用户可见结果分开验证。当前 3D 模式不会借用 2D 认证技能的成功回执。
- 对话和工具执行仍受权限限制。任务轨迹按角色在本机保存，默认不把历史内容附到下一次委托。Bridge 继续持有会话、任务、记忆和世界快照的写权限。迟到结果复核角色与控制代次。

- R35 报告包含 schema、所有输出、可选输入、读取次数、上次输出是否有效，以及服务事件丢弃计数。读取次数包含宿主检查，不能单独证明用户目标已达成。
- 运动状态同时检查 `motor-owner`、`motor-state`、`motor-capability`、`motor-reason` 和 `motor-attempts`。M17 超时、过期和未稳定接入共用 0.75、2、6 秒三次退避预算。只在旧工作排空后重新申请，首个有效呈现之后再确认恢复。损坏数据和协议错误仍直接失败。M4 降级时不得把继续决策当作自主动作成功。

**隔离构建要点。** 新工作树要备齐本机角色预制体、原贴图、运动插件、`Resources/M4/MotionMatching.bytes` 及配套 Motion 包。缺角色时可能只有 Live2D，缺动作数据时可能仍能采样却无法控制身体。不要把这些忽略资源、用户数据或本地 ChatConfig 提交到 Git。

## 迭代和边界

R36 的替换范围覆盖日用清单中的组件。部分旧算法通过 IFxPlanLegacy 和心智适配器继续运行。旧组件内部的方法、第三方库、原生窗口循环及远端服务实现未逐个抽成端口。Unity 组件替换仍须满足已有类型契约。Unity 组件内部的帧更新、聊天和工具实际执行线程仍由原实现负责，服务事件只读。跨时钟的物理呈现和工作区真实成效需分开核验。

新策略保留旧版及其配置入口。保留独立研究分支和旧实现。当前没有运行中 DLL 热替换，也没有将所有历史分支直接并入日用版。桌面连续体验、真人输入、跨端服务版本和跨日记忆要分别核验。配置不能授权屏幕采集、开启云端、解除工具审批或自动安装版本。
