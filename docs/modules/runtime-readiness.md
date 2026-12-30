# 运行时状态与请求恢复

## 2026-12-30 · 运行图与回执

[组件装配](component-runtime.md)列出了可选配置和就绪检查。追查运动失效时分别看配置中的 `motion.m17`、信号中的 `motor`、`body.submit` 的请求次数和 `body.commit` 的呈现次数。查看屏幕避让时，只有实际净空核验产生的 `cleared` 才代表让位成功。Bridge 不支持提醒回执时会报告 `synced-no-reminder-receipt`。

## 2026-12-21 日用 R29 · 连续的手部动作与神态

[实机同屏](../decisions/2026-12-21-life-and-work.html#vision-handoff)及[复核记录](../evidence/desktop-attention.md)基于日用分支的独立 Windows Player。当前安装版未更新。

- `LifeRepose` 在已有轻负担拢手时允许身体换向、起步和停步。新支撑仍需站稳。自然用力、竞争目标、用户接管与权限变化可结束当前意图。观察窗口不再主动清空双手。
- `M18Goal.Portable` 限定随身体移动的手部意图，排除外部目标和有支撑要求的手臂。`M17Backend` 对移动请求只传延续许可。工作进程仅沿本次引用的已接受父段，在胸廓坐标下取分支点的臂姿，作为下一段全身模型的输入。保留步相、原时长与碰撞检查。重算时仍按该分支取样，拒绝的目标不能留给下次移动。安装脚本与启动校验已同步工作进程摘要，旧版程序与新版工作进程不可混搭。
- `AstralHand` 在躯干局部测手腕速度，按另一侧手腕、相对高度及视点改变掌心朝向与各指弯曲。接触受原手部层约束。身体仍走统一姿态提交。手指用现有表现层调节，未训练新模型。
- 注视自己的手时按角色眼高、臂长与手长限制举手高度。近脸位置的修正会等手腕不再快速上升。神态根据投入、进展和落空调节眼睑、眉形、嘴角和余韵，保留原眨眼、说话和接管边界。

## 2026-12-21 日用 R28 · 回身时手上还在做什么

[实机同屏](../decisions/2026-12-21-life-and-work.html#vision-turn)及[复核记录](../evidence/desktop-attention.md)来自隔离 Windows Player。

- 窗口边界采样保留所选轨迹本轮匹配的变化。多个窗口同时移动时，另一扇窗的高分不能顶替这次观察的依据。只在粗网格里用位置与大小关联，重叠或交错时有认错的可能。
- `DesktopAttention` 分开记录曾经对准和最近头眼是否仍对准。窗口越过背后时可看向矩形内部，按观测到的网格变化间隔保留跟随。回身优先恢复进入前的朝向目标，待身体回稳再接受日常姿态。用户接管、撤权和离开仍可打断。
- `LifeRepose` 保留已有的拢手意图。空手时，实际对准、发生位移且距离缩短，才有机会根据手臂负担、窗口高度与肩侧空间给动作模型提一个手腕和上身目标。转身期间仍可能短暂垂手。已调动的手不会因自身移动再次触发观察。

## 2026-12-21 日用 R27 · 身后的桌面

[实机对照](../decisions/2026-12-21-life-and-work.html#vision-desktop)和[复核记录](../evidence/desktop-attention.md)对应独立 Windows Player。未替换安装版。

日用 M18 接管时，用户在前，窗口位于屏幕后方的平面。`M15DesktopSense` 在物理像素坐标下读取 64 × 36 格的窗口边界，`LifeInquiry` 判断当前这一笔变化是否属于所选轨迹。遗留的注视预测本身不能为其他窗口申请转身。`DesktopAttention` 结合身体位置、转身代价、好奇、疲劳、熟悉程度和变化持续性决定是否借用全身朝向。头眼已经偏到极限而身体仍朝错方向时，不能把这次请求当作有效注视。姿态回执表示转向和注视成立，不能说明她读到了内容。

托盘关闭窗口观察后不再以窗口变化驱动日用观察。任务、专注、直接呼唤和用户控制保留优先级。丢失权限会清除相应目标，可留下不含屏幕位置的回正请求。已有授权区域和环境变化入口在日用接管期间也走同一仲裁，原先的前台切换不再额外抢一次注视。本轮仅用真实窗口几何复核。没有新增默认截图、应用内容识别、工具调用或外发。

## 2026-12-21 日用 R26 · 连续的自主日常

[评审入口与录像](../decisions/2026-12-21-life-and-work.html#vision-continuity)对应隔离的 Windows 日用 Player。安装版与开机入口未改。

日用动作接管完成后，`ThinkM18` 保留本次原始感知，先让现有任务、用户控制和专注逻辑参与仲裁。安静时 `LifeContinuity` 结合手臂实际抬高、双手负荷、姿态稳定性、注视是否跟上，以及站过的位置，决定是否继续观察、腾出空间或保持原状。与当前观察同侧的被动注视可共用目标。观察可以借用已经在维持支撑的手，原支撑仍须按实际负荷决定是否继续。没有原支撑时不凭空创建。主动伸手、提醒或用户接管仍能让当前观察让位。收手会有短暂神态变化，较慢衰减的熟悉度、疲劳和疑问仍影响下一次选择。该状态只在本次会话内存在，没有新增工具权限或持久化的用户轨迹。

日用自主换位与鼠标靠近分开判断停止条件。只读到走动指令、转身或脚步被挡住，均不视为到过新位置。托盘限制走动、专注计时、私密桌面和现场观察有各自的限制。普通构建及未接管的 M4 回退不启用这层行为。

隔离复核时才设置 `FX_R26_REVIEW=1`。`FX_R26_EMPTY=1` 隔离指针和外部感知，`FX_R26_SEED` 供同起点复核，`FX_R26_BASELINE=1` 可关闭本轮行为。录制另设 `FX_R26_SECONDS`，仅接受带 `.test_mode` 的指定 scratch 日用账户，时长 10 至 660 秒。首次角色提交后记录角色透明层、位置和时间，结束自动退出。使用 `python -B scripts/daily/film.py <账户>/life.bin <账户>/life.mp4` 按时间戳输出无声视频，需要 Pillow 和 imageio-ffmpeg。原始帧很大，448 × 416 时十分钟约需 13.4 GB 可用空间。该证据不包含整个桌面的合成、原生键鼠打断或用户主观评分。

## 2026-12-21 日用 R25

Windows 日用构建与普通构建分开。日用构建采用 `%LOCALAPPDATA%\FuXuan\DailyData`，原安装和研究数据不迁入。带测试标记的指定 scratch 目录用作独立账户。日用模式将 [R25 注意力与空间设计](../decisions/2026-12-21-life-and-work.html) 的动作接回正常聊天、托盘与提醒。托盘可回到自由日常或选择流光观察。MotionBricks 未就绪时保留 M4，确认进入新版需看实际姿态提交。早期动作证据见[星下观察](../evidence/astrolabe.md)，不作为本次日用验收。

日用角色透明窗随主循环提交，取消第二道固定限帧，直接转换预乘像素。降档后根据当前档位可达的帧率和系统负载判断能否恢复。骨骼求解复用单次未变化的矩阵，衣物按帧及每轮迭代复用不变数据，仍保留碰撞和子步。启动第一分钟每五秒输出一次 `[DailyFPS]`。其中 `presented` 是成功提交角色透明窗的平均频率，`panel` 表示经典面板，独立 WebView2 的开关请看 `[WebChat]`。

2026-12-21 17:17:28 的 EditMode 结果共 1,006 项，通过 1,002 项、跳过 4 项、失败 0 项。日用隔离 Player 文件时间 17:18:46，原生宿主 17:05:18。两次本机隔离试跑都完成 MotionBricks 姿态提交、独立窗打开与收起恢复、认证事件流和真实本地模型回复。第一次打开窗口后各五秒统计约 51–60 次提交每秒。相同短问候在模型加载期间耗时 27.16 秒，两模型驻留后耗时 0.76 秒。数据仅代表这两次本机试跑。没有用测试信箱结果推断原生按键、系统冷登录、屏幕实际刷新率或陌生人体验。


> **文档作用**: 描述桌宠启动自检、请求状态、取消/失败恢复、云端保护和外置窗口恢复；修改启动依赖、请求生命周期或退出流程前必读。
> **基本架构**: `RuntimeReadinessService` 负责本地/桥接/云端就绪状态，`ChatManager` 负责请求生命周期，`DesktopPet` 与 `WindowOverlay` 负责关闭、DWM 和置顶恢复。
> **开发历史迭代**: 2026-08-21 建立就绪层；2026-08-26 补充异常会话、DWM 重建和置顶看门狗；2026-08-27 补充桥接任务取消与请求失败最终态；2026-09-04 补充按测试数据根目录隔离的单实例互斥验证、节日动态主动重绘复测和 Windows 会话结束退出通知。
> **编写注意事项**: 云端就绪检查不得发起付费探测；测试必须使用隔离数据目录；构建被权限或宿主环境阻断时只能记录为未验证。

本模块记录 2026-08-21 起加入的运行时安全层，以下内容以当前代码和验证记录为准。

## 一、文档作用

本模块供修改启动依赖、请求生命周期、取消恢复、外置窗口和云端保护的开发者与 AI 代理使用。

## 二、基本架构

### 基础组件装配收口（2026-11-09）

DesktopPet.Start 不再内联创建 PerformanceMonitor、MotionMemoryManager、WindowOverlay、MainThreadDispatcher、SystemTrayManager；四项走 ProductComposition.AttachStartupFoundation，三项走 AttachWindowFoundation，创建时机保持在物理初始化后、产品功能前，性能监控仍在物理初始化前。已有单例不被重复添加，场景已挂载的组件复用。独立工程 Quick、EditMode 398 项（394 通过 / 0 失败 / 4 跳过）、临时 Player 与隔离启动通过；真实档位切换、托盘交互、关机/注销和外部宿主兼容未验证，见 [装配证据](../evidence/desktoppet-foundation-composition-20261109.md)。

`RuntimeReadinessService` reports local Ollama, bridge, and cloud configuration state. Cloud readiness is configuration-only; it never makes a paid probe. Local readiness is true only when Ollama responds and the configured model tag is present in `/api/tags`; this is an LLM service check, not a check for Live2D model resources. In a standalone player, `LocalLLMClient` can start the standard Ollama application/CLI when the first local health check finds the API offline, then performs one delayed retry. The readiness layer does not import arbitrary local weight files and does not register a general LLM provider.

`ChatManager` exposes a request lifecycle through `RequestStage`, `RequestStatusText`, and `OnRequestStatusChanged`. The stages cover thinking, local generation, cloud connection, streaming, tool execution, retry, error, and cancellation.

`CancelCurrentRequest()` immediately stops the active coroutine, clears queued messages, releases the waiting state, and leaves the input usable. The embedded and external chat buttons use the same cancellation path.

`ChatManager` now distinguishes a published final reply from a failed request. Only a published reply transitions the status back to `Idle` and starts quality review, reflection, personality evolution, and background knowledge work; failures keep `Error` visible. When a queued message starts, the completed coroutine clears its own reference before launching the next one, so the watchdog and cancellation path retain the new coroutine handle.

OpenClaw task cancellation has a separate bridge-level guard: `OpenClawBridge.RequestTaskCancellation()` is non-blocking and is called during `DesktopPet.BeginShutdown()`. The task loop checks it before polling, then confirms cancellation through `/task/{id}/cancel`; a 2xx transport response without `success=true` is not treated as a successful cancellation.

## 三、开发历史迭代

The title status changes as the request moves through the lifecycle, so a slow local model, a network retry, or a tool execution is distinguishable from a frozen window.

DesktopPet startup recovery uses a consecutive-abnormal-session watchdog. Production `PlayerPrefs` are not modified in `.test_mode`; a session that remains stable for 60 seconds clears the abnormal counter and the DWM fallback flag. After sleep or GPU recovery, `WindowOverlay` still performs a delayed DWM rebuild in fallback mode instead of returning early with an invisible layered window.

`WindowOverlay` also maintains a lightweight topmost watchdog. Every two seconds it reapplies `HWND_TOPMOST` without activating the window, restores a hidden main window, or reacquires a stale Unity handle and reapplies the full overlay configuration. This prevents external windows, tray restore, and DWM resets from silently lowering the pet's Z-order. Since 2026-12-26 the watchdog (`EnsureTopMostAndVisible`) and non-boot `ApplyNow()` calls refuse to reveal the window while `_bootWaiting` is set; only `RetryApply` reveals a boot-handoff surface once transparency is configured.

## 夜间启动白屏双层防护（2026-12-26 已验证）

**根因链**：引擎原生 `UnityWndClass` 窗口在进程启动即创建并带标题栏、白色客户区可见；`WindowOverlay.Start` 要等场景与 3D 模型/材质初始化完成（实测约 2.5–3.5s）后才运行，再等 5 帧重试才把窗口转透明。仅写 `WS_EX_LAYERED`/`DwmExtendFrameIntoClientArea` 无效——图形设备初始化（`OnApplicationPause`/交换链建立）会**重置窗口样式并重新显示**，把约 1 秒纯白全屏窗口送回桌面（曾用像素抓取验证 `whiteFrac=0.992`）。

1. **静默启动器 `FuXuan.exe`（首选入口，全构建打包）**：`scripts/daily/QuietStart.cs` 用从未显示的父 HWND 和 `-parentHWND`/`-popupwindow` 包住引擎首窗；`WindowOverlay.PrepareDailyWindow` 已**解除 `#if FX_DAILY` 限制**（全 Windows Player 可用），接管后保持 `_bootWaiting=true`，`ApplyNow` 透明就绪后用 `SW_SHOWNA + SWP_NOACTIVATE` 显示且**不再调用 `SetForegroundWindow` 抢焦点**。`SystemTrayManager` 自启注册表、`start-pet.cmd` 与 Inno 安装器图标/postinstall 均指向 `FuXuan.exe`（存在时）。`RetryApply` 等待首窗时缩为 1 帧且 5 次失败后安全兜底显示主窗，杜绝进程卡成不可见状态。
2. **裸 `DesktopPet.exe` 直启保护**：新增 `Assets/Scripts/StartupWindowGuard.cs`（纯主线程执行，避免跨线程 `SetParent` 死锁）：`AfterAssembliesLoaded`/`BeforeSceneLoad` 创建永不显示的进程内父 HWND 并把主窗 `SetParent` 进去（DWM 合成层不可见，引擎重设样式也透不出），`AfterSceneLoad` 场景内协程在 2 个真实 `WaitForEndOfFrame` 相机透明黑（alpha=0）渲染后立即脱离父窗并无激活显示。`WindowOverlay.FindUnityWindow` 增加 `ShieldedChildHandle` 回退以识别受护子窗。调试旁路：环境变量 `FU_XUAN_NO_BOOT_HIDE=1`。
3. **量化验收**（`python -B scripts/test/startup_white_flash_verify.py <BUILD_DIR> <scratch_out>`，10ms 轮询窗口树 + 每 150ms 只截本测试窗口矩形像素测白屏占比，不切换桌面）：在 `FX_DAILY` 与非 `FX_DAILY` 默认构建上均通过（`whiteflash-daily-07` / `whiteflash-default-01` rc=0）：
   - `FuXuan.exe`：无透明遮罩可见时间 `0.0ms`，白像素占比 `0.0`，首次可见时刻即透明就绪时刻（本轮约 4.16–4.48s），全程前台焦点未被桌宠夺取（`tookForegroundFocus=false`）。
   - 直接 `DesktopPet.exe`：无透明遮罩可见时间 `0.0ms`，最大白像素占比 `0.0002–0.0003`（小于万分之一，非白屏），首次可见即透明就绪（约 4.0–4.36s）；裸 exe 的初始前台由引擎原生窗口在进程创建时获取（早于托管代码），`FuXuan.exe` 才是零前台抢占入口。
   - **边界**：本轮验证为当前交互桌面窗口元数据 + 窗口区域像素比例，未测所有显卡驱动冷启动、系统真实冷登录或显示器亮度曲线；当前首窗保持隐藏至场景帧管线就绪约 4s 才透明出现（期间屏幕无白框也无窗口），尚未做亚秒级提前亮相。

For Windows shutdown or logoff, the hooked Unity window explicitly returns success for `WM_QUERYENDSESSION`. It waits for confirmed `WM_ENDSESSION` before invoking `DesktopPet`'s idempotent shutdown callback, so cancelling a pending shutdown does not tear down the external window early. The callback reuses the existing cleanup order: external window thread first, in-flight task cancellation request, log detach, and mutex release. A real OS shutdown/logoff observation is still required before this risk can be closed completely.

## 四、编写注意事项

### 成本保护

`--no-cloud` or `FU_XUAN_NO_CLOUD=1` blocks `ApiClient` requests before HTTP and token accounting. `--ollama` / `--local` continue to enforce local-only chat. No API key is stored in code or logs.

### 其他注意事项

- Ollama bootstrap is disabled in the Unity Editor and `.test_mode`, uses `OLLAMA_EXE` first and then the standard per-user/Program Files paths, and has a 60-second launch cooldown to avoid spawning duplicate processes during repeated readiness checks.
- DesktopPet autostart is stored as a Windows `REG_SZ`; the registry bridge must encode values as UTF-16LE. The reader keeps a UTF-8 fallback so values written by older builds are migrated on the next successful startup.
- Build/test force-termination must not be treated as proof of a DesktopPet crash. The watchdog therefore resets after a stable session and skips production crash state entirely in `.test_mode`.
- DesktopPet 的单实例互斥名按规范化后的 `DataPathConfig.DataRoot` 生成稳定哈希后分域：同一数据根仍保持单实例，`FU_XUAN_DATA` 指向不同临时目录的测试播放器可以并行启动；生成失败时回退到固定默认锁名以保持安全性。
- `runtime_smoke.cjs`（现位于 `scripts/test/smoke/`，旧路径为兼容 wrapper）仅接受系统临时目录中以 `fuxuan_smoke_test` 开头、无符号链接且不与生产根重叠的目录；它只结束自己创建的 PID，并按文件存在性、SHA-256 与修改时间（`mtimeMs`）比较受保护生产数据。`--startup-only` 只验证启动、外置窗口切换与自退出（不截图、不聊天）；`--keep-alive` 保留 `.test_mode` 和隔离目录，`--keep-artifacts` 保留诊断产物但仍结束测试实例。
- 隐藏启动的隔离播放器会使 Unity 主窗口暂不可见。`WindowOverlay` 枚举同进程窗口时将类名含 `Unity` 的隐藏窗口仅作为最后回退候选，仍优先产品标题、主窗口句柄和可见窗口，并排除外置聊天窗口。

### 验证方法

Run the project diagnostic after adding or changing C#:

```powershell
.\scripts\diagnose_tuanjie.ps1 -StartupTimeoutSec 120
.\build.ps1 -RunTests -DataRoot $isolatedData
```

The data root must be temporary and contain `.test_mode`; production memory and personality files must not be used by automated tests. The Tuanjie wrapper may report an empty process exit code in the host environment, so `direct_compile.log` and the actual compiler error list are the authoritative compile evidence.

## 2026-09-11 首启与数据保留验证

- 首启界面状态保存到用户数据根目录的 `ui_experience_state.json`，不放进安装目录；正式软件覆盖更新后，聊天记录、偏好、记忆、设置和该状态文件均保留。
- 自启不再由 `DesktopPet` 的首次启动逻辑自动写入注册表。既有注册表值继续由 `SystemTrayManager` 读取并保留；新用户只能从欢迎页或托盘菜单明确开启。
- 运行时测试模式检查 `DataPathConfig.IsTestMode`：欢迎页的自启选择只记录测试状态、不触碰真实 HKCU。`runtime_smoke.cjs --ui-experience-only`（`scripts/test/smoke/runtime_smoke.cjs`）在临时 `FU_XUAN_DATA` 下验证欢迎/版本中心截图、应用自退出及生产数据零污染。

## 2026-08-21 verification

- Host user `FU\\25295`: `build.ps1 -RunTests` completed with exit code 0 and refreshed the build log; the editor did not refresh `test_results.xml`, so the existing 114/114 XML is not counted as a fresh test run.
- Host user `FU\\25295`: full `build.ps1` completed in 45 seconds and regenerated `Build/DesktopPet.exe` at 14:48:27.
- `node --check code/desktop_unity/openclaw_bridge.js`: passed.
- `node scripts/test/runtime_smoke.cjs --verbose`: passed. The isolated run covered view switching, external-panel clicks, approval injection, three window sizes, zero `NullReferenceException`, and unchanged production memory mtimes; the temporary test directory was removed afterward.
- 2026-08-24: `build.ps1 -Quick` passed under the real user account after the autostart registry encoding fix and Ollama bootstrap change. A fresh EditMode XML result was not produced by this invocation, so the historical test count is not treated as a new test run.
- 2026-08-26: `build.ps1 -Quick` and full `build.ps1` passed after the crash-watchdog/DWM recovery change. Isolated `runtime_smoke.cjs --verbose` passed with zero NRE and zero production-memory pollution; the production player logged stable-session confirmation after 60 seconds and completed DWM transparency setup.
- 2026-08-26: `build.ps1 -Quick` and full `build.ps1` passed after adding the non-activating topmost watchdog. The rebuilt player started successfully and reported DWM transparency setup; elevated process inspection confirmed the player remained running in the interactive session.
- 2026-08-26: `DesktopPet` now routes tray exit, test exit, `OnApplicationQuit`, and `OnDestroy` through one idempotent `BeginShutdown` path; it closes the external window thread before Unity render resources are destroyed and avoids manually invoking `OnDestroy`.
- 2026-08-26: `ExternalChatWindow.Shutdown()` now records the shutdown request before checking `IsCreated`; a window thread that is still between startup and `IsCreated=true` exits before completing native-window initialization, and an already-exiting thread cannot be duplicated by `EnsureCreated()`.
- 2026-08-26: Quick and full build passed; the rebuilt `Build/DesktopPet.exe` passed isolated `runtime_smoke.cjs --verbose` with all view/external-click/approval/emote paths, three window sizes, zero NRE, and unchanged production-memory mtimes. The EditMode XML was not refreshed and remains historical 114/114, so it is not counted as a fresh test result.
- 2026-08-27: Quick and full build passed after bridge task-cancellation/error-classification changes; isolated `runtime_smoke.cjs --verbose` passed with zero NRE, complete self-exit, and zero production-memory pollution. The EditMode XML remains historical 114/114 and is not counted as a fresh test result.
- 2026-08-27: `ChatManager` request finalization now keeps failed requests in `RequestStage.Error`, skips success-only quality/background work, and clears the completed coroutine reference before starting a queued request. Quick/full build and isolated `runtime_smoke.cjs --verbose` passed; the EditMode XML remains historical 114/114.
- 2026-08-29: Added test-mode `@@sim`/`@@input` runtime input simulation for status, click, drag, reset, and release. The rebuilt player passed Quick/full build and isolated `runtime_smoke.cjs --verbose`; the smoke run covered simulated dragging, the existing UI/external-window path, zero NRE, and unchanged production-memory mtimes.
- 2026-09-04: DesktopPet 单实例锁改为按 `DataPathConfig.DataRoot` 隔离。Quick、完整构建、EditMode、隔离 `runtime_smoke.cjs --verbose`、端午逐主题评测和两个不同 `FU_XUAN_DATA` 根目录并行启动验证均通过；生产数据未参与测试。
- 2026-09-04 节日统一预验收：五个正式主题分别在临时数据根目录完成 `@@view:open`、`@@view:list/chat`、主题切换、`list/status/off`、四张 Unity 截图和 `@@test:quit`；每个目录无 NRE，截图视觉预评分 91/92/91/91/91。`@@view:list/chat` 只证明自动化的小/大界面状态，真实 GUI 双击展开和拖拽/收回仍需负责人签字后才能关闭 T3/T5。
- 2026-09-04 动态复测：提交 `b531d03` 后，节日动态时钟由 `UpdateMotion()` 统一推进，RightPanel 按 30～60 FPS 主动请求透明窗口重绘；五个主题的隔离评测、完整构建和 `runtime_smoke.cjs --verbose` 均通过，生产数据零污染。
- 2026-09-04 系统会话结束复测：`WindowOverlay` 增加 `WM_QUERYENDSESSION`/`WM_ENDSESSION` 处理；对隔离实例发送非破坏性的会话消息探针后，收到 Windows 会话结束日志并进入 `DesktopPet.BeginShutdown`，无异常。Quick、完整构建和隔离 `runtime_smoke.cjs --verbose` 均通过；真实关机/注销仍待人工观察。
## 2026-09-13 本地模型状态与自启隔离

- 模型设置页的“检查连接”复用真实聊天健康检查；服务不可达、缺少当前模型和模型就绪三种结果会直接反馈给用户。
- `SystemTrayManager` 在 `DataPathConfig.IsTestMode` 时不读取、迁移或写入 HKCU 开机自启项；`SetAutoStart` 只更新进程内状态，避免临时构建把正式自启指向 `%TEMP%`。
> **2026-09-14 稳定发布基线**：桌宠维持主屏运行策略。聊天面板按 Windows 工作区夹紧，工作区变化后切换视图会重新计算安全位置；本地模型错误会保留实际健康检查原因并显示给用户，不会因打开设置页隐式启动 Ollama。

### 测试模式偏好/截屏隔离与启动退出闭环（2026-11-16）

- `DesktopPet` 的 `SafePrefs*`、`MarkCleanExit` 与 `_suspend_time` 读取、`ExternalChatWindow.SavePos`/`GetSavedPos` 以及 `VisualHeartbeat.Update` 在 `DataPathConfig.IsTestMode` 为真时跳过全局 `PlayerPrefs` 读写与桌面截屏；`DesktopPet.BeginShutdown` 改为无条件调用 `ExternalChatWindow.Shutdown()`，避免窗口线程创建后尚未完成原生窗口初始化时漏掉关闭。
- 新增 `StartupShutdownIsolationTests`（6 项全过），并在 `scripts/test/smoke/runtime_smoke.cjs` 新增 `--startup-only` 与生产文件 `mtimeMs` 零污染校验；`Build/DesktopPet_Data/Managed/Assembly-CSharp.dll` 刷新后，`.\build.ps1 -Quick`、EditMode 测试 404 项（400 通过 / 0 失败 / 4 既定跳过）及 `node scripts/test/smoke/runtime_smoke.cjs --startup-only --verbose` 均通过。

## 2026-12-13 Bridge 进程恢复

SQLite 历史开关开启后，重启仅恢复可展示的历史。原运行中的任务记录为中断，任务卡提示“结果未知”。外部执行器可能已经产生效果，恢复进程不会自动重试。请核实结果后再决定是否重新交办。新进程不继承活动轮、审批、运行时租约和控制权；迟到回复不能完成新轮。

原生窗口重新连接时保留本地草稿，用户主动发送后才创建新轮次。JSON 默认模式仍使用进程内会话。详细验证与限制见[后端审计](bridge-communication.md#2026-12-13-后端-p0-审计与隔离验收)。
