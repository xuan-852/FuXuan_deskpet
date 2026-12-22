import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { makeAnchor, resolveAnchor } from './index.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

/**
 * 轻量但语义忠实的 DOM / Range 测试替身（零外部依赖，兼容 W3C textContent 与 UTF-16 偏移）。
 */
class MiniNode {
  constructor(nodeType, ownerDocument) {
    this.nodeType = nodeType;
    this.ownerDocument = ownerDocument;
    this.parentNode = null;
    this.childNodes = [];
  }

  appendChild(child) {
    child.parentNode = this;
    this.childNodes.push(child);
    return child;
  }

  contains(other) {
    let cur = other;
    while (cur) {
      if (cur === this) return true;
      cur = cur.parentNode;
    }
    return false;
  }
}

class MiniText extends MiniNode {
  constructor(data, ownerDocument) {
    super(3, ownerDocument);
    this.data = data;
    this.nodeValue = data;
  }

  get textContent() {
    return this.data;
  }
}

class MiniElement extends MiniNode {
  constructor(tagName, attrs, ownerDocument) {
    super(1, ownerDocument);
    this.tagName = tagName.toUpperCase();
    this._attrs = new Map(Object.entries(attrs || {}));
  }

  getAttribute(name) {
    return this._attrs.has(name) ? this._attrs.get(name) : null;
  }

  setAttribute(name, value) {
    this._attrs.set(name, String(value));
  }

  get textContent() {
    return this.childNodes.map((c) => c.textContent).join('');
  }
}

function collectTextNodes(node, out = []) {
  if (node.nodeType === 3) {
    out.push(node);
    return out;
  }
  for (const child of node.childNodes) {
    collectTextNodes(child, out);
  }
  return out;
}

class MiniRange {
  constructor() {
    this.startContainer = null;
    this.startOffset = 0;
    this.endContainer = null;
    this.endOffset = 0;
  }

  setStart(node, offset) {
    this.startContainer = node;
    this.startOffset = offset;
  }

  setEnd(node, offset) {
    this.endContainer = node;
    this.endOffset = offset;
  }

  get collapsed() {
    return this.startContainer === this.endContainer && this.startOffset === this.endOffset;
  }

  get commonAncestorContainer() {
    if (!this.startContainer || !this.endContainer) return null;
    const ancestors = new Set();
    let cur = this.startContainer;
    while (cur) {
      ancestors.add(cur);
      cur = cur.parentNode;
    }
    cur = this.endContainer;
    while (cur) {
      if (ancestors.has(cur)) return cur;
      cur = cur.parentNode;
    }
    return null;
  }

  toString() {
    const root = this.commonAncestorContainer;
    if (!root) return '';
    if (this.startContainer === this.endContainer && this.startContainer.nodeType === 3) {
      return this.startContainer.data.slice(this.startOffset, this.endOffset);
    }
    const textNodes = collectTextNodes(root);
    let inRange = false;
    const parts = [];
    for (const tn of textNodes) {
      if (tn === this.startContainer) {
        inRange = true;
        if (tn === this.endContainer) {
          parts.push(tn.data.slice(this.startOffset, this.endOffset));
          break;
        }
        parts.push(tn.data.slice(this.startOffset));
      } else if (tn === this.endContainer) {
        parts.push(tn.data.slice(0, this.endOffset));
        break;
      } else if (inRange) {
        parts.push(tn.data);
      }
    }
    return parts.join('');
  }
}

class MiniDocument {
  createElement(tag, attrs = {}) {
    return new MiniElement(tag, attrs, this);
  }

  createTextNode(text) {
    return new MiniText(text, this);
  }

  createRange() {
    return new MiniRange();
  }
}

function createPage(doc, { docId = 'reading-session-01', revision = '1', page = 1 }, spans) {
  const root = doc.createElement('div', {
    class: 'textLayer',
    'data-doc-id': docId,
    'data-revision': revision,
    'data-page': String(page),
  });
  const nodes = [];
  for (const text of spans) {
    const span = doc.createElement('span');
    const tn = doc.createTextNode(text);
    span.appendChild(tn);
    root.appendChild(span);
    nodes.push(tn);
  }
  return { root, nodes };
}

