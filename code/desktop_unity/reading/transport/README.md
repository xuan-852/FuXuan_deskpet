# RD09 · 本地共读传输适配器

范围仅 `code/desktop_unity/reading/transport/`。这是 Bridge 与本机共读模型之间的纯适配层：只处理已授权用户显式提交的 `Ask`，传递必要的选段字段，维护请求生命周期与真实 `AbortSignal` 取消，拦截撤权、会话不匹配、旧 `ControlEpoch` 迟到结果和重复 `requestId` 复活。模块不建网络端点、不调用 HTTP、不写文件、不写日志正文或长期记忆、不执行工具。

## 导出

```js
const { createReadingHandler, ReadingTransportError } = require("./index.cjs");

const handler = createReadingHandler({ explain, authorize, currentEpoch });
// handler: { ask(ctx, ask), cancel(ctx, requestId), dispose() }
```

`createReadingHandler` 校验三个回调均为函数，否则抛 `TypeError`。每个 handler 服务一个已授权的本地阅读会话；会话结束调用 `dispose()`。

## `ctx` 契约（宿主提供）

`ctx` 是宿主为一次调用传入的会话上下文对象，至少包含：

```js
const ctx = {
  sessionId: "local-reading-session-1", // 非空字符串；不含路径，仅用作会话匹配
  epoch: 12,                            // 非负安全整数；调用时的 Bridge ControlEpoch 快照
};
```

- `sessionId`：首个通过全部校验的 `ask` 会把 handler 绑定到该 `sessionId`（即使之后请求取消/失败，绑定保留到 `dispose`）。之后任何 `ctx.sessionId` 不同的 `ask`/`cancel` 都被拒绝为 `session-mismatch`，不会取消或影响原会话请求。需要新会话请创建新 handler。
- `epoch`：`ask` 时必须与 `ctx.epoch` 和 `currentEpoch()` 返回值一致。进行中若 `currentEpoch()` 或 `ctx.epoch` 变化，结果以 `stale-epoch` 拒绝，绝不返回给展示层。
- 兼容别名（可选）：`sessionId` 亦可写在 `ctx.session_id`、`ctx.session.id`/`ctx.session.sessionId` 或字符串 `ctx.session`；`epoch` 亦可写在 `ctx.controlEpoch`/`ctx.control_epoch`。README 推荐规范字段。
- `ctx` 中的其他字段（令牌、路径、全文、配置）不会传给 `explain`；本模块不写出或日志任何 `ctx` 内容。`cancel` 只要求 `ctx.sessionId` 可读，忽略 `epoch`，因此撤权/旧 epoch 后仍可取消在途请求。
- 宿主可原地更新 `ctx`（如撤权时改变 `sessionId`）；结果边界会再次读取并拦截不匹配的值。

## 回调契约

- `authorize(ctx)`：**同步**权限读取，返回 truthy 为当前允许、falsy 为拒绝；抛错或返回 Promise/异步值一律 fail-closed（异步 Promise 的 rejection 会被观察消费，不产生 `unhandledRejection`，且不视为授权）。`ask` 入口调用一次；模型结果/失败返回前再次调用，因此授权变更/撤权会以 `unauthorized`（入口）或 `revoked`（结果边界）拒绝。`cancel` 与 `dispose` 不依赖它，取消优先。
- `currentEpoch()`：**同步**返回当前 Bridge `ControlEpoch`（非负安全整数）；不自增、不修改 Bridge，仅读取比较。抛错/非法值/返回 Promise（异步 rejection 会被观察）返回 `epoch-unavailable`（入口）或拒绝迟到结果。`ask` 入口及结果边界均读取。
- **回调重入保护**：`authorize`/`currentEpoch` 回调内可能发生 `dispose()`、`cancel()`、会话/epoch 变更或重入 `ask()`。`ask` 在每次回调返回后及真正调用 `explain` 前重新核对 `disposed`、`ctx/session`、绑定会话、`ctx.epoch`/`currentEpoch` 与重复 id；回调内 `dispose()` 时最终以 `disposed` 拒绝且不会调用 `explain`。
- `explain(ask, { signal })`：宿主已绑定本机 8B 的既有接口，返回 `Promise<Explain>`（或 Explain）。RD09 只传新建的净化 `Ask` 副本与真实 `AbortSignal`，不传 `ctx`/额外字段；取消时同步 `signal.abort()`。若模型忽略 signal 仍迟到返回，RD09 以取消结果为准并丢弃返回；若模型失败/同步抛出，生成 `explain-failed`。

