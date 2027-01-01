using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>
/// Arctolite Music's window: Library (Albums, Artists, Songs, Genres, Playlists) and Search, a mini player at the
/// bottom that opens the full Now Playing page, and macOS' media controls (media keys, Control Center) through
/// <see cref="NowPlayingCenter"/>. The pages are in MusicPages.cs, the menus and sheets in MusicMenus.cs.
/// </summary>
public sealed partial class MusicWindow : AppWindow
{
    static ArctoliteAppInfo Info => ArctoliteApps.Get("music");
    static readonly string[] Sections = { "Albums", "Artists", "Songs", "Genres", "Playlists" };

    public MusicSettings Settings { get; }
    public MusicLibrary Library { get; }
    readonly MusicPlayer _player = new();
    internal MusicPlayer Player => _player;
    readonly NowPlayingView _np;
    internal NowPlayingView NowPlaying => _np;
    readonly NowPlayingCenter _session = new();
    internal NowPlayingCenter Session => _session;
    readonly WindowSight _sight;
    internal WindowSight Sight => _sight;

    readonly Grid _pageHost = new();
    readonly Border _mini;
    readonly Grid _miniContent = new();
    Border _miniArt;
    readonly TextBlock _miniTitle, _miniArtist;
    readonly Border _miniProgress = new() { Height = 2, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(1), Margin = new Thickness(18, 0, 18, 1), IsHitTestVisible = false };
    readonly GlassButton _miniPlay, _miniNext;
    readonly Border _tabs;
    readonly GlassButton _back, _more;
    readonly List<(string title, Func<Control> build)> _stack = new();
    readonly Debouncer _save = new(TimeSpan.FromSeconds(1.5)), _look = new(TimeSpan.FromSeconds(3));
    VirtualGrid? _liveList;
    Action? _refreshSearch;
    CancellationTokenSource? _scan;
    bool _searchTab, _ready, _closed;
    string _query = "";
    string? _miniShown;
    IReadOnlyList<string>? _pending;

