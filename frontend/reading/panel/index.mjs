/**
 * RD08 — 不挡原文的轻量讲解面板
 *
 * 契约：
 * - mountPanel(root, options, maybeGetViewport?)
 *   options = { onStop, onResume, onClose, getViewport? }
 *   兼容两种传参：getViewport 可放在第二参数对象内（与 RD05 同风格），或作为第三参数传入。
 *   返回 { update({ target, explain, state, selectionRects? }), dispose }
 * - Target 坐标为物理屏幕坐标：{ box, point, visible, ... }
 *   使用 Viewport = { clip, origin, scale } 按 origin/scale 仅换算一次回 CSS 客户区坐标：
 *   css = (physical - origin) / scale
 * - selectionRects 为可选的同帧可见选区 CSS 客户区行框数组（不重复换算，只供布局避让）。
 * - 避让原则：优先放选区右侧/左侧，其次下方/上方，覆盖全段多行行框；空间不足退到侧栏；缺失或放不下时如实显示状态。
 * - 关闭铁律：state === 'closed' 优先隐藏并清空旧引文、正文与状态残留，不再拦截 Esc。
 * - 安全渲染：所有模型正文、引文与错误提示严格通过 textContent 纯文本渲染，绝不注入 HTML。
 */

const EDGE_MARGIN = 12;
const TARGET_GAP = 12;
const MIN_SIDE_WIDTH = 228;
const MIN_VERTICAL_HEIGHT = 136;
const MIN_PANEL_HEIGHT = 148;
const DEFAULT_PANEL_HEIGHT = 236;
const STYLE_ATTR = 'data-fx-reading-panel-style';

function isFiniteNumber(value) {
  return typeof value === 'number' && Number.isFinite(value);
}

function normalizeRect(rect) {
  if (!rect || typeof rect !== 'object') return null;
  let { x, y, width, height } = rect;
  if (!isFiniteNumber(x) && isFiniteNumber(rect.left)) x = rect.left;
  if (!isFiniteNumber(y) && isFiniteNumber(rect.top)) y = rect.top;
  if (!isFiniteNumber(width) && isFiniteNumber(rect.left) && isFiniteNumber(rect.right)) {
    width = rect.right - rect.left;
  }
  if (!isFiniteNumber(height) && isFiniteNumber(rect.top) && isFiniteNumber(rect.bottom)) {
    height = rect.bottom - rect.top;
  }
  if (![x, y, width, height].every(isFiniteNumber)) return null;
  if (width < 0 || height < 0) return null;
  return { x, y, width, height };
}

export function normalizeSelectionRects(selectionRects) {
  if (!selectionRects || typeof selectionRects !== 'object') return [];
  let rawItems = [];
  if (Array.isArray(selectionRects)) {
    rawItems = selectionRects;
  } else if (
    typeof selectionRects.length === 'number' &&
    Number.isInteger(selectionRects.length) &&
    selectionRects.length >= 0
  ) {
    const hasItem = typeof selectionRects.item === 'function';
    for (let i = 0; i < selectionRects.length; i += 1) {
      rawItems.push(hasItem ? selectionRects.item(i) : selectionRects[i]);
    }
  } else if (typeof selectionRects[Symbol.iterator] === 'function') {
    rawItems = Array.from(selectionRects);
  }
  const out = [];
  for (const item of rawItems) {
    const r = normalizeRect(item);
    if (r && r.width > 0 && r.height > 0) {
      out.push(r);
    }
  }
  return out;
}

function anyRectsOverlap(candidate, rectList) {
  if (!candidate || !Array.isArray(rectList) || rectList.length === 0) return false;
  for (const r of rectList) {
    if (rectsOverlap(candidate, r)) return true;
  }
  return false;
}

function computeUnionRect(rectList) {
  if (!Array.isArray(rectList) || rectList.length === 0) return null;
  let minX = Infinity;
  let minY = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;
  for (const r of rectList) {
    if (r.x < minX) minX = r.x;
    if (r.y < minY) minY = r.y;
    if (r.x + r.width > maxX) maxX = r.x + r.width;
    if (r.y + r.height > maxY) maxY = r.y + r.height;
  }
  if (!Number.isFinite(minX) || maxX <= minX || maxY <= minY) return null;
  return { x: minX, y: minY, width: maxX - minX, height: maxY - minY };
}

function normalizePoint(point) {
  if (!point || typeof point !== 'object') return null;
  const { x, y } = point;
  if (![x, y].every(isFiniteNumber)) return null;
  return { x, y };
}

