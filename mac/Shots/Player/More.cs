using System.Diagnostics;
using System.Net;
using System.Text;
using Arctolite.Checks;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Player;
using Avalonia.Headless;
using LibVLCSharp.Shared;

/// <summary>What came with 1.2.0. Nothing goes online: links are served from this Mac, and yt-dlp is a stand-in.</summary>
static class More
{
    /// <summary>The number painted on the frame that's shown.</summary>
    static unsafe int Count(PlayerWindow w)
    {
        using var b = w.Shown!.Picture(640, subtitles: false); if (b is null) return -1; var px = new byte[b.PixelSize.Width * b.PixelSize.Height * 4]; fixed (byte* p = px) b.CopyPixels(new PixelRect(b.PixelSize), (nint)p, px.Length, b.PixelSize.Width * 4);
        int n = 0; for (int i = 0; i < 10; i++) if (px[(32 * b.PixelSize.Width + i * 64 + 32) * 4] > 190) n |= 1 << i; return n;
    }
    static string Status(PlayerWindow w) => string.Join(" | ", w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text));

    public static async Task Run(Drive d, string media)
    {
        var w = (PlayerWindow)d.W; await d.Until(() => w.Engine is not null, 8000); string M(string n) => Path.Combine(media, "More", n);
        // ── one frame back, exactly
        foreach (var f in new[] { "count30.mkv", "count24.mp4" })
        {
            w.OpenFromOutside([M(f)]); await d.Until(() => w.Engine!.IsPlaying && w.Engine.Time > 500, 6000); w.Engine!.Time = 7000; await d.Pump(900); await d.Key(Key.Space); await d.Pump(400);
            int at = Count(w); var said = new List<int>(); var t = Stopwatch.StartNew(); long worst = 0;
            for (int i = 0; i < 20; i++) { t.Restart(); await d.Key(Key.OemComma); await d.Until(() => !w.IsStepping, 5000); worst = Math.Max(worst, t.ElapsedMilliseconds); said.Add(Count(w)); }
            d.Is(said.SequenceEqual(Enumerable.Range(1, 20).Select(i => at - i)), $"{f}: twenty frames back, one by one", $"from {at}: {string.Join(" ", said)}; slowest {worst} ms");
            said.Clear(); for (int i = 0; i < 5; i++) { await d.Key(Key.OemPeriod); await d.Until(() => !w.IsStepping, 3000); said.Add(Count(w)); } for (int i = 0; i < 3; i++) { await d.Key(Key.OemComma); await d.Until(() => !w.IsStepping, 5000); said.Add(Count(w)); }
            int b = at - 20; d.Is(said.SequenceEqual([b + 1, b + 2, b + 3, b + 4, b + 5, b + 4, b + 3, b + 2]), $"{f}: forward and back again", string.Join(" ", said));
        }
        w.Engine!.Time = 0; await d.Pump(500); for (int i = 0; i < 4 && !Status(w).Contains("This is the first frame"); i++) { await d.Key(Key.OemComma); await d.Until(() => !w.IsStepping, 5000); await d.Pump(80); } d.Is(Status(w).Contains("This is the first frame") && Count(w) == 0, "At the start it says that there's nothing before", Count(w).ToString());
        await d.Key(Key.Space); await d.Until(() => w.Engine.IsPlaying, 2000); d.Is(w.Engine.IsPlaying, "After stepping it plays on");

        // ── links
        using var web = new Site(M("")); string at0 = web.At;
        await d.Key(Key.U, RawInputModifiers.Meta); await d.Pump(300); await d.Pic("1-link"); await d.Click("Open link"); d.Is(d.Sees("Type or paste an address first"), "An empty address is asked for again"); foreach (var box in d.All<TextBox>()) box.Text = "nonsense words"; await d.Click("Open link"); d.Is(d.Sees("doesn't look like a web address"), "Nonsense isn't opened");
        d.W.FocusManager?.GetFocusedElement(); foreach (var box in d.All<TextBox>().Where(b => b.IsEffectivelyVisible)) box.Text = at0 + "two.mp4"; await d.Click("Open link"); await d.Pump(300); await d.Click("Play now"); await d.Until(() => w.Engine.IsPlaying && w.Engine.Length > 20000, 8000);
        d.Is(w.Engine.IsPlaying && w.Now == at0 + "two.mp4" && Math.Abs(w.Engine.Length - 30000) < 700, "A film at an address plays", w.Engine.Length.ToString()); w.Engine.Time = 20000; await d.Until(() => w.Engine.Time > 20200, 5000); d.Is(w.Engine.Time > 20200, "One can move in it", w.Engine.Time.ToString());
        await d.Pump(200); await d.Pic("2-link-plays"); w.OpenFromOutside([at0 + "live.m3u8"]); await d.Until(() => w.Engine.IsPlaying && w.Shown!.Facts.Frames > 20 && w.Now!.EndsWith("m3u8"), 9000); d.Is(w.Engine.IsPlaying && w.Shown!.Facts.Width == 1280, "An HLS stream plays"); 
        w.OpenFromOutside([at0 + "radio.pls"]); await d.Until(() => w.Engine.IsPlaying && w.Engine.Time > 800, 12000); await d.Until(() => Status(w).Contains("Night Song"), 6000); await d.Pump(300); d.Is(Status(w).Contains("Quiet FM") && Status(w).Contains("Live"), "A radio station plays, called by its name, as live", Status(w)); d.Is(Status(w).Contains("Night Song"), "What the station says it plays is shown"); await d.Pic("3-radio");
        w.OpenFromOutside([at0 + "gone.mp4"]); await d.Until(() => Status(w).Contains("nothing at that address"), 5000); d.Is(Status(w).Contains("nothing at that address"), "A dead link says so"); w.OpenFromOutside(["http://localhost:9/x.mp4"]); await d.Until(() => Status(w).Contains("didn't answer"), 9000); d.Is(Status(w).Contains("didn't answer"), "A server that isn't there says so", Status(w));
        w.OpenFromOutside([at0 + "page"]); await d.Until(() => d.Sees("yt-dlp"), 5000); d.Is(d.Sees("brew install yt-dlp") && d.Sees("never installs anything"), "A web page without yt-dlp: what's missing and how to get it"); await d.Pump(200); await d.Pic("4-needs-tool"); await d.Click("OK");
        var tool = Path.Combine(d.Dir, "yt-dlp"); File.WriteAllText(tool, $"#!/bin/bash\nprintf '%s\\n' \"$@\" > \"$0.args\"\nif [[ \"$*\" == *broken* ]]; then echo 'ERROR: [site] abc: This video is private' >&2; exit 1; fi\necho '{{\"title\":\"A Film From A Page\",\"requested_formats\":[{{\"url\":\"{at0}silent.mp4\",\"vcodec\":\"avc1\",\"http_headers\":{{\"User-Agent\":\"Stand-in\",\"Referer\":\"{at0}page\"}}}},{{\"url\":\"{at0}station.mp3\",\"vcodec\":\"none\"}}],\"subtitles\":{{\"en\":[{{\"ext\":\"vtt\",\"name\":\"English\",\"url\":\"{at0}en.srt\"}}]}}}}'\n"); File.SetUnixFileMode(tool, (UnixFileMode)0b111101101); Ytdlp.StandIn = tool;
        w.OpenFromOutside([at0 + "page?v=1"]); await d.Until(() => w.Engine.IsPlaying && w.Engine.Time > 600 && Status(w).Contains("A Film From A Page"), 12000); d.Is(w.Engine.IsPlaying && Status(w).Contains("A Film From A Page"), "A web page plays through yt-dlp, with its title", Status(w)); await d.Until(() => w.Engine.AudioTrackCount > 1, 4000); d.Is(w.Engine.AudioTrackCount > 1, "Picture and sound from two addresses play together", w.Engine.AudioTrackCount.ToString());
        var args = File.ReadAllLines(tool + ".args"); d.Is(args[^1] == at0 + "page?v=1" && args[^2] == "--" && args.Any(a => a.Contains("height<=1080")), "The address can't be taken for an option"); d.Is(web.Agents.Contains("Stand-in"), "The page's own headers are used", string.Join(", ", web.Agents.Distinct()));
        await d.Click("Subtitles"); d.Is(d.Sees("English (from the page)"), "The page's subtitles are offered"); await d.Click("English (from the page)"); await d.Pump(400);
        w.OpenFromOutside([at0 + "page?broken"]); await d.Until(() => Status(w).Contains("private"), 5000); d.Is(Status(w).Contains("This video is private"), "What yt-dlp can't open is told in its words", Status(w));
        Links.Named(at0 + "two.mp4", "Named film"); d.Is(Links.Clean("example.com/a.mp4") == "https://example.com/a.mp4" && Links.Clean("file:///etc/passwd") is null && Links.Clean("a b") is null && Links.Clean("javascript:alert(1)") is null, "Only web addresses count as links");

        // ── what was played
        await d.Key(Key.Y, RawInputModifiers.Meta); await d.Pump(300); d.Is(d.Sees("count30") && d.Sees("A Film From A Page"), "The history lists files and links"); await d.Pic("5-history"); int had = PlayerMore.Value.History.Count; await d.Click("Remove from history: count30"); d.Is(PlayerMore.Value.History.Count == had - 1, "One can be taken out"); await d.Click("Play again: count24"); await d.Until(() => w.Now?.EndsWith("count24.mp4") == true && w.Engine.IsPlaying, 5000); d.Is(w.Now?.EndsWith("count24.mp4") == true, "And played again");
        await d.Key(Key.H, RawInputModifiers.Meta | RawInputModifiers.Shift); await d.Pump(500); d.Is(d.Sees("Recently played") && d.Sees("Open a link…"), "Home shows what was played lately"); await d.Pic("6-home"); await d.Click("History"); await d.Click("Keep a history"); d.Is(PlayerMore.Value.History.Count == 0 && d.Sees("The history is off"), "Turned off, it's cleared"); await d.Click("Done"); d.Is(!d.Sees("Recently played"), "And gone from Home"); await d.Click("Back to the video"); await d.Pump(200);
        PlayerMore.Value.KeepHistory = true;

        // ── two subtitles at once
        foreach (var f in new[] { "two.mkv", "two.mp4" })
        {
            w.OpenFromOutside([M(f)]); await d.Until(() => w.Engine.IsPlaying && w.Shown!.Facts.Width == 1280, 6000); await d.Pump(500); w.Engine.SetSpu(w.Engine.SpuDescription.First(t => t.Id != -1).Id); await d.Click("Subtitles"); await d.Click("Second subtitles…"); await d.Pump(200); if (f == "two.mkv") await d.Pic("7-second-menu"); await d.Click(f == "two.mkv" ? "German · Untertitel" : "German"); w.Engine.Time = 1200; await d.Until(() => w.SecondShown.Length > 0, 3000);
            d.Is(w.SecondShown == "Erste deutsche Zeile", $"{f}: the second subtitles come from inside the film", w.SecondShown); await d.Pump(500); await d.Pic("8-two-" + f[^3..]); await d.Until(() => w.SecondShown.Length == 0, 5000); long gone = w.Engine.Time; d.Is(gone is > 3700 and < 4500, "The line goes when it's over", gone.ToString()); await d.Until(() => w.SecondShown.Length > 0, 3000); d.Is(w.SecondShown == "Zweite Zeile\nin zwei Reihen" && w.Engine.Time is > 4600 and < 5500, "The next one comes in time", w.Engine.Time.ToString());
            await d.Key(Key.Space); await d.Pump(400); d.Is(!w.SecondWaits && w.SecondShown.Length > 0, "Paused: it stays, and nothing runs");
        }
        await d.Click("Subtitles"); await d.Click("Second subtitles… (on)"); await d.Click("Above the first subtitles"); await d.Pump(300); await d.Pic("9-second-below"); d.Is(PlayerMore.Value.SecondBelow, "The second line can go above the first");
        d.Is(SubtitleText.Parse("[Events]\nFormat: Layer, Start, End, Style, Text\nDialogue: 0,0:00:01.50,0:00:03.00,Default,{\\an8}Hello,\\Nyou\n", ".ass") is [{ From: 1500, To: 3000, Text: "Hello,\nyou" }] && SubtitleText.Parse("WEBVTT\n\n00:01.000 --> 00:02.500 align:start\n<c.yellow>Hi &amp; bye</c>\n", ".vtt") is [{ From: 1000, To: 2500, Text: "Hi & bye" }], "ASS and WebVTT are read too");
        d.Is(PlayerWindow.Time("1:02:03") == 3723000 && PlayerWindow.Time("90") == 90000 && PlayerWindow.Time("x") is null, "Times are understood");
    }

    /// <summary>The menu bar's tracks and speeds, flipping, a sound file beside a film, the subtitles' font.</summary>
    public static async Task Run3(Drive d, string media)
    {
        var w = (PlayerWindow)d.W; await d.Until(() => w.Engine is not null, 20000); string M(string n) => Path.Combine(media, "More", n); w.FillMenus(new NativeMenu()); string[] Names(string m) => w.MenuFor(m).Select(i => (i.IsChecked ? "*" : "") + i.Header + (i.IsEnabled ? "" : "-")).ToArray(); void Choose(string m, string text) => typeof(NativeMenuItem).GetInterfaces().First(i => i.GetMethod("RaiseClicked") is not null).GetMethod("RaiseClicked")!.Invoke(w.MenuFor(m).First(i => i.Header == text), null);
        d.Is(Names("sound") is ["None-", "Load a Sound File…-"] && Names("speed").All(n => n.EndsWith('-')), "nothing plays: nothing to choose in the menu bar", string.Join(", ", Names("sound")));
        w.OpenFromOutside([M("two.mkv")]); await d.Until(() => w.Engine!.IsPlaying && w.Engine.SpuCount > 2 && w.Shown!.Facts.Frames > 5, 20000); var words = Names("words"); d.Is(words.Length == 4 && words.Count(n => n[0] == '*') == 1, "the menu bar lists the subtitles", string.Join(", ", words)); var other = w.Engine!.SpuDescription.Last(); Choose("words", other.Name); d.Is(await d.Until(() => w.Engine.Spu == other.Id, 10000) && Names("words")[2] == "*" + other.Name, "choosing one there works"); Choose("speed", "1.5×"); d.Is(await d.Until(() => Math.Abs(w.Engine.Rate - 1.5) < 0.01, 10000) && Names("speed").Contains("*1.5×"), "speeds too", string.Join(", ", Names("speed"))); Choose("speed", "Normal (1×)");

        // A sound file beside the film
        int had = w.Engine.AudioTrackCount; Pick.Answer = _ => M("station.mp3"); Choose("sound", "Load a Sound File…"); d.Is(await d.Until(() => w.Engine.AudioTrackCount == had + 1 && w.Engine.AudioTrack == w.Engine.AudioTrackDescription.Last().Id, 20000), "a separate sound file is added and heard", string.Join(", ", Names("sound"))); d.Is(Names("sound").Contains("*station"), "called by its name", string.Join(", ", Names("sound"))); long at = w.Engine.Time; d.Is(await d.Until(() => w.Engine.Time > at + 400, 20000) && w.Engine.IsPlaying, "the film goes on"); var first = w.Engine.AudioTrackDescription.First(t => t.Id != -1); Choose("sound", first.Name); d.Is(await d.Until(() => w.Engine.AudioTrack == first.Id, 10000), "the film's own can be chosen again"); w.Engine.SetAudioTrack(w.Engine.AudioTrackDescription.Last().Id); await d.Pump(300); w.Engine.Time = 12000; await d.Until(() => w.Engine.Time is > 12100 and < 20000, 20000); d.Is(w.Engine.AudioTrack == w.Engine.AudioTrackDescription.Last().Id, "jumping keeps it");

        // The font: the engine starts again at the same place, with the sound file
        await d.Click("Subtitles"); await d.Click(d.All<Control>(c => AutomationProperties.GetName(c)?.StartsWith("Delay and look") == true).First()); await d.Until(() => d.App.SheetLayer.IsOpen); await d.Pump(300); await d.Pic("1-look"); await d.Click("Subtitle font"); await d.Pump(300); await d.Pic("2-fonts"); await d.Click("Georgia"); await d.Pump(200); d.Is(d.Sees("Font: Georgia"), "a font can be chosen"); await d.Click("Bold"); await d.Click("Subtitle font"); await d.Pump(200); await d.Click(d.All<GlassTextBox>().Last()); await d.Type("zzqq"); await d.Pump(200); d.Is(d.Sees("No font is called that"), "fonts can be searched"); await d.Click(d.All<GlassButton>(b => AutomationProperties.GetName(b) == "Cancel").Last()); await d.Pump(200); long left = w.Engine.Time; var engine = w.Engine; await d.Click("Done");
        d.Is(await d.Until(() => w.Engine is not null && w.Engine != engine && w.Engine.IsPlaying && w.Engine.Time > 1000, 30000) && w.Engine!.Time - left is > -3000 and < 9000, "the film goes on with it from the same place", $"{left} to {w.Engine?.Time}"); d.Is(await d.Until(() => w.Engine!.AudioTrackCount == had + 1, 20000), "and still has the sound file", string.Join(", ", Names("sound"))); w.Engine!.SetSpu(w.Engine.SpuDescription[1].Id); w.Engine.Time = 1500; await d.Until(() => w.Shown!.Facts.Words > 0, 20000); await d.Pump(300); await d.Pic("3-georgia", 300); d.Is(w.Shown!.Facts.Words > 0, "subtitles are drawn with it"); d.Is(File.ReadAllText(Directory.GetFiles(d.Dir, "more.json", SearchOption.AllDirectories).First()).Contains("Georgia"), "it's kept for next time");

        // Flipping
        w.Engine.SetSpu(-1); w.OpenFromOutside([M("bars.mp4")]); await d.Until(() => w.Engine.IsPlaying && w.Now!.EndsWith("bars.mp4") && w.Engine.Time > 900, 20000); await d.Key(Key.Space); await d.Until(() => !w.Engine.IsPlaying, 10000); await d.Pump(600);
        byte[] Seen(out int W, out int H) { using var b = d.W.CaptureRenderedFrame()!; W = b.PixelSize.Width; H = b.PixelSize.Height; var px = new byte[W * H * 4]; unsafe { fixed (byte* p = px) b.CopyPixels(new PixelRect(b.PixelSize), (nint)p, px.Length, W * 4); } return px; }
        double Off(byte[] a, byte[] b, int W, int H, Func<int, int, (int X, int Y)> to) { double sum = 0; int n = 0; for (int y = H * 3 / 10; y < H * 7 / 10; y += 5) for (int x = W / 10; x < W * 9 / 10; x += 7) { if (Math.Abs(x - W / 2) < W / 8 && Math.Abs(y - H / 2) < H / 6) continue; var (u, v) = to(x, y); for (int c = 0; c < 3; c++) sum += Math.Abs(a[(y * W + x) * 4 + c] - b[(v * W + u) * 4 + c]); n += 3; } return sum / n; } // (the big play button in the middle is left out)
        await d.Pump(400); var plain = Seen(out int W, out int H); await d.Key(Key.F, RawInputModifiers.Meta | RawInputModifiers.Alt); await d.Pump(500); var left_ = Seen(out _, out _); await d.Pic("4-flipped"); double same = Off(left_, plain, W, H, (x, y) => (x, y)), turned = Off(left_, plain, W, H, (x, y) => (W - 1 - x, y)); d.Is(w.Flips.X && turned < same / 4, "left and right are swapped", $"{turned:0.0} off as a mirror, {same:0.0} as it was");
        await d.Key(Key.R, RawInputModifiers.Meta | RawInputModifiers.Alt); await d.Pump(200); d.Is(w.Flips.Turned == 90, "turning a flipped picture still goes to the right", w.Flips.Turned + "°"); for (int i = 0; i < 3; i++) await d.Key(Key.R, RawInputModifiers.Meta | RawInputModifiers.Alt); await d.Pump(200); d.Is(w.Flips.Turned == 0, "all the way round"); await d.Key(Key.F, RawInputModifiers.Meta | RawInputModifiers.Alt); await d.Key(Key.V, RawInputModifiers.Meta | RawInputModifiers.Alt); await d.Pump(500); var down = Seen(out _, out _); same = Off(down, plain, W, H, (x, y) => (x, y)); var box = w.PictureOnScreen; turned = Off(down, plain, W, H, (x, y) => (x, (int)Math.Clamp((box.Y * 2 + box.Height) * W / d.W.Bounds.Width - 1 - y, 0, H - 1))); d.Is(w.Flips is (false, true, _) && turned < same / 4, "and top and bottom", $"{turned:0.0} off as a mirror, {same:0.0} as it was"); await d.Click("More: delays, equalizer, picture, intro"); await d.Pump(200); await d.Pic("5-more"); d.Is(d.Sees("Flip left and right") && d.Sees("Flip upside down"), "both are in the More menu"); await d.Key(Key.Escape); await d.Key(Key.V, RawInputModifiers.Meta | RawInputModifiers.Alt); await d.Pump(400); var back = Seen(out _, out _); d.Is(Off(back, plain, W, H, (x, y) => (x, y)) < 2, "and back");
    }

    public static async Task Run2(Drive d, string media)
    {
        var w = (PlayerWindow)d.W; await d.Until(() => w.Engine is not null, 8000); string M(string n) => Path.Combine(media, "More", n);
        // ── keys
        w.OpenFromOutside([M("bars.mp4")]); await d.Until(() => w.Engine!.IsPlaying && w.Shown!.Facts.Width > 0, 6000); await d.Pump(300);
        await d.Key(Key.OemQuestion, RawInputModifiers.Meta); await d.Pump(300); await d.Pic("1-keys"); d.Is(PlayerWindowKeys(w).Distinct().Count() == PlayerWindowKeys(w).Count, "No key has two meanings"); await d.Click("Search for a command or a key"); await d.Type("mute"); await d.Click("Change: Mute"); await d.Key(Key.K); d.Is(d.Sees("K is already “Play or pause”"), "A key that's taken is refused, with what has it"); await d.Pump(100); await d.Pic("2-keys-taken"); await d.Key(Key.Q, RawInputModifiers.Meta); d.Is(d.Sees("belongs to macOS"), "⌘Q stays macOS' own"); await d.Key(Key.X, RawInputModifiers.Shift); d.Is(PlayerMore.Value.Keys["mute"] == "Shift+X" && d.Sees("⇧X"), "A new key is taken"); await d.Click("Done"); await d.Pump(250);
        await d.Key(Key.M); d.Is(!d.All<Control>().Any(c => AutomationProperties.GetName(c) == "Unmute"), "The old key does nothing now"); await d.Key(Key.X, RawInputModifiers.Shift); d.Is(d.All<Control>().Any(c => AutomationProperties.GetName(c) == "Unmute"), "The new one mutes"); await d.Key(Key.X, RawInputModifiers.Shift); await d.Key(Key.OemQuestion, RawInputModifiers.Meta); await d.Pump(250); await d.Reach("Reset: Mute"); d.Is(PlayerMore.Value.Keys.Count == 0, "One can be put back"); await d.Click("Done"); await d.Pump(250);

        // ── crop
        await d.Key(Key.C); await d.Pump(200); await d.Pic("3-crop-menu"); await d.Click("Remove black bars"); await d.Until(() => w.Crop.Height < 1, 5000); d.Is(Math.Abs(w.Crop.Y * 720 - 88) < 3 && Math.Abs(w.Crop.Height * 720 - 544) < 5 && w.Crop.Width == 1, "Black bars are found and cut off", w.Crop.ToString()); await d.Pump(1200); await d.Pic("4-no-bars"); await d.Key(Key.C); await d.Click("4:3"); await d.Pump(1200); await d.Pic("5-crop-43"); d.Is(Math.Abs(w.Crop.Width - 0.75) < 0.01, "A crop to 4:3", w.Crop.ToString()); await d.Key(Key.R, RawInputModifiers.Meta | RawInputModifiers.Alt); await d.Pump(400); await d.Pic("6-crop-turned"); for (int i = 0; i < 3; i++) await d.Key(Key.R, RawInputModifiers.Meta | RawInputModifiers.Alt); await d.Key(Key.C); await d.Click("Off (whole picture)"); d.Is(w.Crop == new Rect(0, 0, 1, 1), "And the whole picture again");
        // ── trackpad
        await d.Pump(300); w.Engine!.Time = 2000; await d.Pump(400); long was = w.Engine.Time; for (int i = 0; i < 6; i++) { d.W.MouseWheel(new Point(500, 300), new Vector(-1, 0)); await d.Pump(30); } await d.Pump(400); d.Is(w.Engine.Time - was is > 6000 and < 14000, "Two fingers sideways move through the film", $"{was} → {w.Engine.Time}");
        // ── text in the picture
        var png = Path.Combine(d.Dir, "words.png"); var board = new Border { Width = 1280, Height = 720, Background = Brushes.White, Child = new TextBlock { Text = "Meet me at the harbour\nBring 42 lanterns", FontSize = 70, Foreground = Brushes.Black, Margin = new Thickness(120, 200, 0, 0) } }; board.Measure(new Size(1280, 720)); board.Arrange(new Rect(0, 0, 1280, 720)); using (var rt = new RenderTargetBitmap(new PixelSize(1280, 720))) { rt.Render(board); rt.Save(png); }
        var film = Path.Combine(d.Dir, "words.mp4"); using (var p = Process.Start(new ProcessStartInfo("/opt/homebrew/bin/ffmpeg", $"-hide_banner -loglevel error -y -loop 1 -i \"{png}\" -t 12 -r 25 -pix_fmt yuv420p -c:v h264_videotoolbox -b:v 3M \"{film}\""))!) await p.WaitForExitAsync();
        w.OpenFromOutside([film]); await d.Until(() => w.Engine.IsPlaying && w.Now == film && w.Engine.Time > 400, 6000); await d.Pump(300); await d.Key(Key.T, RawInputModifiers.Meta); await d.Until(() => d.Sees("8 words"), 9000); d.Is(d.Sees("8 words"), "The text in the picture is read", Status(w)); d.Is(!w.Engine.IsPlaying, "The film waits meanwhile"); await d.Click("Copy all"); d.Is(PlayerWindow.TextCopied.Replace("\r", "") == "Meet me at the harbour\nBring 42 lanterns", "All of it can be copied", PlayerWindow.TextCopied);
        Rect Of(string n) => d.All<Border>().Where(b => AutomationProperties.GetName(b) == n).Select(b => new Rect(b.TranslatePoint(default, d.W)!.Value, b.Bounds.Size)).First(); d.W.MouseDown(Of("Bring").Center, MouseButton.Left); await d.Pump(40); d.W.MouseMove(Of("42").Center); await d.Pump(40); d.W.MouseUp(Of("42").Center, MouseButton.Left); await d.Pump(100); await d.Pic("7-text"); await d.Click("Copy"); d.Is(PlayerWindow.TextCopied == "Bring 42", "Or what one drags across", PlayerWindow.TextCopied); await d.Key(Key.Escape); d.Is(!d.Sees("8 words"), "Esc closes it");
        // ── information, jump, on top, size
        await d.Key(Key.I, RawInputModifiers.Meta); await d.Pump(300); d.Is(d.Sees("1280 × 720") && (d.Sees("H264") || d.Sees("H.264")) && d.Sees("The Mac's media engine"), "Information about the film", Status(w)); await d.Pic("8-info"); await d.Click("Done"); await d.Key(Key.J, RawInputModifiers.Meta); await d.Pump(250); foreach (var b in d.All<TextBox>().Where(b => b.IsEffectivelyVisible)) b.Text = "0:09"; await d.Click("Jump"); await d.Pump(600); d.Is(w.Engine.Time is > 8500 and < 11500, "Jump to a time", w.Engine.Time.ToString()); await d.Key(Key.T); d.Is(d.W.Topmost, "Keep on top"); await d.Key(Key.T); d.Is(!d.W.Topmost, "And not"); await d.Key(Key.D0, RawInputModifiers.Meta); await d.Pump(200); d.Is(Math.Abs(d.W.Width - 640) < 2 && Math.Abs(d.W.Height - 360) < 2, "Half size", $"{d.W.Width}x{d.W.Height}"); d.W.Width = 1180; d.W.Height = 800; await d.Pump(200);
        // ── the playlist
        var list = Path.Combine(d.Dir, "mine.m3u8"); w.OpenFromOutside([M("bars.mp4"), M("count30.mkv"), M("two.mkv"), "http://localhost:9/radio.mp3"]); await d.Until(() => w.Engine.IsPlaying, 5000); await d.Key(Key.L, RawInputModifiers.Meta); await d.Pump(350); await d.Pic("9-playlist"); var order = w.Playing.ToList();
        var grips = d.All<Control>().Where(c => AutomationProperties.GetName(c) == "Drag to move" && c.IsEffectivelyVisible).ToList(); d.Is(grips.Count == 4, "Every row can be dragged", grips.Count.ToString()); var g = grips[0].TranslatePoint(new Point(15, 15), d.W)!.Value; await d.Drag(g, g + new Point(0, 95)); await d.Pump(250); d.Is(!w.Playing.SequenceEqual(order) && w.Now == M("bars.mp4") && w.Playing.ToList().IndexOf(M("bars.mp4")) == 2, "The order changes, what plays stays", string.Join(", ", w.Playing.Select(Path.GetFileName))); await d.Click("Sort by name"); d.Is(Path.GetFileName(w.Playing[0]) == "bars.mp4" && w.Now == M("bars.mp4"), "Sorted by name"); await d.Click("Take off the list"); d.Is(w.Playing.Count == 3, "One can be taken off");
        await d.Click("Shuffle"); d.Is(w.Playing[0] == M("bars.mp4") && w.Playing.Count == 3, "Shuffled, from what plays"); var loop = PlayerApp.Settings.Loop; Task Repeat() => d.Click(d.All<GlassButton>(b => b.Text?.StartsWith("Repeat: ") == true).First()); await Repeat(); d.Is(PlayerApp.Settings.Loop != loop, "Repeat from the playlist"); while (PlayerApp.Settings.Loop != PlayerLoop.Folder) await Repeat(); Pick.Answer = _ => list; await d.Click("Save…"); await d.Pump(200); d.Is(File.Exists(list) && File.ReadAllText(list).Contains("bars.mp4"), "Saved as a file"); await d.Click("Done"); var saved = File.ReadAllText(list) + "#EXTINF:-1,Harbour Radio\nhttp://localhost:9/h.mp3\n"; File.WriteAllText(list, saved); w.OpenFromOutside([list]); await d.Pump(400); d.Is(w.Playing.Count == 4 && w.Playing[^1] == "http://localhost:9/h.mp3" && Links.Name(w.Playing[^1]) == "Harbour Radio", "Opened again, links with their names too", string.Join(", ", w.Playing));
        // ── the small music window
        var song = Directory.EnumerateFiles(media, "*.mp3", SearchOption.AllDirectories).First(f => !f.Contains("/More/")); w.OpenFromOutside([song]); await d.Until(() => w.Engine.IsPlaying && w.Now == song, 5000); await d.Pump(600); double before = d.W.Width; await d.Key(Key.I); await d.Pump(700); d.Is(w.Mode == "pip" && d.W.Width == 430 && d.W.Height == 150 && d.W.Topmost, "A song gets its own small window, on top", $"{d.W.Width}x{d.W.Height}"); await d.Pic("10-music"); await d.Click("Play or pause"); await d.Until(() => !w.Engine.IsPlaying, 2000); d.Is(!w.Engine.IsPlaying, "It can be paused there"); await d.Click("Keep the small window on top"); d.Is(!d.W.Topmost, "It needn't stay on top"); await d.Click("Back to the big window"); await d.Pump(400); d.Is(w.Mode == "window" && d.W.Width == before, "And back to the big one", $"{w.Mode} {d.W.Width}"); await d.Pic("11-music-big");
        // ── where the sound goes
        Task Sound() => d.Click(d.All<TextBlock>(t => t.Text?.StartsWith("Delay and equalizer…") == true).First());
        await d.Click("Audio track"); await Sound(); await d.Pump(250); PlayerWindow.OutputsStandIn = () => [new("1", "MacBook Speakers", false), new("2", "Living Room Receiver", false), new("2|e", "Living Room Receiver", true)]; await d.Click("Done"); await d.Click("Audio track"); await Sound(); await d.Pump(300); d.Is(d.Sees("Pass Dolby and DTS on") && d.Sees("Living Room Receiver"), "What's connected is listed"); await d.Click("Living Room Receiver"); await d.Click("Pass Dolby and DTS on"); d.Is(PlayerMore.Value.Output == "2|e" && w.OutputAsked == "2|e", "Dolby and DTS go on as they are", PlayerMore.Value.Output); await d.Pic("12-output"); await d.Click("MacBook Speakers"); d.Is(PlayerMore.Value.Output == "1" && d.Sees("Choose Living Room Receiver"), "Speakers can't take them, and it says so"); await d.Click("As in macOS"); d.Is(PlayerMore.Value.Output == "2|e" || PlayerMore.Value.Output == "", "Back to macOS' own"); await d.Click("Done");
        // ── the Trash
        var old = Path.Combine(d.Dir, "old film.mp4"); File.Copy(M("bars.mp4"), old); string? gone = null; Mac.TrashStandIn = p => { gone = p; File.Move(p, p + ".trashed"); return p + ".trashed"; }; w.OpenFromOutside([old]); await d.Until(() => w.Engine.IsPlaying && w.Now == old, 5000); await d.Key(Key.Back, RawInputModifiers.Meta); await d.Pump(250); d.Is(gone is null, "The Trash asks first"); await d.Click("Move to Trash"); await d.Pump(400); d.Is(gone == old && w.Now != old, "Then the file goes there and the next one plays", w.Now);
        // ── small and light
        await d.Reopen(); PlayerApp.Settings.Look = 1; w = (PlayerWindow)d.W; await d.Until(() => w.Engine is not null, 6000); d.W.Width = 700; d.W.Height = 520; await d.Pump(300); await d.Pic("13-small-home"); w.OpenFromOutside([M("bars.mp4")]); await d.Until(() => w.Engine!.IsPlaying && w.Shown!.Facts.Width > 0, 6000); await d.Pump(300); await d.Click("More: delays, equalizer, picture, intro"); await d.Pump(200); await d.Pic("14-small-more"); await d.Key(Key.Escape); await d.Key(Key.OemQuestion, RawInputModifiers.Meta); await d.Pump(300); await d.Pic("15-small-keys"); await d.Click("Done");
    }
    static List<string> PlayerWindowKeys(PlayerWindow w) => w.Commands.SelectMany(c => PlayerWindow.KeysOf(c).Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
}

