'use strict';
// Negative control: an independent environment replays every pixel of a
// previously successful run. No learnable rule in this file enters the site.
const {Mind}=require('./src/h16core.js');
const {aperture,centroid,Trial}=require('./src/h16world.js');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const {createHash}=require('node:crypto');
const digest=x=>createHash('sha256').update(fs.readFileSync(x)).digest('hex');
const seeds=Array.from({length:96},(_,i)=>16000103+1999*i);
function run(seed,tape,divert,pingPong=false,variation=null){
  const m=new Mind({variation}),frames=[],actions=[];
  let u=[0,0],cue=0,withdrawals=0;
  // One viewed patch, arbitrary 2D signed gain, exogenous drift. No hand
  // pixel in the image. After playback the independent source holds still.
  function see(k){
    const a=seed*.00171,r=9+seed%9;
    const end=tape?tape.length-1:0;
    const frame=pingPong?end-Math.abs(end-k%(2*end)):Math.min(end,k);
    const spot=tape?tape[frame]:[
      r*(Math.cos(a)*u[0]-Math.sin(a)*u[1])+3*Math.sin(a+k*.16),
      r*(Math.sin(a)*u[0]+Math.cos(a)*u[1])+3*Math.cos(a+k*.17)];
    frames.push(spot);
    return centroid(aperture(spot,3+seed%5));
  }
  let pixel=see(0);
  for(let k=1;k<=18;k++){
    const p=m.plan(u,[cue]);
    if(!p) break;
    // A partial execution on the third probe, not a new command or an
    // intentional decision by the observer. The same perturbation is applied
    // to the live and playback arms, neither gets the target or condition.
    u=(divert&&k===3)?p.u.map((v,i)=>(u[i]+v)/2):p.u.slice();
    const next=see(k);
    const result=m.observe(p,u,pixel,next);
    actions.push({asked:p.u,actual:u,seen:next,state:result.state});
    if(result.conflict) withdrawals++;
    cue=Math.min(1,Math.hypot(...result.dy)/16);
    pixel=next;
  }
  return {frames,actions,state:m.tracks[0].state,withdrawals};
}
const cases=seeds.map((seed,i)=>{
  const live=run(seed,null,false);
  const replay=run(seed,live.frames,false);
  assert.deepEqual(live,replay);
  const divertedLive=run(seed,null,true);
  const divertedReplay=run(seed,live.frames,true);
  // Check whether a stationary last frame gives the answer away.
  const continuousReplay=run(seed,live.frames,true,true);
  const variation=200000007+9137*i;
  const variedLive=run(seed,null,false,false,variation);
  const variedReplay=run(seed,live.frames,false,true,variation);
  const samePolicy=run(seed,variedLive.frames,false,true,variation);
  assert.deepEqual(variedLive,samePolicy);
  const otherPolicy=run(seed,variedLive.frames,false,true,variation+524287);
  assert.deepEqual(variedLive.actions.slice(0,2),live.actions.slice(0,2));
  assert.deepEqual(divertedLive.actions.slice(0,2),divertedReplay.actions.slice(0,2));
  return {seed,live:live.state,replay:replay.state,
    divertedLive:divertedLive.state,divertedReplay:divertedReplay.state,
    continuousReplay:continuousReplay.state,withdrawals:divertedReplay.withdrawals,
    variedLive:variedLive.state,variedReplay:variedReplay.state,
    samePolicy:samePolicy.state,otherPolicy:otherPolicy.state};
});
const report={};
for(const arm of ['live','replay','divertedLive','divertedReplay','continuousReplay',
                 'variedLive','variedReplay','samePolicy','otherPolicy']){
  const counts={unknown:0,responsive:0,independent:0};
  for(const row of cases)counts[row[arm]]++;
  report[arm]=counts;
}
// Run the real stage separately. Count marks on an old signal *ever*
// accepted as responsive as well as those still accepted on stopping.
const scenes=[];
for(let j=0;j<16;j++) for(const n of [3,5,7]){
  const seed=8061901+j*331;
  const key=5417+j*1031;
  for(const variation of [null,key]){
    let live;
    for(const mode of ['mixed','copy','recording']){
      const t=new Trial(n,seed,mode,variation),accepted=new Set(),steps=[];
      for(let k=0;k<24*n;k++){
        const e=t.step();
        if(!e)break;
        if(e.state==='responsive')accepted.add(e.i);
        steps.push([e.i,e.actual,e.dy,e.state]);
      }
      if(mode==='mixed')live=steps;
      if(mode==='copy'||(mode==='recording' && variation===null))assert.deepEqual(steps,live);
      const states=t.mind.tracks.map(x=>x.state);
      const correct=states.filter((v,i)=>v===(t.world.places[i].mechanism==='wind'?'independent':'responsive')).length;
      scenes.push({seed,n,mode,variation,ever:accepted.size,steps:steps.length,states,
        correct:mode==='mixed'?correct:null,final:states.filter(v=>v==='responsive').length,
        unknown:states.filter(v=>v==='unknown').length});
    }
  }
}
console.log(JSON.stringify({report,cases,scenes,hashes:[__filename,require.resolve('./src/h16core.js'),
  require.resolve('./src/h16world.js')].map(digest)}));
