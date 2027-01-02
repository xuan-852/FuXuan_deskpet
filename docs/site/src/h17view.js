// Recorded decisions only. The renderer can interpolate a recorded move or
// navigate to a fork; it cannot create action samples or extra credit.
function createH17(host,contract,data){
  const page=el(host,'div',null,'life17');
  host.insertBefore(page,contract);
  const choose=(parent,title,items)=>{
    const s=el(parent,'select');s.setAttribute('aria-label',title);
    for(const [id,label] of items)el(s,'option',label).value=id;
    return s;
  };
  const button=(parent,label,fn,cls='')=>{
    const node=el(parent,'button',label,cls);
    node.type='button';node.onclick=fn;
    return node;
  };
  const note=(parent,t)=>el(parent,'p',t);
  const pad=n=>String(n).padStart(2,'0');
  const time=k=>pad(Math.floor(k/4))+':'+pad((k%4)*15);
  const names=['甲','乙'];
  const material=e=>e.material>=0?'光源 '+'ABCDE'[e.material]:'';
  const intro=el(page,'div',null,'l17-intro');
  const head=el(intro,'div');
  el(head,'div','H17   /   同境对照      ·      第 01 组','wk-eyebrow');
  el(head,'h1','同一座洞天，两段经历');
  note(head,'两份合成相处记录，独处 30 分钟。第 15 分钟调换光源的位置。');
  const options=el(intro,'div',null,'l17-tools');
  const arm=choose(options,'对照条件',[['paired','不同经历'],['same','相同经历'],['scrambled','打乱共作关系'],
    ['feedback','减少结果反馈'],['fixed','原位不动']]);
  const blind=button(options,'隐去说明',()=>{
    const off=page.classList.toggle('l17-blind');
    blind.setAttribute('aria-pressed',String(off));
    blind.textContent=off?'显示说明':'隐去说明';
    nextTurn.hidden=off;
    render();
  });
  const panes=el(page,'div',null,'l17-pair');
  const views=names.map((name,i)=>{
    const fig=el(panes,'section');
    const stage=el(fig,'div',null,'l17-stage');
    const canvas=el(stage,'canvas');
    canvas.setAttribute('aria-label','个体'+name+'的决策示意图');
    const paint=h17Painter(canvas);
    el(stage,'b',name,'l17-label');
    const bar=el(fig,'div',null,'l17-bar');
    const what=el(bar,'strong');
    const counter=el(bar,'span');
    const reason=el(fig,'p',null,'l17-reason');
    return {paint,what,reason,counter};
  });
  const player=el(page,'section',null,'l17-player');
  const row=el(player,'div',null,'l17-row');
  const play=button(row,'▶  播放',toggle,'l17-play');
  button(row,'从头',()=>seek(0));
  const jumps=[button(row,'下一处分歧',()=>jump(diff)),button(row,'下一次成形',()=>jump(work))];
  const nextTurn=button(row,'结果改变选材',()=>{
    jump(switched);
    glance.open=true;
  });
  const swap=button(row,'看换位',()=>seek(60));
  const speed=choose(row,'回放速度',[['1','标准'],['0.5','慢放'],['3','快速']]);
  const clock=el(row,'b',null,'l17-clock');
  const track=el(player,'div',null,'l17-track');
  const marks=el(track,'div',null,'l17-marks');
  const slider=el(track,'input');
  slider.type='range';slider.min='0';slider.max='119';slider.step='1';
  slider.setAttribute('aria-label','查看指定时刻');
  slider.oninput=()=>seek(Number(slider.value));
  const foot=el(player,'div',null,'l17-foot');
  const legend=el(foot,'span');
  el(foot,'small','离线记录  ·  每格 15 秒  ·  动作插值示意');
  const glance=el(page,'details',null,'l17-audit');
  el(glance,'summary','这一步是怎么选的？');
  const readout=el(glance,'div',null,'l17-inspect');
  const receipts=names.map(()=>el(readout,'section'));
  note(glance,'“拿掉上次结果”保留现场、精力、已经学会的手势与历史统计，只将最近一次成形从当前参考里撤去，重算这一手。它没有改写后续世界。');
  const summary=el(page,'section',null,'l17-score');
  el(summary,'div','复核   /   '+data.result.n+' 组同境配对','wk-eyebrow');
  el(summary,'h2','换了位置，还认得出她吗？');
  note(summary,'按各自主动选择材料的比例，比较前后两段谁更像原先的自己。下方依次为可配对、配反、证据不足。每个房间只算一次。');
  const table=el(summary,'div',null,'l17-table');
  for(const [key,label] of [['paired','不同经历'],['scrambled','打乱经历'],['feedback','减少反馈'],['same','相同经历'],['fixed','不换位置']]){
    const score=data.result.arms[key];
    const item=el(table,'div');el(item,'b',label);
    const bar=el(item,'div',null,'l17-band');
    for(const v of score.match) el(bar,'i').style.width=(100*v/data.result.n)+'%';
    el(item,'span',score.match.join('  /  '));
  }
  const score=data.result.arms.paired;
  note(summary,'仅计算确实成形的作品时，不同经历组为 '+score.works.join(' / ')+'。全部 '+(2*data.result.n)+' 段生活里，后半程有 '+score.results.noLateWork+' 段没有新作品。');
  el(summary,'strong',data.result.gate?'本轮达到了预先约定的内部标准，仍需真人盲评。':'未达到预先约定的习惯识别标准。能看见差异，还不能断言她养成了稳定习惯。');
  el(summary,'h2','换个问题，上一次的结果有影响吗？');
  note(summary,'同一时刻只撤掉最近成形的参考，'+score.results.shadow+' / '+score.results.eligible+' 次主动选择发生变化，其中 '+score.results.redirect+' 次换了材料，其余是要不要行动的区别。相邻步来自同一次生活，不能看成独立样本。');
  const rate=k=>{const c=data.conditional[k].counts;return c.aligned+' / '+c.distinct;};
  note(summary,'追加检查了同一批记录。在有些候选符合旧关系、有些不符合的场合，原配对组 '+rate('paired')+' 次符合，打乱组 '+rate('scrambled')+' 次符合。她用得上过去的关系。此处只看当下的取舍，沿用上方习惯测试的原结论。');
  const link=el(summary,'a','实验记录与失败反例 ↗','wk-text');
  link.href='../../evidence/h17-life.md';link.target='_blank';link.rel='noopener';
  let active=false,raf=0,cursor=0,last=-1,stamp=0,disposed=false;
  const lives=()=>data.scenes[arm.value];
  const diff=i=>{const [a,b]=lives().map(x=>x[i]);return a.sel!==b.sel||a.act!==b.act;};
  const work=i=>lives().some(side=>side[i].formed);
  const switched=i=>lives().some(side=>side[i].sel>=0&&side[i].shadow>=0&&side[i].sel!==side[i].shadow);
  function jump(test){
    for(let n=1;n<120;n++){
      const k=(Math.floor(cursor)+n)%120;
      if(test(k)){seek(k);return;}
    }
  }
  function change(){
    const same=arm.value==='same',fixed=arm.value==='fixed';
    head.querySelector('p').textContent=({
      paired:'同样的 54 次共作材料，配对关系不同。独处 30 分钟，中途调换光源。',
      same:'两边载入同一段经历。时间、风和可用材料相同，用于检查额外的随机差异。',
      scrambled:'打乱先后两份作品的对应关系。保留相同的材料、次数和最后一次交流。',
      feedback:'保留共作学习与体力，停用个人结果联想、试探估值和旧投影回看。这是一组联合删减。',
      fixed:'两份经历保持不同。外界光照和风继续变化，光源的位置全程不动。'
    })[arm.value];
    swap.disabled=fixed;
    marks.replaceChildren();
    let any=false;
    for(let i=0;i<120;i++){
      const d=diff(i);any=any||d;
      el(marks,'i',null,(work(i)?'work ':'')+(d?'diff ':'')+(i===60&&!fixed?'flip':''));
    }
    jumps[0].disabled=!any;
    nextTurn.disabled=!lives()[0].some((_,i)=>switched(i));
    legend.textContent=(same?'相同经历核对':'前后半程对照')+'　·　金色为成形，紫色为分歧';
    seek(Math.floor(cursor));
  }
  function seek(k){
    active=false;cursor=Math.min(119.95,Math.max(0,k)+.94);last=-1;
    play.textContent='▶  播放';render();
  }
  function render(){
    const k=Math.min(119,Math.floor(cursor)),phase=cursor-k;
    if(k!==last){
      slider.value=k;clock.textContent=time(k+1)+' / 30:00';
      slider.setAttribute('aria-valuetext',time(k+1));
    }
    lives().forEach((life,i)=>{
      const v=views[i],e=life[k],prior=life[k-1];
      const from=prior?.x??.5,delta=e.x-from,walk=delta!==0?.46:0;
      const u=walk?Math.min(1,phase/walk):1;
      const order=k>=60&&arm.value!=='fixed'?data.layout:[0,1,2,3,4];
      const old={};
      for(let j=0;j<k;j++)if(life[j].points)old[life[j].material]=life[j].points;
      const places=e.places.map(([dx,dy],s)=>{
        const a=prior&&k!==60?prior.places[s]:[dx,dy];
        return {x:s/4,mark:page.classList.contains('l17-blind')?'':'ABCDE'[order[s]],stroke:old[order[s]],dx:a[0]+(dx-a[0])*phase,dy:a[1]+(dy-a[1])*phase};
      });
      const focus=e.f;
      v.paint({day:e.day,x:from+delta*u*u*(3-2*u),phase:Math.max(0,(phase-walk)/(1-walk)),focus,
        places,time:cursor*15,facing:Math.sign(delta),moving:u<1,action:e.act,points:e.points});
      if(last===k)return;
      const seen=life.slice(0,k+1),label=material(e);
      const action=({probe:'试探',watch:'观察',rest:'暂歇',make:'构形'})[e.act];
      v.what.textContent=action+(label?'　·　'+label:'');
      v.counter.textContent='主动选择 '+seen.filter(x=>x.sel>=0).length+'　成形 '+seen.filter(x=>x.formed).length;
      v.reason.textContent=e.formed?(e.source?'第 '+e.formed+' 件用了第 '+e.source+' 件留在这里的投影。':
        e.local?'她采用了眼前的局部轮廓。':'她用星册原线完成了第 '+e.formed+' 件。'):
        e.sel>=0?'选中了'+label+'，这一步没有新作品。':
        e.act==='rest'?'没有采纳新的提议。光照和风仍在变化。':
        e.kind==='echo'?'换一处核验曾经见过的位移。':'局部试探，核对光迹与手的关系。';
      const r=receipts[i];r.replaceChildren();el(r,'b',names[i]+'　·　'+(e.sel<0?'未主动选材':'选中'+label));
      const ref=e.prior??(e.shadow!=null?life.slice(0,k).reverse().find(x=>x.formed)?.formed:null);
      note(r,'精力 '+Math.round(e.energy*100)+'%　·　'+(ref?'上一次参考为作品 '+ref:'本步无参考作品'));
      const target=z=>z<0?'不主动选材':'选择光源 '+'ABCDE'[order[z]];
      note(r,e.shadow==null?'本步没有可撤去的结果。':'拿掉上次结果后，'+target(e.shadow)+(e.shadow===e.sel?'，选择相同。':'，选择改变。'));
      note(r,e.sel>=0?'联想贡献 '+(e.brain||0).toFixed(3)+'　·　主动试探估值 '+(e.info||0).toFixed(3):'环境探查与安静停留单独记录。');
    });
    last=k;
  }
  function tick(t){
    raf=0;if(!active||disposed||document.hidden)return;
    cursor+=Math.max(0,Math.min(t-stamp,120))*.001*Number(speed.value);
    stamp=t;
    if(cursor>=120){seek(119);return;}
    render();raf=requestAnimationFrame(tick);
  }
  function toggle(){
    active=!active;play.textContent=active?'Ⅱ  暂停':'▶  播放';
    if(active){if(cursor>=119.9)cursor=0;stamp=performance.now();if(!raf)raf=requestAnimationFrame(tick);}
  }
  const visible=()=>{if(!document.hidden&&active&&!raf){stamp=performance.now();raf=requestAnimationFrame(tick);}};
  const leave=()=>{
    disposed=true;active=false;cancelAnimationFrame(raf);
    document.removeEventListener('visibilitychange',visible);window.removeEventListener('hashchange',leave);
    page.remove();
  };
  arm.onchange=change;
  document.addEventListener('visibilitychange',visible);
  window.addEventListener('hashchange',leave);
  change();
  const fork=lives()[0].findIndex((e,i)=>diff(i)&&work(i));
  seek(Math.max(0,fork));
  return leave;
}
