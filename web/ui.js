import * as THREE from 'three';

const SPR = (2 * Math.PI / 0.16) ** 2, DMP = 2 * Math.sqrt(SPR); // critically damped (ratio 1)
export function spr(s, target, dt) {
  const n = Math.max(1, Math.ceil(dt / 0.008)), h = dt / n;
  for (let i = 0; i < n; i++) { s.v += (-SPR * (s.x - target) - DMP * s.v) * h; s.x += s.v * h; }
}
const FONT = 'system-ui, -apple-system, "Segoe UI", Roboto, sans-serif';
const C = { bg: '#17171a', btn: '#2b2b31', btnHi: '#3a3a42', acc: '#ff7a1a', accInk: '#1a0f05', ink: '#f2f0ec', dim: '#9a978f', line: '#34343a' };

function rr(g, x, y, w, h, r) { g.beginPath(); g.moveTo(x + r, y); g.arcTo(x + w, y, x + w, y + h, r); g.arcTo(x + w, y + h, x, y + h, r); g.arcTo(x, y + h, x, y, r); g.arcTo(x, y, x + w, y, r); g.closePath(); }

/** World-space menu drawn to a canvas. Redraws only while something changes. */
export class Panel {
  constructor(W = 0.44, H = 0.30, px = 1100) {
    this.W = W; this.H = H; this.cw = px; this.ch = Math.round(px * H / W);
    this.canvas = document.createElement('canvas'); this.canvas.width = this.cw; this.canvas.height = this.ch;
    this.g = this.canvas.getContext('2d');
    this.tex = new THREE.CanvasTexture(this.canvas); this.tex.anisotropy = 4;
    this.mesh = new THREE.Mesh(new THREE.PlaneGeometry(W, H), new THREE.MeshBasicMaterial({ map: this.tex, transparent: true }));
    this.group = new THREE.Group(); this.group.add(this.mesh);
    this.open = { x: 0, v: 0 }; this.wantOpen = false;
    this.widgets = []; this.tab = 0; this.tabs = []; this.title = ''; this.lines = []; this.dirty = true; this.hover = null; this.down = null;
  }
  add(w) { w.hv = { x: 0, v: 0 }; w.pr = { x: 0, v: 0 }; this.widgets.push(w); return w; }
  toggle() { this.wantOpen = !this.wantOpen; }
  visibleWidgets() { return this.widgets.filter(w => w.tab === undefined || w.tab === this.tab); }
  hit(raycaster) {
    if (!this.group.visible || this.open.x < 0.6) return null;
    const r = raycaster.intersectObject(this.mesh, false)[0]; if (!r) return null;
    const x = r.uv.x * this.cw, y = (1 - r.uv.y) * this.ch;
    for (const w of this.visibleWidgets()) if (x >= w.x && x <= w.x + w.w && y >= w.y && y <= w.y + w.h) return { w, dist: r.distance };
    return { w: null, dist: r.distance };
  }
  setHover(w) { if (w !== this.hover) { this.hover = w; this.dirty = true; } }
  press(w) { if (!w) return; this.down = w; w.pr.v += 14; this.dirty = true; w.fn && w.fn(w); }
  release() { this.down = null; }
  update(dt) {
    spr(this.open, this.wantOpen ? 1 : 0, dt);
    const o = Math.max(0, this.open.x);
    this.group.visible = o > 0.01; this.group.scale.setScalar(Math.max(0.001, o));
    this.group.rotation.x = (1 - Math.min(o, 1)) * 0.6; // tips out of the hand as it opens
    if (!this.group.visible) return;
    let moving = Math.abs(this.open.v) > 0.01 || this.dirty;
    for (const w of this.visibleWidgets()) {
      spr(w.hv, w === this.hover ? 1 : 0, dt); spr(w.pr, this.down === w ? 1 : 0, dt);
      if (Math.abs(w.hv.v) + Math.abs(w.pr.v) > 0.02 || Math.abs(w.hv.x - (w === this.hover ? 1 : 0)) > 0.003 || Math.abs(w.pr.x - (this.down === w ? 1 : 0)) > 0.003) moving = true;
    }
    if (moving) { this.draw(); this.dirty = false; }
  }
  draw() {
    const g = this.g, W = this.cw, H = this.ch; g.clearRect(0, 0, W, H);
    g.fillStyle = C.bg; rr(g, 0, 0, W, H, 34); g.fill(); g.lineWidth = 6; g.strokeStyle = C.line; g.stroke();
    g.fillStyle = C.ink; g.font = `900 40px ${FONT}`; g.textBaseline = 'middle'; g.textAlign = 'left';
    g.fillText('BEAR', 36, 48); const bw = g.measureText('BEAR').width; g.fillStyle = C.acc; g.fillText('APE', 36 + bw + 8, 48);
    this.tabs.forEach((t, i) => { // tabs
      const x = W - 36 - (this.tabs.length - i) * 190, on = i === this.tab;
      g.fillStyle = on ? C.acc : C.btn; rr(g, x, 22, 176, 54, 14); g.fill();
      g.fillStyle = on ? C.accInk : C.ink; g.font = `800 26px ${FONT}`; g.textAlign = 'center'; g.fillText(t.name, x + 88, 50);
      t._x = x;
    });
    g.textAlign = 'left'; g.font = `600 24px ${FONT}`; g.fillStyle = C.dim;
    this.lines.forEach((l, i) => g.fillText(typeof l === 'function' ? l() : l, 36, 112 + i * 34));
    for (const w of this.visibleWidgets()) {
      const sc = 1 + 0.035 * w.hv.x - 0.06 * w.pr.x, cx = w.x + w.w / 2, cy = w.y + w.h / 2, on = w.active && w.active();
      g.save(); g.translate(cx, cy); g.scale(sc, sc); g.translate(-cx, -cy);
      g.fillStyle = on ? C.acc : (w.hv.x > 0.5 ? C.btnHi : C.btn); rr(g, w.x, w.y, w.w, w.h, 18); g.fill();
      g.fillStyle = on ? C.accInk : C.ink; g.font = `800 ${w.size || 27}px ${FONT}`; g.textAlign = 'center';
      g.fillText(typeof w.label === 'function' ? w.label() : w.label, cx, cy + 1);
      g.restore();
    }
    this.tex.needsUpdate = true;
  }
  tabHit(raycaster) { // tab strip is part of the panel too
    if (!this.group.visible || this.open.x < 0.6) return -1;
    const r = raycaster.intersectObject(this.mesh, false)[0]; if (!r) return -1;
    const x = r.uv.x * this.cw, y = (1 - r.uv.y) * this.ch;
    if (y < 18 || y > 80) return -1;
    for (let i = 0; i < this.tabs.length; i++) if (this.tabs[i]._x !== undefined && x >= this.tabs[i]._x && x <= this.tabs[i]._x + 176) return i;
    return -1;
  }
}

