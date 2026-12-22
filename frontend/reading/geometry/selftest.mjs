// RD04 自动自测：node --test frontend/reading/geometry/selftest.mjs
// 纯计算，不读写文件、不联网、无临时产物。
import test from 'node:test';
import assert from 'node:assert/strict';
import { project, toRectArray } from './index.mjs';

const EPS = 1e-9; // 远小于 1 物理像素

function expectTarget(rects, viewport, expected) {
  const result = project(rects, viewport);
  assert.equal(result.visible, expected.visible);
  if (!expected.visible) {
    assert.equal(result.box, null);
    assert.equal(result.point, null);
    return result;
  }
  for (const key of ['x', 'y', 'width', 'height']) {
    assert.ok(
      Math.abs(result.box[key] - expected.box[key]) <= EPS,
      `box.${key}: expected ${expected.box[key]}, got ${result.box[key]}`,
    );
  }
  for (const key of ['x', 'y']) {
    assert.ok(
      Math.abs(result.point[key] - expected.point[key]) <= EPS,
      `point.${key}: expected ${expected.point[key]}, got ${result.point[key]}`,
    );
  }
  return result;
}

// 真值表：见 README.md。物理坐标 = origin + CSS × scale，只乘一次。
const TRUTH_TABLE = [
  {
    name: '100% 缩放 · 正原点 · 单行完整可见',
    rects: [{ x: 40, y: 100, width: 200, height: 20 }],
    viewport: { clip: { x: 0, y: 0, width: 800, height: 600 }, origin: { x: 0, y: 0 }, scale: 1 },
    expected: {
      visible: true,
      box: { x: 40, y: 100, width: 200, height: 20 },
      point: { x: 140, y: 110 },
    },
  },
  {
    name: '125% 缩放 · 正原点',
    rects: [{ x: 40, y: 100, width: 200, height: 20 }],
    viewport: { clip: { x: 0, y: 0, width: 800, height: 600 }, origin: { x: 0, y: 0 }, scale: 1.25 },
    expected: {
      visible: true,
      box: { x: 50, y: 125, width: 250, height: 25 },
      point: { x: 175, y: 137.5 },
    },
  },
  {
    name: '150% 缩放 · 正原点',
    rects: [{ x: 40, y: 100, width: 200, height: 20 }],
    viewport: { clip: { x: 0, y: 0, width: 800, height: 600 }, origin: { x: 0, y: 0 }, scale: 1.5 },
    expected: {
      visible: true,
      box: { x: 60, y: 150, width: 300, height: 30 },
      point: { x: 210, y: 165 },
    },
  },
  {
    name: '150% 缩放 · 负屏幕原点（副屏在主屏左/上方）',
    rects: [{ x: 40, y: 100, width: 200, height: 20 }],
    viewport: {
      clip: { x: 0, y: 0, width: 800, height: 600 },
      origin: { x: -1920, y: -360 },
      scale: 1.5,
    },
    expected: {
      visible: true,
      box: { x: -1860, y: -210, width: 300, height: 30 },
      point: { x: -1710, y: -195 },
    },
  },
  {
    name: '125% 缩放 · 负原点 + 视口裁切上缘与左缘',
    rects: [{ x: -10, y: 20, width: 100, height: 40 }],
    viewport: {
      clip: { x: 0, y: 30, width: 500, height: 400 },
      origin: { x: -800, y: -100 },
      scale: 1.25,
    },
    expected: {
      visible: true,
      box: { x: -800, y: -62.5, width: 112.5, height: 37.5 },
      point: { x: -743.75, y: -43.75 },
    },
  },
  {
    name: '跨行：第一行滚出视口，选第二行可见片段',
    rects: [
      { x: 40, y: -30, width: 300, height: 24 }, // 完全在 clip 上方
      { x: 40, y: -4, width: 300, height: 24 }, // 上部被裁掉 4 CSS px，保留 y=0..20
      { x: 40, y: 32, width: 180, height: 24 },
    ],
    viewport: {
      clip: { x: 20, y: 0, width: 500, height: 400 },
      origin: { x: 100, y: 50 },
      scale: 1.25,
    },
    expected: {
      visible: true,
      box: { x: 150, y: 50, width: 375, height: 25 },
      point: { x: 337.5, y: 62.5 },
    },
  },
  {
    name: '跨行：多行都可见时取阅读顺序第一行',
    rects: [
      { x: 40, y: 100, width: 120, height: 20 },
      { x: 40, y: 124, width: 240, height: 20 },
    ],
    viewport: { clip: { x: 0, y: 0, width: 400, height: 300 }, origin: { x: 0, y: 0 }, scale: 1 },
    expected: {
      visible: true,
      box: { x: 40, y: 100, width: 120, height: 20 },
      point: { x: 100, y: 110 },
    },
  },
  {
    name: '遮挡：候选行被 occluders 部分遮挡，取剩余最大块',
    rects: [{ x: 40, y: 100, width: 200, height: 20 }],
    viewport: {
      clip: { x: 0, y: 0, width: 800, height: 600 },
      origin: { x: 10, y: 20 },
      scale: 1.5,
      occluders: [{ x: 40, y: 100, width: 50, height: 20 }],
    },
    expected: {
      visible: true,
      box: { x: 145, y: 170, width: 225, height: 30 },
      point: { x: 257.5, y: 185 },
    },
  },
  {
    name: '遮挡：第一行被完全遮住，跳过并指向下一行',
    rects: [
      { x: 40, y: 100, width: 200, height: 20 },
      { x: 40, y: 130, width: 200, height: 20 },
    ],
    viewport: {
      clip: { x: 0, y: 0, width: 800, height: 600 },
      origin: { x: 0, y: 0 },
      scale: 1,
      occluders: [{ x: 30, y: 90, width: 500, height: 40 }],
    },
    expected: {
      visible: true,
      box: { x: 40, y: 130, width: 200, height: 20 },
      point: { x: 140, y: 140 },
    },
  },
  {
    name: '遮挡：rect 标记 occluded/visible:false 时跳过',
    rects: [
      { x: 40, y: 100, width: 200, height: 20, occluded: true },
      { x: 40, y: 130, width: 200, height: 20, visible: false },
      { x: 40, y: 160, width: 200, height: 20 },
    ],
    viewport: { clip: { x: 0, y: 0, width: 800, height: 600 }, origin: { x: 0, y: 0 }, scale: 1 },
    expected: {
      visible: true,
      box: { x: 40, y: 160, width: 200, height: 20 },
      point: { x: 140, y: 170 },
    },
  },
  {
    name: '页面完全不可见：全部在视口外 → box/point 为 null',
    rects: [
      { x: 40, y: -100, width: 200, height: 20 },
      { x: 40, y: 650, width: 200, height: 20 },
      { x: 900, y: 100, width: 200, height: 20 },
    ],
    viewport: {
      clip: { x: 0, y: 0, width: 800, height: 600 },
      origin: { x: -1920, y: -360 },
      scale: 1.5,
    },
    expected: { visible: false },
  },
  {
    name: '页面完全不可见：空数组 / 退化视口',
    rects: [],
    viewport: { clip: { x: 0, y: 0, width: 800, height: 600 }, origin: { x: 0, y: 0 }, scale: 1 },
    expected: { visible: false },
  },
  {
    name: '页面完全不可见：零面积 rect 与退化 clip',
    rects: [{ x: 40, y: 100, width: 0, height: 20 }],
    viewport: { clip: { x: 0, y: 0, width: 800, height: 600 }, origin: { x: 0, y: 0 }, scale: 1 },
    expected: { visible: false },
  },
  {
    name: '亚像素精度：小数输入不提前取整',
    rects: [{ x: 10.25, y: 20.5, width: 33.3333, height: 12.125 }],
    viewport: {
      clip: { x: 0, y: 0, width: 800, height: 600 },
      origin: { x: -0.5, y: 0.25 },
      scale: 1.25,
    },
    expected: {
      visible: true,
      box: {
        x: -0.5 + 10.25 * 1.25,
        y: 0.25 + 20.5 * 1.25,
        width: 33.3333 * 1.25,
        height: 12.125 * 1.25,
      },
      point: {
        x: -0.5 + (10.25 + 33.3333 / 2) * 1.25,
        y: 0.25 + (20.5 + 12.125 / 2) * 1.25,
      },
    },
  },
];

