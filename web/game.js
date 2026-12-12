import * as THREE from 'three';
import { Avatar, FUR_COLORS } from './avatar.js';
import { Net } from './net.js';
import { Panel, Hud, spr } from './ui.js';

const $ = id => document.getElementById(id);
const Q = new URLSearchParams(location.search);
const V3 = THREE.Vector3;
const LS = k => localStorage.getItem('ba.' + k) || '';
const setLS = (k, v) => localStorage.setItem('ba.' + k, v);

// ------------------------------------------------------------------ renderer / scene
const renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' });
renderer.setPixelRatio(1); renderer.setSize(innerWidth, innerHeight);
renderer.xr.enabled = true; renderer.xr.setReferenceSpaceType('local-floor'); renderer.xr.setFoveation(1);
document.body.prepend(renderer.domElement);
const scene = new THREE.Scene();
scene.background = new THREE.Color(0x0b0c10); scene.fog = new THREE.Fog(0x0b0c10, 12, 48);
scene.add(new THREE.HemisphereLight(0xb8c4e0, 0x4a3a2c, 1.7));
const sun = new THREE.DirectionalLight(0xffe9cc, 2.2); sun.position.set(-6, 14, 8); scene.add(sun);
const rig = new THREE.Group(); scene.add(rig);
const camera = new THREE.PerspectiveCamera(70, innerWidth / innerHeight, 0.05, 90); camera.position.set(0, 1.6, 0); rig.add(camera);
addEventListener('resize', () => { renderer.setSize(innerWidth, innerHeight); camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); });

// ------------------------------------------------------------------ arena
const solids = [];
const matCache = {}; const lm = c => matCache[c] || (matCache[c] = new THREE.MeshLambertMaterial({ color: c }));
function box(x, y0, z, w, h, d, color = 0x3b3a40) {
  const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), lm(color)); m.position.set(x, y0 + h / 2, z); scene.add(m);
  const s = { min: new V3(x - w / 2, y0, z - d / 2), max: new V3(x + w / 2, y0 + h, z + d / 2), mesh: m }; solids.push(s); return s;
}
box(0, -1, 0, 46, 1, 46, 0x3a3940);
box(0, 0, -23, 46, 9, 1, 0x232227); box(0, 0, 23, 46, 9, 1, 0x232227); box(-23, 0, 0, 1, 9, 46, 0x232227); box(23, 0, 0, 1, 9, 46, 0x232227);
for (const [x, z] of [[-8, -8], [8, -8], [-8, 8], [8, 8], [0, 14], [0, -2]]) box(x, 0, z, 1.4, 5, 1.4, 0x4a3b34);
box(-13, 1.1, 0, 7, 0.4, 7, 0x59463a); box(13, 2.3, 0, 7, 0.4, 7, 0x59463a); box(0, 3.6, 0, 4, 0.4, 4, 0x6a5242);
for (let i = 0; i < 5; i++) box(-6.2 - i * 0.0, 0 + i * 0.28, 4 + i * 0.9, 2.2, 0.28, 0.9, 0x4d4d57);       // stairs
box(7, 1.5, -12, 9, 0.35, 2.4, 0x59463a); box(-7, 2.8, -12, 9, 0.35, 2.4, 0x59463a);                         // ledges
box(-17, 0, 15, 4, 2.2, 4, 0x3f3a44); box(17, 0, 15, 4, 3.4, 4, 0x3f3a44); box(0, 0, 18, 10, 1.2, 1.2, 0x4d4d57);
// exit gate (north wall)
const GATE = new V3(0, 0, -21);
box(-4.2, 0, -21, 1, 6, 1.4, 0x5a2a22); box(4.2, 0, -21, 1, 6, 1.4, 0x5a2a22);
const barrier = box(0, 0, -21, 7.4, 4.2, 0.5, 0xb02a1a);
const ITEMS = [[-13, 1.9, 0], [13, 3.1, 0], [0, 4.4, 0], [-17, 3.0, 15], [17, 4.2, 15], [7, 2.4, -12], [-7, 3.7, -12]];
const itemMeshes = ITEMS.map(p => { const m = new THREE.Mesh(new THREE.IcosahedronGeometry(0.22, 1), new THREE.MeshBasicMaterial({ color: 0x66e6ff })); m.position.set(...p); scene.add(m); return m; });
const SPAWNS = [[-4, 0, 17], [-2, 0, 17], [0, 0, 17], [2, 0, 17], [4, 0, 17], [-6, 0, 15], [6, 0, 15], [0, 0, 13]];
const MONSTER_SPAWN = [0, 0, -8];

