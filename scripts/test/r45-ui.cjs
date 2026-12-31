'use strict';

// Offline UI contract. Run the real application source with a tiny DOM, in-memory
// HTTP responses and synthetic WebView events. No native host, credentials or network.
const assert = require('node:assert/strict');
const { test } = require('node:test');
const { readFileSync } = require('node:fs');
const { join } = require('node:path');
const { randomUUID } = require('node:crypto');
const vm = require('node:vm');

const frontend = join(__dirname, '../../frontend');
const html = readFileSync(join(frontend, 'index.html'), 'utf8');
const app = new vm.Script(readFileSync(join(frontend, 'app.js'), 'utf8'), { filename: 'frontend/app.js' });
const flush = () => new Promise(resolve => setImmediate(resolve));
const instanceId = randomUUID();
const snapshot = { unityReady: true, projectDelegation: 1, instanceId, control: { epoch: 4 }, turns: [] };

class Element {
    constructor(tag = '') {
        this.tagName = tag.toUpperCase();
        this.listeners = new Map();
        this.children = [];
        this.dataset = {};
        this.classList = { toggle() {} };
        this.style = { setProperty() {}, removeProperty() {} };
        this.hidden = this.disabled = this.open = false;
        this.value = this.text = '';
    }
    addEventListener(type, fn) {
        if (!this.listeners.has(type)) this.listeners.set(type, []);
        this.listeners.get(type).push(fn);
    }
    emit(type, props) {
        const event = { target: this, isTrusted: false, preventDefault() {}, ...props };
        for (const fn of this.listeners.get(type) || []) fn(event);
    }
    append(...nodes) { this.children.push(...nodes); }
    appendChild(node) { this.append(node); }
    replaceChildren(...nodes) { this.children = nodes; }
    set textContent(value) { this.text = String(value); this.replaceChildren(); }
    get textContent() { return this.text + this.children.map(el => el.textContent ?? el).join(''); }
    set innerHTML(value) { this.textContent = value; }
    showModal() { this.open = true; }
    close() { this.open = false; }
    focus() {}
    setAttribute() {}
    find(tag) {
        if (this.tagName === tag) return this;
        return this.children.map(el => el.find?.(tag)).find(Boolean);
    }
}

async function openPage({ host = true, bridge = true } = {}) {
    const ids = new Map();
    for (const match of html.matchAll(/<(\w+)\b[^>]*\bid="([^"]+)"[^>]*>/g)) {
        const el = new Element(match[1]);
        el.id = match[2];
        el.hidden = /\shidden\b/.test(match[0]);
        el.disabled = /\sdisabled\b/.test(match[0]);
        ids.set(el.id, el);
    }
    const get = id => ids.get(id);
    const document = Object.assign(new Element(), {
        documentElement: new Element(), body: new Element(), getElementById: get,
        querySelectorAll: () => [], querySelector: () => null, createElement: tag => new Element(tag),
    });
    const webview = new Element();
    const messages = [], requests = [], timers = [], pending = new Map(), results = new Map();
    webview.postMessage = message => messages.push(message);
    const native = data => webview.emit('message', { data });
    const location = { protocol: 'http:', hostname: '127.0.0.1', search: '?view=reminders' };
    let nextEvent;
    const reader = { read: () => new Promise(resolve => { nextEvent = resolve; }), releaseLock() {} };
    async function session(data) {
        assert.ok(nextEvent, 'SSE listener should be connected');
        const resolve = nextEvent;
        nextEvent = null;
        resolve({ value: Buffer.from('data: ' + JSON.stringify(data) + '\n\n'), done: false });
        await flush();
    }
    function defer(path) {
        let resume;
        const promise = new Promise(resolve => { resume = resolve; });
        pending.set(path, promise);
        return async value => { resume(value); await flush(); };
    }
    async function fetch(path, { method = 'GET', body } = {}) {
        requests.push({ path, method, body: body && JSON.parse(body) });
        if (path === '/v1/events') return { ok: true, body: { getReader: () => reader } };
        let payload = results.get(path);
        if (pending.has(path)) {
            const promise = pending.get(path);
            pending.delete(path);
            payload = await promise;
        }
        return { ok: true, json: async () => ({ success: true, ...payload }) };
    }
    const timeouts = new Map();
    function setTimeout(fn, delay) {
        const id = Symbol();
        timeouts.set(id, { fn, delay });
        return id;
    }
    const clearTimeout = id => timeouts.delete(id);
    const expire = async () => {
        for (const [id, job] of [...timeouts]) {
            if (job.delay !== 90000) continue;
            clearTimeout(id);
            job.fn();
        }
        await flush();
    };
    const window = { location, chrome: { webview }, crypto: { randomUUID }, setTimeout, clearTimeout };
    app.runInNewContext({
        document, window, crypto: window.crypto, location, fetch, TextDecoder, URLSearchParams, AbortController,
        setInterval: fn => timers.push(fn), setTimeout, clearTimeout,
    });
    document.emit('DOMContentLoaded');
    await flush();
    if (host) native('projects:available');
    await session({ ...snapshot, projectDelegation: bridge ? 1 : undefined });
    const click = (id, isTrusted = true) => get(id).emit('click', { isTrusted });
    const input = (id, value) => { get(id).value = value; get(id).emit('input'); };
    const select = async name => { input('project-id', name); click('project-switch'); await flush(); };
    const poll = async () => { for (const fn of timers) fn(); await flush(); };
    const posts = () => requests.filter(req => req.method === 'POST');
    return { get, native, session, select, click, input, poll, messages, results, defer, posts, expire };
}

