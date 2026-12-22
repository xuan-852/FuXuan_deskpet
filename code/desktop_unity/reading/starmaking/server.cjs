"use strict";

const http = require("http");
const fs = require("fs");
const path = require("path");
const {
  STARMAKING_SCHEMA_VERSION,
  STAGE_COORDINATE_CONTRACT,
  StarMakingError,
} = require("./schema.cjs");
const { createStarMakingEngine } = require("./ollama_engine.cjs");

const DEFAULT_PORT = 19886;
const FRONTEND_DIR = path.resolve(__dirname, "../../../../frontend/starmaking");

const MIME_TYPES = {
  ".html": "text/html; charset=utf-8",
  ".js": "application/javascript; charset=utf-8",
  ".mjs": "application/javascript; charset=utf-8",
  ".css": "text/css; charset=utf-8",
  ".json": "application/json; charset=utf-8",
};

function sendJson(res, statusCode, body) {
  const text = JSON.stringify(body);
  res.writeHead(statusCode, {
    "Content-Type": "application/json; charset=utf-8",
    "Cache-Control": "no-store",
    "X-Content-Type-Options": "nosniff",
  });
  res.end(text);
}

function readJsonBody(req, maxBytes = 65536) {
  return new Promise((resolve, reject) => {
    const chunks = [];
    let total = 0;
    req.on("data", (chunk) => {
      total += chunk.length;
      if (total > maxBytes) {
        reject(new StarMakingError("QUOTA_EXCEEDED", "Request payload exceeds 64KB limit."));
        req.destroy();
        return;
      }
      chunks.push(chunk);
    });
    req.on("end", () => {
      try {
        const text = Buffer.concat(chunks).toString("utf8");
        resolve(text ? JSON.parse(text) : {});
      } catch (err) {
        reject(new StarMakingError("INVALID_ASK", "Malformed request JSON body.", err));
      }
    });
    req.on("error", (err) => reject(err));
  });
}

