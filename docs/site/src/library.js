'use strict';
/* 格物志 · 本地书目与正文索引，共用同一份可见页面数据。 */

function initLibrary(root, library, decisions, isRelease, showToast){
  const head = el(root, 'div', null, 'sec-head');
  const tbox = el(head, 'div');
  el(tbox, 'div', '太卜司　·　藏书', 'sec-eyebrow');
  el(tbox, 'h1', library.libraryTitle || '格物志');
  el(tbox, 'p', isRelease ? library.releaseSubtitle : '从初见指南到设计手札，搜一个词，就能翻到那一页。');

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

  const single = window.matchMedia('(max-width: 920px)');
  let curBook = null, curPage = 0, returnTo = null, highlight = '';
  let activeCat = 'all';
  let query = '';
  const validRoutes = isRelease
    ? ['#home', '#play', '#tree', '#library', '#future']
    : ['#home', '#play', '#tree', '#library', '#journal', '#metrics', '#future'];

  function markRead(id){
    readSet.add(id);
    try{ localStorage.setItem('fx_site_read_books', JSON.stringify([...readSet])); }catch{}
    const stamp = cards.get(id)?.querySelector('.bc-read');
    if(stamp){ stamp.textContent = '已阅 ✓'; stamp.classList.add('done'); }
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
      const scroller = el(pane, 'div', null, 'pg-table-wrap');
      const tb = el(scroller, 'table', null, 'pg-table');
      const thr = el(el(tb, 'thead'), 'tr');
      for(const h of blk.headers || []) el(thr, 'th', h).scope = 'col';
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
    return pages.map(pg => ({
      ...pg,
      links: (pg.links || []).filter(lk =>
        !(isRelease && lk.audience === 'dev') &&
        (lk.href?.startsWith('#book:') || validRoutes.includes(lk.href)))
    }));
  }

  // Only index human-readable fields, never hidden links, CSS keys or JSON markup.
  function pageText(pg){
    const parts = [pg.kicker, pg.heading, pg.lead];
    for(const block of pg.blocks || []){
      parts.push(block.title, block.text, ...(block.headers || []),
        ...(block.rows || []).flat(), ...(block.steps || []));
      for(const item of block.items || []){
        if(typeof item === 'string') parts.push(item);
        else parts.push(item.k, item.v);
      }
      if(block.type === 'decisions'){
        for(const d of decisions || []) parts.push(d.topic, d.verdict, d.date, d.lesson);
      }
    }
    return [...parts, ...pg.links.map(lk => lk.label)].filter(Boolean).join('\n');
  }

  const shelves = (library.shelves || []).filter(sh => !isRelease || sh.audience !== 'dev');
  const books = (library.books || []).filter(b =>
    (!isRelease || b.audience !== 'dev') && shelves.some(sh => sh.id === b.shelf)
  ).map(b => {
    const pages = buildPages(b);
    const meta = [b.title, b.subtitle, b.spine, b.code, b.versionNote, b.status].join('\n');
    return {...b, pages, index: pages.map(pageText), meta};
  });
  const cards = new Map();

  function markMatches(node, term){
    if(!term) return;
    const walker = document.createTreeWalker(node, NodeFilter.SHOW_TEXT);
    const matches = [];
    while(walker.nextNode()){
      if(walker.currentNode.data.toLowerCase().includes(term)) matches.push(walker.currentNode);
    }
    for(const text of matches){
      const raw = text.data, lower = raw.toLowerCase();
      const fragment = document.createDocumentFragment();
      let start = 0, i;
      while((i = lower.indexOf(term, start)) !== -1){
        fragment.append(raw.slice(start, i));
        el(fragment, 'mark', raw.slice(i, i + term.length));
        start = i + term.length;
      }
      fragment.append(raw.slice(start));
      text.replaceWith(fragment);
    }
  }

  function close(){
    modal.hidden = true;
    curBook = null;
    returnTo?.focus({preventScroll:true});
    returnTo = null;
  }

  function syncScrollHint(wrap, pane){
    const more = pane.scrollHeight - pane.scrollTop - pane.clientHeight > 14;
    wrap.classList.toggle('has-more', more);
  }

  function renderSpread(dir){
    if(!curBook) return;
    const pages = curBook.pages;
    const step = single.matches ? 1 : 2;
    const start = Math.floor(curPage / step) * step;
    function go(page){
      if(page < 0 || page >= pages.length || page === start) return;
      curPage = page;
      renderSpread(page > start ? 'next' : 'prev');
    }

    modal.replaceChildren();
    const bar = el(modal, 'div', null, 'book-bar');
    const bt = el(bar, 'div', null, 'book-bar-title');
    el(bt, 'span', curBook.code, 'book-badge');
    el(bt, 'strong', curBook.title);

    const acts = el(bar, 'div', null, 'book-actions');
    const paperLabel = () => paper === 'warm' ? '换乌金暗纸' : '换暖白古纸';
    const pBtn = el(acts, 'button', paperLabel(), 'book-btn');
    pBtn.type = 'button';
    pBtn.onclick = () => {
      paper = paper === 'warm' ? 'dark' : 'warm';
      try{ localStorage.setItem('fx_site_paper', paper); }catch{}
      spread.classList.toggle('paper-warm', paper === 'warm');
      pBtn.textContent = paperLabel();
    };
    const cBtn = el(acts, 'button', '合上放回 ✕', 'book-btn');
    cBtn.type = 'button'; cBtn.onclick = close;

    if(pages.length > step){
      const toc = el(modal, 'div', null, 'book-toc');
      for(let i = 0; i < pages.length; i += step){
        const end = Math.min(pages.length, i + step);
        const range = step === 1 ? String(i + 1) : (i + 1) + '–' + end;
        const lbl = range + ' · ' + (pages[i].heading || '章节');
        const tb = el(toc, 'button', lbl, 'book-toc-btn' + (i === start ? ' on' : ''));
        tb.type = 'button'; tb.title = lbl;
        if(i === start) tb.setAttribute('aria-current', 'page');
        if(highlight && curBook.index.slice(i, end).some(text => text.toLowerCase().includes(highlight))){
          tb.classList.add('has-hit');
        }
        tb.onclick = () => go(i);
      }
      const active = toc.querySelector('.on');
      toc.scrollLeft = active.offsetLeft - toc.offsetLeft - (toc.clientWidth - active.offsetWidth) / 2;
    }

    const cover = el(modal, 'div', null, 'book-cover');
    const spread = el(cover, 'div', null, 'book-spread' + (paper === 'warm' ? ' paper-warm' : '') + (dir ? ' flip-' + dir : ''));

    // Text selection and horizontal table scrolling must never turn a page.
    let touch = null;
    spread.addEventListener('pointerdown', ev => {
      touch = ev.isPrimary && ev.pointerType === 'touch' && !ev.target.closest('.pg-table-wrap')
        ? {x:ev.clientX, y:ev.clientY, id:ev.pointerId} : null;
    });
    spread.addEventListener('pointerup', ev => {
      if(!touch || touch.id !== ev.pointerId) return;
      const dx = ev.clientX - touch.x, dy = ev.clientY - touch.y;
      if(Math.abs(dx) > Math.max(64, 1.5 * Math.abs(dy))) go(start + (dx < 0 ? step : -step));
    });

    for(let i = start; i < Math.min(start + step, pages.length); i++){
      const side = i === start ? 'left' : 'right', pg = pages[i], num = i + 1;
      const wrap = el(spread, 'div', null, 'book-page-wrap ' + side);
      const pane = el(wrap, 'article', null, 'book-page ' + side);
      pane.tabIndex = 0;
      pane.setAttribute('aria-label', '第 ' + num + ' 页　' + pg.heading);
      const kk = el(pane, 'div', null, 'pg-kicker');
      el(kk, 'span', pg.kicker || curBook.code);
      if(i === 0) el(kk, 'span', curBook.status);
      el(pane, 'h3', pg.heading, 'pg-heading');
      if(pg.lead) el(pane, 'p', pg.lead, 'pg-lead');
      for(const b of pg.blocks || []) renderBlock(pane, b);

      if(pg.links.length){
        const lr = el(pane, 'div', null, 'pg-links');
        for(const lk of pg.links){
          const a = el(lr, 'a', lk.label + ' →', 'pg-link');
          a.href = lk.href;
          if(lk.href.startsWith('#book:')){
            a.onclick = ev => { ev.preventDefault(); openBookById(lk.href.slice(6)); };
          } else {
            a.onclick = close;
          }
        }
      }
      markMatches(pane, highlight);
      const ft = el(pane, 'div', null, 'pg-foot');
      el(ft, 'span', curBook.subtitle || '格物志');
      el(ft, 'span', String(num).padStart(2, '0') + ' / ' + String(pages.length).padStart(2, '0'));

      pane.addEventListener('scroll', () => syncScrollHint(wrap, pane));
      requestAnimationFrame(() => {
        if(!pane.isConnected || modal.hidden) return;
        if(i === curPage) pane.focus({preventScroll:true});
        pane.querySelector('mark')?.scrollIntoView({block:'nearest', inline:'nearest'});
        syncScrollHint(wrap, pane);
      });
    }

    const foot = el(modal, 'div', null, 'book-foot');
    const prev = el(foot, 'button', '← 上一页', 'book-btn');
    prev.type = 'button'; prev.disabled = start === 0;
    prev.onclick = () => go(start - step);
    const dots = el(foot, 'div', null, 'book-dots');
    const range = step === 1 ? String(start + 1) : (start + 1) + '–' + (start + step);
    el(dots, 'span', range + ' / ' + pages.length, 'book-count');
    for(let i = 0; i < pages.length; i += step){
      const dt = el(dots, 'button', null, 'book-dot' + (i === start ? ' on' : ''));
      dt.type = 'button';
      dt.setAttribute('aria-label', '第 ' + (i + 1) + ' 页');
      dt.onclick = () => go(i);
    }
    const next = el(foot, 'button', '下一页 →', 'book-btn');
    next.type = 'button'; next.disabled = start + step >= pages.length;
    next.onclick = () => go(start + step);
  }

  function openBook(book, page = 0, term = ''){
    if(!book?.pages.length) return;
    if(modal.hidden) returnTo = document.activeElement;
    curBook = book; curPage = page; highlight = term; modal.hidden = false;
    markRead(book.id);
    renderSpread('');
  }
  function openBookById(id){
    const found = books.find(b => b.id === id);
    if(found) openBook(found);
  }

  modal.onclick = ev => { if(ev.target === modal) close(); };
  single.addEventListener('change', () => { if(curBook) renderSpread(''); });
  window.addEventListener('hashchange', () => { if(!modal.hidden) close(); });
  window.addEventListener('keydown', ev => {
    if(modal.hidden || ev.altKey || ev.metaKey || ev.ctrlKey) return;
    if(ev.key === 'Escape'){ ev.preventDefault(); close(); }
    else if(ev.key === 'ArrowRight' || ev.key === 'ArrowLeft'){
      if(ev.shiftKey || ev.target.closest?.('.pg-table-wrap')) return;
      ev.preventDefault();
      const nav = modal.querySelectorAll('.book-foot > .book-btn');
      nav[ev.key === 'ArrowRight' ? 1 : 0].click();
    } else if(ev.key === 'Tab'){
      const focusable = [...modal.querySelectorAll('button:enabled, a[href], [tabindex="0"]')]
        .filter(node => node.getClientRects().length);
      const first = focusable[0], last = focusable.at(-1);
      if(ev.shiftKey ? document.activeElement === first : document.activeElement === last){
        ev.preventDefault(); (ev.shiftKey ? last : first)?.focus();
      }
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
      renderShelves();
    };
    return b;
  });

  const sBox = el(toolbar, 'label', null, 'lib-search');
  el(sBox, 'span', null, 'lib-glass').setAttribute('aria-hidden', 'true');
  const sInput = document.createElement('input');
  sInput.type = 'search';
  sInput.placeholder = '搜索书名、章节或正文';
  sInput.setAttribute('aria-label', sInput.placeholder);
  sInput.oninput = () => { query = sInput.value.trim().toLowerCase(); renderShelves(); };
  sInput.onkeydown = ev => {
    if(!ev.isComposing && ev.key === 'Enter' && query) cards.values().next().value?.click();
  };
  sBox.appendChild(sInput);

  const summary = el(root, 'div', null, 'lib-summary');
  const count = el(summary, 'span');
  count.setAttribute('role', 'status');
  const reset = el(summary, 'button', '清空筛选', 'lib-reset');
  reset.type = 'button';
  reset.onclick = () => {
    activeCat = 'all';
    query = sInput.value = '';
    renderShelves();
    sInput.focus({preventScroll:true});
  };
  const stack = el(root, 'div', null, 'shelf-stack');

  function search(b){
    if(!query) return {page:0};
    const page = b.index.findIndex(text => text.toLowerCase().includes(query));
    const source = page === -1 ? b.meta : b.index[page];
    const hit = source.toLowerCase().indexOf(query);
    if(hit === -1) return null;
    const from = Math.max(0, hit - 14), to = hit + query.length + 32;
    const excerpt = (from ? '…' : '') + source.slice(from, to).replace(/\s+/g, ' ') +
      (to < source.length ? '…' : '');
    return {page:Math.max(0, page), excerpt, label:page < 0 ? '书目' : '第 ' + (page + 1) + ' 页'};
  }

  function renderShelves(){
    cards.clear();
    stack.replaceChildren();
    const results = books.map(book => ({book, match:search(book)})).filter(row => row.match);
    const category = (row, id) => id === 'all' || (row.book.category || 'module') === id;
    catBtns.forEach((button, i) => {
      const [id, label] = cats[i];
      const num = results.filter(row => category(row, id)).length;
      button.textContent = label;
      el(button, 'span', num, 'lib-num');
      button.classList.toggle('active', id === activeCat);
      button.setAttribute('aria-pressed', String(id === activeCat));
    });
    const shown = results.filter(row => category(row, activeCat));
    count.textContent = (query ? '找到 ' : '共 ') + shown.length + ' 册' +
      (query && shown.length ? '　按回车翻开首条结果' : '');
    reset.hidden = activeCat === 'all' && !query;

    for(const sh of shelves){
      const rows = shown.filter(row => row.book.shelf === sh.id);
      if(!rows.length) continue;

      const shelf = el(stack, 'div', null, 'shelf');
      const sm = el(shelf, 'div', null, 'shelf-head');
      el(sm, 'h2', sh.label);
      el(sm, 'small', isRelease ? (sh.releaseDesc || sh.desc || '') : (sh.desc || ''));

      const row = el(shelf, 'div', null, 'shelf-row');
      for(const {book:b, match} of rows){
        const isFeatured = !!b.featured && activeCat === 'all' && !query;
        const card = el(row, 'button', null, 'book-card bc-' + (b.color || 'plum') + (isFeatured ? ' featured' : ''));
        card.type = 'button';
        card.title = b.title;
        cards.set(b.id, card);
        if(isFeatured) el(card, 'span', null, 'bc-ribbon');

        const top = el(card, 'div', null, 'bc-top');
        el(top, 'span', b.code, 'bc-code');
        el(top, 'span', b.pages.length + ' 页　约 ' + (b.readMin || 3) + ' 分钟', 'bc-meta');

        const body = el(card, 'div', null, 'bc-body');
        el(body, 'div', b.spine || b.title, 'bc-title');
        if(query){
          el(body, 'div', match.label + '　' + match.excerpt, 'bc-sub');
          markMatches(body, query);
        } else {
          el(body, 'div', b.subtitle || b.versionNote || '', 'bc-sub');
        }

        const foot = el(card, 'div', null, 'bc-foot');
        el(foot, 'span', b.status || '可读');
        const readDone = readSet.has(b.id);
        el(foot, 'span', readDone ? '已阅 ✓' : '翻开 →', 'bc-read' + (readDone ? ' done' : ''));

        card.onclick = () => openBook(b, match.page, query);
      }
      el(shelf, 'div', null, 'shelf-plank');
    }

    if(!shown.length){
      el(stack, 'div', results.length ? '这个分类暂时没有结果，试试全部典籍。' : '没有找到相符的书卷，试试更短的关键词。', 'lib-empty');
    }
  }

  renderShelves();
  return { openBookById };
}
