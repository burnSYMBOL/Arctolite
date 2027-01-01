CAT=public.app-category.utilities
EXTS="Web_page:html,htm,xhtml,webarchive"
EXTRA="<key>CFBundleURLTypes</key><array><dict><key>CFBundleURLName</key><string>Web address</string><key>CFBundleTypeRole</key><string>Viewer</string><key>CFBundleURLSchemes</key><array><string>http</string><string>https</string></array></dict></array>
<key>NSCameraUsageDescription</key><string>For websites you allow to use the camera, such as video calls.</string>
<key>NSMicrophoneUsageDescription</key><string>For websites you allow to use the microphone, such as video calls.</string>
<key>NSLocationUsageDescription</key><string>For websites you allow to know where you are.</string>
<key>NSLocationWhenInUseUsageDescription</key><string>For websites you allow to know where you are.</string>
<key>NSAppTransportSecurity</key><dict><key>NSAllowsArbitraryLoadsInWebContent</key><true/><key>NSAllowsLocalNetworking</key><true/></dict>"
after() { Kit/Native/build.sh "$1/Frameworks" || exit 1; [ ! -x Apps/Browser/Native/build.sh ] || Apps/Browser/Native/build.sh "$1/Frameworks" || exit 1; }
