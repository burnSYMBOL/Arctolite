using System.Diagnostics;
using Arctolite.Core.Settings;
using Arctolite.Services;
using LibVLCSharp.Shared;

namespace Arctolite.UI.Player;

/// <summary>
/// "ArctolitePlayer --check film.mkv …" plays each file for a few seconds without a window or sound and prints how it went:
/// frame rate, dropped and late frames, processor use. For the packaged app (nothing trimmed away that's needed) and for
/// measuring. Nothing is saved. CHECK_SECONDS=10 plays longer.
/// </summary>
static class SelfCheck
{
    public static int Run(string[] files)
    {
        PlayerEngine.CheckArgs = ["--gain=0"]; int bad = 0, secs = int.TryParse(Environment.GetEnvironmentVariable("CHECK_SECONDS"), out var s) ? s : 5;
        var json = System.Text.Json.JsonSerializer.Serialize(new PlayerSettings { Loop = PlayerLoop.Folder, Positions = { ["x"] = new() { Ms = 5 } } }, AppHost.Json); var back = System.Text.Json.JsonSerializer.Deserialize<PlayerSettings>(json, AppHost.Json)!;
        void Say(bool ok, string what) { if (!ok) bad++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); }
        Say(back.Loop == PlayerLoop.Folder && back.Positions["x"].Ms == 5, "settings are read back");
        var more = System.Text.Json.JsonSerializer.Deserialize<PlayerMore>(System.Text.Json.JsonSerializer.Serialize(new PlayerMore { Keys = { ["mute"] = "Shift+X" }, History = { new() { Path = "x", Title = "ä" } }, WebHeight = 720, SubtitleFont = "Georgia" }, AppHost.Json), AppHost.Json)!; Say(more.Keys["mute"] == "Shift+X" && more.History[0].Title == "ä" && more.WebHeight == 720 && more.SubtitleFont == "Georgia", "keys and history too");
        Say(Ytdlp.Read("""{"title":"T","requested_formats":[{"url":"https://a.example/v","vcodec":"avc1"},{"url":"https://a.example/s","vcodec":"none"}]}""") is { Title: "T", Sound: "https://a.example/s", AudioOnly: false }, "what yt-dlp says is understood");
        var t = Stopwatch.StartNew(); var vlc = PlayerEngine.GetAsync().GetAwaiter().GetResult(); Say(true, $"the engine started in {t.ElapsedMilliseconds} ms (VLC {vlc.Version})");
        Say(Secrets.Get("arctolite.no-such-entry") == "", "the Keychain answers");
        foreach (var f in files)
        {
            using var screen = new VideoScreen(view: true); using var m = new Media(vlc, Path.GetFullPath(f), FromType.FromPath); using var p = new MediaPlayer(vlc) { NsObject = screen.Handle }; p.Play(m); Thread.Sleep(1500);
            var me = Process.GetCurrentProcess(); var cpu = me.TotalProcessorTime; var a = screen.Facts; int lost = m.Statistics.LostPictures; t.Restart(); Thread.Sleep(secs * 1000); me.Refresh(); double e = t.Elapsed.TotalSeconds; var b = screen.Facts; double fps = (b.Frames - a.Frames) / e, use = (me.TotalProcessorTime - cpu).TotalSeconds / e * 100;
            bool song = PlayerEngine.IsAudio(f); Say(song ? p.Time > 1000 : p.Fps < 1 || fps > p.Fps * 0.96, $"{Path.GetFileName(f)}: {fps:0.0} of {p.Fps:0.##} frames a second, {b.Width}x{b.Height}{(b.Hdr != 0 ? " HDR" : "")}, {(b.Hardware != 0 ? "media engine" : "software")}, lost {m.Statistics.LostPictures - lost}, late {b.Late - a.Late} (worst {b.Worst:0.0} ms), processor {use:0.0}% of one core, {me.WorkingSet64 >> 20} MB");
            p.SetPause(true); Thread.Sleep(500); me.Refresh(); cpu = me.TotalProcessorTime; Thread.Sleep(2000); me.Refresh(); Console.WriteLine($"     paused: {(me.TotalProcessorTime - cpu).TotalSeconds / 2 * 100:0.00}% of one core"); p.Stop();
        }
        Console.Out.Flush(); return bad == 0 ? 0 : 1;
    }
}