// ------------------------------------------------------------------ collision + locomotion
const _c = new V3();
function pushOut(p, r) {
  const out = new V3(); let touch = false;
  for (const s of solids) {
    if (!s.mesh.visible) continue;
    _c.set(Math.max(s.min.x, Math.min(p.x, s.max.x)), Math.max(s.min.y, Math.min(p.y, s.max.y)), Math.max(s.min.z, Math.min(p.z, s.max.z)));
    const dx = p.x - _c.x, dy = p.y - _c.y, dz = p.z - _c.z, d2 = dx * dx + dy * dy + dz * dz;
    if (d2 >= r * r) continue; touch = true;
    if (d2 > 1e-10) { const d = Math.sqrt(d2), k = (r - d) / d; out.x += dx * k; out.y += dy * k; out.z += dz * k; }
    else { // centre inside the box: leave through the nearest face
      const e = [p.x - s.min.x, s.max.x - p.x, p.y - s.min.y, s.max.y - p.y, p.z - s.min.z, s.max.z - p.z]; let mi = 0; e.forEach((v, i) => { if (v < e[mi]) mi = i; });
      const n = [[-1, 0, 0], [1, 0, 0], [0, -1, 0], [0, 1, 0], [0, 0, -1], [0, 0, 1]][mi]; out.x += n[0] * (e[mi] + r); out.y += n[1] * (e[mi] + r); out.z += n[2] * (e[mi] + r);
    }
  }
  return { touch, push: out };
}

const cheats = { speed: 1, grav: 1, bounce: false, god: false, tongue: false };
const loco = { vel: new V3(), prevHl: [new V3(), new V3()], prevTouch: [false, false], grounded: false };
const slots = { left: null, right: null };           // XR hand objects by handedness
const BODY = [[0, 0.18], [-0.45, 0.26], [-0.9, 0.22]]; // sphere offsets below the head + radius

function locoXR(dt) {
  const L = slots.left, R = slots.right; if (!L || !R) return;
  const hands = [L, R]; let touching = 0; const carry = new V3();
  hands.forEach((h, i) => {
    const hl = h.grip.position, hw = hl.clone().add(rig.position);
    let r = pushOut(hw, 0.1);
    if (r.touch && loco.prevTouch[i]) {
      const d = loco.prevHl[i].clone().sub(hl).multiplyScalar(cheats.speed * (role.monster ? 1.2 : 1));
      rig.position.add(d); carry.add(d); touching++;
      r = pushOut(hl.clone().add(rig.position), 0.1);
    }
    rig.position.add(r.push); loco.prevTouch[i] = r.touch; loco.prevHl[i].copy(hl);
  });
  if (touching) { carry.divideScalar(dt * touching); loco.vel.lerp(carry, 0.5); if (loco.vel.length() > 12) loco.vel.setLength(12); }
  else { loco.vel.y -= 9.8 * cheats.grav * dt; rig.position.addScaledVector(loco.vel, dt); loco.vel.multiplyScalar(1 - 0.08 * dt); }
  // body spheres
  for (const [dy, r] of BODY) {
    const p = new V3().copy(camera.position).add(rig.position); p.y += dy;
    const o = pushOut(p, r); if (o.touch) {
      rig.position.add(o.push); const n = o.push.clone().normalize();
      const vn = loco.vel.dot(n); if (vn < 0) loco.vel.addScaledVector(n, -vn * (cheats.bounce ? 1.75 : 1));
    }
  }
  if (rig.position.y < -30) respawn();
}
const desk = { yaw: 0, pitch: 0, keys: {}, vy: 0, locked: false, mouse: 0 };
function locoDesk(dt) {
  const sp = 4.5 * cheats.speed, f = (desk.keys.w ? 1 : 0) - (desk.keys.s ? 1 : 0), s = (desk.keys.d ? 1 : 0) - (desk.keys.a ? 1 : 0);
  rig.position.x += (Math.sin(desk.yaw) * -f + Math.cos(desk.yaw) * s) * sp * dt; rig.position.z += (Math.cos(desk.yaw) * -f - Math.sin(desk.yaw) * s) * sp * dt;
  desk.vy -= 9.8 * cheats.grav * dt; rig.position.y += desk.vy * dt;
  if (rig.position.y <= 0) { rig.position.y = 0; desk.vy = desk.keys[' '] ? 5.5 : (cheats.bounce && desk.vy < -2 ? -desk.vy * 0.8 : 0); }
  for (const [dy, r] of [[0, 0.2], [-0.6, 0.3]]) { const o = pushOut(new V3().copy(camera.position).add(rig.position).add(new V3(0, dy, 0)), r); rig.position.x += o.push.x; rig.position.z += o.push.z; }
  camera.rotation.set(desk.pitch, desk.yaw, 0, 'YXZ');
}
function respawn() {
  const idx = Math.abs(hash(myId())) % SPAWNS.length, sp = role.monster ? MONSTER_SPAWN : SPAWNS[idx];
  rig.position.set(sp[0], sp[1] + 0.9, sp[2]); loco.vel.set(0, 0, 0); desk.vy = 0;
}
function hash(s) { let h = 0; for (const c of String(s)) h = (h * 31 + c.charCodeAt(0)) | 0; return h; }

