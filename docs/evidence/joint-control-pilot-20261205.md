# 全身与逐指联合控制首轮

2026-12-05 · 本地研究候选

以同一段 8 帧观测历史预测 4 帧动作，身体头输出 21 根主骨骼、骨盆、根速度和脚底接触估计，手部头读取共享状态与身体头的手腕输出，再预测 30 根指骨。腕旋转由身体头统一输出。训练给真实手指观测配对，手指损失能反向更新共享层和身体头。

## 数据

- [MotionPersona Vicon](https://huggingface.co/datasets/myshi/MotionPersona) 固定修订 `563d770ee917c60c049f375d6d5582cf806f6d91`，Mingyi Shi 等，CC BY-NC 4.0。采用动态逐指的 `vicon_skeleton/bvh` 录制。来源、许可和各片段 SHA-256 随数据清单保留。
- 选取自然风格的待机、前行和移动转换，保留居中 10 秒，从 120 Hz 等间隔取样为 30 Hz。19 段共 5,700 帧，按 8 名匿名表演者隔离为训练 11 段、验证 3 段、测试 5 段。16 段至少有 5 根指骨相对片头变化超过 2°（时间 P90）。身体沿用官方模型重定向，手指逐段从同一原始帧重定向至官方骨架。
- 足底标签来自 BVH 高度与速度。19 段的掌部接触与承重均标为未知。该数据仅覆盖运动预测，扶桌、坐下起身和受力响应待独立取样。

## 结果

第一版训练在连续回灌中出现退化旋转基，进不了现有预览。第二版将旋转投影回正交基，并把自由滚动训练从 8 帧延长至 24 帧。表中为第二版在未参与训练的表演者上的平均旋转角误差。

| 递推时长 | 测试输出 | 联合模型 | 惯性外推 | 保持最后一帧 |
|---|---|---:|---:|---:|
| 0.267 s | 身体 | 4.89° | 5.55° | 4.56° |
| 0.267 s | 手指 | 2.04° | 2.19° | 1.51° |
| 2.0 s | 身体 | 9.08° | 15.61° | 7.31° |
| 2.0 s | 手指 | 5.75° | 6.30° | 2.96° |

保持最后一帧只作为误差对照。官方符玄正侧面复录采用同一起姿，模型和参考共享前 8 帧，再各自连续绘制 60 帧。1.67 秒（包含前 8 帧）时，参考根朝向约 −5.8°，模型约 60.1°，同时可见左脚露出鞋底、双臂趋于下垂。连续动作观感未达实际接管标准。当前模型输入是运动历史，转向目标、支撑位置和接触反馈尚未作为控制量进入预测。

两次同种子训练得到相同的 ONNX SHA-256 和留出误差。CPU 单线程 ONNX 运行平均约 0.10 ms，两次测量的 P99 为 0.20–0.28 ms，均通过与 PyTorch 的输出一致性校验。4 项 Python 单测通过，覆盖跨输出头梯度、缺失观测、防伪造历史及旋转反馈。产物保留在本地研究目录，正式桌宠仍使用现有姿态源。

## 复现和验收资料

本地目录 `logs/build/goal_audit/joint-control-pilot-20261205/`，其中 `source/manifest.json` 记录固定版本下载地址和每段指纹，`processed/manifest.json` 记录 30 Hz 取帧范围和表演者分组。使用带 PyTorch、ONNX 和 ONNX Runtime 的 Python 环境运行。

```powershell
$pilot = 'logs/build/goal_audit/joint-control-pilot-20261205'
python -B motion_gen/curation/prepare_joint_control.py "$pilot/source/manifest.json" "$pilot/processed"
python -B motion_gen/train_joint_control.py "$pilot/processed/manifest.json" "$pilot/model-projected" --epochs 26 --seed 61
```

`model-projected/report.json` 是留出评估与性能结果，`joint-control-pilot.mp4` 是官方模型对照，`preview-clip.json` 记录录像区间。下一轮用同一留出起姿对照相反的可用转向意图，再加入手脚已观测接触；先验证不同输入确实改变身体输出，随后扩充同步接触数据。
