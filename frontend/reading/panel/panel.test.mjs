import test from 'node:test';
import assert from 'node:assert/strict';
import {
  mountPanel,
  physicalTargetToCss,
  computePanelPlacement,
  rectsOverlap,
} from './index.mjs';

function createMockDom() {
  const styles = new Map();
  let nextId = 1;

  function makeElement(tagName) {
    const el = {
      id: nextId++,
      tagName: tagName.toUpperCase(),
      className: '',
      children: [],
      parentNode: null,
      ownerDocument: null,
      attributes: new Map(),
      listeners: new Map(),
      style: {},
      hidden: false,
      disabled: false,
      type: '',
      _textContent: '',
      clientWidth: 960,
      clientHeight: 720,
      get textContent() {
        if (this.children.length === 0) return this._textContent;
        return this._textContent + this.children.map((c) => c.textContent).join('');
      },
      set textContent(val) {
        this._textContent = String(val ?? '');
        this.children = [];
      },
      setAttribute(name, val) {
        this.attributes.set(name, String(val));
      },
      getAttribute(name) {
        return this.attributes.has(name) ? this.attributes.get(name) : null;
      },
      removeAttribute(name) {
        this.attributes.delete(name);
      },
      appendChild(child) {
        child.parentNode = el;
        child.ownerDocument = doc;
        el.children.push(child);
        return child;
      },
      removeChild(child) {
        const idx = el.children.indexOf(child);
        if (idx >= 0) {
          el.children.splice(idx, 1);
          child.parentNode = null;
        }
      },
      remove() {
        if (el.parentNode) el.parentNode.removeChild(el);
      },
      addEventListener(type, fn) {
        if (!el.listeners.has(type)) el.listeners.set(type, new Set());
        el.listeners.get(type).add(fn);
      },
      removeEventListener(type, fn) {
        el.listeners.get(type)?.delete(fn);
      },
      dispatchEvent(evt) {
        const event = {
          type: evt.type,
          key: evt.key,
          defaultPrevented: false,
          preventDefault() {
            this.defaultPrevented = true;
          },
          target: el,
        };
        if (evt.type === 'click' && el.disabled) return;
        for (const fn of el.listeners.get(evt.type) || []) {
          fn(event);
        }
      },
      click() {
        el.dispatchEvent({ type: 'click' });
      },
      focus() {
        doc.activeElement = el;
      },
      getBoundingClientRect() {
        return el._rect || { x: 0, y: 0, left: 0, top: 0, width: 0, height: 0 };
      },
      querySelector(sel) {
        const match = /^([a-z]+)\[([^\]]+)\]$/.exec(sel);
        if (!match) return null;
        const [, tag, attr] = match;
        const queue = [doc.head, doc.body];
        while (queue.length > 0) {
          const cur = queue.shift();
          if (!cur) continue;
          if (cur.tagName === tag.toUpperCase() && cur.attributes.has(attr)) {
            return cur;
          }
          queue.push(...cur.children);
        }
        return null;
      },
    };
    el.ownerDocument = doc;
    return el;
  }

  const doc = {
    activeElement: null,
    head: null,
    body: null,
    createElement(tag) {
      return makeElement(tag);
    },
    querySelector(sel) {
      return doc.head.querySelector(sel);
    },
    styles,
  };
  doc.head = makeElement('head');
  doc.body = makeElement('body');
  const root = makeElement('div');
  root._rect = { x: 0, y: 0, left: 0, top: 0, width: 960, height: 720 };
  doc.body.appendChild(root);
  return { doc, root };
}

function findByAttr(root, attr, value) {
  const queue = [root];
  while (queue.length > 0) {
    const cur = queue.shift();
    if (cur.getAttribute?.(attr) === value) return cur;
    if (cur.children) queue.push(...cur.children);
  }
  return null;
}

function findByClass(root, cls) {
  const queue = [root];
  while (queue.length > 0) {
    const cur = queue.shift();
    if (cur.className === cls) return cur;
    if (cur.children) queue.push(...cur.children);
  }
  return null;
}

