# R37 动态陪伴候选：通用局部像素变化与「视觉→短看→收回」对照（B5）

> 状态：**独立分支评审中候选，未放行到日用默认 `daily` 配置，未 push、未合 main。**
> 本文只记录已在隔离私有桌面与 EditMode 中验证的代码真相与实测数字。基线提交为 `45b0c821`，开发分支 `feat/r37-kimi-dynamic`。

## 1. 组件与换装方式

| 部件 | 位置 | 换装方式 |
|------|------|----------|
| 像素检测器接口 `IScreenChangeDetector` | `code/desktop_unity/Assets/Scripts/Core/M2/ScreenChanges.cs` | `ScreenChanges`（旧稀疏块均值）与 `RegionChangeDetector`（新网格采样点差）共同实现，票据沿用 `ScreenChanges.CaptureTicket`，接口暴露 `AvgSubmitMs/MaxSubmitMs/ProducedCount/ResetBaseline`。 |
| `RegionChangeDetector` | 同文件尾部（不新增 `.meta`） | 步长 3 像素采样，先算逐采样点 RGB 绝对差再聚合到 40×28 网格，消除块均值抵消；激活为变化样本比例 ≥.18 或均值差 ≥ 原 `profile.blockDifference`（**未降低全局阈值**）；簇强度仍要求 ≥ `profile.hotspotStrength` 且簇能量 ≥.5；近等能簇（≥maxE×.85）按距上次报告点最远的新颖度决胜，避免消失/出现同帧时总挑旧位置。 |
| 策略侧 `ContextAttention37` | `Core/M4/ContextAttention37.cs` | 实现 `IContextAttention37.CreatePixelDetector` 返回 `RegionChangeDetector`。`daily` 的 `shared37` 不实现该接口，渲染器工厂 `CreateScreenChangeDetector` 回退 `new ScreenChanges(profile)`。trace 列 `pixDet` 在 `daily` 实测为 `legacy`、`r37dyn` 为 `region`。不改 RMCS 单元数（102）与端口白名单。 |

- Profile 对照：`daily`（基线 `ScreenChanges` + `shared37`）vs `r37dyn`（`RegionChangeDetector` + `attention.context37` + `sensor.m15dyn`）；消融 `r37ctx`、负控 `r37dynoff` YAML 已在仓库 profile 中。
- 区域视觉单决策：`ObserveDesktop` 在 `context37` 下对**区域源**视觉热点不再回落旧 `DesktopAttention`（`if (s.Sense.Flow || (_desktopSample.Visual && !_desktopAmbient)) return;`），消除 B4c 闪动段 `23.88s` 旧 `observe` 续期自锁。已授权 ambient 雷达（与 `ScreenRegionAuthorized` 互斥）保留原非 Flow 路径（#2486）。
- 视觉 `.8s` 短挂起：新鲜像素热点在 `not-ready/occupied` 下最多挂起 `.8s`；`VisualAuthorized` 撤销、`!c.Authorized`、epoch 变化或超时立即清空（`Reset` 同步清理）。原冷却（同点 26s / 新点 8s / 最小强度 .22）与预算参数未放宽。
- `out-of-arc` 门禁：候选目标方位角与当前鼻尖朝向（头骨 `Cross(up, leftEye-rightEye)` 相对相机的水平方位角）差 >75° 时不发轻瞥，`Reason="out-of-arc"`；窗口开/缩放、移动、locus、视觉四类候选统一检查。笔尖方位输入 `NoseBearingDeg/HeadXFrac` 默认 `0/.5` 不破坏既有构造调用。

## 2. 权限、隐私与空场边界（#2480 / #2485 / #2486）

