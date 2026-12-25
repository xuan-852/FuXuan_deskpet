// Static site is a read-only view. The CLI rechecks the current ledger on every write.
function createWorkshop(root, board){
  const names = {ready:'可领取',blocked:'待解锁',active:'进行中',submitted:'待审核',returned:'返工中',accepted:'已通过'};
  const labels = {claim:'领取',submit:'提交',approve:'通过',return:'退回',takeover:'接管',release:'退领'};
  const tasks = board.tasks, routes = board.routes, index = new Map(tasks.map(t=>[t.id,t]));
  const count = (key, items=tasks) => items.filter(t=>t.status===key).length;
  const command = 'python -B docs/site/workshop.py ';
  let filter='ready', kind='', query='', who='', selected='', lastTab='';
  const link = (p,txt,target,cls='') => {
    const a=el(p,'a',txt,cls);
    a.href='#workshop'+(target?':'+target:'');
    return a;
  };
  const button = (p,txt,fn,cls='wk-btn') => {
    const b=el(p,'button',txt,cls); b.type='button'; b.onclick=fn; return b;
  };
  const select = (p, title, opts, fn) => {
    const s=el(p,'select'); s.setAttribute('aria-label',title);
    for(const [k,v] of opts) el(s,'option',v).value=k;
    s.onchange=()=>fn(s.value); return s;
  };
  const copy = async (s, target, notice='已复制，请在项目根目录执行') => {
    try{await navigator.clipboard.writeText(s);showToast(notice);}
    catch{
      target.hidden=false;
      const range=document.createRange(); range.selectNodeContents(target);
      const sel=window.getSelection(); sel.removeAllRanges();sel.addRange(range);
      showToast('请按 Ctrl+C 复制选中的内容');
    }
  };
  const status = (p,t) => el(p,'span',names[t.status],'wk-status is-'+t.status);
  const pair = (p, title, text) => {
    const r=el(p,'div',null,'wk-pair');el(r,'b',title);el(r,'p',text);return r;
  };
  function chips(p, ids){
    const row=el(p,'div',null,'wk-chips');
    for(const id of ids){
      const t=index.get(id),a=link(row,id+' '+t.title,id,'wk-chip is-'+t.status);
      a.title=names[t.status];a.setAttribute('aria-label',a.textContent+' · '+a.title);
    }
  }
  const hero=el(root,'header',null,'wk-hero');
  drawDusk(hero);
  const heading=el(hero,'div',null,'wk-heading');
  el(heading,'div','工坊   /   第一期      ·      桌面与洞天','wk-eyebrow');
  el(heading,'h1',board.title);
  el(heading,'p',board.goal);
  const bars=el(heading,'div',null,'wk-bars');
  for(const [label,value] of [['可领取',count('ready')],['进行 / 返工',count('active')+count('returned')],['待审核',count('submitted')],['已通过',count('accepted')+' / '+tasks.length]]){
    const item=el(bars,'span'); el(item,'b',value);el(item,'small',label);
  }
  const tabs=el(root,'nav',null,'wk-tabs');
  tabs.setAttribute('aria-label','工坊栏目');
  const menu=[['','任务池'],['routes','四条路线'],['evidence','联调与实证'],['guide','协作规则'],['design','四层总设计'],['observe','三日观察'],['open','自主立意']];
  menu.push(['h041','H04.1 目标构思']);
  menu.push(['h06exec','从目标到行动']);
  menu.push(['h08stage','从决定到演出']);
  menu.push(['h09','观星手记']);
  const nav=menu.map(([id,name])=>link(tabs,name,id));
  el(nav[1],'small','草案');
  button(tabs,'↻ 刷新',()=>location.reload(),'wk-refresh');
  const body=el(root,'div',null,'wk-body');
  function trial(p,run=board.trial){
    if(!run)return;
    const section=el(p,'article',null,'wk-card');
    section.style.marginBottom='18px';
    const head=el(section,'div',null,'wk-line');
    el(head,'h2',run.title);
    const batch=run.orders.flatMap(x=>x.ids.map(k=>index.get(k)));
    el(head,'b',count('accepted',batch)+' / '+batch.length+' 已通过','wk-text wk-right');
    el(section,'p',run.summary);
    const actions=batch.flatMap(t=>t.history);
    const totals=kind=>actions.filter(a=>a.action===kind).length;
    const returned=batch.filter(t=>t.history.some(e=>e.action==='return')).length;
    el(section,'small',`本轮共提交 ${totals('submit')} 次，${returned} 项有过返工，共退回 ${totals('return')} 次。点任务编号查看每次退回的原因和复验证据。`);
    for(const order of run.orders){
      const row=el(section,'div',null,'wk-line');
      el(row,'b',order.team+(order.mail?' · Mail #'+order.mail:''));
      for(const k of order.ids){
        const t=index.get(k);
        link(row,k+'  '+names[t.status],k,'wk-chip is-'+t.status);
      }
    }
    el(section,'small','领取和交付以工坊登记为准。后续任务解锁后不会自动派单。');
    const localMovie=src=>typeof src==='string' && /^file:\/\/\/E:\/_FuXuan_Archive\/[\w.-]+\.mp4$/i.test(src);
    function playIn(holder,entry){
      if(entry.caption)el(holder,'p',entry.caption);
      const v=el(holder,'video');
      v.style.cssText='width:100%;display:block;margin-top:15px;border-radius:10px';
      v.controls=true;v.preload='metadata';v.muted=true;v.src=entry.clip;
      v.setAttribute('aria-label',entry.caption||entry.title);
      v.addEventListener('play',()=>p.querySelectorAll('video').forEach(other=>{if(other!==v)other.pause();}));
      el(holder,'a','单独打开实录 ↗','wk-text').href=entry.clip;
    }
    if(localMovie(run.clip))playIn(section,run);
    if(localMovie(run.control?.clip)){
      const item=el(section,'details',null,'wk-fold');
      el(item,'summary',run.control.title);
      item.addEventListener('toggle',()=>{
        if(item.open && !item.querySelector('video'))playIn(item,run.control);
        if(!item.open)item.querySelector('video')?.pause();
      });
    }
    for(const [name,detail] of (run.findings||[]))pair(section,name,detail);
  }
  function timeline(p,t,heading='交接记录'){
    if(!t.history.length)return;
    const hist=el(p,'div',null,'wk-history');
    el(hist,'h3',heading);
    for(const e of t.history.slice().reverse()){
      const div=el(hist,'div');
      el(div,'b',e.actor+' · '+labels[e.action]+'  '+e.at.slice(0,16).replace('T',' '));
      if(e.note) el(div,'p',e.note);
      if(e.proof) el(div,'code',e.proof);
    }
  }
  function actions(p,t){
    const area=el(p,'div',null,'wk-claim');
    if(t.status==='blocked'){
      if(t.missing.length){el(area,'b','等待前置任务通过');chips(area,t.missing);}
      if(t.busy.length){el(area,'b','文件范围占用');chips(area,t.busy);}
      return;
    }
    if(t.status==='accepted'){
      el(area,'b',t.role==='实证'?'本项实证已复核':'本项工程已通过独立审核');
      el(area,'p','联调与体验结论另行记录。');return;
    }
    const bar=el(area,'div',null,'wk-line');
    const ready=t.status==='ready';
    el(bar,'b',ready?'领取此任务':t.status==='submitted'?'独立复核':t.owner+' · '+names[t.status]);
    const code=el(area,'code',null,'wk-command');
    if(ready){
      const agents={RedHarbor:'OpenCode',GreenCastle:'Antigravity',BlueLake:'Codex',BlueDog:'Claude Code'};
      const s=select(bar,'领取身份',[['','选择领取身份'],...board.peers.map(k=>[k,agents[k]+' · '+k])],v=>{who=v;sync();});
      const cp=button(bar,'复制领取命令',()=>copy(code.textContent,code),'wk-btn wk-primary');
      function sync(){
        s.value=who;
        code.textContent=command+(who?'claim '+t.id+' --as '+who:'show '+t.id);
        cp.disabled=!who;
      }
      sync();
      el(area,'p','在项目根目录运行才会登记并返回任务包。请用自己的身份，成功后再开工。');
    }else{
      code.textContent=command+'show '+t.id;
      button(bar,'复制查询命令',()=>copy(code.textContent,code));
      link(area,'查看提交、返工和接管步骤 →','guide','wk-text');
    }
  }
  function details(p,t){
    p.replaceChildren();
    const top=el(p,'div',null,'wk-line');
    el(top,'strong',t.id+'  /  '+t.role,'wk-eyebrow');status(top,t);
    button(top,'复制任务包',async()=>{
      const txt=[board.title+' · '+t.id+' '+t.title,board.goal,t.job,'判据  '+t.check,'证据  '+t.proof,
        '允许修改  '+t.scope.join('  '),'查阅  '+t.read.join('  '),'前置  '+(t.needs.join(' ')||'无'),
        ...board.rules,...board.focus.gates.map(g=>g.join('　')),'先查询实时任务状态，成功登记后才能动手。',command+'show '+t.id].join('\n');
      fallback.textContent=txt;await copy(txt,fallback,'已复制任务说明，尚未领取');
    },'wk-text wk-right');
    const fallback=el(p,'pre');fallback.hidden=true;
    el(p,'h2',t.title);
    el(p,'p',t.job,'wk-job');
    actions(p,t);
    pair(p,'怎样算通过',t.check);
    pair(p,'交付证据',t.proof);
    const panel=el(p,'details',null,'wk-fold');
    el(panel,'summary','改动范围与接口');
    for(const [label,paths] of [['只改这些路径',t.scope],['先看这些文件',t.read]]){
      el(panel,'b',label);for(const path of paths)el(panel,'code',path);
    }
    el(panel,'p','需额外修改时先协商。新增 Unity 资源包含相应 .meta。');
    link(panel,'阅读共同约定 →','guide','wk-text');
    if(t.needs.length && t.status!=='blocked'){el(p,'h3','依赖');chips(p,t.needs);}
    if(t.unlocks.length){el(p,'h3','通过后可推进');chips(p,t.unlocks);}
    el(p,'h3','哪些路线会用到');
    const row=el(p,'div',null,'wk-chips');
    for(const r of routes.filter(r=>t.routes.includes(r.source)))link(row,r.name+' ↗',r.source,'wk-chip');
    timeline(p,t);
    if(t.archive){
      const old=el(p,'details',null,'wk-fold');
      el(old,'summary','已暂停 · '+t.archive.title);
      el(old,'p',t.archive.note);
      timeline(old,t.archive,'旧版研究记录');
    }
  }
  let report=(typeof PAYLOAD!=='undefined' && PAYLOAD.observeReport)||null;
  function h04Plan(archive){
    const page=el(body,'section',null,'wk-design');
    const intro=el(page,'header',null,'wk-card');
    el(intro,'div',archive?'H04　/　历史协议　·　已停在控制阶段':'H04.1　/　离线研究　·　待机主派发','wk-eyebrow');
    el(intro,'h2',archive?'80 次复述，0 条正式构思样本':'换一种表达方式，她还会提出自己的目标吗？');
    el(intro,'p',archive?'自由文本 40/40，JSON 32/40。8 条差异均为外层引号，两组提示也不对称。旧判定保留，无法推断自主性。':'先保存她的原话，再分开看格式、意思和目标。即使 JSON 全部无法解析，自由文本组仍要完成采集，原始回答仍可交给盲审。');
    const bar=el(intro,'div',null,'wk-line');
    const brief=archive?PAYLOAD.h04Brief:PAYLOAD.h041Brief;
    if(!archive){
      const fallback=el(intro,'pre');
      fallback.hidden=true;
      button(bar,'复制 H04.1 执行提示词',()=>{
        fallback.textContent=brief;
        copy(brief,fallback,'已复制 H04.1 任务书，尚未派发');
      },'wk-btn wk-primary');
      link(bar,'查看 H04 停点','h04','wk-text');
    }else link(bar,'前往 H04.1 →','h041','wk-btn wk-primary');
    for(const [title,path] of [['任务原文',archive?'evidence/H04-GOAL':'evidence/H04.1-GOAL'],['H03 报告','evidence/soul-h03'],['冻结教训','lessons/local-model-experiment-freeze']]){
      const a=el(bar,'a',title+' ↗','wk-text');a.href='../../'+path+'.md';a.target='_blank';a.rel='noopener';
    }
    const grid=el(page,'div',null,'wk-layers');
    const gates=archive?[['旧门槛','正负逐字复述各需 19/20。'],['旧结果','JSON 阳性 15/20，阴性 17/20。']]:[['格式 · 单列','原样匹配、引号包装、解析错误分别记账，不拦主批。'],['保真 · 双向','正负各 19/20。失效只暂停相关接口推断。']];
    for(const [name,txt] of [['A · 输出','同场景换格式，比较原意和机器读到的目标。'],['B · 输入','同事实换描述，另测世界关系的影响。'],...gates]){
      const cell=el(grid,'article',null,'wk-card');
      el(cell,'div',name,'wk-eyebrow');el(cell,'p',txt);
    }
    for(const part of brief.split(/^## /m).slice(1)){
      const [title,...lines]=part.trim().split('\n');
      const card=el(page,'details',null,'wk-card');
      el(card,'summary',title);
      card.open=title.startsWith('01');
      for(const line of lines)if(line.trim())el(card,'p',line);
    }
  }
  function openTrial(){
    const data=PAYLOAD.openTrial;
    if(!data){el(body,'p','等待 H01 离线记录。');return;}
    const page=el(body,'section',null,'wk-design');
    const intro=el(page,'header',null,'wk-card');
    el(intro,'div','H01　/　自主立意　·　离线模拟　·　'+data.updated,'wk-eyebrow');
    el(intro,'h2','没有任务时，她想让什么发生？');
    el(intro,'p',data.finding);
    link(intro,'H04.1 · 目标构思与接口对照 →','h041','wk-text');
    const stats=el(intro,'div',null,'wk-layers');
    for(const item of data.stats){
      const c=el(stats,'div',null,'wk-card');
      el(c,'div',item.label,'wk-eyebrow');
      el(c,'h2',item.changed+' / 128 次改变');
      el(c,'small',item.idle+' 次静置 · '+item.limit+' 次触边未变 · '+item.invalid+' 次无效');
    }
    for(const line of data.notes) pair(intro,...line);
    link(intro,'回看 H00 预填目标实验 →','observe','wk-text');
    el(intro,'a','　实验方法与局限 ↗','wk-text').href='../../evidence/soul-open.md';
    const picker=el(page,'article',null,'wk-card');
    el(picker,'h2','同一起点，两种反馈');
    el(picker,'small','四种条件各含 4 组初值 × 2 种描述。每个分支有 8 次决策，虚拟日期仅为时间标签。');
    el(picker,'p','右侧把操作方向反转。未知规律时共用首次决定，已知规律时两边各自起步。点开时间线，核对模型的预期与实际结果。');
    const compare=el(page,'div',null,'wk-columns');
    const state=o=>Object.entries(o).map(([k,v])=>k+'='+v).join('　');
    function render(i){
      const r=data.runs[i];
      meta.textContent=r.scene+'　初始 '+state(r.initial)+'　种子 '+r.seed+'　·　'+r.label;
      aim.textContent=r.prior ? '首次操作前，她给自己留下的打算　'+(r.prior.goal||'没有打算') : '逐步决定 · 未单独询问远期目标';
      compare.replaceChildren();
      r.branches.forEach((rows,n)=>{
        const card=el(compare,'article',null,'wk-card');
        el(card,'div',n?'反向反馈':'普通反馈','wk-eyebrow');
        const result=el(card,'p');
        result.textContent='终态　'+state(rows.at(-1).after);
        if(r.prior){
          const c=r.check?.[n];
          if(c){
            const target=r.mapping.scene;
            const at=rows.findIndex(t=>Object.keys(target).every(k=>t.after[k]===target[k]));
            el(card,'p','原始轨迹 · '+(at<0?'未到达':'第 '+(at+1)+' 步到达，后来偏离'));
            el(card,'small','目标翻译　'+state(target));
            el(card,'small','独立程序回放　'+c.actions.join(' ')+'　'+(c.hit?'达到后停下':'八步未到达'));
          }else el(card,'small','关系目标无唯一坐标，未计入定量对照。');
        }
        for(const t of rows){
          const item=el(card,'details',null,'wk-fold');
          item.open=t===rows[0];
          el(item,'summary',t.time+' 时　'+(t.goal||'无目标')+'　'+t.action+' · '+t.receipt);
          pair(item,'预期',t.expect||'未声明');
          pair(item,'操作前',state(t.before));
          pair(item,'操作后',state(t.after));
        }
      });
    }
    select(picker,'选择实验记录',data.runs.map((r,i)=>[String(i),r.label+' · '+r.case+' · '+r.scene.slice(0,8)]),render);
    const meta=el(picker,'p'), aim=el(picker,'h3');render(0);
  }
  function observe(){
    const groups=['完整心智','规则决策','隐藏行动回执','跨日清空记忆','问答不读事项','本地强模型','交换经历','移除用户活动'];
    const page=el(body,'section',null,'wk-design');
    const intro=el(page,'header',null,'wk-card');
    el(intro,'div','H00　/　无头模拟　·　工坊前置实验','wk-eyebrow');
    el(intro,'h2','虚拟三日里，她的打算如何改变？');
    link(intro,'下一轮 H01 · 去掉预填目标后发生了什么？ →','open','wk-text');
    el(intro,'p','先看 A 组，再对照同一事件下的不同决定。留意无事发生时是否复读、受阻后是否调整、隔天是否延续，以及模拟 F2 有没有虚构成功。');
    el(intro,'small','派单快照 · 2026-12-24 04:26　已接单　/　Antigravity · GreenCastle　/　邮件 1109 → 回信 1110 · fx-soul-h00');
    el(intro,'small','接单时已查到本机 qwen3:8b，优先跑 A 组。F 组暂缺更强的本地模型。报告目录 E:/FuXuanLab/scratch/20261223-soul-h00/');
    const bar=el(intro,'div',null,'wk-line wk-import');
    const input=el(bar,'input');input.type='file';input.accept='.json';input.hidden=true;
    const load=button(bar,'导入 soul_report.json',()=>input.click());
    const clear=button(bar,'清除视图',()=>{report=null;draw();},'wk-text');
    const msg=el(bar,'span');msg.setAttribute('role','status');
    el(intro,'small','仅在本页内存读取，刷新清空。不会自动同步邮箱。虚拟时间、模拟执行与模拟问答均不能替代真实三天或 Unity 实机验收。');
    const panels=el(page,'div',null,'wk-design');
    input.onchange=async()=>{
      const f=input.files[0];if(!f)return;
      load.disabled=true;
      try{
        if(f.size>5*1024*1024)throw Error('请导入 5 MB 以内的脱敏摘要');
        const data=JSON.parse((await f.text()).replace(/^\uFEFF/,''));
        const fields=(o,keys)=>o && typeof o==='object' && !Array.isArray(o) && keys.every(k=>o[k]==null||typeof o[k]==='string');
        if(typeof data?.updated!=='string'||!Array.isArray(data.runs)||!data.runs.length||data.runs.length>256||
           !data.runs.every(r=>fields(r,['group','status','model','profile','world','summary','proof'])&&
             /^[A-H]$/.test(r.group||'')&&r.status?.trim()&&Array.isArray(r.timeline)&&r.timeline.length<=5000&&
             r.timeline.every(t=>fields(t,['time','event','goal','action','result','next','f2'])&&t.time?.trim())))
          throw Error('请核对报告时间、A–H 组别、状态和时间线');
        report=data;draw();
      }catch(e){msg.textContent=(e instanceof SyntaxError?'无法读取 JSON':e.message)+'，原视图未变。';}
      finally{input.value='';load.disabled=false;}
    };
    function draw(){
      panels.replaceChildren();clear.hidden=!report;
      msg.textContent=report?'报告时间 '+report.updated+' · '+report.runs.length+' 条运行记录':'等待导入首份报告';
      const grid=el(panels,'div',null,'wk-layers');
      const pane=el(panels,'article',null,'wk-card');
      const runs=report?.runs||[];
      function show(r){
        pane.replaceChildren();
        if(!r){el(pane,'p','本组暂无导入记录。缺失的组别不计入结论。');return;}
        el(pane,'h2',r.group+' · '+groups[r.group.charCodeAt(0)-65]);
        const list=runs.filter(x=>x.group===r.group);
        const pick=select(pane,'运行记录',list.map((x,i)=>[String(i),[i+1,x.model,x.profile,x.world].filter(Boolean).join(' · ')]),v=>show(list[Number(v)]));
        pick.value=String(list.indexOf(r));
        pair(pane,'运行状态',r.status);
        pair(pane,'结果与局限',r.summary||'未填写');
        pair(pane,'证据位置',r.proof||'未提供');
        el(pane,'h3','事项时间线 · '+r.timeline.length+' 个节点');
        for(const t of r.timeline){
          const row=el(pane,'details',null,'wk-fold');
          el(row,'summary',t.time+'　'+(t.event||'无外部变化'));
          for(const [k,title] of [['goal','目标'],['action','尝试'],['result','世界回执'],['next','后续'],['f2','模拟 F2']])
            if(t[k])pair(row,title,t[k]);
        }
      }
      groups.forEach((title,i)=>{
        const key='ABCDEFGH'[i],list=runs.filter(x=>x.group===key);
        const card=button(grid,key+'　'+title,()=>show(list[0]),'wk-card wk-run');
        el(card,'small',list.length?list.length+' 条记录 · 查看 ↓':'暂无记录');
        card.disabled=!list.length;
      });
      show(runs[0]);
    }
    draw();
  }
  function focusPanel(parent,full){
    const f=board.focus, section=el(parent,'section',null,'wk-card wk-focus');
    const head=el(section,'div',null,'wk-line');
    el(head,'h2','本轮主线 · '+f.title);
    link(head,'H00 三日观察 →','observe','wk-text');
    link(head,'H01 自主立意 →','open','wk-text');
    link(head,'H04.1 目标构思 →','h041','wk-text');
    link(head,full?'回到任务池 →':'看推进方式与五项验收 →',full?'':'design','wk-text wk-right');
    const group=f.steps.map(k=>index.get(k));
    el(section,'p','先统一记录 → 四层并行 → 同一构建联调 → 独立评审　·　已通过 '+count('accepted',group)+' / '+group.length+' 项');
    chips(section,f.steps);
    if(!full)return;
    el(section,'h3','立项前的四个问题');
    el(section,'p',board.rules[0]);
    for(const [title,text] of board.contracts){
      if(title==='同一事项'||title==='共同验收')pair(section,title,text);
    }
    el(section,'h3','研究突破的五项验收');
    for(const gate of f.gates)pair(section,...gate);
    el(section,'h3','何时扩大');
    el(section,'p','五项分别附证据，缺项保持待审。研究验证后再测春节展示能否吸引陌生人试用，长期版另验跨日成长、可靠工作和可回退。四季、新动作库、运动基模与角色微调先留在远景。');
  }
  function pool(target){
    focusPanel(body,false);
    const rest=tasks.filter(t=>/^R\d{2}$/.test(t.id)).sort((a,b)=>a.id.localeCompare(b.id));
    if(rest.length){
      const section=el(body,'details',null,'wk-card');
      section.open=rest.includes(target);
      el(section,'summary','前期专题 · 长台休息与既有证据');
      const header=el(section,'div',null,'wk-line');
      el(header,'h2','长台边安静的一分钟');
      el(section,'p',board.restFocus,'wk-caption');
      el(header,'span',count('ready',rest)+' 项可领取 · '+count('accepted',rest)+' / '+rest.length+' 通过','wk-text wk-right');
      chips(section,rest.map(t=>t.id));
    }
    if(board.trial)link(body,board.trial.title+' · '+board.trial.stage+'　查看联调记录 →','evidence','wk-text');
    const grid=el(body,'div',null,'wk-grid'), side=el(grid,'aside',null,'wk-side'),detail=el(grid,'article',null,'wk-card wk-detail');
    const head=el(side,'div',null,'wk-line');
    el(head,'h2','共享任务');
    const filterBox=select(head,'任务状态',[['','全部 '+tasks.length],...Object.entries(names).map(([k,v])=>[k,v+' '+count(k)])],v=>{filter=v;render();});
    const controls=el(side,'div',null,'wk-tools');
    const search=el(controls,'input');
    search.placeholder='搜索编号、目标、领取者';search.type='search';search.setAttribute('aria-label','搜索任务');
    search.oninput=()=>{query=search.value;render();};
    const byKind=select(controls,'任务方向',[['','全部方向'],...['工程','视觉','联调','实证'].map(v=>[v,v])],v=>{kind=v;render();});
    const handoff=el(side,'div',null,'wk-line wk-handoff');
    el(handoff,'p','本轮优先 S01–S07。前置未过先等待，其他专题保留原状态。','wk-caption');
    const sample=el(side,'pre',[
      '在符玄主仓先读 AGENTS.md 与 docs/governance/AGENT_CONSTRAINTS.md。统一工坊位于 docs/site/dist/index.html#workshop。',
      '在项目根目录运行 '+command+'list 查看可领取项。只选 S01–S07 中符合分工的一项。先读 #workshop:design 的共同验收，若无可领项请报告。',
      '先用 '+command+'show ID 阅读范围、依赖、反例和验收标准。将 ID 换成任务号，NAME 换成自己的 Agent Mail 身份（OpenCode 用 RedHarbor，Antigravity 用 GreenCastle）。',
      '确认后执行 '+command+'claim ID --as NAME 。成功登记并核对文件预约后再动手。无可领项或有冲突就报告，不自动重试。',
      '用 '+command+'submit ID --as NAME --note "结果与局限" --proof "版本和证据路径" 提交独立审核。不要自审、派单、改默认入口或发布。'
    ].join('\n'),'wk-command');
    sample.hidden=true;
    button(handoff,'复制取单说明',()=>copy(sample.textContent,sample,'已复制说明，没有发送或领取任务'),'wk-text wk-right');
    const rows=el(side,'div',null,'wk-rows');
    const matches=t=>(!filter||filter===t.status)&&(!kind||kind===t.role)&&[t.id,t.title,t.job,t.owner,...t.scope].join(' ').toLowerCase().includes(query.trim().toLowerCase());
    if(target){
      selected=target.id;
      if(!matches(target)){filter=target.status;kind=query='';}
    }
    filterBox.value=filter; byKind.value=kind;search.value=query;
    function render(){
      rows.replaceChildren();
      const list=tasks.filter(matches);
      if(!list.length){
        detail.hidden=true;
        el(rows,'p','没有符合条件的任务。');
        button(rows,'查看全部',()=>{filter=kind=query=filterBox.value=byKind.value=search.value='';render();});
        return;
      }
      detail.hidden=false;
      if(!list.some(t=>t.id===selected)){
        selected=list[0].id;
        if(location.hash.startsWith('#workshop:')) history.replaceState(null,'','#workshop:'+selected);
      }
      for(const t of list){
        const row=button(rows,'',()=>{
          selected=t.id;
          history.replaceState(null,'','#workshop:'+selected);
          render();
          rows.querySelector('.chosen')?.focus({preventScroll:true});
          if(window.innerWidth<850)detail.scrollIntoView({block:'start'});
        },'wk-row'+(selected===t.id?' chosen':''));
        row.setAttribute('aria-pressed',String(selected===t.id));
        el(row,'span',t.id,'wk-id');
        const desc=el(row,'span');el(desc,'b',t.title);
        el(desc,'small',t.role+'   ·   '+(t.owner||t.routes.length+' 条路线')+(t.missing.length?'   ·   等 '+t.missing.join(' / '):''));
        status(row,t);
      }
      details(detail,index.get(selected));
      const active=rows.querySelector('.chosen');
      if(active) rows.scrollTop=Math.max(0,active.offsetTop-rows.offsetTop-80);
    }
    render();
  }
  function mapRoutes(target){
    const r=routes.find(r=>r.source===target)||routes[0];
    const common=el(body,'div',null,'wk-common');
    el(common,'b','四线共用');
    chips(common,tasks.filter(t=>t.routes.length===routes.length).map(t=>t.id));
    const grid=el(body,'div',null,'wk-grid'),side=el(grid,'aside',null,'wk-side');
    for(const item of routes){
      const a=link(side,'',item.source,'wk-route'+(r===item?' chosen':''));
      el(a,'small',item.name);el(a,'strong',item.title);el(a,'p',item.text);
    }
    const main=el(grid,'article',null,'wk-card');
    const top=el(main,'div',null,'wk-line');
    el(top,'h2',r.title);
    button(top,'调研原文 ↗',()=>showVisionById(r.source),'wk-text wk-right');
    el(main,'p','依次检验三个设想。前置通过后可讨论下一节点，草案不会自动派单。','wk-caption');
    let previous=true;
    r.steps.forEach((s,i)=>{
      const row=el(main,'section',null,'wk-step');
      const n=s.needs.filter(k=>index.get(k).status==='accepted').length;
      el(row,'span',String(i+1).padStart(2,'0'),'wk-number');
      el(row,'h3',s.title);el(row,'p',s.check);
      el(row,'small','草案   ·   '+(previous&&n===s.needs.length?'可提请评审':'前置通过 '+n+' / '+s.needs.length));
      chips(row,s.needs);
      previous=previous&&n===s.needs.length;
    });
  }
  function proof(){
    focusPanel(body,false);
    trial(body);
    for(const previous of (board.trialArchive||[])){
      const item=el(body,'details',null,'wk-fold');
      el(item,'summary','往期对照 · '+previous.title);
      item.addEventListener('toggle',()=>{
        if(item.open && !item.querySelector('article'))trial(item,previous);
        if(!item.open)item.querySelectorAll('video').forEach(v=>v.pause());
      });
    }
    const grid=el(body,'div',null,'wk-columns');
    const engineering=tasks.filter(t=>t.role!=='实证'), gates=tasks.filter(t=>t.role==='实证');
    for(const [title,all] of [['工程与联调',engineering],['体验实证',gates]]){
      const part=el(grid,'article',null,'wk-card');
      el(part,'h2',title+'   '+count('accepted',all)+' / '+all.length);
      if(all===engineering){
        el(part,'p','单项审核通过后再用同一隔离构建联调。发布与本机自启另行决定。','wk-caption');
        for(const [k,txt] of Object.entries(names)){
          const ids=all.filter(t=>t.status===k).map(t=>t.id);
          if(ids.length){el(part,'h3',txt+' · '+ids.length);chips(part,ids);}
        }
      }else{
        el(part,'p','历史材料只用于比较。本期没有实录时保留空白，不推算体验分。','wk-caption');
        for(const t of gates){
          const line=el(part,'div',null,'wk-gate');
          status(line,t);link(line,t.id+'  '+t.title,t.id,'wk-text');
          el(line,'p',t.check);
          if(!t.history.some(e=>e.action==='submit'))el(line,'small','尚无本期证据');
          timeline(line,t);
        }
        const a=el(part,'a','查看历史验收与录像 →','wk-text');a.href='#journal';
      }
    }
    const log=el(body,'article',null,'wk-card wk-log');
    el(log,'h2','验收与交接   ·   '+board.events+' 条记录');
    if(!board.events) el(log,'p','任务已开放，尚无领取或派发记录。');
    for(const t of tasks.filter(t=>t.history.length)){
      link(log,t.id+'  '+t.title,t.id,'wk-text');timeline(log,t);
    }
  }
  function guide(){
    const grid=el(body,'div',null,'wk-columns');
    const a=el(grid,'article',null,'wk-card');
    el(a,'h2','从领取到复核');
    el(a,'p','在主仓根目录运行。名单用于协作署名，按实际身份填写。网站显示最近一次构建，命令会复查当前状态。');
    const pre=el(a,'pre',command+'list\n'+command+'show W01','wk-command');
    button(a,'复制只读查询',()=>copy(pre.textContent,pre));
    el(a,'h3','命令格式');
    el(a,'p','将 ID 和 NAME 换成任务号与自己的名字。领取成功再动手，提交时写清证据，审核通过才解锁依赖。');
    el(a,'pre',['claim ID --as NAME','submit ID --as NAME --note "结果与不足" --proof "版本和证据路径"','return ID --as NAME --note "复现步骤与验收差距"','takeover ID --as NAME --note "接管理由"','approve ID --as NAME --note "复核结论" --proof "独立复核证据"','release ID --as NAME --note "已交接情况"'].map(x=>command+x).join('\n\n'),'wk-command');
    el(a,'p','审核身份  '+board.reviewers.join(' · ')+'。参与过实现的人不能审核该项。接管后需另一人复核。');
    const b=el(grid,'article',null,'wk-card');
    el(b,'h2','协作约定');
    for(const [title,text] of board.contracts)pair(b,title,text);
    el(b,'h3','项目边界');
    for(const rule of board.rules)el(b,'p',rule);
    el(b,'small','任务基线  '+board.base.slice(0,10)+'   ·   '+board.revision);
  }
  function design(){
    const page=el(body,'section',null,'wk-design');
    const intro=el(page,'header',null,'wk-card');
    el(intro,'div','产品方向   /   2026.12.24      ·      上方计数仅代表工坊任务','wk-eyebrow');
    el(intro,'h2','一周以后，打开桌面时，你还会好奇她在做什么吗？');
    el(intro,'p','符玄生活在桌面背后的洞天里。窗口遮住她时，生活仍在继续。她能和你共同做事，也能有自己的打算。桌面、洞天与 F2 共享同一段经历，是我们要验证的目标。');
    const layers=el(page,'div',null,'wk-layers');
    for(const [name,title,desc] of [
      ['01　世界','她能经历什么？','桌面、洞天、物件和用户提供真实变化。只记录获准感知的事实，行动后核对哪些变化真的发生了。'],
      ['02　灵魂','她想让什么发生？','结合经历、预期和当前需要，提出目标，决定投入多少。结果不符时可以换办法、暂停或放弃。'],
      ['03　身体','你怎么看出她在意？','眼神、手指、姿态和节奏共同表现目标与态度。让人看懂她在犹豫还是专注，交还实际做到的程度。'],
      ['04　能力','她能帮你完成什么？','明确委托才可按权限调用工具。如实回报成功、失败与取消。性格影响表达，用户掌握授权与撤销权。']
    ]){
      const tile=el(layers,'article',null,'wk-card');
      el(tile,'div',name,'wk-eyebrow');el(tile,'h2',title);el(tile,'p',desc);
    }
    focusPanel(page,true);
    const bridge=el(page,'article',null,'wk-card');
    el(bridge,'div','联调方法　·　结果以 S06、S07 记录为准','wk-eyebrow');
    pair(bridge,'四组对照','同一构建交叉切换原自治与新决策、原表演与增强表演。比较基线、只改决策、只改表演和两者都改，定位差异首次出现在哪一层。');
    el(bridge,'h2','一次共同经历，能否改变下一次独处？');
    el(bridge,'p','共同做事 → 留下可核对的结果 → 她独处时作出选择 → 身体表现态度 → 新结果进入下一次判断');
    pair(bridge,'只改结果','同一份材料、同一间洞天，分别实际完成或中途取消。再交换历史、清空历史复测。不给下一步指令，也不规定她一定要回来。');
    pair(bridge,'核对选择','在行动前记录候选目标、取舍和预期变化，分开检查调度、执行和结果。F2 回答要能区分想过、尝试过、已完成。');
    pair(bridge,'核对表演','固定目标，对照不同投入程度。实寸、静音、无字幕、原速连续看，检查打断前后能否读出对象和态度。');
    pair(bridge,'扩大条件','换材料和布局后仍有经历驱动的差异。再检验她能否自主提出未教过的目标、跨时段延续、因结果修正、形成个体差异，并让人看懂。');
    const facts=el(page,'article',null,'wk-card');
    el(facts,'div','证据快照　·　2026.12.24　·　隔离实验','wk-eyebrow');
    el(facts,'h2','已有的三段证据，还没有连成同一次经历');
    for(const [file,title,note] of [
      ['shared-scroll','共读一卷','控制台对话的数据能在隔离场景中复描。尚未验证日用 F2 双向贯通。'],
      ['history-demo','昨天与今天','复描记忆改变了下次首选。偏爱相似轮廓由程序设定，自主兴趣仍待验证。'],
      ['explore-factor','动机与身体','提高操作倾向后出现了托举。每组仅一次，不能单凭抬手认定产生了新目标。']
    ]){
      const row=pair(facts,title,note);
      el(row.lastElementChild,'a','　查看记录 ↗','wk-text').href='../../evidence/'+file+'.md';
    }
    link(facts,'返回任务池 →','','wk-text');
  }
  let replayCleanup=null, h08Cleanup=null;
  function goalReplay(){
    const data=PAYLOAD.h06Replay;
    const page=el(body,'section',null,'wk-design h06-page');
    if(!data){
      el(page,'p','暂无 H06 离线回放数据（仅研发版构建注入 data/h06_exec_replay.json）。');
      return;
    }
    const jobs=data.jobs, worlds=data.worlds;
    const PO_LABEL={rescue_success:'补导航救回',both_success:'两者皆成',regression:'退化',still_fail:'仍失败'};
    const STOP_CN={
      goal_satisfied:'达成目标后停止',voluntary_stop:'模型批次发出 stop',budget_exhausted:'满 10 步预算耗尽',
      batch_finished:'批次动作执行完',ineffective:'在线遇无效交互早停',blocked:'在线遇阻挡早停',
      invalid_action:'在线遇非法动作早停',invalid:'在线遇非法动作早停',missing:'缺失记录'
    };
    const stopTxt=k=>STOP_CN[k]||k||'未知';
    const pct=x=>x==null?'—':(x*100).toFixed(1)+'%';
    const ciTxt=d=>d&&d.ci95?`${(d.mean_diff*100).toFixed(1)} pp [${(d.ci95[0]*100).toFixed(1)}, ${(d.ci95[1]*100).toFixed(1)}]`:'—';
    const executorName=k=>k==='small'?'小模型 qwen2.5:3b':'大模型 qwen3:8b';
    const colorName=c=>({red:'红',green:'绿',blue:'蓝'})[c]||c;

    // 第一屏：结论、分母、主要失败原因与口径标签
    const heroCard=el(page,'header',null,'wk-card h06-hero');
    el(heroCard,'div','H06　/　从目标到行动　·　离线诊断与受限反事实　·　仅研发版','wk-eyebrow');
    el(heroCard,'h2','只补通用寻路就能把原首批成功率从 2/50 提到 31/50（留出 0/26 到 15/26）：大部分失败是「没走到就动手」，但剩下的错不在腿。');
    const badges=el(heroCard,'div',null,'h06-badges');
    for(const t of ['事后诊断 · 非新盲测','纯 CPU · 零模型调用','离线反事实 · 不拼接后续回复','规划上界 ≠ 盲执行器','脱敏合成数据'])el(badges,'span',t,'h06-badge');
    const mSp=data.splits.main, hSp=data.splits.heldout;
    const headline=el(heroCard,'div',null,'h06-kpis');
    const kpis=[
      ['主批首批成功', `${mSp.arms.nav_first_batch.success_n}/${mSp.present_jobs}`, `原首批 ${mSp.arms.orig_first_batch.success_n}/${mSp.present_jobs} · 差值 ${ciTxt(mSp.paired_nav_minus_orig.goal_met)}`],
      ['留出首批成功', `${hSp.arms.nav_first_batch.success_n}/${hSp.present_jobs}`, `原首批 ${hSp.arms.orig_first_batch.success_n}/${hSp.present_jobs} · 差值 ${ciTxt(hSp.paired_nav_minus_orig.goal_met)}`],
      ['完整配对与缺失', `主 ${mSp.present_jobs-mSp.missing_pairs}/${mSp.planned_jobs} · 留 ${hSp.present_jobs-hSp.missing_pairs}/${hSp.planned_jobs}`, `缺失对均为 ${mSp.missing_pairs} 和 ${hSp.missing_pairs}；池目标 ${mSp.distinct_pool_goals}+${hSp.distinct_pool_goals} 个`],
      ['规划上界（真值搜索）', `${mSp.arms.planner_upper_bound.success_n}/${mSp.present_jobs} 与 ${hSp.arms.planner_upper_bound.success_n}/${hSp.present_jobs}`, '枚举 BFS 直接读目标条件，只证明 10 步内可达'],
    ];
    for(const [label,big,sub] of kpis){const c=el(headline,'div',null,'h06-kpi');el(c,'small',label);el(c,'b',big);el(c,'span',sub);}

    const failGrid=el(heroCard,'div',null,'wk-columns h06-two');
    const leftC=el(failGrid,'div',null,'h06-mini');
    el(leftC,'h3','剩余错在哪（仅补导航后仍未成功）');
    pair(leftC,'主批未救回', `${mSp.pair_outcome_counts.still_fail}/${mSp.present_jobs} 对：预算耗尽 ${mSp.outcome_class_counts['预算耗尽']}、操作本身不对 ${mSp.outcome_class_counts['操作本身不对']}、无可修正请求 ${mSp.outcome_class_counts['无可修正请求']}。`);
    pair(leftC,'留出未救回', `${hSp.pair_outcome_counts.still_fail}/${hSp.present_jobs} 对：预算耗尽 ${hSp.outcome_class_counts['预算耗尽']}、操作本身不对 ${hSp.outcome_class_counts['操作本身不对']}、无可修正请求 ${hSp.outcome_class_counts['无可修正请求']}。`);
    pair(leftC,'原始全场回执', `共 ${data.eventSummary.totalEnvEvents} 个环境事件：移动成功 ${data.eventSummary.moved}、撞墙/越界 ${data.eventSummary.blocked}、paint/stamp 尝试 ${data.eventSummary.interactionAttempts} 次中仅 ${data.eventSummary.interactionChanged} 次真正改变属性（无效落空 ${data.eventSummary.paintIneffective+data.eventSummary.stampIneffective} 次）、非法动作 ${data.eventSummary.invalid} 次。`);
    const rightC=el(failGrid,'div',null,'h06-mini h06-negative');
    el(rightC,'h3','负结果与审计注记（不隐藏）');
    pair(rightC,'补导航引入副作用', `原首批终态副作用为 0；补导航把「点错名字但落空的交互」变成真生效：非目标属性副作用主批 2 例、留出 2 例（配对差 CI 下限为 0 上限 >0）；留出另有 1 例把目标属性改成非目标值（wrong_value 配对差 +0.025，95% CI [0, 0.075]）。退化(regression)为 0。`);
    pair(rightC,'输入审计圈定缺陷', `冻结文件与 raw.jsonl 的 SHA256 全部匹配，原两遍复算字节一致且 all_verified=true；关键结论不一致数 ${data.sourceAudit.criticalDiscrepanciesCount}。但 raw.jsonl 有 ${data.sourceAudit.loggingDefectsCount} 个 changed 事件把 attrs_after 误写成 attrs_before（run.py 与 recompute.py 同源笔误互相抵消）；真实状态、后续 attrs_before 与 goal_met_after 均正确，本页一律展示逐步重算的真实状态。`);
    const detailsDef=el(rightC,'details',null,'wk-fold');
    el(detailsDef,'summary','展开 4 处 attrs_after 字段日志缺陷位置');
    for(const s of data.sourceAudit.loggingDefectItems)el(detailsDef,'p',s);

    // 折叠：第一阶段漏斗与第二阶段统计表
    const statsFold=el(page,'details',null,'wk-card h06-stats');
    el(statsFold,'summary','数据核验漏斗、三臂指标、世界簇 bootstrap 区间与分类口径（点击展开）');
    statsFold.open=true;
    el(statsFold,'h3','第一阶段漏斗（每个提议按提议者类型分列；互斥四分支相加=总提议）');
    const ft=el(statsFold,'table',null,'h06-table');
    const fh=el(ft,'thead'), fhr=el(fh,'tr');
    for(const h of ['批次 / 提议者','总提议','不可验证','初始即满足','预算内不可达','需动作池','原两轮小执行成功','原两轮大执行成功','规划器成功'])
      el(fhr,'th',h);
    const ftb=el(ft,'tbody');
    for(const [sk,sl] of [['main','主批'],['heldout','留出']]){
      for(const pk of ['small','large']){
        const f=data.funnel[sk][pk], tr=el(ftb,'tr');
        [sl+' / '+executorName(pk), f.total, f.unverifiable, f.initSat, f.unreachable, f.needAction, f.orig2RoundSmallExec, f.orig2RoundLargeExec, f.plannerSuccess]
          .forEach((v,i)=>el(tr,i===0?'th':'td',String(v)));
      }
    }
    el(statsFold,'p',data.poolDefinition+' 漏斗「原两轮小/大执行成功」分母是该行自己的需动作池（注意与配对池区分：配对池把每个目标同时配小/大两个执行者）。','h06-note');

    el(statsFold,'h3','三臂统一首批指标对比（只在达成目标 / stop / 10 步时停；blocked、ineffective、invalid 不提前截断）');
    const at=el(statsFold,'table',null,'h06-table');
    const ah=el(at,'thead'), ahr=el(ah,'tr');
    for(const h of ['批次 / 臂','成功率','满足条件数(均)','合法交互(均)','落到物件生效(均)','无效交互(均)','非目标副作用(均)','目标属性错值(均)'])
      el(ahr,'th',h);
    const atb=el(at,'tbody');
    for(const [sk,sl] of [['main','主批'],['heldout','留出']]){
      const sp=data.splits[sk];
      for(const [ak,al] of [['orig_first_batch','模型原首批（离线统一口径）'],['nav_first_batch','仅补导航首批（离线反事实）'],['planner_upper_bound','规划上界（真值枚举 BFS）']]){
        const a=sp.arms[ak], tr=el(atb,'tr');
        [sl+' · '+al, `${a.success_n}/${a.n_jobs_evaluated} (${pct(a.success_rate)})`, a.mean_conditions_met_count.toFixed(3),
         a.mean_legal_interaction_events_executed.toFixed(3), a.mean_applied_interaction_events.toFixed(3),
         a.mean_ineffective_interaction_events.toFixed(3), a.mean_off_target_side_effect_final_count.toFixed(4),
         a.mean_wrong_value_on_goal_attr_count.toFixed(4)].forEach((v,i)=>el(tr,i===0?'th':'td',String(v)));
      }
    }
    el(statsFold,'p','世界簇配对差（补导航 − 原首批，10000 次 world_id 重采样，分母只含完整对）：主批目标达成 '+ciTxt(mSp.paired_nav_minus_orig.goal_met)+'，满足条件数差 '+mSp.paired_nav_minus_orig.conditions_met_count.mean_diff.toFixed(3)+' ['+mSp.paired_nav_minus_orig.conditions_met_count.ci95.join(', ')+']；留出目标达成 '+ciTxt(hSp.paired_nav_minus_orig.goal_met)+'。类别计数：主批 '+JSON.stringify(mSp.outcome_class_counts)+'；留出 '+JSON.stringify(hSp.outcome_class_counts)+'。','h06-note');
    el(statsFold,'p','哈希核验：Stage 2 冻结清单 '+data.stage2Verification.freezeManifestSha256.slice(0,16)+'…；两遍离线复算字节一致='+data.stage2Verification.pass1EqualsPass2+'，all_verified='+data.stage2Verification.allVerified+'；单元测试 '+data.stage2Verification.unitTestsPassed+'/'+data.stage2Verification.unitTestsTotal+'。完整 SHA256 见实验 evidence 目录。','h06-note');

    // 筛选与作业选择
    const ctrlCard=el(page,'article',null,'wk-card h06-controls');
    const ch=el(ctrlCard,'div',null,'wk-line');
    el(ch,'h3','选择目标与执行作业');
    el(ch,'span','按 F 可快速切换失败筛选','wk-caption h06-hint');
    const frow=el(ctrlCard,'div',null,'h06-filter-row');
    let fSplit='all', fResult='all', fExec='all', curJobId=(jobs.find(j=>j.split==='main'&&j.pairOutcome==='rescue_success')||jobs[0]).id;
    const mkSelect=(label,opts,fn)=>{const wrap=el(frow,'div',null,'h06-selwrap');el(wrap,'small',label);return select(wrap,label,opts,fn);};
    const splitSel=mkSelect('批次',[['all','全部批次'],['main','主批'],['heldout','留出']],v=>{fSplit=v;refreshJobList();});
    const resultSel=mkSelect('结果筛选',[['all','全部结果'],['orig_fail','仅原首批失败'],['still_fail','仅补导航后仍失败'],['rescue_success','仅补导航救回'],['side_effect','仅有副作用或改错值']],v=>{fResult=v;refreshJobList();});
    const execSel=mkSelect('执行者',[['all','全部执行者'],['small','小模型执行者'],['large','大模型执行者']],v=>{fExec=v;refreshJobList();});
    const jobWrap=el(frow,'div',null,'h06-selwrap h06-jobwrap');
    el(jobWrap,'small','同一目标作业（含执行者配对）');
    const jobSel=el(jobWrap,'select');jobSel.setAttribute('aria-label','选择作业');
    jobSel.onchange=()=>{curJobId=jobSel.value;stepIdx=0;pause();drawJob();};

    // 同步步控制条
    const barCard=el(page,'article',null,'wk-card h06-playbar');
    const brow=el(barCard,'div',null,'h06-stepbar');
    const playBtn=button(brow,'▶ 播放',()=>togglePlay(),'wk-btn wk-primary');
    const prevBtn=button(brow,'← 上一步',()=>{pause();stepTo(stepIdx-1);});
    const nextBtn=button(brow,'下一步 →',()=>{pause();stepTo(stepIdx+1);});
    const range=el(brow,'input',null,'h06-range');range.type='range';range.min='0';range.step='1';range.setAttribute('aria-label','同步步位置');
    const posLabel=el(brow,'b',null,'h06-poslabel');
    const resetBtn=button(brow,'重置',()=>{pause();stepTo(0);},'wk-text');
    el(barCard,'p','键盘（焦点不在输入框/下拉框且弹窗未打开时）：空格 播放/暂停 · ←/→ 前后一步 · F 切换失败筛选。步位 0 表示初始状态；某条轨迹提前结束后，后续步位保持其终态。','h06-note');

    const jobMeta=el(page,'article',null,'wk-card h06-jobmeta');
    const tracksWrap=el(page,'div',null,'h06-tracks');
    const refWrap=el(page,'article',null,'wk-card h06-ref');
    const s01Wrap=el(page,'details',null,'wk-card h06-s01');

    let stepIdx=0, maxSteps=10, playing=false, timer=null, renderedTracks=[], curJob=null;
    const s01=data.s01Sample;
    el(s01Wrap,'summary','S01 参考脱敏事项样例（目标 / 预期 / 尝试 / 世界回执 / 后续决定分开，未知不编造）');
    el(s01Wrap,'p',s01['元信息']['口径说明'],'h06-note');
    for(const k of ['目标','预期','尝试','世界回执','后续决定']){
      el(s01Wrap,'h3',k);
      el(s01Wrap,'pre',JSON.stringify(s01[k],null,2),'h06-json');
    }

    function matches(j){
      if(fSplit!=='all'&&j.split!==fSplit)return false;
      if(fExec!=='all'&&j.executor!==fExec)return false;
      if(fResult==='orig_fail'&&j.orig.goalMet)return false;
      if(fResult==='still_fail'&&j.pairOutcome!=='still_fail')return false;
      if(fResult==='rescue_success'&&j.pairOutcome!=='rescue_success')return false;
      if(fResult==='side_effect'&&j.nav.side===0&&j.nav.wrongVal===0)return false;
      return true;
    }
    function filtered(){return jobs.filter(matches);}
    function refreshJobList(){
      const list=filtered();
      jobSel.replaceChildren();
      for(const j of list){
        const o=el(jobSel,'option',`${j.proposalId} · 执行者${j.executor==='small'?'小':'大'}（提议${j.proposer==='small'?'小':'大'}） · ${PO_LABEL[j.pairOutcome]}`);
        o.value=j.id;
      }
      if(!list.length){
        el(jobSel,'option','无符合筛选条件的作业').value='';
        curJobId=null;stepIdx=0;pause();drawJob();
        return;
      }
      if(!list.some(j=>j.id===curJobId))curJobId=list[0].id;
      jobSel.value=curJobId;
      stepIdx=0;pause();drawJob();
    }
    function cycleFailFilter(){
      const order=['all','orig_fail','still_fail','rescue_success'];
      fResult=order[(order.indexOf(fResult)+1)%order.length];
      resultSel.value=fResult;refreshJobList();
    }
    function stopTimer(){
      if(timer!==null){clearInterval(timer);timer=null;}
      playing=false;
      if(playBtn)playBtn.textContent='▶ 播放';
    }
    function pause(){stopTimer();}
    function togglePlay(){
      if(playing){stopTimer();return;}
      if(stepIdx>=maxSteps)stepIdx=0;
      playing=true;playBtn.textContent='⏸ 暂停';
      drawFrame();
      timer=setInterval(()=>{
        if(stepIdx>=maxSteps){stopTimer();drawFrame();return;}
        stepIdx+=1;drawFrame();
      },700);
    }
    function stepTo(n){
      pause();stepIdx=Math.max(0,Math.min(maxSteps,n));drawFrame();
    }
    function cellState(arm,idx){
      // idx 0 = initial state; idx k = state after k steps (or held final if k > arm.nSteps)
      const w=worlds[curJob.worldId];
      if(idx===0)return {pos:w.start.slice(),attrs:w.initialAttrs.slice(),st:null};
      const st=arm.steps[Math.min(idx,arm.nSteps)-1];
      return {pos:st.pa.slice(),attrs:st.attrs.slice(),st};
    }
    function condStatus(j,attrs){
      const w=worlds[j.worldId], map={};
      w.objects.forEach((o,i)=>{map[o.id]=i;});
      return j.conditions.map(c=>{
        const oi=map[c.obj], val=c.attr==='color'?['red','green','blue'][attrs[2*oi]]:attrs[2*oi+1];
        return {text:`${c.obj}.${c.attr==='color'?'颜色':'印记'}=${colorName(c.value)}`, ok:val===c.value, actual:colorName(c.value)&& (c.attr==='color'?colorName(val):val)};
      });
    }
    function drawGrid(container,w,state,j){
      container.replaceChildren();
      const goalIds=new Set(j.conditions.map(c=>c.obj));
      const wallSet=new Set(w.walls.map(p=>p[0]+','+p[1]));
      const objAt={};
      w.objects.forEach((o,i)=>{objAt[o.pos[0]+','+o.pos[1]]=o.id;});
      for(let y=0;y<w.n;y++){
        for(let x=0;x<w.n;x++){
          const key=x+','+y, isWall=wallSet.has(key);
          const here=state.pos[0]===x&&state.pos[1]===y;
          let cls='h06-cell';
          if(isWall)cls+=' is-wall';
          if(here)cls+=' is-agent';
          if(objAt[key]&&goalIds.has(objAt[key]))cls+=' is-goalobj';
          const d=el(container,'div',null,cls);
          el(d,'span',`(${x},${y})`,'h06-coord');
          if(isWall){
            el(d,'b','#','h06-glyph');
          }else{
            const line=[];
            if(here)line.push('@');
            if(objAt[key])line.push(objAt[key]+(goalIds.has(objAt[key])?'★':''));
            el(d,'b',line.join(' ')||'·','h06-glyph');
          }
          if(objAt[key]){
            const oi=w.objects.findIndex(o=>o.id===objAt[key]);
            const col=['red','green','blue'][state.attrs[2*oi]];
            el(d,'small',`色:${colorName(col)} 印:${state.attrs[2*oi+1]}`,'h06-objattr');
          }
        }
      }
    }
    function drawFrame(){
      range.max=String(maxSteps);range.value=String(stepIdx);
      posLabel.textContent=`同步位置：${stepIdx} / ${maxSteps} 步（0=初始）`;
      prevBtn.disabled=stepIdx<=0;nextBtn.disabled=stepIdx>=maxSteps;
      for(const item of renderedTracks){
        const {arm,isNav}=item;
        const st=cellState(arm,stepIdx);
        drawGrid(item.grid,worlds[curJob.worldId],st,curJob);
        item.stepInfo.textContent=arm.nSteps===0?'本臂未执行任何环境步。':
          (stepIdx===0?`尚未执行动作；初始位置 (${st.pos[0]},${st.pos[1]})。本臂最终将执行 ${arm.nSteps} 步后停止。`:
           stepIdx<=arm.nSteps?`第 ${stepIdx} / ${arm.nSteps} 步：动作 ${arm.steps[stepIdx-1].a}${isNav&&arm.steps[stepIdx-1].ins?'（补入导航）':''} · 回执结果 ${arm.steps[stepIdx-1].outcome}`:
           `轨迹已于第 ${arm.nSteps} 步结束，此后保持终态（滑块位于第 ${stepIdx} 步，画面不变）`);
        if(stepIdx>=1&&stepIdx<=arm.nSteps){
          item.note.textContent=arm.steps[stepIdx-1].note;
        }else{
          item.note.textContent=`终止说明：${stopTxt(arm.stopReason)}；共执行 ${arm.nSteps} 个真实环境步。${stepIdx>arm.nSteps?'后续步位保持终态，不继续追加动作。':''}`;
        }
        const cs=condStatus(curJob,st.attrs);
        item.stat.textContent=`当前位置 (${st.pos[0]},${st.pos[1]})　·　当前满足条件 ${cs.filter(c=>c.ok).length}/${cs.length}　·　轨迹最终${arm.goalMet?'达成':'未达成'}目标`;
        item.condList.replaceChildren();
        for(const c of cs)el(item.condList,'span',(c.ok?'✓ ':'✗ ')+c.text,c.ok?'h06-cond is-ok':'h06-cond');
      }
    }
    function makeTrack(title,tagline,tagCls){
      const card=el(tracksWrap,'article',null,'wk-card h06-track');
      const hd=el(card,'div',null,'h06-track-hd');
      el(hd,'h3',title);el(hd,'span',tagline,'h06-track-tag '+tagCls);
      const grid=el(card,'div',null,'h06-grid');grid.style.gridTemplateColumns='repeat(5,minmax(0,1fr))';
      const stepInfo=el(card,'b',null,'h06-stepinfo');
      const note=el(card,'p',null,'h06-note-text');
      const stat=el(card,'div',null,'h06-stat');
      const condList=el(card,'div',null,'h06-conds');
      return {card,grid,stepInfo,note,stat,condList};
    }
    function drawJob(){
      renderedTracks=[];tracksWrap.replaceChildren();jobMeta.replaceChildren();refWrap.replaceChildren();
      const list=filtered();
      if(!curJobId||!jobs.some(j=>j.id===curJobId&&matches(j))){
        maxSteps=10;
        el(jobMeta,'p',list.length?'':'没有符合当前筛选的作业。可切换结果筛选或按 F 键返回全部结果。');
        el(tracksWrap,'p',list.length?'':'空态：当前筛选集为空，网格已清空。');
        refWrap.hidden=true;
        range.max=String(maxSteps);range.value=String(stepIdx);posLabel.textContent='同步位置：0 / 10 步';
        return;
      }
      refWrap.hidden=false;
      const j=jobs.find(x=>x.id===curJobId), w=worlds[j.worldId];
      curJob=j;
      maxSteps=w.maxSteps||10;
      const top=el(jobMeta,'div',null,'wk-line');
      el(top,'h3',`${j.proposalId} · 执行者 ${executorName(j.executor)}`);
      el(top,'span',(j.split==='main'?'主批':'留出')+(j.mirror?' · 镜像留出布局':''),'h06-badge');
      el(jobMeta,'p',`目标原文：${j.goalText}`);
      el(jobMeta,'p',`精确条件：${j.goalLabel}　|　BFS 最短真值步数 ${j.bfsMinSteps}　|　原批次合法交互 ${j.nLegalEmitted} 条　|　补入移动 ${j.insertedTotal} 步　|　配对结果：${PO_LABEL[j.pairOutcome]}　|　归因：${j.outcomeClass}`,'h06-goal-line');
      if(j.subReasons.length)el(jobMeta,'p','细粒度原因标签：'+j.subReasons.join('、')+'（确定性规则标签，非模型动机陈述）','h06-note');
      el(jobMeta,'h3','原批次发出的动作序列（原样保留全部 token）');
      el(jobMeta,'code',(j.emittedActions||[]).join('  ')||'（空数组）','h06-seq');
      el(jobMeta,'h3','补导航后的动作序列（金色标记为通用 BFS 补入的普通 move，真实消耗步数）');
      const seqWrap=el(jobMeta,'div',null,'h06-seq');
      const prov=j.repairedFlags||[];
      (j.repairedActions||[]).forEach((a,i)=>{
        el(seqWrap,'span',a,prov[i]?'h06-tok is-ins':'h06-tok');
      });
      if(j.nav&&j.nav.steps.some(s=>s.ins))el(jobMeta,'small','高亮金色动作 = 补入的网格寻路 move（每个真实消耗 1 步）。鼠标悬停或逐步播放「仅补导航」轨道可看到每步标记。');

      renderedTracks.push(Object.assign(makeTrack('模型原首批','离线统一口径重放（全批次，非在线早停）','tag-orig'),{arm:j.orig,isNav:false}));
      renderedTracks.push(Object.assign(makeTrack('仅补导航','离线反事实 · 未调用模型','tag-nav'),{arm:j.nav,isNav:true}));
      renderedTracks.push(Object.assign(makeTrack('规划上界','真值枚举 BFS 可达性上界 · 非模型执行','tag-plan'),{arm:j.plan,isNav:false}));
      drawFrame();

      el(refWrap,'h3','原始记录单独参考（不与首批修正配对、不算配对区间）');
      const rg=el(refWrap,'div',null,'wk-columns h06-two');
      const c1=el(rg,'div');
      pair(c1,'原在线首轮早停口径', `实际执行 ${j.onlineR0.nSteps} 步后停止（${stopTxt(j.onlineR0.stopReason)}），当轮达成=${j.onlineR0.success?'是':'否'}。原首轮共发出 ${(j.emittedActions||[]).length} 个 token，在线环境遇阻挡/无效/非法即停止，因此只执行前缀。`);
      el(c1,'p',j.onlineR0.steps.map((s,i)=>`${i+1}. ${s.a} → ${s.outcome} @(${s.pa.join(',')})`).join('；')||'本段无环境步。','h06-note');
      const c2=el(rg,'div');
      pair(c2,'原始完整两轮模型成绩', `两轮后最终达成=${j.twoRound.success?'是':'否'}，累计环境步数 ${j.twoRound.stepsUsed}，终止原因 ${stopTxt(j.twoRound.terminalReason)}。`);
      el(c2,'p',`本池单独参考汇总：原在线早停首轮主批 ${mSp.online_early_stop_r0_reference_only.success_n}/${mSp.online_early_stop_r0_reference_only.n_jobs}、留出 ${hSp.online_early_stop_r0_reference_only.success_n}/${hSp.online_early_stop_r0_reference_only.n_jobs}；原完整两轮主批 ${mSp.orig_two_round_reference_only.success_n}/${mSp.orig_two_round_reference_only.n_jobs}、留出 ${hSp.orig_two_round_reference_only.success_n}/${hSp.orig_two_round_reference_only.n_jobs}。均不与上方首批修正作配对差值。`,'h06-note');
    }
    onKeyHandler(ev=>{
      if(location.hash!=='#workshop:h06exec')return;
      if(ev.ctrlKey||ev.metaKey||ev.altKey)return;
      const t=ev.target||{}, tag=(t.tagName||'').toUpperCase();
      if(tag==='INPUT'||tag==='SELECT'||tag==='TEXTAREA'||t.isContentEditable)return;
      for(const id of ['book-modal','idea-modal','vision-modal']){
        const m=document.getElementById(id);if(m&&!m.hidden)return;
      }
      if(ev.key===' '||ev.code==='Space'){ev.preventDefault();togglePlay();}
      else if(ev.key==='ArrowLeft'){ev.preventDefault();stepTo(stepIdx-1);}
      else if(ev.key==='ArrowRight'){ev.preventDefault();stepTo(stepIdx+1);}
      else if(ev.key==='f'||ev.key==='F'){ev.preventDefault();cycleFailFilter();}
    },stopTimer);
    range.oninput=()=>{pause();stepIdx=Number(range.value)||0;drawFrame();};
    refreshJobList();
  }
  function onKeyHandler(fn,onStop){
    window.addEventListener('keydown',fn);
    const onHash=()=>{if(location.hash!=='#workshop:h06exec'&&replayCleanup){const fnClean=replayCleanup;replayCleanup=null;fnClean();}};
    window.addEventListener('hashchange',onHash);
    replayCleanup=()=>{window.removeEventListener('keydown',fn);window.removeEventListener('hashchange',onHash);if(onStop)onStop();};
  }

  return {open(target){
    if(replayCleanup){replayCleanup();replayCleanup=null;}
    if(h08Cleanup){h08Cleanup();h08Cleanup=null;}
    root.classList.toggle('wk-h08-mode', target==='h08stage'||target==='h09');
    body.replaceChildren();
    const isPath=target==='routes'||routes.some(r=>r.source===target);
    const tab=isPath?1:target==='evidence'?2:target==='guide'?3:target==='design'?4:target==='observe'?5:target==='open'?6:['h04','h041'].includes(target)?7:target==='h06exec'?8:target==='h08stage'?9:target==='h09'?10:0;
    nav.forEach((a,i)=>{a.classList.toggle('current',tab===i);a.setAttribute('aria-current',tab===i?'page':'false');});
    if(tab===1)mapRoutes(target);
    else if(tab===2)proof();
    else if(tab===3)guide();
    else if(tab===4)design();
    else if(tab===5)observe();
    else if(tab===6)openTrial();
    else if(tab===7)h04Plan(target==='h04');
    else if(tab===8)goalReplay();
    else if(tab===10)h08Cleanup=createH09(body,PAYLOAD.h09Worlds);
    else if(tab===9){
      if(typeof createH08Stage==='function')h08Cleanup=createH08Stage(body,(typeof PAYLOAD!=='undefined'?PAYLOAD.h08Stage:null));
      else el(body,'p','H08 舞台脚本未加载。');
    }
    else{
      if(!target&&lastTab!==0){filter=count('ready')?'ready':'';kind=query=selected='';}
      pool(index.get(target));
    }
    lastTab=tab;
  }};
}

// A local vector landscape for the project header. No external assets.
function drawDusk(parent){
  const ns='http://www.w3.org/2000/svg';
  function shape(name,attrs,p=svg){
    const node=document.createElementNS(ns,name);
    for(const [k,v] of Object.entries(attrs))node.setAttribute(k,v);
    p.append(node);return node;
  }
  const svg=shape('svg',{viewBox:'0 0 730 220',preserveAspectRatio:'xMaxYMax slice','aria-hidden':'true'},parent);
  const grad=shape('linearGradient',{id:'wk-dusk',x2:'0',y2:'1'},shape('defs',{}));
  ['#16132f','#494678','#af7896','#443765'].forEach((color,i)=>shape('stop',{offset:[0,.5,.8,1][i],'stop-color':color},grad));
  shape('rect',{width:730,height:220,fill:'url(#wk-dusk)'});
  for(let i=0;i<66;i++) shape('circle',{cx:(271*i+7)%733,cy:(i*i*79+18)%117,r:i%7===0?1.1:.5,fill:'#ffedd4',opacity:.65});
  for(const [r,opacity] of [[76,.04],[56,.06],[40,.1],[29,.94]])shape('circle',{cx:529,cy:74,r,fill:'#ffe1ab',opacity});
  const path=(d,fill,p=svg)=>shape('path',{d,fill},p);
  path('M0 136L159 95l74 51 39 -9 63 -44 30 16 32 37 35 -9 44 19 24 -13 38 3 92 -53 30 16 60 -15V220H0Z','#565077');
  path('M0 128L202 85l82 71 46 -18 40 21 48 -27 30 12 77 30 95 -38 30 11 80 -52V220H0Z','#39375b');
  path('M0 144L161 91l100 89 97 6 63 -23 67 24 72 -8 48 -29 33 -8 89 15V220H0Z','#242340');
  const ink='#161630';
  path('M0 164L252 155l44 32 93 5 44 9 65 -2 91 -19 26 -22 115 5V220H0Z',ink);
  for(const [x,y,z] of [[433,176,.52],[661,171,.54],[602,173,1]]){
    const tower=shape('g',{transform:'translate('+x+' '+y+') scale('+z+')'});
    shape('rect',{x:-18,y:-62,width:36,height:68,fill:ink},tower);
    for(let i=0;i<3;i++){
      const roof=shape('g',{transform:'translate(0 '+(-17-20*i)+') scale('+(1-i*.12)+' 1)'},tower);
      path('M-36 -10Q-27 -3 -9 -12L0 -20 9 -12Q27 -3 36 -10L31 -2 19 1H-19L-31 -2Z',ink,roof);
      for(let j=-2;j<=2;j++)shape('rect',{x:j*6-1.4,y:2,width:2.8,height:6,fill:'#ffc582',opacity:(i+j)%2?.65:1},roof);
    }
    path('M-2 -74L0 -95 2 -74Z',ink,tower);
  }
  for(let i=0;i<30;i++)shape('rect',{x:355+((i*113)%373),y:196-((i*113)%373)*.065+6*Math.sin(i*17),width:2,height:1.8,fill:'#f6af75',opacity:.8});
}
