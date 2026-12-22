// RD05 browser test: real Edge/Chromium (CDP) + RD02 source + RD03 anchor +
// RD04 geometry + RD01 generated fixture. No npm dependencies, no network.
import { spawn } from "node:child_process";
import fs from "node:fs";
import http from "node:http";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const READING_ROOT = path.resolve(HERE, "../..");

function parseArgs(argv) {
  const out = { outDir: "" };
  for (let i = 0; i < argv.length; i += 1) {
    if (argv[i].startsWith("--") && argv[i + 1] !== undefined) {
      out[argv[i].slice(2)] = argv[i + 1];
      i += 1;
    }
  }
  return out;
}

function findBrowser() {
  const candidates = [
    process.env.RD05_BROWSER,
    "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe",
    "C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe",
    "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe",
    "C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe",
    "/usr/bin/microsoft-edge",
    "/usr/bin/google-chrome",
    "/usr/bin/chromium",
  ].filter(Boolean);
  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) return candidate;
  }
  throw new Error("No Edge/Chrome found. Set RD05_BROWSER to a Chromium executable.");
}

const MIME = {
  ".html": "text/html; charset=utf-8",
  ".mjs": "text/javascript; charset=utf-8",
  ".js": "text/javascript; charset=utf-8",
  ".css": "text/css; charset=utf-8",
  ".json": "application/json; charset=utf-8",
  ".pdf": "application/pdf",
  ".wasm": "application/wasm",
  ".bcmap": "application/octet-stream",
  ".pfb": "application/octet-stream",
  ".ttf": "font/ttf",
  ".icc": "application/octet-stream",
  ".png": "image/png",
  ".txt": "text/plain; charset=utf-8",
};

function startServer() {
  const requests = [];
  const server = http.createServer((req, res) => {
    let pathname = "/";
    try {
      pathname = decodeURIComponent(new URL(req.url, "http://127.0.0.1").pathname);
    } catch {
      requests.push({ method: req.method, path: req.url, status: 400 });
      res.writeHead(400);
      res.end("bad request");
      return;
    }
    const normalized = path.normalize(pathname).replace(/^[/\\]+/, "");
    const full = path.resolve(READING_ROOT, normalized);
    const inside = full === READING_ROOT || full.startsWith(READING_ROOT + path.sep);
    if (!inside || req.method !== "GET" || !fs.existsSync(full) || !fs.statSync(full).isFile()) {
      requests.push({ method: req.method, path: pathname, status: inside ? 404 : 403 });
      res.writeHead(inside ? 404 : 403);
      res.end("not found");
      return;
    }
    requests.push({ method: req.method, path: pathname, status: 200 });
    res.writeHead(200, {
      "Content-Type": MIME[path.extname(full).toLowerCase()] || "application/octet-stream",
      "Cache-Control": "no-store",
    });
    fs.createReadStream(full).pipe(res);
  });
  return new Promise((resolve, reject) => {
    server.once("error", reject);
    server.listen(0, "127.0.0.1", () => {
      const { port } = server.address();
      resolve({ server, port, requests, origin: `http://127.0.0.1:${port}` });
    });
  });
}

class Cdp {
  constructor(ws) {
    this.ws = ws;
    this.nextId = 1;
    this.pending = new Map();
    this.listeners = new Map();
    ws.addEventListener("message", (event) => {
      const message = JSON.parse(String(event.data));
      if (message.id) {
        const pending = this.pending.get(message.id);
        if (!pending) return;
        this.pending.delete(message.id);
        if (message.error) pending.reject(new Error(`${pending.method}: ${message.error.message}`));
        else pending.resolve(message.result);
        return;
      }
      const handlers = this.listeners.get(message.method) || [];
      for (const handler of handlers) handler(message.params, message.sessionId);
    });
  }
  on(method, handler) {
    if (!this.listeners.has(method)) this.listeners.set(method, []);
    this.listeners.get(method).push(handler);
  }
  send(method, params = {}, sessionId = undefined) {
    const id = this.nextId++;
    const payload = { id, method, params };
    if (sessionId) payload.sessionId = sessionId;
    return new Promise((resolve, reject) => {
      this.pending.set(id, { resolve, reject, method });
      this.ws.send(JSON.stringify(payload));
    });
  }
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

async function waitForFile(filePath, timeoutMs = 20000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    if (fs.existsSync(filePath) && fs.statSync(filePath).size > 0) return;
    await sleep(100);
  }
  throw new Error(`Timed out waiting for ${filePath}`);
}

async function connectBrowser(wsUrl) {
  const ws = new WebSocket(wsUrl);
  await new Promise((resolve, reject) => {
    ws.addEventListener("open", resolve, { once: true });
    ws.addEventListener("error", (event) => reject(new Error(`WebSocket error: ${event.message || "unknown"}`)), { once: true });
  });
  return new Cdp(ws);
}

function locateQuoteScript(quoteLiteral) {
  return `(() => {
    const state = window.__rd05Demo;
    const layer = state.pageRoot;
    const quote = ${quoteLiteral};
    const nodes = [];
    const walk = (node) => {
      if (node.nodeType === 3) { nodes.push(node); return; }
      for (const child of node.childNodes || []) walk(child);
    };
    walk(layer);
    let text = "";
    const entries = [];
    for (const node of nodes) {
      entries.push({ node, start: text.length, end: text.length + node.data.length });
      text += node.data;
    }
    const index = text.indexOf(quote);
    if (index < 0) return { error: "quote not found", textLength: text.length, sample: text.slice(0, 160) };
    const endIndex = index + quote.length;
    const startEntry = entries.find((entry) => entry.end > index);
    const endEntry = entries.find((entry) => entry.end >= endIndex);
    if (!startEntry || !endEntry) return { error: "range entry not found" };
    const range = document.createRange();
    range.setStart(startEntry.node, index - startEntry.start);
    range.setEnd(endEntry.node, endIndex - endEntry.start);
    const rects = Array.from(range.getClientRects())
      .filter((rect) => rect.width > 0 && rect.height > 0)
      .map((rect) => ({ left: rect.left, top: rect.top, right: rect.right, bottom: rect.bottom, width: rect.width, height: rect.height }));
    const layerRect = layer.getBoundingClientRect();
    return {
      quote,
      start: index,
      end: endIndex,
      textLength: text.length,
      rects,
      layerRect: { left: layerRect.left, top: layerRect.top },
      textSlice: text.slice(index, endIndex),
    };
  })()`;
}

