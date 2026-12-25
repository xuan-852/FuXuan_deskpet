# R05 · 先看她站着能否真正松下来

2026-12-23，本机 Windows，分支 `codex/reading-acceptance-pm`。口径：**隔离 FX_DAILY Player + 本机私有桌面注入**，不是正式 Build、原生键鼠或真人观感验收。基线为 L05 的 P8（`34453cef`，见 [room-repose.md](room-repose.md)）；R02/R03 模块已独立通过，本包只做两者到书阁站姿休息路径的联调。

## 1. 改动与开关

| 文件 | 作用 |
| --- | --- |
| `code/desktop_unity/Assets/Scripts/Model3DRenderer.RoomRest.cs`（新增，+ `.meta`） | 隔离开关与接线。`FX_ROOM_REST_SUPPORT=0/1`、`FX_ROOM_REST_ATTENTION=0/1`（默认 1）。休息分支先过 `RestAttention`，再过 `RestSupport`；输出 `[RestAttention]`、`[RestSupport]` 逐 tick 日志。 |
| `code/desktop_unity/Assets/Scripts/Model3DRenderer.RoomAttention.cs` | 仅在 `balance.Resting` 分支调用 `ApplyRoomRest(...)`；不可用/撤权离开时 `ResetRoomRest()`；在 `balance.Decide` 前把 `balance.RestAttentionOwnsChanges = RestAttentionEnabled`。未改既有动作链、骨骼提交或生产入口。 |
| `code/desktop_unity/Assets/Scripts/Core/M4/RoomBalance.cs` | 新增只读接线：`Supported/SupportedSide/SupportedStrength`、`AttentionExpense`、`AttentionUnfinished`（来自真实 `RoomThread` 的线索修订、代次、尝试与进度）、`NormalizeRestWrist/RestWristReadiness`；`RestAttentionOwnsChanges` 默认 false，仅当开启注意且正在休息时把表面 `Change` 从工作目标价值中移除，让休息中的实测变化由 `RestAttention` 处理而不是唤醒工作目标（不直接指定反应；关闭时保持 P8 原行为）。 |
| `code/desktop_unity/Assets/Editor/Tests/RoomChoiceTests.cs` | 新增 `AttentionUnfinishedTracksRealThreadEvidence`、`P8WristRangeMapsToSupportReadiness`、`RestAttentionOwnsChangesKeepsBodyResting` 三项 EditMode 回归。 |

接线规则：
- **已有支撑请求**：优先取 `_repose.Composed` 的 `plan`（双手请求 `0.75/0.75`，按 `plan.Side`/`Pair` 判定单双侧）；兼容 `balance.Supported` 的 legacy 单侧支撑。**手腕未到位**（`WristReadiness=0`）时保持 `applied=approach`，不提前解除接近请求；到位后才把实测交给 `RestSupport`。`BothDown` 时清除 `Carrying/Focus/Reach/Pair/Lift` 等手部字段（保留视线与身体字段），并锁存到该次休息请求结束，避免放手后下一拍重新接近来回振荡。
- **P8 真实腕范围核验**：从 P8 `plan.csv` 统计，`fresh8` 左/右 `0.08–0.75 / 0.10–0.73`，`quiet8` `0.08–0.33 / 0.09–0.48`，`prior8` `0.08–0.14 / 0.10–0.51`。旧 P8 手在胸腹前悬停约 `0.30–0.38`（`[Repose]` 日志），不是 `RestSupport` 默认阈值下的“到位”。接线采用 `NormalizeRestWrist`：实测 `0.10→0`、`0.45→1`，再交给 `RestSupport.WristReadiness`；`0.20` 仍为 0、`0.30` 起才有部分到位，`0.45` 为 1。所有入参和实测值都来自本机隔离运行。
- **注意力来源**：只使用真实 `Field.Visible/Change`、`past.Known/Expense` 与 `RoomThread` 快照（未竟程度）；`Occluded=!balance.CanObserve`，用户抢占/打断、行走、目标待定、窗外观察或失稳时传 `UserPreempted/Revoked`。遮挡、抢占不更新记忆，不伪造目标；无新证据时允许 `None` 放空与原有 `Horizon` 视线。
- **持物/举信**：`balance.Resting` 本身要求 `lift.Payload<0` 且休息可用，因此持物/举信阶段仍由既有动作链全权持有，`RestSupport` 不会强行让手落下；`RoomRest` 仍传入 `Carrying/held` 作为直接约束。

