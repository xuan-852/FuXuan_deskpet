import { test } from 'node:test';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { createAuthority, matchesTaskApproval } from '../../code/desktop_unity/phase2-authority.mjs';

const workerId = 'a'.repeat(32);
const url = path => new URL(path, 'http://localhost');

// In-process authority, synthetic messages, no sockets or Gateway. No role writes.
function harness(t) {
    const tasks = new Map();
    const cancelTask = id => { tasks.get(id).status = 'cancelled'; };
    const api = createAuthority({
        dataRoot: join(tmpdir(), 'r45-delegation-' + randomUUID()), storageEnv: {},
        taskStore: tasks, cancelTask, readBody: req => JSON.stringify(req.body),
    });
    t.after(() => api.close());
    async function call(path, body, status = 200) {
        const response = {
            writeHead(code) { this.code = code; },
            end(payload) { this.value = JSON.parse(payload); },
        };
        await api.handle({ method: body ? 'POST' : 'GET', body }, response, url(path));
        assert.equal(response.code, status, path);
        return response.value;
    }
    const heartbeat = () => call('/v1/runtime', { grabActive: false, workerId });
    async function scope(projectId) {
        const { instanceId, control } = await call('/v1/session');
        return { projectId, instanceId, epoch: control.epoch, origin: 'webview', requestId: randomUUID() };
    }
    async function submit(projectId) {
        const body = { task: 'Review README.md' };
        if (projectId) body.delegation = await scope(projectId);
        const epoch = api.taskEpoch();
        return api.submitTask(epoch, body, () => {}, selected => {
            const entry = { id: randomUUID(), status: 'running', task: body.task, projectId: selected, epoch };
            tasks.set(entry.id, entry);
            return entry;
        });
    }
    return { api, call, heartbeat, scope, submit, cancelTask };
}

test('two projects survive chat and foreground stop; old replies and legacy tasks still retire', async t => {
    const { call, heartbeat, submit } = harness(t);
    await heartbeat();
    const a = await submit('A');
    const b = await submit('B');
    const legacy = await submit();
    const { turn } = await call('/v1/session', { text: '我今天想聊聊天', origin: 'webview' }, 201);
    assert.equal(legacy.status, 'cancelled');
    assert.equal(a.status, 'running');
    assert.equal(b.status, 'running');
    await heartbeat();
    await call('/v1/control', { origin: 'webview', reason: 'stop' });
    assert.equal(a.status, 'running');
    assert.equal(b.status, 'running');
    await call('/v1/runtime/reply', { workerId, id: turn.id, epoch: turn.epoch, sensitive: false,
        status: 'completed', reply: 'late' }, 409);
    a.status = 'done';
    a.result = 'A receipt';
    const session = await call('/v1/session');
    assert.equal(session.turns[0].reply, '');
    assert.equal(session.activeId, null);
    assert.equal((await call('/v1/tasks?projectId=A')).tasks[0].result, 'A receipt');
    assert.equal((await call('/v1/tasks?projectId=B')).tasks[0].result, undefined);
});

test('task details, approvals and cancellation require the same project even with a known task ID', async t => {
    const { api, call, submit, cancelTask } = harness(t);
    const a = await submit('A');
    const b = await submit('B');
    const legacy = await submit();
    a.pendingApproval = { id: randomUUID(), command: 'only A', expiresAtMs: 0 };
    assert.deepEqual((await call('/v1/tasks')).tasks.map(x => x.id), [legacy.id]);
    assert.equal((await call('/v1/approvals?projectId=A')).approvals[0].description, 'only A');
    for (const query of ['', '?projectId=B']) {
        assert.deepEqual((await call('/v1/approvals' + query)).approvals, []);
        assert.equal(api.taskFor(a.id, url('/task/' + a.id + query)), null);
    }
    for (const query of ['?projectId=', '?projectId=..', '?projectId=A&projectId=B', '?ProjectId=A']) {
        await call('/v1/tasks' + query, null, 400);
        assert.equal(api.taskFor(a.id, url('/task/' + a.id + query)), null);
    }
    assert.equal(api.taskFor(legacy.id, url('/task/' + legacy.id + '?projectId=A')), null);
    const target = api.taskFor(b.id, url('/task/' + b.id + '/cancel?projectId=B'));
    cancelTask(target.id);
    assert.equal(b.status, 'cancelled');
    assert.equal(a.status, 'running');
});

