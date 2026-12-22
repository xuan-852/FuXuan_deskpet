# RD02 · 在本机打开用户选的 PDF

范围：`frontend/reading/source/`。本包只提供本地、带文字层 PDF 的打开/渲染/文本层能力，不接共享入口、不改验收台账、不调用任何模型或网络服务。

## 公开接口

`index.mjs` 导出：

```js
import { openPdf, PdfOpenError } from "./index.mjs";

const session = await openPdf(file, root);
// session: { pageCount, docId, revision, showPage(page), dispose() }
const pageRoot = await session.showPage(1);
await session.dispose();
```

- `file`：必须是用户通过 `<input type="file">` / 系统文件选择器得到的 `File`/`Blob`。传字符串路径、`URL`、`file://` 等一律以 `INVALID_ARGUMENT` 拒绝；实现只调用 `file.arrayBuffer()`，不读取任何本机路径；文件名/路径不进入 `docId`、DOM、日志或文本层。
- `root`：宿主提供的容器元素。库只在 `root` 内追加一个自己的 `div[data-rd02-region]`（样式也放在该区域内），不修改 `root` 以外的节点；`dispose()` 会同步移除它。
- `showPage(page)`：异步渲染该页并返回**文本层元素** `pageRoot`（`.textLayer`）。`pageRoot` 及其页面容器、阅读区域均设置 `data-doc-id`、`data-revision`、`data-page`。`pageRoot.textContent` 是当前页可选择的真实文字，可直接用于 UTF-16 半开区间 `[start,end)` 的 Anchor 切片。
- `dispose()`：同步取消渲染/文本层任务、清空 canvas 尺寸并移除阅读区域，随后异步销毁当前文档与 PDF.js worker；可重复调用并返回同一个 Promise。`dispose()` 后再调用 `showPage` 会以 `DISPOSED` 拒绝。
- `openPdf` 会先读取并校验新文件；同一 `root` 上成功打开新书时，会先释放上一本会话（切书清理），校验失败则保留原会话。并发的 `openPdf` 调用在进入任何等待前登记序号，以最后一次打开为准：较早仍在读取（如 `arrayBuffer()`）、解析或校验的调用以 `SUPERSEDED` 拒绝，只释放自己的文档/worker，不会移除或关闭较新的阅读区；较新会话仍可继续翻页。切换页面也会先取消旧页渲染、移除旧页 DOM 并把旧 canvas 置为 `0×0`；并发 `showPage` 以最后一次请求为准，旧请求以 `SUPERSEDED` 拒绝且不会挂载。

### 失败原因（`PdfOpenError.code`）

| code | 触发条件 | 用户可读消息要点 |
|---|---|---|
| `PASSWORD_REQUIRED` | 需要密码才能打开的 PDF | 受密码保护，需先移除密码 |
| `INVALID_PDF` | 损坏、截断或非 PDF | 文件已损坏或不是有效的 PDF |
| `NO_TEXT_LAYER` | 扫描件/纯图片/空白等所有页都没有可提取文字 | 没有可选择的文字层，可能是扫描件或图片版；请先 OCR 或换一份带文字层的 PDF |
| `INVALID_ARGUMENT` | 非 `File`/`Blob`（含路径/URL）或无效 `root` | 请通过文件选择器选择本地 PDF |
| `OUT_OF_RANGE` | 页码不是 `1..pageCount` 的整数 | 页码超出范围 |
| `DISPOSED` / `SUPERSEDED` | 会话已释放 / 被更新的打开或翻页请求取代 | 已关闭 / 已被更新的请求取代 |
| `OPEN_FAILED` / `RENDER_FAILED` | 读取或渲染阶段的其他异常 | 读取、解析或渲染失败 |

校验失败时不会在 `root` 中留下阅读区域。打开成功后不会自动翻页，宿主按需调用 `showPage(page)`。

### 资源与边界

