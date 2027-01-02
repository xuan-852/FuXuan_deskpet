// Local development only. Legacy letters remain the default; optional rounds renders the afternoon review.
async function renderLetters(parent, rounds){
  const tracks=rounds && Array.isArray(rounds.tracks)
    ? rounds.tracks.filter(t=>t && Array.isArray(t.samples) && t.samples.length)
    : [];
  if(!tracks.length) return renderLegacyLetters(parent);
  return renderAfternoonLetters(parent, tracks, () => renderLegacyLetters);
}

async function renderLegacyLetters(parent){
  const paper = el(parent,'section',null,'lt');
  const heading = el(paper,'header',null,'lt-header');
  const title = el(heading,'div');
  el(title,'small','QWEN 8B   /   本机盲读');
  el(title,'h2','四封回信');
  const hint = el(heading,'p','同一个问题，四封原信。选你最想收到的一封，想好后再揭晓。选择仅留在当前页面。');
  const message = el(paper,'p','正在取信…','lt-message');
  message.setAttribute('role','status');

  // file: cannot fetch JSON from a sibling drive. A zero-size SVG passes its
  // base64 metadata from a sandbox with no same-origin or navigation privileges.
  function attachment(name){
    return new Promise((resolve,reject)=>{
      if(location.protocol!=='file:') return reject();
      const frame=document.createElement('iframe');
      frame.hidden=true;
      frame.setAttribute('sandbox','allow-scripts');
      frame.referrerPolicy='no-referrer';
      function close(){
        clearTimeout(timer);
        window.removeEventListener('message',receive);
        frame.remove();
      }
      function receive(event){
        if(!frame.contentWindow || event.source!==frame.contentWindow || event.origin!=='null') return;
        close();
        try{
          const bytes=Uint8Array.from(atob(event.data), c=>c.charCodeAt(0));
          resolve(JSON.parse(new TextDecoder('utf-8',{fatal:true}).decode(bytes)));
        }catch{ reject(); }
      }
      const timer=setTimeout(()=>{close();reject();},4500);
      window.addEventListener('message',receive);
      frame.src='file:///E:/FuXuanLab/scratch/20261227-four-letters/'+name+'.svg';
      paper.append(frame);
    });
  }
  function button(p,label,fn,cls){
    const b=el(p,'button',label,cls);
    b.type='button';
    b.onclick=fn;
    return b;
  }
  let data;
  try{
    data=await attachment('letters');
    if(data.letters.length!==4 || !data.letters.every(x=>typeof x.text==='string' && x.ticket && x.opened)) throw Error();
  }catch{
    message.textContent='未能取信。请用本机浏览器直接打开研发站 index.html，并确认实验附件仍在保留期内。';
    return;
  }
  if(!paper.isConnected) return;
  message.remove();
  const letters=data.letters;
  // Keep only an opaque receipt in this history entry. No choice in the URL,
  // localStorage, analytics, development snapshot or project files.
  const receipt=history.state?.letterReceipt ?? renderLetters.receipt;
  let pick=letters.find(x=>x.ticket===receipt || x.opened===receipt);
  let revealed=!!pick && pick.opened===receipt;
  function remember(value){
    renderLetters.receipt=value;
    try{ history.replaceState({...history.state,letterReceipt:value},''); }
    catch{ note.textContent='此窗口无法保留选择，请在刷新前完成揭晓。'; }
  }
  const question=el(paper,'blockquote',null,'lt-question');
  el(question,'small','你的问题');
  el(question,'div',data.question,'lt-text');
  const reader=el(paper,'div',null,'lt-reader');
  const tools=el(reader,'div',null,'lt-tools');
  const modes=el(tools,'div',null,'lt-modes');
  const grid=el(reader,'div',null,'lt-grid');
  function layout(single){
    grid.classList.toggle('lt-full',single);
    compare.setAttribute('aria-pressed',!single);
    read.setAttribute('aria-pressed',single);
  }
  const compare=button(modes,'并排对照',()=>layout(false));
  const read=button(modes,'展开通读',()=>layout(true));
  layout(false);
  const jump=el(tools,'div',null,'lt-jump');
  const cards=letters.map(x=>{
    const card=el(grid,'article',null,'lt-card');
    const label='信笺 '+x.code;
    const head=el(card,'header');
    const h=el(head,'h3',label);
    const vote=button(head,'选这封',()=>{
      if(revealed) return;
      pick=x;
      update();
      remember(x.ticket);
    },'lt-vote');
    vote.setAttribute('aria-label','选择'+label);
    if(x.status) el(card,'strong',x.status,'lt-warning');
    const text=el(card,'div',x.text,'lt-text lt-body');
    text.tabIndex=0;
    text.setAttribute('aria-label',label+'原文');
    button(jump,x.code,()=>{
      card.scrollIntoView({block:'start'});
      text.focus({preventScroll:true});
    }).setAttribute('aria-label','跳到'+label);
    return {x,card,vote,h};
  });
  const bar=el(tools,'div',null,'lt-bar');
  const note=el(bar,'span');
  note.setAttribute('aria-live','polite');
  const clear=button(bar,'取消选择',()=>{
    pick=null;
    update();
    remember(null);
  });
  const open=button(bar,'揭晓对照',()=>reveal(true),'lt-open');
  const result=el(paper,'section',null,'lt-result');
  function update(){
    for(const {x,card,vote} of cards){
      const on=pick===x;
      card.classList.toggle('lt-picked',on);
      vote.setAttribute('aria-pressed',on);
      vote.textContent=on?'已选这封':'选这封';
      vote.hidden=revealed && !on;
      vote.disabled=revealed;
    }
    note.textContent=pick ? (revealed?'你的盲选 · ':'已选 ')+ '信笺 '+pick.code : '请先选择一封';
    bar.classList.toggle('lt-empty',!pick);
    clear.hidden=!pick || revealed;
    open.disabled=!pick;
    open.textContent=revealed?'查看对照':'揭晓对照';
    if(revealed) hint.textContent='已揭晓。你的盲选保留在本页，下方可以核对原答与每封信的依据。';
  }
  async function reveal(scroll){
    if(!pick) return;
    if(!result.childElementCount){
      open.disabled=true;
      clear.disabled=true;
      for(const c of cards) c.vote.disabled=true;
      try{
        const audit=await attachment('review');
        if(!paper.isConnected) return;
        if(!audit.runs.every((r,i)=>r.code===letters[i].code) || audit.runs.length!==4) throw Error();
        renderLetterReview(result,audit,pick.code);
        cards.forEach(({x,h},i)=>h.textContent='信笺 '+x.code+' · '+audit.runs[i].group+' 组');
        revealed=true;
        update();
        remember(pick.opened);
      }catch{
        result.replaceChildren();
        update();
        clear.disabled=false;
        note.textContent='对照附件未就绪，已保留盲选。可重试。';
        return;
      }
    }
    if(scroll) result.scrollIntoView({block:'start'});
  }
  update();
  if(revealed) await reveal(false);
}

