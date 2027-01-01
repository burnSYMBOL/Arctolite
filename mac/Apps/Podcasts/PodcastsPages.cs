using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>Arctolite Podcasts' pages: Listen Now, Library, Discover, Downloads, a show and an episode.</summary>
public sealed partial class PodcastsWindow
{
    readonly Dictionary<string, Border> _downloadBars = new();
    readonly Dictionary<string, TextBlock> _downloadLabels = new();

    ScrollViewer Page(UIElement content) => Kit.Scroller(content);

    StackPanel PageStack() => new() { Margin = new Thickness(24, 4, 24, 170) };

    // ───────── Listen Now ─────────

    FrameworkElement BuildListenNow()
    {
        var s = PageStack();
        if (Store.Loaded && Store.Shows.Count == 0 && _queue.Count == 0 && _player.Episode is null && !PodcastLibrary.InProgress(Store.AllEpisodes).Any())
        {
            s.Children.Add(Welcome());
            return Page(s);
        }
        var progress = PodcastLibrary.InProgress(Store.AllEpisodes).Where(e => e.Id != _player.Episode?.Id).Take(8).ToList();
        if (_player.Episode is { } cur)
        {
            s.Children.Add(Section("Now Playing"));
            s.Children.Add(EpisodeRow(cur, showArt: true));
        }
        if (_queue.Count > 0)
        {
            var head = new DockPanel();
            var clear = Text("Clear", 15, weight: FontWeights.SemiBold);
            clear.Margin = new Thickness(0, 22, 0, 10);
            clear.VerticalAlignment = VerticalAlignment.Bottom;
            Kit.Pressable(clear, () => { _queue.Clear(); SaveState(); RefreshPage(); UpdateMini(); });
            DockPanel.SetDock(clear, Dock.Right);
            head.Children.Add(clear);
            head.Children.Add(Section("Up Next"));
            s.Children.Add(head);
            foreach (var id in _queue.Items.ToList())
                if (Store.Episode(id) is { } e) s.Children.Add(EpisodeRow(e, showArt: true));
        }
        if (progress.Count > 0)
        {
            s.Children.Add(Section("Continue Listening"));
            foreach (var e in progress) s.Children.Add(EpisodeRow(e, showArt: true));
        }
        var latest = PodcastLibrary.Latest(Store.FollowedEpisodes.Where(e => e.Position <= 5 && e.Id != _player.Episode?.Id && !_queue.Contains(e.Id)), 40).ToList();
        s.Children.Add(Section("New Episodes"));
        if (!Store.Loaded) s.Children.Add(Text("Loading…", 15, sub: true));
        else if (latest.Count == 0) s.Children.Add(Text("You've heard everything. New episodes appear here.", 15, sub: true, wrap: true));
        foreach (var e in latest) s.Children.Add(EpisodeRow(e, showArt: true));
        return Page(s);
    }