test('physicalTargetToCss 按负原点与 1x/1.25x/1.5x 缩放精确一次换算回 CSS', () => {
  const origin = { x: -1920, y: -360 };
  const clip = { x: 0, y: 0, width: 900, height: 700 };

  for (const scale of [1, 1.25, 1.5]) {
    const cssIn = { x: 120.5, y: 88.25, width: 280.5, height: 22.5 };
    const physicalTarget = {
      visible: true,
      box: {
        x: origin.x + cssIn.x * scale,
        y: origin.y + cssIn.y * scale,
        width: cssIn.width * scale,
        height: cssIn.height * scale,
      },
      point: {
        x: origin.x + (cssIn.x + cssIn.width / 2) * scale,
        y: origin.y + (cssIn.y + cssIn.height / 2) * scale,
      },
    };

    const out = physicalTargetToCss(physicalTarget, { clip, origin, scale });
    assert.ok(out);
    assert.ok(Math.abs(out.box.x - cssIn.x) < 1e-6);
    assert.ok(Math.abs(out.box.y - cssIn.y) < 1e-6);
    assert.ok(Math.abs(out.box.width - cssIn.width) < 1e-6);
    assert.ok(Math.abs(out.box.height - cssIn.height) < 1e-6);
    assert.ok(Math.abs(out.point.x - (cssIn.x + cssIn.width / 2)) < 1e-6);
    assert.ok(Math.abs(out.point.y - (cssIn.y + cssIn.height / 2)) < 1e-6);
  }

  assert.equal(physicalTargetToCss({ visible: false, box: { x: 0, y: 0, width: 10, height: 10 } }, { clip, origin, scale: 1.25 }), null);
  assert.equal(physicalTargetToCss(null, { clip, origin, scale: 1 }), null);
});

test('computePanelPlacement 在宽屏/窄窗/贴边/空间不足退侧栏下均不遮挡原文目标', () => {
  // 宽屏优先右侧栏位
  const wideTarget = { x: 80, y: 120, width: 420, height: 24 };
  const widePlace = computePanelPlacement({ x: 0, y: 0, width: 1120, height: 760 }, wideTarget);
  assert.equal(widePlace.placement, 'right');
  assert.equal(widePlace.occludesTarget, false);
  assert.equal(rectsOverlap(widePlace, wideTarget), false);

  // 目标靠右时改左侧
  const rightEdgeTarget = { x: 640, y: 140, width: 420, height: 24 };
  const leftPlace = computePanelPlacement({ x: 0, y: 0, width: 1120, height: 760 }, rightEdgeTarget);
  assert.equal(leftPlace.placement, 'left');
  assert.equal(leftPlace.occludesTarget, false);
  assert.equal(rectsOverlap(leftPlace, rightEdgeTarget), false);

  // 窄窗 420px：放到目标下方且不重叠
  const narrowTarget = { x: 24, y: 110, width: 372, height: 42 };
  const narrowBelow = computePanelPlacement({ x: 0, y: 0, width: 420, height: 740 }, narrowTarget);
  assert.equal(narrowBelow.placement, 'below');
  assert.equal(narrowBelow.occludesTarget, false);
  assert.equal(rectsOverlap(narrowBelow, narrowTarget), false);

  // 窄窗目标靠近底边：改放目标上方且不重叠
  const narrowBottomTarget = { x: 24, y: 630, width: 372, height: 42 };
  const narrowAbove = computePanelPlacement({ x: 0, y: 0, width: 420, height: 740 }, narrowBottomTarget);
  assert.equal(narrowAbove.placement, 'above');
  assert.equal(narrowAbove.occludesTarget, false);
  assert.equal(rectsOverlap(narrowAbove, narrowBottomTarget), false);

  // 空间不足退到侧栏（占满上下但留出窄侧边条带）
  const tallWideTarget = { x: 20, y: 20, width: 620, height: 640 };
  const sidebarPlace = computePanelPlacement({ x: 0, y: 0, width: 840, height: 680 }, tallWideTarget);
  assert.equal(sidebarPlace.placement, 'sidebar');
  assert.equal(sidebarPlace.docked, true);
  assert.equal(sidebarPlace.occludesTarget, false);
  assert.equal(rectsOverlap(sidebarPlace, tallWideTarget), false);
});

