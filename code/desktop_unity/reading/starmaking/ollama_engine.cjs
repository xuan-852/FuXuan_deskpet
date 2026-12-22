"use strict";

const {
  QUOTAS,
  StarMakingError,
  assertSafeString,
  validateAndNormalizeScene,
} = require("./schema.cjs");

const DEFAULT_MODEL = "qwen3:8b";
const DEFAULT_ENDPOINT = "http://127.0.0.1:11434/api/generate";
const NUM_CTX = 4096;
const NUM_PREDICT = 2048;

function summarizePreviousScene(prev) {
  if (!prev) return null;
  const serialized = JSON.stringify(prev);
  if (Buffer.byteLength(serialized, "utf8") > QUOTAS.MAX_PREVIOUS_SCENE_BYTES) {
    throw new StarMakingError("QUOTA_EXCEEDED", "previousScene exceeds byte quota.");
  }
  // This is a snapshot, not an operation against an empty document.
  const validated = validateAndNormalizeScene(prev, { previousScene: prev });
  return {
    title: validated.title,
    nodes: validated.nodes
      .filter((n) => n.op !== "remove")
      .map((n) => ({
        id: n.id,
        label: n.label,
        form: n.form,
        tier: n.tier,
        material: n.material,
        tone: n.tone,
        pos: n.pos,
        scale: n.scale,
        rotDeg: n.rotDeg,
        spinDegSec:n.spinDegSec,
        birthOrder:n.birthOrder,
      })),
    edges: validated.edges,
  };
}

function buildPrompt(question, previousSummary) {
  const followUpRules = previousSummary
    ? `当前是用户**追问改造**模式！你必须在既有结构基础上演化，保留或微调仍然成立的原节点 ID（用 op="keep" 或 "morph"），新增必要结构（op="add"），移除不再成立的节点（op="remove"），每个节点都必须写全 label/form/tier/material/tone/pos/scale/rotDeg/birthOrder，并用 mutationSummary 简述改了哪里。
前态结构摘要 JSON：${JSON.stringify(previousSummary)}`
    : `当前是**全新构筑**模式！所有节点 op="add"，mutationSummary 设为空字符串 ""。`;

  return `你是桌宠「符玄」胸前的三维星光构筑引擎。把用户任意问题转化为她面前 [-1,1]^3 虚空舞台里真正能解释机理的、主次分明、纵深通透且有留白的三维星光构造。

必须严格输出**单行紧凑合法 JSON**（勿缩进、勿解释正文、勿 markdown），字段规范如下：
{
  "title": "14字内核心主题",
  "narration": "符玄简洁第一人称讲解（42字内，自然温雅）",
  "mutationSummary": "40字内（首问留空，追问简述改了什么构造）",
  "compositionBias": "centered|bilateral|layered-depth|orbital|stacked",
  "whitespaceRatio": 0.45,
  "nodes": [
    {
      "id": "n1",
      "op": "add|keep|morph|remove",
      "label": "8字内标签",
      "form": "core-star|orb|polyhedron|prism|ring|disc|lattice|arch",
      "tier": "primary|secondary|ambient",
      "material": "starlight-solid|translucent-veil|wire-filigree|prism-glass|ember-dust",
      "tone": "gold|jade|violet|rose|ice|amber|crimson",
      "pos": [x, y, z],
      "scale": [sx, sy, sz],
      "rotDeg": [rx, ry, rz],
      "spinDegSec": [vx, vy, vz],
      "birthOrder": 0
    }
  ],
  "edges": [
    { "id": "e1", "from": "n1", "to": "n2", "relation": "flow|orbit|tension|hierarchy|split|barrier", "weight": 0.8, "arcLift": 0.14, "pulseSpeed": 1.2 }
  ],
  "phases": [
    { "step": 1, "title": "阶段短名", "focusNodeIds": ["n1"], "highlightEdgeIds": ["e1"], "gestureHint": "weave|gather|balance|split|reveal|settle", "durationSec": 2.4 }
  ]
}

构筑美学与硬约束：
1. 节点数 5~8 个，边数 3~7 条，阶段 2~3 步；禁止重复堆叠同样形状或平铺一排。
2. 立体纵深：pos 必须同时拉开三轴：x∈[-0.78,0.78]，y∈[-0.58,0.58]，z∈[-0.65,+0.65]（至少有 1 个近景负 z < -0.18 与 1 个深层正 z > +0.18）。
3. 尺度对比与材质层次：primary(1~2个核心) scale≈[0.18..0.34] 用 starlight-solid/prism-glass；环/盘/拱(ring/disc/arch) 可放大至 [0.30..0.58] 并带自然倾角 rotDeg（如 [28,-22,12]）与 wire-filigree/translucent-veil 衬托留白；secondary scale≈[0.11..0.20]；ambient scale≈[0.06..0.12]。
4. 动画阶段：用 birthOrder (0~7) 与 phases(2~3步) 呈现“起星基→展因果/张力→点睛收束”的变化过程。
5. 安全规则：禁止输出 URL、http、文件路径、脚本、代码字段。

${followUpRules}
用户问题：${question}`;
}

