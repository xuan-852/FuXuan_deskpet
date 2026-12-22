# RD03 · 页内文本层稳定锚点 (`frontend/reading/anchor/`)

## 导出接口

```js
import { makeAnchor, resolveAnchor } from './index.mjs';

const anchor = makeAnchor(pageRoot, range, docId, revision, page);
const restoredRange = resolveAnchor(pageRoot, anchor);
```

- 宿主 `pageRoot` 必须提供 `data-doc-id`、`data-revision`、`data-page`
- `Anchor = { docId, revision, page, start, end, quote }`
  - `docId`：不含路径的非空会话字符串（拒绝 `/`、`\`、`:`、`..`、控制字符）
  - `revision`：正整数字符串（`/^[1-9]\d*$/`）
  - `page`：从 `1` 开始的正整数
  - `[start, end)`：`pageRoot.textContent` 的 UTF-16 半开区间
  - `quote`：`pageRoot.textContent.slice(start, end)`
- 任一校验失败（含跨页选区、宿主元数据不一致、重排原文变化、换文档、跨版本、折叠/反向选区）一律返回 `null`，绝不使用全局字符串搜索猜测位置。

## 复现测试

```powershell
node --test frontend/reading/anchor/anchor.test.mjs
```

## 样例 Anchor

见 [`sample-anchor.json`](sample-anchor.json)。

## 宿主接线建议（本任务未改动共享入口）

1. 阅读器每页文本层容器设置 `data-doc-id`、`data-revision`、`data-page`。
2. 用户选区完成后，取所在页 `pageRoot` 调用 `makeAnchor(pageRoot, selection.getRangeAt(0), docId, revision, page)`；返回 `null` 时提示选区无效或跨页。
3. 回指/高亮时调用 `resolveAnchor(pageRoot, anchor)`；返回 `null` 时提示锚点已失效，不尝试模糊匹配。
4. 关闭、撤权或换书时由宿主统一清空会话中的 `Anchor` 对象与引用。
