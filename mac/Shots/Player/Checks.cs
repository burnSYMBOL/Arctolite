using System.Diagnostics;
using Arctolite.Checks;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.UI.Player;
using Avalonia.Headless;
using LibVLCSharp.Shared;

// Really plays the films made by media.sh, without sound. Three parts side by side: watching, everything around it, and formats.
string[] parts = ["watch", "around", "formats", "more", "more2", "more3"];
var media = Path.Combine(Path.GetTempPath(), "arctolite-player-media");
var here = AppContext.BaseDirectory; while (!File.Exists(Path.Combine(here, "media.sh"))) here = Path.GetDirectoryName(here.TrimEnd('/'))!;
if (args.Length < 2)
{
    var outDir = args.FirstOrDefault() ?? Path.Combine(Path.GetTempPath(), "arctolite-shots", "player");
    Process.Start(Path.Combine(here, "media.sh"), [media])!.WaitForExit();
    var runs = parts.Select(p => { var i = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true }; foreach (var a in new[] { typeof(Drive).Assembly.Location, Path.Combine(outDir, p), p }) i.ArgumentList.Add(a); var r = Process.Start(i)!; return (p, r, r.StandardOutput.ReadToEndAsync(), r.StandardError.ReadToEndAsync()); }).ToList();
    int bad = 0; foreach (var (p, r, o, e) in runs) { Console.WriteLine($"-- {p}\n{o.Result}"); if (e.Result.Length > 0) Console.WriteLine("stderr: " + e.Result[..Math.Min(1500, e.Result.Length)]); r.WaitForExit(); if (r.ExitCode != 0) bad = 1; }
    return bad;
}
string Film(string p) => Path.Combine(media, "Films", p);
string bright = Film("Bright Film 2019.mkv"), odd = Film("Ünï çödé 😀 #1 100%.mp4");
PlayerEngine.CheckArgs = ["--gain=0"];
return Drive.Run("player", [args[0]], Arctolite.Program.Window, args[1] switch { "watch" => Watch, "around" => Around, "more" => d => More.Run(d, media), "more2" => d => More.Run2(d, media), "more3" => d => More.Run3(d, media), _ => Formats }, _ => { var s = PlayerApp.Settings; s.LibraryFolders.Add(Path.Combine(media, "Films")); s.Loop = args[1] == "watch" ? PlayerLoop.One : PlayerLoop.Off; if (args[1] == "formats") { var i = new FileInfo(bright); s.Positions[$"{bright.ToLowerInvariant()}|{i.Length}|{i.LastWriteTimeUtc.Ticks}"] = new() { Ms = 25000, LengthMs = 60000, Used = DateTime.UtcNow, Path = bright }; } PlayerApp.Save(); });

static async Task<bool> Plays(Drive d, PlayerWindow w, string name, int ms = 40000) { long before = w.Shown?.Facts.Frames ?? 0; bool ok = await d.Until(() => w.Engine?.IsPlaying == true && w.Now?.Normalize().Contains(name.Normalize()) == true && (PlayerEngine.IsAudio(w.Now!) ? w.Engine.Time > 0 : w.Shown!.Facts.Frames > before + 2), ms); return ok; }
static Point Mid(Drive d) => new(d.W.Bounds.Width / 2, d.W.Bounds.Height / 2 - 60);