    FrameworkElement Welcome()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 520, Margin = new Thickness(0, 60, 0, 0) };
        s.Children.Add(Ui.Icon(Podcast, 64, AccentBrush));
        var h = Text("Welcome to Podcasts", 26, weight: FontWeights.Bold);
        h.HorizontalAlignment = HorizontalAlignment.Center;
        h.Margin = new Thickness(0, 18, 0, 8);
        s.Children.Add(h);
        var t = Text("Find shows in Discover (Apple's charts and search), follow any show by its feed address, or bring your subscriptions from another app as an OPML file.", 16, sub: true, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        s.Children.Add(t);
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0) };
        var a = Pill(Discover, "Discover", () => SelectTab(2), filled: true);
        a.Margin = new Thickness(6);
        var b = Pill(Feed, "Add by Address", FollowByAddress);
        b.Margin = new Thickness(6);
        var c = Pill(G.Import, "Import OPML", ImportOpml);
        c.Margin = new Thickness(6);
        row.Children.Add(a);
        row.Children.Add(b);
        row.Children.Add(c);
        s.Children.Add(row);
        return s;
    }

    // ───────── Library ─────────

    FrameworkElement BuildLibrary()
    {
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        if (Store.Loaded && Store.Shows.Count == 0 && !Store.AllEpisodes.Any() && Store.Settings.Playlists.Count == 0)
        {
            var s = PageStack();
            s.Children.Add(Welcome());
            return Page(s);
        }
        int newEps = Store.Shows.Sum(x => x.NewCount);
        header.Children.Add(Text($"{Store.Shows.Count} show{(Store.Shows.Count == 1 ? "" : "s")}" + (newEps > 0 ? $" · {newEps} new episode{(newEps == 1 ? "" : "s")}" : "") + (Store.Refreshing ? " · checking for new episodes…" : ""), 14, sub: true));
        var tools = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        int marks = Store.Bookmarks.CountFor();
        var toolList = new List<(string, string, Action)> { (Feed, "Add by Address", FollowByAddress), (G.Import, "Import", ImportOpml), ("sf:square.and.arrow.up", "Export", ExportOpml) };
        toolList.Insert(0, ("sf:clock.arrow.circlepath", "History", OpenHistory));
        toolList.Insert(0, (ListGlyph, "Playlists", OpenPlaylists));
        toolList.Insert(1, (BookmarkGlyph, marks > 0 ? $"Bookmarks ({marks})" : "Bookmarks", () => OpenBookmarks(null)));
        foreach (var (glyph, text, act) in toolList)
        {
            var p = Pill(glyph, text, act);
            p.Margin = new Thickness(0, 0, 10, 8);
            tools.Children.Add(p);
        }
        header.Children.Add(tools);
        var bar = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        GlassButton? sort = null;
        sort = Pill(Glyph.Sort, LibrarySorts[Math.Clamp(Store.Settings.LibrarySort, 0, 2)], () => ShowMenu(LibrarySorts.Select((n, i) => new MenuItemSpec(i == Store.Settings.LibrarySort ? Check : "", n, () => { Store.Settings.LibrarySort = i; Store.SaveSettingsSoon(); RefreshPage(); })).ToList(), sort, "Order of your shows"));
        AutomationProperties.SetName(sort, "Order of your shows");
        DockPanel.SetDock(sort, Dock.Right);
        bar.Children.Add(sort);
        var find = _libraryBox = new GlassTextBox("Search your shows and episodes", _libraryQuery, 15) { MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 280 };
        bar.Children.Add(find);
        header.Children.Add(bar);
        var grid = new VirtualGrid { Header = header };
        var none = Text("", 15, sub: true, wrap: true);
        none.Margin = new Thickness(0, 16, 0, 0);
        header.Children.Add(none);
        void Fill()
        {
            var q = _libraryQuery;
            var shows = LibraryOrder().Where(x => q.Length == 0 || x.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) || (x.Author ?? "").Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (q.Length == 0) { none.IsVisible = shows.Count == 0; none.Text = "You don't follow any shows yet. Discover has Apple's charts and search."; grid.Set(shows.Count, i => ShowTile(shows[i]), w => w + 58, 170, 18); return; }
            var eps = Store.AllEpisodes.Where(e => PodcastLibrary.Matches(e, q)).OrderByDescending(e => e.Published).Take(300).ToList();
            none.IsVisible = true; none.Text = shows.Count + eps.Count == 0 ? "Nothing in your library matches. Discover searches all of Apple's directory." : (shows.Count > 0 ? shows.Count + (shows.Count == 1 ? " show" : " shows") + ", " : "") + eps.Count + (eps.Count == 1 ? " episode" : " episodes");
            grid.Set(shows.Count + eps.Count, i => i < shows.Count ? ShowRow(shows[i]) : EpisodeRow(eps[i - shows.Count], showArt: true), _ => 104);
        }
        find.Box.TextChanged += (_, _) => { _libraryQuery = find.Text.Trim(); Fill(); };
        Fill();
        return grid;
    }

    FrameworkElement ShowTile(Podcast show)
    {
        var g = new Grid { Background = Brushes.Transparent };
        g.RowDefinitions.Add(new RowDefinition());
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });
        var art = Kit.ArtBox(P, 12, Podcast, 40);
        SetArt(art, show.ArtworkUrl, 360);
        g.Children.Add(art);
        if (show.NewCount > 0)
        {
            var badge = new Border
            {
                Background = AccentBrush, CornerRadius = new CornerRadius(12), MinWidth = 24, Height = 24, Padding = new Thickness(7, 0, 7, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0),
                Child = new TextBlock { Text = show.NewCount > 99 ? "99+" : show.NewCount.ToString(), Foreground = OnAccentBrush, FontWeight = FontWeights.Bold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center },
            };
            AutomationProperties.SetName(badge, show.NewCount + " new");
            g.Children.Add(badge);
        }
        if (show.Error is not null)
        {
            var warn = new Border { Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x30, 0x30, 0x30)), CornerRadius = new CornerRadius(12), Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 8, 0, 0), Child = Ui.Icon("", 13, Brushes.White), ToolTip = show.Error };
            g.Children.Add(warn);
        }
        var names = new StackPanel { Margin = new Thickness(2, 6, 2, 0) };
        var t = Text(show.Title, 15, weight: FontWeights.SemiBold);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(t);
        var a = Text(show.Author ?? "", 13, sub: true);
        a.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(a);
        Grid.SetRow(names, 1);
        g.Children.Add(names);
        AutomationProperties.SetName(g, show.Title + (show.NewCount > 0 ? $", {show.NewCount} new" : ""));
        Kit.Pressable(g, () => OpenShow(show), () => ShowMenuFor(show, g));
        return g;
    }

    // ───────── Discover ─────────

    GlassTextBox? _searchBox;
    string _query = "";
    List<DirectoryShow>? _results; readonly Dictionary<int, List<DirectoryShow>> _tops = new(); int _genre; ChoiceChips? _chipRow; List<DirectoryShow>? _top => _tops.GetValueOrDefault(_genre);
    string? _discoverError;
    CancellationTokenSource? _searchCts;
    VirtualGrid? _discoverGrid;
    TextBlock? _discoverStatus;

    FrameworkElement BuildDiscover()
    {
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        var box = _searchBox = new GlassTextBox("Search, or paste a feed address", _query, 17) { MinWidth = 480, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => { timer.Stop(); RunSearch(box.Text); };
        box.Box.TextChanged += (_, _) => { timer.Stop(); timer.Start(); };
        box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { timer.Stop(); RunSearch(box.Text, enter: true); e.Handled = true; } };
        header.Children.Add(box);
        var what = Kit.Segmented(P, ["Shows", "Episodes"], _findEpisodes ? 1 : 0, i => { _findEpisodes = i == 1; if (_query.Length > 0) RunSearch(_query, enter: true); else FillDiscover(); });
        what.Width = 260; what.HorizontalAlignment = HorizontalAlignment.Left; what.Margin = new Thickness(0, 12, 0, 0);
        header.Children.Add(what);
        var names = PodcastDirectory.Categories; _chipRow = new ChoiceChips(["All", .. names.Select(c => c.Name)], 1 + names.ToList().FindIndex(c => c.Id == _genre)) { Margin = new Thickness(0, 8, 0, 0) }; _chipRow.SelectionChanged += i => { _genre = i == 0 ? 0 : names[i - 1].Id; _discoverError = null; FillDiscover(); if (!_tops.ContainsKey(_genre)) _ = LoadTop(); }; header.Children.Add(_chipRow);
        _discoverStatus = Text("", 14, sub: true, wrap: true);
        _discoverStatus.Margin = new Thickness(0, 12, 0, 0);
        header.Children.Add(_discoverStatus);
        var grid = new VirtualGrid { Header = header };
        _discoverGrid = grid;
        FillDiscover();
        if (_top is null && _discoverError is null) _ = LoadTop();
        box.Loaded += (_, _) => { if (_query.Length > 0) box.Box.CaretIndex = box.Box.Text.Length; };
        return grid;
    }

    void FillDiscover()
    {
        if (_discoverGrid is null || _discoverStatus is null) return;
        if (_chipRow is { } chips) chips.IsVisible = _query.Length == 0 && !_findEpisodes;
        if (_findEpisodes)
        {
            var f = _found ?? new(); _discoverStatus.Text = _discoverError ?? (_query.Length == 0 ? "Search for a person, a subject or an episode's name." : _found is null ? "Searching…" : f.Count == 0 ? "No episodes found. Try other words." : f.Count == 1 ? "1 episode" : $"{f.Count} episodes");
            _discoverGrid.Set(f.Count, i => FoundRow(f[i]), _ => 104); return;
        }
        var list = _query.Length > 0 ? _results : _top;
        _discoverStatus.Text = _discoverError ?? (_query.Length > 0
            ? (_results is null ? "Searching…" : _results.Count == 0 ? "No shows found. Try other words, or paste the show's feed address." : $"{_results.Count} shows")
            : (_top is null ? "Loading the top shows…" : _top.Count == 0 ? "Apple has no chart for this here." : $"Top shows in {(_genre == 0 ? "" : PodcastDirectory.Categories.First(c => c.Id == _genre).Name + ", ")}{RegionName(Store.Country)}"));
        var items = list ?? new List<DirectoryShow>();
        _discoverGrid.Set(items.Count, i => DirectoryTile(items[i]), w => w + 58, 170, 18);
    }

    static string RegionName(string code)
    {
        try { return new System.Globalization.RegionInfo(code).DisplayName; } catch { return code; }
    }

    async Task LoadTop()
    {
        int g = _genre; try
        {
            var list = g == 0 ? await Store.TopAsync() : await Store.TopInAsync(g); if (list.Count > 0 || g != 0) _tops[g] = list;
            if (g != _genre) return; if (_query.Length == 0) _discoverError = null;
        }
        catch (Exception ex) { if (g != _genre || _query.Length > 0) return; _discoverError = "The charts couldn't be loaded: " + PodcastWeb.Kind(ex); }
        FillDiscover();
    }

    async void RunSearch(string text, bool enter = false)
    {
        var q = text.Trim();
        if (q == _query && !enter) return;
        _query = q;
        _searchCts?.Cancel();
        _results = null;
        _found = null;
        _discoverError = null;
        if (q.Length == 0) { FillDiscover(); return; }
        // A feed address follows that show directly.
        if ((q.StartsWith("http", StringComparison.OrdinalIgnoreCase) || q.StartsWith("feed:", StringComparison.OrdinalIgnoreCase) || q.StartsWith("podcast:", StringComparison.OrdinalIgnoreCase)) && PodcastOpml.NormaliseTyped(q) is { } url)
        {
            if (enter) OpenTyped(url);
            else { _results = new(); FillDiscover(); _discoverStatus!.Text = "Press Enter to open this feed."; }
            return;
        }
        FillDiscover();
        var cts = _searchCts = new CancellationTokenSource();
        try
        {
            if (_findEpisodes) { var f = await Store.SearchEpisodesAsync(q, cts.Token); if (cts.IsCancellationRequested) return; _found = f; }
            else
            {
                var r = await Store.SearchAsync(q, cts.Token);
                if (cts.IsCancellationRequested) return;
                _results = r;
            }
        }
        catch (Exception ex) when (!cts.IsCancellationRequested) { _discoverError = "Search didn't work: " + PodcastWeb.Kind(ex); _results = new(); _found = new(); }
        catch { return; }
        FillDiscover();
    }

    FrameworkElement DirectoryTile(DirectoryShow d)
    {
        var g = new Grid { Background = Brushes.Transparent };
        g.RowDefinitions.Add(new RowDefinition());
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });
        var art = Kit.ArtBox(P, 12, Podcast, 40);
        SetArt(art, d.Artwork, 360);
        g.Children.Add(art);
        if (d.FeedUrl is { } f && Store.IsFollowed(f))
        {
            var mark = new Border { Background = AccentBrush, CornerRadius = new CornerRadius(12), Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0), Child = Ui.Icon(Check, 12, OnAccentBrush) };
            AutomationProperties.SetName(mark, "Following");
            g.Children.Add(mark);
        }
        var names = new StackPanel { Margin = new Thickness(2, 6, 2, 0) };
        var t = Text(d.Title, 15, weight: FontWeights.SemiBold);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(t);
        var a = Text(d.Author.Length > 0 ? d.Author : d.Genre ?? "", 13, sub: true);
        a.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(a);
        Grid.SetRow(names, 1);
        g.Children.Add(names);
        AutomationProperties.SetName(g, d.Title + ", " + d.Author);
        Kit.Pressable(g, () => OpenDirectory(d));
        return g;
    }

    async void OpenDirectory(DirectoryShow d)
    {
        var feed = d.FeedUrl;
        if (feed is null)
        {
            try { feed = (await Store.LookupAsync(d.Id))?.FeedUrl; }
            catch (Exception ex) { Toast("Couldn't open this show: " + PodcastWeb.Kind(ex)); return; }
            if (feed is null) { Toast("This show has no public feed."); return; }
        }
        OpenFeed(feed, d with { FeedUrl = feed });
    }

    // ───────── Downloads ─────────

    FrameworkElement BuildDownloads()
    {
        var s = PageStack();
        long used = Store.DownloadedBytes();
        var limit = Store.Settings.StorageLimitGb;
        s.Children.Add(Text($"Using {DownloadPlanner.Size(used)}" + (limit > 0 ? $" of {limit:0.#} GB" : "") + " · " + (Store.Settings.AutoDownload > 0 ? $"newest {Store.Settings.AutoDownload} of each show download automatically" + (Store.Settings.AutoDownloadUnmeteredOnly ? " on Wi-Fi" : "") + (Store.Settings.AutoDownloadOnAcOnly ? " when plugged in" : "") : "automatic downloads are off"), 14, sub: true, wrap: true));
        var tools = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        var played = Pill(Trash, "Remove Played", () =>
        {
            foreach (var e in Store.AllEpisodes.Where(e => e.File is not null && e.Played).ToList()) Store.DeleteDownload(e, byUser: false);
        });
        played.Margin = new Thickness(0, 0, 10, 8);
        tools.Children.Add(played);
        var settings = Pill(G.Settings, "Download Settings", ShowSettings);
        settings.Margin = new Thickness(0, 0, 10, 8);
        tools.Children.Add(settings);
        s.Children.Add(tools);
        var active = Store.Downloads.Values.ToList();
        if (active.Count > 0)
        {
            s.Children.Add(Section("Downloading"));
            foreach (var j in active) s.Children.Add(EpisodeRow(j.Episode, showArt: true));
        }
        var done = Store.AllEpisodes.Where(e => e.File is not null).OrderByDescending(e => e.Downloaded ?? e.Published).ToList();
        s.Children.Add(Section("Downloaded"));
        if (done.Count == 0) s.Children.Add(Text("Downloaded episodes play without the internet. Click the download button on any episode.", 15, sub: true, wrap: true));
        foreach (var e in done) s.Children.Add(EpisodeRow(e, showArt: true));
        return Page(s);
    }

    static string DownloadLabel(DownloadJob j) => !j.Started ? "Waiting…" : j.Total > 0 ? $"{DownloadPlanner.Size(j.Received)} of {DownloadPlanner.Size(j.Total)}" : DownloadPlanner.Size(j.Received);

    // ───────── episode rows ─────────

    FrameworkElement EpisodeRow(Episode e, bool showArt)
    {
        var show = Store.ShowOf(e);
        var row = new Grid { Background = Brushes.Transparent, MinHeight = 96 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = showArt ? new GridLength(72) : new GridLength(0) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (showArt)
        {
            var art = ArtTile(e.Image ?? show?.ArtworkUrl, 58, 8);
            art.HorizontalAlignment = HorizontalAlignment.Left;
            art.VerticalAlignment = VerticalAlignment.Top;
            art.Margin = new Thickness(0, 14, 0, 0);
            row.Children.Add(art);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 8, 10) };
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        if (e.IsNew && !e.Played)
        {
            var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = AccentBrush, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(dot, "New");
            top.Children.Add(dot);
        }
        var label = PodcastLibrary.Label(e);
        var when = e.Published.LocalDateTime;
        var dateText = when.Year == DateTime.Now.Year ? when.ToString("d MMM") : when.ToString("d MMM yyyy");
        top.Children.Add(Text((showArt && show is not null ? show.Title + " · " : "") + dateText + (label.Length > 0 ? " · " + label : ""), 13, sub: true));
        text.Children.Add(top);
        var title = Text(e.Title, 16, weight: FontWeights.SemiBold, wrap: true);
        title.MaxHeight = 44;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        if (e.Played) title.Opacity = 0.6;
        text.Children.Add(title);
        var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        bool current = _player.Episode?.Id == e.Id;
        string status = e.Played ? "Played" : current ? "Playing · " + Playback.LengthOrLeft(_player.Position, _player.Duration) : Playback.LengthOrLeft(e.Position, e.Duration);
        if (e.File is not null) { var ic = Ui.Icon(Downloaded, 12, AccentBrush); ic.Margin = new Thickness(0, 0, 5, 0); meta.Children.Add(ic); }
        if (Store.IsStarred(e)) { var ic = Ui.Icon(Starred, 12, AccentBrush); ic.Margin = new Thickness(0, 0, 5, 0); meta.Children.Add(ic); }
        if (PodcastStore.IsVideo(e)) { var ic = Ui.Icon("sf:video.fill", 12, P.SubText); ic.Margin = new Thickness(0, 0, 5, 0); meta.Children.Add(ic); }
        if (_queue.Contains(e.Id)) { var ic = Ui.Icon(G.Queue, 12, AccentBrush); ic.Margin = new Thickness(0, 0, 5, 0); meta.Children.Add(ic); }
        meta.Children.Add(Text(status, 13, sub: true));
        text.Children.Add(meta);
        if (Store.Downloads.TryGetValue(e.Id, out var job))
        {
            var track = new Grid { Height = 4, Margin = new Thickness(0, 6, 40, 0), Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
            track.Children.Add(new Border { Background = P.Line, CornerRadius = new CornerRadius(2) });
            var bar = new Border { Background = AccentBrush, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 4 };
            track.Children.Add(bar);
            track.SizeChanged += (_, _) => bar.Width = Math.Max(4, track.ActualWidth * job.Fraction);
            _downloadBars[e.Id] = bar;
            text.Children.Add(track);
            var dl = Text(DownloadLabel(job), 12, sub: true);
            _downloadLabels[e.Id] = dl;
            text.Children.Add(dl);
        }
        else if (!e.Played && e.Position > 5 && e.Duration > 0)
        {
            var track = new Grid { Height = 3, Margin = new Thickness(0, 6, 40, 0), Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
            track.Children.Add(new Border { Background = P.Line, CornerRadius = new CornerRadius(1.5) });
            var bar = new Border { Background = AccentBrush, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left };
            track.Children.Add(bar);
            track.SizeChanged += (_, _) => bar.Width = track.ActualWidth * Math.Clamp(e.Position / e.Duration, 0, 1);
            text.Children.Add(track);
        }
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        bool playingThis = current && _player.IsPlaying, inQueue = _queue.Contains(e.Id);
        var play = IconButton(playingThis ? G.Pause : G.Play, playingThis ? "Pause" : "Play", () => { if (current) TogglePlay(); else Play(e); }, 46);
        play.SetForeground(AccentBrush);
        buttons.Children.Add(play);
        GlassButton? more = null;
        more = IconButton(G.More, "More for this episode", () => EpisodeMenu(e, more!), 44);
        buttons.Children.Add(more);
        Grid.SetColumn(buttons, 2);
        row.Children.Add(buttons);
        var sep = Separator(showArt ? 72 : 0);
        Grid.SetColumnSpan(sep, 3);
        row.Children.Add(sep);
        AutomationProperties.SetName(row, e.Title + ", " + status);
        Kit.Pressable(row, () => OpenEpisode(e), () => EpisodeMenu(e, row));
        // Swiped right: Up Next (or out of it). Left: played (or not). The ⋯ menu has both too.
        return new SwipeRow(row, P.Background,
            current ? null : inQueue ? new(G.Delete, "Remove", Color.FromRgb(0x8E, 0x8E, 0x93), () => { _queue.Remove(e.Id); SaveState(); RefreshPage(); UpdateMini(); Toast("Removed from Up Next"); }) : new(G.Queue, "Up Next", Color.FromRgb(0x5E, 0x5C, 0xE6), () => Queue(e, false)),
            new(e.Played ? Unplayed : Check, e.Played ? "Unplayed" : "Played", Color.FromRgb(0x1F, 0x8A, 0x3B), () => Store.SetPlayed(e, !e.Played)));
    }

    void EpisodeMenu(Episode e, FrameworkElement anchor)
    {
        var show = Store.ShowOf(e);
        bool inQueue = _queue.Contains(e.Id);
        var items = new List<MenuItemSpec>
        {
            new(G.Play, _player.Episode?.Id == e.Id ? "Playing" : e.Position > 5 && !e.Played ? "Resume" : "Play", () => Play(e), _player.Episode?.Id != e.Id),
            new(G.Next, "Play Next", () => Queue(e, true), _player.Episode?.Id != e.Id),
            inQueue ? new(G.Delete, "Remove from Up Next", () => { _queue.Remove(e.Id); SaveState(); RefreshPage(); })
                    : new(G.Queue, "Add to Up Next", () => Queue(e, false), _player.Episode?.Id != e.Id),
            new("-", "-", null),
            Store.IsDownloading(e) ? new(G.Close, "Cancel Download", () => Store.CancelDownload(e))
                : e.File is not null ? new(Trash, "Remove Download", () => Store.DeleteDownload(e))
                : new(Download, "Download", () => Store.Download(e)),
            new(e.Played ? Unplayed : Check, e.Played ? "Mark as Unplayed" : "Mark as Played", () => Store.SetPlayed(e, !e.Played)),
            new(Store.IsStarred(e) ? Starred : StarGlyph, Store.IsStarred(e) ? "Remove Star" : "Star", () => Store.Star(e, !Store.IsStarred(e))),
            new(ListGlyph, "Add to Playlist…", () => AddToPlaylist(e)),
            new("-", "-", null),
            new(G.Info, "Episode Details", () => OpenEpisode(e)),
        };
        if (show is not null && !(_stack.Count > 1 && _stack[^1].title == show.Title)) items.Add(new(Podcast, "Go to Show", () => OpenShow(show)));
        if (e.Link is { Length: > 0 } link) items.Add(new(G.Globe, "Open Episode Website", () => WebLinks.Open(link)));
        if (TalkName(e) is { } talk) items.Add(new(TalkGlyph, talk, () => OpenTranscript(e)));
        items.Add(new(ShareGlyph, "Share…", () => Share(e, null, anchor)));
        if (_player.Episode?.Id == e.Id && _player.Position > 5) items.Add(new(ShareGlyph, "Share from " + Playback.Clock(_player.Position) + "…", () => Share(e, _player.Position, anchor)));
        items.Add(new(G.Link, "Copy Link", () => { _ = Ui.Copy(this, e.Link ?? e.AudioUrl); Toast("Link copied"); }));
        ShowMenu(items, anchor, e.Title);
    }

    // ───────── a show ─────────

    sealed class ShowPage
    {
        public required string Url;
        public DirectoryShow? From;
        public (Podcast show, List<Episode> episodes)? Preview;
        public string? Error;
        /// <summary>It asks for a name and password.</summary>
        public bool Locked;
        public string Filter = "";
    }

    internal void OpenShow(Podcast show)
    {
        if (!Store.Follows(show)) { OpenFeed(show.FeedUrl, new DirectoryShow(0, show.Title, show.Author ?? "", show.FeedUrl, show.ArtworkUrl, null)); return; }
        var page = new ShowPage { Url = show.FeedUrl };
        Push(show.Title, () => BuildShow(page));
        Store.Seen(show);
    }

    /// <summary>A show by its feed: the followed one, or a preview downloaded now (follow from there).</summary>
    void OpenFeed(string url, DirectoryShow? from)
    {
        if (Store.FollowedByFeed(url) is { } followed) { OpenShow(followed); return; }
        var page = new ShowPage { Url = url, From = from };
        Push(from?.Title ?? "Podcast", () => BuildShow(page));
        _ = LoadPreview(page);
    }

    async Task LoadPreview(ShowPage page)
    {
        try { page.Preview = await Store.PreviewAsync(page.Url, page.From); }
        catch (Exception ex) { page.Error = PodcastWeb.Kind(ex); page.Locked = ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized }; }
        if (_stack.Count > 0 && _stack[^1].title is { } t)
        {
            if (page.Preview is { } p) _stack[^1] = (p.show.Title.Length > 0 ? p.show.Title : t, _stack[^1].build);
            RebuildPage();
        }
    }

    FrameworkElement BuildShow(ShowPage page)
    {
        var followed = Store.FollowedByFeed(page.Url);
        var show = followed ?? page.Preview?.show;
        if (show is null)
        {
            var s = PageStack();
            s.Children.Add(Text(page.Error is null ? "Loading the show…" : page.Locked ? (PodcastLogins.Has(page.Url) ? "This show didn't accept the name and password." : "This show asks for a name and password.") : "This show couldn't be loaded: " + page.Error, 16, sub: true, wrap: true));
            if (page.Locked)
            {
                var sign = Pill("sf:key", "Sign In…", async () => { if (!await SignIn(page.Url)) return; page.Error = null; page.Locked = false; RebuildPage(); _ = LoadPreview(page); }, filled: true); sign.HorizontalAlignment = HorizontalAlignment.Left; sign.Margin = new Thickness(0, 14, 0, 0); s.Children.Add(sign);
            }
            else if (page.Error is not null)
            {
                var retry = Pill(G.Refresh, "Try Again", () => { page.Error = null; RebuildPage(); _ = LoadPreview(page); });
                retry.HorizontalAlignment = HorizontalAlignment.Left;
                retry.Margin = new Thickness(0, 14, 0, 0);
                s.Children.Add(retry);
            }
            return Page(s);
        }
        IEnumerable<Episode> eps = followed is not null ? Store.EpisodesOf(followed.Id) : page.Preview!.Value.episodes;
        var episodes = PodcastLibrary.Ordered(eps, show.NewestFirst).ToList();
        if (page.Filter.Length > 0) episodes = episodes.Where(e => PodcastLibrary.Matches(e, page.Filter)).ToList();

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        var art = ArtTile(show.ArtworkUrl ?? page.From?.Artwork, Bounds.Width < 700 ? 120 : 180, 14);
        art.VerticalAlignment = VerticalAlignment.Top;
        top.Children.Add(art);
        var info = new StackPanel { Margin = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(Text(show.Title, 26, weight: FontWeights.Bold, wrap: true));
        if (show.Author is { Length: > 0 } author) info.Children.Add(Text(author, 16, sub: true, wrap: true));
        if (show.Categories.Count > 0) info.Children.Add(Text(string.Join(" · ", show.Categories.Take(3)), 13, sub: true));
        var actions = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        if (followed is null)
        {
            var follow = Pill(G.Add, "Follow", async () =>
            {
                try { var s = await Store.FollowAsync(page.Url, page.Preview, page.From); Toast("Following " + s.Title); RebuildPage(); }
                catch (Exception ex) { Toast("Couldn't follow: " + PodcastWeb.Kind(ex)); }
            }, filled: true);
            follow.Margin = new Thickness(0, 0, 10, 8);
            actions.Children.Add(follow);
        }
        else
        {
            GlassButton? following = null;
            following = Pill(Check, "Following", () => ShowMenuFor(followed, following!));
            following.Margin = new Thickness(0, 0, 10, 8);
            actions.Children.Add(following);
        }
        var latest = episodes.FirstOrDefault(e => !e.Played) ?? episodes.FirstOrDefault();
        if (latest is not null)
        {
            var playLatest = Pill(G.Play, show.NewestFirst ? "Latest Episode" : "Play First", () => Play(latest));
            playLatest.Margin = new Thickness(0, 0, 10, 8);
            actions.Children.Add(playLatest);
        }
        if (followed is not null && Store.Bookmarks.CountFor(followed.Id) is > 0 and var showMarks)
        {
            var marks = Pill(BookmarkGlyph, $"Bookmarks ({showMarks})", () => OpenBookmarks(followed));
            marks.Margin = new Thickness(0, 0, 10, 8);
            actions.Children.Add(marks);
        }
        if (followed is not null)
        {
            GlassButton? more = null;
            more = Pill(G.More, "More", () => ShowMenuFor(followed, more!));
            more.Margin = new Thickness(0, 0, 10, 8);
            actions.Children.Add(more);
        }
        info.Children.Add(actions);
        Grid.SetColumn(info, 1);
        top.Children.Add(info);
        header.Children.Add(top);
        if (show.Description is { Length: > 0 } desc)
        {
            var d = Text(desc, 15, sub: true, wrap: true);
            d.Margin = new Thickness(0, 16, 0, 0);
            d.MaxHeight = 66;
            d.TextTrimming = TextTrimming.WordEllipsis;
            d.ToolTip = "Click to read more";
            Kit.Pressable(d, () => d.MaxHeight = d.MaxHeight > 1000 ? 66 : double.PositiveInfinity);
            header.Children.Add(d);
        }
        if (followed?.Error is { } err) { header.Children.Add(Text("Last refresh failed: " + err, 13, sub: true, wrap: true)); if (err == PodcastWeb.Locked) { var sign = Pill("sf:key", "Sign In…", () => SignInAgain(followed)); sign.HorizontalAlignment = HorizontalAlignment.Left; sign.Margin = new Thickness(0, 8, 0, 0); header.Children.Add(sign); } }
        var filter = new GlassTextBox("Search episodes", page.Filter) { Width = 320, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0) };
        var grid = new VirtualGrid { Header = header };
        var count = Text("", 14, sub: true);
        count.Margin = new Thickness(0, 10, 0, 0);
        void Fill()
        {
            var list = PodcastLibrary.Ordered(eps, show.NewestFirst).Where(e => page.Filter.Length == 0 || PodcastLibrary.Matches(e, page.Filter)).ToList();
            count.Text = $"{list.Count} episode{(list.Count == 1 ? "" : "s")}" + (show.NewestFirst ? "" : " · oldest first");
            grid.Set(list.Count, i => EpisodeRow(list[i], showArt: false), _ => 104);
        }
        filter.Box.TextChanged += (_, _) => { page.Filter = filter.Text.Trim(); Fill(); };
        header.Children.Add(filter);
        header.Children.Add(count);
        Fill();
        return grid;
    }

    void ShowMenuFor(Podcast show, FrameworkElement anchor)
    {
        var items = new List<MenuItemSpec>
        {
            new(G.Refresh, "Refresh", async () => { int n = await Store.RefreshAsync(show); Store.SaveNow(); Toast(n > 0 ? $"{n} new episode{(n == 1 ? "" : "s")}" : show.Error is null ? "Up to date" : "Couldn't refresh: " + show.Error); RefreshPage(); }),
            new(show.AutoDownload ? Check : "", "Download New Episodes", () => { show.AutoDownload = !show.AutoDownload; Store.MarkDirty(show.Id); Toast(show.AutoDownload ? "New episodes will download" : "New episodes won't download"); }),
            new(Glyph.Sort, show.NewestFirst ? "Show Oldest First" : "Show Newest First", () => { show.NewestFirst = !show.NewestFirst; Store.MarkDirty(show.Id); RebuildPage(); }),
            new("sf:bell", Store.Extra(show.Id).Notify ? "Stop Telling Me About New Episodes" : "Tell Me About New Episodes", () => NotifyAbout(show, !Store.Extra(show.Id).Notify)),
            new(G.Settings, "Settings for This Show…", () => ShowSettingsFor(show)),
            new("sf:key", "Name and Password…", () => SignInAgain(show)),
            new(Speed, "Speed for This Show: " + (show.Speed is { } sp ? Playback.SpeedLabel(sp) : "Default"), () => ShowSpeedPicker(show)),
            new(Check, "Mark All as Played", () => { foreach (var e in Store.EpisodesOf(show.Id)) { e.Played = true; e.Position = 0; e.IsNew = false; } show.NewCount = 0; Store.MarkDirty(show.Id); RefreshPage(); }),
            new("-", "-", null),
            new(G.Link, "Copy Feed Address", () => { _ = Ui.Copy(this, show.FeedUrl); Toast("Feed address copied"); }),
        };
        if (show.Link is { Length: > 0 } site) items.Add(new(G.Globe, "Open Website", () => WebLinks.Open(site)));
        items.Add(new("-", "-", null));
        items.Add(new(G.Delete, "Unfollow", async () =>
        {
            if (!await Sheets.Confirm("Unfollow “" + show.Title + "”?", "Its downloaded episodes are deleted too.", "Unfollow", danger: true)) return;
            if (_player.Episode?.PodcastId == show.Id) { _player.Stop(); Store.Settings.NowPlaying = null; OnTrackChanged(); }
            Store.Unfollow(show);
            _queue.Prune(id => Store.Episode(id) is not null);
            SaveState();
            if (_stack.Count > 1) GoBack(); else RefreshPage();
        }, Danger: true));
        ShowMenu(items, anchor, show.Title);
    }

    async void ShowSpeedPicker(Podcast show)
    {
        var options = new List<(string, string)> { (Speed, "Default (" + Playback.SpeedLabel(Store.Settings.DefaultSpeed) + ")") };
        options.AddRange(Playback.Speeds.Select(s => (Speed, Playback.SpeedLabel(s))));
        int pick = await Sheets.Pick("Speed for " + show.Title, options);
        if (pick < 0) return;
        show.Speed = pick == 0 ? null : Playback.Speeds[pick - 1];
        Store.MarkDirty(show.Id);
        if (_player.Episode?.PodcastId == show.Id) SetSpeed(show.Speed ?? Store.Settings.DefaultSpeed);
    }

    // ───────── an episode ─────────

    internal void OpenEpisode(Episode e)
    {
        Push(Store.ShowOf(e)?.Title ?? "Episode", () => BuildEpisode(e));
        if (e.IsNew) { e.IsNew = false; if (Store.ShowOf(e) is { } s) s.NewCount = Store.EpisodesOf(s.Id).Count(x => x.IsNew); Store.MarkDirty(e.PodcastId); }
    }

    FrameworkElement BuildEpisode(Episode e)
    {
        var show = Store.ShowOf(e);
        var s = PageStack();
        s.MaxWidth = 860;
        s.HorizontalAlignment = HorizontalAlignment.Left;
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        var art = ArtTile(e.Image ?? show?.ArtworkUrl, 140, 12);
        art.VerticalAlignment = VerticalAlignment.Top;
        top.Children.Add(art);
        var info = new StackPanel { Margin = new Thickness(18, 0, 0, 0) };
        var label = PodcastLibrary.Label(e);
        info.Children.Add(Text(e.Published.LocalDateTime.ToString("D") + (label.Length > 0 ? " · " + label : "") + (e.Explicit ? " · Explicit" : ""), 13, sub: true, wrap: true));
        info.Children.Add(Text(e.Title, 24, weight: FontWeights.Bold, wrap: true));
        if (show is not null)
        {
            var link = Text(show.Title, 16, weight: FontWeights.SemiBold, wrap: true);
            link.Cursor = Cursors.Hand;
            link.Background = Brushes.Transparent; link.Padding = new Thickness(0, 8); link.HorizontalAlignment = HorizontalAlignment.Left;
            Kit.Pressable(link, () => OpenShow(show));
            info.Children.Add(link);
        }
        info.Children.Add(Text(e.Played ? "Played" : Playback.LengthOrLeft(e.Position, e.Duration) + (e.AudioBytes > 0 ? " · " + DownloadPlanner.Size(e.AudioBytes) : ""), 14, sub: true));
        Grid.SetColumn(info, 1);
        top.Children.Add(info);
        s.Children.Add(top);

        var actions = new WrapPanel { Margin = new Thickness(0, 18, 0, 6) };
        bool current = _player.Episode?.Id == e.Id;
        void Add(Control b) { b.Margin = new Thickness(0, 0, 10, 10); actions.Children.Add(b); }
        Add(Pill(current && _player.IsPlaying ? G.Pause : G.Play, current ? (_player.IsPlaying ? "Pause" : "Resume") : e.Position > 5 && !e.Played ? "Resume" : "Play", () => { if (current) TogglePlay(); else Play(e); RefreshPage(); }, filled: true));
        if (Store.IsDownloading(e)) Add(Pill(G.Close, "Cancel Download", () => Store.CancelDownload(e)));
        else if (e.File is not null) Add(Pill(Trash, "Remove Download", () => Store.DeleteDownload(e)));
        else Add(Pill(Download, "Download", () => Store.Download(e)));
        if (!current)
        {
            GlassButton? q = null;
            q = Pill(G.Queue, _queue.Contains(e.Id) ? "In Up Next" : "Up Next", () => ShowMenu(new List<MenuItemSpec>
            {
                new(G.Next, "Play Next", () => Queue(e, true)),
                new(G.Queue, "Play Last", () => Queue(e, false)),
                new(G.Delete, "Remove from Up Next", () => { _queue.Remove(e.Id); SaveState(); RefreshPage(); }, _queue.Contains(e.Id)),
            }, q));
            Add(q);
        }
        Add(Pill(e.Played ? Unplayed : Check, e.Played ? "Unplayed" : "Played", () => { Store.SetPlayed(e, !e.Played); }));
        bool star = Store.IsStarred(e);
        Add(Pill(star ? Starred : StarGlyph, star ? "Starred" : "Star", () => Store.Star(e, !star)));
        GlassButton? more = null;
        more = Pill(G.More, "More", () => EpisodeMenu(e, more!));
        Add(more);
        s.Children.Add(actions);
        if (TalkName(e) is { } talk)
        {
            Add(Pill(TalkGlyph, talk, () => OpenTranscript(e)));
        }
        s.Children.Add(Notes(e));
        return Page(s);
    }

    /// <summary>Show notes as native text: paragraphs, headings, lists, links (open in the browser) and timestamps (seek).</summary>
    FrameworkElement Notes(Episode e)
    {
        var s = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        List<NoteBlock> blocks;
        try { blocks = ShowNotes.Parse(e.Notes, e.Duration); }
        catch (Exception ex) { Log.Info("Show notes: " + ex.Message); blocks = new(); }
        if (blocks.Count == 0) { s.Children.Add(Text("No show notes.", 15, sub: true)); return s; }
        foreach (var b in blocks.Take(400))
        {
            bool head = b.Kind == NoteBlockKind.Heading, item = b.Kind == NoteBlockKind.ListItem, quote = b.Kind == NoteBlockKind.Quote;
            var parts = new List<NoteText.Part>();
            foreach (var span in b.Spans)
            {
                if (span.Seek is { } at) parts.Add(new(span.Text, span.Bold, span.Italic, "Play from " + span.Text, () => Play(e, at)));
                else if (span.Link is { } link) parts.Add(new(span.Text, span.Bold, span.Italic, link, () => WebLinks.Open(link)));
                else parts.Add(new(span.Text, span.Bold, span.Italic));
            }
            var tb = new NoteText(parts, item ? P.SubText : null) { Foreground = quote ? P.SubText : P.Text, FontSize = head ? 18 : 15, LineHeight = head ? 25 : 23, FontWeight = head ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(item ? 16 : 0, head ? 8 : 0, 0, item ? 4 : 12) };
            if (quote) s.Children.Add(new Border { BorderBrush = P.Line, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 0, 0, 0), Margin = new Thickness(0, 0, 0, 12), Child = tb });
            else s.Children.Add(tb);
        }
        return s;
    }

    // ───────── adding shows, OPML and settings ─────────

    async void FollowByAddress()
    {
        var text = await Sheets.Prompt("Follow a Show by Address", "The show's RSS feed address", "https://", "Open");
        if (string.IsNullOrWhiteSpace(text)) return;
        if (text.LastIndexOf("http", StringComparison.OrdinalIgnoreCase) is > 0 and < 9 and var twice) text = text[twice..]; // pasted after the "https://" that was there
        if (PodcastOpml.NormaliseTyped(text) is not { } url) { Toast("That isn't a web address."); return; }
        OpenTyped(url);
    }
    /// <summary>An address you gave; a name and password in it go where they belong.</summary>
    void OpenTyped(string url) { url = PodcastLogins.Take(url); PodcastWeb.Trust(url); OpenFeed(url, null); }

    async void ImportOpml()
    {
        if ((await Pick.Files(this, "Import podcast subscriptions", "Subscriptions", false, "opml", "xml", "txt")).FirstOrDefault() is { } f) await ImportOpmlFile(f);
    }

    async Task ImportOpmlFile(string path)
    {
        string text;
        try { text = await File.ReadAllTextAsync(path); }
        catch (Exception ex) { Toast("Couldn't read the file: " + ex.Message); return; }
        int count;
        try { count = PodcastOpml.Import(text, Store.Shows.Select(s => s.FeedUrl)).Count; }
        catch (Exception ex) { Toast(ex.Message); return; }
        if (count == 0) { Toast("You already follow every show in that file."); return; }
        Toast($"Adding {count} show{(count == 1 ? "" : "s")}…");
        var (ok, failed) = await Store.ImportAsync(text);
        Toast(failed == 0 ? $"Added {ok} show{(ok == 1 ? "" : "s")}" : $"Added {ok}; {failed} couldn't be loaded");
        if (_tab != 1) SelectTab(1); else RefreshPage();
    }

    async void ExportOpml()
    {
        if (Store.Shows.Count == 0) { Toast("You don't follow any shows yet."); return; }
        if (await Pick.Save(this, "Export podcast subscriptions", "Podcasts.opml", "opml") is not { } to) return;
        try { var text = Store.ExportOpml(); await Task.Run(() => File.WriteAllText(to, text)); Toast($"Exported {Store.Shows.Count} show{(Store.Shows.Count == 1 ? "" : "s")}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast("Couldn't save: " + ex.Message); }
    }

    internal async void ShowSettings()
    {
        var st = Store.Settings;
        await SettingsSheet(st.Look, l => { st.Look = l; Store.SaveSettingsSoon(); }, s =>
        {
            static Control Head(string t) => SettingsCaption(t);
            s.Children.Add(Head("Download new episodes automatically"));
            int[] autoOpts = { 0, 1, 2, 3, 5 };
            var auto = new ChoiceChips(new[] { "Off", "Newest 1", "Newest 2", "Newest 3", "Newest 5" }, Math.Max(0, Array.IndexOf(autoOpts, st.AutoDownload)));
            auto.SelectionChanged += i => { st.AutoDownload = autoOpts[i]; Store.SaveSettingsSoon(); };
            s.Children.Add(auto);
            s.Children.Add(SwitchRow("Only on Wi-Fi or a wired network", "Not on a phone's hotspot or in Low Data Mode.", st.AutoDownloadUnmeteredOnly, on => { st.AutoDownloadUnmeteredOnly = on; Store.SaveSettingsSoon(); }));
            s.Children.Add(SwitchRow("Only when plugged in", "Not on battery.", st.AutoDownloadOnAcOnly, on => { st.AutoDownloadOnAcOnly = on; Store.SaveSettingsSoon(); }));

            s.Children.Add(Head("Storage limit for downloads"));
            double[] limits = { 1, 2, 5, 10, 25, 0 };
            var lim = new ChoiceChips(new[] { "1 GB", "2 GB", "5 GB", "10 GB", "25 GB", "No limit" }, Math.Max(0, Array.IndexOf(limits, st.StorageLimitGb)));
            lim.SelectionChanged += i => { st.StorageLimitGb = limits[i]; Store.SaveSettingsSoon(); Store.EnforceLimit(); };
            s.Children.Add(lim);
            s.Children.Add(Ui.Text("Over the limit, played downloads go first, then the oldest. What's playing and Up Next are kept.", 13, Skin.SubText, wrap: true));

            s.Children.Add(Head("Remove played downloads"));
            int[] days = { 0, 1, 7, -1 };
            var del = new ChoiceChips(new[] { "Right away", "After a day", "After a week", "Never" }, Math.Max(0, Array.IndexOf(days, st.DeletePlayedAfterDays)));
            del.SelectionChanged += i => { st.DeletePlayedAfterDays = days[i]; Store.SaveSettingsSoon(); };
            s.Children.Add(del);

            s.Children.Add(Head("Default speed"));
            double[] speeds = { 0.8, 1, 1.1, 1.25, 1.5, 1.75, 2 };
            var sp = new ChoiceChips(speeds.Select(Playback.SpeedLabel).ToList(), Math.Max(0, Array.IndexOf(speeds, st.DefaultSpeed)));
            sp.SelectionChanged += i => { st.DefaultSpeed = speeds[i]; Store.SaveSettingsSoon(); if (_player.Episode is { } cur && Store.ShowOf(cur)?.Speed is null) SetSpeed(speeds[i]); };
            s.Children.Add(sp);

            ExtraSettings(s);

            s.Children.Add(Head("Charts and search country"));
            var country = new GlassTextBox("Two letters, e.g. US, GB, DE", st.Country ?? "") { MinWidth = 260, MaxWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
            country.Box.MaxLength = 2;
            country.Box.TextChanged += (_, _) =>
            {
                var c = country.Text.Trim();
                st.Country = c.Length == 2 ? c.ToUpperInvariant() : null;
                _tops.Clear();
                Store.SaveSettingsSoon();
            };
            s.Children.Add(country);
            s.Children.Add(Ui.Text("Empty: the Mac's region (" + Store.Country + ").", 13, Skin.SubText));
        });
        Store.SaveNow();
        if (_tab is 2 or 3 && _stack.Count == 1) RefreshPage();
    }
}
