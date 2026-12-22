"use strict";

// Isolated development host only. Never attach this server to the user's Bridge.
const http = require("node:http");
const { readFile, mkdir, writeFile, mkdtemp, realpath, rename, rm } = require("node:fs/promises");
const { spawn } = require("node:child_process");
const { randomUUID } = require("node:crypto");
const path = require("node:path");
const { createReadingModel } = require("../../../code/desktop_unity/reading/ollama/index.cjs");

const app = path.resolve(__dirname, "../../../frontend/reading");
const release = path.resolve(app, "../host/bin/Release");
const types = { ".html": "text/html; charset=utf-8", ".css": "text/css",
  ".mjs": "text/javascript", ".js": "text/javascript", ".wasm": "application/wasm" };

function asset(route) {
  if (route === "/app/") return "desk/index.html";
  if (/^\/(source|geometry|control|view|anchor|panel)\/index\.mjs$/.test(route) ||
      /^\/desk\/desk\.(css|mjs)$/.test(route) ||
      /^\/source\/vendor\/pdfjs\/(build|cmaps|standard_fonts|wasm|iccs)\/[a-zA-Z0-9_.-]+\.(mjs|js|wasm|ttf|pfb|bcmap|icc)$/.test(route))
    return route.slice(1);
  return null;
}

// The isolated Player consumes only geometry for the latest explicit Ask.
// Keep the document, text, question and model output out of the stage file.
async function createStage(dir) {
  if (!path.isAbsolute(dir)) throw new Error("Expected an absolute stage directory");
  const root = await realpath("E:/FuXuanLab/scratch");
  const resolved = await realpath(dir);
  const relative = path.relative(root, resolved);
  if (!relative || relative.startsWith("..") || path.isAbsolute(relative))
    throw new Error("The reading stage must be isolated in scratch");
  const file = path.join(resolved, "reading.json");
  return stagePublisher(async row => {
    const temp = file + "." + randomUUID() + ".tmp";
    await writeFile(temp, JSON.stringify(row), { flag: "wx" });
    try {
      await rename(temp, file);
    } catch (error) {
      await rm(temp, { force: true });
      throw error;
    }
  }, Date.now());
}

// Start a new process above the previous window's frame counter, even if
// the Player is still alive. A sequence number is never used to infer time.
async function stagePublisher(writeRow, initialFrame = 0) {
  let current = null, timer, frame = initialFrame, last = 0, queue = Promise.resolve();
  let client = { originX: 0, originY: 0, clientW: 0, clientH: 0 };
  function publish(box = null) {
    clearTimeout(timer);
    const row = {
      active: Boolean(box), requestId: current?.requestId || "", docId: current?.docId || "",
      revision: current?.revision || "", page: current?.page || 0, frame: ++frame,
      stamp: Date.now(), x: box?.x ?? 0, y: box?.y ?? 0, w: box?.w ?? 0, h: box?.h ?? 0,
      ...client
    };
    if (box) timer = setTimeout(() => publish(), 850);
    const write = queue.then(() => writeRow(row));
    queue = write.catch(() => {});
    return write;
  }
  await publish();
  return {
    start(ask) {
      const { requestId, anchor } = ask || {};
      if (current) publish();
      last = 0;
      current = typeof requestId === "string" && /^rd05-\d+-[\w-]{1,80}$/.test(requestId) &&
        typeof anchor?.docId === "string" && /^doc-[\w-]{1,80}$/.test(anchor.docId) &&
        typeof anchor.revision === "string" && /^[1-9]\d{0,9}$/.test(anchor.revision) &&
        Number.isSafeInteger(anchor.page) && anchor.page > 0
        ? { requestId, docId: anchor.docId, revision: anchor.revision, page: anchor.page } : null;
    },
    update(data) {
      if (data?.requestId !== (current?.requestId ?? "") ||
          !Number.isSafeInteger(data.seq) || data.seq <= last) return false;
      last = data.seq;
      const { originX, originY, clientW, clientH } = data;
      const measured = [originX, originY, clientW, clientH].every(Number.isFinite) &&
        clientW > 0 && clientH > 0;
      if (measured) client = { originX, originY, clientW, clientH };
      const valid = current && measured && data.active === true && Number.isSafeInteger(data.stamp) &&
        Math.abs(Date.now() - data.stamp) < 750 &&
        [data.x, data.y, data.w, data.h].every(Number.isFinite) && data.w > 0 && data.h > 0 &&
        data.x >= originX - 1 && data.y >= originY - 1 &&
        data.x + data.w <= originX + clientW + 1 && data.y + data.h <= originY + clientH + 1;
      return publish(valid ? data : null).then(() => Boolean(valid));
    },
    stop(id) {
      if (!current || id !== current.requestId) return queue;
      const write = publish();
      current = null;
      return write;
    },
    close() { return this.stop(current?.requestId); }
  };
}

