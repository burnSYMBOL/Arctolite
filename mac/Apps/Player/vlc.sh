#!/bin/bash
# Makes the player's engine:  ./vlc.sh <folder>   VLC's own Apple Silicon libraries (mac/vendor/vlc, from the official VLC 3.0.24)
# without the modules in vlc-leave-out.txt, plus the player's own picture module, built here. Does nothing when it's up to date.
set -euo pipefail; cd "$(dirname "$0")"; mkdir -p "$1"; TO=$(cd "$1" && pwd); FROM=../../vendor/vlc
if [ -f "${TO:?}/warm" ] && [ -z "$(find Display vlc-leave-out.txt vlc.sh -newer "$TO/warm" -type f | head -1)" ]; then exit 0; fi
rm -rf "${TO:?}/lib" "${TO:?}/plugins" "${TO:?}/warm"; mkdir "$TO/plugins"; cp -RP "$FROM/lib" "$TO/lib"; cp "$FROM"/plugins/*.dylib "$TO/plugins/"
for m in $(grep -v '^#' vlc-leave-out.txt); do rm -f "${TO:?}/plugins/lib${m}_plugin.dylib"; done
clang -dynamiclib -arch arm64 -mmacosx-version-min=13.0 -O2 -fobjc-arc -fvisibility=hidden -std=gnu17 -Wno-deprecated-declarations -I Display/vlc Display/*.m -L "$TO/lib" -lvlccore \
  -framework AVFoundation -framework AppKit -framework CoreMedia -framework CoreVideo -framework VideoToolbox -framework QuartzCore -framework MediaPlayer -framework QuickLookThumbnailing -framework UniformTypeIdentifiers -framework IOKit -framework Security \
  -install_name @rpath/libarctolite_display_plugin.dylib -o "$TO/plugins/libarctolite_display_plugin.dylib"
clang -arch arm64 -mmacosx-version-min=13.0 -O1 Display/warm.c -o "$TO/warm.new"; "$TO/warm.new" "$TO"; mv "$TO/warm.new" "$TO/warm"