export function normalizeViewport(viewport) {
  if (!viewport || typeof viewport !== 'object') return null;
  const clip = normalizeRect(viewport.clip);
  const origin = normalizePoint(viewport.origin);
  const scale = viewport.scale;
  if (!clip || clip.width <= 0 || clip.height <= 0) return null;
  if (!origin) return null;
  if (!isFiniteNumber(scale) || scale <= 0) return null;
  return { clip, origin, scale };
}

/**
 * 将物理屏幕坐标 Target 按 Viewport(origin, scale) 仅转换一次回 CSS 客户区坐标。
 */
export function physicalTargetToCss(target, viewport) {
  if (!target || typeof target !== 'object' || target.visible === false) {
    return null;
  }
  const vp = normalizeViewport(viewport);
  if (!vp) return null;

  const { origin, scale } = vp;
  const rawBox = normalizeRect(target.box);
  const rawPoint = normalizePoint(target.point);

  const box = rawBox
    ? {
        x: (rawBox.x - origin.x) / scale,
        y: (rawBox.y - origin.y) / scale,
        width: rawBox.width / scale,
        height: rawBox.height / scale,
      }
    : null;

  const point = rawPoint
    ? {
        x: (rawPoint.x - origin.x) / scale,
        y: (rawPoint.y - origin.y) / scale,
      }
    : box
      ? {
          x: box.x + box.width / 2,
          y: box.y + box.height / 2,
        }
      : null;

  if (!box && !point) {
    return null;
  }

  const guardBox = box && box.width > 0 && box.height > 0
    ? box
    : {
        x: point.x - 16,
        y: point.y - 10,
        width: 32,
        height: 20,
      };

  return { box, point, guardBox };
}

export function rectsOverlap(a, b, epsilon = 0.01) {
  if (!a || !b) return false;
  const ax1 = a.x;
  const ay1 = a.y;
  const ax2 = a.x + a.width;
  const ay2 = a.y + a.height;
  const bx1 = b.x;
  const by1 = b.y;
  const bx2 = b.x + b.width;
  const by2 = b.y + b.height;

  return (
    Math.min(ax2, bx2) - Math.max(ax1, bx1) > epsilon &&
    Math.min(ay2, by2) - Math.max(ay1, by1) > epsilon
  );
}

function clamp(min, max, val) {
  if (max < min) return min;
  return Math.max(min, Math.min(max, val));
}

function clampRectWithin(rect, bounds) {
  const width = clamp(Math.min(160, bounds.width), bounds.width, rect.width);
  const height = clamp(Math.min(120, bounds.height), bounds.height, rect.height);
  const x = clamp(bounds.x, bounds.x + bounds.width - width, rect.x);
  const y = clamp(bounds.y, bounds.y + bounds.height - height, rect.y);
  return { x, y, width, height };
}

/**
 * 纯几何避让求解器（全部使用 CSS 客户区坐标）：
 * - 支持传入单个目标框，或传入多行选区行框数组（或通过 options.selectionRects 补充）
 * - 优先右/左侧栏位，其次下方/上方
 * - 空间不足退到非重叠侧栏或安全边界内最小碰撞位置，并如实返回 occludesTarget
 */