test('同页重复句：锁定第二处，不混淆第一处，样例 Anchor 完全一致', () => {
  const doc = new MiniDocument();
  const target = '观测本身不会改变结论';
  const { root, nodes } = createPage(
    doc,
    { docId: 'reading-session-01', revision: '1', page: 1 },
    [
      '第一段：',
      target,
      '。\n第二段：',
      target,
      '。',
    ]
  );

  // 第一处
  const r1 = doc.createRange();
  r1.setStart(nodes[1], 0);
  r1.setEnd(nodes[1], target.length);
  const a1 = makeAnchor(root, r1, 'reading-session-01', '1', 1);

  // 第二处
  const r2 = doc.createRange();
  r2.setStart(nodes[3], 0);
  r2.setEnd(nodes[3], target.length);
  const a2 = makeAnchor(root, r2, 'reading-session-01', '1', 1);

  assert.ok(a1 && a2);
  assert.equal(a1.quote, target);
  assert.equal(a2.quote, target);
  assert.notEqual(a1.start, a2.start);
  assert.notEqual(a1.end, a2.end);
  assert.equal(a1.start, 4);
  assert.equal(a1.end, 14);
  assert.equal(a2.start, 20);
  assert.equal(a2.end, 30);

  // 回放必须严格落回第二处节点，而非第一处
  const resolved2 = resolveAnchor(root, a2);
  assert.ok(resolved2);
  assert.equal(resolved2.startContainer, nodes[3]);
  assert.equal(resolved2.startOffset, 0);
  assert.equal(resolved2.endContainer, nodes[3]);
  assert.equal(resolved2.endOffset, target.length);
  assert.equal(resolved2.toString(), target);

  // 与提交的 sample-anchor.json 逐字段核对
  const sample = JSON.parse(fs.readFileSync(path.join(__dirname, 'sample-anchor.json'), 'utf8'));
  assert.deepEqual(a2, sample);
});

test('跨页重复句：不同页可区分，错误页回放必须返回 null', () => {
  const doc = new MiniDocument();
  const sentence = '此处引用完全相同的一句话，用于核对页码隔离。';
  const p1 = createPage(doc, { docId: 'doc-book-01', revision: '2', page: 1 }, ['页首：', sentence]);
  const p2 = createPage(doc, { docId: 'doc-book-01', revision: '2', page: 2 }, ['页首：', sentence]);

  const r1 = doc.createRange();
  r1.setStart(p1.nodes[1], 0);
  r1.setEnd(p1.nodes[1], sentence.length);

  const r2 = doc.createRange();
  r2.setStart(p2.nodes[1], 0);
  r2.setEnd(p2.nodes[1], sentence.length);

  const a1 = makeAnchor(p1.root, r1, 'doc-book-01', '2', 1);
  const a2 = makeAnchor(p2.root, r2, 'doc-book-01', '2', 2);

  assert.ok(a1 && a2);
  assert.equal(a1.page, 1);
  assert.equal(a2.page, 2);
  assert.equal(a1.start, a2.start);
  assert.equal(resolveAnchor(p2.root, a1), null);
  assert.equal(resolveAnchor(p1.root, a2), null);
  assert.equal(resolveAnchor(p2.root, a2)?.toString(), sentence);
});

test('换行、CRLF、中文标点、多 span 跨节点与代理对（UTF-16 偏移）', () => {
  const doc = new MiniDocument();
  const { root, nodes } = createPage(
    doc,
    { docId: 'doc-punct-01', revision: '1', page: 3 },
    [
      '甲：“第一行”\r\n',
      '乙：‘第二行——',
      '含符号……（注：𠀀）’；',
      '\n丙：第三行。',
    ]
  );

  // 从 nodes[1] 中间跨到 nodes[2] 末尾（包含中文破折号、省略号、全角括号、代理对 U+20000）
  const r = doc.createRange();
  r.setStart(nodes[1], 2); // 从 ‘ 开始
  r.setEnd(nodes[2], nodes[2].data.length); // 到 ； 结束

  const anchor = makeAnchor(root, r, 'doc-punct-01', '1', 3);
  assert.ok(anchor);
  assert.equal(anchor.quote, '‘第二行——含符号……（注：𠀀）’；');
  assert.equal(anchor.quote, root.textContent.slice(anchor.start, anchor.end));

  const resolved = resolveAnchor(root, anchor);
  assert.ok(resolved);
  assert.equal(resolved.startContainer, nodes[1]);
  assert.equal(resolved.startOffset, 2);
  assert.equal(resolved.endContainer, nodes[2]);
  assert.equal(resolved.endOffset, nodes[2].data.length);
  assert.equal(resolved.toString(), anchor.quote);

  // 即使文本后面插入完全一样的句子，也不能因为位置不同而误匹配
  assert.equal(resolveAnchor(root, { ...anchor, start: anchor.start + 1, end: anchor.end + 1 }), null);
});

test('Element 节点边界与中间空 Text 节点处理', () => {
  const doc = new MiniDocument();
  const { root, nodes } = createPage(
    doc,
    { docId: 'doc-elem-01', revision: '1', page: 1 },
    ['前缀', '', '目标片段', '后缀']
  );

  // 使用 pageRoot 的 Element 边界 [1, 3) 覆盖 '' 和 '目标片段'
  const r = doc.createRange();
  r.setStart(root, 1);
  r.setEnd(root, 3);

  const anchor = makeAnchor(root, r, 'doc-elem-01', '1', 1);
  assert.ok(anchor);
  assert.equal(anchor.start, 2);
  assert.equal(anchor.end, 6);
  assert.equal(anchor.quote, '目标片段');

  const resolved = resolveAnchor(root, anchor);
  assert.ok(resolved);
  assert.equal(resolved.startContainer, nodes[2]);
  assert.equal(resolved.startOffset, 0);
  assert.equal(resolved.endContainer, nodes[2]);
  assert.equal(resolved.endOffset, 4);
  assert.equal(resolved.toString(), '目标片段');
});

