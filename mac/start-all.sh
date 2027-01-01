#!/bin/bash
# Starts every built app for real, one at a time, with throw-away settings, and says whether its window comes up and stays.  ./start-all.sh <folder> [seconds]
cd "$(dirname "$0")"; R=$1; T=${2:-7}; [ -n "$R" ] || { echo "a folder for the throw-away settings, please"; exit 2; }; mkdir -p "$R"; bad=0; n=0
PIC="$R/picture.png"; sips -s format png "$(ls dist/*.app/Contents/Resources/App.icns | head -1)" --out "$PIC" >/dev/null # (Camera shows this; the real camera stays off)
[ -s "$PIC" ] || { echo "no stand-in picture for the camera"; exit 2; }
for A in dist/*.app; do
  N=$(basename "$A" .app); X=$(/usr/libexec/PlistBuddy -c "Print :CFBundleExecutable" "$A/Contents/Info.plist"); H="$R/$X"; WAS=$(pgrep -f "$PWD/$A/Contents/MacOS/" | sort)
  for round in first again; do
    open -n -g -a "$PWD/$A" --env ARCTOLITE_HOME="$H" --env ARCTOLITE_CAMERA_PICTURE="$PIC"; sleep "$T"; P=$(comm -13 <(echo "$WAS") <(pgrep -f "$PWD/$A/Contents/MacOS/" | sort) | head -1)
    if [ -z "$P" ]; then echo "BAD $N ($round start): it isn't running"; bad=1; cat "$H"/Logs/*.log 2>/dev/null | head -3; continue; fi
    W=$(osascript -e "tell application \"System Events\" to get count of windows of (first process whose unix id is $P)" 2>&1); CPU=$(top -l 2 -s 2 -pid "$P" -stats cpu,mem 2>/dev/null | tail -1)
    [ "$W" = 1 ] || { echo "BAD $N ($round start): $W windows"; bad=1; }; E=$(grep -hc ERROR "$H"/Logs/*.log 2>/dev/null | paste -sd+ - | bc); [ "${E:-0}" = 0 ] || { echo "BAD $N: errors in its log"; bad=1; }
    echo "$N ($round): runs, cpu and memory $CPU"; kill "$P"; for i in 1 2 3 4 5 6; do kill -0 "$P" 2>/dev/null || break; sleep 0.5; done; kill -0 "$P" 2>/dev/null && { echo "BAD $N doesn't end"; bad=1; }
  done; n=$((n+1)); done; echo "$n apps started, bad=$bad"; exit $bad
