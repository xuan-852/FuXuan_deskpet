"use strict";

const { test } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");

const {
  ARTIFACT_STORE_VERSION,
  QUOTAS,
  ArtifactStore,
  ArtifactStoreError,
  replayEntries,
  createArtifactStore,
} = require("../../../code/desktop_unity/reading/starmaking/artifact-store.cjs");
const {
  LIGHTCRAFT_SCHEMA_VERSION,
  computeGeometrySignature,
  createHistory,
  commitPatch,
} = require("../../../code/desktop_unity/reading/starmaking/lightcraft-schema.cjs");

function teapot(label = "偏轴茶壶", hue = 28) {
  return {
    schemaVersion: LIGHTCRAFT_SCHEMA_VERSION,
    revision: 0,
    label,
    origin: "author",
    hue,
    accent: 46,
    seed: 103,
    parts: [
      { id: "body", label: "壶身", shape: "sphere", localPos: [0, 0, 0], localScale: [0.46, 0.36, 0.46], hue },
      { id: "lid", label: "壶盖", shape: "hemisphere", parentId: "body", localPos: [0, 0.18, 0], localScale: [0.26, 0.1, 0.26], hue: 46 },
    ],
    relations: [],
  };
}

function patchHue(hue, label) {
  return {
    schemaVersion: LIGHTCRAFT_SCHEMA_VERSION,
    baseRevision: 0,
    origin: "user",
    reason: label,
    ops: [{ op: "set_meta", set: { hue, label } }],
  };
}

function makeTempRoot(t) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "fx-c04-test-"));
  t.after(() => {
    try { fs.rmSync(root, { recursive: true, force: true }); } catch (_err) { /* ignore */ }
  });
  return root;
}

function listAllFiles(dir) {
  const out = [];
  if (!fs.existsSync(dir)) return out;
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, entry.name);
    if (entry.isDirectory()) out.push(...listAllFiles(p));
    else out.push(p);
  }
  return out.sort();
}

function snapshotDiskTree(dir) {
  const map = {};
  for (const f of listAllFiles(dir)) {
    map[path.relative(dir, f)] = fs.readFileSync(f, "utf8");
  }
  return map;
}

function assertCode(expectedCode) {
  return (err) => {
    assert.ok(err instanceof ArtifactStoreError, `expected ArtifactStoreError, got ${err}`);
    assert.equal(err.code, expectedCode);
    return true;
  };
}

test("dataDir safety rejects missing, root, repo, and production memory paths without creating anything", () => {
  assert.throws(() => new ArtifactStore({}), assertCode("DATA_DIR_REQUIRED"));
  assert.throws(() => createArtifactStore({ dataDir: "   " }), assertCode("DATA_DIR_REQUIRED"));

  const localAppData = process.env.LOCALAPPDATA || "C:\\Users\\test\\AppData\\Local";
  const fakeProdEnv = { LOCALAPPDATA: localAppData, FU_XUAN_DATA: "E:\\prod-memory" };
  for (const bad of [
    "D:\\DesktopPetData",
    path.join("D:\\DesktopPetData", "starmaking"),
    path.join(localAppData, "FuXuan", "DesktopPetData"),
    path.resolve(__dirname, "../../../code/desktop_unity/reading/starmaking/c04-tmp"),
    path.resolve(__dirname, "../../.."),
    path.parse(os.tmpdir()).root,
  ]) {
    assert.throws(() => new ArtifactStore({ dataDir: bad }), assertCode("UNSAFE_DATA_DIR"), `should reject ${bad}`);
  }
  assert.throws(() => new ArtifactStore({ dataDir: "E:\\prod-memory\\sub", env: fakeProdEnv }), assertCode("UNSAFE_DATA_DIR"));
});

