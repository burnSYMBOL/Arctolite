using System.Runtime.InteropServices;
using Arctolite.Services;
using static Arctolite.Services.Mac;

namespace Arctolite.UI.Apps.Music;

/// <summary>Control Center, the lock screen and the media keys, through Apple's MediaPlayer framework. Main thread. In the off-screen checks nothing is really published.</summary>
sealed class NowPlayingCenter
{
    public event Action? PlayPressed, PausePressed, TogglePressed, NextPressed, PreviousPressed; public event Action<TimeSpan>? SeekPressed;
    static NowPlayingCenter? _me; nint _info, _center, _art, _oldArt; int _version;
    string _title = "", _artist = "", _album = ""; double _length, _at; bool _playing, _any;
    /// <summary>What macOS was told last (for the checks).</summary>
    public string Said { get; private set; } = "";

    public NowPlayingCenter()
    {
        _me = this; Load("MediaPlayer"); Load("AppKit"); if (Quiet) return;
        Pool(() =>
        {
            _center = Send(C("MPNowPlayingInfoCenter"), S("defaultCenter")); var r = Send(C("MPRemoteCommandCenter"), S("sharedCommandCenter")); int n = 0;
            foreach (var c in new[] { "playCommand", "pauseCommand", "togglePlayPauseCommand", "nextTrackCommand", "previousTrackCommand", "changePlaybackPositionCommand", "stopCommand" }) Send(Send(r, S(c)), S("addTargetWithHandler:"), Native.MakeBlock(CommandAt, n++));
            return 0;
        });
    }
    [UnmanagedCallersOnly] static nint OnCommand(nint block, nint e)
    {
        var n = Native.TagOf(block); double at = n == 5 ? Native.GetD(e, S("positionTime")) : 0; if (_me is not { _any: true }) return 110; // nothing to play
        Dispatcher.UIThread.Post(() => { if (_me is not { } m) return; (n switch { 0 => m.PlayPressed, 1 or 6 => m.PausePressed, 2 => m.TogglePressed, 3 => m.NextPressed, 4 => m.PreviousPressed, _ => (Action?)null })?.Invoke(); if (n == 5) m.SeekPressed?.Invoke(TimeSpan.FromSeconds(at)); }); return 0;
    }
    static unsafe nint CommandAt => (nint)(delegate* unmanaged<nint, nint, nint>)&OnCommand;
    static unsafe nint ArtAt => (nint)(delegate* unmanaged<nint, double, double, nint>)&OnArt;
    static unsafe nint Key(string name) => *(nint*)NativeLibrary.GetExport(NativeLibrary.Load("/System/Library/Frameworks/MediaPlayer.framework/MediaPlayer"), name);

    /// <summary>A new song; its cover follows once it's read.</summary>
    public async void Track(string title, string artist, string album, string? art, byte[]? bytes = null)
    {
        int v = ++_version; _title = title; _artist = artist; _album = album; _any = true; if (_oldArt != 0) Native.Release(_oldArt); _oldArt = _art; _art = 0; Publish();
        var pic = bytes ?? (art is null ? null : await Task.Run(() => Thumbnail(art, 600, jpeg: true))); if (v != _version || pic is null) return;
        Pool(() => { var img = Send(Send(C("NSImage"), S("alloc")), S("initWithData:"), Data(pic)); if (img == 0) return 0; _art = SizeBlock(Send(C("MPMediaItemArtwork"), S("alloc")), S("initWithBoundsSize:requestHandler:"), new CGSize { W = 600, H = 600 }, Native.MakeBlock(ArtAt, Keep(img))); return 0; });
        Publish();
    }
    // macOS asks for the picture when it likes, on any thread; the last three songs' are kept.
    static readonly List<(long Id, nint Image)> Covers = new(); static long _covers;
    static long Keep(nint image) { lock (Covers) { Covers.Add((++_covers, image)); while (Covers.Count > 3) { Native.Release(Covers[0].Image); Covers.RemoveAt(0); } return _covers; } }
    [UnmanagedCallersOnly] static nint OnArt(nint block, double w, double h) { long id = Native.TagOf(block); lock (Covers) { var c = Covers.Find(x => x.Id == id); return c.Image == 0 ? 0 : Send(Send(c.Image, S("retain")), S("autorelease")); } }
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern nint SizeBlock(nint o, nint s, CGSize size, nint block);

    public void State(bool playing, TimeSpan at, TimeSpan length) { _playing = playing; _at = at.TotalSeconds; _length = length.TotalSeconds; if (_any) Publish(); }
    public void Clear() { _any = false; Said = ""; if (_center != 0) { Send(_center, S("setNowPlayingInfo:"), 0); Send(_center, S("setPlaybackState:"), 3); } }

    void Publish() => Pool(() =>
    {
        var d = Send(C("NSMutableDictionary"), S("dictionary")); void Put(string k, nint v) => Send(d, S("setObject:forKey:"), v, Key(k)); nint Num(double x) => SendD(C("NSNumber"), S("numberWithDouble:"), x);
        Put("MPMediaItemPropertyTitle", Str(_title)); if (_artist != "") Put("MPMediaItemPropertyArtist", Str(_artist)); if (_album != "") Put("MPMediaItemPropertyAlbumTitle", Str(_album)); if (_length > 0) Put("MPMediaItemPropertyPlaybackDuration", Num(_length));
        Put("MPNowPlayingInfoPropertyElapsedPlaybackTime", Num(_at)); Put("MPNowPlayingInfoPropertyPlaybackRate", Num(_playing ? 1 : 0)); Put("MPNowPlayingInfoPropertyMediaType", Send(C("NSNumber"), S("numberWithInt:"), 1)); if (_art != 0) Put("MPMediaItemPropertyArtwork", _art);
        Said = Text(Send(d, S("description"))); if (_center != 0) { Send(_center, S("setNowPlayingInfo:"), d); Send(_center, S("setPlaybackState:"), _playing ? 1 : 2); } return 0;
    });
}
