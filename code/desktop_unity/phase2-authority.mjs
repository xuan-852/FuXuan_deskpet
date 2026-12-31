import { openRoleStorage, turnLimit } from './bridge-storage.mjs';
import { createCharacterPackRegistry } from './character-pack-registry.mjs';
import { createTaskWorldProjector } from './task-world-projection.mjs';
import { createHash, randomUUID } from 'node:crypto';
import { appendFileSync, existsSync, lstatSync, mkdirSync, readFileSync, readdirSync } from 'node:fs';
import { extname, join } from 'node:path';

const snapshotFields = ['apertureMode', 'foregroundApp', 'visibleWindows', 'taskbarRect',
    'inputRhythm', 'radarHotspots', 'focusRoiSummary'];
const snapshotLifetime = 5000;
const turnLifetime = 180_000;
const maxReply = 24000;
const controlRequests = {
    grab: 0, grab_released: 0, emergency_stop: 0, privacy_revoked: 0,
    recall: 1, stop: 1, user_message: 1, character_switch: 1,
};
const isObject = value => value !== null && typeof value === 'object' && !Array.isArray(value);
const isText = (value, limit) => typeof value === 'string' && [...value].length <= limit;
const int = (value, min = Number.MIN_SAFE_INTEGER) => Number.isSafeInteger(value) && value >= min;
const tuple = (value, length) => Array.isArray(value) && value.length === length;
const rect = value => tuple(value, 4) && value.every(x => int(x));
const exact = (object, fields) => isObject(object) && Object.keys(object).length === fields.length &&
    fields.every(key => Object.hasOwn(object, key));
const activeTask = task => task.status === 'queued' || task.status === 'running';
const validProject = value => typeof value === 'string' && /^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$/.test(value);
// A missing scope selects legacy tasks only. Never make malformed scopes a wildcard.
function projectFilter(url) {
    const ids = url.searchParams?.getAll('projectId') ?? [];
    if (url.searchParams) {
        for (const key of url.searchParams.keys())
            demand(key === 'projectId' || !/^project/i.test(key), 400, 'Invalid projectId parameter');
    }
    if (!ids.length) return undefined;
    demand(ids.length === 1 && validProject(ids[0]), 400, 'Invalid projectId');
    return ids[0];
}

// The client may decide once on the currently displayed approval only.
export function matchesTaskApproval(task, body) {
    const approval = task.pendingApproval;
    if (!approval || !activeTask(task)) return false;
    if (task.projectId && (body.decision === 'allow-always' || !isText(body.approvalId, 256) || !body.approvalId))
        return false;
    return body.approvalId === undefined || body.approvalId === approval.id;
}

class HttpError extends Error {
    constructor(status, message) {
        super(message);
        this.status = status;
    }
}
function demand(condition, status, message) {
    if (!condition) throw new HttpError(status, message);
}

const starKind = 'first-star-v1';
const isStar = entry => entry?.star?.kind === starKind;
const validInk = ink => tuple(ink, 36) && ink.every(p => tuple(p, 2) &&
    p.every(n => Number.isInteger(n) && Math.abs(n) <= 10000)) &&
    ink.some(([x, y]) => x !== ink[0][0] || y !== ink[0][1]);

function starReceipt(role, id, ink) {
    return createHash('sha256').update(JSON.stringify([starKind, role, id, ink])).digest('hex');
}

// A receipt identifies a particular role and event. It never substitutes for HTTP authentication.
export function recallStar(entries, role, id, receipt) {
    if (typeof id !== 'string' || !/^[a-f0-9]{32}$/.test(id)) return null;
    const matches = entries.filter(e => e.id === id);
    const entry = matches[0];
    if (matches.length !== 1 || !isStar(entry) || entry.star.role !== role ||
        entry.star.receipt !== receipt || !validInk(entry.star.ink) ||
        starReceipt(role, id, entry.star.ink) !== receipt) return null;
    return entry.star.ink.map(point => [...point]);
}

