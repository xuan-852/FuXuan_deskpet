# Live2D 渲染管道 — 渲染、参数映射与硬编码迁移

> **文档作用**: 本模块文档描述桌宠「渲染引擎（3D 赛璐璐默认 + Live2D 热切换/回退）」子系统的**代码真相**——包括 3D 官方符玄 Blender 导出/Humanoid 装配/暖调赛璐璐材质/2x 超采样锐化/程序化落地步态/SpringBone 管线，以及 Live2D 模型加载双保险、80+ 参数映射、Perlin 噪声微动、天气↔表情联动与 `Live2DRenderer.cs` 迁移清单（P0-P4 分级）。改渲染/表情/动作参数相关代码前必读。
> **基本架构**: `HybridRenderer` 默认优先启用 `Model3DRenderer`（官方 `.pmx` 经 Blender 规范导出 `FuXuan_Official.fbx`，Unity Humanoid + `FuXuan/AnimeToon` 暖调赛璐璐 Shader + `FuXuan/AnimeOverlayResolve` 2x 锐化下采样 + `FuXuanProceduralMotion` / `FuXuanExpressionController` / `FuXuanSpringBone`，Layer 30 局部 RT + `NativeLive2DOverlay`），3D 资产缺失时自动回退或按 `1`/`2` 热切到 `Live2DRenderer` → Cubism SDK 5-r.4。Live2D 编辑器优先读取 `Assets/Live2D/Models/Fuxuan/符玄.prefab`，构建运行时从 `StreamingAssets/Live2D/Fuxuan/符玄.model3.json` 读取，`Resources.Load("Fuxuan")` 仅作回退；`Live2DRenderer.LateUpdate`（801）晚于 CubismPhysicsController（800）。
> **开发历史迭代**: N38（2026-08-02）完成 Live2D 硬编码动作迁移清单；2026-08-29 复核 `Live2DRenderer.cs` 仍有约 427 处参数写入匹配；2026-11-27 全面接通并打磨 **3D 赛璐璐二次元（3D-to-2D Anime）符玄主线**（Blender 4.2 + `mmd_tools` 导出、`FuXuan/AnimeToon` 紫霞暖金虹膜+樱粉天使环 Shader、`FuXuan/AnimeOverlayResolve` 超采样解析、Layer 30 分层透明输出、`SPI_GETWORKAREA` 完整双鞋贴底站立与 `*D` 骨骼行走、5.5 头身桌面比例与自然待机表情、68 有效面部 BlendShape 表情与自动眨眼、`FuXuanSpringBone` XPBD 物理，保留 Live2D 热切换回退）。
> **编写注意事项**: ①Live2D `LateUpdate`（801）必须晚于 Cubism Physics（800），3D `FuXuanSpringBone`（20）必须晚于 `FuXuanProceduralMotion`（默认顺序）；②P0 安全网（Param132-71 眼睛保护等）每帧强制清零，**永远不应迁移**；③官方 3D 原始 `.pmx`/`.fbx`/贴图/Prefab 已列入 `.gitignore`，仅限本地非商用、严禁入库；④`HybridRenderer` 默认 `prefer3D=true`，3D 就绪时接管 `NativeLive2DOverlay` 并关闭 Live2D 叠加，3D 缺失或按 `1` 切回 Live2D；⑤长链骨骼（`馬尾_`/`袖飄帶_`等）按链深收紧单节角度上限，碰撞余量在首帧降臂后校准。

---

## 一、文档作用

- **服务对象**: 开发者 + AI 编码代理。任何涉及 Live2D 参数写入、表情/动作播放、空闲微动、模型加载、天气联动的改动。
- **回答的问题**:
  - Live2D 模型怎么加载？参数怎么映射？
  - 每帧参数写入顺序是什么？为什么 LateUpdate 801 > 800？
  - 哪些硬编码参数可以迁到 JSON？哪些永远不能动？
  - 天气/表情/空闲动作怎么联动？
- **关联文档**: `code-truth-architecture.md`（物理与渲染层）｜`modules/action-agent.md`（动作执行端）｜`modules/chat-ui.md`（像素模式并行渲染）。旧版硬编码迁移清单已并入本模块，不再单独维护。

- `Live2DRenderer` 的动作→拖拽接管在 2026-09-22 增加了拖拽接管屏障：动作清理到 DragResponse 准入期间跳过普通动作写入；`ClearStarSpinArmPose()` 统一清理星辉硬编码 `arm_right_*` 语义参数及 Param94/97/93/118/99/31-33、手部图层参数，并覆盖剑指/手指参数 Param92、Param102/103/105-107、Param110-115；拖拽期间先清理旧动作再写入 DragResponse 并同步 `CubismParameterStore`，落地恢复也会清理。全新隔离 Player 参数回归已确认星辉抬手基线（Param94=10、Param97=4、Param99=-8、Param31-33=1、手部图层为星辉值）在 DragResponse 快照中不再出现，Param92 和手指残留为 0，落地后相关参数归零；该证据使用 `@@sim:*`，不等同真实 OS 鼠标动作中断。
- 2026-09-25 P0 恢复边界：活动中的认证动作若失去模型，`Update()` 先进入安全收束；姿态恢复通过 `ParameterCommitBridge.Commit` 检查真实写入，失败参数保留待恢复并将执行标记为 `RecoveryFailed`。随后 `TryRebuildModel` 清理旧模型缓存、叠加 RT/Camera 和残留租约，重新加载固定符玄模型并尝试恢复待还原参数。Renderer 禁用再启用会恢复对话事件订阅。隔离 Player 的模型销毁、自动重建、`@@sim:body-model-ready` 查询和新认证动作再次完成已通过；真实显卡故障及任意模型热切换未验证。

## 二、基本架构

### 2.1 渲染链路

```
HybridRenderer (prefer3D=true)
  ├─ 3D 主线（默认启用，按 2 切入，需 Model3DRenderer 就绪）
  │    → FuXuan_Official Prefab (Humanoid Avatar, Layer 30)
  │    → FuXuanProceduralMotion (default order) → FuXuanSpringBone (order 20) + FuXuanExpressionController
  │    → 18° 长焦 2x 超采样叠加相机 → FuXuan/AnimeOverlayResolve 锐化缩回 → NativeLive2DOverlay (Player) / OnGUI (Editor)
  └─ Live2D 回退/对比（按 1 切换，或 3D 资源缺失时自动使用，测试命令 @@sim:renderer:live2d）
       → Live2DRenderer (Layer 31) → Cubism SDK 5-r.4 (Physics order 800 → LateUpdate order 801)
```

### 2.1.1 Windows 透明桌面叠加（2026-09-13）

- `WindowOverlay` 让 Unity 主窗口的纯黑背景透出桌面，并保留拖动/点击输入；主相机剔除 Live2D 专用 Layer 31。
- 播放器使用“Layer 31 叠加相机 → 局部 RenderTexture → `NativeLive2DOverlay`”路径。后者以 `UpdateLayeredWindow(ULW_ALPHA)` 输出逐像素 Alpha 窗口，因此不再受 DWM 对 IMGUI RT 回贴和色键的兼容性影响。
- 编辑器仍由 `OnGUI` 回贴局部 RT，供 VisualActionTester 与截图工具使用；Player 不回贴该 RT，避免重复显示。
- 验证入口只在 `.test_mode` 下启用：`@@sim:model-snapshot` 保存叠加 RT，另须以真实桌面截图确认 Native 覆盖层可见且无矩形背景。

### 2.2 模型加载双保险（固定 Fuxuan fixture）

```
Editor: Assets/Live2D/Models/Fuxuan/符玄.prefab
  → AssetDatabase.LoadAssetAtPath<GameObject>
  → 失败时 Resources.Load("Fuxuan") 回退
Player: StreamingAssets/Live2D/Fuxuan/符玄.model3.json
```

这三层路径是当前项目的代码事实，不等于通用 Live2D 目录扫描、运行时换模或热插拔能力。任意新模型需要单独建立合法资源登记、适配器实现、隔离 Probe 证据和人工验收；现有 Fuxuan 参数映射只能作为本地适配案例。

## 2.21 直接交互进入生命注意力链（2026-09-22）

- `DragHandler` 保留 `OnPetClicked`/`OnDragEnded` 兼容 AutoChat，并新增 `OnInteraction` 生命周期事件：点击、成功取得 DragResponse 后的 `drag-start`、正常释放的 `drag-end`、失焦/禁用/销毁/模拟重置的 `drag-abort`；拖拽阶段共享短 correlation id，不记录鼠标轨迹或桌面内容。
- `AttentionReactionAdapter` 订阅原始 DragHandler 事件，调用 `MotionAgent.NotifyInteraction()` 并通过 `Live2DRenderer.PublishDirectInteraction()` 写入有界的 `EmbodiedEvent`、`LifeTimeline` 和 `LifeState.DirectInteraction`。适配层不写 Cubism 参数、不创建新动作、不改变全局单租约。
- DirectInteraction 使用有限 TTL 与关联阶段去重；点击和拖拽边沿进入 AttentionTarget=`pet`，事件过期后由 `LifeStateStore` 回落。该实现已通过 `build.ps1 -Quick` 与 `build.ps1 -RunTests`（EditMode failed=0）；隔离 Player 的 click/drag/abort 证据仍待补充，不能将本轮描述为真实 OS 鼠标专项验收。

### 2.22 身体写入清册角色（2026-09-23）

- `BodyWriterInventory` 的 `Role` 将 `ExternalLeaseWriter` 与内部路径分开：`mouse-gaze` 是 `InternalOnly/LeaseGatedOverlay`，由全局活动 lease 和动作锁门控，不取得独立租约；`desktop-physics` 是 `InputLeaseOnly/DesktopStateLease`，登记桌面物理生命周期，但 PhysicsRoot 在 lease 冲突时仍按既有逻辑推进。
- `renderer-parameter-commit` 是 `InternalOnly/InternalParameterLayer` 的审计边界，表示 Renderer 内部姿态、表情、效果等参数提交经 `ParameterCommitBridge`；它不是一个运行时动作 writer，也不代表已逐项拆分所有内部写入源。
- 这些字段只修正清册语义，不改变参数提交、动作视觉或租约仲裁。

### 2.23 点击视觉叠加与输入租约（2026-09-25）

- `DragHandler.ApplyClick` 的点击事件、暂停、`OnPetClicked` 和 `OnInteraction` 不取得新的输入租约；`AttentionReactionAdapter` 仍只负责注意力/生命状态链，不写 Live2D 参数。
- `Live2DRenderer.ShowClickPose` 是非拥有、低优先级的视觉叠加，复用 `Live2DInputCoordinator.CanApplyLowPriorityOverlay`：协调器已初始化且任意写入者持有全局租约时，不进行点击姿势参数写入，并清除 `_poseLocked`、`_poseLockUntil` 与 `_clickSavedParams`，不在租约释放后重放旧点击。
- `LateUpdate` 在点击锁分支前再次检查同一门控；点击后才取得的租约会取消未提交的点击锁并让当前拥有者继续正常更新，避免点击锁的提前 `return` 跳过动作/行走/物理相关写入。点击视觉仍经 `ParameterCommitBridge` 提交，不新增 click writer 或租约类别。
- 新鲜隔离 Player `scripts/test/click_pose_input_ownership_drive.cjs` 已验证：无租约点击记录点击姿势；生成动作租约期间点击姿势出现 suppression 证据，但 `attentionTarget=pet`、`attentionSource=drag-handler`、`attentionReason=direct-click` 与 timeline 点击事件仍保留；释放生成租约并停止自动行走后新的点击可再次应用。该证据使用临时 `FU_XUAN_DATA` 与 `.test_mode`，不等同真实 OS/DWM 鼠标验收。

### 2.24 项目自有 `acknowledge_nod` 认证动作（2026-09-25）

- 候选文件为 `Assets/Resources/Live2D/CertifiedMotions/acknowledge_nod.json`，固定 2 秒 `ParamAngleY` 曲线 `0→8→0→6→0`；语义边界是两次轻微向下点头后回到基线，不扩展为摇头、歪头、鞠躬、挥手或任意参数动作。
- `Live2DRenderer.PlayCertifiedMotion` 对数据根候选优先读取并校验 SHA-256；数据根缺失时回退同一哈希绑定的内置 `Resources` 文本。候选结构和模型参数仍需通过统一校验，不降级到旧 MotionPlanner 或原始参数写入。
- 认证执行共用 `certified-motion` 输入租约、`EmbodiedRuntimeAdmission`、`BehaviorIntent`、`EmbodiedPoseState` 和统一收束；正常完成、取消与测试超时分别写回 `Completed`、`Cancelled`、`Expired`，并恢复姿态、释放准入和租约。完整证据见 [L3 acknowledge_nod 认证具身技能](../truth/l3-acknowledge-nod-certification.md)。
- 该技能当前 `LlmExposed=false`。隔离 Player 证明的是曲线执行和生命周期真相，不是可见播放器中的自然度、真人/双模型视觉认证，也不等于真实 OS/DWM 输入验收。

这三层路径是当前项目的代码事实，不等于通用 Live2D 目录扫描、运行时换模或热插拔能力。任意新模型需要单独建立合法资源登记、适配器实现、隔离 Probe 证据和人工验收；现有 Fuxuan 参数映射只能作为本地适配案例。

### 2.3 执行顺序（关键）

| Order | 组件 | 职责 |
|-------|------|------|
| 0 | `DesktopPet.Update()` | 物理更新、状态转换、行走相位 |
| 800 | `CubismPhysicsController.LateUpdate()` | 衣服/头发物理模拟 |
| 801 | `Live2DRenderer.LateUpdate()` | 覆盖物理重置参数 + 空闲动画 + 交互反馈 |

> 801 > 800 确保所有参数在 Cubism Physics 运算后写入，避免物理覆盖关键参数。

### 2.4 参数映射（80+ 参数）

| 部位 | 参数 | 数量 |
|------|------|------|
| 头部 | ParamAngleX/Y/Z | 3 |
| 身体 | ParamBodyAngleX/Y/Z | 3 |
| 眼睛 | ParamEyeLOpen/ROpen, Ball, Smile | 6 |
| 眉毛 | ParamBrowRY/LY, RX/LX | 4 |
| 嘴 | ParamMouthForm, OpenY | 2 |
| 手臂 | Param31-37, 92-120 | 36+ |
| 呼吸 | ParamBreath | 1 |

### 2.4.1 独立参数探针窗口（2026-09-16）

