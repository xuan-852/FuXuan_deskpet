# 三位一体连续体验切片 — 掌中星印与黄昏距离导演

> **作用**：把「桌面助手」与「电子生命桌宠 / 屏保」从两套分立界面收拢到同一具身体上，为两家远期愿景（`docs/decisions/2026-12-23-four-ai-visions-synthesis.md` 的 P1 15 秒无按钮切片、P2 助手具身化）提供已实机验证的最小垂直切片。本模块只做**只读投影、光效与镜头距离编排**：不直接写骨骼（姿态仍统一经 `BodyPoseCommit` 提交），L1/L2 层零工具执行权，审批决定仍走既有 `/v1/approvals` 与 `/task/{id}/approve` 人工审批端点。

## 一、作用

1. **掌中星印（Task World Seal）**：多代理后台任务与当前对话的原生工具审批，都投影为符玄右手掌心上方的一枚星印光效，而不是再弹一个窗口。
   - `idle`：完全隐藏，不占用日常画面（对应北极星 #4 懂分寸不骚扰）。
   - `queued` / `running`：暖奶油色呼吸环 / 星紫双层反向旋转星轨与螺旋星尘。
   - `awaiting-approval`：琥珀金四芒星印（✦ 外轮廓 + 旋转虚线星盘环 + 4 颗环绕星珠），缓慢呼吸脉冲提示「待你落印」。
   - `done`：金色星芒 + 上升金尘余晖，默认 12s 后自然衰减回 `idle`（末 5s 渐隐）。
   - `failed`：暗红下沉余烬与落灰（绝不染成金色），45s 后衰减回 `idle`（末 15s 渐隐）。
   - `cancelled`：冷银扩散细环，5s 后回 `idle`（末 2.5s 渐隐）。
2. **黄昏退潮 → 独处 → 撞见（Focal Continuum）**：距离导演把「屏保式陪伴」与「桌面在场」缝成一条连续曲线，不需要按钮切换模式。
   - **黄昏退潮（`Retreating`）**：连续 OS 键鼠无输入超过阈值（默认 75s，可由 `FU_XUAN_CONTINUUM_IDLE_SEC` 配置）后，镜头沿视线向后轻拉（最远约原相机距模型深度的 22% 偏移，平滑缓动），身后暖黄昏光晕渐起。
   - **独处月夜深居（`InnerWorld`）**：暖光溶入月色蓝晕（人物身后 +Z 偏移的柔光与双圈星盘环，被人物剪影自然遮挡形成月晕），14 颗星尘在肩外椭圆轨道缓转，视线轻柔下垂，并**挂起 `Perch` 随机主动散步/自主事项**（`SuppressProactive`）。
   - **撞见（`Returning`）**：一旦用户鼠标/键盘活动（OS idle < 2.5s）、抓取/拖拽硬打断或显式回归，星尘向心螺旋收敛至胸前心口高度，暖金星芒一亮，视线抬向镜头，镜头在 **0.2–1.2s 硬上限内**（默认 0.95s）平滑退回原取景。

## 二、架构

### 2.1 掌中星印数据链

```
taskStore (openclaw_bridge.js) ─┐
                                ├─> task-world-projection.mjs ──> /v1/runtime POST 回包 taskWorld
nativeApprovals (phase2-auth) ──┘        │ 调用 task-lamp.cjs (createRequire)
                                         ▼ 精简视觉标量（严禁命令/正文/error文本）
BridgeRuntime.Sync (0.18s) ──> TaskWorldSignal.FromJson ──> Model3DRenderer.ApplyTaskWorldSignal
                                         ▼ LateUpdate (在 UpdateWorldPoseAndFraming 之后)
StarSealView (Layer 30, 两个 draw call: 径向柔光面片 + 矢量星芒线) + 右掌骨骼只读位置
```

