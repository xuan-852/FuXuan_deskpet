import { StarStage3DRenderer } from "./renderer3d.mjs";

const canvas = document.getElementById("starCanvas");
const healthChip = document.getElementById("healthChip");
const sceneTitle = document.getElementById("sceneTitle");
const sceneNarration = document.getElementById("sceneNarration");
const mutationBadge = document.getElementById("mutationBadge");
const phaseBar = document.getElementById("phaseBar");
const phasePills = document.getElementById("phasePills");
const gestureHintBadge = document.getElementById("gestureHintBadge");
const questionInput = document.getElementById("questionInput");
const chkFollowUp = document.getElementById("chkFollowUp");
const btnGenerate = document.getElementById("btnGenerate");
const btnCancel = document.getElementById("btnCancel");
const btnClearScene = document.getElementById("btnClearScene");
const btnResetOrbit = document.getElementById("btnResetOrbit");
const btnToggleLabels = document.getElementById("btnToggleLabels");
const btnReplayPhases = document.getElementById("btnReplayPhases");
const sessionKey = document.querySelector('meta[name="star-session"]').content;
const rawJsonBox = document.getElementById("rawJsonBox");
const statusBanner = document.getElementById("statusBanner");
const diffSection = document.getElementById("diffSection");
const statCounts = document.getElementById("statCounts");
const nodeList = document.getElementById("nodeList");

let currentScene = null;
let activeAbort = null;
let pendingRequest = "";
let clientEpoch = 1;
let onlyPrimaryLabels = true;

const stage = new StarStage3DRenderer(canvas, {
  onPhaseChange(idx, phase) {
    const buttons = phasePills.querySelectorAll(".phase-pill");
    buttons.forEach((btn, i) => btn.classList.toggle("active", i === idx));
    gestureHintBadge.textContent = phase ? `姿态提示: ${phase.gestureHint}` : "";
  },
});
stage.start();

function setStatus(state, text) {
  statusBanner.dataset.state = state;
  statusBanner.textContent = text;
}

function presentScene(scene) {
  currentScene = scene;
  stage.applyScene(scene);

  sceneTitle.textContent = scene.title;
  sceneNarration.textContent = scene.narration;

  if (scene.mutationSummary) {
    mutationBadge.hidden = false;
    mutationBadge.textContent = `改造: ${scene.mutationSummary}`;
  } else {
    mutationBadge.hidden = true;
    mutationBadge.textContent = "";
  }

  rawJsonBox.value = JSON.stringify(scene, null, 2);

  // Phases bar
  phasePills.innerHTML = "";
  if (scene.phases && scene.phases.length > 0) {
    phaseBar.hidden = false;
    scene.phases.forEach((ph, idx) => {
      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = "phase-pill" + (idx === 0 ? " active" : "");
      btn.textContent = `${ph.step}. ${ph.title}`;
      btn.addEventListener("click", () => stage.jumpToPhase(idx));
      phasePills.appendChild(btn);
    });
  } else {
    phaseBar.hidden = true;
  }

  // Diff & node pills
  diffSection.hidden = false;
  statCounts.textContent = `${scene.nodes.length} 节点 · ${scene.edges.length} 关系 · 留白 ${Math.round(scene.whitespaceRatio * 100)}%`;
  nodeList.innerHTML = "";
  for (const n of scene.nodes) {
    const el = document.createElement("span");
    el.className = "node-tag";
    el.dataset.op = n.op;
    el.textContent = `${n.op === "add" ? "+" : n.op === "morph" ? "~" : n.op === "remove" ? "-" : "="} ${n.label} (${n.form})`;
    nodeList.appendChild(el);
  }
}

async function checkHealth() {
  try {
    const res = await fetch("/api/health");
    const data = await res.json();
    if (res.ok && data.ok) {
      healthChip.textContent = `预览服务已连接 · ${data.model}`;
      healthChip.className = "chip chip-ok";
      clientEpoch = Math.max(clientEpoch, data.controlEpoch || 0);
      return;
    }
    throw new Error("unhealthy");
  } catch {
    healthChip.textContent = "本地预览服务未连接";
    healthChip.className = "chip chip-err";
  }
}

