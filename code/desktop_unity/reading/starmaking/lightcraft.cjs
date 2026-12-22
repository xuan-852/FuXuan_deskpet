"use strict";
// Only dimensionless, bounded shape data crosses into Unity. No code, paths
// or model-proposed identifiers, and no dispatch on the subject of a question.
const {assertSafeString}=require("./schema.cjs");
const instruction="你是一个艺术家，帮我为用户描述的单一物体做一份迷你立体雕塑的构造方案。要根据实物在使用状态的典型轮廓来画，优先保证一眼认出，使用恰好能表达轮廓的少量部件。不要讲物理原理。请先判断它最底下接触地面的是一个小点、一个平面还是圆弧？按实物从下向上的顺序描述形状。物件由2到6个同轴积木垂直相接，宽处和细处要明显对比。只能用以下积木，倒锥(底部尖点上部宽)，正锥(上部尖)，圆盘(薄)，球，碗(下部圆上部宽)，半球盖，圆柱，收腰，圆台(下宽上窄)，倒圆台(上宽下窄)。每块的横向宽度和垂直高度是两个不同数字。最宽的一块宽100，杆件宽15左右，整个物品总高大约100。颜色用色相角。造型必须与用户的描述一致，严禁多余的基座。仅返回JSON如下：\n{\"名称\":\"实物名\",\"着地点\":\"点或面或圆弧\",\"顶部\":\"实际结构\",\"从底向顶\":[[\"部件名\",\"积木类型\",宽度整数,高度整数],...],\"主色\":0到359,\"辅色\":0到359,\"纵纹数\":0到10,\"倾角\":0到20}。用户：";
// Profile for each cross-section in its own local height and radius units.
const sweeps=new Map(Object.entries({
  "尖朝下的倒锥":[[0,0],[.09,.065],[.91,.96],[1,1]],
  "尖朝上的正锥":[[0,1],[.07,.98],[.91,.07],[1,0]],
  "圆盘":[[0,.88],[.16,.98],[.4,1],[.66,1],[1,.9]],
  "圆柱":[[0,.92],[.07,1],[.91,1],[1,.92]],
  "上小下大的圆台":[[0,1],[.12,.98],[1,.38]],
  "上大下小的倒圆台":[[0,.38],[.85,.91],[1,1]],
  "收腰":[[0,1],[.16,.65],[.36,.4],[.57,.35],[.83,.55],[1,.84]],
  "半球盖":[[0,1],[.31,.96],[.62,.81],[.83,.58],[.96,.29],[1,0]],
  "碗":[[0,.21],[.07,.44],[.22,.71],[.42,.88],[.75,.99],[1,1]],
  "球":Array.from({length:13},(_,i)=>[(1-Math.cos(Math.PI*i/12))*.5,Math.sin(Math.PI*i/12)])
}));
for(const [short,full] of [["倒锥","尖朝下的倒锥"],["正锥","尖朝上的正锥"],["圆台","上小下大的圆台"],
  ["倒圆台","上大下小的倒圆台"],["球体","球"],["腰","收腰"],["半球","半球盖"]])
  sweeps.set(short,sweeps.get(full));
function check(value,min,max){
  if(!Number.isInteger(value)||value<min||value>max)throw Error("INVALID_DIMENSION");
  return value;
}
function compile(raw){
  if(!raw||Object.keys(raw).some(k=>!["名称","着地点","顶部","从底向顶","主色","辅色","纵纹数","倾角"].includes(k))) throw Error("BAD_FIELDS");
  const pieces=raw["从底向顶"];
  if(!Array.isArray(pieces)||pieces.length<2||pieces.length>7)throw Error("PIECE_COUNT");
  let height=0,maxWidth=0,seed=11;
  for(const p of pieces){
    if(!Array.isArray(p)||p.length!==4||typeof p[0]!=="string"||!sweeps.has(p[1]))throw Error("UNKNOWN_SWEEP");
    height+=check(p[3],1,120);
    maxWidth=Math.max(maxWidth,check(p[2],1,180));
    seed=(seed*131+p[2]+p[3])%65521;
  }
  let base=0;
  const profile=[];
  const scale=1/(2*Math.max(maxWidth,height*.84));
  for(const [,kind,width,h] of pieces){
    for(const [y,r] of sweeps.get(kind)){
      profile.push((base+y*h)/height,Math.min(.5,r*width*scale));
    }
    base+=h;
  }
  return {profile,seed,facets:36,lobes:check(raw["纵纹数"],0,10),twist:12,lean:check(raw["倾角"],0,20),
    hue:check(raw["主色"],0,359),accent:check(raw["辅色"],0,359),force:6,friction:4};
}
async function request(question,signal,prompt,format,num_predict) {
  if(typeof question!=="string"||!question.trim()||question.length>420)throw Error("BAD_QUESTION");
  assertSafeString(question,"user question",420);
  const start=Date.now();
  const res=await fetch("http://127.0.0.1:11434/api/generate",{
    method:"POST",redirect:"error",headers:{"Content-Type":"application/json"},
    signal:AbortSignal.any([AbortSignal.timeout(35000),...(signal?[signal]:[])]),
    body:JSON.stringify({model:"qwen3:8b",think:false,stream:false,format,prompt:prompt+question,
      keep_alive:180,options:{temperature:0,num_ctx:3072,num_predict}})});
  if(!res.ok)throw Error("MODEL_UNAVAILABLE");
  const reply=await res.json();
  if(reply.model!=="qwen3:8b"||!reply.done||reply.done_reason!=="stop"||typeof reply.response!=="string"||
     reply.response.length>4096)throw Error("INCOMPLETE_MODEL_REPLY");
  return {value:JSON.parse(reply.response),elapsedMs:Date.now()-start};
}
async function generateShape(question,signal) {
  const {value,elapsedMs}=await request(question,signal,instruction,"json",750);
  return {shape:compile(value),elapsedMs};
}
const actions=["show","hold","touch","none"];
async function interpret(question,signal) {
  const schema={type:"object",properties:{action:{enum:actions}},required:["action"],additionalProperties:false};
  const {value,elapsedMs}=await request(question,signal,
    "你手上已有一件物品。只判断用户希望你对它做什么。要凑近观看、放大、托给观众看选 show；自己看、退回掌心、别碰或中止拨动选 hold；用手指拨、转动或推它选 touch；其余无关或不明确选 none。只返回一个 JSON action。用户说：",schema,24);
  if(!value || !actions.includes(value.action)||Object.keys(value).length!==1)throw Error("BAD_ACTION");
  return {action:value.action,elapsedMs};
}
module.exports={compile,generateShape,interpret};
