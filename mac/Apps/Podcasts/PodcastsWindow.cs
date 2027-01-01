using Arctolite.Core.Apps.Podcasts;
using Arctolite.Core.Power;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>
/// Arctolite Podcasts, a Podbean-style podcast app: Listen Now (continue, Up Next, new episodes), Library (the shows
/// you follow, with new-episode badges), Discover (Apple's top charts and search, or a feed address) and Downloads.
/// A mini player sits at the bottom and opens Now Playing (speed, sleep timer, chapters, Up Next, show notes);
/// the media keys, Control Center and the lock screen work through <see cref="PodcastMediaSession"/>.
/// </summary>
public sealed partial class PodcastsWindow : AppWindow
{
    /// <summary>
    /// The shared Arctolite accent, used only for highlights (progress, badges, the selected tab's icon, the filled
    /// play button). Text uses the palette's Text / SubText so it reads on every look (it used to be a fixed purple).
    /// </summary>
    static Color Accent => Skin.Accent;
    /// <summary>The accent as it reads on the page (a black accent is light on a dark look).</summary>
    SolidColorBrush AccentBrush => P.AccentInk;
    /// <summary>Text or an icon on <see cref="AccentBrush"/>.</summary>
    IBrush OnAccentBrush => Skin.Luma(P.AccentInk.Color) > 0.6 ? Brushes.Black : Brushes.White;

    /// <summary>
    /// A pill button. Outlined pills have text in the palette's text colour (legible on Light, Dark and OLED black);
    /// filled ones are the accent with the text colour that reads on it.
    /// </summary>
    GlassButton Pill(string glyph, string text, Action click, bool filled = false) =>
        Kit.Pill(P, glyph, text, filled ? Accent : P.Text.Color, click, filled, onAccent: Skin.OnAccent);
    static readonly string[] TabNames = { "Listen Now", "Library", "Discover", "Downloads" };
    const string StarGlyph = "sf:star", Starred = "sf:star.fill", ShareGlyph = "sf:square.and.arrow.up", ListGlyph = "sf:music.note.list", TalkGlyph = "sf:text.quote";
    const string Podcast = "sf:antenna.radiowaves.left.and.right", Download = "sf:arrow.down.circle", Downloaded = "sf:arrow.down.circle.fill", Sleep = "sf:moon.zzz", Speed = "sf:speedometer",
        Unplayed = "sf:arrow.uturn.backward", Feed = "sf:link", Check = "sf:checkmark", Trash = "sf:trash", Home = "sf:play.circle", Library = "sf:square.stack", Discover = "sf:magnifyingglass";

    public PodcastStore Store { get; }
    readonly PodcastPlayer _player = new();
    readonly PodcastMediaSession _session = new();
    readonly WindowSight _sight;
    internal WindowSight Sight => _sight; internal PodcastPlayer Player => _player; internal PodcastMediaSession Session => _session; internal UpNextQueue UpNext => _queue; internal SleepTimer SleepTime => _sleep;
    readonly UpNextQueue _queue;
    readonly SleepTimer _sleep = new();
    List<Chapter> _chapters = new();
    readonly Grid _pageHost = new();
    readonly Border _tabs = new() { CornerRadius = new CornerRadius(32), Height = 64, Margin = new Thickness(0, 0, 12, 0) };
    readonly Border _mini = new() { CornerRadius = new CornerRadius(32), Height = 64, Padding = new Thickness(9, 0, 8, 0) };
    readonly Grid _miniContent = new();
    Border _miniArt;
    readonly TextBlock _miniTitle, _miniShow;
    readonly GlassButton _miniPlay, _miniSkip;
    readonly GlassSlider _miniVolume;
    readonly Border _miniProgress = new() { Height = 2, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(1), Margin = new Thickness(18, 0, 18, 1), IsHitTestVisible = false };
    readonly GlassButton _back;
    readonly List<(string title, Func<FrameworkElement> build)> _stack = new();
    readonly DispatcherTimer _due = new(); // one shot: the next hourly look for new episodes
    DateTimeOffset _lastRefresh = DateTimeOffset.MinValue;
    string? _pendingArg;
    DateTime _lastSave = DateTime.MinValue;
    int _tab;