### 发出的 Ask（仅白名单字段）

```json
{
  "requestId": "req-rd09-1",
  "anchor": {
    "docId": "synthetic-doc-1",
    "revision": "1",
    "page": 2,
    "start": 50,
    "end": 68,
    "quote": "先核对潮位尺读数，再记录风向与浪高。"
  },
  "question": "这句话强调什么？"
}
```

`ask` 必须是对象：`requestId` 非空字符串；`question` 非空字符串（去空白后）；`anchor` 的 `docId` 是不含路径的会话串、`revision` 正整数字符串、`page>=1`、`[start,end)` 非负整数且 `end>start`、`quote` 非空且 `quote.length === end - start`（UTF-16 码元）。任何附加字段（全文、文件路径、上下文、令牌等）在调用 `explain` 前剥离；非法请求以 `invalid-ask` 拒绝且不调用模型。

### 返回的 Explain（仅白名单展示字段）

成功时 `ask` resolve 为新的纯数据对象：

```js
{
  requestId: "req-rd09-1",
  docId: "synthetic-doc-1",
  revision: "1",
  answer: "合成讲解…",
  citations: [{ start: 50, end: 68, quote: "先核对潮位尺读数，再记录风向与浪高。" }]
}
```

`explain` 返回的额外字段被丢弃；结果边界沿用 RD06 引文合同：`requestId`/`docId`/`revision` 必须与当前请求一致，`answer` 去空白后非空，`citations` 为非空数组，每条 `{start,end,quote}` 须 `end > start`、整页 UTF-16 区间完全落在当前 `anchor [start,end)` 内、不拆开 UTF-16 代理对、`quote.trim()` 非空、`quote.length === end-start` 且逐字等于 `anchor.quote.slice(start-anchor.start, end-anchor.start)`；否则整单以 `invalid-result` 拒绝，不返回部分讲解，也不重新推理。

## 方法

### `ask(ctx, ask) -> Promise<Explain>`

- 入口校验顺序：`disposed` → `ctx` 结构 → 会话绑定 → `authorize` → `currentEpoch` 与 `ctx.epoch` → `ask` 字段 → 重复 `requestId`。任一步失败立即以对应 `ReadingTransportError` reject，不调用 `explain`，不占用未通过校验的 requestId。
- 通过后永久记录 `requestId`（**取消、失败、完成后都不能再用同一 id 复活**），绑定会话、创建 `AbortController`，调用 `explain(safeAsk, { signal })`。
- 同一会话可同时跟踪多个不同 `requestId` 的在途请求（各自 signal、各自结算）；`cancel`/`dispose` 按请求精确隔离。前端 RD07 单通道互斥仍由宿主/RD07 负责。
- 结果/错误到达时若已取消/已 dispose，忽略且不二次结算。否则再次检查 disposed、会话匹配、`authorize(ctx)`（false/抛错/Promise => `revoked`）、`ctx.epoch` 与 `currentEpoch()`（变化 => `stale-epoch`；读取失败 => `epoch-unavailable`），再校验结果结构并结算一次。

### `cancel(ctx, requestId) -> { cancelled, status, requestId }`（同步）

- 仅检查 disposed、`ctx.sessionId` 匹配、`requestId` 非空与存在活动请求；**不检查授权和 epoch**（取消优先于撤权/旧 epoch 拦截）。
- 成功时同步 `controller.abort()` 真实中止传入模型的 signal，在返回前以 `AbortError`（`code/status === "cancelled"`）拒绝对应 `ask` 一次，返回 `{ cancelled: true, status: "cancelled", requestId }`。之后模型的 resolve/reject 全部丢弃，重复取消返回 `not-found`。
- 其他返回值：`invalid-context`、`session-mismatch`、`invalid-request-id`、`not-found`、`disposed`；均 `cancelled: false` 且不会 abort 其他会话/请求。

