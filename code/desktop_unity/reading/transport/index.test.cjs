"use strict";

const test = require("node:test");
const assert = require("node:assert/strict");
const { spawnSync } = require("node:child_process");
const fs = require("node:fs");
const path = require("node:path");
const { createReadingHandler, ReadingTransportError } = require("./index.cjs");

const QUOTE = "先核对潮位尺读数，再记录风向与浪高。";
const SECRET_PATH = "C:/private/alice/book.pdf";
const SECRET_FULLTEXT = "未授权整页全文-不能送出";
const SECRET_CTX = "ctx-token-secret-不能外传";

function makeCtx(overrides = {}) {
  return { sessionId: "sess-synthetic-A", epoch: 7, ...overrides };
}

function makeAsk(requestId = "req-1", overrides = {}) {
  const base = {
    requestId,
    anchor: {
      docId: "synthetic-doc",
      revision: "1",
      page: 2,
      start: 50,
      end: 68,
      quote: QUOTE,
    },
    question: "这句话强调什么？",
  };
  return {
    ...base,
    ...overrides,
    anchor: { ...base.anchor, ...(overrides.anchor || {}) },
  };
}

function makeExplain(ask, answer = "合成讲解：先核对潮位尺，再记录风向与浪高。") {
  return {
    requestId: ask.requestId,
    docId: ask.anchor.docId,
    revision: ask.anchor.revision,
    answer,
    citations: [{ start: ask.anchor.start, end: ask.anchor.end, quote: ask.anchor.quote }],
  };
}

