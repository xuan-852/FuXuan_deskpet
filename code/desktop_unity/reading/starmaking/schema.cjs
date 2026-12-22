"use strict";

const STARMAKING_SCHEMA_VERSION = "fx.starmaking.v1";

const QUOTAS = Object.freeze({
  MAX_QUESTION_BYTES: 1200,
  MAX_PREVIOUS_SCENE_BYTES: 24000,
  MIN_NODES: 2,
  MAX_NODES: 24,
  MAX_EDGES: 36,
  MIN_PHASES: 1,
  MAX_PHASES: 6,
  MAX_ID_LEN: 32,
  MAX_TITLE_LEN: 48,
  MAX_NARRATION_LEN: 140,
  MAX_MUTATION_SUMMARY_LEN: 140,
  MAX_LABEL_LEN: 24,
  MAX_PHASE_TITLE_LEN: 36,
  POS_X: [-1.0, 1.0],
  POS_Y: [-0.85, 0.85],
  POS_Z: [-0.85, 0.85],
  SCALE: [0.04, 0.95],
  ROT_DEG: [-360, 360],
  SPIN_DEG_SEC: [-45, 45],
  WHITESPACE_RATIO: [0.2, 0.8],
  EDGE_WEIGHT: [0.1, 1.0],
  ARC_LIFT: [-0.45, 0.45],
  PULSE_SPEED: [0, 3.0],
  PHASE_DURATION_SEC: [0.3, 12.0],
  MIN_BIRTH_ORDER: 0,
  MAX_BIRTH_ORDER: 23,
  MIN_TTL_MS: 1000,
  MAX_TTL_MS: 120000,
  DEFAULT_TTL_MS: 45000,
});

const ENUMS = Object.freeze({
  OPS: Object.freeze(["add", "keep", "morph", "remove"]),
  FORMS: Object.freeze(["core-star", "orb", "polyhedron", "prism", "ring", "disc", "lattice", "arch"]),
  TIERS: Object.freeze(["primary", "secondary", "ambient"]),
  MATERIALS: Object.freeze(["starlight-solid", "translucent-veil", "wire-filigree", "prism-glass", "ember-dust"]),
  TONES: Object.freeze(["gold", "jade", "violet", "rose", "ice", "amber", "crimson"]),
  RELATIONS: Object.freeze(["flow", "orbit", "tension", "hierarchy", "split", "barrier"]),
  GESTURE_HINTS: Object.freeze(["weave", "gather", "balance", "split", "reveal", "settle"]),
  COMPOSITION_BIAS: Object.freeze(["centered", "bilateral", "layered-depth", "orbital", "stacked"]),
});

// Shared physical stage calibration relative to Model3DRenderer.isolatedWorldOrigin = (0, -200, 0).
// Camera faces +Z from -Z, so negative Z in Unity stage space floats closer to the viewer.
const STAGE_COORDINATE_CONTRACT = Object.freeze({
  anchorOffsetMeters: Object.freeze([0.0, 1.08, -0.34]),
  halfExtentsMeters: Object.freeze([0.36, 0.26, 0.18]),
  modelLayer: 30,
  overlayCameraLooksFromNegativeZ: true,
});