## 2. 构建与测试口径

- 两次构建均为隔离 `FU_XUAN_BUILD_DAILY=1`、`build.ps1 -OutputDir E:\FuXuanLab\scratch\20261223-workshop-r05-redharbor\P9`，`Motion/` 复用已验证 R37/P6 分发并逐项核对 M13Link 摘要（`stance.json` `6cff…`、`m18_motion_body.py` `2381…`、`m18_motion.py` `81d0…`）：
  - **首轮取证构建**：`DesktopPet.exe` / `Assembly-CSharp.dll` 修改时间 **2026-12-23 14:35:46**，DLL SHA256 `214C5057275FAA12E5BEC99A0BCA0F84468B093D0FA54DF170EAE98EA0C87C3B`；对应下文第 3 节原矩阵、无输入与举信证据。
  - **返工补充构建**：增加 `RestAttentionOwnsChanges` 与对应回归后，`DesktopPet.exe` / `Assembly-CSharp.dll` 修改时间 **2026-12-23 15:33:15**，DLL SHA256 `B9F94EFB8CF477F87B5C8795C6435443A735FE65698CE02952699F02B11C3D96`；对应第 4 节同起点相近朝向、休息中真实可见变化对照。两次之间共享工作区还有他人 R06/R07 未提交改动（RoomSeat 等），且 R05 第二次增加了 `RestAttentionOwnsChanges` 与回归，故 DLL 摘要不同；最终源码与哈希见 `build_hashes.txt` 与本文件第 1 节。构建目录 `P9`（约 1 GB）在取证完成后清理，日志与 `build_hashes.txt` 留在 scratch。
