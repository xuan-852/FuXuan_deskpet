/**
 * RD04 · 原文位置 → 屏幕物理坐标（纯函数，无副作用）
 *
 * 输入全部是 CSS 客户区坐标；只有最后一步才乘一次 viewport.scale 并加 origin。
 * 中间计算不做任何四舍五入，保留原始浮点精度。
 *
 * 数据约定：
 *   Rect     = { x, y, width, height }                 // CSS 客户区坐标
 *   Point    = { x, y }                                // origin 为屏幕物理坐标，可为负
 *   Viewport = { clip: Rect, origin: Point, scale }    // scale 为物理像素 / CSS 像素，只乘一次
 *
 * 约定扩展（可选，不影响基础契约）：
 *   - `rects` 兼容原生 `Array`、类数组 `DOMRectList`（如 `range.getClientRects()`）及可迭代集合，并导出 `toRectArray(rects)`。
 *   - rect 上可带 `visible: false` 或 `occluded: true`，表示该行被覆盖层挡住，直接跳过。
 *   - viewport 上可带 `occluders: Rect[]`，表示覆盖在阅读视口上的遮挡矩形（CSS 客户区坐标）。
 *     被遮挡的部分会从候选行中扣除；同一行被切成多块时仅在可读片段中取面积最大的一块。
 *
 * 选择规则：
 *   1. 跳过非有限、零/负面积、被标记遮挡的 rect。
 *   2. 逐个与 viewport.clip 相交，保留正面积交集（完全在视口外即丢弃）。
 *   3. 扣除 occluders 后，过滤掉仅剩不可读残边（高 < 4 CSS px、残留行高 < 50%、被裁后宽 < 8 CSS px 等）的碎片。
 *   4. 取按阅读顺序第一个仍有可读片段的 rect。
 *   5. box = 该可见片段的 CSS 包围盒，point = box 中心（CSS 中心先算再统一乘一次 scale）。
 *   6. 所有候选行都不可见或只剩不可读残边时释放：{ box: null, point: null, visible: false }。
 */

const MIN_READABLE_CSS_PX = 4;
const MIN_CLIPPED_WIDTH_PX = 8;
const MIN_UNCLIPPED_SMALL_WIDTH_PX = 16;
const MIN_READABLE_HEIGHT_RATIO = 0.5;
const MIN_READABLE_WIDTH_RATIO = 0.2;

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
  if (width <= 0 || height <= 0) return null;
  return { x, y, width, height };
}

export function toRectArray(rects) {
  if (Array.isArray(rects)) return rects;
  if (!rects || typeof rects !== 'object') return null;

  if (typeof rects.length === 'number' && Number.isInteger(rects.length) && rects.length >= 0) {
    const list = new Array(rects.length);
    const hasItem = typeof rects.item === 'function';
    for (let i = 0; i < rects.length; i += 1) {
      list[i] = hasItem ? rects.item(i) : rects[i];
    }
    return list;
  }

  if (typeof rects[Symbol.iterator] === 'function') {
    return Array.from(rects);
  }
  return null;
}

function isReadableFragment(piece, source) {
  if (piece.width < MIN_READABLE_CSS_PX || piece.height < MIN_READABLE_CSS_PX) {
    return false;
  }
  if (piece.height / source.height < MIN_READABLE_HEIGHT_RATIO) {
    return false;
  }
  if (piece.width < source.width) {
    if (piece.width < MIN_CLIPPED_WIDTH_PX) {
      return false;
    }
    if (piece.width < MIN_UNCLIPPED_SMALL_WIDTH_PX && piece.width / source.width < MIN_READABLE_WIDTH_RATIO) {
      return false;
    }
  }
  return true;
}

function intersect(a, b) {
  const x1 = Math.max(a.x, b.x);
  const y1 = Math.max(a.y, b.y);
  const x2 = Math.min(a.x + a.width, b.x + b.width);
  const y2 = Math.min(a.y + a.height, b.y + b.height);
  if (x2 <= x1 || y2 <= y1) return null;
  return { x: x1, y: y1, width: x2 - x1, height: y2 - y1 };
}

function area(rect) {
  return rect.width * rect.height;
}

