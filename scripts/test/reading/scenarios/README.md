# RD12 · 共读独立反例样书与扰动验收套件

面向已交付的共读组件（`RD02`、`RD03`、`RD04`、`RD05`、`RD06`、`RD07`、`RD08`）提供一套与开发样书完全独立的全新中文 PDF 样书与扰动场景，不修改被测组件、不读取用户私人文件、不写生产账户。

## 文件清单

- `generate_adversarial_book.py`：生成两份完全自写的无敏感数据 PDF 样书与真值表，不传 `--out` 时每次生成独立带时间戳的新建输出目录（不复用旧目录）：
  - 样书 A：《星港气象塔台夜间巡检记录》（2 页，含跨页同页重复句、跨行段落、不可信提示词注入陷阱）；
  - 样书 B：《自动化测站备用电源核查单》（1 页，用于换书隔离验收）。
- `judge.mjs`：独立判据引擎（`evaluateTargetAlignment`、`evaluateReplyIntegrity`），严格核对**双轴偏差**（横向 `dx` / 左右缘、纵向 `dy` / 上下缘、中心欧氏距 `centerDeviationPx`、点在框内、非有限/零尺寸校验）、面板遮挡（`PANEL_OCCLUDES_SELECTION`）、迟到旧回复泄漏（`STALE_REPLY_LEAK`）与越界引文（`UNGROUNDED_CITATION_LEAK`）。
- `run_scenarios.mjs`：
  - 不传 `--out` 时默认创建全新 `E:\FuXuanLab\scratch\<YYYYMMDD>-rd12-scenarios\run-<timestamp>-<pid>-<rand>`（绝不复用旧证据目录）；
  - 临时测试服务器仅监听 `127.0.0.1`、校验本机 `Host` 头，并严格按白名单公开所需共读模块与两个生成 PDF，拒绝暴露仓库根目录或 `scenarios_truth.json`；
  - 浏览器测试在 `os.tmpdir()` 新建独占 `rd12-edge-profile-*` 临时目录，结束校验路径归属后仅清理自身新建目录，绝不无条件递归删除 `--out` 内已有目录；
  - 串联执行 Node 端反例（错行、横/纵移 + 非有限判据、迟到旧答复、重排与引文拦截、服务断连）及无头 Edge 浏览器扰动测试。

## 复现命令

```powershell
# 默认自动写入本次全新独立时间戳 scratch 目录
node scripts/test/reading/scenarios/run_scenarios.mjs

# 或显式指定一个本次新 scratch 目录
node scripts/test/reading/scenarios/run_scenarios.mjs --out E:\FuXuanLab\scratch\20261223-rd12-rework\out
```

## 仍需人工评审或原生环境验收的范围

以下事项**无法**由本脚本代替，需按 `IN01`–`IN03` 独立验收：
1. **原生 Win32 键鼠实机链路**：真实鼠标拖选、滚轮、输入法按键与系统级焦点抢占；
2. **原生 WebView2 跨进程与多显示器切换**：真实桌面跨双屏 DPI 热改变及 Alt+Tab 跨应用失焦恢复；
3. **Unity 3D 身体表达与审美评审（IN03）**：关闭讲解文案时 3D 视线指向/手势幅度是否清楚、连续自然与无穿帮。
