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

## 独立编译与离线测试限制

本目录通过 `.NET` `csc.exe` 与离线模拟 `BodyControl`/目标夹具完成方向辨识、邻行区隔、手忙/近距/遮挡降级及抢占连续释放逻辑单测；**离线单测不能代替隔离 Player 与真实盲评实机录像**，完整 Unity 编译、真实身体表达连续性及静音去高亮场景下人眼辨识具体句子仍须后续隔离 Player 实机验证。
