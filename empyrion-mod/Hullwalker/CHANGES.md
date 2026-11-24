# Hullwalker changes

## 1.5.7 (2026-11-24)

First release with ship gravity: stand and walk on a rolled or upside-down ship, on ceilings and on ship undersides. It is an opt-in experiment (`[Experimental] ShipGravity`, off by default). With it off, Hullwalker behaves like 1.5.1 plus the edge-guard, body and third-person fixes below. Tested in game: standing upside down on an inverted ship, walking on a sideways hull face in third person, zooming the camera out.

The prebuilt DLL and the source are the exact build that was tested; it logs `Hullwalker 1.5.7-proto loaded` (renaming the string would have changed the tested DLL).

### Added
- **Ship gravity (experimental, opt-in).** `ShipGravity = true` in `dev.hullwalker.cfg`. While the boots are locked, your gravity points at the deck you stand on and your body turns with it. The game's strength is kept (none in space stays none). No Harmony patch is needed: Hullwalker holds the game's own gravity refresh counter and writes ship gravity every frame and in every physics step.
- **Flip onto ceilings and ship undersides** (needs `ShipGravity`). `F9` while floating or jetpacking next to a face of a vessel (within `StickDistance`, any direction) locks onto it, turns you about your centre so your feet face it, and flips gravity to it. Your head touching an underside for 0.25 s while free does the same. Locked indoors, jetpacking up to the ceiling moves your boots onto it. Walking under a low ceiling never flips you. Standing on a deck, `F9` always locks onto that deck.
- `prebuilt/Hullwalker.Client.dll`: the tested build, for a manual install.
- Log lines: `Own colliders:`, `Own collider skipped:`, `Grab: standing on ...`, `Grab refused (...)`, `Boots locked to ... turned N deg about your centre`, `grab lost:`, `Ship gravity: physics-step writer added`, and every 2 s `Vertical (2.0 s): ...; gravity: <source>`.

### Fixed
- **Edge guard (mag boots)** holds at rounded, sloped and wedge blocks: "still over the vessel" needs a face you can stand on, and a slope steeper than 45 deg that takes you down pushes you back. With `EdgeGuard` on, "stepped off" can no longer happen; only `F9`, a teleport, a warp, a respawn, the vessel disappearing or another vessel under you lets go.
- **Third-person zoom.** Zooming the camera out with the mouse wheel no longer unlocks you: your player body is kept however far the camera is, and another player near the camera is never taken for you.
- **No jumping screen or sliding.** The boot height on the game's body is at most 0.05 m, so the deck hold no longer lifts you again and again after locking while tilted against a face; corrections never push up and down on alternating frames.
- Your own colliders (head, body capsule, hitboxes under your player) are never taken for a hull, deck or grab target, in first and third person (`V`).
- Every position correction is swept and capped, and a tunnel guard keeps you on your side of a deck or ceiling while the ship rolls.
- The body (`RbCtrlCharacter`) is found from the camera rig and used as the motion reference, so no false `teleport` detaches; vessel names come from the game's `XRefE` link (no more `Physics` / `GameObject`).

### Tested
- Headless harness: 210 scenarios, all pass (walker, pilot, Empyrion hierarchy, glass/truss/wing, edge guard, ship gravity, ceiling and underside grabs, own-collider exclusion, 1st and 3rd person, camera zoom, jitter on flat, sideways and 50 deg faces).
- In game: upside down on an inverted ship, a sideways hull face in third person, mouse-wheel zoom, with `ShipGravity = true`.
- Compiles as C# 5 (what the Windows installer's .NET Framework `csc.exe` accepts).

The steps below were development builds tested in game on the way to 1.5.7.

## 1.5.7-proto (2026-11-24, development step, released as 1.5.7)

Follow-up to the 1.5.6 in-game test: the screen jumping and sliding a little while standing on a sideways hull face in third person.

