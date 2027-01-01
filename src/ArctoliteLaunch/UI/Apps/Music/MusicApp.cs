using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>Arctolite Music: one window (opening a song again plays it there).</summary>
public static class MusicApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("music");
    static MusicWindow? _window;

    /// <summary>Opens the window, or brings it forward. A song plays with its folder as the queue; a playlist file is imported and played; a folder is added to the library.</summary>
    public static void Open(string? arg)
    {
        if (_window is { } w)
        {
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
            if (arg is not null) w.OpenArg(arg);
            return;
        }
        _window = new MusicWindow(arg);
        _window.Closed += (_, _) => _window = null;
        _window.Show();
        _window.Activate();
    }

    /// <summary>What's playing in this process (for Arctolite AI's "what's playing?"); null when Music isn't open or nothing is queued. Any thread.</summary>
    public static Arctolite.UI.Apps.AI.Suite.NowPlayingInfo? NowPlaying()
    {
        if (_window is not { } w) return null;
        try { return w.Dispatcher.Invoke(w.NowPlayingInfo, System.Windows.Threading.DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(2)); }
        catch { return null; }
    }
}

/// <summary>
/// Arctolite Music's window: Library (Albums, Artists, Songs, Genres, Playlists) and Search, a mini player at the
/// bottom that opens the full Now Playing page, and Windows' media controls (media keys, the volume flyout, the lock
/// screen) through <see cref="PlayerMediaSession"/>.
/// </summary>
public sealed class MusicWindow : AppWindow
{
    /// <summary>The shared Arctolite accent (the same as every other app), for the things that are "yours" (now playing, play buttons).</summary>
    public static Color Accent => Theme.Accent;
    static SolidColorBrush AccentBrush => Theme.AccentBrush;
    static readonly string[] Sections = { "Albums", "Artists", "Songs", "Genres", "Playlists" };

    public MusicSettings Settings { get; }
    public MusicLibrary Library { get; }
    readonly MusicPlayer _player = new();

    /// <summary>The current song for Arctolite AI (UI thread).</summary>
    internal Arctolite.UI.Apps.AI.Suite.NowPlayingInfo? NowPlayingInfo()
    {
        if (_player.Current is not { } path) return null;
        var t = Library.Find(path);
        var title = t is { Title.Length: > 0 } ? t.Title : Path.GetFileNameWithoutExtension(path);
        return new(title, t?.ShownArtist, t?.Album is { Length: > 0 } al ? al : null, _player.IsPlaying, _player.Position, _player.Duration);
    }

    readonly NowPlayingView _np;
    PlayerMediaSession? _session;
    readonly Grid _pageHost = new();
    readonly Border _mini;
    readonly Grid _miniContent = new();
    Border _miniArt;
    readonly TextBlock _miniTitle, _miniArtist;
    readonly Border _miniProgress = new() { Height = 2, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(1), Margin = new Thickness(18, 0, 18, 1), IsHitTestVisible = false };
    readonly GlassButton _miniPlay, _miniNext;
    readonly Border _tabs;
    readonly GlassButton _back;
    readonly List<(string title, Func<FrameworkElement> build)> _stack = new();
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    VirtualGrid? _liveList;
    CancellationTokenSource? _scan;
    bool _searchTab;
    string _query = "";
    string? _pendingArg;
    string? _miniShown;

    public MusicWindow(string? arg) : base(MusicApp.Info, AppHost.Load<MusicSettings>(MusicApp.Info).Look, 1180, 820)
    {
        Settings = AppHost.Load<MusicSettings>(App);
        Library = new MusicLibrary(App);
        _pendingArg = arg;
        _player.Volume = Settings.Volume;
        _player.Shuffle = Settings.Shuffle;
        AppCommands.Register(this, null, (Core.Apps.Edges.AppCommandIds.SeekForward, () => _player.Seek(_player.Position + TimeSpan.FromSeconds(10))),
            (Core.Apps.Edges.AppCommandIds.SeekBack, () => _player.Seek(_player.Position > TimeSpan.FromSeconds(10) ? _player.Position - TimeSpan.FromSeconds(10) : TimeSpan.Zero)),
            (Core.Apps.Edges.AppCommandIds.TrackNext, _player.Next), (Core.Apps.Edges.AppCommandIds.TrackPrevious, _player.Previous), (Core.Apps.Edges.AppCommandIds.PlayPause, _player.TogglePlay)); // edge swipes
        _player.Repeat = Settings.Repeat;
        AllowDrop = true;
        ScrollBars.Apply(this);

        _back = IconButton(G.Back, "Back", GoBack);
        _back.Visibility = Visibility.Collapsed;
        _back.Margin = new Thickness(-10, 0, 8, 0);
        Leading.Children.Add(_back);
        AddAction(G.Shuffle, "Shuffle all songs", ShuffleAll);
        GlassButton? moreBtn = null;
        moreBtn = AddAction(G.More, "More", () => ShowMenu(new List<MenuItemSpec>
        {
            new(G.Open, "Open Songs…", OpenFiles, Hint: "Ctrl+O"),
            new(G.Folder, "Add a Folder to the Library…", AddFolder),
            new(G.Refresh, "Rescan the Library", () => Rescan(quiet: false)),
            new("-", "-", null),
            new(G.Add, "New Playlist…", () => NewPlaylist(null)),
            new(G.Import, "Import a Playlist (.m3u8)…", ImportPlaylist),
            new("-", "-", null),
            new(G.Settings, "Settings", ShowSettings),
        }, moreBtn));

        Body.Children.Add(_pageHost);

        // Bottom: a tab capsule (Library · Search) and the mini player, floating over the content.
        var bottom = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 16, 16) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        _tabs = new Border { CornerRadius = new CornerRadius(32), Height = 64, Margin = new Thickness(0, 0, 12, 0) };
        bottom.Children.Add(_tabs);

