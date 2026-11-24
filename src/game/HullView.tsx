import { useEffect, useRef, useState } from "react";
import * as THREE from "three";
import { Download, Eye, RotateCcw } from "lucide-react";
import { qRot, v, DECK, shipToWorld, type Quat, type V3 } from "./carry.ts";
import { DeckSim, type CamMode, type LockMode } from "./sim.ts";

type Hud = {
  mode: LockMode;
  cam: CamMode;
  planted: boolean;
  shipSpeed: number;
  walkSpeed: number;
};

const STEEL_DARK = 0x2a3342;
const HULL = 0x5c6774;
const AMBER = 0xe3a008;
const TEAL = 0x3ddecb;
const SUIT = 0x2f6a45;

function setQuat(obj: THREE.Object3D, q: Quat) {
  obj.quaternion.set(q.x, q.y, q.z, q.w);
}

function panelTexture() {
  const c = document.createElement("canvas");
  c.width = 256;
  c.height = 256;
  const g = c.getContext("2d");
  if (!g) return null;
  g.fillStyle = "#6a7380";
  g.fillRect(0, 0, 256, 256);
  g.strokeStyle = "#1a202a";
  g.lineWidth = 6;
  g.strokeRect(4, 4, 248, 248);
  g.strokeStyle = "#3d4654";
  g.lineWidth = 2;
  for (let i = 32; i < 256; i += 32) {
    g.beginPath();
    g.moveTo(i, 8);
    g.lineTo(i, 248);
    g.moveTo(8, i);
    g.lineTo(248, i);
    g.stroke();
  }
  g.fillStyle = "#e3a008";
  g.fillRect(12, 12, 28, 4);
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.anisotropy = 4;
  tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

function nebulaTexture(hex: string) {
  const c = document.createElement("canvas");
  c.width = 256;
  c.height = 256;
  const g = c.getContext("2d");
  if (!g) return null;
  const grd = g.createRadialGradient(128, 128, 10, 128, 128, 128);
  grd.addColorStop(0, hex);
  grd.addColorStop(1, "rgba(0,0,0,0)");
  g.fillStyle = grd;
  g.fillRect(0, 0, 256, 256);
  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

function buildShip(tex: THREE.Texture | null) {
  const ship = new THREE.Group();
  const hullMat = new THREE.MeshStandardMaterial({
    color: HULL,
    map: tex,
    metalness: 0.62,
    roughness: 0.42,
  });
  const dark = new THREE.MeshStandardMaterial({ color: STEEL_DARK, metalness: 0.4, roughness: 0.7 });
  const amber = new THREE.MeshStandardMaterial({
    color: AMBER,
    emissive: AMBER,
    emissiveIntensity: 0.8,
    roughness: 0.4,
  });
  const glass = new THREE.MeshStandardMaterial({
    color: 0x123e40,
    emissive: TEAL,
    emissiveIntensity: 0.35,
    metalness: 0.2,
    roughness: 0.15,
  });
  const add = (w: number, h: number, d: number, x: number, y: number, z: number, mat: THREE.Material) => {
    const mesh = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), mat);
    mesh.position.set(x, y, z);
    mesh.castShadow = false;
    ship.add(mesh);
    return mesh;
  };
  // Dorsal deck is the top of this slab: center y = 1.05, height 2.2 → top at 2.15.
  add(12.4, 2.2, 41, 0, 1.05, 0, hullMat);
  add(9.2, 1.3, 10, 0, 0.2, 2, dark);
  // Nose
  add(8.4, 1.5, 6, 0, 1.15, -20.2, hullMat);
  add(4.6, 1.1, 4, 0, 1.25, -24.2, dark);
  // Bridge, aft of mid, so a pilot looking toward the nose sees deck.
  add(5.2, 2.4, 6, 0, 3.3, 10, dark);
  add(4.2, 0.7, 2.2, 0, 4.7, 8.6, glass);
  // Sponsons
  add(2.2, 1.2, 16, 7.1, 0.9, -2, dark);
  add(2.2, 1.2, 16, -7.1, 0.9, -2, dark);
  // Engines
  add(2.4, 2.4, 5, 3.4, 1.3, 18.6, dark);
  add(2.4, 2.4, 5, -3.4, 1.3, 18.6, dark);
  const bell = new THREE.Mesh(
    new THREE.CylinderGeometry(0.7, 1.15, 1.6, 12),
    new THREE.MeshStandardMaterial({ color: AMBER, emissive: AMBER, emissiveIntensity: 1.4 }),
  );
  bell.rotation.x = Math.PI / 2;
  bell.position.set(3.4, 1.3, 21.4);
  const bell2 = bell.clone();
  bell2.position.x = -3.4;
  ship.add(bell, bell2);
  // Lane paint
  add(0.18, 0.06, 28, 0, 2.18, -2, amber);
  // Rails
  add(0.25, 0.7, 36, 6.15, 2.4, -1, dark);
  add(0.25, 0.7, 36, -6.15, 2.4, -1, dark);
  // Beacons
  const beacon = new THREE.Mesh(
    new THREE.SphereGeometry(0.22, 10, 10),
    new THREE.MeshStandardMaterial({ color: 0xff5a3c, emissive: 0xff5a3c, emissiveIntensity: 1.5 }),
  );
  beacon.position.set(0, 5.3, 10);
  ship.add(beacon);
  return ship;
}

