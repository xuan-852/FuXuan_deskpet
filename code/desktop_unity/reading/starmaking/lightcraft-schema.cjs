"use strict";

// Bounded, non-executable, undoable structural schema for Lightcraft objects.
// Supports off-axis hierarchical local coordinates, typed structural relations,
// atomic patch/inverse revisions, and strict JSON round-tripping.

const crypto = require("node:crypto");
const { assertSafeString } = require("./schema.cjs");

const LIGHTCRAFT_SCHEMA_VERSION = "fx.lightcraft.structure.v1";

const QUOTAS = Object.freeze({
  MAX_SERIALIZED_BYTES: 32768,
  MIN_PARTS: 1,
  MAX_PARTS: 24,
  MAX_RELATIONS: 36,
  MAX_PATCH_OPS: 16,
  MAX_HISTORY_ENTRIES: 32,
  MAX_HIERARCHY_DEPTH: 6,
  MAX_OBJECT_NESTING: 10,
  MAX_ID_LEN: 32,
  MAX_LABEL_LEN: 24,
  MAX_REASON_LEN: 80,
  MIN_PROFILE_POINTS: 2,
  MAX_PROFILE_POINTS: 64,
  POS_RANGE: Object.freeze([-1.0, 1.0]),
  ROT_DEG_RANGE: Object.freeze([-180.0, 180.0]),
  SCALE_RANGE: Object.freeze([0.02, 1.5]),
  PIVOT_RANGE: Object.freeze([-1.0, 1.0]),
  ANCHOR_RANGE: Object.freeze([-1.0, 1.0]),
  PROFILE_Y_RANGE: Object.freeze([0.0, 1.0]),
  PROFILE_R_RANGE: Object.freeze([0.0, 0.5]),
  HUE_RANGE: Object.freeze([0, 359]),
  OPACITY_RANGE: Object.freeze([0.05, 1.0]),
  STRENGTH_RANGE: Object.freeze([0.0, 1.0]),
  REVISION_RANGE: Object.freeze([0, 10000]),
  SEED_RANGE: Object.freeze([0, 65535]),
  SEQ_RANGE: Object.freeze([0, 100000]),
});

const ENUMS = Object.freeze({
  PART_SHAPES: Object.freeze([
    "box",
    "cylinder",
    "cone",
    "frustum",
    "sphere",
    "hemisphere",
    "bowl",
    "disc",
    "torus",
    "arch",
    "prism",
    "lathe",
    "empty",
  ]),
  RELATION_KINDS: Object.freeze([
    "attach",
    "hinge",
    "slide",
    "mirror",
    "align",
    "support",
    "orbit",
    "clear",
  ]),
  AXES: Object.freeze(["x", "y", "z"]),
  ORIGIN_KINDS: Object.freeze(["author", "user", "model", "system"]),
  PATCH_OPS: Object.freeze([
    "add_part",
    "update_part",
    "remove_part",
    "add_relation",
    "update_relation",
    "remove_relation",
    "set_meta",
  ]),
});

const DIRECTED_CYCLE_CHECKED_RELATIONS = new Set([
  "attach",
  "hinge",
  "slide",
  "mirror",
  "align",
  "support",
]);

const FORBIDDEN_KEYS = new Set([
  "script",
  "code",
  "js",
  "shaderCode",
  "eval",
  "function",
  "fn",
  "handler",
  "callback",
  "url",
  "href",
  "src",
  "endpoint",
  "webhook",
  "command",
  "cmd",
  "shell",
  "filePath",
  "filepath",
  "path",
  "module",
  "require",
  "import",
  "__proto__",
  "constructor",
  "prototype",
]);

const STRUCTURE_KEYS = new Set([
  "schemaVersion",
  "revision",
  "label",
  "origin",
  "hue",
  "accent",
  "seed",
  "parts",
  "relations",
]);

const PART_KEYS = new Set([
  "id",
  "label",
  "shape",
  "parentId",
  "localPos",
  "localRotDeg",
  "localScale",
  "pivot",
  "hue",
  "opacity",
  "solid",
  "profile",
]);

const PART_UPDATE_KEYS = new Set([
  "label",
  "shape",
  "parentId",
  "localPos",
  "localRotDeg",
  "localScale",
  "pivot",
  "hue",
  "opacity",
  "solid",
  "profile",
]);

const RELATION_KEYS = new Set([
  "id",
  "kind",
  "from",
  "to",
  "fromAnchor",
  "toAnchor",
  "axis",
  "strength",
  "mirrorPlane",
]);

const RELATION_UPDATE_KEYS = new Set([
  "kind",
  "from",
  "to",
  "fromAnchor",
  "toAnchor",
  "axis",
  "strength",
  "mirrorPlane",
]);

const META_UPDATE_KEYS = new Set(["label", "hue", "accent", "seed"]);

const PATCH_KEYS = new Set([
  "schemaVersion",
  "baseRevision",
  "origin",
  "reason",
  "ops",
]);

const HISTORY_KEYS = new Set([
  "schemaVersion",
  "seq",
  "current",
  "undoStack",
  "redoStack",
]);

const HISTORY_ENTRY_KEYS = new Set([
  "patch",
  "inverse",
  "beforeRevision",
  "afterRevision",
]);

const SAFE_ID_RX = /^[a-zA-Z0-9_-]{1,32}$/;

class LightcraftSchemaError extends Error {
  constructor(code, message, detail = undefined) {
    super(message);
    this.name = "LightcraftSchemaError";
    this.code = code;
    if (detail !== undefined) this.detail = detail;
  }
}

function isPlainObject(value) {
  if (value === null || typeof value !== "object" || Array.isArray(value)) {
    return false;
  }
  const proto = Object.getPrototypeOf(value);
  return proto === Object.prototype || proto === null;
}

function hasOwn(obj, key) {
  return Object.prototype.hasOwnProperty.call(obj, key);
}

function normalizeZero(n) {
  return Object.is(n, -0) ? 0 : n;
}

function round4(n) {
  return normalizeZero(Math.round(n * 10000) / 10000);
}

function assertObjectSafeTree(value, path = "root", depth = 0, seen = new WeakSet()) {
  if (value === null || typeof value === "string" || typeof value === "boolean") {
    return;
  }
  if (typeof value === "number") {
    if (!Number.isFinite(value)) {
      throw new LightcraftSchemaError("INVALID_NUMBER", `${path} must be a finite number.`);
    }
    return;
  }
  if (typeof value === "function" || typeof value === "symbol" || typeof value === "bigint") {
    throw new LightcraftSchemaError("UNSAFE_PAYLOAD", `${path} cannot contain ${typeof value}.`);
  }
  if (typeof value !== "object") {
    throw new LightcraftSchemaError("UNSAFE_PAYLOAD", `${path} contains unsupported value type.`);
  }
  if (depth > QUOTAS.MAX_OBJECT_NESTING) {
    throw new LightcraftSchemaError("QUOTA_EXCEEDED", `Nesting depth exceeded at ${path}.`);
  }
  if (seen.has(value)) {
    throw new LightcraftSchemaError("CYCLE_DETECTED", `Cyclic object reference detected at ${path}.`);
  }
  if (!Array.isArray(value) && !isPlainObject(value)) {
    throw new LightcraftSchemaError("UNSAFE_PAYLOAD", `${path} must be a plain object or array.`);
  }

  seen.add(value);
  try {
    if (Array.isArray(value)) {
      for (let i = 0; i < value.length; i += 1) {
        if (!hasOwn(value, i)) {
          throw new LightcraftSchemaError("INVALID_STRUCTURE", `${path}[${i}] is a sparse array hole.`);
        }
        assertObjectSafeTree(value[i], `${path}[${i}]`, depth + 1, seen);
      }
      return;
    }
    // Check own enumerable keys + dangerous own non-enumerable/string keys
    for (const key of Object.keys(value)) {
      if (FORBIDDEN_KEYS.has(key)) {
        throw new LightcraftSchemaError("UNSAFE_PAYLOAD", `Forbidden key "${key}" at ${path}.`);
      }
      assertObjectSafeTree(value[key], `${path}.${key}`, depth + 1, seen);
    }
    if (hasOwn(value, "__proto__") || hasOwn(value, "constructor") || hasOwn(value, "prototype")) {
      throw new LightcraftSchemaError("UNSAFE_PAYLOAD", `Forbidden prototype key at ${path}.`);
    }
  } finally {
    seen.delete(value);
  }
}

