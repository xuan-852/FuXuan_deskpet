# 工坊三轮 · 安静下来以后

2026-12-23 本机。研究分支 `codex/reading-acceptance-pm`。只动隔离 Player 和工坊，R30 日用入口、主干和服务不变。用户要求把三项工作合并审查，所以同时复核 C01、C05 与 L05 各自的入口和证据。

## 哪些已经复核

- C01（Mail #1078，`3233807e`）修正跨层级联删除的恢复顺序。对 6 个部件的 720 种排列复核删除和撤销。覆盖结构模块，未证明模型能从自然语言生成可辨识的物体。
- C05（Mail #1077、#1082，`13e376fb`）旧事件、重连和不同时间字段不可比时不能点亮完成信号。只读模块通过，尚未连生产 Bridge。
- Node 用例可用 `node --test scripts/test/reading/task-lamp.test.cjs scripts/test/reading/lightcraft-schema.test.cjs scripts/test/reading/lightcraft.test.cjs` 复查，共 45 项通过。没有把三项算成已经在同一运行时打通。
- L05 由 BlueLake 接管。书阁的选择路径绕过日常姿态入口，因此在书阁已选择放松且没有其他控制者时，向原有小脑开放双手，保留视线与移动权。实际重心、腕部进展、紧张程度影响选择，注意力释放会放松眼睑。无逐帧动画、按秒触发的待机序列或对开匣单独写的响应。
- 初次 P7 发现旧 Motion 目录内 `m18_motion_body.py` 与当前锁定版本不同。回退到 M4 的一轮作废。隔离包内使用仓库 LF 文件并核对 M13Link 规定的摘要。未修改原安装。
- P7 的两手收拢未反馈给房间的用力计算。右栏那种初始条件下 40 秒后负荷从 0.1993 涨到 0.5330。P8 用前一轮支撑意图和两腕实测共同判断，单侧抬手、持物和走动不会获得这笔恢复。支撑是运动状态估计，未测物理接触力。

## 隔离复现

使用 FX_DAILY 私有桌面、隔离账号、禁止云端。P8 的 DesktopPet.exe 修改时间为 2026-12-23 12:56:45。两次 40 秒采集均在第 5.25 秒向自己的呈现窗投送开匣消息，未投送角色动作。右栏只继承同一构建第一次 11 秒片段的末尾负荷。合片为 30 fps 同步并排，单栏 1024 × 576。保留起止，采样缺口延续前帧，未改变动作速度。局部片为固定区域放大。没有真实键鼠、正式安装、半小时后台或独立观众验收。

```powershell
$common = @('--experiment','balance','--layout','closed','--seed','7951','--day-start','21','--review-width','1024','--choices')
python -B scripts/daily/room_review.py "$t\P8" "$t\prior8" @common --seconds 11
python -B scripts/daily/room_review.py "$t\P8" "$t\fresh8" @common --seconds 40 --event 5.25,0.872,0.586
python -B scripts/daily/room_review.py "$t\P8" "$t\quiet8" @common --seconds 40 --event 5.25,0.872,0.586 --carry-from prior8
python -B scripts/daily/room_review.py "$t\P8" "$t\cover8" @common --seconds 20 --cover-test --carry-from prior8
```

## 复核结果

- P8 构建标识 `86b9d6295858008349ecb91dd0d241149767344d55749024fc85a567fc9dbc43`。Quick 和隔离构建均成功。RunTests 新 XML 修改时间 12:57:50，1136 项中 1132 通过、4 跳过、0 失败。包含持物让权和单腕、双腕恢复的回归用例。
- 两栏点击实际分别在 5.272 和 5.274 秒命中。左约 17–23 秒收手，随后走近匣子、举信，右约 22 秒收手后停留至片尾。收手期间左侧负荷 0.1096 → 0.0659，右侧 0.2489 → 0.0688。左侧后来举信，片尾已达 0.9036。此处仅用数据检验恢复方向。右侧后半段双手仍像悬着，最后十余秒轮廓变化很小。能看出两种选择，单看右侧较难读出在歇息，保留独立复核。
- 左 1181 个样本，最大间隔 66.28 ms。右 1179 个样本，3.138 秒处有一次 78.61 ms 间隔。两栏合片 1200 帧。并行采集时存在负载，未通过无卡顿验收。
- 遮挡另用同构建私有桌面的不透明窗口。4.809、6.813、10.816 秒分别为遮一半、全遮与移开。日志对应 PartialOcclusion、FullOcclusion、Visible，观察样本均为 0。20 秒 600 帧。只录了被遮挡的呈现层，无法直接看到盖在上面的窗口。
- [40 秒原速同屏](file:///E:/_FuXuan_Archive/20261223-FX-Repose08.mp4) 与 [同段局部](file:///E:/_FuXuan_Archive/20261223-FX-Repose08-Detail.mp4) 修改时间均为 12:58:52。[遮挡时的底层录像](file:///E:/_FuXuan_Archive/20261223-FX-Repose08-Cover.mp4) 修改时间 12:58:38。
