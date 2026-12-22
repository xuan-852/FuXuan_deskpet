# RD10 · ReadingTargetAdapter（可撤销空间目标适配层）

负责将前端/Bridge 传入的共读 `Target`（物理屏幕坐标、文档身份、`ControlEpoch`、帧序与时效）校验并转换为角色可见的纯目标数据（`ReadingResolvedTarget`）；**只传目标数据，不接传感器、物理引擎或骨骼姿态，不包含任何本机显示器/像素常量或画面缓存**。

## 文件清单

- `ReadingTargetContracts.cs`（+ `.meta`）：`ReadingTargetInput`、`ReadingHostSnapshot`、`ReadingSpatialProjection`、`ReadingResolvedTarget`、`IReadingSpaceMapper`、`IReadingHostStateProvider` 与委托包装器。
- `ReadingTargetAdapter.cs`（+ `.meta`）：`ReadingTargetAdapter.TryResolve`、`TryValidateActive`、`Clear`。

## 核心校验规则

1. **宿主权限与焦点优先**：`IsAuthorized == false` 或 `IsWindowFocused == false` 或宿主文档无效时，立即调用 `Clear(...)` 清除当前目标并拒绝新帧（`Unauthorized` / `FocusLost`）。
2. **`ControlEpoch` 与文档版本隔离**：`input.ControlEpoch != host.CurrentControlEpoch` 返回 `StaleEpoch`；`DocId` / `Revision` 不匹配返回 `DocumentMismatch`；若当前持有目标属于旧 epoch 或旧文档，同步清除。
3. **帧序与重复防护**：同 `(epoch, docId, revision, requestId)` 下 `frame == lastFrame` 判为 `DuplicateFrame`，`frame < lastFrame` 判为 `OutOfOrderFrame`；切换 `requestId` 后，此前同代际已退出的旧 `requestId` 迟到包同样拦截。
4. **隐藏与恢复**：身份、代际、文档与帧序均通过的隐藏帧（`visible == false`，即便携带零宽/负宽或 `NaN` 坏框）也必须推进当前请求水位（防止更早的可见帧复活）并立即 `Clear(TargetHidden)`；乱序旧隐藏帧直接拒绝不误伤更新的正确目标。映射失败时同样推进水位并清除；随后收到授权恢复、重新聚焦及更新帧序（或新 `ControlEpoch` / 新 `RequestId`）的合法帧时自动恢复。
5. **映射回调期重入与漂移防护**：`_spaceMapper.TryMapPhysicalToStage(...)` 返回后、提交新目标前重新核对最新宿主快照（撤权、失焦、切书、换 `ControlEpoch`、空间版本漂移、超期）及 `_mutationVersion` 重入标记，任一变更立即清除并拒绝采用旧映射结果。
6. **时效与非有限范围拒绝**：超过 `MaxAgeSeconds`（默认 `1.5s`）或异常超前时间拒绝为 `Expired`；可见帧中的任何 `NaN` / `Infinity`、非正页码/帧号、`Width <= 0` 或 `Height <= 0`、非法三维边界 `BoundsMax < BoundsMin` 一律拒绝（注：副屏负原点物理坐标 `X < 0` / `Y < 0` 允许通过）。

## 与宿主、坐标映射、ControlEpoch 及姿态层的接线说明

1. **空间映射注入（`IReadingSpaceMapper`）**：由宿主层将已有相机/屏幕-舞台空间映射封装为 `IReadingSpaceMapper.TryMapPhysicalToStage(input, spaceVersion, out projection)` 注入本适配器；当显示器拓扑或相机位置变化时由宿主递增 `SpaceVersion`，旧版本目标会在 `TryResolve` / `TryValidateActive` 时立即作废并重建。
2. **权威状态注入（`IReadingHostStateProvider`）**：由宿主/Bridge 状态接收器实时提供 `IsAuthorized`、`IsWindowFocused`、`ActiveDocId`、`ActiveRevision`、`CurrentControlEpoch`（遵循 Bridge 唯一权威与 `BodyControl` 跨端代际规则）以及单调时钟 `NowSeconds`。
3. **与表现层（`RD11` / `M0GazeTurnView` / `FuXuanLookAtController`）衔接**：表现层仅在每帧调用 `TryValidateActive(out target, out _)` 读取 `GazePoint` 与 `Occlusion` 约束来生成可撤销的注视/意图提案，再统一经由既有身体控制与 `BodyPoseCommit` 提交；用户停讲/切书/撤权/失焦时调用 `Clear(...)`，注意表现层不得缓存或持久化任何桌面图像像素。

## 独立编译自测

本目录不依赖 Unity 私有场景即可通过独立 `.NET` C# 编译器验证语法与全部边界测试；完整 Unity 工程编译及 EditMode 请在隔离的完整主仓分支执行。
