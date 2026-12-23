"use strict";

const { test } = require("node:test");
const assert = require("node:assert/strict");
const {
  LIGHTCRAFT_SCHEMA_VERSION,
  QUOTAS,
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
} = require("../../../code/desktop_unity/reading/starmaking/lightcraft-schema.cjs");

function teapotFixture() {
  return {
    schemaVersion: LIGHTCRAFT_SCHEMA_VERSION,
    revision: 0,
    label: "偏轴茶壶",
    origin: "author",
    hue: 28,
    accent: 46,
    seed: 103,
    parts: [
      {
        id: "body",
        label: "壶身",
        shape: "sphere",
        localPos: [0, 0, 0],
        localRotDeg: [0, 0, 0],
        localScale: [0.46, 0.36, 0.46],
        hue: 28,
      },
      {
        id: "spout",
        label: "壶嘴",
        shape: "frustum",
        parentId: "body",
        localPos: [0.34, 0.06, 0],
        localRotDeg: [0, 0, -52],
        localScale: [0.12, 0.32, 0.12],
        pivot: [0, -0.5, 0],
        hue: 28,
      },
      {
        id: "handle-arch",
        label: "壶柄",
        shape: "arch",
        parentId: "body",
        localPos: [-0.32, 0.04, 0],
        localRotDeg: [0, 0, 90],
        localScale: [0.24, 0.16, 0.08],
        hue: 36,
      },
      {
        id: "lid",
        label: "壶盖",
        shape: "hemisphere",
        parentId: "body",
        localPos: [0, 0.18, 0],
        localScale: [0.26, 0.1, 0.26],
        hue: 46,
      },
      {
        id: "knob",
        label: "盖钮",
        shape: "sphere",
        parentId: "lid",
        localPos: [0, 0.09, 0],
        localScale: [0.07, 0.07, 0.07],
        hue: 46,
      },
    ],
    relations: [
      { id: "r-spout", kind: "attach", from: "body", to: "spout", fromAnchor: [0.5, 0.1, 0], toAnchor: [0, -0.5, 0] },
      { id: "r-handle", kind: "attach", from: "body", to: "handle-arch", fromAnchor: [-0.5, 0.05, 0], toAnchor: [0, -0.5, 0] },
      { id: "r-lid", kind: "support", from: "body", to: "lid", fromAnchor: [0, 0.5, 0], toAnchor: [0, -0.5, 0] },
      { id: "r-knob", kind: "attach", from: "lid", to: "knob", fromAnchor: [0, 0.5, 0], toAnchor: [0, -0.5, 0] },
    ],
  };
}

function lanternArmFixture() {
  return {
    label: "悬臂风灯",
    hue: 266,
    accent: 45,
    parts: [
      { id: "base", shape: "box", localPos: [0, -0.3, 0], localScale: [0.34, 0.06, 0.28] },
      { id: "mast", shape: "cylinder", parentId: "base", localPos: [-0.1, 0.22, 0], localRotDeg: [0, 0, -12], localScale: [0.05, 0.48, 0.05] },
      { id: "arm-joint", shape: "empty", parentId: "mast", localPos: [0, 0.24, 0], localRotDeg: [0, 0, 12], localScale: [0.04, 0.04, 0.04] },
      { id: "beam", shape: "prism", parentId: "arm-joint", localPos: [0.22, 0, 0], localRotDeg: [0, 0, 90], localScale: [0.04, 0.44, 0.04] },
      { id: "shade", shape: "lathe", parentId: "beam", localPos: [0, -0.2, 0.05], localRotDeg: [0, 0, -90], localScale: [0.18, 0.22, 0.18],
        profile: [[0, 0.22], [0.25, 0.45], [0.75, 0.48], [1, 0.12]] },
    ],
    relations: [
      { id: "r-mast", kind: "support", from: "base", to: "mast" },
      { id: "r-hinge", kind: "hinge", from: "mast", to: "arm-joint", axis: "z", strength: 0.9 },
      { id: "r-beam", kind: "attach", from: "arm-joint", to: "beam" },
      { id: "r-shade", kind: "hinge", from: "beam", to: "shade", axis: "x", strength: 0.6 },
    ],
  };
}

