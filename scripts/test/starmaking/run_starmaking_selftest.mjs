import assert from "node:assert/strict";
import { createRequire } from "node:module";

const require = createRequire(import.meta.url);
const {
  STARMAKING_SCHEMA_VERSION,
  StarMakingError,
  validateAndNormalizeScene,
} = require("../../../code/desktop_unity/reading/starmaking/schema.cjs");
const { createStarMakingEngine } = require("../../../code/desktop_unity/reading/starmaking/ollama_engine.cjs");
const { startStarMakingServer } = require("../../../code/desktop_unity/reading/starmaking/server.cjs");

function sampleValidScene() {
  return {
    title: "测试星图",
    narration: "测试用立体空间构造。",
    mutationSummary: "",
    compositionBias: "layered-depth",
    whitespaceRatio: 0.45,
    nodes: [
      {
        id: "n1",
        op: "add",
        label: "主核",
        form: "core-star",
        tier: "primary",
        material: "starlight-solid",
        tone: "gold",
        pos: [0, 0.1, -0.25],
        scale: [0.25, 0.25, 0.25],
        rotDeg: [10, 15, 0],
        birthOrder: 0,
      },
      {
        id: "n2",
        op: "add",
        label: "远景环",
        form: "ring",
        tier: "ambient",
        material: "wire-filigree",
        tone: "violet",
        pos: [0.15, -0.1, 0.35],
        scale: [0.42, 0.42, 0.42],
        rotDeg: [35, -20, 8],
        birthOrder: 1,
      },
    ],
    edges: [
      { id: "e1", from: "n1", to: "n2", relation: "orbit", weight: 0.8, arcLift: 0.12, pulseSpeed: 1.1 },
    ],
    phases: [
      { step: 1, title: "初凝", focusNodeIds: ["n1"], highlightEdgeIds: ["e1"], gestureHint: "weave", durationSec: 2.0 },
    ],
  };
}

async function test01_ValidatorRejectsUnsafeAndOutOfRange() {
  // 1. Valid baseline passes
  const valid = validateAndNormalizeScene(sampleValidScene());
  assert.equal(valid.schemaVersion, STARMAKING_SCHEMA_VERSION);
  assert.equal(valid.nodes.length, 2);

  // 2. Code / script / URL / file path rejected explicitly
  for (const badText of [
    "<script>alert(1)</script>",
    "https://evil.example.com/a.js",
    "C:\\Windows\\System32\\cmd.exe",
    "eval(process.env.SECRET)",
  ]) {
    const s = sampleValidScene();
    s.narration = badText;
    assert.throws(() => validateAndNormalizeScene(s), (err) => err instanceof StarMakingError && err.code === "UNSAFE_PAYLOAD");
  }

  // 3. Forbidden key rejected
  const withKey = sampleValidScene();
  withKey.script = "doBad()";
  assert.throws(() => validateAndNormalizeScene(withKey), (err) => err.code === "UNSAFE_PAYLOAD");

  // 4. Quota exceeded (> 24 nodes)
  const tooMany = sampleValidScene();
  for (let i = 3; i <= 26; i++) {
    tooMany.nodes.push({
      id: `extra_${i}`,
      op: "add",
      label: `点${i}`,
      form: "orb",
      tier: "ambient",
      material: "ember-dust",
      tone: "ice",
      pos: [0.1, 0.1, 0.1],
      scale: [0.08, 0.08, 0.08],
      rotDeg: [0, 0, 0],
      birthOrder: 1,
    });
  }
  assert.throws(() => validateAndNormalizeScene(tooMany), (err) => err.code === "QUOTA_EXCEEDED");

  // 5. Out-of-bounds & NaN rejected
  const badPos = sampleValidScene();
  badPos.nodes[0].pos = [2.5, 0, 0];
  assert.throws(() => validateAndNormalizeScene(badPos), (err) => err.code === "INVALID_MODEL_OUTPUT");

  const nanPos = sampleValidScene();
  nanPos.nodes[0].pos = [NaN, 0, 0];
  assert.throws(() => validateAndNormalizeScene(nanPos), (err) => err.code === "INVALID_MODEL_OUTPUT");
}

