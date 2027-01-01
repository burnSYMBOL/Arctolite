CAT=public.app-category.utilities
# The alarm and ring sounds are made by the app itself (Tones.cs), 28 seconds each: macOS plays them with its notifications when Clock is closed.
after() { local t="$W/tones"; mkdir -p "$t"; "$1/MacOS/ArctoliteClock" --make-sounds "$t" >/dev/null || exit 1; for f in "$t"/*.wav; do afconvert -f caff -d ima4 "$f" "$1/Resources/$(basename "${f%.wav}").caf" || exit 1; done; }