function asymmetricClampFixture() {
  return {
    label: "偏置夹具",
    parts: [
      { id: "rail", shape: "box", localPos: [0, 0, 0], localScale: [0.6, 0.08, 0.14] },
      { id: "jaw-fixed", shape: "box", parentId: "rail", localPos: [-0.24, 0.14, 0], localScale: [0.08, 0.28, 0.14] },
      { id: "jaw-slide", shape: "box", parentId: "rail", localPos: [0.12, 0.14, 0], localScale: [0.08, 0.24, 0.14] },
      { id: "guide-left", shape: "cylinder", parentId: "rail", localPos: [-0.15, 0, 0.08], localScale: [0.03, 0.18, 0.03] },
      { id: "guide-right", shape: "cylinder", parentId: "rail", localPos: [0.15, 0, 0.08], localScale: [0.03, 0.18, 0.03] },
    ],
    relations: [
      { id: "r-fixed", kind: "attach", from: "rail", to: "jaw-fixed" },
      { id: "r-slide", kind: "slide", from: "rail", to: "jaw-slide", axis: "x", strength: 0.8 },
      { id: "r-mirror", kind: "mirror", from: "guide-left", to: "guide-right", mirrorPlane: "x" },
    ],
  };
}

function latheVaseFixture() {
  return {
    label: "花瓶",
    parts: [
      {
        id: "vase",
        shape: "lathe",
        localPos: [0, 0, 0],
        localScale: [0.32, 0.52, 0.32],
        profile: [[0, 0.25], [0.2, 0.48], [0.55, 0.32], [0.85, 0.18], [1, 0.26]],
      },
    ],
    relations: [],
  };
}

test("expresses diverse non-axisymmetric and coaxial shapes with exact JSON roundtrip", () => {
  for (const fixture of [teapotFixture(), lanternArmFixture(), asymmetricClampFixture(), latheVaseFixture()]) {
    const normalized = validateStructure(fixture);
    const json = serializeStructure(normalized);
    const parsed = parseStructure(json);
    assert.deepEqual(parsed, normalized);
    // Validation is idempotent.
    assert.deepEqual(validateStructure(parsed), normalized);
  }
});

test("evaluates nested off-axis local transforms with parent rotation", () => {
  const lantern = validateStructure(lanternArmFixture());
  const world = evaluateWorldTransforms(lantern);
  assert.deepEqual(world.base.path, ["base"]);
  assert.equal(world.base.depth, 0);
  assert.equal(world.shade.depth, 4);
  assert.deepEqual(world.shade.path, ["base", "mast", "arm-joint", "beam", "shade"]);
  // Spout and handle sit on opposite sides of the teapot body.
  const teapotWorld = evaluateWorldTransforms(teapotFixture());
  assert.ok(teapotWorld.spout.worldPos[0] > 0.3);
  assert.ok(teapotWorld["handle-arch"].worldPos[0] < -0.3);
  assert.ok(teapotWorld.knob.worldPos[1] > teapotWorld.lid.worldPos[1]);
  // 90-degree rotated beam shifts child shade along local -Y -> world +X.
  assert.ok(world.shade.worldPos[0] > world.beam.worldPos[0]);
  assert.ok(Math.abs(world.shade.worldPos[2] - 0.05) < 0.001);
});

test("geometry signature ignores labels, origin and revision but detects shape/pose edits", () => {
  const a = validateStructure(teapotFixture());
  const renamed = validateStructure({
    ...teapotFixture(),
    label: "另一个名字",
    origin: "model",
    revision: 7,
    parts: teapotFixture().parts.map((p) => ({ ...p, label: `改名_${p.id}` })),
  });
  assert.equal(computeGeometrySignature(a), computeGeometrySignature(renamed));

  const moved = validateStructure({
    ...teapotFixture(),
    parts: teapotFixture().parts.map((p) =>
      p.id === "spout" ? { ...p, localRotDeg: [0, 0, -30] } : p
    ),
  });
  assert.notEqual(computeGeometrySignature(a), computeGeometrySignature(moved));
});

