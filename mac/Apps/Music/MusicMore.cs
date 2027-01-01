using System.Collections.Concurrent;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>Favourites and ratings, what was heard, equal loudness, smart playlists, duplicates, the menu bar and the small window.</summary>
public sealed partial class MusicWindow
{
    internal SongNotes Notes { get; private set; } = null!; readonly Debouncer _noteSave = new(TimeSpan.FromSeconds(1)); CancellationTokenSource? _measure; readonly ConcurrentDictionary<string, double> _turned = new(StringComparer.OrdinalIgnoreCase);

    void WireMore()
    {
        _player.Heard += OnHeard; _player.Together = (a, b) => Library.Find(a) is { } x && Library.Find(b) is { } y && x.AlbumKey == y.AlbumKey && x.Number > 0 && (x.Disc == y.Disc && y.Number == x.Number + 1 || y.Disc == x.Disc + 1 && y.Number == 1);
        _player.SetOutput(Settings.Output); _player.Crossfade = Settings.Crossfade; if (Settings.Level) _player.Gain = GainOf; _player.TrackChanged += Level; _player.QueueChanged += Level; _pageHost.SizeChanged += (_, _) => FitPage();
    }

    // ───────── favourites, ratings, what was heard ─────────

    /// <summary>A song counts as heard after half of it, or four minutes.</summary>
    void OnHeard(string path, double seconds, double length) { if (length <= 0 || seconds < Math.Min(length * 0.5, 240)) return; Notes.Edit(path, n => { n.Plays++; n.Last = DateTime.Now; }); _noteSave.Run(Notes.Save); }
    internal void SetFavourite(IReadOnlyList<string> paths, bool on) { foreach (var p in paths) Notes.Edit(p, n => n.Favourite = on); Noted(paths.Count == 1 ? on ? "Added to Favourites" : "Not a favourite any more" : on ? $"{Songs(paths.Count)} added to Favourites" : $"{Songs(paths.Count)} taken out of Favourites"); }
    void RateMenu(IReadOnlyList<string> paths, Control? anchor) { int now = paths.Count == 1 ? Notes.Of(paths[0]).Stars : -1; ShowMenu(Enumerable.Range(0, 6).Select(i => 5 - i).Select(s => new MenuItemSpec(s == now ? Glyph.Check : "", s == 0 ? "No rating" : new string('★', s) + new string('☆', 5 - s), () => { foreach (var p in paths) Notes.Edit(p, n => n.Stars = s); Noted(s == 0 ? "Rating taken away" : $"Rated {s} star{(s == 1 ? "" : "s")}"); })).ToList(), anchor, "Rating"); }
    void Noted(string said) { _noteSave.Run(Notes.Save); Toast(said); _np.ShowHeart(); ShowSmall(); if (_page is not null || _stack.Count == 1 && Settings.Section == 4) { if (_refreshSearch is { } r) r(); else KeepScroll(); } }
    void FollowMoved(IReadOnlyList<Track> before) { var moved = Notes.Follow(before, Library.Tracks); if (moved.Count == 0) return; foreach (var pl in Settings.Playlists) pl.Paths = pl.Paths.Select(p => moved.GetValueOrDefault(Words.Key(p)) ?? p).ToList(); _noteSave.Run(Notes.Save); SaveSoon(); }
    internal async void KeepQueue() { if (_player.Queue.Count == 0) { Toast("The queue is empty."); return; } var paths = _player.Queue.Select(q => q.Path).ToList(); await Task.Yield(); NewPlaylist(paths); }

    // ───────── all songs equally loud ─────────

