using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.UI.Apps.News;

/// <summary>Plays the sound that comes with a story (a podcast episode) with Apple's own player, straight from its address.</summary>
sealed partial class StorySound : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Time { public long Value; public int Scale; public uint Flags; public long Epoch; public readonly double Seconds => (Flags & 1) != 0 && (Flags & 0x1C) == 0 && Scale != 0 ? Value / (double)Scale : 0; }
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial Time SendTime(nint o, nint s);
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial void SendSeek(nint o, nint s, Time t);
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial float SendFloat(nint o, nint s);
    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] private static partial int CFRunLoopRunInMode(nint mode, double seconds, byte once);

    nint _player; double _start; float _rate = 1;
    public bool Open => _player != 0;
    /// <summary>It should be playing (it may still be waiting for the first of the sound).</summary>
    public bool Playing { get; private set; }

    public void Load(string address, double at)
    {
        Dispose(); _start = at;
        Mac.Pool(() =>
        {
            Mac.Load("AVFoundation"); var url = Mac.Send(Mac.C("NSURL"), Mac.S("URLWithString:"), Mac.Str(address)); if (url == 0) return 0;
            _player = Mac.Send(Mac.Send(Mac.C("AVPlayer"), Mac.S("alloc")), Mac.S("initWithURL:"), url);
            if (MacApp.Headless) Mac.Send(_player, Mac.S("setMuted:"), 1); // the checks are silent
            return 0;
        });
    }
    nint Item => _player == 0 ? 0 : Mac.Send(_player, Mac.S("currentItem"));
    public bool Ready => Item is not 0 and var i && Mac.Send(i, Mac.S("status")) == 1;
    /// <summary>Why it can't play (null: it can, or isn't known yet).</summary>
    public string? Problem => Item is not 0 and var i && Mac.Send(i, Mac.S("status")) == 2 ? Mac.Pool(() => Mac.Send(i, Mac.S("error")) is not 0 and var e ? Mac.Text(Mac.Send(e, Mac.S("localizedDescription"))) : "It can't be played.") : null;
    public bool Waiting => Playing && _player != 0 && (Mac.Send(_player, Mac.S("timeControlStatus")) != 2 || Position == 0);
    public double Length => Item is not 0 and var i ? SendTime(i, Mac.S("duration")).Seconds : 0;
    public double Position => _player == 0 ? 0 : _start > 0 ? _start : SendTime(_player, Mac.S("currentTime")).Seconds;
    public bool Ended => Length is > 0 and var n && Position >= n - 0.3;

    public void Play() { if (_player == 0) return; Playing = true; Mac.Send(_player, Mac.S("play")); if (_rate != 1) Mac.SendF(_player, Mac.S("setRate:"), _rate); }
    public void Pause() { if (_player == 0) return; Playing = false; Mac.Send(_player, Mac.S("pause")); }
    public void Speed(float r) { _rate = r; if (Playing && _player != 0) Mac.SendF(_player, Mac.S("setRate:"), r); }
    public void Seek(double at) { if (_player == 0) return; at = Math.Max(0, Length > 0 ? Math.Min(at, Length - 0.1) : at); if (!Ready) { _start = at; return; } _start = 0; SendSeek(_player, Mac.S("seekToTime:"), new Time { Value = (long)(at * 1000), Scale = 1000, Flags = 1 }); }
    /// <summary>Called now and then while it plays: goes on where you were once the sound is there.</summary>
    public void Tick() { if (MacApp.Headless) CFRunLoopRunInMode(Mac.Str("kCFRunLoopDefaultMode"), 0.01, 0); if (_start > 0 && Ready) { var s = _start; _start = 0; Seek(s); } }
    public void Dispose() { if (_player == 0) return; Mac.Send(_player, Mac.S("pause")); Mac.Send(_player, Mac.S("release")); _player = 0; Playing = false; _start = 0; }
}
