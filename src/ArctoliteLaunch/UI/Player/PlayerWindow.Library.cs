using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Apps.Player;
using Arctolite.Services;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player's library on the home page: Movies and Shows from your folders (the Videos folder until you
/// pick some), with watched marks, progress bars and posters: local poster.jpg / folder.jpg / "Film-poster.jpg",
/// Windows' thumbnail of the file (embedded cover art or a frame), and, only if you switch it on, free pictures
/// and years from Wikipedia (keyless, cached, at most one request a second).
/// </summary>
public sealed partial class PlayerWindow
{
    // One scan shared by every player window (folders → index); rescanned on request or when the folders change.
    static LibraryIndex? _libIndex;
    static string _libIndexFor = "";
    static Task<LibraryIndex>? _libScan;
    static WikiMetadata? _wiki;
    static readonly object LibGate = new();

    readonly StackPanel _libContent = new();
    TextBlock _libStatus = null!;
    ChoiceChips _libTabs = null!;
    ShowEntry? _openShow;
    CancellationTokenSource? _wikiCts;

    IReadOnlyList<string> LibraryRoots => _s.LibraryFolders.Count > 0 ? _s.LibraryFolders : new[] { Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) };

    static WikiMetadata Wiki { get { lock (LibGate) return _wiki ??= new WikiMetadata(PlayerEngine.DataDir); } }

    void BuildLibrary()
    {
        var head = new WrapPanel { Margin = new Thickness(0, 18, 0, 10) };
        var title = Ui.Text("Library", 20, Brushes.White, FontWeights.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(0, 0, 18, 8);
        head.Children.Add(title);
        _libTabs = new ChoiceChips(new[] { "Movies", "Shows" }, Math.Clamp(_s.LibraryTab, 0, 1)) { Margin = new Thickness(0, 0, 18, 8), VerticalAlignment = VerticalAlignment.Center };
        _libTabs.SelectionChanged += i => { _s.LibraryTab = i; _saveQuietly(); _openShow = null; ShowLibrary(); };
        head.Children.Add(_libTabs);
        var folders = new GlassButton(Glyph.Folder, "Folders and posters…") { Margin = new Thickness(0, 0, 8, 8) };
        folders.Click += () => _ = ShowLibrarySettings();
        head.Children.Add(folders);
        var rescan = new GlassButton(Glyph.Refresh, "Rescan") { Margin = new Thickness(0, 0, 8, 8) };
        rescan.Click += () => RefreshLibrary(force: true);
        head.Children.Add(rescan);
        _homeStack.Children.Add(head);
        _libStatus = Ui.Text("", 14, Brushes.White, wrap: true);
        _libStatus.Tag = "sub";
        _libStatus.Margin = new Thickness(0, 0, 0, 10);
        _homeStack.Children.Add(_libStatus);
        _homeStack.Children.Add(_libContent);
    }

    void RefreshLibrary() => RefreshLibrary(force: false);

    /// <summary>Shows the library (from the last scan at once), scanning the folders in the background when needed.</summary>
    void RefreshLibrary(bool force)
    {
        var roots = LibraryRoots.ToList();
        var key = string.Join("|", roots).ToLowerInvariant();
        Task<LibraryIndex> scan;
        bool haveIndex;
        lock (LibGate)
        {
            haveIndex = _libIndex is not null && _libIndexFor == key;
            if (!force && haveIndex) { scan = null!; }
            else
            {
                if (force || _libScan is null || _libIndexFor != key || _libScan.IsCompleted)
                {
                    _libIndexFor = key;
                    _libScan = Task.Run(() =>
                    {
                        var videos = PlayerLibrary.ListVideos(roots, d => Directory.EnumerateFiles(d), d => Directory.EnumerateDirectories(d), f => PlayerEngine.IsMedia(f) && !PlayerEngine.IsAudio(f));
                        return PlayerLibrary.Build(videos, File.Exists);
                    });
                }
                scan = _libScan;
            }
        }
        if (!force && haveIndex) { ShowLibrary(); return; }
        _libStatus.Text = "Looking through your folders…";
        _libContent.Children.Clear();
        scan.ContinueWith(t =>
        {
            if (_closed) return;
            if (t.IsFaulted) { Log.Warn("Player library: " + t.Exception?.GetBaseException().Message); _libStatus.Text = "Couldn't read the library folders."; return; }
            lock (LibGate) if (ReferenceEquals(scan, _libScan)) _libIndex = t.Result;
            if (HomeShown) ShowLibrary();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void ShowLibrary()
    {
        _libContent.Children.Clear();
        _wikiCts?.Cancel();
        _wikiCts = null;
        var index = _libIndex;
        if (index is null) return;
        if (_openShow is { } open) { ShowShowPage(index.Shows.FirstOrDefault(s => s.Key == open.Key) ?? open); return; }
        if (_s.LibraryOnline && _wiki is null)
        {
            // Its cache is read from disk once, in the background; then the tiles are drawn again with it.
            _ = Task.Run(() => Wiki).ContinueWith(_ => { if (HomeShown && !_closed) ShowLibrary(); }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        var wiki = _s.LibraryOnline ? _wiki : null;
        var lookups = new List<(string title, int? year, bool show, Image img)>();
        var wrap = new WrapPanel();
        if (_s.LibraryTab == 0)
        {
            _libStatus.Text = index.Movies.Count == 0 ? $"No movies found in {FoldersText()}. Tap “Folders and posters…” to add folders." : $"{index.Movies.Count} movies · {FoldersText()}";
            foreach (var m in index.Movies.Take(2000))
            {
                bool watched = WatchHistory.IsWatched(_s, m.Path);
                var path = m.Path;
                var cached = _s.LibraryOnline && m.Poster is null ? wiki?.Cached(m.Title, m.Year, false) : null;
                Image? img = null;
                var card = VideoCard(path, WatchHistory.Progress(_s, path), MovieDetail(m.Year ?? cached?.Year, path), removable: false, width: 220, title: m.Title,
                    poster: m.Poster ?? (cached is { PosterFile.Length: > 0 } c ? c.PosterFile : null),
                    corner: WatchedCorner(path, watched), picture: i => img = i);
                wrap.Children.Add(card);
                if (wiki is not null && m.Poster is null && cached is null && img is not null) lookups.Add((m.Title, m.Year, false, img));
            }
        }
        else
        {
            _libStatus.Text = index.Shows.Count == 0 ? $"No shows found in {FoldersText()}. Episodes are recognised by names like S01E02, 1x02 or “Episode 2”, or Season folders." : $"{index.Shows.Count} shows · {FoldersText()}";
            foreach (var show in index.Shows)
            {
                int total = show.Episodes.Count, seen = show.Episodes.Count(e => WatchHistory.IsWatched(_s, e.Path));
                var s = show;
                var cached = _s.LibraryOnline && show.Poster is null ? wiki?.Cached(show.Name, null, true) : null;
                Image? img = null;
                var card = VideoCard(show.Episodes[0].Path, total == 0 ? 0 : seen / (double)total,
                    $"{total} episode{(total == 1 ? "" : "s")}" + (seen == total ? " · all watched" : seen > 0 ? $" · {total - seen} to watch" : ""),
                    removable: false, width: 220, title: show.Name, onClick: () => { _openShow = s; ShowLibrary(); },
                    poster: show.Poster ?? (cached is { PosterFile.Length: > 0 } c ? c.PosterFile : null), picture: i => img = i);
                wrap.Children.Add(card);
                if (wiki is not null && show.Poster is null && cached is null && img is not null) lookups.Add((show.Name, null, true, img));
            }
        }
        _libContent.Children.Add(wrap);
        if (lookups.Count > 0) _ = LookUpOnline(lookups);
    }

    string FoldersText()
    {
        var names = LibraryRoots.Select(r => Path.GetFileName(r.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : r).ToList();
        return names.Count <= 2 ? string.Join(" and ", names) : $"{names.Count} folders";
    }

    string MovieDetail(int? year, string path)
    {
        var parts = new List<string>();
        if (year is { } y) parts.Add(y.ToString(CultureInfo.InvariantCulture));
        if (WatchHistory.IsWatched(_s, path)) parts.Add("Watched");
        else if (WatchHistory.PositionFor(_s, path) is { } p) parts.Add(p.LengthMs > 0 ? $"{(int)Math.Ceiling(Math.Max(0, p.LengthMs - p.Ms) / 60_000.0)} min left" : "Started");
        return parts.Count == 0 ? "Not watched" : string.Join(" · ", parts);
    }

    (string, string, Action) WatchedCorner(string path, bool watched) =>
        (watched ? "" : Glyph.Check, watched ? "Mark as not watched" : "Mark as watched", () =>
        {
            WatchHistory.SetWatched(_s, path, !watched, DateTime.UtcNow);
            _saveQuietly();
            ShowLibrary();
            Flash(watched ? "Marked as not watched" : "Marked as watched");
        });

    /// <summary>Wikipedia look-ups for tiles without a local poster: one at a time (the client throttles to 1/s).</summary>
    async Task LookUpOnline(List<(string title, int? year, bool show, Image img)> items)
    {
        var cts = new CancellationTokenSource();
        _wikiCts = cts;
        foreach (var (title, year, show, img) in items.Take(200))
        {
            if (cts.IsCancellationRequested || _closed || !HomeShown) return;
            WikiMatch? m;
            try { m = await Task.Run(() => Wiki.LookUpAsync(title, year, show, cts.Token)); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { Log.Warn("Player library (Wikipedia): " + ex.Message); return; }
            if (m is { PosterFile.Length: > 0 } && !cts.IsCancellationRequested) LoadPicture(img, m.PosterFile);
        }
    }

    // ───────── one show ─────────

    void ShowShowPage(ShowEntry show)
    {
        _libContent.Children.Clear();
        _libStatus.Text = "";
        var head = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        var back = new GlassButton(Glyph.Back, "Shows") { Margin = new Thickness(0, 0, 14, 8) };
        back.Click += () => { _openShow = null; ShowLibrary(); };
        head.Children.Add(back);
        var name = Ui.Text(show.Name, 24, _p.Text, FontWeights.SemiBold);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Margin = new Thickness(0, 0, 18, 8);
        head.Children.Add(name);
        if (PlayerLibrary.NextToWatch(show, p => WatchHistory.IsWatched(_s, p)) is { } next)
        {
            bool started = WatchHistory.PositionFor(_s, next.Path) is not null;
            var play = new GlassButton(Glyph.Play, (started ? "Continue " : "Play ") + next.Info.Code, accent: true) { Margin = new Thickness(0, 0, 8, 8), MinHeight = 52 };
            play.Click += () => PlayFromHome(next.Path);
            head.Children.Add(play);
        }
        bool allSeen = show.Episodes.All(e => WatchHistory.IsWatched(_s, e.Path));
        var all = new GlassButton(allSeen ? "" : Glyph.Check, allSeen ? "Mark all as not watched" : "Mark all as watched") { Margin = new Thickness(0, 0, 8, 8) };
        all.Click += () =>
        {
            foreach (var e in show.Episodes) WatchHistory.SetWatched(_s, e.Path, !allSeen, DateTime.UtcNow);
            _saveQuietly();
            ShowLibrary();
        };
        head.Children.Add(all);
        _libContent.Children.Add(head);

        foreach (var season in show.Episodes.GroupBy(e => e.Info.Season).OrderBy(g => g.Key))
        {
            var sh = Ui.Text($"Season {season.Key}", 17, _p.Text, FontWeights.SemiBold);
            sh.Margin = new Thickness(0, 12, 0, 8);
            _libContent.Children.Add(sh);
            foreach (var ep in season) _libContent.Children.Add(EpisodeRow(ep));
        }
    }

    FrameworkElement EpisodeRow(ShowEpisode ep)
    {
        bool watched = WatchHistory.IsWatched(_s, ep.Path);
        double progress = WatchHistory.Progress(_s, ep.Path);
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8), MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 420 };
        var mark = new GlassButton(watched ? "" : Glyph.Check, null, circle: true, glyphSize: 15) { Width = 52, Height = 52, MinWidth = 52, MinHeight = 52, Margin = new Thickness(10, 0, 0, 0) };
        var markName = watched ? "Mark as not watched" : "Mark as watched";
        AutomationProperties.SetName(mark, markName + ": " + ep.Info.Code);
        mark.ToolTip = markName;
        mark.Click += () => { WatchHistory.SetWatched(_s, ep.Path, !watched, DateTime.UtcNow); _saveQuietly(); ShowLibrary(); };
        DockPanel.SetDock(mark, Dock.Right);
        row.Children.Add(mark);

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 10, 16, 10) };
        var t = Ui.Text(ep.Info.Code + (ep.Info.Title is { Length: > 0 } ti ? " · " + ti : ""), 16, _p.Text, FontWeights.SemiBold);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        texts.Children.Add(t);
        string detailText = watched ? "Watched" : MovieDetail(null, ep.Path);
        if (detailText == "Not watched") detailText = Path.GetFileName(ep.Path);
        var detail = Ui.Text(detailText, 13, _p.SubText);
        detail.Tag = "sub";
        detail.TextTrimming = TextTrimming.CharacterEllipsis;
        texts.Children.Add(detail);
        if (progress > 0 && progress < 1)
        {
            var track = new Grid { Height = 4, Margin = new Thickness(0, 6, 0, 0), Width = 220, HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80)) };
            track.Children.Add(new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = 220 * progress, Background = CustomAccent ?? Theme.AccentBrush });
            texts.Children.Add(track);
        }
        var body = new GlassButton(null) { Child = texts, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0), CornerRadius = new CornerRadius(14), Opacity = watched ? 0.75 : 1 };
        body.SetRest(_p.Card);
        AutomationProperties.SetName(body, "Play " + ep.Info.Code + (ep.Info.Title is { Length: > 0 } tt ? ", " + tt : ""));
        body.Click += () => PlayFromHome(ep.Path);
        row.Children.Add(body);
        return row;
    }

    // ───────── folders and posters ─────────

    async Task ShowLibrarySettings()
    {
        CloseMenu();
        var before = string.Join("|", _s.LibraryFolders);
        bool onlineBefore = _s.LibraryOnline;
        await _sheets.Show<bool?>(done =>
        {
            var page = new StackPanel();
            page.Children.Add(SheetHost.Header("Library folders and posters", "Movies and shows come from these folders and the folders inside them."));
            var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            void Fill()
            {
                list.Children.Clear();
                if (_s.LibraryFolders.Count == 0)
                    list.Children.Add(Ui.Text("Using your Videos folder until you add folders.", 14, Theme.SubText, wrap: true));
                foreach (var f in _s.LibraryFolders.ToList())
                {
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                    var remove = new GlassButton(Glyph.Delete, "Remove") { MinHeight = 48 };
                    AutomationProperties.SetName(remove, "Remove " + f);
                    var folder = f;
                    remove.Click += () => { _s.LibraryFolders.Remove(folder); Fill(); };
                    DockPanel.SetDock(remove, Dock.Right);
                    row.Children.Add(remove);
                    var name = Ui.Text(f, 15, Theme.Text);
                    name.VerticalAlignment = VerticalAlignment.Center;
                    name.TextTrimming = TextTrimming.CharacterEllipsis;
                    row.Children.Add(name);
                    list.Children.Add(row);
                }
            }
            Fill();
            page.Children.Add(list);
            var add = new GlassButton(Glyph.Add, "Add a folder…", accent: true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
            add.Click += () =>
            {
                var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "A folder with movies or shows", Multiselect = true };
                if (dlg.ShowDialog(this) != true) return;
                foreach (var f in dlg.FolderNames) if (!_s.LibraryFolders.Contains(f, StringComparer.OrdinalIgnoreCase)) _s.LibraryFolders.Add(f);
                Fill();
            };
            page.Children.Add(add);

            var head = Ui.Text("Posters", 15, Theme.Text, FontWeights.SemiBold);
            head.Margin = new Thickness(0, 18, 0, 4);
            page.Children.Add(head);
            page.Children.Add(Ui.Text("Pictures come from poster.jpg, folder.jpg or “Film name-poster.jpg” next to the videos, else from the video itself.", 12.5, Theme.SubText, wrap: true));
            var row2 = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var sw = new ToggleSwitch(_s.LibraryOnline);
            sw.Toggled += v => _s.LibraryOnline = v;
            DockPanel.SetDock(sw, Dock.Right);
            row2.Children.Add(sw);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.Text("Look up years and pictures on Wikipedia", 15));
            sp.Children.Add(Ui.Text("Online, off until you switch it on. Sends only titles (never file paths) to en.wikipedia.org, at most one a second, and keeps the answers on this PC. Only freely licensed pictures (Wikimedia Commons) are used, so many films have none.", 12, Theme.SubText, wrap: true));
            row2.Children.Add(sp);
            page.Children.Add(row2);
            var forget = new GlassButton(Glyph.Delete, "Forget downloaded pictures") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            forget.Click += () => { _ = Task.Run(() => Wiki.Clear()); Flash("Forgotten"); };
            page.Children.Add(forget);

            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            var dock = new DockPanel();
            var buttons = SheetHost.Buttons(ok);
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            dock.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            return dock;
        }, 600);
        _saveQuietly();
        if (before != string.Join("|", _s.LibraryFolders)) RefreshLibrary(force: true);
        else if (onlineBefore != _s.LibraryOnline) ShowLibrary();
    }
}
