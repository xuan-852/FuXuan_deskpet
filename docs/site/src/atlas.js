// Local development opening. Chapter positions are curated. Evidence grows inside them.
function createAtlas(root, version, tree, href){
  const spec=version.atlas, skyHash='#first-star:sky', review='#first-star:review:';
  const frame=el(root,'section',null,'atlas');
  const motion=matchMedia('(prefers-reduced-motion: reduce)');
  const still=(file,cls,fallback)=>{
    const a=el(frame,'img',null,'at-art '+cls);
    a.alt='';a.draggable=false;
    if(fallback)a.addEventListener('error',()=>{a.src=assetBase+fallback},{once:true});
    a.src=assetBase+file;
    return a;
  };
  const pondArt=still('atlas-pond-hd.png','at-pond','atlas-pond.webp');
  const skyArt=still('atlas-sky.webp','at-sky');
  const veil=el(frame,'div',null,'at-veil');
  veil.setAttribute('aria-hidden','true');
  const specks=el(frame,'div',null,'at-specks');
  specks.setAttribute('aria-hidden','true');
  for(let i=0;i<42;i++){
    const a=el(specks,'i');
    a.style.cssText='left:'+((i*47.47)%100)+'%;top:'+((i*11.39)%100)+'%;animation-delay:-'+(i*.72)+'s;animation-duration:'+(7+i%9)+'s';
  }
  function button(p,name,cls,click){
    const b=el(p,'button',name,cls);b.type='button';b.onclick=click;return b;
  }
  function icon(p,paths,cls=''){
    const ns='http://www.w3.org/2000/svg';
    const svg=document.createElementNS(ns,'svg');
    svg.setAttribute('viewBox','0 0 40 40');svg.setAttribute('class',cls);
    svg.setAttribute('aria-hidden','true');svg.setAttribute('fill','none');
    svg.setAttribute('stroke','currentColor');svg.setAttribute('stroke-width','1.2');
    for(const d of paths){
      const path=document.createElementNS(ns,'path');path.setAttribute('d',d);svg.append(path);
    }
    p.append(svg);
    return svg;
  }
  const glint='M20 0 Q21 19 40 20 Q21 21 20 40 Q19 21 0 20 Q19 19 20 0Z';
  function kicker(p,left,right){
    const k=el(p,'div',null,'at-kicker');el(k,'span',left);
    el(k,'i');el(k,'span',right);return k;
  }
  const petals=el(frame,'div',null,'at-petals');
  petals.setAttribute('aria-hidden','true');
  for(let i=0;i<9;i++){
    const petal=el(petals,'i');
    petal.style.cssText='left:'+(18+i*10)+'%;animation-delay:-'+(2.7*i)+'s;animation-duration:'+(13+i%5*2)+'s';
  }
  const pond=el(frame,'div',null,'at-opening');
  const invite=el(pond,'div',null,'at-invite');
  // Small title ornaments, never baked into the illustration or the films.
  const chapter=kicker(invite,'符玄桌宠','新春篇');
  const badges=el(chapter,'span',null,'at-sigils');
  for(const [name,path] of [
    ['量子','M21.3 1 C19 2 22 7 13 11 C-2 17 3 29 17.6 32 V28.5 C5 26 8 16 18.8 12 V14.5 C9 15.4 9 25 18.8 26 V39 C22 37 19 33 27 29 C41 23 37 12 22.4 8.4 V12 C34.5 15 31 25 21.3 28 V26 C31 25 31 15.5 21.3 14.5 Z M18.8 16 V24.5 C11 24 11 16.5 18.8 16 Z M21.3 16 V24.5 C29 24 29 16.5 21.3 16 Z'],
    ['存护','M20 2 L31 7 Q31 11 36 14 Q31 21 33 28 Q25 36 20 38 Q14 35 7 28 Q9 21 4 14 Q9 11 9 7 Z M20 5 Q14 8 9 14 Q9 28 20 35 Q31 28 31 14 Q26 8 20 5 Z M13 12 Q20 5 26 12 L23 15 Q18 9 13 12 M28 13 L24.6 16 Q29 20 26 25 Q21 28 17 22 L13 25 Q16 29 20 32 Q28 26 28 13 M15 20 Q13 14 19 14 L20 15 Q16 16 16 20 Z M22 17 A3.5 3.5 0 1 0 22 24 A3.5 3.5 0 1 0 22 17']
  ]){
    const mark=el(badges,'span');
    mark.setAttribute('role','img');mark.setAttribute('aria-label',name);mark.title=name;
    const svg=icon(mark,[path]);
    svg.setAttribute('fill-rule','evenodd');
  }
  const head=el(invite,'h1',version.title);
  icon(head,[glint],'at-glint');
  const question=href(el(invite,'p'),'能告诉我，你的名字吗？','#album:personal','at-ask-name');
  question.setAttribute('aria-label','能告诉我，你的名字吗？打开个人纪念册，仅在本机填写');
  icon(question,['M9 31L12 23L28 7L34 13L18 29Z','M25 10L31 16M8 34H33']);
  const enter=button(invite,null,'at-enter',()=>motion.matches ? finish() : play());
  icon(enter,['M20 3C17 9 9 16 9 23a11 11 0 0 0 22 0C31 16 23 9 20 3Z','M14 22Q20 22 20 14Q20 22 26 22Q20 22 20 29Q20 22 14 22Z','M7 27Q-3 32 12 35Q20 37 28 35Q43 32 33 27']);
  el(enter,'span','掬水成星');
  icon(enter,['M2 20H37L27 12M37 20L27 28'],'at-arrow');
  enter.setAttribute('aria-label','掬水成星，进入项目星河');
  const foot=el(pond,'div',null,'at-foot');
  const today=href(foot,'','#first-star:plan','at-today');
  el(today,'small','现在的她　 /　'+spec.edition);
  el(today,'span','桌面日用　·　','at-daily-label');
  el(today,'span','查看整合进度  ↗');
  const featured=version.review.program.find(p=>p.clips[0].slug===spec.feature);
  const filmLink=href(foot,'',review+spec.feature,'at-feature');
  const thumb=el(filmLink,'span',null,'at-thumb');
  const image=el(thumb,'img');image.alt='';image.onerror=()=>image.remove();image.src=featured.clips[0].poster;
  icon(thumb,['M14 10L30 20L14 30Z']);
  const caption=el(filmLink,'span');
  el(caption,'small',featured.kind);
  el(caption,'strong',featured.name+'　↗');

  const galaxy=el(frame,'div',null,'at-galaxy');
  const label=el(galaxy,'div',null,'at-title');
  kicker(label,'成长手记','2026 — 2027');
  el(label,'h1','她的星河');
  const map=el(galaxy,'nav',null,'at-map');map.setAttribute('aria-label','主线与研究支线');
  const strands=icon(map,[],'at-strands');
  strands.setAttribute('viewBox','0 0 100 100');strands.setAttribute('preserveAspectRatio','none');
  const all=[...spec.chapters,...spec.streams];
  const records=new Map(all.map(row=>[row.id,[]]));
  for(const item of tree.children || []){
    const star=all.find(row=>row.parents?.includes(item.parent))||all.find(row=>row.id==='now');
    records.get(star.id).push([item.label,item.desc,'#tree','历史设想与演进']);
  }
  for(const line of spec.streams){
    const list=records.get(line.id);
    for(const [name,status,url] of line.notes||[])list.push([name,status,url,'专题']);
    const films=[];
    for(const part of version.review.program){
      if(line.scenes.includes(part.scene)){
        films.push([part.name,part.title,review+part.clips[0].slug,part.kind,part.clips[0].poster]);
      }
    }
    list.unshift(...films);
  }
  // Use the very same integration notes that feed the detailed plan.
  const here=records.get('now');
  here.unshift(...(version.integration?.rows || []).map(([topic,stage,proof,gap])=>
    [topic,proof,'#first-star:plan',stage,null,gap]));
  const points=new Map();
  for(const row of all){
    const a=href(map,'',skyHash+':'+row.id,'at-node at-'+row.id);
    a.setAttribute('aria-label',row.name);
    const gem=el(a,'i');icon(gem,[glint]);
    const name=el(a,'span',row.name);
    if(spec.streams.includes(row))el(name,'small',String(records.get(row.id).length).padStart(2,'0'));
    points.set(row.id,a);
  }
  function link(start,end,bend,type,items){
    const [x,y]=start, [u,v]=end;
    const path=document.createElementNS(strands.namespaceURI,'path');
    path.setAttribute('d','M'+x+' '+y+' Q'+((u+x)/2)+' '+((y+v)/2+bend)+' '+u+' '+v);
    path.setAttribute('class',type);
    path.setAttribute('vector-effect','non-scaling-stroke');strands.append(path);
    if(type==='world'||type==='self'){
      const trail=path.cloneNode();
      trail.setAttribute('class','at-trail '+type);
      strands.append(trail);
    }
    // A bounded number of beads represents a cluster. All records remain in the drawer.
    const n=Math.min(items,6);
    for(let i=1;i<=n;i++){
      const {x:cx,y:cy}=path.getPointAtLength(path.getTotalLength()*i/(n+1));
      const dot=el(map,'b',null,'at-bead '+type);dot.setAttribute('aria-hidden','true');
      dot.style.left=cx+'%';dot.style.top=cy+'%';
    }
  }
  const portrait=matchMedia('(max-aspect-ratio: 1/1)');
  function layOut(){
    strands.replaceChildren();map.querySelectorAll('.at-bead').forEach(b=>b.remove());
    const narrow={origin:[12,57],live:[26,40],body:[48,29],now:[55.86,46.55],spring:[83,23],self:[65,66],world:[86,50]};
    const coords=row=>portrait.matches && narrow[row.id] || row.point;
    for(const row of all){
      const [x,y]=coords(row),a=points.get(row.id);
      a.style.left=x+'%';a.style.top=y+'%';
    }
    const now=coords(all.find(s=>s.id==='now'));
    spec.chapters.slice(1).forEach((row,i)=>{
      link(coords(spec.chapters[i]),coords(row),i%2?4:-5,row.id==='spring'?'future':'past',records.get(row.id).length);
    });
    spec.streams.forEach((row,i)=>link(now,coords(row),i?-9:5,row.id,records.get(row.id).length));
  }
  portrait.addEventListener('change',layOut);
  layOut();
  const text=el(galaxy,'section',null,'at-text');text.setAttribute('aria-live','polite');
  const controls=el(galaxy,'div',null,'at-links');
  const browse=button(controls,'','at-browse',()=>openRecords());
  button(controls,'落星归水','at-back',()=>motion.matches ? location.hash='#home' : play(true));
  const replay=button(controls,'重看转场','at-replay',()=>play());
  icon(replay,['M10 12a13 13 0 1 1-2 14M10 3v10h10']);
  const drawer=el(frame,'dialog',null,'at-drawer');drawer.setAttribute('aria-labelledby','at-name');
  drawer.onclick=e=>{if(e.target===drawer)drawer.close()};
  let active;
  function openRecords(){
    const rows=records.get(active.id);
    if(!rows.length)return;
    drawer.replaceChildren();
    const inner=el(drawer,'div',null,'at-paper');
    const top=el(inner,'header');
    el(top,'h2',active.name+' · 手记').id='at-name';
    const close=button(top,'×','',()=>drawer.close());close.setAttribute('aria-label','合上手记');
    for(const [title,note,url,kind,poster,gap] of rows){
      const a=href(inner,'',url);
      if(poster){
        const thumb=el(a,'img');
        thumb.loading='lazy';thumb.alt='';thumb.onerror=()=>thumb.remove();thumb.src=poster;
      }
      el(a,'small',kind);
      el(a,'strong',title+'　↗');el(a,'p',note);
      if(gap)el(a,'p',gap,'at-gap');
      a.onclick=()=>drawer.close();
    }
    drawer.showModal();inner.scrollTop=0;
  }
  function highlight(id){
    active=all.find(r=>r.id===id)||all.find(r=>r.id==='now');
    for(const [name,a] of points){
      if(name===active.id)a.setAttribute('aria-current','step');else a.removeAttribute('aria-current');
    }
    text.replaceChildren();
    kicker(text,active.date||'研究支线',active.name);
    el(text,'h2',active.title);el(text,'p',active.summary);
    href(text,active.link[0]+'　↗',active.link[1]);
    const count=records.get(active.id).length;
    browse.textContent='展开手记　'+count+' 篇';browse.hidden=!count;
    if(active.id==='spring'){
      const ready=version.scenes.filter(s=>s.proof.length===3).length;
      href(text,'六幕验收　'+ready+' / '+version.scenes.length,'#first-star:story');
    }
  }

  const scene=el(frame,'div',null,'at-screen');
  const player=el(scene,'video',null,'at-player');
  player.muted=true;player.playsInline=true;player.preload='none';
  player.setAttribute('aria-label','掬水成星，静音序片');
  const strip=el(scene,'div',null,'at-strip');
  strip.setAttribute('role','group');
  strip.setAttribute('aria-label','转场播放控制');
  const pondLight=createPond47({frame,art:pondArt,scene,strip,enter,motion,fx:$('fx-btn')});
  let hideControls;
  function reveal(){
    strip.classList.add('at-visible');
    clearTimeout(hideControls);
    hideControls=setTimeout(()=>strip.classList.remove('at-visible'),1600);
  }
  scene.onpointermove=reveal;
  scene.onpointerdown=reveal;
  const hold=button(strip,'暂停','',()=>{
    if(player.paused)player.play().catch(unavailable);else player.pause();
  });
  const scrub=el(strip,'input',null,'at-scrub');
  scrub.type='range';
  scrub.min=0;
  scrub.step=.02;
  scrub.setAttribute('aria-label','转场进度');
  const phase=el(strip,'span',null,'at-phase');
  phase.setAttribute('aria-hidden','true');
  let dragging=false, continueAfterSeek=false;
  scrub.onpointerdown=e=>{
    if(!e.isPrimary || e.button!==0 || !playing)return;
    dragging=true;
    continueAfterSeek=!player.paused;
    scrub.setPointerCapture(e.pointerId);
    player.pause();
  };
  scrub.oninput=()=>{
    if(!playing || !Number.isFinite(player.duration))return;
    const time=Math.min(Math.max(0,player.duration-.025),scrub.valueAsNumber);
    player.currentTime=time;
    followShot(returning,time);
    reveal();
  };
  scrub.onlostpointercapture=()=>{
    dragging=false;
    if(playing && continueAfterSeek && !document.hidden)player.play().catch(unavailable);
    continueAfterSeek=false;
  };
  player.onplay=()=>{hold.textContent='暂停';strip.classList.remove('at-visible')};
  player.onpause=()=>{hold.textContent='继续';reveal()};
  button(strip,'跳过  →','',()=>finish());
  let playing=false, timeout, prev, last, opened=false, returning=false, take=0, frameTicket;
  function stop(){
    if(!playing)return;
    playing=false;
    dragging=continueAfterSeek=false;
    if(frameTicket!=null)player.cancelVideoFrameCallback?.(frameTicket);
    frameTicket=null;
    pondLight.show(false);
    take++;
    clearTimeout(timeout);clearTimeout(hideControls);
    player.onplaying=player.onerror=player.onended=player.ontimeupdate=null;
    player.pause();
    document.body.classList.remove('at-playing');
    scene.hidden=true;
    scene.classList.remove('at-ready');
    frame.classList.remove('at-begin');
    topbar.inert=pond.inert=galaxy.inert=false;
  }
  function finish(){
    const back=playing && returning;
    const goal=back?'#home':skyHash;
    if(location.hash===goal){
      stop();
      if(!back)highlight('now');
    }else location.hash=goal;
    requestAnimationFrame(()=>{
      const target=back?enter:points.get('now');
      if(!playing && opened)target.focus({preventScroll:true});
    });
  }
  function unavailable(){
    if(!playing)return;
    const place=returning?'池畔':'星河';
    finish();showToast('转场暂不可用，已直接进入'+place);
  }
  // For narrow and ultrawide windows, follow the droplet in the shot.
  // Sample the media clock so pauses, seeks and tab switches stay in sync.
  function followShot(back,t){
    const narrow=portrait.matches || innerWidth<=770;
    const wide=innerWidth/innerHeight>=2;
    const start=narrow?67:50, top=wide?22:50;
    const pool=narrow?38:50, close=narrow?42:50;
    // On a phone the profile and the bead cannot fit side by side at
    // full height. Ease out to the same framing as the portrait star map.
    if(portrait.matches){
      const u=Math.max(0,Math.min(1,back?(1.64-t)/1.32:(t-2.43)/.77));
      const amount=u*u*(3-2*u);
      const profile=back?0:Math.min(1,Math.max(0,(t-2.44)/.76),Math.max(0,(5.34-t)/.76));
      player.style.height=(100-30*amount-9*profile*profile*(3-2*profile))+'%';
      player.style.maskImage=amount?'linear-gradient(black '+(100-23*amount)+'%,transparent)':'';
    }else{
      player.style.height='';
      player.style.maskImage='';
    }
    const keyframes=back ? [
      [0,55.86,46.55],[.42,55.86,46.55],[1.31,close,50],
      [2.01,pool,wide?87:50],[2.4,pool,wide?87:50],[3.97,start,top]
    ] : [
      [0,start,top],[.24,start,top],[.96,close,wide?74:50],
      [2.77,close,wide?68:50],[3.28,narrow?48:50,wide?22:50],
      [4.13,narrow?43:50,wide?22:50],[5.12,narrow?47:50,46.55],[6.69,55.86,46.55]
    ];
    let i=1;
    while(i<keyframes.length-1 && t>keyframes[i][0])i++;
    const [a,x0,y0]=keyframes[i-1],[b,x1,y1]=keyframes[i];
    const k=Math.min(1,Math.max(0,(t-a)/(b-a)));
    const v=k*k*(3-2*k);
    const x=x0+(x1-x0)*v,y=y0+(y1-y0)*v;
    player.style.objectPosition=x+'% '+y+'%';
    pondLight.film(back,t,x/100,y/100,(parseFloat(player.style.height)||100)/100);
    if(!dragging)scrub.value=t;
    const moment=back ? (t<.6?'星落':t<2.19?'归水':'余波') : (t<1.3?'触水':t<3.2?'掬起':t<5.1?'凝星':'入河');
    if(phase.textContent!==moment)phase.textContent=moment;
    scrub.setAttribute('aria-valuetext',moment+'，第 '+t.toFixed(1)+' 秒');
  }
  function play(back=false){
    stopCrossing();
    if(playing)return;
    const ticket=++take;
    playing=true;
    returning=back;
    scrub.max=back ? 4 : 7;
    scrub.disabled=true;
    player.poster=back?skyArt.src:pondArt.src;
    player.setAttribute('aria-label',back?'落星归水，返回池畔':'掬水成星，进入星河');
    followShot(back,0);
    if(player.requestVideoFrameCallback){
      const step=(_,meta)=>{
        if(ticket!==take)return;
        followShot(back,meta.mediaTime);
        frameTicket=player.requestVideoFrameCallback(step);
      };
      frameTicket=player.requestVideoFrameCallback(step);
    }else player.ontimeupdate=()=>followShot(back,player.currentTime);
    scene.hidden=false;
    frame.classList.add('at-begin');
    document.body.classList.add('at-playing');
    topbar.inert=pond.inert=galaxy.inert=true;
    const uri=back?spec.returnFilm:spec.film;
    if(player.src!==uri || player.error)player.src=uri;
    player.currentTime=0;
    timeout=setTimeout(unavailable,8500);
    player.onplaying=()=>{
      if(ticket!==take)return;
      clearTimeout(timeout);
      scrub.disabled=false;
      scene.classList.add('at-ready');
    };
    player.onerror=unavailable;
    player.onended=()=>{if(ticket===take)finish()};
    player.play().catch(err=>{
      if(ticket===take && err.name!=='AbortError')unavailable();
    });
  }
  document.addEventListener('keydown',e=>{
    if(!playing||e.altKey||e.ctrlKey||e.metaKey)return;
    if(e.key==='Escape'){e.preventDefault();finish()}
    else if(e.code==='Space'&&(!strip.contains(e.target)||e.target===scrub)){
      e.preventDefault();
      if(!e.repeat)hold.click();
    }
  });
  document.addEventListener('visibilitychange',()=>{if(playing&&document.hidden)player.pause()});
  window.addEventListener('resize',()=>{if(playing)followShot(returning,player.currentTime)});
  motion.addEventListener('change',()=>{if(playing && motion.matches)finish()});
  scene.hidden=true;
  // Reserve long playback for the invitation. Other routes stay interruptible.
  const body=document.body;
  const rootStyle=document.documentElement;
  let passage, crossing, routeNumber=0;
  function stopCrossing(){
    if(!crossing)return;
    for(const effect of crossing.effects)effect.cancel();
    crossing.outgoing.classList.remove('at-outgoing');
    crossing.outgoing.inert=false;
    crossing.layer.remove();
    crossing=null;
  }
  function skim(fromSky,start){
    if(motion.matches || !frame.animate || !pondArt.naturalWidth)return;
    const w=frame.clientWidth,h=frame.clientHeight;
    const scale=Math.max(w/pondArt.naturalWidth,h/pondArt.naturalHeight);
    const artWidth=pondArt.naturalWidth*scale,artHeight=pondArt.naturalHeight*scale;
    const pos=getComputedStyle(pondArt).objectPosition.split(' ').map(parseFloat);
    // Fingertip in the original painting, before the responsive cover crop.
    const x=artWidth*.376+(w-artWidth)*pos[0]/100;
    const y=artHeight*.919+(h-artHeight)*pos[1]/100;
    const tipOnScreen=x>8 && x<w-8 && y>0 && y<h-4;
    const pool=tipOnScreen ? [x,y] : [w*.35,h*.94];
    const star=start || starCenter();
    const outgoing=fromSky ? galaxy : pond;
    const layer=el(frame,'div',null,'at-crossing');
    layer.setAttribute('aria-hidden','true');
    const effects=[];
    crossing={effects,outgoing,layer};
    const run=(node,keys,ms,delay=0,easing='linear')=>{
      const effect=node.animate(keys,{duration:ms,delay,easing,fill:'both'});
      effects.push(effect);
      return effect;
    };
    const time=fromSky ? 1190 : 720;
    const smooth='cubic-bezier(.36,0,.18,1)';
    outgoing.classList.add('at-outgoing');
    outgoing.inert=true;
    if(!fromSky)run(skyArt,[{opacity:0},{opacity:1}],time*.95,time*.09,smooth);
    run(outgoing,[{opacity:1},{opacity:0}],time*.32);
    run(fromSky?skyArt:pondArt,[
      {visibility:'visible',opacity:1,transform:'scale(1)'},
      {visibility:'visible',opacity:0,transform:'scale(1.07)'}
    ],time*.95,time*.09,smooth);
    run(fromSky?pond:galaxy,[{opacity:0},{opacity:1}],540,time*.73,smooth);
    const a=fromSky?star:pool,b=fromSky?pool:star;
    const bend=Math.min(w*.105,150)*(star[0]<w*.5?1:-1);
    const flight=[];
    for(let i=0;i<=32;i++){
      const u=i/32, k=1-u;
      const px=a[0]*(1-u*u*(3-2*u))+b[0]*u*u*(3-2*u)+3*k*u*bend;
      const py=a[1]*k+b[1]*u-3*k*u*Math.min(h*.16,132);
      flight.push({transform:'translate3d('+px+'px,'+py+'px,0)'});
    }
    const arc='cubic-bezier(.43,.05,.69,.98)';
    const spark=el(layer,'div',null,'at-pearl');
    icon(spark,[glint]);
    run(spark,flight,time,0,arc);
    run(spark,[{opacity:0},{opacity:1,offset:.09},{opacity:1,offset:.92},{opacity:0}],time+75);
    run(spark.firstChild,[{transform:'scale(.65)'},{transform:'rotate(38deg) scale(1.3)',offset:.32},
      {transform:'rotate(90deg) scale(.48)'}],time);
    if(!body.classList.contains('fx-off')){
      for(let i=1;i<=14;i++){
        const dot=el(layer,'i',null,'at-mote');
        run(dot,flight,time,i*11,arc);
        run(dot,[{opacity:0},{opacity:(15-i)/18,offset:.53},{opacity:0}],time,i*11);
      }
    }
    const hit=fromSky?time-70:0;
    const water=el(layer,'div',null,'at-contact');
    water.style.left=pool[0]+'px';
    water.style.top=pool[1]+'px';
    if(tipOnScreen)for(let i=0;i<3;i++){
      run(el(water,'i'),[{opacity:0,transform:'scale(.04)'},{opacity:.88,offset:.13},
        {opacity:0,transform:'scale(1)'}],fromSky?1030:440,hit+i*95,'ease-out');
    }
    const finish=run(layer,[{opacity:1},{opacity:1}],fromSky?time+1160:time+560);
    finish.onfinish=()=>{if(crossing?.layer===layer)stopCrossing()};
  }
  // The three covers are part of their existing sections. Direct evidence,
  // book and task links skip the cover and keep their ordinary hash routes.
  const main=document.querySelector('.site-main');
  const leaf=document.createElement('section');
  leaf.className='at-leaf';
  main.before(leaf);
  const latestReview=['精选片段',review+(version.review.spotlight?.[0] || spec.feature)];
  const covers=new Map([
    ['first-star:review',['reels','实录','掌中旧影','那天，池畔来了一只光蝶。','全部实录',.519,.369,
      latestReview,['整合进度','#first-star:plan']]],
    ['workshop',['forge','工坊','星轨初成','拨动星盘，看她的世界如何运转。','查看任务',.520,.284,
      ['联调与实证','#workshop:evidence'],['协作指南','#workshop:guide']]],
    ['library',['archive','资料','灯下书阁','有些故事，翻到这一页才想起来。','翻开格物志',.555,.379,
      ['研发纪要','#journal'],['演进星图','#tree']]]
  ]);
  const artCache=new Map();
  function artwork(title){
    if(!artCache.has(title)){
      const art=new Image();
      art.alt='';art.draggable=false;
      art.className='at-paint';
      art.src=assetBase+'atlas-'+title+'.png';
      artCache.set(title,art);
    }
    return artCache.get(title);
  }
  // Draw in the painting's coordinate system. A moving highlight follows
  // details already present in the painting, even when the sides are cropped.
  const traces={
    reels:['沿着掌中的微光','M778 355 C666 344 637 296 739 280 C923 245 1158 334 1040 367 C970 385 825 404 764 369 C730 342 947 344 934 256 C928 208 812 188 886 159 C931 141 841 120 784 133'],
    forge:['轻拨星盘','M975 357 C795 415 574 363 649 236 C731 93 1010 61 1034 184 C1058 313 759 425 725 285 C696 167 946 133 957 238 C970 319 834 343 805 286 C777 233 862 207 870 266'],
    archive:['让书页间的星光飞起','M990 507 C995 441 906 471 893 423 C874 379 932 382 929 348 C916 272 770 359 765 305 C758 237 885 261 896 179']
  };
  function trace(world,id,x,y){
    const [label,d]=traces[id];
    const ns=strands.namespaceURI;
    const svg=document.createElementNS(ns,'svg');
    svg.setAttribute('viewBox','0 0 1672 941');
    svg.setAttribute('class','at-orbit');
    svg.setAttribute('aria-hidden','true');
    world.append(svg);
    const path=document.createElementNS(ns,'path');
    path.setAttribute('d',d);path.setAttribute('pathLength','1');svg.append(path);
    const spark=button(world,'','at-kindling',animate);
    spark.setAttribute('aria-label',label);
    spark.style.left=(x*100)+'%';spark.style.top=(y*100)+'%';
    const flight=[];
    const length=path.getTotalLength();
    for(let i=0;i<=90;i++){
      const point=path.getPointAtLength(length*i/90);
      flight.push({transform:'translate('+point.x+'px,'+point.y+'px)'});
    }
    const dots=[];
    for(let i=0;i<12;i++){
      const node=document.createElementNS(ns,'circle');
      node.setAttribute('r',i===0?4:.5+1.5*(1-i/12));
      svg.append(node);
      dots.push(node);
    }
    function animate(event){
      if(motion.matches || !svg.animate || body.classList.contains('fx-off'))return;
      const delay=event?0:290;
      const duration=id==='forge'?2380:1880;
      const timing={duration,delay,easing:'cubic-bezier(.39,.09,.28,1)',fill:'both'};
      for(const a of svg.getAnimations({subtree:true}))a.cancel();
      path.animate([{strokeDashoffset:'.17',opacity:0},{opacity:.9,offset:.3},
        {strokeDashoffset:'-1',opacity:0}],timing);
      dots.forEach((dot,i)=>{
        const track={...timing,delay:delay+i*18};
        dot.animate(flight,track);
        dot.animate([{opacity:0},{opacity:1,offset:.09},{opacity:.91,offset:.83},{opacity:0}],track);
      });
    }
    animate();
  }
  function readPage(){
    main.tabIndex=-1;
    main.focus({preventScroll:true});
    main.scrollIntoView({block:'start',behavior:motion.matches?'instant':'smooth'});
  }
  let leafObserver;
  function cover(raw){
    const v=covers.get(raw);
    leafObserver?.disconnect();
    leaf.hidden=!v;
    body.classList.toggle('at-bound',!!v);
    leaf.replaceChildren();
    leaf.classList.remove('at-rest');
    if(!v)return;
    const [id,name,title,verse,action,x,y,...links]=v;
    leaf.dataset.art=id;
    leaf.setAttribute('aria-label',name);
    const world=el(leaf,'div',null,'at-world-art');
    world.append(artwork(id));
    const point=el(world,'div',null,'at-lantern');
    point.setAttribute('aria-hidden','true');
    point.style.left=(100*x)+'%';point.style.top=(100*y)+'%';
    for(let i=0;i<18;i++){
      const dust=el(point,'i');
      const a=i*2.4;
      dust.style.cssText='--x:'+Math.cos(a)*(3+i*.61)+'vmin;--y:'+Math.sin(a)*(4+i*.32)+'vmin;--d:'+(-.42*i)+'s';
    }
    trace(world,id,x,y);
    const paper=el(leaf,'div',null,'at-leaf-copy');
    kicker(paper,'第一颗星',name);
    el(paper,'h1',title);
    el(paper,'p',verse);
    const jump=el(paper,'nav',null,'at-jump');
    jump.setAttribute('aria-label',name+'快捷入口');
    const down=button(jump,action,'at-read',readPage);
    icon(down,['M20 3V36L11 26M20 36L29 26']);
    for(const [label,url] of links)icon(href(jump,label,url),['M8 32L32 8M10 8H32V30']);
    if(window.IntersectionObserver){
      leafObserver=new IntersectionObserver(entries=>{
        if(leaf.hidden || !world.isConnected)return;
        leaf.classList.toggle('at-rest',!entries[0].isIntersecting);
      });
      leafObserver.observe(leaf);
    }
  }
  const topbar=document.querySelector('.topbar');
  // One shortcut menu in the existing header. All destinations keep their
  // native URL so history, modifier-clicks and offline links still work.
  const directory=el(topbar.querySelector('.topbar-in'),'details',null,'at-directory');
  const toggle=el(directory,'summary','直达');
  toggle.setAttribute('aria-label','站内直达');
  icon(toggle,['M7 8H33M7 20H33M7 32H33']);
  const index=el(directory,'nav',null,'at-index');
  index.setAttribute('aria-label','站内直达');
  const indexHead=el(index,'div',null,'at-index-head');
  icon(href(indexHead,'池畔首页','#home'),['M33 20H7L18 9M7 20L18 31']);
  icon(button(indexHead,'本页正文','at-current',readPage),['M20 33V7L9 18M20 7L31 18']);
  const chapters=el(index,'div',null,'at-chapters');
  for(const [name,links] of [
    ['实录',[latestReview,['身体表现','#first-star:body'],['动作对照','#first-star:observe'],['整合进度','#first-star:plan']]],
    ['工坊',[['四层总设计','#workshop:design'],['四条路线','#workshop:routes'],['联调与实证','#workshop:evidence'],['协作指南','#workshop:guide']]],
    ['纪念册',[['研发纪念册','#album:development'],['个人纪念册','#album:personal']]],
    ['资料',[['格物志','#books'],['研发纪要','#journal'],['演进星图','#tree'],['桌面试玩','#play'],['远景','#future']]]
  ]){
    const group=el(chapters,'div');
    el(group,'strong',name);
    for(const [label,url] of links)href(group,label,url);
  }
  directory.addEventListener('toggle',()=>{
    if(!directory.open)return;
    for(const a of chapters.querySelectorAll('a')){
      if(a.hash===location.hash)a.setAttribute('aria-current','page');
      else a.removeAttribute('aria-current');
    }
  });
  document.addEventListener('click',event=>{
    if(directory.open && (!directory.contains(event.target) || index.contains(event.target)))directory.open=false;
  });
  directory.addEventListener('focusout',event=>{
    if(event.relatedTarget && !directory.contains(event.relatedTarget))directory.open=false;
  });
  directory.addEventListener('keydown',event=>{
    if(event.key==='Escape' && directory.open){
      event.stopPropagation();
      directory.open=false;
      toggle.focus();
    }
  });
  function floatHeader(){
    body.classList.toggle('at-front',!leaf.hidden && scrollY<24);
  }
  window.addEventListener('scroll',floatHeader,{passive:true});
  topbar.addEventListener('pointerover',event=>{
    const link=event.target.closest('a');
    const info=link && covers.get(link.hash.slice(1));
    if(info)artwork(info[0]);
  });
  // A direct click in the star chart gets the return film. History and
  // modifier-clicks retain their ordinary browser behavior.
  topbar.addEventListener('click',event=>{
    if(event.defaultPrevented || event.button || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey)return;
    const link=event.target.closest('a');
    if(!link)return;
    if(opened && last==='sky' && link.hash==='#home' && !motion.matches){
      event.preventDefault();
      play(true);
    }else if(!opened && link.hash===location.hash){
      event.preventDefault();
      if(index.contains(link))readPage();
      else window.scrollTo({top:0,behavior:motion.matches?'instant':'smooth'});
    }else if(index.contains(link) && section(link.hash.slice(1))===currentSection){
      // Ordinary tab changes may preserve reading position. A deliberate
      // shortcut to another article always starts at its heading.
      window.scrollTo({top:0,behavior:'instant'});
    }
  });
  function starCenter(){
    const bounds=frame.getBoundingClientRect();
    const star=points.get(active?.id || 'now').getBoundingClientRect();
    return [star.left+star.width/2-bounds.left,star.top+star.height/2-bounds.top];
  }
  // A short dissolve only between sections. Same-section navigation, seeking
  // and browser history continue to use the single existing synchronous router.
  function section(raw){
    if(/^first-star:sky(:|$)/.test(raw))return 'sky';
    if(raw==='home'||raw==='first-star')return 'pond';
    if(raw.startsWith('first-star:'))return 'films';
    if(/^workshop(:|$)/.test(raw))return 'workshop';
    if(/^album(:|$)/.test(raw))return 'album';
    return 'library';
  }
  let currentSection;
  function navigate(render){
    const n=++routeNumber;
    const next=section((location.hash||'#home').slice(1));
    const interrupted=!!passage;
    passage?.skipTransition();
    passage=null;
    rootStyle.removeAttribute('data-at-passage');
    rootStyle.style.removeProperty('--at-focus');
    stopCrossing();
    if(interrupted || !currentSection || next===currentSection || playing ||
       (opened && (next==='sky'||next==='pond')) || motion.matches ||
       document.hidden || !document.startViewTransition){
      render();
      return;
    }
    const info=covers.get((location.hash||'').slice(1));
    if(info)artwork(info[0]);
    const focal=info?[info[5],info[6]]:next==='pond'?[.375,.9]:[.5586,.4655];
    rootStyle.style.setProperty('--at-focus',focal.map(u=>u*100+'%').join(' '));
    rootStyle.setAttribute('data-at-passage',next);
    const turn=document.startViewTransition(async()=>{
      if(info)await Promise.race([artwork(info[0]).decode().catch(()=>{}),new Promise(done=>setTimeout(done,450))]);
      if(n===routeNumber)render();
    });
    passage=turn;
    turn.finished.finally(()=>{
      if(passage!==turn)return;
      passage=null;
      rootStyle.style.removeProperty('--at-focus');
      rootStyle.removeAttribute('data-at-passage');
    });
  }
  window.addEventListener('resize',stopCrossing);
  motion.addEventListener('change',stopCrossing);
  document.addEventListener('keydown',e=>{
    if(e.key==='Escape'){stopCrossing();passage?.skipTransition()}
  });
  function select(key,raw){
    stopCrossing();
    directory.open=false;
    const wasPlaying=playing;
    const origin=last==='sky' && !wasPlaying ? starCenter() : null;
    currentSection=section(raw);
    prev=opened;
    const inSky=/^first-star:sky(:|$)/.test(raw);
    opened=key==='home' && (inSky || ['home','first-star'].includes(raw));
    stop();
    if(drawer.open)drawer.close();
    frame.hidden=!opened;
    document.body.classList.toggle('at-open',opened);
    body.classList.toggle('at-inner',!opened);
    body.dataset.atSection=currentSection;
    cover(raw);
    floatHeader();
    FxParticles.setCovered(opened);
    pondLight.show(opened && !inSky);
    if(!opened){last=null;return false}
    const mode=inSky?'sky':'pond';
    if(mode==='sky'&&last!=='sky')layOut();
    frame.dataset.place=mode;
    pond.hidden=inSky;galaxy.hidden=!inSky;
    if(inSky)highlight(raw.split(':')[2]);
    if(mode!==last)frame.scrollTop=0;
    if(last && last!==mode && !wasPlaying)skim(last==='sky',origin);
    if(wasPlaying && !motion.matches){
      veil.animate([{opacity:0},{opacity:1}],{duration:480});
      topbar.animate([{opacity:0},{opacity:1}],{duration:520});
      if(!inSky)pond.animate([{opacity:0},{opacity:1}],{duration:530});
      if(inSky && !body.classList.contains('fx-off')){
        const gem=points.get(active.id)?.querySelector('i');
        gem?.animate([{filter:'brightness(1.8) drop-shadow(0 0 16px #ffd597)'},{filter:'none'}],
          {duration:1100,easing:'ease-out'});
      }
    }
    last=mode;
    return true;
  }
  return {select,navigate,justLeft:()=>prev&&!opened};
}
