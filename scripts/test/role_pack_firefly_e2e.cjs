/**
 * System 6 Firefly (流萤) Full-Loop End-to-End Verification:
 *   Import (legal synthetic GLB/VRM fixture + SHA-256) -> Discovery -> Legacy FuXuan Compat ->
 *   In-flight Turn/Approval Cancel on Switch -> Stale Writeback Rejection (409) ->
 *   Firefly Chat & Isolated SQLite Memory -> Cross-Role Switch Isolation ->
 *   Bridge Exit & Restart Recovery.
 *
 * Uses an isolated temp FU_XUAN_DATA directory (zero production memory pollution).
 */
const assert = require('node:assert/strict');
const { spawn, execFileSync } = require('node:child_process');
const crypto = require('node:crypto');
const fs = require('node:fs');
const http = require('node:http');
const net = require('node:net');
const os = require('node:os');
const path = require('node:path');

const REPO_ROOT = path.resolve(__dirname, '..', '..');
const BRIDGE_SCRIPT = path.join(REPO_ROOT, 'code', 'desktop_unity', 'openclaw_bridge.js');
const FIREFLY_TEMPLATE = path.join(REPO_ROOT, 'characters', 'templates', 'firefly', 'character.json');
const PY_VALIDATOR = path.join(REPO_ROOT, 'scripts', 'role_pack', 'validate_character_pack.py');

function freePort() {
    return new Promise((resolve, reject) => {
        const srv = net.createServer();
        srv.listen(0, '127.0.0.1', () => {
            const port = srv.address().port;
            srv.close(() => resolve(port));
        });
        srv.on('error', reject);
    });
}

function request(port, token, method, reqPath, body) {
    return new Promise((resolve, reject) => {
        const payload = body === undefined ? null : Buffer.from(JSON.stringify(body), 'utf8');
        const req = http.request({
            hostname: '127.0.0.1',
            port,
            path: reqPath,
            method,
            headers: {
                'x-bridge-token': token,
                ...(payload ? { 'Content-Type': 'application/json', 'Content-Length': payload.length } : {}),
            },
        }, (res) => {
            const chunks = [];
            res.on('data', c => chunks.push(c));
            res.on('end', () => {
                const raw = Buffer.concat(chunks).toString('utf8');
                let json = null;
                try { json = JSON.parse(raw); } catch {}
                resolve({ status: res.statusCode, json, raw });
            });
        });
        req.on('error', reject);
        if (payload) req.write(payload);
        req.end();
    });
}

async function waitForBridge(port, token) {
    const deadline = Date.now() + 10000;
    while (Date.now() < deadline) {
        try {
            const res = await request(port, token, 'GET', '/v1/control');
            if (res.status === 200) return;
        } catch {}
        await new Promise(r => setTimeout(r, 120));
    }
    throw new Error('Bridge did not become ready in time');
}

function startBridge(port, token, dataRoot, runtimeDir) {
    const bridgeMjs = path.join(runtimeDir, 'openclaw_bridge.mjs');
    fs.copyFileSync(BRIDGE_SCRIPT, bridgeMjs);
    fs.copyFileSync(path.join(REPO_ROOT, 'code', 'desktop_unity', 'phase2-authority.mjs'), path.join(runtimeDir, 'phase2-authority.mjs'));
    fs.copyFileSync(path.join(REPO_ROOT, 'code', 'desktop_unity', 'character-pack-store.mjs'), path.join(runtimeDir, 'character-pack-store.mjs'));
    const gateway = path.join(runtimeDir, 'gateway');
    fs.mkdirSync(path.join(gateway, 'dist'), { recursive: true });
    fs.writeFileSync(path.join(gateway, 'dist', 'gateway-chat-stub.mjs'), 'export const GatewayChatClient = null;');
    const child = spawn(process.execPath, [bridgeMjs], {
        env: {
            ...process.env,
            BRIDGE_PORT: String(port),
            BRIDGE_TOKEN: token,
            GATEWAY_TOKEN: crypto.randomUUID(),
            OPENCLAW_NODE_MODULES: gateway,
            FU_XUAN_DATA: dataRoot,
        },
        windowsHide: true,
        stdio: ['ignore', 'ignore', 'pipe'],
    });
    child.stderr.on('data', d => process.stderr.write('[bridge-err] ' + d));
    return child;
}

async function stopBridge(child) {
    if (!child || child.exitCode !== null) return;
    child.kill();
    await new Promise(resolve => {
        const t = setTimeout(resolve, 3000);
        child.once('exit', () => { clearTimeout(t); resolve(); });
    });
}

function buildSyntheticGlbVrm() {
    // Minimal legal 12-byte glTF v2 binary header ("glTF", version=2, length=12)
    const buf = Buffer.alloc(12);
    buf.writeUInt32LE(0x46546c67, 0);
    buf.writeUInt32LE(2, 4);
    buf.writeUInt32LE(12, 8);
    return buf;
}

