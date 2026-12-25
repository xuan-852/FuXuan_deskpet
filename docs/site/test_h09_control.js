// Post-hoc ablation. Preserve the album, completion rule, predictions,
// cost, novelty and physical checks. Remove only the value of a new contrast.
// Run our fixed local module in memory; never rewrite the frozen source.
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const H=require('./src/h09'),K=require('./src/h08core'),worlds=require('./data/h09_worlds.json');
const src=fs.readFileSync(require.resolve('./src/h09'),'utf8'),term='1.7*gaps.length';
assert.equal(src.split(term).length,2);
const scope={H08Core:K};
vm.runInNewContext(src.replace(term,'0'),scope);
const rows=[];
for(const w of worlds.filter(w=>w.split==='holdout'))for(const side of ['A','B']){
  for(const [name,api] of [['full',H],['novelty',scope.H09]]){
    const m=api.create(w,side);
    while(m.log.length<32&&api.runOne(m,w)){}
    const pairs=api.evidence(m.album);
    // Post-run oracle diagnostic only, never passed to either policy.
    const possible=w.T[m.now].flatMap((t,a)=>Object.keys(H.evidence([...m.album,t])).length===3?[a]:[]);
    rows.push({id:w.id,side,name,complete:Object.keys(pairs).length===3,possible,
               steps:m.log.length,album:m.album,active:!!api.choose(m)});
  }
}
const report=['full','novelty'].map(name=>{
  const rs=rows.filter(x=>x.name===name);
  return {name,completed:rs.filter(x=>x.complete).length,actions:rs.reduce((n,x)=>n+x.steps,0),
          couldFinishInOne:rs.filter(x=>!x.complete&&x.possible.length).length,
          active:rs.filter(x=>x.active).length};
});
console.log(JSON.stringify({report,rows},null,2));