function buildSuit() {
  const g = new THREE.Group();
  const suit = new THREE.MeshStandardMaterial({ color: SUIT, roughness: 0.55, metalness: 0.25 });
  const visor = new THREE.MeshStandardMaterial({
    color: 0x0e2a2c,
    emissive: TEAL,
    emissiveIntensity: 0.7,
    roughness: 0.15,
  });
  const pack = new THREE.MeshStandardMaterial({ color: 0x222831, metalness: 0.5, roughness: 0.45 });
  const torso = new THREE.Mesh(new THREE.CapsuleGeometry(0.32, 0.55, 4, 8), suit);
  torso.position.y = 1.15;
  const helm = new THREE.Mesh(new THREE.SphereGeometry(0.26, 12, 12), suit);
  helm.position.y = 1.72;
  helm.scale.set(1, 1.05, 1);
  const vis = new THREE.Mesh(new THREE.SphereGeometry(0.18, 10, 10), visor);
  vis.position.set(0, 1.74, -0.12);
  vis.scale.set(1, 0.7, 0.45);
  const tank = new THREE.Mesh(new THREE.BoxGeometry(0.38, 0.42, 0.18), pack);
  tank.position.set(0, 1.2, 0.28);
  const legGeo = new THREE.CapsuleGeometry(0.11, 0.42, 3, 6);
  const legL = new THREE.Mesh(legGeo, suit);
  const legR = new THREE.Mesh(legGeo, suit);
  legL.position.set(-0.16, 0.48, 0);
  legR.position.set(0.16, 0.48, 0);
  g.add(torso, helm, vis, tank, legL, legR);
  return { group: g, legL, legR };
}

function buildRock() {
  const geo = new THREE.IcosahedronGeometry(18, 2);
  const pos = geo.attributes.position;
  if (!pos || !("getX" in pos)) return new THREE.Mesh(new THREE.BoxGeometry(8, 8, 8));
  for (let i = 0; i < pos.count; i++) {
    const nx = pos.getX(i);
    const ny = pos.getY(i);
    const nz = pos.getZ(i);
    const n = Math.hypot(nx, ny, nz) || 1;
    const wobble = 1 + 0.18 * Math.sin(nx * 2.1 + ny) * Math.cos(nz * 1.7);
    pos.setXYZ(i, (nx / n) * 18 * wobble, (ny / n) * 14 * wobble, (nz / n) * 16 * wobble);
  }
  geo.computeVertexNormals();
  return new THREE.Mesh(
    geo,
    new THREE.MeshStandardMaterial({ color: 0x6b6258, roughness: 0.92, metalness: 0.05 }),
  );
}

function openRenderer(): THREE.WebGLRenderer | null {
  const tries: WebGLContextAttributes[] = [
    { alpha: false, antialias: true, depth: true, failIfMajorPerformanceCaveat: false, powerPreference: "default" },
    { alpha: false, antialias: false, depth: true, failIfMajorPerformanceCaveat: false, powerPreference: "low-power" },
  ];
  for (const attrs of tries) {
    const canvas = document.createElement("canvas");
    const gl =
      (canvas.getContext("webgl2", attrs) as WebGL2RenderingContext | null) ||
      (canvas.getContext("webgl", attrs) as WebGLRenderingContext | null);
    if (!gl) continue;
    try {
      return new THREE.WebGLRenderer({ canvas, context: gl, antialias: !!attrs.antialias, alpha: false });
    } catch {
      gl.getExtension("WEBGL_lose_context")?.loseContext();
    }
  }
  return null;
}