function projectResults(page, id, marker) {
    const taskId = randomUUID();
    const task = { id: taskId, projectId: id, status: 'running', text: 'README.md ' + marker };
    const approval = { id: randomUUID(), taskId, projectId: id, description: 'Approve ' + marker };
    page.results.set('/v1/tasks?projectId=' + id, { tasks: [task] });
    page.results.set('/v1/approvals?projectId=' + id, { approvals: [approval] });
    return approval;
}

function expectOnly(page, marker) {
    for (const id of ['task-cards', 'report-recent-list', 'approval-detail'])
        assert.ok(page.get(id).textContent.includes(marker), id + ' should show ' + marker);
    assert.equal(page.get('tool-approval').open, true);
}

test('without both the host and Bridge capability, ordinary chat never submits project work', async () => {
    for (const options of [{ host: false }, { bridge: false }]) {
        const p = await openPage(options);
        assert.equal(p.get('project-panel').hidden, true);
        await p.select('A');
        p.input('project-task', 'do not submit');
        p.click('project-send');
        p.input('composer-input', 'just chatting');
        p.click('btn-send');
        await flush();
        assert.deepEqual(p.messages, []);
        assert.deepEqual(p.posts(), [
            { path: '/v1/session', method: 'POST', body: { origin: 'webview', text: 'just chatting' } },
        ]);
    }
});

test('only an explicit gesture requests review, cancellation leaves no job and cannot auto-retry', async () => {
    const p = await openPage();
    assert.equal(p.get('project-panel').hidden, false);
    await p.select('A');
    const task = 'Check a | b';
    p.input('project-task', task);
    p.click('project-send', false);
    assert.deepEqual(p.messages, []);
    p.click('project-send');
    p.click('project-send');
    assert.equal(p.messages.length, 1);
    const [prefix, ...rest] = p.messages[0].split('|');
    assert.match(prefix, /^delegate:[\da-f-]{36}$/);
    assert.equal(rest.join('|'), ['A', instanceId, '4', task].join('|'));
    p.native(prefix + '|cancelled');
    await p.poll();
    assert.equal(p.messages.length, 1);
    assert.deepEqual(p.posts(), []);
    assert.equal(p.get('task-cards').textContent, '');
});

test('old tasks and approvals cannot repopulate A after A -> B -> A', async () => {
    const p = await openPage();
    const old = projectResults(p, 'A', 'obsolete');
    const release = p.defer('/v1/approvals?projectId=A');
    await p.select('A');
    projectResults(p, 'B', 'second');
    await p.select('B');
    expectOnly(p, 'second');
    projectResults(p, 'A', 'latest');
    await p.select('A');
    expectOnly(p, 'latest');
    await release({ approvals: [old] });
    expectOnly(p, 'latest');
    assert.deepEqual(p.get('project-recent').children.map(row => row.value), ['A', 'B']);
    for (const id of ['task-cards', 'approval-detail', 'report-recent-list'])
        assert.doesNotMatch(p.get(id).textContent, /obsolete|second/);
});

test('late approval decision cannot close the new project dialog; cancellation stays scoped', async () => {
    const p = await openPage();
    const a = projectResults(p, 'A', 'first');
    const b = projectResults(p, 'B', 'second');
    await p.select('A');
    expectOnly(p, 'first');
    const approve = '/task/' + a.taskId + '/approve?projectId=A';
    const release = p.defer(approve);
    p.click('approval-allow');
    await p.select('B');
    expectOnly(p, 'second');
    await release({});
    expectOnly(p, 'second');
    p.click('approval-deny');
    await flush();
    p.get('task-cards').find('BUTTON').emit('click', { isTrusted: true });
    await flush();
    assert.deepEqual(p.posts().map(r => r.path), [
        approve, '/task/' + b.taskId + '/approve?projectId=B', '/task/' + b.taskId + '/cancel?projectId=B',
    ]);
    assert.equal(p.posts()[0].body.approvalId, a.id);
    assert.equal(p.posts()[1].body.approvalId, b.id);
    assert.equal(p.posts()[1].body.decision, 'deny');
});

test('a failed previous request cannot hide another project approval; clearing restores ordinary scope', async () => {
    const p = await openPage();
    const stale = p.defer('/v1/tasks?projectId=A');
    await p.select('A');
    projectResults(p, 'B', 'current');
    await p.select('B');
    expectOnly(p, 'current');
    await stale({ success: false, error: 'late failure in A' });
    expectOnly(p, 'current');
    p.results.set('/v1/tasks', { tasks: [{ id: randomUUID(), text: 'ordinary', status: 'done' }] });
    p.click('project-clear');
    await flush();
    assert.equal(p.get('tool-approval').open, false);
    assert.equal(p.get('project-composer').hidden, true);
    assert.match(p.get('task-cards').textContent, /ordinary/);
    assert.doesNotMatch(p.get('report-recent-list').textContent, /current/);
});

