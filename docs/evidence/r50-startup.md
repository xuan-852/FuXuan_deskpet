# R50 开机接管与长帧恢复

2027-01-01，北京时间。R49 基线为 bb29af21。安装前隔离 Player 的 DesktopPet.exe 与 Assembly-CSharp.dll 修改时间为 23:22:33，R50 构建标识为 9104759f9fdf4eee8f2d036172d85adc。复测目录为 E:\FuXuanLab\scratch\20270101-R50。

## 故障与修复

开机入口 FuXuanLatest 选中了 R49。22:46:55 启动的日用进程与当日下午正常运行的 R49 具有相同程序集和日用配置。22:47 与 22:48 分别出现约 15 秒和 12 秒的长帧。23:16:40 的 before.json 仍显示基础身体 M4 输出、M17 loading、决策 pending，感知、意图与动作目标计数均为零。

旧 DesktopPet.Update 把超过十秒的间隔视为休眠并暂停。WindowOverlay 在没有之前的系统暂停回调时提前返回，暂停未解除。R50 把显示恢复和暂停归属分开。单独的长帧只请求恢复显示，保留主动暂停、隐藏与拖拽控制。DWM 重建仍有等待期，后续暂停取消过期的恢复请求。

- r50.yaml 启用 motion.startup50。首次交接前的可恢复通信失败或超时只允许重试一次，释放原进程后等待两秒，保留原因与重试次数。交接后沿用已有的恢复逻辑。主动控制不计入交接超时，结构性缺失会明确降级。
- health.startup50 在现有心跳读取 14 个端口，覆盖感知、决策、规划、动作提交和呈现。两个采样之间计数要前进，目标、提交与下发数要相等，M17 必须已经呈现，无组件失败，才报告 startup-health=ready。停滞时查看 startup-missing、motor-startup-block、motor-startup-failure 和 motor-startup-retries。监测组件只读，不驱动角色。
- 运行 scripts/test/component_runtime_report.py 时传入实时 runtime-assembly.json、--live、--require-activity 及 --profiles 配置目录。R50 会同时核验新健康信号，旧配置保持兼容。ready 仅指桌面身体链路，不证明云端对话、工具或真实屏幕理解已验证。

## 隔离对照

同一屏幕位置 x=0.9750714898109436、种子 247。每次独立测试目录和私有桌面，长帧只作用于新建测试子进程的主线程。启动组关闭真实屏幕采集，统计每个用例 startup.json 中最后一次心跳。

| 场景 | 版本 | 采样时间（秒） | 决策次数 | 结果 |
| --- | --- | ---: | ---: | --- |
| 普通启动 OldClean | R49 | 21.727 | 60 | 正常 |
| 普通启动 NewClean | R50 | 21.566 | 64 | ready |
| 启动中停顿 15 秒、12 秒 OldCold | R49 | 51.970 | 0 | M4 仍输出 1096 帧，M17 一直 loading |
| 同上 NewCold | R50 | 51.912 | 85 | 同样 1096 帧，感知、决策、下发同步增长至 85 |
| 接管后两次停顿 AfterStart | R50 | 56.814 | 84 | 两次临时回退后恢复 ready |
| 首个测试运动进程断开 Reconnect | R50 | 26.602 | 75 | 重连一次，11.575 秒采样已 ready |

复现时使用独立含 MANIFEST.json 和 player 的任务目录，将其赋给 $q。用例名每次取新值。旧版通过 CEILING_PLAYER_TASK 指定相邻的 R49 隔离构建目录名，配合 r49 参数。切回新版前清除该进程环境变量。

```powershell
python -B scripts/daily/ceiling_run.py $q boot 53 ColdAgain gaps 247 r50 0.9750714898109436
python -B scripts/daily/ceiling_run.py $q boot 58 AfterAgain after 247 r50 0.9750714898109436
python -B scripts/daily/ceiling_run.py $q boot 28 RetryAgain retry 247 r50 0.9750714898109436
```

Full50 是同构建的 155 秒双屏输入回放。固定机位，原速 30 fps，4650 帧全解码，4521 个原始采样。副屏有工作时，主屏角色左侧星盘可见 20.654 秒。88.615 秒出现遮挡，3.671 秒内移动 162 像素并确认 settledClear。另有蝴蝶与锦鲤。成片 film.mp4、输入 case.json、采样 trace.csv、plan.csv、timeline.csv 与 review48.json 一同留存。验证后释放原始帧，见 storage.json。

Quick 与完整日用 Player 构建成功。EditMode 的 edit2-results.xml 修改时间为 23:21:58，2065 通过，6 跳过，0 失败。新增 27 项通过。运行报告单测 18 项通过。未重启 Windows、未实际休眠，双屏工作与遮挡均为隔离输入，不能据此推断每次真实登录的结果。
