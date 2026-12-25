# R04 · MotionBricks 能否自然坐下再起身

> **调查口径**：**离线 ONNX 原始推理探测（`correct=False`）+ 现有协议/门控只读审查**，**非** Unity Player 实机验收，**非**物理动力学闭环验证。
> **红线遵守**：未修改任何既有代码、未改 `Motion/` 安装、未烘焙坐姿、未做根骨吸附或离线 IK 回退、未加训、未上云、未触碰生产数据或默认入口。

---

## 1. 一句话结论

**现有 `MotionBricks` 底层模型（`mmm_v6_soma_fp32.onnx`）在“显式给出完整 30 关节目标姿势”的前提下，运动学上能生成平滑的站立卸力、后倾、坐下、短时静坐、起身并续接行走；但它在生产中**尚不能**自然自主“靠上去/坐下来”，原因分属三层：**
1. **接口与硬门控缺失（可明确修复/边界清晰）**：`worker.py` / `M13Link` 无 `sit`/`lean`/`rest` 指令、强制 `bend`/`incline` 须伴随 `reach > 0`、`m18_motion.guide()` 的初始方向参数 `forward = 0.78 + 0.25 * depth` 在 `depth = -1` 时仍为 `0.53`（**注意**：后续仍经 `overhead_mix`/`near` 扣减、`ray` 归一化与 `reach` 混合，**不是**实际腕部最小前伸，也**不是** P8 悬空双手唯一成因，但仍是显著的上游前伸偏置）、`condition()` 最大下蹲仅 `0.045 m`、`shiftMetres` 上限 `±0.05 m`、`worker.py:286-290` 在 `body` 或 `releasing` 条件下按**全序列最大脚踝高度偏差 × `STAGE_SCALE`** 执行 `25 mm` 门控。
2. **模型自身缺因果支撑与物理语义（硬能力边界）**：仅降低骨盆高度（`P4a`、`has_local_poses=0`）**不会**自发屈膝坐下，反而将直腿捅穿地板 **`-0.43 m`** 且仍虚报脚接触置信度 **`~1.0`**；模型输出**完全没有臀部/大腿/手/背部接触通道**，也不感知真实支撑面、重力或反作用力。
3. **接入与反馈链路丢失（接入层缺口）**：`M17Backend.cs` 将 `Current.FootContact` 硬置为 `0`，只向 Unity 暴露 `RootPosition | LinearVelocity`，`RestingPrefix` 仅接受安静站姿重入；**无任何“实际是否靠上/坐稳”的观测回执**。

> **红线提示（`AGENT_CONSTRAINTS.md` §2–§3）**：`P4b/P4c/P5` 仅证明底层 ONNX 图存在“无物理支撑的运动学坐姿插值能力”；**绝不等同于**通过物理门禁一/门禁二。严禁把预制目标坐姿塞回 `worker.py` 冒充日用“坐下”，真坐/靠仍须走物理研究线闭环验证。

---

## 2. 模型、输入版本与复现命令

- **探测脚本**：[rest_capability_probe.py](../../scripts/motion/rest_capability_probe.py)（只读，不改动任何现有文件）
- **只读运行时**：`E:\FuXuanLab\scratch\20261222-reverie-r37\P6\Motion`（已核对 `m18_motion_body.py`、`worker.py`、`stance.json` SHA256 与 `M13Link.cs` 锁定摘要完全一致）
  - `m18_motion_body.py`: `2381E234B19EF9953CEF91906CFF75154700D2AA71B18F210ABD3C3C43AF60F6`
  - `worker.py`: `1366292DF1E0F4F7A5EAD2BC5415050DFD869D69AB72175BCE20EEF5AE125E93`
  - `stance.json`: `6CFF6D0128028F61E5021C18242B2CD291A718C14382564A8D0569F2A2F022C2`
- **ONNX 模型**：`motionbricks/motionbricks/assets/onnx/soma/mmm_v6_soma_fp32.onnx`（`SHA256: 856419dc72aeb14e591eebf4dd0ea05734a2506ddb00bcd39dd6dac2ad60f4fb`）
- **运行环境**：内置 Python `3.13.14` (`-ISBu`)、`numpy 2.3.1`、`scipy 1.17.1`、`onnxruntime 1.32.0` (`CPUExecutionProvider`)，`STAGE_SCALE = 0.811783433`
- **复现命令**：
  ```powershell
  $m = "E:\FuXuanLab\scratch\20261222-reverie-r37\P6\Motion"
  $out = "E:\FuXuanLab\scratch\20261223-workshop-r04"
  & "$m\python\python.exe" -ISBu scripts\motion\rest_capability_probe.py --motion-root $m --out $out
  ```
