import test from "node:test";
import assert from "node:assert/strict";
import { qRot, qYXZ, shipToWorld, v, worldToShip, type Pose } from "./carry.ts";

test("translation keeps the boots planted in ship space", () => {
  const before: Pose = { p: v(0, 0, 0), q: qYXZ(0, 0, 0) };
  const local = v(1.5, 2.15, -4);
  const world = shipToWorld(before, local);
  const after: Pose = { p: v(40, -3, 12), q: before.q };
  const again = worldToShip(after, shipToWorld(after, worldToShip(before, world)));
  assert.ok(Math.abs(again.x - local.x) < 1e-6);
  assert.ok(Math.abs(again.y - local.y) < 1e-6);
  assert.ok(Math.abs(again.z - local.z) < 1e-6);
});

test("yaw swings a deck point with the hull, not the stars", () => {
  const local = v(0, 2.15, -8);
  const ship: Pose = { p: v(0, 0, 0), q: qYXZ(Math.PI / 2, 0, 0) };
  const world = shipToWorld(ship, local);
  // Yaw +90° (CCW about Y): local −Z swings toward −X.
  assert.ok(world.x < -7);
  assert.ok(Math.abs(world.z) < 0.5);
  const back = worldToShip(ship, world);
  assert.ok(Math.abs(back.z - local.z) < 1e-5);
});

test("roll tilts the deck normal off world up", () => {
  const ship: Pose = { p: v(0, 0, 0), q: qYXZ(0, 0, 0.4) };
  const up = qRot(ship.q, v(0, 1, 0));
  assert.ok(Math.abs(up.x) > 0.3);
  assert.ok(up.y > 0.8);
});
