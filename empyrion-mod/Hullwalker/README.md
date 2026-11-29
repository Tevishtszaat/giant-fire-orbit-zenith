# Hullwalker

Client plugin that keeps your boots on a vessel while it translates and rotates.
With the edge guard on (the default) the mag boots also keep you from walking,
jumping or falling off the hull until you press `F9`; with it off, the lock lets
go when you step, jump or fly off. This is the trick behind smooth
"walk on a moving CV" clips: every frame, after Empyrion has moved the ship and
applied your own step, the plugin moves your body by the ship's motion so your
feet stay at the same point in the ship's space.

With the experimental **ship gravity** option on (`ShipGravity = true`, off by
default) your gravity also follows the deck, so you can stand and walk on a
rolled or upside-down ship, flip onto a ceiling, and hook onto the underside of
a ship. See "Ship gravity (experimental)" below.

**Passenger only.** Hullwalker gives the person walking no control over the ship. Someone else flies it (a pilot in co-op, or the autopilot); you just walk the moving deck to reach constructors, cargo and the rest while it travels in a sector. **Sit down in a seat for warps.** A warp moves you far in one frame, so if you are standing it counts as a teleport and the lock lets go; seated, the plugin leaves you alone. The only key it reads is `F9`.

Version 1.5.7. See `CHANGES.md` for what changed.

There is no server DLL in this folder on purpose. The public mod API can only
teleport, and a teleport at the server tick rate judders.

## Install

Unzip this folder somewhere you can find it (not inside the game). Then:

| | |
| --- | --- |
| Windows | Double-click `Install.cmd` |
| Linux, Steam Deck | `./install-linux.sh` |

The installer finds Empyrion, downloads BepInEx 5.4.23.2 (the Windows build — Proton needs that, not the Linux injector), compiles the plugin against your game, and copies it to `BepInEx/plugins/`.

`prebuilt/Hullwalker.Client.dll` is the 1.5.7 build that was tested in game (it logs `Hullwalker 1.5.7-proto loaded`, the name it was tested under). If you already have BepInEx 5 and EAC off, you can copy it to `BepInEx/plugins/` by hand instead of running the installer.

It also turns the client EAC flag off, because EAC blocks the injector. On Windows that is `UseEAC_h2934528033` under `HKCU\Software\Eleon Game Studios\Empyrion - Galactic Survival`. On Linux it is the same value in the Proton prefix `compatdata/383120/pfx/user.reg`. Official servers that require EAC will refuse the connection until you turn it back on.

On Linux it writes this Steam launch option, unless Steam is currently open (quit Steam and run the installer again if so):

```
WINEDLLOVERRIDES="winhttp=n,b" %command%
```

The name is `winhttp`, with no `.dll`. Wine ignores `winhttp.dll=n,b`, Proton never loads the injector, and `BepInEx/LogOutput.log` is never created. Windows does not need a launch option. `winhttp.dll` loads on its own.

If the game is not in a normal Steam library, the installer asks you to paste the folder that contains `Empyrion.exe`. `EMPYRION_DIR` overrides the search.

Launch the game, stand on a CV, SV, HV, or base, and walk. `F9` toggles the lock and the choice is saved, so it stays off across launches until you press `F9` again. `F8` is Empyrion's FPS counter. A bar above the hotbar reads `HULLWALKER`. Config is `BepInEx/config/dev.hullwalker.cfg` after the first run. The key is `ToggleKey` in that file.

### Settings (`dev.hullwalker.cfg`)

