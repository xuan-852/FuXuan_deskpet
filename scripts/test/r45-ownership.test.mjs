import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { randomUUID } from 'node:crypto';
import { join } from 'node:path';
import { tmpdir } from 'node:os';
import { runInNewContext } from 'node:vm';
import { createAuthority } from '../../code/desktop_unity/phase2-authority.mjs';

// Run only the bridge's in-memory transport and event handlers. Its module
// entry point reads local configuration and starts a server, neither of which
// belongs in these tests. No real sockets, timers, or Gateway packages.
const code = readFileSync(new URL('../../code/desktop_unity/openclaw_bridge.js', import.meta.url), 'utf8');
const start = code.indexOf('let chatClient ');
const end = code.indexOf('function cleanLatexFence(', start);
assert.ok(start > 0 && end > start);

function fixture(connect) {
    const timers = new Map();
    const gateway = runInNewContext(code.slice(start, end) + `
        ({ connect: connect_, connected: () => connected, waiters, taskStore, startTask, cancelTask })
    `, {
        GatewayChatClient: { connect }, GATEWAY_URL: 'fake', GATEWAY_TOKEN: 'synthetic',
        randomUUID, setImmediate,
        setTimeout(callback, ms) { timers.set(callback, ms); return callback; },
        clearTimeout(timer) { timers.delete(timer); },
        console: { log() {}, warn() {}, error() {} },
    });
    function fire(ms) {
        const timer = [...timers.keys()].find(key => timers.get(key) === ms);
        assert.ok(timer, 'no pending timer at ' + ms);
        timers.delete(timer);
        timer();
    }
    return { ...gateway, fire, timers };
}
function fakeClient() {
    return {
        stopped: false,
        start() {},
        stop() { this.stopped = true; },
        async waitForReady() {},
        async subscribeSessionEvents() {},
        client: { async request() {} },
    };
}
const settle = () => new Promise(resolve => setImmediate(resolve));
const approval = (key, id) => ({
    event: 'exec.approval.requested', payload: { id, request: { sessionKey: key, command: 'test' } },
});

test('parallel cold starts share one transport and a stale disconnect cannot retire new work', async () => {
    const clients = [];
    const g = fixture(async () => { const c = fakeClient(); clients.push(c); return c; });
    await Promise.all([g.connect(), g.connect()]);
    assert.equal(clients.length, 1);
    const old = clients[0];
    old.onDisconnected('first loss');
    assert.ok(old.stopped);
    await g.connect();
    g.fire(1000); // scheduled reconnect races a successful foreground reconnect
    await settle();
    assert.equal(clients.length, 2);
    const task = { id: 'legacy', sessionKey: 's', status: 'running' };
    g.taskStore.set(task.id, task);
    g.waiters.set('s', { reject() { assert.fail('new waiter was retired'); } });
    old.onEvent(approval('s', 'wrong'));
    old.onDisconnected('late duplicate');
    assert.equal(task.pendingApproval, undefined);
    assert.equal(g.waiters.size, 1);
    assert.equal(g.connected(), true);
    clients[1].onEvent(approval('s', 'current'));
    assert.equal(task.pendingApproval.id, 'current');
});

for (const stage of ['connect', 'waitForReady', 'subscribeSessionEvents']) {
    test('bounded handshake and late completion during ' + stage, async () => {
        let unblock;
        const stalled = new Promise(resolve => { unblock = resolve; });
        const first = fakeClient(), second = fakeClient();
        if (stage !== 'connect') first[stage] = () => stalled;
        let calls = 0;
        const g = fixture(() => ++calls === 1 ? (stage === 'connect' ? stalled : first) : second);
        const join = Promise.all([g.connect(), g.connect()]);
        await settle();
        g.fire(12000);
        await assert.rejects(join, /connection timeout/);
        assert.equal(g.connected(), false);
        await g.connect();
        unblock(first);
        await settle();
        assert.equal(calls, 2);
        assert.ok(first.stopped);
        assert.ok(!second.stopped && g.connected());
        assert.equal(g.timers.size, 0);
    });
}

test('anonymous approval can never migrate from a cancelled project to a sole legacy task', async () => {
    const client = fakeClient();
    const g = fixture(async () => client);
    await g.connect();
    const old = { id: 'legacy', sessionKey: 'old', status: 'running' };
    g.taskStore.set(old.id, old);
    client.onEvent(approval(undefined, 'legacy-only'));
    assert.equal(old.pendingApproval.id, 'legacy-only');
    old.pendingApproval = null;
    const a = g.startTask('review', 'agent', 20_000, 1, 0, () => {}, 'A');
    await settle();
    g.cancelTask(a.id);
    await settle();
    g.taskStore.delete(a.id);
    client.onEvent(approval(undefined, 'orphan'));
    client.onEvent({ event: 'agent', payload: { stream: 'approval',
        data: { phase: 'requested', approvalId: 'orphan-plugin' } } });
    assert.equal(old.pendingApproval, null);
    client.onEvent(approval('old', 'scoped'));
    assert.equal(old.pendingApproval.id, 'scoped');
});

test('first and expired protected snapshots revoke both task types, fresh repeats do not preempt', async t => {
    const tasks = new Map();
    let clock = Date.UTC(2027, 0, 1);
    const authority = createAuthority({
        dataRoot: join(tmpdir(), 'r45-synthetic-' + randomUUID()), storageEnv: {},
        now: () => clock, taskStore: tasks, readBody: req => JSON.stringify(req.snapshot),
        cancelTask: id => { tasks.get(id).status = 'cancelled'; },
    });
    t.after(() => authority.close());
    async function put(protectedMode) {
        const snapshot = { schemaVersion: 1, privacyProtected: protectedMode,
            timestampUtc: new Date(clock).toISOString() };
        if (!protectedMode) Object.assign(snapshot, {
            apertureMode: 'Companion', foregroundApp: null, visibleWindows: [], taskbarRect: null,
            inputRhythm: [0, 0, 0, 0, 0, false, false], radarHotspots: [], focusRoiSummary: null,
        });
        let result;
        await authority.handle({ method: 'PUT', snapshot }, {
            writeHead(code) { assert.equal(code, 200); },
            end(payload) { result = JSON.parse(payload); },
        }, new URL('http://localhost/v1/world-state'));
        return result.control.epoch;
    }
    function queue() {
        tasks.set('p', { id: 'p', projectId: 'A', status: 'running' });
        tasks.set('t', { id: 't', status: 'queued' });
    }
    queue();
    assert.equal(await put(true), 1);
    assert.ok([...tasks.values()].every(x => x.status === 'cancelled'));
    clock += 500;
    assert.equal(await put(true), 1);
    clock += 500;
    assert.equal(await put(false), 1);
    queue();
    clock += 5100;
    assert.equal(await put(true), 2);
    assert.ok([...tasks.values()].every(x => x.status === 'cancelled'));
    clock += 5100;
    assert.equal(await put(true), 3);
});