test('mountPanel 兼容第二/第三参数 getViewport、亮暗主题、长句、无目标与纯文本防注入', () => {
  const { root } = createMockDom();
  const origin = { x: -1920, y: -360 };
  const scale = 1.5;
  let currentViewport = {
    clip: { x: 0, y: 0, width: 1080, height: 720 },
    origin,
    scale,
  };

  // 第二参数对象内传入 getViewport（与 RD05 同风格）
  const calls = [];
  const panel = mountPanel(root, {
    getViewport: () => currentViewport,
    onStop: () => calls.push('stop'),
    onResume: () => calls.push('resume'),
    onClose: () => calls.push('close'),
  });

  const xssPayload = '<script>alert(1)</script><img src=x onerror="boom()">长句验证'.repeat(12);
  const targetPhys = {
    visible: true,
    box: {
      x: origin.x + 80 * scale,
      y: origin.y + 120 * scale,
      width: 400 * scale,
      height: 24 * scale,
    },
    point: {
      x: origin.x + 280 * scale,
      y: origin.y + 132 * scale,
    },
  };

  const r1 = panel.update({
    target: targetPhys,
    explain: {
      requestId: 'req-1',
      docId: 'doc-1',
      revision: '1',
      answer: xssPayload,
      citations: [{ start: 10, end: 25, quote: '<b>原文依据标签应原样显示</b>' }],
    },
    state: { status: 'ready', theme: 'dark' },
  });

  assert.equal(r1.visible, true);
  assert.equal(r1.theme, 'dark');
  assert.equal(r1.occludesTarget, false);

  const panelEl = findByClass(root, 'fx-reading-panel');
  const answerEl = findByClass(panelEl, 'fx-rp-answer');
  const quoteEl = findByClass(panelEl, 'fx-rp-quote');
  assert.equal(panelEl.getAttribute('data-theme'), 'dark');
  assert.equal(answerEl.textContent, xssPayload);
  assert.equal(answerEl.children.length, 0);
  assert.equal(quoteEl.textContent, '依据：<b>原文依据标签应原样显示</b>');

  // 无目标 + 亮色窄窗
  currentViewport = {
    clip: { x: 0, y: 0, width: 420, height: 700 },
    origin,
    scale: 1.25,
  };
  const rNoTarget = panel.update({
    target: { visible: false, box: null, point: null },
    explain: {
      requestId: 'req-1',
      docId: 'doc-1',
      revision: '1',
      answer: '无目标状态下保留有效讲解',
      citations: [],
    },
    state: { status: 'paused', theme: 'light', pauseReason: 'out-of-view' },
  });
  assert.equal(rNoTarget.visible, true);
  assert.equal(rNoTarget.placement, 'sidebar');
  assert.equal(findByClass(panelEl, 'fx-rp-badge').textContent, '目标已滚出视口（已暂停指向）');

  // 第三参数兼容形式
  const { root: root2 } = createMockDom();
  const panel3rd = mountPanel(
    root2,
    { onStop: () => {}, onResume: () => {}, onClose: () => {} },
    () => ({ clip: { x: 0, y: 0, width: 960, height: 720 }, origin, scale: 1.25 }),
  );
  const r3 = panel3rd.update({
    target: targetPhys,
    explain: null,
    state: 'waiting',
  });
  assert.equal(r3.visible, true);
  assert.equal(r3.status, 'waiting');

  panel.dispose();
  panel.dispose(); // 重复 dispose 安全
  panel3rd.dispose();
  assert.equal(calls.length, 0);
});

