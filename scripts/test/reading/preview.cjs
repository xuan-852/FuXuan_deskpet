"use strict";

// Isolated development host only. Never attach this server to the user's Bridge.
const http = require("node:http");
const { readFile, mkdir, writeFile } = require("node:fs/promises");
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

async function serve({ token, dispatch }) {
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
      if (!["warm","ask","cancel"].includes(body?.action)) return fail(400, "UNKNOWN_ACTION");
      try {
        const value = await dispatch(body.action, body.data, res);
        if (!res.destroyed) send(200, { success: true, value });
      } catch (e) {
        if (!res.destroyed) fail(422, e?.cause?.code === "SELECTION_TOO_LONG" ? "SELECTION_TOO_LONG" : "UNAVAILABLE");
      }
      return;
    }
    const file = req.method === "GET" && asset(route);
    if (!file) return fail(404, "NOT_FOUND");
    try {
      const bytes = await readFile(path.join(app, file));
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
  const server = await serve({ token, dispatch });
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
  }).finally(() => {
    server.close();
    server.closeAllConnections();
  });
  return { child, server, closed };
}

module.exports = { serve, launch };
