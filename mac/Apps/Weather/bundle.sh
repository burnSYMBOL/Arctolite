CAT=public.app-category.weather
# What macOS says when it asks for the location: only after a click on "Use My Location".
WHERE="To show the weather where you are. Arctolite Weather only asks when you click Use My Location, and sends no more than a place rounded to about a kilometre to the weather service."
EXTRA="<key>NSLocationUsageDescription</key><string>$WHERE</string><key>NSLocationWhenInUseUsageDescription</key><string>$WHERE</string>"
# The radar map is a web page.
after() { Kit/Native/build.sh "$1/Frameworks"; cp Apps/Weather/leaflet/LICENSE.txt "$1/Resources/Leaflet-LICENSE.txt"; }