    const double Target = -16; // LUFS, about what Apple Music aims at
    double GainOf(string path) => _turned.GetValueOrDefault(Words.Key(path), 1);
    /// <summary>Works out how far the song playing and the next ones are turned down. Songs without tags for it are measured once, quietly in the background.</summary>
    async void Level()
    {
        if (!Settings.Level || _closed) return; _measure?.Cancel(); var stop = (_measure = new()).Token; var q = _player.Queue; int at = _player.Index; if (at < 0) return; var soon = q.Skip(at).Take(3).Select(e => e.Path).ToList();
        try
        {
            foreach (var p in soon)
            {
                int i = soon.IndexOf(p) + at; bool album = i > 0 && i - 1 < q.Count && i < q.Count && _player.Together!(q[i - 1].Path, p) || i + 1 < q.Count && _player.Together!(p, q[i + 1].Path); // songs of an album in order keep their differences: one change for all of them
                var t = Library.Find(p); double? gain = null; if (album && t?.AlbumGain is { } ag) gain = ag + 2; else if (!album && t?.Gain is { } g) gain = g + 2; // (ReplayGain aims at -18)
                else { var all = album && t is not null && Library.FindAlbum(t.AlbumKey) is { } al && al.Tracks.Count <= 40 ? al.Tracks.Select(x => x.Path).ToList() : [p]; var loud = new List<double>(); foreach (var x in all) if (await LoudnessOf(x, stop) is { } l) loud.Add(l); if (stop.IsCancellationRequested || _closed) return; if (loud.Count > 0) gain = Target - 10 * Math.Log10(loud.Average(l => Math.Pow(10, l / 10))); }
                _turned[Words.Key(p)] = gain is { } d ? Math.Clamp(Math.Pow(10, d / 20), 0.05, 1) : 1; if (p == soon[0]) _player.Relevel();
            }
        }
        catch (OperationCanceledException) { }
    }
    async Task<double?> LoudnessOf(string path, CancellationToken stop)
    {
        path = Cue.Real(path); long size; try { size = new FileInfo(path) is { Exists: true } f ? f.Length : 0; } catch (IOException) { return null; } if (size == 0) return null; var n = Notes.Of(path); if (n.LoudFor == size) return n.Loud; if (Away.Is(path)) return null; // (not fetched only to measure it)
        var l = await Task.Run(() => AudioOut.Loudness(path, stop), stop); stop.ThrowIfCancellationRequested(); Notes.Edit(path, x => { x.Loud = l; x.LoudFor = size; }); if (!_closed) _noteSave.Run(Notes.Save); return l;
    }
    internal double Turned(string path) => GainOf(path);

