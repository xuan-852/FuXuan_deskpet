'use strict';
/* 穷观星纬 v3 (B+C)：纯 Canvas2D 三层视差星云 + 穷观星菱构图 + LOD 渐进披露 + 平滑 Fly-To 深入星系 + 惯性拖拽缩放 */

function initTree(root, treeData, openBookById, isRelease){
  const head = el(root, 'div', null, 'sec-head tree-head-sub');
  const titleBox = el(head, 'div');
  el(titleBox, 'div', 'CONSTELLATION CHART', 'sec-eyebrow');
  el(titleBox, 'h1', isRelease ? '演进 · 她如何来到你的桌面' : '演进 · 穷观星纬星图');
  el(titleBox, 'p', isRelease
    ? '以「穷观星菱」勾勒从透明小窗到三维陪伴的星象。悬停显现子星，拖拽漫游，滚轮缩放，点击深入星系。'
    : '从最早的点击换图到桌面与洞天。回放历程，或选中一颗主星，查看沿途保留下来的能力。');

  const tools = el(head, 'div', null, 'tree-tools');
  const btnExpand = el(tools, 'button', '显现全部标签', 'pill-btn');
  const btnCollapse = el(tools, 'button', '极简星象', 'pill-btn active');
  const btnReset = el(tools, 'button', '复位全景', 'pill-btn');

  const layout = el(root, 'div', null, 'tree-layout');
  const stage = el(layout, 'div', null, 'tree-stage');
  const canvasWrap = el(stage, 'div', null, 'tree-canvas-wrap');
  canvasWrap.style.position = 'relative';
  canvasWrap.style.height = 'min(68vh, 660px)';
  canvasWrap.style.minHeight = '460px';

  const cv = document.createElement('canvas');
  cv.id = 'tree-chart-canvas';
  cv.style.cssText = 'position:absolute;inset:0;width:100%;height:100%;display:block;cursor:grab;touch-action:none;';
  cv.setAttribute('role', 'img');
  cv.setAttribute('aria-label', '符玄桌宠穷观星纬交互星图');
  canvasWrap.appendChild(cv);

  const backPill = el(canvasWrap, 'button', '← 飞回全景星纬 (Esc)', 'tree-back-pill');
  backPill.hidden = true;
  const diveHint = el(canvasWrap, 'div', '拖拽漫游 · 滚轮缩放 · 悬停显子星 · 双击飞入星系', 'tree-dive-hint');

  // Timeline bar
  const tlBar = el(stage, 'div', null, 'tl-bar');
  const tlPlay = el(tlBar, 'button', '▶ 演进回放', 'tl-play');
  const tlTrack = el(tlBar, 'div', null, 'tl-track');
  const slider = document.createElement('input');
  slider.type = 'range'; slider.min = '0'; slider.max = String(treeData.stages.length - 1);
  slider.value = String(treeData.stages.length - 1);
  slider.setAttribute('aria-label', '演进时间轴');
  tlTrack.appendChild(slider);
  const ticks = el(tlTrack, 'div', null, 'tl-ticks');
  const tickEls = treeData.stages.map((s, i) => {
    const sp = el(ticks, 'span', isRelease ? String(i + 1).padStart(2, '0') : s.tick);
    sp.onclick = () => { stopPlay(); setStage(i); };
    return sp;
  });
  const lastSt = treeData.stages[treeData.stages.length - 1];
  const tlDate = el(tlBar, 'div', isRelease ? (lastSt.releaseDate || lastSt.date) : lastSt.date, 'tl-date');

  const drawer = el(layout, 'aside', null, 'tree-drawer');

  // ===== B: Bespoke «穷观星菱 / 符玄额饰» Asymmetric Constellation Coordinates =====
  // World space centered at (0, 0), roughly spanning x:[-470, 470], y:[-290, 290]
  const constellationPos = {
    'src-c':       { x: -168, y:  232, lAlign: 'left',   lx: -26, ly: 4 },
    'era-l2d':     { x:  -92, y:  142, lAlign: 'left',   lx: -26, ly: 4 },
    'era-cel':     { x:   36, y:   82, lAlign: 'right',  lx:  28, ly: 4 },
    'main-3d':     { x:    0, y:  -12, lAlign: 'bottom', lx:   0, ly: 44 }, // HERO: Obsidian Singularity
    'goal-spring': { x:   58, y: -214, lAlign: 'top',    lx:   0, ly: -32 }, // HERO: Polar Star
    'mod-motion':  { x: -214, y:  -34, lAlign: 'left',   lx: -26, ly: 4 },
    'mod-auto':    { x: -348, y: -116, lAlign: 'top',    lx:   0, ly: -22 },
    'mod-role':    { x: -118, y: -158, lAlign: 'left',   lx: -26, ly: 4 },
    'mod-cloth':   { x:  222, y:  -26, lAlign: 'right',  lx:  26, ly: 4 },
    'mod-chat':    { x:  336, y: -136, lAlign: 'top',    lx:   0, ly: -22 },
    'mod-courtyard': { x: 138, y: -146, lAlign: 'right', lx:  26, ly: 4 }
  };

  // Fallback mapping for any extra nodes not in bespoke layout
  const nodePos = {};
  for(const n of treeData.nodes){
    nodePos[n.id] = constellationPos[n.id] || { x: (n.x - 550) * 0.9, y: (n.y - 340) * 0.85, lAlign: 'bottom', lx: 0, ly: 28 };
  }

  // Deterministic satellite coordinates (tight halo clusters around parent in panorama; wide ellipse when zoomed)
  const kidsOf = id => treeData.children.filter(c => c.parent === id);
  const childOffset = {};
  for(const n of treeData.nodes){
    const kids = kidsOf(n.id);
    kids.forEach((ch, idx) => {
      const baseAngle = -Math.PI * 0.82 + (idx / Math.max(1, kids.length)) * Math.PI * 2 + (n.x >= 550 ? -0.25 : 0.45);
      const distPano = 56 + (idx % 2) * 18;
      childOffset[ch.id] = {
        angle: baseAngle,
        dx: Math.cos(baseAngle) * distPano,
        dy: Math.sin(baseAngle) * distPano * 0.78,
        idx, count: kids.length
      };
    });
  }

  const byId = Object.fromEntries(treeData.nodes.map(n => [n.id, n]));
  const cById = Object.fromEntries(treeData.children.map(c => [c.id, c]));
  const nodeLabel = n => (isRelease && n.releaseLabel) ? n.releaseLabel : n.label;
  const nodeSub = n => (isRelease && n.releaseSub) ? n.releaseSub : (n.sub || '');
  const nodeDesc = n => (isRelease && n.releaseDesc) ? n.releaseDesc : (n.desc || '');
  const nodeStatus = n => (isRelease && n.releaseStatus) ? n.releaseStatus : (n.status || '');
  const nodeMetrics = n => (isRelease && n.releaseMetrics) ? n.releaseMetrics : (n.metrics || []);

  const starMetaDark = {
    'src-c':       { code: 'ORIG-01', rCode: '序', col: '#D8C094', role: '源初星', rRole: '起点', tier: 2 },
    'era-l2d':     { code: 'ERA-02',  rCode: '贰', col: '#C9B2F2', role: '双曜星', rRole: '立绘', tier: 2 },
    'era-cel':     { code: 'ERA-03',  rCode: '叁', col: '#A4DDD6', role: '启明星', rRole: '三维', tier: 2 },
    'main-3d':     { code: 'CORE-00', rCode: '枢', col: '#F6DEAA', role: '穷观奇点', rRole: '核心', kind: 'blackhole', tier: 1 },
    'goal-spring': { code: 'POLARIS', rCode: '望', col: '#FFF2CE', role: '北极启明', rRole: '远景', kind: 'polar', tier: 1 },
    'mod-motion':  { code: 'SYS-A',   rCode: '动', col: '#C4D4F5', role: '主星', rRole: '步态', tier: 2 },
    'mod-cloth':   { code: 'SYS-B',   rCode: '衣', col: '#E8C2D6', role: '主星', rRole: '衣发', tier: 2 },
    'mod-auto':    { code: 'SYS-C',   rCode: '感', col: '#A9E4D2', role: '主星', rRole: '感知', tier: 2 },
    'mod-chat':    { code: 'SYS-D',   rCode: '言', col: '#F2D6AA', role: '主星', rRole: '对话', tier: 2 },
    'mod-role':    { code: 'SYS-E',   rCode: '双', col: '#DCC8FA', role: '双子联星', rRole: '扩展', kind: 'binary', tier: 2 },
    'mod-courtyard': { code: 'GAI-01', rCode: '阁', col: '#AEE6DF', role: '洞天星', rRole: '书阁', tier: 2 }
  };
  const starMetaLight = {
    'src-c': '#8B682C', 'era-l2d': '#6A4492', 'era-cel': '#2A7168', 'main-3d': '#8A5F1A',
    'goal-spring': '#A67218', 'mod-motion': '#3D5F9C', 'mod-cloth': '#9A4362',
    'mod-auto': '#287058', 'mod-chat': '#996422', 'mod-role': '#6A469B', 'mod-courtyard': '#27796E'
  };
  function getMeta(id){
    const isLight = document.documentElement.dataset.theme === 'light';
    const d = starMetaDark[id] || { code: 'STAR', rCode: '星', col: '#C9B2F2', role: '星辰', rRole: '节点', tier: 2 };
    return {
      code: isRelease ? d.rCode : d.code,
      role: isRelease ? d.rRole : d.role,
      kind: d.kind, tier: d.tier || 2,
      col: (isLight && starMetaLight[id]) ? starMetaLight[id] : d.col
    };
  }

  // ===== C: Camera State (Smooth Damped Fly-To + Inertial Pan + Zoom) =====
  const cam = { x: 0, y: -12, z: 1.0, tx: 0, ty: -12, tz: 1.0, vx: 0, vy: 0 };
  const ptr = { x: 0, y: 0, sx: 0, sy: 0, down: false, dragged: false, lastX: 0, lastY: 0, parX: 0, parY: 0 };
  let stageIdx = treeData.stages.length - 1;
  let activeId = null;          // null = pure serene panorama (no dimmed background!)
  let hoverId = null;
  let focusedSysId = null;      // Fly-To system close-up
  let showAllLabels = false;    // LOD: default false => clean starfield!
  let timer = null;
  let rafId = null;
  let clock = 0;
  let lastTs = 0;
  let width = 1000, height = 620, dpr = 1;
  let stageReveal = 1;          // smooth fade/draw when switching timeline stage
  const REDUCED = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;

  // Background parallax starfield (3 depth planes)
  const bgStars = [];
  for(let i = 0; i < 165; i++){
    const depth = (i % 3 === 0) ? 0.18 : (i % 3 === 1 ? 0.36 : 0.62);
    bgStars.push({
      x: (((i * 313 + 73) % 1000) / 1000 - 0.5) * 1800,
      y: (((i * 197 + 41) % 1000) / 1000 - 0.5) * 1150,
      r: (0.45 + (i % 4) * 0.28) * (0.7 + depth * 0.6),
      a: 0.12 + (i % 5) * 0.08,
      depth,
      tint: i % 7 === 0 ? 'lavender' : (i % 11 === 0 ? 'aqua' : 'gold'),
      phase: i * 1.37
    });
  }

  function resize(){
    dpr = Math.min(window.devicePixelRatio || 1, 2);
    width = Math.max(1, canvasWrap.clientWidth || 960);
    height = Math.max(1, canvasWrap.clientHeight || 580);
    if(cv.width !== Math.round(width * dpr) || cv.height !== Math.round(height * dpr)){
      cv.width = Math.round(width * dpr);
      cv.height = Math.round(height * dpr);
    }
  }

  // Fit base scale so the full constellation breathes nicely with generous margins
  function baseScale(){
    return Math.min(width / 1020, height / 640);
  }
  function worldToScreen(wx, wy){
    const s = baseScale() * cam.z;
    return {
      x: width * 0.5 + (wx - cam.x) * s,
      y: height * 0.5 + (wy - cam.y) * s,
      s
    };
  }
  function screenToWorld(sx, sy){
    const s = baseScale() * cam.z;
    return {
      x: cam.x + (sx - width * 0.5) / s,
      y: cam.y + (sy - height * 0.5) / s
    };
  }

  function neighborSet(id){
    const set = new Set([id]);
    for(const [a, b] of treeData.edges){
      if(a === id) set.add(b);
      if(b === id) set.add(a);
    }
    for(const ch of treeData.children){
      if(ch.parent === id) set.add(ch.id);
      if(ch.id === id) set.add(ch.parent);
    }
    return set;
  }

  function stopPlay(){
    if(timer){ clearInterval(timer); timer = null; }
    tlPlay.classList.remove('playing');
    tlPlay.textContent = '▶ 演进回放';
  }

  function renderDrawer(node){
    drawer.replaceChildren();
    if(!node){
      el(drawer, 'span', '全景星纬', 'td-status');
      el(drawer, 'h2', isRelease ? '符玄桌宠 · 演进星象' : '穷观星菱 · 全景总览');
      el(drawer, 'p', '悬停任意主星即可浮现所属子星与星轨；点击查看详细档案，再点一次或双击平滑飞入该星系内部。', 'td-desc');
      const mw = el(drawer, 'div', null, 'td-metrics');
      el(mw, 'span', '拖拽漫游', 'td-chip');
      el(mw, 'span', '滚轮缩放', 'td-chip');
      el(mw, 'span', 'Esc 复位', 'td-chip');
      return;
    }
    const sm = getMeta(node.id);
    const stText = nodeStatus(node);
    el(drawer, 'span', (sm ? sm.code + ' · ' + sm.role : '子星节点') + (stText ? ' · ' + stText : ''), 'td-status');
    el(drawer, 'h2', nodeLabel(node));
    const subText = nodeSub(node);
    if(subText) el(drawer, 'div', subText, 'td-sub');
    if(typeof node.pct === 'number'){
      const bw = el(drawer, 'div', null, 'td-bar-wrap');
      const bl = el(bw, 'div', null, 'td-bar-lbl');
      el(bl, 'span', '当前阶段推进度'); el(bl, 'b', node.pct + '%');
      const bar = el(bw, 'div', null, 'td-bar');
      const fill = el(bar, 'i'); fill.style.width = node.pct + '%';
    }
    el(drawer, 'p', nodeDesc(node), 'td-desc');
    const ms = nodeMetrics(node);
    if(ms.length){
      const mw = el(drawer, 'div', null, 'td-metrics');
      for(const m of ms) el(mw, 'span', m, 'td-chip');
    }
    const acts = el(drawer, 'div', null, 'pg-links');
    if(!isRelease && node.id === 'goal-spring'){
      el(acts, 'a', '查看六段体验与验收 →', 'pill-btn').href = '#first-star';
    }
    const kids = kidsOf(node.id);
    if(focusedSysId !== node.id && kids.length && byId[node.id]){
      const diveBtn = el(acts, 'button', `飞入星系（${kids.length} 颗子星）↗`, 'td-btn');
      diveBtn.onclick = () => flyToSystem(node.id);
    } else if(focusedSysId === node.id){
      const bk = el(acts, 'button', '← 飞回全景星纬', 'td-btn');
      bk.onclick = flyToOverview;
    }
    if(node.bookId){
      const bkBtn = el(acts, 'button', isRelease ? '翻阅相关书卷 →' : '翻阅《格物志》专著 →', 'pill-btn');
      bkBtn.onclick = () => openBookById(node.bookId);
    }
  }

  function flyToSystem(id){
    const p = nodePos[id];
    if(!p) return;
    stopPlay();
    focusedSysId = id;
    activeId = id;
    cam.tx = p.x; cam.ty = p.y; cam.tz = 2.45;
    cam.vx = 0; cam.vy = 0;
    backPill.hidden = false;
    diveHint.textContent = '星系近景 · ' + nodeLabel(byId[id]) + ' · Esc 飞回全景';
    renderDrawer(byId[id]);
  }

  function flyToOverview(clearActive){
    focusedSysId = null;
    cam.tx = 0; cam.ty = -12; cam.tz = 1.0;
    cam.vx = 0; cam.vy = 0;
    backPill.hidden = true;
    diveHint.textContent = '拖拽漫游 · 滚轮缩放 · 悬停显子星 · 双击飞入星系';
    if(clearActive){ activeId = null; renderDrawer(null); }
    else if(activeId && cById[activeId]){ activeId = cById[activeId].parent; renderDrawer(byId[activeId]); }
  }

  function setStage(idx){
    const next = Math.max(0, Math.min(treeData.stages.length - 1, idx));
    if(next !== stageIdx) stageReveal = 0;
    stageIdx = next;
    slider.value = String(stageIdx);
    tickEls.forEach((te, i) => te.classList.toggle('on', i === stageIdx));
    const st = treeData.stages[stageIdx];
    tlDate.textContent = isRelease ? (st.releaseDate || st.date) : st.date;
    if(focusedSysId && !st.primaryIds.includes(focusedSysId)) flyToOverview(false);
    if(stageIdx < treeData.stages.length - 1){
      activeId = st.focus;
      renderDrawer(byId[activeId] || null);
    }
  }

  // Exact world position of a child star (tight cluster in overview, wider graceful orbit when zoomed into parent)
  function getChildWorldPos(ch){
    const par = nodePos[ch.parent];
    const info = childOffset[ch.id];
    const expand = (focusedSysId === ch.parent) ? 1.72 : (activeId === ch.parent || hoverId === ch.parent ? 1.24 : 1.0);
    return {
      x: par.x + info.dx * expand,
      y: par.y + info.dy * expand
    };
  }

  function drawLineWithGap(ctx, x1, y1, x2, y2, gap1, gap2, color, lw, dash){
    const dx = x2 - x1, dy = y2 - y1;
    const len = Math.hypot(dx, dy);
    if(len <= gap1 + gap2 + 2) return;
    const ux = dx / len, uy = dy / len;
    ctx.save();
    ctx.beginPath();
    if(dash) ctx.setLineDash(dash);
    ctx.moveTo(x1 + ux * gap1, y1 + uy * gap1);
    ctx.lineTo(x2 - ux * gap2, y2 - uy * gap2);
    ctx.strokeStyle = color;
    ctx.lineWidth = lw;
    ctx.stroke();
    ctx.restore();
  }

  function drawCelestialBody(ctx, sx, sy, s, node, meta, isHero, isSel, isHover, alpha, isLight){
    ctx.save();
    ctx.translate(sx, sy);
    ctx.globalAlpha = alpha;
    const pulse = REDUCED ? 1 : (0.94 + Math.sin(clock * 1.8 + sx * 0.01) * 0.06);

    if(meta.kind === 'blackhole'){
      const R = 17.5 * s;
      // Wide ambient gravitational glow
      const halo = ctx.createRadialGradient(0, 0, R * 0.6, 0, 0, R * 4.4);
      halo.addColorStop(0, isLight ? 'rgba(155,116,42,0.28)' : 'rgba(242,216,155,0.34)');
      halo.addColorStop(0.38, isLight ? 'rgba(104,68,148,0.12)' : 'rgba(142,102,204,0.16)');
      halo.addColorStop(1, 'rgba(0,0,0,0)');
      ctx.fillStyle = halo;
      ctx.beginPath(); ctx.arc(0, 0, R * 4.4, 0, Math.PI * 2); ctx.fill();

      // Back warped accretion disk
      ctx.save(); ctx.rotate(-0.26);
      ctx.strokeStyle = isLight ? 'rgba(158,118,46,0.52)' : 'rgba(245,212,140,0.68)';
      ctx.lineWidth = Math.max(1.1, 1.8 * s);
      ctx.beginPath(); ctx.ellipse(0, 0, R * 2.55, R * 0.56, 0, Math.PI, Math.PI * 2); ctx.stroke();
      ctx.strokeStyle = isLight ? 'rgba(104,68,148,0.26)' : 'rgba(195,165,240,0.32)';
      ctx.lineWidth = Math.max(0.7, 0.9 * s);
      ctx.setLineDash([7 * s, 6 * s]);
      ctx.beginPath(); ctx.ellipse(0, 0, R * 3.0, R * 0.68, 0, 0, Math.PI * 2); ctx.stroke();
      ctx.restore();

      // Crisp photon ring + pure obsidian event horizon
      ctx.shadowColor = isLight ? 'rgba(158,118,46,0.45)' : 'rgba(246,222,168,0.85)';
      ctx.shadowBlur = 16 * s;
      ctx.strokeStyle = isLight ? '#8A5F1A' : '#FAE5B2';
      ctx.lineWidth = Math.max(1.2, 1.8 * s);
      ctx.beginPath(); ctx.arc(0, 0, R * 1.12, 0, Math.PI * 2); ctx.stroke();
      ctx.shadowBlur = 0;

      ctx.fillStyle = isLight ? '#1B1424' : '#040307';
      ctx.beginPath(); ctx.arc(0, 0, R * 0.98, 0, Math.PI * 2); ctx.fill();

      // Front luminous accretion sweep
      ctx.save(); ctx.rotate(-0.26);
      ctx.strokeStyle = isLight ? '#9D7226' : '#FFF2CC';
      ctx.lineWidth = Math.max(1.2, 2.0 * s);
      ctx.beginPath(); ctx.ellipse(0, 0, R * 2.55, R * 0.56, 0, 0, Math.PI); ctx.stroke();
      ctx.restore();

      // Minimal astrolabe tick lines
      if(isSel || isHover){
        ctx.strokeStyle = isLight ? 'rgba(138,95,26,0.5)' : 'rgba(242,216,155,0.55)';
        ctx.lineWidth = 0.9;
        ctx.beginPath(); ctx.arc(0, 0, R * 1.85, 0, Math.PI * 2); ctx.stroke();
      }
      ctx.restore();
      return R * 1.6;
    }

    if(meta.kind === 'polar'){
      const R = 9.5 * s * pulse;
      const halo = ctx.createRadialGradient(0, 0, 1, 0, 0, R * 5.2);
      halo.addColorStop(0, isLight ? 'rgba(166,114,24,0.62)' : 'rgba(255,248,220,0.88)');
      halo.addColorStop(0.28, isLight ? 'rgba(196,148,58,0.22)' : 'rgba(234,200,124,0.34)');
      halo.addColorStop(1, 'rgba(0,0,0,0)');
      ctx.fillStyle = halo;
      ctx.beginPath(); ctx.arc(0, 0, R * 5.2, 0, Math.PI * 2); ctx.fill();

      // JWST razor-sharp 4-point diffraction spikes
      const sp = 34 * s;
      ctx.strokeStyle = isLight ? 'rgba(154,110,32,0.72)' : 'rgba(255,244,208,0.92)';
      ctx.lineWidth = Math.max(0.9, 1.3 * s);
      ctx.beginPath(); ctx.moveTo(-sp, 0); ctx.lineTo(sp, 0); ctx.moveTo(0, -sp); ctx.lineTo(0, sp); ctx.stroke();
      ctx.strokeStyle = isLight ? 'rgba(154,110,32,0.36)' : 'rgba(242,216,155,0.45)';
      ctx.lineWidth = 0.8;
      ctx.beginPath(); ctx.moveTo(-sp * 0.36, -sp * 0.36); ctx.lineTo(sp * 0.36, sp * 0.36);
      ctx.moveTo(sp * 0.36, -sp * 0.36); ctx.lineTo(-sp * 0.36, sp * 0.36); ctx.stroke();

      ctx.fillStyle = isLight ? '#A67218' : '#FFFDF5';
      ctx.beginPath(); ctx.arc(0, 0, R * 0.72, 0, Math.PI * 2); ctx.fill();
      ctx.restore();
      return 22 * s;
    }

    if(meta.kind === 'binary'){
      const R = 17 * s;
      ctx.strokeStyle = isLight ? 'rgba(106,70,155,0.36)' : 'rgba(220,200,250,0.32)';
      ctx.lineWidth = 0.9;
      ctx.setLineDash([3 * s, 5 * s]);
      ctx.beginPath(); ctx.arc(0, 0, R, 0, Math.PI * 2); ctx.stroke();
      ctx.setLineDash([]);
      const ang = REDUCED ? 0 : clock * 0.48;
      const x1 = Math.cos(ang) * R * 0.48, y1 = Math.sin(ang) * R * 0.48;
      const x2 = -x1, y2 = -y1;
      ctx.shadowBlur = 12 * s;
      ctx.shadowColor = isLight ? 'rgba(106,70,155,0.45)' : 'rgba(220,200,250,0.85)';
      ctx.fillStyle = isLight ? '#6A469B' : '#E6D4FF';
      ctx.beginPath(); ctx.arc(x1, y1, 4.8 * s, 0, Math.PI * 2); ctx.fill();
      ctx.shadowColor = isLight ? 'rgba(40,112,88,0.45)' : 'rgba(164,242,216,0.85)';
      ctx.fillStyle = isLight ? '#287058' : '#B2F5DE';
      ctx.beginPath(); ctx.arc(x2, y2, 3.8 * s, 0, Math.PI * 2); ctx.fill();
      ctx.shadowBlur = 0;
      ctx.restore();
      return R;
    }

    // Minimalist luminous star (Tier 2 — deliberately calmer than Hero singularity!)
    const core = (isSel || isHover ? 6.2 : 4.6) * s;
    const haloR = (isSel || isHover ? 20 : 14) * s;
    const g = ctx.createRadialGradient(0, 0, 1, 0, 0, haloR * 2.1);
    g.addColorStop(0, meta.col);
    g.addColorStop(0.28, isLight ? 'rgba(138,100,42,0.18)' : 'rgba(210,192,240,0.22)');
    g.addColorStop(1, 'rgba(0,0,0,0)');
    ctx.fillStyle = g;
    ctx.beginPath(); ctx.arc(0, 0, haloR * 2.1, 0, Math.PI * 2); ctx.fill();

    ctx.strokeStyle = isSel ? (isLight ? '#8A5F1A' : '#F6DEAA') : meta.col;
    ctx.globalAlpha = alpha * (isSel || isHover ? 0.92 : 0.42);
    ctx.lineWidth = isSel ? 1.35 : 0.85;
    ctx.beginPath(); ctx.arc(0, 0, haloR, 0, Math.PI * 2); ctx.stroke();

    if(isSel || isHover){
      ctx.setLineDash([2.5, 4.5]);
      ctx.beginPath(); ctx.arc(0, 0, haloR + 7 * s, 0, Math.PI * 2); ctx.stroke();
      ctx.setLineDash([]);
    }

    // Crisp pinpoint flare + white hot center
    ctx.globalAlpha = alpha;
    const fl = core * 2.4;
    ctx.strokeStyle = meta.col;
    ctx.lineWidth = 0.75;
    ctx.beginPath(); ctx.moveTo(-fl, 0); ctx.lineTo(fl, 0); ctx.moveTo(0, -fl); ctx.lineTo(0, fl); ctx.stroke();
    ctx.fillStyle = meta.col;
    ctx.beginPath(); ctx.arc(0, 0, core, 0, Math.PI * 2); ctx.fill();
    ctx.fillStyle = '#FFFFFF';
    ctx.beginPath(); ctx.arc(0, 0, core * 0.44, 0, Math.PI * 2); ctx.fill();
    ctx.restore();
    return haloR;
  }

  function renderFrame(ts){
    if(document.hidden || root.hidden){ rafId = null; return; }
    const dt = Math.min(0.05, lastTs ? (ts - lastTs) / 1000 : 0.016);
    lastTs = ts;
    if(!REDUCED) clock += dt;

    // Smooth camera spring & inertia
    if(!ptr.down){
      cam.tx += cam.vx; cam.ty += cam.vy;
      cam.vx *= 0.86; cam.vy *= 0.86;
      if(Math.abs(cam.vx) < 0.02) cam.vx = 0;
      if(Math.abs(cam.vy) < 0.02) cam.vy = 0;
    }
    const lerp = REDUCED ? 1 : (1 - Math.exp(-8.5 * dt));
    cam.x += (cam.tx - cam.x) * lerp;
    cam.y += (cam.ty - cam.y) * lerp;
    cam.z += (cam.tz - cam.z) * lerp;
    stageReveal = Math.min(1, stageReveal + dt * 2.2);

    resize();
    const ctx = cv.getContext('2d');
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

    const isLight = document.documentElement.dataset.theme === 'light';
    // Layer 0: Deep atmospheric nebula backdrop
    ctx.fillStyle = isLight ? '#F4EDE0' : '#08060F';
    ctx.fillRect(0, 0, width, height);

    const neb1 = ctx.createRadialGradient(width * 0.48 - ptr.parX * 12, height * 0.48 - ptr.parY * 8, 20, width * 0.5, height * 0.5, Math.max(width, height) * 0.65);
    if(isLight){
      neb1.addColorStop(0, 'rgba(185,147,79,0.12)');
      neb1.addColorStop(0.55, 'rgba(110,74,154,0.06)');
      neb1.addColorStop(1, 'rgba(244,237,224,0)');
    } else {
      neb1.addColorStop(0, 'rgba(92,62,148,0.22)');
      neb1.addColorStop(0.45, 'rgba(28,52,72,0.12)');
      neb1.addColorStop(1, 'rgba(8,6,15,0)');
    }
    ctx.fillStyle = neb1; ctx.fillRect(0, 0, width, height);

    // Layer 1: Parallax distant starfield
    for(const st of bgStars){
      const px = width * 0.5 + (st.x - cam.x * st.depth - ptr.parX * 26 * st.depth) * (baseScale() * (0.85 + 0.15 * cam.z));
      const py = height * 0.5 + (st.y - cam.y * st.depth - ptr.parY * 18 * st.depth) * (baseScale() * (0.85 + 0.15 * cam.z));
      if(px < -10 || px > width + 10 || py < -10 || py > height + 10) continue;
      const tw = REDUCED ? 1 : (0.72 + Math.sin(clock * 0.9 + st.phase) * 0.28);
      ctx.globalAlpha = st.a * tw * (isLight ? 0.55 : 1);
      ctx.fillStyle = isLight ? '#8A6732' : (st.tint === 'lavender' ? '#CCB9F4' : (st.tint === 'aqua' ? '#A0DFD8' : '#F2DDA8'));
      ctx.beginPath(); ctx.arc(px, py, st.r, 0, Math.PI * 2); ctx.fill();
    }
    ctx.globalAlpha = 1;

    // Layer 2: Rotating celestial degree compass anchored on the Singularity
    const origin = worldToScreen(0, -12);
    const compassCol = isLight ? '138,100,42' : '217,184,114';
    ctx.save();
    ctx.translate(origin.x, origin.y);
    for(const [rr, op, dash] of [[126, 0.10, [2, 7]], [238, 0.08, null], [358, 0.065, [5, 11]]]){
      ctx.strokeStyle = `rgba(${compassCol},${op})`;
      ctx.lineWidth = 0.85;
      ctx.setLineDash(dash || []);
      ctx.beginPath(); ctx.arc(0, 0, rr * origin.s, 0, Math.PI * 2); ctx.stroke();
    }
    ctx.setLineDash([]);
    ctx.rotate(REDUCED ? 0 : clock * 0.012);
    for(let deg = 0; deg < 360; deg += 15){
      const a = deg * Math.PI / 180;
      const r0 = 238 * origin.s, len = deg % 45 === 0 ? 10 : 5;
      ctx.strokeStyle = `rgba(${compassCol},${deg % 90 === 0 ? 0.22 : 0.10})`;
      ctx.lineWidth = deg % 90 === 0 ? 1.0 : 0.65;
      ctx.beginPath();
      ctx.moveTo(Math.cos(a) * (r0 - len * 0.5), Math.sin(a) * (r0 - len * 0.5));
      ctx.lineTo(Math.cos(a) * (r0 + len * 0.5), Math.sin(a) * (r0 + len * 0.5));
      ctx.stroke();
    }
    ctx.restore();

    // Determine visible stage nodes & spotlight focus
    const st = treeData.stages[stageIdx];
    const visP = new Set(st.primaryIds);
    const visC = new Set(st.childIds);
    const focusKey = focusedSysId || hoverId || activeId;
    const focusSet = focusKey ? neighborSet(focusKey) : null;

    // Draw constellation filaments with clean endpoint gaps (NEVER cutting through text/cores!)
    for(const [a, b] of treeData.edges){
      if(!visP.has(a) || !visP.has(b)) continue;
      const na = nodePos[a], nb = nodePos[b];
      if(!na || !nb) continue;
      const p1 = worldToScreen(na.x, na.y);
      const p2 = worldToScreen(nb.x, nb.y);
      const isTrunk = byId[a]?.kind === 'trunk' && byId[b]?.kind === 'trunk';
      const isLit = focusKey && (a === focusKey || b === focusKey);
      const dim = focusKey && !isLit;
      const baseOp = isLit ? 0.85 : (dim ? 0.12 : (isTrunk ? 0.48 : 0.26));
      const col = isLit
        ? (isLight ? `rgba(146,102,28,${baseOp})` : `rgba(244,218,154,${baseOp})`)
        : (isTrunk ? (isLight ? `rgba(146,108,42,${baseOp})` : `rgba(222,192,126,${baseOp})`)
                   : (isLight ? `rgba(104,70,152,${baseOp})` : `rgba(186,166,232,${baseOp})`));
      drawLineWithGap(ctx, p1.x, p1.y, p2.x, p2.y, 26 * p1.s, 26 * p2.s, col, (isLit ? 1.65 : (isTrunk ? 1.25 : 0.9)) * Math.min(1.3, p1.s), null);
    }

    // Draw subtle orbital ring when zoomed into a system
    if(focusedSysId && nodePos[focusedSysId]){
      const fp = worldToScreen(nodePos[focusedSysId].x, nodePos[focusedSysId].y);
      const kids = kidsOf(focusedSysId);
      kids.forEach((ch, idx) => {
        const info = childOffset[ch.id];
        const dist = Math.hypot(info.dx, info.dy) * 1.72 * fp.s;
        ctx.strokeStyle = `rgba(${compassCol},0.22)`;
        ctx.lineWidth = 0.85;
        ctx.setLineDash([4, 7]);
        ctx.beginPath(); ctx.ellipse(fp.x, fp.y, dist, dist * 0.78, 0, 0, Math.PI * 2); ctx.stroke();
      });
      ctx.setLineDash([]);
    }

    // Draw child satellite micro-stars (LOD: labels ONLY appear on hover / active / focused / expand-all!)
    for(const ch of treeData.children){
      if(!visC.has(ch.id) || !visP.has(ch.parent)) continue;
      const wp = getChildWorldPos(ch);
      const pp = worldToScreen(nodePos[ch.parent].x, nodePos[ch.parent].y);
      const cp = worldToScreen(wp.x, wp.y);
      const isParentFocused = (focusedSysId === ch.parent || hoverId === ch.parent || activeId === ch.parent);
      const isSelfFocused = (hoverId === ch.id || activeId === ch.id);
      const dim = focusKey && !isParentFocused && !isSelfFocused && !showAllLabels;
      const op = dim ? 0.14 : (isParentFocused || isSelfFocused ? 0.96 : 0.56);

      drawLineWithGap(ctx, pp.x, pp.y, cp.x, cp.y, 20 * pp.s, 7 * cp.s,
        isParentFocused ? (isLight ? 'rgba(146,102,28,0.42)' : 'rgba(242,216,155,0.42)') : (isLight ? 'rgba(104,70,152,0.18)' : 'rgba(186,166,232,0.18)'),
        0.75, [2, 5]);

      ctx.save();
      ctx.globalAlpha = op * stageReveal;
      const r = (isSelfFocused ? 4.4 : (focusedSysId === ch.parent ? 3.8 : 2.3)) * Math.max(0.85, Math.min(1.35, cp.s));
      ctx.fillStyle = isSelfFocused ? (isLight ? '#8A5F1A' : '#FFF0C2') : (isLight ? '#6A4492' : '#E6DDF7');
      ctx.shadowColor = isLight ? 'rgba(106,68,146,0.3)' : 'rgba(232,214,255,0.75)';
      ctx.shadowBlur = isSelfFocused ? 10 : 5;
      ctx.beginPath(); ctx.arc(cp.x, cp.y, r, 0, Math.PI * 2); ctx.fill();
      ctx.shadowBlur = 0;

      // Progressive Disclosure: only render child text when relevant or user explicitly asks!
      if(showAllLabels || isParentFocused || isSelfFocused || cam.z > 1.55){
        ctx.font = `${isSelfFocused ? 600 : 500} ${focusedSysId === ch.parent ? 12.5 : 11}px "Microsoft YaHei UI", sans-serif`;
        const right = childOffset[ch.id].dx >= 0;
        ctx.textAlign = right ? 'left' : 'right';
        ctx.textBaseline = 'middle';
        ctx.lineWidth = 4;
        ctx.strokeStyle = isLight ? 'rgba(244,237,224,0.92)' : 'rgba(8,6,15,0.9)';
        ctx.strokeText(ch.label, cp.x + (right ? r + 7 : -(r + 7)), cp.y);
        ctx.fillStyle = isSelfFocused ? (isLight ? '#6E4810' : '#F8E3AA') : (isLight ? '#3B2F48' : '#DDD2EE');
        ctx.fillText(ch.label, cp.x + (right ? r + 7 : -(r + 7)), cp.y);
      }
      ctx.restore();
    }

    // Draw primary constellation stars (Tier 1 vs Tier 2 clear brightness hierarchy)
    for(const n of treeData.nodes){
      if(!visP.has(n.id)) continue;
      const meta = getMeta(n.id);
      const pos = nodePos[n.id];
      const sp = worldToScreen(pos.x, pos.y);
      const isHero = meta.tier === 1;
      const isSel = activeId === n.id || focusedSysId === n.id;
      const isHov = hoverId === n.id;
      const inFocus = !focusSet || focusSet.has(n.id);
      const alpha = (!inFocus ? 0.18 : (isHero || isSel || isHov ? 1.0 : 0.78)) * stageReveal;

      const r = drawCelestialBody(ctx, sp.x, sp.y, Math.max(0.72, Math.min(1.5, sp.s)), n, meta, isHero, isSel, isHov, alpha, isLight);

      // Clean minimalist label with safe offset & backdrop halo (no subtitle clutter unless active/hovered!)
      ctx.save();
      ctx.globalAlpha = alpha;
      const title = nodeLabel(n);
      ctx.font = `${isHero || isSel ? 700 : 600} ${isHero ? 14 : 12.5}px "STSong", "Songti SC", "Microsoft YaHei UI", serif`;
      ctx.textBaseline = 'middle';
      ctx.lineWidth = 5;
      ctx.strokeStyle = isLight ? 'rgba(244,237,224,0.94)' : 'rgba(8,6,15,0.92)';
      const offX = pos.lx * Math.min(1.2, sp.s), offY = pos.ly * Math.min(1.2, sp.s);
      ctx.textAlign = (pos.lAlign === 'left' ? 'right' : (pos.lAlign === 'right' ? 'left' : 'center'));
      const tx = sp.x + offX, ty = sp.y + offY;
      ctx.strokeText(title, tx, ty);
      ctx.fillStyle = isHero || isSel ? (isLight ? '#231A2D' : '#FFF4D8') : (isLight ? '#32283E' : '#EAE2F5');
      ctx.fillText(title, tx, ty);

      // Show designation code / subtitle ONLY on hover, select, hero, or expand-all
      if(showAllLabels || isSel || isHov){
        const subLine = meta.code + (nodeSub(n) ? ' · ' + nodeSub(n) : '');
        ctx.font = `500 10px Consolas, ui-monospace, monospace`;
        ctx.strokeText(subLine, tx, ty + 16);
        ctx.fillStyle = isLight ? '#7A6852' : '#A99EC0';
        ctx.fillText(subLine, tx, ty + 16);
      }
      ctx.restore();
    }

    rafId = requestAnimationFrame(renderFrame);
  }

  function wake(){
    if(!rafId && !root.hidden && !document.hidden){
      lastTs = 0;
      rafId = requestAnimationFrame(renderFrame);
    }
  }

  // ===== Pointer Hit Testing & Interactions =====
  function hitTest(sx, sy){
    const st = treeData.stages[stageIdx];
    const visP = new Set(st.primaryIds);
    const visC = new Set(st.childIds);
    for(const n of treeData.nodes){
      if(!visP.has(n.id)) continue;
      const p = worldToScreen(nodePos[n.id].x, nodePos[n.id].y);
      if(Math.hypot(sx - p.x, sy - p.y) <= 28 * Math.min(1.3, p.s)) return { type: 'node', item: n };
    }
    for(const ch of treeData.children){
      if(!visC.has(ch.id) || !visP.has(ch.parent)) continue;
      const wp = getChildWorldPos(ch);
      const p = worldToScreen(wp.x, wp.y);
      if(Math.hypot(sx - p.x, sy - p.y) <= 14) return { type: 'child', item: ch };
    }
    return null;
  }

  function getPos(ev){
    const rect = cv.getBoundingClientRect();
    return { x: ev.clientX - rect.left, y: ev.clientY - rect.top };
  }

  cv.addEventListener('pointerdown', ev => {
    const p = getPos(ev);
    ptr.down = true; ptr.dragged = false;
    ptr.sx = p.x; ptr.sy = p.y; ptr.lastX = p.x; ptr.lastY = p.y;
    cam.vx = 0; cam.vy = 0;
    cv.style.cursor = 'grabbing';
    cv.setPointerCapture?.(ev.pointerId);
  });
  cv.addEventListener('pointermove', ev => {
    const p = getPos(ev);
    ptr.parX = (p.x / Math.max(1, width) - 0.5) * 2;
    ptr.parY = (p.y / Math.max(1, height) - 0.5) * 2;
    if(ptr.down){
      const dx = p.x - ptr.lastX, dy = p.y - ptr.lastY;
      if(Math.hypot(p.x - ptr.sx, p.y - ptr.sy) > 5) ptr.dragged = true;
      const s = baseScale() * cam.z;
      cam.tx -= dx / s; cam.ty -= dy / s;
      cam.vx = -dx / s * 0.45; cam.vy = -dy / s * 0.45;
      ptr.lastX = p.x; ptr.lastY = p.y;
      return;
    }
    const hit = hitTest(p.x, p.y);
    hoverId = hit ? hit.item.id : null;
    cv.style.cursor = hit ? 'pointer' : 'grab';
  });
  cv.addEventListener('pointerup', ev => {
    const p = getPos(ev);
    const wasDrag = ptr.dragged;
    ptr.down = false; cv.style.cursor = 'grab';
    if(wasDrag) return;
    const hit = hitTest(p.x, p.y);
    if(!hit){
      if(focusedSysId) return;
      activeId = null; renderDrawer(null); return;
    }
    stopPlay();
    if(hit.type === 'node'){
      const n = hit.item;
      if(activeId === n.id && kidsOf(n.id).length && focusedSysId !== n.id){
        flyToSystem(n.id);
      } else {
        activeId = n.id; renderDrawer(n);
      }
    } else {
      const ch = hit.item, par = byId[ch.parent];
      activeId = ch.id;
      renderDrawer({ label: ch.label, sub: '星簇子星 · 隶属 ' + nodeLabel(par), status: '子星细节', desc: ch.desc, bookId: par.bookId });
    }
  });
  cv.addEventListener('dblclick', ev => {
    const p = getPos(ev);
    const hit = hitTest(p.x, p.y);
    if(hit && hit.type === 'node' && kidsOf(hit.item.id).length) flyToSystem(hit.item.id);
  });
  cv.addEventListener('wheel', ev => {
    ev.preventDefault();
    const factor = ev.deltaY < 0 ? 1.14 : 0.88;
    cam.tz = Math.max(0.68, Math.min(3.4, cam.tz * factor));
  }, { passive: false });
  cv.addEventListener('pointerleave', () => { hoverId = null; ptr.parX = 0; ptr.parY = 0; });

  backPill.onclick = () => flyToOverview(false);
  btnReset.onclick = () => flyToOverview(true);
  btnExpand.onclick = () => { showAllLabels = true; btnExpand.classList.add('active'); btnCollapse.classList.remove('active'); };
  btnCollapse.onclick = () => { showAllLabels = false; btnCollapse.classList.add('active'); btnExpand.classList.remove('active'); flyToOverview(true); };
  slider.oninput = () => { stopPlay(); setStage(Number(slider.value)); };
  tlPlay.onclick = () => {
    if(timer){ stopPlay(); return; }
    flyToOverview(false);
    tlPlay.classList.add('playing'); tlPlay.textContent = '❚❚ 暂停';
    setStage(0);
    timer = setInterval(() => {
      if(stageIdx >= treeData.stages.length - 1){ stopPlay(); return; }
      setStage(stageIdx + 1);
    }, 2400);
  };
  window.addEventListener('keydown', ev => {
    if(ev.key === 'Escape' && (focusedSysId || activeId)) flyToOverview(true);
  });

  // Start clean: quiet panorama with NO dimming, Hero Singularity & Polar Star leading the eye!
  renderDrawer(null);
  wake();

  return {
    refreshTheme(){ wake(); },
    wake(){ wake(); }
  };
}
