#!/bin/sh
# One-shot Hullwalker install for Linux and Steam Deck.
# Finds the Proton game, downloads the Windows BepInEx build, compiles the
# plugin against that install, copies it in, sets the winhttp launch option,
# and turns the client's UseEAC flag off in the Proton prefix.
set -eu
HERE=$(CDPATH= cd -- "$(dirname "$0")" && pwd)
CLIENT="$HERE/client"
PATCH="$HERE/installer/patchcfg.py"
URL=$(tr -d '[:space:]' < "$HERE/installer/bepinex.url")
APPID=383120

say() { printf '%s\n' "$*"; }
die() { printf '%s\n' "$*" >&2; exit 1; }

game_running() {
  command -v pgrep >/dev/null 2>&1 || return 1
  pgrep -f '[E]mpyrion.exe' >/dev/null 2>&1 && return 0
  pgrep -x Empyrion >/dev/null 2>&1 && return 0
  return 1
}

steam_running() {
  command -v pgrep >/dev/null 2>&1 || return 1
  pgrep -x steam >/dev/null 2>&1 && return 0
  pgrep -f 'com.valvesoftware.Steam' >/dev/null 2>&1 && return 0
  return 1
}

if [ -n "${EMPYRION_DIR:-}" ]; then
  GAME=$("$CLIENT/find-empyrion.sh")
else
  if ! GAME=$("$CLIENT/find-empyrion.sh" 2>/tmp/hullwalker-find.err); then
    cat /tmp/hullwalker-find.err >&2
    if [ ! -t 0 ]; then
      exit 1
    fi
    printf 'Paste the folder that contains Empyrion.exe: '
    IFS= read -r EMPYRION_DIR
    GAME=$("$CLIENT/find-empyrion.sh")
  fi
fi
export EMPYRION_DIR="$GAME"
say "Game        $GAME"

if game_running; then
  die "Empyrion is running. Quit it, then run this installer again."
fi

need_bep=0
if [ ! -f "$GAME/winhttp.dll" ] || [ ! -f "$GAME/BepInEx/core/BepInEx.dll" ]; then
  need_bep=1
fi
if [ -f "$GAME/libdoorstop.so" ] || [ -f "$GAME/libdoorstop_x64.so" ]; then
  say "Removing the native Linux BepInEx injector. Proton needs the Windows winhttp.dll."
  rm -f "$GAME/libdoorstop.so" "$GAME/libdoorstop_x64.so" "$GAME/run_bepinex.sh"
  need_bep=1
fi

if [ "$need_bep" -eq 1 ]; then
  command -v curl >/dev/null 2>&1 || die "curl is required to download BepInEx."
  tmp=$(mktemp -d)
  trap 'rm -rf "$tmp"' EXIT
  say "Downloading BepInEx 5.4.23.2 (Windows x64)…"
  curl -fL --retry 3 --retry-delay 2 -o "$tmp/bepinex.zip" "$URL"
  if command -v unzip >/dev/null 2>&1; then
    unzip -o -q "$tmp/bepinex.zip" -d "$GAME"
  elif command -v python3 >/dev/null 2>&1; then
    python3 -m zipfile -e "$tmp/bepinex.zip" "$GAME"
  else
    die "Need unzip or python3 to extract BepInEx."
  fi
  rm -rf "$tmp"
  trap - EXIT
  [ -f "$GAME/winhttp.dll" ] || die "BepInEx zip did not contain winhttp.dll."
  say "BepInEx     installed"
else
  say "BepInEx     already installed"
fi

version_gt() {
  awk -v a="$1" -v b="$2" 'BEGIN {
    n = split(a, A, "."); m = split(b, B, ".");
    c = n; if (m > c) c = m;
    for (i = 1; i <= c; i++) {
      x = A[i] + 0; y = B[i] + 0;
      if (x > y) exit 0;
      if (x < y) exit 1;
    }
    exit 1
  }'
}

update_self() {
  local_ver=0
  [ -f "$HERE/VERSION" ] && local_ver=$(tr -d '[:space:]' < "$HERE/VERSION")
  base=""
  [ -f "$HERE/installer/update.url" ] && base=$(tr -d '[:space:]' < "$HERE/installer/update.url")
  base=${base%/}
  case "$base" in
    http://*|https://*) ;;
    *) say "Update      keeping $local_ver (this copy has no update address)"; return ;;
  esac
  command -v curl >/dev/null 2>&1 || { say "Update      curl missing, keeping $local_ver"; return; }
  meta=$(curl -fsSL --max-time 20 "$base/hullwalker/version.json" 2>/dev/null || true)
  remote=$(printf '%s' "$meta" | sed -n 's/.*"version"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' | head -n 1)
  if [ -z "$remote" ]; then
    say "Update      site unreachable, keeping $local_ver"
    return
  fi
  if ! version_gt "$remote" "$local_ver"; then
    say "Update      already $local_ver"
    return
  fi
  say "Update      $local_ver -> $remote"
  tmp=$(mktemp)
  if curl -fsSL --max-time 60 -o "$tmp" "$base/hullwalker/HullwalkerPlugin.cs"; then
    mv "$tmp" "$CLIENT/HullwalkerPlugin.cs"
    printf '%s\n' "$remote" > "$HERE/VERSION"
    say "Update      plugin imported"
  else
    rm -f "$tmp"
    say "Update      download failed, keeping $local_ver"
  fi
}

update_self

