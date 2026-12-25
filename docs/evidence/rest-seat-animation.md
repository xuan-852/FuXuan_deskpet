# R06 · 长台上的全身动画表现（`animation-v2`）

> **验收口径**：**隔离 `FX_DAILY` Player（私有 Windows 桌面、`1536×864`、`30 fps`、原速、未剪辑、静音）+ Unity EditMode 单测**。**非**正式 `Build/DesktopPet.exe`，**非**原生键鼠实机验收，**非**真人静音盲评（留给 `R08`），**非**真实物理传力或撤台动力学平衡（旧物理研究线证据保留在 [rest-ledge.md](rest-ledge.md)，已按用户决定暂停）。
>
> **目标来源声明（`AGENT_CONSTRAINTS.md` §2）**：本轮全部录像均为隔离对照中的**指定输入（Skill Test）**，用于验证长台坐姿身体技能本身；自主决定“何时坐/换/起身”归 `R07` 接入。

---

## 1. 一句话结论

已在隔离洞天（`CourtyardSet`）新增**独立几何长台**（仅 `FX_COURTYARD_SEAT=1` 启用，旧入口零回归），完成三姿同尺寸对照后优选 **`ForwardHandsOnLap`（前倾手搭腿）**，打通 **走近 → 转身 → 下沉坐稳 → 看向别处 → 左手腾出 → 重新安顿 → 换支撑（`ChinProp`）→ 先落脚再起身 → 离开** 全程及**中途取消顺接**。全部姿态**100% 经 `BodyPoseCommit` 统一提交**；脚底防滑保护**仅在离地支撑阶段按阶段切换**（绝未全局关闭）。

---

## 2. 构建、测试与校验摘要

- **基础提交**：`34453cef`（共享工作树未切分支、未提交 Git）
- **Unity EditMode 测试（新鲜 XML）**：`logs/build/test_results.xml`（`2026-12-23 10:43:20Z–10:43:35Z` / 本地 `18:43:35`）
  - **1172 total · 1168 passed · 4 skipped · 0 failed**
  - 新增 `RoomSeatTests` **6/6 Passed**：`DifferentLedgeHeightsAdjustTargetHipsProportionally`、`FreeHandAndShiftSupportUpdateAvailableHandFeedback`、`FullCycleSwitchesFootLockOnlyDuringNonStandingPhases`、`InvalidGeometryRejectsAndCancelsSafely`、`MidTransitionCancelReturnsSmoothlyToIdle`、`NonWalkingPhasesEmitZeroWalkVelocity`