test("undo/redo restores exact structure byte-for-byte across add, update, cascade remove and meta edits", () => {
  const initial = validateStructure(teapotFixture());
  let history = createHistory(initial);
  assert.equal(history.seq, 0);

  // Step 1: Rotate spout and add a decorative rim ring.
  history = commitPatch(history, {
    baseRevision: 0,
    origin: "user",
    reason: "抬高壶嘴并加圈足",
    ops: [
      { op: "update_part", id: "spout", set: { localRotDeg: [0, 0, -34], localPos: [0.36, 0.1, 0] } },
      { op: "add_part", part: { id: "foot-ring", shape: "torus", parentId: "body", localPos: [0, -0.19, 0], localScale: [0.22, 0.05, 0.22] } },
      { op: "add_relation", relation: { id: "r-foot", kind: "support", from: "foot-ring", to: "body" } },
      { op: "set_meta", set: { label: "改版茶壶", hue: 195 } },
    ],
  });
  assert.equal(history.current.revision, 1);
  assert.equal(history.seq, 1);
  assert.equal(history.current.parts.length, 6);

  const rev1 = structuredClone(history.current);

  // Step 2: Cascade-remove lid subtree (lid + knob + r-lid + r-knob).
  history = commitPatch(history, {
    baseRevision: 1,
    origin: "model",
    reason: "尝试无盖版本",
    ops: [{ op: "remove_part", id: "lid", cascade: true }],
  });
  assert.equal(history.current.revision, 2);
  assert.equal(history.current.parts.some((p) => p.id === "lid"), false);
  assert.equal(history.current.parts.some((p) => p.id === "knob"), false);
  assert.equal(history.current.relations.some((r) => r.id === "r-lid" || r.id === "r-knob"), false);

  // JSON roundtrip the whole history before undoing.
  history = parseHistory(serializeHistory(history));

  // Undo step 2 -> exact rev1 (including array ordering & lid/knob/relations).
  history = undoHistory(history);
  assert.equal(history.seq, 3);
  assert.deepEqual(history.current, rev1);

  // Undo step 1 -> exact initial (including revision 0).
  history = undoHistory(history);
  assert.equal(history.seq, 4);
  assert.deepEqual(history.current, initial);

  // Redo back to rev1.
  history = redoHistory(history);
  assert.equal(history.seq, 5);
  assert.deepEqual(history.current, rev1);

  // Cannot undo past empty stack or redo after new commit clears redo stack.
  history = commitPatch(history, {
    baseRevision: 1,
    origin: "user",
    reason: "切换材质色相",
    ops: [{ op: "update_part", id: "spout", set: { hue: 160 } }],
  });
  assert.equal(history.redoStack.length, 0);
  assert.throws(() => redoHistory(history), (e) => e instanceof LightcraftSchemaError && e.code === "NOTHING_TO_REDO");

  const emptyHistory = createHistory(initial);
  assert.throws(() => undoHistory(emptyHistory), (e) => e instanceof LightcraftSchemaError && e.code === "NOTHING_TO_UNDO");
});

test("rejects patch when removing referenced part without cascade and keeps original untouched", () => {
  const initial = validateStructure(teapotFixture());
  const snapshot = structuredClone(initial);
  assert.throws(
    () => applyPatch(initial, { baseRevision: 0, ops: [{ op: "remove_part", id: "lid", cascade: false }] }),
    (e) => e instanceof LightcraftSchemaError && e.code === "PART_IN_USE"
  );
  assert.deepEqual(initial, snapshot);
});

test("rejects failed mid-patch operations atomically and rejects stale baseRevision", () => {
  const initial = validateStructure(teapotFixture());
  const snapshot = structuredClone(initial);

  // Op 1 valid, op 2 introduces parent cycle -> whole patch rejected, original unchanged.
  assert.throws(
    () => applyPatch(initial, {
      baseRevision: 0,
      ops: [
        { op: "set_meta", set: { hue: 120 } },
        { op: "update_part", id: "body", set: { parentId: "knob" } },
      ],
    }),
    (e) => e instanceof LightcraftSchemaError && e.code === "CYCLE_DETECTED"
  );
  assert.deepEqual(initial, snapshot);

  // Stale baseRevision rejected.
  assert.throws(
    () => applyPatch(initial, { baseRevision: 3, ops: [{ op: "set_meta", set: { hue: 120 } }] }),
    (e) => e instanceof LightcraftSchemaError && e.code === "REVISION_CONFLICT"
  );
});

test("rejects JS reference cycles, hierarchy cycles and structural relation cycles", () => {
  // JS cyclic object.
  const jsCycle = teapotFixture();
  jsCycle.self = jsCycle;
  assert.throws(() => validateStructure(jsCycle), (e) => e.code === "CYCLE_DETECTED");

  // Self-parent cycle.
  const selfParent = teapotFixture();
  selfParent.parts[0].parentId = "body";
  assert.throws(() => validateStructure(selfParent), (e) => e.code === "CYCLE_DETECTED");

  // Multi-hop parent cycle: a -> b -> c -> a.
  const triCycle = {
    parts: [
      { id: "a", shape: "box", parentId: "c", localPos: [0, 0, 0] },
      { id: "b", shape: "box", parentId: "a", localPos: [0, 0, 0] },
      { id: "c", shape: "box", parentId: "b", localPos: [0, 0, 0] },
    ],
    relations: [],
  };
  assert.throws(() => validateStructure(triCycle), (e) => e.code === "CYCLE_DETECTED");

  // Self-relation.
  const selfRel = teapotFixture();
  selfRel.relations.push({ id: "r-self", kind: "attach", from: "body", to: "body" });
  assert.throws(() => validateStructure(selfRel), (e) => e.code === "CYCLE_DETECTED");

  // Mixed directed relation cycle: body -> lid -> knob -> body.
  const relCycle = teapotFixture();
  relCycle.relations.push({ id: "r-back", kind: "support", from: "knob", to: "body" });
  assert.throws(() => validateStructure(relCycle), (e) => e.code === "CYCLE_DETECTED");
});