async function serve({ token, dispatch, stage, blind = false }) {
  if (!token || typeof dispatch !== "function") throw new Error("Missing isolated session");
  const server = http.createServer(async (req, res) => {
    const origin = "http://127.0.0.1:" + server.address().port;
    const send = (status, value) => {
      res.writeHead(status, { "Content-Type": "application/json" });
      res.end(JSON.stringify(value));
    };
    const fail = (status, error) => send(status, { success: false, error });
    res.setHeader("Cache-Control", "no-store");
    res.setHeader("X-Content-Type-Options", "nosniff");
    res.setHeader("Content-Security-Policy",
      "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; " +
      "img-src 'self' blob: data:; object-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'");
    if ("http://" + req.headers.host !== origin) return fail(403, "FORBIDDEN");
    const route = req.url.split("?")[0];
    if (route === "/v1/control" && req.method === "POST") {
      if (req.headers["x-bridge-token"] !== token || req.headers.origin !== origin ||
          req.headers["content-type"] !== "application/json") return fail(403, "FORBIDDEN");
      let body;
      try {
        const chunks = [];
        let total = 0;
        for await (const chunk of req) {
          if ((total += chunk.length) > 24576) return fail(413, "SELECTION_TOO_LONG");
          chunks.push(chunk);
        }
        body = JSON.parse(Buffer.concat(chunks).toString("utf8"));
      } catch { return fail(400, "BAD_DATA"); }
      const { action, data } = body || {};
      if (!["warm","ask","cancel"].includes(action) && !(stage && action === "stage"))
        return fail(400, "UNKNOWN_ACTION");
      try {
        if (stage && action === "ask") {
          stage.start(data);
          res.once("close", () => { if (!res.writableEnded) stage.stop(data?.requestId); });
        }
        if (action === "cancel") stage?.stop(data);
        const value = action === "stage" ? await stage.update(data) : await dispatch(action, data, res);
        if (!res.destroyed) send(200, { success: true, value });
      } catch (e) {
        if (action === "ask") stage?.stop(data?.requestId);
        const tooLong = [e, e?.cause, e?.cause?.cause].some(c => c?.code === "SELECTION_TOO_LONG");
        if (!res.destroyed) fail(422, tooLong ? "SELECTION_TOO_LONG" : "UNAVAILABLE");
      }
      return;
    }
    const file = req.method === "GET" && asset(route);
    if (!file) return fail(404, "NOT_FOUND");
    try {
      let bytes = await readFile(path.join(app, file));
      if (file === "desk/index.html" && (stage || blind))
        bytes = bytes.toString("utf8").replace("<html ", "<html " +
          (stage ? "data-stage " : "") + (blind ? "data-blind " : ""));
      res.writeHead(200, { "Content-Type": types[path.extname(file)] || "application/octet-stream" });
      res.end(bytes);
    } catch { fail(404, "MISSING_ASSET"); }
  });
  await new Promise((resolve, reject) => server.once("error", reject).listen(0, "127.0.0.1", resolve));
  return server;
}

