using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;
using Arctolite.UI.Apps.News;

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
        if (Store.Loaded && Store.Shows.Count == 0)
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
        var latest = PodcastLibrary.Latest(Store.AllEpisodes.Where(e => e.Position <= 5 && e.Id != _player.Episode?.Id && !_queue.Contains(e.Id)), 40).ToList();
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
        if (Store.Loaded && Store.Shows.Count == 0)
        {
            var s = PageStack();
            s.Children.Add(Welcome());
            return Page(s);
        }
        int newEps = Store.Shows.Sum(x => x.NewCount);
        header.Children.Add(Text($"{Store.Shows.Count} show{(Store.Shows.Count == 1 ? "" : "s")}" + (newEps > 0 ? $" · {newEps} new episode{(newEps == 1 ? "" : "s")}" : "") + (Store.Refreshing ? " · checking for new episodes…" : ""), 14, sub: true));
        var tools = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        int marks = Store.Bookmarks.CountFor();
        var toolList = new List<(string, string, Action)> { (Feed, "Add by Address", FollowByAddress), (G.Import, "Import", ImportOpml), (G.Save, "Export", ExportOpml) };
        toolList.Insert(0, (BookmarkGlyph, marks > 0 ? $"Bookmarks ({marks})" : "Bookmarks", () => OpenBookmarks(null)));
        foreach (var (glyph, text, act) in toolList)
        {
            var p = Pill(glyph, text, act);
            p.Margin = new Thickness(0, 0, 10, 8);
            tools.Children.Add(p);
        }
        header.Children.Add(tools);
        var shows = Store.Shows.OrderByDescending(x => x.NewCount > 0).ThenByDescending(x => Store.EpisodesOf(x.Id).Select(e => e.Published).DefaultIfEmpty().Max()).ToList();
        var grid = new VirtualGrid { Header = header };
        grid.Set(shows.Count, i => ShowTile(shows[i]), w => w + 58, 170, 18);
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
                Child = new TextBlock { Text = show.NewCount > 99 ? "99+" : show.NewCount.ToString(), Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center },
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

    string _query = "";
    List<DirectoryShow>? _results, _top;
    string? _discoverError;
    CancellationTokenSource? _searchCts;
    VirtualGrid? _discoverGrid;
    TextBlock? _discoverStatus;

    FrameworkElement BuildDiscover()
    {
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        var box = new GlassTextBox("Search shows, or paste a feed address", _query, 17) { MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => { timer.Stop(); RunSearch(box.Text); };
        box.Box.TextChanged += (_, _) => { timer.Stop(); timer.Start(); };
        box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { timer.Stop(); RunSearch(box.Text, enter: true); e.Handled = true; } };
        header.Children.Add(box);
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
        var list = _query.Length > 0 ? _results : _top;
        _discoverStatus.Text = _discoverError ?? (_query.Length > 0
            ? (_results is null ? "Searching…" : _results.Count == 0 ? "No shows found. Try other words, or paste the show's feed address." : $"{_results.Count} shows")
            : (_top is null ? "Loading the top shows…" : $"Top shows in {RegionName(Store.Country)}"));
        var items = list ?? new List<DirectoryShow>();
        _discoverGrid.Set(items.Count, i => DirectoryTile(items[i]), w => w + 58, 170, 18);
    }

    static string RegionName(string code)
    {
        try { return new System.Globalization.RegionInfo(code).DisplayName; } catch { return code; }
    }

    async Task LoadTop()
    {
        try
        {
            _top = await Store.TopAsync();
            _discoverError = null;
        }
        catch (Exception ex) { _discoverError = "The charts couldn't be loaded (" + ex.Message + "). Search still works."; }
        FillDiscover();
    }

    async void RunSearch(string text, bool enter = false)
    {
        var q = text.Trim();
        if (q == _query && !enter) return;
        _query = q;
        _searchCts?.Cancel();
        _results = null;
        _discoverError = null;
        if (q.Length == 0) { FillDiscover(); return; }
        // A feed address follows that show directly.
        if ((q.StartsWith("http", StringComparison.OrdinalIgnoreCase) || q.StartsWith("feed:", StringComparison.OrdinalIgnoreCase) || q.StartsWith("podcast:", StringComparison.OrdinalIgnoreCase)) && PodcastOpml.NormaliseTyped(q) is { } url)
        {
            if (enter) OpenFeed(url, null);
            else { _results = new(); FillDiscover(); _discoverStatus!.Text = "Press Enter to open this feed."; }
            return;
        }
        FillDiscover();
        var cts = _searchCts = new CancellationTokenSource();
        try
        {
            var r = await Store.SearchAsync(q, cts.Token);
            if (cts.IsCancellationRequested) return;
            _results = r;
        }
        catch (Exception ex) when (!cts.IsCancellationRequested) { _discoverError = "Search didn't work: " + ex.Message; _results = new(); }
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
            var mark = new Border { Background = AccentBrush, CornerRadius = new CornerRadius(12), Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0), Child = Ui.Icon(Check, 13, Brushes.White) };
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
            catch (Exception ex) { Toast("Couldn't open this show: " + ex.Message); return; }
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
        if (done.Count == 0) s.Children.Add(Text("Downloaded episodes play without the internet. Tap the download button on any episode.", 15, sub: true, wrap: true));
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
        if (_queue.Contains(e.Id)) { var ic = Ui.Icon(G.Queue, 12, AccentBrush); ic.Margin = new Thickness(0, 0, 5, 0); meta.Children.Add(ic); }
        meta.Children.Add(Text(status, 13, sub: true));
        text.Children.Add(meta);
        if (Store.Downloads.TryGetValue(e.Id, out var job))
        {
            var track = new Grid { Height = 4, Margin = new Thickness(0, 6, 40, 0), MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Stretch };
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
            var track = new Grid { Height = 3, Margin = new Thickness(0, 6, 40, 0), MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Stretch };
            track.Children.Add(new Border { Background = P.Line, CornerRadius = new CornerRadius(1.5) });
            var bar = new Border { Background = AccentBrush, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left };
            track.Children.Add(bar);
            track.SizeChanged += (_, _) => bar.Width = track.ActualWidth * Math.Clamp(e.Position / e.Duration, 0, 1);
            text.Children.Add(track);
        }
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        bool playingThis = current && _player.IsPlaying;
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
        return row;
    }

    void EpisodeMenu(Episode e, FrameworkElement anchor)
    {
        var show = Store.ShowOf(e);
        bool inQueue = _queue.Contains(e.Id);
        var items = new List<MenuItemSpec>
        {
            new(G.Play, _player.Episode?.Id == e.Id ? "Playing" : e.Position > 5 && !e.Played ? "Resume" : "Play", () => Play(e), _player.Episode?.Id != e.Id),
            new(G.Next, "Play Next", () => { _queue.PlayNext(e.Id); SaveState(); RefreshPage(); UpdateMini(); Toast("Plays next"); }, _player.Episode?.Id != e.Id),
            inQueue ? new(G.Delete, "Remove from Up Next", () => { _queue.Remove(e.Id); SaveState(); RefreshPage(); })
                    : new(G.Queue, "Add to Up Next", () => { _queue.Add(e.Id); SaveState(); RefreshPage(); UpdateMini(); Toast("Added to Up Next"); }, _player.Episode?.Id != e.Id),
            new("-", "-", null),
            Store.IsDownloading(e) ? new(G.Close, "Cancel Download", () => Store.CancelDownload(e))
                : e.File is not null ? new(Trash, "Remove Download", () => Store.DeleteDownload(e))
                : new(Download, "Download", () => Store.Download(e)),
            new(e.Played ? Undo : Check, e.Played ? "Mark as Unplayed" : "Mark as Played", () => Store.SetPlayed(e, !e.Played)),
            new("-", "-", null),
            new(G.Info, "Episode Details", () => OpenEpisode(e)),
        };
        if (show is not null && !(_stack.Count > 1 && _stack[^1].title == show.Title)) items.Add(new(Podcast, "Go to Show", () => OpenShow(show)));
        if (e.Link is { Length: > 0 } link) items.Add(new(G.Globe, "Open Episode Website", () => WebLinks.Open(link)));
        items.Add(new(G.Link, "Copy Link", () => { CopyText(e.Link ?? e.AudioUrl); Toast("Link copied"); }));
        ShowMenu(items, anchor, e.Title);
    }

    // ───────── a show ─────────

    sealed class ShowPage
    {
        public required string Url;
        public DirectoryShow? From;
        public (Podcast show, List<Episode> episodes)? Preview;
        public string? Error;
        public string Filter = "";
    }

    void OpenShow(Podcast show)
    {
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
        catch (Exception ex) { page.Error = ex.Message; }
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
            s.Children.Add(Text(page.Error is null ? "Loading the show…" : "This show couldn't be loaded: " + page.Error, 16, sub: true, wrap: true));
            if (page.Error is not null)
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
        var art = ArtTile(show.ArtworkUrl ?? page.From?.Artwork, ActualWidth < 700 ? 120 : 180, 14);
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
                catch (Exception ex) { Toast("Couldn't follow: " + ex.Message); }
            }, filled: true);
            follow.Margin = new Thickness(0, 0, 10, 8);
            actions.Children.Add(follow);
        }
        else
        {
            Border? following = null;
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
            Border? more = null;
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
            d.ToolTip = "Tap to read more";
            Kit.Pressable(d, () => d.MaxHeight = d.MaxHeight > 1000 ? 66 : double.PositiveInfinity);
            header.Children.Add(d);
        }
        if (followed?.Error is { } err) header.Children.Add(Text("Last refresh failed: " + err, 13, sub: true, wrap: true));
        var filter = new GlassTextBox("Search episodes", page.Filter) { MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0) };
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
            new(Speed, "Speed for This Show: " + (show.Speed is { } sp ? Playback.SpeedLabel(sp) : "Default"), () => ShowSpeedPicker(show)),
            new(Check, "Mark All as Played", () => { foreach (var e in Store.EpisodesOf(show.Id)) { e.Played = true; e.Position = 0; e.IsNew = false; } show.NewCount = 0; Store.MarkDirty(show.Id); RefreshPage(); }),
            new("-", "-", null),
            new(G.Link, "Copy Feed Address", () => { CopyText(show.FeedUrl); Toast("Feed address copied"); }),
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

    void OpenEpisode(Episode e)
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
            Kit.Pressable(link, () => OpenShow(show));
            info.Children.Add(link);
        }
        info.Children.Add(Text(e.Played ? "Played" : Playback.LengthOrLeft(e.Position, e.Duration) + (e.AudioBytes > 0 ? " · " + DownloadPlanner.Size(e.AudioBytes) : ""), 14, sub: true));
        Grid.SetColumn(info, 1);
        top.Children.Add(info);
        s.Children.Add(top);

        var actions = new WrapPanel { Margin = new Thickness(0, 18, 0, 6) };
        bool current = _player.Episode?.Id == e.Id;
        void Add(Border b) { b.Margin = new Thickness(0, 0, 10, 10); actions.Children.Add(b); }
        Add(Pill(current && _player.IsPlaying ? G.Pause : G.Play, current ? (_player.IsPlaying ? "Pause" : "Resume") : e.Position > 5 && !e.Played ? "Resume" : "Play", () => { if (current) TogglePlay(); else Play(e); RefreshPage(); }, filled: true));
        if (Store.IsDownloading(e)) Add(Pill(G.Close, "Cancel Download", () => Store.CancelDownload(e)));
        else if (e.File is not null) Add(Pill(Trash, "Remove Download", () => Store.DeleteDownload(e)));
        else Add(Pill(Download, "Download", () => Store.Download(e)));
        if (!current)
        {
            Border? q = null;
            q = Pill(G.Queue, _queue.Contains(e.Id) ? "In Up Next" : "Up Next", () => ShowMenu(new List<MenuItemSpec>
            {
                new(G.Next, "Play Next", () => { _queue.PlayNext(e.Id); SaveState(); RefreshPage(); UpdateMini(); }),
                new(G.Queue, "Play Last", () => { _queue.Add(e.Id); SaveState(); RefreshPage(); UpdateMini(); }),
                new(G.Delete, "Remove from Up Next", () => { _queue.Remove(e.Id); SaveState(); RefreshPage(); }, _queue.Contains(e.Id)),
            }, q));
            Add(q);
        }
        Add(Pill(e.Played ? Undo : Check, e.Played ? "Unplayed" : "Played", () => { Store.SetPlayed(e, !e.Played); }));
        Border? more = null;
        more = Pill(G.More, "More", () => EpisodeMenu(e, more!));
        Add(more);
        s.Children.Add(actions);
        if (e.TranscriptUrl is { } tr)
        {
            var t = Text("Transcript available", 14, weight: FontWeights.SemiBold, wrap: true);
            t.TextDecorations = TextDecorations.Underline;
            t.Cursor = Cursors.Hand;
            t.Margin = new Thickness(0, 0, 0, 10);
            Kit.Pressable(t, () => WebLinks.Open(tr));
            s.Children.Add(t);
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
            var tb = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, Foreground = P.Text, FontFamily = Theme.UiFont,
                FontSize = b.Kind == NoteBlockKind.Heading ? 19 : 16, LineHeight = b.Kind == NoteBlockKind.Heading ? 26 : 24,
                Margin = new Thickness(b.Kind == NoteBlockKind.ListItem ? 16 : 0, b.Kind == NoteBlockKind.Heading ? 8 : 0, 0, b.Kind == NoteBlockKind.ListItem ? 4 : 12),
            };
            if (b.Kind == NoteBlockKind.Heading) tb.FontWeight = FontWeights.SemiBold;
            if (b.Kind == NoteBlockKind.ListItem) tb.Inlines.Add(new Run("•  ") { Foreground = P.SubText });
            foreach (var span in b.Spans)
            {
                var run = new Run(span.Text);
                if (span.Bold) run.FontWeight = FontWeights.SemiBold;
                if (span.Italic) run.FontStyle = FontStyles.Italic;
                if (span.Link is { } url || span.Seek is not null)
                {
                    // Links in the notes: the text colour, underlined (accent-coloured text is hard to read on the glass).
                    var h = new Hyperlink(run) { Foreground = P.Text, TextDecorations = TextDecorations.Underline, Cursor = Cursors.Hand };
                    if (span.Seek is { } at)
                    {
                        AutomationProperties.SetName(h, "Play from " + span.Text);
                        h.ToolTip = "Play from " + span.Text;
                        h.Click += (_, _) => Play(e, at);
                    }
                    else
                    {
                        var link = span.Link!;
                        h.ToolTip = link;
                        h.Click += (_, _) => WebLinks.Open(link);
                    }
                    tb.Inlines.Add(h);
                }
                else tb.Inlines.Add(run);
            }
            if (b.Kind == NoteBlockKind.Quote)
            {
                tb.Foreground = P.SubText;
                s.Children.Add(new Border { BorderBrush = P.Line, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 0, 0, 0), Margin = new Thickness(0, 0, 0, 12), Child = tb });
            }
            else s.Children.Add(tb);
        }
        return s;
    }

    // ───────── adding shows, OPML and settings ─────────

    async void FollowByAddress()
    {
        var text = await Sheets.Prompt("Follow a Show by Address", "The show's RSS feed address", "https://", "Open");
        if (string.IsNullOrWhiteSpace(text)) return;
        if (PodcastOpml.NormaliseTyped(text) is not { } url) { Toast("That isn't a web address."); return; }
        OpenFeed(url, null);
    }

    void ImportOpml()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = "Subscriptions (*.opml;*.xml)|*.opml;*.xml|All files|*.*", Title = "Import podcast subscriptions" };
        if (dlg.ShowDialog(this) != true) return;
        _ = ImportOpmlFile(dlg.FileName);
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

    void ExportOpml()
    {
        if (Store.Shows.Count == 0) { Toast("You don't follow any shows yet."); return; }
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { FileName = "Podcasts.opml", Filter = "OPML (*.opml)|*.opml", Title = "Export podcast subscriptions" };
        if (dlg.ShowDialog(this) != true) return;
        try { File.WriteAllText(dlg.FileName, Store.ExportOpml()); Toast($"Exported {Store.Shows.Count} shows"); }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }

    async void ShowSettings()
    {
        var st = Store.Settings;
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Podcasts Settings"));
            TextBlock Head(string t)
            {
                var h = Ui.Text(t, 15, Theme.SubText, FontWeights.SemiBold);
                h.Margin = new Thickness(0, 18, 0, 6);
                return h;
            }
            s.Children.Add(Ui.Text("Look", 15, Theme.SubText, FontWeights.SemiBold));
            var look = new LookChooser(st.Look);
            look.Chosen += l => { st.Look = l; SetLook(st.Look); Store.SaveSettingsSoon(); };
            s.Children.Add(look);

            s.Children.Add(Head("Download new episodes automatically"));
            int[] autoOpts = { 0, 1, 2, 3, 5 };
            var auto = new ChoiceChips(new[] { "Off", "Newest 1", "Newest 2", "Newest 3", "Newest 5" }, Math.Max(0, Array.IndexOf(autoOpts, st.AutoDownload)));
            auto.SelectionChanged += i => { st.AutoDownload = autoOpts[i]; Store.SaveSettingsSoon(); };
            s.Children.Add(auto);
            var wifi = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var wifiToggle = new ToggleSwitch(st.AutoDownloadUnmeteredOnly);
            wifiToggle.Toggled += on => { st.AutoDownloadUnmeteredOnly = on; Store.SaveSettingsSoon(); };
            AutomationProperties.SetName(wifiToggle, "Only on Wi-Fi");
            DockPanel.SetDock(wifiToggle, Dock.Right);
            wifi.Children.Add(wifiToggle);
            wifi.Children.Add(Ui.Text("Only on Wi-Fi or a wired network (not metered or mobile data)", 15, Theme.Text, wrap: true));
            s.Children.Add(wifi);
            var ac = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var acToggle = new ToggleSwitch(st.AutoDownloadOnAcOnly);
            acToggle.Toggled += on => { st.AutoDownloadOnAcOnly = on; Store.SaveSettingsSoon(); };
            AutomationProperties.SetName(acToggle, "Only when plugged in");
            DockPanel.SetDock(acToggle, Dock.Right);
            ac.Children.Add(acToggle);
            ac.Children.Add(Ui.Text("Only when plugged in (not on battery)", 15, Theme.Text, wrap: true));
            s.Children.Add(ac);

            s.Children.Add(Head("Storage limit for downloads"));
            double[] limits = { 1, 2, 5, 10, 25, 0 };
            var lim = new ChoiceChips(new[] { "1 GB", "2 GB", "5 GB", "10 GB", "25 GB", "No limit" }, Math.Max(0, Array.IndexOf(limits, st.StorageLimitGb)));
            lim.SelectionChanged += i => { st.StorageLimitGb = limits[i]; Store.SaveSettingsSoon(); Store.EnforceLimit(); };
            s.Children.Add(lim);
            s.Children.Add(Ui.Text("Over the limit, played downloads go first, then the oldest. What's playing and Up Next are kept.", 13, Theme.SubText, wrap: true));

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

            s.Children.Add(Head("Charts and search country"));
            var country = new GlassTextBox("Two letters, e.g. US, GB, DE", st.Country ?? "") { MaxWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
            country.Box.MaxLength = 2;
            country.Box.TextChanged += (_, _) =>
            {
                var c = country.Text.Trim();
                st.Country = c.Length == 2 ? c.ToUpperInvariant() : null;
                _top = null;
                Store.SaveSettingsSoon();
            };
            s.Children.Add(country);
            s.Children.Add(Ui.Text("Empty: Windows' region (" + Store.Country + ").", 13, Theme.SubText));

            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(ok));
            return Kit.Scroller(s);
        }, 600);
        Store.SaveNow();
        if (_tab is 2 or 3) RefreshPage();
    }
}
