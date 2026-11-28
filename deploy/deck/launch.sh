#!/bin/bash
# Stardew Mod Master - Steam Deck test launcher.
# Steam > Stardew Valley > Properties > Launch Options:
#     ~/stardew-modmaster/launch.sh %command%
#
# Every time the game starts this:
#   1. updates itself from the repo (a new version runs right away);
#   2. checks the GitHub release "test-latest" and installs every mod of the pack
#      (deploy/mods.json) that has a newer build, each into its own Mods folder,
#      keeping each mod's config.json;
#   3. starts the game through SMAPI.
# If anything fails (no wifi, GitHub down, bad token) the game still starts
# with the last installed build. Log: ~/stardew-modmaster/update.log
#
# Optional settings in ~/stardew-modmaster/config (besides REPO and TOKEN):
#   TAG=test-latest     release to follow
#   AUTO_UPDATE=0       stop updating (keep the installed build)

APP_DIR="$HOME/stardew-modmaster"
LOG="$APP_DIR/update.log"
CONF="$APP_DIR/config"

mkdir -p "$APP_DIR"
# Keep the log short.
[ -f "$LOG" ] && [ "$(wc -l < "$LOG")" -gt 500 ] && tail -n 200 "$LOG" > "$LOG.tmp" && mv "$LOG.tmp" "$LOG"
log() { echo "$(date '+%F %T') $*" >> "$LOG"; }

steam_libraries() {
  # Every Steam library on this Deck (internal, SD card, USB), from Steam's own list.
  local f p
  for f in "$HOME/.local/share/Steam/steamapps/libraryfolders.vdf" "$HOME/.steam/steam/steamapps/libraryfolders.vdf"; do
    [ -f "$f" ] || continue
    sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' "$f" | sed 's/\\\\/\\/g'
  done
  echo "$HOME/.local/share/Steam"
  echo "$HOME/.steam/steam"
  for p in /run/media/*/steamapps /run/media/*/*/steamapps /run/media/*/*/*/steamapps; do
    [ -d "$p" ] && dirname "$p"
  done
}

find_game() {
  local lib d first=""
  while IFS= read -r lib; do
    d="$lib/steamapps/common/Stardew Valley"
    [ -f "$d/Stardew Valley.dll" ] || [ -e "$d/StardewValley" ] || continue
    [ -e "$d/StardewModdingAPI" ] && { echo "$d"; return; }
    [ -n "$first" ] || first="$d"
  done < <(steam_libraries)
  [ -n "$first" ] && echo "$first"
}

# Steam's launch environment (LD_PRELOAD overlay, runtime libraries) can break
# curl and python, so the updater runs with a clean library environment.
clean() { env -u LD_PRELOAD -u LD_LIBRARY_PATH "$@"; }

update_mod() {
  local GAME="$1"
  [ -n "$GAME" ] || { log "game folder not found"; return; }
  [ -f "$CONF" ] || { log "no config; run install.sh first"; return; }
  REPO=""; TOKEN=""; TAG="test-latest"; AUTO_UPDATE=1
  # shellcheck disable=SC1090
  source "$CONF"
  [ "$AUTO_UPDATE" = "0" ] && { log "auto-update is off (AUTO_UPDATE=0 in config)"; return; }
  [ -n "$REPO" ] || { log "REPO missing in config"; return; }

  local MODS="$GAME/Mods"; mkdir -p "$MODS"
  AUTH=(); [ -n "$TOKEN" ] && AUTH=(-H "Authorization: Bearer $TOKEN")

  local JSON CODE
  JSON=$(clean curl -s -m 10 -w '\n%{http_code}' "${AUTH[@]}" -H "Accept: application/vnd.github+json" \
    "https://api.github.com/repos/$REPO/releases/tags/$TAG")
  CODE="${JSON##*$'\n'}"; JSON="${JSON%$'\n'*}"
  case "$CODE" in
    200) ;;
    401) log "GitHub says the token is wrong or expired (401). Make a new one: see docs/steam-deck-setup.md"; return ;;
    404) log "release '$TAG' not found (404). Nothing published yet, or the token can't see the repo"; return ;;
    000) log "could not reach GitHub (offline?); keeping current build"; return ;;
    *)   log "GitHub answered $CODE; keeping current build"; return ;;
  esac

  # Every mod of the pack is its own zip on the release (deploy/mods.json): Mod Master is
  # "StardewModMaster-test.zip", the others "<name>-test.mod" (also a zip).
  # Each one is installed on its own, so one bad download never blocks the others.
  local LIST
  LIST=$(printf '%s' "$JSON" | clean python3 -c '
import json,sys
r=json.load(sys.stdin)
for a in sorted(r.get("assets",[]), key=lambda x: x["id"]):
    n=a["name"]
    for ext in ("-test.zip", "-test.mod"):
        if n.endswith(ext):
            print(n[:-len(ext)], a["url"], a["id"], a.get("label") or n)') || { log "could not read release info"; return; }
  [ -n "$LIST" ] || { log "release has no mod zips yet"; return; }
  local NAME ASSET_URL BUILD_ID VERSION
  while read -r NAME ASSET_URL BUILD_ID VERSION; do
    [ -n "$NAME" ] && install_one "$MODS" "$NAME" "$ASSET_URL" "$BUILD_ID" "$VERSION"
  done <<< "$LIST"
}

