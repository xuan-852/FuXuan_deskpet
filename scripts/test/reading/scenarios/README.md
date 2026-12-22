# RD12 · 共读独立反例样书与扰动验收套件

面向已交付的共读组件（`RD02`、`RD03`、`RD04`、`RD05`、`RD06`、`RD07`、`RD08`）提供一套与开发样书完全独立的全新中文 PDF 样书与扰动场景，不修改被测组件、不读取用户私人文件、不写生产账户。

## 文件清单

- `generate_adversarial_book.py`：生成两份完全自写的无敏感数据 PDF 样书与真值表：
  - 样书 A：《星港气象塔台夜间巡检记录》（2 页，含跨页同页重复句、跨行段落、不可信提示词注入陷阱）；
  - 样书 B：《自动化测站备用电源核查单》（1 页，用于换书隔离验收）。
- `judge.mjs`：独立判据引擎（`evaluateTargetAlignment`、`evaluateReplyIntegrity`），不共享被测模块内部实现，显式检查错行（`WRONG_LINE_DETECTED`）、面板遮挡（`PANEL_OCCLUDES_SELECTION`）、迟到旧回复泄漏（`STALE_REPLY_LEAK`）与越界引文（`UNGROUNDED_CITATION_LEAK`）。
- `run_scenarios.mjs`：串联执行 Node 端对抗反例与真实无头 Edge（PDF.js + `mountReader` + `mountPanel` + `createSession`）端到端扰动测试，并将结果表输出至指定 `--out` 隔离目录（默认 `E:\FuXuanLab\scratch\20261223-rd12-scenarios\out`）。

## 复现命令

```powershell
# 仅生成全新样书与真值（输出至指定 scratch，不写入仓库）
python -B scripts/test/reading/scenarios/generate_adversarial_book.py --out E:\FuXuanLab\scratch\20261223-rd12-scenarios\out\generated

# 运行全部反例与浏览器扰动验证（自动生成样书、跑 Node 与无头 Edge 用例并导出报告）
node scripts/test/reading/scenarios/run_scenarios.mjs --out E:\FuXuanLab\scratch\20261223-rd12-scenarios\out
```

## 仍需人工评审或原生环境验收的范围

以下事项**无法**由本脚本代替，需按 `IN01`–`IN03` 独立验收：
1. **原生 Win32 键鼠实机链路**：真实鼠标拖选、滚轮、输入法按键与系统级焦点抢占；
2. **原生 WebView2 跨进程与多显示器切换**：真实桌面跨双屏 DPI 热改变及 Alt+Tab 跨应用失焦恢复；
3. **Unity 3D 身体表达与审美评审（IN03）**：关闭讲解文案时 3D 视线指向/手势幅度是否清楚、连续自然与无穿帮。
