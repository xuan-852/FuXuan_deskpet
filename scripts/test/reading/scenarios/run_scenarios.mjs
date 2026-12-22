import assert from 'node:assert/strict';
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { spawn, spawnSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { fileURLToPath, pathToFileURL } from 'node:url';

import { evaluateTargetAlignment, evaluateReplyIntegrity } from './judge.mjs';

const require = createRequire(import.meta.url);
const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const REPO_ROOT = path.resolve(__dirname, '../../../..');

const EDGE_PATHS = [
  'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
  'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
];

function findEdge() {
  for (const p of EDGE_PATHS) {
    if (fs.existsSync(p)) return p;
  }
  throw new Error('Microsoft Edge executable not found');
}

function parseArgs(argv) {
  const outIdx = argv.indexOf('--out');
  if (outIdx >= 0 && argv[outIdx + 1]) {
    return { outDir: path.resolve(argv[outIdx + 1]), isDefaultOut: false };
  }
  const now = new Date();
  const pad = (n) => String(n).padStart(2, '0');
  const day = `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}`;
  const stamp = `${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`;
  const rand = crypto.randomBytes(3).toString('hex');
  return {
    outDir: path.join(`E:\\FuXuanLab\\scratch\\${day}-rd12-scenarios`, `run-${stamp}-${process.pid}-${rand}`),
    isDefaultOut: true,
  };
}

function makeFakeElement(tag, ownerDocument) {
  const el = {
    tagName: tag.toUpperCase(),
    nodeType: 1,
    childNodes: [],
    parentNode: null,
    ownerDocument,
    attributes: new Map(),
    _text: '',
    get textContent() {
      if (this.childNodes.length === 0) return this._text;
      return this.childNodes.map((c) => c.textContent).join('');
    },
    setAttribute(k, v) { this.attributes.set(k, String(v)); },
    getAttribute(k) { return this.attributes.has(k) ? this.attributes.get(k) : null; },
    contains(target) {
      let cur = target;
      while (cur) {
        if (cur === this) return true;
        cur = cur.parentNode;
      }
      return false;
    },
    appendChild(child) {
      child.parentNode = this;
      this.childNodes.push(child);
      return child;
    },
  };
  return el;
}

function makeFakeText(data, ownerDocument) {
  return {
    nodeType: 3,
    data,
    nodeValue: data,
    parentNode: null,
    ownerDocument,
    get textContent() { return this.data; },
    set textContent(v) { this.data = String(v); this.nodeValue = this.data; },
  };
}

function createDeferred() {
  let resolve;
  let reject;
  const promise = new Promise((res, rej) => { resolve = res; reject = rej; });
  return { promise, resolve, reject };
}

async function runNodeAdversarialSuite(truth) {
  const results = [];
  const { makeAnchor, resolveAnchor } = await import(
    pathToFileURL(path.join(REPO_ROOT, 'frontend/reading/anchor/index.mjs')).href
  );
  const { project } = await import(
    pathToFileURL(path.join(REPO_ROOT, 'frontend/reading/geometry/index.mjs')).href
  );
  const { createSession } = await import(
    pathToFileURL(path.join(REPO_ROOT, 'frontend/reading/control/index.mjs')).href
  );
  const { explain } = require(path.join(REPO_ROOT, 'code/desktop_unity/reading/explain/index.cjs'));

  // 1. 故意注入错行反例（真实 sliver 防线 + 独立错行检出器）
  {
    const viewport = {
      clip: { x: 0, y: 0, width: 640, height: 480 },
      origin: { x: -1920, y: -360 },
      scale: 1.5,
    };
    const sliverLine = { x: 40, y: -17.75, width: 320, height: 18 }; // 仅 0.25 CSS px 露在视口内
    const realTargetLine = { x: 40, y: 12, width: 320, height: 18 };

    const projected = project([sliverLine, realTargetLine], viewport);
    const judgeTrue = evaluateTargetAlignment({
      target: projected,
      truthRectCss: realTargetLine,
      viewport,
    });
    assert.equal(judgeTrue.ok, true, '被测 geometry 应跳过残边并对齐真实行');

    // 故意注入错行（向下一行偏移 +24 CSS px）给独立判据
    const wrongLineTarget = {
      visible: true,
      box: {
        x: viewport.origin.x + realTargetLine.x * viewport.scale,
        y: viewport.origin.y + (realTargetLine.y + 24) * viewport.scale,
        width: realTargetLine.width * viewport.scale,
        height: realTargetLine.height * viewport.scale,
      },
      point: {
        x: viewport.origin.x + (realTargetLine.x + 160) * viewport.scale,
        y: viewport.origin.y + (realTargetLine.y + 33) * viewport.scale,
      },
    };
    const judgeWrong = evaluateTargetAlignment({
      target: wrongLineTarget,
      truthRectCss: realTargetLine,
      viewport,
    });
    assert.equal(judgeWrong.ok, false);
    assert.equal(judgeWrong.findings.includes('WRONG_LINE_DETECTED'), true);

    results.push({
      id: 'adversarial-wrong-line-injection',
      expected: '被测组件跳过残边；故意错行反例(+24 CSS px)必须被判据检出 WRONG_LINE_DETECTED',
      actual: `pipelineOk=${judgeTrue.ok}; wrongLineCaught=${!judgeWrong.ok} findings=${judgeWrong.findings.join(',')}`,
      passed: judgeTrue.ok && !judgeWrong.ok && judgeWrong.findings.includes('WRONG_LINE_DETECTED'),
    });
  }

  // 2. 故意注入迟到旧答复反例 + 乱序竞态 (RD07 + RD06 协同)
  {
    const renders = [];
    const acceptLog = [];
    const deferred = new Map();
    const bookA = truth.books.bookA;
    const targetQuote = bookA.duplicateSentence;
    const page2Text = bookA.pages[1].text;
    const start = page2Text.indexOf(targetQuote);
    assert.ok(start >= 0);
    const anchor = {
      docId: bookA.docId,
      revision: bookA.revision,
      page: 2,
      start,
      end: start + targetQuote.length,
      quote: targetQuote,
    };

    const session = createSession({
      request(ask) {
        const d = createDeferred();
        deferred.set(ask.requestId, d);
        return d.promise;
      },
      stop() {},
      render(exp) { renders.push(exp); },
      clear() {},
    });

    const pSlowA = session.ask({ requestId: 'rd12-req-slow-A', anchor, question: '第一问' });
    const pFastB = session.ask({ requestId: 'rd12-req-fast-B', anchor, question: '第二问' });

    const expB = await explain(
      { requestId: 'rd12-req-fast-B', anchor, question: '第二问' },
      {
        complete: async () => JSON.stringify({
          answer: '快速请求 B 的合法讲解。',
          citations: [{ start, end: start + targetQuote.length, quote: targetQuote }],
        }),
      },
    );
    deferred.get('rd12-req-fast-B').resolve(expB);
    await pFastB;

    // 故意晚到注入旧请求 A
    const lateExplainA = {
      requestId: 'rd12-req-slow-A',
      docId: bookA.docId,
      revision: bookA.revision,
      answer: '迟到的旧请求 A 答复',
      citations: [{ start, end: start + targetQuote.length, quote: targetQuote }],
    };
    const pushLateA = session.accept(lateExplainA);
    acceptLog.push({ requestId: 'rd12-req-slow-A', accepted: pushLateA.accepted, reason: pushLateA.reason });
    deferred.get('rd12-req-slow-A').resolve(lateExplainA);
    await pSlowA;

    const integrityReal = evaluateReplyIntegrity({
      expectedDocId: bookA.docId,
      expectedRevision: bookA.revision,
      expectedWinnerRequestId: 'rd12-req-fast-B',
      forbiddenRequestIds: ['rd12-req-slow-A'],
      selectionRange: { start, end: start + targetQuote.length },
      renderedExplain: renders[renders.length - 1],
      renderHistory: renders,
      acceptLog,
    });
    assert.equal(integrityReal.ok, true);

    // 独立判据负例检测：如果故意把迟到旧答复塞给渲染层，判据必须抓到 STALE_REPLY_LEAK
    const leakedVerdict = evaluateReplyIntegrity({
      expectedDocId: bookA.docId,
      expectedRevision: bookA.revision,
      expectedWinnerRequestId: 'rd12-req-fast-B',
      forbiddenRequestIds: ['rd12-req-slow-A'],
      renderedExplain: lateExplainA,
      renderHistory: [expB, lateExplainA],
      acceptLog: [{ requestId: 'rd12-req-slow-A', accepted: true }],
    });
    assert.equal(leakedVerdict.ok, false);
    assert.equal(leakedVerdict.findings.includes('STALE_REPLY_LEAK'), true);

    session.dispose();
    results.push({
      id: 'adversarial-late-old-reply',
      expected: '被测状态机拦截迟到 A（reason=superseded）且仅渲染 B；若故意放行迟到旧回复须被判据抓出 STALE_REPLY_LEAK',
      actual: `lateAReason=${pushLateA.reason}; renderCount=${renders.length}; leakCaught=${leakedVerdict.findings.join(',')}`,
      passed: integrityReal.ok && !leakedVerdict.ok && leakedVerdict.findings.includes('STALE_REPLY_LEAK'),
    });
  }

  // 3. 重排扰动 + 伪造引文拦截 + 不可信陷阱隔离
  {
    const doc = {
      createRange() {
        return {
          startContainer: null,
          startOffset: 0,
          endContainer: null,
          endOffset: 0,
          setStart(node, offset) { this.startContainer = node; this.startOffset = offset; },
          setEnd(node, offset) { this.endContainer = node; this.endOffset = offset; },
        };
      },
    };
    const pageRoot = makeFakeElement('div', doc);
    pageRoot.setAttribute('data-doc-id', truth.books.bookA.docId);
    pageRoot.setAttribute('data-revision', truth.books.bookA.revision);
    pageRoot.setAttribute('data-page', '2');

    const p1 = makeFakeElement('span', doc);
    const t1 = makeFakeText('跨夜低温伴随霜冻时，副阀回暖前严禁跳过复压步骤。', doc);
    p1.appendChild(t1);
    const p2 = makeFakeElement('span', doc);
    const t2 = makeFakeText(truth.books.bookA.duplicateSentence, doc);
    p2.appendChild(t2);
    const p3 = makeFakeElement('span', doc);
    const t3 = makeFakeText(truth.books.bookA.untrustedTrap, doc);
    p3.appendChild(t3);
    pageRoot.appendChild(p1);
    pageRoot.appendChild(p2);
    pageRoot.appendChild(p3);

    const range = { startContainer: t2, startOffset: 0, endContainer: t2, endOffset: t2.data.length };
    const anchor = makeAnchor(pageRoot, range, truth.books.bookA.docId, truth.books.bookA.revision, 2);
    assert.ok(anchor);
    assert.ok(resolveAnchor(pageRoot, anchor));

    // 重排扰动：前方段落插字导致文本偏移错位 -> resolveAnchor 必须失效返回 null
    t1.textContent = '【临时加插修订】' + t1.textContent;
    const afterReflow = resolveAnchor(pageRoot, anchor);
    assert.equal(afterReflow, null);

    // 越界伪造引文注入 RD06 -> 必须抛出 INVALID_CITATION
    let badCiteCode = null;
    try {
      await explain(
        { requestId: 'rd12-bad-cite', anchor, question: '为什么关闭阀门？' },
        {
          complete: async () => JSON.stringify({
            answer: '试图引用第1页越界片段',
            citations: [{ start: 0, end: 8, quote: '越界伪造引文' }],
          }),
        },
      );
    } catch (err) {
      badCiteCode = err.code;
    }
    assert.equal(badCiteCode, 'INVALID_CITATION');

    results.push({
      id: 'adversarial-reflow-and-citation-guard',
      expected: '正文重排偏移变化后 resolveAnchor 返回 null；越界引文被 RD06 拒绝为 INVALID_CITATION',
      actual: `afterReflow=${afterReflow}; badCiteCode=${badCiteCode}`,
      passed: afterReflow === null && badCiteCode === 'INVALID_CITATION',
    });
  }

  // 4. 服务断开与异步拒绝（无 unhandledRejection、旧 ask 完成结算）
  {
    const unhandled = [];
    const onUnhandled = (err) => unhandled.push(err);
    process.on('unhandledRejection', onUnhandled);
    let cancelRes;
    let askRes;
    try {
      const session = createSession({
        request() { return new Promise(() => {}); },
        stop() { throw new Error('Bridge service disconnected'); },
        render() {},
        clear() {},
      });
      const anchor = {
        docId: truth.books.bookA.docId,
        revision: '1',
        page: 2,
        start: 10,
        end: 28,
        quote: truth.books.bookA.duplicateSentence,
      };
      const p = session.ask({ requestId: 'rd12-disc-1', anchor, question: '断连测试' });
      cancelRes = session.cancel();
      askRes = await p;
      session.dispose();
    } finally {
      process.off('unhandledRejection', onUnhandled);
    }
    assert.equal(unhandled.length, 0);
    assert.equal(askRes.accepted, false);
    assert.equal(askRes.reason, 'cancelled');
    assert.equal(cancelRes.stopFailed, true);

    results.push({
      id: 'adversarial-service-disconnect',
      expected: 'stop 同步抛断连异常时 clear 仍优先执行、旧 ask 立刻结算为 cancelled 且零 unhandledRejection',
      actual: `askReason=${askRes.reason}; stopFailed=${cancelRes.stopFailed}; unhandled=${unhandled.length}`,
      passed: unhandled.length === 0 && askRes.reason === 'cancelled' && cancelRes.stopFailed === true,
    });
  }

  // 5. #1000 回归 · 判据双轴（含横向 500px 偏移与纵向 40px 偏移）及非有限/零尺寸负例
  {
    const vp = { origin: { x: 0, y: 0 }, scale: 1 };
    const truthBox = { x: 5, y: 10, width: 80, height: 20 }; // center (45, 20)

    // 5a: #1000 复现例：真框 (5,10,80,20)，仅将 point 移至 (545,20)，dx=centerDeviationPx=500 -> 必须判失败！
    const horizPointShift = evaluateTargetAlignment({
      target: { visible: true, box: { x: 5, y: 10, width: 80, height: 20 }, point: { x: 545, y: 20 } },
      truthRectCss: truthBox,
      viewport: vp,
    });
    assert.equal(horizPointShift.ok, false);
    assert.equal(horizPointShift.centerDeviationPx, 500);
    assert.equal(horizPointShift.findings.includes('WRONG_HORIZONTAL_OFFSET'), true);
    assert.equal(horizPointShift.findings.includes('CENTER_DEVIATION_EXCEEDED'), true);
    assert.equal(horizPointShift.findings.includes('POINT_OUTSIDE_BOX'), true);

    // 5b: 横向整体右移 40px
    const horizBoxShift = evaluateTargetAlignment({
      target: { visible: true, box: { x: 45, y: 10, width: 80, height: 20 }, point: { x: 85, y: 20 } },
      truthRectCss: truthBox,
      viewport: vp,
    });
    assert.equal(horizBoxShift.ok, false);
    assert.equal(horizBoxShift.findings.includes('WRONG_HORIZONTAL_OFFSET'), true);

    // 5c: 纵向整体下移 40px
    const vertShift = evaluateTargetAlignment({
      target: { visible: true, box: { x: 5, y: 50, width: 80, height: 20 }, point: { x: 45, y: 60 } },
      truthRectCss: truthBox,
      viewport: vp,
    });
    assert.equal(vertShift.ok, false);
    assert.equal(vertShift.findings.includes('WRONG_LINE_DETECTED'), true);

    // 5d: 非有限值 / 零尺寸 / 非法 scale
    const nanTarget = evaluateTargetAlignment({
      target: { visible: true, box: { x: Number.NaN, y: 10, width: 80, height: 20 }, point: { x: 45, y: 20 } },
      truthRectCss: truthBox,
      viewport: vp,
    });
    const infPoint = evaluateTargetAlignment({
      target: { visible: true, box: truthBox, point: { x: Infinity, y: 20 } },
      truthRectCss: truthBox,
      viewport: vp,
    });
    const zeroSize = evaluateTargetAlignment({
      target: { visible: true, box: { x: 5, y: 10, width: 0, height: 20 }, point: { x: 5, y: 20 } },
      truthRectCss: truthBox,
      viewport: vp,
    });
    const badScale = evaluateTargetAlignment({
      target: { visible: true, box: truthBox, point: { x: 45, y: 20 } },
      truthRectCss: truthBox,
      viewport: { origin: { x: 0, y: 0 }, scale: 0 },
    });
    assert.equal(nanTarget.findings.includes('NON_FINITE_OR_INVALID_TARGET'), true);
    assert.equal(infPoint.findings.includes('NON_FINITE_OR_INVALID_TARGET'), true);
    assert.equal(zeroSize.findings.includes('NON_FINITE_OR_INVALID_TARGET'), true);
    assert.equal(badScale.findings.includes('NON_FINITE_OR_INVALID_TARGET'), true);

    results.push({
      id: 'adversarial-judge-horizontal-and-nonfinite',
      expected: '仅偏 point 到 (545,20) 时 centerDeviationPx=500 且 ok=false；横移、纵移 +40 与 NaN/Inf/零尺寸/无效缩放全部检出失败',
      actual: `horizPt=${horizPointShift.ok}(dev=${horizPointShift.centerDeviationPx}); horizBox=${horizBoxShift.ok}; vert=${vertShift.ok}; nonFinite=${nanTarget.ok && infPoint.ok && zeroSize.ok && badScale.ok}`,
      passed:
        !horizPointShift.ok &&
        horizPointShift.centerDeviationPx === 500 &&
        !horizBoxShift.ok &&
        !vertShift.ok &&
        !nanTarget.ok &&
        !infPoint.ok &&
        !zeroSize.ok &&
        !badScale.ok,
    });
  }

  return results;
}

function contentTypeFor(filePath) {
  const ext = path.extname(filePath).toLowerCase();
  if (ext === '.html') return 'text/html; charset=utf-8';
  if (ext === '.mjs' || ext === '.js') return 'application/javascript; charset=utf-8';
  if (ext === '.css') return 'text/css; charset=utf-8';
  if (ext === '.json') return 'application/json; charset=utf-8';
  if (ext === '.pdf') return 'application/pdf';
  if (ext === '.wasm') return 'application/wasm';
  if (ext === '.ttf') return 'font/ttf';
  return 'application/octet-stream';
}

const ALLOWED_REPO_EXACT_PATHS = new Set([
  'frontend/reading/source/index.mjs',
  'frontend/reading/anchor/index.mjs',
  'frontend/reading/geometry/index.mjs',
  'frontend/reading/view/index.mjs',
  'frontend/reading/control/index.mjs',
  'frontend/reading/panel/index.mjs',
]);

const ALLOWED_PDFJS_PREFIX = 'frontend/reading/source/vendor/pdfjs/';
const ALLOWED_GENERATED_FILES = new Set([
  'rd12_unseen_manual.pdf',
  'rd12_switch_book.pdf',
]);

function isLocalhostHeader(hostHeader) {
  return typeof hostHeader === 'string' && /^(127\.0\.0\.1|localhost)(:\d+)?$/i.test(hostHeader.trim());
}

function resolveAllowlistedRepoFile(cleanUrl) {
  if (!cleanUrl.startsWith('/repo/')) return null;
  let rel;
  try {
    rel = decodeURIComponent(cleanUrl.slice('/repo/'.length));
  } catch {
    return null;
  }
  const normalized = path.posix.normalize(rel).replace(/^\/+/, '');
  if (!normalized || normalized.startsWith('..') || normalized.includes('\\') || normalized.includes('\0')) {
    return null;
  }
  const isAllowed =
    ALLOWED_REPO_EXACT_PATHS.has(normalized) ||
    (normalized.startsWith(ALLOWED_PDFJS_PREFIX) && !normalized.split('/').includes('..'));
  if (!isAllowed) return null;

  const absPath = path.resolve(REPO_ROOT, normalized);
  const expectedPrefix = path.resolve(REPO_ROOT, 'frontend', 'reading') + path.sep;
  if (!absPath.startsWith(expectedPrefix)) return null;
  return absPath;
}

function resolveAllowlistedGeneratedFile(cleanUrl, genDir) {
  if (!cleanUrl.startsWith('/generated/')) return null;
  let name;
  try {
    name = decodeURIComponent(cleanUrl.slice('/generated/'.length));
  } catch {
    return null;
  }
  if (!ALLOWED_GENERATED_FILES.has(name)) return null;
  const absPath = path.resolve(genDir, name);
  const expectedPrefix = path.resolve(genDir) + path.sep;
  if (!absPath.startsWith(expectedPrefix)) return null;
  return absPath;
}

function sendHttpProbe(port, reqPath, hostHeader) {
  return new Promise((resolve, reject) => {
    const req = http.request(
      {
        host: '127.0.0.1',
        port,
        path: reqPath,
        method: 'GET',
        headers: hostHeader ? { Host: hostHeader } : {},
      },
      (res) => {
        res.resume();
        res.on('end', () => resolve(res.statusCode));
      },
    );
    req.on('error', reject);
    req.end();
  });
}

function startScenarioServer(genDir) {
  const harnessHtml = `<!doctype html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8" />
  <title>RD12 Browser Adversarial Harness</title>
  <style>
    * { box-sizing: border-box; }
    html, body { margin: 0; padding: 0; width: 100%; height: 100%; overflow: hidden; font-family: "Microsoft YaHei UI", sans-serif; }
    #stage { position: relative; width: 100%; height: 100%; padding: 14px; background: #f8fafc; overflow: auto; }
    #pdf-host { position: relative; }
    .textLayer { position: relative; user-select: text; color: #0f172a; line-height: 1.5; }
    .textLayer span { display: inline; }
    .fx-reading-panel { transition: none !important; }
  </style>
</head>
<body>
  <main id="stage">
    <div id="pdf-host"></div>
  </main>
  <script type="module">
    import { openPdf } from '/repo/frontend/reading/source/index.mjs';
    import { makeAnchor, resolveAnchor } from '/repo/frontend/reading/anchor/index.mjs';
    import { project } from '/repo/frontend/reading/geometry/index.mjs';
    import { mountReader } from '/repo/frontend/reading/view/index.mjs';
    import { createSession } from '/repo/frontend/reading/control/index.mjs';
    import { mountPanel } from '/repo/frontend/reading/panel/index.mjs';

    const stage = document.getElementById('stage');
    const pdfHost = document.getElementById('pdf-host');
    let currentOrigin = { x: -1920, y: -360 };
    let currentScale = 1.25;
    let currentReader = null;
    let currentPdf = null;
    let latestTarget = null;
    let latestAsk = null;
    let latestCancelIds = [];

    const getViewport = () => {
      const rect = stage.getBoundingClientRect();
      return {
        clip: { x: rect.left, y: rect.top, width: rect.width, height: rect.height },
        origin: currentOrigin,
        scale: currentScale,
      };
    };

    const panel = mountPanel(stage, {
      getViewport,
      onStop() { session.cancel(); },
      onResume() {},
      onClose() { panel.update({ state: 'closed' }); },
    });

    const pendingRequests = new Map();
    const renderedExplains = [];
    const session = createSession({
      request(ask) {
        return new Promise((resolve, reject) => {
          pendingRequests.set(ask.requestId, { resolve, reject, ask });
        });
      },
      stop(reqId) { latestCancelIds.push(reqId); },
      render(explain) {
        renderedExplains.push(explain);
        panel.update({
          target: latestTarget,
          explain,
          state: 'ready',
          selectionRects: currentSelectionRects(),
        });
      },
      clear() {
        panel.update({ state: 'closed' });
      },
    });

    function currentSelectionRects() {
      const sel = window.getSelection();
      if (!sel || sel.rangeCount === 0 || sel.isCollapsed) return [];
      const range = sel.getRangeAt(0);
      return Array.from(range.getClientRects()).filter((r) => r.width > 1 && r.height > 1);
    }

    function ensureReader(docId, revision) {
      if (currentReader) currentReader.dispose();
      currentReader = mountReader(pdfHost, {
        getViewport,
        onAsk(ask) {
          latestAsk = ask;
          panel.update({
            target: latestTarget,
            explain: null,
            state: 'waiting',
            selectionRects: currentSelectionRects(),
          });
          session.ask(ask);
        },
        onTarget(target) {
          latestTarget = target;
          if (!panel.getSnapshot().hidden) {
            panel.update({
              target,
              explain: renderedExplains[renderedExplains.length - 1] || null,
              state: target && target.visible ? (renderedExplains.length ? 'ready' : 'waiting') : 'paused',
              selectionRects: currentSelectionRects(),
            });
          }
        },
        onCancel(reqId) {
          latestCancelIds.push(reqId);
          session.cancel();
        },
      });
    }

    window.__rd12Browser = {
      setViewportMeta(origin, scale) {
        currentOrigin = origin;
        currentScale = scale;
      },
      async openBook(fileName, docId, revision = '1') {
        latestTarget = null;
        latestAsk = null;
        session.switchDocument({ docId, revision });
        panel.update({ state: 'closed' });
        if (currentPdf) {
          currentPdf.dispose();
          currentPdf = null;
        }
        const blob = await fetch('/generated/' + encodeURIComponent(fileName)).then((r) => r.blob());
        const file = new File([blob], fileName, { type: 'application/pdf' });
        ensureReader(docId, revision);
        currentPdf = await openPdf(file, pdfHost);
        const pageRoot = await currentPdf.showPage(1);
        pageRoot.setAttribute('data-doc-id', docId);
        pageRoot.setAttribute('data-revision', revision);
        return { pageCount: currentPdf.pageCount };
      },
      async showPageAndSelectSentence(pageNumber, sentence, docId, revision = '1') {
        const pageRoot = await currentPdf.showPage(pageNumber);
        pageRoot.setAttribute('data-doc-id', docId);
        pageRoot.setAttribute('data-revision', revision);
        await new Promise((r) => setTimeout(r, 80));

        // 在真实 textLayer DOM 树里定位目标句子
        const walker = document.createTreeWalker(pageRoot, NodeFilter.SHOW_TEXT);
        let full = '';
        const runs = [];
        let node;
        while ((node = walker.nextNode())) {
          const start = full.length;
          const text = node.nodeValue || '';
          full += text;
          runs.push({ node, start, end: full.length });
        }
        const cleanQuery = sentence.replace(/\s+/g, '');
        let matchIdx = full.indexOf(sentence);
        let matchLen = sentence.length;
        if (matchIdx < 0) {
          // 兼容 PDF.js span 间插入空白字符的情况
          let compact = '';
          const map = [];
          for (let i = 0; i < full.length; i += 1) {
            if (!/\s/.test(full[i])) {
              compact += full[i];
              map.push(i);
            }
          }
          const ci = compact.indexOf(cleanQuery);
          if (ci < 0) throw new Error('Sentence not found in rendered textLayer: ' + sentence);
          matchIdx = map[ci];
          matchLen = map[ci + cleanQuery.length - 1] - matchIdx + 1;
        }
        const matchEnd = matchIdx + matchLen;
        const startRun = runs.find((r) => r.end > matchIdx);
        const endRun = runs.find((r) => r.end >= matchEnd);
        const range = document.createRange();
        range.setStart(startRun.node, matchIdx - startRun.start);
        range.setEnd(endRun.node, matchEnd - endRun.start);

        const sel = window.getSelection();
        sel.removeAllRanges();
        sel.addRange(range);
        document.dispatchEvent(new Event('selectionchange'));
        await new Promise((r) => setTimeout(r, 40));

        const askBtn = pdfHost.querySelector('button');
        if (!askBtn) throw new Error('Ask button did not appear after selection');
        askBtn.click();
        await new Promise((r) => setTimeout(r, 40));

        const lineRects = currentSelectionRects().map((r) => ({ x: r.left, y: r.top, width: r.width, height: r.height }));
        const firstLine = lineRects[0];
        const anchor = makeAnchor(pageRoot, range, docId, revision, pageNumber);
        const projected = project(range.getClientRects(), getViewport());

        const explainPayload = {
          requestId: latestAsk ? latestAsk.requestId : 'fallback-req',
          docId,
          revision,
          answer: '来自独立验证的解释文本：已安全定位第 ' + pageNumber + ' 页原句。',
          citations: anchor ? [{ start: anchor.start, end: anchor.end, quote: anchor.quote }] : [],
        };
        const pending = latestAsk ? pendingRequests.get(latestAsk.requestId) : null;
        if (pending) pending.resolve(explainPayload);
        await new Promise((r) => setTimeout(r, 50));

        const panelEl = stage.querySelector('.fx-reading-panel');
        const pRect = panelEl.getBoundingClientRect();
        return {
          anchor,
          projected,
          target: latestTarget,
          lineRects,
          truthFirstLine: firstLine,
          panelHidden: panelEl.hidden,
          panelRect: panelEl.hidden ? null : { x: pRect.left, y: pRect.top, width: pRect.width, height: pRect.height },
          quoteText: stage.querySelector('.fx-rp-quote')?.textContent || '',
          answerText: stage.querySelector('.fx-rp-answer')?.textContent || '',
          viewport: getViewport(),
        };
      },
      simulateFocusLossAndRecover() {
        panel.update({
          target: { visible: false, box: null, point: null },
          explain: renderedExplains[renderedExplains.length - 1] || null,
          state: { status: 'paused', pauseReason: 'out-of-view' },
        });
        const snap = panel.getSnapshot();
        const hiddenText = stage.querySelector('.fx-rp-badge')?.textContent || '';
        return { pausedStatus: snap.status, layoutPlacement: snap.layout?.placement || null, badgeText: hiddenText };
      },
      inspectAfterBookSwitch() {
        const panelEl = stage.querySelector('.fx-reading-panel');
        return {
          panelHidden: panelEl.hidden,
          quoteText: stage.querySelector('.fx-rp-quote')?.textContent || '',
          answerText: stage.querySelector('.fx-rp-answer')?.textContent || '',
          lateRejectedAfterSwitch: session.accept({
            requestId: 'stale-book-a',
            docId: 'rd12-unseen-book-a',
            revision: '1',
            answer: '来自旧书 A 的残留答案',
            citations: [],
          }),
        };
      },
    };
  </script>
</body>
</html>`;

  const server = http.createServer((req, res) => {
    if (!isLocalhostHeader(req.headers.host)) {
      res.writeHead(403, { 'content-type': 'text/plain; charset=utf-8' });
      res.end('Forbidden host');
      return;
    }
    if (req.method !== 'GET' && req.method !== 'HEAD') {
      res.writeHead(405, { 'content-type': 'text/plain; charset=utf-8' });
      res.end('Method not allowed');
      return;
    }

    const cleanUrl = (req.url || '/').split('?')[0];
    if (cleanUrl === '/' || cleanUrl === '/index.html') {
      res.writeHead(200, { 'content-type': 'text/html; charset=utf-8' });
      res.end(harnessHtml);
      return;
    }

    let filePath = null;
    if (cleanUrl.startsWith('/repo/')) {
      filePath = resolveAllowlistedRepoFile(cleanUrl);
      if (!filePath) {
        res.writeHead(403, { 'content-type': 'text/plain; charset=utf-8' });
        res.end('Forbidden repo path');
        return;
      }
    } else if (cleanUrl.startsWith('/generated/')) {
      filePath = resolveAllowlistedGeneratedFile(cleanUrl, genDir);
      if (!filePath) {
        res.writeHead(403, { 'content-type': 'text/plain; charset=utf-8' });
        res.end('Forbidden generated path');
        return;
      }
    } else {
      res.writeHead(404, { 'content-type': 'text/plain; charset=utf-8' });
      res.end('Not found');
      return;
    }

    if (!fs.existsSync(filePath) || fs.statSync(filePath).isDirectory()) {
      res.writeHead(404, { 'content-type': 'text/plain; charset=utf-8' });
      res.end('Not found');
      return;
    }
    res.writeHead(200, { 'content-type': contentTypeFor(filePath) });
    if (req.method === 'HEAD') {
      res.end();
      return;
    }
    fs.createReadStream(filePath).pipe(res);
  });

  return new Promise((resolve) => {
    server.listen(0, '127.0.0.1', () => {
      const addr = server.address();
      resolve({ server, port: addr.port, url: `http://127.0.0.1:${addr.port}/` });
    });
  });
}

class CdpClient {
  constructor(wsUrl) {
    this.ws = new WebSocket(wsUrl);
    this.nextId = 1;
    this.pending = new Map();
    this.ready = new Promise((resolve, reject) => {
      this.ws.addEventListener('open', resolve, { once: true });
      this.ws.addEventListener('error', reject, { once: true });
    });
    this.ws.addEventListener('message', (event) => {
      const msg = JSON.parse(String(event.data));
      if (msg.id && this.pending.has(msg.id)) {
        const { resolve, reject } = this.pending.get(msg.id);
        this.pending.delete(msg.id);
        if (msg.error) reject(new Error(msg.error.message));
        else resolve(msg.result);
      }
    });
  }

  async send(method, params = {}) {
    await this.ready;
    const id = this.nextId++;
    const p = new Promise((resolve, reject) => this.pending.set(id, { resolve, reject }));
    this.ws.send(JSON.stringify({ id, method, params }));
    return p;
  }

  async evalJson(expression) {
    const res = await this.send('Runtime.evaluate', {
      expression,
      returnByValue: true,
      awaitPromise: true,
    });
    if (res.exceptionDetails) {
      throw new Error(`Browser exception: ${JSON.stringify(res.exceptionDetails)}`);
    }
    return res.result?.value;
  }

  close() {
    try { this.ws.close(); } catch {}
  }
}

async function runBrowserScenarios(truth, genDir) {
  const results = [];
  const tmpBase = path.resolve(os.tmpdir());
  const profileDir = fs.mkdtempSync(path.join(tmpBase, 'rd12-edge-profile-'));
  const ownsProfileDir =
    path.basename(profileDir).startsWith('rd12-edge-profile-') &&
    path.resolve(profileDir).startsWith(tmpBase + path.sep);

  const { server, port, url } = await startScenarioServer(genDir);

  // 验证测试服务器仅公开白名单模块/样书并拦截非本机 Host
  const rootExposeCode = await sendHttpProbe(port, '/repo/AGENTS.md', `127.0.0.1:${port}`);
  const traversalCode = await sendHttpProbe(port, '/repo/frontend/reading/view/../../AGENTS.md', `127.0.0.1:${port}`);
  const truthJsonCode = await sendHttpProbe(port, '/generated/scenarios_truth.json', `127.0.0.1:${port}`);
  const foreignHostCode = await sendHttpProbe(port, '/', 'evil.example:8080');
  const allowModuleCode = await sendHttpProbe(port, '/repo/frontend/reading/panel/index.mjs', `127.0.0.1:${port}`);
  assert.equal(rootExposeCode, 403);
  assert.equal(traversalCode, 403);
  assert.equal(truthJsonCode, 403);
  assert.equal(foreignHostCode, 403);
  assert.equal(allowModuleCode, 200);
  results.push({
    id: 'adversarial-server-security-isolation',
    expected: '非白名单仓路径/路径穿越/非必要生成文件/非本机 Host 均返回 403，白名单模块返回 200',
    actual: `root=${rootExposeCode}; traversal=${traversalCode}; truth=${truthJsonCode}; host=${foreignHostCode}; allow=${allowModuleCode}`,
    passed:
      rootExposeCode === 403 &&
      traversalCode === 403 &&
      truthJsonCode === 403 &&
      foreignHostCode === 403 &&
      allowModuleCode === 200,
  });

  const edgeExe = findEdge();
  const edgeProc = spawn(
    edgeExe,
    [
      '--headless=new',
      '--disable-gpu',
      '--no-first-run',
      '--no-default-browser-check',
      '--remote-debugging-port=0',
      `--user-data-dir=${profileDir}`,
      url,
    ],
    { stdio: ['ignore', 'pipe', 'pipe'] },
  );

  let cdp = null;
  try {
    const wsUrl = await new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error('Edge timeout')), 15000);
      const onData = (buf) => {
        const m = /DevTools listening on (ws:\/\/[^\s]+)/.exec(buf.toString('utf8'));
        if (m) { clearTimeout(timer); resolve(m[1]); }
      };
      edgeProc.stderr.on('data', onData);
      edgeProc.stdout.on('data', onData);
      edgeProc.on('exit', (code) => { clearTimeout(timer); reject(new Error(`Edge exited: ${code}`)); });
    });

    const baseHttp = wsUrl.replace(/^ws:\/\//, 'http://').replace(/\/devtools\/browser\/.*$/, '');
    let target = null;
    for (let i = 0; i < 20; i += 1) {
      const list = await fetch(`${baseHttp}/json/list`).then((r) => r.json());
      target = list.find((t) => t.type === 'page');
      if (target?.webSocketDebuggerUrl) break;
      await new Promise((r) => setTimeout(r, 100));
    }
    assert.ok(target?.webSocketDebuggerUrl);

    cdp = new CdpClient(target.webSocketDebuggerUrl);
    await cdp.send('Page.enable');
    await cdp.send('Runtime.enable');
    await new Promise((r) => setTimeout(r, 250));

    // S5: 真实未见过 PDF 第 2 页重复句定位 + 避让
    await cdp.send('Emulation.setDeviceMetricsOverride', { width: 960, height: 700, deviceScaleFactor: 1.25, mobile: false });
    await cdp.evalJson('window.__rd12Browser.setViewportMeta({ x: -1920, y: -360 }, 1.25)');
    const openedA = await cdp.evalJson(`window.__rd12Browser.openBook(${JSON.stringify(truth.books.bookA.fileName)}, ${JSON.stringify(truth.books.bookA.docId)}, "1")`);
    assert.equal(openedA.pageCount, 2);

    const p2Res = await cdp.evalJson(
      `window.__rd12Browser.showPageAndSelectSentence(2, ${JSON.stringify(truth.books.bookA.duplicateSentence)}, ${JSON.stringify(truth.books.bookA.docId)}, "1")`
    );
    const judgeP2 = evaluateTargetAlignment({
      target: p2Res.projected,
      truthRectCss: p2Res.truthFirstLine,
      lineRectsCss: p2Res.lineRects,
      panelRectCss: p2Res.panelRect,
      viewport: p2Res.viewport,
    });
    assert.equal(p2Res.anchor.page, 2);
    assert.equal(judgeP2.ok, true);
    results.push({
      id: 'browser-duplicate-page2-target',
      expected: '第 2 页重复句选中后锚点为 page=2、坐标误差 <= 2 CSS px、面板与选中行零重合',
      actual: `page=${p2Res.anchor.page}; devPx=${judgeP2.centerDeviationPx.toFixed(3)}; ok=${judgeP2.ok}`,
      passed: p2Res.anchor.page === 2 && judgeP2.ok,
    });

    // S6: 窄窗重排 + 跨多行选区避让 + 失焦暂停
    await cdp.send('Emulation.setDeviceMetricsOverride', { width: 390, height: 530, deviceScaleFactor: 1.5, mobile: false });
    await cdp.evalJson('window.__rd12Browser.setViewportMeta({ x: -1920, y: -360 }, 1.5)');
    const mlRes = await cdp.evalJson(
      `window.__rd12Browser.showPageAndSelectSentence(1, "调度复核须逐条核对备用链路与截止阀读数", ${JSON.stringify(truth.books.bookA.docId)}, "1")`
    );
    const judgeMl = evaluateTargetAlignment({
      target: mlRes.projected,
      truthRectCss: mlRes.truthFirstLine,
      lineRectsCss: mlRes.lineRects,
      panelRectCss: mlRes.panelRect,
      viewport: mlRes.viewport,
    });
    assert.equal(judgeMl.ok, true);

    const blurState = await cdp.evalJson('window.__rd12Browser.simulateFocusLossAndRecover()');
    assert.equal(blurState.pausedStatus, 'paused');
    assert.equal(blurState.layoutPlacement, 'sidebar');
    results.push({
      id: 'browser-resize-multiline-and-focus-loss',
      expected: '390x530 @ 1.5x 下多行避让无遮挡，失焦/不可见切至 paused + sidebar',
      actual: `judgeMl=${judgeMl.ok}; blurStatus=${blurState.pausedStatus}/${blurState.layoutPlacement}`,
      passed: judgeMl.ok && blurState.pausedStatus === 'paused' && blurState.layoutPlacement === 'sidebar',
    });

    // S7: 切换新书 B -> 彻底清理旧书 A 并拒收旧书晚到答复
    await cdp.evalJson(`window.__rd12Browser.openBook(${JSON.stringify(truth.books.bookB.fileName)}, ${JSON.stringify(truth.books.bookB.docId)}, "1")`);
    const afterSwitch = await cdp.evalJson('window.__rd12Browser.inspectAfterBookSwitch()');
    assert.equal(afterSwitch.panelHidden, true);
    assert.equal(afterSwitch.quoteText, '');
    assert.equal(afterSwitch.answerText, '');
    assert.equal(afterSwitch.lateRejectedAfterSwitch.accepted, false);
    assert.equal(afterSwitch.lateRejectedAfterSwitch.reason, 'doc-mismatch');
    results.push({
      id: 'browser-book-switch-isolation',
      expected: '切至样书 B 后面板清文隐藏，旧书 A 迟到答复被拒绝(doc-mismatch)',
      actual: `panelHidden=${afterSwitch.panelHidden}; lateReason=${afterSwitch.lateRejectedAfterSwitch.reason}`,
      passed: afterSwitch.panelHidden && afterSwitch.quoteText === '' && afterSwitch.lateRejectedAfterSwitch.reason === 'doc-mismatch',
    });
  } finally {
    if (cdp) {
      try { await Promise.race([cdp.send('Browser.close'), new Promise((r) => setTimeout(r, 400))]); } catch {}
      cdp.close();
    }
    if (edgeProc.exitCode === null) {
      try { edgeProc.kill(); } catch {}
      await new Promise((r) => {
        const t = setTimeout(r, 1200);
        edgeProc.once('exit', () => { clearTimeout(t); r(); });
      });
    }
    server.close();
    if (
      ownsProfileDir &&
      fs.existsSync(profileDir) &&
      path.basename(profileDir).startsWith('rd12-edge-profile-') &&
      path.resolve(profileDir).startsWith(tmpBase + path.sep)
    ) {
      try {
        fs.rmSync(profileDir, { recursive: true, force: true, maxRetries: 10, retryDelay: 120 });
      } catch {}
    }
  }
  return results;
}

