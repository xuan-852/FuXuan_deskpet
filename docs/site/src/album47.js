'use strict';

// A hash or bookmark may choose a page, but cannot open the personal book.
// The reader's choice lasts only while that book stays open in this tab.
function createAlbum47(root, payload, showToast){
  const archive = payload.album47?.chapters || [];
  const clips = (payload.firstStar?.review?.program || []).flatMap(group => group.clips);
  const KEY = 'fx_album47_notebook_v1';
  const pad = n => String(n).padStart(2, '0');
  const route = (book, id) => '#album:' + book + (id ? ':' + id : '');
  const link = (parent, text, href, cls) => {
    const a = el(parent, 'a', text, cls);
    a.href = href;
    return a;
  };
  const button = (parent, text, fn, cls) => {
    const b = el(parent, 'button', text, cls);
    b.type = 'button';
    b.onclick = ev => {
      if(root.contains(b) && !(personal && filming())) fn(ev);
    };
    return b;
  };
  const today = () => {
    const t = new Date();
    return [t.getFullYear(), pad(t.getMonth()+1), pad(t.getDate())].join('-');
  };
  const dateOK = s => typeof s === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(s) &&
    Number.isFinite(Date.parse(s)) && new Date(s).toISOString().slice(0,10) === s;
  const dateLabel = s => s.replaceAll('-', '.');
  const days = (from, to) => Math.round((Date.parse(to) - Date.parse(from)) / 86400000);
  const bookmark = book => 'fx_album47_page_' + book;
  let book, pages, at, stored, personal, dialog;
  let active = false, unsealed = false, target = '';
  const filming = () => document.body.classList.contains('cinema-mode');
  const readable = () => active && personal && unsealed && !filming();

  function validate(notes){
    if(!Array.isArray(notes) || !notes.length || notes[0]?.id !== 'first') return false;
    const ids = new Set();
    const text = (value, n) => typeof value === 'string' && value.length <= n && value.trim().length > 0;
    return notes.every((p, i) => {
      if(!p || typeof p.id !== 'string' || !dateOK(p.day) || ids.has(p.id) ||
         typeof p.text !== 'string' || p.text.length > 1200) return false;
      if(i === 0){
        if(!text(p.name, 30)) return false;
      } else if(!/^n[0-9a-z]{1,30}$/.test(p.id) || !text(p.title, 60) ||
                p.day < notes[i-1].day || (p.reply && !ids.has(p.reply))) return false;
      ids.add(p.id);
      return true;
    });
  }

  function readNotes(){
    try{
      stored = localStorage.getItem(KEY);
      if(stored === null) return [];
      const parsed = JSON.parse(stored);
      if(validate(parsed)) return parsed;
    }catch{}
    // Corrupt or inaccessible data is never treated as a fresh notebook.
    return null;
  }

  function displayName(entry){
    return entry.id === 'first' ? '初见 · ' + entry.name : entry.title;
  }

  function hideDialog(){
    dialog?.close();
    dialog?.remove();
    dialog = null;
  }

  function sheet(title){
    hideDialog();
    dialog = el(root, 'dialog', null, 'a47-sheet');
    const head = el(dialog, 'div', null, 'a47-sheet-head');
    el(head, 'h2', title).id = 'a47-sheet-title';
    dialog.setAttribute('aria-labelledby', 'a47-sheet-title');
    button(head, '×', hideDialog, 'a47-x').setAttribute('aria-label','关闭');
    dialog.onclose = ev => {
      ev.target.remove();
      if(ev.target === dialog) dialog = null;
    };
    dialog.showModal();
    return dialog;
  }

  function save(notes, id, warning){
    if(!readable() || !root.contains(warning)) return;
    if(notes.length && !validate(notes)){
      warning.textContent = '请核对日期和文字。回访要排在原页之后。';
      return;
    }
    try{
      if(localStorage.getItem(KEY) !== stored){
        warning.textContent = '另一个页面改过这本册子。请先保留你的文字，再重新打开。';
        return;
      }
      if(notes.length) localStorage.setItem(KEY, JSON.stringify(notes));
      else localStorage.removeItem(KEY);
    }catch{
      warning.textContent = '浏览器未能保存。请先保留这些文字，检查本地存储权限和剩余空间。';
      return;
    }
    hideDialog();
    const href = route('personal',id);
    if(location.hash === href) open('personal', id);
    else location.hash = href;
    showToast(notes.length ? '已保存在这个浏览器里' : '已清空本机相遇册');
  }

  function editor(parent, existing, reply){
    const first = !pages.length || existing?.id === 'first';
    const form = el(parent, 'form', null, 'a47-form');
    form.autocomplete = 'off';
    const field = (label, kind, value, maxLength) => {
      const line = el(form, 'label');
      el(line, 'span', label);
      const input = el(line, kind === 'memo' ? 'textarea' : 'input');
      if(kind === 'memo') input.rows = first ? 2 : 5;
      else input.type = kind;
      input.value = value || '';
      if(maxLength) input.maxLength = maxLength;
      input.required = kind !== 'memo';
      input.spellcheck = false;
      return input;
    };
    const name = field(first ? '想在这本册子里叫什么？' : '给这一页起个名字',
      'text', first ? existing?.name : existing?.title, first ? 30 : 60);
    const day = field(first ? '相识的日子' : '这一天', 'date', existing?.day || today());
    day.max = first && pages[1] ? pages[1].day : today();
    const source = reply || pages.find(p => p.id === existing?.reply);
    if(!first) day.min = source?.day || pages[0].day;
    if(source) el(form, 'p', '回望《' + displayName(source) + '》', 'a47-hint');
    const body = field(first ? '想留给以后的一句话（选填）' : '写下那时的事（选填）',
      'memo', existing?.text, 1200);
    const warning = el(form, 'p', '', 'a47-warning');
    warning.setAttribute('role','alert');
    const actions = el(form, 'div', null, 'a47-actions');
    el(actions, 'button', existing ? '保存修改' : first ? '写下初见　→' : '收进相遇册', 'a47-go').type = 'submit';
    if(existing){
      const erase = button(actions, first ? '清空相遇册' : '删除本页', () => {
        if(!first && pages.some(p => p.reply === existing.id)){
          warning.textContent = '这页还有回访。请先处理关联的回访页。';
          return;
        }
        const prompt = first ? '这会删除本浏览器中整本相遇册，包括所有回访。确定清空吗？' : '确认删除这页纪念吗？';
        if(!window.confirm(prompt)) return;
        save(first ? [] : pages.filter(p => p.id !== existing.id), first ? '' : pages[at-1].id, warning);
      }, 'a47-plain');
      erase.classList.add('a47-danger');
    }
    form.onsubmit = ev => {
      ev.preventDefault();
      if(!readable() || !root.contains(form)) return;
      if(!name.value.trim() || !dateOK(day.value) || day.value > today()){
        warning.textContent = '请填写称呼或标题，并选择今天或之前的日期。';
        return;
      }
      const item = {id:existing?.id || (first ? 'first' : 'n' + Date.now().toString(36)),
        day:day.value, text:body.value.trim()};
      if(first) item.name = name.value.trim();
      else item.title = name.value.trim();
      if(source) item.reply = source.id;
      const next = pages.slice();
      if(existing) next[at] = item;
      else next.push(item);
      next.sort((a,b) => a.day.localeCompare(b.day));
      save(next, item.id, warning);
    };
    if(parent === dialog) name.focus();
  }

  function manage(){
    const box = sheet('本机留存');
    el(box, 'p', '同一浏览器资料下，打开本站的人都可以翻阅这本相遇册。它不按账号或项目分开。换浏览器、移动站点或清除数据前，请先备份。');
    el(box, 'p', '备份含你写下的称呼、日期和原文。请将这份明文文件留在可信的位置。', 'a47-hint');
    if(pages?.length){
      button(box, '保存一份本机备份', () => {
        const url = URL.createObjectURL(new Blob([JSON.stringify({version:1,notes:pages})],{type:'application/json'}));
        const a = link(box,'',url);
        a.download = '相遇册-' + today() + '.json';
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 5000);
      },'a47-go');
    }
    if(!pages) return;
    const file = el(box, 'input');
    file.type = 'file';
    file.accept = '.json,application/json';
    file.hidden = true;
    button(box, '从本机备份恢复', () => file.click(), 'a47-plain');
    const warning = el(box, 'p', '', 'a47-warning');
    warning.setAttribute('role','alert');
    file.onchange = async () => {
      if(!readable() || dialog !== box || !box.open) return;
      const selected = file.files[0];
      if(!selected || selected.size > 8 * 1024 * 1024){
        warning.textContent = '请选取小于 8 MB 的相遇册备份。';
        return;
      }
      try{
        const data = JSON.parse(await selected.text());
        if(!readable() || dialog !== box || !box.open) return;
        if(data?.version !== 1 || !validate(data.notes)) throw new Error();
        if(!window.confirm('从备份恢复 ' + data.notes.length + ' 页。' +
          (pages.length ? '这会替换当前相遇册。' : '') + '确定恢复吗？')) return;
        save(data.notes, data.notes[0].id, warning);
      }catch{ warning.textContent = '无法识别这份备份，原来的记录保持不变。'; }
    };
  }

  function index(){
    const box = sheet(personal ? '按月翻阅' : '沿着星光往回走');
    const nav = el(box, 'nav', null, 'a47-index');
    let month;
    pages.forEach((p,i) => {
      if(personal && p.day.slice(0,7) !== month){
        month = p.day.slice(0,7);
        el(nav, 'h3', month.replace('-', ' 年 ') + ' 月');
      }
      const target = link(nav, null, route(book,p.id));
      el(target, 'span', personal ? dateLabel(p.day) : p.date);
      el(target, 'strong', personal ? displayName(p) : p.title);
      if(i === at) target.setAttribute('aria-current','page');
      target.onclick = hideDialog;
    });
    if(personal) button(box,'本机备份与恢复',manage,'a47-plain');
    nav.querySelector('[aria-current]')?.scrollIntoView({block:'nearest'});
  }

  function evidence(p){
    const box = sheet(p.source);
    const clip = clips.find(c => c.slug === p.clip);
    if(clip?.poster){
      const photo = el(box, 'img', null, 'a47-still');
      photo.alt = p.source + ' · 实录画面';
      photo.onerror = () => { photo.hidden = true; };
      photo.src = clip.poster;
    }
    el(box, 'p', p.detail);
    el(box, 'p', '册中配图取自池畔原画。版本与表现以对应记录为准。', 'a47-hint');
    if(clip || p.href){
      const next = link(box, clip ? '看这段实录　↗' : '打开原始记录　↗',
        clip ? '#first-star:review:' + p.clip : p.href, 'a47-go');
      next.onclick = hideDialog;
    } else el(box,'p','当前片单没有收录这段实录。');
  }

  function paint(stage, art){
    const bg = el(stage, 'img', null, 'a47-art');
    bg.alt = '';
    bg.src = resolveImg(art);
    bg.onerror = () => { bg.hidden = true; };
    const lights = el(stage, 'div', null, 'a47-lights');
    lights.setAttribute('aria-hidden','true');
    for(let i=0; i<22; i++){
      const point = el(lights,'i');
      point.style.left = (5 + (i * 43 + 17) % 90) + '%';
      point.style.top = (7 + (i * 61 + 1) % 87) + '%';
      point.style.animationDelay = (-i * .83) + 's';
    }
  }

  function cover(copy, missing, hasEntries){
    el(copy, 'p', '相遇册', 'a47-kicker');
    el(copy, 'h1', missing ? '这一页找不到了' : '相遇的日子，留在这里');
    el(copy, 'p', '纯净录屏中，相遇册已合上。', 'a47-body a47-recording');
    const prompt = el(copy, 'div', null, 'a47-prompt');
    el(prompt, 'p', '在这台电脑上，和你共用浏览器资料的人都能在本站翻阅或修改这本册子。记录不按账号或项目分开。', 'a47-body');
    el(prompt, 'p', '只保存在本机，不读取桌宠忆境或工作记录，不上传。', 'a47-hint');
    const actions = el(prompt, 'div', null, 'a47-actions');
    if(missing){
      link(actions, '回到扉页', route('personal', hasEntries ? 'first' : ''), 'a47-go');
    }else{
      button(actions, '打开相遇册', () => {
        if(!active || root.hidden || !/^#album:personal(:|$)/.test(location.hash)) return;
        unsealed = true;
        open('personal', target);
      }, 'a47-go a47-unseal');
    }
  }

  function privateCopy(copy,p){
    if(!pages){
      el(copy, 'h1', '这本册子暂时打不开');
      el(copy, 'p', '本机记录不可读。请检查浏览器的站点存储设置。为保护原有记录，已暂停写入。','a47-body');
      return;
    }
    if(!p){
      el(copy, 'p', '相遇册　·　扉页', 'a47-kicker');
      el(copy, 'h1', '从一个名字开始');
      editor(copy);
      el(copy, 'p', '只保存在本机当前浏览器。称呼仅用于相遇册，不读取忆境，不上传。', 'a47-hint');
      button(copy, '已有本机备份？', manage, 'a47-plain');
      return;
    }
    const elapsed = days(pages[0].day,p.day);
    el(copy,'p',dateLabel(p.day) + '　' + (elapsed === 0 ? '相识当天' : '初见后第 ' + elapsed + ' 天'),'a47-kicker');
    el(copy, 'h1', p.id === 'first' ? '你好，' + p.name : p.title);
    const source = pages.find(item => item.id === p.reply);
    if(source) link(copy,'↶　回到《' + displayName(source) + '》',route(book,source.id),'a47-plain');
    if(p.text) el(copy,'p',p.text,'a47-body');
    else if(p.id === 'first') el(copy,'p','第一行留给名字。以后想起这一天，还可以回来写下几句话。','a47-body');
    const replies = pages.filter(item => item.reply === p.id);
    if(replies.length){
      const details = el(copy, 'details', null, 'a47-replies');
      el(details, 'summary', '后来，又写了 ' + replies.length + ' 页');
      for(const item of replies) link(details,dateLabel(item.day) + '　' + item.title,route(book,item.id));
    }
    const actions = el(copy,'div',null,'a47-actions');
    button(actions, '写下纪念　＋', () => editor(sheet('写下纪念')), 'a47-go');
    button(actions, '回访这一天', () => editor(sheet('回访这一天'),null,p), 'a47-plain');
    button(actions, '修改', () => editor(sheet('修改这一页'),p), 'a47-plain');
  }

  function archiveCopy(copy,p){
    el(copy,'p',p.date + '　·　' + p.edition,'a47-kicker');
    el(copy,'h1',p.title);
    el(copy,'p',p.text,'a47-body');
    const actions = el(copy,'div',null,'a47-actions');
    button(actions, p.clip ? '翻看实录　↗' : '查看当时的记录　↗', () => evidence(p), 'a47-plain');
    if(at === pages.length-1) link(actions,'写下我们的初见　→',route('personal'),'a47-go');
  }

  function timeline(stage,p){
    const nav = el(stage, 'nav', null, 'a47-time');
    nav.setAttribute('aria-label', '纪念册翻页');
    const turn = (i,text) => {
      if(pages[i]) link(nav,text,route(book,pages[i].id),'a47-turn');
      else el(nav,'span',text,'a47-turn').setAttribute('aria-disabled','true');
    };
    turn(at-1,'←　上一页');
    const rail = el(nav,'div',null,'a47-rail');
    const start = Math.max(0,Math.min(at-3,pages.length-7));
    pages.slice(start,start+7).forEach(entry => {
      const pin = link(rail,null,route(book,entry.id),'a47-pin');
      const name = personal ? displayName(entry) : entry.title;
      pin.title = name;
      pin.setAttribute('aria-label',name);
      if(entry.id === p.id) pin.setAttribute('aria-current','page');
      el(pin,'span',personal ? entry.day.slice(5).replace('-','.') : entry.short);
    });
    button(nav,pad(at+1) + ' / ' + pad(pages.length),index,'a47-pager').setAttribute('aria-label','展开目录');
    turn(at+1,'下一页　→');
  }

  function open(next, requested){
    const wasActive = active;
    active = true;
    hideDialog();
    root.replaceChildren();
    stored = null;
    personal = next === 'personal';
    if(!personal || filming()) unsealed = false;
    book = personal ? 'personal' : 'development';
    target = requested;
    pages = personal ? (readable() ? readNotes() : null) : archive;
    const hasEntries = !!pages?.length;
    if(hasEntries && !requested){
      try{ requested = localStorage.getItem(bookmark(book)); }catch{}
    }
    at = pages?.findIndex(p => p.id === requested) ?? -1;
    // A deleted or mistyped private page must not silently show another entry.
    const missing = personal && !!pages && !!requested && at < 0;
    if(missing){
      unsealed = false;
      pages = stored = null;
    }
    at = Math.max(0, at);
    const p = pages?.[at];
    if(p){
      try{ localStorage.setItem(bookmark(book), p.id); }catch{}
    }
    const stage = el(root,'article',null,'a47-stage');
    const personalArt = ['atlas-pond.webp','atlas-archive.png','atlas-sky.webp','atlas-reels.png'];
    paint(stage,personal ? personalArt[at % personalArt.length] : (p?.art || 'atlas-archive.png'));
    const head = el(stage,'header',null,'a47-head');
    const tabs = el(head, 'nav', null, 'a47-books');
    tabs.setAttribute('aria-label','切换纪念册');
    for(const [key,title] of [['development','研发生涯'],['personal','相遇册']]){
      const tab = link(tabs,title,route(key));
      if(key === book) tab.setAttribute('aria-current','page');
    }
    if(p){
      const tools = el(head,'div',null,'a47-tools');
      if(personal) button(tools,'本机留存',manage,'a47-plain');
      button(tools, '目录　' + pad(at+1) + ' / ' + pad(pages.length), index, 'a47-plain');
    }
    const copy = el(stage, 'div', null, 'a47-copy');
    if(personal && !readable()) cover(copy,missing,hasEntries);
    else if(personal) privateCopy(copy,p);
    else if(p) archiveCopy(copy,p);
    else el(copy,'h1','还没有收录研发篇章');
    if(p){
      const seal = button(stage, '', personal ? () => editor(sheet('回访这一天'),null,p) : () => evidence(p), 'a47-seal');
      el(seal,'span',personal ? '回访' : '留影');
      seal.setAttribute('aria-label',personal ? '给这一页写回访' : '查看本页来源');
      timeline(stage,p);
    }
    const h = copy.querySelector('h1');
    h.tabIndex = -1;
    if(wasActive) h.focus({preventScroll:true});
    if(personal && p){
      const aside = el(root, 'div', null, 'a47-local');
      const since = days(pages[0].day,today());
      el(aside,'span',(since >= 0 ? '距你写下的相识日 ' + since + ' 天　·　' : '') +
         new Set(pages.map(item => item.day)).size + ' 个日子，' + pages.length + ' 页手记');
      el(aside,'span','本机浏览器保存　·　不读取忆境，不上传');
    }
  }

  function leave(){
    active = unsealed = false;
    target = '';
    hideDialog();
    root.replaceChildren();
    pages = null;
    stored = null;
  }

  function seal(){
    if(!active || !personal || !unsealed) return;
    unsealed = false;
    open('personal', target);
  }

  window.addEventListener('pagehide', seal);
  window.addEventListener('storage', ev => {
    if(ev.key === KEY || ev.key === null) seal();
  });
  window.addEventListener('keydown', ev => {
    if(!active || root.hidden || !pages?.length || dialog?.open || ev.defaultPrevented ||
       ev.isComposing || ev.altKey || ev.metaKey || ev.ctrlKey || ev.shiftKey ||
       ev.target.closest?.('input,textarea,select,[contenteditable="true"]')) return;
    if(ev.key !== 'ArrowLeft' && ev.key !== 'ArrowRight') return;
    const item = pages[at + (ev.key === 'ArrowRight' ? 1 : -1)];
    if(item){ ev.preventDefault(); location.hash = route(book,item.id); }
  });
  return {open, leave, seal};
}
