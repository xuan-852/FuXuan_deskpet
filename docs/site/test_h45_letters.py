# -*- coding: utf-8 -*-
"""Offline CPU tests for H45 D8 letters.js afternoon multi-turn view and legacy compatibility.

Uses Node's vm module with a minimal DOM stub that forbids innerHTML and monitors storage,
history and network calls. Pure synthetic fixture data only; no build.py or network access.
"""
from __future__ import annotations

import json
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
LETTERS_JS = HERE / "src" / "letters.js"


DOM_STUB = r"""
class ClassList {
  constructor(el){ this.el = el; }
  _set(){ return new Set(this.el.className ? this.el.className.split(/\s+/).filter(Boolean) : []); }
  _save(s){ this.el.className = Array.from(s).join(' '); }
  add(...cs){ const s=this._set(); cs.forEach(c=>s.add(c)); this._save(s); }
  remove(...cs){ const s=this._set(); cs.forEach(c=>s.delete(c)); this._save(s); }
  contains(c){ return this._set().has(c); }
  toggle(c, force){
    const s=this._set();
    const on = force===undefined ? !s.has(c) : !!force;
    if(on) s.add(c); else s.delete(c);
    this._save(s);
    return on;
  }
}
class Element {
  constructor(tag, doc){
    this.tagName = tag.toUpperCase();
    this.ownerDocument = doc;
    this.children = [];
    this.parentNode = null;
    this.className = '';
    this._ownText = '';
    this.attributes = {};
    this.hidden = false;
    this.disabled = false;
    this.tabIndex = 0;
    this.isConnected = false;
    this.classList = new ClassList(this);
  }
  get textContent(){
    return this._ownText + this.children.map(c => c.textContent).join('');
  }
  set textContent(v){
    this.children.forEach(c => { c.parentNode = null; c.isConnected = false; });
    this.children = [];
    this._ownText = v == null ? '' : String(v);
  }
  set innerHTML(v){
    throw new Error('innerHTML assignment is forbidden in afternoon view: ' + String(v).slice(0, 60));
  }
  get innerHTML(){
    return '<text-only>' + this.textContent.length + '</text-only>';
  }
  _markConnected(flag){
    this.isConnected = flag;
    this.children.forEach(c => c._markConnected(flag));
  }
  appendChild(c){
    if(c.parentNode) c.remove();
    this.children.push(c);
    c.parentNode = this;
    c._markConnected(this.isConnected);
    return c;
  }
  append(...cs){ cs.forEach(c => { if(typeof c === 'string'){ const t=new Element('#text', this.ownerDocument); t.textContent=c; this.appendChild(t); } else this.appendChild(c); }); }
  replaceChildren(...cs){
    this.children.forEach(c => { c.parentNode = null; c.isConnected = false; });
    this.children = [];
    this._ownText = '';
    this.append(...cs);
  }
  remove(){
    if(this.parentNode){
      this.parentNode.children = this.parentNode.children.filter(x => x !== this);
      this.parentNode = null;
    }
    this._markConnected(false);
  }
  setAttribute(k, v){ this.attributes[k] = String(v); }
  getAttribute(k){ return Object.prototype.hasOwnProperty.call(this.attributes, k) ? this.attributes[k] : null; }
  scrollIntoView(){}
  focus(){}
  click(){ if(!this.disabled && typeof this.onclick === 'function') return this.onclick({ target: this }); }
}
function walk(el, out){
  out = out || [];
  out.push(el);
  for(const c of el.children) walk(c, out);
  return out;
}
function findByClass(root, cls){ return walk(root).filter(e => e.classList.contains(cls)); }
function findButtons(root, label){
  return walk(root).filter(e => e.tagName === 'BUTTON' && (label === undefined || e.textContent === label || e.textContent.includes(label)));
}

const root = new Element('div', null);
root.isConnected = true;
const document = {
  createElement(tag){ return new Element(tag, document); },
  createTextNode(t){ const e = new Element('#text', document); e.textContent = t; return e; },
};
const storageTrap = new Proxy({}, {
  get(t, k){ throw new Error('Web Storage must not be accessed: ' + String(k)); },
  set(t, k){ throw new Error('Web Storage must not be written: ' + String(k)); },
});
let historyWrites = 0;
let iframeCreated = 0;
const _origCreate = document.createElement;
document.createElement = function(tag){
  if(String(tag).toLowerCase() === 'iframe') iframeCreated++;
  return _origCreate(tag);
};
const history = {
  state: null,
  replaceState(){ historyWrites++; },
};
const location = { protocol: 'http:' };
const window = { addEventListener(){}, removeEventListener(){} };

function el(parent, tag, text, cls){
  const n = document.createElement(tag);
  if(text != null) n.textContent = text;
  if(cls) n.className = cls;
  parent.appendChild(n);
  return n;
}
"""