function runSoftwareView(
  host: HTMLDivElement,
  sim: DeckSim,
  stick: { current: { x: number; y: number; active: boolean } },
  setHud: (hud: Hud) => void,
) {
  const canvas = document.createElement("canvas");
  canvas.style.cssText = "width:100%;height:100%;display:block;";
  host.appendChild(canvas);
  const ctx = canvas.getContext("2d");
  const keys = new Set<string>();
  const applyKeys = () => {
    if (stick.current.active) {
      if (stick.current.y > 0.35) keys.add("KeyW");
      else keys.delete("KeyW");
      if (stick.current.y < -0.35) keys.add("KeyS");
      else keys.delete("KeyS");
      if (stick.current.x < -0.35) keys.add("KeyA");
      else keys.delete("KeyA");
      if (stick.current.x > 0.35) keys.add("KeyD");
      else keys.delete("KeyD");
    }
    sim.setKeys([...keys]);
  };
  const onKeyDown = (e: KeyboardEvent) => {
    if (e.repeat) return;
    if (e.code === "KeyF" || e.code === "F9") {
      e.preventDefault();
      sim.toggleMode();
      return;
    }
    if (e.code === "KeyC") {
      sim.cam = sim.cam === "chase" ? "deck" : "chase";
      return;
    }
    if (e.code === "KeyR") {
      sim.reset();
      return;
    }
    keys.add(e.code);
    if (e.code === "Space") e.preventDefault();
    applyKeys();
  };
  const onKeyUp = (e: KeyboardEvent) => {
    keys.delete(e.code);
    applyKeys();
  };
  const onBlur = () => {
    keys.clear();
    sim.setKeys([]);
  };
  window.addEventListener("keydown", onKeyDown);
  window.addEventListener("keyup", onKeyUp);
  window.addEventListener("blur", onBlur);
  const resize = () => {
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    canvas.width = Math.max(1, Math.floor(host.clientWidth * dpr));
    canvas.height = Math.max(1, Math.floor(host.clientHeight * dpr));
  };
  resize();
  window.addEventListener("resize", resize);
  window.__controlsTest = {
    getYaw: () => sim.getYaw(),
    getSpeed: () => sim.getSpeed(),
    getLocalX: () => sim.getLocalX(),
    getPlanted: () => sim.planted,
    setKeys: (codes: string[]) => {
      keys.clear();
      for (const c of codes) keys.add(c);
      sim.setKeys(codes);
    },
    freezeShip: (on: boolean) => {
      sim.qaFreeze = on;
    },
  };
  let raf = 0;
  let last = performance.now();
  let hudAcc = 0;
  const loop = (now: number) => {
    const dt = Math.min(0.05, (now - last) / 1000);
    last = now;
    applyKeys();
    sim.step(dt);
    if (ctx) drawFlat(ctx, canvas.width, canvas.height, sim);
    hudAcc += dt;
    if (hudAcc > 0.15) {
      hudAcc = 0;
      setHud({
        mode: sim.mode,
        cam: sim.cam,
        planted: sim.planted,
        shipSpeed: sim.shipSpeed,
        walkSpeed: sim.walkSpeed,
      });
    }
    raf = requestAnimationFrame(loop);
  };
  raf = requestAnimationFrame(loop);
  return () => {
    cancelAnimationFrame(raf);
    window.removeEventListener("keydown", onKeyDown);
    window.removeEventListener("keyup", onKeyUp);
    window.removeEventListener("blur", onBlur);
    window.removeEventListener("resize", resize);
    delete window.__controlsTest;
    if (canvas.parentNode === host) host.removeChild(canvas);
  };
}

