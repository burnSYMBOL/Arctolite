#!/bin/bash
# The Kit's native libraries: ./build.sh <folder> [web|touch]. make-app.sh puts touch into every app; apps that show web pages add
# after() { Kit/Native/build.sh "$1/Frameworks"; } to their bundle.sh (web, when nothing is named).
set -euo pipefail; mkdir -p "$1"; TO=$(cd "$1" && pwd); cd "$(dirname "$0")"; case ${2:-web} in web) M=ArctoliteWeb; F="-framework WebKit -framework CoreLocation -framework Security";; touch) M=ArctoliteTouch; F="";; esac; L=lib$(echo $M | tr A-Z a-z).dylib
[ "$TO/$L" -nt $M.m ] && exit 0
clang -dynamiclib -arch arm64 -mmacosx-version-min=13.0 -O2 -fobjc-arc -fvisibility=hidden -Wall -Wno-deprecated-declarations -ffile-prefix-map="$PWD=." -install_name @rpath/$L $F -framework AppKit -framework QuartzCore -o "$TO/$L" $M.m