test("unauthorized saves never touch disk: no dirs before grant, byte-identical tree after denials", (t) => {
  const root = makeTempRoot(t);
  const dataDir = path.join(root, "shelf");
  const store = new ArtifactStore({ dataDir });

  assert.throws(() => store.put({ artifactId: "art-1", structure: teapot() }), assertCode("CONSENT_REQUIRED"));
  assert.equal(fs.existsSync(dataDir), false, "dataDir must not even be created without a grant");

  const grant = store.issueGrant({ artifactId: "art-1" });
  const otherGrant = store.issueGrant({ artifactId: "art-2" });
  const afterGrant = snapshotDiskTree(dataDir);
  assert.ok(Object.keys(afterGrant).length > 0);

  // Wrong token / wrong grantId / cross-artifact grant / null token
  for (const badGrant of [
    { grantId: grant.grantId, token: "forged-token" },
    { grantId: "g-missing", token: grant.token },
    { grantId: grant.grantId, token: null },
  ]) {
    assert.throws(() => store.put({ artifactId: "art-1", structure: teapot(), grant: badGrant }), assertCode("CONSENT_INVALID"));
  }
  assert.throws(() => store.put({ artifactId: "art-1", structure: teapot(), grant: otherGrant }), assertCode("CONSENT_INVALID"));
  assert.deepEqual(snapshotDiskTree(dataDir), afterGrant, "rejected grants must not change any byte on disk");

  // Valid grant + unsafe/invalid C01 structure: rejected before touching disk
  for (const badStructure of [
    { ...teapot(), script: "alert(1)" },
    { ...teapot(), hue: 9999 },
    { ...teapot(), parts: [] },
    teapot("https://evil.example/x"),
  ]) {
    assert.throws(() => store.put({ artifactId: "art-1", structure: badStructure, grant }));
  }
  assert.deepEqual(snapshotDiskTree(dataDir), afterGrant);
  assert.equal(fs.existsSync(path.join(dataDir, "artifacts")), false, "artifacts dir must stay absent after denials");

  // Source metadata cannot smuggle URLs, paths, or raw scripts
  assert.throws(() => store.put({
    artifactId: "art-1",
    structure: teapot(),
    grant,
    source: { kind: "user", label: "https://example.com/private" },
  }), assertCode("UNSAFE_TEXT"));
  assert.deepEqual(snapshotDiskTree(dataDir), afterGrant);
});

test("expired and revoked grants fail without writes, including across store instances", (t) => {
  const root = makeTempRoot(t);
  const dataDir = path.join(root, "shelf");
  let now = 1_700_000_000_000;
  const clock = () => now;
  const store = new ArtifactStore({ dataDir, clock });
  const grant = store.issueGrant({ artifactId: "art-1", ttlMs: 1000 });

  now += 1001;
  assert.throws(() => store.put({ artifactId: "art-1", structure: teapot(), grant }), assertCode("CONSENT_EXPIRED"));
  assert.equal(fs.existsSync(path.join(dataDir, "artifacts")), false);

  const fresh = store.issueGrant({ artifactId: "art-1", ttlMs: 60000 });
  store.put({ artifactId: "art-1", structure: teapot(), grant: fresh });
  assert.equal(store.revokeGrant(fresh.grantId), true);
  const before = snapshotDiskTree(dataDir);

  const otherInstance = ArtifactStore.open({ dataDir, clock });
  assert.throws(() => otherInstance.put({ artifactId: "art-1", structure: teapot(), grant: fresh }), assertCode("CONSENT_INVALID"));
  assert.deepEqual(snapshotDiskTree(dataDir), before);
});

