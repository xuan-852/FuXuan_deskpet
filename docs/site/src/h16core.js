// The observer has no reference to the simulator. Inputs are low-resolution
// change notices, proprioception and paired measurements at ONE location.
function h16Observer() {
  const add = (a,b) => [a[0]+b[0],a[1]+b[1]];
  const sub = (a,b) => [a[0]-b[0],a[1]-b[1]];
  const mul = (a,k) => [a[0]*k,a[1]*k];
  const norm = a => Math.hypot(...a);
  const dot = (a,b) => a[0]*b[0]+a[1]*b[1];
  const zero = () => [0,0];
  const motions = Array.from({length:12},(_,i) =>
    [Math.cos(i*Math.PI/6),Math.sin(i*Math.PI/6)]);
  const bound = v => mul(v,1/Math.max(1,norm(v)));

  // Local forward model. dy = J du + unmodelled motion. Estimate the two
  // columns jointly, keeping uncertainty in the unobserved direction.
  class Track {
    constructor() {
      this.samples=[];
      this.state='unknown';
      this.lastMiss=null;
      this.recheck=0;
      this.resetFit();
    }
    resetFit() {
      this.jx=zero(); this.jy=zero();
      this.u00=this.u11=1; this.u01=this.coverage=0;
    }
    predict(du) { return add(mul(this.jx,du[0]),mul(this.jy,du[1])); }
    uncertainty([x,y]) { return this.u00*x*x+2*this.u01*x*y+this.u11*y*y; }
    fit() {
      let a=0,b=0,c=0,x=zero(),y=zero();
      for(const s of this.samples){
        const [p,q]=s.du;
        a+=p*p; b+=p*q; c+=q*q;
        x=add(x,mul(s.dy,p)); y=add(y,mul(s.dy,q));
      }
      this.coverage=(a+c-Math.hypot(a-c,2*b))/2;
      const ridge=.04;
      a+=ridge; c+=ridge;
      const det=a*c-b*b;
      this.jx=mul(sub(mul(x,c),mul(y,b)),1/det);
      this.jy=mul(sub(mul(y,a),mul(x,b)),1/det);
      // Use a broader prior for experiment design than for fitting.
      a+=.8; c+=.8;
      const den=a*c-b*b;
      this.u00=c/den; this.u01=-b/den; this.u11=a/den;
      const strength=Math.hypot(...this.jx,...this.jy);
      const recent=this.samples.slice(-3);
      const forecastError=recent.reduce((v,s)=>v+s.miss,0)/recent.length;
      const full=this.samples.length>=5 && this.coverage>.52;
      this.state='unknown';
      if(full && forecastError<3.4) {
        if(strength>5) this.state='responsive';
        if(strength<2.6) this.state='independent';
      }
    }
    record(du,dy) {
      const miss=norm(sub(dy,this.predict(du)));
      const conflict=this.coverage>.52 && this.samples.length>=4 && miss>4;
      if(conflict) {
        // A new observation is evidence AGAINST the old model. Do not learn
        // the unexplained jump as the new gain, or forget all other locations.
        this.lastMiss={du,dy,miss};
        this.samples=[];
        this.resetFit();
        this.state='unknown'; this.recheck=1;
      } else {
        this.samples.push({du,dy,miss});
        if(this.samples.length>18) this.samples.shift();
        this.fit();
        if(this.state!=='unknown') { this.recheck=0; this.lastMiss=null; }
      }
      return conflict;
    }
  }

  class Mind {
    constructor({anticipate=true,variation=null}={}) {
      this.tracks=[]; this.hand=zero(); this.traces=[]; this.previous=-1;
      this.anticipate=anticipate; this.executed=zero();
      this.variation=variation;
      this.done=new Set(); this.serial=0;
    }
    plan(hand,signals,still=[]) {
      this.hand=hand.slice();
      while(this.tracks.length<signals.length) this.tracks.push(new Track());
      let best=null;
      const options=[];
      const bid=(i,u,kind,value,src=null)=>{
        if(this.variation!=null && kind==='probe') options.push({i,u,value});
        if(best && value<=best.value+1e-8) return;
        const t=this.tracks[i];
        best={i,u,kind,value,src,prediction:t.predict(sub(u,hand)),
          prior:t.state,history:t.samples.length,challenge:!!(still[i]||t.recheck)};
      };
      for(let i=0;i<signals.length;i++) {
        const t=this.tracks[i], n=t.samples.length;
        // Repeatedly failing to fit is not a reason to investigate forever.
        if(t.unresolved>=24 && !still[i]) continue;
        // A movement in the periphery is less informative when it matches
        // what the last achieved displacement predicted. A later change
        // at rest is a different observation, never explained by that move.
        const expected=this.anticipate && t.state==='responsive' ?
          Math.min(1,norm(t.predict(this.executed))/16) : 0;
        const notice=Math.max(still[i]||0,signals[i]-expected);
        // With the actuator stationary even a one-cell change is an
        // independent reason to check this location once. It is not proof.
        if(t.recheck || still[i]>0 || notice>.5 || (t.state==='unknown' && n<14)) {
          // Pay for a move only when it can constrain a poorly observed axis.
          // Prefer continuing a useful investigation over changing targets.
          for(const u of motions) {
            const du=sub(u,hand);
            if(norm(du)<.35) continue;
            const info=Math.log1p(t.uncertainty(du));
            const retest=t.lastMiss ? Math.abs(dot(t.lastMiss.du,du))/(1+norm(t.lastMiss.du)) : 0;
            const value=.78+1.25*notice+.42*t.recheck+(this.previous===i?.46:0)
              +.33*info-.075*norm(du)+.36*retest;
            bid(i,u,'probe',value);
          }
        }
        if(t.state!=='responsive'||t.recheck||notice>.5) continue;
        // Propose effects taken from ACTUAL measurements elsewhere. The source
        // action is deliberately not replayed. Solve the current inverse model.
        for(const src of this.traces) {
          if(src.i===i||this.done.has(src.i+'>'+i)) continue;
          const {jx,jy}=t, [x,y]=src.dy, det=jx[0]*jy[1]-jx[1]*jy[0];
          if(Math.abs(det)<6) continue;
          const du=[(x*jy[1]-y*jy[0])/det,(y*jx[0]-x*jx[1])/det];
          const u=bound(add(hand,du)), step=sub(u,hand);
          const loss=norm(sub(t.predict(step),src.dy))/norm(src.dy);
          if(loss>.32 || norm(step)<.25) continue;
          const different=norm(sub(step,src.du))/(1+norm(src.du));
          const value=1.57-.68*loss+.14*different-.08*norm(step);
          bid(i,u,'echo',value,src);
        }
      }
      // During verification only, break the habit of issuing the same
      // predictable command. Keep the winning location, require comparable
      // information gain AND a distinguishable predicted consequence.
      // Private variation is independent of the world; planning twice with
      // the same evidence (e.g. a memory fork) must yield the same choice.
      if(this.variation!=null && best?.kind==='probe' && best.prior==='unknown') {
        const t=this.tracks[best.i];
        if(t.coverage>.52){
          const alternatives=options.filter(o=>o.i===best.i && o.value>=best.value-.09 &&
            norm(t.predict(sub(o.u,best.u)))>4);
          if(alternatives.length){
            let z=(this.variation+Math.imul(this.serial+1,2654435761))>>>0;
            z=Math.imul(z^(z>>>16),2246822507)>>>0;
            const chosen=alternatives[Math.floor(z/4294967296*alternatives.length)];
            best={...best,u:chosen.u,value:chosen.value,verify:true,
              prediction:t.predict(sub(chosen.u,hand))};
          }
        }
      }
      return best;
    }
    observe(plan,actual,before,after) {
      const delta=sub(actual,this.hand);
      this.hand=actual.slice(); this.executed=delta;
      const t=this.tracks[plan.i];
      const event={id:++this.serial,i:plan.i,plan,actual:actual.slice(),delta,
        seen:!!(before&&after),moved:norm(delta)>.08,prior:t.state,state:t.state};
      if(!event.seen || !event.moved) return event;
      this.previous=plan.i;
      const dy=sub(after,before);
      event.dy=dy;
      event.expected=t.predict(delta);
      event.error=norm(sub(event.expected,dy));
      event.conflict=t.record(delta,dy);
      t.unresolved=t.state==='unknown'?(t.unresolved||0)+1:0;
      event.state=t.state;
      if(event.conflict) {
        this.traces=this.traces.filter(v=>v.i!==plan.i);
        for(const key of this.done) if(key.split('>').map(Number).includes(plan.i)) this.done.delete(key);
      }
      if(plan.kind==='echo') {
        event.gap=norm(sub(plan.src.dy,dy));
        event.matched=event.gap<=Math.max(2,.25*norm(plan.src.dy));
        this.done.add(plan.src.i+'>'+plan.i);
      }
      // Retain one well-predicted, nontrivial effect per location. A failed
      // attempt, a guessed endpoint or an absent receipt cannot seed a goal.
      if(t.state==='responsive' && norm(dy)>=5 && event.error<3 &&
        !this.traces.some(v=>v.i===plan.i)) {
        this.traces.push({id:event.id,i:plan.i,dy,du:delta});
        event.discovered=true;
      }
      return event;
    }
  }
  return {Mind,Track};
}
if(typeof module==='object' && module.exports) module.exports=h16Observer();
