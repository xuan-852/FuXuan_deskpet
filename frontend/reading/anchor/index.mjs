/**
 * RD03 — 页内文本层稳定锚点
 *
 * 契约：
 * - 宿主节点 `pageRoot` 必须提供 `data-doc-id`、`data-revision`、`data-page`
 * - `Anchor = { docId, revision, page, start, end, quote }`
 *   - `docId`: 不含路径的非空会话字符串
 *   - `revision`: 正整数字符串（`/^[1-9]\d*$/`）
 *   - `page`: 从 1 开始的正整数
 *   - `[start, end)`: `pageRoot.textContent` 的 UTF-16 半开区间
 *   - `quote`: `pageRoot.textContent.slice(start, end)` 原文切片
 *
 * 严格禁止全局字符串搜索猜测原文位置：
 * - `makeAnchor` 只从 Range 边界节点与偏移按 DOM 树序计算 UTF-16 偏移
 * - `resolveAnchor` 只按 `[start, end)` 切片并严格校验 `quote` 与宿主元数据
 */

const POSITIVE_INT_RE = /^[1-9]\d*$/;
const CONTROL_CHAR_RE = /[\x00-\x1f\x7f]/;
const PATH_FORBIDDEN_RE = /[\\/:]/;

const ELEMENT_NODE = 1;
const TEXT_NODE = 3;

function isValidDocId(docId) {
  if (typeof docId !== 'string') return false;
  if (docId.length === 0 || docId.trim() !== docId) return false;
  if (CONTROL_CHAR_RE.test(docId)) return false;
  if (PATH_FORBIDDEN_RE.test(docId)) return false;
  if (docId === '.' || docId === '..' || docId.includes('..')) return false;
  return true;
}

function isValidRevision(revision) {
  return typeof revision === 'string' && POSITIVE_INT_RE.test(revision);
}

function isValidPageNumber(page) {
  return typeof page === 'number' && Number.isSafeInteger(page) && page >= 1;
}

function isValidPageRoot(pageRoot) {
  return Boolean(
    pageRoot &&
      typeof pageRoot === 'object' &&
      pageRoot.nodeType === ELEMENT_NODE &&
      typeof pageRoot.getAttribute === 'function' &&
      typeof pageRoot.contains === 'function' &&
      pageRoot.childNodes
  );
}

function readHostMeta(pageRoot) {
  if (!isValidPageRoot(pageRoot)) return null;
  const docId = pageRoot.getAttribute('data-doc-id');
  const revision = pageRoot.getAttribute('data-revision');
  const pageRaw = pageRoot.getAttribute('data-page');

  if (!isValidDocId(docId)) return null;
  if (!isValidRevision(revision)) return null;
  if (typeof pageRaw !== 'string' || !POSITIVE_INT_RE.test(pageRaw)) return null;

  const page = Number(pageRaw);
  if (!isValidPageNumber(page)) return null;

  return { docId, revision, page };
}

function isValidBoundaryPoint(container, offset) {
  if (!container || typeof container !== 'object') return false;
  if (!Number.isSafeInteger(offset) || offset < 0) return false;

  if (container.nodeType === TEXT_NODE) {
    const text = typeof container.data === 'string' ? container.data : container.nodeValue;
    return typeof text === 'string' && offset <= text.length;
  }

  if (container.nodeType === ELEMENT_NODE && container.childNodes) {
    return offset <= container.childNodes.length;
  }

  return false;
}

function collectTextAndOffsets(pageRoot, startContainer, startOffset, endContainer, endOffset) {
  const parts = [];
  let cursor = 0;
  let start = null;
  let end = null;
  let failed = false;

  function checkBoundaryBeforeChild(node, childIndex) {
    if (node === startContainer && startOffset === childIndex && start === null) {
      start = cursor;
    }
    if (node === endContainer && endOffset === childIndex && end === null) {
      end = cursor;
    }
  }

  function walk(node) {
    if (failed || !node) return;

    if (node.nodeType === TEXT_NODE) {
      const text = typeof node.data === 'string' ? node.data : node.nodeValue;
      if (typeof text !== 'string') {
        failed = true;
        return;
      }
      if (node === startContainer && start === null) {
        start = cursor + startOffset;
      }
      if (node === endContainer && end === null) {
        end = cursor + endOffset;
      }
      if (text.length > 0) {
        parts.push(text);
        cursor += text.length;
      }
      return;
    }

    if (node.nodeType === ELEMENT_NODE && node.childNodes) {
      const count = node.childNodes.length;
      for (let i = 0; i < count; i++) {
        checkBoundaryBeforeChild(node, i);
        walk(node.childNodes[i]);
        if (failed) return;
      }
      checkBoundaryBeforeChild(node, count);
    }
  }

  walk(pageRoot);

  if (failed || start === null || end === null) {
    return null;
  }

  return {
    text: parts.join(''),
    start,
    end,
  };
}