test("authorized versions, provenance, optimistic concurrency, deep-clone isolation and disk boundary", (t) => {
  const root = makeTempRoot(t);
  const dataDir = path.join(root, "shelf");
  const store = new ArtifactStore({ dataDir });
  const grant = store.issueGrant({ artifactId: "art-1", grantedBy: "user" });

  const r1 = store.put({
    artifactId: "art-1",
    structure: teapot("茶壶初稿", 28),
    grant,
    source: { kind: "user", label: "用户批准初稿", controlEpoch: 3 },
    expectedVersion: 0,
  });
  assert.deepEqual({ ...r1 }, { artifactId: "art-1", generation: 1, version: 1 });

  const v2Struct = { ...teapot("茶壶微调", 42), revision: 1 };
  const r2 = store.put({
    artifactId: "art-1",
    structure: v2Struct,
    grant,
    source: { kind: "model", label: "模型第二稿", taskId: "task_01", revision: 7 },
    expectedVersion: 1,
  });
  assert.equal(r2.version, 2);
  assert.equal(r2.generation, 1);

  const beforeConflict = snapshotDiskTree(dataDir);
  assert.throws(() => store.put({ artifactId: "art-1", structure: teapot("旧回包"), grant, expectedVersion: 1 }), assertCode("VERSION_CONFLICT"));
  assert.deepEqual(snapshotDiskTree(dataDir), beforeConflict, "version conflict must not overwrite disk");

  const gotLatest = store.get("art-1");
  const gotV1 = store.get("art-1", { version: 1 });
  assert.equal(gotLatest.version, 2);
  assert.equal(gotLatest.source.label, "模型第二稿");
  assert.equal(gotLatest.source.revision, 7);
  assert.equal(gotV1.structure.label, "茶壶初稿");
  assert.equal(gotV1.signature, computeGeometrySignature(teapot("茶壶初稿", 28)));
  assert.notEqual(gotLatest.signature, gotV1.signature);

  // Mutating returned snapshot must never mutate cache or disk
  gotLatest.structure.parts[0].localScale[0] = 1.4;
  gotLatest.source.label = "被篡改";
  assert.equal(store.get("art-1").structure.parts[0].localScale[0], 0.46);
  assert.equal(store.get("art-1").source.label, "模型第二稿");

  // Version metadata listing + version cap
  for (let i = 0; i < 10; i += 1) {
    store.put({ artifactId: "art-1", structure: teapot(`第${i}稿`, 30 + i), grant });
  }
  const versions = store.listVersions("art-1");
  assert.equal(versions.length, QUOTAS.MAX_VERSIONS_PER_ARTIFACT);
  assert.equal(versions.at(-1).version, 12);

  // Every byte created under temp root lives strictly inside dataDir
  for (const f of listAllFiles(root)) {
    assert.ok(f.startsWith(dataDir + path.sep), `unexpected write outside dataDir: ${f}`);
  }
});

test("C01 history input persists its validated current structure and undo lineage", (t) => {
  const root = makeTempRoot(t);
  const store = new ArtifactStore({ dataDir: path.join(root, "shelf") });
  const grant = store.issueGrant({ artifactId: "tea-h" });
  let hist = createHistory(teapot("基态", 10));
  const p = { ...patchHue(99, "改色"), baseRevision: hist.current.revision };
  hist = commitPatch(hist, p);

  const ref = store.put({ artifactId: "tea-h", history: hist, grant, source: { kind: "session", label: "会话结晶" } });
  const got = store.get(ref);
  assert.equal(got.structure.revision, hist.current.revision);
  assert.equal(got.structure.hue, 99);
  assert.equal(got.source.kind, "session");
});

