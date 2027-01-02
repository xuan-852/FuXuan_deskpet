# AGENTS.md — 符玄桌宠项目 AI 协作指南

> **强制前置阅读（最高优先级红线）**：所有 Agent（Codex、OpenCode、Gemini 等）在执行任何开发、测试或 Git 操作前，**必须先完整阅读并严格遵守 [`docs/governance/AGENT_CONSTRAINTS.md`](docs/governance/AGENT_CONSTRAINTS.md)**；任何任务若与该硬约束冲突，必须先停手向用户汇报。

> 本文件是 AI 编码代理（GitHub Copilot / Claude Code 等）的**快速入口**。
> 详细规范见 [`docs/development-standards.md`](docs/development-standards.md)（两者冲突时以详细版为准）。
> 📚 **文档总索引**：[`docs/README.md`](docs/README.md)——顶层权威文档表 + 14 个模块文档（`docs/modules/`）。
>
> **AI 文档加载规则**：本文件是唯一的 AI 入口。默认只读当前任务包（若有）、其 `primaryGuide`、直接链接的决策/真相文档、目标文件及直接依赖；通过 [`docs/generated/document-map.md`](docs/generated/document-map.md) 发现文档，不把 `docs/README.md` 当作每次任务的全文必读材料。专项文档按触发条件懒加载，具体规则见下方“AI 上下文边界”。

## 开工先确认目标

在仓库根目录按[开发与核验流程](docs/governance/next-development.md)操作。查看[发布基线](scripts/governance/release.json)确认目标版本，按[组件职责表](docs/generated/next-components.md)找到输入、输出、写权和实现文件。

1. 本机排查时运行 `python -B scripts/governance/next.py status`。对照工作树、发布清单、实际进程和随包配置。若检出了旧分支，先核对目标提交和已有改动，再选择正确的开发分支。保留用户的未提交内容。无运行证据时注明“未核实日用”。
2. 写代码前说明要改善的体验、负责的组件、不能改写的输出、验证和回退方法。先确认实际提供者，再搜索同名实现。保留历史实现和配置，适配器只转换数据。
3. 提交前离线执行 `python -B scripts/governance/next.py check --base origin/main`，按任务补充构建、隔离与实机验证。CI 使用离线检查，禁止读取个人日用目录。

## 项目是什么

Unity（团结引擎 Tuanjie 2022.3.62t7）+ Live2D 的 Windows 桌面 AI 伴侣「符玄」，具备感知-决策-执行-记忆闭环，内置 65 个工具（声明 65 / 注册 62；口径与命令：`git ls-tree -r --name-only HEAD -- code/desktop_unity/Assets/Scripts` 逐文件 `git show`，按正则 `public\s+(?:override\s+)?string\s+ToolName\s*=>\s*"([^"]+)"` 统计得 13 个工具文件、65 个唯一声明；注册数 = 65 − 3，扣除 `ToolRegistry.cs` 的 `DisabledToolReasons` 中与声明同时命中的 `generate_motion`/`play_action`/`self_review`），通过本地 Node.js 桥接调用 OpenClaw AI 与 Python 办公生成器。

## Next 独立内核与整机入口

涉及实机时先读 [接入与验收](FuXuanNext/architecture/host.md)。整机用 Assets/StreamingAssets/Profiles 内一份 schema 3 YAML。[nextflow](code/desktop_unity/Assets/StreamingAssets/Profiles/nextflow.yaml) 由新基座调度、规划和工作区准入。`next` 用于连续性对照，`nextcheck` 只交付原活动选择，`r51` 保留作旧版对照。换实现写独立提供者，在同类目录注册，改清单选择。声明时钟、端口类型、写权、失效条件及反馈。不得从观察者或效果层追加运动写入。新活动的估价与执行键必须一致。跨动态阶段传冻结值。Bridge 的存储、审批边界和本地记忆沿用原规则。

Next 整机用 [build-engine.ps1](FuXuanNext/Host/build-engine.ps1) 编译插件、调用原引擎构建并校验完整 Motion。核对 runtime-assembly.json 的 profile、build、kernel、executor、clocks 与组件实际证据。隔离录像用 next_trace.py 的 --film-seconds 查帧，分开报告提出、准入、呈现、下一拍见证和效果回执。禁止把装配通过当作体验通过。未单独获准不得切换日用。

