#!/bin/bash
# Builds Arctolite (every Arctolite app built in) as a self-contained, single-file exe for x64 and ARM64, after
# running the tests, plus a portable folder and zip for each. Works on macOS, Linux or Windows with the .NET 10 SDK
# (the zips need python3, python or zip on the PATH).
#   dist/arctolite-win-x64/Arctolite.exe                 the normal exe (installs itself per user when opened)
#   dist/arctolite-win-arm64/Arctolite.exe
#   dist/arctolite-portable-win-x64/                     Arctolite.exe + portable.txt + README.txt
#   dist/arctolite-portable-win-arm64/
#   dist/Arctolite-Portable-x64.zip, dist/Arctolite-Portable-ARM64.zip   those folders, zipped
# Portable = portable.txt beside the exe (see src/Arctolite.Core/Install/PortableMode.cs): all data in the
# ArctoliteLaunchData folder beside it, never installs or registers with Windows, runs from a USB drive.
set -e
cd "$(dirname "$0")"
dotnet test tests/Arctolite.Tests

zip_dir() { # zip_dir <folder> <zip> <name of the folder inside the zip>
  rm -f "$2"
  local py
  py=$(command -v python3 || command -v python || true)
  if [ -n "$py" ]; then
    "$py" - "$1" "$2" "$3" <<'PY'
import os, sys, zipfile
src, dst, top = sys.argv[1:4]
with zipfile.ZipFile(dst, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for name in sorted(os.listdir(src)):
        z.write(os.path.join(src, name), top + "/" + name)
PY
  elif command -v zip >/dev/null; then
    local tmp
    tmp=$(mktemp -d)
    cp -R "$1" "$tmp/$3"
    (cd "$tmp" && zip -qr9 - "$3") > "$2"
    rm -rf "$tmp"
  else
    echo "No python3, python or zip: skipped $2" >&2
  fi
}

for rid in win-x64 win-arm64; do
  out=dist/arctolite-$rid
  rm -rf "$out"
  dotnet publish src/ArctoliteLaunch -c Release -r $rid --self-contained true \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "$out"
  rm -f "$out"/*.pdb "$out"/*.xml  # debug files and API docs packages leave beside the exe

  # Portable: the same exe with the marker beside it (no separate build needed).
  arch=x64; [ $rid = win-arm64 ] && arch=ARM64
  port=dist/arctolite-portable-$rid
  rm -rf "$port"
  mkdir -p "$port"
  cp "$out/Arctolite.exe" "$port/Arctolite.exe"
  cp installer/portable/portable.txt installer/portable/README.txt "$port/"
  zip_dir "$port" "dist/Arctolite-Portable-$arch.zip" "Arctolite-Portable-$arch"
done
echo "Built: dist/arctolite-win-x64/Arctolite.exe and dist/arctolite-win-arm64/Arctolite.exe"
echo "Portable: dist/arctolite-portable-win-x64/, dist/arctolite-portable-win-arm64/, dist/Arctolite-Portable-x64.zip, dist/Arctolite-Portable-ARM64.zip"