function selectQuoteScript(quoteLiteral) {
  return `(() => {
    const state = window.__rd05Demo;
    const layer = state.pageRoot;
    const quote = ${quoteLiteral};
    const nodes = [];
    const walk = (node) => {
      if (node.nodeType === 3) { nodes.push(node); return; }
      for (const child of node.childNodes || []) walk(child);
    };
    walk(layer);
    let text = "";
    const entries = [];
    for (const node of nodes) {
      entries.push({ node, start: text.length, end: text.length + node.data.length });
      text += node.data;
    }
    const index = text.indexOf(quote);
    if (index < 0) return { error: "quote not found" };
    const endIndex = index + quote.length;
    const startEntry = entries.find((entry) => entry.end > index);
    const endEntry = entries.find((entry) => entry.end >= endIndex);
    if (!startEntry || !endEntry) return { error: "range entry not found" };
    const range = document.createRange();
    range.setStart(startEntry.node, index - startEntry.start);
    range.setEnd(endEntry.node, endIndex - endEntry.start);
    const sel = window.getSelection();
    sel.removeAllRanges();
    sel.addRange(range);
    document.dispatchEvent(new Event("selectionchange"));
    return { selected: sel.toString(), start: index, end: endIndex };
  })()`;
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  if (!args.fixture) throw new Error("Usage: node run-browser-test.mjs --out <dir> --fixture <rd01_fixture.pdf> [--truth <truth.json>] [--other-book <pdf>]");
  const fixturePdf = path.resolve(args.fixture);
  if (!fs.existsSync(fixturePdf)) throw new Error(`Fixture not found: ${fixturePdf}`);
  const truthPath = path.resolve(args.truth || path.join(path.dirname(fixturePdf), "truth.json"));
  const truth = JSON.parse(fs.readFileSync(truthPath, "utf8"));
  const targetQuote = truth.target?.anchor?.quote || truth.repeated?.quote;
  if (!targetQuote) throw new Error("Truth fixture did not provide target quote text");
  const otherBook = path.resolve(args["other-book"] || path.join(READING_ROOT, "source/selftest/fixtures/other-book.pdf"));
  if (!fs.existsSync(otherBook)) throw new Error(`Other book not found: ${otherBook}`);
  const outDir = path.resolve(args.out || fs.mkdtempSync(path.join(os.tmpdir(), "rd05-selftest-")));
  const framesDir = path.join(outDir, "frames");
  fs.mkdirSync(framesDir, { recursive: true });

  const browserPath = findBrowser();
  const { server, requests, origin } = await startServer();
  const profileDir = path.join(outDir, `browser-profile-${process.pid}-${Date.now()}`);
  fs.mkdirSync(profileDir, { recursive: true });

  const browser = spawn(
    browserPath,
    [
      "--headless=new",
      "--disable-gpu",
      "--no-first-run",
      "--no-default-browser-check",
      "--disable-background-networking",
      "--disable-component-update",
      "--disable-sync",
      "--disable-extensions",
      "--disable-default-apps",
      "--disable-domain-reliability",
      "--metrics-recording-only",
      `--user-data-dir=${profileDir}`,
      "--remote-debugging-port=0",
      "--window-size=1280,1000",
      "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
      "about:blank",
    ],
    { stdio: "ignore" },
  );

  const checks = [];
  const notes = {};
  const networkUrls = [];
  const pageErrors = [];
  const frames = [];
  let videoStart = 0;
  let capturePromise = null;
  let captureTimer = null;
  let ws = null;
  let cdp = null;
  let sessionId = null;

  const check = (name, condition, expected, actual) => {
    checks.push({ name, pass: Boolean(condition), expected, actual });
  };

  try {
    await waitForFile(path.join(profileDir, "DevToolsActivePort"));
    const [debugPort, browserPathPart] = fs
      .readFileSync(path.join(profileDir, "DevToolsActivePort"), "utf8")
      .trim()
      .split(/\r?\n/);
    cdp = await connectBrowser(`ws://127.0.0.1:${debugPort}${browserPathPart}`);

    const { targetId } = await cdp.send("Target.createTarget", { url: "about:blank" });
    ({ sessionId } = await cdp.send("Target.attachToTarget", { targetId, flatten: true }));
    const send = (method, params = {}) => cdp.send(method, params, sessionId);

    cdp.on("Network.requestWillBeSent", (params, eventSession) => {
      if (eventSession === sessionId) networkUrls.push(params.request.url);
    });
    cdp.on("Runtime.exceptionThrown", (params, eventSession) => {
      if (eventSession === sessionId) {
        pageErrors.push(params.exceptionDetails?.exception?.description || params.exceptionDetails?.text || "page exception");
      }
    });

    await send("Page.enable");
    await send("Runtime.enable");
    await send("Network.enable");
    await send("DOM.enable");

    const evaluate = async (expression) => {
      const result = await send("Runtime.evaluate", {
        expression,
        awaitPromise: true,
        returnByValue: true,
        userGesture: true,
      });
      if (result.exceptionDetails) {
        throw new Error(`Eval failed: ${result.exceptionDetails.exception?.description || result.exceptionDetails.text}`);
      }
      return result.result?.value;
    };

    const waitFor = async (expression, timeoutMs = 20000) => {
      const deadline = Date.now() + timeoutMs;
      let lastError = null;
      while (Date.now() < deadline) {
        try {
          if (await evaluate(`Boolean(${expression})`)) return;
        } catch (error) {
          lastError = error;
        }
        await sleep(60);
      }
      throw new Error(`Timed out waiting for ${expression}${lastError ? ` (${lastError.message})` : ""}`);
    };

    const clickAt = async (x, y) => {
      await send("Input.dispatchMouseEvent", { type: "mouseMoved", x, y });
      await send("Input.dispatchMouseEvent", { type: "mousePressed", x, y, button: "left", buttons: 1, clickCount: 1 });
      await send("Input.dispatchMouseEvent", { type: "mouseReleased", x, y, button: "left", buttons: 0, clickCount: 1 });
    };

    const clickButton = async (selector) => {
      const rect = await evaluate(`(() => {
        const el = document.querySelector(${JSON.stringify(selector)});
        if (!el) return null;
        const r = el.getBoundingClientRect();
        return { x: r.left + r.width / 2, y: r.top + r.height / 2, width: r.width, height: r.height };
      })()`);
      if (!rect || !(rect.width > 0) || !(rect.height > 0)) throw new Error(`Button not visible: ${selector}`);
      await clickAt(rect.x, rect.y);
    };

    const startCapture = () => {
      videoStart = Date.now();
      const tick = async () => {
        if (!cdp || capturePromise) return;
        capturePromise = (async () => {
          try {
            const shot = await send("Page.captureScreenshot", { format: "jpeg", quality: 72 });
            frames.push({ time: Date.now() - videoStart, data: shot.data });
          } catch {
            // Ignore a frame dropped during navigation.
          } finally {
            capturePromise = null;
          }
        })();
      };
      captureTimer = setInterval(tick, 180);
      return tick();
    };

    const stopCapture = async () => {
      if (captureTimer) clearInterval(captureTimer);
      captureTimer = null;
      if (capturePromise) await capturePromise;
    };

    const getEvents = () => evaluate("window.__rd05Demo ? window.__rd05Demo.events : []");

    await send("Page.navigate", { url: `${origin}/view/selftest/demo.html` });
    await waitFor('document.readyState === "complete" && !!window.__rd05Demo');
    await sleep(250);
    startCapture();

    const initialUi = await evaluate(`(() => {
      const q = document.querySelector("[data-rd05-question]");
      const b = document.querySelector("[data-rd05-ask]");
      return { q: q?.value || "", b: b?.textContent || "", ui: !!document.querySelector("[data-rd05-ui]"), events: window.__rd05Demo.events };
    })()`);
    check(
      "mountReader creates Ask button with non-empty Chinese default question and emits nothing yet",
      initialUi.ui && initialUi.b === "讲这段" && /[\u4e00-\u9fff]/.test(initialUi.q) && initialUi.q.trim().length > 0 && initialUi.events.length === 0,
      { ui: true, button: "讲这段", defaultQuestionNonEmptyChinese: true, events: 0 },
      initialUi,
    );

    // Pick the RD01 generated fixture through a real file input.
    const { root } = await send("DOM.getDocument", { depth: 1 });
    const { nodeId: pickerNodeId } = await send("DOM.querySelector", { nodeId: root.nodeId, selector: "#picker" });
    await send("DOM.setFileInputFiles", { files: [fixturePdf], nodeId: pickerNodeId });
    await waitFor("window.__rd05Demo.settled === true && !!window.__rd05Demo.session && window.__rd05Demo.page === 1");
    await sleep(400);
    const page1Info = await evaluate(`(() => {
      const s = window.__rd05Demo;
      return {
        pageCount: s.session.pageCount,
        page: s.pageRoot.getAttribute("data-page"),
        docId: s.session.docId,
        revision: s.session.revision,
        hasTextLayer: !!s.pageRoot.classList.contains("textLayer"),
        readerRegions: document.querySelectorAll("[data-rd02-region]").length,
      };
    })()`);
    check(
      "RD01 fixture opens via real file input and renders RD02 text layer on page 1",
      page1Info.pageCount === 2 && page1Info.page === "1" && page1Info.hasTextLayer && page1Info.readerRegions === 1,
      { pageCount: 2, page: "1", textLayer: true, regions: 1 },
      page1Info,
    );

    // No selection: pressing Ask must not emit onAsk.
    await clickButton("[data-rd05-ask]");
    await sleep(250);
    const noSelectionEvents = await getEvents();
    check(
      "pressing 讲这段 with no selection emits no onAsk/Target/Cancel",
      noSelectionEvents.length === 0,
      { events: 0 },
      noSelectionEvents,
    );

    // Turn to page 2 using the page control.
    await clickButton("#next");
    await waitFor("window.__rd05Demo.page === 2 && window.__rd05Demo.pageRoot && window.__rd05Demo.pageRoot.getAttribute('data-page') === '2'");
    await sleep(450);

    // Metadata completion: mountReader should fill doc/version attrs on the text layer.
    const metaBefore = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const layer = s.pageRoot;
      layer.removeAttribute("data-doc-id");
      layer.removeAttribute("data-revision");
      return { doc: layer.getAttribute("data-doc-id"), revision: layer.getAttribute("data-revision"), expectedDoc: s.session.docId, expectedRevision: s.session.revision };
    })()`);
    await sleep(250);
    const metaAfter = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const layer = s.pageRoot;
      return {
        doc: layer.getAttribute("data-doc-id"),
        revision: layer.getAttribute("data-revision"),
        page: layer.getAttribute("data-page"),
        expectedDoc: s.session.docId,
        expectedRevision: s.session.revision,
        textContentLength: layer.textContent.length,
      };
    })()`);
    check(
      "RD05 restores text-layer data-doc-id/data-revision from page/region metadata",
      metaBefore.doc === null &&
        metaBefore.revision === null &&
        metaAfter.doc === metaAfter.expectedDoc &&
        metaAfter.revision === metaAfter.expectedRevision &&
        metaAfter.page === "2",
      { docId: metaAfter.expectedDoc, revision: metaAfter.expectedRevision, page: "2" },
      { before: metaBefore, after: metaAfter },
    );

    // Ensure the target line is inside the scrolled region before real mouse drag.
    let targetInfo = await evaluate(locateQuoteScript(JSON.stringify(targetQuote)));
    if (targetInfo.error) throw new Error(`locate target failed: ${JSON.stringify(targetInfo)}`);
    const adjust = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const region = document.querySelector("[data-rd02-region]");
      const rect = region.getBoundingClientRect();
      const info = ${locateQuoteScript(JSON.stringify(targetQuote))};
      if (!info.rects || !info.rects.length) return { moved: false };
      const top = Math.min(...info.rects.map((r) => r.top));
      const bottom = Math.max(...info.rects.map((r) => r.bottom));
      if (top < rect.top + 10 || bottom > rect.bottom - 10) {
        const delta = top - (rect.top + 70);
        region.scrollTop += delta;
        return { moved: true, delta, scrollTop: region.scrollTop };
      }
      return { moved: false, scrollTop: region.scrollTop };
    })()`);
    if (adjust.moved) {
      await sleep(250);
      targetInfo = await evaluate(locateQuoteScript(JSON.stringify(targetQuote)));
    }
    await evaluate(`document.querySelector('[data-rd02-region]').scrollIntoView({ block: 'nearest' }); true`);
    await sleep(120);
    targetInfo = await evaluate(locateQuoteScript(JSON.stringify(targetQuote)));
    const targetRect = {
      left: Math.min(...targetInfo.rects.map((r) => r.left)),
      right: Math.max(...targetInfo.rects.map((r) => r.right)),
      top: Math.min(...targetInfo.rects.map((r) => r.top)),
      bottom: Math.max(...targetInfo.rects.map((r) => r.bottom)),
    };
    const dragY = (targetRect.top + targetRect.bottom) / 2;
    const dragX1 = targetRect.left + 0.8;
    const dragX2 = targetRect.right - 0.8;
    await send("Input.dispatchMouseEvent", { type: "mouseMoved", x: dragX1, y: dragY });
    await send("Input.dispatchMouseEvent", { type: "mousePressed", x: dragX1, y: dragY, button: "left", buttons: 1, clickCount: 1 });
    for (let i = 1; i <= 16; i += 1) {
      await send("Input.dispatchMouseEvent", {
        type: "mouseMoved",
        x: dragX1 + ((dragX2 - dragX1) * i) / 16,
        y: dragY,
        button: "left",
        buttons: 1,
      });
      await sleep(16);
    }
    await send("Input.dispatchMouseEvent", { type: "mouseReleased", x: dragX2, y: dragY, button: "left", buttons: 0, clickCount: 1 });
    await sleep(350);
    const selectionState = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const sel = window.getSelection();
      const overlays = s.pageRoot.querySelectorAll("[data-rd05-overlay]");
      const highlights = s.pageRoot.querySelectorAll("[data-rd05-highlight]");
      const ui = document.querySelector("[data-rd05-ui]");
      return {
        selectedText: sel ? sel.toString() : "",
        overlayCount: overlays.length,
        overlayVisible: overlays[0] ? overlays[0].getAttribute("data-visible") : null,
        highlightCount: highlights.length,
        status: ui?.querySelector("[data-rd05-status]")?.textContent || "",
        ariaDisabled: ui?.querySelector("[data-rd05-ask]")?.getAttribute("aria-disabled"),
        textContentLength: s.pageRoot.textContent.length,
        events: s.events.length,
      };
    })()`);
    notes.selection = {
      selectedText: selectionState.selectedText,
      targetQuote,
      targetInfo: { start: targetInfo.start, end: targetInfo.end, textLength: targetInfo.textLength, rects: targetInfo.rects },
    };
    check(
      "real mouse drag selects second-page repeated sentence; no onAsk while dragging; highlight overlay shown",
      selectionState.selectedText === targetQuote &&
        selectionState.events === 0 &&
        selectionState.overlayCount >= 1 &&
        selectionState.overlayVisible === "true" &&
        selectionState.highlightCount > 0 &&
        selectionState.ariaDisabled === "false" &&
        selectionState.textContentLength === targetInfo.textLength,
      { selectedText: targetQuote, events: 0, highlightVisible: true, textUnchanged: true },
      selectionState,
    );

    // Click the explicit Ask button.
    await clickButton("[data-rd05-ask]");
    await sleep(350);
    const askState = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const asks = s.events.filter((event) => event.type === "ask");
      const targets = s.events.filter((event) => event.type === "target");
      const cancels = s.events.filter((event) => event.type === "cancel");
      const ask = asks[asks.length - 1] || null;
      const target = targets[targets.length - 1] || null;
      const layer = s.pageRoot;
      return {
        askCount: asks.length,
        targetCount: targets.length,
        cancelCount: cancels.length,
        ask,
        target,
        anchorMatchesDom: ask ? layer.textContent.slice(ask.anchor.start, ask.anchor.end) === ask.anchor.quote : false,
        askMatchesMeta: ask ? ask.anchor.docId === s.session.docId && ask.anchor.revision === s.session.revision && ask.anchor.page === 2 : false,
      };
    })()`);
    notes.firstAsk = askState;
    check(
      "only explicit 讲这段 click emits Ask with real DOM UTF-16 Anchor, unique requestId and default Chinese question",
      askState.askCount === 1 &&
        askState.cancelCount === 0 &&
        askState.ask &&
        typeof askState.ask.requestId === "string" &&
        askState.ask.requestId.length > 0 &&
        askState.ask.anchor.page === 2 &&
        askState.ask.anchor.start > 0 &&
        askState.ask.anchor.quote === targetQuote &&
        askState.ask.anchor.start === targetInfo.start &&
        askState.ask.anchor.end === targetInfo.end &&
        askState.anchorMatchesDom &&
        askState.askMatchesMeta &&
        typeof askState.ask.question === "string" &&
        askState.ask.question.trim().length > 0 &&
        /[\u4e00-\u9fff]/.test(askState.ask.question),
      {
        asks: 1,
        cancels: 0,
        page: 2,
        quote: targetQuote,
        startMatchesActualTextContent: targetInfo.start,
        questionNonEmptyChinese: true,
      },
      askState,
    );

    const geometryCheck = await evaluate(`(async () => {
      const s = window.__rd05Demo;
      const asks = s.events.filter((event) => event.type === "ask");
      const targets = s.events.filter((event) => event.type === "target");
      const ask = asks[asks.length - 1];
      const target = targets[targets.length - 1];
      const { resolveAnchor } = await import("/anchor/index.mjs");
      const { project } = await import("/geometry/index.mjs");
      const range = resolveAnchor(s.pageRoot, ask.anchor);
      if (!range) return { error: "resolveAnchor failed" };
      const rects = Array.from(range.getClientRects());
      const viewport = s.getViewport();
      const expected = project(rects, viewport);
      const close = (a, b) => a && b && a.x === b.x && a.y === b.y && a.width === b.width && a.height === b.height;
      const closePoint = (a, b) => a && b && a.x === b.x && a.y === b.y;
      return {
        visible: target.visible,
        frame: target.frame,
        sameRequest: target.requestId === ask.requestId,
        sameMeta: target.docId === ask.anchor.docId && target.revision === ask.anchor.revision && target.page === 2,
        boxMatchesRD04: close(target.box, expected.box),
        pointMatchesRD04: closePoint(target.point, expected.point),
        expected,
        target,
      };
    })()`);
    notes.initialGeometry = geometryCheck;
    check(
      "initial Target matches RD04 project() over real Range DOMRectList and uses Ask requestId/frame 1",
      geometryCheck.visible === true &&
        geometryCheck.frame === 1 &&
        geometryCheck.sameRequest &&
        geometryCheck.sameMeta &&
        geometryCheck.boxMatchesRD04 &&
        geometryCheck.pointMatchesRD04,
      { visible: true, frame: 1, sameRequest: true, boxMatchesRD04: true, pointMatchesRD04: true },
      geometryCheck,
    );

    const initialTarget = askState.target;
    const initialAskId = askState.ask.requestId;

    // Scroll target out of the viewport: only onTarget updates, visible false/null box/point, highlight hidden.
    const scrollInfo = await evaluate(`(() => {
      const region = document.querySelector("[data-rd02-region]");
      const before = region.scrollTop;
      region.scrollTop = region.scrollHeight;
      return { before, after: region.scrollTop, scrollHeight: region.scrollHeight, clientHeight: region.clientHeight };
    })()`);
    await sleep(450);
    const outState = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const targets = s.events.filter((event) => event.type === "target");
      const askCount = s.events.filter((event) => event.type === "ask").length;
      const cancelCount = s.events.filter((event) => event.type === "cancel").length;
      const overlay = s.pageRoot.querySelector("[data-rd05-overlay]");
      return {
        askCount,
        cancelCount,
        last: targets[targets.length - 1],
        overlayVisible: overlay ? overlay.getAttribute("data-visible") : null,
        overlayDisplay: overlay ? overlay.style.display : null,
        highlightCount: s.pageRoot.querySelectorAll("[data-rd05-highlight]").length,
      };
    })()`);
    notes.scrollOut = { scroll: scrollInfo, state: outState };
    check(
      "scrolling out of viewport hides highlight and emits only onTarget(visible=false, box=null, point=null)",
      outState.askCount === 1 &&
        outState.cancelCount === 0 &&
        outState.last &&
        outState.last.requestId === initialAskId &&
        outState.last.visible === false &&
        outState.last.box === null &&
        outState.last.point === null &&
        outState.last.frame > initialTarget.frame &&
        outState.overlayVisible === "false" &&
        outState.highlightCount === 0,
      { askCount: 1, cancelCount: 0, visible: false, box: null, point: null, highlightHidden: true },
      outState,
    );

    // Scroll back: same anchor/target restored with incremented frame, no new Ask.
    await evaluate(`(() => { const region = document.querySelector('[data-rd02-region]'); region.scrollTop = ${Number(scrollInfo.before)}; return region.scrollTop; })()`);
    await sleep(450);
    const backState = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const targets = s.events.filter((event) => event.type === "target");
      const overlay = s.pageRoot.querySelector("[data-rd05-overlay]");
      return {
        askCount: s.events.filter((event) => event.type === "ask").length,
        cancelCount: s.events.filter((event) => event.type === "cancel").length,
        last: targets[targets.length - 1],
        overlayVisible: overlay ? overlay.getAttribute("data-visible") : null,
        highlightCount: s.pageRoot.querySelectorAll("[data-rd05-highlight]").length,
      };
    })()`);
    notes.scrollBack = backState;
    check(
      "returning to the page restores same location/highlight with incremented frame and no new Ask",
      backState.askCount === 1 &&
        backState.cancelCount === 0 &&
        backState.last &&
        backState.last.requestId === initialAskId &&
        backState.last.visible === true &&
        backState.last.frame > outState.last.frame &&
        backState.last.box &&
        backState.last.point &&
        JSON.stringify(backState.last.box) === JSON.stringify(initialTarget.box) &&
        JSON.stringify(backState.last.point) === JSON.stringify(initialTarget.point) &&
        backState.overlayVisible === "true" &&
        backState.highlightCount > 0,
      { sameBox: true, samePoint: true, visible: true, newFrame: ">", askCount: 1 },
      backState,
    );

    // Zoom/scale change via injected viewport + resize: only onTarget should update.
    const zoomState = await evaluate(`(async () => {
      const s = window.__rd05Demo;
      const previous = s.getViewport();
      s.setViewport({ scale: 1.5, origin: { x: -320, y: -180 } });
      s.dispatchResize();
      await new Promise((resolve) => setTimeout(resolve, 80));
      const targets = s.events.filter((event) => event.type === "target");
      const last = targets[targets.length - 1];
      const asks = s.events.filter((event) => event.type === "ask");
      const { resolveAnchor } = await import("/anchor/index.mjs");
      const { project } = await import("/geometry/index.mjs");
      const range = resolveAnchor(s.pageRoot, asks[asks.length - 1].anchor);
      const expected = range ? project(Array.from(range.getClientRects()), s.getViewport()) : null;
      return {
        previousScale: previous.scale,
        nextViewport: s.getViewport(),
        askCount: asks.length,
        cancelCount: s.events.filter((event) => event.type === "cancel").length,
        last,
        expected,
        matches: Boolean(expected && last && expected.visible === last.visible && expected.box && last.box && expected.point && last.point && expected.box.x === last.box.x && expected.box.y === last.box.y && expected.point.x === last.point.x && expected.point.y === last.point.y),
        highlightCount: s.pageRoot.querySelectorAll("[data-rd05-highlight]").length,
      };
    })()`);
    notes.zoom = zoomState;
    check(
      "changing scale/origin and dispatching resize updates Target through RD04 with no new Ask/Cancel",
      zoomState.previousScale === 1 &&
        zoomState.nextViewport.scale === 1.5 &&
        zoomState.askCount === 1 &&
        zoomState.cancelCount === 0 &&
        zoomState.last &&
        zoomState.last.visible === true &&
        zoomState.last.frame > backState.last.frame &&
        zoomState.matches &&
        zoomState.highlightCount > 0,
      { scale: 1.5, matchesRD04: true, askCount: 1, cancelCount: 0 },
      zoomState,
    );

    // Same-book page turn: pause target (hidden) and resume on return with continuity.
    await clickButton("#prev");
    await waitFor("window.__rd05Demo.page === 1 && window.__rd05Demo.pageRoot && window.__rd05Demo.pageRoot.getAttribute('data-page') === '1' && window.__rd05Demo.pageRoot.isConnected");
    await sleep(450);
    const pageTurnAway = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const asks = s.events.filter((event) => event.type === "ask");
      const targets = s.events.filter((event) => event.type === "target");
      const cancels = s.events.filter((event) => event.type === "cancel");
      const last = targets[targets.length - 1];
      const ui = document.querySelector("[data-rd05-ui]");
      return {
        currentPage: s.pageRoot.getAttribute("data-page"),
        askCount: asks.length,
        cancelCount: cancels.length,
        last,
        highlightCount: document.querySelectorAll("[data-rd05-highlight]").length,
        status: ui?.querySelector("[data-rd05-status]")?.textContent || "",
      };
    })()`);
    notes.pageTurnAway = pageTurnAway;
    check(
      "same-book page turn sends one hidden Target for old page, no new Ask/Cancel, and hides highlight",
      pageTurnAway.currentPage === "1" &&
        pageTurnAway.askCount === 1 &&
        pageTurnAway.cancelCount === 0 &&
        pageTurnAway.last &&
        pageTurnAway.last.requestId === initialAskId &&
        pageTurnAway.last.page === 2 &&
        pageTurnAway.last.visible === false &&
        pageTurnAway.last.box === null &&
        pageTurnAway.last.point === null &&
        pageTurnAway.last.frame === zoomState.last.frame + 1 &&
        pageTurnAway.highlightCount === 0,
      { currentPage: "1", askCount: 1, cancelCount: 0, visible: false, frame: zoomState.last.frame + 1, highlightCount: 0 },
      pageTurnAway,
    );

    await clickButton("#next");
    await waitFor("window.__rd05Demo.page === 2 && window.__rd05Demo.pageRoot && window.__rd05Demo.pageRoot.getAttribute('data-page') === '2' && window.__rd05Demo.pageRoot.isConnected");
    await sleep(500);
    const pageTurnBack = await evaluate(`(async () => {
      const s = window.__rd05Demo;
      const asks = s.events.filter((event) => event.type === "ask");
      const targets = s.events.filter((event) => event.type === "target");
      const cancels = s.events.filter((event) => event.type === "cancel");
      const last = targets[targets.length - 1];
      const ui = document.querySelector("[data-rd05-ui]");
      const { resolveAnchor } = await import("/anchor/index.mjs");
      const { project } = await import("/geometry/index.mjs");
      const ask = asks[asks.length - 1];
      const range = resolveAnchor(s.pageRoot, ask.anchor);
      const expected = range ? project(Array.from(range.getClientRects()), s.getViewport()) : null;
      const matches = Boolean(
        expected && expected.visible && last && last.visible && expected.box && last.box && expected.point && last.point &&
        expected.box.x === last.box.x && expected.box.y === last.box.y &&
        expected.box.width === last.box.width && expected.box.height === last.box.height &&
        expected.point.x === last.point.x && expected.point.y === last.point.y
      );
      const overlay = s.pageRoot.querySelector("[data-rd05-overlay]");
      return {
        currentPage: s.pageRoot.getAttribute("data-page"),
        askCount: asks.length,
        cancelCount: cancels.length,
        last,
        sameRequest: last ? last.requestId === ask.requestId : false,
        matchesRD04: matches,
        textStillContains: s.pageRoot.textContent.slice(ask.anchor.start, ask.anchor.end) === ask.anchor.quote,
        highlightCount: s.pageRoot.querySelectorAll("[data-rd05-highlight]").length,
        overlayVisible: overlay ? overlay.getAttribute("data-visible") : null,
        status: ui?.querySelector("[data-rd05-status]")?.textContent || "",
      };
    })()`);
    notes.pageTurnBack = pageTurnBack;
    check(
      "returning to original page resumes same requestId/highlight/anchor with next continuous frame and no new Ask/Cancel",
      pageTurnBack.currentPage === "2" &&
        pageTurnBack.askCount === 1 &&
        pageTurnBack.cancelCount === 0 &&
        pageTurnBack.last &&
        pageTurnBack.sameRequest &&
        pageTurnBack.last.visible === true &&
        pageTurnBack.last.page === 2 &&
        pageTurnBack.last.frame === pageTurnAway.last.frame + 1 &&
        pageTurnBack.matchesRD04 &&
        pageTurnBack.textStillContains &&
        pageTurnBack.highlightCount > 0 &&
        pageTurnBack.overlayVisible === "true",
      { currentPage: "2", sameRequest: true, visible: true, frame: pageTurnAway.last.frame + 1, noNewAsk: true, noCancel: true, matchesRD04: true },
      pageTurnBack,
    );

    // Same book/page whose text can no longer verify the anchor must invalidate, not revive.
    const textMutation = await evaluate(`(async () => {
      const s = window.__rd05Demo;
      const asks = s.events.filter((event) => event.type === "ask");
      const anchor = asks[asks.length - 1].anchor;
      const layer = s.pageRoot;
      const nodes = [];
      const walk = (node) => { if (node.nodeType === 3) { nodes.push(node); return; } for (const c of node.childNodes || []) walk(c); };
      walk(layer);
      let cursor = 0;
      let changed = false;
      for (const node of nodes) {
        const len = node.data.length;
        if (cursor + len > anchor.start && cursor < anchor.end) {
          const pos = Math.max(0, anchor.start - cursor);
          const ch = node.data.slice(pos, pos + 1);
          node.data = node.data.slice(0, pos) + (ch === "改" ? "变" : "改") + node.data.slice(pos + 1);
          changed = true;
          break;
        }
        cursor += len;
      }
      await new Promise((resolve) => setTimeout(resolve, 180));
      const cancels = s.events.filter((event) => event.type === "cancel");
      const eventsAt = s.events.length;
      window.dispatchEvent(new Event("resize"));
      await new Promise((resolve) => setTimeout(resolve, 100));
      return {
        changed,
        cancelCount: cancels.length,
        cancelledIds: cancels.map((event) => event.requestId),
        eventsAt,
        eventsAfterExtra: s.events.length,
        highlightCount: document.querySelectorAll("[data-rd05-highlight]").length,
        overlayCount: document.querySelectorAll("[data-rd05-overlay]").length,
        status: document.querySelector("[data-rd05-ui] [data-rd05-status]")?.textContent || "",
      };
    })()`);
    notes.textMutation = textMutation;
    check(
      "same-book same-page changed text cancels active request once, clears highlight, and cannot revive",
      textMutation.changed &&
        textMutation.cancelCount === 1 &&
        textMutation.cancelledIds[0] === initialAskId &&
        textMutation.eventsAfterExtra === textMutation.eventsAt &&
        textMutation.highlightCount === 0 &&
        textMutation.overlayCount === 0 &&
        textMutation.status === "未选择原文",
      { changed: true, cancelCount: 1, cancelRequestId: initialAskId, noRevive: true },
      textMutation,
    );

    // Reopen RD01 for the book-change cancellation check (second Ask).
    await evaluate("document.getElementById('picker').value = ''");
    await sleep(30);
    await send("DOM.setFileInputFiles", { files: [fixturePdf], nodeId: pickerNodeId });
    await waitFor("window.__rd05Demo.seq === 2 && window.__rd05Demo.settled === true && !!window.__rd05Demo.session && !!window.__rd05Demo.pageRoot && window.__rd05Demo.pageRoot.isConnected");
    await sleep(400);
    await clickButton("#next");
    await waitFor("window.__rd05Demo.page === 2 && window.__rd05Demo.pageRoot && window.__rd05Demo.pageRoot.getAttribute('data-page') === '2' && window.__rd05Demo.pageRoot.isConnected");
    await sleep(400);
    const selectForBookChange = await evaluate(selectQuoteScript(JSON.stringify(targetQuote)));
    await sleep(250);
    await clickButton("[data-rd05-ask]");
    await sleep(300);
    const request2 = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const asks = s.events.filter((event) => event.type === "ask");
      return { askCount: asks.length, last: asks[asks.length - 1], docId: s.session.docId };
    })()`);
    check(
      "second Ask after reopening gets a new requestId and valid anchor/highlight",
      selectForBookChange.selected === targetQuote &&
        request2.askCount === 2 &&
        request2.last &&
        request2.last.requestId !== initialAskId &&
        request2.last.anchor.quote === targetQuote,
      { askCount: 2, newRequestId: true },
      { selectForBookChange, request2 },
    );

    // Book change: old page removed; active request must be cancelled once; no stale Ask/Target.
    const oldDocId = request2.docId;
    const request2Id = request2.last.requestId;
    const targetCountBeforeBookChange = await evaluate("window.__rd05Demo.events.filter((event) => event.type === 'target').length");
    await send("DOM.setFileInputFiles", { files: [otherBook], nodeId: pickerNodeId });
    await waitFor("window.__rd05Demo.seq === 3 && window.__rd05Demo.settled === true && !!window.__rd05Demo.session && !!window.__rd05Demo.pageRoot && window.__rd05Demo.pageRoot.isConnected");
    await sleep(500);
    const bookChange = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const asks = s.events.filter((event) => event.type === "ask");
      const cancels = s.events.filter((event) => event.type === "cancel");
      const targets = s.events.filter((event) => event.type === "target");
      const ui = document.querySelector("[data-rd05-ui]");
      return {
        askCount: asks.length,
        cancelCount: cancels.length,
        cancels,
        targetCount: targets.length,
        newDocId: s.session.docId,
        newPage: s.pageRoot.getAttribute("data-page"),
        newRegionCount: document.querySelectorAll("[data-rd02-region]").length,
        oldDocGone: s.session.docId !== ${JSON.stringify(oldDocId)},
        highlightCount: document.querySelectorAll("[data-rd05-highlight]").length,
        overlayCount: document.querySelectorAll("[data-rd05-overlay]").length,
        status: ui?.querySelector("[data-rd05-status]")?.textContent || "",
        ariaDisabled: ui?.querySelector("[data-rd05-ask]")?.getAttribute("aria-disabled"),
      };
    })()`);
    notes.bookChange = bookChange;
    check(
      "changing book cancels the active request once, clears highlight, and emits no stale target",
      bookChange.oldDocGone &&
        bookChange.newRegionCount === 1 &&
        bookChange.newPage === "1" &&
        bookChange.askCount === 2 &&
        bookChange.cancelCount === 2 &&
        bookChange.cancels[0].requestId === initialAskId &&
        bookChange.cancels[1].requestId === request2Id &&
        bookChange.targetCount === targetCountBeforeBookChange &&
        bookChange.highlightCount === 0 &&
        bookChange.overlayCount === 0 &&
        bookChange.status === "未选择原文" &&
        bookChange.ariaDisabled === "true",
      {
        askCount: 2,
        cancelCount: 2,
        cancelRequestId: request2Id,
        noNewTargetAfterCancel: true,
        highlightCount: 0,
        status: "未选择原文",
      },
      bookChange,
    );

    // Press Ask with no selection in the new book: no new Ask.
    await clickButton("[data-rd05-ask]");
    await sleep(250);
    const noSelectionNewBook = await getEvents();
    check(
      "pressing 讲这段 in the new book with no selection emits no new Ask",
      noSelectionNewBook.filter((event) => event.type === "ask").length === 2,
      { askCount: 2 },
      { askCount: noSelectionNewBook.filter((event) => event.type === "ask").length },
    );

    // Reopen RD01, select text programmatically, Ask, then dispose: onCancel once and no further targets.
    await evaluate("document.getElementById('picker').value = ''");
    await sleep(30);
    await send("DOM.setFileInputFiles", { files: [fixturePdf], nodeId: pickerNodeId });
    await waitFor("window.__rd05Demo.seq === 4 && window.__rd05Demo.settled === true && !!window.__rd05Demo.session && !!window.__rd05Demo.pageRoot && window.__rd05Demo.pageRoot.isConnected");
    await sleep(450);
    const programmaticSelect = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const layer = s.pageRoot;
      const nodes = [];
      const walk = (node) => { if (node.nodeType === 3) { nodes.push(node); return; } for (const c of node.childNodes || []) walk(c); };
      walk(layer);
      const entry = nodes.find((n) => n.data.trim().length >= 6);
      if (!entry) return { error: "no text node" };
      const range = document.createRange();
      const text = entry.data;
      const start = Math.max(0, text.search(/[\\u4e00-\\u9fff]/));
      const end = Math.min(text.length, start + 12);
      range.setStart(entry, start);
      range.setEnd(entry, end);
      const sel = window.getSelection();
      sel.removeAllRanges();
      sel.addRange(range);
      document.dispatchEvent(new Event("selectionchange"));
      return { selected: range.toString(), start, end };
    })()`);
    await sleep(300);
    await clickButton("[data-rd05-ask]");
    await sleep(350);
    const secondAsk = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const asks = s.events.filter((event) => event.type === "ask");
      return { askCount: asks.length, last: asks[asks.length - 1], highlights: s.pageRoot.querySelectorAll("[data-rd05-highlight]").length };
    })()`);
    check(
      "third Ask after reopen gets another new requestId and valid anchor/highlight",
      programmaticSelect.selected &&
        programmaticSelect.selected.length > 0 &&
        secondAsk.askCount === 3 &&
        secondAsk.last &&
        secondAsk.last.requestId !== initialAskId &&
        secondAsk.last.requestId !== request2Id &&
        secondAsk.last.anchor.quote === programmaticSelect.selected &&
        secondAsk.highlights > 0,
      { askCount: 3, newRequestId: true, selected: programmaticSelect.selected },
      { programmaticSelect, secondAsk },
    );

    const disposeResult = await evaluate(`(() => {
      const s = window.__rd05Demo;
      const asks = s.events.filter((event) => event.type === "ask");
      const id = asks[asks.length - 1].requestId;
      s.disposeReader();
      s.disposeReader();
      const afterDispose = {
        ui: !!document.querySelector("[data-rd05-ui]"),
        overlays: document.querySelectorAll("[data-rd05-overlay]").length,
        highlights: document.querySelectorAll("[data-rd05-highlight]").length,
        cancels: s.events.filter((event) => event.type === "cancel"),
        eventCount: s.events.length,
      };
      window.dispatchEvent(new Event("resize"));
      const region = document.querySelector("[data-rd02-region]");
      if (region) region.dispatchEvent(new Event("scroll"));
      return { id, afterDispose, eventCountAfterEvents: s.events.length };
    })()`);
    await sleep(200);
    const afterDisposeLate = await evaluate("window.__rd05Demo.events.length");
    notes.dispose = { ...disposeResult, afterDisposeLate };
    check(
      "dispose cancels active requestId once, removes UI/highlight, and ignores late scroll/resize",
      disposeResult.afterDispose.ui === false &&
        disposeResult.afterDispose.overlays === 0 &&
        disposeResult.afterDispose.highlights === 0 &&
        disposeResult.afterDispose.cancels.filter((event) => event.requestId === disposeResult.id).length === 1 &&
        disposeResult.afterDispose.cancels.length === 3 &&
        disposeResult.eventCountAfterEvents === disposeResult.afterDispose.eventCount &&
        afterDisposeLate === disposeResult.afterDispose.eventCount,
      { uiRemoved: true, cancelIdOnce: true, cancelTotal: 3, lateEvents: 0 },
      { disposeResult, afterDisposeLate },
    );

    const externalNetwork = networkUrls.filter((url) => {
      if (url.startsWith(`${origin}/`)) return false;
      if (url.startsWith("data:") || url.startsWith("blob:")) return false;
      return true;
    });
    const fixtureRequests = requests.filter((r) => r.path.endsWith(".pdf"));
    check(
      "no external requests and fixture PDFs were selected via file input, not fetched over HTTP",
      externalNetwork.length === 0 && fixtureRequests.length === 0 && pageErrors.length === 0,
      { externalNetwork: 0, fixtureHttpRequests: 0, pageErrors: 0 },
      { externalNetwork, fixtureRequests, pageErrors },
    );

    const finalShot = await send("Page.captureScreenshot", { format: "png" });
    fs.writeFileSync(path.join(outDir, "rd05-final.png"), Buffer.from(finalShot.data, "base64"));

    await stopCapture();
    const events = await getEvents();
    notes.frames = frames.length;
    for (let i = 0; i < frames.length; i += 1) {
      fs.writeFileSync(path.join(framesDir, `frame-${String(i + 1).padStart(5, "0")}.jpg`), Buffer.from(frames[i].data, "base64"));
    }
    fs.writeFileSync(
      path.join(outDir, "frames.json"),
      JSON.stringify({ videoStart, times: frames.map((f) => f.time), frames: frames.length }, null, 2),
    );
    fs.writeFileSync(path.join(outDir, "events.json"), JSON.stringify(events, null, 2));
    fs.writeFileSync(path.join(outDir, "notes.json"), JSON.stringify(notes, null, 2));
  } catch (error) {
    checks.push({
      name: "test runner completed without infrastructure error",
      pass: false,
      expected: "no infrastructure exception",
      actual: error?.stack || String(error),
    });
  } finally {
    try {
      if (captureTimer) clearInterval(captureTimer);
      if (capturePromise) await capturePromise.catch(() => {});
    } catch {}
    try {
      if (cdp) await cdp.send("Browser.close");
    } catch {}
    try {
      if (ws) ws.close();
    } catch {}
    try {
      browser.kill();
    } catch {}
    await sleep(250);
    await new Promise((resolve) => server.close(resolve));
    try {
      fs.rmSync(profileDir, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
    } catch {}

    const summary = {
      task: "RD05",
      generatedAt: new Date().toISOString(),
      browser: browserPath,
      origin,
      offlineDnsRule: "MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
      total: checks.length,
      passed: checks.filter((c) => c.pass).length,
      failed: checks.filter((c) => !c.pass).length,
      checks,
      notes,
      requests,
      networkUrls: [...new Set(networkUrls)].sort(),
    };
    fs.mkdirSync(outDir, { recursive: true });
    fs.writeFileSync(path.join(outDir, "browser-test-results.json"), JSON.stringify(summary, null, 2));
    for (const c of checks) {
      console.log(`${c.pass ? "PASS" : "FAIL"} | ${c.name}`);
      if (!c.pass) console.log(`  expected: ${JSON.stringify(c.expected)}\\n  actual:   ${JSON.stringify(c.actual)}`);
    }
    console.log(`\\n${summary.passed}/${summary.total} checks passed. Results: ${path.join(outDir, "browser-test-results.json")}`);
    if (summary.failed > 0) process.exitCode = 1;
  }
}

main().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