### Fixed
- **Screen jumping / hopping on a hull face.** The lock measured the deck while the game's player body was still tilted against the face (before ship gravity turned it): its round capsule bottom put the feet pivot 0.17 m up (`deck 0.17 m below body`). Once the body settled flat on the face (0.00 m, as on every deck), the deck hold lifted it back to 0.17 m every time: the log showed `Hullwalker lifted you 20x` and 20-30 up/down reversals every 2 s, range 30-300 cm, while barely moving. On the game's body the boot height is now at most 0.05 m, so the hold only lifts a body that really sank 0.15 m or more into the floor.
- **Sliding a little.** Comes from the same loop: every lift put the zero-friction body off the face for a moment (the 2 s log showed 1.1-1.5 m "walked" per 2 s while standing; 0.0 m before the lifts started).
- **F9 switching the lock on next to a wall or rounded block flipped you onto it** (`turned 133 deg` / `126 deg`, then `teleport 9.6 m` / `14.4 m` as the game pushed the capsule out of the hull). Standing (a face under your feet within 0.5 m), that face now wins; floating, F9 still grabs the nearest face. Logged as `Grab: standing on X (gap ...); kept it instead of Y`.
- **Own colliders in third person.** With the game's 3rd-person camera in its own rig (`TpvCamera`), 1.5.6 counted only the body's colliders as yours (4 instead of 15). Now it is your whole player object again (`Players/Player_<id>`).

### Tested
- Headless harness: 210/210. All 203 tests from 1.5.6 pass, plus 7 new `v157_*` tests. The 1.5.6 core fails 6 of the 7.

## 1.5.6-proto (2026-11-24, development step, included in 1.5.7)

Follow-up to the 1.5.5 in-game test: zooming out with the mouse wheel in third person let go of the hull.

### Fixed
- **Mouse-wheel zoom in third person let go of the hull.** The player body (`RbCtrlCharacter`) was only kept while it was within 8 m of the camera, and the scene search only looked 8 m round the camera. Zoomed out further, the plugin lost the body, switched its motion reference and probes to the camera (`Motion reference: ... -> Main Camera (camera, no body found)`), and measured the deck from up to 20 m away: `stepped off` (edge guard off), walking off the edge (edge guard on), `far from the vessel` upside down, or the carry measured on the camera. Once found, the body is now kept however far the camera moves (up to 60 m; a new camera, a disabled controller or a respawn far away searches again). If the search runs with the camera already zoomed out, it takes the previous body first, then the nearest controller within 30 m. The body fallback (no `RbCtrlCharacter`) also works up to 30 m.
- Co-op side effect of the same cause: zoomed out next to another player, 1.5.5 could take their body as yours.

### Tested
- Headless harness: 203/203. All 195 tests from 1.5.5 pass, plus 8 new `v156_*` zoom tests. The 1.5.5 core fails all 8.

## 1.5.5-proto (2026-11-24, development step, included in 1.5.7)

Follow-up to the 1.5.4-proto in-game tests (hopping while active, spinning under a ship, would not attach in first person, spinning in third person).

### Fixed
- **Grabbed your own head.** The log showed `Head [SphereCollider, layer 10], gap -0.62 m, turned 180 deg; vessel MBS_E via XRefE`. The head collider carries an `XRefE` that resolves to the ship, and the local-collider check only knew the body and the camera. 1.5.5 builds a set of your own colliders (everything under `Players/Player_<id>`, by instance) plus their layers (here 10 and 15) and excludes them from every probe, sweep, grab, tunnel guard and edge guard. A hit inside your own body capsule is ignored, a negative gap is refused, and a grab onto one of your colliders is refused and logged.
- **Spinning under the ship.** Turning exactly 180 deg (feet to an underside) computed no rotation at all, so you were put with your feet at the face but still upright, and the turn and the game's torque then rolled you about your feet. The 180 deg turn now works, the flip pivots about your centre, it is swept and capped (centre may move at most 2.5 m, any correction at most 1.5 m), and if no face of the vessel is under your feet 20 frames after a flip the lock lets go.
- **Hopping while active.** With no body found yet, the deck hold measured from the camera and lifted your whole player object by up to 0.35 m each time the camera dipped; the game dropped it again. Lifts now only use the game's body (feet), never right after a hold-down (and holds never right after a lift), and the boot height is clamped to 0..0.3 m. The steep push-back only fires on a slope that takes you down.
- **Second gravity refresh path.** The game's world update (`World.UnregisterAddin`, once per game tick in Update) refreshes every entity's gravity outside the counter 1.5.4 holds. Ship gravity is now rewritten every frame and in every physics step (a small physics-step component on your body); the first such refresh is logged once.
- **3rd person.** Probes start from the game's body (within 8 m of the camera), never the camera.

### Added
- Log lines: `Own colliders: ...`, `Own collider skipped: ...`, `Grab refused (...)`, `grab lost: ...`, `Ship gravity: physics-step writer added ...`, and every 2 s `Vertical (2.0 s): range X cm, N up/down reversals ...; gravity: <source>`.

### Tested
- Headless harness: 195/195. All 178 tests from 1.5.4 pass, plus 17 new `v155_*` tests. The 1.5.4 core fails 14 of the 17 (it grabs its own head with the same log line as the in-game log).

