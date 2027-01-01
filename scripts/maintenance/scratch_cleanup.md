# 符玄临时产物清理

`scratch_cleanup.py` 只处理 `E:\FuXuanLab\scratch` 下按日期命名的直接子任务。默认输出预演，不写报告、不修改文件。旧的 `--apply` 参数被拒绝。目录过期只触发检查，整目录清理已停用。

## 本机维护

- 用 `python -I -B -X utf8 scripts/maintenance/scratch_cleanup.py` 查看当前候选。
- 在按项目规约建立的临时任务中设置 TEMP 和 TMP 后，用 `python -I -B -X utf8 scripts/maintenance/test_scratch_cleanup.py` 跑隔离测试。需要 Windows 和 NTFS。
- 用 `scripts/maintenance/install_scratch_cleanup.ps1` 预览现有计划任务的更新。核对脚本哈希，传入 `-Install -ExpectedSha256 <审核过的摘要>` 发布。Python 变更后用 `-PythonExe` 指向真实的本机 Python 3.13 可执行文件并重新发布。
- 发布仅更新当前普通用户的 `FuXuan-ScratchCleanup`。它沿用原日程和供电要求，允许错过后补跑。发布副本按哈希命名，位于 `%LOCALAPPDATA%\FuXuan\StorageMaintenance`，不受项目分支切换影响。源码变更后需要重新发布。
- 用 `Get-ScheduledTaskInfo -TaskName FuXuan-ScratchCleanup` 核对时间和结果。结果为 0、`E:\FuXuanLab\scratch\_cleanup_report.md` 已更新且脚本摘要正确、实际文件状态符合预期，三者一起作为验收依据。中途断电时先看发布目录中的 `retirements.jsonl`，核对尚无 `retired` 对应行的 `verified-pending`。

## 自动处理边界

- 仅在 `--scheduled` 下执行。清单需含有效的 owner、task、created、expires。缺失、无效、未到期、带留存标记或可识别的正在使用的任务会跳过。保护网站两个发布入口提及的任务。发现工作树、联接、活动或保留标记即跳过。识别不到的动态引用仍需人工审核。
- 单次最多处理 16 GiB。开始处理文件后，超过 15 分钟不再启动下一项。单个超限文件保留。报告列出大任务的逻辑大小，含共享数据，不能据此相加估算可回收空间。E 盘剩余低于 100 GiB 或较上一份报告下降超过 5 GiB 会在报告中提示。
- 未单独批准的录屏原件，只对超过 48 小时、有同目录采样或时间轴、至少 64 MiB 的指定录屏名尝试 NTFS 原位压缩。检查独占访问、文件标识和压缩前后 SHA-256。压缩率取决于画面。不会自动合并可写模型、清除整个 Player、成片、训练权重、回退包或开发环境。
- 删除单份原始录像需有操作人员审核后写入的独立清单。先核对完整解码、帧数、时长、首中尾画面、输入、动作和时间记录，并排除所有训练、复现、启动、工作树、网站、里程碑及唯一证据依赖。禁止从任务到期时间、文件名或媒体存在自动推导批准。

## 逐文件批准

本机发布目录中的 `approved-recordings.json` 是一个对象，键为相对于 scratch 的实际源文件路径，使用正斜杠。只从任务扫描结果查表匹配，绝不按表中给出的任意路径寻找删除目标。默认无此文件。清单中的每个值需要以下字段。

| 字段 | 值 |
|---|---|
| approved、references_clear、full_decode、first_middle_last | 人工确认后均为 true |
| identity | 源文件的 st_ino、st_size、st_mtime_ns 构成的数组 |
| sha256、manifest_sha256 | 原件和 MANIFEST.json 的 SHA-256 小写十六进制 |
| movie、frames | 同目录 MP4 文件名和核验的正整数帧数 |
| evidence | 以同目录文件名为键，值为各自 SHA-256。必须包含成片、时间轴、动作、输入四项 |

`camera.raw` 需要 camera.json、samples.csv、inputs.json。`m17.bgra` 需要 m17-present.csv、M17.csv、senses.csv。原件哈希校验后再次核对申请、任务清单、活动和保护标记、成片及证据。若需撤销，在执行前移除对应条目或给任务加 .keep。保留旧审批记录不会匹配新文件标识。删除结果在独占句柄关闭并确认路径消失后记录。
