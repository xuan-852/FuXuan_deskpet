// Offline previews in manual.html only. Production memories stay with the desktop client.
/* ROLE-PRECHECK-BEGIN */
const RolePackPrecheck = (() => {
  const CORE_BONES = [
    "Hips","Spine","Chest","Neck","Head","LeftShoulder","LeftUpperArm","LeftLowerArm","LeftHand",
    "LeftUpperLeg","LeftLowerLeg","LeftFoot","LeftToes","RightShoulder","RightUpperArm","RightLowerArm","RightHand",
    "RightUpperLeg","RightLowerLeg","RightFoot","RightToes"
  ];
  const CORE_SET = new Set(CORE_BONES);
  const PACK_ID_RE = /^[a-z0-9][a-z0-9_-]{1,31}$/;
  const SEMVER_RE = /^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$/;
  const CLIENT_VER_RE = /^[0-9]+\.[0-9]+\.[0-9]+$/;
  const HEX_COLOR_RE = /^#[0-9a-fA-F]{6}$/;
  const SHA256_RE = /^[a-f0-9]{64}$/;
  const SAFE_REL_RE = /^(?!\/)(?!\\)(?![A-Za-z]:)(?!.*\.\.)[A-Za-z0-9._/-]+$/;
  const SECRET_RES = [
    /sk-[A-Za-z0-9]{20,}/,
    /ghp_[A-Za-z0-9]{20,}/,
    /AIza[0-9A-Za-z_-]{20,}/,
    /Bearer\s+[A-Za-z0-9._-]{20,}/i,
    /x-bridge-token\s*[:=]\s*\S+/i
  ];
  const REQUIRED_SLOTS = ["neutral","happy","smile","blush","think","surprise","sad","sleepy","blink"];
  const ALLOWED_FORMATS = new Set(["vrm1","vrm0","fbx_humanoid","pmx_imported"]);
  const ALLOWED_PROVENANCE = new Set(["user_supplied_local_vrm_or_fbx","first_party_original","cleared_cc_by_4_0","template_placeholder"]);
  const ALLOWED_EXPR_BACKENDS = new Set(["vrm_expression","blendshape_map","hybrid"]);
  const ALLOWED_INTENTS = new Set(["plan","comfort","general","task"]);
  const ALLOWED_POLICIES = new Set(["isolate_by_role_id","migrate_legacy_root_for_fuxuan_only"]);
  const ALLOWED_CEREBELLUMS = new Set(["l2_arm41_v1","m4_matching","cfm_v1","g3_flat_v1"]);
  const EXPECTED_FILES = {petMemory:"pet_memory.json",personality:"pet_personality.json",motionMemory:"motion_memory.json",activityLog:"activity_log.jsonl"};

  const isNum = v => typeof v === "number" && Number.isFinite(v);
  const isPlainObj = v => v !== null && typeof v === "object" && !Array.isArray(v);
  function safeRel(val, field, errors){
    if(typeof val !== "string" || !val || val.length > 160 || !SAFE_REL_RE.test(val) || val.split("/").some(x => !x || x === "." || /\.$/.test(x))){
      errors.push(`${field}: invalid or unsafe relative path`);
      return false;
    }
    return true;
  }
  function checkSecret(text, field, errors){
    if(SECRET_RES.some(re => re.test(text))) errors.push(`${field}: potential secret/token pattern detected`);
  }
  function sameFileMap(a, b){
    if(!isPlainObj(a)) return false;
    const ka = Object.keys(a), kb = Object.keys(b);
    return ka.length === kb.length && kb.every(k => a[k] === b[k]);
  }
  async function sha256Hex(buf){
    const digest = await crypto.subtle.digest("SHA-256", buf);
    return Array.from(new Uint8Array(digest), b => b.toString(16).padStart(2, "0")).join("");
  }

  // Mirrors scripts/role_pack/validate_character_pack.py validate_manifest_dict + optional asset checks.
  // opts: { strictAssets?: boolean, files?: Map<string, {size:number, arrayBuffer:()=>Promise<ArrayBuffer>}> | null }
  async function validateRoleManifestLocal(data, opts = {}){
    const strictAssets = !!opts.strictAssets;
    const files = opts.files || null;
    const errors = [], warnings = [];
    if(!isPlainObj(data)){
      return {ok:false, packId:null, assetlessTemplate:true, errors:["root: manifest must be a JSON object"], warnings:[]};
    }
    const topRequired = ["schemaVersion","packId","displayName","packVersion","license","model","visual","expressions","persona","memory","capabilities"];
    const topOptional = new Set(["englishName","sourceWork","author"]);
    const missingTop = topRequired.filter(k => !(k in data)).sort();
    if(missingTop.length) errors.push(`root: missing required keys ${JSON.stringify(missingTop)}`);
    const extraTop = Object.keys(data).filter(k => !topRequired.includes(k) && !topOptional.has(k)).sort();
    if(extraTop.length) errors.push(`root: unexpected keys ${JSON.stringify(extraTop)}`);
    if(data.schemaVersion !== 1) errors.push(`schemaVersion: must be 1, got ${JSON.stringify(data.schemaVersion)}`);

    if(typeof data.displayName !== "string" || !data.displayName.trim() || data.displayName.length > 48)
      errors.push("displayName 应为 1 到 48 个字符的角色名");
    let packId = data.packId;
    if(typeof packId !== "string" || !PACK_ID_RE.test(packId)){ errors.push("packId: must match ^[a-z0-9][a-z0-9_-]{1,31}$"); packId = null; }
    if(typeof data.packVersion !== "string" || !SEMVER_RE.test(data.packVersion)) errors.push(`packVersion: invalid semver (${JSON.stringify(data.packVersion)})`);

    const lic = data.license;
    if(!isPlainObj(lic)) errors.push("license: must be an object");
    else{
      for(const k of ["spdx","redistributionAllowed","modelProvenance","noEmbeddedThirdPartyModel"]) if(!(k in lic)) errors.push(`license: missing required key '${k}'`);
      if(lic.noEmbeddedThirdPartyModel !== true) errors.push("license.noEmbeddedThirdPartyModel: must be true");
      if(typeof lic.redistributionAllowed !== "boolean") errors.push("license.redistributionAllowed: must be boolean");
      if(!ALLOWED_PROVENANCE.has(lic.modelProvenance)) errors.push(`license.modelProvenance: invalid value ${JSON.stringify(lic.modelProvenance)}`);
    }

    const model = data.model;
    let assetless = true, relPathOk = false, physOk = false, physPath = null, maxSizeMb = 80.0, sha = null;
    const checkAsset = async (relPath, field, expectedSha, maxMb) => {
      if(!files || !relPathOk && field === "model.relativePath") return;
      const entry = files.get(relPath);
      if(!entry){ errors.push(`${field}: required asset file missing ('${relPath}')`); return; }
      if(maxMb !== null && entry.size / (1024*1024) > maxMb){
        errors.push(`${field}: asset exceeds maxSizeMb (${(entry.size/(1024*1024)).toFixed(2)} MB > ${maxMb} MB)`);
        return;
      }
      if(typeof expectedSha === "string" && SHA256_RE.test(expectedSha)){
        const actual = await sha256Hex(await entry.arrayBuffer());
        if(actual !== expectedSha) errors.push(`${field}: sha256 mismatch (expected ${expectedSha.slice(0,12)}..., got ${actual.slice(0,12)}...)`);
      }
    };

    if(!isPlainObj(model)) errors.push("model: must be an object");
    else{
      if(!ALLOWED_FORMATS.has(model.format)) errors.push(`model.format: invalid value ${JSON.stringify(model.format)}`);
      if(typeof model.assetlessTemplate !== "boolean") errors.push("model.assetlessTemplate: must be boolean");
      else assetless = model.assetlessTemplate;
      relPathOk = safeRel(model.relativePath, "model.relativePath", errors);
      sha = model.sha256 ?? null;
      if(sha !== null && (typeof sha !== "string" || !SHA256_RE.test(sha))) errors.push("model.sha256: must be null or 64-char lowercase hex sha256");
      if((!assetless || strictAssets) && !sha) errors.push("model.sha256: required when assetlessTemplate is false or --strict-assets is set");
      maxSizeMb = model.maxSizeMb ?? 80.0;
      if(!isNum(maxSizeMb) || !(maxSizeMb >= 1 && maxSizeMb <= 250)){ errors.push("model.maxSizeMb: must be in [1, 250]"); maxSizeMb = 80.0; }
      physPath = model.physicsSpecPath ?? null;
      if(physPath !== null) physOk = safeRel(physPath, "model.physicsSpecPath", errors);
      if(!isNum(model.heightMeters) || !(model.heightMeters >= 0.9 && model.heightMeters <= 2.1)) errors.push(`model.heightMeters: must be in [0.9, 2.1], got ${JSON.stringify(model.heightMeters)}`);
      if(!isNum(model.soleLiftMeters) || !(model.soleLiftMeters >= -0.05 && model.soleLiftMeters <= 0.05)) errors.push(`model.soleLiftMeters: must be in [-0.05, 0.05], got ${JSON.stringify(model.soleLiftMeters)}`);
      const skel = model.skeleton;
      if(!isPlainObj(skel)) errors.push("model.skeleton: must be an object");
      else{
        if(skel.standard !== "humanoid-21-core") errors.push("model.skeleton.standard: must be 'humanoid-21-core'");
        const bones = skel.requiredBones;
        const validBones = Array.isArray(bones) && bones.length === 21 && bones.every(b => CORE_SET.has(b)) && new Set(bones).size === 21;
        if(!validBones){
          const missing = Array.isArray(bones) ? CORE_BONES.filter(b => !bones.includes(b)) : ["all"];
          errors.push(`model.skeleton.requiredBones: must contain exact 21 core bones (missing=${JSON.stringify(missing)})`);
        }
      }
      if(files && (!assetless || strictAssets)){
        if(relPathOk) await checkAsset(model.relativePath, "model.relativePath", sha, maxSizeMb);
        if(physPath !== null && physOk){
          // physicsSpecPath uses its own safety flag, not relPathOk
          const entry = files.get(physPath);
          if(!entry) errors.push(`model.physicsSpecPath: required asset file missing ('${physPath}')`);
          else if(entry.size/(1024*1024) > 10.0) errors.push("model.physicsSpecPath: asset exceeds maxSizeMb (10.0 MB)");
        }
      }else if(files && assetless && relPathOk){
        if(files.has(model.relativePath)) warnings.push(`model.relativePath: file exists on disk while assetlessTemplate=true (${model.relativePath})`);
      }
    }

    const vis = data.visual;
    if(!isPlainObj(vis)) errors.push("visual: must be an object");
    else{
      const bounds = {modelScale:[0.4,3.0],verticalOffset:[-400,400],cameraFov:[10,40],outlineWidthScale:[0.25,2.5],cameraLightBlend:[0,1],legHeightScale:[0.78,1.10],armIdleSpreadOffsetDeg:[-14,14]};
      for(const [k,[lo,hi]] of Object.entries(bounds)) if(!isNum(vis[k]) || !(vis[k] >= lo && vis[k] <= hi)) errors.push(`visual.${k}: must be in [${lo}, ${hi}]`);
      if(![1,2,4].includes(vis.msaaLevel)) errors.push("visual.msaaLevel: must be 1, 2, or 4");
      if(!Array.isArray(vis.headScale) || vis.headScale.length !== 3 || !vis.headScale.every(x => isNum(x) && x >= 0.85 && x <= 1.55)) errors.push("visual.headScale: must be 3 numbers in [0.85, 1.55]");
      const theme = vis.theme;
      if(!isPlainObj(theme)) errors.push("visual.theme: must be an object");
      else{
        for(const ck of ["accentHex","secondaryHex"]) if(typeof theme[ck] !== "string" || !HEX_COLOR_RE.test(theme[ck])) errors.push(`visual.theme.${ck}: invalid hex color`);
        if(typeof theme.defaultSkinId !== "string" || !theme.defaultSkinId) errors.push("visual.theme.defaultSkinId: required non-empty string");
        if(typeof theme.bubbleBadgeText !== "string" || !theme.bubbleBadgeText) errors.push("visual.theme.bubbleBadgeText: required non-empty string");
        if(theme.avatarPath !== null && theme.avatarPath !== undefined){
          const avOk = safeRel(theme.avatarPath, "visual.theme.avatarPath", errors);
          if(files && (!assetless || strictAssets) && avOk){
            const entry = files.get(theme.avatarPath);
            if(!entry) errors.push(`visual.theme.avatarPath: required asset file missing ('${theme.avatarPath}')`);
            else if(entry.size/(1024*1024) > 5.0) errors.push("visual.theme.avatarPath: asset exceeds maxSizeMb (5.0 MB)");
          }
        }
      }
    }

    const expr = data.expressions;
    if(!isPlainObj(expr)) errors.push("expressions: must be an object");
    else{
      if(!ALLOWED_EXPR_BACKENDS.has(expr.backend)) errors.push("expressions.backend: invalid value");
      if(!isPlainObj(expr.slots)) errors.push("expressions.slots: must be an object");
      else{
        const missing = REQUIRED_SLOTS.filter(s => !(s in expr.slots));
        if(missing.length) errors.push(`expressions.slots: missing required slots ${JSON.stringify(missing)}`);
      }
    }

    const persona = data.persona;
    if(!isPlainObj(persona)) errors.push("persona: must be an object");
    else{
      for(const [pk,minL,maxL] of [["corePrompt",20,1200],["postHistoryPrompt",20,800]]){
        const pv = persona[pk];
        if(typeof pv !== "string" || !(pv.length >= minL && pv.length <= maxL)) errors.push(`persona.${pk}: must be string with len in [${minL}, ${maxL}]`);
        else checkSecret(pv, `persona.${pk}`, errors);
      }
      for(const pk of ["cardVersion","selfPronoun","userAddress"]) if(typeof persona[pk] !== "string" || !persona[pk]) errors.push(`persona.${pk}: required non-empty string`);
      const examples = persona.examples;
      if(!Array.isArray(examples) || !(examples.length >= 2 && examples.length <= 12)) errors.push("persona.examples: must contain 2 to 12 dialogue examples");
      else examples.forEach((ex, idx) => {
        if(!isPlainObj(ex) || !ALLOWED_INTENTS.has(ex.intent)){ errors.push(`persona.examples[${idx}]: invalid intent`); return; }
        for(const fk of ["user","assistant"]){
          const fv = ex[fk];
          if(typeof fv !== "string" || fv.length < 2) errors.push(`persona.examples[${idx}].${fk}: required string`);
          else checkSecret(fv, `persona.examples[${idx}].${fk}`, errors);
        }
      });
      const lore = persona.lorebook;
      if(!Array.isArray(lore) || lore.length > 24) errors.push("persona.lorebook: must be array (<= 24 entries)");
      else lore.forEach((item, idx) => {
        if(!isPlainObj(item) || !Array.isArray(item.keywords) || !item.keywords.length) errors.push(`persona.lorebook[${idx}]: requires non-empty keywords list`);
        const entry = isPlainObj(item) ? item.entry : undefined;
        if(typeof entry !== "string" || entry.length < 8) errors.push(`persona.lorebook[${idx}].entry: must be string (>= 8 chars)`);
        else checkSecret(entry, `persona.lorebook[${idx}].entry`, errors);
      });
      const sb = persona.safetyBoundary;
      if(!isPlainObj(sb) || !["preserveFactualHonesty","forbidPromptLeakage","forbidFabricatedToolClaims"].every(k => sb[k] === true)) errors.push("persona.safetyBoundary: all three safety boundary flags must be true");
    }

    const mem = data.memory;
    if(!isPlainObj(mem)) errors.push("memory: must be an object");
    else{
      if(typeof mem.namespace !== "string" || !PACK_ID_RE.test(mem.namespace)) errors.push(`memory.namespace: invalid namespace`);
      else if(packId !== null && mem.namespace !== packId) errors.push(`memory.namespace must match packId (${packId}) for per-role isolation`);
      const rdir = mem.rootRelativeDir;
      if(safeRel(rdir, "memory.rootRelativeDir", errors) && packId !== null && rdir !== `characters/${packId}`) errors.push(`memory.rootRelativeDir must equal characters/${packId}`);
      if(!ALLOWED_POLICIES.has(mem.schemaMigrationPolicy)) errors.push(`memory.schemaMigrationPolicy: invalid value`);
      else if(mem.schemaMigrationPolicy === "migrate_legacy_root_for_fuxuan_only" && packId !== "fuxuan") errors.push("memory.schemaMigrationPolicy: legacy root migration is permitted for packId 'fuxuan' only");
      if(typeof mem.sharedUserFactsOptIn !== "boolean") errors.push("memory.sharedUserFactsOptIn: must be boolean");
      if(!sameFileMap(mem.files, EXPECTED_FILES)) errors.push("memory.files: must equal canonical file map");
    }

    const cap = data.capabilities;
    if(!isPlainObj(cap)) errors.push("capabilities: must be an object");
    else{
      if(!Array.isArray(cap.motionCerebellum) || !cap.motionCerebellum.length || !cap.motionCerebellum.every(x => ALLOWED_CEREBELLUMS.has(x))) errors.push("capabilities.motionCerebellum: must be non-empty subset of allowed cerebellums");
      if(typeof cap.supportsFestivalSkins !== "boolean") errors.push("capabilities.supportsFestivalSkins: must be boolean");
      if(typeof cap.minClientVersion !== "string" || !CLIENT_VER_RE.test(cap.minClientVersion)) errors.push("capabilities.minClientVersion: invalid semver");
    }

    return {ok: errors.length === 0, packId, assetlessTemplate: assetless, errors, warnings};
  }
  return {validateRoleManifestLocal};
})();
/* ROLE-PRECHECK-END */

