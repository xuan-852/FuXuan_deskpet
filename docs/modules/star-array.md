# 手上星辰 · 星阵布阵（StarArray）

> **当前状态**：独立研究分支 `research/star-array-swarm` 验证切片。**未合入 `main`，未接入正式默认入口与生产 `Build/`**。
> 相关顶层约束：[`AGENT_CONSTRAINTS.md`](../governance/AGENT_CONSTRAINTS.md)、[六大系统顶层北极星](../decisions/2026-12-02-six-systems-northstar-and-acceptance.md)、[具身桌面生命体长期愿景](../decisions/2026-12-10-embodied-physical-life-vision.md)。

## 一、作用

让符玄在桌面用「光尘编队」表演手上星辰，而不是让 8B 模型逐点编造坐标，也不是播放固定时间轴动画：

- **8 种确定性阵型**（`StarMotif`）：太卜八卦星盘、星轨陀螺环、鹤形星官、太清双旋涡、法相星塔、天河织锦、星络图、凝星托环。
- **太卜八卦星盘的结构巧思**：采用经典先天八卦序 `乾兑离震 坤艮坎巽`（bit2=上爻）；卦爻沿圆周切线环绕排布（上爻在外、下爻在内），阳爻实连、阴爻中留断口；外围 64 刻度星环、28 内环星圈、八宫守星八边形与八芒放射星枢分别缓慢反向旋转，而卦爻本身固定在 Group 0 保持直立可读。
- **与车削实体造物分离**：`StarMaking`/`PalmStudy` 负责掌心几何物体的构造与打磨；本模块负责数百光点「无人机群」的阵型、变阵、涟漪与凝星核。光尘不假装成物理实体，凝星核显形同样受真实手掌支撑门控。
- **核心红线：不造假演**。星阵展开与蓄星进度由 `BodyPoseCommit` 之后已提交骨架的实测手部状态驱动，手没抬只蓄星、起势中途撤手作废、布阵中撤手停推、遮挡冻结不补演。

## 二、架构

### 1. 代码分层

| 文件 | 职责 | 关键边界 |
|---|---|---|
| `Assets/Scripts/StarArray/StarArrayContracts.cs` | 命令/相位/配色契约、数值与动作白名单校验、目标粒子数、阵心安全锚点 `ComputeSafeAnchor` | 纯数据；8B 只能提议有界离散枚举与档位，不携带脚本/坐标列表 |
| `Assets/Scripts/StarArray/StarFormationLibrary.cs` | 8 阵型确定性采样（自包含 `Rng`，不污染 `UnityEngine.Random`），`Edges`（连线+流光珠）与 `BarEdges`（卦爻/圆环实光带） | 同 `(motif, count, seed)` 输出完全一致；局部归一化坐标 |
| `Assets/Scripts/StarArray/StarArraySwarmEngine.cs` | 粒子飞控与相位状态机、曲率弧线飞行、硬限速 `cap` 防瞬移、指尖近场排斥与 `touch` 星波涟漪、epoch 抢占 | 纯 C# 零 GameObject、零每帧 GC、无文件网络访问 |
| `Assets/Scripts/StarArray/StarArrayRenderer.cs` | 单动态 Mesh（`UInt32` 索引）合批：平亮核光晕贴图星点 + 十字星芒 + 彗尾 + 实光爻带 + 星官连线与流光珠 + 外层八面星晶与亮核 | 挂 `FuXuan3DDefaults.ModelLayer`（Layer 30），由角色相机 `_overlayCamera` 拍摄；仅用构建内置 `Sprites/Default` |
| `Assets/Scripts/Model3DRenderer.StarArray.cs` | 隔离宿主 `StarArrayHost : IPoseLayer`（`Order = 14`）：读 `array.json` 写 `stage.txt` 四列回执、写 `star-array-telemetry.csv`；在 `ApplyPose` 内经 `SolveTwoBone` 给左手托掌支撑与右手指挥轨迹、头颈微转向 | 所有手部位姿只经 `BodyPoseCommit` 收口，不直接改 Transform |
| 挂载钩子 | `Model3DRenderer.M17.cs`（`InitializeM17` 中 `AttachStarArrayStage()`）、`Model3DRenderer.cs`（`TickStarArray(dt)` 与 `DisposeStarArray()`） | 各仅一行调用，无侵入主决策逻辑 |
| `Assets/Editor/Tests/StarArrayTests.cs` | 10 个 EditMode 测试覆盖阵型确定性/边界/seed 敏感性、非法命令拒绝、未抬手不散、撤手作废与停推、30 分钟遮挡零推进零位移、变阵平滑与跨实例确定性、epoch 抢占拒旧 epoch 高 seq、指尖排斥恢复、凝星支撑门控、避头胸锚点 | 不触碰真实文件/窗口/工具 |

### 2. 相位与真实手部门控