- EditMode：`..\..\build.ps1 -RunTests` 于 **2026-12-23 15:40:19** 生成 `logs/build/test_results.xml`，**1171 总计 / 1167 通过 / 4 跳过 / 0 失败**（R02 12、R03 15、本包新增三项均通过；15:34 一次重跑曾因既有 `ToolEngineTests` 未处理日志偶发失败，15:40 复跑通过）；副本见 scratch `test_results.xml`。
- 运行方法：`python -B scripts/daily/room_review.py <P9> E:\FuXuanLab\scratch\20261223-workshop-night\<新账号> --experiment balance --layout closed --seed 7951 --day-start 21 --review-width 1024 --choices --seconds 40 [--event 5.25,0.872,0.586] [--carry-from r05prior]`；环境变量按矩阵设置。所有账号均为本包新建，`r05prior` 也由本包用同构建生成（11s 无事件，实测末端负荷 `0.1862`）。`room_review.py` 当前已混入他人 R06 的 `--seat-mode` 扩展，但本包均未使用，普通路径保持原行为。
- 证据根目录：`E:\FuXuanLab\scratch\20261223-workshop-r05-redharbor\`（含 `MANIFEST.json`，owner RedHarbor / task R05 / 2026-12-30 到期；`media/`、`raw/<账号>/`、`matrix_summary.json`、`video_metrics.json`、`test_results.xml`、构建/EditMode 日志）。运行期间在 `20261223-workshop-night\` 下新建临时 `r05*` 账号（`check_startup.py` 工具要求该根目录；未改其清单或旧 P8 账号）；每个账号约 1.2–2.5 GB 主要来自 `life.bin`，取证后已把 `player.log`、`plan.csv`、`room.mp4`、`load.json` 复制到本包 `raw/<账号>/` 并删除全部临时账号。`r05test40`/`r05try11` 为早期接线调试账号，不列为证据。

## 3. 同构建同起点矩阵（P8 右栏条件）

命令条件：`--seed 7951 --day-start 21 --layout closed --review-width 1024 --choices --seconds 40 --event 5.25,0.872,0.586 --carry-from r05prior`。四个变体只改两个环境变量；同一构建、同一 `r05prior` 起始负荷 `0.1862`。`--event` 注入时刻 5.25 s；日志 `[Balance] t=28.6–28.8` 对应视频约 5.25 s，以下视频时刻为 `log_t - 23.5` 的近似对齐。

| 变体（账号） | SUPPORT / ATTENTION | 关键日志（log t） | 休息窗（t=45–58）腕实测均值 L/R | 负荷 min → 末 | 末十秒裁剪运动均值 |
| --- | --- | --- | ---: | ---: | ---: |
| `r05_p8_00` 基线 | 0 / 0 | 无 `[Rest*]`；`[Repose]` 起于 `45.55`（视频≈22.0s） | `0.240 / 0.295` | `0.0687 → 0.0687` | `0.876` |
| `r05_p8_10` 仅支撑 | 1 / 0 | approach `42.85`；到位并 lowered `43.94`（视频≈20.4s）实测 `0.41/0.32`；`44.76` 降到 `0.13/0.11`；`45.28` `0.10/0.10` 后保持 | `0.125 / 0.119` | `0.0000(@59.54) → 0.2006` | `1.708`（末段抬手） |
| `r05_p8_01` 仅注意 | 0 / 1 | `[RestAttention]` 30 行全为 `None/-1/attention=0/turn=False/keepSupport=True/maxChange=0.000`；无 `[RestSupport]` | `0.388 / 0.307` | `0.0118 → 0.0118` | `1.223` |
| `r05test40b` 一起打开 | 1 / 1 | approach `43.00`；到位并 lowered `44.06`（视频≈20.5s）实测 `0.40/0.30`；`44.33` `0.36/0.30`；`44.87` `0.12/0.10`；`45.42` `0.10/0.10` 后保持；注意 30 行同为 `None/-1/maxChange=0` | `0.122 / 0.118` | `0.0000(@60.12) → 0.2167` | `1.702`（末段抬手） |

观察：
- **支撑独立切换**：仅开 `RestSupport` 或双开时，P8 右栏的 `BothDown / ReleaseBoth` 在实测双腕到位后把双手从约 `0.40/0.30` 在约 `0.8 s` 内落到 `0.10/0.10`（`[RestSupport]` 连续日志与 `[Repose]` 对照），休息窗右手均值从基线 `0.295` 降到 `0.118–0.119`；仅注意（`01`）保持旧 P8 悬手形态，说明两改动可独立切换。
- **注意独立切换**：`01`/`11` 中 `RestAttention` 每休息 tick 评估真实 3 个可见面，这些 P8/无输入运行在休息分支期间 `maxChange=0.000`（点击扰动发生在休息分支之外或被既有 Balance inspect 接管），因此全部选择 `None`/Horizon 放空，`yield=True` 出现在抢占/初始非稳定帧，未凭空生成目标；与 R03 单元测试的 Glance/Turn/周期风动抑制共同复验。
- **卸力、手落稳**：`r05test40b` 视频 22–36 s 双手垂在体侧（裁剪帧见下方手袖局部与矩阵），无回抬；基线同窗双手保持腰前悬停。负荷在末段因既有 `LifeRepose` 主动动作回升（见偏差），但休息窗与低点仍证明卸力方向。
- **持物反例**：`r05_hold_11`（无 carry-from，同 seed/夜时/事件，双开）在 `41.39` 先完成一次休息落手，随后 `[Balance] t=47.2` 转向面 2、`54.4` `arm=True`，视频 33–37 s 连续帧可见举起信封/信件并保持动作，`load` 末值 `0.9051`（旧 P8 `fresh8` `0.9036`）；该阶段没有 `[RestSupport]` 落下覆盖，举信由既有动作链负责，持物未被支撑投影抢走或强行放下。
- **无输入条件**：`r05_none_00`（基线）末负荷 `0.9833`，休息窗双手均值 `0.211/0.246`；`r05_none_11` 双开在 `41.05` 以 `0.28/0.43` 到位后 `BothDown lowered`，休息窗均值 `0.131/0.121`，末负荷 `0.9092`；两者均继续自主观察/工作（`inspect` 80 行），说明未引入固定剧本或空白等待。

## 4. 返工补充：同起点相近朝向 + 休息中真实可见变化（最终构建 B9F94EFB）

原矩阵 `00` 与 `11` 朝向不同，且休息窗 `maxChange=0` 使 `RestAttention` 只输出 `None`；按退回意见补充以下对照，不改变既有卸力证据。

- 代码调整（仍仅在 R05 文件内）：`RoomBalance.RestAttentionOwnsChanges` 默认 false；仅当 `FX_ROOM_REST_ATTENTION=1` 且当前 `Resting` 时，把 `a.Change*.84` 从工作目标价值去除，使休息中的真实表面变化由 `RestAttention` 处理（不指定反应，基线/仅支撑不受影响）。`RoomChoiceTests.RestAttentionOwnsChangesKeepsBodyResting` 证明：同一 `Field.Change=1` 在关闭时仍唤醒 `Target=0`，开启时保持 `Resting=true` 且 `Target<0`（通过）。
- 新构建同起点：`r05prior`（11s 无事件，源负荷 `0.2077`）；`r05_cmp_10`（支撑1/注意0）与 `r05_cmp_11`（支撑1/注意1）同 build/seed 7951/21时/closed/1024/40s/`--choices`/同一 `r05prior`，注入两处真实场景点击：`5.25,0.872,0.586`（匣盖 post，日志 `[Looks] object hit post`，`maxChange` 实际到 `0.910`）和 `26,0.075,0.577`（灯 lamp，`[Looks] object hit lamp`，灯由亮变暗，`maxChange` 实际到 `0.910`）。未写死注视/转身目标或反应；点击只改变现场物体，是否看/转头由 R03 成本决定。
- 同起点相近朝向：两栏在灯事件前的 `plan.csv` 朝向一致（`plan t≈51.8–52.1` 均 `yaw=-97..-99°`；起点序列同为 `0→-9→…→-99°`）；支撑窗双手均垂下：`plan 51–58` 均值 `0.108/0.110`（10）与 `0.108/0.118`（11），与首轮卸力结果一致。`cmp_10` 在 `46.39` 由 `RestSupport` `BothDown/ReleaseBoth` 落手（实测 `0.29/0.43 → 0.09/0.09`）；`cmp_11` 在该次休息只有 `29.32` 一行 `approach`，此后既有 `LifeRepose` 保持/回落使双手停在 `0.10–0.14`，无回抬；两者 `RoomChoice` 行为差异只来自注意开关。
- **真实可见变化下的注意响应**（`cmp_11`，`RestAttention` 日志）：
  - 第一次 post 变化：`t=28.46 mode=Turn target=3 attention=0.694 turn=True maxChange=0.694` → `t=28.75 mode=Glance target=3 attention=0.216 maxChange=0.910` → `t=29.06 None`；`plan` 在 `31.563` 记 `motive=rest-turn`、`31.856` 记 `rest-glance`，眼/头角在下一拍出现 `-10.9/-8.8°` 偏转，随后两者都转入已有 inspect 并按原链回到休息。
  - 休息中灯变化（支撑已落手、朝向稳定）：`t=49.29 mode=Turn target=0 attention=0.688 turn=True maxChange=0.910`（`x=0.286,y=0.842`，灯位置）；`plan 52.357` 写 `motive=rest-turn`，随后 `yaw -99→-98→-79→-32→0→15→21→23→24°`（约 2 s 内平滑转身），眼/头角从 `11.0/13.5°` 转到 `-10.4/-4.3°` 再回落到 `~1°`；期间双手保持 `0.09–0.16` 不抬起，`RestSupport` 未触发放手，也没有 `Balance` 新工作 target（下一次 `Balance t=57.2` 已在转身后很久）。`t=49.57 mode=None` 回到 Horizon；`t=50.62 yield=True` 发生在既有小脑转身期间，`t=51.68` 起 `yield=False`、`yaw≈19–24°`，之后无新输入持续安静站立、双手垂下（`RestAttention` 后续全 `None`）。这给出“眼神/头部先响应→身体平滑转身→自动回到放空/休息”的实机对照，而非指定反应。
  - `cmp_10` 零 `[RestAttention]` 行；灯变化后 `yaw` 稳定在 `-99°` 左右、双手下垂，未出现注意性转头，证明注意开关独立；其余时间两栏都自主观察/续接。
- 构建/帧间隔：`r05_cmp_10` `samples=1122, dropped=0, max_gap=91.66 ms, gaps_over_two_frames=13`；`r05_cmp_11` `samples=1102, dropped=0, max_gap=97.28 ms, gaps_over_two_frames=25`；仍未达到流畅性门槛，仅作行为对照。
- 媒体补充：[rest-standing-pair-cmp-10-11.mp4](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-pair-cmp-10-11.mp4)（左注意关10/右注意开11，灯变化与转身同窗）；[rest-standing-closeup-cmp-10-11.mp4](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-closeup-cmp-10-11.mp4)；帧 [cmp_r05_cmp_10.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/cmp_r05_cmp_10.png)、[cmp_r05_cmp_11.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/cmp_r05_cmp_11.png)（25–34 s 序列）。

## 5. 观看材料（静音、原速、未重定时）

所有链接在本包 scratch `media/`；原始 1024×576 30fps 40s 单栏录像、日志与计划表在 `raw/<账号>/room.mp4|player.log|plan.csv`（`r05prior` 为 11s 起始负荷样本）。并排为原分辨率直接 `hstack`（左/右按文件名），裁剪为固定角色区域 210×340 后放大，不跟踪角色、不含桌面像素。

- 主并排（左基线 00 / 右双开 11）：[rest-standing-pair-00-11.mp4](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-pair-00-11.mp4)
- 独立支撑对照（左 00 基线 / 右 10 仅支撑）：[rest-standing-pair-00-10.mp4](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-pair-00-10.mp4)
- 独立注意对照（左 01 仅注意 / 右 11 双开）：[rest-standing-pair-01-11.mp4](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-pair-01-11.mp4)
- 无输入并排（左 00 / 右 11）：[rest-standing-pair-none-00-11.mp4](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-pair-none-00-11.mp4)
- 手袖局部（左基线 / 右双开，固定 210×340 区域 2×）：[rest-standing-closeup-00-11.mp4](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-closeup-00-11.mp4)
- 双开局部单栏：[rest-standing-both-closeup.mp4](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-both-closeup.mp4)
- 举信/持物反例（双开）：[rest-standing-hold-11.mp4](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-hold-11.mp4)、局部 [rest-standing-hold-closeup.mp4](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-hold-closeup.mp4)、帧 [rest-standing-hold-sheet.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-hold-sheet.png)
- 矩阵帧（行：00 / 10 / 01 / 11；列：19、20.5、21.5、23、28、32、36、39.5 s）：[rest-standing-matrix-sheet.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-matrix-sheet.png)
- 入静局部帧（双开 16–34 s）：[rest-standing-zoom_rest.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-zoom_rest.png)；基线同窗：[rest-standing-zoom_base.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-zoom_base.png)；末十秒基线/双开：[rest-standing-zoom_end_base.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-zoom_end_base.png)、[rest-standing-zoom_end_both.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/media/rest-standing-zoom_end_both.png)

## 6. 末十秒独立盲评（独立子代理，非人类观众）

已由新会话子代理（`ses_d5e2959a4ffeqn77Lj70noZ3cD`）仅查看四张无标签末十秒帧（10 帧/张，30.5–39.5 s，裁剪同一固定区域，不告知条件/日志/代码）作独立盲评；映射私下保存为 `blind/mapping.json`，原文记录见 [blind/review.txt](file:///E:/FuXuanLab/scratch/20261223-workshop-r05-redharbor/blind/review.txt)。这是独立上下文模型评审，不是人类独立观众；R08 与真人盲评仍需另做。

- **Pair 1**（A=`r05test40b` 双开，B=`r05_p8_00` 基线）：审阅者判 **A 更像放松/休息**（三分之二正面站姿、双臂低垂袖摆向下、肩沉、目光近前方；仅末帧一只手抬向胸前，存在轻微歧义），**B 更像托物/等待/待命**（严格右侧面、双前臂端在腰前悬停、头低向手，十帧几乎静止，甚至像冻结待机循环）；并注明两者都未见手或袖遮住脸。该结论与改前作者自看一致，且由独立上下文给出。
- **Pair 2**（A=`r05_cmp_10` 注意关，B=`r05_cmp_11` 注意开）：审阅者判 A **略更像安定/放松**（侧身、直立、双臂自然下垂、肩松、头平/微垂；末帧开始向右走），B 像 **中性等待并转出**（前半正面直立对称、袖微张显得更拘谨，随后转侧面并在末帧走出固定裁剪框，因而觉得略“程式化”）。这是固定裁剪未跟随她向右走造成的观感限制，不作为技术结论；B 前 10 s 的盲评局限也如实保留，末段转身/走位后需独立评审再核。两栏均无手/袖靠近面部。
- 审阅者同时注明仅依据所给末十秒帧、不知道条件与上下文。此处登记原始结论，不替代 R08 或用户的独立体验判定。

### 返工补充的偏差与限制（与首轮矩阵并列）

- `r05_cmp_11` 的休息中 respond Turn 后，`plan` 朝向从 `-99°` 经 `-79→-32→0→15→21→23→24°` 约 1.7 s 完成向灯转身（最大相邻 plan 变化约 47°/0.27 s），眼/头角随动；有中间角度且既有小脑连续执行，不是瞬切正面，但转身幅度较大，需独立评审判断是否读作“受扰后自主续接”。`r05_cmp_10` 同窗保持 `-99°` 左右、无注意性转头，用于对照。
- 新对照 `r05_cmp_11` 的 `RestSupport` 只在 `29.32` 记录 `approach`，之后既有 `LifeRepose` 未再抬腕（双手保持 `0.09–0.16`），因此该 take 未重复记录 `BothDown lowered` 行；卸力结论仍以首轮 `r05_p8_00/10/01/test40b`、无输入 `r05_none_00/11` 及举信 `r05_hold_11` 为准，`r05_cmp_10` 也记录了 `46.39 BothDown lowered`。
- 新对照帧间隔：`r05_cmp_10` `samples=1122, dropped=0, max_gap=91.66 ms, gaps_over_two_frames=13`；`r05_cmp_11` `samples=1102, dropped=0, max_gap=97.28 ms, gaps_over_two_frames=25`，仍未过流畅性门槛；灯事件只改变现场亮度与真实 `Field.Change`，未指定角色反应。

## 7. 偏差、反例与限制

- **末段抬手（偏差）**：支撑/双开运行在约 38–40 s 出现既有 `LifeRepose` 主动动作（`plan_motives` 多出 `stifle: 5`，`[Repose] brace=False`，手抬到下颌/胸前；基线同窗无），使末十秒裁剪运动均值升到 `1.70–1.71`（基线 `0.876`）且末负荷回升到 `0.20–0.22`（基线 `0.0687`）。这来自落手后既有疲劳/僵硬响应，不是 `RestSupport` 放手失败或 `RestAttention` 目标；手袖是否遮挡面部/是否自然需独立盲评。休息窗（22–36 s）运动均值支撑/双开 `1.39/1.38` 对基线 `1.27`，未见额外抖动。
- **头晃/强切正面**：首轮矩阵休息窗（45–58 log t）`plan.csv` 头俯仰绝对值最大 `1.8–2.0°`（基线 `13.5°`，无新增头晃）；yaw 变化范围支撑/双开 `30–40°`、单步最大 `6–7°`（基线 `11°`）；首轮矩阵 `RestAttention` 仅 `None`，无新增 `facing`。返工 `r05_cmp_11` 在灯事件产生真正 `Turn`：yaw 从 `-99°` 经 `-79→-32→0→15→21→23→24°` 约 1.7 s 平滑完成（中间角度连续，非瞬切），眼/头角随动；这是注意驱动的转向，是否读作“受扰后续接”及幅度是否合适留给独立审核。脚位 `stage` 在首轮休息窗恒定（`1000/1001`），返工 `cmp_11` 转身期间 `stage` 在 `1099–1102` 仅 3 px 摆动，无迈步/脚滑日志；未用原生键鼠或接触力测量。
- **遮挡/手袖**：22–36 s 双开双臂在体侧、手袖离开胸腹前悬空区；38.5–39.5 s 手袖随末段抬手靠近下颌，局部帧保留供盲评，不据此声称无遮挡。
- **注意力证据边界**：首轮矩阵在休息分支期间没有表面 `Change`（`maxChange=0`），`RestAttention` 只展示空目标/放空、抢占让权；返工 `r05_cmp_11` 在真实 `post` 与 `lamp` 变化下实际输出 `Turn→Glance→None`（`maxChange=0.910`）与灯事件 `Turn target=0` 并驱动既有链转身，非空 Glance/Turn 已实机取得；周期风动抑制/新未竟轮次/遮挡抢占仍由 R03 的 15 项单测及本包 `AttentionUnfinished` EditMode 单测覆盖；未在后端直接测量注意力掩码，只以日志与 `plan.csv` 朝向/角度验证。
- **接线范围/局限**：`RestSupport` 在 Player 本批只产生 `BothDown`（P8 对称负担不足）；`LeftOnly/RightOnly` 的视觉单侧先松映射只写 `plan.Side`，尚未在 Player 验证单侧形态；`Carrying/held` 约束在休息分支因 `Resting` 要求 `Payload<0` 未在记录行出现 `held=1`，持物反例主要以举信阶段不被接管验证，直接输入约束由 R02 单测覆盖。P8 实测腕范围 `0.08–0.75` 映射以 `0.10–0.45` 线性归一（`>0.45` 饱和），是本次接线标定，不是物理接触力。
- **运行/帧间隔**：首轮六次 40 s take `samples=1046–1107`、`dropped=0`，`max_gap_ms=87.89–110.29`，`gaps_over_two_frames=24–44`，仍未通过流畅性（`>66.7 ms` 长间隔）验收；`r05test40b` 为 `samples=1059, dropped=0, max_gap=101.41 ms, gaps_over_two_frames=40`。返工两次见第 4 节。默认桌面进程 PID 41064 未中断；账号/录像均在隔离私有桌面启动，注入事件不是原生键盘鼠标。
- **未做**：未启动自启/安装/正式 Build、未改默认入口、未合并 main；未做 L05 体感与情绪判定（由独立审核另行判定）；未做长台坐靠（R06/R07/R08）；未做真实物理传力、扭矩平衡或人类独立观众盲评（本包完成了独立子代理末十秒盲评，见第 6 节，不等同人类评审）。未观察到的学习、工作进度或接触没有补演。
