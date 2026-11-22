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
WINEDLLOVERRIDES="winhttp.dll=n,b" %command%
```

Windows does not need a launch option. `winhttp.dll` loads on its own.

If the game is not in a normal Steam library, the installer asks you to paste the folder that contains `Empyrion.exe`. `EMPYRION_DIR` overrides the search.

Launch the game, stand on a CV, SV, HV, or base, and walk. `F8` toggles the lock. A corner label reads `HULLWALKER`. Config is `BepInEx/config/dev.hullwalker.cfg` after the first run.

## What it actually does

It does **not** parent you to the ship. Empyrion's player is a Unity `CharacterController`, and `Move()` is world-space, so a parented controller walks out of the hull.

Each `LateUpdate` (script order 32000, after the game's own Update):

1. Raycast down the current hull normal for a non-terrain collider whose root is not you.
2. Remember your position in that root's local space.
3. Next frame, move you to `ship.TransformPoint(local)` plus the step the game already applied, and rotate you by the ship's rotation delta.
4. The CharacterController is toggled off around that write so its internal pose doesn't snap you back.

No Eleon type names are referenced. The plugin does not call Win32, so the same DLL runs under Proton.

Doorstop, which BepInEx uses to inject, only lets Mono search the game directory and `BepInEx`. Empyrion's main-menu mod scan then reflects `EmpyrionScripting` and `EPDMod` before those mods have registered their own folders, and the console fills with `EmpyrionScripting.Interface` / `CsCompiler` missing even though the DLLs are sitting next to the main assembly. Hullwalker subscribes to `AssemblyResolve` first and loads those siblings from `Content/Mods` and `Saves/Games/*/Mods`. Unity, System, and BepInEx names are left alone. The BepInEx log should say `Resolved EmpyrionScripting.Interface.dll` instead of the red wall.

## Limits

- Your own screen is what this fixes. Other players still see the server's idea of where you are.
- A dedicated server will rubber-band you. Singleplayer and creative are where this matches the clips.
- A playfield warp or a ship teleport bigger than 8 m in one frame detaches you instead of throwing you across the sector.
- Destroying the ship unparents nothing, because you were never parented. The ray misses and you detach.
- Terrain is ignored (`TerrainCollider`). A landed CV still counts.
- Empyrion has no native Linux client. The installer refuses `libdoorstop.so` and uses the Windows player under Proton.
