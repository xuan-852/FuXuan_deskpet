// RD02 self-test: drives a real Chromium (Edge) via CDP against the local demo page.
// No npm test dependency: uses Node >= 22 global WebSocket + a local static server.
// Run:
//   node frontend/reading/source/selftest/run-browser-test.mjs --out E:\FuXuanLab\scratch\20261222-rd02\evidence
// The browser is started with external DNS disabled; fixture PDFs enter only through
// <input type="file"> (CDP DOM.setFileInputFiles), never through an HTTP request.

import { spawn } from "node:child_process";
import fs from "node:fs";
import http from "node:http";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const SOURCE_ROOT = path.resolve(HERE, "..");
const FIXTURES = path.join(HERE, "fixtures");

function parseArgs(argv) {
  const out = { outDir: process.env.RD02_OUT_DIR || "" };
  for (let i = 0; i < argv.length; i += 1) {
    if (argv[i] === "--out" && argv[i + 1]) {
      out.outDir = argv[i + 1];
      i += 1;
    }
  }
  if (!out.outDir) {
    out.outDir = fs.mkdtempSync(path.join(os.tmpdir(), "rd02-selftest-"));
  }
  fs.mkdirSync(out.outDir, { recursive: true });
  return out;
}

function findBrowser() {
  const candidates = [
    process.env.RD02_BROWSER,
    "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe",
    "C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe",
    "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe",
    "C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe",
    "/usr/bin/microsoft-edge",
    "/usr/bin/google-chrome",
    "/usr/bin/chromium",
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
  ].filter(Boolean);
  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) return candidate;
  }
  throw new Error("No Edge/Chrome browser found. Set RD02_BROWSER to a Chromium executable.");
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
    const relative = path.normalize(pathname).replace(/^[/\\]+/, "");
    const full = path.resolve(SOURCE_ROOT, relative);
    const inside = full === SOURCE_ROOT || full.startsWith(SOURCE_ROOT + path.sep);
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

