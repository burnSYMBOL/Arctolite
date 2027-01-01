#!/bin/bash
# Arctolite Podcasts' own library: ./build.sh <where to put libarctolitepodcasts.dylib>. Does nothing when it's up to date.
set -euo pipefail; mkdir -p "$1"; TO="$(cd "$1" && pwd)/libarctolitepodcasts.dylib"; cd "$(dirname "$0")"; [ "$TO" -nt ArctolitePodcasts.m ] && [ "$TO" -nt Speech.m ] && [ "$TO" -nt build.sh ] && exit 0
xcrun clang -dynamiclib -arch arm64 -mmacosx-version-min=13.0 -O2 -fobjc-arc -fvisibility=hidden -Wall -ffile-prefix-map="$PWD=." -framework AVFoundation -framework AVKit -framework MediaToolbox -framework Accelerate -framework QuartzCore -framework CoreVideo -framework CoreMedia -framework AppKit -framework MediaPlayer -framework Network -framework IOKit -framework Speech \
  -install_name @rpath/libarctolitepodcasts.dylib ArctolitePodcasts.m Speech.m -o "$TO"
