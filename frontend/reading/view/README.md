# RD05 · 滚动、缩放后跟住原文

范围仅 `frontend/reading/view/`。本包把 RD02 的真实文本层选区、RD03 稳定锚点、RD04 屏幕投影和本地原文高亮连接成一个可挂载阅读器；只有用户按下「讲这段」才发出 `onAsk(Ask)`。不联网、不自建端点、不写记忆、不修改共享入口或验收台账。

## 导出

```js
import { mountReader } from "./index.mjs";

const reader = mountReader(root, {
  getViewport,   // () => { clip: Rect, origin: Point, scale, occluders?: Rect[] }
  onAsk,         // (Ask) => void
  onTarget,      // (Target) => void
  onCancel,      // (requestId) => void
});
// reader.dispose() 清理监听、DOM、高亮与活动请求
```

运行时依赖同仓已验收版本：`../anchor/index.mjs`（RD03：`makeAnchor/resolveAnchor`）与 `../geometry/index.mjs`（RD04：`project`）。两个依赖不复制进本目录，联调时按下方已验证提交拼装。

## 行为

- **真实选区 → UTF-16 Anchor**：监听 `selectionchange`，只接受同一 `.textLayer` 内、位于 `root` 中的非折叠 Range；调用 RD03 `makeAnchor(pageRoot, range, docId, revision, page)`，偏移按当前真实 `pageRoot.textContent` 的 UTF-16 码元计，不读取或套用 RD01 样书偏移，也不做全局字符串搜索。
- **补齐文本层标识**：挂载及 DOM 变更时，为 `root` 内 `.textLayer` 补齐缺失的 `data-doc-id`、`data-revision`、`data-page`，值取最近祖先（含 `root`）或页面包装上的元数据；不覆盖已有值。
- **本地高亮**：在活动 `textLayer` 内放置空的 `[data-rd05-overlay]` 和 `[data-rd05-highlight]` 矩形（`pointer-events:none`、`aria-hidden`），不插入文本节点，不改变 `textContent` 或 Anchor 偏移。目标不可见时隐藏并移除高亮矩形；回到可见时恢复原文位置。
- **「讲这段」与默认问题**：挂载时在 `root` 内添加 `[data-rd05-ui]`，包含默认值为非空中文 `这段话是什么意思？` 的输入框和文本为 `讲这段` 的按钮。无有效选区时按按钮不调用 `onAsk`。拖选/滚动期间不发送 `onAsk`。
- **Ask**：点击按钮时生成本次唯一 `requestId`，`onAsk({ requestId, anchor, question })`；`question` 取输入框去空白后的文本，空时回退到默认中文问题。`anchor` 为 `{docId, revision, page, start, end, quote}` 的副本。
- **Target**：按 `getViewport()` 注入的 `Viewport` 调用 RD04 `project(Array.from(resolveAnchor(...).getClientRects()), viewport)`，将 `{box, point, visible}` 与本次 `requestId`、`anchor` 的 `docId/revision/page` 及 `frame` 组合为 `Target`，通过 `onTarget(Target)` 发出。每个请求的 `frame` 从 1 开始递增；不可见时 `box`、`point` 均为 `null` 且 `visible=false`。滚动、缩放（`window`/`root`/`visualViewport` 的 `resize`）、DOM 变化时重新计算。滚动只更新 `onTarget`，不会触发 `onAsk` 或 `onCancel`。
- **同书翻页只暂停**：同一 `docId`/`revision` 的阅读区仍在 root 中、但原页文本层暂时移除时，保留活动 `requestId` 与原锚点，只清除该页高亮并发出一次隐藏 `Target`（`visible=false, box=null, point=null`，`frame` 递增），不调用 `onCancel`、不新增 `Ask`。回到同一 `docId`/`revision`/`page` 的新文本层后，用 `resolveAnchor` 按原锚点重新核对原文；核对成功则恢复高亮并续发可见 `Target`（同一 `requestId`，`frame` 继续递增），无新 Ask。新文本层可能先于 `pdf.js` 文字插入被观察到，短暂空文本层会保持暂停等待文字；若同书同页文本仍无法核对/非空内容已变则取消，不会误复活。
- **失效与取消**：换书（原 `docId`/`revision` 离开 root）、同书同页原文/元数据变化且无法核对、当前活动页选区被替换/清除、或关闭时清除高亮；若存在活动 `requestId`，调用一次 `onCancel(requestId)` 并停止后续 `onTarget`。同书翻页回来后的初始空 `selectionchange` 不会误取消已续接的请求。重复按「讲这段」生成新请求前也取消旧活动请求。
- **dispose**：幂等移除事件监听、`MutationObserver`、UI、高亮；若存在活动请求调用一次 `onCancel(requestId)`；不删除宿主阅读区或文档 DOM，也不改共享入口。
- 所有回调异常由宿主负责；`getViewport` 抛错或返回退化视口时按不可见处理，不会留下未处理 Promise 拒绝。

