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
    messages: [],
    activeTurn: null,
    stream: null,
    approval: null,
  };

  function postNative(action) {
    window.chrome?.webview?.postMessage(action);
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
    const atBottom = container.scrollHeight - container.scrollTop - container.clientHeight < 80;
    const scrollTop = container.scrollTop;
    container.innerHTML = "";
    const rows = state.sticker ? [...state.messages, state.sticker] : state.messages;
    for (const msg of rows) {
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
          ${msg.text ? '<div class="msg-bubble">' + formatLiteMarkdown(msg.text) + '</div>' : ''}
          ${stickerHtml}
        </div>
      `;
      if (msg.status) {
        const status = document.createElement("small");
        status.className = "inline-status";
        status.textContent = msg.status;
        row.querySelector(".msg-content-col").append(status);
      }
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
    state.activeTurn = session.activeId;
    const statusText = { interrupted: "已打断", expired: "已超时", error: "生成失败" };
    state.messages = session.turns.flatMap((turn) => {
      const time = new Date(turn.createdAt).toLocaleTimeString("zh-CN", { hour: "2-digit", minute: "2-digit" });
      const rows = [{ role: "user", time, text: turn.text }];
      if (turn.reply || statusText[turn.status])
        rows.push({ role: "assistant", time, text: turn.reply, status: statusText[turn.status] });
      return rows;
    });
    document.getElementById("btn-stop").hidden = !state.activeTurn;
    showBridgeStatus(session.unityReady ? "ready" : "no-unity");
    renderMessages();
  }

  function showBridgeStatus(status) {
    const ready = status === "ready";
    const label = ready ? "太卜司在线" : status === "no-unity" ? "等待桌宠" : "未连接";
    const detail = ready ? "本地会话已连通。" : status === "no-unity" ? "Bridge 在线，等待 DesktopPet 启动。" :
      "请在 WebView2 窗口使用本地 Bridge。";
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
            if (row.startsWith("data: ")) applySession(JSON.parse(row.slice(6)));
          }
        }
      } finally {
        reader.releaseLock();
      }
    } catch (_) {
      if (!controller.signal.aborted) showBridgeStatus("offline");
    } finally {
      if (state.stream === controller) state.stream = null;
    }
  }

  async function checkBridge() {
    try { applySession(await api("/v1/session")); }
    catch (_) { showBridgeStatus("offline"); }
    void connectSession();
  }

  const taskStatus = { queued: "排队中", running: "执行中", done: "完成", error: "失败", cancelled: "已取消" };

  function makeButton(label, onClick) {
    const button = document.createElement("button");
    button.className = "toggle-btn";
    button.type = "button";
    button.textContent = label;
    button.addEventListener("click", onClick);
    return button;
  }

  async function refreshTasksAndApprovals() {
    if (document.hidden || location.protocol !== "http:" || state.refreshing) return;
    state.refreshing = true;
    try {
      const [{ tasks }, { approvals }] = await Promise.all([api("/v1/tasks"), api("/v1/approvals")]);
      const root = document.getElementById("task-cards");
      const version = JSON.stringify(tasks);
      if (state.taskVersion !== version) {
        state.taskVersion = version;
        root.replaceChildren();
        for (const task of tasks) {
          const card = document.createElement("article");
          card.className = "bridge-card";
          const title = document.createElement("strong");
          title.textContent = (taskStatus[task.status] || task.status) + " · " + task.text.slice(0, 130);
          const detail = document.createElement("p");
          detail.textContent = task.result || task.error || task.steps.slice(-3).map((step) =>
            [step.tool, step.summary].filter(Boolean).join(" · ")).join("\n");
          card.append(title, detail);
          if (["queued", "running"].includes(task.status))
            card.append(makeButton("取消任务", async () => {
              try { await api("/task/" + task.id + "/cancel", { method: "POST", body: {} }); }
              catch (error) { setChatStatus(error.message); }
            }));
          root.append(card);
        }
        root.hidden = tasks.length === 0;
      }
      presentApproval(approvals[0] || null);
    } catch (_) {
      presentApproval(null);
    } finally {
      state.refreshing = false;
    }
  }

  function presentApproval(approval) {
    const dialog = document.getElementById("tool-approval");
    if (approval?.id === state.approval?.id) return;
    state.approval = approval;
    if (!approval) {
      if (dialog.open) dialog.close();
      return;
    }
    document.getElementById("approval-detail").textContent =
      [approval.tool, approval.description].filter(Boolean).join("\n");
    document.getElementById("approval-error").textContent = "";
    if (!dialog.open) dialog.showModal();
  }

  async function decideApproval(allow) {
    const approval = state.approval;
    if (!approval || state.deciding) return;
    state.deciding = true;
    try {
      if (approval.taskId) {
        await api("/task/" + approval.taskId + "/approve", { method: "POST", body: {
          decision: allow ? "allow-once" : "deny", approvalId: approval.id,
        } });
      } else {
        await api("/v1/approvals/" + approval.id, { method: "POST", body: { allow } });
      }
      presentApproval(null);
    } catch (error) {
      document.getElementById("approval-error").textContent = error.message;
    } finally {
      state.deciding = false;
    }
  }

  async function refreshMemory() {
    const list = document.getElementById("memory-list");
    const feedback = document.getElementById("memory-feedback");
    try {
      const current = await api("/v1/memory");
      list.replaceChildren();
      if (!current.entries.length) feedback.textContent = "暂无长期记忆";
      else feedback.textContent = "";
      for (const entry of current.entries) {
        const card = document.createElement("article");
        card.className = "bridge-card";
        const input = document.createElement("textarea");
        input.className = "composer-input";
        input.maxLength = 180;
        input.value = entry.summary;
        input.setAttribute("aria-label", "记忆内容");
        input.rows = 2;
        async function save(method) {
          try {
            if (method === "DELETE" && !window.confirm("删除这条长期记忆？")) return;
            const body = method === "DELETE" ? { revision: current.revision } :
              { revision: current.revision, summary: input.value };
            await api("/v1/memory/" + encodeURIComponent(entry.id), { method, body });
            await refreshMemory();
          } catch (error) {
            feedback.textContent = error.message;
          }
        }
        card.append(input, makeButton("保存", () => save("PATCH")), makeButton("删除", () => save("DELETE")));
        list.append(card);
      }
    } catch (error) {
      feedback.textContent = error.message;
    }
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
    document.getElementById("btn-win-close").addEventListener("click", () => postNative("close"));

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
    if (paramView && ["chat", "skins", "reminders", "report", "memory", "settings"].includes(paramView)) {
      switchView(paramView);
    }
    void checkBridge();
    void refreshTasksAndApprovals();
    setInterval(() => {
      void connectSession();
      void refreshTasksAndApprovals();
    }, 800);
    document.addEventListener("visibilitychange", () => {
      if (document.hidden) state.stream?.abort();
      else {
        void checkBridge();
        void refreshTasksAndApprovals();
      }
    });
  }

  document.addEventListener("DOMContentLoaded", init);
})();
