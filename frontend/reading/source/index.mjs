// RD02 · open a user-selected local PDF inside its own reading region.
// Runtime dependency: vendored pdfjs-dist 6.5.438 (Apache-2.0), see DEPENDENCIES.md.
// The caller only ever hands over a File/Blob chosen by the user; this module
// never accepts a filesystem path, never uses the file name as an identifier,
// and never sends document content anywhere except the local PDF.js worker.

import {
  GlobalWorkerOptions,
  InvalidPDFException,
  PasswordException,
  PixelsPerInch,
  TextLayer,
  VerbosityLevel,
  getDocument,
} from "./vendor/pdfjs/build/pdf.min.mjs";

const WORKER_SRC = new URL("./vendor/pdfjs/build/pdf.worker.min.mjs", import.meta.url).href;
const CMAP_URL = new URL("./vendor/pdfjs/cmaps/", import.meta.url).href;
const STANDARD_FONT_URL = new URL("./vendor/pdfjs/standard_fonts/", import.meta.url).href;
const WASM_URL = new URL("./vendor/pdfjs/wasm/", import.meta.url).href;
const ICC_URL = new URL("./vendor/pdfjs/iccs/", import.meta.url).href;

const REVISION = "1";
const MAX_CANVAS_DPR = 2;
const MAX_FIT_SCALE = 1.6;
const MIN_FIT_SCALE = 0.6;

/** Error with a stable machine code and a user-readable Chinese reason. */
export class PdfOpenError extends Error {
  constructor(code, message, options = undefined) {
    super(message, options);
    this.name = "PdfOpenError";
    this.code = code;
  }
}

const MESSAGES = {
  INVALID_ARGUMENT: "请通过文件选择器选择一份本地 PDF 文件，并提供阅读区容器。",
  PASSWORD_REQUIRED: "无法打开：这份 PDF 受密码保护，需要先移除密码后再选择。",
  INVALID_PDF: "无法打开：文件已损坏或不是有效的 PDF。",
  NO_TEXT_LAYER:
    "无法打开：这份 PDF 没有可选择的文字层，可能是扫描件或图片版；请先做 OCR 或换一份带文字的 PDF。",
  OPEN_FAILED: "无法打开这份 PDF：读取或解析失败。",
  OUT_OF_RANGE: "页码超出范围。",
  DISPOSED: "阅读区已经关闭。",
  SUPERSEDED: "这次请求已被更新的请求取代。",
  RENDER_FAILED: "这一页渲染失败。",
};

function makeError(code, cause = undefined) {
  return new PdfOpenError(code, MESSAGES[code] || MESSAGES.OPEN_FAILED, cause ? { cause } : undefined);
}

function isAbortError(error) {
  return (
    error?.name === "AbortException" ||
    error?.name === "RenderingCancelledException" ||
    error?.name === "PdfOpenError"
  );
}

function makeDocId() {
  const random =
    globalThis.crypto && typeof globalThis.crypto.randomUUID === "function"
      ? globalThis.crypto.randomUUID()
      : `${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}-${Math.random().toString(36).slice(2)}`;
  return `doc-${random}`;
}

// One live session per root, and one winning open request. Every open claims a
// generation before its first await; only the latest generation may commit.
const roots = new WeakMap();

function rootState(root) {
  let state = roots.get(root);
  if (!state) {
    state = { generation: 0, session: null, cancelPending: null };
    roots.set(root, state);
  }
  return state;
}

