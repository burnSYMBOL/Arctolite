CAT=public.app-category.productivity
EXTS="Document:pdf,docx,xlsx,pptx,epub,txt,md,csv,html,rtf Picture:png,jpg,jpeg,heic,webp,gif,tiff,bmp"
# "Ask Arctolite AI" from the other apps, and what macOS says when it asks for the microphone and speech recognition.
EXTRA="<key>CFBundleURLTypes</key><array><dict><key>CFBundleURLName</key><string>com.burnsymbol.arctolite.ai</string><key>CFBundleTypeRole</key><string>Viewer</string><key>CFBundleURLSchemes</key><array><string>arctolite-ai</string></array></dict></array>
<key>NSMicrophoneUsageDescription</key><string>To speak your questions. Arctolite AI only listens while you dictate or talk with it in voice chat.</string>
<key>NSSpeechRecognitionUsageDescription</key><string>To turn your spoken questions into text. That happens on this Mac: nothing you say is sent to Apple or anyone else.</string>"
# llama.cpp's own server and libraries, side by side (they look for each other in their own folder), and our speech library.
after() { mkdir -p "$1/Resources/llama"; cp -RL vendor/llama/. "$1/Resources/llama/"; chmod 755 "$1/Resources/llama/llama-server"; Apps/AI/Native/build.sh "$1/Frameworks" || exit 1; }
