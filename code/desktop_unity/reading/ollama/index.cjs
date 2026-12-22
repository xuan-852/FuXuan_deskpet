"use strict";

const { explain } = require("../explain/index.cjs");

const MODEL = "qwen3:8b";
const ENDPOINT = "http://127.0.0.1:11434/api/generate";
const CONTEXT = 4096;
const REPLY = 384;
const KEEP_SECONDS = 120;

function failure(code) {
  return Object.assign(new Error(code), { code });
}

// One instance per local reading session. Warming is explicit, content-free
// and advisory. Only the validated RD06 result may reach the renderer.
function createReadingModel({ fetchImpl = fetch, now = Date.now, onTiming = () => {} } = {}) {
  const lifetime = new AbortController();
  let inFlight = null;
  let warmUntil = 0;
  let active = 0;
  let nextWarm = 0;

  async function run(kind, prompt, external) {
    const warming = kind === "warm";
    const signals = [lifetime.signal, AbortSignal.timeout(warming ? 12000 : 35000)];
    if (external) signals.push(external);
    const signal = AbortSignal.any(signals);
    signal.throwIfAborted();
    // A byte upper bound conservatively reserves the template and reply.
    // Never allow silent prompt truncation to remove the safety instructions.
    if (Buffer.byteLength(prompt, "utf8") > CONTEXT - REPLY - 256) {
      throw failure("SELECTION_TOO_LONG");
    }
    const body = {
      model: MODEL, prompt, stream: false, think: false, keep_alive: KEEP_SECONDS,
      options: { num_ctx: CONTEXT, temperature: 0, num_predict: REPLY }
    };
    if (!warming) body.format = "json";
    const start = now();
    const response = await fetchImpl(ENDPOINT, {
      method: "POST", redirect: "error", signal,
      headers: { "Content-Type": "application/json" }, body: JSON.stringify(body)
    });
    if (!response.ok) throw failure("LOCAL_MODEL_OFFLINE");
    const result = await response.json();
    signal.throwIfAborted();
    if (!result || result.model !== MODEL || result.done !== true ||
        (warming ? result.done_reason !== "load" :
          result.done_reason !== "stop" || typeof result.response !== "string" || !result.response.trim())) {
      throw failure("INCOMPLETE_MODEL_REPLY");
    }
    warmUntil = now() + (KEEP_SECONDS - 10) * 1000;
    const ms = key => Math.round((Number(result[key]) || 0) / 1e6);
    try {
      onTiming({ kind, elapsedMs: now() - start, loadMs: ms("load_duration"),
        inputMs: ms("prompt_eval_duration"), outputMs: ms("eval_duration") });
    } catch { /* Metrics are optional and contain no document or prompt. */ }
    return result.response;
  }

  function warm() {
    if (lifetime.signal.aborted) return Promise.resolve(false);
    if (inFlight) return inFlight;
    if (now() < warmUntil) return Promise.resolve(true);
    if (active || now() < nextWarm) return Promise.resolve(false);
    nextWarm = now() + 15000;
    inFlight = run("warm", "").then(() => true, () => false)
      .finally(() => { inFlight = null; });
    return inFlight;
  }

  async function complete(prompt, { signal }) {
    active++;
    try {
      // A slow or failed prefetch must never gate the user's request.
      return await run("ask", prompt, signal);
    } finally {
      active--;
    }
  }

  return {
    warm,
    explain: (ask, { signal } = {}) => explain(ask, { complete, signal }),
    dispose: () => lifetime.abort()
  };
}

module.exports = { createReadingModel };
