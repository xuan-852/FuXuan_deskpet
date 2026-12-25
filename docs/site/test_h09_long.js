// Follow-up only. Main H09 weights and inputs unchanged.
// Discard ONLY the comparison album after each receipt. Keep the learned
// transition model, Dot experience, position, and no-op avoidance intact.
const H=require('./src/h09'), worlds=require('./data/h09_worlds.json'),assert=require('node:assert/strict');
const rows=[];
for(const w of worlds.filter(w=>w.split==='holdout'))for(const side of ['A','B']){
  for(const retain of [true,false]){
    const m=H.create(w,side),book=[m.now],steps=[];
    let done=null,afterDone=0;
    for(let t=1;t<=32;t++){
      const r=H.runOne(m,w);
      if(!r)break;
      if(done)afterDone++;
      if(!book.includes(r.after))book.push(r.after);
      if(!done&&Object.keys(H.evidence(book)).length===3)done=t;
      steps.push([r.before,r.a,r.after]);
      if(!retain)m.album=[m.now];
    }
    assert.ok(m.body.stepIdx<256);
    rows.push({id:w.id,side,retain,done,afterDone,active:!!H.choose(m),
      repeated:steps.length-new Set(steps.map(x=>x.join(','))).size,steps});
  }
}
const report=[true,false].map(retain=>{
  const r=rows.filter(x=>x.retain===retain);
  const sum=f=>r.reduce((acc,x)=>acc+Number(f(x)),0);
  return {retain,runs:r.length,complete:sum(x=>!!x.done),active:sum(x=>x.active),
    total:sum(x=>x.steps.length),afterDone:sum(x=>x.afterDone),repeated:sum(x=>x.repeated)};
});
console.log(JSON.stringify({report,rows},null,2));