- **隔离 Player 构建**：`E:\FuXuanLab\scratch\20261223-workshop-r06-anim\P9\`（`build7.log`: `Build Finished, Result: Success.`，耗时 `9.2s`；`Assembly-CSharp.dll` `2026-12-23 18:39:20`，`SHA256: F92D7A3F317EB8E9513C2196525BEBD1E8BBAE53B91BAEFA58EABB2B029893E1`）
- **只读 `Motion/` 运行时**：实拷自 `P6\Motion`（因 `M13Link.CheckInstall` 拒绝目录联接），已核对 `m18_motion_body.py`（`2381E234…60F6`）、`worker.py`（`1366292D…5E93`）、`stance.json`（`6CFF6D01…22C2`）与 `M13Link.cs` 锁定一致。
- **修改/新增文件与 SHA256（严格限 `R06` 范围）**：

| 文件 | SHA256 | 职责 |
| --- | --- | --- |
| [RoomSeat.cs](../../code/desktop_unity/Assets/Scripts/Core/M4/RoomSeat.cs) | `FC12958DF523F04F5D21765FBAAA93F7FF31CBFB57F3CA4216CF7A13B0038B79` | 可复用坐姿身体技能、几何/意图/反馈契约、在线 2-bone IK 与阶段状态机（含离散目标朝向、离台制动、`Cancelling` 锁水平骨盆） |
| [Model3DRenderer.RoomSeat.cs](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.RoomSeat.cs) | `E80A4FBE423950939AE1F5BAB51E0169678C76ACE4FD35B45396F2C8E2F35C5A` | `CourtyardSet` ↔ 角色世界等比换算、全权由 `MotionBricks` `frame.Translation.x` 驱动位移、`@@sim:seat:*` 命令口与隔离对照驱动 |
| [CourtyardSet.cs](../../code/desktop_unity/Assets/Scripts/CourtyardSet.cs) | `3F791C6C0F9BABEF0A86FAA05FAD1326E6F1B1156C3996741BF4C631B14D61E6` | 独立几何长台（`RestLedge`），金边前沿清晰标注接触面，横撑连接后腿与两侧腿 |
| [Model3DRenderer.Courtyard.cs](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.Courtyard.cs) | `CC78A01354C9A2E1995869E707A3D95B90DDCC9A5DD3EE63133C180F8FF226A4` | 仅 `SeatEnabled` 时启用长台与几何同步；转发 `seat:*` 探针命令 |
| [Model3DRenderer.LifeReview.cs](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.LifeReview.cs) | `172455FBA4B95121E40168252D972D6C242E05B77C3477C07C91DD30BC97EAEB` | 隔离环境变量开关（`FX_COURTYARD_SEAT` / `FX_SEAT_MODE` / `FX_SEAT_HEIGHT` / `FX_SEAT_START`） |
| [M17Backend.cs](../../code/desktop_unity/Assets/Scripts/Core/M4/M17Backend.cs) | `DF0A44E3CB470241CE99EF3D22863B220F59CA29AC474730351995296D109829` | 仅 2 行：增加 `SuppressFootLock`（默认 `false`），仅离地支撑阶段释放脚锁 |
| [Model3DRenderer.M17.cs](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.M17.cs) | `E51463326C8119C163BE4CAC2495676E2A43C94589FF7580134C3A4E0811D9FE` | 仅 3 行：挂接 `InitRoomSeat` / `StepRoomSeat` / `DisposeRoomSeat` |
| [RoomSeatTests.cs](../../code/desktop_unity/Assets/Editor/Tests/RoomSeatTests.cs) | `250431BC4D9DE83989CE72E28825C19552DEDAE8AB8417DBD2003B90C246AF92` | 6 项 EditMode 契约与边界单测（含 `NonWalkingPhasesEmitZeroWalkVelocity`） |
| [room_review.py](../../scripts/daily/room_review.py) | `A5A2760F3F8E4A72B7F2B590FE3D57460871B33093C35E023942A41DED04BE20` | 新增 `--seat-mode` / `--seat-height` / `--seat-start` 隔离录制入口（不改 `check_startup.py`） |

---

## 3. 目标来源与视觉修正分工

- **指定目标（`RoomSeatIntent`）**：对照阶段指定三组轮廓；全周期阶段按固定时序触发 `Enter → LookAway → FreeHand(Left) → Re-settle → ShiftSupport(ChinProp) → Exit`；中断阶段在 `Lowering` 且 `weight >= 0.45` 时触发 `Cancel`。
- **模型底层**：`MotionBricks`（`M17Backend`）负责初始站姿、过渡呼吸/朝向基座；无修改 ONNX 权重、无烘焙坐姿片、无按高度选片。
- **在线视觉修正（`RoomSeatSkill : IPoseLayer`, `Order=14`，经 `BodyPoseCommit` 提交）**：
  - 使用 `PoseFrame.SetWorldPose(_hipsBone, ...)` 直接对齐实际骨盆到长台顶面（规避 `isolatedWorldOrigin.y = -200` 与 `Armature` 中间层偏移）；
  - 使用 `PoseFrame.SolveLeg` / `SolveTwoBone` 按真实股骨/胫骨/臂长实时解腿脚与双手目标；
  - 悬腿带阻尼惯性下垂（**无**定时正弦摆腿）；低台高（脚可达地面）自动切为双脚踏地；
  - **两轮实看迭代**：① 初版 `cmp_lap` 抓出 `hipsY=-398.940` 偏移与横撑悬空 → 修复 `SetWorldPose` 并连接后腿/侧腿横撑；② 二版实看发现 `hips` 略前、手略沉大腿 → 将 `inset` 从 `0.50` 增至 `0.62×thighLength`、`pelvisClearance` 调至 `0.058×H`、加大 `ForwardHandsOnLap` 前倾卸力并抬平双掌、将 `ChinProp` 托腮手换到近镜头左手。

---

## 4. 供 `R07` 调用的技能接口说明

定义在 `FuXuanPet.Core.M4.RoomSeat`（并由 `Model3DRenderer.RoomSeat.cs` 暴露 `ConfigureRoomSeat` / `RequestRoomSeat` / `CurrentSeatFeedback`）：

- **输入几何 `RoomSeatGeometry`**（纯空间映射，**无** `IsSeated`/`HasSupport`）：
  `EdgeWorldPos`, `SurfaceTopY`, `Depth`, `Width`, `OutwardNormal`, `FloorY`, `ActorHeight`, `Valid`（非法几何自动平滑 `Cancelling` 退出）。
- **输入意图 `RoomSeatIntent`**：
  `Active`, `Action (Enter/Hold/ShiftSupport/Exit/Cancel)`, `Silhouette (BackLeanHands/ForwardHandsOnLap/ChinProp)`, `LookAway`, `LookOffsetDeg`, `FreeHandSide (+1 左/-1 右/0 无)`, `SideOffset`, `ViewTurnDeg`。
- **反馈 `RoomSeatFeedback`**：
  `Phase (Idle/Approaching/Turning/Lowering/Seated/Shifting/Rising/Departing/Cancelling)`, `Silhouette`, `Active`, `Settled`, `CanInterrupt`, `SeatWeight`, `PelvisOnLedge`, `LeftFootPlanted`, `RightFootPlanted`, `LeftHandContact`, `RightHandContact`, `LeftHandSupport / RightHandSupport (None/LedgeTop/Thigh/Chin)`, `AvailableHand (Both/Left/Right/None)`, `SuppressesFootLock`, `DesiredFacingYaw`, `WalkVelocity`, `TargetSeatWorld`。
- **终端调试命令**（测试模式 `inbox.txt`）：`@@sim:seat:enter:<back|lap|chin>`、`@@sim:seat:shift:<back|lap|chin>`、`@@sim:seat:look:<yaw>,<pitch>`、`@@sim:seat:free:<left|right|none>`、`@@sim:seat:exit`、`@@sim:seat:cancel`。

---

## 5. 实机录像与实看证据清单

所有录像位于 `E:\FuXuanLab\scratch\20261223-workshop-r06-anim\`（已清理可再生的巨大原始 `life.bin`，保留全部 `room.mp4`、`player.log`、5 张拼图与 `P9/`，总大小 **`1,385.8 MB`**）：

| 用例 | 条件 | 录像 (`1536×864`, `30 fps`, 原速) | 采样 / 丢帧 / 最大间隔 | 实测 `seatY → hipsY` |
| --- | --- | --- | --- | --- |
| `cmp_back` | `h=1.08` 三姿之一 | `cmp_back/room.mp4` (`10 s`, `300 f`, `1,322,069` B) | `204/0/63.09 ms` | 统一对齐台面 |
| `cmp_lap` | `h=1.08` **优选** | `cmp_lap/room.mp4` (`10 s`, `300 f`, `1,313,147` B) | `267/0/66.07 ms` | 统一对齐台面 |
| `cmp_chin` | `h=1.08` 三姿之三 | `cmp_chin/room.mp4` (`10 s`, `300 f`, `1,424,357` B) | `292/0/62.74 ms` | 统一对齐台面 |
| `cycle` | `h=1.08` 全周期 | `cycle/room.mp4` (`22 s`, `660 f`, `3,283,085` B) | `632/0/75.74 ms` | `-199.587 → -199.501` |
| `cycle_high` | `h=1.28` 高台悬腿 | `cycle_high/room.mp4` (`22 s`, `660 f`, `3,272,121` B) | `624/0/88.59 ms` | `-199.510 → -199.423` |
| `cycle_low` | `h=0.88` 低台踏地 | `cycle_low/room.mp4` (`22 s`, `660 f`, `3,247,914` B) | `643/0/74.58 ms` | `-199.663 → -199.578` |
| `cycle_start2` | `h=1.08` 起点 `-220 px` | `cycle_start2/room.mp4` (`22 s`, `660 f`, `3,396,666` B) | `628/0/95.94 ms` | `-199.587 → -199.501` |
| `interrupt` | `h=1.08` 半途取消 | `interrupt/room.mp4` (`12 s`, `360 f`, `1,837,191` B) | `359/0/61.45 ms` | `t=2.06s, w=0.45` 顺接回站 |

### 实看拼图与肉眼核查
- [three_pose_compare.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/three_pose_compare.png) / [three_pose_detail.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/three_pose_detail.png)（2× 臀腿手袖局部）：
  - **`ForwardHandsOnLap`（优选）**：轮廓最清楚，臀腿稳落金边长台面、双膝清晰越过前沿、双掌平搁大腿面、肩背微前倾卸力、无悬空或明显穿模。
  - **`ChinProp`**：近镜头左手托腮、右掌搁腿、头微偏，在全周期 `ShiftSupport` 过渡中辨识度极佳。
  - **`BackLeanHands`**：上身后仰轮廓可读，但**近镜头左掌仍悬于长发后缘、未完全掌心贴平后侧台面**（诚实记录为候选瑕疵，暂不作默认优选）。
- [cycle_strip.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/cycle_strip.png)：实见 `t=0.6s` 接近 → `1.8s` 转身开始下沉 → `2.7s` 坐稳 → `4.0s` 转头看别处 → `7.2s` 左手腾出且骨盆稳 anchored → `9.2s` 重新安顿 → `11.4s` 切 `ChinProp` → `14.2s` 落脚起身离开 → `16.5s` 转回正面待机。
  - 脚锁日志：`Approaching/Turning lockOff=False` → `Lowering/Seated/Shifting lockOff=True` → `Rising t=12.76s` 先恢复 `lockOff=False` 再抬升 `hipsY: -199.447 → -199.162 → -199.132`。
- [conditions_compare.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/conditions_compare.png)：`low h=0.88` 屈膝双鞋踏地；`std h=1.08` 垂落齐地；`high h=1.28` 双鞋明显悬空离地；`start2 -220 px` 远端走入后精确落在同一台沿位置（`edgeX=0.302, hipsY=-199.501` 与 `cycle` 完全一致）。
- [interrupt_strip.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/interrupt_strip.png)：`t=2.06s, w=0.45` 下沉途中触发取消，至 `t=2.52s` 平滑回到 `Idle` 站立（`hipsY: -199.293 → -199.126`），无瞬移或根骨跳变。

---

## 6. 复现命令

```powershell
$r = "E:\FuXuanLab\scratch\20261223-workshop-r06-anim"
python -B scripts/daily/room_review.py "$r\P9" "$r\cmp_lap"      --seat-mode compare_lap  --seat-height 1.08 --seconds 10 --seed 7951
python -B scripts/daily/room_review.py "$r\P9" "$r\cycle"        --seat-mode cycle        --seat-height 1.08 --seconds 22 --seed 7951
python -B scripts/daily/room_review.py "$r\P9" "$r\cycle_high"   --seat-mode cycle        --seat-height 1.28 --seconds 22 --seed 7951
python -B scripts/daily/room_review.py "$r\P9" "$r\cycle_low"    --seat-mode cycle        --seat-height 0.88 --seconds 22 --seed 7951
python -B scripts/daily/room_review.py "$r\P9" "$r\cycle_start2" --seat-mode cycle        --seat-height 1.08 --seat-start -220 --seconds 22 --seed 7951
python -B scripts/daily/room_review.py "$r\P9" "$r\interrupt"    --seat-mode interrupt    --seat-height 1.08 --seconds 12 --seed 7951
```

---

## 7. 已知局限与后续边界

1. **`BackLeanHands` 后手掌心未贴平后侧台面**（作为淘汰对照项已记录，不影响优选 `ForwardHandsOnLap` 与 `ChinProp` 切换）。
2. **`ChinProp` 右侧飘带在静止快照帧偶有轻扬**（见 `three_pose_detail.png` 右格，系二级春骨初落定余摆）。
3. **长录像末尾 `19–21 s` 有 2–4 次 `67–96 ms` 帧间隔**（私有桌面渲染采集负载），无丢帧，不作零卡顿宣称。
4. **未覆盖**：正式安装版 `Build/DesktopPet.exe`、原生 Win32 键鼠交互、自主决策接入（`R07`）、独立真人静音盲评（`R08`）以及真实物理传力/撤台平衡（暂停的物理研究线）。

---

## 8. 返工修复（2026-12-23 `18:31` `BlueLake` 退回：消除贴地并拢横移）

- **退回根因**：初版在 `Model3DRenderer.RoomSeat.cs` 向 `M17Backend` 传入 `LocomotionIntent(Vector3.zero, ...)`（静止），同时手动累加 `_pet.petX += _seatFeedback.WalkVelocity.x * ppm * dt`，导致 `Approaching` 和 `Departing`（`13.25–14.30s` 约 `79 px`）出现双鞋贴地并拢横移；`Cancelling` 时 `targetHips` 横向偏移亦拉动踝部。
- **修复措施**：
  1. 彻底移除手动推 `_pet.petX`；`Approaching` / `Departing` 将真实行走速度（`0.36 m/s`，按 `M17` 约定 `m17Yaw = -DesiredFacingYaw`）交给 `MotionBricks`（`M17Backend`），仅在 `Approaching` / `Departing` / `Turning`（真实制动落步）由 `frame.Translation.x * ppm` 驱动位移；
  2. `Turning` / `Cancelling` 输出离散常量 `sitYaw`（修复每帧 `LerpAngle` 触发 `M17` 预测队列重排导致 `TimeoutException`）；
  3. 非行走阶段（`Lowering`/`Seated`/`Shifting`/`Rising`/`Cancelling`）强制 `walkV=0` 且清零 `_brainPixelRemainder`；`Cancelling` 锁住骨盆水平投影原地伸直回站；
  4. 新增 `.IsValid && .HasValue` 空值保护防止首帧访问 `BodyState.LinearVelocity.Value`；
  5. 补 `RoomSeatTests.NonWalkingPhasesEmitZeroWalkVelocity`（6/6 全过）。
- **返工复拍（`build7.log` / `Assembly-CSharp.dll 18:39:20`，全部 `0` 丢帧，scratch 共 `1,404.3 MB`）**：

| 录像 (`1536×864`, `30 fps`, 原速) | 采样 / 丢帧 / 最大间隔 | 关键实测 (`petX` / `op` / `strideX`) |
| --- | --- | --- |
| `cycle_v2/room.mp4` (`22 s`, `3,386,289` B) | `627/0/91.46 ms` | 入座 `1187→1213`（`op=walk, strideX 0.160→0.044→0.331 m`）；坐稳及起身 `petX=1279` 零偏移；离台 `14.50–16.06s` 起步前零横移，迈步后 `1279→1206`（`op=walk, strideX 0.292→0.416 m`） |
| `cycle_high_v2/room.mp4` (`22 s`, `3,362,607` B) | `626/0/83.85 ms` | `h=1.28`，双鞋悬垂离地 |
| `cycle_low_v2/room.mp4` (`22 s`, `3,346,303` B) | `631/0/83.22 ms` | `h=0.88`，屈膝踏地 |
| `cycle_start2_v2/room.mp4` (`22 s`, `3,677,667` B) | `624/0/93.44 ms` | `start=-220px`，远端迈步入座 |
| `interrupt_v2/room.mp4` (`12 s`, `1,996,301` B) | `360/0/57.81 ms` | `t=3.18s, w=0.45` 取消，`petX=1279` 锁死原地回站 |

- **返工前后脚部实看拼图**：
  - 修复前：[rework_before_approach_feet.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/rework_before_approach_feet.png)、[rework_before_depart_feet.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/rework_before_depart_feet.png)、[rework_before_cancel_feet.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/rework_before_cancel_feet.png)
  - 修复后：[rework_after_approach_feet.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/rework_after_approach_feet.png)、[rework_after_depart_feet.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/rework_after_depart_feet.png)、[rework_after_cancel_feet.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/rework_after_cancel_feet.png)、[rework_after_heights.png](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/rework_after_heights.png)
- **诚实余注**：`Turning` 期间保留 `MotionBricks` 制动落步使落座前站位较初版更贴近台前缘（`edgeX: 0.332 → 0.092`），取消与起身后双脚紧邻长台前腿但未穿入台板，全程无脚滑。


## 9. 长台仪态联调准备 · 2026-12-23 20:04

BlueLake 在 `codex/seat-poise-integration` 工作区沿用 R06 v2 与 P9 的 Motion 运行时。上文哈希指原交付。新版本为隔离 FX_DAILY Player，未提交、未安装。标准台与高台均由评审器指定目标，取消由脚本触发。未验原生用户打断、R07 自主决策或真人盲评。

- [22 秒同屏对照](file:///E:/FuXuanLab/scratch/20261223-seat-poise/seat-compare.mp4) 左栏为 18:40:10 的 cycle_v2，右栏为 20:02:55 的 [poise4 原片](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/poise4/room.mp4)。同起点、种子 7951、台高 1.08，两栏各裁 720×660 原始像素，无变速和删段。实看 4–6 秒肩背较直，手腕随腿面，约 8 秒腾手时手指仍下垂，13–16 秒先放手再站直迈步，未复现旧并脚横滑。
- [高台 1.28](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/poise5/room.mp4) 20:03:29 与 [下沉中取消](file:///E:/FuXuanLab/scratch/20261223-workshop-r06-anim/poise6/room.mp4) 20:03:49。三片最大采样间隔 65.52 / 65.22 / 65.07 ms。早期 poise2 为首轮，poise3 与测试并行时最大间隔 99.02 ms，改为单独复拍。未据此认定零卡顿。
- `RoomSeatSkill.Composure` 控制仪态强度，隔离入口 `FX_SEAT_COMPOSED=0` 可关风格，仍保留退出朝向修正。经原 PoseFrame 提交。稀疏 Exit / Cancel 保留原座沿偏移和朝向，支撑与腾手、转头仍由 RoomSeatIntent 指定。空模式和未知模式不布置演示起点，不运行定时演示。R07 从 RequestRoomSeat 输入完整意图，若有 RoomBalance 则取 Ease × (1 − Focus)，本轮独立录像不启用 Balance，尚未实机验证此路径。
- 复拍使用 `python -B scripts/daily/room_review.py E:/FuXuanLab/scratch/20261223-seat-poise/review E:/FuXuanLab/scratch/20261223-workshop-r06-anim/poise_retake --seat-mode cycle --seat-height 1.08 --seconds 22 --seed 7951`，每次使用新目录。隔离构建 verified.log 通过，Assembly-CSharp.dll 20:00:58。Quick 编译通过，RunTests 对应 logs/build/test_results.xml 20:02:01 共 1178，1174 通过、4 跳过、0 失败，RoomSeatTests 12/12。
