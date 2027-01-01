#!/bin/bash
# Arctolite Photos' own library: ./build.sh <where to put libarctolitephotos.dylib>. Does nothing when it's up to date.
set -euo pipefail; mkdir -p "$1"; TO="$(cd "$1" && pwd)/libarctolitephotos.dylib"; cd "$(dirname "$0")"; [ "$TO" -nt ArctolitePhotos.m ] && [ "$TO" -nt build.sh ] && exit 0
xcrun clang -dynamiclib -arch arm64 -mmacosx-version-min=13.0 -O2 -fobjc-arc -fvisibility=hidden -Wall -Wno-deprecated-declarations -ffile-prefix-map="$PWD=." -framework AVFoundation -framework AppKit -framework CoreMedia -framework CoreVideo -framework ImageIO -framework QuartzCore -framework Vision -framework Photos -framework CoreLocation -framework Foundation \
  -install_name @rpath/libarctolitephotos.dylib ArctolitePhotos.m -o "$TO"