function assertAllowedKeys(obj, allowed, path) {
  for (const key of Object.keys(obj)) {
    if (FORBIDDEN_KEYS.has(key)) {
      throw new LightcraftSchemaError("UNSAFE_PAYLOAD", `Forbidden key "${key}" at ${path}.`);
    }
    if (!allowed.has(key)) {
      throw new LightcraftSchemaError("UNKNOWN_FIELD", `Unknown field "${key}" at ${path}.`);
    }
  }
}

function assertSafeText(value, fieldName, maxLen, allowEmpty = false) {
  try {
    return assertSafeString(value, fieldName, maxLen, allowEmpty);
  } catch (err) {
    const code = err && err.code === "QUOTA_EXCEEDED"
      ? "QUOTA_EXCEEDED"
      : err && err.code === "UNSAFE_PAYLOAD"
        ? "UNSAFE_PAYLOAD"
        : "INVALID_STRING";
    throw new LightcraftSchemaError(code, err.message);
  }
}

function assertId(value, fieldName) {
  const clean = assertSafeText(value, fieldName, QUOTAS.MAX_ID_LEN, false);
  if (!SAFE_ID_RX.test(clean)) {
    throw new LightcraftSchemaError("INVALID_ID", `${fieldName} ("${clean}") must match ${SAFE_ID_RX.source}.`);
  }
  return clean;
}

function assertEnum(value, allowed, fieldName) {
  if (typeof value !== "string" || !allowed.includes(value)) {
    throw new LightcraftSchemaError("INVALID_ENUM", `${fieldName} has invalid value "${String(value)}".`);
  }
  return value;
}

function assertFiniteRange(value, range, fieldName) {
  if (typeof value !== "number" || !Number.isFinite(value)) {
    throw new LightcraftSchemaError("INVALID_NUMBER", `${fieldName} must be a finite number.`);
  }
  const [min, max] = range;
  if (value < min || value > max) {
    throw new LightcraftSchemaError("OUT_OF_RANGE", `${fieldName} (${value}) out of range [${min}, ${max}].`);
  }
  return round4(value);
}

function assertIntRange(value, range, fieldName) {
  if (typeof value !== "number" || !Number.isInteger(value)) {
    throw new LightcraftSchemaError("INVALID_NUMBER", `${fieldName} must be an integer.`);
  }
  const [min, max] = range;
  if (value < min || value > max) {
    throw new LightcraftSchemaError("OUT_OF_RANGE", `${fieldName} (${value}) out of range [${min}, ${max}].`);
  }
  return normalizeZero(value);
}

function assertBool(value, fieldName) {
  if (typeof value !== "boolean") {
    throw new LightcraftSchemaError("INVALID_TYPE", `${fieldName} must be a boolean.`);
  }
  return value;
}

function assertVec3(vec, range, fieldName) {
  if (!Array.isArray(vec) || vec.length !== 3) {
    throw new LightcraftSchemaError("INVALID_VECTOR", `${fieldName} must be a 3-element number array.`);
  }
  return [
    assertFiniteRange(vec[0], range, `${fieldName}[0]`),
    assertFiniteRange(vec[1], range, `${fieldName}[1]`),
    assertFiniteRange(vec[2], range, `${fieldName}[2]`),
  ];
}

function assertProfile(profile, fieldName) {
  if (!Array.isArray(profile)) {
    throw new LightcraftSchemaError("INVALID_PROFILE", `${fieldName} must be an array of [y, r] pairs.`);
  }
  if (profile.length < QUOTAS.MIN_PROFILE_POINTS) {
    throw new LightcraftSchemaError("INVALID_PROFILE", `${fieldName} requires at least ${QUOTAS.MIN_PROFILE_POINTS} points.`);
  }
  if (profile.length > QUOTAS.MAX_PROFILE_POINTS) {
    throw new LightcraftSchemaError("QUOTA_EXCEEDED", `${fieldName} exceeds max ${QUOTAS.MAX_PROFILE_POINTS} points.`);
  }
  let prevY = -Infinity;
  return profile.map((pt, i) => {
    const p = `${fieldName}[${i}]`;
    if (!Array.isArray(pt) || pt.length !== 2) {
      throw new LightcraftSchemaError("INVALID_PROFILE", `${p} must be a [y, r] 2-element array.`);
    }
    const y = assertFiniteRange(pt[0], QUOTAS.PROFILE_Y_RANGE, `${p}[0]`);
    const r = assertFiniteRange(pt[1], QUOTAS.PROFILE_R_RANGE, `${p}[1]`);
    if (y < prevY) {
      throw new LightcraftSchemaError("INVALID_PROFILE", `${p}.y (${y}) must be non-decreasing (prev ${prevY}).`);
    }
    prevY = y;
    return [y, r];
  });
}

function assertSerializedByteLimit(obj, label) {
  const json = JSON.stringify(obj);
  const bytes = Buffer.byteLength(json, "utf8");
  if (bytes > QUOTAS.MAX_SERIALIZED_BYTES) {
    throw new LightcraftSchemaError(
      "QUOTA_EXCEEDED",
      `${label} serialized size (${bytes} bytes) exceeds limit ${QUOTAS.MAX_SERIALIZED_BYTES}.`
    );
  }
  return json;
}

