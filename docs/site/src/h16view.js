// H16 • the stage and inspector are readers, not part of the observer.
function createH16(host,protocol) {
  const field=h16Bench(h16Observer()), {Trial}=field;
  const pad=n=>String(n).padStart(2,'0');
  const name=i=>'第'+(i+1)+'盏';
  const norm=v=>Math.hypot(...v);
  const vec=v=>'('+v.map(k=>k.toFixed(1)).join(', ')+')';
  const direction=([x,y])=>Math.hypot(x,y)<.1?'原地':
    ['右','右下','下','左下','左','左上','上','右上'][(Math.round(Math.atan2(y,x)*4/Math.PI)+8)%8];
  const phrase=v=>'向'+direction(v)+'移 '+norm(v).toFixed(1)+' 像素';
  const statuses={unknown:'待辨',independent:'未见跟随',responsive:'随手而动'};
  const actualNames={wind:'风动',direct:'手控',copy:'外力仿效',recording:'旧影'};
  const ease=t=>{t=Math.max(0,Math.min(1,t));return t*t*t*(10+t*(-15+6*t));};
  const mix=(a,b,f)=>a.map((x,i)=>x+(b[i]-x)*f);
  const atHand=([x,y])=>[500+81*x,414+36*y];
  const panel=el(host,'div',null,'a16');
  host.insertBefore(panel,protocol);
  const btn=(parent,label,fn,cls='')=>{
    const b=el(parent,'button',label,cls); b.type='button'; b.onclick=fn;return b;
  };
  const select=(p,items,title)=>{
    const s=el(p,'select');s.setAttribute('aria-label',title);
    for(const [value,label] of items) el(s,'option',label).value=value;
    return s;
  };
  let session,seed=20261226,reveal=false,run=false,ended=false,raf=0;
  let phase=0,hold=0,stamp=0,hot=-1,focus=-1,previous=-1,disposed=false;
  let lastStory=null,original=null;
  const hdr=el(panel,'header');
  const title=el(hdr,'div');
  el(title,'div','H16   /   我与世界     ·     交互实验','wk-eyebrow');
  el(title,'h1','照影台');
  el(title,'p','哪些光会随手而动？让她自己试一试。');
  const setting=el(hdr,'div',null,'a16-row');
  const count=select(setting,[[5,'五盏'],[3,'三盏'],[7,'七盏']],'观察区域数量');
  const mode=select(setting,[['mixed','微风'],['gust','阵风'],['recording','旧影重播'],['copy','完全模仿']],'外界扰动');
  const method=select(setting,[['regular','常规试探'],['vary','变向复核']],'试探方式');
  const newKey=()=>Math.floor(Math.random()*4294967296);
  let trialKey=newKey();
  btn(setting,'换一局',()=>{trialKey=newKey();reset((Math.imul(seed,1664525)+1013904223)>>>0);});
  btn(setting,'从头再看',()=>reset(seed));
  count.onchange=mode.onchange=method.onchange=()=>reset(seed);
  const layout=el(panel,'div',null,'a16-grid');
  const left=el(layout,'div',null,'a16-stage');
  const stage=el(left,'div',null,'a16-canvas');
  const canvas=el(stage,'canvas');
  canvas.setAttribute('aria-label','观察者全景。点击任一盏灯切换它的响应方式，或使用下方同编号的按钮。');
  const ctx=canvas.getContext('2d');
  const scale=Math.min(2,Math.max(1,window.devicePixelRatio||1));
  const back=document.createElement('canvas');
  back.width=canvas.width=Math.round(1000*scale);
  back.height=canvas.height=Math.round(520*scale);
  const bg=back.getContext('2d');
  for(const c of [ctx,bg]) c.scale(canvas.width/1000,canvas.height/520);
  h16Landscape(bg);
  const toolbar=el(left,'div',null,'a16-toolbar');
  const play=btn(toolbar,'▶  开始试探',toggle,'a16-play');
  const next=btn(toolbar,'单步',step);
  const skip=btn(toolbar,'到下个新问题',seek);
  const revealBtn=btn(toolbar,'揭晓机关',()=>{
    reveal=!reveal; update();
  },'a16-reveal');
  const side=el(layout,'aside');
  const line=el(side,'div',null,'a16-line');
  el(line,'h2','符玄的视野');
  const seq=el(line,'small');
  const lensrow=el(side,'div',null,'a16-lens');
  const lens=el(lensrow,'canvas'); lens.width=130; lens.height=130;
  lens.setAttribute('aria-label','她实际获得的局部灰度图。实线表示观测位移，虚线表示预测。');
  const text=el(lensrow,'div');
  const looking=el(text,'strong');
  const sensor=el(text,'p');
  const fact=el(side,'div',null,'a16-thought');
  const tag=el(fact,'b'),desc=el(fact,'p');
  const compare=btn(fact,'',branch,'a16-branch');
  const brief=el(side,'div',null,'a16-line');
  el(brief,'h3','她的判断');
  const score=el(brief,'small');
  const picks=el(side,'div',null,'a16-picks');
  const status=el(side,'p',null,'a16-hint');
  const tools=el(panel,'div',null,'a16-tools');
  const tips=el(tools,'div');
  el(tips,'b','试着改变她的世界');
  const instruction=el(tips,'p');
  const inputs=el(tools,'div',null,'a16-row');
  const cover=btn(inputs,'遮住视野',()=>veto('covered'));
  const stop=btn(inputs,'拦住手',()=>veto('blocked'));
  const sub=el(panel,'div',null,'a16-sub');
  const story=el(sub,'section');
  el(story,'small','上一件事  →  下一件事');
  const trail=el(story,'h3'),more=el(story,'p');
  const log=el(sub,'section');
  el(log,'small','最近的实测');
  const rows=el(log,'div',null,'a16-log');
  log.setAttribute('aria-live','off');
  const detail=el(panel,'details',null,'a16-detail');
  el(detail,'summary','查看手的回执、预测与每次试探');
  const explain=el(detail,'p');
  el(detail,'p','视野取自模拟场景的发光层，每次只读取一处 97 × 97 灰度图。其余区域只报告粗略的变动强度。先估计手的位移能解释多少变化，再找最不确定的方向。实测与预期冲突时会撤销旧判断。');
  el(detail,'p','“随手而动”只表示能预测响应。若外界完整模仿，她无法辨别直接控制和外部跟随。研究者预先提供了“换个地方尝试复现见过的变化”这一动机。具体的方向、幅度、位置和手势由每局记录决定。旁注由记录生成。');
  el(detail,'p','旧影重播会把同一布局下的常规试探预录一遍，随后让旧光迹来回播放。变向复核只有在已能初步预测、且存在同样有用但预计结果明显不同的手势时，才从中另选一个。选项切换会重开本局，局内复核方式可重现。');
  const records=el(detail,'div',null,'a16-records');
  detail.ontoggle=()=>{ if(detail.open) ledger(); };
  function ledger(){
    records.replaceChildren();
    if(!session.log.length) el(records,'p','开始后，这里会逐条记录。');
    for(const e of session.log.slice().reverse()){
      const r=el(records,'div');
      const plan=e.plan;
      el(r,'b',pad(e.id)+' · '+name(e.i)+(plan.src?'  复试 #'+plan.src.id:plan.verify?'  变向复核':'  探查')+(e.omitted?'（撤去 #'+e.omitted+'）':''));
      el(r,'span','手的目标 '+vec(plan.u)+'　实际 '+vec(e.actual));
      el(r,'span',!e.seen?'缺少局部观测':!e.moved?'手没有移开':(plan.history?'预测 '+vec(e.expected):'无旧预测')+'　实测 '+vec(e.dy));
      el(r,'span',e.conflict?'撤销旧判断':e.gap!=null?'离目标差 '+e.gap.toFixed(1)+' px':statuses[e.state]);
    }
  }
  function reset(newSeed){
    seed=newSeed;
    run=ended=reveal=false; hot=previous=focus=-1;
    hold=phase=0;lastStory=original=null;
    session=new Trial(+count.value,seed,mode.value,method.value==='vary'?trialKey:null);
    session.mind.plan(session.world.hand,session.signals);
    picks.replaceChildren();
    session.world.places.forEach((_,i)=>{
      const b=btn(picks,'',()=>disturb(i));
      b.onpointerenter=()=>{hot=i;draw();};
      b.onpointerleave=()=>{hot=-1;draw();};
    });
    explain.textContent='本局编号 '+seed+(method.value==='vary'?'　·　复核编号 '+trialKey:'')+'　·　局部光学模拟。手的位置以掌印中心为原点，光迹位移以像素计。离开本页即清空。';
    update();
  }
  function veto(which){
    const s=session;
    s[which]=!s[which];
    if(s.pending && s[which]) s.pending[which==='blocked'?'stalled':'blind']=true;
    if(s.covered||s.blocked) hold=0;
    update();
  }
  function disturb(i) {
    original=null;
    session.disturb(i); ended=false;
    if(!run&&!session.pending){hold=0;phase=0;}
    update();
  }
  // A real, reversible one-variable fork. Keep the actuator, current image,
  // fit and all other traces. Continuing commits the selected branch.
  function branch(){
    if(run) return;
    const s=session;
    if(original) {
      s.mind.traces=original.traces;
      s.pending=original.turn;
      original=null; ended=false;
    } else if(s.pending?.plan.src) {
      original={turn:s.pending,traces:s.mind.traces};
      s.mind.traces=s.mind.traces.filter(src=>src!==s.pending.plan.src);
      s.pending=null;
      ended=!s.start();
    }
    focus=s.pending?.plan.i??s.last?.i??0;
    phase=.24; update();
  }
  const under=e=>{
    const rect=canvas.getBoundingClientRect();
    const x=(e.clientX-rect.left)/rect.width*1000,y=(e.clientY-rect.top)/rect.height*520;
    return session.world.places.findIndex(p=>Math.hypot(x-p.x,y-p.y)<69);
  };
  canvas.onpointermove=e=>{
    const i=under(e); if(i!==hot){hot=i;canvas.style.cursor=i<0?'default':'pointer';draw();}
  };
  canvas.onpointerleave=()=>{hot=-1;draw();};
  canvas.onclick=e=>{ const i=under(e);if(i>=0) disturb(i); };
  function start(){
    if(session.pending) return true;
    const turn=session.start();
    if(!turn){run=false;ended=true;return false;}
    previous=focus; focus=turn.plan.i; phase=0;
    return true;
  }
  function finish(){
    const e=session.finish();
    if(original){
      session.log[session.log.length-1].omitted=original.turn.plan.src.id;
      original=null;
    }
    phase=0;
    if(e.plan.src) lastStory=e;
    if(e.conflict) lastStory=e;
    if(!e.moved||!e.seen) { run=false; }
    hold=e.conflict||e.plan.src?1500:e.discovered?880:390;
  }
  function toggle(){
    if(ended){reset(seed);}
    run=!run;
    if(run){ if(hold<=0)start();stamp=performance.now(); }
    update();
  }
  function step(){
    run=false;hold=0;
    if(start()){finish();hold=0;}
    update();
  }
  function seek(){
    run=false;hold=0;
    for(let k=0;k<session.world.places.length*18;k++){
      if(!start()) break;
      if(session.pending.plan.src){phase=.24;break;}
      finish();hold=0;
      if(!session.last.seen||!session.last.moved||session.last.conflict)break;
    }
    update();
  }
  function frame(time){
    raf=0;
    if(!run || disposed || document.hidden) return;
    const dt=Math.max(0,Math.min(80,time-stamp));stamp=time;
    if(hold>0){
      hold-=dt;
      if(hold<=0){start();update();}
    } else if(session.pending){
      phase+=dt/(session.pending.plan.src?1650:1060);
      if(phase>=1){ finish();update(); }else draw();
    }
    wake();
  }
  function wake(){if(run&&!disposed&&!raf&&!document.hidden) raf=requestAnimationFrame(frame);}
  function readback(e) {
    if(!e.seen)return '缺了一帧，保留原判断';
    if(!e.moved)return '手没动，不能算作试探';
    if(e.conflict)return '与预期相差 '+e.error.toFixed(1)+' px，撤销旧判断';
    if(e.plan.src)return (e.matched?'复现了变化':'与目标有偏差')+' · 差 '+e.gap.toFixed(1)+' px';
    if(e.state!==e.prior)return '暂判'+statuses[e.state];
    return '光迹'+phrase(e.dy);
  }
  function narrative(turn,e) {
    const p=turn?.plan;
    const i=p?.i??e?.i;
    tag.textContent='第一次试探';
    desc.textContent='先动一动手，再看哪一盏的变化能用自己的动作解释。';
    if(original && !run){
      const src=original.turn.plan.src;
      tag.textContent='同一幕，暂时拿掉第 '+src.id+' 次发现';
      desc.textContent='原本要看'+name(original.turn.plan.i)+'。'+(p?'现在她会看'+name(i)+'，手将移向'+
        direction([p.u[0]-turn.hand[0],p.u[1]-turn.hand[1]])+'。继续将沿新选择执行。':'她暂时收手了。');
    } else if(ended){
      tag.textContent='暂时收手';
      desc.textContent='眼下没有更值得验证的变化。点一盏灯改变机关，再看她会不会修正判断。';
    } else if(session.covered||turn?.blind){
      tag.textContent='视野被遮住';
      desc.textContent='现在看不清结果。这一手不能算进新证据。';
    } else if(session.blocked||turn?.stalled){
      tag.textContent='动作被拦下';
      desc.textContent='想动和实际动了是两回事。这次不能用来判断哪一盏会跟随。';
    } else if(!p && session.still.some(v=>v>0)) {
      tag.textContent='余光里有变化';desc.textContent='手已经停了，周围还有变化。再观察一次，看看旧判断还成不成立。';
    } else if(p?.verify){
      tag.textContent='换个方向核验';
      desc.textContent='照旧试可能只是碰巧。我预计光会'+phrase(p.prediction)+'，看看这次还对不对。';
    } else if(p){
      tag.textContent=p.src?'换一处，试着重现':p.challenge?'重新核对':p.history?'换个方向试探':'第一次看这盏灯';
      desc.textContent=p.src?'第 '+p.src.id+' 次，'+name(p.src.i)+'的光'+phrase(p.src.dy)+'。换到'+name(i)+'，还能做到吗？':
        p.challenge?'这里的变化有些意外。先看看自己的动作还能解释多少。':
        p.history?'往'+direction([p.u[0]-turn.hand[0],p.u[1]-turn.hand[1]])+'试一下，给还没摸清的方向补一份证据。':
        '这一处还没有足够的证据。先看清，再移动指尖。';
    } else if(e) {
      tag.textContent=e.conflict?'判断被推翻':e.plan.src?'复试结果':'第 '+e.id+' 次回执';
      desc.textContent=name(e.i)+' · '+readback(e)+'。';
    }
  }
  function storyText(turn){
    const cur=turn?.plan.src?turn:lastStory;
    if(cur?.conflict) {
      trail.textContent=name(cur.i)+'的变化出乎预料';
      more.textContent='第 '+cur.id+' 次试探，预测 '+vec(cur.expected)+'，实际 '+vec(cur.dy)+'。这处旧模型已撤回，其他位置的记忆保留。';
    } else if(cur){
      const src=cur.plan.src;
      trail.textContent='第 '+src.id+' 次的发现，带到了'+name(cur.plan.i);
      const alt=cur.shadow;
      more.textContent=name(src.i)+'曾'+phrase(src.dy)+'。'+(cur.id?readback(cur)+'。':'这一次还没动手。')+
      '拿掉这条发现，同一时刻她会'+(alt?(alt.src?'用第 '+alt.src.id+' 次的结果再试':'去探查')+name(alt.i):'停下来')+'。';
    } else {
      const saved=session.mind.traces;
      trail.textContent=saved.length?'记下了'+name(saved[0].i)+'的光迹':'她还没有可以复试的发现';
      more.textContent=saved.length?'如果另一处也能造成类似变化，她可以换一种手势去试。':'每盏灯只看局部。待她摸清手与光的关系，旧发现才可能成为下一次的目标。';
    }
  }
  function update(){
    const s=session,w=s.world,turn=s.pending,e=s.last;
    const i=turn?.plan.i??e?.i??0;
    play.textContent=ended?'↻  再看一次':run?'Ⅱ  暂停':e||turn?'▶  继续':'▶  开始试探';
    cover.textContent=s.covered?'恢复视野':'遮住视野';
    stop.textContent=s.blocked?'松开手':'拦住手';
    revealBtn.textContent=reveal?'隐藏机关':'揭晓机关';
    for(const [b,active] of [[cover,s.covered],[stop,s.blocked],[revealBtn,reveal]]) b.setAttribute('aria-pressed',String(active));
    next.disabled=ended;
    skip.disabled=ended||s.blocked||s.covered||!!turn?.plan.src||!!original;
    compare.hidden=run||s.covered||s.blocked||(!original&&(!turn?.plan.src||phase>.25));
    compare.textContent=original?'还原这次发现':turn?.plan.src?'拿掉第 '+turn.plan.src.id+' 次发现，对照看看':'';
    seq.textContent=ended?'已停下':run?'观察中':turn?'动作已暂停':'第 '+pad(s.mind.serial)+' 步';
    looking.textContent=(s.covered?'已遮挡':name(i))+'  ·  '+statuses[s.mind.tracks[i].state];
    sensor.textContent=s.covered?'无可用画面':!turn&&e?.dy?'实测 '+phrase(e.dy):
      turn?.plan.history?'预计'+phrase(turn.plan.prediction):'局部取样  97 × 97';
    score.textContent=s.mind.tracks.filter(t=>t.state!=='unknown').length+' / '+w.places.length+' 已辨';
    [...picks.children].forEach((b,j)=>{
      const track=s.mind.tracks[j];
      b.dataset.state=track.state;
      b.classList.toggle('picked',j===i);
      b.setAttribute('aria-label','改变'+name(j)+'的机关，当前判断'+statuses[track.state]);
      b.replaceChildren();
      el(b,'em',pad(j+1));el(b,'span',statuses[track.state]);
      if(reveal) el(b,'small',actualNames[w.places[j].mechanism]);
    });
    status.textContent=reveal?'下排是实际机关，仅你可见。':'随手而动只能说明可以预测，完全模仿也会产生同样的光迹。';
    instruction.textContent=s.covered||s.blocked?'用单步检查回执。恢复后如果仍有未完成的试探，可继续。':
      mode.value==='recording'?'灯光在重播旧轨迹。先试常规，再切换变向复核。点击一盏灯能让它脱离回放。':
      mode.value==='copy'?'外力在复制她的每一次动作。揭晓机关，看看她能知道多少。':
      '点任一盏灯切换它与手的关联。也可以遮住视野，或让她伸不出手。';
    narrative(turn,e);
    storyText(turn);
    rows.replaceChildren();
    if(!s.log.length) el(rows,'p','点「开始试探」观察全程，或点「单步」逐次查看。');
    for(const item of s.log.slice(-3).reverse()){
      const r=el(rows,'div');
      el(r,'b',pad(item.id)+' / '+name(item.i)); el(r,'span',readback(item));
    }
    if(detail.open) ledger();
    draw(); wake();
  }

  function circle(c,x,y,r,fill,stroke,width=1){
    c.beginPath();c.arc(x,y,r,0,Math.PI*2);
    if(fill){c.fillStyle=fill;c.fill();}
    if(stroke){c.strokeStyle=stroke;c.lineWidth=width;c.stroke();}
  }
  function segment(c,a,b,color,width=1){
    c.beginPath();c.moveTo(...a);c.lineTo(...b);
    c.strokeStyle=color;c.lineWidth=width;c.stroke();
  }
  function glow(x,y,r,col){
    const g=ctx.createRadialGradient(x,y,0,x,y,r);
    g.addColorStop(0,col);g.addColorStop(1,col.slice(0,7)+'00');
    circle(ctx,x,y,r,g);
  }
  function star(c,x,y,r,color){
    c.beginPath();
    for(let j=0;j<8;j++){
      const a=Math.PI*j/4,k=(j%2?.27:1)*r;
      c.lineTo(x+k*Math.cos(a),y+k*Math.sin(a)*1.13);
    }
    c.closePath();c.fillStyle=color;c.fill();
  }
  function optic(c,pixels,e,p){
    c.clearRect(0,0,130,130);
    if(!pixels)return;
    c.save();c.translate(65,65);
    for(let k=-40;k<=40;k+=10){
      segment(c,[-48,k],[48,k],'#ccb5eb14');
      segment(c,[k,-48],[k,48],'#ccb5eb14');
    }
    circle(c,0,0,47,null,'#c9b5ec65');
    circle(c,0,0,32,null,'#c9b5ec29');
    const start=field.centroid(pixels);
    if(start){
      const from=p?start:e?.first;
      if(from && (p?.history||e?.expected)){
        const d=p?p.prediction:e.expected;
        const to=[from[0]+d[0],from[1]+d[1]];
        c.setLineDash([3,3]);
        segment(c,from,to,'#d9acff',1.6);
        circle(c,...to,6,null,'#d9acff');
        c.setLineDash([]);
      }
      if(!p&&e?.first&&e.dy){
        circle(c,...e.first,3,'#97eee1');
        segment(c,e.first,start,'#94edd9',1.5);
      }
      c.fillStyle='#fff1bb';
      for(let j=0;j<pixels.length;j++) if(pixels[j]>0){
        c.globalAlpha=pixels[j]/255;
        c.fillRect(j%97-48,Math.floor(j/97)-48,1.1,1.1);
      }
    }
    c.restore();
  }
  function draw(){
    const s=session,w=s.world,t=s.pending;
    const f=t?ease((phase-.24)/.63):1;
    const reaching=t&&!t.stalled&&!s.blocked;
    const hand=reaching?mix(t.hand,t.plan.u,f):w.hand;
    const [hx,hy]=atHand(hand),i=t?.plan.i??s.last?.i??0;
    const current=w.places[i],prior=w.places[previous]||current;
    const gaze=t?ease(phase/.24):1;
    const [gx,gy]=mix([prior.x,prior.y],[current.x,current.y],gaze);
    ctx.drawImage(back,0,0,1000,520);
    ctx.save();
    ctx.lineCap='round';ctx.textAlign='center';ctx.textBaseline='middle';
    const progress=t?w.tick+f:w.tick;
    if(!s.covered&&!t?.blind){
      const grad=ctx.createLinearGradient(hx,hy,gx,gy);grad.addColorStop(0,'#fce8adb8');
      grad.addColorStop(1,'#eadafe49');
      ctx.beginPath();ctx.moveTo(hx,hy);
      ctx.bezierCurveTo(hx,hy-44,(hx+gx)/2,gy+115,gx,gy+57);
      ctx.strokeStyle=grad;ctx.lineWidth=1.4;ctx.setLineDash([1.5,6]);ctx.stroke();ctx.setLineDash([]);
      for(let j=0;j<4;j++){
        const v=(j+.4+progress*.4)%4/4;
        const q=1-v;
        star(ctx,q*q*q*hx+3*q*q*v*hx+3*q*v*v*(hx+gx)/2+v*v*v*gx,
          q*q*q*hy+3*q*q*v*(hy-44)+3*q*v*v*(gy+115)+v*v*v*(gy+57),j%2?2.1:3.2,'#ffecb0');
      }
    }
    for(let j=0;j<w.places.length;j++){
      const site=w.places[j],{x,y}=site;
      const isFocus=j===i&&!s.covered&&!t?.blind, hover=hot===j;
      const col=['#ffe2a0','#b8dbff','#ffc8ee','#94f7e3','#e6c6ff'][j%5];
      const [dx,dy]=w.position(j,hand,progress);
      ctx.save();ctx.translate(x,y);
      const edge=hover?'#fffcd1':isFocus?'#ffe6a8':'#cdc4f99d';
      const g=ctx.createLinearGradient(0,-y,0,-40);g.addColorStop(0,'#ffe8c800');g.addColorStop(1,'#f7d3ada8');
      segment(ctx,[0,-y],[0,-47],g);
      star(ctx,0,-79,4,'#f7d5a2');
      circle(ctx,0,-68,2.3,'#efdaae');
      const glowL=ctx.createRadialGradient(0,0,9,0,0,78);
      glowL.addColorStop(0,'#232142cc');glowL.addColorStop(.7,'#171731ae');glowL.addColorStop(1,'#21202a00');
      circle(ctx,0,0,78,glowL);
      if(isFocus||hover)glow(0,0,85,hover?'#efbf6044':'#b5b0ff44');
      circle(ctx,0,0,48,'#11102d82',edge,isFocus?2:1);
      circle(ctx,0,0,43,null,col+'58');
      for(let a=0;a<32;a++){
        const an=a*Math.PI/16;
        const b=a%8===0?58:a%2===0?52:50;
        segment(ctx,[47*Math.cos(an),47*Math.sin(an)],[b*Math.cos(an),b*Math.sin(an)],edge,a%8===0?1.8:.75);
      }
      for(const k of [-1,1]){
        star(ctx,k*48,0,4.6,edge);
        star(ctx,0,k*49,6.4,edge);
      }
      if(isFocus){
        ctx.save();ctx.rotate(progress*.23);
        for(let k=0;k<4;k++){
          ctx.beginPath();ctx.arc(0,0,61,.25,1.30);ctx.strokeStyle='#fbe29c';ctx.lineWidth=1.6;ctx.stroke();
          star(ctx,61,0,3.6,'#fff7cf');ctx.rotate(Math.PI/2);
        }
        ctx.restore();
      }
      if(t?.plan.src?.i===j&&!s.covered) {
        const v=t.plan.src.dy;
        segment(ctx,[-v[0],-v[1]],[0,0],'#ffe9ac',2);
        circle(ctx,-v[0],-v[1],4,'#fcdfa0');
        ctx.fillStyle='#ffe7b6';ctx.font='bold 16px Microsoft YaHei';
        ctx.fillText('来源  #'+t.plan.src.id,0,-98);
      }
      if(t && isFocus){
        const a=t.old[j];
        segment(ctx,a,[dx,dy],col+'c0',2);
        circle(ctx,a[0],a[1],3,null,col);
      }
      // The same luminous centre sampled by the local sensor.
      glow(dx,dy,33,col+'9a');
      ctx.save();ctx.translate(dx,dy);
      for(let k=0;k<site.shape;k++){
        ctx.rotate(2*Math.PI/site.shape);
        ctx.beginPath();ctx.moveTo(0,0);
        ctx.bezierCurveTo(6,-17,15,-18,0,-26);
        ctx.bezierCurveTo(-13,-17,-5,-12,0,0);
        ctx.fillStyle=col+'22';ctx.fill();ctx.strokeStyle=col+'be';ctx.lineWidth=1.05;ctx.stroke();
        circle(ctx,0,-26,1.8,col);
      }
      star(ctx,0,0,14,col);
      circle(ctx,0,0,4.5,'#fffce2');
      ctx.restore();
      const label=reveal?actualNames[site.mechanism]:pad(j+1);
      ctx.font=reveal?'600 17px Microsoft YaHei':'600 18px Georgia';
      ctx.fillStyle='#141329d6';
      const wide=reveal?50:21;
      ctx.beginPath();ctx.roundRect(-wide,66,wide*2,25,11);ctx.fill();
      ctx.fillStyle=isFocus?'#ffe4ab':'#e7dcff';ctx.fillText(label,0,79);
      ctx.restore();
    }
    if(!s.covered&&!t?.blind)glow(gx,gy,68,'#ffdf9d23');
    ctx.save();
    ctx.translate(500,414);ctx.scale(1,36/81);
    for(const r of [81,92,97])circle(ctx,0,0,r,null,'#e2c68fa8',1.5);
    for(let k=0;k<12;k++){
      star(ctx,81,0,5,'#e9c589');ctx.rotate(Math.PI/6);
    }
    ctx.restore();
    const mv=t?[t.plan.u[0]-t.hand[0],t.plan.u[1]-t.hand[1]]:[0,0];
    const len=Math.max(norm(mv),.01);
    if(t) segment(ctx,atHand(t.hand),atHand(t.plan.u),'#efd8ff6e',1.8);
    const effort=reaching?Math.sin(f*Math.PI):0;
    if(typeof h16Hand==='function') h16Hand(ctx,hx,hy,mv[0]/len,mv[1]/len,effort);
    glow(hx,hy,38,'#f8c57eb7');star(ctx,hx,hy,10,'#ffedb9');circle(ctx,hx,hy,4,'#fff');
    ctx.textAlign='left';ctx.font='600 17px Microsoft YaHei';
    ctx.fillStyle='#ead9bc';ctx.fillText('观 者 全 景',30,34);
    ctx.font='16px Microsoft YaHei';
    ctx.fillStyle='#f9dfb6';ctx.fillText(s.blocked?'指尖受阻':s.covered?'局部视野被遮住':'指尖  /  '+(t?'移向'+direction(mv):'停驻'),34,455);
    ctx.fillStyle='#c8bcd7';ctx.fillText('局号  '+seed,34,482);
    ctx.restore();
    const sensor=s.covered||t?.blind?null:t?t.pixels:s.last?s.last.sensor:w.read(i);
    optic(lens.getContext('2d'),sensor,t?null:s.last,t?.plan);
  }
  function visible(){ stamp=performance.now();wake(); }
  function cleanup(){
    if(disposed)return;
    disposed=true;run=false;cancelAnimationFrame(raf);
    window.removeEventListener('hashchange',cleanup);
    document.removeEventListener('visibilitychange',visible);
    panel.remove();
  }
  window.addEventListener('hashchange',cleanup);
  document.addEventListener('visibilitychange',visible);
  reset(seed);
  return cleanup;
}
