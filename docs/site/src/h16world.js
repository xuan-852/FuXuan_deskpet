// Local optical bench. All privileged data is on this side of the boundary.
// Scene coordinates are screen pixels, hand commands live in the unit disk.
function h16Bench(Observer) {
  const size=97, mid=48;
  function rng(s) {
    return ()=>{ s=(Math.imul(1664525,s)+1013904223)>>>0; return s/4294967296; };
  }
  function centroid(pixels) {
    if(!pixels) return null;
    let x=0,y=0,total=0;
    for(let k=0;k<pixels.length;k++){
      const w=Math.max(0,pixels[k]-30);
      x+=w*(k%size); y+=w*Math.floor(k/size); total+=w;
    }
    return total>500 ? [x/total-mid,y/total-mid] : null;
  }
  // A single aperture samples the luminous material, not the decorative bezel,
  // the cursor, text or renderer. Subpixel falloff is quantised to 8 bits.
  function aperture([x,y],shape) {
    const p=new Uint8ClampedArray(size*size);
    for(let b=-9;b<=9;b++) for(let a=-9;a<=9;a++){
      const c=Math.round(x)+a,d=Math.round(y)+b;
      if(Math.max(Math.abs(c),Math.abs(d))>mid) continue;
      const u=c-x,v=d-y,r=Math.hypot(u,v);
      const radius=4.2+1.8*Math.cos(shape*Math.atan2(v,u));
      p[(mid+d)*size+mid+c]=255*Math.min(1,Math.max(0,radius+.5-r));
    }
    return p;
  }
  class World {
    constructor(n,seed,mode='mixed'){
      const roll=rng(seed);
      this.tick=0; this.hand=[0,0]; this.seed=seed; this.mode=mode;
      // Randomise the attachment independently of layout and ornament.
      const order=Array.from({length:n},(_,i)=>i);
      for(let i=n-1;i>0;i--){
        const k=Math.floor(roll()*(i+1)); [order[i],order[k]]=[order[k],order[i]];
      }
      this.places=order.map((rank,i)=>{
        const angle=roll()*Math.PI*2,angle2=angle+Math.PI*(roll()>.5?.5:-.5);
        const a=10+roll()*8,b=10+roll()*8;
        const linked=rank<Math.ceil(n*.6);
        return {x:105+i*790/(n-1),y:233+((i%2) ? -1 : 1)*(35+roll()*32),
          shape:3+Math.floor(roll()*5),phase:roll()*6,
          map:[Math.cos(angle)*a,Math.cos(angle2)*b,Math.sin(angle)*a,Math.sin(angle2)*b],
          mechanism: linked ? mode==='copy'?'copy':'direct':'wind',offset:[0,0]};
      });
    }
    position(i,hand=this.hand,t=this.tick){
      const p=this.places[i], [a,b,c,d]=p.map;
      if(p.mechanism==='recording'){
        const frames=this.tape, end=frames.length-1;
        const u=end-Math.abs(end-t%(2*end)), k=Math.floor(u);
        const f=frames[k][i],g=frames[Math.min(end,k+1)][i];
        return f.map((v,j)=>v+(g[j]-v)*(u-k)+p.offset[j]);
      }
      const amp=this.mode==='gust'?9:3.4;
      const x=p.offset[0]+amp*Math.sin(.19*t+p.phase);
      const y=p.offset[1]+amp*.87*Math.cos(.24*t+2*p.phase);
      // Copy uses the same response law via an outside follower. It is
      // deliberately observationally equivalent even under active tests.
      if(p.mechanism==='wind') return [x,y];
      const [u,v]=hand;
      return [x+a*u+b*v,y+c*u+d*v];
    }
    read(i) { return aperture(this.position(i),this.places[i].shape); }
    peripheral(){
      // Each coarse receptor integrates a blurred glow in 5px cells. Only
      // the displacement of its brightest cell is used by the sensor.
      return this.places.map((_,i)=>{
        const [x,y]=this.position(i);
        const light=new Uint8Array(19*19);
        for(let dy=-9;dy<=9;dy++) for(let dx=-9;dx<=9;dx++){
          const r2=(dx*5-x)**2+(dy*5-y)**2;
          light[(dy+9)*19+dx+9]=Math.round(255*Math.exp(-r2/42));
        }
        return light;
      });
    }
    disturb(i){
      const p=this.places[i];
      p.mechanism=p.mechanism==='wind'?(this.mode==='copy'?'copy':'direct'):'wind';
      p.offset=[p.offset[0]>0?-9:9,p.offset[1]>0?-7:7];
    }
  }

  class Trial {
    constructor(n,seed,mode,variation=null) {
      this.mind=new Observer.Mind({variation});
      this.world=new World(n,seed,mode);
      if(mode==='recording'){
        // A closed recording of a previous regular trial. The current
        // actuator CANNOT affect this array. Reverse at the ends, no freeze.
        const old=new Trial(n,seed,'mixed');
        const snapshot=()=>old.world.places.map((_,i)=>old.world.position(i));
        this.world.tape=[snapshot()];
        for(let k=0;k<24*n&&old.step();k++) this.world.tape.push(snapshot());
        for(const p of this.world.places) p.mechanism='recording';
      }
      this.blocked=false; this.covered=false;
      this.signals=this.world.places.map(()=>0);
      this.still=this.signals.slice();
      this.last=null; this.log=[]; this.pending=null;
      this.base=this.coarse();
    }
    coarse(){
      return this.world.peripheral().map(p=>{
        let k=0;
        for(let j=1;j<p.length;j++) if(p[j]>p[k]) k=j;
        return [k%19,Math.floor(k/19)];
      });
    }
    notice(){
      if(this.covered) return;
      const now=this.coarse();
      for(let i=0;i<now.length;i++){
        const d=Math.hypot(now[i][0]-this.base[i][0],now[i][1]-this.base[i][1]);
        this.still[i]=Math.max(this.still[i],Math.min(1,d*5/16));
      }
      this.base=now;
    }
    disturb(i){
      this.world.disturb(i);
      this.notice();
    }
    start(){
      if(this.pending) return this.pending;
      this.notice();
      const w=this.world,m=this.mind;
      const plan=m.plan(w.hand,this.signals,this.still);
      if(!plan) return null;
      // Shadow choice holds the hand, visual context and all fitted models
      // fixed. Only remove the source observation from possible goals.
      let shadow=null;
      if(plan.src) {
        const traces=m.traces;
        try {
          m.traces=traces.filter(t=>t!==plan.src);
          shadow=m.plan(w.hand,this.signals,this.still);
        } finally { m.traces=traces; }
      }
      this.pending={plan,shadow,hand:w.hand.slice(),old:w.places.map((_,i)=>w.position(i)),
        pixels:this.covered?null:w.read(plan.i),blind:this.covered,stalled:this.blocked};
      return this.pending;
    }
    finish() {
      const turn=this.pending;
      if(!turn) return null;
      const {plan}=turn,w=this.world;
      w.hand=(this.blocked||turn.stalled?turn.hand:plan.u).slice();
      w.tick++;
      const sensor=(this.covered||turn.blind)?null:w.read(plan.i);
      const first=centroid(turn.pixels), last=centroid(sensor);
      const e=this.mind.observe(plan,w.hand,first,last);
      if(e.seen&&e.moved) this.still[plan.i]=0;
      if(!this.covered) {
        const now=this.coarse();
        if(e.seen) this.signals=now.map(([x,y],i)=>Math.min(1,Math.hypot(x-this.base[i][0],y-this.base[i][1])*5/16));
        this.base=now;
      } else this.signals.fill(0);
      this.log.push({...e,shadow:turn.shadow});
      if(this.log.length>100) this.log.shift();
      this.last={...e,sensor,first,last,shadow:turn.shadow};
      this.pending=null;
      return this.last;
    }
    step() { return this.start()?this.finish():null; }
  }
  return {World,Trial,centroid,aperture,size};
}
if(typeof module==='object' && module.exports) module.exports=h16Bench(require('./h16core.js'));
