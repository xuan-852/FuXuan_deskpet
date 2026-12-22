"use strict";
const {test}=require("node:test");
const assert=require("node:assert/strict");
const {compile}=require("../../../code/desktop_unity/reading/starmaking/lightcraft.cjs");
const {connect}=require("./star-view.cjs");
const sample={"名称":"甲","着地点":"点","顶部":"下一个截面","从底向顶":[["底","倒锥",40,30],["上","球",55,85]],
  "主色":266,"辅色":45,"纵纹数":6,"倾角":0};
test("geometry ignores the title and all part labels",()=>{
  const body=compile(sample);
  const piece=sample.从底向顶.map(([, ...rest])=>["不同的名字",...rest]);
  assert.deepEqual(body,compile({...sample,名称:"乙",从底向顶:piece}));
  assert.equal(body.profile[0],0);
  assert.equal(body.profile.at(-2),1);
  for(let i=0;i<body.profile.length;i+=2) {
    assert.ok(Number.isFinite(body.profile[i])&&body.profile[i]>=(i?body.profile[i-2]:0));
    assert.ok(body.profile[i+1]>=0&&body.profile[i+1]<=.5);
  }
});
test("a different section changes the shape even under the same title",()=>{
  const next=structuredClone(sample);
  next.从底向顶[1][1]="收腰";
  assert.notDeepEqual(compile(next).profile,compile(sample).profile);
});
test("reject arbitrary payloads, excessive or non-finite geometry before delivery",()=>{
  for (const p of [{script:"blocked"},{主色:NaN},{纵纹数:999},{倾角:null},
    {从底向顶:new Array(25).fill(sample.从底向顶[0])},
    {从底向顶:[["A","URL",45,55],sample.从底向顶[1]]},
    {从底向顶:[sample.从底向顶[1],["B","圆盘",-1,90]]}])
      assert.throws(()=>compile({...sample,...p}));
});
test("actions require both a live craft and a valid owner revision",async()=>{
  const app=connect({craft:true,state:async()=>({epoch:1,status:"READY",revision:0,seq:0})});
  assert.throws(()=>app.act("jump"),/UNKNOWN_ACTION/);
  await assert.rejects(app.act("touch"),/NO_OBJECT/);
  app.close();
});