- 依赖全部放在 `vendor/pdfjs/`，由本目录同源静态文件加载（worker、CMap、标准字体、wasm、ICC）；不访问外网、CDN 或用户未选择的文件。目录内的 `.gitignore` 仅对 `vendor/pdfjs/build/` 下的两个 PDF.js `.mjs` 主模块文件解除仓库全局 `build/` 忽略，保证干净检出可直接运行。
- 解析与渲染在 PDF.js worker 中进行；主线程只操作内存中的 `ArrayBuffer` 和本区域 DOM。
- 不发送选中文字，不写长期记忆，不记录文件路径；`docId` 为随机会话串（`doc-<uuid>`），`revision` 为 `"1"`。
- 目前仅接受 PDF.js 能解析、且至少一页含非空白文字的文档；混合文档中的无文字页仍可翻到（该页文本层为空）。

## 离线依赖与许可

见 [`DEPENDENCIES.md`](DEPENDENCIES.md) 与 `vendor/pdfjs/` 内随包保留的许可证全文。运行时唯一第三方依赖为 `pdfjs-dist@6.5.438`（Apache-2.0）。

## 样例与可复核浏览器测试

`selftest/demo.html` 是显式选文件（`<input type="file">`）+ 翻页的本地样例。
`selftest/run-browser-test.mjs` 用真实 Edge/Chromium（CDP，无 npm 测试依赖）驱动该页面：

```powershell
node frontend/reading/source/selftest/run-browser-test.mjs --out E:\FuXuanLab\scratch\20261222-rd02\evidence
```

脚本行为：

1. 仅在 `127.0.0.1` 随机端口启动静态服务（根目录为本目录，拒绝路径穿越与 403）；浏览器带 `--host-resolver-rules="MAP * ~NOTFOUND, EXCLUDE 127.0.0.1"` 关闭外网 DNS。
2. 通过 CDP `DOM.setFileInputFiles` 真实选择 `selftest/fixtures/` 中的文件；样例 PDF 不经 HTTP 下载。
3. 断言密码/损坏/扫描件拒绝原因、路径参数拒绝、页渲染像素、真实鼠标拖选文字、`pageRoot.textContent` 的 UTF-16 切片、翻页/并发翻页/换书/释放资源、`docId` 不含文件名路径、无外部网络请求，并覆盖延后 `A.arrayBuffer()` 的并发打开（B 显示后放行 A，B 保持且可翻到第 2 页）与已在读取/解析中的较早打开被较新会话取代后旧任务释放。
4. 结果写入 `--out` 目录的 `browser-test-results.json`，并保存 `rd02-page1-selected.png`、`rd02-final.png`。

样例 PDF 均由 `selftest/fixtures/make_fixtures.py` 用自写占位内容生成（开发期生成器依赖 reportlab 5.0.1 / pypdf 6.15.0 / Pillow 12.3.0，均非运行时依赖）；异常样本结果见最终交付报告与 `browser-test-results.json`。

## 宿主接线建议（不在本包改动范围）

- 在自己的渲染页新增独立阅读区容器（如 `<div id="reading-host">`）与用户点击的「选择 PDF」按钮/`<input type="file" accept="application/pdf,.pdf">`。
- `change` 事件里取 `input.files[0]` 调用 `openPdf(file, host)`，成功后 `await session.showPage(1)`；翻页按钮调用 `session.showPage(n)`。
- 关闭阅读区、撤权、换书时调用 `await session.dispose()`（即便宿主忘记，成功换书时同 `root` 的旧会话也会被自动释放）。
- 后续 RD03/RD05 直接以 `showPage` 返回的 `pageRoot` 作为文本层根节点读取 `textContent` 与 `data-doc-id`/`data-revision`/`data-page`，无需改本包接口。
- 静态服务器需为本目录提供 `text/javascript` 的 `.mjs`（以及 `.wasm`、`.bcmap`、`.ttf`、`.icc`）；如宿主有 CSP，允许同源 `worker-src 'self'` 与 `script-src 'self'`。
