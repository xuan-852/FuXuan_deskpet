# R07 · 长台和站立休息的联调实录

2026-12-23，BlueLake，分支 `codex/r07-seat-choice` 工作区。隔离 FX_DAILY Player，未提交，未安装。正式版和真人输入还未验收。

## 20:57 补充 · b5 隔离复验

先看 [R08 静音评审页说明](rest-minute.md)。原工坊提交保留 b2 的时间与证据，以下是后续联调，实施者不自行通过 R07。

- [一分钟前后对照](file:///E:/_FuXuan_Archive/20261223-FX-R07-Evolution-b5.mp4)，20:54:38。左 b3 20:46:44，右 b5 20:52:17，同一启动条件，无输入，原速从各自首帧开始。b3 已看过图案但没有坐姿回想。中间的 b4 20:50:10 有图案，后半段脸却转向观众，手腕也垂下。b5 调整近处视线深度，按头部位置和坐姿朝向建立投影面，手指方向随手臂离开支撑而变。原片账号 r07b3_free、r07b4_free、r08b5_free。
- 已观察且有轮廓的物件才可写入短时印象。坐稳并有支撑可降低尝试成本。手臂参与度取坐姿层的接触权重，属于动画反馈，非实测受力。推进还要有眼头注视回执。新刺激可让位，保留未完进度，消耗记忆强度。每次完成的轮廓不会靠等待自动重播。图形源自现有物件的标记点，未验证任意物件或自由绘图。
- [灯光对照](file:///E:/_FuXuan_Archive/20261223-FX-R08-Light-b5.mp4)，20:56:02。左侧描到 0.32 时停下，随后从 0.32 继续到 1。右侧没有观察印象，放下手转向灯后回到托腮。两边均未起身。不能由此推断必然起身或证明真人交互。
- 本轮 Quick 成功。另跑 RunTests，2026-12-23 20:57:12 的 logs/build/test_results.xml 共 1181，1177 通过，4 跳过，0 失败。新增 SeatedRecallNeedsEarnedDetailAndFollowsFacingInsteadOfOldDeskSide 通过。

## b2 历史记录

## 给评审者

- [同一盏灯，两个经历](file:///E:/FuXuanLab/scratch/20261223-r07-seat/R07-light.mp4) 20:21:08。32 秒，两栏原尺寸 1024×576，未删段。13 秒，两边都收到相同的灯光变化。左边起身，走到灯旁查看，随后重新寻找休息位置。右边放下托腮的手，看了一眼又继续休息。没有开灯或修理灯的操作。
- [同样疲劳，打断来源不同](file:///E:/FuXuanLab/scratch/20261223-r07-seat/R07-interrupt.mp4) 20:20:10。32 秒局部等比例裁切。左边同上右栏，右边 13 秒点角色引发呼唤，22 秒再点身后的匣子。比较 13–18 秒时仅第一次输入不同。通过私有桌面 PostMessageW 投递 WM_LBUTTONUP，未用真人鼠标，未作原生手动验收。
- [没有长台](file:///E:/FuXuanLab/scratch/20261223-workshop-night/r07_absent/room.mp4) 20:16:34。使用同一高负荷，22 秒，选择站立放松。另有 r07_call2 20:17:44 为模拟 recall 的诊断录像，未用于同屏。

## 复现和证据范围

构建目录 E:/FuXuanLab/scratch/20261223-r07-seat/b2，Assembly-CSharp.dll 20:13:17，SHA256 b9874853eb8d7eb51b76baac38eeb62d0a511c5956e6e8ab87f97138f10bd7f0。旧 b1 中曾出现刚起身就丢掉目标折返，b2 让意图在行走途中延续，观察回执、代价和控制权改变可令它终止。工坊的 R06 演示不参与选择。决策沿用 RoomBalance 和 RestAttention，通过 RoomSeatSkill 及原姿态链执行。

以下命令须在仓库根执行，目标账号须全新，构建需带 Motion 运行时。仅继承前一段实测负荷，其他记忆不跨账号转移。旧录制的 r07_brief 和 r07_work 末值分别为 0.1988 和 0.8697，重录不保证数值相同。测试环境指定 21 时、种子和事件，未指定坐姿、坐下时间、离开时间或目标。时间按各段录像起点，原始日志的时钟包含启动预热。

```powershell
$b='E:/FuXuanLab/scratch/20261223-r07-seat/b2'
$n='E:/FuXuanLab/scratch/20261223-workshop-night'
$common=@('--experiment','balance','--choices','--layout','closed','--seed','7951','--day-start','21','--review-width','1024')
python -B scripts/daily/room_review.py $b "$n/newbrief" @common --seconds 11
python -B scripts/daily/room_review.py $b "$n/newwork" @common --seconds 41
python -B scripts/daily/room_review.py $b "$n/newlight" @common --seconds 32 --auto-seat --carry-from newbrief --event 13,0.075,0.577
python -B scripts/daily/room_review.py $b "$n/newtired" @common --seconds 32 --auto-seat --carry-from newwork --event 13,0.075,0.577
python -B scripts/daily/room_review.py $b "$n/newtap" @common --seconds 32 --auto-seat --carry-from newwork --event 13,0.590,0.568 --event 22,0.872,0.586
python -B scripts/daily/room_review.py $b "$n/newabsent" @common --seconds 22 --carry-from newwork --event 13,0.075,0.577
```

记录原片位于 E:/FuXuanLab/scratch/20261223-workshop-night/ 下的 r07_light、r07_tired、r07_tap 三个目录内，文件名 room.mp4，修改时间 20:15:29、20:15:52、20:18:58。主对照最大采集间隔 66.67 和 65.92 ms。坐姿中段仍有长时间托腮，右后方目标的视线方向不够明确。没有把记忆动作或真人盲评计入这两条录像的结论。

## 后续联调边界

第三轮工作区额外接入 WakingRest 既有的轮廓记忆，只有先前真实观察留下可用印象才可提供手腕目标。Quick3 被 Bee 内部构建错误中断，系统同时出现 Windows 提交内存不足。20:24:14 使用引擎自带 Roslyn，基于 FX_DAILY 的 Bee Player 响应文件关闭源生成器并限单线程，独立编译成功。此结果只覆盖运行时代码类型检查，未生成第三轮可运行构建，未验证坐姿回忆，未跑完本轮 EditMode，不应将上述 b2 实录记为该功能通过。旧版 b1 的活动记录只作诊断，保留 b2 作为复查构建。r07_call 第一次因 MotionBricks 回退未产生录像，已隔离停用，r07_call2 与 r07_tap 分别复拍成功。