export function computePanelPlacement(clipInput, targetOrRectsInput, options = {}) {
  const clip = normalizeRect(clipInput) || { x: 0, y: 0, width: 800, height: 600 };
  const margin = isFiniteNumber(options.margin) ? options.margin : EDGE_MARGIN;
  const gap = isFiniteNumber(options.gap) ? options.gap : TARGET_GAP;
  const inner = {
    x: clip.x + Math.min(margin, Math.max(0, clip.width / 12)),
    y: clip.y + Math.min(margin, Math.max(0, clip.height / 12)),
    width: Math.max(120, clip.width - Math.min(margin, clip.width / 12) * 2),
    height: Math.max(100, clip.height - Math.min(margin, clip.height / 12) * 2),
  };

  const narrowViewport = clip.width < 560;
  const targetWidth = narrowViewport
    ? inner.width
    : clamp(248, 320, Math.floor(inner.width * 0.34));
  const desiredHeight = clamp(
    MIN_PANEL_HEIGHT,
    inner.height,
    isFiniteNumber(options.preferredHeight) ? options.preferredHeight : DEFAULT_PANEL_HEIGHT,
  );

  const avoidRects = [];
  if (Array.isArray(targetOrRectsInput)) {
    for (const item of targetOrRectsInput) {
      const r = normalizeRect(item);
      if (r && r.width > 0 && r.height > 0) avoidRects.push(r);
    }
  } else {
    const single = normalizeRect(targetOrRectsInput);
    if (single && single.width > 0 && single.height > 0) avoidRects.push(single);
  }
  if (options.selectionRects) {
    avoidRects.push(...normalizeSelectionRects(options.selectionRects));
  }

  const targetBox = computeUnionRect(avoidRects);
  if (!targetBox || targetBox.width <= 0 || targetBox.height <= 0) {
    const docked = clampRectWithin(
      {
        x: narrowViewport ? inner.x : inner.x + inner.width - targetWidth,
        y: inner.y + inner.height - desiredHeight,
        width: targetWidth,
        height: desiredHeight,
      },
      inner,
    );
    return {
      ...docked,
      placement: 'sidebar',
      docked: true,
      occludesTarget: false,
      avoidUnionBox: null,
    };
  }

  const innerRight = inner.x + inner.width;
  const innerBottom = inner.y + inner.height;
  const tRight = targetBox.x + targetBox.width;
  const tBottom = targetBox.y + targetBox.height;

  // 1. 尝试目标右侧（适合宽屏/中屏页边留白）
  const rightAvailWidth = innerRight - (tRight + gap);
  if (!narrowViewport && rightAvailWidth >= MIN_SIDE_WIDTH) {
    const width = Math.min(targetWidth, rightAvailWidth);
    const height = Math.min(desiredHeight, inner.height);
    const candidate = clampRectWithin(
      {
        x: tRight + gap,
        y: targetBox.y - 8,
        width,
        height,
      },
      inner,
    );
    if (!anyRectsOverlap(candidate, avoidRects)) {
      return {
        ...candidate,
        placement: 'right',
        docked: false,
        occludesTarget: false,
        avoidUnionBox: targetBox,
      };
    }
  }

  // 2. 尝试目标左侧
  const leftAvailWidth = targetBox.x - gap - inner.x;
  if (!narrowViewport && leftAvailWidth >= MIN_SIDE_WIDTH) {
    const width = Math.min(targetWidth, leftAvailWidth);
    const height = Math.min(desiredHeight, inner.height);
    const candidate = clampRectWithin(
      {
        x: targetBox.x - gap - width,
        y: targetBox.y - 8,
        width,
        height,
      },
      inner,
    );
    if (!anyRectsOverlap(candidate, avoidRects)) {
      return {
        ...candidate,
        placement: 'left',
        docked: false,
        occludesTarget: false,
        avoidUnionBox: targetBox,
      };
    }
  }

  // 3. 尝试目标下方 / 上方（窄窗或长行首选）
  const belowAvailHeight = innerBottom - (tBottom + gap);
  const aboveAvailHeight = targetBox.y - gap - inner.y;

  const preferBelow =
    belowAvailHeight >= MIN_VERTICAL_HEIGHT &&
    (belowAvailHeight >= aboveAvailHeight || belowAvailHeight >= desiredHeight);

  if (preferBelow) {
    const height = Math.min(desiredHeight, belowAvailHeight);
    const width = narrowViewport ? inner.width : Math.min(340, inner.width);
    const preferredX = narrowViewport
      ? inner.x
      : clamp(inner.x, innerRight - width, targetBox.x);
    const candidate = {
      x: preferredX,
      y: clamp(tBottom + gap, innerBottom - height, tBottom + gap),
      width,
      height,
    };
    if (!anyRectsOverlap(candidate, avoidRects)) {
      return {
        ...candidate,
        placement: 'below',
        docked: false,
        occludesTarget: false,
        avoidUnionBox: targetBox,
      };
    }
  }

  if (aboveAvailHeight >= MIN_VERTICAL_HEIGHT) {
    const height = Math.min(desiredHeight, aboveAvailHeight);
    const width = narrowViewport ? inner.width : Math.min(340, inner.width);
    const preferredX = narrowViewport
      ? inner.x
      : clamp(inner.x, innerRight - width, targetBox.x);
    const candidate = {
      x: preferredX,
      y: Math.max(inner.y, targetBox.y - gap - height),
      width,
      height,
    };
    if (!anyRectsOverlap(candidate, avoidRects)) {
      return {
        ...candidate,
        placement: 'above',
        docked: false,
        occludesTarget: false,
        avoidUnionBox: targetBox,
      };
    }
  }

  // 4. 空间不足退到侧栏（优先挑最大剩余条带且保证绝不重叠任何选区行框）
  const stripCandidates = [
    rightAvailWidth >= 140
      ? {
          x: tRight + gap,
          y: inner.y,
          width: Math.min(targetWidth, rightAvailWidth),
          height: inner.height,
        }
      : null,
    leftAvailWidth >= 140
      ? {
          x: inner.x,
          y: inner.y,
          width: Math.min(targetWidth, leftAvailWidth),
          height: inner.height,
        }
      : null,
    belowAvailHeight >= 88
      ? {
          x: inner.x,
          y: tBottom + gap,
          width: inner.width,
          height: belowAvailHeight,
        }
      : null,
    aboveAvailHeight >= 88
      ? {
          x: inner.x,
          y: inner.y,
          width: inner.width,
          height: aboveAvailHeight,
        }
      : null,
  ].filter(Boolean);

  let bestNonOverlap = null;
  let bestArea = -1;
  for (const strip of stripCandidates) {
    if (!anyRectsOverlap(strip, avoidRects)) {
      const area = strip.width * strip.height;
      if (area > bestArea) {
        bestArea = area;
        bestNonOverlap = strip;
      }
    }
  }

  if (bestNonOverlap) {
    return {
      ...bestNonOverlap,
      placement: 'sidebar',
      docked: true,
      occludesTarget: false,
      avoidUnionBox: targetBox,
    };
  }

  // 极端全屏或行间窄缝兜底：固定右侧/底侧紧凑栏，并如实标记 occludesTarget
  const fallback = clampRectWithin(
    {
      x: narrowViewport ? inner.x : innerRight - Math.min(260, inner.width),
      y: narrowViewport ? innerBottom - Math.min(136, inner.height) : inner.y,
      width: narrowViewport ? inner.width : Math.min(260, inner.width),
      height: Math.min(narrowViewport ? 136 : desiredHeight, inner.height),
    },
    inner,
  );
  return {
    ...fallback,
    placement: 'sidebar',
    docked: true,
    occludesTarget: anyRectsOverlap(fallback, avoidRects),
    avoidUnionBox: targetBox,
  };
}