function normalizePart(raw, path) {
  if (!isPlainObject(raw)) {
    throw new LightcraftSchemaError("INVALID_PART", `${path} must be a plain object.`);
  }
  assertAllowedKeys(raw, PART_KEYS, path);

  const id = assertId(raw.id, `${path}.id`);
  const label = raw.label === undefined ? "" : assertSafeText(raw.label, `${path}.label`, QUOTAS.MAX_LABEL_LEN, true);
  const shape = assertEnum(raw.shape, ENUMS.PART_SHAPES, `${path}.shape`);
  const parentId = raw.parentId === undefined || raw.parentId === null
    ? null
    : assertId(raw.parentId, `${path}.parentId`);
  const localPos = assertVec3(raw.localPos, QUOTAS.POS_RANGE, `${path}.localPos`);
  const localRotDeg = raw.localRotDeg === undefined
    ? [0, 0, 0]
    : assertVec3(raw.localRotDeg, QUOTAS.ROT_DEG_RANGE, `${path}.localRotDeg`);
  const localScale = raw.localScale === undefined
    ? [0.2, 0.2, 0.2]
    : assertVec3(raw.localScale, QUOTAS.SCALE_RANGE, `${path}.localScale`);
  const pivot = raw.pivot === undefined
    ? [0, 0, 0]
    : assertVec3(raw.pivot, QUOTAS.PIVOT_RANGE, `${path}.pivot`);
  const hue = raw.hue === undefined
    ? 210
    : assertIntRange(raw.hue, QUOTAS.HUE_RANGE, `${path}.hue`);
  const opacity = raw.opacity === undefined
    ? 1
    : assertFiniteRange(raw.opacity, QUOTAS.OPACITY_RANGE, `${path}.opacity`);
  const solid = raw.solid === undefined ? true : assertBool(raw.solid, `${path}.solid`);

  let profile = null;
  if (shape === "lathe") {
    profile = assertProfile(raw.profile, `${path}.profile`);
  } else if (raw.profile !== undefined && raw.profile !== null) {
    throw new LightcraftSchemaError("INVALID_PROFILE", `${path}.profile is only allowed when shape is "lathe".`);
  }

  return {
    id,
    label,
    shape,
    parentId,
    localPos,
    localRotDeg,
    localScale,
    pivot,
    hue,
    opacity,
    solid,
    profile,
  };
}

function normalizeRelation(raw, path) {
  if (!isPlainObject(raw)) {
    throw new LightcraftSchemaError("INVALID_RELATION", `${path} must be a plain object.`);
  }
  assertAllowedKeys(raw, RELATION_KEYS, path);

  const id = assertId(raw.id, `${path}.id`);
  const kind = assertEnum(raw.kind, ENUMS.RELATION_KINDS, `${path}.kind`);
  const from = assertId(raw.from, `${path}.from`);
  const to = assertId(raw.to, `${path}.to`);
  if (from === to) {
    throw new LightcraftSchemaError("CYCLE_DETECTED", `${path} self-relation (${from} -> ${to}) is forbidden.`);
  }
  const fromAnchor = raw.fromAnchor === undefined
    ? [0, 0, 0]
    : assertVec3(raw.fromAnchor, QUOTAS.ANCHOR_RANGE, `${path}.fromAnchor`);
  const toAnchor = raw.toAnchor === undefined
    ? [0, 0, 0]
    : assertVec3(raw.toAnchor, QUOTAS.ANCHOR_RANGE, `${path}.toAnchor`);
  const axis = raw.axis === undefined || raw.axis === null
    ? null
    : assertEnum(raw.axis, ENUMS.AXES, `${path}.axis`);
  const strength = raw.strength === undefined
    ? 1
    : assertFiniteRange(raw.strength, QUOTAS.STRENGTH_RANGE, `${path}.strength`);

  let mirrorPlane = null;
  if (kind === "mirror") {
    mirrorPlane = assertEnum(raw.mirrorPlane, ENUMS.AXES, `${path}.mirrorPlane`);
  } else if (raw.mirrorPlane !== undefined && raw.mirrorPlane !== null) {
    throw new LightcraftSchemaError("INVALID_RELATION", `${path}.mirrorPlane is only allowed when kind is "mirror".`);
  }

  return {
    id,
    kind,
    from,
    to,
    fromAnchor,
    toAnchor,
    axis,
    strength,
    mirrorPlane,
  };
}

function assertAcyclicHierarchy(partMap) {
  const state = new Map(); // 0=unvisited, 1=visiting, 2=done

  const computeDepth = (id) => {
    const s = state.get(id) || 0;
    if (s === 1) {
      throw new LightcraftSchemaError("CYCLE_DETECTED", `Parent hierarchy cycle detected involving part "${id}".`);
    }
    const part = partMap.get(id);
    if (!part.parentId) {
      state.set(id, 2);
      return 0;
    }
    if (!partMap.has(part.parentId)) {
      throw new LightcraftSchemaError("MISSING_PART", `Part "${id}" references missing parentId "${part.parentId}".`);
    }
    if (part.parentId === id) {
      throw new LightcraftSchemaError("CYCLE_DETECTED", `Part "${id}" cannot be its own parent.`);
    }
    state.set(id, 1);
    const depth = computeDepth(part.parentId) + 1;
    state.set(id, 2);
    if (depth > QUOTAS.MAX_HIERARCHY_DEPTH) {
      throw new LightcraftSchemaError(
        "QUOTA_EXCEEDED",
        `Part "${id}" hierarchy depth (${depth}) exceeds max ${QUOTAS.MAX_HIERARCHY_DEPTH}.`
      );
    }
    return depth;
  };

  for (const id of partMap.keys()) {
    computeDepth(id);
  }
}

function assertAcyclicRelations(relations) {
  const adj = new Map();
  for (const rel of relations) {
    if (!DIRECTED_CYCLE_CHECKED_RELATIONS.has(rel.kind)) continue;
    if (!adj.has(rel.from)) adj.set(rel.from, []);
    adj.get(rel.from).push(rel.to);
  }

  const state = new Map(); // 1=visiting, 2=done
  const dfs = (id) => {
    const s = state.get(id) || 0;
    if (s === 1) {
      throw new LightcraftSchemaError("CYCLE_DETECTED", `Structural relation cycle detected involving part "${id}".`);
    }
    if (s === 2) return;
    state.set(id, 1);
    const nexts = adj.get(id);
    if (nexts) {
      for (const nxt of nexts) dfs(nxt);
    }
    state.set(id, 2);
  };

  for (const id of adj.keys()) {
    dfs(id);
  }
}

