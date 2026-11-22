#!/bin/sh
# Print the Empyrion *client* directory (the folder that contains Empyrion.exe).
# Honors EMPYRION_DIR. Otherwise walks the usual Steam, Flatpak, and snap libraries.
# There is no native Linux client. This is the Proton/Wine game folder on disk.
set -eu

# v1.20 puts Empyrion.exe in Client\. Older builds put it in the install root.
# Prints the folder that contains the exe, or returns 1.
client_dir() {
  if [ -f "$1/Empyrion.exe" ] && [ -d "$1/Empyrion_Data/Managed" ]; then
    printf '%s\n' "$1"
    return 0
  fi
  if [ -f "$1/Client/Empyrion.exe" ] && [ -d "$1/Client/Empyrion_Data/Managed" ]; then
    printf '%s\n' "$1/Client"
    return 0
  fi
  return 1
}

resolve() {
  CDPATH= cd -- "$1" && pwd
}

if [ -n "${EMPYRION_DIR:-}" ]; then
  if found=$(client_dir "$EMPYRION_DIR"); then
    resolve "$found"
    exit 0
  fi
  echo "EMPYRION_DIR is set but Empyrion.exe is not in: $EMPYRION_DIR" >&2
  exit 1
fi

tmp=$(mktemp)
trap 'rm -f "$tmp"' EXIT

add_root() {
  [ -n "${1:-}" ] || return 0
  [ -d "$1" ] || return 0
  printf '%s\n' "$1" >> "$tmp"
  vdf="$1/steamapps/libraryfolders.vdf"
  [ -f "$vdf" ] || return 0
  sed -n 's/.*"path"[[:space:]]*"\([^"]*\)".*/\1/p' "$vdf" >> "$tmp"
  # Pre-libraryfolders layout: "0" "/path/to/library"
  sed -n 's/^[[:space:]]*"[0-9][0-9]*"[[:space:]]*"\(\/[^"]*\)".*/\1/p' "$vdf" >> "$tmp"
}

add_root "${XDG_DATA_HOME:-$HOME/.local/share}/Steam"
add_root "$HOME/.steam/steam"
add_root "$HOME/.steam/root"
add_root "$HOME/.local/share/Steam"
add_root "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam"
add_root "$HOME/.var/app/com.valvesoftware.Steam/data/Steam"
add_root "$HOME/snap/steam/common/.local/share/Steam"
add_root "$HOME/snap/steam/common/.steam/steam"

found=""
while IFS= read -r root || [ -n "$root" ]; do
  [ -n "$root" ] || continue
  root=$(printf '%s' "$root" | sed 's|\\/|/|g')
  if found=$(client_dir "$root"); then
    found=$(resolve "$found")
    break
  fi
  client="$root/steamapps/common/Empyrion - Galactic Survival"
  if found=$(client_dir "$client"); then
    found=$(resolve "$found")
    break
  fi
done < "$tmp"

if [ -z "$found" ]; then
  echo "Could not find Empyrion.exe in a Steam library." >&2
  echo "Install the game (Steam app 383120), or set EMPYRION_DIR to the folder that contains Empyrion.exe." >&2
  exit 1
fi

printf '%s\n' "$found"
