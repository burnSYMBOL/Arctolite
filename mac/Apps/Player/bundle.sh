CAT=public.app-category.video
# What Finder offers the player for (the same kinds as on Windows, without the ones programmers use too: .ts, .mod, .it…).
EXTS="Video:mp4,m4v,mkv,webm,avi,mov,wmv,flv,f4v,mpg,mpeg,m2v,m2ts,mts,vob,3gp,3g2,ogv,rm,rmvb,divx,xvid,asf,hevc,h264,h265,mxf,y4m,dv,mjpeg,amv,nsv,wtv,dvr-ms Audio:mp3,mp2,mp1,mpa,flac,wav,w64,m4a,m4b,m4r,aac,adts,ogg,oga,opus,spx,wma,alac,aif,aiff,aifc,ape,mka,wv,ac3,eac3,dts,thd,mlp,mpc,tta,tak,amr,awb,3ga,caf,voc,ra,dsf,dff,shn,ofr,xm,s3m,mtm,669,umx,vqf,weba Playlist:m3u,m3u8"
EXTRA='<key>NSLocalNetworkUsageDescription</key><string>Finds TVs and Chromecasts to play a video on, when you click Cast.</string><key>NSBonjourServices</key><array><string>_googlecast._tcp</string></array><key>NSSupportsAutomaticGraphicsSwitching</key><true/>'
# VLC and the player's own picture module, with VLC's licence.
after() { ditto "Apps/$P/obj/vlc/lib" "$1/Resources/vlc/lib"; ditto "Apps/$P/obj/vlc/plugins" "$1/Resources/vlc/plugins"; rm -f "$1/Resources/vlc/plugins/plugins.dat"; cp "Apps/$P/Resources/"*.txt "$1/Resources/vlc/"; }
# Once everything is signed (a changed file would make it stale): VLC's list of its modules, so the player starts at once.
signed() { "Apps/$P/obj/vlc/warm" "$1/Contents/Resources/vlc" && [ -s "$1/Contents/Resources/vlc/plugins/plugins.dat" ] && codesign --force --sign - --timestamp=none "$1" 2>/dev/null; }
