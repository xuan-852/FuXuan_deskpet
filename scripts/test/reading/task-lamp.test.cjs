"use strict";
const { test } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const {
  STATES,
  projectTaskLamp,
  createTaskLamp,
  createTaskLampProjector,
} = require("../../../code/desktop_unity/reading/starmaking/task-lamp.cjs");

const SAMPLE_TASK = "task-sanitized-001";

function bridge(overrides = {}) {
  return { success: true, task_id: SAMPLE_TASK, status: "running", ...overrides };
}

function approval(overrides = {}) {
  return {
    kind: "exec",
    id: "approval-sanitized-17",
    command: "node scripts/demo-sanitized.cjs --dry-run",
    cwd: "C:\\isolated\\sample",
    host: "demo-host",
    createdAtMs: 900,
    expiresAtMs: 0,
    ...overrides,
  };
}

test("projects missing, failed, awaiting confirmation and completed as separate states", () => {
  const missing = projectTaskLamp({ success: false, error: `task ${SAMPLE_TASK} not found` }, { taskId: SAMPLE_TASK });
  const queued = projectTaskLamp(bridge({ status: "queued" }));
  const running = projectTaskLamp(bridge({ status: "running" }));
  const waiting = projectTaskLamp(bridge({ pendingApproval: approval() }), { now: () => 1000 });
  const failed = projectTaskLamp(bridge({ status: "error", error: "sanitized failure" }));
  const cancelled = projectTaskLamp(bridge({ status: "cancelled", error: "cancelled by user" }));
  const done = projectTaskLamp(bridge({ status: "done", result: "sanitized result" }));

  assert.equal(missing.state, STATES.MISSING);
  assert.equal(queued.state, STATES.QUEUED);
  assert.equal(running.state, STATES.RUNNING);
  assert.equal(waiting.state, STATES.AWAITING_APPROVAL);
  assert.equal(failed.state, STATES.FAILED);
  assert.equal(cancelled.state, STATES.CANCELLED);
  assert.equal(done.state, STATES.DONE);

  assert.equal(missing.missing, true);
  assert.equal(waiting.awaitingApproval, true);
  assert.equal(failed.failed, true);
  assert.equal(cancelled.cancelled, true);
  assert.equal(failed.failed, true);
  assert.equal(cancelled.failed, false);
  assert.equal(done.failed, false);

  for (const signal of [missing, queued, running, waiting, failed, cancelled]) {
    assert.equal(signal.success, false);
  }
  assert.equal(done.success, true);
  assert.equal(done.lampLevel, 1);
  assert.equal(done.lamp.mode, "complete");
  assert.equal(missing.lampLevel, 0);
  assert.equal(missing.lamp.mode, "missing");
  assert.equal(waiting.lamp.pulse, true);
  assert.notEqual(waiting.lampLevel, running.lampLevel);

  const missingNull = projectTaskLamp(null);
  assert.equal(missingNull.state, STATES.MISSING);
  const unobserved = projectTaskLamp(undefined);
  assert.equal(unobserved.state, STATES.UNKNOWN);
  assert.equal(unobserved.lampLevel, null);
});

test("disconnection stays unknown and never inherits success, approval or brightness", () => {
  const done = bridge({ status: "done" });
  for (const signal of [
    projectTaskLamp(done, { connected: false }),
    projectTaskLamp({ ...done, connected: false }),
    projectTaskLamp({ type: "disconnect", ...done }),
  ]) {
    assert.equal(signal.state, STATES.UNKNOWN);
    assert.equal(signal.success, false);
    assert.equal(signal.lampLevel, null);
    assert.equal(signal.lamp.lit, null);
    assert.equal(signal.approval, null);
  }

  const unavailable = projectTaskLamp({ success: false, error: "connect ECONNREFUSED 127.0.0.1:19876" });
  assert.equal(unavailable.state, STATES.UNKNOWN);
  assert.equal(unavailable.success, false);
  assert.equal(unavailable.lampLevel, null);
  assert.equal(unavailable.missing, false);
});