// ------------------------------------------------------------------ XR controllers
const gp = { l: null, r: null }; let xrActive = false;
const prevBtn = { l: [], r: [] };
const laser = new THREE.Mesh(new THREE.CylinderGeometry(0.0025, 0.0025, 1, 6).rotateX(Math.PI / 2).translate(0, 0, -0.5), new THREE.MeshBasicMaterial({ color: 0xff7a1a })); laser.visible = false;
for (let i = 0; i < 2; i++) {
  const ctrl = renderer.xr.getController(i), grip = renderer.xr.getControllerGrip(i);
  rig.add(ctrl); rig.add(grip);
  ctrl.addEventListener('connected', e => {
    const hnd = e.data.handedness; if (hnd !== 'left' && hnd !== 'right') return;
    slots[hnd] = { ctrl, grip, src: e.data };
    if (hnd === 'right') ctrl.add(laser);
  });
  ctrl.addEventListener('disconnected', () => { for (const k of ['left', 'right']) if (slots[k] && slots[k].ctrl === ctrl) slots[k] = null; });
}
function btn(h, i) { const g = slots[h] && slots[h].src && slots[h].src.gamepad; return g && g.buttons[i] ? g.buttons[i] : null; }
function edge(h, i) { const b = btn(h, i), was = prevBtn[h[0]][i] || false, now = !!(b && b.pressed); prevBtn[h[0]][i] = now; return now && !was; }
function release(h, i) { const b = btn(h, i); return !(b && b.pressed) && prevBtn[h[0]]['up' + i] !== undefined; }
function haptic(h, a = 0.5, ms = 25) { const g = slots[h] && slots[h].src && slots[h].src.gamepad; const act = g && g.hapticActuators && g.hapticActuators[0]; try { act && act.pulse && act.pulse(a, ms); } catch (e) {} }

// ------------------------------------------------------------------ players
const players = new Map();      // id -> {id,name,color,av,tgt,cur,caught,monster,god,m,tongue}
let net = null, me = null, roomCode = '', soloMode = false;
const myId = () => (net && net.id) || 'solo';
const role = { monster: false, caught: false, escaped: false };
function mkPlayer(id, name, color) {
  const av = new Avatar(FUR_COLORS[color % FUR_COLORS.length]); scene.add(av.root);
  const p = { id, name, color, av, tgt: null, cur: null, caught: false, monster: false, god: false, m: 0, tongue: false, panner: null };
  players.set(id, p); return p;
}
const _qa = new THREE.Quaternion(), _qb = new THREE.Quaternion();
function poseLerp(p, dt) {
  if (!p.tgt) return null; if (!p.cur) p.cur = JSON.parse(JSON.stringify(p.tgt));
  const k = 1 - Math.exp(-dt * 20), a = p.cur, b = p.tgt;
  const lv = (x, y) => { for (let i = 0; i < 3; i++) x[i] += (y[i] - x[i]) * k; };
  const lq = (x, y) => { _qa.fromArray(x).slerp(_qb.fromArray(y), k); _qa.toArray(x); };
  lv(a.hp, b.hp); lq(a.hq, b.hq); lv(a.l.p, b.l.p); lq(a.l.q, b.l.q); lv(a.r.p, b.r.p); lq(a.r.q, b.r.q);
  a.fingers = b.fingers; a.mouth = b.mouth; a.tongue = b.tongue; return a;
}
function localPose(dt) {
  const hp = rig.position.clone().add(camera.position);
  let l, r;
  if (xrActive && slots.left && slots.right) {
    l = { p: rig.position.clone().add(slots.left.grip.position).toArray(), q: slots.left.grip.quaternion.toArray() };
    r = { p: rig.position.clone().add(slots.right.grip.position).toArray(), q: slots.right.grip.quaternion.toArray() };
  } else { // desktop: hands ride in front of the camera
    const yq = new THREE.Quaternion().setFromEuler(new THREE.Euler(0, desk.yaw, 0));
    const mk = s => ({ p: hp.clone().add(new V3(s * 0.28, -0.38, -0.5).applyQuaternion(yq)).toArray(), q: new THREE.Quaternion().setFromEuler(new THREE.Euler(-0.6, desk.yaw, 0, 'YXZ')).toArray() });
    l = mk(-1); r = mk(1);
  }
  const f = [0, 0, 0, 0, 0, 0];
  if (xrActive) {
    for (const [h, o] of [['left', 0], ['right', 3]]) {
      const thumb = [3, 4, 5].some(i => { const b = btn(h, i); return b && (b.touched || b.pressed); });
      const tr = btn(h, 0), gr = btn(h, 1);
      f[o] = thumb ? 1 : 0; f[o + 1] = tr ? tr.value : 0; f[o + 2] = gr ? gr.value : 0;
    }
  } else if (desk.mouse) { f[1] = f[2] = f[4] = f[5] = 1; }
  return { hp: hp.toArray(), hq: camera.quaternion.toArray(), l, r, fingers: f, mouth: mouthLevel, tongue: cheats.tongue };
}