async function main() {
  const args = parseArgs(process.argv.slice(2));
  const browserPath = findBrowser();
  const { server, port, requests, origin } = await startServer();
  const profileDir = path.join(args.outDir, `browser-profile-${process.pid}-${Date.now()}`);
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
  let ws = null;
  let cdp = null;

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
    const { sessionId } = await cdp.send("Target.attachToTarget", { targetId, flatten: true });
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
        throw new Error(
          `Eval failed: ${result.exceptionDetails.exception?.description || result.exceptionDetails.text}`,
        );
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

    await send("Page.navigate", { url: `${origin}/selftest/demo.html` });
    await waitFor('document.readyState === "complete" && !!window.__rd02');
    check("demo page loads offline from local server", true, "complete + harness ready", "complete + harness ready");

    const { root } = await send("DOM.getDocument", { depth: 1 });
    const { nodeId: pickerNodeId } = await send("DOM.querySelector", {
      nodeId: root.nodeId,
      selector: "#picker",
    });
    check("explicit file picker exists", Number.isInteger(pickerNodeId) && pickerNodeId > 0, "input[type=file] node", pickerNodeId);

    const selectFile = async (filePath) => {
      const before = await evaluate("window.__rd02.seq");
      await send("DOM.setFileInputFiles", { files: [filePath], nodeId: pickerNodeId });
      await waitFor(`window.__rd02.seq === ${before + 1} && window.__rd02.settled === true`);
      return evaluate(`(() => {
        const s = window.__rd02;
        const root = document.getElementById("reader");
        return {
          error: s.error,
          page: s.page,
          session: s.session ? {
            pageCount: s.session.pageCount,
            docId: s.session.docId,
            revision: s.session.revision,
          } : null,
          regionCount: root.querySelectorAll("[data-rd02-region]").length,
          readerChildren: root.children.length,
          message: document.getElementById("message").textContent,
          pageText: document.querySelector('[data-rd02-region] .textLayer')?.textContent || "",
        };
      })()`);
    };

    // --- Rejection samples (fresh region; nothing may be left behind) ---
    const encrypted = await selectFile(path.join(FIXTURES, "encrypted.pdf"));
    check(
      "reject password-protected PDF with readable reason",
      encrypted.error?.code === "PASSWORD_REQUIRED" && /密码/.test(encrypted.error?.message || "") && encrypted.regionCount === 0,
      { code: "PASSWORD_REQUIRED", messageIncludes: "密码", regions: 0 },
      encrypted,
    );

    const corrupt = await selectFile(path.join(FIXTURES, "corrupt.pdf"));
    check(
      "reject corrupt PDF with readable reason",
      corrupt.error?.code === "INVALID_PDF" && /(损坏|不是有效)/.test(corrupt.error?.message || "") && corrupt.regionCount === 0,
      { code: "INVALID_PDF", messageIncludes: "损坏/不是有效", regions: 0 },
      corrupt,
    );

    const scanned = await selectFile(path.join(FIXTURES, "scanned-no-text.pdf"));
    check(
      "reject image-only/scanned PDF with readable reason",
      scanned.error?.code === "NO_TEXT_LAYER" &&
        /扫描件/.test(scanned.error?.message || "") &&
        /文字层/.test(scanned.error?.message || "") &&
        scanned.regionCount === 0,
      { code: "NO_TEXT_LAYER", messageIncludes: "扫描件 + 文字层", regions: 0 },
      scanned,
    );

    const pathReject = await evaluate(`(async () => {
      const { openPdf } = await import("../index.mjs");
      const root = document.getElementById("reader");
      const out = {};
      for (const [name, value] of [
        ["windowsPath", "C:\\\\Windows\\\\win.ini"],
        ["fileUrl", new URL("file:///C:/Windows/win.ini")],
      ]) {
        try {
          await openPdf(value, root);
          out[name] = "resolved";
        } catch (error) {
          out[name] = error?.code || error?.name || String(error);
        }
      }
      out.regionCount = root.querySelectorAll("[data-rd02-region]").length;
      return out;
    })()`);
    check(
      "reject path/URL arguments instead of reading local files",
      pathReject.windowsPath === "INVALID_ARGUMENT" &&
        pathReject.fileUrl === "INVALID_ARGUMENT" &&
        pathReject.regionCount === 0,
      { windowsPath: "INVALID_ARGUMENT", fileUrl: "INVALID_ARGUMENT", regions: 0 },
      pathReject,
    );

    // --- Valid two-page text PDF: text layer, selection, pages ---
    const sample = await selectFile(path.join(FIXTURES, "sample-text.pdf"));
    check(
      "open two-page text PDF through explicit picker",
      !sample.error &&
        sample.session?.pageCount === 2 &&
        sample.regionCount === 1 &&
        sample.session?.revision === "1" &&
        /^doc-[A-Za-z0-9-]+$/.test(sample.session?.docId || "") &&
        sample.readerChildren === 1,
      { pageCount: 2, regions: 1, revision: "1", readerChildren: 1 },
      sample,
    );
    notes.sampleDocId = sample.session?.docId;

    const page1 = await evaluate(`(() => {
      const region = document.querySelector("[data-rd02-region]");
      const layer = region.querySelector(".textLayer");
      const canvas = region.querySelector("canvas");
      const text = layer?.textContent || "";
      const repeated = "The quick brown fox jumps over the lazy dog.";
      const idx = text.indexOf(repeated);
      let pixels = null;
      try {
        const probe = document.createElement("canvas");
        probe.width = 64;
        probe.height = 24;
        const ctx = probe.getContext("2d");
        // Sample the canvas patch behind the first positioned text span.
        const span = layer.querySelector("span");
        const layerRect = layer.getBoundingClientRect();
        const spanRect = span.getBoundingClientRect();
        const sx = Math.max(0, Math.floor(((spanRect.left - layerRect.left) * canvas.width) / layerRect.width) - 2);
        const sy = Math.max(0, Math.floor(((spanRect.top - layerRect.top) * canvas.height) / layerRect.height) - 2);
        const sw = Math.max(1, Math.min(canvas.width - sx, Math.ceil((spanRect.width * canvas.width) / layerRect.width) + 4));
        const sh = Math.max(1, Math.min(canvas.height - sy, Math.ceil((spanRect.height * canvas.height) / layerRect.height) + 4));
        ctx.drawImage(canvas, sx, sy, sw, sh, 0, 0, probe.width, probe.height);
        const data = ctx.getImageData(0, 0, probe.width, probe.height).data;
        let nonWhite = 0;
        for (let i = 0; i < data.length; i += 4) {
          if (data[i] < 245 || data[i + 1] < 245 || data[i + 2] < 245) nonWhite += 1;
        }
        pixels = { nonWhite, total: probe.width * probe.height };
      } catch (error) {
        pixels = { error: String(error) };
      }
      return {
        page: layer?.getAttribute("data-page"),
        docId: layer?.getAttribute("data-doc-id"),
        revision: layer?.getAttribute("data-revision"),
        regionPage: region?.getAttribute("data-page"),
        pageElementCount: region.querySelectorAll(".rd02-page").length,
        layerClassName: layer?.className,
        hasCjk: text.includes("阅读测试") && text.includes("这是一段可被选中的真实文字"),
        hasEnglish: text.includes("First page unique sentence"),
        repeatedIndex: idx,
        repeatedQuote: idx >= 0 ? text.slice(idx, idx + repeated.length) : null,
        canvasSize: { width: canvas?.width, height: canvas?.height },
        pixels,
        statusVisible: region?.querySelector(".rd02-status")?.textContent || "",
      };
    })()`);
    check(
      "render page 1 with text layer attributes, CJK+English text, and painted canvas",
      page1.page === "1" &&
        page1.docId === sample.session?.docId &&
        page1.revision === "1" &&
        page1.regionPage === "1" &&
        page1.pageElementCount === 1 &&
        page1.layerClassName === "textLayer" &&
        page1.hasCjk &&
        page1.hasEnglish &&
        page1.repeatedQuote === "The quick brown fox jumps over the lazy dog." &&
        page1.canvasSize.width > 0 &&
        page1.canvasSize.height > 0 &&
        page1.pixels?.nonWhite > 0 &&
        page1.statusVisible.includes("第 1 / 2 页"),
      {
        page: "1",
        hasCjk: true,
        hasEnglish: true,
        repeatedQuote: "The quick brown fox jumps over the lazy dog.",
        pixelsNonWhite: "> 0",
      },
      page1,
    );

    // Real pointer drag across the rendered line to verify user-selectable text.
    const dragTarget = await evaluate(`(() => {
      const layer = window.__rd02.pageRoot;
      const spans = [...layer.querySelectorAll("span")];
      const target =
        spans.find((s) => s.textContent.includes("The quick brown fox")) ||
        spans.find((s) => s.textContent.includes("阅读测试"));
      if (!target) return null;
      const range = document.createRange();
      range.selectNodeContents(target);
      const rect = range.getBoundingClientRect();
      return {
        text: target.textContent,
        left: rect.left,
        right: rect.right,
        top: rect.top,
        height: rect.height,
      };
    })()`);
    check("text layer exposes positioned span for real text", dragTarget && dragTarget.height > 0, "positioned span", dragTarget);

    let mouseSelection = "";
    if (dragTarget) {
      const y = dragTarget.top + dragTarget.height / 2;
      const x1 = dragTarget.left + Math.min(2, dragTarget.height * 0.1);
      const x2 = dragTarget.right - Math.min(2, dragTarget.height * 0.1);
      const steps = 8;
      await send("Input.dispatchMouseEvent", { type: "mouseMoved", x: x1, y });
      await send("Input.dispatchMouseEvent", {
        type: "mousePressed",
        x: x1,
        y,
        button: "left",
        buttons: 1,
        clickCount: 1,
      });
      for (let i = 1; i <= steps; i += 1) {
        await send("Input.dispatchMouseEvent", {
          type: "mouseMoved",
          x: x1 + ((x2 - x1) * i) / steps,
          y,
          button: "left",
          buttons: 1,
        });
        await sleep(15);
      }
      await send("Input.dispatchMouseEvent", {
        type: "mouseReleased",
        x: x2,
        y,
        button: "left",
        buttons: 0,
        clickCount: 1,
      });
      await sleep(80);
      mouseSelection = await evaluate("window.getSelection().toString()");
    }
    check(
      "real mouse drag selects actual text (not an image)",
      mouseSelection.trim().length > 0 &&
        (mouseSelection.includes("quick brown fox") || mouseSelection.includes("阅读测试") || mouseSelection.includes("符玄桌面共读")),
      "selection contains rendered text",
      mouseSelection,
    );

    const selectionContract = await evaluate(`(() => {
      const layer = window.__rd02.pageRoot;
      const line = "The quick brown fox jumps over the lazy dog.";
      const span = [...layer.querySelectorAll("span")].find((s) => s.textContent.includes(line));
      if (!span) return { error: "span not found" };
      const node = span.firstChild;
      const localStart = span.textContent.indexOf(line);
      const range = document.createRange();
      range.setStart(node, localStart);
      range.setEnd(node, localStart + line.length);
      const selection = window.getSelection();
      selection.removeAllRanges();
      selection.addRange(range);
      const selected = selection.toString();
      const full = layer.textContent;
      const start = full.indexOf(line);
      return {
        selected,
        start,
        end: start + line.length,
        quote: start >= 0 ? full.slice(start, start + line.length) : null,
        sameSecondHalf: full.lastIndexOf(line) >= 0,
      };
    })()`);
    check(
      "selection maps to UTF-16 [start,end) slice on pageRoot.textContent",
      selectionContract.selected === "The quick brown fox jumps over the lazy dog." &&
        selectionContract.quote === selectionContract.selected &&
        selectionContract.start >= 0 &&
        selectionContract.end - selectionContract.start === selectionContract.selected.length,
      { selected: "The quick brown fox jumps over the lazy dog.", quoteMatches: true },
      selectionContract,
    );

    const screenshot1 = await send("Page.captureScreenshot", { format: "png" });
    fs.writeFileSync(path.join(args.outDir, "rd02-page1-selected.png"), Buffer.from(screenshot1.data, "base64"));

    // --- Page 2 and old page cleanup ---
    const page2 = await evaluate(`(async () => {
      window.__oldPage1 = {
        root: window.__rd02.pageRoot,
        canvas: document.querySelector("[data-rd02-region] canvas"),
        pageElement: document.querySelector("[data-rd02-region] .rd02-page"),
      };
      const pageRoot = await window.__rd02.turnTo(2);
      const region = document.querySelector("[data-rd02-region]");
      const canvas = region.querySelector("canvas");
      return {
        page: pageRoot?.getAttribute("data-page"),
        regionPage: region.getAttribute("data-page"),
        docId: pageRoot?.getAttribute("data-doc-id"),
        revision: pageRoot?.getAttribute("data-revision"),
        text: pageRoot?.textContent || "",
        pageElementCount: region.querySelectorAll(".rd02-page").length,
        oldRootConnected: window.__oldPage1.root.isConnected,
        oldPageConnected: window.__oldPage1.pageElement.isConnected,
        oldCanvasWidth: window.__oldPage1.canvas.width,
        oldCanvasHeight: window.__oldPage1.canvas.height,
        canvasPainted: (() => {
          const layer = region.querySelector(".textLayer");
          const span = layer.querySelector("span");
          const layerRect = layer.getBoundingClientRect();
          const spanRect = span.getBoundingClientRect();
          const sx = Math.max(0, Math.floor(((spanRect.left - layerRect.left) * canvas.width) / layerRect.width) - 2);
          const sy = Math.max(0, Math.floor(((spanRect.top - layerRect.top) * canvas.height) / layerRect.height) - 2);
          const sw = Math.max(1, Math.min(canvas.width - sx, Math.ceil((spanRect.width * canvas.width) / layerRect.width) + 4));
          const sh = Math.max(1, Math.min(canvas.height - sy, Math.ceil((spanRect.height * canvas.height) / layerRect.height) + 4));
          const probe = document.createElement("canvas");
          probe.width = 64; probe.height = 24;
          const ctx = probe.getContext("2d");
          ctx.drawImage(canvas, sx, sy, sw, sh, 0, 0, probe.width, probe.height);
          const data = ctx.getImageData(0, 0, probe.width, probe.height).data;
          let nonWhite = 0;
          for (let i = 0; i < data.length; i += 4) {
            if (data[i] < 245 || data[i + 1] < 245 || data[i + 2] < 245) nonWhite += 1;
          }
          return nonWhite;
        })(),
      };
    })()`);
    check(
      "showPage(2) updates data-page and text, releases old page canvas/DOM",
      page2.page === "2" &&
        page2.regionPage === "2" &&
        page2.docId === sample.session?.docId &&
        page2.revision === "1" &&
        page2.text.includes("阅读测试 · 第二页") &&
        page2.text.includes("Second page unique sentence") &&
        page2.text.includes("The quick brown fox jumps over the lazy dog.") &&
        page2.pageElementCount === 1 &&
        !page2.oldRootConnected &&
        !page2.oldPageConnected &&
        page2.oldCanvasWidth === 0 &&
        page2.oldCanvasHeight === 0 &&
        page2.canvasPainted > 0,
      {
        page: "2",
        hasSecondPageText: true,
        pageElementCount: 1,
        oldCanvasReleased: "0x0",
        oldPageRemoved: true,
      },
      page2,
    );

    const outOfRange = await evaluate(`(async () => {
      try {
        await window.__rd02.session.showPage(3);
        return { resolved: true };
      } catch (error) {
        return {
          resolved: false,
          code: error.code,
          domPage: document.querySelector("[data-rd02-region] .textLayer")?.getAttribute("data-page"),
        };
      }
    })()`);
    check(
      "showPage rejects out-of-range page and keeps current page",
      outOfRange.resolved === false && outOfRange.code === "OUT_OF_RANGE" && outOfRange.domPage === "2",
      { code: "OUT_OF_RANGE", domPage: "2" },
      outOfRange,
    );

    // --- Concurrent page race: last request wins, stale page never mounts ---
    const race = await evaluate(`(async () => {
      const session = window.__rd02.session;
      const first = session.showPage(1);
      const second = session.showPage(2);
      const results = await Promise.allSettled([first, second]);
      const region = document.querySelector("[data-rd02-region]");
      return {
        statuses: results.map((r) => r.status),
        codes: results.map((r) => (r.status === "rejected" ? r.reason?.code : null)),
        domPage: region.querySelector(".textLayer")?.getAttribute("data-page"),
        pageElementCount: region.querySelectorAll(".rd02-page").length,
        textHasSecond: (region.querySelector(".textLayer")?.textContent || "").includes("阅读测试 · 第二页"),
      };
    })()`);
    check(
      "overlapping showPage calls cancel stale page and mount only latest",
      race.statuses[0] === "rejected" &&
        race.codes[0] === "SUPERSEDED" &&
        race.statuses[1] === "fulfilled" &&
        race.domPage === "2" &&
        race.pageElementCount === 1 &&
        race.textHasSecond,
      { first: "rejected:SUPERSEDED", second: "fulfilled", domPage: "2", pages: 1 },
      race,
    );

    // --- Privacy: file name/path never becomes docId or DOM text ---
    const otherBytes = fs.readFileSync(path.join(FIXTURES, "other-book.pdf")).toString("base64");
    const privacy = await evaluate(`(async () => {
      const { openPdf } = await import("../index.mjs");
      const bin = atob(${JSON.stringify(otherBytes)});
      const bytes = new Uint8Array(bin.length);
      for (let i = 0; i < bin.length; i += 1) bytes[i] = bin.charCodeAt(i);
      const file = new File([bytes], "C:\\\\Users\\\\alice\\\\secret-folder\\\\book.pdf", { type: "application/pdf" });
      const host = document.createElement("div");
      host.style.height = "320px";
      document.body.append(host);
      const session = await openPdf(file, host);
      const layer = await session.showPage(1);
      const html = host.innerHTML;
      const out = {
        docId: session.docId,
        revision: session.revision,
        hasPathLeak: /alice|secret|C:\\\\\\\\|Users/i.test(session.docId) || /alice|secret-folder|Users/i.test(html),
        layerHasRelativeName: /book\\.pdf/i.test(layer.textContent || ""),
      };
      await session.dispose();
      out.hostEmptyAfterDispose = host.children.length === 0;
      host.remove();
      return out;
    })()`);
    check(
      "file name/path never leaks into docId, DOM, or text layer",
      /^doc-[A-Za-z0-9-]+$/.test(privacy.docId || "") &&
        privacy.revision === "1" &&
        privacy.hasPathLeak === false &&
        privacy.layerHasRelativeName === false &&
        privacy.hostEmptyAfterDispose === true,
      { docIdPattern: "doc-*", pathLeak: false, hostEmptyAfterDispose: true },
      privacy,
    );

    // --- Switch book: old region and resources released ---
    const beforeSwitch = await evaluate(`(() => {
      window.__beforeSwitch = {
        docId: window.__rd02.session.docId,
        region: document.querySelector("[data-rd02-region]"),
        canvas: document.querySelector("[data-rd02-region] canvas"),
        layer: document.querySelector("[data-rd02-region] .textLayer"),
      };
      return { docId: window.__beforeSwitch.docId };
    })()`);
    const other = await selectFile(path.join(FIXTURES, "other-book.pdf"));
    const afterSwitch = await evaluate(`(() => {
      const region = document.querySelector("[data-rd02-region]");
      const layer = region?.querySelector(".textLayer");
      const old = window.__beforeSwitch;
      return {
        docId: window.__rd02.session?.docId,
        revision: window.__rd02.session?.revision,
        pageCount: window.__rd02.session?.pageCount,
        oldDocId: old.docId,
        oldRegionConnected: old.region.isConnected,
        oldCanvasWidth: old.canvas.width,
        oldCanvasHeight: old.canvas.height,
        oldLayerConnected: old.layer.isConnected,
        regionCount: document.querySelectorAll("[data-rd02-region]").length,
        text: layer?.textContent || "",
        docIdAttrMatches: layer?.getAttribute("data-doc-id") === window.__rd02.session?.docId,
        pageAttr: layer?.getAttribute("data-page"),
      };
    })()`);
    check(
      "opening another book disposes old region/canvas and shows new text",
      !other.error &&
        other.session?.pageCount === 1 &&
        afterSwitch.docId !== beforeSwitch.docId &&
        afterSwitch.oldDocId === beforeSwitch.docId &&
        afterSwitch.oldRegionConnected === false &&
        afterSwitch.oldLayerConnected === false &&
        afterSwitch.oldCanvasWidth === 0 &&
        afterSwitch.oldCanvasHeight === 0 &&
        afterSwitch.regionCount === 1 &&
        afterSwitch.text.includes("换书测试") &&
        afterSwitch.text.includes("A different document") &&
        afterSwitch.docIdAttrMatches &&
        afterSwitch.pageAttr === "1",
      {
        newBook: "other-book.pdf",
        pageCount: 1,
        docIdChanged: true,
        oldRegionRemoved: true,
        oldCanvasReleased: "0x0",
        regions: 1,
      },
      afterSwitch,
    );

    // --- Dispose: synchronous DOM release + async worker teardown, idempotent ---
    const disposed = await evaluate(`(async () => {
      const session = window.__rd02.session;
      const region = document.querySelector("[data-rd02-region]");
      const layer = region.querySelector(".textLayer");
      const canvas = region.querySelector("canvas");
      const p = session.dispose();
      const syncRegionGone = !region.isConnected;
      const syncCanvasZero = canvas.width === 0 && canvas.height === 0;
      const p2 = session.dispose();
      await Promise.all([p, p2]);
      let showCode = null;
      try {
        await session.showPage(1);
      } catch (error) {
        showCode = error?.code || error?.name;
      }
      return {
        syncRegionGone,
        syncLayerGone: !layer.isConnected,
        syncCanvasZero,
        sameDisposePromise: p === p2,
        rootRegionCount: document.getElementById("reader").querySelectorAll("[data-rd02-region]").length,
        showCode,
      };
    })()`);
    check(
      "dispose removes region immediately, is idempotent, and rejects later showPage",
      disposed.syncRegionGone &&
        disposed.syncLayerGone &&
        disposed.syncCanvasZero &&
        disposed.sameDisposePromise &&
        disposed.rootRegionCount === 0 &&
        disposed.showCode === "DISPOSED",
      {
        syncRegionGone: true,
        syncCanvasZero: true,
        idempotent: true,
        rootRegions: 0,
        laterShowPage: "DISPOSED",
      },
      disposed,
    );

    // --- Concurrent openPdf race: last open wins; a late earlier open cannot dispose B ---
    const concurrentFixtureBytes = {
      sample: fs.readFileSync(path.join(FIXTURES, "sample-text.pdf")).toString("base64"),
      other: fs.readFileSync(path.join(FIXTURES, "other-book.pdf")).toString("base64"),
    };
    const concurrentOpen = await evaluate(`(async () => {
      const { openPdf } = await import("../index.mjs");
      const reader = document.getElementById("reader");
      const decode = (b64) => {
        const bin = atob(b64);
        const bytes = new Uint8Array(bin.length);
        for (let i = 0; i < bin.length; i += 1) bytes[i] = bin.charCodeAt(i);
        return bytes;
      };
      const sampleBytes = decode(${JSON.stringify(concurrentFixtureBytes.sample)});
      const otherBytes = decode(${JSON.stringify(concurrentFixtureBytes.other)});
      const makeFile = (bytes, name) => new File([bytes], name, { type: "application/pdf" });

      // A starts first and stalls inside file.arrayBuffer().
      let releaseA;
      const gate = new Promise((resolve) => { releaseA = resolve; });
      const slowA = makeFile(sampleBytes, "late-earlier-A.pdf");
      Object.defineProperty(slowA, "arrayBuffer", {
        value: async () => {
          await gate;
          return sampleBytes.slice().buffer;
        },
      });
      let firstOutcome = "pending";
      const first = openPdf(slowA, reader).then(
        (session) => { firstOutcome = "resolved"; return session; },
        (error) => { firstOutcome = error?.code || error?.name || String(error); return null; },
      );
      await new Promise((resolve) => setTimeout(resolve, 20));

      // B opens on the same root and displays while A is still held.
      const winnerB = await openPdf(makeFile(sampleBytes, "winner-B.pdf"), reader);
      const pageB1 = await winnerB.showPage(1);
      const regionB = reader.querySelector("[data-rd02-region]");
      const beforeRelease = {
        aStillPending: firstOutcome === "pending",
        regionCount: reader.querySelectorAll("[data-rd02-region]").length,
        docMatchesB: regionB?.getAttribute("data-doc-id") === winnerB.docId,
        page: pageB1?.getAttribute("data-page"),
        firstPageVisible: (pageB1?.textContent || "").includes("First page unique sentence"),
      };

      // Release A's deferred arrayBuffer only after B is already shown.
      releaseA();
      const firstResult = await first;
      await new Promise((resolve) => setTimeout(resolve, 40));
      const regionAfterRelease = reader.querySelector("[data-rd02-region]");
      const layerAfterRelease = regionAfterRelease?.querySelector(".textLayer");
      const afterRelease = {
        firstOutcome,
        firstReturnedSession: firstResult !== null,
        regionCount: reader.querySelectorAll("[data-rd02-region]").length,
        sameBRegion: regionAfterRelease === regionB,
        bStillConnected: regionB?.isConnected === true && pageB1?.isConnected === true,
        docUnchanged: regionAfterRelease?.getAttribute("data-doc-id") === winnerB.docId,
        textStillB: (layerAfterRelease?.textContent || "").includes("First page unique sentence") &&
          (layerAfterRelease?.textContent || "").includes("阅读测试"),
      };

      // B remains fully operable and can turn pages after the stale A has rejected.
      const pageB2 = await winnerB.showPage(2);
      const afterTurn = {
        page: pageB2?.getAttribute("data-page"),
        regionPage: regionAfterRelease?.getAttribute("data-page"),
        secondPageVisible: (pageB2?.textContent || "").includes("阅读测试 · 第二页"),
        repeatedLineVisible: (pageB2?.textContent || "").includes("The quick brown fox jumps over the lazy dog."),
        oldPageReleased: pageB1?.isConnected === false,
        pageElementCount: regionAfterRelease?.querySelectorAll(".rd02-page").length,
        docUnchanged: pageB2?.getAttribute("data-doc-id") === winnerB.docId,
      };
      await winnerB.dispose();
      const rootEmpty = reader.querySelectorAll("[data-rd02-region]").length === 0 && reader.children.length === 0;
      return { beforeRelease, afterRelease, afterTurn, rootEmpty };
    })()`);
    check(
      "deferred earlier open cannot replace or dispose displayed newer B",
      concurrentOpen.beforeRelease.aStillPending &&
        concurrentOpen.beforeRelease.regionCount === 1 &&
        concurrentOpen.beforeRelease.docMatchesB &&
        concurrentOpen.beforeRelease.firstPageVisible &&
        concurrentOpen.afterRelease.firstOutcome === "SUPERSEDED" &&
        concurrentOpen.afterRelease.firstReturnedSession === false &&
        concurrentOpen.afterRelease.regionCount === 1 &&
        concurrentOpen.afterRelease.sameBRegion &&
        concurrentOpen.afterRelease.bStillConnected &&
        concurrentOpen.afterRelease.docUnchanged &&
        concurrentOpen.afterRelease.textStillB &&
        concurrentOpen.rootEmpty,
      {
        staleEarlierOpen: "rejected:SUPERSEDED and releases own resources",
        newerB: "same region/session stays connected",
        regionCount: 1,
      },
      concurrentOpen,
    );
    check(
      "newer B continues paging after stale earlier open is released",
      concurrentOpen.afterTurn.page === "2" &&
        concurrentOpen.afterTurn.regionPage === "2" &&
        concurrentOpen.afterTurn.secondPageVisible &&
        concurrentOpen.afterTurn.repeatedLineVisible &&
        concurrentOpen.afterTurn.oldPageReleased &&
        concurrentOpen.afterTurn.pageElementCount === 1 &&
        concurrentOpen.afterTurn.docUnchanged,
      { page: "2", secondPageVisible: true, oldPageReleased: true, docUnchanged: true },
      concurrentOpen.afterTurn,
    );

    // An earlier open already past arrayBuffer()/in parse must cancel its worker when B wins.
    const inFlightOpen = await evaluate(`(async () => {
      const { openPdf } = await import("../index.mjs");
      const reader = document.getElementById("reader");
      const decode = (b64) => {
        const bin = atob(b64);
        const bytes = new Uint8Array(bin.length);
        for (let i = 0; i < bin.length; i += 1) bytes[i] = bin.charCodeAt(i);
        return bytes;
      };
      const sampleBytes = decode(${JSON.stringify(concurrentFixtureBytes.sample)});
      const otherBytes = decode(${JSON.stringify(concurrentFixtureBytes.other)});
      const makeFile = (bytes, name) => new File([bytes], name, { type: "application/pdf" });
      const earlier = makeFile(otherBytes, "in-flight-earlier-A.pdf");
      Object.defineProperty(earlier, "arrayBuffer", { value: async () => otherBytes.slice().buffer });
      let earlierOutcome = "pending";
      const first = openPdf(earlier, reader).then(
        (session) => { earlierOutcome = "resolved"; return session; },
        (error) => { earlierOutcome = error?.code || error?.name || String(error); return null; },
      );
      for (let i = 0; i < 4; i += 1) await Promise.resolve();
      const winner = await openPdf(makeFile(sampleBytes, "newer-winner-B.pdf"), reader);
      const page = await winner.showPage(1);
      const firstResult = await first;
      const region = reader.querySelector("[data-rd02-region]");
      const result = {
        earlierOutcome,
        earlierReturnedSession: firstResult !== null,
        regionCount: reader.querySelectorAll("[data-rd02-region]").length,
        docMatchesWinner: region?.getAttribute("data-doc-id") === winner.docId,
        winnerTextVisible: (page?.textContent || "").includes("阅读测试") &&
          (page?.textContent || "").includes("First page unique sentence"),
        earlierTextAbsent: !(page?.textContent || "").includes("换书测试"),
        page: page?.getAttribute("data-page"),
      };
      await winner.dispose();
      result.rootEmpty = reader.querySelectorAll("[data-rd02-region]").length === 0 && reader.children.length === 0;
      return result;
    })()`);
    check(
      "in-flight earlier open is cancelled and cleaned without displacing the newest book",
      inFlightOpen.earlierOutcome === "SUPERSEDED" &&
        inFlightOpen.earlierReturnedSession === false &&
        inFlightOpen.regionCount === 1 &&
        inFlightOpen.docMatchesWinner &&
        inFlightOpen.winnerTextVisible &&
        inFlightOpen.earlierTextAbsent &&
        inFlightOpen.page === "1" &&
        inFlightOpen.rootEmpty,
      { staleEarlierOpen: "rejected:SUPERSEDED", regionCount: 1, winnerPage: "1" },
      inFlightOpen,
    );

    // --- Network audit: only same-origin vendored/demo assets, never fixture PDFs ---
    const externalNetwork = networkUrls.filter((url) => {
      if (url.startsWith(`${origin}/`)) return false;
      if (url.startsWith("data:") || url.startsWith("blob:")) return false;
      return true;
    });
    const fixtureRequests = requests.filter((r) => r.path.includes("/fixtures/"));
    const disallowedPaths = requests.filter((r) => r.status === 403 || r.status === 400);
    const vendorRequests = [...new Set(requests.map((r) => r.path))].filter((p) => p.includes("/vendor/")).sort();
    check(
      "no external network requests and no fixture PDF fetched over HTTP",
      externalNetwork.length === 0 && fixtureRequests.length === 0 && disallowedPaths.length === 0,
      { externalRequests: 0, fixtureHttpRequests: 0, forbiddenPaths: 0 },
      { externalNetwork, fixtureRequests, disallowedPaths },
    );
    check(
      "vendored PDF.js assets fetched same-origin only",
      vendorRequests.some((p) => p.includes("pdf.worker.min.mjs")) &&
        vendorRequests.some((p) => p.includes("/cmaps/")),
      { workerLoaded: true, cMapsLoaded: true },
      vendorRequests,
    );
    check("no uncaught page exceptions", pageErrors.length === 0, [], pageErrors);

    notes.requests = requests;
    notes.networkUrls = [...new Set(networkUrls)].sort();
    notes.vendorRequests = vendorRequests;
    notes.dispositions = vendorRequests.length > 0 ? "see requests" : "none";

    const screenshotEnd = await send("Page.captureScreenshot", { format: "png" });
    fs.writeFileSync(path.join(args.outDir, "rd02-final.png"), Buffer.from(screenshotEnd.data, "base64"));
  } catch (error) {
    checks.push({
      name: "test runner completed without infrastructure error",
      pass: false,
      expected: "no infrastructure exception",
      actual: error?.stack || String(error),
    });
  } finally {
    try {
      if (cdp) await cdp.send("Browser.close");
    } catch {
      // Browser may already be closing.
    }
    try {
      if (ws) ws.close();
    } catch {
      // Ignore socket close errors.
    }
    try {
      browser.kill();
    } catch {
      // Process may already be gone.
    }
    await sleep(250);
    await new Promise((resolve) => server.close(resolve));
    try {
      fs.rmSync(profileDir, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
    } catch {
      // Windows may still hold a profile file for a moment after the browser exits.
    }
  }

  const summary = {
    task: "RD02",
    generatedAt: new Date().toISOString(),
    browser: browserPath,
    origin: origin,
    offlineDnsRule: "MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
    total: checks.length,
    passed: checks.filter((c) => c.pass).length,
    failed: checks.filter((c) => !c.pass).length,
    checks,
    notes,
  };
  const outFile = path.join(args.outDir, "browser-test-results.json");
  fs.writeFileSync(outFile, JSON.stringify(summary, null, 2));
  for (const c of checks) {
    console.log(`${c.pass ? "PASS" : "FAIL"} | ${c.name}`);
    if (!c.pass) console.log(`  expected: ${JSON.stringify(c.expected)}\n  actual:   ${JSON.stringify(c.actual)}`);
  }
  console.log(`\n${summary.passed}/${summary.total} checks passed. Results: ${outFile}`);
  if (summary.failed > 0) process.exitCode = 1;
}

main().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