test("approval explanation and deny entry survive projection without invoking tools", () => {
  const originalFetch = globalThis.fetch;
  let fetchCalls = 0;
  globalThis.fetch = () => {
    fetchCalls += 1;
    throw new Error("projection must not fetch");
  };
  try {
    const signal = projectTaskLamp(bridge({
      status: "running",
      pendingApproval: approval(),
    }), { now: () => 1000 });

    assert.equal(signal.state, STATES.AWAITING_APPROVAL);
    assert.equal(signal.success, false);
    assert.equal(signal.approval.id, "approval-sanitized-17");
    assert.equal(signal.approval.kind, "exec");
    assert.equal(signal.approval.command, "node scripts/demo-sanitized.cjs --dry-run");
    assert.equal(signal.approval.description, "node scripts/demo-sanitized.cjs --dry-run");
    assert.equal(signal.approval.cwd, "C:\\isolated\\sample");
    assert.equal(signal.approval.host, "demo-host");
    assert.equal(signal.approval.expired, false);
    assert.equal(signal.approval.canDeny, true);
    assert.equal(signal.approval.deny.decision, "deny");
    assert.equal(signal.approval.deny.approvalId, "approval-sanitized-17");
    assert.equal(signal.approval.deny.taskId, SAMPLE_TASK);
    assert.equal(signal.approval.deny.available, true);
    assert.equal(signal.approval.reject.decision, "deny");
    assert.deepEqual([...signal.approval.decisions], ["allow-once", "allow-always", "deny"]);
    assert.equal(typeof signal.approval.deny, "object");
    assert.equal(fetchCalls, 0);
  } finally {
    globalThis.fetch = originalFetch;
  }

  const source = fs.readFileSync(path.join(__dirname, "../../../code/desktop_unity/reading/starmaking/task-lamp.cjs"), "utf8");
  assert.doesNotMatch(source, /\b(require|fetch|execSync|execFile|spawn|setTimeout|setInterval)\s*\(/);
  assert.doesNotMatch(source, /child_process|node:http|node:https/);
});

test("an expired approval keeps its explanation and deny entry but is not waiting", () => {
  const signal = projectTaskLamp(bridge({
    status: "running",
    pendingApproval: approval({ expiresAtMs: 500 }),
  }), { now: () => 1000 });
  assert.equal(signal.state, STATES.RUNNING);
  assert.equal(signal.awaitingApproval, false);
  assert.equal(signal.success, false);
  assert.ok(signal.approval);
  assert.equal(signal.approval.expired, true);
  assert.equal(signal.approval.description, "node scripts/demo-sanitized.cjs --dry-run");
  assert.equal(signal.approval.canDeny, false);
  assert.equal(signal.approval.deny.decision, "deny");
  assert.equal(signal.approval.deny.available, false);
});

test("completion requires a confirmed, consistent Bridge fact", () => {
  const withApproval = projectTaskLamp(bridge({ status: "done", pendingApproval: approval() }), { now: () => 1000 });
  assert.equal(withApproval.state, STATES.AWAITING_APPROVAL);
  assert.equal(withApproval.success, false);

  const unconfirmed = projectTaskLamp(bridge({ status: "done", confirmed: false }));
  assert.equal(unconfirmed.state, STATES.UNKNOWN);
  assert.equal(unconfirmed.success, false);

  const inconsistent = projectTaskLamp(bridge({ status: "done", error: "sanitized failure" }));
  assert.equal(inconsistent.success, false);
  assert.notEqual(inconsistent.state, STATES.DONE);

  const stale = projectTaskLamp(bridge({ status: "done", stale: true }));
  assert.equal(stale.success, false);
  assert.equal(stale.stale, true);
  assert.notEqual(stale.state, STATES.DONE);

  const rejected = projectTaskLamp({ success: false, error: "sanitized bridge rejection" });
  assert.equal(rejected.state, STATES.FAILED);
  assert.equal(rejected.success, false);
});

test("failed and cancelled remain distinct and keep sanitized error text", () => {
  const failed = projectTaskLamp(bridge({ status: "error", error: "tool failed: sanitized", fatal: true }));
  assert.equal(failed.state, STATES.FAILED);
  assert.equal(failed.failed, true);
  assert.equal(failed.success, false);
  assert.equal(failed.error, "tool failed: sanitized");
  assert.equal(failed.fatal, true);
  assert.equal(failed.lamp.tone, "red");

  const cancelled = projectTaskLamp(bridge({ status: "cancelled" }));
  assert.equal(cancelled.state, STATES.CANCELLED);
  assert.equal(cancelled.cancelled, true);
  assert.equal(cancelled.failed, false);
  assert.equal(cancelled.success, false);
});

test("unknown statuses and malformed payloads stay unknown", () => {
  for (const payload of [{ status: "mystery" }, { task_id: SAMPLE_TASK }, 42, []]) {
    const signal = projectTaskLamp(payload);
    assert.equal(signal.state, STATES.UNKNOWN);
    assert.equal(signal.success, false);
    assert.equal(signal.lampLevel, null);
  }
  assert.equal(projectTaskLamp("running").state, STATES.RUNNING);
  assert.equal(projectTaskLamp({ type: "task.done", task_id: SAMPLE_TASK }).state, STATES.DONE);
});

test("out-of-order sequence numbers cannot light success", () => {
  const lamp = createTaskLamp();
  assert.equal(lamp.observe({ task_id: SAMPLE_TASK, status: "queued", seq: 1 }).state, STATES.QUEUED);
  assert.equal(lamp.observe({ task_id: SAMPLE_TASK, status: "running", seq: 2 }).state, STATES.RUNNING);
  const ignored = lamp.observe({ task_id: SAMPLE_TASK, status: "done", seq: 1 });
  assert.equal(ignored.stale, true);
  assert.equal(ignored.state, STATES.RUNNING);
  assert.equal(ignored.success, false);
  assert.equal(lamp.signal().success, false);
  const confirmed = lamp.observe({ task_id: SAMPLE_TASK, status: "done", seq: 3 });
  assert.equal(confirmed.state, STATES.DONE);
  assert.equal(confirmed.success, true);
  const oldRunning = lamp.observe({ task_id: SAMPLE_TASK, status: "running", seq: 2 });
  assert.equal(oldRunning.stale, true);
  assert.equal(oldRunning.state, STATES.DONE);
});

test("out-of-order timestamps cannot let an old success replace a newer failure", () => {
  const lamp = createTaskLamp();
  assert.equal(lamp.observe({ task_id: SAMPLE_TASK, status: "error", error: "newer failure", at: 2000 }).state, STATES.FAILED);
  const oldSuccess = lamp.observe({ task_id: SAMPLE_TASK, status: "done", at: 1000 });
  assert.equal(oldSuccess.stale, true);
  assert.equal(oldSuccess.state, STATES.FAILED);
  assert.equal(oldSuccess.success, false);
  assert.equal(oldSuccess.error, "newer failure");

  const lamp2 = createTaskLamp();
  lamp2.observe({ task_id: SAMPLE_TASK, status: "running", updatedAt: "2026-12-23T12:00:00+08:00" });
  const oldIso = lamp2.observe({ task_id: SAMPLE_TASK, status: "done", updatedAt: "2026-12-23T11:59:59+08:00" });
  assert.equal(oldIso.stale, true);
  assert.equal(oldIso.state, STATES.RUNNING);
  assert.equal(oldIso.success, false);
});

test("terminal failure is not overwritten by a late done even without ordering metadata", () => {
  const lamp = createTaskLamp();
  lamp.observe({ task_id: SAMPLE_TASK, status: "running" });
  lamp.observe({ task_id: SAMPLE_TASK, status: "error", error: "tool failed" });
  const lateDone = lamp.observe({ task_id: SAMPLE_TASK, status: "done" });
  assert.equal(lateDone.stale, true);
  assert.equal(lateDone.state, STATES.FAILED);
  assert.equal(lateDone.success, false);

  const lamp2 = createTaskLamp();
  lamp2.observe({ task_id: SAMPLE_TASK, status: "done", seq: 5 });
  const duplicate = lamp2.observe({ task_id: SAMPLE_TASK, status: "done", seq: 5 });
  assert.equal(duplicate.state, STATES.DONE);
  assert.equal(duplicate.success, true);
});

test("running cannot regress to queued and old running cannot undo confirmed completion", () => {
  const lamp = createTaskLamp();
  lamp.observe({ task_id: SAMPLE_TASK, status: "running" });
  const regressed = lamp.observe({ task_id: SAMPLE_TASK, status: "queued" });
  assert.equal(regressed.stale, true);
  assert.equal(regressed.state, STATES.RUNNING);
  lamp.observe({ task_id: SAMPLE_TASK, status: "done" });
  const lateRunning = lamp.observe({ task_id: SAMPLE_TASK, status: "running" });
  assert.equal(lateRunning.stale, true);
  assert.equal(lateRunning.state, STATES.DONE);
  assert.equal(lateRunning.success, true);
});

test("switching tasks retires the old task so late events cannot light the new lamp", () => {
  const lamp = createTaskLamp();
  lamp.observe({ task_id: "task-old", status: "done", at: 100 });
  assert.equal(lamp.signal().state, STATES.DONE);
  lamp.observe({ task_id: "task-new", status: "running", at: 200 });
  assert.equal(lamp.signal().taskId, "task-new");
  assert.equal(lamp.signal().state, STATES.RUNNING);

  const lateOld = lamp.observe({ task_id: "task-old", status: "done", at: 150 });
  assert.equal(lateOld.stale, true);
  assert.equal(lateOld.state, STATES.RUNNING);
  assert.equal(lateOld.success, false);

  const lateOldNoTime = lamp.observe({ task_id: "task-old", status: "done" });
  assert.equal(lateOldNoTime.stale, true);
  assert.equal(lateOldNoTime.state, STATES.RUNNING);
  assert.equal(lateOldNoTime.success, false);
});

test("a stale event from an untracked older task cannot steal the active lamp", () => {
  const lamp = createTaskLamp();
  lamp.observe({ task_id: "task-new", status: "running", at: 200 });
  const oldTask = lamp.observe({ task_id: "task-old", status: "done", at: 100 });
  assert.equal(oldTask.stale, true);
  assert.equal(oldTask.state, STATES.RUNNING);
  assert.equal(oldTask.taskId, "task-new");
  assert.equal(oldTask.success, false);

  const lamp2 = createTaskLamp();
  lamp2.observe({ task_id: "task-old", status: "running" });
  lamp2.observe({ task_id: "task-new", status: "running" });
  const lateOld = lamp2.observe({ task_id: "task-old", status: "done" });
  assert.equal(lateOld.stale, true);
  assert.equal(lateOld.taskId, "task-new");
  assert.equal(lateOld.state, STATES.RUNNING);
});

test("missing response is separate from unknown and failure", () => {
  const lamp = createTaskLamp({ taskId: SAMPLE_TASK });
  assert.equal(lamp.observe({ success: false, error: `task ${SAMPLE_TASK} not found` }).state, STATES.MISSING);
  assert.equal(lamp.signal().success, false);
  assert.equal(lamp.signal().failed, false);
  assert.equal(lamp.signal().missing, true);
});

test("disconnect drops approval and success; reconnect waits for a fresh observation", () => {
  const lamp = createTaskLamp();
  lamp.observe({ task_id: SAMPLE_TASK, status: "running", at: 1000, pendingApproval: approval() });
  assert.equal(lamp.signal().state, STATES.AWAITING_APPROVAL);
  assert.ok(lamp.signal().approval);

  const offline = lamp.disconnect();
  assert.equal(offline.state, STATES.UNKNOWN);
  assert.equal(offline.success, false);
  assert.equal(offline.approval, null);
  assert.equal(offline.awaitingApproval, false);
  assert.equal(offline.lampLevel, null);

  const ignoredWhileOffline = lamp.observe({ task_id: SAMPLE_TASK, status: "done", at: 2000 });
  assert.equal(ignoredWhileOffline.state, STATES.UNKNOWN);
  assert.equal(ignoredWhileOffline.success, false);

  const reconnected = lamp.reconnect();
  assert.equal(reconnected.state, STATES.UNKNOWN);
  assert.equal(reconnected.reason, "awaiting-fresh-observation");

  const staleDone = lamp.observe({ task_id: SAMPLE_TASK, status: "done", at: 500 });
  assert.equal(staleDone.stale, true);
  assert.equal(staleDone.state, STATES.UNKNOWN);
  assert.equal(staleDone.success, false);

  const freshDone = lamp.observe({ task_id: SAMPLE_TASK, status: "done", at: 3000 });
  assert.equal(freshDone.state, STATES.DONE);
  assert.equal(freshDone.success, true);
});

test("approval appears and clears during the same running task", () => {
  const lamp = createTaskLamp();
  lamp.observe({ task_id: SAMPLE_TASK, status: "running", at: 100 });
  const waiting = lamp.observe({ task_id: SAMPLE_TASK, status: "running", at: 200, pendingApproval: approval() });
  assert.equal(waiting.state, STATES.AWAITING_APPROVAL);
  assert.equal(waiting.approval.id, "approval-sanitized-17");
  assert.equal(waiting.approval.deny.available, true);

  const staleWaiting = lamp.observe({ task_id: SAMPLE_TASK, status: "running", at: 150, pendingApproval: approval() });
  assert.equal(staleWaiting.stale, true);
  assert.equal(staleWaiting.state, STATES.AWAITING_APPROVAL);

  const cleared = lamp.observe({ task_id: SAMPLE_TASK, status: "running", at: 300 });
  assert.equal(cleared.state, STATES.RUNNING);
  assert.equal(cleared.approval, null);
  assert.equal(cleared.awaitingApproval, false);
});

test("signal excludes raw result and step payloads", () => {
  const signal = createTaskLampProjector().observe(bridge({
    status: "done",
    result: "PRIVATE_RESULT_TEXT",
    steps: [{ tool: "rm", summary: "PRIVATE_STEP_TEXT", ts: 1 }],
  }));
  const serialized = JSON.stringify(signal);
  assert.equal(signal.state, STATES.DONE);
  assert.equal(signal.success, true);
  assert.doesNotMatch(serialized, /PRIVATE_RESULT_TEXT|PRIVATE_STEP_TEXT/);
});

test("reconnect retains freshness after a seen failure: same seq and unordered done stay stale", () => {
  const lamp = createTaskLamp();
  lamp.observe({ task_id: SAMPLE_TASK, status: "error", seq: 10, at: 2000, error: "sanitized failure" });
  assert.equal(lamp.signal().state, STATES.FAILED);

  lamp.disconnect();
  assert.equal(lamp.signal().state, STATES.UNKNOWN);
  const reconnected = lamp.reconnect();
  assert.equal(reconnected.state, STATES.UNKNOWN);
  assert.equal(reconnected.reason, "awaiting-fresh-observation");

  const sameSeqDone = lamp.observe({ task_id: SAMPLE_TASK, status: "done", seq: 10 });
  assert.equal(sameSeqDone.stale, true);
  assert.equal(sameSeqDone.state, STATES.UNKNOWN);
  assert.equal(sameSeqDone.success, false);

  const unorderedDone = lamp.observe({ task_id: SAMPLE_TASK, status: "done" });
  assert.equal(unorderedDone.stale, true);
  assert.equal(unorderedDone.state, STATES.UNKNOWN);
  assert.equal(unorderedDone.success, false);

  const olderTimeDone = lamp.observe({ task_id: SAMPLE_TASK, status: "done", at: 1500 });
  assert.equal(olderTimeDone.stale, true);
  assert.equal(olderTimeDone.state, STATES.UNKNOWN);
  assert.equal(olderTimeDone.success, false);

  // A genuinely newer observation recovers from the disconnected unknown.
  const freshRunning = lamp.observe({ task_id: SAMPLE_TASK, status: "running", seq: 11, at: 3000 });
  assert.equal(freshRunning.stale, false);
  assert.equal(freshRunning.state, STATES.RUNNING);
  assert.equal(freshRunning.success, false);
  const freshDone = lamp.observe({ task_id: SAMPLE_TASK, status: "done", seq: 12, at: 4000 });
  assert.equal(freshDone.stale, false);
  assert.equal(freshDone.state, STATES.DONE);
  assert.equal(freshDone.success, true);
});

test("reconnect permits a newer ordered completion after a seen failure without accepting replay", () => {
  const lamp = createTaskLamp();
  lamp.observe({ task_id: SAMPLE_TASK, status: "error", seq: 10, at: 2000, error: "sanitized failure" });
  lamp.disconnect();
  lamp.reconnect();

  const replay = lamp.observe({ task_id: SAMPLE_TASK, status: "done", seq: 10 });
  assert.equal(replay.stale, true);
  assert.equal(replay.state, STATES.UNKNOWN);
  assert.equal(replay.success, false);

  const freshDone = lamp.observe({ task_id: SAMPLE_TASK, status: "done", seq: 11, at: 2000 });
  assert.equal(freshDone.stale, false);
  assert.equal(freshDone.state, STATES.DONE);
  assert.equal(freshDone.success, true);
});

test("same success event replay after reconnect does not relight the lamp", () => {
  const events = [
    { task_id: SAMPLE_TASK, status: "done", seq: 5 },
    { task_id: SAMPLE_TASK, status: "done", at: 5000 },
    { task_id: SAMPLE_TASK, status: "done" },
  ];
  const fresh = [
    { task_id: SAMPLE_TASK, status: "done", seq: 6 },
    { task_id: SAMPLE_TASK, status: "done", at: 6000 },
    { task_id: SAMPLE_TASK, status: "done", seq: 1 },
  ];
  for (let i = 0; i < events.length; i++) {
    const lamp = createTaskLamp();
    const first = lamp.observe({ ...events[i] });
    assert.equal(first.state, STATES.DONE);
    assert.equal(first.success, true);
    lamp.disconnect();
    lamp.reconnect();
    const replay = lamp.observe({ ...events[i] });
    assert.equal(replay.stale, true, `event ${i} replay`);
    assert.equal(replay.state, STATES.UNKNOWN, `event ${i} state`);
    assert.equal(replay.success, false, `event ${i} success`);
    const recovered = lamp.observe({ ...fresh[i] });
    assert.equal(recovered.stale, false, `event ${i} fresh`);
    assert.equal(recovered.state, STATES.DONE, `event ${i} recovered`);
    assert.equal(recovered.success, true, `event ${i} recovered success`);
  }
});

test("reconnect rejects a lone time field when the baseline is only a sequence", () => {
  const lamp = createTaskLamp();
  lamp.observe({ task_id: SAMPLE_TASK, status: "error", seq: 10, error: "sanitized failure" });
  lamp.disconnect();
  lamp.reconnect();
  const incomparableDone = lamp.observe({ task_id: SAMPLE_TASK, status: "done", at: 1 });
  assert.equal(incomparableDone.stale, true);
  assert.equal(incomparableDone.state, STATES.UNKNOWN);
  assert.equal(incomparableDone.success, false);

  const comparableDone = lamp.observe({ task_id: SAMPLE_TASK, status: "done", seq: 11 });
  assert.equal(comparableDone.stale, false);
  assert.equal(comparableDone.state, STATES.DONE);
  assert.equal(comparableDone.success, true);
});

test("reconnect rejects a lone sequence field when the baseline is only a time", () => {
  const lamp = createTaskLamp();
  lamp.observe({ task_id: SAMPLE_TASK, status: "error", at: 1000, error: "sanitized failure" });
  lamp.disconnect();
  lamp.reconnect();
  const incomparableDone = lamp.observe({ task_id: SAMPLE_TASK, status: "done", seq: 1 });
  assert.equal(incomparableDone.stale, true);
  assert.equal(incomparableDone.state, STATES.UNKNOWN);
  assert.equal(incomparableDone.success, false);

  const comparableDone = lamp.observe({ task_id: SAMPLE_TASK, status: "done", at: 2000 });
  assert.equal(comparableDone.stale, false);
  assert.equal(comparableDone.state, STATES.DONE);
  assert.equal(comparableDone.success, true);
});

test("reconnect accepts comparable dual-field recovery and rejects conflicting older time", () => {
  for (const fresh of [
    { task_id: SAMPLE_TASK, status: "done", seq: 11, at: 1000 },
    { task_id: SAMPLE_TASK, status: "done", at: 2000 },
    { task_id: SAMPLE_TASK, status: "done", seq: 11, at: 2000 },
  ]) {
    const lamp = createTaskLamp();
    lamp.observe({ task_id: SAMPLE_TASK, status: "error", seq: 10, at: 1000, error: "sanitized failure" });
    lamp.disconnect();
    lamp.reconnect();
    const recovered = lamp.observe(fresh);
    assert.equal(recovered.stale, false);
    assert.equal(recovered.state, STATES.DONE);
    assert.equal(recovered.success, true);
  }

  const conflict = createTaskLamp();
  conflict.observe({ task_id: SAMPLE_TASK, status: "error", seq: 10, at: 1000, error: "sanitized failure" });
  conflict.disconnect();
  conflict.reconnect();
  const staleTime = conflict.observe({ task_id: SAMPLE_TASK, status: "done", seq: 11, at: 500 });
  assert.equal(staleTime.stale, true);
  assert.equal(staleTime.state, STATES.UNKNOWN);
  assert.equal(staleTime.success, false);
});

test("duplicate success and unordered events cannot bypass a connected failure's freshness", () => {
  const lamp = createTaskLamp();
  assert.equal(lamp.observe({ task_id: SAMPLE_TASK, status: "done", seq: 5 }).state, STATES.DONE);
  const replay = lamp.observe({ task_id: SAMPLE_TASK, status: "done", seq: 5 });
  assert.equal(replay.stale, true);
  assert.equal(replay.state, STATES.DONE);
  assert.equal(replay.success, true);

  const failed = createTaskLamp();
  failed.observe({ task_id: SAMPLE_TASK, status: "error", seq: 10, at: 2000, error: "sanitized failure" });
  const sameSeq = failed.observe({ task_id: SAMPLE_TASK, status: "done", seq: 10 });
  assert.equal(sameSeq.stale, true);
  assert.equal(sameSeq.state, STATES.FAILED);
  assert.equal(sameSeq.success, false);
  const unordered = failed.observe({ task_id: SAMPLE_TASK, status: "done" });
  assert.equal(unordered.stale, true);
  assert.equal(unordered.state, STATES.FAILED);
  assert.equal(unordered.success, false);
});

test("createTaskLampProjector alias exposes the same read-only controller", () => {
  const lamp = createTaskLampProjector({ connected: false });
  assert.equal(lamp.signal().state, STATES.UNKNOWN);
  assert.equal(lamp.signal().reason, "disconnected");
  lamp.setConnected(true);
  assert.equal(lamp.observe(bridge({ status: "running" })).state, STATES.RUNNING);
});