- `PollScreenPerception` 非探针分支恢复 `if (LifeReview.Empty) return;` 在 `PollShortcuts` 与 `PollDesktopPerception` 之前。
- 编译与宏：`_pixelCapturePaused/_pixelHitAccepted` 在无文件宏的 `ScreenAttention.cs` 声明；`_screenChanges` 为 `IScreenChangeDetector`；隐私熔断里的 `_desktopObservationRevoked/_m17Sense/_desktopHit` 收进 `#if UNITY_EDITOR || FX_DAILY`，非 `FX_DAILY` 仅置 `_pixelCapturePaused=false`；`CreateScreenChangeDetector` 在非 `FX_DAILY` 固定返回 `ScreenChanges`。非 `FX_DAILY` 独立 Player 全量构建已通过（见 §3）。
- `RegionChangeDetector.WipeBuffers()`：`Revoke()`、`ResetBaseline()`（以及 `Authorize` 换区经 `Revoke`）统一走 `WipeBuffers()` 清空 `_prevB/_prevG/_prevR` 三通道、`_pending`、`_lastPoint`（置 default）并递增 `_generation` 使旧 ticket 失效（三通道擦除本身正确）。**开销更正（BlueLake #2489 指出）**：`WipeBuffers` 每次仍会执行三次 `Array.Clear`，连续暂停期间每帧调用 `ResetBaseline` 依然会逐帧擦三次数组，并非 O(1)；更正 `msg#2488` 与本文早先「重复暂停为 O(1)」的错误表述。本轮不为此改 `.cs` 以保持录像 MVID 与源码严格对应。
- 测试中 `_ambientOptIn` 全程 `false`，窗口观察授权 `CanObserveWindows` 与像素区域授权 `ScreenRegionAuthorized` 分开统计。测试**未做**用户真实桌面的原生 GDI 抓屏（未抓屏外验证），仅用私有桌面内合成的 BGRA 图案字节流走正式 `PollScreenPerception` → `TryBegin/Submit` → `UpdateScreenObservation`（`canObserve` + `MouseQuiet`）→ `TryConsume` → `ReceiveDesktopHit` 路径。trace 中三组 `pixDrained` 均为 `0`（无热点被 `!canObserve` 静默吞掉）。

## 3. 编译与 EditMode 验证（与录像严格同一 C# 源码）

7 个改动的 `.cs` 最后修改时间均 ≤ `2026-12-31T03:58:18Z`；随后三次验证全部在之后完成：

1. EditMode 全量（`build.ps1 -RunTests`，隔离 `DataRoot`）：`logs/build/test_results.xml` `start-time="2026-12-31 03:59:00Z"`，`total=1756, passed=1750, failed=0, skipped=6`。新增 4 项测试：视觉挂起超时/撤权清除、`out-of-arc` 目标背向拒绝与同目标恢复对照、`RegionChangeDetector` 真实 C# 对照（滚动/细条/跳变/噪声/撤权）、非零 RGB 撤权三通道擦除与过期 ticket。
2. 非 `FX_DAILY` 普包独立 Player 构建（不传 `FU_XUAN_BUILD_DAILY`，`build.ps1 -OutputDir ...`）：日志末尾 `[OK] Build succeeded! (00:37)`，`rc=0`（`03:59:57Z` 完成）。
3. 日用隔离 Player 构建（`FU_XUAN_BUILD_DAILY=1`）：`[OK] Build succeeded! (00:33)`，`rc=0`（`04:00:37Z` 完成）。

三组 160s 对照共 6 个进程的 `runtime-assembly.json` 全部对应同一 MVID **`53877a7e44674283a612fd5c6562ac55`**，`units=102`；每个 `decode.json` 均 `complete=true, fully_decoded=true, dropped=0`（4800 帧，160.0s）。

## 4. 检测器离线 C# 对比（同 BGRA 序列直接喂两个 C# 类，960×640）

| 用例 | `RegionChangeDetector` | 旧 `ScreenChanges` |
|------|------------------------|--------------------|
| 滚动内部两帧（11px 与 12px 步长 × 29 相位 = 58 组） | **58/58** 检出，热点均落在滚动框内 | **0/58**（均值抵消+稀疏采样拍频） |
| 320×12 细条扫 31 个 y 位置 | **28/31**（漏 `y=[86,87,88]`，不针对坐标调参） | **0/31** |
| 160×80 等亮度块 `x=80→720→80→720` 单帧跳变落点 `Pixel.x` | `799.4, 160.6, 799.4`（3/3 指新位置） | 跳变落点 `160.0, 160.0`（停在旧位置） |
| 0.5% 稀疏随机噪声 60 帧 / 静止不变帧 | 0 误报 / 0 误报 | 0 误报 / 0 误报 |
| `Submit` 离线耗时 | avg `0.532ms`、max `0.989ms` | 约 `0.045ms` 均值量级 |

### 策略冷却碰撞复核（BlueLake #2489，记录不改半径）