仅处理独立内核或迁移时读 [Next 开发规则](docs/modules/next-kernel.md)和[已验证边界](FuXuanNext/architecture/p0.md)。[P2 活动迁移](FuXuanNext/architecture/p2.md)复现选择器。[P3 桌面观测](FuXuanNext/architecture/p3.md)提供两套离线清单。整机接入范围以对应版本的发布记录为准。新桌面适配器发布同拍的桌面与身体测量，使用 ObservationKey 核对角色、种子、控制代次与时刻。保留唯一活动输入发布者，禁止从窗口信号直接写动作。移动建议、身体接收、实测让开要分别验证。新增活动用独立查询组件。回执与观测要同源。区分隔离轨迹的选择对照、合成呈现回执及身体实机验证。区分独立内核 schema 1 和整机 schema 3。组件声明具名强类型端口，YAML 选择实现，时钟和接线由内核管理。新实现优先新增独立组件族，禁止在宿主按版本派发、跨族直接引用、从内核读取角色或 Unity 状态。先验证旧配置、替换配置、错序和断流，再报告实际效果。

涉及 [P3.5 运行边界](FuXuanNext/architecture/p35.md)时，按 `guarded.yaml` 核对故障域、采样时刻与出口。原始测量经核对后才可作为身体观测。耗时工作放在有时限的独立任务里。组件只提案，宿主在整拍结束后统一提交。分别核对上一拍派发与实测回执。未绑定宿主、替换测量源和撤权均须验证不会记入虚假进度。

仅改 FuXuanNext 下独立源码时使用该目录的 [build.ps1](FuXuanNext/build.ps1) 和独立验证流程。Unity 变更仍遵循原有引擎构建与实机验收规则。不得将离线步进结果填成日用验证。

## 整机组件开发规则

仓库的 `daily.yaml`、隔离 Player 的 `-fx-profile` 和安装目录的 `daily.yaml` 可能不同。以 `nextflow` 发布日用时，安装包会把它映射到 `daily.yaml`。结合报告的构建标识、内核、组件与心跳核对版本。参见[组件开发指南](docs/modules/component-runtime.md)和[代码真相](docs/code-truth-architecture.md)。

- 明确用户能看到的结果及失败样例。陪伴看她是否注意并真的让开，视觉看交接是否自然且活动有始有终，助手看委托权限、边界和结果。
- 沿数据流定位唯一负责人。感知提供有身份和时效的观测，能力提供候选，规划器选择，工作区可否决，运动后端执行，身体统一提交，下一拍消费真实回执。服务审批独立于动作。禁止将观察者、表现组件或通知接成第二个命令入口。
- 同类替换默认新增独立 `[FxExport]` 和实现，复用原类型端口，另建配置选择新提供者，保留旧配置可运行。新增职责时明确谁提供、谁读取、何时失效和如何验证。用图的依赖关系排顺序。避免在宿主按版本号或场景名派发算法。
- 交接以最后一次实际提交为起点。跨角色、撤权和过期目标清除旧状态。按票、控制代和已发布动作代核验结果。三项附加姿态用独立副本和关节授权，最终写骨骼仍由 `BodyPoseCommit` 执行。
- 先验证新旧装配、缺件、重复和绕路，再做同一 Player 换 YAML 的隔离对照。核对实际读取、应用、动作结果和连续录像。减少出手或整段失去活动可能掩盖跳变。切换前核查授权，切换后重查包、进程、组件运行和日用入口。

## 3D 具身架构

涉及 3D 自治、传感器、动作小脑、手部、接触或训练数据时，先读[具身桌面生命体长期愿景](docs/decisions/2026-12-10-embodied-physical-life-vision.md)与[符玄 3D 生理启发式控制架构](docs/decisions/2026-12-05-physiology-inspired-motion-architecture.md)。已有 RTOS 按多天、小时、约 4 Hz 桌面状态消费和逐帧身体控制分工。按[硬约束第 1–3 节](docs/governance/AGENT_CONSTRAINTS.md)选线。春节桌宠和洞天长台默认走动画表现线，上层给目标与态度，允许参考姿态、MotionBricks 和在线 IK 协同，经 BodyPoseCommit 统一出姿态。用连续实机录像验收观感、打断及恢复。真实受力、闭环平衡与联合训练归独立物理研究，双门禁仅适用于该线。