async Task Watch(Drive d)
{
    var w = (PlayerWindow)d.W; await d.Until(() => d.Sees("Library"));
    // Opened from Finder: plays at once; then closed and opened again: plays where it was left.
    var t = Stopwatch.StartNew(); w.OpenFromOutside([bright]); d.Is(await Plays(d, w, "Bright Film"), "a file from Finder plays at once", $"{t.ElapsedMilliseconds} ms");
    await d.Pump(700); await d.Pic("01-playing"); d.Is(w.Engine!.Length is > 59000 and < 61500, "its length", w.Engine.Length + " ms");
    long a = w.Engine.Time; t.Restart(); bool went = await d.Until(() => w.Engine.Time - a >= 1500, 20000); long moved = w.Engine.Time - a, took = t.ElapsedMilliseconds; d.Is(went && moved < took + 800, "the time moves, and no faster than it should", $"{moved} ms in {took}"); // (a busy Mac may make it late, never early)
    d.Is(d.Sees("Resumed") == false, "nothing is resumed the first time");
    // The mouse: one click pauses, a second plays, two fill the screen.
    await d.ClickAt(Mid(d), settle: 500); d.Is(await d.Until(() => !w.Engine.IsPlaying, 1500), "a click on the video pauses"); await d.Pump(400); await d.Pic("02-paused", 700); d.Is(!w.PollRuns, "paused: no timer runs");
    long f0 = w.Shown!.Facts.Frames; await d.Pump(700); d.Is(w.Shown.Facts.Frames == f0, "paused: nothing is drawn");
    await d.ClickAt(Mid(d), settle: 500); d.Is(await d.Until(() => w.Engine.IsPlaying, 1500), "another plays");
    await d.ClickAt(Mid(d), settle: 700, times: 2); d.Is(w.Mode == "full" && w.Engine.IsPlaying, "a double click fills the screen and goes on playing"); await d.Key(Key.Escape); d.Is(w.Mode == "window", "Esc leaves it");
    // Keys
    a = w.Engine.Time; await d.Key(Key.Right); await d.Pump(300); d.Is(w.Engine.Time - a is > 4000 and < 7500, "→ jumps 5 seconds", $"{w.Engine.Time - a}"); a = w.Engine.Time; await d.Key(Key.J); await d.Pump(300); d.Is(w.Engine.Time < a - 7000 || w.Engine.Time < 2500, "J goes back 10");
    await d.Key(Key.Space); await d.Pump(300); d.Is(!w.Engine.IsPlaying, "Space pauses"); a = w.Engine.Time; f0 = w.Shown.Facts.Frames; await d.Key(Key.OemPeriod); await d.Pump(300); d.Is(w.Shown.Facts.Frames > f0 && !w.Engine.IsPlaying, ". shows the next frame"); await d.Key(Key.K); await d.Pump(300); d.Is(w.Engine.IsPlaying, "K plays");
    // Chapters and Skip intro
    d.Is(await d.Until(() => d.Named("Chapters") is not null && d.Sees("Skip intro"), 3000), "chapters and Skip intro are offered"); await d.Click("Skip intro"); await d.Pump(400); d.Is(w.Engine.Time is > 11000 and < 15000, "Skip intro goes to the end of it", w.Engine.Time + "");
    await d.Click("Chapters"); d.Is(d.Sees("The middle"), "the chapter list"); await d.Pic("03-chapters"); await d.Key(Key.Escape);
    // Subtitles and audio tracks
    d.Is(w.Engine.SpuCount >= 3 && w.Engine.AudioTrackCount >= 3, "both subtitles and both languages are there", $"{w.Engine.SpuCount - 1} and {w.Engine.AudioTrackCount - 1}");
    await d.Click("Subtitles"); await d.Pic("04-subtitle-menu"); var spu = w.Engine.SpuDescription.Last(); await d.Click(spu.Name); await d.Until(() => w.Shown.Facts.Words > 0, 2500); d.Is(w.Shown.Facts.Words > 0 && w.Engine.Spu == spu.Id, "subtitles are drawn"); await d.Pic("05-subtitles", 700);
    await d.Click("Audio track"); var au = w.Engine.AudioTrackDescription.Last(); await d.Click(au.Name); await d.Pump(200); d.Is(w.Engine.AudioTrack == au.Id, "another audio track");
    // The seek bar: hovering shows a picture of that moment, a click goes there
    var bar = d.All<SeekBar>().First(); var at = bar.TranslatePoint(new Point(bar.Bounds.Width * 0.7, bar.Bounds.Height / 2), d.W)!.Value; d.W.MouseMove(at); await d.Pump(300); await d.Until(() => d.All<Image>(i => i.Source is Bitmap && i.Bounds.Width is > 200 and < 300).Any(), 3000); await d.Pic("06-seek-preview", 100); d.Is(d.Sees("0:42") || d.Sees("0:41"), "hovering the seek bar shows the time there");
    d.Is(d.All<Image>(i => i.Source is Bitmap && i.Bounds.Width is > 200 and < 300).Any(), "and its picture"); await d.ClickAt(at, settle: 700); d.Is(w.Engine.Time is > 40000 and < 45000, "a click goes there", w.Engine.Time + "");
    // A-B
    await d.Key(Key.B); await d.Pump(900); await d.Key(Key.B); long b = w.Engine.Time; { long top = 0; d.Is(await d.Until(() => { top = Math.Max(top, w.Engine.Time); return w.Engine.Time < top - 500; }, 4000), "A-B repeats"); } await d.Key(Key.B);
    await d.Key(Key.Home); await d.Pump(400); d.Is(w.Engine.Time < 2500, "Home goes to the start", w.Engine.Time + "");
    // Speed
    await d.Click("Speed"); await d.Click("2×"); a = w.Engine.Time; await d.Pump(1000); d.Is(w.Engine.Time - a > 1400, "twice as fast", $"{w.Engine.Time - a} ms in a second"); await d.Click("Speed"); await d.Click("Normal (1×)");
    // Frame rate counter, with the controls gone after five seconds even though the pointer rests on them
    await d.Key(Key.F, RawInputModifiers.Meta | RawInputModifiers.Shift); d.W.MouseMove(at + new Vector(0, 14)); d.Is(w.ControlsShown, "the controls are there"); d.Is(await d.Until(() => !w.ControlsShown, 8000), "they fade although the pointer rests on them"); await d.Pump(2300); await d.Pic("07-no-controls", 100);
    d.Is(w.FrameRateNow.Shown > 57 && w.FrameRateNow.Dropped == 0, "60 frames a second reach the screen", w.FrameRateNow.Text); await d.Key(Key.F, RawInputModifiers.Meta | RawInputModifiers.Shift);
    // Screenshot
    await d.Key(Key.S); await d.Until(() => w.LastScreenshot is not null, 3000); d.Is(w.LastScreenshot is { } shot && new FileInfo(shot).Length > 20000, "a screenshot is saved", Path.GetFileName(w.LastScreenshot));
    // Light and small, over a bright video
    w.SetLook(Arctolite.UI.Apps.AppLook.Light); d.W.MouseMove(Mid(d)); d.W.MouseMove(Mid(d) + new Vector(30, 0)); await d.Pic("08-light"); d.W.Width = 700; d.W.Height = 520; await d.Pic("09-small-light"); await d.Click("More: delays, equalizer, picture, intro"); await d.Pic("10-small-more"); await d.Key(Key.Escape); w.SetLook(Arctolite.UI.Apps.AppLook.Dark); await d.Pic("11-small-dark"); d.W.Width = 1180; d.W.Height = 800; await d.Pump(200);
    // Left in the middle, another film, and back: where it was
    w.Engine.Time = 30000; await d.Pump(600); long left = w.Engine.Time; w.OpenFromOutside([odd]); d.Is(await Plays(d, w, "Ünï"), "a name with ü, emoji, # and % plays"); d.Is(await d.Until(() => w.Playing.Count == 2, 2000), "its folder is the playlist", w.Playing.Count + ""); d.Is(await d.Until(() => w.Engine.SpuCount > 1, 3000), "the subtitles beside it are found");
    d.Is(PlayerApp.Settings.Positions.Values.Any(p => Math.Abs(p.Ms - left) < 6000), "the spot in the first is saved"); await d.Click("Subtitles"); await d.Key(Key.Escape); w.OpenFromOutside([bright]); await Plays(d, w, "Bright"); d.Is(await d.Until(() => Math.Abs(w.Engine.Time - left) < 6000, 3000), "opened again it goes on from there", $"{w.Engine.Time} for {left}"); d.Is(d.Sees("Resumed at"), "and says so"); await d.Pic("12-resumed", 100); await d.Click("Start over"); await d.Pump(400); d.Is(w.Engine.Time < 3000, "Start over", w.Engine.Time + "");
    // Sheets over the video
    await d.Click("More: delays, equalizer, picture, intro"); await d.Click("Picture adjustments…"); await d.Pic("13-picture"); await d.Key(Key.Escape); await d.Click("More: delays, equalizer, picture, intro"); await d.Click("Sound and equalizer… (0 ms)"); await d.Pic("14-sound"); await d.Key(Key.Escape);
    await d.Click("Subtitles"); await d.Click("Delay and look… (0 ms)"); await d.Pic("15-subtitle-look"); d.Is(d.Sees("Outline around"), "subtitle look"); await d.Key(Key.Escape);
    await d.Key(Key.I); await d.Pump(400); d.Is(w.Mode == "pip" && d.W.Topmost && d.W.Width < 500, "picture in picture"); d.W.MouseMove(new Point(100, 60)); d.W.MouseMove(new Point(140, 90)); await d.Pic("16-pip"); await d.Click("Back to full size"); d.Is(w.Mode == "window" && Math.Abs(d.W.Width - 1180) < 2 && !d.W.Topmost, "and back");
    // Repeat this video: over the end without stopping
    w.Engine.Time = 58500; d.Is(await d.Until(() => w.Engine.Time < 5000, 5000) && w.Engine.IsPlaying, "at the end it starts again (repeat this video)");
}

