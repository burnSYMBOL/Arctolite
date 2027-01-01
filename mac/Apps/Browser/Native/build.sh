#!/bin/bash
# The browser's extensions library: ./build.sh <where to put libarctoliteextensions.dylib>
set -euo pipefail; mkdir -p "$1"; TO=$(cd "$1" && pwd); cd "$(dirname "$0")"
[ "$TO/libarctoliteextensions.dylib" -nt ArctoliteExtensions.m ] && exit 0
clang -dynamiclib -arch arm64 -mmacosx-version-min=13.0 -O2 -fobjc-arc -fvisibility=hidden -Wall -ffile-prefix-map="$PWD=." -install_name @rpath/libarctoliteextensions.dylib -framework WebKit -framework AppKit -o "$TO/libarctoliteextensions.dylib" ArctoliteExtensions.m