function drawFlat(ctx: CanvasRenderingContext2D, w: number, h: number, sim: DeckSim) {
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.fillStyle = "#07080c";
  ctx.fillRect(0, 0, w, h);
  const scale = Math.min(w, h) / 78;
  const origin = sim.ship.p;
  const to = (p: V3) => ({
    x: w / 2 + (p.x - origin.x) * scale,
    y: h / 2 + (p.z - origin.z) * scale,
  });
  const deck = [
    v(-DECK.halfX, DECK.y, DECK.halfZ),
    v(DECK.halfX, DECK.y, DECK.halfZ),
    v(DECK.halfX, DECK.y, -DECK.halfZ),
    v(-DECK.halfX, DECK.y, -DECK.halfZ),
  ].map((p) => to(shipToWorld(sim.ship, p)));
  ctx.beginPath();
  ctx.moveTo(deck[0].x, deck[0].y);
  for (let i = 1; i < deck.length; i++) ctx.lineTo(deck[i].x, deck[i].y);
  ctx.closePath();
  ctx.fillStyle = "#3a4452";
  ctx.fill();
  ctx.strokeStyle = "#e3a008";
  ctx.lineWidth = Math.max(2, scale * 0.15);
  ctx.stroke();
  const nose = to(shipToWorld(sim.ship, v(0, DECK.y, -DECK.halfZ)));
  const mid = to(shipToWorld(sim.ship, v(0, DECK.y, 0)));
  ctx.beginPath();
  ctx.moveTo(mid.x, mid.y);
  ctx.lineTo(nose.x, nose.y);
  ctx.strokeStyle = "#3ddecb";
  ctx.stroke();
  const feet = to(sim.feet);
  ctx.beginPath();
  ctx.arc(feet.x, feet.y, Math.max(6, scale * 0.7), 0, Math.PI * 2);
  ctx.fillStyle = sim.planted && sim.mode === "hull" ? "#3ddecb" : "#e23b3b";
  ctx.fill();
  const rock = to(sim.asteroid);
  ctx.fillStyle = "#6b6258";
  ctx.fillRect(rock.x - 10, rock.y - 10, 20, 20);
}

