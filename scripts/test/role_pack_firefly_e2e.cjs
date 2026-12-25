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

function startBridge(port, token, dataRoot, runtimeDir, extraEnv = {}) {
    const bridgeDir = path.join(runtimeDir, 'bridge');
    fs.mkdirSync(bridgeDir, { recursive: true });
    fs.writeFileSync(path.join(bridgeDir, 'package.json'), JSON.stringify({ type: 'module' }));
    const bridgeMjs = path.join(bridgeDir, 'openclaw_bridge.js');
    fs.copyFileSync(BRIDGE_SCRIPT, bridgeMjs);
    fs.copyFileSync(path.join(REPO_ROOT, 'code', 'desktop_unity', 'phase2-authority.mjs'), path.join(bridgeDir, 'phase2-authority.mjs'));
    fs.copyFileSync(path.join(REPO_ROOT, 'code', 'desktop_unity', 'bridge-storage.mjs'), path.join(bridgeDir, 'bridge-storage.mjs'));
    fs.copyFileSync(path.join(REPO_ROOT, 'code', 'desktop_unity', 'character-pack-registry.mjs'), path.join(bridgeDir, 'character-pack-registry.mjs'));
    fs.copyFileSync(path.join(REPO_ROOT, 'code', 'desktop_unity', 'task-world-projection.mjs'), path.join(bridgeDir, 'task-world-projection.mjs'));
    fs.copyFileSync(path.join(REPO_ROOT, 'code', 'desktop_unity', 'reading', 'starmaking', 'task-lamp.cjs'), path.join(bridgeDir, 'task-lamp.cjs'));
    fs.cpSync(path.join(REPO_ROOT, 'characters', 'templates'), path.join(runtimeDir, 'characters', 'templates'), { recursive: true });
    fs.mkdirSync(path.join(runtimeDir, 'schemas'), { recursive: true });
    fs.copyFileSync(path.join(REPO_ROOT, 'schemas', 'character-pack.v1.json'), path.join(runtimeDir, 'schemas', 'character-pack.v1.json'));

    const gateway = path.join(runtimeDir, 'gateway');
    fs.mkdirSync(path.join(gateway, 'dist'), { recursive: true });
    fs.writeFileSync(path.join(gateway, 'package.json'), JSON.stringify({ type: 'module' }));
    fs.writeFileSync(path.join(gateway, 'dist', 'gateway-chat-stub.js'), 'export const GatewayChatClient = { async connect() { throw new Error("stubbed gateway"); } };');
    const child = spawn(process.execPath, [bridgeMjs], {
        cwd: os.tmpdir(),
        env: {
            ...process.env,
            BRIDGE_PORT: String(port),
            BRIDGE_TOKEN: token,
            GATEWAY_TOKEN: crypto.randomUUID(),
            OPENCLAW_NODE_MODULES: gateway,
            FU_XUAN_DATA: dataRoot,
            ...extraEnv,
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

function buildMinimalPng() {
    return Buffer.from('89504e470d0a1a0a0000000d49484452000000010000000108060000001f15c4890000000a49444154789c63000100000500010d0a2db40000000049454e44ae426082', 'hex');
}

async function runMode(storageMode) {
    const tempRoot = fs.mkdtempSync(path.join(os.tmpdir(), `fuxuan-s6-e2e-${storageMode}-`));
    const dataRoot = path.join(tempRoot, 'data');
    const runtimeDir = path.join(tempRoot, 'portable_app');
    const extPackDir = path.join(tempRoot, 'external_firefly_pack');
    fs.mkdirSync(dataRoot, { recursive: true });
    fs.mkdirSync(runtimeDir, { recursive: true });
    fs.mkdirSync(path.join(extPackDir, 'model'), { recursive: true });
    fs.mkdirSync(path.join(extPackDir, 'physics'), { recursive: true });
    fs.mkdirSync(path.join(extPackDir, 'assets'), { recursive: true });
    const token = crypto.randomBytes(16).toString('hex');
    const workerId = crypto.randomBytes(16).toString('hex');
    const bridgeEnv = storageMode === 'sqlite'
        ? {
            FU_XUAN_STORAGE: 'sqlite',
            FU_XUAN_PROFILE_ID: 'firefly_e2e',
            FU_XUAN_CHARACTER_ID: 'fuxuan',
            FU_XUAN_HISTORY: '1',
        }
        : { FU_XUAN_STORAGE: 'json' };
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

        // 2. Prepare external legal synthetic Firefly pack OUTSIDE dataRoot (full asset bundle)
        const glb = buildSyntheticGlbVrm();
        const vrmSha = crypto.createHash('sha256').update(glb).digest('hex');
        const physJson = Buffer.from(JSON.stringify({ springGroups: [{ name: 'ribbon', stiffness: 0.8 }] }), 'utf8');
        const avatarPng = buildMinimalPng();
        fs.writeFileSync(path.join(extPackDir, 'model', 'firefly.vrm'), glb);
        fs.writeFileSync(path.join(extPackDir, 'physics', 'spring.json'), physJson);
        fs.writeFileSync(path.join(extPackDir, 'assets', 'avatar.png'), avatarPng);

        const ffManifest = JSON.parse(fs.readFileSync(FIREFLY_TEMPLATE, 'utf8'));
        ffManifest.model.assetlessTemplate = false;
        ffManifest.model.sha256 = vrmSha;
        ffManifest.model.physicsSpecPath = 'physics/spring.json';
        ffManifest.visual.theme.avatarPath = 'assets/avatar.png';
        fs.writeFileSync(path.join(extPackDir, 'character.json'), JSON.stringify(ffManifest, null, 2));

        // Spawn from isolated portable_app outside repoRoot (verifies standalone P0-5 startup)
        const port1 = await freePort();
        bridge = startBridge(port1, token, dataRoot, runtimeDir, bridgeEnv);
        await waitForBridge(port1, token);

        // 3. Import external Firefly pack via Bridge API -> verifies full asset copy & rollback
        const imp = await request(port1, token, 'POST', '/v1/characters/import', {
            manifest: ffManifest, packDir: extPackDir, strictAssets: true,
        });
        assert.equal(imp.status, 201, `Import failed: ${imp.raw}`);
        assert.equal(imp.json.pack.packId, 'firefly');
        assert.equal(imp.json.pack.assetlessTemplate, false);

        const installedDir = path.join(dataRoot, 'CharacterPacks', 'firefly');
        assert.ok(fs.existsSync(path.join(installedDir, 'character.json')));
        assert.ok(fs.existsSync(path.join(installedDir, 'model', 'firefly.vrm')));
        assert.ok(fs.existsSync(path.join(installedDir, 'physics', 'spring.json')));
        assert.ok(fs.existsSync(path.join(installedDir, 'assets', 'avatar.png')));
        assert.equal(
            crypto.createHash('sha256').update(fs.readFileSync(path.join(installedDir, 'model', 'firefly.vrm'))).digest('hex'),
            vrmSha,
        );
        execFileSync('python', [PY_VALIDATOR, '--strict-assets', path.join(installedDir, 'character.json')], { stdio: 'pipe' });

        // Avatar HTTP endpoint must serve the imported asset
        const avRes = await request(port1, token, 'GET', '/v1/characters/firefly/avatar');
        assert.equal(avRes.status, 200);

        // Simulated failure during overwrite import must roll back intact without damaging installed pack
        const failImp = await request(port1, token, 'POST', '/v1/characters/import', {
            manifest: { ...ffManifest, packVersion: '9.9.9' }, packDir: extPackDir, strictAssets: true,
            simulateFailAfterBackup: true,
        });
        assert.equal(failImp.status, 400);
        const retained = JSON.parse(fs.readFileSync(path.join(installedDir, 'character.json'), 'utf8'));
        assert.equal(retained.packVersion, ffManifest.packVersion);
        assert.ok(fs.existsSync(path.join(installedDir, 'model', 'firefly.vrm')));

        // 4. Verify initial state: active is fuxuan (epoch=1), legacy memory loaded intact
        const list1 = await request(port1, token, 'GET', '/v1/characters');
        assert.equal(list1.status, 200);
        assert.equal(list1.json.activeCharacterId, 'fuxuan');
        const e0 = list1.json.characterEpoch;
        assert.equal(e0, 1);
        assert.ok(list1.json.characters.some(c => c.packId === 'firefly' && c.isValid));

        const fxMem1 = await request(port1, token, 'GET', '/v1/memory');
        assert.equal(fxMem1.status, 200);
        assert.equal(fxMem1.json.characterId, 'fuxuan');
        assert.equal(fxMem1.json.characterEpoch, e0);
        assert.equal(fxMem1.json.entries.length, 1);
        assert.equal(fxMem1.json.entries[0].id, 'fx-legacy-1');

        // 5. Start an in-flight FuXuan turn + pending approval, then switch to Firefly (epoch -> e0+1)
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

        const e1 = e0 + 1;
        const swFirefly = await request(port1, token, 'POST', '/v1/characters/select', { packId: 'firefly', origin: 'webview' });
        assert.equal(swFirefly.status, 200, `Switch failed: ${swFirefly.raw}`);
        assert.equal(swFirefly.json.activeCharacterId, 'firefly');
        assert.equal(swFirefly.json.characterEpoch, e1);
        assert.ok(swFirefly.json.control.epoch > fxTurn.json.control.epoch);
        assert.equal(swFirefly.json.session.activeId, null);
        assert.equal(swFirefly.json.session.turns.length, 0);

        // Pending approval from FuXuan must be cancelled
        const apprAfter = await request(port1, token, 'GET', '/v1/approvals');
        assert.equal(apprAfter.json.approvals.length, 0);

        // Stale FuXuan memory writeback during Firefly session must be rejected with 409
        const staleWrite = await request(port1, token, 'PUT', '/v1/runtime/memory', {
            characterId: 'fuxuan', characterEpoch: e0, revision: fxMem1.json.revision, data: legacyFuXuanMem,
        });
        assert.equal(staleWrite.status, 409);

        // 6. Firefly chat turn + isolated Firefly memory write (SQLite + JSON mirror)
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
        assert.equal(ffMem0.json.characterEpoch, e1);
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
            characterId: 'firefly', characterEpoch: e1, revision: ffMem0.json.revision, data: ffMemData,
        });
        assert.equal(ffMemWrite.status, 200);

        // Verify disk isolation: legacy pet_memory.json untouched, isolated firefly file written
        const legacyOnDisk = JSON.parse(fs.readFileSync(path.join(dataRoot, 'pet_memory.json'), 'utf8'));
        assert.equal(legacyOnDisk.entries.length, 1);
        assert.equal(legacyOnDisk.entries[0].id, 'fx-legacy-1');
        const ffOnDisk = JSON.parse(fs.readFileSync(path.join(dataRoot, 'characters', 'firefly', 'pet_memory.json'), 'utf8'));
        assert.equal(ffOnDisk.entries.length, 1);
        assert.equal(ffOnDisk.entries[0].id, 'ff-mem-1');
        if (storageMode === 'sqlite') {
            assert.ok(fs.existsSync(path.join(dataRoot, 'bridge.sqlite')));
            assert.ok(fs.existsSync(path.join(dataRoot, 'characters', 'firefly', 'bridge.sqlite')));
        }

        // 7. Fast A -> B -> A switch (fuxuan -> firefly -> fuxuan) + stale epoch=e0 rejection
        const e2 = e1 + 1;
        const swFx = await request(port1, token, 'POST', '/v1/characters/select', { packId: 'fuxuan', origin: 'webview' });
        assert.equal(swFx.status, 200);
        assert.equal(swFx.json.characterEpoch, e2);
        const fxMem2 = await request(port1, token, 'GET', '/v1/memory');
        assert.deepEqual(fxMem2.json.entries.map(e => e.id), ['fx-legacy-1']);
        // Even though characterId is fuxuan again, epoch=e0 is stale against current epoch=e2!
        const staleEpochWrite = await request(port1, token, 'PUT', '/v1/runtime/memory', {
            characterId: 'fuxuan', characterEpoch: e0, revision: fxMem1.json.revision, data: legacyFuXuanMem,
        });
        assert.equal(staleEpochWrite.status, 409);
        const untagged = await request(port1, token, 'DELETE', '/v1/memory/fx-legacy-1', {
            revision: fxMem2.json.revision,
        });
        assert.equal(untagged.status, 409);

        // Replacing assets must never replace the case-insensitive characters/<id> data root.
        const mirror = path.join(dataRoot, 'characters', 'firefly', 'pet_memory.json');
        const saved = fs.readFileSync(mirror);
        const reinstall = await request(port1, token, 'POST', '/v1/characters/import', {
            manifest: ffManifest, packDir: extPackDir, strictAssets: true,
        });
        assert.equal(reinstall.status, 201);
        assert.deepEqual(fs.readFileSync(mirror), saved);
        // If opening the new role fails, the old writer, control and persistent selection must survive.
        const before = await request(port1, token, 'GET', '/v1/session');
        fs.writeFileSync(mirror, '{broken');
        try {
            const refused = await request(port1, token, 'POST', '/v1/characters/select', { packId: 'firefly' });
            assert.equal(refused.status, 503);
            assert.equal(fs.readFileSync(mirror, 'utf8'), '{broken');
            const after = await request(port1, token, 'GET', '/v1/session');
            assert.equal(after.json.activeCharacterId, 'fuxuan');
            assert.equal(after.json.control.epoch, before.json.control.epoch);
            assert.equal(after.json.characterEpoch, e2);
            assert.equal(JSON.parse(fs.readFileSync(path.join(dataRoot, 'active_character.json'))).activePackId, 'fuxuan');
            const stillActive = await request(port1, token, 'GET', '/v1/memory');
            assert.equal(stillActive.json.revision, fxMem2.json.revision);
        } finally {
            fs.writeFileSync(mirror, saved);
        }

        const e3 = e2 + 1;
        const swFf2 = await request(port1, token, 'POST', '/v1/characters/select', { packId: 'firefly', origin: 'webview' });
        assert.equal(swFf2.status, 200);
        assert.equal(swFf2.json.characterEpoch, e3);
        if (storageMode === 'sqlite') {
            assert.equal(swFf2.json.session.turns.length, 1);
            assert.equal(swFf2.json.session.turns[0].status, 'completed');
        }

        // Invalid switch must 404 and keep Firefly active
        const badSw = await request(port1, token, 'POST', '/v1/characters/select', { packId: 'no_such_role', origin: 'webview' });
        assert.equal(badSw.status, 404);

        // 8. Exit & Restart Recovery
        await stopBridge(bridge);
        bridge = null;

        const port2 = await freePort();
        bridge = startBridge(port2, token, dataRoot, runtimeDir, bridgeEnv);
        await waitForBridge(port2, token);

        const afterRestartChars = await request(port2, token, 'GET', '/v1/characters');
        assert.equal(afterRestartChars.json.activeCharacterId, 'firefly');
        const afterRestartSession = await request(port2, token, 'GET', '/v1/session');
        assert.equal(afterRestartSession.json.activeCharacterId, 'firefly');
        if (storageMode === 'sqlite') {
            assert.equal(afterRestartSession.json.turns.length, 1);
            assert.ok(afterRestartSession.json.turns[0].reply.includes('辛苦啦'));
        }
        const afterRestartMem = await request(port2, token, 'GET', '/v1/memory');
        assert.equal(afterRestartMem.json.characterId, 'firefly');
        assert.deepEqual(afterRestartMem.json.entries.map(e => e.id), ['ff-mem-1']);

        // 9. Verify offline bridge_memory_copy rollback works cleanly on Firefly role directory in sqlite mode
        if (storageMode === 'sqlite') {
            await stopBridge(bridge);
            bridge = null;
            const copyScript = path.join(REPO_ROOT, 'scripts', 'maintenance', 'bridge_memory_copy.mjs');
            const rollbackDir = path.join(tempRoot, 'firefly_rollback');
            execFileSync(process.execPath, [copyScript, 'rollback', path.join(dataRoot, 'characters', 'firefly'), rollbackDir, 'firefly_e2e', 'firefly'], { stdio: 'pipe' });
            const rolled = JSON.parse(fs.readFileSync(path.join(rollbackDir, 'pet_memory.json'), 'utf8'));
            assert.equal(rolled.entries[0].id, 'ff-mem-1');
        }

        console.log(`[PASS] Firefly E2E (${storageMode}): external multi-asset import + rollback, A->B->A + epoch-409, standalone portable startup, restart recovery`);
    } finally {
        await stopBridge(bridge);
        fs.rmSync(tempRoot, { recursive: true, force: true });
    }
}

async function main() {
    await runMode('json');
    await runMode('sqlite');
}

main().catch(err => {
    console.error('[FAIL] Firefly E2E:', err);
    process.exit(1);
});