function collectTextEntries(pageRoot) {
  const entries = [];
  const parts = [];
  let cursor = 0;

  function walk(node) {
    if (!node) return;

    if (node.nodeType === TEXT_NODE) {
      const text = typeof node.data === 'string' ? node.data : node.nodeValue;
      if (typeof text !== 'string') return;
      if (text.length > 0) {
        const start = cursor;
        cursor += text.length;
        parts.push(text);
        entries.push({ node, start, end: cursor });
      }
      return;
    }

    if (node.nodeType === ELEMENT_NODE && node.childNodes) {
      const count = node.childNodes.length;
      for (let i = 0; i < count; i++) {
        walk(node.childNodes[i]);
      }
    }
  }

  walk(pageRoot);
  return { entries, text: parts.join('') };
}

/**
 * 基于页内文本层与 Range 生成稳定锚点。
 *
 * @param {Element} pageRoot 含 data-doc-id / data-revision / data-page 的页文本层根节点
 * @param {Range} range 浏览器 DOM Range
 * @param {string} docId 不含路径的会话文档标识
 * @param {string} revision 正整数字符串版本号
 * @param {number} page 从 1 开始的页码
 * @returns {{docId:string, revision:string, page:number, start:number, end:number, quote:string} | null}
 */
export function makeAnchor(pageRoot, range, docId, revision, page) {
  const host = readHostMeta(pageRoot);
  if (!host) return null;

  if (!isValidDocId(docId) || !isValidRevision(revision) || !isValidPageNumber(page)) {
    return null;
  }

  if (docId !== host.docId || revision !== host.revision || page !== host.page) {
    return null;
  }

  if (!range || typeof range !== 'object') return null;
  if (range.collapsed === true) return null;

  const { startContainer, startOffset, endContainer, endOffset, commonAncestorContainer } = range;

  if (!isValidBoundaryPoint(startContainer, startOffset)) return null;
  if (!isValidBoundaryPoint(endContainer, endOffset)) return null;

  // 严格拒绝跨页或越界选区
  if (!pageRoot.contains(startContainer) || !pageRoot.contains(endContainer)) {
    return null;
  }
  if (commonAncestorContainer != null && !pageRoot.contains(commonAncestorContainer)) {
    return null;
  }

  const resolved = collectTextAndOffsets(
    pageRoot,
    startContainer,
    startOffset,
    endContainer,
    endOffset
  );
  if (!resolved) return null;

  const { text, start, end } = resolved;
  if (start < 0 || end <= start || end > text.length) {
    return null;
  }

  const quote = text.slice(start, end);
  if (quote.length === 0) return null;

  return {
    docId: host.docId,
    revision: host.revision,
    page: host.page,
    start,
    end,
    quote,
  };
}

/**
 * 将锚点严格解析回页内 DOM Range。
 * 换文档、跨版本、跨页、越界或原文切片不一致时返回 null，绝不退回全局搜索。
 *
 * @param {Element} pageRoot 含 data-doc-id / data-revision / data-page 的页文本层根节点
 * @param {{docId:string, revision:string, page:number, start:number, end:number, quote:string}} anchor
 * @returns {Range | null}
 */
export function resolveAnchor(pageRoot, anchor) {
  const host = readHostMeta(pageRoot);
  if (!host) return null;

  if (!anchor || typeof anchor !== 'object') return null;

  const { docId, revision, page, start, end, quote } = anchor;

  if (!isValidDocId(docId) || !isValidRevision(revision) || !isValidPageNumber(page)) {
    return null;
  }
  if (docId !== host.docId || revision !== host.revision || page !== host.page) {
    return null;
  }

  if (!Number.isSafeInteger(start) || !Number.isSafeInteger(end)) return null;
  if (start < 0 || end <= start) return null;
  if (typeof quote !== 'string' || quote.length !== end - start) return null;

  const { entries, text } = collectTextEntries(pageRoot);
  if (end > text.length) return null;

  if (text.slice(start, end) !== quote) {
    return null;
  }

  let startEntry = null;
  let endEntry = null;

  for (let i = 0; i < entries.length; i++) {
    const entry = entries[i];
    if (startEntry === null && entry.end > start) {
      startEntry = entry;
    }
    if (entry.end >= end) {
      endEntry = entry;
      break;
    }
  }

  if (!startEntry || !endEntry) return null;

  const doc = pageRoot.ownerDocument || (typeof document !== 'undefined' ? document : null);
  if (!doc || typeof doc.createRange !== 'function') return null;

  const range = doc.createRange();
  range.setStart(startEntry.node, start - startEntry.start);
  range.setEnd(endEntry.node, end - endEntry.start);

  return range;
}
