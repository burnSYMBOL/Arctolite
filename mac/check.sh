#!/bin/bash
# Off-screen checks: ./check.sh almanac news …  (all of them without names). Pictures and logs land in $OUT (default: a temporary folder).
cd "$(dirname "$0")"; OUT=${OUT:-${TMPDIR:-/tmp}/arctolite-shots}; mkdir -p "$OUT"; bad=0
[ $# = 0 ] && set -- $(ls -d Shots/*/ | xargs -n1 basename | tr A-Z a-z)
dir() { ls Shots | grep -ix "$1"; }
for a in "$@"; do dotnet build "Shots/$(dir "$a")" -c Release -v q 2>&1 | grep -E " error " | sed 's/\[.*//' | sort -u | cut -c1-260 | head -40 | grep . && exit 1; done
for a in "$@"; do (dotnet "Shots/$(dir "$a")/bin/Release/net10.0/Shots.dll" "$OUT/$a" > "$OUT/$a.log" 2>&1; echo $? > "$OUT/$a.code") & done; wait
for a in "$@"; do echo "== $a"; grep -aE "^FAIL|^PASSED|^FAILED" "$OUT/$a.log" | cut -c1-300; [ "$(cat "$OUT/$a.code")" = 0 ] || bad=1; done; exit $bad
