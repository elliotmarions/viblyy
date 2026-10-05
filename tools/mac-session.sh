#!/bin/bash
#
# Viblyy — a session with a Mac
#
# The project has no Mac, so the time with one is short and paid by the day. This is what is
# run there, so that the session is spent doing the test steps in docs/macos.md and reading
# what came out afterwards, not typing commands. Nothing here needs more than a bare macOS:
# bash, perl and osascript, all in the system.
#
#   tools/mac-session.sh check             what is on this Mac, and what Viblyy sees of Claude Desktop and ChatGPT
#   tools/mac-session.sh record <name>     write down what happens until Ctrl-C; Enter leaves a note
#   tools/mac-session.sh tune <key> <json> set ClaudeDesktop.<key> (or ChatGpt.<key>) in settings.json, restart Viblyy
#   tools/mac-session.sh untune            take every ClaudeDesktop.* and ChatGpt.* out again, restart Viblyy
#   tools/mac-session.sh pack              one file of everything recorded, to take home
#
# `record` is the evidence. Over a remote screen nobody hears the music, so the players'
# own volume is written down as it changes, beside Viblyy's log and the Accessibility probe's
# view of Claude Desktop's window, all with the same clock:
#
#   ~/viblyy-session/<name>/volumes.log   Spotify's and Music's volume and state, at each change
#   ~/viblyy-session/<name>/viblyy.log    what Viblyy logged meanwhile
#   ~/viblyy-session/<name>/probe.log     the stop and send buttons, the windows, the CPU, the cache
#   ~/viblyy-session/<name>/probe-chatgpt.log   the same for the ChatGPT app, when it is running
#   ~/viblyy-session/<name>/notes.log     what was typed while it ran: "minimised now", "sent"
#   ~/viblyy-session/<name>/look.txt      `viblyy look` at the start and at the end
#
# Nothing of a conversation is in any of them: Viblyy and the probe read buttons, never text.
#
# VIBLYY          the app's executable, if it is not in /Applications
# VIBLYY_AX_PROBE the probe, if it is not beside this script or in the current folder
# VIBLYY_NO_PROBE set to 1, `record` runs without the probe. Its walks are Claude Desktop's
#                 own CPU, and they hide the step a minimised answer ends on (docs/macos.md,
#                 2026-10-04): measure a minimised answer with this set.

set -u

viblyy="${VIBLYY:-/Applications/Viblyy.app/Contents/MacOS/viblyy}"
data="$HOME/Library/Application Support/Viblyy"
settings="$data/settings.json"
sessions="$HOME/viblyy-session"
here="$(cd "$(dirname "$0")" && pwd)"

now() { perl -MTime::HiRes=time -MPOSIX=strftime -e '$t=time; printf "%s.%03d", strftime("%H:%M:%S", localtime $t), ($t-int($t))*1000'; }
say() { echo "$(now)  $*"; }

probe() {
  local candidate
  for candidate in "${VIBLYY_AX_PROBE:-}" "$here/viblyy-ax-probe" "./viblyy-ax-probe"; do
    [ -n "$candidate" ] && [ -x "$candidate" ] && { echo "$candidate"; return 0; }
  done
  # With Xcode's command line tools the probe is built here; without them it comes from CI
  # (Actions → macos-probe), and its absence is said, not fatal.
  if command -v swiftc > /dev/null 2>&1 && [ -f "$here/macos-probe/ax.swift" ]; then
    swiftc -O "$here/macos-probe/ax.swift" -o "$here/viblyy-ax-probe" > /dev/null 2>&1 && { echo "$here/viblyy-ax-probe"; return 0; }
  fi
  return 1
}

# A player's volume and state in one line, or "-" when it is not running. Asked of the
# process list first: a script to an app that is not running would start it.
player() {
  local name=$1
  pgrep -xq "$name" || { echo "-"; return; }
  osascript -e "tell application \"$name\" to return (sound volume as text) & \" \" & (player state as text)" 2> /dev/null || echo "?"
}

