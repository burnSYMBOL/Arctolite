CAT=public.app-category.productivity
EXTS="Document:pdf,docx,pptx,xlsx,epub,txt,md,srt,vtt Picture:png,jpg,jpeg,heic,webp,gif,tiff,bmp"
# What macOS says when it asks: each only after a click on the microphone or the camera button.
EXTRA="<key>NSMicrophoneUsageDescription</key><string>To hear what you want translated. Translate only listens after you click a microphone, and what it hears stays on this Mac.</string>
<key>NSSpeechRecognitionUsageDescription</key><string>To turn speech into text to translate. That happens on this Mac: nothing you say is sent to Apple or anyone else.</string>
<key>NSCameraUsageDescription</key><string>To translate the text your camera sees. The picture stays on this Mac and isn't kept.</string><key>NSCameraUseContinuityCameraDeviceType</key><true/>
<key>NSServices</key><array><dict><key>NSMenuItem</key><dict><key>default</key><string>Translate with Arctolite</string></dict><key>NSMessage</key><string>translateText</string><key>NSPortName</key><string>Arctolite Translate</string><key>NSSendTypes</key><array><string>public.utf8-plain-text</string></array><key>NSRequiredContext</key><dict/></dict></array>"
# The translation engine runs in WebKit; speech and the camera have libraries of their own.
after() { Kit/Native/build.sh "$1/Frameworks" && Apps/AI/Native/build.sh "$1/Frameworks" || exit 1; }