const UNSAFE_STRING_PATTERNS = [
  /<\s*\/?\s*script/i,
  /<\s*iframe/i,
  /javascript\s*:/i,
  /vbscript\s*:/i,
  /data\s*:\s*text\/html/i,
  /\beval\s*\(/i,
  /\bFunction\s*\(/,
  /\brequire\s*\(/i,
  /\bimport\s+[\w*{]/,
  /\bchild_process\b/i,
  /\bprocess\.env\b/i,
  /\b(?:https?|wss?|ftp|file):\/\//i,
  /(?:^|[\s"'`(])[A-Za-z]:\\/,
  /\\\\[A-Za-z0-9_.$ -]+\\/,
  /(?:^|[\s"'`(])\/(?:etc|usr|var|bin|proc|Users|Windows)\//i,
  /(?:\.\.[\\/]){1,}/,
  /__proto__|constructor\.prototype/i,
  /\0/,
];

const FORBIDDEN_KEYS = new Set([
  "script",
  "code",
  "js",
  "shaderCode",
  "eval",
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
  "__proto__",
  "constructor",
  "prototype",
]);

class StarMakingError extends Error {
  constructor(code, message, detail = undefined) {
    super(message);
    this.name = code === "CANCELLED" ? "AbortError" : "StarMakingError";
    this.code = code;
    if (detail !== undefined) this.detail = detail;
  }
}

function isPlainObject(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function assertSafeKeyTree(value, path = "root", depth = 0) {
  if (depth > 8) {
    throw new StarMakingError("UNSAFE_PAYLOAD", `Nesting depth exceeded at ${path}.`);
  }
  if (Array.isArray(value)) {
    for (let i = 0; i < value.length; i += 1) {
      assertSafeKeyTree(value[i], `${path}[${i}]`, depth + 1);
    }
    return;
  }
  if (isPlainObject(value)) {
    for (const key of Object.keys(value)) {
      if (FORBIDDEN_KEYS.has(key)) {
        throw new StarMakingError("UNSAFE_PAYLOAD", `Forbidden key "${key}" at ${path}.`);
      }
      assertSafeKeyTree(value[key], `${path}.${key}`, depth + 1);
    }
  }
}

function assertSafeString(value, fieldName, maxLen, allowEmpty = false) {
  if (typeof value !== "string") {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", `${fieldName} must be a string.`);
  }
  const trimmed = value.trim();
  if (!allowEmpty && trimmed.length === 0) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", `${fieldName} must be non-empty.`);
  }
  if (trimmed.length > maxLen) {
    throw new StarMakingError("QUOTA_EXCEEDED", `${fieldName} exceeds max length ${maxLen}.`);
  }
  for (const rx of UNSAFE_STRING_PATTERNS) {
    if (rx.test(trimmed)) {
      throw new StarMakingError("UNSAFE_PAYLOAD", `${fieldName} contains forbidden pattern.`);
    }
  }
  return trimmed;
}

function assertSafeId(value, fieldName) {
  const id = assertSafeString(value, fieldName, QUOTAS.MAX_ID_LEN, false);
  if (!/^[a-zA-Z0-9_-]{1,32}$/.test(id)) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", `${fieldName} ("${id}") must match ^[a-zA-Z0-9_-]{1,32}$.`);
  }
  return id;
}

function assertEnum(value, allowed, fieldName) {
  if (typeof value !== "string" || !allowed.includes(value)) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", `${fieldName} has invalid enum value "${String(value)}".`);
  }
  return value;
}

function assertFiniteRange(value, min, max, fieldName) {
  if (typeof value !== "number" || !Number.isFinite(value)) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", `${fieldName} must be a finite number.`);
  }
  if (value < min || value > max) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", `${fieldName} (${value}) out of range [${min}, ${max}].`);
  }
  return Math.round(value * 10000) / 10000;
}

function assertVec3(vec, boundsX, boundsY, boundsZ, fieldName) {
  if (!Array.isArray(vec) || vec.length !== 3) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", `${fieldName} must be a 3-element number array.`);
  }
  return [
    assertFiniteRange(vec[0], boundsX[0], boundsX[1], `${fieldName}[0]`),
    assertFiniteRange(vec[1], boundsY[0], boundsY[1], `${fieldName}[1]`),
    assertFiniteRange(vec[2], boundsZ[0], boundsZ[1], `${fieldName}[2]`),
  ];
}

function validateAndNormalizeScene(raw, { previousScene = null } = {}) {
  if (!isPlainObject(raw)) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", "Scene root must be a plain JSON object.");
  }
  assertSafeKeyTree(raw, "scene");

  const title = assertSafeString(raw.title, "title", QUOTAS.MAX_TITLE_LEN, false);
  const narration = assertSafeString(raw.narration, "narration", QUOTAS.MAX_NARRATION_LEN, false);
  const mutationSummary = raw.mutationSummary == null
    ? ""
    : assertSafeString(raw.mutationSummary, "mutationSummary", QUOTAS.MAX_MUTATION_SUMMARY_LEN, true);

  const compositionBias = raw.compositionBias == null
    ? "layered-depth"
    : assertEnum(raw.compositionBias, ENUMS.COMPOSITION_BIAS, "compositionBias");

  const whitespaceRatio = raw.whitespaceRatio == null
    ? 0.42
    : assertFiniteRange(raw.whitespaceRatio, QUOTAS.WHITESPACE_RATIO[0], QUOTAS.WHITESPACE_RATIO[1], "whitespaceRatio");

  if (!Array.isArray(raw.nodes)) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", "nodes must be an array.");
  }
  if (raw.nodes.length < QUOTAS.MIN_NODES) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", `nodes count (${raw.nodes.length}) < minimum ${QUOTAS.MIN_NODES}.`);
  }
  if (raw.nodes.length > QUOTAS.MAX_NODES) {
    throw new StarMakingError("QUOTA_EXCEEDED", `nodes count (${raw.nodes.length}) > maximum ${QUOTAS.MAX_NODES}.`);
  }

  const prevMap = new Map();
  if (previousScene && Array.isArray(previousScene.nodes)) {
    for (const pn of previousScene.nodes) {
      if (pn && typeof pn.id === "string" && pn.op !== "remove") {
        prevMap.set(pn.id, pn);
      }
    }
  }

  const nodeIds = new Set();
  const activeNodeIds = new Set();
  let primaryCount = 0;
  let nonRemoveCount = 0;

  const nodes = raw.nodes.map((node, index) => {
    const p = `nodes[${index}]`;
    if (!isPlainObject(node)) {
      throw new StarMakingError("INVALID_MODEL_OUTPUT", `${p} must be an object.`);
    }
    const id = assertSafeId(node.id, `${p}.id`);
    if (nodeIds.has(id)) {
      throw new StarMakingError("INVALID_MODEL_OUTPUT", `Duplicate node id "${id}".`);
    }
    nodeIds.add(id);

    const prevNode = prevMap.get(id) || null;
    const op = assertEnum(node.op || "add", ENUMS.OPS, `${p}.op`);
    if (!previousScene && (op === "keep" || op === "morph" || op === "remove")) {
      throw new StarMakingError("INVALID_MODEL_OUTPUT", `${p}.op="${op}" requires a previousScene.`);
    }

    const canInherit = op === "keep" || op === "morph" || op === "remove";
    const pick = (field, removeFallback) => {
      if (node[field] != null) return node[field];
      if (canInherit && prevNode && prevNode[field] != null) return prevNode[field];
      if (op === "remove") return removeFallback;
      return node[field];
    };

    const label = assertSafeString(pick("label", ""), `${p}.label`, QUOTAS.MAX_LABEL_LEN, op === "remove");
    const form = assertEnum(pick("form", "orb"), ENUMS.FORMS, `${p}.form`);
    const tier = assertEnum(pick("tier", "ambient"), ENUMS.TIERS, `${p}.tier`);
    const material = assertEnum(pick("material", "ember-dust"), ENUMS.MATERIALS, `${p}.material`);
    const tone = assertEnum(pick("tone", "violet"), ENUMS.TONES, `${p}.tone`);

    const pos = assertVec3(pick("pos", [0, 0, 0]), QUOTAS.POS_X, QUOTAS.POS_Y, QUOTAS.POS_Z, `${p}.pos`);
    const scale = assertVec3(pick("scale", [0.1, 0.1, 0.1]), QUOTAS.SCALE, QUOTAS.SCALE, QUOTAS.SCALE, `${p}.scale`);
    const rawRot = pick("rotDeg", [0, 0, 0]);
    const rotDeg = rawRot == null
      ? [0, 0, 0]
      : assertVec3(rawRot, QUOTAS.ROT_DEG, QUOTAS.ROT_DEG, QUOTAS.ROT_DEG, `${p}.rotDeg`);
    const spinDegSec = node.spinDegSec == null
      ? [0, tier === "primary" ? 8 : 4, 0]
      : assertVec3(node.spinDegSec, QUOTAS.SPIN_DEG_SEC, QUOTAS.SPIN_DEG_SEC, QUOTAS.SPIN_DEG_SEC, `${p}.spinDegSec`);

    const birthOrder = Number.isInteger(node.birthOrder)
      ? assertFiniteRange(node.birthOrder, QUOTAS.MIN_BIRTH_ORDER, QUOTAS.MAX_BIRTH_ORDER, `${p}.birthOrder`)
      : 0;

    if (op !== "remove") {
      nonRemoveCount += 1;
      activeNodeIds.add(id);
      if (tier === "primary") primaryCount += 1;
    }

    return {
      id,
      op,
      label,
      form,
      tier,
      material,
      tone,
      pos,
      scale,
      rotDeg,
      spinDegSec,
      birthOrder,
      existedPreviously: prevMap.has(id),
    };
  });

  if (nonRemoveCount < 2) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", "Scene must keep/create at least 2 active nodes.");
  }
  if (primaryCount < 1) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", "Scene must designate at least 1 primary focal node.");
  }

  if (!Array.isArray(raw.edges)) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", "edges must be an array.");
  }
  if (raw.edges.length > QUOTAS.MAX_EDGES) {
    throw new StarMakingError("QUOTA_EXCEEDED", `edges count (${raw.edges.length}) > maximum ${QUOTAS.MAX_EDGES}.`);
  }

  const edgeIds = new Set();
  const edges = raw.edges.map((edge, index) => {
    const p = `edges[${index}]`;
    if (!isPlainObject(edge)) {
      throw new StarMakingError("INVALID_MODEL_OUTPUT", `${p} must be an object.`);
    }
    const id = assertSafeId(edge.id, `${p}.id`);
    if (edgeIds.has(id)) {
      throw new StarMakingError("INVALID_MODEL_OUTPUT", `Duplicate edge id "${id}".`);
    }
    edgeIds.add(id);

    const from = assertSafeId(edge.from, `${p}.from`);
    const to = assertSafeId(edge.to, `${p}.to`);
    if (!activeNodeIds.has(from) || !activeNodeIds.has(to)) {
      throw new StarMakingError("INVALID_MODEL_OUTPUT", `${p} references non-active or unknown node (${from} -> ${to}).`);
    }
    if (from === to) {
      throw new StarMakingError("INVALID_MODEL_OUTPUT", `${p} self-loop is disallowed.`);
    }

    const relation = assertEnum(edge.relation, ENUMS.RELATIONS, `${p}.relation`);
    const weight = assertFiniteRange(edge.weight == null ? 0.65 : edge.weight, QUOTAS.EDGE_WEIGHT[0], QUOTAS.EDGE_WEIGHT[1], `${p}.weight`);
    const arcLift = assertFiniteRange(edge.arcLift == null ? 0.08 : edge.arcLift, QUOTAS.ARC_LIFT[0], QUOTAS.ARC_LIFT[1], `${p}.arcLift`);
    const pulseSpeed = assertFiniteRange(edge.pulseSpeed == null ? 1.0 : edge.pulseSpeed, QUOTAS.PULSE_SPEED[0], QUOTAS.PULSE_SPEED[1], `${p}.pulseSpeed`);
    const tone = edge.tone == null ? null : assertEnum(edge.tone, ENUMS.TONES, `${p}.tone`);

    return { id, from, to, relation, weight, arcLift, pulseSpeed, tone };
  });

  if (!Array.isArray(raw.phases)) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", "phases must be an array.");
  }
  if (raw.phases.length < QUOTAS.MIN_PHASES) {
    throw new StarMakingError("INVALID_MODEL_OUTPUT", "phases must contain at least 1 step.");
  }
  if (raw.phases.length > QUOTAS.MAX_PHASES) {
    throw new StarMakingError("QUOTA_EXCEEDED", `phases count (${raw.phases.length}) > maximum ${QUOTAS.MAX_PHASES}.`);
  }

  const phases = raw.phases.map((phase, index) => {
    const p = `phases[${index}]`;
    if (!isPlainObject(phase)) {
      throw new StarMakingError("INVALID_MODEL_OUTPUT", `${p} must be an object.`);
    }
    const step = Number.isInteger(phase.step) ? phase.step : index + 1;
    const phaseTitle = assertSafeString(phase.title, `${p}.title`, QUOTAS.MAX_PHASE_TITLE_LEN, false);
    if (!Array.isArray(phase.focusNodeIds) || phase.focusNodeIds.length === 0) {
      throw new StarMakingError("INVALID_MODEL_OUTPUT", `${p}.focusNodeIds must be a non-empty array.`);
    }
    if (phase.focusNodeIds.length > 6) {
      throw new StarMakingError("QUOTA_EXCEEDED", `${p}.focusNodeIds exceeds 6 items.`);
    }
    const focusNodeIds = phase.focusNodeIds.map((nid, j) => {
      const cleanId = assertSafeId(nid, `${p}.focusNodeIds[${j}]`);
      if (!activeNodeIds.has(cleanId)) {
        throw new StarMakingError("INVALID_MODEL_OUTPUT", `${p}.focusNodeIds references missing/removed node "${cleanId}".`);
      }
      return cleanId;
    });
    const highlightEdgeIds = Array.isArray(phase.highlightEdgeIds)
      ? phase.highlightEdgeIds.slice(0, 8).map((eid, j) => {
          const cleanEid = assertSafeId(eid, `${p}.highlightEdgeIds[${j}]`);
          if (!edgeIds.has(cleanEid)) {
            throw new StarMakingError("INVALID_MODEL_OUTPUT", `${p}.highlightEdgeIds references missing edge "${cleanEid}".`);
          }
          return cleanEid;
        })
      : [];
    const gestureHint = assertEnum(phase.gestureHint || "weave", ENUMS.GESTURE_HINTS, `${p}.gestureHint`);
    const durationSec = assertFiniteRange(
      phase.durationSec == null ? 2.4 : phase.durationSec,
      QUOTAS.PHASE_DURATION_SEC[0],
      QUOTAS.PHASE_DURATION_SEC[1],
      `${p}.durationSec`
    );

    return {
      step,
      title: phaseTitle,
      focusNodeIds,
      highlightEdgeIds,
      gestureHint,
      durationSec,
    };
  });

  return {
    schemaVersion: STARMAKING_SCHEMA_VERSION,
    title,
    narration,
    mutationSummary,
    compositionBias,
    whitespaceRatio,
    stageContract: STAGE_COORDINATE_CONTRACT,
    nodes,
    edges,
    phases,
  };
}

