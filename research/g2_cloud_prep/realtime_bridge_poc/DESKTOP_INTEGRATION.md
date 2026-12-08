# 路线 A 透明桌宠集成验收

本候选从 `main@4413ac7` 建立。R2 第 15 轮权重与研究证据在 `research/g2-cloud-prep@3b3e5f9` 封存。集成用隔离 Tuanjie Windows Player 加载官方符玄模型与衣发配置，重用 Unity 的 `BodyPoseCommit` 提交路径。实际 HWND 使用 Win32 无边框、穿透和透明色键。本次生成的 Player 存放在独立试验构建目录。

## 运行与验收

在这份工作树和具备依赖的本地 Python 环境运行以下命令。官方美术资产以只读输入复制到独立测试工程，测试代码不会启动生产应用。

```powershell
$bridge = 'research/g2_cloud_prep/realtime_bridge_poc'
python -B "$bridge/build_bridge_player.py" --editor 'D:/Unity/editor/2022.3.62t7/Editor/Tuanjie.exe' --render-assets 'D:/Unity/projects/Desktop_per_pro/code/desktop_unity/Assets'
python -B "$bridge/verify_desktop_trial.py" --output "$bridge/desktop_recheck"
```

桌宠模式通过 Player 的 `--desktop --tuned` 启用，使用 `--backend-python`、`--backend-script` 与 `--backend-policy` 配置后台及权重。验收注入参数 `--desktop-test` 只由验收入口传入。Player 以 Windows Job Object 拥有后台进程，切换连接时采用新共享内存名和新代次。失联先回到本地站姿，随后进行一次自动重连尝试。应用关闭时由 Job Object 回收尚在运行的后台。

目标混合独立于 Unity。Clip 0 → 1 → 2 的切换按 250 ms smoothstep 混合当前与前瞻参考，再交给同一个 41 维 Actor 和 500 Hz 物理环路。FXP1 继续按 60 Hz 发布，Player 约 124 Hz 轮询、约 62 FPS 渲染。鞋底保留原一次性 +1.12 mm 校准，衣发运行隔离站姿子步配置。

## 2026-12-08 实机结果

Windows 桌面合成试验连续 44 秒。透明窗裁切区域的八张实际桌面合成图均透出置于其后的已知测试背景，窗口样式检查通过。对照数据保存在 [实测报告](desktop_trial_final/desktop_report.json)。

| 指标 | 结果 |
| --- | --- |
| 前台帧率 | 61.89 FPS |
| 姿态帧跳过 | 0/2340 |
| 桥接写帧到骨骼提交 P99 | 8.29 ms |
| 未限速 RTF，Clip 0 / 1 / 2 | 0.401 / 0.422 / 0.324 |
| 断连 | 16.00 秒后台退出，末帧龄 86.03 ms 触发回退，约 353 ms 完成本地渐变，18.61 秒恢复 Live |
| 两段运行物理安全 | QP 零失败，峰值力矩 51.27 N·m、最低单足 113.19 N、峰值足滑 9.92 mm/s，恢复后的末秒 501/501 |
| 切换首帧参考方向跳变 | Clip 0 → 1 从 1.626° 降到 0.279°，Clip 1 → 2 为 0.160° |

从 [待机](desktop_trial_final/desktop_0.png)、[切换中](desktop_trial_final/desktop_1.png)、[Clip 1](desktop_trial_final/desktop_2.png)、[断连回退](desktop_trial_final/desktop_3.png)、[恢复](desktop_trial_final/desktop_4.png)、[Clip 2](desktop_trial_final/desktop_6.png) 可查看实际合成画面。

此候选保留原生产构建。Clip 2 运行中飘带仍有横向展开，手势期关键帧鞋底也测到高于原静态校准范围的偏差，最大约 +2.53 mm。该隔离试验覆盖动作与窗口呈现，正式桌宠的交互与多显示器呈现尚未验收，成果留在集成分支。
