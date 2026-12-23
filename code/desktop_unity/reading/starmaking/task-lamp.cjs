"use strict";

// Read-only projection from Bridge-confirmed task state to a lamp signal.
// This module is pure data: it never fetches, schedules, spawns, or invokes
// tools. Callers supply snapshots already read from GET /task/{id}; a resolved
// approval only produces a declarative deny descriptor for the existing human
// approval endpoint (POST /task/{id}/approve).

const STATES = Object.freeze({
  UNKNOWN: "unknown",
  MISSING: "missing",
  QUEUED: "queued",
  RUNNING: "running",
  AWAITING_APPROVAL: "awaiting-approval",
  FAILED: "failed",
  CANCELLED: "cancelled",
  DONE: "done",
});

// Lamp words are deliberately separate from the task state names so a caller
// cannot turn any non-success state into "complete" by matching brightness.
const PROFILES = Object.freeze({
  [STATES.UNKNOWN]: Object.freeze({ mode: "unknown", level: null, tone: "unknown", pulse: false, lit: null }),
  [STATES.MISSING]: Object.freeze({ mode: "missing", level: 0, tone: "off", pulse: false, lit: false }),
  [STATES.QUEUED]: Object.freeze({ mode: "waiting", level: 0.2, tone: "warm", pulse: false, lit: true }),
  [STATES.RUNNING]: Object.freeze({ mode: "working", level: 0.55, tone: "warm", pulse: false, lit: true }),
  [STATES.AWAITING_APPROVAL]: Object.freeze({ mode: "attention", level: 0.75, tone: "amber", pulse: true, lit: true }),
  [STATES.FAILED]: Object.freeze({ mode: "failed", level: 0.2, tone: "red", pulse: false, lit: true }),
  [STATES.CANCELLED]: Object.freeze({ mode: "cancelled", level: 0, tone: "off", pulse: false, lit: false }),
  [STATES.DONE]: Object.freeze({ mode: "complete", level: 1, tone: "gold", pulse: false, lit: true }),
});

const DECISIONS = Object.freeze(["allow-once", "allow-always", "deny"]);
const TERMINAL_STATES = new Set([STATES.DONE, STATES.FAILED, STATES.CANCELLED]);

const STATUS_ALIASES = Object.freeze({
  queued: "queued",
  pending: "queued",
  created: "queued",
  running: "running",
  active: "running",
  in_progress: "running",
  "in-progress": "running",
  started: "running",
  done: "done",
  complete: "done",
  completed: "done",
  success: "done",
  succeeded: "done",
  error: "failed",
  failed: "failed",
  failure: "failed",
  cancelled: "cancelled",
  canceled: "cancelled",
  missing: "missing",
  not_found: "missing",
  "not-found": "missing",
  "awaiting-approval": "awaiting-approval",
  awaiting_approval: "awaiting-approval",
  awaiting_confirmation: "awaiting-approval",
  "awaiting-confirmation": "awaiting-approval",
  approval: "awaiting-approval",
  waiting_approval: "awaiting-approval",
  "waiting-for-approval": "awaiting-approval",
});