restart() {
  [ -x "$viblyy" ] || { say "no Viblyy at $viblyy; set VIBLYY"; return 1; }
  # `quit` brings the music back up first, so the app is gone a moment after it returns.
  "$viblyy" quit < /dev/null > /dev/null 2>&1
  for _ in $(seq 1 50); do pgrep -qf "$viblyy" || break; sleep 0.2; done
  "$viblyy" tray --autostart < /dev/null > /dev/null 2>&1 &
  for _ in $(seq 1 50); do pgrep -qf "$viblyy tray" && [ -S "$data/inbox.sock" ] && break; sleep 0.2; done
  if pgrep -qf "$viblyy tray"; then say "Viblyy restarted"; else say "Viblyy did not come back up"; return 1; fi
}

check() {
  echo "macOS $(sw_vers -productVersion) ($(sw_vers -buildVersion)), $(uname -m)"
  local app
  # Viblyy where it is run from (VIBLYY), which in a session is not always /Applications.
  for app in "${viblyy%/Contents/MacOS/viblyy}" "/Applications/Claude.app" "/Applications/Spotify.app" "/Applications/ChatGPT.app"; do
    if [ -d "$app" ]; then
      echo "$(basename "$app" .app): $(defaults read "$app/Contents/Info" CFBundleShortVersionString 2> /dev/null || echo '?')"
    else
      echo "$(basename "$app" .app): not installed"
    fi
  done
  echo "running: $(pgrep -lx 'Claude|Spotify|Music|ChatGPT|viblyy' | awk '{print $2}' | sort -u | tr '\n' ' ')"
  if p=$(probe); then echo "probe: $p"; else echo "probe: none (build it: swiftc -O tools/macos-probe/ax.swift -o viblyy-ax-probe, or take it from Actions → macos-probe)"; fi
  if [ -f "$settings" ]; then
    echo "tuning: $(perl -MJSON::PP -0777 -ne '$j=eval{decode_json($_)}||{}; @k=grep{/^(ClaudeDesktop|ChatGpt)\./}sort keys %$j; print @k ? join(", ", map{"$_=".JSON::PP->new->allow_nonref->canonical->encode($j->{$_})}@k) : "none"' "$settings")"
  else
    echo "tuning: no settings.json yet"
  fi
  echo "Spotify: $(player Spotify)   Music: $(player Music)"
  if [ -x "$viblyy" ]; then "$viblyy" look < /dev/null; else echo "no Viblyy at $viblyy; set VIBLYY"; fi
}

record() {
  local name="${1:-$(date +%m%d-%H%M)}"
  local dir="$sessions/$name"
  mkdir -p "$dir"
  say "recording into $dir. Enter leaves a note (type it first); Ctrl-C ends."

  { echo "== start $(now)"; check; } > "$dir/look.txt" 2>&1

  # Viblyy's own log from here on.
  touch "$data/viblyy.log" 2> /dev/null
  tail -n 0 -F "$data/viblyy.log" > "$dir/viblyy.log" 2> /dev/null &
  local tailing=$!

  # The players, twice a second, written at each change and every ten seconds besides, so a
  # quiet stretch is a stretch that was watched.
  (
    last=""; beat=0
    while :; do
      line="Spotify $(player Spotify) | Music $(player Music)"
      if [ "$line" != "$last" ] || [ $beat -ge 20 ]; then echo "$(now)  $line"; last="$line"; beat=0; fi
      beat=$((beat + 1))
      sleep 0.5
    done
  ) > "$dir/volumes.log" &
  local volumes=$!

  local probing=""
  if [ "${VIBLYY_NO_PROBE:-}" = 1 ]; then
    say "no probe, as asked: the buttons are in Viblyy's log only"
  elif p=$(probe); then
    "$p" watch > "$dir/probe.log" 2>&1 &
    probing=$!
    # The ChatGPT app too, when it is up at the start: the probe leaves at once for an app
    # that is not running.
    if pgrep -xq ChatGPT; then
      "$p" watch com.openai.chat > "$dir/probe-chatgpt.log" 2>&1 &
      probing="$probing $!"
    fi
  else
    say "no probe: the buttons are in Viblyy's log only"
  fi