`S1Dyn` 滚动在 `40.59s` 已产出热点，却到 `56.34s` 才短瞥：根因是该热点（`x≈.418`）与 `30.14s` 右块上次注视点（`x≈.517`）距离约 `.105 < VisualSameSpotRadius (.12)`，两个空间上独立的区域被归成「同一点」，触发了 `VisualSameSpotCooldown=26s` 冷却（从 `30.14s` 起算约 `56.14s` 冷却结束，随即在 `56.343s` 响应）。BlueLake 用纯策略对照只把第二个目标横坐标从 `.418` 改为 `.387`（`t=3` 第一件事、`t=13` 第二件事），第二次短瞥从 `29s` 提前到 `13s`，从整段丢失变为及时响应。**按评审要求：不针对该样本微调 `.12` 半径、不加业务特例**，仅记录为「基于单点距离的冷却半径会把相邻但不同的子区域合并」这一已知显著性分类局限。

### BlueLake #2487 独立泛化复测结论（未通过的边界如实保留、不按样本调参）

BlueLake 在 Editor 程序集 `2287e24ec6…` 独立离线复测确认：960×640 区域 12px 细条 `6→34/40`、907×613 局部滚动 11/12px `0→29/29`、等大亮块左右互换能换目标。同时给出以下**未通过项**（本文候选代码未为此修改参数或重跑掩盖）：

1. **全屏 2560×1600 授权区里的 320×12 横带：9 个位置全漏（0/9）**。原因机制：`RegionChangeDetector` 固定 40×28 网格在 2560×1600 上每格约 `64×57px`，12px 细条在每格内的变化样本比例/能量权重被稀释到激活或簇均值阈值以下。多尺度/自适应网格留作后续研究，本轮不靠调阈值凑数。
2. **低对比滚动（Δ47）与小进度区每帧 +8px：0/20**。Δ47 的归一化像素差低于共享的 `profile.blockDifference`（`.22`）阈值——该隐私/显著性阈值沿用旧组件未下调；小进度位移未形成足够网格能量簇。

## 5. 三组 160 秒同 MVID 隔离运行时对照

外部输入对齐：`pixsep` `max_abs_cursor_x_diff=0.0`、`mean_flow_rate_diff=0.001`。`pixchange` 固定外部探针 cell/caret/窗口脚本相同，但 trace 的 `wsX`（角色内部工作区游标，随各自自治行为分叉）最大差 `0.0352`。

### 5.1 `visualonly`（已授权静止负例，`V2Base daily` vs `V2Dyn r37dyn`）

两配置全程像素区域已授权（`pixAuth_off_s=0.0s`），采样约 312 次，`produced=0, accepted=0, finalDesktop=0, glance=0s`。新检测器在授权静止画面上零误报、零注视。

### 5.2 `pixchange`（`P2Base daily` vs `P2Dyn r37dyn`）

两配置检测器 `produced=31, accepted=31, drained=0` 完全一致，差异全部在策略消费侧：

| 指标 | `P2Base` (`daily`) | `P2Dyn` (`r37dyn`) |
|------|--------------------|--------------------|
| 最终桌面注视动机秒数 | 全部为旧 `observe = 30.682s` | 全部为 `glimpse = 5.281s`，且 `ctx_kind_seconds={'VisualChange': 5.281}`（100% 来自 `context37`），`observe = 0s`（B4c 的 23.88s 续期已消除） |
| 视觉 `VisualChange` 轻瞥次数 / 回执 | 0 次 / 0 | 4 次（`10.924, 28.511, 50.706, 119.653s`），每次 `witness_delta=1`、包络约 1.05s 后 `finalDesktop` 归零 |
| 像素撤销 `90–104s` | `produced` 增量 0 | `produced` 增量 0（授权撤销期间零采样产出） |
| 重授权重建基线 `104–108s` | `produced` 增量 0 | `produced` 增量 0（无跨撤销伪差分） |
| `out-of-arc` 门禁生效 | 不适用（`ctxReason=na`） | 非激活 `out-of-arc` 合计 `2.095s`；`108.238s` 左变色热点已产出但被 `out-of-arc` 拦截 |
| Flow 段 `138–158s` | `produced` 1，0 视觉轻瞥 | `produced` 1，`flow_frac=0.952`，该段 0 `VisualChange` 轻瞥：左侧像素热点在 `140.523s` 有 `visFresh=1`（Flow 下来源已保留到决策输入），但因 `hitX=.0399` 相对当前鼻向超 75° 被 `ctxReason=out-of-arc` 拦截（至 `141.315s` 仍为 `out-of-arc`） |

