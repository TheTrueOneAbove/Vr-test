import * as THREE from 'three';

const sp = (a, e) => Math.sign(a) * Math.pow(Math.abs(a), e);

/** Smooth superellipsoid (same shape family as the Unity builder). +Z is the front. */
export function superEllipsoid(r, e1 = 1, e2 = 1, segs = 12, rings = 7) {
  const pos = [], idx = [];
  pos.push(0, r[1], 0);
  for (let i = 1; i < rings; i++) {
    const va = Math.PI / 2 - Math.PI * i / rings, cv = sp(Math.cos(va), e1), sv = sp(Math.sin(va), e1);
    for (let j = 0; j < segs; j++) {
      const ua = 2 * Math.PI * j / segs;
      pos.push(r[0] * cv * sp(Math.cos(ua), e2), r[1] * sv, r[2] * cv * sp(Math.sin(ua), e2));
    }
  }
  pos.push(0, -r[1], 0);
  const bottom = pos.length / 3 - 1;
  for (let j = 0; j < segs; j++) idx.push(0, 1 + j, 1 + (j + 1) % segs);
  for (let i = 0; i < rings - 2; i++) for (let j = 0; j < segs; j++) {
    const ul = 1 + i * segs + j, ur = 1 + i * segs + (j + 1) % segs, ll = ul + segs, lr = ur + segs;
    idx.push(ul, ll, lr, ul, lr, ur);
  }
  const last = 1 + (rings - 2) * segs;
  for (let j = 0; j < segs; j++) idx.push(bottom, last + (j + 1) % segs, last + j);
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setIndex(idx); g.computeVertexNormals();
  return g;
}

const mats = {};
function mat(hex) { return mats[hex] || (mats[hex] = new THREE.MeshLambertMaterial({ color: hex })); }
const LIGHT = 0xe6c99a, DARK = 0x141010, PINK = 0xe0707e;
export const FUR_COLORS = [0x84552f, 0x5a6b3a, 0x8a6a2f, 0x4f6f7d, 0x8c4a3a, 0x6f6f6f, 0x9a7a3a, 0x3f7a5a];

function mesh(geo, color, parent, pos, rot) {
  const m = new THREE.Mesh(geo, color.isMaterial ? color : mat(color));
  if (pos) m.position.set(...pos);
  if (rot) m.rotation.set(...rot);
  parent.add(m); return m;
}

const SPRING = (k => ({ k, c: 2 * Math.sqrt(k) }))((2 * Math.PI / 0.18) ** 2);
function spring(s, target, dt) { // critically damped, damping ratio 1
  const n = Math.max(1, Math.ceil(dt / 0.008)), h = dt / n;
  for (let i = 0; i < n; i++) { s.v += (-SPRING.k * (s.x - target) - SPRING.c * s.v) * h; s.x += s.v * h; }
}

const L1 = 0.34, L2 = 0.34;
const _v = new THREE.Vector3(), _q = new THREE.Quaternion(), _up = new THREE.Vector3(0, 1, 0);

class Hand {
  constructor(side) { // side: -1 left, +1 right. Fingers point -Z in grip space, palm faces -Y.
    this.side = side; this.group = new THREE.Group();
    const palm = mesh(superEllipsoid([0.05, 0.036, 0.062], 1, 1, 10, 6), 0x84552f, this.group);
    this.palm = palm;
    this.fingers = [];
    const mk = (x, y, z, segLen, r, n, maxDeg, thumb) => {
      const root = new THREE.Group(); root.position.set(x * side, y, z); this.group.add(root);
      if (thumb) root.rotation.set(0, side * -0.9, 0);
      const segs = []; let parent = root;
      for (let i = 0; i < n; i++) {
        const pivot = new THREE.Group(); pivot.position.z = i ? -segLen : 0; parent.add(pivot);
        const g = new THREE.CylinderGeometry(r * (1 - 0.12 * (i + 1)), r * (1 - 0.12 * i), segLen, 6);
        g.rotateX(Math.PI / 2); g.translate(0, 0, -segLen / 2);
        mesh(g, 0x84552f, pivot);
        const tip = mesh(superEllipsoid([r * 0.8, r * 0.8, r * 0.8], 1, 1, 6, 3), 0x84552f, pivot, [0, 0, -segLen]);
        segs.push({ pivot, max: maxDeg[i] * Math.PI / 180 }); parent = pivot;
      }
      this.fingers.push({ segs, curl: 0 });
    };
    mk(-0.034, 0.002, -0.03, 0.036, 0.021, 2, [35, 50], true);   // thumb
    mk(-0.012, 0.0, -0.056, 0.04, 0.02, 3, [70, 80, 55]);          // index
    mk(0.016, 0.0, -0.056, 0.044, 0.026, 3, [75, 85, 60]);         // middle/grip
    this.target = [0, 0, 0];
  }
  update(dt) {
    for (let f = 0; f < 3; f++) {
      const F = this.fingers[f]; spring(F.sp || (F.sp = { x: 0, v: 0 }), this.target[f], dt);
      const c = Math.min(1.05, Math.max(0, F.sp.x));
      F.segs.forEach(s => { s.pivot.rotation.x = -c * s.max; });
    }
  }
}