// 用 occluder 裁掉 rect 中与它重叠的部分，返回仍可见的矩形列表（最多 4 块）。
function subtract(rect, occluder) {
  const overlap = intersect(rect, occluder);
  if (!overlap) return [rect];

  const pieces = [];
  const rx1 = rect.x;
  const ry1 = rect.y;
  const rx2 = rect.x + rect.width;
  const ry2 = rect.y + rect.height;
  const ox1 = occluder.x;
  const oy1 = occluder.y;
  const ox2 = occluder.x + occluder.width;
  const oy2 = occluder.y + occluder.height;

  // 上方整条
  if (oy1 > ry1) {
    pieces.push({ x: rx1, y: ry1, width: rect.width, height: oy1 - ry1 });
  }
  // 下方整条
  if (oy2 < ry2) {
    pieces.push({ x: rx1, y: oy2, width: rect.width, height: ry2 - oy2 });
  }
  // 中间高度的左侧条
  if (ox1 > rx1) {
    const yTop = Math.max(ry1, oy1);
    const yBottom = Math.min(ry2, oy2);
    pieces.push({ x: rx1, y: yTop, width: ox1 - rx1, height: yBottom - yTop });
  }
  // 中间高度的右侧条
  if (ox2 < rx2) {
    const yTop = Math.max(ry1, oy1);
    const yBottom = Math.min(ry2, oy2);
    pieces.push({ x: ox2, y: yTop, width: rx2 - ox2, height: yBottom - yTop });
  }
  return pieces.filter((piece) => piece.width > 0 && piece.height > 0);
}

function toPhysical(box, viewport) {
  const { origin, scale } = viewport;
  const cssCenterX = box.x + box.width / 2;
  const cssCenterY = box.y + box.height / 2;
  return {
    box: {
      x: origin.x + box.x * scale,
      y: origin.y + box.y * scale,
      width: box.width * scale,
      height: box.height * scale,
    },
    point: {
      x: origin.x + cssCenterX * scale,
      y: origin.y + cssCenterY * scale,
    },
    visible: true,
  };
}

const HIDDEN = Object.freeze({ box: null, point: null, visible: false });

/**
 * @param {Array<object>} rects    目标行片段，CSS 客户区坐标，按阅读顺序排列
 * @param {object} viewport        { clip: Rect, origin: Point, scale, occluders?: Rect[] }
 * @returns {{box: object|null, point: object|null, visible: boolean}}
 */
export function project(rects, viewport) {
  if (!viewport || typeof viewport !== 'object') {
    throw new TypeError('viewport must be an object');
  }
  const { clip, origin, scale } = viewport;
  if (!origin || !isFiniteNumber(origin.x) || !isFiniteNumber(origin.y)) {
    throw new TypeError('viewport.origin must have finite x and y');
  }
  if (!isFiniteNumber(scale) || scale <= 0) {
    throw new TypeError('viewport.scale must be a positive finite number');
  }
  const clipRect = normalizeRect(clip);
  if (!clipRect) {
    // 非有限或退化的视口：没有任何东西可见
    return { box: null, point: null, visible: false };
  }
  const rectList = toRectArray(rects);
  if (!rectList) {
    return { box: null, point: null, visible: false };
  }

  const occluders = Array.isArray(viewport.occluders)
    ? viewport.occluders.map(normalizeRect).filter(Boolean)
    : [];

  for (const raw of rectList) {
    if (!raw || typeof raw !== 'object') continue;
    if (raw.visible === false || raw.occluded === true) continue;

    const rect = normalizeRect(raw);
    if (!rect) continue;

    const clipped = intersect(rect, clipRect);
    if (!clipped) continue;

    let pieces = [clipped];
    for (const occluder of occluders) {
      const next = [];
      for (const piece of pieces) {
        next.push(...subtract(piece, occluder));
      }
      pieces = next;
      if (pieces.length === 0) break;
    }

    const readable = pieces.filter((piece) => isReadableFragment(piece, rect));
    if (readable.length === 0) continue;

    // 同一行可能被切成多块：仅在可读片段中取面积最大的一块作为可见目标。
    // 面积相同则保留先出现的一块（左上优先），保证确定性。
    let best = readable[0];
    for (let i = 1; i < readable.length; i += 1) {
      if (area(readable[i]) > area(best)) best = readable[i];
    }

    return toPhysical(best, viewport);
  }

  return { box: null, point: null, visible: false };
}

export default project;
