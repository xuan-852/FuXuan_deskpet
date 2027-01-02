'use strict';
const $ = id => document.getElementById(id);
function el(parent, tag, text, cls){
  const n = document.createElement(tag);
  if(text != null) n.textContent = text;
  if(cls) n.className = cls;
  parent.appendChild(n);
  return n;
}

const PAYLOAD = JSON.parse($('site-data').textContent);
const { mode: buildMode = 'dev', site, library, assetBase = '../assets/', inlineAssets = {}, visions = [], visionsSynthesis = {}, journalPages = [] } = PAYLOAD;

function resolveImg(name){
  if(inlineAssets && inlineAssets[name]) return inlineAssets[name];
  return assetBase + name;
}

let previewRelease = false;
if(buildMode === 'dev' && !isMainlineLink(location.hash.slice(1))){
  try{ previewRelease = localStorage.getItem('fx_site_view') === 'release'; }catch{}
}
const isRelease = buildMode === 'release' || previewRelease;

// Toast helper
let toastTimer = 0;
function showToast(msg){
  const t = $('fx-toast');
  if(!t || document.body.classList.contains('cinema-mode')) return;
  t.textContent = msg;
  t.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { t.hidden = true; }, 2200);
}

// Restored festival tint (if user picked one previously)
(function restoreFestival(){
  try{
    const id = localStorage.getItem('fx_site_festival');
    if(!id || id === 'default') return;
    const f = (site.playground?.festivals || []).find(x => x.id === id);
    if(f){
      document.documentElement.style.setProperty('--accent-rgb', f.glowA);
      document.documentElement.style.setProperty('--accent-b-rgb', f.glowB);
    }
  }catch{}
})();

// Ambient subtle starlight sky
FxParticles.initAmbientSky($('fx-sky'));

// Ambiance particles toggle
const fxBtn = $('fx-btn');
let fxOn = true;
try{ if(localStorage.getItem('fx_site_particles') === 'off') fxOn = false; }catch{}
function applyFx(on){
  fxOn = on;
  FxParticles.setEnabled(on);
  fxBtn.classList.toggle('on', on);
  fxBtn.setAttribute('aria-pressed', on ? 'true' : 'false');
  try{ localStorage.setItem('fx_site_particles', on ? 'on' : 'off'); }catch{}
}
applyFx(fxOn);
fxBtn.onclick = () => {
  applyFx(!fxOn);
  showToast(fxOn ? '已开启星尘微效 ✦' : '已切换静谧无粒子模式');
};

// Theme (黛夜 default, 宣纸昼 toggle)
let treeApi = null, heroAstro = null, playApi = null;
const themeBtn = $('theme-btn');
function applyTheme(t){
  document.documentElement.dataset.theme = t;
  themeBtn.textContent = t === 'light' ? '◐' : '☼';
  themeBtn.title = t === 'light' ? '切换为黛夜' : '切换为宣纸昼';
  try{ localStorage.setItem('fx_site_theme', t); }catch{}
  if(treeApi) treeApi.refreshTheme();
  if(heroAstro) heroAstro.wake();
  if(playApi) playApi.wake();
}
let savedTheme = 'dark';
try{ savedTheme = localStorage.getItem('fx_site_theme') || 'dark'; }catch{}
applyTheme(savedTheme);
themeBtn.onclick = () => applyTheme(document.documentElement.dataset.theme === 'light' ? 'dark' : 'light');

