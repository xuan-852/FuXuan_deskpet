// Pure ES Module 3D Starlight Renderer (depth-sorted perspective projection,
// translucent material layers, morph transition, phase playback, zero external CDN deps).

const TONE_HEX = {
  gold: { main: "#ffd27e", glow: "#fff6d1" },
  jade: { main: "#3ee6d8", glow: "#c9fff9" },
  violet: { main: "#a98bff", glow: "#e7deff" },
  rose: { main: "#ff8bcc", glow: "#ffdff1" },
  ice: { main: "#9fe8ff", glow: "#ebfaff" },
  amber: { main: "#ff9e4f", glow: "#ffe4c4" },
  crimson: { main: "#ff5b7f", glow: "#ffc6d3" },
};

function clamp01(v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
function lerp(a, b, t) { return a + (b - a) * t; }
function lerpVec3(a, b, t) { return [lerp(a[0], b[0], t), lerp(a[1], b[1], t), lerp(a[2], b[2], t)]; }
function smoothStep(t) { t = clamp01(t); return t * t * (3 - 2 * t); }

function degToRad(d) { return (d * Math.PI) / 180; }

function rotateEuler(vec, rotDeg) {
  let [x, y, z] = vec;
  const rx = degToRad(rotDeg[0] || 0);
  const ry = degToRad(rotDeg[1] || 0);
  const rz = degToRad(rotDeg[2] || 0);

  // X
  let cy = Math.cos(rx), sy = Math.sin(rx);
  let y1 = y * cy - z * sy;
  let z1 = y * sy + z * cy;
  y = y1; z = z1;

  // Y
  let cx = Math.cos(ry), sx = Math.sin(ry);
  let x2 = x * cx + z * sx;
  let z2 = -x * sx + z * cx;
  x = x2; z = z2;

  // Z
  let cz = Math.cos(rz), sz = Math.sin(rz);
  return [x * cz - y * sz, x * sz + y * cz, z];
}

function hexToRgba(hex, alpha) {
  const clean = hex.replace("#", "");
  const r = parseInt(clean.slice(0, 2), 16);
  const g = parseInt(clean.slice(2, 4), 16);
  const b = parseInt(clean.slice(4, 6), 16);
  return `rgba(${r}, ${g}, ${b}, ${clamp01(alpha).toFixed(3)})`;
}

export class StarStage3DRenderer {
  constructor(canvas, { onPhaseChange = null } = {}) {
    this.canvas = canvas;
    this.ctx = canvas.getContext("2d");
    this.onPhaseChange = onPhaseChange;

    this.scene = null;
    this.runtimeNodes = new Map();
    this.runtimeEdges = [];
    this.masterPresence = 0;
    this.targetPresence = 0;
    this.elapsed = 0;
    this.morphElapsed = 0;
    this.activePhaseIdx = -1;
    this.onlyPrimaryLabels = true;

    this.yaw = 0.22;
    this.pitch = 0.14;
    this.zoom = 1.0;

    this.ambientDust = Array.from({ length: 42 }, (_, i) => ({
      x: Math.sin(i * 19.3) * 1.1,
      y: Math.cos(i * 7.7) * 0.85,
      z: Math.sin(i * 3.1) * 0.9,
      size: 0.8 + (i % 4) * 0.5,
      phase: i * 0.9,
    }));

    this._bindEvents();
    this._raf = null;
    this._lastTs = performance.now();
  }

  _bindEvents() {
    let dragging = false;
    let lastX = 0;
    let lastY = 0;
    this.canvas.addEventListener("pointerdown", (e) => {
      dragging = true;
      lastX = e.clientX;
      lastY = e.clientY;
      this.canvas.setPointerCapture(e.pointerId);
    });
    this.canvas.addEventListener("pointermove", (e) => {
      if (!dragging) return;
      const dx = e.clientX - lastX;
      const dy = e.clientY - lastY;
      lastX = e.clientX;
      lastY = e.clientY;
      this.yaw += dx * 0.008;
      this.pitch = Math.max(-0.9, Math.min(0.9, this.pitch + dy * 0.006));
    });
    this.canvas.addEventListener("pointerup", () => { dragging = false; });
    this.canvas.addEventListener("wheel", (e) => {
      e.preventDefault();
      this.zoom = Math.max(0.55, Math.min(1.85, this.zoom - e.deltaY * 0.0008));
    }, { passive: false });
  }

  resetOrbit() {
    this.yaw = 0.22;
    this.pitch = 0.14;
    this.zoom = 1.0;
  }

  setOnlyPrimaryLabels(val) {
    this.onlyPrimaryLabels = Boolean(val);
  }

  applyScene(sceneSpec) {
    this.scene = sceneSpec;
    this.targetPresence = 1;
    this.elapsed = 0;
    this.morphElapsed = 0;
    this.activePhaseIdx = -1;

    const nextIds = new Set();
    for (const spec of sceneSpec.nodes) {
      nextIds.add(spec.id);
      const prev = this.runtimeNodes.get(spec.id);
      if (prev && !prev.removing) {
        if (spec.op === "remove") {
          prev.removing = true;
          prev.morphStartPos = [...prev.curPos];
          prev.morphStartScale = [...prev.curScale];
          prev.removeProgress = 0;
          continue;
        }
        prev.spec = spec;
        prev.op = spec.op === "add" ? "morph" : spec.op;
        prev.morphStartPos = [...prev.curPos];
        prev.morphStartScale = [...prev.curScale];
        prev.morphStartRot = [...prev.curRot];
        prev.removing = false;
      } else if (spec.op !== "remove") {
        const spawnPos = [spec.pos[0], spec.pos[1] - 0.16, spec.pos[2] - 0.08];
        this.runtimeNodes.set(spec.id, {
          spec,
          op: "add",
          morphStartPos: spawnPos,
          curPos: spawnPos,
          morphStartScale: [0.02, 0.02, 0.02],
          curScale: [0.02, 0.02, 0.02],
          morphStartRot: [...spec.rotDeg],
          curRot: [...spec.rotDeg],
          visibility: 0,
          focusWeight: 0,
          removing: false,
          removeProgress: 0,
        });
      }
    }

    for (const [id, st] of this.runtimeNodes.entries()) {
      if (!nextIds.has(id) && !st.removing) {
        st.removing = true;
        st.morphStartPos = [...st.curPos];
        st.morphStartScale = [...st.curScale];
        st.removeProgress = 0;
      }
    }

    this.runtimeEdges = sceneSpec.edges.map((edge, idx) => ({
      spec: edge,
      pulse: idx * 0.27,
      presence: 0,
      highlight: 0,
    }));
  }

  clearScene() {
    this.targetPresence = 0;
  }

  jumpToPhase(index) {
    if (!this.scene || !this.scene.phases || !this.scene.phases.length) return;
    let acc = 0;
    for (let i = 0; i < index && i < this.scene.phases.length; i++) {
      acc += this.scene.phases[i].durationSec;
    }
    this.elapsed = acc + 0.05;
  }

  replayPhases() {
    this.elapsed = 0;
    this.activePhaseIdx = -1;
  }

  start() {
    const tick = (now) => {
      const dt = Math.min(0.05, Math.max(0.001, (now - this._lastTs) / 1000));
      this._lastTs = now;
      this.step(dt);
      this.draw();
      this._raf = requestAnimationFrame(tick);
    };
    this._raf = requestAnimationFrame(tick);
  }

  project(vec3, w, h) {
    // Camera sits at -Z looking toward +Z (consistent with Unity overlay camera!)
    const [x0, y0, z0] = vec3;
    const cy = Math.cos(this.yaw), sy = Math.sin(this.yaw);
    const x1 = x0 * cy + z0 * sy;
    const z1 = -x0 * sy + z0 * cy;

    const cp = Math.cos(this.pitch), sp = Math.sin(this.pitch);
    const y2 = y0 * cp - z1 * sp;
    const z2 = y0 * sp + z1 * cp;

    const camDist = 2.75 / this.zoom;
    const denom = Math.max(0.4, camDist + z2);
    const focal = Math.min(w, h) * 0.92;
    const scale = focal / denom;

    return {
      sx: w * 0.5 + x1 * scale,
      sy: h * 0.48 - y2 * scale,
      depth: z2,
      scale,
    };
  }

  step(dt) {
    this.masterPresence += (this.targetPresence - this.masterPresence) * Math.min(1, dt * 6.5);
    if (this.masterPresence < 0.01 && this.targetPresence === 0) {
      this.runtimeNodes.clear();
      this.runtimeEdges = [];
      this.scene = null;
      return;
    }
    this.elapsed += dt;
    this.morphElapsed += dt;

    let currentPhase = null;
    if (this.scene && this.scene.phases && this.scene.phases.length > 0) {
      const total = this.scene.phases.reduce((s, p) => s + p.durationSec, 0);
      const tLoop = total > 0 ? (this.elapsed % total) : 0;
      let acc = 0;
      let idx = 0;
      for (let i = 0; i < this.scene.phases.length; i++) {
        acc += this.scene.phases[i].durationSec;
        if (tLoop <= acc) { idx = i; break; }
      }
      currentPhase = this.scene.phases[idx];
      if (idx !== this.activePhaseIdx) {
        this.activePhaseIdx = idx;
        if (this.onPhaseChange) this.onPhaseChange(idx, currentPhase);
      }
    }

    const focusSet = new Set(currentPhase ? currentPhase.focusNodeIds : []);
    const hiEdgeSet = new Set(currentPhase ? (currentPhase.highlightEdgeIds || []) : []);

    for (const [id, st] of this.runtimeNodes.entries()) {
      if (st.removing) {
        st.removeProgress = Math.min(1, st.removeProgress + dt / 0.45);
        const k = smoothStep(st.removeProgress);
        st.curPos = lerpVec3(st.morphStartPos, [st.morphStartPos[0], st.morphStartPos[1] + 0.14, st.morphStartPos[2]], k);
        st.curScale = lerpVec3(st.morphStartScale, [0.005, 0.005, 0.005], k);
        st.visibility = (1 - k) * this.masterPresence;
        if (st.removeProgress >= 1) this.runtimeNodes.delete(id);
        continue;
      }

      if (st.op === "add") {
        const delay = (st.spec.birthOrder || 0) * 0.24;
        const local = smoothStep((this.elapsed - delay) / 0.55);
        st.curPos = lerpVec3(st.morphStartPos, st.spec.pos, local);
        st.curScale = lerpVec3(st.morphStartScale, st.spec.scale, local);
        st.visibility = local * this.masterPresence;
      } else {
        const k = smoothStep(this.morphElapsed / 0.72);
        st.curPos = lerpVec3(st.morphStartPos, st.spec.pos, k);
        st.curScale = lerpVec3(st.morphStartScale, st.spec.scale, k);
        st.curRot = lerpVec3(st.morphStartRot, st.spec.rotDeg, k);
        st.visibility = this.masterPresence;
      }

      const spin = st.spec.spinDegSec || [0, 4, 0];
      st.curRot = [
        st.curRot[0] + spin[0] * dt,
        st.curRot[1] + spin[1] * dt,
        st.curRot[2] + spin[2] * dt,
      ];
      const bob = Math.sin(this.elapsed * 1.45 + st.spec.pos[0] * 4) * 0.012;
      st.renderPos = [st.curPos[0], st.curPos[1] + bob, st.curPos[2]];

      const isFocus = focusSet.has(id) ? 1 : 0;
      st.focusWeight += (isFocus - st.focusWeight) * Math.min(1, dt * 6);
    }

    for (const e of this.runtimeEdges) {
      const a = this.runtimeNodes.get(e.spec.from);
      const b = this.runtimeNodes.get(e.spec.to);
      const v = a && b ? Math.min(a.visibility, b.visibility) : 0;
      e.presence += (v - e.presence) * Math.min(1, dt * 7);
      e.highlight += ((hiEdgeSet.has(e.spec.id) ? 1 : 0) - e.highlight) * Math.min(1, dt * 6);
      e.pulse += dt * (0.45 + (e.spec.pulseSpeed || 1));
    }
  }

  draw() {
    const dpr = Math.min(2, window.devicePixelRatio || 1);
    const w = this.canvas.clientWidth;
    const h = this.canvas.clientHeight;
    if (!w || !h) return;
    if (this.canvas.width !== Math.round(w * dpr) || this.canvas.height !== Math.round(h * dpr)) {
      this.canvas.width = Math.round(w * dpr);
      this.canvas.height = Math.round(h * dpr);
    }

    const ctx = this.ctx;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.clearRect(0, 0, w, h);

    // Subtle astrolabe depth grid & avatar presence anchor ring at y=-0.66
    this._drawStageAnchor(ctx, w, h);

    // Ambient celestial dust
    for (const d of this.ambientDust) {
      const p = this.project([
        d.x,
        d.y + Math.sin(this.elapsed * 0.5 + d.phase) * 0.04,
        d.z,
      ], w, h);
      const depthAlpha = clamp01(0.45 - p.depth * 0.25);
      ctx.fillStyle = `rgba(218, 206, 255, ${(depthAlpha * 0.35).toFixed(3)})`;
      ctx.beginPath();
      ctx.arc(p.sx, p.sy, d.size, 0, Math.PI * 2);
      ctx.fill();
    }

    if (!this.scene || this.runtimeNodes.size === 0) return;

    const drawList = [];

    // Queue edges with midpoint depth
    for (const edge of this.runtimeEdges) {
      if (edge.presence < 0.02) continue;
      const a = this.runtimeNodes.get(edge.spec.from);
      const b = this.runtimeNodes.get(edge.spec.to);
      if (!a || !b || !a.renderPos || !b.renderPos) continue;
      const pa = this.project(a.renderPos, w, h);
      const pb = this.project(b.renderPos, w, h);
      drawList.push({
        kind: "edge",
        depth: (pa.depth + pb.depth) * 0.5,
        edge,
        a,
        b,
      });
    }

    // Queue nodes sorted back-to-front (larger z = deeper away, draw first)
    for (const st of this.runtimeNodes.values()) {
      if (st.visibility < 0.01 || !st.renderPos) continue;
      const proj = this.project(st.renderPos, w, h);
      drawList.push({
        kind: "node",
        depth: proj.depth,
        st,
        proj,
      });
    }

    drawList.sort((u, v) => v.depth - u.depth);

    for (const item of drawList) {
      if (item.kind === "edge") {
        this._drawEdge(ctx, item.edge, item.a, item.b, w, h);
      } else {
        this._drawNode(ctx, item.st, item.proj, w, h);
      }
    }
  }

  _drawStageAnchor(ctx, w, h) {
    ctx.save();
    ctx.strokeStyle = "rgba(182, 160, 255, 0.10)";
    ctx.lineWidth = 1;
    const rings = [0.45, 0.85];
    for (const r of rings) {
      ctx.beginPath();
      for (let i = 0; i <= 48; i++) {
        const a = (i / 48) * Math.PI * 2;
        const p = this.project([Math.cos(a) * r, -0.68, Math.sin(a) * r], w, h);
        if (i === 0) ctx.moveTo(p.sx, p.sy);
        else ctx.lineTo(p.sx, p.sy);
      }
      ctx.stroke();
    }
    ctx.restore();
  }

  _drawEdge(ctx, edge, a, b, w, h) {
    const toneKey = edge.spec.tone || a.spec.tone || "gold";
    const pal = TONE_HEX[toneKey] || TONE_HEX.gold;
    const p0 = a.renderPos;
    const p2 = b.renderPos;
    const mid = [
      (p0[0] + p2[0]) * 0.5,
      (p0[1] + p2[1]) * 0.5 + (edge.spec.arcLift || 0.1),
      (p0[2] + p2[2]) * 0.5 - Math.abs(edge.spec.arcLift || 0.1) * 0.35,
    ];

    const alpha = edge.presence * (0.28 + 0.42 * edge.spec.weight + 0.25 * edge.highlight);
    const segs = 20;
    const pulseT = edge.pulse - Math.floor(edge.pulse);

    ctx.save();
    if (edge.spec.relation === "tension" || edge.spec.relation === "barrier") {
      ctx.setLineDash([5, 4]);
    }
    ctx.lineCap = "round";
    ctx.strokeStyle = hexToRgba(pal.main, alpha);
    ctx.lineWidth = (1.4 + edge.spec.weight * 2.0) * (1 + edge.highlight * 0.45);
    ctx.beginPath();
    for (let i = 0; i <= segs; i++) {
      const t = i / segs;
      const u = 1 - t;
      const pt = [
        u * u * p0[0] + 2 * u * t * mid[0] + t * t * p2[0],
        u * u * p0[1] + 2 * u * t * mid[1] + t * t * p2[1],
        u * u * p0[2] + 2 * u * t * mid[2] + t * t * p2[2],
      ];
      const sp = this.project(pt, w, h);
      if (i === 0) ctx.moveTo(sp.sx, sp.sy);
      else ctx.lineTo(sp.sx, sp.sy);
    }
    ctx.stroke();

    // Animated pulse bead travelling along edge relation
    if (edge.spec.pulseSpeed > 0.05) {
      const u = 1 - pulseT;
      const sparkPos = [
        u * u * p0[0] + 2 * u * pulseT * mid[0] + pulseT * pulseT * p2[0],
        u * u * p0[1] + 2 * u * pulseT * mid[1] + pulseT * pulseT * p2[1],
        u * u * p0[2] + 2 * u * pulseT * mid[2] + pulseT * pulseT * p2[2],
      ];
      const sp = this.project(sparkPos, w, h);
      const grad = ctx.createRadialGradient(sp.sx, sp.sy, 0, sp.sx, sp.sy, 9);
      grad.addColorStop(0, hexToRgba(pal.glow, Math.min(1, alpha * 1.4)));
      grad.addColorStop(1, hexToRgba(pal.main, 0));
      ctx.fillStyle = grad;
      ctx.beginPath();
      ctx.arc(sp.sx, sp.sy, 9, 0, Math.PI * 2);
      ctx.fill();
    }
    ctx.restore();
  }

  _drawNode(ctx, st, proj, w, h) {
    const spec = st.spec;
    const pal = TONE_HEX[spec.tone] || TONE_HEX.gold;
    const depthFade = clamp01(1.0 - proj.depth * 0.35);
    const tierMul = spec.tier === "primary" ? 1.0 : (spec.tier === "secondary" ? 0.82 : 0.56);
    const alpha = st.visibility * depthFade * tierMul;
    const radiusPx = Math.max(8, Math.max(st.curScale[0], st.curScale[1]) * proj.scale * 0.48 * (1 + st.focusWeight * 0.16));

    ctx.save();

    // Ambient luminous halo for primary / focused nodes (creates atmospheric depth)
    if (spec.tier !== "ambient" || st.focusWeight > 0.2) {
      const haloR = radiusPx * (spec.tier === "primary" ? 2.4 : 1.7);
      const g = ctx.createRadialGradient(proj.sx, proj.sy, 0, proj.sx, proj.sy, haloR);
      g.addColorStop(0, hexToRgba(pal.glow, alpha * (spec.material === "translucent-veil" ? 0.24 : 0.42)));
      g.addColorStop(0.55, hexToRgba(pal.main, alpha * 0.16));
      g.addColorStop(1, hexToRgba(pal.main, 0));
      ctx.fillStyle = g;
      ctx.beginPath();
      ctx.arc(proj.sx, proj.sy, haloR, 0, Math.PI * 2);
      ctx.fill();
    }

    // 3D rotated geometry by form
    if (spec.form === "ring" || spec.form === "disc") {
      this._draw3DRingOrDisc(ctx, st, pal, alpha, w, h);
    } else if (spec.form === "arch") {
      this._draw3DArch(ctx, st, pal, alpha, w, h);
    } else if (spec.form === "lattice") {
      this._draw3DLattice(ctx, st, pal, alpha, w, h);
    } else if (spec.form === "core-star") {
      this._drawStarGem(ctx, proj.sx, proj.sy, radiusPx, degToRad(st.curRot[2]), pal, alpha, spec.material);
    } else if (spec.form === "prism" || spec.form === "polyhedron") {
      this._drawCrystalFaceted(ctx, proj.sx, proj.sy, radiusPx, spec.form === "prism" ? 6 : 4, degToRad(st.curRot[1] + st.curRot[2]), pal, alpha, spec.material);
    } else {
      // orb
      const fillA = spec.material === "translucent-veil" ? alpha * 0.35 : alpha * 0.78;
      const og = ctx.createRadialGradient(
        proj.sx - radiusPx * 0.25, proj.sy - radiusPx * 0.25, radiusPx * 0.1,
        proj.sx, proj.sy, radiusPx
      );
      og.addColorStop(0, hexToRgba(pal.glow, Math.min(1, fillA * 1.2)));
      og.addColorStop(0.7, hexToRgba(pal.main, fillA));
      og.addColorStop(1, hexToRgba(pal.main, fillA * 0.2));
      ctx.fillStyle = og;
      ctx.beginPath();
      ctx.arc(proj.sx, proj.sy, radiusPx, 0, Math.PI * 2);
      ctx.fill();
      if (spec.material === "wire-filigree" || spec.material === "prism-glass") {
        ctx.strokeStyle = hexToRgba(pal.glow, alpha * 0.85);
        ctx.lineWidth = 1.3;
        ctx.stroke();
      }
    }

    // Minimalist sparse labels: only primary or currently highlighted focus nodes (respecting whitespace)
    if (!this.onlyPrimaryLabels || spec.tier === "primary" || st.focusWeight > 0.35) {
      ctx.font = spec.tier === "primary" ? '600 12.5px "Segoe UI", sans-serif' : '11.5px "Segoe UI", sans-serif';
      ctx.textAlign = "center";
      const labelY = proj.sy + radiusPx + 15;
      ctx.fillStyle = `rgba(6, 5, 16, ${(alpha * 0.72).toFixed(3)})`;
      const tw = ctx.measureText(spec.label).width + 12;
      ctx.fillRect(proj.sx - tw * 0.5, labelY - 11, tw, 16);
      ctx.fillStyle = hexToRgba(spec.tier === "primary" ? pal.glow : "#e7e1ff", alpha * 0.96);
      ctx.fillText(spec.label, proj.sx, labelY + 1);
    }

    ctx.restore();
  }

  _draw3DRingOrDisc(ctx, st, pal, alpha, w, h) {
    const rX = st.curScale[0] * 0.55;
    const rZ = (st.curScale[2] || st.curScale[0]) * 0.55;
    const segs = 36;
    ctx.beginPath();
    for (let i = 0; i <= segs; i++) {
      const a = (i / segs) * Math.PI * 2;
      const local = rotateEuler([Math.cos(a) * rX, 0, Math.sin(a) * rZ], st.curRot);
      const wp = [st.renderPos[0] + local[0], st.renderPos[1] + local[1], st.renderPos[2] + local[2]];
      const p = this.project(wp, w, h);
      if (i === 0) ctx.moveTo(p.sx, p.sy);
      else ctx.lineTo(p.sx, p.sy);
    }
    if (st.spec.form === "disc") {
      ctx.fillStyle = hexToRgba(pal.main, alpha * 0.24);
      ctx.fill();
    }
    if (st.spec.material === "wire-filigree") ctx.setLineDash([4, 4]);
    ctx.strokeStyle = hexToRgba(pal.glow, alpha * 0.88);
    ctx.lineWidth = st.spec.tier === "primary" ? 2.2 : 1.5;
    ctx.stroke();
  }

  _draw3DArch(ctx, st, pal, alpha, w, h) {
    const r = Math.max(st.curScale[0], st.curScale[1]) * 0.55;
    const segs = 20;
    ctx.beginPath();
    for (let i = 0; i <= segs; i++) {
      const a = (i / segs) * Math.PI;
      const local = rotateEuler([Math.cos(a) * r, Math.sin(a) * r * 0.85, 0], st.curRot);
      const wp = [st.renderPos[0] + local[0], st.renderPos[1] + local[1], st.renderPos[2] + local[2]];
      const p = this.project(wp, w, h);
      if (i === 0) ctx.moveTo(p.sx, p.sy);
      else ctx.lineTo(p.sx, p.sy);
    }
    ctx.strokeStyle = hexToRgba(pal.glow, alpha * 0.9);
    ctx.lineWidth = 2.4;
    ctx.stroke();
  }

  _draw3DLattice(ctx, st, pal, alpha, w, h) {
    const s = st.curScale[0] * 0.45;
    const lines = [-0.8, 0, 0.8];
    ctx.strokeStyle = hexToRgba(pal.main, alpha * 0.65);
    ctx.lineWidth = 1.1;
    for (const o of lines) {
      const a1 = rotateEuler([-s, 0, o * s], st.curRot);
      const b1 = rotateEuler([s, 0, o * s], st.curRot);
      const p1 = this.project([st.renderPos[0] + a1[0], st.renderPos[1] + a1[1], st.renderPos[2] + a1[2]], w, h);
      const p2 = this.project([st.renderPos[0] + b1[0], st.renderPos[1] + b1[1], st.renderPos[2] + b1[2]], w, h);
      ctx.beginPath(); ctx.moveTo(p1.sx, p1.sy); ctx.lineTo(p2.sx, p2.sy); ctx.stroke();

      const a2 = rotateEuler([o * s, 0, -s], st.curRot);
      const b2 = rotateEuler([o * s, 0, s], st.curRot);
      const q1 = this.project([st.renderPos[0] + a2[0], st.renderPos[1] + a2[1], st.renderPos[2] + a2[2]], w, h);
      const q2 = this.project([st.renderPos[0] + b2[0], st.renderPos[1] + b2[1], st.renderPos[2] + b2[2]], w, h);
      ctx.beginPath(); ctx.moveTo(q1.sx, q1.sy); ctx.lineTo(q2.sx, q2.sy); ctx.stroke();
    }
  }

  _drawStarGem(ctx, cx, cy, r, rot, pal, alpha, mat) {
    ctx.beginPath();
    for (let i = 0; i < 8; i++) {
      const a = rot + (i * Math.PI) / 4;
      const rad = i % 2 === 0 ? r * 1.18 : r * 0.45;
      const px = cx + Math.cos(a) * rad;
      const py = cy + Math.sin(a) * rad;
      if (i === 0) ctx.moveTo(px, py);
      else ctx.lineTo(px, py);
    }
    ctx.closePath();
    if (mat !== "wire-filigree") {
      ctx.fillStyle = hexToRgba(pal.main, alpha * (mat === "translucent-veil" ? 0.38 : 0.85));
      ctx.fill();
    }
    ctx.strokeStyle = hexToRgba(pal.glow, alpha);
    ctx.lineWidth = 1.6;
    ctx.stroke();
  }

  _drawCrystalFaceted(ctx, cx, cy, r, sides, rot, pal, alpha, mat) {
    ctx.beginPath();
    for (let i = 0; i < sides; i++) {
      const a = rot + (i * Math.PI * 2) / sides;
      const px = cx + Math.cos(a) * r;
      const py = cy + Math.sin(a) * r;
      if (i === 0) ctx.moveTo(px, py);
      else ctx.lineTo(px, py);
    }
    ctx.closePath();
    if (mat !== "wire-filigree") {
      ctx.fillStyle = hexToRgba(pal.main, alpha * (mat === "translucent-veil" ? 0.3 : 0.65));
      ctx.fill();
    }
    ctx.strokeStyle = hexToRgba(pal.glow, alpha * 0.92);
    ctx.lineWidth = 1.5;
    ctx.stroke();
  }
}