## 1.5.4-proto (2026-11-24, development step, included in 1.5.7)

Follow-up to the 1.5.3-proto in-game test (went through the ceiling while rolling, could not hook onto a ceiling or the bottom of a ship, edge guard failed at rounded blocks).

### Fixed
- **Harmony "IL Compile Error" on `FunctionDesignerConnectionToken.RemoveSymbol`.** The game's obfuscator gives several fields of one class the same name with different types (for example `RbCtrlCharacter.versionInstance` is a float, a bool, a Vector3 and an int; `FunctionDesignerConnectionToken.keywordsID` is a float, a FastList and a Dictionary). MonoMod.Utils 22.1.29.1 (BepInEx 5.4.23) matches fields by declaring type and name only and takes the first one, so the rebuilt method gets the wrong field and Mono rejects it. 1.5.4 no longer needs a Harmony patch: it holds the game's own gravity refresh counter (the int `versionInstance` that `RbCtrlCharacter.FixedUpdate` counts down before calling the update), does the refresh itself every 30 frames to read the game's strength, and writes ship gravity. Harmony is only tried if the counter can't be found, then per-frame writes.
- **Went through the ceiling while rolling.** Every position correction (hold down, edge pushback, deck hold, grab) is now swept with the capsule and stops 0.35 m short of a face. A tunnel guard checks every frame whether the body crossed a deck or ceiling face of the ship and puts you back on your side.
- **Could not hook onto an underside or the bottom of a ship.** With `ShipGravity` on, F9 while floating or jetpacking next to an MBS_E vessel face (within `StickDistance`, any direction) locks onto it, turns you so your feet face it and flips gravity to it. Your head touching an underside for 0.25 s while detached does the same. Locked and jetpacking up to a ceiling indoors moves your boots onto the ceiling. Walking under a low ceiling does not flip you (you must be off your floor for 0.1 s and touching the ceiling for 0.25 s).
- **Edge guard failed at rounded, sloped and wedge blocks.** "Still over the vessel" now needs a face you can stand on (normal within ~45 deg of up) within reach, not any part of the ship 60 m below. The safe spot is only stored on standable ground, and a centre ray steeper than 45 deg for 6 frames pushes you back.

### Tested
- Headless harness: 178/178. The 162 tests from 1.5.3 pass unchanged (one check now accepts "game refresh held" as well as "patched"), plus 16 new `v154_*` tests. The 1.5.3 core fails 12 of the 16.
- `realcheck` against the real Assembly-CSharp.dll finds the counter in `RbCtrlCharacter.FixedUpdate` (and correctly skips the call in `Start`).

## 1.5.3-proto (2026-11-24, development step, included in 1.5.7)

Follow-up to the 1.5.2-proto in-game test (ship gravity did not work upside down, and it was possible to walk off the edge).

### Fixed
- **Ship gravity never bound** (`Ship gravity: no RbCtrlCharacter above the camera`). The game's camera is in its own rig, not under the player body, so looking only at the camera's parents found nothing. The plugin now finds the local `RbCtrlCharacter` itself: first among the camera's parents, then by a scene search for the nearest enabled controller within 8 m of the camera. The result is cached and rechecked every 30 frames. While locked, the bind is retried every 60 frames until it works. The bind log line now includes the player's path and how it was found.
- **False "Detached: teleport 8 m" and the body source flipping.** 1.5.2 carried and teleport-checked whatever `Ride(camera)` gave, which was the camera rig ("GameObject"). The game re-places that rig on the player every frame. Now the player body (the `RbCtrlCharacter`) is the motion reference for carrying, the teleport check and the safe spot. Any change of the body source or motion reference is logged, and it resets the view history and re-measures the boot height.
- **Walking off the edge with the edge guard on.** With `EdgeGuard` on, "stepped off" can no longer happen. The guard either finds the vessel under you, pushes you back to the last safe spot, or stays locked and logs why it could not push you (`Edge guard: could not hold you ...`, at most every 5 s). Only F9, a teleport, a warp, a respawn, the vessel disappearing, a real other vessel (`MBS_E`) under you, or being more than 60 m from the vessel lets go. The safe spot is set as soon as the boots lock. A layer-16 `ColliderMesh` (outer hull mesh) now counts as deck when it belongs to this vessel.
- **Vessel names "Physics" / "GameObject".** Collider to vessel resolution now follows the game's `XRefE` link (on the collider or its parent) to the `MBS_E` structure before walking up the hierarchy. The lock line now says how the vessel was found (`MBS_E via XRefE`, `MBS_E ancestor`, `Rigidbody 'x' (no MBS_E found)`, or `generic fallback`) and which collider and layer you stand on.