`out-of-arc` 的代价需如实写明：在 `108.238s` 左变色目标（`x≈.04`）被拦截时，她身体 `yaw≈-42.2°`、鼻尖 `faceFwdX≈+27px`（已朝屏幕右偏转），左目标相对鼻尖朝向超出 75° 弧段。门禁避免了「朝反方向误导的轻瞥」，但也放弃了身体已侧转时远处的侧方像素事件（大转身仍交给自然身体逻辑而非短瞥）。

### 5.3 `pixsep` 分离矩阵（`S1Base daily` vs `S1Dyn r37dyn`）

分母口径：段内 `pixProduced` 精确增量（段末值 − 段首前最后一行 trace 值）。候选总产出 `105` 热点（`accepted=105, drained=0`），基线总产出 `29`。候选像素 CPU 耗时实测 `avg=1.616ms, max=5.37ms`（2 Hz 采样，基线 `avg=0.045ms, max=0.66ms`）。

| 分段（秒） | 基线热点数 / 最终观察 | 候选热点数 / 最终观察与说明 |
|------------|------------------------|------------------------------|
| `0–10` 纯静态负例 | 0 / 0s | 0 / 0s |
| `10–20` 左块出现 | 1 / 0s | **1（`10.21s`，落点 `x=.080` 准确）/ 0 轻瞥**：`10.21–11.018s` 持续 `not-ready` 超过 `.8s` 挂起上限 `10.91s`，窗口就绪前挂起过期，如实记为未接住（不为该样本放宽挂起时长）。 |
| `20–30` 左块消失 | 1 / 0s | 1 / 1 次 `glimpse`（`20.415s`，`aimX=.080` 与头部 `x≈.070` 几乎同位，鼻尖位移 `ΔF=+0.05px` 属预期几乎不动） |
| `30–40` 右块出现 | 1 / 0s | 1 / 1 次 `glimpse`（`30.138s`，`aimX=.517`，`dF=+7.92px` 向右匹配，抽帧肉眼确认转头向右） |
| `40–62` 局部滚动 40–58 + 原位冻结 58–62 | 1 / 0s | **35**（连续内部滚动全程产出）/ 1 次有界 `glimpse`（`56.343s`，`dF=+8.10px` 向右匹配，`observe=0`）。但 `40.59s` 首次滚动命中到 `56.34s` 才短瞥，延迟归因见下方 #2489 冷却碰撞复核。 |
| `62–88` 同点闪动 62–86 + 冻结 B 86–88 | 19 / **`observe=15.985s`** | 20 / **仅 1 次有界 `glimpse`（`64.693s`，1.339s，`dF=+3.71px` 向右匹配，`observe=0`）**——适应且零续期 |
| `88–102` 0.5% 稀疏随机噪声负例 | 0 / 0s | 0 / 0s |
| `106–122` 等亮度 L↔R 跳变（106 出现、110/114/118 跳） | 4 / `observe=7.486s`；4 次落点全报旧 L 位置 `x=.1263`（110、118 两次 L→R 跳变均指错方向） | **4 / 2 次 `glimpse`**；4 次热点落点 `x=.122, .374, .122, .374`（**4/4 全部指新位置**）。`106.25s` 轻瞥鼻尖仍在右侧面姿 `F≈27` 几乎未动（`dF=-0.18px`），`118.75s` 向右 `dF=+4.3px` |
| `124–148` 未见对角条带留出（124–144 运动、144–148 冻结） | **0** / 0s | **40** / 1 次有界 `glimpse`（`126.915s`，`dF=+4.15px` 向右匹配；不逐帧追动） |
| `148–160` 纯键盘 Flow 148–158 + 150s 新像素块 | 1 / 0 轻瞥 | 2 / 1 次 Flow 下 `VisualChange` 轻瞥（`150.461s`，`flow_at_start=True`，`aimX=.589` 向右，`dF=+4.06px`） |

## 6. 鼻尖方向诚实核对（数值 + 实片抽帧亲验）

BlueLake #2490 独立核对六片后确认：4800 帧完整，`S1 30s` 转头能读懂，`106.25s` 目标 `x=.12`、头 `x=.17` 时眼动但脸仍向右约 `+27px` 未明显回头（**witness 只能算执行回执，不能证明目光到达目标**），`P2 140s` 左侧 `out-of-arc` 与 `S1 150s` 右侧可响应应分开评价，不能宣传普遍达标，**实机体验暂不通过**。仅看 `eyeYaw` 或 1.5px 阈值的符号匹配率会掩盖失败。这里用鼻尖前向投影 `faceFwdX`（头骨法线在屏幕上的前向像素偏移，正=朝屏幕右）在每次轻瞥前 `[start-1.6, start-0.05]` 与轻瞥中后段 `[start+0.35, min(start+1.2, end)]` 的自身对比 `ΔF = F_post - F_pre`：