- **复用孤儿模块 `reading/starmaking/task-lamp.cjs`**：`task-world-projection.mjs` 通过 `createRequire` 调用其 `projectTaskLamp` 做任务状态归一（含 `confirmed` 透传：结果未确认完成不会染金）。路径解析先找同目录 `./reading/starmaking/task-lamp.cjs`，找不到则回退平铺 `./task-lamp.cjs`（便携包与测试平铺暂存均支持）。
- **选择优先级**：原生对话待审批（`status=='pending'` 且未过期）> 后台任务待审批 > `running` > `queued` > 终态余晖（`failed` 30 > `done` 20 > `cancelled` 10）。终态首次见到时间记在投影器 `Map` 中（30 分钟清理一次），**不会因任务仍留在 `taskStore` 而无限重置残留计时**。
- **隐私边界**：输出字段严格白名单 15 个视觉标量与 ID（`state/taskId/approvalId/origin/tone/level/pulse/alpha/residue/awaitingApproval/failed/success/stale`），ID 仅允许 `[A-Za-z0-9_-]{1,80}`。命令、`task` 正文、`error` 堆栈、审批 `description` 永不进入该回包与 Unity 视觉日志。
- **C# 新鲜度保护**：`TaskWorldSignal.FreshnessAlpha(elapsed, maxAge=2.5s, fade=0.5s)` 在心跳断流 2s 后开始线性衰减、2.5s 归零，防止 Bridge 卡死时一枚审批星印永远冻在掌心。颜色由 `state` 决定而非 `tone` 字符串，`failed` 即使收到 `tone='gold'` 也保持余烬红。
- **渲染实现**：`Assets/Scripts/StarMaking/StarSealView.cs` 在 `ModelLayer = 30` 用 `Sprites/Default` 绘制两张动态 Mesh（`renderQueue` 3090/3095），自带 64×64 径向衰减纹理，随覆盖相机渲染进 `_overlayCamera`；掌心位置取 `RightHand` 与 `RightMiddleProximal` 插值并朝相机偏移，世界尺寸按 `_modelHeightMeters` 缩放（不按 `modelScale` 二次放大）。不读改 `_bodyPoseCommit`，不直接改骨骼矩阵。

### 2.2 距离导演数据链

- **纯 C# 状态机** `Assets/Scripts/Core/Continuum/FocalContinuum.cs`：`Companion → Retreating → InnerWorld → Returning → Companion`。`ReturnDurationSeconds` 强制夹在 `[0.2, 1.2]`（NaN/Infinity 回落 0.95）；`Returning` 中持续 `hardInterrupt` **绝不重置已累积时间**，保证「撞见」一定有界。
- **显式独处保持**：`TriggerAloneNow(holdSeconds)` 设置 `_manualHold`（仅 `holdSeconds > 0` 时），显式独处期间即使 OS idle = 0 也不会被低空闲计数立刻弹回；仍尊重拖拽/抓取 `hardInterrupt`、`ForceReturn()` 和到期自动回归。`BeginReturn()` 清除 `_manualHold`。
- **OS 输入空闲读取**：`Model3DRenderer.Continuum.cs` 在 Windows 用 `GetLastInputInfo` + 无符号 `Environment.TickCount` 差值计算秒数（抗 49.7 天回绕）；测试可经收件箱覆盖。
- **相机与视线不叠加、不残留**：镜头偏移在每帧 `UpdateWorldPoseAndFraming()` 之后基于当前帧新相机位置施加（不累加、内部 `PresentCourtyard` 提前返回也不受影响）；视线仅在 `_m0AttentionProbe/_m0GrabProbe` 为空且非拖拽、非 `M17Active`（宏保护内）时经 `_lookAtController.SetGazeTarget` 施加，回归 `Companion` 或销毁时配对调用 `SetGazeTarget(null, null)` 归还控制权。
- **主动行为挂点**：`Model3DRenderer.Perch.cs` 的 `autonomous` 增加 `(_continuum == null || !_continuum.SuppressProactive)`，独处理时不再触发未请求的自主走动。

### 2.3 打包依赖与测试收件箱

- **Bridge 打包清单**：凡拷贝 `phase2-authority.mjs` 到隔离目录的脚本都必须同时拷贝 `task-world-projection.mjs` 和 `task-lamp.cjs`。已同步：`scripts/test/bridge_phase2.cjs`、`bridge_approval_recovery.cjs`、`bridge_phase2_desktop.cjs`、`role_pack_firefly_e2e.cjs`、`installer/build-portable.ps1`、`installer/build-installer.ps1`（校验项）、`installer/verify-acceptance.cjs`。
- **`@@trinity:` 收件箱命令**（仅 `ChatManager.IsTestMode` 生效，处理于 `RightPanel.TestInbox.cs`）：
  - `@@trinity:status`：输出 `[Continuum] status state=... suppress=... lastReturnSec=...` 与 `[TaskWorld] status state=... visual=... smoothAlpha=...`。
  - `@@trinity:alone` / `@@trinity:return`：显式触发 18s 独处保持 / 立即回归。
  - `@@trinity:idle:<秒>` / `@@trinity:clear-idle`：覆盖/清除 OS 空闲秒输入（测真实阈值分支用）。
  - `@@trinity:shot:<name>`：从 `_overlayRT` 抓取 3D 角色与 Layer 30 光效 PNG 到 `<FU_XUAN_DATA>/action_captures/<name>.png`。

