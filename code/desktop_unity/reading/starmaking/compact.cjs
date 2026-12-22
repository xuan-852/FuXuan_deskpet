"use strict";

const { StarMakingError, QUOTAS, ENUMS } = require("./schema.cjs");
function format(editing) {
  const text={type:"string"};
  const array=(items,minItems,maxItems)=>({type:"array",items,minItems,maxItems});
  const triple=array({type:"number"},3,3);
  const id={type:"string",pattern:"^[a-zA-Z0-9_-]{1,24}$"};
  const properties={id,...(editing?{op:{enum:["edit","remove","add"]}}:{}),label:text,form:{enum:ENUMS.FORMS},tone:{enum:ENUMS.TONES},
    pos:triple,size:{type:"number"},rotDeg:triple};
  const node={type:"object",properties,additionalProperties:false,
    required:editing?["id","op"]:["id","label","form","tone","pos","size"]};
  return {type:"object",additionalProperties:false,properties:{
    title:text,narration:text,
    nodes:array(node,editing?0:2,12),
    edges:array(array(text,3,3),0,20),focus:array(id,1,6)},
    required:editing?["narration","nodes","focus"]:["title","narration","nodes","edges","focus"]};
}
function reject(reason) { throw new StarMakingError("INVALID_MODEL_OUTPUT", reason); }
function fields(value, names) {
  if (!value || typeof value !== "object" || Array.isArray(value)) reject("Expected object");
  for (const k of Object.keys(value)) if (!names.includes(k))
    throw new StarMakingError("UNSAFE_PAYLOAD", "Only scene parameters are allowed");
}

function compactPrompt(question, previous) {
  const prior = previous ? {
    nodes:previous.nodes.map(n=>({id:n.id,label:n.label,form:n.form,tone:n.tone,pos:n.pos,size:n.scale[0]})),
    edges:previous.edges.map(e=>[e.from,e.to,e.relation])
  } : null;
  if (prior) return `你是符玄，负责在现有三维构造上做最小修改。你只输出差异指令，绝不重画整个场景。
现有状态（位置 x 正右 y 正上 z 正后，连线有方向）：
${JSON.stringify(prior)}
只输出 JSON，nodes 里只写确实要修改的物体，按原 id 寻址。删除物体只写 id 和 op="remove"，系统自动断开该点的所有连线。其它点或线不会变化。改变属性用 op="edit" 和要改变的属性，例如 size 是修改后的绝对直径。添加用 op="add" 并给全 label,form,tone,pos,size。颜色 gold 金、jade 青绿、violet 紫、ice 冰蓝、crimson 红、rose 粉、amber 橙。只在单独修改连线时提供 edges，每项[起点id,终点id,关系]，关系 flow/orbit/tension/hierarchy/split/barrier 或 remove。
格式 {"narration":"一句话描述效果","nodes":[{"id":"要改的物体id","op":"操作"}],"focus":["仍存在的主角id"]}。
用户要求：${JSON.stringify(question)}`;
  return `你是符玄。在一方三维星空里将用户的问题可视化。只输出一个紧凑JSON，不输出程序。让画面自己说明变化，不靠标注。
严格服从用户明确的数量、颜色、相对位置与连接方向。无需装饰节点，重复或对称物体可同形。若没有明确数量，选2至6个有意义的对象，安排纵深和空隙。
结构 {"title":"短标题","narration":"用一句话解释因果","nodes":[{"id":"a","label":"物体名","form":"形状","tone":"色名","pos":[x,y,z],"size":直径}],"edges":[["起点id","终点id","flow"]],"focus":["先看的id","再看的id"]}
形状用 core-star 四角星、orb 球、ring 圆环、prism 棱柱、polyhedron 多面体、disc 盘、arch 拱。色名严格为 gold 金、jade 青绿、violet 紫、ice 冰蓝、crimson 红、rose 粉、amber 橙。
坐标 x 从左到右 -0.8 到 0.8，y 下负上正 -0.62 到 0.62，z 近负远正 -0.55 到 0.55。普通直径 0.22 至 0.43，环 0.65。可选 rotDeg 为三轴角度数组。ID只用英文字母数字。至少两个物体。edges 仅在需要连线时填写，每条为三元数组，关系只能 flow/orbit/tension/hierarchy/split/barrier。无连线则 []。
这是首次构筑，所有物体需完整描述。
用户原话：${JSON.stringify(question)}`;
}