test('等待可打断 + 键盘路径：Escape / 停讲 -> 焦点迁至继续 -> 继续 / 关闭', () => {
  const { doc, root } = createMockDom();
  const calls = [];
  const panel = mountPanel(root, {
    onStop: () => calls.push('stop'),
    onResume: () => calls.push('resume'),
    onClose: () => calls.push('close'),
  });

  // 1. waiting 状态停讲按钮可用，Escape 直接打断
  panel.update({
    target: { visible: true, box: { x: 60, y: 100, width: 320, height: 22 }, point: null },
    explain: null,
    state: 'waiting',
  });
  const panelEl = findByClass(root, 'fx-reading-panel');
  const stopBtn = findByAttr(panelEl, 'data-action', 'stop');
  const resumeBtn = findByAttr(panelEl, 'data-action', 'resume');
  const closeBtn = findByAttr(panelEl, 'data-action', 'close');

  assert.equal(stopBtn.disabled, false);
  assert.equal(resumeBtn.disabled, true);
  panelEl.dispatchEvent({ type: 'keydown', key: 'Escape' });
  assert.deepEqual(calls, ['stop']);

  // 2. 焦点在“停讲”时点击停讲 -> 宿主切到 paused -> 焦点自动迁到“继续”
  panel.update({
    target: { visible: true, box: { x: 60, y: 100, width: 320, height: 22 }, point: null },
    explain: { requestId: 'r1', docId: 'd1', revision: '1', answer: '讲解中', citations: [] },
    state: 'ready',
  });
  stopBtn.focus();
  assert.equal(doc.activeElement, stopBtn);
  stopBtn.click();
  assert.deepEqual(calls, ['stop', 'stop']);

  panel.update({
    target: { visible: true, box: { x: 60, y: 100, width: 320, height: 22 }, point: null },
    explain: { requestId: 'r1', docId: 'd1', revision: '1', answer: '讲解中', citations: [] },
    state: 'paused',
  });
  assert.equal(stopBtn.disabled, true);
  assert.equal(resumeBtn.disabled, false);
  assert.equal(doc.activeElement, resumeBtn);

  // 3. 在“继续”上点击触发 onResume；paused 态下按 Escape 触发 onClose
  resumeBtn.click();
  panelEl.dispatchEvent({ type: 'keydown', key: 'Escape' });
  closeBtn.click();
  assert.deepEqual(calls, ['stop', 'stop', 'resume', 'close', 'close']);

  panel.dispose();
});

test('#974 回归 ① · 多行 selectionRects 联合避让与缺失/放不下如实提示', () => {
  const { root } = createMockDom();
  const origin = { x: -1920, y: -360 };
  let vp = { clip: { x: 0, y: 0, width: 390, height: 530 }, origin, scale: 1.5 };

  const panel = mountPanel(root, {
    getViewport: () => vp,
    onStop: () => {},
    onResume: () => {},
    onClose: () => {},
  });

  // RD04.project 只返回首行 (y=212)，另有第 2/3 行在 y=228, 244（高度 16）
  const firstLineCss = { x: 24, y: 212, width: 330, height: 16 };
  const targetFirstLine = {
    visible: true,
    box: {
      x: origin.x + firstLineCss.x * vp.scale,
      y: origin.y + firstLineCss.y * vp.scale,
      width: firstLineCss.width * vp.scale,
      height: firstLineCss.height * vp.scale,
    },
    point: {
      x: origin.x + (firstLineCss.x + 165) * vp.scale,
      y: origin.y + (firstLineCss.y + 8) * vp.scale,
    },
  };
  const selectionRects = [
    { x: 24, y: 212, width: 330, height: 16 },
    { x: 24, y: 228, width: 330, height: 16 },
    { x: 24, y: 244, width: 210, height: 16 },
  ];
  const explain = {
    requestId: 'r-ml-1',
    docId: 'rd01',
    revision: '1',
    answer: '多行避让测试正文。',
    citations: [{ start: 0, end: 9, quote: '交接班时……' }],
  };

  // 1) 390x530 scale=1.5 传入 selectionRects -> 面板须放到 y >= 260 + 12 = 272，零覆盖三行
  const r390 = panel.update({ target: targetFirstLine, explain, state: 'ready', selectionRects });
  assert.equal(r390.occludesTarget, false);
  assert.equal(r390.avoidanceStatus, 'clear');
  for (const line of selectionRects) {
    assert.equal(rectsOverlap(r390.panelRect, line), false);
  }
  assert.ok(r390.panelRect.y >= 272);
  const noteEl = findByClass(root, 'fx-rp-target-note');
  assert.equal(noteEl.textContent, '已避开选区原文');

  // 2) 480x600 scale=1.25 传入 selectionRects -> 同样不覆盖三行
  vp = { clip: { x: 0, y: 0, width: 480, height: 600 }, origin, scale: 1.25 };
  const target480 = {
    visible: true,
    box: {
      x: origin.x + firstLineCss.x * vp.scale,
      y: origin.y + firstLineCss.y * vp.scale,
      width: firstLineCss.width * vp.scale,
      height: firstLineCss.height * vp.scale,
    },
    point: null,
  };
  const r480 = panel.update({ target: target480, explain, state: 'ready', selectionRects });
  assert.equal(r480.occludesTarget, false);
  assert.equal(r480.avoidanceStatus, 'clear');
  for (const line of selectionRects) {
    assert.equal(rectsOverlap(r480.panelRect, line), false);
  }

  // 3) 缺失 selectionRects（只传首行 target）-> 如实显示“仅避开首行（未传选区行框）”
  const rMissing = panel.update({ target: target480, explain, state: 'ready' });
  assert.equal(rMissing.avoidanceStatus, 'target-only');
  assert.equal(noteEl.textContent, '仅避开首行（未传选区行框）');

  // 4) 整个视口几乎被选区占满（放不下）-> 如实标记 occludesTarget=true 与“空间不足 · 可能遮挡原文”
  const fullSelection = [{ x: 16, y: 16, width: 448, height: 560 }];
  const rConstrained = panel.update({
    target: target480,
    explain,
    state: 'ready',
    selectionRects: fullSelection,
  });
  assert.equal(rConstrained.occludesTarget, true);
  assert.equal(rConstrained.avoidanceStatus, 'constrained');
  assert.equal(noteEl.textContent, '空间不足 · 可能遮挡原文');

  panel.dispose();
});