test("revoke blocks cache, replay and old handles/refs, purges disk payloads, and survives same-id recreation", (t) => {
  const root = makeTempRoot(t);
  const dataDir = path.join(root, "shelf");
  const store = new ArtifactStore({ dataDir });
  const grant = store.issueGrant({ artifactId: "tea-r" });

  store.put({ artifactId: "tea-r", structure: teapot("陀螺初版", 120), grant, source: { label: "来源标记甲" } });
  const refV1 = store.put({ artifactId: "tea-r", structure: teapot("陀螺终版", 222), grant, source: { label: "来源标记乙" } });
  const sigV2 = store.get("tea-r").signature;

  // Warm cache and acquire bound handles + old snapshots BEFORE revoke
  assert.ok(store.get("tea-r"));
  assert.ok(store.get("tea-r", { version: 1 }));
  store.list();
  const boundV1 = store.openHandle(refV1);
  const boundLatest = store.openHandle("tea-r");
  const oldSnapshot = store.get("tea-r");

  // Capture adversarial un-compacted journal copy from disk before compaction
  const journalPath = path.join(dataDir, "journal", "replay.jsonl");
  const rawBefore = fs.readFileSync(journalPath, "utf8");
  assert.ok(rawBefore.includes("陀螺终版"));
  const preRevokeEntries = rawBefore.trim().split(/\r?\n/).map((l) => JSON.parse(l));

  assert.equal(store.revoke("tea-r", { reason: "user-withdraw" }), true);

  // 1) Cache + reads + old refs blocked
  assert.equal(store.get("tea-r"), null);
  assert.equal(store.get("tea-r", { version: 1 }), null);
  assert.equal(store.get(refV1), null);
  assert.equal(store.get(oldSnapshot), null);
  assert.equal(boundV1.get(), null);
  assert.equal(boundLatest.get(), null);
  assert.equal(boundV1.isValid(), false);
  assert.deepEqual(store.listVersions("tea-r"), []);
  assert.deepEqual(store.list(), []);

  // 2) Replay blocked — both compacted on-disk journal AND pre-revoke raw log copy
  assert.deepEqual(store.replayJournal(), {});
  assert.deepEqual(replayEntries(preRevokeEntries, store.getTombstones()), {});

  // 3) No recoverable payload on disk in any file (artifacts, journal, tombstones, grants)
  assert.deepEqual(fs.readdirSync(path.join(dataDir, "artifacts")), []);
  for (const f of listAllFiles(dataDir)) {
    const content = fs.readFileSync(f, "utf8");
    assert.ok(!content.includes("陀螺"), `payload label leaked in ${f}`);
    assert.ok(!content.includes("来源标记"), `source label leaked in ${f}`);
    assert.ok(!content.includes(sigV2), `geometry signature leaked in ${f}`);
  }

  // 4) Old grant was invalidated by revoke
  assert.throws(() => store.put({ artifactId: "tea-r", structure: teapot("偷渡"), grant }), assertCode("CONSENT_INVALID"));

  // 5) Re-create under fresh grant with SAME artifactId: old generation refs remain dead
  const grant2 = store.issueGrant({ artifactId: "tea-r" });
  const refNew = store.put({ artifactId: "tea-r", structure: teapot("新世代壶", 50), grant: grant2 });
  assert.equal(refNew.generation, 2);
  assert.equal(refNew.version, 1);
  assert.equal(store.get(refV1), null, "old generation ref must not read new generation");
  assert.equal(boundV1.get(), null, "pre-revoke bound handle stays invalid after recreation");
  assert.equal(boundLatest.get(), null, "pre-revoke latest handle stays invalid after recreation");
  assert.deepEqual(replayEntries(preRevokeEntries, store.getTombstones()), {});
  assert.equal(store.listVersions("tea-r").length, 1);
  assert.equal(store.get("tea-r").structure.label, "新世代壶");
});

test("delete purges payloads and cross-instance caches cannot serve deleted artifacts", (t) => {
  const root = makeTempRoot(t);
  const dataDir = path.join(root, "shelf");
  const store1 = new ArtifactStore({ dataDir });
  const store2 = new ArtifactStore({ dataDir });
  const grant = store1.issueGrant({ artifactId: "tea-del" });

  store1.put({ artifactId: "tea-del", structure: teapot("独占缓存标记", 77), grant, source: { label: "缓存源乙" } });
  const oldRef = store1.get("tea-del");
  const handle = store1.openHandle("tea-del");
  // Warm store1's cache
  assert.ok(store1.get("tea-del"));

  // Delete from a DIFFERENT instance — store1's warm cache must not resurrect it
  assert.equal(store2.delete("tea-del", { reason: "hard-delete" }), true);
  assert.equal(store1.get("tea-del"), null);
  assert.equal(store1.get(oldRef), null);
  assert.equal(handle.get(), null);
  assert.deepEqual(store1.replayJournal(), {});

  for (const f of listAllFiles(dataDir)) {
    const content = fs.readFileSync(f, "utf8");
    assert.ok(!content.includes("独占缓存标记"), `deleted label still on disk in ${f}`);
    assert.ok(!content.includes("缓存源乙"));
  }
});