test('a late receipt never clears another project draft or acts as an approval', async () => {
    const p = await openPage();
    await p.select('A');
    p.input('project-task', 'First project');
    p.click('project-send');
    assert.equal(p.messages.length, 1);
    const id = p.messages[0].split('|')[0];
    await p.select('B');
    p.input('project-task', 'Second project');
    p.native(id + '|accepted');
    await flush();
    assert.equal(p.get('project-task').value, 'Second project');
    assert.deepEqual(p.posts(), []);
    assert.equal(p.messages.length, 1);
});

test('character changes clear the previous project and ignore its detached cancel button and stale approvals', async () => {
    const p = await openPage();
    const approval = projectResults(p, 'A', 'first');
    await p.select('A');
    const oldButton = p.get('task-cards').find('BUTTON');
    p.input('project-task', 'old draft');
    const stale = p.defer('/v1/approvals?projectId=A');
    await p.poll();
    await p.session({ ...snapshot, activeCharacterId: 'other', characterEpoch: 1,
        activeCharacter: { packId: 'other', displayName: 'Other' }, control: { epoch: 7 } });
    assert.equal(p.get('project-composer').hidden, true);
    assert.equal(p.get('project-task').value, '');
    assert.equal(p.get('tool-approval').open, false);
    assert.equal(p.get('approval-detail').textContent, '');
    assert.equal(p.get('project-recent').children.length, 0);
    assert.equal(p.get('task-cards').textContent, '');
    projectResults(p, 'A', 'new-role');
    await p.select('A');
    oldButton.emit('click', { isTrusted: true });
    await stale({ approvals: [approval] });
    expectOnly(p, 'new-role');
    assert.deepEqual(p.posts(), []);
});

test('only results for the selected project are rendered and an edited project ID cannot silently retarget a job', async () => {
    const p = await openPage();
    const foreign = projectResults(p, 'B', 'foreign');
    projectResults(p, 'A', 'local');
    p.results.get('/v1/tasks?projectId=A').tasks.unshift({ id: foreign.taskId, projectId: 'B', text: 'foreign' });
    p.results.get('/v1/approvals?projectId=A').approvals.unshift(foreign);
    await p.select('A');
    expectOnly(p, 'local');
    for (const id of ['task-cards', 'report-recent-list', 'approval-detail'])
        assert.doesNotMatch(p.get(id).textContent, /foreign/);
    p.input('project-id', 'B');
    p.input('project-task', 'Check README.md');
    p.click('project-send');
    assert.deepEqual(p.messages, []);
});

test('invalid project identifiers and multi-line drafts fail closed; a new foreground turn updates the epoch', async () => {
    const p = await openPage();
    await p.select('bad scope');
    assert.equal(p.get('project-composer').hidden, true);
    await p.select('dart.v2');
    for (const draft of ['', 'a'.repeat(601), 'one\ntwo', 'note\u202Eexample']) {
        p.input('project-task', draft);
        p.click('project-send');
    }
    assert.deepEqual(p.messages, []);
    await p.session({ ...snapshot, control: { epoch: 5 } });
    p.input('project-task', 'Check README.md');
    p.click('project-send');
    assert.equal(p.messages.length, 1);
    assert.equal(p.messages[0].split('|')[3], '5');
});

test('a missing host receipt releases the review without retrying; an old receipt cannot clear a newer draft', async () => {
    const p = await openPage();
    await p.select('A');
    p.input('project-task', 'First request');
    p.click('project-send');
    assert.equal(p.get('project-send').disabled, true);
    await p.expire();
    assert.equal(p.get('project-send').disabled, false);
    assert.equal(p.get('project-task').value, 'First request');
    assert.equal(p.messages.length, 1);
    assert.deepEqual(p.posts(), []);
    p.input('project-task', 'Next request');
    p.click('project-send');
    p.native(p.messages[0].split('|')[0] + '|accepted');
    assert.equal(p.get('project-send').disabled, true);
    assert.equal(p.get('project-task').value, 'Next request');
    p.native(p.messages[1].split('|')[0] + '|accepted');
    await flush();
    assert.equal(p.get('project-send').disabled, false);
    assert.equal(p.get('project-task').value, '');
});

test('a prior character receipt cannot clear even an identical draft in the same project', async () => {
    const p = await openPage();
    await p.select('A');
    p.input('project-task', 'Same task');
    p.click('project-send');
    const oldReceipt = p.messages[0].split('|')[0] + '|accepted';
    await p.session({ ...snapshot, activeCharacterId: 'other', characterEpoch: 2,
        activeCharacter: { packId: 'other', displayName: 'Other' }, control: { epoch: 8 } });
    await p.select('A');
    p.input('project-task', 'Same task');
    p.native(oldReceipt);
    await flush();
    assert.equal(p.get('project-task').value, 'Same task');
    assert.equal(p.get('project-status').textContent, '');
    assert.equal(p.messages.length, 1);
});
