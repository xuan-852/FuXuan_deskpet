# RD07 · 共读单通道状态机与取消控制

负责前端共读问答会话的单通道并发互斥、取消/停机时序与过期响应拦截；与 Bridge 的 `ControlEpoch` 完全解耦，不接入真实大模型。

## 接口

```js
import { createSession } from './index.mjs';

const session = createSession({ request, stop, render, clear, onTargetPause });
const { ask, accept, cancel, dispose } = session;
```

- `createSession({ request, stop, render, clear, onTargetPause? })`：
  - `request(Ask)`：必填，发起一次问答请求并返回 `Promise<Explain>`。
  - `stop(requestId)`：必填，停止指定在途请求。
  - `render(Explain, context)`：必填，渲染通过校验的解释结果。
  - `clear()`：必填，清空当前解释与指向状态。
  - `onTargetPause(info)`：可选，翻页或滚出视口引起指向暂停/恢复时通知宿主。
- 主接口 `{ ask, accept, cancel, dispose }`：
  - `ask(Ask)`：校验 `Ask = { requestId, anchor: { docId, revision, page, start, end, quote }, question }`，分配单调前端序号 `seq` 并发起请求；若已有旧请求/旧解释或发生切书，先执行停止流程。
  - `accept(Explain)`：独立校验并接收入站 `Explain = { requestId, docId, revision, answer, citations: [{ start, end, quote }] }`（可用于事件推送通道与异步竞态验证）。
  - `cancel(reason?)`：取消当前在途请求与已渲染解释。
  - `dispose()`：永久销毁会话，释放活跃状态；**重复调用为幂等空操作**，不会重复触发 `clear()` / `stop()`。
- 辅助状态控制方法（同一会话对象上提供）：
  - `switchDocument({ docId, revision })`：文档或版本切换时触发停止流程（与 `ask()` 传新 `docId`/`revision` 等价）。
  - `updateView({ page?, visible? })`：处理翻页（`page` 变化）或滚出视口（`visible: false`），**只暂停靶向指向，不取消进行中请求，也不清空有效解释**。
  - `revoke({ lock = true }?)` / `restore()`：撤销当前请求/权限并触发停止；默认锁定后续提问直到 `restore()`。
  - `getState()`：返回只读会话快照。

## 停止与拒绝规则

1. **停止顺序铁律**：触发 `cancel`、新 `ask`、切书（`docId` 或 `revision` 变化）、`revoke`、`dispose` 时，**先更新内部态，再同步调用 `clear()`，最后调用 `stop(requestId)`**（无在途请求时不调用 `stop`）。
2. **过期/非法响应拦截**：以下 `Explain` 一律拒绝（不调用 `render()`，也不重启已停请求）：
   - 会话已 `dispose` 或 `revoke`；
   - 结构不符合 `Explain` 契约；
   - 重复响应（同 `requestId` 已完成或 `ask` 复用已用 `requestId`）；
   - `docId` 或 `revision` 与当前文档不一致（切书后晚到）；
   - 非当前活跃 `seq` / `requestId`（如 `A` 慢 `B` 快时 `B` 胜出，迟到的 `A` 被丢弃；以及取消后的晚到响应）。
3. **翻页保护**：`updateView({ page })` 偏离 `anchor.page` 或 `updateView({ visible: false })` 仅置位 `targetPaused = true`；回到原页且可见时自动恢复 `targetPaused = false`，全程不调用 `clear()` / `stop()`。

## 复现命令

```bash
node --test frontend/reading/control/control.test.mjs
```