/** Small wrist HUD */
export class Hud {
  constructor() {
    this.canvas = document.createElement('canvas'); this.canvas.width = 384; this.canvas.height = 192; this.g = this.canvas.getContext('2d');
    this.tex = new THREE.CanvasTexture(this.canvas);
    this.mesh = new THREE.Mesh(new THREE.PlaneGeometry(0.12, 0.06), new THREE.MeshBasicMaterial({ map: this.tex, transparent: true, depthWrite: false }));
    this.last = '';
  }
  set(role, line2, line3) {
    const key = role + '|' + line2 + '|' + line3; if (key === this.last) return; this.last = key;
    const g = this.g; g.clearRect(0, 0, 384, 192); g.fillStyle = 'rgba(23,23,26,.88)'; rr(g, 0, 0, 384, 192, 22); g.fill();
    g.textBaseline = 'middle'; g.textAlign = 'left'; g.font = `900 46px ${FONT}`; g.fillStyle = role === 'MONSTER' ? '#ff4a3a' : C.acc; g.fillText(role, 22, 44);
    g.font = `700 34px ${FONT}`; g.fillStyle = C.ink; g.fillText(line2, 22, 100); g.font = `600 28px ${FONT}`; g.fillStyle = C.dim; g.fillText(line3, 22, 150);
    this.tex.needsUpdate = true;
  }
}
