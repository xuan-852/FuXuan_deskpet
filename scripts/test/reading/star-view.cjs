"use strict";
// Private Windows research entry. Only the fixed local Ollama service can
// propose scenes. Neither the question nor the model supplies executable code.
const fs = require("node:fs/promises");
const { spawn } = require("node:child_process");
const { randomUUID } = require("node:crypto");
const path = require("node:path");
const { setTimeout: delay } = require("node:timers/promises");
const base = "../../../code/desktop_unity/reading/starmaking/";
const { createStarMakingEngine } = require(base + "ollama_engine.cjs");
const { validateAndNormalizeScene } = require(base + "schema.cjs");
const scratch = "E:\\FuXuanLab\\scratch";

async function openStage(player, dir, seconds = 0) {
  if (process.platform !== "win32" || !Number.isInteger(seconds) ||
      (seconds !== 0 && (seconds < 10 || seconds > 120))) throw Error("MODE");
  for (const file of [scratch, player, dir]) {
    if (await fs.realpath(file) !== file || (file !== scratch && !file.startsWith(scratch+"\\")))
      throw Error("UNSAFE_STAGE");
  }
  const exe = path.join(player,"FuXuan.exe");
  await fs.access(exe);
  await fs.access(path.join(player,"Motion","sample","stance.json"));
  await fs.writeFile(path.join(dir,".test_mode"),"",{flag:"wx"});
  const env = { ...process.env };
  for (const key of Object.keys(env)) if (/^(FX_|FU_XUAN_|WEBVIEW2_|BRIDGE_TOKEN)/i.test(key)) delete env[key];
  Object.assign(env, { FU_XUAN_DATA:dir, FU_XUAN_NO_CLOUD:"1", TMP:dir, TEMP:dir,
    FX_READING_STAGE_DIR:dir, FX_READING_OWNER_PID:String(process.pid), FX_STARMAKING:"1",
    FX_R26_REVIEW:"1", FX_R26_EMPTY:"1", FX_R26_SEED:"6149", FX_COURTYARD:"0" });
  if (seconds) env.FX_R26_SECONDS = String(seconds);
  const p = spawn(exe,["--no-cloud","--ollama","-logFile",path.join(dir,"player.log")],
    { cwd:player, env, windowsHide:true, stdio:"ignore" });
  let failure;
  p.once("error", e => {failure=e;});
  p.unref();
  const state = async () => {
    if (failure) throw failure;
    const row = await fs.readFile(path.join(dir,"stage.txt"),"utf8").catch(() => "");
    const m = /^([0-9]+) ([0-9]+) ([0-9]+) ([A-Z0-9_]+)$/.exec(row);
    if (m) return { epoch:+m[1], seq:+m[2], revision:+m[3], status:m[4] };
  };
  for (let i=0;i<460;i++) {
    const s=await state();
    if (s?.status==="READY") return {dir,state};
    if (s?.status==="NO_SHADER") throw Error(s.status);
    await delay(80);
  }
  throw Error("STAGE_NOT_READY");
}

function connect({dir,state}, engine=createStarMakingEngine({compact:true})) {
  let seq=0, current, generation=0, retained, revision=0;
  let tail=Promise.resolve();
  const queue = fn => {
    const job=tail.then(fn);
    tail=job.catch(()=>{});
    return job;
  };
  function interrupt() { current?.abort(); return ++generation; }
  async function commit(scene,s,id) {
    if (id!==generation) throw Error("SUPERSEDED");
    const before=await state();
    if (!before || before.status==="BUSY" || before.epoch!==s.epoch ||
        (scene && before.revision!==s.revision)) throw Error("INTERRUPTED");
    seq=Math.max(seq,before.seq)+1;
    const msg=JSON.stringify({seq, epoch:s.epoch, stamp:Date.now(),basis:s.revision,
      clear:!scene, data:scene ? JSON.stringify(scene) : ""});
    if (Buffer.byteLength(msg)>65536) throw Error("QUOTA_EXCEEDED");
    const temp=path.join(dir,randomUUID()+".tmp");
    await fs.writeFile(temp,msg,{flag:"wx"});
    if (id!==generation) throw Error("SUPERSEDED");
    await fs.rename(temp,path.join(dir,"star.json"));
    for (let i=0;i<90;i++) {
      await delay(34);
      const ack=await state();
      if (!ack) continue;
      if (ack.epoch!==s.epoch || ack.status==="BUSY") throw Error("INTERRUPTED");
      if (ack.seq!==seq) continue;
      if (ack.status!==(scene ? "OK" : "CLEAR")) throw Error(ack.status);
      revision=ack.revision;
      retained=scene;
      return ack;
    }
    throw Error("STAGE_TIMEOUT");
  }
  return {
    async ask(question) {
      const id=interrupt();
      const ctrl=current=new AbortController();
      await tail;
      const s=await state();
      if (!s || s.status==="BUSY" || id!==generation) throw Error("INTERRUPTED");
      const prior=revision===s.revision && revision ? retained : null;
      const out=await engine.generateScene({requestId:randomUUID(), question, previousScene:prior,
        controlEpoch:s.epoch,signal:ctrl.signal});
      const scene=validateAndNormalizeScene(out.scene,{previousScene:prior});
      await queue(()=>commit(scene,s,id));
      return {...out,scene};
    },
    clear() {
      const id=interrupt();
      return queue(async()=>{const s=await state();if(!s)throw Error("NO_PLAYER");return commit(null,s,id);});
    },
    close(){interrupt();engine.dispose();}
  };
}

async function main() {
  const player=path.resolve(process.argv[2]||"Player");
  const now=new Date();
  const day=[now.getFullYear(),now.getMonth()+1,now.getDate()].map(n=>String(n).padStart(2,"0")).join("");
  const dir=await fs.mkdtemp(path.join(scratch,day+"-starmaking-"));
  await fs.writeFile(path.join(dir,"MANIFEST.json"),JSON.stringify({owner:"BlueLake",task:"SC01 trial",
    created:now.toISOString(),expires:new Date(+now+86400000).toISOString()}),{flag:"wx"});
  const app=connect(await openStage(player,dir));
  const rl=require("node:readline").createInterface({input:process.stdin,output:process.stdout});
  console.log("请描述想看的关系。可直接追问，/clear 撤收，/exit 退出。仅发送至本机 qwen3:8b。");
  rl.on("line", async line=>{
    const q=line.trim();
    if (!q) return;
    if (q==="/exit") return rl.close();
    try {
      if (q==="/clear") {await app.clear();console.log("已撤收");return;}
      const {scene}=await app.ask(q);
      console.log(scene.narration);
    } catch(e) {
      console.error("本次未能展示",String(e.code||e.message).replace(/[^A-Z_]/g,"").slice(0,40));
    }
  });
  rl.on("close",()=>app.close());
}
if(require.main===module) main().catch(e=>{console.error("无法启动隔离星图", e.code||e.message);process.exitCode=1;});
module.exports={openStage,connect};
