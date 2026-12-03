# ADR: 符玄 3D 桌面伴侣与助手——感知、自主栖息与三端治理顶层架构收敛

> **文档定位**：本 ADR 承接 [`2026-12-02-six-systems-northstar-and-acceptance.md`](2026-12-02-six-systems-northstar-and-acceptance.md)，基于 `main` @ `51c3476`（`checkpoint-20261203-ankle-fix`）实机验收结果，冻结下一阶段 **Unity 3D 具身端 / WebView2 独立前端 / `:19876` 本地桥接** 的感知、内在动机、动作混合与系统治理架构，并给出基于代码真相的差距核对与 Phase 0 止血计划。
>
> **决策日期**：2026-12-03
> **基线锚点**：`main` @ `51c3476`（EditMode `478/482` passed, `0 failed`）
> **状态**：已确认顶层架构收敛（待 Phase 0 改动计划确认后启动编码，不破坏 `51c3476` 基线）

---

## 一、背景与实机暴露的核心问题

`51c3476` 已完成 N3 V1（`v6_heading.onnx`，12D）默认随包运行、CFM V2（18D）稳态导出、Level A 回眸 3 秒标杆、回身支撑脚防翻折修复以及 WebView2 七皮肤动态背景前端原型。实机验收表明动画流畅度已达标，但暴露出两类旧债与两类结构性短板：

1. **旧债（Phase 0 止血项）**：
   - **向右走步态不对称**：向右行走时手臂与双腿步态观感不如向左自然。
   - **莫名跑出屏幕**：日常巡航频繁走到屏幕边缘以外。
2. **结构性短板（Phase 1–2 架构主线）**：
   - **3D 具身侧近乎无感官**：现有 `ActivityTracker` / `BrowserTabReader` / `ClipboardMonitor` 仅接入文字聊天上下文（`ChatManager`），未接入 3D 具身大脑；3D 侧 `WindowsScreenInput` 仅轮询鼠标静止与前台句柄变更，导致角色像“蒙眼木偶”。
   - **行为以无目标踱步为主**：缺乏内在状态机与“坐栏摆腿 / 托腮陪看 / 独处推演”等栖息母态，难以呈现“活在电脑里的人”的番剧感。

---

## 二、已拍板的顶层架构决策

### 2.1 感知架构：6 路全屏正交传感器 + 4 道硬阀门

放弃“脚边小块盲区”与“全屏高频截图”两个极端，采用**全屏低带宽感知 + 可移动注意力光圈**（全部运行于 Unity 主渲染循环之外）：

| 层级 | 传感器 | 覆盖范围 | 采集手段 | 节律 / 触发 | 带宽上限 |
|---|---|---|---|---|---|
| **全局语义** | 1. 窗口与舞台几何 | 全屏 100% | 复用 `ActivityTracker` / `BrowserTabReader` + 前台进程/标题 + `DWMWA_EXTENDED_FRAME_BOUNDS` 窗口矩形 | 切窗/移动事件或 `2Hz` | `< 500 B`，Top 5 可见窗 |
|  | 2. UIA 焦点与弹窗 | 全屏 100% | Windows UI Automation 仅读焦点控件周边及新弹窗/报错框（树深 `≤ 3`） | 焦点/弹窗事件 | `≤ 500 字符` |
|  | 3. 键鼠节律与意图 | 全屏 100% | 鼠标坐标/停留时长、键鼠密度（**严禁录按键内容**）、剪贴板更新信号 | `5–10Hz` 内存聚合 | `< 100 B` 数值 |
| **全局余光** | 4. 全屏变化雷达 | 全屏 100% | `160×100` 灰度帧差，输出变化热区包围盒与面积比 | `1–2Hz` 纯 CPU（`< 1ms`） | `16 KB/帧`，**绝不进 LLM** |
| **动态聚焦** | 5. 可移动视线 ROI | 全屏任意点 | 瞄准注视点 / 热区切局部高清图；**默认 WinRT OCR 本地转文字**，无字画面才按需走小 VLM | 好奇触发；VLM 硬冷却 `≥ 3–5 min` | ROI `≤ 512×512` 或 OCR `≤ 300 字` |
| **显式助手** | 6. 显式任务载荷 | 目标窗/全屏/文件 | **100% 由用户主动召唤触发**（`F8`/提问/拖文件），抓缩放图 + 授权文件，用完即焚 | 用户显式触发 | 长边 `≤ 1280px`（JPEG q=75） |