// ------------------------------------------------------------------ voice (proximity) + mic level
let actx = null, micAnalyser = null, mouthLevel = 0; const micBuf = new Float32Array(1024);
function audioCtx() { return actx || (actx = new (window.AudioContext || window.webkitAudioContext)()); }
function setupMicMeter(stream) {
  const c = audioCtx(), src = c.createMediaStreamSource(stream); micAnalyser = c.createAnalyser(); micAnalyser.fftSize = 1024; src.connect(micAnalyser);
}
function readMic() {
  if (!micAnalyser) { mouthLevel *= 0.9; return; }
  micAnalyser.getFloatTimeDomainData(micBuf); let s = 0; for (let i = 0; i < micBuf.length; i++) s += micBuf[i] * micBuf[i];
  const rms = Math.sqrt(s / micBuf.length), gate = 0.012;               // noise gate
  mouthLevel = Math.max(0, Math.min(1, (rms - gate) / 0.09));
}
function attachVoice(id, stream) {
  const p = players.get(id) || mkPlayer(id, 'player', hash(id) & 7); const c = audioCtx();
  const el = new Audio(); el.srcObject = stream; el.muted = true; el.play().catch(() => {}); // Chromium needs the element alive to deliver WebRTC audio
  const src = c.createMediaStreamSource(stream), pan = c.createPanner();
  pan.panningModel = 'HRTF'; pan.distanceModel = 'inverse'; pan.refDistance = 1.5; pan.maxDistance = 40; pan.rolloffFactor = 1.6;
  const gain = c.createGain(); gain.gain.value = 1.4; src.connect(pan); pan.connect(gain); gain.connect(c.destination); p.panner = pan;
}
function updateListener() {
  if (!actx) return; const L = actx.listener, p = rig.position.clone().add(camera.position), f = new V3(0, 0, -1).applyQuaternion(camera.quaternion), u = new V3(0, 1, 0).applyQuaternion(camera.quaternion);
  if (L.positionX) { L.positionX.value = p.x; L.positionY.value = p.y; L.positionZ.value = p.z; L.forwardX.value = f.x; L.forwardY.value = f.y; L.forwardZ.value = f.z; L.upX.value = u.x; L.upY.value = u.y; L.upZ.value = u.z; }
  else { L.setPosition(p.x, p.y, p.z); L.setOrientation(f.x, f.y, f.z, u.x, u.y, u.z); }
  players.forEach(pl => { if (pl.panner && pl.cur) { const q = pl.panner; q.positionX ? (q.positionX.value = pl.cur.hp[0], q.positionY.value = pl.cur.hp[1], q.positionZ.value = pl.cur.hp[2]) : q.setPosition(...pl.cur.hp); } });
}
function beep(f = 660, d = 0.12) { try { const c = audioCtx(), o = c.createOscillator(), g = c.createGain(); o.frequency.value = f; o.type = 'triangle'; g.gain.setValueAtTime(0.12, c.currentTime); g.gain.exponentialRampToValueAtTime(0.001, c.currentTime + d); o.connect(g); g.connect(c.destination); o.start(); o.stop(c.currentTime + d); } catch (e) {} }