- `Assets/Scripts/Live2DProbe/ProbeWindowController.cs` 是与 `DesktopPet`、`Live2DRenderer` 和桌宠场景隔离的采样运行时；它只加载目标 Cubism Prefab，冻结非渲染参数写入者，再逐个写入目标 `CubismParameter`。
- 构建入口为 `build.ps1 -ProbeWindow -OutputDir <隔离目录>`，实际 Player 仅包含自动生成的 `Assets/Live2DProbe/ProbeWindow.unity`、目标 Prefab 与探针控制器，输出 `Live2DProbe.exe`，不会替换或控制正式 `DesktopPet.exe`。
- 运行必须提供隔离的 `FU_XUAN_DATA` 和 `.test_mode`；可用 `FU_XUAN_PROBE_PARAMETER=ParamAngleX` 限定单参。每个参数固定采集三轮 `baseline/min/mid/max/reset`，在数据根写出 `capability-report-probe-window.json` 和 15 张 PNG。
- 本地验收已用新构建产物复跑 `ParamAngleX`：3 轮/15 帧，最小/最大平均像素差为 2.319/2.361，复位差为 0 且 `resetStable=true`；人工查看最小/最大帧确认是头部左右朝向变化。该事实只证明独立采样和复位链路可用，不认证其他参数的语义。
- 默认“冻结”模式会让 `ParamBodyAngleX/Y/Z` 为零差异；设置 `FU_XUAN_PROBE_WRITER_MODE=physics` 时，探针仅额外保留 `CubismPhysicsController`，每个采样点等待 8 帧并调用 SDK `Stabilization()`，仍不启用桌宠行为。该模式已三轮复验三轴均可见且复位稳定；云端视觉复核仍须取得对隔离模型帧外发的单独授权。

### 2.5 Perlin 噪声微动（8 通道）

| 参数 | 通道 | 描述 |
|------|------|------|
| ParamBreath | (t, 0) | 呼吸 |
| ParamBodyAngleX/Y/Z | (t, 1-3) | 身体三轴晃动 |
| ParamAngleX/Y | (t, 4-5) | 头部微动 |
| ParamEyeBallX/Y | (t+offset, 6-7) | 眼球微动 |

### 2.6 天气↔表情联动

| 天气 | 表情 | 参数变化 |
|------|------|---------|
| ☀️ 晴 | 微笑 | MouthForm +0.2 |
| 🌧 雨 | 委屈 | BrowRY/LY +4, MouthForm 微嘟 |
| ⛈ 雷暴 | 警惕 | 同上 + EyeLOpen 微睁 |
| ❄️ 雪 | 好奇 | MouthOpenY +0.4, EyeLOpen +0.2 |
| 🌙 夜晚 | 困倦 | EyeLOpen 垂 +0.07 |

### 2.7 硬编码参数迁移清单（P0-P4 分级，2026-08-29 复核约 427 处匹配；379+ 为 N38 历史基线）

| 等级 | 含义 | 示例 | 处理 |
|------|------|------|------|
| 🔴 **P0 - 安全网** | 每帧强制清零/保护，永远不应迁移 | LateUpdate 中 Param63-71=1f、Param132-71 眼睛保护、poseLock 清零 | **保留** |
| 🟡 **P1 - 简易迁移** | 纯线性淡入淡出，可直接 JSON | UpdateIdleTilt、UpdateIdleSmile、歪头/微笑/挑眉/爱心/困惑、SetSwordFinger/SetHandPose/SetHandLayer | 阶段 2 |
| 🟠 **P2 - 中等迁移** | 含多段/条件判断，需封装扩展 | UpdateStretch（20 参数梯形）、UpdateCry（4Hz 抽泣）、UpdateBlush（3Hz 脉冲） | 阶段 3 |
| 🔵 **P3 - 复杂迁移** | 含物理(Spring/Perlin)/阶段状态机 | UpdateMagicCircle（~80+ 次/帧，3 Act）、UpdateStarSpin（5 阶段） | 阶段 4（或永久保留） |
| ⚪ **P4 - 保留硬编码** | 性能敏感/引擎耦合/永不移 | UpdateWalkAnimation、UpdateBlink、眼球 Perlin+鼠标覆盖 | 保留 |

**已迁移**（N38）：7 个 legacy 方法（~270 行）已删除，由 JSON + IdleActionScheduler 替代；**硬编码保留**：UpdateStarSpin（动作4 星辉）+ UpdateMagicCircle（动作7 法阵）。

### 2.8 空闲动作驱动

9 种 JSON 配置（7 参数化 + 2 硬编码特效），含权重/冷却/天气时段调制：夜晚微笑×0.3 / 雨哭×1.8 / 雪微笑×1.5。7 种普通动作的目标键已统一为 `Live2DParameterMapper` 语义名，运行时通过缓存的 `CubismParameter` 写入；调度器使用 Newtonsoft.Json 解析字典目标，并复用逐帧目标缓冲。旧 `ParamXX` 键仍由渲染器保留兼容回退。特效涉及参数：星星（Param451/541/1071/1081）、紫环 9 个、黑幕 2、白圈 5、镜头 3、头发速度 16、饰品速度 3、衣服速度 6。

### 2.9 行走与动作互斥（2026-08-20）

空闲动作和行走属于同一套 Live2D 姿态写入通道，不能在同一帧叠加：

- 自动空闲动作只有在 `isWalking == false` 时才允许启动；`isWalking` 要求宠物落地、有水平速度、未暂停且没有强制/AI 控制锁。
- 行走恢复时，`LateUpdate` 会先中断自动动作并调用 `ResetIdleAction(true)`，再写入行走姿态，避免上一动作的头部、身体或手臂参数残留。
- 右键/测试触发的旧动作（包括 #4 星辉、#7 法阵）使用 `_actionLocked`，并暂停 `DesktopPet` 的物理移动；动作结束时只恢复由该动作引入的暂停状态。
- #4 `UpdateStarSpin()` 仍是五阶段硬编码动作；#7 `UpdateMagicCircle()` 仍是五阶段 Spring/Perlin 复杂动作。二者均不应被行走姿态覆盖。
- 2026-09-11 可见播放器复核后，行走的节奏与身体参数维持用户确认的原始值：24px/s、单次移动 2–4 秒、停留 6–15 秒、5rad/s 步频与 4px 重心起伏。只保留测试模式的强制走路入口用于验收；不虚构模型不存在的腿部参数，也不改动上述动作互斥与停止收敛链路。

测试模式下可用以下 inbox 命令复核旧动作和渲染快照（必须先创建隔离目录中的 `.test_mode`）：

| 命令 | 作用 |
|------|------|
| `@@idle:1` … `@@idle:9` | 触发对应旧空闲动作；4、7 走硬编码实现，其余走 JSON 调度器 |
| `@@shot:<name>` | 保存当前 Live2D 模型快照到 `{FU_XUAN_DATA}/action_captures/<name>.png` |
| `@@sim:idle-actions:off` | **仅测试模式**暂停并复位已启动的空闲动作，供单一动作时序取证 |
| `@@sim:model-measurement-snapshot` | **仅测试模式**保存未裁切的模型 RT；用于时序测量，不能替代给视觉模型看的裁切快照 |

### 2.10 停止过渡与物理输入稳定（2026-08-26）

- `Live2DRenderer.Update()` 在停止且无边缘反弹时，于 `CubismPhysics(order 800)` 前把身体、头部、呼吸和左臂物理输入固定为 0；`LateUpdate()` 只负责最终渲染姿态，避免物理输入在两个生命周期阶段之间来回跳变。
- 走路停止后的 `IDLE_BLEND_DURATION` 淡出期间禁止启动新的自动空闲动作，等走路手脚参数完全淡出后再开始空闲动作，避免走路参数与 JSON 动作同帧抢写。
- 屏幕左右边缘反弹的身体/头部姿态由 `Update()` 在物理步进前统一写入；`LateUpdate()` 只保留眼睛和嘴的视觉覆盖，避免贴边时衣服物理在走路体态与反弹体态之间交替取值。
- 这些保护共同覆盖“移动后停止”和“贴边反弹”两条衣服物理路径；停止时不再使用 LateUpdate 之后的 SmoothDamp 二次写入。

### 2.12 唤醒窗口恢复（2026-08-26）

- 连续异常启动状态只作为 DWM 恢复时序的保护信号，不再直接跳过透明层重建。
- `WindowOverlay.OnApplicationPause(false)` 与 `OnResumeFromSleep()` 在安全模式下仍进入 `RebuildAfterDelay()`；这样睡眠或显卡驱动恢复后，即使分层窗口暂时变成 alpha=0，也会重新应用 DWM、置顶和显示样式。
- `DesktopPet` 在稳定运行 60 秒后清除连续异常计数和安全模式标记；`.test_mode` 完全跳过生产 `PlayerPrefs` 看门狗状态。

### 2.11 物理网格刷新与帧率（2026-08-26）

- `符玄.physics3.json` 的物理步进频率为 60 FPS，桌宠后台 High/Normal/Low 档的主循环目标现在为 60/45/30 FPS；这三个目标会随性能监控档位调整，不代表每档都能保证实际帧率。
- `Live2DRenderer.LateUpdate()` 在 Cubism Physics（800）之后执行；普通路径按隔帧节奏调用 `ForceUpdateNow()`。该调用会强制 Cubism Core 重算当前参数对应的网格，不会重新派发 `CubismPhysicsController`；隔帧的目的是限制额外 Core 重算的主线程开销。法阵（#7）保留其专用最终提交路径。
- 该隔帧策略是对“走路正常、停止抖动”回归的保守修复；待团结引擎许可证恢复后，需要在可见播放器中重新确认衣服后摆的流畅度，再决定是否拆分网格刷新与物理刷新。
- 2026-08-24 修复硬编码动作的手部穿模：`SetHandLayer()` 的 Param95/98/100/108/116/117/119/120 统一采用 `Live2DMotionTemplates` 的图层权重，不再使用偏低的旧值，避免抬臂时手/袖被衣服网格压到后方。

2026-08-24 在可见真实播放器中重新抓取并检查 #4/#7 的中段与结束截图；隐藏窗口截图会得到黑色 RT，因此视觉回归必须使用可见播放器。完整构建与运行时冒烟通过。

### 2.13 叠加渲染职责拆分（2026-08-26）

- `Live2DRenderer.OverlayRendering.cs` 统一承载模型置顶的 Layer 排除、叠加相机、RenderTexture 重建、OnGUI 绘制、资源释放和性能档位回调；`Live2DRenderer.cs` 保留模型加载、参数、动作和交互逻辑。
- 本次是 partial 文件边界整理，不改变 Layer 31、透明 RT、相机同步或 `rtResolutionScale` 的运行时行为；快速构建、完整构建和隔离运行时冒烟均已通过。
- 后续若调整 RT 格式、透明合成或性能档位，只需优先检查该 partial 与 `PerformanceMonitor` 的契约，并补可见播放器回归；不要把渲染资源释放重新散落回模型动作逻辑。

### 2.14 角色局部 RT 与高刷新率（2026-08-29）

- 正式构建中，模型叠加相机根据所有 Live2D `Renderer.bounds` 合并后的屏幕包围盒取景，额外保留 64px 边距；局部 RT 最小为 320×480，尺寸按 32px 量化，避免动画轻微变化导致每帧重建纹理。
- 原生透明窗口仍保持主屏大小，`OnGUI` 只把局部 RT 绘制到角色对应的屏幕矩形；这样保留现有拖拽、点击穿透和面板坐标链路，同时减少 Live2D RT 的像素填充。
- 主相机为非正交投影时自动回退全屏 RT；局部取景只对当前正交相机路径生效。
- 性能档位目标帧率调整为 High/Normal/Low = 60/45/30。代码构建和隔离冒烟已通过，但实际 GPU 占用、真实帧率和视觉裁切仍需在可见播放器中测量，不能仅以冒烟通过宣称性能收益。

### 2.15 AI 调试输入与拖动挣扎修复（2026-08-29）

- `RightPanel.CheckTestInbox()` 将 `@@sim:`（兼容别名 `@@input:`）交给 `RuntimeInputSimulator`；命令只在 `.test_mode` 下生效，不调用 OS 鼠标 API。命令本身不直接发起 LLM 请求，但点击/拖动会复用真实事件回调，可能触发 AutoChat；测试模式阻止生产持久化与云端调用。
- `@@sim:status` 输出位置/尺寸/拖动候选/拖动状态/速度/暂停状态；`@@sim:walk:left|right|stop` 可在测试模式强制启动或停止地面任务，用于对照步态和位移；`@@sim:click:x,y`、`@@sim:click:center` 复用真实点击姿势和事件回调；`@@sim:drag:x1,y1->x2,y2[,steps]` 与 `@@sim:drag:offset:dx,dy[,steps]` 按帧推进拖动，默认 12 步；`@@sim:reset`/`@@sim:release` 中止并清理模拟输入。
- `@@sim:screenshot[:name]` 在测试模式下调用 Unity `ScreenCapture` 保存当前渲染帧到 `DataRoot/test_screenshots/`。拖拽方向回归必须至少执行右拖截图、左拖截图，并在角色已镜像后重复一次，不能只看参数符号或编译结果。
- `DragHandler` 在按下后保持透明层接收输入，避免鼠标离开动态宠物矩形后丢失 MouseDrag/MouseUp；位置改为浮点累积后取整，并限制在屏幕内。窗口失焦会中止拖动，避免卡在 `isDragging`。
- `Live2DRenderer` 的挣扎速度每帧只采样一次，即使 `OnPetUpdate` 和 `LateUpdate` 都覆盖姿态也不会把速度重复衰减；速度平滑和左臂幅度已修正为可见、可跟手的范围。
- `DragHandler` 通过 `IPetRenderer.OnDragPointer` 把屏幕指针位置与位移传给 Live2D；`Live2DRenderer.Update()` 在 CubismPhysics 前用目标速度 + 加速度限幅写入真实物理输入 `ParamAngleX/Y/Z`、`ParamBodyAngleX/Y/Z`，停手后输入逐步衰减。拖拽相对角色中心的位置还会提供抓取点偏置，物理输出再驱动头发、衣服和手臂，形成方向相关的滞后/回弹。
- 2026-08-29 追加拖拽响应降幅：降低鼠标位移到物理输入、衣物/头发直接输出和整体视觉滞后的增益；手臂、腿部和身体挣扎改为随拖拽强度渐进，避免轻微拖动时大幅甩动，同时保留快速拖动的挣扎反馈。Quick/完整构建通过，并用 Unity 截图闭环完成左右拖动及镜像后方向回归；GPU/帧率和裁切仍待专项测量。

测试模式下可用 PowerShell 写入隔离 `inbox.txt`：

```powershell
Set-Content "$env:TEMP\fuxuan_smoke_test\inbox.txt" '@@sim:status'
Set-Content "$env:TEMP\fuxuan_smoke_test\inbox.txt" '@@sim:drag:offset:120,20,12'
```