## 技术栈速览

下方规模数字沿用早期盘点。确认本次构建实际加载的组件时，以版本清单和运行报告为准。

| 层 | 位置 | 语言 |
|----|------|------|
| Unity 桌宠 | `code/desktop_unity/Assets/Scripts/` | C#（189 文件，口径：`git ls-tree -r --name-only HEAD -- code/desktop_unity/Assets` 取 `.cs` 且目录级排除 `/Cubism`；架构见 `docs/code-truth-architecture.md`） |
| 桥接服务器 | `code/desktop_unity/openclaw_bridge.js` | Node.js，端口 19876，PM2 管理（进程名 `openclaw-bridge`） |
| 工具系统 | `Assets/Scripts/ToolEngine/` | `IPetTool` → `AsyncToolBase` → 反射自动发现，危险工具需审批 |
| Python 生成器 | `scripts/office/` 等 | python-pptx / python-docx / openpyxl |
| 文档 | `docs/` | 总索引 = `docs/README.md`；权威架构 = `code-truth-architecture.md`；模块细节 = `docs/modules/`（14 份，见下表） |

## 模块文档（docs/modules/，每份含「作用/架构/迭代/注意」四要素）

| 模块 | 文档 | 一句话定位 |
|------|------|-----------|
| AI 对话 | [`docs/modules/ai-chat-system.md`](docs/modules/ai-chat-system.md) | ChatManager 轮环、注入链、Token 优化 |
| 工具系统 | [`docs/modules/tool-engine.md`](docs/modules/tool-engine.md) | 65 工具（声明 65 / 注册 62）、审批、benchmark |
| 动作系统 | [`docs/modules/action-agent.md`](docs/modules/action-agent.md) | 决策循环、动作验证闭环 |
| Live2D 渲染 | [`docs/modules/live2d-rendering.md`](docs/modules/live2d-rendering.md) | 渲染管线、参数映射、硬编码迁移 |
| 对话界面 | [`docs/modules/chat-ui.md`](docs/modules/chat-ui.md) | IMGUI 界面、像素化优化 |
| 桥接通信 | [`docs/modules/bridge-communication.md`](docs/modules/bridge-communication.md) | C# ↔ Node 桥 ↔ Gateway/Python |
| 记忆人格 | [`docs/modules/memory-personality.md`](docs/modules/memory-personality.md) | 三层记忆、五维人格、知识库 |
| 编码协议 | [`docs/modules/encoding-protocol.md`](docs/modules/encoding-protocol.md) | 全仓 UTF-8、BOM 坑、乱码排查 |
| 办公工具 | [`docs/modules/office-tools.md`](docs/modules/office-tools.md) | PPT/Word/Excel 生成链路 |
| Next 独立内核 | [开发与验证](docs/modules/next-kernel.md) | P0 迁移边界、P1 端口与调度、P2 活动选择、P3 桌面观测与工作区、P3.5 故障隔离与统一提交、Next 整机调度及追溯 |
| 组件装配 | [`docs/modules/component-runtime.md`](docs/modules/component-runtime.md) | R33 配置、依赖图、多执行域、运行报告与回退 |
| 运行时状态 | [`docs/modules/runtime-readiness.md`](docs/modules/runtime-readiness.md) | 启动自检、请求状态、停止恢复、云端保护 |
| 多角色运行时 | [`docs/modules/character-pack-system6.md`](docs/modules/character-pack-system6.md) | 角色包导入、切换与记忆隔离 |
| 灵魂层 | [`docs/modules/soul-layer.md`](docs/modules/soul-layer.md) | 非脚本心智账本与连续参数身体层（研究分支） |
| 三位一体切片 | [`docs/modules/trinity-continuum.md`](docs/modules/trinity-continuum.md) | 掌中星印任务/审批投影与黄昏退潮→独处→撞见距离导演 |

