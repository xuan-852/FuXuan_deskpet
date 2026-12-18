import { createHash, randomUUID } from 'node:crypto';
import { appendFileSync, existsSync, mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const snapshotFields = ['apertureMode', 'foregroundApp', 'visibleWindows', 'taskbarRect',
    'inputRhythm', 'radarHotspots', 'focusRoiSummary'];
const snapshotLifetime = 5000;
const turnLifetime = 180_000;
const turnLimit = 60;
const maxReply = 24000;
const controlRequests = {
    grab: 0, grab_released: 0, emergency_stop: 0, privacy_revoked: 0,
    recall: 1, stop: 1, user_message: 1,
};
const isObject = value => value !== null && typeof value === 'object' && !Array.isArray(value);
const isText = (value, limit) => typeof value === 'string' && [...value].length <= limit;
const int = (value, min = Number.MIN_SAFE_INTEGER) => Number.isSafeInteger(value) && value >= min;
const tuple = (value, length) => Array.isArray(value) && value.length === length;
const rect = value => tuple(value, 4) && value.every(x => int(x));
const exact = (object, fields) => isObject(object) && Object.keys(object).length === fields.length &&
    fields.every(key => Object.hasOwn(object, key));
const activeTask = task => task.status === 'queued' || task.status === 'running';

class HttpError extends Error {
    constructor(status, message) {
        super(message);
        this.status = status;
    }
}
function demand(condition, status, message) {
    if (!condition) throw new HttpError(status, message);
}

export function decodeSnapshot(raw) {
    demand(Buffer.byteLength(raw, 'utf8') <= 500, 413, 'Snapshot must be at most 500 UTF-8 bytes');
    const value = JSON.parse(raw);
    const required = ['schemaVersion', 'timestampUtc', 'privacyProtected'];
    demand(isObject(value) && value.schemaVersion === 1 && typeof value.privacyProtected === 'boolean' &&
        /^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?(?:Z|[+-]\d\d:\d\d)$/i.test(value.timestampUtc) &&
        Number.isFinite(Date.parse(value.timestampUtc)), 400, 'Invalid WorldStateSnapshot v1 header');
    if (value.privacyProtected) {
        demand(exact(value, required), 400, 'Protected snapshots may contain only the header');
        return value;
    }
    demand(exact(value, [...required, ...snapshotFields]), 400, 'Invalid WorldStateSnapshot v1 fields');
    const { apertureMode, foregroundApp, visibleWindows, taskbarRect, inputRhythm, radarHotspots, focusRoiSummary } = value;
    demand(['Companion', 'Curious', 'Assistant'].includes(apertureMode) &&
        (foregroundApp === null || (tuple(foregroundApp, 3) && isText(foregroundApp[0], 32) &&
            isText(foregroundApp[1], 96) && typeof foregroundApp[2] === 'string')) &&
        Array.isArray(visibleWindows) && visibleWindows.length <= 5 &&
        visibleWindows.every(window => tuple(window, 2) && window.every(rect)) &&
        (taskbarRect === null || rect(taskbarRect)) &&
        tuple(inputRhythm, 7) && inputRhythm.slice(0, 5).every((x, i) => int(x, i < 2 ? undefined : 0)) &&
        inputRhythm.slice(5).every(x => typeof x === 'boolean') &&
        Array.isArray(radarHotspots) && radarHotspots.length <= 3 && radarHotspots.every(hit =>
            tuple(hit, 4) && int(hit[0], 1) && rect(hit[1]) && Number.isFinite(hit[2]) &&
            hit[2] >= 0 && hit[2] <= 1 && ['Appeared', 'Habituated'].includes(hit[3])) &&
        (focusRoiSummary === null || isText(focusRoiSummary, 300)), 400, 'Invalid WorldStateSnapshot v1 data');
    return value;
}

function emptyMemory() {
    return { entries: [], coreFacts: [], conversationSummary: '', conversationSummaryAt: '',
        lastReflectionIndex: 0, lastReflectionAt: '', lastReflectionId: '' };
}

function memoryStore(dataRoot) {
    const path = join(dataRoot, 'pet_memory.json');
    function read() {
        let source;
        if (existsSync(path)) {
            source = readFileSync(path, 'utf8');
        } else {
            source = JSON.stringify(emptyMemory());
        }
        const revision = createHash('sha256').update(source).digest('hex');
        let data;
        try {
            data = JSON.parse(source.replace(/^\uFEFF/, ''));
        } catch (error) {
            if (!(error instanceof SyntaxError)) throw error;
            throw new HttpError(503, 'Memory store has an invalid format');
        }
        demand(isObject(data) && Array.isArray(data.entries), 503, 'Memory store has an invalid format');
        return { data, revision };
    }
    function write(data) {
        mkdirSync(dataRoot, { recursive: true });
        const temporary = path + '.' + randomUUID() + '.tmp';
        try {
            writeFileSync(temporary, JSON.stringify(data, null, 2), { flag: 'wx' });
            renameSync(temporary, path);
        } finally {
            rmSync(temporary, { force: true });
        }
        return read();
    }
    return { read, write };
}

function send(res, status, value) {
    res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store',
        'X-Content-Type-Options': 'nosniff' });
    res.end(JSON.stringify({ success: status < 400, ...value }));
}

