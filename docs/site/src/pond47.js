// Transparent light over the existing painting and the two local films.
// All positions below use the same 1600 × 900 plate as atlas_film.js.
function createPond47({frame, art, scene, strip, enter, motion, fx}){
  const canvas=document.createElement('canvas');
  canvas.className='at-pond-light';
  canvas.setAttribute('aria-hidden','true');
  const c=canvas.getContext('2d');
  if(!c) return {show(){}, film(){}};
  const surface=frame.querySelector('.at-opening');
  const tip=el(surface,'button',null,'at-water-touch');
  tip.type='button';
  tip.hidden=true;
  tip.setAttribute('aria-label','轻触指尖的水珠，进入星河');
  tip.onclick=()=>enter.click();
  const tau=Math.PI*2;
  const clamp=x=>Math.max(0,Math.min(1,x));
  const ease=x=>x*x*(3-2*x);
  const fade=(x,a,b)=>ease(clamp((x-a)/(b-a)));
  const pulse=(x,a,b)=>Math.sin(Math.PI*clamp((x-a)/(b-a)));
  const bell=(t,x,d)=>Math.exp(-(((t-x)/d)**2));
  const seed=n=>.5+.5*Math.sin(n*12.961+Math.cos(n*13.23)*88);
  const gold='#ffca83', cream='#fff5da', lilac='#c7baff', blue='#85ceff';
  const enabled=()=>!motion.matches && fx.getAttribute('aria-pressed')!=='false';
  const wakes=[];
  let width=0,height=0,dpr=1,scale=1,left=0,top=0;
  let request=0,previous=-Infinity,live=false,hover=false,focus=false,started=0;
  let lastTouch=-Infinity, latestFilm=null, tipCropped=false;

  function project(x,y,h=1){
    const videoHeight=height*h;
    scale=Math.max(width/1600,videoHeight/900);
    left=(width-scale*1600)*x;
    top=(videoHeight-scale*900)*y;
    c.setTransform(scale*dpr,0,0,scale*dpr,left*dpr,top*dpr);
  }
  function size(){
    width=frame.clientWidth;
    height=frame.clientHeight;
    if(!width || !height)return;
    dpr=Math.min(1.5,devicePixelRatio || 1,1920/width,1280/height);
    const w=Math.round(width*dpr), h=Math.round(height*dpr);
    if(canvas.width!==w || canvas.height!==h){canvas.width=w;canvas.height=h}
    if(!live)return;
    const [px,py]=getComputedStyle(art).objectPosition.split(' ').map(parseFloat);
    project(px/100,py/100);
    const x=left+600*scale, y=top+824*scale;
    // In portrait the artwork crops the fingertip. The text invitation is
    // always available, so never float a misplaced touch target over her.
    tipCropped=x<0 || x>width || y<0 || y>height;
    tip.hidden=x<34 || x>width-34 || y<34 || y>height-28 || width<760 || !enabled();
    tip.style.left=x+'px';
    tip.style.top=y+'px';
  }
  function clear(){
    c.resetTransform();
    c.clearRect(0,0,canvas.width,canvas.height);
  }
  function pool(x,y,r,tint,alpha,ratio){
    if(alpha<.002 || r<=0)return;
    c.save();
    c.translate(x,y);
    c.scale(1,ratio);
    const g=c.createRadialGradient(0,0,0,0,0,r);
    g.addColorStop(0,tint);g.addColorStop(.32,tint+'82');g.addColorStop(1,tint+'00');
    c.fillStyle=g;c.globalAlpha=clamp(alpha);
    c.fillRect(-r,-r,2*r,2*r);
    c.restore();
  }
  function glint(x,y,r,tint,alpha){
    if(r<.2 || alpha<.003)return;
    c.fillStyle=tint;
    c.globalAlpha=clamp(alpha);
    c.beginPath();
    c.moveTo(x,y-r);
    c.quadraticCurveTo(x+.06*r,y-.08*r,x+.7*r,y);
    c.quadraticCurveTo(x+.06*r,y+.08*r,x,y+r);
    c.quadraticCurveTo(x-.06*r,y+.08*r,x-.7*r,y);
    c.quadraticCurveTo(x-.06*r,y-.08*r,x,y-r);
    c.fill();
  }
  function ripple(x,y,age,r,power,tint=cream){
    if(age<0 || age>2.6 || power<=0)return;
    for(let k=0;k<3;k++){
      const v=(age-k*.21)/1.94;
      if(v<=0 || v>=1)continue;
      const radius=r*Math.sqrt(v);
      const strength=power*(1-k*.19)*(1-v)**1.8*fade(v,0,.08);
      c.strokeStyle=k===1?lilac:tint;
      c.lineCap='round';
      for(let j=0;j<6;j++){
        const a=tau*j/6+.13*Math.sin(age+j);
        c.globalAlpha=clamp(strength*(.55+.43*Math.sin(j*2+v*4)));
        c.lineWidth=k===0?1.4:.9;
        c.beginPath();
        c.ellipse(x,y,radius,radius*.126,0,a,a+.63+.26*Math.sin(j+k));
        c.stroke();
      }
      glint(x+radius*.65,y+radius*.095,5,cream,strength*.7);
    }
  }
  // Lantern and sunset reflections break into horizontal bands. The offsets
  // travel with the wave front, leaving a dark interval between highlights.
  function reflection(x,y,len,span,t,power,tint){
    c.fillStyle=tint;
    for(let i=0;i<23;i++){
      const u=i/22;
      const wave=Math.sin(i*1.4+t*2.2+x*.02);
      const rx=span*(.18+.5*seed(i+2))*(1+.46*wave);
      const dx=span*(.32*Math.sin(i*2+t*.89)+.16*Math.sin(i*.15+t));
      const dy=u*len+1.1*wave;
      c.globalAlpha=clamp(power*(.15+.8*seed(i+11))*(1-u*.73)*(.52+.42*wave));
      c.beginPath();
      c.ellipse(x+dx,y+dy,rx,.62+u,0,0,tau);
      c.fill();
    }
  }
  function landing(now){
    request=0;
    if(!live || !enabled() || document.hidden)return;
    request=requestAnimationFrame(landing);
    if(now-previous<1000/30-1)return;
    previous=now;
    const t=(now-started)/1000;
    const active=hover || focus;
    const breath=.5+.5*Math.sin(t*1.32-.7);
    const lift=active?1:.48+.27*breath;
    c.clearRect(-1,-1,1602,902);
    c.globalCompositeOperation='lighter';
    reflection(139,590,184,32,t,.53,gold);
    reflection(442,578,216,21,t+.37,.64,gold);
    reflection(518,825,70,79,t,.51,gold);
    reflection(599,831,86,8,t,.97,gold);
    pool(593,826,128,gold,.37*lift,.21);
    pool(600,822,34,cream,.53*lift,.82);
    glint(600,822,7+10*lift,cream,.94*lift);
    ripple(540,829,(t+.5)%4.4,309,.58);
    ripple(601,823,(t+2.7)%4.4,199,.72);
    // The portrait crop keeps her profile and the strip of water under the
    // stone bank. Carry the reflected pink sleeves into that visible strip.
    if(tipCropped){
      reflection(871,854,50,36,t,.68,'#ffa7ce');
      reflection(953,866,38,41,t+.7,.73,gold);
      reflection(1024,875,26,23,t+.1,.66,lilac);
      pool(932,883,123,gold,.32*lift,.12);
      ripple(910,881,(t+.4)%4.4,119,.72);
      glint(951,882,10*lift,cream,lift*.84);
    }
    for(let i=0;i<17;i++){
      const life=(seed(i)*8+t*.28)%1;
      const x=600+Math.sin(i*8.1+t*.86)*life*(50+seed(i+9)*138);
      const y=821-88*life*(.48+seed(i));
      glint(x,y,(2+seed(3*i)*4)*lift,lilac,Math.sin(Math.PI*life)*lift*.78);
    }
    for(let i=wakes.length-1;i>=0;i--){
      const p=wakes[i],age=(now-p.start)/1000;
      if(age>2.6){wakes.splice(i,1);continue}
      const power=p.power;
      ripple(p.x,p.y,age,p.radius,power,blue);
      pool(p.x,p.y,73,gold,.36*power*Math.exp(-age*4),.32);
      for(let j=0;j<6;j++){
        const u=age*(1.2+seed(j));
        if(u>1)continue;
        glint(p.x+(j-2.5)*u*17,p.y-(38+34*seed(j))*u*(1-u),
          5*(1-u),cream,power*(1-u));
      }
    }
    c.globalAlpha=1;
  }
  function disturb(x,y,power){
    if(!live || !enabled())return;
    if(wakes.length>=8)wakes.shift();
    wakes.push({x,y,power,radius:65+125*power,start:performance.now()});
  }
  function touch(event){
    if(!live || !enabled() || !event.isPrimary || event.target.closest('a,button'))return;
    const down=event.type==='pointerdown';
    if(!down && event.pointerType!=='mouse')return;
    const now=performance.now();
    if(!down && now-lastTouch<155)return;
    const rect=frame.getBoundingClientRect();
    const x=(event.clientX-rect.left-left)/scale, y=(event.clientY-rect.top-top)/scale;
    if(!(x<567 && y>602 || x<749 && y>834 || x<1120 && y>852+(x-749)*.117))return;
    lastTouch=now;
    disturb(x,y,down?1:.35);
  }
  frame.addEventListener('pointerdown',touch,{passive:true});
  frame.addEventListener('pointermove',touch,{passive:true});
  for(const trigger of [tip,enter]){
    trigger.addEventListener('pointerenter',()=>{hover=true;disturb(600,824,.97)});
    trigger.addEventListener('pointerleave',()=>{hover=false});
    trigger.addEventListener('focus',()=>{focus=true;disturb(600,824,.97)});
    trigger.addEventListener('blur',()=>{focus=false});
  }
  function refresh(){
    cancelAnimationFrame(request);
    request=0;
    if(!live){
      if(latestFilm)film(...latestFilm);
      return;
    }
    size();
    canvas.hidden=!enabled();
    if(!canvas.hidden && !document.hidden)request=requestAnimationFrame(landing);
  }
  function show(open){
    live=open;
    latestFilm=null;
    wakes.length=0;
    canvas.hidden=true;
    tip.hidden=true;
    hover=focus=false;
    started=performance.now();
    previous=-Infinity;
    if(open){
      frame.insertBefore(canvas,surface);
      clear();
    }
    refresh();
  }
  // Reuse the original release point and velocity. The highlight rides the
  // moving rim until the lens fills the frame, then follows the new sky crop.
  const flick=fade(3.2,2.88,3.44);
  function flight(t){
    const u=t-3.2;
    return [
      718-150*flick-217*(1-Math.exp(-2.25*u))+72*u*u,
      408.52-292*flick-164*(1-Math.exp(-4.6*u))+93*u*u
    ];
  }
  const skyStart=flight(5.10);
  function film(back,t,x,y,h){
    if(live || !latestFilm){
      show(false);
      scene.insertBefore(canvas,strip);
      size();
    }
    latestFilm=[back,t,x,y,h];
    canvas.hidden=!enabled();
    if(canvas.hidden)return;
    clear();
    project(x,y,h);
    c.save();
    c.beginPath();c.rect(0,0,1600,900);c.clip();
    c.globalCompositeOperation='lighter';
    if(back){
      const age=t-2.19;
      if(age<0){
        const u=clamp((t-.42)/1.77);
        const bx=893.76-294*u-93*Math.sin(Math.PI*u);
        const by=418.95-434*u+838*u*u;
        const shine=pulse(t,.33,2.18);
        glint(bx-13,by-18,18*shine,cream,shine*.88);
        pool(bx-14,by-16,38,gold,.31*shine,1);
      }
      const near=fade(t,1.68,2.19)*(1-fade(t,3.34,4));
      reflection(600,826,79,27,t,near*.75,gold);
      ripple(600,822,age,340,.85);
      ripple(600,822,age-.35,200,.66,blue);
      pool(600,822,290,gold,.36*bell(age,.09,.36),.2);
    }else if(t<.96){
      ripple(600,822,t,252,.96);
      reflection(600,824,74,19,t,.66,gold);
      pool(600,822,226,gold,.3*fade(t,0,.94),.23);
    }else if(t<3.2){
      // The hand enters the water at 1.30s. Match the reflected light to the
      // bead's projected x, with a smaller second wake as the thread breaks.
      const lift=fade(t,1.69,2.63);
      const bx=660+58*lift+12*pulse(t,2.63,3.03)-150*fade(t,2.88,3.44);
      const hit=fade(t,1.13,1.40)*(1-fade(t,2.36,3.11));
      reflection(bx,657,206,13+31*lift,t*2,.94*hit,gold);
      pool(bx,655,179,gold,.35*hit,.23);
      ripple(660,653,t-1.3,439,.8);
      ripple(684,653,t-2.11,265,.63,blue);
      for(let i=0;i<12;i++){
        const u=clamp((t-1.31-seed(i)*.25)/.94);
        const x=660+Math.sin(i*7.3)*u*(63+80*seed(i+1));
        glint(x,653-(210+326*seed(i))*u*(1-u),5*(1-u),cream,Math.sin(Math.PI*u));
      }
    }else if(t<5.10){
      const [bx,by]=flight(t);
      const r=31+23*fade(t,3.2,4.29)+1220*clamp((t-4.12)/.98)**5;
      const shine=pulse(t,3.31,4.94);
      for(let i=0;i<7;i++){
        const a=3.35+(t-3.2)*.68+i*.125;
        const xx=bx+Math.cos(a)*r*.975, yy=by+Math.sin(a)*r*.975;
        glint(xx,yy,(i===3 ? 20 : 6)*shine,cream,shine*(i===3 ? .96 : .53));
        if(i===3)pool(xx,yy,38+Math.min(r,105)*.23,gold,.42*shine,.8);
      }
    }else{
      const u=1-clamp((t-5.1)/1.65);
      const bx=893.76+(skyStart[0]-893.76)*u*u;
      const by=418.95+(skyStart[1]-418.95)*u*u;
      const gain=pulse(t,5.25,6.97);
      for(let i=0;i<14;i++){
        const a=i*2.4+u*.56,r=(16+u*280)*(.2+seed(i));
        glint(bx+Math.cos(a)*r,by+Math.sin(a)*r*.66,2+seed(i+1)*6,lilac,gain*.75);
      }
    }
    c.restore();
    // In portrait the camera eases away from the hand to keep the pearl
    // and her profile together. Let their reflections occupy the exposed
    // water below the shot, then fade out before the sky map arrives.
    const gain=back ? pulse(t,0,1.63) : pulse(t,2.43,6.75);
    if(h<.995 && gain>.01){
      c.save();
      c.setTransform(dpr,0,0,dpr,0,0);
      c.globalCompositeOperation='lighter';
      const anchor=width*(back ? .5 : .32+.23*fade(t,3.6,5.1));
      const water=height*h;
      pool(anchor,water,width*.78,lilac,gain*.16,.45);
      pool(anchor,water+height*.024,width*.44,gold,gain*.13,.28);
      reflection(anchor,water-height*.025,height*.22,width*.17,t,gain*.37,gold);
      reflection(width*.82,water,height*.18,width*.13,t+.2,gain*.22,lilac);
      ripple(anchor,water+height*.042,back ? t : t-3.35,width*.55,gain*.31,blue);
      for(let i=0;i<18;i++){
        const phase=t*.31+seed(i)*4;
        const px=width*(.07+.86*seed(i+29));
        const py=water+height*(.025+.23*seed(i+49))-.4*t;
        glint(px,py,1+2*seed(i+1),cream,gain*.47*Math.sin(phase)**2);
      }
      c.restore();
    }
  }
  const resize=()=>{if(latestFilm)size();refresh()};
  if(typeof ResizeObserver!=='undefined')new ResizeObserver(resize).observe(frame);
  else window.addEventListener('resize',resize);
  motion.addEventListener('change',refresh);
  fx.addEventListener('click',refresh);
  document.addEventListener('visibilitychange',refresh);
  return {show,film};
}
