'use strict';
// Full loopback HTTP routes + a controlled in-process Gateway double. No Unity or work tools.
// node --test scripts/test/r45-bridge-http.cjs   (FX_R45_TEST_ROOT: scratch/<task>/test)
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { randomUUID } = require('node:crypto');
const { fork } = require('node:child_process');
const { once } = require('node:events');
const fs = require('node:fs');
const net = require('node:net');
const path = require('node:path');
const { setTimeout: delay } = require('node:timers/promises');

// Loaded via the same package discovery as an installed Gateway. The fake
// receives synthetic commands over IPC, never via a real Gateway connection.
const mock = `
import { channel } from 'node:diagnostics_channel';
export const GatewayChatClient = {
  async connect() {
    process.once('disconnect', () => process.exit(0));
    // Hold the handshake until both projects and the duplicate request have arrived.
    const ready = new Promise(resolve => {
      let n = 0;
      channel('http.server.request.start').subscribe(({ request }) => {
        if (request.method === 'POST' && request.url === '/task' && ++n === 3) setImmediate(resolve);
      });
    });
    const gateway = {
      start() {}, stop() {}, waitForReady() { return ready; }, async subscribeSessionEvents() {},
      client: { async request(method, { sessionKey, idempotencyKey, runId, id }) {
        process.send({ method, sessionKey, runId: runId ?? idempotencyKey, id });
        return { runId: idempotencyKey };
      } }
    };
    process.on('message', ({ event, payload, receipt }) => {
      gateway.onEvent({ event, payload });
      process.send({ receipt });
    });
    process.send({ method: 'fake.ready' });
    return gateway;
  }
};
`;

async function start(t) {
    const scratch = fs.realpathSync(process.env.FX_R45_TEST_ROOT ||
        'E:/FuXuanLab/scratch/20270101-R45/test');
    const task = path.dirname(scratch);
    assert.equal(path.dirname(task), path.resolve('E:/FuXuanLab/scratch'));
    assert.equal(path.basename(scratch), 'test');
    assert.ok(fs.existsSync(path.join(task, 'MANIFEST.json')));
    const home = fs.mkdtempSync(path.join(scratch, 'r45-http-'));
    fs.writeFileSync(path.join(home, '.test_mode'), '');
    fs.mkdirSync(path.join(home, 'dist'));
    fs.writeFileSync(path.join(home, 'package.json'), '{"type":"module"}');
    fs.writeFileSync(path.join(home, 'dist', 'gateway-chat-test.js'), mock);

    const probe = net.createServer();
    probe.listen(0, '127.0.0.1');
    await once(probe, 'listening');
    const port = probe.address().port;
    await new Promise(resolve => probe.close(resolve));

    const token = randomUUID();
    const child = fork(path.resolve(__dirname, '../../code/desktop_unity/openclaw_bridge.js'), [], {
        cwd: home, silent: true, windowsHide: true, execArgv: [],
        // No inherited credentials, proxy, global npm binaries, or production data paths.
        env: {
            SystemRoot: process.env.SystemRoot, PATH: home, HOME: home, USERPROFILE: home,
            APPDATA: home, LOCALAPPDATA: home, TEMP: home, TMP: home,
            BRIDGE_PORT: String(port), BRIDGE_TOKEN: token, GATEWAY_TOKEN: randomUUID(),
            OPENCLAW_NODE_MODULES: home, GATEWAY_URL: 'ws://127.0.0.1:0',
            FU_XUAN_DATA: home, FU_XUAN_NO_CLOUD: '1',
        },
    });
    t.after(async () => {
        if (child.exitCode === null && child.signalCode === null) {
            const done = once(child, 'exit');
            child.kill();
            await done;
        }
        // Remove only this test's known fixture files, never recurse.
        assert.equal(fs.realpathSync(home), home);
        const dist = path.join(home, 'dist');
        assert.equal(fs.realpathSync(dist), dist);
        fs.unlinkSync(path.join(dist, 'gateway-chat-test.js'));
        fs.rmdirSync(dist);
        fs.unlinkSync(path.join(home, 'package.json'));
        fs.unlinkSync(path.join(home, '.test_mode'));
        fs.rmdirSync(home);
    });
    let output = '';
    const events = [];
    child.stderr.resume();
    child.stdout.on('data', chunk => { output = (output + chunk).slice(-2048); });
    child.on('message', event => events.push(event));
    async function waitFor(predicate, hint) {
        const until = Date.now() + 5000;
        while (Date.now() < until && child.exitCode === null) {
            if (predicate()) return;
            await delay(10);
        }
        throw new Error('Bridge fixture timed out waiting for ' + hint);
    }
    // Require both announcements from our child before sending even a synthetic request.
    await waitFor(() => output.includes('HTTP server on http://127.0.0.1:' + port) &&
        events.some(e => e.method === 'fake.ready'), 'local server');

    async function api(route, body, status = 200, auth = true, method = body === undefined ? 'GET' : 'POST') {
        const response = await fetch('http://127.0.0.1:' + port + route, {
            method, redirect: 'error', signal: AbortSignal.timeout(3000),
            headers: { 'content-type': 'application/json', ...(auth ? { 'x-bridge-token': token } : {}) },
            body: JSON.stringify(body),
        });
        const value = await response.json();
        const expected = Array.isArray(status) ? status : [status];
        assert.ok(expected.includes(response.status), method + ' ' + route + ' returned ' + response.status);
        assert.equal(value.success, response.status < 400, route);
        return value;
    }
    async function emit(event, payload) {
        const receipt = randomUUID();
        child.send({ event, payload, receipt });
        await waitFor(() => events.some(e => e.receipt === receipt), 'synthetic event receipt');
    }
    return { api, emit, events, waitFor };
}

