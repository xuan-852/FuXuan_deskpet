// Isolated Player media remain in managed scratch. FK was projected in the Player,
// using the actual rig and camera before and after the additive pose layers.
function renderBodyReview(content, data) {
  const {stats, samples, folder} = data;
  const {base, residual, interrupt} = stats;
  const path = 'file:///E:/FuXuanLab/scratch/' + encodeURIComponent(folder) + '/';
  const root = el(content,'section',null,'body-lab');
  const head = el(root,'div',null,'bd-title');
  el(head,'h2','同一次回望，为什么多转了 20°？');
  el(head,'span','2026.12.27　/　隔离 Player　·　11 s');
  el(root,'p','抬手幅度和肘部节奏传到了画面。头已经转向目标，注视层又带着头和胸转了一次。修正版保留原来的头胸动作，只让眼睛补足视线。');
  const row = el(root,'div',null,'bd-grid');
  const film = el(row,'div',null,'bd-film');
  const tabs = el(film,'div',null,'bd-tabs');
  const stage = el(film,'div',null,'bd-stage');
  const video = el(stage,'video');
  video.muted = video.controls = video.playsInline = true;
  video.preload = 'metadata';
  video.setAttribute('aria-label','身体表现隔离实录');
  const caption = el(stage,'div',null,'bd-labels');
  const note = el(film,'p',null,'bd-small');
  const jumps = el(film,'div',null,'bd-jumps');
  const error = el(film,'p','本机媒体不可用。下方离线记录仍可逐帧查看。','bd-error');
  error.hidden = true;
  video.addEventListener('error',()=>{error.hidden=!video.error;});
  const panel = el(row,'section',null,'bd-panel');
  const diagnostic = el(panel,'div');
  const top = el(diagnostic,'div',null,'bd-kicker');
  el(top,'b','离线复核　/　骨架投影');
  const clock = el(top,'output');
  const skeletons = el(diagnostic,'div',null,'bd-skeletons');
  const stageNames = ['姿态参考','小脑输出','原版提交','修正提交'];
  const edges = [[0,1,2,3],[2,4,5,6,7],[2,8,9,10],[12,11,0,13,14]];
  function svg(parent,name,attrs) {
    const n = document.createElementNS('http://www.w3.org/2000/svg',name);
    for(const [key,value] of Object.entries(attrs)) n.setAttribute(key,value);
    parent.appendChild(n);
    return n;
  }
  const figures = stageNames.map((name,i)=>{
    const cell = el(skeletons,'div',null,'bd-track-'+i);
    el(cell,'span',name);
    const drawing = svg(cell,'svg',{viewBox:'0 0 110 148','aria-hidden':'true'});
    const skeleton = svg(drawing,'path',{class:'bd-bones'});
    const joints = [0,4,5,6,7,9,10,11,12,13,14].map(()=>svg(drawing,'circle',{r:2.25}));
    const face = svg(drawing,'circle',{r:9,class:'bd-face'});
    const nose = svg(drawing,'path',{class:'bd-nose'});
    const label = el(cell,'b');
    return (points,yaw)=>{
      const xy = j=>[55+(points[j*2]-3970)*.026,15+(points[j*2+1]-4220)*.024];
      skeleton.setAttribute('d',edges.map(chain=>'M'+chain.map(j=>xy(j).join(',')).join('L')).join(' '));
      [0,4,5,6,7,9,10,11,12,13,14].forEach((j,k)=>{
        const [x,y] = xy(j);
        joints[k].setAttribute('cx',x); joints[k].setAttribute('cy',y);
      });
      const [x,y]=xy(3), offset=-Math.sin(yaw*Math.PI/180)*10;
      face.setAttribute('cx',x); face.setAttribute('cy',y-4);
      nose.setAttribute('d','M'+(x+offset)+','+(y-9)+'v10');
      label.textContent = yaw.toFixed(1)+'°';
    };
  });
  el(diagnostic,'p','头部水平角 · 负值朝画面右侧。下图的虚线是参考。','bd-small');
  const graph = svg(diagnostic,'svg',{viewBox:'0 0 440 106',class:'bd-graph',role:'img','aria-label':'原版与修正版头部转角随时间的变化'});
  const px = i=>5+430*i/(samples.length-1);
  const py = angle=>42-angle*1.28;
  for(const y of [0,-23]) svg(graph,'path',{d:'M5 '+py(y)+'H435',class:'bd-guide'});
  for(const [k,cls] of [[3,2],[6,3],[1,0]]){
    svg(graph,'polyline',{points:samples.map((s,i)=>px(i)+','+py(s[k])).join(' '),class:'bd-track-'+cls});
  }
  const cursor = svg(graph,'path',{class:'bd-cursor'});
  const scrub = el(diagnostic,'input');
  scrub.type='range'; scrub.min=0; scrub.max=samples.length-1; scrub.step=1;
  scrub.setAttribute('aria-label','逐帧比较头部转角和左手腕位置');
  const readout = el(diagnostic,'p',null,'bd-live');
  const recovery = el(panel,'div',null,'bd-recovery');
  el(recovery,'b','打断实录　/　指定暂停 M17');
  el(recovery,'h3','重新接管后，手腕用了 0.33 秒追上参考。');
  el(recovery,'p','在举手停留时暂停动作源，让 M4 接管，再从可见姿态恢复。手明显下落，恢复时重新抬起。');
  for(const [s,t] of [[interrupt.m4Start,'首次观察到 M4 接管'],[interrupt.m17Back,'M17 重新输出'],[interrupt.recovered,'回到参考附近']]){
    const mark = el(recovery,'p',null,'bd-event');
    el(mark,'strong',s.toFixed(3)+' s'); el(mark,'span',t);
  }
  el(recovery,'p','恢复判据取小脑输出首次同时满足腕位偏差小于 5 mm、头部偏差小于 1°。两次交接各有一帧跳过姿态层，录像仍完整。未验证原生呼唤或拖拽。','bd-small');
  let active, callback;
  function showFrame(i,preview=false){
    if(active==='interrupt') return;
    i=Math.min(samples.length-1,Math.max(0,i));
    const s = samples[i];
    figures.forEach((draw,k)=>draw(s[9+k],s[[1,2,3,6][k]]));
    clock.textContent=(preview?'预览　':'')+(i/30).toFixed(2)+' s';
    readout.textContent='左腕偏离参考　原版 '+s[5].toFixed(1)+' mm　/　修正 '+s[8].toFixed(1)+' mm';
    cursor.setAttribute('d','M'+px(i)+' 1v103');
    scrub.value=i;
  }
  function present(){
    showFrame(Math.floor(video.currentTime*30+.0001));
    if(!video.paused && video.isConnected && active!=='interrupt') callback=requestAnimationFrame(present);
  }
  video.onplay=()=>{ cancelAnimationFrame(callback); present(); };
  video.onpause=()=>{cancelAnimationFrame(callback);};
  video.onseeked=()=>showFrame(Math.floor(video.currentTime*30+.0001));
  function seek(t){
    video.pause();
    if(!video.error) video.currentTime=t;
    showFrame(Math.floor(t*30+.0001));
  }
  scrub.oninput=()=>seek(Number(scrub.value)/30);
  const clips = [['pair','同屏对照'],['base','原版全幅'],['residual','修正全幅'],['interrupt','打断与恢复']];
  function select(id){
    video.pause();
    active=id;
    const pair=id==='pair', stop=id==='interrupt';
    diagnostic.hidden=stop; recovery.hidden=!stop; error.hidden=true;
    [...tabs.children].forEach((b,i)=>b.setAttribute('aria-pressed',String(clips[i][0]===id)));
    stage.classList.toggle('bd-pair',pair);
    caption.replaceChildren();
    if(pair) {el(caption,'span','原版'); el(caption,'span','修正');}
    if(pair) video.poster=path+'pair.png';
    else video.removeAttribute('poster');
    video.src=path+(pair?'pair.mp4':id+'/body.mp4');
    note.textContent=pair?'原速静音 · 同机位固定裁框 · 两路输入时差最多 20 ms':'完整提交画面 · 角色图层加纯色背景 · 原速静音';
    jumps.replaceChildren();
    const marks = stop ? [[3.4,'打断前'],[3.8,'手落下'],[4.54,'交回'],[4.87,'追上']] :
      [[.98,'先看'],[1.85,'跟随'],[2.75,'翻腕'],[3.4,'停留'],[4.83,'回望'],[7.4,'收手']];
    for(const [t,text] of marks){
      const button=el(jumps,'button');
      el(button,'small',t.toFixed(2)+' s'); el(button,'span',text);
      button.onclick=()=>seek(t);
    }
    showFrame(pair?99:0,pair);
  }
  for(const [id,text] of clips) el(tabs,'button',text).onclick=()=>select(id);
  select('pair');
  const analysis = el(root,'section',null,'bd-summary');
  el(analysis,'h3','哪里留下了动作，哪里改了动作');
  const table=el(analysis,'table');
  const tr=el(el(table,'thead'),'tr');
  for(const label of ['相对参考','小脑输出','原版提交','修正提交']) el(tr,'th',label);
  const tbody=el(table,'tbody');
  for(const [label,values] of [
    ['头部水平角误差',[base.mid.yaw,base.end.yaw,residual.end.yaw].map(n=>n<.01?'＜0.01°':n.toFixed(2)+'°')],
    ['左腕位置误差',[base.mid.hand,base.end.hand,residual.end.hand].map(n=>n<.01?'＜0.01 mm':n.toFixed(1)+' mm')],
    ['左腕局部旋转误差',[base.mid,base.end,residual.end].map(v=>v.local[5].toFixed(2)+'°')],
    ['左肘局部旋转误差',[base.mid,base.end,residual.end].map(v=>v.local[4].toFixed(2)+'°')]]){
    const r=el(tbody,'tr'); el(r,'th',label);
    for(const v of values) el(r,'td',v);
  }
  el(analysis,'p','左腕在画面里上下移动约 69 像素，原版和参考相差不到 1 像素。头部转过 10° 的时刻从参考的 1.28 秒提前到 1.16 秒，修正后回到 1.28 秒。');
  el(analysis,'p','0.40–10.00 秒按输入时钟每 20 ms 对齐，取绝对误差均值。局部旋转以四元数夹角计，0.00° 受精度限制。衣袖和手型仍在修正姿态。画面中手抬得差不多高，腕部转角仍有偏差。','bd-small');
  const details = el(root,'details');
  el(details,'summary','来源、动作通道、复现与局限');
  el(details,'p','自制 30 Hz 诊断表演，使用项目本机模型比例和同一机位。24 个姿态槽映射 21 根主骨，另给水平视线目标。51 槽动作库中还有 30 根指骨，逐指动作由现有表现层补足。此次没有使用动作生成模型或自主选景。');
  el(details,'p','从 MotionBricks 解码后的 M17 数据包进入，经过 M9 重定向、M15 足部 IK、ActionChunkBridge 和 MotionCerebellum。小脑输出取自 BodyPoseCommit 首层，最终值取自提交后的骨骼。衣发随实机画面复核。离线图使用相机投影，头部标线示意水平角。参考和修正版曲线大部分重合。');
  el(details,'p','原版按目标驱动头胸跟随，修正版只在这条完整头轨上改为眼睛补差。进场约 0.35 秒的交接混合保留在片头，首个观测的腕位差约 168 mm。手掌略僵，站姿偏直。单次样本无法给出整体灵动感百分比。');
  el(details,'p','隔离 Windows Player · 2026-12-27 12:45 录制，12:50 导出。本机封装程序来自 12 月 26 日，替换的是隔离程序集。每路 330 个采样，按每秒 30 帧播放。打断从姿态源触发。未验证正式版、原生输入或真实接触力。证据保留至 2027-03-31。');
  el(details,'p','基线 ef7dc15d · 诊断 b1475074 · scripts/test/first_star_body.py。三路输入 SHA-256 同为 '+base.input.slice(0,16)+'…');
  const links=el(details,'div',null,'bd-links');
  for(const [label,file] of [['同屏片','pair.mp4'],['原版片','base/body.mp4'],['修正片','residual/body.mp4'],['打断片','interrupt/body.mp4'],['离线数据','metrics.json'],['测试结果','test_results.xml']]){
    const a=el(links,'a',label); a.href=path+file; a.target='_blank'; a.rel='noopener';
  }
  el(details,'p','ReactMotion 仅核对公开接口。动作码需配套解码器与归一化参数。保留 263 维中间特征，再核对关节、轴向与帧率。仅用 22 点坐标无法唯一恢复腕扭转。没有运行权重或接入实机。');
}
