# RD08 · 不挡原文的轻量讲解面板

用于在阅读区旁呈现选段依据与讲解结果，支持停讲、继续、关闭、亮/暗主题、窄窗与多行选区联合避让、无目标停靠与全键盘操作；不读取本地文件，也不直接调用任何大模型。

面板先显示讲解，再显示可核对的引文。新请求从顶部显示，同一请求仅更新定位时保留阅读滚动位置。

## 接口

```js
import { mountPanel } from './index.mjs';

const panel = mountPanel(root, {
  onStop,
  onResume,
  onClose,
  getViewport, // 可选，也支持作为第 3 参数传入
});

panel.update({ target, explain, state, selectionRects });
panel.dispose();
```

- `mountPanel(root, { onStop, onResume, onClose, getViewport? }, maybeGetViewport?)`：
  - 返回 `{ update({ target, explain, state, selectionRects? }), dispose, getSnapshot }`。
  - `getViewport()` 与 RD05 同接口，返回 `{ clip: Rect, origin: Point, scale }`（`clip` 为 CSS 客户区坐标，`origin` 为客户区物理原点，可为负，`scale` 为物理/CSS 比）。
  - `selectionRects`：可选，来自同一帧可见选区的客户区 CSS 行框数组（或原生 `DOMRectList`），不重复做 `origin/scale` 换算，仅用于多行避让布局；指向仍保持首行 `target` 不变。
- 导出辅助函数（供纯数学验证）：
  - `physicalTargetToCss(target, viewport)`：将物理屏幕坐标的 `Target` 按 `css = (physical - origin) / scale` **仅换算一次**回 CSS 客户区坐标；`target.visible === false` 或 `box/point` 均空时返回 `null`。
  - `normalizeSelectionRects(selectionRects)`：归一化客户区 CSS 行框数组 / `DOMRectList`。
  - `computePanelPlacement(clip, avoidRectsOrBox, options?)`：计算与 `avoidRects` 全量行框不重叠的面板位置，顺序为 `right -> left -> below -> above -> sidebar`。

## 避让状态与关闭优先级

1. **多行选区避让与如实提示**：
   - 传入 `selectionRects` 且避让成功：`已避开选区原文`（`avoidanceStatus: 'clear'`）；
   - 缺失 `selectionRects`（仅传单行 `target`）：`仅避开首行（未传选区行框）`（`avoidanceStatus: 'target-only'`），不伪称避开整段；
   - 选区过大导致任何候选区域都无法放下：`空间不足 · 可能遮挡原文`（`occludesTarget: true`，`avoidanceStatus: 'constrained'`）；
   - 无目标：`无目标 · 侧栏停靠`（`avoidanceStatus: 'no-target'`）。
2. **关闭优先与残留清理**：
   - `state === 'closed'`（即使调用方同时传了旧 `target` / `explain`）或清空输入关闭时，**优先隐藏面板并彻底清空引文、正文、按钮禁用态与状态属性**，且隐藏后立即停止拦截 `Escape`。
3. **纯文本与键盘路径**：
   - `explain.answer`、`explain.citations[].quote` 与状态提示均严格经 `.textContent` 写入，不解析 HTML。
   - `Tab` / `Shift+Tab` 在 `停讲`、`继续`、`关闭` 三个原生按钮间切换；`Enter` / `Space` 激活焦点按钮；`Escape` 在可见等待/讲解态触发 `onStop()`，在暂停/停讲/错误态触发 `onClose()`；焦点在 `停讲` 上切入暂停态时自动迁移至 `继续`。

## 复现命令

```bash
node --test frontend/reading/panel/panel.test.mjs
node frontend/reading/panel/selftest-browser.mjs
```