// ------------------------------------------------------------------ game state (host = authority)
const G = { phase: 'lobby', round: 0, monster: null, need: 4, got: [], caught: [], escaped: [], t: 0, msg: 'Waiting for a round' };
const isHost = () => !net || net.isHost;
function sendAll(m) { net && net.broadcast(m); }
function hostBroadcastG() { sendAll({ t: 'g', G }); applyG(); }
function activeRunners() { return [...players.values()].filter(p => p.id !== G.monster && !G.caught.includes(p.id) && !G.escaped.includes(p.id)); }
function startRound(solo, forceMonster) {
  if (!isHost()) return;
  const ids = [...players.keys()]; if (!ids.length) return;
  G.round++; G.phase = 'running'; G.got = []; G.caught = []; G.escaped = []; G.t = 240; G.need = Math.min(4, ITEMS.length);
  G.monster = solo ? null : (forceMonster || (ids.length > 1 ? ids[Math.floor(Math.random() * ids.length)] : null));
  G.msg = G.monster ? 'RUN. Collect ' + G.need + ' orbs, open the gate.' : 'Solo test: collect ' + G.need + ' orbs, reach the gate.';
  hostBroadcastG();
}
function endRound(msg) { if (!isHost() || G.phase !== 'running') return; G.phase = 'over'; G.msg = msg; hostBroadcastG(); }
function hostEvent(from, m) {
  if (m.t === 'collect' && G.phase === 'running' && !G.got.includes(m.i) && !G.caught.includes(from) && from !== G.monster) { G.got.push(m.i); hostBroadcastG(); }
  else if (m.t === 'tag' && G.phase === 'running' && from === G.monster) {
    const v = players.get(m.v); if (v && !v.god && !G.caught.includes(m.v) && !G.escaped.includes(m.v)) { G.caught.push(m.v); sendAll({ t: 'hit', v: m.v }); onHit(m.v); if (!activeRunners().length) endRound(G.escaped.length ? 'Runners escaped!' : 'MONSTER WINS'); else hostBroadcastG(); }
  } else if (m.t === 'escape' && G.phase === 'running' && G.got.length >= G.need && !G.escaped.includes(from) && !G.caught.includes(from)) {
    G.escaped.push(from); if (!activeRunners().length) endRound('Runners escaped!'); else hostBroadcastG();
  } else if (m.t === 'cheat') hostCheat(from, m.c);
}
function hostCheat(from, c) {
  if (c === 'start') startRound(false); else if (c === 'solo') startRound(true); else if (c === 'monster') startRound(false, from);
  else if (c === 'end') endRound('Round ended by cheat'); else if (c === 'all') { G.got = ITEMS.map((_, i) => i); hostBroadcastG(); }
  else if (c === 'time') { G.t += 60; hostBroadcastG(); } else if (c === 'clear') { G.caught = []; hostBroadcastG(); }
}
let lastRound = 0;
function applyG() {
  barrier.mesh.visible = G.got.length < G.need; itemMeshes.forEach((m, i) => (m.visible = !G.got.includes(i) && G.phase !== 'lobby'));
  barrier.mesh.material = lm(G.got.length >= G.need ? 0x2aa84a : 0xb02a1a);
  const was = role.monster; role.monster = G.monster === myId(); role.caught = G.caught.includes(myId()); role.escaped = G.escaped.includes(myId());
  players.forEach(p => { p.monster = p.id === G.monster; p.caught = G.caught.includes(p.id); p.av.setMonster(p.monster); p.av.setGhost(p.caught); });
  if (G.round !== lastRound) { lastRound = G.round; if (G.phase === 'running') { respawn(); beep(440, 0.25); } }
  if (G.phase === 'running' && role.caught) { /* spectator: stay where you were caught */ }
}
function onHit(id) { const p = players.get(id); if (p) { p.av.hit(); } if (id === myId()) { haptic('left', 1, 200); haptic('right', 1, 200); beep(120, 0.4); } }
setInterval(() => { if (isHost() && G.phase === 'running') { G.t -= 1; if (G.t <= 0) endRound(G.escaped.length ? 'Runners escaped!' : 'Time up'); else hostBroadcastG(); } }, 1000);

function sendEvent(m) { if (isHost()) hostEvent(myId(), m); else net.send(net.hostId, m); }
function localRules(dt) {
  if (G.phase !== 'running' || role.caught || role.escaped) return;
  const head = rig.position.clone().add(camera.position);
  const hands = (xrActive && slots.left && slots.right) ? [slots.left, slots.right].map(h => h.grip.position.clone().add(rig.position)) : [head.clone()];
  if (!role.monster) {
    ITEMS.forEach((p, i) => { if (G.got.includes(i)) return; const ip = new V3(...p); if (hands.some(h => h.distanceTo(ip) < (xrActive ? 0.32 : 0.9)) ) { G.got.push(i); sendEvent({ t: 'collect', i }); beep(880, 0.1); haptic('right', 0.7, 60); haptic('left', 0.7, 60); } });
    if (G.got.length >= G.need && head.z < GATE.z + 1.4 && Math.abs(head.x) < 4) sendEvent({ t: 'escape' });
  } else {
    players.forEach(p => { if (p.id === myId() || p.caught || p.id === G.monster || !p.cur) return;
      const body = new V3(p.cur.hp[0], p.cur.hp[1] - 0.4, p.cur.hp[2]);
      if (hands.some(h => h.distanceTo(body) < 0.5) && performance.now() - (p._tagT || 0) > 700) { p._tagT = performance.now(); sendEvent({ t: 'tag', v: p.id }); }
    });
  }
}

