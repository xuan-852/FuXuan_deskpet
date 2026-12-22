import { openPdf } from "/source/index.mjs";
import { mountReader } from "/view/index.mjs";
import { mountPanel } from "/panel/index.mjs";
import { createSession } from "/control/index.mjs";
import { resolveAnchor } from "/anchor/index.mjs";

const byId = id => document.getElementById(id);
const root = byId("reader"), pin = byId("pin"), file = byId("file");
const note = text => { byId("status").textContent = text; };
const sendWindow = message => window.chrome?.webview?.postMessage(message);
const region = () => root.querySelector(".rd02-region");
let book, page = 0, size = 100, version = 0, active, target, answer;
let phase = "closed";
const pending = new Map();
const staging = document.documentElement.hasAttribute("data-stage");
const blind = document.documentElement.hasAttribute("data-blind");
let stageSeq = 0, stageTimer;

async function control(action, data, signal) {
  const response = await fetch("/v1/control", {
    method: "POST", signal, redirect: "error", headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ action, data })
  });
  const payload = await response.json();
  if (!response.ok || !payload.success) throw new Error(payload.error || "UNAVAILABLE");
  return payload.value;
}

function viewport() {
  const rect = (region() || root).getBoundingClientRect(), bounds = root.getBoundingClientRect();
  const x = Math.max(rect.left, bounds.left);
  return {
    clip: { x, y: rect.top, width: Math.min(rect.right, bounds.right) - x, height: rect.height },
    origin: { x: screenX * devicePixelRatio, y: screenY * devicePixelRatio },
    scale: devicePixelRatio
  };
}

function selectionRects() {
  const layer = root.querySelector(".textLayer");
  if (!active || !layer || !target?.visible) return [];
  const range = resolveAnchor(layer, active.anchor);
  if (!range) return [];
  const { clip } = viewport();
  return [...range.getClientRects()].map(r => {
    const x = Math.max(clip.x, r.x), y = Math.max(clip.y, r.y);
    return { x, y, width: Math.min(clip.x + clip.width, r.right) - x,
      height: Math.min(clip.y + clip.height, r.bottom) - y };
  }).filter(r => r.width > 0 && r.height > 0);
}

// Reproject the actual first line even when a different fragment remains
// visible after scrolling. Never silently jump the gesture to a later line.
function firstLineBox() {
  if (!target?.visible || target.requestId !== active.requestId ||
      page !== active.anchor.page || session.getState().targetPaused ||
      !document.hasFocus() || document.hidden || !["waiting", "ready"].includes(phase)) return null;
  const layer = root.querySelector(".textLayer");
  const range = layer && resolveAnchor(layer, active.anchor);
  if (!range) return null;
  const spans = [...range.getClientRects()].filter(r => r.width > 0 && r.height > 0);
  const first = spans[0];
  if (!first) return null;
  const line = spans.filter(r => Math.min(first.bottom, r.bottom) -
    Math.max(first.top, r.top) > Math.min(first.height, r.height) / 2);
  const left = Math.min(...line.map(r => r.left)), right = Math.max(...line.map(r => r.right));
  const top = Math.min(...line.map(r => r.top)), bottom = Math.max(...line.map(r => r.bottom));
  const { clip, origin, scale } = viewport();
  if (left < clip.x - 0.5 || top < clip.y - 0.5 ||
      right > clip.x + clip.width + 0.5 || bottom > clip.y + clip.height + 0.5) return null;
  const panelRect = byId("aside").querySelector(".fx-reading-panel")?.getBoundingClientRect();
  if (panelRect?.width && panelRect.left < right && panelRect.right > left &&
      panelRect.top < bottom && panelRect.bottom > top) return null;
  for (const x of [left + 0.5, (left + right) / 2, right - 0.5]) {
    if (!region()?.contains(document.elementFromPoint(x, (top + bottom) / 2))) return null;
  }
  return { x: origin.x + left * scale, y: origin.y + top * scale,
    w: (right - left) * scale, h: (bottom - top) * scale };
}

function publishStage(hidden = false) {
  if (!staging) return;
  const { origin, scale } = viewport();
  let box;
  if (active && !hidden) {
    try { box = firstLineBox(); } catch { /* transient reflow invalidates the previous frame */ }
  }
  control("stage", { requestId: active?.requestId ?? "", seq: ++stageSeq,
    originX: origin.x, originY: origin.y, clientW: innerWidth * scale, clientH: innerHeight * scale,
    active: Boolean(box), stamp: Date.now(), ...box }).catch(() => {});
}

function clear() {
  publishStage(true);
  // The controller cancels in-flight tasks itself. A completed answer has
  // no pending model request, but its visual ownership must end as well.
  if (staging && active && phase === "ready") control("cancel", active.requestId).catch(() => {});
  target = answer = active = null;
  phase = "closed";
  pin.hidden = true;
  panel.update({ state: "closed" });
}

function paint() {
  if (!active) return;
  const { targetPaused, pauseReason } = session.getState();
  const visible = target?.visible && !targetPaused;
  pin.hidden = blind || !visible || phase === "error";
  if (!pin.hidden) {
    const { origin, scale } = viewport();
    pin.style.left = (target.point.x - origin.x) / scale + "px";
    // Mark the baseline without covering the glyph under the gaze point.
    pin.style.top = (target.box.y + target.box.height - origin.y) / scale + "px";
  }
  const status = targetPaused && phase === "ready" ? "paused" : phase;
  panel.update({ target: visible ? target : null, selectionRects: selectionRects(),
    explain: answer, state: { status, pauseReason } });
  publishStage();
}