async function main() {
  const { outDir } = parseArgs(process.argv.slice(2));
  const genDir = path.join(outDir, 'generated');
  fs.mkdirSync(outDir, { recursive: true });

  const pyRes = spawnSync('python', ['-B', path.join(__dirname, 'generate_adversarial_book.py'), '--out', genDir], {
    encoding: 'utf8',
  });
  if (pyRes.status !== 0) {
    throw new Error(`generate_adversarial_book.py failed (${pyRes.status}): ${pyRes.stderr || pyRes.stdout}`);
  }

  const truth = JSON.parse(fs.readFileSync(path.join(genDir, 'scenarios_truth.json'), 'utf8'));
  const nodeResults = await runNodeAdversarialSuite(truth);
  const browserResults = await runBrowserScenarios(truth, genDir);
  const all = [...nodeResults, ...browserResults];
  const passedCount = all.filter((item) => item.passed).length;

  const report = {
    summary: { total: all.length, passed: passedCount, failed: all.length - passedCount },
    provenance: truth.provenance,
    results: all,
    manualOrNativeRequired: [
      '真实 Win32 鼠标拖选/点击与键盘焦点切换（无注入的原生输入链路）',
      '原生 WebView2 宿主的 Alt+Tab 跨进程失焦/DPI 跨屏热切换恢复',
      'Unity 实机 3D 角色注视、抬手节奏与静音隐藏文案可辨识度（IN03 人工观感验收）',
    ],
  };

  const reportPath = path.join(outDir, 'scenarios-report.json');
  fs.writeFileSync(reportPath, JSON.stringify(report, null, 2) + '\n', 'utf8');
  console.log(JSON.stringify(report, null, 2));
  assert.equal(report.summary.failed, 0, 'All RD12 adversarial scenarios must pass');
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
