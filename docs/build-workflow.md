# 编译工作流（AI 必读：如何正确构建本项目的 Unity 桌宠）

> **文档作用**: 让任何 AI 代理（codex / Copilot / Claude 等）**第一次就能正确编译**本项目。本文固化 2026-08-17 实战经验：Tuanjie batchmode 偶发启动卡死（授权/残留进程导致），以及绕过它的标准手段。**改任何 C# 代码后按本文流程验证**；构建卡死时按「卡死处理」章节行动，**不要重复直接重试**。
> **基本架构**: 构建入口 `build.ps1`（包装 Tuanjie.exe batchmode）；诊断脚本 `scripts/diagnose_tuanjie.ps1`（清理残留+验授权+试编译）；验证闭环 = Quick → 完整构建 → EditMode → 隔离冒烟。
> **开发历史迭代**: 2026-08-17 多次遇到「Tuanjie 启动 4 分钟无日志、log 未创建、CPU 不动」——根因是环境时序（残留进程/授权客户端状态），非代码问题；诊断脚本 + 杀残留后一次通过。

> **当前验证基线（2026-09-04）**：最新代码基线已通过 Quick、完整构建、EditMode 和隔离运行时冒烟；五个节日主题另有逐主题 Unity 四图和命令日志证据。节日文档本轮只做状态同步，不重复构建；真实 GUI 双击展开、拖拽/收回仍属于人工验收门槛。

---

> **2026-11-30 构建成功门禁**：缺少 Unity 进程退出码、本次新鲜日志、成功退出标记，或日志出现许可证/编译/构建失败特征时，`build.ps1` 均返回非零；旧日志不能作为成功依据。

> **AI 权限要求（重要）**：构建不是普通的沙箱内命令。Tuanjie/Unity 启动、授权握手、原生编译器和构建子进程需要访问本机进程、授权服务和项目 `Library`；如果 AI 代理在受限沙箱中执行，常见表现是“构建未成功”但没有 C# 编译错误、外层 PowerShell 长时间不返回，或日志停留在旧时间。遇到这种情况，应立即申请本机/full-access 权限后重新执行同一构建命令；不要把外层超时或无输出直接判断为代码编译失败。只有看到本次运行产生的新 `direct_compile.log`/`build_log.txt`，并出现 `[OK] Build succeeded!` 或明确的编译错误，才可以判定结果。

## 一、编译入口速查

| 命令 | 用途 | 何时跑 |
|------|------|--------|
| `.\build.ps1 -Quick` | 仅 C# 编译验证（不产出 exe） | **每次改 C# 后必跑** |
| `.\build.ps1` | 完整构建 → `Build/DesktopPet.exe` | 交付/需要真机运行时 |
| `.\build.ps1 -RunTests` | EditMode 测试 → `logs/build/test_results.xml` | 改动涉及逻辑/UI 时 |
| `node --check code/desktop_unity/openclaw_bridge.js` | 桥接 JS 语法 | 改 JS 后 |
| `.\scripts\diagnose_tuanjie.ps1` | 构建环境诊断/恢复（见卡死处理） | **构建卡死时** |

> ⚠️ **环境固定**：Unity = `D:\Unity\editor\2022.3.62t7\Editor\Tuanjie.exe`（32 位，固定值）。项目路径**不由本文写死**：`build.ps1` 以脚本自身目录定位（`$RootDir = $PSScriptRoot`；`$ProjectDir = Join-Path $RootDir "code\desktop_unity"`，见脚本 `# ---- Resolve paths ----` 段），因此在任意 Git worktree 根运行 `.\build.ps1` 即编译该 worktree 的项目（行为见 `development-standards.md` §6.1「构建与测试命令」）。不要换编辑器路径、不要装第二个编辑器。

完整构建不会再按进程名终止正在运行的生产桌宠：默认 `Build\DesktopPet.exe` 被占用时会明确失败。需要与生产实例并行验证时，使用专属目录，例如 `./build.ps1 -OutputDir "$env:TEMP\fuxuan_build_check"`；构建成功日志会显示实际输出的 exe 路径。

### Windows 日用体验版（2026-12-21）

使用进程级 `FU_XUAN_BUILD_DAILY=1` 和新建的独立 `-OutputDir` 生成日用 Player。普通构建保留原入口。构建器仅处理编辑器目录中的残留崩溃处理器，不停止正在运行的桌宠或它的辅助进程。