function buildOllamaJsonSchema() {
  return {
    type: "object",
    required: ["title", "narration", "compositionBias", "whitespaceRatio", "nodes", "edges", "phases"],
    properties: {
      title: { type: "string" },
      narration: { type: "string" },
      mutationSummary: { type: "string" },
      compositionBias: { type: "string", enum: ENUMS.COMPOSITION_BIAS },
      whitespaceRatio: { type: "number" },
      nodes: {
        type: "array",
        items: {
          type: "object",
          required: ["id", "op", "label", "form", "tier", "material", "tone", "pos", "scale", "rotDeg", "birthOrder"],
          properties: {
            id: { type: "string" },
            op: { type: "string", enum: ENUMS.OPS },
            label: { type: "string" },
            form: { type: "string", enum: ENUMS.FORMS },
            tier: { type: "string", enum: ENUMS.TIERS },
            material: { type: "string", enum: ENUMS.MATERIALS },
            tone: { type: "string", enum: ENUMS.TONES },
            pos: { type: "array", items: { type: "number" } },
            scale: { type: "array", items: { type: "number" } },
            rotDeg: { type: "array", items: { type: "number" } },
            birthOrder: { type: "integer" },
          },
        },
      },
      edges: {
        type: "array",
        items: {
          type: "object",
          required: ["id", "from", "to", "relation", "weight", "arcLift", "pulseSpeed"],
          properties: {
            id: { type: "string" },
            from: { type: "string" },
            to: { type: "string" },
            relation: { type: "string", enum: ENUMS.RELATIONS },
            weight: { type: "number" },
            arcLift: { type: "number" },
            pulseSpeed: { type: "number" },
          },
        },
      },
      phases: {
        type: "array",
        items: {
          type: "object",
          required: ["step", "title", "focusNodeIds", "gestureHint", "durationSec"],
          properties: {
            step: { type: "integer" },
            title: { type: "string" },
            focusNodeIds: { type: "array", items: { type: "string" } },
            gestureHint: { type: "string", enum: ENUMS.GESTURE_HINTS },
            durationSec: { type: "number" },
          },
        },
      },
    },
  };
}

module.exports = {
  STARMAKING_SCHEMA_VERSION,
  QUOTAS,
  ENUMS,
  STAGE_COORDINATE_CONTRACT,
  StarMakingError,
  assertSafeString,
  validateAndNormalizeScene,
  buildOllamaJsonSchema,
};
