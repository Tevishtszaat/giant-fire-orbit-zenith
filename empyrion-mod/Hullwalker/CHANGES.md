# Hullwalker changes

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
