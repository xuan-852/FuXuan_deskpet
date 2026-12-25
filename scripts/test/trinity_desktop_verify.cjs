'use strict';

// Isolated end-to-end verification of the two Trinity vertical slices in an actual
// Windows FX_DAILY Player:
//   1) Palm star-seal driven by REAL POST /task -> mock Gateway approval stream ->
//      taskStore.pendingApproval -> task-lamp.cjs -> /v1/runtime taskWorld heartbeat.
//      Verifies awaiting-approval seal, approve->done gold bloom, deny->cancelled wisp,
//      and terminal afterglow decay back to idle. Also opens F2 WebView2 once alongside.
//   2) Dusk retreat -> inner world -> serendipitous catch distance director via the real
//      idle-threshold branch (OS idle override input) and explicit inbox triggers.
// Evidence scope: synthetic tasks, script/inbox triggers. NOT native mouse/keyboard,
// NOT human blind review, NOT 3-day cohabitation. Never touches PM2 or user data.

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const { once } = require('node:events');
const { spawn } = require('node:child_process');
const { randomUUID } = require('node:crypto');

const root = path.resolve(__dirname, '../..');
const player = process.argv[2] && path.resolve(process.argv[2]);
const out = process.argv[3] && path.resolve(process.argv[3]);
if (!player || !out) throw new Error('Usage: node scripts/test/trinity_desktop_verify.cjs <DesktopPet.exe> <scratch out dir>');
if (!/^E:\\FuXuanLab\\scratch\\/i.test(out)) throw new Error('Out dir must live under E:\\FuXuanLab\\scratch\\');
if (!fs.existsSync(player)) throw new Error('Player not found: ' + player);

const pause = ms => new Promise(resolve => setTimeout(resolve, ms));

async function listen(server) {
    server.listen(0, '127.0.0.1');
    await once(server, 'listening');
    return server.address().port;
}

async function freePort() {
    const server = http.createServer();
    const port = await listen(server);
    await new Promise(resolve => server.close(resolve));
    return port;
}

async function until(fn, name, ms = 30000, interval = 120) {
    const deadline = Date.now() + ms;
    let lastError = null;
    while (Date.now() < deadline) {
        try {
            const value = await fn();
            if (value) return value;
        } catch (err) {
            if (err instanceof assert.AssertionError) throw err;
            lastError = err;
        }
        await pause(interval);
    }
    throw new Error('Timed out: ' + name + (lastError ? ' (' + lastError.message + ')' : ''));
}

function createGateway(dir) {
    fs.mkdirSync(path.join(dir, 'dist'), { recursive: true });
    fs.writeFileSync(path.join(dir, 'package.json'), '{"type":"module"}');
    const source = `
export const GatewayChatClient = {
    async connect() {
        const approvalSessions = new Map();
        const socket = {
            start() {},
            stop() {},
            async waitForReady() {},
            async subscribeSessionEvents() {},
            async resolvePluginApproval(id, decision) {
                const sk = approvalSessions.get(id);
                if (sk && String(decision).startsWith('allow')) {
                    setTimeout(() => {
                        if (socket.onEvent) socket.onEvent({ event: 'chat', payload: {
                            sessionKey: sk, stopReason: 'stop',
                            message: { content: '星印已落，交办之事已办结。' } } });
                    }, 350);
                }
                return { ok: true, decision };
            },
        };
        socket.client = {
            async request(method, body) {
                if (method === 'chat.send') {
                    const approvalId = 'synthetic-approval-' + String(body.idempotencyKey).slice(0, 8);
                    approvalSessions.set(approvalId, body.sessionKey);
                    setTimeout(() => {
                        if (socket.onEvent) socket.onEvent({ event: 'agent', payload: {
                            stream: 'tool', sessionKey: body.sessionKey,
                            data: { phase: 'start', name: 'synthetic_progress', toolCallId: 'c1' } } });
                    }, 15);
                    setTimeout(() => {
                        if (socket.onEvent) socket.onEvent({ event: 'agent', payload: {
                            stream: 'approval', sessionKey: body.sessionKey,
                            data: { phase: 'requested', approvalId, command: 'echo SECRET_CMD_MARKER_7788',
                                title: '隔离验收星印', approvalSlug: 'star-seal-test' } } });
                    }, 25);
                    return { runId: body.idempotencyKey };
                }
                return { ok: true };
            },
        };
        return socket;
    },
};
`;
    fs.writeFileSync(path.join(dir, 'dist/gateway-chat-smoke.js'), source);
}