function validateStructure(raw) {
  assertObjectSafeTree(raw, "structure");
  if (!isPlainObject(raw)) {
    throw new LightcraftSchemaError("INVALID_STRUCTURE", "Structure root must be a plain object.");
  }
  assertAllowedKeys(raw, STRUCTURE_KEYS, "structure");

  const schemaVersion = raw.schemaVersion === undefined
    ? LIGHTCRAFT_SCHEMA_VERSION
    : raw.schemaVersion;
  if (schemaVersion !== LIGHTCRAFT_SCHEMA_VERSION) {
    throw new LightcraftSchemaError(
      "UNSUPPORTED_VERSION",
      `Unsupported schemaVersion "${String(schemaVersion)}". Expected "${LIGHTCRAFT_SCHEMA_VERSION}".`
    );
  }

  const revision = raw.revision === undefined
    ? 0
    : assertIntRange(raw.revision, QUOTAS.REVISION_RANGE, "structure.revision");
  const label = raw.label === undefined
    ? ""
    : assertSafeText(raw.label, "structure.label", QUOTAS.MAX_LABEL_LEN, true);
  const origin = raw.origin === undefined
    ? "author"
    : assertEnum(raw.origin, ENUMS.ORIGIN_KINDS, "structure.origin");
  const hue = raw.hue === undefined
    ? 266
    : assertIntRange(raw.hue, QUOTAS.HUE_RANGE, "structure.hue");
  const accent = raw.accent === undefined
    ? 45
    : assertIntRange(raw.accent, QUOTAS.HUE_RANGE, "structure.accent");
  const seed = raw.seed === undefined
    ? 11
    : assertIntRange(raw.seed, QUOTAS.SEED_RANGE, "structure.seed");

  if (!Array.isArray(raw.parts)) {
    throw new LightcraftSchemaError("INVALID_STRUCTURE", "structure.parts must be an array.");
  }
  if (raw.parts.length < QUOTAS.MIN_PARTS) {
    throw new LightcraftSchemaError("INVALID_STRUCTURE", `structure.parts requires at least ${QUOTAS.MIN_PARTS} part.`);
  }
  if (raw.parts.length > QUOTAS.MAX_PARTS) {
    throw new LightcraftSchemaError("QUOTA_EXCEEDED", `structure.parts (${raw.parts.length}) exceeds max ${QUOTAS.MAX_PARTS}.`);
  }

  const partMap = new Map();
  const parts = raw.parts.map((p, i) => {
    const clean = normalizePart(p, `structure.parts[${i}]`);
    if (partMap.has(clean.id)) {
      throw new LightcraftSchemaError("DUPLICATE_ID", `Duplicate part id "${clean.id}".`);
    }
    partMap.set(clean.id, clean);
    return clean;
  });

  assertAcyclicHierarchy(partMap);

  const rawRelations = raw.relations === undefined ? [] : raw.relations;
  if (!Array.isArray(rawRelations)) {
    throw new LightcraftSchemaError("INVALID_STRUCTURE", "structure.relations must be an array.");
  }
  if (rawRelations.length > QUOTAS.MAX_RELATIONS) {
    throw new LightcraftSchemaError(
      "QUOTA_EXCEEDED",
      `structure.relations (${rawRelations.length}) exceeds max ${QUOTAS.MAX_RELATIONS}.`
    );
  }

  const relIds = new Set();
  const relations = rawRelations.map((r, i) => {
    const clean = normalizeRelation(r, `structure.relations[${i}]`);
    if (relIds.has(clean.id)) {
      throw new LightcraftSchemaError("DUPLICATE_ID", `Duplicate relation id "${clean.id}".`);
    }
    if (!partMap.has(clean.from)) {
      throw new LightcraftSchemaError("MISSING_PART", `Relation "${clean.id}" references missing from part "${clean.from}".`);
    }
    if (!partMap.has(clean.to)) {
      throw new LightcraftSchemaError("MISSING_PART", `Relation "${clean.id}" references missing to part "${clean.to}".`);
    }
    relIds.add(clean.id);
    return clean;
  });

  assertAcyclicRelations(relations);

  const normalized = {
    schemaVersion: LIGHTCRAFT_SCHEMA_VERSION,
    revision,
    label,
    origin,
    hue,
    accent,
    seed,
    parts,
    relations,
  };
  assertSerializedByteLimit(normalized, "structure");
  return normalized;
}

function validatePatchUpdateObject(obj, allowed, path) {
  if (!isPlainObject(obj)) {
    throw new LightcraftSchemaError("INVALID_PATCH", `${path} must be a plain object.`);
  }
  assertAllowedKeys(obj, allowed, path);
  const keys = Object.keys(obj);
  if (keys.length === 0) {
    throw new LightcraftSchemaError("INVALID_PATCH", `${path} must update at least one field.`);
  }
  const out = {};
  for (const key of keys) {
    out[key] = structuredClone(obj[key]);
  }
  return out;
}

function validatePartSet(obj, path) {
  const out = validatePatchUpdateObject(obj, PART_UPDATE_KEYS, path);
  if (hasOwn(out, "label")) out.label = assertSafeText(out.label, `${path}.label`, QUOTAS.MAX_LABEL_LEN, true);
  if (hasOwn(out, "shape")) out.shape = assertEnum(out.shape, ENUMS.PART_SHAPES, `${path}.shape`);
  if (hasOwn(out, "parentId")) {
    out.parentId = out.parentId === null ? null : assertId(out.parentId, `${path}.parentId`);
  }
  if (hasOwn(out, "localPos")) out.localPos = assertVec3(out.localPos, QUOTAS.POS_RANGE, `${path}.localPos`);
  if (hasOwn(out, "localRotDeg")) out.localRotDeg = assertVec3(out.localRotDeg, QUOTAS.ROT_DEG_RANGE, `${path}.localRotDeg`);
  if (hasOwn(out, "localScale")) out.localScale = assertVec3(out.localScale, QUOTAS.SCALE_RANGE, `${path}.localScale`);
  if (hasOwn(out, "pivot")) out.pivot = assertVec3(out.pivot, QUOTAS.PIVOT_RANGE, `${path}.pivot`);
  if (hasOwn(out, "hue")) out.hue = assertIntRange(out.hue, QUOTAS.HUE_RANGE, `${path}.hue`);
  if (hasOwn(out, "opacity")) out.opacity = assertFiniteRange(out.opacity, QUOTAS.OPACITY_RANGE, `${path}.opacity`);
  if (hasOwn(out, "solid")) out.solid = assertBool(out.solid, `${path}.solid`);
  if (hasOwn(out, "profile")) {
    out.profile = out.profile === null ? null : assertProfile(out.profile, `${path}.profile`);
  }
  return out;
}

function validateRelationSet(obj, path) {
  const out = validatePatchUpdateObject(obj, RELATION_UPDATE_KEYS, path);
  if (hasOwn(out, "kind")) out.kind = assertEnum(out.kind, ENUMS.RELATION_KINDS, `${path}.kind`);
  if (hasOwn(out, "from")) out.from = assertId(out.from, `${path}.from`);
  if (hasOwn(out, "to")) out.to = assertId(out.to, `${path}.to`);
  if (hasOwn(out, "fromAnchor")) out.fromAnchor = assertVec3(out.fromAnchor, QUOTAS.ANCHOR_RANGE, `${path}.fromAnchor`);
  if (hasOwn(out, "toAnchor")) out.toAnchor = assertVec3(out.toAnchor, QUOTAS.ANCHOR_RANGE, `${path}.toAnchor`);
  if (hasOwn(out, "axis")) out.axis = out.axis === null ? null : assertEnum(out.axis, ENUMS.AXES, `${path}.axis`);
  if (hasOwn(out, "strength")) out.strength = assertFiniteRange(out.strength, QUOTAS.STRENGTH_RANGE, `${path}.strength`);
  if (hasOwn(out, "mirrorPlane")) {
    out.mirrorPlane = out.mirrorPlane === null ? null : assertEnum(out.mirrorPlane, ENUMS.AXES, `${path}.mirrorPlane`);
  }
  return out;
}

function validateMetaSet(obj, path) {
  const out = validatePatchUpdateObject(obj, META_UPDATE_KEYS, path);
  if (hasOwn(out, "label")) out.label = assertSafeText(out.label, `${path}.label`, QUOTAS.MAX_LABEL_LEN, true);
  if (hasOwn(out, "hue")) out.hue = assertIntRange(out.hue, QUOTAS.HUE_RANGE, `${path}.hue`);
  if (hasOwn(out, "accent")) out.accent = assertIntRange(out.accent, QUOTAS.HUE_RANGE, `${path}.accent`);
  if (hasOwn(out, "seed")) out.seed = assertIntRange(out.seed, QUOTAS.SEED_RANGE, `${path}.seed`);
  return out;
}