**四道硬阀门与隐私红线**：
1. **模式光圈（`AttentionAperture`）**：日常陪伴（90%）只开 1–4 号 + 偶发本地 OCR；好奇态放行单张 `≤ 512px` ROI 后立即合拢；助手态瞬时开放 6 号，任务结束退回。
2. **时间降噪与习惯化（Habituation）**：同一热区连续变化 `> 3–5s` 标为动态背景并静音；`< 1%` 面积微小周期变化死区过滤；仅响应**状态跃迁**。
3. **上下文 Token 阀门**：感知层不追加对话日志，仅覆写唯一一份 **`WorldStateSnapshot`**（硬上限 `300–500 Tokens`），仅高价值结论沉淀入 `PetMemory`。
4. **隐私熔断**：密码管理器、银行/支付页、无痕窗口、私聊窗命中黑名单即熔断 2/4/5/6 号，仅输出 `privacy_protected`；所有局部图像纯内存流转、不落盘。

### 2.2 内在动机与栖息动作：80% 栖息 + 20% 有目的移动

- **4 维慢变量 + 效用活动栈（Utility AI + 滞回锁定）**：
  - 4 个正交内驱力：`Absorption`（自处专注）、`Curiosity`（外界好奇，窥视后立即衰减）、`SocialDrive`（社交亲近欲，交互后归零）、`RestDrive`（栖息倾向，随站立时长与昼夜起伏）；`PetMemory` 作为低频偏置输入。
  - 5 个持续微活动（单次 2–10 分钟）：`PerchRest`（坐栏小憩）、`SoloDivine`（独处推演）、`QuietWatch`（托腮陪看）、`Relocate`（有目标移动）、`EngageUser`（高优回应）。
  - 当前活动享有 `+0.25` 承诺惯性加分与最小时长锁定；遵循 **90 / 9 / 1 表达漏斗**（90% 仅表现为神态/微动作），高密度操作期静默，全局主动开口硬冷却 `15–25 min`。
- **统一动作执行（依托 `MotionCerebellum` + `BodyPoseCommit`）**：
  - 上层 Utility、用户呼唤与注意力提供活动、移动或注视目标。`MotionCerebellum` 在身体运行期间持有同一个 `IPoseSource` 入口，负责混合、让位和接续。帧末由 `BodyPoseCommit` 应用附加层并提交骨骼。
  - 小脑内部由 `ActionChunkBridge` 使用现有 `NeuralActionChunkSource` / `MotionMatchingProvider` 执行步态。`PerchPoseSource` 继续提供坐栏摆腿、独处推演、托腮陪看三套 `Enter → Loop + Additive → Exit` 姿态，执行层允许眼头响应叠加于正在进入的座姿。
  - 抓取时 M0 物理约束接管。执行层保留被抓前的可见姿态进行过渡，站姿参考只用于初始化物理代理，松手后使用最后提交的落地帧与实际左右脚接触交回步态。后续模型可以替换内部姿态来源，沿用统一动作入口和交接规则。
- **两阶段舞台**：
  - Phase 1：严格以任务栏 / 屏幕底边为唯一栖息舞台；
  - Phase 2：安全软件窗顶栖息（仅前台非最大化窗、`DWMWA` 真实顶边、避让左 `260px` 标签区与右 `180px` 按钮区、`SetWinEventHook` 联动 M0 下落 + M1 落地缓冲、鼠标靠近让位）。

