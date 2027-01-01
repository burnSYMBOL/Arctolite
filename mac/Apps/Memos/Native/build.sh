#!/bin/bash
# Arctolite Voice Memos' own library: ./build.sh <where to put libarctolitememos.dylib>. Does nothing when it's up to date.
set -euo pipefail; mkdir -p "$1"; TO="$(cd "$1" && pwd)/libarctolitememos.dylib"; cd "$(dirname "$0")"; new=0; for f in *.m *.c *.h build.sh; do [ "$TO" -nt "$f" ] || new=1; done; [ $new = 0 ] && exit 0
xcrun clang -dynamiclib -arch arm64 -mmacosx-version-min=13.0 -O2 -fobjc-arc -fvisibility=hidden -Wall -ffile-prefix-map="$PWD=." -framework AVFoundation -framework AudioToolbox -framework CoreAudio -framework Speech -framework Foundation \
  -install_name @rpath/libarctolitememos.dylib ArctoliteMemos.m mp3.c -o "$TO"