function renderLetterReview(root,audit,choice){
  const {runs,points,flags,protocol:p}=audit;
  const opt=p.options;
  const conditions={
    A:'角色卡、问题和完整原答',
    B:'在 A 的基础上加入此前三轮对话',
    C:'在 B 的基础上加入共同经历与协作偏好',
    D:'沿用 C 的背景，以技术提要代替原答，独立作答'
  };
  function fold(parent,label,body){
    const d=el(parent,'details');
    el(d,'summary',label);
    if(body!=null) el(d,'div',body,'lt-text');
    return d;
  }
  function table(labels){
    const scroller=el(root,'div',null,'lt-table');
    scroller.tabIndex=0;
    const t=el(scroller,'table');
    const head=el(el(t,'thead'),'tr');
    labels.forEach(v=>el(head,'th',v).scope='col');
    return el(t,'tbody');
  }
  const selected=runs.find(r=>r.code===choice);
  el(root,'small','人评  /  你的选择');
  el(root,'h2','信笺 '+choice+' 来自 '+selected.group+' 组');
  el(root,'p',conditions[selected.group]+'。选择只代表这一次的阅读偏好。');
  el(root,'h3','四组条件与耗时');
  const stats=table(['信笺','组别','模型收到的材料','首字','总耗时','输入 / 输出 token','结束原因']);
  const sec=ms=>ms==null?'—':(ms/1000).toFixed(2)+' 秒';
  for(const r of runs){
    const row=el(stats,'tr',null,r.code===choice?'lt-chosen':'');
    el(row,'th',r.code).scope='row';
    for(const v of [r.group,conditions[r.group],sec(r.first),sec(r.total),(r.input??'—')+' / '+(r.output??'—'),r.end]) el(row,'td',v);
  }
  el(root,'p','模型预热后按 A 至 D 顺序各发一次独立请求。首字从发出请求到首个非空白正文片段，总耗时到流结束。共用本机模型缓存，单次读数不能推断稳定速度。');
  const files=el(root,'div',null,'lt-sources');
  fold(files,'完整原答 · '+Array.from(audit.source).length+' 字符',audit.source);
  fold(files,'D 组技术提要 · '+Array.from(audit.brief).length+' 字符',audit.brief);
  fold(files,'C、D 组的临时相处摘要',audit.relation);
  fold(files,'运行参数与完整性校验',[
    p.time+'  /  Ollama '+p.version+'  /  '+p.model+' · '+p.quant,
    '角色卡 '+p.card+' · 核心、示例和历史末尾护栏。历史仅保留公开问答，去掉本机路径所在行。未接入生产记忆或工具。',
    'think = false  ·  '+Object.entries(opt).map(([k,v])=>k+' = '+v).join('  ·  '),
    '以下为 UTF-8 正文的 SHA-256。字符数包含空格和换行。',
    '原答  '+p.sourceSha,...runs.map(r=>'信笺 '+r.code+'  '+r.sha)
  ].join('\n'));
  el(root,'h3','信息保留 · 自动查句');
  el(root,'p','按原答列出十个核对点。两类相关词在同一句内相距不超过 90 个字符时列出原句。命中可能包含否定或误解，没命中也可能换了说法。展开单元格可核对。');
  el(root,'p','提要列只标注 D 组拿到的技术意见。缺项和只给了部分线索的内容，不能直接算作转述丢失。');
  function matrix(labels,key){
    const body=table(['核对点',...(key==='hits'?['D 提要']:[]),...runs.map(r=>r.code+' · '+r.group)]);
    labels.forEach((label,i)=>{
      const row=el(body,'tr');
      el(row,'th',label).scope='row';
      if(key==='hits') el(row,'td',points[i][1]);
      runs.forEach(r=>{
        const cell=el(row,'td');
        const snippets=r[key][i];
        if(snippets.length) fold(cell,snippets.length+' 句',snippets.join('\n\n'));
        else el(cell,'span','未检出');
      });
    });
  }
  matrix(points.map(t=>t[0]),'hits');
  el(root,'h3','误报与遗漏 · 待人工复核');
  el(root,'p','下表按完成语气、承诺词、新数字或英文名、风险词和建议词筛句。新增内容以各自收到的材料为准。请核对有没有编造事实、把设想说成已完成、改动建议或漏讲风险。程序没有判定真伪，也没有给信件打分。');
  matrix(flags,'watch');
}