function createStarMakingEngine({
  compact = false,
  fetchImpl = fetch,
  endpoint = DEFAULT_ENDPOINT,
  model = DEFAULT_MODEL,
  now = Date.now,
  defaultTtlMs = QUOTAS.DEFAULT_TTL_MS,
} = {}) {
  const lifetime = new AbortController();
  const seenRequests = new Set();

  function throwIfControlInvalid({ signal, expiresAt, startEpoch, epochProvider }) {
    if (lifetime.signal.aborted || (signal && signal.aborted)) {
      throw new StarMakingError("CANCELLED", "StarMaking request was cancelled.");
    }
    if (now() > expiresAt) {
      throw new StarMakingError("EXPIRED", "StarMaking request expired before completion.");
    }
    if (epochProvider && epochProvider() !== startEpoch) {
      throw new StarMakingError("STALE_EPOCH", "ControlEpoch advanced; discarding stale star scene.");
    }
  }

  async function generateScene({
    requestId,
    question,
    previousScene = null,
    controlEpoch = 0,
    epochProvider = null,
    ttlMs = defaultTtlMs,
    signal = null,
  }) {
    if (typeof requestId !== "string" || !/^[a-zA-Z0-9_.:-]{1,64}$/.test(requestId.trim())) {
      throw new StarMakingError("INVALID_ASK", "requestId must be a safe non-empty token.");
    }
    if (seenRequests.has(requestId)) {
      throw new StarMakingError("DUPLICATE_REQUEST_ID", "requestId cannot be reused.");
    }
    seenRequests.add(requestId);
    if (seenRequests.size > 512) {
      const oldest = seenRequests.values().next().value;
      seenRequests.delete(oldest);
    }

    if (typeof question !== "string") {
      throw new StarMakingError("INVALID_ASK", "question must be a string.");
    }
    if (Buffer.byteLength(question, "utf8") > QUOTAS.MAX_QUESTION_BYTES) {
      throw new StarMakingError("QUOTA_EXCEEDED", `question exceeds ${QUOTAS.MAX_QUESTION_BYTES} bytes.`);
    }
    const cleanQuestion = assertSafeString(question, "question", QUOTAS.MAX_QUESTION_BYTES, false);

    if (!Number.isSafeInteger(controlEpoch) || controlEpoch < 0) {
      throw new StarMakingError("INVALID_CONTEXT", "controlEpoch must be a non-negative safe integer.");
    }
    const boundedTtl = Number.isFinite(ttlMs)
      ? Math.max(QUOTAS.MIN_TTL_MS, Math.min(QUOTAS.MAX_TTL_MS, Math.round(ttlMs)))
      : defaultTtlMs;

    const startEpoch = epochProvider ? epochProvider() : controlEpoch;
    if (startEpoch !== controlEpoch) {
      throw new StarMakingError("STALE_EPOCH", "Request controlEpoch does not match active host epoch.");
    }

    const previousSummary = summarizePreviousScene(previousScene);
    const expiresAt = now() + boundedTtl;
    const signals = [lifetime.signal, AbortSignal.timeout(boundedTtl)];
    if (signal) signals.push(signal);
    const combinedSignal = AbortSignal.any(signals);

    throwIfControlInvalid({ signal: combinedSignal, expiresAt, startEpoch, epochProvider });

    const prompt = compact ? require("./compact.cjs").compactPrompt(cleanQuestion,previousSummary)
      : buildPrompt(cleanQuestion, previousSummary);
    const payload = {
      model,
      prompt,
      stream: false,
      think: false,
      format: compact ? require("./compact.cjs").format(Boolean(previousSummary)) : "json",
      keep_alive: 120,
      options: {
        num_ctx: NUM_CTX,
        temperature: compact ? 0 : 0.35,
        num_predict: NUM_PREDICT,
      },
    };

    const startedAt = now();
    let response;
    try {
      response = await fetchImpl(endpoint, {
        method: "POST",
        redirect: "error",
        signal: combinedSignal,
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(payload),
      });
    } catch (err) {
      if (lifetime.signal.aborted || (signal && signal.aborted) || (err && err.name === "AbortError")) {
        throw new StarMakingError("CANCELLED", "StarMaking generation aborted.", err);
      }
      if (err && err.name === "TimeoutError") {
        throw new StarMakingError("EXPIRED", "StarMaking generation timed out.", err);
      }
      throw new StarMakingError("LOCAL_MODEL_OFFLINE", "Failed to reach local Ollama service.", err);
    }

    throwIfControlInvalid({ signal: combinedSignal, expiresAt, startEpoch, epochProvider });

    if (!response || !response.ok) {
      throw new StarMakingError("LOCAL_MODEL_OFFLINE", `Ollama returned HTTP ${response ? response.status : "unknown"}.`);
    }

    let rawResult;
    try {
      rawResult = await response.json();
    } catch (err) {
      throw new StarMakingError("INVALID_MODEL_OUTPUT", "Ollama HTTP payload is not valid JSON.", err);
    }

    throwIfControlInvalid({ signal: combinedSignal, expiresAt, startEpoch, epochProvider });

    if (
      !rawResult ||
      rawResult.model !== model ||
      rawResult.done !== true ||
      rawResult.done_reason !== "stop" ||
      typeof rawResult.response !== "string" ||
      !rawResult.response.trim()
    ) {
      throw new StarMakingError(
        "INCOMPLETE_MODEL_REPLY",
        `Incomplete model reply (done=${rawResult && rawResult.done}, reason=${rawResult && rawResult.done_reason}).`
      );
    }

    let parsedScene;
    try {
      parsedScene = JSON.parse(rawResult.response);
    } catch (err) {
      throw new StarMakingError("INVALID_MODEL_OUTPUT", "Model did not output valid JSON.", err);
    }

    if (compact) parsedScene = require("./compact.cjs").expand(parsedScene, previousSummary);
    const validatedScene = validateAndNormalizeScene(parsedScene, { previousScene: previousSummary });
    return {
      scene: validatedScene,
      requestId,
      controlEpoch: startEpoch,
      model,
      elapsedMs: Math.max(0, now() - startedAt),
      evalTokens: Number(rawResult.eval_count) || 0,
    };
  }

  return {
    model,
    endpoint,
    generateScene,
    dispose: () => lifetime.abort(),
  };
}

module.exports = {
  DEFAULT_MODEL,
  DEFAULT_ENDPOINT,
  buildPrompt,
  summarizePreviousScene,
  createStarMakingEngine,
};
