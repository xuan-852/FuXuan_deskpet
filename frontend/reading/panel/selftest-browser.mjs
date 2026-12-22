import assert from 'node:assert/strict';
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import { spawn } from 'node:child_process';

const EDGE_PATHS = [
  'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
  'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
];

function findEdge() {
  for (const p of EDGE_PATHS) {
    if (fs.existsSync(p)) return p;
  }
  throw new Error('Microsoft Edge not found on this machine');
}

function parseArgs(argv) {
  const outIdx = argv.indexOf('--out-dir');
  const outDir = outIdx >= 0 && argv[outIdx + 1]
    ? argv[outIdx + 1]
    : 'E:\\FuXuanLab\\scratch\\20261223-rd08-panel\\screenshots';
  return { outDir };
}

function startStaticServer(panelDir) {
  const indexSource = fs.readFileSync(path.join(panelDir, 'index.mjs'), 'utf8');
  const html = `<!doctype html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8" />
  <title>RD08 Panel Browser Verification</title>
  <style>
    * { box-sizing: border-box; }
    html, body {
      margin: 0;
      padding: 0;
      width: 100%;
      height: 100%;
      overflow: hidden;
      font-family: "Microsoft YaHei UI", system-ui, sans-serif;
    }
    #stage {
      position: relative;
      width: 100%;
      height: 100%;
      padding: 28px 24px;
      background: #f8fafc;
      color: #0f172a;
    }
    #stage[data-theme="dark"] {
      background: #0b1120;
      color: #e2e8f0;
    }
    .page-col {
      max-width: 520px;
      display: flex;
      flex-direction: column;
      gap: 14px;
    }
    .line {
      margin: 0;
      font-size: 16px;
      line-height: 1.7;
    }
    .target-line {
      display: inline;
      padding: 1px 0;
      border-radius: 3px;
      background: rgba(37, 99, 235, 0.16);
      box-decoration-break: clone;
      -webkit-box-decoration-break: clone;
      border-bottom: 2px solid #2563eb;
    }
    #stage[data-theme="dark"] .target-line {
      background: rgba(96, 165, 250, 0.24);
      border-bottom-color: #60a5fa;
    }
    .fx-reading-panel {
      transition: none !important;
    }
  </style>
</head>
<body>
  <main id="stage" data-theme="light">
    <article class="page-col">
      <p class="line" style="margin-bottom: 110px;">第一段：在双屏高分屏环境下，视口原点可能位于主屏左上方（例如 -1920, -360），且缩放可能为 125% 或 150%。</p>
      <p class="line"><span id="target-span" class="target-line">交接班时，必须当面核对前序记录与未完成的提醒项，避免下一位接手时遗漏临界状态变化或把过时提示当作有效结论。</span></p>
      <p class="line">第三段：无论面板停靠在右侧、下方还是侧栏，都不应压住被高亮的多行正文，且用户可随时用键盘停讲、继续或关闭。</p>
    </article>
  </main>
  <script type="module">
    import { mountPanel } from '/panel/index.mjs';

    const stage = document.getElementById('stage');
    const targetSpan = document.getElementById('target-span');
    window.__rd08Events = [];
    let currentOrigin = { x: -1920, y: -360 };
    let currentScale = 1.25;

    const panel = mountPanel(stage, {
      getViewport() {
        const rect = stage.getBoundingClientRect();
        return {
          clip: { x: rect.left, y: rect.top, width: rect.width, height: rect.height },
          origin: currentOrigin,
          scale: currentScale,
        };
      },
      onStop() { window.__rd08Events.push('stop'); },
      onResume() { window.__rd08Events.push('resume'); },
      onClose() { window.__rd08Events.push('close'); },
    });

    function getSelectionRangeRects() {
      const range = document.createRange();
      range.selectNodeContents(targetSpan);
      return Array.from(range.getClientRects()).filter((r) => r.width > 1 && r.height > 1);
    }

    window.__rd08Harness = {
      renderScenario({ origin, scale, theme, state, explain, targetVisible = true, passSelectionRects = true }) {
        currentOrigin = origin;
        currentScale = scale;
        stage.setAttribute('data-theme', theme);
        const lineRects = getSelectionRangeRects();
        const firstLine = lineRects[0] || targetSpan.getBoundingClientRect();
        let target = { visible: false, box: null, point: null };
        if (targetVisible) {
          // 模拟 RD04.project 只提供可读首行，面板依赖 selectionRects 保护整段多行
          target = {
            visible: true,
            box: {
              x: origin.x + firstLine.left * scale,
              y: origin.y + firstLine.top * scale,
              width: firstLine.width * scale,
              height: firstLine.height * scale,
            },
            point: {
              x: origin.x + (firstLine.left + firstLine.width / 2) * scale,
              y: origin.y + (firstLine.top + firstLine.height / 2) * scale,
            },
          };
        }
        const updateRes = panel.update({
          target,
          explain,
          state,
          ...(passSelectionRects ? { selectionRects: lineRects } : {}),
        });
        const panelEl = stage.querySelector('.fx-reading-panel');
        const pRect = panelEl.getBoundingClientRect();
        let maxLineOverlapArea = 0;
        const lineRectSnapshots = lineRects.map((r) => {
          const ox = Math.max(0, Math.min(r.right, pRect.right) - Math.max(r.left, pRect.left));
          const oy = Math.max(0, Math.min(r.bottom, pRect.bottom) - Math.max(r.top, pRect.top));
          const area = panelEl.hidden ? 0 : ox * oy;
          if (area > maxLineOverlapArea) maxLineOverlapArea = area;
          return { left: r.left, top: r.top, right: r.right, bottom: r.bottom, width: r.width, height: r.height };
        });
        return {
          updateRes,
          lineCount: lineRectSnapshots.length,
          lineRects: lineRectSnapshots,
          panelDomRect: { left: pRect.left, top: pRect.top, right: pRect.right, bottom: pRect.bottom, width: pRect.width, height: pRect.height },
          domOverlapArea: maxLineOverlapArea,
          panelHidden: panelEl.hidden,
          quoteText: stage.querySelector('.fx-rp-quote')?.textContent || '',
          answerText: stage.querySelector('.fx-rp-answer')?.textContent || '',
          noteText: stage.querySelector('.fx-rp-target-note')?.textContent || '',
          horizontalOverflow: document.documentElement.scrollWidth > window.innerWidth,
        };
      },
      focusPanelStop() {
        const btn = stage.querySelector('[data-action="stop"]');
        btn.focus();
        return document.activeElement === btn;
      },
      activeAction() {
        return document.activeElement?.getAttribute?.('data-action') || null;
      },
      getEvents() {
        return window.__rd08Events.slice();
      },
      resetEvents() {
        window.__rd08Events = [];
      },
      dispose() {
        panel.dispose();
      },
    };
  </script>
</body>
</html>`;

  const server = http.createServer((req, res) => {
    if (req.url === '/panel/index.mjs') {
      res.writeHead(200, { 'content-type': 'application/javascript; charset=utf-8' });
      res.end(indexSource);
      return;
    }
    res.writeHead(200, { 'content-type': 'text/html; charset=utf-8' });
    res.end(html);
  });

  return new Promise((resolve) => {
    server.listen(0, '127.0.0.1', () => {
      const addr = server.address();
      resolve({ server, url: `http://127.0.0.1:${addr.port}/` });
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
    const payload = { id, method, params };
    const promise = new Promise((resolve, reject) => {
      this.pending.set(id, { resolve, reject });
    });
    this.ws.send(JSON.stringify(payload));
    return promise;
  }

  async evalJson(expression) {
    const res = await this.send('Runtime.evaluate', {
      expression,
      returnByValue: true,
      awaitPromise: true,
    });
    if (res.exceptionDetails) {
      throw new Error(`Runtime exception: ${JSON.stringify(res.exceptionDetails)}`);
    }
    return res.result?.value;
  }

  close() {
    try { this.ws.close(); } catch {}
  }
}

async function main() {
  const { outDir } = parseArgs(process.argv.slice(2));
  fs.mkdirSync(outDir, { recursive: true });
  const profileDir = path.join(path.dirname(outDir), 'edge-profile');
  fs.rmSync(profileDir, { recursive: true, force: true });
  fs.mkdirSync(profileDir, { recursive: true });

  const panelDir = path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1'));
  const { server, url } = await startStaticServer(panelDir);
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
      const timer = setTimeout(() => reject(new Error('Edge DevTools timeout')), 15000);
      const onChunk = (buf) => {
        const text = buf.toString('utf8');
        const m = /DevTools listening on (ws:\/\/[^\s]+)/.exec(text);
        if (m) {
          clearTimeout(timer);
          resolve(m[1]);
        }
      };
      edgeProc.stderr.on('data', onChunk);
      edgeProc.stdout.on('data', onChunk);
      edgeProc.on('exit', (code) => {
        clearTimeout(timer);
        reject(new Error(`Edge exited prematurely: ${code}`));
      });
    });

    // Discover page target via /json/list
    const baseHttp = wsUrl.replace(/^ws:\/\//, 'http://').replace(/\/devtools\/browser\/.*$/, '');
    let pageTarget = null;
    for (let i = 0; i < 20; i += 1) {
      const targets = await fetch(`${baseHttp}/json/list`).then((r) => r.json());
      pageTarget = targets.find((t) => t.type === 'page');
      if (pageTarget?.webSocketDebuggerUrl) break;
      await new Promise((r) => setTimeout(r, 100));
    }
    assert.ok(pageTarget?.webSocketDebuggerUrl, 'Page target WebSocket URL missing');

    cdp = new CdpClient(pageTarget.webSocketDebuggerUrl);
    await cdp.send('Page.enable');
    await cdp.send('Runtime.enable');
    await cdp.send('Page.bringToFront');
    await new Promise((r) => setTimeout(r, 200));

    async function pressEnter() {
      await cdp.send('Input.dispatchKeyEvent', {
        type: 'rawKeyDown',
        key: 'Enter',
        code: 'Enter',
        windowsVirtualKeyCode: 13,
        nativeVirtualKeyCode: 13,
      });
      await cdp.send('Input.dispatchKeyEvent', {
        type: 'char',
        text: '\r',
        unmodifiedText: '\r',
        key: 'Enter',
        code: 'Enter',
        windowsVirtualKeyCode: 13,
      });
      await cdp.send('Input.dispatchKeyEvent', {
        type: 'keyUp',
        key: 'Enter',
        code: 'Enter',
        windowsVirtualKeyCode: 13,
      });
    }

    async function pressEscape() {
      await cdp.send('Input.dispatchKeyEvent', {
        type: 'keyDown',
        key: 'Escape',
        code: 'Escape',
        windowsVirtualKeyCode: 27,
      });
      await cdp.send('Input.dispatchKeyEvent', {
        type: 'keyUp',
        key: 'Escape',
        code: 'Escape',
        windowsVirtualKeyCode: 27,
      });
    }

    // 场景 1：宽窗 (1180x760) + 亮色 + 125% + 负原点 (-1920, -360)
    await cdp.send('Emulation.setDeviceMetricsOverride', {
      width: 1180,
      height: 760,
      deviceScaleFactor: 1.25,
      mobile: false,
    });
    const wideRes = await cdp.evalJson(`window.__rd08Harness.renderScenario({
      origin: { x: -1920, y: -360 },
      scale: 1.25,
      theme: 'light',
      state: { status: 'ready', theme: 'light' },
      explain: {
        requestId: 'browser-wide-1',
        docId: 'book-01',
        revision: '1',
        answer: '“观测本身不会改变结论”说明采样动作不应扭曲原数据；面板按物理坐标反推 CSS 后稳定停靠在正文右侧，零遮挡。',
        citations: [{ start: 0, end: 10, quote: '观测本身不会改变结论' }]
      },
      targetVisible: true
    })`);
    assert.equal(wideRes.domOverlapArea, 0, '宽窗模式下真实 DOM 避让重合面积必须为 0');
    assert.equal(wideRes.horizontalOverflow, false);
    assert.equal(wideRes.updateRes.placement, 'right');

    const wideShot = await cdp.send('Page.captureScreenshot', { format: 'png' });
    const wideShotPath = path.join(outDir, 'wide-1180-light.png');
    fs.writeFileSync(wideShotPath, Buffer.from(wideShot.data, 'base64'));

    // 真实键盘路径验证：focus stop -> Enter -> 状态切为 paused 后焦点自动迁至 resume -> Enter -> Escape 关闭
    assert.equal(await cdp.evalJson('window.__rd08Harness.focusPanelStop()'), true);
    await cdp.evalJson('window.__rd08Harness.resetEvents()');
    await pressEnter();
    assert.deepEqual(await cdp.evalJson('window.__rd08Harness.getEvents()'), ['stop']);

    // 模拟宿主切换为 paused
    await cdp.evalJson(`window.__rd08Harness.renderScenario({
      origin: { x: -1920, y: -360 },
      scale: 1.25,
      theme: 'light',
      state: { status: 'paused', theme: 'light', pauseReason: 'user-stopped' },
      explain: {
        requestId: 'browser-wide-1',
        docId: 'book-01',
        revision: '1',
        answer: '已暂停，焦点已自动迁移到“继续”。',
        citations: [{ start: 0, end: 10, quote: '观测本身不会改变结论' }]
      },
      targetVisible: true
    })`);
    assert.equal(await cdp.evalJson('window.__rd08Harness.activeAction()'), 'resume');

    await pressEnter();
    await pressEscape();
    assert.deepEqual(await cdp.evalJson('window.__rd08Harness.getEvents()'), ['stop', 'resume', 'close']);

    // 场景 2：窄窗 (420x740) + 暗色 + 150% + 长句 + 负原点
    await cdp.send('Emulation.setDeviceMetricsOverride', {
      width: 420,
      height: 740,
      deviceScaleFactor: 1.5,
      mobile: false,
    });
    const narrowRes = await cdp.evalJson(`window.__rd08Harness.renderScenario({
      origin: { x: -1920, y: -360 },
      scale: 1.5,
      theme: 'dark',
      state: { status: 'ready', theme: 'dark' },
      explain: {
        requestId: 'browser-narrow-2',
        docId: 'book-01',
        revision: '1',
        answer: '【窄窗暗色长句实测】在 420px 窄阅读窗口与 150% DPI、负屏幕原点 (-1920, -360) 条件下，面板自动避开高亮行落至原文下方，超长句子保持纯文本安全换行并支持内部滚动：' + '0123456789'.repeat(8),
        citations: [{ start: 0, end: 32, quote: '观测本身不会改变结论，但未经校验的坐标换算会遮挡这句正在阅读的原文内容。' }]
      },
      targetVisible: true
    })`);
    assert.equal(narrowRes.domOverlapArea, 0, '窄窗模式下真实 DOM 避让重合面积必须为 0');
    assert.equal(narrowRes.horizontalOverflow, false);
    assert.equal(narrowRes.updateRes.placement, 'below');

    const narrowShot = await cdp.send('Page.captureScreenshot', { format: 'png' });
    const narrowShotPath = path.join(outDir, 'narrow-420-dark.png');
    fs.writeFileSync(narrowShotPath, Buffer.from(narrowShot.data, 'base64'));

    // 场景 3：无目标等待态可打断 (420x740 dark, targetVisible: false, state: waiting)
    const waitingRes = await cdp.evalJson(`window.__rd08Harness.renderScenario({
      origin: { x: -1920, y: -360 },
      scale: 1.5,
      theme: 'dark',
      state: { status: 'waiting', theme: 'dark' },
      explain: null,
      targetVisible: false,
      passSelectionRects: false
    })`);
    assert.equal(waitingRes.updateRes.status, 'waiting');
    assert.equal(waitingRes.updateRes.placement, 'sidebar');
    await cdp.evalJson('window.__rd08Harness.resetEvents()');
    await pressEscape();
    assert.deepEqual(await cdp.evalJson('window.__rd08Harness.getEvents()'), ['stop']);

    const waitingShot = await cdp.send('Page.captureScreenshot', { format: 'png' });
    const waitingShotPath = path.join(outDir, 'narrow-420-waiting-notarget.png');
    fs.writeFileSync(waitingShotPath, Buffer.from(waitingShot.data, 'base64'));

    // 场景 4（#974 回归 ①）：390x530, scale=1.5, origin=(-1920,-360)，真实 Range 跨 3+ 行（首行仅作 target），严禁遮挡后两行
    await cdp.send('Emulation.setDeviceMetricsOverride', {
      width: 390,
      height: 530,
      deviceScaleFactor: 1.5,
      mobile: false,
    });
    const multiline390 = await cdp.evalJson(`window.__rd08Harness.renderScenario({
      origin: { x: -1920, y: -360 },
      scale: 1.5,
      theme: 'light',
      state: { status: 'ready', theme: 'light' },
      explain: {
        requestId: 'rework-390',
        docId: 'rd01',
        revision: '1',
        answer: '390x530 @ 1.5x 多行真实 Range 避让复测：虽 target 仅含首行，面板依据 selectionRects 整体避让至选区外侧，三行选区无一像素重叠。',
        citations: [{ start: 0, end: 12, quote: '交接班时，必须当面核对前序记录' }]
      },
      targetVisible: true,
      passSelectionRects: true
    })`);
    assert.ok(multiline390.lineCount >= 3, `应选中至少 3 行真实 DOM 行框，实际=${multiline390.lineCount}`);
    assert.equal(multiline390.domOverlapArea, 0, '390x530 多行选区不得有任何行被面板遮挡');
    assert.equal(multiline390.noteText, '已避开选区原文');
    const shot390 = await cdp.send('Page.captureScreenshot', { format: 'png' });
    const shot390Path = path.join(outDir, 'rework-390x530-multiline.png');
    fs.writeFileSync(shot390Path, Buffer.from(shot390.data, 'base64'));

    // 场景 5（#974 回归 ①）：480x600, scale=1.25, origin=(-1920,-360)，真实 Range 多行暗色避让
    await cdp.send('Emulation.setDeviceMetricsOverride', {
      width: 480,
      height: 600,
      deviceScaleFactor: 1.25,
      mobile: false,
    });
    const multiline480 = await cdp.evalJson(`window.__rd08Harness.renderScenario({
      origin: { x: -1920, y: -360 },
      scale: 1.25,
      theme: 'dark',
      state: { status: 'ready', theme: 'dark' },
      explain: {
        requestId: 'rework-480',
        docId: 'rd01',
        revision: '1',
        answer: '480x600 @ 1.25x 暗色多行选区联合避让复测：面板完整避开整段选中文字。',
        citations: [{ start: 0, end: 12, quote: '交接班时，必须当面核对前序记录' }]
      },
      targetVisible: true,
      passSelectionRects: true
    })`);
    assert.ok(multiline480.lineCount >= 2);
    assert.equal(multiline480.domOverlapArea, 0, '480x600 多行选区不得有任何行被面板遮挡');
    const shot480 = await cdp.send('Page.captureScreenshot', { format: 'png' });
    const shot480Path = path.join(outDir, 'rework-480x600-multiline.png');
    fs.writeFileSync(shot480Path, Buffer.from(shot480.data, 'base64'));

    // 场景 6（#974 回归 ②）：closed 带旧 target/explain 必优先隐藏清文且不再吃 Esc
    const closedRes = await cdp.evalJson(`window.__rd08Harness.renderScenario({
      origin: { x: -1920, y: -360 },
      scale: 1.25,
      theme: 'dark',
      state: 'closed',
      explain: {
        requestId: 'rework-480',
        docId: 'rd01',
        revision: '1',
        answer: '这段旧正文必须被彻底清掉',
        citations: [{ start: 0, end: 12, quote: '这段旧引文也必须被彻底清掉' }]
      },
      targetVisible: true,
      passSelectionRects: true
    })`);
    assert.equal(closedRes.panelHidden, true);
    assert.equal(closedRes.quoteText, '');
    assert.equal(closedRes.answerText, '');
    await cdp.evalJson('window.__rd08Harness.resetEvents()');
    await pressEscape();
    assert.deepEqual(await cdp.evalJson('window.__rd08Harness.getEvents()'), []);

    const evidence = {
      wideRes,
      narrowRes,
      waitingRes,
      multiline390,
      multiline480,
      closedRes,
      keyboardSequence: [
        'Enter(stop)->focus->resume',
        'Enter(resume)',
        'Escape(close)',
        'Escape(interrupt-waiting)',
        'closed(clear+ignore-Escape)',
      ],
      screenshots: [wideShotPath, narrowShotPath, waitingShotPath, shot390Path, shot480Path],
    };
    fs.writeFileSync(path.join(outDir, 'avoidance-evidence.json'), JSON.stringify(evidence, null, 2) + '\n', 'utf8');
    console.log(JSON.stringify(evidence, null, 2));
  } finally {
    if (cdp) {
      try { await Promise.race([cdp.send('Browser.close'), new Promise((r) => setTimeout(r, 400))]); } catch {}
      cdp.close();
    }
    if (edgeProc.exitCode === null) {
      try { edgeProc.kill(); } catch {}
      await new Promise((resolve) => {
        const timer = setTimeout(resolve, 1200);
        edgeProc.once('exit', () => {
          clearTimeout(timer);
          resolve();
        });
      });
    }
    server.close();
    try {
      fs.rmSync(profileDir, { recursive: true, force: true, maxRetries: 12, retryDelay: 120 });
    } catch {
      // ignore lingering Edge file lock on Windows teardown
    }
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
