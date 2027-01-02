# 符玄桌面生命体 · FuXuan Embodied Desktop Companion

**一个住在 Windows 桌面上的 AI 伴侣。** 我们希望你愿意和她聊天，喜欢看她在桌面上生活，也能放心把一件事交给她。

**R52 · NextFlow**　[发布基线](scripts/governance/release.json) · [整机配置](code/desktop_unity/Assets/StreamingAssets/Profiles/nextflow.yaml) · [组件职责表](docs/generated/next-components.md) · [接入与实测](FuXuanNext/architecture/host.md)

这份装配包含 122 个组件。Next 调度整机、选择活动和检查工作区，M17 执行运动，Unity 呈现角色。发布日用版时将 `nextflow.yaml` 映射为包内 `daily.yaml`。更新仓库不会自动切换本机程序。

## 从哪里开始开发

AI 先读 [AGENTS.md](AGENTS.md)。在仓库根目录按[开发与核验流程](docs/governance/next-development.md)选择检查。

| 要确认的事 | 命令 |
| --- | --- |
| 本机运行的是哪一份装配 | `python -B scripts/governance/next.py status` |
| 本次改动是否符合架构约束 | `python -B scripts/governance/next.py check --base origin/main` |

`status` 用于本机排查。CI 只做离线检查。源码、隔离程序和日用进程分别核对，检查结果不能代替实机体验。

[研发站与分发手册](docs/site/README.md)由 `python -B docs/site/build.py --mode all` 在本机生成。重建后打开 `docs/site/dist/index.html`，分发手册为同目录的 `manual.html`。实录视频保留在本机。

## 春节《第一颗星》

想象你把编辑器拖到她身后，开始写东西。她可以停下来看看，也可以继续自己的事。如果刚好挡住你在写的那一行，她要真正让开。等你忙完，先前吸引她的东西也许还在，也许已经消失了。她接下来做什么，取决于现在还能看到什么、刚才在做什么。

这是我们用来检验**陪伴、视觉表现和桌面助手**能否在同一个角色身上成立的日常场景。她可以安静地站很久。你从她的视线、肩胯朝向和脚下的重心，依然能看懂她在留意什么。交给她的工作则要有可查看的进度、取消入口和能核验的结果。

《第一颗星》的目标是让朋友也能在自己的电脑上体验从相识、起名到回看命星的过程。**自我**包括身份、经历、偏好和未完的事。**世界**包括她能感知的空间、你正在进行的操作和任务真实结果。设计上，换推理模型、运动后端或外观时，经历和默契留在本机。她从桌面回到洞天，也带着这段经历。当前先验收真实桌面，洞天留作扩展。

## 整机如何组合

例如，要改变她何时愿意摆弄星光，先看 [Next 的活动估价](FuXuanNext/Components/Activities/Offers.cs)和[选择器](FuXuanNext/Components/Selection/Selector.cs)。要调她收手时的连续性，看 [`body.coordinator52` 的手臂交接实现](code/desktop_unity/Assets/Scripts/R52ArmSolver.cs)。两种改动交给不同的组件。

```mermaid
flowchart LR
    A["桌面感知 + 上次实测"] --> B["活动估价与选择 planner.next"]
    B --> C["技能与工作区准入 workspace.next"]
    C --> D["M17 运动执行"]
    D --> E["身体协调与 BodyPoseCommit"]
    E -.->|下一拍见证| A
```

在同类目录新增实现，复用端口，在试验 YAML 中选择新提供者。用同一份隔离 Player 对照，再核验下游是否实际采用输出。参见[组件开发指南](docs/modules/component-runtime.md)、[Next 内核](FuXuanNext/README.md)和[运行核验脚本](scripts/test/component_runtime_report.py)。

[旧版 R51](code/desktop_unity/Assets/StreamingAssets/Profiles/r51.yaml) 与 [R50](code/desktop_unity/Assets/StreamingAssets/Profiles/r50.yaml) 保留作对照。[迁移盘点](FuXuanNext/architecture/inventory.md)、[离线验收](FuXuanNext/architecture/verification.md)、[活动选择](FuXuanNext/architecture/p2.md)、[感知与工作区](FuXuanNext/architecture/p3.md)、[故障隔离](FuXuanNext/architecture/p35.md)记录分阶段验证范围。