# install_one <Mods dir> <name> <asset url> <asset id> <version>
install_one() {
  local MODS="$1" NAME="$2" ASSET_URL="$3" BUILD_ID="$4" VERSION="$5"
  local STATE_FILE="$APP_DIR/installed-$NAME"
  local FOLDER=""; [ -f "$STATE_FILE" ] && FOLDER=$(sed -n 3p "$STATE_FILE")
  [ -n "$FOLDER" ] || FOLDER="$NAME"
  if [ -f "$STATE_FILE" ] && [ "$(head -n1 "$STATE_FILE")" = "$BUILD_ID" ] && [ -f "$MODS/$FOLDER/manifest.json" ]; then
    log "$NAME up to date ($VERSION)"; return
  fi

  local TMP; TMP=$(mktemp -d)
  if ! clean curl -sfL -m 120 "${AUTH[@]}" -H "Accept: application/octet-stream" "$ASSET_URL" -o "$TMP/mod.zip"; then
    log "$NAME: download failed; keeping current build"; rm -rf "$TMP"; return
  fi
  clean python3 -c 'import zipfile,sys; zipfile.ZipFile(sys.argv[1]).extractall(sys.argv[2])' "$TMP/mod.zip" "$TMP/x" \
    || { log "$NAME: unzip failed; keeping current build"; rm -rf "$TMP"; return; }
  local MANIFEST SRC
  MANIFEST=$(find "$TMP/x" -name manifest.json | awk '{ print length, $0 }' | sort -n | head -n1 | cut -d' ' -f2-)
  [ -n "$MANIFEST" ] || { log "$NAME: no manifest.json in zip; keeping current build"; rm -rf "$TMP"; return; }
  SRC=$(dirname "$MANIFEST")
  # The mod's folder name comes from the zip (ModBuildConfig puts the mod in a folder of its name).
  [ "$SRC" != "$TMP/x" ] && FOLDER=$(basename "$SRC")

  # Keep the player's config.json across updates.
  [ -f "$MODS/$FOLDER/config.json" ] && cp "$MODS/$FOLDER/config.json" "$TMP/config.json"
  rm -rf "$MODS/$FOLDER.new" && cp -r "$SRC" "$MODS/$FOLDER.new" \
    && rm -rf "$MODS/$FOLDER" && mv "$MODS/$FOLDER.new" "$MODS/$FOLDER" \
    || { log "$NAME: could not write to $MODS"; rm -rf "$TMP"; return; }
  [ -f "$TMP/config.json" ] && cp "$TMP/config.json" "$MODS/$FOLDER/config.json"
  printf '%s\n%s\n%s\n' "$BUILD_ID" "$VERSION" "$FOLDER" > "$STATE_FILE"
  rm -rf "$TMP"
  log "installed $NAME $VERSION into $MODS/$FOLDER"
}

# Fetch the newest launch.sh from the repo; only replace this file if it parses.
update_self() {
  [ -n "$REPO" ] && [ "$AUTO_UPDATE" != "0" ] || return
  local NEW="$APP_DIR/launch.sh.new"
  clean curl -sf -m 10 "${AUTH[@]}" -H "Accept: application/vnd.github.raw" \
    "https://api.github.com/repos/$REPO/contents/deploy/deck/launch.sh" -o "$NEW" || { rm -f "$NEW"; return; }
  if bash -n "$NEW" 2>/dev/null && ! cmp -s "$NEW" "$APP_DIR/launch.sh"; then
    chmod +x "$NEW" && mv "$NEW" "$APP_DIR/launch.sh" && log "launcher updated" && UPDATED_SELF=1
  else
    rm -f "$NEW"
  fi
}

load_config() {
  REPO=""; TOKEN=""; TAG="test-latest"; AUTO_UPDATE=1
  # shellcheck disable=SC1090
  [ -f "$CONF" ] && source "$CONF"
  AUTH=(); [ -n "$TOKEN" ] && AUTH=(-H "Authorization: Bearer $TOKEN")
}

# Update the launcher first; if it changed, run the new one right away (once).
load_config
UPDATED_SELF=0
if [ -z "$SMM_LAUNCHER_RELAUNCHED" ]; then
  update_self
  [ "$UPDATED_SELF" = 1 ] && SMM_LAUNCHER_RELAUNCHED=1 exec "$APP_DIR/launch.sh" "$@"
