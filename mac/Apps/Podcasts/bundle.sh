CAT=public.app-category.entertainment
EXTS="Podcast-Subscriptions:opml"
ROLE=Viewer
# Many podcasts are still served over plain http: macOS' player may load those too (only sound; the app's own requests don't go through this).
EXTRA="<key>NSAppTransportSecurity</key><dict><key>NSAllowsArbitraryLoadsForMedia</key><true/></dict><key>NSSpeechRecognitionUsageDescription</key><string>Podcasts writes down what is said in a downloaded episode when you click “Make a Transcript”. That happens on this Mac; nothing is sent anywhere.</string>"