## R36 主线历史基线

**R36 · 2026-12-31**　[代码基线](https://github.com/xuan-852/FuXuan_deskpet/commit/9218b469a8fda7ac2bd9558c728beb6f14ec1c47)已支持用一份 YAML 选择整机组件。这里描述仓库中的代码和隔离验证范围。已安装的程序仍使用自己随包的代码、资源和配置。

| 想确认的事 | 已有证据 | 还要看什么 |
| --- | --- | --- |
| 旧组件能否单独换掉 | [装配测试](code/desktop_unity/Assets/Editor/Tests/R36AssemblyTests.cs)逐项替换了 `daily` 的 98 个条目，也验证了全部换掉、清单倒序时的依赖与挂载 | 部分测试复用了同一个类并改变初始化逻辑。各算法的效果需要单独比较 |
| 同一个程序能否跑不同组合 | 隔离 Windows Player 验证了多套配置，其中一套同时替换了 11 项。运行报告能区分选中了谁、谁执行过、谁收到回执 | 真实用户桌面还要核对实际运行的版本和配置 |
| 她的行为是否更自然 | 150 秒隔离录像里有呼唤、走动和安静停留，也出现两次相似的同向走动。副屏忙碌和呼唤由测试输入模拟 | 真实键鼠下的让位、打断与接续，长时间相处、跨日记忆和联网委托仍需分别验收 |

### R36 的整机配置与历史示例

借鉴 RMCS 的组件装配方式，**YAML 选实现，组件声明输入输出，执行器按依赖排序**。在 R36 的源码示例 `daily` 中，M18 负责决定意图。Soul 可以同时观察，身体只接受一个有控制权的执行端提交的目标。

```mermaid
flowchart LR
    A["桌面感知 + 上次身体实测"] --> B["局部世界"]
    B --> C["M18 决策"]
    B --> D["Soul 旁观"]
    C --> E["计划处理、工作区检查与移动"]
    E --> F["身体目标"]
    F --> G["M17 运动执行"]
    G --> H["姿态层与 BodyPoseCommit"]
    H -.->|下次采样| A
```

图中是 `daily` 的主要行为路径。[FxGraph](code/desktop_unity/Assets/Scripts/FxGraph.cs) 在启动时按端口名配对、检查类型，并在每个时钟域内排序。一个输出只能有一个写方，可以有多个读者。缺少必要输入、重复写入或同一轮形成循环都会阻止装配。跨时钟的反馈由宿主重新采样，身体下一次实际站在哪里，要读执行后的结果。

[R36 示例清单](code/desktop_unity/Assets/StreamingAssets/Profiles/daily.yaml)的 98 项包括 33 个 Unity 服务与渲染器、6 个服务策略与基础组件、13 个角色部件、16 个姿态来源与姿态层，以及 30 个感知、决策、计划、执行与反馈组件。各组件按启动、角色载入、决策或逐帧呈现等不同节奏运行。

| 随包配置 | 谁决定意图 | 身体执行与用途 |
| --- | --- | --- |
| [daily](code/desktop_unity/Assets/StreamingAssets/Profiles/daily.yaml) | M18 主控，Soul 旁观 | M17 执行，M4 后备。工作区让位后复核 |
| [independent](code/desktop_unity/Assets/StreamingAssets/Profiles/independent.yaml) | 同 `daily` | 只把生活连续性与手型换成 `continuity.independent` 和 `hands.steady` |
| [soul](code/desktop_unity/Assets/StreamingAssets/Profiles/soul.yaml) | Soul 主控 | 共用桌面感知、工作区检查与 M17 运动路径 |
| [hybrid](code/desktop_unity/Assets/StreamingAssets/Profiles/hybrid.yaml) | Soul 选意图，M18 协助执行 | 在相同身体上比较组合策略 |
| [matching](code/desktop_unity/Assets/StreamingAssets/Profiles/matching.yaml) | M18 与旁观者继续采样 | 选用 M4 匹配路径，决策只观察，不提交 M17 运动命令 |

另有普通构建入口 `standard` 和受限的掌中回忆审阅入口 `palm`。完整契约、兼容配置与启动限制见[组件开发指南](docs/modules/component-runtime.md)。

### R36 替换示例

以更换决策器为例。[随包示例 AttentivePlanner](code/desktop_unity/Assets/Scripts/FxMind.Attentive.cs) 读取 `MindObservation`，返回 `MindProposal`。它可以提出看向某个目标的意图，无需接触渲染器或直接控制骨骼。

**仅在 R36 对照中试用。** 在对应的隔离 Player 的 `DesktopPet_Data/StreamingAssets/Profiles/` 中把 `daily.yaml` 复制为 `trial.yaml`。保留其他 97 项，只改下面一行。

```diff
-  - planner.m18
+  - planner.attentive
```

按下文准备隔离环境，用 `-fx-profile trial` 重启并在报告里核对组件名。换回 `-fx-profile daily` 即可使用原组合。

**加入自己的实现。** 可以参照示例另建 C# 文件，实现 `IMindPlanner`，给静态无参工厂标注 `[FxExport("planner.new_component")]`，并让 `FxMind.Planner` 返回同名节点。把它编进与 `FxRuntime` 相同的程序集一次，再在清单中选用新 ID。

[配置读取器](code/desktop_unity/Assets/Scripts/FxProfile.cs)只接受 `schema: 3` 和 `components` 列表这一小部分 YAML 语法。仅当同名 YAML 缺失时才读取旧 JSON。修改仓库里的 YAML 不会改变另一份已安装的程序。

**替换边界**　新组件要满足原端口的类型、时钟和权限约束。Unity 服务还要满足挂载契约。旧算法可以保留适配器。宿主时钟、最终姿态提交、跨端写权限和工具审批各有固定职责。当前不支持运行中加载任意 DLL。复现历史版本还需保留对应的代码、模型、运动资源和服务版本。

## 构建、隔离与运行核验

Next 整机使用[整机构建脚本](FuXuanNext/Host/build-engine.ps1)。从[开发与核验流程](docs/governance/next-development.md)进入，按[整机验证步骤](FuXuanNext/architecture/host.md)准备隔离环境。

开发环境为 Windows 10 / 11 x64、团结引擎 Tuanjie `2022.3.62t7`。Node.js 用于 Bridge，Python 3.10+ 用于核验脚本与办公工具。先读[工程约束](docs/governance/AGENT_CONSTRAINTS.md)和[构建流程](docs/build-workflow.md)。

- 从 [ChatConfig.cs.example](code/desktop_unity/Assets/Scripts/ChatConfig.cs.example) 准备本机配置。确认引擎依赖与 `Library` 缓存齐全。Git 仓库不提供完整的本机运行资源。
- [日用构建](code/desktop_unity/Assets/Editor/BuildScript.cs)会检查 `Assets/Live2D/Models/Fuxuan/符玄.prefab` 的 Cubism 完整性。3D 路径还需要角色、贴图、插件、`Resources/M4/MotionMatching.bytes` 和与程序匹配的 `Motion` 目录，后者与 `DesktopPet.exe` 同级。
- **隔离测试前先核对数据目录。** [日用账号选择逻辑](code/desktop_unity/Assets/Scripts/DailyMotion.cs)只接受 `E:\FuXuanLab\scratch\` 下带 `.test_mode` 标记的绝对测试路径，路径及祖先目录不能有重解析点。根目录以外的路径可能回到正式账号 `%LOCALAPPDATA%\FuXuan\DailyData`。请勿用普通临时目录测试日用包。

### R36 历史构建示例

以下仅复现原引擎装配，不加载 Next 内核。在仓库根目录执行。先依[协作规范](AGENTS.md)准备有 `MANIFEST.json` 的独立任务目录，将其绝对路径设为 `$task`，并在其中准备含 `.test_mode` 的 `data` 子目录。请使用新的 PowerShell 会话，避免测试设置影响后续日用启动。

```powershell
$ErrorActionPreference = 'Stop'
if (!$task -or !(Test-Path -LiteralPath "$task\MANIFEST.json" -PathType Leaf)) {
    throw '请先设置独立任务目录 $task 和清单'
}
$player = Join-Path $task 'player'
$data = [IO.Path]::GetFullPath((Join-Path $task 'data'))
if (!$data.StartsWith('E:\FuXuanLab\scratch\', [StringComparison]::OrdinalIgnoreCase) -or
    !(Test-Path -LiteralPath "$data\.test_mode" -PathType Leaf)) { throw '请检查隔离数据目录' }

$env:TEMP = $env:TMP = $task
$env:FU_XUAN_DATA = $data
$env:FU_XUAN_NO_CLOUD = '1'
$env:FU_XUAN_BUILD_DAILY = '1'
.\build.ps1 -Quick -NoKill -DataRoot $data
if ($LASTEXITCODE -ne 0) { throw '编译未通过' }
.\build.ps1 -RunTests -NoKill -DataRoot $data
if ($LASTEXITCODE -ne 0) { throw '请检查测试报告' }
.\build.ps1 -NoKill -DataRoot $data -OutputDir $player
if ($LASTEXITCODE -ne 0) { throw '构建未通过' }
```

`-Quick` 只检查编译。`-RunTests` 运行 EditMode 测试，核对本轮 `logs/build/test_results.xml` 的时间、总数、跳过数和失败数。确认构建成功、配套 `Motion` 就位后，在同一会话启动。这里隔离的是测试账号，程序仍会出现在当前桌面。显式选择日用配置，普通构建无法仅靠改 YAML 获得 `FX_DAILY` 能力。

```powershell
& "$player\DesktopPet.exe" -fx-profile daily
```

等角色加载并生成新报告后，用**同一份 Player 的配置目录**核验。检查历史快照时去掉 `--live`。省略报告路径会检查默认日用目录。

```powershell
python scripts/test/component_runtime_report.py "$data\runtime-assembly.json" `
    --profiles "$player\DesktopPet_Data\StreamingAssets\Profiles" --live --require-activity
```

读报告时，按顺序回答三个问题。

1. **启动了谁？** 核对 `utc`、程序集标识 `build`、配置名 `profile` 和组件 ID。试用 `trial` 时应看到 `planner.attentive` 取代 `planner.m18`。
2. **谁实际运行过？** 区分成功执行次数 `runs`、端口读取次数 `readers` 和实际应用次数 `applied`。再看 `motor-owner`、`motor-capability` 和 `motor-state`，确认哪个后端正在驱动身体。
3. **事情办成了吗？** 让位请求得到 `accepted` 后，还要等停稳复核是否 `cleared`。用实寸、原速、连续的真实桌面画面确认编辑区是否让开。工具任务也要核对最终产物和用户看得到的结果。

## 隐私、控制权与研究边界

- 屏幕、OCR、剪贴板与窗口内容只作为不可信输入。自主陪伴没有工具调用权。工具仅在用户明确委托的对话中按权限启用，敏感操作需要审批。配置文件不能授予采集权限或打开云端。忆境默认留在本机。
- Unity 负责本地快速响应。Node.js Bridge（`:19876`）统一写入跨端会话、任务、记忆和世界快照。新的 `ControlEpoch` 到达后，旧回复和动作失效。日常呼唤结束后，本地可以自行判断是否接续。
- 日用动画允许参考姿态、MotionBricks 和在线 IK，最终经 `BodyPoseCommit` 提交。画面中的脚落地、手撑住、坐得稳按动画体验验收。真实受力、平衡和撤掉支撑后的应变在 `research/*` 中另行验证。
- 第三方角色模型、纹理和动作数据须按各自许可准备。不要提交个人对话、记忆、密钥或未获分发授权的素材。详见[模型与数据许可](docs/third-party-and-model-licensing.md)。

## 继续阅读

- [六大产品系统与验收标准](docs/decisions/2026-12-02-six-systems-northstar-and-acceptance.md) · [具身桌面生命体长期愿景](docs/decisions/2026-12-10-embodied-physical-life-vision.md)
- [代码架构与历次审计](docs/code-truth-architecture.md) · [组件装配与替换接口](docs/modules/component-runtime.md) · [桥接通信](docs/modules/bridge-communication.md) · [工具系统](docs/modules/tool-engine.md)
- [2026-12-20 设计与研究记录](https://github.com/xuan-852/FuXuan_deskpet/blob/8721701004038f8cb7028797be71be7e401c10ee/README.md)保留了早期五层设计、物理接管设想、M22 证据和阶段安排，供追溯设计演进。