// ------------------------------------------------------------------ messages
function onMsg(from, m) {
  if (m.t === 's') { const p = players.get(from); if (p) { p.tgt = m.p; p.god = !!m.god; if (!p.cur) p.cur = JSON.parse(JSON.stringify(m.p)); } }
  else if (m.t === 'hello') { let p = players.get(from) || mkPlayer(from, m.name, m.color); p.name = m.name; }
  else if (m.t === 'peers') m.ids.forEach(id => net.connectTo(id));
  else if (m.t === 'g') { Object.assign(G, m.G); applyG(); }
  else if (m.t === 'hit') onHit(m.v);
  else if (isHost()) hostEvent(from, m);
}
function bindNet() {
  net.on('msg', onMsg);
  net.on('join', id => { net.send(id, { t: 'hello', name: me.name, color: me.color }); if (!players.has(id)) mkPlayer(id, 'player', hash(id) & 7); if (isHost()) net.send(id, { t: 'g', G }); setStatus('Players: ' + (players.size)); });
  net.on('leave', id => { const p = players.get(id); if (p) { scene.remove(p.av.root); players.delete(id); } if (isHost()) { if (id === G.monster) endRound('Monster left'); else if (G.phase === 'running' && !activeRunners().length) endRound('Round over'); } });
  net.on('stream', (id, s) => attachVoice(id, s));
}

// ------------------------------------------------------------------ VR menu
const panel = new Panel(), hud = new Hud();
panel.tabs = [{ name: 'PLAY' }, { name: 'CHEATS' }];
panel.lines = [() => (soloMode ? 'Solo test' : 'Room ' + roomCode.toUpperCase()) + '  ·  ' + players.size + ' player' + (players.size === 1 ? '' : 's') + (isHost() ? '  ·  host' : ''), () => G.msg];
const cyc = [1, 1.6, 2.4, 3.5];
function W(tab, x, y, w, h, label, fn, active) { return panel.add({ tab, x, y, w, h, label, fn, active }); }
// PLAY (tab 0)
W(0, 36, 200, 300, 110, 'START ROUND', () => net || soloMode ? (isHost() ? startRound(false) : sendEvent({ t: 'cheat', c: 'start' })) : 0);
W(0, 360, 200, 300, 110, 'SOLO START', () => (isHost() ? startRound(true) : sendEvent({ t: 'cheat', c: 'solo' })));
W(0, 684, 200, 300, 110, 'END ROUND', () => (isHost() ? endRound('Round ended') : sendEvent({ t: 'cheat', c: 'end' })));
W(0, 36, 340, 300, 110, 'RESPAWN', () => respawn());
W(0, 360, 340, 300, 110, 'TO EXIT', () => { rig.position.set(0, 0.9, -17); loco.vel.set(0, 0, 0); });
W(0, 684, 340, 300, 110, 'LEAVE', () => { try { net && net.leave(); } catch (e) {} location.reload(); });
// CHEATS (tab 1)
let spIdx = 0;
W(1, 36, 130, 232, 96, () => 'SPEED x' + cheats.speed, () => { spIdx = (spIdx + 1) % cyc.length; cheats.speed = cyc[spIdx]; }, () => cheats.speed > 1);
W(1, 284, 130, 232, 96, 'LOW GRAV', () => (cheats.grav = cheats.grav === 1 ? 0.3 : 1), () => cheats.grav < 1);
W(1, 532, 130, 232, 96, 'BOUNCY', () => (cheats.bounce = !cheats.bounce), () => cheats.bounce);
W(1, 780, 130, 232, 96, 'GOD', () => (cheats.god = !cheats.god), () => cheats.god);
W(1, 36, 244, 232, 96, 'I AM MONSTER', () => cheatHost('monster'));
W(1, 284, 244, 232, 96, 'START', () => cheatHost('start'));
W(1, 532, 244, 232, 96, 'SOLO', () => cheatHost('solo'));
W(1, 780, 244, 232, 96, 'END', () => cheatHost('end'));
W(1, 36, 358, 232, 96, 'ALL ORBS', () => cheatHost('all'));
W(1, 284, 358, 232, 96, '+60 SEC', () => cheatHost('time'));
W(1, 532, 358, 232, 96, 'TONGUE', () => (cheats.tongue = !cheats.tongue), () => cheats.tongue);
W(1, 780, 358, 232, 96, 'DENT TEST', () => { const p = players.get(myId()); p && p.av.hit(); });
function cheatHost(c) { if (isHost()) hostCheat(myId(), c); else sendEvent({ t: 'cheat', c }); }
panel.tabs.forEach(t => (t._x = 0));
panel.group.position.set(0, 0.13, -0.06); panel.group.visible = false;
const hudAnchor = new THREE.Group(); hud.mesh.position.set(0, 0.07, 0.0); hud.mesh.rotation.x = -1.0; hudAnchor.add(hud.mesh);
const ray = new THREE.Raycaster(); const _o = new V3(), _d = new V3(); let trigPrev = false;
function menuFrame(dt) {
  const L = slots.left, R = slots.right;
  if (L && !panel.group.parent) { L.grip.add(panel.group); L.grip.add(hudAnchor); }
  if (L && (edge('left', 4) || edge('left', 5))) { panel.toggle(); haptic('left', 0.3, 15); }
  if (!xrActive && desk.keys.m !== undefined) { /* desktop: M toggles via keydown */ }
  panel.update(dt);
  hudAnchor.visible = !panel.group.visible || panel.open.x < 0.5;
  laser.visible = panel.wantOpen && !!R;
  if (R && panel.wantOpen) {
    R.ctrl.updateMatrixWorld(true); _o.setFromMatrixPosition(R.ctrl.matrixWorld); _d.set(0, 0, -1).transformDirection(R.ctrl.matrixWorld);
    ray.set(_o, _d); panel.group.updateMatrixWorld(true);
    const h = panel.hit(ray), ti = panel.tabHit(ray);
    panel.setHover(h && h.w); laser.scale.z = h ? h.dist : 1.2;
    const t = !!(btn('right', 0) && btn('right', 0).pressed);
    if (t && !trigPrev) { // respond on pointer-down
      if (ti >= 0) { panel.tab = ti; panel.dirty = true; haptic('right', 0.4, 20); }
      else if (h && h.w) { panel.press(h.w); haptic('right', 0.6, 25); }
    }
    if (!t && trigPrev) panel.release(); trigPrev = t;
  } else if (trigPrev) { panel.release(); trigPrev = false; }
  const mon = role.monster ? 'MONSTER' : role.caught ? 'CAUGHT' : role.escaped ? 'ESCAPED' : 'RUNNER';
  hud.set(mon, G.phase === 'running' ? `${G.got.length}/${G.need} orbs · ${Math.max(0, G.t | 0)}s` : G.phase === 'over' ? 'ROUND OVER' : 'LOBBY', G.msg.slice(0, 22));
}