日用完整构建自动调用 `frontend/launch_app.ps1 -StageOnly`，校验四个文件并放进 Player 旁的 `Chat` 新目录。目标已经存在或宿主缺失会使构建失败。前端 HTML、样式与脚本仍由本机 Bridge 提供。动作运行时另用 `scripts/daily/InstallMotion.ps1 -Source <已验收的运行包> -Destination <输出目录>\Motion` 逐项校验部署。两项均需检查，单独的 Player 不能证明已装好日用体验。

### R38 书阁里的短期经验

[本机试用包](file:///E:/_FuXuan_Archive/20261222-FX-R38-Trial.zip) · [连续录像与对照](file:///E:/_FuXuan_Archive/20261222-FX-R38-Review.html) · [复核记录](evidence/desktop-attention.md#r38-书阁里的短期经验)

完整解压，使用 `Balance.cmd`。首次等待角色就位，前一分钟可不操作。点人物轻唤，点卷面、灯、信匣可改变摆放。右键收阁，F8 切换视角，Shift + 右键退出。入口显式选择 `-Study -Balance -Layout closed`。另用 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\OpenCourtyard.ps1 -Study -Balance -Layout open` 改为开盖起步。单幅预览各自创建一个七天隔离账户，需本机已有可写的 `E:\FuXuanLab\scratch`。不接管壁纸、自启、日用账户或生产记忆。关闭窗口几何、像素刺激与自动天气查询。全身运行时随包，实验不依赖对话模型，未验收聊天和跨机分发。

复建用上方日用完整构建与 Motion 校验步骤，把 `scripts/daily/Balance.cmd` 和 `OpenCourtyard.ps1` 放到防闪宿主旁。打包时仅去掉纯 ASCII 启动批处理的 BOM，保留 CRLF。该模式受本机隔离账户、全景单幅和 `FX_R38_MODE` 共同限制。可用 `scripts/daily/room_review.py` 在独立 Win32 桌面录制。必须使用新建的隔离目录 `E:\FuXuanLab\scratch\20261222-balance-r38`，清单 owner 为 `BlueLake`，task 为 `R38 balance`，含创建和过期时间。测试账户路径必须是这个目录下尚未使用过的直接子路径。日用启动不创建录像。

```powershell
python -B scripts/daily/room_review.py $build "$r\memory" --experiment balance --layout closed --seconds 60 --seed 7951
python -B scripts/daily/room_review.py $build "$r\forget" --experiment forget --layout closed --seconds 60 --seed 7951
python -B scripts/daily/room_compare.py "$r\forget\room.mp4" "$r\memory\room.mp4" "$r\Memory.mp4"
```

### R37 发呆时，想起了什么

[本机试用包](file:///E:/_FuXuan_Archive/20261222-FX-R37-Trial.zip)完整解压到可写目录。先试 `Reverie.cmd`，不操作，等她把手里的东西放回去。选择只在本次运行生效。R36 的对照入口仍随包提供。右键书阁收起，F8 切换，F9 隐显，Shift + 右键点书阁退出。

| 入口 | 起点 | 桌面窗口感知 |
| --- | --- | --- |
| `Reverie.cmd` | 左阁 | 关 |
| `ReverieSwap.cmd` | 左阁，交换两件物品 | 关 |
| `ReverieEast.cmd` | 右阁，开匣 | 关 |
| `ReveriePlain.cmd` | 左阁，不显示回想光迹 | 关 |
| `ReverieWatch.cmd` | 左阁，允许本次读取窗口粗位置 | 开 |

用 R36 隔离日用构建说明，另外将 `scripts/daily/Reverie*.cmd` 放到宿主旁，并使用本分支的 `OpenCourtyard.ps1`。只在测试账户、双翼书阁及 `-Reverie` 同时启用。仅本机体验，保留 R36 的权限与分发限制。

无输入复核用 `python -B scripts/daily/reverie_review.py <构建绝对路径> <新账户绝对路径> --seconds 45 --seed 7951`。可选 `--exchange`、`--east`、`--plain`、`--baseline`。在隔离的 Windows 桌面运行，没有探针或输入注入。每次约 7 GB 中间存储。重录要为新根设置清单并同步 `check_startup.REVERIE_ROOT` 和校验。真实主屏外部变化试验另走 `wings_review.py --reverie`，遵循 R36 的同意和空闲条件，并把两个路径改到新根。见[实机观察记录](evidence/desktop-attention.md#r37--发呆时想起了什么)。

### R36 书阁两翼

在本机将 `20261222-FX-R36-Trial.zip` 完整解压到可写目录。三个入口都走防闪宿主 `FuXuan.exe`，保留默认安装和自启。

| 双击入口 | 开场 | 本次窗口感知 |
| --- | --- | --- |
| `Wings.cmd` | 左侧书案 | 关闭 |
| `WingsWatch.cmd` | 左侧书案 | 开启 |
| `WingsEast.cmd` | 右侧开匣 | 开启 |

等动作加载完，在主屏移动普通小窗，停在两阁之间。可以试着在她还没读完星图和已经收卷之后各移动一次。区域透明处仍可操作下方桌面，角色、两阁会遮挡局部。右键点两阁收起，F8 切换，F9 隐显角色，Shift + 右键点两阁退出。全屏、系统忙碌、隐私过滤或候选过多时可能没有反应。完整书阁仍从 `CourtyardStudy.cmd` 进入。

按 R33 的隔离日用构建方式生成 Player。用 `scripts/daily/InstallMotion.ps1` 安装匹配此版本校验值的 Motion，把上述三个入口和 `CourtyardStudy.cmd`、`OpenCourtyard.ps1` 放到宿主旁。每次在 `E:\FuXuanLab\scratch` 下新建独立账户。试用入口没有测试小窗、限时或录制。只供本机评审，未验证干净 Windows，勿转发角色、权重和程序。

复核用 `python -B scripts/daily/wings_review.py <构建绝对路径> <新账户绝对路径> --seconds 38 --seed 7951 --scenario move`。会在当前主屏临时显示两翼与自建小窗，先确认用户同意并且桌面空闲。可选 `near`、`move`、`gone`、`late`、`still-end`，加 `--east` 切换起点、开匣、镜像小窗。采录只用独立 Player 提交图层和自建窗口位置。每次约需 6 GB 中间存储。复录要在 scratch 建带清单的新根，同步脚本的 `ROOT` 和清单检查，构建放在根内，账户是尚不存在的直接子目录。详见[实机记录](evidence/desktop-attention.md#r36--探出书阁)。

### R35 两界之间

本机专用的 `20261222-FX-R35-Trial.zip` 完整解压后，双击 `Threshold.cmd` 可以只看洞天。双击 `ThresholdWatch.cmd` 则仅在这次运行时允许观察窗口的粗略位置变化。两者均以关匣开场。先等约半分钟，在主屏把一个普通小窗从开口左部移往右部，让窗心留在开口内，停下等她处理完手里的事。窗口可能被隐私过滤、全屏、系统忙碌或候选数量限制排除。不会强制她作出反应。右键点书阁两侧收阁，F8 切换，F9 隐显，Shift + 右键点两侧退出。完整书阁仍从 `CourtyardStudy.cmd` 进入。

按 R33 构建隔离日用 Player，运行 `scripts/daily/InstallMotion.ps1` 校验并安装 Motion。把 `scripts/daily/` 下的 `OpenCourtyard.ps1`、`Threshold.cmd`、`ThresholdWatch.cmd`、`CourtyardStudy.cmd` 放到 `FuXuan.exe` 旁。运行仍要求本机可写的 `E:\FuXuanLab\scratch`，每次独立建账户。试用脚本清除限时采录和私有桌面开关，不向试用账户持续写入观察计划。未验证干净 Windows 分发，勿转发角色、程序和权重。

隔离录像使用 `python -B scripts/daily/threshold_review.py <构建绝对路径> <全新隔离账户绝对路径> --seconds 34 --seed 7951 --scenario move`。采录根为带清单的 `E:\FuXuanLab\scratch\20261222-threshold-r35`，复录时按规则先建新的清单根并同步 `check_startup.py` 的 `THRESHOLD_ROOT`，账户必须为尚不存在的直接子目录。可选 `still-end`、`move`、`gone`、`late`、`near` 和 `static`。只在指定的隔离桌面读取自建窗，绝不回退到普通桌面。用 `room_compare.py` 并排，`threshold_review.html` 与六个同名前缀的 MP4 放在一起。详见[桌面观察复核](evidence/desktop-attention.md#r35--两界之间)。

### R34 她在看什么

同一份隔离书阁 Player 的三个入口都保留用户控制。解压本机专用的 `20261222-FX-R34-Trial.zip`，双击 `CourtyardStudy.cmd` 等待动作就绪。默认打开信匣，`Exchange.cmd` 交换两件物品的摆放，`Closed.cmd` 保持匣盖关闭。可点击头胸呼唤、点击物件或案面改变摆放。F9 隐显，右键收回，F8 切换，Shift + 右键退出。沿用 R33 的独立账户、依赖和分发限制。

构建和 Motion 逐项校验沿用 R33。脚本 `OpenCourtyard.ps1 -Study -Layout open` 的布局只改变挂点和匣盖初态。采录方式为 `python -B scripts/daily/room_review.py <构建绝对路径> <全新隔离账户绝对路径> --layout open --seconds 48 --seed 7951`，可选布局为 `closed`、`open`、`exchange`、`exchange-open`。当前隔离根为带清单的 `E:\FuXuanLab\scratch\20261222-purpose-r34`，只接受未创建的直接子路径。若本轮临时目录已清理，下次复核需先按规则建新根并同步 `check_startup.py` 的 study 目录。对照合成沿用 `room_compare.py`，评审模板为 `scripts/daily/purpose_review.html`，采录条件和证据见[桌面观察复核](evidence/desktop-attention.md)。

### R33 书阁中的打断与重新观察

独立日用构建沿用 R31 的隔离与 Motion 校验。将 `scripts/daily/CourtyardStudy.cmd` 和 `OpenCourtyard.ps1` 放到 `FuXuan.exe` 旁。完整解压本机专用的 `20261222-FX-R33-Study.zip`，双击 **CourtyardStudy.cmd**，等待约半分钟让动作进入就绪状态。不要单独运行 EXE。点人物头胸区域是无声呼唤，点灯、案卷和信匣会改变对应部件。只在 `FX_COURTYARD_STUDY=1` 且通过隔离书阁门禁时启用。F8、F9、退出方式和分发边界沿用 R31。

录制使用 `python -B scripts/daily/room_review.py <构建绝对路径> <新账户绝对路径> --seconds 18 --seed 2831 --event 6,.295,.54 --event 7,.137,.705`。隔离根固定为带清单的 `E:\FuXuanLab\scratch\20261222-intent-r33`。每次用未创建的直接子路径，后续轮次需同步更新 `check_startup.py` 内 study 的根路径。仅在校验过的隔离桌面子进程窗口投递 WM_LBUTTONUP，参数为从首次采样开始的秒数与左上原点的归一化坐标。`--event 6,recall` 经终端隔离指令唤回。省略全部事件可录无输入长镜头。录制只采桌宠图层。每分钟原始数据约 9 GiB。对照用 `python -B scripts/daily/room_compare.py 左片.mp4 右片.mp4 输出.mp4`，左片来自 R32 四格时加 `--left-quad`。参见[实机证据与局限](evidence/desktop-attention.md)。

### R32 月下书阁同屏比较

沿用下节日用版隔离构建。另将 `scripts/daily/CourtyardCompare.cmd` 与新版 `OpenCourtyard.ps1` 放在新构建的 `FuXuan.exe` 同目录。完整解压本机专用包 `20261222-FX-R32-Windows.zip`，运行 **`CourtyardCompare.cmd`**。此入口通过 `-Compare` 在隔离书阁上启用 `FX_COURTYARD_QUAD=1`，保留 R31 入口的单画面行为。存储、退出与依赖同下节。左下和右下共用家具状态，点灯、桌面或信匣可试触，空处仍可投光。上排保留原画景作对照。

录制命令为 `python -B scripts/daily/courtyard_review.py <构建绝对路径> <新账户绝对路径> --quad --seconds 48 --seed 2831`。四格模式限定在 `E:\FuXuanLab\scratch\20261222-looks-r32` 的新账户下，根目录必须带当轮清单。重新实验前按下节规则另建任务根，同步修改 `LOOKS_ROOT`。2304 × 1296 的原始帧每秒约 342 MiB。用 [评审页](../scripts/daily/courtyard_compare.html) 打开[实机记录](evidence/desktop-attention.md)的两段本机录像。也可将网页与两段原名影片放在同一目录离线打开。

### R31 月下书阁独立预览

[实机评审](decisions/2026-12-21-life-and-work.html#vision-gallery) · [构建与限制](evidence/desktop-attention.md)。本机包 `20261222-FX-R31-Windows.zip` 使用防闪启动器。完整解压至本机可写短路径后双击 **`Courtyard.cmd`**。直接运行两个 EXE 都会绕过隔离预览账户。使用本机已有的 `E:\FuXuanLab\scratch`，不改变自启。只供本机复核，素材与权重的分发授权仍待核查。

- 复建时使用下节的日用版启动器和独立输出目录，设置 `FU_XUAN_BUILD_DAILY=1`。用 `scripts/daily/InstallMotion.ps1` 核验并安装 Motion，复制同目录的 `Courtyard.cmd`、`OpenCourtyard.ps1` 到 `FuXuan.exe` 旁。不要包含 Burst 调试目录。入口建立带清单、测试标记和独立数据目录的本机账户，设置 `FX_R26_REVIEW=1`、`FX_R26_EMPTY=1`、`FX_COURTYARD=1`。不设限时采录。启动约半分钟才有角色动作，以实际载入为准。
- 预览操作设计为 F8 切换视角、F9 显隐、左键投光、右键收回书阁、书阁里 Shift + 右键退出。单看环境可用 `OpenCourtyard.ps1 -EmptyRoom`。已验证独立入口启动与隔离指令，未验证真实按键、鼠标或系统级退出行为。投光没有发送任何消息。
- 连续录制用 `python -B scripts/daily/courtyard_review.py <独立构建绝对路径> <新账户绝对路径> --seconds 47 --seed 2831`。账户必须是带 MANIFEST 的 `E:\FuXuanLab\scratch\20261222-courtyard` 直接子路径，运行前检查该任务根仍属当前操作者。该路径是本轮限定值，换轮次要同步更新 `check_startup.py` 的 `COURTYARD_ROOT` 并按治理规则另建清单。只在该隔离目录使用。采集为 10 至 60 秒，原始 1536 × 864 BGRA 每秒约 152 MiB，留足空间。脚本依赖本机 Python 和 imageio-ffmpeg。
- 测试账户 `inbox.txt` 的 `@@courtyard:empty`、`@@courtyard:actor`、`@@courtyard:desktop`、`@@courtyard:room` 和 `@@courtyard:point:490:500` 分别控制隐身、显示、收回、展开与投光。坐标是画面内左上角起的物理像素。切换尺寸会中断统一画幅采录，仅作独立切换测试，不得拼接成连续视频。

### R30 日用版启动窗口

日用构建使用 Windows 自带 .NET Framework 4 的 x86 `csc.exe` 编译 [QuietStart.cs](../scripts/daily/QuietStart.cs)。手动启动和开机自启使用同目录的 **`FuXuan.exe --ollama`**。保留 `DesktopPet.exe` 和数据目录原名。直接打开 `DesktopPet.exe` 会绕过防闪措施。旧版已登记的自启路径不会随构建或试跑自动迁移。

启动器用 `-parentHWND` 把引擎的首个窗口放在从未显示的父窗口中。日用 Player 校验子窗口类名和所属进程，保持隐藏并取回窗口，等相机启动帧、透明与穿透样式回读、DWM 玻璃层和尺寸调整完成后才显示。启动器在交接后退出。首次显示前禁用强制置顶恢复，避免看门狗提前暴露空白窗口。

在有 `MANIFEST.json` 的 `E:\FuXuanLab\scratch\20261221-r30` 下创建直接子目录，仅放零字节 `.test_mode`。执行 `python -B scripts/daily/check_startup.py <日用构建绝对路径> <账户绝对路径>`。每次使用新账户。探针在独立的 Windows 桌面上轮询窗口，核验同一句柄从隐藏到可见、首次可见时已带分层和穿透标志、角色输出完整和进程正常退出。它不切换桌面、不读取桌面像素。不能据此声称已测量显示器亮度、所有显卡驱动或真实登录流程。

### 2026-12-26 起全构建打包、防白屏与 `build.ps1` 误报修复（已验证）

以下规则覆盖上方 R30 段落中「仅日用构建打包 `Chat`/`FuXuan.exe`、直接打开 `DesktopPet.exe` 无防闪」的限制：

- **所有完整 Player 构建（不设 `FU_XUAN_BUILD_DAILY` 也一样）**都会暂存并打包 `Chat/FuXuan.WebView.exe`（F2 前端）、`FuXuan.exe`（`QuietStart` 静默启动器）和 `DesktopPet_Data/MotionModel`（ONNX 基模，原本就全构建打包）。`Chat/` 更新先暂存到输出目录下全新 `Chat.stage.<guid>` 目录，确认无本输出目录的 `FuXuan.WebView` 进程运行后原子替换，不再因 `Chat` 已存在而 `New-Item` 报错。
- **非 `FX_DAILY` Player 编译修复**：`ChatManager.ContextBuilder.cs`、`ChatManager.ReplyActions.cs`、`Model3DRenderer.cs` 中灵魂层调用已补 `#if UNITY_EDITOR || FX_DAILY` 保护。非 `FX_DAILY` 默认 Player 构建在隔离输出目录实测 `build.ps1` rc=0，`Chat/`、`FuXuan.exe`、`MotionModel/` 全部齐套。
- **启动防白屏**：裸 `DesktopPet.exe` 也有 `StartupWindowGuard` 进程内隐藏父窗保护（见 `docs/modules/runtime-readiness.md`），但推荐快捷方式/自启/双击统一走 `FuXuan.exe`（0ms 白窗且 0 焦点抢占）。**旧安装目录与已存在快捷方式/旧注册表自启不会自动改向**——例如指向 `D:\Fuxuan\DesktopPet.exe` 的旧快捷方式必须重装新版安装器或手动把目标改为同目录 `FuXuan.exe` 才会生效。
- **`build.ps1` 两处误报修复**：
  1. Tundra 在资产刚导入/切宏首轮用旧文件清单报 `error CS`、随后自动重编成功（日志出现 `Tundra build success`、`[BuildScript] 构建完成: Succeeded` 或 `Exiting batchmode successfully now!` 于最后错误之后）时不再误杀；若最后错误后无恢复记录则仍判失败。
  2. 增量无变化 Player 构建 `BuildPipeline` 返回 `Succeeded` 但不重写内容相同的 `DesktopPet.exe` 时间戳：有本次 `BuildScript` `Succeeded` 记录且 `DesktopPet_Data\Managed\Assembly-CSharp.dll` 存在时，允许接受未变化的外层 exe。

## 二、标准流程（改完 C# 后）

```powershell
# 1. 编译验证（必须 [OK] Build succeeded!）
.\build.ps1 -Quick

# 2. 需要真机时完整构建
.\build.ps1

# 3. 逻辑/UI 改动跑 EditMode
.\build.ps1 -RunTests
#    查看 logs\build\test_results.xml 根节点：本 worktree 实测 total=342 passed=338 failed=0 skipped=4
#    （根 result 可为 Skipped:Ignored，4 个 skip 均为既有 [Ignore]；口径：本目录实跑 .\build.ps1 -RunTests，
#     解析本次新生成的 logs\build\test_results.xml 根 test-run 节点）

# 4. UI/外置窗口改动跑隔离冒烟（自动用隔离数据目录，生产记忆零污染）
node scripts/test/smoke/runtime_smoke.cjs
#    [PASS] 运行时冒烟测试通过：全部命令处理 + 三档尺寸切换 + 零 NRE + 生产记忆零污染 ✅

# 5. 启动桌宠人工验证（继承用户环境变量）
Start-Process .\Build\DesktopPet.exe

#    Live2D 拖拽视觉回归：测试模式写入隔离数据根目录 inbox.txt
#    @@sim:drag:offset:180,0,12
#    @@sim:screenshot:right_drag
#    再执行左拖及镜像后的左右拖动，比较 test_screenshots/ 中的 Unity 截图
```

## P0：高强度构建导致过热或整机重启

用户反馈：问题只在高强度完整构建阶段出现，CPU 可能瞬时满载并达到 95°C 以上，偶发导致 Windows 重启。当前系统证据包含 `Kernel-Power 41` 和处理器 `WHEA-Logger 19 Internal parity error`，因此不能简单视为“构建正常满载”；在根因隔离前，完整构建属于 P0 风险。

### 已实现（2026-08-31 构建负载保护）

`build.ps1` 已内置构建负载保护（默认启用），可从命令行覆盖：

| 参数 | 作用 |
|------|------|
| `-CleanBeeCache` | **显式**清理 `Library\Bee` 缓存并强制全量重建；默认**保留**缓存走增量（避免每次全量重编译打满 CPU） |
| `-MaxCores <n>` | 限制构建可用逻辑核数（默认 = 半数逻辑核，`0` 表示自动） |
| `-NoThrottle` | 关闭 CPU 亲和/降优先级节流（不推荐，用于排查） |

除了 `-CleanBeeCache`，其余为默认行为：`build.ps1` 会限制 Tuanjie 主进程及其子进程（Bee.Backend / Roslyn / IL2CPP 等）的 **CPU 亲和掩码**到 `MaxCores` 核并把优先级降为 **BelowNormal**，并以 2s 间隔监视子进程直到构建结束；构建期间记录系统 CPU 占用均值/峰值。

> 实测（2026-08-31，i9-14900HX 32 逻辑核）：完整构建限制为 16 核 + BelowNormal，构建期 CPU **均值 15~19% / 峰值 21~26%**（此前未限制时经常打满 100%），增量构建复用缓存，构建仍成功产出 exe。

### 仍待处理
- **硬件根因**（BIOS Intel 默认功耗、XMP、散热、主板供电、PSU）尚未核查，非代码层面可解决。
- `build.ps1` 当前只记录 CPU 占用%，**未记录 CPU 温度/封装功耗/频率**（WMI 温度口在部分硬件不可用），温度/功耗证据需人工观察或外部工具。
- 验收门槛「低负载/受保护完整构建连续通过至少 3 次」「无新 WHEA-Logger / Kernel-Power 41」需在可见播放器 + 人工观察下完成。

### 保护规则（沿用）
1. 日常改动优先使用 `.\build.ps1 -Quick`；确需完整构建时用默认节流保护。
2. 清理 `Library\Bee` 只在 `-CleanBeeCache` 显式传参（确认缓存损坏/构建异常）时执行，不要默认清缓存。
3. 未完成 BIOS/散热/PSU 核查前，不得用反复重试构建作为验证方式。

## 三、构建卡死处理（重点：2026-08-17 多次遇到）

### 症状

- Tuanjie 进程启动后 **4 分钟无新日志**
- 指定的 `-logFile`（如 `direct_*.log`）**没有创建**
- CPU 基本不动
- 或授权客户端（`Tuanjie.Licensing.Client.exe`）状态异常

### 根因

**不是代码编译错误**（`direct_compile.log` 未创建 = 还没到项目加载阶段），而是 **Tuanjie 启动早期被授权握手 / 残留进程 / Licensing Client 状态阻塞**——环境时序问题，偶发。

### 标准行动（按顺序，卡住时**不要直接重复 build.ps1**）

```powershell
# ① 先诊断：自动清理残留 + 验证授权客户端 + 带超时试编译
.\scripts\diagnose_tuanjie.ps1 -StartupTimeoutSec 120

# 如果 direct_compile.log 未创建，使用 full-access PowerShell 重跑：
# build.ps1 / Tuanjie 的授权初始化可能被 workspace 沙箱拦截。

# 诊断脚本会输出关键结论：
#   - direct_compile.log 已创建 → 环境正常，编辑器能启动 → 直接构建
#   - direct_compile.log 未创建 → 启动早期卡死 → 看授权/残留
#   - 授权客户端存活 → 授权握手正常

# ② 环境健康后正常构建
.\build.ps1

# ③ 若仍卡（极少）：手动杀干净重试一次
Stop-Process -Name Tuanjie -Force -ErrorAction SilentlyContinue
Stop-Process -Name TuanjieCrashHandler32 -Force -ErrorAction SilentlyContinue
Stop-Process -Name Tuanjie.Licensing.Client -Force -ErrorAction SilentlyContinue
.\build.ps1
```

### 判断"卡在哪个阶段"（日志定位法）

| 现象 | 结论 |
|------|------|
| `-logFile` 未创建 + CPU 不动 | 启动早期（授权握手/启动器）→ 环境问题 |
| log 已创建但无 `Begin MonoManager ReloadAssembly` | 项目加载前（License/Subsystem） |
| log 有 `error CSxxxx` | 真实编译错误 → 修代码 |
| log 有 `Scripts have compiler errors` | 编译错误 → 读错误行修代码 |

### 已踩过的坑（P/Invoke / 环境）

1. **构建必须在沙箱 `danger-full-access` 下执行**：`Start-Process Tuanjie.exe` 被 workspace-write 沙箱拒绝（`Access is denied`）。首次被拒后**同命令升级重试一次**。
2. **`build.ps1 -Quick` 只验证编译，不更新 `Build/DesktopPet.exe`**——需要真机时**必须跑完整 `.\build.ps1`**，否则运行的是旧 exe（2026-08-17 实测踩过）。
3. **退出码读取**：`Start-Process -NoNewWindow` 下 `$proc.ExitCode` 偶发为空时，不能据旧日志推断成功；脚本会要求进程退出码、本次新鲜 Unity 日志和明确成功标记全部成立。
4. **ILPP 陈旧 PID**：强杀 Tuanjie 后若 `Library\ilpp.pid` 仍存在，新版 `build.ps1` 会校验进程身份和启动时间；已退出、PID 复用的标记会安全清理，活动或身份不明且无法证明复用的进程则拒绝删除。
5. **32 位进程无 `SetWindowLongPtrW/GetWindowLongPtrW`**（`EntryPointNotFoundException` 杀线程）——P/Invoke 用 `SetWindowLongW/GetWindowLongW`。
6. **PS 5.1 无 `?:` 三元运算符**——脚本里避免（构建脚本本身已兼容）。
7. **`direct_compile.log` 留痕**：诊断脚本在 `logs/build/direct_compile.log` 留下最近一次试编译日志，作为判断依据。

### ILPP PID 标记的身份校验

`Library\ilpp.pid` 只记录 PID，Windows 进程退出后该 PID 可能被无关进程（常见为 `conhost`）复用。因此 `build.ps1` 不再把“PID 仍存在”直接当作活动 ILPP：进程身份匹配 ILPP/Bee/UnityLinker/IL2CPP 时阻止构建；若进程启动时间明显晚于标记写入时间，则判定为 PID 复用并安全清理；身份不明且无法证明复用时仍保守阻止，避免两个编辑器并发操作同一 `Library`。

## 四、验证闭环与验收门槛

| 层级 | 命令 | 通过标准 |
|------|------|---------|
| 编译 | `.\build.ps1 -Quick` | `[OK] Build succeeded! (mm:ss)` |
| 完整构建 | `.\build.ps1` | `[OK] Output: Build/DesktopPet.exe` |
| EditMode | `.\build.ps1 -RunTests` | `test_results.xml` 根节点 `failed=0`（含 Ignore 时根结果可为 `Skipped:Ignored`，仍算通过）；门禁会在跑前删旧结果、跑后校验；**2026-08-31 已修复**（原因 `-runTests` 与 `-quit` 同传导致测试运行器提前退出不写结果） |
| 冒烟 | `node scripts/test/smoke/runtime_smoke.cjs` | `[PASS]` + 生产记忆零污染 |
| 人工 | 启动 exe | 桌宠落地、功能正常 |

> **AI 铁则**：功能级改动**必须先编译+测试通过**，再更新模块文档；文档只记录已验证的代码真相（AGENTS.md）。

### 2026-09-04 最新验证记录

- `build.ps1 -Quick`：通过，`[OK] Build succeeded!`，CPU 峰值 23%。
- `build.ps1`：通过，`[OK] Build succeeded!`，CPU 峰值 32%，产出 `Build/DesktopPet.exe`。
- `build.ps1 -RunTests`：通过，EditMode `failed=0`；结果为 160 用例、159 passed、0 failed、1 ignored（环境目录缺失导致的忽略不计为失败）。
- `node scripts/test/runtime_smoke.cjs --verbose`：隔离运行通过，生产数据未参与，测试后无残留 `DesktopPet` 进程。
- 五个节日主题：各自完成 `list/status/off`、四类 Unity 截图和退出检查；OS 级截图仅作辅助，正式视觉证据以 Unity 截图为准。
- 本轮为文档同步，不重新运行上述构建；若后续修改 C#，必须重新执行完整闭环。

### 2026-09-14 构建管线稳定性复测

- `build.ps1` 默认保留 Hub 已刷新的 `Tuanjie.Licensing.Client`；只有传入 `-ResetLicensingClient` 才会显式重置授权客户端，避免普通构建在授权握手前主动丢失令牌。
- `-RunTests` 仅验证新生成的 EditMode 结果，不要求生成 `DesktopPet.exe`；Player 输出新鲜度校验只适用于完整构建。增量构建可能复用 launcher exe，完整构建门禁接受本次更新的 exe、`DesktopPet_Data` 文件或 `UnityPlayer.dll`，同时要求本次构建日志的新鲜成功标记。
- 在 8/32 逻辑核、`BelowNormal` 优先级下，Quick、EditMode（175 total、174 passed、0 failed、1 ignored）与临时输出目录的完整构建均通过；完整构建 CPU 均值 20%、峰值 30%。
- 对本次临时 Player 的隔离首启/页面切换/截图/正常退出冒烟通过，测试目录自动清理，生产数据 SHA-256 未变化；运行中的生产桌宠未被终止。

## 五、给 codex 等代理的执行建议

1. **卡住先诊断，别盲目重试**：`diagnose_tuanjie.ps1` 30 秒内给出结论，比反复 `build.ps1` 干等 4 分钟高效。
2. **构建后核对 Player 产物**：先看 `build.ps1` 的 `[OK] Output` 与本次日志成功标记；增量构建可复用 exe 启动器，应核对 `Build\DesktopPet_Data\Managed\Assembly-CSharp.dll` 等 Player 文件是否为本次产物，避免旧代码误测。
3. **改动涉及外置窗口/渲染**：完整构建 + 冒烟 + 真机人工，三层都过才算完成。
4. **失败时记录**：把 `direct_compile.log` 尾部 20 行 + 卡死现象写进验收报告，供下一轮定位。

---

## 相关文档
- [`development-standards.md`](development-standards.md) §6.1 — 构建与测试命令规范
- [`code-truth-architecture.md`](code-truth-architecture.md) §八 — 构建与测试真相
- [`project-bugs-and-acceptance.md`](project-bugs-and-acceptance.md) §3.1 — 构建链路验收点
- [`ui-acceptance-checklist.md`](ui-acceptance-checklist.md) §六 — 验收执行脚本骨架
- `scripts/diagnose_tuanjie.ps1` — 构建环境诊断/恢复脚本（本文档核心工具）