function installRegionStyle(region) {
  const style = document.createElement("style");
  style.setAttribute("data-rd02-style", "");
  style.textContent = `
.rd02-region {
  position: relative;
  box-sizing: border-box;
  overflow: auto;
  width: 100%;
  height: 100%;
  min-height: 240px;
  padding: 16px;
  background: #ece9e2;
  color: #1f2328;
  font-family: "Segoe UI", "Microsoft YaHei UI", "PingFang SC", sans-serif;
  -webkit-text-size-adjust: none;
  text-size-adjust: none;
}
.rd02-region *, .rd02-region *::before, .rd02-region *::after { box-sizing: border-box; }
.rd02-region .rd02-stage {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 10px;
  min-width: min-content;
}
.rd02-region .rd02-page {
  position: relative;
  flex: none;
  background: #fff;
  box-shadow: 0 1px 2px rgba(0, 0, 0, 0.16), 0 8px 24px rgba(0, 0, 0, 0.10);
  overflow: hidden;
  direction: ltr;
}
.rd02-region .rd02-page > canvas {
  display: block;
  width: 100%;
  height: 100%;
  user-select: none;
  -webkit-user-select: none;
}
.rd02-region .rd02-status {
  margin: 0;
  padding: 2px 0;
  font-size: 12px;
  line-height: 1.5;
  color: #57606a;
  text-align: center;
  user-select: none;
  -webkit-user-select: none;
}
.rd02-region .textLayer {
  color-scheme: only light;
  --min-font-size: 1;
  --text-scale-factor: calc(var(--total-scale-factor) * var(--min-font-size));
  --min-font-size-inv: calc(1 / var(--min-font-size));
  position: absolute;
  inset: 0;
  overflow: clip;
  opacity: 1;
  line-height: 1;
  letter-spacing: normal;
  word-spacing: normal;
  -webkit-text-size-adjust: none;
  text-size-adjust: none;
  forced-color-adjust: none;
  transform-origin: 0 0;
  caret-color: CanvasText;
  z-index: 0;
}
.rd02-region .textLayer :is(span, br) {
  color: transparent;
  position: absolute;
  white-space: pre;
  cursor: text;
  transform-origin: 0% 0%;
  -webkit-user-select: text;
  user-select: text;
}
.rd02-region .textLayer > :not(.markedContent),
.rd02-region .textLayer .markedContent span:not(.markedContent) {
  z-index: 1;
  --font-height: 0;
  font-size: calc(var(--text-scale-factor) * var(--font-height));
  --scale-x: 1;
  --rotate: 0deg;
  transform: rotate(var(--rotate)) scaleX(var(--scale-x)) scale(var(--min-font-size-inv));
}
.rd02-region .textLayer .markedContent { display: contents; }
.rd02-region .textLayer span[role="img"] {
  -webkit-user-select: none;
  user-select: none;
  cursor: default;
}
.rd02-region .textLayer ::selection {
  background: rgba(70, 130, 255, 0.32);
  color: transparent;
}
.rd02-region .textLayer br::selection { background: transparent; }
`;
  region.append(style);
}

function releaseEntry(entry) {
  if (!entry) return Promise.resolve();
  if (entry.released) return entry.releasePromise;
  entry.released = true;

  try {
    entry.textLayer?.cancel();
  } catch {
    // The text layer may already have finished or been cancelled.
  }
  try {
    entry.renderTask?.cancel();
  } catch {
    // The render task may already have finished or been cancelled.
  }
  entry.pageElement?.remove();
  if (entry.canvas) {
    entry.canvas.width = 0;
    entry.canvas.height = 0;
  }

  const cleanup = entry.page
    ? Promise.resolve()
        .then(() => entry.page.cleanup())
        .catch(() => {})
    : Promise.resolve();
  entry.releasePromise = cleanup;
  return cleanup;
}

