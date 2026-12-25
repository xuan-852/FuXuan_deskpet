# 长台边的一分钟 · R08 盲评材料

2026-12-23。仅备片。R07 尚待独立审核，R08 未正式解锁。下方不预填观众结论。

先看[随机单帧](file:///E:/FuXuanLab/scratch/20261223-r07-seat/R08-frame.png)，再看[最后十秒](file:///E:/FuXuanLab/scratch/20261223-r07-seat/R08-end.mp4)，最后看[完整一分钟](file:///E:/_FuXuan_Archive/20261223-FX-R08-Minute-b5.mp4)。前两项是盲评抽样，保留至 12 月 30 日。请分别记下她在看什么、接下来可能做什么、哪一刻像在等指令，以及你愿不愿意继续看。允许回答看不懂。原话、误读、反例均待收集。

### 复现与限制

分支 codex/r07-seat-choice。b5 隔离 Player 位于 E:/FuXuanLab/scratch/20261223-r07-seat/b5，Assembly-CSharp.dll SHA256 为 fc906e4e63524e4d3411bbc5e6b32dc51266d38a5fec138b81fe559982efd9f3。私有桌面，MotionBricks，实寸 1024 × 576，原速静音。无输入原片 20:53:56，1758 次画面提交，按时间戳编码为 1800 帧，最大间隔 67.51 ms，未插值。抽样帧取 50.867 秒。最后十秒取 50 至 60 秒。无真人盲评、原生键鼠或日用版验收。

沿用 [R07 复现参数](rest-ledge-player.md)，将 b2 改为 b5，用全新账号。统一参数为 --experiment balance --choices --layout closed --seed 7951 --day-start 21 --review-width 1024。只指定环境与初值，无坐下、重画或起身指令。下表给出各次额外参数。复拍须改名，继承时同步改名。

| 账号 | 额外参数 |
| --- | --- |
| r08b5_free | --seconds 60 --auto-seat |
| r08b5_work | --seconds 41 |
| r08b5_a | --seconds 32 --auto-seat --event 18.5,0.075,0.577 |
| r08b5_b | --seconds 32 --auto-seat --carry-from r08b5_work --event 18.5,0.075,0.577 |

两组原片分别为 20:55:09 和 20:55:53。只继承实测负担 0.8946，后续观察机会随选择分化，不能把所有差别单独归因于体力。通过 PostMessageW 在 18.506 和 18.522 秒投递窗口消息，最大采样间隔 66.33 和 60.53 ms。[同屏对照](file:///E:/_FuXuan_Archive/20261223-FX-R08-Light-b5.mp4)保留全部 960 帧。复查时注意远处目标是否清楚、手腕是否生硬及衣袖遮挡。实施者看片不能替代独立观众。