    public PodcastsWindow(string? arg) : base(PodcastsApp.Info, AppHost.Load<PodcastSettings>(PodcastsApp.Info).Look, 1180, 820)
    {
        Store = new PodcastStore(App);
        _queue = new UpNextQueue(Store.Settings.Queue);
        _tab = Math.Clamp(Store.Settings.Tab, 0, TabNames.Length - 1);
        _pendingArg = arg;
        _player.Volume = Store.Settings.Volume;

        Toasts.Margin = new Thickness(0, 0, 0, 84);
        _back = IconButton(G.Back, "Back", GoBack);
        _back.Visibility = Visibility.Collapsed;
        _back.Margin = new Thickness(-10, 0, 8, 0);
        Leading.Children.Add(_back);
        AddAction(G.Refresh, "Refresh all shows (⌘R)", () => _ = RefreshAll(quiet: false));
        GlassButton? more = null;
        more = AddAction(G.More, "More", () => ShowMenu(new List<MenuItemSpec>
        {
            new(Feed, "Follow a Show by Address…", FollowByAddress),
            new(G.Import, "Import Subscriptions (OPML)…", ImportOpml),
            new("sf:square.and.arrow.up", "Export Subscriptions (OPML)…", ExportOpml),
            new("-", "-", null),
            new(G.Folder, "Show Downloads in Finder", () => Mac.OpenFile(Store.DownloadsDir)),
            new(G.Settings, "Settings…", ShowSettings),
        }, more));

        Body.Children.Add(_pageHost);

        var bottom = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 16, 16) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        bottom.Children.Add(_tabs);
        _miniArt = Kit.ArtBox(P, 8, Podcast, 20);
        _miniArt.Width = _miniArt.Height = 46;
        _miniTitle = Ui.Text("Not Playing", 15, P.Text, FontWeights.SemiBold);
        _miniTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        _miniShow = Ui.Text("", 13, P.SubText);
        _miniShow.TextTrimming = TextTrimming.CharacterEllipsis;
        _miniPlay = IconButton(G.Play, "Play", TogglePlay, 48);
        _miniSkip = IconButton(SkipGlyph(false), SkipName(false), () => Skip(false), 48);
        _miniContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _miniContent.ColumnDefinitions.Add(new ColumnDefinition());
        _miniContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _miniContent.Children.Add(_miniArt);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
        names.Children.Add(_miniTitle);
        names.Children.Add(_miniShow);
        Grid.SetColumn(names, 1);
        _miniContent.Children.Add(names);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        // A compact volume slider (hidden when the bar is narrow); it stays in step with Now Playing's.
        _miniVolume = VolumeSlider();
        _miniVolume.MinWidth = 0;
        _miniVolume.Width = 132;
        _miniVolume.VerticalAlignment = VerticalAlignment.Center;
        _miniVolume.Margin = new Thickness(0, 0, 4, 0);
        buttons.Children.Add(_miniVolume);
        _mini.SizeChanged += (_, _) => _miniVolume.Visibility = _mini.ActualWidth >= 560 ? Visibility.Visible : Visibility.Collapsed;
        buttons.Children.Add(_miniPlay);
        buttons.Children.Add(_miniSkip);
        Grid.SetColumn(buttons, 2);
        _miniContent.Children.Add(buttons);
        var miniGrid = new Grid();
        miniGrid.Children.Add(_miniContent);
        miniGrid.Children.Add(_miniProgress);
        _mini.Child = miniGrid;
        AutomationProperties.SetName(_mini, "Now Playing");
        Kit.Pressable(_mini, ShowNowPlaying);
        Grid.SetColumn(_mini, 1);
        bottom.Children.Add(_mini);
        Body.Children.Add(bottom);