function normalizeStateInput(stateInput, explain, target) {
  let rawStatus = 'idle';
  let theme = 'light';
  let pauseReason = null;
  let message = null;

  if (typeof stateInput === 'string' && stateInput.trim().length > 0) {
    rawStatus = stateInput.trim().toLowerCase();
  } else if (stateInput && typeof stateInput === 'object') {
    if (typeof stateInput.status === 'string' && stateInput.status.trim().length > 0) {
      rawStatus = stateInput.status.trim().toLowerCase();
    } else if (typeof stateInput.phase === 'string' && stateInput.phase.trim().length > 0) {
      rawStatus = stateInput.phase.trim().toLowerCase();
    }
    if (stateInput.theme === 'dark' || stateInput.theme === 'light') {
      theme = stateInput.theme;
    }
    if (typeof stateInput.pauseReason === 'string') {
      pauseReason = stateInput.pauseReason;
    }
    if (typeof stateInput.message === 'string') {
      message = stateInput.message;
    }
  }

  if (rawStatus === 'loading' || rawStatus === 'pending' || rawStatus === 'asking') {
    rawStatus = 'waiting';
  } else if (rawStatus === 'explaining' || rawStatus === 'active' || rawStatus === 'accepted') {
    rawStatus = 'ready';
  } else if (rawStatus === 'cancelled') {
    rawStatus = 'stopped';
  } else if (rawStatus === 'idle' && explain) {
    rawStatus = 'ready';
  } else if (rawStatus === 'idle' && target && target.visible !== false) {
    rawStatus = 'waiting';
  }

  return {
    status: rawStatus,
    theme,
    pauseReason,
    message,
  };
}