| 相位 | 进入与退出条件 | 手未投入 / 遮挡 / 抢占行为 |
|---|---|---|
| `Idle` | 初始态；收阵或凝星散尽后回此 | 光尘不可见，无残留粒子 |
| `Kindling` | `weave` 指令受理后进入，光尘在掌心小范围盘旋 | 仅 `Engaged`（左手抬起、在胸前净空区且手层有效）时 `KindleCharge` 增长（`+0.92/s`）；手未抬只原地蓄星。`kindleStarted` 后撤手超 0.32s 且未蓄满 → 判作废转 `Releasing` 并累计 `WithdrawalAbortedCount` |
| `Weaving` | `KindleCharge` 到 1 自动转入，或驻留/凝星中再发 `weave` 原地变阵 | 仅 `Engaged` 且 `Visible` 时 `weaveClock` 推进；布阵中途撤手进度保持、粒子悬停当前位置，手回来继续，不按时钟偷跑 |
| `Sustaining` | `Weaving` 进度到 1 | 缓慢自转、约 0.55Hz 径向呼吸波；右手食指实测位置在 11.5cm 内产生近场排斥（撤指后弹回阵位）；`touch` 发径向星波脉冲 |
| `Condensing` | `condense` 指令 | 阵心收拢到掌上方 0.11m，`CoreReveal` 仅在 `Engaged` 时增长（`+0.72/s`），撤手则以 `-0.65/s` 消散——无支撑凝不成星核 |
| `Releasing` / `Preempted` | `release`/`cancel`/`clear` 指令，或 `ControlEpoch` 变化 | 光尘向掌心回拢并渐隐；`ControlEpoch` 变化立即 `PreemptCount++` 并拒收旧 epoch（哪怕高 seq）与错误 `basis` 包 |

统一保护条件（在宿主 `Tick` 与 `ApplyPose` 双重执行）：
- `busy`（`Authority != Autonomous`、用户对话/拖拽、`_motion.HasPhysicalControl`）时停止读新指令、画面按遮挡冻结、IK 权重平滑退零让权；恢复后非剧本补演。
- `Visible == false`（`LifeHidden` 或绘制矩形无效）时引擎整步不推进时间、位置、速度或相位。
- 单粒子单步位移有硬上限（`maxMoteStep` 遥测可核对），遮挡重开不会瞬移补演。

### 3. 阵心安全锚点与姿态配合

`ComputeSafeAnchor` 在实测胸/头与平滑掌心之间插值后强制两条净空约束：
1. 阵心横向相对实测头部距离 `≥ worldRadius + 0.085m`（星阵外缘不压脸）；
2. 深度方向保持在胸口/头部最前方平面至少 `0.30m + 0.35*worldRadius` 之前，避免穿胸。

左掌托举目标为胸前偏左抬起、掌心向上内收（沿用已验证 `PalmStudy` 的掌面朝向约定），星盘悬于托掌上方偏外侧；右手指挥轨迹在布阵相位与 `WeaveProgress` 耦合（布阵停则手停），驻留期沿星盘内缘慢速划弧。

### 4. 隔离挂载门槛与 IPC

