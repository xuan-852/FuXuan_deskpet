'use strict';

const assert = require('node:assert/strict');
const path = require('node:path');
const { pathToFileURL } = require('node:url');

(async () => {
    const modulePath = path.resolve(__dirname, '../../code/desktop_unity/task-world-projection.mjs');
    const { createTaskWorldProjector } = await import(pathToFileURL(modulePath).href);
    const keys = ['state', 'taskId', 'approvalId', 'origin', 'tone', 'level', 'pulse', 'alpha',
        'residue', 'awaitingApproval', 'failed', 'success', 'stale'].sort();

    // 1. Idle emits zero-alpha neutral visual state and only whitelisted scalar fields.
    {
        const projector = createTaskWorldProjector({ now: () => 1000 });
        const out = projector.project({ taskStore: new Map(), nativeApprovals: new Map() });
        assert.equal(out.state, 'idle');
        assert.equal(out.alpha, 0);
        assert.deepEqual(Object.keys(out).sort(), keys);
    }

    // 2. task-lamp.cjs is genuinely consulted: queued vs running map to distinct levels.
    {
        let t = 10_000;
        const projector = createTaskWorldProjector({ now: () => t });
        const store = new Map([['t1', { id: 't1', status: 'queued', createdAt: 9000 }]]);
        const q = projector.project({ taskStore: store });
        assert.equal(q.state, 'queued');
        store.get('t1').status = 'running';
        const r = projector.project({ taskStore: store });
        assert.equal(r.state, 'running');
        assert.ok(r.level > q.level, 'running lamp level must exceed queued level');
        assert.equal(r.residue, false);
    }

    // 3. Task approval becomes an amber pulsing seal without leaking command or prompt text.
    {
        let t = 20_000;
        const projector = createTaskWorldProjector({ now: () => t });
        const secret = 'powershell -enc SECRET_TOKEN_9911';
        const store = new Map([['t2', { id: 't2', status: 'running', task: '机密任务正文绝不外泄',
            pendingApproval: { id: 'appr-1', command: secret, expiresAtMs: t + 60_000 } }]]);
        const out = projector.project({ taskStore: store });
        assert.equal(out.state, 'awaiting-approval');
        assert.equal(out.awaitingApproval, true);
        assert.equal(out.pulse, true);
        assert.equal(out.approvalId, 'appr-1');
        const serialized = JSON.stringify(out);
        assert.ok(!serialized.includes('SECRET_TOKEN_9911'));
        assert.ok(!serialized.includes('机密任务'));
        assert.ok(!Object.hasOwn(out, 'command'));
        // Expired task approval must not stay in awaiting-approval.
        t += 61_000;
        store.get('t2').pendingApproval.expiresAtMs = t - 1;
        assert.equal(projector.project({ taskStore: store }).state, 'running');
    }

    // 4. Native Unity tool approval overrides background tasks and clears on decision/expiry.
    {
        let t = 30_000;
        const projector = createTaskWorldProjector({ now: () => t });
        const store = new Map([['t3', { id: 't3', status: 'running', createdAt: 1 }]]);
        const native = new Map([['n1', { id: 'n1', turnId: 'turn-9', tool: 'file_delete',
            description: '删除 C:\\secret\\file.txt', status: 'pending', expiresAt: t + 10_000 }]]);
        const out = projector.project({ taskStore: store, nativeApprovals: native });
        assert.equal(out.state, 'awaiting-approval');
        assert.equal(out.origin, 'native');
        assert.equal(out.approvalId, 'n1');
        assert.ok(!JSON.stringify(out).includes('secret'));
        native.get('n1').status = 'allowed';
        assert.equal(projector.project({ taskStore: store, nativeApprovals: native }).state, 'running');
    }

    // 5. Failure residue is honest ember-red (never gold) and fades to idle after 45s.
    {
        let t = 100_000;
        const projector = createTaskWorldProjector({ now: () => t });
        const store = new Map([['f1', { id: 'f1', status: 'error', error: 'ECONNRESET secret stack', fatal: true }]]);
        const initial = projector.project({ taskStore: store });
        assert.equal(initial.state, 'failed');
        assert.equal(initial.failed, true);
        assert.equal(initial.success, false);
        assert.notEqual(initial.tone, 'gold');
        assert.equal(initial.alpha, 1);
        assert.ok(!JSON.stringify(initial).includes('ECONNRESET'));
        t += 40_000;
        const fading = projector.project({ taskStore: store });
        assert.equal(fading.state, 'failed');
        assert.ok(fading.alpha > 0 && fading.alpha < 1, `expected partial fade alpha, got ${fading.alpha}`);
        t += 6_000;
        assert.equal(projector.project({ taskStore: store }).state, 'idle');
    }

    // 6. Done and cancelled residues have bounded lifetimes and failed outranks done.
    {
        let t = 200_000;
        const projector = createTaskWorldProjector({ now: () => t });
        const store = new Map([
            ['d1', { id: 'd1', status: 'done', result: 'ok', createdAt: 1 }],
            ['f2', { id: 'f2', status: 'failed', error: 'boom', createdAt: 2 }],
        ]);
        assert.equal(projector.project({ taskStore: store }).state, 'failed');
        store.delete('f2');
        assert.equal(projector.project({ taskStore: store }).state, 'done');
        t += 9_000;
        const late = projector.project({ taskStore: store });
        assert.equal(late.state, 'done');
        assert.equal(late.success, true);
        assert.ok(late.alpha < 1);
        t += 4_000;
        assert.equal(projector.project({ taskStore: store }).state, 'idle');
        store.set('c1', { id: 'c1', status: 'cancelled', createdAt: 3 });
        assert.equal(projector.project({ taskStore: store }).state, 'cancelled');
        t += 5_500;
        assert.equal(projector.project({ taskStore: store }).state, 'idle');
    }

    // 7. Unconfirmed done in task-lamp semantics does not masquerade as a golden success.
    {
        const projector = createTaskWorldProjector({ now: () => 5000 });
        const store = new Map([['u1', { id: 'u1', status: 'done', confirmed: false, createdAt: 1 }]]);
        const out = projector.project({ taskStore: store });
        assert.notEqual(out.state, 'done');
        assert.equal(out.success, false);
    }

    console.log('[OK] task-world-projection: 7 test groups passed (task-lamp bridge, native priority, privacy, residue).');
})().catch(err => { console.error(err); process.exit(1); });
