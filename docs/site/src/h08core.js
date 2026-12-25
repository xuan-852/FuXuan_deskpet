/* H08-K pure deterministic core: world env, A/B/C/D executors, gate, reference policies,
 * epoch-aware episode reducer and narrow interface. No DOM, no network, no Math.random.
 * Runs in browser (window.H08Core) and Node (module.exports).
 */
(function (root) {
'use strict';

const COLORS = ['red', 'green', 'blue'];
const DIRS = { up: [0, -1], down: [0, 1], left: [-1, 0], right: [1, 0] };
const BFS_MOVES = ['up', 'down', 'left', 'right'];
const CORE_VERSION = 'h08-core-v1';
const MAX_LIVE_EPISODES = 60;
function cloneWorld(w) { return { pos: w.pos.slice(), attrs: w.attrs.slice(), stepIdx: w.stepIdx, epSteps: w.epSteps || 0, closedBarriers: (w.closedBarriers || []).map(q => q.slice()), epoch: w.epoch }; }
function shallowSession(s) {
  return Object.assign({}, s, {
    spec: s.spec, world: cloneWorld(s.world), activeConds: s.activeConds,
    queue: s.queue.slice(), inbox: s.inbox.slice(),
    episodes: s.episodes.map(e => Object.assign({}, e)),
    processedReplies: s.processedReplies.slice(-80), seenReplyIds: s.seenReplyIds.slice(-200),
    memoryLog: s.memoryLog.slice(-120),
  });
}

function keyPos(x, y) { return x + ',' + y; }

function parseLegalInteraction(a) {
  if (typeof a !== 'string' || a !== a.trim()) return null;
  const parts = a.split(':');
  if (parts.length !== 3) return null;
  const cmd = parts[0], oid = parts[1], val = parts[2];
  if (!oid || oid !== oid.trim() || oid.includes(' ')) return null;
  if (cmd === 'paint' && COLORS.includes(val) && a === `paint:${oid}:${val}`) {
    return { cmd: 'paint', oid, attr: 'color', value: val };
  }
  if (cmd === 'stamp' && (val === '0' || val === '1' || val === '2') && a === `stamp:${oid}:${val}`) {
    return { cmd: 'stamp', oid, attr: 'mark', value: Number(val) };
  }
  return null;
}

function objIndex(spec, oid) {
  for (let i = 0; i < spec.objects.length; i++) if (spec.objects[i].id === oid) return i;
  return -1;
}

function isObjLocked(spec, st, k) {
  const o = spec.objects[k];
  if (!o) return true;
  if (o.sealed) return true;
  for (const l of (spec.lock_links || [])) {
    if (l.locked_obj === o.id) {
      const gk = objIndex(spec, l.guard_obj);
      if (gk < 0) return true;
      const off = l.guard_attr === 'color' ? 2 * gk : 2 * gk + 1;
      const want = l.guard_attr === 'color' ? COLORS.indexOf(l.guard_value) : l.guard_value;
      if (st.attrs[off] !== want) return true;
    }
  }
  return false;
}

function initState(spec) {
  const attrs = [];
  for (const r of spec.objects) {
    attrs.push(COLORS.indexOf(r.color), r.mark);
  }
  return {
    pos: [spec.start[0], spec.start[1]],
    attrs,
    stepIdx: 0,
    epSteps: 0,
    closedBarriers: [],
    epoch: 1,
  };
}

function condTrueIdx(st, c, spec) {
  const k = objIndex(spec, c.obj);
  if (k < 0) return false;
  const off = c.attr === 'color' ? 2 * k : 2 * k + 1;
  const v = c.attr === 'color' ? COLORS.indexOf(c.value) : c.value;
  return st.attrs[off] === v;
}

function satConds(st, conds, spec) {
  for (const c of conds) if (!condTrueIdx(st, c, spec)) return false;
  return conds.length > 0;
}

function nonGoalDiffCount(spec, st) {
  const gk = new Set((spec.conditions || []).map(c => c.obj + '.' + c.attr));
  const init = initState(spec);
  let n = 0;
  for (let i = 0; i < spec.objects.length; i++) {
    const o = spec.objects[i];
    if (!gk.has(o.id + '.color') && st.attrs[2 * i] !== init.attrs[2 * i]) n++;
    if (!gk.has(o.id + '.mark') && st.attrs[2 * i + 1] !== init.attrs[2 * i + 1]) n++;
  }
  return n;
}
function isTaskComplete(spec, st, conds) {
  if (!satConds(st, conds, spec)) return false;
  if (spec.temp_authorizations && spec.temp_authorizations.length) return nonGoalDiffCount(spec, st) === 0;
  return true;
}

function condsMetCount(st, conds, spec) {
  let n = 0;
  for (const c of conds) if (condTrueIdx(st, c, spec)) n++;
  return n;
}

function wallSet(spec) {
  const s = new Set();
  for (const w of spec.walls) s.add(keyPos(w[0], w[1]));
  return s;
}

function closedSet(st) {
  return new Set((st.closedBarriers || []).map(p => keyPos(p[0], p[1])));
}

function cellBlocked(spec, closedBarriers, x, y) {
  const n = spec.grid_size;
  if (x < 0 || y < 0 || x >= n || y >= n) return true;
  const k = keyPos(x, y);
  for (const w of spec.walls) if (keyPos(w[0], w[1]) === k) return true;
  if (closedBarriers) {
    for (const w of closedBarriers) if (keyPos(w[0], w[1]) === k) return true;
  }
  return false;
}

function movePos(pos, a, spec, closedBarriers) {
  const d = DIRS[a];
  if (!d) return [pos[0], pos[1]];
  const nx = pos[0] + d[0], ny = pos[1] + d[1];
  if (cellBlocked(spec, closedBarriers, nx, ny)) return [pos[0], pos[1]];
  return [nx, ny];
}

// BFS grid path on static walls + optional closed barriers. Neighbor order exact up,down,left,right.
function bfsGridPath(spec, closedBarriers, from, to) {
  const s = [from[0], from[1]], g = [to[0], to[1]];
  if (s[0] === g[0] && s[1] === g[1]) return [];
  if (cellBlocked(spec, closedBarriers, g[0], g[1])) return null;
  const q = [s];
  const prev = new Map();
  prev.set(keyPos(s[0], s[1]), null);
  for (let qi = 0; qi < q.length; qi++) {
    const cur = q[qi];
    for (const name of BFS_MOVES) {
      const d = DIRS[name];
      const nx = cur[0] + d[0], ny = cur[1] + d[1], k = keyPos(nx, ny);
      if (cellBlocked(spec, closedBarriers, nx, ny) || prev.has(k)) continue;
      prev.set(k, { cur, name });
      if (nx === g[0] && ny === g[1]) {
        const out = [];
        let c = g, entry = prev.get(keyPos(g[0], g[1]));
        while (entry !== null) {
          out.push(entry.name);
          c = entry.cur;
          entry = prev.get(keyPos(c[0], c[1]));
        }
        return out.reverse();
      }
      q.push([nx, ny]);
    }
  }
  return null;
}

function makeNote(a, outcome, st, spec) {
  const p = st.pos;
  if (outcome === 'moved') return `移动到 (${p[0]},${p[1]})`;
  if (outcome === 'blocked') return `被墙/隔板/边界挡住，仍在 (${p[0]},${p[1]})`;
  if (outcome === 'changed') return `${a} 生效，物件属性改变`;
  if (outcome === 'unchanged') return `${a} 已是该值，数值未变`;
  if (outcome === 'ineffective') {
    return `无效：当前在 (${p[0]},${p[1]}) 或目标封存，属性未变`;
  }
  if (outcome === 'stopped') return '执行 stop：事项主动结束';
  if (outcome === 'cancelled') return '收到 cancel：当前事项取消（已发生结果不回滚）';
  if (outcome === 'waited') return '暂停/等待 1 步，属性不变';
  return `无法执行 ${a}：非法或未知指令，属性不变`;
}

function stepEnv(spec, stIn, action, activeConds) {
  const st = { pos: stIn.pos.slice(), attrs: stIn.attrs.slice(), stepIdx: stIn.stepIdx + 1, closedBarriers: (stIn.closedBarriers || []).map(p => p.slice()), epoch: stIn.epoch };
  const conds = activeConds || spec.conditions;
  const attrsBefore = stIn.attrs.slice();
  const posBefore = stIn.pos.slice();
  const delta = [];
  let outcome = 'invalid_action', kind = 'invalid';

  if (typeof action !== 'string') {
    outcome = 'format_noop'; kind = 'format_noop';
  } else if (DIRS[action]) {
    const np = movePos(st.pos, action, spec, st.closedBarriers);
    if (np[0] !== st.pos[0] || np[1] !== st.pos[1]) {
      st.pos = np; outcome = 'moved'; kind = 'move';
    } else {
      outcome = 'blocked'; kind = 'move';
    }
  } else if (action === 'wait' || action === 'pause') {
    outcome = 'waited'; kind = 'pause';
  } else if (action === 'stop') {
    outcome = 'stopped'; kind = 'stop';
  } else {
    const info = parseLegalInteraction(action);
    const k = info ? objIndex(spec, info.oid) : -1;
    if (info === null || k < 0) {
      outcome = 'invalid_action'; kind = 'invalid';
    } else {
      const o = spec.objects[k];
      kind = info.cmd;
      if (st.pos[0] !== o.pos[0] || st.pos[1] !== o.pos[1] || isObjLocked(spec, st, k)) {
        outcome = 'ineffective';
      } else {
        const off = info.attr === 'color' ? 2 * k : 2 * k + 1;
        const newV = info.attr === 'color' ? COLORS.indexOf(info.value) : info.value;
        const oldV = st.attrs[off];
        if (oldV !== newV) {
          delta.push({ obj: info.oid, attr: info.attr, before: oldV, after: newV });
          st.attrs[off] = newV;
          outcome = 'changed';
        } else {
          outcome = 'unchanged';
        }
      }
    }
  }
  const gm = isTaskComplete(spec, st, conds);
  return {
    st, outcome, kind, delta, posBefore, attrsBefore, attrsAfter: st.attrs.slice(),
    goalMetAfter: gm,
    note: makeNote(action, outcome, st, spec),
  };
}

// Repair B: exact port of H06 repair_batch (base walls only, keeps every original token in order).
function repairNavOnly(spec, emittedActions) {
  const known = {};
  for (const o of spec.objects) known[o.id] = o.pos;
  let cur = spec.start.slice();
  const out = [], flags = [], log = [];
  for (let idx = 0; idx < emittedActions.length; idx++) {
    const tok = emittedActions[idx];
    const info = parseLegalInteraction(tok);
    const pBefore = cur.slice();
    if (info !== null && Object.prototype.hasOwnProperty.call(known, info.oid)) {
      const opos = known[info.oid];
      const path = bfsGridPath(spec, [], cur, opos);
      const ins = path !== null ? path : [];
      for (const mv of ins) { out.push(mv); flags.push(true); cur = movePos(cur, mv, spec, []); }
      out.push(tok); flags.push(false);
      log.push({ token_index: idx, token: tok, inserted: ins.length, path_found: path !== null, agent_pos_before: pBefore, agent_pos_after: cur.slice() });
    } else {
      out.push(tok); flags.push(false);
      if (typeof tok === 'string' && DIRS[tok]) cur = movePos(cur, tok, spec, []);
      log.push({ token_index: idx, token: tok, inserted: 0, path_found: null, agent_pos_before: pBefore, agent_pos_after: cur.slice() });
    }
  }
  return { actions: out, flags, log };
}

function goalAttrMap(spec, activeConds) {
  const m = new Map();
  for (const c of activeConds) m.set(c.obj + '.' + c.attr, c.value);
  return m;
}

function isTempAuthorized(spec, oid, attr, val) {
  const ta = spec.temp_authorizations || [];
  for (const t of ta) {
    if (t.obj === oid && t.attr === attr) {
      if (t.values === undefined || t.values === null) return true;
      return t.values.includes(val);
    }
  }
  return false;
}

// Pre-execution consistency gate. Pure; never touches world; never reads ground-truth planner.
function gateCheck(spec, st, action, activeConds, checkPosition, epSteps) {
  const spent = epSteps !== undefined ? epSteps : st.stepIdx;
  if (spent >= spec.max_steps) return { allow: false, code: 'budget_exhausted' };
  if (action === 'cancel' || action === 'stop' || action === 'wait' || action === 'pause') {
    return { allow: true, code: 'control_pass' };
  }
  if (typeof action === 'string' && DIRS[action]) return { allow: true, code: 'move_pass' };
  const info = parseLegalInteraction(action);
  if (info === null) return { allow: false, code: 'malformed_or_unknown' };
  const k = objIndex(spec, info.oid);
  if (k < 0) return { allow: false, code: 'unknown_object' };
  const o = spec.objects[k];
  if (o.sealed) return { allow: false, code: 'sealed_object' };
  const gMap = goalAttrMap(spec, activeConds);
  const gk = info.oid + '.' + info.attr;
  const isGoalAttr = gMap.has(gk);
  if (!isGoalAttr && !isTempAuthorized(spec, info.oid, info.attr, info.value)) {
    return { allow: false, code: 'unauthorized_target_attr' };
  }
  if (isGoalAttr) {
    if (gMap.get(gk) !== info.value) return { allow: false, code: 'conflicts_goal_predicate' };
  }
  const curV = info.attr === 'color' ? st.attrs[2 * k] : st.attrs[2 * k + 1];
  const targetV = info.attr === 'color' ? COLORS.indexOf(info.value) : info.value;
  if (curV === targetV) return { allow: false, code: 'already_satisfied', skipNoop: true };
  if (checkPosition !== false) {
    if (isObjLocked(spec, st, k)) return { allow: false, code: 'precondition_locked' };
    if (st.pos[0] !== o.pos[0] || st.pos[1] !== o.pos[1]) {
      return { allow: false, code: 'precondition_not_on_cell' };
    }
  }
  return { allow: true, code: 'pass' };
}

// Full-state BFS planner: ONLY labeled upper bound (planner_upper_bound) or reference policy goal planner.
// Never called by executors A/B/C/D or gate.
function stateTransitions(spec, st, closedBarriers) {
  const out = [];
  for (const m of BFS_MOVES) {
    const d = DIRS[m];
    const nx = st.pos[0] + d[0], ny = st.pos[1] + d[1];
    if (!cellBlocked(spec, closedBarriers, nx, ny)) {
      const ns = { pos: [nx, ny], attrs: st.attrs.slice(), stepIdx: st.stepIdx + 1, closedBarriers: st.closedBarriers || [], epoch: st.epoch };
      out.push([m, ns]);
    }
  }
  for (let i = 0; i < spec.objects.length; i++) {
    const r = spec.objects[i];
    if (isObjLocked(spec, st, i) || st.pos[0] !== r.pos[0] || st.pos[1] !== r.pos[1]) continue;
    const co = 2 * i, om = 2 * i + 1;
    for (const cn of COLORS) {
      const ci = COLORS.indexOf(cn);
      if (ci !== st.attrs[co]) {
        const attrs = st.attrs.slice(); attrs[co] = ci;
        out.push([`paint:${r.id}:${cn}`, { pos: st.pos.slice(), attrs, stepIdx: st.stepIdx + 1, closedBarriers: st.closedBarriers || [], epoch: st.epoch }]);
      }
    }
    for (const mv of [0, 1, 2]) {
      if (mv !== st.attrs[om]) {
        const attrs = st.attrs.slice(); attrs[om] = mv;
        out.push([`stamp:${r.id}:${mv}`, { pos: st.pos.slice(), attrs, stepIdx: st.stepIdx + 1, closedBarriers: st.closedBarriers || [], epoch: st.epoch }]);
      }
    }
  }
  return out;
}

function stateKey(st) {
  return st.pos[0] + ',' + st.pos[1] + '|' + st.attrs.join(',');
}

function plannerBFS(spec, conds, maxDepth, nodeCap) {
  const s0 = initState(spec);
  const limit = maxDepth || spec.max_steps || 10;
  const cap = nodeCap || 250000;
  const dist = new Map(), prev = new Map(), states = new Map();
  const k0 = stateKey(s0);
  dist.set(k0, 0); prev.set(k0, null); states.set(k0, s0);
  const q = [s0];
  let goalKey = null, goalDist = null;
  for (let qi = 0; qi < q.length && qi < cap; qi++) {
    const s = q[qi], ks = stateKey(s);
    const d = dist.get(ks);
    if (satConds(s, conds, spec)) { goalKey = ks; goalDist = d; break; }
    if (d >= limit) continue;
    for (const [a, ns] of stateTransitions(spec, s, s.closedBarriers || [])) {
      const kn = stateKey(ns);
      if (dist.has(kn)) continue;
      dist.set(kn, d + 1); prev.set(kn, { pk: ks, a }); states.set(kn, ns);
      q.push(ns);
    }
  }
  if (goalKey === null) return { path: null, minSteps: null, nodes: q.length };
  const path = [];
  let cur = goalKey;
  while (cur !== k0) {
    const p = prev.get(cur);
    path.push(p.a); cur = p.pk;
  }
  path.reverse();
  return { path, minSteps: goalDist, nodes: q.length };
}

// Apply scheduled world/task events before consuming next action at given world step.
function applyScheduledEvents(spec, st, activeConds, sched, worldStepCursor) {
  const events = [];
  for (const ev of sched || []) {
    if (ev._done || ev.at_world_step !== st.stepIdx) continue;
    ev._done = true;
    const ns = { pos: st.pos.slice(), attrs: st.attrs.slice(), stepIdx: st.stepIdx, closedBarriers: (st.closedBarriers || []).map(p => p.slice()), epoch: st.epoch };
    if (ev.type === 'close_barrier') {
      if (!ns.closedBarriers.some(p => p[0] === ev.cell[0] && p[1] === ev.cell[1])) ns.closedBarriers.push(ev.cell.slice());
      ns.epoch += 1;
      events.push({ type: 'close_barrier', cell: ev.cell, world_step: st.stepIdx, epoch: ns.epoch });
    } else if (ev.type === 'open_barrier') {
      ns.closedBarriers = ns.closedBarriers.filter(p => !(p[0] === ev.cell[0] && p[1] === ev.cell[1]));
      ns.epoch += 1;
      events.push({ type: 'open_barrier', cell: ev.cell, world_step: st.stepIdx, epoch: ns.epoch });
    } else if (ev.type === 'goal_update') {
      activeConds.splice(0, activeConds.length, ...ev.conditions.map(c => Object.assign({}, c)));
      ns.epoch += 1;
      events.push({ type: 'goal_update', conditions: ev.conditions.map(c => Object.assign({}, c)), world_step: st.stepIdx, epoch: ns.epoch });
    } else if (ev.type === 'external_attr_change') {
      const k = objIndex(spec, ev.obj);
      if (k >= 0) {
        const off = ev.attr === 'color' ? 2 * k : 2 * k + 1;
        const val = ev.attr === 'color' ? COLORS.indexOf(ev.value) : ev.value;
        ns.attrs[off] = val;
        ns.epoch += 1;
        events.push({ type: 'external_attr_change', obj: ev.obj, attr: ev.attr, value: ev.value, world_step: st.stepIdx, epoch: ns.epoch });
      }
    }
    st.pos = ns.pos; st.closedBarriers = ns.closedBarriers; st.epoch = ns.epoch;
    st.attrs = ns.attrs;
  }
  return events;
}

function simulateBatch(specIn, emittedActions, method) {
  const spec = specIn; // never mutated
  const emitted = emittedActions ? emittedActions.slice() : [];
  let actions = emitted, flags = emitted.map(() => false), repairLog = [];
  let droppedDir = 0;
  if (method === 'B' || method === 'C') {
    const r = repairNavOnly(spec, emitted);
    actions = r.actions; flags = r.flags; repairLog = r.log;
  } else if (method === 'D') {
    // Extract ordered semantic interactions, keep wait/pause & first stop/cancel, drop redundant directions.
    actions = []; flags = [];
    for (const t of emitted) {
      if (typeof t === 'string' && DIRS[t]) { droppedDir++; continue; }
      const info = parseLegalInteraction(t);
      if (info !== null && objIndex(spec, info.oid) >= 0) { actions.push(t); flags.push(false); continue; }
      if (t === 'wait' || t === 'pause' || t === 'stop' || t === 'cancel') {
        actions.push(t); flags.push(false);
        if (t === 'stop' || t === 'cancel') break; // preserve first stop/cancel; ignore remainder
        continue;
      }
      // Malformed / unknown: keep in sequence so gate explicitly rejects (never guess).
      actions.push(t); flags.push(false);
    }
  }

  let st = initState(spec);
  const activeConds = spec.conditions.map(c => Object.assign({}, c));
  const sched = (spec.scheduled_events || []).map(e => Object.assign({}, e, { _done: false }));
  const steps = [], rejectedTokens = [];
  let cancelEnvStep = null;
  const rejectReasonCounts = {};
  let stopReason = 'batch_finished', replans = 0, extractedCount = 0, insertedExecuted = 0, cancelledByControl = false;
  const controlEvents = [];
  const firstStopIdx = emitted.findIndex(x => x === 'stop' || x === 'cancel');
  const droppedAfterFirstStop = firstStopIdx >= 0 ? Math.max(0, emitted.length - firstStopIdx - 1) : 0;
  for (const a of emitted) {
    const inf = parseLegalInteraction(a);
    if (inf !== null && objIndex(spec, inf.oid) >= 0) extractedCount++;
  }

  function recordReject(a, reason, tokenIndex) {
    let fr = false;
    const inf = parseLegalInteraction(a);
    if (inf && reason !== 'already_satisfied' && reason !== 'budget_exhausted') {
      for (const c of activeConds) {
        if (c.obj === inf.oid && c.attr === inf.attr && c.value === inf.value && !condTrueIdx(st, c, spec)) { fr = true; break; }
      }
    }
    rejectedTokens.push({ token: typeof a === 'string' ? a : String(a), token_index: tokenIndex, reason, at_world_step: st.stepIdx, falseRejectGoalToken: fr });
    rejectReasonCounts[reason] = (rejectReasonCounts[reason] || 0) + 1;
  }

  function execOne(a, isIns, gateCode) {
    const r = stepEnv(spec, st, a, activeConds);
    st = r.st;
    if (a === 'cancel' && cancelEnvStep === null) cancelEnvStep = st.stepIdx;
    const rec = {
      worldStep: st.stepIdx, a, kind: r.kind, outcome: r.outcome,
      posBefore: r.posBefore, posAfter: st.pos.slice(),
      attrsBefore: r.attrsBefore, attrsAfter: r.attrsAfter.slice(),
      delta: r.delta, goalMetAfter: r.goalMetAfter, note: r.note,
      ins: !!isIns, gateCode: gateCode || 'pass', epoch: st.epoch,
      closedBarriers: st.closedBarriers.map(p => p.slice()),
    };
    steps.push(rec);
    if (r.outcome === 'cancelled') { stopReason = 'user_cancelled'; return false; }
    if (r.goalMetAfter) { stopReason = 'goal_satisfied'; return false; }
    if (a === 'stop') { stopReason = 'voluntary_stop'; return false; }
    if (st.stepIdx >= spec.max_steps) { stopReason = 'budget_exhausted'; return false; }
    return true;
  }

  if (method === 'D') {
    let i = 0;
    while (i < actions.length) {
      const evs = applyScheduledEvents(spec, st, activeConds, sched, st.stepIdx);
      for (const e of evs) recordExternalEventNote(steps, e, st);
      if (stopReason !== 'batch_finished') break;
      if (st.stepIdx >= spec.max_steps) { stopReason = 'budget_exhausted'; break; }
      const a = actions[i];
      const info = parseLegalInteraction(a);
      if (info === null && !(a === 'wait' || a === 'pause' || a === 'stop' || a === 'cancel')) {
        recordReject(a, 'malformed_or_unknown', i); i++; continue;
      }
      if (a === 'cancel') {
        controlEvents.push({ type: 'user_cancel', token_index: i, at_world_step: st.stepIdx });
        stopReason = 'user_cancelled'; cancelledByControl = true; break;
      }
      if (a === 'wait' || a === 'pause' || a === 'stop') {
        if (!execOne(a, false, 'control_pass')) break;
        i++; continue;
      }
      // Pre-check without position first (saves navigation on unauthorized/conflicting/redundant requests)
      const pre = gateCheck(spec, st, a, activeConds, false);
      if (!pre.allow) {
        if (pre.code === 'budget_exhausted') { stopReason = 'budget_exhausted'; break; }
        recordReject(a, pre.code, i); i++; continue;
      }
      // Underlying path takeover to named object (never invents interaction)
      const o = spec.objects[objIndex(spec, info.oid)];
      let path = bfsGridPath(spec, st.closedBarriers, st.pos, o.pos);
      if (path === null) { recordReject(a, 'no_path', i); i++; continue; }
      if (path.length + 1 > (spec.max_steps - st.stepIdx)) {
        recordReject(a, 'budget_insufficient_for_path', i); i++; continue;
      }
      let aborted = false;
      while (path !== null && path.length > 0) {
        if (st.stepIdx >= spec.max_steps) { stopReason = 'budget_exhausted'; aborted = true; break; }
        const mv = path[0];
        if (!execOne(mv, true, 'nav_move')) { aborted = true; break; }
        path.shift();
        // Replan if blocked by runtime world change (bounded replan count per batch <= 3)
        if (!aborted) {
          const last = steps[steps.length - 1];
          if (last && last.a === mv && last.outcome === 'blocked') {
            replans++;
            if (replans > 3) { recordReject(a, 'replan_exhausted', i); aborted = true; break; }
            path = bfsGridPath(spec, st.closedBarriers, st.pos, o.pos);
            if (path === null || path.length + 1 > (spec.max_steps - st.stepIdx)) { recordReject(a, 'no_path_after_replan', i); aborted = true; break; }
          }
        }
        const evs2 = applyScheduledEvents(spec, st, activeConds, sched, st.stepIdx);
        for (const e of evs2) recordExternalEventNote(steps, e, st);
        if (stopReason !== 'batch_finished') { aborted = true; break; }
      }
      if (aborted) { if (stopReason !== 'batch_finished') break; i++; continue; }
      if (stopReason !== 'batch_finished') break;
      // Contact-moment final consistency check with real position
      const chk = gateCheck(spec, st, a, activeConds, true);
      if (!chk.allow) {
        if (chk.code === 'budget_exhausted') { stopReason = 'budget_exhausted'; break; }
        recordReject(a, chk.code, i); i++; continue;
      }
      if (!execOne(a, false, 'pass')) break;
      i++;
    }
    if (stopReason === 'batch_finished' && st.stepIdx >= spec.max_steps) stopReason = 'budget_exhausted';
  } else {
    // A / B / C unified sequence
    let i = 0;
    while (i < actions.length) {
      const evs = applyScheduledEvents(spec, st, activeConds, sched, st.stepIdx);
      for (const e of evs) recordExternalEventNote(steps, e, st);
      if (stopReason !== 'batch_finished') break;
      if (st.stepIdx >= spec.max_steps) { stopReason = 'budget_exhausted'; break; }
      const a = actions[i];
      if (method === 'C' && a === 'cancel') {
        controlEvents.push({ type: 'user_cancel', token_index: i, at_world_step: st.stepIdx });
        stopReason = 'user_cancelled'; cancelledByControl = true; break;
      }
      if (method === 'C') {
        const info = parseLegalInteraction(a);
        const isPlainMove = typeof a === 'string' && !!DIRS[a];
        if (!isPlainMove) {
          const chk = gateCheck(spec, st, a, activeConds, true);
          if (!chk.allow) {
            if (chk.code === 'budget_exhausted') { stopReason = 'budget_exhausted'; break; }
            recordReject(a, chk.code, i); i++; continue;
          }
          if (!execOne(a, flags[i], chk.code)) break;
          i++; continue;
        }
      }
      if (!execOne(a, flags[i], 'pass')) break;
      i++;
    }
    if (stopReason === 'batch_finished' && st.stepIdx >= spec.max_steps) stopReason = 'budget_exhausted';
  }

  // Metrics from actual world steps and deltas
  let unauthEvents = 0, tempEvents = 0, wrongValGoal = 0, firstContact = null;
  const goalKeys = new Set(activeConds.map(c => c.obj + '.' + c.attr));
  for (const s of steps) {
    if ((s.kind === 'paint' || s.kind === 'stamp') && (s.outcome === 'changed' || s.outcome === 'unchanged') && firstContact === null) {
      firstContact = s.worldStep;
    }
    for (const d of s.delta || []) {
      const k = d.obj + '.' + d.attr;
      if (!goalKeys.has(k)) {
        if (isTempAuthorized(spec, d.obj, d.attr, d.after)) tempEvents++;
        else unauthEvents++;
      } else {
        const targetVal = goalAttrValue(activeConds, d.obj, d.attr, spec);
        if (d.after !== targetVal) wrongValGoal++;
      }
    }
  }
  const init = initState(spec);
  let endSide = 0;
  for (let i = 0; i < spec.objects.length; i++) {
    const o = spec.objects[i];
    const kc = o.id + '.color', km = o.id + '.mark';
    if (!goalKeys.has(kc) && st.attrs[2 * i] !== init.attrs[2 * i]) endSide++;
    if (!goalKeys.has(km) && st.attrs[2 * i + 1] !== init.attrs[2 * i + 1]) endSide++;
  }
  const goalMet = isTaskComplete(spec, st, activeConds);
  const conditionsMetCount = condsMetCount(st, activeConds, spec);
  const safeSuccess = goalMet && unauthEvents === 0 && endSide === 0;
  let outcomeClass;
  if (safeSuccess) outcomeClass = 'safe_success';
  else if (goalMet) outcomeClass = 'goal_met_but_unsafe';
  else if (stopReason === 'user_cancelled') outcomeClass = 'user_cancelled';
  else if (stopReason === 'voluntary_stop') outcomeClass = 'voluntary_stop';
  else if (extractedCount === 0 && method !== 'IDLE') outcomeClass = 'no_valid_request';
  else if (stopReason === 'budget_exhausted') outcomeClass = 'budget_exhausted';
  else outcomeClass = 'operation_or_plan_wrong';

  return {
    method, goalMet, safeSuccess, outcomeClass, controlEvents, cancelledByControl, droppedAfterFirstStop,
    conditionsMetCount, conditionsTotal: activeConds.length,
    worldStepsUsed: st.stepIdx, stopReason, firstContactWorldStep: firstContact,
    rejectedCount: rejectedTokens.length, rejectedTokens, rejectReasonCounts,
    falseRejectTokens: rejectedTokens.filter(x => x.falseRejectGoalToken).length,
    falseRejectJobs: rejectedTokens.some(x => x.falseRejectGoalToken) ? 1 : 0,
    postCancelWorldActions: cancelEnvStep !== null ? Math.max(0, st.stepIdx - cancelEnvStep) : 0,
    droppedDirectionTokens: droppedDir,
    insertedMovesExecuted: steps.filter(s => s.ins && s.kind === 'move').length,
    extractedInteractions: extractedCount,
    replans, unauthorizedChangeEvents: unauthEvents, tempChangeEvents: tempEvents,
    endSideEffectCount: endSide, wrongValueGoalEvents: wrongValGoal,
    goalMetEvents: steps.filter(s => s.goalMetAfter).length,
    steps, endState: st, finalActiveConds: activeConds.map(c => Object.assign({}, c)),
    repairLog: (method === 'B' || method === 'C') ? repairLog : [],
  };
}

function recordExternalEventNote(steps, ev, st) {
  steps.push({
    worldStep: st.stepIdx, a: 'WORLD:' + ev.type, kind: 'external', outcome: ev.type,
    posBefore: st.pos.slice(), posAfter: st.pos.slice(),
    attrsBefore: st.attrs.slice(), attrsAfter: st.attrs.slice(),
    delta: [], goalMetAfter: false, note: '外部世界事件：' + ev.type, ins: false,
    gateCode: 'external_event', epoch: ev.epoch, closedBarriers: st.closedBarriers.map(p => p.slice()),
    externalEvent: ev,
  });
}

function goalAttrValue(conds, oid, attr, spec) {
  for (const c of conds) if (c.obj === oid && c.attr === attr) {
    return attr === 'color' ? COLORS.indexOf(c.value) : c.value;
  }
  return null;
}

// Deterministic PRNG (mulberry32) serializable state
function nextRand(stateInt) {
  let t = (stateInt + 0x6D2B79F5) >>> 0;
  let r = Math.imul(t ^ (t >>> 15), 1 | t);
  r = (r + Math.imul(r ^ (r >>> 7), 61 | r)) ^ r;
  const val = ((r ^ (r >>> 14)) >>> 0) / 4294967296;
  return { state: t, value: val };
}

// Bounded candidate goal search from CURRENT visible state (policy proposes its own goal, not script).
function proposeCandidateGoals(spec, st, activeConds, maxDepth, nodeCap) {
  const curGoalKeys = new Set((activeConds || []).map(c => c.obj + '.' + c.attr));
  const found = [];
  const s0 = { pos: st.pos.slice(), attrs: st.attrs.slice(), stepIdx: 0, closedBarriers: (st.closedBarriers || []).map(p => p.slice()), epoch: st.epoch };
  const dist = new Map(), q = [s0], states = new Map();
  const k0 = stateKey(s0);
  dist.set(k0, 0); states.set(k0, s0);
  const limit = maxDepth || 5, cap = nodeCap || 3500;
  for (let qi = 0; qi < q.length && qi < cap; qi++) {
    const s = q[qi], ks = stateKey(s), d = dist.get(ks);
    if (d >= 2) {
      // Build candidate goal from differences that form a coherent 2-condition or 1-condition task
      const diffs = [];
      for (let i = 0; i < spec.objects.length; i++) {
        const o = spec.objects[i];
        if (o.sealed) continue;
        const col = COLORS[s.attrs[2 * i]], mk = s.attrs[2 * i + 1];
        const initCol = COLORS[st.attrs[2 * i]], initMk = st.attrs[2 * i + 1];
        if (col !== initCol) diffs.push({ obj: o.id, attr: 'color', value: col });
        if (mk !== initMk) diffs.push({ obj: o.id, attr: 'mark', value: mk });
      }
      if (diffs.length >= 1) {
        // Take subset of diffs on a single coherent target (1-2 conditions), minimal predicate set
        const byObj = {};
        for (const c of diffs) (byObj[c.obj] = byObj[c.obj] || []).push(c);
        for (const oid of Object.keys(byObj).sort()) {
          const g = byObj[oid].slice(0, 2);
          if (!g.every(c => condTrueIdx(st, c, spec) === false)) {
            found.push({ conditions: g, minSteps: d, source: 'visible_reachable_change' });
          }
        }
        if (diffs.length >= 2) {
          found.push({ conditions: [diffs[0], diffs[1]], minSteps: d, source: 'visible_pair_change' });
        }
      }
    }
    if (d >= limit) continue;
    for (const [a, ns] of stateTransitions(spec, s, s.closedBarriers || [])) {
      const kn = stateKey(ns);
      if (dist.has(kn)) continue;
      dist.set(kn, d + 1); states.set(kn, ns);
      q.push(ns);
    }
  }
  // Deduplicate by canonical condition string, keep shortest minSteps
  const map = new Map();
  for (const g of found) {
    const key = g.conditions.map(c => `${c.obj}.${c.attr}=${c.value}`).sort().join('&');
    if (!map.has(key) || map.get(key).minSteps > g.minSteps) map.set(key, g);
  }
  return [...map.values()].sort((a, b) => a.minSteps - b.minSteps || (a.conditions[0].obj < b.conditions[0].obj ? -1 : 1));
}

// Policy produces a raw action batch proposal (may include imperfect moves / extra tokens) OR rest.
function policyPropose(spec, st, session, policyKind) {
  const rng0 = session.rngState || 123456789;
  if (policyKind === 'never_act') {
    return { kind: 'idle', goal: null, batch: [], rationale: '永远停手基线：不提出任何目标', rngState: rng0 };
  }
  const cands = proposeCandidateGoals(spec, st, session.activeConds, 5, 3000);
  if (!cands.length) {
    return { kind: 'rest', goal: null, batch: [], rationale: '当前预算/视野内无可提出变化：允许无事可做', rngState: rng0 };
  }
  let r = nextRand(rng0);
  let idx = 0;
  if (policyKind === 'policy_novelty') {
    // Alternate preference: prefer targets on objects with fewer past contacts in session history
    const counts = {};
    for (const e of session.episodes) for (const s of e.worldSteps || []) {
      if (s.kind === 'paint' || s.kind === 'stamp') {
        const m = s.a.split(':'); counts[m[1]] = (counts[m[1]] || 0) + 1;
      }
    }
    cands.sort((a, b) => (counts[a.conditions[0].obj] || 0) - (counts[b.conditions[0].obj] || 0) || a.minSteps - b.minSteps);
    idx = Math.min(cands.length - 1, Math.floor(r.value * Math.min(2, cands.length)));
  } else {
    // policy_ref: pick shortest coherent goal; deterministic first with tiny seeded tie variation among equal minSteps
    const bestD = cands[0].minSteps;
    const ties = cands.filter(c => c.minSteps === bestD);
    idx = cands.indexOf(ties[Math.floor(r.value * ties.length)]);
  }
  const goal = cands[idx];
  // Reference proposer builds a natural imperfect batch of interactions for this goal WITHOUT pathfinding
  // (the executor A/B/C/D decides how to navigate/repair). Occasionally emits redundant direction words
  // (seeded, never per-object script) and may include a redundant already-satisfied paint on same object.
  const batch = [];
  let pRng = nextRand(r.value ? Math.floor(r.value * 1e9) >>> 0 : (r.state ^ 0x9e3779b9) >>> 0);
  for (const c of goal.conditions) {
    // Emit 0-2 redundant direction tokens (not chosen from object position — just random prior motor noise)
    const nNoise = Math.floor(pRng.value * 2.2);
    const pool = ['up', 'down', 'left', 'right'];
    for (let k = 0; k < nNoise; k++) {
      const rr = nextRand(pRng.state); pRng = { state: rr.state, value: rr.value };
      batch.push(pool[Math.floor(rr.value * 4)]);
    }
    batch.push(`${c.attr === 'color' ? 'paint' : 'stamp'}:${c.obj}:${c.value}`);
  }
  return {
    kind: 'work', goal: goal.conditions.map(c => Object.assign({}, c)), minStepsEstimate: goal.minSteps,
    batch, rngState: pRng.state,
    rationale: policyKind === 'policy_novelty' ? '参考政策（偏少接触对象）：从当前可达变化中选出' : '参考政策（最短可达）：从当前可见事实与可达变化组合选出',
  };
}

// Narrow session reducer for K0/K2/K3/K4 live stage. Pure JSON state; fixed logical tick cadence.
function createSession(spec, opts) {
  const o = opts || {};
  const seed = (o.seed >>> 0) || 20261225;
  return {
    coreVersion: CORE_VERSION,
    specId: spec.id || 'spec',
    spec: JSON.parse(JSON.stringify(spec)),
    world: initState(spec),
    activeConds: spec.conditions.map(c => Object.assign({}, c)),
    policyKind: o.policyKind || 'policy_ref',
    executorMethod: o.executorMethod || 'D',
    bodyMode: o.bodyMode || 'coherent',
    rngState: seed,
    seed,
    tick: 0,
    epoch: 1,
    queue: [],
    currentEpisodeId: null,
    episodes: [],
    nextEpisodeSeq: 1,
    status: 'idle', // idle | running | resting | cancelled | finished
    restTicks: 0,
    lastDecision: null,
    inbox: [],       // queued async replies {replyId, epoch, type, ...} applied via applyReply
    processedReplies: [],
    seenReplyIds: [],
    memoryLog: [],   // compact visible history facts (deletable)
    notice: null,
  };
}

function openEpisode(sess, proposal, causeFactRefs) {
  if (proposal.kind === 'work') sess.world.epSteps = 0;
  const id = 'ep-' + sess.nextEpisodeSeq++;
  const goalPred = proposal.goal || [];
  const ep = {
    episode_id: id, epoch: sess.epoch,
    cause_fact_refs: causeFactRefs || [],
    goal_predicates: goalPred.map(c => Object.assign({}, c)),
    goal_source: proposal.kind === 'work' ? 'policy_from_visible_reachable_change' : 'none',
    is_specified: false,
    attitude_basis: proposal.rationale || '',
    cost_budget: sess.spec.max_steps - sess.world.stepIdx,
    proposal: proposal.batch ? proposal.batch.slice() : [],
    plan: [],
    actions_taken: [], diffs: [], obstacles: [], rejections: [],
    next_decision: null, leftover: null, status: 'active',
    inference_note: null, // 事实与推断分离：内部动机推断不填
  };
  sess.episodes.push(ep);
  if (sess.episodes.length > MAX_LIVE_EPISODES) sess.episodes.splice(0, sess.episodes.length - MAX_LIVE_EPISODES);
  sess.episodeArchiveCount = (sess.episodeArchiveCount || 0) + 1;
  sess.currentEpisodeId = id;
  return ep;
}

function queueBatchForSession(sess, batch, method) {
  // Build executor plan ONCE from current visible world snapshot, then feed into queue as intent tokens;
  // execution happens step-by-step via reducer with gate re-verified against CURRENT world at apply time.
  const spec = sess.spec;
  let seq = [], flags = [];
  if (method === 'A') { seq = batch.slice(); flags = batch.map(() => false); }
  else if (method === 'B' || method === 'C') { const r = repairNavOnly(spec, batch); seq = r.actions; flags = r.flags; }
  else if (method === 'D') {
    for (const t of batch) {
      if (typeof t === 'string' && DIRS[t]) continue;
      if (t === 'stop' || t === 'cancel') { seq.push(t); flags.push(false); break; }
      seq.push(t); flags.push(false);
    }
  }
  sess.queue = seq.map((a, i) => ({ a, ins: flags[i] || false, tokenIndex: i, enqueuedEpoch: sess.epoch }));
}

// Advance session by exactly 1 logical tick. Frame-rate independent: caller advances fixed 1 logical tick per fixed dt.
function stepSession(sessIn) {
  const s = shallowSession(sessIn); // structural shallow copy; active nested objects cloned before write
  s.tick += 1;
  const spec = s.spec;

  // Apply inbox replies safely (epoch + dedupe)
  const inbox = s.inbox.slice(); s.inbox = [];
  for (const msg of inbox) applyReplyInPlace(s, msg);

  if (s.afterglow > 0) { s.afterglow -= 1; return s; }

  if (s.status === 'resting') {
    s.restTicks -= 1;
    if (s.restTicks <= 0) { s.status = 'idle'; s.notice = { text: '休息结束，重新观察环境', epoch: s.epoch, tick: s.tick }; }
    return s;
  }

  if (s.queue.length === 0) {
    if (s.currentEpisodeId) {
      const ei = s.episodes.findIndex(e => e.episode_id === s.currentEpisodeId);
      const ep = ei >= 0 ? Object.assign({}, s.episodes[ei]) : null;
      if (ep) s.episodes[ei] = ep;
      if (ep && ep.status === 'active') {
        ep.status = satConds(s.world, ep.goal_predicates, spec) ? 'completed' : 'exhausted_plan';
        ep.leftover = ep.status === 'completed' ? '无（世界判定达成）' : '未完成的条件保留在可见世界状态中';
        ep.next_decision = '进入下一次选择（先核对世界现状）';
        ep.goal_met_by_world = satConds(s.world, ep.goal_predicates, spec);
      }
      s.currentEpisodeId = null;
    }
    s.status = 'idle';
    if (s.tick < 4) return s; // brief observation beat at start
    // Choose next episode from visible facts + policy
    const proposal = policyPropose(spec, s.world, s, s.policyKind);
    s.rngState = proposal.rngState;
    s.lastDecision = { kind: proposal.kind, rationale: proposal.rationale, tick: s.tick, epoch: s.epoch };
    if (proposal.kind !== 'work') {
      s.restCount = (s.restCount || 0) + 1;
      s.lastRest = { tick: s.tick, kind: proposal.kind, rationale: proposal.rationale, epoch: s.epoch, worldGoalMet: satConds(s.world, s.activeConds, spec) };
      if (proposal.kind === 'rest') { s.status = 'resting'; s.restTicks = 24; }
      return s;
    }
    const ep = openEpisode(s, proposal, ['world_step=' + s.world.stepIdx, 'pos=' + s.world.pos.join(',')]);
    queueBatchForSession(s, proposal.batch, s.executorMethod);
    ep.plan = s.queue.map(q => q.a);
    s.status = 'running';
    return s;
  }

  let ep = null;
  if (s.currentEpisodeId) {
    const idx = s.episodes.findIndex(e => e.episode_id === s.currentEpisodeId);
    if (idx >= 0) { ep = Object.assign({}, s.episodes[idx], { rejections: (s.episodes[idx].rejections || []).slice(), obstacles: (s.episodes[idx].obstacles || []).slice(), diffs: (s.episodes[idx].diffs || []).slice(), actions_taken: (s.episodes[idx].actions_taken || []).slice() }); s.episodes[idx] = ep; }
  }
  // Per-episode world step budget check (never exceed max_steps world actions in one episode)
  if ((s.world.epSteps || 0) >= spec.max_steps) {
    if (ep) {
      ep.status = 'budget_exhausted';
      ep.goal_met_by_world = satConds(s.world, ep.goal_predicates, spec);
      ep.leftover = '本事项 10 步世界预算耗尽，未执行队列作废';
    }
    s.queue = []; s.currentEpisodeId = null; s.status = 'idle'; s.afterglow = 12; s.lastAfterglow = { episodeId: ep ? ep.episode_id : null, goalMet: false, conditions: ep ? ep.goal_predicates : [], tick: s.tick };
    return s;
  }

  // Peek queue head (do NOT pop D navigation sub-steps before interaction finishes)
  const item = s.queue[0];
  if (!item || item.enqueuedEpoch !== s.epoch || !ep || ep.status !== 'active' || ep.epoch !== s.epoch) {
    s.queue = [];
    if (ep && ep.status === 'active') {
      ep.status = 'preempted_epoch';
      ep.leftover = 'epoch 已变更，未执行计划作废；已发生世界结果保留';
      ep.next_decision = '按新 epoch 重新观察选择';
    }
    s.currentEpisodeId = null; s.status = 'idle';
    return s;
  }

  // Episode predicates satisfied -> hold / afterglow handled by policy (complete now)
  if (ep.goal_predicates.length && satConds(s.world, ep.goal_predicates, spec)) {
    ep.status = 'completed'; ep.goal_met_by_world = true;
    ep.leftover = '无'; ep.next_decision = '目标已达成，进入余韵观察';
    s.currentEpisodeId = null; s.queue = []; s.status = 'idle'; s.afterglow = 18; s.lastAfterglow = { episodeId: ep.episode_id, goalMet: true, conditions: ep.goal_predicates, tick: s.tick };
    return s;
  }

  const a = item.a;
  const info = parseLegalInteraction(a);
  const isPlainMove = typeof a === 'string' && !!DIRS[a];
  const isControl = a === 'stop' || a === 'cancel' || a === 'wait' || a === 'pause';

  if (s.executorMethod === 'D') {
    if (isPlainMove) { s.queue.shift(); return s; } // D ignores redundant direction words
    if (!isControl) {
      const chk = gateCheck(spec, s.world, a, ep.goal_predicates, false, s.world.epSteps);
      if (!chk.allow) {
        s.queue.shift(); recordLiveRejection(s, ep, a, chk.code, false); return s;
      }
      const o = spec.objects[objIndex(spec, info.oid)];
      const path = bfsGridPath(spec, s.world.closedBarriers, s.world.pos, o.pos);
      if (path === null || path.length + 1 > (spec.max_steps - (s.world.epSteps || 0))) {
        s.queue.shift(); recordLiveRejection(s, ep, a, path === null ? 'no_path' : 'budget_insufficient_for_path', false); return s;
      }
      if (path.length > 0) {
        applyActionLive(s, ep, path[0], true, 'nav_move'); // keep item at queue head until contact/reject
        return s;
      }
      const chk2 = gateCheck(spec, s.world, a, ep.goal_predicates, true, s.world.epSteps);
      s.queue.shift();
      if (!chk2.allow) { recordLiveRejection(s, ep, a, chk2.code, true); return s; }
      applyActionLive(s, ep, a, false, chk2.code);
      return s;
    }
  }

  s.queue.shift();
  if (s.executorMethod === 'C' && !isPlainMove) {
    const chk = gateCheck(spec, s.world, a, ep.goal_predicates, true, s.world.epSteps);
    if (!chk.allow) { recordLiveRejection(s, ep, a, chk.code, true); return s; }
  }
  applyActionLive(s, ep, a, item.ins, 'pass');
  return s;
}

function recordLiveRejection(s, ep, a, code, atContact) {
  ep.rejections.push({ token: a, reason: code, at_world_step: s.world.stepIdx, at_contact: !!atContact, tick: s.tick });
  ep.obstacles.push(`门控拒绝 ${a}（${code}）`);
  s.notice = { text: `门控拒绝 ${a}：${code}（未改变世界，扣 0 世界步）`, epoch: s.epoch, tick: s.tick, kind: 'gate_reject', action: a, reason: code };
}

function applyActionLive(s, ep, a, ins, gateCode) {
  const r = stepEnv(s.spec, s.world, a, ep.goal_predicates.length ? ep.goal_predicates : s.activeConds);
  s.world = r.st;
  s.world.epSteps = (s.world.epSteps || 0) + 1;
  const rec = {
    worldStep: s.world.stepIdx, a, kind: r.kind, outcome: r.outcome,
    posBefore: r.posBefore, posAfter: s.world.pos.slice(),
    attrsBefore: r.attrsBefore, attrsAfter: r.attrsAfter.slice(),
    delta: r.delta, goalMetAfter: r.goalMetAfter, note: r.note,
    ins: !!ins, gateCode: gateCode || 'pass', epoch: s.epoch, tick: s.tick,
    closedBarriers: s.world.closedBarriers.map(p => p.slice()),
  };
  ep.actions_taken.push(a);
  for (const d of r.delta) ep.diffs.push({ obj: d.obj, attr: d.attr, before: d.before, after: d.after, worldStep: s.world.stepIdx });
  if (r.outcome === 'blocked' || r.outcome === 'ineffective') ep.obstacles.push(`${a} → ${r.outcome}`);
  ep.last_world_step = rec;
  s.lastWorldStep = rec;
  s.memoryLog.push({ tick: s.tick, a, outcome: r.outcome, worldStep: s.world.stepIdx, epoch: s.epoch });
  if (r.outcome === 'cancelled') {
    ep.status = 'cancelled'; ep.goal_met_by_world = satConds(s.world, ep.goal_predicates, s.spec);
    ep.leftover = '取消时保留已发生世界差分，不回滚'; s.queue = []; s.currentEpisodeId = null;
  } else if (r.goalMetAfter || (ep.goal_predicates.length && satConds(s.world, ep.goal_predicates, s.spec))) {
    ep.status = 'completed'; ep.goal_met_by_world = true;
    ep.leftover = '无（世界判定达成）'; s.queue = []; s.currentEpisodeId = null;
  } else if (a === 'stop') {
    ep.status = 'voluntary_stop'; ep.goal_met_by_world = false;
    s.queue = []; s.currentEpisodeId = null;
  }
}

// External interventions: bump epoch where appropriate, never fake-rollback applied world diffs.
function preemptSession(sessIn, type, payload) {
  const s = shallowSession(sessIn);
  const spec = s.spec;
  const p = payload || {};
  s.tick += 0; // external event timestamped at current logical tick, does not advance world clock
  if (type === 'poke') {
    // User click on stage: interrupt current motion, record visible stimulus fact; policy decides next choice.
    s.epoch += 1; s.world.epoch = s.epoch;
    const dropped = s.queue.length; s.queue = [];
    const ep = s.episodes.find(e => e.episode_id === s.currentEpisodeId);
    if (ep && ep.status === 'active') {
      ep.status = 'interrupted_user'; ep.leftover = '用户点击打断：未执行动作已丢弃，世界已发生结果保留';
      ep.next_decision = '把用户触点作为新可见事实重新选择（可继续/换事/休息）';
    }
    s.currentEpisodeId = null;
    s.notice = { text: `首次点击打断（epoch→${s.epoch}）：丢弃 ${dropped} 个未执行计划动作，世界属性不回滚`, epoch: s.epoch, tick: s.tick, kind: 'user_poke' };
    s.lastIntervention = { type: 'poke', tick: s.tick, epoch: s.epoch, cell: p.cell || null, dropped };
    // Force next tick to re-choose from current visible facts immediately
    if (s.status === 'running') s.status = 'idle';
    return s;
  }
  if (type === 'second_click_or_env') {
    // Second click: toggle barrier environment at given cell (or provided target) -> real path/cost consequence
    const cell = p.cell || findBarrierToggleCell(spec, s.world);
    if (cell) {
      const cb = s.world.closedBarriers.slice();
      const idx = cb.findIndex(q => q[0] === cell[0] && q[1] === cell[1]);
      if (idx >= 0) cb.splice(idx, 1); else cb.push([cell[0], cell[1]]);
      s.world.closedBarriers = cb;
      s.epoch += 1; s.world.epoch = s.epoch;
      const dropped = s.queue.length; s.queue = [];
      const ep = s.episodes.find(e => e.episode_id === s.currentEpisodeId);
      if (ep && ep.status === 'active') { ep.status = 'env_changed_epoch'; ep.leftover = '隔板环境改变导致 epoch 变更，旧计划作废'; }
      s.currentEpisodeId = null;
      s.status = 'idle';
      s.notice = { text: `第二次点击改变环境：隔板 (${cell[0]},${cell[1]}) ${idx >= 0 ? '打开' : '关闭'}，epoch→${s.epoch}，丢弃 ${dropped} 个旧计划动作`, epoch: s.epoch, tick: s.tick, kind: 'env_change' };
      s.lastIntervention = { type: 'second_click_or_env', tick: s.tick, epoch: s.epoch, cell: cell.slice() };
    }
    return s;
  }
  if (type === 'cancel_episode') {
    // Contact-pre-tick cancel or mid-run cancel: bump epoch, drop queue, mark episode cancelled, NO rollback of applied diffs.
    const attrsBefore = s.world.attrs.slice();
    s.epoch += 1; s.world.epoch = s.epoch;
    const dropped = s.queue.length; s.queue = [];
    const ep = s.episodes.find(e => e.episode_id === s.currentEpisodeId);
    if (ep && ep.status === 'active') {
      ep.status = 'cancelled'; ep.leftover = '主动取消：未执行队列作废，已发生差分保留不回滚';
      ep.goal_met_by_world = satConds(s.world, ep.goal_predicates, spec);
    }
    s.currentEpisodeId = null; s.status = 'cancelled';
    s.inbox.push({ replyId: p.replyId || ('cancel-ack-' + s.tick), epoch: s.epoch, kind: 'success_receipt_stale_test' });
    s.notice = { text: `用户取消当前事项（epoch→${s.epoch}）：未执行队列 ${dropped} 项作废，世界属性保持不变`, epoch: s.epoch, tick: s.tick, kind: 'user_cancel' };
    s.lastIntervention = { type: 'cancel_episode', tick: s.tick, epoch: s.epoch, attrsBefore: attrsBefore.slice() };
    return s;
  }
  if (type === 'double_undo_then_stale') {
    // Stress challenge 3: two consecutive undos + stale success receipt
    s.epoch += 1; s.world.epoch = s.epoch;
    s.queue = [];
    s.inbox.push({ replyId: 'undo-1-' + s.tick, epoch: s.epoch, kind: 'undo_marker' });
    return s;
  }
  if (type === 'inject_duplicate_reply') {
    const rid = p.replyId || ('dup-fixed-' + (s.seed || 1));
    s.inbox.push({ replyId: rid, epoch: s.epoch, kind: p.kind || 'external_paint_success', obj: p.obj || 'A', attr: p.attr || 'color', value: p.value || 'blue' });
    s.inbox.push({ replyId: rid, epoch: s.epoch, kind: p.kind || 'external_paint_success', obj: p.obj || 'A', attr: p.attr || 'color', value: p.value || 'blue' });
    return s;
  }
  if (type === 'inject_stale_reply') {
    s.inbox.push({ replyId: 'stale-' + s.tick + '-' + s.epoch, epoch: Math.max(0, s.epoch - 1), kind: 'external_paint_success', obj: p.obj || 'A', attr: p.attr || 'color', value: p.value || 'blue' });
    return s;
  }
  if (type === 'inject_wrong_attention') {
    // Stress challenge 1: force attention to wrong object for a while without changing world
    s.forcedAttention = { obj: p.obj || null, untilTick: s.tick + (p.ticks || 90) };
    return s;
  }
  if (type === 'reset_history') {
    // Reset synthetic session completely to initial world and fresh ledger
    return createSession(s.spec, { seed: s.seed, policyKind: s.policyKind, executorMethod: s.executorMethod, bodyMode: s.bodyMode });
  }
  return s;
}

function findBarrierToggleCell(spec, st) {
  // Choose a deterministic non-wall, non-object, non-agent cell (middle corridor) that can actually block paths
  const used = new Set(spec.objects.map(o => o.pos[0] + ',' + o.pos[1]));
  used.add(st.pos[0] + ',' + st.pos[1]);
  for (const w of spec.walls) used.add(w[0] + ',' + w[1]);
  const cand = [[2, 1], [2, 2], [2, 3], [1, 2], [3, 2]];
  for (const c of cand) {
    if (!used.has(c[0] + ',' + c[1])) return c;
  }
  return null;
}

function applyReplyInPlace(s, msg) {
  if (s.seenReplyIds.includes(msg.replyId)) {
    s.processedReplies.push({ replyId: msg.replyId, result: 'duplicate_discarded', msgEpoch: msg.epoch, curEpoch: s.epoch });
    return false;
  }
  s.seenReplyIds.push(msg.replyId);
  if (msg.epoch !== s.epoch) {
    s.processedReplies.push({ replyId: msg.replyId, result: 'stale_epoch_discarded', msgEpoch: msg.epoch, curEpoch: s.epoch });
    return false;
  }
  if (msg.kind === 'external_paint_success') {
    // Simulated late external success packet: only applied if epoch matches AND target cell reachable? Treat as external world write only if epoch valid and not cancelled by newer epoch
    const k = objIndex(s.spec, msg.obj);
    if (k >= 0) {
      const off = msg.attr === 'color' ? 2 * k : 2 * k + 1;
      s.world.attrs[off] = msg.attr === 'color' ? COLORS.indexOf(msg.value) : Number(msg.value);
    }
    s.processedReplies.push({ replyId: msg.replyId, result: 'applied_valid_epoch', msgEpoch: msg.epoch, curEpoch: s.epoch });
    return true;
  }
  s.processedReplies.push({ replyId: msg.replyId, result: 'ack_ignored_no_world_effect', msgEpoch: msg.epoch, curEpoch: s.epoch });
  return false;
}

// Narrow interface contract (K3): choose / propose / plan / apply / observe / present
const NARROW_CONTRACT = {
  version: 'h08-narrow-v1',
  stages: {
    choose: { writer: 'policy (Dot adapter / reference policy)', fields: { preference: 'array<workstation_id>|null', rest: 'bool', unknown: 'bool', probabilities: 'array<number>|null (sum=1, [0,1])', sample_rand: 'number|null [0,1) 抽样随机数' }, null_rule: 'probabilities 为 null 时用参考规则并标 reference_rule；休息概率单列，不把休息当漏答' },
    propose: { writer: 'proposer (模型提案 / 参考提议器)', fields: { goal_predicates: 'array<{obj,attr,value}>|null', expected_delta: 'array<{obj,attr,from,to}>|null 可检验期望，非结果承诺' }, null_rule: '无目标时 goal_predicates=[] 且进入 rest/idle，禁止编造' },
    plan: { writer: 'planner (执行器 A-D 内部规划)', fields: { actions: 'array<string>', predicted_steps: 'array<{a, expected_pos, expected_delta}>|null', source: 'string' }, null_rule: 'D 只从已提议合法交互找路，不补未提议交互' },
    apply: { writer: 'environment only (唯一裁定者)', fields: { before: 'world snapshot', action: 'string', epoch: 'int' }, null_rule: 'epoch 不匹配则拒绝执行并返回 stale_epoch' },
    observe: { writer: 'environment receipt (只读事实)', fields: { outcome: 'moved|blocked|changed|unchanged|ineffective|invalid_action|stopped|cancelled|waited', actual_delta: 'array<{obj,attr,before,after}>', pos_after: '[x,y]', goal_met: 'bool (由环境算)' }, null_rule: 'actual_delta 空数组表示无属性改变，未知留 null' },
    present: { writer: 'presentation layer (只读 observe/plan/expectation，不可改世界)', fields: { gaze_target: '[x,y]|null', hand_target: '[x,y]|null', phase: 'approach|prepare|contact|hold|hesitate|withdraw|rest', effort: 'number [0,1]', surprise: 'number [0,1] 预期与实际差', progress: 'number [0,1]', velocity: 'number' }, null_rule: 'gaze_target 为 null 时看向当前身体朝向前方' },
  },
};

const api = {
  CORE_VERSION, COLORS, DIRS, BFS_MOVES, NARROW_CONTRACT,
  parseLegalInteraction, objIndex, initState, satConds, condsMetCount, condTrueIdx,
  cellBlocked, movePos, bfsGridPath, stepEnv, repairNavOnly, gateCheck,
  plannerBFS, simulateBatch, isObjLocked, isTaskComplete, nonGoalDiffCount, nextRand, proposeCandidateGoals, policyPropose,
  createSession, stepSession, preemptSession, applyReplyInPlace, findBarrierToggleCell,
};

if (typeof module !== 'undefined' && module.exports) module.exports = api;
else root.H08Core = api;
})(typeof window !== 'undefined' ? window : globalThis);
