"use strict";

// RD09 · Local reading transport adapter.
// The host owns authorization, Bridge ControlEpoch and the bound local model
// callback (`explain(ask, { signal })`). This adapter only forwards explicit
// authorized selections, tracks request lifecycles, cancels real AbortSignals,
// and refuses stale/revoked/duplicate results. It performs no I/O, logging,
// memory writes or tool calls.

const STATUS_MESSAGES = {
  "invalid-context": "共读请求上下文无效。",
  "invalid-ask": "共读选段请求格式无效。",
  unauthorized: "共读请求未获授权。",
  revoked: "共读授权已撤销。",
  "session-mismatch": "共读会话不匹配。",
  "stale-epoch": "共读请求的控制代次已过期。",
  "epoch-unavailable": "无法读取当前共读控制代次。",
  "duplicate-request-id": "共读请求编号已被使用，不能复活。",
  cancelled: "共读请求已取消。",
  disposed: "共读传输已经关闭。",
  "explain-failed": "本地讲解失败。",
  "invalid-result": "本地讲解结果无效或不属于当前请求。",
};

class ReadingTransportError extends Error {
  constructor(code, options = undefined) {
    const settings = options && typeof options === "object" ? options : {};
    super(
      STATUS_MESSAGES[code] || "共读传输请求失败。",
      settings.cause === undefined ? undefined : { cause: settings.cause },
    );
    this.name = code === "cancelled" ? "AbortError" : "ReadingTransportError";
    this.code = code;
    this.status = code;
    if (typeof settings.requestId === "string") this.requestId = settings.requestId;
  }
}