        _miniArt = Kit.ArtBox(P, 8, G.Note, 20);
        _miniArt.Width = _miniArt.Height = 46;
        _miniTitle = Ui.Text("Not Playing", 15, P.Text, FontWeights.SemiBold);
        _miniArtist = Ui.Text("", 13, P.SubText);
        _miniPlay = IconButton(G.Play, "Play", () => _player.TogglePlay(), 48);
        _miniNext = IconButton(G.Next, "Next", () => _player.Next(), 48);
        _miniContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _miniContent.ColumnDefinitions.Add(new ColumnDefinition());
        _miniContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _miniContent.Children.Add(_miniArt);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
        names.Children.Add(_miniTitle);
        names.Children.Add(_miniArtist);
        Grid.SetColumn(names, 1);
        _miniContent.Children.Add(names);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(_miniPlay);
        buttons.Children.Add(_miniNext);
        Grid.SetColumn(buttons, 2);
        _miniContent.Children.Add(buttons);
        var miniGrid = new Grid();
        miniGrid.Children.Add(_miniContent);
        miniGrid.Children.Add(_miniProgress);
        _mini = new Border { CornerRadius = new CornerRadius(32), Height = 64, Padding = new Thickness(9, 0, 8, 0), Child = miniGrid };
        AutomationProperties.SetName(_mini, "Now Playing");
        Kit.Pressable(_mini, () => _np!.Show());
        // Swipe up on the mini player opens Now Playing.
        Point miniDown = default;
        _mini.PreviewMouseLeftButtonDown += (_, e) => miniDown = e.GetPosition(this);
        _mini.PreviewMouseMove += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed && miniDown.Y - e.GetPosition(this).Y > 40 && !_np!.IsOpen) _np.Show(); };
        Grid.SetColumn(_mini, 1);
        bottom.Children.Add(_mini);
        Body.Children.Add(bottom);

        _np = new NowPlayingView(this, _player);
        Grid.SetRowSpan(_np, 2);
        Root.Children.Insert(Root.Children.IndexOf(Menu), _np);

        _player.TrackChanged += OnTrack;
        _player.StateChanged += OnState;
        _player.PositionChanged += OnPosition;
        Seen.Presence.For(this).Changed += (_, _) => { if (Seen.Presence.For(this).IsSeen) OnPosition(); }; // 3.17: catch up
        _player.Error += msg => Toast(msg);
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Save(); };

        LookChanged += () => { ColorChrome(); RebuildPage(); _miniShown = null; OnTrack(); };
        ColorChrome();

        SourceInitialized += (_, _) =>
        {
            _session = new PlayerMediaSession(new WindowInteropHelper(this).Handle) { LiveApp = "music" };
            _session.PlayPressed += () => _player.Play();
            _session.PausePressed += () => _player.Pause();
            _session.StopPressed += () => _player.Pause();
            _session.NextPressed += () => _player.Next();
            _session.PreviousPressed += () => _player.Previous();
        };
        Loaded += (_, _) => Start();
        Closing += (_, _) => Save();
        Closed += (_, _) =>
        {
            _scan?.Cancel();
            _saveTimer.Stop();
            _player.Dispose();
            _session?.Dispose();
        };
        PreviewKeyDown += OnKey;
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) { e.Handled = true; _ = PlayFiles(files); }
        };
    }

    void ColorChrome()
    {
        _mini.Background = P.Bar;
        _tabs.Background = P.Bar;
        _miniTitle.Foreground = P.Text;
        _miniArtist.Foreground = P.SubText;
        _miniPlay.SetForeground(P.Text);
        _miniNext.SetForeground(P.Text);
        _back.SetForeground(P.Text);
        foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
        _miniProgress.Background = AccentBrush;
        BuildTabs();
    }

    void BuildTabs()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 4, 0) };
        Border Tab(string glyph, string label, bool on, Action act)
        {
            var fg = on ? (Brush)AccentBrush : P.SubText;
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            s.Children.Add(Ui.Icon(glyph, 20, fg));
            var t = Ui.Text(label, 11, fg, FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            s.Children.Add(t);
            var b = new Border { Child = s, Width = 84, Height = 56, CornerRadius = new CornerRadius(28), Background = on ? new SolidColorBrush(Color.FromArgb(P.IsLight ? (byte)0x14 : (byte)0x26, 0x80, 0x80, 0x80)) : Brushes.Transparent };
            AutomationProperties.SetName(b, label);
            AutomationProperties.SetItemStatus(b, on ? "Selected" : "");
            Kit.Pressable(b, act);
            return b;
        }
        row.Children.Add(Tab(G.Library, "Library", !_searchTab, () => { _searchTab = false; ShowRoot(); }));
        row.Children.Add(Tab(G.Search, "Search", _searchTab, () => { _searchTab = true; ShowRoot(); }));
        _tabs.Child = row;
    }

    async void Start()
    {
        Library.LoadCached();
        ShowRoot();
        // Pick up where you left off (paused).
        var queue = Settings.Queue.Where(File.Exists).ToList();
        if (queue.Count > 0 && _pendingArg is null)
        {
            bool shuffle = _player.Shuffle;
            _player.RestoreShuffle(false); // the saved queue is already in play order
            _player.PlayList(queue, Math.Clamp(Settings.QueueIndex, 0, queue.Count - 1), autoplay: false, at: TimeSpan.FromSeconds(Settings.Position));
            _player.RestoreShuffle(shuffle);
        }
        else OnTrack();
        if (_pendingArg is { } arg) { _pendingArg = null; OpenArg(arg); }
        await Task.Delay(400);
        Rescan(quiet: true);
    }

    // ───────── navigation ─────────

    /// <summary>The Library section or the Search page (clears anything opened on top).</summary>
    void ShowRoot()
    {
        _stack.Clear();
        if (_searchTab) _stack.Add(("Search", BuildSearch));
        else _stack.Add((Sections[Math.Clamp(Settings.Section, 0, Sections.Length - 1)], BuildLibrary));
        BuildTabs();
        RebuildPage();
    }

    void Push(string title, Func<FrameworkElement> build)
    {
        if (_np.IsOpen) _np.Hide();
        _stack.Add((title, build));
        RebuildPage(slide: true);
    }

    void GoBack()
    {
        if (_stack.Count <= 1) return;
        _stack.RemoveAt(_stack.Count - 1);
        RebuildPage();
    }

    void RebuildPage(bool slide = false)
    {
        if (_stack.Count == 0) return;
        var (title, build) = _stack[^1];
        TitleText.Text = title;
        _back.Visibility = _stack.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _liveList = null;
        FrameworkElement page;
        try { page = build(); }
        catch (Exception ex) { Log.Error("Arctolite Music page", ex); page = Text("Something went wrong: " + ex.Message, 16, sub: true, wrap: true); }
        _pageHost.Children.Clear();
        _pageHost.Children.Add(page);
        if (slide)
        {
            var tr = new TranslateTransform(40, 0);
            page.RenderTransform = tr;
            page.Opacity = 0;
            Anim.Fade(page, 1, 180);
            Anim.To(tr, TranslateTransform.XProperty, 0, 320, Anim.Decelerate);
        }
    }

    // ───────── library pages ─────────

    FrameworkElement BuildLibrary()
    {
        if (Library.Tracks.Count == 0) return EmptyLibrary();
        int section = Math.Clamp(Settings.Section, 0, Sections.Length - 1);
        var seg = Kit.Segmented(P, Sections, section, i =>
        {
            Settings.Section = i;
            SaveSoon();
            ShowRoot();
        });
        seg.MaxWidth = 620;
        seg.HorizontalAlignment = HorizontalAlignment.Left;
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        header.Children.Add(seg);
        var grid = new VirtualGrid { Header = header };
        _liveList = grid;
        switch (section)
        {
            case 0:
                {
                    var albums = SortAlbums(Library.Albums).ToList();
                    var sort = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
                    sort.Children.Add(Text($"{albums.Count:N0} albums", 14, sub: true));
                    var sortBtn = Text("  ·  Sort: " + new[] { "Title", "Artist", "Recently Added", "Year" }[Math.Clamp(Settings.AlbumSort, 0, 3)], 14);
                    sortBtn.Foreground = AccentBrush;
                    sortBtn.Cursor = Cursors.Hand;
                    sortBtn.MinHeight = 32;
                    sortBtn.MouseLeftButtonUp += (_, _) => ShowMenu(new List<MenuItemSpec>
                    {
                        new(G.Album, "Title", () => SetSort(0)), new(G.Artist, "Artist", () => SetSort(1)),
                        new(G.Clock, "Recently Added", () => SetSort(2)), new(G.Clock, "Year", () => SetSort(3)),
                    }, sortBtn, "Sort albums by");
                    sort.Children.Add(sortBtn);
                    header.Children.Add(sort);
                    grid.Set(albums.Count, i => AlbumTile(albums[i]), w => w + 58, 170, 18);
                    break;
                }
            case 1:
                {
                    var artists = Artists();
                    header.Children.Add(Count(artists.Count, "artist"));
                    grid.Set(artists.Count, i => ArtistRow(artists[i].name, artists[i].albums), _ => 72);
                    break;
                }
            case 2:
                {
                    var songs = Library.Tracks.OrderBy(t => QueueMath.SortKey(t.Title), StringComparer.Ordinal).ToList();
                    var paths = songs.Select(t => t.Path).ToList();
                    header.Children.Add(PlayButtons(() => paths, $"{songs.Count:N0} songs"));
                    grid.Set(songs.Count, i => SongRow(songs[i], () => _player.PlayList(paths, i)), _ => 64);
                    break;
                }
            case 3:
                {
                    var genres = Library.Tracks.GroupBy(t => t.Genre.Length > 0 ? t.Genre : "Unknown Genre", StringComparer.OrdinalIgnoreCase)
                        .Select(g => (name: g.Key, count: g.Count())).OrderBy(g => g.name, StringComparer.CurrentCultureIgnoreCase).ToList();
                    header.Children.Add(Count(genres.Count, "genre"));
                    grid.Set(genres.Count, i => ListRow(G.Tag, genres[i].name, $"{genres[i].count:N0} songs", () => ShowGenre(genres[i].name)), _ => 64);
                    break;
                }
            default:
                {
                    var lists = Settings.Playlists;
                    var tools = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
                    var add = Kit.Pill(P, G.Add, "New Playlist", Accent, () => NewPlaylist(null));
                    add.Margin = new Thickness(0, 0, 10, 8);
                    tools.Children.Add(add);
                    var import = Kit.Pill(P, G.Import, "Import", Accent, ImportPlaylist);
                    import.Margin = new Thickness(0, 0, 10, 8);
                    tools.Children.Add(import);
                    header.Children.Add(tools);
                    if (lists.Count == 0) header.Children.Add(Text("No playlists yet. Make one here, or long-press any song and choose “Add to a Playlist”.", 15, sub: true, wrap: true));
                    grid.Set(lists.Count, i => ListRow(G.List, lists[i].Name, $"{lists[i].Paths.Count:N0} songs", () => ShowPlaylist(lists[i]), () => PlaylistMenu(lists[i], null)), _ => 64);
                    break;
                }
        }
        return grid;
    }

    void SetSort(int s) { Settings.AlbumSort = s; SaveSoon(); ShowRoot(); }

    IEnumerable<Album> SortAlbums(IEnumerable<Album> albums) => Settings.AlbumSort switch
    {
        1 => albums.OrderBy(a => QueueMath.SortKey(a.Artist), StringComparer.Ordinal).ThenBy(a => a.Year).ThenBy(a => QueueMath.SortKey(a.Title), StringComparer.Ordinal),
        2 => albums.OrderByDescending(a => a.Added),
        3 => albums.OrderByDescending(a => a.Year).ThenBy(a => QueueMath.SortKey(a.Title), StringComparer.Ordinal),
        _ => albums.OrderBy(a => QueueMath.SortKey(a.Title), StringComparer.Ordinal),
    };

    static string ArtistOf(Track t) => t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.ShownArtist;

    List<(string name, List<Album> albums)> Artists() =>
        Library.Albums.SelectMany(a => a.Tracks.Select(t => (name: ArtistOf(t), a)))
            .GroupBy(x => x.name, StringComparer.OrdinalIgnoreCase)
            .Select(g => (name: g.First().name, albums: g.Select(x => x.a).Distinct().ToList()))
            .OrderBy(x => QueueMath.SortKey(x.name), StringComparer.Ordinal).ToList();

    TextBlock Count(int n, string what)
    {
        var t = Text($"{n:N0} {what}{(n == 1 ? "" : "s")}", 14, sub: true);
        t.Margin = new Thickness(0, 12, 0, 0);
        return t;
    }

    FrameworkElement EmptyLibrary()
    {
        bool scanning = _scan is not null;
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 480, Margin = new Thickness(24, 0, 24, 120) };
        s.Children.Add(Ui.Icon(G.Note, 64, AccentBrush));
        var h = Text(scanning ? "Looking for music…" : "No music yet", 26, weight: FontWeights.Bold);
        h.HorizontalAlignment = HorizontalAlignment.Center;
        h.Margin = new Thickness(0, 18, 0, 8);
        s.Children.Add(h);
        var t = Text(scanning ? "Arctolite Music is reading your Music folder. Songs appear as soon as it's done." :
            "Songs in your Music folder appear here. Add another folder (an external drive, OneDrive), or open some songs.", 16, sub: true, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        s.Children.Add(t);
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0) };
        var a = Kit.Pill(P, G.Folder, "Add a Folder", Accent, AddFolder, filled: true, onAccent: Theme.OnAccent);
        a.Margin = new Thickness(6);
        // Filled like "Add a Folder": accent fill with on-accent text, readable with any accent (black included).
        var o = Kit.Pill(P, G.Open, "Open Songs", Accent, OpenFiles, filled: true, onAccent: Theme.OnAccent);
        o.Margin = new Thickness(6);
        row.Children.Add(a);
        row.Children.Add(o);
        s.Children.Add(row);
        return s;
    }

    FrameworkElement AlbumTile(Album a)
    {
        var g = new Grid { Background = Brushes.Transparent };
        g.RowDefinitions.Add(new RowDefinition());
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });
        var art = Kit.ArtBox(P, 10, G.Album, 40);
        Kit.SetArt(art, a.Art, 360);
        g.Children.Add(art);
        var names = new StackPanel { Margin = new Thickness(2, 6, 2, 0) };
        names.Children.Add(Text(a.Title, 15, weight: FontWeights.SemiBold));
        names.Children.Add(Text(a.Artist, 14, sub: true));
        Grid.SetRow(names, 1);
        g.Children.Add(names);
        AutomationProperties.SetName(g, a.Title + ", " + a.Artist);
        Kit.Pressable(g, () => ShowAlbum(a), () => AlbumMenu(a, g));
        return g;
    }

    FrameworkElement ArtistRow(string name, List<Album> albums)
    {
        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var art = Kit.ArtBox(P, 28, G.Artist, 22);
        art.Width = art.Height = 56;
        art.HorizontalAlignment = HorizontalAlignment.Left;
        Kit.SetArt(art, albums.Select(a => a.Art).FirstOrDefault(x => x is not null), 120);
        row.Children.Add(art);
        var t = Text(name, 17, weight: FontWeights.SemiBold);
        Grid.SetColumn(t, 1);
        row.Children.Add(t);
        row.Children.Add(Separator(70, 2));
        AutomationProperties.SetName(row, name);
        Kit.Pressable(row, () => ShowArtist(name), () => ShowMenu(new List<MenuItemSpec>
        {
            new(G.Play, "Play", () => PlayPaths(ArtistTracks(name), 0)),
            new(G.Shuffle, "Shuffle", () => PlayPaths(ArtistTracks(name), -1)),
            new(G.Next, "Play Next", () => _player.PlayNext(ArtistTracks(name))),
            new(G.Queue, "Add to Queue", () => _player.AddToQueue(ArtistTracks(name))),
        }, row, name));
        return row;
    }

    Border Separator(double left, int span)
    {
        var b = new Border { Height = 1, Background = P.Line, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(left, 0, 0, 0), IsHitTestVisible = false };
        Grid.SetColumnSpan(b, span);
        return b;
    }

    FrameworkElement ListRow(string glyph, string title, string detail, Action open, Action? hold = null)
    {
        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Kit.ArtBox(P, 8, glyph, 20);
        icon.Width = icon.Height = 44;
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        row.Children.Add(icon);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Text(title, 16, weight: FontWeights.SemiBold));
        names.Children.Add(Text(detail, 13, sub: true));
        Grid.SetColumn(names, 1);
        row.Children.Add(names);
        var chevron = Ui.Icon(Glyph.ChevronRight, 14, P.SubText);
        chevron.Margin = new Thickness(8, 0, 8, 0);
        Grid.SetColumn(chevron, 2);
        row.Children.Add(chevron);
        row.Children.Add(Separator(56, 3));
        AutomationProperties.SetName(row, title);
        Kit.Pressable(row, open, hold);
        return row;
    }

    /// <summary>A song row: artwork (or track number in an album), title, artist, length and a "…" button.</summary>
    FrameworkElement SongRow(Track t, Action play, bool number = false, bool showArtist = true, Action<List<MenuItemSpec>>? extra = null)
    {
        bool current = string.Equals(_player.Current, t.Path, StringComparison.OrdinalIgnoreCase);
        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(number ? 40 : 58) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (number)
        {
            FrameworkElement n = current ? Ui.Icon(G.Volume, 15, AccentBrush) : Text(t.Number > 0 ? t.Number.ToString() : "·", 15, sub: true);
            n.HorizontalAlignment = HorizontalAlignment.Left;
            n.Margin = new Thickness(4, 0, 0, 0);
            row.Children.Add(n);
        }
        else
        {
            var art = Kit.ArtBox(P, 6, G.Note, 18);
            art.Width = art.Height = 46;
            art.HorizontalAlignment = HorizontalAlignment.Left;
            Kit.SetArt(art, t.Art, 96);
            row.Children.Add(art);
        }
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Text(t.Title, 16, weight: current ? FontWeights.SemiBold : FontWeights.Normal);
        if (current) title.Foreground = AccentBrush;
        names.Children.Add(title);
        if (showArtist) names.Children.Add(Text(t.ShownArtist + (t.Album.Length > 0 && !number ? " · " + t.Album : ""), 13, sub: true));
        Grid.SetColumn(names, 1);
        row.Children.Add(names);
        var len = Text(t.DurationMs > 0 ? QueueMath.Time(t.Duration) : "", 14, sub: true);
        len.Margin = new Thickness(10, 0, 4, 0);
        Grid.SetColumn(len, 2);
        row.Children.Add(len);
        GlassButton? more = null;
        more = IconButton(G.More, "More for " + t.Title, () => SongMenu(t.Path, more, extra: extra), 44);
        more.Margin = new Thickness(0);
        Grid.SetColumn(more, 3);
        row.Children.Add(more);
        row.Children.Add(Separator(number ? 40 : 58, 4));
        AutomationProperties.SetName(row, $"{t.Title}, {t.ShownArtist}{(current ? ", now playing" : "")}");
        Kit.Pressable(row, play, () => SongMenu(t.Path, row, extra: extra));
        return row;
    }

    StackPanel PlayButtons(Func<IReadOnlyList<string>> paths, string? caption)
    {
        var s = new StackPanel { Margin = new Thickness(0, 14, 0, 6) };
        var row = new WrapPanel();
        var play = Kit.Pill(P, G.Play, "Play", Accent, () => PlayPaths(paths(), 0));
        play.Margin = new Thickness(0, 0, 12, 8);
        var shuffle = Kit.Pill(P, G.Shuffle, "Shuffle", Accent, () => PlayPaths(paths(), -1));
        shuffle.Margin = new Thickness(0, 0, 12, 8);
        row.Children.Add(play);
        row.Children.Add(shuffle);
        s.Children.Add(row);
        if (caption is not null) s.Children.Add(Text(caption, 14, sub: true));
        return s;
    }

    /// <summary>Plays songs from <paramref name="start"/>; -1 shuffles them.</summary>
    void PlayPaths(IReadOnlyList<string> paths, int start)
    {
        if (paths.Count == 0) return;
        if (start < 0)
        {
            _player.Shuffle = true;
            Settings.Shuffle = true;
            _player.PlayList(paths, Random.Shared.Next(paths.Count));
            _np.Refresh();
        }
        else _player.PlayList(paths, start);
        SaveSoon();
    }

    void ShuffleAll()
    {
        if (Library.Tracks.Count == 0) { Toast("Your library is empty."); return; }
        PlayPaths(Library.Tracks.Select(t => t.Path).ToList(), -1);
    }

    List<string> ArtistTracks(string name)
    {
        bool Match(Track t) => Same(ArtistOf(t), name) || Same(t.ShownArtist, name);
        return Library.Albums.Where(a => a.Tracks.Any(Match)).OrderBy(a => a.Year).SelectMany(a => a.Tracks.Where(Match)).Select(t => t.Path).ToList();
    }

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ───────── album, artist, genre, playlist pages ─────────

    public void ShowAlbum(Album a) => Push(a.Title, () => BuildAlbum(a.Key));

    FrameworkElement BuildAlbum(string key)
    {
        var a = Library.Albums.FirstOrDefault(x => x.Key == key);
        if (a is null) return Text("This album is no longer in your library.", 16, sub: true);
        var page = new StackPanel { MaxWidth = 980, Margin = new Thickness(24, 0, 24, 170) };
        var head = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var art = Kit.ArtBox(P, 14, G.Album, 70);
        art.Width = art.Height = 260;
        art.VerticalAlignment = VerticalAlignment.Top;
        art.HorizontalAlignment = HorizontalAlignment.Left;
        art.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 8, Direction = 270, Opacity = P.IsLight ? 0.2 : 0.5 };
        Kit.SetArt(art, a.Art, 600);
        head.Children.Add(art);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 0, 0) };
        var title = Text(a.Title, 28, weight: FontWeights.Bold, wrap: true);
        title.FontFamily = Theme.DisplayFont;
        info.Children.Add(title);
        var artist = Text(a.Artist, 22, wrap: true);
        artist.Foreground = AccentBrush;
        artist.Cursor = Cursors.Hand;
        artist.MouseLeftButtonUp += (_, e) => { e.Handled = true; ShowArtist(a.Artist); };
        info.Children.Add(artist);
        var meta = string.Join(" · ", new[] { a.Genre, a.Year > 0 ? a.Year.ToString() : "" }.Where(x => x.Length > 0));
        if (meta.Length > 0) info.Children.Add(Text(meta, 14, sub: true));
        var paths = a.Tracks.Select(t => t.Path).ToList();
        info.Children.Add(PlayButtons(() => paths, null));
        Grid.SetColumn(info, 1);
        head.Children.Add(info);
        // Narrow windows: artwork on top, centred, like the iPhone.
        head.SizeChanged += (_, _) =>
        {
            bool narrow = head.ActualWidth < 620;
            Grid.SetColumn(info, narrow ? 0 : 1);
            Grid.SetRow(info, narrow ? 1 : 0);
            Grid.SetColumnSpan(info, narrow ? 2 : 1);
            info.Margin = narrow ? new Thickness(0, 18, 0, 0) : new Thickness(24, 0, 0, 0);
            art.HorizontalAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            Grid.SetColumnSpan(art, narrow ? 2 : 1);
        };
        page.Children.Add(head);
        bool discs = a.Tracks.Select(t => t.Disc).Distinct().Count() > 1;
        int lastDisc = -1;
        for (int i = 0; i < a.Tracks.Count; i++)
        {
            var t = a.Tracks[i];
            if (discs && t.Disc != lastDisc)
            {
                lastDisc = t.Disc;
                var d = Text("Disc " + Math.Max(1, t.Disc), 15, sub: true, weight: FontWeights.SemiBold);
                d.Margin = new Thickness(0, 16, 0, 4);
                page.Children.Add(d);
            }
            int idx = i;
            var row = SongRow(t, () => _player.PlayList(paths, idx), number: true, showArtist: !Same(t.ShownArtist, a.Artist));
            row.Height = 56;
            page.Children.Add(row);
        }
        var foot = Text($"{a.Tracks.Count} song{(a.Tracks.Count == 1 ? "" : "s")}, {(int)Math.Round(a.Duration.TotalMinutes)} minutes", 14, sub: true);
        foot.Margin = new Thickness(0, 14, 0, 0);
        page.Children.Add(foot);
        return Kit.Scroller(page);
    }

    public void ShowArtist(string name) => Push(name, () =>
    {
        var albums = Library.Albums.Where(a => Same(a.Artist, name) || a.Tracks.Any(t => Same(t.ShownArtist, name))).OrderByDescending(a => a.Year).ToList();
        return AlbumsAndSongs(albums, ArtistTracks(name), true);
    });

    void ShowGenre(string genre) => Push(genre, () =>
    {
        bool unknown = genre == "Unknown Genre";
        bool Match(Track t) => unknown ? t.Genre.Length == 0 : Same(t.Genre, genre);
        var albums = Library.Albums.Where(a => a.Tracks.Any(Match)).OrderBy(a => QueueMath.SortKey(a.Artist), StringComparer.Ordinal).ToList();
        return AlbumsAndSongs(albums, albums.SelectMany(a => a.Tracks.Where(Match)).Select(t => t.Path).ToList(), false);
    });

    FrameworkElement AlbumsAndSongs(List<Album> albums, List<string> paths, bool songs)
    {
        var page = new StackPanel { Margin = new Thickness(24, 0, 24, 170) };
        page.Children.Add(PlayButtons(() => paths, $"{albums.Count} album{(albums.Count == 1 ? "" : "s")}, {paths.Count} song{(paths.Count == 1 ? "" : "s")}"));
        var wrap = new WrapPanel { Margin = new Thickness(0, 10, -18, 0) };
        foreach (var a in albums)
        {
            var tile = AlbumTile(a);
            tile.Width = 180;
            tile.Height = 238;
            tile.Margin = new Thickness(0, 0, 18, 18);
            wrap.Children.Add(tile);
        }
        page.Children.Add(wrap);
        if (songs)
        {
            var h = Text("Songs", 22, weight: FontWeights.Bold);
            h.Margin = new Thickness(0, 10, 0, 6);
            page.Children.Add(h);
            for (int i = 0; i < Math.Min(paths.Count, 200); i++)
            {
                int idx = i;
                if (Library.Find(paths[i]) is not { } t) continue;
                var row = SongRow(t, () => _player.PlayList(paths, idx));
                row.Height = 64;
                page.Children.Add(row);
            }
        }
        return Kit.Scroller(page);
    }

    void ShowPlaylist(Playlist pl) => Push(pl.Name, () => BuildPlaylist(pl));

    FrameworkElement BuildPlaylist(Playlist pl)
    {
        var page = new StackPanel { MaxWidth = 980, Margin = new Thickness(24, 0, 24, 170) };
        var paths = pl.Paths.ToList();
        var head = PlayButtons(() => pl.Paths.Where(File.Exists).ToList(), $"{paths.Count} song{(paths.Count == 1 ? "" : "s")}");
        Border? edit = null;
        edit = Kit.Pill(P, G.More, "Edit", Accent, () => PlaylistMenu(pl, edit));
        edit.Margin = new Thickness(0, 0, 12, 8);
        ((WrapPanel)head.Children[0]).Children.Add(edit);
        page.Children.Add(head);
        if (paths.Count == 0)
            page.Children.Add(Text("This playlist is empty. Long-press a song (or use its “…” button) and choose “Add to a Playlist”.", 15, sub: true, wrap: true));
        for (int i = 0; i < paths.Count; i++)
        {
            int idx = i;
            var t = Library.Find(paths[i]) ?? new Track { Path = paths[i], Title = System.IO.Path.GetFileNameWithoutExtension(paths[i]), Artist = File.Exists(paths[i]) ? "" : "Missing file" };
            var row = SongRow(t, () => _player.PlayList(pl.Paths.Where(File.Exists).ToList(), Math.Max(0, pl.Paths.Take(idx).Count(File.Exists))), extra: items =>
            {
                items.Add(new("-", "-", null));
                items.Add(new(G.MoveUp, "Move Up", () => MoveInPlaylist(pl, idx, idx - 1), Enabled: idx > 0));
                items.Add(new(G.MoveDown, "Move Down", () => MoveInPlaylist(pl, idx, idx + 1), Enabled: idx + 1 < pl.Paths.Count));
                items.Add(new(G.Delete, "Remove from Playlist", () => { if (idx < pl.Paths.Count) pl.Paths.RemoveAt(idx); SaveSoon(); KeepScroll(RebuildPage); }, Danger: true));
            });
            row.Height = 64;
            page.Children.Add(row);
        }
        return Kit.Scroller(page);
    }

    void MoveInPlaylist(Playlist pl, int from, int to)
    {
        if (from < 0 || to < 0 || from >= pl.Paths.Count || to >= pl.Paths.Count) return;
        var p = pl.Paths[from];
        pl.Paths.RemoveAt(from);
        pl.Paths.Insert(to, p);
        SaveSoon();
        KeepScroll(RebuildPage);
    }

    /// <summary>Rebuilds a scrolling page without jumping back to the top.</summary>
    void KeepScroll(Action<bool> rebuild)
    {
        double offset = _pageHost.Children.OfType<ScrollViewer>().FirstOrDefault()?.VerticalOffset ?? 0;
        rebuild(false);
        if (_pageHost.Children.OfType<ScrollViewer>().FirstOrDefault() is { } fresh)
            fresh.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => fresh.ScrollToVerticalOffset(offset));
    }

    // ───────── search ─────────

    FrameworkElement BuildSearch()
    {
        var page = new StackPanel { MaxWidth = 980, Margin = new Thickness(24, 0, 24, 170) };
        var box = new GlassTextBox("Artists, albums and songs", _query, 18);
        box.Box.Foreground = P.Text;
        box.Box.CaretBrush = P.Text;
        page.Children.Add(box);
        var results = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        page.Children.Add(results);
        var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        debounce.Tick += (_, _) => { debounce.Stop(); FillSearch(results, box.Text.Trim()); };
        box.Box.TextChanged += (_, _) => { _query = box.Text; debounce.Stop(); debounce.Start(); };
        box.Loaded += (_, _) => { box.Box.Focus(); box.Box.CaretIndex = box.Box.Text.Length; };
        FillSearch(results, _query.Trim());
        return Kit.Scroller(page);
    }

    void FillSearch(StackPanel results, string q)
    {
        results.Children.Clear();
        if (q.Length == 0)
        {
            results.Children.Add(Text(Library.Tracks.Count == 0 ? "Your library is empty." : $"Search {Library.Tracks.Count:N0} songs by title, artist, album or genre.", 15, sub: true, wrap: true));
            return;
        }
        bool Has(string s) => s.Contains(q, StringComparison.CurrentCultureIgnoreCase);
        var artists = Artists().Where(a => Has(a.name)).Take(6).ToList();
        var albums = Library.Albums.Where(a => Has(a.Title) || Has(a.Artist)).Take(12).ToList();
        var songs = Library.Tracks.Where(t => Has(t.Title) || Has(t.ShownArtist) || Has(t.Album) || Has(t.Genre))
            .OrderByDescending(t => t.Title.StartsWith(q, StringComparison.CurrentCultureIgnoreCase)).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).Take(60).ToList();
        if (artists.Count + albums.Count + songs.Count == 0)
        {
            results.Children.Add(Text($"Nothing found for “{q}”.", 16, sub: true));
            return;
        }
        void Heading(string s)
        {
            var h = Text(s, 22, weight: FontWeights.Bold);
            h.Margin = new Thickness(0, 14, 0, 8);
            results.Children.Add(h);
        }
        if (artists.Count > 0)
        {
            Heading("Artists");
            foreach (var a in artists) { var r = ArtistRow(a.name, a.albums); r.Height = 72; results.Children.Add(r); }
        }
        if (albums.Count > 0)
        {
            Heading("Albums");
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, -18, 0) };
            foreach (var a in albums) { var t = AlbumTile(a); t.Width = 170; t.Height = 228; t.Margin = new Thickness(0, 0, 18, 18); wrap.Children.Add(t); }
            results.Children.Add(wrap);
        }
        if (songs.Count > 0)
        {
            Heading("Songs");
            var paths = songs.Select(s => s.Path).ToList();
            for (int i = 0; i < songs.Count; i++)
            {
                int idx = i;
                var r = SongRow(songs[i], () => _player.PlayList(paths, idx));
                r.Height = 64;
                results.Children.Add(r);
            }
        }
    }

    // ───────── menus ─────────

    /// <summary>The menu for one song (long-press, right-click or its "…" button).</summary>
    public void SongMenu(string path, FrameworkElement? anchor, bool nowPlaying = false, Action<List<MenuItemSpec>>? extra = null)
    {
        var t = Library.Find(path);
        var one = new[] { path };
        var items = new List<MenuItemSpec>();
        if (!nowPlaying)
        {
            items.Add(new(G.Play, "Play", () => _player.PlayList(one, 0)));
            items.Add(new(G.Next, "Play Next", () => { _player.PlayNext(one); Toast("Plays next"); }));
            items.Add(new(G.Queue, "Add to Queue", () => { _player.AddToQueue(one); Toast("Added to the queue"); }));
        }
        items.Add(new(G.Add, "Add to a Playlist…", () => AddToPlaylist(one)));
        if (t is not null)
        {
            items.Add(new(G.Album, "Go to Album", () =>
            {
                if (Library.Albums.FirstOrDefault(a => a.Key == t.AlbumKey) is { } al) ShowAlbum(al);
            }));
            items.Add(new(G.Artist, "Go to Artist", () => ShowArtist(ArtistOf(t))));
        }
        items.Add(new(G.Folder, "Show in Folder", () => ShowInFolder(path)));
        extra?.Invoke(items);
        ShowMenu(items, anchor, t?.Title ?? System.IO.Path.GetFileNameWithoutExtension(path));
    }

    void AlbumMenu(Album a, FrameworkElement anchor)
    {
        var paths = a.Tracks.Select(t => t.Path).ToList();
        ShowMenu(new List<MenuItemSpec>
        {
            new(G.Play, "Play", () => PlayPaths(paths, 0)),
            new(G.Shuffle, "Shuffle", () => PlayPaths(paths, -1)),
            new(G.Next, "Play Next", () => { _player.PlayNext(paths); Toast("Plays next"); }),
            new(G.Queue, "Add to Queue", () => { _player.AddToQueue(paths); Toast("Added to the queue"); }),
            new(G.Add, "Add to a Playlist…", () => AddToPlaylist(paths)),
            new(G.Artist, "Go to Artist", () => ShowArtist(a.Artist)),
            new(G.Folder, "Show in Folder", () => ShowInFolder(paths[0])),
        }, anchor, a.Title);
    }

    void PlaylistMenu(Playlist pl, FrameworkElement? anchor)
    {
        ShowMenu(new List<MenuItemSpec>
        {
            new(G.Play, "Play", () => PlayPaths(pl.Paths.Where(File.Exists).ToList(), 0)),
            new(G.Next, "Play Next", () => _player.PlayNext(pl.Paths.Where(File.Exists).ToList())),
            new(G.Rename, "Rename…", async () =>
            {
                var name = await Sheets.Prompt("Rename Playlist", "Name", pl.Name);
                if (string.IsNullOrWhiteSpace(name)) return;
                pl.Name = name.Trim();
                SaveSoon();
                if (_stack.Count > 1) _stack[^1] = (pl.Name, () => BuildPlaylist(pl));
                RebuildPage();
            }),
            new(G.Share, "Export as .m3u8…", () => ExportPlaylist(pl)),
            new(G.Delete, "Delete Playlist", async () =>
            {
                if (!await Sheets.Confirm("Delete “" + pl.Name + "”?", "The songs stay in your library.", "Delete", danger: true)) return;
                Settings.Playlists.Remove(pl);
                SaveSoon();
                ShowRoot();
            }, Danger: true),
        }, anchor, pl.Name);
    }

    async void AddToPlaylist(IReadOnlyList<string> paths)
    {
        var lists = Settings.Playlists;
        var options = new List<(string, string)> { (G.Add, "New Playlist…") };
        options.AddRange(lists.Select(l => (G.List, l.Name)));
        int pick = await Sheets.Pick("Add to a Playlist", options, paths.Count == 1 ? null : $"{paths.Count} songs");
        if (pick < 0) return;
        if (pick == 0) { NewPlaylist(paths); return; }
        var pl = lists[pick - 1];
        pl.Paths.AddRange(paths);
        SaveSoon();
        Toast($"Added to “{pl.Name}”");
    }

    async void NewPlaylist(IReadOnlyList<string>? paths)
    {
        var name = await Sheets.Prompt("New Playlist", "Name", "My Playlist", "Create");
        if (string.IsNullOrWhiteSpace(name)) return;
        var pl = new Playlist { Name = name.Trim() };
        if (paths is not null) pl.Paths.AddRange(paths);
        Settings.Playlists.Add(pl);
        SaveSoon();
        if (paths is null) ShowPlaylist(pl);
        else Toast($"Added to “{pl.Name}”");
    }

    async void ImportPlaylist()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = "Playlists (*.m3u8;*.m3u)|*.m3u8;*.m3u|All files|*.*", Title = "Import a playlist", Multiselect = true };
        if (dlg.ShowDialog(this) != true) return;
        foreach (var f in dlg.FileNames) await ImportPlaylistFile(f, play: false);
    }

    async Task ImportPlaylistFile(string file, bool play)
    {
        try
        {
            var text = await File.ReadAllTextAsync(file);
            var entries = M3u.Parse(text, System.IO.Path.GetDirectoryName(file) ?? "");
            var existing = entries.Where(e => File.Exists(e.Path)).Select(e => e.Path).ToList();
            if (existing.Count == 0) { Toast("None of the songs in this playlist were found."); return; }
            await Library.AddFilesAsync(existing.Where(p => Library.Find(p) is null).ToList());
            var pl = new Playlist { Name = System.IO.Path.GetFileNameWithoutExtension(file), Paths = existing };
            Settings.Playlists.Add(pl);
            SaveSoon();
            Toast(existing.Count == entries.Count ? $"Imported “{pl.Name}” ({existing.Count} songs)" : $"Imported “{pl.Name}”: {existing.Count} of {entries.Count} songs found");
            if (play) _player.PlayList(existing, 0);
            if (!_searchTab && Settings.Section == 4 && _stack.Count == 1) RebuildPage();
        }
        catch (Exception ex) { Toast("Couldn't import the playlist: " + ex.Message); }
    }

    void ExportPlaylist(Playlist pl)
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Filter = "Playlist (*.m3u8)|*.m3u8", FileName = pl.Name + ".m3u8", Title = "Export playlist" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var text = M3u.Write(pl.Paths.Select(p => Library.Find(p) is { } t ? new M3uEntry(p, $"{t.ShownArtist} - {t.Title}", t.Duration.TotalSeconds) : new M3uEntry(p, null, null)));
            File.WriteAllText(dlg.FileName, text, new System.Text.UTF8Encoding(false));
            Toast("Exported “" + System.IO.Path.GetFileName(dlg.FileName) + "”");
        }
        catch (Exception ex) { Toast("Couldn't export: " + ex.Message); }
    }

    static void ShowInFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Show in folder: " + ex.Message); }
    }

    // ───────── opening files and folders ─────────

    /// <summary>A file argument: a song plays with its folder as the queue, a playlist is imported, a folder is added.</summary>
    public async void OpenArg(string arg)
    {
        try
        {
            if (Directory.Exists(arg)) { AddFolderPath(arg); return; }
            if (!File.Exists(arg)) { Toast("Couldn't find " + arg); return; }
            var ext = System.IO.Path.GetExtension(arg).ToLowerInvariant();
            if (ext is ".m3u" or ".m3u8") { await ImportPlaylistFile(arg, play: true); return; }
            await PlayFiles(new[] { arg });
        }
        catch (Exception ex) { Log.Error("Arctolite Music open", ex); Toast("Couldn't open it: " + ex.Message); }
    }

    /// <summary>Plays dropped or opened songs. One song: its whole folder becomes the queue, in album order.</summary>
    async Task PlayFiles(IReadOnlyList<string> files)
    {
        foreach (var d in files.Where(Directory.Exists)) AddFolderPath(d);
        var songs = files.Where(f => File.Exists(f) && MusicLibrary.Extensions.Contains(System.IO.Path.GetExtension(f))).ToList();
        if (songs.Count == 0)
        {
            if (files.FirstOrDefault(f => System.IO.Path.GetExtension(f).ToLowerInvariant() is ".m3u" or ".m3u8") is { } list) await ImportPlaylistFile(list, play: true);
            return;
        }
        var start = songs[0];
        if (songs.Count == 1 && System.IO.Path.GetDirectoryName(start) is { } dir)
        {
            try { songs = Directory.EnumerateFiles(dir).Where(f => MusicLibrary.Extensions.Contains(System.IO.Path.GetExtension(f))).Take(500).ToList(); }
            catch { }
            if (!songs.Contains(start, StringComparer.OrdinalIgnoreCase)) songs.Insert(0, start);
        }
        var tracks = await Library.AddFilesAsync(songs);
        if (tracks.Count == 0) { Toast("Couldn't read " + System.IO.Path.GetFileName(start)); return; }
        var ordered = tracks.OrderBy(t => t.Disc).ThenBy(t => t.Number == 0 ? int.MaxValue : t.Number).ThenBy(t => System.IO.Path.GetFileName(t.Path), StringComparer.CurrentCultureIgnoreCase).Select(t => t.Path).ToList();
        int idx = Math.Max(0, ordered.FindIndex(p => string.Equals(p, start, StringComparison.OrdinalIgnoreCase)));
        _player.PlayList(ordered, idx);
        if (_stack.Count == 1 && !_searchTab) RebuildPage();
    }

    void OpenFiles()
    {
        var exts = string.Join(";", MusicLibrary.Extensions.Select(e => "*" + e));
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = $"Music ({exts})|{exts}|Playlists (*.m3u8;*.m3u)|*.m3u8;*.m3u|All files|*.*", Multiselect = true, Title = "Open songs" };
        if (dlg.ShowDialog(this) != true) return;
        if (dlg.FileNames.Length == 1) OpenArg(dlg.FileNames[0]);
        else _ = PlayFiles(dlg.FileNames);
    }

    void AddFolder()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "Add a folder of music", Multiselect = true };
        if (dlg.ShowDialog(this) != true) return;
        foreach (var f in dlg.FolderNames) AddFolderPath(f, rescan: false);
        Rescan(quiet: false);
    }

    void AddFolderPath(string folder, bool rescan = true)
    {
        if (!Settings.Folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) Settings.Folders.Add(folder);
        SaveSoon();
        if (rescan) Rescan(quiet: false);
    }

    /// <summary>Looks for new, changed and deleted songs in the background.</summary>
    void Rescan(bool quiet)
    {
        _scan?.Cancel();
        var cts = _scan = new CancellationTokenSource();
        bool empty = Library.Tracks.Count == 0;
        if (empty && _stack.Count == 1 && !_searchTab) RebuildPage();
        SetSubtitle("Looking for music…");
        var progress = new Progress<int>(n => { if (_scan == cts) SetSubtitle($"Looking for music… {n:N0} files"); });
        Library.ScanAsync(Settings, progress, cts.Token).ContinueWith(t =>
        {
            if (_scan != cts) return;
            _scan = null;
            SetSubtitle(null);
            if (t.IsCanceled) return;
            if (t.Exception is { } ex)
            {
                Log.Warn("Music scan: " + ex.InnerException?.Message);
                Toast("Couldn't read the library: " + ex.InnerException?.Message);
                return;
            }
            var (added, removed) = t.Result;
            if (!quiet || added + removed > 0 || empty)
            {
                if (_stack.Count == 1 || empty) RebuildPage();
                _np.Invalidate();
                if (!quiet) Toast($"{Library.Tracks.Count:N0} songs" + (added > 0 ? $" · {added:N0} new" : "") + (removed > 0 ? $" · {removed:N0} removed" : ""));
            }
            _miniShown = null;
            OnTrack();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ───────── settings ─────────

    async void ShowSettings()
    {
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Music Settings"));
            s.Children.Add(Ui.Text("Look", 15, Theme.SubText, FontWeights.SemiBold));
            var look = new LookChooser(Settings.Look);
            look.Chosen += l => { Settings.Look = l; SetLook(Settings.Look); SaveSoon(); };
            s.Children.Add(look);

            var head = Ui.Text("Library folders", 15, Theme.SubText, FontWeights.SemiBold);
            head.Margin = new Thickness(0, 18, 0, 6);
            s.Children.Add(head);
            var music = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var toggle = new ToggleSwitch(Settings.IncludeMusicFolder);
            toggle.Toggled += on => { Settings.IncludeMusicFolder = on; SaveSoon(); };
            DockPanel.SetDock(toggle, Dock.Right);
            music.Children.Add(toggle);
            music.Children.Add(Ui.Text("Your Music folder", 16, Theme.Text));
            s.Children.Add(music);
            var folders = new StackPanel();
            void Fill()
            {
                folders.Children.Clear();
                foreach (var f in Settings.Folders.ToList())
                {
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                    var remove = new GlassButton(G.Delete, null, danger: true) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44 };
                    AutomationProperties.SetName(remove, "Remove " + f);
                    remove.Click += () => { Settings.Folders.Remove(f); SaveSoon(); Fill(); };
                    DockPanel.SetDock(remove, Dock.Right);
                    row.Children.Add(remove);
                    var t = Ui.Text(f, 14, Theme.Text);
                    t.ToolTip = f;
                    row.Children.Add(t);
                    folders.Children.Add(row);
                }
            }
            Fill();
            s.Children.Add(folders);
            var add = new GlassButton(G.Folder, "Add a Folder…") { HorizontalAlignment = HorizontalAlignment.Left };
            add.Click += () =>
            {
                var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "Add a folder of music", Multiselect = true };
                if (dlg.ShowDialog(this) != true) return;
                foreach (var f in dlg.FolderNames) if (!Settings.Folders.Contains(f, StringComparer.OrdinalIgnoreCase)) Settings.Folders.Add(f);
                SaveSoon();
                Fill();
            };
            s.Children.Add(add);

            var lyr = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
            var lyrToggle = new ToggleSwitch(Settings.AutoLyrics);
            lyrToggle.Toggled += on => { Settings.AutoLyrics = on; SaveSoon(); };
            DockPanel.SetDock(lyrToggle, Dock.Right);
            lyr.Children.Add(lyrToggle);
            lyr.Children.Add(Ui.Text("Open Now Playing with lyrics", 16, Theme.Text));
            s.Children.Add(lyr);
            var hint = Ui.Text("Lyrics come from a .lrc file with the same name as the song (synced, highlighted as it plays) or from the song's own tags.", 13, Theme.SubText, wrap: true);
            hint.Margin = new Thickness(0, 6, 0, 0);
            s.Children.Add(hint);

            var rescan = new GlassButton(G.Refresh, "Rescan Now");
            rescan.Click += () => { done(true); Rescan(quiet: false); };
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(rescan, ok));
            return Kit.Scroller(s);
        }, 560);
    }

    public void SaveSoon() { _saveTimer.Stop(); _saveTimer.Start(); }

    void Save()
    {
        Settings.Volume = _player.Volume;
        Settings.Shuffle = _player.Shuffle;
        Settings.Repeat = _player.Repeat;
        Settings.Queue = _player.Queue.Select(e => e.Path).Take(5000).ToList();
        Settings.QueueIndex = Math.Max(0, _player.Index);
        Settings.Position = _player.Position.TotalSeconds;
        AppHost.Save(App, Settings);
    }

    // ───────── player events ─────────

    async void OnTrack()
    {
        var path = _player.Current;
        if (path is not null) _session?.SetTrack(path, true, _player.HasNext);
        else _session?.SetPlaying(null);
        // Lists mark the song playing.
        if (path != _miniShown)
        {
            if (_liveList is not null) _liveList.Refresh();
            else if (_stack.Count > 1) KeepScroll(RebuildPage);
        }
        if (Settings.AutoLyrics && _np.IsOpen) _np.SetPanel(1);
        if (path == _miniShown) return;
        _miniShown = path;
        var t = path is null ? null : Library.Find(path);
        _miniTitle.Text = t?.Title ?? (path is null ? "Not Playing" : System.IO.Path.GetFileNameWithoutExtension(path));
        _miniArtist.Text = t?.ShownArtist ?? "";
        _miniArtist.Visibility = _miniArtist.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var box = Kit.ArtBox(P, 8, G.Note, 20);
        box.Width = box.Height = 46;
        _miniContent.Children.Remove(_miniArt);
        _miniArt = box;
        _miniContent.Children.Insert(0, box);
        if (t?.Art is { } art) Kit.SetArt(box, art, 120);
        else if (path is not null)
        {
            var bytes = await Task.Run(() => MusicLibrary.EmbeddedArt(path));
            if (bytes is not null && _miniShown == path) Kit.SetArt(box, null, 120, bytes);
        }
    }

    void OnState()
    {
        bool playing = _player.IsPlaying;
        _miniPlay.GlyphText = playing ? G.Pause : G.Play;
        AutomationProperties.SetName(_miniPlay, playing ? "Pause" : "Play");
        _session?.SetPlaying(_player.Current is null ? null : playing);
    }

    void OnPosition()
    {
        if (!Seen.Presence.For(this).IsSeen) return; // 3.17: nobody can see the mini player's progress
        var d = _player.Duration.TotalSeconds;
        double f = d > 0 ? Math.Clamp(_player.Position.TotalSeconds / d, 0, 1) : 0;
        _miniProgress.Width = Math.Max(0, (_mini.ActualWidth - 36 - 17) * f);
    }

    public void NowPlayingClosed() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _mini.Focus());

    // ───────── keyboard ─────────

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool typing = Keyboard.FocusedElement is TextBox;
        if (key == Key.Escape && _np.IsOpen) { _np.Hide(); e.Handled = true; return; }
        if (key == Key.Space && !typing) { _player.TogglePlay(); e.Handled = true; return; }
        if (ctrl && key == Key.Right) { _player.Next(); e.Handled = true; }
        else if (ctrl && key == Key.Left) { _player.Previous(); e.Handled = true; }
        else if (ctrl && key == Key.Up) { _player.Volume += 0.05; _np.Refresh(); SaveSoon(); e.Handled = true; }
        else if (ctrl && key == Key.Down) { _player.Volume -= 0.05; _np.Refresh(); SaveSoon(); e.Handled = true; }
        else if (ctrl && key == Key.F) { if (_np.IsOpen) _np.Hide(); _searchTab = true; ShowRoot(); e.Handled = true; }
        else if (ctrl && key == Key.O) { OpenFiles(); e.Handled = true; }
        else if (ctrl && key == Key.S) { _player.Shuffle = !_player.Shuffle; _np.Refresh(); SaveSoon(); Toast(_player.Shuffle ? "Shuffle on" : "Shuffle off"); e.Handled = true; }
        else if (ctrl && key == Key.R) { _player.Repeat = (RepeatMode)(((int)_player.Repeat + 1) % 3); _np.Refresh(); SaveSoon(); Toast(_player.Repeat switch { RepeatMode.All => "Repeat all", RepeatMode.One => "Repeat one", _ => "Repeat off" }); e.Handled = true; }
        else if (ctrl && key == Key.L) { if (_np.IsOpen) _np.SetPanel(1); else _np.Show(1); e.Handled = true; }
        else if (ctrl && key == Key.U) { if (_np.IsOpen) _np.SetPanel(2); else _np.Show(2); e.Handled = true; }
        else if (ctrl && key == Key.P) { if (_np.IsOpen) _np.Hide(); else _np.Show(); e.Handled = true; }
        else if (((key == Key.Back && !typing) || (key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt)) && _stack.Count > 1 && !_np.IsOpen) { GoBack(); e.Handled = true; }
    }
}
