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

# Single file, because Contents/MacOS may hold only code: codesign takes every file there for
# a Mach-O and refuses the bundle over the first .dll ("code object is not signed at all").
# The managed assemblies go inside the executable; the runtime's native libraries stay beside
# it, where they are signed one by one below.
dotnet publish "$project/Viblyy.Mac.csproj" -c Release -r "osx-$arch" --self-contained true \
  -p:UseAppHost=true -p:PublishSingleFile=true -p:DebugType=none -o "$publish"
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

# The oldest macOS the app runs on is the highest any of its code asks for, so it is read
# from the binaries rather than written down and left to go stale: Finder then says "needs a
# newer macOS" instead of the app crashing at start on a Mac that is too old. The runtime is
# inside the executable since the publish is a single file; Skia and Avalonia's native
# libraries are read too, since any of them can ask for a newer macOS than the runtime.
minos="$(for f in "$app/Contents/MacOS/"*; do
  otool -l "$f" | awk '/LC_BUILD_VERSION/ { b = 1 } b && $1 == "minos" { print $2; exit } /LC_VERSION_MIN_MACOSX/ { v = 1 } v && $1 == "version" { print $2; exit }'
done | sort -V | tail -1)"
[ -n "$minos" ] || { echo "could not read the minimum macOS from the binaries" >&2; exit 1; }

sed -e "s/\$(Version)/$version/" -e "s/\$(Build)/$build/" -e "s/\$(MinimumSystemVersion)/$minos/" \
  "$project/Info.plist" > "$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist" >/dev/null

# Inside out, never --deep: every Mach-O file the runtime brought gets the hardened runtime
# and no entitlements, and the bundle last, which signs the main executable with the app's
# entitlements (Viblyy.entitlements says why there is only one). --timestamp only with a
# real identity: notarization requires it, and an ad hoc signature cannot have one.
identity="${MACOS_SIGN_IDENTITY:--}"
sign=(codesign --force --options runtime --sign "$identity")
[ "$identity" = "-" ] || sign+=(--timestamp)
find "$app/Contents/MacOS" -type f ! -name viblyy | while read -r f; do
  file -b "$f" | grep -q Mach-O || { echo "not code, so not allowed in Contents/MacOS: $f" >&2; exit 1; }
  "${sign[@]}" "$f"
done
"${sign[@]}" --entitlements "$project/Viblyy.entitlements" "$app"
codesign --verify --deep --strict "$app"
# Read into a variable first, never piped into `grep -q`: grep leaves at its first match,
# codesign is then killed writing the lines after it, and under pipefail that is a failure.
# On a Mac (2026-10-04, macOS 26.6) this said "not signed with the hardened runtime" of an
# app whose signature read flags=0x10002(adhoc,runtime).
signature="$(codesign --display --verbose "$app" 2>&1)"
grep -q 'flags=.*runtime' <<< "$signature" \
  || { echo "the app is not signed with the hardened runtime" >&2; exit 1; }
entitlements="$(codesign --display --entitlements - --xml "$app" 2>/dev/null)"
grep -q 'automation.apple-events' <<< "$entitlements" \
  || { echo "the app is signed without its entitlements" >&2; exit 1; }

zip="$out/Viblyy-$version-$arch.zip"
rm -f "$zip"
ditto -c -k --keepParent "$app" "$zip"
echo "Viblyy $version ($arch, macOS $minos or later): $zip"