### 2.16 参数写入缓存与物理刷新观测（2026-08-29）

- `Live2DRenderer` 在固定 Fuxuan fixture 加载完成后建立 `参数 ID → CubismParameter` 缓存；运行时的 `SetParameter()`、调试偏移和参数范围查询均复用缓存，避免高频路径反复调用 `Parameters.FindById()`。当前没有通用模型注册表、任意 `.model3.json` 导入或运行时热插拔换模。
- `Live2DParameterMapper` 现在也在映射加载或换模型时建立 `参数 ID → CubismParameter` 缓存；语义化动作的 `Set()`/`Get()` 复用该缓存，不再每帧重复 `FindById()`。换模型仍通过 `RefreshRanges()` 重建缓存，保持缺失参数和范围校验行为不变。
- 所有 `ForceUpdateNow()` 入口统一经过 `ForceUpdateModelNow()`，保留原有调用条件和物理顺序，只增加本帧、上一帧、最近一秒和历史单帧峰值计数，供后续可见播放器性能观测使用。
- 本轮不改变参数值、拖拽方向、物理频率或局部 RT 裁切策略；参数缓存与统计完成代码级和运行时链路验证，实际 CPU/GPU 收益仍需专项 Profiling 对照。
- `build.ps1 -Quick`、完整构建和隔离 `runtime_smoke.cjs --verbose` 已通过；EditMode XML 仍沿用项目现有的新鲜度规则单独判断。

### 2.17 局部 RT 取景单次更新（2026-08-29）

- `UpdateOverlayFraming()` 会遍历模型 Renderer 包围盒、计算局部 RT 尺寸并同步叠加相机；普通帧现在只在 `LateUpdate()` 的最终姿态完成后执行一次，不再在 `Update()` 阶段重复计算。
- 拖拽和点击姿态锁定会提前从 `LateUpdate()` 返回，因此这两条路径在 `ForceUpdateModelNow()` 后显式补做一次取景更新，保证局部 RT 跟随最终模型姿态。
- `OnGUI()` 只保留首次无效矩形时的兜底更新和 RT 绘制，不把包围盒计算绑定到 IMGUI 绘制事件；本轮 Quick、完整构建和隔离运行时冒烟通过，实际 CPU/GPU 收益仍待可见播放器 Profiling。

### 2.18 走路停止时的物理收敛（2026-08-30）

- 走路刚停止的 `IDLE_BLEND_DURATION` 期间，`LateUpdate()` 不再额外调用普通路径的 `ForceUpdateModelNow()`；此时 `Update()` 已在 Cubism Physics（800）前把停止输入归零，避免在姿态交接期间增加无效的 Core 网格重算。
- 该保护只覆盖“停止收敛”窗口，正常行走、稳定空闲，以及星辉（#4）/法阵（#7）专用刷新路径不变；`Live2DRenderer` 仍保持 801 晚于 Cubism Physics 800。
- 本轮 Quick、完整构建和隔离运行时冒烟均通过；停走瞬间的头部稳定性仍需在可见播放器中人工确认，不能仅以自动化冒烟替代视觉验收。

### 2.19 动作参数单写入者与同帧刷新审查（2026-09-06）

- 参数写入按阶段划分：`Update()` 仅写供 Physics(800) 读取的拖拽/边缘反弹输入；`LateUpdate()` 在 Physics 后写最终视觉姿态。拖拽的这两段写入是输入与输出的分层，`OnPetUpdate()` 在拖拽时提前返回，且速度一帧只采样一次，不属于同一参数的并发覆盖。
- `ActionPresetPlayer.StopWithFade()` 现在直接停止原播放协程。旧实现会把协程句柄换成一个不写参数的“淡出”协程，导致旧关键帧协程继续运行，随后与新预设或 AI 动作在同一帧争写参数。
- `GenerateMotionTool` 在启动 `MotionGenerator` 前拒绝已有旧式动作、预设动作或 AI 参数动作的请求，并立即停止表情；`PlayAction()` 与 `ForceIdleAction()` 也会立即停止表情，`PlayExpression()` 在动作/AI 控制锁生效时拒绝请求。这样预设、旧式动作、AI 关键帧与表情不会并行控制同一模型参数。
- 普通动作的最终 `ForceUpdateModelNow()` 延后到本帧后处理参数全部写完后统一提交，消除了左臂物理拦截与基础路径在偶数帧重复强制 Cubism Core 更新的问题。法阵的 `MaterialPropertyBlock` 刷新从每帧两遍 Drawable 遍历收束为最终阶段的一遍。
- 动作结束后，头发/衣摆的小幅 Bounds 波动曾使局部 RT 在相邻的 32px 量化尺寸之间反复重建（实测 `320×480 ↔ 320×512`），透明窗口会短暂闪黑，表现为头发闪烁。局部取景现在对一个量化单位的尺寸差保留现有 RT；只有至少 64px 的真实扩张才重建，64px 裁切边距覆盖该波动。
- `ForceUpdateCountThisFrame`、`ForceUpdateCountLastFrame`、`ForceUpdateCountLastSecond` 和 `ForceUpdateMaxPerFrame` 保留为可见播放器 Profiling 的观测口。2026-09-06 已通过 `build.ps1 -Quick` 和隔离 EditMode 测试（failed=0）；仍需在可见播放器中连续触发预设切换、`@@idle:7` 与 AI 动作，结合 Profiler 验收帧时间和视觉连贯性。

### 2.20 外部动作输入单租约（2026-09-16）

- `Assets/Scripts/Embodied/Live2DInputCoordinator.cs` 为表情、旧预设动作与 AI 生成动作分配递增的 `Live2DInputLease`；当前采用安全优先的全局单租约，活动租约未释放时第二个外部输入必定拒绝。
- `Live2DRenderer.StopAllActionsAndExpressions()` 是 Renderer 层的统一停止网关：停止表情时同步处理 expression lease、generation、延迟释放与模型刷新；停止旧动作时同步处理 action lease、移动锁和恢复。`StopActionTool`、生成动作前置收束、自检路径和测试命令经由该网关；生成动作租约仍由其调用方拥有和释放。`PlayAction()` 先申请旧动作租约，申请失败不会停止当前表情。
- `Live2DRenderer.PlayExpression()`、`PlayAction()`、`GenerateMotionTool`、`MotionAgent` 的自主/组合/表情动作以及 `VisionMotionVerifier` 已接入该协调器。`GenerateMotionTool` 先申请 `GeneratedMotion` 租约，再通过 Renderer 网关以零淡出收束表情；申请被拒绝时保留当前表情及其租约。成功取得生成动作租约后的 Renderer 交接、AI 锁和多帧播放均位于同一 `try/finally` 释放边界；动作正常完成、超时以及 Renderer 销毁会释放租约。非当前 `requestId` 不能释放活动租约。该次隔离 Player 证据覆盖语义接管与恢复顺序，不等同于生成动作语义或自然度认证。
- 本轮已将行走输入的生命周期接入 `Live2DInputCoordinator`：`walk-pose` 是 `InputLeaseOnly`，步行租约在停止淡出期间保持，淡出完成后释放；同一渲染帧内由 `Update` 完成一次 walking admission，`LateUpdate` 与 `UpdateIdleAnimation` 只复用该结果，避免全局租约被重复申请导致“DesktopPet 在走但 Live2D 姿态冻结”；被其他输入阻塞时记录 `WalkingBlockedByInput` 与活动种类/requestId，并在后续帧重试。拖拽开始、AI 接管、SafeRecovery 和外部输入清理会主动释放。`UpdateWalkAnimation` 与 `ApplyWalkBodyPose` 仍是渲染器内部硬编码姿态写入，最终参数提交经 `ParameterCommitBridge`，不等同于完成资源级仲裁或统一身体动作所有者。
- `desktop-physics` 已通过同一桌面对象上的 `Live2DInputCoordinatorHost` 接入全局单租约：`DesktopPet` 在 pause/drag/action-lock gate 后尝试取得 `desktop-physics`，物理步进完成后释放；walking 或其他输入持有租约时，PhysicsRoot 仍执行原有 `StepPet()`，因此不会因 Live2D 渲染器状态阻塞桌面物理。新鲜隔离 Player 已观察到 `Rejected DesktopPhysics/physics-update: active=Walking/walking-state#109` 后仍持续 `DesktopState ... mode=Walking ... velocity=(1,0)`，并验证 `Idle → Walking → Paused → Idle`、暂停期间快照版本冻结和 test-exit 安全恢复。该边界不暴露 raw `Param*`，不引入资源级并行或抢占。
- `drag-response` 已登记为 `InputLeaseOnly`，由 `DragHandler` 负责 pointer capture、位置/速度/抛掷和租约持有；当 `walk-pose` 仍持有全局租约时，拖拽阈值通过 `Live2DRenderer` 与 `Live2DInputCoordinator` 的窄化原子 handoff 将 walking 替换为 drag-response。渲染器自有 idle/legacy/certified/test action 在阈值触发后先取消、恢复姿态并清除 action/movement lock，再取得 DragResponse；落地回调幂等清理，不恢复被打断动作。明确的用户暂停仍是输入屏障，动作-owned pause 可被拖拽接管。生成动作若不归 Renderer 控制，仍拒绝盲目替换。正常释放、失焦、禁用、销毁和退出均经幂等恢复；隔离 Player 已验证 walking → drag → throw → land → walking，真实 OS 鼠标、Renderer 重建和完整外部生成动作 handoff 仍未独立验收。
- `build.ps1 -Quick`：通过，`[OK] Build succeeded!`。
- `build.ps1 -RunTests`：本轮完整 EditMode 结果为 `failed=0`；Everything 集成测试在缺少 `es.exe`/IPC 时明确跳过，安全回退测试仍通过。

- 为 `AC-INPUT-04` 增加了只在 `.test_mode` 下可用的语义测试命令：`@@sim:lease:generated:begin|release` 只取得/释放 `GeneratedMotion` 租约，`@@sim:legacy:stretch` 只请求既有 `PlayAction("stretch")`；它们不接受参数 ID 或数值。2026-09-19 新鲜隔离 Player 同时验证：生成动作租约活动时表情和旧动作均被拒绝；表情活动时旧动作被拒绝且不会停止表情；停止表情后旧动作可取得租约；旧动作活动时生成动作被拒绝并在完成后释放。该证据只验证全局单租约互斥与收束，不认证任何动作语义或自然度。
- `@@test:quit` 在测试模式下会先调用 `Live2DRenderer.PrepareForTestExit()`：它通过 `SafeRecoverExternalActions("before-test-exit")` 收束 Param94、Wave、Torso 候选、认证动作及旧动作状态，再停止表情并以 `ReleaseAll("test-exit-fallback")` 处理未知活动租约，最后才走既有托盘退出回调；非测试模式调用会被拒绝。2026-09-19 隔离复核已分别验证 Param94、Wave、Torso 候选和完整性校验通过的 `external_Hiyori_Hiyori_m06` 认证动作在活动期间退出：认证路径同时记录姿态恢复、运行时准入取消、认证清理和 `recovered: test-exit`。此项只提供测试退出的确定性收束证据；`OnDisable`、`OnApplicationQuit`、`OnDestroy` 已在代码中复用同一网关，但其 Unity 回调顺序、Windows 关机/注销和 Renderer 重建仍未独立运行时验收。
- 新鲜隔离 Player `Build/action-handoff-20260921-$(Get-Date -Format yyyyMMdd-HHmmss)/DesktopPet.exe` 完成认证动作与 walking 的双向 handoff：`certified_motion_handoff_drive.cjs` 先确认 walking 中稳定静止门禁拒绝且未启动动作，再停止 walking，确认同一实例取得 `certified-motion` 准入并自然完成，出现姿态恢复、准入释放和 cleanup。`certified_motion_exit_cleanup_drive.cjs` 另行确认动作中 `@@test:quit` 的姿态恢复、准入取消、租约释放与 `recovered: test-exit`。

### 2.21 参数提交桥接（2026-09-16）

- `ParameterCommitBridge` 持有 `参数 ID → CubismParameter` 的解析边界；`Live2DRenderer.SetParameter()`、调试偏移以及 `Live2DParameterMapper.Set()` 的运行时写入均经由其 `Commit()` 赋值。Mapper 仍负责语义解析与范围钳制，桥接层不承载动作策略。
- 独立探针和 `Assets/Scripts/Editor/` 标定工具仍直接写入模型参数，这是隔离诊断协议的一部分，不会链接入桌宠 Player 运行时；它们不得作为产品动作入口使用。
- 2026-09-16 `build.ps1 -Quick` 通过。动作原语尚未开放：能力目录条目仍为 `not-certified`，下一步是骨架候选组合验证，而不是把参数名交给 LLM。

### 2.22 骨架组合本地验证（2026-09-16）

