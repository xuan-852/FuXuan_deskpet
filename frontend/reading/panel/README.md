# RD08 · 不挡原文的轻量讲解面板

用于在阅读区旁呈现选段依据与讲解结果，支持停讲、继续、关闭、亮/暗主题、窄窗自适应、无目标停靠与全键盘操作；不读取本地文件，也不直接调用任何大模型。

## 接口

```js
import { mountPanel } from './index.mjs';

const panel = mountPanel(root, {
  onStop,
  onResume,
  onClose,
  getViewport, // 可选，也支持作为第 3 参数传入
});

panel.update({ target, explain, state });
panel.dispose();
```

- `mountPanel(root, { onStop, onResume, onClose, getViewport? }, maybeGetViewport?)`：
  - 返回 `{ update({ target, explain, state }), dispose, getSnapshot }`。
  - `getViewport()` 与 RD05 同接口，返回 `{ clip: Rect, origin: Point, scale }`（`clip` 为 CSS 客户区坐标，`origin` 为客户区物理原点，可为负，`scale` 为物理/CSS 比）。
- 导出辅助函数（供纯数学验证）：
  - `physicalTargetToCss(target, viewport)`：将物理屏幕坐标的 `Target` 按 `css = (physical - origin) / scale` **仅换算一次**回 CSS 客户区坐标；`target.visible === false` 或 `box/point` 均空时返回 `null`。
  - `computePanelPlacement(clip, targetCssBox, options?)`：计算不遮挡 `targetCssBox` 的面板位置，顺序为 `right -> left -> below -> above -> sidebar`（空间不足退到非重叠侧栏）。

## 交互、安全与键盘路径

1. **纯文本渲染**：`explain.answer`、`explain.citations[].quote` 与状态提示均严格经 `.textContent` 写入，不解析 HTML。
2. **等待可打断**：`state` 为 `'waiting'` / `'loading'` 时 `停讲` 按钮立即处于可用状态。
3. **键盘路径**：
   - `Tab` / `Shift+Tab` 在 `停讲`、`继续`、`关闭` 三个原生按钮之间切换；
   - `Enter` / `Space` 激活当前聚焦按钮；
   - `Escape` 在讲解/等待态触发 `onStop()`，在暂停/停讲/错误态触发 `onClose()`；
   - 若焦点正停留在 `停讲` 并切换至 `paused` / `stopped`，焦点自动迁移至 `继续` 按钮，避免焦点丢失。

## 复现命令

```bash
node --test frontend/reading/panel/panel.test.mjs
node frontend/reading/panel/selftest-browser.mjs
```