test("rejects out-of-range, non-finite and malformed dimensions", () => {
  const cases = [
    (s) => { s.parts[0].localPos = [1.5, 0, 0]; },
    (s) => { s.parts[0].localPos = [NaN, 0, 0]; },
    (s) => { s.parts[0].localPos = [0, Infinity, 0]; },
    (s) => { s.parts[0].localRotDeg = [0, 0, 200]; },
    (s) => { s.parts[0].localScale = [0, 0.2, 0.2]; },
    (s) => { s.parts[0].localScale = [0.2, 2.0, 0.2]; },
    (s) => { s.parts[0].hue = 360; },
    (s) => { s.parts[0].hue = 12.5; },
    (s) => { s.parts[0].opacity = 0; },
    (s) => { s.hue = -1; },
    (s) => { s.revision = -1; },
    (s) => { s.relations[0].strength = 1.2; },
    (s) => { s.relations[0].fromAnchor = [2, 0, 0]; },
    (s) => { s.parts[0].localPos = ["0", 0, 0]; },
  ];
  for (const mutate of cases) {
    const sample = teapotFixture();
    mutate(sample);
    assert.throws(() => validateStructure(sample), (e) => e instanceof LightcraftSchemaError);
  }

  // Invalid lathe profile (decreasing y, excessive radius, missing profile, profile on non-lathe).
  assert.throws(() => validateStructure({
    parts: [{ id: "v", shape: "lathe", localPos: [0, 0, 0], profile: [[0.5, 0.2], [0.2, 0.3]] }],
  }), (e) => e.code === "INVALID_PROFILE");
  assert.throws(() => validateStructure({
    parts: [{ id: "v", shape: "lathe", localPos: [0, 0, 0], profile: [[0, 0.2], [1, 0.8]] }],
  }), (e) => e.code === "OUT_OF_RANGE");
  assert.throws(() => validateStructure({
    parts: [{ id: "v", shape: "lathe", localPos: [0, 0, 0] }],
  }), (e) => e.code === "INVALID_PROFILE");
  assert.throws(() => validateStructure({
    parts: [{ id: "v", shape: "box", localPos: [0, 0, 0], profile: [[0, 0.2], [1, 0.2]] }],
  }), (e) => e.code === "INVALID_PROFILE");
});

test("rejects over-quota parts, relations, hierarchy depth, patch ops and byte size", () => {
  // Too few / too many parts.
  assert.throws(() => validateStructure({ parts: [] }), (e) => e.code === "INVALID_STRUCTURE");
  assert.throws(() => validateStructure({
    parts: Array.from({ length: QUOTAS.MAX_PARTS + 1 }, (_, i) => ({
      id: `p${i}`, shape: "box", localPos: [0, 0, 0],
    })),
  }), (e) => e.code === "QUOTA_EXCEEDED");

  // Too many relations.
  assert.throws(() => validateStructure({
    parts: [{ id: "a", shape: "box", localPos: [0, 0, 0] }, { id: "b", shape: "box", localPos: [0.2, 0, 0] }],
    relations: Array.from({ length: QUOTAS.MAX_RELATIONS + 1 }, (_, i) => ({
      id: `r${i}`, kind: "orbit", from: "a", to: "b",
    })),
  }), (e) => e.code === "QUOTA_EXCEEDED");

  // Hierarchy depth exceeded.
  const deepChain = Array.from({ length: QUOTAS.MAX_HIERARCHY_DEPTH + 2 }, (_, i) => ({
    id: `n${i}`, shape: "empty", parentId: i === 0 ? null : `n${i - 1}`, localPos: [0.05, 0, 0],
  }));
  assert.throws(() => validateStructure({ parts: deepChain }), (e) => e.code === "QUOTA_EXCEEDED");

  // Too many patch ops.
  assert.throws(() => applyPatch(teapotFixture(), {
    baseRevision: 0,
    ops: Array.from({ length: QUOTAS.MAX_PATCH_OPS + 1 }, (_, i) => ({
      op: "set_meta", set: { seed: i },
    })),
  }), (e) => e.code === "QUOTA_EXCEEDED");

  // Serialized byte limit.
  const hugeJson = JSON.stringify({ pad: "x".repeat(QUOTAS.MAX_SERIALIZED_BYTES + 100) });
  assert.throws(() => parseStructure(hugeJson), (e) => e.code === "QUOTA_EXCEEDED");

  // History stack stays bounded to MAX_HISTORY_ENTRIES.
  let h = createHistory(teapotFixture());
  for (let i = 0; i < QUOTAS.MAX_HISTORY_ENTRIES + 4; i += 1) {
    h = commitPatch(h, { baseRevision: i, ops: [{ op: "set_meta", set: { seed: i + 1 } }] });
  }
  assert.equal(h.undoStack.length, QUOTAS.MAX_HISTORY_ENTRIES);
});