        BuildNowPlayingLayer();

        _player.StateChanged += OnPlayerState;
        _player.PositionChanged += OnPosition;
        _player.Ended += OnEnded;
        _player.Error += msg => Toast(msg);
        Store.Changed += OnStoreChanged;
        Store.DownloadChanged += OnDownloadChanged;
        Store.Message += msg => Toast(msg);
        Store.Protected = () =>
        {
            var set = new HashSet<string>(_queue.Items);
            if (_player.Episode is { } cur) set.Add(cur.Id);
            return set;
        };
        _due.Tick += async (_, _) => { _due.Stop(); if (RefreshPolicy.TimerMayFetch(RefreshKind.Normal, await MacPower.Facts(), _sight.Seen || Lingering)) await RefreshAll(quiet: true); };
        _sight = new WindowSight(this);
        _sight.Changed += () => { _player.Seen = _sight.Seen; PictureClock(); UpdateStatus(); if (_sight.Seen) _ = PlanRefresh(looking: true); };

        LookChanged += () => { ColorChrome(); RebuildPage(); UpdateMini(force: true); if (NowPlayingOpen) BuildNowPlaying(); };
        ColorChrome();

        _session.PlayPressed += () => { if (_player.Episode is null) TogglePlay(); else _player.Play(); };
        _session.PausePressed += () => _player.Pause();
        _session.TogglePressed += TogglePlay;
        _session.NextPressed += () => Skip(false);
        _session.PreviousPressed += () => Skip(true);
        _session.Skips(Store.Settings.SkipBack, Store.Settings.SkipForward);
        _player.PictureChanged += OnPicture;
        StayOn();
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && IsVisible) UpdateStatus(); };
        _session.SeekRequested += t => _player.Seek(t);
        bool begun = false; Opened += async (_, _) => { if (begun) return; begun = true; await Start(); }; // (opened again when it comes back from the menu bar)
        Closing += (_, _) => SaveState();
        Closed += (_, _) =>
        {
            Mac.StayUp(Mac.Stay.Nothing, "");
            _due.Stop();
            Store.Closed = true;
            foreach (var job in Store.Downloads.Values.ToList()) job.Cancel.Cancel();
            _pauseStop?.Cancel();
            _frames.Stop();
            _player.Dispose();
            _session.Clear();
        };
        this.OnPreviewKeyDown(OnKey);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = DragDropEffects.Copy);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetFiles()?.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().FirstOrDefault() is { } f) { e.Handled = true; OpenArg(f); }
            else if (e.DataTransfer.TryGetText() is { } text) { e.Handled = true; OpenArg(text.Trim()); }
        });
    }

    /// <summary>
    /// When to look for new episodes next: an hour after the last time (longer on battery, in Low Power Mode or on a costly
    /// network). One timer that goes off once; a window nobody can see catches up when it's seen again.
    /// </summary>
    async Task PlanRefresh(bool looking = false)
    {
        var f = await MacPower.Facts();
        if (Store.Closed || !Store.Loaded || Store.Shows.Count == 0 || Store.Refreshing) return;
        var hour = TimeSpan.FromMinutes(60);
        if (looking && RefreshPolicy.StaleOnOpen(_lastRefresh, hour, f, DateTimeOffset.UtcNow)) { await RefreshAll(quiet: true); return; }
        var wait = _lastRefresh + RefreshPolicy.Interval(RefreshKind.Normal, hour, f) - DateTimeOffset.UtcNow;
        _due.Stop(); _due.Interval = wait > TimeSpan.FromMinutes(1) ? wait : TimeSpan.FromMinutes(1);
        if (_sight.Seen || f.Unconstrained || Lingering) _due.Start();
    }

    void ColorChrome()
    {
        _mini.Background = P.Bar;
        _tabs.Background = P.Bar;
        _miniTitle.Foreground = P.Text;
        _miniShow.Foreground = P.SubText;
        _miniPlay.SetForeground(P.Text);
        _miniSkip.SetForeground(P.Text);
        _back.SetForeground(P.Text);
        foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
        _miniProgress.Background = AccentBrush;
        BuildTabs();
    }

    void BuildTabs()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 4, 0) };
        string[] glyphs = { Home, Library, Discover, Download };
        for (int i = 0; i < TabNames.Length; i++)
        {
            int idx = i;
            bool on = i == _tab;
            // The selected tab: accent icon, label in the text colour (accent text is hard to read on the glass).
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            s.Children.Add(Ui.Icon(glyphs[i], 20, on ? AccentBrush : P.SubText));
            var t = Ui.Text(TabNames[i], 11, on ? P.Text : P.SubText, on ? FontWeights.Bold : FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            s.Children.Add(t);
            var b = new Border { Child = s, Width = 84, Height = 56, CornerRadius = new CornerRadius(28), Background = on ? new SolidColorBrush(Color.FromArgb(P.IsLight ? (byte)0x14 : (byte)0x26, 0x80, 0x80, 0x80)) : Brushes.Transparent };
            AutomationProperties.SetName(b, TabNames[i]);
            AutomationProperties.SetItemStatus(b, on ? "Selected" : "");
            Kit.Pressable(b, () => SelectTab(idx));
            row.Children.Add(b);
        }
        _tabs.Child = row;
    }

    internal void SelectTab(int i)
    {
        if (NowPlayingOpen) HideNowPlaying();
        _tab = i;
        Store.Settings.Tab = i;
        Store.SaveSettingsSoon();
        ShowRoot();
    }

    async Task Start()
    {
        ShowRoot();
        await Store.LoadAsync();
        _miniVolume.Value = Store.Settings.Volume;
        // Pick up where you left off (paused).
        if (Store.Episode(Store.Settings.NowPlaying) is { } e)
        {
            _player.Speed = SpeedFor(e);
            _player.Boost = BoostOn(e);
            _player.Load(e, false, Playback.ResumeAt(e.Position, e.Duration, e.Played));
            OnTrackChanged();
        }
        _queue.Prune(id => Store.Episode(id) is not null);
        ShowRoot();
        if (_pendingArg is { } arg) { _pendingArg = null; OpenArg(arg); }
        Store.EnforceLimit();
        await Task.Delay(MacApp.Headless ? 50 : 1500);
        if (Store.Closed) return;
        await RefreshAll(quiet: true);
    }

    async Task RefreshAll(bool quiet)
    {
        if (Store.Shows.Count == 0 || Store.Refreshing) { if (!quiet && Store.Shows.Count == 0) Toast("Follow a show first (Discover)."); return; }
        if (!quiet) Toast("Checking for new episodes…");
        _lastRefresh = DateTimeOffset.UtcNow;
        try
        {
            int n = await Store.RefreshAllAsync();
            Arrivals();
            if (n > 0) Toast(n == 1 ? "1 new episode" : $"{n} new episodes");
            else if (!quiet) Toast("You're up to date");
        }
        catch (Exception ex) { if (!quiet) Toast("Couldn't refresh: " + ex.Message); }
        await PlanRefresh();
    }

    /// <summary>A feed address (http, feed:, podcast:) opens the show; an .opml file is imported.</summary>
    public void OpenArg(string arg)
    {
        if (File.Exists(arg))
        {
            if (arg.EndsWith(".opml", StringComparison.OrdinalIgnoreCase) || arg.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) _ = ImportOpmlFile(arg);
            return;
        }
        if (arg.Contains('.') && PodcastOpml.NormaliseTyped(arg) is { } url) OpenTyped(url);
    }

    // ───────── navigation ─────────

    void ShowRoot()
    {
        _stack.Clear();
        _stack.Add((TabNames[_tab], _tab switch { 1 => BuildLibrary, 2 => BuildDiscover, 3 => BuildDownloads, _ => BuildListenNow }));
        BuildTabs();
        RebuildPage();
    }

    void Push(string title, Func<FrameworkElement> build)
    {
        if (NowPlayingOpen) HideNowPlaying();
        _stack.Add((title, build));
        RebuildPage(slide: true);
    }

    void GoBack()
    {
        if (_stack.Count <= 1) return;
        _stack.RemoveAt(_stack.Count - 1);
        RebuildPage();
    }

    double _keepScroll = -1;

    void RebuildPage(bool slide = false)
    {
        if (_stack.Count == 0) return;
        var (title, build) = _stack[^1];
        TitleText.Text = title;
        _back.Visibility = _stack.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        double offset = _keepScroll;
        _keepScroll = -1;
        _downloadBars.Clear();
        _downloadLabels.Clear();
        FrameworkElement page;
        try { page = build(); }
        catch (Exception ex) { Log.Error("Arctolite Podcasts page", ex); page = Text("Something went wrong: " + ex.Message, 16, sub: true, wrap: true); }
        _pageHost.Children.Clear();
        _pageHost.Children.Add(page);
        if (offset >= 0 && page is ScrollViewer sv) sv.Loaded += (_, _) => sv.ScrollToVerticalOffset(offset);
        if (slide)
        {
            var tr = new TranslateTransform(40, 0);
            page.RenderTransform = tr;
            page.Opacity = 0;
            Anim.Fade(page, 1, 180);
            Anim.To(tr, TranslateTransform.XProperty, 0, 320, Anim.Decelerate);
        }
    }

    /// <summary>Rebuilds the page on top, keeping where it was scrolled to.</summary>
    void RefreshPage()
    {
        if (_pageHost.Children.Count > 0 && _pageHost.Children[0] is ScrollViewer sv) _keepScroll = sv.VerticalOffset;
        RebuildPage();
    }

    bool _refreshWaits;

    void OnStoreChanged()
    {
        // Several changes in a row rebuild once; never while you're typing in a search box.
        if (_refreshWaits) return;
        _refreshWaits = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshWaits = false;
            if (Store.Closed) return;
            if (!Typing) RefreshPage();
            UpdateMini(force: true);
        }, DispatcherPriority.Background);
    }

    bool Typing => FocusManager?.GetFocusedElement() is TextBox;

    void OnDownloadChanged(Episode e)
    {
        // Progress only moves the bar; queuing, starting, finishing and failing rebuild the page.
        if (Store.Downloads.TryGetValue(e.Id, out var job))
        {
            if (_downloadBars.TryGetValue(e.Id, out var bar) && bar.IsEffectivelyVisible)
            {
                bar.Width = Math.Max(4, ((bar.Parent as FrameworkElement)?.ActualWidth ?? 0) * job.Fraction);
                if (_downloadLabels.TryGetValue(e.Id, out var label)) label.Text = DownloadLabel(job);
            }
            if (job.Received > 0) return;
        }
        if (_player.Episode?.Id == e.Id && e.File is not null) _ = FindPauses();
        if (NowPlayingOpen) BuildNowPlaying();
        OnStoreChanged();
    }

    // ───────── playing ─────────

    double SpeedFor(Episode e) => Store.ShowOf(e)?.Speed ?? Store.Settings.DefaultSpeed;

    /// <summary>Plays an episode from where you left off (or from <paramref name="at"/> seconds).</summary>
    public void Play(Episode e, double? at = null)
    {
        SavePosition();
        Store.Keep(e);
        if (_player.Episode?.Id == e.Id)
        {
            if (at is { } t) _player.Seek(t);
            _player.Play();
            return;
        }
        _queue.Started(e.Id);
        double start = at ?? Playback.ResumeAt(e.Position, e.Duration, e.Played);
        if (at is null && start < 1) start = Store.Extra(e.PodcastId).SkipStart; // the show's intro, if you leave it out
        if (e.Played) { e.Played = false; e.Position = 0; }
        e.IsNew = false;
        e.LastPlayed = DateTimeOffset.UtcNow;
        if (Store.ShowOf(e) is { } show) show.NewCount = Store.EpisodesOf(show.Id).Count(x => x.IsNew);
        Store.MarkDirty(e.PodcastId);
        _player.Speed = SpeedFor(e);
        _player.Boost = BoostOn(e);
        _player.Load(e, true, start);
        Store.Settings.NowPlaying = e.Id;
        SaveState();
        OnTrackChanged();
    }

    void TogglePlay()
    {
        if (_player.Episode is null)
        {
            if (Store.Episode(_queue.Next(id => Store.Episode(id) is not null)) is { } next) Play(next);
            return;
        }
        _player.Toggle();
    }

    async void OnTrackChanged()
    {
        UpdateMini(force: true);
        var e = _player.Episode;
        _chapters = new();
        if (NowPlayingOpen) BuildNowPlaying();
        if (e is null) { _session.Clear(); return; }
        var show = Store.ShowOf(e);
        var art = await Store.ArtAsync(e.Image ?? show?.ArtworkUrl);
        if (_player.Episode != e) return;
        await _session.SetEpisode(e, show, art);
        TellMac();
        _ = FindPauses();
        if (e.TranscriptUrl is not null || Store.HasMade(e)) _ = LoadTranscript(e);
        var chapters = await Store.ChaptersAsync(e);
        if (_player.Episode != e) return;
        _chapters = chapters;
        if (NowPlayingOpen) BuildNowPlaying();
    }

    void UpdateMini(bool force = false)
    {
        var e = _player.Episode;
        var show = e is null ? null : Store.ShowOf(e);
        _miniTitle.Text = e?.Title ?? "Not Playing";
        _miniShow.Text = show?.Title ?? (e is null && _queue.Count > 0 ? $"{_queue.Count} in Up Next" : "");
        _miniShow.Visibility = _miniShow.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (force || !Equals(_miniArt.Tag, e?.Id))
        {
            var box = Kit.ArtBox(P, 8, Podcast, 20);
            box.Width = box.Height = 46;
            box.Tag = e?.Id;
            _miniContent.Children.Remove(_miniArt);
            _miniArt = box;
            _miniContent.Children.Insert(0, box);
            if (e is not null) SetArt(box, e.Image ?? show?.ArtworkUrl, 120);
        }
        OnPlayerState();
    }

    void OnPlayerState()
    {
        bool playing = _player.IsPlaying;
        _miniPlay.GlyphText = playing ? G.Pause : G.Play;
        AutomationProperties.SetName(_miniPlay, playing ? "Pause" : "Play");
        TellMac();
        if (!playing) SavePosition();
        _heard = DateTime.UtcNow;
        UpdateStatus();
        PictureClock();
        UpdateNowPlayingState();
    }

    void OnPosition()
    {
        var e = _player.Episode;
        if (e is null) return;
        double pos = _player.Position, dur = _player.Duration;
        _miniProgress.Width = dur > 0 ? Math.Max(0, (_mini.ActualWidth - 36 - 17) * Math.Clamp(pos / dur, 0, 1)) : 0;
        // The engine's length is better than the feed's.
        if (dur > 0 && Math.Abs(e.Duration - dur) > 2 && _player.LengthKnown) { e.Duration = dur; Store.MarkDirty(e.PodcastId); }
        Count();
        FollowTalk(pos);
        if (_player.IsPlaying && !_player.IsBuffering && _player.LengthKnown && Store.Extra(e.PodcastId).SkipEnd is > 0 and var end && dur > end * 2 && pos >= dur - end && !_sleep.EndOfEpisode) { OnEnded(); return; }
        if (_player.IsPlaying && (DateTime.UtcNow - _lastSave).TotalSeconds >= 5) SavePosition();
        var now = DateTimeOffset.Now;
        if (_sleep.IsOn)
        {
            if (_sleep.Due(now, false)) { _player.Pause(); _player.Volume = Store.Settings.Volume; Toast("Sleep timer: paused"); UpdateNowPlayingState(); }
            else _player.Volume = Store.Settings.Volume * _sleep.FadeFactor(now);
        }
        _player.Soon = _sleep.Left(now) is { TotalSeconds: < 16 };
        UpdateNowPlayingPosition();
    }

    /// <summary>macOS counts on by itself: it only has to know when something changes.</summary>
    void TellMac() { if (_player.Episode is not null) _session.State(_player.IsPlaying && !_player.IsBuffering, _player.Position, _player.Duration, _player.Speed); }

    void SavePosition()
    {
        var e = _player.Episode;
        if (e is null) return;
        _lastSave = DateTime.UtcNow;
        double pos = _player.Position;
        if (pos > 0 && Math.Abs(pos - e.Position) > 0.5)
        {
            e.Position = pos;
            e.LastPlayed = DateTimeOffset.UtcNow;
            Store.MarkDirty(e.PodcastId);
        }
    }

    void SaveState()
    {
        SavePosition();
        Store.Settings.Queue = _queue.Items.ToList();
        Store.Settings.NowPlaying = _player.Episode?.Id;
        Store.Settings.Volume = Math.Clamp(Store.Settings.Volume, 0, 1);
        Store.SaveNow();
    }

    void OnEnded()
    {
        var e = _player.Episode;
        if (e is not null) Store.SetPlayed(e, true);
        bool stop = _sleep.Due(DateTimeOffset.Now, episodeEnded: true);
        _player.Volume = Store.Settings.Volume;
        var next = stop ? null : Store.Episode(_queue.Next(id => Store.Episode(id) is not null)) ?? (e is not null && Store.Settings.ContinueShow ? NextInShow(e) : null);
        if (next is not null) Play(next);
        else
        {
            _player.Stop();
            Store.Settings.NowPlaying = null;
            OnTrackChanged();
            if (Lingering && !Store.Settings.Background && !Maker.Busy) Linger.Done(); // it only stayed for the sound
            if (stop) Toast("Sleep timer: stopped at the end of the episode");
        }
        Store.EnforceLimit();
        SaveState();
    }

    // ───────── shared pieces ─────────

    async void SetArt(Border box, string? url, int px)
    {
        var path = await Store.ArtAsync(url);
        if (path is not null) Kit.SetArt(box, path, px);
    }

    Border ArtTile(string? url, double size, double radius = 10)
    {
        var box = Kit.ArtBox(P, radius, Podcast, size * 0.35);
        box.Width = box.Height = size;
        SetArt(box, url, (int)Math.Min(600, size * 2));
        return box;
    }

    Border Separator(double left = 0) => new() { Height = 1, Background = P.Line, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(left, 0, 0, 0), IsHitTestVisible = false };

    TextBlock Section(string title)
    {
        var t = Text(title, 22, weight: FontWeights.Bold);
        t.Margin = new Thickness(0, 22, 0, 10);
        return t;
    }

    // ───────── keyboard ─────────

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        var key = e.Key; bool cmd = e.KeyModifiers == KeyModifiers.Meta, none = e.KeyModifiers == KeyModifiers.None, typing = Typing;
        if (key == Key.Escape && NowPlayingOpen) { HideNowPlaying(); e.Handled = true; }
        else if (key == Key.Space && none && !typing) { TogglePlay(); e.Handled = true; }
        else if (key == Key.F5 || cmd && key == Key.R) { _ = RefreshAll(quiet: false); e.Handled = true; }
        else if (cmd && key == Key.Right && !typing) { Skip(false); e.Handled = true; }
        else if (cmd && key == Key.Left && !typing) { Skip(true); e.Handled = true; }
        else if (cmd && key == Key.P) { if (NowPlayingOpen) HideNowPlaying(); else ShowNowPlaying(); e.Handled = true; }
        else if (cmd && key == Key.F) { Search(); e.Handled = true; }
        else if (cmd && key is >= Key.D1 and <= Key.D4) { SelectTab(key - Key.D1); e.Handled = true; }
        else if (cmd && key == Key.L) { SelectTab(1); OpenPlaylists(); e.Handled = true; }
        else if (cmd && key == Key.Y) { SelectTab(1); OpenHistory(); e.Handled = true; }
        else if (cmd && key == Key.OemPeriod) { SetSpeed(Playback.NextSpeed(_player.Speed)); e.Handled = true; }
        else if (key == Key.B && !typing && none) { AddBookmark(); e.Handled = true; }
        else if ((key == Key.Back && !typing || cmd && key == Key.OemOpenBrackets) && _stack.Count > 1 && !NowPlayingOpen) { GoBack(); e.Handled = true; }
    }

    /// <summary>Discover, ready to type.</summary>
    void Search() { SelectTab(2); Dispatcher.UIThread.Post(() => _searchBox?.Box.Focus(), DispatcherPriority.Background); }

    /// <summary>The app's own menus in the menu bar.</summary>
    internal void FillMenuBar(NativeMenu bar)
    {
        void Add(string title, params (string Text, Action? Do, Key? Key)[] items)
        {
            var m = new NativeMenu();
            foreach (var (text, act, key) in items) { if (act is null) { m.Items.Add(new NativeMenuItemSeparator()); continue; } var i = new NativeMenuItem(text); if (key is { } k) i.Gesture = new KeyGesture(k, KeyModifiers.Meta); i.Click += (_, _) => { if (!Sheets.IsOpen) act(); }; m.Items.Add(i); }
            bar.Items.Add(new NativeMenuItem(title) { Menu = m });
        }
        Add("File", ("Follow a Show by Address…", FollowByAddress, Key.N), ("-", null, null), ("Import Subscriptions (OPML)…", ImportOpml, Key.O), ("Export Subscriptions (OPML)…", ExportOpml, null), ("-", null, null), ("Show Downloads in Finder", () => Mac.OpenFile(Store.DownloadsDir), null));
        Add("Playback", ("Play or Pause", TogglePlay, null), ("Skip Forward", () => Skip(false), null), ("Skip Back", () => Skip(true), null), ("-", null, null), ("Next Chapter", () => JumpChapter(1), null), ("Previous Chapter", () => JumpChapter(-1), null), ("-", null, null), ("Faster", () => SetSpeed(Playback.NextSpeed(_player.Speed)), null), ("Bookmark This Moment", AddBookmark, null), ("-", null, null), ("Trim Silence On or Off", () => SetTrim(!TrimOn(_player.Episode)), null), ("Voice Boost On or Off", () => SetBoost(!BoostOn(_player.Episode)), null));
        Add("View", ("Listen Now", () => SelectTab(0), Key.D1), ("Library", () => SelectTab(1), Key.D2), ("Discover", () => SelectTab(2), Key.D3), ("Downloads", () => SelectTab(3), Key.D4), ("-", null, null), ("Playlists", () => { SelectTab(1); OpenPlaylists(); }, Key.L), ("History", () => { SelectTab(1); OpenHistory(); }, Key.Y), ("-", null, null), ("Now Playing", () => { if (NowPlayingOpen) HideNowPlaying(); else ShowNowPlaying(); }, Key.P), ("Search", Search, Key.F), ("Refresh All Shows", () => _ = RefreshAll(quiet: false), Key.R));
    }
}
