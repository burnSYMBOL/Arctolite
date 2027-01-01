CAT=public.app-category.music
EXTS="Song:mp3,m4a,aac,flac,wav,aif,aiff,aifc,ogg,oga,opus,wma,ape,wv Playlist:m3u8,m3u,cue"
EXTRA="<key>NSAppleMusicUsageDescription</key><string>Arctolite Music looks for your own songs in the Music folder. It changes none unless you edit one.</string>"
# VLC's libraries, only what turns WMA, WavPack, Monkey's Audio (and, on older macOS, Ogg) into plain sound; vendor/vlc is VideoLAN's own Apple Silicon build.
after() {
  local to="$1/Resources/vlc" p; mkdir -p "$to/lib" "$to/plugins"; cp -L vendor/vlc/lib/libvlc.dylib vendor/vlc/lib/libvlccore.dylib "$to/lib/"
  for p in filesystem cache_read avcodec asf es ogg opus vorbis flac flacsys tta wav packetizer_copy packetizer_flac packetizer_mpegaudio packetizer_mpeg4audio araw audio_format float_mixer trivial_channel_mixer simple_channel_mixer ugly_resampler stream_out_transcode stream_out_standard access_output_file mux_wav; do cp "vendor/vlc/plugins/lib${p}_plugin.dylib" "$to/plugins/"; done
  cat > "$1/Resources/Licenses.txt" <<'X'
Arctolite Music for Mac is MIT licensed. It includes, unmodified and as separate libraries that can be replaced:
VLC's libraries (Contents/Resources/vlc), (c) VideoLAN and the VLC authors, LGPL 2.1 or later (some plugins GPL 2 or later); source: https://code.videolan.org/videolan/vlc
TagLib# (TagLibSharp.dll), (c) the TagLib# authors, LGPL 2.1; source: https://github.com/mono/taglib-sharp
Avalonia (MIT), SkiaSharp (MIT), .NET (MIT), Inter (SIL Open Font License 1.1)
X
}
# Once everything is signed: VLC's list of its modules (Player's way). Without it the first WMA waits about five seconds while macOS looks at each of them.
signed() {
  local w; w=$(mktemp -d); clang -O1 -o "$w/warm" Apps/Player/Display/warm.c && "$w/warm" "$1/Contents/Resources/vlc" && [ -s "$1/Contents/Resources/vlc/plugins/plugins.dat" ] || { echo "VLC's list of modules is missing" >&2; exit 1; }; rm -r "$w"
  codesign --force --sign - --timestamp=none "$1" 2>/dev/null
}
