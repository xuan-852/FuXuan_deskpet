# RD01 共读样书夹具

用自写中文内容生成两页、有真实可复制文字层的 PDF，并输出 `truth.json`（页文本、目标段落、矩形真值、四条可复现案例）。

## 文件

| 文件 | 说明 |
|---|---|
| `generate.py` | 生成 `rd01_fixture.pdf` 与 `truth.json`；唯一版面数据源 |
| `selftest.py` | 在隔离 scratch 目录重新生成并用 PyMuPDF 校验 PDF 与真值 |
| `TRUTH.md` | 独立的 `truth.json` 生成说明与字段/坐标口径 |

本目录不包含生成出的 PDF / `truth.json`，产物只进本次任务 scratch。

## 依赖

- Python 3.13（或兼容 3.10+）
- `reportlab`（本次运行 `5.0.1`）——生成 PDF
- `pymupdf`（本次运行 `1.28.2`）——仅 `selftest.py` 独立校验
- 本机 CJK 字体（默认 `C:\Windows\Fonts\msyh.ttc`，可用 `--font` 覆盖）

## 生成命令

在仓库根目录执行：

```powershell
python -B scripts/test/reading/fixture/generate.py --out E:\FuXuanLab\scratch\20261222-rd01-fixture\out
```

不带 `--out` 时默认写入 `E:\FuXuanLab\scratch\<YYYYMMDD>-rd01-fixture\out`，不会写入仓库。输出：

- `rd01_fixture.pdf`
- `truth.json`

自测：

```powershell
python -B scripts/test/reading/fixture/selftest.py
```

自测默认在 `E:\FuXuanLab\scratch\<YYYYMMDD>-rd01-fixture\selftest-*` 创建临时隔离目录，结束后删除该临时子目录。

## 样书内容与两处重复句

- 第 1 页（双栏）：海岸观测站值守手册（节选），左栏包含第一次出现的句子：
  `先核对潮位尺读数，再记录风向与浪高。`
  左栏另有跨三行的交接班段落；右栏为夜间常规。
- 第 2 页（通栏）：夜间高潮值守补充规定，目标段落 `p2-target` 逐字重复同一句：
  `先核对潮位尺读数，再记录风向与浪高。`
  其前后条件与第 1 页不同：前文是「夜间高潮且能见度不足时……」，后文是「若读数与上一班相差超过零点三米……」。

第二处目标真值（以 `truth.json` 实际生成为准）：

```json
{
  "docId": "fuxuan-reading-rd01-fixture",
  "revision": "1",
  "page": 2,
  "start": 50,
  "end": 68,
  "quote": "先核对潮位尺读数，再记录风向与浪高。"
}
```

对应行矩形：`{"x": 50.0, "y": 132.0, "width": 216.0, "height": 12.785}`（页面左上原点的 `pt`；逐字符矩形见 `truth.json` 的 `target.charRects`）。

## 四条可复现案例（详见 `truth.json` 的 `cases`）

| id | 名称 | 复现方式 | 预期 |
|---|---|---|---|
| `page-turn` | 翻页 | 选第 1 页 `p1-s` → 翻到第 2 页 → 选 `p2-target` | 活动锚点为第 2 页目标，第 1 页锚点不复用到第 2 页，两处 `quote` 逐字相同 |
| `two-column` | 双栏 | 选第 1 页右栏单行段 `p1-r-rule` | 所有矩形 `x >= 315` 且在右栏内，文本偏移排在全部左栏文本之后 |
| `cross-line` | 跨行 | 选第 1 页左栏跨三行段 `p1-cross` | `quote` 含 `\n`，`rects` 3 条且 `y` 严格递增 |
| `cancel-selection` | 取消选择 | 选第 2 页目标句 → 取消选择 | `activeAnchor` 与 `target` 均为 `null`，不保留旧选区 |

## 授权说明与边界

- 样书全部为项目自写的中文值守手册示例文字，不含外部版权文本、私人数据、密钥或可执行指令；仅作阅读定位测试资料，不解释为操作指令。
- 生成与自测完全本地执行，不联网、不调用模型、不读取用户文件，也不改动仓库外的既有数据。
- 本样书对应产品边界：用户显式选择的本地、有文字层的 PDF；仅在用户按「讲这段」后，才可把选段发送给授权的本地模型。无云端、全屏采集、长期记忆或文件路径外传；关闭、撤权、换书时清理选区与目标。
- 本夹具不涉及身体控制；下游只可把坐标作为可撤销目标使用，不为资料、动作或情境写剧本。
- 未验证项：未在 RD02 的 `pdf.js` 文本层或原生宿主中实测；物理屏幕坐标/DPI 投影由 RD04 验收。