  finish() {
    trap - INT TERM
    kill $tailing $volumes $probing 2> /dev/null
    wait $tailing $volumes $probing 2> /dev/null
    { echo; echo "== end $(now)"; [ -x "$viblyy" ] && "$viblyy" look < /dev/null; } >> "$dir/look.txt" 2>&1
    echo
    say "recorded:"
    wc -l "$dir"/*.log | sed 's/^/    /'
    echo "  the music, as Viblyy moved it:"
    grep -E -- '-> (duck|restore|release)' "$dir/viblyy.log" | sed 's/^/    /'
    echo "  the players, as they moved:"
    sed 's/^/    /' "$dir/volumes.log" | head -40
    exit 0
  }
  trap finish INT TERM

  # Notes, with the same clock as the rest. A session not at a terminal (CI) just waits.
  if [ -t 0 ]; then
    while IFS= read -r note; do echo "$(now)  $note" >> "$dir/notes.log"; done
  fi
  while :; do sleep 1; done
}

# One value under ClaudeDesktop.* or ChatGpt.* (WindowTuning.cs says which there are), as JSON.
# A bare key is Claude Desktop's; the ChatGPT app's is written out:
#   tune StopLabels '["Stop generating"]'    tune LookMs 300    tune Cpu '"1,10,0.5,5,3"'
#   tune ChatGpt.StopLabels '["Stop generating"]'    tune ChatGpt.Minimised '"read"'
tune() {
  local key="${1:-}" value="${2:-}"
  [ -n "$key" ] && [ -n "$value" ] || { echo "usage: mac-session.sh tune <key> <json value>"; return 2; }
  case "$key" in
    ClaudeDesktop.*|ChatGpt.*) ;;
    *.*) echo "a key is under ClaudeDesktop. or ChatGpt., not ${key%%.*}."; return 2 ;;
    *) key="ClaudeDesktop.$key" ;;
  esac
  mkdir -p "$data"
  [ -f "$settings" ] || echo '{}' > "$settings"
  KEY="$key" VALUE="$value" perl -MJSON::PP -0777 -i -pe '
    my $json = JSON::PP->new->allow_nonref->canonical->pretty;
    my $all = eval { $json->decode($_) }; $all = {} unless ref $all eq "HASH";
    my $value = eval { $json->decode($ENV{VALUE}) };
    die "not JSON: $ENV{VALUE}\n" if $@;
    $all->{$ENV{KEY}} = $value;
    $_ = $json->encode($all);
  ' "$settings" || return 1
  say "$key = $value"
  restart
}

untune() {
  [ -f "$settings" ] || { say "no settings.json"; return 0; }
  perl -MJSON::PP -0777 -i -pe '
    my $json = JSON::PP->new->allow_nonref->canonical->pretty;
    my $all = eval { $json->decode($_) }; $all = {} unless ref $all eq "HASH";
    delete $all->{$_} for grep { /^(ClaudeDesktop|ChatGpt)\./ } keys %$all;
    $_ = $json->encode($all);
  ' "$settings" || return 1
  say "every ClaudeDesktop.* and ChatGpt.* is out of settings.json"
  restart
}

pack() {
  [ -d "$sessions" ] || { say "nothing recorded yet"; return 1; }
  local out="$HOME/viblyy-session-$(date +%Y%m%d-%H%M).tar.gz"
  # The settings and the whole log go with it: the tuning that was in force is part of the answer.
  cp "$settings" "$sessions/settings.json" 2> /dev/null
  cp "$data/viblyy.log" "$sessions/viblyy-whole.log" 2> /dev/null
  tar -czf "$out" -C "$HOME" "$(basename "$sessions")" && say "packed: $out"
}

case "${1:-}" in
  check) check ;;
  record) record "${2:-}" ;;
  tune) tune "${2:-}" "${3:-}" ;;
  untune) untune ;;
  pack) pack ;;
  *) sed -n '3,30p' "$0" | sed 's/^# \{0,1\}//'; exit 2 ;;
esac