test('R45 HTTP: background jobs survive chat, only their project can see or cancel them', async t => {
    const { api, emit, events, waitFor } = await start(t);
    const workerId = randomUUID().replaceAll('-', '');
    const heartbeat = () => api('/v1/runtime', { grabActive: false, workerId });
    const submit = (projectId, session, status, requestId = randomUUID()) => api('/task', {
        task: 'Review README.md', delegation: { projectId, requestId, instanceId: session.instanceId,
            origin: 'webview', epoch: session.control.epoch },
    }, status);
    const list = async project => (await api('/v1/tasks?projectId=' + project)).tasks;
    const key = id => 'agent:main:task-' + id;
    const reply = (id, message) => emit('chat', { sessionKey: key(id), stopReason: 'stop', message });
    const aborts = () => events.filter(e => e.method === 'chat.abort');
    await api('/v1/tasks', undefined, 401, false);
    await heartbeat();
    const initial = await api('/v1/session');
    const requestId = randomUUID();
    const [first, repeat, b] = await Promise.all([
        submit('A', initial, [200, 409], requestId),
        submit('A', initial, [200, 409], requestId),
        submit('B', initial),
    ]);
    assert.notEqual(first.success, repeat.success, 'one of the duplicate requests must win');
    const a = first.success ? first : repeat;
    assert.equal(events.filter(e => e.method === 'fake.ready').length, 1, 'one cold Gateway handshake');
    await submit('A', initial, 409, requestId);
    await submit('A', initial, 400, 'malformed');
    const A = a.task_id, B = b.task_id;
    assert.deepEqual([a.projectId, b.projectId], ['A', 'B']);
    assert.notEqual(A, B);
    await waitFor(() => events.filter(e => e.method === 'chat.send').length === 2, 'both jobs');
    assert.deepEqual(events.filter(e => e.method === 'chat.send').map(e => e.sessionKey).sort(),
        [key(A), key(B)].sort());

    const { turn } = await api('/v1/session', { origin: 'webview', text: 'How was your day?' }, 201);
    assert.equal((await heartbeat()).turn.id, turn.id);
    await submit('A', initial, 409);
    assert.deepEqual((await api('/v1/tasks')).tasks, []);
    assert.deepEqual((await list('A')).map(v => v.id), [A]);
    assert.deepEqual((await list('B')).map(v => v.id), [B]);
    await api('/task/' + A, undefined, 404);
    await api('/task/' + A + '?projectId=B', undefined, 404);
    await api('/task/' + A + '/cancel?projectId=B', {}, 404);
    await api('/task/' + A + '/cancel?projectId=A&projectId=B', {}, 404);

    const approvalId = randomUUID();
    await emit('agent', { sessionKey: key(A), stream: 'approval',
        data: { phase: 'requested', approvalId, command: 'synthetic request A' } });
    assert.equal((await api('/v1/approvals?projectId=A')).approvals[0].id, approvalId);
    assert.deepEqual((await api('/v1/approvals?projectId=B')).approvals, []);
    await api('/task/' + A + '/approve?projectId=B', { approvalId, decision: 'allow-once' }, 404);
    assert.equal(events.filter(e => e.method?.endsWith('.resolve')).length, 0);

    await api('/v1/control', { origin: 'webview', reason: 'stop' });
    await api('/v1/runtime/reply', { id: turn.id, epoch: turn.epoch, status: 'completed',
        workerId, sensitive: false, reply: 'late foreground reply' }, 409);
    assert.equal((await list('A'))[0].status, 'running');
    assert.equal((await list('B'))[0].status, 'running');
    assert.equal(aborts().length, 0);

    await api('/task/' + B + '/cancel?projectId=B', {});
    await waitFor(() => aborts().length === 1, 'one targeted abort');
    assert.equal(aborts()[0].sessionKey, key(B));
    assert.equal(aborts()[0].runId, events.find(e => e.method === 'chat.send' && e.sessionKey === key(B)).runId);
    await reply(B, 'ignored after cancel');
    await reply(A, 'delivered A');
    const onlyA = await api('/task/' + A + '?projectId=A');
    const onlyB = await api('/task/' + B + '?projectId=B');
    assert.deepEqual([onlyA.status, onlyA.result], ['done', 'delivered A']);
    assert.deepEqual([onlyB.status, onlyB.result], ['cancelled', undefined]);
    assert.deepEqual((await api('/v1/approvals?projectId=A')).approvals, []);
    assert.deepEqual((await api('/v1/session')).turns.map(v => [v.status, v.reply]), [['interrupted', '']]);
    assert.equal(events.filter(e => e.method === 'chat.send').length, 2);

    // When only a legacy job remains live, late unscoped approvals still
    // cannot safely be attributed to it after project jobs have existed.
    const legacy = await api('/task', { task: 'legacy task only' });
    await emit('agent', { stream: 'approval',
        data: { phase: 'requested', approvalId: randomUUID(), command: 'unscoped A' } });
    await emit('exec.approval.requested', { id: randomUUID(), request: { command: 'unscoped B' } });
    assert.deepEqual((await api('/v1/approvals')).approvals, []);
    assert.equal((await api('/task/' + legacy.task_id)).pendingApproval, undefined);

    // A first protected snapshot must also cover already accepted tasks.
    const c = await submit('A', await api('/v1/session'));
    await api('/v1/world-state', { schemaVersion: 1, timestampUtc: new Date().toISOString(),
        privacyProtected: true }, 200, true, 'PUT');
    await reply(c.task_id, 'late after revoke');
    assert.equal((await api('/task/' + c.task_id + '?projectId=A')).status, 'cancelled');
    assert.equal((await api('/task/' + legacy.task_id)).status, 'cancelled');
});