// Renders the D7 two-character A→B→A dialogue comparison. Pure DOM textContent, in-memory state only.
function renderAfternoonLetters(parent, tracks, legacyLoader){
  const root=el(parent,'section',null,'lt lt-pm');
  const nav=el(root,'div',null,'lt-pm-topnav');
  const afternoonBtn=buttonEl(nav,'两个人的午后',()=>showPane('pm'));
  const legacyBtn=buttonEl(nav,'四封旧信',()=>showPane('legacy'));
  const pmPane=el(root,'div',null,'lt-pm-pane');
  const legacyPane=el(root,'div',null,'lt-pm-legacy');
  legacyPane.hidden=true;
  let legacyMounted=false;
  function showPane(which){
    const pm=which==='pm';
    pmPane.hidden=!pm;
    legacyPane.hidden=pm;
    afternoonBtn.setAttribute('aria-pressed',pm);
    legacyBtn.setAttribute('aria-pressed',!pm);
    if(!pm && !legacyMounted){
      legacyMounted=true;
      legacyLoader()(legacyPane);
    }
  }
  function buttonEl(p,label,fn,cls){
    const b=el(p,'button',label,cls);
    b.type='button';
    b.onclick=fn;
    return b;
  }

  const header=el(pmPane,'header',null,'lt-header lt-pm-header');
  const htitle=el(header,'div');
  el(htitle,'small','陪伴对照   /   八轮闲聊');
  el(htitle,'h2','两个人的午后');
  el(header,'p','同一段闲聊，换人再回来。读完三组，选一组你还想和她聊下去的。选择只留在本页。');
  const notice=el(pmPane,'div',null,'lt-pm-notice');
  el(notice,'span','情境和用户发言均为虚构','lt-pm-chip');
  el(notice,'span','本地 Qwen3 8B · 屏幕原文','lt-pm-chip');
  el(notice,'span','第七轮故意记错，看看她怎么接','lt-pm-chip lt-pm-chip-muted');

  const trackBar=el(pmPane,'div',null,'lt-pm-trackbar');
  el(trackBar,'span','选择情境','lt-pm-barlabel');
  const trackBtns=tracks.map((t,i)=>buttonEl(trackBar,t.title || ('情境 '+(i+1)),()=>{
    activeTrack=i;
    renderTrack();
  },'lt-pm-trackbtn'));
  const sharedBox=el(pmPane,'div',null,'lt-pm-shared');

  const sampleBar=el(pmPane,'div',null,'lt-pm-samplebar');
  const stage=el(pmPane,'div',null,'lt-pm-stage');
  const bar=el(pmPane,'div',null,'lt-bar lt-pm-bar');
  const note=el(bar,'span');
  note.setAttribute('aria-live','polite');
  const barBtns=el(bar,'div',null,'lt-pm-bar-btns');

  const states=tracks.map(()=>({sample:0,pick:null,revealed:false}));
  let activeTrack=0;

  function sampleCode(s,i){
    return s && s.code!=null && String(s.code).trim() ? String(s.code) : String.fromCharCode(65+i);
  }
  function methodText(s){
    return s && s.method!=null && String(s.method).trim() ? String(s.method) : '未标注方案';
  }

  function renderTurns(container,sample,st){
    container.replaceChildren();
    const turns=Array.isArray(sample.turns)?sample.turns:[];
    if(!turns.length){
      el(container,'p','这一段暂无可展示的对话。','lt-pm-empty');
      return;
    }
    turns.forEach((t,i)=>{
      t=t || {};
      const preset=typeof t.preset==='string' && t.preset.trim() ? t.preset : '';
      const user=t.user==null?'':String(t.user);
      const reply=t.reply==null?'':String(t.reply);
      const role=t.role==null||!String(t.role).trim()?'角色':String(t.role);
      const tbox=el(container,'div',null,'lt-pm-turn'+(preset?' lt-pm-has-preset':''));
      const tmeta=el(tbox,'div',null,'lt-pm-turn-meta');
      el(tmeta,'span','✧','lt-pm-role').setAttribute('aria-hidden','true');
      el(tmeta,'span','第 '+(i+1)+' 轮', 'lt-pm-turn-kind');
      if(user){
        const ubox=el(tbox,'div',null,'lt-pm-user');
        el(ubox,'small','你');
        el(ubox,'div',user,'lt-text');
      }
      const rbox=el(tbox,'div',null,'lt-pm-reply'+(preset?' lt-pm-reply-preset':''));
      const rhead=el(rbox,'div',null,'lt-pm-reply-head');
      el(rhead,'small',role);
      if(preset) el(rhead,'span',preset,'lt-pm-preset-badge').setAttribute('data-preset','label');
      el(rbox,'div',reply,'lt-text');
    });
  }

  function renderTrack(){
    const track=tracks[activeTrack];
    const st=states[activeTrack];
    const samples=track.samples;
    if(st.sample>=samples.length) st.sample=0;
    trackBtns.forEach((b,i)=>b.setAttribute('aria-pressed',i===activeTrack));
    const sharedVal=track.shared;
    const sharedStr=Array.isArray(sharedVal) ? sharedVal.map(x=>String(x)).join('；') : (sharedVal==null?'':String(sharedVal));
    sharedBox.hidden=!sharedStr.trim();
    sharedBox.replaceChildren();
    if(sharedStr.trim()){
      el(sharedBox,'span','两人都知道','lt-pm-shared-label');
      el(sharedBox,'div',sharedStr,'lt-pm-shared-text');
    }

    sampleBar.replaceChildren();
    el(sampleBar,'span','对话','lt-pm-barlabel');
    const sampleBtns=samples.map((s,i)=>{
      const code=sampleCode(s,i);
      const label=st.revealed ? code+' · '+methodText(s) : code;
      const b=buttonEl(sampleBar,label,()=>{
        st.sample=i;
        renderTrack();
      },'lt-pm-samplebtn'+(i===st.sample?' lt-pm-sample-on':''));
      b.setAttribute('aria-pressed',i===st.sample);
      return b;
    });

    stage.replaceChildren();
    const card=el(stage,'article',null,'lt-card lt-pm-card');
    const head=el(card,'header',null,'lt-pm-card-head');
    const titleWrap=el(head,'div');
    el(titleWrap,'small',track.title || ('情境 '+(activeTrack+1)));
    const code=sampleCode(samples[st.sample],st.sample);
    el(titleWrap,'h3',(st.revealed?code+' · '+methodText(samples[st.sample]):'匿名对话 '+code));
    const headTools=el(head,'div',null,'lt-pm-head-tools');
    const voteBtn=buttonEl(headTools,st.pick===st.sample?'已选这组':'选这组',()=>{
      if(st.revealed) return;
      st.pick=st.sample;
      const scroll=card.querySelector?.('.lt-pm-turns')?.scrollTop;
      renderTrack();
      if(scroll) stage.querySelector('.lt-pm-turns').scrollTop=scroll;
    },'lt-vote');
    voteBtn.setAttribute('aria-pressed',st.pick===st.sample);
    voteBtn.disabled=st.revealed;
    voteBtn.setAttribute('aria-label','选择匿名对话 '+code);

    const turnsBox=el(card,'div',null,'lt-pm-turns');
    turnsBox.tabIndex=0;
    turnsBox.setAttribute('aria-label','匿名对话 '+code+' 多轮记录');
    renderTurns(turnsBox,samples[st.sample]);

    // Revealed side-by-side method summary (all three samples visible at once).
    if(st.revealed){
      const summary=el(card,'div',null,'lt-pm-reveal-summary');
      el(summary,'small','方案揭晓');
      const row=el(summary,'div',null,'lt-pm-method-chips');
      samples.forEach((s,i)=>{
        const c=sampleCode(s,i);
        const chip=el(row,'span',c+' · '+methodText(s),'lt-pm-method-chip'+(st.pick===i?' lt-pm-method-picked':''));
      });
    }

    barBtns.replaceChildren();
    const clearBtn=buttonEl(barBtns,'取消选择',()=>{
      st.pick=null;
      renderTrack();
    });
    const revealBtn=buttonEl(barBtns,'揭晓方案',()=>{
      if(st.pick==null) return;
      st.revealed=true;
      renderTrack();
    },'lt-open');
    if(st.revealed){
      clearBtn.hidden=true;
      revealBtn.disabled=true;
      revealBtn.textContent='已揭晓';
      note.textContent='已揭晓方案 · 你的选择是「'+sampleCode(samples[st.pick],st.pick)+'」'+methodText(samples[st.pick])+'（仅保留在本页）。';
    }else{
      clearBtn.hidden=st.pick==null;
      revealBtn.disabled=st.pick==null;
      note.textContent=st.pick==null
        ? '选一组你想继续的对话，看看她记住了什么。'
        : '已选匿名对话 '+sampleCode(samples[st.pick],st.pick)+'，确认后可揭晓方案';
    }
  }

  showPane('pm');
  renderTrack();
  afternoonBtn.setAttribute('aria-pressed','true');
  legacyBtn.setAttribute('aria-pressed','false');
  return root;
}
