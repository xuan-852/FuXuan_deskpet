# RTOS 回归、动作标定与 V3 数据准入证据

日期：2026-12-04。任务来源：Agent Mail `#330`。执行会话最初名为 RedHarbor，发现同名并行窗口后注册为 MaroonBasin；阶段一提交为 `0428c54`。本文只记录实测结果，V3 训练与接入尚未完成。

## 阶段一

新增 `PerchRtosRegressionTests` 16 例：四通道两小时半衰期、时钟分步等价/非法时间、五维人格五天半衰期、关系保留、独立保存重载不重复应用离线窗口、无效日期、真实骨架手部与大腿接触范围、微动幅度与连续性、坐立时间契约、头顶投影和输入心流/隐私边界。实现只增加可测时钟与人格衰减标记，没有新增程序化表演。

| 验证 | 真实结果 | 证据 |
|---|---|---|
| `build.ps1 -Quick -NoKill -MaxCores 4` | 通过 | `logs/build/redharbor-330-quick.log` |
| `build.ps1 -RunTests -NoKill -MaxCores 4` | 568 total / 564 passed / 0 failed / 4 skipped | `logs/build/redharbor-330-tests-r2.log`、`logs/build/goal_audit/redharbor-330/stage1-test-results.xml` |
| 隔离完整 Player 构建 | 通过，正式 Build 未覆盖 | `logs/build/redharbor-330-player.log` |
| 完整 `runtime_smoke.cjs --exe ... --keep-artifacts --verbose` | 全部 UI/外置窗口命令、三档尺寸、零 NRE、生产记忆零污染 | `logs/build/redharbor-330-smoke.log` |

Player 位于 `C:/Users/25295/AppData/Local/Temp/opencode/fuxuan-330-player/DesktopPet.exe`；隔离数据与截图位于 `C:/Users/25295/AppData/Local/Temp/opencode/fuxuan_smoke_test_redharbor_330/`。构建脚本自带 `FU_XUAN_DATA/.test_mode` 隔离。

最初两项新增测试失败来自 Unity 对极小单帧四元数角度的舍入；改成同时检查累计可见幅度与逐帧上限后全绿。工作区已有的 `MotionCerebellumTests` 起身前倾/45% 前双足支撑测试也通过，但由其他会话新增，未纳入本次独立提交。

更正旧邮件 `#323`：重复 `Load()` 本身不会把衰减累积到磁盘，正常 `RecordInteraction()` 也会推进交互日期，因此撤回“仅重启就过度衰减”的 P1。新 `lastBaselineDecayDate` 防护的是衰减后另行 `Save()` 再重载路径；测试直接复现并验证该路径。

## 阶段二产物

历史盲评 110 行来自 95 个独立源区间，与 403 条候选不存在精确区间匹配，仅 13 条部分重叠；不能把 293 当作剩余未评数。`accepted=264 / rejected=139` 是机械筛选状态，139 条未导出 NPZ 是预期。264 个源格式 NPZ 共 29,965 帧：NaN=0、无效四元数=0、最大单帧角 31.13°。

| 独立批次 | 切片 | PNG | 30Hz 帧 | 独立源 take | 范围 |
|---|---:|---:|---:|---:|---|
| `expansion_330` | 328 | 656 | 37,478 | 44 | 264 原 accepted 精确区间 + 64 新切片；305 CC-BY-4.0、23 CMU 研究用途 |
| `expansion_330_accad_raw` | 23 | 46 | 2,783 | 9 | 从 SHA-256 匹配的本地 ACCAD ZIP 补切四秒上身表达；train=6 / validation=8 / test=9 |

两批合计 351 条、702 张图、40,261 帧。新增切片是已有原始录制的补切，不代表新增表演者。前者拟新增 100 条中有 36 条因 45–180° 单帧关节跳变被剔除。导出最大单帧角为 44.43°；ACCAD 最大 34.31°。所有导出数据通过完整 21 骨骼有限数值、旋转基、跳变及接触范围检查，所有图片逐格非空。

