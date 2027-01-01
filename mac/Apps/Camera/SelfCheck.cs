using System.Diagnostics;
using System.Text.Json;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Camera;

/// <summary>
/// "ArctoliteCamera --check": the packaged app tries its parts without a window, the camera, the microphone or a question
/// from macOS: its settings, a photo, a video with sound and reading codes, from a picture made here.
/// </summary>
static class SelfCheck
{
    public static int Run()
    {
        int bad = 0; void Is(bool ok, string what) { if (!ok) bad++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); }
        var s = JsonSerializer.Deserialize<CameraSettings>(JsonSerializer.SerializeToUtf8Bytes(new CameraSettings { Look = AppLook.Oled, Mode = 2, Heic = true, CameraId = "ä", Timer = 3 }, AppHost.Json), AppHost.Json)!; Is(s is { Look: AppLook.Oled, Mode: 2, Heic: true, CameraId: "ä", Timer: 3 }, "settings are written and read");
        var dir = Directory.CreateTempSubdirectory("arctolite-camera").FullName; var ui = Dispatcher.UIThread; T Wait<T>(Task<T> t) { var w = Stopwatch.StartNew(); while (!t.IsCompleted && w.ElapsedMilliseconds < 15000) { ui.RunJobs(); Thread.Sleep(5); } return t.IsCompleted ? t.GetAwaiter().GetResult() : throw new TimeoutException(); }
        try
        {
            var qr = Path.Combine(dir, "code.png"); File.WriteAllBytes(qr, Mac.Pool(() => // a QR code, made by macOS
            {
                foreach (var f in new[] { "CoreImage", "AppKit" }) Mac.Load(f); var c = Mac.Send(Mac.C("CIFilter"), Mac.S("filterWithName:"), Mac.Str("CIQRCodeGenerator")); Mac.Send(c, Mac.S("setValue:forKey:"), Mac.Data("https://example.com/hello"u8.ToArray()), Mac.Str("inputMessage"));
                var rep = Mac.Send(Mac.C("NSCIImageRep"), Mac.S("imageRepWithCIImage:"), Mac.Send(c, Mac.S("outputImage"))); var small = Mac.Bytes(Mac.Send(Mac.Send(Mac.Send(Mac.C("NSBitmapImageRep"), Mac.S("alloc")), Mac.S("initWithCIImage:"), Mac.Send(rep, Mac.S("CIImage"))), Mac.S("representationUsingType:properties:"), 4, Mac.Send(Mac.C("NSDictionary"), Mac.S("dictionary"))));
                using var b = SkiaSharp.SKBitmap.Decode(small); using var big = new SkiaSharp.SKBitmap(1280, 720); using (var g = new SkiaSharp.SKCanvas(big)) { g.Clear(SkiaSharp.SKColors.White); g.DrawBitmap(b, new SkiaSharp.SKRect(700, 200, 1000, 500)); } using var data = big.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100); return data.ToArray();
            }));
            CameraEngine.StandIn = [new("test", "Test", 0, qr)]; using var e = new CameraEngine(); e.RecordingEnded += (_, secs, why) => Is(false, $"a video ended by itself after {secs:0.0} s: {why}"); Wait(e.StartAsync(CameraEngine.StandIn[0]).ContinueWith(t => { if (t.Exception is { } x) throw x; return 0; })); Is(e.Width == 1280 && e.Height == 720, "the picture arrives");
            var code = new TaskCompletionSource<SeenCode>(); e.CodeSeen += c => { if (c is not null) code.TrySetResult(c); }; e.Scan(true); var seen = Wait(code.Task); Is(seen is { Kind: "QR", Text: "https://example.com/hello" } && Math.Abs(seen.At.Center.X - 850.0 / 1280) < 0.03, "Vision reads a QR code and says where it is"); e.Scan(false);
            foreach (var x in new[] { "jpg", "heic" }) { var to = Path.Combine(dir, "a." + x); Wait(e.PhotoAsync(to, x == "heic", true)); var pic = Mac.Picture(File.ReadAllBytes(to)); Is(pic is { Length: > 1000 }, $"a photo is kept ({x}, {new FileInfo(to).Length / 1000} KB)"); }
            foreach (var id in new[] { 1, 9, 22, CameraEffects.BlurBehind }) { var t = Stopwatch.StartNew(); Is(Cam.Works(e.Handle, id, 1280), $"effect {CameraEffects.Name(id)} ({t.ElapsedMilliseconds} ms the first time)"); }
            var film = Path.Combine(dir, "v.mp4"); Wait(e.RecordAsync(film, true)); var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 2500) { ui.RunJobs(); Thread.Sleep(10); } var half = Path.Combine(dir, "crash.mp4"); File.Copy(film, half); Is(Cam.Film(half) is { Seconds: > 1 }, $"a video that's cut short by a crash can be played ({Cam.Film(half)?.Seconds:0.0} s)"); Wait(e.StopRecordingAsync()); var is_ = Cam.Film(film); Is(is_ is { Seconds: > 2, W: 1280, H: 720, Sound: > 2 }, $"a video with sound is kept ({is_})");
            var part = Path.Combine(dir, "part.mp4"); var why = Photos.Ph.Trim(film, part, 0.5, 1.5); Is(why is null && Photos.Ph.Video(part) is { Seconds: > 0.8 and < 1.4 }, "a video is trimmed" + (why is null ? "" : ": " + why));
            var dumb = Path.Combine(dir, "dumb.mp4"); Cam.cam_record(e.Handle, dumb, 2); w.Restart(); while (w.ElapsedMilliseconds < 4000) { ui.RunJobs(); Thread.Sleep(10); } Wait(e.StopRecordingAsync()); Is(Cam.Film(dumb) is { Seconds: > 3.5 }, $"a microphone that sends nothing doesn't stop the picture ({Cam.Film(dumb)?.Seconds:0.0} s)");
            Is(Cam.cam_rehearse(600, 0) == 0, "starting and stopping 600 times while the picture is moved and mirrored: nothing gets in each other's way (no camera is on)");
            Console.WriteLine($"     cameras: {Cam.List().Count}; may use: camera {Cam.cam_access(0)}, microphone {Cam.cam_access(1)} (0 not asked, 1 no, 2 yes)");
        }
        catch (Exception x) when (x is TimeoutException or IOException or CameraException or AggregateException) { Is(false, x.GetType().Name + " " + x.Message); }
        finally { Directory.Delete(dir, true); }
        return bad == 0 ? 0 : 1;
    }
}
