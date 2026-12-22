# truth.json 生成说明（独立）

`truth.json` 不是手写常量，也不是用 OCR 反推的；它由 `generate.py` 在**同一份内存版面**上直接生成，并与 PDF 写入使用同一组字体、坐标和换行结果。

## 1. 生成链路

1. `_find_font()` 选择本机中文字体并注册到 ReportLab（默认依次尝试 `msyh.ttc`、`simsun.ttc`、`simhei.ttf`、`Deng.ttf`，也可用 `--font` 指定）。
2. `_build_layout()` 构造两页版面：
   - 页面：A4 `595 × 842 pt`，页面坐标以左上角为原点，`x` 向右、`y` 向下。
   - 第 1 页：标题通栏后分为左右双栏。左栏 `x=50, width=230`，右栏 `x=315, width=230`。
   - 第 2 页：标题后为通栏 `x=50, width=495`。
   - 每个段落由 `_wrap_text()` 按 `pdfmetrics.stringWidth()` 实测宽度贪心折行；行首禁则标点（`，。、；：？！）》】」』”’` 等）不落到下一行行首。
3. `_assign_offsets()` 生成页文本层模型：
   - 第 1 页的写入顺序（也就是 PDF 内容流顺序、页文本顺序）为：标题 → 左栏自上而下 → 右栏自上而下；第 2 页为：标题 → 正文自上而下。
   - 页文本 `pages[i].text` 是上述所有排版行按顺序用 `\n` 连接，末尾没有 `\n`。
   - 例外：段落/行之间没有额外空行，一个段落的多行同样只用 `\n` 连接。
   - `start`/`end` 是页文本 `text` 的 **UTF-16 半开区间** `[start, end)`。样书全文只使用 BMP 字符（中文、全角标点），因此一个 Python 字符对应一个 UTF-16 码元，`text[start:end]` 可直接切片校验。
   - `quote` 恒等于 `text[start:end]`；跨行段落的 `quote` 保留换行符 `\n`。
4. `_draw_pdf()` 用 ReportLab 按同一布局逐行 `drawString` 写入真实可见文字（嵌入 CJK 字体子集，无图片），因此 PDF 自带可复制文字层。
5. `_build_truth()` 从同一布局导出：
   - 每段 `rects`：每个排版行一个 `Rect = {x,y,width,height}`，`x/y` 为左上角，`width = stringWidth(line)`，`height = 字体 ascent - descent`（即字体度量推进盒）。
   - 每段 `lines`：每行的页文本区间、原文、行矩形与 PDF 基线；`charRects`：每个非换行字符的页文本偏移、字符和推进矩形。
   - 重复句真值：逐页用 `page["text"].count(quote)` 与 `index(quote)` 计算出现位置，断言全文档恰好出现 2 次、每页恰好 1 次；第 1 页为 `p1-s`，第 2 页为 `p2-target`。`occurrences` 与 `target` 均由该页内区间生成，不依赖全局字符串搜索。
   - `cases`：翻页、双栏、跨行、取消选择四条案例，全部引用上面生成的同一批锚点与矩形。
6. 字体回退：若机器没有 `msyh.ttc` 而回退到其他中文字体，字形宽度可能不同，折行与矩形会随字体变化；`truth.json` 会记录实际使用的 `font.sourcePathForBuild`，复现时应使用同一字体。

## 2. truth.json 结构

| 字段 | 含义 |
|---|---|
| `schema` | 固定为 `rd01-reading-fixture-truth/v1` |
| `docId` / `revision` | 会话字符串 `fuxuan-reading-rd01-fixture` / 正整数字符串 `"1"`，均不含路径 |
| `pdf` | 同目录生成的 PDF 文件名 |
| `pageCount` / `pageSize` | 两页；`595 × 842 pt` |
| `coordinateSpace` | `pt`、左上原点；`Rect` 为字体度量推进盒；屏幕物理点由 `Viewport` 投影：`origin + css * scale`，缩放只乘一次 |
| `textModel` | UTF-16 半开区间、`\n` 行分隔、无尾随换行 |
| `repeated.quote` | 两页逐字相同的句子 `先核对潮位尺读数，再记录风向与浪高。` |
| `repeated.occurrences` | 两次出现的 `Anchor`、矩形、字符矩形（第 1 页与第 2 页各一次） |
| `repeated.target` / `target` | 第二处目标：第 2 页 `p2-target` 的 `Anchor`、行矩形、字符矩形与唯一性说明 |
| `occurrences` | 两次出现的 `Anchor` 列表（便于直接遍历） |
| `pages[i]` | 页号从 1 起、页面尺寸、布局与栏框、`text`、`utf16Length`、`paragraphs` |
| `pages[i].paragraphs[j]` | `id`、`role`、`column`、页内 `[start,end)`、`quote`、`rects`、`lines`、`charRects`、`sourceText` |
| `cases` | 四条可复现案例：`page-turn`、`two-column`、`cross-line`、`cancel-selection` |

## 3. 真值校验方式

`selftest.py` 在隔离 scratch 目录重新生成，再用 PyMuPDF 独立打开 PDF 校验：

- 两页 `get_text("text")` 去掉末尾换行后与 `pages[i].text` 逐行完全一致；
- 无图片对象，文字不是栅格图；
- 说明：`pages[i].text` 采用 PDF 内容流顺序（第 1 页先左栏后右栏）。PyMuPDF 按内容流顺序抽取，已验证一致；`pdfplumber` 等按页面几何重排的抽取器会把双栏同行交错输出，不能直接与 `text` 比较；
- 每个 PyMuPDF `span` 的文本和 `bbox` 与 `truth` 中对应行矩形误差不超过 `0.15 pt`；
- 所有 `start/end` 切片、`charRects` 偏移、重复句两次出现与第二处唯一性；
- 四条案例的步骤和预期字段自洽。

## 4. 未验证范围

- 本目录只验证 PDF 自带的文字层与 PyMuPDF 抽取口径；未在 `pdf.js` / RD02 的 DOM 文本层中实测，下游需按自己的 `textContent` 与 `getClientRects()` 口径再核对。
- 物理屏幕坐标与 DPI 缩放不在本任务内，`truth.json` 只给出页面 `pt`（1:1 即 CSS 客户区坐标）真值，投影由 RD04 的 `Viewport` 计算。
