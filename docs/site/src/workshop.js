// Static site is a read-only view. The CLI rechecks the current ledger on every write.
function createWorkshop(root, board){
  const names = {ready:'可领取',blocked:'待解锁',active:'进行中',submitted:'待审核',returned:'返工中',accepted:'已通过'};
  const labels = {claim:'领取',submit:'提交',approve:'通过',return:'退回',takeover:'接管',release:'退领'};
  const tasks = board.tasks, routes = board.routes, index = new Map(tasks.map(t=>[t.id,t]));
  const count = (key, items=tasks) => items.filter(t=>t.status===key).length;
  const command = 'python -B docs/site/workshop.py ';
  let filter='', kind='', query='', who='', selected='';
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
  el(heading,'div','工坊　·　桌面与洞天　 /　第一期','wk-eyebrow');
  el(heading,'h1',board.title);
  el(heading,'p',board.goal);
  link(heading,'H19　·　符玄与云海初灯　新旧同屏 →','h19','wk-text');
  link(heading,'H18　·　云海初灯　壁纸试映 →','h18','wk-text');
  link(heading,'H17　·　同一座洞天，两段经历 →','h17','wk-text');
  const bars=el(heading,'div',null,'wk-bars');
  bars.setAttribute('role','group');
  bars.setAttribute('aria-label','按任务状态筛选');
  const tabs=el(root,'nav',null,'wk-tabs');
  tabs.setAttribute('aria-label','工坊栏目');
  const menu=[['','任务池'],['routes','四条路线'],['evidence','联调与实证'],['guide','协作规则'],['design','四层总设计'],['observe','三日观察'],['open','自主立意']];
  menu.push(['h041','H04.1 目标构思']);
  menu.push(['h06exec','从目标到行动']);
  menu.push(['h08stage','从决定到演出']);
  menu.push(['h09','观星手记']);
  menu.push(['h12','H12 · 共作余响']);
  menu.push(['h13','H13 · 兴趣从哪来']);
  menu.push(['h14','H14 · 她的下一笔']);
  menu.push(['h15','H15 · 月下书阁']);
  menu.push(['h16','H16 · 我与世界']);
  menu.push(['h17','H17 · 同一座洞天']);
  menu.push(['h18','H18 · 云海初灯']);
  menu.push(['h19','H19 · 实时壁纸']);
  const nav=menu.map(([id,name])=>link(tabs,name,id));
  el(nav[1],'small','草案');
  button(tabs,'刷新快照',()=>location.reload(),'wk-refresh').title='重新读取最近一次生成的工坊记录';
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
    const hist=el(p,'details',null,'wk-history');
    const head=el(hist,'summary');
    el(head,'span',heading+' · '+t.history.length+' 条');
    const last=t.history.at(-1);
    el(head,'small',last.at.slice(0,10)+'　'+last.actor+' · '+labels[last.action]);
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
      const s=select(bar,'领取身份',[['','选择领取身份'],...board.peers.map(k=>[k,agents[k]?agents[k]+' · '+k:k])],v=>{who=v;sync();});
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
  function details(p,t,back){
    p.replaceChildren();
    button(p,'← 返回任务列表',back,'wk-back wk-text');
    const top=el(p,'div',null,'wk-line');
    el(top,'strong',t.id+'  /  '+t.role,'wk-eyebrow');status(top,t);
    if(t.owner) el(top,'span',t.owner,'wk-owner');
    button(top,'复制任务包',async()=>{
      const txt=[board.title+' · '+t.id+' '+t.title,board.goal,t.job,'判据  '+t.check,'证据  '+t.proof,
        '允许修改  '+t.scope.join('  '),'查阅  '+t.read.join('  '),'前置  '+(t.needs.join(' ')||'无'),
        ...board.rules,...board.focus.gates.map(g=>g.join('　')),'先查询实时任务状态，成功登记后才能动手。',command+'show '+t.id].join('\n');
      fallback.textContent=txt;await copy(txt,fallback,'已复制任务说明，尚未领取');
    },'wk-btn wk-right wk-copy');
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
    if(t.routes.length){
      el(p,'h3','关联路线');
      const row=el(p,'div',null,'wk-chips');
      for(const r of routes.filter(r=>t.routes.includes(r.source)))link(row,r.name+' ↗',r.source,'wk-chip');
    }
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
    el(head,'h2','研究专题 · '+f.title);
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
    const grid=el(body,'div',null,'wk-grid wk-pool');
    const side=el(grid,'aside',null,'wk-side');
    const detail=el(grid,'article',null,'wk-card wk-detail');
    detail.tabIndex=-1;
    side.setAttribute('aria-label','共享任务');
    const head=el(side,'div',null,'wk-line wk-results');
    el(head,'h2','共享任务');
    const countLabel=el(head,'span');
    countLabel.setAttribute('role','status');
    const clear=button(head,'清除筛选',reset,'wk-text');
    const controls=el(side,'div',null,'wk-tools');
    controls.setAttribute('role','search');
    const field=el(controls,'label',null,'wk-search');
    const search=el(field,'input');
    search.type='search';
    search.placeholder='搜编号、目标、领取者或文件';
    search.setAttribute('aria-label','搜索任务');
    search.oninput=()=>{query=search.value;render();};
    search.onkeydown=e=>{
      if(e.key==='Enter' && !e.isComposing)rows.querySelector('.chosen')?.click();
    };
    const filters=[['','全部状态'],...Object.entries(names)];
    const filterBox=select(controls,'任务状态',filters.map(([k,v])=>[k,v+' · '+(k?count(k):tasks.length)]),v=>{filter=v;render();});
    const byKind=select(controls,'任务方向',[['','全部方向'],...['工程','视觉','联调','实证'].map(v=>[v,v])],v=>{kind=v;render();});
    const rows=el(side,'div',null,'wk-rows');
    const handoff=el(side,'div',null,'wk-handoff');
    el(handoff,'p','S01–S07 沿用研究记录，暂停项请先核对 Mail。');
    el(handoff,'a','春节主线验收 ↗','wk-text').href='#first-star:story';
    const sample=el(handoff,'pre',[
      '在符玄主仓先读 AGENTS.md 与 docs/governance/AGENT_CONSTRAINTS.md。统一工坊位于 docs/site/dist/index.html#workshop。',
      '先核对 Mail 和暂停决定，再运行 '+command+'list 查看可领取项。仅在获准继续时选 S01–S07 中符合分工的一项。先读 #workshop:design 的共同验收，若无可领项请报告。',
      '先用 '+command+'show ID 阅读范围、依赖、反例和验收标准。将 ID 换成任务号，NAME 换成自己的 Agent Mail 身份（OpenCode 用 RedHarbor，Antigravity 用 GreenCastle）。',
      '确认后执行 '+command+'claim ID --as NAME 。成功登记并核对文件预约后再动手。无可领项或有冲突就报告，不自动重试。',
      '用 '+command+'submit ID --as NAME --note "结果与局限" --proof "版本和证据路径" 提交独立审核。不要自审、派单、改默认入口或发布。'
    ].join('\n'),'wk-command');
    sample.hidden=true;
    button(handoff,'复制取单说明',()=>copy(sample.textContent,sample,'已复制说明，没有发送或领取任务'),'wk-text');

    // Keep all task statuses searchable on entry. Explicit filters refine the search.
    const normalize=v=>v.normalize('NFKC').toLowerCase().trim();
    const lookup=new Map(tasks.map(t=>[t.id,normalize([t.id,t.title,t.job,t.role,t.owner,t.check,t.proof,...t.scope,...t.read].join(' '))]));
    const matches=t=>(!filter||filter===t.status) && (!kind||kind===t.role) &&
      normalize(query).split(/\s+/).every(part=>lookup.get(t.id).includes(part));
    bars.replaceChildren();
    for(const [key,label] of filters){
      const value=key?count(key):tasks.length;
      if(key && !value)continue;
      const item=button(bars,'',()=>{
        filter=key;kind=query='';
        render();
        if(!wide())side.scrollIntoView({block:'start'});
      },'wk-count');
      item.dataset.status=key;
      el(item,'span',key?label:'全部');el(item,'b',String(value));
    }
    if(target){
      selected=target.id;
      if(!matches(target))filter=kind=query='';
    }
    function wide(){return window.matchMedia('(min-width: 850px)').matches;}
    function reset(){
      filter=kind=query='';
      render();
      search.focus();
    }
    function back(){
      grid.classList.remove('wk-reading');
      const active=rows.querySelector('.chosen');
      active?.focus({preventScroll:true});
      active?.scrollIntoView({block:'center'});
    }
    function choose(row,t){
      const old=rows.querySelector('.chosen');
      old?.classList.remove('chosen');
      old?.setAttribute('aria-pressed','false');
      row.classList.add('chosen');
      row.setAttribute('aria-pressed','true');
      selected=t.id;
      history.replaceState(history.state,'','#workshop:'+selected);
      details(detail,t,back);
      grid.classList.add('wk-reading');
      if(!wide()){
        detail.focus({preventScroll:true});
        detail.scrollIntoView({block:'start'});
      }else{
        row.focus({preventScroll:true});
        if(detail.getBoundingClientRect().top<0)detail.scrollIntoView({block:'start'});
      }
    }
    function render(){
      filterBox.value=filter;
      byKind.value=kind;
      if(search.value!==query)search.value=query;
      clear.hidden=!(filter||kind||query);
      for(const item of bars.children)item.setAttribute('aria-pressed',String(item.dataset.status===filter));
      rows.replaceChildren();
      grid.classList.remove('wk-reading');
      const list=tasks.filter(matches);
      countLabel.textContent=list.length+' / '+tasks.length+' 项';
      detail.hidden=!list.length;
      if(!list.length){
        const empty=el(rows,'div',null,'wk-empty');
        el(empty,'h3',tasks.length?'没有匹配的任务':'尚未收录任务');
        if(tasks.length){
          el(empty,'p','换个关键词，或清除状态和方向限制。');
          button(empty,'查看全部',reset,'wk-btn wk-primary');
        }
        return;
      }
      if(!list.some(t=>t.id===selected)){
        selected=list[0].id;
        if(location.hash.startsWith('#workshop:'))history.replaceState(history.state,'','#workshop:'+selected);
      }
      for(const t of list){
        const row=button(rows,'',()=>choose(row,t),'wk-row'+(selected===t.id?' chosen':''));
        row.setAttribute('aria-pressed',String(selected===t.id));
        el(row,'span',t.id,'wk-id');
        const desc=el(row,'span');el(desc,'b',t.title);
        el(desc,'small',[t.role,t.owner||(t.routes.length?t.routes.length+' 条路线':''),t.missing.length?'等待 '+t.missing.join(' / '):''].filter(Boolean).join(' · '));
        status(row,t);
      }
      details(detail,index.get(selected),back);
      // When the route first opens, the containing page can still be hidden.
      requestAnimationFrame(()=>{
        const active=rows.querySelector('.chosen');
        if(wide() && active)rows.scrollTop=Math.max(0,active.offsetTop-80);
      });
    }
    render();
    if(target)grid.classList.add('wk-reading');

    const notes=el(body,'section',null,'wk-topics');
    const focus=el(notes,'details',null,'wk-fold');
    el(focus,'summary','研究专题 · '+board.focus.title);
    focusPanel(focus,false);
    const rest=tasks.filter(t=>/^R\d{2}$/.test(t.id)).sort((a,b)=>a.id.localeCompare(b.id));
    if(rest.length){
      const section=el(notes,'details',null,'wk-fold');
      section.open=rest.includes(target);
      el(section,'summary','前期专题 · 长台休息与既有证据');
      const header=el(section,'div',null,'wk-line');
      el(header,'h2','长台边安静的一分钟');
      el(section,'p',board.restFocus,'wk-caption');
      el(header,'span',count('ready',rest)+' 项可领取 · '+count('accepted',rest)+' / '+rest.length+' 通过','wk-text wk-right');
      chips(section,rest.map(t=>t.id));
    }
    if(board.trial)link(notes,board.trial.title+' · '+board.trial.stage+'　查看联调记录 →','evidence','wk-text');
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
  function dusk18(live=false){
    const page=el(body,'section',null,'h18');
    const base=live?'file:///E:/FuXuanLab/scratch/20261226-H19/':'file:///E:/FuXuanLab/scratch/20261226-H18/';
    const header=el(page,'header',null,'dusk-head');
    const intro=el(header,'div');
    el(intro,'span',live?'H19  /  小红车实时壁纸':'H18  /  洞天壁纸试映','wk-eyebrow');
    el(intro,'h1','云海初灯');
    const tabs=el(header,'div',null,'dusk-tabs');
    const stage=el(page,'div',null,'dusk-stage');
    const v=el(stage,'video',null,'wk-h12-film');
    v.controls=true;v.playsInline=true;v.muted=true;v.preload='auto';
    const overlay=el(stage,'div',null,'dusk-overlay');
    overlay.setAttribute('aria-hidden','true');
    for(const [side,names] of [['left','项目 画册 文稿 日历 文件夹 笔记 云盘 音乐 相册 书签 收件箱 资料 下载 工具 备忘录 课堂 图片 作品 文库 站点 回收站 影音 编辑器 云端 设置 草稿 画笔 素材 附件 临时 参考 练习 新建 记录 日期'],['right','任务 图库 记录 课堂 消息 设计']]){
      const grid=el(overlay,'div',null,'dusk-'+side);
      for(const [i,name] of names.split(' ').entries()){
        const icon=el(grid,'div');const glyph=el(icon,'i',['✦','☺','♦','☁','✎','✧'][i%6]);
        glyph.style.background=['#365fb5','#bf6752','#158570','#8563c8','#236e9f','#bd7b30'][i%6];el(icon,'span',name);
      }
    }
    const taskbar=el(overlay,'div',null,'dusk-taskbar');
    for(let n=0;n<11;n++)el(taskbar,'i');
    const shade=el(stage,'div',null,'dusk-window');
    shade.setAttribute('aria-hidden','true');el(shade,'strong','文稿');el(shade,'span','');el(shade,'span','');el(shade,'span','');
    overlay.hidden=shade.hidden=true;
    const bar=el(page,'div',null,'dusk-head');
    const tools=el(bar,'div',null,'dusk-tabs');
    for(const [label,node] of [['模拟桌面图标',overlay],['遮住左半边',shade]]){
      const toggle=button(tools,label,()=>{node.hidden=!node.hidden;toggle.setAttribute('aria-pressed',String(!node.hidden));});
      toggle.setAttribute('aria-pressed','false');
    }
    const files=el(bar,'div',null,'dusk-tabs');
    const link=el(files,'a','打开原片 ↗','wk-text');
    el(files,'a','本机试用目录 ↗','wk-text').href=base;
    el(files,'a','核验记录 ↗','wk-text').href=live?'../../evidence/h19-wallpaper.md':'../../evidence/h18-wallpaper.md';
    const caption=el(page,'p');
    const entries=live?[
      ['新旧同屏','duet','左侧 H18，右侧 H19。两边第 16 秒都送入同一笔测试星笺，随后独立运行。请留意约 35 秒落座和 45 秒之后的双手。'],
      ['新版原片','trial3','隔离播放器 61 秒原速录像。比较发丝轮廓、落座后的视线和双手，尤其是最后十秒袖摆的方向。'],
      ['实时接入','real3','小红车独立预览实际收到的场景源画面，按采样时间回放。未投递测试星笺。'],
      ['离线循环','cloud/quiet','本机未连接时播放的坐姿短片。它只用于离线展示。']
    ]:[
      ['人物实机','dusk03','隔离版原速录像，16 秒时送入一笔测试星笺。留意施术时的右侧空间和落座后眼睛的位置。'],
      ['纯景循环','cloud-sea','24 秒无声循环，可在 Wallpaper Engine 本地打开，和日用桌宠搭配。背景里没有第二个角色。'],
      ['初版取景','dusk01','初版同条件录像。约 8 秒时星阵超出了画面，挂饰的丝线穿过屋檐。两次实机的动作时刻并不完全相同。'],
      ['16∶9 实机','openair','宽屏下的独立运行。26 秒内没有投递测试星笺。']
    ];
    const buttons=entries.map(([name],i)=>button(tabs,name,()=>show(i)));
    function show(i){
      buttons.forEach((b,j)=>b.setAttribute('aria-pressed',String(i===j)));
      const pair=live&&i===0;
      page.classList.toggle('h19-duet',pair);
      tools.hidden=pair;
      if(pair){overlay.hidden=shade.hidden=true;tools.querySelectorAll('button').forEach(b=>b.setAttribute('aria-pressed','false'));}
      v.pause();v.loop=live?i===3:i===1;v.setAttribute('aria-label',entries[i][0]);
      stage.style.aspectRatio=pair?'2560 / 860':entries[i][1]==='openair'?'16 / 9':'16 / 10';
      caption.textContent=entries[i][2];
      link.href=v.src=base+entries[i][1]+(live&&i===3?'.webm':'.mp4');
      if(!matchMedia('(prefers-reduced-motion: reduce)').matches)v.play().catch(()=>{});
    }
    v.onerror=()=>{caption.textContent='本机试用文件不可用。可在核验记录中查看试用条件和存档位置。';};
    el(page,'p',live?'在 Wallpaper Engine 的「已安装」中搜索「云海初灯」。本机 CloudSea.exe 运行时自动连接。退出程序后，卡片仍可播放离线短片。':'双击试用目录的 Evening.exe 打开独立书阁，F11 全屏，V 切换远近。图标和文稿是排版示意，不读取你的桌面。');
    const hide=()=>{if(document.hidden)v.pause();};
    document.addEventListener('visibilitychange',hide);
    show(0);
    return ()=>{document.removeEventListener('visibilitychange',hide);v.pause();v.onerror=null;v.removeAttribute('src');v.load();};
  }
  function life17(){
    const host=el(body,'section',null,'h17');
    const p=el(host,'article',null,'wk-card');
    el(p,'div','H17　/　2026.12.26　·　实验前约定','wk-eyebrow');
    el(p,'h2','同一座洞天，两段经历');
    pair(p,'从养猫想到的','一只猫玩腻了眼前的玩具，可能还想玩，也可能只想回到自己喜欢的位置。熟悉会降低新鲜感，也可能让相处更舒服。允许安静，允许再次做喜欢的事。');
    pair(p,'一个符玄','身体在哪里、变化由谁造成、当下是否舒适、自己在意什么、以前留下什么、和谁共同经历过。让同一份经历影响注意、取舍与真实结果，再由结果修正往后的判断。六个问题用来查缺口，不给每个问题另写一套行为。');
    pair(p,'检验的猜想','同一套程序，两个互不干扰的同境副本。接触相同材料，改变过往互动的联系。之后不再给偏好答案。经历若形成习惯，休息或受阻后仍会在新机会里表现出稳定、可区分的选择。用合成相处记录，不读私人桌面。');
    pair(p,'怎样排除碰巧','同一环境、同一成本和相同的初始身体状态。交换或抹去经历、打乱反馈、换布局或可用材料。报告失败、未行动和重复。不能把个体编号、场景名称、时刻或目标动作写进偏好。');
    pair(p,'什么算进步','先查经历能否改变取舍，再查自己的实测结果能否改变今后的重访。若差别只来自共作时学到的选择，就只认偏好迁移。比较独处前后段、换场与安静期。盲看能否认出她另由人评。');
    pair(p,'纠正 H16','240 局在首次没有行动提案时即停止。其中 126 局还存在没试过的可响应区域配对，当时能否到达未知。它测的是局部归因和一步选择，不能推论长期兴趣已耗尽。');
    link(p,'回到 H16 照影台 →','h16','wk-text');
    if(typeof createH17==='function' && PAYLOAD.h17) return createH17(host,p,PAYLOAD.h17);
  }
  function agency(){
    const host=el(body,'section',null,'h16');
    const panel=el(host,'details',null,'wk-card');
    el(panel,'summary','H16  ·  我与世界　/　设计、实测与尚未解决的反例');
    el(panel,'h2','这一次变化，和我刚才的动作有关吗？');
    pair(panel,'一个符玄','同一份记录要能回答我想做什么、实际做了多少、看到了什么、结果有何不同，以及下一次为什么改主意。看不见、手被拦住、证据互相矛盾时，允许她答不上来。');
    pair(panel,'她看见什么','早期桌面实验有低清余光和逐次授权的局部文字识别。H15 只看书阁。这里先用合成视野，余光只给粗线索，注视处才有细节。全景属于观察者。这里不读取桌面、聊天或日用存档。');
    pair(panel,'失败先例','两点简化实验在匀速世界里分清了 48 组。外界也恰好反向时，误判了 36 组。只凭同步无法证明控制。完全模仿时要明确承认不可区分。');
    pair(panel,'怎样检查','换数量、位置、响应方向和环境变化。拿重复动作与主动探查对照，分别检查误认、漏认和保留未知。动作未执行、遮挡和局部视野之外都不能凭空积累证据。');
    pair(panel,'后续从哪来','保留眼前画面，交换或删除之前的发现。下一次的目标或试法应随证据改变，并且能由新的实际观察否定。若只换一句解释、只多做几次动作，判为没有打通。');
    pair(panel,'做到哪算哪','本轮只测局部感知、行动归因和问题接续。另行验证身体表现、真实桌面与长期陪伴。可重复试探需要有理由，新信息不足时可以停止。');
    el(panel,'h2','12 月 26 日　·　两次可以自己做的对照');
    pair(panel,'拿掉一条发现','默认五盏、微风、常规试探。点「到下个新问题」，再拿掉第 5 次发现。场景和手的位置不变，下一次试探会从第 2 盏换到第 5 盏。按「单步」让她真的去试。');
    pair(panel,'让过去冒充现在','选「旧影重播」，分别用常规试探和变向复核。切换时会回到同样的开局。看右侧的判断，也可以揭晓机关。48 局里，常规试探误信了 160 处旧影。变向复核后，其中 159 处待辨，1 处仍误信。换成实时的「完全模仿」，两种来源仍然无法区分。');
    pair(panel,'发现改变了行动吗','在 240 局新布局与风力组合中，232 局提出了跨区域复试。另换一条真实发现，仍选原来源和落点、且采用新发现的 332 次里，318 次的结果更接近新目标。她记住了要造成什么变化，可以改用另一种手势。');
    pair(panel,'她会漏掉什么','停下后再改变一处机关，227 局纠正了判断。10 局没再看，3 局回看后仍没修正。240 局均在首次无提案时结束，126 局仍有未试的可响应区域配对。这个实验没有测量停下来以后兴趣是否消失。');
    const report=el(panel,'a','查看实验记录与复算方法 →','wk-text');
    report.href='../../evidence/h16-agency.md';
    report.target='_blank';report.rel='noopener';
    el(panel,'br');
    link(panel,'查看 H15 的半小时记录 →','h15','wk-text');
    if(typeof createH16==='function') return createH16(host,panel);
    panel.open=true;
  }
  function evening(){
    const page=el(body,'section',null,'wk-design');
    const stage=el(page,'article',null,'wk-card');
    el(stage,'div','H15   /   2026.12.26     ·     本机独立体验','wk-eyebrow');
    el(stage,'h2','月下书阁');
    el(stage,'p','送她一笔，等她收手，看看这道光还会不会出现在下一幅星阵里。');
    const root='file:///E:/FuXuanLab/scratch/20261226-H15/';
    const lab=root+'今晚试用/';
    const nav=el(stage,'div',null,'wk-h12-links');
    const open=button(nav,'复制启动路径',async()=>{
      const path=decodeURI(new URL(lab).pathname.slice(1))+'Evening.exe';
      try{await navigator.clipboard.writeText(path);open.textContent='已复制 Evening.exe 路径';}
      catch(e){open.textContent=path;}
    },'wk-btn wk-primary');
    el(nav,'a','打开试用目录 ↗','wk-text').href=lab;
    el(nav,'a','验收记录 ↗','wk-text').href='../../evidence/h15-evening.md';
    link(nav,'上轮月窗 →','h14','wk-text');
    el(stage,'p','打开 Evening.exe，首次进入约需 8 秒。按 F11 纯净观看。滚轮推拉镜头，V 切全身。右键按住画一笔，松开后按 Enter 送出或 Esc 撤回。按住掌中的星阵或窗前的星饰，左键拖动可以换个角度看。');
    const films=[
      ['同一封信','still/history','16 / 5','同版同屏，左边新开，右边载入独处半小时后的星册。第 16 秒收到同一笔。看第 22 至 40 秒，谁回到原先那件事，谁又拿起了新来信。'],
      ['长台来信','still/evening','16 / 9','秋夜，96 秒。第 52 秒送入测试星笺。约 70 秒，她试了来信的轮廓。约 79 秒，她又选了刚才成形的光轨。'],
      ['收信初版','evening/evening','16 / 9','调整视线与星阵亮度前的同条件原片。对照 52 至 58 秒，留意她刚抬手时看的方向。两次初始朝向有差异。'],
      ['画给她看','still/gesture','16 / 10','33 秒。实机窗口里的测试输入，先拉远再推近，画一笔送出，第二笔撤回。录制保留了确认控件。'],
      ['旧版与今晚版','still/together','16 / 5','左 H14，右 H15。两侧冬夜环境、种子与测试星笺一致，56 秒原速并排。画面和行为均有改动，只用于比较整体观感。'],
      ['冬夜近景','still/winter','16 / 10','单看新星册这一侧。留意收手时指尖的位置，以及歇下后她还在看什么。']
    ];
    const tabs=el(stage,'div',null,'wk-h12-switch');
    const film=el(stage,'video',null,'wk-h12-film');
    film.controls=true;film.muted=true;film.preload='metadata';film.playsInline=true;
    const caption=el(stage,'p');
    const missing=el(stage,'p','录像只保留在本机试用目录里。目录过期后仍可查看验收记录。');
    const direct=el(stage,'a','打开原片 ↗','wk-text');
    const choices=films.map(([name],i)=>button(tabs,name,()=>pick(i)));
    film.onerror=()=>{missing.hidden=!film.error;};
    function pick(i){
      const [title,file,aspect,text]=films[i];
      choices.forEach((b,j)=>b.setAttribute('aria-pressed',String(i===j)));
      missing.hidden=true;film.pause();film.style.aspectRatio=aspect;
      film.src=root+file+'.mp4';film.setAttribute('aria-label',title);
      direct.href=film.src;caption.textContent=text;
    }
    pick(0);
    const scope=el(page,'article',null,'wk-card');
    el(scope,'h2','这一晚能试什么');
    pair(scope,'星册','Ctrl + N 写一页，Ctrl + L 翻看、收起、移除或另存。F1 查看最近一次成形的原线和实际光轨。仅在两份可比的结果都已出现后才可选偏好。');
    pair(scope,'独立试用','使用本机时钟。不会接入日用版的聊天、记忆或桌面内容，不替换壁纸和自启。试用目录计划于 2027 年 1 月 2 日到期，请只用临时材料。');
    pair(scope,'半小时','实测最小化 30 分钟，决策持续，17 次成形中有 11 次沿用了旧投影。第 10 分 49 秒后没有新作品，后半段主要在歇息。');
    pair(scope,'录像条件','除收信初版和旧版对照外，均使用今晚交付的渲染程序。原速实机录制，来信和手绘由测试程序发出。「同一封信」右侧从存档重新启动，恢复了星册，姿态重新初始化。');
    pair(scope,'还缺什么','最明显的空白是她做完几轮后还能惦记什么。长时间独处时，除了构形和观察，她能主动做的事还少。');
  }
  function inquiry(){
    const page=el(body,'section',null,'wk-design');
    const head=el(page,'header',null,'wk-card');
    el(head,'div','H14   /   2026.12.26    ·    自己的日常与共同的经历','wk-eyebrow');
    el(head,'h2','同样的过去，换一种回应，会留下什么？');
    el(head,'p','她记得哪些尝试曾经被你接上。原来的东西已经做不成，新的材料能不能让她换个办法，自己把一个问题想下去？');
    const lab='file:///E:/FuXuanLab/scratch/20261226-H14/';
    const stage=el(page,'article',null,'wk-card');
    el(stage,'div','隔离体验    /    月窗与书阁','wk-eyebrow');
    el(stage,'h2','窗外的光，会不会走到她手上？');
    const films=[
      ['月窗近景','moon-window','16 / 10','冬夜近景，原速 56 秒。留意她把目光移向哪里，星迹如何落到窗边。第 16 秒送进一张测试星笺。'],
      ['书阁前后','life-compare','54 / 17','左侧是早期书阁，右侧是改过光色、手腕和坐姿的版本。双方都在第 7 秒收到相同的测试星笺，全程 52 秒。画面与行为一起改过，适合看观感。'],
      ['四季调色','wall-four-seasons-warp','32 / 9','左旧右新。春夜、夏雨、秋暮、冬雪各四秒。独立 D3D11 离屏渲染，只检查四季着色和遮挡。'],
      ['早期研究','glass-pair','54 / 17','旧版 H14.2 的两组模拟历史。两侧起始材料相同。只用于回看原速表现，不用于判定真人偏好。']
    ];
    const tabs=el(stage,'div',null,'wk-h12-switch');
    const film=el(stage,'video',null,'wk-h12-film');
    film.controls=true;film.muted=true;film.preload='metadata';film.playsInline=true;
    const caption=el(stage,'p');
    const warn=el(stage,'p','本机试用文件已移走或已过期。实验结论仍可在本页下方查阅。');
    const nav=el(stage,'div',null,'wk-h12-links');
    const direct=el(nav,'a','打开原片 ↗','wk-text');
    const choices=films.map(([name],i)=>button(tabs,name,()=>pick(i)));
    film.onerror=()=>{warn.hidden=!film.error;};
    function pick(i){
      const [title,file,aspect,copy]=films[i];
      choices.forEach((b,j)=>b.setAttribute('aria-pressed',String(i===j)));
      warn.hidden=true;film.pause();film.style.aspectRatio=aspect;
      film.src=lab+file+'.mp4';film.setAttribute('aria-label',title);
      direct.href=film.src;caption.textContent=copy;
    }
    pick(0);
    el(nav,'a','查看同屏核对记录 ↗','wk-text').href='../../evidence/h14-results.md';
    el(stage,'p','在本机试用目录打开 MoonWindow.exe。F11 切换纯净画面，Esc 返回，Ctrl + N 写一页，Ctrl + L 翻看。与 Starbook.exe 共用这一本试用星册，关掉一个再开另一个。不会改壁纸、自启或日用记忆。');
    el(stage,'p','试用目录计划于 2027 年 1 月 2 日到期。星册也会随目录清理，请只用临时材料。');
    for(const file of ['MoonWindow.exe','Starbook.exe']){
      const copy=button(nav,'复制 '+file+' 路径',async()=>{
        try{await navigator.clipboard.writeText(decodeURI(new URL(lab).pathname.slice(1))+file);copy.textContent='已复制 '+file;}
        catch(e){copy.textContent='E:/FuXuanLab/scratch/20261226-H14/'+file;}
      });
    }
    const result=el(page,'article',null,'wk-card');
    el(result,'h2','她带走了方向，静态房间仍会耗尽');
    el(result,'p','在 144 对合成经历里，旧结果已经拿走。只换你回应她的方式，下一次用新材料时，她的选择随历史改变。');
    pair(result,'0.897　完整学习','方向匹配分数，越接近 1 越能用新材料检验原来的问题。冻结学习 0.341，打乱共同经历 0.333。四千六百零八次首选独立复核一致。');
    pair(result,'6.13　次尝试','静态房间虚拟半小时的平均值。她会停下，剩余时间缺少新问题。偶然的联系也可能被误当成偏好。');
    el(result,'a','查看对照、失败与证据 ↗','wk-text').href='../../evidence/h14-results.md';
    const taste=el(page,'article',null,'wk-card');
    el(taste,'h2','会反复看同一个地方，也许想要的恰好相反');
    el(taste,'p','把她做出的两幅放在同样的光下。你可以偏爱其中一幅，也可以不选。拖动、写字或长时间停留，都不当成你喜欢。');
    pair(taste,'滑块的陷阱','80 组模拟操作者把调整推回中间，旧方法把其中 43 组当成了稳定兴趣。体验版已经撤去这个入口。');
    pair(taste,'方向的区别','偏爱相反结果的 96 对合成画像，各看四张新图。原方法的 384 对新选择完全相同。学会区分喜欢哪边后，83% 的新图选择不同。');
    pair(taste,'先记作品，慢下判断','换 96 对新画像，更谨慎地逐次检验。随机点击出现误认的有 1 组。经历 32 次，稳定方向只识别出 37 对。其余人可以留下当页的选择。');
    el(taste,'p','数字来自合成反馈。用户会不会看出区别、喜不喜欢这样的相处，需要继续看人和她一起用时发生的事。');
    for(const [path,label] of [['optics','换成光学实物'],['choice','两种相反偏好'],['sequence','检查误认'],['room','独处半小时']]){
      const item=el(taste,'a',label+' ↗','wk-text');
      item.href='../../evidence/h14-'+path+'.md';
      item.style.marginRight='1.15em';
    }
    const day=el(page,'article',null,'wk-card');
    el(day,'h2','窗户被盖住的半小时，她做了什么？');
    pair(day,'旧版两次都停得太早','各最小化 30 分钟。第一次在第 430 秒后没有新作。第二次做成 12 件，其中 8 件用过自己的旧线条，最后一件出现在第 507 秒，后半段仍为空。');
    pair(day,'一页纸不等于一根旧线条','过去按整页累计尝试次数，线条变了也很难再引起兴趣。现在把新线条和旧笔迹逐一比较。保留做过和失败的经历，换个角度画同一笔仍算熟悉。');
    pair(day,'新版本还需再看半小时','在第二份停住的存档上，换成 64 组未见曲线，有 14 组重新产生尝试，转过的旧线条也被采用过 1 次。这只说明新材料有机会进入选择。能否持续、是否值得一起生活仍需长时试用。');
    el(day,'a','实机结果与局限 ↗','wk-text').href='../../evidence/h14-results.md';
    const plan=el(page,'article',null,'wk-card');
    el(plan,'h2','三件事，分开验收');
    pair(plan,'经历与选择','144 对合成经历，看到的东西相同，只改变哪次尝试得到哪次回应。先记录她想弄清什么，再让她看到可以用的材料。');
    pair(plan,'新办法','每组新材料都再反过来试一次，取较差表现。冻结学习、打乱对应、照搬末次，都要作为对照。旧题不作新证据。');
    pair(plan,'陪伴与实用','让她真实地处理一件小事。工作结束后，可以继续、改变或放下。无字幕录像和独处记录分别看，不拿离线得分替人判断。');
    el(plan,'a','打开预先约定的验证方法 ↗','wk-text').href='../../evidence/h14-interest.md';
    link(plan,'回看 H13 →','h13','wk-text wk-right');
  }
  function plasticity(){
    const page=el(body,'section',null,'wk-design');
    const head=el(page,'header',null,'wk-card');
    el(head,'div','H13   /   2026.12.26    ·    本机离线研究','wk-eyebrow');
    el(head,'h2','假如再也做不出那一幅，她还会想试吗？');
    el(head,'p','两个人和她做过同样多的作品，最后一次也相同。只改变过去两人如何接续。独处半小时后，换掉材料，观察她自己愿意把精力花在哪里。');
    el(head,'p','能学会共同创作的规律。拿掉熟悉结果后，还看不出她愿意继续钻研那个方向。只在匿名特征的模拟环境中测量，半小时为虚拟时间。');
    const summary=el(page,'article',null,'wk-card');
    el(summary,'div','冻结评测  /  192 对经历  ·  每份存档 24 个换场分叉','wk-eyebrow');
    const columns=el(summary,'div',null,'wk-h12-study');
    for(const [title,values,copy] of [
      ['旧规律仍然可用',[48.21,17.17,82.20,16.50],'通过。换掉可塑权重，选择跟着经历走。清零后回到冻结组。'],
      ['旧结果已经不可选',[10.08,17.17,14.68,17.04],'未通过。她仍有机会探索同一属性，但没有表现出额外意愿。']
    ]){
      const cell=el(columns,'section');
      el(cell,'h2',title);
      values.forEach((value,i)=>{
        const row=el(cell,'div',null,'wk-h12-rate'+(i===2?' is-best':''));
        el(row,'span',['A　H12b','B　冻结权重','C　在线学习','D　打乱经历'][i]);
        el(el(row,'i'),'span').style.width=value+'%';el(row,'b',value.toFixed(1)+'%');
      });
      el(cell,'p',copy);
    }
    pair(summary,'差异有多大','旧规律可用时，C 比 B 高 65.04 个百分点，配对 95% 区间为 62.20 至 67.86 点。旧结果不可选时反而低 2.48 点，区间为 −3.34 至 −1.68 点。');
    pair(summary,'防止候选泄题','额外开放全部 18 种改动，统一短时负担。C 同时选对属性和档位的比例为 75.03%，B 为 5.47%，D 为 5.18%。这项诊断独立于主判据。');
    pair(summary,'尚未证实','相同数值经历换成独处来源也会得到同样权重。没有证据表明她在意的是谁陪她做过，更不能据此判断真实陪伴感。');
    pair(summary,'验证记录','首轮检查误把两人的相对评分当成同一列，已单独保留停点并修正列次核对。冻结的输入、权重、评分与门槛未变。');
    const evidence=el(summary,'div',null,'wk-h12-links');
    for(const [title,path] of [['四组汇总','result.json'],['全选项诊断','all-options.json'],['封存摘要','pin.json'],['检查修正','evaluator-fix.json']])
      el(evidence,'a',title+' ↗','wk-text').href='file:///E:/FuXuanLab/scratch/20261226-H13/'+path;
    el(summary,'p','2026.12.26 · 证据暂存至 2027.01.02 · 未接入日用桌宠','wk-caption');
    const plan=el(page,'article',null,'wk-card');
    el(plan,'h2','四组对照，分开看先天与后天');
    pair(plan,'A　已有方法','保留 H12b 的回忆与失败处理，检查引入网络是否值得。');
    pair(plan,'B　冻结权重','给她手写的初始倾向，保留短时负担，关闭长期学习。');
    pair(plan,'C　在线学习','从相同初态出发，允许真实配对改变连接。独处时不再获得用户反馈。');
    pair(plan,'D　打乱经历','同一个学习器，续作总量和末项相同，打乱哪次行动带来哪次结果。');
    pair(plan,'先天与后天','先天部分只给通用感知、投入成本和学习方式。共同经历决定具体联系。语义构思保留给按需调用的语言模型，身体由原有动作系统执行。本轮只验证选择。');
    pair(plan,'两道验收','192 对合成世界。先看能不能学会续作，再拿掉复现原结果的机会，看她是否仍想探索同一方向。两次都要求 C 分别领先 B 和 D 至少 15 个百分点，配对区间下界为正，净分化至少 15 点。');
    el(plan,'a','打开冻结方案与失败条件 ↗','wk-text').href='../../evidence/h13-plasticity.md';
    link(plan,'回看 H12 →','h12','wk-text wk-right');
  }
  function sharedLife(){
    const page=el(body,'section',null,'wk-design');
    const lead=el(page,'article',null,'wk-card');
    el(lead,'div','H12   /   2026.12.26     ·     自主生活与陪伴','wk-eyebrow');
    el(lead,'h2','一起做完的事，她还会自己去试吗？');
    el(lead,'p','模拟独处半小时，旧委托已结清，洞天换了一批材料。如果你仍能从她的新尝试里认出你们共同的经历，那段时间才有了延续。');
    const lab='file:///E:/FuXuanLab/scratch/20261226-H12/';
    const tabs=el(lead,'div',null,'wk-h12-switch');
    const viewer=el(lead,'video',null,'wk-h12-film');
    viewer.controls=true;viewer.muted=true;viewer.preload='metadata';viewer.playsInline=true;
    const description=el(lead,'p');
    const links=el(lead,'div',null,'wk-h12-links');
    const focus=button(links,'',()=>{viewer.currentTime=films[chosen][2];viewer.play().catch(()=>{});});
    const original=el(links,'a','原速录像 ↗','wk-text');
    const warn=el(lead,'p','本机录像暂不可用。可以继续查看实验结果和核对方法。');
    warn.hidden=true;
    viewer.onerror=()=>{warn.hidden=!viewer.error;};
    const films=[
      ['01　她为什么又试了一次','compare',22,'同一组合成经历。左侧只看最近一次，右侧可以回看更早的结果。约 24 秒，左侧收手，右侧接出了另一幅金色星阵。'],
      ['02　换掉共同经历','recall',5,'两边都能回想。第一幅相同，第二幅左青右紫，后来又都转金。两边的手势和节奏仍然很像。'],
      ['03　星图重开后还在吗','scroll',8,'左侧约 9 秒发起取图，自动批准后，右上方出现这次观测留下的星。右侧是同一账户重开后的连续录像。'],
      ['04　首轮对照','pair',5,'首轮方案只能引用最近一次结果。更换配对关系后，作品颜色出现分化，两边最后都收手。']
    ];
    let chosen=0;
    const selectors=films.map(([name],i)=>button(tabs,name,()=>switchTo(i)));
    function switchTo(i){
      chosen=i;
      const [title,file,start,copy]=films[i];
      selectors.forEach((b,j)=>b.setAttribute('aria-pressed',String(i===j)));
      warn.hidden=true;viewer.pause();viewer.src=lab+'H12-'+file+'.mp4';
      viewer.setAttribute('aria-label',title);original.href=viewer.src;
      focus.textContent='从 '+start+' 秒看 ▶';description.textContent=copy;
    }
    switchTo(0);
    el(lead,'p','隔离 Player · 864 × 544 双画面 · 原速静音 · 两次独立采集并排。取图是隔离脚本触发，尚无原生鼠标或日用 F2 证据。','wk-caption');
    const follow=el(page,'article',null,'wk-card wk-h12-study');
    const trend=el(follow,'div');
    el(trend,'div','H12b   /   换场后的第一步    ·    新的 128 对合成世界','wk-eyebrow');
    el(trend,'h2','能想起哪一次，影响她愿不愿再试');
    el(trend,'p','同一存档换了材料。她需要引用亲自见过的结果，在新材料上作出符合过去关系的实际改变。休息、无变化和误判都计零。');
    for(const [label,n] of [['只看最近一次',22],['仅限制失败影响',57],['仅扩大回忆',92],['两者一起',110]]){
      const row=el(trend,'div',null,'wk-h12-rate'+(n===110?' is-best':''));
      el(row,'span',label);const bar=el(el(row,'i'),'span');bar.style.width=(100*n/256)+'%';
      el(row,'b',(100*n/256).toFixed(1)+'%');row.title=n+' / 256';
    }
    el(trend,'p','两者一起提高 34.4 个百分点，配对 95% 区间为 27.7 至 41.0 点。稳定环境里，最后十分钟仍有这类尝试的只占 20.3%。');
    el(trend,'p','首轮 H12 没有过线。换场命中 44.6%，照搬末次 33.3%，差距低于约定的 15 点。H12b 换了输入与计分方式，两轮不能直接比较。');
    const scroll=el(follow,'section',null,'wk-h12-scroll');
    el(scroll,'div','共作星卷   /   隔离样例','wk-eyebrow');
    el(scroll,'h2','今晚一起留下的第二笔');
    const img=el(scroll,'img');
    img.alt='第二次成阵时实测的正面、侧面和俯视投影';
    img.src=lab+'note/sky-1798270378311.png';
    img.onerror=()=>{img.hidden=true;};
    el(scroll,'p','金色之后留下青色。批准保存时记录了 631 个点，重开后洞天读回同一份点集。题记为合成示例，不参与决策。');
    el(scroll,'p','选样例 A 或 B 可直接比较。自己的星卷首次为空。等第二幅星阵完整展开后取图。批准保存，写下题记，点「选为一对 · 入卷」。只保留你主动选的配对。');
    el(scroll,'a','打开星图原件 ↗','wk-text').href=img.src;
    el(scroll,'p','本机启动路径　E:/FuXuanLab/scratch/20261226-H12/H12.cmd','wk-caption');
    el(scroll,'p','研究文件按临时目录规则保留至 2027-01-02。');
    const limits=el(page,'article',null,'wk-card');
    el(limits,'h2','看得见的延续，和还没有解决的事');
    el(limits,'p','第六次决定里，拿掉回看更早结果的能力，她会停下。录像能看出动作分岔，单看画面还很难说出她在意的原因。作品配对可以影响她选择哪一种变化，个人尝试不能伪造一次新的共作。');
    el(limits,'p','半小时是压缩模拟。没有读聊天，没有真人长期盲评。五条稀疏样本和需要联合两项特征的关系在首轮都没能触发正确尝试。');
    const files=el(limits,'div',null,'wk-h12-links');
    for(const [title,name] of [['首轮结果','result.json'],['停手原因','diagnosis.json'],['复测结果','follow-result.json'],['实机逐步核对','runtime-verify.json']]){
      el(files,'a',title+' ↗','wk-text').href=lab+name;
    }
    el(files,'a','复测判据 ↗','wk-text').href='../../evidence/h12b-protocol.md';
    pair(limits,'她的生活','自己试过的东西留下后果。遇阻、已经弄明白或觉得不值得，都可以收手。');
    pair(limits,'共同生活','只留下你明确愿意保留的片段。掌中是正在试的东西，远处的星帮你认出它，翻开书卷可以核对起因与结果。');
    pair(limits,'你的边界','她可以独处。你可以不回应、拒绝记录或撤回。陪伴感要靠真人体验判断。此轮不读取日用聊天。');
    const protocol=el(page,'article',null,'wk-card');
    el(protocol,'div','预先约定   /   研究线','wk-eyebrow');
    el(protocol,'h2','把“她记得我”和“她只是在收尾”分开');
    pair(protocol,'同样的材料','96 对合成世界。前作相同、续作集合相同、末次相同，只改变曾经怎样一起做。另测配对打乱、空白、最近一次与纯噪声。');
    pair(protocol,'独处与换场','连续模拟半小时，存档重开再换材料。休息与失败计入分母。要求换场后分别领先两条基线至少 15 个百分点，配对区间下界均高于零。');
    pair(protocol,'反例优先','只换标签不应改变决定，噪声误报不超过 10%。验收按世界计，实机、真人可读性和跨日体验各自判断。');
    el(protocol,'a','查看冻结协议与判据 ↗','wk-text').href='../../evidence/h12-shared-interest.md';
    link(protocol,'回到四层总设计 →','design','wk-text wk-right');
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
    link(bridge,'H14 · 她的下一笔 →','h14','wk-text');
    link(bridge,'H13 · 兴趣从哪来 →','h13','wk-text wk-right');
    link(bridge,'H12 · 看共同经历怎样影响独处 →','h12','wk-text');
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

  function leave(){
    if(replayCleanup){replayCleanup();replayCleanup=null;}
    if(h08Cleanup){h08Cleanup();h08Cleanup=null;}
    body.querySelectorAll('video').forEach(v=>v.pause());
  }
  return {leave,open(target){
    leave();
    root.classList.toggle('wk-h08-mode', target==='h08stage'||target==='h09');
    root.classList.toggle('wk-h16',target==='h16');
    root.classList.toggle('wk-h18',target==='h18'||target==='h19');
    root.classList.toggle('wk-h17',target==='h17');
    const showing=body.querySelector('.wk-h12-film');
    if(showing)showing.pause();
    body.replaceChildren();
    const isPath=target==='routes'||routes.some(r=>r.source===target);
    const tab=isPath?1:target==='evidence'?2:target==='guide'?3:target==='design'?4:target==='observe'?5:target==='open'?6:['h04','h041'].includes(target)?7:target==='h06exec'?8:target==='h08stage'?9:target==='h09'?10:target==='h12'?11:target==='h13'?12:target==='h14'?13:target==='h15'?14:target==='h16'?15:0;
    bars.hidden=tab!==0 || ['h17','h18','h19'].includes(target);
    nav.forEach((a,i)=>{const active=target==='h17'||target==='h18'||target==='h19'?menu[i][0]===target:tab===i;a.classList.toggle('current',active);a.setAttribute('aria-current',active?'page':'false');});
    if(target==='h18'||target==='h19'){h08Cleanup=dusk18(target==='h19');return;}
    if(target==='h17'){h08Cleanup=life17();return;}
    if(tab===1)mapRoutes(target);
    else if(tab===2)proof();
    else if(tab===3)guide();
    else if(tab===4)design();
    else if(tab===5)observe();
    else if(tab===6)openTrial();
    else if(tab===7)h04Plan(target==='h04');
    else if(tab===8)goalReplay();
    else if(tab===11)sharedLife();
    else if(tab===12)plasticity();
    else if(tab===13)inquiry();
    else if(tab===14)evening();
    else if(tab===15)h08Cleanup=agency();
    else if(tab===10)h08Cleanup=createH09(body,PAYLOAD.h09Worlds);
    else if(tab===9){
      if(typeof createH08Stage==='function')h08Cleanup=createH08Stage(body,(typeof PAYLOAD!=='undefined'?PAYLOAD.h08Stage:null));
      else el(body,'p','H08 舞台脚本未加载。');
    }
    else{
      pool(index.get(target));
    }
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
