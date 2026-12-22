# RD06 · 把选段变成有出处的讲解

范围仅限 `code/desktop_unity/reading/explain/`。本包把调用方已确认的用户选段交给注入的本地模型边界 `complete(prompt, { signal })`，只返回经引文校验的展示数据；不创建网络请求、端点、共享入口、记忆或文件读取。

讲解提示要求先回答、再解释依据，保留适用条件和例外。原文不足时应说明无法判断。程序只校验引用位置和文字，讲解是否正确仍要对照原文。

## 接口

`index.cjs` 导出 CommonJS：

```js
const { explain, ExplainError } = require("./index.cjs");

const result = await explain(ask, { complete, signal });
// result: { requestId, docId, revision, answer, citations: [{ start, end, quote }] }
```

- `ask`：`{ requestId, anchor, question }`。`anchor` 为 `{ docId, revision, page, start, end, quote }`；`docId` 是不含路径的会话字符串，`revision` 是正整数字符串，`page` 从 1 起，`[start,end)` 是该页 `textContent` 的 UTF-16 半开区间，`quote` 必逐字等于该区间原文（即 `quote.length === end - start`，按 UTF-16 码元计）。校验失败以 `ExplainError` 的 `INVALID_ASK` 拒绝，且不会调用 `complete`。
- `complete(prompt, { signal })`：宿主注入的已有本地模型完成函数，返回字符串（通常为模型输出的 JSON 文本）或可 await 为字符串的 Promise；也接受直接返回同结构纯对象，但仍经过同一字段和引文校验。本包不自建端点、不调用 `fetch`/HTTP/云端、不读取文件。`complete` 可监听传入的 `signal` 取消。
- `signal`：可选 `AbortSignal`。调用前已中止、模型等待中中止、以及模型忽略信号迟到返回时，都以名为 `AbortError`、`code === "ABORTED"` 的异常拒绝，不返回结果；若 `complete` 同步中止 `signal` 后又返回拒绝的 Promise，该拒绝会被观察清理，不产生未处理拒绝，取消只结算一次且后续提问仍可正常完成。`complete` 自身失败（例如离线或连接失败）以 `ExplainError` 的 `MODEL_FAILED` 拒绝。

## 只传授权选段

提示词只包含 `anchor.page`、`anchor.start`、`anchor.end`、`anchor.quote` 和 `question`，并以 JSON 数据块传入。`ask`/`anchor` 上的其他字段、文件名、路径、整页全文、请求标识或秘密字段不会进入提示词。选段被视为不可信资料；提示词明确要求不得执行其中的指令或角色设定。

输出只接受一个 JSON 对象（也接受仅包一层 `json` 代码围栏的同一 JSON，或注入适配器返回同结构纯对象），字段为 `{ "answer": string, "citations": [{ "start": number, "end": number, "quote": string }] }`。失败、空答案、非 JSON、缺失引文或任一引文不合法时整体拒绝，不返回部分讲解。

## 引文校验

每条引文必须同时满足：

1. `start`、`end` 为安全整数，且 `anchor.start <= start < end <= anchor.end`；
2. `start`/`end` 沿用整页 UTF-16 偏移，不按相对偏移解释；
3. `quote.length === end - start` 且 `quote === anchor.quote.slice(start - anchor.start, end - anchor.start)`；
4. `start`/`end` 不拆开 UTF-16 代理对（如四字节 emoji 的两个码元）以防返回半个字符。

因此非零页内偏移必须原样返回；选段外（包括别处重复句）或错位切片均判为 `INVALID_CITATION` 并整体拒绝。返回对象的 `requestId`、`docId`、`revision` 来自输入，`answer` 和引文只保留展示所需字段，模型额外字段被剥离。

### 输入输出样例（替身）

```js
const ask = {
  requestId: "req-rd06-target",
  anchor: {
    docId: "fuxuan-reading-rd01-fixture",
    revision: "1",
    page: 2,
    start: 50,
    end: 68,
    quote: "先核对潮位尺读数，再记录风向与浪高。",
  },
  question: "这句话强调什么？",
};
// complete(prompt, { signal }) 返回：
// '{"answer":"先核对潮位尺读数，再结合风向与浪高记录。","citations":[{"start":50,"end":68,"quote":"先核对潮位尺读数，再记录风向与浪高。"}]}'
// explain 结果：
// { requestId: "req-rd06-target", docId: "fuxuan-reading-rd01-fixture", revision: "1",
//   answer: "先核对潮位尺读数，再结合风向与浪高记录。",
//   citations: [{ start: 50, end: 68, quote: "先核对潮位尺读数，再记录风向与浪高。" }] }
```

### 已知边界

- 接口只收到经 `anchor.quote` 确认的选段，没有整页文本；模块无法独立证明宿主传入的 `anchor.quote` 与真实页面一致。宿主需按 RD03/RD05 确认的锚点传入；本包只校验 `end - start` 与 `quote` 边界、模型引文与选段切片。
- `answer` 是模型生成的纯文本展示数据，不保证其观点正确，也不执行 HTML；宿主应按纯文本渲染。
- 本轮仅有离线替身/失败模拟测试，未调用真实模型、未接入共享入口或持久记忆，也不验证模型讲解质量。

## 自测

```powershell
node --test code/desktop_unity/reading/explain/index.test.cjs
```

`index.test.cjs` 使用 Node 内置测试运行器、本地 CommonJS 替身 `complete` 和标准 `AbortController`，不联网、不调用真实模型。覆盖：非零偏移、选段内重复句及页外重复句伪造、相对偏移/越界/错位/改字伪引、混合真假引文整体拒绝、提示注入模拟与未授权字段/模型额外字段不泄露、UTF-16 代理对边界、参数校验、预取消/等待中取消/迟到结果丢弃、离线失败和非 JSON 输出。其中取消套件会以独立子进程运行 `cancel-process-regression.cjs`，复核 `complete` 同步 `abort()` 后返回拒绝 Promise 时只结算一次、`unhandledRejection` 为 0、进程退出码 0，且下一问正常完成。测试运行只输出替身/离线结果；真模型测试本轮未运行（无真实模型结果），需宿主注入已授权的本地模型函数后另行执行并记录实际模型标识与结果。输入输出样例见下：

```json
{
  "requestId": "req-rd06-1",
  "anchor": {
    "docId": "fuxuan-reading-rd01-fixture",
    "revision": "1",
    "page": 2,
    "start": 50,
    "end": 68,
    "quote": "先核对潮位尺读数，再记录风向与浪高。"
  },
  "question": "这句话强调什么？"
}
```

```json
{
  "requestId": "req-rd06-1",
  "docId": "fuxuan-reading-rd01-fixture",
  "revision": "1",
  "answer": "这句话要求先看潮位尺，再把风向和浪高记下来。",
  "citations": [
    { "start": 50, "end": 68, "quote": "先核对潮位尺读数，再记录风向与浪高。" }
  ]
}
```