test('跨页选区明确拒绝', () => {
  const doc = new MiniDocument();
  const book = doc.createElement('div', { class: 'pdfViewer' });
  const p1 = createPage(doc, { docId: 'doc-cross-01', revision: '1', page: 1 }, ['第一页结尾。']);
  const p2 = createPage(doc, { docId: 'doc-cross-01', revision: '1', page: 2 }, ['第二页开头。']);
  book.appendChild(p1.root);
  book.appendChild(p2.root);

  const crossRange = doc.createRange();
  crossRange.setStart(p1.nodes[0], 0);
  crossRange.setEnd(p2.nodes[0], 3);

  assert.equal(makeAnchor(p1.root, crossRange, 'doc-cross-01', '1', 1), null);
  assert.equal(makeAnchor(p2.root, crossRange, 'doc-cross-01', '1', 2), null);
});

test('重排原文不一致、换文档、跨版本、坏路径 docId 或非法参数均必须失效', () => {
  const doc = new MiniDocument();
  const target = '唯一需要核对的句段';
  const orig = createPage(doc, { docId: 'doc-valid-01', revision: '1', page: 1 }, ['前言：', target, '。']);
  const r = doc.createRange();
  r.setStart(orig.nodes[1], 0);
  r.setEnd(orig.nodes[1], target.length);

  const anchor = makeAnchor(orig.root, r, 'doc-valid-01', '1', 1);
  assert.ok(anchor);

  // 1. 重排：前面多了一个字，虽然原文仍在页内，但绝不允许靠全局搜索误中
  const reflowed = createPage(doc, { docId: 'doc-valid-01', revision: '1', page: 1 }, ['新前言：', target, '。']);
  assert.equal(resolveAnchor(reflowed.root, anchor), null);

  // 2. 换文档
  const otherDoc = createPage(doc, { docId: 'doc-valid-02', revision: '1', page: 1 }, ['前言：', target, '。']);
  assert.equal(resolveAnchor(otherDoc.root, anchor), null);

  // 3. 跨版本
  const otherRev = createPage(doc, { docId: 'doc-valid-01', revision: '2', page: 1 }, ['前言：', target, '。']);
  assert.equal(resolveAnchor(otherRev.root, anchor), null);

  // 4. 宿主与参数不一致
  assert.equal(makeAnchor(orig.root, r, 'doc-valid-02', '1', 1), null);
  assert.equal(makeAnchor(orig.root, r, 'doc-valid-01', '2', 1), null);
  assert.equal(makeAnchor(orig.root, r, 'doc-valid-01', '1', 2), null);

  // 5. 折叠空选区 / 反向区间
  const collapsed = doc.createRange();
  collapsed.setStart(orig.nodes[1], 2);
  collapsed.setEnd(orig.nodes[1], 2);
  assert.equal(makeAnchor(orig.root, collapsed, 'doc-valid-01', '1', 1), null);

  const reversed = doc.createRange();
  reversed.setStart(orig.nodes[1], 5);
  reversed.setEnd(orig.nodes[1], 2);
  assert.equal(makeAnchor(orig.root, reversed, 'doc-valid-01', '1', 1), null);

  // 6. 非法 docId（含路径 / 盘符 / 遍历）/ 非法 revision / 非法 page
  for (const badDocId of ['', '  ', 'a/b', 'a\\b', 'C:\\book.pdf', '../x', 'doc:1']) {
    const badPage = createPage(doc, { docId: badDocId, revision: '1', page: 1 }, [target]);
    const br = doc.createRange();
    br.setStart(badPage.nodes[0], 0);
    br.setEnd(badPage.nodes[0], target.length);
    assert.equal(makeAnchor(badPage.root, br, badDocId, '1', 1), null, `docId=${JSON.stringify(badDocId)}`);
  }

  for (const badRev of ['0', '-1', '01', '1.0', 'v1', '']) {
    const badPage = createPage(doc, { docId: 'doc-valid-01', revision: badRev, page: 1 }, [target]);
    const br = doc.createRange();
    br.setStart(badPage.nodes[0], 0);
    br.setEnd(badPage.nodes[0], target.length);
    assert.equal(makeAnchor(badPage.root, br, 'doc-valid-01', badRev, 1), null, `rev=${JSON.stringify(badRev)}`);
  }

  assert.equal(makeAnchor(orig.root, r, 'doc-valid-01', '1', 0), null);
  assert.equal(makeAnchor(orig.root, r, 'doc-valid-01', '1', -1), null);
  assert.equal(makeAnchor(orig.root, r, 'doc-valid-01', '1', 1.5), null);

  // 7. quote 与区间长度不符或越界
  assert.equal(resolveAnchor(orig.root, { ...anchor, quote: '其他文本' }), null);
  assert.equal(resolveAnchor(orig.root, { ...anchor, end: 999 }), null);
  assert.equal(resolveAnchor(orig.root, { ...anchor, start: -1 }), null);
});