### 2.3 跨三端系统治理红线（Unity / WebView2 / `:19876` Bridge）

1. **单一权威（SSOT）**：`:19876` Bridge 统一持有 `Session`、`TaskStore`、`Memory`、`WorldStateSnapshot` 写权限；WebView2 与 Unity 退化为纯视图、传感器与动作执行器，共享版本化 JSON Schema。
2. **全局抢占与原子打断（跨进程 `ControlEpoch`）**：优先级 **P0（抓取/急停/隐私熔断）> P1（`F8`/点击/新消息/喊停）> P2（工具审批）> P3（异步任务汇报）> P4（自主陪伴）**；任意 `epoch` 递增原子完成：掐断 LLM 流、取消/降级 `task_id`、收束气泡与口型、通知 `BodyPoseCommit` 平滑收步。
3. **快慢双回路解耦**：Unity System 1（`<100ms`）先行转眼/回眸/倾听态；Bridge System 2 流式汇合，`>2.5s` 切沉思微动作，离线/超时非阻塞熔断。
4. **防提示词注入与工具权限硬隔离**：屏幕/OCR/剪贴板内容严包为不可信数据块；**自主 L1/L2 内心戏通道代码层零工具权**；62 个注册工具分 Tier 0（只读静默）/ Tier 1（可逆本地 + 回滚清单）/ Tier 2（不可逆/外发/Shell 强制审批弹窗 + 审计日志）。
5. **24/7 宿主机资源治理矩阵**：全屏 3A 或 GPU `>85%` 自动隐身或降 `5–10 FPS` 并暂停 ONNX 与 4 号雷达；锁屏/离座/低电量暂停采样并释放缓冲；WebView2 隐藏时休眠 Canvas。
6. **记忆分层与端到端观测**：`WorldStateSnapshot`（覆写）→ 短期情景摘要 → 长期稳定画像（置信度/衰减 + WebView2 可视化编辑删除）；全链路透传 `trace_id` + 看门狗自愈。

---

## 三、基于 `51c3476` 仓库真相的复用点与差距核对

| 架构模块 | `51c3476` 现有代码真相 | 可直接复用 | 核心差距 / 需补建 |
|---|---|---|---|
| **姿态提交与混合管线** | `Model3D/BodyPoseCommit.cs`（Order 19，`IPoseSource` + 有序 `IPoseLayer`）、`Core/M4/ActionChunkBridge.cs`（`IPoseSource` + `SeedVisiblePose`） | `BodyPoseCommit`、`IPoseSource`、`IPoseLayer`、`SeedVisiblePose` 完全契合 | 缺 `PerchPoseSource`（三段式栖息源）及与 `ActionChunkBridge` 间的惯性切换调度 |
| **控制权与抢占令牌** | `Core/M0/BodyControl.cs` 已有 `ControlAuthority`（`Autonomous / UserGrab / UserDirectCall / Recovering`）与单调递增 `Epoch` | 进程内 `ControlToken` / `Epoch` 状态机可直接升级复用 | 当前仅限 Unity 本地；缺 P0–P4 完整枚举与跨 Unity / Bridge / WebView2 的 `ControlEpoch` 同步协议 |
| **舞台边界与行走约束** | `Core/M3/DesktopStageSpace.cs`、`StageBoundaryProfile.cs`、`Model3DRenderer.Stage.cs`、`Model3DRenderer.V1.cs`、`DesktopPet.cs` | `DesktopStageSpace` 基础几何与 `BoundaryLean` 可复用 | `StageBoundaryProfile.allowCrossing` 默认 `true`，且 `GroundTask.MoveLeftEdge/MoveRightEdge` 直接以 `OutsideGoal` 为目标，缺少 `PeekIntent` 令牌隔离 |
| **桌面传感器（1–6 号）** | `ActivityTracker.cs`、`BrowserTabReader.cs`、`ClipboardMonitor.cs`（接聊天）；`Core/M2/WindowsScreenInput.cs`、`ScreenChanges.cs`（接 3D） | 1/3 号已有部分 Win32 基础实现，可抽取为离主线程服务 | 缺 `DWMWA_EXTENDED_FRAME_BOUNDS` 窗口矩形列表、2 号 UIA 焦点/弹窗、4 号 `160×100` 全屏灰度雷达、5 号 WinRT OCR/低频 VLM ROI、隐私黑名单熔断与 `WorldStateSnapshot` |
| **三端权威与桥接（`:19876`）** | `openclaw_bridge.js` 目前为纯无状态转发（`/health`、`/search`、`/task`、`/compile_latex`、`/generate_office`、`/extract_pdf`）；`ChatManager` 持有会话与记忆；`frontend/` 仅接 `/health` | 鉴权（`x-bridge-token`）、PM2 守护、`/task` 异步骨架、WebView2 七皮肤 UI | 缺 `Session` / `WorldStateSnapshot` / `Memory` / `Approval` 统一权威端点、WebSocket/SSE 事件推送及三端 JSON Schema |
| **工具审批与分级** | `ToolEngine/ToolRegistry.cs`（62 注册工具）、`ToolConfirmManager.cs` | 现有注册表与危险工具确认框架 | 需按 Tier 0/1/2 显式分级、补 Tier 1 回滚清单，并确保自主 L1/L2 通道零工具权 |

