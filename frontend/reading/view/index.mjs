// RD05 · Reading-view bridge: real DOM selection -> Anchor, local highlight,
// projected Target, explicit "讲这段" Ask, and invalidation on book change/close.
// Only frontend/reading/view/ is owned by this package. Runtime dependencies are
// the accepted RD03 anchor helper and RD04 pure geometry helper.

import { makeAnchor, resolveAnchor } from "../anchor/index.mjs";
import { project } from "../geometry/index.mjs";

const DEFAULT_QUESTION = "这段话是什么意思？";
const ASK_LABEL = "讲这段";
const META_ATTRS = ["data-doc-id", "data-revision", "data-page"];
let requestCounter = 0;

function makeRequestId() {
  requestCounter += 1;
  const random =
    globalThis.crypto && typeof globalThis.crypto.randomUUID === "function"
      ? globalThis.crypto.randomUUID()
      : `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
  return `rd05-${requestCounter}-${random}`;
}

function isElement(node) {
  return Boolean(node && typeof node === "object" && node.nodeType === 1);
}

function hasClass(node, name) {
  if (!isElement(node)) return false;
  if (node.classList && typeof node.classList.contains === "function") {
    return node.classList.contains(name);
  }
  return typeof node.className === "string" && node.className.split(/\s+/).includes(name);
}

function ancestor(node, predicate) {
  let current = node;
  while (current) {
    if (predicate(current)) return current;
    current = current.parentNode || null;
  }
  return null;
}

function attributeOf(node, name) {
  if (!isElement(node) || typeof node.getAttribute !== "function") return null;
  const value = node.getAttribute(name);
  return typeof value === "string" && value.length > 0 ? value : null;
}

function textLayerOf(node) {
  return ancestor(node, (current) => hasClass(current, "textLayer"));
}

function sameAnchor(a, b) {
  return (
    Boolean(a && b) &&
    a.docId === b.docId &&
    a.revision === b.revision &&
    a.page === b.page &&
    a.start === b.start &&
    a.end === b.end &&
    a.quote === b.quote
  );
}

function copyAnchor(anchor) {
  return {
    docId: anchor.docId,
    revision: anchor.revision,
    page: anchor.page,
    start: anchor.start,
    end: anchor.end,
    quote: anchor.quote,
  };
}

function copyRect(rect) {
  return { x: rect.x, y: rect.y, width: rect.width, height: rect.height };
}

function copyPoint(point) {
  return { x: point.x, y: point.y };
}

export function mountReader(root, options = {}) {
  if (!isElement(root) || !root.ownerDocument || typeof root.appendChild !== "function") {
    throw new TypeError("mountReader(root, ...) requires a DOM element root.");
  }
  const doc = root.ownerDocument;
  const view = doc.defaultView || globalThis;
  const getViewport = options.getViewport;
  if (typeof getViewport !== "function") {
    throw new TypeError("mountReader requires getViewport() in options.");
  }
  const onAsk = typeof options.onAsk === "function" ? options.onAsk : () => {};
  const onTarget = typeof options.onTarget === "function" ? options.onTarget : () => {};
  const onCancel = typeof options.onCancel === "function" ? options.onCancel : () => {};

  const containsInRoot = (node) => {
    if (!node) return false;
    if (typeof root.contains === "function") return root.contains(node);
    return ancestor(node, (current) => current === root) === root;
  };

  let disposed = false;
  let activeAnchor = null;
  let activePageRoot = null;
  let activeRequest = null;
  let activeFrame = 0;
  let activeOverlay = null;
  let overlaySignature = "";
  let uiPointerDown = false;
  let mutationObserver = null;

  // --- UI (plain DOM, no host styling or shared-entry modifications) ---------
  const ui = doc.createElement("div");
  ui.setAttribute("data-rd05-ui", "");
  ui.className = "rd05-ui";
  ui.setAttribute("role", "group");
  ui.setAttribute("aria-label", "共读讲解控制");

  const style = doc.createElement("style");
  style.setAttribute("data-rd05-style", "");
  style.textContent = `
[data-rd05-ui] {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
  box-sizing: border-box;
  padding: 8px 10px;
  margin: 6px 0;
  border: 1px solid #d5d0c6;
  border-radius: 8px;
  background: #f7f3e9;
  color: #1f2328;
  font: 14px/1.4 "Segoe UI", "Microsoft YaHei UI", "PingFang SC", sans-serif;
}
[data-rd05-ui] * { box-sizing: border-box; }
[data-rd05-ui] .rd05-label { font-size: 13px; color: #4a5562; }
[data-rd05-ui] .rd05-question {
  flex: 1 1 240px;
  min-width: 160px;
  padding: 5px 8px;
  border: 1px solid #b8b2a4;
  border-radius: 6px;
  background: #fff;
  color: #1f2328;
  font: inherit;
}
[data-rd05-ui] .rd05-ask {
  padding: 5px 14px;
  border: 1px solid #8a6a2f;
  border-radius: 6px;
  background: #ffe6a3;
  color: #3a2a0a;
  font: inherit;
  cursor: pointer;
}
[data-rd05-ui] .rd05-ask[aria-disabled="true"] { opacity: 0.55; }
[data-rd05-ui] .rd05-status {
  flex: 1 0 100%;
  margin: 0;
  font-size: 12px;
  color: #58616d;
}
[data-rd05-overlay] {
  position: absolute;
  inset: 0;
  z-index: 0;
  overflow: visible;
  pointer-events: none;
}
[data-rd05-highlight] {
  position: absolute;
  box-sizing: border-box;
  border-radius: 2px;
  background: rgba(255, 205, 64, 0.46);
  box-shadow: 0 0 0 1px rgba(160, 112, 0, 0.28);
  pointer-events: none;
}
`;
  ui.appendChild(style);

  const label = doc.createElement("label");
  label.className = "rd05-label";
  label.setAttribute("for", `rd05-question-${requestCounter + 1}-${Date.now()}`);
  label.textContent = "讲解问题";

  const questionInput = doc.createElement("input");
  questionInput.type = "text";
  questionInput.className = "rd05-question";
  questionInput.id = label.getAttribute("for") || "";
  questionInput.setAttribute("data-rd05-question", "");
  questionInput.setAttribute("aria-label", "讲解问题");
  questionInput.value = DEFAULT_QUESTION;
  questionInput.setAttribute("value", DEFAULT_QUESTION);

  const askButton = doc.createElement("button");
  askButton.type = "button";
  askButton.className = "rd05-ask";
  askButton.setAttribute("data-rd05-ask", "");
  askButton.setAttribute("aria-disabled", "true");
  askButton.textContent = ASK_LABEL;

  const status = doc.createElement("p");
  status.className = "rd05-status";
  status.setAttribute("data-rd05-status", "");
  status.setAttribute("aria-live", "polite");
  status.textContent = "未选择原文";

  ui.append(label, questionInput, askButton, status);
  root.appendChild(ui);

  function updateUi() {
    const hasSelection = Boolean(activeAnchor);
    askButton.setAttribute("aria-disabled", hasSelection ? "false" : "true");
    status.textContent = hasSelection
      ? `已选择：第 ${activeAnchor.page} 页 · ${activeAnchor.quote.length} 个 UTF-16 码元`
      : "未选择原文";
  }

  // --- Text-layer metadata completion (data-doc-id/revision/page) -----------
  function inheritedAttribute(layer, name) {
    let current = layer.parentNode || null;
    const stop = root.parentNode || null;
    while (current && current !== stop) {
      const value = attributeOf(current, name);
      if (value !== null) return value;
      if (current === root) break;
      current = current.parentNode || null;
    }
    return null;
  }

  function ensureLayerMetadata(layer) {
    if (!isElement(layer)) return null;
    for (const name of META_ATTRS) {
      if (attributeOf(layer, name) === null) {
        const inherited = inheritedAttribute(layer, name);
        if (inherited !== null && typeof layer.setAttribute === "function") {
          layer.setAttribute(name, inherited);
        }
      }
    }
    const docId = attributeOf(layer, "data-doc-id");
    const revision = attributeOf(layer, "data-revision");
    const pageRaw = attributeOf(layer, "data-page");
    if (!docId || !revision || !pageRaw || !/^[1-9]\d*$/.test(pageRaw)) return null;
    const page = Number(pageRaw);
    if (!Number.isSafeInteger(page) || page < 1) return null;
    return { docId, revision, page };
  }

  function textLayers() {
    const found = new Set();
    if (hasClass(root, "textLayer")) found.add(root);
    if (typeof root.querySelectorAll === "function") {
      for (const layer of root.querySelectorAll(".textLayer")) found.add(layer);
    }
    return found;
  }

  function syncAllLayerMetadata() {
    for (const layer of textLayers()) ensureLayerMetadata(layer);
  }

  function layerIsCurrent(layer) {
    if (!layer || !containsInRoot(layer) || layer.isConnected === false) return false;
    const meta = ensureLayerMetadata(layer);
    if (!meta || !activeAnchor) return false;
    return (
      meta.docId === activeAnchor.docId &&
      meta.revision === activeAnchor.revision &&
      meta.page === activeAnchor.page &&
      layer.isConnected !== false
    );
  }

  // --- Selection reading (real DOM Range -> RD03 Anchor) --------------------
  function currentSelection() {
    const selection =
      (typeof doc.getSelection === "function" && doc.getSelection()) ||
      (view && typeof view.getSelection === "function" && view.getSelection()) ||
      null;
    if (!selection || selection.rangeCount === 0 || selection.isCollapsed === true) return null;
    let range = null;
    try {
      range = selection.getRangeAt(0);
    } catch {
      return null;
    }
    if (!range || range.collapsed === true) return null;
    const startRoot = textLayerOf(range.startContainer);
    const endRoot = textLayerOf(range.endContainer);
    if (!startRoot || !endRoot || startRoot !== endRoot || !containsInRoot(startRoot)) return null;
    const meta = ensureLayerMetadata(startRoot);
    if (!meta) return null;
    const anchor = makeAnchor(startRoot, range, meta.docId, meta.revision, meta.page);
    if (!anchor || typeof anchor.quote !== "string" || anchor.quote.trim().length === 0) return null;
    return { anchor, pageRoot: startRoot, range };
  }

  function isFocusInsideUi() {
    const active = doc.activeElement;
    return Boolean(active && (active === ui || (typeof ui.contains === "function" && ui.contains(active))));
  }

  // --- Highlight overlay (no text nodes, never changes pageRoot.textContent) -
  function removeHighlight() {
    overlaySignature = "";
    if (!activeOverlay) return;
    const overlay = activeOverlay;
    activeOverlay = null;
    if (overlay.parentNode) overlay.parentNode.removeChild(overlay);
  }

  function updateHighlight(rectList, pageRoot, visible) {
    if (!pageRoot || !containsInRoot(pageRoot)) {
      removeHighlight();
      return;
    }
    const layerRect =
      visible && Array.isArray(rectList) && typeof pageRoot.getBoundingClientRect === "function"
        ? pageRoot.getBoundingClientRect()
        : null;
    const validRects =
      visible && Array.isArray(rectList) && layerRect
        ? rectList.filter((rect) => rect && rect.width > 0 && rect.height > 0)
        : [];
    const signature = validRects.length
      ? `${layerRect.left}|${layerRect.top}|${validRects
          .map((rect) => `${rect.left},${rect.top},${rect.width},${rect.height}`)
          .join(";")}`
      : "hidden";
    if (activeOverlay && activeOverlay.parentNode === pageRoot && overlaySignature === signature) {
      return;
    }

    let overlay = activeOverlay;
    if (!overlay || overlay.parentNode !== pageRoot) {
      removeHighlight();
      overlay = doc.createElement("div");
      overlay.setAttribute("data-rd05-overlay", "");
      overlay.setAttribute("aria-hidden", "true");
      pageRoot.appendChild(overlay);
      activeOverlay = overlay;
    }
    if (overlay.replaceChildren) overlay.replaceChildren();
    else while (overlay.firstChild) overlay.removeChild(overlay.firstChild);
    overlaySignature = signature;

    if (!validRects.length || !layerRect) {
      if (overlay.style) overlay.style.display = "none";
      overlay.setAttribute("data-visible", "false");
      return;
    }
    if (overlay.style) overlay.style.display = "block";
    overlay.setAttribute("data-visible", "true");
    for (const rect of validRects) {
      const marker = doc.createElement("div");
      marker.setAttribute("data-rd05-highlight", "");
      marker.setAttribute("aria-hidden", "true");
      marker.style.left = `${rect.left - layerRect.left}px`;
      marker.style.top = `${rect.top - layerRect.top}px`;
      marker.style.width = `${rect.width}px`;
      marker.style.height = `${rect.height}px`;
      overlay.appendChild(marker);
    }
  }

  // --- Viewport projection / Target emission --------------------------------
  function safeViewport() {
    try {
      const viewport = getViewport();
      return viewport && typeof viewport === "object" ? viewport : null;
    } catch {
      return null;
    }
  }

  function rectsOf(range) {
    if (!range || typeof range.getClientRects !== "function") return [];
    try {
      return Array.from(range.getClientRects());
    } catch {
      return [];
    }
  }

  function projectRects(rectList) {
    const viewport = safeViewport();
    if (!viewport) return { box: null, point: null, visible: false };
    try {
      const result = project(rectList, viewport);
      if (!result || result.visible !== true || !result.box || !result.point) {
        return { box: null, point: null, visible: false };
      }
      return result;
    } catch {
      return { box: null, point: null, visible: false };
    }
  }

  function emitTarget(projected) {
    if (!activeRequest) return;
    activeFrame += 1;
    const target = {
      requestId: activeRequest.requestId,
      docId: activeRequest.anchor.docId,
      revision: activeRequest.anchor.revision,
      page: activeRequest.anchor.page,
      box: projected.visible ? copyRect(projected.box) : null,
      point: projected.visible ? copyPoint(projected.point) : null,
      visible: projected.visible === true,
      frame: activeFrame,
    };
    onTarget(target);
  }

  function refreshVisualAndTarget(range) {
    if (!activePageRoot || !activeAnchor) return;
    if (!layerIsCurrent(activePageRoot)) {
      invalidateSelection();
      return;
    }
    const resolved = range || resolveAnchor(activePageRoot, activeAnchor);
    if (!resolved) {
      invalidateSelection();
      return;
    }
    const rectList = rectsOf(resolved);
    const projected = projectRects(rectList);
    updateHighlight(rectList, activePageRoot, projected.visible);
    if (activeRequest) emitTarget(projected);
  }

  // --- Request/selection state ----------------------------------------------
  function clearSelectionState() {
    activeAnchor = null;
    activePageRoot = null;
    removeHighlight();
    updateUi();
  }

  function invalidateSelection() {
    const request = activeRequest;
    activeRequest = null;
    activeFrame = 0;
    clearSelectionState();
    if (request) onCancel(request.requestId);
  }

  function adoptSelection(next) {
    const unchanged =
      activeAnchor &&
      activePageRoot === next.pageRoot &&
      sameAnchor(activeAnchor, next.anchor);
    if (unchanged) {
      refreshVisualAndTarget(next.range);
      return;
    }
    const previousRequest = activeRequest;
    activeRequest = null;
    activeFrame = 0;
    activeAnchor = copyAnchor(next.anchor);
    activePageRoot = next.pageRoot;
    updateUi();
    if (previousRequest) onCancel(previousRequest.requestId);
    if (disposed) return;
    refreshVisualAndTarget(next.range);
  }

  function onSelectionChange() {
    if (disposed) return;
    const next = currentSelection();
    if (next) {
      adoptSelection(next);
      return;
    }
    if (uiPointerDown || isFocusInsideUi()) return;
    if (activeAnchor || activeRequest) invalidateSelection();
  }

  function refreshLayout() {
    if (disposed) return;
    syncAllLayerMetadata();
    if (!activeAnchor) return;
    const range = activePageRoot ? resolveAnchor(activePageRoot, activeAnchor) : null;
    if (!range || !layerIsCurrent(activePageRoot)) {
      invalidateSelection();
      return;
    }
    refreshVisualAndTarget(range);
  }

  // --- Events ---------------------------------------------------------------
  const onDocumentPointerDown = (event) => {
    const target = event && event.target;
    uiPointerDown = Boolean(
      target &&
        (target === ui || (typeof ui.contains === "function" && ui.contains(target))),
    );
  };

  const onDocumentPointerUp = () => {
    uiPointerDown = false;
  };

  const onUiMouseDown = (event) => {
    const target = event && event.target;
    if (target && typeof target.closest === "function" && target.closest("[data-rd05-ask]")) {
      // Keep the page selection while pressing the explicit Ask button.
      event.preventDefault();
    }
  };

  const onAskClick = () => {
    if (disposed) return;
    const next = currentSelection();
    if (next) {
      if (
        !activeAnchor ||
        activePageRoot !== next.pageRoot ||
        !sameAnchor(activeAnchor, next.anchor)
      ) {
        adoptSelection(next);
      }
    }
    if (!activeAnchor || !activePageRoot) return;
    if (!layerIsCurrent(activePageRoot)) {
      invalidateSelection();
      return;
    }
    const range = resolveAnchor(activePageRoot, activeAnchor);
    if (!range) {
      invalidateSelection();
      return;
    }
    if (activeRequest) {
      const previous = activeRequest;
      activeRequest = null;
      activeFrame = 0;
      onCancel(previous.requestId);
      if (disposed) return;
    }
    const anchor = copyAnchor(activeAnchor);
    const question = (questionInput.value || "").trim() || DEFAULT_QUESTION;
    const request = {
      requestId: makeRequestId(),
      anchor,
      pageRoot: activePageRoot,
    };
    activeRequest = request;
    activeFrame = 0;
    onAsk({ requestId: request.requestId, anchor: copyAnchor(anchor), question });
    if (disposed || activeRequest !== request) return;
    refreshVisualAndTarget(range);
  };

  const docTarget = typeof doc.addEventListener === "function" ? doc : null;
  if (docTarget) {
    docTarget.addEventListener("selectionchange", onSelectionChange);
    docTarget.addEventListener("pointerdown", onDocumentPointerDown, true);
    docTarget.addEventListener("mousedown", onDocumentPointerDown, true);
    docTarget.addEventListener("pointerup", onDocumentPointerUp, true);
    docTarget.addEventListener("mouseup", onDocumentPointerUp, true);
  }
  if (typeof ui.addEventListener === "function") {
    ui.addEventListener("mousedown", onUiMouseDown);
    ui.addEventListener("pointerdown", onUiMouseDown);
    askButton.addEventListener("click", onAskClick);
  }
  const onRootScroll = () => refreshLayout();
  const onViewScroll = (event) => {
    const target = event && event.target;
    if (target && target.nodeType && typeof root.contains === "function" && root.contains(target)) return;
    refreshLayout();
  };
  if (typeof root.addEventListener === "function") {
    root.addEventListener("scroll", onRootScroll, true);
    root.addEventListener("resize", refreshLayout);
  }
  if (view && typeof view.addEventListener === "function") {
    view.addEventListener("scroll", onViewScroll, true);
    view.addEventListener("resize", refreshLayout);
  }
  if (view && view.visualViewport && typeof view.visualViewport.addEventListener === "function") {
    view.visualViewport.addEventListener("resize", refreshLayout);
  }

  function isOwnNode(node) {
    if (!node) return false;
    const element = isElement(node) ? node : node.parentNode;
    return Boolean(
      element &&
        ancestor(element, (current) => {
          if (!isElement(current)) return false;
          return (
            typeof current.hasAttribute === "function" &&
            (current.hasAttribute("data-rd05-overlay") ||
              current.hasAttribute("data-rd05-highlight") ||
              current.hasAttribute("data-rd05-ui") ||
              current.hasAttribute("data-rd05-style"))
          );
        }),
    );
  }

  function mutationIsOwn(record) {
    if (!record) return true;
    if (record.type === "attributes") return isOwnNode(record.target);
    const changed = [];
    if (record.addedNodes && record.addedNodes.length) {
      for (const node of record.addedNodes) changed.push(node);
    }
    if (record.removedNodes && record.removedNodes.length) {
      for (const node of record.removedNodes) changed.push(node);
    }
    if (changed.length === 0) return true;
    return changed.every((node) => isOwnNode(node));
  }

  function onDomMutations(records) {
    if (disposed) return;
    if (records && records.every((record) => mutationIsOwn(record))) return;
    syncAllLayerMetadata();
    if (disposed) return;
    if (activeAnchor) {
      if (!layerIsCurrent(activePageRoot)) {
        invalidateSelection();
        return;
      }
      const range = resolveAnchor(activePageRoot, activeAnchor);
      if (!range) {
        invalidateSelection();
        return;
      }
      refreshVisualAndTarget(range);
    }
  }

  const Observer = (view && view.MutationObserver) || globalThis.MutationObserver;
  if (typeof Observer === "function") {
    try {
      mutationObserver = new Observer(onDomMutations);
      mutationObserver.observe(root, {
        subtree: true,
        childList: true,
        characterData: true,
        attributes: true,
        attributeFilter: ["data-doc-id", "data-revision", "data-page", "class"],
      });
    } catch {
      mutationObserver = null;
    }
  }

  // Complete metadata for any layers already present when mounted.
  syncAllLayerMetadata();
  updateUi();

  function dispose() {
    if (disposed) return;
    disposed = true;
    if (mutationObserver) {
      try {
        mutationObserver.disconnect();
      } catch {
        // Ignore observer teardown errors.
      }
      mutationObserver = null;
    }
    if (docTarget) {
      docTarget.removeEventListener("selectionchange", onSelectionChange);
      docTarget.removeEventListener("pointerdown", onDocumentPointerDown, true);
      docTarget.removeEventListener("mousedown", onDocumentPointerDown, true);
      docTarget.removeEventListener("pointerup", onDocumentPointerUp, true);
      docTarget.removeEventListener("mouseup", onDocumentPointerUp, true);
    }
    if (typeof root.removeEventListener === "function") {
      root.removeEventListener("scroll", onRootScroll, true);
      root.removeEventListener("resize", refreshLayout);
    }
    if (view && typeof view.removeEventListener === "function") {
      view.removeEventListener("scroll", onViewScroll, true);
      view.removeEventListener("resize", refreshLayout);
    }
    if (view && view.visualViewport && typeof view.visualViewport.removeEventListener === "function") {
      view.visualViewport.removeEventListener("resize", refreshLayout);
    }
    if (typeof ui.removeEventListener === "function") {
      ui.removeEventListener("mousedown", onUiMouseDown);
      ui.removeEventListener("pointerdown", onUiMouseDown);
      askButton.removeEventListener("click", onAskClick);
    }
    const request = activeRequest;
    activeRequest = null;
    activeFrame = 0;
    clearSelectionState();
    if (ui.parentNode) ui.parentNode.removeChild(ui);
    if (request) onCancel(request.requestId);
  }

  return { dispose };
}

export default mountReader;
