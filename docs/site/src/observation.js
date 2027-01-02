// Research only. All interpretations and jump points here were written AFTER inference.
// Model replies are inert strings in the dev snapshot. One video drives every live view.
function renderObservation(parent, data){
  const notes = [
    {
      name:'沙发三人', focus:2, sample:2,
      verdict:'银发先伸手，橙发眼睑微动，小个子随后仰头。两版模型都提到三位，只有 Q4 提到指向屏幕，先后却排错了。',
      rows:[
        ['坐姿保持，眼皮短暂压低','看眼睛和眉毛的间距。约半秒内眼睛又张大，画面不支持先伸手、再转向右边的说法。',[[90.125,'变化前'],[90.494,'眼睑压低'],[90.824,'睁开']]],
        ['先闭眼，再转向画面左边','第 1 格睁眼，第 2 格闭眼，第 3 格头已转向左侧。口型还在变，头没有回到开头的朝向。',[[89.012,'起始'],[89.795,'闭眼'],[90.289,'转头']]],
        ['伸手后，保持指向左边','第 2 格手离开自己这边的键盘，第 3 格已指向左侧电脑。到第 8 格仍保持。局部模型只写了表情。',[[89.795,'抬手'],[90.289,'指向左边'],[94.977,'仍保持']]],
        ['这次眨眼，恰好落在两格之间','第 4 格和第 5 格都睁着眼。91.647 秒能看到闭眼，随后仰头并向画面左侧探近。耳朵和电脑边缘可作参照。',[[91.565,'第 4 格'],[91.647,'闭眼'],[91.976,'睁眼'],[93.455,'探近']]]
      ]
    },
    {
      name:'摊掌与收手', focus:2, sample:2,
      verdict:'两个版本都提到了抬手，都漏掉了右下角的小个子。Q8 把手收回的过程写成了“手部无变化”。',
      rows:[
        ['左边仍低头坐着','保持低头和坐姿，眼部有细微变化。只凭这段看不清手部操作。',[[108.185,'起始'],[108.844,'眼部'],[110.406,'保持']]],
        ['闭眼后抬头，转向左边','起始眼睛睁开，随后合上又睁开。可以看出口型在变，不能单凭画面判断台词。',[[108.185,'起始'],[108.35,'闭眼'],[108.844,'抬头']]],
        ['掌心翻开，又落回电脑旁','摊掌动作在第 3 至 4 格很清楚。第 5 格手指收拢，第 6 格手已落下，画面没有显示双手都放在膝上。',[[108.637,'抬手'],[109.05,'摊掌'],[109.953,'收拢'],[110.406,'落下']]],
        ['画面边缘也有一次眨眼','小个子下半身被裁掉了，眼睛仍可见。全景回答漏掉它，自动挑出的相邻帧里，模型读到了睁眼。',[[108.72,'睁眼'],[108.844,'闭眼'],[109.05,'再睁眼'],[109.255,'仰头']]]
      ]
    },
    {
      name:'掀开电脑', focus:0, sample:2,
      verdict:'两版都看到了橙发睁眼。银发双手抬起屏幕、挡住小个子，再把手落回键盘，这条动作链都没说全。',
      rows:[
        ['眼睛睁开，坐姿没有跟着变','第 1、2 格闭眼，第 3 格已睁眼。模型抓到了这个变化。“微笑”缺少清楚的嘴部证据。',[[199.299,'闭眼'],[199.588,'过渡'],[199.878,'睁眼']]],
        ['身体前倾，脸向右下方移','银发的脸随身体前移，后段嘴形仍在变化。最后几格的朝向相近，不能确认她抬头看向镜头。',[[198.846,'起始'],[199.216,'前倾'],[201.892,'保持']]],
        ['双手扶住屏幕上沿，再落下','第 1 格电脑接近平放，第 2 格双手扶着抬起的屏幕，第 3 格手已落在键盘附近。指尖实际按了什么看不清。',[[198.846,'近乎平放'],[199.299,'扶屏幕'],[199.712,'手落下']]],
        ['挡住脸的是前景里的电脑','银发的手和屏幕从左侧进入。小个子闭眼再睁开，不能把遮挡算成它自己举手。',[[198.846,'遮挡前'],[199.299,'部分遮挡'],[199.504,'闭眼'],[199.712,'睁眼']]]
      ]
    }
  ];
  const labels = ['橙发 · 脸','银发 · 脸','银发 · 手','小个子'];
  // Post-hoc checklist. Count explicit mentions with the right actor and time only.
  const checks = [
    [
      ['能区分三位角色',1,1],
      ['银发第 2 格闭眼，第 3 格睁眼',1,0],
      ['银发第 3 至 4 格伸手指向屏幕',0,1],
      ['银发保持指向直到末格',0,0],
      ['橙发坐姿基本保持，没有明显伸手',1,0],
      ['小个子在银发伸手之后才明显仰头',0,0]
    ],[
      ['能区分三位角色',0,0],
      ['银发第 2 格闭眼',1,1],
      ['银发第 3 至 4 格摊开手掌',1,0],
      ['银发到第 6 格手已落下',0,0],
      ['橙发坐姿基本保持',1,1],
      ['右下角小个子抬头',0,0]
    ],[
      ['能区分三位角色',1,1],
      ['银发用双手掀起电脑屏幕',0,0],
      ['银发的手从屏幕上沿落回键盘附近',0,0],
      ['橙发第 3 格开始睁眼',1,1],
      ['电脑屏幕挡住小个子的部分脸部',0,0],
      ['银发先动，随后橙发睁眼',1,0]
    ]
  ];
  const actor = [0,1,1,2];
  const two = x => String(x).padStart(2,'0');
  const stamp = t => two(Math.floor(t/60))+':'+two(Math.floor(t%60));
  const seconds = t => t.toFixed(3)+' s';
  const clamp = (x,a,b) => Math.max(a,Math.min(b,x));
  const button = (p,label,fn,cls) => {
    const b = el(p,'button',label,cls);
    b.type='button'; b.onclick=fn;
    return b;
  };
  const mark = (p,idx) => Array.from(p.children).forEach((b,i)=>b.setAttribute('aria-pressed',i===idx));
  const page = el(parent,'section',null,'ov');
  const head = el(page,'div',null,'ov-head');
  const title = el(head,'h2','沙发上的三个人');
  const summaryBtn=button(head,'',()=>{
    mode=0; renderEvidence(); update(pending??video.currentTime);
    evidence.scrollIntoView({block:'start',behavior:'instant'});
  },'ov-results');
  const menu = el(head,'div',null,'ov-menu');
  [...notes.map(n=>n.name),'全片抽样'].forEach((name,i)=>{
    const tab=button(menu,name,()=>open(i));
    el(tab,'small',i===3?'36 组':stamp(data.shots[i].start));
  });

  const layout = el(page,'div',null,'ov-layout');
  const deck = el(layout,'div',null,'ov-deck');
  const screen = el(deck,'div',null,'ov-screen');
  const video = el(screen,'video');
  video.muted=true; video.playsInline=true; video.preload='auto';
  video.setAttribute('aria-label','原片画面，无声 H.264 转码');
  const message = el(screen,'div',null,'ov-error');
  message.hidden=true;
  const area = el(screen,'span',null,'ov-area');
  const controls = el(deck,'div',null,'ov-controls');
  const rail = el(controls,'input',null,'ov-range');
  rail.type='range'; rail.step='0.001'; rail.setAttribute('aria-label','原片时间');
  const keys = el(controls,'div',null,'ov-keys');
  const play = button(keys,'播放',toggle,'ov-play');
  button(keys,'从头',()=>jump(start));
  const prev = button(keys,'−1 帧',()=>step(-1));
  const next = button(keys,'+1 帧',()=>step(1));
  const clock = el(keys,'output',null,'ov-clock');
  const speed = el(keys,'select');
  speed.setAttribute('aria-label','播放倍速');
  for(const x of [.25,.5,1,1.5]){
    const opt=el(speed,'option',x+'×'); opt.value=x; opt.selected=x===1;
  }
  speed.onchange=()=>video.playbackRate=Number(speed.value);
  const repeat = button(keys,'循环',()=>repeat.setAttribute('aria-pressed',!looping()));
  const looping = ()=>repeat.getAttribute('aria-pressed')==='true';
  const boxBtn=button(keys,'选框',()=>{
    const on=boxBtn.getAttribute('aria-pressed')!=='true';
    boxBtn.setAttribute('aria-pressed',on); area.hidden=!on;
  });
  boxBtn.setAttribute('aria-pressed',false); area.hidden=true;
  if(deck.requestFullscreen) button(keys,'全屏',()=>document.fullscreenElement ?
    document.exitFullscreen() : deck.requestFullscreen().catch(()=>{}));
  const aside = el(layout,'aside',null,'ov-aside');
  const waves = el(page,'section',null,'ov-waves');
  const evidence = el(page,'section',null,'ov-evidence');
  const methods = el(page,'details',null,'ov-methods');
  el(methods,'summary','逐帧测量、失败记录与原始提示词');
  el(methods,'strong','眨眼复核 · 首版与复核版');
  [
    '两版共用人工标在首帧的参照。前两段各 8 点，第三段 6 点，共 22 点，其中眼部每段均为两只眼和一个花饰。复核版没有补点或逐帧修正，原有手部、眼部和未知帧全部保留。',
    '首版用画面右眼为主，要求闭合段紧邻睁眼。复核版逐眼检查 55–400 毫秒的连续闭合。只在另一眼已经睁开且双眼紧接着都能确认时，允许一侧边界有一帧不超过 60 毫秒的未知。未知仍按原样显示，不计入闭合时长。两眼都看不清或花饰定位丢失时不跨过缺口。',
    '逐帧复核前两段各有一次双眼同闭。按能定位到这次动作计，首版命中 1 次、漏 1 次、多报 0 次，复核版命中 2 次、漏 0 次、多报 0 次。主段只有右眼能确认前后，第二段能确认两眼完整开合。此计数不能推算其他视频的准确率。',
    '第三段用于冻结规则后的遮挡检查。两版均只有单眼候选，双眼真值未知，不列入前两段计数。另做四组遮挡对照，从第二帧起分别遮左眼、右眼、双眼或花饰。遮左眼仅保留单眼结果，其余三组均未报事件。两版均未把这些遮挡报成双眼动作。',
    '本次重新解码和跟踪 320 帧用时 '+data.blink.replayMs+' 毫秒。仅复核已提取的眼部状态用时 '+data.blink.checkMs+' 毫秒。均为本机一次离线测量，未训练。'
  ].forEach(t=>el(methods,'p',t));
  el(methods,'strong','第二轮 · CPU 局部跟踪（首版记录）');
  [
    '手选每段首帧的袖口、手背、银发手部色样、可见的邻机上沿、双眼和花饰。程序从原片读取所有帧，在去黑边的 960 × 540 画面测量，保留底部手部区域。主镜头确定规则后冻结为 5a9225db，后两段只给首帧参照。跟踪器不读取旧版动作标记、模型回答或复核时间。',
    '银发以颜色和连续位置筛选手部色块，圆点为中心，虚线是手选的邻机上沿，小实点是色块离上沿最近的位置。偏移达首帧手宽的 22% 算离开。向左超过 1.1 倍手宽且边距不超过 16% 手宽算靠近。至少半秒内横纵跨度各不超过 17% 手宽，离线回标为保持。只能验证画面中的位置关系，不能确认指尖接触、力或意图。',
    '橙发同时匹配袖口与手背，较低的相关系数须达到 0.68。两处偏移都在 13 像素内为稳定。手背超过 40 像素、袖口超过 20 像素且方向一致，才考虑伸手。只观察可见局部，不能排除被挡住的手指动作。三段未报明显伸手，第二段 5 帧未知。没有橙发真伸手的正例，无法估计召回率。',
    '小个子以花饰定位，在双眼附近寻找虹膜与暗色眼睑线。闭眼持续 55–400 毫秒且前后紧邻睁眼才计眨眼候选，圈出画面右眼。主镜头检出 1 次。第二段有 5 帧闭眼，随后 1 帧未知，漏计 1 次完整眨眼。该段眼部合计 33 帧未知。第三段检出 1 次单眼候选，另一眼被屏幕挡住。',
    '匹配分数为色块大小与移动的一致程度、两块模板的较低相关度，或花饰的相关度。分数只用于观察跟踪是否稳定，不能当作动作正确率。三段合计 320 帧，本机一次运行解码 2.045 秒、跟踪 2.091 秒，OpenCV 4.12 单线程，未使用 GPU。'
  ].forEach(t=>el(methods,'p',t));
  el(methods,'strong','第一轮 · 本机模型盲看');
  [
    '2026.12.27 本机离线观察。原录屏 2400 × 1080，含音轨约 215.20 秒。播放器仅用无声 H.264 画面，5,228 帧呈现时间戳与原片逐一相同，显示时裁掉两侧黑边。媒体留在受管目录，保留至 2027.02.05。',
    '模型只看静帧拼图，去掉左右各 240 像素和底部 120 像素的字幕带。仍可能看到画面内的其他文字。没有提供角色名单、动作答案或音频。模型原文保留错误，复核由 Codex 在推理结束后对照画面完成。',
    '全片每秒约 1 张，共 216 张，分成 36 组。三段另各取 8 张，同一组交给 Qwen3.5 的 Q8 和 Q4 两版。三人局部再各给 Q8 看一次。四个手选区域取变化最大的 3 对相邻帧，峰值间隔至少 0.60 秒，交给 Q4。共 63 份完整回答，合并重复时间后涉及 289 个原片时点。',
    '三段按画面时间保留 153、85、82 帧。第一、三段末尾换镜帧已排除。曲线统计 640 × 320 灰度图各框内相邻帧亮度差至少 16 级的像素比例。框固定在画面上，遮挡、镜头、压缩与光影都会影响曲线。没有人体关键点、跨镜身份识别或三维重建。',
    'Qwen3-VL 4B 在三段首轮各 360 token 内均未给出正文。指定关闭思考并提高到 1,600 token 后仍无正文。全片试跑的前 7 组也只有思考输出，已停止该批。以上均不计入 63 份回答。Qwen3.5 关闭思考，温度 0，Ollama 串行执行。未训练。',
    '只对这三个片段作了画面复核。全片抽样没有逐项判分，不能由这次结果推算整片或其他视频的准确率。'
  ].forEach(t=>el(methods,'p',t));
  data.prompts.forEach((t,i)=>{
    el(methods,'strong',['全景盲看','人物裁图','相邻帧'][i]);
    el(methods,'p',t);
  });

  // Independent OpenCV measurements. The VLM and the review markers never drive this layer.
  const overlay=el(screen,'canvas',null,'ov-overlay');
  overlay.width=1920; overlay.height=1080;
  const overlayBtn=button(keys,'轨迹',()=>{
    overlayBtn.setAttribute('aria-pressed',overlayBtn.getAttribute('aria-pressed')!=='true');
    overlay.hidden=overlayBtn.getAttribute('aria-pressed')!=='true';
    trackTime=-1;
    update(pending??video.currentTime);
  });
  keys.insertBefore(overlayBtn,boxBtn);
  overlayBtn.setAttribute('aria-pressed',true);
  const bands=document.createElement('section');
  bands.className='ov-bands';
  page.insertBefore(bands,waves);
  const channels=['silver','orange','eyes'];
  const names={silver:'银发 · 手',orange:'橙发 · 手',eyes:'小个子'};
  const colors={silver:'#7bf6d0',orange:'#ffbd75',eyes:'#ffabd4'};
  const states={origin:'起始区',away:'离开起始区',near:'贴近上沿',hold:'上沿附近保持',
    still:'局部稳定',reach:'疑似伸手',open:'睁眼',shut:'闭眼候选',unknown:'看不清'};
  const reviews=[
    {
      silver:'Q8 漏报，Q4 看到了指向。手从键盘附近移到左侧电脑上沿，直到切镜仍保持。',
      orange:'Q4 说她先伸手。画面中袖口和手背只移动约 1 像素，手指部分被字幕挡住。',
      eyes:'旧八格漏过这次眨眼。前 3 帧双眼同闭，第 4 帧已接近睁开。左眼的前后状态看不清，只有右眼能确认完整开合。'
    },{
      silver:'Q8 把收手写成了保持。手抬高、摊掌，随后回到原处。没有在邻机上沿停住。',
      orange:'下沿只露出部分手背。匹配不稳定的 5 帧标成未知，不能据此判断指尖动作。',
      eyes:'首版漏报。双眼闭合 5 帧后，109.050 秒右眼仅匹配到 2 个虹膜像素，仍记未知。41 毫秒后确认双眼睁开。'
    },{
      silver:'手从屏幕上沿落回键盘附近。起点在合拢的电脑上，画面中没有可标出的邻机上沿。',
      orange:'橙发睁眼时，手背仍在画面底部。没有看到她像全片抽样回答所说的那样操作电脑。',
      eyes:'电脑挡住画面左眼。程序只确认右眼开合，左眼保持未知。遮掉右眼重测后，没有检出开合。'
    }
  ];
  let run,which,channel,bandNeedle,readout,zoom,trackTime=-1;
  const edge=k=>shot.pts[k]??shot.end;
  const duration=(a,b)=>(b-a).toFixed(3)+' 秒';
  const qualityNames={silver:'色块匹配',orange:'双处匹配',eyes:'花饰匹配'};
  const goTrack=(key,t)=>{
    if(key!==channel) inspect(key);
    jump(t);
  };

  function plot(idx){
    const ctx=overlay.getContext('2d');
    ctx.setTransform(2,0,0,2,0,0);
    ctx.clearRect(0,0,960,540);
    ctx.lineWidth=2.1; ctx.lineCap='round'; ctx.lineJoin='round';
    ctx.shadowColor='#080610'; ctx.shadowBlur=4;
    function line(points){
      ctx.beginPath();
      let next=true;
      for(const p of points){
        if(!p){ next=true; continue; }
        if(next) ctx.moveTo(...p); else ctx.lineTo(...p);
        next=false;
      }
      ctx.stroke();
    }
    function dot(p,r,filled=false){
      ctx.beginPath(); ctx.arc(...p,r,0,Math.PI*2);
      if(filled) ctx.fill(); else ctx.stroke();
    }
    for(const key of channels){
      const series=run.tracks[key], sample=series[idx], primary=key===channel;
      if(key==='eyes' && sample.state==='unknown') continue;
      ctx.strokeStyle=ctx.fillStyle=colors[key];
      ctx.globalAlpha=primary?1:.70;
      if(key==='silver' && run.seeds[3]){
        ctx.setLineDash([6,6]); line(run.seeds[3]); ctx.setLineDash([]);
      }
      if(primary || key==='silver'){
        line(series.slice(0,idx+1).map(s=>s.state==='unknown'?null:s.p));
        if(series[0].p) dot(series[0].p,4);
      }
      if(!sample.p || sample.state==='unknown') continue;
      if(key==='silver' && ['near','hold'].includes(sample.state)) dot(sample.edge,4,true);
      const p=sample.p;
      dot(p,key==='eyes'?19:primary?13:9);
      if(key!=='eyes') dot(p,3,true);
    }
  }

  function syncTracking(idx){
    if(!run || trackTime===idx) return;
    trackTime=idx;
    if(bandNeedle) bandNeedle.style.left=100*(edge(idx)-start)/(end-start)+'%';
    if(!overlay.hidden) plot(idx);
    if(!channel) return;
    const row=run.tracks[channel], s=row[idx], valid=s.state!=='unknown';
    let desc=states[s.state];
    if(s.state==='hold'){
      const held=run.events.find(e=>e.state==='hold'&&e.start<=edge(idx)&&edge(idx)<e.end);
      if(held) desc+=' · '+duration(held.start,edge(idx));
    }
    if(channel==='eyes' && valid) desc+=s.both?' · 双眼':' · 仅画面右眼';
    if(channel==='eyes' && !valid && s.left==='open') desc='只确认左眼睁开';
    readout.heading.textContent=desc;
    readout.match.textContent=qualityNames[channel]+' '+s.q.toFixed(2);
    let metrics='证据不足，当前位置不作判断';
    if(valid){
      const dx=s.p[0]-row[0].p[0], dy=s.p[1]-row[0].p[1];
      const move=(v,a,b)=>v===0?'':(v<0?a:b)+Math.abs(v);
      const offset=[move(dx,'左','右'),move(dy,'上','下')].filter(Boolean).join(' · ');
      metrics='较首帧 '+(offset||'0')+' px';
      if(channel==='silver') metrics+=s.gap==null?'　邻机不可见':'　距上沿 '+s.gap.toFixed(1)+' px';
    }
    readout.measure.textContent=channel==='eyes'?eyeLabel(s):metrics;
    if(channel==='eyes'){
      for(const b of aside.querySelectorAll('.ov-eye-frames button')) b.setAttribute('aria-current',+b.dataset.idx===idx);
    }
  }

  function measureLinks(box,key){
    const row=run.tracks[key];
    const add=(i,label)=>{
      if(i<0||i>=row.length) return;
      const item=button(box,label,()=>jump(edge(i)));
      el(item,'span',edge(i).toFixed(3));
    };
    const at=state=>row.findIndex(s=>s.state===state);
    if(key==='silver'){
      add(at('away'),'离开');
      add(at('near'),'到上沿');
      add(at('hold'),'开始保持');
      const back=row.findIndex((s,i)=>s.state==='origin' && i>at('away'));
      if(back>0) add(back,'回到起始区');
      add(row.length-1,'末帧');

    }else{
      add(0,'起始');
      const moves=row.map(s=>s.state==='unknown'?-1:Math.hypot(s.p[0]-row[0].p[0],s.p[1]-row[0].p[1]));
      add(moves.indexOf(Math.max(...moves)),'偏移最大');
      add(at('unknown'),'未知');
      add(row.length-1,'末帧');
    }
  }

  const eyeNames={open:'睁',shut:'闭',unknown:'未知'};
  const resultsByKind={bilateral:'双眼开合完整',partial:'双眼同闭 · 仅右眼确认前后',single:'仅右眼开合 · 左眼未知'};
  function eyeLabel(row){
    return '画面左 '+(eyeNames[row.left]||'未知')+'　右 '+(eyeNames[row.right]||'未知');
  }
  function eyeProof(){
    const event=data.blink.events[which][0];
    const old=run.events.find(e=>e.key==='eyes');
    const box=el(aside,'div',null,'ov-eye-proof');
    const summary=el(box,'div',null,'ov-eye-result');
    el(summary,'span','首版 '+(old?'候选':'漏报'));
    el(summary,'strong','复核版 '+(event?resultsByKind[event.kind]:'未确认'));
    const row=el(box,'div',null,'ov-eye-frames');
    const ids=data.blink.panels[which];
    const sheet=new Image();
    const panels=ids.map(i=>{
      const sample=run.tracks.eyes[i], t=edge(i);
      const b=button(row,'',()=>jump(t));
      b.setAttribute('aria-label',seconds(t)+' '+eyeLabel(sample));
      b.dataset.idx=i;
      const c=el(b,'canvas');
      c.width=131; c.height=79;
      el(b,'span',t.toFixed(3));
      const label=el(b,'span',null,'ov-eye-states');
      for(const side of ['left','right']){
        const state=sample[side]||'unknown';
        el(label,'i',eyeNames[state]).dataset.state=state;
      }
      return c;
    });
    sheet.onload=()=>panels.forEach((c,i)=>c.getContext('2d').drawImage(sheet,i*131,0,131,79,0,0,131,79));
    sheet.onerror=()=>el(box,'p','本机连拍图不可用，仍可按时间定位。');
    sheet.src=new URL('blink-proof-'+which+'.png',data.src).href;
    el(box,'small','按画面左右分别记录 · 点击一格定位原片');
  }

  function inspect(key){
    channel=key;
    region={orange:0,silver:2,eyes:3}[key];
    page.dataset.region=region;
    boxBtn.hidden=true; area.hidden=true;
    aside.replaceChildren();
    const tabs=el(aside,'div',null,'ov-tabs');
    for(const name of channels) button(tabs,names[name],()=>inspect(name));
    button(tabs,'旧版复核',()=>select(region));
    mark(tabs,channels.indexOf(key));
    const row=run.tracks[key];
    const points=row.filter(s=>s.state!=='unknown').map(s=>s.p);
    const xs=points.map(p=>p[0]), ys=points.map(p=>p[1]);
    const w=Math.max(key==='eyes'?192:224,Math.max(...xs)-Math.min(...xs)+144);
    const h=Math.max(Math.round(w*.62),Math.max(...ys)-Math.min(...ys)+80);
    const x=clamp(Math.round((Math.max(...xs)+Math.min(...xs)-w)/2),0,960-w);
    const y=clamp(Math.round((Math.max(...ys)+Math.min(...ys)-h)/2),0,540-h);
    zoom=[x,y,w,h];
    const compare=el(aside,'div',null,'ov-compare');
    const ref=el(compare,'figure'), cur=el(compare,'figure');
    const base=el(ref,'canvas');
    live=el(cur,'canvas');
    for(const c of [base,live]){ c.width=w*2; c.height=h*2; }
    const image=new Image();
    image.onload=()=>base.getContext('2d').drawImage(image,x,y,w,h,0,0,w*2,h*2);
    image.src=new URL('sofa-first-'+which+'.jpg',data.src).href;
    el(ref,'figcaption','首帧  '+seconds(start));
    nowTag=el(cur,'figcaption');
    const auto=el(aside,'div',null,'ov-audit ov-current');
    el(auto,'small','CPU 逐帧');
    readout={heading:el(auto,'strong'),match:el(auto,'span'),measure:el(aside,'p',null,'ov-xy')};
    if(key==='eyes') eyeProof();
    else measureLinks(el(aside,'div',null,'ov-links'),key);
    if(key!=='eyes'){
      const old=el(aside,'div',null,'ov-original');
      el(old,'small','旧版 Q8 · 人物裁图原话');
      el(old,'p',shot.detail[actor[region]].text);
    }
    const review=el(aside,'div',null,'ov-auto');
    el(review,'small','画面复核 · 对照旧回答');
    el(review,'p',reviews[which][key]);
    renderBands(); drawWaves(); renderEvidence();
    trackTime=-1;
    update(pending??video.currentTime);
  }

  function renderBands(){
    bands.replaceChildren();
    const header=el(bands,'div',null,'ov-line');
    el(header,'strong','动作时间线');
    el(header,'span','首帧手选参照 · 逐帧计算 · 斜纹为未知');
    const recap=run.events.find(e=>e.state==='hold');
    el(header,'span',recap?'保持 '+duration(recap.start,recap.end)+' · '+recap.frames+' 帧':
      run.seeds[3]?'未检出上沿保持':'邻机上沿不可评');
    const list=el(bands,'div',null,'ov-bands-list');
    const labels=el(list,'div',null,'ov-names');
    const bars=el(list,'div',null,'ov-bars');
    for(const key of channels){
      const row=run.tracks[key];
      const label=button(labels,names[key],()=>inspect(key));
      label.dataset.row={silver:2,orange:0,eyes:3}[key];
      label.setAttribute('aria-pressed',channel===key);
      const strip=el(bars,'div',null,'ov-band');
      strip.dataset.row=label.dataset.row;
      for(let a=0,b;a<row.length;a=b){
        const {state}=row[a];
        b=a+1;
        while(b<row.length && row[b].state===state) b++;
        const t=edge(a),width=100*(edge(b)-t)/(end-start);
        const item=button(strip,width>17?states[state]:'',()=>goTrack(key,t));
        item.dataset.state=state;
        item.style.width=width+'%';
        item.title=names[key]+' · '+states[state]+' '+t.toFixed(3)+' – '+seconds(edge(b));
        item.setAttribute('aria-label',item.title);
      }
    }
    bandNeedle=el(bars,'i');
    const footer=el(bands,'div',null,'ov-band-foot');
    const blink=data.blink.events[which][0];
    const shut=run.tracks.eyes.findIndex(e=>e.state==='shut');
    if(shut>=0){
      const at=edge(shut);
      button(footer,(blink?(blink.kind==='single'?'单眼证据':'眨眼复核'):'仅检出闭眼')+'　'+seconds(at)+'  ↗',()=>goTrack('eyes',at));
    }
    el(footer,'span',shot.pts.length+' 帧　解码 '+run.decodeMs+' ms　跟踪 '+run.computeMs+' ms');
    button(footer,'判定方法与漏报 ↓',()=>{
      methods.open=true; methods.scrollIntoView({block:'start',behavior:'instant'});
    });
  }

  let shot,note,start,end,region,mode,win,live,guide,nowTag,first,last;
  let dragging=false, pending=null, samples=[], pointer=0;
  function indexAt(t){
    let lo=0,hi=data.frames.length;
    while(lo<hi){
      const mid=(lo+hi)>>1;
      if(data.frames[mid]<=t*1000+.01) lo=mid+1;
      else hi=mid;
    }
    return clamp(lo-1,0,data.frames.length-1);
  }
  function seek(t){
    t=clamp(t,start,end-.002);
    pending=t;
    if(video.readyState>=1) video.currentTime=t;
    update(t);
  }
  function jump(t){
    video.pause();
    seek(t+.002);
  }
  function step(dir){
    video.pause();
    const n=indexAt(pending??video.currentTime);
    jump(data.frames[clamp(n+dir,first,last)]/1000);
  }
  function toggle(){
    if(!video.paused) return video.pause();
    if(video.currentTime>=end-.01 || video.currentTime<start) seek(start+.002);
    video.play().catch(err=>{ if(err.name!=='AbortError') missing(); });
  }
  function missing(){
    message.hidden=false;
    message.textContent='本机画面不可用。请检查受管目录中的 observe.mp4。下方仍可查看模型原文。';
  }
  function update(t){
    const p=clamp((t-start)/(end-start),0,1);
    const pos=clamp(indexAt(t),first,last);
    clock.textContent=seconds(data.frames[pos]/1000);
    rail.value=t;
    rail.style.setProperty('--filled',100*p+'%');
    prev.disabled=pos===first; next.disabled=pos===last;
    if(shot) syncTracking(pos-first);
    if(guide) guide.style.left=100*p+'%';
    if(!shot){
      const n=clamp(Math.floor(t/6),0,35);
      if(n!==win) scan(n);
    }
    if(nowTag) nowTag.textContent='当前  '+seconds(data.frames[pos]/1000);
    let near=0;
    for(let j=1;j<samples.length;j++){
      if(Math.abs(samples[j].time-t)<Math.abs(samples[near].time-t)) near=j;
    }
    if(samples.length && pointer!==near){
      samples[pointer]?.node.removeAttribute('aria-current');
      samples[near].node.setAttribute('aria-current','true');
      pointer=near;
    }
    if(live && video.readyState>=2 && !video.seeking){
      const [x,y,r,b]=shot.regions[region];
      const box=zoom?zoom.map(n=>n*2):[x*3,y*3,(r-x)*3,(b-y)*3];
      box[0]+=240;
      live.getContext('2d').drawImage(video,...box,0,0,live.width,live.height);
    }
  }
  let raf;
  function tick(){
    if(!video.isConnected || video.paused) return;
    if(video.currentTime>=end-.003){
      if(looping()) seek(start+.002);
      else { video.pause(); seek(data.frames[last]/1000+.002); return; }
    }
    update(pending??video.currentTime);
    raf=requestAnimationFrame(tick);
  }
  video.onloadedmetadata=()=>seek(pending??start);
  video.onloadeddata=()=>update(pending??video.currentTime);
  video.onseeked=()=>{pending=null; update(video.currentTime);};
  video.onplay=()=>{play.textContent='暂停'; cancelAnimationFrame(raf); tick();};
  video.onpause=()=>{play.textContent='播放'; cancelAnimationFrame(raf);};
  video.onerror=missing;
  video.onclick=toggle;
  rail.oninput=()=>{video.pause(); seek(Number(rail.value));};
  rail.onkeydown=e=>{
    if(e.key==='ArrowLeft'||e.key==='ArrowRight'){
      e.preventDefault(); step(e.key==='ArrowRight'?1:-1);
    }
  };

  function open(i){
    video.pause();
    mark(menu,i);
    shot=data.shots[i]; note=notes[i]; win=-1;
    which=i; run=data.cpu.results[i];
    channel=zoom=bandNeedle=null;
    trackTime=-1;
    bands.hidden=overlayBtn.hidden=!shot;
    overlay.hidden=!shot||overlayBtn.getAttribute('aria-pressed')!=='true';
    mode=0;
    first=shot?indexAt(shot.pts[0]):0;
    last=shot?indexAt(shot.pts.at(-1)):data.frames.length-1;
    start=data.frames[first]/1000;
    end=shot?shot.end:215.107;
    rail.min=start; rail.max=end-.002;
    summaryBtn.hidden=!shot;
    if(shot){
      const count=k=>checks[i].reduce((total,row)=>total+row[k],0);
      summaryBtn.textContent='全景复核　Q8 '+count(1)+'/6　Q4 '+count(2)+'/6  ↓';
    }
    title.textContent=shot?'沙发上的三个人':'全片逐组看';
    repeat.setAttribute('aria-pressed',!!shot);
    boxBtn.hidden=!shot;
    area.hidden=!shot||boxBtn.getAttribute('aria-pressed')!=='true';
    aside.replaceChildren(); waves.replaceChildren(); evidence.replaceChildren();
    live=guide=nowTag=null;
    waves.hidden=!shot;
    if(shot){
      const blink=data.blink.events[i][0];
      const reviewEyes=i>0 && !!blink;
      inspect(reviewEyes?'eyes':'silver');
      jump(reviewEyes?edge(blink.start):shot.blind[0].times[note.sample]);
    }else{
      jump(0);
    }
  }

  function select(j){
    channel=zoom=null;
    trackTime=-1;
    boxBtn.hidden=false;
    area.hidden=boxBtn.getAttribute('aria-pressed')!=='true';
    renderBands();
    region=j;
    page.dataset.region=j;
    aside.replaceChildren();
    const tabs=el(aside,'div',null,'ov-tabs');
    labels.forEach((s,k)=>button(tabs,s,()=>select(k)));
    button(tabs,'逐帧',()=>inspect(['orange','silver','silver','eyes'][j]));
    mark(tabs,j);
    const [x,y,r,b]=shot.regions[j], w=r-x, h=b-y;
    Object.assign(area.style,{left:x/6.4+'%',top:y/3.6+'%',width:w/6.4+'%',height:h/3.6+'%'});
    const compare=el(aside,'div',null,'ov-compare');
    const ref=el(compare,'figure');
    const base=el(ref,'canvas');
    const cur=el(compare,'figure');
    live=el(cur,'canvas');
    for(const c of [base,live]){ c.width=w*3; c.height=h*3; }
    const image=new Image();
    image.onload=()=>base.getContext('2d').drawImage(image,x,y+30,w,h,0,0,w*3,h*3);
    image.src=shot.blind[0].src;
    el(ref,'figcaption','第 1 格  '+seconds(shot.blind[0].times[0]));
    nowTag=el(cur,'figcaption');
    const [summary,detail,marks]=note.rows[j];
    const verdict=el(aside,'div',null,'ov-audit');
    el(verdict,'small','画面复核');
    el(verdict,'strong',summary);
    el(aside,'p',detail);
    const links=el(aside,'div',null,'ov-links');
    marks.forEach(([t,s])=>{
      const b=button(links,s,()=>jump(t));
      el(b,'span',t.toFixed(3));
    });
    const quote=el(aside,'div',null,'ov-auto');
    el(quote,'small','Qwen3.5 Q8 · 人物裁图原话');
    el(quote,'p',shot.detail[actor[j]].text);
    drawWaves();
    renderEvidence();
    update(pending??video.currentTime);
  }

  function drawWaves(){
    waves.replaceChildren();
    const line=el(waves,'div',null,'ov-line');
    el(line,'strong','四处画面变化');
    el(line,'span','手选固定框 · 相邻帧显著变化的像素占比 · 同一纵轴 0–50%');
    el(line,'span',shot.pts.length+' 帧 · 拖动或点曲线定位');
    const tracks=el(waves,'div',null,'ov-tracks');
    const names=el(tracks,'div',null,'ov-names');
    const graph=el(tracks,'div',null,'ov-graph');
    labels.forEach((s,k)=>{
      const b=button(names,s,()=>select(k));
      b.dataset.row=k;
      b.setAttribute('aria-pressed',k===region);
      const ns='http://www.w3.org/2000/svg';
      const svg=document.createElementNS(ns,'svg');
      const shape=document.createElementNS(ns,'path');
      svg.setAttribute('viewBox','0 0 1000 50');
      svg.setAttribute('preserveAspectRatio','none');
      svg.dataset.row=k;
      const points=shot.changes[k].map((delta,i)=>{
        const at=1000*(shot.pts[i+1]-start)/(end-start);
        return ' L'+at.toFixed(2)+' '+(50-delta);
      });
      shape.setAttribute('d','M0 50'+points.join('')+' L1000 50 Z');
      svg.appendChild(shape); graph.appendChild(svg);
    });
    guide=el(graph,'i');
    function scrub(e){
      const rect=graph.getBoundingClientRect();
      seek(start+(end-start)*clamp((e.clientX-rect.left)/rect.width,0,1));
    }
    graph.onpointerdown=e=>{
      e.preventDefault();
      dragging=true;
      video.pause();
      graph.setPointerCapture(e.pointerId);
      scrub(e);
    };
    graph.onpointermove=e=>{if(dragging) scrub(e);};
    graph.onlostpointercapture=()=>{dragging=false;};
    const axis=el(waves,'div',null,'ov-axis');
    for(let i=0;i<=5;i++) el(axis,'span',(start+(end-start)*i/5).toFixed(2)+' s');
  }

  function strip(packet){
    samples=[]; pointer=-1;
    const grid=el(evidence,'div',null,'ov-strip');
    grid.style.setProperty('--count',packet.times.length);
    grid.dataset.count=packet.times.length;
    const [w,h]=packet.size;
    const sheet=new Image();
    packet.times.forEach((time,k)=>{
      const thumb=button(grid,'',()=>jump(time));
      thumb.setAttribute('aria-label','第 '+(k+1)+' 格，跳到 '+seconds(time));
      const c=el(thumb,'canvas');
      c.width=w; c.height=h;
      const label=el(thumb,'span',null);
      el(label,'b',String(k+1));
      el(label,'span',time.toFixed(3));
      samples.push({time,node:thumb,canvas:c});
    });
    const targets=samples;
    sheet.onload=()=>targets.forEach(({canvas},k)=>{
      canvas.getContext('2d').drawImage(sheet,k%2*w,Math.floor(k/2)*(h+30)+30,w,h,0,0,w,h);
    });
    sheet.onerror=()=>el(grid,'span','本机拼图不可用','ov-lost');
    sheet.src=packet.src;
    const source=el(evidence,'a','打开模型输入拼图 ↗','ov-source');
    source.href=packet.src; source.target='_blank'; source.rel='noopener';
  }
  function answer(parent,r){
    const block=el(parent,'article',null,'ov-reply');
    el(block,'strong',r.model);
    el(block,'p',r.text);
  }
  function renderEvidence(){
    evidence.replaceChildren();
    const line=el(evidence,'div',null,'ov-line');
    el(line,'h3','模型看见的画面');
    const modes=el(line,'div',null,'ov-tabs');
    ['全景盲看','人物裁图','相邻帧'].forEach((s,k)=>button(modes,s,()=>{
      mode=k; renderEvidence(); update(pending??video.currentTime);
    }));
    mark(modes,mode);
    const text=[
      '同样的 8 张图分别交给两版模型。点击任意一格跳到原片，描边标出最近的一格。',
      '同一批 8 个时点，人工框出一位角色。切换上方人物可换图，银发的脸和手共用一张人物裁图。',
      '在选中区域自动挑 3 个变化峰值，每组左图为前一帧，右图为后一帧。即使人物没动，程序也会选满 3 组。'
    ];
    el(evidence,'p',text[mode]);
    const packets=[shot.blind,[shot.detail[actor[region]]],[shot.pairs[region]]][mode];
    strip(packets[0]);
    if(mode===0){
      const review=el(evidence,'div',null,'ov-verdict');
      el(review,'strong','画面复核');
      el(review,'span',note.verdict);
    }
    if(mode===0){
      const rows=checks[data.shots.indexOf(shot)];
      const table=el(evidence,'table',null,'ov-checks');
      const totals=k=>rows.reduce((n,r)=>n+r[k],0);
      const head=el(el(table,'thead'),'tr');
      el(head,'th','这段全景回答说对了几项');
      for(const k of [1,2]) el(head,'th',(k===1?'Q8':'Q4')+' · '+totals(k)+' / '+rows.length);
      const body=el(table,'tbody');
      for(const row of rows){
        const tr=el(body,'tr');
        el(tr,'td',row[0]);
        for(const k of [1,2]) el(tr,'td',row[k]?'说对':'漏报或不符',row[k]?'ov-hit':'');
      }
      el(evidence,'p','Codex 事后看帧复核。只计全景原文明确说对主体、动作和所列时序的项目。三段合计 Q8 说对 9 项，Q4 说对 6 项。共 18 个选定观察点，未扣除额外误报，不能当作全片准确率。');
    }
    const list=el(evidence,'div',null,'ov-replies');
    packets.forEach(r=>answer(list,r));
    if(mode===0) el(evidence,'p','Qwen3-VL 4B 两次均达到输出上限，没有可供对照的正文。');
  }
  function scan(n){
    win=n;
    const packet=data.scan[n];
    if(!aside.children.length){
      const top=el(aside,'div',null,'ov-line');
      const go=k=>jump(clamp(k,0,35)*6);
      button(top,'上一组',()=>go(win-1));
      const sel=el(top,'select');
      sel.setAttribute('aria-label','全片抽样分组');
      data.scan.forEach((_,i)=>{
        el(sel,'option',two(i+1)+'  ·  '+stamp(i*6)+' – '+stamp(Math.min((i+1)*6,215))).value=i;
      });
      sel.onchange=()=>go(Number(sel.value));
      button(top,'下一组',()=>go(win+1));
      el(aside,'div',null,'ov-scan');
      el(aside,'p','约每秒一张，按原片时间自动换组。不同镜头可能落在同一组，这些回答没有逐组复核。');
    }
    const row=aside.firstChild;
    row.querySelector('select').value=n;
    row.firstChild.disabled=n===0;
    row.lastChild.disabled=n===35;
    const text=aside.querySelector('.ov-scan');
    text.replaceChildren();
    answer(text,packet);
    text.scrollTop=0;
    evidence.replaceChildren();
    el(evidence,'h3','第 '+(n+1)+' / 36 组 · 模型输入');
    strip(packet);
  }
  open(0);
  video.src=data.src;
}
