#!/bin/sh
# Build Hullwalker.Client.dll on Linux or macOS.
# The game on Linux is the Windows build under Proton, so the output is still net472.
# Do not switch this project to net6+ or to a native .so. Proton would not load it.
set -eu
cd "$(dirname "$0")"

EMPYRION_DIR=$(./find-empyrion.sh)
echo "Game: $EMPYRION_DIR"

if [ -z "${BEPINEX_DIR:-}" ]; then
  BEPINEX_DIR="$EMPYRION_DIR/BepInEx/core"
fi

managed="$EMPYRION_DIR/Empyrion_Data/Managed"
for f in netstandard.dll UnityEngine.dll UnityEngine.CoreModule.dll UnityEngine.PhysicsModule.dll UnityEngine.IMGUIModule.dll UnityEngine.InputLegacyModule.dll UnityEngine.UI.dll UnityEngine.UIModule.dll UnityEngine.TextRenderingModule.dll UnityEngine.TerrainPhysicsModule.dll; do
  if [ ! -f "$managed/$f" ]; then
    echo "Missing $managed/$f" >&2
    echo "That folder is Empyrion_Data/Managed inside the game, not the dedicated server." >&2
    exit 1
  fi
done

if [ -f "$EMPYRION_DIR/libdoorstop.so" ] && [ ! -f "$EMPYRION_DIR/winhttp.dll" ]; then
  echo "libdoorstop.so is the native Linux BepInEx injector. Empyrion.exe is a Windows binary." >&2
  echo "Delete libdoorstop.so and unzip BepInEx 5.4.x Windows x64 (winhttp.dll) next to Empyrion.exe." >&2
  exit 1
fi

if [ ! -f "$BEPINEX_DIR/BepInEx.dll" ] || [ ! -f "$BEPINEX_DIR/0Harmony.dll" ]; then
  echo "Missing BepInEx.dll or 0Harmony.dll in $BEPINEX_DIR" >&2
  echo "Unzip BepInEx 5.4.x Unity Mono Windows x64 into the game folder, launch once, then rebuild." >&2
  echo "https://github.com/BepInEx/BepInEx/releases" >&2
  exit 1
fi

if ! command -v dotnet >/dev/null 2>&1; then
  echo "dotnet is not on PATH. Install the .NET SDK, then run this again." >&2
  echo "The SDK only compiles. The DLL still targets .NET Framework 4.7.2 for the Windows player." >&2
  exit 1
fi

export EMPYRION_DIR BEPINEX_DIR
dotnet build -c Release --nologo
echo "Built $PWD/bin/Hullwalker.Client.dll"
echo "Install with: ../install-linux.sh"