- 独立 `Live2DProbe.exe` 新增 `FU_XUAN_PROBE_COMBINATIONS=skeleton` 模式；它固定检测 7 组证据：躯干+头部三轴、左右手臂，以及躯干+单臂。每组保存成员单项、组合最小/最大、复位帧，重复三轮。
- 本次在隔离目录完成 204 帧：7 组的复位差均为 `0`、`resetStable=true`；组合可见差为 0.722–7.176。人工抽查显示 Z 组合有可见的侧向头发/朝向变化，右臂候选组有可见抬臂。
- 这些仅构成组合视觉复核候选；没有自然度、方向稳定性与独立视觉认证前，任何组不得成为 `Certified` 或 LLM 可调用动作。
- DeepSeek 组合复核（2026-09-16，约 12.5k tokens）对 7 组均返回“可见、自然、复位一致、高置信”。头/躯干三轴组显示稳定的左右倾斜、俯仰与侧向摆动；两组手臂及躯干+单臂组则均被识别为双臂变化，尚无法可靠归因到单侧或确认躯干贡献。因此它们保持 `Supporting` 候选而非 `Certified`；下一轮必须用已有单成员帧完成归因复核。
- 成员归因复核（2026-09-16，约 21.6k tokens）已使用同一隔离证据包完成：`ParamAngleX` 为头部左右朝向候选，`ParamAngleY` 为头部俯仰候选，均为可见变化、复位一致、高置信；`ParamAngleZ` 的主影响是头发/配饰侧摆，头部仅为次级影响，不能提前命名为独立的头部横滚。DeepSeek 当时把 `Param31` 误判为双臂收拢/展开，后续全量帧差分、独立复验及交叉组合已将其更正为画面左侧单臂姿态候选；`Param34`、`Param36` 仍仅为双臂下垂/平举候选。`ParamBodyAngleX/Y/Z`、`Param32/33/37` 在冻结画面中无可见变化，其中 BodyAngle 三项仅保留为“待物理模式复验”的条件输入，不能判为无效或动作原语。
- 上述所有结果保持 `Supporting`：证据来自单一 DeepSeek 视觉裁判，且尚无资源归属与第二模型交叉验证。下一阶段是从全参数目录筛选单臂候选做隔离本地发现，先证明左右独立性，再决定是否申请第二轮云端复核；不得把这些参数 ID 暴露给 LLM 或写入 `fuxuan_map.json`。
- 单臂发现第一轮已在新的隔离目录重跑 `Param94`、`Param97`、`Param100`、`Param68`（各三轮、均复位稳定）。`Param94` 的峰值像素差为 `2.46979`，直接图像复核确认仅模型画面右侧手臂抬起，保留为单臂视觉复核候选；`Param97` 仅 `0.361097`，`Param100`/`Param68` 分别为 `0.039680`/`0.001096`，本轮均不具备足够的本地可见证据。该结果仍不等同于模型左右语义、资源归属或正式动作认证。
- 对 `Param94` 的 GLM 第二裁判复核已在用户授权后发起，但接口返回 `429`，未产生可用视觉结论。该失败必须保留为“第二模型暂不可用”，不得把 DeepSeek 结果重复计算为双模型通过，也不得据此降低认证门槛；待服务恢复后可复用相同帧哈希缓存协议重试。
- 经用户授权，GLM 不可用时由 Codex 以可见帧作替代审查：已逐帧核对 `Param94` 第一轮的 baseline/min/max/reset。max 仅使模型画面右侧的一只手臂由下垂抬起；min 与基线近似一致，reset 回到基线，未见头、躯干或另一侧手臂的连带变化。此人工裁判结论与本地像素指标和 DeepSeek 结论一致，允许其继续作为“单臂候选”参与后续组合发现；它不是 GLM 结果，不得将“画面右侧”擅自转换为模型语义左/右臂，也不足以单独授予 `Certified`。
- 全量截图的左右区域差分和逐帧复核纠正了此前 DeepSeek 对 `Param31` 的“双臂联动”误判：`Param31` 实际只影响画面左侧手臂的外展/收束姿态，三轮冻结复验峰值差为 `1.416524`、复位差为 `0`；`Param94` 只影响画面右侧手臂的抬起姿态。两者均保持 `Supporting`，且不使用模型语义左/右命名。
- 探针已新增通用 `FU_XUAN_PROBE_COMBINATION_IDS` 入口。双参数除了同向最小/最大外还采集 `min/max` 与 `max/min` 交叉角点，解决“两个参数有效方向相反”被遗漏的问题。`Param31 + Param94` 的交叉 `min/max` 三轮可见差为 `3.886314`、复位差为 `0`；直接帧审查未见互相覆盖或异常形变，证明两条单臂通道能并存，但它们不是镜像动作。
- `ParamBodyAngleX/Y/Z` 已在只保留 Cubism 物理控制器的隔离模式重跑，三者均三轮稳定并复位为零：X 峰值 `5.375540`、Y 峰值 `13.831004`、Z 峰值 `27.043394`。帧审查显示它们带动躯干/重心及头发、衣物等附属物，Z 的侧倾尤其大。三者归类为 `Conditional` 的物理躯干输入：后续只可经限幅、渐变和资源仲裁的内部技能使用，不得直接暴露给 LLM，也不得以冻结模式的“无变化”判定为无效。
- 2026-09-17 保守动态边界复验：物理模式下 `ParamBodyAngleX/Y` 在 `[-3,3]`、`ParamBodyAngleZ` 在 `[-0.75,0.75]` 各执行三次 12 步采样，峰值差为 `2.733860` / `1.753670` / `8.092014`，复位差均为 `0`。这是稳定离散采样而非生产逐帧插值认证；三者仍为 `Conditional`，不得注册技能或开放给 LLM。详见 [L3 躯干保守动态与动作边界验证](../truth/l3-torso-conservative-dynamic-boundary.md)。
- 同日对 Z 轴保守序列的全帧双模型评审曾发生分歧（DeepSeek 10、GLM 92）；从同一隔离帧裁出躯干区域后，DeepSeek/GLM 复核一致为 85/92，均认可连续小幅侧倾、稳定复位且不低于步行基线。该结果解决了评审尺度分歧，但只补齐候选视觉/语义/自然度证据；候选继续保持 `Conditional`，不可自动认证或接入运行时。详见 [L3 躯干 Z 轴候选双模型评审](../truth/l3-torso-z-candidate-review.md)。
- 保守幅度首轮已完成三轮隔离验证且全部复位稳定：`Param31` 以 `[-0.5, 0.5]`（峰值 `0.780912`）形成轻度画面左侧手臂姿态；`Param94` 以 `[-15, 30]`（峰值 `2.414272`）时，中间值 `7.5` 为自然的轻度画面右侧手臂外展，最大 `30` 接近平举，只能作为显式手势上限。物理躯干 X/Y 暂取 `[-3, 3]`（峰值 `2.767720`/`7.969861`）；Z 即使 `[-2, 2]` 仍过大，进一步收至 `[-0.75, 0.75]` 后为可见但轻微的侧倾（峰值 `8.092014`）。这些是测试通过的内部默认候选范围，不是正式 `fuxuan_map.json` 映射、LLM 接口或最终动作认证；实际运行仍须经渐变、资源仲裁和组合自然度测试。
- 保守组合首轮：自定义组合探针以 `FU_XUAN_PROBE_COMBINATION_RANGE_SCALE=0.25` 对 `ParamAngleX + Param94` 采样，三轮交叉角点可见差为 `3.261844`、复位差为 `0`。直接帧审查显示转头与轻度画面右侧手臂外展可同时出现，无穿模或层级覆盖；该组合可进入语义动作原语设计，但仍是 `Supporting` 证据，未开放给 LLM。
- 同一保守缩放下，`ParamBodyAngleX + Param31`（物理模式）三轮组合差为 `2.502688`/`2.471063`、复位差为 `0`，躯干物理跟随未覆盖画面左侧手臂姿态；`ParamBodyAngleX + ParamAngleY` 的交叉角点差为 `3.633059`、复位差为 `0`，帧审查确认躯干重心变化期间头部俯仰仍独立可控。两组均无穿模或异常层级，形成头—躯干—单臂首轮组合证据；仍需后续做动态渐变、抢占和长时间稳定性测试。
- 连续可感知性首轮：`Param94` 从 `0 → 15 → 0` 的 12 步扫动峰值差为 `2.085081`、复位差为 `0`，可作为显式手势候选；`Param31` 必须扫向负向 `0 → -0.5 → 0`，修复目标方向后峰值仅 `0.780912`、复位差为 `0`。因此 `Param31` 只保留为细微姿态层，不满足用户可明显感知的显式动作门槛；不得把连续可达误写成显式动作可用。
- 保守动态复验补充了 `ParamAngleX`：在独立探针中以 `[-15,15]` 的 12 步 `0 → 15 → 0` 扫动，峰值差 `1.721964`、复位差 `0`，相邻 RGB 均值/峰值 `0.3472/0.3520`。同批 `Param94` 的相邻 RGB 均值/峰值为 `0.7585/0.9114`。两者均说明离线插值不是只在端点跳变；它们仍不构成运行时自然度、组合认证或 LLM 接口。
- 独立探针现支持 `FU_XUAN_PROBE_COMBINATION_SWEEP_IDS`：对两个或更多参数在保守 `FU_XUAN_PROBE_COMBINATION_RANGE_SCALE` 内同步扫动、三轮重复并输出 `custom-combination-sweep-report.json`。`ParamAngleX + Param94` 在 `0.25` 缩放、12 步下得到组合峰值差 `3.238710`、最大复位差 `0`，全序列相邻 RGB 均值/峰值 `0.9336/1.1142`；首轮基线/峰值/复位帧审查未见明显穿模或层级反转。该能力只用于离线组合证据，结果仍为 `Supporting`，不开放 LLM 或正式映射。
- `scripts/test/run_probe_combination_sweep.cjs` 可选传入 `physics`，让独立探针只保留 Cubism 物理写入者；`ParamBodyAngleX + Param94` 在该模式、`0.1` 缩放、12 步下三轮复位差为 `0`，峰值差 `2.934924`，未见物理跟随覆盖手臂。躯干本身变化较轻微，仍仅是 `Conditional/Supporting` 组合证据，不构成单独躯干技能或自然度认证。

### 2.23 走路可感知性标定（2026-09-16）

- 用户确认现有硬编码走路的可感知幅度可作为首版动作质量的参照。参照对象是**内部姿态的时序变化**，不是桌宠根窗口横向位移；静态手势无需、也不应以屏幕移动距离达标。
- `scripts/test/walk_baseline_drive.cjs <独立构建 DesktopPet.exe>` 会创建临时 `FU_XUAN_DATA`/`.test_mode`，等待落地后暂停空闲动作、额外等待 2.5 秒使既有特效和 RT 尺寸收敛，再强制向右走并保存 16 张相位帧和 1 张停止恢复帧。它只启动隔离实例，不能用于生产数据目录或正在使用的正式 exe。
- `CaptureModelSnapshot(cropToModelArea: false)` 和 `@@sim:model-measurement-snapshot` 为该测量保留完整模型 RT；默认裁切快照行为不变，仍服务视觉审查。`scripts/live2d-probe/analyze_perceptibility_sequence.cjs <png目录>` 以同批最大 RT 画布、模型轮廓水平中心对齐后计算差异，剔除根横移但保留走路弹跳。
- 已在隔离临时构建复录纯走路周期：17 帧均为 `320×480`，空闲动作只发生在隔离命令前，走路期间未再启动。前 16 个行走相位的相邻 RGB 平均差为 `41.8427`、峰值 `97.6475`；相对首相位的峰值 RGB 差为 `109.7859`，轮廓变化峰值为 `0.3345`。可见帧复核确认头身左右摆动、衣饰/发饰跟随与步态变化。
- 这些数值仅是同一模型、同一 RT 路径、同一采样节奏下的**相对基线**，不是跨模型绝对评分，也尚不构成“动作已认证”。后续显式动作应以同一测量链路比较：先满足无干扰、连续变化、复位与自然度硬门槛，再按动作类型决定其应接近走路基准的全身/局部比例；微姿态层不适用该阈值。

### 2.24 Param94 开发者候选手势（2026-09-16）

- `@@sim:gesture:param94` 仅在 `.test_mode` 下可触发固定的 `0 → 15 → 0`、2.4 秒正弦缓入缓出序列。它只证明画面右侧单臂可上抬再放下；不赋予招呼、示意、挥手等语义，也不是正式用户技能、高层语义接口或 LLM 参数入口。
- 该候选必须通过 `Live2DInputCoordinator` 获取 `CandidateTest` 单租约，且只允许稳定静止状态启动；走路或其淡入/收束期间一律拒绝。隔离运行日志已验证：正常静止启动会记录 `Accepted CandidateTest/param94-gesture#1`，正常完成会记录 `Released ... candidate-test-completed`；另一次在已落地、`velocity=(1,0)`、`task=MoveRightTime` 的真实行走中触发，门禁记录 `walking=True` 与 `[CandidateTest] rejected-static-gate`，候选未启动。动作期间保留移动锁，完成时清零参数、释放租约和移动锁。
- 恢复验收已在独立隔离实例完成：在显式停止自动边缘移动并确认 `velocity=(0,0)` 后，候选被接受并正常释放；其后强制普通走路可再次达到 `velocity=(1,0)`。因此“正常完成后不遗留候选租约或移动锁”已获运行时证据。中途取消、渲染器异常与进程退出期间的恢复仍须单列测试，不得由本结论外推。
- 中途取消验收已完成：测试专用 `@@sim:gesture:param94:cancel` 在候选序列中段停止协程，记录 `candidate-test-cancelled` 释放和 `[CandidateTest] cleanup`，随后普通走路再次达到 `velocity=(1,0)`。测试退出验收也已完成：`@@test:quit` 在进入原有桌宠退出链前显式清理仍在运行的测试候选，并记录 `candidate-test-before-test-exit` 释放；这只为隔离测试提供可审计证据，不改变托盘退出或 Windows 关机/注销的既有验收结论。
- 它仍为 `Supporting` 候选：只允许用于开发者时序、抢占和恢复实验；不得注册为 `CertifiedSkillRegistry` 项、不得加入自主动作、不得改写正式参数映射。

### 2.25 SoulLink 离线批量动作 PoC（2026-09-26）

- `scripts/live2d-probe/` 新增完全离线的 SoulLink 适配链：Profile 核对、emotion × intensity × seed 时间线扫描、候选曲线转换、既有特征提取器桥接和本地 exact/near dedupe。输入与输出根必须是绝对路径；输出根必须位于系统临时目录并带 `.test_mode`。
- Profile 审计以 `capability-catalog/v1` 为唯一参数存在性、范围、reset stability 和 production status 来源，报告固定包含 `parameterCoverage`、`missingParameters`、`reservedParameters`、`safeEmotionChannels` 和 `safeBodyChannels`。安全通道声明必须与参数级 allowlist 一致，未显式允许的参数继续保留为 reserved。
- 扫描器要求 adapter 提供 `createManualClock()`，每个 case 独立推进固定帧率并运行两次比较确定性哈希；fixture smoke 已通过。时间线和候选始终是 evidence-only，`uncertified`、`productionStatus=not-certified`、`mapWriteAllowed=false`、`llmExposureAllowed=false`。
- 时间线中出现过的参数不会因后续帧省略而丢失；转换器使用 Cubism type-0 linear segments，并在末尾将每个参数显式回填到 Profile neutral/default 或 catalog baseline。候选只进入本地特征与 survivor 白名单，不进入 `Resources`、正式映射、运行时动作库或 LLM。
- 当前公开 `@soullink-emotion/engine` 包尚未验证同时导出可 set 的 `createManualClock()` 与所需 runtime 边界；fixture 通过不等同真实 engine、语义自然度或 Unity 播放验收。详见 [L3 SoulLink 离线批量动作 PoC](../truth/l3-soullink-offline-poc.md)。

### 3D M0 隔离探针（2026-11-29）