for (const row of TRUTH_TABLE) {
  test(row.name, () => {
    expectTarget(row.rects, row.viewport, row.expected);
  });
}

test('不重复乘 DPI：scale 只作用于一次，box 宽度随 scale 线性变化', () => {
  const rects = [{ x: 0, y: 0, width: 100, height: 10 }];
  const base = project(rects, {
    clip: { x: 0, y: 0, width: 1000, height: 1000 },
    origin: { x: 0, y: 0 },
    scale: 1,
  });
  const at150 = project(rects, {
    clip: { x: 0, y: 0, width: 1000, height: 1000 },
    origin: { x: 0, y: 0 },
    scale: 1.5,
  });
  assert.equal(base.box.width, 100);
  assert.equal(at150.box.width, 150);
  assert.equal(at150.point.x, 75);
});

test('无副作用：不修改输入对象，结果不共享输入引用', () => {
  const rects = [{ x: 10, y: 20, width: 100, height: 10, visible: true }];
  const viewport = {
    clip: { x: 0, y: 0, width: 100, height: 100 },
    origin: { x: -5, y: -5 },
    scale: 1.25,
    occluders: [{ x: 0, y: 0, width: 1, height: 1 }],
  };
  const snapshot = JSON.stringify({ rects, viewport });
  const result = project(rects, viewport);
  assert.equal(JSON.stringify({ rects, viewport }), snapshot);
  assert.notEqual(result.box, rects[0]);
  result.box.x = 9999;
  assert.equal(rects[0].x, 10);
});

