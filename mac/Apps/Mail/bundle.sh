CAT=public.app-category.productivity
ROLE=Viewer
EXTS="Email:eml"
EXTRA='<key>CFBundleURLTypes</key><array><dict><key>CFBundleURLName</key><string>Email address</string><key>CFBundleTypeRole</key><string>Editor</string><key>CFBundleURLSchemes</key><array><string>mailto</string></array></dict></array>'
after() { Kit/Native/build.sh "$1/Frameworks"; }
