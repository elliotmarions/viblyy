#!/usr/bin/env bash
# Stages eight and a half minutes of real use for the Now screenshot: three sessions answering in turn,
# sent to the running app as the same signals its hooks and the Claude Desktop watcher send.
# Run it in the foreground: a background job's notice reaches Claude Code as a prompt, and its
# own hooks then add a session of their own to the picture.
# Ends with the music down for "vibly", "vibly-registry" working, and the chat waiting.
# Point VIBLYY at the viblyy.exe that is running, e.g. a copy of the Release build.
B="${VIBLYY:?set VIBLYY to the running viblyy.exe}"
code() { "$B" signal "$1" --source claude-code --session "$2" --cwd "$3" >/dev/null 2>&1; echo "$(date +%T) code $1 $3"; }
chat() { "$B" signal "$1" --source claude-desktop --session chat >/dev/null 2>&1; echo "$(date +%T) chat $1"; }
V='C:\Users\you\Documents\vibly'; R='C:\Users\you\Documents\vibly-registry'
v=5f1d2c9a7e30; r=a83b0e44c2d1

code turn-start $r $R;  sleep 25
code turn-start $v $V;  sleep 45
code turn-end   $v $V;  sleep 100   # dip: vibly
code turn-start $v $V;  sleep 40
chat turn-start;        sleep 30
chat turn-end;          sleep 75    # dip: Claude Desktop
chat turn-start;        sleep 50
code turn-end   $r $R;  sleep 70    # dip: vibly-registry
code turn-start $r $R;  sleep 60
code turn-end   $v $V;  sleep 8     # the dip that is still open
chat waiting
echo "$(date +%T) staged"
