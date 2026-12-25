"use strict";

// C04 "经允许带回书阁" — bounded, consent-gated persistence for C01 Lightcraft artifacts.
// Pure local module: never fetches, spawns, or touches Bridge/production memory.
// Security invariants:
// 1) No consent -> zero disk writes (directories are created lazily on authorized writes only).
// 2) Revoke/delete blocks three recovery channels: memory/disk cache, journal replay, and old handles/refs.
//    Revoke is fail-closed: tombstone generation is persisted FIRST, then journal payloads and files are purged.
// 3) Generation numbers never reset per artifactId; pre-revoke handles stay invalid even after re-creation.

const fs = require("node:fs");
const path = require("node:path");
const crypto = require("node:crypto");
const { assertSafeString } = require("./schema.cjs");
const {
  validateStructure,
  validateHistory,
  computeGeometrySignature,
} = require("./lightcraft-schema.cjs");

const ARTIFACT_STORE_VERSION = "fx.starmaking.artifact-store.v1";

const QUOTAS = Object.freeze({
  MAX_ID_LEN: 32,
  MAX_LABEL_LEN: 48,
  MAX_SOURCE_KIND_LEN: 16,
  MAX_REASON_LEN: 80,
  MAX_GRANTED_BY_LEN: 48,
  MAX_ACTIVE_ARTIFACTS: 64,
  MAX_VERSIONS_PER_ARTIFACT: 8,
  MAX_TOMBSTONES: 1024,
  MIN_GRANT_TTL_MS: 1,
  MAX_GRANT_TTL_MS: 24 * 60 * 60 * 1000,
  DEFAULT_GRANT_TTL_MS: 60 * 60 * 1000,
  GRANT_SCOPE: "artifact:persist",
});

const SOURCE_KINDS = Object.freeze(["user", "model", "session", "bridge", "import"]);

const ID_RX = /^[A-Za-z0-9_-]{1,32}$/;

class ArtifactStoreError extends Error {
  constructor(code, message) {
    super(message);
    this.name = "ArtifactStoreError";
    this.code = code;
  }
}

function fail(code, message) {
  throw new ArtifactStoreError(code, message);
}

