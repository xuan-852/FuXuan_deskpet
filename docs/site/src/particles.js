'use strict';
/* 太卜司 · 粒子与浑天星盘引擎（纯原生 Canvas2D，零依赖，双主题自适应，支持减少动效与离屏休眠） */

const FxParticles = (function(){
  const REDUCED = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  let globalEnabled = true;
  // A full-bleed cover hides both the ambient sky and the original hero.
  let covered = false;
  function setCovered(next){
    if(covered===next) return;
    covered=next;
    if(!covered && globalEnabled){
      for(const c of controllers) c.onUncover?.();
    }
  }
  const controllers = [];

  function readPalette(){
    const st = getComputedStyle(document.documentElement);
    const isLight = document.documentElement.dataset.theme === 'light';
    const a = (st.getPropertyValue('--accent-rgb') || (isLight ? '150,112,48' : '223,192,124')).trim();
    const b = (st.getPropertyValue('--accent-b-rgb') || (isLight ? '98,64,138' : '185,159,226')).trim();
    return { isLight, a, b, rgba: (rgb, op) => `rgba(${rgb},${op})` };
  }

  function fitCanvas(canvas){
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    const w = Math.max(1, canvas.clientWidth || canvas.parentElement?.clientWidth || window.innerWidth);
    const h = Math.max(1, canvas.clientHeight || canvas.parentElement?.clientHeight || window.innerHeight);
    if(canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)){
      canvas.width = Math.round(w * dpr);
      canvas.height = Math.round(h * dpr);
    }
    const ctx = canvas.getContext('2d');
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    return { ctx, w, h, dpr };
  }

  function setEnabled(on){
    globalEnabled = !!on;
    document.body.classList.toggle('fx-off', !globalEnabled);
    for(const c of controllers) if(c.onToggle) c.onToggle(globalEnabled);
  }

  function drawRipple(ctx, r, pal){
    const p = r.t / r.max;
    const rad = r.r0 + (r.r1 - r.r0) * (1 - Math.pow(1 - p, 3));
    const alpha = (1 - p) * (pal.isLight ? 0.52 : 0.65);
    ctx.save();
    ctx.translate(r.x, r.y);
    ctx.strokeStyle = pal.rgba(pal.a, alpha.toFixed(3));
    ctx.lineWidth = 1.2 * (1 - p * 0.5);
    ctx.beginPath();
    ctx.arc(0, 0, rad, 0, Math.PI * 2);
    ctx.stroke();

    if(r.glyph){
      const gr = rad * 0.68;
      ctx.rotate(p * 0.45);
      ctx.strokeStyle = pal.rgba(pal.b, (alpha * 0.72).toFixed(3));
      ctx.lineWidth = 0.9;
      ctx.beginPath();
      ctx.moveTo(0, -gr); ctx.lineTo(gr * 0.72, 0); ctx.lineTo(0, gr); ctx.lineTo(-gr * 0.72, 0); ctx.closePath();
      ctx.stroke();
    }
    ctx.restore();
  }

  function drawDiamondStar(ctx, x, y, r, color, glowAlpha){
    ctx.save();
    ctx.fillStyle = color;
    ctx.beginPath();
    ctx.arc(x, y, r, 0, Math.PI * 2);
    ctx.fill();
    if(glowAlpha > 0){
      const f = r * 2.8;
      ctx.strokeStyle = color;
      ctx.globalAlpha = glowAlpha;
      ctx.lineWidth = 0.75;
      ctx.beginPath();
      ctx.moveTo(x - f, y); ctx.lineTo(x + f, y);
      ctx.moveTo(x, y - f); ctx.lineTo(x, y + f);
      ctx.stroke();
    }
    ctx.restore();
  }

  /* 1. 全局静谧背景星尘（极低存在感，不抢阅读焦点） */
  function initAmbientSky(canvas){
    if(!canvas) return;
    let w = window.innerWidth, h = window.innerHeight;
    let ctx = fitCanvas(canvas).ctx;
    const count = 48;
    const motes = Array.from({ length: count }, (_, i) => ({
      x: Math.random() * w,
      y: Math.random() * h,
      vx: (Math.random() - 0.5) * 0.16,
      vy: -0.05 - Math.random() * 0.12,
      r: 0.7 + Math.random() * 1.45,
      ph: Math.random() * Math.PI * 2,
      sp: 0.008 + Math.random() * 0.012,
      alt: i % 3 === 0
    }));
    let meteor = null;
    let tick = 0;

    function resize(){
      const res = fitCanvas(canvas);
      ctx = res.ctx; w = res.w; h = res.h;
    }
    window.addEventListener('resize', resize);

    function drawStatic(){
      ctx.clearRect(0, 0, w, h);
      if(!globalEnabled) return;
      const pal = readPalette();
      for(const m of motes){
        ctx.fillStyle = pal.rgba(m.alt ? pal.b : pal.a, pal.isLight ? 0.16 : 0.24);
        ctx.beginPath(); ctx.arc(m.x, m.y, m.r, 0, Math.PI * 2); ctx.fill();
      }
    }

    let raf = 0;
    function step(){
      raf = 0;
      if(covered || document.hidden || !globalEnabled) return;
      const pal = readPalette();
      ctx.clearRect(0, 0, w, h);
      tick++;

      for(const m of motes){
        m.x += m.vx; m.y += m.vy; m.ph += m.sp;
        if(m.y < -12){ m.y = h + 12; m.x = Math.random() * w; }
        if(m.x < -12) m.x = w + 12;
        if(m.x > w + 12) m.x = -12;
        const tw = 0.45 + 0.55 * Math.sin(m.ph);
        const op = (pal.isLight ? 0.10 : 0.14) + tw * (pal.isLight ? 0.15 : 0.28);
        ctx.fillStyle = pal.rgba(m.alt ? pal.b : pal.a, op.toFixed(3));
        ctx.beginPath();
        ctx.arc(m.x, m.y, m.r * (0.85 + tw * 0.25), 0, Math.PI * 2);
        ctx.fill();
      }

      // 黛夜模式下偶发极克制的流星（~18秒一次）
      if(!pal.isLight && !REDUCED){
        if(!meteor && tick % 1080 === 420){
          meteor = {
            x: Math.random() * w * 0.65 + w * 0.12,
            y: Math.random() * h * 0.28,
            vx: 4.8 + Math.random() * 2.2,
            vy: 2.1 + Math.random() * 1.1,
            life: 0, max: 52
          };
        }
        if(meteor){
          meteor.x += meteor.vx; meteor.y += meteor.vy; meteor.life++;
          const p = meteor.life / meteor.max;
          const op = Math.sin(p * Math.PI) * 0.42;
          const tx = meteor.x - meteor.vx * 16, ty = meteor.y - meteor.vy * 16;
          const grad = ctx.createLinearGradient(meteor.x, meteor.y, tx, ty);
          grad.addColorStop(0, pal.rgba(pal.a, op.toFixed(3)));
          grad.addColorStop(1, pal.rgba(pal.a, '0'));
          ctx.strokeStyle = grad; ctx.lineWidth = 1.15;
          ctx.beginPath(); ctx.moveTo(meteor.x, meteor.y); ctx.lineTo(tx, ty); ctx.stroke();
          if(meteor.life >= meteor.max) meteor = null;
        }
      }

      if(!REDUCED) raf = requestAnimationFrame(step);
    }

    const ctrl = {
      onUncover: () => ctrl.onToggle(true),
      onToggle: on => { if(on){ resize(); REDUCED ? drawStatic() : (!raf && step()); } else { ctx.clearRect(0, 0, w, h); } }
    };
    controllers.push(ctrl);
    document.addEventListener('visibilitychange', () => {
      if(!document.hidden && globalEnabled && !REDUCED && !raf) step();
    });
    if(REDUCED) drawStatic(); else step();
  }

  /* 2. 序章 Hero 穷观阵浑天星盘 */
  function initHeroAstrolabe(canvas, host){
    if(!canvas || !host) return { pulse(){} };
    let { ctx, w, h } = fitCanvas(canvas);
    const ptr = { x: w * 0.56, y: h * 0.5, active: false, tx: 0, ty: 0 };
    const ripples = [];
    const sparks = [];
    let angle = 0;
    let pulseBoost = 0;

    const orbiters = Array.from({ length: 82 }, (_, i) => ({
      r: 42 + Math.random() * 215,
      a: Math.random() * Math.PI * 2,
      sp: (0.0009 + Math.random() * 0.0022) * (i % 3 === 0 ? -1 : 1),
      tilt: 0.42 + (i % 5) * 0.14,
      rot: ((i % 4) - 1.5) * 0.28,
      sz: 0.9 + Math.random() * 1.9,
      alt: i % 3 === 0,
      ph: Math.random() * Math.PI * 2,
      ox: 0, oy: 0
    }));

    function spawnRipple(x, y, glyph = true){
      ripples.push({ x, y, r0: 8, r1: Math.min(w, h) * 0.36, t: 0, max: 62, glyph });
      for(let i = 0; i < 12; i++){
        const ang = (Math.PI * 2 * i) / 12 + (Math.random() - 0.5) * 0.3;
        const spd = 0.8 + Math.random() * 1.9;
        sparks.push({ x, y, vx: Math.cos(ang) * spd, vy: Math.sin(ang) * spd, life: 0, max: 44 + Math.random() * 18, alt: i % 3 === 0 });
      }
      pulseBoost = Math.min(1.8, pulseBoost + 0.8);
    }

    host.addEventListener('pointermove', ev => {
      const rect = canvas.getBoundingClientRect();
      ptr.x = ev.clientX - rect.left;
      ptr.y = ev.clientY - rect.top;
      ptr.active = true;
      ptr.tx = (ptr.x / w - 0.5) * 18;
      ptr.ty = (ptr.y / h - 0.5) * 12;
    });
    host.addEventListener('pointerleave', () => { ptr.active = false; ptr.tx = 0; ptr.ty = 0; });
    canvas.addEventListener('pointerdown', ev => {
      const rect = canvas.getBoundingClientRect();
      spawnRipple(ev.clientX - rect.left, ev.clientY - rect.top, true);
    });

    function resize(){ const res = fitCanvas(canvas); ctx = res.ctx; w = res.w; h = res.h; }
    window.addEventListener('resize', resize);

    let px = 0, py = 0, raf = 0;
    function center(){
      return { cx: w > 900 ? w * 0.58 : w * 0.5, cy: h * 0.5 };
    }

    function drawFrame(){
      const pal = readPalette();
      ctx.clearRect(0, 0, w, h);
      const { cx: bx, cy: by } = center();
      px += (ptr.tx - px) * 0.045;
      py += (ptr.ty - py) * 0.045;
      const cx = bx + px * 0.65;
      const cy = by + py * 0.65;
      const scale = Math.min(w, h) / 480;
      const baseR = 178 * Math.max(0.75, Math.min(1.22, scale));

      pulseBoost *= 0.96;
      angle += (0.0022 + pulseBoost * 0.006);

      // 柔和核心光晕
      const aura = ctx.createRadialGradient(cx, cy, 4, cx, cy, baseR * 1.45);
      aura.addColorStop(0, pal.rgba(pal.a, pal.isLight ? 0.14 : 0.16));
      aura.addColorStop(0.45, pal.rgba(pal.b, pal.isLight ? 0.05 : 0.08));
      aura.addColorStop(1, pal.rgba(pal.a, 0));
      ctx.fillStyle = aura;
      ctx.beginPath(); ctx.arc(cx, cy, baseR * 1.45, 0, Math.PI * 2); ctx.fill();

      // 外刻度罗盘环
      ctx.save();
      ctx.translate(cx, cy);
      ctx.strokeStyle = pal.rgba(pal.a, pal.isLight ? 0.28 : 0.24);
      ctx.lineWidth = 1;
      ctx.setLineDash([4, 9]);
      ctx.beginPath(); ctx.arc(0, 0, baseR, 0, Math.PI * 2); ctx.stroke();
      ctx.setLineDash([]);

      // 精细刻度
      ctx.save();
      ctx.rotate(angle * 0.25);
      ctx.strokeStyle = pal.rgba(pal.a, pal.isLight ? 0.34 : 0.28);
      for(let i = 0; i < 36; i++){
        const a = (i * Math.PI) / 18;
        const len = i % 9 === 0 ? 11 : (i % 3 === 0 ? 6 : 3);
        ctx.beginPath();
        ctx.moveTo(Math.cos(a) * (baseR - len * 0.5), Math.sin(a) * (baseR - len * 0.5));
        ctx.lineTo(Math.cos(a) * (baseR + len * 0.5), Math.sin(a) * (baseR + len * 0.5));
        ctx.stroke();
      }
      ctx.restore();

      // 倾角星轨椭圆 1
      ctx.save();
      ctx.rotate(-0.42 + angle * 0.45);
      ctx.strokeStyle = pal.rgba(pal.a, pal.isLight ? 0.38 : 0.34);
      ctx.lineWidth = 1.15;
      ctx.beginPath(); ctx.ellipse(0, 0, baseR * 0.96, baseR * 0.38, 0, 0, Math.PI * 2); ctx.stroke();
      const ex1 = Math.cos(angle * 2.1) * baseR * 0.96, ey1 = Math.sin(angle * 2.1) * baseR * 0.38;
      drawDiamondStar(ctx, ex1, ey1, 3.6, pal.rgba(pal.a, pal.isLight ? 0.9 : 0.95), 0.7);
      ctx.restore();

      // 倾角星轨椭圆 2
      ctx.save();
      ctx.rotate(0.68 - angle * 0.32);
      ctx.strokeStyle = pal.rgba(pal.b, pal.isLight ? 0.32 : 0.30);
      ctx.lineWidth = 1;
      ctx.beginPath(); ctx.ellipse(0, 0, baseR * 0.80, baseR * 0.46, 0, 0, Math.PI * 2); ctx.stroke();
      const ex2 = Math.cos(-angle * 1.6) * baseR * 0.80, ey2 = Math.sin(-angle * 1.6) * baseR * 0.46;
      drawDiamondStar(ctx, ex2, ey2, 2.8, pal.rgba(pal.b, pal.isLight ? 0.82 : 0.9), 0.55);
      ctx.restore();

      // 内层法眼菱印
      ctx.save();
      ctx.rotate(-angle * 0.18);
      ctx.strokeStyle = pal.rgba(pal.a, pal.isLight ? 0.44 : 0.42);
      ctx.fillStyle = pal.rgba(pal.a, pal.isLight ? 0.06 : 0.05);
      ctx.lineWidth = 1.2;
      const dr = baseR * 0.25;
      ctx.beginPath();
      ctx.moveTo(0, -dr * 1.25); ctx.lineTo(dr * 0.82, 0); ctx.lineTo(0, dr * 1.25); ctx.lineTo(-dr * 0.82, 0); ctx.closePath();
      ctx.fill(); ctx.stroke();
      ctx.restore();
      drawDiamondStar(ctx, 0, 0, 4.2 + pulseBoost * 1.6, pal.rgba(pal.a, 0.92), 0.75);
      ctx.restore();

      // 轨道星尘
      for(const o of orbiters){
        o.a += o.sp * (1 + pulseBoost * 2.2);
        o.ph += 0.025;
        const rr = o.r * Math.max(0.75, Math.min(1.18, scale));
        let lx = Math.cos(o.a) * rr;
        let ly = Math.sin(o.a) * rr * o.tilt;
        const cosR = Math.cos(o.rot), sinR = Math.sin(o.rot);
        let x = cx + lx * cosR - ly * sinR;
        let y = cy + lx * sinR + ly * cosR;
        if(ptr.active){
          const dx = ptr.x - x, dy = ptr.y - y;
          const d = Math.hypot(dx, dy);
          if(d < 130 && d > 1){
            const pull = (1 - d / 130) * 14;
            o.ox += (dx / d * pull - o.ox) * 0.08;
            o.oy += (dy / d * pull - o.oy) * 0.08;
          } else { o.ox *= 0.92; o.oy *= 0.92; }
        } else { o.ox *= 0.92; o.oy *= 0.92; }
        x += o.ox; y += o.oy;
        const op = (0.28 + 0.55 * (0.5 + 0.5 * Math.sin(o.ph))) * (pal.isLight ? 0.65 : 0.85);
        ctx.fillStyle = pal.rgba(o.alt ? pal.b : pal.a, op.toFixed(3));
        ctx.beginPath(); ctx.arc(x, y, o.sz, 0, Math.PI * 2); ctx.fill();
      }

      // 扩散涟漪与星火
      for(let i = ripples.length - 1; i >= 0; i--){
        const rp = ripples[i]; rp.t++;
        drawRipple(ctx, rp, pal);
        if(rp.t >= rp.max) ripples.splice(i, 1);
      }
      for(let i = sparks.length - 1; i >= 0; i--){
        const sp = sparks[i]; sp.life++;
        sp.x += sp.vx; sp.y += sp.vy; sp.vx *= 0.96; sp.vy *= 0.96;
        const op = (1 - sp.life / sp.max) * 0.8;
        ctx.fillStyle = pal.rgba(sp.alt ? pal.b : pal.a, op.toFixed(3));
        ctx.beginPath(); ctx.arc(sp.x, sp.y, 1.6, 0, Math.PI * 2); ctx.fill();
        if(sp.life >= sp.max) sparks.splice(i, 1);
      }
    }

    function step(){
      raf = 0;
      if(covered || document.hidden || host.closest('section')?.hidden) return;
      if(globalEnabled) drawFrame(); else ctx.clearRect(0, 0, w, h);
      if(!REDUCED) raf = requestAnimationFrame(step);
    }

    function wake(){
      resize();
      if(REDUCED){ if(globalEnabled) drawFrame(); return; }
      if(!raf) step();
    }

    const ctrl = { onToggle: () => wake(), wake };
    controllers.push(ctrl);
    document.addEventListener('visibilitychange', () => { if(!document.hidden) wake(); });
    wake();
    return {
      wake,
      pulse: () => {
        const { cx, cy } = center();
        spawnRipple(cx, cy, true);
        wake();
      }
    };
  }

  /* 3. 观星台全功能交互星盘（凝星 / 拨弦 / 织阵 + 卜签收束动画） */
  function initPlayAstrolabe(canvas){
    if(!canvas) return null;
    let { ctx, w, h } = fitCanvas(canvas);
    let mode = 'weave'; // attract | repel | weave
    let density = 148;
    let preset = 'mist'; // quiet | mist | still
    const ptr = { x: w / 2, y: h / 2, active: false };
    const ripples = [];
    let angle = 0;
    let divining = false;
    let divineT = 0;
    let divineCb = null;
    let particles = [];

    function makeParticle(i){
      const cx = w / 2, cy = h / 2;
      const maxR = Math.min(w, h) * 0.46;
      const r = 40 + Math.random() * maxR;
      const a = Math.random() * Math.PI * 2;
      return {
        x: cx + Math.cos(a) * r,
        y: cy + Math.sin(a) * r * 0.72,
        vx: (Math.random() - 0.5) * 0.5,
        vy: (Math.random() - 0.5) * 0.5,
        homeR: r,
        homeA: a,
        sp: (0.0014 + Math.random() * 0.0026) * (i % 3 === 0 ? -1 : 1),
        sz: 1.2 + Math.random() * 2.0,
        alt: i % 3 === 0,
        ph: Math.random() * Math.PI * 2
      };
    }

    function rebuild(){
      particles = Array.from({ length: density }, (_, i) => makeParticle(i));
    }
    rebuild();

    function resize(){
      const res = fitCanvas(canvas);
      ctx = res.ctx; w = res.w; h = res.h;
    }
    window.addEventListener('resize', resize);

    canvas.addEventListener('pointermove', ev => {
      const rect = canvas.getBoundingClientRect();
      ptr.x = ev.clientX - rect.left;
      ptr.y = ev.clientY - rect.top;
      ptr.active = true;
    });
    canvas.addEventListener('pointerleave', () => { ptr.active = false; });
    canvas.addEventListener('pointerdown', ev => {
      const rect = canvas.getBoundingClientRect();
      const x = ev.clientX - rect.left, y = ev.clientY - rect.top;
      ripples.push({ x, y, r0: 6, r1: 180, t: 0, max: 58, glyph: true });
      for(const p of particles){
        const dx = p.x - x, dy = p.y - y;
        const d = Math.hypot(dx, dy);
        if(d < 200 && d > 1){
          const force = (1 - d / 200) * (mode === 'attract' ? -3.4 : 4.2);
          p.vx += (dx / d) * force;
          p.vy += (dy / d) * force;
        }
      }
    });

    let raf = 0;
    function drawFrame(){
      const pal = readPalette();
      ctx.clearRect(0, 0, w, h);
      const cx = w / 2, cy = h / 2;
      const baseR = Math.min(w, h) * 0.36;

      let speedMul = preset === 'still' ? 0.15 : (preset === 'quiet' ? 0.55 : 1);
      if(divining){
        divineT++;
        speedMul = 3.8 * Math.sin(Math.min(1, divineT / 48) * Math.PI) + 0.6;
        if(divineT === 40){
          ripples.push({ x: cx, y: cy, r0: 10, r1: Math.min(w, h) * 0.62, t: 0, max: 66, glyph: true });
          for(const p of particles){
            const dx = p.x - cx, dy = p.y - cy;
            const d = Math.max(1, Math.hypot(dx, dy));
            p.vx += (dx / d) * (3.6 + Math.random() * 2.2);
            p.vy += (dy / d) * (3.6 + Math.random() * 2.2);
          }
        }
        if(divineT >= 46){
          divining = false; divineT = 0;
          const cb = divineCb; divineCb = null;
          if(cb) cb();
        }
      }
      angle += 0.003 * speedMul;

      // 中心星盘底图
      ctx.save();
      ctx.translate(cx, cy);
      const aura = ctx.createRadialGradient(0, 0, 2, 0, 0, baseR * 1.4);
      aura.addColorStop(0, pal.rgba(pal.a, pal.isLight ? 0.14 : 0.18));
      aura.addColorStop(0.55, pal.rgba(pal.b, pal.isLight ? 0.05 : 0.07));
      aura.addColorStop(1, pal.rgba(pal.a, 0));
      ctx.fillStyle = aura;
      ctx.beginPath(); ctx.arc(0, 0, baseR * 1.4, 0, Math.PI * 2); ctx.fill();

      ctx.strokeStyle = pal.rgba(pal.a, pal.isLight ? 0.24 : 0.20);
      ctx.lineWidth = 1;
      ctx.setLineDash([4, 8]);
      ctx.beginPath(); ctx.arc(0, 0, baseR, 0, Math.PI * 2); ctx.stroke();
      ctx.setLineDash([]);
      ctx.beginPath(); ctx.arc(0, 0, baseR * 0.62, 0, Math.PI * 2); ctx.stroke();

      ctx.save();
      ctx.rotate(angle);
      ctx.strokeStyle = pal.rgba(pal.a, pal.isLight ? 0.34 : 0.30);
      ctx.lineWidth = 1.05;
      ctx.beginPath(); ctx.ellipse(0, 0, baseR * 1.12, baseR * 0.36, 0, 0, Math.PI * 2); ctx.stroke();
      ctx.restore();

      ctx.save();
      ctx.rotate(-angle * 0.72 + 1.1);
      ctx.strokeStyle = pal.rgba(pal.b, pal.isLight ? 0.28 : 0.26);
      ctx.lineWidth = 0.95;
      ctx.beginPath(); ctx.ellipse(0, 0, baseR * 0.94, baseR * 0.48, 0, 0, Math.PI * 2); ctx.stroke();
      ctx.restore();

      // 阵心
      const dr = 22 + (divining ? Math.sin(divineT * 0.35) * 6 : 0);
      ctx.strokeStyle = pal.rgba(pal.a, pal.isLight ? 0.56 : 0.52);
      ctx.fillStyle = pal.rgba(pal.a, pal.isLight ? 0.08 : 0.07);
      ctx.beginPath();
      ctx.moveTo(0, -dr * 1.3); ctx.lineTo(dr * 0.85, 0); ctx.lineTo(0, dr * 1.3); ctx.lineTo(-dr * 0.85, 0); ctx.closePath();
      ctx.fill(); ctx.stroke();
      drawDiamondStar(ctx, 0, 0, 4.5 + (divining ? 2.2 : 0), pal.rgba(pal.a, 0.95), 0.72);
      ctx.restore();

      // 粒子运动与交互
      for(const p of particles){
        p.homeA += p.sp * speedMul;
        p.ph += 0.028;
        let tx = cx + Math.cos(p.homeA) * p.homeR;
        let ty = cy + Math.sin(p.homeA) * p.homeR * 0.68;

        if(divining && divineT < 40){
          tx = cx; ty = cy;
          p.vx += (tx - p.x) * 0.018;
          p.vy += (ty - p.y) * 0.018;
        } else {
          p.vx += (tx - p.x) * 0.0045;
          p.vy += (ty - p.y) * 0.0045;
        }

        if(ptr.active && !divining){
          const dx = ptr.x - p.x, dy = ptr.y - p.y;
          const d = Math.hypot(dx, dy);
          if(d < 165 && d > 1){
            const s = (1 - d / 165);
            if(mode === 'attract'){
              p.vx += (dx / d) * s * 0.42 - (dy / d) * s * 0.22;
              p.vy += (dy / d) * s * 0.42 + (dx / d) * s * 0.22;
            } else if(mode === 'repel'){
              p.vx -= (dx / d) * s * 0.78;
              p.vy -= (dy / d) * s * 0.78;
            }
          }
        }

        p.vx *= 0.90; p.vy *= 0.90;
        p.x += p.vx; p.y += p.vy;
      }

      // 织阵模式（或指针附近的微弱连线）
      if(mode === 'weave' || ptr.active){
        const linkDist = mode === 'weave' ? 76 : 58;
        const limit = Math.min(particles.length, mode === 'weave' ? 160 : 90);
        ctx.lineWidth = 0.75;
        for(let i = 0; i < limit; i++){
          const a = particles[i];
          const nearPtrA = ptr.active && Math.hypot(a.x - ptr.x, a.y - ptr.y) < 190;
          if(mode !== 'weave' && !nearPtrA) continue;
          for(let j = i + 1; j < limit; j++){
            const b = particles[j];
            const d = Math.hypot(a.x - b.x, a.y - b.y);
            if(d < linkDist){
              const alpha = (1 - d / linkDist) * (nearPtrA ? (pal.isLight ? 0.34 : 0.42) : (pal.isLight ? 0.10 : 0.14));
              ctx.strokeStyle = pal.rgba(nearPtrA ? pal.a : pal.b, alpha.toFixed(3));
              ctx.beginPath(); ctx.moveTo(a.x, a.y); ctx.lineTo(b.x, b.y); ctx.stroke();
            }
          }
        }
      }

      // 绘制星尘粒子
      for(const p of particles){
        const tw = 0.48 + 0.52 * Math.sin(p.ph);
        const col = pal.rgba(p.alt ? pal.b : pal.a, ((pal.isLight ? 0.38 : 0.42) + tw * 0.45).toFixed(3));
        ctx.fillStyle = col;
        ctx.beginPath(); ctx.arc(p.x, p.y, p.sz * (0.8 + tw * 0.25), 0, Math.PI * 2); ctx.fill();
      }

      // 涟漪
      for(let i = ripples.length - 1; i >= 0; i--){
        const rp = ripples[i]; rp.t++;
        drawRipple(ctx, rp, pal);
        if(rp.t >= rp.max) ripples.splice(i, 1);
      }
    }

    function step(){
      raf = 0;
      if(document.hidden || canvas.closest('section')?.hidden || canvas.closest('details:not([open])')) return;
      drawFrame();
      if(!REDUCED) raf = requestAnimationFrame(step);
    }
    function wake(){ resize(); if(REDUCED) drawFrame(); else if(!raf) step(); }

    controllers.push({ wake });
    document.addEventListener('visibilitychange', () => { if(!document.hidden) wake(); });
    wake();

    return {
      wake,
      setMode: m => { mode = m; },
      setPreset: p => {
        preset = p;
        density = p === 'quiet' ? 88 : (p === 'still' ? 110 : 148);
        rebuild();
        wake();
      },
      setDensity: n => { density = Math.max(40, Math.min(220, n)); rebuild(); wake(); },
      castDivination: cb => {
        if(divining) return;
        if(REDUCED){ cb && cb(); return; }
        divining = true; divineT = 0; divineCb = cb;
        wake();
      }
    };
  }

  /* 4. 星图 SVG 背后的微弱动态星空 / 宣纸金箔底衬 */
  function initTreeBackdrop(canvas, stage){
    if(!canvas || !stage) return { wake(){} };
    let { ctx, w, h } = fitCanvas(canvas);
    const stars = Array.from({ length: 92 }, (_, i) => ({
      x: Math.random(),
      y: Math.random(),
      r: 0.6 + (i % 4) * 0.36,
      ph: Math.random() * Math.PI * 2,
      sp: 0.012 + Math.random() * 0.018,
      depth: 0.25 + (i % 3) * 0.35,
      alt: i % 5 === 0
    }));
    const ptr = { tx: 0, ty: 0, x: 0, y: 0 };
    stage.addEventListener('pointermove', ev => {
      const r = stage.getBoundingClientRect();
      ptr.tx = ((ev.clientX - r.left) / r.width - 0.5) * 14;
      ptr.ty = ((ev.clientY - r.top) / r.height - 0.5) * 10;
    });
    stage.addEventListener('pointerleave', () => { ptr.tx = 0; ptr.ty = 0; });

    function resize(){ const res = fitCanvas(canvas); ctx = res.ctx; w = res.w; h = res.h; }
    window.addEventListener('resize', resize);

    let raf = 0;
    function drawFrame(){
      const pal = readPalette();
      ctx.clearRect(0, 0, w, h);
      ptr.x += (ptr.tx - ptr.x) * 0.05;
      ptr.y += (ptr.ty - ptr.y) * 0.05;
      for(const s of stars){
        s.ph += s.sp;
        const tw = 0.4 + 0.6 * Math.sin(s.ph);
        const x = s.x * w + ptr.x * s.depth;
        const y = s.y * h + ptr.y * s.depth;
        const op = (pal.isLight ? 0.14 : 0.16) + tw * (pal.isLight ? 0.24 : 0.40);
        ctx.fillStyle = pal.rgba(s.alt ? pal.b : pal.a, op.toFixed(3));
        ctx.beginPath(); ctx.arc(x, y, s.r, 0, Math.PI * 2); ctx.fill();
      }
    }
    function step(){
      raf = 0;
      if(document.hidden || stage.closest('section')?.hidden) return;
      if(globalEnabled) drawFrame(); else ctx.clearRect(0, 0, w, h);
      if(!REDUCED) raf = requestAnimationFrame(step);
    }
    function wake(){ resize(); if(REDUCED){ if(globalEnabled) drawFrame(); } else if(!raf) step(); }
    controllers.push({ onToggle: wake, wake });
    document.addEventListener('visibilitychange', () => { if(!document.hidden) wake(); });
    wake();
    return { wake };
  }

  return { setCovered, initAmbientSky, initHeroAstrolabe, initPlayAstrolabe, initTreeBackdrop, setEnabled, readPalette };
})();
