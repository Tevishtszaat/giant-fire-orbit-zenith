/** Ship-local deck lock. Same math the Empyrion client plugin applies. */

export type V3 = { x: number; y: number; z: number };
export type Quat = { x: number; y: number; z: number; w: number };

export const V0: V3 = { x: 0, y: 0, z: 0 };
export const QI: Quat = { x: 0, y: 0, z: 0, w: 1 };

export function v(x: number, y: number, z: number): V3 {
  return { x, y, z };
}
export function vadd(a: V3, b: V3): V3 {
  return { x: a.x + b.x, y: a.y + b.y, z: a.z + b.z };
}
export function vsub(a: V3, b: V3): V3 {
  return { x: a.x - b.x, y: a.y - b.y, z: a.z - b.z };
}
export function vscale(a: V3, s: number): V3 {
  return { x: a.x * s, y: a.y * s, z: a.z * s };
}
export function vdot(a: V3, b: V3): number {
  return a.x * b.x + a.y * b.y + a.z * b.z;
}
export function vlen(a: V3): number {
  return Math.hypot(a.x, a.y, a.z);
}
export function vnorm(a: V3): V3 {
  const l = vlen(a);
  return l < 1e-8 ? { x: 0, y: 0, z: 0 } : vscale(a, 1 / l);
}

export function qMul(a: Quat, b: Quat): Quat {
  return {
    x: a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
    y: a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
    z: a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w,
    w: a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z,
  };
}
export function qInv(q: Quat): Quat {
  return { x: -q.x, y: -q.y, z: -q.z, w: q.w };
}
export function qNorm(q: Quat): Quat {
  const l = Math.hypot(q.x, q.y, q.z, q.w) || 1;
  return { x: q.x / l, y: q.y / l, z: q.z / l, w: q.w / l };
}
/** Yaw (Y), pitch (X), roll (Z). Yaw 0 faces world −Z. */
export function qYXZ(yaw: number, pitch: number, roll: number): Quat {
  const hy = yaw * 0.5;
  const hp = pitch * 0.5;
  const hr = roll * 0.5;
  const cy = Math.cos(hy);
  const sy = Math.sin(hy);
  const cp = Math.cos(hp);
  const sp = Math.sin(hp);
  const cr = Math.cos(hr);
  const sr = Math.sin(hr);
  // q = qYaw * qPitch * qRoll
  const qy: Quat = { x: 0, y: sy, z: 0, w: cy };
  const qp: Quat = { x: sp, y: 0, z: 0, w: cp };
  const qr: Quat = { x: 0, y: 0, z: sr, w: cr };
  return qNorm(qMul(qMul(qy, qp), qr));
}
export function qRot(q: Quat, p: V3): V3 {
  const x = q.x;
  const y = q.y;
  const z = q.z;
  const w = q.w;
  const tx = 2 * (y * p.z - z * p.y);
  const ty = 2 * (z * p.x - x * p.z);
  const tz = 2 * (x * p.y - y * p.x);
  return {
    x: p.x + w * tx + (y * tz - z * ty),
    y: p.y + w * ty + (z * tx - x * tz),
    z: p.z + w * tz + (x * ty - y * tx),
  };
}

export type Pose = { p: V3; q: Quat };

export function shipToWorld(ship: Pose, local: V3): V3 {
  return vadd(ship.p, qRot(ship.q, local));
}
export function worldToShip(ship: Pose, world: V3): V3 {
  return qRot(qInv(ship.q), vsub(world, ship.p));
}

/** Forward on the deck. Yaw 0 → world/local −Z. +strafe is the player's right. */
export function basis(yaw: number): { fwd: V3; right: V3 } {
  const fwd = { x: -Math.sin(yaw), y: 0, z: -Math.cos(yaw) };
  const right = { x: Math.cos(yaw), y: 0, z: -Math.sin(yaw) };
  return { fwd, right };
}

export const DECK = { halfX: 6.2, halfZ: 20.5, y: 2.15 };

export function onDeck(local: V3, margin = 0.35): boolean {
  return (
    Math.abs(local.x) <= DECK.halfX + margin &&
    Math.abs(local.z) <= DECK.halfZ + margin &&
    local.y > DECK.y - 0.8 &&
    local.y < DECK.y + 1.6
  );
}

export function stickToDeck(local: V3): V3 {
  return {
    x: Math.max(-DECK.halfX, Math.min(DECK.halfX, local.x)),
    y: DECK.y,
    z: Math.max(-DECK.halfZ, Math.min(DECK.halfZ, local.z)),
  };
}