if ! command -v dotnet >/dev/null 2>&1 || [ -z "$(dotnet --list-sdks 2>/dev/null || true)" ]; then
  command -v curl >/dev/null 2>&1 || die "curl is required to download the .NET SDK."
  say "Downloading the .NET SDK into ~/.hullwalker (used only to compile)…"
  dotnet_root=${HULLWALKER_DOTNET:-$HOME/.hullwalker/dotnet}
  mkdir -p "$dotnet_root"
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$dotnet_root/dotnet-install.sh"
  bash "$dotnet_root/dotnet-install.sh" --channel 8.0 --install-dir "$dotnet_root"
  export DOTNET_ROOT="$dotnet_root"
  export PATH="$dotnet_root:$PATH"
fi

if ! "$CLIENT/build.sh" >/tmp/hullwalker-build.log 2>&1; then
  cat /tmp/hullwalker-build.log >&2
  die "The plugin did not compile."
fi
tail -n 1 /tmp/hullwalker-build.log
dll="$CLIENT/bin/Hullwalker.Client.dll"
[ -f "$dll" ] || die "Build did not produce $dll"
mkdir -p "$GAME/BepInEx/plugins"
cp -f "$dll" "$GAME/BepInEx/plugins/Hullwalker.Client.dll"
say "Plugin      $GAME/BepInEx/plugins/Hullwalker.Client.dll"

cfg="$GAME/BepInEx/config/BepInEx.cfg"
if [ -f "$cfg" ] && grep -q 'HideManagerGameObject *= *false' "$cfg"; then
  sed -i 's/HideManagerGameObject *= *false/HideManagerGameObject = true/' "$cfg"
  say "BepInEx     manager hidden so Empyrion cannot delete it"
fi

launch_note='Launch option  add this in Steam → Properties → General → Launch Options: WINEDLLOVERRIDES="winhttp=n,b" %command%'
if ! command -v python3 >/dev/null 2>&1; then
  launch_note='Launch option  python3 is missing, so Steam was not edited. Add WINEDLLOVERRIDES="winhttp=n,b" %command%'
elif steam_running; then
  launch_note="Launch option  Steam is open, so its config was left alone. Quit Steam and run ./install-linux.sh again."
else
  : > /tmp/hullwalker-cfgs.txt
  for root in \
    "$HOME/.steam/steam" \
    "$HOME/.steam/root" \
    "$HOME/.local/share/Steam" \
    "${XDG_DATA_HOME:-$HOME/.local/share}/Steam" \
    "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam" \
    "$HOME/.var/app/com.valvesoftware.Steam/data/Steam" \
    "$HOME/snap/steam/common/.local/share/Steam"
  do
    [ -d "$root/userdata" ] || continue
    find "$root/userdata" -path '*/config/localconfig.vdf' -type f >> /tmp/hullwalker-cfgs.txt 2>/dev/null || true
  done
  if [ -s /tmp/hullwalker-cfgs.txt ]; then
    : > /tmp/hullwalker-launch.txt
    while IFS= read -r cfg; do
      [ -n "$cfg" ] || continue
      status=$(python3 "$PATCH" launch-options "$cfg" 2>/tmp/hullwalker-patch.err || true)
      printf '%s\n' "$status" >> /tmp/hullwalker-launch.txt
    done < /tmp/hullwalker-cfgs.txt
    if grep -q '^updated$' /tmp/hullwalker-launch.txt || grep -q '^unchanged$' /tmp/hullwalker-launch.txt; then
      launch_note='Launch option  WINEDLLOVERRIDES="winhttp=n,b" %command%'
    elif grep -q '^missing-app$' /tmp/hullwalker-launch.txt; then
      launch_note="Launch option  Steam has no Empyrion entry yet. Start the game once, quit, then run ./install-linux.sh again."
    fi
  else
    launch_note="Launch option  no Steam userdata found. Add WINEDLLOVERRIDES=\"winhttp=n,b\" %command% in Properties → General."
  fi
fi
say "$launch_note"

eac_note="EAC           no Proton prefix yet. Launch Empyrion once, quit, and run ./install-linux.sh again. Or set Options → Misc → Start with EAC → No."
steamapps=$(CDPATH= cd -- "$GAME/../.." && pwd)
userreg="$steamapps/compatdata/$APPID/pfx/user.reg"
if [ -f "$userreg" ] && command -v python3 >/dev/null 2>&1; then
  if status=$(python3 "$PATCH" eac-reg "$userreg" 2>/tmp/hullwalker-eac.err); then
    eac_note="EAC           off in the Proton prefix ($status). Official servers that require EAC will refuse you until you turn it back on."
  else
    eac_note="EAC           left unchanged. Set Options → Misc → Start with EAC → No. $(cat /tmp/hullwalker-eac.err 2>/dev/null || true)"
  fi
fi
say "$eac_note"
say
say "Done. Launch Empyrion from Steam, stand on a ship, F9 toggles the lock. F8 is the game FPS counter."
say "Log         $GAME/BepInEx/LogOutput.log"
say "No log means Proton did not load winhttp.dll. Quit Steam fully, run this installer again,"
say "and set the launch option to exactly: WINEDLLOVERRIDES=\"winhttp=n,b\" %command%"
say "Do not use winhttp.dll in that option. Wine ignores it."
say "This is a client plugin. A dedicated server does not get a copy."
if [ -t 0 ]; then
  printf 'Press Enter to close... '
  read -r _ || true
fi
