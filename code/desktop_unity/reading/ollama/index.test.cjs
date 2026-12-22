"use strict";
const { test } = require("node:test");
const assert = require("node:assert/strict");
const { createReadingModel } = require("./index.cjs");

const quote = "今天下午去图书馆。";
const citation = { start: 18, end: 18 + quote.length, quote };
const ask = { requestId: "qa-id", question: "去哪里？",
  anchor: { docId: "private-doc", revision: "1", page: 1, ...citation } };
const text = JSON.stringify({ answer: "图书馆。", citations: [citation] });
const reply = (response = text, done_reason = "stop") => ({
  ok: true, json: async () => ({ model: "qwen3:8b", done: true, done_reason, response })
});

test("only explicit warmup, same model/context, no passage, expires without polling", async () => {
  const calls = [], times = [];
  let clock = 1;
  const m = createReadingModel({ now: () => clock, onTiming: t => times.push(t),
    fetchImpl: async (url, req) => {
      assert.equal(url, "http://127.0.0.1:11434/api/generate");
      assert.equal(req.redirect, "error");
      const b = JSON.parse(req.body);
      calls.push(b);
      return b.prompt ? reply() : reply("", "load");
    } });
  assert.equal(calls.length, 0);
  assert.deepEqual(await Promise.all([m.warm(), m.warm()]), [true, true]);
  assert.equal((await m.explain(ask)).answer, "图书馆。");
  await m.warm();
  assert.equal(calls.length, 2);
  assert.equal(calls[0].prompt, "");
  assert.equal(calls[1].model, "qwen3:8b");
  assert.equal(calls[1].think, false);
  assert.deepEqual(calls[0].options, calls[1].options);
  assert.equal(calls[0].keep_alive, 120);
  assert.equal(calls[1].format, "json");
  assert.ok(!JSON.stringify(calls).includes("private-doc"));
  assert.ok(!JSON.stringify(times).includes(quote));
  clock += 121000;
  await m.warm();
  assert.equal(calls.length, 3);
});

test("offline warm is throttled, never blocks foreground or retries an ask", async () => {
  let calls = 0;
  const m = createReadingModel({ fetchImpl: async () => (++calls === 1 ? { ok: false } : reply()) });
  assert.equal(await m.warm(), false);
  assert.equal(await m.warm(), false);
  assert.equal((await m.explain(ask)).answer, "图书馆。");
  assert.equal(calls, 2);
});

test("cancel aborts HTTP and late JSON cannot render, next question succeeds", async () => {
  let signal, finish;
  const ac = new AbortController();
  const m = createReadingModel({ fetchImpl: (url, opt) => {
    if (signal) return reply();
    signal = opt.signal;
    return new Promise(r => { finish = r; });
  } });
  const pending = m.explain(ask, { signal: ac.signal });
  ac.abort();
  await assert.rejects(pending, { code: "ABORTED" });
  assert.equal(signal.aborted, true);
  finish(reply());
  assert.equal((await m.explain(ask)).answer, "图书馆。");
});

test("foreground is independent of warmup; dispose cancels preload without unloading shared model", async () => {
  let warmSignal;
  const m = createReadingModel({ fetchImpl: (_, req) => {
    if (JSON.parse(req.body).prompt) return reply();
    warmSignal = req.signal;
    return new Promise((_, reject) => warmSignal.addEventListener("abort", () => reject(warmSignal.reason)));
  } });
  const warm = m.warm();
  assert.equal((await m.explain(ask)).answer, "图书馆。");
  m.dispose();
  assert.equal(await warm, false);
  assert.ok(warmSignal.aborted);
  await assert.rejects(m.explain(ask), { code: "ABORTED" });
});

test("oversize input, partial JSON completion and forged quotes fail closed", async () => {
  let calls = 0;
  const m = createReadingModel({ fetchImpl: async () => ++calls === 1 ?
    reply(text, "length") : reply(text.replace(quote, "虚构")) });
  await assert.rejects(m.explain({ ...ask, question: "长".repeat(3000) }),
    e => e.cause?.code === "SELECTION_TOO_LONG");
  assert.equal(calls, 0);
  await assert.rejects(m.explain(ask), e => e.cause?.code === "INCOMPLETE_MODEL_REPLY");
  await assert.rejects(m.explain(ask), { code: "INVALID_CITATION" });
});
