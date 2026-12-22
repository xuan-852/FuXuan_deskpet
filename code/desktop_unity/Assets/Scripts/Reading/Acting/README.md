# RD11 · ReadingIntent（身体引导阅读意图层）

将 `RD10` 输出的可撤销空间目标（`ReadingResolvedTarget`）结合角色身体情境（`ReadingBodyContext`）转换为纯粹、可撤销的 `ReadingIntent` 提案，交由既有注意力与身体控制链决定视线、转头、指读手势或站位调整。

**核心边界**：
- 只输出可撤销的意图与方向/引导数据，**不直接写任何骨骼 `Transform`，不绕过 `BodyPoseCommit`**；
- **不包含固定动画关键帧脚本，不硬编码任何 PDF 文档、特定句子或屏幕分辨率**；
- 停讲、失焦、撤权、换书或 `ControlEpoch`/用户抢占时立即退出 `Engaged` 权威并保持 `VisualBlendWeight` 连续平滑收手回归（`Releasing -> Idle`）。

## 文件清单

- `ReadingActingContracts.cs`（+ `.meta`）：`ReadingEngagementMode`、`ReadingHandPreference`、`ReadingGestureBlockReason`、`ReadingIntentPhase`、`ReadingReleaseReason`、`ReadingBodyContext`、`ReadingReleaseCondition`、`ReadingIntent`。
- `ReadingIntentPlanner.cs`（+ `.meta`）：纯几何/工效规划器 `TryPlan(...)`，计算连续 `YawDegrees`、`PitchDegrees`、左右手选择、近距/手忙/遮挡降级及不压字的净空引导点 `HandGuidePoint` / `PointingDirection`。
- `ReadingIntentController.cs`（+ `.meta`）：带平滑连续释放状态机的控制器 `EvaluateFrame(...)`、`RequestRelease(...)` 与 `TryBuildObservationProposal(...)`。

## 与既有注意力、控制及姿态提交链路的接线说明

1. **上游目标输入（`RD10`）**：宿主维护 `ReadingTargetAdapter` 并接入 `:19876` Bridge 权威状态（`IsAuthorized`、`IsWindowFocused`、`ActiveDocId`/`ActiveRevision`、`CurrentControlEpoch`）与空间映射。
2. **中枢意图生成（`RD11`）**：在 `Model3DRenderer.Update()`（或隔离测试入口的常规帧驱动）中构造只读 `ReadingBodyContext`（读取自上一帧 `BodyPoseCommit.Frame` 的头部/躯干基座位置、朝向与左右手忙碌标记），调用 `ReadingIntentController.EvaluateFrame(dt, context, bodyControl.Current, manualStop)`：
   - 当返回 `Phase == Engaged` 时：
     - 调用 `TryBuildObservationProposal(spaceVersion, out proposal)` 生成 `FuXuanPet.Core.M0.ObservationProposal` 并通过 `BodyControl.Issue(proposal)` / `TryAccept(...)` 仲裁；
     - 将 `GazePoint`、`HandGuidePoint`、`PointingDirection`、`VisualBlendWeight` 及 `AllowHandGesture` 喂给既有注视/手部协同或小脑目标通道（例如 `FuXuanLookAtController` / `M0GazeTurnView` / 后续联合小脑目标输入口）。
   - 当停讲、失焦、撤权、换书、`ControlEpoch` 抢占或用户直接呼唤/抓取发生时：
     - `EvaluateFrame` 立即切换至 `Releasing` 并阻断新的 `TryBuildObservationProposal`，同时保持最后的视线/引导目标方向随 `VisualBlendWeight` 平滑衰减至 `0`，避免骨骼一帧跳变，由既有 `BodyPoseCommit.LateUpdate()` 统一收口提交最终姿态。

## 隔离实机接线与证据边界

2026-12-23 的接线以 `Model3DRenderer.Reading.cs` 为准。只有测试账户且 `FX_READING_STAGE_DIR` 与隔离 Profile 一致时启用。上文 :19876 仅为原接入设想。实测使用隔离 loopback 会话，按当前选段首行的实际可见矩形映射到相机空间，过期、失焦或停止时解除指引。经 `ScreenAttention` 接受后由既有视线、M17 及 `BodyPoseCommit` 处理，手臂方向约束仅用于本次对照。手势中立对照保留眼神与转向。

离线 C# 独立验证只覆盖意图边界。隔离 P3 的两组实机对照与 P4 启停复核、操作步骤、版本及剩余范围见[共读验收记录](../../../../../../docs/decisions/2026-12-22-reading-workspace.md)。尚未完成真人首看与原生键鼠验收。