fi

# The game folder Steam is starting (the last part of %command%) is the one that counts,
# e.g. on the SD card; only search the Steam libraries if it isn't in the command.
GAME=""
for a in "$@"; do
  case "$a" in */StardewValley) [ -f "$(dirname "$a")/Stardew Valley.dll" ] && GAME=$(dirname "$a") ;; esac
done
[ -n "$GAME" ] || GAME=$(find_game)
log "game folder: ${GAME:-not found}"
update_mod "$GAME"

# Start the game through SMAPI.
# SMAPI 4 on Linux replaces the game's own "StardewValley" launcher with its own (and keeps
# the original as "StardewValley-original"), so Steam's command already starts SMAPI the
# way SMAPI expects, with Steam's online services working. Then run it unchanged.
# Only an older SMAPI layout needs StardewModdingAPI swapped in. Either way start from the
# game folder, like the game's own launcher does.
CMD=("$@")
[ -n "$GAME" ] && [ -f "$GAME/StardewModdingAPI" ] && [ ! -x "$GAME/StardewModdingAPI" ] && chmod +x "$GAME/StardewModdingAPI" 2>/dev/null
# Check the file itself: Steam's "Verify integrity" puts the game's own StardewValley back
# (and leaves StardewValley-original behind), which would start the game without mods.
if [ -n "$GAME" ] && [ -f "$GAME/StardewValley" ] && grep -q "StardewModdingAPI" "$GAME/StardewValley" 2>/dev/null; then
  log "starting through SMAPI's game launcher"
elif [ -n "$GAME" ] && [ -x "$GAME/StardewModdingAPI" ]; then
  for i in "${!CMD[@]}"; do
    case "${CMD[$i]}" in
      */StardewValley|StardewValley) CMD[$i]="$GAME/StardewModdingAPI"; break ;;
    esac
  done
  log "starting StardewModdingAPI directly (SMAPI's game launcher isn't in place, e.g. after Verify integrity)"
else
  log "SMAPI not found in the game folder; the game will start without mods"
fi
[ ${#CMD[@]} -gt 0 ] || { log "no game command; add %command% to the launch options"; exit 1; }
if [ -n "$GAME" ]; then
  cd "$GAME"
  # The game's native libraries (Galaxy, Steam: online services and co-op) sit in the game folder.
  # Make sure they're found even when the game is on the SD card or Steam's runtime changed the path.
  export LD_LIBRARY_PATH="$GAME${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
fi
log "command: ${CMD[*]}"
# Co-op needs the game's Galaxy libraries. They're marked as needing an executable stack, which
# newer glibc (SteamOS 3.7+) refuses to load into a running game ("cannot enable executable stack
# as shared object requires"), so Co-op hangs on "Connecting to online services". They don't really
# need one: clear the mark (like "execstack -c"). Done every launch, since Verify integrity undoes it.
fix_execstack() {
  clean python3 - "$@" <<'ELFPY' 2>&1
import struct, sys
for path in sys.argv[1:]:
    try:
        with open(path, "r+b") as f:
            h = f.read(64)
            if len(h) < 64 or h[:4] != b"\x7fELF" or h[4] != 2 or h[5] != 1:
                continue  # only 64-bit little-endian ELF
            phoff, = struct.unpack_from("<Q", h, 0x20)
            phentsize, phnum = struct.unpack_from("<HH", h, 0x36)
            for i in range(phnum):
                off = phoff + i * phentsize
                f.seek(off)
                ptype, pflags = struct.unpack("<II", f.read(8))
                if ptype == 0x6474E551 and pflags & 1:  # PT_GNU_STACK with PF_X
                    f.seek(off + 4)
                    f.write(struct.pack("<I", pflags & ~1))
                    print("cleared the executable-stack mark on " + path.rsplit("/", 1)[-1])
    except OSError as e:
        print("couldn't fix %s: %s" % (path, e))
ELFPY
}
if [ -n "$GAME" ]; then
  while IFS= read -r line; do [ -n "$line" ] && log "$line"; done < <(fix_execstack "$GAME"/libGalaxy*.so)
fi
# Note whether the Galaxy libraries are there and their dependencies load.
if [ -n "$GAME" ]; then
  for f in libGalaxy64.so libGalaxyCSharpGlue.so; do
    if [ -f "$GAME/$f" ]; then
      log "$f: present, $(clean env LD_LIBRARY_PATH="$GAME" ldd "$GAME/$f" 2>&1 | grep -c 'not found') missing dependencies"
    else
      log "$f: MISSING from the game folder"
    fi
  done
fi
exec "${CMD[@]}"