// ------------------------------------------------------------------ lobby
function setStatus(t, cls = '') { const s = $('status'); s.textContent = t; s.className = cls; }
$('name').value = LS('name') || 'Bear' + Math.floor(Math.random() * 90 + 10);
$('code').value = Q.get('room') || LS('code') || Math.random().toString(36).slice(2, 6).toUpperCase();
for (const [k, id] of [['host', 'sHost'], ['port', 'sPort'], ['path', 'sPath'], ['secure', 'sSecure'], ['turn', 'sTurn'], ['turnUser', 'sTU'], ['turnPass', 'sTP']]) $(id).value = LS('srv.' + k);
const serverCfg = () => ({ host: $('sHost').value.trim(), port: $('sPort').value.trim(), path: $('sPath').value.trim(), secure: $('sSecure').value.trim(), turn: $('sTurn').value.trim(), turnUser: $('sTU').value.trim(), turnPass: $('sTP').value.trim() });
function saveLobby() { setLS('name', $('name').value); setLS('code', $('code').value); const c = serverCfg(); for (const k in c) setLS('srv.' + k, c[k]); }
function enterLocal(solo) {
  soloMode = solo; me = { name: $('name').value.trim() || 'Bear', color: Math.abs(hash(solo ? 'solo' + Math.random() : net.id)) % 8 };
  const p = mkPlayer(myId(), me.name, me.color); p.av.head.visible = false; // never see inside your own head
  $('vr').disabled = false; $('desk').disabled = false; $('join').disabled = true; $('solo').disabled = true;
  if (net) bindNet(); applyG(); respawn();
}
$('join').onclick = async () => {
  saveLobby(); roomCode = $('code').value.trim() || 'room'; setStatus('Connecting…');
  net = new Net(serverCfg());
  try {
    const hasMic = await net.getMic(); if (hasMic) setupMicMeter(net.mic);
    const mode = await net.start(roomCode);
    setStatus((mode === 'host' ? 'Hosting room ' : 'Joined room ') + roomCode.toUpperCase() + (hasMic ? '' : ' (no mic: voice off)'), 'ok');
    enterLocal(false);
  } catch (e) { setStatus('Could not connect: ' + (e.message || e.type || e), 'bad'); net = null; }
};
$('solo').onclick = async () => { saveLobby(); const m = new Net({}); if (await m.getMic()) setupMicMeter(m.mic); net = null; enterLocal(true); setStatus('Solo test ready', 'ok'); };
$('desk').onclick = () => { $('lobby').classList.add('hide'); renderer.domElement.addEventListener('click', () => renderer.domElement.requestPointerLock && renderer.domElement.requestPointerLock()); };
$('vr').onclick = async () => {
  if (!navigator.xr) { setStatus('This browser has no WebXR. Use the Quest Browser.', 'bad'); return; }
  try {
    const s = await navigator.xr.requestSession('immersive-vr', { requiredFeatures: ['local-floor'] });
    await renderer.xr.setSession(s); audioCtx().resume(); xrActive = true; $('lobby').classList.add('hide');
    s.addEventListener('end', () => { xrActive = false; $('lobby').classList.remove('hide'); });
  } catch (e) { setStatus('Could not start VR: ' + e.message, 'bad'); }
};
if (navigator.xr) navigator.xr.isSessionSupported('immersive-vr').then(ok => { if (!ok) $('vr').textContent = 'VR NOT AVAILABLE'; });
const KEYCHEAT = { 1: () => cheatHost('start'), 2: () => cheatHost('solo'), 3: () => cheatHost('monster'), 4: () => cheatHost('end'), 5: () => cheatHost('all'), 6: () => cheatHost('time'),
  7: () => { spIdx = (spIdx + 1) % cyc.length; cheats.speed = cyc[spIdx]; }, 8: () => (cheats.grav = cheats.grav === 1 ? 0.3 : 1), 9: () => (cheats.god = !cheats.god), 0: () => (cheats.tongue = !cheats.tongue) };