function validatePatchOp(raw, path) {
  if (!isPlainObject(raw)) {
    throw new LightcraftSchemaError("INVALID_PATCH", `${path} must be a plain object.`);
  }
  const op = assertEnum(raw.op, ENUMS.PATCH_OPS, `${path}.op`);

  if (op === "add_part") {
    assertAllowedKeys(raw, new Set(["op", "part", "index"]), path);
    const part = normalizePart(raw.part, `${path}.part`);
    const entry = { op, part };
    if (raw.index !== undefined) {
      entry.index = assertIntRange(raw.index, [0, QUOTAS.MAX_PARTS], `${path}.index`);
    }
    return entry;
  }
  if (op === "update_part") {
    assertAllowedKeys(raw, new Set(["op", "id", "set"]), path);
    const id = assertId(raw.id, `${path}.id`);
    const set = validatePartSet(raw.set, `${path}.set`);
    return { op, id, set };
  }
  if (op === "remove_part") {
    assertAllowedKeys(raw, new Set(["op", "id", "cascade"]), path);
    const id = assertId(raw.id, `${path}.id`);
    const cascade = raw.cascade === undefined ? false : assertBool(raw.cascade, `${path}.cascade`);
    return { op, id, cascade };
  }
  if (op === "add_relation") {
    assertAllowedKeys(raw, new Set(["op", "relation", "index"]), path);
    const relation = normalizeRelation(raw.relation, `${path}.relation`);
    const entry = { op, relation };
    if (raw.index !== undefined) {
      entry.index = assertIntRange(raw.index, [0, QUOTAS.MAX_RELATIONS], `${path}.index`);
    }
    return entry;
  }
  if (op === "update_relation") {
    assertAllowedKeys(raw, new Set(["op", "id", "set"]), path);
    const id = assertId(raw.id, `${path}.id`);
    const set = validateRelationSet(raw.set, `${path}.set`);
    return { op, id, set };
  }
  if (op === "remove_relation") {
    assertAllowedKeys(raw, new Set(["op", "id"]), path);
    const id = assertId(raw.id, `${path}.id`);
    return { op, id };
  }
  // set_meta
  assertAllowedKeys(raw, new Set(["op", "set"]), path);
  const set = validateMetaSet(raw.set, `${path}.set`);
  return { op, set };
}

function validatePatch(raw) {
  assertObjectSafeTree(raw, "patch");
  if (!isPlainObject(raw)) {
    throw new LightcraftSchemaError("INVALID_PATCH", "Patch root must be a plain object.");
  }
  assertAllowedKeys(raw, PATCH_KEYS, "patch");

  const schemaVersion = raw.schemaVersion === undefined
    ? LIGHTCRAFT_SCHEMA_VERSION
    : raw.schemaVersion;
  if (schemaVersion !== LIGHTCRAFT_SCHEMA_VERSION) {
    throw new LightcraftSchemaError(
      "UNSUPPORTED_VERSION",
      `Unsupported patch schemaVersion "${String(schemaVersion)}".`
    );
  }
  const baseRevision = assertIntRange(raw.baseRevision, QUOTAS.REVISION_RANGE, "patch.baseRevision");
  const origin = raw.origin === undefined
    ? "user"
    : assertEnum(raw.origin, ENUMS.ORIGIN_KINDS, "patch.origin");
  const reason = raw.reason === undefined
    ? ""
    : assertSafeText(raw.reason, "patch.reason", QUOTAS.MAX_REASON_LEN, true);

  if (!Array.isArray(raw.ops)) {
    throw new LightcraftSchemaError("INVALID_PATCH", "patch.ops must be an array.");
  }
  if (raw.ops.length < 1) {
    throw new LightcraftSchemaError("INVALID_PATCH", "patch.ops must contain at least 1 operation.");
  }
  if (raw.ops.length > QUOTAS.MAX_PATCH_OPS) {
    throw new LightcraftSchemaError("QUOTA_EXCEEDED", `patch.ops (${raw.ops.length}) exceeds max ${QUOTAS.MAX_PATCH_OPS}.`);
  }

  const ops = raw.ops.map((op, i) => validatePatchOp(op, `patch.ops[${i}]`));
  const normalized = {
    schemaVersion: LIGHTCRAFT_SCHEMA_VERSION,
    baseRevision,
    origin,
    reason,
    ops,
  };
  assertSerializedByteLimit(normalized, "patch");
  return normalized;
}

function cloneStructure(structure) {
  return structuredClone(validateStructure(structure));
}

function collectDescendants(parts, rootId) {
  const toRemove = new Set([rootId]);
  let changed = true;
  while (changed) {
    changed = false;
    for (const part of parts) {
      if (part.parentId && toRemove.has(part.parentId) && !toRemove.has(part.id)) {
        toRemove.add(part.id);
        changed = true;
      }
    }
  }
  return toRemove;
}

function sortRemovedPartsParentsFirst(entries) {
  const removedIds = new Set(entries.map((e) => e.part.id));
  const pending = entries.slice();
  const ordered = [];
  const placed = new Set();
  let guard = 0;
  while (pending.length > 0 && guard <= entries.length + 2) {
    guard += 1;
    let progressed = false;
    for (let i = 0; i < pending.length; i += 1) {
      const parentId = pending[i].part.parentId;
      if (!parentId || !removedIds.has(parentId) || placed.has(parentId)) {
        const [item] = pending.splice(i, 1);
        ordered.push(item);
        placed.add(item.part.id);
        progressed = true;
        i -= 1;
      }
    }
    if (!progressed) {
      // Fallback: let final validateStructure report any anomaly.
      ordered.push(...pending);
      break;
    }
  }
  return ordered;
}

