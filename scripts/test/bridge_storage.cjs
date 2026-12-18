'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { randomUUID, createHash } = require('node:crypto');
const { DatabaseSync } = require('node:sqlite');

const profile = { FU_XUAN_STORAGE: 'sqlite', FU_XUAN_PROFILE_ID: 'test-user',
    FU_XUAN_CHARACTER_ID: 'fuxuan', FU_XUAN_HISTORY: '1' };
const initial = { extra: { keep: true }, entries: [
    { id: 'a', tier: 'durable', summary: '旧记忆', nested: { keep: 42 } },
    { tier: 'episodic', summary: '尚无 ID' },
], coreFacts: ['保留'], lastReflectionIndex: 3 };
function setup(t) {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'bridge-db-'));
    const json = path.join(root, 'pet_memory.json');
    const db = path.join(root, 'bridge.sqlite');
    fs.writeFileSync(json, '\uFEFF' + JSON.stringify(initial));
    const active = new Set();
    function keep(resource) { active.add(resource); return resource; }
    function close(resource) { resource.close(); active.delete(resource); }
    t.after(() => {
        for (const resource of active) resource.close();
        fs.rmSync(root, { recursive: true, force: true });
    });
    return { root, json, db, keep, close };
}

async function harness(t) {
    const { createAuthority } = await import('../../code/desktop_unity/phase2-authority.mjs');
    const dir = setup(t);
    const env = { ...profile, FU_XUAN_DATA: dir.root };
    let api;
    function boot(options = {}) {
        if (api) { dir.close(api); api = null; }
        api = dir.keep(createAuthority({ dataRoot: dir.root, readBody: req => JSON.stringify(req.body),
            taskStore: new Map(), cancelTask: assert.fail, storageEnv: { ...env, ...options } }));
    }
    async function request(method, pathname, body, expected = 200) {
        const response = {
            writeHead(code) { this.code = code; },
            end(value) { this.result = JSON.parse(value); },
        };
        await api.handle({ method, body }, response, { pathname });
        assert.equal(response.code, expected, pathname);
        return response.result;
    }
    const workerId = randomUUID().replaceAll('-', '');
    const heartbeat = () => request('POST', '/v1/runtime', { workerId, grabActive: false });
    async function begin(text) {
        await heartbeat();
        const { turn } = await request('POST', '/v1/session', { text, origin: 'webview' }, 201);
        await heartbeat();
        return { id: turn.id, epoch: turn.epoch, workerId };
    }
    const reply = (turn, overrides = {}, code) => request('POST', '/v1/runtime/reply',
        { ...turn, status: 'completed', sensitive: false, reply: '答案', ...overrides }, code);
    return { ...dir, boot, request, begin, reply, heartbeat, api: () => api };
}

test('BOM import is lossless, edits survive restart, JSON rollback matches, stale CAS fails', async t => {
    const h = await harness(t);
    const original = fs.readFileSync(h.json);
    h.boot();
    const get = () => h.request('GET', '/v1/runtime/memory');
    const first = await get();
    assert.deepEqual(first.data, initial);
    assert.deepEqual(fs.readFileSync(h.json), original);
    await h.request('PATCH', '/v1/memory/a', { revision: first.revision, summary: '已更新' });
    h.boot();
    await h.request('PUT', '/v1/runtime/memory', { revision: first.revision, data: initial }, 409);
    const edited = await get();
    assert.deepEqual(edited.data.entries[0].nested, { keep: 42 });
    assert.equal(edited.data.entries[0].summary, '已更新');
    await h.request('DELETE', '/v1/memory/a', { revision: edited.revision });
    h.boot();
    const latest = await get();
    assert.deepEqual(latest.data.entries, [initial.entries[1]]);
    assert.deepEqual(latest.data.extra, initial.extra);
    assert.deepEqual(latest.data, JSON.parse(fs.readFileSync(h.json, 'utf8')));
    const rollback = setup(t);
    fs.copyFileSync(h.json, rollback.json);
    const { createAuthority } = await import('../../code/desktop_unity/phase2-authority.mjs');
    const old = rollback.keep(createAuthority({ dataRoot: rollback.root, taskStore: new Map(), storageEnv: {} }));
    let recovered;
    await old.handle({ method: 'GET' }, { writeHead() {}, end(v) { recovered = JSON.parse(v); } },
        { pathname: '/v1/runtime/memory' });
    assert.deepEqual(recovered.data, latest.data);
    assert.equal(fs.existsSync(rollback.db), false);
});