test('不可见结果 box/point 为空，再次调用仍确定', () => {
  const a = project([{ x: 500, y: 500, width: 10, height: 10 }], {
    clip: { x: 0, y: 0, width: 100, height: 100 },
    origin: { x: -10, y: -10 },
    scale: 1.5,
  });
  const b = project([{ x: 500, y: 500, width: 10, height: 10 }], {
    clip: { x: 0, y: 0, width: 100, height: 100 },
    origin: { x: -10, y: -10 },
    scale: 1.5,
  });
  assert.deepEqual(a, { box: null, point: null, visible: false });
  assert.deepEqual(a, b);
});

test('非法输入容错：非有限 rect 跳过，非法 viewport 抛 TypeError', () => {
  const result = project(
    [
      null,
      { x: NaN, y: 0, width: 10, height: 10 },
      { x: 0, y: 0, width: -5, height: 10 },
      { x: 10, y: 10, width: 10, height: 10 },
    ],
    { clip: { x: 0, y: 0, width: 100, height: 100 }, origin: { x: 0, y: 0 }, scale: 1 },
  );
  assert.equal(result.visible, true);
  assert.deepEqual(result.box, { x: 10, y: 10, width: 10, height: 10 });

  assert.throws(() => project([], null), TypeError);
  assert.throws(() => project([], { clip: { x: 0, y: 0, width: 1, height: 1 }, origin: { x: 0, y: 0 }, scale: 0 }), TypeError);
  assert.throws(() => project([], { clip: { x: 0, y: 0, width: 1, height: 1 }, origin: { x: NaN, y: 0 }, scale: 1 }), TypeError);
});

test('偏差结果：真值表所有可见用例最大误差 < 1 物理像素', () => {
  let maxError = 0;
  for (const row of TRUTH_TABLE) {
    const result = project(row.rects, row.viewport);
    if (!row.expected.visible) {
      assert.equal(result.visible, false);
      continue;
    }
    for (const key of ['x', 'y', 'width', 'height']) {
      maxError = Math.max(maxError, Math.abs(result.box[key] - row.expected.box[key]));
    }
    for (const key of ['x', 'y']) {
      maxError = Math.max(maxError, Math.abs(result.point[key] - row.expected.point[key]));
    }
  }
  console.log(`max abs deviation = ${maxError} physical px`);
  assert.ok(maxError < 1);
});

test('返工回归：首行仅剩 0.297 CSS px 残片而次行完整时，三档缩放与负原点均跳过残片指向次行', () => {
  // 对照 reading-01-review.html：首行在视口顶端仅余 0.297 CSS px（中心 y=0.1485），次行从 y=9.516 完整可读。
  const rects = [
    { x: 48, y: -17.703, width: 280, height: 18 },
    { x: 48, y: 9.516, width: 280, height: 18 },
    { x: 48, y: 36.735, width: 190, height: 18 },
  ];
  const clip = { x: 0, y: 0, width: 640, height: 630 };
  const origin = { x: -1920, y: -360 };

  for (const scale of [1, 1.25, 1.5]) {
    const res = project(rects, { clip, origin, scale });
    assert.equal(res.visible, true);
    assert.ok(Math.abs(res.box.x - (-1920 + 48 * scale)) <= EPS);
    assert.ok(Math.abs(res.box.y - (-360 + 9.516 * scale)) <= EPS);
    assert.ok(Math.abs(res.box.width - 280 * scale) <= EPS);
    assert.ok(Math.abs(res.box.height - 18 * scale) <= EPS);
    assert.ok(Math.abs(res.point.y - (-360 + (9.516 + 9) * scale)) <= EPS);
  }
});

test('返工回归：全部候选行都只剩不可读残边（顶/底/横向残片）时释放指向', () => {
  const origin = { x: -1920, y: -360 };
  const clip = { x: 0, y: 0, width: 640, height: 630 };

  // 首行顶部只剩 0.297 CSS px，末行底部只剩 3.2 CSS px（均 < 50% 且 < 4px 不可读）
  for (const scale of [1, 1.25, 1.5]) {
    const res = project(
      [
        { x: 48, y: -17.703, width: 280, height: 18 },
        { x: 48, y: 626.8, width: 280, height: 18 },
      ],
      { clip, origin, scale },
    );
    assert.deepEqual(res, { box: null, point: null, visible: false });
  }

  // 半高以下残边（7px / 20px = 35% < 50%）同样视为残边不指向
  const partialSliver = project(
    [{ x: 48, y: -13, width: 200, height: 20 }],
    { clip, origin, scale: 1.25 },
  );
  assert.deepEqual(partialSliver, { box: null, point: null, visible: false });
});