test("rejects executable scripts, URLs, paths, prototype pollution and unknown keys", () => {
  const badObjects = [
    { ...teapotFixture(), script: "alert(1)" },
    { ...teapotFixture(), eval: "1+1" },
    { ...teapotFixture(), extra: true },
    { ...teapotFixture(), label: "<script>evil()</script>" },
    { ...teapotFixture(), label: "javascript:void(0)" },
    { ...teapotFixture(), label: "eval(foo)" },
    { ...teapotFixture(), label: "https://example.com" },
    { ...teapotFixture(), label: "C:\\Windows\\system32" },
    { ...teapotFixture(), label: "../secret" },
    { ...teapotFixture(), origin: "exec" },
    Object.assign(teapotFixture(), { onRender() {} }),
  ];
  for (const obj of badObjects) {
    assert.throws(() => validateStructure(obj), (e) => e instanceof LightcraftSchemaError);
  }

  // Prototype pollution key via JSON.parse.
  const polluted = JSON.parse('{"parts":[{"id":"a","shape":"box","localPos":[0,0,0]}],"__proto__":{"polluted":true}}');
  assert.throws(() => validateStructure(polluted), (e) => e.code === "UNSAFE_PAYLOAD");

  // Non-plain class instance rejected.
  class CustomPart { constructor() { this.id = "a"; this.shape = "box"; this.localPos = [0, 0, 0]; } }
  assert.throws(() => validateStructure({ parts: [new CustomPart()] }), (e) => e.code === "UNSAFE_PAYLOAD");

  // Malformed JSON and unsupported version rejected.
  assert.throws(() => parseStructure("{not-json"), (e) => e.code === "INVALID_JSON");
  assert.throws(() => validateStructure({ ...teapotFixture(), schemaVersion: "fx.lightcraft.v99" }), (e) => e.code === "UNSUPPORTED_VERSION");
});

test("enforces mirror plane rules, unique IDs and valid endpoints", () => {
  assert.throws(() => validateStructure({
    parts: [{ id: "a", shape: "box", localPos: [0, 0, 0] }, { id: "b", shape: "box", localPos: [0.2, 0, 0] }],
    relations: [{ id: "r1", kind: "mirror", from: "a", to: "b" }],
  }), (e) => e.code === "INVALID_ENUM");

  assert.throws(() => validateStructure({
    parts: [{ id: "a", shape: "box", localPos: [0, 0, 0] }, { id: "b", shape: "box", localPos: [0.2, 0, 0] }],
    relations: [{ id: "r1", kind: "attach", from: "a", to: "b", mirrorPlane: "x" }],
  }), (e) => e.code === "INVALID_RELATION");

  assert.throws(() => validateStructure({
    parts: [{ id: "dup", shape: "box", localPos: [0, 0, 0] }, { id: "dup", shape: "sphere", localPos: [0.2, 0, 0] }],
  }), (e) => e.code === "DUPLICATE_ID");

  assert.throws(() => validateStructure({
    parts: [{ id: "a", shape: "box", localPos: [0, 0, 0] }],
    relations: [{ id: "r1", kind: "attach", from: "a", to: "missing" }],
  }), (e) => e.code === "MISSING_PART");
});

test("validates standalone patches and history revision continuity", () => {
  assert.throws(
    () => validatePatch({ baseRevision: 0, ops: [{ op: "set_meta", set: { label: "<script>x</script>" } }] }),
    (e) => e.code === "UNSAFE_PAYLOAD"
  );
  assert.throws(
    () => validatePatch({ baseRevision: 0, ops: [{ op: "update_part", id: "body", set: { hue: 999 } }] }),
    (e) => e.code === "OUT_OF_RANGE"
  );
  assert.throws(
    () => validatePatch({ baseRevision: 0, ops: [{ op: "update_relation", id: "r-spout", set: { strength: -0.1 } }] }),
    (e) => e.code === "OUT_OF_RANGE"
  );

  // Tampered history revision mismatch must be rejected.
  let h = createHistory(teapotFixture());
  h = commitPatch(h, { baseRevision: 0, ops: [{ op: "set_meta", set: { seed: 77 } }] });
  const tampered = structuredClone(h);
  tampered.undoStack[0].afterRevision = 9;
  assert.throws(() => validateHistory(tampered), (e) => e.code === "INVALID_HISTORY");

  // Shape transition away from lathe clears profile automatically and undoes cleanly.
  let vh = createHistory(latheVaseFixture());
  const origVase = structuredClone(vh.current);
  vh = commitPatch(vh, { baseRevision: 0, ops: [{ op: "update_part", id: "vase", set: { shape: "cylinder" } }] });
  assert.equal(vh.current.parts[0].shape, "cylinder");
  assert.equal(vh.current.parts[0].profile, null);
  vh = undoHistory(vh);
  assert.deepEqual(vh.current, origVase);
});