    void PlaybackSettings(StackPanel s)
    {
        s.Children.Add(SettingsCaption("Playback")); var where = new GlassButton("sf:hifispeaker", OutputLabel) { MinHeight = 38, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 4) }; AutomationProperties.SetName(where, "Sound Output…"); where.Click += ShowOutputs; s.Children.Add(where); int[] seconds = [0, 2, 4, 6, 8, 12]; var l = Ui.Text("Songs overlap (crossfade)", 14); l.Margin = new Thickness(0, 8, 0, 6); s.Children.Add(l); var chips = new ChoiceChips(seconds.Select(x => x == 0 ? "Off" : x + " s").ToList(), Array.IndexOf(seconds, Settings.Crossfade)); chips.SelectionChanged += i => { Settings.Crossfade = seconds[i]; _player.Crossfade = seconds[i]; SaveSoon(); }; s.Children.Add(chips);
        var about = Ui.Text("The next song fades in while this one fades out. Songs of an album that follow each other stay as they were recorded, without a gap.", 12, Skin.SubText, wrap: true); about.Margin = new Thickness(0, 6, 0, 0); s.Children.Add(about);
        s.Children.Add(SwitchRow("All songs equally loud", "Louder songs are turned down. What the song's own tags say (ReplayGain) is used, otherwise the app measures it once.", Settings.Level, on => { Settings.Level = on; _player.Gain = on ? GainOf : null; if (on) Level(); else _measure?.Cancel(); SaveSoon(); }));
        s.Children.Add(SettingsCaption("Window and menu bar")); s.Children.Add(SwitchRow("Keep playing when the window is closed", "A symbol in the menu bar pauses the music, goes to the next song and brings the window back.", Settings.StayOn, on => { Settings.StayOn = on; SaveSoon(); })); s.Children.Add(SwitchRow("Always show it in the menu bar", "", Settings.MenuBar, on => { Settings.MenuBar = on; SaveSoon(); UpdateStatus(); }));
    }

    // ───────── the menu bar ─────────

    bool _staying;
    void StayOn()
    {
        Linger.Wire(this, () => _staying = Settings.StayOn && _player.IsPlaying, () => { _staying = false; UpdateStatus(true); }, () => { if (_np.IsOpen) _np.Hide(); if (_small.IsVisible) SetSmall(false); }); Closing += (_, e) => { if (!e.Cancel) _staying = false; };
        Opened += (_, _) => UpdateStatus();
    }
    void UpdateStatus(bool now = false)
    {
        if (_closed) return; if (!now && !Settings.MenuBar && !Linger.Hidden) { if (StatusItem.Shown) StatusItem.Remove(); return; } var items = new List<BarItem>();
        if (_player.Current is { } p) { var t = Library.Find(p); string Cut(string x) => x.Length > 50 ? x[..48] + "…" : x; items.Add(new(Cut(t?.Title ?? Path.GetFileNameWithoutExtension(p)))); if (t is not null) items.Add(new(Cut(t.ShownArtist))); items.Add(new(_player.IsPlaying ? "Pause" : "Play", _player.TogglePlay)); items.Add(new("Next", _player.Next)); items.Add(new("Previous", _player.Previous)); items.Add(new(Notes.Of(p).Favourite ? "Not a Favourite Any More" : "Favourite", () => { SetFavourite([p], !Notes.Of(p).Favourite); UpdateStatus(); })); items.Add(new("-")); }
        else { items.Add(new("Shuffle All Songs", ShuffleAll)); items.Add(new("-")); }
        items.Add(new("Open Music", () => { if (Linger.Hidden) Linger.Show(); else Activate(); })); StatusItem.Set(_player.IsPlaying ? "music.note" : "music.note.list", null, items);
    }

    // ───────── the small window ─────────

    readonly Grid _small = new() { IsVisible = false }; (double W, double H, PixelPoint At, double MinW, double MinH)? _big; TextBlock? _smallTitle, _smallArtist; GlassButton? _smallPlay, _smallHeart, _smallPin; Border? _smallArt; Border _smallLine = new(); string? _smallShown;
    internal bool IsSmall => _small.IsVisible;
    void BuildSmall()
    {
        if (_small.Parent is null) { Grid.SetRowSpan(_small, 9); Root.Children.Add(_small); _player.PositionChanged += SmallLine; } _small.Children.Clear(); _small.RowDefinitions = [new RowDefinition { Height = new GridLength(38) }, new RowDefinition()]; _small.Background = P.Background; _smallShown = null; EnableDrag(_small);
        GlassButton B(string glyph, string name, Action act, double size = 36) { var b = IconButton(glyph, name, act, size); b.SetForeground(P.Text); b.Margin = new Thickness(0); return b; }
        var top = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 8, 0) }; _smallHeart = B("sf:heart", "Favourite", () => { if (_player.Current is { } p) SetFavourite([p], !Notes.Of(p).Favourite); }); _smallPin = B("sf:pin", "Keep in front of other windows", () => { Settings.SmallOnTop = !Settings.SmallOnTop; Topmost = Settings.SmallOnTop; SaveSoon(); ShowSmall(); }); foreach (var b in new[] { _smallHeart, _smallPin, B("sf:arrow.up.left.and.arrow.down.right", "Back to the big window", () => SetSmall(false)) }) top.Children.Add(b); _small.Children.Add(top);
        var row = Columns(76, 0, -1); row.Margin = new Thickness(14, 0, 10, 12); Grid.SetRow(row, 1); _smallArt = new Border { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Left }; row.Children.Add(_smallArt); var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }; _smallTitle = Ui.Text("Not Playing", 14, P.Text, FontWeights.SemiBold); _smallArtist = Ui.Text("", 12, P.SubText); names.Children.Add(_smallTitle); names.Children.Add(_smallArtist); Grid.SetColumn(names, 1); row.Children.Add(names);
        var keys = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; _smallPlay = B(G.Play, "Play", _player.TogglePlay, 44); foreach (var b in new[] { B(G.Prev, "Previous", _player.Previous, 38), _smallPlay, B(G.Next, "Next", _player.Next, 38) }) keys.Children.Add(b); Grid.SetColumn(keys, 2); row.Children.Add(keys); _small.Children.Add(row);
        _smallLine = new Border { Height = 3, Background = P.AccentInk, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Width = 0 }; Grid.SetRow(_smallLine, 1); _small.Children.Add(_smallLine); ShowSmall();
    }
    void SmallLine() { if (!_small.IsVisible) return; double d = _player.Duration.TotalSeconds; _smallLine.Width = d > 0 ? Math.Round(Bounds.Width * Math.Clamp(_player.Position.TotalSeconds / d, 0, 1)) : 0; }
    void ShowSmall()
    {
        if (!_small.IsVisible || _smallTitle is null) return; var path = _player.Current; var t = path is null ? null : Library.Find(path); _smallTitle.Text = t?.Title ?? (path is null ? "Not Playing" : Path.GetFileNameWithoutExtension(path)); _smallArtist!.Text = t?.ShownArtist ?? ""; bool on = _player.IsPlaying, liked = path is not null && Notes.Of(path).Favourite; _smallPlay!.GlyphText = on ? G.Pause : G.Play; AutomationProperties.SetName(_smallPlay, on ? "Pause" : "Play"); _smallHeart!.GlyphText = liked ? "sf:heart.fill" : "sf:heart"; _smallPin!.GlyphText = Settings.SmallOnTop ? "sf:pin.fill" : "sf:pin"; SmallLine();
        if (_smallShown == (path ?? "")) return; _smallShown = path ?? ""; var box = Kit.ArtBox(P, 8, G.Note, 22); box.Width = box.Height = 64; Kit.SetArt(box, t?.Art, 160); _smallArt!.Child = box;
    }
    internal void SetSmall(bool on)
    {
        if (on == _small.IsVisible) return; if (on && IsFullScreen) { Toast("Leave full screen first."); return; } Menu.Close();
        if (on) { if (_np.IsOpen) _np.Hide(); EndPick(); if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal; _big = (Width, Height, Position, MinWidth, MinHeight); MinWidth = 340; MinHeight = 120; Width = 440; Height = 126; CanResize = false; Topmost = Settings.SmallOnTop; _small.IsVisible = true; _smallShown = null; ShowSmall(); }
        else { _small.IsVisible = false; Topmost = false; CanResize = true; if (_big is { } b) { Width = b.W; Height = b.H; MinWidth = b.MinW; MinHeight = b.MinH; Position = b.At; } _big = null; }
    }

    // ───────── smart playlists ─────────

    void ShowReady(int i) { var r = SmartRules.Ready[i]; Push(r.Name, () => BuildSmart(r.Rules, r.Empty, null)); }
    Control BuildSmart(SmartRules rules, string empty, Playlist? pl)
    {
        var songs = rules.Songs(Library, Notes); var paths = songs.Select(t => t.Path).ToList(); _page = new(paths, pl); var length = TimeSpan.FromMilliseconds(songs.Sum(t => t.DurationMs)); var head = PlayButtons(() => paths, Songs(songs.Count) + (length > TimeSpan.Zero ? ", " + Minutes(length) : "")); if (pl is not null) { GlassButton? edit = null; edit = Kit.Pill(P, "sf:pencil", "Edit", Skin.Accent, () => PlaylistMenu(pl, edit)); edit.Margin = new Thickness(0, 0, 12, 8); ((WrapPanel)head.Children[0]).Children.Add(edit); } if (songs.Count == 0) head.Children.Add(Text(empty, 14, sub: true, wrap: true));
        var list = List(head); _liveList = list; list.Set(songs.Count, i => SongRow(songs[i], () => _player.PlayList(paths, i)), _ => 58); return list;
    }

    static string Of(SmartField f) => f switch { SmartField.Minutes => "Length in minutes", SmartField.Stars => "Stars", SmartField.Plays => "Times played", SmartField.Played => "Last played", SmartField.Favourite => "Favourite", _ => f.ToString() };
    static string Of(SmartTest t, SmartField f) => t switch { SmartTest.Contains => "contains", SmartTest.ContainsNot => "doesn't contain", SmartTest.IsNot => f == SmartField.Favourite ? "no" : "is not", SmartTest.More => "is more than", SmartTest.Less => "is less than", SmartTest.InDays => "in the last days:", SmartTest.NotInDays => "not in the last days:", _ => f == SmartField.Favourite ? "yes" : "is" };
    static readonly string[] Orders = ["Title", "Artist", "Album", "Newest first", "Last played first", "Most played first", "Best rated first", "Random (new every day)", "Least played first"];

    async void EditSmart(Playlist? pl)
    {
        if (Sheets.IsOpen) return; var r = pl?.Smart is { } was ? new SmartRules { Any = was.Any, Order = was.Order, Limit = was.Limit, Rules = was.Rules.Select(x => new SmartRule { Field = x.Field, Test = x.Test, Value = x.Value }).ToList() } : new SmartRules { Rules = [new() { Field = SmartField.Genre }], Order = SmartOrder.Artist }; string name = pl?.Name ?? "My Smart Playlist";
        bool ok = await Sheets.Show<bool?>(done =>
        {
            var root = new DockPanel(); var s = new StackPanel { Margin = new Thickness(4, 0, 18, 4) }; var rules = new StackPanel(); var fits = Ui.Text("", 13, Skin.SubText); fits.Margin = new Thickness(0, 12, 0, 0); var later = new Debouncer(TimeSpan.FromMilliseconds(200)); void Count() => later.Run(() => fits.Text = Songs(r.Songs(Library, Notes).Count) + (r.Songs(Library, Notes).Count == 1 ? " fits now" : " fit now"));
            var title = new GlassTextBox("Name", name) { HorizontalAlignment = HorizontalAlignment.Stretch }; AutomationProperties.SetName(title.Box, "Name"); title.Box.TextChanged += (_, _) => name = title.Text; s.Children.Add(title); var how = new ChoiceChips(["All of these", "Any of these"], r.Any ? 1 : 0) { Margin = new Thickness(0, 12, 0, 4) }; how.SelectionChanged += i => { r.Any = i == 1; Count(); }; s.Children.Add(how); s.Children.Add(rules);
            GlassButton Choice(string text, string label, Func<Task> act) { var b = new GlassButton(null, text) { MinHeight = 38, Margin = new Thickness(0, 0, 8, 0) }; AutomationProperties.SetName(b, label); b.Click += () => _ = act(); return b; }
            void Fill()
            {
                rules.Children.Clear(); foreach (var (x, i) in r.Rules.Select((x, i) => (x, i)).ToList())
                {
                    if (!SmartRules.Tests(x.Field).Contains(x.Test)) x.Test = SmartRules.Tests(x.Field)[0]; var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) }; var cut = IconButton(G.Close, "Remove rule " + (i + 1), () => { r.Rules.RemoveAt(i); Fill(); }, 36); DockPanel.SetDock(cut, Dock.Right); row.Children.Add(cut);
                    var fields = Enum.GetValues<SmartField>(); var f = Choice(Of(x.Field), "Rule " + (i + 1) + ": what", async () => { int n = await Sheets.Pick("Look at", fields.Select(v => (v == x.Field ? Glyph.Check : "", Of(v))).ToList()); if (n < 0) return; if (SmartRules.IsText(x.Field) != SmartRules.IsText(fields[n])) x.Value = ""; x.Field = fields[n]; Fill(); }); DockPanel.SetDock(f, Dock.Left); row.Children.Add(f);
                    var tests = SmartRules.Tests(x.Field); var t = Choice(Of(x.Test, x.Field), "Rule " + (i + 1) + ": how", async () => { int n = await Sheets.Pick(Of(x.Field), tests.Select(v => (v == x.Test ? Glyph.Check : "", Of(v, x.Field))).ToList()); if (n < 0) return; x.Test = tests[n]; Fill(); }); DockPanel.SetDock(t, Dock.Left); row.Children.Add(t);
                    if (x.Field != SmartField.Favourite) { var box = new GlassTextBox(SmartRules.IsText(x.Field) ? "Words" : "Number", x.Value) { HorizontalAlignment = HorizontalAlignment.Stretch }; AutomationProperties.SetName(box.Box, "Rule " + (i + 1) + ": value"); box.Box.TextChanged += (_, _) => { x.Value = box.Text; Count(); }; row.Children.Add(box); } else row.Children.Add(new Border()); rules.Children.Add(row);
                }
                if (r.Rules.Count == 0) rules.Children.Add(Ui.Text("Without rules every song is in it.", 13, Skin.SubText)); Count();
            }
            Fill(); var add = new GlassButton(G.Add, "Add a Rule") { MinHeight = 38, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) }; add.Click += () => { r.Rules.Add(new() { Field = SmartField.Artist }); Fill(); }; s.Children.Add(add);
            var last = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) }; GlassButton? order = null; order = Choice("Order: " + Orders[(int)r.Order], "Order", async () => { int n = await Sheets.Pick("Order", Orders.Select((o, i) => (i == (int)r.Order ? Glyph.Check : "", o)).ToList()); if (n < 0) return; r.Order = (SmartOrder)n; order!.Text = "Order: " + Orders[n]; }); last.Children.Add(order); int[] most = [0, 25, 50, 100, 250, 500]; GlassButton? limit = null; string Most() => r.Limit == 0 ? "All songs" : $"At most {r.Limit}"; limit = Choice(Most(), "How many", async () => { int n = await Sheets.Pick("How many songs", most.Select(m => (m == r.Limit ? Glyph.Check : "", m == 0 ? "All that fit" : m.ToString())).ToList()); if (n < 0) return; r.Limit = most[n]; limit!.Text = Most(); Count(); }); last.Children.Add(limit); s.Children.Add(last); s.Children.Add(fits);
            var head = SheetHost.Header("Smart Playlist", "It fills itself with every song that fits, now and later."); DockPanel.SetDock(head, Dock.Top); root.Children.Add(head); var no = new GlassButton(null, "Cancel"); no.Click += () => done(false); var save = new GlassButton(null, "Save", accent: true); save.Click += () => done(true); var foot = SheetHost.Buttons(no, save); DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot); root.Children.Add(Kit.Scroller(s)); return root;
        }, 640) == true;
        if (!ok || _closed) return; name = name.Trim().Length == 0 ? "Smart Playlist" : name.Trim(); if (pl is null) { pl = new Playlist { Name = name, Smart = r }; Settings.Playlists.Add(pl); SaveSoon(); ShowPlaylist(pl); return; } pl.Name = name; pl.Smart = r; SaveSoon(); if (_stack.Count > 1) _stack[^1] = (pl.Name, () => BuildPlaylist(pl)); RebuildPage();
    }

    void SortPlaylist(Playlist pl, Control? anchor)
    {
        void By(Func<IEnumerable<string>, IEnumerable<string>> how) { var was = pl.Paths; pl.Paths = how(was).ToList(); SaveSoon(); if (_stack.Count > 1) KeepScroll(); Toast("Sorted", "Undo", () => { pl.Paths = was; SaveSoon(); if (_stack.Count > 1) KeepScroll(); }); } string T(string p, Func<Track, string> f) => Words.Sort(Library.Find(p) is { } t ? f(t) : p); IOrderedEnumerable<string> Album(IOrderedEnumerable<string> l) => l.ThenBy(p => T(p, t => t.Album), StringComparer.Ordinal).ThenBy(p => Library.Find(p) is { } t ? t.Disc * 10000 + t.Number : 0);
        ShowMenu(new List<MenuItemSpec> { new(G.Note, "By Title", () => By(l => l.OrderBy(p => T(p, t => t.Title), StringComparer.Ordinal))), new(G.Artist, "By Artist", () => By(l => Album(l.OrderBy(p => T(p, t => t.ShownArtist), StringComparer.Ordinal)))), new(G.Album, "By Album", () => By(l => Album(l.OrderBy(p => 0)))), new(G.Clock, "Newest First", () => By(l => l.OrderByDescending(p => Library.Find(p)?.Added))), new("sf:star", "Best Rated First", () => By(l => l.OrderByDescending(p => Notes.Of(p).Stars))), new(G.Shuffle, "Mix It Up", () => By(l => l.OrderBy(_ => Random.Shared.Next()))), new("sf:doc.on.doc", "Remove Songs That Are in It Twice", () => By(l => l.Distinct(StringComparer.OrdinalIgnoreCase))) }, anchor, "Sort “" + pl.Name + "”");
    }

    // ───────── duplicates ─────────

    /// <summary>The same title and artist, about equally long: the best one first (lossless, then the biggest).</summary>
    internal List<List<Track>> Twice()
    {
        static bool Lossless(string p) => Path.GetExtension(p).ToLowerInvariant() is ".flac" or ".wav" or ".aif" or ".aiff" or ".aifc" or ".ape" or ".wv"; var all = new List<List<Track>>();
        foreach (var g in Library.Tracks.Where(t => t.Cue is null && (t.Artist.Length > 0 || t.AlbumArtist.Length > 0)).GroupBy(t => Words.Fold(t.Title + "\n" + t.ShownArtist)).Where(g => g.Count() > 1)) { var left = g.OrderBy(t => t.DurationMs).ToList(); while (left.Count > 0) { var a = left[0]; var same = left.TakeWhile(t => t.DurationMs - a.DurationMs <= 2000).ToList(); left.RemoveRange(0, same.Count); if (same.Count > 1) all.Add(same.OrderByDescending(t => Lossless(t.Path)).ThenByDescending(t => t.Size).ToList()); } }
        return all.OrderBy(g => Words.Sort(g[0].Title), StringComparer.Ordinal).ToList();
    }
    void ShowDuplicates() => Push("Duplicates", () =>
    {
        var twice = Twice(); var head = new StackPanel { Margin = new Thickness(0, 8, 0, 12) }; var more = twice.SelectMany(g => g.Skip(1)).ToList(); head.Children.Add(Text(twice.Count == 0 ? "No song is in your library twice." : $"{twice.Count:N0} song{(twice.Count == 1 ? " is" : "s are")} in your library more than once (same title, artist and length). The best copy is first.", 14, sub: true, wrap: true));
        if (more.Count > 0) { var b = Kit.Pill(P, G.Delete, $"Keep the Best, Move {more.Count:N0} to the Trash…", Skin.Accent, async () => { if (await Sheets.Confirm($"Move {Songs(more.Count)} to the Trash?", $"One copy of each song stays, and playlists use that one. This frees {Ui_Size(more.Sum(t => t.Size))}. You can get the files back from the Trash.", "Move to Trash", danger: true)) await ToTrash(more.Select(t => t.Path).ToList(), p => twice.First(g => g.Any(t => Words.Same(t.Path, p)))[0].Path); }); b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 12, 0, 0); head.Children.Add(b); }
        var rows = twice.SelectMany(g => g.Select((t, i) => (Song: t, Best: i == 0))).ToList(); _page = new(rows.Select(r => r.Song.Path).ToList(), null); var list = List(head); _liveList = list;
        list.Set(rows.Count, i =>
        {
            var (t, best) = rows[i]; var row = Columns(54, 0, -1, -1); if (_picking) { var c = PickMark(t.Path); c.Margin = new Thickness(10, 0, 0, 0); row.Children.Add(c); } else if (best) { var art = Kit.ArtBox(P, 6, G.Note, 16); art.Width = art.Height = 42; art.HorizontalAlignment = HorizontalAlignment.Left; Kit.SetArt(art, t.Art, 96); row.Children.Add(art); }
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; names.Children.Add(Text(t.Title + " · " + t.ShownArtist, 14, weight: best ? FontWeights.SemiBold : FontWeights.Normal)); names.Children.Add(Text($"{(best ? "Best copy · " : "")}{SmartRules.Kind(t.Path)} · {Ui_Size(t.Size)} · {Short(Path.GetDirectoryName(t.Path) ?? "")}", 12, sub: true)); Grid.SetColumn(names, 1); row.Children.Add(names);
            var bin = IconButton(G.Delete, "Move this copy of " + t.Title + " to the Trash", () => TrashSongs([t.Path]), 36); Grid.SetColumn(bin, 2); row.Children.Add(bin); GlassButton? dots = null; dots = IconButton(G.More, "More for " + t.Title, () => SongMenu(t.Path, dots), 36); Grid.SetColumn(dots, 3); row.Children.Add(dots);
            return Row(row, 54, $"{t.Title}, {t.ShownArtist}, copy {i + 1}", () => RowTap(t.Path, () => _player.PlayList([t.Path], 0)), () => RowMenu(t.Path, null)).With(b => Dress(b, t.Path, -1));
        }, _ => 58); return list;
    });

    // ───────── from Apple Music ─────────

    async void ImportApple()
    {
        if (Sheets.IsOpen || !await Sheets.Confirm("Import from Apple Music", "In the Music app choose File › Library › Export Library… and save the file. Then open that file here. Playlists, play counts, favourites and ratings come along; songs you only stream can't.", "Open the File…")) return; if ((await Pick.Files(this, "Open the exported library", "Apple Music library", false, ".xml")).FirstOrDefault() is { } f) await ImportApple(f);
    }
    internal async Task ImportApple(string file)
    {
        try
        {
            SetSubtitle("Reading the library…"); var (lists, songs) = await Task.Run(() => AppleLibrary.Read(file)); var tracks = Library.Tracks;
            var found = await Task.Run(() => { static string Id(string t, string a) => Words.Fold(t + "\n" + a); var byName = tracks.GroupBy(t => Id(t.Title, t.ShownArtist)).ToDictionary(g => g.Key, g => g.ToList()); return songs.ToDictionary(s => s.Key, s => s.Value.Path is { } p && File.Exists(p) ? p : byName.GetValueOrDefault(Id(s.Value.Title, s.Value.Artist)) is { } l ? (l.FirstOrDefault(t => Words.Same(t.Album, s.Value.Album)) ?? l[0]).Path : null); });
            SetSubtitle(null); if (_closed) return; var ready = lists.Select(l => (l.Name, Paths: l.Songs.Select(id => found.GetValueOrDefault(id)).OfType<string>().ToList(), All: l.Songs.Count)).Where(l => l.Paths.Count > 0).ToList(); int have = found.Values.Count(v => v is not null);
            if (have == 0) { await Sheets.Confirm("None of these songs are on this Mac", $"The file names {Songs(songs.Count)}, but none was found here. Songs you only stream aren't files. If yours are in another folder, add it to the library first.", "OK", cancel: "Close"); return; }
            if (!await Sheets.Confirm($"Import {ready.Count:N0} playlist{(ready.Count == 1 ? "" : "s")}?", $"{have:N0} of {Songs(songs.Count)} were found on this Mac. Their play counts, favourites and ratings are taken over too.", "Import")) return;
            await Library.AddFilesAsync(found.Values.OfType<string>().Where(p => Library.Find(p) is null).Distinct().ToList()); int made = 0;
            foreach (var l in ready) { if (Settings.Playlists.Any(p => p.Name == l.Name && p.Paths.SequenceEqual(l.Paths))) continue; var name = l.Name; for (int i = 2; Settings.Playlists.Any(p => p.Name == name); i++) name = l.Name + " " + i; Settings.Playlists.Add(new Playlist { Name = name, Paths = l.Paths }); made++; }
            foreach (var (id, s) in songs) if (found[id] is { } p) Notes.Edit(p, n => { n.Plays = Math.Max(n.Plays, s.Plays); if (n.Stars == 0) n.Stars = s.Stars; n.Favourite |= s.Loved; if (s.Last is { } at && !(n.Last > at)) n.Last = at; }); Notes.Save(); SaveSoon(); if (_closed) return;
            _searchTab = false; Settings.Section = 4; ShowRoot(); int missing = ready.Sum(l => l.All - l.Paths.Count); Toast($"Imported {made:N0} playlist{(made == 1 ? "" : "s")}" + (missing > 0 ? $". {Songs(missing)} not found" : ""));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or System.Xml.XmlException) { if (!_closed) { SetSubtitle(null); Toast(e is IOException or UnauthorizedAccessException ? "Couldn't read the file." : "This isn't a library exported from Apple Music."); } }
    }
}

