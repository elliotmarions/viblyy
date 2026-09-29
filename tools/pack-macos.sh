#!/usr/bin/env bash
# Viblyy Desktop for macOS as an .app, zipped — run on a Mac (the macOS runner in
# .github/workflows/desktop-macos.yml): sips, iconutil, codesign and ditto are the Mac's own.
#
#   tools/pack-macos.sh arm64          # Apple silicon
#   tools/pack-macos.sh x64            # Intel
#
# Self-contained, so nobody has to install .NET. Signed with the hardened runtime, which
# notarization requires, so that what runs in CI today is what Apple will be sent. The
# identity is MACOS_SIGN_IDENTITY, ad hoc ("-") until there is a Developer ID: an arm64
# binary that is not signed at all does not start, and a downloaded ad hoc copy is opened
# with right-click → Open the first time (docs/macos.md).
set -euo pipefail

arch="${1:?give arm64 or x64}"
root="$(cd "$(dirname "$0")/.." && pwd)"
out="${2:-$root/dist/macos}"
project="$root/desktop/Viblyy.Mac"
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$project/Viblyy.Mac.csproj")"
build="${GITHUB_RUN_NUMBER:-0}"

publish="$out/publish-$arch"
app="$out/$arch/Viblyy.app"
rm -rf "$publish" "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"

dotnet publish "$project/Viblyy.Mac.csproj" -c Release -r "osx-$arch" --self-contained true \
  -p:UseAppHost=true -o "$publish"
cp -R "$publish/." "$app/Contents/MacOS/"

# The icon, from the 1024 px one tools/build-icons.mjs draws, at every size an .icns holds.
iconset="$(mktemp -d)/AppIcon.iconset"
mkdir -p "$iconset"
for size in 16 32 128 256 512; do
  sips -z "$size" "$size" "$project/Assets/AppIcon-1024.png" --out "$iconset/icon_${size}x${size}.png" >/dev/null
  double=$((size * 2))
  sips -z "$double" "$double" "$project/Assets/AppIcon-1024.png" --out "$iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$iconset" -o "$app/Contents/Resources/AppIcon.icns"

# The oldest macOS the app runs on is the runtime's, so it is read from the runtime rather
# than written down and left to go stale: Finder then says "needs a newer macOS" instead of
# the app crashing at start on a Mac that is too old.
minos="$(otool -l "$app/Contents/MacOS/libcoreclr.dylib" \
  | awk '/LC_BUILD_VERSION/ { b = 1 } b && $1 == "minos" { print $2; exit } /LC_VERSION_MIN_MACOSX/ { v = 1 } v && $1 == "version" { print $2; exit }')"
[ -n "$minos" ] || { echo "could not read the runtime's minimum macOS" >&2; exit 1; }

sed -e "s/\$(Version)/$version/" -e "s/\$(Build)/$build/" -e "s/\$(MinimumSystemVersion)/$minos/" \
  "$project/Info.plist" > "$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist" >/dev/null

# Inside out, never --deep: every Mach-O file the runtime brought gets the hardened runtime
# and no entitlements, and the bundle last, which signs the main executable.
identity="${MACOS_SIGN_IDENTITY:--}"
sign=(codesign --force --options runtime --sign "$identity")
[ "$identity" = "-" ] || sign+=(--timestamp)
find "$app/Contents/MacOS" -type f ! -name viblyy | while read -r f; do
  if file -b "$f" | grep -q Mach-O; then "${sign[@]}" "$f"; fi
done
"${sign[@]}" "$app"
codesign --verify --deep --strict "$app"
codesign --display --verbose "$app" 2>&1 | grep -q 'flags=.*runtime'   || { echo "the app is not signed with the hardened runtime" >&2; exit 1; }

zip="$out/Viblyy-$version-$arch.zip"
rm -f "$zip"
ditto -c -k --keepParent "$app" "$zip"
echo "Viblyy $version ($arch, macOS $minos or later): $zip"