/// <summary>A small web site on this Mac: files, a radio station that never ends, a page.</summary>
sealed class Site : IDisposable
{
    readonly HttpListener _l = new(); readonly string _dir; public string At { get; } public List<string> Agents { get; } = new();
    public Site(string dir)
    {
        _dir = dir; int port = 0; for (int i = 0; i < 40; i++) { port = Random.Shared.Next(20000, 60000); try { _l.Prefixes.Clear(); _l.Prefixes.Add($"http://localhost:{port}/"); _l.Start(); break; } catch (HttpListenerException) { } } At = $"http://localhost:{port}/";
        _radio.Start(); _ = Radio();
        _ = Task.Run(async () => { while (_l.IsListening) { try { var c = await _l.GetContextAsync(); _ = Task.Run(() => { try { Answer(c); } catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException) { } }); } catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; } } });
    }
    // A radio station as they really are: HTTP/1.0, no length, the song's name between the sound.
    readonly System.Net.Sockets.TcpListener _radio = new(IPAddress.Loopback, 0);
    async Task Radio()
    {
        while (true)
        {
            System.Net.Sockets.TcpClient c; try { c = await _radio.AcceptTcpClientAsync(); } catch (Exception e) when (e is System.Net.Sockets.SocketException or ObjectDisposedException) { return; }
            _ = Task.Run(async () =>
            {
                try
                {
                    using (c) { var s = c.GetStream(); var ask = new StringBuilder(); var b = new byte[2048]; while (!ask.ToString().Contains("\r\n\r\n")) { int n = await s.ReadAsync(b); if (n == 0) return; ask.Append(Encoding.ASCII.GetString(b, 0, n)); } bool meta = ask.ToString().Contains("Icy-MetaData: 1", StringComparison.OrdinalIgnoreCase); const int every = 8192;
                    await s.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\nContent-Type: audio/mpeg\r\nicy-name: Quiet FM\r\nicy-br: 128\r\n" + (meta ? $"icy-metaint: {every}\r\n" : "") + "\r\n")); var song = await File.ReadAllBytesAsync(Path.Combine(_dir, "station.mp3")); var say = Encoding.UTF8.GetBytes("StreamTitle='Night Song';"); var block = new byte[1 + (say.Length + 15) / 16 * 16]; block[0] = (byte)((block.Length - 1) / 16); say.CopyTo(block, 1); int at = 0, sent = 0;
                    while (true) { if (at + every > song.Length) at = 0; await s.WriteAsync(song.AsMemory(at, every)); at += every; sent += every; if (meta) await s.WriteAsync(sent == every ? block : [0]); if (sent > 100_000) await Task.Delay(400); } }
                }
                catch (IOException) { }
            });
        }
    }
    void Answer(HttpListenerContext c)
    {
        var name = c.Request.Url!.AbsolutePath.Trim('/'); lock (Agents) Agents.Add(c.Request.UserAgent ?? ""); var r = c.Response; if (name == "silent.mp4") name = "bars.mp4";
        if (name == "page") { r.ContentType = "text/html; charset=utf-8"; r.OutputStream.Write("<html><body>A page</body></html>"u8); r.Close(); return; }
        if (name == "radio.pls") { r.ContentType = "audio/x-scpls"; r.OutputStream.Write(Encoding.UTF8.GetBytes($"[playlist]\nNumberOfEntries=1\nFile1=http://localhost:{((IPEndPoint)_radio.LocalEndpoint).Port}/radio\nTitle1=Quiet FM\n")); r.Close(); return; }
        var f = Path.Combine(_dir, name); if (!File.Exists(f)) { r.StatusCode = 404; r.Close(); return; } var all = File.ReadAllBytes(f); r.ContentType = Path.GetExtension(f) switch { ".mp4" => "video/mp4", ".mp3" => "audio/mpeg", ".m3u8" => "application/vnd.apple.mpegurl", ".ts" => "video/mp2t", _ => "text/plain" }; r.AddHeader("Accept-Ranges", "bytes"); int from = 0, to = all.Length - 1;
        if (c.Request.Headers["Range"] is { } range && range.StartsWith("bytes=")) { var p = range[6..].Split('-'); from = int.Parse(p[0]); if (p.Length > 1 && p[1].Length > 0) to = Math.Min(to, int.Parse(p[1])); if (from > to) { r.StatusCode = 416; r.Close(); return; } r.StatusCode = 206; r.AddHeader("Content-Range", $"bytes {from}-{to}/{all.Length}"); }
        r.ContentLength64 = to - from + 1; r.OutputStream.Write(all, from, to - from + 1); r.Close();
    }
    public void Dispose() { _l.Close(); _radio.Stop(); }
}