/// <summary>Reads the library file the Music app (or iTunes) exports.</summary>
static class AppleLibrary
{
    public sealed record Song(string? Path, string Title, string Artist, string Album, int Plays, int Stars, bool Loved, DateTime? Last);
    public static (List<(string Name, List<string> Songs)> Lists, Dictionary<string, Song> Songs) Read(string file)
    {
        using var x = System.Xml.XmlReader.Create(file, new() { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null, IgnoreWhitespace = true, IgnoreComments = true }); x.MoveToContent(); if (x.LocalName != "plist") throw new FormatException(); x.Read(); if (Value(x) is not Dictionary<string, object> top || top.GetValueOrDefault("Tracks") is not Dictionary<string, object> tracks) throw new FormatException(); var songs = new Dictionary<string, Song>();
        foreach (var (id, v) in tracks)
        {
            if (v is not Dictionary<string, object> t) continue; string S(string k) => t.GetValueOrDefault(k) as string ?? ""; int I(string k) => int.TryParse(S(k), out var n) ? n : 0; string? path = null; if (Uri.TryCreate(S("Location"), UriKind.Absolute, out var u) && u.IsFile) path = Uri.UnescapeDataString(u.AbsolutePath);
            songs[id] = new(path, S("Name"), S("Artist"), S("Album"), Math.Clamp(I("Play Count"), 0, 1_000_000), t.ContainsKey("Rating Computed") ? 0 : Math.Clamp(I("Rating") / 20, 0, 5), t.GetValueOrDefault("Loved") is true || t.GetValueOrDefault("Favorited") is true, DateTime.TryParse(S("Play Date UTC"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : null);
        }
        var lists = new List<(string, List<string>)>(); foreach (var l in top.GetValueOrDefault("Playlists") as List<object> ?? []) { if (l is not Dictionary<string, object> p || p.ContainsKey("Master") || p.ContainsKey("Distinguished Kind") || p.GetValueOrDefault("Folder") is true || p.GetValueOrDefault("Name") is not string name || p.GetValueOrDefault("Playlist Items") is not List<object> items) continue; var ids = items.OfType<Dictionary<string, object>>().Select(i => i.GetValueOrDefault("Track ID") as string).OfType<string>().Where(songs.ContainsKey).ToList(); if (ids.Count > 0) lists.Add((name, ids)); } return (lists, songs);
    }
    /// <summary>One value of a property list; the reader ends up behind it.</summary>
    static object Value(System.Xml.XmlReader x)
    {
        var kind = x.LocalName; if (kind is "true" or "false") { x.Skip(); return kind == "true"; } if (kind is not ("dict" or "array")) return x.ReadElementContentAsString(); bool none = x.IsEmptyElement; x.Read(); if (kind == "array") { var l = new List<object>(); if (none) return l; while (x.NodeType == System.Xml.XmlNodeType.Element) l.Add(Value(x)); x.ReadEndElement(); return l; }
        var d = new Dictionary<string, object>(); if (none) return d; while (x.NodeType == System.Xml.XmlNodeType.Element) { var key = x.ReadElementContentAsString(); if (x.NodeType != System.Xml.XmlNodeType.Element) break; d[key] = Value(x); } x.ReadEndElement(); return d;
    }
}