### Tested
- Headless harness: 162/162. That is the 148 tests from 1.5.2 (results unchanged) plus 14 new in-game reproductions (`ig_*`). The 1.5.2 core fails 11 of the 14 the way the game log did: `teleport 8.3 m`, `stepped off`, `Boots locked to Physics`, and ship gravity never bound.

## 1.5.2-proto (2026-11-24, development step, included in 1.5.7)

### Added
- **Ship gravity (experiment)**, `[Experimental] ShipGravity = false`. While the boots are locked, the game's gravity on you points at the deck instead of world-down and your body turns with the deck, so you can stand on a rolled or upside-down ship. Strength stays the game's (no gravity in space stays none). The local player (`RbCtrlCharacter`, a Rigidbody) and its gravity update are found by shape at runtime, never by obfuscated name. Off = 1.5.1 behaviour.

## 1.5.1 (2026-11-24)

### Fixed
- **Glass, window, truss and wing blocks were not deck.** Standing on them showed `HULLWALKER free (stepped off)`. Cause: Empyrion builds each structure from 16-block chunks with one collider object per mesh group (`blocksCollider` for normal blocks, `modelsCollider` for windows, glass and model blocks, `cutoutCollider` for truss). The structure root carries the Rigidbody, and when that root is a scene root the 1.5.0 lookup skipped it, so the "vessel" became the one `blocksCollider` you first stood on (your log: `Boots locked to blocksCollider`). Glass, truss or wing in another mesh group or chunk then did not count as the same ship. 1.5.1 resolves every collider to the structure that carries the game's `MBS_E` marker (the game's own collider -> entity lookup), falling back to the Rigidbody owner (scene root included) and then to the chunk's parent. Layers and triggers were not the cause: the probes already use every layer, and those blocks have solid colliders.
- **Truss, grating and thin edges.** The deck probe now also casts a centre ray and four rays round your feet, and keeps looking until one of them finds a floor you stand on, so a single ray through a gap no longer counts as "airborne over the lower deck". Locking uses the same five rays.

### Added
- **Edge guard (mag boots)**, `General.EdgeGuard = true`. While the lock is on you cannot walk, jump, fall or jetpack off the vessel. When nothing of the ship is under or below you, you are put back at the last spot over it and the bar reads `Mag boots engaged — press F9 to disengage and leave the hull` (2.5 s, log line at most every 5 s). Inside the ship nothing changes: gaps, stairs, ramps, lifts, hangars and drops to a lower deck are all "over the ship". Over an open deck you can jump and jetpack up to `LeaveHeight` (4 m), no higher. `F9` lets go as before. Teleports, respawns, a warp while standing and the vessel disappearing still let go. Stepping straight onto another structure (a docked ship) lets go so that one locks.
- Log line `Deck probe: <collider> [type, layer] ... vessel <name>, locked to <name>` when the lock lets go because the deck went missing.

### Tested
- Headless harness: 127/127, including the 44 1.5.0 scenarios, all 44 again on an Empyrion-style hierarchy, glass, truss and wing floors with and without the guard, and the edge-guard set (see `SIM_RESULTS.md` in the staging folder). The 1.5.0 core fails the glass, truss and wing floors and 9 of the Empyrion-hierarchy runs.

## 1.5.0 (2026-11-24)

Fixes the "it drags you after you step off" bug and makes the lock safe next to other players. Hullwalker is passenger only: the walker never controls the ship; a pilot flies it, and you sit down for warps.

### Fixed
- **Never let go of the ship.** 1.4.6 never checked for a deck again once locked, so after you stepped or jumped off a moving ship it kept carrying you until F9 or a camera change. 1.5.0 probes the deck under you every frame after the carry and lets go when:
  - none of the vessel is under you for `MissFrames` frames in a row (walked or jumped off the edge; default 8),
  - you are more than `LeaveHeight` above standing height over the deck (default 4 m),
  - you stay airborne over the deck longer than `JumpGraceSeconds` (default 1.5 s),
  - your view jumps more than `TeleportDistance` beyond the ship's own motion in one frame (warp, respawn, server snap; default 8 m),
  - the vessel object is gone, or the camera changes, or F9.