addEventListener('keydown', e => { desk.keys[e.key.toLowerCase()] = true; if (me && KEYCHEAT[e.key]) KEYCHEAT[e.key](); });
addEventListener('keyup', e => { desk.keys[e.key.toLowerCase()] = false; });
addEventListener('mousedown', () => (desk.mouse = 1)); addEventListener('mouseup', () => (desk.mouse = 0));
addEventListener('mousemove', e => { if (document.pointerLockElement) { desk.yaw -= e.movementX * 0.0022; desk.pitch = Math.max(-1.4, Math.min(1.4, desk.pitch - e.movementY * 0.0022)); } });

// ------------------------------------------------------------------ preview mode (?preview=1): a posed avatar for screenshots
const PREVIEW = Q.get('preview');
if (PREVIEW) {
  $('lobby').classList.add('hide'); const av = new Avatar(FUR_COLORS[0]); scene.add(av.root); scene.fog.far = 200;
  window.__av = av; let t0 = 0;
  const pv = { w: 0 };
  renderer.setAnimationLoop(() => {
    t0 += 1 / 60; const o = +PREVIEW === 2 ? 0.7 : 0;
    av.apply({ hp: [0, 1.55, -6], hq: [0, 1, 0, 0], l: { p: [-0.42, 0.78, -5.75], q: [0, 1, 0, 0] }, r: { p: [0.42, 0.78, -5.75], q: [0, 1, 0, 0] }, fingers: [0.2, 0.3, 0.4, 0.2, 0.3, 0.4], mouth: 0.5 + 0.5 * Math.sin(t0 * 3) * (+Q.get('talk') || 0), tongue: !!Q.get('tongue') }, 1 / 60);
    camera.position.set(+Q.get('cx') || 0, 1.35, +Q.get('cz') || -3.6); rig.position.set(0, 0, 0); camera.lookAt(0, 1.2, -6); renderer.render(scene, camera);
  });
} else {
  // ---------------------------------------------------------------- main loop
  const clock = new THREE.Clock(); let sendT = 0; let panelDesk = false;
  renderer.setAnimationLoop(() => {
    const dt = Math.min(clock.getDelta(), 0.05); if (!me) { renderer.render(scene, camera); return; }
    if (xrActive) locoXR(dt); else locoDesk(dt);
    readMic(); menuFrame(dt);
    localRules(dt);
    const lp = localPose(dt); const mine = players.get(myId());
    mine.av.apply(lp, dt); mine.av.setGhost(role.caught); mine.god = cheats.god;
    if (net) { sendT += dt; if (sendT > 1 / 15) { sendT = 0; const R3 = a => a.map(v => Math.round(v * 1000) / 1000); const q = (o) => ({ p: R3(o.p), q: R3(o.q) }); net.broadcast({ t: 's', god: cheats.god ? 1 : 0, p: { hp: R3(lp.hp), hq: R3(lp.hq), l: q(lp.l), r: q(lp.r), fingers: lp.fingers.map(v => Math.round(v * 100) / 100), mouth: Math.round(lp.mouth * 100) / 100, tongue: lp.tongue } }); } }
    players.forEach(p => { if (p.id === myId()) return; const pose = poseLerp(p, dt); if (pose) p.av.apply(pose, dt); p.av.root.visible = !!pose; });
    // orbs
    const tt = performance.now() / 1000; itemMeshes.forEach((m, i) => { m.rotation.y = tt * 1.5; m.position.y = ITEMS[i][1] + Math.sin(tt * 2 + i) * 0.08; });
    updateListener(); renderer.render(scene, camera);
  });
}
window.__dbg = { G, players, rig, camera, solids, startRound: (s) => startRound(s), cheats };
