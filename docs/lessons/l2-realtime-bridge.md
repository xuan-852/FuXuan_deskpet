# L2 实时姿态桥接入与隔离验证要点

- **跨进程单调时钟对齐**。Unity Mono 运行时的 `Stopwatch.GetTimestamp()` 在 Windows 上可能与原生 `kernel32.QueryPerformanceCounter` 使用不同基准起点；SharedMemory 帧龄与端到端延迟测量必须在 Python 与 C# 两侧均直调 `QueryPerformanceCounter` / `QueryPerformanceFrequency`，避免跨进程负延迟或误判过期。
- **正式入口与隔离验证边界**。独立研究 Player 的验证结果不能替代正式 `code/desktop_unity` 入口门禁。正式桌宠通过显式开关 `--l2-realtime` 接入 `MotionCerebellum` 与 `BodyPoseCommit`，默认模式零开销保留经典 M4、抓取与行走优先级；失联或超期（`> 80 ms`）经 SmoothStep 平滑交回真实本地姿态，并用 Windows Job Object（`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`）保证应用关闭时回收活跃 Python 后台子进程。
- **离线隔离构建与测试隔离**。验证未合流分支时不得在缺少 `Library/` 缓存的临时 worktree 启动 Unity Editor，应复制到含本机 `ChatConfig` 与 `Library/` 的隔离目录，并通过 `FU_XUAN_BUILD_OUTPUT` 输出至独立目录以保持生产 `Build/DesktopPet.exe` 零改动；同时严禁提交 `ChatConfig` 或使用 `git add -A`。
