(() => {
  "use strict";

  const THEMES = [
    {
      id: "starlight",
      group: "base",
      name: "星夜琉璃",
      desc: "默认深色 · 靛紫轻玻璃配哑光鎏金",
      swatch: "linear-gradient(135deg, #131830, #0b0d19)",
      dots: ["#9b82d6", "#dfc794"],
      motif: "astrolabe",
    },
    {
      id: "moonpaper",
      group: "base",
      name: "月白宣纸",
      desc: "清雅浅色 · 温润宣纸配烟紫古金",
      swatch: "linear-gradient(135deg, #f8f6f2, #ebe6ef)",
      dots: ["#735a99", "#a68545"],
      motif: "astrolabe",
    },
    {
      id: "cn_new_year",
      group: "festival",
      name: "新春 · 朱砂鎏金",
      desc: "农历新春 · 暗漆朱砂配克制暖金",
      swatch: "linear-gradient(135deg, #2b1015, #14080b)",
      dots: ["#d45d4e", "#ebd094"],
      motif: "lattice",
    },
    {
      id: "lantern_festival",
      group: "festival",
      name: "元宵 · 绯霞暖玉",
      desc: "上元灯夕 · 梅暮绯霞配顶角暖晕",
      swatch: "linear-gradient(135deg, #2a1523, #140b12)",
      dots: ["#d97672", "#f2ca88"],
      motif: "lantern",
    },
    {
      id: "dragon_boat",
      group: "festival",
      name: "端午 · 天青竹影",
      desc: "端阳清夏 · 宋瓷天青配竹影素金",
      swatch: "linear-gradient(135deg, #122726, #0a1314)",
      dots: ["#63ab96", "#d8c88c"],
      motif: "bamboo",
    },
    {
      id: "qixi",
      group: "festival",
      name: "七夕 · 银汉星河",
      desc: "乞巧星桥 · 清靛星河配极细银轨",
      swatch: "linear-gradient(135deg, #131d3d, #090d1e)",
      dots: ["#9a8ef2", "#7eb2f2"],
      motif: "stararc",
    },
    {
      id: "mid_autumn",
      group: "festival",
      name: "中秋 · 月魄桂华",
      desc: "清秋望月 · 冷月青灰配桂华淡金",
      swatch: "linear-gradient(135deg, #182034, #0b0f1a)",
      dots: ["#cfb472", "#edd394"],
      motif: "moon",
    },
  ];

  const MOTIFS = {
    astrolabe: `<svg viewBox="0 0 200 200" fill="none" stroke="currentColor" stroke-width="1">
      <circle cx="135" cy="65" r="56" stroke-dasharray="3 5" />
      <circle cx="135" cy="65" r="38" />
      <circle cx="135" cy="65" r="14" stroke-opacity="0.7" />
      <path d="M135 2v24M135 104v24M72 65h24M174 65h24" stroke-opacity="0.6" />
      <path d="M96 26l14 14M160 90l14 14M174 26l-14 14M110 90l-14 14" stroke-opacity="0.45" />
    </svg>`,
    lattice: `<svg viewBox="0 0 200 200" fill="none" stroke="currentColor" stroke-width="1.1">
      <rect x="86" y="18" width="96" height="96" rx="10" stroke-opacity="0.55" />
      <rect x="102" y="34" width="64" height="64" rx="6" transform="rotate(45 134 66)" />
      <circle cx="134" cy="66" r="18" stroke-dasharray="2 4" />
      <circle cx="134" cy="66" r="4" fill="currentColor" />
    </svg>`,
    lantern: `<svg viewBox="0 0 200 200" fill="none" stroke="currentColor" stroke-width="1.1">
      <line x1="142" y1="0" x2="142" y2="26" />
      <rect x="130" y="26" width="24" height="6" rx="2" />
      <ellipse cx="142" cy="68" rx="34" ry="38" />
      <ellipse cx="142" cy="68" rx="16" ry="38" stroke-opacity="0.65" />
      <rect x="131" y="106" width="22" height="6" rx="2" />
      <path d="M142 112v28M136 112v20M148 112v20" stroke-opacity="0.6" />
    </svg>`,
    bamboo: `<svg viewBox="0 0 200 200" fill="none" stroke="currentColor" stroke-width="1.15" stroke-linecap="round">
      <path d="M158 188C152 130 156 76 168 12" />
      <path d="M151 124h14M154 72h14" stroke-opacity="0.7" />
      <path d="M156 96C130 88 114 70 100 50C122 56 142 74 156 96Z" stroke-opacity="0.85" />
      <path d="M161 56C138 42 126 24 118 8C138 18 152 34 161 56Z" stroke-opacity="0.7" />
      <path d="M153 136C124 134 102 124 84 108C108 110 132 120 153 136Z" stroke-opacity="0.6" />
    </svg>`,
    stararc: `<svg viewBox="0 0 200 200" fill="none" stroke="currentColor" stroke-width="1">
      <path d="M40 16C92 48 144 76 196 124" stroke-dasharray="2 5" />
      <path d="M64 4C116 38 156 68 198 104" stroke-opacity="0.55" />
      <circle cx="118" cy="54" r="2.6" fill="currentColor" />
      <circle cx="152" cy="78" r="2" fill="currentColor" />
      <circle cx="88" cy="36" r="1.6" fill="currentColor" />
      <path d="M144 30l3 8 8 3-8 3-3 8-3-8-8-3 8-3z" stroke-opacity="0.85" />
    </svg>`,
    moon: `<svg viewBox="0 0 200 200" fill="none" stroke="currentColor" stroke-width="1.15">
      <path d="M152 24a42 42 0 1 0 24 68 33 33 0 1 1-24-68Z" />
      <path d="M72 98c14-8 32-8 46 0 10 6 24 6 34 0" stroke-opacity="0.65" stroke-linecap="round" />
      <path d="M96 116c12-6 26-6 38 0" stroke-opacity="0.45" stroke-linecap="round" />
    </svg>`,
  };

  const PIXEL_STICKERS = [
    { mood: "smug", caption: "尽在掌握", sub: "像素符玄 · 笃定" },
    { mood: "insight", caption: "法眼洞察", sub: "像素符玄 · 推演" },
    { mood: "nod", caption: "本座准了", sub: "像素符玄 · 颔首" },
    { mood: "calm", caption: "稍安勿躁", sub: "像素符玄 · 从容" },
  ];

  const state = {
    theme: "starlight",
    autoHoliday: true,
    ambientMotion: true,
    view: "chat",
    stickerIdx: 0,
    ambient: null,
    turns: [],
    messages: [],
    tasks: [],
    memoriesCount: null,
    activeTurn: null,
    stream: null,
    bridgeStatus: "offline",
    approval: null,
    activeCharacterId: "fuxuan",
    characterEpoch: 0,
    activeCharacter: {
      packId: "fuxuan",
      displayName: "符玄",
      assetlessTemplate: true,
      theme: { accentHex: "#8b5cf6", secondaryHex: "#f472b6", defaultSkinId: "starlight", avatarPath: null, bubbleBadgeText: "太卜司" },
      persona: { cardVersion: "fu_card_v2", selfPronoun: "本座", userAddress: "你" },
    },
    characters: [],
  };

  // Accurate Gregorian date windows (MM-DD inclusive) for Chinese traditional lunar festivals (2025–2028)
  const LUNAR_FESTIVAL_WINDOWS = {
    2025: [
      ["01-26", "02-09", "cn_new_year"],
      ["02-10", "02-15", "lantern_festival"],
      ["05-28", "06-03", "dragon_boat"],
      ["08-26", "08-31", "qixi"],
      ["10-03", "10-09", "mid_autumn"],
    ],
    2026: [
      ["02-14", "02-28", "cn_new_year"],
      ["03-01", "03-06", "lantern_festival"],
      ["06-16", "06-22", "dragon_boat"],
      ["08-16", "08-22", "qixi"],
      ["09-22", "09-28", "mid_autumn"],
    ],
    2027: [
      ["02-03", "02-17", "cn_new_year"],
      ["02-18", "02-23", "lantern_festival"],
      ["06-06", "06-12", "dragon_boat"],
      ["08-05", "08-11", "qixi"],
      ["09-12", "09-18", "mid_autumn"],
    ],
    2028: [
      ["01-23", "02-06", "cn_new_year"],
      ["02-07", "02-12", "lantern_festival"],
      ["05-25", "05-31", "dragon_boat"],
      ["08-23", "08-29", "qixi"],
      ["09-30", "10-06", "mid_autumn"],
    ],
  };

  function postNative(action) {
    window.chrome?.webview?.postMessage(action);
  }

  function resolveAutoHoliday(now = new Date()) {
    const year = now.getFullYear();
    const mm = String(now.getMonth() + 1).padStart(2, "0");
    const dd = String(now.getDate()).padStart(2, "0");
    const md = `${mm}-${dd}`;
    const windows = LUNAR_FESTIVAL_WINDOWS[year];
    if (windows) {
      for (const [start, end, themeId] of windows) {
        if (md >= start && md <= end) return themeId;
      }
    }
    return "starlight";
  }

  function applyTheme(themeId, persist = true) {
    const found = THEMES.find((t) => t.id === themeId) || THEMES[0];
    state.theme = found.id;
    document.documentElement.setAttribute("data-theme", found.id);
    document.getElementById("theme-pill-label").textContent = found.name;
    document.getElementById("sidebar-theme-name").textContent = found.name;
    document.getElementById("corner-motif").innerHTML = MOTIFS[found.motif] || MOTIFS.astrolabe;

    document.querySelectorAll(".skin-card").forEach((el) => {
      el.classList.toggle("active", el.dataset.themeId === found.id);
    });

    if (state.ambient) {
      state.ambient.setTheme(found.id);
    }

    if (persist) {
      try {
        localStorage.setItem("fuxuan_ui_theme", found.id);
      } catch (_) {}
    }
  }

  function switchView(viewId) {
    state.view = viewId;
    document.querySelectorAll(".view-panel").forEach((p) => {
      p.classList.toggle("active", p.id === `view-${viewId}`);
    });
    document.querySelectorAll(".nav-item").forEach((n) => {
      n.classList.toggle("active", n.dataset.view === viewId);
    });
    if (viewId === "memory") void refreshMemory();
    if (viewId === "report") {
      updateReportOverview();
      if (state.memoriesCount === null && location.protocol === "http:") {
        void api("/v1/memory").then((res) => {
          state.memoriesCount = Array.isArray(res.entries) ? res.entries.length : 0;
          updateReportOverview();
        }).catch(() => {});
      }
    }
  }

  function escapeHtml(raw) {
    return String(raw)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function formatInlineMarkdown(escapedLine) {
    const inlineCodes = [];
    const withTokens = escapedLine.replace(/`([^`\n]+)`/g, (_, code) => {
      const idx = inlineCodes.length;
      inlineCodes.push(`<code>${code}</code>`);
      return `\u0000IC${idx}\u0000`;
    });
    const styled = withTokens
      .replace(/\*\*(.+?)\*\*/g, "<strong>$1</strong>")
      .replace(/(^|[^*])\*([^*\n]+)\*(?!\*)/g, "$1<em>$2</em>");
    return styled.replace(/\u0000IC(\d+)\u0000/g, (_, idx) => inlineCodes[Number(idx)] || "");
  }

  function formatLiteMarkdown(text) {
    const normalized = String(text || "").replace(/\r\n?/g, "\n");
    const codeBlocks = [];
    const stripped = normalized.replace(/```([A-Za-z0-9_+#.-]*)\n?([\s\S]*?)```/g, (_, lang, code) => {
      const idx = codeBlocks.length;
      const safeLang = escapeHtml((lang || "text").trim() || "text");
      const safeCode = escapeHtml(code.replace(/\n$/, ""));
      codeBlocks.push(
        `<div class="md-pre"><div class="md-code-header"><span>${safeLang}</span>` +
        `<button type="button" class="md-copy-btn">复制</button></div>` +
        `<pre><code>${safeCode}</code></pre></div>`
      );
      return `\n\u0000CB${idx}\u0000\n`;
    });

    const lines = stripped.split("\n");
    const out = [];
    let listTag = null;

    const closeList = () => {
      if (listTag) {
        out.push(`</${listTag}>`);
        listTag = null;
      }
    };

    for (let i = 0; i < lines.length; i++) {
      const rawLine = lines[i];
      const blockMatch = rawLine.match(/^\u0000CB(\d+)\u0000$/);
      if (blockMatch) {
        closeList();
        out.push(codeBlocks[Number(blockMatch[1])] || "");
        continue;
      }

      const ulMatch = rawLine.match(/^\s*[-*•]\s+(.+)$/);
      if (ulMatch) {
        if (listTag !== "ul") {
          closeList();
          listTag = "ul";
          out.push("<ul>");
        }
        out.push(`<li>${formatInlineMarkdown(escapeHtml(ulMatch[1]))}</li>`);
        continue;
      }

      const olMatch = rawLine.match(/^\s*\d+[.)]\s+(.+)$/);
      if (olMatch) {
        if (listTag !== "ol") {
          closeList();
          listTag = "ol";
          out.push("<ol>");
        }
        out.push(`<li>${formatInlineMarkdown(escapeHtml(olMatch[1]))}</li>`);
        continue;
      }

      closeList();

      const headingMatch = rawLine.match(/^#{1,3}\s+(.+)$/);
      if (headingMatch) {
        out.push(`<div class="md-h">${formatInlineMarkdown(escapeHtml(headingMatch[1]))}</div>`);
        continue;
      }

      const quoteMatch = rawLine.match(/^>\s?(.*)$/);
      if (quoteMatch) {
        out.push(`<blockquote>${formatInlineMarkdown(escapeHtml(quoteMatch[1]))}</blockquote>`);
        continue;
      }

      const formatted = formatInlineMarkdown(escapeHtml(rawLine));
      if (out.length > 0) {
        const prev = out[out.length - 1];
        const prevIsBlock = /<\/(ul|ol|blockquote|div)>$/.test(prev);
        if (!prevIsBlock) out.push("<br />");
      }
      if (formatted || out.length === 0) out.push(formatted);
    }

    closeList();
    return out.join("");
  }

  async function copyToClipboard(text, btn) {
    try {
      if (navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(text);
      } else {
        throw new Error("fallback");
      }
    } catch (_) {
      const helper = document.createElement("textarea");
      helper.value = text;
      helper.style.position = "fixed";
      helper.style.opacity = "0";
      document.body.appendChild(helper);
      helper.select();
      try { document.execCommand("copy"); } catch (__) {}
      helper.remove();
    }
    if (btn) {
      const orig = btn.dataset.origLabel || btn.textContent;
      btn.dataset.origLabel = orig;
      btn.textContent = "已复制";
      btn.classList.add("copied");
      clearTimeout(btn._copyTimer);
      btn._copyTimer = setTimeout(() => {
        btn.textContent = orig;
        btn.classList.remove("copied");
      }, 1400);
    }
  }

  function getRoleAvatarSrc(role) {
    const r = role || state.activeCharacter;
    if (r?.theme?.avatarPath && r.packId) {
      return `/v1/characters/${encodeURIComponent(r.packId)}/avatar`;
    }
    if (!r || r.packId === "fuxuan") {
      return "./assets/fuxuan_avatar.png";
    }
    const accent = (r.theme?.accentHex || "#14b8a6").replace(/[^#0-9a-fA-F]/g, "");
    const secondary = (r.theme?.secondaryHex || "#f59e0b").replace(/[^#0-9a-fA-F]/g, "");
    const initial = (r.displayName || r.packId || "?").slice(0, 1);
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0%" stop-color="${accent}"/><stop offset="100%" stop-color="${secondary}"/></linearGradient></defs><rect width="64" height="64" rx="18" fill="url(#g)"/><text x="50%" y="54%" dominant-baseline="middle" text-anchor="middle" fill="#fff" font-family="sans-serif" font-size="28" font-weight="700">${initial}</text></svg>`;
    return "data:image/svg+xml;charset=utf-8," + encodeURIComponent(svg);
  }

  function applyActiveCharacter(role, { reloadMemory = false } = {}) {
    if (!role || !role.packId) return;
    state.activeCharacter = role;
    state.activeCharacterId = role.packId;
    const name = role.displayName || role.packId;
    const badge = role.theme?.bubbleBadgeText || name;
    const avatarSrc = getRoleAvatarSrc(role);

    document.title = `${name} · ${badge}`;
    const titleEl = document.getElementById("brand-title-text");
    if (titleEl) titleEl.textContent = `${name} · ${badge}`;
    const navSec = document.getElementById("nav-role-section");
    if (navSec) navSec.textContent = badge;
    const rolePillLabel = document.getElementById("role-pill-label");
    if (rolePillLabel) rolePillLabel.textContent = name;
    const rolePillDot = document.getElementById("role-pill-dot");
    if (rolePillDot && role.theme?.accentHex) rolePillDot.style.background = role.theme.accentHex;
    const brandImg = document.getElementById("brand-avatar-img");
    if (brandImg) {
      brandImg.src = avatarSrc;
      brandImg.alt = name;
    }
    const memSub = document.getElementById("memory-role-subtitle");
    if (memSub) memSub.textContent = `${name}为你沉淀的独立偏好与重要事实（命名空间: ${role.memoryNamespace || role.packId}），可随时修订或移除。`;

    if (role.theme?.accentHex) {
      document.documentElement.style.setProperty("--role-accent", role.theme.accentHex);
      if (role.packId !== "fuxuan") {
        document.documentElement.style.setProperty("--accent", role.theme.accentHex);
      } else {
        document.documentElement.style.removeProperty("--accent");
      }
    }
    if (role.theme?.secondaryHex) {
      document.documentElement.style.setProperty("--role-secondary", role.theme.secondaryHex);
    }

    renderCharacterPacks();
    renderMessages();
    if (reloadMemory) void refreshMemory();
  }

  function renderCharacterPacks() {
    const grid = document.getElementById("character-pack-list");
    if (!grid) return;
    grid.replaceChildren();
    const list = state.characters.length ? state.characters : [state.activeCharacter];
    for (const role of list) {
      const card = document.createElement("button");
      card.type = "button";
      card.className = "role-pack-card" + (role.packId === state.activeCharacterId ? " active" : "");
      card.disabled = role.isValid === false;
      const dotColor = role.theme?.accentHex || "#8b5cf6";
      const tag = role.assetlessTemplate ? "无资产模板" : (role.modelFormat || "vrm");
      const nameSpan = document.createElement("strong");
      nameSpan.textContent = role.displayName || role.packId;
      const metaSpan = document.createElement("span");
      metaSpan.className = "role-pack-meta";
      metaSpan.textContent = role.isValid === false
        ? `校验失败 (${(role.errors || []).length})`
        : `${role.theme?.bubbleBadgeText || role.packId} · ${tag}`;
      const dot = document.createElement("span");
      dot.className = "role-dot";
      dot.style.background = dotColor;
      const head = document.createElement("div");
      head.className = "role-pack-head";
      head.append(dot, nameSpan);
      card.append(head, metaSpan);
      card.addEventListener("click", () => void selectCharacterPack(role.packId));
      grid.appendChild(card);
    }
  }

  async function refreshCharacters() {
    const initialOwner = project.owner;
    try {
      const res = await api("/v1/characters");
      state.characters = Array.isArray(res.characters) ? res.characters : [];
      if (project.owner !== initialOwner) {
        // A newer stream snapshot has already selected the active role.
        renderCharacterPacks();
        return;
      }
      state.characterEpoch = Number(res.characterEpoch || 0);
      if (res.activeCharacter) {
        applyActiveCharacter(res.activeCharacter, { reloadMemory: false });
      } else {
        renderCharacterPacks();
      }
    } catch {
      renderCharacterPacks();
    }
  }

  async function selectCharacterPack(packId) {
    if (!packId || packId === state.activeCharacterId) return;
    const fb = document.getElementById("role-pack-feedback");
    try {
      const res = await api("/v1/characters/select", {
        method: "POST",
        body: { packId, origin: "webview" },
      });
      state.sticker = null;
      state.characterEpoch = Number(res.characterEpoch || state.characterEpoch + 1);
      if (res.activeCharacter) {
        applyActiveCharacter(res.activeCharacter, { reloadMemory: true });
      }
      if (res.session) applySession(res.session);
      if (fb) fb.textContent = `已切换至「${res.activeCharacter?.displayName || packId}」，会话与记忆已自动隔离。`;
    } catch (error) {
      if (fb) fb.textContent = error.message;
    }
  }

  function renderMessages() {
    const container = document.getElementById("chat-messages");
    const atBottom = container.scrollHeight - container.scrollTop - container.clientHeight < 80;
    const scrollTop = container.scrollTop;
    container.innerHTML = "";
    const rows = state.sticker ? [...state.messages, state.sticker] : state.messages;

    const activeTurnObj = state.activeTurn
      ? state.turns.find((t) => t.id === state.activeTurn)
      : null;
    const showThinking = Boolean(activeTurnObj && !activeTurnObj.reply);

    if (rows.length === 0 && !showThinking) {
      const role = state.activeCharacter;
      const roleName = role?.displayName || "符玄";
      const roleBadge = role?.theme?.bubbleBadgeText || "太卜司";
      const selfPronoun = role?.persona?.selfPronoun || "我";
      const empty = document.createElement("div");
      empty.className = "chat-empty";
      empty.innerHTML = `
        <div class="chat-empty-crest"><img src="${getRoleAvatarSrc(role)}" alt="${escapeHtml(roleName)}" /></div>
        <h3>${escapeHtml(roleName)} · ${escapeHtml(roleBadge)}</h3>
        <p>有何事宜尽管道来。无论是整理今日要务、拆解工具任务，还是小憩片刻，${escapeHtml(selfPronoun)}都替你妥帖记着。</p>
      `;
      container.appendChild(empty);
      return;
    }

    const activeRole = state.activeCharacter;
    const activeRoleName = activeRole?.displayName || "符玄";
    const activeAvatarSrc = getRoleAvatarSrc(activeRole);
    for (const msg of rows) {
      const row = document.createElement("div");
      row.className = `msg-row ${msg.role}`;
      const avatarHtml = msg.role === "assistant"
        ? `<img src="${activeAvatarSrc}" alt="${escapeHtml(activeRoleName)}" />`
        : "我";
      const author = msg.role === "assistant" ? escapeHtml(activeRoleName) : "你";
      const stickerHtml = msg.sticker
        ? `<div class="pixel-sticker-card" data-mood="${msg.sticker.mood}">
             <div class="pixel-stage">
               <img class="pixel-sprite" src="./assets/fuxuan_pixel.png" alt="${msg.sticker.caption}" />
             </div>
             <div class="pixel-sticker-meta">
               <span class="pixel-sticker-caption">${msg.sticker.caption}</span>
               <span class="pixel-sticker-sub">${msg.sticker.sub}</span>
             </div>
           </div>`
        : "";
      row.innerHTML = `
        <div class="avatar">${avatarHtml}</div>
        <div class="msg-content-col">
          <div class="msg-meta">
            <span>${author}</span>
            <span>${msg.time}</span>
          </div>
          ${msg.text ? '<div class="msg-bubble">' + formatLiteMarkdown(msg.text) + '</div>' : ''}
          ${stickerHtml}
        </div>
      `;
      if (msg.role === "assistant" && msg.text) {
        const copyBtn = document.createElement("button");
        copyBtn.type = "button";
        copyBtn.className = "msg-copy-btn";
        copyBtn.textContent = "复制";
        copyBtn._rawText = msg.text;
        row.querySelector(".msg-meta").appendChild(copyBtn);
      }
      if (msg.status) {
        const status = document.createElement("small");
        status.className = "inline-status";
        status.textContent = msg.status;
        row.querySelector(".msg-content-col").append(status);
      }
      container.appendChild(row);
    }

    if (showThinking) {
      const row = document.createElement("div");
      row.className = "msg-row assistant";
      row.innerHTML = `
        <div class="avatar"><img src="./assets/fuxuan_avatar.png" alt="符玄" /></div>
        <div class="msg-content-col">
          <div class="msg-meta">
            <span>符玄</span>
            <span>推演中</span>
          </div>
          <div class="msg-bubble thinking-bubble">
            <span>法眼推演中</span>
            <span class="thinking-dots" aria-hidden="true"><span></span><span></span><span></span></span>
          </div>
        </div>
      `;
      container.appendChild(row);
    }

    container.scrollTop = atBottom ? container.scrollHeight : scrollTop;
  }

  function renderSkinGrids() {
    const baseGrid = document.getElementById("skin-grid-base");
    const festGrid = document.getElementById("skin-grid-festival");
    baseGrid.innerHTML = "";
    festGrid.innerHTML = "";

    for (const t of THEMES) {
      const card = document.createElement("button");
      card.className = `skin-card${t.id === state.theme ? " active" : ""}`;
      card.dataset.themeId = t.id;
      card.innerHTML = `
        <div class="skin-swatch" style="background:${t.swatch}">
          <div class="skin-swatch-dots">
            <span class="skin-swatch-dot" style="background:${t.dots[0]}"></span>
            <span class="skin-swatch-dot" style="background:${t.dots[1]}"></span>
          </div>
        </div>
        <div class="skin-card-name">${t.name}</div>
        <div class="skin-card-desc">${t.desc}</div>
      `;
      card.addEventListener("click", () => {
        state.autoHoliday = false;
        updateAutoHolidayBtn();
        applyTheme(t.id);
      });
      (t.group === "base" ? baseGrid : festGrid).appendChild(card);
    }
  }

  function updateAutoHolidayBtn() {
    const btn = document.getElementById("btn-auto-holiday");
    btn.textContent = state.autoHoliday ? "节令自动轮换：开" : "节令自动轮换：手动";
    btn.classList.toggle("muted", !state.autoHoliday);
  }

  function nowHHMM() {
    const d = new Date();
    return `${String(d.getHours()).padStart(2, "0")}:${String(d.getMinutes()).padStart(2, "0")}`;
  }

  function showSticker() {
    const pick = PIXEL_STICKERS[state.stickerIdx++ % PIXEL_STICKERS.length];
    state.sticker = { role: "assistant", time: nowHHMM(), text: pick.caption, sticker: pick };
    renderMessages();
  }

  async function api(path, options = {}) {
    if (location.protocol !== "http:" || location.hostname !== "127.0.0.1")
      throw new Error("请通过符玄的 WebView2 窗口连接本地 Bridge。");
    const { method = "GET", body, signal } = options;
    const response = await fetch(path, {
      method, signal, cache: "no-store",
      headers: body === undefined ? {} : { "Content-Type": "application/json" },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    const value = await response.json();
    if (!response.ok || !value.success) throw new Error(value.error || "本地请求失败");
    return value;
  }

  function setChatStatus(message) {
    document.getElementById("chat-status").textContent = message;
  }

  async function handleSend(rawText) {
    const text = (rawText || "").trim();
    if (!text) return;
    if (state.bridgeStatus !== "ready") {
      setChatStatus("尚未连接桌宠，消息未发送。");
      return;
    }
    try {
      await api("/v1/session", { method: "POST", body: { origin: "webview", text } });
      setChatStatus("");
    } catch (error) {
      const input = document.getElementById("composer-input");
      if (!input.value) input.value = text;
      setChatStatus(error.message);
    }
  }

  function applySession(session) {
    const owner = JSON.stringify([session.instanceId, session.activeCharacterId, session.characterEpoch]);
    const endpoint = session.projectDelegation === 1 && typeof session.instanceId === "string" &&
      Number.isSafeInteger(session.control?.epoch) && session.control.epoch >= 0
      ? { instanceId: session.instanceId, epoch: session.control.epoch } : null;
    if ((project.owner && project.owner !== owner) || (project.endpoint && !endpoint)) {
      project.recent = [];
      projectEl("recent").replaceChildren();
      if (project.pending) clearTimeout(project.pending.timer);
      project.pending = null;
      selectProject("");
    }
    project.owner = owner;
    project.endpoint = endpoint;
    project.resuming = false;
    if (session.activeCharacter &&
        (session.activeCharacterId !== state.activeCharacterId ||
         Number(session.characterEpoch || 0) !== state.characterEpoch)) {
      state.characterEpoch = Number(session.characterEpoch || state.characterEpoch);
      applyActiveCharacter(session.activeCharacter, { reloadMemory: true });
    }
    state.activeTurn = session.activeId;
    state.turns = Array.isArray(session.turns) ? session.turns : [];
    const statusText = { interrupted: "已打断", expired: "已超时", error: "生成失败" };
    state.messages = state.turns.flatMap((turn) => {
      const time = new Date(turn.createdAt).toLocaleTimeString("zh-CN", { hour: "2-digit", minute: "2-digit" });
      const rows = [{ role: "user", time, text: turn.text }];
      if (turn.reply || statusText[turn.status])
        rows.push({ role: "assistant", time, text: turn.reply, status: statusText[turn.status] });
      return rows;
    });
    document.getElementById("btn-stop").hidden = !state.activeTurn;
    showBridgeStatus(session.unityReady ? "ready" : "no-unity");
    renderMessages();
    updateReportOverview();
  }

  function updateReportOverview() {
    const turnsEl = document.getElementById("stat-turns");
    if (!turnsEl) return;

    const turnCount = state.turns.length;
    turnsEl.textContent = String(turnCount);
    document.getElementById("stat-turns-sub").textContent = state.activeTurn
      ? "当前有 1 轮推演进行中"
      : turnCount > 0 ? "本会话已实时同步" : "尚未开始对话";

    const activeTasks = state.tasks.filter((t) => t.status === "queued" || t.status === "running").length;
    const doneTasks = state.tasks.filter((t) => t.status === "done").length;
    document.getElementById("stat-tasks").textContent = String(state.tasks.length);
    document.getElementById("stat-tasks-sub").textContent = activeTasks > 0
      ? `${activeTasks} 项进行中 · ${doneTasks} 项已完成`
      : state.tasks.length > 0 ? `已完成 ${doneTasks} 项` : "无运行中任务";

    document.getElementById("stat-memories").textContent = state.memoriesCount === null
      ? "-"
      : String(state.memoriesCount);
    document.getElementById("stat-memories-sub").textContent = state.memoriesCount === null
      ? "切至「长期记忆」或待同步"
      : state.memoriesCount > 0 ? "本地长期记忆已就绪" : "暂无长期记忆条目";

    const recentRoot = document.getElementById("report-recent-list");
    recentRoot.replaceChildren();
    const recentItems = [];
    for (const turn of state.turns.slice(-4)) {
      recentItems.push({
        ts: Number(turn.createdAt) || 0,
        text: "对话 · " + String(turn.text || "").slice(0, 72),
        meta: turn.reply ? "已回复" : (turn.id === state.activeTurn ? "推演中" : (turn.status || "")),
      });
    }
    for (const task of state.tasks.slice(-4)) {
      recentItems.push({
        ts: Number(task.updatedAt || task.createdAt) || 0,
        text: (task.projectId || "任务") + " · " + String(task.text || "").slice(0, 72),
        meta: taskStatus[task.status] || task.status || "",
      });
    }
    recentItems.sort((a, b) => b.ts - a.ts);
    const topItems = recentItems.slice(0, 5);
    if (topItems.length === 0) {
      const empty = document.createElement("p");
      empty.className = "inline-status";
      empty.textContent = "暂未记录近期对话或任务。";
      recentRoot.appendChild(empty);
      return;
    }
    for (const item of topItems) {
      const row = document.createElement("div");
      row.className = "recent-item";
      const textSpan = document.createElement("span");
      textSpan.className = "recent-item-text";
      textSpan.textContent = item.text;
      const metaSpan = document.createElement("span");
      metaSpan.className = "recent-item-meta";
      metaSpan.textContent = item.meta;
      row.append(textSpan, metaSpan);
      recentRoot.appendChild(row);
    }
  }

  function showBridgeStatus(status) {
    state.bridgeStatus = status;
    updateProjectControls();
    const ready = status === "ready";
    document.getElementById("btn-send").disabled = !ready;
    document.getElementById("btn-stop").disabled = !ready;
    for (const chip of document.querySelectorAll(".chip[data-prompt]")) chip.disabled = !ready;
    if (status === "offline") presentApproval(null);
    const label = ready ? "太卜司在线" : status === "no-unity" ? "等待桌宠" : "未连接";
    const detail = ready ? "本地会话已连通。" : status === "no-unity" ? "Bridge 在线，等待 DesktopPet 启动。" :
      "暂时无法连接本地 Bridge，恢复后请手动发送草稿。";
    document.getElementById("bridge-dot").classList.toggle("offline", !ready);
    document.getElementById("bridge-label").textContent = label;
    document.getElementById("report-bridge-detail").textContent = detail;
    document.getElementById("report-bridge-badge").textContent = label;
  }

  async function connectSession() {
    if (state.stream || document.hidden || location.protocol !== "http:") return;
    const controller = new AbortController();
    state.stream = controller;
    try {
      const response = await fetch("/v1/events", { signal: controller.signal, cache: "no-store" });
      if (!response.ok || !response.body) throw new Error("本地流未连接");
      const reader = response.body.getReader();
      const decoder = new TextDecoder();
      let pending = "";
      try {
        while (true) {
          const { done, value } = await reader.read();
          if (done) break;
          pending += decoder.decode(value, { stream: true });
          let end;
          while ((end = pending.indexOf("\n\n")) >= 0) {
            const row = pending.slice(0, end);
            pending = pending.slice(end + 2);
            if (state.stream === controller && row.startsWith("data: ")) applySession(JSON.parse(row.slice(6)));
          }
        }
      } finally {
        reader.releaseLock();
      }
    } catch (_) {
      // Treat connection errors and a clean end of the stream identically.
    } finally {
      if (state.stream === controller) {
        state.stream = null;
        if (!controller.signal.aborted) showBridgeStatus("offline");
      }
    }
  }

  function checkBridge() {
    // SSE always starts with an authoritative snapshot. A parallel GET could
    // overwrite a newer control epoch after reconnect.
    return connectSession();
  }

  const taskStatus = { queued: "排队中", running: "执行中", done: "完成", error: "失败", cancelled: "已取消" };

  function makeButton(label, onClick, className = "toggle-btn") {
    const button = document.createElement("button");
    button.className = className;
    button.type = "button";
    button.textContent = label;
    button.addEventListener("click", onClick);
    return button;
  }

  // A new object identifies every visit, including A -> B -> A. No task text,
  // drafts or approvals are cached between projects or character profiles.
  const project = {
    host: false, endpoint: null, owner: null, scope: { id: "", query: "" }, pending: null, recent: [],
  };
  const projectEl = key => document.getElementById("project-" + key);
  const projectReady = () => project.host && project.endpoint && !project.resuming && state.bridgeStatus === "ready";

  function updateProjectControls() {
    const enabled = projectReady();
    projectEl("panel").hidden = !(project.host && project.endpoint);
    projectEl("switch").disabled = !enabled;
    projectEl("clear").hidden = !project.scope.id;
    projectEl("composer").hidden = !project.scope.id;
    projectEl("send").disabled = !enabled || !!project.pending;
  }

  function selectProject(id) {
    if (id && !projectReady()) return;
    const scope = { id, query: id ? "?projectId=" + encodeURIComponent(id) : "" };
    project.scope = scope;
    if (id) {
      project.recent = [id, ...project.recent.filter(other => other !== id)].slice(0, 16);
      projectEl("recent").replaceChildren(...project.recent.map(value => {
        const option = document.createElement("option");
        option.value = value;
        return option;
      }));
    }
    projectEl("current").textContent = id ? "项目 · " + id : "普通任务";
    projectEl("id").value = id;
    projectEl("task").value = "";
    projectEl("status").textContent = "";
    state.tasks = [];
    state.taskVersion = null;
    document.getElementById("task-cards").replaceChildren();
    document.getElementById("nav-task-badge").hidden = true;
    document.getElementById("tasks-empty").hidden = true;
    document.getElementById("tasks-hint").textContent = id
      ? "可以在上方交代一件事。切换项目后，已接收的委托仍会继续。"
      : "在「对话」中交代需要调用工具的事项后，任务步骤与进度会实时呈现在此。";
    presentApproval(null);
    updateReportOverview();
    updateProjectControls();
    void refreshTasksAndApprovals();
  }

  function switchProject() {
    const id = projectEl("id").value.trim();
    if (!/^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$/.test(id)) {
      projectEl("status").textContent = "代号请以字母或数字开头，可含点、短横线和下划线，最长 64 个字符。";
      return;
    }
    if (id !== project.scope.id) selectProject(id);
    else projectEl("status").textContent = "当前已在此项目。";
  }

  function submitProject(event) {
    const scope = project.scope;
    if (event.isTrusted !== true || !projectReady() || !scope.id || project.pending) return;
    const text = projectEl("task").value.trim();
    const status = projectEl("status");
    if (projectEl("id").value.trim() !== scope.id) {
      status.textContent = "代号已修改，请先切换到要委托的项目。";
      return;
    }
    if (!text || text.length > 600 || /[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]/u.test(text)) {
      status.textContent = "请输入 1 至 600 个字符的单行委托。";
      return;
    }
    const request = crypto.randomUUID();
    const { instanceId, epoch } = project.endpoint;
    const timer = setTimeout(() => finishProject(request, "unknown"), 90000);
    project.pending = { scope, request, text, timer };
    updateProjectControls();
    status.textContent = "请在桌面确认本次委托。";
    try {
      postNative(["delegate:" + request, scope.id, instanceId, epoch, text].join("|"));
    } catch {
      finishProject(request, "unknown");
    }
  }

  function finishProject(request, result) {
    const pending = project.pending;
    if (!pending || pending.request !== request) return;
    clearTimeout(pending.timer);
    project.pending = null;
    updateProjectControls();
    if (project.scope !== pending.scope) return;
    const messages = {
      accepted: "已接收，进度将在下方显示。", cancelled: "已取消，委托未发送。",
      invalid: "请检查项目代号和委托内容。", rejected: "未接收委托，请检查工作助手状态。",
      stale: "会话已变化，请核对项目和任务后再提交。",
      unknown: "暂时无法确认结果。请先查看任务进度，避免重复提交。",
    };
    projectEl("status").textContent = messages[result] || messages.unknown;
    if (result === "accepted" && projectEl("task").value.trim() === pending.text)
      projectEl("task").value = "";
    void refreshTasksAndApprovals();
  }

  function handleHostMessage(event) {
    if (event.data === "state:maximized") updateMaximizeButton(true);
    else if (event.data === "state:normal") updateMaximizeButton(false);
    else if (event.data === "projects:available") {
      project.host = true;
      updateProjectControls();
    } else if (typeof event.data === "string" && event.data.startsWith("delegate:")) {
      const [request, result] = event.data.slice(9).split("|");
      finishProject(request, result);
    }
  }

  async function refreshTasksAndApprovals() {
    const scope = project.scope;
    if (document.hidden || location.protocol !== "http:" || scope.refreshing) return;
    scope.refreshing = true;
    try {
      const [{ tasks }, { approvals }] = await Promise.all([
        api("/v1/tasks" + scope.query), api("/v1/approvals" + scope.query),
      ]);
      if (scope !== project.scope) return;
      const matches = row => (row.projectId ?? "") === scope.id;
      state.tasks = Array.isArray(tasks) ? tasks.filter(matches) : [];
      const activeCount = state.tasks.filter((t) => t.status === "queued" || t.status === "running").length;
      const navBadge = document.getElementById("nav-task-badge");
      if (navBadge) {
        navBadge.textContent = String(activeCount);
        navBadge.hidden = activeCount === 0;
      }

      const root = document.getElementById("task-cards");
      const emptyEl = document.getElementById("tasks-empty");
      const version = JSON.stringify(state.tasks);
      if (state.taskVersion !== version) {
        state.taskVersion = version;
        root.replaceChildren();
        for (const task of state.tasks) {
          const card = document.createElement("article");
          card.className = "bridge-card";

          const header = document.createElement("div");
          header.className = "task-card-header";
          const badge = document.createElement("span");
          const safeStatus = taskStatus[task.status] ? task.status : "queued";
          badge.className = `task-status-badge ${safeStatus}`;
          badge.textContent = taskStatus[task.status] || task.status;
          const title = document.createElement("strong");
          title.className = "task-card-title";
          title.textContent = String(task.text || "").slice(0, 130);
          header.append(badge, title);

          const detail = document.createElement("p");
          detail.textContent = task.result || task.error || (task.steps || []).slice(-3).map((step) =>
            [step.tool, step.summary].filter(Boolean).join(" · ")).join("\n");
          card.append(header, detail);

          if (["queued", "running"].includes(task.status)) {
            const actions = document.createElement("div");
            actions.className = "task-card-actions";
            actions.append(makeButton("取消任务", async () => {
              if (scope !== project.scope) return;
              try { await api("/task/" + encodeURIComponent(task.id) + "/cancel" + scope.query, { method: "POST", body: {} }); }
              catch (error) {
                if (scope !== project.scope) return;
                if (scope.id) projectEl("status").textContent = error.message;
                else setChatStatus(error.message);
              }
            }, "toggle-btn danger-outline"));
            card.append(actions);
          }
          root.append(card);
        }
        root.hidden = state.tasks.length === 0;
        if (emptyEl) emptyEl.hidden = state.tasks.length > 0;
        updateReportOverview();
      }
      presentApproval(state.bridgeStatus === "offline" ? null : approvals.find(matches) || null);
    } catch (_) {
      if (scope === project.scope) presentApproval(null);
    } finally {
      scope.refreshing = false;
    }
  }

  function presentApproval(approval) {
    const dialog = document.getElementById("tool-approval");
    if (approval?.id === state.approval?.id) return;
    state.approval = approval;
    if (!approval) {
      if (dialog.open) dialog.close();
      document.getElementById("approval-detail").textContent = "";
      document.getElementById("approval-error").textContent = "";
      return;
    }
    document.getElementById("approval-detail").textContent =
      [approval.projectId && "项目 · " + approval.projectId, approval.tool, approval.description].filter(Boolean).join("\n");
    document.getElementById("approval-error").textContent = "";
    if (!dialog.open) dialog.showModal();
  }

  async function decideApproval(allow) {
    const approval = state.approval;
    const scope = project.scope;
    if (!approval || scope.deciding || (approval.projectId ?? "") !== scope.id ||
        (scope.id && !approval.taskId)) return;
    scope.deciding = true;
    try {
      if (approval.taskId) {
        await api("/task/" + encodeURIComponent(approval.taskId) + "/approve" + scope.query, { method: "POST", body: {
          decision: allow ? "allow-once" : "deny", approvalId: approval.id,
        } });
      } else {
        await api("/v1/approvals/" + approval.id, { method: "POST", body: { allow } });
      }
      if (scope === project.scope && approval === state.approval) presentApproval(null);
    } catch (error) {
      if (scope === project.scope && approval === state.approval)
        document.getElementById("approval-error").textContent = error.message;
    } finally {
      scope.deciding = false;
    }
  }

  async function refreshMemory() {
    const list = document.getElementById("memory-list");
    const feedback = document.getElementById("memory-feedback");
    const emptyEl = document.getElementById("memory-empty");
    const countEl = document.getElementById("memory-count");
    try {
      const current = await api("/v1/memory");
      if (state.characterEpoch && (current.characterId !== state.activeCharacterId ||
          current.characterEpoch !== state.characterEpoch)) return;
      const entries = Array.isArray(current.entries) ? current.entries : [];
      state.memoriesCount = entries.length;
      if (countEl) countEl.textContent = `${entries.length} 条`;
      list.replaceChildren();
      if (emptyEl) emptyEl.hidden = entries.length > 0;
      feedback.textContent = "";
      for (const entry of entries) {
        const card = document.createElement("article");
        card.className = "bridge-card memory-card";

        const head = document.createElement("div");
        head.className = "memory-card-head";
        const tag = document.createElement("span");
        tag.textContent = entry.category || entry.type || "长期记忆";
        const counter = document.createElement("span");
        const updateCounter = () => { counter.textContent = `${input.value.length} / 180`; };

        const input = document.createElement("textarea");
        input.className = "composer-input";
        input.maxLength = 180;
        input.value = entry.summary || "";
        input.setAttribute("aria-label", "记忆内容");
        input.rows = 2;
        updateCounter();
        input.addEventListener("input", updateCounter);
        head.append(tag, counter);

        async function save(method) {
          try {
            if (method === "DELETE" && !window.confirm("删除这条长期记忆？")) return;
            const body = { revision: current.revision, characterId: current.characterId,
              characterEpoch: current.characterEpoch };
            if (method !== "DELETE") body.summary = input.value;
            await api("/v1/memory/" + encodeURIComponent(entry.id), { method, body });
            await refreshMemory();
          } catch (error) {
            feedback.textContent = error.message;
          }
        }
        const actions = document.createElement("div");
        actions.className = "memory-actions";
        // Keep Save as the first button inside each card for keyboard/automation contract stability
        actions.append(
          makeButton("保存", () => save("PATCH"), "toggle-btn"),
          makeButton("删除", () => save("DELETE"), "toggle-btn danger-outline")
        );
        card.append(head, input, actions);
        list.append(card);
      }
      updateReportOverview();
    } catch (error) {
      feedback.textContent = error.message;
    }
  }

  function updateMaximizeButton(isMaximized) {
    document.body.classList.toggle("window-maximized", isMaximized);
    const btn = document.getElementById("btn-win-max");
    if (!btn) return;
    btn.title = isMaximized ? "还原" : "最大化";
    btn.setAttribute("aria-label", btn.title);
    btn.innerHTML = isMaximized
      ? `<svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">
           <rect x="4" y="8" width="12" height="12" rx="2" />
           <path d="M8 8V6a2 2 0 0 1 2-2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-2" />
         </svg>`
      : `<svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">
           <rect x="4" y="4" width="16" height="16" rx="2.5" />
         </svg>`;
  }

  function bindEvents() {
    document.querySelectorAll(".nav-item").forEach((btn) => {
      btn.addEventListener("click", () => switchView(btn.dataset.view));
    });

    document.getElementById("btn-toggle-sidebar").addEventListener("click", () => {
      document.getElementById("sidebar").classList.toggle("collapsed");
    });

    document.getElementById("btn-role-pill")?.addEventListener("click", () => {
      const valid = state.characters.filter((c) => c.isValid !== false);
      if (valid.length <= 1) {
        switchView("settings");
        return;
      }
      const idx = valid.findIndex((c) => c.packId === state.activeCharacterId);
      const next = valid[(idx + 1) % valid.length];
      void selectCharacterPack(next.packId);
    });

    document.getElementById("btn-theme-pill").addEventListener("click", () => {
      const idx = THEMES.findIndex((t) => t.id === state.theme);
      const next = THEMES[(idx + 1) % THEMES.length];
      state.autoHoliday = false;
      updateAutoHolidayBtn();
      applyTheme(next.id);
    });

    document.getElementById("btn-auto-holiday").addEventListener("click", () => {
      state.autoHoliday = !state.autoHoliday;
      updateAutoHolidayBtn();
      if (state.autoHoliday) applyTheme(resolveAutoHoliday());
    });

    document.getElementById("btn-win-min").addEventListener("click", () => postNative("minimize"));
    document.getElementById("btn-win-max")?.addEventListener("click", () => postNative("toggle-maximize"));
    document.getElementById("btn-win-close").addEventListener("click", () => postNative("close"));

    const titlebar = document.querySelector(".titlebar");
    titlebar?.addEventListener("mousedown", (e) => {
      if (e.button !== 0 || e.target.closest("button, input, textarea, a")) return;
      postNative("drag");
    });
    titlebar?.addEventListener("dblclick", (e) => {
      if (e.target.closest("button, input, textarea, a")) return;
      postNative("toggle-maximize");
    });

    document.querySelectorAll(".resize-edge").forEach((edge) => {
      edge.addEventListener("mousedown", (e) => {
        if (e.button !== 0) return;
        e.preventDefault();
        postNative("resize:" + edge.dataset.edge);
      });
    });

    window.chrome?.webview?.addEventListener("message", handleHostMessage);
    projectEl("switch").addEventListener("click", switchProject);
    projectEl("id").addEventListener("keydown", event => {
      if (event.key === "Enter" && !event.isComposing) switchProject();
    });
    projectEl("clear").addEventListener("click", () => selectProject(""));
    projectEl("send").addEventListener("click", submitProject);

    document.getElementById("chat-messages").addEventListener("click", (e) => {
      const codeBtn = e.target.closest(".md-copy-btn");
      if (codeBtn) {
        const codeEl = codeBtn.closest(".md-pre")?.querySelector("pre code");
        if (codeEl) void copyToClipboard(codeEl.textContent || "", codeBtn);
        return;
      }
      const msgBtn = e.target.closest(".msg-copy-btn");
      if (msgBtn && typeof msgBtn._rawText === "string") {
        void copyToClipboard(msgBtn._rawText, msgBtn);
      }
    });

    const input = document.getElementById("composer-input");
    const send = () => {
      if (state.bridgeStatus !== "ready") return;
      const val = input.value;
      input.value = "";
      input.style.height = "auto";
      handleSend(val);
    };
    document.getElementById("btn-send").addEventListener("click", send);
    input.addEventListener("keydown", (e) => {
      if (e.key === "Enter" && !e.shiftKey) {
        e.preventDefault();
        send();
      }
    });
    input.addEventListener("input", () => {
      input.style.height = "auto";
      input.style.height = `${Math.min(112, input.scrollHeight)}px`;
    });

    document.querySelectorAll(".chip[data-prompt]").forEach((chip) => {
      chip.addEventListener("click", () => void handleSend(chip.dataset.prompt));
    });
    document.getElementById("btn-sticker").addEventListener("click", showSticker);
    document.getElementById("btn-light-skin").addEventListener("click", () => {
      state.autoHoliday = false;
      updateAutoHolidayBtn();
      applyTheme("moonpaper");
    });
    document.getElementById("btn-stop").addEventListener("click", async () => {
      try { await api("/v1/control", { method: "POST", body: { origin: "webview", reason: "stop" } }); }
      catch (error) { setChatStatus(error.message); }
    });
    document.getElementById("approval-allow").addEventListener("click", () => void decideApproval(true));
    document.getElementById("approval-deny").addEventListener("click", () => void decideApproval(false));
    document.getElementById("tool-approval").addEventListener("cancel", (event) => {
      event.preventDefault();
      void decideApproval(false);
    });
    document.getElementById("btn-refresh-memory").addEventListener("click", refreshMemory);

    document.getElementById("btn-motion-toggle").addEventListener("click", (e) => {
      state.ambientMotion = !state.ambientMotion;
      e.target.textContent = state.ambientMotion ? "动态氛围 (开)" : "静态省电 (关)";
      e.target.classList.toggle("muted", !state.ambientMotion);
      document.body.classList.toggle("motion-off", !state.ambientMotion);
      if (state.ambient) state.ambient.setEnabled(state.ambientMotion);
    });

    document.getElementById("btn-recheck-bridge").addEventListener("click", checkBridge);
  }

  function init() {
    const canvas = document.getElementById("ambient-canvas");
    if (canvas && window.FuXuanAmbientEngine) {
      state.ambient = new window.FuXuanAmbientEngine(canvas);
    }

    renderSkinGrids();
    renderMessages();
    renderCharacterPacks();
    bindEvents();
    void refreshCharacters();

    const params = new URLSearchParams(window.location.search);
    const paramTheme = params.get("theme");
    const paramView = params.get("view");
    let savedTheme = null;
    try {
      savedTheme = localStorage.getItem("fuxuan_ui_theme");
    } catch (_) {}

    if (paramTheme && THEMES.some((t) => t.id === paramTheme)) {
      state.autoHoliday = false;
      applyTheme(paramTheme, false);
    } else if (savedTheme && THEMES.some((t) => t.id === savedTheme)) {
      state.autoHoliday = false;
      applyTheme(savedTheme, false);
    } else {
      applyTheme(resolveAutoHoliday(), false);
    }

    if (state.ambient && state.ambientMotion) {
      state.ambient.startLoop();
    }

    updateAutoHolidayBtn();
    if (paramView && ["chat", "skins", "reminders", "report", "memory", "settings"].includes(paramView)) {
      switchView(paramView);
    }
    showBridgeStatus("offline");
    void checkBridge();
    void refreshTasksAndApprovals();
    setInterval(() => {
      void connectSession();
      void refreshTasksAndApprovals();
    }, 800);
    document.addEventListener("visibilitychange", () => {
      if (document.hidden) {
        project.resuming = true;
        updateProjectControls();
        state.stream?.abort();
        state.stream = null;
      }
      else {
        void checkBridge();
        void refreshTasksAndApprovals();
      }
    });
  }

  document.addEventListener("DOMContentLoaded", init);
})();
