import {
  DECK,
  basis,
  qRot,
  qYXZ,
  shipToWorld,
  stickToDeck,
  v,
  vadd,
  vlen,
  vscale,
  vsub,
  worldToShip,
  type Pose,
  type V3,
} from "./carry.ts";

export type CamMode = "deck" | "chase";
export type LockMode = "hull" | "vanilla";

const WALK = 4.6;
const SHIP_CRUISE = 22;
const EYE = 1.62;

export class DeckSim {
  mode: LockMode = "hull";
  cam: CamMode = "chase";
  planted = true;
  time = 0;
  shipSpeed = SHIP_CRUISE;
  walkSpeed = 0;
  feet: V3 = v(0, DECK.y, 6);
  /** Deck-relative facing when planted. World yaw when drifting. 0 looks along −Z. */
  yaw = 0;
  pitch = 0.12;
  local: V3 = v(0, DECK.y, 6);
  /** World velocity while not planted, m/s. */
  drift: V3 = v(0, 0, 0);
  ship: Pose = { p: v(0, 36, 0), q: qYXZ(0, 0, 0) };
  asteroid: V3 = v(70, -18, -260);
  qaFreeze = false;
  private keys = new Set<string>();
  private lookDx = 0;
  private lookDy = 0;
  private strafeSample = 0;
  private shipYawAngle = 0;
  private roll = 0;

  constructor() {
    this.feet = shipToWorld(this.ship, this.local);
  }

  setKeys(codes: string[]) {
    this.keys = new Set(codes);
  }
  addLook(dx: number, dy: number) {
    this.lookDx += dx;
    this.lookDy += dy;
  }
  getYaw() {
    return this.worldYaw();
  }

  private worldYaw() {
    if (!this.planted || this.mode !== "hull") return this.yaw;
    return this.shipYawAngle + this.yaw;
  }
  getSpeed() {
    return this.walkSpeed;
  }
  /** Negative when sidestepping to the player's left (A). */
  getStrafe() {
    return this.strafeSample;
  }
  getLocalX() {
    return this.local.x;
  }

  toggleMode() {
    if (this.mode === "hull") {
      this.mode = "vanilla";
      if (this.planted) this.release(false);
      else this.drift = v(0, 0, 0);
    } else {
      this.mode = "hull";
      if (this.overDeck()) this.capture();
    }
  }

  reset() {
    this.mode = "hull";
    this.planted = true;
    this.time = 0;
    this.yaw = 0;
    this.pitch = 0.12;
    this.local = v(0, DECK.y, -2);
    this.drift = v(0, 0, 0);
    this.shipYawAngle = 0;
    this.roll = 0;
    this.ship = { p: v(0, 28, 0), q: qYXZ(0, 0, 0) };
    this.asteroid = v(0, -6, 0);
    this.integrateShip(0);
    this.feet = shipToWorld(this.ship, this.local);
    this.walkSpeed = 0;
  }

  /** Suit facing, without look pitch, so the body stays on the deck. */
  figureQuat() {
    if (this.planted && this.mode === "hull") return qYXZ(this.shipYawAngle + this.yaw, 0, this.roll);
    return qYXZ(this.yaw, 0, 0);
  }

  bodyQuat() {
    if (this.planted && this.mode === "hull") {
      return qYXZ(this.shipYawAngle + this.yaw, this.pitch, this.roll);
    }
    return qYXZ(this.yaw, this.pitch, 0);
  }

  eye(): V3 {
    return vadd(this.feet, vscale(qRot(this.bodyQuat(), v(0, 1, 0)), EYE));
  }