test("preserves arbitrary parent/child part order across serialization and cascade undo/redo", () => {
  const mkPartsByOrder = (order) => {
    const specs = {
      parent: {
        id: "parent",
        label: "母件",
        shape: "box",
        localPos: [0.1, 0.2, 0],
        localRotDeg: [0, 0, 90],
        localScale: [0.4, 0.2, 0.2],
      },
      child: {
        id: "child",
        label: "子件",
        shape: "sphere",
        parentId: "parent",
        localPos: [0.3, 0, 0],
        localScale: [0.15, 0.15, 0.15],
      },
      keep: {
        id: "keep",
        label: "保留件",
        shape: "cylinder",
        localPos: [-0.4, 0, 0.1],
        localScale: [0.12, 0.3, 0.12],
      },
    };
    return order.map((id) => structuredClone(specs[id]));
  };

  const permutations = [
    ["child", "parent", "keep"],
    ["parent", "child", "keep"],
    ["keep", "child", "parent"],
    ["keep", "parent", "child"],
    ["child", "keep", "parent"],
    ["parent", "keep", "child"],
  ];

  let baselineWorld = null;
  for (const order of permutations) {
    const raw = {
      label: "排列结构",
      parts: mkPartsByOrder(order),
      relations: [
        { id: "r-pc", kind: "attach", from: "parent", to: "child" },
        { id: "r-pk", kind: "orbit", from: "parent", to: "keep" },
      ],
    };
    const initial = validateStructure(raw);
    assert.deepEqual(initial.parts.map((p) => p.id), order);

    // Serialization + parse must keep the exact part array order verbatim.
    const serializedInitial = serializeStructure(initial);
    const parsedJson = JSON.parse(serializedInitial);
    assert.deepEqual(parsedJson.parts.map((p) => p.id), order);
    assert.deepEqual(parseStructure(serializedInitial), initial);

    // World transforms must be invariant to array permutation.
    const world = evaluateWorldTransforms(initial);
    if (!baselineWorld) {
      baselineWorld = world;
    } else {
      assert.deepEqual(world, baselineWorld);
    }

    // Cascade-remove parent, roundtrip serialized history, undo and verify exact original order & JSON.
    let history = createHistory(initial);
    history = commitPatch(history, {
      baseRevision: 0,
      origin: "user",
      reason: "级联删除母件",
      ops: [{ op: "remove_part", id: "parent", cascade: true }],
    });
    assert.deepEqual(history.current.parts.map((p) => p.id), ["keep"]);
    assert.deepEqual(history.current.relations, []);

    history = parseHistory(serializeHistory(history));
    history = undoHistory(history);
    assert.deepEqual(history.current.parts.map((p) => p.id), order);
    assert.deepEqual(history.current, initial);
    assert.equal(serializeStructure(history.current), serializedInitial);

    history = redoHistory(history);
    assert.deepEqual(history.current.parts.map((p) => p.id), ["keep"]);
    history = undoHistory(history);
    assert.equal(serializeStructure(history.current), serializedInitial);
  }
});