export function HullView() {
  const mount = useRef<HTMLDivElement>(null);
  const simRef = useRef<DeckSim | null>(null);
  const stick = useRef({ x: 0, y: 0, active: false });
  const [software, setSoftware] = useState(false);
  const [hud, setHud] = useState<Hud>({
    mode: "hull",
    cam: "chase",
    planted: true,
    shipSpeed: 22,
    walkSpeed: 0,
  });

  useEffect(() => {
    const host = mount.current;
    if (!host) return;
    const sim = new DeckSim();
    sim.reset();
    simRef.current = sim;

    const renderer = openRenderer();
    if (!renderer) {
      setSoftware(true);
      const stop = runSoftwareView(host, sim, stick, setHud);
      return () => {
        stop();
        simRef.current = null;
      };
    }
    setSoftware(false);

    renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 1.75));
    renderer.setSize(host.clientWidth, host.clientHeight);
    renderer.setClearColor(0x07080c, 1);
    host.appendChild(renderer.domElement);

    const scene = new THREE.Scene();
    scene.fog = new THREE.FogExp2(0x07080c, 0.0045);
    const camera = new THREE.PerspectiveCamera(62, host.clientWidth / host.clientHeight, 0.08, 800);

    scene.add(new THREE.AmbientLight(0x8ea0c0, 0.55));
    const sun = new THREE.DirectionalLight(0xfff2dd, 1.35);
    sun.position.set(40, 80, 20);
    scene.add(sun);
    const fill = new THREE.DirectionalLight(0x3ddecb, 0.35);
    fill.position.set(-30, 10, -40);
    scene.add(fill);

    const tex = panelTexture();
    if (tex) tex.repeat.set(3, 8);
    const ship = buildShip(tex);
    scene.add(ship);
    const suit = buildSuit();
    scene.add(suit.group);
    const rock = buildRock();
    scene.add(rock);

    const stars = new THREE.BufferGeometry();
    const starPos = new Float32Array(1800 * 3);
    for (let i = 0; i < 1800; i++) {
      const r = 80 + Math.random() * 420;
      const th = Math.random() * Math.PI * 2;
      const ph = Math.acos(2 * Math.random() - 1);
      starPos[i * 3] = r * Math.sin(ph) * Math.cos(th);
      starPos[i * 3 + 1] = r * Math.cos(ph);
      starPos[i * 3 + 2] = r * Math.sin(ph) * Math.sin(th);
    }
    stars.setAttribute("position", new THREE.BufferAttribute(starPos, 3));
    const starPts = new THREE.Points(
      stars,
      new THREE.PointsMaterial({ color: 0xd5dbe6, size: 0.55, sizeAttenuation: true }),
    );
    scene.add(starPts);

    const puff = (hex: string, x: number, y: number, z: number, s: number) => {
      const map = nebulaTexture(hex);
      if (!map) return;
      const mat = new THREE.SpriteMaterial({ map, transparent: true, depthWrite: false, opacity: 0.55 });
      const sprite = new THREE.Sprite(mat);
      sprite.position.set(x, y, z);
      sprite.scale.set(s, s * 0.62, 1);
      scene.add(sprite);
    };
    puff("rgba(40,90,110,0.55)", -80, 20, -180, 220);
    puff("rgba(90,50,30,0.35)", 120, -10, -240, 260);

    const keys = new Set<string>();
    const applyKeys = () => {
      if (stick.current.active) {
        if (stick.current.y > 0.35) keys.add("KeyW");
        else keys.delete("KeyW");
        if (stick.current.y < -0.35) keys.add("KeyS");
        else keys.delete("KeyS");
        if (stick.current.x < -0.35) keys.add("KeyA");
        else keys.delete("KeyA");
        if (stick.current.x > 0.35) keys.add("KeyD");
        else keys.delete("KeyD");
      }
      sim.setKeys([...keys]);
    };

    const onKeyDown = (e: KeyboardEvent) => {
      if (e.repeat) return;
      if (e.code === "KeyF" || e.code === "F9") {
        e.preventDefault();
        sim.toggleMode();
        return;
      }
      if (e.code === "KeyC") {
        sim.cam = sim.cam === "chase" ? "deck" : "chase";
        return;
      }
      if (e.code === "KeyR") {
        sim.reset();
        return;
      }
      keys.add(e.code);
      if (e.code === "Space") e.preventDefault();
      applyKeys();
    };
    const onKeyUp = (e: KeyboardEvent) => {
      keys.delete(e.code);
      applyKeys();
    };
    const onBlur = () => {
      keys.clear();
      sim.setKeys([]);
    };
    window.addEventListener("keydown", onKeyDown);
    window.addEventListener("keyup", onKeyUp);
    window.addEventListener("blur", onBlur);

    const canvas = renderer.domElement;
    const onClick = () => {
      if (window.matchMedia("(pointer: fine)").matches) canvas.requestPointerLock();
    };
    canvas.addEventListener("click", onClick);
    const onMouse = (e: MouseEvent) => {
      if (document.pointerLockElement !== canvas) return;
      sim.addLook(e.movementX, e.movementY);
    };
    window.addEventListener("mousemove", onMouse);

    let lookId = -1;
    const onTouchStart = (e: TouchEvent) => {
      for (const t of e.changedTouches) {
        if (t.clientX > window.innerWidth * 0.45) lookId = t.identifier;
      }
    };
    let lastLook: { x: number; y: number } | null = null;
    const onTouchMove = (e: TouchEvent) => {
      for (const t of e.changedTouches) {
        if (t.identifier !== lookId) continue;
        if (lastLook) sim.addLook(t.clientX - lastLook.x, t.clientY - lastLook.y);
        lastLook = { x: t.clientX, y: t.clientY };
      }
    };
    const onTouchEnd = (e: TouchEvent) => {
      for (const t of e.changedTouches) {
        if (t.identifier === lookId) {
          lookId = -1;
          lastLook = null;
        }
      }
    };
    canvas.addEventListener("touchstart", onTouchStart, { passive: true });
    canvas.addEventListener("touchmove", onTouchMove, { passive: true });
    canvas.addEventListener("touchend", onTouchEnd);

    const onResize = () => {
      if (!host) return;
      const w = host.clientWidth;
      const h = host.clientHeight;
      camera.aspect = w / Math.max(h, 1);
      camera.updateProjectionMatrix();
      renderer.setSize(w, h);
    };
    window.addEventListener("resize", onResize);

    window.__controlsTest = {
      getYaw: () => sim.getYaw(),
      getSpeed: () => sim.getSpeed(),
      getLocalX: () => sim.getLocalX(),
      getPlanted: () => sim.planted,
      setKeys: (codes: string[]) => {
        keys.clear();
        for (const c of codes) keys.add(c);
        sim.setKeys(codes);
      },
      freezeShip: (on: boolean) => {
        sim.qaFreeze = on;
      },
    };

    let raf = 0;
    let last = performance.now();
    let hudAcc = 0;
    const loop = (now: number) => {
      const dt = (now - last) / 1000;
      last = now;
      applyKeys();
      sim.step(dt);
      const sp = sim.ship.p;
      const sq = sim.ship.q;
      ship.position.set(sp.x, sp.y, sp.z);
      setQuat(ship, sq);
      const feet = sim.feet;
      suit.group.position.set(feet.x, feet.y, feet.z);
      setQuat(suit.group, sim.figureQuat());
      const swing = Math.sin(sim.time * Math.max(sim.walkSpeed, 0) * 1.4) * (sim.walkSpeed > 0.2 ? 0.45 : 0);
      suit.legL.rotation.x = swing;
      suit.legR.rotation.x = -swing;
      rock.position.set(sim.asteroid.x, sim.asteroid.y, sim.asteroid.z);

      const eye = sim.eye();
      const body = sim.bodyQuat();
      const forward = qRot(body, v(0, 0, -1));
      const up = qRot(body, v(0, 1, 0));
      if (sim.cam === "deck") {
        camera.position.set(eye.x, eye.y, eye.z);
        setQuat(camera, body);
        camera.up.set(up.x, up.y, up.z);
        suit.group.visible = false;
      } else {
        suit.group.visible = true;
        const dist = 12;
        const lift = 4.2;
        camera.position.set(
          eye.x - forward.x * dist + up.x * lift,
          eye.y - forward.y * dist + up.y * lift,
          eye.z - forward.z * dist + up.z * lift,
        );
        camera.up.set(up.x, up.y, up.z);
        camera.lookAt(eye.x + forward.x * 2, eye.y + forward.y * 2, eye.z + forward.z * 2);
      }
      renderer.render(scene, camera);

      hudAcc += dt;
      if (hudAcc > 0.15) {
        hudAcc = 0;
        setHud({
          mode: sim.mode,
          cam: sim.cam,
          planted: sim.planted,
          shipSpeed: sim.shipSpeed,
          walkSpeed: sim.walkSpeed,
        });
      }
      raf = requestAnimationFrame(loop);
    };
    raf = requestAnimationFrame(loop);

    return () => {
      cancelAnimationFrame(raf);
      window.removeEventListener("keydown", onKeyDown);
      window.removeEventListener("keyup", onKeyUp);
      window.removeEventListener("blur", onBlur);
      window.removeEventListener("mousemove", onMouse);
      window.removeEventListener("resize", onResize);
      canvas.removeEventListener("click", onClick);
      canvas.removeEventListener("touchstart", onTouchStart);
      canvas.removeEventListener("touchmove", onTouchMove);
      canvas.removeEventListener("touchend", onTouchEnd);
      if (document.pointerLockElement === canvas) document.exitPointerLock();
      delete window.__controlsTest;
      renderer.dispose();
      host.removeChild(renderer.domElement);
      simRef.current = null;
    };
  }, []);

  return (
    <div className="relative h-dvh w-full overflow-hidden bg-bg text-fg">
      <div ref={mount} className="absolute inset-0" />
      <div className="pointer-events-none absolute inset-0 flex flex-col justify-between p-4 sm:p-6">
        <header className="flex items-start justify-between gap-3">
          <div>
            <p className="font-display text-2xl leading-none tracking-widest text-amber sm:text-3xl">HULLWALKER</p>
            <p className="mt-1 max-w-xs font-mono text-xs text-muted">
              Walk the deck while someone else flies the CV. F toggles the lock here; in game it is F9. Sit down for warps.
            </p>
            {software && (
              <p className="mt-1 max-w-xs font-mono text-xs text-amber">
                2D view. This browser could not create a WebGL context.
              </p>
            )}
          </div>
          <div className="pointer-events-auto flex flex-col items-end gap-2">
            <span
              className={`font-mono text-xs tracking-widest ${hud.planted && hud.mode === "hull" ? "text-teal" : "text-danger"}`}
            >
              {hud.mode === "vanilla" ? "VANILLA · LEFT BEHIND" : hud.planted ? "PLANTED ON DECK" : "DRIFTING"}
            </span>
            <span className="font-mono text-xs text-muted">CV {hud.shipSpeed.toFixed(0)} m/s · autopilot</span>
          </div>
        </header>

        <div />

        <footer className="flex flex-wrap items-end justify-between gap-3">
          <div className="pointer-events-auto flex flex-wrap gap-2">
            <button
              type="button"
              className="bg-amber px-3 py-2 font-display text-sm tracking-wide text-bg"
              onClick={() => simRef.current?.toggleMode()}
            >
              {hud.mode === "hull" ? "F · Vanilla collision" : "F · Plant boots"}
            </button>
            <button
              type="button"
              className="border border-line bg-panel px-3 py-2 font-display text-sm tracking-wide text-fg"
              onClick={() => {
                const s = simRef.current;
                if (!s) return;
                s.cam = s.cam === "chase" ? "deck" : "chase";
                setHud((h) => ({ ...h, cam: s.cam }));
              }}
            >
              <Eye className="mr-1 inline size-4" />
              {hud.cam === "chase" ? "C · On the deck" : "C · Pull back"}
            </button>
            <button
              type="button"
              className="border border-line bg-panel px-3 py-2 font-display text-sm tracking-wide text-fg"
              onClick={() => simRef.current?.reset()}
            >
              <RotateCcw className="mr-1 inline size-4" />R
            </button>
            <a
              href="/download"
              className="border border-line bg-panel px-3 py-2 font-display text-sm tracking-wide text-teal"
            >
              <Download className="mr-1 inline size-4" />
              Installer
            </a>
          </div>
          <p className="max-w-sm text-right font-mono text-xs leading-relaxed text-muted">
            WASD walk · Alt run · mouse look · Space jump · the pilot flies the ship
          </p>
        </footer>
      </div>
      <Stick
        onChange={(x, y, active) => {
          stick.current = { x, y, active };
        }}
      />
    </div>
  );
}

