function createH09(root,worlds){
  let timer,disposed=false;
  queueMicrotask(()=>{
    if(disposed)return;
    const H=window.H09,key='workshop.h09.v1',copy=x=>JSON.parse(JSON.stringify(x));
    const colors=['#83eadd','#ffd486','#ed9bd5'],names=['青','金','绯'];
    const label=s=>H.vec(s).map(i=>names[i]).join('');
    const op=a=>['左仪 · 一','左仪 · 二','右仪 · 一','右仪 · 二'][a];
    const chips=s=>'<span class="n9dots" title="'+label(s)+'">'+H.vec(s).map(i=>'<i style="background:'+colors[i]+'"></i>').join('')+'</span>';
    const note=p=>p?op(p.a)+' → '+chips(p.goal):'收卷';
    const $=s=>root.querySelector('.n9 '+s);
    let m,w,fork=null,playing=false,phase='停在原处',save=true;
    root.innerHTML=`<section class="n9">
      <header><div><small>H09　/　连续选择实验</small><h2>观星手记</h2></div>
      <div><select aria-label="选择房间，切换会另开一局">${worlds.map(x=>'<option value="'+x.id+'">房间 '+x.id+' · '+({main:'主组',dev:'开发',holdout:'留出'})[x.split]+'</option>').join('')}</select>
      <select aria-label="初始经历，切换会另开一局"><option>A</option><option>B</option></select>
      <button data-reset>重新开始</button></div></header>
      <div class="n9grid"><div>
      <svg viewBox="0 0 760 368" role="img" aria-label="观星台，两座控制仪共用三盏星灯">
        <defs>
          <linearGradient id="n9sky" x2="0" y2="1"><stop stop-color="#101531"/><stop offset=".76" stop-color="#554878"/><stop offset="1" stop-color="#db9284"/></linearGradient>
          <radialGradient id="n9fog"><stop stop-color="#ffeecc" stop-opacity=".25"/><stop offset="1" stop-color="#eecbff" stop-opacity="0"/></radialGradient>
          <path id="n9spark" d="M0 -16 Q1 -2 11 0 Q1 2 0 16 Q-1 2 -11 0 Q-1 -2 0 -16"/>
        </defs>
        <rect width="760" height="368" fill="url(#n9sky)"/>
        ${Array.from({length:94},(_,i)=>'<circle fill="#fff2de" opacity="'+(.3+i%5*.12)+'" cx="'+((i*173)%760)+'" cy="'+((i*i*97)%235)+'" r="'+(.6+i%3*.27)+'"/>').join('')}
        <ellipse cx="380" cy="117" rx="280" ry="165" fill="url(#n9fog)"/>
        <g stroke="#cfb491" opacity=".6" fill="none">
          <path d="M104 0Q380 371 656 0M216 0Q380 380 544 0M0 30Q380 255 760 30"/>
          <circle cx="380" cy="122" r="100"/><circle cx="380" cy="122" r="94" stroke-dasharray="2 6"/>
        </g>
        <path fill="#343258" d="M0 212L85 142 168 226 200 208 282 263 342 247 400 282 535 200 556 215 662 136 760 207V340H0Z"/>
        <path fill="#222343" d="M0 208L180 276 270 240 430 288 622 239 675 252 760 180V350H0Z"/>
        <path stroke="#d1ab7b" fill="#16172e" d="M0 314H760V368H0M0 324H760"/>
        ${[0,1,2].map(i=>`<g transform="translate(${270+i*110} ${i===1?88:127})"><circle r="34" fill="#232343" stroke="#e7c79b"/><circle r="28" stroke="#947b79" fill="none"/><use href="#n9spark" class="n9lamp" transform="scale(1.5)"/></g>`).join('')}
        ${[0,1].map(i=>`<g transform="translate(${130+500*i} 310)"><path d="M-32 0L-13 -15V-37L-31 -50H31L13 -37V-15L32 0Z" fill="#413251" stroke="#d7a976"/><circle class="n9dial" cy="-74" r="24" fill="#212241" stroke="#b2948d" stroke-width="2"/><path d="M-13 -74H13M0 -88V-60" stroke="#f5cb89"/></g>`).join('')}
        <g class="n9actor"><ellipse cy="309" rx="31" ry="5" fill="#101326"/>
        <g class="n9bird"><path fill="#aba1e9" stroke="#ffda9b" d="M-15 278Q-36 291 -38 308L-5 295M-22 257L-25 224L-8 236Q28 222 22 270Q22 300 -3 296Q-28 292 -22 257Z"/>
        <path d="M-16 253Q-11 228 18 242Q35 264 8 271Q-14 273 -16 253" fill="#292142"/>
        <circle cx="12" cy="253" r="6" fill="#ffe3a3"/><circle cx="14" cy="251" r="2.6" fill="#402e5b"/>
        <path fill="#ffce82" d="M21 256L32 260L21 264Z"/><path class="n9wing" fill="#655494" stroke="#e4c9ae" d="M-9 267Q-27 269 -25 289Q0 285 -9 267Z"/></g></g>
      </svg>
      <footer><button data-go>开始观察</button><button data-one>走完这一步</button><button data-miss>让这次落空</button><button data-break>打断</button></footer>
      <p class="n9hint">三盏灯共用两座仪器。它在找成对的灯色记录，每对只差一盏。切换房间或初始经历会重开。</p></div>
      <aside><small>此刻</small><h3></h3><div class="n9plan"></div>
      <hr><small>已找到的对照</small><div class="n9book"></div>
      <hr><small>同一动作，两种结果下的下一步</small><div class="n9fork"></div></aside></div>
      <details><summary>展开行动记录与实验边界</summary><p>小世界代理演示。初始偏好来自 Dot 的 A 或 B，预测来自 Grok W2，移动与接触检查调用 Kimi H08Core。寻找单灯差异的动机由开发者设定。对照分支不影响本局决策。页面只把实验状态保存在此浏览器。</p><div class="n9log"></div><hr><p>H08 留出房间复用 · 12 间 × 两份经历。保留手记时 23 局找齐，1 局提前停下。只保留当前图案时，24 局都走满 32 步，768 次中 668 次重复了相同的起点、操作和结果。该对照也移除了判断完成所需的信息。追加对照保留全部记忆和收卷条件，只去掉寻找新对照的加分，151 次操作中仅 2 局找齐。906 B 在完整版本中漏掉一步可达的机会。这些结果不能证明自主兴趣。</p></details>
    </section>`;
    const [room,side]=root.querySelectorAll('.n9 select');
    function persist(){
      try{localStorage.setItem(key,JSON.stringify({m,fork}))}catch{save=false}
    }
    function paint(){
      const p=m.pending||H.choose(m),pairs=H.evidence(m.album);
      const dir=p?(p.a<2?-1:1):1;
      $('.n9actor').style.transform='translateX('+(380+(m.body.pos[0]-3)*98)+'px)';
      $('.n9bird').style.transform='scaleX('+dir+') rotate('+(p?0:12)+'deg)';
      $('.n9wing').style.transform=m.pending&&!m.pending.route.length?'rotate(-135deg)':'none';
      H.vec(m.now).forEach((v,i)=>{
        const lamp=root.querySelectorAll('.n9lamp')[i];
        lamp.style.fill=colors[v];lamp.style.filter='drop-shadow(0 0 9px '+colors[v]+')';
      });
      root.querySelectorAll('.n9dial').forEach((d,i)=>d.style.stroke=p&&(p.a>>1)===i?'#ffde96':'#827487');
      $('h3').textContent=p?phase:Object.keys(pairs).length===3?'对照已齐，收卷':'暂时没有值得再试的组合';
      $('.n9plan').innerHTML='眼前　'+chips(m.now)+'　'+label(m.now)+(p?'<br>想试　'+note(p)+'<br>'+(p.gaps.length?'想分辨第 '+p.gaps.map(k=>+k+1).join('、')+' 盏的变化':'尝试新的组合'):'')+(save?'':'<br>当前浏览器无法存档');
      $('.n9book').innerHTML=[0,1,2].map(i=>'<div>第 '+(i+1)+' 盏　'+(pairs[i]?pairs[i].map(chips).join(' ↔ '):'尚未找到')+'</div>').join('');
      $('.n9fork').innerHTML=fork?'正常 '+chips(fork[0])+'　'+note(fork[1])+'<br>落空 '+chips(fork[2])+'　'+note(fork[3]):'第一次接触后显示';
      $('.n9log').textContent=m.log.map((r,i)=>(i+1)+'　'+label(r.before)+'　'+op(r.a)+'　预计 '+label(r.predicted)+'　实际 '+label(r.after)+(r.miss?'（人为落空）':'')+'　目标 '+label(r.goal)).join('\n');
      $('[data-go]').textContent=playing?'暂停':m.log.length||m.pending?'继续观察':'开始观察';
      for(const b of ['go','one','miss'])$('[data-'+b+']').disabled=!p;
      $('[data-break]').disabled=!m.pending;
    }
    function stop(){clearTimeout(timer);playing=false}
    function tick(instantly=false,miss=false){
      if(!root.querySelector('.n9')||root.getClientRects().length===0){stop();paint();return}
      const p=H.start(m);
      if(!p){stop();paint();return}
      const other=copy(m);
      let result;
      do{result=H.advance(m,w,p.epoch,miss)}while(instantly&&result==='move');
      if(result==='contact'){
        H.runOne(other,w,!miss);
        const [normal,failed]=miss?[other,m]:[m,other];
        fork=[normal.now,H.choose(normal),failed.now,H.choose(failed)];
        phase=miss?'刚才落空了':m.now===p.predicted?'结果符合预期':'与预想不同';
        if(!H.choose(m))stop();
      }else if(result==='move')phase=p.route.length?'正在靠近':'准备触碰';
      else{phase='已阻止　'+result;stop()}
      persist();paint();
      if(playing)timer=setTimeout(()=>tick(),result==='contact'?2200:p.route.length?530:950);
    }
    function reset(){
      stop();w=worlds.find(x=>x.id===+room.value);
      m=H.create(w,side.value);fork=null;phase='观察灯色';persist();paint();
    }
    room.onchange=side.onchange=$('[data-reset]').onclick=reset;
    $('[data-go]').onclick=()=>{if(playing){stop();phase='暂停观察';paint()}else{playing=true;tick()}};
    $('[data-one]').onclick=()=>{stop();tick(true)};
    $('[data-miss]').onclick=()=>{stop();tick(true,true)};
    $('[data-break]').onclick=()=>{stop();H.interrupt(m);phase='已打断，保持原位';persist();paint()};
    try{
      ({m,fork}=JSON.parse(localStorage.getItem(key))||{});
      w=worlds.find(x=>x.id===m?.id);
      if(w){room.value=w.id;side.value=m.side;phase='接续上次记录';paint();return}
    }catch{}
    room.value=worlds.find(x=>x.split==='holdout').id;reset();
  });
  return ()=>{disposed=true;clearTimeout(timer)};
}