function applyPatchInternal(current, patch, nextRevision, nextOrigin) {
  if (patch.baseRevision !== current.revision) {
    throw new LightcraftSchemaError(
      "REVISION_CONFLICT",
      `Patch baseRevision (${patch.baseRevision}) does not match current revision (${current.revision}).`
    );
  }

  const draft = structuredClone(current);
  const inverseOps = [];

  const prependInverse = (ops) => {
    for (let i = ops.length - 1; i >= 0; i -= 1) {
      inverseOps.unshift(ops[i]);
    }
  };

  for (let i = 0; i < patch.ops.length; i += 1) {
    const op = patch.ops[i];
    if (op.op === "add_part") {
      if (draft.parts.some((p) => p.id === op.part.id)) {
        throw new LightcraftSchemaError("DUPLICATE_ID", `Part "${op.part.id}" already exists.`);
      }
      const partCopy = structuredClone(op.part);
      const insertAt = op.index === undefined
        ? draft.parts.length
        : Math.min(op.index, draft.parts.length);
      draft.parts.splice(insertAt, 0, partCopy);
      prependInverse([{ op: "remove_part", id: partCopy.id, cascade: false }]);
    } else if (op.op === "update_part") {
      const idx = draft.parts.findIndex((p) => p.id === op.id);
      if (idx === -1) {
        throw new LightcraftSchemaError("MISSING_PART", `Cannot update missing part "${op.id}".`);
      }
      const before = draft.parts[idx];
      const rollbackSet = {};
      const candidate = structuredClone(before);
      for (const [k, v] of Object.entries(op.set)) {
        rollbackSet[k] = structuredClone(before[k]);
        candidate[k] = structuredClone(v);
      }
      // If shape changes away from lathe and profile wasn't explicitly cleared, clear it automatically
      if (hasOwn(op.set, "shape") && op.set.shape !== "lathe" && !hasOwn(op.set, "profile")) {
        if (before.profile !== null) {
          rollbackSet.profile = structuredClone(before.profile);
          candidate.profile = null;
        }
      }
      draft.parts[idx] = normalizePart(candidate, `patch.ops[${i}].set`);
      prependInverse([{ op: "update_part", id: op.id, set: rollbackSet }]);
    } else if (op.op === "remove_part") {
      const exists = draft.parts.some((p) => p.id === op.id);
      if (!exists) {
        throw new LightcraftSchemaError("MISSING_PART", `Cannot remove missing part "${op.id}".`);
      }
      const children = draft.parts.filter((p) => p.parentId === op.id);
      const touchingRels = draft.relations.filter((r) => r.from === op.id || r.to === op.id);
      if (!op.cascade && (children.length > 0 || touchingRels.length > 0)) {
        throw new LightcraftSchemaError(
          "PART_IN_USE",
          `Part "${op.id}" has ${children.length} child part(s) and ${touchingRels.length} relation(s); set cascade=true to remove them together.`
        );
      }
      const toRemoveIds = op.cascade ? collectDescendants(draft.parts, op.id) : new Set([op.id]);
      const removedParts = [];
      const keptParts = [];
      const keptOrigIndices = [];
      draft.parts.forEach((p, idx) => {
        if (toRemoveIds.has(p.id)) {
          removedParts.push({ index: idx, part: structuredClone(p) });
        } else {
          keptParts.push(p);
          keptOrigIndices.push(idx);
        }
      });
      const removedRels = [];
      const keptRels = [];
      draft.relations.forEach((r, idx) => {
        if (toRemoveIds.has(r.from) || toRemoveIds.has(r.to)) {
          removedRels.push({ index: idx, relation: structuredClone(r) });
        } else {
          keptRels.push(r);
        }
      });
      draft.parts = keptParts;
      draft.relations = keptRels;

      // Inverse restores parts parents-first while computing each insertion
      // index against the live kept+placed original-index list so BOTH
      // intermediate validity (parent before child) AND exact original array
      // order hold for arbitrary permutations and nesting depths.
      const restorePartOps = sortRemovedPartsParentsFirst(removedParts).map((entry) => {
        let pos = 0;
        while (pos < keptOrigIndices.length && keptOrigIndices[pos] < entry.index) {
          pos += 1;
        }
        keptOrigIndices.splice(pos, 0, entry.index);
        return {
          op: "add_part",
          part: entry.part,
          index: pos,
        };
      });
      const restoreRelOps = removedRels.map((entry) => ({
        op: "add_relation",
        relation: entry.relation,
        index: entry.index,
      }));
      prependInverse([...restorePartOps, ...restoreRelOps]);
    } else if (op.op === "add_relation") {
      if (draft.relations.some((r) => r.id === op.relation.id)) {
        throw new LightcraftSchemaError("DUPLICATE_ID", `Relation "${op.relation.id}" already exists.`);
      }
      const relCopy = structuredClone(op.relation);
      const insertAt = op.index === undefined
        ? draft.relations.length
        : Math.min(op.index, draft.relations.length);
      draft.relations.splice(insertAt, 0, relCopy);
      prependInverse([{ op: "remove_relation", id: relCopy.id }]);
    } else if (op.op === "update_relation") {
      const idx = draft.relations.findIndex((r) => r.id === op.id);
      if (idx === -1) {
        throw new LightcraftSchemaError("MISSING_RELATION", `Cannot update missing relation "${op.id}".`);
      }
      const before = draft.relations[idx];
      const rollbackSet = {};
      const candidate = structuredClone(before);
      for (const [k, v] of Object.entries(op.set)) {
        rollbackSet[k] = structuredClone(before[k]);
        candidate[k] = structuredClone(v);
      }
      if (hasOwn(op.set, "kind") && op.set.kind !== "mirror" && !hasOwn(op.set, "mirrorPlane")) {
        if (before.mirrorPlane !== null) {
          rollbackSet.mirrorPlane = before.mirrorPlane;
          candidate.mirrorPlane = null;
        }
      }
      draft.relations[idx] = normalizeRelation(candidate, `patch.ops[${i}].set`);
      prependInverse([{ op: "update_relation", id: op.id, set: rollbackSet }]);
    } else if (op.op === "remove_relation") {
      const idx = draft.relations.findIndex((r) => r.id === op.id);
      if (idx === -1) {
        throw new LightcraftSchemaError("MISSING_RELATION", `Cannot remove missing relation "${op.id}".`);
      }
      const removed = structuredClone(draft.relations[idx]);
      draft.relations.splice(idx, 1);
      prependInverse([{ op: "add_relation", relation: removed, index: idx }]);
    } else if (op.op === "set_meta") {
      const rollbackSet = {};
      for (const [k, v] of Object.entries(op.set)) {
        rollbackSet[k] = draft[k];
        draft[k] = v;
      }
      prependInverse([{ op: "set_meta", set: rollbackSet }]);
    }
  }

  draft.revision = nextRevision;
  draft.origin = nextOrigin;
  const validatedNext = validateStructure(draft);

  // Guard: cascade removals could produce more inverse ops than MAX_PATCH_OPS for large subtrees,
  // so only enforce serialized size + op schema safety cleanly on inverse when within MAX_PATCH_OPS.
  // For undo/redo envelopes we cap inverse ops at MAX_PARTS + MAX_RELATIONS + 1.
  const inverse = {
    schemaVersion: LIGHTCRAFT_SCHEMA_VERSION,
    baseRevision: validatedNext.revision,
    origin: current.origin,
    reason: patch.reason ? `undo:${patch.reason}`.slice(0, QUOTAS.MAX_REASON_LEN) : "undo",
    ops: inverseOps,
  };

  return { structure: validatedNext, patch, inverse };
}

function applyPatch(structure, rawPatch) {
  const current = validateStructure(structure);
  const patch = validatePatch(rawPatch);
  const nextRevision = current.revision + 1;
  if (nextRevision > QUOTAS.REVISION_RANGE[1]) {
    throw new LightcraftSchemaError("QUOTA_EXCEEDED", `Revision exceeds max ${QUOTAS.REVISION_RANGE[1]}.`);
  }
  return applyPatchInternal(current, patch, nextRevision, patch.origin);
}