function Stick({ onChange }: { onChange: (x: number, y: number, active: boolean) => void }) {
  const pad = useRef<HTMLDivElement>(null);
  const origin = useRef<{ x: number; y: number } | null>(null);
  const [knob, setKnob] = useState({ x: 0, y: 0 });

  useEffect(() => {
    const el = pad.current;
    if (!el) return;
    const start = (e: TouchEvent) => {
      const t = e.changedTouches[0];
      if (!t) return;
      origin.current = { x: t.clientX, y: t.clientY };
    };
    const move = (e: TouchEvent) => {
      if (!origin.current) return;
      const t = [...e.touches].find(Boolean);
      if (!t) return;
      const dx = t.clientX - origin.current.x;
      const dy = t.clientY - origin.current.y;
      const cx = Math.max(-36, Math.min(36, dx));
      const cy = Math.max(-36, Math.min(36, dy));
      setKnob({ x: cx, y: cy });
      onChange(cx / 36, -cy / 36, true);
    };
    const end = () => {
      origin.current = null;
      setKnob({ x: 0, y: 0 });
      onChange(0, 0, false);
    };
    el.addEventListener("touchstart", start, { passive: true });
    el.addEventListener("touchmove", move, { passive: true });
    el.addEventListener("touchend", end);
    el.addEventListener("touchcancel", end);
    return () => {
      el.removeEventListener("touchstart", start);
      el.removeEventListener("touchmove", move);
      el.removeEventListener("touchend", end);
      el.removeEventListener("touchcancel", end);
    };
  }, [onChange]);

  return (
    <div
      ref={pad}
      className="absolute bottom-24 left-4 size-24 rounded-full border border-line bg-panel/70 sm:hidden"
      style={{ touchAction: "none" }}
    >
      <div
        className="absolute left-1/2 top-1/2 size-10 -translate-x-1/2 -translate-y-1/2 rounded-full bg-amber"
        style={{ transform: `translate(calc(-50% + ${knob.x}px), calc(-50% + ${knob.y}px))` }}
      />
    </div>
  );
}

declare global {
  interface Window {
    __controlsTest?: {
      getYaw: () => number;
      getSpeed: () => number;
      getLocalX: () => number;
      getPlanted: () => boolean;
      setKeys: (codes: string[]) => void;
      freezeShip: (on: boolean) => void;
    };
  }
}