function appendStar(data, role, ink) {
    demand(validInk(ink), 400, 'Expected 36 quantized points');
    // Reserve room for the default PetMemory budget of 30 ordinary rows.
    demand(data.entries.length < 100 && data.entries.filter(isStar).length < 70, 409, 'Memory full');
    const id = randomUUID().replaceAll('-', '');
    const receipt = starReceipt(role, id, ink);
    data.entries.push({ id, tier: 'durable', category: 'star', source: 'user',
        summary: '第一颗星 · ' + id.slice(0, 8), star: { kind: starKind, role, ink, receipt } });
    return { id, receipt };
}

// The native welcome screen owns its settings. Only consult its existing flags;
// never rewrite the user's preferences from a webview or import their contents.
function existingUser(root) {
    function readSmall(file) {
        const path = join(root, file);
        const stat = lstatSync(path);
        if (!stat.isFile() || stat.size > 65536) return null;
        return JSON.parse(readFileSync(path, 'utf8').replace(/^\uFEFF/, ''));
    }
    try {
        const state = 'ui_experience_state.json';
        const preferences = 'pet_preferences.json';
        if (existsSync(join(root, preferences))) {
            const prefs = readSmall(preferences);
            if (!Array.isArray(prefs?.entries) || prefs.entries.length ||
                (prefs.addressOverrides != null && (!Array.isArray(prefs.addressOverrides) ||
                    prefs.addressOverrides.length))) return true;
        }
        if (existsSync(join(root, state))) {
            const flags = readSmall(state);
            return !['legacyUserDetected', 'onboardingCompleted', 'onboardingSkipped']
                .every(key => flags?.[key] === false);
        }
        // Match the conservative fallback in UserExperienceState for upgrades.
        return readdirSync(root).some(file => file !== preferences && /\.json$/i.test(file) &&
            file !== 'MANIFEST.json');
    } catch {
        return true;
    }
}

function validMeetingName(name) {
    return typeof name === 'string' && name.length <= 40 &&
        !/[<>\p{Cc}\p{Cs}\p{Zl}\p{Zp}\u202a-\u202e\u2066-\u2069]/u.test(name);
}

// One reference, never a copy of the stroke. A similar later drawing cannot
// become the first meeting after a withdrawal.
function unlinkForgottenMeeting(data) {
    const meeting = data.firstMeeting;
    if (meeting?.eventId && !data.entries.some(row => isStar(row) && row.id === meeting.eventId))
        meeting.eventId = '';
}

// Legacy JsonUtility clients may omit the nested payload. A generic snapshot can
// update ordinary memory but cannot mint, replace, prune or replay a star.
function reconcileStars(current, incoming, forget) {
    const saved = new Map(current.filter(isStar).map(e => [e.id, e]));
    const seen = new Set();
    const result = [];
    for (const entry of incoming) {
        const existing = saved.get(entry.id);
        if (existing) {
            demand(!seen.has(entry.id), 409, 'Duplicate star event');
            seen.add(entry.id);
            if (!forget.has(entry.id)) result.push(existing);
        } else if (!isStar(entry)) {
            // JsonUtility can strip the nested payload yet replay the withdrawn title.
            // Keep pre-existing legacy rows, but only appendStar can add a new star event.
            if (entry.category === 'star') {
                const prior = current.find(row => row.id === entry.id);
                if (!prior) continue;
                demand(prior.category === 'star', 409, 'Reserved star category');
            }
            result.push(entry);
        }
    }
    // An omitted row could be automatic capacity trimming by an old client.
    // Only explicitly forgotten IDs may disappear; never delete a concurrently added star.
    for (const [id, entry] of saved)
        if (!seen.has(id) && !forget.has(id)) result.push(entry);
    demand(result.length <= 100, 409, 'Memory full');
    return result;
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

function send(res, status, value) {
    res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store',
        'X-Content-Type-Options': 'nosniff' });
    res.end(JSON.stringify({ success: status < 400, ...value }));
}