test("restores multi-level non-topological hierarchies and interleaved kept parts after cascade undo", () => {
  const initial = validateStructure({
    label: "多层逆序结构",
    parts: [
      { id: "keep-0", shape: "box", localPos: [-0.6, 0, 0] },
      { id: "greatgrandchild", shape: "sphere", parentId: "grandchild", localPos: [0, 0.1, 0] },
      { id: "keep-1", shape: "disc", localPos: [0, -0.4, 0] },
      { id: "grandchild", shape: "cone", parentId: "child", localPos: [0, 0.15, 0] },
      { id: "child", shape: "cylinder", parentId: "parent", localPos: [0.2, 0.1, 0] },
      { id: "keep-2", shape: "torus", localPos: [0.6, 0, 0] },
      { id: "parent", shape: "box", localPos: [0, 0, 0] },
      { id: "keep-3", shape: "hemisphere", parentId: "keep-0", localPos: [0, 0.1, 0] },
    ],
    relations: [
      { id: "r-keep", kind: "support", from: "keep-0", to: "keep-3" },
      { id: "r-pc", kind: "attach", from: "parent", to: "child" },
      { id: "r-cg", kind: "hinge", from: "child", to: "grandchild", axis: "z" },
      { id: "r-gg", kind: "attach", from: "grandchild", to: "greatgrandchild" },
      { id: "r-between", kind: "clear", from: "keep-1", to: "keep-2" },
    ],
  });
  const origOrder = initial.parts.map((p) => p.id);
  const origRelOrder = initial.relations.map((r) => r.id);
  const origJson = serializeStructure(initial);

  // Full 4-level subtree cascade delete of root `parent` with interleaved kept parts.
  let h = createHistory(initial);
  h = commitPatch(h, {
    baseRevision: 0,
    origin: "user",
    reason: "删除四层子树",
    ops: [{ op: "remove_part", id: "parent", cascade: true }],
  });
  assert.deepEqual(h.current.parts.map((p) => p.id), ["keep-0", "keep-1", "keep-2", "keep-3"]);
  assert.deepEqual(h.current.relations.map((r) => r.id), ["r-keep", "r-between"]);

  h = parseHistory(serializeHistory(h));
  h = undoHistory(h);
  assert.deepEqual(h.current.parts.map((p) => p.id), origOrder);
  assert.deepEqual(h.current.relations.map((r) => r.id), origRelOrder);
  assert.deepEqual(h.current, initial);
  assert.equal(serializeStructure(h.current), origJson);

  // Mid-tree cascade delete (`child` and its descendants only, leaving `parent`).
  h = commitPatch(h, {
    baseRevision: 0,
    origin: "model",
    reason: "删除中层子树",
    ops: [{ op: "remove_part", id: "child", cascade: true }],
  });
  assert.deepEqual(h.current.parts.map((p) => p.id), ["keep-0", "keep-1", "keep-2", "parent", "keep-3"]);
  assert.deepEqual(h.current.relations.map((r) => r.id), ["r-keep", "r-between"]);

  h = parseHistory(serializeHistory(h));
  h = undoHistory(h);
  assert.deepEqual(h.current.parts.map((p) => p.id), origOrder);
  assert.deepEqual(h.current.relations.map((r) => r.id), origRelOrder);
  assert.equal(serializeStructure(h.current), origJson);
});

function permutations(items) {
  if (items.length <= 1) return [items.slice()];
  const result = [];
  for (let i = 0; i < items.length; i += 1) {
    const rest = items.slice(0, i).concat(items.slice(i + 1));
    for (const perm of permutations(rest)) {
      result.push([items[i], ...perm]);
    }
  }
  return result;
}

function replayInverseStepByStep(afterState, inverse) {
  const stepDraft = structuredClone(afterState);
  for (const op of inverse.ops) {
    if (op.op === "add_part") {
      stepDraft.parts.splice(Math.min(op.index, stepDraft.parts.length), 0, structuredClone(op.part));
    } else if (op.op === "add_relation") {
      stepDraft.relations.splice(Math.min(op.index, stepDraft.relations.length), 0, structuredClone(op.relation));
    } else {
      assert.fail(`Unexpected op in cascade inverse: ${op.op}`);
    }
    // Every intermediate step must itself be a valid acyclic structure.
    validateStructure(stepDraft);
  }
  stepDraft.revision = inverse.baseRevision - 1;
  return stepDraft;
}

test("cascade delete undo preserves exact order, JSON serialization and step validity for [child,parent,keep] and all permutations", () => {
  const makeParts = () => [
    { id: "child", shape: "sphere", parentId: "parent", localPos: [0.1, 0.2, 0] },
    { id: "parent", shape: "box", parentId: null, localPos: [0, 0, 0] },
    { id: "keep", shape: "cylinder", parentId: null, localPos: [-0.3, 0, 0] },
  ];

  // Explicit BlueLake repro: [child, parent, keep].
  const repro = validateStructure({
    label: "逆序父子",
    parts: makeParts(),
    relations: [
      { id: "r-cp", kind: "attach", from: "parent", to: "child" },
    ],
  });
  const reproJson = serializeStructure(repro);
  let reproHist = createHistory(repro);
  reproHist = commitPatch(reproHist, {
    baseRevision: 0,
    reason: "级联删除 parent",
    ops: [{ op: "remove_part", id: "parent", cascade: true }],
  });
  assert.deepEqual(reproHist.current.parts.map((p) => p.id), ["keep"]);
  reproHist = parseHistory(serializeHistory(reproHist));
  const stepReplayed = replayInverseStepByStep(reproHist.current, reproHist.undoStack[0].inverse);
  assert.deepEqual(stepReplayed.parts.map((p) => p.id), ["child", "parent", "keep"]);
  reproHist = undoHistory(reproHist);
  assert.deepEqual(reproHist.current.parts.map((p) => p.id), ["child", "parent", "keep"]);
  assert.equal(serializeStructure(reproHist.current), reproJson);
  assert.deepEqual(reproHist.current, repro);

  // Exhaustive: all 3! = 6 permutations of [child, parent, keep].
  for (const order of permutations(makeParts())) {
    const initial = validateStructure({ label: "排列测试", parts: order, relations: [] });
    const initialJson = serializeStructure(initial);
    const expectedIds = initial.parts.map((p) => p.id);
    let h = createHistory(initial);
    h = commitPatch(h, { baseRevision: 0, ops: [{ op: "remove_part", id: "parent", cascade: true }] });
    h = parseHistory(serializeHistory(h));
    const replayed = replayInverseStepByStep(h.current, h.undoStack[0].inverse);
    assert.deepEqual(replayed.parts.map((p) => p.id), expectedIds);
    h = undoHistory(h);
    assert.deepEqual(h.current.parts.map((p) => p.id), expectedIds);
    assert.equal(serializeStructure(h.current), initialJson);
  }
});