function startStarMakingServer({
  host = "127.0.0.1",
  port = DEFAULT_PORT,
  engine = createStarMakingEngine({compact:true}),
} = {}) {
  if (host !== "127.0.0.1") throw Error("Loopback only");
  const sessionKey = require("node:crypto").randomUUID();
  let activeEpoch = 0;
  const inflight = new Map();

  const server = http.createServer(async (req, res) => {
    const authority = "127.0.0.1:" + server.address().port;
    res.setHeader("Cache-Control", "no-store");
    res.setHeader("X-Frame-Options", "DENY");
    res.setHeader("Referrer-Policy", "no-referrer");
    res.setHeader("Content-Security-Policy", "default-src 'self'; style-src 'self' 'unsafe-inline'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'");
    if (req.headers.host !== authority ||
        (req.headers.origin && req.headers.origin !== "http://" + authority) ||
        (req.method === "POST" && (req.headers["x-star-session"] !== sessionKey ||
         req.headers["content-type"] !== "application/json")))
      return sendJson(res,403,{ok:false,error:{code:"DENIED"}});
    const urlPath = (req.url || "/").split("?")[0];

    if (req.method === "GET" && urlPath === "/api/health") {
      return sendJson(res, 200, {
        ok: true,
        model: engine.model,
        schemaVersion: STARMAKING_SCHEMA_VERSION,
        stageContract: STAGE_COORDINATE_CONTRACT,
        controlEpoch: activeEpoch,
      });
    }

    if (req.method === "POST" && urlPath === "/api/starmaking/cancel") {
      try {
        const body = await readJsonBody(req, 4096);
        let cancelledCount = 0;
        if (body && typeof body.requestId === "string" && inflight.has(body.requestId)) {
          inflight.get(body.requestId).abort();
          inflight.delete(body.requestId);
          cancelledCount = 1;
        } else {
          activeEpoch += 1;
          for (const [, ac] of inflight.entries()) {
            ac.abort();
            cancelledCount += 1;
          }
          inflight.clear();
        }
        return sendJson(res, 200, { ok: true, cancelledCount, controlEpoch: activeEpoch });
      } catch (err) {
        return sendJson(res, 400, { ok: false, error: { code: err.code || "BAD_REQUEST", message: err.message } });
      }
    }

    if (req.method === "POST" && urlPath === "/api/starmaking/generate") {
      let ac = null;
      let reqId = "";
      try {
        const body = await readJsonBody(req, 65536);
        if (!body || typeof body !== "object") {
          throw new StarMakingError("INVALID_ASK", "Missing request JSON object.");
        }
        reqId = typeof body.requestId === "string" && body.requestId.trim()
          ? body.requestId.trim()
          : `sm-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`;

        const epoch = Number.isSafeInteger(body.controlEpoch) ? body.controlEpoch : activeEpoch;
        if (epoch < activeEpoch) {
          throw new StarMakingError("STALE_EPOCH", "Request controlEpoch precedes active server epoch.");
        }
        if (epoch > activeEpoch) {
          activeEpoch = epoch;
          for (const [, prevAc] of inflight.entries()) {
            prevAc.abort();
          }
          inflight.clear();
        }

        if (inflight.has(reqId) || inflight.size >= 2)
          return sendJson(res,409,{ok:false,error:{code:"BUSY"}});
        ac = new AbortController();
        inflight.set(reqId, ac);
        res.on("close", () => {
          if (!res.writableEnded) ac.abort();
        });

        const result = await engine.generateScene({
          requestId: reqId,
          question: body.question,
          previousScene: body.previousScene || null,
          controlEpoch: epoch,
          epochProvider: () => activeEpoch,
          ttlMs: body.ttlMs,
          signal: ac.signal,
        });

        return sendJson(res, 200, Object.assign({ ok: true }, result));
      } catch (err) {
        const code = (err && err.code) || "GENERATE_FAILED";
        const status = code === "QUOTA_EXCEEDED" || code === "INVALID_ASK" || code === "UNSAFE_PAYLOAD" ? 400
          : code === "CANCELLED" ? 499
          : code === "EXPIRED" ? 504
          : code === "LOCAL_MODEL_OFFLINE" ? 503
          : 422;
        return sendJson(res, status, {
          ok: false,
          error: { code, message: (err && err.message) || "Unknown error" },
        });
      } finally {
        if (reqId && inflight.get(reqId) === ac) {
          inflight.delete(reqId);
        }
      }
    }

    if (req.method === "GET") {
      const rel = urlPath === "/" ? "index.html" : urlPath.replace(/^\/+/, "");
      if (!["index.html","app.mjs","styles.css","renderer3d.mjs"].includes(rel)) {
        res.writeHead(404); res.end(); return;
      }
      const resolved = path.resolve(FRONTEND_DIR, rel);
      if (!resolved.startsWith(FRONTEND_DIR) || !fs.existsSync(resolved) || fs.statSync(resolved).isDirectory()) {
        res.writeHead(404, { "Content-Type": "text/plain; charset=utf-8" });
        res.end("Not found");
        return;
      }
      const ext = path.extname(resolved).toLowerCase();
      res.writeHead(200, { "Content-Type": MIME_TYPES[ext] || "application/octet-stream" });
      if (rel==="index.html")
        res.end(fs.readFileSync(resolved,"utf8").replace("</head>",'<meta name="star-session" content="'+sessionKey+'"></head>'));
      else fs.createReadStream(resolved).on("error",()=>res.destroy()).pipe(res);
      return;
    }

    res.writeHead(404, { "Content-Type": "application/json; charset=utf-8" });
    res.end(JSON.stringify({ ok: false, error: { code: "NOT_FOUND", message: "Unknown route" } }));
  });

  return new Promise((resolve, reject) => {
    server.once("error", reject);
    server.listen(port, host, () => {
      const addr = server.address();
      resolve({
        server,
        host,
        sessionKey,
        port: addr.port,
        baseUrl: `http://${host}:${addr.port}`,
        close: () =>
          new Promise((done) => {
            engine.dispose();
            server.close(() => done());
          }),
      });
    });
  });
}

if (require.main === module) {
  const port = Number(process.env.STARMAKING_PORT || DEFAULT_PORT);
  startStarMakingServer({ port })
    .then((handle) => {
      console.log(`[StarMaking] Listening on ${handle.baseUrl} (model=qwen3:8b)`);
    })
    .catch((err) => {
      console.error("[StarMaking] Startup failed:", err);
      process.exitCode = 1;
    });
}

module.exports = {
  DEFAULT_PORT,
  startStarMakingServer,
};