- **Re-grabbing a ship you just left.** 1.4.6 locked onto any hull its rays found within 24 m in several directions, including trigger volumes, so it could snap straight back onto the ship you jumped off. 1.5.0 locks only after `RegroundFrames` frames (default 4) standing at a steady height on a deck straight below you, ignoring triggers.
- **Locking to a friend's body.** 1.4.6 used the nearest character mesh within 8 m of the camera as "your body". In co-op (or next to an NPC) that could be someone else, so it measured the deck from their feet and lifted you or locked you to the wrong spot. 1.5.0 finds your body by walking up from your own camera and stops at any parent that also holds another character, a ship or a huge mesh. Only if the camera is not inside a character does it fall back to a character almost straight under the camera (`SuitFallbackRadius`, 0.75 m sideways; 0 disables it).
- **Character colliders as decks.** Any `CharacterController` (you, other players, NPCs) is ignored by every deck probe.
- **Double move.** 1.4.6 skipped the carry whenever the view's leftover motion was under 0.8 m, which also skipped it on slow ships and could double-move you when network smoothing had already carried you. 1.5.0 looks at how far your view already moved along the ship's path and adds only what is missing (see the stress-test fixes below).
- **F9 off did not stick.** 1.4.6 forced `Enabled` back to true at every launch. 1.5.0 respects `Enabled = false` and saves the cfg when you press F9.
- **Floor push-up only when standing.** The "push back out of the floor" step now runs only on frames where you are standing on the vessel, and it re-measures standing height if the reference point changes between your body and the camera.

### Found by a headless pilot/walker stress test, fixed before release
- **Own-body search picked the playfield root.** With no other character near, the climb went past your character to the container above it, so every collider counted as "you" and the lock never engaged. It now stops at the first parent with a `CharacterController` or `Animator`, and at any parent that sits far from the camera or holds a second character, a ship, world colliders or a huge mesh.
- **Upside-down deck.** A body pivot at the feet sits a hair under the deck; the lock then flipped the deck normal and every probe after that missed, so it let go within 8 frames under pitch. The normal is no longer flipped (the probe only accepts faces pointing back at you).
- **Up to MissFrames of drag.** It kept carrying you for the 8 frames it took to decide you had stepped off: 13 m at 100 m/s, 27 m at 200 m/s. It now carries only while the last deck check still found the vessel under you. Measured drag is now at most the one frame you crossed the edge on.
- **Warp while standing.** If the ship jumped away it carried you 1 m a frame toward a ship 5 km away until the miss count ran out. It now detaches at once ("vessel jumped").
- **Turns and rolls slid you.** The carry used the ship's motion at the camera, not at your body; a 90°/s roll slid you 10 m and hard pitch/yaw 0.9 m. It now uses your body's own pivot.
- **Lift shafts and hangars.** Rising more than 4 m in a lift or jetpacking under a roof counted as leaving the ship. Being inside the hull (vessel above and below) now keeps the lock.
- **Carry decision.** The two-frame vote cancelled walking on slow ships, lost a frame at every carry flip, and fell apart with a half carry or a step up a stair. It now reads only the motion along the ship's path, decides per frame above 30 m/s, and adds the missing share when the game carries you partly.

### Changed
- New config entries: `Detach.LeaveHeight`, `Detach.JumpGraceSeconds`, `Detach.TeleportDistance`, `Detach.RegroundFrames`, `Body.SuitFallbackRadius`. `MissFrames` is now actually used.
- The body search runs every 30 frames (the fallback scan every 15) instead of a full `FindObjectsOfType<SkinnedMeshRenderer>` every frame.
- New log lines: `Local body: ...`, `Detached: stepped off | left the deck | airborne | teleport | vessel jumped | vessel gone`, `Game is (not) carrying the view`, and the status bar shows `HULLWALKER free (<reason>)` after a detach.
- README now matches the code (it no longer claims to move the visible suit separately) and has a Co-op notes section and a settings table.
- The source still compiles with the .NET Framework `csc.exe` (C# 5) that `Install.ps1` uses.

### Website demo (publish link)
- Passenger only: the demo CV now flies itself on an automatic path with gentle, changing turns and speed (about 11–33 m/s). Q/E yaw and Shift boost are removed; no key reaches the ship.
- Hint text is now "WASD walk · Alt run · mouse look · Space jump · the pilot flies the ship". The header says the demo's F toggles the lock and the game uses F9 (F9 also works in the demo), and to sit down for warps. The speed readout says "autopilot".
- The Installer button and its in-browser download (`/download`, which stamps `update.url` into `hullwalker.zip`) are unchanged.

### Unchanged
- The Doorstop / Content\Mods resolver, the EmpyrionScripting DLL preload and the Roslyn guard from 1.2.0–1.4.6.
- Installer scripts, the F9 key, the HUD bar.