| Key | Default | What it does |
| --- | --- | --- |
| `General.Enabled` | `true` | Master switch. `F9` flips and saves it. |
| `General.ShowLabel` | `true` | Status bar at the top of the screen. |
| `General.ToggleKey` | `F9` | Toggle key. |
| `General.StickDistance` | `2` | How far above standing height still counts as standing (normal jumps stay locked). |
| `General.EdgeGuard` | `true` | Mag boots. While the lock is on you cannot walk, jump, fall or jetpack off the vessel; you are held at the edge and the bar reads `Mag boots engaged — press F9 to disengage and leave the hull`. Doors, ramps, stairs, lifts, gaps and drops inside the vessel are not affected. Press `F9` to let go and leave. `false` = 1.5.0 behaviour (lets go when you leave). |
| `General.MissFrames` | `8` | Frames in a row with none of the vessel under you before the lock lets go (walked or jumped off the edge). |
| `Detach.LeaveHeight` | `4` | Metres above standing height, still over the deck, that count as leaving (jetpack, big jump). |
| `Detach.JumpGraceSeconds` | `1.5` | How long you may stay airborne over the deck before the lock lets go. |
| `Detach.TeleportDistance` | `8` | A one-frame jump of the view this far beyond the ship's own motion (warp, respawn, server snap) detaches you. |
| `Detach.RegroundFrames` | `4` | Frames standing steady on a deck before the lock engages again. |
| `Experimental.ShipGravity` | `false` | Ship gravity. While the boots are locked, your gravity points at the deck instead of world-down and your body turns with it, so you can stand on a rolled or upside-down ship, flip onto ceilings and hook onto ship undersides. The game's strength is kept (no gravity in space stays none). `false` = 1.5.1 behaviour. |
| `Body.SuitFallbackRadius` | `0.75` | Only when the camera is not inside your own character: how close, sideways, a character must be under the camera to count as you. `0` = always use the camera. |

## Ship gravity (experimental)

Off by default. Set `ShipGravity = true` under `[Experimental]` in `BepInEx/config/dev.hullwalker.cfg` (the file appears after the first run) and restart the game.