function deferred() {
  let resolve;
  let reject;
  const promise = new Promise((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

async function expectReject(promise, code, expectedName = "ReadingTransportError") {
  await assert.rejects(promise, (error) => {
    assert.ok(error instanceof ReadingTransportError || error instanceof Error);
    assert.equal(error.code, code);
    assert.equal(error.status, code);
    assert.equal(error.name, expectedName);
    assert.equal(error.message.includes(QUOTE), false);
    assert.equal(error.message.includes(SECRET_PATH), false);
    assert.equal(error.message.includes(SECRET_FULLTEXT), false);
    assert.equal(error.message.includes(SECRET_CTX), false);
    return true;
  });
}

test("success: authorized explicit selection forwards only whitelisted Ask fields and sanitized Explain", async () => {
  let receivedAsk = null;
  let receivedOptions = null;
  const authorizeCalls = [];
  let epochCalls = 0;
  const ctx = makeCtx({
    accessToken: SECRET_CTX,
    path: SECRET_PATH,
    fullText: SECRET_FULLTEXT,
  });
  const inputAsk = makeAsk("req-success", {
    question: "这句话强调什么？",
    extraAsk: SECRET_CTX,
    ctx,
    filePath: SECRET_PATH,
    anchor: {
      fullText: SECRET_FULLTEXT,
      path: SECRET_PATH,
      extraAnchor: "must-not-forward",
    },
  });
  const handler = createReadingHandler({
    authorize(inputCtx) {
      authorizeCalls.push(inputCtx);
      return true;
    },
    currentEpoch() {
      epochCalls += 1;
      return 7;
    },
    async explain(ask, options) {
      receivedAsk = ask;
      receivedOptions = options;
      return {
        ...makeExplain(ask, "合成讲解：先核对潮位尺，再记录风向与浪高。"),
        raw: "must-drop",
        prompt: "must-drop",
        citations: [{ start: 50, end: 68, quote: QUOTE, extraCitation: "drop", path: SECRET_PATH }],
        memory: "must-not-store",
      };
    },
  });

  const result = await handler.ask(ctx, inputAsk);
  assert.deepEqual(result, {
    requestId: "req-success",
    docId: "synthetic-doc",
    revision: "1",
    answer: "合成讲解：先核对潮位尺，再记录风向与浪高。",
    citations: [{ start: 50, end: 68, quote: QUOTE }],
  });
  assert.deepEqual(Object.keys(result).sort(), ["answer", "citations", "docId", "requestId", "revision"]);
  assert.deepEqual(Object.keys(result.citations[0]).sort(), ["end", "quote", "start"]);
  assert.deepEqual(Object.keys(receivedAsk).sort(), ["anchor", "question", "requestId"]);
  assert.deepEqual(Object.keys(receivedAsk.anchor).sort(), ["docId", "end", "page", "quote", "revision", "start"]);
  assert.equal(receivedAsk.requestId, "req-success");
  assert.equal(receivedAsk.question, "这句话强调什么？");
  assert.equal(receivedAsk.anchor.quote, QUOTE);
  const wire = JSON.stringify(receivedAsk);
  for (const secret of [SECRET_PATH, SECRET_FULLTEXT, SECRET_CTX, "extraAsk", "extraAnchor", "fullText", "filePath"]) {
    assert.equal(wire.includes(secret), false, `Ask leaked ${secret}`);
  }
  assert.deepEqual(Object.keys(receivedOptions), ["signal"]);
  assert.ok(receivedOptions.signal instanceof AbortSignal);
  assert.equal(receivedOptions.signal.aborted, false);
  assert.equal(authorizeCalls.length, 2);
  assert.equal(authorizeCalls[0], ctx);
  assert.equal(authorizeCalls[1], ctx);
  assert.equal(epochCalls, 2);
  assert.equal(ctx.sessionId, "sess-synthetic-A");
  assert.equal(inputAsk.anchor.quote, QUOTE);
});

test("unauthorized, invalid context/ask, and stale epoch reject before explain", async () => {
  const cases = [];
  const make = (explainImpl, opts = {}) =>
    createReadingHandler({
      explain: explainImpl,
      authorize: opts.authorize || (() => true),
      currentEpoch: opts.currentEpoch || (() => 7),
    });

  // Invalid contexts
  for (const [label, ctx] of [
    ["null ctx", null],
    ["missing sessionId", { epoch: 7 }],
    ["empty sessionId", { sessionId: "   ", epoch: 7 }],
    ["missing epoch", { sessionId: "s" }],
    ["negative epoch", { sessionId: "s", epoch: -1 }],
    ["non-integer epoch", { sessionId: "s", epoch: 7.5 }],
  ]) {
    let explainCalls = 0;
    await expectReject(
      make(async () => {
        explainCalls += 1;
        return null;
      }).ask(ctx, makeAsk("id-" + label)),
      "invalid-context",
    );
    cases.push([label, explainCalls]);
  }

  // Unauthorized false / throw / async Promise resolved or rejected (fail closed, observed)
  for (const authorize of [
    () => false,
    () => { throw new Error("auth backend down"); },
    async () => true,
    () => Promise.reject(new Error("offline auth promise")),
  ]) {
    let explainCalls = 0;
    await expectReject(
      make(async () => {
        explainCalls += 1;
        return null;
      }, { authorize }).ask(makeCtx(), makeAsk("id-unauthorized")),
      "unauthorized",
    );
    assert.equal(explainCalls, 0);
  }

  // Epoch unreadable (including async rejection) or already stale at entry
  for (const currentEpoch of [
    () => { throw new Error("epoch down"); },
    () => "7",
    () => 8,
    () => Promise.reject(new Error("offline epoch promise")),
  ]) {
    let explainCalls = 0;
    await expectReject(
      make(async () => {
        explainCalls += 1;
        return null;
      }, { currentEpoch }).ask(makeCtx(), makeAsk("id-epoch")),
      currentEpoch.toString().includes("8") ? "stale-epoch" : "epoch-unavailable",
    );
    assert.equal(explainCalls, 0);
  }

  // Unauthorized/invalid requests must not poison request ids or bind a session.
  let explainSeen = 0;
  const handler = make(async (ask) => {
    explainSeen += 1;
    return makeExplain(ask);
  });
  await expectReject(handler.ask(makeCtx(), makeAsk("id-reuse-after-invalid", { question: "" })), "invalid-ask");
  assert.equal(explainSeen, 0);
  const recovered = await handler.ask(makeCtx({ sessionId: "sess-first-valid" }), makeAsk("id-reuse-after-invalid"));
  assert.equal(recovered.answer.startsWith("合成讲解"), true);
  assert.equal(explainSeen, 1);

  // Malformed asks never reach explain.
  const malformed = [
    null,
    {},
    makeAsk("id-bad-request", { requestId: "" }),
    makeAsk("id-bad-question", { question: "   " }),
    makeAsk("id-bad-quote-len", { anchor: { quote: `${QUOTE}多` } }),
    makeAsk("id-bad-range", { anchor: { end: 50, quote: "" } }),
    makeAsk("id-bad-offset", { anchor: { start: -1, end: 17, quote: QUOTE.slice(0, 17) } }),
    makeAsk("id-bad-doc", { anchor: { docId: "C:/private/book.pdf" } }),
    makeAsk("id-bad-revision", { anchor: { revision: "0" } }),
    makeAsk("id-bad-page", { anchor: { page: 0 } }),
  ];
  for (const ask of malformed) {
    let calls = 0;
    await expectReject(
      make(async () => {
        calls += 1;
        return null;
      }).ask(makeCtx(), ask),
      "invalid-ask",
    );
    assert.equal(calls, 0);
  }
  assert.equal(cases.every(([, calls]) => calls === 0), true);
});

test("revocation after initial authorization blocks late Explain without display; completion auth throw also blocks", async () => {
  let allowed = true;
  let explainCalls = 0;
  let pending = null;
  const handler = createReadingHandler({
    explain(ask, { signal }) {
      explainCalls += 1;
      pending = deferred();
      return pending.promise.then(() => makeExplain(ask, "不应展示的撤权后结果"));
    },
    authorize: () => allowed,
    currentEpoch: () => 7,
  });
  const ctx = makeCtx();
  const askPromise = handler.ask(ctx, makeAsk("req-revoked"));
  await Promise.resolve();
  assert.equal(explainCalls, 1);
  allowed = false;
  pending.resolve({});
  await expectReject(askPromise, "revoked");

  // A new request after revocation is rejected as unauthorized.
  await expectReject(handler.ask(ctx, makeAsk("req-after-revoke")), "unauthorized");

  // Authorization callback throwing at completion is also treated as revoked.
  let authorizeMode = "allow";
  let pending2;
  const handler2 = createReadingHandler({
    explain(ask) {
      pending2 = deferred();
      return pending2.promise.then(() => makeExplain(ask, "不应展示"));
    },
    authorize() {
      if (authorizeMode === "throw") throw new Error("auth state unavailable");
      return true;
    },
    currentEpoch: () => 7,
  });
  const p2 = handler2.ask(makeCtx(), makeAsk("req-auth-throw"));
  await Promise.resolve();
  authorizeMode = "throw";
  pending2.resolve({});
  await expectReject(p2, "revoked");
});

test("session mismatch blocks cross-session ask/cancel and mutated ctx without aborting the owner", async () => {
  const ctxA = makeCtx({ sessionId: "sess-A" });
  const ctxB = makeCtx({ sessionId: "sess-B" });
  let explainCalls = 0;
  let pendingA = null;
  let pendingB = null;
  const handler = createReadingHandler({
    explain(ask) {
      explainCalls += 1;
      const gate = deferred();
      if (ask.requestId === "req-A") pendingA = gate;
      else pendingB = gate;
      return gate.promise.then(() => makeExplain(ask));
    },
    authorize: () => true,
    currentEpoch: () => 7,
  });

  const askA = handler.ask(ctxA, makeAsk("req-A"));
  await Promise.resolve();
  assert.equal(explainCalls, 1);
  await expectReject(handler.ask(ctxB, makeAsk("req-B")), "session-mismatch");
  assert.equal(explainCalls, 1);
  const mismatchCancel = handler.cancel(ctxB, "req-A");
  assert.deepEqual(mismatchCancel, { cancelled: false, status: "session-mismatch", requestId: "req-A" });
  const badCancel = handler.cancel(null, "req-A");
  assert.deepEqual(badCancel, { cancelled: false, status: "invalid-context", requestId: "req-A" });
  // Owner's request remains live and can complete.
  pendingA.resolve();
  const result = await askA;
  assert.equal(result.answer.startsWith("合成讲解"), true);

  // Even after completion, handler remains bound to session A.
  await expectReject(handler.ask(ctxB, makeAsk("req-B2")), "session-mismatch");
  assert.equal(explainCalls, 1);

  // A context whose session id mutates while in flight is rejected at completion.
  const mutableCtx = makeCtx({ sessionId: "sess-mutable" });
  let pendingMutable = null;
  const handler2 = createReadingHandler({
    explain(ask) {
      pendingMutable = deferred();
      return pendingMutable.promise.then(() => makeExplain(ask));
    },
    authorize: () => true,
    currentEpoch: () => 7,
  });
  const mutableAsk = handler2.ask(mutableCtx, makeAsk("req-mutable"));
  await Promise.resolve();
  mutableCtx.sessionId = "sess-other";
  pendingMutable.resolve();
  await expectReject(mutableAsk, "session-mismatch");
});

test("stale epoch late result is rejected; concurrent requests are isolated and current epoch remains usable", async () => {
  let epoch = 3;
  const requests = new Map();
  let explainCalls = 0;
  const handler = createReadingHandler({
    explain(ask) {
      explainCalls += 1;
      const gate = deferred();
      requests.set(ask.requestId, gate);
      return gate.promise.then(() => makeExplain(ask));
    },
    authorize: () => true,
    currentEpoch: () => epoch,
  });
  const ctx3 = makeCtx({ sessionId: "sess-concurrent", epoch: 3 });

  // Concurrent A and B; cancel A, B succeeds; late A outcome is ignored.
  const promiseA = handler.ask(ctx3, makeAsk("req-A"));
  const promiseB = handler.ask(ctx3, makeAsk("req-B"));
  await Promise.resolve();
  assert.equal(explainCalls, 2);
  const cancelA = handler.cancel(ctx3, "req-A");
  assert.deepEqual(cancelA, { cancelled: true, status: "cancelled", requestId: "req-A" });
  await expectReject(promiseA, "cancelled", "AbortError");
  requests.get("req-B").resolve();
  const resultB = await promiseB;
  assert.equal(resultB.requestId, "req-B");
  requests.get("req-A").resolve();
  await new Promise((resolve) => setImmediate(resolve));
  assert.equal(handler.cancel(ctx3, "req-A").status, "not-found");

  // Late result after epoch advances is rejected even though authorized/session valid.
  const oldPromise = handler.ask(ctx3, makeAsk("req-old-epoch"));
  await Promise.resolve();
  epoch = 4;
  const ctx4 = makeCtx({ sessionId: "sess-concurrent", epoch: 4 });
  const newPromise = handler.ask(ctx4, makeAsk("req-new-epoch"));
  requests.get("req-new-epoch").resolve();
  const newResult = await newPromise;
  assert.equal(newResult.requestId, "req-new-epoch");
  requests.get("req-old-epoch").resolve();
  await expectReject(oldPromise, "stale-epoch");
  // Old epoch context is rejected before starting explain.
  const before = explainCalls;
  await expectReject(handler.ask(ctx3, makeAsk("req-old-entry")), "stale-epoch");
  assert.equal(explainCalls, before);

  // Mutating ctx.epoch while the model is in flight also discards the result.
  const mutableEpochCtx = makeCtx({ sessionId: "sess-concurrent", epoch: 4 });
  const ctxEpochPromise = handler.ask(mutableEpochCtx, makeAsk("req-ctx-epoch-mutated"));
  await Promise.resolve();
  mutableEpochCtx.epoch = 5;
  requests.get("req-ctx-epoch-mutated").resolve();
  await expectReject(ctxEpochPromise, "stale-epoch");
});

test("cancel priority: real signal abort synchronously, settle once, duplicate/cancelled ids cannot revive, cancel works after revoke", async () => {
  let allowed = true;
  let explainCalls = 0;
  let capturedSignal = null;
  let abortEvents = 0;
  let pending = null;
  const handler = createReadingHandler({
    explain(ask, { signal }) {
      explainCalls += 1;
      capturedSignal = signal;
      signal.addEventListener("abort", () => {
        abortEvents += 1;
      }, { once: true });
      pending = deferred();
      return pending.promise.then(() => makeExplain(ask));
    },
    authorize: () => allowed,
    currentEpoch: () => 7,
  });
  const ctx = makeCtx({ sessionId: "sess-cancel" });
  let settlements = 0;
  const askPromise = handler.ask(ctx, makeAsk("req-cancel"));
  askPromise.then(() => { settlements += 1; }, () => { settlements += 1; });
  await Promise.resolve();
  assert.equal(explainCalls, 1);
  assert.equal(capturedSignal.aborted, false);

  if (allowed) allowed = false; // cancel must still work after revocation
  const cancelResult = handler.cancel(ctx, "req-cancel");
  assert.deepEqual(cancelResult, { cancelled: true, status: "cancelled", requestId: "req-cancel" });
  assert.equal(capturedSignal.aborted, true);
  assert.equal(abortEvents, 1);
  await expectReject(askPromise, "cancelled", "AbortError");
  assert.equal(settlements, 1);
  // Late resolve/reject from the cancelled model request must not revive or double-settle.
  pending.resolve();
  pending.reject(new Error("late"));
  await new Promise((resolve) => setImmediate(resolve));
  assert.equal(settlements, 1);
  assert.equal(abortEvents, 1);
  assert.deepEqual(handler.cancel(ctx, "req-cancel"), { cancelled: false, status: "not-found", requestId: "req-cancel" });

  // Reusing a cancelled request id is rejected and never reaches explain.
  await expectReject(
    handler.ask(makeCtx({ sessionId: "sess-cancel", epoch: 7 }), makeAsk("req-cancel")),
    allowed ? "duplicate-request-id" : "unauthorized",
  );
  // Restore auth to verify duplicate-id rejection specifically and invalid id handling.
  allowed = true;
  await expectReject(handler.ask(ctx, makeAsk("req-cancel")), "duplicate-request-id");
  assert.equal(explainCalls, 1);
  assert.deepEqual(handler.cancel(ctx, ""), { cancelled: false, status: "invalid-request-id", requestId: "" });
  assert.deepEqual(handler.cancel(ctx, "missing-id"), { cancelled: false, status: "not-found", requestId: "missing-id" });

  // Fresh id works; duplicate active id while pending is rejected without disturbing first.
  const freshPromise = handler.ask(ctx, makeAsk("req-fresh"));
  await Promise.resolve();
  await expectReject(handler.ask(ctx, makeAsk("req-fresh")), "duplicate-request-id");
  assert.equal(explainCalls, 2);
  pending.resolve();
  assert.equal((await freshPromise).requestId, "req-fresh");
  // Completed id cannot revive either.
  await expectReject(handler.ask(ctx, makeAsk("req-fresh")), "duplicate-request-id");
  assert.equal(explainCalls, 2);
});

test("explain failure, synchronous throw, and malformed/mismatched results reject safely; valid result sanitized", async () => {
  const ctx = makeCtx({ sessionId: "sess-errors" });
  let mode = "reject";
  let calls = 0;
  const handler = createReadingHandler({
    explain(ask) {
      calls += 1;
      if (mode === "throw") throw new Error(`model failed with secret ${QUOTE} ${SECRET_PATH}`);
      if (mode === "reject") return Promise.reject(new Error(`offline ${SECRET_FULLTEXT}`));
      if (mode === "null") return Promise.resolve(null);
      if (mode === "wrong-id") return Promise.resolve({ ...makeExplain(ask), requestId: "other" });
      if (mode === "wrong-doc") return Promise.resolve({ ...makeExplain(ask), docId: "other-doc" });
      if (mode === "bad-answer") return Promise.resolve({ ...makeExplain(ask), answer: 42 });
      if (mode === "bad-citations") return Promise.resolve({ ...makeExplain(ask), citations: "none" });
      if (mode === "bad-citation-entry") return Promise.resolve({ ...makeExplain(ask), citations: [{ start: 50, end: 68, quote: "wrong" }] });
      if (mode === "ok") return Promise.resolve({ ...makeExplain(ask), extra: "drop" });
      return Promise.resolve(makeExplain(ask));
    },
    authorize: () => true,
    currentEpoch: () => 7,
  });

  for (const [label, nextMode, expected] of [
    ["reject", "reject", "explain-failed"],
    ["sync throw", "throw", "explain-failed"],
    ["null result", "null", "invalid-result"],
    ["wrong requestId", "wrong-id", "invalid-result"],
    ["wrong docId", "wrong-doc", "invalid-result"],
    ["bad answer type", "bad-answer", "invalid-result"],
    ["bad citations type", "bad-citations", "invalid-result"],
    ["bad citation entry", "bad-citation-entry", "invalid-result"],
  ]) {
    mode = nextMode;
    const before = calls;
    await expectReject(handler.ask(ctx, makeAsk(`req-error-${label.replace(/\s+/g, "-")}`)), expected);
    assert.equal(calls, before + 1);
  }
  assert.equal(calls, 8);

  mode = "ok";
  const result = await handler.ask(ctx, makeAsk("req-error-ok"));
  assert.deepEqual(result, {
    requestId: "req-error-ok",
    docId: "synthetic-doc",
    revision: "1",
    answer: makeExplain(makeAsk("req-error-ok")).answer,
    citations: [{ start: 50, end: 68, quote: QUOTE }],
  });
  assert.equal(Object.hasOwn(result, "extra"), false);
  assert.equal(calls, 9);
});

test("dispose aborts all active requests synchronously once, is idempotent, and blocks later calls", async () => {
  const ctx = makeCtx({ sessionId: "sess-dispose" });
  const gates = [];
  const signals = [];
  let abortA = 0;
  let abortB = 0;
  let calls = 0;
  const handler = createReadingHandler({
    explain(ask, { signal }) {
      calls += 1;
      signals.push(signal);
      const gate = deferred();
      gates.push(gate);
      signal.addEventListener("abort", () => {
        if (ask.requestId === "req-dispose-A") abortA += 1;
        if (ask.requestId === "req-dispose-B") abortB += 1;
      });
      return gate.promise.then(() => makeExplain(ask));
    },
    authorize: () => true,
    currentEpoch: () => 7,
  });
  const first = handler.ask(ctx, makeAsk("req-dispose-done"));
  gates[0].resolve();
  assert.equal((await first).requestId, "req-dispose-done");
  const promiseA = handler.ask(ctx, makeAsk("req-dispose-A"));
  const promiseB = handler.ask(ctx, makeAsk("req-dispose-B"));
  await Promise.resolve();
  assert.equal(calls, 3);
  const disposeResult = handler.dispose();
  assert.deepEqual(disposeResult, { disposed: true, aborted: 2 });
  assert.equal(signals[1].aborted, true);
  assert.equal(signals[2].aborted, true);
  assert.equal(signals[0].aborted, false);
  assert.equal(abortA, 1);
  assert.equal(abortB, 1);
  await expectReject(promiseA, "disposed");
  await expectReject(promiseB, "disposed");
  gates[1].resolve();
  gates[2].reject(new Error("late after dispose"));
  await new Promise((resolve) => setImmediate(resolve));
  assert.equal(abortA, 1);
  assert.equal(abortB, 1);
  assert.deepEqual(handler.dispose(), { disposed: true, aborted: 0 });
  await expectReject(handler.ask(ctx, makeAsk("req-after-dispose")), "disposed");
  assert.deepEqual(handler.cancel(ctx, "req-dispose-A"), { cancelled: false, status: "disposed", requestId: "req-dispose-A" });
  assert.equal(calls, 3);
});

test("reentrant callbacks: dispose inside authorize or currentEpoch prevents explain; ctx mutation is rechecked", async () => {
  let explainCalls = 0;
  const makeExplainSpy = () => {
    explainCalls += 1;
    return Promise.resolve({ requestId: "x", docId: "synthetic-doc", revision: "1", answer: "bad", citations: [] });
  };

  // authorize -> handler.dispose() -> return true: disposed must win and explain must not run.
  let handlerA;
  handlerA = createReadingHandler({
    explain: makeExplainSpy,
    authorize() {
      handlerA.dispose();
      return true;
    },
    currentEpoch: () => 1,
  });
  await expectReject(
    handlerA.ask(makeCtx({ sessionId: "sess-reentrant-a", epoch: 1 }), makeAsk("req-reentrant-a")),
    "disposed",
  );
  assert.equal(explainCalls, 0);

  // authorize -> dispose -> return false: disposed still wins over an authorization refusal.
  let handlerAF;
  handlerAF = createReadingHandler({
    explain: makeExplainSpy,
    authorize() {
      handlerAF.dispose();
      return false;
    },
    currentEpoch: () => 1,
  });
  await expectReject(
    handlerAF.ask(makeCtx({ sessionId: "sess-reentrant-af", epoch: 1 }), makeAsk("req-reentrant-af")),
    "disposed",
  );
  assert.equal(explainCalls, 0);

  // currentEpoch -> handler.dispose() -> return valid epoch: disposed must win and explain must not run.
  let handlerB;
  handlerB = createReadingHandler({
    explain: makeExplainSpy,
    authorize: () => true,
    currentEpoch() {
      handlerB.dispose();
      return 1;
    },
  });
  await expectReject(
    handlerB.ask(makeCtx({ sessionId: "sess-reentrant-b", epoch: 1 }), makeAsk("req-reentrant-b")),
    "disposed",
  );
  assert.equal(explainCalls, 0);

  // currentEpoch mutates sessionId or ctx.epoch in a callback: recheck before sending.
  const ctxSession = makeCtx({ sessionId: "sess-reentrant-c", epoch: 1 });
  let handlerC;
  handlerC = createReadingHandler({
    explain: makeExplainSpy,
    authorize: () => true,
    currentEpoch() {
      ctxSession.sessionId = "sess-other";
      return 1;
    },
  });
  await expectReject(handlerC.ask(ctxSession, makeAsk("req-reentrant-c")), "session-mismatch");
  assert.equal(explainCalls, 0);

  const ctxEpoch = makeCtx({ sessionId: "sess-reentrant-d", epoch: 1 });
  let handlerD;
  handlerD = createReadingHandler({
    explain: makeExplainSpy,
    authorize: () => true,
    currentEpoch() {
      ctxEpoch.epoch = 2;
      return 1;
    },
  });
  await expectReject(handlerD.ask(ctxEpoch, makeAsk("req-reentrant-d")), "stale-epoch");
  assert.equal(explainCalls, 0);
});

test("result boundary follows RD06: citations must be non-empty and inside selected span, exact UTF-16 slice", async () => {
  const ctx = makeCtx({ sessionId: "sess-result-boundary" });
  const quote2 = "潮位"; // length 2, anchor at [30,32) nonzero offset
  const ask = makeAsk("req-citation-boundary", {
    anchor: { start: 30, end: 32, quote: quote2 },
  });
  let mode = "outside";
  let calls = 0;
  const handler = createReadingHandler({
    explain(askInput) {
      calls += 1;
      const base = makeExplain(askInput, "有效讲解");
      if (mode === "outside") {
        // RD06 counterexample: selection [30,32) but model cites [0,2) with same length.
        return Promise.resolve({ ...base, citations: [{ start: 0, end: 2, quote: "先核" }] });
      }
      if (mode === "wrong-text") {
        return Promise.resolve({ ...base, citations: [{ start: 30, end: 32, quote: "先核" }] });
      }
      if (mode === "empty-citations") {
        return Promise.resolve({ ...base, citations: [] });
      }
      if (mode === "empty-answer") {
        return Promise.resolve({ ...base, answer: "   " });
      }
      if (mode === "partial-overrun") {
        return Promise.resolve({ ...base, citations: [{ start: 30, end: 33, quote: "潮位。" }] });
      }
      if (mode === "long-overrun") {
        return Promise.resolve({ ...base, citations: [{ start: 29, end: 32, quote: "前潮位" }] });
      }
      if (mode === "valid") {
        return Promise.resolve({ ...base, citations: [{ start: 30, end: 32, quote: quote2 }] });
      }
      if (mode === "surrogate-split") {
        return Promise.resolve({ ...base, citations: [{ start: 30, end: 31, quote: "潮" }] });
      }
      return Promise.resolve(base);
    },
    authorize: () => true,
    currentEpoch: () => 7,
  });

  for (const [name, expected] of [
    ["outside", "invalid-result"],
    ["wrong-text", "invalid-result"],
    ["empty-citations", "invalid-result"],
    ["empty-answer", "invalid-result"],
    ["partial-overrun", "invalid-result"],
    ["long-overrun", "invalid-result"],
  ]) {
    mode = name;
    const before = calls;
    await expectReject(handler.ask(ctx, makeAsk(`req-boundary-${name}`, {
      anchor: { start: 30, end: 32, quote: quote2 },
    })), expected);
    assert.equal(calls, before + 1);
  }
  mode = "valid";
  const good = await handler.ask(ctx, makeAsk("req-boundary-valid", {
    anchor: { start: 30, end: 32, quote: quote2 },
  }));
  assert.deepEqual(good.citations, [{ start: 30, end: 32, quote: quote2 }]);

  // UTF-16 surrogate pair boundary must not be split by a citation.
  const emojiQuote = "潮位🌊读数"; // length 6; emoji occupies offsets 2..4
  let surrogateMode = "split";
  const surrogateHandler = createReadingHandler({
    explain(askInput) {
      const base = makeExplain(askInput, "emoji");
      if (surrogateMode === "split") {
        return Promise.resolve({ ...base, citations: [{ start: 12, end: 13, quote: "\ud83c" }] });
      }
      return Promise.resolve({ ...base, citations: [{ start: 12, end: 14, quote: "🌊" }] });
    },
    authorize: () => true,
    currentEpoch: () => 7,
  });
  const emojiAsk = () => makeAsk("req-emoji", {
    anchor: { start: 10, end: 16, quote: emojiQuote },
  });
  await expectReject(surrogateHandler.ask(ctx, emojiAsk()), "invalid-result");
  surrogateMode = "valid";
  const emojiResult = await surrogateHandler.ask(ctx, makeAsk("req-emoji-ok", {
    anchor: { start: 10, end: 16, quote: emojiQuote },
  }));
  assert.deepEqual(emojiResult.citations, [{ start: 12, end: 14, quote: "🌊" }]);
});

test("independent strict Node process observes rejected authorize/currentEpoch promises without crashing", () => {
  const child = spawnSync(
    process.execPath,
    ["--unhandled-rejections=strict", path.join(__dirname, "strict-process-regression.cjs")],
    { encoding: "utf8", timeout: 15000 },
  );
  assert.equal(child.signal, null);
  assert.equal(child.status, 0, `strict child exit ${child.status}\nstdout: ${child.stdout}\nstderr: ${child.stderr}`);
  const result = JSON.parse(child.stdout.trim());
  assert.deepEqual(result, {
    authorizeRejected: "unauthorized",
    epochRejected: "epoch-unavailable",
    completionAuthRejected: "revoked",
    completionEpochRejected: "epoch-unavailable",
    unhandled: 0,
    nextOk: "next-success",
  });
});

test("factory validation and source boundary: no logging, network, file or persistence calls", () => {
  assert.throws(() => createReadingHandler(null), TypeError);
  assert.throws(() => createReadingHandler({}), TypeError);
  assert.throws(() => createReadingHandler({ explain() {}, authorize() {} }), TypeError);
  assert.throws(() => createReadingHandler({ explain: null, authorize() {}, currentEpoch() { return 0; } }), TypeError);
  const source = fs.readFileSync(path.join(__dirname, "index.cjs"), "utf8");
  for (const forbidden of ["console.", "process.stdout", "process.stderr", "fetch(", "require(", "node:http", "node:fs", "writeFile", "appendFile", "localStorage", "sessionStorage", "indexedDB"]) {
    assert.equal(source.includes(forbidden), false, `transport source contains forbidden ${forbidden}`);
  }
  assert.equal(typeof createReadingHandler, "function");
  assert.equal(typeof ReadingTransportError, "function");
});