test('project approvals require the current approval ID and cannot grant permanent permissions', async t => {
    const { submit } = harness(t);
    const scoped = await submit('A');
    const legacy = await submit();
    const approvalId = randomUUID();
    scoped.pendingApproval = legacy.pendingApproval = { id: approvalId };
    assert.equal(matchesTaskApproval(legacy, { decision: 'allow-once' }), true);
    assert.equal(matchesTaskApproval(scoped, { decision: 'allow-once' }), false);
    assert.equal(matchesTaskApproval(scoped, { decision: 'allow-always', approvalId }), false);
    assert.equal(matchesTaskApproval(scoped, { decision: 'allow-once', approvalId }), true);
    assert.equal(matchesTaskApproval(scoped, { decision: 'deny', approvalId }), true);
    scoped.pendingApproval = { id: randomUUID() };
    assert.equal(matchesTaskApproval(scoped, { decision: 'allow-once', approvalId }), false);
    scoped.status = 'cancelled';
    assert.equal(matchesTaskApproval(scoped, { decision: 'allow-once', approvalId: scoped.pendingApproval.id }), false);
});

test('delayed submission cannot adopt a newer control epoch during body read or Gateway connection', async t => {
    const { api, scope, call } = harness(t);
    const epoch = api.taskEpoch();
    const body = { delegation: await scope('A') };
    const stop = () => call('/v1/control', { origin: 'webview', reason: 'stop' });
    await assert.rejects(api.submitTask(epoch, body, stop, assert.fail), { status: 409 });
    await assert.rejects(api.submitTask(epoch, {}, assert.fail, assert.fail), { status: 409 });
    await assert.rejects(api.submitTask(api.taskEpoch(), body, assert.fail, assert.fail), { status: 409 });
    await assert.rejects(api.submitTask(api.taskEpoch(), {}, stop, assert.fail), { status: 409 });
});

test('body text cannot promote a task, invalid envelopes and old Bridge instances are rejected', async t => {
    const { api, scope } = harness(t);
    const valid = await scope('A');
    const epoch = api.taskEpoch();
    const project = await api.submitTask(epoch, { task: JSON.stringify({ delegation: valid }) }, () => {}, id => id);
    assert.equal(project, undefined);
    for (const delegation of [null, { ...valid, projectId: '' }, { ...valid, projectId: 'A/B' },
        { ...valid, origin: 'screen' }, { ...valid, origin: 'agent' }, { ...valid, extra: true }]) {
        await assert.rejects(api.submitTask(epoch, { delegation }, assert.fail, assert.fail), { status: 400 });
    }
    await assert.rejects(api.submitTask(epoch, { projectId: 'A' }, assert.fail, assert.fail), { status: 400 });
    await assert.rejects(api.submitTask(epoch, { delegation: { ...valid, instanceId: randomUUID() } },
        assert.fail, assert.fail), { status: 409 });
});

for (const reason of ['privacy_revoked', 'emergency_stop', 'character_switch', 'grab']) {
    test(reason + ' cancels all accepted projects and invalidates pending submissions', async t => {
        const { api, call, submit } = harness(t);
        const a = await submit('A');
        const b = await submit('B');
        const epoch = api.taskEpoch();
        await call('/v1/control', { origin: 'unity', reason });
        assert.equal(a.status, 'cancelled');
        assert.equal(b.status, 'cancelled');
        await assert.rejects(api.submitTask(epoch, {}, assert.fail, assert.fail), { status: 409 });
    });
}

test('a delegation ID cannot be enqueued twice while connecting or after acceptance', async t => {
    const { api, scope } = harness(t);
    const epoch = api.taskEpoch();
    const delegation = await scope('A');
    let resolve;
    const pending = new Promise(done => { resolve = done; });
    const first = api.submitTask(epoch, { delegation }, () => pending, () => 'ok');
    await assert.rejects(api.submitTask(epoch, { delegation }, assert.fail, assert.fail), { status: 409 });
    resolve();
    assert.equal(await first, 'ok');
    await assert.rejects(api.submitTask(epoch, { delegation: { ...delegation, projectId: 'B' } },
        assert.fail, assert.fail), { status: 409 });
    await assert.rejects(api.submitTask(epoch, { delegation: { ...delegation, requestId: '' } },
        assert.fail, assert.fail), { status: 400 });
});
