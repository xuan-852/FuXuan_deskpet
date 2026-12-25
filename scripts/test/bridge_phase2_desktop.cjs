'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const sqlite = process.argv.includes('--sqlite');
const captureViews = process.argv.includes('--capture-views');
const { once } = require('node:events');
const { spawn } = require('node:child_process');
const { randomUUID, createHash } = require('node:crypto');

const root = path.resolve(__dirname, '../..');
const player = process.argv[2] && path.resolve(process.argv[2]);
const host = process.argv[3] && path.resolve(process.argv[3]);
const out = process.argv[4] && path.resolve(process.argv[4]);
const verifyEngineInEdge = process.argv.includes('--edge');
const verifyNativeLaunchOnly = process.argv.includes('--native-probe');
const dailyWebChat = process.argv.includes('--daily-webchat');
const localOllama = process.argv.includes('--local-ollama');
const chatModel = process.argv.includes('--compact-chat') ? 'qwen2.5:3b' : 'qwen3:8b';
if (localOllama && !dailyWebChat) throw new Error('Local smoke requires --daily-webchat.');
if (!player || !host || !out) throw new Error('Usage: node bridge_phase2_desktop.cjs <DesktopPet.exe> <FuXuan.WebView.exe> <new report dir>');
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

async function until(fn, name, ms = 22000) {
    const deadline = Date.now() + ms;
    while (Date.now() < deadline) {
        try {
            const value = await fn();
            if (value) return value;
        } catch (err) {
            if (err instanceof assert.AssertionError) throw err;
        }
        await pause(90);
    }
    throw new Error('Timed out: ' + name);
}

function createGateway(dir) {
    fs.mkdirSync(path.join(dir, 'dist'), { recursive: true });
    fs.writeFileSync(path.join(dir, 'package.json'), '{"type":"module"}');
    fs.writeFileSync(path.join(dir, 'dist/gateway-chat-smoke.js'), [
        'export const GatewayChatClient = { async connect() {',
        'const socket = { start(){}, stop(){}, async waitForReady(){}, async subscribeSessionEvents(){},',
        'async resolvePluginApproval(){ return { ok:true }; } };',
        'socket.client = { async request(method, body) {',
        'if (method === "chat.send") {',
        'setTimeout(() => socket.onEvent({event:"agent",payload:{stream:"tool",sessionKey:body.sessionKey,data:{phase:"start",name:"synthetic_progress",toolCallId:"c1"}}}), 15);',
        'setTimeout(() => socket.onEvent({event:"agent",payload:{stream:"approval",sessionKey:body.sessionKey,data:{phase:"requested",approvalId:"synthetic-approval",title:"隔离验收：仅记录决议"}}}), 25);',
        'return {runId:body.idempotencyKey};',
        '} return {ok:true}; }}; return socket; }};',
    ].join('\n'));
}