export function createAuthority({ dataRoot, readBody, taskStore, cancelTask, now = Date.now }) {
    const instanceId = randomUUID();
    const memory = memoryStore(dataRoot);
    const turns = [];
    const listeners = new Set();
    const nativeApprovals = new Map();
    let control = { epoch: 0, priority: 4, reason: 'ready', origin: 'bridge' };
    let snapshot = null;
    let snapshotStamp = -Infinity;
    let active = null;
    let unityLeaseUntil = 0;
    let workerId = null;
    let grabUntil = 0;

    const profile = () => ({ schemaVersion: 1, instanceId, control });
    const publicTurn = turn => ({ id: turn.id, epoch: turn.epoch, status: turn.status,
        text: turn.text, reply: turn.reply, createdAt: turn.createdAt, origin: turn.origin });

    function publish() {
        if (!listeners.size) return;
        const body = JSON.stringify(session());
        for (const res of listeners) {
            if (res.writableLength > 256 * 1024) res.destroy();
            else res.write('data: ' + body + '\n\n');
        }
    }

    function session() {
        return { ...profile(), unityReady: unityLeaseUntil > now(), activeId: active?.id ?? null,
            turns: turns.map(publicTurn) };
    }

    function audit(entry, outcome) {
        mkdirSync(dataRoot, { recursive: true });
        // The audit stores identifiers, tool names and decisions only.
        appendFileSync(join(dataRoot, 'phase2-approval-audit.jsonl'), JSON.stringify({
            at: new Date(now()).toISOString(), id: entry.id, epoch: entry.epoch ?? control.epoch,
            tool: entry.tool, outcome,
        }) + '\n');
    }

    function resolve(entry, status) {
        audit(entry, status);
        entry.status = status;
    }

    function retire(status) {
        if (!active) return;
        const turn = active;
        active = null;
        turn.status = status;
        for (const approval of nativeApprovals.values()) {
            if (approval.turnId !== turn.id || approval.status !== 'pending') continue;
            approval.status = 'cancelled';
            try { audit(approval, 'cancelled'); }
            catch { console.error('[Phase 2] Could not audit a cancelled approval'); }
        }
    }

    function advance(reason, origin, priority) {
        // All mutations, stream invalidation and task cancellation happen in this event-loop turn.
        control = { epoch: control.epoch + 1, priority, reason, origin };
        if (reason === 'privacy_revoked')
            for (const turn of turns) if (turn.sensitive) turn.reply = '';
        retire('interrupted');
        for (const task of taskStore.values()) {
            if (activeTask(task)) cancelTask(task.id);
        }
    }

    function expire() {
        if (snapshot && snapshot.validUntil <= now()) snapshot = null;
        const lostWorker = unityLeaseUntil > 0 && unityLeaseUntil <= now();
        if (lostWorker) unityLeaseUntil = 0;
        if (active && (active.deadline <= now() || unityLeaseUntil <= now())) {
            retire('expired');
            for (const task of taskStore.values()) if (activeTask(task)) cancelTask(task.id);
            publish();
        } else if (lostWorker) {
            // An idle player has no turn to retire. Notify SSE clients once per lease loss.
            publish();
        }
        for (const [id, approval] of nativeApprovals) {
            if (approval.status === 'pending' && approval.expiresAt <= now()) resolve(approval, 'expired');
            if (approval.expiresAt + 60_000 <= now()) nativeApprovals.delete(id);
        }
    }

    function requireCurrent(id, epoch) {
        demand(active?.id === id && active.epoch === epoch && epoch === control.epoch, 409, 'Stale or inactive turn');
        return active;
    }

    const readJson = async (req, limit = 16_384) => JSON.parse(await readBody(req, limit));
    const clock = () => new Date(now()).toISOString();
    const taskApproval = entry => entry.pendingApproval && (entry.pendingApproval.expiresAtMs === 0 ||
        entry.pendingApproval.expiresAtMs > now()) ? entry.pendingApproval : null;
    const taskView = entry => ({ id: entry.id, status: entry.status, text: entry.task,
        steps: entry.steps, result: entry.result, error: entry.error, pendingApproval: taskApproval(entry) });

    async function route(req, res, url) {
        const path = url.pathname;
        const method = req.method;
        expire();

        if (path === '/v1/world-state' && method === 'GET')
            return send(res, 200, { snapshot: snapshot?.value ?? null });
        if (path === '/v1/world-state' && method === 'PUT') {
            const value = decodeSnapshot(await readBody(req, 500));
            const stamp = Date.parse(value.timestampUtc);
            demand(stamp > snapshotStamp && Math.abs(now() - stamp) < snapshotLifetime, 409, 'Stale snapshot');
            snapshotStamp = stamp;
            if (value.privacyProtected && snapshot?.value.privacyProtected === false)
                advance('privacy_revoked', 'unity', 0);
            // The local OCR result never becomes a Bridge session or memory field.
            if (!value.privacyProtected) value.focusRoiSummary = null;
            snapshot = { value, validUntil: stamp + snapshotLifetime };
            publish();
            return send(res, 200, profile());
        }

        if (path === '/v1/control' && method === 'GET') return send(res, 200, profile());
        if (path === '/v1/control' && method === 'POST') {
            const body = await readJson(req, 512);
            const priority = Object.hasOwn(controlRequests, body?.reason) ? controlRequests[body.reason] : undefined;
            demand(exact(body, ['reason', 'origin']) && priority !== undefined &&
                ['unity', 'webview'].includes(body.origin) && (priority !== 0 || body.origin === 'unity'),
                400, 'Unknown control request');
            if (body.reason === 'grab') grabUntil = now() + 2500;
            if (body.reason === 'grab_released') grabUntil = 0;
            if (body.reason === 'privacy_revoked') {
                snapshotStamp = Math.max(snapshotStamp, now());
                snapshot = { value: { schemaVersion: 1, timestampUtc: clock(), privacyProtected: true },
                    validUntil: now() + snapshotLifetime };
            }
            if (body.reason !== 'grab_released') {
                demand(priority === 0 || grabUntil <= now(), 409, 'P0 grab owns control');
                advance(body.reason, body.origin, priority);
            }
            publish();
            return send(res, 200, profile());
        }

        if (path === '/v1/session' && method === 'GET') return send(res, 200, session());
        if (path === '/v1/session' && method === 'POST') {
            const body = await readJson(req);
            demand(exact(body, ['text', 'origin']) && ['unity', 'webview'].includes(body.origin) &&
                isText(body.text, 4000) && body.text.trim(), 400, 'Expected an explicit user message');
            expire();
            demand(unityLeaseUntil > now(), 503, 'DesktopPet chat executor is offline');
            demand(grabUntil <= now(), 409, 'P0 grab owns control');
            advance('user_message', body.origin, 1);
            active = { id: randomUUID(), epoch: control.epoch, status: 'queued', text: body.text.trim(),
                origin: body.origin, createdAt: now(), deadline: now() + turnLifetime, reply: '' };
            turns.push(active);
            if (turns.length > turnLimit) turns.shift();
            publish();
            return send(res, 201, { ...profile(), turn: publicTurn(active) });
        }

        if (path === '/v1/runtime' && method === 'POST') {
            const body = await readJson(req, 512);
            demand(exact(body, ['grabActive', 'workerId']) && typeof body.grabActive === 'boolean' &&
                typeof body.workerId === 'string' && /^[a-f0-9]{32}$/.test(body.workerId),
                400, 'Invalid runtime heartbeat');
            const wasOffline = unityLeaseUntil <= now();
            demand(wasOffline || workerId === body.workerId, 409, 'A DesktopPet worker already owns the lease');
            workerId = body.workerId;
            unityLeaseUntil = now() + 5000;
            if (body.grabActive && grabUntil <= now()) advance('grab', 'unity', 0);
            if (body.grabActive) grabUntil = now() + 2500;
            else grabUntil = 0;
            if (active?.status === 'queued') active.status = 'running';
            if (wasOffline || body.grabActive) publish();
            const approvals = active ? [...nativeApprovals.values()].filter(a => a.turnId === active.id) : [];
            return send(res, 200, { ...profile(), turn: active ? publicTurn(active) : null, approvals });
        }

        if (path === '/v1/runtime/reply' && method === 'POST') {
            const body = await readJson(req, 128 * 1024);
            demand(exact(body, ['id', 'epoch', 'reply', 'status', 'workerId', 'sensitive']) &&
                typeof body.sensitive === 'boolean' &&
                isText(body.reply, maxReply) && ['running', 'completed', 'error'].includes(body.status),
                400, 'Invalid reply update');
            demand(workerId === body.workerId, 409, 'Reply is from a stale DesktopPet worker');
            const turn = requireCurrent(body.id, body.epoch);
            demand(turn.status === 'running', 409, 'Turn has not been accepted');
            turn.reply = body.reply;
            turn.sensitive ||= body.sensitive;
            if (body.status !== 'running') retire(body.status);
            publish();
            return send(res, 200, profile());
        }

        if (path === '/v1/events' && method === 'GET') {
            demand(listeners.size < 8, 503, 'Too many event streams');
            res.writeHead(200, { 'Content-Type': 'text/event-stream; charset=utf-8',
                'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' });
            listeners.add(res);
            res.write('data: ' + JSON.stringify(session()) + '\n\n');
            res.on('close', () => listeners.delete(res));
            return;
        }

        if (path === '/v1/tasks' && method === 'GET')
            return send(res, 200, { tasks: [...taskStore.values()].slice(-20).reverse().map(taskView) });

        if (path === '/v1/approvals' && method === 'GET') {
            const local = [...nativeApprovals.values()].filter(entry => entry.status === 'pending');
            const gateway = [...taskStore.values()].filter(activeTask).flatMap(task => {
                const pending = taskApproval(task);
                if (!pending) return [];
                return [{ id: pending.id, taskId: task.id, description: pending.command, status: 'pending',
                    expiresAt: pending.expiresAtMs || null, priority: 2 }];
            });
            return send(res, 200, { approvals: [...local, ...gateway] });
        }

        if (path === '/v1/runtime/approval' && method === 'POST') {
            const body = await readJson(req, 4096);
            demand(exact(body, ['turnId', 'epoch', 'tool', 'description']) &&
                /^[a-z0-9_]{1,64}$/.test(body.tool) && isText(body.description, 240), 400, 'Invalid approval request');
            requireCurrent(body.turnId, body.epoch);
            demand(![...nativeApprovals.values()].some(a => a.status === 'pending'), 409, 'Approval already pending');
            const entry = { ...body, id: randomUUID(), priority: 2, expiresAt: now() + 60000, status: 'pending' };
            audit(entry, 'requested');
            nativeApprovals.set(entry.id, entry);
            return send(res, 201, { approval: entry });
        }

        const approvalId = /^\/v1\/approvals\/([a-f0-9-]{36})$/.exec(path)?.[1];
        if (approvalId && method === 'POST') {
            const body = await readJson(req, 256);
            demand(exact(body, ['allow']) && typeof body.allow === 'boolean', 400, 'Invalid approval decision');
            const entry = nativeApprovals.get(approvalId);
            demand(entry?.status === 'pending' && entry.expiresAt > now(), 409, 'Approval is no longer pending');
            requireCurrent(entry.turnId, entry.epoch);
            resolve(entry, body.allow ? 'allowed' : 'denied');
            return send(res, 200, { approval: entry });
        }

        if (path === '/v1/memory' && method === 'GET') {
            const { data, revision } = memory.read();
            return send(res, 200, { revision, entries: data.entries.filter(entry => entry.tier === 'durable') });
        }
        if (path === '/v1/runtime/memory' && method === 'GET') return send(res, 200, memory.read());
        if (path === '/v1/runtime/memory' && method === 'PUT') {
            const body = await readJson(req, 128 * 1024);
            const { revision } = memory.read();
            demand(body.revision === revision, 409, 'Memory revision conflict');
            demand(isObject(body.data) && Array.isArray(body.data.entries) && body.data.entries.length <= 100 &&
                Array.isArray(body.data.coreFacts), 400, 'Invalid memory data');
            return send(res, 200, memory.write(body.data));
        }

        const memoryId = /^\/v1\/memory\/([a-zA-Z0-9_-]{1,80})$/.exec(path)?.[1];
        if (memoryId && ['PATCH', 'DELETE'].includes(method)) {
            const body = await readJson(req, 2048);
            const { data, revision } = memory.read();
            demand(body.revision === revision, 409, 'Memory revision conflict');
            const index = data.entries.findIndex(entry => entry.id === memoryId && entry.tier === 'durable');
            demand(index >= 0, 404, 'Long-term memory not found');
            if (method === 'DELETE') data.entries.splice(index, 1);
            else {
                demand(exact(body, ['revision', 'summary']) && isText(body.summary, 180) && body.summary.trim(),
                    400, 'Invalid memory summary');
                data.entries[index].summary = body.summary.trim();
            }
            return send(res, 200, { revision: memory.write(data).revision });
        }

        return send(res, 404, { error: 'Unknown v1 route. Use /v1/world-state, /v1/control, /v1/session, /v1/runtime, /v1/events, /v1/tasks, /v1/memory or /v1/approvals.' });
    }

    // Sweep leases even when both HTTP clients disappear. The timer does not keep the server alive.
    const timer = setInterval(() => {
        try { expire(); } catch { console.error('[Phase 2] Could not record an expired approval'); }
    }, 1000);
    timer.unref();

    return {
        taskEpoch() { return grabUntil <= now() ? control.epoch : null; },
        async handle(req, res, url) {
            try { await route(req, res, url); }
            catch (error) {
                const status = error.status || error.statusCode || (error instanceof SyntaxError ? 400 : 503);
                if (!res.headersSent)
                    send(res, status, { error: status >= 500 ? 'Bridge state unavailable' :
                        error instanceof SyntaxError ? 'Invalid JSON' : error.message });
            }
        },
        auditTaskApproval(task, pending, outcome) {
            audit({ id: pending.id, tool: pending.kind || 'gateway', epoch: task.epoch }, outcome);
        },
    };
}