## 构建与验证命令

Next 整机按上方入口使用 `FuXuanNext/Host/build-engine.ps1`，执行对应的编译与测试。下列为常规引擎及桥接命令，单跑根目录脚本不能证明 Next 已加载。

```powershell
.\build.ps1 -Quick        # C# 编译验证（每次改 C# 后）
.\build.ps1               # 完整构建 → Build/DesktopPet.exe
.\build.ps1 -RunTests     # Unity Editor 测试（EditMode）
node --check code/desktop_unity/openclaw_bridge.js   # 桥接 JS 语法
```

> **构建权限提示**：Tuanjie/Unity 构建需要本机/full-access 权限（授权服务、原生编译器和构建子进程）。受限沙箱中可能表现为无 C# 错误但外层脚本卡住或无新日志；此时应申请本机权限后重跑，并以本次新生成的日志和 `[OK] Build succeeded!` 判断，不要把无输出直接当成代码失败。

## 通信架构（改端点/工具前必读）

```
C# (OpenClawBridge.cs) --HTTP JSON, x-bridge-token--> openclaw_bridge.js (:19876)
                                                        |--WebSocket--> OpenClaw Gateway (:18789)
                                                        |--execSync 临时JSON--> Python scripts
```

- 端点：`/health`、`/search`、`/task` 系列、`/compile_latex`、`/generate_office`、`/extract_pdf`（除 `/health` 外均经过 `x-bridge-token` 鉴权）；办公输出使用 `DataPathConfig.DocumentsDir`（默认 `%LOCALAPPDATA%\FuXuan\DesktopPetData\Documents\`，可由 `FU_XUAN_DATA` 覆盖），成功后自动打开
- 新端点必须鉴权 + 放 404 前 + 更新 404 文案；返回 `{success: bool, ...}` 或 `{success:false,error:"..."}`

## 铁律（违反会出事故）

1. **测试必须无记忆隔离**：优先用 `FU_XUAN_DATA` 指向临时目录启动桌宠（`node scripts/test/smoke/runtime_smoke.cjs` 已内置：隔离数据目录 + 生产记忆 mtime 零污染断言；旧路径 `scripts/test/runtime_smoke.cjs` 保留只转发的兼容 wrapper）；手动测试时至少建空文件 `.test_mode`（防污染 pet_memory/pet_personality/motion_memory/activity/validation），测后删 + 如污染则 `node scripts/backup_memory.cjs --all` 留底并清理。测试前可先备份：`node scripts/backup_memory.cjs`（保留生产记忆至少一份安全副本）
2. **禁止空参数遍历调用所有工具**：`lock_screen` 真锁屏、`file_delete` 真删文件、`set_volume` 真改音量；空参测试只限低风险只读白名单（`get_system_info`/`get_mouse_pos`）。剪贴板、文件内容和截图工具必须显式确认
3. **测试中日志**：预期日志用 `LogAssert.Expect(LogType.Warning, "...")` 声明（Unity 把 Error/Warning 计为失败）
4. **UI 测试不靠模拟鼠标点击**：坐标难定位、视觉模型不可靠。必须用终端链路触发——写 `DataPathConfig.InboxFile`（测试模式启用，手动测试可用 `FU_XUAN_DATA` 指向临时目录）：`@@view:settings|reminders|report|chat|list|back|open|close` 切页、`@@emote:xxx` 注入表情、`@@sim:status|click:center|drag:offset:dx,dy[,steps]` 模拟桌宠输入。新 UI 状态必须预留等价命令（规范见 `development-standards.md` §6.6）
5. **密钥不入库**：Bridge/Gateway 使用不同 Token；环境变量读取，模板用 `.example`；日志/输出禁含 Token
6. **PM2 进程勿手动 kill/start**：改桥接后 `pm2 restart openclaw-bridge --update-env`
7. **PS 5.1 写 JSON 会带 BOM**：Python 读文件用 `utf-8-sig`；中文路径验证用 `cmd /c dir /b`
8. **编码遵循 `.editorconfig`**：`.cs`/`.ps1`/`.cmd` 带 BOM，其余 UTF-8 无 BOM，`*.cmd` 用 CRLF
9. **安装器依赖安全**：外部安装器执行前必须验证 Authenticode；Bridge/Gateway 令牌不得复用；安装包服务固定使用随包 Node，不得回退到机器 PATH 中的 Node。

## AI 上下文边界（每次任务必须遵守）

1. **默认最小集**：先读本文件、任务包（若存在）、批准指导文档、目标文件和直接依赖；无任务包的小改动只读目标模块文档与对应验证规范。
2. **任务包优先**：任务包的 `contextManifest.requiredDocs` 是有序最小必读清单，`conditionalDocs` 只在其触发条件满足时加载；不得用旧的串行阅读顺序替代任务包边界。
3. **上下文预算**：默认上限为“一个任务包 + 一个批准指导 + 最多两个直接关联的决策/真相文档 + 目标代码/测试”。超过上限必须在任务记录或最终报告中写明触发原因。
4. **专项按需加载**：仅在命中条件时加载构建、节日皮肤、云端成本、质量测量、外置窗口、具身架构等专项文档；例如改 C# 才读构建规范，改桥接/工具才读通信规范，改具身动作才读具身指导。
5. **默认排除**：冻结路线图、旧任务清单、归档、历史报告和无关模块文档默认不读；只有任务明确涉及历史兼容、迁移或冲突核查时才读取。
6. **停止加载**：目标、约束、允许路径、接口依赖、验证证据和非目标明确后停止继续加载文档。
7. **阻断而非扩散**：必要文档缺失或互相矛盾时记录 `BlockedByDecision` 或 `BlockedByEvidence`，不得通过加载整棵文档树规避阻断。
8. **脏工作区基线**：开始任务时记录已有 `git diff --name-only`；范围检查只针对本次新增差异，不把用户已有改动当作越界。

## Git 提交

Conventional Commits：`<type>(<scope>): <中文描述>`。类型：feat/fix/docs/refactor/perf/test/build/chore。scope：bridge/tool/office/doc/build/test/chat/live2d/memory。一个提交一件事；破坏性变更加 `!`。

## 新增工具/端点的标准流程

Python 脚本 → 桥接端点（curl 验证）→ OpenClawBridge.cs 方法 → ToolEngine 工具类 → `build.ps1 -Quick` → 测试 → **测试通过后**更新 `docs/modules/` 对应模块文档 → 提交。

> AI 铁则：写完代码必须更新直接受影响的 md 文档，且**必须等测试通过后再写**（文档只记录已验证的代码真相）。交付前按本次新增 `git diff --name-only` 识别受影响模块；只同步直接受影响且已验证的 truth/module 文档。`docs/README.md` 仅在路径、角色或导航变化时同步；根 README、冻结路线图和旧任务清单不再默认同步。测试/构建被阻断时只能标记“未验证”。

> 新增模块时：在 `docs/modules/` 建文档（套用四要素模板，见 `docs/README.md` 第二节）→ 更新 `docs/README.md` 1.2 表 → 更新本文件模块表。

## 防乱与省额度规约（2026-12-11 收拢后生效）
1. 所有新开发必须基于主仓 `D:\Unity\projects\Desktop_per_pro` 开 Git 分支；禁止原地复制目录，禁止新建未清理的 worktree（用完立即 `git worktree remove` + `prune`）。
2. 禁止扫描、遍历、索引 `E:\_FuXuan_Archive\`（纯历史归档，含 worktree 抢救数据）。
3. 查日志/进度禁止读取全量文件，必须用 `tail -n 30`（PowerShell: `Get-Content -Tail 30`）或脚本提炼摘要。
4. 提交前只暂存源码/配置/文档/.meta；禁止提交 >5MB 文件及 .jsonl/.pt/.npz/.mp4/.dll/Library/Temp/Logs。
5. 训练进行中的 `E:\codex-formal-l2\FuXuan-MjWarp-Base\` 与 `D:\DesktopPetData\` 禁止触碰。

## 实验生命周期与磁盘回收（2026-12-30 起强制）

1. **开工。** 临时构建、录屏、训练产物和日志仅放 `E:\FuXuanLab\scratch\<YYYYMMDD>-<任务>\`，禁止在其他位置新建临时目录。任务根先写 `MANIFEST.json`，含 `owner`、`task`、`created`、`expires`。使用本机 ISO 时间，不带时区，默认 7 天。多人并行由负责人汇总预计峰值占用和 E 盘可用空间，登记各自产物与保留理由。
2. **每轮结束。** 下一次大构建、录屏或训练前复查余量，先回收本轮已被替代的副本。空间不足先暂停新增大文件。保留能复现结果的代码提交、配置、种子、输入来源、验证口径、结论和证据路径。失败、中断也要记录原因、代表性失败样本和重试条件。
3. **合入、搁置或淘汰。** 长期保留里程碑、历史日用版、回退包、最佳有效权重和必要的研究证据。搁置路线保留恢复条件。确认可重建且无引用后，清理本任务的旧 Player、重复解压包、临时缓存及无效中间权重。重复模型先核对哈希和共用依赖。保留在训及续训所需检查点。
4. **录屏。** 原始帧逐份对应成片，完整解码并核对时长、帧数、首尾及中间画面。保留成片、时间轴、输入和动作采样。仅当原始帧不再用于复现、训练或验收时才可删。缺片、错配、唯一证据一律留存。
5. **删除前。** 逐项核对归属、绝对路径、活动进程、Git 工作树、启动与回退入口、网站及脚本引用。跳过链接、重解析点、未提交成果和归属不明项。只清理本任务自建临时物或用户明确授权的范围，其他目录只列建议。不得按日期、后缀或失败状态整批删除。移动或归档前检查同名冲突和占用，失败禁止覆盖重试。长期大文件按约定放 `E:\_FuXuan_Archive\`，遵守上方归档禁扫和训练、数据禁区。代码只进主仓 Git 分支。
6. **收尾与交接。** 核实成果已保留、工作树干净后，用 `git worktree remove` 移除自己创建的临时 worktree 并执行 `git worktree prune`，清掉无用途的自建临时目录。逐项确认删除结果和保留文件可用性。汇报新增目录及大小、清理前后实际可用空间、剩余大项的准确路径、占用、原因和负责人。被拒绝或仍占用的项目明确列为未清理。

[临时产物清理](scripts/maintenance/scratch_cleanup.md)默认只预演，不写报告。旧参数 `--apply` 已停用。仅已审核的计划任务可使用 `--scheduled`，删除原始录像还需逐文件批准与复核。不要因任务过期删除整个目录。负责人须在到期前为仍在使用的工作树、网站素材或未交接证据续期并记录理由。核实定时清理时同时检查最近退出码、报告时间和实际文件。

## 单一前端观看网站规约（2026-12-23 起强制）

换分支或更新发布清单后，运行 `python -B docs/site/build.py --mode all` 原位重建两页。Git 只收站点源码、数据和允许入库的素材。首页和整合页读取发布清单，历史片段保留录制版本。

1. **本机只允许一个前端观看网站**：`D:\Unity\projects\Desktop_per_pro\docs\site\dist\index.html`（研发总览，分发版为 `manual.html`）。详细规则见 [`docs/site/README.md`](docs/site/README.md)。
2. 各个分支产出的 HTML（包括 **FX Journey**、验收板、`docs/decisions/*.html`、`scripts/daily/*.html`、`scripts/docs/reading_board.html` 等）最终必须收敛到 `docs/site/` 并经 `python docs/site/build.py --mode dev` 统一收录进 `#journal`（「纪要」），**禁止另起独立观看网站**。
3. 临时 `.mp4`/`.zip` 等大媒体不得复制进 `docs/site/dist/`；通过 `file:///` 或原位置相对路径复用。
4. 后续各家 AI 项目设想直接粘贴至 `docs/site/visions/ai_1.md`、`ai_2.md`、`ai_3.md`、`ai_4.md`（可按需继续新增 `ai_N.md`），重跑 `build.py --mode dev` 即可在 `#future` / `#visions` 查看。
