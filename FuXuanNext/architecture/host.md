# Next 整机接入与追溯

2027-01-02，NextFlow 已接入 Windows 日用 R52。前期对照在隔离 Player 中进行。历史阶段见 [P0](p0.md)、[P3](p3.md)、[P3.5](p35.md)。本轮从可执行整机清单到实际提交做验证，未改变角色性格、重训动作模型或重做星光内容。

## R52 日用接入

日用包 `R52-2007396f` 使用下文连续性对照的同一份 Player。发布时把 `nextflow.yaml` 原样映射为安装目录的 `daily.yaml`。安装后运行报告中的配置名是 `daily`，可用[发布与运行核验](../../docs/modules/component-runtime.md#r52-日用发布)确认实际选项。保留原账号与 R51 安装目录。

- 2027-01-02 15:24 通过“最新日用”启动。Player 标识 `5f8d8311797d4725aae25fbb1c8300e3`，内核标识 `e496da5933054e9fa99a3539f5e6e74d`，122 个组件的名称、顺序与隔离 FlowC 一致。
- 15:25:16 至 15:25:36 两次日用报告中，Observe、Think、Resolve、Command 完成次数均从 137 增到 214，Present 从 1875 增到 2851，ServiceResult 从 187 增到 282。九阶段均无失败记录，启动就绪，M17 正在呈现。计数仅用于验证运行链路，动作连续性仍以对应录像和真实使用体验判断。

## 谁在控制什么

| 传给 `-fx-profile` 的名字 | 整机时钟 | 工作区 | 活动决定权 |
| --- | --- | --- | --- |
| [r51](../../code/desktop_unity/Assets/StreamingAssets/Profiles/r51.yaml) | 原 FxGraph | workspace.priority37 | planner.continuous51 |
| [nextcheck](../../code/desktop_unity/Assets/StreamingAssets/Profiles/nextcheck.yaml) | executor.phased | workspace.priority37 | planner.compare 仅交付原 Activity47 的结果，Next 对同一份输入独立计算 |
| [next](../../code/desktop_unity/Assets/StreamingAssets/Profiles/next.yaml) | executor.phased | workspace.next | planner.next，Next 负责选择、目标时效和前拍核销 |
| [nextflow](../../code/desktop_unity/Assets/StreamingAssets/Profiles/nextflow.yaml) 及 R52 安装后的 daily | executor.phased | workspace.next | planner.next，沿用 next 的选择权，替换身体、造物与窗口的连续性组件 |

整机 schema 3 由一份 YAML 选提供者。沿用 [R51 的九组能力](inventory.md)。原有 115 项中替换两项，增加一个时钟提供者和五个活动角色，共 121 项。旁观清单保留原工作区。清单不选择 DLL 路径。普通构建保留旧入口，Next 构建显式传清单名。源码或组件目录有改动须重建，不能在运行中换 DLL。

1. [PhaseExecutor](../Runtime/PhaseExecutor.cs) 负责**全部选中节点**的具名类型接线、拓扑顺序、阶段调度、失效和时钟报告。[Unity 适配器](../../code/desktop_unity/Assets/Scripts/FxGraph.Next.cs)保留引擎对象、槽位、边界写权和销毁。加载清单不执行回调。Startup、Window、Services 一次挂载，Observe、Think、Resolve、Command、Present、ServiceResult 各用自己的入口。动态阶段间必须交接显式快照。失败的阶段清空本次输出，阻止把部分结果当成完整快照。已发生的外部副作用无法由清空槽位撤回。安装失败后要求重建。
2. 感知保留 sensor.stage49、attention.context51 和已授权的本机采样。工作区使用 [Next 工作区](../Components/WorkHost/Adapter.cs) 预留、评估、接受和下一拍实测，区分鼠标与插入点。空坐标不代表屏幕原点。私人移动许可和保护工作区的避让独立。离线场景、模拟行走和注意力原型没有同时取得实机控制权。
3. [FxNextResident](../../code/desktop_unity/Assets/Scripts/FxNextResident.cs) 从清单角色和活动目录装配每个实例自己的 [ResidentController](../Host/Core/ResidentController.cs)。`live.facts → live.project → live.evidence → live.policy51 → live.submit` 通过 Next.Runtime 的类型端口与查询组运行。8 个估价提供者按当前清单装入。启动时核对报价与执行目录。每拍只交出一个选择。失去权限、无出口或无效时清退。局部控制器最多冷重建两次，换本地实例且先空一拍，绝不伪造外部控制代次。这里的重建和 M17 工作进程恢复是两条机制。
4. 既有技能将选择转换成空间目标。工作区能否决，M17 负责运动生成，仪态、注视、造物仍用原姿态提议。BodyPoseCommit 协调后唯一提交。活动编号、目标、授权代次、运动请求代次、真正发布的代次以及提交后的观测必须对应。看到目标不授予碰触权。成功发送也不代表已经让开或完成。下一拍只承认匹配的回执。next 使用 body.coordinator51，nextflow 使用 body.coordinator52。
5. Unity 仍是窗口、角色与渲染后端，符玄走现有角色资源。Next 的独立运行时不依赖 Unity。替换角色的资源与体型需单独验证。原有聊天、工具、任务、记忆以适配器挂载，services.authority51、审批、Bridge 单写权和本地存储规则不变。测试禁云且桥离线。装配计数无法证明真实聊天、远程任务、记忆读写或工具执行成功。未在这轮检验其他角色的外观和动作。

## 如何换组件

- 替换既有职责时，在相同模块新增导出，声明同名、同类型、同阶段的输入输出，保留旧实现。切换 YAML 后检查启动报告。启动图拒绝重复写方、类型错误、跨时钟直连和环。不要把清单名、角色名或引擎对象写进运行时。
- 新的估价器按 [Components](../Components) 中同族的导出注册，保持报价查询键和实际技能的目录键一致。新动作有新执行能力时还需对应执行适配器。沿用现有角色位置时可以单换实现。引入全新端口或新副作用边界需要定义契约和宿主准入规则。实机使用清单的实现标识构造内图，离线 schema 1 文件不在后台另作决定。
- 调整选择器先用 nextcheck 观察。替换工作区或姿态组件必须另做实际接管对照。单靠影子选择相同无法验证身体与工作区。保留 [NextResidentTests](../../code/desktop_unity/Assets/Editor/Tests/NextResidentTests.cs) 里的故意分歧、撤权、无证据和目录错配反例。

## 复现与定位

先读[当前开发与发布检查](../../docs/governance/next-development.md)。以下实验在仓库根用 PowerShell 7。前提是已按项目规约登记本轮独立任务目录，具有本机编辑器、授权、编译器和通过项目固定哈希的完整运动包。使用下面演示路径时需确认任务仍有效，复跑时另取新任务名及标签。保留在用的配置和账号。运行动作包不会从网络补下载。

```powershell
$task = 'E:\FuXuanLab\scratch\20270102-NextHost'
$motion = 'E:\FuXuanLab\scratch\20270102-R51\player\Motion'
$env:TMP = $env:TEMP = $env:DOTNET_CLI_HOME = $env:FX_AUDIT_TEST_TMP = $task
$engine = '.\FuXuanNext\Host\build-engine.ps1'
& .\FuXuanNext\build.ps1 -OutputRoot $task -Verify -AuditR51
& $engine -OutputRoot $task -Mode Quick
$tests = & $engine -OutputRoot $task -Mode Tests
$bin = & $engine -OutputRoot $task -Mode Player -MotionSource $motion -TestRun $tests
$env:CEILING_ENGINE = Split-Path $bin -Leaf
python -B scripts/daily/ceiling_run.py $task C 155 Trial twoscreens 247 next 0.975071489810944
python -B scripts/daily/ceiling_film.py "$task/Trial"
python -B scripts/test/next_trace.py "$task/Trial" --film-seconds 54
python -B FuXuanNext/tools/audit_host.py "$task/Trial" "$bin/Player/DesktopPet_Data/StreamingAssets/Profiles/next.yaml" --require-activity
python -B scripts/test/component_runtime_report.py "$task/Trial/runtime-assembly.json" --profiles "$bin/Player/DesktopPet_Data/StreamingAssets/Profiles" --require-activity
```

每次确认命令返回成功和本次输出。构建脚本临时放入插件及 FX_NEXT 定义，退出时按哈希清理。Player 同时核验 WebView、Next 依赖和独立运动运行包的固定清单。少了 Motion 的实验会退回 M4，不能验收。加载 R51 原始对照时从 Git 对象 `03de2bf8c654c4170fbc7b6a30254c976b217999` 提取并逐文件校验。浅克隆缺该对象时须补齐历史。

`ceiling_run.py` 为每组建新测试账号和不切换到前台的独立 Win32 桌面，外界信号由测试源提供，关闭正式桌面捕获。换 Trial 和 next 两个参数可复现另两组。使用 `review_r51.py <旧组目录> <新组目录>` 比较两段已解码的成片。启动测试将 C 换成 boot，场景选 clean、gaps、after 或 retry。retry 只允许中断专属测试 Job 内、镜像路径匹配的 worker。启动测试不录制。

- [装配核验](../tools/audit_host.py)区分调用、读取、实际应用和缺失证据。启动节点只跑一次不能推断持续使用。正式报告以装配快照、当前提供者和每阶段计数为准。
- [行为追溯](../../scripts/test/next_trace.py)读取隔离目录的 `runtime-assembly.json` 和 `machine-<id>.jsonl`。按 `--film-seconds` 查已解码成片，按 `--seconds` 查追溯启动后的时间，两者起点不同。也可按 `--seq` 查决策、按 `--frame` 查 Unity 帧。选择发生、身体接收、姿态可见、下一拍看见及活动效果核销分别列示。缺少注视完成回执时保留底层拒绝标签，并把空票分列为 no-receipt。工作区否决与无活动提案可以同时出现。
- 追溯由 `-fx-trace` 显式开启，每实例最多 48 MiB 或 48,000 行，达到限制即停。缺帧或姿态层发生变化时不对该帧对归因。逐帧采集各层作用后的手腕世界坐标和最终屏幕坐标。比较相邻游戏帧中同一层的前后增量，给出候选层。不能用最大的绝对手位、时间上接近或单个峰值判定故障根因。追溯不保存截图、窗口标题、文字、聊天、凭据和记忆内容。服务只看绑定、计数和状态。没有启用日用持续录制。

## 本轮隔离验收

本地分支 `feat/next-host`，整机源码提交 `037dd007`，追溯分析 `9a6264ab`，启动复测 `e8b6104f`。实验数据位于 `E:\FuXuanLab\scratch\20270102-NextHost`，保留期见该目录清单。整机输出 `engine-b73a2fd969d648b8835f13343989eee7\Player`，Player 代码标识 `11abdaff9e784a828e0e76b19f23e995`，内核标识 `e496da5933054e9fa99a3539f5e6e74d`。构建只在已有主仓关联工作树进行，未安装和改写日用入口。

- 内核 `next-45b4bc63e40f4c828e1aad7c6ecbef16`，311 项通过。独立比较原始选择器 16,384 拍、舞台单元 6,556 拍均无差异。工作区 6,528 拍含两个有意收紧的跨来源计数，其余一致。旧隔离样本 586 和 591 拍选择与身体子集一致。两小时属于合成测试。
- Unity 快速构建和完整打包通过。含新插件的 Editor 测试 `engine-1421da058f2c477aa7b0c5ee4ac3284c/tests.xml`，2,154 通过、6 跳过、0 失败，含 16 项居民和 6 项工作区集成用例。移除 Next 插件和定义后普通日用快速编译也通过。编译有旧清单重编提示。首次短测 Smoke1 因缺 Motion 降级，未作成功样本。现行构建逐文件验证 6,894 个运行文件，未纳入另外两个研究探针。
- 装配审计 25 通过、1 个真实符号链接权限用例跳过，模拟重解析点拒绝已覆盖。行为追溯 14 项、既有核验脚本 19 项通过。复现时设置上方临时路径，分别执行 `python -B FuXuanNext/tools/test_audit_host.py`、`python -B scripts/test/next_trace_test.py`、`python -B scripts/test/test_component_runtime_report.py`。
- ColdA、GapsA、AfterA、WorkerA 分别复核正常冷启动、启动中暂停、已呈现后暂停、单次运动进程通信故障。两次间隙为 15 秒和 12 秒，均重新取得连续心跳和执行进展。WorkerA 记录 worker-io，重试一次后恢复 ready。仅验证隔离 Job，不触碰日用进程。
- 以下三组共用同一二进制、twoscreens、外界输入种子 247、初始横向比例 0.975071489810944。固定镜头、原速 155 秒，每组 4,650 帧成片均完整解码，核对首、中、尾以及额外取样。核验使用 `LegacyA-LiveA.json`、`LegacyA-MirrorA.json` 和各组的 `case.json`、`summary.json`、`host.json`、`oracle.json`、`decode.json`、`timeline.csv`、原始决策和姿态记录。影片跨采样空档沿用最近一帧。

| 组 | 决策 / 实测姿态 | 造物可见秒 / 完成 | 走动秒 | 让行实测 / 站稳秒 | 注视回执 | 录像范围游戏帧腕移峰值 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| LegacyA · r51 | 593 / 7,296 | 38.574 / 2 | 8.322 | 向右 159 px / 3.709 | 3 | 16.889 px |
| MirrorA · nextcheck | 590 / 6,323 | 36.643 / 2 | 8.502 | 向右 159 px / 3.673 | 4 | 17.325 px |
| LiveA · next | 585 / 5,752 | 61.736 / 2 | 13.398 | 向左 151 px / 3.473 | 1 | 17.206 px |

三个轨迹分别回放原始 R51 选择器，合计 1,768 拍，选择与五个身体字段无差异。MirrorA 的 590 次同拍比较中，输入、选择差异均为 0。独立运行的运动反馈、节奏和后续情境仍会分开。LiveA 见星盘和锦鲤，LegacyA 见星盘和蝴蝶。LiveA 录像有 227 个未采样时隙，MirrorA 有 57 个，LegacyA 有 17 个，观察到的游戏帧数也不同。只跑了一次同条件对照，不能断言这些差异由调度器导致，不能声称性能、仪态或陪伴感提升。

**LiveA 的证据分级。** 121 个组件与清单一致，九个时钟都执行过，未报时钟或组件故障。7 个姿态工厂与另外 22 个挂载节点在这段中没有端口读取或显式应用证据，包含阅读、对白、星阵和部分宿主服务。宿主对象也可能自行更新，计数不能替代功能验收。造物、行走、让行和休息有实测记录。第 54 秒对应游戏帧 2413，票 6 正在继续锦鲤造物。89.645 秒提出向左 151 像素的让行命令，实测移出并站稳。

564 拍活动获准，551 拍有同票同代呈现，550 拍在下一拍收到见证，最后一拍没有后续观测。另 13 拍在决策后观测到的运动代次不匹配，没有追认。举例，第 57 拍请求与发布均为 3，之后实测已进入请求 4。21 拍工作区否决同时没有活动提案。542 次接受了活动效果证据。8 次观察缺少有效完成票，1 次目标已失效。可见姿态、成功取得注意目标及完成活动是不同事实。

**腕部边界。** 三组录像覆盖的游戏帧和 30 Hz 成片帧中，相邻帧超过 30 px 的腕移均为 0。完整事件流各多出一次右腕跳变，均在最后一次姿态提交，落在成片范围之后。LegacyA 帧 7460 为 33.11 px，MirrorA 帧 6521 为 37.47 px，LiveA 帧 5968 为 34.32 px。三处最大层增量变化均在 R48Contemplate。LiveA 仍为同票休息，基础姿态输入的右腕位移约 0.00002 世界单位。优先查退出时仪态释放和连续性仲裁。这里未复现用户平时看到的中途瞬间落手，未作针对特定动作的平滑处理。

本轮迁移涉及独立内核、Unity 多阶段宿主、身体反馈、运动运行包和隔离验收，按各触发条件扩展查阅相关构建及具身说明。没有读取旧对话全文、改审批、改正式记忆或发布版本。

## 桌面连续性对照

2027-01-02，`feat/next-continuity` 从 `110d6d62` 开始。在同一隔离 Player 上用 `next` 做对照，选择 [nextflow.yaml](../../code/desktop_unity/Assets/StreamingAssets/Profiles/nextflow.yaml) 启用新组件。两组共用同一个选择器、工作区、小脑、提交器和退出保护。对照期间日用仍为 R51，后续切换见上方日用接入记录。

| 提供者 | 输入和更新 | 放弃或失效条件 |
| --- | --- | --- |
| `body.coordinator52` | 保存同一角色上一帧实际提交的局部关节旋转和手臂角速度。按实耗时间测速度，每次显示最多推进 1/30 秒。脊柱、胸和左右锁骨按同一比例收回，以两条链中较大的角位移限制单步。 | 缺少相邻提交、授权代改变、姿态源改变和长间隔清除历史。非运动样本只能经同源同代检查接续，不能伪造 M17 发布或接触。支撑手存在时不限制胸肩。 |
| `ink.inertia52` | 保持原画廊实例及题材、回传、偏好。等待手部结果时只积分现有角速度和余光，失去有效接触便解除握点。短间隔按不超过 1/60 秒的子步积分。 | 不把惯性计入触碰、观察或任务进度。撤权、隐藏、暂停和超过 250 ms 的长停顿不补演。 |
| `surface.retained52` | 显示范围改变时替换位图，保留同一角色已显示的 HWND。透明轮廓和逐像素命中规则沿用原实现。 | 首显、未成形、显示环境重置仍创建窗口。 |

退出保护位于共享宿主。开始退出时封闭当前实例的 `BodyPoseCommit`，提交中途发生退出也不更新根和骨骼。暂停、换角色、动作结束均不触发该保护。

### 定位和复现

沿用上方的构建与双屏命令，各组使用独立目录，种子 247，初始横坐标 0.975071489810944。按顺序运行 `ceiling_film.py`、`next_trace.py`、`audit_host.py` 和 [continuity52.py](../../scripts/test/continuity52.py)。最后一项接收本轮隔离目录的绝对路径，要求完整解码凭据。旧版无窗口计时的记录只能回算姿态指标。

- `ticketChanged` 检查活动切换。`sameTicketReachWithdrawals` 检查同一活动同一票据在伸手目标从正值退到零的当帧。两者只比较成片时间段内相邻 Unity 帧的左右腕最大屏幕位移，无法代表全身美感。退出段单列。
- `pendingUnchanged / pendingPairs` 只计有可见造物、无暂停且旋转轴速度绝对值大于 0.01 rad/s 的连续样本。角度采样在上次完成的造物更新之后，按 `fieldFrame` 对齐前一帧请求。计的是转轴角度保持不变的次数，不能推算显示器掉帧率。
- `presentation` 只使用同帧已完成的窗口回执。读回、像素转换、透明裁切、窗口更新独立计时，总时长还包括录制回调等耗时。30 Hz 成片的未采样时隙与 Unity 姿态提交间隔分别统计。

### 对照范围

历史组 `20270102-NextHost/LiveA` 的 34.32 px 跳变在成片结束后的退出阶段。成片内星盘撤回伸手目标时为 17.21 px，锦鲤为 11.99 px。新旧组件均使用退出保护，因此退出差别只能对照历史组和退出单测。

本次材料位于 `E:\FuXuanLab\scratch\20270102-Continuity`，由 BlueLake 维护。每组的 `case.json`、`runtime-assembly.json`、`host.json`、`continuity.json`、`summary.json`、`timeline.csv`、`decode.json` 和 `film.mp4` 分别保留输入、装配、权限审计、连续性、行为链、时间轴、解码证明和成片。`FlowA` 因包装委托丢失画廊实例而淘汰。修正后，`Prepare47` 和 `Conclude47` 接收原画廊，补测指定题材和结果归属。

- 中间版 `BaseB / FlowB` 不使用本地导入。等手期间转角相同的样本从 36/36 变成 0/40，但星盘和蝴蝶撤回伸手时仍分别移动了 17.16 和 13.36 px。仅限制上臂以下的关节不足以消除这一下。
- 最终版 `BaseC / FlowC` 使用同一个构建。给隔离包的 `DesktopPet_Data/StreamingAssets/Ink47.bytes` 传入项目 `Assets/Resources/Ink47Koi.bytes` 的原始内容。SHA-256 为 `18DC86B89C0368265A2DC165673D2A522C91DC0F98CB91B341AEE9F48C2BFC28`。记录中 `local` 指本轮导入的锦鲤。未指定手势、执行时刻或转角。两次实际呈现的内容均为星盘与锦鲤。

| 每组固定机位 155 秒 | BaseC · next | FlowC · nextflow |
| --- | ---: | ---: |
| 通过装配核查的组件 | 121 | 122 |
| 星盘撤回伸手时的腕位移 | 17.214 px | 1.536 px |
| 锦鲤撤回伸手时的腕位移 | 13.632 px | 0.992 px |
| 有转速但角度不变的采样对 | 105 / 928 | 0 / 921 |
| 其中等待运动结果时保持原角度 | 35 / 35 | 0 / 37 |
| 窗口尺寸变化 / 角色窗口创建 | 4 / 5 | 4 / 1 |
| 活动切换次数 / 切换时单帧最大腕位移 | 19 / 6.34 px | 24 / 6.33 px |
| 成片内所有相邻姿态最大腕位移 | 17.21 px | 11.85 px |
| 相邻姿态间隔 P95 / 超过 50 ms 的次数 | 29.50 ms / 6 | 29.09 ms / 1 |
| 锦鲤可见期间姿态间隔 P95 / 窗口呈现总耗时 P95 | 41.09 / 6.98 ms | 35.03 / 7.60 ms |
| 30 Hz 录像未采样时隙 | 45 | 16 |

两组均完整解码 4,650 帧，首中尾与原始采样比对通过。两次造物均结束并有成功回执。成片内 M17 姿态追溯无断帧，退出段没有超过 30 px 的手腕跳变。新组最明显的腕位移发生在开始托起锦鲤时。两段是独立运行，活动分配存在差异。单次对照不能证明整体帧率、所有角色或所有切换都已改善。窗口耗时也没有整体下降。

`stars-pair.mp4` 和 `koi-pair.mp4` 左侧为 BaseC，右侧为 FlowC。两侧原速各截 20 秒，按撤回伸手的时刻对齐。星盘起始帧分别为 150、160，锦鲤为 1620、1513。完整录像在各组的 `film.mp4`。

普通编译与 Next 编译通过。Next EditMode 共 2,182 项，通过 2,176 项，跳过 6 项，失败 0 项。追溯、连续性、运行报告和宿主审计脚本共通过 66 项，跳过 1 项。隔离 `RetryC` 的启动 worker 通信失败后重试一次恢复 ready 并继续呈现。整段运行中没有重现日用 R51 曾出现的 M17 → M4 → M17 临时接管。该路径目前只有组件和启动恢复证据，不能用 M17 的单侧采样推断临时接管全程。
