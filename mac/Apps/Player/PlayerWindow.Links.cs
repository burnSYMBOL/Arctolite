using System.Globalization;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Music;
using Arctolite.Services;
using LibVLCSharp.Shared;
using VlcMedia = LibVLCSharp.Shared.Media;

namespace Arctolite.UI.Player;

/// <summary>Open Link, what was played (History, Open Recent, Recently played), information, the Trash, jump to a time.</summary>
public sealed partial class PlayerWindow
{
    // ───────── links ─────────

    Stream? _stream; string _streamFor = ""; CancellationTokenSource? _finding;
    bool IsLink => _list.Count > 0 && Links.Is(_list[_index]);

    async Task OpenLinkSheet()
    {
        CloseMenu(); if (Sheets.IsOpen) return; string start = "";
        try { if (Clipboard is { } c && !Mac.Quiet && await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c) is { } t && Links.Is(t.Trim())) start = t.Trim(); } catch (Exception e) { Log.Info("Clipboard: " + e.Message); }
        var link = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Open a link", "The address of a video, a song, a live stream or a radio station." + (Ytdlp.Find() is not null ? " Pages such as YouTube work too, through the yt-dlp on this Mac." : "")));
            var box = new GlassTextBox("https://…", start, 15); AutomationProperties.SetName(box.Box, "Address"); s.Children.Add(box); var wrong = Ui.Text("", 13, Skin.SubText, wrap: true); wrong.Margin = new Thickness(0, 8, 0, 0); wrong.IsVisible = false; s.Children.Add(wrong);
            void Go() { if (Links.Clean(box.Text) is { } l) done(l); else { wrong.Text = box.Text.Trim().Length == 0 ? "Type or paste an address first." : "That doesn't look like a web address. It starts with http:// or https://."; wrong.IsVisible = true; } }
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Go(); } }; box.Loaded += (_, _) => { box.Box.Focus(); box.Box.SelectAll(); };
            if (Ytdlp.Find() is not null) { int[] tall = [480, 720, 1080, 2160, 0]; s.Children.Add(SettingsCaption("Picture from web pages")); var q = new ChoiceChips(["480p", "720p", "1080p", "4K", "Best"], Math.Max(0, Array.IndexOf(tall, PlayerMore.Value.WebHeight))); q.SelectionChanged += i => { PlayerMore.Value.WebHeight = tall[i]; PlayerMore.Save(); }; s.Children.Add(q); }
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var go = new GlassButton(Glyph.Play, "Open link", accent: true); go.Click += Go; s.Children.Add(SheetHost.Buttons(no, go)); return s;
        }, 540);
        if (link is not null) await OpenOrQueue([link]);
    }

    /// <summary>Finds out what's at a link, then plays it. True when it's known already.</summary>
    bool LinkReady(string path, bool show)
    {
        if (_stream is not null && _streamFor == path && DateTime.UtcNow - _stream.At < TimeSpan.FromHours(2)) return true;
        _finding?.Cancel(); var stop = _finding = new CancellationTokenSource(); _stream = null; _streamFor = ""; _isAudio = false; HideHome(resume: false); RememberPosition(); _currentKey = null;
        var mp = _mp; Vlc(() => { mp?.Stop(); Dispatcher.BeginInvoke(() => { if (!_closed && _streamFor.Length == 0) { _screen?.Clear(); _video.Source = null; } }); }); _screen?.Clear(); _video.Source = null; _total.Text = "--:--"; _cur.Text = "0:00"; _poster.IsVisible = _noArt.IsVisible = false; _failed = true; _bigPlay.IsVisible = false; _title.Text = Links.Name(path); UpdateListText(); _status.Text = "Opening " + new Uri(path).Host + "…"; ShowControls();
        _ = Run(); return false;
        async Task Run()
        {
            try
            {
                var s = await Task.Run(() => Links.Find(path, PlayerMore.Value.WebHeight, stop.Token)); if (_closed || stop.IsCancellationRequested) return;
                _stream = s; _streamFor = path; if (s.Title.Length > 0) Links.Named(path, s.Title); Load(show);
            }
            catch (OperationCanceledException) { }
            catch (LinkException e)
            {
                if (_closed || stop.IsCancellationRequested) return; _status.Text = e.Message; Log.Info("Link: couldn't be opened"); ShowControls(); if (e.NeedsTool) await ShowNeedsTool(e.Message);
            }
            catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { if (!_closed && !stop.IsCancellationRequested) { _status.Text = "That link couldn't be opened."; Log.Info("Link: " + e.GetType().Name); ShowControls(); } }
        }
    }

    async Task ShowNeedsTool(string why)
    {
        if (Sheets.IsOpen) return; const string line = "brew install yt-dlp";
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(why, "Arctolite Player can open pages like this through yt-dlp, a free program by other people. It isn't on this Mac, and the player never installs anything by itself. If you use Homebrew, this line in Terminal gets it:"));
            var code = Ui.Text(line, 15, Skin.Text, FontWeights.SemiBold); code.FontFamily = new FontFamily("Menlo"); s.Children.Add(new Border { Child = code, Background = Skin.GlassFill, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 11) });
            var note = Ui.Text("Then open the link again. Links that lead straight to a video or a radio station don't need it.", 13, Skin.SubText, wrap: true); note.Margin = new Thickness(0, 10, 0, 0); s.Children.Add(note);
            var copy = new GlassButton(Glyph.Copy, "Copy the line"); copy.Click += async () => { await Ui.Copy(this, line); copy.Text = "Copied"; }; var ok = new GlassButton(null, "OK", accent: true); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(copy, ok)); return s;
        }, 500);
    }

    VlcMedia LinkMedia(Stream s)
    {
        var m = new VlcMedia(_vlc!, s.Url, FromType.FromLocation); m.AddOption(":network-caching=1500"); if (s.Agent is { } a) m.AddOption(":http-user-agent=" + a); if (s.Referer is { } r) m.AddOption(":http-referrer=" + r);
        if (s.Sound is { } x) m.AddOption(":input-slave=" + x.Replace("#", "%23")); return m;
    }
    /// <summary>What a radio station says it's playing.</summary>
    void ReadStation()
    {
        if (!IsLink || _media is not { } m) return; var now = m.Meta(MetadataType.NowPlaying)?.Trim() ?? ""; if (now == _stationSays) return; _stationSays = now; _sub.Text = now; _sub.IsVisible = now.Length > 0; _trackArtist = now; ShowTrack();
    }
    string _stationSays = "";
    bool Live => IsLink && (_mp?.Length ?? 0) <= 0;

    // ───────── what was played ─────────

    void KeepInHistory(string path)
    {
        var more = PlayerMore.Value; if (!more.KeepHistory) return; more.History.RemoveAll(h => SameFile(h.Path, path)); more.History.Insert(0, new() { Path = path, Title = Links.Is(path) ? Links.Name(path) : "", When = DateTime.UtcNow });
        if (more.History.Count > 500) more.History.RemoveRange(500, more.History.Count - 500); PlayerMore.Save(); FillRecent();
    }
    static string PlayedName(PlayedItem h) => h.Title.Length > 0 ? h.Title : DisplayName(h.Path);
    void FillRecent()
    {
        if (_recentMenu is not { } m) return; m.Items.Clear();
        foreach (var h in PlayerMore.Value.History.Take(12)) { var i = new NativeMenuItem(PlayedName(h)); i.Click += (_, _) => { if (!Sheets.IsOpen) PlayFromHome(h.Path); }; m.Items.Add(i); }
        if (m.Items.Count == 0) { m.Items.Add(new NativeMenuItem("Nothing Yet") { IsEnabled = false }); return; }
        m.Items.Add(new NativeMenuItemSeparator()); var all = new NativeMenuItem("Show History…"); all.Click += (_, _) => _ = ShowHistory(); m.Items.Add(all);
    }

    async Task ShowHistory()
    {
        CloseMenu(); if (Sheets.IsOpen) return; var more = PlayerMore.Value; bool changed = false;
        var open = await Sheets.Show<string?>(done =>
        {
            var list = new VirtualGrid(); var find = new GlassTextBox("Search what you played", "", 14); var none = Ui.Text("", 13.5, Skin.SubText, wrap: true); none.Margin = new Thickness(0, 10, 0, 10); List<PlayedItem> shown = [];
            void Render()
            {
                var q = find.Text.Trim(); shown = more.History.Where(h => q.Length == 0 || PlayedName(h).Contains(q, StringComparison.CurrentCultureIgnoreCase) || h.Path.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
                none.IsVisible = shown.Count == 0; none.Text = !more.KeepHistory && more.History.Count == 0 ? "The history is off. Nothing you play is written down." : q.Length > 0 ? "Nothing you played is called that." : "Nothing here yet. What you play is listed here, on this Mac only."; list.Set(shown.Count, Row, _ => 54);
            }
            Control Row(int i)
            {
                var h = shown[i]; var row = new DockPanel { Margin = new Thickness(0, 0, 14, 4) }; var x = RowButton(Glyph.Close, "Remove from history: " + PlayedName(h), () => { more.History.Remove(h); changed = true; PlayerMore.Save(); Render(); }); DockPanel.SetDock(x, Dock.Right); row.Children.Add(x);
                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; var name = Ui.Text(PlayedName(h), 14.5, Skin.Text); name.TextTrimming = TextTrimming.CharacterEllipsis; words.Children.Add(name); var when = h.When.ToLocalTime(); var where = Links.Is(h.Path) ? new Uri(h.Path).Host : Path.GetFileName(Path.GetDirectoryName(h.Path)) ?? "";
                var d = Ui.Text($"{(when.Date == DateTime.Today ? "Today" : when.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : when.ToString("d MMMM yyyy", CultureInfo.CurrentCulture))}, {when.ToString("t", CultureInfo.CurrentCulture)}{(where.Length > 0 ? " · " + where : "")}", 12, Skin.SubText); d.TextTrimming = TextTrimming.CharacterEllipsis; words.Children.Add(d);
                row.Children.Add(TimeKit.Pressable(new Border { Child = words, Background = Brushes.Transparent, Padding = new Thickness(10, 0), MinHeight = 48 }, () => done(h.Path), "Play again: " + PlayedName(h))); return row;
            }
            find.Box.TextChanged += (_, _) => Render(); Render(); var keep = SwitchRow("Keep a history", "What you play is listed on this Mac only. Turning it off also clears it.", more.KeepHistory, v => { more.KeepHistory = v; if (!v) more.History.Clear(); changed = true; PlayerMore.Save(); Render(); });
            var clear = new GlassButton(Glyph.Delete, "Clear history"); clear.Click += () => { more.History.Clear(); changed = true; PlayerMore.Save(); Render(); }; var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(null);
            var dock = new DockPanel { Height = 560 }; var top = new StackPanel(); top.Children.Add(SheetHost.Header("History")); top.Children.Add(find); top.Children.Add(none); DockPanel.SetDock(top, Dock.Top); dock.Children.Add(top);
            var foot = new StackPanel { Margin = new Thickness(0, 6, 0, 0) }; foot.Children.Add(keep); foot.Children.Add(SheetHost.Buttons(clear, ok)); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot); list.Margin = new Thickness(0, 8, 0, 0); dock.Children.Add(list); return dock;
        }, 620);
        if (changed) { FillRecent(); if (HomeShown) RefreshHome(); } if (open is not null) PlayFromHome(open);
    }

    readonly StackPanel _recentRow = new() { Orientation = Orientation.Horizontal }; TextBlock _recentHead = null!; ScrollViewer _recentScroll = null!;
    void BuildRecent()
    {
        _recentHead = SectionHead("Recently played"); var all = new GlassButton(null, "History") { MinHeight = 36 }; all.Click += () => _ = ShowHistory(); var head = new DockPanel(); DockPanel.SetDock(all, Dock.Right); head.Children.Add(all); head.Children.Add(_recentHead); head.IsVisible = false;
        _homeStack.Children.Add(head); _recentScroll = new ScrollViewer { Content = _recentRow, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, 0, 10), IsVisible = false }; _homeStack.Children.Add(_recentScroll);
    }
    void FillHomeRecent()
    {
        _recentRow.Children.Clear(); var items = PlayerMore.Value.History.Take(16).ToList(); ((Control)_recentHead.Parent!).IsVisible = _recentScroll.IsVisible = items.Count > 0;
        foreach (var h in items) { var c = VideoCard(h.Path, 0, Links.Is(h.Path) ? new Uri(h.Path).Host : "", removable: false, width: 172, title: PlayedName(h)); _recentRow.Children.Add(c); }
    }

    // ───────── jump, reveal, Trash ─────────

    async Task JumpToTime()
    {
        if (_mp is null || _mp.Length <= 0 || Sheets.IsOpen) return;
        var text = await Sheets.Prompt("Jump to a time", $"Like 12:34 or 1:02:03 (up to {Fmt(_mp.Length)})", Fmt(Math.Max(0, _mp.Time)), "Jump"); if (text is null || _mp is null) return;
        if (Time(text) is not { } ms) { Toast("Type a time like 12:34 or 1:02:03"); return; } SeekTo(Math.Min(ms, Math.Max(0, _mp.Length - 500)) / (double)_mp.Length); Flash(Fmt(ms));
    }
    /// <summary>"90" (seconds), "12:34" or "1:02:03.5" in ms.</summary>
    internal static long? Time(string text)
    {
        double all = 0; var parts = text.Trim().Replace(',', '.').Split(':'); if (parts.Length > 3) return null; foreach (var p in parts) { if (!double.TryParse(p, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) || n < 0) return null; all = all * 60 + n; } return all < 1e7 ? (long)(all * 1000) : null;
    }

    void RevealNow() { if (_list.Count == 0) return; if (IsLink) Toast("This plays from a link, not from a file on this Mac"); else Mac.Reveal(_list[_index]); }

    async Task TrashNow()
    {
        if (_list.Count == 0 || IsLink || Sheets.IsOpen) return; var path = _list[_index]; if (!File.Exists(path)) return;
        if (!await Sheets.Confirm("Move this file to the Trash?", $"“{Path.GetFileName(path)}” goes to the Trash. You can put it back from there.", "Move to Trash", danger: true)) return;
        if (_list.Count == 0 || _list[_index] != path) return; if (!Mac.Trash(path, out _)) { Toast("macOS couldn't move it to the Trash"); return; }
        _currentKey = null; _list.RemoveAt(_index); Toast("Moved to the Trash");
        if (_list.Count > 0) { if (_index >= _list.Count) _index = 0; Load(); return; }
        var mp = _mp; Vlc(() => mp?.Stop()); _screen?.Clear(); _media?.Dispose(); _media = null; _index = 0; _title.Text = "Arctolite Player"; _sub.Text = ""; ShowHome();
    }

    // ───────── information ─────────

    async Task ShowInfo()
    {
        if (_media is not { } m || _list.Count == 0 || Sheets.IsOpen) return; CloseMenu(); var path = _list[_index]; var all = new List<(string Group, string Name, string Value)>(); void Add(string g, string n, string? v) { if (!string.IsNullOrWhiteSpace(v)) all.Add((g, n, v.Trim())); }
        if (IsLink) Add("File", "From", new Uri(path).Host); else { Add("File", "Name", Path.GetFileName(path)); Add("File", "Folder", Path.GetFileName(Path.GetDirectoryName(path))); try { var f = new FileInfo(path); Add("File", "Size", (f.Length >= 1e9 ? $"{f.Length / 1e9:0.##} GB" : f.Length >= 1e6 ? $"{f.Length / 1e6:0.#} MB" : $"{f.Length / 1e3:0} KB")); Add("File", "Changed", f.LastWriteTime.ToString("f", CultureInfo.CurrentCulture)); } catch (IOException) { } }
        Add("File", "Length", _mp?.Length > 0 ? Fmt(_mp.Length) : "Live"); var st = m.Statistics; if (_mp is { Length: > 1000 } && !IsLink) { try { Add("File", "Bit rate", $"{new FileInfo(path).Length * 8.0 / _mp.Length / 1000:0.0} Mbit/s"); } catch (IOException) { } }
        int v = 0, a = 0, s = 0; string Lang(string? l) => string.IsNullOrEmpty(l) || l == "und" ? "" : Language(l);
        foreach (var t in m.Tracks)
        {
            var codec = m.CodecDescription(t.TrackType, t.Codec); if (string.IsNullOrEmpty(codec)) codec = string.Concat(BitConverter.GetBytes(t.Codec).Select(b => (char)b)).Trim();
            if (t.TrackType == TrackType.Video) { var d = t.Data.Video; var g = v++ == 0 ? "Picture" : "Picture " + v; Add(g, "Format", codec); Add(g, "Size", $"{d.Width} × {d.Height}"); if (d.FrameRateDen > 0 && d.FrameRateNum > 0) Add(g, "Frames a second", (d.FrameRateNum / (double)d.FrameRateDen).ToString("0.###", CultureInfo.CurrentCulture)); if (_screen?.Facts is { Width: > 0 } x) { Add(g, "Colours", x.Hdr != 0 ? "HDR" : "Standard"); Add(g, "Decoded by", x.Hardware != 0 ? "The Mac's media engine" : "The processor"); } }
            else if (t.TrackType == TrackType.Audio) { var d = t.Data.Audio; var g = "Sound" + (a++ == 0 ? "" : " " + a); Add(g, "Format", codec); Add(g, "Channels", d.Channels switch { 1 => "Mono", 2 => "Stereo", 6 => "5.1", 8 => "7.1", var n => n.ToString() }); Add(g, "Sample rate", $"{d.Rate / 1000.0:0.#} kHz"); Add(g, "Language", Lang(t.Language)); Add(g, "Name", t.Description); }
            else if (t.TrackType == TrackType.Text) { s++; Add("Subtitles", s.ToString(), string.Join(" · ", new[] { Lang(t.Language), t.Description, codec }.Where(q => !string.IsNullOrWhiteSpace(q)))); }
        }
        await Sheets.Show<bool?>(done =>
        {
            var page = new StackPanel { Margin = new Thickness(0, 0, 18, 0) }; string g = ""; foreach (var (group, name, value) in all) { if (group != g) page.Children.Add(SettingsCaption(g = group)); var row = new DockPanel { MinHeight = 27 }; var n = Ui.Text(name, 13.5, Skin.SubText); n.Width = 150; DockPanel.SetDock(n, Dock.Left); row.Children.Add(n); row.Children.Add(Ui.Text(value, 13.5, Skin.Text, wrap: true)); page.Children.Add(row); }
            var copy = new GlassButton(Glyph.Copy, "Copy"); copy.Click += async () => { await Ui.Copy(this, string.Join('\n', all.Select(x => $"{x.Group}: {x.Name}: {x.Value}"))); copy.Text = "Copied"; }; var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true);
            var dock = new DockPanel(); var head = SheetHost.Header("Information", Links.Name(path)); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head); var b = SheetHost.Buttons(copy, ok); DockPanel.SetDock(b, Dock.Bottom); dock.Children.Add(b); dock.Children.Add(new ScrollViewer { Content = page }); return dock;
        }, 560);
    }
    static string Language(string code) { try { var c = CultureInfo.GetCultureInfo(code); return c.EnglishName.StartsWith("Unknown") ? code : c.EnglishName; } catch (CultureNotFoundException) { return code; } }

    // ───────── the window ─────────

    bool _onTop;
    void ToggleOnTop() { if (_mode == "pip") return; _onTop = !_onTop; Float(_onTop); Flash(_onTop ? "Stays on top" : "No longer on top"); }
    /// <summary>Half, actual or double the video's own size (never larger than the screen).</summary>
    void SizeWindow(double k)
    {
        if (_mode != "window" || _isAudio || _screen?.Facts is not { Width: > 0, Height: > 0 } f) return; double r = Math.Max(1, RenderScaling), h = f.Height * k / r, w = h * _natural; var (max, may) = Screens.ScreenFromWindow(this) is { } s ? (s.WorkingArea.Width / s.Scaling, s.WorkingArea.Height / s.Scaling) : (1440.0, 860.0); double fit = Math.Min(1, Math.Min(max / w, may / h)); Width = Math.Max(MinWidth, w * fit); Height = Math.Max(MinHeight, h * fit); Flash(k == 1 ? "Actual size" : k < 1 ? "Half size" : "Double size");
    }
}
