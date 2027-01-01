#!/bin/bash
# Arctolite Camera' own library: ./build.sh <where to put libarctolitecamera.dylib>. Does nothing when it's up to date.
set -euo pipefail; mkdir -p "$1"; TO="$(cd "$1" && pwd)/libarctolitecamera.dylib"; cd "$(dirname "$0")"; [ "$TO" -nt ArctoliteCamera.m ] && [ "$TO" -nt build.sh ] && exit 0
xcrun clang -dynamiclib -arch arm64 -mmacosx-version-min=13.0 -O2 -fobjc-arc -fvisibility=hidden -Wall -ffile-prefix-map="$PWD=." -framework AVFoundation -framework AppKit -framework CoreMedia -framework CoreVideo -framework CoreImage -framework ImageIO -framework QuartzCore -framework Vision -framework Foundation \
  -install_name @rpath/libarctolitecamera.dylib ArctoliteCamera.m -o "$TO"
