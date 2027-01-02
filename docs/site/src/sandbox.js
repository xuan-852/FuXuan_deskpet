'use strict';
/* 观星游艺台：交互粒子星盘 + 求签 + 桌面初见迷你演练台 + 节气气韵预览 */

function initPlayground(root, site, pixelSrc, showToast, deskFirst=false){
  const pg = site.playground || {};
  const fortunes = pg.fortunes || [];
  const lines = pg.sandboxLines || {};
  const festivals = pg.festivals || [];

  const head = el(root, 'div', null, 'sec-head');
  const tb = el(head, 'div');
  if(!deskFirst) el(tb, 'div', 'INTERACTIVE SANCTUM', 'sec-eyebrow');
  el(tb, 'h1', deskFirst ? '桌面试玩' : '观星 · 星盘与演练台');
  el(tb, 'p', deskFirst
    ? '拖动她，打个招呼，或试试专注时怎样相处。这里的桌面是网页模拟，操作只影响本站。'
    : '轻滑拨动星尘，点击凝出星印。也可在迷你桌面体验招呼、换形态与暂停感知。');

  /* ===== 1. 全宽交互粒子星盘 ===== */
  const stage = el(root, 'div', null, 'play-stage');
  const canvas = el(stage, 'canvas');
  canvas.id = 'play-canvas';
  canvas.setAttribute('aria-label', '太卜司交互粒子星盘');

  const hud = el(stage, 'div', null, 'play-hud-top');
  const modeGroup = el(hud, 'div', null, 'seg-group');
  const modeDefs = [['weave', '织阵'], ['attract', '凝星'], ['repel', '拨弦']];
  const modeBtns = modeDefs.map(([id, label]) => {
    const b = el(modeGroup, 'button', label, 'seg-btn' + (id === 'weave' ? ' on' : ''));
    b.type = 'button';
    b.onclick = () => {
      modeBtns.forEach(x => x.classList.remove('on'));
      b.classList.add('on');
      if(astro) astro.setMode(id);
    };
    return b;
  });

  const rightHud = el(hud, 'div', null, 'seg-group');
  const presetDefs = [['quiet', '清幽'], ['mist', '星海'], ['still', '静观']];
  const presetBtns = presetDefs.map(([id, label]) => {
    const b = el(rightHud, 'button', label, 'seg-btn' + (id === 'mist' ? ' on' : ''));
    b.type = 'button';
    b.onclick = () => {
      presetBtns.forEach(x => x.classList.remove('on'));
      b.classList.add('on');
      if(astro) astro.setPreset(id);
      densityInput.value = id === 'quiet' ? '88' : (id === 'still' ? '110' : '148');
    };
    return b;
  });

  const fOverlay = el(stage, 'div', null, 'fortune-card');
  fOverlay.hidden = true;

  const ctrl = el(stage, 'div', null, 'play-controls');
  const sWrap = el(ctrl, 'label', null, 'play-slider-wrap');
  el(sWrap, 'span', '星尘疏密');
  const densityInput = document.createElement('input');
  densityInput.type = 'range'; densityInput.min = '48'; densityInput.max = '210'; densityInput.value = '148';
  sWrap.appendChild(densityInput);
  densityInput.oninput = () => { if(astro) astro.setDensity(Number(densityInput.value)); };

  el(ctrl, 'span', '移动拨动星尘 · 点击星盘凝出星印', 'play-hint');

  const drawBtn = el(ctrl, 'button', '✦ 求一签 · 问今日', 'btn-primary');
  drawBtn.type = 'button';

  let astro = deskFirst ? null : FxParticles.initPlayAstrolabe(canvas);

  let lastFortuneIdx = -1;
  function pickFortune(){
    if(!fortunes.length) return null;
    let idx = Math.floor(Math.random() * fortunes.length);
    if(fortunes.length > 1 && idx === lastFortuneIdx) idx = (idx + 1) % fortunes.length;
    lastFortuneIdx = idx;
    return fortunes[idx];
  }

  function showFortune(f){
    if(!f) return;
    fOverlay.replaceChildren();
    const cls = el(fOverlay, 'button', '×', 'fc-close');
    cls.type = 'button'; cls.setAttribute('aria-label', '关闭签文');
    cls.onclick = () => { fOverlay.hidden = true; };
    el(fOverlay, 'div', f.grade, 'fortune-grade');
    el(fOverlay, 'div', f.hex, 'fortune-hex');
    el(fOverlay, 'div', f.poem, 'fortune-poem');
    el(fOverlay, 'p', f.tip, 'fortune-tip');
    const acts = el(fOverlay, 'div', null, 'fortune-actions');
    const copyBtn = el(acts, 'button', '复制签文', 'pill-btn');
    copyBtn.type = 'button';
    copyBtn.onclick = async () => {
      const txt = `【太卜司 · ${f.grade}】${f.hex}\n${f.poem}\n${f.tip}`;
      try{ await navigator.clipboard.writeText(txt); showToast('签文已复制 ✓'); }
      catch{ showToast('请手动选中复制'); }
    };
    const again = el(acts, 'button', '再卜一签', 'oracle-btn');
    again.type = 'button';
    again.onclick = triggerFortune;
    fOverlay.hidden = false;
  }

  function triggerFortune(){
    fOverlay.hidden = true;
    if(!astro) return;
    astro.castDivination(() => showFortune(pickFortune()));
  }
  drawBtn.onclick = triggerFortune;

  /* ===== 2. 下方双栏：迷你桌面演练台 + 节庆气韵预览 ===== */
  const grid = el(root, 'div', null, 'play-grid');

  // 左：桌面初见 · 迷你交互演练台
  const simPanel = el(grid, 'div', null, 'lab-panel sheen-card');
  const sHead = el(simPanel, 'div', null, 'lab-head');
  el(sHead, 'h2', deskFirst ? '和她打个招呼' : '桌面初见 · 迷你演练台');
  el(sHead, 'small', '拖着她左右走动，或点击下方按钮体验');

  const desk = el(simPanel, 'div', null, 'desk-sim');
  const dIcons = el(desk, 'div', null, 'desk-icons');
  for(const nm of ['文档', '星历', '笔记']){
    const ic = el(dIcons, 'div', null, 'desk-icon');
    el(ic, 'i'); el(ic, 'span', nm);
  }
  const dStatus = el(desk, 'div', null, 'desk-status');
  el(dStatus, 'i', null, 'desk-dot');
  const dStatusTxt = el(dStatus, 'span', '3D 陪伴中');

  const petWrap = el(desk, 'div', null, 'desk-pet-wrap');
  const bubble = el(petWrap, 'div', lines.idle || '本座便在此处候着。', 'desk-bubble');
  const avBox = el(petWrap, 'div', null, 'desk-avatar-box');
  el(avBox, 'div', null, 'desk-aura');
  el(avBox, 'div', null, 'desk-mode-ring');
  const img = document.createElement('img');
  img.src = pixelSrc;
  img.alt = '符玄像素桌宠预览';
  img.className = 'desk-avatar';
  img.draggable = false;
  avBox.appendChild(img);
  el(petWrap, 'div', null, 'desk-shadow');

  const tbBar = el(desk, 'div', null, 'desk-taskbar');
  for(let i = 0; i < 4; i++) el(tbBar, 'span', null, 'desk-tb-dot' + (i === 1 ? ' on' : ''));
  const clock = el(tbBar, 'span', '', 'desk-tb-clock');
  function updateClock(){
    const d = new Date();
    clock.textContent = String(d.getHours()).padStart(2, '0') + ':' + String(d.getMinutes()).padStart(2, '0');
  }
  updateClock();
  setInterval(updateClock, 30000);

  let mode = '3d', focus = false, privacy = false;
  function say(text){
    bubble.textContent = text;
    bubble.classList.remove('pop');
    void bubble.offsetWidth;
    bubble.classList.add('pop');
  }
  function syncDeskStatus(){
    desk.classList.toggle('mode-2d', mode === '2d');
    desk.classList.toggle('focus-on', focus);
    desk.classList.toggle('privacy-on', privacy);
    if(privacy) dStatusTxt.textContent = '感知已暂停';
    else if(focus) dStatusTxt.textContent = (mode === '3d' ? '3D' : 'Live2D') + ' · 专注静默';
    else dStatusTxt.textContent = (mode === '3d' ? '3D' : 'Live2D') + ' · 陪伴中';
    btnMode.textContent = mode === '3d' ? '切至 Live2D (1)' : '切回 3D (2)';
    btnMode.classList.toggle('on', mode === '2d');
    btnFocus.classList.toggle('on', focus);
    btnPrivacy.classList.toggle('on', privacy);
  }

  // 水平拖拽交互
  let dragging = false, startX = 0, petPct = 50, basePct = 50, moved = false;
  petWrap.addEventListener('pointerdown', ev => {
    dragging = true; moved = false; startX = ev.clientX; basePct = petPct;
    petWrap.setPointerCapture(ev.pointerId);
  });
  petWrap.addEventListener('pointermove', ev => {
    if(!dragging) return;
    const dw = Math.max(1, desk.clientWidth);
    const dx = ev.clientX - startX;
    if(Math.abs(dx) > 4) moved = true;
    petPct = Math.max(16, Math.min(84, basePct + (dx / dw) * 100));
    petWrap.style.left = petPct.toFixed(1) + '%';
  });
  petWrap.addEventListener('pointerup', () => {
    if(!dragging) return;
    dragging = false;
    if(moved) say(lines.drag || '放到此处视野倒是清朗。');
    else say(lines.greet || '嗯？今日气色尚可。');
  });
  petWrap.addEventListener('lostpointercapture', () => { dragging = false; });

  const acts = el(simPanel, 'div', null, 'desk-actions');
  const btnGreet = el(acts, 'button', '轻点招呼', 'desk-act-btn');
  btnGreet.onclick = () => { say(lines.greet); };
  const btnF8 = el(acts, 'button', '唤回 (F8)', 'desk-act-btn');
  btnF8.onclick = () => { privacy = false; focus = false; syncDeskStatus(); say(lines.f8); };
  const btnMode = el(acts, 'button', '切至 Live2D (1)', 'desk-act-btn');
  btnMode.onclick = () => { mode = mode === '3d' ? '2d' : '3d'; syncDeskStatus(); say(mode === '3d' ? lines.mode3d : lines.mode2d); };
  const btnFocus = el(acts, 'button', '专注静默', 'desk-act-btn');
  btnFocus.onclick = () => { focus = !focus; if(focus) privacy = false; syncDeskStatus(); say(focus ? lines.focus : lines.idle); };
  const btnPrivacy = el(acts, 'button', '暂停感知 (Ctrl+Alt+F10)', 'desk-act-btn');
  btnPrivacy.onclick = () => { privacy = !privacy; syncDeskStatus(); say(privacy ? lines.privacy : lines.f8); };
  syncDeskStatus();

  // 右：传统节庆气韵切换（会柔和渲染全站星尘氛围色）
  const festPanel = el(grid, 'div', null, 'lab-panel sheen-card');
  const fHead = el(festPanel, 'div', null, 'lab-head');
  el(fHead, 'h2', '节气与节庆气韵');
  el(fHead, 'small', '全站星尘随之换色');

  const fGrid = el(festPanel, 'div', null, 'fest-grid');
  const fQuote = el(festPanel, 'div', null, 'fest-quote');

  let savedFest = 'default';
  try{ savedFest = localStorage.getItem('fx_site_festival') || 'default'; }catch{}
  const festBtns = {};

  function applyFestival(id, notify){
    const f = festivals.find(x => x.id === id) || festivals[0];
    if(!f) return;
    if(f.id === 'default'){
      document.documentElement.style.removeProperty('--accent-rgb');
      document.documentElement.style.removeProperty('--accent-b-rgb');
    } else {
      document.documentElement.style.setProperty('--accent-rgb', f.glowA);
      document.documentElement.style.setProperty('--accent-b-rgb', f.glowB);
    }
    for(const [k, btn] of Object.entries(festBtns)) btn.classList.toggle('on', k === f.id);
    fQuote.replaceChildren();
    el(fQuote, 'span', '「' + f.quote + '」');
    el(fQuote, 'small', '当前气韵 · ' + f.name);
    try{ localStorage.setItem('fx_site_festival', f.id); }catch{}
    if(notify) showToast(`已切换至「${f.name}」星尘气韵`);
  }

  for(const f of festivals){
    const b = el(fGrid, 'button', null, 'fest-btn');
    b.type = 'button';
    const sw = el(b, 'span', null, 'fest-swatch');
    sw.style.background = `radial-gradient(circle at 35% 35%, ${f.accent}, ${f.swatch})`;
    el(b, 'b', f.name);
    b.onclick = () => applyFestival(f.id, true);
    festBtns[f.id] = b;
  }
  applyFestival(savedFest, false);

  // The manual still opens with the astrolabe. The project site keeps it as
  // an optional game, with no particle loop running behind the closed drawer.
  let game;
  if(deskFirst){
    game = el(root,'details',null,'play-extra');
    const jump = el(game,'summary','观星台 · 星盘小游戏');
    el(jump,'span','拨动星尘，求一支今日签');
    game.append(stage);
    game.ontoggle = ()=>{
      if(!game.open) return;
      if(!astro) astro = FxParticles.initPlayAstrolabe(canvas);
      else astro.wake();
    };
  }
  return {
    wake: () => { if(astro && (!game || game.open)) astro.wake(); },
    pickRandomFortune: triggerFortune
  };
}