export class Avatar {
  constructor(furHex = FUR_COLORS[0]) {
    this.root = new THREE.Group(); this.root.matrixAutoUpdate = true;
    this.fur = new THREE.MeshLambertMaterial({ color: furHex });
    const fur = this.fur;
    // head (+Z front)
    this.head = new THREE.Group(); this.root.add(this.head);
    mesh(superEllipsoid([0.225, 0.175, 0.19], 0.88, 0.85, 16, 9), fur, this.head, [0, 0, -0.12]);
    mesh(superEllipsoid([0.11, 0.078, 0.08], 1, 1, 12, 6), LIGHT, this.head, [0, -0.05, 0.015]);
    mesh(superEllipsoid([0.03, 0.02, 0.018], 1, 1, 8, 4), DARK, this.head, [0, -0.012, 0.09]);
    mesh(superEllipsoid([0.15, 0.028, 0.045], 1, 1, 10, 4), fur, this.head, [0, 0.075, 0.055]); // brow
    this.eyeMat = new THREE.MeshBasicMaterial({ color: DARK });
    for (const s of [-1, 1]) {
      const ear = new THREE.Group(); ear.position.set(s * 0.165, 0.125, -0.14);
      ear.lookAt(s * 0.45, 0.45 + 0.125, 0.75 - 0.14); this.head.add(ear);
      mesh(superEllipsoid([0.075, 0.075, 0.032], 1, 1, 10, 5), fur, ear);
      mesh(superEllipsoid([0.048, 0.048, 0.022], 1, 1, 8, 4), LIGHT, ear, [0, 0, 0.016]);
      mesh(superEllipsoid([0.027, 0.033, 0.013], 1, 1, 8, 4), this.eyeMat, this.head, [s * 0.088, 0.028, 0.067]);
      mesh(superEllipsoid([0.008, 0.01, 0.006], 1, 1, 6, 3), 0xffffff, this.head, [s * 0.095, 0.041, 0.076]);
    }
    // mouth: dark half-ellipsoid that grows downward + tongue
    this.mouth = mesh(superEllipsoid([0.05, 0.03, 0.02], 1, 1, 10, 4), 0x0a0505, this.head, [0, -0.09, 0.085]);
    this.mouth.scale.y = 0.08;
    this.tongue = mesh(superEllipsoid([0.026, 0.012, 0.05], 1, 1, 8, 4), PINK, this.head, [0.0, -0.1, 0.1], [0.5, 0, 0]);
    this.tongue.visible = false;
    // torso (follows head yaw)
    this.torso = new THREE.Group(); this.root.add(this.torso);
    this.torsoMesh = mesh(superEllipsoid([0.29, 0.28, 0.21], 0.72, 0.55, 16, 7), fur, this.torso, [0, -0.41, -0.10]);
    mesh(superEllipsoid([0.165, 0.16, 0.05], 0.8, 0.8, 12, 5), LIGHT, this.torso, [0, -0.36, 0.1]);
    this.shoulders = [-1, 1].map(s => { const o = new THREE.Object3D(); o.position.set(-s * 0.30, -0.27, -0.10); this.torso.add(o);
      mesh(superEllipsoid([0.125, 0.12, 0.12], 1, 1, 8, 4), fur, o, [s * 0.03, 0, 0]); return o; });
    // arms
    this.arms = [-1, 1].map(s => {
      const mk = (r0, r1) => { const g = new THREE.CylinderGeometry(r1, r0, 1, 8); const m = new THREE.Mesh(g, fur); this.root.add(m); return m; };
      const elbow = mesh(superEllipsoid([0.1, 0.1, 0.1], 1, 1, 8, 4), fur, this.root);
      return { s, up: mk(0.118, 0.1), fore: mk(0.088, 0.06), elbow };
    });
    this.hands = [new Hand(-1), new Hand(1)];
    this.hands.forEach(h => this.root.add(h.group));
    this.mouthOpen = { x: 0, v: 0 }; this.dent = { x: 0, v: 0 }; this.ghost = false;
    this.root.traverse(o => { if (o.isMesh) o.frustumCulled = false; });
  }
  setTint(hex) { this.fur.color.setHex(hex); }
  setMonster(on) {
    if (this.baseHex === undefined) this.baseHex = this.fur.color.getHex();
    this.fur.color.setHex(on ? 0x4a1414 : this.baseHex);
    this.eyeMat.color.setHex(on ? 0xff3b1d : DARK);
  }
  setGhost(on) {
    this.ghost = on;
    this.root.visible = true; this.fur.transparent = on; this.fur.opacity = on ? 0.25 : 1;
  }
  hit() { this.dent.v = -6; }
  /** pose: {hp:[x,y,z], hq:[x,y,z,w], l:{p,q}, r:{p,q}, fingers:[6], mouth:0..1, tongue:bool} in world space */
  apply(p, dt) {
    this.head.position.fromArray(p.hp);
    // head: camera looks -Z, our head front is +Z -> rotate by PI
    _q.fromArray(p.hq); this.head.quaternion.copy(_q).multiply(new THREE.Quaternion(0, 1, 0, 0));
    // torso follows yaw of head, hangs below it
    _v.set(0, 0, -1).applyQuaternion(_q); const yaw = Math.atan2(_v.x, _v.z) + Math.PI;
    this.torso.position.set(p.hp[0], p.hp[1], p.hp[2]);
    this.torso.rotation.set(0, yaw, 0);
    spring(this.dent, 0, dt); const d = Math.max(-0.5, Math.min(0.3, this.dent.x));
    this.torsoMesh.scale.set(1 - d * 0.3, 1 + d * 0.5, 1 + d);
    this.root.updateMatrixWorld(true);
    // arms (two-bone IK to hand grip positions)
    const hands = [p.l, p.r];
    this.arms.forEach((A, i) => {
      const S = this.shoulders[i].getWorldPosition(new THREE.Vector3());
      const T = new THREE.Vector3().fromArray(hands[i].p);
      const dir = T.clone().sub(S); let d0 = dir.length(); dir.divideScalar(Math.max(d0, 1e-4));
      const reach = L1 + L2, dd = Math.min(d0, reach * 1.3);
      const a = (L1 * L1 - L2 * L2 + dd * dd) / (2 * dd || 1), h = Math.sqrt(Math.max(0, L1 * L1 - a * a));
      const pole = new THREE.Vector3(-A.s * 0.55, -1, 0).applyAxisAngle(_up, yaw);
      pole.addScaledVector(dir, -pole.dot(dir)).normalize();
      const E = S.clone().addScaledVector(dir, Math.min(a, dd)).addScaledVector(pole, h);
      const place = (m, a0, b0) => {
        const v = b0.clone().sub(a0), len = v.length();
        m.position.copy(a0).addScaledVector(v, 0.5); m.scale.set(1, len, 1);
        m.quaternion.setFromUnitVectors(_up, v.divideScalar(len || 1));
      };
      place(A.up, S, E); place(A.fore, E, T); A.elbow.position.copy(E);
      const H = this.hands[i]; H.group.position.copy(T); H.group.quaternion.fromArray(hands[i].q);
      const f = p.fingers; H.target = [f[i * 3], f[i * 3 + 1], f[i * 3 + 2]]; H.update(dt);
    });
    spring(this.mouthOpen, p.mouth, dt);
    const mo = Math.max(0, Math.min(1, this.mouthOpen.x));
    this.mouth.scale.y = 0.08 + mo * 1.3; this.mouth.position.y = -0.09 - mo * 0.028;
    this.tongue.visible = !!p.tongue; this.tongue.position.y = -0.1 - mo * 0.03;
  }
}