async function generate() {
  const q = questionInput.value.trim();
  if (!q) {
    setStatus("error", "请输入问题，不会自动替换预设题目。");
    return;
  }

  if (activeAbort) {
    activeAbort.abort();
  }
  activeAbort = new AbortController();
  clientEpoch += 1;
  const generation = clientEpoch;
  const reqId = `web-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`;
  pendingRequest = reqId;
  const previousScene = chkFollowUp.checked && currentScene ? currentScene : null;

  btnGenerate.disabled = true;
  btnCancel.disabled = false;
  setStatus("working", "符玄正在构思这幅星图…");

  try {
    const res = await fetch("/api/starmaking/generate", {
      method: "POST",
      headers: { "Content-Type": "application/json", "x-star-session":sessionKey },
      signal: activeAbort.signal,
      body: JSON.stringify({
        requestId: reqId,
        question: q,
        previousScene,
        controlEpoch: clientEpoch,
        ttlMs: 45000,
      }),
    });
    const data = await res.json();
    if (generation!==clientEpoch) return;
    if (!res.ok || !data.ok) {
      const errCode = (data.error && data.error.code) || `HTTP_${res.status}`;
      const errMsg = (data.error && data.error.message) || "生成失败";
      setStatus("error", `失败 [${errCode}]：${errMsg}`);
      return;
    }
    presentScene(data.scene);
    setStatus("ok", `已构筑「${data.scene.title}」(${data.elapsedMs}ms, ${data.evalTokens} tokens)`);
  } catch (err) {
    if (generation!==clientEpoch) return;
    if (err && err.name === "AbortError") {
      setStatus("idle", "请求已撤销，未覆盖当前场景。");
    } else {
      setStatus("error", `请求失败：${err ? err.message : "unknown"}`);
    }
  } finally {
    if(generation!==clientEpoch)return;
    activeAbort = null;
    btnGenerate.disabled = false;
    btnCancel.disabled = true;
  }
}

btnGenerate.addEventListener("click", generate);
btnCancel.addEventListener("click", async () => {
  if (!activeAbort) return;
  clientEpoch++;
  activeAbort.abort();
  activeAbort=null;
  btnGenerate.disabled=false;
  btnCancel.disabled=true;
  setStatus("idle","已撤销本次请求。");
  try {
    await fetch("/api/starmaking/cancel", {
      method: "POST",
      headers: { "Content-Type": "application/json", "x-star-session":sessionKey },
      body: JSON.stringify({requestId:pendingRequest}),
    });
  } catch { /* ignore network errors during cancel */ }
});

btnClearScene.addEventListener("click", () => {
  clientEpoch++;
  activeAbort?.abort();
  activeAbort=null;
  btnGenerate.disabled=false;
  btnCancel.disabled=true;
  currentScene = null;
  rawJsonBox.value="";
  nodeList.textContent="";
  stage.clearScene();
  phaseBar.hidden = true;
  diffSection.hidden = true;
  mutationBadge.hidden = true;
  sceneTitle.textContent = "星阵已收起";
  sceneNarration.textContent = "已留出清净空间，可随时再次提问起星。";
  setStatus("idle", "星阵已平滑消散。");
});

btnResetOrbit.addEventListener("click", () => stage.resetOrbit());
btnToggleLabels.addEventListener("click", () => {
  onlyPrimaryLabels = !onlyPrimaryLabels;
  stage.setOnlyPrimaryLabels(onlyPrimaryLabels);
  btnToggleLabels.textContent = onlyPrimaryLabels ? "仅显主星" : "显示全标";
});
btnReplayPhases.addEventListener("click", () => stage.replayPhases());

checkHealth();
