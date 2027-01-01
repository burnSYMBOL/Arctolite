CAT=public.app-category.navigation
EXTS="Places:geojson,gpx,kml,kmz"
EXTRA="<key>CFBundleURLTypes</key><array><dict><key>CFBundleURLName</key><string>Place on a map</string><key>CFBundleTypeRole</key><string>Viewer</string><key>CFBundleURLSchemes</key><array><string>geo</string><string>arctolite-maps</string></array></dict></array>
<key>NSLocationUsageDescription</key><string>To show where you are when you press My location, and to start directions there.</string>
<key>NSLocationWhenInUseUsageDescription</key><string>To show where you are when you press My location, and to start directions there.</string>"
after() { Kit/Native/build.sh "$1/Frameworks" || exit 1; }
