# N1 训练数据准备

现有的 `fuxuan_m4.npz` 和 `fuxuan_cfm_v0` 用于复现早期实验。新训练从通过数据检查的真实 BVH 片段构建数据包。工具需要 Python、NumPy 和通过 M4.1 生成的本地符玄骨架 `tools/motion_pipeline/config/fuxuan_rig.json`。

## 小样复现

从 [100STYLE 官方数据页](https://www.ianxmason.com/100style/) 下载 `Neutral_ID.bvh`、`Neutral_FW.bvh`、`ArmsBySide_ID.bvh`、`ArmsBySide_FW.bvh` 到 `tools/motion_pipeline/raw_bvh/100style-pilot/`。清单也保留了各文件的下载地址、SHA-256 与署名。原始数据遵循 CC BY 4.0，署名为 The 100STYLE Dataset - Ian Mason。

```powershell
python -B motion_gen/prepare_training_data.py --manifest motion_gen/config/100style_pilot.json --output motion_gen/data/fuxuan_n1_pilot.npz
```

这套清单用于验证数据管线。它覆盖四段真实待机和步行，按原始采集组划分训练和验证，尚缺正式数据集所需的转向、起步、停步和独立留出测试组。

## 日常动作训练包

`config/n1_daily_v1.json` 记录了重新审核的 100STYLE 片段和 ACCAD Open Motion Project 片段。它覆盖安静待机、直走、左右弧线走、近原地转身、移动中转身、起步与停步。`subtype` 保留细分类，起停的 `event_source_frame` 标出源帧中的动作边界。整个原始 take 的裁切区间以文件哈希校验，禁止在数据包中重复使用相同源帧。

1. 按清单的 `path` 准备原始文件。100STYLE 文件放在 `motion_gen/data/raw_100style/bvh/`，下载地址记录在各片段的 `source_url`。ACCAD 的三个原始归档地址和 SHA-256 记录在 `sources.accad.archives`，将清单引用的 BVH 解压到 `motion_gen/data/raw_accad/`。
2. 使用下列命令重建数据包。输出同名 JSON 保存清单 SHA-256、来源、许可、原始帧率和每段校验结果。

```powershell
python -B motion_gen/prepare_training_data.py --manifest motion_gen/config/n1_daily_v1.json --output motion_gen/data/fuxuan_n1_daily_v1.npz
```

训练组取 100STYLE 的 Neutral、ArmsBySide、StartStop 与 ACCAD Male1。验证组取 100STYLE 的 CrowdAvoidance 与 ACCAD Male2。测试组只取独立表演者 ACCAD Female1。ACCAD Male2 与 Female1 用各自独立的站立 take 校准骨架，校准帧不进入训练、验证或测试窗口。100STYLE 遵循 CC BY 4.0，ACCAD 遵循 CC BY 3.0，署名随各片段保存。[100STYLE 官方数据页](https://www.ianxmason.com/100style/) · [ACCAD 原始数据与许可](https://accad.osu.edu/research/motion-lab/mocap-system-and-data)

## 新批次清单

- 用小样清单格式记录真实片段。每段的路径相对于清单，`trim_start` / `trim_end` 为从 0 开始且包含两端的源帧编号。截自同一个原始 take 的所有片段共享 `group_id`。片名不同但文件哈希相同也只能出现在同一个划分。
- 在 `standing_references` 中指定站姿参考，默认按骨架类型查找。同种骨架格式内也可用片段的 `standing_reference` 为不同表演者分别指定参考。独立留出组的 `calibration_only` 参考与使用它的片段共享组和划分，须来自独立站立录制。支持 `100style`、`bandai`、`accad` 的厘米制骨架，来源与许可逐片段记录。
- `intent` 为审阅后确定的平面速度和偏航速度指令，格式为 `[vx, vz, yaw_rate]`，单位是米每秒和弧度每秒。待机与停步的指令为零。每帧观测速度使用后向差分。规划器从当前观测和指令出发，预测 0.2、0.4、0.6 秒处的 `[x, z, sin(yaw), cos(yaw)]`。
- 每个片段重采样到 30 Hz，保留连续帧、人体局部旋转、骨盆、根速度和双脚触地信号。短于一个完整训练窗口、脚踝角跳变超出清单阈值、缺少待机样本或来源元数据不全都会报出具体片段。归一化统计来自训练组。
- `train.py` 使用训练组的窗口，条件读取历史最后观察帧。模型输入通道数从数据包读取。旧的无版本 NPZ 不能用于新训练。

同名 JSON 旁车保存来源、帧范围、关节连续性指标和规划参数。原始 BVH、派生 NPZ 和权重都留在本地。

## 桌宠热插入实验

执行 `motion_gen/install_runtime.ps1` 构建现有 32 位 Windows Player 使用的 CPU ONNX Runtime 插件，然后构建 Player。将自包含 ONNX 与 `model_manifest.json` 放入 `FU_XUAN_DATA/MotionModel/`，并以 `FU_XUAN_NEURAL_MOTION=1` 启动。替换模型时先复制模型文件，再原子替换清单。清单校验通过后，模型会在自治状态接管骨骼姿态。根位移、偏航和脚接触继续使用 M4，推理异常会恢复 M4 姿态。

`python -B motion_gen/verify_player.py --replacement motion_gen/exports/v3` 在隔离数据目录验证包哈希、两次连续热插入与回退。`audit_export.py` 直接用导出的 ONNX 和独立表演者历史，检查 60 秒待机、0.36 m/s 慢走、转向和停步，并报告每段的偏航误差与块接缝跳变。`train.py --export-only` 从已保存的检查点恢复评估和导出。

### 扩充数据与训练复现

从本机 v2 清单、100STYLE 原始 BVH 与采集清单重建。扩充脚本按速度和转角重新标注候选，去掉源帧重叠，沿用已有分组并保留独立测试集。此次输出为 82,938 帧、723 段，来自 65 个源文件。停步训练样本仍为 21 段。

```powershell
$env:PYTHONUTF8 = '1'
python -B motion_gen/expand_daily_data.py motion_gen/data/n1_daily_v2.json motion_gen/data/curated_v1/candidate_manifest.json motion_gen/data/n1_daily_v4.json
python -B motion_gen/prepare_training_data.py --manifest motion_gen/data/n1_daily_v4.json --output motion_gen/data/fuxuan_n1_daily_v4.npz
python -B motion_gen/train.py --data motion_gen/data/fuxuan_n1_daily_v4.npz --ckpt motion_gen/checkpoints/v4/best.pt --onnx motion_gen/exports/v4/fuxuan_cfm_v1.onnx --epochs 120 --audit-every 20 --root-bias-weight 2 --heading-score-weight 0.03
```

RTX 5070 Ti 已完成 120 轮训练，选中第 40 轮。`exports/v4/v1_audit_report.md` 判定为 `NEEDS_REVIEW`。三随机种子的独立 ONNX 复测记录在 `logs/build/goal_audit/n3-v4-onnx-audit-3seeds.json`。60 秒待机的峰值位移为 0.31–2.73 米，0.36 米/秒直走的最大峰值航向误差约 960°，启停序列末段速度最高 0.291 米/秒。待机动作的变化仍需与原地稳定性一起评估。v4 实机热换与故障恢复见 `logs/build/goal_audit/n3-player-v4-hot-swap.log`。

### 补充日常动作过渡

`collect_daily_transitions.py` 从原始 ACCAD 档案和 100STYLE 录制筛选停步、慢转回稳、原地换重心与低幅手势。近期补充 51 个互不重叠的片段，来自 35 份录制，其中 10 份首次进入数据包。训练组新增 19 段停步、11 段换重心、8 段低幅手势和 2 段慢转回稳。验证组新增 9 段停步和 2 段低幅手势。ACCAD 源档案及片段均校验 SHA-256，原 ACCAD Female1 测试组沿用 v4 的录制、裁剪区间及分组。

```powershell
python -B motion_gen/collect_daily_transitions.py motion_gen/data/n1_daily_v4.json logs/build/goal_audit/n1-curation-20261202 motion_gen/data/n1_daily_v5_reviewed.json
python -B motion_gen/prepare_training_data.py --manifest motion_gen/data/n1_daily_v5_reviewed.json --output motion_gen/data/fuxuan_n1_daily_v5_reviewed.npz
python -B motion_gen/train.py --data motion_gen/data/fuxuan_n1_daily_v5_reviewed.npz --ckpt motion_gen/checkpoints/v5_reviewed/best.pt --onnx motion_gen/exports/v5_reviewed/fuxuan_cfm_v1.onnx --epochs 30 --audit-every 10 --action-balance 0.85 --root-bias-weight 4 --heading-score-weight 0.03
python -B motion_gen/audit_export.py motion_gen/exports/v5_reviewed/fuxuan_cfm_v1.onnx motion_gen/data/fuxuan_n1_daily_v4.npz logs/build/goal_audit/n3-v5-reviewed-onnx-audit-3seeds.json --seeds-per-history 3
python -B motion_gen/compare_audits.py logs/build/goal_audit/n3-v4-onnx-audit-3seeds.json logs/build/goal_audit/n3-v5-reviewed-onnx-audit-3seeds.json logs/build/goal_audit/n3-v4-v5-reviewed-comparison.json
```

最终数据包共 86,610 帧、774 段，10 段 Female1 测试片段的姿态和条件张量与 v4 逐元素相同。RTX 5070 Ti 训练 30 轮，验证集选中第 10 轮。固定留出集和三随机种子的配对比较中，停步末段速度最差值由 0.291 降至 0.203 米/秒，待机峰值位移最差值由 2.73 升至 5.48 米，直走峰值偏航中位数由 271° 升至 300°。虽然六次待机测量的上身动作近重复率均为 0%，漂移仍限制该指标的解释。两段新增回稳转向的中位速度约为 0.78 米/秒，接近桌宠实际 0.36 米/秒的转向覆盖仍然不足。该模型标记为 `NEEDS_REVIEW`。

### 桌面步速留出组

`collect_slow_walk.py` 从 100STYLE 原始录制筛选约 0.36 米/秒的片段，保留原始时间轴，按录制风格和文件哈希隔离划分。新增 78 段：训练 59、验证 5、测试 14。`Old` 和 `FairySteps` 两组仅用于测试，原 ACCAD Female1 表演者仍是跨表演者留出组。100STYLE 的风格分组不代表独立表演者；部分慢走动作的风格也不适合作为最终角色动作。

```powershell
python -B motion_gen/collect_slow_walk.py motion_gen/data/n1_daily_v5_reviewed.json motion_gen/data/n1_daily_v6.json
python -B motion_gen/prepare_training_data.py --manifest motion_gen/data/n1_daily_v6.json --output motion_gen/data/fuxuan_n1_daily_v6.npz
python -B motion_gen/train.py --data motion_gen/data/fuxuan_n1_daily_v6.npz --ckpt motion_gen/checkpoints/v6/best.pt --onnx motion_gen/exports/v6/fuxuan_cfm_v1.onnx --epochs 30 --audit-every 10 --action-balance 0.85 --root-bias-weight 4 --heading-score-weight 0.03
python -B motion_gen/audit_export.py motion_gen/exports/v6/fuxuan_cfm_v1.onnx motion_gen/data/fuxuan_n1_daily_v4.npz logs/build/goal_audit/n3-v6-onnx-audit-3seeds.json --seeds-per-history 3
python -B motion_gen/audit_export.py motion_gen/exports/v6/fuxuan_cfm_v1.onnx motion_gen/data/fuxuan_n1_daily_v6.npz logs/build/goal_audit/n3-v6-slow-recording-audit.json --seeds-per-history 3 --walk-group 100style-Old --walk-group 100style-FairySteps
```

验证选模要求 60 秒待机峰值位移低于 0.60 米、直走峰值偏航误差低于 30°、最差种子的停步末段平均速度低于 0.10 米/秒，并同时检查骨盆高度、步速和关节连续性。若没有检查点过线，保留最大相对超标最小的候选供诊断，报告为 `NEEDS_REVIEW`。发布质量仍须分别核对固定 Female1 比较和桌面步速补充报告。

v6 数据包共 93,162 帧、852 段。原 Female1 的 10 段测试张量与 v4 逐元素一致。RTX 5070 Ti 完成 30 轮训练，三个检查点均未过门槛，选中第 20 轮供诊断。固定 Female1 三种子比较中，v5→v6 的慢走速度误差中位数为 0.182→0.154 米/秒，待机峰值位移最差值为 5.48→7.32 米，停步末段残速最差值为 0.203→0.765 米/秒；待机近重复率仍为 0%。新增慢速录制留出组上，直走峰值偏航中位数为 339°→1,040°，停步残速最差值为 0.992→0.777 米/秒。v6 通过隔离 Player 热换、60 秒连续推理和 NaN 自动回退，保留为实验包。

### 根速度回灌对照

`audit_export.py --root-feedback planner` 用规划器逐帧计算的平面速度和偏航速度替换下一输入历史的三个根速度通道。姿态、骨盆和脚接触继续由模型回灌，所有指标按模型原始输出计分。用默认的 `--root-feedback model` 对照，固定 ONNX、起始历史、指令和噪声种子。固定 Female1 的配对结果见 `logs/build/goal_audit/n3-v6-feedback-comparison.json`。

RTX 5070 Ti 单变量对照使用同一份 v6 数据、训练种子 20261202、30 轮和原选模门槛。唯一调整为 `--root-history-noise-scale 8`，将归一化根速度历史的噪声标准差从 0.03 提高到 0.24。对照权重在 `exports/v6_root_noise/`，三个检查点均未同时达标，选择第 20 轮用于诊断。固定 Female1 在模型回灌下的最差待机漂移由 7.32 降至 4.06 米，最差直走峰值偏航由 733° 降至 601°，最差停步残速由 0.765 升至 0.847 米/秒。待机近重复率中位数仍为 0%。对照通过隔离 Player 热换和 NaN 自动回退，日志位于 `logs/build/goal_audit/n3-player-v6-root-noise-hot-swap.log`。

### 多块累计根运动对照

沿用 v6 的数据、训练种子 20261202、30 轮和选模门槛。`--cumulative-root-weight 4` 在原有训练损失上加一项辅助损失：从同一录制连续生成三个 8 帧块，后两块回灌上一块的模型输出，包括根速度；条件取自对应录制窗口。将预测和录制根速度分别积分为平面位移和不折返的偏航，在 24 帧内逐帧比较。辅助窗口不跨裁剪区间，且使用独立噪声流。验收使用原 Female1 三种子场景和 v6 新增慢速录制留出组，均按模型原始输出计分。

```powershell
python -B motion_gen/train.py --data motion_gen/data/fuxuan_n1_daily_v6.npz --ckpt motion_gen/checkpoints/v6_multiblock/best.pt --onnx motion_gen/exports/v6_multiblock/fuxuan_cfm_v1.onnx --epochs 30 --audit-every 10 --seed 20261202 --action-balance 0.85 --root-bias-weight 4 --heading-score-weight 0.03 --cumulative-root-weight 4
```

RTX 5070 Ti 完成 30 轮，按原门槛选中第 10 轮作为诊断候选。Female1 三种子配对中，相对原 v6，待机峰值漂移最差值从 7.32 降到 3.03 米，直走峰值偏航从 733° 降到 140°，停步残速从 0.765 降到 0.089 米/秒。近重复率中位数为 0%。新增慢速录制留出组的最差直走偏航为 46.6°，停步残速为 0.095 米/秒。三个检查点均未同时达标，候选标记为 `NEEDS_REVIEW`。隔离 Player 热换后持续生成 60 秒，NaN 触发 M4 回退并可再次载入正常模型。配对数据和实机日志位于 `logs/build/goal_audit/` 的 `n3-v6-multiblock-comparison.json`、`n3-v6-multiblock-slow.json` 和 `n3-player-v6-multiblock-hot-swap.log`。

### 延长累计根运动回灌

在三块实验的训练命令上追加 `--cumulative-root-blocks 6`，并将输出写入 `checkpoints/v6_sixblock/` 和 `exports/v6_sixblock/`。六块共 48 帧，即 1.6 秒；保留原数据、训练种子、损失权重、30 轮预算和选模门槛。常规训练的 55,047 个窗口不变；辅助窗口不得跨录制边界，符合条件的起点从 49,983 个降至 35,351 个。

`audit_export.py` 的 `gated_repetition` 按场景报告达标样本数、近重复样本数和一秒窗口计数。待机要求平面漂移低于 0.60 米、骨盆高度漂移低于 0.05 米；直走要求偏航低于 30°、步速误差低于 0.18 米/秒、关节步进 P95 低于 25°；启停和转向要求偏航低于 30°且末段残速低于 0.10 米/秒；单独的停步场景检查末段残速。无达标样本时近重复率为 `null`。`compare_audits.py` 确认历史和种子一致后再比较两次评估，不改变训练选模规则。

六块实验在 RTX 5070 Ti 上完成 30 轮，训练与导出前审查共 3,524.8 秒。三个检查点均未通过原验证门槛，第 10 轮以 `NEEDS_REVIEW` 导出。Female1 六次待机均通过位移和骨盆高度门槛，360 个一秒窗口中检测到 0 个近重复。直走通过 1/9，完整启停通过 2/6。偏航最大的两个启停场景分别为历史 6447、种子 2600（1,599.5°）和历史 7143、种子 2601（1,560.0°），末段残速分别为 0.1052 和 0.1001 米/秒。

慢速录制补充组的直走通过 2/6，左转回稳通过 9/9，右转回稳通过 3/3，单独停步通过 24/24。补充报告里的待机与完整启停沿用 Female1 的同一批场景。达标场景的近重复窗口均为零。实机通过热换、60 秒持续生成、NaN 回退和恢复。证据见 `logs/build/goal_audit/n3-v6-three-vs-sixblock-female1.json`、`logs/build/goal_audit/n3-v6-three-vs-sixblock-slow.json` 和 `logs/build/goal_audit/n3-player-v6-sixblock-hot-swap.log`。
### 转向反转逐块诊断

`audit_export.py --trace-transition 6447 2600` 可重放单个完整启停场景；第二个失控场景用 `--trace-transition 7143 2601`。逐块记录指令、规划条件、输入根速度、模型输出、回灌根速度和累计偏航误差。两例六块模型都从第 480 帧（16 秒）的 `+0.5` 到 `-0.5 rad/s` 指令反转开始，连续至少三块错误输出正向偏航，块平均值均超过 `+0.25 rad/s`。三块基线没有该现象。

验证组每类抽取 6 个历史、每个历史用 3 个固定种子。比较原回灌与 `--yaw-feedback-band` 为 `0`、`0.15`、`0.35` 的离线实验。在不降低待机通过率的候选中，按直走和组合启停通过数、再按两项最差偏航选出 `0.15`。该选项只把下一块输入的偏航速度限制在独立规划器参考值的 ±0.15 rad/s 内；平面速度和原始输出计分不变。

固定 Female1 的完整启停由 2/6 提升到 6/6，两次异常复测分别降到 14.97° 和 13.29°。直走最差仍为 49.89°，仅 1/9 达标；慢速补充组直走为 2/6，最差 39.53°。待机保持 6/6，合格窗口 0/360 近重复。此项仅在离线 ONNX 审查中验证，未接入桌宠运行时。配对结果见 `logs/build/goal_audit/n3-v6-yaw-band-compare-female1.json` 和 `n3-v6-yaw-band-compare-slow.json`。

### 直走航向修正

`logs/build/goal_audit/n3-straight-yaw-failed-traces.json` 记录两组留出中 12 个剩余失败场景。每个失败场景的六个 10 秒区间都累积负偏航，最大单块偏航约 8.5°。`--heading-gain 0.25` 在直走段用累计航向误差调整下一块规划速度，修正上限为 ±0.5 rad/s，并沿用 ±0.15 rad/s 回灌范围。验证组比较了 0.25、0.50 和 1.00 s⁻¹，三者均通过固定验证场景，按直走和完整启停中最大的峰值偏航选择 0.25 s⁻¹。

按原门槛复测，Female1 直走 9/9 通过，最差偏航 13.37°。慢速录制组直走 6/6 通过，最差 5.93°。Female1 待机和完整启停均为 6/6，最差漂移 0.461 米，最差启停残速 0.0644 米/秒。两套配对结果位于 `logs/build/goal_audit/n3-heading-compare-female1.json` 和 `n3-heading-compare-slow.json`。

六块模型的清单设置 `heading_feedback_v1: true` 可启用桌宠实验路径。Player 使用 M4 的实际朝向和目标朝向协同生成条件，M4 管理舞台根运动。隔离实机用 `verify_player.py --replacement motion_gen/exports/v6_heading --exercise-heading --steady-seconds 60 --fault-model logs/build/goal_audit/n3-fault-model` 验证走位时修正生效、持续出块、NaN 回退和正常模型恢复。日志位于 `logs/build/goal_audit/n3-player-v6-heading.log`。

### Player 固定种子回放

运行 `python -B motion_gen/audit_player.py logs/build/goal_audit/n3-player-seeded-audit`。脚本为 600、1600、2600 分别启动隔离 Player，按固定步给实际 M4 和神经姿态链路提交 60 秒待机、60 秒直走、32 秒反向转身后停步的意图。种子固定 ONNX 噪声流；三次从各自的 Player 可见姿态起步。每块记录实际 12 维规划条件、提交的原始模型帧与意图；`BodyPoseCommit` 后记录 21 骨局部旋转、骨盆、舞台位置和朝向。已有完整追踪时脚本重新计分。

实测 1,710 个动作块都有已提交姿态样本，舞台没有命中边界。原始 ONNX 输出按原门槛计分：待机 1/3 通过，两个未通过种子的原始骨盆高度漂移为 0.0567 和 0.0532 米；直走 0/3，最差峰值偏航 68.32°；完整启停 0/3，最差峰值偏航 79.74°，三次末段残速均低于 0.10 米/秒。原始输出达标的待机窗口近重复为 0/60。按原始平面漂移与实际提交骨盆高度混合计分，待机 3/3 通过，提交姿态近重复为 0/177；移动场景无达标窗口。总报告见 `logs/build/goal_audit/n3-player-seeded-audit/report.json`，三个种子子目录保留原始 JSONL。

### Player 与离线逐块输入对照

隔离追踪为每个已提交块记录实际输入历史、12 维规划条件、噪声及模型输出。`audit_player.py --compare-inputs` 用同一 ONNX 逐块重放这三组张量，也从同一段初始历史和逐块噪声运行离线规划，记录条件与根历史的首次分叉。原始 Player 基线 600 种子的 570 块同张量重放最大绝对误差为 `6.19e-7`。三类场景的条件均在第 1 块分叉，根历史在第 2 块分叉。

单项修正让 `heading_feedback_v1` 路径从模型输入历史的最后一帧读取平面与偏航初速。修正后，600、1600、2600 三个种子按原门槛复测，原始待机 2/3 通过，达标窗口近重复为 0/120。直走和完整启停仍均为 0/3，最差峰值偏航分别为 68.25° 与 77.12°。按原始平面漂移与实际提交骨盆高度混合计分，待机 3/3，通过窗口 0/177 近重复。移动场景没有达标窗口。修正后 1,710 块的同张量重放最大误差为 `9.54e-7`。

直走首块的 0.6 秒航向预测，Player 约为 −29.3°，离线为 0°。Player 从 M4 的实际与目标朝向差生成目标偏航率，离线直走使用零偏航指令。对照中固定的起始历史和噪声适用于每份 Player 轨迹与其离线重放。修正前后分别启动 Player，起始可见姿态可能不同。证据位于 `logs/build/goal_audit/n3-input-baseline/600/input-comparison.json` 和 `logs/build/goal_audit/n3-input-history-corrected/report.json`，后者目录下保留三组逐块对照。

### 局部转向意图配对验证

`heading_feedback_v1` 使用独立的局部偏航率。普通桌面走位使用零局部转向率，固定回放的转向段使用 ±0.5 rad/s。M4 继续按舞台朝向目标追踪。`audit_player.py --replay-from logs/build/goal_audit/n3-input-history-corrected --compare-inputs` 将基线首块历史和每块噪声带入新 Player，并校验 ONNX SHA-256 与这些张量逐元素一致。

原三个种子的九个场景全部通过。最差待机漂移 0.4913 米，骨盆高度漂移 0.04996 米，直走峰值偏航 5.33°，完整启停峰值偏航 24.04°，末段残速 0.0555 米/秒。达标场景的原始模型窗口近重复分别为待机 0/180、直走 0/180、完整启停 0/96。按提交姿态混合计分分别为 0/177、0/177、0/93。直走首块偏航与离线对齐为 0°，平面位移条件仍有差异。完整启停的首块条件一致，第 16 块首次分叉。报告与逐块对照见 `logs/build/goal_audit/n3-input-local-turn/`。

### V2 执行稳定化实验

`stabilize_export.py` 在原六块权重上附加 `stationary_root_pose_continuity_v1` 执行层。原始模型帧继续回灌预测历史，显示帧使用上一块最后一帧作为姿态起点。执行层限制关节的逐帧旋转、平移静止指令下的根位移，以及站定时过大的骨盆高度变化。坐姿条件保留原模型生成的屈膝与骨盆动作。将约束后的姿态直接回灌模型会改变步态与偏航，本版本将两路数据分开。

```powershell
python -B motion_gen/stabilize_export.py motion_gen/exports/v2_6blk motion_gen/data/fuxuan_n2_daily_v2.npz motion_gen/exports/v2_6blk_stabilized
python -B motion_gen/audit_export.py motion_gen/exports/v2_6blk_stabilized/fuxuan_cfm_v2.onnx motion_gen/data/fuxuan_n2_daily_v2.npz logs/build/goal_audit/v2-stabilized-audit.json --seeds-per-history 3 --yaw-feedback-band 0.15 --heading-gain 0.25
```

旧版 12 维模型沿用 `future_raw`。实验 V2 清单附带 18 维条件的六维默认值和执行层标识，ONNX 增加 `previous_display` 输入，分别输出 `future_raw` 和 `stabilized_future`。重新运行 `install_runtime.ps1` 并构建 Player 后，可把稳定化包放进隔离数据目录的 `MotionModel/`，通过 `FU_XUAN_NEURAL_MOTION=1` 或已有的动作小脑切换入口启用。默认随包模型仍为 `v6_heading`。

同一批留出历史和噪声的对照中，待机由 0/6 提升至 6/6，直走和起转停分别保持 15/15 与 6/6。两项移动场景的最大接缝 P99 由 49.65° 和 46.83° 降至约 16°。逐块限幅后的结果用于动作执行评测，原始模型输出在三个同输入复测中逐元素一致。坐姿配对仍主要是浅屈膝。骨架录像、配对评测与 Player 日志位于 `logs/build/goal_audit/codex-v2-execution-fix-20261202/`。

隔离 Windows Player 用种子 600 完成 152 秒实机闭环，待机、直走和起转停各通过一次，共提交 570 个动作块。相同张量的离线复现最大绝对误差为 `2.27e-6`。提交姿态中待机检测到 `33/59` 个近重复窗口，慢走为 `30/59`，因而该轮结果只覆盖稳定性。实机另验证了 V1 到 V2 热换、坏哈希拒绝、异常回退和再次接管。
