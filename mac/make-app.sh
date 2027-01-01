#!/bin/bash
# Builds one app: dist/<Name>.app and dist/<Name>-<version>-mac.dmg.   ./make-app.sh almanac   (NODMG=1 skips the dmg)
set -euo pipefail
cd "$(dirname "$0")"; KEY=$1; V=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
P=$(ls Apps | grep -ix "$KEY"); N="Arctolite $P"; EXE="Arctolite$P"; APP="dist/$N.app"; W=$(mktemp -d); trap 'rm -rf "$W"' EXIT
CAT=public.app-category.utilities; EXTS=""; ROLE=Viewer; MINI=""; EXTRA=""; NAME=""; [ -f "Apps/$P/bundle.sh" ] && . "Apps/$P/bundle.sh"; N=${NAME:-$N}; APP="dist/$N.app"   # NAME (when it isn't "Arctolite <folder>"), CAT, EXTS ("kind:ext,ext …"), EXTRA (plist lines), after() { … }
find "Apps/${P:?}/obj" -name "*.deps.json" -delete 2>/dev/null || true   # (a list left from an earlier build misses assemblies used since: the app then fails to start)
dotnet publish "Apps/$P" -c Release -r osx-arm64 --self-contained true -p:PublishTrimmed=true -p:TrimMode=partial -p:JsonSerializerIsReflectionEnabledByDefault=true -p:DebugType=none -v q -o "$W/pub" | grep -E "error" | sort -u && exit 1 || true
rm -rf "$APP"; mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources" "$W/i.iconset"; rsync -a --exclude '*.pdb' "$W/pub/" "$APP/Contents/MacOS/"
declare -F after >/dev/null && after "$APP/Contents"
Kit/Native/build.sh "$APP/Contents/Frameworks" touch
# The icon: Arctolite's own drawing on the Mac's rounded square (margins as Apple asks).
python3 - "../assets/apps/png/Arctolite$P.png" "$W/i.png" <<'Y' 2>/dev/null || sips -z 1024 1024 "../assets/apps/png/Arctolite$P.png" --out "$W/i.png" >/dev/null
import sys
from PIL import Image
a=Image.open(sys.argv[1]).convert('RGBA'); b=a.getbbox(); a=a.crop(b); s=864; k=s/max(a.size); a=a.resize((round(a.width*k),round(a.height*k)),Image.LANCZOS); o=Image.new('RGBA',(1024,1024),(0,0,0,0)); o.paste(a,((1024-a.width)//2,(1024-a.height)//2),a); o.save(sys.argv[2])
Y
for s in 16 32 128 256 512; do sips -z $s $s "$W/i.png" --out "$W/i.iconset/icon_${s}x${s}.png" >/dev/null; sips -z $((s*2)) $((s*2)) "$W/i.png" --out "$W/i.iconset/icon_${s}x${s}@2x.png" >/dev/null; done; iconutil -c icns "$W/i.iconset" -o "$APP/Contents/Resources/App.icns"
find "$APP" -name '*.dylib' -type f | while read -r f; do if lipo -archs "$f" | grep -q ' '; then lipo "$f" -thin arm64 -output "$f.t" && mv "$f.t" "$f"; fi; [ "$(lipo -archs "$f")" = arm64 ] || { echo "$f is not arm64" >&2; exit 1; }; done
docs() { for d in $EXTS; do echo "<dict><key>CFBundleTypeName</key><string>${d%%:*}</string><key>CFBundleTypeRole</key><string>$ROLE</string><key>LSHandlerRank</key><string>Alternate</string><key>CFBundleTypeExtensions</key><array>"; for e in $(echo "${d#*:}" | tr , ' '); do echo "<string>$e</string>"; done; echo "</array></dict>"; done; }
WHY="$N opens and saves the files you choose here."
cat > "$APP/Contents/Info.plist" <<X
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>$EXE</string><key>CFBundleIconFile</key><string>App</string><key>CFBundleIdentifier</key><string>com.burnsymbol.arctolite.$KEY</string>
<key>CFBundleInfoDictionaryVersion</key><string>6.0</string><key>CFBundleName</key><string>$N</string><key>CFBundleDisplayName</key><string>$N</string><key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>$V</string><key>CFBundleVersion</key><string>$V</string><key>LSMinimumSystemVersion</key><string>13.0</string><key>LSApplicationCategoryType</key><string>$CAT</string><key>LSArchitecturePriority</key><array><string>arm64</string></array>
<key>NSHighResolutionCapable</key><true/><key>NSHumanReadableCopyright</key><string>Created by burnSYMBOL.com</string>
<key>NSDesktopFolderUsageDescription</key><string>$WHY</string><key>NSDocumentsFolderUsageDescription</key><string>$WHY</string><key>NSDownloadsFolderUsageDescription</key><string>$WHY</string><key>NSRemovableVolumesUsageDescription</key><string>$WHY</string><key>NSNetworkVolumesUsageDescription</key><string>$WHY</string>
<key>CFBundleDocumentTypes</key><array>$(docs)</array>$EXTRA
</dict></plist>
X
plutil -lint "$APP/Contents/Info.plist" >/dev/null
# Build paths carry the user name: blank it, keeping the length.
U=$(whoami); X=$(printf '%*s' ${#U} '' | tr ' ' x); { grep -rlaF "/Users/$U" "$APP" || true; } | while read -r f; do LC_ALL=C perl -pi -e "s{/Users/\Q$U\E}{/Users/$X}g" "$f"; done
xattr -cr "$APP"; { find "$APP/Contents/MacOS" -type f ! -name "$EXE" -print0; find "$APP/Contents" -type f \( -name '*.dylib' -o -perm +111 \) ! -path '*/Contents/MacOS/*' -print0; } | xargs -0 -n 40 codesign --force --sign - --timestamp=none 2>/dev/null || true
codesign --force --sign - --timestamp=none "$APP" 2>&1 | grep -v "replacing existing" || true; declare -F signed >/dev/null && signed "$APP"; codesign --verify --deep --strict "$APP"; python3 no-email.py "$APP"
if [ -z "${NODMG:-}" ]; then mkdir "$W/d"; ditto "$APP" "$W/d/$N.app"; ln -s /Applications "$W/d/Applications"; rm -f "dist/$EXE-$V-mac.dmg"; hdiutil create -quiet -volname "$N $V" -srcfolder "$W/d" -fs HFS+ -format UDZO -ov "dist/$EXE-$V-mac.dmg"; fi
du -sh "$APP" | cut -f1 | sed "s/^/$N $V: /"
