"use strict";
// Local IN03 trial. Run after extracting the private Player and reading assets together.
const { spawn, execFile } = require("node:child_process");
const fs = require("node:fs/promises");
const path = require("node:path");
const { randomUUID } = require("node:crypto");
const { promisify } = require("node:util");
const { setTimeout: pause } = require("node:timers/promises");
const { launch, bindSession } = require("./preview.cjs");
const { createReadingModel } = require("../../../code/desktop_unity/reading/ollama/index.cjs");
const { createReadingHandler } = require("../../../code/desktop_unity/reading/transport/index.cjs");

const playerDir = path.resolve(__dirname, "../../../Player");
const root = "E:\\FuXuanLab\\scratch";
const check = process.argv.includes("--check");
const has = flag => process.argv.includes(flag);
const entry = path.join(playerDir, "FuXuan.exe");
const pwsh = path.join(process.env.SystemRoot, "System32/WindowsPowerShell/v1.0/powershell.exe");

// Only the isolated WebView, verified by exact child ID and session path.
async function closeReader(dir, child) {
  if (child.exitCode !== null) return;
  const cmd = "$w=Get-Process -Id $env:OWN_WEB -ErrorAction SilentlyContinue; " +
    "if ($w -and $w.Path.StartsWith($env:OWN_PROFILE+'\\',[StringComparison]::OrdinalIgnoreCase)) { [void]$w.CloseMainWindow() }";
  await promisify(execFile)(pwsh, ["-NoProfile", "-NonInteractive", "-Command", cmd],
    { env: { ...process.env, OWN_WEB: String(child.pid), OWN_PROFILE: dir }, windowsHide: true, timeout: 10000 });
}

async function main() {
  if (process.platform !== "win32" || await fs.realpath(root) !== root ||
      await fs.realpath(playerDir) !== playerDir || Number(process.versions.node.split(".")[0]) < 22)
    throw Error("Local Windows layout required");
  await fs.access(entry);
  await fs.access(path.join(playerDir, "DesktopPet.exe"));
  const now = new Date();
  const day = [now.getFullYear(), now.getMonth()+1, now.getDate()].map(v => String(v).padStart(2,"0")).join("");
  const parent = check && process.env.QA && path.dirname(process.env.QA) === root ? process.env.QA : root;
  const dir = await fs.mkdtemp(path.join(parent, day + "-reading-trial-"));
  if (await fs.realpath(dir) !== dir || !dir.startsWith(root + "\\")) throw Error("Invalid isolated account");
  await fs.writeFile(path.join(dir,"MANIFEST.json"), JSON.stringify({
    owner: "BlueLake", task: "IN03 local trial", created: now.toISOString(),
    expires: new Date(+now+86400000).toISOString()
  }), { flag: "wx" });
  await fs.writeFile(path.join(dir, ".test_mode"), "", { flag: "wx" });
  for (const k of Object.keys(process.env)) if (/^(FX_|FU_XUAN_|WEBVIEW2_|BRIDGE_TOKEN)/i.test(k)) delete process.env[k];
  Object.assign(process.env, { FU_XUAN_DATA: dir, FU_XUAN_NO_CLOUD: "1", TMP: dir, TEMP: dir,
    FX_READING_STAGE_DIR: dir, FX_READING_BLIND: has("--blind") ? "1" : "0",
    FX_READING_GAZE_ONLY: has("--gaze") ? "1" : "0", FX_READING_RIGHT: has("--right") ? "1" : "0",
    FX_R26_REVIEW: "1", FX_R26_EMPTY: "1", FX_R26_SEED: "6149", FX_R27_GEOMETRY: "0", FX_COURTYARD: "0" });
  const session = bindSession(createReadingHandler, createReadingModel());
  const web = await launch({ dir, token: randomUUID(), dispatch: session.dispatch, width: 920, height: 718 });
  const player = spawn(entry, ["--no-cloud","--ollama","-logFile",path.join(dir,"player.log")],
    { cwd:playerDir, windowsHide:true, stdio:"ignore",
      env:{ ...process.env, FX_READING_OWNER_PID: String(web.child.pid) } });
  // QuietStart can detach normally as soon as Unity owns the window.
  const bootError = new Promise(resolve => {
    player.once("error", () => resolve("failed"));
    player.once("exit", code => { if (code !== 0) resolve("failed"); });
  });
  const reader = web.closed.then(() => "reader", () => "failed");
  let interrupt;
  const stop = new Promise(resolve => { interrupt = () => resolve("stop"); });
  process.once("SIGINT", interrupt);
  try {
    console.log("共读已启动。关掉阅读窗或在这里按 Ctrl+C 退出。");
    const end = await Promise.race([bootError, reader, stop, ...(check ? [pause(19000,"check",{ref:false})] : [])]);
    console.log("Session end", end);
    if (end === "failed" || (check && end !== "check")) process.exitCode = 1;
  } finally {
    session.dispose();
    await closeReader(dir,web.child);
    await reader;
    process.off("SIGINT",interrupt);
  }
}
main().catch(() => { console.error("共读试用无法启动或退出，请检查本机依赖与解压目录。"); process.exitCode = 1; });
