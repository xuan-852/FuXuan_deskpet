'use strict';
/* 格物志书阁：饱满精装书架 + 检索与分类筛选 + 已读印记 + 清晰无裁切对开阅读器 */

function initLibrary(root, library, decisions, isRelease, showToast){
  const head = el(root, 'div', null, 'sec-head');
  const tbox = el(head, 'div');
  el(tbox, 'div', 'ARCHIVE & GUIDES', 'sec-eyebrow');
  el(tbox, 'h1', library.libraryTitle || '格物志');
  el(tbox, 'p', isRelease ? (library.releaseSubtitle || '') : (library.librarySubtitle || ''));

  const modal = $('book-modal');
  let paper = document.documentElement.dataset.theme === 'light' ? 'warm' : 'dark';
  try{
    const savedPaper = localStorage.getItem('fx_site_paper');
    if(savedPaper === 'warm' || savedPaper === 'dark') paper = savedPaper;
  }catch{}

  let readSet = new Set();
  try{
    const raw = JSON.parse(localStorage.getItem('fx_site_read_books') || '[]');
    if(Array.isArray(raw)) readSet = new Set(raw);
  }catch{}

  let curBook = null, curSpread = 0;
  let activeCat = 'all';
  let query = '';
  const validRoutes = isRelease
    ? ['#home', '#play', '#tree', '#library', '#future']
    : ['#home', '#play', '#tree', '#library', '#journal', '#metrics', '#future'];

  function markRead(id){
    readSet.add(id);
    try{ localStorage.setItem('fx_site_read_books', JSON.stringify([...readSet])); }catch{}
    renderShelves();
  }

  function renderBlock(pane, blk){
    if(blk.type === 'p'){ el(pane, 'p', blk.text, 'pg-p'); return; }
    if(blk.type === 'list'){
      const ul = el(pane, 'ul', null, 'pg-list');
      for(const it of blk.items || []) el(ul, 'li', it);
      return;
    }
    if(blk.type === 'kv'){
      const gw = el(pane, 'div', null, 'pg-kv');
      for(const r of blk.items || []){
        const row = el(gw, 'div', null, 'pg-kv-row');
        el(row, 'b', r.k); row.append(document.createTextNode(r.v));
      }
      return;
    }
    if(blk.type === 'callout'){
      const c = el(pane, 'div', null, 'pg-callout');
      if(blk.title) el(c, 'b', blk.title);
      el(c, 'span', blk.text); return;
    }
    if(blk.type === 'flow'){
      if(blk.title) el(pane, 'div', blk.title, 'pg-flow-title');
      const fl = el(pane, 'div', null, 'pg-flow');
      (blk.steps || []).forEach((s, i) => {
        el(fl, 'span', s, 'pg-flow-step');
        if(i < blk.steps.length - 1) el(fl, 'span', '→', 'pg-flow-arr');
      });
      return;
    }
    if(blk.type === 'table'){
      const tb = el(pane, 'table', null, 'pg-table');
      const thr = el(el(tb, 'thead'), 'tr');
      for(const h of blk.headers || []) el(thr, 'th', h);
      const tbody = el(tb, 'tbody');
      for(const row of blk.rows || []){
        const tr = el(tbody, 'tr');
        for(const cell of row) el(tr, 'td', cell);
      }
      return;
    }
    if(blk.type === 'decisions'){
      for(const x of decisions || []){
        const c = el(pane, 'div', null, 'pg-decision');
        const hd = el(c, 'div', null, 'pg-decision-head');
        el(hd, 'span', x.topic); el(hd, 'span', x.verdict + ' · ' + x.date);
        el(c, 'p', x.lesson);
      }
      return;
    }
    if(blk.type === 'copy'){
      const hd = el(pane, 'div', null, 'pg-copy-head');
      el(hd, 'span', blk.title || '一键复制');
      const btn = el(hd, 'button', '复制 Markdown', 'pg-copy-btn');
      btn.type = 'button';
      btn.onclick = async () => {
        try{
          await navigator.clipboard.writeText(blk.text || '');
          btn.textContent = '已复制 ✓';
          showToast('已复制至剪贴板 ✓');
          setTimeout(() => btn.textContent = '复制 Markdown', 1600);
        }catch{ btn.textContent = '请手动复制'; }
      };
      el(pane, 'pre', blk.text || '', 'pg-copy-box');
    }
  }

  function buildPages(book){
    const pages = (book.pages || []).slice();
    if(!isRelease && (book.devNotes || []).length){
      pages.push({
        kicker: book.code + ' · 研发附注',
        heading: '证据锚点与当前边界',
        lead: '仅在研发版展示，帮助维护者与新接入 Agent 快速核对源码与事实。分发版自动剥离本页。',
        blocks: [{ type: 'kv', items: book.devNotes }]
      });
    }
    if(pages.length % 2 === 1){
      pages.push({
        kicker: book.code + ' · 卷末坐标',
        heading: book.status + ' · 卷尾小记',
        lead: book.versionNote || '',
        blocks: [{ type: 'callout', title: '翻阅提示', text: '← / → 方向键或左右滑动翻页，右上角可切换「乌金暗纸 / 暖白古纸」，按 Esc 合上放回书架。' }],
        links: [{ label: '前往观星台把玩', href: '#play' }, { label: '浏览演进星图', href: '#tree' }]
      });
    }
    return pages;
  }

  function close(){ modal.hidden = true; curBook = null; }

  function syncScrollHint(wrap, pane){
    const more = pane.scrollHeight - pane.scrollTop - pane.clientHeight > 14;
    wrap.classList.toggle('has-more', more);
  }

  function renderSpread(dir){
    if(!curBook) return;
    const pages = buildPages(curBook);
    const maxS = Math.max(0, Math.ceil(pages.length / 2) - 1);
    curSpread = Math.max(0, Math.min(maxS, curSpread));

    modal.replaceChildren();
    const bar = el(modal, 'div', null, 'book-bar');
    const bt = el(bar, 'div', null, 'book-bar-title');
    el(bt, 'span', curBook.code, 'book-badge');
    el(bt, 'strong', curBook.title);

    const acts = el(bar, 'div', null, 'book-actions');
    const pBtn = el(acts, 'button', paper === 'warm' ? '切换：乌金暗纸' : '切换：暖白古纸', 'book-btn');
    pBtn.type = 'button';
    pBtn.onclick = () => {
      paper = paper === 'warm' ? 'dark' : 'warm';
      try{ localStorage.setItem('fx_site_paper', paper); }catch{}
      renderSpread('');
    };
    const cBtn = el(acts, 'button', '合上放回 ✕', 'book-btn');
    cBtn.type = 'button'; cBtn.onclick = close;

    if(maxS > 0){
      const toc = el(modal, 'div', null, 'book-toc');
      for(let i = 0; i <= maxS; i++){
        const lp = pages[i * 2], rp = pages[i * 2 + 1];
        const lbl = String(i * 2 + 1).padStart(2, '0') + (rp ? '-' + String(i * 2 + 2).padStart(2, '0') : '') + ' · ' + (lp?.heading || '章节');
        const tb = el(toc, 'button', lbl, 'book-toc-btn' + (i === curSpread ? ' on' : ''));
        tb.type = 'button'; tb.title = lbl;
        tb.onclick = () => { if(i !== curSpread){ const d = i > curSpread ? 'next' : 'prev'; curSpread = i; renderSpread(d); } };
      }
    }

    const cover = el(modal, 'div', null, 'book-cover');
    const spread = el(cover, 'div', null, 'book-spread' + (paper === 'warm' ? ' paper-warm' : '') + (dir ? ' flip-' + dir : ''));

    // Touch swipe navigation
    let sx = 0;
    spread.addEventListener('pointerdown', ev => { sx = ev.clientX; });
    spread.addEventListener('pointerup', ev => {
      const dx = ev.clientX - sx;
      if(Math.abs(dx) < 64) return;
      if(dx < 0 && curSpread < maxS){ curSpread++; renderSpread('next'); }
      else if(dx > 0 && curSpread > 0){ curSpread--; renderSpread('prev'); }
    });

    for(const [side, pg, num] of [['left', pages[curSpread * 2], curSpread * 2 + 1], ['right', pages[curSpread * 2 + 1], curSpread * 2 + 2]]){
      const wrap = el(spread, 'div', null, 'book-page-wrap ' + side);
      const pane = el(wrap, 'article', null, 'book-page ' + side);
      if(!pg) continue;
      const kk = el(pane, 'div', null, 'pg-kicker');
      el(kk, 'span', pg.kicker || curBook.code);
      if(side === 'left' && curSpread === 0) el(kk, 'span', curBook.status);
      el(pane, 'h3', pg.heading, 'pg-heading');
      if(pg.lead) el(pane, 'p', pg.lead, 'pg-lead');
      for(const b of pg.blocks || []) renderBlock(pane, b);

      const visLinks = (pg.links || []).filter(lk => {
        if(isRelease && lk.audience === 'dev') return false;
        if(lk.href && lk.href.startsWith('#book:')) return true;
        return validRoutes.includes(lk.href);
      });
      if(visLinks.length){
        const lr = el(pane, 'div', null, 'pg-links');
        for(const lk of visLinks){
          const a = el(lr, 'a', lk.label + ' →', 'pg-link');
          a.href = lk.href;
          if(lk.href.startsWith('#book:')){
            a.onclick = ev => { ev.preventDefault(); openBookById(lk.href.slice(6)); };
          } else {
            a.onclick = close;
          }
        }
      }
      const ft = el(pane, 'div', null, 'pg-foot');
      el(ft, 'span', curBook.subtitle || '格物志');
      el(ft, 'span', String(num).padStart(2, '0') + ' / ' + String(pages.length).padStart(2, '0'));

      pane.addEventListener('scroll', () => syncScrollHint(wrap, pane));
      requestAnimationFrame(() => syncScrollHint(wrap, pane));
    }

    const foot = el(modal, 'div', null, 'book-foot');
    const prev = el(foot, 'button', '← 上一页', 'book-btn');
    prev.type = 'button'; prev.disabled = curSpread === 0;
    prev.onclick = () => { if(curSpread > 0){ curSpread--; renderSpread('prev'); } };
    const dots = el(foot, 'div', null, 'book-dots');
    for(let i = 0; i <= maxS; i++){
      const dt = el(dots, 'span', null, 'book-dot' + (i === curSpread ? ' on' : ''));
      dt.onclick = () => { if(i !== curSpread){ const d = i > curSpread ? 'next' : 'prev'; curSpread = i; renderSpread(d); } };
    }
    const next = el(foot, 'button', '下一页 →', 'book-btn');
    next.type = 'button'; next.disabled = curSpread >= maxS;
    next.onclick = () => { if(curSpread < maxS){ curSpread++; renderSpread('next'); } };
  }

  function openBook(book){
    if(!book) return;
    curBook = book; curSpread = 0; modal.hidden = false;
    markRead(book.id);
    renderSpread('');
  }
  function openBookById(id){
    const found = (library.books || []).find(b => b.id === id && !(isRelease && b.audience === 'dev'));
    if(found) openBook(found);
  }

  modal.onclick = ev => { if(ev.target === modal) close(); };
  window.addEventListener('keydown', ev => {
    if(modal.hidden) return;
    if(ev.key === 'Escape') close();
    else if(ev.key === 'ArrowRight'){
      const maxS = Math.max(0, Math.ceil(buildPages(curBook).length / 2) - 1);
      if(curSpread < maxS){ curSpread++; renderSpread('next'); }
    } else if(ev.key === 'ArrowLeft'){
      if(curSpread > 0){ curSpread--; renderSpread('prev'); }
    }
  });

  // 检索与筛选工具栏
  const toolbar = el(root, 'div', null, 'lib-toolbar');
  const fWrap = el(toolbar, 'div', null, 'lib-filters');
  const cats = [
    ['all', '全部典籍'],
    ['start', '初见必读'],
    ['arch', '架构蓝图'],
    ['module', '核心模块'],
    ...(isRelease ? [] : [['dev', '研发别册']])
  ];
  const catBtns = cats.map(([id, label]) => {
    const b = el(fWrap, 'button', label, 'pill-btn' + (id === 'all' ? ' active' : ''));
    b.type = 'button';
    b.onclick = () => {
      activeCat = id;
      catBtns.forEach(x => x.classList.remove('active'));
      b.classList.add('active');
      renderShelves();
    };
    return b;
  });

  const sBox = el(toolbar, 'label', null, 'lib-search');
  el(sBox, 'span', '⌕');
  const sInput = document.createElement('input');
  sInput.type = 'search';
  sInput.placeholder = '检索书名、主题或关键字…';
  sInput.setAttribute('aria-label', '检索书阁典籍');
  sInput.oninput = () => { query = sInput.value.trim().toLowerCase(); renderShelves(); };
  sBox.appendChild(sInput);

  const stack = el(root, 'div', null, 'shelf-stack');

  function matchBook(b){
    if(isRelease && b.audience === 'dev') return false;
    if(activeCat !== 'all' && (b.category || 'module') !== activeCat) return false;
    if(!query) return true;
    const hay = [b.title, b.subtitle, b.spine, b.code, b.versionNote, b.status].join(' ').toLowerCase();
    return hay.includes(query);
  }

  function renderShelves(){
    stack.replaceChildren();
    let totalShown = 0;

    for(const sh of library.shelves || []){
      if(isRelease && sh.audience === 'dev') continue;
      const books = (library.books || []).filter(b => b.shelf === sh.id && matchBook(b));
      if(!books.length) continue;
      totalShown += books.length;

      const shelf = el(stack, 'div', null, 'shelf');
      const sm = el(shelf, 'div', null, 'shelf-head');
      el(sm, 'h2', sh.label);
      el(sm, 'small', isRelease ? (sh.releaseDesc || sh.desc || '') : (sh.desc || ''));

      const row = el(shelf, 'div', null, 'shelf-row');
      for(const b of books){
        const isFeatured = !!b.featured && activeCat === 'all' && !query;
        const card = el(row, 'button', null, 'book-card bc-' + (b.color || 'plum') + (isFeatured ? ' featured' : ''));
        card.type = 'button';
        if(isFeatured) el(card, 'span', null, 'bc-ribbon');

        const top = el(card, 'div', null, 'bc-top');
        el(top, 'span', b.code, 'bc-code');
        el(top, 'span', (b.pages?.length || 0) + ' 页 · ~' + (b.readMin || 3) + 'm', 'bc-meta');

        const body = el(card, 'div', null, 'bc-body');
        el(body, 'div', b.spine || b.title, 'bc-title');
        el(body, 'div', b.subtitle || b.versionNote || '', 'bc-sub');

        const foot = el(card, 'div', null, 'bc-foot');
        el(foot, 'span', b.status || '可读');
        const readDone = readSet.has(b.id);
        el(foot, 'span', readDone ? '已阅 ✓' : '翻开 →', 'bc-read' + (readDone ? ' done' : ''));

        card.onclick = () => openBook(b);
      }
      el(shelf, 'div', null, 'shelf-plank');
    }

    if(totalShown === 0){
      el(stack, 'div', '未找到匹配「' + query + '」的书卷，试着换个词或清空筛选。', 'lib-empty');
    }
  }

  renderShelves();
  return { openBookById };
}