test("reopen restores only approved live versions and keeps tombstones authoritative", (t) => {
  const root = makeTempRoot(t);
  const dataDir = path.join(root, "shelf");
  let now = 1_700_000_100_000;
  const clock = () => now;
  const store = new ArtifactStore({ dataDir, clock });
  const gA = store.issueGrant({ artifactId: "keep-a" });
  const gB = store.issueGrant({ artifactId: "drop-b" });

  store.put({ artifactId: "keep-a", structure: teapot("保留一号", 11), grant: gA, source: { label: "第一来源" } });
  now += 50;
  store.put({ artifactId: "keep-a", structure: teapot("保留二号", 12), grant: gA, source: { label: "第二来源" } });
  store.put({ artifactId: "drop-b", structure: teapot("撤回物丙", 13), grant: gB });
  const refB = store.get("drop-b");
  store.revoke("drop-b");

  const reopened = store.reopen();
  assert.equal(reopened.get("keep-a").version, 2);
  assert.equal(reopened.get("keep-a").structure.label, "保留二号");
  assert.equal(reopened.get("keep-a").source.label, "第二来源");
  assert.equal(reopened.get("keep-a", { version: 1 }).source.label, "第一来源");
  assert.equal(reopened.listVersions("keep-a").length, 2);
  assert.deepEqual(reopened.list().map((x) => x.artifactId), ["keep-a"]);

  assert.equal(reopened.get("drop-b"), null);
  assert.equal(reopened.get(refB), null);
  assert.equal(reopened.openHandle(refB).get(), null);
  const replayed = reopened.replayJournal();
  assert.deepEqual(Object.keys(replayed), ["keep-a"]);
  assert.equal(replayed["keep-a"].versions.length, 2);
  assert.equal(replayed["keep-a"].currentVersion, 2);

  // Live instance still rejects old generation ref via reopened writes
  const gA2 = store.issueGrant({ artifactId: "keep-a" });
  reopened.put({ artifactId: "keep-a", structure: teapot("保留三号", 14), grant: gA2 });
  assert.equal(store.get("keep-a").version, 3);
  assert.equal(reopened.get(refB), null);
});

test("replayJournal reconstructs exact active version signatures matching live store", (t) => {
  const root = makeTempRoot(t);
  const store = new ArtifactStore({ dataDir: path.join(root, "shelf") });
  for (const id of ["alpha", "beta", "gamma"]) {
    const grant = store.issueGrant({ artifactId: id });
    for (let v = 1; v <= 4; v += 1) {
      store.put({ artifactId: id, structure: teapot(`${id}-v${v}`, 20 + v), grant });
    }
  }
  store.delete("beta");

  const replayed = store.replayJournal();
  assert.deepEqual(Object.keys(replayed).sort(), ["alpha", "gamma"]);
  for (const item of store.list()) {
    const live = store.get(item.artifactId);
    assert.equal(replayed[item.artifactId].generation, live.generation);
    assert.equal(replayed[item.artifactId].currentVersion, live.version);
    for (const meta of store.listVersions(item.artifactId)) {
      const rVer = replayed[item.artifactId].versions.find((x) => x.version === meta.version);
      assert.ok(rVer, `missing replayed version ${meta.version}`);
      assert.equal(rVer.signature, meta.signature);
    }
  }
  assert.equal(ARTIFACT_STORE_VERSION, "fx.starmaking.artifact-store.v1");
});