export async function openPdf(file, root) {
  if (!root || typeof root.append !== "function" || typeof root.ownerDocument?.createElement !== "function") {
    throw makeError("INVALID_ARGUMENT");
  }
  if (
    typeof file === "string" ||
    !file ||
    typeof file.arrayBuffer !== "function" ||
    typeof file.size !== "number"
  ) {
    // Explicitly reject paths/URLs: only a user-picked File/Blob is accepted.
    throw makeError("INVALID_ARGUMENT");
  }

  // Claim this open synchronously before awaiting anything. A newer open on the
  // same root immediately invalidates older pending work; old sessions stay
  // visible until a newer open is fully validated.
  const state = rootState(root);
  const myGeneration = ++state.generation;
  const stale = () => state.generation !== myGeneration;
  const staleError = (cause = undefined) => makeError("SUPERSEDED", cause);
  if (state.cancelPending) {
    const cancel = state.cancelPending;
    state.cancelPending = null;
    try {
      cancel();
    } catch {
      // The stale loading task may already have finished or been destroyed.
    }
  }

  let bytes;
  try {
    bytes = new Uint8Array(await file.arrayBuffer());
  } catch (error) {
    if (stale()) throw staleError(error);
    throw makeError("OPEN_FAILED", error);
  }
  if (stale()) throw staleError();
  if (bytes.byteLength === 0) {
    throw makeError("INVALID_PDF");
  }

  GlobalWorkerOptions.workerSrc = WORKER_SRC;

  const loadingTask = getDocument({
    data: bytes,
    cMapUrl: CMAP_URL,
    cMapPacked: true,
    standardFontDataUrl: STANDARD_FONT_URL,
    wasmUrl: WASM_URL,
    iccUrl: ICC_URL,
    isEvalSupported: false,
    enableXfa: false,
    disableAutoFetch: true,
    disableStream: true,
    useSystemFonts: false,
    verbosity: VerbosityLevel.ERRORS,
  });

  const clearPending = () => {
    if (state.cancelPending === cancelPending) state.cancelPending = null;
  };
  let destroyPromise = null;
  const discardLoadingTask = () => {
    clearPending();
    if (!destroyPromise) {
      destroyPromise = (async () => {
        try {
          await loadingTask.destroy();
        } catch {
          // Ignore cleanup errors while reporting the original open error.
        }
      })();
    }
    return destroyPromise;
  };
  const cancelPending = () => {
    void discardLoadingTask();
  };
  state.cancelPending = cancelPending;

  let pdfDocument;
  try {
    pdfDocument = await loadingTask.promise;
  } catch (error) {
    await discardLoadingTask();
    if (stale()) throw staleError(error);
    if (error instanceof PasswordException || error?.name === "PasswordException") {
      throw makeError("PASSWORD_REQUIRED", error);
    }
    if (error instanceof InvalidPDFException || error?.name === "InvalidPDFException") {
      throw makeError("INVALID_PDF", error);
    }
    throw makeError("OPEN_FAILED", error);
  }
  if (stale()) {
    await discardLoadingTask();
    throw staleError();
  }

  // Reject files without a usable text layer (for example image-only scans).
  let hasText = false;
  try {
    const pageCount = pdfDocument.numPages;
    for (let pageNumber = 1; pageNumber <= pageCount; pageNumber += 1) {
      if (stale()) {
        await discardLoadingTask();
        throw staleError();
      }
      const page = await pdfDocument.getPage(pageNumber);
      try {
        if (stale()) {
          await discardLoadingTask();
          throw staleError();
        }
        const textContent = await page.getTextContent();
        const text = (textContent.items || [])
          .map((item) => (typeof item?.str === "string" ? item.str : ""))
          .join("");
        if (text.trim().length > 0) {
          hasText = true;
          break;
        }
      } finally {
        try {
          await page.cleanup();
        } catch {
          // Cleanup is best-effort here; failure is handled below.
        }
      }
    }
  } catch (error) {
    await discardLoadingTask();
    if (stale()) throw staleError(error);
    throw makeError("INVALID_PDF", error);
  }

  if (stale()) {
    await discardLoadingTask();
    throw staleError();
  }
  if (!hasText) {
    await discardLoadingTask();
    throw makeError("NO_TEXT_LAYER");
  }

  // Opening a new book in the same region switches books and releases the old one.
  // A newer open that arrives while the old session disposes wins this comparison.
  const previousSession = state.session;
  if (previousSession) {
    try {
      await previousSession.dispose();
    } catch {
      // Continue; the old region is already detached synchronously.
    }
  }
  if (stale()) {
    await discardLoadingTask();
    throw staleError();
  }

  const doc = root.ownerDocument;
  const pageCount = pdfDocument.numPages;
  const docId = makeDocId();
  const revision = REVISION;

  const region = doc.createElement("div");
  region.className = "rd02-region";
  region.setAttribute("data-rd02-region", "");
  region.setAttribute("data-doc-id", docId);
  region.setAttribute("data-revision", revision);
  region.setAttribute("role", "region");
  region.setAttribute("aria-label", "PDF 阅读区");
  installRegionStyle(region);

  const stage = doc.createElement("div");
  stage.className = "rd02-stage";
  const status = doc.createElement("p");
  status.className = "rd02-status";
  status.setAttribute("aria-live", "polite");
  stage.append(status);
  region.append(stage);

  let disposed = false;
  let disposePromise = null;
  let pageToken = 0;
  let current = null;

  function dispose() {
    if (disposed) return disposePromise;
    disposed = true;
    pageToken += 1;
    const entry = current;
    current = null;
    const released = releaseEntry(entry);
    region.remove();
    if (state.session === session) {
      state.session = null;
    }
    disposePromise = (async () => {
      await released;
      try {
        await loadingTask.destroy();
      } catch {
        // The worker may already be gone; disposal is idempotent.
      }
    })();
    return disposePromise;
  }

  async function showPage(page) {
    if (disposed) throw makeError("DISPOSED");
    if (!Number.isInteger(page) || page < 1 || page > pageCount) {
      throw makeError("OUT_OF_RANGE");
    }

    const myToken = ++pageToken;
    const previous = current;
    current = null;
    if (previous) releaseEntry(previous);

    let pageProxy = null;
    let pageElement = null;
    let canvas = null;
    let renderTask = null;
    let textLayer = null;
    let pageRoot = null;
    let entry = null;

    const aborted = () =>
      disposed || myToken !== pageToken;

    try {
      pageProxy = await pdfDocument.getPage(page);
      if (aborted()) {
        throw makeError(disposed ? "DISPOSED" : "SUPERSEDED");
      }

      const pageDoc = pageProxy.view;
      const baseWidth = pageDoc[2] - pageDoc[0];

      // Fit the page to the reading region while staying within a sane range.
      const availableWidth = Math.max(280, (region.clientWidth || 820) - 32);
      const naturalWidth = Math.max(1, baseWidth * PixelsPerInch.PDF_TO_CSS_UNITS);
      const fitScale = Math.min(
        MAX_FIT_SCALE,
        Math.max(MIN_FIT_SCALE, availableWidth / naturalWidth),
      );
      const viewport = pageProxy.getViewport({
        scale: fitScale * PixelsPerInch.PDF_TO_CSS_UNITS,
      });
      const dpr = Math.min(MAX_CANVAS_DPR, Math.max(1, globalThis.devicePixelRatio || 1));

      pageElement = doc.createElement("div");
      pageElement.className = "rd02-page";
      pageElement.setAttribute("data-doc-id", docId);
      pageElement.setAttribute("data-revision", revision);
      pageElement.setAttribute("data-page", String(page));
      pageElement.style.width = `${viewport.width}px`;
      pageElement.style.height = `${viewport.height}px`;

      canvas = doc.createElement("canvas");
      canvas.setAttribute("aria-hidden", "true");
      canvas.width = Math.max(1, Math.floor(viewport.width * dpr));
      canvas.height = Math.max(1, Math.floor(viewport.height * dpr));
      canvas.style.width = `${viewport.width}px`;
      canvas.style.height = `${viewport.height}px`;
      pageElement.append(canvas);

      pageRoot = doc.createElement("div");
      pageRoot.className = "textLayer";
      pageRoot.setAttribute("data-doc-id", docId);
      pageRoot.setAttribute("data-revision", revision);
      pageRoot.setAttribute("data-page", String(page));
      pageRoot.style.setProperty("--scale-factor", String(viewport.scale));
      pageRoot.style.setProperty("--user-unit", "1");
      pageRoot.style.setProperty("--total-scale-factor", String(viewport.scale));
      pageElement.append(pageRoot);

      entry = {
        token: myToken,
        page: pageProxy,
        pageElement,
        canvas,
        renderTask: null,
        textLayer: null,
        released: false,
        releasePromise: null,
      };
      current = entry;

      stage.append(pageElement);
      region.setAttribute("data-page", String(page));
      status.textContent = `第 ${page} / ${pageCount} 页`;

      renderTask = pageProxy.render({
        canvas,
        viewport,
        transform: dpr !== 1 ? [dpr, 0, 0, dpr, 0, 0] : null,
      });
      entry.renderTask = renderTask;

      const textPromise = (async () => {
        const textContent = await pageProxy.getTextContent();
        if (aborted()) {
          throw makeError(disposed ? "DISPOSED" : "SUPERSEDED");
        }
        textLayer = new TextLayer({
          textContentSource: textContent,
          container: pageRoot,
          viewport,
        });
        entry.textLayer = textLayer;
        await textLayer.render();
      })();

      await Promise.all([renderTask.promise, textPromise]);
      if (aborted()) {
        throw makeError(disposed ? "DISPOSED" : "SUPERSEDED");
      }
      return pageRoot;
    } catch (error) {
      if (entry) {
        releaseEntry(entry);
        if (current === entry) current = null;
      } else {
        if (pageElement) pageElement.remove();
        if (canvas) {
          canvas.width = 0;
          canvas.height = 0;
        }
        if (pageProxy) {
          try {
            await pageProxy.cleanup();
          } catch {
            // Ignore best-effort cleanup.
          }
        }
      }
      if (aborted()) {
        throw makeError(disposed ? "DISPOSED" : "SUPERSEDED", error);
      }
      if (error instanceof PdfOpenError) throw error;
      if (isAbortError(error)) {
        throw makeError("SUPERSEDED", error);
      }
      throw makeError("RENDER_FAILED", error);
    }
  }

  if (stale()) {
    await discardLoadingTask();
    throw staleError();
  }

  root.append(region);

  const session = {
    get pageCount() {
      return pageCount;
    },
    docId,
    revision,
    showPage,
    dispose,
  };
  clearPending();
  state.session = session;
  return session;
}

export default openPdf;