- **完整原始报告**：`E:\FuXuanLab\scratch\20261223-workshop-r04\probe_report.json`（含 `MANIFEST.json`）

---

## 3. 通道与协议/门控只读审查

### 3.1 ONNX 图张量规格（`soma_n1.json`）
- **输入（7 个）**：`global_root_values [1,8,5]`、`has_global_root_values [1,8]`、`local_root_values [1,8,4]`、`has_local_root_values [1,8]`、`local_poses [1,8,267]`、`has_local_poses [1,8]`、`allowed_pred_num_tokens [1,11]`（30 关节，4 帧上下文 + 1–4 帧目标）。
- **输出（2 个）**：`pred_global_motions [1,64,366]`（末 4 维仅含左跟/左趾/右跟/右趾 **4 个预测脚接触置信度**）、`pred_num_tokens [1]`。
- **缺失通道**：无座面/靠面几何输入、无外力/重力支撑输入、无臀部/大腿/手/背部接触输出。

### 3.2 `worker.py` / `m18_motion*.py` / `guard47.py` / `M17Backend.cs` 阻断实测

| 检查项 | 归类 | 实际结果 / 硬代码位置 |
| --- | --- | --- |
| `op="sit"` / `op="lean"` / `op="rest"` | **接口缺失** | 均被 `worker.py:35` 拒绝：`ValueError: op`（仅许 `walk/stop/arrive/face/hold`） |
| `bend=0.5, reach=0` / `incline=0.3, reach=0` | **接口缺失** | 被 `worker.py:66` 拒绝：`ValueError: whole-body condition requires reach` |
| `shiftMetres=0.10` | **接口缺失** | 被 `worker.py:44` 拒绝：`ValueError: stance`（限制 `[-0.05, +0.05] m`） |
| `brace=0.5, pair=0` | **接口缺失** | 被 `worker.py:64` 拒绝：`ValueError: arm support requires a paired condition` |
| **P8 `Compose` 腕部前抬偏置** | **接口/参数偏置（非唯一成因）** | `m18_motion.py:51` 初始方向参数 `forward = 0.78 + 0.25 * depth`（`depth=-1` 时为 `0.53`），后续还会经过 `overhead_mix`（line 67）、`near` 扣减（line 83）、`ray` 归一化（line 119）与 `reach` 混合（line 120），**不能当作实际最小前伸或唯一成因**；P8 `Compose` 参数组合下实测相对肩部舞台坐标：自然垂臂 `fwd=[0.108, 0.109] m, down=[-0.427, -0.428] m`，`Compose` 目标 `fwd=[0.178, 0.152] m, down=[-0.274, -0.325] m`（叠加 `worker.py` 要求 `bend/incline` 必带 `reach>0` 与模型先验共同作用）。 |
| 下蹲深度上限 | **接口缺失** | `m18_motion_body.py:148`：`down = 0.045 * bend**2`，最大仅 **`4.5 cm`**（远不足坐姿 `38–46 cm`） |
| 脚踝高度误差门控 | **硬门控（全序列）** | `worker.py:286-290`：**仅在 `body`（`bend` 或 `incline` 非零）或 `releasing` 条件下**检查 `max_t(|feet[t, [24,28], 1] - target_feet_y|) * STAGE_SCALE <= 0.025 m`（`25 mm`）；非该条件直接返回 `0.`。 |
| 低骨盆折叠保护 | **硬门控** | `guard47.py:102`：`hips.y < 0.40 m` 持续 3 帧触发 `collapsed_or_inverted` 否决 |
| 脚接触信号回传 | **接入失败/丢弃** | `M17Backend.cs:300`：`Current.FootContact = 0`（连 4 维预测脚接触也被丢弃）；`Capabilities` 仅 `RootPosition \| LinearVelocity` |
| 恢复重入前提 | **接入限制** | `M17Backend.cs:212`（`RestingPrefix`）：要求中断恢复时为安静站姿（水平位移 `<= 18 mm`、偏航 `<= 7°`） |