必须同时满足（编译期 `FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR`）：
1. 环境变量 `FX_STAR_ARRAY=1`；
2. `DataPathConfig.IsTestMode == true`（含 `.test_mode`）；
3. `FX_STAR_ARRAY_DIR` 全路径与 `DailyMotion.Profile`（`FU_XUAN_DATA`）完全一致，且以 `E:\FuXuanLab\scratch\` 开头、路径各级无重解析点；
4. 未设置 `FX_STARMAKING`（避免 `StarView` 同名占用 `stage.txt` / 同一输入目录）。

协议：写 `array.json`（临时文件 `os.replace` 原子替换）→ 字段 `seq/epoch/stamp/basis/action/motif/palette/density/radiusScale/spinRate/seed/holdHandBack`。`stamp` 必须在当前 UTC `ms-3000..ms+300`（防陈旧文件，不作编舞时钟；因此必须在引擎主循环已开始 `Tick` 后再发首包）。回执 `stage.txt` 为 `"{epoch} {seq} {revision} {STATUS}"`（`READY / OK / STALE / STALE_EPOCH / WRONG_BASE / BUSY / RESUME / PREEMPT`）。遥测 `star-array-telemetry.csv` 每 0.1s 一行，记录相位、蓄星、布阵、核显形、分散度、最大步长、实测掌心相对胸口的偏移与 `engaged` 标志。

## 三、迭代与已验证证据

### 1. EditMode（已验证）

- 命令：`run_unity_tests.py --max-cores 12 --restore-known-dirt`（底层 `build.ps1 -RunTests`）。
- 最新 XML 时间：`2026-12-26 05:37:48`；结果 `total=1225, passed=1221, failed=0, skipped=4`，新增 `StarArrayTests` 10 个用例全部通过（其中 4 个跳过均为仓库原有环境相关跳过：Everything CLI / 默认目录回退）。
- 基线口径说明：当前分支非星阵既有 Editor 用例为 1215 个（`1211 passed + 4 skipped`）。

### 2. 隔离 FX_DAILY Player 实机录像（已验证）

构建方式：本分支 `build.ps1 -OutputDir E:\FuXuanLab\scratch\20261226-star-array-swarm\player -MaxCores 12`（`FU_XUAN_BUILD_DAILY=1`，`[OK] Build succeeded!` 耗时 `01:30`），`Motion/` 运行时取自与 `M13Link.cs` SHA256 清单匹配的同日 `20261226-trinity-verify` 构建副本。每段场景在**不可切换的私有 Windows 桌面**启动 `FuXuan.exe`（`.test_mode`、独立 `FU_XUAN_DATA` 账户、`FU_XUAN_NO_CLOUD=1`），由 `LifeCapture` 采集原生角色图层 `life.bin`（录满自动正常退出，零外部窗口干预），再以真实时间戳合成 30fps MP4，并导出 6 格原生 1:1 无缩放展示图（已逐张人工实看核对）。所有下发指令回执均为 `OK`，`preempts=0`。

| 场景 | 时长 / 样本 / 最大帧间隔 | 指令序列（全部 OK） | 实测证据要点 |
|---|---|---|---|
| `t1_bagua`（八卦开阵） | 28.0s / 808 帧 / 71.3ms | `weave(八卦,青金)` → `touch` → `release` | 掌心蓄星满后展开至 `weave=1.0`、`spread≈0.178m`；左掌托举最高相对胸口 `+0.037m`；驻留清晰，收阵回 `Idle` 且 `spread=0` |
| `t2_morph`（平滑变阵） | 32.0s / 904 帧 / 102.2ms | `weave(鹤形)` → `weave(星轨环)` → `weave(天河织锦,星紫)` | 三次原地变阵全部 `OK`，无撤阵重来；仙鹤展翅+金骨架、三维陀螺环、经纬织锦三种形态 1:1 帧均可辨认 |
| `t3_condense`（众星凝物） | 27.0s / 791 帧 / 72.8ms | `weave(星轨环,金朱)` → `condense` → `release` | 光尘收拢至掌心上方托环，`CoreReveal` 达 `1.0`（单帧外星晶在原生小窗口下偏小，主视觉为金朱托环收拢） |
| `t4_holdback`（阻断反例） | 30.0s / 867 帧 / 87.8ms | `weave(holdHandBack=true)` → 解除阻断 `weave(false)` → `release` | **手未抬时绝不展开**：阻断 79 行采样（约 7.9s）内左掌相对胸口高度 `palmDy` 稳定在 `-0.299~-0.292m`、`eng=0`、`kindle` 恒 0、`weave` 恒 0、光尘仅聚一小团低分散星云（`spread≈0.041m`）；解除后左掌升至 `palmDy≈-0.029m`、`eng=1`，蓄星与布阵随即推进至驻留 |

证据文件位置（均在 scratch 下，默认 7 天清理）：
- 根目录：`E:\FuXuanLab\scratch\20261226-star-array-swarm\`（含 `MANIFEST.json`）
- 四段原速视频：`run-<场景>\<场景>.mp4`；原生 1:1 六格图：`run-<场景>\<场景>-hero.png`；16 格接触表：`run-<场景>\<场景>-sheet.png`；逐行遥测：`run-<场景>\star-array-telemetry.csv`；回执摘要：`run-<场景>\<场景>-summary.json`。

## 四、注意

1. **与北极星的对应关系**：主对应第 1 条「动漫番剧级的表现力，非动画播放器」（无预烘焙动作片段，飞控与手位实时闭环）与第 2 条「轻盈清雅」（青金/金朱/星紫三套低饱和古典星色，呼吸频率克制不频闪）；骨骼只依赖标准 `HumanBodyBones`（胸/头/手/指），不绑定特定 3D 网格，符合第 6 条 Humanoid 解耦方向，但尚未在其他 VRM 角色包上实机验证。
2. **尚未接入的内容**：未接 8B 离散布阵导演（目前由外部脚本/指令文件直接下发离散参数）；未接真实聊天前端按钮、语音意图或小红车/壁纸前端；未做第三方盲评。
3. **对照实验的诚实边界**：`holdHandBack=true` 是**明确标注的手位阻断注入**（IK 左臂权重置 0），用来反证「进度由真实手位门控而非定时器」。它不是自然键鼠打断；原生鼠标点击/键盘抢占下的实机表现尚未在本线单独录制。
4. **隔离 Player ≠ 正式版**：本线录像均来自 scratch 下独立 `FX_DAILY` Player 构建、独立测试账户（`.test_mode` + 禁云端 + 私有 Windows 桌面录制，录完自动退出），未碰生产 `Build/`、生产记忆或桌面真实窗口。录像保存在 scratch 目录，会随每日过期清理任务在默认 7 天后清除；长期展示需另行拷贝归档。