function validateInversePatch(raw) {
  assertObjectSafeTree(raw, "inverse");
  if (!isPlainObject(raw)) {
    throw new LightcraftSchemaError("INVALID_PATCH", "Inverse patch must be a plain object.");
  }
  assertAllowedKeys(raw, PATCH_KEYS, "inverse");
  if (raw.schemaVersion !== LIGHTCRAFT_SCHEMA_VERSION) {
    throw new LightcraftSchemaError("UNSUPPORTED_VERSION", "Unsupported inverse schemaVersion.");
  }
  const baseRevision = assertIntRange(raw.baseRevision, QUOTAS.REVISION_RANGE, "inverse.baseRevision");
  const origin = assertEnum(raw.origin, ENUMS.ORIGIN_KINDS, "inverse.origin");
  const reason = raw.reason === undefined
    ? ""
    : assertSafeText(raw.reason, "inverse.reason", QUOTAS.MAX_REASON_LEN, true);
  if (!Array.isArray(raw.ops) || raw.ops.length < 1) {
    throw new LightcraftSchemaError("INVALID_PATCH", "inverse.ops must be a non-empty array.");
  }
  const maxInverseOps = QUOTAS.MAX_PARTS + QUOTAS.MAX_RELATIONS + QUOTAS.MAX_PATCH_OPS;
  if (raw.ops.length > maxInverseOps) {
    throw new LightcraftSchemaError("QUOTA_EXCEEDED", `inverse.ops (${raw.ops.length}) exceeds max ${maxInverseOps}.`);
  }
  const ops = raw.ops.map((op, i) => validatePatchOp(op, `inverse.ops[${i}]`));
  return {
    schemaVersion: LIGHTCRAFT_SCHEMA_VERSION,
    baseRevision,
    origin,
    reason,
    ops,
  };
}

function createHistory(initialStructure) {
  const current = validateStructure(initialStructure);
  return {
    schemaVersion: LIGHTCRAFT_SCHEMA_VERSION,
    seq: 0,
    current,
    undoStack: [],
    redoStack: [],
  };
}

function validateHistoryEntry(raw, path) {
  if (!isPlainObject(raw)) {
    throw new LightcraftSchemaError("INVALID_HISTORY", `${path} must be a plain object.`);
  }
  assertAllowedKeys(raw, HISTORY_ENTRY_KEYS, path);
  return {
    patch: validatePatch(raw.patch),
    inverse: validateInversePatch(raw.inverse),
    beforeRevision: assertIntRange(raw.beforeRevision, QUOTAS.REVISION_RANGE, `${path}.beforeRevision`),
    afterRevision: assertIntRange(raw.afterRevision, QUOTAS.REVISION_RANGE, `${path}.afterRevision`),
  };
}

function validateHistory(raw) {
  assertObjectSafeTree(raw, "history");
  if (!isPlainObject(raw)) {
    throw new LightcraftSchemaError("INVALID_HISTORY", "History must be a plain object.");
  }
  assertAllowedKeys(raw, HISTORY_KEYS, "history");
  if (raw.schemaVersion !== LIGHTCRAFT_SCHEMA_VERSION) {
    throw new LightcraftSchemaError("UNSUPPORTED_VERSION", "Unsupported history schemaVersion.");
  }
  const seq = assertIntRange(raw.seq, QUOTAS.SEQ_RANGE, "history.seq");
  const current = validateStructure(raw.current);
  if (!Array.isArray(raw.undoStack) || !Array.isArray(raw.redoStack)) {
    throw new LightcraftSchemaError("INVALID_HISTORY", "undoStack and redoStack must be arrays.");
  }
  if (raw.undoStack.length > QUOTAS.MAX_HISTORY_ENTRIES || raw.redoStack.length > QUOTAS.MAX_HISTORY_ENTRIES) {
    throw new LightcraftSchemaError("QUOTA_EXCEEDED", `History stacks exceed max ${QUOTAS.MAX_HISTORY_ENTRIES} entries.`);
  }
  const undoStack = raw.undoStack.map((e, i) => validateHistoryEntry(e, `history.undoStack[${i}]`));
  const redoStack = raw.redoStack.map((e, i) => validateHistoryEntry(e, `history.redoStack[${i}]`));

  // Verify revision continuity across stacks relative to current.
  let expectedUndoRev = current.revision;
  for (let i = undoStack.length - 1; i >= 0; i -= 1) {
    if (undoStack[i].afterRevision !== expectedUndoRev) {
      throw new LightcraftSchemaError(
        "INVALID_HISTORY",
        `undoStack[${i}] afterRevision (${undoStack[i].afterRevision}) does not match expected ${expectedUndoRev}.`
      );
    }
    expectedUndoRev = undoStack[i].beforeRevision;
  }
  let expectedRedoRev = current.revision;
  for (let i = redoStack.length - 1; i >= 0; i -= 1) {
    if (redoStack[i].beforeRevision !== expectedRedoRev) {
      throw new LightcraftSchemaError(
        "INVALID_HISTORY",
        `redoStack[${i}] beforeRevision (${redoStack[i].beforeRevision}) does not match expected ${expectedRedoRev}.`
      );
    }
    expectedRedoRev = redoStack[i].afterRevision;
  }

  const normalized = {
    schemaVersion: LIGHTCRAFT_SCHEMA_VERSION,
    seq,
    current,
    undoStack,
    redoStack,
  };
  assertSerializedByteLimit(normalized, "history");
  return normalized;
}

function commitPatch(rawHistory, rawPatch) {
  const history = validateHistory(rawHistory);
  const { structure: next, patch, inverse } = applyPatch(history.current, rawPatch);
  const nextSeq = history.seq + 1;
  if (nextSeq > QUOTAS.SEQ_RANGE[1]) {
    throw new LightcraftSchemaError("QUOTA_EXCEEDED", `History seq exceeds max ${QUOTAS.SEQ_RANGE[1]}.`);
  }
  const entry = {
    patch,
    inverse,
    beforeRevision: history.current.revision,
    afterRevision: next.revision,
  };
  const undoStack = [...history.undoStack, entry];
  while (undoStack.length > QUOTAS.MAX_HISTORY_ENTRIES) {
    undoStack.shift();
  }
  const nextHistory = {
    schemaVersion: LIGHTCRAFT_SCHEMA_VERSION,
    seq: nextSeq,
    current: next,
    undoStack,
    redoStack: [],
  };
  assertSerializedByteLimit(nextHistory, "history");
  return nextHistory;
}

function undoHistory(rawHistory) {
  const history = validateHistory(rawHistory);
  if (history.undoStack.length === 0) {
    throw new LightcraftSchemaError("NOTHING_TO_UNDO", "Undo stack is empty.");
  }
  const nextSeq = history.seq + 1;
  if (nextSeq > QUOTAS.SEQ_RANGE[1]) {
    throw new LightcraftSchemaError("QUOTA_EXCEEDED", `History seq exceeds max ${QUOTAS.SEQ_RANGE[1]}.`);
  }
  const undoStack = history.undoStack.slice();
  const entry = undoStack.pop();
  const { structure: restored } = applyPatchInternal(
    history.current,
    entry.inverse,
    entry.beforeRevision,
    entry.inverse.origin
  );
  const redoStack = [...history.redoStack, entry];
  const nextHistory = {
    schemaVersion: LIGHTCRAFT_SCHEMA_VERSION,
    seq: nextSeq,
    current: restored,
    undoStack,
    redoStack,
  };
  assertSerializedByteLimit(nextHistory, "history");
  return nextHistory;
}

