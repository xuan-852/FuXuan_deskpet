# SC01 · StarMaking（三维星光临场构筑运行时）

由本地 `Ollama qwen3:8b` 根据任意问题及前态结构生成声明式空间场景（`fx.starmaking.v1`），交由本目录纯通用三维原语渲染与演化，不依赖题型菜单或固定动画剧本。

## 文件清单

- `StarMakingContracts.cs`：通用空间/形体/材质/关系契约、`StarStagePlacement` 与零外部依赖严格校验器 `StarSceneValidator.TryParseAndValidate(...)`。
- `StarMakingStageController.cs`：三维星图构筑、追问增量变形（`keep` / `morph` / `add` / `remove`）、阶段推演以及 `ControlEpoch` 抢占平滑消散控制器。
- `StarMakingProceduralMeshes.cs`：8 种通用几何体程序化网格构建（`core-star` / `orb` / `polyhedron` / `prism` / `ring` / `disc` / `lattice` / `arch`）。
- `StarMakingRenderer.cs`：挂载在 `FuXuan3DDefaults.ModelLayer = 30` 的运行时渲染视图，复用 `FuXuan/AnimeToon`、`FuXuan/AnimeToonTransparent` 与 `Sprites/Default`。

## 已验证的隔离入口

在 Windows 研发构建中，`scripts/test/reading/star-view.cjs` 通过 `FX_STARMAKING=1` 和隔离评审目录接通 `Model3DRenderer.StarView.cs`。该入口使用 `compact.cjs` 受限参数和增量修改，在原图上核对版本、时间及控制权。实际展示位置相对脚下为 (1.14, 1.02, −0.38)，半尺寸为 (0.92, 0.85, 0.48)。下方为库的默认值。独立网页预览使用 `node code/desktop_unity/reading/starmaking/server.cjs`，仅本机回环地址，与 Unity 实机分开。复现范围及局限见 `docs/decisions/2026-12-22-reading-workspace.md` 的 SC01。

## Unity 舞台坐标与接线说明

- **舞台坐标系（与 `Model3DRenderer.cs` 一致）**：
  - 基准原点：`isolatedWorldOrigin`（默认 `(0, -200, 0)`）；
  - 叠加相机 `_overlayCamera` 位于 `-Z` 朝 `+Z` 观测，故 **负 `Z` 为更靠近观众的前景层**；
  - 默认展示包围盒（`StarStagePlacement.Default`）：
    - `AnchorOffsetFromFeet = (0.0f, 1.08f, -0.34f)`
    - `HalfExtentsMeters = (0.36f, 0.26f, 0.18f)`（对应角色胸前净空 `z ∈ [-0.52m, -0.16m]`，`x ∈ [-0.36m, +0.36m]`，`y ∈ [0.82m, 1.34m]`）。
- **接线方式（`Model3DRenderer` 侧）**：
  1. 持有 `StarMakingStageController` 与 `StarMakingRenderer(FuXuan3DDefaults.ModelLayer)`；
  2. 收到本地服务返回的新场景 JSON 字符串时调用 `controller.TryApplyJson(json, currentControlEpoch, Time.timeAsDouble, out code, out msg)`；
  3. 触发停讲、失焦或 `ControlEpoch` 抢占时调用 `controller.CancelOrPreempt(newEpoch)`；
  4. 每帧调用 `controller.Step(Time.deltaTime, currentControlEpoch, Time.timeAsDouble)`，再调用 `renderer.Render(controller, isolatedWorldOrigin, _overlayCamera.transform.forward)`；
  5. 可调用 `controller.TryGetCharacterFocusHint(out offset, out gestureHint, out strength)` 获取当前星图焦点在舞台上的三维位置与构筑姿态提示，喂给既有视线/柔顺举手协同通道（严禁直写骨骼或绕过 `BodyPoseCommit`）。
