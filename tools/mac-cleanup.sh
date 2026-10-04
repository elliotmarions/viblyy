#!/bin/bash
#
# Viblyy — leaving a borrowed Mac as it was
#
# The session's Mac is lent, so what the session put on it is taken off again: Viblyy,
# Claude Desktop, Spotify, Chrome and Xcode's command line tools when they came with the
# session, their folders in ~/Library, their Keychain items, their permissions, the
# downloads and this clone. What was on the Mac before is never touched.
#
# "Before" is a time, not a list. The first thing typed on the Mac, before anything is
# downloaded, is
#
#   unset HISTFILE; date +%s > ~/.viblyy-start
#
# and every file system's birth time (APFS keeps one) and every Keychain item's creation date
# is held against it. A folder of the owner's that the session only wrote into is older than
# the mark and stays; a folder the session made is newer and goes. `unset HISTFILE` keeps that
# Terminal window's commands out of ~/.zsh_history; a new window needs it again.
#
#   tools/mac-cleanup.sh          say what would go, and touch nothing
#   tools/mac-cleanup.sh --yes    take it all off; asks for the password once, for /Library
#
# Before --yes: run `tools/mac-session.sh pack` and get the results off the Mac (commit them,
# push), and sign out of Claude Desktop, Spotify and claude.ai, so the sessions are ended on
# the servers too and not only forgotten here. The script refuses while this clone has work
# that is not pushed.
#
# What a script cannot do well is printed at the end as a list, for hands.

set -u

mark="$HOME/.viblyy-start"
here="$(cd "$(dirname "$0")" && pwd)"
clone="$(cd "$here/.." && pwd)"
yes=0
[ "${1:-}" = "--yes" ] && yes=1

[ -f "$mark" ] || { echo "No $mark: without the time the session began nothing can be told apart, so nothing is removed."; exit 1; }
start="$(cat "$mark")"
case "$start" in ''|*[!0-9]*) echo "$mark does not hold a time"; exit 1 ;; esac
[ "$start" -le "$(date +%s)" ] || { echo "$mark is in the future"; exit 1; }
echo "The session began $(date -r "$start" '+%Y-%m-%d %H:%M'). Everything below was made after it."
echo

# Made in the session: born at or after the mark. stat without -L reads a link itself.
new() { local b; b="$(stat -f %B "$1" 2> /dev/null)" || return 1; [ "$b" -ge "$start" ]; }

user_items=()
root_items=()
bundles=(com.viblyy.desktop)
new_apps=()

add_user() { new "$1" && user_items+=("$1"); }
add_root() { new "$1" && root_items+=("$1"); }