function redoHistory(rawHistory) {
  const history = validateHistory(rawHistory);
  if (history.redoStack.length === 0) {
    throw new LightcraftSchemaError("NOTHING_TO_REDO", "Redo stack is empty.");
  }
  const nextSeq = history.seq + 1;
  if (nextSeq > QUOTAS.SEQ_RANGE[1]) {
    throw new LightcraftSchemaError("QUOTA_EXCEEDED", `History seq exceeds max ${QUOTAS.SEQ_RANGE[1]}.`);
  }
  const redoStack = history.redoStack.slice();
  const entry = redoStack.pop();
  const { structure: reapplied } = applyPatchInternal(
    history.current,
    entry.patch,
    entry.afterRevision,
    entry.patch.origin
  );
  const undoStack = [...history.undoStack, entry];
  const nextHistory = {
    schemaVersion: LIGHTCRAFT_SCHEMA_VERSION,
    seq: nextSeq,
    current: reapplied,
    undoStack,
    redoStack,
  };
  assertSerializedByteLimit(nextHistory, "history");
  return nextHistory;
}

function serializeStructure(structure) {
  const normalized = validateStructure(structure);
  return JSON.stringify(normalized);
}

function parseStructure(jsonText) {
  if (typeof jsonText !== "string") {
    throw new LightcraftSchemaError("INVALID_JSON", "Input must be a JSON string.");
  }
  const bytes = Buffer.byteLength(jsonText, "utf8");
  if (bytes > QUOTAS.MAX_SERIALIZED_BYTES) {
    throw new LightcraftSchemaError(
      "QUOTA_EXCEEDED",
      `Input JSON (${bytes} bytes) exceeds limit ${QUOTAS.MAX_SERIALIZED_BYTES}.`
    );
  }
  let parsed;
  try {
    parsed = JSON.parse(jsonText);
  } catch (err) {
    throw new LightcraftSchemaError("INVALID_JSON", `Malformed JSON: ${err.message}`);
  }
  return validateStructure(parsed);
}

function serializeHistory(history) {
  const normalized = validateHistory(history);
  return JSON.stringify(normalized);
}

function parseHistory(jsonText) {
  if (typeof jsonText !== "string") {
    throw new LightcraftSchemaError("INVALID_JSON", "History input must be a JSON string.");
  }
  const bytes = Buffer.byteLength(jsonText, "utf8");
  if (bytes > QUOTAS.MAX_SERIALIZED_BYTES) {
    throw new LightcraftSchemaError(
      "QUOTA_EXCEEDED",
      `History JSON (${bytes} bytes) exceeds limit ${QUOTAS.MAX_SERIALIZED_BYTES}.`
    );
  }
  let parsed;
  try {
    parsed = JSON.parse(jsonText);
  } catch (err) {
    throw new LightcraftSchemaError("INVALID_JSON", `Malformed history JSON: ${err.message}`);
  }
  return validateHistory(parsed);
}

// Geometry signature excludes human display labels, origin and revision counters
// so renaming a part/object never alters structural identity.
function computeGeometrySignature(structure) {
  const clean = validateStructure(structure);
  const canonical = {
    hue: clean.hue,
    accent: clean.accent,
    seed: clean.seed,
    parts: clean.parts.map((p) => ({
      id: p.id,
      shape: p.shape,
      parentId: p.parentId,
      localPos: p.localPos,
      localRotDeg: p.localRotDeg,
      localScale: p.localScale,
      pivot: p.pivot,
      hue: p.hue,
      opacity: p.opacity,
      solid: p.solid,
      profile: p.profile,
    })),
    relations: clean.relations.map((r) => ({
      id: r.id,
      kind: r.kind,
      from: r.from,
      to: r.to,
      fromAnchor: r.fromAnchor,
      toAnchor: r.toAnchor,
      axis: r.axis,
      strength: r.strength,
      mirrorPlane: r.mirrorPlane,
    })),
  };
  return crypto.createHash("sha256").update(JSON.stringify(canonical), "utf8").digest("hex");
}

// Pure math helper: computes deterministic 3D world-space origin/rotation matrix
// for each part using Euler Z-Y-X composition over validated local frames.
function eulerDegToMat3([rxDeg, ryDeg, rzDeg]) {
  const d = Math.PI / 180;
  const cx = Math.cos(rxDeg * d);
  const sx = Math.sin(rxDeg * d);
  const cy = Math.cos(ryDeg * d);
  const sy = Math.sin(ryDeg * d);
  const cz = Math.cos(rzDeg * d);
  const sz = Math.sin(rzDeg * d);
  // R = Rz * Ry * Rx (row-major 3x3)
  return [
    cz * cy, cz * sy * sx - sz * cx, cz * sy * cx + sz * sx,
    sz * cy, sz * sy * sx + cz * cx, sz * sy * cx - cz * sx,
    -sy, cy * sx, cy * cx,
  ];
}

function mulMat3(a, b) {
  return [
    a[0] * b[0] + a[1] * b[3] + a[2] * b[6],
    a[0] * b[1] + a[1] * b[4] + a[2] * b[7],
    a[0] * b[2] + a[1] * b[5] + a[2] * b[8],
    a[3] * b[0] + a[4] * b[3] + a[5] * b[6],
    a[3] * b[1] + a[4] * b[4] + a[5] * b[7],
    a[3] * b[2] + a[4] * b[5] + a[5] * b[8],
    a[6] * b[0] + a[7] * b[3] + a[8] * b[6],
    a[6] * b[1] + a[7] * b[4] + a[8] * b[7],
    a[6] * b[2] + a[7] * b[5] + a[8] * b[8],
  ];
}

function mulMat3Vec3(m, v) {
  return [
    m[0] * v[0] + m[1] * v[1] + m[2] * v[2],
    m[3] * v[0] + m[4] * v[1] + m[5] * v[2],
    m[6] * v[0] + m[7] * v[1] + m[8] * v[2],
  ];
}

function evaluateWorldTransforms(structure) {
  const clean = validateStructure(structure);
  const byId = new Map(clean.parts.map((p) => [p.id, p]));
  const cache = new Map();

  const resolve = (id) => {
    if (cache.has(id)) return cache.get(id);
    const part = byId.get(id);
    const localRot = eulerDegToMat3(part.localRotDeg);
    let result;
    if (!part.parentId) {
      result = {
        worldPos: part.localPos.map(round4),
        worldRot: localRot.map(round4),
        depth: 0,
        path: [part.id],
      };
    } else {
      const parent = resolve(part.parentId);
      const offset = mulMat3Vec3(parent.worldRot, part.localPos);
      result = {
        worldPos: [
          round4(parent.worldPos[0] + offset[0]),
          round4(parent.worldPos[1] + offset[1]),
          round4(parent.worldPos[2] + offset[2]),
        ],
        worldRot: mulMat3(parent.worldRot, localRot).map(round4),
        depth: parent.depth + 1,
        path: [...parent.path, part.id],
      };
    }
    cache.set(id, result);
    return result;
  };

  const out = {};
  for (const part of clean.parts) {
    out[part.id] = resolve(part.id);
  }
  return out;
}

module.exports = {
  LIGHTCRAFT_SCHEMA_VERSION,
  QUOTAS,
  ENUMS,
  LightcraftSchemaError,
  validateStructure,
  validatePatch,
  validateHistory,
  applyPatch,
  createHistory,
  commitPatch,
  undoHistory,
  redoHistory,
  serializeStructure,
  parseStructure,
  serializeHistory,
  parseHistory,
  computeGeometrySignature,
  evaluateWorldTransforms,
  cloneStructure,
};