test('返工回归：遮挡留下残边或切出碎片时优先可读片段，全遮成残边则释放', () => {
  const clip = { x: 0, y: 0, width: 800, height: 600 };
  const origin = { x: -1920, y: -360 };

  // 场景 A：第一行被遮挡物只留 3 CSS px 窄边（48..51），跳过并指向第二行
  const resA = project(
    [
      { x: 48, y: 100, width: 200, height: 20 },
      { x: 48, y: 128, width: 200, height: 20 },
    ],
    {
      clip,
      origin,
      scale: 1.25,
      occluders: [{ x: 51, y: 95, width: 300, height: 30 }],
    },
  );
  assert.equal(resA.visible, true);
  assert.ok(Math.abs(resA.box.y - (-360 + 128 * 1.25)) <= EPS);

  // 场景 B：同一行被横向遮挡条切成面积更大但不可读的 200x3 上条（面积 600）与可读的 200x10 下条（不，200x10 vs 200x3：构造垂直遮挡：上残条 200x3 面积600，下侧块 30x12 面积360可读）
  const resB = project(
    [{ x: 100, y: 100, width: 200, height: 20 }],
    {
      clip,
      origin: { x: 0, y: 0 },
      scale: 1.5,
      occluders: [
        { x: 100, y: 103, width: 170, height: 17 },
      ],
    },
  );
  assert.equal(resB.visible, true);
  // 上条 200x3 面积=600 不可读（height=3 < 4），应选面积更小但可读的右侧 30x17 块（面积=510）
  assert.ok(Math.abs(resB.box.x - 270 * 1.5) <= EPS);
  assert.ok(Math.abs(resB.box.y - 103 * 1.5) <= EPS);
  assert.ok(Math.abs(resB.box.width - 30 * 1.5) <= EPS);
  assert.ok(Math.abs(resB.box.height - 17 * 1.5) <= EPS);

  // 场景 C：所有行被遮挡后都只剩不可读细条 → 释放指向
  const resC = project(
    [{ x: 48, y: 100, width: 200, height: 20 }],
    {
      clip,
      origin,
      scale: 1.5,
      occluders: [{ x: 48, y: 100, width: 196, height: 20 }],
    },
  );
  assert.deepEqual(resC, { box: null, point: null, visible: false });
});

test('兼容原生 DOMRectList 与数组转换（含负原点与三档缩放）', () => {
  // 模拟浏览器 range.getClientRects() 返回的非 Array 类数组 DOMRectList + 带 getter 的只读 DOMRect
  function makeDomRect(x, y, width, height) {
    return {
      get x() { return x; },
      get y() { return y; },
      get width() { return width; },
      get height() { return height; },
      get left() { return x; },
      get top() { return y; },
      get right() { return x + width; },
      get bottom() { return y + height; },
    };
  }
  const domRectList = {
    0: makeDomRect(48, -17.703, 280, 18),
    1: makeDomRect(48, 9.516, 280, 18),
    length: 2,
    item(i) { return this[i] ?? null; },
    [Symbol.iterator]() {
      let idx = 0;
      return {
        next: () => (idx < this.length ? { value: this[idx++], done: false } : { done: true }),
      };
    },
  };
  assert.equal(Array.isArray(domRectList), false);
  assert.equal(toRectArray(domRectList).length, 2);

  const res = project(domRectList, {
    clip: { x: 0, y: 0, width: 640, height: 630 },
    origin: { x: -1920, y: -360 },
    scale: 1.5,
  });
  assert.equal(res.visible, true);
  assert.ok(Math.abs(res.box.x - (-1920 + 48 * 1.5)) <= EPS);
  assert.ok(Math.abs(res.box.y - (-360 + 9.516 * 1.5)) <= EPS);
  assert.ok(Math.abs(res.point.y - (-360 + (9.516 + 9) * 1.5)) <= EPS);

  // 非矩形列表输入（如 null/字符串）依然安全释放
  assert.deepEqual(project(null, { clip: { x: 0, y: 0, width: 100, height: 100 }, origin: { x: 0, y: 0 }, scale: 1 }), {
    box: null,
    point: null,
    visible: false,
  });
  assert.deepEqual(project('not-rects', { clip: { x: 0, y: 0, width: 100, height: 100 }, origin: { x: 0, y: 0 }, scale: 1 }), {
    box: null,
    point: null,
    visible: false,
  });
});