## 联调测试与证据

测试仅在本任务 scratch 的联调快照中运行：把已验证提交拼在一起，不修改任何模块：

```powershell
# 在任务 scratch 的 integration/ 中拼装（只解包，不改各模块）
git archive 992dc9b3 frontend/reading/source | tar -x -C integration
git archive 4a8236a6 frontend/reading/anchor | tar -x -C integration
git archive d03a7262 frontend/reading/geometry | tar -x -C integration
git archive 22fa4155 scripts/test/reading/fixture | tar -x -C integration
git archive <RD05提交> frontend/reading/view | tar -x -C integration
python -B integration/scripts/test/reading/fixture/generate.py --out <scratch>/rd01-fixture
node integration/frontend/reading/view/selftest/run-browser-test.mjs \
  --out <scratch>/evidence/rd05 \
  --fixture <scratch>/rd01-fixture/rd01_fixture.pdf \
  --truth <scratch>/rd01-fixture/truth.json \
  --other-book integration/frontend/reading/source/selftest/fixtures/other-book.pdf
```

`selftest/demo.html` 是联调样例页（真实 RD02 文件选择/页渲染、RD05 挂载、事件日志）。`selftest/run-browser-test.mjs` 只使用 Node 内置 HTTP/WebSocket 与真实 Edge/Chromium CDP（无 npm 依赖，外网 DNS 关闭），通过 `<input type=file>` 选择 RD01 生成的样书，真实鼠标拖选第二页重复句，按「讲这段」，滚动出/回视口，改 scale/origin 触发 resize，使用真实上一页/下一页按钮做同书翻页并回原页，再验证同页文字改变、换书、重新打开和关闭；记录脱敏事件序列（`events.json`）、结果（`browser-test-results.json`）及操作帧（`frames/`）。

### 已验证内容（替身之外的真实浏览器）

- 真实鼠标拖选第二页重复句；`anchor.page=2`、`anchor.quote` 为逐字原文、`start/end` 等于真实 `pageRoot.textContent.slice` 的 UTF-16 边界（样书 PDF 偏移 50–68，浏览器文本层实际 48–66；实现未硬编码任一值）。
- 拖选/无选区不触发 `onAsk`；仅 `讲这段` 按钮点击产生一次 `Ask`，默认问题非空中文。
- 初始 `Target` 与直接调用 RD04 `project()` 的结果逐字段一致（含物理坐标公式），高亮与实际 Range 对齐；滚动出视口 -> 高亮隐藏、`Target.visible=false` 且 `box/point=null`、只增 `onTarget`；回到同位置 -> 同一 `box/point` 恢复且 `frame` 递增。
- 改 `scale=1.5, origin=(-320,-180)` 并触发 resize -> `Target` 随 RD04 更新且不新增 Ask/Cancel。
- 同书从第 2 页翻到第 1 页 -> 只新增一次隐藏 `Target`（同一 requestId，`frame` 连续 +1，`page=2, visible=false, box/point=null`），无 Ask/Cancel，旧页高亮消失；回第 2 页 -> 同一 requestId、同一锚点重新核对并与 RD04 `project()` 逐字段一致，`frame` 再 +1（无跳号、无新 Ask/Cancel），高亮恢复。
- 同书同页文字改变导致锚点无法核对 -> 取消活动请求一次、高亮清空，后续 resize 不会误复活；换书 -> `onCancel(old requestId)` 恰好一次、无旧目标残留、高亮清空；关闭 `dispose()` -> 取消活动请求一次、UI/高亮移除、迟到滚动/resize 不再发回调；无选区点击无 Ask。
- 补 `data-doc-id/revision` 被移除后的文本层元数据恢复；页面无外部网络请求，PDF 只经文件选择器进入。

## 未验证范围

- 仅本地 Headless Edge/CDP 页面联调，不是正式 Bridge、WebView2、Unity 原生宿主或真实多屏键鼠验收。
- 未接讲解面板（RD08）与真实模型回复；`onAsk` 仅验证事件载荷，没有展示模型结果。
- `getViewport`、实际系统缩放/负屏幕原点和遮挡由宿主注入；本包只验证注入契约下的投影调用和高亮/失效流程。
