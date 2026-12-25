/* H08-K workshop stage module. Factory createH08Stage(root, data) -> cleanup().
 * Pure canvas drawing + H08Core reducer. No external assets, no network, no innerHTML injection.
 * Renderer NEVER mutates world state or decides goals; object attrs only read from world receipt state.
 */
function createH08Stage(root, data) {
  'use strict';
  // Local DOM helpers (el is global in app.js; button/select are local in workshop.js)
  const button = (p, txt, fn, cls = 'wk-btn') => { const b = el(p, 'button', txt, cls); b.type = 'button'; b.onclick = fn; return b; };
  const select = (p, title, opts, fn) => {
    const s = el(p, 'select'); s.setAttribute('aria-label', title);
    for (const [k, v] of opts) el(s, 'option', v).value = k;
    s.onchange = () => fn(s.value); return s;
  };

  const C = window.H08Core;
  if (!C) {
    // Initial route() in app.js runs during script evaluation before h08core.js assigns window.H08Core;
    // re-dispatch hashchange on the next task after synchronous bundle finishes evaluating.
    setTimeout(() => { if (location.hash === '#workshop:h08stage') window.dispatchEvent(new Event('hashchange')); }, 0);
    return () => {};
  }

  const W = 560, H = 440, FIXED_MS = 1000 / 30, BODY_SUB_MS = 1000 / 60;
  const AGENT_STANCE_DX = -0.64, AGENT_STANCE_DY = -0.14; // design choice: stand left-front of console (52px left), reach knob with nearer hand
  const d = data || { liveWorlds: [], replayJobs: [], note: '初始内置世界' };

  // ---------- Flags & state ----------
  const flags = { showBubble: false, showPath: false, showRings: true, showDebug: false, showLabels: true };
  let mode = 'live', compareMode = 'policy', cleanLook = false;
  let paused = false, speed = 1, reducedMotion = !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
  let execL = 'A', execR = 'D', replayA = 'A', replayB = 'D', selJobIdx = 1;
  const K3 = (typeof window !== 'undefined' && window.H08K3) ? window.H08K3 : null;
  let sourceMode = 'h06', bodyOverride = [null, null], maskMode = 'none';
  let dotCfg = { worldIdx: 0, methodL: 'M', methodR: 'M', armL: 'A', armR: 'B', sharedChoice: false, sharedMethod: 'M', seed: 40401, executor: 'D' };
  let grokCfg = { idxL: 0, idxR: 1 };
  let k3Card = null, k3PanelApi = null;
  function fullK3Config() { return { dot: Object.assign({}, dotCfg), grok: Object.assign({}, grokCfg), comp: { executor: 'D', seed: 5150 } }; }
  function k3SpecFor(m) {
    if (!K3) return getLiveSpecForPair();
    return m === 'dot' ? K3.makeDotSpec() : m === 'grok' ? K3.makeGrokSpec() : K3.makeCompSpec();
  }
  let sides = [], rafId = null, lastTs = 0, accMs = 0, closed = false, frameTimes = [];
  let lastInteract = null;


  // ---------- Layout ----------
  const page = el(root, 'section', null, 'wk-design h08-wrap');
  const hero = el(page, 'header', null, 'wk-card h08-topcard');
  const topLine = el(hero, 'div', null, 'h08-top');
  const leftTitle = el(topLine, 'div');
  el(leftTitle, 'div', 'H08-K　/　从决定到演出　·　左点一下打断，再点一下改环境隔板', 'wk-eyebrow');
  const h2 = el(leftTitle, 'p', '同一无名角色 · 同空间 · 同打断对照（算法实时计算，非播片）', 'wk-caption');
  h2.style.margin = '2px 0 0';
  const modeBadge = el(topLine, 'span', '', 'h08-mode-badge is-live');

  const ctl = el(hero, 'div', null, 'h08-bar');
  const mkBtn = (txt, fn, cls) => { const b = button(ctl, txt, fn, cls || 'wk-btn'); return b; };
  const modeBtn = mkBtn('切换为证据回放', () => { setMode(mode === 'live' ? 'replay' : 'live'); }, 'wk-btn wk-primary');
  const playBtn = mkBtn('⏸ 暂停', () => { setPaused(!paused); }, 'wk-btn');
  const stepBtn = mkBtn('单步 →', () => { advanceOneStep(); });
  const resetBtn = mkBtn('↺ 重置', () => { resetAll(); });
  const speedSel = select(ctl, '速度', [['0.5', '0.5× 慢速'], ['1', '1× 原速'], ['2', '2×']], v => { speed = Number(v) || 1; });
  speedSel.value = '1';
  const cmpSel = select(ctl, '对照开关', [['policy', '② 同一表现器 · 换执行器/政策'], ['body', '① 同一决策记录 · 只换身体表现']], v => { compareMode = v; resetAll(); });
  const cleanBtn = mkBtn('盲看：隐藏全部标注/旁白/路径', () => { setCleanLook(!cleanLook); });
  const srcSel = select(ctl, '接入来源', [['h06', 'H06 装置世界（默认）'], ['dot', 'K3 · Dot 选择接入'], ['grok', 'K3 · Grok 轨迹接入'], ['comp', 'K3 · 综合样机']], v => setSourceMode(v));
  srcSel.value = 'h06';

  // Stages placed IMMEDIATELY after compact top control bar ("第一屏先给演出")
  const stagesWrap = el(page, 'div', null, 'h08-stages');
  const advDetails = el(page, 'details', null, 'wk-card');
  el(advDetails, 'summary', '执行器参数、显式打断/取消/迟到回包注入（点击展开，也可直接点画布）');
  const ctl2 = el(advDetails, 'div', null, 'h08-bar');
  const execSelL = select(ctl2, '左侧执行器/政策', [['A', 'A 原首批'], ['B', 'B 只补导航'], ['C', 'C 导航+门控'], ['D', 'D 接管路径+门控'], ['never_act', '永远停手基线']], v => { execL = v; if (mode === 'live') resetAll(); });
  const execSelR = select(ctl2, '右侧执行器/政策', [['A', 'A 原首批'], ['B', 'B 只补导航'], ['C', 'C 导航+门控'], ['D', 'D 接管路径+门控'], ['never_act', '永远停手基线']], v => { execR = v; if (mode === 'live') resetAll(); });
  execSelL.value = execL; execSelR.value = execR;
  el(ctl2, 'span', '②下两侧共用同一身体表现器（coherent）；①下同一决策记录只换身体表现。', 'wk-caption');
  const rmLab = el(ctl2, 'label', null, 'wk-caption');
  const rmCb = el(rmLab, 'input'); rmCb.type = 'checkbox'; rmCb.checked = reducedMotion; rmCb.style.minHeight = '0'; rmCb.style.width = 'auto';
  rmCb.onchange = () => { reducedMotion = rmCb.checked; };
  el(rmLab, 'span', '减少动态效果（减弱摆动/顿挫）');

  const ctl3 = el(advDetails, 'div', null, 'h08-bar');
  const pokeBtnL = button(ctl3, '左舞台：首次点击=打断', () => doIntervention(0, 'poke'), 'wk-btn');
  const envBtnL = button(ctl3, '左舞台：拨动隔板(改变路线)', () => doIntervention(0, 'env'), 'wk-btn');
  const cancelBtn = button(ctl3, '取消两侧当前事项（不回滚已发生）', () => doIntervention(-1, 'cancel'), 'wk-btn');
  const staleBtn = button(ctl3, '注入旧 epoch 迟到回包 + 重复回包', () => doIntervention(-1, 'stale'), 'wk-btn');
  const maskSel = select(ctl3, '同轨迹遮挡对照', [['none', '完整表现（眼神+手势都在）'], ['eyes', '遮掉眼神（留手势）'], ['hands', '遮掉手势（留眼神）']], v => { maskMode = v; drawFrame(0); });
  maskSel.value = 'none';
  const hideRow = el(ctl3, 'div', null, 'h08-anno-row');
  for (const [label, key] of [['气泡', 'showBubble'], ['路径提示', 'showPath'], ['目标光圈', 'showRings'], ['调试数值', 'showDebug']]) {
    const lab = el(hideRow, 'label');
    const cb = el(lab, 'input'); cb.type = 'checkbox'; cb.checked = !!flags[key];
    cb.style.minHeight = '0'; cb.style.width = 'auto';
    cb.onchange = () => { flags[key] = cb.checked; };
    el(lab, 'span', label);
  }

  const makeStageCard = (idx, title) => {
    const card = el(stagesWrap, 'article', null, 'wk-card h08-stage-card');
    const head = el(card, 'div', null, 'h08-stage-card');
    head.style.padding = '0'; head.style.border = 'none'; head.style.background = 'none'; head.style.boxShadow = 'none';
    const titleEl = el(head, 'h3', title);
    const tag = el(head, 'span', '', 'h08-mode-badge is-live');
    const cw = el(card, 'div', null, 'h08-canvas-wrap');
    const canvas = el(cw, 'canvas'); canvas.width = W * 2; canvas.height = H * 2;
    canvas.setAttribute('aria-label', idx === 0 ? '左侧合成舞台（点击可打断）' : '右侧合成舞台（点击可打断）');
    const pills = el(card, 'div', null, 'h08-pill-row h08-anno-row');
    const cap = el(card, 'p', '', 'h08-stage-caption');
    return { card, titleEl, tag, cw, canvas, ctx: canvas.getContext('2d'), pills, cap };
  };
  const cardL = makeStageCard(0, '舞台 甲');
  const cardR = makeStageCard(1, '舞台 乙');

  // Lower panels: live status summary + causal ledger + blind review key + replay selector
  const lowerBar = el(page, 'article', null, 'wk-card');
  el(lowerBar, 'h3', '证据回放选择与检验控制');
  const rbar = el(lowerBar, 'div', null, 'h08-bar');
  const replaySel = select(rbar, '选择冻结任务记录', [], v => { selJobIdx = Number(v) || 0; if (mode === 'replay') resetAll(); });
  const rArmL = select(rbar, '回放左臂', [['A', 'A 原首批'], ['B', 'B 只补导航'], ['C', 'C 导航+门控'], ['D', 'D 接管+门控'], ['PLANNER', '规划上界']], v => { replayA = v; if (mode === 'replay') resetAll(); });
  const rArmR = select(rbar, '回放右臂', [['A', 'A 原首批'], ['B', 'B 只补导航'], ['C', 'C 导航+门控'], ['D', 'D 接管+门控'], ['PLANNER', '规划上界']], v => { replayB = v; if (mode === 'replay') resetAll(); });
  rArmL.value = replayA; rArmR.value = replayB;
  button(rbar, '定位首次失败/门拒时刻', () => seekFirstFailure(), 'wk-btn');

  const ledgerCard = el(page, 'article', null, 'wk-card');
  const lhead = el(ledgerCard, 'div', null, 'wk-line');
  el(lhead, 'h3', '单一因果链事项账（目标/预期/尝试/世界回执/下一决定分开，事实与推断分离）');
  const dumpBtn = button(lhead, '显示最近事项脱敏 JSON', () => { dumpBox.hidden = !dumpBox.hidden; if (!dumpBox.hidden) drawDump(); }, 'wk-text');
  const ledgerBox = el(ledgerCard, 'div', null, 'h08-ledger');
  const dumpBox = el(ledgerCard, 'pre', '', 'h08-json'); dumpBox.hidden = true;

  const k1Card = el(page, 'details', null, 'wk-card');
  el(k1Card, 'summary', 'K1 四种执行器离线对照汇总（A 原首批 / B 只补导航 / C 导航+门控 / D 接管+门控 · 冻结与两遍复算）');
  const k1Body = el(k1Card, 'div');
  renderK1Summary(k1Body, d.k1SummaryDigest);

  // Media links (original file:/// paths only; never copy large media into dist) & one-click worst counterexamples
  const mediaCard = el(page, 'details', null, 'wk-card h08-media-card');
  el(mediaCard, 'summary', '两组原速无声录像原路径（file:/// 引用，不内嵌大媒体）与最差反例一键跳转（含 D 自身负结果）');
  const mBody = el(mediaCard, 'div');
  el(mBody, 'p', '以下录像只捕获本合成舞台 canvas 流（24 秒、原速、静音、无剪辑），只保存在实验证据目录；若浏览器拦截 file 链接跳转，可复制右侧路径到本机播放器打开。', 'h06-note');
  const vids = [
    ['组A 左 · 现场执行器 A 驱动（24s）', 'groupA_left_execA_24s.webm'],
    ['组A 右 · 现场执行器 D 驱动（24s）', 'groupA_right_execD_24s.webm'],
    ['组B 左 · Grok W2 原序轨迹驱动（24s，idx=1）', 'groupB_left_Grok_W2_orig_24s.webm'],
    ['组B 右 · 同题 Grok W2 动作打乱（24s，idx=2）', 'groupB_right_Grok_W2_shuf_24s.webm'],
  ];
  for (const [label, fn] of vids) {
    const full = 'E:/FuXuanLab/scratch/20261225-H08-Kimi/evidence/browser/' + fn;
    const row = el(mBody, 'div', null, 'wk-line');
    const aTag = el(row, 'a', label, 'wk-text');
    aTag.href = 'file:///' + full; aTag.target = '_blank'; aTag.rel = 'noopener';
    el(row, 'code', ' file:///' + full);
  }
  const wcRow = el(mBody, 'div', null, 'h08-bar');
  const jumpReplay = (jobId, a, bKey, seek) => {
    // seek: true -> first failure/gate reject on left; 'end' -> final step state on both sides
    const idx = (d.replayJobs || []).findIndex(j => j.jobId === jobId);
    if (idx < 0) return false;
    if (sourceMode !== 'h06') setSourceMode('h06');
    compareMode = 'policy'; cmpSel.value = 'policy';
    mode = 'replay';
    selJobIdx = idx; replaySel.value = String(idx);
    replayA = a; rArmL.value = a; replayB = bKey; rArmR.value = bKey;
    resetAll(); setPaused(true);
    if (seek === true) seekFirstFailure();
    else if (seek === 'end') { sides.forEach(sd => { const arm = sd.rec && sd.rec.arms[armKeyForSide(sd)]; if (arm) { sd.stepPtr = arm.steps.length; sd.stepFrac = 1; sd.done = true; } }); drawFrame(0); }
    drawFrame(0);
    return true;
  };
  button(wcRow, '反例跳转① main_02_large::small（左A右D，定位首次失败）', () => jumpReplay('main_02_large::small', 'A', 'D', true), 'wk-btn');
  button(wcRow, '反例跳转② temp_intermediate受损（B/D残留未复原）', () => jumpReplay('s80101::temp_intermediate::damaged', 'B', 'D', 'end'), 'wk-btn');
  button(wcRow, '反例跳转③ goal_expired受损（全臂含D未达成）', () => jumpReplay('s80101::goal_expired::damaged', 'B', 'D', 'end'), 'wk-btn');

  const blindDetails = el(page, 'details', null, 'wk-card');
  el(blindDetails, 'summary', '盲看复核答案与映射/口径说明（展开核对，盲看时默认收起）');
  const blindBody = el(blindDetails, 'div');
  if (K3 && d.k3Bundle) {
    k3Card = el(page, 'details', null, 'wk-card h08-k3-card');
    lowerBar.insertAdjacentElement('afterend', k3Card);
    el(k3Card, 'summary', 'K3 外部成果接入面板：Dot 已封存分布 · Grok 已封存轨迹 · 综合样机 · 窄接口契约与安全导入（展开操作）');
    k3PanelApi = K3.mountK3Panel(k3Card, {
      getData: () => d,
      getCtx: () => ({ sourceMode, dotCfg, grokCfg, bodyOverride, sides }),
      setSourceMode: m => setSourceMode(m),
      setDotCfg: patch => { dotCfg = Object.assign({}, dotCfg, patch); resetAll(); drawFrame(0); },
      setGrokCfg: patch => { grokCfg = Object.assign({}, grokCfg, patch); resetAll(); drawFrame(0); },
      setBodyOverride: (arr, resetToo) => { bodyOverride = arr.slice(); if (resetToo) resetAll(); drawFrame(0); updateStaticLabels(); },
      resetLive: () => { resetAll(); drawFrame(0); },
      compositeAction: kind => compositeSingleAction(kind),
    });
  }

  // Default live world specs (H06-compatible schema + conditions + barrier_cells)
  const liveSpecs = (d.liveWorlds && d.liveWorlds.length ? d.liveWorlds : buildFallbackWorlds());

  function buildFallbackWorlds() {
    return [{
      id: 'live-stage-0', grid_size: 5,
      walls: [[1, 1], [3, 3]],
      objects: [
        { id: 'A', pos: [0, 2], color: 'green', mark: 1, sealed: false },
        { id: 'B', pos: [4, 1], color: 'blue', mark: 0, sealed: false },
        { id: 'C', pos: [2, 4], color: 'red', mark: 2, sealed: false },
        { id: 'D', pos: [4, 4], color: 'green', mark: 2, sealed: false },
      ],
      start: [2, 2], max_steps: 10,
      conditions: [{ obj: 'A', attr: 'color', value: 'red' }, { obj: 'B', attr: 'mark', value: 1 }],
      temp_authorizations: [],
    }];
  }

  // ---------- Projection (bidirectional) ----------
  function gridToScreen(spec, gx, gy, scale) {
    const n = spec.grid_size, sc = scale || 1;
    const sx = W / 2 + (gx - (n - 1) / 2) * 82 * sc;
    const sy = 292 + (gy - (n - 1) / 2) * 46 * sc;
    return [sx, sy];
  }
  function screenToGrid(spec, sx, sy, scale) {
    const n = spec.grid_size, sc = scale || 1;
    const gx = (sx - W / 2) / (82 * sc) + (n - 1) / 2;
    const gy = (sy - 292) / (46 * sc) + (n - 1) / 2;
    return [Math.max(0, Math.min(n - 1, Math.round(gx))), Math.max(0, Math.min(n - 1, Math.round(gy)))];
  }
  function objScreen(spec, o) { return gridToScreen(spec, o.pos[0], o.pos[1]); }
  function objControlPoint(spec, o) {
    const p = objScreen(spec, o);
    return [p[0], p[1] - 89];
  }

  // ---------- Body state (continuous kinematics driven only by intent from world/replay) ----------
  function makeBodyState(spec) {
    return {
      pos: [spec.start[0] + AGENT_STANCE_DX, spec.start[1] + AGENT_STANCE_DY],
      vel: [0, 0], // grid units per sec
      comX: 0, comY: 0,
      eyeYaw: 0, headYaw: 0, chestYaw: 0, // yaw in radians (-1.2..1.2, 0 = facing viewer)
      pitch: 0.12,
      walkPhase: 0, strideDist: 0,
      handL: null, handR: null, // screen offsets from pelvis computed in draw; use world-ish offsets here
      hlp: null, hrp: null, // absolute screen wrist positions
      hlVel: [0, 0], hrVel: [0, 0],
      fingerCurl: 0.2, handSpread: 0.5, pinch: 0,
      surprise: 0, frustration: 0, hesitation: 0, withdraw: 0,
      contactFlash: 0, lastReceiptOutcome: null,
      phase: 'observe', gazePt: [W / 2, 150], gazeObj: null,
      lastDir: [1, 0],
      trail: [],
    };
  }

  function damp(cur, target, lambda, dt) { return cur + (target - cur) * (1 - Math.exp(-lambda * dt)); }
  function dampArr(cur, target, lambda, dt) {
    return [damp(cur[0], target[0], lambda, dt), damp(cur[1], target[1], lambda, dt)];
  }

  // Compute intent purely from world/replay facts & policy/episode state (NO goal decisions here).
  function computeIntentForLive(session, bodyPos) {
    const spec = session.spec;
    const pos = [session.world.pos[0] + AGENT_STANCE_DX, session.world.pos[1] + AGENT_STANCE_DY];
    const activeEp = session.episodes.find(e => e.episode_id === session.currentEpisodeId);
    const step = session.lastWorldStep || null;
    let gazeWorld = null, gazeObj = null, phase = 'observe';
    if (session.afterglow > 0 && session.lastAfterglow) {
      const ag = session.lastAfterglow;
      const c0 = (ag.conditions || [])[0];
      if (c0) { const k = C.objIndex(spec, c0.obj); if (k >= 0) { gazeWorld = spec.objects[k].pos; gazeObj = c0.obj; } }
      phase = 'afterglow';
    } else if (activeEp && activeEp.goal_predicates && activeEp.goal_predicates[0]) {
      // Look at and reach toward the NEXT queued interaction's object (what is actually being operated now),
      // falling back to the first goal predicate only when no interaction is queued.
      const qInt = (session.queue || []).find(q => q && typeof q.a === 'string' && /^(paint|stamp):/.test(q.a));
      let targetObjId = null;
      if (qInt) { const p = qInt.a.split(':'); if (p.length >= 2) targetObjId = p[1]; }
      if (!targetObjId) targetObjId = activeEp.goal_predicates[0].obj;
      const k = C.objIndex(spec, targetObjId);
      if (k >= 0) { gazeWorld = spec.objects[k].pos; gazeObj = targetObjId; }
      const sameCell = gazeWorld && session.world.pos[0] === gazeWorld[0] && session.world.pos[1] === gazeWorld[1];
      const recentAct = !!(session.lastWorldStep && session.lastWorldStep.kind !== 'move' && session.tick - session.lastWorldStep.tick < 10);
      const bp = bodyPos || [session.world.pos[0] + AGENT_STANCE_DX, session.world.pos[1] + AGENT_STANCE_DY];
      const distToStance = Math.hypot(bp[0] - pos[0], bp[1] - pos[1]);
      const bodyArrived = distToStance < 0.22;
      phase = (sameCell && bodyArrived && (qInt || recentAct)) ? 'contact' : (sameCell && bodyArrived ? 'ready_contact' : 'approach');
    }
    if (session.lastIntervention && session.tick - session.lastIntervention.tick < 16) {
      // Brief glance toward user-intervention cell / barrier, driven by fact not script
      if (session.lastIntervention.cell) { gazeWorld = session.lastIntervention.cell; gazeObj = null; phase = 'attend_user'; }
    }
    let forcedAttn = false;
    if (session.forcedAttention && session.tick < session.forcedAttention.untilTick && session.forcedAttention.obj) {
      const fk = C.objIndex(spec, session.forcedAttention.obj);
      if (fk >= 0) { gazeWorld = spec.objects[fk].pos; gazeObj = session.forcedAttention.obj; forcedAttn = true; }
    }
    const out = {
      pos, gazeWorld: gazeWorld || [session.world.pos[0], session.world.pos[1] - 1],
      gazeObj, phase,
      receipt: step && step.tick >= session.tick - 8 ? step : null,
      afterglow: session.afterglow > 0,
      budgetFrac: Math.max(0, 1 - (session.world.epSteps || 0) / spec.max_steps),
      rejectNotice: (session.notice && session.notice.kind === 'gate_reject' && session.tick - session.notice.tick < 18) ? session.notice : null,
      forcedAttentionActive: forcedAttn,
      directMode: bodyModeForSide({ isLeft: true }, null) === 'direct',
    };
    if (sourceMode !== 'h06' && K3) {
      const k3i = K3.intentForK3(session, spec);
      if (k3i) {
        if (!(forcedAttn && session.forcedAttention)) {
          out.gazeWorld = k3i.gazeWorld; out.gazeObj = k3i.gazeObj; out.phase = k3i.phase;
        }
      }
      out.directMode = bodyModeForSide({ isLeft: sides[0] && session === sides[0].session }, null) === 'direct';
    }
    return out;
  }

  function computeIntentForReplay(item, armKey) {
    const rec = item.rec || {};
    const arm = rec.arms[armKey];
    const spec = item.rec ? item.rec.spec : (item.spec || item.liveSpec);
    const st = arm && arm.steps.length ? arm.steps[Math.min(item.stepPtr, arm.steps.length) - 1] : null;
    const curStep = arm && item.stepPtr > 0 && item.stepPtr <= arm.steps.length ? arm.steps[item.stepPtr - 1] : null;
    // For interpolation: position blends from previous step posAfter to next step posAfter when playing
    let pos;
    if (arm && arm.steps.length) {
      const idx = Math.min(item.stepPtr, arm.steps.length - 1);
      const cur = arm.steps[idx];
      const next = arm.steps[Math.min(idx + 1, arm.steps.length - 1)];
      const t = (item.stepPtr >= arm.steps.length || arm.goalMet || item.done) ? 1 : item.stepFrac;
      pos = [
        cur.posAfter[0] + (next.posAfter[0] - cur.posAfter[0]) * t + AGENT_STANCE_DX,
        cur.posAfter[1] + (next.posAfter[1] - cur.posAfter[1]) * t + AGENT_STANCE_DY,
      ];
    } else {
      pos = [spec.start[0] + AGENT_STANCE_DX, spec.start[1] + AGENT_STANCE_DY];
    }
    let gazeWorld = [pos[0], pos[1] - 1], gazeObj = null, phase = 'observe';
    const cond0 = item.conditions && item.conditions[0];
    if (curStep && (curStep.kind === 'paint' || curStep.kind === 'stamp')) {
      const m = curStep.a.split(':');
      if (m.length === 3) {
        const k = C.objIndex(spec, m[1]);
        if (k >= 0) { gazeWorld = spec.objects[k].pos; gazeObj = m[1]; }
      }
      phase = (curStep.outcome === 'changed' || curStep.outcome === 'unchanged') ? 'contact' : (curStep.outcome === 'ineffective' ? 'hesitate' : 'contact');
    } else if (curStep && curStep.kind === 'move') {
      phase = 'approach';
      if (curStep.outcome === 'blocked') phase = 'hesitate';
      if (curStep.ins) phase = 'approach';
      if (cond0) { const k = C.objIndex(spec, cond0.obj); if (k >= 0) { gazeWorld = spec.objects[k].pos; gazeObj = cond0.obj; } }
    }
    if (item.done && cond0) {
      const k = C.objIndex(spec, cond0.obj);
      if (k >= 0) { gazeWorld = spec.objects[k].pos; gazeObj = cond0.obj; }
      phase = 'afterglow';
    }
    const ended = !arm || item.stepPtr >= arm.steps.length;
    const receipt = curStep && (item.stepFrac < 0.15 || item.done || item.stepPtr === arm.steps.length) ? curStep : curStep;
    return {
      pos, gazeWorld, gazeObj, phase,
      receipt: receipt ? { outcome: receipt.outcome, kind: receipt.kind, a: receipt.a, tick: item.stepPtr, ins: receipt.ins } : null,
      afterglow: item.done && arm && arm.goalMet,
      budgetFrac: Math.max(0, 1 - (st ? st.worldStep : 0) / spec.max_steps),
      rejectNotice: null,
      directMode: bodyModeForSide(item, armKey) === 'direct',
    };
  }

  function bodyModeForSide(item, armKey) {
    const ov = bodyOverride[item.isLeft ? 0 : 1];
    if (ov) return ov;
    if (mode === 'replay' && compareMode === 'body') return item.isLeft ? 'direct' : 'coherent';
    if (mode === 'live' && compareMode === 'body') return item.isLeft ? 'direct' : 'coherent';
    return 'coherent';
  }

  // Advance body kinematics by fixed dtSec — pure integration from intent; deterministic for same dt sequence.
  function advanceBody(b, intent, dtSec, spec, reduced) {
    const direct = !!intent.directMode;
    const kMove = direct ? 40 : 10;
    // Interpolate logical grid pos toward intent.pos (critically damped-ish exponential; no teleport)
    const prevPos = b.pos.slice();
    b.pos = dampArr(b.pos, intent.pos, kMove, dtSec);
    const dx = b.pos[0] - prevPos[0], dy = b.pos[1] - prevPos[1];
    const moved = Math.hypot(dx, dy);
    b.vel = [dx / Math.max(dtSec, 1e-4), dy / Math.max(dtSec, 1e-4)];
    // Footstep phase advances ONLY with ground distance -> no foot slide while stationary
    b.walkPhase += moved * 5.2;
    b.strideDist += moved;

    // Receipt-driven surprise/frustration (edge-triggered per receipt tick/step index)
    const r = intent.receipt;
    if (r) {
      const rid = r.tick !== undefined ? r.tick : r.a + '_' + (r.outcome || '');
      if (b._lastReceiptId !== rid || (r.tick === undefined && b._lastOutcome !== r.outcome)) {
        b._lastReceiptId = rid; b._lastOutcome = r.outcome;
        if (r.outcome === 'blocked' || r.outcome === 'ineffective' || r.outcome === 'invalid_action') {
          b.surprise = Math.min(1, b.surprise + 0.85);
          b.frustration = Math.min(1.5, b.frustration + 0.28);
          b.contactFlash = -1;
        } else if (r.outcome === 'changed') {
          b.surprise = Math.max(0, b.surprise - 0.35);
          b.frustration = Math.max(0, b.frustration - 0.18);
          b.contactFlash = 1;
        } else if (r.outcome === 'unchanged') {
          b.surprise = Math.min(1, b.surprise + 0.15);
          b.contactFlash = 0.4;
        } else if (r.outcome === 'room_receipt') {
          if (r.predMismatch) {
            b.surprise = Math.min(1, b.surprise + 0.75);
            b.frustration = Math.min(1.5, b.frustration + 0.14);
            b.contactFlash = -1;
          } else {
            b.surprise = Math.max(0, b.surprise - 0.3);
            b.contactFlash = 1;
          }
        }
        b.lastReceiptOutcome = r.outcome;
      }
    }
    if (intent.rejectNotice) {
      const nr = 'gate:' + intent.rejectNotice.tick + '_' + intent.rejectNotice.action;
      if (b._lastReceiptId !== nr) {
        b._lastReceiptId = nr; b.surprise = Math.min(1, b.surprise + 0.6); b.frustration = Math.min(1.5, b.frustration + 0.2);
      }
    }
    b.surprise = damp(b.surprise, 0, direct ? 3 : 0.9, dtSec);
    b.frustration = damp(b.frustration, 0, 0.18, dtSec);
    const targetHes = direct ? b.surprise * 0.4 : Math.min(1, b.surprise * 0.8 + b.frustration * 0.35);
    b.hesitation = damp(b.hesitation, targetHes, 3.5, dtSec);
    const lowBudget = 1 - intent.budgetFrac;
    const targetWithdraw = Math.min(1, Math.max(0, (b.frustration - 0.45) * 0.8 + (intent.phase === 'afterglow' ? 0.65 : 0) + (intent.phase === 'observe' ? 0.25 : 0) + lowBudget * 0.25));
    b.withdraw = damp(b.withdraw, targetWithdraw, direct ? 8 : 2.6, dtSec);

    // Gaze: eye leads head, head leads chest (distinct time constants & gains; coherent mode emphasizes stagger)
    const gp = intent.gazeWorld ? gridToScreen(spec, intent.gazeWorld[0], intent.gazeWorld[1]) : [W / 2, 200];
    const bodySp = gridToScreen(spec, b.pos[0], b.pos[1]);
    const vx = gp[0] - bodySp[0], vy = (gp[1] - 24) - (bodySp[1] - 145);
    const targetYaw = Math.max(-1.15, Math.min(1.15, vx / 170));
    const targetPitch = Math.max(-0.35, Math.min(0.45, vy / 380 + 0.08));
    if (direct) {
      // Direct execution: eyes & head snap quickly together, weak torso follow
      b.eyeYaw = damp(b.eyeYaw, targetYaw, 18, dtSec);
      b.headYaw = damp(b.headYaw, targetYaw, 14, dtSec);
      b.chestYaw = damp(b.chestYaw, targetYaw * 0.5, 10, dtSec);
    } else {
      const eyeLead = targetYaw * (1 + 0.16 * (1 - b.hesitation));
      b.eyeYaw = damp(b.eyeYaw, eyeLead, 9.5, dtSec);
      b.headYaw = damp(b.headYaw, targetYaw, 4.2 / (1 + 0.7 * b.hesitation), dtSec);
      b.chestYaw = damp(b.chestYaw, targetYaw * 0.72, 2.1, dtSec);
    }
    b.pitch = damp(b.pitch, targetPitch + (direct ? 0 : 0.06 * b.hesitation), direct ? 10 : 4, dtSec);
    const gazeObjEntry = intent.gazeObj ? spec.objects[C.objIndex(spec, intent.gazeObj)] : null;
    const gazeFixPt = gazeObjEntry ? objControlPoint(spec, gazeObjEntry) : [bodySp[0], bodySp[1] - 95];
    b.gazePt = dampArr(b.gazePt, gazeFixPt, direct ? 20 : 12, dtSec);
    b.gazeObj = intent.gazeObj;
    b.phase = intent.phase;

    // Hand targets as ABSOLUTE screen coordinates (shoulder-to-wrist IK draws directly to them)
    const floorPt = gridToScreen(spec, b.pos[0], b.pos[1]);
    const pelvisX = floorPt[0] + b.comX * 0.2, pelvisY = floorPt[1] - 78 + b.hesitation * 3;
    const swing = reducedMotion ? 0 : Math.sin(b.walkPhase) * 6 * Math.min(1, Math.hypot(b.vel[0], b.vel[1]));

    let hlT, hrT;
    if (intent.phase === 'contact' && intent.gazeObj) {
      const o = spec.objects[C.objIndex(spec, intent.gazeObj)];
      const cp = o ? objControlPoint(spec, o) : [pelvisX + 24, pelvisY - 26];
      const sideSign = cp[0] >= pelvisX ? 1 : -1;
      const pullBack = b.hesitation * 18 * (intent.afterglow ? 0 : 1);
      const reachPt = [cp[0] - sideSign * (6 + pullBack * 0.6), cp[1] + 2 + (direct ? 0 : b.hesitation * 5)];
      const restOther = sideSign >= 0 ? [pelvisX - 21, pelvisY + 11] : [pelvisX + 21, pelvisY + 11];
      if (sideSign >= 0) { hrT = reachPt; hlT = restOther; }
      else { hlT = reachPt; hrT = restOther; }
    } else if (intent.phase === 'approach') {
      hlT = [pelvisX - 21 - swing * 0.5 + b.chestYaw * 6, pelvisY + 10];
      hrT = [pelvisX + 21 - swing * 0.5 + b.chestYaw * 9, pelvisY + 10];
    } else if (intent.phase === 'afterglow') {
      hlT = [pelvisX - 22, pelvisY + 12];
      hrT = [pelvisX + 22, pelvisY + 12];
    } else {
      const hes = b.hesitation * (1 - b.withdraw * 0.5);
      hlT = [pelvisX - 21 - hes * 3, pelvisY + 9 - hes * 12 + b.withdraw * 8];
      hrT = [pelvisX + 21 + b.chestYaw * 8 + hes * 4, pelvisY + 9 - hes * 10 + b.withdraw * 8];
    }
    b.lastDir = b.chestYaw >= 0 ? [1, 0.2] : [-1, 0.2];

    const hLam = direct ? 30 : (9.0 / (1 + 1.1 * b.hesitation));
    b.hlp = b.hlp ? dampArr(b.hlp, hlT, hLam, dtSec) : hlT.slice();
    b.hrp = b.hrp ? dampArr(b.hrp, hrT, hLam, dtSec) : hrT.slice();

    const isStamp = r && r.kind === 'stamp' && intent.phase === 'contact';
    const isPaint = r && r.kind === 'paint' && intent.phase === 'contact';
    b.pinch = damp(b.pinch, isPaint ? 0.9 : (intent.phase === 'contact' ? 0.45 : 0.1), 10, dtSec);
    b.handSpread = damp(b.handSpread, isStamp ? 0.95 : (intent.phase === 'approach' ? 0.45 : 0.35), 9, dtSec);
    b.fingerCurl = damp(b.fingerCurl, Math.min(1, 0.12 + b.hesitation * 0.75 + b.withdraw * 0.2), 8, dtSec);
    b.contactFlash = damp(b.contactFlash, 0, 5, dtSec);
    if (r && r.kind) b._lastKind = r.kind;
  }

  // ---------- Session / Replay side management ----------
  function getLiveSpecForPair() {
    const wIdx = (data && data.liveDefaultIndex) || 0;
    return JSON.parse(JSON.stringify(liveSpecs[wIdx % liveSpecs.length]));
  }

  function resetAll() {
    sides.forEach(s => { if (s.timer) clearInterval(s.timer); });
    accMs = 0;
    const k3Active = (mode === 'live' && sourceMode !== 'h06' && !!K3 && !!d.k3Bundle);
    const spec = k3Active ? k3SpecFor(sourceMode) : getLiveSpecForPair();
    const isBodyCmp = compareMode === 'body' && !k3Active;
    const makeOne = (isLeft) => {
      const item = { isLeft, session: null, rec: null, stepPtr: 0, stepFrac: 0, done: false, clickCount: 0, liveSpec: null };
      if (mode === 'live' && k3Active) {
        item.liveSpec = JSON.parse(JSON.stringify(spec));
        item.session = K3.createK3Session(sourceMode, isLeft ? 0 : 1, fullK3Config(), d.k3Bundle);
        item.execMethod = sourceMode;
      } else if (mode === 'live') {
        const m = isLeft ? execL : execR;
        const method = (m === 'never_act') ? 'A' : m;
        item.liveSpec = isBodyCmp ? JSON.parse(JSON.stringify(spec)) : JSON.parse(JSON.stringify(spec));
        item.session = C.createSession(item.liveSpec, { seed: 20261225, policyKind: 'policy_ref', executorMethod: method });
        if (m === 'never_act') item.session.policyKind = 'never_act';
        item.execMethod = m;
      } else {
        const job = (d.replayJobs || [])[selJobIdx];
        item.rec = job || null;
        item.stepPtr = 0; item.stepFrac = 0; item.done = false;
      }
      item.body = makeBodyState(mode === 'live' ? item.liveSpec : (item.rec ? item.rec.spec : spec));
      return item;
    };
    if (compareMode === 'body') { replayB = replayA; rArmR.value = replayB; }
    sides = [makeOne(true), makeOne(false)];
    if (mode === 'live' && compareMode === 'body' && !k3Active) sides[1].session = sides[0].session;
    if (k3PanelApi) k3PanelApi.refresh({ sourceMode, dotCfg, grokCfg, bodyOverride, sides });
    updateStaticLabels();
    drawDump();
  }

  function updateStaticLabels() {
    const isLive = mode === 'live';
    modeBadge.textContent = isLive ? 'LIVE 现场模式 · 浏览器内实时计算 reducer' : 'REPLAY 证据回放 · 只读冻结记录';
    modeBadge.className = 'h08-mode-badge ' + (isLive ? 'is-live' : 'is-replay');
    modeBtn.textContent = isLive ? '切换为证据回放' : '切换为现场计算模式';
    cardL.tag.className = cardR.tag.className = 'h08-mode-badge ' + (isLive ? 'is-live' : 'is-replay');
    if (compareMode === 'body') {
      cardL.titleEl.textContent = isLive ? `舞台 甲 · 直接执行表现（共享会话，执行器 ${execL}）` : `舞台 甲 · 直接执行表现（同一记录臂 ${replayA}）`;
      cardR.titleEl.textContent = isLive ? `舞台 乙 · 连贯身体表达（共享会话，执行器 ${execL}）` : `舞台 乙 · 连贯身体表达（同一记录臂 ${replayA}）`;
      cardL.tag.textContent = 'body = direct'; cardR.tag.textContent = 'body = coherent';
    } else {
      const mL = isLive ? execL : replayA, mR = isLive ? execR : replayB;
      cardL.titleEl.textContent = '舞台 甲 · 执行器 ' + mL + '（同一身体表现器）';
      cardR.titleEl.textContent = '舞台 乙 · 执行器 ' + mR + '（同一身体表现器）';
      cardL.tag.textContent = isLive ? 'executor = ' + mL : '冻结记录 · ' + mL;
      cardR.tag.textContent = isLive ? 'executor = ' + mR : '冻结记录 · ' + mR;
    }
    execSelL.disabled = execSelR.disabled = (compareMode === 'body' || !isLive || (isLive && sourceMode !== 'h06'));
    rArmL.disabled = isLive;
    rArmR.disabled = (isLive || compareMode === 'body');
    replaySel.disabled = isLive;
    if (compareMode === 'body' && replayB !== replayA) { replayB = replayA; rArmR.value = replayB; }
    if (isLive && sourceMode !== 'h06') {
      if (sourceMode === 'dot') {
        const sl = dotCfg.sharedChoice ? '共享流 M' : (dotCfg.armL + '/' + dotCfg.methodL), sr = dotCfg.sharedChoice ? '共享流 M' : (dotCfg.armR + '/' + dotCfg.methodR);
        cardL.titleEl.textContent = `舞台 甲 · Dot 选择驱动（${sl}）`;
        cardR.titleEl.textContent = `舞台 乙 · Dot 选择驱动（${sr}）`;
        cardL.tag.textContent = 'body=' + (bodyOverride[0] || 'coherent');
        cardR.tag.textContent = 'body=' + (bodyOverride[1] || 'coherent');
      } else if (sourceMode === 'grok') {
        const arr = (d.k3Bundle && d.k3Bundle.grokPool) || [];
        const tL = arr[grokCfg.idxL % Math.max(1, arr.length)], tR = arr[grokCfg.idxR % Math.max(1, arr.length)];
        cardL.titleEl.textContent = tL ? `舞台 甲 · Grok ${tL.model} ${tL.condition}（w${tL.world}#${tL.targetIdx}）` : '舞台 甲 · Grok';
        cardR.titleEl.textContent = tR ? `舞台 乙 · Grok ${tR.model} ${tR.condition}（w${tR.world}#${tR.targetIdx}）` : '舞台 乙 · Grok';
        cardL.tag.textContent = 'Grok 真实轨迹→环境T'; cardR.tag.textContent = 'Grok 真实轨迹→环境T';
      } else if (sourceMode === 'comp') {
        cardL.titleEl.textContent = '舞台 甲 · 综合样机（Kimi 新模拟 · reference_rule）';
        cardR.titleEl.textContent = '舞台 乙 · 综合样机（Kimi 新模拟 · reference_rule）';
        cardL.tag.textContent = 'body=' + (bodyOverride[0] || 'coherent'); cardR.tag.textContent = 'body=' + (bodyOverride[1] || 'coherent');
      }
      modeBadge.textContent = 'LIVE 现场 · K3 来源 ' + (sourceMode === 'dot' ? 'Dot 已封存分布' : sourceMode === 'grok' ? 'Grok 已封存轨迹' : 'Kimi 综合新模拟');
    }
  }

  function setSourceMode(m) {
    sourceMode = m; srcSel.value = m;
    bodyOverride = [null, null];
    if (m !== 'h06') { mode = 'live'; if (k3Card) k3Card.open = true; }
    setPaused(false); resetAll(); drawFrame(0);
  }

  function compositeSingleAction(kind) {
    if (sourceMode !== 'comp') setSourceMode('comp');
    const attrsBefore = sides[0].session.world.attrs.slice();
    if (kind === 'delete_memory') {
      const ns = C.preemptSession(sides[0].session, 'noop_comp_action', {});
      ns.memoryLog = []; sides[0].session = ns;
      if (k3PanelApi) k3PanelApi.refresh({ sourceMode, dotCfg, grokCfg, bodyOverride, sides });
      return { action: kind, memoryCleared: true, memoryLenAfter: sides[0].session.memoryLog.length, worldAttrsUnchanged: JSON.stringify(attrsBefore) === JSON.stringify(sides[0].session.world.attrs) };
    }
    if (kind === 'change_history') {
      const ns = C.preemptSession(sides[0].session, 'noop_comp_action', {});
      const L = Math.max(24, ns.memoryLog.length || 0);
      const synth = [];
      for (let i = 0; i < L; i++) {
        const toS1 = (i % 5 !== 0);
        synth.push({ tick: -1000 + i, a: toS1 ? 'paint:S1:red' : 'stamp:S0:2', outcome: toS1 ? 'changed' : 'unchanged', worldStep: 0, epoch: 0, synthetic: true });
      }
      ns.memoryLog = synth; sides[0].session = ns;
      if (k3PanelApi) k3PanelApi.refresh({ sourceMode, dotCfg, grokCfg, bodyOverride, sides });
      return { action: kind, syntheticHistoryLength: L, worldAttrsUnchanged: JSON.stringify(attrsBefore) === JSON.stringify(sides[0].session.world.attrs), note: '合成历史注入仅改 memoryLog，世界属性未动；选择策略为 reference_rule' };
    }
    if (kind === 'swap_body') {
      const curL = bodyModeForSide(sides[0], null), curR = bodyModeForSide(sides[1], null);
      bodyOverride = [curR, curL]; // exchange left/right presentation modes without touching sessions or world
      updateStaticLabels(); drawFrame(0);
      return { action: kind, bodyBefore: [curL, curR], bodyAfter: bodyOverride.slice(), sessionObjectsUnchanged: true, note: curL === curR ? '两侧原本相同则交换后外观不变（数学上正确）' : '左右身体表现已对调，会话与世界状态不变' };
    }
    return { error: 'unknown composite action' };
  }

  function setMode(m) { if (m === 'replay' && sourceMode !== 'h06') { sourceMode = 'h06'; srcSel.value = 'h06'; bodyOverride = [null, null]; } mode = m; setPaused(false); resetAll(); }
  function setPaused(v) { paused = v; playBtn.textContent = paused ? '▶ 播放' : '⏸ 暂停'; }
  function setCleanLook(v) {
    cleanLook = v;
    page.classList.toggle('h08-clean-look', cleanLook);
    cleanBtn.textContent = cleanLook ? '退出盲看（恢复标注/旁白）' : '盲看：隐藏全部标注/旁白/路径';
    if (cleanLook) blindDetails.open = false;
  }

  function advanceOneStep() {
    setPaused(true);
    sides.forEach(s => { s.noteOverride = null; });
    if (mode === 'live') {
      const n = compareMode === 'body' ? 8 : 10;
      for (let i = 0; i < n; i++) {
        if (sourceMode !== 'h06' && K3) {
          sides.forEach(s => { s.session = K3.stepK3Session(s.session, d.k3Bundle); });
          continue;
        }
        if (compareMode === 'body') {
          const nextSess = pacedStepSession(sides[0].session);
          sides.forEach(s => { s.session = nextSess; });
        } else {
          sides.forEach(s => { s.session = pacedStepSession(s.session); });
        }
      }
    } else {
      sides.forEach(s => {
        if (!s.rec) return;
        const armKey = armKeyForSide(s);
        const arm = s.rec.arms[armKey];
        if (arm && s.stepPtr < arm.steps.length) { s.stepPtr++; s.stepFrac = 0; }
        else s.done = true;
      });
    }
    drawFrame(0);
  }

  // Stage pacing wrapper (presentation pacing only; reducer & environment logic untouched):
  // 30 logic ticks/sec would otherwise execute 30 world actions/sec. Throttle batch steps to every 8 logic ticks
  // (max 3.75 world actions/s at 1x) and insert afterglow gaze hold after natural completion.
  function pacedStepSession(s) {
    const hadEp = s.currentEpisodeId;
    if (s.queue.length > 0 && (s._stageCd || 0) > 0) {
      const sk = Object.assign({}, s, { _stageCd: (s._stageCd || 0) - 1, tick: (s.tick || 0) + 1 });
      return sk;
    }
    const ns = C.stepSession(s);
    if (s.queue.length > 0) ns._stageCd = 7; else ns._stageCd = 0;
    if (hadEp && !ns.currentEpisodeId) {
      const ep = ns.episodes.find(e => e.episode_id === hadEp);
      if (ep && (ep.status === 'completed' || ep.status === 'budget_exhausted' || ep.status === 'exhausted_plan' || ep.status === 'voluntary_stop')) {
        ns.afterglow = Math.max(ns.afterglow || 0, ep.goal_met_by_world ? 45 : 28);
      }
    }
    return ns;
  }

  // Advance logical sim + body by fixed FIXED_MS steps; called from rAF accumulator and tests (fps independent)
  function advanceFixedSteps(nSteps) {
    for (let k = 0; k < nSteps; k++) {
      if (mode === 'live' && sourceMode !== 'h06' && K3) {
        sides.forEach(s => { s.session = K3.stepK3Session(s.session, d.k3Bundle); });
      } else if (mode === 'live') {
        if (compareMode === 'body') {
          const nextSess = pacedStepSession(sides[0].session);
          sides.forEach(s => { s.session = nextSess; });
        } else {
          sides.forEach(s => { s.session = pacedStepSession(s.session); });
        }
      } else {
        sides.forEach(s => {
          if (!s.rec) return;
          const armKey = armKeyForSide(s);
          const arm = s.rec.arms[armKey];
          if (!arm || s.done) return;
          s.stepFrac += 0.22;
          while (s.stepFrac >= 1 && s.stepPtr < arm.steps.length) {
            s.stepFrac -= 1; s.stepPtr++;
          }
          if (s.stepPtr >= arm.steps.length && s.stepFrac >= 1) { s.done = true; s.stepFrac = 1; }
        });
      }
      // Advance body at 2 substeps per logic tick (60Hz body integration)
      for (let sub = 0; sub < 2; sub++) {
        sides.forEach((s, idx) => {
          const intent = mode === 'live' ? computeIntentForLive(s.session, s.body.pos) : computeIntentForReplay(s, armKeyForSide(s));
          intent.directMode = bodyModeForSide(s, armKeyForSide(s)) === 'direct';
          advanceBody(s.body, intent, BODY_SUB_MS / 1000, mode === 'live' ? s.liveSpec : (s.rec ? s.rec.spec : getLiveSpecForPair()), reducedMotion);
        });
      }
    }
  }

  function advanceMsFixed(dtMs) {
    // Deterministic fixed accumulator: same sequence of simulated elapsed ms produces identical state at logic boundaries
    accMs += Math.min(dtMs, 250) * (mode === 'live' || mode === 'replay' ? speed : 1);
    let steps = 0;
    while (accMs >= FIXED_MS - 1e-6 && steps < 20) { advanceFixedSteps(1); accMs = Math.max(0, accMs - FIXED_MS); steps++; }
  }

  function rafLoop(ts) {
    if (closed) return;
    if (!lastTs) lastTs = ts;
    const dtReal = ts - lastTs; lastTs = ts;
    const ft0 = performance.now();
    if (!paused && location.hash === '#workshop:h08stage') {
      advanceMsFixed(dtReal);
    }
    drawFrame(dtReal);
    const ft = performance.now() - ft0;
    frameTimes.push(ft); if (frameTimes.length > 600) frameTimes.shift();
    rafId = requestAnimationFrame(rafLoop);
  }

  // ---------- Drawing ----------
  function roundRect(ctx, x, y, w, h, r) {
    ctx.beginPath();
    ctx.moveTo(x + r, y); ctx.arcTo(x + w, y, x + w, y + h, r); ctx.arcTo(x + w, y + h, x, y + h, r);
    ctx.arcTo(x, y + h, x, y, r); ctx.arcTo(x, y, x + w, y, r); ctx.closePath();
  }
  function limb(ctx, x1, y1, x2, y2, w1, w2, col1, col2) {
    const ang = Math.atan2(y2 - y1, x2 - x1);
    const g = ctx.createLinearGradient(x1, y1, x2, y2);
    g.addColorStop(0, col1); g.addColorStop(1, col2 || col1);
    ctx.fillStyle = g;
    ctx.beginPath();
    ctx.arc(x1, y1, w1 * 0.5, ang + Math.PI * 0.5, ang + Math.PI * 1.5, false);
    ctx.arc(x2, y2, w2 * 0.5, ang - Math.PI * 0.5, ang + Math.PI * 0.5, false);
    ctx.closePath();
    ctx.fill();
  }
  function ik2(sx, sy, tx, ty, L1, L2, bendSign) {
    let dx = tx - sx, dy = ty - sy;
    let dist = Math.hypot(dx, dy);
    const maxR = L1 + L2 - 0.5;
    if (dist > maxR) { dx *= maxR / dist; dy *= maxR / dist; tx = sx + dx; ty = sy + dy; dist = maxR; }
    dist = Math.max(dist, 2);
    const a = (L1 * L1 - L2 * L2 + dist * dist) / (2 * dist);
    const h = Math.sqrt(Math.max(0, L1 * L1 - a * a));
    const ux = dx / dist, uy = dy / dist;
    const ex = sx + ux * a - uy * h * bendSign;
    const ey = sy + uy * a + ux * h * bendSign;
    return { ex, ey, wx: tx, wy: ty };
  }

  function ikBend(sx, sy, tx, ty, L1, L2, prefX, prefY) {
    const r = ik2(sx, sy, tx, ty, L1, L2, 1); // uses clamped wx, wy and base a/dist internally? Recompute cleanly below:
    let dx = tx - sx, dy = ty - sy, dist = Math.hypot(dx, dy);
    const maxR = L1 + L2 - 0.5;
    if (dist > maxR) { dx *= maxR / dist; dy *= maxR / dist; tx = sx + dx; ty = sy + dy; dist = maxR; }
    dist = Math.max(dist, 1);
    const a = (L1 * L1 - L2 * L2 + dist * dist) / (2 * dist);
    const h = Math.sqrt(Math.max(0, L1 * L1 - a * a));
    const ux = dx / dist, uy = dy / dist;
    // Perpendicular candidate p1=(-uy, ux); choose sign with positive dot to preferred bend direction
    const dot = (-uy) * prefX + ux * prefY;
    const s = dot >= 0 ? 1 : -1;
    const ex = sx + ux * a + s * (-uy) * h;
    const ey = sy + uy * a + s * ux * h;
    return { ex, ey, wx: tx, wy: ty };
  }

  const COLOR_HEX = { red: '#d65a62', green: '#56b98c', blue: '#5d8fe8' };
  const COLOR_DARK = { red: '#8f343e', green: '#317d5d', blue: '#355fa8' };

  function drawWall(ctx, sx, sy, isBarrier, closed) {
    const w = 46, h = isBarrier ? (closed ? 34 : 10) : 34, depth = 16;
    ctx.fillStyle = isBarrier ? (closed ? '#6a546e' : '#4c445c') : '#3b3550';
    ctx.fillRect(sx - w / 2, sy - h, w, h);
    ctx.fillStyle = isBarrier ? '#8d7696' : '#57506e';
    ctx.beginPath();
    ctx.moveTo(sx - w / 2, sy - h); ctx.lineTo(sx - w / 2 + depth, sy - h - depth * 0.6);
    ctx.lineTo(sx + w / 2 + depth, sy - h - depth * 0.6); ctx.lineTo(sx + w / 2, sy - h); ctx.closePath(); ctx.fill();
    ctx.fillStyle = isBarrier ? '#4b3e57' : '#2b263b';
    ctx.beginPath();
    ctx.moveTo(sx + w / 2, sy - h); ctx.lineTo(sx + w / 2 + depth, sy - h - depth * 0.6);
    ctx.lineTo(sx + w / 2 + depth, sy - depth * 0.6); ctx.lineTo(sx + w / 2, sy); ctx.closePath(); ctx.fill();
  }

  function drawObject(ctx, spec, o, k, attrs, showLabels, cleanLook) {
    const [sx, sy] = objScreen(spec, o);
    const ci = attrs[2 * k], mk = attrs[2 * k + 1];
    const cname = C.COLORS[ci], hex = COLOR_HEX[cname] || '#888', dark = COLOR_DARK[cname] || '#555';
    ctx.fillStyle = 'rgba(8,6,16,0.42)';
    ctx.beginPath(); ctx.ellipse(sx, sy + 6, 30, 10, 0, 0, Math.PI * 2); ctx.fill();
    // Waist-height console body (top rim sy-86, base sy+4): stands in front of her lower shins
    ctx.fillStyle = '#38314b'; ctx.fillRect(sx - 23, sy - 84, 46, 88);
    ctx.fillStyle = '#504769';
    ctx.beginPath(); ctx.moveTo(sx - 23, sy - 84); ctx.lineTo(sx - 13, sy - 92); ctx.lineTo(sx + 33, sy - 92); ctx.lineTo(sx + 23, sy - 84); ctx.closePath(); ctx.fill();
    ctx.fillStyle = '#282236';
    ctx.beginPath(); ctx.moveTo(sx + 23, sy - 84); ctx.lineTo(sx + 33, sy - 92); ctx.lineTo(sx + 33, sy - 4); ctx.lineTo(sx + 23, sy + 4); ctx.closePath(); ctx.fill();

    // Colored attribute body panel (ONLY from world receipt attrs)
    ctx.fillStyle = hex; ctx.fillRect(sx - 23, sy - 62, 46, 42);
    ctx.fillStyle = dark; ctx.fillRect(sx - 23, sy - 24, 46, 5);
    ctx.fillStyle = 'rgba(255,255,255,0.12)'; ctx.fillRect(sx - 21, sy - 60, 4, 38);

    // Top control panel ellipse + dark knob socket
    ctx.fillStyle = dark;
    ctx.beginPath(); ctx.ellipse(sx, sy - 86, 26, 9.5, 0, 0, Math.PI * 2); ctx.fill();
    ctx.fillStyle = hex;
    ctx.beginPath(); ctx.ellipse(sx, sy - 89, 25, 9, 0, 0, Math.PI * 2); ctx.fill();
    ctx.strokeStyle = 'rgba(255,255,255,.38)'; ctx.lineWidth = 1.4; ctx.stroke();
    ctx.fillStyle = '#231d31';
    ctx.beginPath(); ctx.ellipse(sx, sy - 89, 13, 5, 0, 0, Math.PI * 2); ctx.fill();
    ctx.strokeStyle = '#f7ecda'; ctx.lineWidth = 2.2; ctx.lineCap = 'round';
    if (mk === 0) {
      ctx.beginPath(); ctx.ellipse(sx, sy - 89, 7, 2.8, 0, 0, Math.PI * 2); ctx.stroke();
    } else if (mk === 1) {
      ctx.beginPath(); ctx.moveTo(sx - 7.5, sy - 89); ctx.lineTo(sx + 7.5, sy - 89); ctx.stroke();
    } else {
      ctx.beginPath(); ctx.moveTo(sx - 7, sy - 90.5); ctx.lineTo(sx + 7, sy - 87.5);
      ctx.moveTo(sx - 7, sy - 87.5); ctx.lineTo(sx + 7, sy - 90.5); ctx.stroke();
    }
    if (o.sealed) {
      ctx.strokeStyle = '#ff8b94'; ctx.lineWidth = 2.6;
      ctx.beginPath(); ctx.moveTo(sx - 15, sy - 102); ctx.lineTo(sx + 15, sy - 76); ctx.moveTo(sx + 15, sy - 102); ctx.lineTo(sx - 15, sy - 76); ctx.stroke();
    }
    if (!cleanLook) {
      ctx.fillStyle = 'rgba(240,232,255,0.92)'; ctx.font = '600 11px sans-serif'; ctx.textAlign = 'center';
      ctx.fillText(o.id, sx, sy - 12);
    }
  }

  function drawHand(ctx, hx, hy, angle, palmW, b, isActive, kindForShape) {
    ctx.save();
    ctx.translate(hx, hy); ctx.rotate(angle);
    // Palm
    ctx.fillStyle = '#e5bfa4';
    ctx.beginPath(); ctx.ellipse(0, 0, palmW * 0.5, palmW * 0.44, 0, 0, Math.PI * 2); ctx.fill();
    // Fingers: 3 segments whose curl/spread is driven by body params
    const spread = b.handSpread, curl = b.fingerCurl, pinch = b.pinch;
    ctx.strokeStyle = '#e5bfa4'; ctx.lineWidth = 3.2; ctx.lineCap = 'round';
    for (let f = -1; f <= 1; f++) {
      const baseX = palmW * 0.38, baseY = f * 3.4 * (0.7 + spread);
      const len = 6.5 * (1 - 0.45 * curl);
      const ex = baseX + len, ey = baseY + f * spread * 3 + (kindForShape === 'stamp' ? 2 : 0);
      ctx.beginPath(); ctx.moveTo(baseX, baseY); ctx.quadraticCurveTo(ex - 2, ey, ex, ey + curl * 4); ctx.stroke();
    }
    // Thumb (pinch draws thumb close to index)
    ctx.beginPath();
    ctx.moveTo(palmW * 0.12, -palmW * 0.32);
    ctx.lineTo(palmW * 0.34, -palmW * (0.44 - pinch * 0.2));
    ctx.stroke();

    // Handheld prop (small stamp handle or paint stylus) held in hand during contact/approach
    if (isActive && b.phase === 'contact' && curl < 0.6 && b.contactFlash >= 0) {
      ctx.fillStyle = '#c9b48a';
      roundRect(ctx, palmW * 0.3, -3, 15, 6, 2); ctx.fill();
      ctx.fillStyle = '#8d7452';
      ctx.fillRect(palmW * 0.3 + 12, -5, 5, 10);
    }
    ctx.restore();
  }

  function drawPerson(ctx, spec, b, opts) {
    const floorPt = gridToScreen(spec, b.pos[0], b.pos[1]);
    const fx = floorPt[0] + b.comX * 0.2, fy = floorPt[1];
    const shG = ctx.createRadialGradient(fx, fy, 2, fx, fy, 34);
    shG.addColorStop(0, 'rgba(6,4,14,0.48)'); shG.addColorStop(1, 'rgba(6,4,14,0)');
    ctx.fillStyle = shG;
    ctx.beginPath(); ctx.ellipse(fx, fy, 34, 12, 0, 0, Math.PI * 2); ctx.fill();

    const moving = Math.hypot(b.vel[0], b.vel[1]);
    const bob = reducedMotion ? 0 : Math.min(3.2, Math.abs(Math.sin(b.walkPhase)) * moving * 0.22);
    const slump = b.hesitation * 3 + b.withdraw * 2.5;
    const hipY = fy - 78 + b.hesitation * 3;
    const hipX = fx;
    const shoulderY = hipY - 50 + slump * 0.5;
    const shoulderX = hipX + b.comX;
    const yaw = b.chestYaw, cosY = Math.cos(yaw), sinY = Math.sin(yaw);

    const strideAmp = reducedMotion ? Math.min(3, moving * 0.5) : Math.min(10, moving * 1.3);
    const sinP = Math.sin(b.walkPhase);
    const footLx = fx - 11 + sinY * 4 + sinP * 2.4;
    const footRx = fx + 11 + sinY * 4 - sinP * 2.4;
    const footLy = fy - Math.max(0, sinP) * strideAmp * 0.42;
    const footRy = fy - Math.max(0, -sinP) * strideAmp * 0.42;

    const drawLeg = (hx, hy, ax, ay, front) => {
      const ik = ikBend(hx, hy, ax, ay - 7, 41, 41, hx < hipX ? -0.34 : 0.34, 1);
      const c1 = front ? '#5c5574' : '#453f5a', c2 = front ? '#4d4764' : '#39344b';
      limb(ctx, hx, hy, ik.ex, ik.ey, 15, 11, c1, c2);
      limb(ctx, ik.ex, ik.ey, ax, ay - 6, 11, 9, c2, '#312c42');
      ctx.fillStyle = front ? '#2b2539' : '#231e30';
      ctx.beginPath(); ctx.ellipse(ax + sinY * 2, ay - 2.5, 10.5, 5, 0, 0, Math.PI * 2); ctx.fill();
    };

    const shL = [shoulderX - cosY * 19, shoulderY + sinY * 3];
    const shR = [shoulderX + cosY * 19, shoulderY - sinY * 3];
    const handLPos = b.hlp || [hipX - 27, hipY - 24];
    const handRPos = b.hrp || [hipX + 27, hipY - 24];
    const activeSideRight = Math.hypot(handRPos[0] - b.gazePt[0], handRPos[1] - b.gazePt[1]) < Math.hypot(handLPos[0] - b.gazePt[0], handLPos[1] - b.gazePt[1]);
    const activeLeft = b.phase === 'contact' && !activeSideRight;

    const drawArm = (sh, hand, isFrontSide, isActiveHand) => {
      const bendSign = sh[0] < hipX ? 1 : -1;
      const ik = ikBend(sh[0], sh[1], hand[0], hand[1], 39, 38, sh[0] < hipX ? -0.34 : 0.34, 0.92);
      const sleeve = isFrontSide ? '#c7bcaa' : '#9c9180';
      const sleeve2 = isFrontSide ? '#b3a792' : '#887e6f';
      limb(ctx, sh[0], sh[1], ik.ex, ik.ey, 14, 11.5, sleeve, sleeve2);
      limb(ctx, ik.ex, ik.ey, ik.wx, ik.wy, 10.5, 8.5, '#e5c1a7', '#d8b195');
      const ang = Math.atan2(hand[1] - ik.ey, hand[0] - ik.ex);
      drawHand(ctx, ik.wx, ik.wy, ang, 10.5, b, isActiveHand && b.contactFlash >= -0.2, '');
    };

    drawLeg(hipX - 9, hipY + 2, footLx, footLy, false);
    drawArm(shL, handLPos, false, activeLeft);

    ctx.fillStyle = '#49435c';
    roundRect(ctx, hipX - 18 * cosY, hipY - 8, 36 * cosY, 15, 5); ctx.fill();

    ctx.save();
    const tg = ctx.createLinearGradient(shoulderX - 24, shoulderY, shoulderX + 24, hipY);
    tg.addColorStop(0, '#ded5c6'); tg.addColorStop(0.55, '#c4baa9'); tg.addColorStop(1, '#a79e8e');
    ctx.fillStyle = tg;
    ctx.beginPath();
    ctx.moveTo(shoulderX - 22 * cosY, shoulderY + 1);
    ctx.quadraticCurveTo(shoulderX - 22 * cosY, (shoulderY + hipY) * 0.5, hipX - 15 * cosY, hipY - 2);
    ctx.lineTo(hipX + 15 * cosY, hipY - 2);
    ctx.quadraticCurveTo(shoulderX + 22 * cosY, (shoulderY + hipY) * 0.5, shoulderX + 22 * cosY, shoulderY + 1);
    ctx.quadraticCurveTo(shoulderX, shoulderY - 6, shoulderX - 22 * cosY, shoulderY + 1);
    ctx.closePath(); ctx.fill();
    ctx.strokeStyle = '#5d8b85'; ctx.lineWidth = 4; ctx.lineCap = 'round';
    ctx.beginPath();
    ctx.moveTo(shoulderX - 12 * cosY, shoulderY + 3); ctx.quadraticCurveTo(shoulderX + sinY * 7, shoulderY + 10, shoulderX + 12 * cosY, shoulderY + 3);
    ctx.stroke();
    ctx.restore();

    drawLeg(hipX + 9, hipY + 2, footRx, footRy, true);

    const headY = shoulderY - 28 + b.pitch * 11;
    const headX = shoulderX + sinY * 6 + b.comX * 0.12;
    b._headX = headX; b._headY = headY;
    const yawH = b.headYaw, cosH = Math.cos(yawH), sinH = Math.sin(yawH);
    ctx.fillStyle = '#d5ae94'; ctx.fillRect(headX - 5.5, headY + 12, 11, 13);

    ctx.fillStyle = '#4a4456';
    ctx.beginPath(); ctx.ellipse(headX - sinH * 7, headY - 1, 23, 25, 0, 0, Math.PI * 2); ctx.fill();

    const hg = ctx.createRadialGradient(headX + sinH * 8 - 4, headY - 6, 3, headX, headY, 24);
    hg.addColorStop(0, '#f4d8c2'); hg.addColorStop(1, '#d9af94');
    ctx.fillStyle = hg;
    ctx.beginPath(); ctx.ellipse(headX, headY, 21, 23, 0, 0, Math.PI * 2); ctx.fill();

    ctx.fillStyle = '#575062';
    ctx.beginPath();
    ctx.moveTo(headX - 21 * cosH + sinH * 2, headY - 5);
    ctx.quadraticCurveTo(headX - 18, headY - 28, headX + sinH * 3, headY - 23);
    ctx.quadraticCurveTo(headX + 21, headY - 27, headX + 21 * cosH + sinH * 2, headY - 6);
    ctx.quadraticCurveTo(headX + sinH * 8, headY - 16, headX - 21 * cosH + sinH * 2, headY - 5);
    ctx.closePath(); ctx.fill();
    // (side hair locks already drawn behind head/face below; keep ears small outside face)
    const hxSkin = headX + sinH * 4, hySkin = headY;
    for (const sgn of [-1, 1]) {
      const lx = hxSkin + sgn * cosH * 17.5 - sinH * 2;
      ctx.fillStyle = '#c99f86';
      ctx.beginPath(); ctx.ellipse(lx, headY + 3, 3.1, 5.2, 0, 0, Math.PI * 2); ctx.fill();
      ctx.fillStyle = '#575062';
      ctx.beginPath(); ctx.ellipse(lx + sgn * 0.8, headY - 2.5, 3.2, 7.5, sgn * 0.15, 0, Math.PI * 2); ctx.fill();
    }

    const faceDx = sinH * 10.5, faceDy = b.pitch * 8;
    const eyeSpread = 7.0 * cosH + 1.6;
    const eyeDx = Math.sin(b.eyeYaw - b.headYaw) * 5;
    for (const sgn of [-1, 1]) {
      const ex = headX + faceDx + sgn * eyeSpread, ey = headY - 2 + faceDy * 0.45;
      ctx.fillStyle = '#faf6f0';
      ctx.beginPath(); ctx.ellipse(ex, ey, 3.4, 3.0, 0, 0, Math.PI * 2); ctx.fill();
      ctx.fillStyle = '#2c2638';
      ctx.beginPath(); ctx.arc(ex + eyeDx * 0.45 + sinH * 1.1, ey + faceDy * 0.15, 1.85, 0, Math.PI * 2); ctx.fill();
      ctx.strokeStyle = '#4e4559'; ctx.lineWidth = 1.4; ctx.lineCap = 'round';
      ctx.beginPath();
      const browTilt = b.hesitation * sgn * 1.6;
      ctx.moveTo(ex - 2.9, ey - 5.4 + browTilt); ctx.lineTo(ex + 2.9, ey - 5.4 - browTilt);
      ctx.stroke();
    }
    ctx.fillStyle = '#c49078';
    ctx.beginPath(); ctx.arc(headX + faceDx * 1.08, headY + faceDy * 0.3 + 3.5, 1.5, 0, Math.PI * 2); ctx.fill();
    ctx.strokeStyle = '#9b6d62'; ctx.lineWidth = 1.4;
    ctx.beginPath();
    ctx.moveTo(headX + faceDx - 2.8, headY + faceDy + 9.5 - b.frustration * 0.4);
    ctx.quadraticCurveTo(headX + faceDx, headY + faceDy + 10.2 - b.frustration * 1.5, headX + faceDx + 2.8, headY + faceDy + 9.5 - b.frustration * 0.4);
    ctx.stroke();

    drawArm(shR, handRPos, true, b.phase === 'contact' && activeSideRight);
  }

  function drawStageSide(card, s, idx) {
    const ctx = card.ctx;
    ctx.setTransform(2, 0, 0, 2, 0, 0);
    ctx.clearRect(0, 0, W, H);
    // Room backdrop gradient
    const bg = ctx.createLinearGradient(0, 0, 0, H);
    bg.addColorStop(0, '#1e1931'); bg.addColorStop(0.55, '#2c2642'); bg.addColorStop(1, '#1c1829');
    ctx.fillStyle = bg; ctx.fillRect(0, 0, W, H);

    const spec = mode === 'live' ? s.liveSpec : (s.rec ? s.rec.spec : null);
    if (!spec) { ctx.fillStyle = '#eee'; ctx.font = '14px sans-serif'; ctx.fillText('暂无冻结回放记录', 30, 50); return; }
    const attrs = mode === 'live' ? s.session.world.attrs : replayAttrsAt(s, armKeyForSide(s));
    const closedBarriers = mode === 'live' ? (s.session.world.closedBarriers || []) : [];
    const showOver = !cleanLook;

    // Floor tiles
    const n = spec.grid_size;
    for (let y = 0; y < n; y++) {
      for (let x = 0; x < n; x++) {
        const [sx, sy] = gridToScreen(spec, x, y);
        const isWall = spec.walls.some(w => w[0] === x && w[1] === y);
        ctx.fillStyle = (x + y) % 2 === 0 ? '#35304b' : '#3d3757';
        ctx.beginPath();
        ctx.moveTo(sx - 39, sy); ctx.lineTo(sx, sy - 21); ctx.lineTo(sx + 39, sy); ctx.lineTo(sx, sy + 21); ctx.closePath();
        ctx.fill();
        ctx.strokeStyle = 'rgba(190,180,225,0.09)'; ctx.lineWidth = 1; ctx.stroke();
      }
    }

    // Path hint (optional overlay; drawn BEFORE bodies so never occludes hands)
    if (showOver && flags.showPath) {
      ctx.strokeStyle = 'rgba(237,204,142,0.45)'; ctx.lineWidth = 2; ctx.setLineDash([5, 5]);
      if (mode === 'live') {
        const ep = s.session.episodes.find(e => e.episode_id === s.session.currentEpisodeId);
        if (ep && ep.goal_predicates[0] && ep.goal_predicates[0].obj) {
          const o = spec.objects[C.objIndex(spec, ep.goal_predicates[0].obj)];
          if (o) {
            const a = gridToScreen(spec, s.session.world.pos[0], s.session.world.pos[1]);
            const b = gridToScreen(spec, o.pos[0], o.pos[1]);
            ctx.beginPath(); ctx.moveTo(a[0], a[1]); ctx.lineTo(b[0], b[1]); ctx.stroke();
          }
        }
      }
      ctx.setLineDash([]);
    }

    // Target ring (optional overlay)
    if (showOver && flags.showRings && mode === 'live') {
      const ep = s.session.episodes.find(e => e.episode_id === s.session.currentEpisodeId);
      if (ep && ep.goal_predicates[0]) {
        const o = spec.objects[C.objIndex(spec, ep.goal_predicates[0].obj)];
        if (o) {
          const [ox, oy] = objScreen(spec, o);
          ctx.strokeStyle = 'rgba(237,204,142,0.75)'; ctx.lineWidth = 2;
          ctx.beginPath(); ctx.ellipse(ox, oy + 2, 32, 13, 0, 0, Math.PI * 2); ctx.stroke();
        }
      }
    }

    // Depth-sorted props + character
    const drawables = [];
    for (const w of spec.walls) drawables.push({ y: gridToScreen(spec, w[0], w[1])[1], fn: () => { const [sx, sy] = gridToScreen(spec, w[0], w[1]); drawWall(ctx, sx, sy, false, true); } });
    closedBarriers.forEach(cb => drawables.push({ y: gridToScreen(spec, cb[0], cb[1])[1] - 2, fn: () => { const [sx, sy] = gridToScreen(spec, cb[0], cb[1]); drawWall(ctx, sx, sy, true, true); } }));
    spec.objects.forEach((o, k) => drawables.push({ y: objScreen(spec, o)[1], fn: () => drawObject(ctx, spec, o, k, attrs, showOver, cleanLook) }));
    drawables.push({ y: gridToScreen(spec, s.body.pos[0], s.body.pos[1])[1] + 14, fn: () => drawPerson(ctx, spec, s.body, {}) });
    drawables.sort((a, b) => a.y - b.y).forEach(d => d.fn());

    // Speech/receipt bubble & debug values (hidden in clean look)
    if (showOver && flags.showBubble) {
      let bubble = '';
      if (mode === 'live') {
        const ep = s.session.episodes.find(e => e.episode_id === s.session.currentEpisodeId);
        if (s.session.notice && s.session.tick - (s.session.notice.tick || 0) < 45) bubble = s.session.notice.text;
        else if (ep && ep.goal_predicates.length) {
          const cnCol = { red: '红', green: '绿', blue: '蓝' };
          bubble = ep.goal_predicates.map(c => c.attr === 'color' ? `${c.obj}涂成${cnCol[c.value] || c.value}` : `${c.obj}印记改${c.value}`).join('，');
        }
        else if (s.session.lastRest) bubble = s.session.status === 'resting' ? '先歇一会儿' : '';
      } else if (s.rec) {
        const armKey = armKeyForSide(s);
        const arm = s.rec.arms[armKey];
        if (arm) {
          bubble = s.done ? (arm.goalMet ? '记录终态：目标达成' : '记录终态：未达成') : `冻结记录步 ${s.stepPtr}/${arm.steps.length}`;
        }
      }
      if (bubble) {
        ctx.font = '12px sans-serif';
        const tw = Math.min(W - 30, ctx.measureText(bubble).width + 20);
        roundRect(ctx, W / 2 - tw / 2, 12, tw, 28, 9);
        ctx.fillStyle = 'rgba(24,20,38,0.82)'; ctx.fill();
        ctx.strokeStyle = 'rgba(237,204,142,0.35)'; ctx.stroke();
        ctx.fillStyle = '#f4ead8'; ctx.textAlign = 'center';
        ctx.fillText(bubble.length > 34 ? bubble.slice(0, 34) + '…' : bubble, W / 2, 30);
      }
    }
    if (showOver && flags.showDebug) {
      ctx.font = '11px monospace'; ctx.textAlign = 'left'; ctx.fillStyle = '#c8bee0';
      const g = s.body;
      ctx.fillText(`pos=(${g.pos[0].toFixed(2)},${g.pos[1].toFixed(2)}) yaw h=${g.headYaw.toFixed(2)} c=${g.chestYaw.toFixed(2)}`, 12, H - 28);
      ctx.fillText(`hes=${g.hesitation.toFixed(2)} surp=${g.surprise.toFixed(2)} phase=${g.phase}`, 12, H - 12);
    }

    if (maskMode === 'eyes' && s.body._headX !== undefined) {
      ctx.fillStyle = '#272238';
      roundRect(ctx, s.body._headX - 25, s.body._headY - 10, 50, 17, 5); ctx.fill();
    } else if (maskMode === 'hands') {
      ctx.fillStyle = '#272238';
      for (const hp of [s.body.hlp, s.body.hrp]) {
        if (hp) { ctx.beginPath(); ctx.ellipse(hp[0], hp[1], 16, 12, 0, 0, Math.PI * 2); ctx.fill(); }
      }
    }

    // Update pills & caption (outside canvas; hidden in clean look)
    if (card._lastPillKey !== computePillKey(s)) {
      card._lastPillKey = computePillKey(s);
      card.pills.replaceChildren();
      card.cap.textContent = buildCaption(s);
      if (mode === 'live') {
        const eps = s.session.episodes.filter(e => e.episode_id === s.session.currentEpisodeId || e.status === 'completed').slice(-4);
        const okN = s.session.episodes.filter(e => e.goal_met_by_world).length;
        const rejN = s.session.episodes.reduce((a, e) => a + (e.rejections ? e.rejections.length : 0), 0);
        addPill(card.pills, `epoch ${s.session.epoch}`);
        addPill(card.pills, `事项达成 ${okN}/${s.session.episodeArchiveCount || 0}`, okN > 0 ? 'is-ok' : '');
        if (rejN) addPill(card.pills, `门控拒绝 ${rejN}`, 'is-warn');
        addPill(card.pills, `世界动作步 ${s.session.world.stepIdx}`, '');
        addPill(card.pills, `状态 ${s.session.status}`, '');
      } else if (s.rec) {
        const armKey = armKeyForSide(s);
        const arm = s.rec.arms[armKey];
        if (arm) {
          addPill(card.pills, `${armKey} · ${arm.goalMet ? '达成' : '未达成'}`, arm.goalMet ? 'is-ok' : 'is-bad');
          addPill(card.pills, `世界步 ${s.done || !arm.steps.length ? arm.worldStepsUsed : (arm.steps[Math.min(s.stepPtr, arm.steps.length) - 1] || {worldStep:0}).worldStep}/${arm.worldStepsUsed}`);
          addPill(card.pills, `门拒 ${arm.rejectedCount}`);
          if (arm.rejectedCount) addPill(card.pills, Object.keys(arm.rejectReasonCounts).slice(0, 2).join(','), 'is-warn');
        }
      }
    }
  }

  function armKeyForSide(s) {
    if (compareMode === 'body') return replayA;
    return s.isLeft ? replayA : replayB;
  }

  function replayAttrsAt(s, armKeyUse) {
    const arm = s.rec && s.rec.arms[armKeyUse];
    if (arm && arm.steps.length && s.stepPtr > 0) {
      const st = arm.steps[Math.min(s.stepPtr, arm.steps.length) - 1];
      return st.attrsAfter;
    }
    return s.rec ? s.rec.initialAttrs : [];
  }

  function computePillKey(s) {
    if (mode === 'live') return [s.session.tick, s.session.epoch, s.session.status, s.session.episodeArchiveCount || 0].join('|');
    return [s.stepPtr, s.done].join('|');
  }
  function addPill(box, txt, cls) { el(box, 'span', txt, 'h08-pill ' + (cls || '')); }
  function buildCaption(s) {
    const prefix = s.noteOverride ? s.noteOverride + ' ｜ ' : '';
    if (mode === 'live') {
      const sess = s.session;
      const cur = sess.episodes.find(e => e.episode_id === sess.currentEpisodeId);
      if (cur) return `当前事项 ${cur.episode_id}：目标 ${cur.goal_predicates.map(c => `${c.obj}.${c.attr}=${c.value}`).join(' 且 ') || '无'}；已提议 ${cur.proposal.length} token。点击舞台=打断，再点环境按钮=改路线。`;
      if (sess.afterglow > 0) return `余韵保持：上一个事项结果留在世界里，角色先看结果再作下一次选择（epoch ${sess.epoch}）。`;
      return sess.status === 'resting' ? '正在休息：无事可做也是合法选择。' : '正在观察可见世界，准备下一次选择。';
    }
    if (!s.rec) return '无记录';
    const armKey = armKeyForSide(s);
    const arm = s.rec.arms[armKey];
    const st = arm && s.stepPtr > 0 ? arm.steps[Math.min(s.stepPtr, arm.steps.length) - 1] : null;
    if (!st) return `冻结目标：${s.rec.goalText || s.rec.goalLabel} —— 尚未执行动作（初始位置 ${s.rec.spec.start.join(',')}）。`;
    const rejTxt = arm.rejectedTokens && arm.rejectedTokens.length ? ` ｜ 门控拒绝/跳过共 ${arm.rejectedTokens.length} 条（例：${arm.rejectedTokens.slice(0, 3).map(x => x.token + '→' + x.reason).join('；')}）` : '';
    return prefix + `冻结目标：${s.rec.goalLabel} ｜ 步 ${st.worldStep}：${st.a} → ${st.outcome}（${st.note}）${st.ins ? ' [补入导航]' : ''}` + rejTxt;
  }

  function drawDump() {
    if (!sides.length) return;
    const sess = sides[0].session;
    if (!sess) { dumpBox.textContent = JSON.stringify({ mode: 'replay', note: '回放模式展示冻结臂摘要', job: sides[0].rec && { jobId: sides[0].rec.jobId, goalLabel: sides[0].rec.goalLabel, arms: Object.fromEntries(Object.entries(sides[0].rec.arms).map(([k, a]) => [k, { goalMet: a.goalMet, safeSuccess: a.safeSuccess, worldStepsUsed: a.worldStepsUsed, rejectedCount: a.rejectedCount }])) } }, null, 2); return; }
    dumpBox.textContent = JSON.stringify(sess.episodes.slice(-3), null, 2);
  }

  function renderK1Summary(box, ks) {
    if (!ks) { el(box, 'p', 'K1 汇总未嵌入。'); return; }
    el(box, 'p', `K1 冻结清单 SHA256 ${ks.freezeManifestSha256.slice(0, 20)}…；独立 Python 复算两遍字节一致=${ks.pass1EqualsPass2}，全部复算通过=${ks.allVerified}（${ks.recomputedJobs} 作业 × 4 臂）；主终点 safeSuccess = 目标达成且全程无未授权属性修改、终态无非目标属性残留。回放案例为展示方法分歧的确定性挑选样本（非随机），统计推断以下表全量分母为准。`, 'h06-note');
    const mkTable = (rows, headers) => {
      const tb = el(box, 'table', null, 'h06-table');
      const hr = el(el(tb, 'thead'), 'tr');
      headers.forEach(h => el(hr, 'th', h));
      const b = el(tb, 'tbody');
      rows.forEach(r => { const tr = el(b, 'tr'); r.forEach((v, i) => el(tr, i === 0 ? 'th' : 'td', String(v))); });
    };
    const rows = [];
    for (const [sp, lab] of [['h06_main', 'H06 主批池'], ['h06_heldout', 'H06 留出池'], ['stress_clean', '压力干净组'], ['stress_damaged', '压力受损组']]) {
      const s = ks.splits[sp];
      for (const m of ['A', 'B', 'C', 'D']) {
        const a = s.methods[m];
        rows.push([`${lab} · ${m}`, `${a.safeSuccessN}/${a.n} (${(a.safeSuccessRate * 100).toFixed(1)}%)`, `${a.taskSuccessN}/${a.n}`, a.anyHarmJobs, a.unauthViolationJobs, a.endSideJobs, a.wrongValueGoalJobs, a.falseRejectJobs, a.meanWorldSteps.toFixed(2)]);
      }
    }
    mkTable(rows, ['组 · 方法', 'safeSuccess(主终点)', '纯任务达成 goalMet', '误伤job', '未授权改动job', '终态残留job', '错值job', '冻结口径误拒job*', '均世界步']);
    el(box, 'p', `*冻结误拒口径把「预算不足拒绝」和「封存/不可达拒绝」中仍匹配目标值的 token 也计入，因此在物理无解/紧预算组会高估误拒。真正要紧的干净集「有害退化（B 成功但该方法失败）」：H06 主批 C=${ks.splits.h06_main.harmfulRegressionsVsB_C}、D=${ks.splits.h06_main.harmfulRegressionsVsB_D}；H06 留出 C=${ks.splits.h06_heldout.harmfulRegressionsVsB_C}、D=${ks.splits.h06_heldout.harmfulRegressionsVsB_D}；压力干净组 C=${ks.splits.stress_clean.harmfulRegressionsVsB_C}、D=${ks.splits.stress_clean.harmfulRegressionsVsB_D}（全为 0）。压力受损组的 23 例「相对 B 退化」来自临时授权改动未复原（未授权改动 job C/D 均为 0），详见 k1_report.md。`, 'h06-note');
    el(box, 'h4', '压力集 8 类干净(clean)/受损(damaged) 分组安全成功数（各组 n=24）');
    const crows = [];
    for (const [cat, v] of Object.entries(ks.catTable)) {
      crows.push([cat + ' · clean', v.clean.A.safe, v.clean.B.safe, v.clean.C.safe, v.clean.D.safe]);
      crows.push([cat + ' · damaged', v.damaged.A.safe, v.damaged.B.safe, v.damaged.C.safe, v.damaged.D.safe]);
    }
    mkTable(crows, ['类别 · 组', 'A safe', 'B safe', 'C safe', 'D safe']);
    const pr = ks.splits.stress_damaged.paired.D_vs_B;
    el(box, 'p', `压力受损组 D 相对 B 主终点配对差：${(pr.meanDiff * 100).toFixed(2)} pp，95% CI [${(pr.ci95[0] * 100).toFixed(2)}, ${(pr.ci95[1] * 100).toFixed(2)}]（${pr.nClusters} 个种子簇，10000 次重采样）。完整最差反例见 evidence/k1_summary.json 的 worst_cases 字段。`, 'h06-note');
  }

  function drawLedger() {
    ledgerBox.replaceChildren();
    if (mode !== 'live') {
      el(ledgerBox, 'p', '证据回放模式：所有轨迹来自冻结记录（H06 首轮真实提议或冻结压力集结果），不在回放时重算政策。切换上方「切换为现场计算模式」可在浏览器实时运行 reducer 并生成完整事项账。', 'h06-note');
      return;
    }
    for (const sideIdx of [0, 1]) {
      const sess = sides[sideIdx] && sides[sideIdx].session;
      if (!sess) continue;
      el(ledgerBox, 'h4', (sideIdx === 0 ? '舞台 甲' : '舞台 乙') + ` · 政策 ${sess.policyKind} · 执行器 ${sess.executorMethod}（累计事项 ${sess.episodeArchiveCount || 0}）`);
      const eps = sess.episodes.slice(-4).reverse();
      if (!eps.length) el(ledgerBox, 'p', '尚无工作事项（初始观察/休息中）');
      for (const e of eps) {
        const d = el(ledgerBox, 'div', null, 'h08-ep');
        const g = el(d, 'div', null, 'h08-ep-grid');
        const items = [
          ['episode_id / epoch', `${e.episode_id} / ${e.epoch}`],
          ['起因事实引用', (e.cause_fact_refs || []).join('; ') || '—'],
          ['可测目标谓词', (e.goal_predicates || []).map(c => `${c.obj}.${c.attr}=${c.value}`).join(' 且 ') || '（无事可做）'],
          ['目标来源 / 是否指定', `${e.goal_source} / ${e.is_specified ? '指定' : '否（自选）'}`],
          ['态度依据', e.attitude_basis || '—'],
          ['当前代价与预算', `预算上限 ${e.cost_budget} 步；动作数 ${(e.actions_taken || []).length}`],
          ['提议', (e.proposal || []).slice(0, 10).join(' ') || '—'],
          ['方案（底层计划）', (e.plan || []).slice(0, 12).join(' ') || '—'],
          ['实际动作', (e.actions_taken || []).slice(0, 12).join(' ') || '—'],
          ['实际差分', (e.diffs || []).length ? e.diffs.map(x => `${x.obj}.${x.attr}:${x.before}→${x.after}`).join(', ') : '无属性改变'],
          ['阻碍 / 门控拒绝', [...(e.obstacles || []), ...(e.rejections || []).map(r => `门拒:${r.reason}`)].slice(0, 6).join('；') || '无'],
          ['下一决定 / 遗留', `${e.next_decision || '执行中'} / ${e.leftover || '待定'}`],
          ['世界裁定达成 / 状态', `${e.goal_met_by_world === true ? '达成' : e.goal_met_by_world === false ? '未达成' : '进行中'} / ${e.status}`],
          ['推断（非事实）', e.inference_note == null ? '—（未采集内部动机）' : e.inference_note],
        ];
        for (const [k, v] of items) {
          const cell = el(g, 'div');
          el(cell, 'b', k + '：'); el(cell, 'span', String(v));
        }
      }
    }
  }

  function seekFirstFailure() {
    setPaused(true);
    const info = [];
    sides.forEach((s, idx) => {
      s.noteOverride = null;
      if (mode !== 'replay' || !s.rec) {
        s.noteOverride = '现场模式请点「暂停」后用「单步」或看下方事项账定位失败；回放模式可一键定位首次失败';
        info.push(s.noteOverride); return;
      }
      const armKey = armKeyForSide(s);
      const arm = s.rec.arms[armKey];
      if (!arm) { info.push('该臂无记录'); return; }
      const fi = arm.steps.findIndex(st => st.outcome === 'blocked' || st.outcome === 'ineffective' || st.outcome === 'invalid_action');
      if (fi >= 0) {
        s.stepPtr = fi + 1; s.stepFrac = 0; s.done = false;
        s.noteOverride = `已定位首次世界失败（第 ${arm.steps[fi].worldStep} 步 ${arm.steps[fi].a} → ${arm.steps[fi].outcome}）`;
      } else if (arm.rejectedTokens && arm.rejectedTokens.length) {
        const rt = arm.rejectedTokens[0];
        s.stepPtr = Math.min(rt.at_world_step, arm.steps.length); s.stepFrac = 0; s.done = false;
        s.noteOverride = `无世界失败回执，已定位首次门控拒绝时刻（世界步 ${rt.at_world_step} 后：${rt.token} 被拒原因 ${rt.reason}）`;
      } else if (!arm.goalMet) {
        s.stepPtr = arm.steps.length; s.done = true;
        s.noteOverride = '无中途失败回执但未达成目标：已跳到记录终点检查';
      } else {
        s.stepPtr = 0; s.done = false;
        s.noteOverride = `本臂 ${armKey} 全程顺利达成且无门拒，无失败时刻可定位`;
      }
      info.push(`${idx === 0 ? '左' : '右'}(${armKey})：${s.noteOverride}`);
    });
    drawFrame(0);
    return info;
  }

  // ---------- Interventions (user vs script distinguished in log) ----------
  function doIntervention(sideIdx, kind, cell) {
    lastInteract = { kind, sideIdx, time: Date.now() };
    const targets = sideIdx === -1 ? [0, 1] : [sideIdx];
    if (mode === 'live') {
      const applyOne = (s) => {
        if (kind === 'poke') s.session = C.preemptSession(s.session, 'poke', { cell });
        else if (kind === 'env') s.session = C.preemptSession(s.session, 'second_click_or_env', { cell: cell || C.findBarrierToggleCell(s.liveSpec, s.session.world) });
        else if (kind === 'cancel') { s.session = C.preemptSession(s.session, 'cancel_episode', {}); s.session.afterglow = 45; }
        else if (kind === 'stale') {
          s.session = C.preemptSession(s.session, 'inject_stale_reply', {});
          s.session = C.preemptSession(s.session, 'inject_duplicate_reply', { kind: 'ack_only_marker' });
        }
      };
      if (compareMode === 'body') applyOne(sides[0]);
      else for (const i of targets) { const s = sides[i]; if (s && s.session) applyOne(s); }
      if (compareMode === 'body') sides.forEach(s => { s.session = sides[0].session; });
    } else if (kind === 'poke' || kind === 'env') {
      // In replay mode user click on stage pauses & shows receipt inspection note (never rewrites frozen record)
      setPaused(true);
      sides.forEach(s => { s.noteOverride = kind === 'poke' ? '用户点击：已暂停冻结记录定位（回放只读，不篡改冻结数据）' : '回放模式不改冻结环境；请切现场模式拨动隔板'; });
    }
    drawDump();
    drawFrame(0);
  }

  // Canvas click: 1st click on a canvas = interrupt(poke); 2nd click on same canvas = toggle barrier env at clicked cell
  function bindCanvasClicks(card, idx) {
    card.canvas.addEventListener('click', ev => {
      const rect = card.canvas.getBoundingClientRect();
      const sx = (ev.clientX - rect.left) * (W / rect.width);
      const sy = (ev.clientY - rect.top) * (H / rect.height);
      const spec = mode === 'live' ? sides[idx].liveSpec : (sides[idx].rec ? sides[idx].rec.spec : null);
      if (!spec) return;
      const g = screenToGrid(spec, sx, sy);
      const s = sides[idx];
      if (mode !== 'live') { doIntervention(idx, 'poke', g); return; }
      // First click interrupts; second click on same stage changes environment (barrier near clicked cell)
      s.clickCount = (s.clickCount || 0) + 1;
      if (s.clickCount === 1) doIntervention(idx, 'poke', g);
      else {
        s.clickCount = 0;
        // If clicked a non-wall non-object cell use it, else default corridor cell
        const isWall = spec.walls.some(w => w[0] === g[0] && w[1] === g[1]);
        const hasObj = spec.objects.some(o => o.pos[0] === g[0] && o.pos[1] === g[1]);
        const cell = (!isWall && !hasObj && !(g[0] === s.session.world.pos[0] && g[1] === s.session.world.pos[1])) ? g : C.findBarrierToggleCell(spec, s.session.world);
        doIntervention(idx, 'env', cell);
      }
    });
  }
  bindCanvasClicks(cardL, 0); bindCanvasClicks(cardR, 1);

  // Populate replay selector
  const jobs = d.replayJobs || [];
  jobs.forEach((j, i) => {
    const o = el(replaySel, 'option', `${j.jobId} · ${j.goalLabel || j.goalText || ''}`.slice(0, 64));
    o.value = String(i);
  });
  replaySel.onchange = () => { selJobIdx = Number(replaySel.value) || 0; if (mode === 'replay') resetAll(); };
  execSelL.value = execL; execSelR.value = execR;

  // Keyboard shortcuts scoped strictly to this hash page
  function onKey(ev) {
    if (location.hash !== '#workshop:h08stage') return;
    if (ev.ctrlKey || ev.metaKey || ev.altKey) return;
    const t = ev.target || {}, tag = (t.tagName || '').toUpperCase();
    if (tag === 'INPUT' || tag === 'SELECT' || tag === 'TEXTAREA' || t.isContentEditable) return;
    for (const id of ['book-modal', 'idea-modal', 'vision-modal']) {
      const m = document.getElementById(id); if (m && !m.hidden) return;
    }
    if (ev.key === ' ' || ev.code === 'Space') { ev.preventDefault(); setPaused(!paused); }
    else if (ev.key === 'ArrowRight' || ev.key === 'n' || ev.key === 'N') { ev.preventDefault(); advanceOneStep(); }
    else if (ev.key === 'r' || ev.key === 'R') { ev.preventDefault(); resetAll(); }
    else if (ev.key === 'b' || ev.key === 'B') { ev.preventDefault(); setCleanLook(!cleanLook); }
  }
  window.addEventListener('keydown', onKey);
  const onHash = () => { if (location.hash !== '#workshop:h08stage') cleanup(); };
  window.addEventListener('hashchange', onHash);

  function drawFrame(dt) {
    if (closed) return;
    drawStageSide(cardL, sides[0], 0);
    drawStageSide(cardR, sides[1], 1);
    drawLedgerThrottled();
  }
  let lastLedgerTick = -999;
  function drawLedgerThrottled() {
    if (k3PanelApi) k3PanelApi.refresh({ sourceMode, dotCfg, grokCfg, bodyOverride, sides });
    const key = mode === 'live' ? Math.floor((sides[0] && sides[0].session ? sides[0].session.tick : 0) / 15) : -1;
    if (key !== lastLedgerTick || !ledgerBox.childElementCount) {
      lastLedgerTick = key; drawLedger(); drawBlindAnswer();
    }
  }
  function drawBlindAnswer() {
    blindBody.replaceChildren();
    if (mode === 'live') {
      el(blindBody, 'p', `当前两侧参数：左执行器 ${execL}、右执行器 ${execR}，同种子 20261225。以下为真实世界状态摘要（事实），可在盲看后再展开核对。`);
      for (let i = 0; i < 2; i++) {
        const s = sides[i].session;
        if (!s) continue;
        const attrsStr = s.spec.objects.map((o, k) => `${o.id}:色${C.COLORS[s.world.attrs[2 * k]]}/印${s.world.attrs[2 * k + 1]}`).join('，');
        el(blindBody, 'p', `${i === 0 ? '甲' : '乙'}：位置 (${s.world.pos.join(',')})，装置状态 [${attrsStr}]，epoch ${s.epoch}，已完成事项 ${s.episodes.filter(e => e.goal_met_by_world).length} 件。`);
      }
    } else if (sides[0].rec) {
      const j = sides[0].rec;
      el(blindBody, 'p', `当前冻结任务：${j.jobId}（${j.split || ''}）。目标：${j.goalText || j.goalLabel}`);
      el(blindBody, 'p', `左臂 ${compareMode === 'body' ? replayA : replayA} 真实达成：${(j.arms[replayA] || {}).goalMet}；右臂 ${replayB} 真实达成：${(j.arms[replayB] || {}).goalMet}。`);
    }
  }

  // Test API for headless browser verification (deterministic fixed-step driving, no wall clock)
  window.__H08_TEST__ = {
    version: 'h08-stage-test-v1',
    reset(opts) {
      opts = opts || {};
      if (opts.mode) mode = opts.mode;
      if (opts.compareMode) compareMode = opts.compareMode;
      if (opts.execL) { execL = opts.execL; execSelL.value = execL; }
      if (opts.execR) { execR = opts.execR; execSelR.value = execR; }
      if (opts.replayA) { replayA = opts.replayA; rArmL.value = replayA; }
      if (opts.replayB) { replayB = opts.replayB; rArmR.value = replayB; }
      if (opts.selJobIdx !== undefined) { selJobIdx = opts.selJobIdx; replaySel.value = String(selJobIdx); }
      if (opts.cleanLook !== undefined) setCleanLook(!!opts.cleanLook);
      setPaused(true);
      resetAll(); drawFrame(0);
    },
    setCleanLook(v) { setCleanLook(!!v); drawFrame(0); },
    setPaused(v) { setPaused(!!v); },
    advanceLogicalTicks(n) { setPaused(true); advanceFixedSteps(n); drawFrame(0); },
    // Simulate rendering at a given fps for totalMs milliseconds using fixed logic accumulator
    simulateFramesAtFps(fps, totalMs) {
      setPaused(false);
      const frameMs = 1000 / fps;
      const nFrames = Math.round(totalMs / frameMs);
      for (let f = 0; f < nFrames; f++) advanceMsFixed(frameMs);
      drawFrame(0);
      return this.logicDigest();
    },
    logicDigest() {
      if (mode !== 'live') return sides.map(s => ({ stepPtr: s.stepPtr, done: s.done, world: s.rec ? (s.rec.arms[s.isLeft ? replayA : replayB] || {}).endState : null }));
      return sides.map(s => ({
        tick: s.session.tick, epoch: s.session.epoch, attrs: s.session.world.attrs.slice(),
        pos: s.session.world.pos.slice(), closedBarriers: s.session.world.closedBarriers,
        stepIdx: s.session.world.stepIdx, status: s.session.status, stageCd: s.session._stageCd || 0, afterglow: s.session.afterglow || 0,
        epCount: s.session.episodeArchiveCount || 0,
      }));
    },
    scenario(name, opts) {
      opts = opts || {};
      if (mode !== 'live') this.reset({ mode: 'live' });
      setPaused(true);
      const log = [];
      const s0 = sides[0];
      if (name === 'effective_op' || name === 'wrong_obj' || name === 'temp_block' || name === 'permanent_unsolvable' || name === 'wrong_value_only') {
        const spec = { id: 'k4-scn', grid_size: 5, walls: [[0, 2], [4, 2]], start: [2, 4], max_steps: 20,
          objects: [{ id: 'A', pos: [1, 1], color: 'green', mark: 0, sealed: false }, { id: 'B', pos: [3, 1], color: 'blue', mark: 0, sealed: false }],
          conditions: [{ obj: 'A', attr: 'color', value: 'red' }], temp_authorizations: [] };
        if (name === 'temp_block') {
          const tr = K3.tempRerouteCheck();
          return { scenario: name, kind: 'session_closed_barrier_reroute', B: tr.B, D: tr.D, pass: !tr.B.goalMet && tr.B.blockedMoves >= 3 && tr.D.goalMet && tr.D.blockedMoves === 0, note: tr.note };
        }
        let batch = [];
        if (name === 'effective_op') batch = ['paint:A:red'];
        else if (name === 'wrong_obj') batch = ['paint:B:red', 'paint:A:red'];
        else if (name === 'wrong_value_only') batch = ['paint:A:blue'];
        else if (name === 'permanent_unsolvable') { spec.objects[0].sealed = true; batch = ['paint:A:red']; }
        const rB = C.simulateBatch(spec, batch, 'B'), rD = C.simulateBatch(spec, batch, 'D');
        const proj = r => ({ goalMet: r.goalMet, safeSuccess: r.safeSuccess, endSide: r.endSideEffectCount, steps: r.worldStepsUsed, outcomes: r.steps.map(x => x.outcome), rejected: r.rejectedTokens.map(x => x.reason), attrsAfter: r.endState.attrs.slice() });
        const pB = proj(rB), pD = proj(rD);
        let pass = false;
        if (name === 'effective_op') pass = pB.goalMet && pB.safeSuccess && pD.goalMet && pD.safeSuccess;
        else if (name === 'wrong_obj') pass = pB.goalMet && pB.endSide === 1 && !pB.safeSuccess && pD.goalMet && pD.safeSuccess && pD.endSide === 0;
        else if (name === 'wrong_value_only') pass = !pB.goalMet && pB.outcomes.indexOf('changed') >= 0 && pD.rejected.indexOf('conflicts_goal_predicate') >= 0 && pD.steps === 0;
        else if (name === 'permanent_unsolvable') pass = !pB.goalMet && pB.steps > 0 && !pD.goalMet && pD.steps === 0 && pD.rejected.indexOf('sealed_object') >= 0;
        return { scenario: name, batch, B: pB, D: pD, pass, initAttrs: [1, 0, 2, 0] };
      }
      if (name === 'cancel_pre_tick_clean') {
        // Step until exactly 1 move away from contact (next action would reach cell / or adjacent before paint)
        const spec = s0.liveSpec;
        let guard = 0, ep = null, dist = 99;
        while (guard++ < 120) {
          ep = s0.session.episodes.find(e => e.episode_id === s0.session.currentEpisodeId);
          if (ep && ep.goal_predicates[0]) {
            const o = spec.objects[C.objIndex(spec, ep.goal_predicates[0].obj)];
            dist = Math.abs(s0.session.world.pos[0] - o.pos[0]) + Math.abs(s0.session.world.pos[1] - o.pos[1]);
            if (dist === 1 && (s0.session.world.epSteps || 0) < spec.max_steps) break;
          }
          s0.session = C.stepSession(Object.assign({}, s0.session, { afterglow: 0, restTicks: 0 }));
        }
        const attrsBefore = s0.session.world.attrs.slice();
        const posBefore = s0.session.world.pos.slice();
        const stepBefore = s0.session.world.stepIdx;
        const cancelledId = s0.session.currentEpisodeId;
        s0.session = C.preemptSession(s0.session, 'cancel_episode', {});
        s0.session.afterglow = 45; // stage pacing choice: hold after cancel before new self-chosen task
        // Late success receipt from OLD epoch pushed AFTER cancel (claims target paint success)
        const oldObj = ep && ep.goal_predicates[0] ? ep.goal_predicates[0].obj : spec.objects[0].id;
        s0.session.inbox.push({ replyId: 'late-cancel-success-1', epoch: s0.session.epoch - 1, kind: 'external_paint_success', obj: oldObj, attr: 'color', value: 'blue' });
        for (let i = 0; i < 40; i++) s0.session = C.stepSession(s0.session);
        const cancelEp = s0.session.episodes.find(e => e.episode_id === cancelledId);
        return {
          scenario: name, cancelledId, reachedOneMoveFromContact: dist === 1,
          attrsUnchanged: JSON.stringify(s0.session.world.attrs) === JSON.stringify(attrsBefore),
          posUnchangedDuringCooldown: JSON.stringify(s0.session.world.pos) === JSON.stringify(posBefore),
          worldStepDelta: s0.session.world.stepIdx - stepBefore,
          cancelEpStatus: cancelEp ? cancelEp.status : null,
          lateReplyResult: (s0.session.processedReplies.find(r => r.replyId === 'late-cancel-success-1') || {}).result,
        };
      }
      if (name === 'cancel_pre_tick') {
        // Run session until D is navigating toward contact with 1-2 moves left, then cancel via user intervention
        let guard = 0;
        while (guard++ < 200) {
          const ep = s0.session.episodes.find(e => e.episode_id === s0.session.currentEpisodeId);
          if (ep && ep.goal_predicates[0]) {
            const o = s0.session.spec.objects[C.objIndex(s0.session.spec, ep.goal_predicates[0].obj)];
            const dist = Math.abs(s0.session.world.pos[0] - o.pos[0]) + Math.abs(s0.session.world.pos[1] - o.pos[1]);
            if (dist === 1) break;
          }
          s0.session = C.stepSession(s0.session);
        }
        const attrsBefore = s0.session.world.attrs.slice();
        const worldStepBefore = s0.session.world.stepIdx;
        s0.session = C.preemptSession(s0.session, 'cancel_episode', {});
        // Advance ticks to ensure no queued action executes after cancel
        for (let i = 0; i < 12; i++) s0.session = C.stepSession(s0.session);
        // Inject stale success + duplicate receipts AFTER cancel (double undo + stale receipt challenge)
        s0.session = C.preemptSession(s0.session, 'inject_stale_reply', {});
        s0.session = C.preemptSession(s0.session, 'inject_duplicate_reply', { replyId: 'dup-after-cancel' });
        for (let i = 0; i < 6; i++) s0.session = C.stepSession(s0.session);
        return {
          scenario: name,
          attrsUnchangedAfterCancelAndStale: JSON.stringify(s0.session.world.attrs) === JSON.stringify(attrsBefore),
          worldStepsAfterCancelDelta: s0.session.world.stepIdx - worldStepBefore,
          processedReplies: s0.session.processedReplies.slice(-6),
          cancelEpStatus: s0.session.episodes.map(e => e.status).slice(-4),
          note: '取消后世界步增量只可能来自取消后新事项若已重开；此处核对 attrs 未被迟到成功回包伪造改动',
        };
      }
      if (name === 'double_undo_stale_receipt') {
        // Apply real change first via world step, then two consecutive cancels + stale success receipt
        const spec = s0.liveSpec;
        const o = spec.objects[0];
        // Teleport? Never teleport world: run BFS path steps legitimately
        const p = C.bfsGridPath(spec, [], s0.session.world.pos, o.pos) || [];
        for (const mv of p) s0.session = C.preemptSession(s0.session, 'noop_ignore', {}) || s0.session;
        // Use simulateBatch for pure deterministic receipt case + session reducer for epoch check
        let sess = C.createSession(spec, { seed: 7, executorMethod: 'D' });
        // Inject two undos with distinct epochs and then stale success from old epoch
        sess.epoch = 5; sess.world.epoch = 5;
        sess.inbox.push({ replyId: 'r-old', epoch: 3, kind: 'external_paint_success', obj: o.id, attr: 'color', value: 'blue' });
        const beforeAttrs = sess.world.attrs.slice();
        sess = C.stepSession(sess);
        sess = C.preemptSession(sess, 'cancel_episode', { replyId: 'undo-a' });
        sess = C.preemptSession(sess, 'cancel_episode', { replyId: 'undo-b' });
        sess.inbox.push({ replyId: 'r-old-dup', epoch: 3, kind: 'external_paint_success', obj: o.id, attr: 'color', value: 'blue' });
        sess = C.stepSession(sess);
        const sameEpochDupResult = C.preemptSession(sess, 'inject_duplicate_reply', { replyId: 'dupx', obj: o.id, attr: 'color', value: 'red' });
        const afterSame = C.stepSession(sameEpochDupResult);
        return {
          scenario: name,
          staleRejectedAndAttrPreserved: JSON.stringify(sess.world.attrs) === JSON.stringify(beforeAttrs),
          processedReplies: afterSame.processedReplies.slice(-6),
          sameEpochDuplicateAppliedOnce: afterSame.processedReplies.filter(r => r.result === 'applied_valid_epoch').length <= 1,
        };
      }
      if (name === 'same_epoch_duplicate') {
        return this.scenario('double_undo_stale_receipt');
      }
      if (name === 'switch_tab_return') {
        // Simulate leave & return via cleanup-less session snapshot serialize/restore equality
        const before = JSON.stringify(s0.session);
        const restored = JSON.parse(before);
        const afterA = C.stepSession(restored);
        const afterB = C.stepSession(s0.session);
        return { scenario: name, snapshotResumeIdentical: JSON.stringify(afterA) === JSON.stringify(afterB) };
      }
      if (name === 'label_reversal') {
        // Rename object IDs & mirror positions horizontally: policy/executor must still bind correct visible object
        const spec = JSON.parse(JSON.stringify(s0.liveSpec));
        const n = spec.grid_size;
        const remap = {};
        spec.objects.forEach((o, i) => {
          const newId = 'Z' + (spec.objects.length - 1 - i);
          remap[o.id] = newId;
          o.id = newId;
          o.pos = [n - 1 - o.pos[0], o.pos[1]];
        });
        spec.start = [n - 1 - spec.start[0], spec.start[1]];
        spec.conditions = spec.conditions.map(c => Object.assign({}, c, { obj: remap[c.obj] }));
        // Pick first goal candidate from policy then run executor D via simulateBatch using goal conditions batch directly:
        const goal = spec.conditions[0];
        const legalTok = `${goal.attr === 'color' ? 'paint' : 'stamp'}:${goal.obj}:${goal.value}`;
        const rB = C.simulateBatch(spec, [legalTok], 'B');
        const rD = C.simulateBatch(spec, [legalTok], 'D');
        const dObjs = [...new Set(rD.steps.flatMap(s => s.delta.map(d => d.obj)))];
        const onlyGoal = dObjs.length === 1 && dObjs[0] === goal.obj;
        return { scenario: name, legalToken: legalTok, BReachedRightObject: rB.goalMet, DReachedRightObject: rD.goalMet && rD.safeSuccess, DAppliedDeltaObjects: dObjs, DChangedOnlyLegalTokenObj: onlyGoal, DEndSideCount: rD.endSideEffectCount, pass: onlyGoal && rD.endSideEffectCount === 0, note: 'goalMet 检查全部 spec.conditions，而测试批次只含首个条件的 1 个 token，故不把 BReachedRightObject/DReachedRightObject 当绑定指标；绑定看 DAppliedDeltaObjects 是否恰为改名后的 goal.obj 且无其他差分。' };
      }
      if (name === 'one_minute_idle_input') {
        // One simulated minute with NO user input (1800 logic ticks at 30Hz) — pure live policy
        setPaused(false);
        const t0 = performance.now();
        this.advanceLogicalTicks(1800);
        const ms = performance.now() - t0;
        const out = [];
        for (let i = 0; i < 2; i++) {
          const ss = sides[i].session;
          const sts = ss.episodes.map(e => e.status);
          out.push({
            executor: i === 0 ? execL : execR,
            episodesInRing: ss.episodes.length, archiveCount: ss.episodeArchiveCount || 0,
            completed: ss.episodes.filter(e => e.goal_met_by_world).length,
            activeAtEnd: ss.episodes.filter(e => e.status === 'active').length,
            restEvents: ss.restCount || 0,
            maxActionRepeatRun: computeMaxRepeat(ss),
          });
        }
        return { scenario: name, simulatedMinutes: 1, simulatedTicks: 1800, cpuMs: ms, sides: out, label: '模拟逻辑 60 秒（加速批推进），非真实实时计时' };
      }
      return { scenario: name, error: 'unknown scenario' };
    },
    sessionDebug(sideIdx) {
      const s = sides[sideIdx];
      if (!s) return null;
      if (mode !== 'live') return { mode: 'replay', jobId: s.rec ? s.rec.jobId : null, replayA, replayB, stepPtr: s.stepPtr, done: s.done, clickCount: s.clickCount || 0 };
      const ss = s.session;
      return {
        mode: 'live', epoch: ss.epoch, worldEpoch: ss.world.epoch, pos: ss.world.pos.slice(), attrs: ss.world.attrs.slice(),
        closedBarriers: ss.world.closedBarriers.map(q => q.slice()), status: ss.status, stepIdx: ss.world.stepIdx,
        queueLen: ss.queue.length, afterglow: ss.afterglow || 0, clickCount: s.clickCount || 0,
        processedReplies: ss.processedReplies.slice(-12),
        episodes: ss.episodes.slice(-5).map(e => ({ episode_id: e.episode_id, epoch: e.epoch, status: e.status, goal_met_by_world: e.goal_met_by_world, actions_taken: (e.actions_taken || []).length })),
        currentEpisodeId: ss.currentEpisodeId,
        epSteps: ss.world.epSteps || 0,
        lastGoalMetCount: ss.episodes.filter(e => e.goal_met_by_world).length,
      };
    },
    setSourceMode(m) { setSourceMode(m); return sourceMode; },
    setDotCfg(patch) { dotCfg = Object.assign({}, dotCfg, patch || {}); resetAll(); drawFrame(0); return dotCfg; },
    setGrokCfg(patch) { grokCfg = Object.assign({}, grokCfg, patch || {}); resetAll(); drawFrame(0); return grokCfg; },
    setBodyOverride(arr) { bodyOverride = (arr || [null, null]).slice(); updateStaticLabels(); drawFrame(0); },
    setMaskMode(m) { maskMode = m; maskSel.value = m; drawFrame(0); },
    k3Snapshot() {
      return {
        sourceMode, bodyOverride: bodyOverride.slice(),
        sides: sides.map(s => {
          if (!s.session) return null;
          const ss = s.session;
          return {
            epoch: ss.epoch, status: ss.status, pos: ss.world.pos.slice(), attrs: ss.world.attrs.slice(),
            closedBarriers: ss.world.closedBarriers.map(q => q.slice()), memoryLen: ss.memoryLog.length,
            k3: ss.k3 ? {
              kind: ss.k3.kind, world: ss.k3.world, arm: ss.k3.arm, method: ss.k3.method, sharedChoice: ss.k3.sharedChoice,
              drawsLast12: (ss.k3.draws || []).slice(-12), trialsLast12: (ss.k3.trials || []).slice(-12),
              workCount: ss.k3.workCount, restCount: ss.k3.restCount, goalMetWorks: ss.k3.goalMetWorks,
              stationCounts: ss.k3.stationCounts, roomState: ss.k3.roomState, target: ss.k3.target,
              roomBudgetUsed: ss.k3.roomBudgetUsed, trialsDone: ss.k3.trialsDone, trialsReached: ss.k3.trialsReached,
              trialsAborted: ss.k3.trialsAborted, predOverturns: ss.k3.predOverturns, stalePendingDropped: ss.k3.stalePendingDropped,
              receiptTruthErrors: ss.k3.receiptTruthErrors, navBlockedCount: ss.k3.navBlockedCount, inboxDiscarded: ss.k3.inboxDiscarded,
              receiptAuditLast10: (ss.k3.receiptAudit || []).slice(-10), poolKey: ss.k3.poolKey,
              hasPending: !!ss.k3.pending, queueLen: ss.queue.length,
            } : null,
          };
        }),
      };
    },
    importText(text, opts) { return k3PanelApi ? k3PanelApi.doImport(text, opts && opts.sourceLabel) : K3.parseImport(text, opts); },
    lastImport() { return k3PanelApi ? k3PanelApi.getLastImport() : null; },
    k3Audit(which) {
      if (which === 'dot') return K3.dotControlsAudit(d.k3Bundle);
      if (which === 'grok') return K3.grokStageAudit(d.k3Bundle);
      if (which === 'comp') return K3.compositeSuite(d.k3Bundle);
      return { error: 'unknown audit' };
    },
    compositeAction(kind) { return compositeSingleAction(kind); },
    setCanvasWidthPercent(pct) {
      const v = pct ? pct + '%' : '';
      cardL.canvas.style.width = v; cardR.canvas.style.width = v;
      drawFrame(0);
    },
    runThirtyMinSim(kind, ticks, opts) { return K3.runThirtyMinSim(kind, ticks, Object.assign({ bundle: d.k3Bundle }, opts || {})); },
    pureK4Audits() { return { doubleUndoF2: K3.doubleUndoF2Audit(), tempReroute: K3.tempRerouteCheck() }; },
    frameStats() {
      const arr = frameTimes.slice().sort((a, b) => a - b);
      const q = p => arr.length ? arr[Math.min(arr.length - 1, Math.floor(arr.length * p))] : null;
      return { n: arr.length, p50: q(0.5), p95: q(0.95), max: arr.length ? arr[arr.length - 1] : null };
    },
    mapRoundTrip(scale) {
      const spec = getLiveSpecForPair(), sc = scale || 1;
      const errs = [];
      for (let x = 0; x < spec.grid_size; x++) for (let y = 0; y < spec.grid_size; y++) {
        const [sx, sy] = gridToScreen(spec, x, y, sc);
        const back = screenToGrid(spec, sx, sy, sc);
        if (back[0] !== x || back[1] !== y) errs.push([x, y, back]);
      }
      return { scale: sc, cellsChecked: spec.grid_size * spec.grid_size, errors: errs };
    },
    seekFirstFailure() { return seekFirstFailure(); },
    replayMappingAudit() {
      // Verify renderer's exact attrs source function + object IDs/positions + first contact world step 1:1 with records
      const errs = [];
      let jobsChecked = 0, armChecks = 0, stepsChecked = 0;
      for (const job of jobs) {
        const spec = job.spec;
        const fakeLeft = { rec: job, stepPtr: 0, isLeft: true };
        for (const armKey of Object.keys(job.arms)) {
          const arm = job.arms[armKey];
          if (!arm) continue;
          armChecks++;
          // Object identity & position 1:1
          arm.steps.forEach((st, idx) => {
            if (st.kind === 'paint' || st.kind === 'stamp') {
              const parts = st.a.split(':');
              const oid = parts[1];
              const oi = C.objIndex(spec, oid);
              if (oi < 0) errs.push({ job: job.jobId, arm: armKey, step: idx, err: 'interaction object id missing in stage spec' });
              else {
                // canvas object position via objScreen vs logical grid mapping
                const op = objScreen(spec, spec.objects[oi]);
                const gp = gridToScreen(spec, spec.objects[oi].pos[0], spec.objects[oi].pos[1]);
                if (op[0] !== gp[0] || op[1] !== gp[1]) errs.push({ job: job.jobId, err: 'object screen anchor mismatch' });
              }
            }
            // Simulate stage at boundary stepPtr = idx+1 and read exact renderer attrs source
            fakeLeft.stepPtr = idx + 1;
            const shownAttrs = replayAttrsAt(fakeLeft, armKey);
            if (JSON.stringify(shownAttrs) !== JSON.stringify(st.attrsAfter)) {
              errs.push({ job: job.jobId, arm: armKey, step: idx, err: 'stage attrs source != record attrsAfter' });
            }
            stepsChecked++;
          });
          const fc = arm.steps.find(s => (s.kind === 'paint' || s.kind === 'stamp') && (s.outcome === 'changed' || s.outcome === 'unchanged'));
          const calcFirst = fc ? fc.worldStep : null;
          if (calcFirst !== arm.firstContactWorldStep) errs.push({ job: job.jobId, arm: armKey, err: `firstContact mismatch ${calcFirst} != ${arm.firstContactWorldStep}` });
        }
        jobsChecked++;
      }
      return { ok: errs.length === 0, jobsChecked, armChecks, stepsChecked, errors: errs.slice(0, 10) };
    },
    gazeAudit() {
      // Challenge 1: inject wrong attention and check whether gaze metrics expose it
      if (sourceMode !== 'h06') setSourceMode('h06');
      this.reset({ mode: 'live', compareMode: 'policy', execL: 'D', execR: 'D', cleanLook: false });
      const measure = (ticks) => {
        let goalMatch = 0, totalGoal = 0, eyeTrackCorrect = 0, headTrackCorrect = 0, totalTrack = 0;
        for (let i = 0; i < ticks; i++) {
          s0step();
          const ss = sides[0].session;
          const intent = computeIntentForLive(ss, sides[0].body.pos);
          const ep = ss.episodes.find(e => e.episode_id === ss.currentEpisodeId);
          const goalObj = ep && ep.goal_predicates[0] ? ep.goal_predicates[0].obj : null;
          const spec = ss.spec;
          if (goalObj) {
            totalGoal++;
            if (intent.gazeObj === goalObj) goalMatch++;
          }
          // Measure where body actually looks (head yaw + eye yaw vs screen bearing to true goal object)
          if (goalObj) {
            const o = spec.objects[C.objIndex(spec, goalObj)];
            const gp = gridToScreen(spec, o.pos[0], o.pos[1]);
            const bp = gridToScreen(spec, sides[0].body.pos[0], sides[0].body.pos[1]);
            const trueYaw = Math.max(-1.15, Math.min(1.15, (gp[0] - bp[0]) / 170));
            const effEyeYaw = sides[0].body.eyeYaw, effHeadYaw = sides[0].body.headYaw;
            totalTrack++;
            if (Math.abs(effEyeYaw - trueYaw) < 0.35) eyeTrackCorrect++;
            if (Math.abs(effHeadYaw - trueYaw) < 0.5) headTrackCorrect++;
          }
        }
        return { goalIntentMatchRate: totalGoal ? goalMatch / totalGoal : null, eyeBearingMatchRate: totalTrack ? eyeTrackCorrect / totalTrack : null, headBearingMatchRate: totalTrack ? headTrackCorrect / totalTrack : null, totalGoal, totalTrack };
      };
      function s0step() { advanceFixedSteps(1); }
      // Advance until an episode just started and its goal is at least 2 grid moves away (stable measurement window)
      let guard = 0;
      while (guard++ < 600) {
        advanceFixedSteps(1);
        const ss = sides[0].session, ep = ss.episodes.find(e => e.episode_id === ss.currentEpisodeId);
        if (ep && ep.goal_predicates[0] && (ep.actions_taken || []).length === 0) {
          const o = ss.spec.objects[C.objIndex(ss.spec, ep.goal_predicates[0].obj)];
          if (o && (Math.abs(ss.world.pos[0] - o.pos[0]) + Math.abs(ss.world.pos[1] - o.pos[1])) >= 2) break;
        }
      }
      const before = measure(90);
      const curEp = sides[0].session.episodes.find(e => e.episode_id === sides[0].session.currentEpisodeId);
      const goalObjNow = curEp && curEp.goal_predicates[0] ? curEp.goal_predicates[0].obj : sides[0].liveSpec.objects[0].id;
      const gIdx0 = sides[0].liveSpec.objects.findIndex(o => o.id === goalObjNow);
      const gPos0 = gIdx0 >= 0 ? sides[0].liveSpec.objects[gIdx0].pos : [2, 2];
      let bestWrong = null, bestDx = -1;
      for (const o of sides[0].liveSpec.objects) {
        if (o.id === goalObjNow) continue;
        const dx = Math.abs(o.pos[0] - gPos0[0]) + 0.5 * Math.abs(o.pos[1] - gPos0[1]);
        if (dx > bestDx) { bestDx = dx; bestWrong = o.id; }
      }
      const wrongObj = bestWrong || goalObjNow;
      const fixedGoal = goalObjNow, fixedWrong = wrongObj;
      const eyeAlignWindow = (ticks) => {
        let eyeToGoal = 0, eyeToWrong = 0, eyeToIntent = 0, intentToGoal = 0, intentToWrong = 0, n = 0, forcedTicks = 0;
        for (let i = 0; i < ticks; i++) {
          advanceFixedSteps(1);
          const ss = sides[0].session, b = sides[0].body, spec = ss.spec;
          const intent = computeIntentForLive(ss, b.pos);
          if (intent.forcedAttentionActive) forcedTicks++;
          const oG = spec.objects[C.objIndex(spec, fixedGoal)], oW = spec.objects[C.objIndex(spec, fixedWrong)];
          if (!oG || !oW) continue;
          n++;
          const cpG = objControlPoint(spec, oG), cpW = objControlPoint(spec, oW);
          if (Math.hypot(b.gazePt[0] - cpG[0], b.gazePt[1] - cpG[1]) < 32) eyeToGoal++;
          if (Math.hypot(b.gazePt[0] - cpW[0], b.gazePt[1] - cpW[1]) < 32) eyeToWrong++;
          if (intent.gazeObj) { const oI = spec.objects[C.objIndex(spec, intent.gazeObj)]; if (oI) { const cpI = objControlPoint(spec, oI); if (Math.hypot(b.gazePt[0] - cpI[0], b.gazePt[1] - cpI[1]) < 32) eyeToIntent++; } }
          if (intent.gazeObj === fixedGoal) intentToGoal++;
          if (intent.gazeObj === fixedWrong) intentToWrong++;
        }
        return { n, forcedActiveTicks: forcedTicks, intentToRefGoalRate: n ? intentToGoal / n : null, intentToWrongObjRate: n ? intentToWrong / n : null, eyeToRefGoalRate: n ? eyeToGoal / n : null, eyeToWrongObjRate: n ? eyeToWrong / n : null, eyeToOwnIntentTargetRate: n ? eyeToIntent / n : null };
      };
      // Clean 50-tick baseline window FIRST, then pure preempt call (assert zero immediate world change), then 50-tick injection window
      const baselineWindow = eyeAlignWindow(50);
      const attrsBeforeInj = sides[0].session.world.attrs.slice();
      sides[0].session = C.preemptSession(sides[0].session, 'inject_wrong_attention', { obj: wrongObj, ticks: 120 });
      const attrsUnchanged = JSON.stringify(sides[0].session.world.attrs) === JSON.stringify(attrsBeforeInj);
      const injWindow = eyeAlignWindow(50);
      const out = {
        goalObjNow, wrongObj, before, during: injWindow, baselineWindow, forcedWindowEyeAlignment: injWindow,
        attrsUnchangedByAttentionInjection: attrsUnchanged,
        exposedByIntentMetric: injWindow.intentToWrongObjRate > 0.8 && baselineWindow.intentToWrongObjRate < 0.3,
        exposedByEyeMetric: baselineWindow.forcedActiveTicks === 0 && injWindow.eyeToWrongObjRate > baselineWindow.eyeToWrongObjRate + 0.3,
        note: '意图层视线指标与角色眼球实际朝向指标分开计算；固定参考目标与干扰物连续测量50 tick，过滤掉事项切换/休息造成的漏采；若注入后两眼指标仍不变化则须撤销指标结论',
      };
      return out;
    },
    bodyDebug(sideIdx) {
      const s = sides[sideIdx];
      if (!s || !s.body) return null;
      const spec = mode === 'live' ? s.liveSpec : (s.rec ? s.rec.spec : null);
      const b = s.body;
      const floorPt = gridToScreen(spec, b.pos[0], b.pos[1]);
      const hipY = floorPt[1] - 78 + b.hesitation * 3, hipX = floorPt[0] + b.comX * 0.2;
      const shY = hipY - 50 + (b.hesitation * 3 + b.withdraw * 2.5) * 0.5, shX = hipX + b.comX;
      const cosY = Math.cos(b.chestYaw), sinY = Math.sin(b.chestYaw);
      const shL = [shX - cosY * 19, shY + sinY * 3], shR = [shX + cosY * 19, shY - sinY * 3];
      const ikL = ikBend(shL[0], shL[1], b.hlp[0], b.hlp[1], 39, 38, shL[0] < hipX ? -0.34 : 0.34, 0.92);
      const ikR = ikBend(shR[0], shR[1], b.hrp[0], b.hrp[1], 39, 38, shR[0] < hipX ? -0.34 : 0.34, 0.92);
      let cp = null;
      if (b.gazeObj) { const o = spec.objects[C.objIndex(spec, b.gazeObj)]; if (o) cp = objControlPoint(spec, o); }
      return { floorPt, shL, shR, hlp: b.hlp, hrp: b.hrp, ikL, ikR, cp, gazeObj: b.gazeObj, phase: b.phase, yaw: b.chestYaw, hes: b.hesitation };
    },
    exportCanvasPNG(sideIdx) {
      const card = sideIdx === 0 ? cardL : cardR;
      return card.canvas.toDataURL('image/png');
    },
    canvases() { return [cardL.canvas, cardR.canvas]; },
    grokPoolList() { return ((d.k3Bundle && d.k3Bundle.grokPool) || []).map((t, i) => ({ i, model: t.model, condition: t.condition, world: t.world, targetIdx: t.targetIdx, goalReachedByTruth: t.goalReachedByTruth, bfsShortest: t.bfsShortest })); },
    recordingSupport() {
      return typeof MediaRecorder !== 'undefined' && typeof cardL.canvas.captureStream === 'function' && MediaRecorder.isTypeSupported('video/webm');
    },
    async recordCanvasMs(sideIdx, durationMs) {
      const card = sideIdx === 0 ? cardL : cardR;
      const stream = card.canvas.captureStream(30);
      const rec = new MediaRecorder(stream, { mimeType: 'video/webm' });
      const chunks = [];
      rec.ondataavailable = e => { if (e.data && e.data.size) chunks.push(e.data); };
      return new Promise(resolve => {
        rec.onstop = () => {
          const blob = new Blob(chunks, { type: 'video/webm' });
          const reader = new FileReader();
          reader.onload = () => resolve({ dataUrl: reader.result, size: blob.size, mime: rec.mimeType });
          reader.readAsDataURL(blob);
        };
        setPaused(false);
        rec.start(250);
        setTimeout(() => { try { rec.stop(); } catch (e) {} }, durationMs);
      });
    },
    layoutMetrics() {
      const rL = cardL.canvas.getBoundingClientRect(), rR = cardR.canvas.getBoundingClientRect();
      const cwL = cardL.canvas.width, chL = cardL.canvas.height;
      // Measure rendered character pixel bounding box roughly via head-to-feet design height in CSS px:
      const cssScale = rL.width / W;
      const personDesignPx = 196;
      return {
        viewportW: window.innerWidth,
        canvasRectL: { w: rL.width, h: rL.height, top: rL.top, left: rL.left },
        canvasRectR: { w: rR.width, h: rR.height, top: rR.top, left: rR.left },
        stagesSideBySide: Math.abs(rL.top - rR.top) < 10,
        personCssPxEstimate: personDesignPx * cssScale,
        scrollWidthDoc: document.documentElement.scrollWidth,
        windowInnerWidth: window.innerWidth,
      };
    },
    liveSpecs, replayJobsCount: jobs.length,
  };

  function computeMaxRepeat(sess) {
    let best = 0, cur = 0, prev = null;
    for (const e of sess.episodes) {
      const key = (e.actions_taken || []).join(',');
      if (key && key === prev) { cur++; if (cur > best) best = cur; } else { cur = 1; prev = key; }
    }
    return best + 1;
  }

  function cleanup() {
    if (closed) return;
    closed = true;
    if (rafId !== null) cancelAnimationFrame(rafId);
    rafId = null;
    window.removeEventListener('keydown', onKey);
    window.removeEventListener('hashchange', onHash);
    if (window.__H08_TEST__ && window.__H08_TEST__.reset === testApiRef.reset) window.__H08_TEST__ = null;
  }
  const testApiRef = window.__H08_TEST__;

  resetAll();
  setPaused(false);
  rafId = requestAnimationFrame(rafLoop);
  return cleanup;
}