- 使用临时 `FU_XUAN_DATA` 和 `.test_mode` 启动 3D 桌宠。待模型就绪后用 `@@sim:pause:120` 暂停日常移动，再经测试 inbox 分别触发 `@@sim:m0:attention:control`、`@@sim:m0:attention:interrupt` 或 `@@sim:m0:grab:side|lift|leg`。每轮将角色叠加层连拍和 `trace.jsonl` 写入隔离数据目录的 `action_captures`。
- 注意力探针记录由测试呈现适配器提交的目标状态版本。迟到命令的拒绝事件同时引用旧提案和接管事件，接管、释放、恢复自治分别记录。屏幕空间注视误差和转身落脚另行验收。
- 抓取探针在独立 PhysX 场景中使用同一个点力约束驱动躯干或小腿。脚底接触和承重来自碰撞回调。隔离运行时提交身体快照，由官方模型读取呈现。落地探针保留项目重力，触地后逐步恢复支撑驱动，并记录触地前垂直速度和每步躯干角速度。已在地面支撑的侧拉直接释放时延续原支撑。探针用脚本输入从站立开始，真实鼠标命中、行走中接管及衣发效果仍需在产品路径复测。

- M0 落地探针使用 PhysX 接触锁定脚底点，呈现层用两骨 IK 保持腿段长度。隔离裙摆在求解末步限制朝上方向，并输出裙摆胶囊诊断。`pose.jsonl`、`cloth.jsonl` 和注意力探针的 `space.jsonl` 独立于原 DAG 日志。
- 在隔离启动环境加 `FU_XUAN_M0_MOUSE=1` 可走真实鼠标的 `DragHandler` 回调，仅肩部和后衣领的投影锚点接受抓取。测试 inbox 的 `@@sim:m0:mouse:normal` 和 `@@sim:m0:mouse:limit` 重放同一输入处理路径。超限沿既有接管协议释放约束。

- `grab-lift` 的隔离物理场景仍按固定步长求解。呈现层在相邻物理快照间插值，再执行锁脚 IK 和衣发更新。落地的侧倾扶正由骨盆马达承担，脚锁只在呈现层使用，屈膝和髋部后坐由垂直下沉驱动，恢复时平滑交还 IK 权重。

### M1.1 物理落地与动画切片（隔离验证）

- 用独立测试数据目录启动 3D 桌宠，经 inbox 发送 `@@sim:m1:landing` 连续复现低、高两次释放。原 M0 探针、DAG 和控制权协议独立保留。
- M1 测试体由 Unity 固定步和 Rigidbody 插值驱动。实际支撑碰撞发布 `OnLanded`、冲击强度、垂直速度和相对落差。`Update` 采样并混合动画层，随后由既有 `LateUpdate` 顺序完成注视和衣发更新。M1 的落地骨骼姿态由切片驱动。
- 在 `Assets/Resources/M1/LandingProfile.asset` 的 Landing Cushion Clip 槽可替换默认 0.6 秒切片，并调节淡入、淡出和曲线。同骨架路径的 Generic 切片和可重定向的 Humanoid 切片分别走对应的采样模式。切片首帧作为混合参考，模型根位置由物理保留。编辑器菜单 `Tools/Fu Xuan/M1/Regenerate landing placeholder` 只再生占位切片并在首次生成时创建默认配置。

### M1.2 转身与走位切片（隔离验证）

- 在 `.test_mode` 下用 `@@sim:m1:locomotion:full` 或 `@@sim:m1:locomotion:desktop` 启动同一序列。角色依次大角度转身、短距走位、回正、长距走位。途中注入 `@@sim:m1:locomotion:call` 或 `@@sim:m1:locomotion:stop`，等待摆动脚落地后接停步和回正，最后保持待机。用 `@@sim:m1:locomotion:end` 退出验证。
- `Assets/Resources/M1/LocomotionProfile.asset` 提供左右转身、起步、循环和停步五个切片槽，以及步幅、步速、朝向和混合参数。可直接替换同骨架路径的 Generic 或可重定向的 Humanoid `.anim`。三个默认走路槽位优先使用本机已安装的动捕，替换槽位后使用配置的切片。编辑器菜单 `Tools/Fu Xuan/M1/Create locomotion defaults` 补齐缺失的默认资源。
- 固定步规划角色根位移与落脚点。`Update` 对轨迹插值并采样切片，摆动脚叠加切片的抬脚幅度，支撑脚保持既定世界空间接触点。`LateUpdate` 依序处理注视和衣发二级物理。

### M1.3 程序化微生命

- `Assets/Resources/M1/MicroLifeProfile.asset` 配置眨眼和连眨、呼吸和肩臂随动、低频重心漂移、眼球微扫视及通道淡入淡出。骨骼用 `CharacterRigProfile` 的 Humanoid 语义枚举寻址，眨眼形态键用 `RigMorph.Blink` 绑定资产。
- 普通稳定待机在 `Update` 采样基础姿态。微生命在 LateUpdate Order 8 叠加，后续视线控制和衣发物理沿用既有顺序。骨盆微动补偿双腿根部，保留基础姿态的双脚接触位置。
- 目标注视或用户交互使空闲扫视淡出。行走、转身、落地或抓取使重心漂移淡出。眨眼沿既有面部表现规则合成，剧烈动作按配置降低呼吸权重。
- 在隔离测试模式下，`@@sim:m1:microlife:<seed>` 启用全身近景并重置随机源，`gaze` / `clear` 注入和清除注视目标。配合既有 M1.2 入口复验走位接管，`end` 退出近景。录制无输入待机前，需等待桌宠落地后暂停背景移动。

### M2.1 本地屏幕观察

- Windows 3D 模式启动时采集权限关闭。把鼠标移到主屏矩形的一角，按 `Ctrl+Alt+F9`，再到对角按一次确认本次区域。右键托盘可查看授权状态。按 `Ctrl+Alt+F10` 或用托盘菜单撤权。
- `Assets/Resources/M2/ScreenPerceptionProfile.asset` 配置前台切换、鼠标活动判定、至多 2 Hz 的区域采样、块差阈值、目标 TTL 和注意力效用。变化最大的连通区决定目标坐标。前台句柄只用于本地比较，授权代次变化后清除块缓存，并拒绝迟到帧。
- 屏幕观察通过现有 `BodyControl` 发出带代次的提案。观察期间点击角色或按 `Ctrl+Alt+F8` 可立刻接管。微生命接收现有注视和身体占用标记，回身后恢复。
- 隔离入口 `@@sim:m2:golden` 保留真实 Windows 授权与呼唤快捷键，并导出 DAG 日志。感知节点只记录热点坐标、变化幅度与时间戳。

### Phase 1A 桌面余光（2026-12-03）

