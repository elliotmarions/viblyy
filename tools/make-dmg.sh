#!/usr/bin/env bash
# The download for the Mac: a disk image with Viblyy.app and a link to Applications, the way
# Mac apps from the web are installed (drag the one onto the other). Run on a Mac after
# tools/pack-macos.sh, and after the app is notarized and stapled when it is, so the app on
# the image carries its ticket (.github/workflows/desktop-macos.yml).
#
#   tools/make-dmg.sh arm64
#   tools/make-dmg.sh x64
#
# Needs dmgbuild (pip install dmgbuild; the workflow puts it in a venv). Signed with
# MACOS_SIGN_IDENTITY when that is a Developer ID; an ad hoc signature on an image adds
# nothing, so without one the image is left unsigned. Notarizing the image is the workflow's
# step, as for the zip.
set -euo pipefail

arch="${1:?give arm64 or x64}"
root="$(cd "$(dirname "$0")/.." && pwd)"
out="${2:-$root/dist/macos}"
app="$out/$arch/Viblyy.app"
[ -d "$app" ] || { echo "no $app: run tools/pack-macos.sh $arch first" >&2; exit 1; }
version="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Contents/Info.plist")"

dmg="$out/Viblyy-$version-$arch.dmg"
rm -f "$dmg"
# The window it opens in (app left, arrow, Applications right) is dmgbuild's, from
# tools/dmg-settings.py: it writes the .DS_Store that Finder would otherwise need a screen to
# make. It copies the app keeping its signature and stapled ticket, which the check on the
# mounted image below confirms. hdiutil under it on the runners now and then answers
# "Resource busy" while the image it just made is still being let go of; a second try gets it.
dmgbuild="${DMGBUILD:-dmgbuild}"
command -v "$dmgbuild" >/dev/null || { echo "no dmgbuild: pip install dmgbuild, or set DMGBUILD" >&2; exit 1; }
for try in 1 2 3; do
  "$dmgbuild" -s "$root/tools/dmg-settings.py" -D app="$app" \
    -D icon="$app/Contents/Resources/AppIcon.icns" "Viblyy" "$dmg" && break
  [ "$try" = 3 ] && exit 1
  rm -f "$dmg"
  sleep 5
done

identity="${MACOS_SIGN_IDENTITY:--}"
if [ "$identity" != "-" ]; then
  codesign --force --timestamp --sign "$identity" "$dmg"
  codesign --verify --strict "$dmg"
fi

# What someone who opens it sees: the app, still signed as packed, and the link.
# Letting go of the image afterwards must not decide the result: under `set -e` a detach
# that fails in the EXIT trap becomes the script's exit code, after every check has passed
# and the image is made (run 36989574934, 2026-10-02: "Resource busy" twice, and the job
# failed on a good image). So it is tried a few times, and then left to the system.
mount="$(mktemp -d)"
hdiutil attach "$dmg" -readonly -nobrowse -mountpoint "$mount" >/dev/null
let_go() {
  local try
  for try in 1 2 3; do
    hdiutil detach "$mount" -quiet 2>/dev/null && return 0
    sleep 2
  done
  hdiutil detach "$mount" -force -quiet 2>/dev/null \
    || echo "the image is still mounted at $mount; it is made and checked all the same" >&2
  return 0
}
trap let_go EXIT
[ -f "$mount/.DS_Store" ] || { echo "the image has no .DS_Store, so Finder opens it without the layout" >&2; exit 1; }
[ "$(readlink "$mount/Applications")" = /Applications ] || { echo "the image has no Applications link" >&2; exit 1; }
codesign --verify --deep --strict "$mount/Viblyy.app"
[ "$(ls -A "$mount" | grep -v '^\.' | sort | tr '\n' ' ')" = "Applications Viblyy.app " ] \
  || { echo "the image holds more than the app and the link: $(ls -A "$mount")" >&2; exit 1; }

echo "Viblyy $version ($arch): $dmg ($(du -h "$dmg" | cut -f1))"
