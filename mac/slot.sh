#!/bin/bash
# At most three heavy commands (builds, checks, packaging) at a time on this Mac, across every worktree: ./slot.sh ./check.sh almanac
D=/tmp/arctolite-slots; mkdir -p $D
while :; do for i in 1 2 3; do
  if mkdir $D/$i 2>/dev/null; then echo $$ > $D/$i/pid; trap 'rm -rf '$D/$i EXIT INT TERM; "$@"; exit $?; fi
  p=$(cat $D/$i/pid 2>/dev/null); [ -n "$p" ] && ! kill -0 "$p" 2>/dev/null && rm -rf "$D/$i"
done; sleep 2; done