async function main() {
    fs.mkdirSync(out, { recursive: true });
    const created = new Date().toISOString();
    fs.writeFileSync(path.join(out, 'MANIFEST.json'), JSON.stringify({
        owner: 'kimi-trinity-slice', task: 'trinity-seal-continuum-isolated-player-verify',
        created, expires: new Date(Date.parse(created) + 7 * 86400_000).toISOString(),
    }, null, 2));

    const stage = path.join(out, 'stage');
    const bridgeDir = path.join(stage, 'bridge');
    const data = path.join(out, 'isolated-data');
    const gateway = path.join(stage, 'gateway');
    const bridgeToken = randomUUID();
    fs.mkdirSync(bridgeDir, { recursive: true });
    fs.mkdirSync(data, { recursive: true });
    fs.writeFileSync(path.join(data, '.test_mode'), '');
    fs.writeFileSync(path.join(bridgeDir, 'package.json'), '{"type":"module"}');
    for (const name of ['openclaw_bridge.js', 'phase2-authority.mjs', 'bridge-storage.mjs',
        'character-pack-registry.mjs', 'task-world-projection.mjs'])
        fs.copyFileSync(path.join(root, 'code/desktop_unity', name), path.join(bridgeDir, name));
    // Flat copy exercises the portable-bundle fallback path in task-world-projection.mjs.
    fs.copyFileSync(path.join(root, 'code/desktop_unity/reading/starmaking/task-lamp.cjs'), path.join(bridgeDir, 'task-lamp.cjs'));
    fs.mkdirSync(path.join(stage, 'frontend'), { recursive: true });
    for (const name of ['index.html', 'app.js', 'ambient.js', 'styles', 'assets'])
        if (fs.existsSync(path.join(root, 'frontend', name)))
            fs.cpSync(path.join(root, 'frontend', name), path.join(stage, 'frontend', name), { recursive: true });
    createGateway(gateway);

    const bridgePort = await freePort();
    const bridgeUrl = 'http://127.0.0.1:' + bridgePort;
    const model = http.createServer((req, res) => {
        if (req.method === 'GET') {
            res.setHeader('Content-Type', 'application/json');
            res.end(JSON.stringify({ data: [{ id: 'synthetic-local' }] }));
        } else {
            req.resume();
            res.setHeader('Content-Type', 'application/json');
            res.end(JSON.stringify({ choices: [{ message: { content: '合成本地模型响应' } }] }));
        }
    });
    const modelPort = await listen(model);

    const env = { ...process.env, BRIDGE_TOKEN: bridgeToken, FU_XUAN_DATA: data,
        FU_XUAN_STORAGE: 'json', FU_XUAN_HISTORY: '0', FU_XUAN_PROFILE_ID: 'isolated',
        FU_XUAN_CHARACTER_ID: 'fuxuan', FU_XUAN_PHASE2_TEST_URL: bridgeUrl,
        FU_XUAN_NO_CLOUD: '1', FU_XUAN_VISUAL_CAPTURE: '0', FU_XUAN_BENCHMARK: '0',
        FU_XUAN_LOCAL_MODEL: 'synthetic-local', FU_XUAN_LOCAL_CHAT_MODEL: 'synthetic-local',
        FU_XUAN_CONTINUUM_IDLE_SEC: '45', FU_XUAN_CONTINUUM_RETURN_SEC: '0.95' };
    delete env.OPENCLAW_GATEWAY_TOKEN;
    delete env.WEBVIEW2_USER_DATA_FOLDER;
    delete env.WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS;

    fs.writeFileSync(path.join(data, 'pet_config.json'), JSON.stringify({
        motionAgentEnabled: false, activityCategoryTrackingEnabled: false, weatherUpdateInterval: 0,
        localApiUrl: 'http://127.0.0.1:' + modelPort + '/v1', localModel: 'synthetic-local',
        chatLocalModel: 'synthetic-local',
    }));

    const children = [];
    function spawnLogged(program, args, childEnv, name) {
        const fd = fs.openSync(path.join(out, name + '.log'), 'w');
        const child = spawn(program, args, { env: childEnv, cwd: path.dirname(program), stdio: ['ignore', fd, fd] });
        fs.closeSync(fd);
        children.push(child);
        return child;
    }
    async function stop(child) {
        if (!child || child.exitCode !== null || child.signalCode !== null) return;
        const exited = once(child, 'exit');
        child.kill();
        await Promise.race([exited, pause(4000)]);
    }
    async function call(method, route, body) {
        const response = await fetch(bridgeUrl + route, {
            method, headers: { 'x-bridge-token': bridgeToken, 'Content-Type': 'application/json' },
            body: body === undefined ? undefined : JSON.stringify(body),
        });
        const json = await response.json().catch(() => ({}));
        return { status: response.status, json };
    }

    const unityLogPath = path.join(out, 'unity.log');
    const readUnity = () => fs.existsSync(unityLogPath) ? fs.readFileSync(unityLogPath, 'utf8') : '';
    const readBridge = () => fs.existsSync(path.join(out, 'bridge.log')) ? fs.readFileSync(path.join(out, 'bridge.log'), 'utf8') : '';
    const inbox = path.join(data, 'inbox.txt');

    async function sendInbox(command) {
        await until(() => !fs.existsSync(inbox) || fs.readFileSync(inbox, 'utf8').trim() === '', 'inbox drained before ' + command, 8000);
        fs.writeFileSync(inbox, command);
        await until(() => !fs.existsSync(inbox) || fs.readFileSync(inbox, 'utf8').trim() === '', 'inbox consumed ' + command, 8000);
        await pause(150);
    }

    async function capture(name) {
        const file = path.join(data, 'action_captures', name + '.png');
        if (fs.existsSync(file)) fs.unlinkSync(file);
        const beforeLen = readUnity().length;
        await sendInbox('@@trinity:shot:' + name);
        await until(() => fs.existsSync(file) && fs.statSync(file).size > 5000, 'capture file ' + name, 15000);
        await until(() => readUnity().slice(beforeLen).includes('capture saved:'), 'capture log ' + name, 5000);
        return { name, path: file, bytes: fs.statSync(file).size };
    }

    async function lastTaskStatusLog(marker) {
        const re = new RegExp('\\[TaskWorld\\] (?:palm state=' + marker + ' |status state=' + marker + ' )');
        return re.test(readUnity());
    }

    async function waitStatus(label, predicate, ms = 15000) {
        const deadline = Date.now() + ms;
        while (Date.now() < deadline) {
            await sendInbox('@@trinity:status');
            const text = readUnity();
            const sliceLine = (marker) => {
                const idx = text.lastIndexOf(marker);
                if (idx < 0) return '';
                const end = text.indexOf('\n', idx);
                return text.slice(idx, end < 0 ? text.length : end);
            };
            const cLine = sliceLine('[Continuum] status ');
            const tLine = sliceLine('[TaskWorld] status ');
            if (predicate(cLine, tLine)) return { cLine, tLine };
            await pause(250);
        }
        throw new Error('Timed out waiting status: ' + label);
    }

    const results = { evidenceScope: 'isolated FX_DAILY Player; synthetic Gateway tasks; script/inbox triggers (not native input, not blind review)',
        captures: [], returnDurationsSec: [] };

    try {
        const bridgeBoot = path.join(bridgeDir, 'trinity-boot.mjs');
        fs.writeFileSync(bridgeBoot, [
            'import { Server } from "node:http";',
            'const emit = Server.prototype.emit;',
            'Server.prototype.emit = function(event, ...args) {',
            '  if (event === "request" && args[0].url === "/v1/events") {',
            '    const write = args[1].writeHead;',
            '    args[1].writeHead = function(status, ...values) {',
            '      process.stdout.write("sse-response " + status + "\\n");',
            '      return write.call(this, status, ...values);',
            '    };',
            '  }',
            '  return emit.call(this, event, ...args);',
            '};',
            'await import("./openclaw_bridge.js");',
        ].join('\n'));
        spawnLogged(process.execPath, [bridgeBoot], {
            ...env, BRIDGE_PORT: String(bridgePort), GATEWAY_TOKEN: randomUUID(), OPENCLAW_NODE_MODULES: gateway,
        }, 'bridge');
        await until(async () => (await fetch(bridgeUrl + '/health')).ok, 'isolated Bridge health');

        const playerProc = spawnLogged(player, ['--ollama', '--no-cloud', '-logFile', unityLogPath], env, 'player-stdout');
        await until(async () => (await call('GET', '/v1/session')).json.unityReady, 'Unity phase2 heartbeat lease', 90000);
        await until(() => readUnity().includes('MotionBricks pose committed'), 'MotionBricks committed pose', 90000);
        console.log('[PASS] isolated Player online with MotionBricks and Bridge heartbeat');

        // Real OS idle may already be high (nobody touching mouse at midnight); pin idle=0
        // so presence drives her back to Companion before testing the threshold branch.
        await sendInbox('@@trinity:idle:0');
        await waitStatus('initial Continuum Companion', c => c.includes('state=Companion'), 15000);

        // ── Slice 1: awaiting-approval seal from real POST /task + Gateway approval event ──
        const t1 = await call('POST', '/task', { task: '隔离验收：请落星印后整理星图（合成任务）' });
        assert.equal(t1.json.success, true);
        const task1Id = t1.json.task_id;
        await until(async () => {
            const detail = (await call('GET', '/task/' + task1Id)).json;
            return detail.pendingApproval ? detail.pendingApproval : null;
        }, 'task1 pendingApproval in Bridge taskStore');
        await until(() => /\[TaskWorld\] palm state=awaiting-approval /.test(readUnity()), 'Unity palm enters awaiting-approval seal');
        await waitStatus('palm seal alpha >= 0.9', (_, t) => {
            const m = /\[TaskWorld\] status state=awaiting-approval visual=awaiting-approval smoothAlpha=([\d.]+)/.exec(t);
            return m && Number(m[1]) >= 0.9;
        }, 10000);

        // F2 WebView2 frontend opens alongside the lit palm seal (frontend must never vanish).
        const webviewHost = path.join(path.dirname(player), 'Chat', 'FuXuan.WebView.exe');
        if (fs.existsSync(webviewHost)) {
            await sendInbox('@@view:webchat');
            await until(() => readUnity().includes('[WebChat] host window visible'), 'F2 WebView2 visible with seal active');
            await until(() => readBridge().includes('sse-response 200'), 'F2 WebView2 authenticated SSE');
            console.log('[PASS] F2 WebView2 frontend opened with authenticated SSE while palm seal active');
            await sendInbox('@@view:webchat'); // minimize
            await until(() => readUnity().includes('[WebChat] minimized'), 'F2 WebView2 minimized');
        } else {
            throw new Error('Bundled Chat/FuXuan.WebView.exe missing beside Player');
        }

        await pause(600);
        results.captures.push(await capture('trinity_01_awaiting_seal'));
        assert.ok(!readUnity().includes('SECRET_CMD_MARKER_7788'), 'command text must never reach Unity visual channel/logs');
        console.log('[PASS] palm awaiting-approval seal lit; secret command absent from Unity logs');

        // Approve -> task done -> golden bloom -> natural afterglow decay to idle.
        const approve = await call('POST', '/task/' + task1Id + '/approve', { decision: 'allow-once' });
        assert.equal(approve.json.success, true);
        await until(async () => (await call('GET', '/task/' + task1Id)).json.status === 'done', 'task1 done after approval');
        await until(() => /\[TaskWorld\] palm state=done /.test(readUnity()), 'Unity palm enters done gold bloom');
        await pause(700);
        results.captures.push(await capture('trinity_02_done_gold'));
        await until(() => /\[TaskWorld\] palm state=idle /.test(readUnity()), 'done afterglow decays back to idle', 22000);
        console.log('[PASS] approval resolve -> done gold bloom -> natural afterglow decay to idle');

        // Second task denied -> cancelled silver residue.
        const t2 = await call('POST', '/task', { task: '隔离验收：第二件待拒绝任务（合成）' });
        assert.equal(t2.json.success, true);
        const task2Id = t2.json.task_id;
        await until(async () => (await call('GET', '/task/' + task2Id)).json.pendingApproval, 'task2 pendingApproval');
        await until(() => /\[TaskWorld\] palm state=awaiting-approval /.test(readUnity()), 'second approval seal');
        const deny = await call('POST', '/task/' + task2Id + '/approve', { decision: 'deny' });
        assert.equal(deny.json.success, true);
        await until(async () => (await call('GET', '/task/' + task2Id)).json.status === 'cancelled', 'task2 cancelled on deny');
        await until(() => /\[TaskWorld\] palm state=cancelled /.test(readUnity()), 'Unity palm enters cancelled silver wisp');
        console.log('[PASS] deny approval -> cancelled silver wisp state observed');

        // ── Slice 2: real idle-threshold retreat (via idle input override, not direct state jump) ──
        await pause(6000); // let the 5s cancelled afterglow fully expire before solitude test
        await sendInbox('@@trinity:idle:80'); // > default 75s idle threshold (and > env 45s)
        await until(() => readUnity().includes('[Continuum] phase=Retreating'), 'Continuum enters Retreating from idle threshold');
        await until(() => readUnity().includes('[Continuum] phase=InnerWorld'), 'Continuum enters InnerWorld', 15000);
        await waitStatus('InnerWorld suppress=True', c => c.includes('state=InnerWorld') && c.includes('suppress=True'));
        await pause(900);
        results.captures.push(await capture('trinity_03_inner_world'));
        console.log('[PASS] idle threshold -> dusk retreat -> InnerWorld moonlight with proactive suppression');

        // The serendipitous catch: presence (idle drops to 0s) must complete within 1.5s budget.
        const countBefore = (readUnity().match(/Returned to Companion in/g) || []).length;
        await sendInbox('@@trinity:idle:0');
        await until(() => (readUnity().match(/Returned to Companion in/g) || []).length > countBefore, 'return completed log', 5000);
        const matches = [...readUnity().matchAll(/Returned to Companion in ([\d.]+)s/g)];
        const firstReturn = Number(matches[matches.length - 1][1]);
        assert.ok(firstReturn > 0 && firstReturn < 1.5, 'return duration must be < 1.5s, got ' + firstReturn);
        results.returnDurationsSec.push(firstReturn);
        await pause(300);
        results.captures.push(await capture('trinity_04_returned'));
        console.log('[PASS] serendipitous catch completed in ' + firstReturn.toFixed(3) + 's (< 1.5s)');

        // Explicit 15-second demo trigger path (alone -> return).
        await sendInbox('@@trinity:alone');
        await until(() => readUnity().includes('[Continuum] phase=InnerWorld') &&
            readUnity().lastIndexOf('[Continuum] phase=InnerWorld') > readUnity().lastIndexOf('Returned to Companion in'),
            'explicit alone reaches InnerWorld', 15000);
        await sendInbox('@@trinity:return');
        await until(() => (readUnity().match(/Returned to Companion in/g) || []).length >= countBefore + 2, 'explicit return completed', 5000);
        const allReturns = [...readUnity().matchAll(/Returned to Companion in ([\d.]+)s/g)].map(m => Number(m[1]));
        assert.ok(allReturns[allReturns.length - 1] < 1.5);
        results.returnDurationsSec.push(allReturns[allReturns.length - 1]);
        await sendInbox('@@trinity:clear-idle');
        await sendInbox('@@trinity:idle:0');
        await pause(600);
        await waitStatus('final Companion state', c => c.includes('state=Companion'));
        await sendInbox('@@trinity:clear-idle');

        // Startup-only Live2D NREs are pre-existing on the 3D path; assert zero NEW exception types after ready.
        const readyIdx = readUnity().indexOf('MotionBricks pose committed');
        const postReady = readUnity().slice(readyIdx);
        const exceptionLines = postReady.split(/\r?\n/).filter(l => /\bException\b/.test(l) && !l.includes('Live2D'));
        assert.deepEqual(exceptionLines, [], 'unexpected post-ready exceptions: ' + exceptionLines.slice(0, 3).join(' | '));

        fs.writeFileSync(inbox, '@@test:quit');
        await until(() => playerProc.exitCode !== null, 'clean Player exit', 20000);
        results.cleanExitCode = playerProc.exitCode;
        results.postReadyUnexpectedExceptions = exceptionLines.length;
        fs.writeFileSync(path.join(out, 'result.json'), JSON.stringify(results, null, 2));
        console.log('[PASS] Trinity slices verified end-to-end; result.json written to ' + out);
    } finally {
        for (const child of children.reverse()) await stop(child);
        model.closeAllConnections();
        model.close();
    }
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