---

## 四、Phase 0（旧债止血）具体定位与改动计划（待确认后执行）

### 4.1 缺陷 1：莫名跑出屏幕（已 100% 定位到 3 处确切根因）

1. **`Model3DRenderer.Stage.cs`（L55–59）与 `Model3DRenderer.V1.cs`（L159–165）**：
   - `DesktopPet` 日常随机巡航包含 `GroundTask.MoveLeftEdge` / `GroundTask.MoveRightEdge`（权重各为 `1`）。只要抽到这两个任务，`TryConstrainStageWalk` 和 `ResolveDesktopTravelGoal` 会直接把目标设为 `stage.OutsideGoal(side, StageRestDepth)`——即**故意把她往屏幕外送**。
2. **`Model3DRenderer.V1.cs`（L273–281，`edgeAdjustment`）**：
   - 一旦进入屏外，即使没有观察目标，也会把 `_brainGoal` 维持在 `OutsideGoal(_stageSide, StageRestDepth)`，导致她滞留屏外。
3. **`Model3DRenderer.V1.cs`（L337–338）**：
   - `StepBrain()` 无条件把 `x` 限幅到 `[Left - CrossDepth, Right + CrossDepth]`，未区分“日常屏内安全边界”与“显式越界探头边界”。

**Phase 0 改动方案**：
- 在 `DesktopStageSpace.cs` 中显式拆分：`InsideClamp(int x, int margin)`（屏内安全边界，含人物半宽/安全留白）与 `CrossClamp(int x)`（仅持有显式 `PeekIntent` 或 M3 验收 review 模式时启用）。
- 在 `Model3DRenderer.Stage.cs` / `Model3DRenderer.V1.cs` 引入 `bool HasPeekIntent` 令牌（默认 `false`）：
  - 日常 `MoveLeftEdge / MoveRightEdge` 与普通 `MoveLeftTime / MoveRightTime` 一律改走 `stage.InsideGoal(side, safeMargin)`，严禁在无 `PeekIntent` 时使用 `OutsideGoal`；
  - `StepBrain()` 无 `PeekIntent` 时强制 Clamp 在 `[Left + safeMargin, Right - 1 - safeMargin]` 内；若因拖拽/切分辨率意外落在屏外且无 `PeekIntent`，自动拉回屏内安全区；
  - 保留 M3 测试探针（`Model3DRenderer.TestProbes.cs` / `_stageReview`）显式授予 `PeekIntent`，确保既有 M3 越界探头测试不退化。
