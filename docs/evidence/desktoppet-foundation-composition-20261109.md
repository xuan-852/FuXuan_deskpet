# DesktopPet 基础组件装配收口（2026-11-08 实现，2026-11-09 完整验证）

## 基线与变化

独立工作树 Build/w/main-review，分支 refactor/startup-creation-20261108，基线 main 4a60611（已推送）。仅修改 DesktopPet.cs、ProductComposition.cs、既有 ProductCompositionTests.cs。

DesktopPet.Start 原内联创建五个基础组件（PerformanceMonitor、MotionMemoryManager、WindowOverlay、MainThreadDispatcher、SystemTrayManager），各带一次 GetComponent/条件 AddComponent 分支，共 5 处。现集中为两个既有装配清单调用：

- AttachStartupFoundation：PerformanceMonitor；MotionMemoryManager 仍遵循“已有单例则不再添加”的原语义。
- AttachWindowFoundation：WindowOverlay、MainThreadDispatcher、SystemTrayManager。

窗口/线程/托盘的创建点保持在物理状态初始化之后、AttachFeatures 之前，与原顺序一致；性能监控仍在物理初始化前创建并订阅档位变化。DesktopPet 用同宿主 GetComponent 取得引用后保留原有事件订阅，没有新增管理器、接口或框架，没有删除任何组件。

日志文案变化：MotionMemoryManager 由“自动挂载了…（演武心经）”变为通用“自动添加了 MotionMemoryManager 组件”，其余四项格式不变；WindowOverlay 若场景早已挂载则不产生新增日志（与原行为一致）。

新增 ProductCompositionTests.FoundationAssemblyCreatesEachComponentOnce：inactive 宿主调用两个清单，断言五项存在，重复调用后宿主组件序列不变。不激活宿主、不触发托盘/窗口原生初始化。

## 验证（2026-11-09）

| 层级 | 结果 | 证据（主仓 logs/build） |
|---|---|---|
| Quick | 通过，19 秒，2026-11-08 | foundation-quick.log |
| EditMode | **398 total / 394 passed / 0 failed / 4 skipped**，2026-11-08 | foundation-tests.log；独立 XML 本工作树 logs/build/foundation-test-results.xml |
| 完整 Player | 通过，29 秒，CPU 峰值 24%，2026-11-09 | foundation-player-20261109.log |
| startup-only | 初始化/窗口切换/自退出/零异常/生产记忆存在性、hash、mtime 零污染通过，2026-11-09 | foundation-smoke-20261109.log |

Player：C:/Users/25295/AppData/Local/Temp/opencode/foundation-20261109-player/DesktopPet.exe；隔离数据 C:/Users/25295/AppData/Local/Temp/opencode/fuxuan_smoke_test_foundation_20261109。统一 -NoKill -MaxCores 4、增量缓存、BelowNormal，未覆盖正式 Build。启动驱动来自原主工作区已有 startup-only 脚本。

Player 日志确认 PerformanceMonitor、MotionMemoryManager、MainThreadDispatcher、SystemTrayManager 均由装配清单添加，DesktopPet 初始化后 WindowOverlay 正常接管窗口透明层，HybridRenderer 完成初始化，测试命令触发退出清理。WindowOverlay 未出现新增日志，说明宿主上已存在，与清单“优先复用”一致。

2026-11-08 的完整构建曾因独立 Live2D 研究作业占用 Tuanjie 被拒，未终止该作业；2026-11-09 编辑器空闲后补完，证据日期已分开标注。

未验证：真实 GUI 性能档位切换、托盘菜单交互、Windows 关机/注销和真实用户会话退出；startup-only 不覆盖这些。也未验证外部宿主依赖 DesktopPet 自动补齐基础组件的兼容路径（本步仍保留同宿主复用，不保证跨宿主）。

## 保存

仅本地提交，未推送。