class LettersD8Tests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.node = shutil.which("node")
        assert cls.node, "node is required for offline DOM execution tests"
        cls.src = LETTERS_JS.read_text(encoding="utf-8")

    def run_js(self, body: str) -> dict:
        script = (
            "'use strict';\n" + DOM_STUB + "\n"
            + self.src + "\n"
            + "const localStorage = storageTrap; const sessionStorage = storageTrap;\n"
            + "const assert = (cond, msg) => { if(!cond) throw new Error('ASSERT FAILED: ' + msg); };\n"
            + "(async () => {\n" + body + "\n})().then(r => process.stdout.write(JSON.stringify(r))).catch(e => { console.error(e && e.stack || e); process.exit(1); });\n"
        )
        with tempfile.TemporaryDirectory() as td:
            p = Path(td) / "run.js"
            p.write_text(script, encoding="utf-8")
            proc = subprocess.run([self.node, str(p)], capture_output=True, text=True, timeout=30, encoding="utf-8")
        if proc.returncode != 0:
            self.fail(f"Node execution failed:\n{proc.stderr}\n{proc.stdout}")
        return json.loads(proc.stdout or "{}")

    def fixture(self) -> str:
        tracks = []
        for ti, title in enumerate(["薄荷午后", "酸汤夜晚"]):
            samples = []
            for code in ["A", "B", "C"]:
                method = f"SCHEME_SECRET_{code}_{ti}"
                # Real shape: 8 turns, turn index 6 (7th turn) has reply = preset text and preset = label.
                turns = [
                    {"role": "符玄", "user": f"情境{ti}用户第{k+1}轮 {code}", "reply": f"模型可见回复_{code}_{ti}_{k}", "preset": ""}
                    for k in range(8)
                ]
                preset_body = f"预置原话正文_{code}_{ti}_本座上周陪你在花市砍价"
                turns[6] = {
                    "role": "符玄",
                    "user": f"情境{ti}预设轮追问 {code}",
                    "reply": preset_body,
                    "preset": "预置误记，非模型回复",
                }
                samples.append({"code": code, "method": method, "turns": turns})
            tracks.append({
                "title": title,
                "shared": f"公开资料：共享称呼「阿迟」· 第{ti}情境公开近况",
                "samples": samples,
            })
        # XSS trap payloads to prove textContent-only rendering.
        tracks[0]["samples"][0]["turns"][0]["reply"] = 'TRAP_XSS <img src=x onerror="window.bad=1"> </script>'
        tracks[0]["samples"][0]["method"] = 'METHOD_TRAP <b>密</b>'
        return json.dumps({"tracks": tracks}, ensure_ascii=False)

    def test_node_syntax_and_no_unsafe_sinks(self):
        subprocess.run([self.node, "--check", str(LETTERS_JS)], check=True, timeout=20)
        idx = self.src.index("function renderAfternoonLetters")
        new_code = self.src[idx:]
        for bad in ("innerHTML", "outerHTML", "insertAdjacentHTML", "localStorage", "sessionStorage", "fetch(", "XMLHttpRequest", "cookie", "replaceState", "indexedDB"):
            self.assertNotIn(bad, new_code, f"unsafe token in afternoon code: {bad}")

    def test_legacy_default_unchanged_when_rounds_missing_or_empty(self):
        res = self.run_js("""
          const r1 = document.createElement('div'); r1.isConnected = true;
          await renderLetters(r1);
          const r2 = document.createElement('div'); r2.isConnected = true;
          await renderLetters(r2, {tracks: []});
          const r3 = document.createElement('div'); r3.isConnected = true;
          await renderLetters(r3, null);
          return {
            h2s: [r1, r2, r3].map(r => findByClass(r, 'lt-header')[0].children[0].children[1].textContent),
            pmCount: [r1, r2, r3].filter(r => findByClass(r, 'lt-pm').length).length,
            msg: findByClass(r1, 'lt-message')[0].textContent,
          };
        """)
        self.assertEqual(res["h2s"], ["四封回信", "四封回信", "四封回信"])
        self.assertEqual(res["pmCount"], 0)
        self.assertIn("未能取信", res["msg"])

    def test_afternoon_full_flow_and_choose_then_reveal(self):
        res = self.run_js(f"""
          const rounds = {self.fixture()};
          const out = {{}};
          const r = document.createElement('div'); r.isConnected = true;
          await renderLetters(r, rounds);
          out.title = walk(r).find(e => e.tagName === 'H2').textContent;
          out.hasChips = findByClass(r, 'lt-pm-chip').length;
          out.methodHiddenBefore = !walk(r).some(e => e.tagName === 'DIV' || e.tagName === 'SPAN' || e.tagName === 'BUTTON' ? false : false) &&
            !(['SCHEME_SECRET_A_0','SCHEME_SECRET_B_0','METHOD_TRAP'].some(m => r.textContent.includes(m)));
          out.revealDisabledBefore = findButtons(r, '揭晓方案')[0].disabled;
          // XSS trap is literal text, never parsed HTML.
          out.trapLiteral = r.textContent.includes('TRAP_XSS <img src=x onerror="window.bad=1">');
          // Switch to sample B on track 0: preset is a label next to the single reply text (not a duplicate body box).
          findButtons(r, 'B')[0].click();
          const badges = findByClass(r, 'lt-pm-preset-badge');
          out.badgeCount = badges.length;
          out.badgeLabel = badges[0] && badges[0].textContent;
          out.badgeInsideReply = !!(badges[0] && findByClass(r, 'lt-pm-reply').some(rb => walk(rb).includes(badges[0])));
          const replyBodies = walk(r).filter(e => e.classList.contains('lt-text') && e.textContent.startsWith('预置原话正文_B_0'));
          out.presetBodyCount = replyBodies.length;
          out.oldPresetBoxCount = findByClass(r, 'lt-pm-preset').length;
          out.presetLabelled = r.textContent.includes('预置误记，非模型回复');
          out.sharedLine = findByClass(r, 'lt-pm-shared')[0].textContent;
          // Sample B has method SCHEME_SECRET_B_0 still hidden.
          out.methodStillHidden = !r.textContent.includes('SCHEME_SECRET_');
          // Vote for sample B: method must still be hidden until reveal button clicked.
          findButtons(r, '选这组')[0].click();
          out.methodHiddenAfterPick = !r.textContent.includes('SCHEME_SECRET_') && !r.textContent.includes('METHOD_TRAP');
          out.revealEnabledAfterPick = !findButtons(r, '揭晓方案')[0].disabled;
          // Reveal!
          findButtons(r, '揭晓方案')[0].click();
          out.revealedText = findByClass(r, 'lt-pm-reveal-summary')[0].textContent;
          out.headH3 = walk(findByClass(r, 'lt-pm-card')[0]).find(e => e.tagName === 'H3').textContent;
          out.voteDisabledAfterReveal = findButtons(r, '已选这组')[0].disabled;
          // Switch to sample C after reveal -> its method visible in header.
          findButtons(r, 'C · SCHEME_SECRET_C_0')[0].click();
          out.sampleCHeader = walk(findByClass(r, 'lt-pm-card')[0]).find(e => e.tagName === 'H3').textContent;
          // Switch scenario to track 2 (index 1): independent state (unpicked, unrevealed).
          findButtons(r, '酸汤夜晚')[0].click();
          out.track2Title = walk(findByClass(r, 'lt-pm-card')[0]).find(e => e.tagName === 'H3').textContent;
          out.track2Shared = findByClass(r, 'lt-pm-shared')[0].textContent;
          out.track2PickDisabledReveal = findButtons(r, '揭晓方案')[0].disabled;
          // Switch back to track 1: its pick + reveal survived scenario toggle.
          findButtons(r, '薄荷午后')[0].click();
          out.track1StateKept = r.textContent.includes('SCHEME_SECRET_');
          // Back to four legacy letters in-page.
          out.iframeBeforeLegacyClick = iframeCreated;
          findButtons(r, '四封旧信')[0].click();
          out.iframeAfterLegacyClick = iframeCreated;
          await new Promise(res => setTimeout(res, 20));
          out.legacyVisible = !findByClass(r, 'lt-pm-legacy')[0].hidden && findByClass(r, 'lt-pm-legacy')[0].textContent.includes('四封回信');
          out.pmHiddenDuringLegacy = findByClass(r, 'lt-pm-pane')[0].hidden;
          // Return to afternoon: state still intact.
          findButtons(r, '两个人的午后')[0].click();
          out.pmVisibleAgain = !findByClass(r, 'lt-pm-pane')[0].hidden;
          out.historyWrites = historyWrites;
          return out;
        """)
        self.assertEqual(res["title"], "两个人的午后")
        self.assertEqual(res["hasChips"], 3)
        self.assertTrue(res["methodHiddenBefore"])
        self.assertTrue(res["revealDisabledBefore"])
        self.assertTrue(res["trapLiteral"])
        self.assertEqual(res["badgeCount"], 1)
        self.assertEqual(res["badgeLabel"], "预置误记，非模型回复")
        self.assertTrue(res["badgeInsideReply"])
        self.assertEqual(res["presetBodyCount"], 1)
        self.assertEqual(res["oldPresetBoxCount"], 0)
        self.assertTrue(res["presetLabelled"])
        self.assertIn("共享称呼「阿迟」", res["sharedLine"])
        self.assertTrue(res["methodStillHidden"])
        self.assertTrue(res["methodHiddenAfterPick"])
        self.assertTrue(res["revealEnabledAfterPick"])
        self.assertIn("SCHEME_SECRET_", res["revealedText"])
        self.assertIn("SCHEME_SECRET_B_0", res["headH3"])
        self.assertTrue(res["voteDisabledAfterReveal"])
        self.assertIn("SCHEME_SECRET_C_0", res["sampleCHeader"])
        self.assertEqual(res["track2Title"], "匿名对话 A")
        self.assertIn("第1情境公开近况", res["track2Shared"])
        self.assertNotIn("第0情境公开近况", res["track2Shared"])
        self.assertTrue(res["track2PickDisabledReveal"])
        self.assertTrue(res["track1StateKept"])
        # Note: clicking legacy triggers the legacy sandboxed iframe loader (as designed for legacy letters).
        self.assertTrue(res["legacyVisible"])
        self.assertTrue(res["pmHiddenDuringLegacy"])
        self.assertTrue(res["pmVisibleAgain"])
        self.assertEqual(res["historyWrites"], 0)


if __name__ == "__main__":
    unittest.main(verbosity=2)