test('restart restores only completed non-sensitive turns; old approvals, responses and work stay retired', async t => {
    const h = await harness(t);
    h.boot();
    const first = await h.begin('可记住');
    await h.reply(first);
    const sensitive = await h.begin('secret-marker');
    await h.reply(sensitive, { status: 'running', sensitive: true, reply: 'sensitive-marker' });
    await h.reply(sensitive);
    await h.reply(await h.begin('error-marker'), { status: 'error' });
    const pending = await h.begin('pending-marker');
    await h.request('POST', '/v1/runtime/approval', { turnId: pending.id, epoch: pending.epoch,
        tool: 'test', description: 'approval-marker' }, 201);
    h.api().recordTask({ id: randomUUID(), status: 'running', createdAt: Date.now(),
        task: 'task-marker', pendingApproval: { command: 'command-marker' } });
    const old = await h.request('GET', '/v1/session');
    h.boot();
    const restored = await h.request('GET', '/v1/session');
    assert.notEqual(restored.instanceId, old.instanceId);
    assert.equal(restored.activeId, null);
    assert.equal(restored.unityReady, false);
    assert.deepEqual(restored.turns.map(r => r.text), ['可记住']);
    assert.deepEqual((await h.request('GET', '/v1/approvals')).approvals, []);
    await h.heartbeat();
    await h.reply(pending, {}, 409);
    const { tasks } = await h.request('GET', '/v1/tasks');
    assert.equal(tasks[0].status, 'error');
    assert.equal(tasks[0].pendingApproval, null);
    assert.match(tasks[0].error, /结果未知/);
    assert(!fs.readFileSync(h.db).includes(Buffer.from('-marker')));
    h.boot({ FU_XUAN_HISTORY: '0' });
    assert.deepEqual((await h.request('GET', '/v1/session')).turns, []);
    await h.reply(await h.begin('不记录'));
    h.boot();
    assert.equal((await h.request('GET', '/v1/session')).turns.length, 1);
});

test('bounded history, no cross-profile reuse or concurrent takeover', async t => {
    const h = await harness(t);
    h.boot();
    const { createAuthority } = await import('../../code/desktop_unity/phase2-authority.mjs');
    assert.throws(() => createAuthority({dataRoot: h.root, storageEnv: { ...profile, FU_XUAN_DATA: h.root }}));
    for (let i = 0; i < 62; i++) {
        await h.reply(await h.begin('轮次' + i));
        h.api().recordTask({ id: randomUUID(), createdAt: i, status: 'done' });
    }
    h.boot();
    const { turns } = await h.request('GET', '/v1/session');
    assert.equal(turns.length, 60);
    assert.equal(turns[0].text, '轮次2');
    assert.equal((await h.request('GET', '/v1/tasks')).tasks.length, 20);
    assert.throws(() => h.boot({ FU_XUAN_CHARACTER_ID: 'other' }));
    assert.throws(() => h.boot({ FU_XUAN_PROFILE_ID: 'other' }));
    assert.throws(() => h.boot({ FU_XUAN_STORAGE: 'json' }));
    assert.throws(() => h.boot({ FU_XUAN_PROFILE_ID: '../invalid' }));
    assert.throws(() => h.boot({ FU_XUAN_DATA: '' }));
    h.boot();
    assert.equal((await h.request('GET', '/v1/session')).turns.length, 60);
});

test('invalid JSON, external changes and newer schema fail closed', async t => {
    const h = await harness(t);
    fs.writeFileSync(h.json, '{bad');
    assert.throws(h.boot);
    assert.equal(fs.existsSync(h.db), false);
    fs.writeFileSync(h.json, JSON.stringify(initial));
    h.boot();
    fs.writeFileSync(h.json, JSON.stringify({ ...initial, extra: 99 }));
    await h.request('GET', '/v1/runtime/memory', undefined, 503);
    assert.throws(h.boot);
    assert.equal(JSON.parse(fs.readFileSync(h.json)).extra, 99);
    fs.writeFileSync(h.json, JSON.stringify(initial));
    const db = new DatabaseSync(h.db);
    db.exec('PRAGMA user_version=99');
    db.close();
    assert.throws(h.boot);
});