const session = createSession({
  request(ask) {
    const ac = new AbortController();
    pending.set(ask.requestId, ac);
    active = ask;
    phase = "waiting";
    note("正在核对原文…");
    paint();
    return control("ask", ask, ac.signal).finally(() => pending.delete(ask.requestId));
  },
  stop(id) {
    pending.get(id)?.abort();
    return control("cancel", id);
  },
  render(value) {
    answer = value;
    phase = "ready";
    note("引文已核对，请结合原文判断讲解。");
    paint();
  },
  clear
});

function stop() {
  session.cancel();
  note("已停讲。可以重新选段。");
}

const panel = mountPanel(byId("aside"), {
  getViewport: viewport, onClose: stop, onStop: stop,
  onResume() {
    if (!active) return;
    if (phase === "error") {
      root.querySelector("[data-rd05-ask]")?.click();
    } else if (page !== active.anchor.page) {
      show(active.anchor.page, true);
    } else {
      locate();
    }
  }
});

function locate() {
  if (blind) return;
  const layer = root.querySelector(".textLayer");
  if (!active || !layer) return;
  const range = resolveAnchor(layer, active.anchor);
  if (range) region().scrollTop += range.getBoundingClientRect().top - viewport().clip.y - 55;
}

const reader = mountReader(root, {
  getViewport: viewport,
  async onAsk(ask) {
    const result = await session.ask(ask);
    if (active?.requestId !== ask.requestId || result.status !== "request-error") return;
    phase = "error";
    note(result.error?.message === "SELECTION_TOO_LONG" ? "选段过长，请缩短后再试。" :
      "未能取得可核验的回答，请检查本机模型或重新选择。");
    paint();
  },
  onTarget(next) {
    if (!active || next.requestId !== active.requestId ||
        next.docId !== active.anchor.docId || next.revision !== active.anchor.revision ||
        (target && next.frame <= target.frame)) return;
    target = next;
    session.updateView({ page, visible: next.visible });
    paint();
  },
  onCancel(id) { if (active?.requestId === id) stop(); }
});

function buttons() {
  byId("prev").disabled = !book || page <= 1;
  byId("next").disabled = !book || page >= book.pageCount;
  byId("minus").disabled = !book || size <= 70;
  byId("plus").disabled = !book || size >= 140;
  byId("count").textContent = book ? page + " / " + book.pageCount : "—";
  byId("zoom").textContent = size === 100 ? "适宽" : size + "%";
}

async function show(n, focus = false) {
  if (!book || n < 1 || n > book.pageCount) return;
  publishStage(true);
  const token = ++version;
  page = n;
  buttons();
  pin.hidden = true;
  try {
    await book.showPage(n);
    if (token !== version) return;
    region().scrollTop = root.scrollLeft = 0;
    if (focus) locate();
    root.dispatchEvent(new Event("resize"));
  } catch {
    if (token !== version) return;
    session.cancel();
    note("本页无法显示，已停止指向。");
  }
}

async function open(file) {
  if (!file) return;
  byId("pick").disabled = true;
  for (const id of ["prev", "next", "minus", "plus"]) byId(id).disabled = true;
  const token = ++version;
  session.cancel();
  note("打开文档…");
  try {
    const next = await openPdf(file, root);
    if (token !== version) { await next.dispose(); return; }
    book = next;
    size = 100;
    root.style.removeProperty("--reading-width");
    session.switchDocument({ docId: book.docId, revision: book.revision });
    byId("empty").hidden = true;
    root.querySelector("[data-rd05-ui]").hidden = false;
    // Only a successfully opened user document triggers a content-free preload.
    control("warm").catch(() => {});
    note("选中原文，按「讲这段」。");
    await show(1);
  } catch {
    note("无法打开此文档，请选择带文字层的本地 PDF。");
  } finally {
    byId("pick").disabled = false;
    buttons();
  }
}

function zoom(step) {
  size = Math.max(70, Math.min(140, size + step));
  root.style.setProperty("--reading-width", size + "%");
  show(page, Boolean(active));
}
root.querySelector("[data-rd05-ui]").hidden = true;
if (staging) {
  publishStage(true);
  stageTimer = setInterval(() => publishStage(), 250);
  window.addEventListener("blur", () => publishStage(true));
  window.addEventListener("focus", () => publishStage());
  document.addEventListener("visibilitychange", () => publishStage(document.hidden));
}
if (blind) {
  document.addEventListener("keydown", e => {
    if (e.repeat || e.isComposing) return;
    if (e.key === "Enter" && book) {
      e.preventDefault();
      root.querySelector("[data-rd05-ask]")?.click();
    } else if (e.ctrlKey && e.key.toLowerCase() === "o") {
      e.preventDefault();
      file.click();
    }
  });
}
byId("drag").onpointerdown = () => sendWindow("drag");
byId("close").onclick = () => sendWindow("close");
byId("pick").onclick = () => file.click();
file.onchange = () => { const selected = file.files[0]; file.value = ""; open(selected); };
byId("prev").onclick = () => show(page - 1);
byId("next").onclick = () => show(page + 1);
byId("plus").onclick = () => zoom(10);
byId("minus").onclick = () => zoom(-10);
document.querySelector("header").addEventListener("mousedown", e => {
  if (e.target.closest("button")) e.preventDefault();
});
window.addEventListener("pagehide", () => {
  clearInterval(stageTimer);
  ++version;
  reader.dispose();
  session.dispose();
  panel.dispose();
  book?.dispose();
}, { once: true });