function isRecord(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function hasOwn(object, key) {
  return Object.prototype.hasOwnProperty.call(object, key);
}

function finiteNumber(value) {
  if (typeof value === "number") return Number.isFinite(value) ? value : null;
  if (typeof value === "string" && value.trim() !== "") {
    const parsed = Number(value);
    return Number.isFinite(parsed) ? parsed : null;
  }
  return null;
}

function parseTime(value) {
  if (typeof value === "number" && Number.isFinite(value)) return value;
  if (typeof value === "string" && value.trim() !== "") {
    const numeric = Number(value);
    if (Number.isFinite(numeric)) return numeric;
    const parsed = Date.parse(value);
    if (Number.isFinite(parsed)) return parsed;
  }
  return null;
}

function safeText(value, maxLength = 2000) {
  if (typeof value === "number" && Number.isFinite(value)) value = String(value);
  if (typeof value !== "string") return "";
  const text = value.replace(/\0/g, "").trim();
  if (text.length <= maxLength) return text;
  return text.slice(0, maxLength) + "…";
}

function safeId(value) {
  const text = safeText(value, 200);
  return text || null;
}

function firstText(...values) {
  for (const value of values) {
    if (value === undefined || value === null) continue;
    const text = safeText(value, 600);
    if (text) return text;
  }
  return "";
}

function firstId(...values) {
  for (const value of values) {
    const id = safeId(value);
    if (id) return id;
  }
  return null;
}

function firstFinite(...values) {
  for (const value of values) {
    const number = finiteNumber(value);
    if (number !== null) return number;
  }
  return null;
}

function looksNotFound(text) {
  return /\bnot\s*found\b|not_found|不存在|找不到/i.test(text);
}

function looksUnavailable(text) {
  return /econn|enotfound|econnreset|etimedout|network|offline|disconnect|connection|socket hang|failed to fetch|fetch failed|timed?\s*out|timeout|unavailable|gateway not connected|not connected|unreachable|read error/i.test(text);
}

function readOrder(input) {
  const seq = firstFinite(
    hasOwn(input, "seq") ? input.seq : undefined,
    hasOwn(input, "eventSeq") ? input.eventSeq : undefined,
    hasOwn(input, "event_seq") ? input.event_seq : undefined,
    hasOwn(input, "sequence") ? input.sequence : undefined,
    hasOwn(input, "revision") ? input.revision : undefined,
    hasOwn(input, "version") ? input.version : undefined,
  );
  let time = null;
  for (const key of ["at", "timestamp", "ts", "updatedAt", "updated_at", "observedAt", "lastActivityAt", "last_activity_at"]) {
    if (!hasOwn(input, key)) continue;
    const parsed = parseTime(input[key]);
    if (parsed === null) continue;
    if ((key === "lastActivityAt" || key === "last_activity_at") && parsed <= 0) continue;
    time = parsed;
    break;
  }
  return { seq, time };
}

function deriveRawStatus(input) {
  if (typeof input === "string") return input;
  for (const key of ["status", "taskStatus", "task_status", "phase", "outcome", "resultStatus"]) {
    if (hasOwn(input, key) && typeof input[key] === "string" && input[key].trim()) return input[key];
  }
  const type = hasOwn(input, "type") && typeof input.type === "string" ? input.type.trim() : "";
  const lowerType = type.toLowerCase();
  if (lowerType.startsWith("task.")) return lowerType.slice("task.".length);
  if (lowerType && !["task", "event", "snapshot", "read", "update", "connect", "reconnect", "disconnect", "disconnected", "stale", "missing"].includes(lowerType)) {
    if (STATUS_ALIASES[lowerType]) return lowerType;
  }
  const event = hasOwn(input, "event") && typeof input.event === "string" ? input.event.trim().toLowerCase() : "";
  if (event.startsWith("task.")) return event.slice("task.".length);
  return "";
}

function normalizeStatus(raw) {
  const key = String(raw || "").trim().toLowerCase();
  if (!key) return null;
  if (key === "unknown") return "unknown";
  return STATUS_ALIASES[key] || null;
}

function approvalHasContent(raw) {
  if (!isRecord(raw)) return false;
  for (const key of ["id", "approvalId", "approval_id", "command", "commandPreview", "command_preview", "title", "slug", "approvalSlug", "kind"]) {
    if (hasOwn(raw, key) && raw[key] !== null && raw[key] !== undefined && String(raw[key]).trim() !== "") return true;
  }
  return false;
}

function projectApproval(raw, taskId, now) {
  if (!approvalHasContent(raw)) return null;
  const id = firstId(raw.id, raw.approvalId, raw.approval_id);
  const kind = safeText(raw.kind ?? raw.approvalSlug ?? raw.approval_slug ?? "plugin", 80) || "plugin";
  const slug = safeText(raw.slug ?? raw.approvalSlug ?? raw.approval_slug ?? "", 120) || null;
  const command = safeText(raw.command ?? raw.commandPreview ?? raw.command_preview ?? "", 2000);
  const title = safeText(raw.title ?? "", 300);
  const description = command || title || slug || kind || "等待确认";
  const cwd = hasOwn(raw, "cwd") ? safeText(raw.cwd, 500) || null : null;
  const host = hasOwn(raw, "host") ? safeText(raw.host, 200) || null : null;
  const createdAtMs = firstFinite(raw.createdAtMs, raw.created_at_ms);
  const expiresAtMs = firstFinite(raw.expiresAtMs, raw.expires_at_ms) ?? 0;
  const expired = expiresAtMs > 0 && now >= expiresAtMs;
  const hasId = id !== null;
  const canDeny = hasId && !expired;
  const deny = {
    decision: "deny",
    approvalId: id,
    taskId: taskId || null,
    available: canDeny,
    label: "拒绝",
  };
  return {
    id,
    kind,
    slug,
    description,
    command,
    title: title || null,
    cwd,
    host,
    createdAtMs,
    expiresAtMs,
    expired,
    canDeny,
    decisions: [...DECISIONS],
    deny,
    reject: { ...deny },
  };
}

function analyze(input, now) {
  if (input === undefined) return { kind: "unknown", taskId: null, order: null, reason: "no-observation" };
  if (input === null) return { kind: "missing", taskId: null, order: null, reason: "missing" };
  if (typeof input === "string") return analyze({ status: input }, now);
  if (!isRecord(input)) return { kind: "unknown", taskId: null, order: null, reason: "malformed" };

  if (input.connected === false || input.online === false || input.type === "disconnect" || input.type === "disconnected") {
    return { kind: "disconnected", taskId: safeId(input.task_id ?? input.taskId), order: null, reason: "disconnected" };
  }
  if (input.stale === true || input.superseded === true || input.type === "stale") {
    return { kind: "stale", taskId: safeId(input.task_id ?? input.taskId), order: null, reason: "stale-event" };
  }

  const taskId = safeId(input.task_id ?? input.taskId ?? input.taskID);
  const order = readOrder(input);

  if (input.type === "missing" || input.missing === true || input.notFound === true || input.not_found === true ||
      input.statusCode === 404 || input.status_code === 404 || input.code === 404) {
    return { kind: "missing", taskId, order, reason: "missing" };
  }

  if (typeof input.success === "boolean" && input.success === false) {
    const error = firstText(input.error, input.errorMessage, input.error_message) || "Bridge request failed";
    if (looksNotFound(error)) return { kind: "missing", taskId, order, reason: "missing", error };
    if (looksUnavailable(error)) return { kind: "unavailable", taskId, order, reason: "unavailable", error };
    return { kind: "task", taskId, order, status: "failed", error, fatal: input.fatal === true, approval: null, activeApproval: false, confirmed: true, reason: "failed" };
  }

  const rawStatus = deriveRawStatus(input);
  const status = normalizeStatus(rawStatus);
  if (!status || status === "unknown") {
    return { kind: "unknown", taskId, order, reason: status === "unknown" ? "unknown-status" : "malformed-status", error: firstText(input.error) || null };
  }
  if (status === "missing") return { kind: "missing", taskId, order, reason: "missing" };

  const approvalRaw = isRecord(input.pendingApproval) ? input.pendingApproval : (isRecord(input.approval) ? input.approval : null);
  const approval = approvalRaw ? projectApproval(approvalRaw, taskId, now) : null;
  const activeApproval = Boolean(approval && !approval.expired);
  const error = firstText(input.error, input.errorMessage, input.error_message);
  const confirmed = input.confirmed !== false && input.unconfirmed !== true;

  return {
    kind: "task",
    taskId,
    order,
    status,
    error: error || null,
    fatal: input.fatal === true,
    approval,
    activeApproval,
    confirmed,
    reason: status,
  };
}

function signalFor(state, detail = {}) {
  const safeState = hasOwn(PROFILES, state) ? state : STATES.UNKNOWN;
  const profile = PROFILES[safeState];
  return {
    state: safeState,
    taskId: detail.taskId || null,
    lampLevel: profile.level,
    lamp: {
      mode: profile.mode,
      level: profile.level,
      tone: profile.tone,
      pulse: profile.pulse,
      lit: profile.lit,
    },
    success: safeState === STATES.DONE,
    failed: safeState === STATES.FAILED,
    missing: safeState === STATES.MISSING,
    awaitingApproval: safeState === STATES.AWAITING_APPROVAL,
    cancelled: safeState === STATES.CANCELLED,
    approval: detail.approval || null,
    error: detail.error || null,
    fatal: detail.fatal === true,
    stale: detail.stale === true,
    reason: detail.reason || safeState,
  };
}

function cloneApproval(approval) {
  if (!approval) return null;
  return {
    ...approval,
    decisions: [...approval.decisions],
    deny: { ...approval.deny },
    reject: { ...approval.reject },
  };
}

function cloneSignal(signal) {
  return {
    ...signal,
    lamp: { ...signal.lamp },
    approval: cloneApproval(signal.approval),
  };
}

function buildTaskSignal(info, taskId) {
  let state = STATES.UNKNOWN;
  let reason = info.reason || "unknown";
  let approval = info.approval || null;
  let error = null;
  let fatal = false;

  if (info.status === "failed") {
    state = STATES.FAILED;
    reason = "failed";
    error = info.error || "task failed";
    fatal = info.fatal === true;
  } else if (info.status === "cancelled") {
    state = STATES.CANCELLED;
    reason = "cancelled";
  } else if (info.status === "done") {
    if (info.activeApproval) {
      state = STATES.AWAITING_APPROVAL;
      reason = "approval-outstanding";
    } else if (!info.confirmed) {
      state = STATES.UNKNOWN;
      reason = "unconfirmed";
      error = info.error || null;
    } else if (info.error || info.fatal) {
      state = STATES.UNKNOWN;
      reason = "inconsistent-done";
      error = info.error || null;
      fatal = info.fatal === true;
    } else {
      state = STATES.DONE;
      reason = "completed";
    }
  } else if (info.status === "queued" || info.status === "running") {
    state = info.activeApproval ? STATES.AWAITING_APPROVAL : info.status;
    reason = info.activeApproval ? "awaiting-approval" : info.status;
  } else if (info.status === "awaiting-approval") {
    state = STATES.AWAITING_APPROVAL;
    reason = "awaiting-approval";
  }

  if (state !== STATES.AWAITING_APPROVAL) {
    const expiredWhileBusy = Boolean(approval && approval.expired && (state === STATES.RUNNING || state === STATES.QUEUED));
    if (!expiredWhileBusy) approval = null;
  }

  return signalFor(state, { taskId, approval, error, fatal, reason });
}

function stateRank(state) {
  if (state === STATES.QUEUED) return 0;
  if (state === STATES.RUNNING || state === STATES.AWAITING_APPROVAL) return 1;
  if (state === STATES.DONE || state === STATES.FAILED || state === STATES.CANCELLED) return 2;
  return null;
}

function projectTaskLamp(snapshot, options = {}) {
  const clock = typeof options.now === "function" ? options.now : () => (typeof options.now === "number" ? options.now : Date.now());
  const now = clock();
  const hintedId = isRecord(snapshot) ? safeId(snapshot.task_id ?? snapshot.taskId ?? snapshot.taskID) : null;
  const optionId = typeof options.taskId === "string" ? safeId(options.taskId) : null;
  if (options.connected === false || options.online === false) {
    return signalFor(STATES.UNKNOWN, { taskId: hintedId ?? optionId, reason: "disconnected" });
  }
  const info = analyze(snapshot, now);
  const fallbackId = info.taskId ?? optionId;
  if (info.kind === "disconnected") return signalFor(STATES.UNKNOWN, { taskId: fallbackId, reason: "disconnected" });
  if (info.kind === "stale") return signalFor(STATES.UNKNOWN, { taskId: fallbackId, stale: true, reason: "stale-event" });
  if (info.kind === "missing") return signalFor(STATES.MISSING, { taskId: fallbackId, reason: "missing" });
  if (info.kind === "unavailable") return signalFor(STATES.UNKNOWN, { taskId: fallbackId, error: info.error, reason: "unavailable" });
  if (info.kind === "unknown") return signalFor(STATES.UNKNOWN, { taskId: fallbackId, error: info.error, reason: info.reason });
  return buildTaskSignal(info, fallbackId);
}

function createTaskLamp(options = {}) {
  const clock = typeof options.now === "function" ? options.now : () => (typeof options.now === "number" ? options.now : Date.now());
  let connected = options.connected !== false;
  let currentTaskId = typeof options.taskId === "string" ? safeId(options.taskId) : null;
  let lastSeq = null;
  let lastTime = null;
  let lastRank = null;
  let terminalStatus = null;
  // Freshness basis survives disconnect/reconnect: lastSeq/lastTime stay,
  // while display rank/terminal locks are cleared only to show unknown.
  let hasObservation = false;
  let awaitingFresh = !connected;
  const retired = new Set();
  let current = signalFor(STATES.UNKNOWN, {
    taskId: currentTaskId,
    reason: connected ? "no-observation" : "disconnected",
  });

  function retire(taskId) {
    if (!taskId) return;
    retired.add(taskId);
    if (retired.size > 64) {
      const oldest = retired.values().next().value;
      retired.delete(oldest);
    }
  }

  function invalidate(reason) {
    lastRank = null;
    terminalStatus = null;
    current = signalFor(STATES.UNKNOWN, { taskId: currentTaskId, reason });
  }

  function recordOrder(order) {
    if (!order) return;
    if (order.seq !== null && order.seq !== undefined) {
      lastSeq = lastSeq === null ? order.seq : Math.max(lastSeq, order.seq);
    }
    if (order.time !== null && order.time !== undefined) {
      lastTime = lastTime === null ? order.time : Math.max(lastTime, order.time);
    }
  }

  function staleCopy(reason) {
    const copy = cloneSignal(current);
    copy.stale = true;
    copy.reason = reason || copy.reason;
    return copy;
  }

  // Freshness needs a comparable field that strictly advances. Equal sequence
  // or time is a replay; an unordered event after ordered history is stale;
  // and a lone field with no matching baseline (seq vs time) cannot prove it
  // is newer after reconnect. Once a fresh observation is accepted, seq/time
  // can be used individually or together to recover the lamp.
  function staleOrder(order) {
    const hasSeq = order.seq !== null && order.seq !== undefined;
    const hasTime = order.time !== null && order.time !== undefined;
    const existingSeq = lastSeq !== null && lastSeq !== undefined;
    const existingTime = lastTime !== null && lastTime !== undefined;
    if (!hasSeq && !hasTime) {
      if (existingSeq || existingTime) return "unordered-after-order";
      if (awaitingFresh && hasObservation) return "awaiting-fresh-observation";
      return null;
    }
    if (hasSeq && existingSeq && order.seq <= lastSeq) return "stale-event";
    if (hasTime && existingTime && order.time < lastTime) return "stale-event";
    if (!existingSeq && !existingTime) return null;
    const seqProves = hasSeq && existingSeq && order.seq > lastSeq;
    const timeProves = hasTime && existingTime && order.time > lastTime;
    return seqProves || timeProves ? null : "stale-event";
  }

  function setConnected(value) {
    const next = value !== false;
    if (next === connected) return cloneSignal(current);
    connected = next;
    awaitingFresh = true;
    if (!connected) {
      invalidate("disconnected");
    } else {
      lastRank = null;
      terminalStatus = null;
      current = signalFor(STATES.UNKNOWN, { taskId: currentTaskId, reason: "awaiting-fresh-observation" });
    }
    return cloneSignal(current);
  }

  function observe(input, observeOptions = {}) {
    if (input === undefined) return cloneSignal(current);
    if (isRecord(input)) {
      if (input.type === "disconnect" || input.type === "disconnected" || input.connected === false || input.online === false) {
        connected = false;
        awaitingFresh = true;
        invalidate("disconnected");
        return cloneSignal(current);
      }
      if (input.type === "connect" || input.type === "reconnect" || input.type === "connected" || input.connected === true || input.online === true) {
        if (!connected) {
          connected = true;
          awaitingFresh = true;
          invalidate("awaiting-fresh-observation");
        }
        const hasTaskFields = hasOwn(input, "status") || hasOwn(input, "task_id") || hasOwn(input, "taskId") ||
          hasOwn(input, "type") && !["connect", "reconnect", "connected", "disconnect", "disconnected"].includes(input.type) ||
          hasOwn(input, "pendingApproval") || hasOwn(input, "approval");
        if (!hasTaskFields) return cloneSignal(current);
      }
    }
    if (!connected) return cloneSignal(current);

    const info = analyze(input, clock());
    if (info.kind === "disconnected") {
      connected = false;
      invalidate("disconnected");
      return cloneSignal(current);
    }
    if (info.kind === "stale") return staleCopy("stale-event");

    const incomingTaskId = info.taskId || null;
    let switched = false;
    if (incomingTaskId && incomingTaskId !== currentTaskId) {
      const explicitActivate = observeOptions.activate === true || (isRecord(input) && input.activate === true);
      if (retired.has(incomingTaskId) && !explicitActivate) return staleCopy("retired-task");
      if (info.order && info.order.time !== null && lastTime !== null && info.order.time < lastTime) {
        return staleCopy("stale-event");
      }
      if (currentTaskId) retire(currentTaskId);
      currentTaskId = incomingTaskId;
      lastSeq = null;
      lastRank = null;
      terminalStatus = null;
      switched = true;
    }

    const order = info.order || { seq: null, time: null };
    if (!switched) {
      const staleReason = staleOrder(order);
      if (staleReason) return staleCopy(staleReason);
    } else if (order.time !== null && lastTime !== null && order.time < lastTime) {
      return staleCopy("stale-event");
    }

    if (info.kind === "missing") {
      current = signalFor(STATES.MISSING, { taskId: incomingTaskId || currentTaskId, reason: "missing" });
      lastRank = null;
      terminalStatus = null;
      recordOrder(order);
      hasObservation = true;
      awaitingFresh = false;
      return cloneSignal(current);
    }
    if (info.kind === "unavailable") {
      current = signalFor(STATES.UNKNOWN, {
        taskId: incomingTaskId || currentTaskId,
        error: info.error || null,
        reason: "unavailable",
      });
      lastRank = null;
      terminalStatus = null;
      recordOrder(order);
      hasObservation = true;
      awaitingFresh = false;
      return cloneSignal(current);
    }
    if (info.kind === "unknown") {
      current = signalFor(STATES.UNKNOWN, {
        taskId: incomingTaskId || currentTaskId,
        error: info.error || null,
        reason: info.reason,
      });
      lastRank = null;
      terminalStatus = null;
      recordOrder(order);
      hasObservation = true;
      awaitingFresh = false;
      return cloneSignal(current);
    }

    const next = buildTaskSignal(info, incomingTaskId || currentTaskId);
    const incomingTerminalKey = TERMINAL_STATES.has(next.state) ? next.state : null;
    if (terminalStatus !== null) {
      if (incomingTerminalKey !== terminalStatus) return staleCopy("terminal-locked");
      recordOrder(order);
      hasObservation = true;
      awaitingFresh = false;
      return cloneSignal(current);
    }

    const rank = stateRank(next.state);
    if (rank !== null && lastRank !== null && rank < lastRank) return staleCopy("status-regressed");

    current = next;
    lastRank = rank;
    recordOrder(order);
    if (incomingTerminalKey !== null) terminalStatus = incomingTerminalKey;
    hasObservation = true;
    awaitingFresh = false;
    return cloneSignal(current);
  }

  function signal() {
    return cloneSignal(current);
  }

  function disconnect() {
    return setConnected(false);
  }

  function reconnect() {
    return setConnected(true);
  }

  return {
    observe,
    setConnected,
    disconnect,
    reconnect,
    signal,
  };
}

module.exports = {
  STATES,
  DECISIONS,
  projectTaskLamp,
  createTaskLamp,
  createTaskLampProjector: createTaskLamp,
};