每条动作分别有六时间帧图和同一中间姿态的六视角图。23 骨骼源格式经过现有物理重定向，未用骨骼改名伪造目标坐标系。镜像反射相对于官方绑定姿态的世界变形，再重新局部化；真实切片双镜像最大误差 `1.19e-6`，旋转行列式最小 `0.99999982`。镜像保留来源分组与 split，独立 take 数不翻倍。

全量 V2 审计另发现 `67/965` 片段存在超过 45° 的单帧关节跳变（100STYLE 14、CMU 53），主要位于前臂与小腿；此前仅脚踝门禁无法覆盖。结果位于 `logs/build/goal_audit/redharbor-330/v2-all-joint-integrity.json`。

## 盲评与后续门槛

已探测并运行四独立通道：`gemini-2.5-flash`、`glm-5.3-flash`、`deepseek-v4.1-flash-1017`、`hy4`。旧 `gemini-flash` 返回 404，已停止该名称；HY4 原先没有最终 JSON，改为关闭思考输出并增加预算后探测成功。错误的 0–1 尺度票被拒绝，未转换成有效 1–5 票。

运行器缓存绑定两张图的 SHA-256，配额/访问错误停止该通道本轮排队；其他可用通道继续执行。聚合要求至少三独立裁判，四路文件时至少三票语义一致，任一拒绝或伪影均剔除；缺票仍在分母中。骨架只能初筛，不能证实衣袖穿模或手指形状，镜像也需要自己的实模复筛证据。

最终停止点：Gemini 主池 328/328、HY4 327/328（1 条超时）、GLM 76/328、DeepSeek 仅探测 1 条。ACCAD 为 Gemini/GLM/HY4 各 23/23、DeepSeek 0 条（无最终答案/超时后熔断）。两批严格聚合均 **0 通过**。

停止长批有决定性依据：Gemini 与 HY4 的已完成票按既定硬剔除规则，使主池最多只剩 4 条可能通过，ACCAD 最多 0 条；即使余票全部优秀也达不到 40 条。GLM 队列在保存 76 票后终止，状态写为 `stopped_decisive_admission_failure`，未继续消耗 DeepSeek。没有声称四路完整跑完，也没有放宽门槛。每批 `curation_statistics.json`、`curation_report.md`、`admission/admission.json` 保留真实结果和可续跑检查点。原 264 候选已有精确预览 264 条，其中精确三裁判覆盖 52 条，其余 212 条仍未满足完整票据；不能把“已渲染”记为“已盲评通过”。

Python 全量最新为 **40/40 通过**，包括图哈希过期与镜像独立实模证据回归；日志为 `logs/build/redharbor-330-python-tests-snapshot.log`。此运行还包含另一会话随后加入的测试，不能把总数全称为本次新增。

独立提交快照移除未提交 StayStill 依赖后，13 项本次专属 Python 回归通过；提交按 LF 规范化，与已测快照逐文件一致。共享工作区的 StayStill 扩展、原运行时代码和其余测试差异保留给对应会话，未纳入本次提交。

阶段三与四尚未进入验收：未达到可发布独立动作 40 条、实模通过表达增强样本 160 条；尚无本轮 V3 模型、ONNX 对齐或 `<2ms` Unity 推理证据。既有导出清单的 CPU 推理 P50 为 V1 `4.08ms`、V2 `5.88–10.77ms`，不能拿异步调用提交时间冒充推理耗时达标。待数据与实模门槛通过后再进行 18D daily + 段级意图/慢潜变量架构、训练消融与五情景终验。

运行时证据边界：本轮 EditMode 没有直接执行 Windows Player 专属的 4Hz 感知采样分支；已测的是其输入门控与投影边界。完整 Smoke 验证启动、UI、抓取注入和记忆隔离，不等于五个目标情景的连续动作自然度终验。

并行窗口新增的 StayStill 许可扩展及其他运行时代码修改另行协调，未作为本次生成批次的来源或验证结论。