async function main() {
    const tempRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'fuxuan-s6-firefly-e2e-'));
    const dataRoot = path.join(tempRoot, 'data');
    const runtimeDir = path.join(tempRoot, 'runtime');
    fs.mkdirSync(dataRoot, { recursive: true });
    fs.mkdirSync(runtimeDir, { recursive: true });
    const token = crypto.randomBytes(16).toString('hex');
    const workerId = crypto.randomBytes(16).toString('hex');
    let bridge = null;

    try {
        // 1. Seed legacy FuXuan pet_memory.json to prove zero-regression compatibility
        const legacyFuXuanMem = {
            entries: [{
                id: 'fx-legacy-1', summary: '用户习惯晚上十点复盘代码', timestamp: '2026-12-13 22:00',
                topic: 'habit', importance: 8, category: 'conversation', source: 'user',
                confidence: 0.95, tier: 'durable', evidenceCount: 1,
            }],
            coreFacts: ['用户正在推进符玄桌宠项目'],
            conversationSummary: '', conversationSummaryAt: '',
            lastReflectionIndex: 0, lastReflectionAt: '', lastReflectionId: '',
        };
        fs.writeFileSync(path.join(dataRoot, 'pet_memory.json'), JSON.stringify(legacyFuXuanMem, null, 2));

        // 2. Prepare legal synthetic Firefly VRM pack in isolated dataRoot/Characters/firefly
        const ffPackDir = path.join(dataRoot, 'Characters', 'firefly');
        fs.mkdirSync(path.join(ffPackDir, 'model'), { recursive: true });
        const glb = buildSyntheticGlbVrm();
        const vrmPath = path.join(ffPackDir, 'model', 'firefly.vrm');
        fs.writeFileSync(vrmPath, glb);
        const vrmSha = crypto.createHash('sha256').update(glb).digest('hex');

        const ffManifest = JSON.parse(fs.readFileSync(FIREFLY_TEMPLATE, 'utf8'));
        ffManifest.model.assetlessTemplate = false;
        ffManifest.model.sha256 = vrmSha;

        const port1 = await freePort();
        bridge = startBridge(port1, token, dataRoot, runtimeDir);
        await waitForBridge(port1, token);

        // 3. Import Firefly via Bridge API + verify with offline Python strict validator
        const imp = await request(port1, token, 'POST', '/v1/characters/import', {
            manifest: ffManifest, packDir: ffPackDir, strictAssets: true,
        });
        assert.equal(imp.status, 201, `Import failed: ${imp.raw}`);
        assert.equal(imp.json.pack.packId, 'firefly');
        assert.equal(imp.json.pack.assetlessTemplate, false);

        execFileSync('python', [PY_VALIDATOR, '--strict-assets', path.join(ffPackDir, 'character.json')], { stdio: 'pipe' });

        // 4. Verify initial state: active is fuxuan, legacy memory loaded intact
        const list1 = await request(port1, token, 'GET', '/v1/characters');
        assert.equal(list1.status, 200);
        assert.equal(list1.json.activeCharacterId, 'fuxuan');
        assert.ok(list1.json.characters.some(c => c.packId === 'firefly' && c.isValid));

        const fxMem1 = await request(port1, token, 'GET', '/v1/memory');
        assert.equal(fxMem1.status, 200);
        assert.equal(fxMem1.json.characterId, 'fuxuan');
        assert.equal(fxMem1.json.entries.length, 1);
        assert.equal(fxMem1.json.entries[0].id, 'fx-legacy-1');

        // 5. Start an in-flight FuXuan turn + pending approval, then switch to Firefly
        const hb1 = await request(port1, token, 'POST', '/v1/runtime', { grabActive: false, workerId });
        assert.equal(hb1.status, 200);
        const fxTurn = await request(port1, token, 'POST', '/v1/session', { origin: 'webview', text: '符玄帮我查状态' });
        assert.equal(fxTurn.status, 201);
        const hb2 = await request(port1, token, 'POST', '/v1/runtime', { grabActive: false, workerId });
        assert.equal(hb2.json.turn.status, 'running');
        const appr = await request(port1, token, 'POST', '/v1/runtime/approval', {
            turnId: fxTurn.json.turn.id, epoch: fxTurn.json.control.epoch, tool: 'file_delete', description: 'test cancel on switch',
        });
        assert.equal(appr.status, 201);

        const swFirefly = await request(port1, token, 'POST', '/v1/characters/select', { packId: 'firefly', origin: 'webview' });
        assert.equal(swFirefly.status, 200, `Switch failed: ${swFirefly.raw}`);
        assert.equal(swFirefly.json.activeCharacterId, 'firefly');
        assert.ok(swFirefly.json.control.epoch > fxTurn.json.control.epoch);
        assert.equal(swFirefly.json.session.activeId, null);
        assert.equal(swFirefly.json.session.turns.length, 0);

        // Pending approval from FuXuan must be cancelled
        const apprAfter = await request(port1, token, 'GET', '/v1/approvals');
        assert.equal(apprAfter.json.approvals.length, 0);

        // Stale FuXuan memory writeback must be rejected with 409
        const staleWrite = await request(port1, token, 'PUT', '/v1/runtime/memory', {
            characterId: 'fuxuan', revision: fxMem1.json.revision, data: legacyFuXuanMem,
        });
        assert.equal(staleWrite.status, 409);

        // 6. Firefly chat turn + isolated Firefly memory write
        const ffTurn = await request(port1, token, 'POST', '/v1/session', { origin: 'webview', text: '流萤，今天好累' });
        assert.equal(ffTurn.status, 201);
        await request(port1, token, 'POST', '/v1/runtime', { grabActive: false, workerId });
        const ffReply = await request(port1, token, 'POST', '/v1/runtime/reply', {
            id: ffTurn.json.turn.id, epoch: ffTurn.json.control.epoch, workerId,
            reply: '辛苦啦，先喝口水歇一会儿吧，我一直陪着你。', status: 'completed', sensitive: false,
        });
        assert.equal(ffReply.status, 200);

        const ffMem0 = await request(port1, token, 'GET', '/v1/runtime/memory');
        assert.equal(ffMem0.json.characterId, 'firefly');
        assert.equal(ffMem0.json.data.entries.length, 0);
        const ffMemData = {
            ...ffMem0.json.data,
            entries: [{
                id: 'ff-mem-1', summary: '用户喜欢和流萤一起喝下午茶', timestamp: '2026-12-14 02:20',
                topic: 'tea', importance: 7, category: 'conversation', source: 'user',
                confidence: 0.9, tier: 'durable', evidenceCount: 1,
            }],
        };
        const ffMemWrite = await request(port1, token, 'PUT', '/v1/runtime/memory', {
            characterId: 'firefly', revision: ffMem0.json.revision, data: ffMemData,
        });
        assert.equal(ffMemWrite.status, 200);

        // Verify disk isolation: legacy pet_memory.json untouched, isolated firefly file written
        const legacyOnDisk = JSON.parse(fs.readFileSync(path.join(dataRoot, 'pet_memory.json'), 'utf8'));
        assert.equal(legacyOnDisk.entries.length, 1);
        assert.equal(legacyOnDisk.entries[0].id, 'fx-legacy-1');
        const ffOnDisk = JSON.parse(fs.readFileSync(path.join(dataRoot, 'characters', 'firefly', 'pet_memory.json'), 'utf8'));
        assert.equal(ffOnDisk.entries.length, 1);
        assert.equal(ffOnDisk.entries[0].id, 'ff-mem-1');

        // 7. Switch back to FuXuan -> sees ONLY FuXuan turns & memory; switch back to Firefly -> sees ONLY Firefly
        const swFx = await request(port1, token, 'POST', '/v1/characters/select', { packId: 'fuxuan', origin: 'webview' });
        assert.equal(swFx.status, 200);
        assert.equal(swFx.json.session.turns.length, 1);
        assert.equal(swFx.json.session.turns[0].status, 'interrupted');
        const fxMem2 = await request(port1, token, 'GET', '/v1/memory');
        assert.deepEqual(fxMem2.json.entries.map(e => e.id), ['fx-legacy-1']);

        const swFf2 = await request(port1, token, 'POST', '/v1/characters/select', { packId: 'firefly', origin: 'webview' });
        assert.equal(swFf2.status, 200);
        assert.equal(swFf2.json.session.turns.length, 1);
        assert.equal(swFf2.json.session.turns[0].status, 'completed');

        // Invalid switch must 404 and keep Firefly active
        const badSw = await request(port1, token, 'POST', '/v1/characters/select', { packId: 'no_such_role', origin: 'webview' });
        assert.equal(badSw.status, 404);

        // 8. Exit & Restart Recovery from SQLite
        await stopBridge(bridge);
        bridge = null;

        const port2 = await freePort();
        bridge = startBridge(port2, token, dataRoot, runtimeDir);
        await waitForBridge(port2, token);

        const afterRestartChars = await request(port2, token, 'GET', '/v1/characters');
        assert.equal(afterRestartChars.json.activeCharacterId, 'firefly');
        const afterRestartSession = await request(port2, token, 'GET', '/v1/session');
        assert.equal(afterRestartSession.json.activeCharacterId, 'firefly');
        assert.equal(afterRestartSession.json.turns.length, 1);
        assert.ok(afterRestartSession.json.turns[0].reply.includes('辛苦啦'));
        const afterRestartMem = await request(port2, token, 'GET', '/v1/memory');
        assert.equal(afterRestartMem.json.characterId, 'firefly');
        assert.deepEqual(afterRestartMem.json.entries.map(e => e.id), ['ff-mem-1']);

        console.log('[PASS] Firefly E2E full loop: import, strict-assets SHA-256, legacy FuXuan compat, switch isolation (turn/approval/stale-409), SQLite restart recovery');
    } finally {
        await stopBridge(bridge);
        fs.rmSync(tempRoot, { recursive: true, force: true });
    }
}

main().catch(err => {
    console.error('[FAIL] Firefly E2E:', err);
    process.exit(1);
});