- 补齐 EditMode 单元测试：验证无 `PeekIntent` 时 `MoveLeftEdge/MoveRightEdge` 与自由行走永不越过屏内安全边界；授予 `PeekIntent` 时仍可按 `CrossDepth` 探头并安全回退。

### 4.2 缺陷 2：向右走手脚步态不自然（定位假设与验证路径）

代码审读已锁定 **3 个高嫌疑点**（将在 Phase 0 第一步用同一组双侧对比单测/离线采样直接定位真因，再最小化修复）：

1. **`Model3DRenderer.V1.cs`（L331 & L339）坐标/脚锁重基符号核查**：
   - L331 写 `_brainPixelRemainder -= motion.Translation.x * ppm`（表明屏内向右 `delta > 0` 对应世界 `Translation.x < 0`）；
   - L339 写 `_brain.RebaseSupports(Vector3.left * ((x - StageCenter) / ppm))`，需对照 `isolatedWorldOrigin` 与相机朝向（`_frontFacingYaw`）严格验证左右走时支撑脚锚点重基方向是否与 `Translation.x` 相消而非叠加。
2. **`NeuralActionChunkSource.cs`（L230–240 & L327–370）神经姿态与 `_fallback` 脚触地相位失配**：
   - `NeuralActionChunkSource.Advance()` 用 `0.92` 混合神经模型关节旋转，但 `Current.FootContact`、`Current.Translation`、`Current.Yaw`、`Current.YawDelta` 全部取自 `_fallback`（`MotionMatchingProvider`）。
   - 同时，`slow_walk` 验收路径（`Model3DRenderer.V1.cs` L306）此前仅测过单一方向（`-travelFacing`），未做 `+travelFacing` vs `-travelFacing` 对称性对比。需实测 `v6_heading.onnx` 与 `MotionMatchingProvider` 在 `sign = -1`（左走，`yaw = +travelFacing`）与 `sign = +1`（右走，`yaw = -travelFacing`）下的：
     - `BuildCondition()` 输出的 12D 轨迹是否严格对称；
     - `_fallback` 选出的 clip 与 `FootContact` 相位在左右方向是否对称；
     - `ActionChunkBridge.SupportFoot.Apply()` 在左右走时的脚踝矫正量、膝盖极向量（`rootRotation * Vector3.forward`）与手臂摆幅是否存在单侧偏置。
3. **修复与回归门禁**：
   - 根据实测定位结果修复对应符号/相位/条件输入问题；
   - 新增左右走对称性 EditMode 回归测试（对比 `sign = -1` 与 `sign = +1` 稳定行走段的步频、脚锚点误差、鞋底倾角与肩/肘对称摆幅），再跑全量 EditMode + Player 增量构建。

---

## 五、分阶段退出门禁（总览）

| 阶段 | 核心交付 | 退出门禁 |
|---|---|---|
| **Phase 0** | 右走步态对称修复；屏内安全边界与 `PeekIntent` 拆分 | 实机左右走对称、长时挂机零意外出屏、全量 EditMode 绿 |
| **Phase 1** | 冻结三端 Schema（`WorldStateSnapshot` + `ControlEpoch`）；离主线程 L0 传感器 + 4 维 Utility 状态机 + 3 套任务栏 `PerchPoseSource` | 零 Token 实现“睁眼看桌面 + 80% 栖息 + 20% 有目的移动”，无缝衔接 `BodyPoseCommit` |
| **Phase 2** | L1（WinRT OCR + 低频 VLM）、零工具权 L2 内心戏、WebView2 接 `:19876`（真聊天/记忆/审批）与资源降级矩阵 | 端到端全屏助手问答 + 异步办事可打断 + 隐私/注入红线单测全过 |
| **Phase 3** | 评估切换默认神经模型至 `CFM V2`；开启安全软件窗顶栖息 | 长稳压测无掉帧/无穿模/无抢焦点 |