test('#974 回归 ② · state=closed 带旧 target/explain 时优先隐藏清空并停止吃 Esc', () => {
  const { root } = createMockDom();
  const calls = [];
  const panel = mountPanel(root, {
    onStop: () => calls.push('stop'),
    onResume: () => calls.push('resume'),
    onClose: () => calls.push('close'),
  });

  const staleTarget = { visible: true, box: { x: 40, y: 100, width: 240, height: 18 }, point: null };
  const staleExplain = {
    requestId: 'r-close-1',
    docId: 'rd01',
    revision: '1',
    answer: '旧讲解正文应当在 closed 后被清空',
    citations: [{ start: 0, end: 8, quote: '旧引文依据' }],
  };

  panel.update({ target: staleTarget, explain: staleExplain, state: 'ready' });
  const panelEl = findByClass(root, 'fx-reading-panel');
  const quoteEl = findByClass(panelEl, 'fx-rp-quote');
  const answerEl = findByClass(panelEl, 'fx-rp-answer');
  assert.equal(panelEl.hidden, false);
  assert.equal(quoteEl.textContent, '依据：旧引文依据');
  const bodyEl = findByClass(panelEl, 'fx-rp-body');
  assert.equal(bodyEl.children[0], answerEl);
  assert.equal(bodyEl.children[1], quoteEl);
  bodyEl.scrollTop = 45;
  panel.update({ target: staleTarget, explain: staleExplain, state: 'ready' });
  assert.equal(bodyEl.scrollTop, 45);
  panel.update({ target: staleTarget, explain: { ...staleExplain, requestId: 'new' }, state: 'ready' });
  assert.equal(bodyEl.scrollTop, 0);

  // closed 且同时带着上次的 target / explain
  const closeRes = panel.update({ state: 'closed', target: staleTarget, explain: staleExplain });
  assert.equal(closeRes.visible, false);
  assert.equal(closeRes.status, 'closed');
  assert.equal(panelEl.hidden, true);
  assert.equal(panelEl.getAttribute('aria-hidden'), 'true');
  assert.equal(quoteEl.textContent, '');
  assert.equal(quoteEl.hidden, true);
  assert.equal(answerEl.textContent, '');

  // 关闭后不得继续吞掉 Esc
  panelEl.dispatchEvent({ type: 'keydown', key: 'Escape' });
  root.dispatchEvent({ type: 'keydown', key: 'Escape' });
  assert.deepEqual(calls, []);

  // 重新显示后再用清空输入关闭也应彻底清干净
  panel.update({ target: staleTarget, explain: staleExplain, state: 'ready' });
  const clearClose = panel.update({ state: 'idle', target: null, explain: null });
  assert.equal(clearClose.visible, false);
  assert.equal(panelEl.hidden, true);
  assert.equal(quoteEl.textContent, '');
  assert.equal(answerEl.textContent, '');
  panelEl.dispatchEvent({ type: 'keydown', key: 'Escape' });
  assert.deepEqual(calls, []);

  panel.dispose();
});