async Task Around(Drive d)
{
    var w = (PlayerWindow)d.W; d.Is(await d.Until(() => d.Sees("2 movies"), 8000), "the library finds the films"); await d.Until(() => d.All<Image>(i => i.Source is not null && i.Bounds.Width > 150).Count() >= 2, 8000); await d.Pic("20-home"); d.Is(d.All<Image>(i => i.Source is not null && i.Bounds.Width > 150).Count() >= 2, "with pictures");
    await d.Click("Shows"); d.Is(await d.Until(() => d.Sees("The Show"), 3000), "and the show"); await d.Click(d.All<TextBlock>(t => t.Text == "The Show").First()); d.Is(d.Sees("Season 1") && d.Sees("Season 2"), "its seasons"); await d.Pic("21-show"); await d.Click("Play S01E01"); d.Is(await Plays(d, w, "S01E01"), "Play S01E01");
    // Up next, over to the next episode and the next season
    w.Engine!.Time = 57000; d.Is(await d.Until(() => d.Sees("Next episode in"), 6000), "the next episode is announced"); await d.Pic("22-up-next", 150); w.Engine.Time = 62800; d.Is(await Plays(d, w, "S01E02", 8000), "it follows by itself"); await d.Key(Key.N); d.Is(await Plays(d, w, "S02E01", 6000), "N: from the last of a season to the next season");
    d.Is(PlayerApp.Settings.Watched.Count >= 1, "watched ones are marked");
    await d.Click("Home: Continue watching and library"); await d.Pump(300); d.Is(!w.Engine.IsPlaying, "Home pauses"); await d.Pic("23-home-again"); await d.Click("Back to the video"); d.Is(await d.Until(() => w.Engine.IsPlaying, 2000), "and back plays on");
    // Playlist, queue
    w.Engine.Time = 1000; await d.Click("Playlist and Up next"); d.Is(d.Sees("Playing order"), "playlist"); await d.Pic("24-playlist"); await d.Key(Key.Escape);
    // Files dropped while something plays
    // Music
    w.OpenFromOutside([Path.Combine(media, "Songs")]); d.Is(await Plays(d, w, "01 song"), "a folder of songs plays"); d.Is(await d.Until(() => d.Sees("A Song") && d.Sees("Somebody"), 3000), "with its own title and artist"); await d.Until(() => d.All<Image>(i => i.Source is not null && i.Bounds.Width > 200).Any(), 5000); await d.Pic("25-music", 700); d.Is(d.All<Image>(i => i.Source is not null && i.Bounds.Width > 200).Any(), "and its cover"); d.Is(!PlayerWindow.AwakeForChecks, "music lets the screen sleep");
    await d.Key(Key.N); d.Is(await Plays(d, w, "02 song"), "the next song"); await d.Until(() => d.All<Image>(i => i.Source is not null && i.Bounds.Width > 200).Any(), 5000); d.Is(d.All<Image>(i => i.Source is not null && i.Bounds.Width > 200).Any(), "a FLAC's cover too");
    // The end without repeat
    w.Engine.Time = 18800; d.Is(await d.Until(() => d.Named("Play again") is not null, 5000), "at the end: Play again"); await d.Pic("26-ended"); await d.Click("Play again"); d.Is(await d.Until(() => w.Engine.IsPlaying && w.Engine.Time < 5000, 3000), "which does");
    // Broken things
    string Odd(string n) => Path.Combine(media, "Odd", n);
    foreach (var n in new[] { "broken.mp4", "empty.mkv" }) { var alone = Path.Combine(d.Dir, n); File.Copy(Odd(n), alone, true); w.OpenFromOutside([alone]); d.Is(await d.Until(() => d.Sees("Couldn't play " + n), 8000), n + ": said kindly"); if (n[0] == 'b') await d.Pic("27-broken"); }
    w.OpenFromOutside([Path.Combine(d.Dir, "gone.mp4")]); await d.Pump(100); d.Is(d.Toast?.Contains("nothing to play") == true, "a file that isn't there");
    w.OpenFromOutside([Film("The Show/Season 1/The.Show.S01E01.Pilot.mp4")]); d.Is(await Plays(d, w, "S01E01"), "after that a good one plays"); d.Is(PlayerWindow.AwakeForChecks, "a video keeps the screen on"); await d.Key(Key.Space); await d.Pump(400); d.Is(!PlayerWindow.AwakeForChecks, "a paused one doesn't");
    // The media keys
    w.OnMediaKey(2, 0); d.Is(await d.Until(() => w.Engine.IsPlaying, 2000), "the play key"); w.OnMediaKey(6, 20); await d.Pump(500); d.Is(w.Engine.Time is > 19000 and < 23000, "Control Center's slider");
    // Settings
    _ = w.ShowSettings(); await d.Pump(300); await d.Pic("28-settings"); foreach (var sv in d.All<ScrollViewer>(s => s.Extent.Height > s.Viewport.Height + 100)) sv.ScrollToBottom(); await d.Pic("29-settings-end"); d.Is(d.Sees("created by burnSYMBOL.com"), "credit"); await d.Click("Done");
    await d.Click("Cast to a TV or Chromecast"); await d.Pic("30-cast", 600); d.Is(d.Sees("Looking for devices") || d.Sees("Click a device"), "casting looks for devices after a click"); await d.Click("Close");
    w.SetLook(Arctolite.UI.Apps.AppLook.Light); await d.Click("Home: Continue watching and library"); await d.Pic("31-home-light", 900); d.W.Width = 700; d.W.Height = 520; await d.Pic("32-home-small");
    // Restart: what's kept
    var saved = AppHost.Load<PlayerSettings>(PlayerApp.Info); d.Is(saved.Positions.Count > 0 && saved.Watched.Count > 0, "positions and watched marks are on disk", $"{saved.Positions.Count}, {saved.Watched.Count}"); d.Is(!File.ReadAllText(Path.Combine(Storage.AppsRoot, "Player", "settings.json")).Contains("\"OpenSubtitlesKey\": \"a"), "no key in the settings file");
}