test("cascade delete undo preserves exact order across all 4! multi-level permutations and interleaved relations", () => {
  const baseParts = [
    { id: "grandchild", shape: "sphere", parentId: "mid", localPos: [0.05, 0.1, 0] },
    { id: "mid", shape: "cylinder", parentId: "root", localPos: [0.1, 0.15, 0] },
    { id: "root", shape: "box", parentId: null, localPos: [0, 0, 0] },
    { id: "keep", shape: "cone", parentId: null, localPos: [-0.3, 0, 0] },
  ];

  // All 4! = 24 permutations of a 3-level hierarchy + kept sibling.
  for (const order of permutations(baseParts)) {
    const initial = validateStructure({
      label: "多层排列",
      parts: order,
      relations: [
        { id: "r-rm", kind: "support", from: "root", to: "mid" },
        { id: "r-mg", kind: "attach", from: "mid", to: "grandchild" },
      ],
    });
    const initialJson = serializeStructure(initial);
    const expectedIds = initial.parts.map((p) => p.id);
    let h = createHistory(initial);
    h = commitPatch(h, { baseRevision: 0, ops: [{ op: "remove_part", id: "root", cascade: true }] });
    assert.deepEqual(h.current.parts.map((p) => p.id), ["keep"]);
    assert.equal(h.current.relations.length, 0);
    h = parseHistory(serializeHistory(h));
    const replayed = replayInverseStepByStep(h.current, h.undoStack[0].inverse);
    assert.deepEqual(replayed.parts.map((p) => p.id), expectedIds);
    h = undoHistory(h);
    assert.deepEqual(h.current.parts.map((p) => p.id), expectedIds);
    assert.equal(serializeStructure(h.current), initialJson);
  }

  // Interleaved depth-3 hierarchy + multiple kept parts + interleaved relations + extra patch op.
  const complex = validateStructure({
    label: "深层交错",
    parts: [
      { id: "great", shape: "sphere", parentId: "child", localPos: [0.02, 0.08, 0] },
      { id: "keepA", shape: "box", parentId: null, localPos: [-0.4, 0, 0] },
      { id: "child", shape: "prism", parentId: "mid", localPos: [0.05, 0.1, 0] },
      { id: "keepB", shape: "disc", parentId: "keepA", localPos: [0, 0.12, 0] },
      { id: "mid", shape: "cylinder", parentId: "root", localPos: [0.08, 0.12, 0] },
      { id: "root", shape: "box", parentId: null, localPos: [0.2, 0, 0] },
      { id: "keepC", shape: "cone", parentId: null, localPos: [-0.2, -0.1, 0] },
    ],
    relations: [
      { id: "r0", kind: "attach", from: "mid", to: "child" },
      { id: "r1", kind: "support", from: "keepA", to: "keepB" },
      { id: "r2", kind: "hinge", from: "root", to: "mid", axis: "z" },
      { id: "r3", kind: "align", from: "keepA", to: "keepC" },
      { id: "r4", kind: "attach", from: "child", to: "great" },
    ],
  });
  const complexJson = serializeStructure(complex);
  let h = createHistory(complex);
  h = commitPatch(h, {
    baseRevision: 0,
    reason: "级联删根并新增独立件",
    ops: [
      { op: "remove_part", id: "root", cascade: true },
      { op: "add_part", part: { id: "temp", shape: "torus", parentId: null, localPos: [0.4, 0.2, 0] } },
      { op: "set_meta", set: { hue: 180 } },
    ],
  });
  assert.deepEqual(h.current.parts.map((p) => p.id), ["keepA", "keepB", "keepC", "temp"]);
  assert.deepEqual(h.current.relations.map((r) => r.id), ["r1", "r3"]);
  h = parseHistory(serializeHistory(h));
  h = undoHistory(h);
  assert.deepEqual(h.current.parts.map((p) => p.id), complex.parts.map((p) => p.id));
  assert.deepEqual(h.current.relations.map((r) => r.id), complex.relations.map((r) => r.id));
  assert.equal(serializeStructure(h.current), complexJson);
  assert.deepEqual(h.current, complex);
});
