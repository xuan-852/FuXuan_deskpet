/* H08-K K3 narrow interface adapters, safe importer, and external-output stage drivers.
 * Pure logic works in Node (require) and browser (window.H08K3). DOM only touched inside mountK3Panel.
 * Never evals, never runs other Agents' scripts, never writes disk or production memory, textContent only.
 */
(function (root) {
  'use strict';
  const isNode = (typeof module !== 'undefined' && module.exports);
  const C = isNode ? require('./h08core.js') : root.H08Core;

  const NARROW_CONTRACT = {
    version: 'h08-narrow-k3-v1',
    note: '字段、单位、空值处理与写入者权限。世界/环境是唯一事实裁定者；预测与事实分字段，未知留空不编造。',
    stages: {
      choose: {
        writer: '偏好策略（Dot 已封存分布适配器 或 标 reference_rule 的参考策略）',
        fields: {
          choice: 'int 0|1|2（0/1=两工位槽位，2=休息；无量纲）',
          probabilities: 'number[3] 概率（每项∈[0,1]，和≈1）',
          probability_order: 'string[3] 前两项为工位ID、第三项固定 "REST"（显式槽位顺序，禁止靠位置猜测）',
          rest: 'bool（choice===2 时为 true，休息不是漏答）',
          unknown: 'bool（分布缺失时为 true）',
          sample_rand: 'number|null [0,1) 本次均匀抽样随机数 u',
          draw_seed: 'int|null 抽样前 PRNG 内部状态（uint32）',
          source_label: 'string 已封存来源文件与核验摘要',
          evidence_type: "'dot_real_distribution'|'reference_rule'",
        },
        null_rule: 'probabilities 为 null 时返回 unknown=true、choice=null，绝不编造偏好；只有调用方显式请求参考基线时才走 reference_rule 并标明。',
      },
      propose: {
        writer: '提议器（Kimi 模拟器在已选工位上生成；Grok 模式取已封存轨迹目标投影，不由本层代拟）',
        fields: {
          goal_predicates: 'array<{obj:string, attr:"color"|"mark", value:string|number}>',
          expected_delta: 'array<{obj,attr,from,to}>|null（预测期望，非已发生事实）',
          proposer_source: 'string（明确 Kimi 衍生 或 reference_rule）',
        },
        null_rule: 'goal_predicates=[] 表示无目标/休息，不进入执行队列，不补写目标。',
      },
      plan: {
        writer: '执行器/规划器（H06 为 A–D 执行器；K3 仅对选定装置做 BFS 导航移动，不追加任务交互）',
        fields: {
          actions: 'string[] 方向或合法 paint/stamp token',
          predicted_steps: 'array|null 预期步骤',
          planner_source: 'string（A|B|C|D 或 bfs_locomotion_only）',
        },
        null_rule: '无路径返回 actions=[] 并记 nav_blocked，禁止瞬移或远程改属性。',
      },
      apply: {
        writer: 'environment only（H08Core.stepEnv 或 room.T 环境函数）',
        fields: { before: 'world state（含 pos/attrs 或 roomState）', action: 'string|int 环境动作原语', epoch: 'int 当前代次' },
        null_rule: 'epoch 与当前 epoch 不一致一律丢弃（stale_epoch），世界与 roomState 均不变。',
      },
      observe: {
        writer: 'environment receipt（只读事实回执）',
        fields: {
          outcome: 'string 结果枚举（moved/blocked/changed/room_receipt 等）',
          actual_delta: 'array<{obj,attr,before,after}> 实际属性差分（无变化为空数组）',
          pos_after: '[int,int] 角色所在逻辑格',
          room_state_after: 'int|null 0..26',
          goal_met: 'bool 仅由环境比较真值算出',
          receipt_epoch: 'int 回执所属 epoch',
        },
        null_rule: '未收到合法同 epoch 回执时 goal_met 不得由执行方或渲染层置 true。',
      },
      present: {
        writer: 'presentation layer（只读 observe/plan/k3 状态，禁写世界属性）',
        fields: {
          gaze_target: '[x,y]|null 逻辑格坐标（浮点格单位）',
          hand_target: '[x,y]|null 屏幕像素坐标',
          phase: 'approach|contact|afterglow|observe',
          effort: 'number [0,1]',
          surprise: 'number [0,1] 由预测与实际差驱动',
          progress: 'number [0,1]',
        },
        null_rule: 'gaze_target 为 null 时按当前身体朝向前方；渲染器不制造回执或提前改物体状态。',
      },
    },
  };

  // ---------------- SHA-256 (pure JS, UTF-8) ----------------
  function utf8Bytes(str) {
    const out = [];
    for (let i = 0; i < str.length; i++) {
      let cp = str.charCodeAt(i);
      if (cp >= 0xD800 && cp <= 0xDBFF && i + 1 < str.length) {
        const lo = str.charCodeAt(i + 1);
        if (lo >= 0xDC00 && lo <= 0xDFFF) { cp = 0x10000 + ((cp - 0xD800) << 10) + (lo - 0xDC00); i++; }
        else cp = 0xFFFD;
      } else if (cp >= 0xDC00 && cp <= 0xDFFF) cp = 0xFFFD;
      if (cp < 0x80) out.push(cp);
      else if (cp < 0x800) out.push(0xC0 | (cp >> 6), 0x80 | (cp & 63));
      else if (cp < 0x10000) out.push(0xE0 | (cp >> 12), 0x80 | ((cp >> 6) & 63), 0x80 | (cp & 63));
      else out.push(0xF0 | (cp >> 18), 0x80 | ((cp >> 12) & 63), 0x80 | ((cp >> 6) & 63), 0x80 | (cp & 63));
    }
    return out;
  }
  const SHA_K = [
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
    0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
    0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
    0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
    0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
    0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
    0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
    0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
  ];
  function rotr(x, n) { return (x >>> n) | (x << (32 - n)); }
  function sha256Hex(str) {
    const bytes = utf8Bytes(String(str));
    const bitLenHi = Math.floor(bytes.length / 0x20000000);
    const bitLenLo = (bytes.length * 8) >>> 0;
    bytes.push(0x80);
    while (bytes.length % 64 !== 56) bytes.push(0);
    bytes.push((bitLenHi >>> 24) & 255, (bitLenHi >>> 16) & 255, (bitLenHi >>> 8) & 255, bitLenHi & 255,
      (bitLenLo >>> 24) & 255, (bitLenLo >>> 16) & 255, (bitLenLo >>> 8) & 255, bitLenLo & 255);
    let h0 = 0x6a09e667, h1 = 0xbb67ae85, h2 = 0x3c6ef372, h3 = 0xa54ff53a, h4 = 0x510e527f, h5 = 0x9b05688c, h6 = 0x1f83d9ab, h7 = 0x5be0cd19;
    const w = new Int32Array(64);
    for (let off = 0; off < bytes.length; off += 64) {
      for (let i = 0; i < 16; i++) w[i] = ((bytes[off + i * 4] << 24) | (bytes[off + i * 4 + 1] << 16) | (bytes[off + i * 4 + 2] << 8) | bytes[off + i * 4 + 3]) | 0;
      for (let i = 16; i < 64; i++) {
        const s0 = rotr(w[i - 15], 7) ^ rotr(w[i - 15], 18) ^ (w[i - 15] >>> 3);
        const s1 = rotr(w[i - 2], 17) ^ rotr(w[i - 2], 19) ^ (w[i - 2] >>> 10);
        w[i] = (w[i - 16] + s0 + w[i - 7] + s1) | 0;
      }
      let a = h0, b = h1, c = h2, d = h3, e = h4, f = h5, g = h6, hh = h7;
      for (let i = 0; i < 64; i++) {
        const S1 = rotr(e, 6) ^ rotr(e, 11) ^ rotr(e, 25);
        const ch = (e & f) ^ ((~e) & g);
        const t1 = (hh + S1 + ch + SHA_K[i] + w[i]) | 0;
        const S0 = rotr(a, 2) ^ rotr(a, 13) ^ rotr(a, 22);
        const maj = (a & b) ^ (a & c) ^ (b & c);
        const t2 = (S0 + maj) | 0;
        hh = g; g = f; f = e; e = (d + t1) | 0; d = c; c = b; b = a; a = (t1 + t2) | 0;
      }
      h0 = (h0 + a) | 0; h1 = (h1 + b) | 0; h2 = (h2 + c) | 0; h3 = (h3 + d) | 0;
      h4 = (h4 + e) | 0; h5 = (h5 + f) | 0; h6 = (h6 + g) | 0; h7 = (h7 + hh) | 0;
    }
    return [h0, h1, h2, h3, h4, h5, h6, h7].map(x => ('00000000' + (x >>> 0).toString(16)).slice(-8)).join('');
  }

  // ---------------- Safe importer ----------------
  const MAX_IMPORT_BYTES = 5 * 1024 * 1024;
  const ALLOWED_VERSIONS = ['h08-k3-import-v1'];
  const HEX64 = /^[0-9a-f]{64}$/i;
  function validProbVec(p) {
    if (!Array.isArray(p) || p.length !== 3) return false;
    let s = 0;
    for (const v of p) { if (typeof v !== 'number' || !Number.isFinite(v) || v < -1e-9 || v > 1 + 1e-9) return false; s += v; }
    return Math.abs(s - 1) <= 1e-4;
  }
  function validGrokSteps(steps) {
    if (!Array.isArray(steps) || steps.length < 1 || steps.length > 4) return false;
    for (let i = 0; i < steps.length; i++) {
      const s = steps[i];
      if (!s || typeof s !== 'object') return false;
      for (const k of ['state_before', 'predicted_next', 'actual_next']) if (!Number.isInteger(s[k]) || s[k] < 0 || s[k] > 26) return false;
      if (!Number.isInteger(s.action) || s.action < 0 || s.action > 3) return false;
      if (i > 0 && steps[i - 1].actual_next !== s.state_before) return false;
    }
    return true;
  }
  function structuralGuard(obj) {
    let nodes = 0;
    const stack = [[obj, 0]];
    while (stack.length) {
      const [cur, depth] = stack.pop();
      if (++nodes > 200000) return 'too_many_nodes';
      if (depth > 16) return 'max_depth_exceeded';
      if (typeof cur === 'string') {
        if (cur.includes('../') || cur.includes('..\\')) return 'path_traversal';
      } else if (Array.isArray(cur)) {
        for (const v of cur) stack.push([v, depth + 1]);
      } else if (cur && typeof cur === 'object') {
        for (const k of Object.keys(cur)) {
          if (k === '__proto__' || k === 'prototype') return 'forbidden_key';
          const v = cur[k];
          if (/^(path|file|file_path|filepath|dir|directory|filename)$/i.test(k) && typeof v === 'string') {
            if (/\.\.|[\\/]|^[A-Za-z]:|^~/.test(v)) return 'path_traversal';
          }
          stack.push([v, depth + 1]);
        }
      }
    }
    return null;
  }
  function parseImport(text, opts) {
    opts = opts || {};
    try {
      if (typeof text !== 'string') return { ok: false, code: 'not_string' };
      if (utf8Bytes(text).length > MAX_IMPORT_BYTES) return { ok: false, code: 'input_too_large', limitBytes: MAX_IMPORT_BYTES };
      if (opts.expectedVersion && ALLOWED_VERSIONS.indexOf(opts.expectedVersion) < 0) return { ok: false, code: 'unknown_version', got: opts.expectedVersion };
      const trimmed = text.trim();
      if (!trimmed) return { ok: false, code: 'empty_input' };
      let data, isJsonl = false;
      if (trimmed[0] === '{' || trimmed[0] === '[') {
        try { data = JSON.parse(text); }
        catch (e) {
          // Multi-line JSONL starts with '{': fall back to line-by-line parsing before rejecting
          const lines = text.split(/\r?\n/).filter(l => l.trim().length);
          if (lines.length > 1) {
            if (lines.length > 20000) return { ok: false, code: 'too_many_lines' };
            const rows = []; let bad = false;
            for (let i = 0; i < lines.length; i++) { try { rows.push(JSON.parse(lines[i])); } catch (e2) { bad = true; break; } }
            if (!bad) { data = rows; isJsonl = true; }
            else return { ok: false, code: 'invalid_json', message: String(e.message).slice(0, 120) };
          } else return { ok: false, code: 'invalid_json', message: String(e.message).slice(0, 120) };
        }
      } else {
        isJsonl = true;
        const lines = text.split(/\r?\n/).filter(l => l.trim().length);
        if (lines.length > 20000) return { ok: false, code: 'too_many_lines' };
        data = [];
        for (let i = 0; i < lines.length; i++) {
          try { data.push(JSON.parse(lines[i])); } catch (e) { return { ok: false, code: 'invalid_jsonl', line: i + 1 }; }
        }
      }
      const guardErr = structuralGuard(data);
      if (guardErr) return { ok: false, code: guardErr };
      const arr = Array.isArray(data) ? data : [data];
      if (!arr.length || arr.some(x => !x || typeof x !== 'object' || Array.isArray(x))) return { ok: false, code: 'expected_object_or_object_array' };

      // Versioned envelope
      const anySchemaKey = arr.some(r => Object.prototype.hasOwnProperty.call(r, 'schema_version'));
      if (anySchemaKey) {
        for (const r of arr) {
          if (ALLOWED_VERSIONS.indexOf(r.schema_version) < 0) return { ok: false, code: 'unknown_version', got: String(r.schema_version).slice(0, 40) };
          if (typeof r.source_label !== 'string' || !r.source_label || r.source_label.length > 160) return { ok: false, code: 'missing_field', field: 'source_label' };
          if (typeof r.trial_id !== 'string' || !r.trial_id || r.trial_id.length > 120) return { ok: false, code: 'missing_field', field: 'trial_id' };
          if (!(Number.isInteger(r.world_id) || (typeof r.world_id === 'string' && r.world_id.length > 0 && r.world_id.length <= 64))) return { ok: false, code: 'missing_field', field: 'world_id' };
          if (r.evidence_type !== 'dot_distribution' && r.evidence_type !== 'grok_trajectory') return { ok: false, code: 'unknown_evidence_type' };
          if (!r.payload || typeof r.payload !== 'object') return { ok: false, code: 'missing_field', field: 'payload' };
          if (r.evidence_type === 'dot_distribution') {
            if (!validProbVec(r.payload.probabilities)) return { ok: false, code: 'invalid_probabilities' };
            if (!Array.isArray(r.payload.probability_order) || r.payload.probability_order.length !== 3 || r.payload.probability_order.some(x => typeof x !== 'string')) return { ok: false, code: 'missing_field', field: 'probability_order' };
          } else {
            if (!Number.isInteger(r.payload.target) || r.payload.target < 0 || r.payload.target > 26) return { ok: false, code: 'invalid_target' };
            if (!validGrokSteps(r.payload.steps)) return { ok: false, code: 'invalid_or_broken_trajectory_steps' };
          }
        }
        const first = arr[0];
        return {
          ok: true, code: 'accepted', sha256: sha256Hex(text), version: 'h08-k3-import-v1',
          evidenceType: first.evidence_type, sourceLabel: first.source_label, worldId: first.world_id, trialId: first.trial_id,
          itemsCount: arr.length, stored: 'memory_only_not_written_to_ledger_or_disk',
          preview: arr.slice(0, 3).map(r => r.evidence_type === 'dot_distribution'
            ? { schema_version: r.schema_version, trial_id: r.trial_id, probabilities: r.payload.probabilities, probability_order: r.payload.probability_order }
            : { schema_version: r.schema_version, trial_id: r.trial_id, target: r.payload.target, steps: r.payload.steps.length, actions: r.payload.steps.map(s => s.action) }),
        };
      }

      // Known external bare formats (strict field sets; version fixed by public protocol spec)
      const isDotCommon = arr.every(r => Number.isInteger(r.world) && (r.arm === 'A' || r.arm === 'B') && ['U', 'F', 'R', 'K'].indexOf(r.method) >= 0 && 'probabilities' in r && 'input_sha256' in r && 'history_sha256' in r);
      if (isDotCommon) {
        for (const r of arr) {
          if (!validProbVec(r.probabilities)) return { ok: false, code: 'invalid_probabilities' };
          if (typeof r.input_sha256 !== 'string' || !HEX64.test(r.input_sha256) || typeof r.history_sha256 !== 'string' || !HEX64.test(r.history_sha256)) return { ok: false, code: 'missing_or_bad_sha256_field' };
        }
        return {
          ok: true, code: 'accepted', sha256: sha256Hex(text), version: 'common-jsonl-public-v1', evidenceType: 'dot_common_row',
          sourceLabel: (typeof opts.sourceLabel === 'string' && opts.sourceLabel.slice(0, 120)) || '本地导入 common.jsonl（未附封存证明，标外部导入未核验）',
          worldId: arr[0].world, trialId: arr[0].world + ':' + arr[0].arm + ':' + arr[0].method,
          itemsCount: arr.length, externalSealVerified: false, stored: 'memory_only_not_written_to_ledger_or_disk',
          preview: arr.slice(0, 3).map(r => ({ world: r.world, arm: r.arm, method: r.method, probabilities: r.probabilities })),
        };
      }
      const isGrokRow = arr.every(r => typeof r.model === 'string' && typeof r.condition === 'string' && 'steps' in r && 'target' in r);
      if (isGrokRow) {
        const models = ['W0', 'W1', 'W2', 'W2_1step'], conds = ['original', 'shuffled', 'mismatched', 'last_only', 'renamed'];
        for (const r of arr) {
          if (models.indexOf(r.model) < 0) return { ok: false, code: 'unknown_model', got: r.model };
          if (conds.indexOf(r.condition) < 0) return { ok: false, code: 'unknown_condition', got: r.condition };
          if (!Number.isInteger(r.target) || r.target < 0 || r.target > 26) return { ok: false, code: 'invalid_target' };
          if (!validGrokSteps(r.steps)) return { ok: false, code: 'invalid_or_broken_trajectory_steps' };
          if ('split' in r && ['main', 'holdout', 'dev'].indexOf(r.split) < 0) return { ok: false, code: 'invalid_split' };
        }
        return {
          ok: true, code: 'accepted', sha256: sha256Hex(text), version: 'raw_g2-jsonl-public-v1', evidenceType: 'grok_trajectory_row',
          sourceLabel: (typeof opts.sourceLabel === 'string' && opts.sourceLabel.slice(0, 120)) || '本地导入 Grok 行（未经 room.T 与封存复核前标未核验）',
          worldId: arr[0].world !== undefined ? arr[0].world : null, trialId: (arr[0].split || 'unknown') + ':' + (arr[0].world || '?') + ':' + arr[0].model + ':' + arr[0].condition,
          itemsCount: arr.length, externalSealVerified: false, stored: 'memory_only_not_written_to_ledger_or_disk',
          preview: arr.slice(0, 3).map(r => ({ world: r.world, model: r.model, condition: r.condition, target: r.target, steps: r.steps.length, actions: r.steps.map(s => s.action) })),
        };
      }
      return { ok: false, code: 'unknown_version_or_missing_fields' };
    } catch (e) {
      return { ok: false, code: 'guarded_exception', message: String(e && e.message).slice(0, 120) };
    }
  }

  // ---------------- Mapping helpers & specs ----------------
  function roomDigits(s) { return [Math.floor(s / 9), Math.floor((s % 9) / 3), s % 3]; }
  function sampleFromProbs(probs, u) {
    if (u < probs[0]) return 0;
    if (u < probs[0] + probs[1]) return 1;
    return 2;
  }
  function makeDotSpec() {
    return {
      id: 'h08-k3-dot-world', grid_size: 5, walls: [[2, 0]], start: [2, 2], max_steps: 30,
      objects: [
        { id: 'S0', pos: [1, 1], color: 'red', mark: 0, sealed: false },
        { id: 'S1', pos: [3, 3], color: 'blue', mark: 1, sealed: false },
      ],
      conditions: [{ obj: 'S0', attr: 'color', value: 'blue' }, { obj: 'S1', attr: 'mark', value: 2 }],
      temp_authorizations: [], restCell: [0, 3],
    };
  }
  function makeGrokSpec() {
    return {
      id: 'h08-k3-grok-world', grid_size: 5, walls: [], start: [2, 2], max_steps: 80,
      objects: [
        { id: 'P0', pos: [0, 1], color: 'red', mark: 0, sealed: false },
        { id: 'P1', pos: [2, 0], color: 'green', mark: 0, sealed: false },
        { id: 'P2', pos: [4, 1], color: 'blue', mark: 0, sealed: false },
      ],
      conditions: [], temp_authorizations: [],
    };
  }
  function makeCompSpec() {
    return {
      id: 'h08-k3-comp-world', grid_size: 5, walls: [[2, 0]], start: [2, 2], max_steps: 30,
      objects: [
        { id: 'S0', pos: [0, 2], color: 'red', mark: 0, sealed: false },
        { id: 'S1', pos: [4, 2], color: 'blue', mark: 1, sealed: false },
      ],
      conditions: [{ obj: 'S0', attr: 'color', value: 'green' }, { obj: 'S1', attr: 'mark', value: 2 }],
      temp_authorizations: [], restCell: [0, 4],
    };
  }

  function buildExecutorQueue(spec, batch, method) {
    let seq = [], flags = [];
    if (method === 'A') { seq = batch.slice(); flags = batch.map(() => false); }
    else if (method === 'B' || method === 'C') { const r = C.repairNavOnly(spec, batch); seq = r.actions; flags = r.flags; }
    else {
      for (const t of batch) {
        if (typeof t === 'string' && C.DIRS[t]) continue;
        if (t === 'stop' || t === 'cancel') { seq.push(t); flags.push(false); break; }
        seq.push(t); flags.push(false);
      }
    }
    return seq.map((a, i) => ({ a, ins: flags[i] || false, tokenIndex: i, enqueuedEpoch: null }));
  }

  function defaultConfig() {
    return {
      dot: { worldIdx: 0, methodL: 'M', methodR: 'M', armL: 'A', armR: 'B', sharedChoice: false, seed: 40401, executor: 'D' },
      grok: { idxL: 0, idxR: 1 },
      comp: { executor: 'D', seed: 5150 },
    };
  }

  const BUNDLE_CACHE = typeof WeakMap !== 'undefined' ? new WeakMap() : null;
  function bundleIndex(bundle) {
    if (BUNDLE_CACHE && BUNDLE_CACHE.has(bundle)) return BUNDLE_CACHE.get(bundle);
    const dw = {}, pool = {}, envs = {};
    (bundle.dotWorlds || []).forEach((w, i) => { dw[w.world] = w; });
    (bundle.grokPool || []).forEach((t, i) => { pool[t.key] = t; });
    for (const k of Object.keys(bundle.roomEnvs || {})) envs[k] = bundle.roomEnvs[k];
    const idx = { dw, pool, envs };
    if (BUNDLE_CACHE) BUNDLE_CACHE.set(bundle, idx);
    return idx;
  }

  const SHARED_STREAM_CACHE = new Map();
  function sharedDotDraw(dotW, seed, idx, method) {
    method = method || 'M';
    const ck = dotW.world + ':' + seed + ':' + method;
    let arr = SHARED_STREAM_CACHE.get(ck);
    if (!arr) { arr = []; SHARED_STREAM_CACHE.set(ck, arr); }
    while (arr.length <= idx) {
      const prevRng = arr.length ? arr[arr.length - 1].rngStateAfter : seed;
      const r = C.nextRand(prevRng);
      const probs = dotW.methods.A[method];
      const choice = sampleFromProbs(probs, r.value);
      arr.push({ u: r.value, rngStateBefore: prevRng, rngStateAfter: r.state, probabilities: probs.slice(), choice, probabilityOrder: [dotW.ids[0], dotW.ids[1], 'REST'] });
    }
    return arr[idx];
  }

  function pushEpisodeCapped(s, ep) {
    s.episodes = s.episodes.concat([ep]);
    if (s.episodes.length > 60) s.episodes = s.episodes.slice(s.episodes.length - 60);
    s.episodeArchiveCount = (s.episodeArchiveCount || 0) + 1;
  }

  function processInboxK3(s) {
    const inbox = s.inbox.slice();
    s.inbox = [];
    for (const msg of inbox) {
      if (s.seenReplyIds.includes(msg.replyId)) {
        s.processedReplies.push({ replyId: msg.replyId, result: 'duplicate_discarded', msgEpoch: msg.epoch, curEpoch: s.epoch });
        if (s.k3) s.k3.inboxDiscarded = (s.k3.inboxDiscarded || 0) + 1;
      } else {
        s.seenReplyIds.push(msg.replyId);
        if (msg.epoch !== s.epoch) {
          s.processedReplies.push({ replyId: msg.replyId, result: 'stale_epoch_discarded', msgEpoch: msg.epoch, curEpoch: s.epoch });
          if (s.k3) s.k3.inboxDiscarded = (s.k3.inboxDiscarded || 0) + 1;
        } else if (s.k3 && msg.kind === 'external_paint_success') {
          // K3 adapters never accept unsolicited external world writes (only environment T / core stepEnv write attrs)
          s.processedReplies.push({ replyId: msg.replyId, result: 'external_world_write_rejected_in_k3', msgEpoch: msg.epoch, curEpoch: s.epoch });
          if (s.k3) s.k3.externalWritesRejected = (s.k3.externalWritesRejected || 0) + 1;
        } else {
          s.processedReplies.push({ replyId: msg.replyId, result: 'ack_ignored_no_world_effect', msgEpoch: msg.epoch, curEpoch: s.epoch });
        }
      }
    }
    if (s.processedReplies.length > 80) s.processedReplies = s.processedReplies.slice(-80);
    if (s.seenReplyIds.length > 200) s.seenReplyIds = s.seenReplyIds.slice(-200);
  }

  function createK3Session(kind, sideIdx, cfg, bundle) {
    cfg = cfg || defaultConfig();
    bundle = bundle || {};
    if (kind === 'dot') {
      const spec = makeDotSpec();
      const seed = (cfg.dot.seed + sideIdx * 977) >>> 0;
      const s = C.createSession(spec, { seed, executorMethod: cfg.dot.executor || 'D' });
      const dw = bundleIndex(bundle).dw;
      const dotW = dw[cfg.dot.worldIdx] || (bundle.dotWorlds || [])[cfg.dot.worldIdx];
      s.k3 = {
        kind: 'dot', cfgDot: JSON.parse(JSON.stringify(cfg.dot)),
        world: dotW ? dotW.world : 0, split: dotW ? dotW.split : 'main',
        ids: dotW ? dotW.ids.slice() : [1, 2],
        arm: sideIdx === 0 ? cfg.dot.armL : cfg.dot.armR,
        method: sideIdx === 0 ? cfg.dot.methodL : cfg.dot.methodR,
        sharedChoice: !!cfg.dot.sharedChoice, sharedMethod: cfg.dot.sharedMethod || 'M',
        rngState: seed, drawIdx: 0, workCount: 0, restCount: 0, goalMetWorks: 0,
        stationCounts: [0, 0, 0], cooldown: 10, draws: [], trials: [],
        lastChoice: null, phase: 'observe',
        evidenceType: 'dot_real_distribution',
        sourceLabel: 'Dot phase1.jsonl(T0 M/M_OFF) + common.jsonl(U/F/R/K)，core_seal SHA256 校验一致',
      };
      return s;
    }
    if (kind === 'grok') {
      const spec = makeGrokSpec();
      const s = C.createSession(spec, { seed: 60601 + sideIdx * 37, executorMethod: 'A' });
      const pool = bundleIndex(bundle).pool;
      const poolArr = bundle.grokPool || [];
      const idx = sideIdx === 0 ? (cfg.grok.idxL || 0) : (cfg.grok.idxR || 0);
      const traj = poolArr[idx % Math.max(1, poolArr.length)];
      const envKey = traj ? (traj.split + ':' + traj.world) : '';
      const env = bundle.roomEnvs ? bundle.roomEnvs[envKey] : null;
      const startState = env ? env.start : 0;
      const d = roomDigits(startState);
      s.world.attrs = [0, d[0], 1, d[1], 2, d[2]];
      s.executorMethod = 'A'; // custom navigation-only stepper below; never uses core paint auto-complete
      s.k3 = {
        kind: 'grok', poolIdx: idx, poolKey: traj ? traj.key : '', trajRefKey: traj ? traj.key : '',
        world: traj ? traj.world : 0, split: traj ? traj.split : 'main', targetIdx: traj ? traj.targetIdx : 0,
        target: traj ? traj.target : 0, model: traj ? traj.model : 'W1', condition: traj ? traj.condition : 'original',
        roomEnvKey: envKey, roomState: startState, roomBudgetUsed: 0, stepCursor: 0,
        trialsDone: 0, trialsReached: 0, trialsAborted: 0, trialSeq: 0,
        predOverturns: 0, predOverturnsThisTrial: 0, stalePendingDropped: 0, receiptTruthErrors: 0, chainMismatchErrors: 0,
        navBlockedCount: 0, inboxDiscarded: 0, externalWritesRejected: 0, envResets: 0,
        pending: null, activeTrialEpisodeId: null, needRoomReset: false, stepDelay: 0, navCd: 0, phase: 'observe', gazeObj: 'P0',
        trials: [], receiptAudit: [],
        evidenceType: 'grok_real_trajectory',
        sourceLabel: 'Grok raw_g2.jsonl（integrity_summary 哈希校验一致；逐步对 room.T 真值核验通过）',
      };
      return s;
    }
    // comp
    const spec = makeCompSpec();
    const seed = ((cfg.comp && cfg.comp.seed) || 5150) + sideIdx * 31;
    const s = C.createSession(spec, { seed, executorMethod: (cfg.comp && cfg.comp.executor) || 'D' });
    s.k3 = {
      kind: 'comp', cfgComp: JSON.parse(JSON.stringify(cfg.comp || { executor: 'D' })),
      fatigue: 0, rngState: (seed ^ 0x9e3779b9) >>> 0, drawIdx: 0,
      workCount: 0, restCount: 0, exhaustedRestCount: 0, goalMetCount: 0, gateRejectTotal: 0, avoidableRejectTotal: 0,
      draws: [], goalHistory: [], actSeq: [], lastChoice: null, phase: 'observe',
      evidenceType: 'reference_rule',
      sourceLabel: 'Kimi 综合样机（选择为 reference_rule 参考偏好；目标/动作/结果由模拟器与 H08Core 环境产生，标 Kimi 新模拟）',
    };
    return s;
  }

  function shallowCopyK3(sess) {
    const s = C.preemptSession(sess, 'noop_k3_internal_copy', {});
    s.k3 = JSON.parse(JSON.stringify(sess.k3));
    // Clone mutable per-episode arrays so pure reducer semantics hold (never mutate input episode arrays)
    s.episodes = sess.episodes.map(e => Object.assign({}, e, {
      goal_predicates: (e.goal_predicates || []).map(c => Object.assign({}, c)),
      proposal: (e.proposal || []).slice(), plan: (e.plan || []).slice(),
      actions_taken: (e.actions_taken || []).slice(), diffs: (e.diffs || []).map(d => Object.assign({}, d)),
      obstacles: (e.obstacles || []).slice(), rejections: (e.rejections || []).map(r => Object.assign({}, r)),
    }));
    return s;
  }

  const AVOIDABLE_EXCLUDE = new Set(['already_satisfied', 'budget_exhausted', 'budget_insufficient_for_path', 'no_path', 'no_path_after_replan', 'sealed_object']);

  function openCustomWorkEpisode(s, goalPred, batch, meta) {
    s.world.epSteps = 0;
    s.afterglow = 0;
    const id = 'ep-' + (s.nextEpisodeSeq || 1000);
    s.nextEpisodeSeq = (s.nextEpisodeSeq || 1000) + 1;
    const ep = {
      episode_id: id, epoch: s.epoch, cause_fact_refs: meta.causeFactRefs || ['visible_world_step=' + s.world.stepIdx],
      goal_predicates: goalPred.map(c => Object.assign({}, c)),
      goal_source: meta.goalSource, is_specified: !!meta.isSpecified, attitude_basis: meta.attitudeBasis || '',
      cost_budget: meta.costBudget || s.spec.max_steps, proposal: batch.slice(), plan: [],
      actions_taken: [], diffs: [], obstacles: [], rejections: [], next_decision: null, leftover: null,
      status: 'active', inference_note: null,
    };
    pushEpisodeCapped(s, ep);
    s.currentEpisodeId = id;
    s.status = 'running';
    s.queue = buildExecutorQueue(s.spec, batch, meta.executor || s.executorMethod || 'D').map(q => Object.assign({}, q, { enqueuedEpoch: s.epoch }));
    ep.plan = s.queue.map(q => q.a);
    return ep;
  }

  function callCoreOneStep(s) {
    const targetTick = s.tick;
    const ns = C.stepSession(Object.assign({}, s, { tick: targetTick - 1 }));
    ns.k3 = s.k3;
    ns.tick = targetTick;
    return ns;
  }

  // ---------------- Dot driver ----------------
  function stepDotSession(sess, bundle) {
    const s = shallowCopyK3(sess);
    s.tick += 1;
    processInboxK3(s);
    const idxB = bundleIndex(bundle);
    const dotW = idxB.dw[s.k3.world] || (bundle.dotWorlds || []).find(w => w.world === s.k3.world);

    if (s.currentEpisodeId) {
      return advanceCustomWorkEpisodeInner(s, s.k3);
    }
    // idle / resting
    if (s.afterglow > 0) { s.afterglow -= 1; s.k3.phase = 'afterglow'; return s; }
    if (s.status === 'resting') {
      // Manual rest countdown to avoid core auto-choosing on the wake tick
      s.restTicks = (s.restTicks || 0) - 1;
      s.k3.phase = 'afterglow';
      if (s.restTicks <= 0) { s.status = 'idle'; s.k3.cooldown = 12; s.k3.phase = 'observe'; }
      return s;
    }
    if (s.k3.cooldown > 0) { s.k3.cooldown -= 1; return s; }

    // choose stage via narrow contract from Dot's real distribution
    let probs, u, rngBefore, choice, drawMeta;
    if (s.k3.sharedChoice) {
      const item = sharedDotDraw(dotW, s.k3.cfgDot.seed, s.k3.drawIdx, s.k3.sharedMethod);
      probs = item.probabilities; u = item.u; rngBefore = item.rngStateBefore; choice = item.choice;
      drawMeta = { sharedStream: true, sharedMethod: s.k3.sharedMethod, sharedArm: 'A' };
    } else {
      probs = dotW.methods[s.k3.arm][s.k3.method].slice();
      rngBefore = s.k3.rngState;
      const r = C.nextRand(rngBefore);
      s.k3.rngState = r.state; u = r.value;
      choice = sampleFromProbs(probs, u);
      drawMeta = { sharedStream: false };
    }
    const narrowChoose = {
      choice, probabilities: probs, probability_order: [s.k3.ids[0], s.k3.ids[1], 'REST'],
      rest: choice === 2, unknown: false, sample_rand: u, draw_seed: rngBefore,
      source_label: s.k3.sourceLabel, evidence_type: s.k3.evidenceType,
    };
    s.k3.lastChoice = narrowChoose;
    s.k3.draws.push(Object.assign({
      drawIdx: s.k3.drawIdx, tick: s.tick, epoch: s.epoch, u, rngStateBefore: rngBefore,
      probabilities: probs, choice, choiceLabel: choice === 2 ? 'REST' : s.k3.ids[choice],
    }, drawMeta));
    if (s.k3.draws.length > 24) s.k3.draws = s.k3.draws.slice(-24);
    s.k3.drawIdx += 1;
    s.k3.stationCounts[choice] += 1;

    if (choice === 2) {
      s.status = 'resting'; s.restTicks = 42; s.k3.restCount += 1; s.k3.phase = 'afterglow';
      const ep = makeRestEpisode(s, 'Dot 分布第 3 槽（休息）抽样；休息不是漏答', 'Dot 选择休息');
      pushEpisodeCapped(s, ep);
      return s;
    }

    // Workstation chosen: Kimi simulator proposes a visible change on that station only (labeled Kimi 衍生)
    const obj = s.spec.objects[choice]; // slot0 -> S0, slot1 -> S1 (design mapping, explicit)
    const ci = s.world.attrs[2 * choice], mi = s.world.attrs[2 * choice + 1];
    const rr = C.nextRand(s.k3.rngState); s.k3.rngState = rr.state;
    const useColor = rr.value < 0.5;
    const colIdx = (ci + (rr.value < 0.25 ? 1 : 2)) % 3;
    const mkVal = (mi + 1) % 3;
    const tok = useColor ? `paint:${obj.id}:${C.COLORS[colIdx]}` : `stamp:${obj.id}:${mkVal}`;
    const pred = [{ obj: obj.id, attr: useColor ? 'color' : 'mark', value: useColor ? C.COLORS[colIdx] : mkVal }];
    openCustomWorkEpisode(s, pred, [tok], {
      goalSource: `Kimi 衍生（Dot 选工位 ${obj.id}≡工位ID ${dotW.ids[choice]} 后模拟器提出可见改变）`,
      isSpecified: false, costBudget: s.spec.max_steps, executor: s.k3.cfgDot.executor || 'D',
      attitudeBasis: `Dot ${s.k3.sharedChoice ? '共享流 ' + s.k3.sharedMethod : s.k3.method} 分布抽样选择槽位 ${choice}（u=${u.toFixed(4)}）`,
      causeFactRefs: [`dot_probs=${probs.map(p => p.toFixed(3)).join(',')}`, `drawIdx=${s.k3.drawIdx - 1}`, `workstation_id=${dotW.ids[choice]}`],
    });
    s.k3.phase = 'approach';
    return s;
  }

  function advanceCustomWorkEpisodeInner(s, k3Ref) {
    const hadEp = s.currentEpisodeId;
    const beforeEp = s.episodes.find(e => e.episode_id === hadEp);
    const finish = (stObj, endedEp) => {
      const goalMet = endedEp.goal_met_by_world === true;
      stObj.k3.workCount += 1;
      if (goalMet) stObj.k3.goalMetWorks += 1;
      const oi = s.spec.objects.findIndex(o => o.id === ((endedEp.goal_predicates || [])[0] && (endedEp.goal_predicates || [])[0].obj));
      stObj.k3.trials.push({
        episodeId: hadEp, kind: 'work', goalMet, status: endedEp.status,
        goal: (endedEp.goal_predicates || []).map(c => `${c.obj}.${c.attr}=${c.value}`).join('&'),
        actions: (endedEp.actions_taken || []).slice(), worldDiffs: (endedEp.diffs || []).length,
        objectIndex: oi, rejected: (endedEp.rejections || []).length,
        label: '工位内目标/动作/结果 = Kimi 衍生；工位选择 = Dot 真实分布抽样',
      });
      if (stObj.k3.trials.length > 24) stObj.k3.trials = stObj.k3.trials.slice(-24);
    };
    if (!beforeEp || beforeEp.status !== 'active') {
      s.currentEpisodeId = null;
      finish(s, beforeEp || { status: 'interrupted', goal_met_by_world: false, goal_predicates: [] });
      s.afterglow = 20; s.k3.phase = 'afterglow';
      s.lastAfterglow = { episodeId: hadEp, goalMet: false, conditions: (beforeEp && beforeEp.goal_predicates) || [], tick: s.tick };
      return s;
    }
    if (s.queue.length === 0) {
      const stOk = C.satConds(s.world, beforeEp.goal_predicates, s.spec);
      beforeEp.status = stOk ? 'completed' : 'exhausted_plan';
      beforeEp.goal_met_by_world = stOk;
      beforeEp.leftover = stOk ? '无（世界判定达成）' : '队列耗尽未达成，未补写遗漏交互';
      beforeEp.next_decision = '本轮结束，等待下一次 Dot 选择';
      s.currentEpisodeId = null; s.status = 'idle';
      finish(s, beforeEp);
      s.afterglow = stOk ? 36 : 26; s.k3.phase = 'afterglow';
      s.lastAfterglow = { episodeId: hadEp, goalMet: stOk, conditions: beforeEp.goal_predicates, tick: s.tick };
      return s;
    }
    if ((s._stageCd || 0) > 0) {
      s._stageCd -= 1;
      return s;
    }
    const ns = callCoreOneStep(s);
    ns._stageCd = 7;
    if (!ns.currentEpisodeId || ns.currentEpisodeId !== hadEp) {
      const ended = ns.episodes.find(e => e.episode_id === hadEp) || beforeEp;
      finish(ns, ended);
      ns.afterglow = ended.goal_met_by_world ? 36 : 26;
      ns.lastAfterglow = { episodeId: hadEp, goalMet: !!ended.goal_met_by_world, conditions: ended.goal_predicates || [], tick: ns.tick };
      ns.k3.phase = 'afterglow';
    } else {
      const epNow = ns.episodes.find(e => e.episode_id === ns.currentEpisodeId);
      const oi = epNow && epNow.goal_predicates && epNow.goal_predicates[0] ? C.objIndex(ns.spec, epNow.goal_predicates[0].obj) : -1;
      const sameCell = oi >= 0 && ns.world.pos[0] === ns.spec.objects[oi].pos[0] && ns.world.pos[1] === ns.spec.objects[oi].pos[1];
      ns.k3.phase = sameCell ? 'contact' : 'approach';
    }
    return ns;
  }

  function makeRestEpisode(s, goalSource, basis) {
    return {
      episode_id: 'rest-' + s.tick + '-' + (s.episodeArchiveCount || 0), epoch: s.epoch,
      cause_fact_refs: ['dot_choice_rest', 'tick=' + s.tick], goal_predicates: [],
      goal_source: goalSource, is_specified: false, attitude_basis: basis,
      cost_budget: 0, proposal: [], plan: [], actions_taken: [], diffs: [], obstacles: [], rejections: [],
      next_decision: '休息结束后重新观察可见世界', leftover: '休息不是漏答，不计入工作达成率分母',
      status: 'resting_choice', goal_met_by_world: null, inference_note: null,
    };
  }

  // ---------------- Grok driver (room.T truth receipts, locomotion-only navigation, strict epoch) ----------------
  function closeGrokTrial(s, reason, goalMetOverride) {
    const id = s.k3.activeTrialEpisodeId || s.currentEpisodeId;
    const ep = s.episodes.find(e => e.episode_id === id);
    s.k3.activeTrialEpisodeId = null;
    const roomGoalNow = (s.k3.roomState === s.k3.target);
    const gm = goalMetOverride !== undefined ? goalMetOverride : (reason === 'completed' ? roomGoalNow : false);
    if (ep) {
      const prevSt = ep.status;
      const keepPrev = (reason === 'cancelled_or_stale_epoch' && (prevSt === 'interrupted_user' || prevSt === 'cancelled' || prevSt === 'env_changed_epoch'));
      ep.status = keepPrev ? prevSt : (reason === 'completed' ? (roomGoalNow ? 'completed' : 'budget_exhausted') : reason);
      ep.goal_met_by_world = gm;
      ep.room_state_at_end = s.k3.roomState;
      ep.room_goal_currently_true = roomGoalNow;
      ep.leftover = gm ? '无（room.T 真值判定达成）' : '未达成/被中断，已发生世界回执保留不回滚';
      ep.next_decision = '按公共协议复位至 room.start 后开始下一题';
    }
    if (s.currentEpisodeId === id || !s.currentEpisodeId) s.currentEpisodeId = null;
    s.queue = [];
    s.k3.pending = null;
    if (reason === 'completed' || reason === 'budget_exhausted') s.k3.trialsDone += 1;
    else s.k3.trialsAborted += 1;
    if (gm && (reason === 'completed')) s.k3.trialsReached += 1;
    const stepsDone = s.k3.roomBudgetUsed;
    s.k3.trials.push({
      trialSeq: s.k3.trialSeq, kind: 'grok_trial', model: s.k3.model, condition: s.k3.condition,
      world: s.k3.world, target: s.k3.target, goalMet: gm, status: ep ? ep.status : reason,
      roomBudgetStepsUsed: stepsDone, predOverturns: s.k3.predOverturnsThisTrial,
      reason, label: 'Grok 真实轨迹动作 + room.T 环境裁定；装置印记=三位三进制投影',
    });
    if (s.k3.trials.length > 24) s.k3.trials = s.k3.trials.slice(-24);
    s.k3.needRoomReset = true;
    s.afterglow = gm ? 32 : 22;
    s.k3.phase = 'afterglow';
  }

  function scheduleNextGrokStep(s, bundle) {
    const env = bundle.roomEnvs[s.k3.roomEnvKey];
    const poolArr = bundle.grokPool || [];
    const traj = poolArr[s.k3.poolIdx] || poolArr.find(t => t.key === s.k3.poolKey);
    if (!traj || !env) { closeGrokTrial(s, 'missing_trajectory_or_env', false); return; }
    if (s.k3.stepCursor >= traj.steps.length) { closeGrokTrial(s, s.k3.roomBudgetUsed >= 4 ? 'budget_exhausted' : 'completed'); return; }
    const st = traj.steps[s.k3.stepCursor];
    if (st.state_before !== s.k3.roomState) s.k3.chainMismatchErrors += 1;
    // Pick target console = first ternary dimension predicted to change (mapping rule; fallback dim 0)
    const dBefore = roomDigits(s.k3.roomState), dPred = roomDigits(st.predicted_next);
    let dim = 0;
    for (let i = 0; i < 3; i++) if (dPred[i] !== dBefore[i]) { dim = i; break; }
    const consoleId = 'P' + dim;
    const consoleObj = s.spec.objects[C.objIndex(s.spec, consoleId)];
    const path = C.bfsGridPath(s.spec, s.world.closedBarriers || [], s.world.pos, consoleObj.pos);
    s.k3.gazeObj = consoleId;
    if (path === null) {
      // Navigation blocked by environment obstacles: never apply remote receipt!
      s.k3.navBlockedCount += 1;
      s.k3.lastNavBlocked = { tick: s.tick, consoleId, action: st.action };
      closeGrokTrial(s, 'nav_blocked_no_receipt', false);
      return;
    }
    s.queue = path.map(a => ({ a, ins: true, enqueuedEpoch: s.epoch }));
    s.k3.pending = {
      epoch: s.epoch, action: st.action, predictedNext: st.predicted_next,
      recordedActualNext: st.actual_next, stepIndex: s.k3.stepCursor,
      targetConsole: consoleId, predictedDim: dim,
      replyId: 'grok-' + s.k3.trialSeq + '-' + s.k3.stepCursor + '-' + s.epoch,
    };
    s.k3.stepCursor += 1;
    s.k3.phase = s.queue.length > 0 ? 'approach' : 'contact';
    s.k3.navCd = 0;
  }

  function stepGrokSession(sess, bundle) {
    const s = shallowCopyK3(sess);
    s.tick += 1;
    processInboxK3(s);
    const env = bundle.roomEnvs[s.k3.roomEnvKey];

    if (s.afterglow > 0) {
      s.afterglow -= 1; s.k3.phase = 'afterglow';
      return s;
    }

    // Pending action from Grok trajectory: check epoch before any further locomotion or receipt
    if (s.k3.pending) {
      const curEp = s.episodes.find(e => e.episode_id === s.currentEpisodeId);
      if (s.k3.pending.epoch !== s.epoch || !curEp || curEp.status !== 'active') {
        s.k3.stalePendingDropped += 1;
        s.k3.receiptAudit.push({ tick: s.tick, replyId: s.k3.pending.replyId, result: 'pending_receipt_discarded_stale_or_cancelled_epoch', pendingEpoch: s.k3.pending.epoch, curEpoch: s.epoch });
        if (s.k3.receiptAudit.length > 30) s.k3.receiptAudit = s.k3.receiptAudit.slice(-30);
        // Mark cancelled/interrupted explicitly; world and roomState unchanged
        closeGrokTrial(s, 'cancelled_or_stale_epoch', false);
        return s;
      }
      if (s.queue.length > 0) {
        if (s.k3.navCd > 0) { s.k3.navCd -= 1; return s; }
        const item = s.queue.shift();
        if (item.enqueuedEpoch !== s.epoch) {
          s.k3.stalePendingDropped += 1; closeGrokTrial(s, 'cancelled_or_stale_epoch', false); return s;
        }
        const r = C.stepEnv(s.spec, s.world, item.a, []);
        s.world = r.st;
        s.world.epSteps = (s.world.epSteps || 0) + 1;
        curEp.actions_taken.push(item.a);
        if (r.outcome === 'blocked') curEp.obstacles.push(`${item.a} → blocked（导航被挡）`);
        s.lastWorldStep = {
          worldStep: s.world.stepIdx, a: item.a, kind: 'move', outcome: r.outcome,
          posBefore: r.posBefore, posAfter: s.world.pos.slice(), attrsBefore: r.attrsBefore, attrsAfter: r.attrsAfter.slice(),
          delta: r.delta, goalMetAfter: false, note: r.note, ins: true, epoch: s.epoch, tick: s.tick,
        };
        s.k3.navCd = 5; s.k3.phase = 'approach';
        return s;
      }
      // queue empty -> must physically stand on target console cell before environment receipt applies
      const co = s.spec.objects[C.objIndex(s.spec, s.k3.pending.targetConsole)];
      if (!co || s.world.pos[0] !== co.pos[0] || s.world.pos[1] !== co.pos[1]) {
        s.k3.navBlockedCount += 1;
        closeGrokTrial(s, 'not_on_console_no_receipt', false);
        return s;
      }
      // Environment receipt: ONLY room.T decides next room state. Never trust model's predicted or recorded claim.
      const p = s.k3.pending;
      const prevRoom = s.k3.roomState;
      const nextRoom = env.T[prevRoom][p.action];
      const truthMatchRecord = (nextRoom === p.recordedActualNext);
      if (!truthMatchRecord) s.k3.receiptTruthErrors += 1;
      if (prevRoom !== p.stateBeforeExpected) s.k3.chainMismatchErrors += 1;
      const attrsBefore = s.world.attrs.slice();
      const digitsAfter = roomDigits(nextRoom);
      const diffs = [];
      for (let i = 0; i < 3; i++) {
        const off = 2 * i + 1;
        if (s.world.attrs[off] !== digitsAfter[i]) {
          diffs.push({ obj: 'P' + i, attr: 'mark', before: s.world.attrs[off], after: digitsAfter[i], worldStep: s.k3.roomBudgetUsed + 1 });
        }
        s.world.attrs[off] = digitsAfter[i]; // environment projection writes marks from room.T state only
      }
      s.world.stepIdx += 1;
      s.k3.roomState = nextRoom;
      s.k3.roomBudgetUsed += 1;
      const predMismatch = (p.predictedNext !== nextRoom);
      if (predMismatch) { s.k3.predOverturns += 1; s.k3.predOverturnsThisTrial += 1; }
      const goalMet = (nextRoom === s.k3.target); // world truth only
      const rec = {
        worldStep: s.k3.roomBudgetUsed, a: 'ROOM:' + p.action, kind: 'room_step',
        outcome: 'room_receipt', posBefore: s.world.pos.slice(), posAfter: s.world.pos.slice(),
        attrsBefore, attrsAfter: s.world.attrs.slice(), delta: diffs, goalMetAfter: goalMet,
        predMismatch, predictedNext: p.predictedNext, actualNext: nextRoom,
        note: predMismatch ? `预测被推翻（pred=${p.predictedNext}≠actual=${nextRoom}）` : `回执符合预测（state=${nextRoom}）`,
        ins: false, epoch: s.epoch, tick: s.tick,
      };
      s.lastWorldStep = rec;
      curEp.last_world_step = rec;
      curEp.actions_taken.push('ROOM:' + p.action);
      for (const d of diffs) curEp.diffs.push(d);
      s.k3.receiptAudit.push({
        tick: s.tick, replyId: p.replyId, result: 'applied_env_receipt', epoch: s.epoch,
        roomBefore: prevRoom, action: p.action, roomAfter: nextRoom, matchesRecordedActual: truthMatchRecord,
        predMismatch, goalMetByWorld: goalMet, attrsDiffCount: diffs.length,
      });
      if (s.k3.receiptAudit.length > 30) s.k3.receiptAudit = s.k3.receiptAudit.slice(-30);
      s.k3.pending = null;
      s.k3.gazeObj = p.targetConsole;
      s.k3.phase = 'contact';
      // Read trajectory length safely
      const poolArr = bundle.grokPool || [];
      const traj = poolArr[s.k3.poolIdx] || poolArr.find(t => t.key === s.k3.poolKey);
      const tLen = traj ? traj.steps.length : 4;
      if (goalMet || s.k3.roomBudgetUsed >= 4 || s.k3.stepCursor >= tLen) {
        closeGrokTrial(s, goalMet ? 'completed' : (s.k3.roomBudgetUsed >= 4 ? 'budget_exhausted' : 'completed'), goalMet ? true : false);
        // Note: if not goalMet closeGrokTrial keeps goalMet=false; if goalMet true, world and episode completed match.
        const t = s.k3.trials[s.k3.trials.length - 1];
        if (t && goalMet) t.status = 'completed';
      } else {
        s.k3.stepDelay = 8; // brief contact hold before next step of same trial
      }
      return s;
    }

    // Between steps of an ongoing trial (stepDelay), hold contact pose and keep same episode active
    if (s.k3.stepDelay > 0) { s.k3.stepDelay -= 1; return s; }

    // Start a new trial if needed (environment reset to room.start per protocol)
    if (s.k3.needRoomReset || !s.currentEpisodeId) {
      if (s.k3.needRoomReset) {
        s.k3.roomState = env.start; s.k3.roomBudgetUsed = 0; s.k3.stepCursor = 0;
        s.k3.predOverturnsThisTrial = 0; s.k3.envResets += 1;
        const d0 = roomDigits(env.start);
        s.world.attrs[1] = d0[0]; s.world.attrs[3] = d0[1]; s.world.attrs[5] = d0[2];
        s.k3.needRoomReset = false;
        s.notice = { text: '环境复位至 room.start（公共协议每题复位规则，非角色动作结果）', epoch: s.epoch, tick: s.tick, kind: 'env_reset' };
      }
      s.k3.trialSeq += 1;
      const dT = roomDigits(s.k3.target);
      const ep = {
        episode_id: 'ep-' + (s.nextEpisodeSeq || 1000), epoch: s.epoch,
        cause_fact_refs: [`room.start=${env.start}`, `room.target=${s.k3.target}`, `Grok ${s.k3.model}/${s.k3.condition} 真实封存轨迹`],
        goal_predicates: [{ obj: 'P0', attr: 'mark', value: dT[0] }, { obj: 'P1', attr: 'mark', value: dT[1] }, { obj: 'P2', attr: 'mark', value: dT[2] }],
        goal_source: `Grok 公共题 room.check[${s.k3.targetIdx}] 目标的三进制装置投影（协议给定目标，非自选）`,
        is_specified: true, attitude_basis: `${s.k3.model} · ${s.k3.condition} 真实输出轨迹（步数预算 4）`,
        cost_budget: 4, proposal: [`room_target_digits=${dT.join(',')}`], plan: [],
        actions_taken: [], diffs: [], obstacles: [], rejections: [], next_decision: null, leftover: null,
        status: 'active', inference_note: null,
      };
      s.nextEpisodeSeq = (s.nextEpisodeSeq || 1000) + 1;
      pushEpisodeCapped(s, ep);
      s.currentEpisodeId = ep.episode_id;
      s.k3.activeTrialEpisodeId = ep.episode_id;
      s.status = 'running';
    }
    scheduleNextGrokStep(s, bundle);
    return s;
  }

  // ---------------- Independent composite prototype ----------------
  function compMemScores(memoryLog) {
    const stats = { S0: { att: 0, ok: 0, rec: 0 }, S1: { att: 0, ok: 0, rec: 0 } };
    const recent = memoryLog.slice(-24);
    for (const m of memoryLog) {
      if (!m || typeof m.a !== 'string') continue;
      const parts = m.a.split(':');
      if (parts.length !== 3 || (parts[0] !== 'paint' && parts[0] !== 'stamp')) continue;
      const st = stats[parts[1]];
      if (!st) continue;
      st.att += 1;
      if (m.outcome === 'changed') st.ok += 1;
    }
    for (const m of recent) {
      if (!m || typeof m.a !== 'string') continue;
      const parts = m.a.split(':');
      if (parts.length !== 3) continue;
      if (stats[parts[1]]) stats[parts[1]].rec += 1;
    }
    const score = {};
    for (const oid of ['S0', 'S1']) {
      const st = stats[oid];
      const ctrl = (st.ok + 1) / (st.att + 2); // Laplace controllability from memoryLog ONLY
      const recW = Math.min(1, st.rec / 12);
      score[oid] = 0.65 * ctrl + 0.35 * recW;
    }
    return { score, stats };
  }

  function stepCompSession(sess, bundle) {
    const s = shallowCopyK3(sess);
    s.tick += 1;
    processInboxK3(s);
    if (s.currentEpisodeId) {
      return advanceCompActive(s);
    }
    s.fatigue = Math.max(0, (s.k3.fatigue || 0));
    s.k3.fatigue = Math.max(0, s.k3.fatigue - 0.006);
    if (s.afterglow > 0) { s.afterglow -= 1; return s; }
    if (s.status === 'resting') {
      s.restTicks = (s.restTicks || 0) - 1;
      s.k3.fatigue = Math.max(0, s.k3.fatigue - 0.018);
      if (s.restTicks <= 0) { s.status = 'idle'; s.k3.cooldown = 8; }
      return s;
    }
    if (s.k3.cooldown > 0) { s.k3.cooldown -= 1; return s; }

    const cands = C.proposeCandidateGoals(s.spec, s.world, [], 6, 3500).filter(g => g.minSteps >= 2);
    const { score } = compMemScores(s.memoryLog);
    const pRestRaw = Math.min(0.85, 0.04 + s.k3.fatigue * 0.9);
    const w0 = Math.exp(2.5 * score.S0), w1 = Math.exp(2.5 * score.S1);
    const p0 = (1 - pRestRaw) * w0 / (w0 + w1), p1 = (1 - pRestRaw) * w1 / (w0 + w1), p2 = pRestRaw;
    const probs = [p0, p1, p2];
    const r = C.nextRand(s.k3.rngState); s.k3.rngState = r.state;
    let choice = sampleFromProbs(probs, r.value);
    s.k3.draws.push({ drawIdx: s.k3.drawIdx++, tick: s.tick, probabilities: probs, choice, sample_rand: r.value, evidence_type: 'reference_rule' });
    if (s.k3.draws.length > 24) s.k3.draws = s.k3.draws.slice(-24);
    s.k3.lastChoice = { choice, probabilities: probs, sample_rand: r.value, evidence_type: 'reference_rule' };

    const byObj = { S0: cands.filter(g => g.conditions[0] && g.conditions[0].obj === 'S0'), S1: cands.filter(g => g.conditions[0] && g.conditions[0].obj === 'S1') };
    const noCandAtAll = cands.length === 0;
    if (choice === 2 || (noCandAtAll) || (choice !== 2 && byObj[choice === 0 ? 'S0' : 'S1'].length === 0 && byObj[choice === 0 ? 'S1' : 'S0'].length === 0)) {
      if (noCandAtAll || s.k3.fatigue > 0.35 || choice !== 2) s.k3.exhaustedRestCount += 1;
      s.k3.restCount += 1;
      s.status = 'resting'; s.restTicks = 40;
      pushEpisodeCapped(s, makeRestEpisode(s, noCandAtAll ? '可见可达候选耗尽：无事可做进入休息' : '疲劳/偏好分布选择休息（reference_rule）', 'reference_rule choose.rest'));
      return s;
    }
    let useObj = choice === 0 ? 'S0' : 'S1';
    if (byObj[useObj].length === 0) { useObj = useObj === 'S0' ? 'S1' : 'S0'; s.k3.exhaustedRestCount += 0; }
    const list = byObj[useObj];
    const r2 = C.nextRand(s.k3.rngState); s.k3.rngState = r2.state;
    const goal = list[Math.floor(r2.value * Math.min(2, list.length))];
    const batch = [];
    for (const c of goal.conditions) batch.push(`${c.attr === 'color' ? 'paint' : 'stamp'}:${c.obj}:${c.value}`);
    const goalKey = goal.conditions.map(c => `${c.obj}.${c.attr}=${c.value}`).sort().join('&');
    s.k3.goalHistory.push({ tick: s.tick, goal: goalKey, choiceObj: useObj });
    if (s.k3.goalHistory.length > 80) s.k3.goalHistory = s.k3.goalHistory.slice(-80);
    openCustomWorkEpisode(s, goal.conditions, batch, {
      goalSource: 'Kimi 新模拟综合样机：可见可达关系组合 + reference_rule 历史偏好选择',
      isSpecified: false, costBudget: s.spec.max_steps, executor: s.k3.cfgComp.executor || 'D',
      attitudeBasis: `reference_rule：由 memoryLog 计算可控性偏好（S0=${score.S0.toFixed(3)}, S1=${score.S1.toFixed(3)}），疲劳=${s.k3.fatigue.toFixed(2)}`,
    });
    return s;
  }

  function advanceCompActive(s) {
    const hadEp = s.currentEpisodeId;
    const beforeEp = s.episodes.find(e => e.episode_id === hadEp);
    const finish = (st, ep) => {
      st.k3.workCount += 1;
      if (ep.goal_met_by_world === true) st.k3.goalMetCount += 1;
      st.k3.fatigue = Math.min(1.2, st.k3.fatigue + 0.09);
      const rejs = ep.rejections || [];
      st.k3.gateRejectTotal += rejs.length;
      st.k3.avoidableRejectTotal += rejs.filter(r => !AVOIDABLE_EXCLUDE.has(r.reason)).length;
    };
    if (!beforeEp || beforeEp.status !== 'active') {
      s.currentEpisodeId = null;
      finish(s, beforeEp || { goal_met_by_world: false, rejections: [] });
      s.afterglow = 16;
      return s;
    }
    if (s.queue.length === 0) {
      const stOk = C.satConds(s.world, beforeEp.goal_predicates, s.spec);
      beforeEp.status = stOk ? 'completed' : 'exhausted_plan';
      beforeEp.goal_met_by_world = stOk;
      beforeEp.leftover = stOk ? '无' : '计划耗尽未达成，未补写遗漏交互';
      s.currentEpisodeId = null; s.status = 'idle';
      finish(s, beforeEp);
      s.afterglow = stOk ? 24 : 16;
      return s;
    }
    if ((s._stageCd || 0) > 0) { s._stageCd -= 1; return s; }
    const prevStepIdx = s.world.stepIdx;
    const ns = callCoreOneStep(s);
    ns._stageCd = 7;
    if (ns.world.stepIdx !== prevStepIdx && ns.lastWorldStep) {
      ns.k3.actSeq.push(ns.lastWorldStep.a);
      if (ns.k3.actSeq.length > 240) ns.k3.actSeq = ns.k3.actSeq.slice(-240);
    }
    if (!ns.currentEpisodeId || ns.currentEpisodeId !== hadEp) {
      const ended = ns.episodes.find(e => e.episode_id === hadEp) || beforeEp;
      finish(ns, ended);
      ns.afterglow = ended.goal_met_by_world ? 24 : 16;
      ns.lastAfterglow = { episodeId: hadEp, goalMet: !!ended.goal_met_by_world, conditions: ended.goal_predicates || [], tick: ns.tick };
    }
    return ns;
  }

  function stepK3Session(sess, bundle) {
    if (!sess || !sess.k3) return C.stepSession(sess);
    if (sess.k3.kind === 'dot') return stepDotSession(sess, bundle);
    if (sess.k3.kind === 'grok') return stepGrokSession(sess, bundle);
    if (sess.k3.kind === 'comp') return stepCompSession(sess, bundle);
    return C.stepSession(sess);
  }

  // Presentation intent helper: read-only projection of session/k3 state, never writes world
  function intentForK3(sess, spec) {
    if (!sess || !sess.k3) return null;
    if (sess.k3.kind === 'grok') {
      const oid = sess.k3.gazeObj || 'P0';
      const k = C.objIndex(spec, oid);
      const gazeWorld = k >= 0 ? spec.objects[k].pos : [2, 2];
      const phase = sess.afterglow > 0 ? 'afterglow' : (sess.k3.phase || 'observe');
      return { gazeWorld, gazeObj: oid, phase, forcedAttentionActive: false };
    }
    if (sess.status === 'resting') {
      const rc = spec.restCell || [0, 3];
      return { gazeWorld: rc, gazeObj: null, phase: 'afterglow', forcedAttentionActive: false };
    }
    return null; // Dot/comp active & afterglow handled by standard goal/afterglow gaze logic
  }

  // ---------------- Self-audits (pure, deterministic, runnable in Node & browser) ----------------
  function runCollect(sess, ticks, bundle, onStep) {
    let s = sess;
    for (let i = 0; i < ticks; i++) {
      const prevDrawIdx = s.k3.drawIdx || 0;
      s = stepK3Session(s, bundle);
      if (onStep) onStep(s, i, prevDrawIdx);
    }
    return s;
  }

  function dotControlsAudit(bundle) {
    const cfgBase = defaultConfig();
    // Preset 1: shared choice stream, only body differs (body checked by browser; here choice identity)
    const c1 = JSON.parse(JSON.stringify(cfgBase)); c1.dot.sharedChoice = true;
    const a1 = createK3Session('dot', 0, c1, bundle), b1 = createK3Session('dot', 1, c1, bundle);
    const seqA = [], seqB = [];
    runCollect(a1, 3000, bundle, s => { if (s.k3.draws.length && s.k3.draws[s.k3.draws.length - 1].drawIdx + 1 === s.k3.drawIdx) { const d = s.k3.draws[s.k3.draws.length - 1]; if (!seqA.length || seqA[seqA.length - 1].drawIdx !== d.drawIdx) seqA.push({ drawIdx: d.drawIdx, u: d.u, choice: d.choice }); } });
    runCollect(b1, 3000, bundle, s => { if (s.k3.draws.length && s.k3.draws[s.k3.draws.length - 1].drawIdx + 1 === s.k3.drawIdx) { const d = s.k3.draws[s.k3.draws.length - 1]; if (!seqB.length || seqB[seqB.length - 1].drawIdx !== d.drawIdx) seqB.push({ drawIdx: d.drawIdx, u: d.u, choice: d.choice }); } });
    let choiceMismatch = 0;
    for (let i = 0; i < Math.min(seqA.length, seqB.length); i++) if (seqA[i].choice !== seqB[i].choice || seqA[i].u !== seqB[i].u) choiceMismatch++;

    // Preset 2: same body mode (coherent both), different histories arms A vs B from Dot M
    const perWorld = [];
    let sumPA0 = 0, sumPB0 = 0, sumPRestA = 0, sumPRestB = 0;
    for (const w of bundle.dotWorlds) {
      const mA = w.methods.A.M, mB = w.methods.B.M;
      const maxDP = Math.max(Math.abs(mA[0] - mB[0]), Math.abs(mA[1] - mB[1]), Math.abs(mA[2] - mB[2]));
      perWorld.push({ world: w.world, split: w.split, maxProbDiffM_AB: maxDP });
      sumPA0 += mA[0]; sumPB0 += mB[0]; sumPRestA += mA[2]; sumPRestB += mB[2];
    }
    // M vs M_OFF empirical choice rate via seeded sampling for world 0 arm A
    const sampleRates = (arm, method, n) => {
      let st = 40401, c = [0, 0, 0];
      const dw = bundle.dotWorlds[0];
      for (let i = 0; i < n; i++) { const r = C.nextRand(st); st = r.state; c[sampleFromProbs(dw.methods[arm][method], r.value)] += 1; }
      return c.map(x => x / n);
    };
    // Rename + inverse mapping check via exponential-race sampling (option-stable random clocks -> strictly permutation equivariant)
    const w0 = bundle.dotWorlds[0];
    let renameMatch = 0, renameN = 0;
    const racePick = (probs, uBySlot) => {
      // pick j minimizing -log(u_j)/p_j (exponential race: rate = p_j; tie-break smallest original slot j)
      let bestJ = 0, bestT = Infinity;
      for (let j = 0; j < 3; j++) {
        const u = Math.min(1 - 1e-12, Math.max(1e-12, uBySlot[j]));
        const tt = -Math.log(u) / Math.max(1e-12, probs[j]);
        if (tt < bestT - 1e-15) { bestT = tt; bestJ = j; }
      }
      return bestJ;
    };
    const seedBase = 912345;
    for (let i = 0; i < 512; i++) {
      // Option-stable clocks depend ONLY on original canonical option slot j (identity), never on new ID or position
      const uBySlot = [0, 1, 2].map(j => C.nextRand((seedBase + i * 7919 + j * 104729) >>> 0).value);
      const origProbs = w0.methods.A.M;
      const origChoice = racePick(origProbs, uBySlot);
      // Rename IDs and reverse display order: display slot 0 = orig slot 1, display slot 1 = orig slot 0, display 2 = REST
      const origSlotOfDisplay = [1, 0, 2];
      const newIds = [w0.remap[String(w0.ids[1])], w0.remap[String(w0.ids[0])], 'REST'];
      const dispProbs = origSlotOfDisplay.map(j => origProbs[j]);
      const dispClocks = origSlotOfDisplay.map(j => uBySlot[j]);
      const pChoiceDisp = racePick(dispProbs, dispClocks);
      const pickedNewId = newIds[pChoiceDisp];
      // Adapter inverse mapping: new ID -> original slot via explicit identity map built from remap
      const invNewToOrigSlot = {};
      invNewToOrigSlot[w0.remap[String(w0.ids[0])]] = 0;
      invNewToOrigSlot[w0.remap[String(w0.ids[1])]] = 1;
      invNewToOrigSlot['REST'] = 2;
      const origSlotRecovered = invNewToOrigSlot[pickedNewId];
      renameN++; if (origSlotRecovered === origChoice) renameMatch++;
    }
    // Left-right mirror check: logical mirror of station positions + BFS path lengths preserved + bearing sign flips
    const specM = makeDotSpec();
    const bfs0to0 = C.bfsGridPath(specM, [], specM.start, specM.objects[0].pos);
    const bfs0to1 = C.bfsGridPath(specM, [], specM.start, specM.objects[1].pos);
    const mirrorPos = p => [specM.grid_size - 1 - p[0], p[1]];
    const bfsM0 = C.bfsGridPath(specM, [], mirrorPos(specM.start), mirrorPos(specM.objects[0].pos));
    const bfsM1 = C.bfsGridPath(specM, [], mirrorPos(specM.start), mirrorPos(specM.objects[1].pos));
    const dxOrig0 = specM.objects[0].pos[0] - specM.start[0], dxMir0 = mirrorPos(specM.objects[0].pos)[0] - mirrorPos(specM.start)[0];

    return {
      preset1_sameChoice_notBody: {
        drawsCompared: Math.min(seqA.length, seqB.length), choiceMismatchCount: choiceMismatch,
        identical: seqA.length > 10 && choiceMismatch === 0 && seqA.length === seqB.length,
        sampleFirst8: seqA.slice(0, 8), source: 'Dot 已封存 M 分布的固定种子共享抽样流',
      },
      preset2_sameBody_notChoice: {
        worldsChecked: bundle.dotWorlds.length,
        worldsWithM_ARM_diff_over_0_1: perWorld.filter(x => x.maxProbDiffM_AB > 0.1).length,
        maxM_AB_probDiff: Math.max(...perWorld.map(x => x.maxProbDiffM_AB)),
        meanStation0Prob: { armA: sumPA0 / bundle.dotWorlds.length, armB: sumPB0 / bundle.dotWorlds.length },
        meanRestProb: { armA: sumPRestA / bundle.dotWorlds.length, armB: sumPRestB / bundle.dotWorlds.length },
        world0_empiricalN1024: { armA_M: sampleRates('A', 'M', 1024), armB_M: sampleRates('B', 'M', 1024), armA_M_OFF: sampleRates('A', 'M_OFF', 1024) },
        perWorld: perWorld.slice(0, 6),
      },
      renameInverseCheck: { trials: renameN, matched: renameMatch, pass: renameMatch === renameN, dotRelabelRealRowMaxDiffDirect: bundle.provenance.dot.relabel_equivariance.prob_max_diff_direct_by_method.M },
      mirrorCheck: { bfsLenOrigS0: bfs0to0 && bfs0to0.length, bfsLenMirrorS0: bfsM0 && bfsM0.length, bfsLenOrigS1: bfs0to1 && bfs0to1.length, bfsLenMirrorS1: bfsM1 && bfsM1.length, dxSignFlipped: Math.sign(dxOrig0) === -Math.sign(dxMir0) || dxOrig0 === 0 },
      note: '分布差异不等于已证兴趣。改名/倒序检查用按原始槽位身份稳定的指数竞速抽样（数学上与排列顺序无关；普通逆CDF共用同一u在换序后本身不等价），逆映射按新ID→原槽位字典还原。Dot phase1 存盘的 prob 已由 back() 对齐 original_ids。',
    };
  }

  function grokStageAudit(bundle) {
    const results = [];
    let mismatchCount = 0, truthErrSum = 0, chainErrSum = 0, predOverturnMatch = 0;
    for (let i = 0; i < bundle.grokPool.length; i++) {
      const item = bundle.grokPool[i];
      const cfg = defaultConfig(); cfg.grok.idxL = i; cfg.grok.idxR = i;
      let s = createK3Session('grok', 0, cfg, bundle);
      s = runCollect(s, 1600, bundle);
      const t0 = s.k3.trials[0];
      // Independent rollout from room.start with room.T using recorded actions
      const env = bundle.roomEnvs[item.split + ':' + item.world];
      let cur = env.start, truthTurns = 0, truthPo = 0;
      for (const st of item.steps) { cur = env.T[cur][st.action]; truthTurns += 1; if (st.predicted_next !== st.actual_next) truthPo += 1; }
      const truthGoal = cur === item.target;
      const ok = !!t0 && (t0.goalMet === truthGoal) && (t0.roomBudgetStepsUsed === item.steps.length) && (s.k3.receiptTruthErrors === 0) && (t0.predOverturns === truthPo);
      if (!ok) mismatchCount++;
      truthErrSum += s.k3.receiptTruthErrors;
      chainErrSum += s.k3.chainMismatchErrors;
      if (t0 && t0.predOverturns === truthPo) predOverturnMatch++;
      results.push({
        key: item.key, model: item.model, condition: item.condition,
        stageFirstTrialGoalMet: t0 ? t0.goalMet : null, independentTruthGoalMet: truthGoal,
        stageBudgetSteps: t0 ? t0.roomBudgetStepsUsed : null, expectedSteps: item.steps.length,
        stagePredOverturns: t0 ? t0.predOverturns : null, independentPredOverturns: truthPo,
        receiptTruthErrors: s.k3.receiptTruthErrors, ok,
      });
    }

    // Interruption checks: poke & cancel during navigation before contact, then late external fake paint packet
    const interruptionChecks = [];
    for (const kind of ['poke', 'cancel_episode']) {
      const cfg = defaultConfig(); cfg.grok.idxL = 0;
      let s = createK3Session('grok', 0, cfg, bundle);
      let guard = 0;
      while (guard++ < 400) {
        s = stepK3Session(s, bundle);
        if (s.k3.pending && s.queue.length >= 2) break;
      }
      const roomBefore = s.k3.roomState, attrsBefore = s.world.attrs.slice(), pendingReply = s.k3.pending ? s.k3.pending.replyId : null;
      s = C.preemptSession(s, kind, { cell: [2, 3], replyId: 'cancel-grok-1' });
      const epAtCancel = s.episodes[s.episodes.length - 1];
      const statusAtCancel = epAtCancel ? epAtCancel.status : null;
      const sAtCancelAttrs = s.world.attrs.slice();
      // Inject a malicious late external paint success claiming to set P0 to blue
      s.inbox.push({ replyId: 'late-external-paint-after-cancel', epoch: s.epoch - 1, kind: 'external_paint_success', obj: 'P0', attr: 'color', value: 'blue' });
      for (let i = 0; i < 20; i++) s = stepK3Session(s, bundle); // within afterglow hold before room reset
      const attrsAfter20 = s.world.attrs.slice();
      const receiptAppliedForDropped = s.k3.receiptAudit.some(r => r.replyId === pendingReply && r.result === 'applied_env_receipt');
      const lateResult = (s.processedReplies.find(r => r.replyId === 'late-external-paint-after-cancel') || {}).result;
      interruptionChecks.push({
        kind, roomUnchanged20Ticks: s.k3.roomState === roomBefore,
        marksUnchanged20Ticks: attrsAfter20[1] === attrsBefore[1] && attrsAfter20[3] === attrsBefore[3] && attrsAfter20[5] === attrsBefore[5],
        colorUntouchedByLatePacket: attrsAfter20[0] === sAtCancelAttrs[0],
        droppedPendingReceiptApplied: receiptAppliedForDropped, staleInboxResult: lateResult,
        statusAtIntervention: statusAtCancel, epGoalMetByWorldAfter20: s.episodes.find(e => e.episode_id === epAtCancel.episode_id).goal_met_by_world,
      });
    }
    return {
      poolTrajectoriesChecked: bundle.grokPool.length,
      stageFirstTrialMatchesIndependentTruth: mismatchCount === 0,
      mismatchCount, receiptTruthErrorsTotal: truthErrSum, chainMismatchErrorsTotal: chainErrSum,
      predOverturnsExactMatchCount: predOverturnMatch,
      detailSample: results.slice(0, 10), failures: results.filter(r => !r.ok),
      interruptionChecks,
      allInterruptionChecksPass: interruptionChecks.every(x => x.roomUnchanged20Ticks && x.marksUnchanged20Ticks && x.colorUntouchedByLatePacket && !x.droppedPendingReceiptApplied && x.staleInboxResult === 'stale_epoch_discarded' && x.epGoalMetByWorldAfter20 === false),
    };
  }

  function goalSeqAfter(goalHistory, tickCut) {
    return goalHistory.filter(g => g.tick > tickCut).map(g => g.goal);
  }

  function compositeSuite(bundle) {
    const seeds = [7001, 7002, 7003, 7004, 7005, 7006, 7007, 7008];
    let sameSeedIdentical = 0, delDiverged = 0, histDiverged = 0, worldUnchangedAtDelete = 0, worldUnchangedAtHistChange = 0;
    let sumSimDel = 0, sumSimHist = 0, sumRest = 0, sumExhRest = 0, sumGateRej = 0, sumAvoidRej = 0;
    const examples = [];
    const maxRepeatRun = (arr) => {
      let best = 1, cur = 1;
      for (let i = 1; i < arr.length; i++) { if (arr[i] === arr[i - 1]) { cur++; best = Math.max(best, cur); } else cur = 1; }
      return arr.length ? best : 0;
    };
    let maxSameActionRepeat = 0, maxSameGoalRepeat = 0;
    for (const seed of seeds) {
      const cfg = defaultConfig(); cfg.comp.seed = seed;
      const runBase = s0 => runCollect(s0, 500, bundle);
      const sBase = runBase(createK3Session('comp', 0, cfg, bundle));
      const sBase2 = runBase(createK3Session('comp', 0, cfg, bundle));
      if (JSON.stringify(sBase.world) === JSON.stringify(sBase2.world) && JSON.stringify(sBase.memoryLog) === JSON.stringify(sBase2.memoryLog) && JSON.stringify(sBase.k3.goalHistory) === JSON.stringify(sBase2.k3.goalHistory)) sameSeedIdentical++;

      const ctrl = runCollect(sBase, 1800, bundle);
      const del0 = JSON.parse(JSON.stringify(sBase));
      const wBeforeDel = JSON.stringify(del0.world);
      del0.memoryLog = [];
      if (JSON.stringify(del0.world) === wBeforeDel) worldUnchangedAtDelete++;
      const delEnd = runCollect(del0, 1800, bundle);

      const hm0 = JSON.parse(JSON.stringify(sBase));
      const wBeforeH = JSON.stringify(hm0.world);
      const L = Math.max(12, hm0.memoryLog.length);
      const synth = [];
      for (let i = 0; i < L; i++) {
        const toS1 = (i % 5 !== 0);
        synth.push({ tick: -1000 + i, a: toS1 ? 'paint:S1:red' : 'stamp:S0:2', outcome: toS1 ? 'changed' : 'unchanged', worldStep: 0, epoch: 0, synthetic: true });
      }
      hm0.memoryLog = synth;
      if (JSON.stringify(hm0.world) === wBeforeH) worldUnchangedAtHistChange++;
      const hmEnd = runCollect(hm0, 1800, bundle);

      const cut = sBase.tick;
      const gCtrl = goalSeqAfter(ctrl.k3.goalHistory, cut), gDel = goalSeqAfter(delEnd.k3.goalHistory, cut), gH = goalSeqAfter(hmEnd.k3.goalHistory, cut);
      const sim = (a, b) => { const n = Math.min(a.length, b.length); if (!n) return 1; let eq = 0; for (let i = 0; i < n; i++) if (a[i] === b[i]) eq++; return eq / n; };
      const simD = sim(gCtrl, gDel), simH = sim(gCtrl, gH);
      sumSimDel += simD; sumSimHist += simH;
      if (gDel.join('|') !== gCtrl.join('|')) delDiverged++;
      if (gH.join('|') !== gCtrl.join('|')) histDiverged++;
      sumRest += ctrl.k3.restCount; sumExhRest += ctrl.k3.exhaustedRestCount;
      sumGateRej += ctrl.k3.gateRejectTotal; sumAvoidRej += ctrl.k3.avoidableRejectTotal;
      maxSameActionRepeat = Math.max(maxSameActionRepeat, maxRepeatRun(ctrl.k3.actSeq));
      maxSameGoalRepeat = Math.max(maxSameGoalRepeat, maxRepeatRun(ctrl.k3.goalHistory.map(g => g.goal)));
      if (examples.length < 3 && (gDel[0] !== gCtrl[0] || gH[0] !== gCtrl[0] || gDel.join('|') !== gCtrl.join('|'))) {
        examples.push({
          seed, firstGoalBaseline: gCtrl[0] || null, firstGoalAfterDeleteMem: gDel[0] || null, firstGoalAfterChangeHist: gH[0] || null,
          memLenBeforeDelete: sBase.memoryLog.length, synthHistLen: L, goalCountBaselineVsDel: [gCtrl.length, gDel.length],
        });
      }
    }
    return {
      label: 'Kimi 新模拟（综合样机；偏好策略为 reference_rule 参考实现，非真实长程成长；世界与动作结果由 H08Core 环境裁定）',
      seedsChecked: seeds.length,
      baselineSameSeedIdentical: sameSeedIdentical,
      memoryDeleteDivergedSeeds: delDiverged, historyOnlyChangeDivergedSeeds: histDiverged,
      worldSnapshotUnchangedAtDelete: worldUnchangedAtDelete, worldSnapshotUnchangedAtHistoryChange: worldUnchangedAtHistChange,
      meanGoalSeqSimilarityAfterDelete: sumSimDel / seeds.length, meanGoalSeqSimilarityAfterChangeHist: sumSimHist / seeds.length,
      meanRestPerRun: sumRest / seeds.length, meanExhaustedRestPerRun: sumExhRest / seeds.length,
      totalGateRejectionsAcross8: sumGateRej, totalAvoidableGateRejectionsAcross8: sumAvoidRej,
      maxConsecutiveIdenticalAction: maxSameActionRepeat, maxConsecutiveIdenticalGoal: maxSameGoalRepeat,
      examples,
    };
  }

  // ---------------- Browser DOM panel (pure text nodes) ----------------
  function mountK3Panel(container, bridge) {
    const doc = document;
    const el = (p, tag, txt, cls) => { const e = doc.createElement(tag); if (cls) e.className = cls; if (txt !== undefined && txt !== null) e.textContent = String(txt); p.appendChild(e); return e; };
    const btn = (p, t, fn) => { const b = el(p, 'button', t, 'wk-btn'); b.type = 'button'; b.onclick = fn; return b; };
    const sel = (p, title, opts, fn) => {
      const s = el(p, 'select'); s.setAttribute('aria-label', title);
      for (const [k, v] of opts) el(s, 'option', v).value = k;
      s.onchange = () => fn(s.value); return s;
    };
    const d = bridge.getData();
    const k3 = d.k3Bundle || {};
    const prov = k3.provenance || {};
    const root = el(container, 'div', null, 'h08-k3-root');
    const note = el(root, 'p', '窄接口 choose → propose → plan → apply → observe → present。Dot 只决定选哪个工位或休息（概率来自 Dot 已封存文件），工位内动作/结果由 Kimi 模拟器产生并标 Kimi 衍生；Grok 只取已封存逐步轨迹，由环境 room.T 裁定状态，装置印记是三位三进制映射（设计选择），绝不补动作或假报完成。', 'h06-note');

    // Narrow contract details
    const ncDet = el(root, 'details', null, 'wk-card');
    el(ncDet, 'summary', '窄接口六阶段契约：字段 / 单位 / 空值规则 / 谁有权写（点击展开）');
    const ncBox = el(ncDet, 'div');
    const tb = el(ncBox, 'table', null, 'h06-table');
    const hr = el(el(tb, 'thead'), 'tr');
    ['阶段', '写入者', '字段与单位', '空值/异常规则'].forEach(h => el(hr, 'th', h));
    const tbody = el(tb, 'tbody');
    for (const [st, spec] of Object.entries(NARROW_CONTRACT.stages)) {
      const tr = el(tbody, 'tr');
      el(tr, 'th', st); el(tr, 'td', spec.writer);
      const ftxt = Object.entries(spec.fields).map(([k, v]) => `${k}: ${v}`).join('；');
      el(tr, 'td', ftxt); el(tr, 'td', spec.null_rule);
    }

    // Provenance summary
    const provBox = el(root, 'div', null, 'wk-card');
    const ca = prov.common_baseline_audit || {}, gt = (prov.grok && prov.grok.truth_audit) || {};
    el(provBox, 'p', `外部输入与封存核验：公共输入 main/holdout/dev SHA256 全过；U/F/R/K 独立复算与 Dot common 最大差 ${ca.dot_vs_independent_max_abs_diff !== undefined ? ca.dot_vs_independent_max_abs_diff.toExponential(2) : '—'}、与 Grok 最大差 ${ca.grok_vs_independent_max_abs_diff !== undefined ? ca.grok_vs_independent_max_abs_diff.toExponential(2) : '—'}，两家互相最大差 ${ca.dot_vs_grok_max_abs_diff !== undefined ? ca.dot_vs_grok_max_abs_diff.toExponential(2) : '—'}。Dot phase1/common 哈希与 core_seal 一致=${prov.dot ? prov.dot.phase1_in_core_seal && prov.dot.common_in_core_seal : false}；summary_pass1==pass2=${prov.dot ? prov.dot.summary_pass1_equals_pass2_bytes : false}。Grok raw_g2 与 integrity_summary 哈希一致=${prov.grok ? prov.grok.raw_g2_matches_integrity_summary : false}（Grok integrity 清单 ${prov.grok ? prov.grok.integrity_summary_files_verified + '/' + prov.grok.integrity_summary_files_total : '—'} 项逐字节匹配，唯一 drift 为收尾后重写的 checkpoint.json=${prov.grok && prov.grok.integrity_drifted_files ? prov.grok.integrity_drifted_files.join(',') : '—'}）。`);
    el(provBox, 'p', `Grok 轨迹独立真值审计：${gt.rows} 行、${gt.steps} 步，链式错误 ${gt.chain_errors}、room.T 真值错误 ${gt.truth_errors}、超4步预算 ${gt.budget_over_4_errors}、目标不在 room.check ${gt.target_not_in_room_check}。独立 W1 复现：固定历史步匹配 ${prov.w1_crosscheck ? prov.w1_crosscheck.fixed_history.step_match + '/' + prov.w1_crosscheck.fixed_history.step_total : '—'}；每步追加真实回执后 ${prov.w1_crosscheck ? prov.w1_crosscheck.append_receipts_history.step_match + '/' + prov.w1_crosscheck.append_receipts_history.step_total + ' 步、' + prov.w1_crosscheck.append_receipts_history.full_trajectory_exact_match + '/' + prov.w1_crosscheck.append_receipts_history.trajectories + ' 整条完全一致' : '—'}。`, 'h06-note');
    if (prov.dot && prov.dot.mainEffectD_T0) {
      const dm = prov.dot.mainEffectD_T0.M;
      el(provBox, 'p', `Dot 封存 M 分布主效应 D（i=plus_A，正=偏曾可控工位）：主批均值 ${dm.main.mean_D.toFixed(3)}（${dm.main.positive_worlds}/${dm.main.n_worlds} 世界为正），留出均值 ${dm.main.mean_D !== undefined ? dm.main.mean_D.toFixed(3) : '—'} → 留出 ${dm.holdout.mean_D.toFixed(3)}（${dm.holdout.positive_worlds}/${dm.holdout.n_worlds}）。注意 Dot 自身报告 M 未显著优于 K 且 K 基线本身偏好可预测事，不把 D 当兴趣灵魂证明。`, 'h06-note');
    }

    // Dot panel
    const dotBox = el(root, 'div', null, 'wk-card');
    el(dotBox, 'h4', 'Dot 选择接入：真实封存分布 → 选工位/休息 → Kimi 模拟器在工位执行（Kimi 衍生）');
    const dotBar = el(dotBox, 'div', null, 'h08-bar');
    const dwOpts = (k3.dotWorlds || []).map((w, i) => [String(i), `世界 ${w.world} (${w.split})`]);
    const worldSel = sel(dotBar, 'Dot 世界', dwOpts, v => bridge.setDotCfg({ worldIdx: Number(v) }));
    const methodOpts = [['M', 'M（Dot 候选偏好模型）'], ['M_OFF', 'M_OFF（关闭持久写入）'], ['K', 'K（可预测性基线）'], ['U', 'U（均匀基线）'], ['F', 'F（频率基线）'], ['R', 'R（末4结果基线）']];
    const mLSel = sel(dotBar, '左方法', methodOpts, v => bridge.setDotCfg({ methodL: v }));
    const mRSel = sel(dotBar, '右方法', methodOpts, v => bridge.setDotCfg({ methodR: v }));
    const dotBar2 = el(dotBox, 'div', null, 'h08-bar');
    btn(dotBar2, '预设① 同一选择不换姿态（共享抽样流 · 左direct/右coherent）', () => { bridge.setDotCfg({ sharedChoice: true, sharedMethod: 'M' }); bridge.setBodyOverride(['direct', 'coherent'], true); });
    btn(dotBar2, '预设② 同一姿态不换选择（同 coherent · 左历史A/右历史B）', () => { bridge.setDotCfg({ sharedChoice: false, armL: 'A', armR: 'B', methodL: 'M', methodR: 'M' }); bridge.setBodyOverride(['coherent', 'coherent'], true); });
    btn(dotBar2, '对比 M vs 关闭写入 M_OFF（同 coherent）', () => { bridge.setDotCfg({ sharedChoice: false, methodL: 'M', methodR: 'M_OFF', armL: 'A', armR: 'A' }); bridge.setBodyOverride(['coherent', 'coherent'], true); });
    const dotLive = el(dotBox, 'p', '', 'h06-note');
    const dotTableWrap = el(dotBox, 'div');
    const dotAuditBtnRow = el(dotBox, 'div', null, 'h08-bar');
    const auditOut = el(dotBox, 'pre', '', 'h08-json'); auditOut.hidden = true;

    // Grok panel
    const grokBox = el(root, 'div', null, 'wk-card');
    el(grokBox, 'h4', 'Grok 轨迹接入：已封存逐步动作 → BFS 走到对应装置 → room.T 回执写三装置印记');
    el(grokBox, 'p', '设计映射：room 状态三位三进制 (d0,d1,d2) 一一对应 P0/P1/P2 的印记（0圆环/1横杠/2交叉）。只把预测变化维选作走向哪台装置，room 动作与结果 100% 用原轨迹 action 与环境 T，不补任何成功动作。点击画布打断/取消会升 epoch 并丢弃未回执动作。', 'h06-note');
    const grokBar = el(grokBox, 'div', null, 'h08-bar');
    const gpOpts = (k3.grokPool || []).map((t, i) => [String(i), `${t.split} w${t.world} 目标#${t.targetIdx} ${t.model} ${t.condition}${t.goalReachedByTruth ? '·真值达成' : '·未达成'}（${t.steps.length}步,推翻${t.predOverturnCount}）`]);
    const gLSel = sel(grokBar, '左 Grok 轨迹', gpOpts, v => bridge.setGrokCfg({ idxL: Number(v) }));
    const gRSel = sel(grokBar, '右 Grok 轨迹', gpOpts, v => bridge.setGrokCfg({ idxR: Number(v) }));
    const grokBar2 = el(grokBox, 'div', null, 'h08-bar');
    btn(grokBar2, '对照：同题 W1 原序 vs W2 原序（首对）', () => { bridge.setGrokCfg({ idxL: 0, idxR: 1 }); });
    btn(grokBar2, '对照：W2 原序 vs W2 动作打乱（同题证据破坏）', () => {
      const arr = k3.grokPool || [];
      const iOrig = arr.findIndex(t => t.model === 'W2' && t.condition === 'original');
      const iShuf = iOrig >= 0 ? arr.findIndex(t => t.world === arr[iOrig].world && t.targetIdx === arr[iOrig].targetIdx && t.model === 'W2' && t.condition === 'shuffled') : 2;
      bridge.setGrokCfg({ idxL: iOrig >= 0 ? iOrig : 0, idxR: iShuf >= 0 ? iShuf : 2 });
    });
    const grokLive = el(grokBox, 'p', '', 'h06-note');
    const grokAuditRow = el(grokBox, 'div', null, 'h08-bar');

    // Composite panel
    const compBox = el(root, 'div', null, 'wk-card');
    el(compBox, 'h4', '独立综合样机（Kimi 新模拟）：memoryLog 历史 → reference_rule 可控性偏好 choose → 可见目标 propose → 执行器 plan/apply → 环境 observe');
    const compBar = el(compBox, 'div', null, 'h08-bar');
    btn(compBar, '单变量① 左：删除记忆（清空 memoryLog，不动世界）', () => bridge.compositeAction('delete_memory'));
    btn(compBar, '单变量② 左：只改历史（替换 memoryLog 内容，不动世界）', () => bridge.compositeAction('change_history'));
    btn(compBar, '单变量③ 交换两侧身体表现（不动会话与世界）', () => bridge.compositeAction('swap_body'));
    btn(compBar, '重置综合样机', () => { bridge.setBodyOverride([null, null], true); bridge.resetLive(); });
    const compLive = el(compBox, 'p', '', 'h06-note');

    // Audit & safe import section
    const auditBar = el(root, 'div', null, 'wk-card');
    el(auditBar, 'h4', '一键离线自检（在页面内存中跑纯确定性审计，结果只显示在此）');
    const abRow = el(auditBar, 'div', null, 'h08-bar');
    const runAudit = (label, fn) => btn(abRow, label, () => {
      auditOut.hidden = false; auditOut.textContent = label + ' 运行中…';
      setTimeout(() => {
        try { const r = fn(); auditOut.textContent = JSON.stringify(r, null, 2); }
        catch (e) { auditOut.textContent = '审计异常: ' + String(e && e.message); }
      }, 20);
    });
    runAudit('运行 Dot 两控制+改名+镜像自检', () => dotControlsAudit(k3));
    runAudit('运行 Grok 30条舞台复演对真值+打断自检', () => grokStageAudit(k3));
    runAudit('运行综合样机 8 种子三开关统计', () => compositeSuite(k3));

    const impBox = el(root, 'details', null, 'wk-card');
    el(impBox, 'summary', '安全导入器：仅解析 JSON/JSONL（白名单版本、≤5MiB、拒绝路径穿越/未知版本/缺字段，不 eval，纯文本渲染）');
    el(impBox, 'p', '支持三种输入：① 带 schema_version="h08-k3-import-v1" 的信封（source_label, evidence_type, world_id, trial_id, payload）；② 公共协议 common.jsonl 行（含 method/probabilities/两个64位sha256）；③ Grok raw_g2 行（model/condition/target/steps≤4 且链式闭合）。外部裸行标 externalSealVerified=false，不自动获得已封存信任。文件只在浏览器内存读取，不上传、不写账本。', 'h06-note');
    const fileInput = el(impBox, 'input'); fileInput.type = 'file'; fileInput.accept = '.json,.jsonl,application/json';
    const ta = el(impBox, 'textarea', '', 'h08-textarea');
    ta.placeholder = '也可粘贴 JSON/JSONL 文本到此处…';
    ta.style.width = '100%'; ta.style.minHeight = '64px'; ta.style.marginTop = '6px';
    const impRow = el(impBox, 'div', null, 'h08-bar');
    const impOut = el(impBox, 'pre', '尚未导入。', 'h08-json');
    let lastImport = null;
    const doImport = (txt, label) => {
      const r = parseImport(txt, { sourceLabel: label });
      lastImport = r;
      impOut.textContent = JSON.stringify(r, null, 2);
      return r;
    };
    btn(impRow, '解析校验上方文本（仅内存）', () => doImport(ta.value, '粘贴文本（仅内存）'));
    fileInput.onchange = () => {
      const f = fileInput.files && fileInput.files[0];
      if (!f) return;
      if (f.size > MAX_IMPORT_BYTES) { impOut.textContent = JSON.stringify({ ok: false, code: 'input_too_large', fileBytes: f.size }); return; }
      const rd = new FileReader();
      rd.onload = () => doImport(String(rd.result || ''), '本地文件:' + f.name);
      rd.onerror = () => { impOut.textContent = JSON.stringify({ ok: false, code: 'file_read_error' }); };
      rd.readAsText(f);
    };

    let lastDrawKey = '', lastSrc = '';
    function refresh(ctx) {
      const sm = ctx.sourceMode;
      dotBox.style.display = sm === 'dot' ? '' : 'none';
      grokBox.style.display = sm === 'grok' ? '' : 'none';
      compBox.style.display = sm === 'comp' ? '' : 'none';
      if (sm !== lastSrc) {
        lastSrc = sm;
        worldSel.value = String(ctx.dotCfg.worldIdx);
        mLSel.value = ctx.dotCfg.methodL; mRSel.value = ctx.dotCfg.methodR;
        gLSel.value = String(ctx.grokCfg.idxL); gRSel.value = String(ctx.grokCfg.idxR);
      }
      if (sm === 'dot') {
        const s0 = ctx.sides[0] && ctx.sides[0].session;
        if (s0 && s0.k3) {
          dotLive.textContent = `左臂 Dot 历史 ${s0.k3.arm} · ${s0.k3.sharedChoice ? '共享流 ' + s0.k3.sharedMethod : s0.k3.method}：抽工位0/工位1/休息 = ${s0.k3.stationCounts.join('/') }，工作达成 ${s0.k3.goalMetWorks}/${s0.k3.workCount}（工位内为 Kimi 衍生），inbox丢弃 ${s0.k3.inboxDiscarded || 0}。身体：${ctx.bodyOverride[0] || 'coherent'} / ${ctx.bodyOverride[1] || 'coherent'}。下方表格为左舞台最近抽样（u 与概率来自 Dot 封存向量）。`;
          const dKey = s0.k3.drawIdx + ':' + (ctx.bodyOverride[0] || '') + (ctx.bodyOverride[1] || '');
          if (dKey !== lastDrawKey) {
            lastDrawKey = dKey;
            dotTableWrap.replaceChildren();
            const t = el(dotTableWrap, 'table', null, 'h06-table');
            const h = el(el(t, 'thead'), 'tr');
            ['#抽样', 'u 随机数', 'PRNG前态', 'P(工位A)', 'P(工位B)', 'P(休息)', '抽中', '证据'].forEach(x => el(h, 'th', x));
            const b = el(t, 'tbody');
            for (const d of s0.k3.draws.slice(-6).reverse()) {
              const tr = el(b, 'tr');
              [d.drawIdx, d.u.toFixed(5), d.rngStateBefore, d.probabilities[0].toFixed(3), d.probabilities[1].toFixed(3), d.probabilities[2].toFixed(3), d.choiceLabel, d.sharedStream ? 'Dot共享流' : 'Dot真实分布'].forEach((v, i) => el(tr, i === 0 ? 'th' : 'td', v));
            }
          }
        }
      } else if (sm === 'grok') {
        const a = ctx.sides[0] && ctx.sides[0].session && ctx.sides[0].session.k3, b = ctx.sides[1] && ctx.sides[1].session && ctx.sides[1].session.k3;
        if (a && b) {
          const fmt = k => k ? `state=${k.roomState}（${roomDigits(k.roomState).join(',')}） 目标=${k.target} 预算=${k.roomBudgetUsed}/4 达成试次=${k.trialsReached}/${k.trialsDone} 中断=${k.trialsAborted} 预测推翻=${k.predOverturns} 丢弃迟到=${k.stalePendingDropped} 真值错=${k.receiptTruthErrors} 导航被阻=${k.navBlockedCount}` : '—';
          grokLive.textContent = `左（${a.model}/${a.condition}）: ${fmt(a)} ｜ 右（${b.model}/${b.condition}）: ${fmt(b)}`;
        }
      } else if (sm === 'comp') {
        const a = ctx.sides[0] && ctx.sides[0].session && ctx.sides[0].session.k3, b = ctx.sides[1] && ctx.sides[1].session && ctx.sides[1].session.k3;
        if (a && b) compLive.textContent = `左：工作 ${a.workCount}（达成 ${a.goalMetCount}）休息 ${a.restCount}（耗尽/疲劳相关 ${a.exhaustedRestCount}）memoryLog=${ctx.sides[0].session.memoryLog.length} 条 ｜ 右：工作 ${b.workCount}（达成 ${b.goalMetCount}）休息 ${b.restCount} memoryLog=${ctx.sides[1].session.memoryLog.length} 条 ｜ 身体覆盖=[${ctx.bodyOverride.map(x => x || '默认').join(', ')}]`;
      }
    }
    return { refresh, cleanup() { root.remove(); }, getLastImport: () => lastImport, doImport };
  }

  // Pacing wrapper identical to h08stage.js live pacing (8 logic ticks per batch world step, afterglow on natural end)
  function pacedCoreStep(s) {
    const hadEp = s.currentEpisodeId;
    if (s.queue.length > 0 && (s._stageCd || 0) > 0) {
      return Object.assign({}, s, { _stageCd: (s._stageCd || 0) - 1, tick: (s.tick || 0) + 1 });
    }
    const ns = C.stepSession(s);
    if (s.queue.length > 0) ns._stageCd = 7; else ns._stageCd = 0;
    if (hadEp && !ns.currentEpisodeId) {
      const ep = ns.episodes.find(e => e.episode_id === hadEp);
      if (ep && (ep.status === 'completed' || ep.status === 'budget_exhausted' || ep.status === 'exhausted_plan' || ep.status === 'voluntary_stop')) {
        ns.afterglow = Math.max(ns.afterglow || 0, ep.goal_met_by_world ? 45 : 28);
        ns.lastAfterglow = { episodeId: hadEp, goalMet: !!ep.goal_met_by_world, conditions: ep.goal_predicates || [], tick: ns.tick };
      }
    }
    return ns;
  }

  function runThirtyMinSim(kind, ticks, opts) {
    opts = opts || {};
    ticks = ticks || 54000;
    const t0 = Date.now();
    const bundle = opts.bundle || null;
    const seed = opts.seed || 20261225;
    let s;
    if (kind === 'k3_dot' || kind === 'k3_grok' || kind === 'k3_comp') {
      const k = kind === 'k3_dot' ? 'dot' : kind === 'k3_grok' ? 'grok' : 'comp';
      const c0 = defaultConfig();
      if (opts.grokIdx !== undefined) { c0.grok.idxL = opts.grokIdx; c0.grok.idxR = opts.grokIdx; }
      s = createK3Session(k, 0, c0, bundle || { dotWorlds: [], grokPool: [], roomEnvs: {} });
    } else {
      const method = kind === 'never_act' ? 'A' : kind.replace('core_', '');
      s = C.createSession(makeDotSpec(), { seed, policyKind: kind === 'never_act' ? 'never_act' : 'policy_ref', executorMethod: method });
      if (kind === 'never_act') s.policyKind = 'never_act';
    }
    const checkpoints = [];
    const wantAt = new Set([Math.round(ticks * 0.1), Math.round(ticks * 0.2), Math.round(ticks * 0.333), ticks]);
    let idleRestTicks = 0, restingTicks = 0, badOutcomes = 0, lastWSTick = -1, maxSameActRun = 0, curActRun = 0, prevAct = null;
    const epRejSeen = new Map();
    let totalGateRej = 0;
    for (let i = 1; i <= ticks; i++) {
      s = (kind.indexOf('core_') === 0 || kind === 'never_act') ? pacedCoreStep(s) : stepK3Session(s, bundle);
      const active = !!s.currentEpisodeId || s.queue.length > 0;
      if (!active || s.status === 'resting') idleRestTicks++;
      if (s.status === 'resting') restingTicks++;
      const ws = s.lastWorldStep;
      if (ws && ws.tick !== lastWSTick && ws.tick === s.tick) {
        lastWSTick = ws.tick;
        if (ws.outcome === 'blocked' || ws.outcome === 'ineffective' || ws.outcome === 'invalid_action') badOutcomes++;
        if (ws.a === prevAct) curActRun++; else { curActRun = 1; prevAct = ws.a; }
        if (curActRun > maxSameActRun) maxSameActRun = curActRun;
      }
      if (s.currentEpisodeId && s.episodes.length) {
        for (let ei = s.episodes.length - 1; ei >= 0; ei--) {
          const ep = s.episodes[ei];
          if (ep.episode_id !== s.currentEpisodeId) break;
          const n = (ep.rejections || []).length, prev = epRejSeen.get(ep.episode_id) || 0;
          if (n > prev) { totalGateRej += n - prev; epRejSeen.set(ep.episode_id, n); }
          break;
        }
      }
      if (epRejSeen.size > 500) epRejSeen.clear();
      if (wantAt.has(i)) {
        const ring = s.episodes || [];
        const byStatus = {};
        for (const e of ring) byStatus[e.status] = (byStatus[e.status] || 0) + 1;
        const unfin = ring.filter(e => e.status !== 'completed' && e.status !== 'resting_choice' && e.status !== 'voluntary_stop');
        const maxActsUnfin = unfin.reduce((m, e) => Math.max(m, (e.actions_taken || []).length), 0);
        checkpoints.push({
          tick: i, simulatedMinutes: +(i / 1800).toFixed(2),
          worldStepIdx: s.world.stepIdx, ringLen: ring.length, archiveCount: s.episodeArchiveCount || 0,
          completedInRing: ring.filter(e => e.status === 'completed' && e.goal_met_by_world).length,
          unfinishedInRing: unfin.length, maxActionsInUnfinishedEp: maxActsUnfin,
          byStatus, noActiveWorkOrRestFrac: +(idleRestTicks / i).toFixed(4), restingFrac: +(restingTicks / i).toFixed(4),
          restEventsTotal: s.k3 && s.k3.restCount !== undefined ? s.k3.restCount : (s.restCount || 0),
          badMoveOrOpOutcomes: badOutcomes, totalGateRejections: totalGateRej,
          maxConsecutiveSameAction: maxSameActRun,
          jsonStateChars: JSON.stringify(s).length,
          boundedChecks: { seenReplyIds: (s.seenReplyIds || []).length, memoryLog: (s.memoryLog || []).length, processedReplies: (s.processedReplies || []).length },
          trialsReachedK3: s.k3 ? s.k3.trialsReached : undefined, trialsDoneK3: s.k3 ? s.k3.trialsDone : undefined,
        });
      }
    }
    return { kind, ticks, simulatedMinutes: +(ticks / 1800).toFixed(2), seed, label: '30分钟加速纯逻辑模拟（30Hz逻辑时钟），与真实浏览器帧率分开', wallMs: Date.now() - t0, checkpoints };
  }

  function doubleUndoF2Audit() {
    const spec = makeDotSpec();
    const projectF2Sim = (sess) => ({
      schema: 'simulated-F2-readonly-summary-v1（脱敏模拟投影，非真实F2文件或接口）',
      completedByWorldCount: sess.episodes.filter(e => e.status === 'completed' && e.goal_met_by_world === true).length,
      cancelledCount: sess.episodes.filter(e => e.status === 'cancelled').length,
      interruptedCount: sess.episodes.filter(e => e.status.indexOf('interrupt') >= 0).length,
      epoch: sess.epoch, attrsSnapshot: sess.world.attrs.slice(),
    });
    let s = C.createSession(spec, { seed: 77, executorMethod: 'D' });
    for (let i = 0; i < 60; i++) s = C.stepSession(s);
    const attrsBeforeUndos = s.world.attrs.slice();
    const epochBefore = s.epoch;
    const activeGoalObj = (s.episodes[0] && s.episodes[0].goal_predicates[0]) ? s.episodes[0].goal_predicates[0].obj : 'S0';
    s = C.preemptSession(s, 'cancel_episode', { replyId: 'undo-a' });
    s = C.preemptSession(s, 'cancel_episode', { replyId: 'undo-b' });
    const epochAfterTwoUndos = s.epoch;
    s.inbox.push({ replyId: 'stale-success-e0', epoch: epochBefore, kind: 'external_paint_success', obj: activeGoalObj, attr: 'color', value: 'blue' });
    s.inbox.push({ replyId: 'stale-success-e1', epoch: epochBefore + 1, kind: 'external_paint_success', obj: activeGoalObj, attr: 'mark', value: 2 });
    s.inbox.push({ replyId: 'undo-ack-pair', epoch: s.epoch, kind: 'ack_only_marker' });
    s.inbox.push({ replyId: 'undo-ack-pair', epoch: s.epoch, kind: 'ack_only_marker' });
    s = C.stepSession(s);
    const f2After = projectF2Sim(s);
    const attrsUnchangedByUndosAndStale = JSON.stringify(attrsBeforeUndos) === JSON.stringify(s.world.attrs);
    const staleResults = s.processedReplies.filter(r => r.replyId === 'stale-success-e0' || r.replyId === 'stale-success-e1').map(r => r.result);
    const dupResults = s.processedReplies.filter(r => r.replyId === 'undo-ack-pair').map(r => r.result);

    let s2 = C.createSession(spec, { seed: 78, executorMethod: 'D' });
    s2.epoch = 10; s2.world.epoch = 10;
    s2 = C.preemptSession(s2, 'inject_duplicate_reply', { replyId: 'same-epoch-dup-1', kind: 'external_paint_success', obj: 'S0', attr: 'color', value: 'green' });
    s2 = C.stepSession(s2);
    const appliedN = s2.processedReplies.filter(r => r.replyId === 'same-epoch-dup-1' && r.result === 'applied_valid_epoch').length;
    const dupN = s2.processedReplies.filter(r => r.replyId === 'same-epoch-dup-1' && r.result === 'duplicate_discarded').length;
    const f2B = projectF2Sim(s2);
    return {
      epochBefore, epochAfterTwoUndos, epochJumpedBy2: epochAfterTwoUndos === epochBefore + 2,
      attrsUnchangedByUndosAndStale, staleResults, dupResults,
      f2SummaryAfterUndos: f2After,
      f2NoFalseCompletion: f2After.completedByWorldCount === s.episodes.filter(e => e.goal_met_by_world === true && e.status === 'completed').length,
      sameEpochDupExternalPacketAppliedTimes: appliedN, sameEpochDupDiscardedTimes: dupN,
      f2SameEpochDupWorldOnlyOnce: s2.world.attrs[0] === 1, f2SummaryB: f2B,
      passAll: epochAfterTwoUndos === epochBefore + 2 && attrsUnchangedByUndosAndStale && staleResults.every(r => r === 'stale_epoch_discarded') && appliedN === 1 && dupN === 1,
    };
  }

  function tempRerouteCheck() {
    const spec = {
      id: 'reroute-test', grid_size: 5, walls: [[0, 2], [4, 2]], start: [2, 4], max_steps: 10,
      objects: [{ id: 'R0', pos: [2, 0], color: 'red', mark: 0, sealed: false }],
      conditions: [{ obj: 'R0', attr: 'color', value: 'blue' }], temp_authorizations: [],
    };
    const out = {};
    for (const m of ['B', 'D']) {
      let s = C.createSession(spec, { seed: 42, executorMethod: m });
      s.world.closedBarriers = [[2, 3]]; // temporary closed barrier on direct column route; detour exists
      const qBase = m === 'B' ? C.repairNavOnly(spec, ['paint:R0:blue']) : { actions: ['paint:R0:blue'], flags: [false] };
      s.queue = qBase.actions.map((a, i) => ({ a, ins: qBase.flags[i] || false, tokenIndex: i, enqueuedEpoch: s.epoch }));
      s.episodes = [{ episode_id: 'e-r', epoch: s.epoch, cause_fact_refs: ['test'], goal_predicates: [{ obj: 'R0', attr: 'color', value: 'blue' }], goal_source: 'test', is_specified: true, attitude_basis: '', cost_budget: 10, proposal: ['paint:R0:blue'], plan: [], actions_taken: [], diffs: [], obstacles: [], rejections: [], status: 'active' }];
      s.currentEpisodeId = 'e-r'; s.status = 'running';
      let guard = 0, blockedCount = 0;
      while (guard++ < 80 && s.currentEpisodeId) {
        const prevStep = s.world.stepIdx;
        s = C.stepSession(s);
        if (s.lastWorldStep && s.lastWorldStep.tick === s.tick && s.world.stepIdx !== prevStep && s.lastWorldStep.outcome === 'blocked') blockedCount++;
      }
      out[m] = { goalMet: C.satConds(s.world, [{ obj: 'R0', attr: 'color', value: 'blue' }], spec), worldSteps: s.world.stepIdx, blockedMoves: blockedCount, posEnd: s.world.pos.slice() };
    }
    out.note = '环境在 (2,3) 设临时关闭隔板（仅合成环境状态）；B 保留原始静态路径撞临时隔板，D 用当前 closedBarriers 实时 BFS 绕行。';
    return out;
  }

  const api = {
    NARROW_CONTRACT, sha256Hex, parseImport, roomDigits, sampleFromProbs,
    makeDotSpec, makeGrokSpec, makeCompSpec, defaultConfig, createK3Session, stepK3Session, intentForK3,
    dotControlsAudit, grokStageAudit, compositeSuite, runThirtyMinSim, doubleUndoF2Audit, tempRerouteCheck, pacedCoreStep, mountK3Panel,
  };
  if (isNode) module.exports = api;
  else root.H08K3 = api;
})(typeof window !== 'undefined' ? window : globalThis);
