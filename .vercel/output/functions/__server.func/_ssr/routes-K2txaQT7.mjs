import { i as __toESM } from "../_runtime.mjs";
import { G as require_jsx_runtime, K as require_react } from "../_libs/@tanstack/react-router+[...].mjs";
import { i as Download, n as RotateCcw, r as Eye } from "../_libs/lucide-react.mjs";
import { C as SpriteMaterial, S as Sprite, _ as PointsMaterial, a as BufferGeometry, b as Scene, c as CylinderGeometry, d as Group, f as IcosahedronGeometry, g as Points, h as PerspectiveCamera, i as BufferAttribute, l as DirectionalLight, m as MeshStandardMaterial, n as AmbientLight, o as CanvasTexture, p as Mesh, r as BoxGeometry, s as CapsuleGeometry, t as WebGLRenderer, u as FogExp2, v as RepeatWrapping, x as SphereGeometry, y as SRGBColorSpace } from "../_libs/three.mjs";
//#region node_modules/.nitro/vite/services/ssr/assets/routes-K2txaQT7.js
var import_react = /* @__PURE__ */ __toESM(require_react());
var import_jsx_runtime = require_jsx_runtime();
function v(x, y, z) {
	return {
		x,
		y,
		z
	};
}
function vadd(a, b) {
	return {
		x: a.x + b.x,
		y: a.y + b.y,
		z: a.z + b.z
	};
}
function vsub(a, b) {
	return {
		x: a.x - b.x,
		y: a.y - b.y,
		z: a.z - b.z
	};
}
function vscale(a, s) {
	return {
		x: a.x * s,
		y: a.y * s,
		z: a.z * s
	};
}
function vlen(a) {
	return Math.hypot(a.x, a.y, a.z);
}
function qMul(a, b) {
	return {
		x: a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
		y: a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
		z: a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w,
		w: a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z
	};
}
function qInv(q) {
	return {
		x: -q.x,
		y: -q.y,
		z: -q.z,
		w: q.w
	};
}
function qNorm(q) {
	const l = Math.hypot(q.x, q.y, q.z, q.w) || 1;
	return {
		x: q.x / l,
		y: q.y / l,
		z: q.z / l,
		w: q.w / l
	};
}
/** Yaw (Y), pitch (X), roll (Z). Yaw 0 faces world −Z. */
function qYXZ(yaw, pitch, roll) {
	const hy = yaw * .5;
	const hp = pitch * .5;
	const hr = roll * .5;
	const cy = Math.cos(hy);
	const sy = Math.sin(hy);
	const cp = Math.cos(hp);
	const sp = Math.sin(hp);
	const cr = Math.cos(hr);
	const sr = Math.sin(hr);
	const qy = {
		x: 0,
		y: sy,
		z: 0,
		w: cy
	};
	const qp = {
		x: sp,
		y: 0,
		z: 0,
		w: cp
	};
	const qr = {
		x: 0,
		y: 0,
		z: sr,
		w: cr
	};
	return qNorm(qMul(qMul(qy, qp), qr));
}
function qRot(q, p) {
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
		z: p.z + w * tz + (x * ty - y * tx)
	};
}
function shipToWorld(ship, local) {
	return vadd(ship.p, qRot(ship.q, local));
}
function worldToShip(ship, world) {
	return qRot(qInv(ship.q), vsub(world, ship.p));
}
/** Forward on the deck. Yaw 0 → world/local −Z. +strafe is the player's right. */
function basis(yaw) {
	return {
		fwd: {
			x: -Math.sin(yaw),
			y: 0,
			z: -Math.cos(yaw)
		},
		right: {
			x: Math.cos(yaw),
			y: 0,
			z: -Math.sin(yaw)
		}
	};
}
var DECK = {
	halfX: 6.2,
	halfZ: 20.5,
	y: 2.15
};
function stickToDeck(local) {
	return {
		x: Math.max(-DECK.halfX, Math.min(DECK.halfX, local.x)),
		y: DECK.y,
		z: Math.max(-DECK.halfZ, Math.min(DECK.halfZ, local.z))
	};
}
var WALK = 4.6;
var SHIP_CRUISE = 22;
var EYE = 1.62;
var DeckSim = class {
	mode = "hull";
	cam = "chase";
	planted = true;
	time = 0;
	shipSpeed = SHIP_CRUISE;
	walkSpeed = 0;
	feet = v(0, DECK.y, 6);
	/** Deck-relative facing when planted. World yaw when drifting. 0 looks along −Z. */
	yaw = 0;
	pitch = .12;
	local = v(0, DECK.y, 6);
	/** World velocity while not planted, m/s. */
	drift = v(0, 0, 0);
	ship = {
		p: v(0, 36, 0),
		q: qYXZ(0, 0, 0)
	};
	asteroid = v(70, -18, -260);
	qaFreeze = false;
	keys = /* @__PURE__ */ new Set();
	lookDx = 0;
	lookDy = 0;
	strafeSample = 0;
	shipYawAngle = 0;
	roll = 0;
	constructor() {
		this.feet = shipToWorld(this.ship, this.local);
	}
	setKeys(codes) {
		this.keys = new Set(codes);
	}
	addLook(dx, dy) {
		this.lookDx += dx;
		this.lookDy += dy;
	}
	getYaw() {
		return this.worldYaw();
	}
	worldYaw() {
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
		this.pitch = .12;
		this.local = v(0, DECK.y, -2);
		this.drift = v(0, 0, 0);
		this.shipYawAngle = 0;
		this.roll = 0;
		this.ship = {
			p: v(0, 28, 0),
			q: qYXZ(0, 0, 0)
		};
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
		if (this.planted && this.mode === "hull") return qYXZ(this.shipYawAngle + this.yaw, this.pitch, this.roll);
		return qYXZ(this.yaw, this.pitch, 0);
	}
	eye() {
		return vadd(this.feet, vscale(qRot(this.bodyQuat(), v(0, 1, 0)), EYE));
	}
	step(dt) {
		dt = Math.min(Math.max(dt, 0), .05);
		this.time += dt;
		this.yaw -= this.lookDx * .0022;
		this.pitch = Math.max(-1.1, Math.min(1.1, this.pitch + this.lookDy * .002));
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
		this.walkSpeed = mag > 0 ? sprint ? WALK * 1.65 : WALK : 0;
		const step = vscale(wish, this.walkSpeed * dt);
		const jump = this.held("Space");
		if (this.planted && this.mode === "hull") {
			const next = vadd(this.local, step);
			const off = Math.abs(next.x) > DECK.halfX + .02 || Math.abs(next.z) > DECK.halfZ + .02;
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
	integrateShip(dt) {
		if (this.qaFreeze) {
			this.shipSpeed = 0;
			this.roll = 0;
			this.shipYawAngle = 0;
			this.ship = {
				p: this.ship.p,
				q: qYXZ(0, 0, 0)
			};
			return;
		}
		const t = this.time;
		this.shipSpeed = Math.max(8, SHIP_CRUISE + Math.sin(t * .07) * 8 + Math.sin(t * .19 + 1.3) * 3);
		const turn = Math.sin(t * .09) * .11 + Math.sin(t * .23 + .7) * .04;
		this.shipYawAngle += turn * dt;
		const nose = v(-Math.sin(this.shipYawAngle), 0, -Math.cos(this.shipYawAngle));
		const flat = vadd(v(this.ship.p.x, 0, this.ship.p.z), vscale(nose, this.shipSpeed * dt));
		this.roll = -turn * .9 + Math.sin(t * .33) * .04;
		const pitch = Math.sin(t * .2) * .04;
		const q = qYXZ(this.shipYawAngle, pitch, this.roll);
		this.ship = {
			p: v(flat.x, 28 + Math.sin(t * .25) * 6, flat.z),
			q
		};
	}
	release(jump) {
		this.feet = shipToWorld(this.ship, this.local);
		const shipVel = vscale(qRot(this.ship.q, v(0, 0, -1)), this.shipSpeed);
		const hop = jump ? qRot(this.ship.q, v(0, 6.2, 0)) : v(0, 0, 0);
		this.drift = this.mode === "hull" ? vadd(shipVel, hop) : hop;
		if (this.mode === "vanilla") this.drift = hop;
		this.yaw = this.shipYawAngle + this.yaw;
		this.planted = false;
	}
	capture() {
		const local = worldToShip(this.ship, this.feet);
		this.local = stickToDeck(local);
		this.yaw = this.yaw - this.shipYawAngle;
		this.feet = shipToWorld(this.ship, this.local);
		this.drift = v(0, 0, 0);
		this.planted = true;
	}
	overDeck() {
		const local = worldToShip(this.ship, this.feet);
		return Math.abs(local.x) <= DECK.halfX && Math.abs(local.z) <= DECK.halfZ && local.y >= DECK.y - .25 && local.y <= DECK.y + .45;
	}
	recenter() {
		const p = this.ship.p;
		if (p.x * p.x + p.z * p.z < 78400) return;
		const shift = v(p.x, 0, p.z);
		this.ship = {
			p: vsub(p, shift),
			q: this.ship.q
		};
		this.feet = vsub(this.feet, shift);
		this.asteroid = vsub(this.asteroid, shift);
		if (vlen(vsub(this.asteroid, this.ship.p)) < 50) this.asteroid = v(60, -16, this.ship.p.z - 280);
	}
	held(code) {
		return this.keys.has(code);
	}
};
var STEEL_DARK = 2765634;
var HULL = 6055796;
var AMBER = 14917640;
var TEAL = 4054731;
var SUIT = 3107397;
function setQuat(obj, q) {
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
	const tex = new CanvasTexture(c);
	tex.wrapS = tex.wrapT = RepeatWrapping;
	tex.anisotropy = 4;
	tex.colorSpace = SRGBColorSpace;
	return tex;
}
function nebulaTexture(hex) {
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
	const tex = new CanvasTexture(c);
	tex.colorSpace = SRGBColorSpace;
	return tex;
}
function buildShip(tex) {
	const ship = new Group();
	const hullMat = new MeshStandardMaterial({
		color: HULL,
		map: tex,
		metalness: .62,
		roughness: .42
	});
	const dark = new MeshStandardMaterial({
		color: STEEL_DARK,
		metalness: .4,
		roughness: .7
	});
	const amber = new MeshStandardMaterial({
		color: AMBER,
		emissive: AMBER,
		emissiveIntensity: .8,
		roughness: .4
	});
	const glass = new MeshStandardMaterial({
		color: 1195584,
		emissive: TEAL,
		emissiveIntensity: .35,
		metalness: .2,
		roughness: .15
	});
	const add = (w, h, d, x, y, z, mat) => {
		const mesh = new Mesh(new BoxGeometry(w, h, d), mat);
		mesh.position.set(x, y, z);
		mesh.castShadow = false;
		ship.add(mesh);
		return mesh;
	};
	add(12.4, 2.2, 41, 0, 1.05, 0, hullMat);
	add(9.2, 1.3, 10, 0, .2, 2, dark);
	add(8.4, 1.5, 6, 0, 1.15, -20.2, hullMat);
	add(4.6, 1.1, 4, 0, 1.25, -24.2, dark);
	add(5.2, 2.4, 6, 0, 3.3, 10, dark);
	add(4.2, .7, 2.2, 0, 4.7, 8.6, glass);
	add(2.2, 1.2, 16, 7.1, .9, -2, dark);
	add(2.2, 1.2, 16, -7.1, .9, -2, dark);
	add(2.4, 2.4, 5, 3.4, 1.3, 18.6, dark);
	add(2.4, 2.4, 5, -3.4, 1.3, 18.6, dark);
	const bell = new Mesh(new CylinderGeometry(.7, 1.15, 1.6, 12), new MeshStandardMaterial({
		color: AMBER,
		emissive: AMBER,
		emissiveIntensity: 1.4
	}));
	bell.rotation.x = Math.PI / 2;
	bell.position.set(3.4, 1.3, 21.4);
	const bell2 = bell.clone();
	bell2.position.x = -3.4;
	ship.add(bell, bell2);
	add(.18, .06, 28, 0, 2.18, -2, amber);
	add(.25, .7, 36, 6.15, 2.4, -1, dark);
	add(.25, .7, 36, -6.15, 2.4, -1, dark);
	const beacon = new Mesh(new SphereGeometry(.22, 10, 10), new MeshStandardMaterial({
		color: 16734780,
		emissive: 16734780,
		emissiveIntensity: 1.5
	}));
	beacon.position.set(0, 5.3, 10);
	ship.add(beacon);
	return ship;
}
function buildSuit() {
	const g = new Group();
	const suit = new MeshStandardMaterial({
		color: SUIT,
		roughness: .55,
		metalness: .25
	});
	const visor = new MeshStandardMaterial({
		color: 928300,
		emissive: TEAL,
		emissiveIntensity: .7,
		roughness: .15
	});
	const pack = new MeshStandardMaterial({
		color: 2238513,
		metalness: .5,
		roughness: .45
	});
	const torso = new Mesh(new CapsuleGeometry(.32, .55, 4, 8), suit);
	torso.position.y = 1.15;
	const helm = new Mesh(new SphereGeometry(.26, 12, 12), suit);
	helm.position.y = 1.72;
	helm.scale.set(1, 1.05, 1);
	const vis = new Mesh(new SphereGeometry(.18, 10, 10), visor);
	vis.position.set(0, 1.74, -.12);
	vis.scale.set(1, .7, .45);
	const tank = new Mesh(new BoxGeometry(.38, .42, .18), pack);
	tank.position.set(0, 1.2, .28);
	const legGeo = new CapsuleGeometry(.11, .42, 3, 6);
	const legL = new Mesh(legGeo, suit);
	const legR = new Mesh(legGeo, suit);
	legL.position.set(-.16, .48, 0);
	legR.position.set(.16, .48, 0);
	g.add(torso, helm, vis, tank, legL, legR);
	return {
		group: g,
		legL,
		legR
	};
}
function buildRock() {
	const geo = new IcosahedronGeometry(18, 2);
	const pos = geo.attributes.position;
	if (!pos || !("getX" in pos)) return new Mesh(new BoxGeometry(8, 8, 8));
	for (let i = 0; i < pos.count; i++) {
		const nx = pos.getX(i);
		const ny = pos.getY(i);
		const nz = pos.getZ(i);
		const n = Math.hypot(nx, ny, nz) || 1;
		const wobble = 1 + .18 * Math.sin(nx * 2.1 + ny) * Math.cos(nz * 1.7);
		pos.setXYZ(i, nx / n * 18 * wobble, ny / n * 14 * wobble, nz / n * 16 * wobble);
	}
	geo.computeVertexNormals();
	return new Mesh(geo, new MeshStandardMaterial({
		color: 7037528,
		roughness: .92,
		metalness: .05
	}));
}
function openRenderer() {
	for (const attrs of [{
		alpha: false,
		antialias: true,
		depth: true,
		failIfMajorPerformanceCaveat: false,
		powerPreference: "default"
	}, {
		alpha: false,
		antialias: false,
		depth: true,
		failIfMajorPerformanceCaveat: false,
		powerPreference: "low-power"
	}]) {
		const canvas = document.createElement("canvas");
		const gl = canvas.getContext("webgl2", attrs) || canvas.getContext("webgl", attrs);
		if (!gl) continue;
		try {
			return new WebGLRenderer({
				canvas,
				context: gl,
				antialias: !!attrs.antialias,
				alpha: false
			});
		} catch {
			gl.getExtension("WEBGL_lose_context")?.loseContext();
		}
	}
	return null;
}
function runSoftwareView(host, sim, stick, setHud) {
	const canvas = document.createElement("canvas");
	canvas.style.cssText = "width:100%;height:100%;display:block;";
	host.appendChild(canvas);
	const ctx = canvas.getContext("2d");
	const keys = /* @__PURE__ */ new Set();
	const applyKeys = () => {
		if (stick.current.active) {
			if (stick.current.y > .35) keys.add("KeyW");
			else keys.delete("KeyW");
			if (stick.current.y < -.35) keys.add("KeyS");
			else keys.delete("KeyS");
			if (stick.current.x < -.35) keys.add("KeyA");
			else keys.delete("KeyA");
			if (stick.current.x > .35) keys.add("KeyD");
			else keys.delete("KeyD");
		}
		sim.setKeys([...keys]);
	};
	const onKeyDown = (e) => {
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
	const onKeyUp = (e) => {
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
		setKeys: (codes) => {
			keys.clear();
			for (const c of codes) keys.add(c);
			sim.setKeys(codes);
		},
		freezeShip: (on) => {
			sim.qaFreeze = on;
		}
	};
	let raf = 0;
	let last = performance.now();
	let hudAcc = 0;
	const loop = (now) => {
		const dt = Math.min(.05, (now - last) / 1e3);
		last = now;
		applyKeys();
		sim.step(dt);
		if (ctx) drawFlat(ctx, canvas.width, canvas.height, sim);
		hudAcc += dt;
		if (hudAcc > .15) {
			hudAcc = 0;
			setHud({
				mode: sim.mode,
				cam: sim.cam,
				planted: sim.planted,
				shipSpeed: sim.shipSpeed,
				walkSpeed: sim.walkSpeed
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
function drawFlat(ctx, w, h, sim) {
	ctx.setTransform(1, 0, 0, 1, 0, 0);
	ctx.fillStyle = "#07080c";
	ctx.fillRect(0, 0, w, h);
	const scale = Math.min(w, h) / 78;
	const origin = sim.ship.p;
	const to = (p) => ({
		x: w / 2 + (p.x - origin.x) * scale,
		y: h / 2 + (p.z - origin.z) * scale
	});
	const deck = [
		v(-DECK.halfX, DECK.y, DECK.halfZ),
		v(DECK.halfX, DECK.y, DECK.halfZ),
		v(DECK.halfX, DECK.y, -DECK.halfZ),
		v(-DECK.halfX, DECK.y, -DECK.halfZ)
	].map((p) => to(shipToWorld(sim.ship, p)));
	ctx.beginPath();
	ctx.moveTo(deck[0].x, deck[0].y);
	for (let i = 1; i < deck.length; i++) ctx.lineTo(deck[i].x, deck[i].y);
	ctx.closePath();
	ctx.fillStyle = "#3a4452";
	ctx.fill();
	ctx.strokeStyle = "#e3a008";
	ctx.lineWidth = Math.max(2, scale * .15);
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
	ctx.arc(feet.x, feet.y, Math.max(6, scale * .7), 0, Math.PI * 2);
	ctx.fillStyle = sim.planted && sim.mode === "hull" ? "#3ddecb" : "#e23b3b";
	ctx.fill();
	const rock = to(sim.asteroid);
	ctx.fillStyle = "#6b6258";
	ctx.fillRect(rock.x - 10, rock.y - 10, 20, 20);
}
function HullView() {
	const mount = (0, import_react.useRef)(null);
	const simRef = (0, import_react.useRef)(null);
	const stick = (0, import_react.useRef)({
		x: 0,
		y: 0,
		active: false
	});
	const [software, setSoftware] = (0, import_react.useState)(false);
	const [hud, setHud] = (0, import_react.useState)({
		mode: "hull",
		cam: "chase",
		planted: true,
		shipSpeed: 22,
		walkSpeed: 0
	});
	(0, import_react.useEffect)(() => {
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
		renderer.setClearColor(460812, 1);
		host.appendChild(renderer.domElement);
		const scene = new Scene();
		scene.fog = new FogExp2(460812, .0045);
		const camera = new PerspectiveCamera(62, host.clientWidth / host.clientHeight, .08, 800);
		scene.add(new AmbientLight(9347264, .55));
		const sun = new DirectionalLight(16773853, 1.35);
		sun.position.set(40, 80, 20);
		scene.add(sun);
		const fill = new DirectionalLight(4054731, .35);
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
		const stars = new BufferGeometry();
		const starPos = /* @__PURE__ */ new Float32Array(5400);
		for (let i = 0; i < 1800; i++) {
			const r = 80 + Math.random() * 420;
			const th = Math.random() * Math.PI * 2;
			const ph = Math.acos(2 * Math.random() - 1);
			starPos[i * 3] = r * Math.sin(ph) * Math.cos(th);
			starPos[i * 3 + 1] = r * Math.cos(ph);
			starPos[i * 3 + 2] = r * Math.sin(ph) * Math.sin(th);
		}
		stars.setAttribute("position", new BufferAttribute(starPos, 3));
		const starPts = new Points(stars, new PointsMaterial({
			color: 14015462,
			size: .55,
			sizeAttenuation: true
		}));
		scene.add(starPts);
		const puff = (hex, x, y, z, s) => {
			const map = nebulaTexture(hex);
			if (!map) return;
			const mat = new SpriteMaterial({
				map,
				transparent: true,
				depthWrite: false,
				opacity: .55
			});
			const sprite = new Sprite(mat);
			sprite.position.set(x, y, z);
			sprite.scale.set(s, s * .62, 1);
			scene.add(sprite);
		};
		puff("rgba(40,90,110,0.55)", -80, 20, -180, 220);
		puff("rgba(90,50,30,0.35)", 120, -10, -240, 260);
		const keys = /* @__PURE__ */ new Set();
		const applyKeys = () => {
			if (stick.current.active) {
				if (stick.current.y > .35) keys.add("KeyW");
				else keys.delete("KeyW");
				if (stick.current.y < -.35) keys.add("KeyS");
				else keys.delete("KeyS");
				if (stick.current.x < -.35) keys.add("KeyA");
				else keys.delete("KeyA");
				if (stick.current.x > .35) keys.add("KeyD");
				else keys.delete("KeyD");
			}
			sim.setKeys([...keys]);
		};
		const onKeyDown = (e) => {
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
		const onKeyUp = (e) => {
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
		const onMouse = (e) => {
			if (document.pointerLockElement !== canvas) return;
			sim.addLook(e.movementX, e.movementY);
		};
		window.addEventListener("mousemove", onMouse);
		let lookId = -1;
		const onTouchStart = (e) => {
			for (const t of e.changedTouches) if (t.clientX > window.innerWidth * .45) lookId = t.identifier;
		};
		let lastLook = null;
		const onTouchMove = (e) => {
			for (const t of e.changedTouches) {
				if (t.identifier !== lookId) continue;
				if (lastLook) sim.addLook(t.clientX - lastLook.x, t.clientY - lastLook.y);
				lastLook = {
					x: t.clientX,
					y: t.clientY
				};
			}
		};
		const onTouchEnd = (e) => {
			for (const t of e.changedTouches) if (t.identifier === lookId) {
				lookId = -1;
				lastLook = null;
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
			setKeys: (codes) => {
				keys.clear();
				for (const c of codes) keys.add(c);
				sim.setKeys(codes);
			},
			freezeShip: (on) => {
				sim.qaFreeze = on;
			}
		};
		let raf = 0;
		let last = performance.now();
		let hudAcc = 0;
		const loop = (now) => {
			const dt = (now - last) / 1e3;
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
			const swing = Math.sin(sim.time * Math.max(sim.walkSpeed, 0) * 1.4) * (sim.walkSpeed > .2 ? .45 : 0);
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
				camera.position.set(eye.x - forward.x * dist + up.x * lift, eye.y - forward.y * dist + up.y * lift, eye.z - forward.z * dist + up.z * lift);
				camera.up.set(up.x, up.y, up.z);
				camera.lookAt(eye.x + forward.x * 2, eye.y + forward.y * 2, eye.z + forward.z * 2);
			}
			renderer.render(scene, camera);
			hudAcc += dt;
			if (hudAcc > .15) {
				hudAcc = 0;
				setHud({
					mode: sim.mode,
					cam: sim.cam,
					planted: sim.planted,
					shipSpeed: sim.shipSpeed,
					walkSpeed: sim.walkSpeed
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
	return /* @__PURE__ */ (0, import_jsx_runtime.jsxs)("div", {
		className: "relative h-dvh w-full overflow-hidden bg-bg text-fg",
		children: [
			/* @__PURE__ */ (0, import_jsx_runtime.jsx)("div", {
				ref: mount,
				className: "absolute inset-0"
			}),
			/* @__PURE__ */ (0, import_jsx_runtime.jsxs)("div", {
				className: "pointer-events-none absolute inset-0 flex flex-col justify-between p-4 sm:p-6",
				children: [
					/* @__PURE__ */ (0, import_jsx_runtime.jsxs)("header", {
						className: "flex items-start justify-between gap-3",
						children: [/* @__PURE__ */ (0, import_jsx_runtime.jsxs)("div", { children: [
							/* @__PURE__ */ (0, import_jsx_runtime.jsx)("p", {
								className: "font-display text-2xl leading-none tracking-widest text-amber sm:text-3xl",
								children: "HULLWALKER"
							}),
							/* @__PURE__ */ (0, import_jsx_runtime.jsx)("p", {
								className: "mt-1 max-w-xs font-mono text-xs text-muted",
								children: "Walk the deck while someone else flies the CV. F toggles the lock here; in game it is F9. Sit down for warps."
							}),
							software && /* @__PURE__ */ (0, import_jsx_runtime.jsx)("p", {
								className: "mt-1 max-w-xs font-mono text-xs text-amber",
								children: "2D view. This browser could not create a WebGL context."
							})
						] }), /* @__PURE__ */ (0, import_jsx_runtime.jsxs)("div", {
							className: "pointer-events-auto flex flex-col items-end gap-2",
							children: [/* @__PURE__ */ (0, import_jsx_runtime.jsx)("span", {
								className: `font-mono text-xs tracking-widest ${hud.planted && hud.mode === "hull" ? "text-teal" : "text-danger"}`,
								children: hud.mode === "vanilla" ? "VANILLA · LEFT BEHIND" : hud.planted ? "PLANTED ON DECK" : "DRIFTING"
							}), /* @__PURE__ */ (0, import_jsx_runtime.jsxs)("span", {
								className: "font-mono text-xs text-muted",
								children: [
									"CV ",
									hud.shipSpeed.toFixed(0),
									" m/s · autopilot"
								]
							})]
						})]
					}),
					/* @__PURE__ */ (0, import_jsx_runtime.jsx)("div", {}),
					/* @__PURE__ */ (0, import_jsx_runtime.jsxs)("footer", {
						className: "flex flex-wrap items-end justify-between gap-3",
						children: [/* @__PURE__ */ (0, import_jsx_runtime.jsxs)("div", {
							className: "pointer-events-auto flex flex-wrap gap-2",
							children: [
								/* @__PURE__ */ (0, import_jsx_runtime.jsx)("button", {
									type: "button",
									className: "bg-amber px-3 py-2 font-display text-sm tracking-wide text-bg",
									onClick: () => simRef.current?.toggleMode(),
									children: hud.mode === "hull" ? "F · Vanilla collision" : "F · Plant boots"
								}),
								/* @__PURE__ */ (0, import_jsx_runtime.jsxs)("button", {
									type: "button",
									className: "border border-line bg-panel px-3 py-2 font-display text-sm tracking-wide text-fg",
									onClick: () => {
										const s = simRef.current;
										if (!s) return;
										s.cam = s.cam === "chase" ? "deck" : "chase";
										setHud((h) => ({
											...h,
											cam: s.cam
										}));
									},
									children: [/* @__PURE__ */ (0, import_jsx_runtime.jsx)(Eye, { className: "mr-1 inline size-4" }), hud.cam === "chase" ? "C · On the deck" : "C · Pull back"]
								}),
								/* @__PURE__ */ (0, import_jsx_runtime.jsxs)("button", {
									type: "button",
									className: "border border-line bg-panel px-3 py-2 font-display text-sm tracking-wide text-fg",
									onClick: () => simRef.current?.reset(),
									children: [/* @__PURE__ */ (0, import_jsx_runtime.jsx)(RotateCcw, { className: "mr-1 inline size-4" }), "R"]
								}),
								/* @__PURE__ */ (0, import_jsx_runtime.jsxs)("a", {
									href: "/download",
									className: "border border-line bg-panel px-3 py-2 font-display text-sm tracking-wide text-teal",
									children: [/* @__PURE__ */ (0, import_jsx_runtime.jsx)(Download, { className: "mr-1 inline size-4" }), "Installer"]
								})
							]
						}), /* @__PURE__ */ (0, import_jsx_runtime.jsx)("p", {
							className: "max-w-sm text-right font-mono text-xs leading-relaxed text-muted",
							children: "WASD walk · Alt run · mouse look · Space jump · the pilot flies the ship"
						})]
					})
				]
			}),
			/* @__PURE__ */ (0, import_jsx_runtime.jsx)(Stick, { onChange: (x, y, active) => {
				stick.current = {
					x,
					y,
					active
				};
			} })
		]
	});
}
function Stick({ onChange }) {
	const pad = (0, import_react.useRef)(null);
	const origin = (0, import_react.useRef)(null);
	const [knob, setKnob] = (0, import_react.useState)({
		x: 0,
		y: 0
	});
	(0, import_react.useEffect)(() => {
		const el = pad.current;
		if (!el) return;
		const start = (e) => {
			const t = e.changedTouches[0];
			if (!t) return;
			origin.current = {
				x: t.clientX,
				y: t.clientY
			};
		};
		const move = (e) => {
			if (!origin.current) return;
			const t = [...e.touches].find(Boolean);
			if (!t) return;
			const dx = t.clientX - origin.current.x;
			const dy = t.clientY - origin.current.y;
			const cx = Math.max(-36, Math.min(36, dx));
			const cy = Math.max(-36, Math.min(36, dy));
			setKnob({
				x: cx,
				y: cy
			});
			onChange(cx / 36, -cy / 36, true);
		};
		const end = () => {
			origin.current = null;
			setKnob({
				x: 0,
				y: 0
			});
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
	return /* @__PURE__ */ (0, import_jsx_runtime.jsx)("div", {
		ref: pad,
		className: "absolute bottom-24 left-4 size-24 rounded-full border border-line bg-panel/70 sm:hidden",
		style: { touchAction: "none" },
		children: /* @__PURE__ */ (0, import_jsx_runtime.jsx)("div", {
			className: "absolute left-1/2 top-1/2 size-10 -translate-x-1/2 -translate-y-1/2 rounded-full bg-amber",
			style: { transform: `translate(calc(-50% + ${knob.x}px), calc(-50% + ${knob.y}px))` }
		})
	});
}
var SplitComponent = HullView;
//#endregion
export { SplitComponent as component };
