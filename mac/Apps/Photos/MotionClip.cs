using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Platform;
using Arctolite.Services;
using static Arctolite.Services.Mac;

namespace Arctolite.UI.Photos;

/// <summary>
/// Plays a Live Photo's few seconds inside the app: the pictures come from AVFoundation's reader in step with the clock,
/// the sound from an AVPlayer. Everything stops and is let go at the end or on Dispose.
/// </summary>
public sealed unsafe partial class MotionClip : IDisposable
{
    const string CM = "/System/Library/Frameworks/CoreMedia.framework/CoreMedia", CV = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo";
    [LibraryImport(CM)] private static partial nint CMSampleBufferGetImageBuffer(nint b);
    [LibraryImport(CM)] private static partial Imaging.CMTime CMSampleBufferGetPresentationTimeStamp(nint b);
    [LibraryImport(CV)] private static partial int CVPixelBufferLockBaseAddress(nint b, ulong flags);
    [LibraryImport(CV)] private static partial int CVPixelBufferUnlockBaseAddress(nint b, ulong flags);
    [LibraryImport(CV)] private static partial nint CVPixelBufferGetBaseAddress(nint b);
    [LibraryImport(CV)] private static partial nint CVPixelBufferGetBytesPerRow(nint b);
    [LibraryImport(CV)] private static partial nint CVPixelBufferGetWidth(nint b);
    [LibraryImport(CV)] private static partial nint CVPixelBufferGetHeight(nint b);
    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] private static partial void CFRelease(nint o);
    struct Turn { public double A, B, C, D, X, Y; }
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial Turn SendTurn(nint o, nint s);

    readonly CancellationTokenSource _stop = new(); nint _sound;
    /// <summary>A picture to show now (the receiver owns it), on the UI thread.</summary>
    public required Action<Bitmap> Frame { get; init; }
    /// <summary>The end; false when the Mac can't play this video. UI thread; not after Dispose.</summary>
    public required Action<bool> Ended { get; init; }

    public void Play(string path, bool sound)
    {
        var ct = _stop.Token;
        if (sound && !Quiet) Pool(() => { Load("AVFoundation"); _sound = Send(Send(C("AVPlayer"), S("alloc")), S("initWithURL:"), Send(C("NSURL"), S("fileURLWithPath:"), Str(path))); return 0; });
        Task.Factory.StartNew(() =>
        {
            int n = 0; try { n = Read(path, ct); } catch (Exception e) when (e is IOException or OutOfMemoryException) { Log.Info("Live Photo: " + e.GetType().Name); }
            Dispatcher.UIThread.Post(() => { if (!ct.IsCancellationRequested) Ended(n > 0); });
        }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    int Read(string path, CancellationToken ct) => Pool(() =>
    {
        Load("AVFoundation"); var asset = Send(C("AVURLAsset"), S("URLAssetWithURL:options:"), Send(C("NSURL"), S("fileURLWithPath:"), Str(path)), 0); var track = Each(Send(asset, S("tracksWithMediaType:"), Str("vide"))).FirstOrDefault(); if (track == 0) return 0;
        var t = SendTurn(track, S("preferredTransform")); int turns = t.B > 0.5 ? 1 : t.A < -0.5 ? 2 : t.B < -0.5 ? 3 : 0; nint err = 0; var reader = Send(Send(C("AVAssetReader"), S("alloc")), S("initWithAsset:error:"), asset, (nint)(&err)); if (reader == 0) return 0; int n = 0;
        try
        {
            var bgra = Send(C("NSDictionary"), S("dictionaryWithObject:forKey:"), Send(C("NSNumber"), S("numberWithInt:"), 0x42475241), Str("PixelFormatType")); var output = Send(C("AVAssetReaderTrackOutput"), S("assetReaderTrackOutputWithTrack:outputSettings:"), track, bgra);
            Send(output, S("setAlwaysCopiesSampleData:"), 0); if ((byte)Send(reader, S("canAddOutput:"), output) == 0) return 0; Send(reader, S("addOutput:"), output); if ((byte)Send(reader, S("startReading")) == 0) return 0; var clock = new Stopwatch(); double first = 0;
            while (!ct.IsCancellationRequested)
            {
                var b = Send(output, S("copyNextSampleBuffer")); if (b == 0) break;
                try
                {
                    var img = CMSampleBufferGetImageBuffer(b); if (img == 0) continue; double at = CMSampleBufferGetPresentationTimeStamp(b).Seconds; if (n == 0) { first = at; clock.Start(); if (_sound != 0) Dispatcher.UIThread.Post(() => { if (_sound != 0) Send(_sound, S("play")); }); }
                    double early = at - first - clock.Elapsed.TotalSeconds; if (early < -0.1 && n > 0) { n++; continue; } if (early > 0.002) ct.WaitHandle.WaitOne((int)(early * 1000)); if (ct.IsCancellationRequested) break;
                    CVPixelBufferLockBaseAddress(img, 1); Bitmap pic; try { pic = Picture((uint*)CVPixelBufferGetBaseAddress(img), (int)CVPixelBufferGetWidth(img), (int)CVPixelBufferGetHeight(img), (int)CVPixelBufferGetBytesPerRow(img), turns); } finally { CVPixelBufferUnlockBaseAddress(img, 1); }
                    n++; Dispatcher.UIThread.Post(() => { if (ct.IsCancellationRequested) pic.Dispose(); else Frame(pic); });
                }
                finally { CFRelease(b); }
            }
            return n;
        }
        finally { Send(reader, S("cancelReading")); Send(reader, S("release")); }
    });

    static Bitmap Picture(uint* src, int w, int h, int stride, int turns)
    {
        if (turns == 0) return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, (nint)src, new PixelSize(w, h), new Vector(96, 96), stride);
        int row = stride / 4, ow = turns == 2 ? w : h, oh = turns == 2 ? h : w; var m = (uint*)NativeMemory.Alloc((nuint)(ow * oh), 4);
        try
        {
            for (int y = 0; y < oh; y++) { uint* to = m + y * ow; if (turns == 1) for (int x = 0; x < ow; x++) to[x] = src[(h - 1 - x) * row + y]; else if (turns == 2) for (int x = 0; x < ow; x++) to[x] = src[(h - 1 - y) * row + w - 1 - x]; else for (int x = 0; x < ow; x++) to[x] = src[x * row + w - 1 - y]; }
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, (nint)m, new PixelSize(ow, oh), new Vector(96, 96), ow * 4);
        }
        finally { NativeMemory.Free(m); }
    }

    public void Dispose() { _stop.Cancel(); var s = _sound; _sound = 0; if (s != 0) Pool(() => { Send(s, S("pause")); Send(s, S("release")); return 0; }); }
}
