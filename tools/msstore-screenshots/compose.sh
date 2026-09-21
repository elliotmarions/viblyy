#!/usr/bin/env bash
# compose.sh <out.png> <capture.png> <theme> <title> <sub> [width] [top] [center|side]
# Renders one 1920x1080 Store image: a headline over a real capture of the app (see snap.ps1).
# Captures are read from $SHOTS and images written to store/msstore-screenshots/.
S="$(cd "$(dirname "$0")" && pwd)"
OUT="$(cd "$S/../../store" && pwd)/msstore-screenshots"
mkdir -p "$OUT"
SHOTS="${SHOTS:?set SHOTS to the folder with the captures}"
enc() { node -e 'process.stdout.write(encodeURIComponent(process.argv[1]))' "$1"; }
url="file:///$(cygpath -m "$S")/compose.html?img=$(enc "file:///$(cygpath -m "$SHOTS")/$2")&theme=$3&title=$(enc "$4")&sub=$(enc "$5")&w=${6:-1180}&top=${7:-250}&layout=${8:-center}"
"/c/Program Files (x86)/Microsoft/Edge/Application/msedge.exe" --headless=new --disable-gpu --hide-scrollbars \
  --user-data-dir="$(cygpath -w "${TEMP:-/tmp}")\\viblyy-edge-$RANDOM$RANDOM" --window-size=1920,1080 \
  --screenshot="$(cygpath -w "$OUT")\\$1" "$url" >/dev/null 2>&1
