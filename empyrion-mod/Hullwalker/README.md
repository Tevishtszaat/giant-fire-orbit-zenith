# Hullwalker

Client plugin that keeps your boots on a vessel while it translates and rotates.
This is the trick behind smooth "walk on a moving CV" clips: every frame, after
Empyrion has moved the ship and applied your own step, the plugin rewrites your
pose so your feet stay at the same point in the ship's space.

There is no server DLL in this folder on purpose. The public mod API can only
teleport, and a teleport at the server tick rate judders.

## Install

Unzip this folder somewhere you can find it (not inside the game). Then:

| | |
| --- | --- |
| Windows | Double-click `Install.cmd` |
| Linux, Steam Deck | `./install-linux.sh` |

The installer finds Empyrion, downloads BepInEx 5.4.23.2 (the Windows build — Proton needs that, not the Linux injector), compiles the plugin against your game, and copies it to `BepInEx/plugins/`.

It also turns the client EAC flag off, because EAC blocks the injector. On Windows that is `UseEAC_h2934528033` under `HKCU\Software\Eleon Game Studios\Empyrion - Galactic Survival`. On Linux it is the same value in the Proton prefix `compatdata/383120/pfx/user.reg`. Official servers that require EAC will refuse the connection until you turn it back on.

On Linux it writes this Steam launch option, unless Steam is currently open (quit Steam and run the installer again if so):

```
WINEDLLOVERRIDES="winhttp=n,b" %command%
```

The name is `winhttp`, with no `.dll`. Wine ignores `winhttp.dll=n,b`, Proton never loads the injector, and `BepInEx/LogOutput.log` is never created. Windows does not need a launch option. `winhttp.dll` loads on its own.

If the game is not in a normal Steam library, the installer asks you to paste the folder that contains `Empyrion.exe`. `EMPYRION_DIR` overrides the search.

Launch the game, stand on a CV, SV, HV, or base, and walk. `F9` toggles the lock. `F8` is Empyrion's FPS counter. A bar above the hotbar reads `HULLWALKER`. Config is `BepInEx/config/dev.hullwalker.cfg` after the first run. The key is `ToggleKey` in that file.

## What it actually does

It does **not** parent you to the ship. Empyrion's player is a Unity `CharacterController`, and `Move()` is world-space, so a parented controller walks out of the hull.

Each frame, on the camera's pre-render hook (Empyrion does not call Update on the BepInEx object):

1. Raycast down from the camera for a non-terrain collider. The deck block is the anchor, not the playfield root.
2. Remember the camera position in that collider's local space.
3. Next frame, move the camera by the ship's translation and rotation, and move the visible suit by the same amount when it is on screen.
4. F9 turns the lock off and stops writing those poses. The suit stays where it is.

No Eleon type names are referenced. The plugin does not call Win32. Proton runs this same DLL inside the Windows player. The Linux installer must compile against `UnityEngine.UI.dll`, `UnityEngine.UIModule.dll`, and `UnityEngine.TextRenderingModule.dll` or the HUD types do not resolve. The Windows installer already references every `UnityEngine*.dll`.

Doorstop only lets Mono search the game directory and `BepInEx`. On v1.20 the exe lives in `Client\`, and `Content\Mods` is one level up, so a resolve that happens inside the main-menu scan loads `EmpyrionScripting.Interface` and `CsCompiler` with an empty `Location`. Empyrion's own Roslyn script domain (`Eleon.ModBridge.ScriptBridge.CreateDomain`) then throws, and `ActivatorService.Update` nullrefs every frame. Hullwalker 1.2.0 `LoadFrom`s those DLLs before the scan, and if Roslyn is still handed an assembly with no file it substitutes a file reference instead of aborting the domain.

## Limits

- Your own screen is what this fixes. Other players still see the server's idea of where you are.
- A dedicated server will rubber-band you. Singleplayer and creative are where this matches the clips.
- A playfield warp or a ship teleport bigger than 8 m in one frame detaches you instead of throwing you across the sector.
- Destroying the ship unparents nothing, because you were never parented. The ray misses and you detach.
- Terrain is ignored (`TerrainCollider`). A landed CV still counts.
- Empyrion has no native Linux client. The installer refuses `libdoorstop.so` and uses the Windows player under Proton.