async function test02_AbortCancelExpiryAndOfflineExplicitFailures() {
  // 1. Offline explicit error (never fabricates preset scene!)
  const offlineEngine = createStarMakingEngine({
    fetchImpl: async () => ({ ok: false, status: 503 }),
  });
  await assert.rejects(
    offlineEngine.generateScene({ requestId: "r-off", question: "任意问题", controlEpoch: 1 }),
    (err) => err.code === "LOCAL_MODEL_OFFLINE"
  );

  // 2. Real AbortSignal cancellation
  const ac = new AbortController();
  const slowEngine = createStarMakingEngine({
    fetchImpl: (_url, { signal }) =>
      new Promise((_, reject) => {
        signal.addEventListener("abort", () => reject(Object.assign(new Error("aborted"), { name: "AbortError" })));
      }),
  });
  const pending = slowEngine.generateScene({ requestId: "r-abort", question: "任意问题", controlEpoch: 1, signal: ac.signal });
  setTimeout(() => ac.abort(), 30);
  await assert.rejects(pending, (err) => err.code === "CANCELLED");

  // 3. ControlEpoch preemption mid-flight discards late completion
  let currentEpoch = 1;
  const epochEngine = createStarMakingEngine({
    fetchImpl: async () => {
      currentEpoch = 2;
      return {
        ok: true,
        json: async () => ({
          model: "qwen3:8b",
          done: true,
          done_reason: "stop",
          response: JSON.stringify(sampleValidScene()),
        }),
      };
    },
  });
  await assert.rejects(
    epochEngine.generateScene({
      requestId: "r-epoch",
      question: "任意问题",
      controlEpoch: 1,
      epochProvider: () => currentEpoch,
    }),
    (err) => err.code === "STALE_EPOCH"
  );

  // 4. Question byte quota exceeded
  await assert.rejects(
    epochEngine.generateScene({
      requestId: "r-quota",
      question: "星".repeat(600),
      controlEpoch: 2,
      epochProvider: () => 2,
    }),
    (err) => err.code === "QUOTA_EXCEEDED"
  );
}