# The apps. Any app in /Applications born in the session is the session's; its bundle id is
# read now, while it is there, to take its permissions out with it.
for app in /Applications/*.app "$HOME/Applications"/*.app; do
  [ -e "$app" ] && new "$app" || continue
  id="$(defaults read "$app/Contents/Info" CFBundleIdentifier 2> /dev/null)" && bundles+=("$id")
  new_apps+=("$(basename "$app" .app)")
  if [ -w "$(dirname "$app")" ] && [ -O "$app" ]; then user_items+=("$app"); else root_items+=("$app"); fi
done

# ~/Library, by name: the folders these apps make, and only those born in the session. A
# name is looked for only when its app came with the session: an app of the owner's that
# updated itself meanwhile keeps what it made. Containers and Group Containers are listed,
# never walked: reading inside another app's container asks the owner's permission on
# macOS 14 and later, and that question is a trace. iCloud Drive and CloudStorage ask the same.
names='viblyy'
for a in "${new_apps[@]+"${new_apps[@]}"}"; do
  case "$a" in
    Claude) names="$names|claude|anthropic" ;;
    Spotify) names="$names|spotify" ;;
    "Google Chrome") names="$names|chrome|google|keystone" ;;
    ChatGPT) names="$names|openai|chatgpt" ;;
  esac
done
while IFS= read -r -d '' p; do add_user "$p"; done < <(
  find "$HOME/Library" -maxdepth 3 \
    \( -path "$HOME/Library/Containers" -o -path "$HOME/Library/Group Containers" \
       -o -path "$HOME/Library/Mobile Documents" -o -path "$HOME/Library/CloudStorage" \) -prune -o \
    -print0 2> /dev/null | perl -0ne 'print if (split m{/})[-1] =~ /'"$names"'/i')
# Viblyy's entry in each Chromium browser's NativeMessagingHosts, deeper than the walk: the
# folder when Viblyy made it, the file when the browser had one already.
while IFS= read -r -d '' p; do
  if new "$(dirname "$p")"; then user_items+=("$(dirname "$p")"); else user_items+=("$p"); fi
done < <(find "$HOME/Library/Application Support" -maxdepth 5 -path '*/NativeMessagingHosts/com.viblyy.desktop.json' -print0 2> /dev/null)
for box in "$HOME/Library/Containers" "$HOME/Library/Group Containers"; do
  for p in "$box"/*; do
    [ -e "$p" ] && basename "$p" | grep -Eqi "$names" && add_user "$p"
  done
done

# The home folder: anything born in it (.claude, .claude.json, the clone, the packed
# session, ~/.local when it was not there), and inside .local, .cache and .config what was
# born under folders that were. Downloads, Desktop and the Trash the same way, one level down.
for p in "$HOME"/* "$HOME"/.[!.]*; do
  [ -e "$p" ] || [ -L "$p" ] || continue
  [ "$p" = "$mark" ] && continue
  add_user "$p"
done
for d in .local .cache .config; do
  [ -d "$HOME/$d" ] || continue
  while IFS= read -r -d '' p; do add_user "$p"; done < <(find "$HOME/$d" -mindepth 1 -maxdepth 3 -print0 2> /dev/null)
done
for d in Downloads Desktop .Trash .zsh_sessions; do
  for p in "$HOME/$d"/* "$HOME/$d"/.[!.]*; do
    [ -e "$p" ] || [ -L "$p" ] || continue
    [ "$(basename "$p")" = ".DS_Store" ] || [ "$(basename "$p")" = ".localized" ] && continue
    add_user "$p"
  done
done

# What the apps put in /Library, and Xcode's command line tools when they came with the session.
for d in "/Library/Application Support" /Library/LaunchAgents /Library/LaunchDaemons /Library/PrivilegedHelperTools /Library/Google /Library/Caches; do
  for p in "$d"/*; do
    [ -e "$p" ] && basename "$p" | grep -Eqi "$names" && add_root "$p"
  done
done
add_root /Library/Developer/CommandLineTools
clt=0
for p in "${root_items[@]+"${root_items[@]}"}"; do [ "$p" = /Library/Developer/CommandLineTools ] && clt=1; done

# A path whose folder is already going is not listed again.
prune() { printf '%s\n' "$@" | sort -u | awk 'NR > 1 && index($0, last "/") == 1 { next } { print; last = $0 }'; }
user_list="$(prune "${user_items[@]+"${user_items[@]}"}")"
root_list="$(prune "${root_items[@]+"${root_items[@]}"}")"

# Keychain items made in the session, in the login keychain: Claude's and Chrome's storage
# keys, Viblyy's account key, git's GitHub password. Their creation date is UTC.
since="$(date -u -r "$start" +%Y%m%d%H%M%S)"
keychain="$(security dump-keychain 2> /dev/null | perl -ne '
  if (/^keychain:/) { emit(); %a = () }
  $a{class} = $1 if /^class: "(\w+)"/;
  $a{$1} = $2 if /^\s+"(svce|srvr|acct)"<blob>="(.*)"$/;
  $a{cdat} = $1 if /^\s+"cdat"<timedate>=\S+\s+"(\d{14})Z/;
  END { emit() }
  sub emit { return unless $a{cdat} && $a{cdat} ge "'"$since"'";
             my $s = $a{class} eq "inet" ? $a{srvr} : $a{svce};
             return unless defined $s && defined $a{acct};
             print join("\t", $a{class}, $s, $a{acct}), "\n" }')"

# The downloads macOS writes down for its "downloaded from the internet" warning.
qdb="$HOME/Library/Preferences/com.apple.LaunchServices.QuarantineEventsV2"
qsince=$((start - 978307200))
qcount=0
[ -f "$qdb" ] && qcount="$(sqlite3 "$qdb" "select count(*) from LSQuarantineEvent where LSQuarantineTimeStamp >= $qsince" 2> /dev/null || echo 0)"

echo "Files and folders:"
[ -n "$user_list" ] && printf '  %s\n' "${user_list//$'\n'/$'\n'  }" || echo "  none"
if [ -n "$root_list" ]; then
  echo "In /Library and /Applications, with the password:"
  printf '  %s\n' "${root_list//$'\n'/$'\n'  }"
fi
echo "Keychain items:"
[ -n "$keychain" ] && echo "$keychain" | awk -F'\t' '{ printf "  %s  %s  %s\n", $1, $2, $3 }' || echo "  none"
echo "Permissions (Accessibility, Automation, ...) of: ${bundles[*]}"
echo "Downloads in macOS's quarantine record: $qcount"
echo

# The results are part of the session, and the clone goes with everything else.
if [ -d "$clone/.git" ] && new "$clone"; then
  unpushed="$(git -C "$clone" status --porcelain 2> /dev/null; git -C "$clone" log --oneline '@{u}..' 2> /dev/null)"
  if [ -n "$unpushed" ]; then
    echo "The clone at $clone has work that is not pushed:"
    echo "$unpushed" | sed 's/^/  /'
    echo "Push it (or throw it away with git) first; nothing is removed while it is there."
    exit 1
  fi
fi
# Viblyy's hooks in a Claude Code the owner had: the folder stays, so the hooks would call an
# app that is gone on every message.
if [ -f "$HOME/.claude/settings.json" ] && ! new "$HOME/.claude" && grep -qi viblyy "$HOME/.claude/settings.json"; then
  echo "Claude Code was here before, and its settings still call Viblyy."
  echo "Settings → Claude Code → Disconnect in Viblyy first; nothing is removed until then."
  exit 1
fi

if [ "$yes" -ne 1 ]; then
  echo "Nothing was touched. Run it again with --yes to take all of the above off."
  exit 0
fi

[ -n "$root_list" ] && { sudo -v || { echo "No password, so nothing was removed."; exit 1; }; }

# The apps stopped first: Viblyy brings the music back up as it quits, and an app that runs
# while its folders go writes them again.
viblyy=/Applications/Viblyy.app/Contents/MacOS/viblyy
[ -x "$viblyy" ] && "$viblyy" quit > /dev/null 2>&1
for name in Viblyy Claude Spotify ChatGPT "Google Chrome"; do
  pgrep -xq "$name" && osascript -e "tell application \"$name\" to quit" > /dev/null 2>&1
done
sleep 2
pkill -f "/Applications/Viblyy.app/" 2> /dev/null
launchctl bootout "gui/$(id -u)/com.viblyy.desktop" 2> /dev/null
for v in /Volumes/Viblyy*; do [ -d "$v" ] && hdiutil detach -quiet "$v"; done

for id in "${bundles[@]}"; do tccutil reset All "$id" > /dev/null 2>&1; done

[ -n "$user_list" ] && echo "$user_list" | while IFS= read -r p; do [ "$p" = "$clone" ] || rm -rf "$p"; done
if [ -n "$root_list" ]; then
  echo "$root_list" | while IFS= read -r p; do sudo rm -rf "$p"; done
  [ "$clt" -eq 1 ] && pkgutil --pkgs | grep -i CLTools | while IFS= read -r pkg; do sudo pkgutil --forget "$pkg" > /dev/null; done
fi

[ -n "$keychain" ] && echo "$keychain" | while IFS=$'\t' read -r class service account; do
  if [ "$class" = inet ]; then security delete-internet-password -s "$service" -a "$account" > /dev/null 2>&1
  else security delete-generic-password -s "$service" -a "$account" > /dev/null 2>&1; fi
done

[ "$qcount" -gt 0 ] && sqlite3 "$qdb" "delete from LSQuarantineEvent where LSQuarantineTimeStamp >= $qsince"

cat << 'EOF'
Done. What is left is for hands:

  - System Settings → Privacy & Security → Accessibility, Automation and Files and Folders:
    take out Terminal where the session put it in (the probe and mac-session.sh needed it).
    Leave it where the owner had it before.
  - A browser that was here before (Chrome, Safari): remove the Viblyy extension at
    chrome://extensions, sign out of claude.ai, and delete the browsing data of the session
    ("Last 24 hours", or the hours it took).
  - If a Terminal window ran without `unset HISTFILE`: open ~/.zsh_history and delete the
    session's lines at the end.
  - Apple menu → Recent Items → Clear Menu.
EOF

# The clone last: this script is in it, and bash has already read what it needs.
if [ -d "$clone/.git" ] && new "$clone"; then rm -rf "$clone"; fi
rm -f "$mark"