function isPlainObject(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function isNonEmptyString(value) {
  return typeof value === "string" && value.trim().length > 0;
}

function isEpoch(value) {
  return Number.isSafeInteger(value) && value >= 0;
}

function makeError(code, requestId = null, cause = undefined) {
  return new ReadingTransportError(code, {
    requestId: typeof requestId === "string" ? requestId : undefined,
    cause,
  });
}

function validateAnchor(anchor) {
  if (!isPlainObject(anchor)) return null;
  const { docId, revision, page, start, end, quote } = anchor;
  if (
    typeof docId !== "string" ||
    docId.length === 0 ||
    docId === "." ||
    docId === ".." ||
    docId.includes("..") ||
    /[\\/:\0]/.test(docId)
  ) {
    return null;
  }
  if (typeof revision !== "string" || !/^[1-9][0-9]*$/.test(revision)) return null;
  if (!Number.isSafeInteger(page) || page < 1) return null;
  if (!Number.isSafeInteger(start) || start < 0) return null;
  if (!Number.isSafeInteger(end) || end <= start) return null;
  if (!isNonEmptyString(quote) || quote.length !== end - start) return null;
  return { docId, revision, page, start, end, quote };
}

function validateAndCloneAsk(ask) {
  if (!isPlainObject(ask)) return null;
  if (!isNonEmptyString(ask.requestId)) return null;
  if (typeof ask.question !== "string" || ask.question.trim().length === 0) return null;
  const anchor = validateAnchor(ask.anchor);
  if (!anchor) return null;
  // Deliberately whitelist only Ask/anchor fields; extra fields (paths, full
  // page text, context metadata, credentials) never cross to `explain`.
  return {
    requestId: ask.requestId,
    anchor,
    question: ask.question,
  };
}

function readSessionId(ctx) {
  if (!isPlainObject(ctx)) return null;
  const candidates = [
    ctx.sessionId,
    ctx.session_id,
    ctx.session && typeof ctx.session === "object" ? ctx.session.id : null,
    ctx.session && typeof ctx.session === "object" ? ctx.session.sessionId : null,
    typeof ctx.session === "string" ? ctx.session : null,
  ];
  for (const value of candidates) {
    if (isNonEmptyString(value)) return value;
  }
  return null;
}

function readContextEpoch(ctx) {
  if (!isPlainObject(ctx)) return null;
  const values = [ctx.epoch, ctx.controlEpoch, ctx.control_epoch];
  for (const value of values) {
    if (value !== undefined && value !== null) return isEpoch(value) ? value : null;
  }
  return null;
}

function cloneExplain(value, entry) {
  if (!isPlainObject(value)) return null;
  if (
    value.requestId !== entry.requestId ||
    value.docId !== entry.docId ||
    value.revision !== entry.revision
  ) {
    return null;
  }
  if (typeof value.answer !== "string") return null;
  if (!Array.isArray(value.citations)) return null;
  const citations = [];
  for (const item of value.citations) {
    if (!isPlainObject(item)) return null;
    const { start, end, quote } = item;
    if (!Number.isSafeInteger(start) || !Number.isSafeInteger(end) || start < 0 || end <= start) {
      return null;
    }
    if (typeof quote !== "string" || quote.length !== end - start) return null;
    citations.push({ start, end, quote });
  }
  // Fresh display-only shape; extra fields on the model result are discarded.
  return {
    requestId: entry.requestId,
    docId: entry.docId,
    revision: entry.revision,
    answer: value.answer,
    citations,
  };
}

function createReadingHandler(deps) {
  if (!isPlainObject(deps)) {
    throw new TypeError("createReadingHandler requires { explain, authorize, currentEpoch }.");
  }
  const { explain, authorize, currentEpoch } = deps;
  if (typeof explain !== "function") throw new TypeError("explain must be a function.");
  if (typeof authorize !== "function") throw new TypeError("authorize must be a function.");
  if (typeof currentEpoch !== "function") throw new TypeError("currentEpoch must be a function.");

  // One handler serves one authenticated reading session. Create a separate
  // handler per session; dispose when the session closes.
  let boundSessionId = null;
  let disposed = false;
  const active = new Map(); // requestId -> request entry
  const usedRequestIds = new Set(); // forever prevents cancelled/finished id revival

  function authorizationAllows(ctx) {
    try {
      const allowed = authorize(ctx);
      // authorize is a synchronous host read. An async/Promise reply is not
      // treated as approval; fail closed instead.
      if (allowed && typeof allowed.then === "function") return false;
      return Boolean(allowed);
    } catch {
      return false;
    }
  }

  function epochNow() {
    try {
      const value = currentEpoch();
      return isEpoch(value) ? { ok: true, value } : { ok: false, value: null };
    } catch {
      return { ok: false, value: null };
    }
  }

  function completionBlocker(entry, ctx) {
    if (disposed) return "disposed";
    const sessionId = readSessionId(ctx);
    if (!sessionId || sessionId !== entry.sessionId || boundSessionId !== entry.sessionId) {
      return "session-mismatch";
    }
    if (!authorizationAllows(ctx)) return "revoked";
    const ctxEpoch = readContextEpoch(ctx);
    const current = epochNow();
    if (!current.ok) return "epoch-unavailable";
    if (ctxEpoch !== entry.epoch || current.value !== entry.epoch) return "stale-epoch";
    return null;
  }

  function settleResolve(entry, value) {
    if (entry.settled) return;
    entry.settled = true;
    active.delete(entry.requestId);
    entry.resolve(value);
  }

  function settleReject(entry, code, cause = undefined) {
    if (entry.settled) return;
    entry.settled = true;
    active.delete(entry.requestId);
    entry.reject(makeError(code, entry.requestId, cause));
  }

  function handleExplainSuccess(entry, ctx, value) {
    if (entry.settled) return;
    const blocker = completionBlocker(entry, ctx);
    if (blocker) {
      settleReject(entry, blocker);
      return;
    }
    const clean = cloneExplain(value, entry);
    if (!clean) {
      settleReject(entry, "invalid-result");
      return;
    }
    settleResolve(entry, clean);
  }

  function handleExplainError(entry, ctx, error) {
    if (entry.settled) return;
    const blocker = completionBlocker(entry, ctx);
    if (blocker) {
      settleReject(entry, blocker, error);
      return;
    }
    settleReject(entry, "explain-failed", error);
  }

  function ask(ctx, inputAsk) {
    const candidateId =
      isPlainObject(inputAsk) && typeof inputAsk.requestId === "string"
        ? inputAsk.requestId
        : null;
    if (disposed) {
      return Promise.reject(makeError("disposed", candidateId));
    }
    if (!isPlainObject(ctx)) {
      return Promise.reject(makeError("invalid-context", candidateId));
    }
    const sessionId = readSessionId(ctx);
    const ctxEpoch = readContextEpoch(ctx);
    if (!sessionId || ctxEpoch === null) {
      return Promise.reject(makeError("invalid-context", candidateId));
    }
    if (boundSessionId !== null && sessionId !== boundSessionId) {
      return Promise.reject(makeError("session-mismatch", candidateId));
    }
    if (!authorizationAllows(ctx)) {
      return Promise.reject(makeError("unauthorized", candidateId));
    }
    const current = epochNow();
    if (!current.ok) {
      return Promise.reject(makeError("epoch-unavailable", candidateId));
    }
    if (current.value !== ctxEpoch) {
      return Promise.reject(makeError("stale-epoch", candidateId));
    }
    const safeAsk = validateAndCloneAsk(inputAsk);
    if (!safeAsk) {
      return Promise.reject(makeError("invalid-ask", candidateId));
    }
    if (usedRequestIds.has(safeAsk.requestId) || active.has(safeAsk.requestId)) {
      return Promise.reject(makeError("duplicate-request-id", safeAsk.requestId));
    }

    if (boundSessionId === null) boundSessionId = sessionId;
    usedRequestIds.add(safeAsk.requestId);
    const controller = new AbortController();
    let resolveAsk;
    let rejectAsk;
    const askPromise = new Promise((resolve, reject) => {
      resolveAsk = resolve;
      rejectAsk = reject;
    });
    const entry = {
      requestId: safeAsk.requestId,
      docId: safeAsk.anchor.docId,
      revision: safeAsk.anchor.revision,
      sessionId,
      epoch: ctxEpoch,
      controller,
      ctx,
      settled: false,
      resolve: resolveAsk,
      reject: rejectAsk,
    };
    active.set(entry.requestId, entry);

    let explainPromise;
    try {
      // Only the sanitized Ask and the real AbortSignal cross the model boundary.
      explainPromise = explain(safeAsk, { signal: controller.signal });
    } catch (error) {
      handleExplainError(entry, ctx, error);
      return askPromise;
    }
    Promise.resolve(explainPromise).then(
      (value) => handleExplainSuccess(entry, ctx, value),
      (error) => handleExplainError(entry, ctx, error),
    );
    return askPromise;
  }

  function cancel(ctx, requestId) {
    const id = typeof requestId === "string" ? requestId : null;
    if (disposed) return { cancelled: false, status: "disposed", requestId: id };
    const sessionId = readSessionId(ctx);
    if (!sessionId) return { cancelled: false, status: "invalid-context", requestId: id };
    if (boundSessionId !== null && sessionId !== boundSessionId) {
      return { cancelled: false, status: "session-mismatch", requestId: id };
    }
    if (!isNonEmptyString(requestId)) {
      return { cancelled: false, status: "invalid-request-id", requestId: id };
    }
    const entry = active.get(requestId);
    if (!entry) return { cancelled: false, status: "not-found", requestId };
    if (entry.sessionId !== sessionId) {
      return { cancelled: false, status: "session-mismatch", requestId };
    }
    // Cancellation has priority over authorization/epoch rechecks; it aborts
    // the real model signal synchronously and settles the ask exactly once.
    entry.settled = true;
    active.delete(requestId);
    try {
      entry.controller.abort();
    } catch {
      // The abort still settles the pending ask below even if a listener throws.
    }
    entry.reject(makeError("cancelled", requestId));
    return { cancelled: true, status: "cancelled", requestId };
  }

  function dispose() {
    if (disposed) return { disposed: true, aborted: 0 };
    disposed = true;
    const entries = Array.from(active.values());
    active.clear();
    let aborted = 0;
    for (const entry of entries) {
      if (entry.settled) continue;
      entry.settled = true;
      try {
        entry.controller.abort();
      } catch {
        // Ignore listener exceptions; still settle the pending ask.
      }
      if (entry.controller.signal.aborted) aborted += 1;
      entry.reject(makeError("disposed", entry.requestId));
    }
    return { disposed: true, aborted };
  }

  return { ask, cancel, dispose };
}

module.exports = { createReadingHandler, ReadingTransportError };