async function test03_LiveOllamaServerEndToEndAndFollowUp() {
  const srv = await startStarMakingServer({ host: "127.0.0.1", port: 0 });
  try {
    // Health check
    const healthRes = await fetch(`${srv.baseUrl}/api/health`);
    assert.equal(healthRes.status, 200);
    const health = await healthRes.json();
    assert.equal(health.ok, true);
    assert.equal(health.model, "qwen3:8b");

    // Question 1: local synthesized question (not preset!)
    const q1 = "为什么陀螺高速旋转时不会立刻倒下，反而绕着竖直方向慢慢画圆？";
    const r1 = await fetch(`${srv.baseUrl}/api/starmaking/generate`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "x-star-session":srv.sessionKey },
      body: JSON.stringify({ requestId: "live-q1", question: q1, controlEpoch: 1, ttlMs: 45000 }),
    });
    const body1 = await r1.json();
    assert.equal(r1.status, 200, `q1 failed: ${JSON.stringify(body1)}`);
    assert.equal(body1.ok, true);
    const s1 = body1.scene;
    const zSpan1 = Math.max(...s1.nodes.map((n) => n.pos[2])) - Math.min(...s1.nodes.map((n) => n.pos[2]));
    console.log(
      `  [LIVE Q1] title="${s1.title}" nodes=${s1.nodes.length} edges=${s1.edges.length} phases=${s1.phases.length} zSpan=${zSpan1.toFixed(2)} elapsed=${body1.elapsedMs}ms`
    );
    assert(s1.nodes.length >= 2 && s1.edges.length >= 1 && s1.phases.length >= 1);
    assert(zSpan1 >= 0.15, `Expected 3D z-depth separation, got zSpan=${zSpan1}`);

    // Follow-up mutating Scene 1
    const qFollow = "追问：如果转速大幅降下来、摩擦消耗变快，原来的星阵哪里会发生变化？请保留仍然成立的部分，只改造受影响的结构。";
    const rFollow = await fetch(`${srv.baseUrl}/api/starmaking/generate`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "x-star-session":srv.sessionKey },
      body: JSON.stringify({
        requestId: "live-q1-follow",
        question: qFollow,
        previousScene: s1,
        controlEpoch: 2,
        ttlMs: 45000,
      }),
    });
    const bodyFollow = await rFollow.json();
    assert.equal(rFollow.status, 200, `follow-up failed: ${JSON.stringify(bodyFollow)}`);
    const sf = bodyFollow.scene;
    const opsSummary = sf.nodes.reduce((acc, n) => {
      acc[n.op] = (acc[n.op] || 0) + 1;
      return acc;
    }, {});
    console.log(
      `  [LIVE FOLLOW] title="${sf.title}" ops=${JSON.stringify(opsSummary)} mutation="${sf.mutationSummary}" elapsed=${bodyFollow.elapsedMs}ms`
    );
    assert.notEqual(sf.narration, s1.narration, "Follow-up must evolve narration");
    assert(
      sf.nodes.some((n) => n.op === "keep" || n.op === "morph" || n.existedPreviously),
      "Follow-up must preserve/morph prior structure"
    );

    // Question 2: completely unrelated topic (fresh scene, zero shared preset)
    const q2 = "为什么潮汐每天会出现两次高潮，而不是只在面向月亮那一侧有高潮？";
    const r2 = await fetch(`${srv.baseUrl}/api/starmaking/generate`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "x-star-session":srv.sessionKey },
      body: JSON.stringify({ requestId: "live-q2", question: q2, controlEpoch: 3, ttlMs: 45000 }),
    });
    const body2 = await r2.json();
    assert.equal(r2.status, 200, `q2 failed: ${JSON.stringify(body2)}`);
    const s2 = body2.scene;
    console.log(
      `  [LIVE Q2] title="${s2.title}" nodes=${s2.nodes.length} edges=${s2.edges.length} phases=${s2.phases.length} elapsed=${body2.elapsedMs}ms`
    );
    assert.notEqual(s2.title, s1.title);

    // Reject stale epoch on HTTP endpoint
    const rStale = await fetch(`${srv.baseUrl}/api/starmaking/generate`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "x-star-session":srv.sessionKey },
      body: JSON.stringify({ requestId: "live-stale", question: "任意问题", controlEpoch: 1 }),
    });
    const bodyStale = await rStale.json();
    assert.equal(rStale.status, 422);
    assert.equal(bodyStale.error.code, "STALE_EPOCH");
  } finally {
    await srv.close();
  }
}

async function main() {
  const cases = [
    ["01_ValidatorRejectsUnsafeAndOutOfRange", test01_ValidatorRejectsUnsafeAndOutOfRange],
    ["02_AbortCancelExpiryAndOfflineExplicitFailures", test02_AbortCancelExpiryAndOfflineExplicitFailures],
    ["03_LiveOllamaServerEndToEndAndFollowUp", test03_LiveOllamaServerEndToEndAndFollowUp],
  ];

  let passed = 0;
  let failed = 0;
  for (const [name, fn] of cases) {
    try {
      await fn();
      console.log(`PASS: ${name}`);
      passed += 1;
    } catch (err) {
      console.error(`FAIL: ${name} ->`, err);
      failed += 1;
    }
  }

  console.log(`SUMMARY: passed=${passed}, failed=${failed}, total=${cases.length}`);
  if (failed > 0) process.exitCode = 1;
}

main();