(function mountRoles(){
  if(buildMode !== "release") return;
  const {templates, starterTemplate} = PAYLOAD.roles;
  const page = document.createElement("section");
  page.id = "page-roles";
  page.className = "page";
  page.hidden = true;
  document.querySelector(".site-main").insertBefore(page, $("site-footer"));
  const link = document.createElement("a");
  link.href = "#roles";
  link.id = "nav-roles";
  link.dataset.route = "roles";
  link.textContent = "角色";
  $("nav-library").after(link);
  const state = { id:"fuxuan", local:null, revision:0, sample:0 };
  const button = (parent, text, cls, click, id) => {
    const b = el(parent, "button", text, cls);
    b.type = "button";
    b.onclick = click;
    if(id) b.id = id;
    return b;
  };
  const title = el(page, "header", null, "rp-intro");
  el(title, "h1", "今夜，谁在池畔？");
  el(title, "span", "角色预览 · 仅在这本手册中切换");
  const scene = el(page, "div", null, "rp-scene");
  scene.setAttribute("role", "group");
  scene.setAttribute("aria-label", "选一个角色，读一读她的回话");
  const painting = el(scene, "img");
  painting.src = resolveImg("role-pond.webp");
  painting.alt = "";
  const switches = new Map();
  for(const [key, item] of Object.entries(templates)){
    const choice = button(scene, "", "rp-choice", () => choose(key));
    choice.dataset.pack = key;
    choice.setAttribute("aria-label", "预览" + item.displayName);
    const label = el(choice, "span");
    el(label, "strong", item.displayName);
    el(label, "small", item.englishName);
    switches.set(key, choice);
  }
  const local = button(page, "", "rp-local", () => choose("local"));
  local.hidden = true;
  switches.set("local", local);
  const dialogue = el(page, "article", null, "rp-dialogue");
  const sample = el(dialogue, "div", null, "rp-sample");
  sample.setAttribute("aria-live", "polite");
  sample.setAttribute("aria-atomic", "true");
  const another = button(dialogue, "再读一句", "rp-another", () => {
    state.sample = (state.sample + 1) % current().examples.length;
    renderSample();
  });
  const guide = el(page, "div", null, "rp-guide");
  const pack = el(guide, "details");
  el(pack, "summary", "模型与记忆");
  const info = el(pack, "div", null, "rp-inner");
  const lab = el(guide, "details");
  el(lab, "summary", "检查我的角色包");
  const contents = el(lab, "div", null, "rp-inner");
  el(contents, "p", "在本机打开角色包文件夹，核对模型与清单。也可以只选 character.json 看看格式。文件只在这页里读取。");
  const controls = el(contents, "div", null, "rp-controls");
  const inputs = [];
  for(const folder of [true, false]){
    const picker = el(controls, "input");
    picker.type = "file";
    picker.id = folder ? "rp-folder-input" : "rp-json-input";
    picker.hidden = true;
    if(folder) picker.setAttribute("webkitdirectory", "");
    else picker.accept = ".json,application/json";
    picker.onchange = () => {
      const files = Array.from(picker.files);
      picker.value = "";
      if(files.length) check(files, folder);
    };
    inputs.push(picker);
    button(controls, folder ? "选文件夹" : "选清单", "pill-btn", () => picker.click());
  }
  button(controls, "试一份示例", "rp-text", () => check([], false), "rp-demo-btn");
  const reset = button(controls, "清除本地预览", "rp-text", clear, "rp-clear-btn");
  reset.hidden = true;
  const report = el(contents, "div", null, "rp-report");
  report.id = "rp-report";
  report.setAttribute("role", "status");
  el(contents, "p", "这里只做初检。实际安装前，请用桌宠的本地导入工具复核来源、贴图和格式。单独的 PMX 文件需先准备成角色包。", "rp-small");

  function current(){ return state.id === "local" ? state.local : templates[state.id]; }
  function renderSample(){
    const {displayName, examples} = current();
    const line = examples[state.sample];
    sample.replaceChildren();
    el(sample, "p", "你说「" + line.user + "」");
    const reply = el(sample, "blockquote");
    el(reply, "b", displayName);
    el(reply, "span", line.assistant);
    if(!matchMedia("(prefers-reduced-motion: reduce)").matches)
      sample.animate([{opacity:.22, transform:"translateY(4px)"},{opacity:1, transform:"none"}], {duration:320});
  }
  function choose(id, writeHash = true){
    if(!Object.hasOwn(templates, id) && !(id === "local" && state.local)) id = "fuxuan";
    state.id = id;
    const item = current();
    state.sample = item.examples.length - 1;
    for(const [key, b] of switches) b.setAttribute("aria-pressed", String(key === id));
    scene.dataset.selected = id;
    if(writeHash){
      // Switching a sample must not trigger a second page entrance or store a local name in the URL.
      const hash = id === "firefly" ? "#roles:firefly" : "#roles";
      if(location.hash !== hash){
        try{ history.replaceState(null, "", hash); }
        catch{ location.hash = hash; }
      }
    }
    renderSample();
    info.replaceChildren();
    el(info, "p", id === "local" ? "本地预览 · " + item.displayName + "，清单格式为 " + item.format + "。页面不会安装这个包。" :
      item.displayName + "的示例来自角色模板，模板声明的模型格式为 " + item.format + "。手册不附带模型。");
    el(info, "p", "记忆按角色名下的独立目录保存。此包的目录为 characters/" + item.packId + "。" +
      (item.shared ? "清单请求共享用户事实，请在安装前确认。" : "此包默认不共享用户事实。"));
    el(info, "p", "本页只展示样例对话，不连接桌宠，也不会读写你的聊天与记忆。", "rp-small");
  }
  function clear(){
    ++state.revision;
    if(state.id === "local") choose("fuxuan");
    state.local = null;
    local.hidden = reset.hidden = true;
    local.textContent = "";
    for(const picker of inputs) picker.value = "";
    report.replaceChildren();
  }

  function readFolder(files){
    if(files.length > 4096) throw new Error("文件太多，请只选一个角色包目录。");
    const map = new Map(), seen = new Set();
    const root = files[0].webkitRelativePath.split("/")[0];
    for(const file of files){
      const path = file.webkitRelativePath;
      const parts = path.split("/");
      const rel = parts.slice(1).join("/");
      if(!root || parts[0] !== root || !rel || parts.some(p => p === "." || p === ".." || !p))
        throw new Error("请只选一个角色包根目录。");
      if(seen.has(rel.toLowerCase())) throw new Error("文件名有大小写冲突。");
      map.set(rel, file);
      seen.add(rel.toLowerCase());
    }
    if(!map.has("character.json") ||
       [...seen].filter(k => k === "character.json" || k.endsWith("/character.json")).length !== 1)
      throw new Error("请选择根目录里只有一份 character.json 的角色包。");
    return map;
  }
  async function check(files, folder){
    clear();
    const rev = state.revision;
    reset.hidden = false;
    report.textContent = "正在本机核对文件…";
    try{
      const index = folder ? readFolder(files) : null;
      const manifest = folder ? index.get("character.json") : files[0];
      let raw = starterTemplate;
      if(manifest){
        if(manifest.size > 1024 * 1024) throw new Error("角色清单超过 1 MiB，请确认所选文件。");
        const text = await manifest.text();
        if(rev !== state.revision) return;
        try{ raw = JSON.parse(text.replace(/^\uFEFF/, "")); }
        catch{ throw new Error("读不懂这份清单，请检查 JSON 格式。"); }
      }
      const result = await RolePackPrecheck.validateRoleManifestLocal(raw, {strictAssets:folder, files:index});
      if(rev !== state.revision) return;
      report.replaceChildren();
      const label = !manifest ? "示例" : folder ? "目录与模型校验" : "清单格式";
      report.dataset.ok = String(result.ok);
      el(report, "strong", label + (result.ok ? "通过初检" : "有 " + result.errors.length + " 项需要修改"));
      if(!folder) el(report, "p", "仅核对了清单字段，没有读取模型和贴图。");
      else if(result.ok) el(report, "p", "模型 SHA-256 一致。尚未打开模型、核对内部贴图或验证动作。");
      const messages = result.errors.concat(result.warnings);
      if(messages.length){
        const ul = el(report, "ul");
        for(const issue of messages.slice(0, 12)) el(ul, "li", issue.slice(0, 300));
        if(messages.length > 12) el(ul, "li", "其余信息可下载报告查看。");
      }
      if(result.ok){
        const record = {
          displayName:raw.displayName, packId:result.packId, format:raw.model.format,
          examples:raw.persona.examples.map(x => ({user:x.user.slice(0,240), assistant:x.assistant.slice(0,500)})),
          shared:raw.memory.sharedUserFactsOptIn
        };
        button(report, "读读" + record.displayName + "的回话", "pill-btn", () => {
          state.local = record;
          local.textContent = "本地 · " + record.displayName;
          local.hidden = false;
          choose("local");
          local.focus({preventScroll:true});
          dialogue.scrollIntoView({block:"center"});
        }, "rp-add-preview-btn");
      }
      button(report, "下载检查结果", "rp-text", () => {
        const payload = {scope:label, checkedAt:new Date().toISOString(), installed:false, result};
        const url = URL.createObjectURL(new Blob([JSON.stringify(payload,null,2)], {type:"application/json"}));
        const a = document.createElement("a");
        a.href = url;
        a.download = "role-check-" + (result.packId || "report") + ".json";
        a.click();
        setTimeout(() => URL.revokeObjectURL(url), 2000);
      }, "rp-dl-json-btn");
    }catch(err){
      if(rev !== state.revision) return;
      report.dataset.ok = "false";
      report.textContent = err instanceof Error && /[\u4e00-\u9fff]/.test(err.message)
        ? err.message : "未能读完文件，请重新选择，或在本机运行角色包校验。";
    }
  }
  function applyHash(){
    const hash = location.hash.slice(1);
    if(hash === "roles" || hash.startsWith("roles:")) choose(hash.slice(6), false);
  }
  window.addEventListener("hashchange", applyHash);
  choose("fuxuan", false);
  if(/^#roles(:|$)/.test(location.hash)){
    applyHash();
    route();
  }
})();
