# 昨天与今天 · 跨进程轮廓熟悉度验证

2026-12-24 隔离 Player。程序集修改时间 03:25:26，SHA256 a9b6b9b8d41cb26875d1830687ac30144228652eda845fdd09bb6e50fceec75a。八次启动的程序集摘要一致、初始负荷均为 0。EditMode XML 03:26:50，1187 通过、4 跳过。未安装、未切换自启。分支 codex/r07-seat-choice，未提交。

## 身体结果与选择

同时打开 FX_ROOM_RESULTS=1、FX_PRACTICE=1，仅隔离测试账号的 Balance 模式读取。角色先主动选择表面、获得视线回执、放下手中工作、坐下复描。只有 WakingRest.Attend 确认描完且有手部误差样本时，才将预期描线按弧长四等分的纵向差归一化，用 1/(1+4×平均指尖投影误差) 更新四维记忆。误差是参与权重，图形来自学过的轮廓，非从骨骼逆推。此前相似经历的偏向是人为设定的归纳偏好。既不训练策略，也不读取语言模型输出。基础程序可能仍尝试聊天健康检查。

新进程仅传 FX_PRACTICE_PRIOR，取上次独立账户的 practice.json。面向当前可见表面的简化几何特征来自场景网格数据，不是像素识别，不读取隐藏表面。只有空闲且无在途目标时，相似度正部乘以未熟悉度和剩余体力加入原有竞价。没有写入方位、目标编号或动作。原有 RTOS 负责接近、动作、放弃。记忆只表示一种近期轮廓倾向，水平方向、等高轮廓和多重爱好不在本次验证范围。

## 复跑与对照

用独立 FX_DAILY 构建及 Motion 运行时。控制台入口 scripts/daily/history_demo.py，包目录 E:/FuXuanLab/scratch/20261224-history，12 月 31 日过期。1、2 对应 first.json、second.json，分别来自 pastone、pasttwo 的实际回执。0 不带历史。T 练习、M 再看，新练习从零开始。没有将一天的时长当成已经验证。

私有桌面使用 scripts/daily/room_review.py BUILD ACCOUNT --experiment balance --choices --layout open --seed 7951 --day-start 21 --review-width 1024 --auto-seat --seconds 24，原始测试账户在 20261223-workshop-night。练习改为 closed 和 30 秒。练习一、二分别用 FX_SHARED_INK 为 0,1000,0,1000,0 与 1000,0,1000,0,1000。次日 FX_SHARED_INK 与 FX_OTHER_INK 为 100,900,180,1000,0 和 1000,100,840,0,920，反向组仅对调两条线。同一时间轴按首帧并排，不作速度变换。

| 测试 | 常规摆放 | 对调 | 练习记录 |
|---|---|---|---|
| 1 | nowone 左 | flipone 右 | 95 字节 |
| 2 | nowtwo 右 | fliptwo 左 | 99 字节 |
| 无历史 | blankhist 左 | neutral 左 | 0 |

仅验证首选和移动方向。每格一条，两个训练图案接近互为相反数，测试图是扰动近邻，未验证自然偏好学习、长时稳定或跨任务泛化。

额外入口实测 T 输入 97,5,85,6,94，完成后 M 恢复，常规布局首选右侧，相似度 0.770。修复重复退出时已有空 inbox 被拒的问题，复测该实例收到了退出命令并关闭。