// Dev-only toolbar controls (edition switcher & cinema mode)
const modeBtn = $('mode-btn');
const cinemaBtn = $('cinema-btn');
if(buildMode === 'dev'){
  modeBtn.hidden = false;
  modeBtn.textContent = previewRelease ? '研发版' : '分发版';
  modeBtn.classList.toggle('active', previewRelease);
  modeBtn.onclick = () => {
    try{ localStorage.setItem('fx_site_view', previewRelease ? 'dev' : 'release'); }catch{}
    if(!previewRelease && (isMainlineLink(location.hash.slice(1)) || /^#(metrics|journal|workshop)(:|$)/.test(location.hash))) location.hash = '#home';
    location.reload();
  };
  cinemaBtn.hidden = false;
  cinemaBtn.onclick = () => {
    // Drop the private page and any open editor before the first clean frame.
    if(mainline) mainline.sealPersonal();
    clearTimeout(toastTimer);
    $('fx-toast').hidden = true;
    $('fx-toast').textContent = '';
    document.body.classList.add('cinema-mode');
  };
  $('cinema-exit').onclick = () => document.body.classList.remove('cinema-mode');
  window.addEventListener('keydown', ev => {
    if(ev.key === 'Escape' && document.body.classList.contains('cinema-mode')) document.body.classList.remove('cinema-mode');
  });
}

if(isRelease){
  for(const a of document.querySelectorAll('#main-nav a[data-dev="1"]')) a.hidden = true;
  $('nav-future').textContent = '远景';
  $('footer-line').textContent = '太卜司 · 符玄桌宠 · 愿星辉伴你日常';
  document.title = '太卜司 · 符玄桌宠';
}

// Delegated gentle cursor sheen on cards
document.addEventListener('pointermove', ev => {
  const card = ev.target.closest?.('.sheen-card');
  if(!card) return;
  const r = card.getBoundingClientRect();
  card.style.setProperty('--mx', (ev.clientX - r.left) + 'px');
  card.style.setProperty('--my', (ev.clientY - r.top) + 'px');
}, { passive: true });

// 1. Build 《格物志》书阁
const libApi = initLibrary($('page-library'), library, site.decisions, isRelease, showToast);
const mainline = !isRelease && PAYLOAD.firstStar && createMainline($('page-home'), PAYLOAD.firstStar);

// 2. Build 初见 (Hero Landing with living astrolabe + daily fortune oracle)
(function buildHome(){
  if(mainline){
    heroAstro = mainline.astro;
    return;
  }
  const root = $('page-home');
  const hero = el(root, 'div', null, 'hero');
  const hCanvas = document.createElement('canvas');
  hCanvas.className = 'hero-canvas';
  hCanvas.setAttribute('aria-hidden', 'true');
  hero.appendChild(hCanvas);

  const hc = el(hero, 'div', null, 'hero-content');
  el(hc, 'div', isRelease ? (site.releaseHeroKicker || site.heroKicker) : site.heroKicker, 'kicker');
  const h1 = el(hc, 'h1');
  el(h1, 'span', '一方桌面，', 'hero-line');
  el(h1, 'span', '一位活着的太卜。', 'hero-line');
  el(hc, 'p', isRelease ? site.releaseSubtitle : site.heroSubtitle, 'hero-lead');
  const cta = el(hc, 'div', null, 'hero-cta');
  const b1 = el(cta, 'a', '✦ 把玩穷观星盘', 'btn-primary'); b1.href = '#play';
  const b2 = el(cta, 'a', '三分钟初见指南 →', 'btn-ghost');
  b2.href = '#book:book-welcome';
  b2.onclick = ev => { ev.preventDefault(); libApi.openBookById('book-welcome'); };
  el(hc, 'div', '轻点星盘背景可凝出涟漪 · 移动光标牵引星尘', 'hero-hint');

  // Right interactive oracle slip
  const oracle = el(hero, 'div', null, 'hero-oracle');
  const oHead = el(oracle, 'div', null, 'oracle-head');
  el(oHead, 'span', '今日一卜 · 穷观寄语');
  const oGrade = el(oHead, 'span', '', 'oracle-grade');
  const oBody = el(oracle, 'div', null, 'oracle-body');
  const oHex = el(oBody, 'div', '', 'oracle-hex');
  const oPoem = el(oBody, 'div', '', 'oracle-poem');
  const oTip = el(oBody, 'p', '', 'oracle-tip');
  const oFoot = el(oracle, 'div', null, 'oracle-foot');
  const oBtn = el(oFoot, 'button', '再卜一签 ↻', 'oracle-btn');
  oBtn.type = 'button';
  const oLink = el(oFoot, 'a', '去观星台玩 →', 'oracle-link'); oLink.href = '#play';

  heroAstro = FxParticles.initHeroAstrolabe(hCanvas, hero);

  const fortunes = site.playground?.fortunes || [];
  let fIdx = 0;
  function setOracle(idx, anim){
    const f = fortunes[idx];
    if(!f) return;
    if(anim){
      oBody.classList.add('flipping');
      heroAstro.pulse();
      setTimeout(() => {
        oGrade.textContent = f.grade;
        oHex.textContent = f.hex;
        oPoem.textContent = f.poem;
        oTip.textContent = f.tip;
        oBody.classList.remove('flipping');
      }, 220);
    } else {
      oGrade.textContent = f.grade;
      oHex.textContent = f.hex;
      oPoem.textContent = f.poem;
      oTip.textContent = f.tip;
    }
  }
  if(fortunes.length){
    fIdx = (new Date().getDate() + new Date().getMonth()) % fortunes.length;
    setOracle(fIdx, false);
  }
  oBtn.onclick = () => {
    if(!fortunes.length) return;
    fIdx = (fIdx + 1 + Math.floor(Math.random() * Math.max(1, fortunes.length - 1))) % fortunes.length;
    setOracle(fIdx, true);
  };

  // Version coordinate bar
  const vScale = isRelease ? (site.releaseVersionScale || site.versionScale) : site.versionScale;
  if(vScale && (vScale.stages || []).length){
    const sc = el(root, 'div', null, 'scale-bar');
    el(sc, 'span', isRelease ? '陪伴演进坐标：' : '当前版本坐标：', 'scale-label');
    vScale.stages.forEach((st, i) => {
      el(sc, 'span', st.label, 'scale-step ' + (st.state || ''));
      if(i < vScale.stages.length - 1) el(sc, 'span', '→', 'scale-arr');
    });
  }

  // First-run 3-pillar showcase (great for newcomers & clean summary for devs)
  if((site.firstRunPillars || []).length){
    const pg = el(root, 'div', null, 'pillar-grid');
    for(const p of site.firstRunPillars){
      const c = el(pg, 'button', null, 'pillar-card sheen-card');
      c.type = 'button';
      el(c, 'span', p.tag, 'pillar-tag');
      el(c, 'h3', p.title);
      el(c, 'p', p.desc);
      const kf = el(c, 'div', null, 'pillar-key');
      el(kf, 'kbd', p.key);
      el(kf, 'span', p.action === 'sandbox' ? '前往体验 →' : '查看详情 →');
      c.onclick = () => {
        if(p.action && p.action.startsWith('book:')) libApi.openBookById(p.action.slice(5));
        else location.hash = '#play';
      };
    }
  }

  // Edition-matched stats
  const sg = el(root, 'div', null, 'stat-grid');
  const stats = isRelease ? (site.releaseHeroStats || site.heroStats) : site.heroStats;
  for(const s of stats || []){
    const c = el(sg, 'div', null, 'stat-card sheen-card');
    el(c, 'div', s.value, 'stat-val');
    el(c, 'div', s.label, 'stat-lbl');
    el(c, 'div', s.sub, 'stat-sub');
  }

  // 3 clean gateways matching current edition
  const gg = el(root, 'div', null, 'gate-grid');
  const shelfCountText = isRelease ? '两层' : '三层';
  const gates = [
    ['01 / CONSTELLATION', '演进星图', isRelease
      ? '回放她从透明小窗走到三维陪伴的每一颗星辰，轻点可深入展开细节。'
      : '从纯 C 图片桌宠到 3D 具身生命体，波次动画回放每一道关键分支与里程碑。',
      '#tree', '开启星图回放 →'],
    ['02 / LIBRARY', '格物志书阁', isRelease
      ? `${shelfCountText}书阁收录《初见指南》与原理手札，支持检索、已阅印记与暖白古纸翻页。`
      : `${shelfCountText}书架摊开对开专著：迎新册、总报告、三大架构蓝图、六大核心模块与研策别册。`,
      '#library', '步入书阁翻阅 →'],
    ['03 / HORIZON', isRelease ? '远景画卷' : '灵感阁', isRelease
      ? '抢先预览统一书房双机位、鲜明情绪动作等后续构想，点亮你期待的星辰。'
      : '停放尚未开工的长远构想，配概念画作、暂缓原因与重启条件。',
      '#future', '预览概念画卷 →']
  ];
  for(const [num, title, desc, href, go] of gates){
    const a = el(gg, 'a', null, 'gate-card sheen-card'); a.href = href;
    el(a, 'span', num, 'gate-num');
    el(a, 'h3', title);
    el(a, 'p', desc);
    el(a, 'span', go, 'gate-go');
  }
})();

// 3. Build 观星游艺台 (Interactive Playground)
playApi = initPlayground($('page-play'), site, resolveImg('pixel_fuxuan.png'), showToast, !!mainline);

// 4. Build 演进星图
treeApi = initTree($('page-tree'), site.tree, libApi.openBookById, isRelease);

// 4.5 Build 纪要 · 统一前端入口（FX Journey + 验收板 + 决策/日常对照 HTML，仅研发版）
let journalApi = null;
if(!isRelease){
  journalApi = (function buildJournal(){
    const root = $('page-journal');
    const head = el(root, 'div', null, 'sec-head');
    const tb = el(head, 'div');
    el(tb, 'div', 'UNIFIED LOCAL VIEWER · DEV ONLY', 'sec-eyebrow');
    el(tb, 'h1', '研发纪要');
    el(tb, 'p', '按专题查阅项目历程、共读验收和各分支评审。实机录像从本机原位置打开。');

    const groupDefs = [
      ['all', '全部页面'],
      ['fx-journey', 'FX Journey'],
      ['board', '验收板'],
      ['decisions', '决策专题'],
      ['daily', '日常对照']
    ];
    let curGroup = 'all';
    let curQuery = '';
    let curId = journalPages[0]?.id || '';
    let expanded = false;

    const toolbar = el(root, 'div', null, 'journal-toolbar');
    const tabs = el(toolbar, 'div', null, 'journal-tabs');
    const sBox = el(toolbar, 'label', null, 'lib-search journal-search');
    el(sBox, 'span', '⌕');
    const sInput = document.createElement('input');
    sInput.type = 'search';
    sInput.placeholder = '检索标题、文件名或来源…';
    sInput.setAttribute('aria-label', '检索纪要页面');
    sBox.appendChild(sInput);

    const shell = el(root, 'div', null, 'journal-shell');
    const side = el(shell, 'aside', null, 'journal-side');
    const listWrap = el(side, 'div', null, 'journal-list');

    const viewer = el(shell, 'div', null, 'journal-viewer');
    const vBar = el(viewer, 'div', null, 'journal-vbar');
    const vMeta = el(vBar, 'div', null, 'journal-vmeta');
    const vTitle = el(vMeta, 'strong', '选择左侧页面开始浏览');
    const vPath = el(vMeta, 'span', '', 'journal-vpath');

    const vActs = el(vBar, 'div', null, 'journal-vacts');
    const reloadBtn = el(vActs, 'button', '刷新', 'pill-btn');
    reloadBtn.type = 'button';
    const zoomBtn = el(vActs, 'button', '放大视图', 'pill-btn');
    zoomBtn.type = 'button';
    const openExt = el(vActs, 'a', '新标签页 ↗', 'pill-btn journal-ext');
    openExt.target = '_blank';
    openExt.rel = 'noopener noreferrer';

    const vNote = el(viewer, 'div', '', 'journal-vnote');
    const frame = document.createElement('iframe');
    frame.className = 'journal-frame';
    frame.id = 'journal-frame';
    frame.title = '统一纪要与评审页面预览';
    frame.loading = 'lazy';
    frame.referrerPolicy = 'no-referrer';
    viewer.appendChild(frame);

    const emptyBox = el(viewer, 'div', '当前没有匹配的 HTML 页面，请先确认路径存在后重跑 python docs/site/build.py --mode dev。', 'journal-empty');
    emptyBox.hidden = true;

    function filteredPages(){
      return journalPages.filter(p => {
        if(curGroup !== 'all' && p.group !== curGroup) return false;
        if(!curQuery) return true;
        return [p.title, p.fileName, p.sourceLabel, p.groupLabel].join(' ').toLowerCase().includes(curQuery);
      });
    }

    function selectPage(id, syncHash){
      const found = journalPages.find(p => p.id === id) || filteredPages()[0] || journalPages[0];
      if(!found){
        frame.hidden = true;
        emptyBox.hidden = false;
        vTitle.textContent = '暂无收录页面';
        vPath.textContent = '';
        vNote.textContent = '';
        openExt.hidden = true;
        return;
      }
      curId = found.id;
      frame.hidden = false;
      emptyBox.hidden = true;
      openExt.hidden = false;
      vTitle.textContent = found.title;
      vPath.textContent = `${found.groupLabel} · ${found.sourceLabel} · ${found.updatedAt} · ${found.sizeKb} KiB`;
      vNote.textContent = found.note || '';
      openExt.href = found.url;
      if(frame.getAttribute('src') !== found.url){
        frame.setAttribute('src', found.url);
      }
      for(const btn of listWrap.querySelectorAll('.journal-item')){
        btn.classList.toggle('active', btn.dataset.pageId === curId);
      }
      if(syncHash && location.hash !== '#journal:' + curId){
        history.replaceState(null, '', '#journal:' + curId);
      }
    }

    function renderList(){
      if(expanded) zoomBtn.click();
      listWrap.replaceChildren();
      const rows = filteredPages();
      if(!rows.length){
        el(listWrap, 'div', '没有找到匹配的纪要。换个关键词，或切换到全部分类。', 'journal-list-empty');
        return;
      }
      for(const p of rows){
        const btn = el(listWrap, 'button', null, 'journal-item' + (p.id === curId ? ' active' : ''));
        btn.type = 'button';
        btn.dataset.pageId = p.id;
        const top = el(btn, 'div', null, 'journal-item-top');
        el(top, 'span', p.groupLabel, 'journal-badge');
        el(top, 'span', p.updatedAt, 'journal-time');
        el(btn, 'div', p.title, 'journal-item-title');
        el(btn, 'div', p.fileName, 'journal-item-file');
        btn.onclick = () => selectPage(p.id, true);
      }
    }

    const tabBtns = groupDefs.map(([id, label]) => {
      const cnt = id === 'all' ? journalPages.length : journalPages.filter(p => p.group === id).length;
      const b = el(tabs, 'button', `${label} (${cnt})`, 'pill-btn' + (id === 'all' ? ' active' : ''));
      b.type = 'button';
      b.onclick = () => {
        curGroup = id;
        tabBtns.forEach(x => x.classList.remove('active'));
        b.classList.add('active');
        renderList();
      };
      return b;
    });

    sInput.oninput = () => {
      curQuery = sInput.value.trim().toLowerCase();
      renderList();
    };
    reloadBtn.onclick = () => {
      const cur = frame.getAttribute('src');
      if(cur){ frame.setAttribute('src', 'about:blank'); setTimeout(() => frame.setAttribute('src', cur), 40); }
    };
    zoomBtn.onclick = () => {
      expanded = !expanded;
      shell.classList.toggle('expanded', expanded);
      zoomBtn.textContent = expanded ? '恢复分栏' : '放大视图';
    };

    renderList();
    let initialized = false;
    return {
      openById(id){
        initialized = true;
        if(id){
          const target = journalPages.find(p => p.id === id || p.fileName.replace(/\.html$/i, '') === id);
          if(target){ selectPage(target.id, false); return; }
        }
        selectPage(curId, false);
      },
      ensureLoaded(){
        if(!initialized){ initialized = true; selectPage(curId, false); }
      }
    };
  })();
}

// 5. Build 实证纪要 (dev only)
if(!isRelease){
  const root = $('page-metrics');
  const head = el(root, 'div', null, 'sec-head');
  const tb = el(head, 'div');
  el(tb, 'div', 'VERIFIED BENCHMARKS & LOG', 'sec-eyebrow');
  el(tb, 'h1', '实证 · 前后对比与里程碑');
  el(tb, 'p', '所有数字均来自仓库已记录的实机测试与归档报告，按修复前后直接对照，拒绝空洞形容词。');

  const fBar = el(root, 'div', null, 'bench-filters');
  const bg = el(root, 'div', null, 'bench-grid');
  const bCats = [['all', '全部指标'], ['perf', '性能与帧率'], ['motion', '物理与动作'], ['ai', '对话与缓存']];
  let curBCat = 'all';

  function renderBench(){
    bg.replaceChildren();
    for(const b of site.benchmarks || []){
      if(curBCat !== 'all' && b.cat !== curBCat) continue;
      const c = el(bg, 'div', null, 'bench-card sheen-card');
      const top = el(c, 'div', null, 'bench-top');
      el(top, 'h3', b.title);
      el(top, 'span', '改善 ~' + b.pct + '%', 'bench-pct');
      const vals = el(c, 'div', null, 'bench-vals');
      el(vals, 'span', b.before, 'bench-before');
      el(vals, 'span', '→ ' + b.after, 'bench-after');
      const tr = el(c, 'div', null, 'bench-track');
      const fl = el(tr, 'div', null, 'bench-fill ' + (b.tone || 'gold'));
      fl.style.width = b.pct + '%';
      el(c, 'p', b.note, 'bench-note');
    }
  }
  const bBtns = bCats.map(([id, label]) => {
    const b = el(fBar, 'button', label, 'pill-btn' + (id === 'all' ? ' active' : ''));
    b.type = 'button';
    b.onclick = () => {
      curBCat = id;
      bBtns.forEach(x => x.classList.remove('active'));
      b.classList.add('active');
      renderBench();
    };
    return b;
  });
  renderBench();

  const ml = el(root, 'div', null, 'ms-list');
  for(const m of site.milestones || []){
    const item = el(ml, 'div', null, 'ms-item');
    const left = el(item, 'div');
    el(left, 'div', m.ver, 'ms-ver');
    el(left, 'div', m.date, 'ms-date');
    const right = el(item, 'div', null, 'ms-body');
    el(right, 'h3', m.title);
    el(right, 'p', m.detail);
  }

  // ===== Agent 自由创造派单器 (仅研发版) =====
  const dp = el(root, 'div', null, 'dispatch-card');
  const dpHead = el(dp, 'div', null, 'dispatch-head');
  const dpTitle = el(dpHead, 'div');
  el(dpTitle, 'div', 'AGENT DISPATCH BRIEF · DEV ONLY', 'sec-eyebrow');
  el(dpTitle, 'h2', 'Agent 自由创造派单器');
  el(dpTitle, 'p', '把 Agent 当主创而不是拧螺丝的手：写清 1 句想看到的体验，勾选本轮重点准则，自动生成带反作弊底线与可证伪验收的高密度派单。');

  const dpGrid = el(dp, 'div', null, 'dispatch-grid');
  const dpForm = el(dpGrid, 'div');

  const fGoal = el(dpForm, 'div', null, 'dispatch-field');
  el(fGoal, 'label', '① 我想看到什么体验（只写画面和感受，不规定写法）');
  const goalIn = el(fGoal, 'textarea', null, 'dispatch-textarea');
  goalIn.value = '一个普通用户在桌面上开着符玄工作半小时，中途喊她一次、再继续忙，整个过程自然、有灵气、不烦人。';

  const rulesData = [
    ['一 · 番剧级表现力', '禁止只为单次录像特调；禁止牺牲全身韵律去凑某个局部指标（如锁脚压平骨盆）。', true],
    ['二 · 可靠桌面助手', '禁止忽略用户已明确答复而反复催促；禁止未经确认动用高风险工具。', false],
    ['三 · 神似自然变化', '禁止只换随机姿态、左右镜像或调倍速冒充“新增解法”。', true],
    ['四 · 独立于用户日常', '禁止用写死情境剧本或固定循环播片冒充自主意图。', true],
    ['五 · 时间连续与成长', '禁止断开真实反馈后后续行为完全不变；禁止未授权污染长期记忆。', false],
    ['六 · 长期共处与可控', '禁止抢焦点、越权读隐私或用“没报错”冒充“好看/不打扰”。', true]
  ];
  const fRules = el(dpForm, 'div', null, 'dispatch-field');
  el(fRules, 'label', '② 本轮重点押注的准则（自动绑定对应反作弊阀）');
  const chipBox = el(fRules, 'div', null, 'dispatch-chips');
  const ruleState = rulesData.map(r => r[2]);

  const fScope = el(dpForm, 'div', null, 'dispatch-field');
  el(fScope, 'label', '③ 允许改动的范围 / 分支');
  const scopeIn = el(fScope, 'input', null, 'dispatch-input');
  scopeIn.value = '独立研究分支（不碰 main 与正式 Build/DesktopPet.exe）';

  const outWrap = el(dpGrid, 'div', null, 'dispatch-out-wrap');
  const outBar = el(outWrap, 'div', null, 'dispatch-out-bar');
  el(outBar, 'span', 'GENERATED PROMPT · MARKDOWN');
  const copyBtn = el(outBar, 'button', '一键复制派单', 'pill-btn');
  copyBtn.type = 'button';
  const pre = el(outWrap, 'pre', '', 'dispatch-pre');

  function buildPrompt(){
    const goal = (goalIn.value || '').trim() || '（请填写本轮期望看到的真实体验）';
    const scope = (scopeIn.value || '').trim() || '独立研究分支（不动 main）';
    const picked = rulesData.filter((_, i) => ruleState[i]);
    const bans = picked.map(r => `- [${r[0]}] ${r[1]}`).join('\n') || '- 沿用六条高层准则与 AGENT_CONSTRAINTS 红线。';
    const txt = [
      '【我想看到什么体验】（只描述画面和感受，不规定实现手法）',
      goal,
      '',
      '【必须守住的底线】（硬约束与反作弊阀）',
      `- 范围：${scope}`,
      '- 沿用项目六条高层准则、AGENT_CONSTRAINTS 红线与记忆隔离（FU_XUAN_DATA / .test_mode）。',
      bans,
      '',
      '【怎么算你赢了】（可证伪验收）',
      '- 交一段真实桌宠尺寸的连续静音实录（不看文字也能读懂她在干嘛）。',
      '- 至少 1 组对照或反例（换起姿 / 断反馈 / 负对照后，行为真的变了）。',
      '- 诚实自曝：做成了什么、哪里还假、下一轮最值得押注的 1 个方向。',
      '',
      '【你的自由权】',
      '架构、模型、实现路径与实验顺序全部由你自主决定，不需要每步请示。连续两轮没改善就及时止损换路并留证，不要死磕。'
    ].join('\n');
    pre.textContent = txt;
  }

  rulesData.forEach((r, idx) => {
    const c = el(chipBox, 'button', r[0], 'dp-chip' + (ruleState[idx] ? ' on' : ''));
    c.type = 'button';
    c.onclick = () => {
      ruleState[idx] = !ruleState[idx];
      c.classList.toggle('on', ruleState[idx]);
      buildPrompt();
    };
  });
  goalIn.oninput = buildPrompt;
  scopeIn.oninput = buildPrompt;
  copyBtn.onclick = async () => {
    try{
      await navigator.clipboard.writeText(pre.textContent);
      copyBtn.textContent = '已复制 ✓';
      setTimeout(() => copyBtn.textContent = '一键复制派单', 1600);
    }catch{
      copyBtn.textContent = '请手动复制';
    }
  };
  buildPrompt();
}

// 6. Build 远景 / 灵感阁 (Exhibition Gallery + Wish Stars)
let showVisionById;
(function buildFuture(){
  const root = $('page-future');
  const head = el(root, 'div', null, 'sec-head');
  const tb = el(head, 'div');
  el(tb, 'div', isRelease ? 'FUTURE HORIZONS' : 'IDEAS & CONCEPTS', 'sec-eyebrow');
  el(tb, 'h1', isRelease ? '远景 · 正在酝酿的新天地' : '灵感阁 · 远期构想与概念画卷');
  el(tb, 'p', isRelease
    ? '点击画卷查看完整设想；若你特别期待某个方向，不妨轻轻点亮一颗心愿星。'
    : '还没开工但值得铭记的想法都停在这里，明确「为何暂缓」与「何时重启」。');

  let wishes = new Set();
  try{
    const raw = JSON.parse(localStorage.getItem('fx_site_wishes') || '[]');
    if(Array.isArray(raw)) wishes = new Set(raw);
  }catch{}
  function toggleWish(id, btn){
    const on = !wishes.has(id);
    if(on) wishes.add(id); else wishes.delete(id);
    try{ localStorage.setItem('fx_site_wishes', JSON.stringify([...wishes])); }catch{}
    btn.classList.toggle('on', on);
    btn.textContent = on ? '★ 已点亮心愿' : '☆ 期待';
    showToast(on ? '心愿星已记下（仅保存在本机）★' : '已取消心愿标记');
  }

  const ideas = site.ideas || [];
  const modal = $('idea-modal');
  let modalIdx = 0;

  // 四家 AI 设想 · 总结与开发反推（仅研发版，从 docs/site/visions/*.md + data/visions_synthesis.json 自动注入）
  if(!isRelease){
    const vSec = el(root, 'section', null, 'visions-panel');
    vSec.id = 'visions-section';
    const syn = visionsSynthesis || {};
    const vh = el(vSec, 'div', null, 'visions-head');
    const vt = el(vh, 'div');
    el(vt, 'div', 'FOUR AI VISIONS · SYNTHESIS & DEV GUIDANCE', 'sec-eyebrow');
    el(vt, 'h2', '四家设想 · 长期方向');
    el(vt, 'p', syn.headline || '汇总四家 AI 对符玄桌宠「桌宠 × 助手 × 屏保」三位一体的想象，提炼共识并反过来指导项目开发优先级。');
    if(PAYLOAD.workshop) el(vh,'a','四层总设计 →','pill-btn active').href = '#workshop:design';

    // Safe inline markdown renderer (ZERO innerHTML)
    function appendInline(parent, text){
      const pat = /(\*\*([^*]+)\*\*|`([^`]+)`|\[([^\]]+)\]\([^)]+\))/g;
      let last = 0, m;
      while((m = pat.exec(text)) !== null){
        if(m.index > last) parent.append(document.createTextNode(text.slice(last, m.index)));
        if(m[2] != null) el(parent, 'strong', m[2], 'vision-md-b');
        else if(m[3] != null) el(parent, 'code', m[3], 'vision-md-code');
        else if(m[4] != null) el(parent, 'span', m[4], 'vision-md-link');
        last = pat.lastIndex;
      }
      if(last < text.length) parent.append(document.createTextNode(text.slice(last)));
    }

    function splitTableRow(line){
      let s = line.trim();
      if(s.startsWith('|')) s = s.slice(1);
      if(s.endsWith('|')) s = s.slice(0, -1);
      return s.split('|').map(c => c.trim());
    }

    function renderSafeMarkdown(container, text){
      container.replaceChildren();
      const lines = (text || '').split(/\r?\n/);
      let i = 0;
      while(i < lines.length){
        const line = lines[i];
        const trimmed = line.trim();
        if(!trimmed){ i++; continue; }

        // Fenced code block
        if(trimmed.startsWith('```')){
          const buf = []; i++;
          while(i < lines.length && !lines[i].trim().startsWith('```')){ buf.push(lines[i]); i++; }
          i++;
          el(container, 'pre', buf.join('\n'), 'vision-pre');
          continue;
        }
        // Horizontal rule
        if(/^-{3,}$/.test(trimmed) || /^\*{3,}$/.test(trimmed)){
          el(container, 'hr', null, 'vision-md-hr');
          i++; continue;
        }
        // Heading
        const hMatch = trimmed.match(/^(#{1,4})\s+(.+)$/);
        if(hMatch){
          const h = el(container, 'h' + Math.min(4, hMatch[1].length + 1), null, 'vision-md-h');
          appendInline(h, hMatch[2]);
          i++; continue;
        }
        // Markdown table
        if(trimmed.includes('|') && i + 1 < lines.length && /^\s*\|?\s*[:\-]+\s*(\|\s*[:\-]+\s*)+\|?\s*$/.test(lines[i + 1])){
          const headers = splitTableRow(trimmed);
          i += 2;
          const wrap = el(container, 'div', null, 'vision-table-wrap');
          const tb = el(wrap, 'table', null, 'vision-table');
          const trH = el(el(tb, 'thead'), 'tr');
          for(const hc of headers){ const th = el(trH, 'th'); appendInline(th, hc); }
          const tbody = el(tb, 'tbody');
          while(i < lines.length && lines[i].trim().includes('|') && lines[i].trim() !== ''){
            const cells = splitTableRow(lines[i]);
            const tr = el(tbody, 'tr');
            for(let c = 0; c < headers.length; c++){
              const td = el(tr, 'td');
              appendInline(td, cells[c] || '');
            }
            i++;
          }
          continue;
        }
        // Blockquote (group consecutive > lines)
        if(trimmed.startsWith('>')){
          const qBox = el(container, 'blockquote', null, 'vision-md-quote');
          while(i < lines.length && lines[i].trim().startsWith('>')){
            const qt = lines[i].trim().replace(/^>\s?/, '');
            if(qt){ const p = el(qBox, 'p'); appendInline(p, qt); }
            i++;
          }
          continue;
        }
        // List (group consecutive bullet/ordered items)
        if(/^(?:[-*+]|\d+\.)\s+/.test(trimmed)){
          const isOrd = /^\d+\.\s+/.test(trimmed);
          const listEl = el(container, isOrd ? 'ol' : 'ul', null, 'vision-md-ul');
          while(i < lines.length && /^(?:[-*+]|\d+\.)\s+/.test(lines[i].trim())){
            const lt = lines[i].trim().replace(/^(?:[-*+]|\d+\.)\s+/, '');
            const li = el(listEl, 'li');
            appendInline(li, lt);
            i++;
          }
          continue;
        }
        // Paragraph
        const p = el(container, 'p', null, 'vision-md-p');
        appendInline(p, trimmed);
        i++;
      }
    }

    const vModal = $('vision-modal');
    let curVIdx = 0;
    const filledVisions = visions.filter(v => !v.isEmpty);
    showVisionById = id => {
      const index = filledVisions.findIndex(v => v.id === id);
      if(index >= 0) openVisionByIndex(index);
    };

    function openVisionByIndex(idx){
      if(!filledVisions.length) return;
      curVIdx = (idx + filledVisions.length) % filledVisions.length;
      const v = filledVisions[curVIdx];
      vModal.replaceChildren();
      const card = el(vModal, 'div', null, 'modal-card vision-modal-card');
      const cls = el(card, 'button', '×', 'modal-close');
      cls.type = 'button'; cls.setAttribute('aria-label', '关闭设想全文');
      cls.onclick = () => { vModal.hidden = true; };

      const inner = el(card, 'div', null, 'modal-inner');
      const top = el(inner, 'div', null, 'vision-modal-meta');
      el(top, 'span', `${v.slot} · ${v.model}`, 'td-status');
      el(top, 'span', `${v.relPath} · ${v.charCount.toLocaleString()} 字`, 'vision-path-chip');

      if(filledVisions.length > 1){
        const navRow = el(top, 'div', null, 'vision-modal-nav');
        const pBtn = el(navRow, 'button', '← 上一篇', 'pill-btn'); pBtn.type = 'button';
        pBtn.onclick = () => openVisionByIndex(curVIdx - 1);
        const nBtn = el(navRow, 'button', '下一篇 →', 'pill-btn'); nBtn.type = 'button';
        nBtn.onclick = () => openVisionByIndex(curVIdx + 1);
      }

      el(inner, 'h2', v.title);
      const body = el(inner, 'div', null, 'vision-md-body');
      renderSafeMarkdown(body, v.body || '');
      vModal.hidden = false;
    }

    vModal.onclick = ev => { if(ev.target === vModal) vModal.hidden = true; };
    window.addEventListener('keydown', ev => {
      if(vModal.hidden) return;
      if(ev.key === 'Escape') vModal.hidden = true;
      else if(ev.key === 'ArrowRight' && filledVisions.length > 1) openVisionByIndex(curVIdx + 1);
      else if(ev.key === 'ArrowLeft' && filledVisions.length > 1) openVisionByIndex(curVIdx - 1);
    });

    // 1) 四大共识条
    if((syn.consensus || []).length){
      const cg = el(vSec, 'div', null, 'vision-consensus-grid');
      for(const c of syn.consensus){
        const cc = el(cg, 'div', null, 'vision-consensus-card');
        el(cc, 'span', c.tag, 'vision-slot');
        el(cc, 'h3', c.title);
        el(cc, 'p', c.desc);
      }
    }

    // 2) 四家 AI 原文卡片（2×2 均衡布局）
    const matrixMap = new Map((syn.matrix || []).map(x => [x.id, x]));
    const vg = el(vSec, 'div', null, 'vision-grid' + (visions.length === 4 ? ' cols-2' : ''));
    if(!visions.length){
      el(vg, 'div', '未找到 docs/site/visions/*.md，请运行构建或新建 ai_1.md ~ ai_4.md。', 'lib-empty');
    } else {
      for(const v of visions){
        const mx = matrixMap.get(v.id);
        const fIdx = filledVisions.findIndex(x => x.id === v.id);
        const c = el(vg, 'article', null, 'vision-card sheen-card' + (v.isEmpty ? ' is-empty' : ' is-filled'));
        const top = el(c, 'div', null, 'vision-card-top');
        el(top, 'span', v.slot, 'vision-slot');
        el(top, 'span', v.isEmpty ? '待粘贴' : `${v.charCount.toLocaleString()} 字`, 'vision-status' + (v.isEmpty ? '' : ' ready'));
        el(c, 'h3', v.title);
        el(c, 'div', `来源 / 模型：${v.model}`, 'vision-model');
        if(mx && mx.core){
          el(c, 'div', `核心主张：${mx.core}`, 'vision-core-line');
        }
        el(c, 'p', v.isEmpty ? `直接打开 ${v.relPath} 粘贴 AI 回答并保存，重跑 build.py --mode dev 即可自动呈现在此处。` : v.summary, 'vision-summary');
        if(mx && mx.diagnosis){
          const dg = el(c, 'div', null, 'vision-diag');
          el(dg, 'b', '关键诊断：');
          dg.append(document.createTextNode(mx.diagnosis));
        }

        const foot = el(c, 'div', null, 'vision-card-foot');
        if(PAYLOAD.workshop?.routes.some(r => r.source === v.id)){
          const path = el(foot,'a','演进草案','pill-btn');
          path.href='#workshop:' + v.id;
          path.onclick=ev => ev.stopPropagation();
        }
        const cp = el(foot, 'button', '复制文件路径', 'pill-btn');
        cp.type = 'button';
        cp.onclick = async ev => {
          ev.stopPropagation();
          try{
            await navigator.clipboard.writeText(v.absPath || v.relPath);
            showToast('已复制文件路径 ✓');
          }catch{ showToast(v.relPath); }
        };
        if(!v.isEmpty){
          const rd = el(foot, 'button', '展开全文 →', 'pill-btn active');
          rd.type = 'button';
          rd.onclick = ev => { ev.stopPropagation(); openVisionByIndex(fIdx); };
          c.onclick = () => openVisionByIndex(fIdx);
        }
      }
    }

    // 3) 横向对照表
    if((syn.matrix || []).length){
      const mWrap = el(vSec, 'div', null, 'vision-subblock');
      el(mWrap, 'h3', '四家各自想象与诊断对照', 'vision-sub-title');
      const tWrap = el(mWrap, 'div', null, 'vision-table-wrap');
      const tb = el(tWrap, 'table', null, 'vision-table');
      const thr = el(el(tb, 'thead'), 'tr');
      for(const h of ['模型', '最核心的一句话', '代表性意象', '对项目的诊断']) el(thr, 'th', h);
      const tbody = el(tb, 'tbody');
      for(const r of syn.matrix){
        const tr = el(tbody, 'tr');
        el(tr, 'td', r.model);
        el(tr, 'td', r.core);
        el(tr, 'td', r.signature);
        el(tr, 'td', r.diagnosis);
      }
    }

    // 4) 反过来指导项目开发（P0–P3 路线 + 止损清单）
    if((syn.roadmap || []).length){
      const rWrap = el(vSec, 'div', null, 'vision-subblock');
      const rHead = el(rWrap, 'div', null, 'vision-rhead');
      el(rHead, 'h3', '反推项目开发：接下来该按什么顺序干', 'vision-sub-title');
      if(syn.docPath){
        el(rHead, 'span', `早期提案 · ${syn.docPath}`, 'vision-path-chip');
      }
      const rg = el(rWrap, 'div', null, 'vision-roadmap-grid');
      for(const step of syn.roadmap){
        const rc = el(rg, 'div', null, 'vision-road-card');
        el(rc, 'span', step.phase, 'vision-phase-badge');
        el(rc, 'h4', step.title);
        el(rc, 'p', step.why, 'vision-road-why');
        const ul = el(rc, 'ul', null, 'vision-md-ul');
        for(const act of step.actions || []) el(ul, 'li', act);
        if(step.gate) el(rc, 'div', step.gate, 'vision-road-gate');
      }
    }

    if((syn.deferList || []).length){
      const dBox = el(vSec, 'div', null, 'vision-defer-box');
      el(dBox, 'b', '明确「现在不做」的止损清单（P0–P1 过关前禁开，防 scope 失控）：');
      const ul = el(dBox, 'ul', null, 'vision-md-ul');
      for(const it of syn.deferList) el(ul, 'li', it);
    }
  }

  function openIdeaAt(idx){
    modalIdx = (idx + ideas.length) % ideas.length;
    const x = ideas[modalIdx];
    if(!x) return;
    modal.replaceChildren();
    const card = el(modal, 'div', null, 'modal-card');
    const cls = el(card, 'button', '×', 'modal-close');
    cls.type = 'button'; cls.setAttribute('aria-label', '关闭预览');
    cls.onclick = () => { modal.hidden = true; };

    const hero = el(card, 'div', null, 'modal-hero');
    const img = document.createElement('img');
    img.src = resolveImg(x.image);
    img.alt = x.title;
    if(x.focusPos) img.style.objectPosition = x.focusPos;
    hero.appendChild(img);

    if(ideas.length > 1){
      const nav = el(hero, 'div', null, 'modal-nav');
      const p = el(nav, 'button', '← 上一幅'); p.type = 'button';
      p.onclick = ev => { ev.stopPropagation(); openIdeaAt(modalIdx - 1); };
      const n = el(nav, 'button', '下一幅 →'); n.type = 'button';
      n.onclick = ev => { ev.stopPropagation(); openIdeaAt(modalIdx + 1); };
    }

    const inner = el(card, 'div', null, 'modal-inner');
    el(inner, 'span', isRelease ? (x.releaseStage || x.stage) : x.stage, 'td-status');
    el(inner, 'h2', x.title);
    el(inner, 'p', isRelease ? (x.releaseWhy || x.why) : x.why, 'modal-lead');

    const grid = el(inner, 'div', null, 'modal-grid');
    const fields = isRelease
      ? [['预期体验', x.releaseEffect || x.effect]]
      : [['设想缘起', x.origin], ['预期效果', x.effect], ['为什么想做', x.motivation], ['参考来源', x.references], ['暂缓原因', x.pause], ['重启条件', x.trigger]];

    for(const [k, v] of fields){
      if(!v) continue;
      const f = el(grid, 'div', null, 'modal-field' + (isRelease ? ' full' : ''));
      el(f, 'b', k); el(f, 'p', v);
    }
    modal.hidden = false;
  }

  modal.onclick = ev => { if(ev.target === modal) modal.hidden = true; };
  window.addEventListener('keydown', ev => {
    if(modal.hidden) return;
    if(ev.key === 'Escape') modal.hidden = true;
    else if(ev.key === 'ArrowRight') openIdeaAt(modalIdx + 1);
    else if(ev.key === 'ArrowLeft') openIdeaAt(modalIdx - 1);
  });

  if(ideas.length){
    // Spotlight hero card for the first idea (符玄洞天)
    const first = ideas[0];
    const hc = el(root, 'div', null, 'idea-hero-card sheen-card');
    hc.setAttribute('role', 'button'); hc.tabIndex = 0;
    const hm = el(hc, 'div', null, 'idea-hero-media');
    const hImg = document.createElement('img');
    hImg.src = resolveImg(first.image); hImg.alt = first.title;
    if(first.focusPos) hImg.style.objectPosition = first.focusPos;
    hm.appendChild(hImg);
    el(hm, 'span', isRelease ? (first.releaseStage || first.stage) : first.stage, 'idea-tag');

    const hb = el(hc, 'div', null, 'idea-hero-body');
    el(hb, 'span', 'FEATURED VISION', 'sec-eyebrow');
    el(hb, 'h2', first.title);
    el(hb, 'p', isRelease ? (first.releaseWhy || first.why) : first.why);
    const eff = isRelease ? (first.releaseEffect || first.effect) : first.effect;
    if(eff){
      const subBox = el(hb, 'div', null, 'modal-field');
      el(subBox, 'b', '设想场景');
      el(subBox, 'p', eff);
    }
    const hf = el(hb, 'div', null, 'idea-foot');
    el(hf, 'span', '点击展开画卷详情 →', 'idea-more');
    const hw = el(hf, 'button', wishes.has(first.id) ? '★ 已点亮心愿' : '☆ 期待', 'wish-btn' + (wishes.has(first.id) ? ' on' : ''));
    hw.type = 'button';
    hw.onclick = ev => { ev.stopPropagation(); toggleWish(first.id, hw); };
    hc.onclick = () => openIdeaAt(0);
    hc.onkeydown = ev => { if(ev.key === 'Enter' || ev.key === ' '){ ev.preventDefault(); openIdeaAt(0); } };

    // Remaining cards in crisp 3-col gallery
    const ig = el(root, 'div', null, 'idea-grid');
    ideas.slice(1).forEach((x, offset) => {
      const idx = offset + 1;
      const c = el(ig, 'div', null, 'idea-card sheen-card');
      c.setAttribute('role', 'button'); c.tabIndex = 0;
      const cv = el(c, 'div', null, 'idea-cover');
      const img = document.createElement('img');
      img.src = resolveImg(x.image); img.alt = x.title;
      if(x.focusPos) img.style.objectPosition = x.focusPos;
      cv.appendChild(img);
      el(cv, 'span', isRelease ? (x.releaseStage || x.stage) : x.stage, 'idea-tag');

      const body = el(c, 'div', null, 'idea-body');
      el(body, 'h3', x.title);
      el(body, 'p', isRelease ? (x.releaseWhy || x.why) : x.why);
      const foot = el(body, 'div', null, 'idea-foot');
      el(foot, 'span', '查看详情 →', 'idea-more');
      const wb = el(foot, 'button', wishes.has(x.id) ? '★ 已点亮心愿' : '☆ 期待', 'wish-btn' + (wishes.has(x.id) ? ' on' : ''));
      wb.type = 'button';
      wb.onclick = ev => { ev.stopPropagation(); toggleWish(x.id, wb); };

      c.onclick = () => openIdeaAt(idx);
      c.onkeydown = ev => { if(ev.key === 'Enter' || ev.key === ' '){ ev.preventDefault(); openIdeaAt(idx); } };
    });
  }
})();

// 7. Router & sliding gold underline
const navInk = $('nav-ink');
function moveInk(a){
  if(!a || a.hidden){ navInk.style.opacity = '0'; return; }
  navInk.style.opacity = '1';
  navInk.style.width = a.offsetWidth + 'px';
  navInk.style.transform = `translateX(${a.offsetLeft}px)`;
}
const allowedRoutes = ['home', 'play', 'tree', 'library', 'journal', 'metrics', 'future'];
if(buildMode === 'release') allowedRoutes.push('roles');
const workshopApi = !isRelease && PAYLOAD.workshop && createWorkshop($('page-workshop'), PAYLOAD.workshop);
if(workshopApi) allowedRoutes.push('workshop');
if(mainline){
  mainline.navigation();
  allowedRoutes.push(...mainline.extraRoutes);
}
function route(){
  let raw = (location.hash || '#home').slice(1);
  if(buildMode === 'release' && raw.startsWith('roles:')) raw = 'roles';
  // An explicit development link may open in a tab already previewing the manual.
  if(previewRelease && isMainlineLink(raw)){
    location.reload();
    return;
  }
  let key = raw;
  let journalTarget = '';
  let scrollToVisions = false;
  if(mainline && /^first-star(:|$)/.test(raw)) key = 'home';
  if(mainline && mainline.extraRoutes.includes(raw.split(':')[0])) key = raw.split(':')[0];
  if(workshopApi && (raw === 'workshop' || raw.startsWith('workshop:'))){
    key = 'workshop';
    workshopApi.open(raw.split(':')[1] || '');
  }
  if(key.startsWith('book:')){
    const bookId = key.slice(5);
    key = 'library';
    setTimeout(() => libApi.openBookById(bookId), 30);
  }
  if(key.startsWith('journal:')){
    journalTarget = key.slice(8);
    key = 'journal';
  }
  if(key === 'pitfalls' || key === 'books') key = 'library';
  if(key === 'thinking' || key === 'visions'){
    scrollToVisions = key === 'visions';
    key = 'future';
  }
  if(!allowedRoutes.includes(key)) key = 'home';
  if(isRelease && (key === 'metrics' || key === 'journal')) key = 'home';
  if(workshopApi && key !== 'workshop' && !$('page-workshop').hidden) workshopApi.leave();
  const parent = mainline ? mainline.select(key, raw) : key;
  for(const sec of document.querySelectorAll('main > section')) sec.hidden = sec.id !== 'page-' + key;
  if(mainline) mainline.openPage(key, raw);
  let active = null;
  for(const a of document.querySelectorAll('#main-nav a')){
    const on = a.dataset.route === parent;
    a.classList.toggle('active', on);
    if(on) a.setAttribute('aria-current','page'); else a.removeAttribute('aria-current');
    if(on) active = a;
  }
  requestAnimationFrame(() => {
    moveInk(active);
    if(key === 'home' && heroAstro) heroAstro.wake();
    if(key === 'play' && playApi) playApi.wake();
    if(key === 'tree' && treeApi) treeApi.wake();
    if(key === 'journal' && journalApi){
      if(journalTarget) journalApi.openById(journalTarget);
      else journalApi.ensureLoaded();
    }
    if(scrollToVisions){
      const elv = $('visions-section');
      if(elv) elv.scrollIntoView({ behavior: 'smooth', block: 'start' });
      return;
    }
  });
  if(!scrollToVisions && !(key === 'home' && mainline && mainline.keepPosition())) {
    window.scrollTo({ top: 0, behavior: 'instant' });
  }
}
window.addEventListener('hashchange', () => mainline?.navigate ? mainline.navigate(route) : route());
window.addEventListener('resize', () => moveInk(document.querySelector('#main-nav a.active')));
route();