---

## 4. 十组离线原始 ONNX 探测结果（`correct=False`，CPU `CPUExecutionProvider`）

> **指标口径并列说明**：
> - **末帧偏差（`end_mm`）**：`max(|p[-1, [24,28], 1] - target_p[[24,28], 1]|) * STAGE_SCALE * 1000`（仅反映收敛终点）。
> - **全序列最大偏差（`seq_max_mm @帧`）**：`max_t(|p[t, [24,28], 1] - target_p[[24,28], 1]|) * STAGE_SCALE * 1000`（严格对齐 `worker.py:286-290` 在 `body` 或 `releasing` 条件下的 `25 mm` 门控口径；若请求非 `body`/`releasing`，`worker.py` 该函数返回 `0.`）。

| 探测项 | 耗时(ms) | 帧数/时长 | `audit` | `hips_y` (m) | 膝角起→止 (°) | 腕前伸/下垂 (舞台 m) | 末帧 `end_mm` (25mm) | 全序列 `seq_max_mm` (`worker` 25mm 门) | 结论 |
| --- | ---: | ---: | :---: | --- | --- | --- | --- | --- | --- |
| `P1_neutral_stay`（基准站） | 33.4 | 46 / 1.50s | ✅ | `1.004 → 1.000` | `5.5,4.5 → 6.4,6.7` | `fwd 0.099,0.109` / `dn -0.417,-0.418` | `1.60` / ✅ | `4.23 @f27` / ✅ | 稳定站立基线 |
| `P2a_p8_compose_condition`（现状 `Compose`） | 31.7 | 46 / 1.50s | ✅ | `1.004 → 0.993` | `5.4,4.4 → 14.2,14.5` | **`fwd 0.157,0.149` / `dn -0.262,-0.329`** | `5.35` / ✅ | `6.54 @f27` / ✅ | 复现 P8 前臂抬高悬停（输入偏置+无 `reach` 禁令共同作用） |
| `P2b_stand_unload_hanging`（直给垂臂卸力） | 31.6 | 46 / 1.50s | ✅ | `1.004 → 0.989` | `5.4,4.5 → 7.5,7.9` | **`fwd 0.106,0.112` / `dn -0.413,-0.415`** | `10.78` / ✅ | **`21.55 @f0` / ✅** | **保留可行离线结论**：模型可做垂臂+偏胯卸力站姿 |
| `P3_stand_lean_18deg`（后倾 `18°`） | 31.9 | 46 / 1.50s | ✅ | `1.003 → 0.995` | `5.3,4.4 → 7.1,7.2` | `fwd 0.225,0.224` / `dn -0.367,-0.370` | `3.95` / ✅ | `6.42 @f28` / ✅ | 模型可倾身，仍缺靠面支撑反馈 |
| **`P4a_sit_root_only_drop38cm`（仅降骨盆）** | 31.0 | 58 / 1.90s | **❌ `below_floor`** | `1.007 → 0.504 → 0.615` | **`5.6,4.5 → 7.3,7.8`** | `fwd 0.072,0.082` / `dn -0.430,-0.431` | `5.23` / ✅（假过） | **`312.28 @f0` / ❌** | **明确负结论**：直腿穿地 `-0.431 m` 且脚接触虚报 `0.99+` |
| `P4b_sit_full_drop38cm`（全关节坐姿输入） | 33.0 | 58 / 1.90s | ✅ | `1.005 → 0.651` | `6.0,5.1 → 88.5,93.6` | `fwd 0.098,0.094` / `dn -0.415,-0.422` | `28.23` / ❌ | `28.34 @f51` / ❌ | 运动学轨迹平滑，**双口径均超 `25 mm` 门** |
| **`P4c_sit_full_drop46cm`（深坐 `-0.46 m`）** | 32.5 | 58 / 1.90s | ✅ | `1.007 → 0.594` | `5.2,4.2 → 89.8,94.1` | `fwd 0.101,0.096` / `dn -0.417,-0.424` | `14.93` / ✅ | **`56.23 @f0` / ❌（翻转！）** | **结论翻转**：末帧虽过，但按 `worker.py:286-290` 全序列最大偏差超 `25 mm`（若接进 `body`/`releasing` 会被拒；主因起始脚高与深坐查询目标脚高差约 `56 mm`） |
| `P5_sit_hold_2s`（坐姿停留 `1.9 s`） | 32.5 | 58 / 1.90s | ✅ | `0.626 → 0.636 → 0.627` | `88.5,92.9 → 88.8,90.9` | `fwd 0.094,0.095` / `dn -0.419,-0.424` | `25.38` / ❌ | `25.38 @f57` / ❌ | 短时稳（漂移 `1.1 cm`），**双口径均略超 `25 mm` 门** |
| `P6a_sit_to_stand`（坐→站起身） | 33.1 | 58 / 1.90s | ✅ | `0.628 → 1.003` | `91.6,96.4 → 7.8,7.9` | `fwd 0.103,0.111` / `dn -0.412,-0.418` | `0.49` / ✅ | `8.34 @f4` / ✅ | 运动学起身顺滑，双口径均过门 |
| `P6b_stand_to_walk`（起身→迈步） | 33.0 | 50 / 1.63s | ✅ | `1.004 → 0.975 → 1.053` | `8.8,10.0 → 11.8,15.2` | `fwd 0.049,0.069` / `dn -0.415,-0.414` | `51.28` / 不适用 | `71.23 @f39` / 不适用 | 步行抬脚预期偏差，`worker` 仅在 `body`/`releasing` 启用脚踝门 |

