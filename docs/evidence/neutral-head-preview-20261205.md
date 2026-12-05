# 003 日常头部朝向校准

2026-12-05 · 官方符玄预制体离线渲染

## 现象与处理

用户指出 4.73 秒的三组落脚对照看起来在抬头。正面与 65° 侧前方镜头均水平取景。按官方骨架静止朝向测算，截图对应帧的头部朝向上仰 19.43°，胸部和颈部各约上仰 2° 和 1°。

以开头 0.35–1.70 秒的 41 个站立帧为参考，将头部朝向中位数从上仰 21.05° 调到微收 3°。以每帧的水平朝向确定俯仰轴，三组共用同一个校准量。由此保留原动作中的头部转向与俯仰变化。数据是骨骼朝向，实际视线还受眼球影响。校准仅用于这次离线预览，日常中立角和具体注视目标可分别控制。

## 核验

- 源片、地面防穿、支撑脚约束各 145 帧。逐帧比较确认校准前后仅头部局部四元数有差异，根轨迹、骨盆和其余骨骼曲线一致。头部水平朝向一致。
- 4.73 秒的头部朝向为下收 4.61°。正侧面复录能看到站直时下巴微收，蹲下时保留随姿态变化的低头，随后回到站姿。
- 团结引擎官方模型复录成功。对照视频完整解码为 73 帧、15 fps。输出见 `logs/build/goal_audit/head-neutral-20261205/` 下的 `mm02-neutral-head.mp4`、`mm02-head-before-after.jpg`、`head-verification.json`。

## 复现

```powershell
python -B motion_gen/curation/calibrate_preview_head.py `
  logs/build/goal_audit/support-experiment-20261205/render/frames.json `
  logs/build/goal_audit/head-neutral-20261205/render/frames.json `
  --reference source --start 0.35 --end 1.70 --neutral-pitch -3
```

输出的 `frames.json` 使用现有 `StayStillMeshReview.Render` 入口。校准窗口需取每个候选中自然站稳的一段。