test('invalid SQLite metadata blocks startup without overwriting either copy', async t => {
    const h = await harness(t);
    h.boot();
    const saved = fs.readFileSync(h.json);
    h.close(h.api());
    const db = h.keep(new DatabaseSync(h.db));
    db.exec("UPDATE memory_state SET metadata = '{bad'");
    h.close(db);
    const { openStorage, memoryStore } = await import('../../code/desktop_unity/bridge-storage.mjs');
    assert.throws(() => openStorage(h.root, memoryStore(h.root), { ...profile, FU_XUAN_DATA: h.root }),
        /Cannot open Bridge storage/);
    assert.deepEqual(fs.readFileSync(h.json), saved);
    const check = h.keep(new DatabaseSync(h.db, { readOnly: true }));
    assert.equal(check.prepare('SELECT metadata FROM memory_state').get().metadata, '{bad');
});

test('simulated crash before or after mirror rename repairs exactly the committed revision', async t => {
    const { openStorage } = await import('../../code/desktop_unity/bridge-storage.mjs');
    for (const afterRename of [false, true]) {
        const d = setup(t);
        let fault = true;
        const legacy = {
            read() {
                const src = fs.readFileSync(d.json, 'utf8');
                return { data: JSON.parse(src.replace(/^\uFEFF/, '')),
                    revision: createHash('sha256').update(src).digest('hex') };
            },
            write(data) {
                if (afterRename || !fault) fs.writeFileSync(d.json, JSON.stringify(data, null, 2));
                if (fault) throw new Error('simulated interruption');
                return this.read();
            },
        };
        const open = () => d.keep(openStorage(d.root, legacy, { ...profile, FU_XUAN_DATA: d.root }));
        const store = open();
        const changed = { ...initial, entries: [] };
        assert.throws(() => store.memory.write(changed, legacy.read().revision), /simulated/);
        d.close(store);
        fault = false;
        const restored = open();
        assert.deepEqual(restored.memory.read().data, changed);
        assert.deepEqual(legacy.read().data, changed);
    }
});

test('offline import and rollback never overwrite data, include credentials or cross profiles', t => {
    const { spawnSync } = require('node:child_process');
    const { root, json } = setup(t);
    fs.writeFileSync(path.join(root, 'pet_config.json'), 'unrelated');
    const original = fs.readFileSync(json);
    const target = path.join(root, 'fresh');
    const copy = (mode, src, dest, role = 'fuxuan') => spawnSync(process.execPath,
        [path.join(__dirname, '../maintenance/bridge_memory_copy.mjs'), mode, src, dest, 'owner', role],
        { encoding: 'utf8', windowsHide: true });
    const migrated = copy('import', root, target);
    assert.equal(migrated.status, 0);
    assert(!migrated.stdout.includes('旧记忆'));
    assert.deepEqual(fs.readFileSync(json), original);
    assert(!fs.existsSync(path.join(root, 'bridge.sqlite')));
    assert.equal(copy('import', root, target).status, 1);
    assert.equal(copy('rollback', target, path.join(root, 'wrong'), 'other').status, 1);
    assert(!fs.existsSync(path.join(root, 'wrong')));
    const out = path.join(root, 'rollback');
    assert.equal(copy('rollback', target, out).status, 0);
    assert.deepEqual(fs.readdirSync(out), ['pet_memory.json']);
    assert.deepEqual(fs.readFileSync(path.join(out, 'pet_memory.json')), original);
    fs.writeFileSync(path.join(target, 'pet_memory.json'), '{}');
    assert.equal(copy('rollback', target, path.join(root, 'bad')).status, 1);
    assert(!fs.existsSync(path.join(root, 'bad')));
});

test('two simultaneous character roots keep separate facts and turns across opposite restart order', async t => {
    const a = await harness(t);
    const b = await harness(t);
    const idB = { FU_XUAN_CHARACTER_ID: 'second-role' };
    a.boot();
    b.boot(idB);
    async function change(h, label) {
        const { revision } = await h.request('GET', '/v1/memory');
        await h.request('PATCH', '/v1/memory/a', { revision, summary: label });
        await h.reply(await h.begin(label));
    }
    await Promise.all([change(a, 'profile-A'), change(b, 'profile-B')]);
    b.boot(idB);
    a.boot();
    for (const [h, own, other] of [[a, 'profile-A', 'profile-B'], [b, 'profile-B', 'profile-A']]) {
        const facts = (await h.request('GET', '/v1/memory')).entries;
        assert.deepEqual(facts.map(e => e.summary), [own]);
        assert.deepEqual((await h.request('GET', '/v1/session')).turns.map(e => e.text), [own]);
        assert(!fs.readFileSync(h.json, 'utf8').includes(other));
        assert(!fs.readFileSync(h.db).includes(Buffer.from(other)));
    }
});
