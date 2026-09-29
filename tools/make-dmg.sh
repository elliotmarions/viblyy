#!/usr/bin/env bash
# The download for the Mac: a disk image with Viblyy.app and a link to Applications, the way
# Mac apps from the web are installed (drag the one onto the other). Run on a Mac after
# tools/pack-macos.sh, and after the app is notarized and stapled when it is, so the app on
# the image carries its ticket (.github/workflows/desktop-macos.yml).
#
#   tools/make-dmg.sh arm64
#   tools/make-dmg.sh x64
#
# Signed with MACOS_SIGN_IDENTITY when that is a Developer ID; an ad hoc signature on an image
# adds nothing, so without one the image is left unsigned. Notarizing the image is the
# workflow's step, as for the zip.
set -euo pipefail

arch="${1:?give arm64 or x64}"
root="$(cd "$(dirname "$0")/.." && pwd)"
out="${2:-$root/dist/macos}"
app="$out/$arch/Viblyy.app"
[ -d "$app" ] || { echo "no $app: run tools/pack-macos.sh $arch first" >&2; exit 1; }
version="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Contents/Info.plist")"

stage="$(mktemp -d)/Viblyy"
mkdir -p "$stage"
# ditto keeps the signature, the stapled ticket and the extended attributes; cp -R can lose
# the last two.
ditto "$app" "$stage/Viblyy.app"
ln -s /Applications "$stage/Applications"

dmg="$out/Viblyy-$version-$arch.dmg"
rm -f "$dmg"
# hdiutil on the runners now and then answers "Resource busy" while the image it just made
# is still being let go of; a second try gets it.
for try in 1 2 3; do
  hdiutil create -volname "Viblyy" -srcfolder "$stage" -fs HFS+ -format UDZO -ov "$dmg" && break
  [ "$try" = 3 ] && exit 1
  sleep 5
done
rm -rf "$(dirname "$stage")"

identity="${MACOS_SIGN_IDENTITY:--}"
if [ "$identity" != "-" ]; then
  codesign --force --timestamp --sign "$identity" "$dmg"
  codesign --verify --strict "$dmg"
fi

# What someone who opens it sees: the app, still signed as packed, and the link.
mount="$(mktemp -d)"
hdiutil attach "$dmg" -readonly -nobrowse -mountpoint "$mount" >/dev/null
trap 'hdiutil detach "$mount" -quiet || hdiutil detach "$mount" -force -quiet' EXIT
[ "$(readlink "$mount/Applications")" = /Applications ] || { echo "the image has no Applications link" >&2; exit 1; }
codesign --verify --deep --strict "$mount/Viblyy.app"
[ "$(ls -A "$mount" | grep -v '^\.' | sort | tr '\n' ' ')" = "Applications Viblyy.app " ] \
  || { echo "the image holds more than the app and the link: $(ls -A "$mount")" >&2; exit 1; }

echo "Viblyy $version ($arch): $dmg ($(du -h "$dmg" | cut -f1))"
