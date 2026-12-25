// H09. Only contact() may read a room's transition table.
;(function(root,K){
'use strict';
const vec=s=>[Math.floor(s/9),Math.floor(s/3)%3,s%3];
const sum=a=>a.reduce((x,y)=>x+y,0);
const fresh=()=>({cells:Array.from({length:4},()=>[0,0]),trace:0});
// H08-D M: predictive evidence over anonymous switches, no reward labels.
function observe(entries,[id,c,u,v]){
  for(const e of Object.values(entries))e.trace*=2**(-1/256);
  const e=entries[id]??=fresh(), x=e.cells[2*c+u],y=e.cells[2*c+1-u];
  e.trace+=Math.log2(((x[v]+1)/(sum(x)+2))/((x[v]+y[v]+1)/(sum(x)+sum(y)+2)));
  x[v]++;
}
function counts(xs){const c={};for(const x of xs)c[x]=(c[x]||0)+1;return c}
function mode(xs){
  const c=counts(xs);
  return +Object.keys(c).sort((a,b)=>c[b]-c[a]||a-b)[0];
}
function entropy(xs){
  return sum(Object.values(counts(xs)).map(n=>-n/xs.length*Math.log2(n/xs.length)));
}
// H08-G W2. Fit once per receipt, with deterministic backoff and ties.
function model(history){
  const exact=new Map(), rows=[[],[],[],[]];
  for(const [s,a,t] of history){
    const key=4*s+a;
    if(!exact.has(key))exact.set(key,[]);
    exact.get(key).push(t);
    const v=vec(s);
    rows[a].push([v,vec(t).map((x,i)=>(x+3-v[i])%3)]);
  }
  const fit=rows.map(rs=>[0,1,2].map(k=>{
    const ds=rs.map(r=>r[1][k]), H=entropy(ds);
    let gain=.05, single={};
    for(let j=0;j<3;j++){
      const groups={};
      rs.forEach(([v],i)=>(groups[v[j]]??=[]).push(ds[i]));
      const g=H-sum(Object.values(groups).map(xs=>xs.length/rs.length*entropy(xs)));
      if(g>gain+1e-12){gain=g;single={j,groups}}
    }
    return v=>{
      let n=1,d;
      for(const [i,j] of [[0,1],[0,2],[1,2]]){
        const xs=rs.filter(([w])=>v[i]===w[i]&&v[j]===w[j]).map(r=>r[1][k]);
        if(xs.length>n&&new Set(xs).size===1){n=xs.length;d=xs[0]}
      }
      return d??mode(single.groups?.[v[single.j]]??ds);
    };
  }));
  const memo=new Map();
  return (s,a)=>{
    const key=s*4+a;
    if(!memo.has(key)){
      const v=vec(s);
      memo.set(key,exact.has(key)?mode(exact.get(key)):!rows[a].length?s:
        sum(fit[a].map((f,i)=>[9,3,1][i]*((v[i]+f(v))%3))));
    }
    return memo.get(key);
  };
}
const spec={grid_size:7,walls:[],start:[3,3],max_steps:256,conditions:[],
  objects:[1,5].map((x,i)=>({pos:[x,3],id:'p'+i,color:'blue',mark:2}))};
function create(w,side='A'){
  const entries={};
  for(const row of [...w[side],...w.tail])observe(entries,row);
  return {id:w.id,side,ids:w.ids,entries,history:w.history.slice(),body:K.initState(spec),
    now:w.start,album:[w.start],log:[],pending:null,focus:null,epoch:0};
}
// One generic motive: seek evidence in which one dimension varies independently.
// Actual observations (including surprises) alone can fill gaps in the album.
function pairs(album,t){
  const out={};
  for(const s of album){
    const diff=vec(s).flatMap((x,i)=>x===vec(t)[i]?[]:[i]);
    if(diff.length===1)out[diff[0]]=[s,t];
  }
  return out;
}
function evidence(album){
  return Object.assign({},...album.map((t,i)=>pairs(album.slice(0,i),t)));
}
function choose(m){
  const known=evidence(m.album);
  if(Object.keys(known).length===3)return null;
  const predict=model(m.history), seen=new Set(m.album);
  let best=null;
  function search(s,path,states,cost,pos){
    for(let a=0;a<4;a++){
      const i=a>>1, to=spec.objects[i].pos;
      const route=K.bfsGridPath(spec,m.body.closedBarriers,pos,to);
      if(!route)continue;
      const t=predict(s,a);
      if(states.includes(t)||m.log.some(r=>r.before===s&&r.a===a&&r.after===s))continue;
      const affinity=.5+.5*Math.tanh(m.entries[m.ids[i]].trace/8);
      const effort=cost+.32+.035*route.length+.25*(1-affinity);
      const actions=path.concat(a);
      if(!seen.has(t)){
        const links=pairs(m.album,t);
        const gaps=Object.keys(links).filter(k=>!known[k]);
        const value=1.7*gaps.length+1.2/Math.sqrt(seen.size)+(m.focus===t?.25:0)-effort;
        if(value>0&&(!best||value>best.value+1e-10))
          best={goal:t,gaps,actions,value,a:actions[0],predicted:predict(m.now,actions[0])};
      }
      if(actions.length<3)search(t,actions,states.concat(t),effort,to);
    }
  }
  search(m.now,[],[m.now],0,m.body.pos);
  return best;
}
function start(m){
  if(m.pending)return m.pending;
  const plan=choose(m);
  if(!plan)return null;
  const route=K.bfsGridPath(spec,m.body.closedBarriers,m.body.pos,spec.objects[plan.a>>1].pos);
  m.focus=plan.goal;
  return m.pending={...plan,route,epoch:++m.epoch};
}
function interrupt(m){m.pending=null;m.epoch++}
function advance(m,w,epoch,miss=false){
  const p=m.pending;
  if(!p||epoch!==m.epoch||p.epoch!==epoch||w.id!==m.id)return 'stale';
  const obj='p'+(p.a>>1), value=p.a%2,cond=[{obj,attr:'mark',value}];
  const cmd=p.route[0]??('stamp:'+obj+':'+value);
  const gate=K.gateCheck(spec,m.body,cmd,cond,true);
  if(!gate.allow){interrupt(m);return gate.code}
  const r=K.stepEnv(spec,m.body,cmd,cond);
  if(r.outcome==='moved'){m.body=r.st;p.route.shift();return 'move'}
  if(r.outcome!=='changed'){interrupt(m);return r.outcome}
  m.body=r.st;
  m.body.attrs[2*(p.a>>1)+1]=2; // spring-return switch
  contact(m,w,p,miss);
  return 'contact';
}
function contact(m,w,p,miss){
  const before=m.now, after=miss?before:w.T[before][p.a];
  const row=[m.ids[p.a>>1],before%2,p.a%2,Number(before!==after)];
  observe(m.entries,row);
  m.history.push([before,p.a,after]);
  const fresh=!m.album.includes(after);
  if(fresh)m.album.push(after);
  m.log.push({before,after,a:p.a,goal:p.goal,predicted:p.predicted,fresh,miss});
  m.now=after;m.pending=null;
  if(m.album.includes(m.focus))m.focus=null;
}
function runOne(m,w,miss=false){
  const p=start(m);
  if(!p)return null;
  while(m.pending){
    const code=advance(m,w,p.epoch,miss);
    if(!['move','contact'].includes(code))throw Error(code);
  }
  return m.log.at(-1);
}
const api={create,choose,start,advance,interrupt,runOne,evidence,vec,model,observe};
if(typeof module!=='undefined'&&module.exports)module.exports=api;else root.H09=api;
})(globalThis,typeof module!=='undefined'&&module.exports?require('./h08core.js'):globalThis.H08Core);
