// H17. A read-only projection of a recorded instant. Seeking or swapping sides
// never mutates the actor, consumes its entropy, or accumulates animation state.
function h17Painter(canvas) {
  const width=1000,height=520, scale=Math.min(2,Math.max(1,window.devicePixelRatio||1));
  const scene=document.createElement('canvas');
  scene.width=canvas.width=width*scale;
  scene.height=canvas.height=height*scale;
  const live=canvas.getContext('2d');
  let c=scene.getContext('2d');
  for(const target of [live,c]){
    target.scale(canvas.width/width,canvas.height/height);
    target.lineCap=target.lineJoin='round';
  }
  const {sin,cos,PI,min,max}=Math, tau=2*PI;
  const clamp=t=>max(0,min(1,t));
  const at=x=>156+688*clamp(x);
  // The far row converges toward the same vanishing point as the floor.
  const far=x=>500+(at(x)-500)*.89;
  const fade=(x,y,u,v,...colors)=>{
    const g=c.createLinearGradient(x,y,u,v);
    colors.forEach((col,i)=>g.addColorStop(i/(colors.length-1),col));
    return g;
  };
  function rect(x,y,w,h,col){
    c.fillStyle=col;c.fillRect(x,y,w,h);
  }
  const paths=new Map();
  function path(d,fill,col,w=1){
    let p=paths.get(d);
    if(!p){
      p=new Path2D(d);
      // Cache authored paths only. Dynamic paths may include subpixel data.
      if(!d.includes('.') && paths.size<220)paths.set(d,p);
    }
    if(fill){c.fillStyle=fill;c.fill(p);}
    if(col){c.strokeStyle=col;c.lineWidth=w;c.stroke(p);}
  }
  function disk(x,y,rx,ry,col,line,w=1){
    c.beginPath();c.ellipse(x,y,rx,ry,0,0,tau);
    if(col){c.fillStyle=col;c.fill();}
    if(line){c.strokeStyle=line;c.lineWidth=w;c.stroke();}
  }
  function glow(x,y,rx,ry,col){
    c.save();c.translate(x,y);c.scale(rx,ry);
    const g=c.createRadialGradient(0,0,0,0,0,1);
    g.addColorStop(0,col);g.addColorStop(1,col.slice(0,7)+'00');
    rect(-1,-1,2,2,g);c.restore();
  }
  function gem(x,y,r,col){
    c.save();c.translate(x,y);c.scale(r,r);
    c.beginPath();c.moveTo(0,-1);
    for(let n=0;n<4;n++){
      c.quadraticCurveTo(.11,-.11,1,0);c.rotate(PI/2);
    }
    c.fillStyle=col;c.fill();c.restore();
  }

  function pavilion(){
    h16Landscape(c);
    // The lake behind a lacquered railing, inlaid stone and silk hanging
    // lanterns set the near plane. All structural details are cached once.
    rect(0,368,1000,152,fade(0,368,0,520,'#3d3d65','#242444','#14142e','#100e20'));
    for(let x=-1100;x<=2100;x+=108)
      path('M'+x+' 368 L'+(x*3-1000)+' 520',null,'#0a0a253d',2);
    for(const y of [381,405,462,510]){
      rect(0,y,1000,2,'#13132b88');
      rect(0,y+2,1000,.8,'#a3afee40');
    }
    glow(308,383,210,160,'#798bed47');
    for(const y of [413,418,483,487])rect(0,y,1000,1,'#ddac7c69');
    for(let x=0;x<1000;x+=125){
      c.save();c.translate(x,485);
      path('M-28 0 L0 -5 28 0 0 5Z M-12 0 L0 -2 12 0 0 2Z',null,'#e7bc8b75');
      c.restore();
    }
    glow(500,519,700,40,'#69588430');
    rect(0,306,1000,11,fade(0,306,0,317,'#ab88a0','#6a485a','#261a38','#151327'));
    rect(0,308,1000,1,'#fdd1a280');
    rect(0,355,1000,14,fade(0,355,0,369,'#735366','#35233a','#161127'));
    rect(0,356,1000,1,'#fab0a866');
    for(let i=-3;i<=3;i++){
      c.save();c.translate(500+172*i,0);
      rect(-82,318,164,37,'#30244335');
      path('M-83 328H-57V342H-74V334H-64 M83 328H57V342H74V334H64 M-83 348H-50V324H50V348H83 M-50 343H-24L0 321L24 343H50 M-50 331H-24L0 353L24 331H50',null,'#101126',4.1);
      path('M-82 348H-50M82 348H50M0 322L15 337L0 352L-15 337Z',null,'#826071',1.4);
      gem(0,337,8,'#b58279');
      rect(78,294,16,74,fade(78,0,94,0,'#181026','#614050','#291b35','#141125'));
      rect(74,298,24,6,'#352437');rect(74,298,24,1.5,'#e4ae84');
      path('M74 295L80 291L86 282L92 291L98 295 V298H74Z','#6a4950','#bf8978');
      rect(75,360,22,10,'#171124');
      c.restore();
    }
    rect(0,370,1000,15,fade(0,370,0,385,'#13102298','#14102400'));
    for(const side of [-1,1]){
      c.save();c.translate(side===1?0:1000,0);c.scale(side,1);
      glow(40,412,145,65,'#050415e0');
      path('M0 0H196V10H160V22H110V39H82V86H66V182H0Z','#101125');
      path('M45 140V62H77V31H143V16H188V0 M55 90H110Q117 90 117 81V54H145V39H188V14H230V0',null,'#754858',4);
      path('M48 133V65H80V34H146V19H191V0 M55 93H110Q120 93 120 84V57H148',null,'#c79778',1.1);
      path('M68 141L68 125L156 37L169 37L169 25H191V12H234V0H0V141Z','#1c162859');
      path('M61 127 L91 97 105 111 83 133 72 122 M107 81 L141 47 155 61 129 87 118 76',null,'#3e2b41',4);
      path('M60 147L163 44Q188 31 210 31H232V12H285V0',null,'#302238',6);
      path('M60 149L164 46Q188 34 210 34H232',null,'#d1a888',1.3);
      rect(0,0,65,427,fade(0,0,65,0,'#100e20','#2a192b','#5c3443','#2d1e36','#151224'));
      rect(56,0,2,410,'#8d5a5b');rect(64,0,1,408,'#d9ab9277');
      for(const y of [130,352]){
        rect(0,y,69,20,'#2b1e31');rect(0,y,69,2,'#bb8366');rect(0,y+17,69,1.5,'#945552');
        for(let i=0;i<3;i++)gem(10+20*i,y+10,6.5,'#b28063');
      }
      rect(0,396,75,25,fade(0,396,0,421,'#59384f','#22172d','#100f22'));
      rect(0,396,74,2,'#b88362');rect(0,421,88,10,'#140f24');rect(0,421,88,1.5,'#856071');
      c.translate(71,176);
      glow(0,0,80,95,'#ff966653');
      path('M-21 -18L-11 -32H11L21 -18V18L10 31H-10L-21 18Z',
        fade(-21,0,21,0,'#a34d40','#ffbd69','#ffdf95','#ffc873','#ab533a'),'#923e39',2);
      path('M-11 -32L-13 -16V17L-10 31M11 -32L13 -16V17L10 31M-21 -18H21 M-21 18H21 M-21 0L0 -20L21 0L0 20Z',null,'#ba5842',1.8);
      gem(0,0,11,'#b95643');
      path('M-23 -23L-10 -34L0 -42L10 -34L23 -23Z M-16 27H16L9 36H-9Z','#633445','#eda35a',1.5);
      path('M0 -42V-67 M0 36V48',null,'#c99566',1.6);
      disk(0,49,3,4,'#ffbb5d');
      path('M0 53L-4 80L0 90L4 80Z','#ae5360','#ee9260');
      c.restore();
    }
    rect(0,0,1000,9,fade(0,0,0,9,'#0f0c1e','#281a2b','#644050'));
    rect(0,9,1000,1,'#d6a88f88');
  }
  pavilion();
  c=live;

  // Height and heading follow the log. In motion the foot cycle is tied to
  // distance along the floor, so waiting at a location cannot play a walk.
  function actor(f,bodyX,look,sign,make){
    const walking=f.moving, seated=!walking&&f.action==='rest';
    const pace=walking?sin(bodyX*.066):0, lift=walking?Math.abs(pace)*3:0;
    const blocked=f.action==='blocked', interrupted=f.action==='interrupt';
    const raise=walking?0:make?1:f.action==='probe'?.84:blocked?.69:interrupted?.49:.18;
    const tilt=seated?.13:walking?.08:raise?-.045:0;
    const edge='#211a3d',gold='#f5d598',white='#fff1db';
    const robe=fade(0,-160,0,7,'#e8daf8','#c3a3d7','#794d84','#402652');
    const hair=fade(-52,-160,18,-138,'#1d1b3f','#452959','#59406a','#362149');
    const shoe=shift=>{
      c.save();c.translate(shift,-max(0,lift-1));
      path('M-7 -21L5 -18L6 -8Q10 -4 17 -4Q19 1 3 0H-8Z','#1b1531','#846895');
      path('M-6 -15L4 -11L6 -7L0 -8Z',gold);
      c.restore();
    };
    c.save();c.translate(bodyX,450);c.scale(sign,1);
    disk(0,0,64,7,'#0908177d');
    glow(0,-3,90,16,'#0b071bab');
    if(!seated){shoe(pace*18-5);shoe(-pace*18+5);}
    c.translate(0,(seated?53:0)-lift);
    // The brocade train folds back over the heels in repose.
    if(seated){
      path('M-18 -100 Q36 -97 44 -80 Q56 -63 38 -51 Q-7 -46 -70 -54 Q-29 -70 -18 -100Z',robe,edge,2);
      path('M26 -89 Q54 -75 32 -59 Q-11 -53 -48 -57 Q1 -67 6 -87Z','#e9cce4');
      path('M30 -81Q-8 -77 -21 -61 M-60 -54Q28 -49 44 -60',null,gold,1.8);
    }else{
      c.save();c.rotate(-pace*.052);
      path('M-19 -119Q-21 -60 -52 -19 Q-26 -6 31 -11 Q35 -48 21 -93L13 -114Z',robe,edge,2);
      path('M-7 -101 Q1 -43 -29 -13L-13 -10L1 -45 L-4 -9Q10 -8 21 -11 L14 -65L27 -12L33 -14Q30 -75 15 -104Z','#604274');
      path('M-16 -110Q-31 -23 -64 -10Q-34 -4 -19 -11Q-3 -44 -2 -100Z',
        fade(0,-100,-30,0,'#8f7ab4','#dcc8ea','#b599d0'),edge,1.3);
      path('M-48 -18 Q-16 -11 30 -16 M-51 -14Q-13 -7 30 -12 M5 -72L12 -46L5 -23L0 -48Z',null,gold,1.5);
      path('M-46 -12Q-29 -20 -32 -32M-36 -20Q-26 -20 -22 -32M-39 -20Q-33 -32 -25 -34',null,'#fff9d2ca',1.5);
      for(const [x,y] of [[-30,-27],[-24,-33],[-22,-26]])gem(x,y,3.5,white);
      gem(6,-43,8,'#fce9ba');
      c.restore();
    }
    c.translate(0,-104);c.rotate(tilt);
    // Scarf, far sleeve, and the staggered silk sash.
    path('M-15 -41C-54 -50 -32 25 -71 36Q-99 40 -113 19Q-109 51 -78 50C-17 46 -49 -14 -13 -27Z',
      fade(-95,0,-19,2,'#97eff14b','#88cddcda','#506180'), '#c1ecef99');
    path('M-23 -48Q-37 -44 -38 -14 Q-56 7 -53 40Q-10 11 -7 -39Z','#9476ae',edge,1.6);
    path('M-15 -57L10 -58L25 -45L17 -24L20 4L-24 5L-19 -21L-25 -44Z',
      fade(-24,0,21,0,'#b98bbb','#4d386b','#372452','#c09db8'),edge,2);
    path('M-23 -14L15 -9L19 2L-22 -1Z','#c67985',gold,1.6);
    path('M-26 -12L-3 -4L-24 4L-34 -5Z M-4 -4L-31 25L-9 18Z','#b34c67',gold,1.4);
    const swing=seated?0:pace*11;
    const palmX=seated?36:interrupted?26:blocked?48:29+raise*43+swing;
    const palmY=seated?20:interrupted?-35:11-raise*56;
    const elbowY=seated?2:-13-raise*7, elbowX=seated?21:24+raise*10+swing*.35;
    // Dynamic arm, cut into inner lining and upper folds. A blocked hand
    // cannot carry a successful projection.
    const tip=palmX-3;
    const low=seated?39:59-raise*34;
    path('M9 -44 Q14 -55 25 -44 L'+elbowX+' '+elbowY+
      ' L'+tip+' '+(palmY-7)+' Q'+(palmX+5)+' '+(palmY+22)+' '+(tip-14)+' '+low+
      ' Q-8 '+(low-8)+' 6 -16Z',fade(5,-34,40,low,'#f9eee8','#dfcfed','#8876b0'),edge,1.8);
    path('M8 -36Q16 -29 '+(elbowX-7)+' '+(elbowY+2)+' L'+tip+' '+(palmY-6)+
      ' Q'+(tip-21)+' '+(palmY+24)+' 9 '+(low-9)+'Q16 -5 8 -36Z','#82659491');
    path('M8 -43 L19 -49L30 -39 L18 -25Z','#50416b',gold,1.4);
    gem(18,-37,7,white);
    path('M'+(tip-10)+' '+(palmY-2)+' Q'+(tip-3)+' '+(palmY+12)+' '+(tip-19)+' '+(low-7)+
      ' L5 '+(low-16),null,'#f6e0ae',2);
    c.save();c.translate(palmX,palmY);
    c.rotate(seated?.52:blocked?-1.25:interrupted?-1.75:1.35-raise*1.65);
    path('M-10 -6H-1L2 6L-10 7Z','#372954',gold,1.8);
    path('M0 -3L5 -4L8 -9L10 -8L9 -4Q18 -5 19 -8Q21 -2 14 0L20 -2Q20 2 9 4L1 4Z','#ffe2d8','#a27087',1.1);
    c.restore();
    // Nape and profile. Use a gentle inclination toward the focus.
    c.translate(-1,-59);c.rotate(seated?.26:look);
    path('M-7 -20L8 -27L10 -7L7 6L-8 4Z','#daa5af');
    path('M-15 -26Q-16 -52 9 -46Q26 -41 22 -23L25 -16L22 -15Q21 -6 16 -5L4 -10L-4 -15Z','#f8dace',edge,1.5);
    path(seated?'M14 -18Q19 -15 21 -19':'M15 -19L21 -21M19 -20L19 -17',null,edge,1.6);
    disk(15,-14,2.6,1,'#d77c8888');
    const fall=seated?-.13:-look*.7;
    c.rotate(fall);
    path('M-19 -7 C-27 20 -56 4 -59 57 C-63 92 -85 68 -91 63 Q-84 99 -58 84 C-31 66 -49 36 -18 34Z',
      fade(-77,0,-20,55,'#dda0a1','#914b75'),edge);
    // A long, two-tone cascade hangs from the crest.
    path('M10 -10 C1 20 -4 18 4 54 Q11 93 -19 102 Q-40 114 -27 134 C-52 124 -47 96 -37 84 Q-66 104 -70 82 C-42 88 -53 42 -37 22 L-28 -19Z',
      hair,edge,2);
    path('M-24 -14 Q-53 46 -36 57 C-27 83 -63 99 -52 102 Q-11 92 -24 42 L-18 80 Q-13 99 -28 107 C3 97 -1 77 -6 50 L-9 9Z','#785887');
    path('M-30 7 C-69 45 -13 82 -58 89 M-11 11Q-27 43 -18 61 Q-8 86 -29 104 M-37 102Q-42 114 -32 124',null,'#b790bd',1.6);
    c.rotate(-fall);
    path('M6 -9 Q8 -26 14 -30 L22 -22L22 -30Q33 -24 27 -13 Q38 -24 24 -45 C0 -71 -41 -50 -32 -16 Q-27 4 -10 6Q-10 -1 -6 -2Q-3 12 12 21Q5 10 6 -9Z',
      fade(-20,-53,0,3,'#8a6e9c','#583f72','#2e2149','#49305b'),edge,2);
    path('M-28 -22 Q-40 -41 -12 -51Q4 -57 18 -48 Q-12 -50 -16 -20Q-16 -33 -12 -38Q-22 -30 -24 -18Z','#ab8ebaad');
    path('M-26 -48 Q-6 -63 18 -49M-15 -39Q-24 -19 -12 -9M13 -41 Q6 -10 14 2',null,'#dec4dc',1.5);
    path('M-32 -24 L-46 -41L-28 -36L-18 -52L-16 -28L-28 -7Z','#873f6b',gold,1.6);
    path('M-54 -18L4 -38M-42 -12L-4 -31M-39 -29V13 M-32 -22V2',null,gold,1.7);
    for(const [x,y] of [[-39,12],[-32,3],[-51,-19]])disk(x,y,2.6,3.4,'#a1f0ea',gold);
    disk(-29,-26,7,7,'#9f597a',gold,1.7);
    gem(-29,-26,9,'#ffecb1');
    c.restore();
  }

  // Project the recorded samples themselves. A rotation of the viewing basis
  // exposes depth without replacing the result with a stock constellation.
  function trace(points,x,y,r,yaw,strong){
    if(!Array.isArray(points)||!points.length)return;
    const xyz=points.filter(p=>p&&p.length>=2&&p.every(Number.isFinite));
    if(!xyz.length)return;
    const cs=cos(yaw),sn=sin(yaw);
    const bounded=max(1,...xyz.map(q=>Math.hypot(q[0],q[1],q[2]||0)));
    const proj=xyz.map(([u,v,w=0])=>{
      const z=(u*sn+w*cs)/bounded,sc=r*(1+.16*z)/bounded;
      return [x+sc*(u*cs-w*sn),y-sc*(v+.15*z),z];
    });
    glow(x,y,r*1.75,r*1.65,strong?'#7af2ed63':'#b9b0ff33');
    const count=proj.length%7===0?proj.length/7:proj.length;
    c.beginPath();
    for(let i=0;i<proj.length;i++){
      const [u,v]=proj[i],p=proj[i-1];
      if(i%count&&Math.hypot(u-p[0],v-p[1])<r*.72)c.lineTo(u,v);
      else c.moveTo(u,v);
    }
    c.strokeStyle=strong?'#f6fff4ca':'#c4ffff86';c.lineWidth=strong?1.35:1.1;c.stroke();
    for(const [u,v,z] of proj.sort((a,b)=>a[2]-b[2])){
      const d=(strong?1.9:1.45)*(1+.62*z);
      disk(u,v,d,d,z>0?'#ffecaf':'#a5f4ff');
    }
  }
  function lens(p,j,f){
    const x=far(p.x),y=163,focus=f.focus===j;
    const u=x+(p.dx||0),v=y+(p.dy||0);
    if(p.mark){
      c.save(); c.textAlign='center'; c.fillStyle=focus?'#ffe4ae':'#e0d8ff';
      c.shadowColor='#17102d';c.shadowBlur=4;c.font='bold 19px Georgia';
      c.fillText(p.mark,x,y-75);c.restore();
    }
    const ink=focus?'#ffe39e':'#c6d9ff9c';
    glow(x,433,82,57,focus?'#fec2783a':'#939fff12');
    glow(x,y,89,95,focus?'#fba2666e':'#232546ca');
    c.save();c.translate(x,y);
    disk(0,0,55,55,focus?'#303051b5':'#131b3d84',ink,focus?2.4:1.2);
    disk(0,0,50,50,null,focus?'#ffce87ac':'#c0d6ff3d');
    for(let k=0;k<4;k++){
      c.rotate(PI/2);
      path('M-20 -51Q-11 -55 0 -65Q11 -55 20 -51L0 -55Z','#1b2042',ink,1.3);
      gem(0,-56,focus?10:7,ink);
    }
    if(focus){
      disk(0,0,65,65,null,'#ffe3a185',1.2);
      path('M-9 -80 L0 -70 L9 -80L0 -76Z','#ffde9e');
    }
    c.restore();
    const light=focus?'#ffbf62':'#9ae4fa';
    glow(u,v,40,40,light+(focus?'c5':'84'));
    if(p.stroke?.length)trace(p.stroke,u,v,31,.38,false);
    else gem(u,v,focus?22:16,light);
    gem(u,v,focus?13:10,'#fff9d9');disk(u,v,2.5,2.5,'white');
    for(let i=0;i<7;i++){
      const theta=i*2.4+j*1.82, d=14+9*cos(i*3.4+j);
      const k=1.2+.65*sin(i*1.71);
      disk(u+d*cos(theta),v+d*sin(theta),k,k,ink);
    }
    for(let i=0;i<8;i++){
      const d=sin(12.7*i+u*.31);
      rect(u+d*14-6,269+i*4,7+7*(1+d),1.8,light+(focus?'83':'40'));
    }
    return [u,v];
  }
  return function render(frame){
    const f=frame||{},places=f.places||[],phase=clamp(f.phase||0),bodyX=at(f.x??.5);
    c.drawImage(scene,0,0,width,height);
    const day=clamp(f.day||0);
    if(day>0){
      const sun=fade(0,15,0,440,'#9461b520','#ffac8252','#ffd59943','#fc9c6720');
      c.save();c.globalAlpha=day;c.globalCompositeOperation='screen';
      rect(0,0,1000,520,sun);
      glow(697,205,483,164,'#ffc18369');c.restore();
    }
    let dest=null;
    places.forEach((p,j)=>{
      const loc=lens(p,j,f); if(j===f.focus)dest=loc;
    });
    const making=f.action==='make'&&!f.moving;
    const facing=f.facing===1||f.facing===-1;
    let sign=facing?f.facing:bodyX>500?-1:1;
    if((!f.moving||!facing) && dest && Math.abs(dest[0]-bodyX)>16)sign=Math.sign(dest[0]-bodyX);
    if(making && (bodyX<233||bodyX>767))sign=bodyX<233?1:-1;
    const tilt=making&&f.points?.length?-.08:dest?-Math.atan2(267-dest[1],max(26,Math.abs(dest[0]-bodyX)))*.36:0;
    if(dest&&f.action!=='rest'){
      const x=bodyX+sign*(making&&f.points?.length?90:24),y=making&&f.points?.length?251:258;
      const [u,v]=dest;
      const qx=.5*(x+u),qy=min(y,v)-9;
      c.save();c.beginPath();c.moveTo(x,y);c.quadraticCurveTo(qx,qy,u,v);
      c.lineWidth=1.8;c.strokeStyle='#f9dfab9e';c.setLineDash([1,7]);c.stroke();c.restore();
      const m=phase*.94+.03, n=1-m;
      gem(n*n*x+2*m*n*qx+m*m*u,n*n*y+2*m*n*qy+m*m*v,5,'#fff5c4');
    }
    actor(f,bodyX,tilt,sign,making);
    if(making&&f.points?.length){
      const x=bodyX+sign*90, y=251;
      glow(x,290,58,29,'#77fed365');
      trace(f.points,x,y,50,phase*1.42-.45,true);
    }
  };
}