async function connectDebug(port, appUrl, testToken) {
    const target = await until(async () => {
        const targets = await (await fetch('http://127.0.0.1:' + port + '/json/list')).json();
        return targets.find(tab => testToken ? tab.url === 'about:blank' : tab.url.startsWith(appUrl + '/app/'));
    }, 'real WebView2 page');
    const ws = new WebSocket(target.webSocketDebuggerUrl);
    await Promise.race([new Promise(resolve => ws.addEventListener('open', resolve, { once: true })),
        pause(5000).then(() => { throw new Error('WebView2 debugger unavailable'); })]);
    let sequence = 0;
    const pending = new Map();
    ws.addEventListener('message', event => {
        const reply = JSON.parse(event.data);
        const callback = pending.get(reply.id);
        if (callback) { pending.delete(reply.id); callback(reply); }
    });
    const request = (method, params = {}) => new Promise((resolve, reject) => {
        const id = ++sequence;
        const timeout = setTimeout(() => { pending.delete(id); reject(new Error('WebView2 ' + method)); }, 6000);
        pending.set(id, reply => {
            clearTimeout(timeout);
            if (reply.error || reply.result?.exceptionDetails) reject(new Error('WebView2 ' + method + ' failed'));
            else resolve(reply.result);
        });
        ws.send(JSON.stringify({ id, method, params }));
    });
    if (testToken) {
        await request('Network.enable');
        await request('Network.setExtraHTTPHeaders', { headers: { 'x-bridge-token': testToken } });
        await request('Page.navigate', { url: appUrl + '/app/?theme=moonpaper&view=chat' });
    }
    return {
        async evaluate(expression) {
            return (await request('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true })).result.value;
        },
        async screenshot() {
            return Buffer.from((await request('Page.captureScreenshot', { format: 'png' })).data, 'base64');
        },
        close() { ws.close(); },
    };
}

async function main() {
    if (dailyWebChat) {
        assert.ok(/^E:\\FuXuanLab\\scratch\\/i.test(out), 'Daily smoke needs an isolated scratch account');
        assert.equal(host, path.join(path.dirname(player), 'Chat', 'FuXuan.WebView.exe'));
        assert.ok(fs.existsSync(host));
    }
    fs.mkdirSync(out);
    const stage = path.join(out, 'stage');
    const bridgeDir = path.join(stage, 'bridge');
    const data = path.join(out, 'isolated-data');
    const gateway = path.join(stage, 'gateway');
    const bridgeToken = randomUUID();
    const children = [];
    let debug;
    fs.mkdirSync(bridgeDir, { recursive: true });
    fs.mkdirSync(data, { recursive: true });
    fs.writeFileSync(path.join(data, '.test_mode'), '');
    fs.writeFileSync(path.join(data, 'pet_memory.json'), JSON.stringify({
        entries: [{ id: 'synthetic_memory', tier: 'durable', summary: '合成长期记忆' }], coreFacts: [],
    }));
    // Copy only source/static assets. The live service, desktop and user memory are not used.
    fs.writeFileSync(path.join(bridgeDir, 'package.json'), '{"type":"module"}');
    for (const name of ['openclaw_bridge.js', 'phase2-authority.mjs', 'bridge-storage.mjs', 'character-pack-registry.mjs', 'task-world-projection.mjs'])
        fs.copyFileSync(path.join(root, 'code/desktop_unity', name), path.join(bridgeDir, name));
    fs.copyFileSync(path.join(root, 'code/desktop_unity/reading/starmaking/task-lamp.cjs'), path.join(bridgeDir, 'task-lamp.cjs'));
    fs.mkdirSync(path.join(stage, 'frontend'));
    for (const name of ['index.html', 'app.js', 'ambient.js', 'styles', 'assets'])
        fs.cpSync(path.join(root, 'frontend', name), path.join(stage, 'frontend', name), { recursive: true });
    createGateway(gateway);
    const bridgeEntry = path.join(bridgeDir, 'smoke-boot.mjs');
    fs.writeFileSync(bridgeEntry, [
        'import { Server } from "node:http";',
        'const emit = Server.prototype.emit;',
        'Server.prototype.emit = function(event, ...args) {',
        '  if (event === "request" && args[0].url === "/v1/runtime") {',
        '    const [req,res] = args;',
        '    process.stdout.write("runtime-request length=" + (req.headers["content-length"] || "chunked") + "\\n");',
        '    res.on("finish", () => process.stdout.write("runtime-response " + res.statusCode + "\\n"));',
        '  } else if (event === "request" && args[0].url === "/v1/events") {',
        '    const write = args[1].writeHead;',
        '    args[1].writeHead = function(status, ...values) {',
        '      process.stdout.write("sse-response " + status + "\\n");',
        '      return write.call(this, status, ...values);',
        '    };',
        '  }',
        '  return emit.call(this,event,...args);',
        '};',
        'await import("./openclaw_bridge.js");',
    ].join('\n'));
    const bridgePort = await freePort();
    const debugPort = await freePort();
    const bridgeUrl = 'http://127.0.0.1:' + bridgePort;
    console.log('[SMOKE] isolated bridge port ' + bridgePort + ', WebView2 debugger port ' + debugPort);
    fs.mkdirSync(path.join(data, 'CompanionWebView2-' + bridgePort), { recursive: true });
    let countedInference = 0;
    const model = http.createServer((req, res) => {
        if (req.method === 'GET') {
            res.setHeader('Content-Type', 'application/json');
            res.end(JSON.stringify({ data: [{ id: 'synthetic-local' }] }));
        } else if (req.method === 'POST') {
            req.resume();
            ++countedInference;
            setTimeout(() => {
                if (!res.destroyed) {
                    res.setHeader('Content-Type', 'application/json');
                    res.end(JSON.stringify({ choices: [{ message: { content: '合成本地模型响应' } }] }));
                }
            }, 8000);
        } else res.end();
    });
    const modelPort = await listen(model);
    fs.writeFileSync(path.join(data, 'pet_config.json'), JSON.stringify({
        motionAgentEnabled: false, activityCategoryTrackingEnabled: false, weatherUpdateInterval: 0,
        localApiUrl: 'http://127.0.0.1:' + modelPort + '/v1', localModel: 'synthetic-local', chatLocalModel: 'synthetic-local',
    }));
    if (localOllama) {
        if (!process.argv.includes('--default-ollama'))
            fs.writeFileSync(path.join(data, 'ollama-cpu.flag'), '');
        fs.writeFileSync(path.join(data, 'pet_config.json'), JSON.stringify({
            motionAgentEnabled: false, activityCategoryTrackingEnabled: false, weatherUpdateInterval: 0,
            localApiUrl: 'http://127.0.0.1:11434/v1', localModel: 'qwen2.5:3b', chatLocalModel: chatModel,
        }));
    }
    const baseEnv = { ...process.env, BRIDGE_TOKEN: bridgeToken, FU_XUAN_DATA: data };
    delete baseEnv.OPENCLAW_GATEWAY_TOKEN;
    delete baseEnv.GATEWAY_TOKEN;
    delete baseEnv.FU_XUAN_PLAYER_PID;
    Object.assign(baseEnv, {
        FU_XUAN_STORAGE: sqlite ? 'sqlite' : 'json', FU_XUAN_HISTORY: sqlite ? '1' : '0',
        FU_XUAN_PROFILE_ID: 'isolated', FU_XUAN_CHARACTER_ID: 'fuxuan',
    });
    delete baseEnv.WEBVIEW2_USER_DATA_FOLDER;
    delete baseEnv.WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS;

    function run(program, args, env, name) {
        const log = fs.openSync(path.join(out, name + '.log'), 'w');
        const child = spawn(program, args, { env, cwd: path.dirname(program), stdio: ['ignore', log, log] });
        fs.closeSync(log);
        children.push(child);
        return child;
    }
    async function call(method, route, body) {
        const response = await fetch(bridgeUrl + route, {
            method,
            headers: { 'x-bridge-token': bridgeToken, 'Content-Type': 'application/json' },
            body: body === undefined ? undefined : JSON.stringify(body),
        });
        return response.json();
    }

    async function stop(child) {
        if (child.exitCode !== null || child.signalCode !== null) return;
        const exited = once(child, 'exit');
        child.kill();
        await exited;
    }
    function startBridge(name) {
        return run(process.execPath, [bridgeEntry], {
            ...baseEnv, BRIDGE_PORT: String(bridgePort), GATEWAY_TOKEN: randomUUID(), OPENCLAW_NODE_MODULES: gateway,
        }, name);
    }
    function startNative(name) {
        return run(host, [String(bridgePort), '956', '690', 'moonpaper', 'chat'], {
            ...baseEnv,
            WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: verifyNativeLaunchOnly ? '' : '--remote-debugging-port=' + debugPort,
        }, name);
    }
    try {
        const bridge = startBridge('bridge');
        await until(async () => (await fetch(bridgeUrl + '/health')).ok, 'isolated Bridge');
        const noAuth = await fetch(bridgeUrl + '/v1/session');
        assert.equal(noAuth.status, 401);

        const unity = run(player, ['--ollama', '--no-cloud', '-logFile', path.join(out, 'unity.log')], {
            ...baseEnv, FU_XUAN_PHASE2_TEST_URL: bridgeUrl, FU_XUAN_NO_CLOUD: '1', FU_XUAN_VISUAL_CAPTURE: '0',
            FU_XUAN_LOCAL_MODEL: localOllama ? 'qwen2.5:3b' : 'synthetic-local',
            FU_XUAN_LOCAL_CHAT_MODEL: localOllama ? chatModel : 'synthetic-local', FU_XUAN_BENCHMARK: '0',
        }, 'player-start');
        await until(async () => (await call('GET', '/v1/session')).unityReady, 'Unity heartbeat');
        await until(() => fs.readFileSync(path.join(out, 'unity.log'), 'utf8').includes('[V1] desktop actions ready'), '3D ready');
        if (dailyWebChat) {
            // Exercise the Player-owned host without enabling a remote debugger or touching user input.
            const inbox = path.join(data, 'inbox.txt');
            const playerLog = () => fs.readFileSync(path.join(out, 'unity.log'), 'utf8');
            async function toggle(expected) {
                fs.writeFileSync(inbox, '@@view:webchat');
                await until(() => playerLog().includes('[WebChat] ' + expected), expected);
            }
            try {
                await until(() => playerLog().includes('[DailyMotion] MotionBricks pose committed'), 'daily pose');
                await pause(5000);
                await toggle('host window visible');
                await until(() => fs.readFileSync(path.join(out, 'bridge.log'), 'utf8').includes('sse-response 200'),
                    'Player-owned WebView2 authenticates events');
                await pause(5500);
                await toggle('minimized');
                await pause(900);
                await toggle('restored');
                assert.equal((playerLog().match(/\[WebChat\] opening bundled host/g) || []).length, 1);
                console.log('[PASS] Player opened, minimized and restored one authenticated native WebView2 window');
                const text = localOllama ? '早上好。用一句话向我问好。' : '请点点头';
                const start = Date.now();
                await call('POST', '/v1/session', { origin: 'webview', text });
                const turn = await until(async () => (await call('GET', '/v1/session')).turns.find(t =>
                    t.text === text && ['completed', 'failed', 'cancelled'].includes(t.status)), 'isolated reply', 98000);
                assert.equal(turn.status, 'completed');
                assert.ok(turn.reply?.trim());
                if (localOllama) {
                    assert.ok(playerLog().includes('离线回退成功'), 'local inference confirmation missing');
                    assert.equal(countedInference, 0);
                }
                console.log('[PASS] isolated ' + (localOllama ? 'local Ollama' : 'session') + ' reply, ms=' +
                    (Date.now() - start) + ', chars=' + turn.reply.length);
                await pause(5500);
                assert.ok(!playerLog().includes('[WebChat] native chat unavailable'));
            } finally {
                if (unity.exitCode === null) {
                    fs.writeFileSync(inbox, '@@test:quit');
                    await until(() => unity.exitCode !== null, 'clean Player exit', 12000);
                }
            }
            return;
        }
        let shell;
        if (verifyEngineInEdge) {
            run(host, ['--headless=new', '--no-proxy-server', '--disable-gpu', '--no-first-run',
                '--window-size=956,690', '--remote-debugging-port=' + debugPort,
                '--user-data-dir=' + path.join(data, 'CompanionWebView2-' + bridgePort), 'about:blank'],
            baseEnv, 'edge');
        } else {
            shell = startNative('webview');
        }
        if (verifyNativeLaunchOnly) {
            await until(() => fs.readFileSync(path.join(out, 'bridge.log'), 'utf8').includes('sse-response 200'),
                'native WebView2 renders app and authenticates SSE');
            console.log('[PASS] native WebView2 launch and SSE authentication');
            return;
        }
        debug = await connectDebug(debugPort, bridgeUrl, verifyEngineInEdge ? bridgeToken : null);
        const js = expression => debug.evaluate(expression);
        await until(() => js('document.getElementById("bridge-label").textContent === "太卜司在线"'), 'authenticated SSE');
        const submit = text => js('document.getElementById("composer-input").value=' + JSON.stringify(text) +
            '; document.getElementById("btn-send").click(); true;');
        await submit('请点点头');
        const complete = await until(async () => (await call('GET', '/v1/session')).turns.find(turn => turn.status === 'completed'),
            'WebView2 → Bridge → DesktopPet → Bridge');
        assert.equal(complete.text, '请点点头');
        await until(() => js('document.getElementById("chat-messages").textContent.includes(' +
            JSON.stringify(complete.reply.slice(0, 6)) + ')'), 'real reply in WebView2');

        await submit('请用简短的话回复这条隔离验收消息');
        const slow = await until(async () => {
            const state = await call('GET', '/v1/session');
            return state.turns.find(turn => turn.id === state.activeId && turn.status === 'running');
        }, 'live Unity turn');
        await until(() => js('!document.getElementById("btn-stop").hidden'), 'stop shown');
        await js('document.getElementById("btn-stop").click(); true');
        const stopped = await until(async () => {
            const state = await call('GET', '/v1/session');
            return state.turns.find(turn => turn.id === slow.id && turn.status === 'interrupted');
        }, 'WebView2 interruption');
        assert.notEqual(stopped.status, 'completed');

        const task = await call('POST', '/task', { task: '合成任务，只验证审批显示' });
        assert(task.success);
        await until(() => js('document.getElementById("tool-approval").open'), 'WebView2 approval dialog');
        await until(() => js('document.getElementById("task-cards").textContent.includes("synthetic_progress")'), 'task progress card');
        await js('document.getElementById("approval-deny").click(); true');
        await until(() => fs.readFileSync(path.join(data, 'phase2-approval-audit.jsonl'), 'utf8').includes('"outcome":"deny"'), 'audit denial');
        await js('document.querySelector("[data-view=reminders]").click(); true');
        await until(() => js('document.getElementById("task-cards").textContent.includes("已取消")'), 'cancelled task card');

        await js('document.querySelector("[data-view=memory]").click(); true');
        await until(() => js('Boolean(document.querySelector("#memory-list textarea"))'), 'memory card');
        await js('document.querySelector("#memory-list textarea").value="仅修改合成长期记忆"; ' +
            'document.querySelector("#memory-list button").click(); true');
        await until(async () => (await call('GET', '/v1/memory')).entries[0]?.summary === '仅修改合成长期记忆', 'memory edit');
        await pause(300);
        if (captureViews) fs.writeFileSync(path.join(out, 'webview-memory.png'), await debug.screenshot());

        await js('document.querySelector("[data-view=chat]").click(); true');
        await pause(300);
        if (captureViews) fs.writeFileSync(path.join(out, 'webview-chat.png'), await debug.screenshot());
        const lifecycle = [];
        if (!verifyEngineInEdge) {
            const online = () => js('document.getElementById("bridge-label").textContent === "太卜司在线" && !document.getElementById("btn-send").disabled');
            const draft = '只保留草稿，不自动发送';
            await js('setTimeout(() => document.getElementById("btn-win-close").click(), 80); true');
            debug.close();
            debug = null;
            await until(() => shell.exitCode === 0, 'native window close');
            shell = startNative('reopened');
            debug = await connectDebug(debugPort, bridgeUrl, null);
            await until(online, 'reopened host authenticated');
            await until(() => js('document.getElementById("chat-messages").textContent.includes("请点点头")'), 'session restored');
            assert(countedInference > 0, 'expected synthetic inference before the cancellation check');
            // Let the delayed synthetic reply arrive before checking the retired turn.
            await pause(8200);
            const state = await call('GET', '/v1/session');
            assert.equal(state.turns.find(t => t.id === slow.id)?.status, 'interrupted');
            lifecycle.push('native close/reopen with session restored');

            await js('document.getElementById("composer-input").value=' + JSON.stringify(draft));
            let pending;
            if (sqlite) {
                pending = await call('POST', '/task', { task: '合成待审批任务，隔离重启' });
                assert(pending.success);
                await until(() => js('document.getElementById("tool-approval").open'), 'pending before restart');
            }
            await stop(bridge);
            await until(() => js('document.getElementById("bridge-label").textContent === "未连接" && document.getElementById("btn-send").disabled'), 'bridge offline');
            await js('document.getElementById("composer-input").dispatchEvent(new KeyboardEvent("keydown", {key:"Enter"}))');
            assert.equal(await js('document.getElementById("composer-input").value'), draft);
            const restarted = startBridge('restarted');
            await until(online, 'reconnected SSE with live Unity');
            const restored = await call('GET', '/v1/session');
            assert.notEqual(restored.instanceId, state.instanceId);
            const saved = (await call('GET', '/v1/memory')).entries.filter(e => e.id === 'synthetic_memory');
            assert.equal(saved.length, 1, 'restart must retain a single durable entry');
            assert.equal(saved[0].summary, '仅修改合成长期记忆');
            lifecycle.push('edited durable memory survives Bridge restart');
            assert.equal(restored.activeId, null);
            assert.deepEqual(restored.turns.map(t => t.id), sqlite ? [complete.id] : []);
            if (sqlite) {
                const history = (await call('GET', '/v1/tasks')).tasks;
                assert(history.some(t => t.id === task.task_id && t.historical && t.status === 'cancelled'));
                const lost = history.find(t => t.id === pending.task_id);
                assert(lost?.historical && lost.status === 'error' && !lost.pendingApproval);
                assert.match(lost.error, /结果未知/);
                assert.equal((await call('GET', '/v1/approvals')).approvals.length, 0);
                await until(() => js('!document.getElementById("tool-approval").open && document.getElementById("task-cards").textContent.includes("结果未知")'), 'no stale approval or replay');
                assert(!history.some(t => ['running', 'queued'].includes(t.status)));
                lifecycle.push('SQLite completed turn, cancelled task and memory restored without approvals');
            }
            assert.equal(await js('document.getElementById("composer-input").value'), draft);
            assert.equal(await js('document.getElementById("chat-messages").textContent.includes("请点点头")'), sqlite);
            await submit('请点点头');
            await until(async () => (await call('GET', '/v1/session')).turns.some(t => t.id !== complete.id && t.status === 'completed' && t.text === '请点点头'), 'new turn after bridge restart');
            lifecycle.push('Bridge restart, draft retained, no replay, new reply');

            await stop(unity);
            await until(() => js('document.getElementById("bridge-label").textContent === "等待桌宠" && document.getElementById("btn-send").disabled'), 'idle Unity lease expired');
            await submit(draft);
            assert.equal(await js('document.getElementById("composer-input").value'), draft);
            assert.equal((await call('GET', '/v1/session')).turns.length, sqlite ? 2 : 1);
            lifecycle.push('Unity offline, send suspended');

            await stop(restarted);
            debug.close();
            debug = null;
            await stop(shell);
            // Cold launch with no Bridge must offer the native fallback instead of a blank page.
            const cold = run(host, [String(bridgePort), '956', '690', 'moonpaper', 'chat'],
                { ...baseEnv, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: '' }, 'cold');
            await until(() => /\[WebView2\] fallback \w+\/0/.test(
                fs.readFileSync(path.join(out, 'cold.log'), 'utf8')), 'cold start fallback');
            assert.equal(cold.exitCode, null);
            lifecycle.push('cold launch without Bridge: native fallback');
            console.log('[PASS] ' + lifecycle.join(' | '));
        }
        fs.writeFileSync(path.join(out, 'result.json'), JSON.stringify({
            verified: [verifyEngineInEdge ? 'Edge frontend engine' : 'real WebView2 shell',
                'real DesktopPet runtime', 'authenticated SSE', 'completed user turn',
                'cross-client interruption', 'synthetic task progress and approval', 'durable memory edit', ...lifecycle],
            storage: sqlite ? 'sqlite' : 'json', node: process.version,
            hostSHA256: createHash('sha256').update(fs.readFileSync(host)).digest("hex"),
            completedTurn: complete.id, interruptedTurn: slow.id, task: task.task_id, syntheticInferenceRequests: countedInference,
        }, null, 2));
        console.log('[PASS] actual Windows Player and ' + (verifyEngineInEdge ? 'Edge' : 'WebView2') + ' through isolated Bridge');
    } finally {
        debug?.close();
        for (const child of children.reverse()) await stop(child);
        model.closeAllConnections();
        model.close();
    }
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