function ensureStyles(doc) {
  if (!doc || !doc.head || typeof doc.createElement !== 'function') return;
  if (typeof doc.querySelector === 'function' && doc.querySelector(`style[${STYLE_ATTR}]`)) {
    return;
  }
  const style = doc.createElement('style');
  style.setAttribute(STYLE_ATTR, '1');
  style.textContent = `
.fx-reading-panel-host {
  position: absolute;
  inset: 0;
  pointer-events: none;
  z-index: 90;
  box-sizing: border-box;
}
.fx-reading-panel {
  position: absolute;
  pointer-events: auto;
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 12px 14px;
  border-radius: 12px;
  font-family: "Microsoft YaHei UI", "PingFang SC", system-ui, -apple-system, sans-serif;
  font-size: 13px;
  line-height: 1.55;
  overflow: hidden;
  transition: left 120ms ease, top 120ms ease, width 120ms ease, height 120ms ease;
  --fx-bg: #ffffff;
  --fx-border: #cbd5e1;
  --fx-text: #0f172a;
  --fx-muted: #475569;
  --fx-quote-bg: #f1f5f9;
  --fx-quote-border: #2563eb;
  --fx-btn-bg: #f8fafc;
  --fx-btn-border: #cbd5e1;
  --fx-btn-text: #0f172a;
  --fx-primary-bg: #1d4ed8;
  --fx-primary-text: #ffffff;
  --fx-warn-bg: #fef3c7;
  --fx-warn-text: #92400e;
  background: var(--fx-bg);
  color: var(--fx-text);
  border: 1px solid var(--fx-border);
  box-shadow: 0 10px 28px rgba(15, 23, 42, 0.14);
}
.fx-reading-panel[data-theme="dark"] {
  --fx-bg: #0f172a;
  --fx-border: #334155;
  --fx-text: #f1f5f9;
  --fx-muted: #94a3b8;
  --fx-quote-bg: #1e293b;
  --fx-quote-border: #60a5fa;
  --fx-btn-bg: #1e293b;
  --fx-btn-border: #475569;
  --fx-btn-text: #f1f5f9;
  --fx-primary-bg: #2563eb;
  --fx-primary-text: #ffffff;
  --fx-warn-bg: #451a03;
  --fx-warn-text: #fcd34d;
  box-shadow: 0 12px 32px rgba(0, 0, 0, 0.45);
}
.fx-reading-panel[hidden] {
  display: none !important;
}
.fx-rp-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  flex: 0 0 auto;
}
.fx-rp-badge {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  font-weight: 600;
  color: var(--fx-muted);
}
.fx-rp-badge[data-status="waiting"] {
  color: var(--fx-quote-border);
}
.fx-rp-badge[data-status="paused"],
.fx-rp-badge[data-status="stopped"] {
  color: var(--fx-warn-text);
  background: var(--fx-warn-bg);
  padding: 2px 8px;
  border-radius: 999px;
}
.fx-rp-target-note {
  font-size: 11px;
  color: var(--fx-muted);
  white-space: nowrap;
}
.fx-rp-body {
  flex: 1 1 auto;
  min-height: 0;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding-right: 2px;
}
.fx-rp-quote {
  margin: 0;
  padding: 6px 10px;
  border-left: 3px solid var(--fx-quote-border);
  background: var(--fx-quote-bg);
  color: var(--fx-muted);
  font-size: 12px;
  border-radius: 0 6px 6px 0;
  overflow-wrap: anywhere;
  word-break: break-word;
}
.fx-rp-answer {
  margin: 0;
  color: var(--fx-text);
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  word-break: break-word;
}
.fx-rp-actions {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 8px;
  flex: 0 0 auto;
  flex-wrap: wrap;
}
.fx-rp-btn {
  appearance: none;
  border: 1px solid var(--fx-btn-border);
  background: var(--fx-btn-bg);
  color: var(--fx-btn-text);
  border-radius: 8px;
  padding: 5px 11px;
  font-size: 12px;
  font-weight: 600;
  cursor: pointer;
  line-height: 1.4;
}
.fx-rp-btn[data-primary="true"]:not(:disabled) {
  background: var(--fx-primary-bg);
  border-color: var(--fx-primary-bg);
  color: var(--fx-primary-text);
}
.fx-rp-btn:disabled {
  opacity: 0.42;
  cursor: not-allowed;
}
.fx-rp-btn:focus-visible {
  outline: 2px solid var(--fx-quote-border);
  outline-offset: 2px;
}
`;
  doc.head.appendChild(style);
}

function getDefaultViewport(root) {
  const rect = typeof root.getBoundingClientRect === 'function'
    ? root.getBoundingClientRect()
    : null;
  const width = rect && isFiniteNumber(rect.width) && rect.width > 0
    ? rect.width
    : isFiniteNumber(root.clientWidth) && root.clientWidth > 0
      ? root.clientWidth
      : 800;
  const height = rect && isFiniteNumber(rect.height) && rect.height > 0
    ? rect.height
    : isFiniteNumber(root.clientHeight) && root.clientHeight > 0
      ? root.clientHeight
      : 600;
  const x = rect && isFiniteNumber(rect.x) ? rect.x : (rect && isFiniteNumber(rect.left) ? rect.left : 0);
  const y = rect && isFiniteNumber(rect.y) ? rect.y : (rect && isFiniteNumber(rect.top) ? rect.top : 0);

  return {
    clip: { x, y, width, height },
    origin: { x: 0, y: 0 },
    scale: 1,
  };
}