12 次候选 `VisualChange` 轻瞥全部有 `witness_delta=1` 回执并自然收回，分类如下：

- **清晰方向匹配（9 次，`abs(lateral)≥.01` 且 `abs(ΔF)≥1px`）**：右侧目标 `S1 30.14 (dF+7.92), S1 56.34 (+8.10), S1 64.69 (+3.71), S1 118.75 (+4.30), S1 126.91 (+4.15), S1 150.46 (+4.06), P2 28.51 (+8.10), P2 119.65 (+4.46)`，左侧目标 `P2 10.92 (dF-12.87，F 从+16.18 降到+3.31，向左目标方向靠拢但停在近正面)`。抽帧图已肉眼核对 `28.51` 与 `30.14`、`56.34` 确有明显朝右转头。
- **清晰方向不符（1 次）**：`P2 50.71`（`lateral=-0.022` 左目标），`F` 从 `-19.69` 变为 `-1.76`（`dF=+17.92px`），实片前后帧显示她轻瞥前已在做强左偏动作（`F=-19`），轻瞥的目标局部角小于原偏角，结果鼻子**向右回摆到接近中间**而非继续向左。说明「屏幕分数目标 → 局部目标角」未考虑起始鼻向偏置的滞后/回摆效应。
- **不清晰 / 未实质到达（2 次）**：`S1 20.41`（目标与头部 X 几乎重合，`lateral=.0097`，`dF=+0.05`）；`S1 106.25`（左目标 `lat=-0.044`，但身体处于 `yaw≈-42°` 右偏侧姿、鼻尖 `F≈27`，`dF=-0.18px`，实片前后帧仍朝屏幕右——**左目标未使脸转过来**，与 DP3 同类局限在右偏身体姿态下依然存在）。

结论边界：`RegionChangeDetector` 解决了**像素感知层**的均值抵消与等强跳变位置判定，且未牺牲撤权/噪声负例；`context37` 的视觉单决策 + 短挂起 + 有界包络消除了旧 `observe` 长续期并能在 Flow 保留像素来源。**仍未解决**：身体大幅右偏（`yaw≈-42°`）时左侧目标的最终鼻尖朝向到达（受 `out-of-arc` 75° 限制或局部轻瞥权重不足以扭转身体侧姿影响），以及 §4 列出的全屏细网格稀释、低对比/小进度漏检。本候选不能作为「所有画面变化都能正确看向并到达」的放行依据。

## 7. 复现命令

在独立工作树根目录执行（Kimi/Electron 子进程需先清洗 `ELECTRON_RUN_AS_NODE` 等环境变量）：

```powershell
# EditMode 全量
.\build.ps1 -RunTests -DataRoot <isolated_data> -MaxCores 16 -LogFile <tests.log>
# 非 FX_DAILY 普包 Player（确保环境无 FU_XUAN_BUILD_DAILY）
.\build.ps1 -OutputDir <nondaily_out> -DataRoot <isolated_data> -MaxCores 16 -LogFile <build_nondaily.log>
# 日用隔离 Player
$env:FU_XUAN_BUILD_DAILY = '1'
.\build.ps1 -OutputDir <daily_out> -DataRoot <isolated_data> -MaxCores 16 -LogFile <build_daily.log>
```

离线指标与隔离配对脚本（scratch `E:\FuXuanLab\scratch\20261231-KimiDynamic`）：

```bash
python -B run_pair.py <PairIdx> <BaseLabel> daily <scenario> 160 <DynLabel> r37dyn <scenario> 160
python -B wt/scripts/daily/dyn37_metrics.py out.json <BaseLabelDir> <DynLabelDir>
```

`scenario` 白名单新增 `pixsep`（纯函数 `t` 生成，消失/停止均原位冻结不制造回跳伪差分）。`run_pair.py` 在私有 Win32 桌面运行、校验 4800 帧完整解码后删除 `life.bin` 并记录到 `reclaimed.json`。指标中 `nose_shift_px`（同 yaw 控制池）与本文 §6 的 `F_pre/F_post` 自身前后对比口径不同，报告方向结论以自身前后对比与抽帧亲验为准。
