#!/bin/bash
# Opens one built app with throw-away settings, photographs its window and closes it.  ./live.sh almanac <folder for settings> <picture.png> [seconds] [file…]
cd "$(dirname "$0")"; P=$(ls Apps | grep -ix "$1"); H=$2; O=$3; T=${4:-5}; shift; shift; shift; [ $# -gt 0 ] && shift
A=$(sed -n 's/^NAME="\(.*\)".*/\1/p' "Apps/$P/bundle.sh" 2>/dev/null); A=${A:-Arctolite $P}
X=$(/usr/libexec/PlistBuddy -c "Print :CFBundleExecutable" "dist/$A.app/Contents/Info.plist" 2>/dev/null); [ -n "$X" ] && [ -x "dist/$A.app/Contents/MacOS/$X" ] || { echo "dist/$A.app is not built completely"; exit 1; } # (macOS would open another copy of the app instead)
WAS=$(pgrep -f "$PWD/dist/$A.app/Contents/MacOS/" | sort) # (only what this starts is measured and closed, never a copy somebody has open)
open -n -g "dist/$A.app" --env ARCTOLITE_HOME="$H" $(for e in $LIVE_ENV; do echo --env $e; done) --args "$@"; sleep "$T"; ID=$(swift -e 'import Cocoa; for w in (CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as! [[String:Any]]) where (w["kCGWindowOwnerName"] as? String ?? "") == "'"$A"'" && (w["kCGWindowBounds"] as! [String:Any])["Height"] as! Double > 200 { print(w["kCGWindowNumber"]!) }' | head -1)
[ -n "$ID" ] && screencapture -x -o -l"$ID" "$O"; PID=$(comm -13 <(echo "$WAS") <(pgrep -f "$PWD/dist/$A.app/Contents/MacOS/" | sort) | head -1); [ -n "$PID" ] && { top -l 2 -s 3 -pid "$PID" -stats pid,cpu,mem,idlew 2>/dev/null | tail -1; kill "$PID"; }; cat "$H"/Logs/*.log 2>/dev/null