export function mountPanel(root, options = {}, maybeGetViewport = undefined) {
  if (!root || typeof root !== 'object' || typeof root.appendChild !== 'function') {
    throw new TypeError('mountPanel requires a valid DOM root element');
  }
  if (!options || typeof options !== 'object') {
    throw new TypeError('mountPanel requires an options object');
  }

  const {
    onStop = () => {},
    onResume = () => {},
    onClose = () => {},
    getViewport: optionGetViewport,
  } = options;

  for (const [name, fn] of [
    ['onStop', onStop],
    ['onResume', onResume],
    ['onClose', onClose],
  ]) {
    if (typeof fn !== 'function') {
      throw new TypeError(`mountPanel requires ${name} to be a function`);
    }
  }

  const resolveViewportFn =
    typeof optionGetViewport === 'function'
      ? optionGetViewport
      : typeof maybeGetViewport === 'function'
        ? maybeGetViewport
        : () => getDefaultViewport(root);

  const doc = root.ownerDocument || (typeof document !== 'undefined' ? document : null);
  if (!doc || typeof doc.createElement !== 'function') {
    throw new TypeError('mountPanel requires root.ownerDocument or global document');
  }

  ensureStyles(doc);

  const hostEl = doc.createElement('div');
  hostEl.className = 'fx-reading-panel-host';

  const panelEl = doc.createElement('section');
  panelEl.className = 'fx-reading-panel';
  panelEl.setAttribute('role', 'region');
  panelEl.setAttribute('aria-label', '符玄共读讲解面板');
  panelEl.setAttribute('tabindex', '-1');
  panelEl.hidden = true;

  const headerEl = doc.createElement('div');
  headerEl.className = 'fx-rp-header';

  const badgeEl = doc.createElement('span');
  badgeEl.className = 'fx-rp-badge';
  badgeEl.textContent = '共读讲解';

  const targetNoteEl = doc.createElement('span');
  targetNoteEl.className = 'fx-rp-target-note';

  headerEl.appendChild(badgeEl);
  headerEl.appendChild(targetNoteEl);

  const bodyEl = doc.createElement('div');
  bodyEl.className = 'fx-rp-body';

  const quoteEl = doc.createElement('blockquote');
  quoteEl.className = 'fx-rp-quote';
  quoteEl.hidden = true;

  const answerEl = doc.createElement('p');
  answerEl.className = 'fx-rp-answer';
  answerEl.setAttribute('aria-live', 'polite');

  bodyEl.appendChild(answerEl);
  bodyEl.appendChild(quoteEl);
  let displayedRequest = null;

  const actionsEl = doc.createElement('div');
  actionsEl.className = 'fx-rp-actions';

  const stopBtn = doc.createElement('button');
  stopBtn.type = 'button';
  stopBtn.className = 'fx-rp-btn';
  stopBtn.setAttribute('data-action', 'stop');
  stopBtn.textContent = '停讲';

  const resumeBtn = doc.createElement('button');
  resumeBtn.type = 'button';
  resumeBtn.className = 'fx-rp-btn';
  resumeBtn.setAttribute('data-action', 'resume');
  resumeBtn.textContent = '继续';

  const closeBtn = doc.createElement('button');
  closeBtn.type = 'button';
  closeBtn.className = 'fx-rp-btn';
  closeBtn.setAttribute('data-action', 'close');
  closeBtn.textContent = '关闭';

  actionsEl.appendChild(stopBtn);
  actionsEl.appendChild(resumeBtn);
  actionsEl.appendChild(closeBtn);

  panelEl.appendChild(headerEl);
  panelEl.appendChild(bodyEl);
  panelEl.appendChild(actionsEl);
  hostEl.appendChild(panelEl);
  root.appendChild(hostEl);

  let disposed = false;
  let currentStatus = 'idle';
  let lastLayout = null;
  let lastCssTarget = null;

  function triggerStop() {
    if (disposed) return;
    if (currentStatus === 'waiting' || currentStatus === 'ready') {
      onStop();
    }
  }

  function triggerResume() {
    if (disposed) return;
    if (currentStatus === 'paused' || currentStatus === 'stopped' || currentStatus === 'error') {
      onResume();
    }
  }

  function triggerClose() {
    if (disposed) return;
    onClose();
  }

  stopBtn.addEventListener('click', triggerStop);
  resumeBtn.addEventListener('click', triggerResume);
  closeBtn.addEventListener('click', triggerClose);

  const handledKeyEvents = new WeakSet();

  function handleKeyDown(event) {
    if (disposed || panelEl.hidden || !event) return;
    if (typeof event === 'object') {
      if (handledKeyEvents.has(event)) return;
      handledKeyEvents.add(event);
    }
    if (event.key === 'Escape') {
      event.preventDefault?.();
      event.stopPropagation?.();
      if (currentStatus === 'waiting' || currentStatus === 'ready') {
        triggerStop();
      } else {
        triggerClose();
      }
    }
  }

  panelEl.addEventListener('keydown', handleKeyDown);
  if (typeof root.addEventListener === 'function') {
    root.addEventListener('keydown', handleKeyDown);
  }
  if (typeof doc.addEventListener === 'function') {
    doc.addEventListener('keydown', handleKeyDown);
  }

  function clearPanelContents() {
    displayedRequest = null;
    bodyEl.scrollTop = 0;
    badgeEl.textContent = '';
    badgeEl.removeAttribute('data-status');
    targetNoteEl.textContent = '';
    quoteEl.textContent = '';
    quoteEl.hidden = true;
    answerEl.textContent = '';
    stopBtn.disabled = true;
    resumeBtn.disabled = true;
    stopBtn.setAttribute('data-primary', 'false');
    resumeBtn.setAttribute('data-primary', 'false');
    panelEl.removeAttribute('data-placement');
    panelEl.removeAttribute('data-occludes-target');
    panelEl.removeAttribute('data-avoidance-status');
    lastLayout = null;
    lastCssTarget = null;
  }

  function update(payload = {}) {
    if (disposed) return null;
    const {
      target = null,
      explain = null,
      state = 'idle',
      selectionRects = null,
    } = payload || {};
    const normState = normalizeStateInput(state, explain, target);
    currentStatus = normState.status;

    const shouldHide =
      currentStatus === 'closed' ||
      (currentStatus === 'idle' && !explain && (!target || target.visible === false));

    if (shouldHide) {
      panelEl.hidden = true;
      panelEl.setAttribute('aria-hidden', 'true');
      panelEl.setAttribute('data-status', currentStatus);
      clearPanelContents();
      return {
        visible: false,
        status: currentStatus,
        placement: null,
        occludesTarget: false,
        avoidanceStatus: 'hidden',
        cssTarget: null,
      };
    }

    const activeEl = doc.activeElement;
    const stopWasFocused = activeEl === stopBtn;
    const resumeWasFocused = activeEl === resumeBtn;

    panelEl.hidden = false;
    panelEl.setAttribute('aria-hidden', 'false');
    panelEl.setAttribute('data-theme', normState.theme);
    panelEl.setAttribute('data-status', currentStatus);

    const vp = normalizeViewport(resolveViewportFn()) || getDefaultViewport(root);
    const cssTarget = physicalTargetToCss(target, vp);
    lastCssTarget = cssTarget;
    const selectionBoxes = normalizeSelectionRects(selectionRects);
    const hasSelectionRects = selectionBoxes.length > 0;
    const avoidRects = [...selectionBoxes];
    if (cssTarget?.guardBox) {
      avoidRects.push(cssTarget.guardBox);
    }

    const canStop = currentStatus === 'waiting' || currentStatus === 'ready';
    const canResume = currentStatus === 'paused' || currentStatus === 'stopped' || currentStatus === 'error';

    stopBtn.disabled = !canStop;
    resumeBtn.disabled = !canResume;
    stopBtn.setAttribute('data-primary', canStop ? 'true' : 'false');
    resumeBtn.setAttribute('data-primary', canResume ? 'true' : 'false');

    // 状态文字与纯文本内容（严禁使用 innerHTML）
    badgeEl.setAttribute('data-status', currentStatus);
    if (currentStatus === 'waiting') {
      badgeEl.textContent = '正在思考这段…';
    } else if (currentStatus === 'paused') {
      badgeEl.textContent = normState.pauseReason === 'out-of-view'
        ? '目标已滚出视口（已暂停指向）'
        : normState.pauseReason === 'page-changed'
          ? '已翻页（已暂停指向）'
          : '讲解已暂停';
    } else if (currentStatus === 'stopped') {
      badgeEl.textContent = '已停讲';
    } else if (currentStatus === 'error') {
      badgeEl.textContent = '讲解中断';
    } else {
      badgeEl.textContent = '共读讲解';
    }

    // A new answer starts at its conclusion. A geometry update on the same
    // answer must not interrupt a reader who scrolled down to the citation.
    const requestId = explain?.requestId ?? null;
    if (requestId !== displayedRequest) bodyEl.scrollTop = 0;
    displayedRequest = requestId;
    const quoteParts = [];
    if (explain && Array.isArray(explain.citations)) {
      for (const c of explain.citations) {
        if (c && typeof c.quote === 'string' && c.quote.trim().length > 0) {
          quoteParts.push(c.quote);
        }
      }
    }
    const quoteText = quoteParts.join(' / ');
    if (quoteText.length > 0) {
      quoteEl.hidden = false;
      quoteEl.textContent = `依据：${quoteText}`;
    } else {
      quoteEl.hidden = true;
      quoteEl.textContent = '';
    }

    if (currentStatus === 'waiting' && (!explain || !explain.answer)) {
      answerEl.textContent = normState.message || '正在组织该选段的解释，可随时按“停讲”或 Esc 打断。';
    } else if (currentStatus === 'error') {
      answerEl.textContent = normState.message || (explain && typeof explain.answer === 'string' ? explain.answer : '当前讲解未能完成，可点击“继续”重试或关闭面板。');
    } else if (explain && typeof explain.answer === 'string' && explain.answer.length > 0) {
      answerEl.textContent = explain.answer;
    } else if (normState.message) {
      answerEl.textContent = normState.message;
    } else if (currentStatus === 'stopped') {
      answerEl.textContent = '已停止当前讲解；原文仍保留在页面中，按“继续”可重新讲解。';
    } else {
      answerEl.textContent = '暂未生成讲解内容。';
    }

    const answerLen = answerEl.textContent.length + quoteText.length;
    const estimatedHeight = clamp(
      MIN_PANEL_HEIGHT,
      Math.max(MIN_PANEL_HEIGHT, vp.clip.height - 24),
      138 + Math.ceil(answerLen / 22) * 20,
    );

    const layout = computePanelPlacement(
      vp.clip,
      avoidRects,
      { preferredHeight: estimatedHeight },
    );
    lastLayout = layout;

    let avoidanceStatus = 'clear';
    if (layout.occludesTarget) {
      avoidanceStatus = 'constrained';
      targetNoteEl.textContent = '空间不足 · 可能遮挡原文';
    } else if (!cssTarget && !hasSelectionRects) {
      avoidanceStatus = 'no-target';
      targetNoteEl.textContent = '无目标 · 侧栏停靠';
    } else if (!hasSelectionRects && cssTarget) {
      avoidanceStatus = 'target-only';
      targetNoteEl.textContent = '仅避开首行（未传选区行框）';
    } else {
      avoidanceStatus = 'clear';
      targetNoteEl.textContent = '已避开选区原文';
    }

    const hostRect = typeof hostEl.getBoundingClientRect === 'function'
      ? hostEl.getBoundingClientRect()
      : null;
    const offsetX = hostRect && isFiniteNumber(hostRect.left) && hostRect.width > 0
      ? hostRect.left
      : vp.clip.x;
    const offsetY = hostRect && isFiniteNumber(hostRect.top) && hostRect.height > 0
      ? hostRect.top
      : vp.clip.y;

    panelEl.style.left = `${layout.x - offsetX}px`;
    panelEl.style.top = `${layout.y - offsetY}px`;
    panelEl.style.width = `${layout.width}px`;
    panelEl.style.maxHeight = `${layout.height}px`;
    panelEl.style.height = 'auto';
    if (
      layout.placement === 'above' &&
      layout.avoidUnionBox &&
      typeof panelEl.getBoundingClientRect === 'function'
    ) {
      const measured = panelEl.getBoundingClientRect();
      if (isFiniteNumber(measured?.height) && measured.height > 0 && measured.height < layout.height) {
        const snugY = Math.max(vp.clip.y + EDGE_MARGIN, layout.avoidUnionBox.y - TARGET_GAP - measured.height);
        panelEl.style.top = `${snugY - offsetY}px`;
      }
    }
    panelEl.setAttribute('data-placement', layout.placement);
    panelEl.setAttribute('data-occludes-target', layout.occludesTarget ? 'true' : 'false');
    panelEl.setAttribute('data-avoidance-status', avoidanceStatus);

    // 键盘焦点无损迁移：若用户在“停讲”按下回车切到暂停态，将焦点迁到“继续”
    if (stopWasFocused && stopBtn.disabled && !resumeBtn.disabled && typeof resumeBtn.focus === 'function') {
      resumeBtn.focus();
    } else if (resumeWasFocused && resumeBtn.disabled && !stopBtn.disabled && typeof stopBtn.focus === 'function') {
      stopBtn.focus();
    }

    return {
      visible: true,
      status: currentStatus,
      theme: normState.theme,
      placement: layout.placement,
      docked: layout.docked,
      occludesTarget: layout.occludesTarget,
      avoidanceStatus,
      hasSelectionRects,
      avoidRectCount: avoidRects.length,
      panelRect: {
        x: layout.x,
        y: layout.y,
        width: layout.width,
        height: layout.height,
      },
      cssTarget,
    };
  }

  function dispose() {
    if (disposed) return;
    disposed = true;
    stopBtn.removeEventListener('click', triggerStop);
    resumeBtn.removeEventListener('click', triggerResume);
    closeBtn.removeEventListener('click', triggerClose);
    panelEl.removeEventListener('keydown', handleKeyDown);
    if (typeof root.removeEventListener === 'function') {
      root.removeEventListener('keydown', handleKeyDown);
    }
    if (typeof doc.removeEventListener === 'function') {
      doc.removeEventListener('keydown', handleKeyDown);
    }
    if (typeof hostEl.remove === 'function') {
      hostEl.remove();
    } else if (hostEl.parentNode && typeof hostEl.parentNode.removeChild === 'function') {
      hostEl.parentNode.removeChild(hostEl);
    }
  }

  return {
    update,
    dispose,
    getSnapshot() {
      return {
        disposed,
        status: currentStatus,
        layout: lastLayout,
        cssTarget: lastCssTarget,
        hidden: panelEl.hidden,
      };
    },
  };
}