async function launch({ dir, token, dispatch, width = 976, height = 730 }) {
  const layout = path.join(dir, "native-" + randomUUID());
  // Same four-file layout as frontend/launch_app.ps1 -StageOnly.
  await mkdir(layout);
  for (const name of ["FuXuan.WebView.exe", "Microsoft.Web.WebView2.Core.dll",
    "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll"]) {
    const bytes = await readFile(path.join(release, name));
    const target = path.join(layout, name);
    await writeFile(target, bytes, { flag: "wx" });
    if (!(await readFile(target)).equals(bytes)) throw new Error("Invalid WebView2 stage");
  }
  const host = path.join(layout, "FuXuan.WebView.exe");
  const stage = process.env.FX_READING_STAGE_DIR ? await createStage(process.env.FX_READING_STAGE_DIR) : null;
  const server = await serve({ token, dispatch, stage, blind: process.env.FX_READING_BLIND === "1" });
  const { port } = server.address();
  try {
    // Pre-create the isolated profile in the launcher's writable scratch.
    const profile = path.join(dir, "CompanionWebView2-" + port);
    await mkdir(profile);
  } catch (error) {
    server.close();
    throw error;
  }
  const env = { ...process.env, BRIDGE_TOKEN: token, FU_XUAN_DATA: dir };
  delete env.FU_XUAN_PLAYER_PID;
  delete env.WEBVIEW2_USER_DATA_FOLDER;
  delete env.WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS;
  const child = spawn(host, [String(port), String(width), String(height), "moonpaper", "reading"],
    { env, cwd: path.dirname(host), stdio: ["ignore", "ignore", "inherit"] });
  const closed = new Promise((resolve, reject) => {
    child.once("error", reject);
    child.once("close", resolve);
  }).finally(async () => {
    server.close();
    server.closeAllConnections();
    await stage?.close();
  });
  return { child, server, closed };
}

// A disposable test session. Its control state never enters the daily Bridge.
function bindSession(createReadingHandler, model) {
  const sessionId = randomUUID();
  const cancelled = new Set();
  let alive = true;
  let epoch = 0;
  let pending = null;
  const current = () => ({ sessionId, epoch });
  const handler = createReadingHandler({
    explain: model.explain, authorize: ctx => alive && ctx.sessionId === sessionId,
    currentEpoch: () => epoch
  });

  function cancel(id) {
    if (typeof id !== "string" || !id) return false;
    // Cancellation may reach the loopback listener before the request.
    cancelled.add(id);
    if (pending !== id) return false;
    pending = null;
    epoch++;
    return handler.cancel(current(), id).cancelled;
  }

  async function dispatch(action, data, response) {
    if (!alive) throw new Error("Closed session");
    if (action === "warm") return model.warm();
    if (action === "cancel") return cancel(data);
    const id = data?.requestId;
    if (action !== "ask" || typeof id !== "string" || !id || cancelled.has(id) || pending === id)
      throw new Error("Invalid request");
    if (pending) cancel(pending);
    pending = id;
    const ctx = current();
    const abandon = () => { if (!response.writableEnded) cancel(id); };
    response.once("close", abandon);
    try {
      const result = await handler.ask(ctx, data);
      if (!alive || ctx.epoch !== epoch || response.destroyed) throw new Error("Cancelled");
      return result;
    } finally {
      response.off("close", abandon);
      if (pending === id) pending = null;
    }
  }
  return { dispatch, dispose() {
    alive = false;
    epoch++;
    handler.dispose();
    model.dispose();
    cancelled.clear();
  } };
}

async function main() {
  if (process.platform !== "win32") throw new Error("Windows required");
  const { createReadingHandler } = require("../../../code/desktop_unity/reading/transport/index.cjs");
  const base = await realpath("E:/FuXuanLab/scratch");
  const now = new Date();
  const stamp = [now.getFullYear(), now.getMonth() + 1, now.getDate()].map(v => String(v).padStart(2, "0")).join("");
  const dir = await mkdtemp(path.join(base, stamp + "-reading-preview-"));
  const mark = JSON.stringify({ owner: "BlueLake", task: "Reading preview",
    created: now.toISOString(), expires: new Date(+now + 86400000).toISOString() });
  const manifest = path.join(dir, "MANIFEST.json");
  await writeFile(manifest, mark, { flag: "wx" });
  const session = bindSession(createReadingHandler, createReadingModel());
  try {
    const instance = await launch({ dir, token: randomUUID(), dispatch: session.dispatch });
    await instance.closed;
  } finally {
    session.dispose();
    if (path.dirname(dir) === base && await realpath(dir) === dir && await readFile(manifest, "utf8") === mark)
      await rm(dir, { recursive: true, maxRetries: 3, retryDelay: 300 }).catch(() =>
        console.warn("临时窗口配置仍被占用，已登记到期清理。"));
  }
}

if (require.main === module) {
  main().catch(() => {
    console.error("无法启动隔离共读。请检查本机宿主文件和临时目录。");
    process.exitCode = 1;
  });
}
module.exports = { serve, launch, bindSession, createStage, stagePublisher };