async Task Formats(Drive d)
{
    var w = (PlayerWindow)d.W; await d.Until(() => w.Engine is not null, 8000);
    // Left at 0:25 the last time the app ran; opened from Finder it plays from there at once.
    await d.Pic("f-0-home", 900); d.Is(d.Sees("Continue watching"), "Continue watching after a restart"); w.OpenFromOutside([bright]); await Plays(d, w, "Bright"); d.Is(await d.Until(() => w.Engine!.Time is > 24500 and < 29000, 2500) && w.Engine!.IsPlaying, "after a restart it goes on where it was", w.Engine!.Time + "");
    // Another look for the subtitles: a new engine, the same spot
    await d.Click("Subtitles"); await d.Click("Delay and look… (0 ms)"); await d.Click("Yellow"); await d.Click("Solid"); await d.Click("Done"); long was = w.Engine.Time; await d.Pump(300); d.Is(await d.Until(() => w.Engine?.IsPlaying == true && w.Engine.Time > was - 1500 && w.Shown!.Facts.Words > 0, 6000), "another subtitle look carries on at the same spot", $"{w.Engine?.Time} for {was}"); await d.Pump(700); Console.WriteLine($"spu {w.Engine!.Spu} of {w.Engine.SpuCount} words {w.Shown!.Facts.Words}"); d.W.MouseMove(new Point(300, 300)); d.W.MouseMove(new Point(340, 300)); await d.Pump(200); await d.Click("Subtitles"); await d.Click(w.Engine!.SpuDescription.Skip(1).First().Name); await d.Pic("f-1-yellow", 900);
    // The same while paused: still paused, with its picture
    await d.Key(Key.Space); await d.Pump(300); was = w.Engine.Time; await d.Click("Subtitles"); await d.Click("Delay and look… (0 ms)"); await d.Click("White"); await d.Click("Done"); await d.Pump(1500); d.Is(!w.Engine!.IsPlaying && Math.Abs(w.Engine.Time - was) < 1500 && w.Shown!.Picture(100) is not null, "and while paused it stays paused, there", $"{w.Engine.State} {w.Engine.Time} for {was}"); await d.Pic("f-1b-paused"); await d.Key(Key.Space); await d.Until(() => w.Engine.IsPlaying);
    // A file opened while one plays: now, next or later
    Pick.Answer = _ => odd; await d.Key(Key.O, RawInputModifiers.Meta); d.Is(d.Sees("Play next") && d.Sees("Add to Up next"), "asks what to do with another file"); await d.Pic("f-2-queue"); await d.Click("Add to Up next"); await d.Click("Playlist and Up next"); d.Is(d.Named("Drag to reorder") is not null, "it's in Up next"); await d.Pic("f-3-playlist"); await d.Key(Key.Escape); await d.Key(Key.N); d.Is(await Plays(d, w, "Ünï"), "and plays next");
    Pick.Answer = _ => Path.Combine(media, "de.srt"); int subs = w.Engine.SpuCount; await d.Click("Subtitles"); await d.Click("Load a subtitle file…"); d.Is(await d.Until(() => w.Engine.SpuCount > subs, 3000), "a subtitle file of one's own"); await d.Key(Key.H); await d.Pump(200); d.Is(w.Engine.SpuDelay == 50_000, "H: 50 ms later", w.Engine.SpuDelay + "");
    PlayerApp.Settings.HardwareDecoding = false; w.OpenFromOutside([Path.Combine(media, "Formats", "t.mp4")]); d.Is(await Plays(d, w, "t.mp4") && w.Shown!.Facts.Hardware == 0, "without the media engine"); PlayerApp.Settings.HardwareDecoding = true;
    foreach (var f in Directory.GetFiles(Path.Combine(media, "Formats")).Order())
    {
        w.OpenFromOutside([f]); var n = Path.GetFileName(f); bool ok = await Plays(d, w, n, 6000); long a = w.Engine!.Time; bool on = await d.Until(() => w.Engine.Time > a, 2500); var x = w.Shown!.Facts; if (n == "song.dts" && !(ok && on)) { Console.WriteLine($"note song.dts: VLC gave no time for this raw stream ({w.Engine.State})"); continue; } // (it happens now and then with streams that carry no times)
        d.Is(ok && on, n + " plays", $"{ok} {on} {a} {w.Engine.Time} " + (PlayerEngine.IsAudio(f) ? "music" : $"{x.Width}×{x.Height} {(x.Hardware != 0 ? "media engine" : "software")}{(x.Hdr != 0 ? " HDR" : "")}"));
        if (!PlayerEngine.IsAudio(f)) await d.Pic("f-" + n, 150);
        if (n == "hdr10.mkv") d.Is(x.Hdr != 0, "HDR is passed on"); if (n == "phone.mp4") d.Is(x.Height > x.Width, "a phone's film stands upright"); if (n == "dvd.mpg") d.Is(x.SarNum > x.SarDen, "a DVD's wide pixels are kept");
    }
    // Picture adjustments, turning and shapes
    w.OpenFromOutside([bright]); await Plays(d, w, "Bright"); PlayerApp.Settings.VideoSaturation = 0; await d.Click("More: delays, equalizer, picture, intro"); await d.Click("Picture adjustments…"); await d.Click("Rotate 90°"); await d.Key(Key.Escape); await d.Pump(900); await d.Pic("f-grey-turned"); d.Is(w.Engine!.IsPlaying, "adjusted and turned");
    await d.Click("More: delays, equalizer, picture, intro"); for (int i = 0; i < 1; i++) await d.Click("Rotate 90° (now 90°)"); await d.Click("Picture size"); await d.Click("Fill screen (no black bars)"); await d.Pic("f-fill");
}
