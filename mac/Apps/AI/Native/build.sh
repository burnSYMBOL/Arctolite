#!/bin/bash
# Arctolite AI's speech library: ./build.sh <where to put libarctolitespeech.dylib>
set -euo pipefail; mkdir -p "$1"; TO=$(cd "$1" && pwd); cd "$(dirname "$0")"
xcrun swiftc -O -parse-as-library -emit-library -module-name ArctoliteSpeech -target arm64-apple-macosx13.0 -Xlinker -install_name -Xlinker @rpath/libarctolitespeech.dylib -Xlinker -x \
  -file-prefix-map "$PWD=." -o "$TO/libarctolitespeech.dylib" ArctoliteSpeech.swift
rm -f "$TO"/ArctoliteSpeech.{swiftmodule,swiftdoc,abi.json,swiftsourceinfo}
