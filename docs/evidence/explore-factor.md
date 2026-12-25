# 双因素实机诊断 · 2026-12-24

仅限隔离 Player（Assembly-CSharp.dll 01:54:59，SHA256 前缀 f4599ee09d1c）。在 codex/r07-seat-choice 工作区完成。未改安装、自启和网站。编译及 EditMode 通过，01:56:24 的 XML 为 1185 通过、4 跳过。额外四个测试分别核对开关组合与实际腕部授权。时间为本机时间。

复跑时设置 FU_XUAN_BUILD_DAILY=1 构建，保留原有 Motion 运行文件。每次用独立新测试账户，FX_ROOM_RESULTS=1，FX_ROOM_PROBE 分别为 A、B、C、D，运行 scripts/daily/room_review.py BUILD_DIR ACCOUNT --experiment balance --choices --layout exchange --seed 7951 --day-start 21 --review-width 1024 --auto-seat --seconds 125。仅放宽隔离工坊 balance 的时长上限到 130 秒。账户为 E:/FuXuanLab/scratch/20261223-workshop-night/fac{A,B,C,D}0，证据随 scratch 到期。无用户输入，目标和时机均由现场选择。只按可见性变化、当前占用和可操作属性处理，无新增物件专用分支。

|组|控制动机|轻量比量|从选中新表面到释放目标|左腕进度峰值|托举稳定度峰值|后续|
|---|---|---|---:|---:|---:|---|
|A|关|关|1.84s|0.11|0|复描|
|B|开|关|3.47s|0.71|1|复描|
|C|关|开|1.90s|0.61|0|复描|
|D|开|开|3.47s|0.67|1|未见复描|

按 player.log 的 Factor 首次 base 记录到目标切换统计。四组新目标相同。基线有稳定视线时操作分峰值 0.082，托举门槛 0.33。B 首次有效观察额外加分 0.571，触发既有托举。增益为实验干预，不代表学会了探索或值得在生产直接调高。C 用眼前表面相对方向和焦点强度产生不接触的手势，观察任务仍然不变，不能凭手腕抬高证明精确比量。D 的托举排斥比量，不能估计两者同时执行的增益。

B 和 D 在录制时序、观测清晰度和姿态上存在差别。B 退出前熟悉度约 0.40，D 约 0.38，D 退出时工作 0.887、休息 0.896，未决事项仍有两项。RoomBalance.NoteObservation 和 RoomAttention 的学习完成条件要求熟悉度严格超过 0.38，WakingRest.Step 会拒绝未完成图样。日志熟悉度只保留两位，未直接记录 settled，这是一条待验证的断点，不能把差异归因于多开一个身体技能。每组单次，无跨布局泛化结论。