(() => {
  "use strict";

  /**
   * Refined, low-CPU theme-specific ambient canvas engine for Fu Xuan's Light-Glass UI.
   * Strictly atmospheric (low alpha, edge-biased, pauses when tab/window is hidden).
   */
  class AmbientEngine {
    constructor(canvas) {
      this.canvas = canvas;
      this.ctx = canvas.getContext("2d");
      this.theme = "starlight";
      this.enabled = true;
      this.rafId = null;
      this.lastTs = 0;
      this.time = 0;
      this.width = 940;
      this.height = 660;
      this.particles = [];
      this.meteors = [];
      this.bursts = [];
      this.nextEventAt = 2.4;

      this.handleResize = this.resize.bind(this);
      this.handleVisibility = () => {
        if (document.hidden) this.stopLoop();
        else if (this.enabled) this.startLoop();
      };
      window.addEventListener("resize", this.handleResize);
      document.addEventListener("visibilitychange", this.handleVisibility);
      this.resize();
      this.seedParticles();
    }

    resize() {
      const dpr = Math.min(window.devicePixelRatio || 1, 2);
      const rect = this.canvas.getBoundingClientRect();
      this.width = Math.max(320, rect.width || window.innerWidth);
      this.height = Math.max(240, rect.height || window.innerHeight);
      this.canvas.width = Math.round(this.width * dpr);
      this.canvas.height = Math.round(this.height * dpr);
      this.ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    }

    setTheme(themeId) {
      this.theme = themeId || "starlight";
      this.meteors = [];
      this.bursts = [];
      this.nextEventAt = this.time + 1.8;
      this.seedParticles();
      this.renderFrame(0.016);
    }

    setEnabled(flag) {
      this.enabled = Boolean(flag);
      if (!this.enabled) {
        this.stopLoop();
        this.ctx.clearRect(0, 0, this.width, this.height);
      } else {
        this.startLoop();
      }
    }

    seedParticles() {
      this.particles = [];
      const count = this.theme === "moonpaper" ? 18 : 34;
      for (let i = 0; i < count; i++) {
        this.particles.push(this.makeParticle(true));
      }
    }

    makeParticle(initial = false) {
      const w = this.width;
      const h = this.height;
      // Bias slightly toward upper/outer margins to keep center text airy
      const x = Math.random() * w;
      const y = initial ? Math.random() * h : (this.isRisingTheme() ? h + 10 : -10);
      return {
        x,
        y,
        r: 0.9 + Math.random() * 1.9,
        vx: (Math.random() - 0.5) * 8,
        vy: this.isRisingTheme() ? -(8 + Math.random() * 14) : (6 + Math.random() * 12),
        phase: Math.random() * Math.PI * 2,
        speed: 0.8 + Math.random() * 1.4,
        alpha: 0.14 + Math.random() * 0.28,
        warm: Math.random() > 0.45,
      };
    }

    isRisingTheme() {
      return this.theme === "cn_new_year" || this.theme === "lantern_festival" || this.theme === "moonpaper";
    }

    startLoop() {
      if (this.rafId || !this.enabled || document.hidden) return;
      this.lastTs = performance.now();
      // Don't repaint a full high-DPI canvas at the monitor's gaming refresh rate.
      // Only the decorative layer uses this clock. Input and scrolling stay native.
      let nextFrame = this.lastTs;
      const tick = (now) => {
        if (now + 0.5 >= nextFrame) {
          const period = 1000 / (document.hasFocus() ? 30 : 15);
          const dt = Math.min(0.1, Math.max(0.001, (now - this.lastTs) / 1000));
          this.lastTs = now;
          nextFrame = Math.max(nextFrame + period, now + period * 0.5);
          this.renderFrame(dt);
        }
        if (this.enabled && !document.hidden) {
          this.rafId = requestAnimationFrame(tick);
        } else {
          this.rafId = null;
        }
      };
      this.rafId = requestAnimationFrame(tick);
    }

    stopLoop() {
      if (this.rafId) {
        cancelAnimationFrame(this.rafId);
        this.rafId = null;
      }
    }

    spawnEvent() {
      if (this.theme === "starlight" || this.theme === "qixi") {
        // Ultra-fine diagonal shooting star in upper-right sky
        this.meteors.push({
          x: this.width * (0.45 + Math.random() * 0.45),
          y: 52 + Math.random() * (this.height * 0.24),
          vx: -(190 + Math.random() * 90),
          vy: 75 + Math.random() * 45,
          life: 0,
          maxLife: 0.85 + Math.random() * 0.35,
          len: 52 + Math.random() * 34,
        });
      } else if (this.theme === "cn_new_year") {
        // Soft, low-saturation distant golden firework bloom in upper-right
        const cx = this.width * (0.64 + Math.random() * 0.26);
        const cy = 84 + Math.random() * (this.height * 0.24);
        const rays = [];
        const n = 14;
        for (let i = 0; i < n; i++) {
          const ang = (Math.PI * 2 * i) / n + (Math.random() - 0.5) * 0.16;
          const spd = 28 + Math.random() * 24;
          rays.push({ ang, spd });
        }
        this.bursts.push({ cx, cy, rays, life: 0, maxLife: 1.65 });
      }
    }

    renderFrame(dt) {
      this.time += dt;
      const ctx = this.ctx;
      const w = this.width;
      const h = this.height;
      ctx.clearRect(0, 0, w, h);

      if (this.time >= this.nextEventAt) {
        this.spawnEvent();
        this.nextEventAt = this.time + 3.2 + Math.random() * 2.8;
      }

      if (this.theme === "dragon_boat") {
        this.drawWaterRipples(ctx, w, h);
      } else if (this.theme === "mid_autumn") {
        this.drawCloudWisps(ctx, w, h);
      } else if (this.theme === "qixi") {
        this.drawMilkyWayBand(ctx, w, h);
      }

      this.drawParticles(ctx, dt, w, h);
      this.drawMeteors(ctx, dt);
      this.drawBursts(ctx, dt);
    }

    drawParticles(ctx, dt, w, h) {
      for (let i = 0; i < this.particles.length; i++) {
        const p = this.particles[i];
        p.phase += dt * p.speed;

        if (this.theme === "starlight" || this.theme === "qixi") {
          p.x += p.vx * dt * 0.15;
          p.y += Math.sin(p.phase) * 0.08;
        } else if (this.theme === "mid_autumn") {
          // Gentle drifting osmanthus petals
          p.x += (Math.sin(p.phase) * 10 - 6) * dt;
          p.y += p.vy * dt * 0.65;
        } else {
          p.x += Math.sin(p.phase) * 8 * dt;
          p.y += p.vy * dt;
        }

        if (p.y < -16 || p.y > h + 16 || p.x < -16 || p.x > w + 16) {
          this.particles[i] = this.makeParticle(false);
          continue;
        }

        const twinkle = 0.55 + 0.45 * Math.sin(p.phase * 1.4);
        const a = p.alpha * twinkle;

        if (this.theme === "moonpaper") {
          ctx.fillStyle = p.warm ? `rgba(166, 133, 69, ${a * 0.85})` : `rgba(115, 90, 153, ${a * 0.7})`;
        } else if (this.theme === "cn_new_year") {
          ctx.fillStyle = p.warm ? `rgba(235, 208, 148, ${a})` : `rgba(218, 110, 92, ${a * 0.9})`;
        } else if (this.theme === "lantern_festival") {
          ctx.fillStyle = p.warm ? `rgba(242, 202, 136, ${a * 1.1})` : `rgba(224, 132, 122, ${a * 0.85})`;
        } else if (this.theme === "dragon_boat") {
          ctx.fillStyle = p.warm ? `rgba(162, 212, 194, ${a * 0.85})` : `rgba(216, 200, 140, ${a * 0.75})`;
        } else if (this.theme === "mid_autumn") {
          ctx.fillStyle = `rgba(237, 211, 148, ${a * 0.95})`;
        } else if (this.theme === "qixi") {
          ctx.fillStyle = p.warm ? `rgba(180, 206, 255, ${a})` : `rgba(196, 166, 250, ${a})`;
        } else {
          ctx.fillStyle = p.warm ? `rgba(223, 199, 148, ${a})` : `rgba(182, 172, 232, ${a * 0.9})`;
        }

        ctx.beginPath();
        if (this.theme === "lantern_festival" && p.warm) {
          // Tiny warm lantern mote
          ctx.ellipse(p.x, p.y, p.r * 1.1, p.r * 1.5, 0, 0, Math.PI * 2);
        } else if (this.theme === "mid_autumn") {
          // Tiny osmanthus petal
          ctx.ellipse(p.x, p.y, p.r * 1.35, p.r * 0.7, p.phase * 0.5, 0, Math.PI * 2);
        } else {
          ctx.arc(p.x, p.y, p.r, 0, Math.PI * 2);
        }
        ctx.fill();
      }
    }

    drawMeteors(ctx, dt) {
      for (let i = this.meteors.length - 1; i >= 0; i--) {
        const m = this.meteors[i];
        m.life += dt;
        m.x += m.vx * dt;
        m.y += m.vy * dt;
        if (m.life >= m.maxLife) {
          this.meteors.splice(i, 1);
          continue;
        }
        const prog = m.life / m.maxLife;
        const alpha = Math.sin(prog * Math.PI) * 0.42;
        const mag = Math.hypot(m.vx, m.vy) || 1;
        const tx = m.x - (m.vx / mag) * m.len;
        const ty = m.y - (m.vy / mag) * m.len;
        const grad = ctx.createLinearGradient(m.x, m.y, tx, ty);
        grad.addColorStop(0, `rgba(235, 224, 200, ${alpha})`);
        grad.addColorStop(1, "rgba(235, 224, 200, 0)");
        ctx.strokeStyle = grad;
        ctx.lineWidth = 1.25;
        ctx.beginPath();
        ctx.moveTo(m.x, m.y);
        ctx.lineTo(tx, ty);
        ctx.stroke();
      }
    }

    drawBursts(ctx, dt) {
      for (let i = this.bursts.length - 1; i >= 0; i--) {
        const b = this.bursts[i];
        b.life += dt;
        if (b.life >= b.maxLife) {
          this.bursts.splice(i, 1);
          continue;
        }
        const p = b.life / b.maxLife;
        const ease = 1 - Math.pow(1 - p, 2.4);
        const alpha = (1 - p) * 0.34;
        for (const ray of b.rays) {
          const dist = ray.spd * ease * 1.4;
          const x = b.cx + Math.cos(ray.ang) * dist;
          const y = b.cy + Math.sin(ray.ang) * dist + p * p * 12;
          ctx.fillStyle = `rgba(238, 204, 138, ${alpha})`;
          ctx.beginPath();
          ctx.arc(x, y, 1.45 * (1 - p * 0.4), 0, Math.PI * 2);
          ctx.fill();
        }
      }
    }

    drawWaterRipples(ctx, w, h) {
      ctx.save();
      ctx.strokeStyle = "rgba(130, 198, 178, 0.08)";
      ctx.lineWidth = 1;
      for (let row = 0; row < 3; row++) {
        const baseY = h - 18 - row * 16;
        ctx.beginPath();
        for (let x = 210; x <= w; x += 18) {
          const y = baseY + Math.sin(x * 0.018 + this.time * 0.9 + row * 1.7) * 3.2;
          if (x === 210) ctx.moveTo(x, y);
          else ctx.lineTo(x, y);
        }
        ctx.stroke();
      }
      ctx.restore();
    }

    drawCloudWisps(ctx, w, h) {
      ctx.save();
      const shift = (this.time * 8) % (w + 260);
      const cx = w - shift + 120;
      const cy = 128;
      const grad = ctx.createRadialGradient(cx, cy, 8, cx, cy, 110);
      grad.addColorStop(0, "rgba(237, 211, 148, 0.07)");
      grad.addColorStop(1, "rgba(237, 211, 148, 0)");
      ctx.fillStyle = grad;
      ctx.fillRect(cx - 110, cy - 36, 220, 72);
      ctx.restore();
    }

    drawMilkyWayBand(ctx, w, h) {
      ctx.save();
      const pulse = 0.055 + 0.02 * Math.sin(this.time * 0.7);
      const grad = ctx.createLinearGradient(w * 0.35, 0, w, h * 0.65);
      grad.addColorStop(0, "rgba(154, 142, 242, 0)");
      grad.addColorStop(0.5, `rgba(154, 178, 250, ${pulse})`);
      grad.addColorStop(1, "rgba(154, 142, 242, 0)");
      ctx.fillStyle = grad;
      ctx.fillRect(0, 0, w, h);
      ctx.restore();
    }
  }

  window.FuXuanAmbientEngine = AmbientEngine;
})();