## 三、迭代

### 2026-12-26 首个实机验证版本

- **EditMode 单测**：`TaskWorldSignalTests`（3 例：字段白名单与钳制、新鲜度衰减、failed 不染金）、`FocalContinuumTests`（4 例：回归时长钳制、阈值退潮与撞见 ≤1.2s、连续硬打断不重置计时、显式独处保持不被低空闲弹回）。连同主线全量测试共 **1215 例：1211 通过 / 0 失败 / 4 跳过**（`.\build.ps1 -RunTests` rc=0）。
- **Node 测试**：`node scripts/test/task-world-projection.test.cjs` 7 组断言全过（含秘密命令不外泄、过期审批回退、`confirmed=false` 不染金、failed 45s / done 12s / cancelled 5s 残留衰减）；既有 `bridge_phase2.cjs`、`bridge_approval_recovery.cjs`、`bridge_storage.cjs` 全部通过。
- **隔离 FX_DAILY Player 端到端**（`node scripts/test/trinity_desktop_verify.cjs <DesktopPet.exe> <E:\FuXuanLab\scratch 下目录>`，证据 `trinity-run-07/result.json`，rc=0）：
  - 真实 `POST /task` → 模拟 Gateway `approval` 流事件 → `taskStore.pendingApproval` → `taskWorld` → Unity `awaiting-approval` 星印 `smoothAlpha=1.00`；同一时段 F2 `FuXuan.WebView.exe` 打开且 SSE 鉴权通过（`opening bundled host` 仅一次，再命令即最小化）。
  - 审批命令标记 `SECRET_CMD_MARKER_7788` **未出现在 `unity.log`**（命令文本零泄漏断言通过）。
  - 审批 `allow-once` → 真实任务转 `done` → 掌中金色余晖 → 约 12s 自然衰减回 `idle`；第二次任务 `deny` → 任务取消 → 冷银 `cancelled` 余晖。
  - 真实空闲阈值分支（`idle:80` 输入覆盖，非直接改状态）→ `Retreating` → `InnerWorld` 且 `suppress=True`；`idle:0` 模拟手落鼠标 → 两次实测回归耗时 **0.964s / 0.968s**（均 < 1.5s，另一次构建实测 0.958s）；显式 `alone`/`return` 路径亦通过；干净退出码 0，MotionBricks 就绪后无新增异常（仅启动期两条已知 `Live2DRenderer`/`CubismRaycaster` NRE）。
  - 截图产物：`trinity-run-07/isolated-data/action_captures/trinity_01_awaiting_seal.png`、`trinity_02_done_gold.png`、`trinity_03_inner_world.png`、`trinity_04_returned.png`（深色底预览 `_darkpreview.png` 仅作审阅辅助，非原始渲染改动）。

## 四、注意

1. **证据口径**：上述端到端验证使用**合成 Gateway 审批事件与收件箱/脚本触发**，不等同于真人原生键鼠盲辨、真人主观盲评或连续 3 天共处验证。实机覆盖了 `awaiting-approval`/`running`/`done`/`cancelled`/`idle` 与 `FocalContinuum` 全相位；`failed` 余烬态目前由 Node 与 EditMode 单测覆盖（配色/时长断言），未在本轮实机脚本中单独触发。
2. **姿态红线**：本模块绝不向 `Animator` 骨骼写 transform、不调用 `BodyPoseCommit` 写层接口，也不伪造坐姿/抬手；掌心位置完全跟随当前已提交骨骼（她抬手时星印在抬起的掌心，垂手时在身侧掌缘上方）。
3. **默认隐藏与余晖清理**：日常 `idle` 完全隐藏；余晖 TTL 到点必须回 `idle`。修改 `task-lamp.cjs` 状态枚举或 `taskStore` 字段时，同步跑 `task-world-projection.test.cjs` 与 4 个隔离 Bridge 测试拷贝脚本。
4. **旧冒烟脚本不再代表 F2 链路**：`scripts/test/smoke/runtime_smoke.cjs` 面向旧 IMGUI 面板与 Live2D 默认回退链，不能作为当前 F2 WebView2 + MotionBricks 3D 主线的验收门禁；使用 `bridge_phase2_desktop.cjs --daily-webchat` 与 `trinity_desktop_verify.cjs` 做隔离验收。
