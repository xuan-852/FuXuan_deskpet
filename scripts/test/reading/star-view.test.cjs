"use strict";
const { test } = require("node:test");
const assert = require("node:assert/strict");
const { connect } = require("./star-view.cjs");
const { expand } = require("../../../code/desktop_unity/reading/starmaking/compact.cjs");
const { summarizePreviousScene } = require("../../../code/desktop_unity/reading/starmaking/ollama_engine.cjs");
const { validateAndNormalizeScene } = require("../../../code/desktop_unity/reading/starmaking/schema.cjs");
const scene = {
  title:"试验", narration:"相邻",
  nodes:["a","b"].map((id,i)=>({id,label:id,op:"add",tone:"gold",form:"orb",
    tier:i?"secondary":"primary",material:"prism-glass",pos:[i*.5,0,0],scale:[.1,.1,.1]})),
  edges:[], phases:[{title:"起",focusNodeIds:["a"]}]
};
const state = () => ({epoch:1,status:"READY",revision:0,seq:0});
test("an older response cannot pass to the Player after its control epoch changes",async()=>{
  let epoch=1;
  const app=connect({state:async()=>({...state(),epoch})},{
    async generateScene(){epoch++;return {scene};}
  });
  await assert.rejects(app.ask("先看一眼"),/INTERRUPTED/);
});
test("closing the session suppresses a late model even when it ignores abort",async()=>{
  let app;
  app=connect({state},{
    async generateScene(){app.close();return {scene};},dispose(){}
  });
  await assert.rejects(app.ask("改一下"),/SUPERSEDED/);
});
test("revalidate the payload even for a trusted model client",async()=>{
  const app=connect({state},{async generateScene(){return {scene:{...scene,script:"unsupported"}};}});
  await assert.rejects(app.ask("无效数据"),{code:"UNSAFE_PAYLOAD"});
});
test("do not begin a new generation during a user takeover",async()=>{
  const app=connect({state:async()=>({...state(),status:"BUSY"})},{});
  await assert.rejects(app.ask("等待"),/INTERRUPTED/);
});
test("edit snapshots preserve geometry and only discard incident edges",()=>{
  function step(change,prev=null){
    const previousScene=summarizePreviousScene(prev);
    return validateAndNormalizeScene(expand(change,previousScene),{previousScene});
  }
  const start=step({title:"三点",narration:"连接",focus:["b"],
    nodes:["a","b","c"].map((id,i)=>({id,label:id,form:"orb",tone:"gold",pos:[(i-1)*.5,0,.1],size:.22})),
    edges:[["a","b","flow"],["a","c","flow"]]});
  const before=summarizePreviousScene(start);
  expand({nodes:[],edges:[["a","b","tension"]],focus:["a"]},before);
  assert.equal(before.edges[0].relation,"flow");
  const result=step({nodes:[{op:"remove",id:"b"}],narration:"删去中间",focus:["a"]},start);
  const third=step({nodes:[{op:"edit",id:"c",tone:"ice"}],narration:"变色",focus:["c"]},result);
  const snapshot=summarizePreviousScene(third);
  assert.deepEqual(snapshot.edges,[before.edges[1]]);
  assert.deepEqual(snapshot.nodes,[before.nodes[0],{...before.nodes[2],tone:"ice"}]);
});
test("arbitrary instructions and duplicate targets cannot enter an edit",()=>{
  for(const key of ["__proto__","src","script"]){
    assert.throws(()=>expand({nodes:[{id:"a",[key]:"bad"}]},scene),{code:"UNSAFE_PAYLOAD"});
  }
  assert.throws(()=>expand({nodes:[{id:"a",op:"remove"},{id:"a",op:"edit"}]},scene),/Ambiguous node/);
});
test("a new face-on ring stays legible even with a zero rotation placeholder",()=>{
  const add={id:"c",label:"环",op:"add",form:"ring",tone:"ice",size:.6,pos:[0,0,.25]};
  const angle=rotDeg=>expand({nodes:[{...add,rotDeg}],focus:["c"]},scene).nodes.at(-1).rotDeg;
  assert.deepEqual(angle([0,0,0]),[75,0,0]);
  assert.deepEqual(angle([53,3,0]),[53,3,0]);
});
