// Offline animation stand. Camera coordinates in a 1600 x 900 field.
// Illustrations are held cels. The water, speculars, motion and airborne
// particles are calculated in continuous time, with no dependence on frame rate.
async function atlasFilm(sources, width=2560) {
  const plates={};
  await Promise.all(Object.entries(sources).map(async ([id,url])=>{
    const im=new Image();
    im.src=url;
    await im.decode();
    plates[id]=im;
  }));
  const canvas=document.createElement('canvas');
  canvas.width=width;
  canvas.height=width*9/16;
  const c=canvas.getContext('2d',{alpha:false,willReadFrequently:true});
  c.scale(width/1600,width/1600);
  c.imageSmoothingQuality='high';
  const PI=Math.PI, tau=PI*2;
  const unit=x=>Math.max(0,Math.min(1,x));
  const ramp=(t,a,b)=>unit((t-a)/(b-a));
  const ease=x=>x*x*(3-2*x);
  const S=(t,a,b)=>ease(ramp(t,a,b));
  const bell=(t,a,b)=>Math.sin(PI*ramp(t,a,b));
  const lerp=(a,b,k)=>a+(b-a)*k;
  const rnd=i=>((Math.sin(i*456.88+3.34)*4197.23)%1+1)%1;
  const tip=[600,822],sun=[893.76,418.95];
  const white='#fffbe8',gold='#ffbe78',pink='#ffa4cc',blue='#a2cffe';
  function layer(alpha,fn){
    if(alpha<=0.0001)return;
    c.save();c.globalAlpha*=unit(alpha);fn();c.restore();
  }
  function plate(key,k=1,anchor=sun,a=1){
    layer(a,()=>c.drawImage(plates[key],anchor[0]*(1-k),anchor[1]*(1-k),1600*k,900*k));
  }
  function ellipse(x,y,rx,ry,color,angle=0){
    c.beginPath();c.ellipse(x,y,rx,ry,angle,0,tau);
    c.fillStyle=color;c.fill();
  }
  function glow(x,y,r,color,a=1,squash=1){
    if(a<=0 || r<.1)return;
    layer(a,()=>{
      c.translate(x,y);c.scale(1,squash);c.globalCompositeOperation='lighter';
      const gradient=c.createRadialGradient(0,0,0,0,0,r);
      for(const [t,v] of [[0,'ff'],[.21,'86'],[.46,'33'],[.7,'0c'],[1,'00']])
        gradient.addColorStop(t,color+v);
      c.fillStyle=gradient;c.fillRect(-r,-r,r*2,r*2);
    });
  }
  function light(x,y,r,angle=0,a=1){
    if(r<.15)return;
    layer(a,()=>{
      c.translate(x,y);c.rotate(angle);c.scale(r,r);
      c.beginPath();c.moveTo(1,0);
      for(let i=1;i<=4;i++){
        const a=(i-1)*PI/2,b=i*PI/2;
        c.bezierCurveTo(Math.cos(a)*.056,Math.sin(a)*.056,Math.cos(b)*.056,Math.sin(b)*.056,Math.cos(b),Math.sin(b));
      }
      c.fillStyle=white;c.fill();
    });
  }
  function pearl(x,y,r,t,power){
    if(r<.1)return;
    glow(x,y,Math.min(245,r*4.1),pink,.4);
    glow(x,y,Math.min(190,r*2.4),blue,.55);
    layer(1,()=>{
      c.translate(x,y);c.scale(r,r);
      const grad=c.createLinearGradient(.28,-1,-.3,1);
      ['#edfaff','#5679bf','#373d89','#835eb1','#ef9cc4','#fff5da'].forEach((v,i)=>grad.addColorStop(i/5,v));
      ellipse(0,0,1,1,grad);
      c.clip();
      c.globalCompositeOperation='screen';
      c.globalAlpha*=.75;
      c.drawImage(plates.sky,-1.65+.22*Math.cos(t*6),-1.25,3.2,2.45);
      c.strokeStyle='#ecffff';c.lineWidth=.045;
      c.beginPath();c.arc(0,0,.97,0,tau);c.stroke();
      c.lineWidth=.085;
      c.beginPath();c.arc(.03,0,.85,.35,1.78);c.stroke();
      ellipse(-.43,-.59,.31,.113,'white',-.55);
      ellipse(-.72,-.26,.096,.071,'white');
      ellipse(.55,.57,.23,.081,'#ffe1c6',-.72);
    });
    glow(x,y,r*1.54,gold,.26+power*.22);
    light(x,y,r*(.45+power*.61),t*.095);
    light(x-r*.62,y-r*.55,r*(.33+.16*Math.sin(11*t)),.1);
  }
  function petals(t,count,gain){
    for(let i=1;i<=count;i++){
      const z=.25+rnd(i)*1.5, f=t*(.9+z*.7)+i*2;
      const x=(rnd(i+50)*1900+1800-t*92*z)%1900-120+40*Math.sin(f);
      const y=(rnd(i+73)*1060+t*70*z)%1060-60+32*Math.sin(f*.85);
      layer(gain*(.47+.29*rnd(i*3)),()=>{
        c.translate(x,y);c.rotate(Math.sin(f)*1.2-.5);
        c.scale(z,z*(.18+.72*Math.abs(Math.sin(f*1.6))));
        const g=c.createLinearGradient(0,-6,0,6);
        g.addColorStop(0,'#fff9ed');g.addColorStop(1,'#f073b4');
        c.fillStyle=g;c.beginPath();c.moveTo(-11,0);
        c.bezierCurveTo(1,-7,10,-8,14,-4);
        c.quadraticCurveTo(6,9,-11,0);c.fill();
      });
    }
  }
  function rings(x,y,t,scale=1){
    for(let i=0;i<6;i++){
      const age=t-[0,.07,.2,.42,.53,.86][i];
      if(age<=0 || age>=2.05)continue;
      const radius=(328*age+62*Math.sin(age*1.6))*scale;
      const k=unit(1-age/2.05);
      layer(k,()=>{
        c.save();c.translate(x,y);
        const line=c.createLinearGradient(-radius,0,radius,0);
        ['#aeccff55','#ffd3a8','#ec9df167','#fff7d5','#ffe6c140','#ffa8b0','#85eeff27'].forEach((color,j)=>line.addColorStop(j/6,color));
        for(let j=0;j<3;j++){
          c.beginPath();c.ellipse(0,j*2,radius,radius*.158,0,0,tau);
          c.strokeStyle=j===0?'#17153873':line;c.lineWidth=j===0?5:j===1?1.75:.6;c.stroke();
        }
        c.restore();
        for(let j=0;j<24;j++){
          const a=rnd(j+32)*tau+i*.32;
          const u=x+Math.cos(a)*radius,v=y+Math.sin(a)*radius*.158;
          const hot=Math.pow(unit(Math.sin(a*5+age*4)),4);
          if(hot>.15)ellipse(u,v,hot*scale*19,.5+hot,white);
        }
      });
    }
  }
  function splash(x,y,t,scale=1){
    if(t<0 || t>1.4)return;
    for(let i=0;i<45;i++){
      const a=t-.16*rnd(i*4),angle=i*2.4;
      if(a<=0)continue;
      const radius=(130+290*rnd(i))*a*scale;
      const h=a*(70+399*rnd(i+26)-650*a)*scale;
      if(h<=0)continue;
      const u=x+radius*Math.cos(angle),v=y+radius*.16*Math.sin(angle)-h;
      const r=(.7+3.2*rnd(i+10))*scale;
      ellipse(u,v,r,r*1.29,white,Math.cos(angle)*.56);
      if(i%5===0)glow(u,v,r*5,gold,.86);
    }
  }
  // Project a spiral of dust towards the camera, then let its depth open
  // back up around the actual centre of the interactive star map.
  function stardust(t,amount,x,y,depth,direction=1){
    if(amount<=.001)return;
    layer(amount,()=>{
      c.globalCompositeOperation='lighter';
      for(let i=1;i<950;i++){
        const a=i*2.39996+t*.25*direction;
        const z=(1+rnd(i+9)-depth*.89+2)%1;
        const dist=(18+rnd(i+16)*245)/(z+.06);
        const dx=Math.cos(a)*dist,dy=Math.sin(a)*dist*.74;
        const u=x+dx,v=y+dy;
        if(u<-20||u>1620||v<-20||v>920)continue;
        const r=(.25+.9*rnd(i+4))/(.34+z);
        c.globalAlpha=amount*unit((1-z)*3)*(.3+.55*rnd(i));
        c.beginPath();c.moveTo(u,v);
        const tail=direction*amount*amount*.022/(z+.06);
        c.lineTo(u-tail*dx,v-tail*dy);
        c.lineWidth=r;c.strokeStyle=[blue,white,pink][i%3];c.stroke();
        if(i%14===0)light(u,v,r*4,.12);
      }
    });
  }
  function wake(curve,t,len,n,alpha){
    if(alpha<=.001)return;
    for(let i=n;i>0;i--){
      const f=i/n;
      const [u,v]=curve(t-f*len);
      const k=t*3+i*.74;
      const dx=Math.sin(k)*f*41,dy=Math.cos(k)*f*26;
      layer((1-f)*alpha,()=>{
        ellipse(u+dx,v+dy,.75+2*rnd(i),.75+2*rnd(i),i%3?white:blue);
        if(i%5===0)light(u+dx,v+dy,9*rnd(i+6),.24);
      });
    }
    for(let j=-1;j<=1;j++){
      c.beginPath();
      for(let i=0;i<=50;i++){
        const f=i/50,[u,v]=curve(t-f*len);
        c.lineTo(u+Math.sin(t*6+f*4+j)*f*32,v+Math.cos(t*6+f*4+j)*f*20);
      }
      c.lineWidth=j===0?2:1;
      layer(.47*alpha,()=>{c.strokeStyle=[pink,white,blue][j+1];c.stroke()});
    }
  }
  const waterY=653;
  function finger(t){
    const press=S(t,.81,1.42),lift=S(t,1.69,2.63),draw=bell(t,2.63,3.03);
    const flick=S(t,2.88,3.44);
    return [674-14*press+58*lift+12*draw-150*flick,
      532+129*press-281*lift+28*draw-292*flick,
      .036*press-.132*lift+.21*flick];
  }
  function scoop(t){
    const [x,y,angle]=finger(t);
    const gap=waterY-y;
    const radius=31*S(t,1.72,2.39);
    const dot=y+radius*.92;
    const hit=S(t,1.18,1.47);
    plate('water',1.07-.045*S(t,.93,3.4),[650,650]);
    function hand(){
      c.translate(x,y);c.rotate(angle);c.scale(.9,.9);
      c.drawImage(plates.hand,-331,-1190);
    }
    // Dim the mirrored hand with elevation above the water.
    layer(.2*unit(1-gap/270),()=>{
      c.translate(0,waterY*2);c.scale(1,-1);hand();
    });
    layer(1,()=>{
      c.beginPath();c.rect(0,0,1600,waterY);c.clip();hand();
    });
    if(gap>0 && t>1.7 && t<2.16){
      const width=(1-S(t,1.82,2.16))*20;
      const flow=c.createLinearGradient(x-width,dot,x+width,dot);
      flow.addColorStop(0,'#ffecd4');flow.addColorStop(.6,'#d894ff52');flow.addColorStop(1,'#dbfbff');
      c.beginPath();c.moveTo(x-radius*.66,dot);
      c.bezierCurveTo(x-width*.45,dot+gap*.6,x-width*.48,waterY-6,x-width*2,waterY);
      c.lineTo(x+width*2,waterY);
      c.bezierCurveTo(x+width*.6,waterY-6,x+width*.55,dot+gap*.6,x+radius*.66,dot);
      c.fillStyle=flow;c.fill();
    }
    const pulse=bell(t,1.23,2.47);
    glow(661,waterY,185,gold,pulse*.95,.3);
    glow(661,waterY,85,blue,pulse);
    rings(660,waterY,t-1.3);rings(684,waterY,t-2.11,.74);
    splash(660,waterY,t-1.3,.66);splash(684,waterY,t-2.11,.47);
    if(t>2.12 && t<2.51){
      const u=t-2.12;
      for(let i=0;i<4;i++){
        const sy=552+i*21+u*u*820;
        if(sy<waterY)pearl(684+i*4,sy,6-i,t,0);
      }
    }
    for(let i=0;i<21;i++){
      const z=rnd(i+7);
      const a=z*PI+t*5;
      const d=unit((t-1.28)/1.85);
      light(660+180*Math.cos(a)*z,waterY-(310+z*200)*d*z,7*z,.14,hit*(1-d));
    }
    glow(x,y,66,gold,.27+bell(t,2.36,3.29)*.9);
    pearl(x,dot,radius,t,.14+S(t,2.76,3.22));
    glow(x,dot,345,gold,1.03*S(t,2.94,3.205));
    petals(t,20,.72);
  }
  function soar(t){
    if(t<3.2){
      const [x,y]=finger(t);
      return [x,y+28.52];
    }
    const u=t-3.2;
    // Match the position and initial velocity of the fingertip in the cut.
    const [x,y]=finger(3.2);
    return [x-217*(1-Math.exp(-2.25*u))+72*u*u,
      y+28.52-164*(1-Math.exp(-4.6*u)) + 93*u*u];
  }
  function opening(t){
    if(t<.96){
      const q=Math.pow(ramp(t,.25,.96),2);
      plate('pond',1+.22*q,tip);
      glow(...tip,140,gold,q*.94);
      glow(...tip,220,gold,q*.88,.14);
      light(...tip,41*q,.07);
      petals(t,19,q*.7);
    }else if(t<3.2){
      scoop(t);
    }else if(t<5.10){
      const u=S(t,3.2,5.10);
      const [x,y]=soar(t);
      const k=1.14-u*.14;
      plate('look',k,[980,338]);
      const glimmer=bell(t,3.23,4.91);
      const ex=980+(1000-980)*k,ey=338+(321-338)*k;
      glow(ex,ey,40,gold,glimmer*.66);
      light(ex,ey,11*glimmer,.05);
      petals(t,26,.93);
      wake(soar,t,.51,78,unit(1.4-u));
      const rush=ramp(t,4.12,5.10);
      const r=31+S(t,3.2,4.29)*23+1220*rush**5;
      pearl(x,y,r,t,.7+u*.35);
      // The tiny reflection fills the lens, then resolves into the same
      // nebula and guide star that the site uses after playback.
      layer(S(t,4.19,4.93),()=>{
        c.beginPath();c.arc(x,y,r*(.94+.055*rush),0,tau);c.clip();
        const z=.17+1.71*rush**3;
        c.drawImage(plates.sky,x-sun[0]*z,y-sun[1]*z,1600*z,900*z);
      });
      glow(x,y,355,gold,.79*(1-S(t,3.2,3.46)));
      // Rim reflection on the water lens, kept narrow as it approaches.
      if(rush>.05)layer(S(rush,.06,.51),()=>{
        const edge=c.createRadialGradient(x,y,r*.76,x,y,r*1.15);
        edge.addColorStop(0,'#7eaadd00');edge.addColorStop(.43,'#b88fff38');
        edge.addColorStop(.6,'#ffe8c3ad');edge.addColorStop(1,'#fad9ff00');
        ellipse(x,y,r*1.16,r*1.16,edge);
        for(let i=0;i<83;i++){
          const a=t*.75+i*2.4;
          const q=r*(.9+rnd(i)*.24);
          light(x+q*Math.cos(a),y+q*Math.sin(a),rnd(i+44)*20,.15,.72);
        }
      });
      glow(x,y,1310,blue,.67*rush**5);
      light(x,y,77*rush,.22-.22*u);
    }else{
      const u=1-ramp(t,5.1,6.75);
      const [cx,cy]=soar(5.1);
      const x=lerp(sun[0],cx,u*u),y=lerp(sun[1],cy,u*u);
      c.drawImage(plates.sky,x-sun[0]*(1+.88*u*u),y-sun[1]*(1+.88*u*u),1600*(1+.88*u*u),900*(1+.88*u*u));
      stardust(t,Math.sin(u*PI*.87),x,y,1-u*u);
      glow(x,y,1820,blue,.67*u**9);
      glow(x,y,450,gold,.36*u);
      glow(x,y,166,gold,bell(t,5.6,6.7));
      light(x,y,91*bell(t,5.46,6.75),u*.18);
    }
  }
  function descent(t){
    const k=ramp(t,.42,2.19);
    return [sun[0]-294*k-93*Math.sin(k*PI),sun[1]-434*k+838*k*k];
  }
  function homecoming(t){
    const drift=S(t,.52,1.81);
    if(t<1.81)plate('sky',1+.54*S(t,0,1.7),sun);
    // Retain one bank and match the landing point to the reflection of the
    // index finger. The bright glint at contact is carried across the cut.
    const [x,y]=descent(t);
    const impact=2.19;
    const age=t-impact;
    if(age<.15){
      const zoom=1.03+.37*ramp(t,1.58,2.56)**2;
      plate('water',zoom,[600,812],drift);
    }else{
      plate('pond',1+.135*(1-S(age,.1,1.42)),tip);
    }
    stardust(t, .68*bell(t,.12,1.78),...sun,-.56*S(t,0,2),-1);
    const k=S(t,.22,.67);
    if(age<0){
      wake(descent,t,.44,74,k);
      pearl(x,y,26*k,t,.71);
      light(x,y,57*bell(t,.05,1.93),.12*t);
      glow(x,y,156,gold,k*.54);
      const strength=S(t,1.85,impact);
      glow(x,822,262,gold,strength,.16);
      glow(x,1644-y,101,blue,strength,.71);
    }
    const contact=bell(age,-.13,.49);
    glow(...tip,398,gold,contact*.81,.43);
    glow(...tip,543,pink,contact*.67,.12);
    glow(...tip,158,blue,contact);
    light(...tip,98*contact,.06);
    layer(1-S(age,.68,1.61),()=>{
      rings(...tip,age,1.03);splash(...tip,age,1.05);
    });
    // A few pink specks drift back down into the pond, never over her eyes.
    for(let i=1;i<=50;i++){
      const elapsed=age-rnd(i)*.12;
      if(elapsed<0)continue;
      const u=600+(rnd(i+364)-.5)*524*elapsed;
      const v=822-(60+rnd(i+22)*283)*elapsed+38*elapsed*elapsed;
      const alpha=bell(elapsed,0,1.47);
      glow(u,v,8+8*rnd(i+6),gold,.74*alpha);
      light(u,v,7*rnd(i+3),elapsed*.7,alpha);
    }
    petals(t,25,.69*bell(t,.62,3.78));
  }
  return (t,back=false,preview=false)=>{
    if(back)homecoming(t);else opening(t);
    return canvas.toDataURL(preview?'image/jpeg':'image/png',.94).split(',')[1];
  };
}
