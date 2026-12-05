# #417 联合动作平面控制对照

## 第二轮：把鞋底滑移放进训练目标

训练同时使用平面与朝向轨迹、全身与逐指动捕，以及符玄骨架可微的鞋底位置。用录制标签和录制姿态的鞋底高度选择训练监督，预测标签不能关闭滑移损失。推理仍直接提交模型输出，没有事后锁脚或回写根。

同一批复用留出起姿，三组两秒平均终点漂移为 **6.53 / 4.18 / 3.37 cm**，目标朝向 ±5° 为 **60/60**。非零向前与侧移目标仍可控，平均终点误差为 9.98 / 6.38 cm。正侧面对照中的六条候选，去根鞋底代理水平速度 P95 为 **24.8–45.0 cm/s**，上一平面模型为 57–80 cm/s。连续几何重叠样本的切向速度 P95 由仅朝向版 **1.57 m/s** 降至 **0.34 m/s**；重叠覆盖分别为 1,091/1,440 与 828/1,440，不能把这个指标当作承重改善。保持分支仍可见鞋底抬起，未达到自然换脚或稳站的验收水平。

产物：`logs/build/goal_audit/joint-turn-goal-20261205/planar-support-balanced/`，包含 `support-comparison.mp4`、`report.json`、`preview-metrics.json`、`sole-physx.csv` 和 ONNX。录像完整解码 136 帧，SHA-256 `9c37e80603866374ab68b6ea046307d992db836970bcc67bf3574e018d9c806f`。本轮 Python 联合测试 11/11。仍是离线 Unity 实模回放，没有测动态承重或 Player 在线反馈；P28/P36 已用于比较，应再用独立场景确认。

复现：从首轮 `planar-417/joint_planar.pt` 初始化，以 `--support-weight 8 --epochs 24` 微调；再从该模型初始化，以 `--support-weight 8 --position-weight 14 --epochs 24` 微调。其余输入沿用下方原始命令。

## 第一轮：显式平面目标

起点 `861ab89`。沿用全身与逐指模型，增加三个时域的身体局部 x/z 目标；根据模型实际预测的根位移与朝向更新下一块条件。预测根、主骨和逐指姿态直接进入对照；没有事后移动根或锁鞋底。P28/P36 保留为测试。权重只用于本地非商业研究。

## 同起姿配对结果

| 两秒指令 | 仅朝向：平均终点位置误差 | 平面加朝向：平均终点位置误差 | 朝向误差 ≤5°，两版 |
|---|---:|---:|---:|
| 左转 20°，原地 | 1.281 m | 0.090 m | 15/20 → 11/20 |
| 保持，原地 | 1.291 m | 0.078 m | 12/20 → 15/20 |
| 右转 20°，原地 | 1.303 m | 0.073 m | 12/20 → 15/20 |
| 向前 0.35 m | 1.042 m | 0.091 m | 12/20 → 14/20 |
| 侧移 0.25 m | 1.375 m | 0.088 m | 12/20 → 15/20 |

两种非零目标的平均终点分别为 (0.036, 0.432) m 和 (0.295, 0.074) m，因此网络确实使用平面目标，但存在过冲和方向串扰。原地三组仍有 7–9 cm 平均残余漂移，左转命中率下降。根位移改善不能作为换脚合格的依据。

## 实模与地面读回

`logs/build/goal_audit/joint-turn-goal-20261205/planar-417/` 下的 `planar-comparison.mp4` 为真实官方模型正面和 60° 侧面离线连续录像。镜头跟随根位置，画面同时标出模型实际位移和朝向。两名留出表演者各以同一起姿依次展示两种模型、三个目标。可辨左右朝向差异；保持分支仍可看到翘鞋，稳定换脚和承重不可读。肩肘腕与指形从联合输出播放，此轮未验证它们能按支撑变化自然协同。

`preview-metrics.json` 中，扣除整体平移后，六条候选分支在模型估计支撑期间的鞋底水平速度 P95 仍为 57–80 cm/s。单独在 Unity 隔离空场对左右脚各两个鞋底代理点做 PhysX 地面重叠查询。5 mm 重叠与分离正负对照通过。预测阶段有重叠的点帧由 1,091/1,440 变为 645/1,440。连续重叠样本的切向速率 P95 从 1.573 降到 0.838 m/s，但重叠覆盖也降低，两组条件分母不同。`sole-physx.csv` 保存鞋底代理点、地面法线、重叠深度与可观测滑移。该检测不施加力，也未接入 Player 在线策略的下一块输入；承重列留空，不能从重叠推断承重。当前可交付可归因的对照，尚没有通过桌面 Player 的闭环接触与原地换脚验收。

## 复现及指纹

```powershell
$b = 'logs/build/goal_audit/joint-turn-goal-20261205'
python -B motion_gen/train_joint_planar.py "$b/processed/manifest.json" "$b/model-trajectory" "$b/planar-repeat"
python -B motion_gen/preview_joint_planar.py "$b/model-trajectory" "$b/planar-repeat"
```

将 `FU_XUAN_PLANAR_AUDIT` 设为实验输出目录，用隔离 Unity 调用 `JointPlanarContactAudit.Run`；用 `StayStillMeshReview.Render` 渲染输出中的 `render/`。训练、Unity 和录像采用串行低优先级，Unity 限 2 核。Python 联合测试 10/10；Unity EditMode 573 通过、0 失败、4 跳过。实模录像完整解码 136 帧；两份 ONNX 回放与 PyTorch 的逐元素最大差 `3.87e-5`。

- `joint_planar.onnx`: `ce1806305662cc85cc5403723140b67fb6fdbb8aa03024f121c58d78b33645d9`
- `planar-comparison.mp4`: `a43dde798b50a3c29ae0d5132632aadaef3a5a728cbc98eb0df1ed1b5aedc40e`
- `sole-physx.csv`: `8ef432edb5337972fcbf79b2bcb2056ec7d2a2290ed07951fc57d7c33f9edfe0`