- Windows 3D 主入口在后台以约 2 Hz 更新前台应用、按 Z 顺序取最多五个可见窗及任务栏边界，另以约 8 Hz 聚合物理鼠标位置、停留时长、输入时间戳与剪贴板序列号。键盘频率是估计值，输入节律层无按键内容及剪贴板内容。窗口边界优先使用 DWM 扩展边框，再按主舞台实际分辨率映射。其他显示器上的目标保留物理坐标，舞台外的热区不触发转头。
- 全屏变化雷达默认关闭。`Ctrl+Alt+F7` 开关本次运行的余光权限，`Ctrl+Alt+F10` 同时撤回余光与 M2.1 手动框选权限。已授权时优先用 DXGI Desktop Duplication 跳过静止与仅指针变化的帧，在 D3D11 上预缩小后组成 `160×100` 灰度图，每秒至多两次。常见不支持情形和旋转显示器使用每秒至多一次的 GDI 降级。DXGI 安全内容、锁屏、全屏/演示和 CPU 高负载会暂停雷达并清理基线。参见 [Microsoft Desktop Duplication API](https://learn.microsoft.com/en-us/windows/win32/direct3ddxgi/desktop-dup-api)。
- 每次比较排除采样前后及上一帧的角色与原有气泡窗口。变化面积小于 1% 的区域静音，重复变化满 4 秒只发一次习惯化跃迁。至多提交三个瞬时热区跃迁，只有空闲且键鼠活动较低时，才可由既有 `ScreenAttention` 启动眼神或转头。显式交互沿用既有抢占，余光许可关闭立即丢弃当前读结果并释放观察目标。
- 已知私密进程、可见窗标题或系统安全桌面命中时，`WorldStateSnapshot` 只保留版本、时间与 `privacyProtected` 标记，屏幕像素只保存在处理缓冲中。标题匹配无法识别未在窗口标题或进程名中暴露的私密网页。快照在进程内覆写，可序列化为至多 500 个 UTF-8 字节的 [v1 契约](../../schemas/world-state-snapshot.v1.json)。本阶段无跨进程同步、日志积累或模型输入，P0–P4 仅预留统一优先级。
- 验证覆盖 21 个新增用例，EditMode 共 510 项，506 通过、0 失败、4 跳过。独立 Windows Player 用 `@@sim:phase1a:status` 与 `@@sim:phase1a:synthetic` 核对后台快照、合成热区观察和回待机。D3D11 合成纹理验证了 mip 下采样与负坐标拼接，实机 DXGI 成功打开输出，无真实像素写入验收产物。

### Phase 1B 自主栖息（2026-12-03）

- `CompanionUtility` 根据专注、好奇、社交、休息四维选择任务栏活动，当前活动有 `+0.25` 惯性与两分钟最短锁定。用户呼唤暂时接管并保留原活动，观察消耗好奇，显式互动清零社交，夜间与长时间站立提高休息权重。换位只有目标和预算同时存在时才触发，累计换位时间不超过自主栖息与移动时间的 20%。`MemoryBias` 预留低频输入。
- `PerchPoseSource` 通过 `BodyPoseCommit` 提交坐栏小憩、独处推演和托腮陪看。三套姿态都经过一秒进入、循环和一秒退出，最后一帧交给 `ActionChunkBridge.SeedVisiblePose`。坐姿呼唤保留支撑腿姿态，眼头回到用户。抓取优先恢复既有物理站姿种子并交给 M0。动作表演机会按 90/9/1 分级，心流期关闭主动强调，语句许可预留 15–25 分钟冷却且目前没有自主文本内容接入。
- `.test_mode` 下通过 `@@sim:perch:PerchRest|SoloDivine|QuietWatch|recall|stand|lift|status` 复测。隔离 Player 验证三套姿态、起身回交、坐姿呼唤和抓取恢复。EditMode 518 项中 514 通过、0 失败、4 跳过。

### Phase 1B 单次本地 OCR（2026-12-03）

- 先用 `Ctrl+Alt+F7` 开启本次余光会话，再用 `Ctrl+Alt+Shift+F7` 授权一次局部识别。焦点优先采用当前正在观察的舞台目标，静置时采用鼠标位置。区域限制在主舞台显示器内，最多 `512×512` 物理像素。采样前后均检查前台窗口、标题、显示几何和隐私熔断，并遮掉角色和气泡。
- `FocusRoiAuthorization` 的一次性许可绑定当前前台窗口。`Ctrl+Alt+F10`、关闭余光、前台切换、显示变化或隐私熔断会丢弃在途结果，Windows 工作进程用匿名管道接收内存图像。WinRT 识别结果以最多 300 个字符的本地摘录进入 `WorldStateSnapshot.focusRoiSummary`，20 秒后过期，整个快照仍受 500 UTF-8 字节上限限制。识别依赖当前用户已安装的 Windows OCR 语言。参见 [Microsoft WinRT OCR](https://learn.microsoft.com/en-us/uwp/api/windows.media.ocr.ocrengine?view=winrt-26100)。
- 最终 EditMode 共 523 项，519 通过、0 失败、4 跳过。五个新增 OCR 用例覆盖单次许可、在途撤销、切窗、隐私与快照字节预算。Windows 的识别和取消路径用合成 BGRA 图验证，角色录像取自隔离 Player 的模型渲染目标。

### 3D 运动后端只读状态（2026-12-19）

日用匹配器和神经动作源通过同一接口提供最近执行的根速度。宿主按能力选择精确制动，并把有效的动作空间速度提供给衣发。缺失或过期时保留原有差分回退。支撑来自动画标签，物理稳定性仍未知。见[主线版本与独立接口核验](../evidence/m9-backend.md)。

### 3D 日用走停（2026-12-18）

日用动作匹配器收到精确目的地时按水平剩余距离提前制动，取消时允许就近收步。走路标志按速度阈值提供给衣发，动作是否站稳另看匹配器的 Settled。见[取消与精确到达核验](../evidence/m5-stop.md)。

### 3D 桌面贴图缩小采样（2026-12-18）

AnimeToon 基础颜色使用屏幕导数控制的四点采样，减少脸部、发饰和衣料细纹缩小时的跳变。RT 尺寸、MSAA 和预乘透明提交路径保持原样。见[全身采样核验](../evidence/m12-detail.md)。

### 3D 首次落地的长马尾（2026-12-18）

空中初始化时，双马尾在首次落地期间跟随锚点平移，暂缓屏幕惯性和发根滞后，保留重力、风和碰撞。落地余量消退、起步、再次离地或预热超时后恢复。地面启动直接求解。见[长马尾与宽袖对照](../evidence/m11-hair.md)。

### 3D 宽袖接触（2026-12-18）

官方宽袖与躯干、腿部、前臂和手腕的接触距离包含袖子自身半径，并受初次穿衣间隙限制。袖根仍归动画所有。自由袖端逐轮避让运动中的裙片，只取最深接触，实际修正同步到速度历史。见[初次蒙皮复核](../evidence/m11-skin.md)与[分动作复核](../evidence/m11-visible.md)。隔离采样中腰腿、下裙相交减少，肘和腕手仍有交叠。

### 3D 桌面衣发输入（2026-12-18）

地面动作匹配器提供连续速度时，衣发使用舞台允许的水平速度与实际减速状态。其他来源保留锚点差分。角色构图偏移在采样后应用。脚锁使用实际落地的像素位移。见[隔离 Player 对照与模块排查表](../evidence/m12-cloth-motion.md)。

### 3D 动作小脑统一执行（2026-12-03）

2026-12-18 更新。运动匹配器拒绝旧控制代次和非有限运动输入，神经后端共用已采纳的控制状态。见[控制交接复核](../evidence/motion-authority-audit.md)。

- `MotionCerebellum` 是 3D 主入口持续绑定到 `BodyPoseCommit` 的动作源。自治层提交栖息目标，舞台提交移动意图，注意力提交眼头目标。现有神经步态、栖息采样、落地动画和抓取物理由执行层按当前约束调度，诊断片段走独立注入入口。
- 排查实时驱动时，先看 `Model3DRenderer.L2DriveBlockers`。未评估或释放后为 null，`None` 表示本帧允许接管，其余值按位列出 `BodyDriveGate` 的全部拒绝原因。角色缺失时不推断离地、拖动和暂停状态。通过这一关后，实时源仍需有效采样和重定向。
- `MotionCerebellum.ActivePoseSourceId` 记录最近一次完成的 `WritePose`。优先级依次为物理抓取、诊断、持续姿态、桌面动作片段、实时混合、本地移动或回退，无来源为 `None`。实时端拒写时保留本地选择，混合时仍由实时端负责。淡出期间可以同时看到拒绝接管标记和 `L2Realtime`。该值不描述后续叠加层或最终屏幕像素。
- 坐下中途被呼唤时，座姿继续进入，上身接入回应。抓取从实际可见姿态过渡到 M0 的持握姿态，站姿参考通过 `PoseFrame` 读给物理代理。落地收稳后，步态种子取最后提交的可见姿态及真实双脚接触，接着处理下一条移动意图。
- 独立 Windows Player 在启用现有 ONNX 的情况下复测 `@@sim:perch:PerchRest → recall → lift → stand → walk:right`，包括进入坐姿时的呼唤、抓取、释放、双脚支撑与后续走停。EditMode 共 526 项，522 通过、0 失败、4 跳过。

### M2.2 无声气泡对话

- 观察期间用 `Ctrl+Alt+F8` 或点击符玄触发本地预设回应。逐字输出中的再次呼唤替换当前台词，同一用户控制代次内的台词可用 `dialogueTurn` 区分。抓取或取消结束当前台词并淡出气泡、口型和表情。
- `Assets/Resources/M2/ExpressionProfile.asset` 配置首字延迟、打字速度、各类标点停顿、气泡停留和淡出、屏幕边距、口型幅度及表情时序。`DialogueCharacterRig.asset` 将 `CanonicalExpression` 映射到当前网格的形态键。末字出现时即释放口型目标。
- 原有 `ChatBubble` 消费同一个 `DialoguePerformance` 的可见文本和透明度，随 3D 头顶投影并在屏幕边缘收进。它通过项目已有的 Win32 逐像素呈现器显示。微生命、注视、表情和衣发依次在 `LateUpdate` Order 8、12、14、20 处理。
- 隔离实机入口为 `@@sim:m2:dialogue`，用 `@@sim:m2:dialogue:cancel` 触发取消。对话起止、打断与末字事件沿用同一 DAG，可追溯到控制代次与状态版本。

### M3 桌面边缘与露出命中

- `StageBoundaryProfile` 定义主屏左右逻辑边界、越界行走最大深度、随角色缩放的停留深度，以及越界时的上身侧倾和注视偏移上限。`DesktopStageSpace` 为行走、裁切和命中提供同一桌面坐标。透明层叠窗口通过 Win32 区域约束裁切角色、衣发与阴影，点击和抓取还要求当前位置为可见的角色像素。
- 重心越界后，当前注意力目标驱动上身向可见侧探出。目标过期后侧倾淡回，收到露出区域的用户呼唤后，现有回身回应结束再走回舞台。衣发依然在基础姿态、侧倾和注视之后更新。
- 隔离验证用 `@@sim:m3:ready:left|right` 与 `@@sim:m3:walk:left|right`。验证配置把逻辑边界内移，使系统可在同一物理屏幕展示裁切线两侧的点击，并沿用 DAG 事件的因果父节点、控制纪元和读取版本。

### V1 主运行路径

`Model3DRenderer.Capture.cs` 承载模型截图、连拍协程及 PNG 的透明度处理。`Model3DRenderer.TestProbes.cs` 承载测试输入使用的 M0–M3 评审、黄金场景及 V1 评审入口；桌面鼠标抓取和帧更新仍由原运行路径调用。

`Model3D/FuXuan3DDefaults.cs` 集中定义选定的渲染、程序姿态和 SpringBone 组件默认值。渲染基准高度为 `BasePixelHeight=294f`，小腿下沉比例为 `CalfSinkRatio=0.25f`，无视觉配置时的长焦视角为 `TelephotoFovDeg=18f`。组件字段仍在原位置初始化，场景序列化和视觉配置仍按原顺序覆盖默认值。

M4.2 独立评审的 `M42MotionReview` 使用本基线的 `FuXuanSpringBone`，由评审场景设置接地和导入动作权重；走位速度用于评审记录。独立评审不依赖实验分支的衣发调参字段。

V1.5：正常 3D 桌面入口按 `Resources/M4/MotionBrainProfile.asset` 选择移动来源。取消 `enableMotionMatching` 后重启可对比原有 `LocomotionProfile`；本机缺少动作数据库也会走原切片。抓取、落地及独立探针优先占用身体，恢复时从当前可见骨骼播入匹配姿态。快速转身的发尾与飘带限制由同一资产配置，边界停留深度由 M3 资产配置。隔离正式 Player 的 F9 授权、观察、F8 接管、气泡、左侧探头命中和回场记录见 `logs/build/goal_audit/v1.5-main-motion-brain.jsonl`，对应同名 MP4 为原尺寸桌面采集。

- 正常启动优先装配官方 3D 模型。肩部、后衣领抓取直接进入固定步 PhysX，超限继续使用既有释放契约。落地以支撑快照发布一次冲击事件，由 `DesktopActionChunks` 交给 `M1AnimationBridge`，并保留物理解算的根位置。
- 主路径移动将桌面任务的目标点交给 M1.2 已有的转身与落脚规划，同步提交到 M3 左右边界。走位和落地切片在 `Update` 取样，空档交还待机姿态。边缘裁切和可见 alpha 判定同时用于真实输入与测试入口。
- 资源引用分布于 `M1/LandingProfile`、`M1/LocomotionProfile`、`M1/MicroLifeProfile`、`M1/CharacterRigProfile`、`M2/ScreenPerceptionProfile`、`M2/ExpressionProfile`、`M2/DialogueCharacterRig` 和 `M3/StageBoundaryProfile`。肩部、后衣领锚点和上提限制读取 `LandingProfile`。
- `@@sim:v1:position` 只设置隔离验收起点和背景自主移动，`@@sim:v1:lift` 复用 `DragHandler`，`@@sim:v1:edge:left|right` 复用常规走向边缘任务。验收仍使用真实 Windows 的 F9 授权、F8 呼唤和 F10 撤权组合键，边缘仍是主屏物理边界。

### M4.1 离线动作导入

- `tools/motion_pipeline/run.ps1` 在本地校验 BVH 来源，生成 60 fps 特征与符玄骨骼切片。支持脚用踝与趾的位置和速度标注，经过目标足底高度与根平面校正。源轨迹留在特征包中便于对照。
- Unity Editor 对照 `CharacterRigProfile` 的实际 Humanoid 路径批量生成通用 `.anim`。验证场景直接播放生成的切片，并挂载现有衣发物理。慢走和两个转身可作为 `LocomotionProfile` 对应槽位的候选。详见 [M4.1 输入、输出与验收说明](../../tools/motion_pipeline/README.md)。

## 三、开发历史迭代

| 版本 | 日期 | 变更 |
|------|------|------|
| N31-N37 | — | Perlin 噪声待机、自动眨眼+鼠标跟随、FPS 自适应、手部图层前置、调试偏移通道、模型加载双保险、参数范围自动打印、天气联动、KNOW_PATTERNS 单源化（KnownParameterPatterns.cs） |
| N38 | 2026-08-02 | 硬编码参数迁移清单（阶段一：梳理 379+ 处调用、15 方法、P0-P4 分级）；7 个 legacy 动作方法删除（~270 行）→ JSON + IdleActionScheduler；保留星辉/法阵硬编码 |
| N40 | 2026-08-08 | 空闲动作 9 种 JSON 配置驱动确认；迁移路线图阶段 2-5 待执行 |
| 2026-08-26 | 2026-08-26 | 将 Live2D 叠加渲染与性能档位入口拆至 `Live2DRenderer.OverlayRendering.cs`；行为不变，完整构建与隔离冒烟通过 |
| 2026-08-29 | 2026-08-29 | 叠加层改为模型包围盒局部 RT + 局部正交相机 + 局部 IMGUI 绘制；原生透明窗口保持全屏以兼容现有交互；目标帧率调整为 High/Normal/Low = 60/45/30，Quick/完整构建/隔离冒烟通过 |
| 2026-08-29 | 2026-08-29 | 增加 `@@sim`/`@@input` 测试输入链路；修复透明层导致的拖动中途丢输入、拖动越界和失焦残留；修复挣扎速度重复采样与明显迟滞；Quick/完整构建/隔离冒烟通过 |
| 2026-08-29 | 2026-08-29 | 对照官方 CubismTargetPoint 接入拖拽目标速度/加速度限幅；通过 `IPetRenderer.OnDragPointer` 将位移和抓取点送入 physics3 输入链路，移除 `OnPetUpdate` 中物理前的重复姿态覆盖；Quick/完整构建/隔离冒烟通过，真实观感仍需可见播放器确认 |
| 2026-08-29 | 2026-08-29 | 降低拖拽物理/衣物/头发/视觉滞后的响应增益，并让手臂、腿部、身体挣扎随拖拽强度渐进；使用 `@@sim:screenshot` 完成左右拖动与镜像后方向回归 |
| 2026-08-29 | 2026-08-29 | 缓存 Live2D 参数引用，并统一 `ForceUpdateNow()` 统计入口；不改变视觉参数和物理条件，Quick/完整构建/隔离冒烟通过，性能收益待专项测量 |
| 2026-08-29 | 2026-08-29 | 局部 RT 取景改为物理完成后的每帧单次更新；拖拽/点击锁定提前返回路径补齐取景同步，避免普通帧重复遍历 Renderer 包围盒 |
| 2026-08-29 | 2026-08-29 | `Live2DParameterMapper` 增加语义参数对象缓存，减少普通动作 `Set/Get` 的重复查找；Quick/完整构建/隔离冒烟通过，普通动作模板迁移仍继续 |
| 2026-08-29 | 2026-08-29 | 普通空闲动作配置改用语义参数名；修复 `JsonUtility` 无法读取 `Dictionary` 导致目标为空；复用目标/冷却缓冲并修复重复尾段的 `star_spin.json`；Quick/完整构建、隔离冒烟和 `@@idle:1` 截图闭环通过 |
| 2026-08-30 | 2026-08-30 | 走路停止过渡期间跳过普通路径的额外 `ForceUpdateNow()`，避免物理重复推进造成停下瞬间头部剧烈抖动；Quick/完整构建/隔离冒烟通过，真实观感待可见播放器确认 |
| 2026-09-06 | 2026-09-06 | 审查并收束预设、旧式动作、AI 关键帧和表情的参数写入权；修复预设淡出遗留协程、普通动作同帧重复 Cubism Core 更新、法阵重复 PropertyBlock 遍历，以及动作结束时局部 RT 在相邻量化尺寸间反复重建导致的头发闪烁；Quick、隔离 EditMode 与 #4/#7 临时播放器复测通过 |
| 2026-11-27 | 2026-11-27 | 接通 **3D 赛璐璐二次元符玄** 主线与官方 `.pmx` 全量 XPBD 物理模型：`scripts/blender/export_fuxuan_fbx.py` 同步导出 `FuXuan_Official.fbx` 与 `FuXuan_Physics.json`（52 运动学碰撞体 + 440 动态刚体元数据 + 248 横向约束，运行时绑定 `cols=52 / dyn=420 / xlinks=212`）；`FuXuan/AnimeToon` 暖调赛璐璐材质；`FuXuanSpringBone` 升级为带 `collision_group_mask` 推离与横向裙/袖约束（`裙横`/`外袖横`）的 XPBD 求解器；`FuXuanProceduralMotion` 新增袖根/飘带肩部解耦及拖拽悬空摆动/落地反弹 |
| 2026-11-27 | 2026-11-27 | **Phase B 动漫级动作与表情底座落地**：① `FuXuanExpressionController` 重构为眉/眼/嘴/腮红四轨道独立曲线（眉提前 `0.04s`≈2 帧启动预备动作，眨眼与微笑/Wink 零冲突，新增 `SpeakText` 对话驱动 `あ/い/う/え/お` 连续音节口型并接入 `ChatManager`）；② 新增 `FuXuanLookAtController`（Order 12）实现 `眼 → 头 → 胸` 分层延迟注视 + 自主好奇微扫视；③ 新增 `FuXuanMotionDirector` 内置 11 套二次元高频日常与彩蛋表演（含 3D **得吃舞 `dance_dechi`**、任务栏坐姿晃腿 `sit_taskbar`、抱臂傲娇 `arms_crossed`、托腮思考 `think_chin`、招手 `wave_hello`、点头 `nod_agree`、掩嘴轻笑 `giggle_shy`、伸懒腰 `stretch_sleepy`、惊讶后仰 `surprise_recoil` 与待机变体），并通过 `FuXuanAnimatorBuilder` 构建双层 `FuXuanAnimatorController`（`Base Layer` + `UpperBody AvatarMask`）及 `FuXuanAnimationAutoImporter` + `scripts/blender/convert_vmd_to_fbx.py`（纯 Python MMD `.vmd` → Unity Humanoid `.fbx` 一键转换管线）；通过 EditMode `417/413 通过（0 失败，4 跳过）`、独立端构建、`runtime_smoke.cjs --startup-only` 与 10 格实机动作对比图目视核验 |

### 2.26 3D 赛璐璐符玄主线与物理模型落地（2026-11-27）

- **资产与物理图谱导出（`scripts/blender/export_fuxuan_fbx.py` + `FuXuanOfficialImporter.cs`）**：Blender 4.2.16（`mmd_tools`）剔除刚体代理网格、保留 69 原始 ShapeKey（Unity 导入 68 非空 BlendShape）并将鞋底原点置于 `Z=0`，同时按 `.pmx` → FBX 骨骼映射提取 `FuXuanOfficial/Resources/FuXuan_Physics.json`（52 运动学胶囊/球碰撞体、440 动态刚体链、248 横向约束）。`FuXuanOfficialImporter` 建立标准 Unity Humanoid 骨架（脚腿映射加权 `*D` 骨骼 `足D/ひざD/足首D/足先EX`）并绑定 52 个暖调赛璐璐材质槽位，输出 `FuXuan_Official.prefab` 及 `Resources/FuXuan_Official.prefab`。版权模型与 `.json/.fbx/.prefab` 列入 `.gitignore`，不入 Git 仓库。
- **服饰贴图取色**：鞋、袜、下裙及部分外袖的原始 UV 使用第二个横向贴图单元。导入器为裙、下裙及其叠层贴图设置 U 轴 Repeat，避免 Clamp 将鞋面、裙摆花样压成同一条边缘颜色。EditMode 回归覆盖鞋面 UV 与四份服饰贴图的采样设置。

- **暖调赛璐璐与 HSR NPR 着色管线（`Assets/Shaders/FuXuanAnimeToon*.shader` + `FuXuanAnimeHair.shader` + `FuXuanAnimeEyebrowThroughHair.shader` + `FuXuanAnimeOverlayResolve.shader`）**：Built-in RP + Gamma 管线参考开源 `HoyoToon` / `StarRailNPRShader` / `lilToon` 方案并复用官方 `.pmx` 随附贴图：
  - `FuXuan/AnimeToon`（`Queue=Geometry`）：`FaceSkin`（`顏`）写入 `Stencil Ref=1`；`Eye`（`眼`）结合紫霞→香槟粉金虹膜对比与官方 `2342.jpg` 星晶 Additive MatCap；`MetalOrOrnament` 绑定官方 `met5.png` 金属高光；`MouthInner`（`口齒`）采用 `0.8mm` 视角前推防 Z-fighting 并加深暖红棕唇线；`MouthInner`/`LegGoldAccent`（`足七星`）禁描边、`ANIME_OUTLINE` 加 `Offset 1.5, 1.5` 消除黑点噪点；`FacialDecalTransparent`（`表情`）调为淡玫瑰粉且待机移除 `照れ` 避免橘红块。
  - `FuXuan/AnimeHair`（`Queue=Geometry+10`）：先经 `Stencil Comp Equal 1` 将刘海向下微偏投射柔影到额头（`Blend DstColor Zero, Zero One` 不污染透明 Alpha），再以 `髪.png` + 官方 `1.png` 分段天使环 Additive MatCap 渲染清透樱粉发丝并写入 `Stencil Ref=2`。
  - `FuXuan/AnimeEyebrowThroughHair`（`Queue=Geometry+15`，用于 `眉目`/`二重`）：未遮挡处实色渲染，被头发（`Stencil=2`）遮挡时通过 `ZTest Greater + Stencil Equal 2` 以 `56%` 半透明穿透刘海显形。
  - `FuXuan/AnimeOverlayResolve`（写入 `GraphicsSettings.asset` `m_AlwaysIncludedShaders`）：搭配离屏 `D24S8` `2x` 超采样 RT 的 **`4x` 硬件 MSAA**（等效 16x 亚像素覆盖，实测 `31` 级平滑 Alpha 阶梯），以预乘安全 `2x2` Box-Alpha + RGB 轻微反锐化解析至桌面尺寸，向 Windows 直接提交预乘 Alpha、导出 PNG 还原直通 Alpha。
  - **平滑法线描边与热调配置（Phase A）**：`FuXuanSmoothNormalPostprocessor` 在 FBX 导入时将共享顶点平滑法线烘焙至切线空间 `UV7`（`TEXCOORD7`），描边 Pass 重建动画安全平滑法线并按相机距离归一化线宽；`FuXuanAnimeToon`/`FuXuanAnimeHair` 混合相机相对英雄光与官方 `toon2..5.png` 阶调贴图；`FuXuanVisualProfile` 支持通过 `{DataRoot}/visual_profile_3d.json` 及 `@@sim:3dprofile:reload|status` 热调缩放、FOV、MSAA、英雄光、描边倍率与头腿比例。

- **次级骨骼物理与交互运动学（`Model3DRenderer.cs` + `Assets/Scripts/Model3D/`）**：`DesktopPet.GetGroundFloor()` 按 Windows `SPI_GETWORKAREA` `rcWork.Bottom` 贴齐任务栏上沿，取消了此前 24% 小腿下沉裁切，采用 `BasePixelHeight=294f` 与 `FootBottomMarginPx=8f` 令完整紫色系带鞋自然踩实任务栏上沿，点击/拖拽矩形跟随投影范围，`modelScale` / `verticalOffset` 可调；`FuXuanExpressionController` 负责自动眨眼/口型脉动/中英文情绪映射（排除 `mmd_sdef_*`），待机使用轻抬上睑 `びっくり (18)` + 温和微笑 `口角上げ (36)` + `にこり2 (14)`（移除待机 `照れ` 避免橘红腮红块）；`FuXuanProceduralMotion` 保持官方崩铁符玄无剪切等比头身与臂腿比例（`下半身`/`上半身`/`上半身2`/`足D`/`足首D`/`首` 严格 `1.0` 等比消除抬臂剪切拉长，`頭` 微幅等比 `1.05`，`胸星盤1` `1.04`，`目先.L/R (1.03,1.05,1.0)`；对应 `FuXuanVisualProfile` 默认值 `headScaleX/Y/Z=1.05`、`legHeightScale=1.00`）、柔和垂臂待机、`5.2°` 双马尾及 `4.0°–6.5°` 立体 A 字燕尾裙预舒展、`*D` 腿骨贴底步态、背后 `袖_0_1`/`袖飄帶_0_1` 胸腔+柔和重力垂坠锚定（`alignW 0.48/0.58`）及拖拽悬空钟摆/落地压缩/撞墙反弹；`FuXuanSpringBone` 优先载入 `FuXuan_Physics.json`（52 碰撞体、420 运行时动态链节点、212 横向约束，~120Hz XPBD 投影），对照 MMD 芙宁娜参考做**发丝与整片丝绸布料分层动力学**：①发丝/双马尾保持真实地球重力（`7.4 m/s²`）、链深衰减刚度与末梢垂坠锥心（杜绝歪头悬空发飘，同时保留随拍弹跳）；②燕尾裙摆/宽袖/仙女飘带采用双遍强横向织物投影（`裙横=0.78` / `外袖横=0.68`）、连贯柔顺丝绸阻尼（`~9.5–12/s`）、受控离心惯性（`inertiaWeight 0.66–0.75` / `lagRatio 0.23–0.28`）、A 字裙廓与 `IsLeg` 抬膝推离，兼顾整片荡开动感并彻底消除高速侧步/放臂时的撕裂尖条与横翘；③胸前/领后星盘（`胸星盤*`/`領後星盤*`）归为贴胸稳固 `brooch` 类别，同时 `Model3DRenderer.UpdateSpringBoneScreenMotion` 统一传入 `ExternalMotionWeight`（覆盖 DirectClip 与 Animator）。测试模式可用 `@@sim:renderer:3d|live2d` 切换渲染器，并用 `@@sim:3dexp:<expr>` 与 `@@shot:<name>` 抓帧。

- **Phase B 动漫级表演、四轨道微表情与无损 VMD/FBX 动作管线（`FuXuanExpressionController.cs` + `FuXuanLookAtController.cs` + `FuXuanMotionDirector.cs` + `FuXuanDirectClip.cs` + `FuXuanAnimatorBuilder.cs` + `scripts/blender/convert_vmd_to_fbx.py`）**：
  - M5-A.1 的 3D 输入将 Win32 鼠标坐标用于边缘 Alpha 命中。肩领锚点继续使用点力抓取，其他身体区域越过拖拽阈值后移动桌宠窗口。拖拽活跃时检测物理左键，窗外松手也会结束交互并恢复穿透。3D 渲染纹理调整尺寸时，透明窗口保留上一帧，等新纹理渲染后再读取。
  - 桌面抓取释放后，骨盆角向阻尼和脚底扶平允许双脚在实际碰撞中重新站稳。缓冲切片播完即交还人体姿态，物理根节点继续收敛至双脚支撑。边缘露出侧点击在本次用户呼唤的控制权内立即启动回场，身体中心跨回屏幕前保持探身。回场与气泡回应可同时进行。
  - 衣发弹簧捕获静止旋转前先建立裙摆、袖、飘带与头发的外撑轮廓。人体姿态提交后按实际肩角补偿宽袖和飘带根骨，站立和慢走使用较低附加重力，长发和裙摆增加链段中点碰撞投影。
  - M5-A 人体主骨骼姿态流为单向帧管线：`IPoseSource` 提供互斥基础姿态，`BodyPoseCommit`（Order 19）应用姿态层并一次性提交人体 `Transform`，随后 `FuXuanSpringBone`（Order 20）解算衣发。`PoseFrame` 仅覆盖 Humanoid 身体骨、Hips、根运动增量和脚接触；面部 BlendShape、眼部和衣发二级骨骼保留独立通道。
  - N3 的可选 ONNX 姿态源在后台执行 CPU 推理。启用后，桌宠从本地数据目录校验模型包并在自治状态换入，继续由 M4 提供根运动与脚接触。隔离 Windows Player 验证了坏哈希拒绝、两次连续换入与 M4 恢复，EditMode 473 通过、0 失败、4 跳过。构建和复现入口见 [动作训练与运行时说明](../../motion_gen/README.md)。
  - 六块 ONNX 模型的 `heading_feedback_v1` 清单选项启用偏航历史约束与直走航向修正。隔离 Player 已验证走位时执行该修正、持续生成 60 秒和 NaN 自动回退。
  - 固定种子实机跟踪覆盖待机、直走和反向转身后停步，共 1,710 个推理块。原始模型偏航在直走和完整启停均未过 30° 门槛；舞台仍由 M4 控制。原始输出与已提交骨骼的计分区分见 [固定种子回放说明](../../motion_gen/README.md)。
  - `heading_feedback_v1` 的规划初速取自实际送入模型的根历史。修正后隔离 Player 的原始输出待机通过 2/3，直走和完整启停仍超出偏航门槛。逐块输入重放见 [动作训练与运行时说明](../../motion_gen/README.md)。
  - 神经规划使用独立的局部偏航意图后，隔离 Player 的三种子待机、直走与反向转身后停步均通过原门槛。M4 继续负责舞台根运动。复现与指标见 [局部转向意图配对验证](../../motion_gen/README.md)。
  - 观察脚支撑（7）、微生命（8）、边界侧倾（9）、LookAt（12）和 M0 注视调试层（18）依次提供姿态增量。桌面舞台在固定步按 `StageBoundaryProfile` 约束根位移、积分 `YawDelta` 并推进 M4 脚锁，渲染阶段读取脚锁状态。M0/M1 最后一帧提交后，以实际可见人体姿态及朝向为 M4 播放的种子。
  - `MotionBrainProfile.asset` 默认启用匹配，检索间隔 4 帧、惯性半衰期 0.17 秒、最大脚校正 0.04 米；`StageBoundaryProfile.asset` 单独配置探头深度比例 0.22，完全收回深度保留既有值。
  - `DialogueFace.GazeEyelidBlend` 在待机、屏幕观察和对话期间，将视线俯仰转换为受眨眼预算约束的眼睑增量。情绪基线、微生命眨眼和既有发音权重参与逐帧合成。
  - `build.ps1 -Quick`、`build.ps1 -RunTests`（466 项，462 通过、0 失败、4 项原有跳过）和 `build.ps1 -CleanBeeCache` 已通过。全量 Player 构建要求本次日志与本次生成的非空 `DesktopPet.exe`。
  - 实机证据位于 `logs/build/goal_audit/m5a-body-pose-commit.mp4` 和同名 `.jsonl`（本地构建产物）：隔离数据下的主入口连续录屏，2560×1600、34.50 秒。呼唤和区域授权使用 Windows 快捷键；抓取与露出侧点击由测试 inbox 进入 `DragHandler`，覆盖产品抓取与命中逻辑，未验收原生鼠标消息投递。探头随边缘侧倾向舞台内投影，完全收回时不改变原有深度。
  - `FuXuanExpressionController` 拆分为 **眉 / 眼 / 嘴 / 腮红** 四条独立曲线（眉提前 `0.04s` 启动预备动作，眨眼与微笑/Wink 零冲突，`SpeakText` 按对话文本与标点停顿驱动 `あ/い/う/え/お` 五元音连续口型，并支持回放原版 VMD 面部 Morph 轨，严禁驱动 `mmd_sdef_*`）。
  - `FuXuanMotionDirector` 内置 11 套高频二次元状态（`idle_sway`/`idle_look_around`/`sit_taskbar`/`arms_crossed`/`think_chin`/`wave_hello`/`nod_agree`/`giggle_shy`/`stretch_sleepy`/`surprise_recoil` 与 3D 彩蛋 **得吃舞 `dance_dechi`**），全身动作锁定 `DesktopPet.SetActionMovementLock(true)` 防巡逻走路抢断（拖拽可随时接管），并放宽舞蹈 RT 宽幅至 `1.48x`。
  - **外部 VMD 无损原生管线**：`scripts/blender/convert_vmd_to_fbx.py` 在 Frame 0 显式写入精确 PMX 静止姿态作零误差标定、Frame 1 起以 `mmd_tools` 原生求解 MMD 腿部 IK 与 `*D` 链并同步导出 `<name>.morphs.json`；`FuXuanAnimatorBuilder` 通过外层 `srcWrapper` 保留 Z-up→Y-up 旋转，将 60 根全身/扭转/30 指骨与脚底贴地偏移无损烘焙为 `Resources/CustomMotions/<name>.fxanim.bytes`（彻底绕开 Unity Humanoid 对 `下半身`/`腕捩`/`手捩`/`肩P` 的丢弃与肘轴截断），第三方 Mixamo FBX 仍走双层 `FuXuanAnimatorController`（`Base Layer` + `UpperBody AvatarMask`）。
  - 测试模式新增终端验收指令：`@@sim:3dact:<name|stop|list|status>`、`@@sim:3dspeak:<text>`、`@@sim:3dgaze:<x>,<y>|clear`、`@@sim:3drecord:<prefix>,<sec>,<fps>`。

- **得吃舞双参考对照迭代验收（2026-11-27）**：以 `E:\FuXuanLab\examble` 中 MMD 芙宁娜参考与真人实拍参考为对照，经 8 轮固定正面 8 标志拍 + ±0.5s 衔接与逐帧审计，将原版 `得吃舞.vmd`（818 帧 / 27.23s / 60 骨 / 7 条非零表情轨）从 Baseline v0 `25.5` 推进至 `iter4`（`90.4 / 100`）→ `iter5`（头身/臂长去剪切 + 消除 `B2`/`B6` 飘带直矛）→ `iter6`（真实地球重力消除头发悬空侧飘）→ `iter7`（发丝与布料分层动感）→ `iter8`（双遍强 `裙横`/`外袖横` 织物约束 + 去 `billowLift` 消除 `06s–10s` 裙片撕裂与放臂袖摆横翘），实机连拍确认四项硬门槛零触发且手脚 0 裁切（`clips(L=0,R=0,T=0)`）。最新对照产物：`logs/build/dechi_eval/iter8_8beats.png`、`logs/build/dechi_eval/iter8_transitions.png`、`logs/build/dechi_eval/iter7_vs_iter8_06s_10s.png`、`logs/build/dechi_eval/dechi_sync_compare_iter8.mp4`、`logs/build/dechi_eval/dechi_sync_05x_iter8.mp4` 及 `logs/build/fuxuan_dechi_dance.mp4`。

- **已验证边界（2026-11-27 Phase B & `iter8` 织物连贯性验收基线）**：EditMode `419 total / 415 passed / 0 failed / 4 skipped`（含 `AShortHairChainRespondsAndSettlesAt30And60Fps`、`SleeveRootsKeepTheProceduralPoseDuringWalkingAndDrag`、`DirectClipPreservesLowerBodyAndElbowsAndNeverTouchesSdef` 与 `ImportedDancePlaysThroughFinalBeatAndKeepsAccessoryBindTransforms` 全程 27.23s 播放及附件零漂移回归），`Build/DesktopPet.exe` 独立端构建与 `runtime_smoke.cjs --startup-only --verbose` 均通过且生产记忆零污染。

## 四、编写注意事项

1. **LateUpdate 顺序铁则**：Live2D 任何写参数逻辑必须在 Order 801 之后（避免被 Cubism Physics 800 覆盖）；3D `FuXuanSpringBone`（order 20）必须晚于 `FuXuanProceduralMotion`（默认顺序）。
2. **P0 安全网永不迁移**：Param132-71 眼睛保护、poseLock 清零、_clickSavedParams 摸头锁定——这些是基础守卫不是动画，迁移=事故
3. **渲染模式与资源**：`HybridRenderer` 启动时默认 `prefer3D=true`（3D 缺失自动回退 Live2D），`1`/`2` 手动切换仅对当前会话生效；`FuXuan_Official` 原始 `.pmx`/`.fbx`/贴图/材质/Prefab 严禁移出 `.gitignore` 公开入库，`FuXuanExpressionController` 不得驱动 `mmd_sdef_*` 辅助变形键。
4. **默认空闲表情是 "surprise"**，不是文档所称 "curious"——写默认表情逻辑时以代码为准
5. **迁移动作时**：保持「动作时冻结行走」（`_pet.Pause/Resume()`）；迁移后跑动作回归（play_action + 肉眼验证）
6. **测试模式**：涉及表情/动作的自动化测试须开 `.test_mode`，且 `set_expression`/`play_action` 属 operation 意图白名单
7. **参数语义映射**：新参数先查 `Live2DParameterMapper` 与 `KnownParameterPatterns.cs`（KNOW_PATTERNS 单源），勿重复硬编码参数 ID
8. **单写入者铁则**：每个可见参数在一个帧阶段只能有一个动作来源。新预设/协程必须先终止旧协程；AI 关键帧、旧式动作和表情要受同一控制锁约束；网格强制更新应在该帧全部参数写完后最多提交一次。
### 2.21 隔离招手候选生命周期（2026-09-20）

- 当前招手仍属于 `.test_mode` 候选，不进入认证技能、正式映射或 LLM 工具面；本轮不再调整已人工认可的视觉参数。
- 启动前捕获手臂、肘部、手腕、手型、头腰、表情和手部可见性伴随参数的真实值；后续每帧写入不会覆盖首次恢复基线。
- `scripts/test/wave_candidate_lifecycle_drive.cjs` 是隔离 Player 回归入口，覆盖跨周期循环、取消、再次启动和 `@@test:quit` 收束。它使用唯一临时 `FU_XUAN_DATA` 与 `.test_mode`，不触碰生产数据。
- `visibility_pass` 或 PNG/自动分析只能说明主体未明显消失，不代表手部语义、招手自然度或认证通过；人工语义批准和正式曲线证据仍是独立门槛。


Windows D3D11 Player 的 Unity 主窗口不再承担 Live2D 像素合成：DWM 玻璃层仅保留
透明输入与窗口生命周期，`NativeLive2DOverlay` 将局部 `ModelOverlayRT` 以
`UpdateLayeredWindow(ULW_ALPHA)` 输出为独立、置顶、逐像素 Alpha 的 Win32 窗口。
这避免了色键方案在本机表现为整块洋红背景，以及 DWM 直接合成时吞掉模型的两类故障。

- 模型窗口在 `WM_NCHITTEST` 返回 `HTTRANSPARENT`，拖动和点击仍交给下方 Unity
  `DragHandler`；不要添加 `WS_EX_TRANSPARENT`，它会把模型延后绘制到 Unity 主窗之后。
- 覆盖层依据 `_overlayDrawRect` 定位，并将首帧可能产生的负 Bounds 限制到可见屏幕内。
- 像素数据由局部 RT 以 45 FPS 读回，转换为预乘 Alpha 的 BGRA，再交给 Win32；RT 快照
  入口仍可用于视觉验收。
> **2026-09-14 稳定发布基线**：正式透明展示固定为同步 RGBA32 → 预乘 BGRA 的 Win32 分层窗口路径，45 FPS 输出。`NativeLive2DOverlay` 只在模型尺寸变化时重建像素缓冲，不使用 `AsyncGPUReadback`；首次可见与失败诊断会记录矩形、帧率、最后成功提交和失败原因。

> **2026-09-17 拖动焦点重建修复**：原生模型覆盖窗在局部 RT 尺寸变化时重建，曾使 Unity 主窗短暂失焦并让 `DragHandler` 直接丢弃正在进行的拖动。根因修复在 `UpdateOverlayFraming()`：`DesktopPet.isDragging` 为真时固定当前 RT 尺寸，鼠标松开后再按最新 Bounds 重建原生覆盖窗；不再依赖不稳定的前台窗口归属判断。Quick、EditMode（219 通过、1 项既有忽略、0 失败）和临时播放器完整构建已通过，人工复测确认连续拖动及松手后的再次抓取均正常。

> **2026-12-01 待机点头抑制、转向落脚与双马尾背向防穿模**：
> - `MotionMatchingProvider`：预计算 Idle 均值参考姿态，Idle 期间对 `Head`/`Neck` 叠加 `0.88` 稳定权重，并在循环回卷边界（`next != _row && next != _row + 1`）触发惯性化，消除 44 帧待机切片每 0.73s 约 8.26° 的周期性点头；`MicroLifeLayer` 呼吸为 `Neck` 叠加 `0.55` 反向俯仰补偿，避免胸腔起伏带动头部上下点动。
> - 转向落脚：`MotionMatchingProvider` 在 `Left`/`Right` 转向及原地转向期间禁止 `FootContact == 0` 双脚离地飘动帧（保留上一支撑脚），原地转向适度收敛腿部大步幅（`0.38` 朝 Idle 参考收拢）；`ActionChunkBridge.SupportFoot` 提高踝部旋转锁定权重至 `0.68`；`MotionBrainProfile.asset` 同步收敛 `turnSpeed=68`、`turnAcceleration=240`、`authoredYawWeight=0.62`、`doubleSupportTurn=0.08`、`turningTranslation=0.05`、`maxFootCorrection=0.095`。
> - 双马尾防穿模：`FuXuanSpringBone` 在保留裙摆/宽袖/飘带蓬松参数不变的前提下，为 `twintail` 扩展腿部碰撞护栏并恢复身体/上臂完整半径，同时基于着装态校准胸腔背向平面守卫（`ProjectTwintailBehindChest`），防止急转时双马尾穿入胸前与手臂。
> - 验证：静默后台 `build.ps1 -RunTests` 全量 EditMode 477 项通过（473 通过 / 0 失败 / 4 既有跳过），含新增 3 项回归用例 `IdleMotionMatchingSuppressesContinuousHeadNodding`、`InPlaceTurnMaintainsGroundedFootContactWithoutDoubleFlight`、`TwintailSpringBoneStaysBehindChestDuringSharpTurns`。

> **2026-12-01 阶段 2 番剧级 3D 着色器升级**：
> - `FuXuanAnimeToon.shader` / `FuXuanAnimeHair.shader`：将 `_ToonRampTex` 采样由单像素 `(0.5, 0.06)` 升级为完整 1D 垂直阶调曲线，并在赛璐璐明暗交界叠加暖粉次表面过渡带（SSS terminator）；脸部柔光改用视角空间（`vn`）球面柔光，消除转身/拖拽倾角下的 3D 脸影漂移；轮廓边缘光改为受主光调制的方向性亮侧边缘光；`_EyeGlow` 新增随视角微移的番剧瞳孔高光（Eye Catchlight）。
> - `FuXuanAnimeToonTransparent.shader`：补齐与主着色器一致的相机英雄光权重（0.65），保持半透明衣纱/睫毛受光连贯。
> - 验证：无头 EditMode 全量 477 项通过（473 通过 / 0 失败 / 4 既有跳过），着色器零编译报错/警告。

> **2026-12-02 N3 神经动作小脑桌面开箱可用（Track B）**：
> - `NeuralActionChunkSource`：新增 `UseExplicitTurnRate` 区分审计模式与正常桌面运行；正常运行时按 `DeltaAngle(Current.Yaw, intent.Facing)` 生成转向角速度（偏差 `> 6°` 走平滑转向，对齐后走直走航向修正），并将神经姿态混合权重由 `0.75` 提升至 `0.92`（故障或非自治权威时仍即时回退 M4）。
> - `Model3DRenderer.V1`：`ResolveNeuralModelDirectory()` 按 `{DataRoot}/MotionModel` → `{Application.dataPath}/MotionModel` 顺序解析模型包，随包预置已验 `v6_heading`（`fuxuan_cfm_v1.onnx` + `model_manifest.json`）至 `Build/DesktopPet_Data/MotionModel/`，并暴露 `IsNeuralMotionActive` / `IsNeuralMotionLoading` / `HasNeuralMotionModel` 供 UI 读取。
> - `RightPanel.SubPanels`：设置面板新增一键 **`🧠 动作小脑: 神经(开) / 经典M4`** 切换按钮（兼容外置窗点击热区）。
> - 验证：无头 `.\build.ps1 -RunTests` 全量 EditMode 通过（`failed=0`），静默增量 `.\build.ps1` 构建成功（`[BuildScript] 构建完成: Succeeded`，`Assembly-CSharp.dll` 已更新）。

> **2026-12-03 Level A 回眸回应视觉标杆与隔离双尺幅采样入口**：
> - `LookBackRefSpec.json` 定义隔离场景的侧前观察目标和三秒参考演出。视线先转，局部头肩姿态保持一拍，随后回身颔首及单侧手腕收势。标杆层通过 `BodyPoseCommit` 提交姿态，用同一权重过渡眼神和常规头肩注视。
> - `.test_mode` 下用 `@@sim:m2:lookback:desktop|closeup` 准备两种比例，`observe` 注入固定的侧前观察目标。普通 F8 播放现行回应，先执行 `arm` 再按 F8 则从同一观察起点接入回眸。原有 `ref|interrupt|stop` 调试命令可单独使用。关键帧在姿态提交和相机渲染后保存，日志包含采样时间、根朝向、实际眼球角度及窗口构图。
> - 同一个 `ControlEpoch` 内再次 F8 时，旧台词交接与参考姿态淡出分别执行，肩领抓取保持立即让位。隔离 Player 实测了首呼、二次 F8、模拟肩领抓取和恢复。EditMode 共 480 项，476 通过、0 失败、4 既定跳过，独立输出目录 Player 构建通过。

> **2026-12-03 回身支撑脚翻转修复**：同一回身轨迹的回归用例中，站定动作样本双脚倾角为 0°，旧锁地缓存使右脚仍倾斜 86.2°。M4 支撑层保留平面落脚点，用实际根朝向变化补偿单脚支撑的转动，双脚承重时平滑交还朝向。鞋底俯仰与侧倾沿用动作样本，承重时按 `maxPlantedSoleTilt` 限制异常翻折。左右观察转回均有回归用例。

### 3D Phase 0 屏内巡航与走位相位（2026-12-03）

- 日常边缘任务和定时走位以角色中心为基准，在视觉裁切线内预留半个交互窗口宽度。意外落在安全区外时，沿现有走位管线返回，根位移逐步推进。M3 探针显式设置 `HasPeekIntent` 后可行至配置的越界深度。
- 桌面走位由 M4 同步提供根位移、朝向、骨盆、腿部和支撑标签，移动期间的摆臂也沿用同一动作相位。神经层继续提供脊柱、颈部、头部及稳定待机的肩臂表现，预测块耗尽时平滑退出。脚底锁定以实际施加到桌面的横向位移更新。
- 验证包含左右边缘停步、越界返回、显式 M3 越界和左右神经走停。EditMode 共 489 项，485 通过、0 失败、4 跳过，Windows Player 完整构建通过。

### 3D 生理学运动协同与 Laban Effort 表现层（2026-12-03）

- **皮层 Effort 与基底核门控**（`MotionEffortProfile.cs` / `CompanionUtility.cs`）：基于 `CompanionDrives` 与活动态实时评估 4 维 `LabanEffort`（Weight / Sustain / Directness / Boundness）与 `BasalGangliaGate`（动态释放或收束 Contrapposto 重心偏移、上肢协同、手指协同与抓取护身门控）。
- **手部协同与支撑适配**（`MotionSynergyLayer.cs`，`Order=10`）：五种基础手型保留各自的弯曲轮廓。坐姿搭腿或扶边、站姿抬手靠近下颌或扶肘时，`PerchPoseSource` 用手臂求解的目标发布左右手各自的视觉支撑面。掌面沿手腕轴逐渐转向支撑面，四根手指分别按空间调整弯曲，拇指随支撑收放。离开支撑、起身或被抓取时平滑释放。支撑面用于姿态表现，接触力仍需独立的物理求解。
- **抬手轨迹生成**（`HandReachPrior.cs`）：坐姿和站姿的自然抬手查看，根据身体当前手位和意图落点计算路径。路径变化从 StayStill 真人动捕的手腕轨迹拟合，每次进入动作固定一次采样，路径在接近起点和落点时收敛。响应接管继续走已有的姿态让位。拟合入口为 `motion_gen/train_hand_reach.py`，导出的 `Resources/M4/HandReachPrior.json` 仅保存统计参数。保留验证集上平均弧线未优于直达，因此本版保持直达基线并使用已拟合的两种连续变化方向。该资产缺失或校验失败时恢复直达。
- **站姿手部放松**：`PerchPoseSource` 以肩位、臂长和重力方向求解站姿休息手位，抬手查看从这个位置启动。手掌方向以当前前臂为基准限制弯折。`MotionSynergyLayer` 根据每只手相对骨盆和胸腔的高度，在贴身放松与抬手表达之间过渡。手抬起来时掌面逐渐转向脸侧，拇指和四指放松展开。
- **错峰起承与非周期节律**（`PerchPoseSource.cs`）：改用头→躯干→臂→腕分部位错峰（`StaggerWeight` + 4% 远端微过冲）与非周期停顿呼吸包络。
- **V3 课程清单管线**（`motion_gen/curation/build_v3_synergy_manifest.py`）：按 `Freezing -> Releasing` 课程阶段导出含 `LabanEffort` 与 V2 重叠标记的 `v3-synergy-curriculum-v1` 清单（`research=18`, `publishable=4`）。
- **验证**：EditMode 全量 `535 total / 531 passed / 0 failed / 4 skipped`（含 `MotionSynergyTests` 4/4），Windows Player 增量构建 `Succeeded`（`Assembly-CSharp.dll` 已更新）。