function isPlainObject(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function hashToken(token) {
  return crypto.createHash("sha256").update(String(token), "utf8").digest("hex");
}

function tokenMatches(expectedHash, presentedToken) {
  if (typeof presentedToken !== "string" || presentedToken.length === 0) return false;
  const actual = Buffer.from(hashToken(presentedToken), "utf8");
  const expected = Buffer.from(String(expectedHash || ""), "utf8");
  return actual.length === expected.length && crypto.timingSafeEqual(actual, expected);
}

function assertArtifactId(value) {
  if (typeof value !== "string" || !ID_RX.test(value)) {
    fail("INVALID_ID", `artifactId must match ${ID_RX.source}.`);
  }
  return value;
}

function assertSafeText(value, fieldName, maxLen, allowEmpty = false) {
  try {
    return assertSafeString(value, fieldName, maxLen, allowEmpty);
  } catch (err) {
    fail("UNSAFE_TEXT", `${fieldName}: ${err && err.message ? err.message : String(err)}`);
  }
}

function isPathInsideOrEqual(child, parent) {
  const c = path.resolve(child).toLowerCase();
  const p = path.resolve(parent).toLowerCase();
  return c === p || c.startsWith(p.endsWith(path.sep) ? p : p + path.sep);
}

function assertSafeDataDir(dataDir, env = process.env) {
  if (typeof dataDir !== "string" || dataDir.trim() === "") {
    fail("DATA_DIR_REQUIRED", "An explicit isolated dataDir is required; there is no default memory path.");
  }
  const resolved = path.resolve(dataDir);
  if (path.parse(resolved).root === resolved) {
    fail("UNSAFE_DATA_DIR", "Refusing drive or filesystem root as dataDir.");
  }
  const repoRoot = path.resolve(__dirname, "..", "..", "..", "..");
  const forbiddenRoots = [repoRoot, "D:\\DesktopPetData"];
  for (const envKey of ["LOCALAPPDATA", "APPDATA"]) {
    if (typeof env[envKey] === "string" && env[envKey].trim() !== "") {
      forbiddenRoots.push(path.join(env[envKey], "FuXuan"));
    }
  }
  if (typeof env.FU_XUAN_DATA === "string" && env.FU_XUAN_DATA.trim() !== "") {
    forbiddenRoots.push(env.FU_XUAN_DATA);
  }
  for (const root of forbiddenRoots) {
    if (isPathInsideOrEqual(resolved, root)) {
      fail("UNSAFE_DATA_DIR", `dataDir overlaps protected workspace or production data root: ${root}`);
    }
  }
  return resolved;
}

function normalizeSource(raw) {
  if (raw === undefined || raw === null) {
    return Object.freeze({ kind: "user", label: "" });
  }
  if (!isPlainObject(raw)) fail("INVALID_SOURCE", "source must be a plain object.");
  const kind = raw.kind === undefined ? "user" : raw.kind;
  if (typeof kind !== "string" || !SOURCE_KINDS.includes(kind)) {
    fail("INVALID_SOURCE", `source.kind must be one of ${SOURCE_KINDS.join(", ")}.`);
  }
  const out = {
    kind,
    label: raw.label === undefined ? "" : assertSafeText(raw.label, "source.label", QUOTAS.MAX_LABEL_LEN, true),
  };
  if (raw.taskId !== undefined && raw.taskId !== null && raw.taskId !== "") {
    out.taskId = assertArtifactId(raw.taskId);
  }
  if (raw.controlEpoch !== undefined) {
    if (!Number.isInteger(raw.controlEpoch) || raw.controlEpoch < 0) {
      fail("INVALID_SOURCE", "source.controlEpoch must be a non-negative integer.");
    }
    out.controlEpoch = raw.controlEpoch;
  }
  if (raw.revision !== undefined) {
    if (!Number.isInteger(raw.revision) || raw.revision < 0) {
      fail("INVALID_SOURCE", "source.revision must be a non-negative integer.");
    }
    out.revision = raw.revision;
  }
  return Object.freeze(out);
}

function normalizeTombstoneMap(tombstones) {
  if (!tombstones) return {};
  if (tombstones.tombstones && isPlainObject(tombstones.tombstones)) return tombstones.tombstones;
  return tombstones;
}

// Pure replay helper: folds journal entries while refusing anything covered by a retirement tombstone
// (entry.generation <= tombstone.generation). Even un-compacted pre-revoke logs cannot resurrect retired data.
function replayEntries(entries, tombstones) {
  const tombMap = normalizeTombstoneMap(tombstones);
  const grouped = new Map();
  if (!Array.isArray(entries)) return {};
  for (const entry of entries) {
    if (!isPlainObject(entry) || entry.type !== "version") continue;
    const id = entry.artifactId;
    if (typeof id !== "string" || !ID_RX.test(id)) continue;
    if (!Number.isInteger(entry.generation) || entry.generation < 1) continue;
    const tomb = tombMap[id];
    if (tomb && entry.generation <= tomb.generation) continue;
    let structure;
    try {
      structure = validateStructure(entry.structure);
    } catch (_err) {
      continue;
    }
    const existing = grouped.get(id);
    if (existing && existing.generation !== entry.generation) {
      // Only the highest live generation can be active.
      if (entry.generation < existing.generation) continue;
      grouped.delete(id);
    }
    const cur = grouped.get(id) || { artifactId: id, generation: entry.generation, versions: [] };
    const version = Number.isInteger(entry.version) && entry.version >= 1 ? entry.version : cur.versions.length + 1;
    const clean = {
      version,
      structure,
      signature: typeof entry.signature === "string" ? entry.signature : computeGeometrySignature(structure),
      source: normalizeSource(entry.source),
      grantId: typeof entry.grantId === "string" ? entry.grantId : "",
      savedAt: Number.isInteger(entry.savedAt) ? entry.savedAt : 0,
    };
    const idx = cur.versions.findIndex((v) => v.version === version);
    if (idx >= 0) cur.versions[idx] = clean;
    else cur.versions.push(clean);
    grouped.set(id, cur);
  }
  const out = {};
  for (const [id, cur] of grouped.entries()) {
    const tomb = tombMap[id];
    if (tomb && cur.generation <= tomb.generation) continue;
    cur.versions.sort((a, b) => a.version - b.version);
    while (cur.versions.length > QUOTAS.MAX_VERSIONS_PER_ARTIFACT) cur.versions.shift();
    if (cur.versions.length === 0) continue;
    cur.currentVersion = cur.versions[cur.versions.length - 1].version;
    out[id] = cur;
  }
  return out;
}

function atomicWriteFileSync(filePath, content) {
  const tmp = `${filePath}.tmp-${process.pid}-${crypto.randomBytes(4).toString("hex")}`;
  try {
    fs.writeFileSync(tmp, content, { encoding: "utf8", flag: "wx" });
    fs.renameSync(tmp, filePath);
  } finally {
    if (fs.existsSync(tmp)) {
      try { fs.unlinkSync(tmp); } catch (_err) { /* best effort */ }
    }
  }
}

function safeUnlink(filePath) {
  try {
    fs.unlinkSync(filePath);
  } catch (err) {
    if (!err || err.code !== "ENOENT") throw err;
  }
}

function readJsonFile(filePath, fallback) {
  let text;
  try {
    text = fs.readFileSync(filePath, "utf8");
  } catch (err) {
    if (err && err.code === "ENOENT") return fallback;
    throw err;
  }
  try {
    const parsed = JSON.parse(text);
    return isPlainObject(parsed) ? parsed : fallback;
  } catch (_err) {
    return fallback;
  }
}

function artifactFileName(artifactId) {
  return `${hashToken(artifactId).slice(0, 32)}.json`;
}

function parseJournalText(text) {
  const entries = [];
  for (const line of String(text || "").split(/\r?\n/)) {
    if (!line.trim()) continue;
    try {
      entries.push(JSON.parse(line));
    } catch (_err) {
      // Ignore malformed trailing line; replayEntries also validates each event.
    }
  }
  return entries;
}

class ArtifactStore {
  constructor(options = {}) {
    if (!isPlainObject(options)) fail("INVALID_OPTIONS", "options must be a plain object.");
    const env = options.env || process.env;
    this._customEnv = options.env;
    this.dataDir = assertSafeDataDir(options.dataDir, env);
    this.clock = typeof options.clock === "function" ? options.clock : () => Date.now();
    this.artifactsDir = path.join(this.dataDir, "artifacts");
    this.journalDir = path.join(this.dataDir, "journal");
    this.journalFile = path.join(this.journalDir, "replay.jsonl");
    this.tombstonesFile = path.join(this.dataDir, "tombstones.json");
    this.grantsFile = path.join(this.dataDir, "consent-grants.json");
    this._cache = new Map(); // artifactId -> { mtimeMs, size, generation, data }
    this._tombstones = {};
    this._generations = {};
    this._tombstoneStamp = null;
    this._refreshTombstones();
  }

  static open(options) {
    return new ArtifactStore(options);
  }

  reopen() {
    const opts = { dataDir: this.dataDir, clock: this.clock };
    if (this._customEnv) opts.env = this._customEnv;
    return new ArtifactStore(opts);
  }

  _now() {
    const value = this.clock();
    if (!Number.isFinite(value)) fail("INVALID_CLOCK", "clock() must return a finite timestamp.");
    return Math.floor(value);
  }

  _artifactPath(artifactId) {
    const p = path.resolve(this.artifactsDir, artifactFileName(artifactId));
    if (!isPathInsideOrEqual(p, this.artifactsDir) || p === path.resolve(this.artifactsDir)) {
      fail("INVALID_ID", "Resolved artifact path escapes artifacts directory.");
    }
    return p;
  }

  _ensureDataDir() {
    fs.mkdirSync(this.dataDir, { recursive: true });
  }

  _ensureDirs() {
    fs.mkdirSync(this.artifactsDir, { recursive: true });
    fs.mkdirSync(this.journalDir, { recursive: true });
  }

  _refreshTombstones(force = false) {
    let stamp = "missing";
    try {
      const st = fs.statSync(this.tombstonesFile);
      stamp = `${st.mtimeMs}:${st.size}:${st.ctimeMs}:${st.ino}`;
    } catch (_err) {
      stamp = "missing";
    }
    if (!force && stamp === this._tombstoneStamp) return;
    this._tombstoneStamp = stamp;
    const raw = readJsonFile(this.tombstonesFile, {});
    this._tombstones = isPlainObject(raw.tombstones) ? raw.tombstones : {};
    this._generations = isPlainObject(raw.generations) ? raw.generations : {};
  }

  _writeTombstones() {
    const payload = {
      schemaVersion: ARTIFACT_STORE_VERSION,
      generations: this._generations,
      tombstones: this._tombstones,
    };
    atomicWriteFileSync(this.tombstonesFile, JSON.stringify(payload, null, 2));
    const st = fs.statSync(this.tombstonesFile);
    this._tombstoneStamp = `${st.mtimeMs}:${st.size}:${st.ctimeMs}:${st.ino}`;
  }

  _readGrantsFromDisk() {
    const raw = readJsonFile(this.grantsFile, {});
    return isPlainObject(raw.grants) ? raw.grants : {};
  }

  _writeGrants(grants) {
    const payload = { schemaVersion: ARTIFACT_STORE_VERSION, grants };
    atomicWriteFileSync(this.grantsFile, JSON.stringify(payload, null, 2));
  }

  _readArtifactFromDisk(artifactId) {
    const filePath = this._artifactPath(artifactId);
    let st;
    try {
      st = fs.statSync(filePath);
    } catch (_err) {
      this._cache.delete(artifactId);
      return null;
    }
    const cached = this._cache.get(artifactId);
    if (cached && cached.mtimeMs === st.mtimeMs && cached.size === st.size) {
      return cached.data;
    }
    const raw = readJsonFile(filePath, null);
    if (!raw || raw.schemaVersion !== ARTIFACT_STORE_VERSION || raw.artifactId !== artifactId ||
        !Number.isInteger(raw.generation) || !Array.isArray(raw.versions) || raw.versions.length === 0) {
      this._cache.delete(artifactId);
      return null;
    }
    const versions = [];
    for (const v of raw.versions) {
      try {
        const structure = validateStructure(v.structure);
        versions.push({
          version: v.version,
          structure,
          signature: computeGeometrySignature(structure),
          source: normalizeSource(v.source),
          grantId: String(v.grantId || ""),
          savedAt: Number.isInteger(v.savedAt) ? v.savedAt : 0,
        });
      } catch (_err) {
        // Skip corrupted snapshot; never serve unvalidated structure.
      }
    }
    versions.sort((a, b) => a.version - b.version);
    if (versions.length === 0) {
      this._cache.delete(artifactId);
      return null;
    }
    const data = {
      schemaVersion: ARTIFACT_STORE_VERSION,
      artifactId,
      generation: raw.generation,
      currentVersion: versions[versions.length - 1].version,
      versions,
    };
    this._cache.set(artifactId, { mtimeMs: st.mtimeMs, size: st.size, generation: data.generation, data });
    return data;
  }

  _isRetired(artifactId, generation) {
    const tomb = this._tombstones[artifactId];
    return Boolean(tomb && Number.isInteger(tomb.generation) && generation <= tomb.generation);
  }

  _verifyConsent(artifactId, grant) {
    if (!grant || (typeof grant !== "object" && typeof grant !== "string")) {
      fail("CONSENT_REQUIRED", "Explicit consent grant { grantId, token } is required.");
    }
    const grants = this._readGrantsFromDisk();
    const now = this._now();
    let found = null;
    if (typeof grant === "string") {
      for (const g of Object.values(grants)) {
        if (g.artifactId === artifactId && tokenMatches(g.tokenHash, grant)) {
          found = g;
          break;
        }
      }
    } else if (typeof grant.grantId === "string") {
      const g = grants[grant.grantId];
      if (g && tokenMatches(g.tokenHash, grant.token)) found = g;
    }
    if (!found) {
      fail("CONSENT_INVALID", "Consent grant is unknown, revoked, or token mismatch.");
    }
    if (found.artifactId !== artifactId) {
      fail("CONSENT_INVALID", "Consent grant was issued for a different artifactId.");
    }
    if (found.scope !== QUOTAS.GRANT_SCOPE) {
      fail("CONSENT_INVALID", "Consent grant scope does not allow artifact persistence.");
    }
    if (!(found.expiresAt > now)) {
      fail("CONSENT_EXPIRED", "Consent grant has expired.");
    }
    return found;
  }

  // Issues a persist-only grant. Raw token is returned once to the caller; only its SHA-256 hash touches disk.
  issueGrant({ artifactId, grantedBy = "user", ttlMs = QUOTAS.DEFAULT_GRANT_TTL_MS, scope = QUOTAS.GRANT_SCOPE } = {}) {
    assertArtifactId(artifactId);
    const cleanBy = assertSafeText(grantedBy, "grantedBy", QUOTAS.MAX_GRANTED_BY_LEN, false);
    if (scope !== QUOTAS.GRANT_SCOPE) {
      fail("INVALID_GRANT_SCOPE", `Only scope "${QUOTAS.GRANT_SCOPE}" can be issued by this store.`);
    }
    if (!Number.isInteger(ttlMs) || ttlMs < QUOTAS.MIN_GRANT_TTL_MS || ttlMs > QUOTAS.MAX_GRANT_TTL_MS) {
      fail("INVALID_GRANT_TTL", `ttlMs must be an integer in [${QUOTAS.MIN_GRANT_TTL_MS}, ${QUOTAS.MAX_GRANT_TTL_MS}].`);
    }
    this._refreshTombstones(true);
    this._ensureDataDir();
    const grants = this._readGrantsFromDisk();
    const now = this._now();
    const grantId = `g-${crypto.randomBytes(12).toString("hex")}`;
    const token = crypto.randomBytes(24).toString("hex");
    grants[grantId] = {
      grantId,
      tokenHash: hashToken(token),
      artifactId,
      scope,
      grantedBy: cleanBy,
      issuedAt: now,
      expiresAt: now + ttlMs,
    };
    this._writeGrants(grants);
    return { grantId, token, artifactId, scope, expiresAt: now + ttlMs };
  }

  revokeGrant(grantId) {
    if (typeof grantId !== "string" || !grantId) return false;
    this._refreshTombstones(true);
    const grants = this._readGrantsFromDisk();
    if (!Object.prototype.hasOwnProperty.call(grants, grantId)) return false;
    delete grants[grantId];
    this._writeGrants(grants);
    return true;
  }

  // Saves a C01-validated structure (or history.current) with provenance under a valid grant.
  // Returns a reference handle { artifactId, generation, version } — never returns cached internal refs.
  put(options = {}) {
    if (!isPlainObject(options)) fail("INVALID_OPTIONS", "put options must be a plain object.");
    const artifactId = assertArtifactId(options.artifactId);
    // 1) Pure validation BEFORE any filesystem write or directory creation.
    let structure;
    if (options.structure !== undefined) {
      structure = validateStructure(options.structure);
    } else if (options.history !== undefined) {
      structure = validateHistory(options.history).current;
    } else {
      fail("INVALID_STRUCTURE", "Either structure or history is required.");
    }
    const source = normalizeSource(options.source);
    if (options.expectedVersion !== undefined &&
        (!Number.isInteger(options.expectedVersion) || options.expectedVersion < 0)) {
      fail("INVALID_VERSION", "expectedVersion must be a non-negative integer.");
    }
    // 2) Consent verification (reads only; never creates dirs on failure).
    const consent = this._verifyConsent(artifactId, options.grant);

    this._refreshTombstones(true);
    const existing = this._readArtifactFromDisk(artifactId);
    const nextGeneration = existing ? existing.generation : ((this._generations[artifactId] || 0) + 1);
    let versions = [];
    if (existing) {
      if (options.expectedVersion !== undefined && options.expectedVersion !== existing.currentVersion) {
        fail("VERSION_CONFLICT", `expectedVersion ${options.expectedVersion} != current ${existing.currentVersion}.`);
      }
      versions = existing.versions.slice();
    } else {
      if (options.expectedVersion !== undefined && options.expectedVersion !== 0) {
        fail("VERSION_CONFLICT", `New artifact expectedVersion must be 0 (got ${options.expectedVersion}).`);
      }
      const others = this.list();
      if (others.length >= QUOTAS.MAX_ACTIVE_ARTIFACTS) {
        fail("QUOTA_EXCEEDED", `Active artifact count would exceed ${QUOTAS.MAX_ACTIVE_ARTIFACTS}.`);
      }
    }

    const baseVersion = existing ? existing.currentVersion : 0;
    const version = baseVersion + 1;
    const snapshot = {
      version,
      structure,
      signature: computeGeometrySignature(structure),
      source,
      grantId: consent.grantId,
      savedAt: this._now(),
    };
    versions.push(snapshot);
    while (versions.length > QUOTAS.MAX_VERSIONS_PER_ARTIFACT) versions.shift();

    // 3) All checks passed — perform atomic durable writes inside dataDir only.
    this._ensureDirs();
    const record = {
      schemaVersion: ARTIFACT_STORE_VERSION,
      artifactId,
      generation: nextGeneration,
      currentVersion: version,
      versions,
      updatedAt: snapshot.savedAt,
    };
    atomicWriteFileSync(this._artifactPath(artifactId), JSON.stringify(record, null, 2));
    this._generations[artifactId] = Math.max(this._generations[artifactId] || 0, nextGeneration);
    this._writeTombstones();

    const prevJournalText = fs.existsSync(this.journalFile) ? fs.readFileSync(this.journalFile, "utf8") : "";
    const journalLine = JSON.stringify({
      type: "version",
      at: snapshot.savedAt,
      artifactId,
      generation: nextGeneration,
      version,
      structure,
      signature: snapshot.signature,
      source,
      grantId: consent.grantId,
      savedAt: snapshot.savedAt,
    });
    atomicWriteFileSync(this.journalFile, `${prevJournalText}${journalLine}\n`);
    this._cache.delete(artifactId);

    return Object.freeze({ artifactId, generation: nextGeneration, version });
  }

  // Retires an artifact permanently for its current and prior generations (mode: "revoke" | "delete").
  // Revoke permission is always allowed so withdrawing consent can never be blocked by an expired grant.
  _retire(artifactId, mode, reason) {
    assertArtifactId(artifactId);
    const cleanReason = reason === undefined
      ? mode
      : assertSafeText(reason, "reason", QUOTAS.MAX_REASON_LEN, true) || mode;

    this._refreshTombstones(true);
    const diskRecord = this._readArtifactFromDisk(artifactId);
    const priorGen = Math.max(
      this._generations[artifactId] || 0,
      diskRecord ? diskRecord.generation : 0
    );
    const retiredGeneration = priorGen;
    if (retiredGeneration === 0) return false; // Never existed here; nothing written.

    this._ensureDirs();
    // Step 1 (fail-closed): persist tombstone + generation high-water BEFORE removing payloads.
    this._tombstones[artifactId] = {
      generation: retiredGeneration,
      version: diskRecord ? diskRecord.currentVersion : 0,
      at: this._now(),
      kind: mode,
      reason: cleanReason,
    };
    this._generations[artifactId] = retiredGeneration;
    this._writeTombstones();

    // Step 2: evict in-memory cache immediately.
    this._cache.delete(artifactId);

    // Step 3: purge journal payloads for this artifact and append a payload-free tombstone marker.
    const oldEntries = parseJournalText(fs.existsSync(this.journalFile) ? fs.readFileSync(this.journalFile, "utf8") : "");
    const kept = oldEntries.filter((e) => !(isPlainObject(e) && e.artifactId === artifactId));
    kept.push({
      type: "retired",
      artifactId,
      generation: retiredGeneration,
      kind: mode,
      at: this._tombstones[artifactId].at,
    });
    atomicWriteFileSync(this.journalFile, kept.map((e) => JSON.stringify(e)).join("\n") + "\n");

    // Step 4: unlink artifact snapshot file from disk.
    safeUnlink(this._artifactPath(artifactId));

    // Step 5: invalidate all outstanding persist grants for this artifactId.
    const grants = this._readGrantsFromDisk();
    let changed = false;
    for (const [gid, g] of Object.entries(grants)) {
      if (g && g.artifactId === artifactId) {
        delete grants[gid];
        changed = true;
      }
    }
    if (changed) this._writeGrants(grants);
    return true;
  }

  revoke(artifactId, { reason } = {}) {
    return this._retire(artifactId, "revoke", reason);
  }

  delete(artifactId, { reason } = {}) {
    return this._retire(artifactId, "delete", reason);
  }

  // Looks up an active artifact by id or by reference { artifactId, generation, version? }.
  // Returns a deep-cloned snapshot { artifactId, generation, version, structure, signature, source, savedAt } or null.
  get(ref, options = {}) {
    let artifactId;
    let expectedGeneration = null;
    if (typeof ref === "string") {
      if (!ID_RX.test(ref)) return null;
      artifactId = ref;
    } else if (isPlainObject(ref) && typeof ref.artifactId === "string" && ID_RX.test(ref.artifactId)) {
      artifactId = ref.artifactId;
      if (ref.generation !== undefined) expectedGeneration = ref.generation;
    } else {
      return null;
    }
    this._refreshTombstones();
    const data = this._readArtifactFromDisk(artifactId);
    if (!data) return null;
    if (expectedGeneration !== null && expectedGeneration !== data.generation) return null;
    if (this._isRetired(artifactId, data.generation)) {
      this._cache.delete(artifactId);
      return null;
    }
    const wantVersion = options.version !== undefined
      ? options.version
      : (isPlainObject(ref) && ref.version !== undefined && options.followLatest !== true
        ? ref.version
        : data.currentVersion);
    const snap = data.versions.find((v) => v.version === wantVersion);
    if (!snap) return null;
    return structuredClone({
      artifactId,
      generation: data.generation,
      version: snap.version,
      structure: snap.structure,
      signature: snap.signature,
      source: snap.source,
      grantId: snap.grantId,
      savedAt: snap.savedAt,
    });
  }

  // Live-bound handle: re-queries store on every .get(), so previously obtained handles cannot serve revoked data.
  openHandle(ref) {
    let artifactId;
    let generation;
    if (typeof ref === "string") {
      artifactId = ref;
      const cur = this.get(ref);
      generation = cur ? cur.generation : null;
    } else if (isPlainObject(ref) && typeof ref.artifactId === "string") {
      artifactId = ref.artifactId;
      generation = ref.generation !== undefined ? ref.generation : (() => {
        const cur = this.get(ref.artifactId);
        return cur ? cur.generation : null;
      })();
    }
    const store = this;
    const boundId = artifactId;
    const boundGen = generation;
    return Object.freeze({
      kind: "artifact-handle",
      artifactId: boundId,
      generation: boundGen,
      get(options) {
        if (boundGen === null || boundGen === undefined) return null;
        return store.get({ artifactId: boundId, generation: boundGen }, options || {});
      },
      isValid() {
        return this.get() !== null;
      },
    });
  }

  listVersions(artifactIdOrRef) {
    const id = typeof artifactIdOrRef === "string" ? artifactIdOrRef : artifactIdOrRef && artifactIdOrRef.artifactId;
    if (typeof id !== "string" || !ID_RX.test(id)) return [];
    const base = this.get(typeof artifactIdOrRef === "string" ? id : { artifactId: id, generation: artifactIdOrRef.generation });
    if (!base) return [];
    const data = this._readArtifactFromDisk(id);
    if (!data || data.generation !== base.generation) return [];
    return data.versions.map((v) => ({
      artifactId: id,
      generation: data.generation,
      version: v.version,
      signature: v.signature,
      source: structuredClone(v.source),
      savedAt: v.savedAt,
    }));
  }

  list() {
    let files;
    try {
      files = fs.readdirSync(this.artifactsDir).filter((f) => f.endsWith(".json"));
    } catch (_err) {
      return [];
    }
    this._refreshTombstones();
    const out = [];
    for (const file of files) {
      const raw = readJsonFile(path.join(this.artifactsDir, file), null);
      if (!raw || typeof raw.artifactId !== "string") continue;
      const got = this.get(raw.artifactId);
      if (got) {
        out.push({
          artifactId: got.artifactId,
          generation: got.generation,
          currentVersion: got.version,
          signature: got.signature,
          source: got.source,
          label: got.structure.label,
        });
      }
    }
    out.sort((a, b) => a.artifactId.localeCompare(b.artifactId));
    return out;
  }

  getTombstones() {
    this._refreshTombstones();
    return structuredClone(this._tombstones);
  }

  // Replays persisted journal after applying live tombstone filtering. Returns { [artifactId]: rebuiltGroup }.
  replayJournal() {
    this._refreshTombstones();
    let text = "";
    try {
      text = fs.readFileSync(this.journalFile, "utf8");
    } catch (_err) {
      text = "";
    }
    return replayEntries(parseJournalText(text), this._tombstones);
  }
}

module.exports = {
  ARTIFACT_STORE_VERSION,
  QUOTAS,
  ArtifactStore,
  ArtifactStoreError,
  replayEntries,
  createArtifactStore: (options) => new ArtifactStore(options),
};
