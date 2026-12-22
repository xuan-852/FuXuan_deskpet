"use strict";
const { test } = require("node:test");
const assert = require("node:assert/strict");
const { randomUUID } = require("node:crypto");
const { EventEmitter } = require("node:events");
const { serve, bindSession } = require("./preview.cjs");
const { createReadingHandler } = require("../../../code/desktop_unity/reading/transport/index.cjs");
const { createReadingModel } = require("../../../code/desktop_unity/reading/ollama/index.cjs");

const citation = { start: 60, end: 62, quote: "原句" };
const ask = { requestId: "qa1", question: "说明含义", anchor: {
  docId: "private-id", revision: "1", page: 2, ...citation } };

test("native preview serves app assets only and rejects other origins or missing host authorization", async t => {
  const token = randomUUID();
  let calls = 0;
  const server = await serve({ token, dispatch: async () => { calls++; return true; } });
  t.after(() => { server.close(); server.closeAllConnections(); });
  const origin = "http://127.0.0.1:" + server.address().port;
  for (const path of ["/app/", "/view/index.mjs", "/desk/desk.css", "/source/vendor/pdfjs/build/pdf.worker.min.mjs"]) {
    const r = await fetch(origin + path);
    assert.equal(r.status, 200);
    await r.arrayBuffer();
  }
  for (const path of ["/desk/README.md", "/control/control.test.mjs", "/v1/session", "/app/other"]) {
    assert.equal((await fetch(origin + path)).status, 404);
  }
  const post = (value, from, action) => fetch(origin + "/v1/control", {
    method: "POST", body: JSON.stringify({ action }), headers: {
      "Content-Type": "application/json", Origin: from, "x-bridge-token": value
    }
  });
  assert.equal((await post("", origin, "warm")).status, 403);
  assert.equal((await post(token, "null", "ask")).status, 403);
  assert.equal((await post(token, origin, "unrelated")).status, 400);
  assert.equal(calls, 0);
  assert.equal((await post(token, origin, "warm")).status, 200);
  assert.equal(calls, 1);
});

test("cancellation before send, connection loss, late completion and next ask", async () => {
  const calls = [];
  const model = createReadingModel({ fetchImpl: async (_, req) => {
    const payload = JSON.parse(req.body);
    assert.ok(!req.body.includes("private-id"));
    if (!payload.prompt) return { ok: true, json: async () => ({
      model: payload.model, done: true, done_reason: "load", response: "" }) };
    return new Promise(resolve => calls.push({ signal: req.signal, finish: () => resolve({
      ok: true, json: async () => ({ model: payload.model, done: true, done_reason: "stop",
        response: JSON.stringify({ answer: "回答", citations: [citation] }) })
    }) }));
  } });
  const session = bindSession(createReadingHandler, model);
  const send = (requestId, res = new EventEmitter()) => session.dispatch("ask", { ...ask, requestId }, res);
  assert.ok(await session.dispatch("warm"));
  await session.dispatch("cancel", "early");
  await assert.rejects(send("early"));
  assert.equal(calls.length, 0);
  const res = new EventEmitter();
  const q = send("a", res);
  res.emit("close");
  await assert.rejects(q);
  assert.ok(calls[0].signal.aborted);
  calls[0].finish();
  const old = send("b");
  const latest = send("c");
  assert.ok(calls[1].signal.aborted);
  await assert.rejects(old);
  calls[1].finish();
  calls[2].finish();
  assert.equal((await latest).requestId, "c");
  assert.equal(res.listenerCount("close"), 0);
  await assert.rejects(send("b"));
  const pending = send("d");
  session.dispose();
  await assert.rejects(pending);
  assert.ok(calls[3].signal.aborted);
  await assert.rejects(send("e"));
});
