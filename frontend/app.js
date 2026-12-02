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
    brainNeural: true,
    focusMode: false,
    bridgeOnline: false,
    stickerIdx: 0,
    ambient: null,
    messages: [
      {
        role: "assistant",
        time: "01:45",
        text: "法眼已开，新窗初成。比起先前那套拥挤的旧面板，如今这般清雅琉璃气象才配得上太卜司。有事直说便是。",
      },
      {
        role: "user",
        time: "01:46",
        text: "帮我看看现在的皮肤切换和动态像素表情。",
      },
      {
        role: "assistant",
        time: "01:46",
        text: "已为你备好 **星夜琉璃**、**月白宣纸** 与 **五套传统节令** 动态气韵背景；头像与动态表情包均已接回像素符玄。点击下方 `像素表情包` 可随时试看。",
        sticker: { mood: "smug", caption: "尽在掌握", sub: "像素符玄 · 笃定" },
      },
    ],
  };

  function postNative(type, payload = {}) {
    try {
      if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage({ type, ...payload });
      }
    } catch (_) {
      // Standalone browser preview mode
    }
  }

  function resolveAutoHoliday(now = new Date()) {
    const m = now.getMonth() + 1;
    const d = now.getDate();
    if ((m === 1 && d >= 20) || (m === 2 && d <= 20)) return "cn_new_year";
    if ((m === 2 && d >= 21) || (m === 3 && d <= 10)) return "lantern_festival";
    if ((m === 5 && d >= 25) || (m === 6 && d <= 25)) return "dragon_boat";
    if (m === 8 && d >= 1 && d <= 20) return "qixi";
    if (m === 9 || (m === 10 && d <= 10)) return "mid_autumn";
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
    postNative("theme_changed", { theme: found.id });
  }

  function switchView(viewId) {
    state.view = viewId;
    document.querySelectorAll(".view-panel").forEach((p) => {
      p.classList.toggle("active", p.id === `view-${viewId}`);
    });
    document.querySelectorAll(".nav-item").forEach((n) => {
      n.classList.toggle("active", n.dataset.view === viewId);
    });
  }

  function formatLiteMarkdown(text) {
    const esc = text
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;");
    return esc
      .replace(/\*\*(.+?)\*\*/g, "<strong>$1</strong>")
      .replace(/`([^`]+)`/g, "<code>$1</code>")
      .replace(/\n/g, "<br />");
  }

  function renderMessages() {
    const container = document.getElementById("chat-messages");
    container.innerHTML = "";
    for (const msg of state.messages) {
      const row = document.createElement("div");
      row.className = `msg-row ${msg.role}`;
      const avatarHtml = msg.role === "assistant"
        ? `<img src="./assets/fuxuan_avatar.png" alt="符玄" />`
        : "我";
      const author = msg.role === "assistant" ? "符玄" : "你";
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
          <div class="msg-bubble">${formatLiteMarkdown(msg.text)}</div>
          ${stickerHtml}
        </div>
      `;
      container.appendChild(row);
    }
    container.scrollTop = container.scrollHeight;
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

  function handleSend(rawText) {
    const text = (rawText || "").trim();
    if (!text) return;
    state.messages.push({ role: "user", time: nowHHMM(), text });
    renderMessages();

    // Instant in-app theme shortcut
    if (text.includes("月白") || text.includes("浅色")) {
      applyTheme("moonpaper");
      state.messages.push({
        role: "assistant",
        time: nowHHMM(),
        text: "已为你换上 **月白宣纸**。清雅留白，久看也不累眼。",
      });
      renderMessages();
      return;
    }
    if (text.includes("新春") || text.includes("春节")) {
      applyTheme("cn_new_year");
      state.messages.push({
        role: "assistant",
        time: nowHHMM(),
        text: "已切换至 **新春 · 朱砂鎏金**。暗朱砂配哑光金线，喜庆而不流俗。",
      });
      renderMessages();
      return;
    }

    if (text.includes("表情包") || text.includes("像素")) {
      const pick = PIXEL_STICKERS[state.stickerIdx % PIXEL_STICKERS.length];
      state.stickerIdx++;
      state.messages.push({
        role: "assistant",
        time: nowHHMM(),
        text: `哼，既然想看，便赐你一枚 **${pick.caption}**。`,
        sticker: pick,
      });
      renderMessages();
      return;
    }

    setTimeout(() => {
      const reply = state.bridgeOnline
        ? `已收到「${text}」。本地 OpenClaw 桥接在线，后续可直接接入实时任务流。`
        : `已记下「${text}」。当前为轻玻璃态独立前端预览模式（本地桥接未启动），界面交互与七套气韵皮肤均可直接体验。`;
      state.messages.push({ role: "assistant", time: nowHHMM(), text: reply });
      renderMessages();
    }, 240);
  }

  async function checkBridge() {
    const dot = document.getElementById("bridge-dot");
    const label = document.getElementById("bridge-label");
    const detail = document.getElementById("report-bridge-detail");
    const badge = document.getElementById("report-bridge-badge");
    try {
      const ctrl = new AbortController();
      const timer = setTimeout(() => ctrl.abort(), 1400);
      const res = await fetch("http://127.0.0.1:19876/health", { signal: ctrl.signal });
      clearTimeout(timer);
      if (res.ok) {
        state.bridgeOnline = true;
        dot.classList.remove("offline");
        label.textContent = "太卜司在线";
        detail.textContent = "已连接本地 OpenClaw 桥接（:19876），可实时对话与调度工具。";
        badge.textContent = "在线";
        return;
      }
    } catch (_) {
      // Offline preview mode
    }
    state.bridgeOnline = false;
    dot.classList.add("offline");
    label.textContent = "独立预览";
    detail.textContent = "本地桥接（:19876）未运行；当前以独立轻玻璃态预览模式展示。";
    badge.textContent = "离线预览";
  }

  function bindEvents() {
    document.querySelectorAll(".nav-item").forEach((btn) => {
      btn.addEventListener("click", () => switchView(btn.dataset.view));
    });

    document.getElementById("btn-toggle-sidebar").addEventListener("click", () => {
      document.getElementById("sidebar").classList.toggle("collapsed");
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
    document.getElementById("btn-win-close").addEventListener("click", () => {
      postNative("close");
      window.close();
    });

    const input = document.getElementById("composer-input");
    const send = () => {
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

    document.querySelectorAll(".chip").forEach((chip) => {
      chip.addEventListener("click", () => handleSend(chip.dataset.prompt));
    });

    document.getElementById("btn-brain-toggle").addEventListener("click", (e) => {
      state.brainNeural = !state.brainNeural;
      e.target.textContent = state.brainNeural ? "神经小脑 (开)" : "经典 M4";
      e.target.classList.toggle("muted", !state.brainNeural);
      document.getElementById("sidebar-brain-status").textContent = state.brainNeural ? "神经 V1" : "经典 M4";
      postNative("motion_brain_toggle", { neural: state.brainNeural });
    });

    document.getElementById("btn-motion-toggle").addEventListener("click", (e) => {
      state.ambientMotion = !state.ambientMotion;
      e.target.textContent = state.ambientMotion ? "动态氛围 (开)" : "静态省电 (关)";
      e.target.classList.toggle("muted", !state.ambientMotion);
      document.body.classList.toggle("motion-off", !state.ambientMotion);
      if (state.ambient) state.ambient.setEnabled(state.ambientMotion);
    });

    document.getElementById("btn-focus-toggle").addEventListener("click", (e) => {
      state.focusMode = !state.focusMode;
      e.target.textContent = state.focusMode ? "已开启" : "未开启";
      e.target.classList.toggle("muted", !state.focusMode);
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
    bindEvents();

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
    if (paramView && ["chat", "skins", "reminders", "report", "settings"].includes(paramView)) {
      switchView(paramView);
    }
    checkBridge();
  }

  document.addEventListener("DOMContentLoaded", init);
})();