    public MusicWindow() : this(AppHost.Load<MusicSettings>(Info)) { }
    MusicWindow(MusicSettings settings) : base(Info, settings.Look, 1180, 820)
    {
        Settings = settings;
        if (Settings.Bands is not { Length: 10 }) Settings.Bands = new double[10];
        Library = new MusicLibrary(App);
        _player.KnownLength = p => Library.Find(p)?.Duration ?? default;
        _player.Volume = Settings.Volume;
        _player.Shuffle = Settings.Shuffle;
        _player.Repeat = Settings.Repeat;
        _player.SetEqualizer(Settings.Equalizer, Settings.Bands);
        Notes = new SongNotes(App);
        WireMore();
        Toasts.Margin = new Thickness(0, 0, 0, 96);

        _back = IconButton(G.Back, "Back", GoBack);
        _back.IsVisible = false;
        _back.Margin = new Thickness(-6, 0, 8, 0);
        Leading.Children.Add(_back);
        var open = new GlassButton(G.Open, "Open") { Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(open, "Open songs"); ToolTip.SetTip(open, "Open songs from anywhere on this Mac (⌘O). You can also drag them into this window."); open.Click += OpenFiles; Actions.Children.Add(open);
        AddAction(G.Shuffle, "Shuffle all songs", ShuffleAll);
        _more = AddAction(G.More, "More", ShowMore);

        Body.Children.Add(_pageHost);

        // Bottom: a tab capsule (Library · Search) and the mini player, floating over the content.
        var bottom = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 16, 16) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        _tabs = new Border { CornerRadius = new CornerRadius(30), Height = 60, Margin = new Thickness(0, 0, 12, 0), BorderThickness = new Thickness(1), BoxShadow = Ui.Shadow(18, 4, 0x38) };
        bottom.Children.Add(_tabs);

        _miniArt = Kit.ArtBox(P, 8, G.Note, 20);
        _miniArt.Width = _miniArt.Height = 42;
        _miniTitle = Ui.Text("Not Playing", 14, P.Text, FontWeights.SemiBold);
        _miniArtist = Ui.Text("", 12, P.SubText);
        _miniPlay = IconButton(G.Play, "Play", () => _player.TogglePlay(), 42);
        _miniNext = IconButton(G.Next, "Next", () => _player.Next(), 42);
        _miniContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _miniContent.ColumnDefinitions.Add(new ColumnDefinition());
        _miniContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _miniContent.Children.Add(_miniArt);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
        names.Children.Add(_miniTitle);
        names.Children.Add(_miniArtist);
        Grid.SetColumn(names, 1);
        _miniContent.Children.Add(names);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(_miniPlay);
        buttons.Children.Add(_miniNext);
        Grid.SetColumn(buttons, 2);
        _miniContent.Children.Add(buttons);
        var miniGrid = new Grid();
        miniGrid.Children.Add(_miniContent);
        miniGrid.Children.Add(_miniProgress);
        _mini = new Border { CornerRadius = new CornerRadius(30), Height = 60, Padding = new Thickness(10, 0, 8, 0), Child = miniGrid, BorderThickness = new Thickness(1), BoxShadow = Ui.Shadow(18, 4, 0x38) };
        AutomationProperties.SetName(_mini, "Now Playing");
        ToolTip.SetTip(_mini, "Open Now Playing");
        Kit.Pressable(_mini, () => _np!.Show(), () => { if (_player.Current is { } p) SongMenu(p, null, nowPlaying: true); });
        Grid.SetColumn(_mini, 1);
        bottom.Children.Add(_mini);
        Body.Children.Add(bottom);

        _np = new NowPlayingView(this, _player);
        Grid.SetRowSpan(_np, 2);
        Root.Children.Insert(Root.Children.IndexOf(Menu), _np);

        _player.TrackChanged += OnTrack;
        _player.StateChanged += OnState;
        _player.PositionChanged += OnPosition;
        _player.Jumped += TellMac;
        _player.Error += msg => Toast(msg); _player.Waiting += p => Toast($"Getting “{Library.Find(p)?.Title ?? Path.GetFileNameWithoutExtension(p)}” from iCloud. It plays as soon as it's here.");
        _player.Arrived += async p => { await Library.RereadAsync([p], false); if (_closed) return; if (_player.Current == p) { _miniShown = null; OnTrack(); _np.Invalidate(); } else _liveList?.Refresh(); };
        _sight = new WindowSight(this);
        _sight.Changed += () => _player.Seen = _sight.Seen;

        LookChanged += () => { ColorChrome(); RebuildPage(); _miniShown = null; OnTrack(); };
        ColorChrome();

        _session.PlayPressed += _player.Play;
        _session.PausePressed += _player.Pause;
        _session.TogglePressed += _player.TogglePlay;
        _session.NextPressed += _player.Next;
        _session.PreviousPressed += _player.Previous;
        _session.SeekPressed += _player.Seek;
        BuildPickBar(); BuildSmall(); StayOn();
        bool begun = false; Opened += (_, _) => { if (begun) return; begun = true; Start(); };
        Closing += (_, _) => { if (_small.IsVisible && !_staying) SetSmall(false); Save(); };
        Closed += (_, _) =>
        {
            _closed = true;
            _scan?.Cancel();
            _save.Cancel(); _look.Cancel();
            Library.Unwatch();
            _player.Dispose(); _measure?.Cancel(); _pageFit.Cancel(); _noteSave.Cancel(); Notes.Save();
            _session.Clear();
        };
        this.OnPreviewKeyDown(OnKey);
        // Songs, playlists and folders dropped anywhere on the window play; while they're held over it, it says so.
        DragDrop.SetAllowDrop(this, true); _dropGone.Tick += (_, _) => { _dropGone.Stop(); ShowDrop(false); };
        void Over(object? _, DragEventArgs e) { bool can = e.DataTransfer.Contains(DataFormat.File); e.DragEffects = can ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; _dropGone.Stop(); ShowDrop(can); }
        AddHandler(DragDrop.DragEnterEvent, Over); AddHandler(DragDrop.DragOverEvent, Over);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => { _dropGone.Stop(); _dropGone.Start(); }); // (also comes when it moves from one thing in the window to the next)
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            _dropGone.Stop(); ShowDrop(false); e.Handled = true;
            var files = e.DataTransfer.TryGetFiles()?.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().ToList();
            if (files is { Count: > 0 }) OpenFilesFromFinder(files); else Toast("Those aren't files on this Mac. Save the song first, then drop it here.");
        });
    }

    readonly DispatcherTimer _dropGone = new() { Interval = TimeSpan.FromMilliseconds(120) }; Border? _drop;
    void ShowDrop(bool on)
    {
        if (on == (_drop is not null)) return; if (!on) { Root.Children.Remove(_drop!); _drop = null; return; }
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Ui.Icon(G.Note, 44, P.AccentInk)); var t = Text("Drop to play", 22, weight: FontWeights.Bold); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 12, 0, 4); s.Children.Add(t); var u = Text("Songs, playlists, or a folder to add it to your library", 14, sub: true); u.HorizontalAlignment = HorizontalAlignment.Center; s.Children.Add(u);
        _drop = new Border { Background = P.Bar, BorderBrush = P.AccentInk, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(18), Margin = new Thickness(10), Child = s, IsHitTestVisible = false, ZIndex = 50 }; Grid.SetRowSpan(_drop, 2); Root.Children.Add(_drop);
    }

    void ColorChrome()
    {
        _mini.Background = _tabs.Background = P.Bar;
        _mini.BorderBrush = _tabs.BorderBrush = P.Line;
        _miniTitle.Foreground = P.Text;
        _miniArtist.Foreground = P.SubText;
        foreach (var b in new[] { _miniPlay, _miniNext, _back }) b.SetForeground(P.Text);
        foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
        _miniProgress.Background = P.AccentInk;
        BuildTabs(); BuildPickBar(); BuildSmall();
    }

    void BuildTabs()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 4, 0) };
        Border Tab(string glyph, string label, bool on, Action act)
        {
            var fg = on ? P.AccentText : P.SubText;
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            s.Children.Add(Ui.Icon(glyph, 17, fg));
            var t = Ui.Text(label, 11, fg, FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            s.Children.Add(t);
            var b = new Border { Child = s, Width = 78, Height = 50, CornerRadius = new CornerRadius(25), VerticalAlignment = VerticalAlignment.Center, Background = on ? new SolidColorBrush(Color.FromArgb(P.IsLight ? (byte)0x1C : (byte)0x30, 0x80, 0x80, 0x80)) : Brushes.Transparent };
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
        await Library.LoadCached();
        if (_closed) return;
        _ready = true;
        ShowRoot();
        if (_pending is { } files) { _pending = null; OpenFilesFromFinder(files); } // what was opened comes first, whatever the rest has to wait for
        // Pick up where you left off (paused).
        var saved = Settings.Queue.ToList();
        var queue = _opened == 0 && saved.Count > 0 ? await Task.Run(() => saved.Select((p, i) => (p, i)).Where(x => Cue.Exists(x.p)).ToList()) : [];
        if (_closed) return;
        if (queue.Count > 0 && _opened == 0 && _player.Queue.Count == 0) // (looking for them may have taken long: macOS may have asked something first)
        {
            bool shuffle = _player.Shuffle;
            _player.RestoreShuffle(false); // the saved queue is already in play order
            int at = queue.FindIndex(x => x.i == Settings.QueueIndex);
            _player.PlayList(queue.Select(x => x.p).ToList(), Math.Max(0, at), autoplay: false, at: TimeSpan.FromSeconds(at < 0 ? 0 : Settings.Position));
            _player.RestoreShuffle(shuffle);
        }
        else OnTrack();
        await Task.Delay(400);
        if (_closed) return;
        Rescan(quiet: true);
        _ = Task.Run(() => Converter.Clean(false)); // what a crash may have left
    }

    // ───────── navigation ─────────

    /// <summary>The Library section or the Search page (clears anything opened on top).</summary>
    void ShowRoot()
    {
        if (!_ready) return;
        EndPick(false);
        _stack.Clear();
        if (_searchTab) _stack.Add(("Search", BuildSearch));
        else _stack.Add((Sections[Math.Clamp(Settings.Section, 0, Sections.Length - 1)], BuildLibrary));
        BuildTabs();
        RebuildPage();
    }

    void Push(string title, Func<Control> build)
    {
        if (_np.IsOpen) _np.Hide();
        EndPick(false); _stack.Add((title, build));
        RebuildPage(slide: true);
    }

    void GoBack()
    {
        if (_stack.Count <= 1) return;
        EndPick(false); _stack.RemoveAt(_stack.Count - 1);
        RebuildPage();
    }

    void RebuildPage(bool slide = false)
    {
        if (_stack.Count == 0) return;
        var (title, build) = _stack[^1];
        TitleText.Text = title;
        _back.IsVisible = _stack.Count > 1;
        _liveList = null; _refreshSearch = null; _page = null;
        Control page;
        try { page = build(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Log.Error("Arctolite Music page", ex); page = Text("Something went wrong: " + ex.Message, 16, sub: true, wrap: true); }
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

    /// <summary>Rebuilds a scrolling page without jumping back to the top.</summary>
    void KeepScroll()
    {
        ScrollViewer? List() => _pageHost.Children.OfType<ScrollViewer>().FirstOrDefault() ?? _liveList; double offset = List()?.Offset.Y ?? 0;
        RebuildPage();
        if (offset > 0 && List() is { } fresh) Dispatcher.UIThread.Post(() => fresh.ScrollToVerticalOffset(offset), DispatcherPriority.Loaded);
    }

    // ───────── opening files and folders ─────────

    /// <summary>Songs opened with the app: one plays with its folder as the queue, a playlist is imported, a folder is added.</summary>
    public void OpenFilesFromFinder(IReadOnlyList<string> files)
    {
        if (Linger.Hidden) Linger.Show(); // (it played on with its window closed)
        if (!_ready) { _pending = (_pending ?? []).Concat(files).ToList(); return; }
        _ = PlayFiles(files);
    }

    int _opened;
    /// <summary>
    /// Plays dropped or opened songs. The (first) song plays at once; then its whole folder becomes the queue, in album order.
    /// Reading the folder can take long: songs in iCloud, a slow drive, macOS asking whether the app may look there.
    /// </summary>
    internal async Task PlayFiles(IReadOnlyList<string> files)
    {
        try
        {
            var folders = files.Where(Directory.Exists).ToList();
            foreach (var d in folders) AddFolderPath(d);
            if (folders.Count > 0) Rescan(quiet: false);
            foreach (var l in files.Where(f => IsList(f) && File.Exists(f))) await ImportPlaylistFile(l, play: true);
            var sheets = files.Where(f => f.EndsWith(".cue", StringComparison.OrdinalIgnoreCase)).ToList(); if (sheets.Count > 0) { var of = await Task.Run(() => sheets.SelectMany(Cue.Sounds).ToList()); if (of.Count == 0 && sheets.Count == files.Count) { Toast("The music this cue sheet is about isn't beside it."); return; } files = [.. files.Except(sheets), .. of]; }
            var songs = files.Where(f => File.Exists(f) && MusicLibrary.Extensions.Contains(Path.GetExtension(f))).ToList();
            if (songs.Count == 0)
            {
                if (folders.Count == 0 && !files.Any(IsList)) Toast(files.Count == 1 && !File.Exists(files[0]) ? "Couldn't find " + Path.GetFileName(files[0]) : files.Any(f => f.EndsWith(".m4p", StringComparison.OrdinalIgnoreCase)) ? "That song is copy-protected; only Apple's Music app can play it." : "Arctolite Music plays songs, playlists and folders of music.");
                return;
            }
            var start = songs[0]; int turn = ++_opened; bool sheet = Cue.Parts.Keys.Any(k => k.StartsWith(Words.Key(start) + "#cue", StringComparison.OrdinalIgnoreCase)) || File.Exists(Path.ChangeExtension(start, ".cue")) || File.Exists(start + ".cue"); // (an album in one file plays by its songs)
            if (!sheet) _player.PlayList([start], 0);
            if (songs.Count == 1 && Path.GetDirectoryName(start) is { } dir)
            {
                songs = await Task.Run(() => { try { return Directory.EnumerateFiles(dir).Where(f => MusicLibrary.Extensions.Contains(Path.GetExtension(f)) && !Path.GetFileName(f).StartsWith('.')).Take(500).ToList(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new List<string>(); } });
                if (!songs.Any(s => Words.Same(Words.Key(s), Words.Key(start)))) songs.Insert(0, start);
            }
            if (_closed || turn != _opened) return;
            if (!sheet && Library.Find(start) is null) { await Library.AddFilesAsync([start]); if (_closed || turn != _opened) return; if (_player.Current == start) { _miniShown = null; OnTrack(); _np.Invalidate(); } }
            var tracks = await Library.AddFilesAsync(songs);
            if (_closed || turn != _opened) return;
            if (tracks.Count == 0) { Toast("Couldn't read " + Path.GetFileName(start)); return; }
            var ordered = tracks.OrderBy(t => t.Disc).ThenBy(t => t.Number == 0 ? int.MaxValue : t.Number).ThenBy(t => Path.GetFileName(t.Path), StringComparer.CurrentCultureIgnoreCase).Select(t => t.Path).ToList();
            int at = Math.Max(0, ordered.FindIndex(p => Words.Same(Words.Key(Cue.Real(p)), Words.Key(start))));
            if (sheet || _player.Current == start && ordered[at] != start && Cue.Of(ordered[at]) is not null) _player.PlayList(ordered, at); else _player.Surround(ordered, start); // (a sheet inside the file is only known now)
            if (_stack.Count == 1 && !_searchTab) KeepScroll();
            // From somewhere else than the library's folders: it plays, and one press keeps that folder in the library.
            var name = tracks.FirstOrDefault(t => Words.Same(Words.Key(t.Path), Words.Key(start)))?.Title ?? Path.GetFileNameWithoutExtension(start); var home = Path.GetDirectoryName(start)!;
            bool mine = (Settings.IncludeMusicFolder ? Settings.Folders.Append(MusicLibrary.MusicFolder) : Settings.Folders).Any(r => (home + "/").StartsWith(r.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase));
            if (Away.Is(start)) { } /* it says that it's being fetched */ else if (mine) Toast("Playing " + name); else Toast("Playing " + name, $"Add “{Path.GetFileName(home)}” to the library", () => { AddFolderPath(home); Rescan(quiet: false); });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Opening songs: " + ex.Message); Toast("Couldn't open it: " + ex.Message); }
    }
    static bool IsList(string f) => Path.GetExtension(f).ToLowerInvariant() is ".m3u" or ".m3u8";

    async void OpenFiles() { var l = await Pick.Files(this, "Open songs", "Music and playlists", true, [.. MusicLibrary.Extensions, ".m3u8", ".m3u", ".cue"]); if (l.Count > 0) await PlayFiles(l); }
    async void AddFolder() { if (await Pick.Folder(this, "Add a folder of music") is { } f) { AddFolderPath(f); Rescan(quiet: false); } }
    void AddFolderPath(string folder) { if (!Settings.Folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) Settings.Folders.Add(folder); SaveSoon(); }

    /// <summary>Looks for new, changed and deleted songs in the background.</summary>
    internal async void Rescan(bool quiet)
    {
        _scan?.Cancel();
        var cts = _scan = new CancellationTokenSource();
        bool empty = Library.Tracks.Count == 0;
        if (empty && _stack.Count == 1 && !_searchTab) RebuildPage();
        if (!quiet || empty) SetSubtitle("Looking for music…");
        var progress = new Progress<int>(n => { if (_scan == cts) SetSubtitle($"Looking for music… {n:N0} files"); });
        try
        {
            var before = Library.Tracks; var (added, removed, changed) = await Library.ScanAsync(Settings, progress, cts.Token);
            if (_scan != cts || _closed) return;
            _scan = null;
            SetSubtitle(null);
            if (added > 0 && removed > 0) FollowMoved(before);
            if (added + removed + changed > 0 || empty) { KeepScroll(); _np.Invalidate(); _miniShown = null; OnTrack(); }
            if (!quiet) Toast(Library.Refused.Count > 0 ? "macOS didn't let Arctolite Music look into “" + Path.GetFileName(Library.Refused[0]) + "”. You can allow it in System Settings › Privacy & Security › Files and Folders."
                : $"{Library.Tracks.Count:N0} songs" + (added > 0 ? $" · {added:N0} new" : "") + (removed > 0 ? $" · {removed:N0} removed" : ""));
            Library.Watch(Settings, () => Dispatcher.UIThread.Post(() => { if (!_closed) _look.Run(() => Rescan(quiet: true)); }));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AggregateException)
        {
            if (_scan != cts || _closed) return;
            _scan = null; SetSubtitle(null); Log.Warn("Music scan: " + ex.Message); Toast("Couldn't read the library: " + ex.GetBaseException().Message);
        }
    }

    public void SaveSoon() => _save.Run(Save);

    void Save()
    {
        Settings.Volume = _player.Volume;
        Settings.Shuffle = _player.Shuffle;
        Settings.Repeat = _player.Repeat;
        if (_ready && _player.Index >= 0)
        {
            // A very long queue is saved from a little before the song playing.
            int from = _player.Queue.Count > 5000 ? Math.Clamp(_player.Index - 500, 0, _player.Queue.Count - 5000) : 0;
            Settings.Queue = _player.Queue.Skip(from).Take(5000).Select(e => e.Path).ToList();
            Settings.QueueIndex = _player.Index - from;
            Settings.Position = _player.Position.TotalSeconds;
        }
        AppHost.Save(App, Settings);
    }

    // ───────── player events ─────────

    async void OnTrack()
    {
        var path = _player.Current;
        if (path == _miniShown && path is not null) return;
        _miniShown = path;
        // Lists mark the song playing.
        _liveList?.Refresh();
        _refreshSearch?.Invoke();
        var t = path is null ? null : Library.Find(path);
        _miniTitle.Text = t?.Title ?? (path is null ? "Not Playing" : Path.GetFileNameWithoutExtension(path));
        _miniArtist.Text = t?.ShownArtist ?? "";
        _miniArtist.IsVisible = _miniArtist.Text.Length > 0;
        AutomationProperties.SetName(_mini, "Now Playing");
        AutomationProperties.SetHelpText(_mini, _miniTitle.Text + ", " + _miniArtist.Text);
        var box = Kit.ArtBox(P, 8, G.Note, 20);
        box.Width = box.Height = 42;
        _miniContent.Children.Remove(_miniArt);
        _miniArt = box;
        _miniContent.Children.Insert(0, box);
        if (path is null) { _session.Clear(); ShowSmall(); UpdateStatus(); return; }
        SaveSoon();
        byte[]? bytes = null;
        if (t?.Art is { } art) Kit.SetArt(box, art, 120);
        else if (!Away.Is(Cue.Real(path))) { bytes = await Task.Run(() => MusicLibrary.EmbeddedArt(path)); if (_miniShown != path) return; if (bytes is not null) Kit.SetArt(box, null, 120, bytes); }
        ShowSmall(); UpdateStatus();
        _session.Track(_miniTitle.Text!, t?.ShownArtist ?? "", t?.Album ?? "", t?.Art, bytes);
        TellMac();
    }

    void OnState()
    {
        bool playing = _player.IsPlaying;
        _miniPlay.GlyphText = playing ? G.Pause : G.Play;
        AutomationProperties.SetName(_miniPlay, playing ? "Pause" : "Play");
        _miniPlay.ToolTip = playing ? "Pause" : "Play";
        TellMac(); ShowSmall(); UpdateStatus();
        if (!playing) SaveSoon();
    }

    void TellMac() => _session.State(_player.IsPlaying, _player.Position, _player.Duration);

    void OnPosition()
    {
        var d = _player.Duration.TotalSeconds;
        double f = d > 0 ? Math.Clamp(_player.Position.TotalSeconds / d, 0, 1) : 0;
        _miniProgress.Width = Math.Round(Math.Max(0, (_mini.Bounds.Width - 36 - 18) * f));
    }

    // ───────── keyboard ─────────

    string _lastDone = ""; long _lastAt;
    /// <summary>Everything with a shortcut, from a key or the menu bar.</summary>
    internal void Command(string what)
    {
        if (!_ready || Sheets.IsOpen) return;
        if (what == _lastDone && Environment.TickCount64 - _lastAt < 40) return; // the menu bar and the window both saw the key
        (_lastDone, _lastAt) = (what, Environment.TickCount64); Menu.Close();
        switch (what)
        {
            case "next": _player.Next(); break;
            case "previous": _player.Previous(); break;
            case "play": _player.TogglePlay(); break;
            case "louder": case "quieter": _player.Volume += what == "louder" ? 0.05 : -0.05; _player.IsMuted = false; _np.Refresh(); SaveSoon(); break;
            case "search": if (_np.IsOpen) _np.Hide(); _searchTab = true; ShowRoot(); break;
            case "open": OpenFiles(); break;
            case "folder": AddFolder(); break;
            case "playlist": NewPlaylist(null); break;
            case "import": ImportPlaylist(); break;
            case "rescan": Rescan(quiet: false); break;
            case "shuffle": _player.Shuffle = !_player.Shuffle; _np.Refresh(); SaveSoon(); Toast(_player.Shuffle ? "Shuffle on" : "Shuffle off"); break;
            case "repeat": _player.Repeat = (RepeatMode)(((int)_player.Repeat + 1) % 3); _np.Refresh(); SaveSoon(); Toast(_player.Repeat switch { RepeatMode.All => "Repeat all", RepeatMode.One => "Repeat one", _ => "Repeat off" }); break;
            case "lyrics": if (_np.IsOpen) _np.TogglePanel(1); else _np.Show(1); break;
            case "upnext": if (_np.IsOpen) _np.TogglePanel(2); else _np.Show(2); break;
            case "nowplaying": if (_np.IsOpen) _np.Hide(); else _np.Show(); break;
            case "equalizer": ShowEqualizer(); break;
            case "sleep": ShowSleepTimer(); break;
            case "back": GoBack(); break;
            case "all": PickAll(); break;
            case "small": SetSmall(!_small.IsVisible); break;
            case "info": if (_picked.Count > 0) EditInfo(PickedPaths()); else if (_player.Current is { } np) EditInfo([np]); else Toast("Play or select a song first."); break;
            case "smart": EditSmart(null); break;
            case "duplicates": ShowDuplicates(); break;
            case "apple": ImportApple(); break;
            default: if (int.TryParse(what, out var n)) { if (_np.IsOpen) _np.Hide(); _searchTab = false; Settings.Section = n; SaveSoon(); ShowRoot(); } break;
        }
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        bool cmd = e.KeyModifiers == ModifierKeys.Meta, none = e.KeyModifiers == ModifierKeys.None, typing = FocusManager?.GetFocusedElement() is TextBox;
        string? what = null;
        if (e.Key == Key.Escape && _np.IsOpen) { _np.Hide(); e.Handled = true; return; }
        if (e.Key == Key.Escape && _picking) { EndPick(); e.Handled = true; return; }
        if (e.Key == Key.Space && none && !typing) what = "play";
        else if (e.Key == Key.Back && none && !typing && !_np.IsOpen && _stack.Count > 1) what = "back";
        else if (cmd) what = e.Key switch
        {
            Key.Right when !typing => "next", Key.Left when !typing => "previous", Key.Up when !typing => "louder", Key.Down when !typing => "quieter",
            Key.A when !typing && !_np.IsOpen => "all", Key.I => "info", Key.F => "search", Key.O => "open", Key.N => "playlist", Key.S => "shuffle", Key.R => "repeat", Key.L => "lyrics", Key.U => "upnext", Key.P => "nowplaying",
            Key.OemOpenBrackets when _stack.Count > 1 && !_np.IsOpen => "back", >= Key.D1 and <= Key.D5 => (e.Key - Key.D1).ToString(), _ => null,
        };
        else if (e.Key == Key.M && e.KeyModifiers == (ModifierKeys.Meta | ModifierKeys.Shift)) what = "small";
        if (what is null) return;
        e.Handled = true; Command(what);
    }

    /// <summary>File, Playback and View in the menu bar.</summary>
    internal void FillMenuBar(NativeMenu bar)
    {
        void Add(string title, params (string Text, string What, Key? Key)[] items)
        {
            var m = new NativeMenu();
            foreach (var (text, what, key) in items) { if (text == "-") { m.Items.Add(new NativeMenuItemSeparator()); continue; } var i = new NativeMenuItem(text); if (key is { } k) i.Gesture = new KeyGesture(k, KeyModifiers.Meta); i.Click += (_, _) => Command(what); m.Items.Add(i); }
            bar.Items.Add(new NativeMenuItem(title) { Menu = m });
        }
        Add("File", ("Open Songs…", "open", Key.O), ("Add a Folder to the Library…", "folder", null), ("Rescan the Library", "rescan", null), ("-", "", null), ("New Playlist…", "playlist", Key.N), ("New Smart Playlist…", "smart", null), ("Import a Playlist…", "import", null), ("Import from Apple Music…", "apple", null), ("-", "", null), ("Edit Info and Cover…", "info", Key.I), ("Select All Songs", "all", null), ("Find Duplicates", "duplicates", null));
        Add("Playback", ("Play or Pause", "play", null), ("Next", "next", null), ("Previous", "previous", null), ("-", "", null), ("Shuffle", "shuffle", Key.S), ("Repeat", "repeat", Key.R), ("-", "", null), ("Equalizer…", "equalizer", null), ("Sleep Timer…", "sleep", null));
        Add("View", ("Albums", "0", Key.D1), ("Artists", "1", Key.D2), ("Songs", "2", Key.D3), ("Genres", "3", Key.D4), ("Playlists", "4", Key.D5), ("Search", "search", Key.F), ("-", "", null), ("Now Playing", "nowplaying", Key.P), ("Lyrics", "lyrics", Key.L), ("Up Next", "upnext", Key.U), ("Small Window", "small", null));
    }
}