### `dispose() -> { disposed: true, aborted: n }`（同步、幂等）

- 首次调用同步中止全部活动请求的真实 signal，逐一以 `code/status === "disposed"` 拒绝未结算 `ask`，返回中止数量；之后 `ask` 拒绝 `disposed`、`cancel` 返回 `disposed`；重复调用返回 `{disposed:true, aborted:0}`。

## 错误契约

所有 `ask` 拒绝值为 `ReadingTransportError`（取消时 `name === "AbortError"`），带 `code` 与等同的 `status`（传入字符串 `requestId` 时还带 `requestId`）；消息为固定中文短句，不含选段、问题、路径或令牌：

| code / status | 含义 |
|---|---|
| `invalid-context` | `ctx` 或 `sessionId`/`epoch` 结构无效 |
| `invalid-ask` | Ask 字段非法或越界 |
| `unauthorized` | 入口 `authorize(ctx)` 不允许/抛错/异步返回 |
| `revoked` | 请求进行中授权失效（结果边界复核失败） |
| `session-mismatch` | `ctx.sessionId` 与 handler 绑定会话不一致或中途变更 |
| `stale-epoch` | `ctx.epoch` 与 `currentEpoch()` 不一致或结果到达时已变化 |
| `epoch-unavailable` | `currentEpoch()` 抛错或返回非法值 |
| `duplicate-request-id` | `requestId` 曾被使用/仍活动，禁止复活 |
| `cancelled` | 已由 `cancel()` 取消（`name: "AbortError"`） |
| `disposed` | handler 已关闭 |
| `explain-failed` | 绑定模型失败/同步抛出，未产生可展示结果 |
| `invalid-result` | 模型结果结构错误或不属于当前请求 |

## 合成样本复现

```powershell
node --test code/desktop_unity/reading/transport/index.test.cjs
node --unhandled-rejections=strict code/desktop_unity/reading/transport/strict-process-regression.cjs
```

`index.test.cjs` 只使用本地合成 `Ask`/`Explain`、同步授权/epoch 回调与确定性延迟桩，不联网、不调用真实模型、不读取任何真实文档。除原有成功/失败/取消/并发/会话/epoch/重复 id/dispose 检查外，还覆盖：`authorize`/`currentEpoch` 返回 `Promise.reject` 的严格模式独立进程回归（观察 rejection、`unhandledRejection === 0`、退出码 0，随后下一问正常完成）；`authorize` 或 `currentEpoch` 回调内重入 `dispose()` 时 `explain` 调用次数为 0 且最终 `disposed`；回调内修改 `ctx.sessionId`/`ctx.epoch` 在发送前被拦截；结果边界拒绝空 `citations`、空 `answer`、选区外引用（如选段 `[30,32)` 返回 `[0,2)`）、区间内改字、越界范围与拆分 UTF-16 代理对。`strict-process-regression.cjs` 可直接由 `node --unhandled-rejections=strict` 运行并输出合成结果 JSON。

## 已知边界与未验项

- 本包只提供传输适配器，不创建 Bridge 入口、路由、鉴权回调实现、HTTP/WebSocket 端点或 UI。
- 撤权由宿主 `authorize(ctx)` 回调表达：模块在入口与结果边界读取。若模型调用长时间不结算且宿主撤权，宿主必须同时调用 `cancel(ctx, requestId)` 或 `dispose()` 才能立刻中止在途信号；本模块没有后台轮询/事件订阅。
- `explain` 的模型/引文质量与真实 8B 行为不在本包测试范围；测试均为合成替身，未调用真实模型或正式 Bridge/WebView2/Unity。
- `docId` 无路径校验与选段边界校验是最外层格式约束；运输层没有整页正文，不能独立证明 `quote` 来自真实 PDF 页面（依赖 RD03/RD05 可信锚）。