// Compile a bounded edit into an ordinary full scene. Omitted fields and
// unchanged nodes cannot drift just because a later turn used fewer tokens.
function expand(d, prev) {
  fields(d,["title","narration","nodes","edges","focus","remove","mutationSummary","disconnect"]);
  const edits=d.nodes ?? [], removed=d.remove ?? [];
  if (!Array.isArray(edits)||!Array.isArray(removed)||edits.length>QUOTAS.MAX_NODES||removed.length>QUOTAS.MAX_NODES)
    reject("Invalid edit count");
  const nodes=new Map((prev?.nodes??[]).map(n=>[n.id,{...n,op:"keep"}]));
  for (const id of removed) if (!nodes.delete(id)) reject("Unknown removal");
  const seen=new Set();
  for (const n of edits) {
    fields(n,["op","id","label","form","tone","pos","size","rotDeg"]);
    if (seen.has(n.id)||removed.includes(n.id)) reject("Ambiguous node");
    seen.add(n.id);
    const old=nodes.get(n.id);
    if(n.op==="remove"){
      if(!old)reject("Unknown removal");
      nodes.delete(n.id);
      continue;
    }
    if(n.op!=null && n.op!==(old?"edit":"add"))reject("Wrong edit type");
    const node=old?{...old,op:"morph"}:{
      id:n.id,op:"add",material:"starlight-solid",tier:"secondary",birthOrder:Math.min(3,nodes.size)
    };
    for(const k of ["label","form","tone","pos","rotDeg"]) if (Object.hasOwn(n,k))node[k]=n[k];
    if (n.size!=null) node.scale=Array.isArray(n.size)?n.size:[n.size,n.size,n.size];
    if (!old) {
      node.spinDegSec=[0,0,0];
      if (node.form==="ring") node.material="wire-filigree";
      // The local XZ face of a fresh flat mesh is edge-on to the stage camera.
      if (!n.rotDeg || (Array.isArray(n.rotDeg) && n.rotDeg.length===3 && n.rotDeg.every(v=>v===0))) {
        if (node.form==="ring") node.rotDeg=[75,0,0];
        if (node.form==="disc"||node.form==="lattice") node.rotDeg=[36,-14,8];
        if (node.form==="prism"||node.form==="polyhedron") node.rotDeg=[21,-24,8];
      }
    }
    nodes.set(n.id,node);
  }
  const list=[...nodes.values()];
  if (!list.length) reject("Empty scene");
  if(!list.some(n=>n.tier==="primary")) list[0].tier="primary";
  let edges=(prev?.edges??[]).filter(e=>nodes.has(e.from)&&nodes.has(e.to)).map(e=>({...e}));
  for(const pair of d.disconnect??[]){
    if(!Array.isArray(pair)||pair.length!==2)reject("Expected edge endpoints");
    edges=edges.filter(e=>e.from!==pair[0]||e.to!==pair[1]);
  }
  if (d.edges!==undefined) {
    if (!Array.isArray(d.edges)||d.edges.length>QUOTAS.MAX_EDGES) reject("Invalid edge count");
    for(const e of d.edges) {
      if (!Array.isArray(e)||e.length!==3) reject("Expected directed edge");
      const link=edges.find(link=>link.from===e[0]&&link.to===e[1]);
      if(e[2]==="remove" && prev) {
        if(link) edges=edges.filter(item=>item!==link);
        continue;
      }
      if(link){link.relation=e[2];continue;}
      let i=0;
      while(edges.some(link=>link.id==="edge"+i))i++;
      edges.push({id:"edge"+i,from:e[0],to:e[1],relation:e[2],weight:.86,arcLift:.06,pulseSpeed:.34});
    }
  }
  const focus=d.focus??list.slice(0,3).map(n=>n.id);
  if(!Array.isArray(focus)||focus.length===0||focus.length>QUOTAS.MAX_PHASES)reject("Invalid focus list");
  const phases=focus.map((id,i)=>{
    const node=nodes.get(id);
    if (!node) reject("Unknown focus");
    return {step:i+1,title:node.label,focusNodeIds:[id],durationSec:1.46,gestureHint:"reveal",
      highlightEdgeIds:edges.filter(e=>e.from===id).map(e=>e.id).slice(0,8)};
  });
  return {title:d.title??prev?.title,narration:d.narration,mutationSummary:d.mutationSummary??"",
    nodes:list,edges,phases};
}
module.exports={compactPrompt,expand,format};