- **Rolled or upside-down ship.** While the boots are locked your gravity points at the deck you stand on, and your body turns with it. Jumping, the game's ground check and its body-righting all use the deck's down. When the lock lets go (`F9`, a teleport, stepping onto another ship) the game's own gravity comes straight back.
- **Flip onto a ceiling or a ship's underside.** Float or jetpack next to a face of the vessel (within `StickDistance`, in any direction) and press `F9`: you turn about your centre so your feet face it and lock onto it. Standing on a deck (a face under your feet within 0.5 m), `F9` always locks onto that deck, never onto a wall or block beside you. Jetpacking up until your head touches an underside for a quarter of a second does the same. Locked indoors, jetpacking up to the ceiling moves your boots onto it. Walking or jumping under a low ceiling never flips you.
- **Edge guard** works the same upside down: with `EdgeGuard = true` you cannot walk off the hull until you press `F9`.
- Only faces of a real vessel count. Your own head, body and hitboxes are never taken for a hull, in first or third person (`V`).
- **Third person.** Everything is measured from your player body, not the camera, so zooming the third-person camera out with the mouse wheel (or starting zoomed out) does not unlock you.
- **No hopping.** The deck correction only lifts your body when it really sank into the floor, and never pushes up and down on alternate frames. Standing still on a deck, a wall or an underside is steady (the log's `Vertical (2.0 s)` line shows the range in cm).
- Strength is the game's: on a planet it is the planet's, in space with no gravity generator there is none, and the plugin only changes the direction.
- No Harmony patch. The game's player (`RbCtrlCharacter`) and its gravity update are found by shape at runtime, because the names are obfuscated and change between game builds. If they cannot be found the log says `Ship gravity: ...` and the option stays inactive; the rest of Hullwalker still works.

## What it actually does

It does **not** parent you to the ship. Empyrion's player (`RbCtrlCharacter`) is a world-space Rigidbody, so a parented player walks out of the hull.

Each frame, on the main camera's pre-render hook (Empyrion does not call Update on the BepInEx object):

1. **Find your own body.** It looks for the game's local player (`RbCtrlCharacter`) among the camera's parents, then the nearest one within 8 m of the camera (the camera has its own rig, and in third person it sits 3–6 m away). Failing that, it walks up from the camera and takes the nearest parent that carries a `CharacterController` or `Animator`. Failing that, it takes the highest parent whose character meshes all sit within 3 m of the camera. The climb stops at any parent that sits far from the camera or holds a second character, a ship, world colliders or a huge mesh, so neither a friend standing next to you nor the playfield root is ever picked. If the camera is not inside a character at all, it only accepts a character almost straight under the camera (`SuitFallbackRadius`), and otherwise uses the camera itself.
2. **Lock.** While free, it looks straight down (along your body's up, then world down, from the middle of your feet and four points round them) for a non-terrain, non-character collider. It locks only after `RegroundFrames` frames standing at a steady height on the same vessel, so a jump past a hull or a ship you just left does not re-grab you.
3. **Carry.** Each frame it works out where the ship's last step (translation and rotation) takes your body's own pivot, so turns and rolls do not shift you. Above about 30 m/s it reads the part of your view's motion along the ship's path: if the game or network smoothing already moved you more than 70% of the step it adds nothing, under 30% it adds the full step, in between it adds the missing share. Below 30 m/s it keeps the last clear answer. It carries only while the last deck check still found the vessel under you, so stepping off the edge is never dragged along.
4. **Check the deck.** After the carry, it sphere-casts down along the deck's up from your body, then tries a centre ray and four rays round your feet, so truss, grating and thin wing or glass edges count. Standing on this vessel resets the counters and gently pushes you back up if you sank into the floor. Above the deck but higher than `StickDistance` counts as airborne. Nothing of this vessel below counts as a miss. If the vessel is both above and below you (lift shaft, hangar, jetpack under a roof) you are inside the hull and stay locked.
5. **Which vessel.** A hit counts for the vessel you are locked to if it belongs to the same structure. Empyrion builds a structure from 16-block chunks, and each chunk has one collider per mesh group: `blocksCollider` for normal blocks, `modelsCollider` for windows, glass and model blocks, `cutoutCollider` for truss and similar. Hullwalker takes the structure object that carries the game's own `MBS_E` marker (the same lookup the game uses from a collider to its entity), so every chunk and every block type of that ship counts, including glass, truss and wings.
6. **Edge guard** (`EdgeGuard = true`): when nothing of the vessel is under your feet and nothing of it is below you within 60 m either (a hole in the floor, a drop to a lower deck and a hangar all still count as over the ship), it puts you back at the last spot over the vessel and shows the mag-boots alert for 2.5 s. Over an open deck you may jump and jetpack up to `LeaveHeight`, no higher. Stepping straight onto another structure (a docked ship) lets go so that one can lock instead.
7. **Let go** when any of these happen: a teleport bigger than `TeleportDistance`, the vessel jumping away without you (warp while standing), the vessel is gone, the camera changes (respawn, reload), stepping onto another structure, or `F9`. With `EdgeGuard = false` also: `MissFrames` misses in a row (stepped or jumped off the edge), more than `LeaveHeight` above an open deck, or airborne over an open deck longer than `JumpGraceSeconds`. When it lets go because the deck went missing, the log line `Deck probe:` names the collider under your feet, its layer and the vessel it belongs to.
8. Sitting in a seat or cockpit (camera parented to the ship) is left alone. That is how to ride out a warp.
9. **Ship gravity** (`ShipGravity = true`): while locked, it holds the game's own gravity refresh counter on your player, writes the deck's down as your gravity direction every frame and in every physics step, and turns your body with the deck. All position corrections are swept with your capsule and capped, and a tunnel guard puts you back on your side of a deck or ceiling face if a roll pushed you through.
10. It never reads flight controls or touches the ship. The ship is moved only by whoever flies it.

It does not move the third-person suit mesh separately; the suit follows because the body it hangs from is moved.

No Eleon type is referenced at compile time; the `MBS_E` marker is matched by name at runtime. The plugin does not call Win32. Proton runs this same DLL inside the Windows player. The Linux installer must compile against `UnityEngine.UI.dll`, `UnityEngine.UIModule.dll`, and `UnityEngine.TextRenderingModule.dll` or the HUD types do not resolve. The Windows installer already references every `UnityEngine*.dll`.

Doorstop only lets Mono search the game directory and `BepInEx`. On v1.20 the exe lives in `Client\`, and `Content\Mods` is one level up, so a resolve that happens inside the main-menu scan loads `EmpyrionScripting.Interface` and `CsCompiler` with an empty `Location`. Empyrion's own Roslyn script domain (`Eleon.ModBridge.ScriptBridge.CreateDomain`) then throws, and `ActivatorService.Update` nullrefs every frame. Hullwalker 1.2.0 `LoadFrom`s those DLLs before the scan, and if Roslyn is still handed an assembly with no file it substitutes a file reference instead of aborting the domain.

## Limits

- Your own screen is what this fixes. Other players still see the server's idea of where you are.
- A dedicated server will rubber-band you. Singleplayer and creative are where this matches the clips.
- Sit down for warps. A playfield warp or a ship teleport bigger than `TeleportDistance` in one frame detaches you instead of throwing you across the sector.
- Destroying the ship unparents nothing, because you were never parented. The deck probe misses and you detach.
- Terrain is ignored (`TerrainCollider`). A landed CV still counts.
- With `EdgeGuard = false`, walking over a hole wider than about `MissFrames` frames of walking with nothing of the ship below can let go. You lock again after `RegroundFrames` steady frames on the deck.
- With the edge guard on you cannot leave on foot: press `F9` first (to walk down a ramp onto the ground, step onto a station, or jetpack away). Teleports, respawns and standing through a warp still let go on their own.
- The edge guard holds you where your feet last were over the vessel. Walking into the edge at speed feels like an invisible rail; the alert repeats while you push against it.
- Hullwalker corrects you after the game has moved you. If the game does not carry you at all, the game's own collision runs one ship step behind (3.3 m at 200 m/s), so at high speed stepping onto a raised floor right at its edge can drop you to the floor below.
- If you are not locked yet and the game does not carry you, you slide back along the deck for the few lock frames (about 5 m at 100 m/s). Board slowly or sit down, then stand up.
- If the game carries you only partly, walking along the flight path is partly absorbed. Walking across it is unaffected.
- The camera must be parented inside your character for the carry to work; Empyrion's player camera is.
- Ship gravity is an experiment. It has been tested in singleplayer standing upside down on an inverted ship; how it feels for a joining co-op player is untested. A game update that changes the player code can turn it inactive (the log says so) until Hullwalker is updated.
- Ship gravity changes only your own player. Other players, NPCs and loose items still fall world-down.
- Empyrion has no native Linux client. The installer refuses `libdoorstop.so` and uses the Windows player under Proton.

## Co-op notes

- Hullwalker has no networking code. It only changes the screen of the player who has it installed. A friend without it plays vanilla and can still join.
- Anyone running it needs EAC off (the installer does that). Servers that require EAC, such as most hosted dedicated servers, will refuse the connection until EAC is back on.
- The usual setup: one player pilots, the others walk the deck with Hullwalker. The walkers have no control over the ship. Everyone sits down before a warp.
- **Host:** the co-op server runs inside your own game, so there is almost no correction. It should feel close to singleplayer.
- **Joining player:** the ship arrives in network steps and the game smooths it. The carry check compares your view's motion with the ship's each frame and stands by when the game already carried you, but expect some jitter or the odd snap. A big server snap counts as a teleport and detaches you; you lock again once you are standing steady.
- Your body is found from your own camera, never from the nearest character, so standing right next to a friend no longer measures from their feet.
- Report problems with both players' `BepInEx/LogOutput.log`. Lines start with `[Info   :Hullwalker]` and include `Boots locked to`, `Detached:`, `Deck probe:`, `Edge guard:`, `Local body:` and `Game is (not) carrying the view`. With ship gravity on, also `Ship gravity`, `Own colliders:`, `Grab:`, `Grab refused`, `grab lost:`, `Local player:`, `Motion reference:` and the 2-second `Vertical (2.0 s):` line.
