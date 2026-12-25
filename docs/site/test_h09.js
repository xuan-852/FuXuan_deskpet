// node docs/site/test_h09.js [dev|main|holdout] [optional H08 parity reference]
const H=require('./src/h09'), assert=require('node:assert/strict');
const worlds=require('./data/h09_worlds.json');
const clone=x=>JSON.parse(JSON.stringify(x));
const pick=m=>{const p=H.choose(m);return p?[p.goal,p.a]:[null,null]};
if(process.argv[3]){
  const ref=require(process.argv[3]);
  for(const w of worlds){
    const p=H.model(w.history);
    for(let k=0;k<108;k++)assert.equal(p(k>>2,k%4),ref[w.id].pred[k]);
    for(const side of ['A','B']){
      const m=H.create(w,side);
      for(const id of w.ids)assert.ok(Math.abs(m.entries[id].trace-ref[w.id][side][id])<1e-9);
    }
  }
}
const rows=[];
for(const w of worlds.filter(w=>w.split===process.argv[2])){
  for(const side of ['A','B']){
    const m=H.create(w,side);
    const base=pick(m),other=pick(H.create(w,side==='A'?'B':'A'));
    const check=clone(m),p=H.start(check);
    if(p){
      const old=p.epoch;
      assert.equal(H.advance(check,w,old),'move');
      H.interrupt(check);
      assert.equal(H.advance(check,w,old),'stale');
      assert.equal(check.log.length,0);
      const q=H.start(check);q.route=[];
      assert.equal(H.advance(check,w,q.epoch),'precondition_not_on_cell');
      assert.equal(check.now,m.now);
    }
    const branches=[];
    while(H.start(m)){
      assert.ok(m.log.length<32,'loop '+w.id);
      const miss=clone(m),sham=clone(m),pre=clone(m);
      const r=H.runOne(m,w);
      assert.equal(r.after,w.T[r.before][r.a]);
      H.runOne(miss,w,true);H.runOne(sham,w);
      assert.deepEqual(sham,m);
      const full=pick(m);
      assert.deepEqual(full,pick(sham));
      // Same current observation, position, learned model, traces, goal & cost.
      // Keep just the current plate. Distinguish change of target vs stop.
      const forget=clone(m);forget.album=[m.now];
      const noUpdate=clone(m);noUpdate.entries=pre.entries;noUpdate.history=pre.history;
      const dotFrozen=clone(m);dotFrozen.entries=pre.entries;
      // Remove only the immediately previous view, for an equal-length control
      // compare permuting the exact same plates below.
      const minus=clone(m);minus.album=minus.album.filter(x=>x!==r.before||x===m.now);
      const alternate=clone(m),older=m.album.find(x=>x!==r.before&&x!==m.now);
      alternate.album=alternate.album.filter(x=>x!==older);
      const perm=clone(m);perm.album.reverse();assert.deepEqual(full,pick(perm));
      branches.push({...r,full,miss:pick(miss),forget:pick(forget),minus:pick(minus),matched:older!=null&&r.before!==r.after?pick(alternate):null,
        noUpdate:pick(noUpdate),dotFrozen:pick(dotFrozen)});
    }
    const end=clone(m);
    for(let i=0;i<10;i++)assert.equal(H.start(m),null);
    assert.deepEqual(m,end);
    rows.push({id:w.id,side,base,other,branches,album:m.album,pairs:H.evidence(m.album)});
  }
}
assert.ok(rows.length);
const br=rows.flatMap(r=>r.branches),count=(xs,f)=>xs.filter(f).length;
function compare(xs,k){
  const active=xs.filter(r=>r.full[0]!=null&&r[k][0]!=null);
  return [xs.length,active.length,...[0,1].map(i=>count(active,r=>r.full[i]!==r[k][i])),
    count(xs,r=>(r.full[0]==null)!==(r[k][0]==null))];
}
const success=br.filter(r=>r.goal===r.after&&r.before!==r.after);
const report={runs:rows.length,initialShift:count(rows,r=>r.base[1]!==r.other[1])/2,
 complete:count(rows,r=>Object.keys(r.pairs).length===3),maxSteps:Math.max(...rows.map(r=>r.branches.length)),
 repeats:count(br,r=>!r.fresh),unchanged:count(br,r=>r.before===r.after),
 repeatedEdge:rows.reduce((n,r)=>n+r.branches.length-new Set(r.branches.map(b=>b.before*4+b.a)).size,0),
 metrics:['eligible','bothActive','goalDiff','actionDiff','stopDiff'],
 sameSize:compare(success.filter(r=>r.matched).map(r=>({...r,full:r.matched})),'minus'),successVsMiss:compare(success,'miss'),successVsMinus:compare(success,'minus'),
 changedVsMiss:compare(br.filter(r=>r.before!==r.after),'miss'),
 forget:compare(br,'forget'),minus:compare(br,'minus'),noUpdate:compare(br,'noUpdate'),dotFrozen:compare(br,'dotFrozen')};
console.log(JSON.stringify({report,rows},null,2));