export function createAuthority({ dataRoot, repoRoot = null, templatesRoot = null, readBody, taskStore, cancelTask, now = Date.now, storageEnv = process.env }) {
    const instanceId = randomUUID();
    const resolvedTemplatesRoot = templatesRoot || (repoRoot ? join(repoRoot, 'characters', 'templates') : null);
    const registry = createCharacterPackRegistry({
        dataRoot,
        templatesRoot: resolvedTemplatesRoot,
        defaultCharacterId: storageEnv.FU_XUAN_CHARACTER_ID || 'fuxuan',
    });
    let store = openRoleStorage(dataRoot, registry.activeCharacterId, storageEnv);
    // One short-lived undo guard. The previous text never goes to a second store.
    let correction = null;
    // Revisions can repeat after deletion. A confirmation is valid only in this
    // process, for the current snapshot, until the next write or role change.
    let inkDraft = null;
    const undoWindowMs = 20000;
    const digest = text => createHash('sha256').update(text).digest('hex');
    let turns = store.history?.turns ? [...store.history.turns] : [];
    let previousTasks = store.history?.tasks ? [...store.history.tasks] : [];
    const listeners = new Set();
    const nativeApprovals = new Map();
    // A transient visual receipt only. Never create a TaskStore item or retain reminder text.
    let reminderGrant = null;
    const taskWorld = createTaskWorldProjector({ now });
    let control = { epoch: 0, priority: 4, reason: 'ready', origin: 'bridge' };
    let snapshot = null;
    let snapshotStamp = -Infinity;
    let active = null;
    let unityLeaseUntil = 0;
    let workerId = null;
    let grabUntil = 0;

    function meetingView(data) {
        const saved = data.firstMeeting;
        if (saved?.completed === true) return {
            offer: false, completed: true, name: saved.name, eventId: saved.eventId,
        };
        const offer = !Object.hasOwn(data, 'firstMeeting') && !registry.hasSwitchedRole &&
            !data.entries.length && !data.coreFacts?.length && !data.conversationSummary &&
            !turns.length && !previousTasks.length && !existingUser(dataRoot);
        return { offer, completed: false, name: '', eventId: '' };
    }

    const profile = () => ({
        schemaVersion: 1, instanceId, control,
        activeCharacterId: registry.activeCharacterId,
        characterEpoch: registry.characterEpoch,
    });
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
        return {
            ...profile(),
            projectDelegation: 1,
            activeCharacter: registry.getActiveCharacter(),
            unityReady: unityLeaseUntil > now(),
            activeId: active?.id ?? null,
            turns: turns.map(publicTurn),
        };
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
        if (reminderGrant?.entry === entry) {
            if (status === 'allowed') reminderGrant.allowedAt = now();
            else reminderGrant = null;
        }
    }

    function retire(status) {
        if (!active) return;
        const turn = active;
        active = null;
        turn.status = status;
        if (status === 'completed' && !turn.sensitive) {
            try { store.history?.complete(turn); }
            catch { console.error('[Phase 2] Could not persist completed turn'); }
        }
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
            if (task.projectId && (reason === 'user_message' || reason === 'stop')) continue;
            if (activeTask(task)) cancelTask(task.id);
        }
    }

    function checkMemoryOwner(body) {
        demand(isObject(body), 400, 'Invalid memory request');
        // Legacy clients can omit role identity only before the first role change.
        if (!registry.hasSwitchedRole && body.characterId == null && body.characterEpoch == null) return;
        demand(body.characterId === registry.activeCharacterId && body.characterEpoch === registry.characterEpoch,
            409, 'Stale character memory writeback');
    }

    function expire() {
        if (snapshot && snapshot.validUntil <= now()) snapshot = null;
        const lostWorker = unityLeaseUntil > 0 && unityLeaseUntil <= now();
        if (lostWorker) unityLeaseUntil = 0;
        if (active && (active.deadline <= now() || unityLeaseUntil <= now())) {
            retire('expired');
            for (const task of taskStore.values()) if (activeTask(task) && !task.projectId) cancelTask(task.id);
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
    const taskView = entry => ({ id: entry.id, projectId: entry.projectId, status: entry.status, text: entry.task,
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
            // An initial or expired observation cannot establish an uninterrupted
            // protected interval. Recheck after awaiting the request body.
            if (value.privacyProtected && !(snapshot?.value.privacyProtected && snapshot.validUntil > now()))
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
            const reportsSave = exact(body, ['grabActive', 'workerId', 'savedReminderApproval']) &&
                typeof body.savedReminderApproval === 'string' && /^[a-f0-9-]{36}$/.test(body.savedReminderApproval);
            demand((exact(body, ['grabActive', 'workerId']) || reportsSave) && typeof body.grabActive === 'boolean' &&
                typeof body.workerId === 'string' && /^[a-f0-9]{32}$/.test(body.workerId),
                400, 'Invalid runtime heartbeat');
            const wasOffline = unityLeaseUntil <= now();
            demand(wasOffline || workerId === body.workerId, 409, 'A DesktopPet worker already owns the lease');
            workerId = body.workerId;
            unityLeaseUntil = now() + 5000;
            if (body.grabActive && grabUntil <= now()) advance('grab', 'unity', 0);
            if (body.grabActive) grabUntil = now() + 2500;
            else grabUntil = 0;
            if (active?.status === 'queued') {
                active.status = 'running';
            }
            if (wasOffline || body.grabActive) publish();
            const approvals = active ? [...nativeApprovals.values()].filter(a => a.turnId === active.id) : [];
            // Approval alone never lights the seal. Require a fresh report from the same
            // worker after a successful synchronous write, and stop on the first withdrawal.
            let savedReminder = null;
            if (reminderGrant) {
                const grant = reminderGrant;
                const entry = grant.entry;
                const turn = turns.find(t => t.id === entry.turnId);
                const elapsed = grant.allowedAt == null ? null : now() - grant.allowedAt;
                if (wasOffline || grant.workerId !== workerId || grant.roleEpoch !== registry.characterEpoch ||
                    entry.epoch !== control.epoch || !turn || !['running', 'completed'].includes(turn.status) ||
                    entry.expiresAt <= now() || (elapsed != null && (elapsed < 0 || elapsed >= 4000)) ||
                    (grant.reported && body.savedReminderApproval !== entry.id)) {
                    reminderGrant = null;
                } else if (entry.status === 'allowed' && elapsed != null && reportsSave &&
                    body.savedReminderApproval === entry.id) {
                    grant.reported = true;
                    savedReminder = { approvalId: entry.id, alpha: Math.min(1, (4000 - elapsed) / 1000) };
                }
            }
            return send(res, 200, { ...profile(), turn: active ? publicTurn(active) : null, approvals,
                supportsSavedReminder: true,
                taskWorld: taskWorld.project({ taskStore, nativeApprovals, savedReminder }) });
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

        if (path === '/v1/tasks' && method === 'GET') {
            const projectId = projectFilter(url);
            const live = [...taskStore.values()].filter(t => t.projectId === projectId).slice(-20).map(taskView);
            const tasks = projectId ? live : previousTasks.concat(live);
            return send(res, 200, { tasks: tasks.slice(-20).reverse() });
        }

        if (path === '/v1/approvals' && method === 'GET') {
            const projectId = projectFilter(url);
            const local = projectId ? [] : [...nativeApprovals.values()].filter(entry => entry.status === 'pending');
            const gateway = [...taskStore.values()].filter(t => t.projectId === projectId && activeTask(t)).flatMap(task => {
                const pending = taskApproval(task);
                if (!pending) return [];
                return [{ id: pending.id, taskId: task.id, projectId, description: pending.command, status: 'pending',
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
            reminderGrant = entry.tool === 'set_reminder'
                ? { entry, workerId, roleEpoch: registry.characterEpoch, allowedAt: null, reported: false }
                : null;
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

        if (path === '/v1/characters' && method === 'GET') {
            return send(res, 200, registry.listCharacters());
        }
        if (path === '/v1/characters/select' && method === 'POST') {
            const body = await readJson(req, 1024);
            demand(isObject(body) && typeof body.packId === 'string' && body.packId.trim() &&
                ['unity', 'webview', 'bridge'].includes(body.origin || 'webview'),
                400, 'Expected { packId, origin }');
            demand(grabUntil <= now(), 409, 'P0 grab owns control');
            // Atomically cancel in-flight turn/approvals/tasks before switching role
            const targetPackId = body.packId.trim();
            const origin = body.origin || 'webview';
            const check = registry.listCharacters().characters.find(c => c.packId === targetPackId);
            demand(check && check.isValid, 404, `Character pack not found or invalid: ${targetPackId}`);
            // Keep the active writer, epoch and pending work intact if the target cannot open.
            if (targetPackId === registry.activeCharacterId) {
                return send(res, 200, { ok: true, ...profile(), characterId: targetPackId,
                    activeCharacter: registry.getActiveCharacter(), session: session(),
                    memoryRevision: store.memory.read().revision });
            }
            const next = openRoleStorage(dataRoot, targetPackId, storageEnv);
            let switched, mem;
            try {
                mem = next.memory.read();
                switched = registry.selectCharacter(targetPackId);
                demand(switched.ok, 400, (switched.errors || ['Switch failed']).join('; '));
            } catch (error) {
                next.close?.();
                throw error;
            }
            advance('character_switch', origin, 1);
            for (const task of taskStore.values()) {
                if (task.status === 'cancelled') recordTask(task);
            }
            taskStore.clear();
            nativeApprovals.clear();
            store.close?.();
            inkDraft = null;
            correction = null;
            store = next;
            turns = store.history?.turns ? [...store.history.turns] : [];
            previousTasks = store.history?.tasks ? [...store.history.tasks] : [];
            publish();
            return send(res, 200, {
                ...switched,
                characterId: registry.activeCharacterId,
                characterEpoch: registry.characterEpoch,
                control,
                session: session(),
                memoryRevision: mem.revision,
            });
        }
        if (path === '/v1/characters/import' && method === 'POST') {
            const body = await readJson(req, 256 * 1024);
            demand(isObject(body) && isObject(body.manifest), 400, 'Expected { manifest }');
            const packDir = typeof body.packDir === 'string' ? body.packDir : null;
            const strictAssets = Boolean(body.strictAssets);
            const simulateFailAfterBackup = Boolean(body.simulateFailAfterBackup);
            const imported = registry.importCharacterPack({
                manifest: body.manifest,
                packDir,
                strictAssets,
                simulateFailAfterBackup,
            });
            demand(imported.ok, 400, (imported.errors || ['Invalid manifest']).join('; '));
            return send(res, 201, { pack: imported.pack, ...registry.listCharacters() });
        }
        const avatarPackId = /^\/v1\/characters\/([a-z0-9][a-z0-9_-]{1,31})\/avatar$/.exec(path)?.[1];
        if (avatarPackId && method === 'GET') {
            const avatarPath = registry.getAvatarPath(avatarPackId);
            demand(Boolean(avatarPath), 404, 'Character avatar not available');
            const ext = extname(avatarPath).toLowerCase();
            const mime = ext === '.jpg' || ext === '.jpeg' ? 'image/jpeg'
                : ext === '.webp' ? 'image/webp'
                : ext === '.svg' ? 'image/svg+xml' : 'image/png';
            res.writeHead(200, { 'Content-Type': mime, 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' });
            res.end(readFileSync(avatarPath));
            return;
        }

        if (path === '/v1/memory' && method === 'GET') {
            const { data, revision } = store.memory.read();
            return send(res, 200, {
                characterId: registry.activeCharacterId,
                characterEpoch: registry.characterEpoch,
                revision,
                inkDraft: inkDraft ??= randomUUID(),
                firstMeeting: meetingView(data),
                entries: data.entries.filter(entry => entry.tier === 'durable'),
            });
        }
        if (path === '/v1/runtime/memory' && method === 'GET') {
            const { data, revision } = store.memory.read();
            return send(res, 200, {
                characterId: registry.activeCharacterId,
                characterEpoch: registry.characterEpoch,
                revision,
                data,
            });
        }
        const confirmInk = path === '/v1/memory' && method === 'POST';
        if (confirmInk || (path === '/v1/runtime/memory' && method === 'PUT')) {
            const body = await readJson(req, confirmInk ? 4096 : 128 * 1024);
            checkMemoryOwner(body);
            const { data, revision } = store.memory.read();
            demand(body.revision === revision, 409, 'Memory revision conflict');
            let next = body.data;
            let created;
            if (confirmInk && Object.hasOwn(body, 'firstMeeting')) {
                const fields = ['characterId', 'characterEpoch', 'revision', 'inkDraft', 'firstMeeting'];
                const withInk = Object.hasOwn(body, 'starInk');
                if (withInk) fields.push('starInk');
                demand(exact(body, fields) && body.characterId === registry.activeCharacterId &&
                    body.characterEpoch === registry.characterEpoch, 400, 'Explicit character identity required');
                demand(inkDraft && body.inkDraft === inkDraft, 409, 'Refresh before confirming welcome');
                const choice = body.firstMeeting;
                if (!withInk && exact(choice, ['forgetName']) && choice.forgetName === true) {
                    demand(data.firstMeeting?.completed && data.firstMeeting.name, 409, 'No name to forget');
                    data.firstMeeting.name = '';
                } else {
                    demand(exact(choice, ['name']) && validMeetingName(choice.name), 400, 'Invalid address');
                    demand(meetingView(data).offer, 409, 'Welcome is no longer available');
                    if (withInk) created = appendStar(data, registry.activeCharacterId, body.starInk);
                    data.firstMeeting = { completed: true, name: choice.name.trim(), eventId: created?.id ?? '' };
                }
                next = data;
            } else if (confirmInk || Object.hasOwn(body, 'starInk')) {
                const fields = ['characterId', 'characterEpoch', 'revision', 'starInk'];
                if (confirmInk) {
                    demand(inkDraft && body.inkDraft === inkDraft, 409, 'Refresh before confirming ink');
                    fields.push('inkDraft');
                }
                demand(exact(body, fields) &&
                    body.characterId === registry.activeCharacterId && body.characterEpoch === registry.characterEpoch,
                    400, 'Explicit character identity required');
                next = data;
                created = appendStar(next, registry.activeCharacterId, body.starInk);
            } else {
                demand(isObject(next) && Array.isArray(next.entries) && next.entries.length <= 100 &&
                    next.entries.every(isObject) && Array.isArray(next.coreFacts), 400, 'Invalid memory data');
                if (Object.hasOwn(body, 'forgetStars'))
                    demand(body.characterId === registry.activeCharacterId &&
                        body.characterEpoch === registry.characterEpoch &&
                        Array.isArray(body.forgetStars) && body.forgetStars.length <= 100 &&
                        body.forgetStars.every(id => typeof id === 'string' && /^[a-f0-9]{32}$/.test(id)),
                        400, 'Invalid forgotten events');
                next.entries = reconcileStars(data.entries, next.entries, new Set(body.forgetStars));
                // JsonUtility may omit unknown metadata. Stale ordinary snapshots
                // may neither create a welcome nor undo an explicit withdrawal.
                if (data.firstMeeting) next.firstMeeting = data.firstMeeting;
                else delete next.firstMeeting;
                unlinkForgottenMeeting(next);
            }
            const written = store.memory.write(next, revision);
            inkDraft = null;
            correction = null;
            return send(res, 200, {
                characterId: registry.activeCharacterId,
                characterEpoch: registry.characterEpoch,
                created,
                ...(confirmInk && body.firstMeeting ? { firstMeeting: meetingView(written.data) } : {}),
                ...(confirmInk ? { revision: written.revision } : written),
            });
        }

        const memoryId = /^\/v1\/memory\/([a-zA-Z0-9_-]{1,80})$/.exec(path)?.[1];
        if (memoryId && ['PATCH', 'DELETE'].includes(method)) {
            const body = await readJson(req, 2048);
            checkMemoryOwner(body);
            const { data, revision } = store.memory.read();
            demand(body.revision === revision, 409, 'Memory revision conflict');
            const index = data.entries.findIndex(entry => entry.id === memoryId && entry.tier === 'durable');
            demand(index >= 0, 404, 'Long-term memory not found');
            const entry = data.entries[index];
            const star = isStar(entry);
            const identified = body.characterId === registry.activeCharacterId &&
                body.characterEpoch === registry.characterEpoch;
            demand(data.entries.filter(row => row.id === memoryId).length === 1, 409, 'Ambiguous memory ID');
            if ((star && method === 'DELETE') || Object.hasOwn(body, 'receipt'))
                demand(identified && recallStar(data.entries, registry.activeCharacterId, memoryId, body.receipt),
                    409, 'Star receipt mismatch');
            let previous = null;
            if (method === 'DELETE') data.entries.splice(index, 1);
            else {
                const allowedKeys = ['revision', 'summary'];
                if (Object.hasOwn(body, 'characterId')) allowedKeys.push('characterId');
                if (Object.hasOwn(body, 'characterEpoch')) allowedKeys.push('characterEpoch');
                if (star && Object.hasOwn(body, 'receipt')) allowedKeys.push('receipt');
                if (body.undoCorrection === true) allowedKeys.push('undoCorrection');
                demand(exact(body, allowedKeys) && isText(body.summary, 180) && body.summary.trim(),
                    400, 'Invalid memory summary');
                if (body.undoCorrection === true) {
                    demand(!star && identified && correction && correction.id === memoryId &&
                        correction.revision === revision && correction.expires > now() &&
                        correction.characterId === body.characterId && correction.epoch === body.characterEpoch &&
                        correction.digest === digest(body.summary), 409, 'Correction undo unavailable');
                    entry.summary = body.summary;
                    if (correction.source === undefined) delete entry.source;
                    else entry.source = correction.source;
                } else {
                    const summary = body.summary.trim();
                    if (!star && entry.summary !== summary) {
                        if (identified && isText(entry.summary, 180) && entry.summary.trim())
                            previous = { id: memoryId, digest: digest(entry.summary), source: entry.source,
                                characterId: body.characterId, epoch: body.characterEpoch };
                        entry.source = 'user_correction';
                    }
                    entry.summary = summary;
                }
            }
            unlinkForgottenMeeting(data);
            const written = store.memory.write(data, revision);
            inkDraft = null;
            correction = previous && { ...previous, revision: written.revision, expires: now() + undoWindowMs };
            return send(res, 200, {
                characterId: registry.activeCharacterId,
                characterEpoch: registry.characterEpoch,
                revision: written.revision,
                ...(correction ? { undoWindowMs } : {}),
            });
        }

        return send(res, 404, { error: 'Unknown v1 route. Use /v1/world-state, /v1/control, /v1/session, /v1/runtime, /v1/events, /v1/tasks, /v1/memory, /v1/approvals or /v1/characters.' });
    }

    function recordTask(entry) {
        // The legacy history schema has no project column. Keep project jobs live-only.
        if (entry.projectId) return;
        try { store.history?.task(entry); }
        catch { console.error('[Phase 2] Could not persist task status'); }
    }

    // The authenticated client supplies this envelope only for a direct user delegation.
    // The task text, model output and desktop observations never select the lifetime.
    const taskEpoch = () => grabUntil <= now() ? control.epoch : null;
    // IDs belong to one Bridge instance and control epoch. Invalidate old
    // epochs before admitting anything, including retries while connecting.
    const submitted = new Set();
    let submittedEpoch;
    async function submitTask(epoch, body, connect, enqueue) {
        demand(epoch !== null && epoch === taskEpoch(), 409, 'Stale task request');
        demand(!Object.hasOwn(body, 'projectId'), 400, 'Use delegation for project tasks');
        let projectId;
        if (Object.hasOwn(body, 'delegation')) {
            const scope = body.delegation;
            demand(exact(scope, ['projectId', 'origin', 'epoch', 'instanceId', 'requestId']) && validProject(scope.projectId) &&
                scope.origin === 'webview', 400, 'Invalid delegation');
            demand(scope.epoch === epoch && scope.instanceId === instanceId, 409, 'Stale delegation');
            demand(typeof scope.requestId === 'string' &&
                /^[a-f0-9]{8}-[a-f0-9]{4}-4[a-f0-9]{3}-[89ab][a-f0-9]{3}-[a-f0-9]{12}$/.test(scope.requestId),
                400, 'Invalid delegation request ID');
            if (submittedEpoch !== epoch) {
                submittedEpoch = epoch;
                submitted.clear();
            }
            demand(!submitted.has(scope.requestId), 409, 'Duplicate delegation');
            demand(submitted.size < 4096, 429, 'Too many delegations in one turn');
            submitted.add(scope.requestId);
            projectId = scope.projectId;
        }
        await connect();
        demand(epoch === taskEpoch(), 409, 'Stale task request');
        return enqueue(projectId);
    }

    // Sweep leases even when both HTTP clients disappear. The timer does not keep the server alive.
    const timer = setInterval(() => {
        try { expire(); } catch { console.error('[Phase 2] Could not record an expired approval'); }
    }, 1000);
    timer.unref();

    return {
        close() { clearInterval(timer); store?.close?.(); },
        recordTask,
        taskEpoch,
        submitTask,
        taskFor(id, url) {
            const task = taskStore.get(id);
            try { return task && task.projectId === projectFilter(url) ? task : null; }
            catch { return null; }
        },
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
