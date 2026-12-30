import { createRequire } from 'node:module';
import { existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

// Read-only ambient projection of task/approval state for the 3D palm seal.
// Connects reading/starmaking/task-lamp.cjs (previously an orphan module) to
// the Unity heartbeat. Deliberately emits ONLY visual scalars and opaque IDs:
// commands, task text, descriptions and error messages never cross this boundary.

const require = createRequire(import.meta.url);
const lampCandidates = [
    new URL('./reading/starmaking/task-lamp.cjs', import.meta.url),
    new URL('./task-lamp.cjs', import.meta.url),
];
const lampUrl = lampCandidates.find(url => existsSync(url));
if (!lampUrl) throw new Error('task-lamp.cjs not found next to task-world-projection.mjs');
const { projectTaskLamp } = require(fileURLToPath(lampUrl));

const TTL_MS = Object.freeze({ failed: 45_000, done: 12_000, cancelled: 5_000, unknown: 4_000 });
const FADE_MS = Object.freeze({ failed: 15_000, done: 5_000, cancelled: 2_500, unknown: 2_000 });
const RANK = Object.freeze({ 'awaiting-approval': 100, running: 60, queued: 50, failed: 30, done: 20, cancelled: 10, unknown: 5 });
const safeId = value => typeof value === 'string' && /^[A-Za-z0-9_-]{1,80}$/.test(value) ? value : null;
const clamp01 = value => Math.max(0, Math.min(1, value));
const valuesOf = value => value == null ? [] : typeof value[Symbol.iterator] === 'function' ? [...value.values ? value.values() : value] : Object.values(value);

function visualShape(state, signal = {}) {
    const lamp = signal.lamp || {};
    switch (state) {
        case 'awaiting-approval':
            return { tone: 'amber', level: 0.75, pulse: true, alpha: 1, residue: false, awaitingApproval: true, failed: false, success: false };
        case 'running':
            return { tone: 'starlight', level: 0.55, pulse: false, alpha: 1, residue: false, awaitingApproval: false, failed: false, success: false };
        case 'queued':
            return { tone: 'warm', level: 0.22, pulse: false, alpha: 0.85, residue: false, awaitingApproval: false, failed: false, success: false };
        case 'failed':
            return { tone: 'ember-red', level: 0.22, pulse: false, alpha: 1, residue: true, awaitingApproval: false, failed: true, success: false };
        case 'done':
            return { tone: 'gold', level: 1, pulse: false, alpha: 1, residue: true, awaitingApproval: false, failed: false, success: true };
        case 'cancelled':
            return { tone: 'silver', level: 0.12, pulse: false, alpha: 0.6, residue: true, awaitingApproval: false, failed: false, success: false };
        default:
            return { tone: 'unknown', level: 0.08, pulse: false, alpha: 0.35, residue: true, awaitingApproval: false, failed: false, success: false };
    }
}

export function createTaskWorldProjector({ now = Date.now } = {}) {
    // Terminal timestamps live here so a brief heartbeat never drops the afterglow.
    const terminals = new Map();

    function project({ taskStore = null, nativeApprovals = null, savedReminder = null } = {}) {
        const nowMs = now();
        // Retain terminal origin timestamps well beyond any residue TTL so an
        // expired afterglow cannot restart merely because the Map entry still exists.
        for (const [key, record] of terminals) {
            if (nowMs - record.since > 30 * 60_000) terminals.delete(key);
        }

        // 1) Native tool approvals raised by her own chat turn take precedence:
        //    the person is already in conversation with her, so the seal answers there.
        const nativePending = valuesOf(nativeApprovals)
            .filter(entry => entry && entry.status === 'pending' && (entry.expiresAt == null || entry.expiresAt > nowMs))
            .sort((a, b) => (a.expiresAt || Infinity) - (b.expiresAt || Infinity));
        if (nativePending.length > 0) {
            const entry = nativePending[0];
            return {
                state: 'awaiting-approval', taskId: safeId(entry.turnId), approvalId: safeId(entry.id),
                origin: 'native', ...visualShape('awaiting-approval'), stale: false,
            };
        }

        // 2) Background multi-agent tasks via task-lamp.cjs status semantics.
        let best = null;
        for (const entry of valuesOf(taskStore)) {
            if (!entry || typeof entry.id !== 'string' || !entry.id) continue;
            const taskId = safeId(entry.id);
            const pending = entry.pendingApproval &&
                (entry.pendingApproval.expiresAtMs === 0 || entry.pendingApproval.expiresAtMs > nowMs)
                ? entry.pendingApproval : null;
            const signal = projectTaskLamp({
                taskId: entry.id,
                status: entry.status,
                pendingApproval: pending,
                error: entry.error || null,
                fatal: entry.fatal === true,
                confirmed: entry.confirmed !== false && entry.unconfirmed !== true,
                updatedAt: entry.lastActivityAt || entry.createdAt || nowMs,
            }, { now: nowMs });
            const mapped = signal.state === 'missing' ? 'unknown' : signal.state;
            const rank = RANK[mapped] ?? RANK.unknown;
            const activity = Number(entry.lastActivityAt || entry.createdAt || 0);
            const key = 'task:' + entry.id;

            if (mapped === 'awaiting-approval' || mapped === 'running' || mapped === 'queued') {
                terminals.delete(key);
                const candidate = { rank, activity, state: mapped, taskId, approvalId: safeId(pending?.id), origin: 'task', shape: visualShape(mapped, signal) };
                if (!best || candidate.rank > best.rank || (candidate.rank === best.rank && candidate.activity > best.activity)) best = candidate;
                continue;
            }

            const ttl = TTL_MS[mapped] ?? TTL_MS.unknown;
            const fade = FADE_MS[mapped] ?? FADE_MS.unknown;
            let record = terminals.get(key);
            if (!record || record.state !== mapped) {
                record = { state: mapped, since: nowMs };
                terminals.set(key, record);
            }
            const elapsed = nowMs - record.since;
            if (elapsed > ttl) continue;
            const alpha = elapsed <= ttl - fade ? 1 : clamp01((ttl - elapsed) / fade);
            const shape = visualShape(mapped, signal);
            const candidate = { rank, activity: record.since, state: mapped, taskId, approvalId: null, origin: 'task',
                shape: { ...shape, alpha: clamp01(shape.alpha * alpha) } };
            if (!best || candidate.rank > best.rank || (candidate.rank === best.rank && candidate.activity > best.activity)) best = candidate;
        }

        // A saved reminder is not a completed task. It never displaces task or approval signals.
        if (!best && savedReminder && safeId(savedReminder.approvalId) && Number.isFinite(savedReminder.alpha)) {
            return { state: 'recorded', origin: 'native', taskId: null, approvalId: savedReminder.approvalId,
                tone: 'gold', level: 0.75, pulse: false, alpha: clamp01(savedReminder.alpha), residue: true,
                awaitingApproval: false, failed: false, success: true, stale: false };
        }
        if (!best) {
            return { state: 'idle', taskId: null, approvalId: null, origin: null,
                tone: 'off', level: 0, pulse: false, alpha: 0, residue: false,
                awaitingApproval: false, failed: false, success: false, stale: false };
        }
        return {
            state: best.state, taskId: best.taskId, approvalId: best.approvalId, origin: best.origin,
            ...best.shape, stale: false,
        };
    }

    return Object.freeze({ project });
}

export const __taskWorldInternals = Object.freeze({ RANK, TTL_MS });