  step(dt: number) {
    dt = Math.min(Math.max(dt, 0), 0.05);
    this.time += dt;
    this.yaw -= this.lookDx * 0.0022;
    this.pitch = Math.max(-1.1, Math.min(1.1, this.pitch + this.lookDy * 0.002));
    this.lookDx = 0;
    this.lookDy = 0;

    this.integrateShip(dt);

    const forward = (this.held("KeyW") || this.held("ArrowUp") ? 1 : 0) - (this.held("KeyS") || this.held("ArrowDown") ? 1 : 0);
    const strafe = (this.held("KeyD") || this.held("ArrowRight") ? 1 : 0) - (this.held("KeyA") || this.held("ArrowLeft") ? 1 : 0);
    this.strafeSample = strafe;
    const sprint = this.held("AltLeft") || this.held("AltRight");
    const { fwd, right } = basis(this.yaw);
    let wish = vadd(vscale(fwd, forward), vscale(right, strafe));
    const mag = vlen(wish);
    if (mag > 1) wish = vscale(wish, 1 / mag);
    this.walkSpeed = mag > 0 ? (sprint ? WALK * 1.65 : WALK) : 0;
    const step = vscale(wish, this.walkSpeed * dt);
    const jump = this.held("Space");

    if (this.planted && this.mode === "hull") {
      const next = vadd(this.local, step);
      const off =
        Math.abs(next.x) > DECK.halfX + 0.02 || Math.abs(next.z) > DECK.halfZ + 0.02;
      if (jump || off) this.release(jump);
      else {
        this.local = stickToDeck(next);
        this.feet = shipToWorld(this.ship, this.local);
      }
    } else {
      if (this.mode === "hull") {
        const down = qRot(this.ship.q, v(0, -1, 0));
        this.drift = vadd(this.drift, vscale(down, 14 * dt));
      }
      const worldStep = qRot(qYXZ(this.yaw, 0, 0), step);
      this.feet = vadd(this.feet, vadd(worldStep, vscale(this.drift, dt)));
      if (this.mode === "hull" && this.overDeck()) this.capture();
    }

    this.recenter();
  }

  /**
   * The CV flies itself on an automatic path: a pilot you never control. Gentle,
   * slowly changing turns and speed, so the walker only walks, as in Empyrion
   * where someone else flies the ship. No input reaches the ship.
   */
  private integrateShip(dt: number) {
    if (this.qaFreeze) {
      this.shipSpeed = 0;
      this.roll = 0;
      this.shipYawAngle = 0;
      this.ship = { p: this.ship.p, q: qYXZ(0, 0, 0) };
      return;
    }
    const t = this.time;
    this.shipSpeed = Math.max(8, SHIP_CRUISE + Math.sin(t * 0.07) * 8 + Math.sin(t * 0.19 + 1.3) * 3);
    const turn = Math.sin(t * 0.09) * 0.11 + Math.sin(t * 0.23 + 0.7) * 0.04;
    this.shipYawAngle += turn * dt;
    const nose = v(-Math.sin(this.shipYawAngle), 0, -Math.cos(this.shipYawAngle));
    const flat = vadd(v(this.ship.p.x, 0, this.ship.p.z), vscale(nose, this.shipSpeed * dt));
    // Bank into the turn a little, plus a slow swell.
    this.roll = -turn * 0.9 + Math.sin(t * 0.33) * 0.04;
    const pitch = Math.sin(t * 0.2) * 0.04;
    const q = qYXZ(this.shipYawAngle, pitch, this.roll);
    this.ship = { p: v(flat.x, 28 + Math.sin(t * 0.25) * 6, flat.z), q };
  }

  private release(jump: boolean) {
    this.feet = shipToWorld(this.ship, this.local);
    const nose = qRot(this.ship.q, v(0, 0, -1));
    const shipVel = vscale(nose, this.shipSpeed);
    const hop = jump ? qRot(this.ship.q, v(0, 6.2, 0)) : v(0, 0, 0);
    this.drift = this.mode === "hull" ? vadd(shipVel, hop) : hop;
    // In vanilla the player is left behind: no inherited ship velocity.
    if (this.mode === "vanilla") this.drift = hop;
    this.yaw = this.shipYawAngle + this.yaw;
    this.planted = false;
  }

  private capture() {
    const local = worldToShip(this.ship, this.feet);
    this.local = stickToDeck(local);
    this.yaw = this.yaw - this.shipYawAngle;
    this.feet = shipToWorld(this.ship, this.local);
    this.drift = v(0, 0, 0);
    this.planted = true;
  }

  private overDeck() {
    const local = worldToShip(this.ship, this.feet);
    return (
      Math.abs(local.x) <= DECK.halfX &&
      Math.abs(local.z) <= DECK.halfZ &&
      local.y >= DECK.y - 0.25 &&
      local.y <= DECK.y + 0.45
    );
  }

  private recenter() {
    const p = this.ship.p;
    if (p.x * p.x + p.z * p.z < 280 * 280) return;
    const shift = v(p.x, 0, p.z);
    this.ship = { p: vsub(p, shift), q: this.ship.q };
    this.feet = vsub(this.feet, shift);
    this.asteroid = vsub(this.asteroid, shift);
    if (vlen(vsub(this.asteroid, this.ship.p)) < 50) this.asteroid = v(60, -16, this.ship.p.z - 280);
  }

  private held(code: string) {
    return this.keys.has(code);
  }
}