---

## 5. 可行项 vs. 缺失项（供 `R05` 与 `R06` 分流）

### 立即可行（不违红线、不加训、仅修接口）
- **站立真垂臂卸力（`R05` 直接突破口）**：`P2b` 证明模型本身**完全能**输出双臂垂落（`down = -0.413 m`）、骨盆微移/软膝的放松站姿，且通过 `guard47.audit` 及**末帧（`10.78 mm`）和全序列（`21.55 mm`）两项 `25 mm` 脚踝门控**（耗时仅 `31.6 ms`）。后续须同时评估 `guide()` 方向偏置、混合/归一化及 `worker.py` 强制 `reach > 0` 约束，允许无前伸的卸力站姿通道。

### 明确阻断 / 缺失（严禁假坐姿绕过）
- **无物理支撑感知的“自发坐下/后靠”**：`P4a` 证明仅靠降骨盆高度会让直腿穿地 **`-0.43 m`** 且虚报 `foot_contact ~ 1.0`；
- **无臀部/背部/手部接触信号与反作用力**：`P4b/P4c/P5` 虽能插值出运动学坐姿，但**无法判断有没有真坐到边沿、会不会悬空穿模、撤掉椅边会不会失衡**；
- **`worker.py` / `M17Backend` 接口限制**：`op` 缺姿态语义、在 `body`/`releasing` 条件下全序列 `ankle_error <= 25 mm` 会否决 `P4b`（`28.34 mm`）、`P4c`（`56.23 mm`，相对末帧 `14.93 mm` **结论翻转**）与 `P5`（`25.38 mm`），且 `Current.FootContact` 被清零。
- **建议分流 `R06`**：
  - **日用线 / 近期隔离验证（`R05`）**：结合 `guide()` 上游参数偏置、混合/归一化及 `reach > 0` 约束排查 P8 悬空双手，实现站立真垂臂、破对称、低频长静默；
  - **长台边靠/坐（`R06–R08`）**：按 `AGENT_CONSTRAINTS.md` §3 走研究线闭环物理动力学（传力、质心、座沿几何、撤支撑反事实应变），**禁止直接拿 `P4b` 预制坐姿目标当成生产坐下能力上线**。

---

## 6. 局限声明

1. 本次全部为 **离线 CPU ONNX 探测（`correct=False`）**，未进入 Unity Avatar 重定向、衣物二级物理或 Player 连续录像；
2. `P4b/P4c/P5/P6a` 使用的坐姿是**合成测试查询目标**（仅测模型输入-输出能力），未做真实椅面/台沿碰撞检测；
3. `P5` 仅测 `1.9 s`（16 tokens），未测长时静坐漂移、外力打断或不同身高/座高泛化；
4. 未启动训练、未上云、未修改任何现有源码或 `Motion/` 运行时。
