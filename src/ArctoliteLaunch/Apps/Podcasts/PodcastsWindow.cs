using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>
/// Arctolite Podcasts, a Podbean-style podcast app: Listen Now (continue, Up Next, new episodes), Library (the shows
/// you follow, with new-episode badges), Discover (Apple's top charts and search, or a feed address) and Downloads.
/// A mini player sits at the bottom and opens Now Playing (speed, sleep timer, chapters, Up Next, show notes);
/// Windows' media keys and the lock screen work through <see cref="PodcastMediaSession"/>.
/// </summary>
public sealed partial class PodcastsWindow : AppWindow
{
    /// <summary>
    /// The shared Arctolite accent, used only for highlights (progress, badges, the selected tab's icon, the filled
    /// play button). Text uses the palette's Text / SubText so it reads on every look (it used to be a fixed purple).
    /// </summary>
    static Color Accent => Theme.Accent;
    static SolidColorBrush AccentBrush => Theme.AccentBrush;

    /// <summary>
    /// A pill button. Outlined pills have text in the palette's text colour (legible on Light, Dark and OLED black);
    /// filled ones are the accent with the text colour that reads on it.
    /// </summary>
    Border Pill(string glyph, string text, Action click, bool filled = false) =>
        Kit.Pill(P, glyph, text, filled ? Accent : P.Text.Color, click, filled, onAccent: Theme.OnAccent);
    static readonly string[] TabNames = { "Listen Now", "Library", "Discover", "Downloads" };
    const string Podcast = "", Download = "", Downloaded = "", Sleep = "", Speed = "", ChapterGlyph = "",
        Undo = "", Redo = "", Feed = "", Check = "", Trash = "", Home = "", Discover = "";

    public PodcastStore Store { get; }
    readonly PodcastPlayer _player = new();
    PodcastMediaSession? _session;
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
    // 3.18: hourly feed checks through the refresh gate (×2 on battery, ×4 on saver/metered; hidden: catch up when seen).
    RefreshGate _refreshTimer = null!;
    DateTimeOffset _lastRefresh = DateTimeOffset.MinValue;
    string? _pendingArg;
    DateTime _lastSave = DateTime.MinValue;
    int _tab;

    public PodcastsWindow(string? arg) : base(PodcastsApp.Info, AppHost.Load<PodcastSettings>(PodcastsApp.Info).Look, 1180, 820)
    {
        Store = new PodcastStore(App);
        _queue = new UpNextQueue(Store.Settings.Queue);
        AppCommands.Register(this, null, (Core.Apps.Edges.AppCommandIds.SeekForward, () => _player.SkipBy(10)), (Core.Apps.Edges.AppCommandIds.SeekBack, () => _player.SkipBy(-10)),
            (Core.Apps.Edges.AppCommandIds.TrackNext, () => _player.SkipBy(Playback.SkipForward)), (Core.Apps.Edges.AppCommandIds.TrackPrevious, () => _player.SkipBy(-Playback.SkipBack)), (Core.Apps.Edges.AppCommandIds.PlayPause, _player.Toggle)); // edge swipes
        _tab = Math.Clamp(Store.Settings.Tab, 0, TabNames.Length - 1);
        _pendingArg = arg;
        _player.Volume = Store.Settings.Volume;

        _back = IconButton(G.Back, "Back", GoBack);
        _back.Visibility = Visibility.Collapsed;
        _back.Margin = new Thickness(-10, 0, 8, 0);
        Leading.Children.Add(_back);
        AddAction(G.Refresh, "Refresh all shows (F5)", () => _ = RefreshAll(quiet: false));
        GlassButton? more = null;
        more = AddAction(G.More, "More", () => ShowMenu(new List<MenuItemSpec>
        {
            new(Feed, "Follow a Show by Address…", FollowByAddress),
            new(G.Import, "Import Subscriptions (OPML)…", ImportOpml),
            new(G.Save, "Export Subscriptions (OPML)…", ExportOpml),
            new("-", "-", null),
            new(G.Folder, "Open Downloads Folder", () => Reveal(Store.DownloadsDir)),
            new(G.Settings, "Settings", ShowSettings),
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
        _miniSkip = IconButton(Redo, "Forward 30 seconds", () => _player.SkipBy(Playback.SkipForward), 48);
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
        Point miniDown = default;
        _mini.PreviewMouseLeftButtonDown += (_, e) => miniDown = e.GetPosition(this);
        _mini.PreviewMouseMove += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed && miniDown.Y - e.GetPosition(this).Y > 40 && !NowPlayingOpen) ShowNowPlaying(); };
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
        _refreshTimer = new RefreshGate(this, Arctolite.Core.Power.RefreshKind.Normal, () => TimeSpan.FromMinutes(60), () => _lastRefresh,
            () => { if (Store.Loaded) _ = RefreshAll(quiet: true); });

        LookChanged += () => { ColorChrome(); RebuildPage(); UpdateMini(force: true); if (NowPlayingOpen) BuildNowPlaying(); };
        ColorChrome();

        SourceInitialized += (_, _) =>
        {
            _session = new PodcastMediaSession(new WindowInteropHelper(this).Handle);
            _session.PlayPressed += () => _player.Play();
            _session.PausePressed += () => _player.Pause();
            _session.StopPressed += () => _player.Pause();
            _session.NextPressed += () => _player.SkipBy(Playback.SkipForward);
            _session.PreviousPressed += () => _player.SkipBy(-Playback.SkipBack);
            _session.SeekRequested += t => _player.Seek(t);
        };
        Loaded += async (_, _) => await Start();
        Closing += (_, _) => SaveState();
        Closed += (_, _) =>
        {
            _refreshTimer.Stop();
            foreach (var job in Store.Downloads.Values.ToList()) job.Cancel.Cancel();
            _player.Dispose();
            _session?.Dispose();
        };
        PreviewKeyDown += OnKey;
        AllowDrop = true;
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.FirstOrDefault() is { } f) { e.Handled = true; OpenArg(f); }
            else if (e.Data.GetData(DataFormats.UnicodeText) is string text) { e.Handled = true; OpenArg(text.Trim()); }
        };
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
        string[] glyphs = { Home, Podcast, Discover, Download };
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

    void SelectTab(int i)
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
        // Pick up where you left off (paused).
        if (Store.Episode(Store.Settings.NowPlaying) is { } e)
        {
            _player.Speed = SpeedFor(e);
            _player.Load(e, false, Playback.ResumeAt(e.Position, e.Duration, e.Played));
            OnTrackChanged();
        }
        _queue.Prune(id => Store.Episode(id) is not null);
        ShowRoot();
        if (_pendingArg is { } arg) { _pendingArg = null; OpenArg(arg); }
        Store.EnforceLimit();
        _refreshTimer.Restart();
        await Task.Delay(1500);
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
            if (n > 0) Toast(n == 1 ? "1 new episode" : $"{n} new episodes");
            else if (!quiet) Toast("You're up to date");
        }
        catch (Exception ex) { if (!quiet) Toast("Couldn't refresh: " + ex.Message); }
    }

    /// <summary>A feed address (http, feed:, podcast:) opens the show; an .opml file is imported.</summary>
    public void OpenArg(string arg)
    {
        if (File.Exists(arg))
        {
            if (arg.EndsWith(".opml", StringComparison.OrdinalIgnoreCase) || arg.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) _ = ImportOpmlFile(arg);
            return;
        }
        if (arg.Contains('.') && PodcastOpml.NormaliseTyped(arg) is { } url) OpenFeed(url, null);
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

    DispatcherOperation? _pendingRefresh;

    void OnStoreChanged()
    {
        // Several changes in a row rebuild once; never while you're typing in a search box.
        if (_pendingRefresh is { Status: DispatcherOperationStatus.Pending }) return;
        _pendingRefresh = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (Keyboard.FocusedElement is not TextBox) RefreshPage();
            UpdateMini(force: true);
        });
    }

    void OnDownloadChanged(Episode e)
    {
        // Progress only moves the bar; queuing, starting, finishing and failing rebuild the page.
        if (Store.Downloads.TryGetValue(e.Id, out var job))
        {
            if (_downloadBars.TryGetValue(e.Id, out var bar) && bar.IsLoaded)
            {
                bar.Width = Math.Max(4, ((bar.Parent as FrameworkElement)?.ActualWidth ?? 0) * job.Fraction);
                if (_downloadLabels.TryGetValue(e.Id, out var label)) label.Text = DownloadLabel(job);
            }
            if (job.Received > 0) return;
        }
        OnStoreChanged();
    }

    // ───────── playing ─────────

    double SpeedFor(Episode e) => Store.ShowOf(e)?.Speed ?? Store.Settings.DefaultSpeed;

    /// <summary>Plays an episode from where you left off (or from <paramref name="at"/> seconds).</summary>
    public void Play(Episode e, double? at = null)
    {
        SavePosition();
        if (_player.Episode?.Id == e.Id)
        {
            if (at is { } t) _player.Seek(t);
            _player.Play();
            return;
        }
        _queue.Started(e.Id);
        double start = at ?? Playback.ResumeAt(e.Position, e.Duration, e.Played);
        if (e.Played) { e.Played = false; e.Position = 0; }
        e.IsNew = false;
        e.LastPlayed = DateTimeOffset.UtcNow;
        if (Store.ShowOf(e) is { } show) show.NewCount = Store.EpisodesOf(show.Id).Count(x => x.IsNew);
        Store.MarkDirty(e.PodcastId);
        _player.Speed = SpeedFor(e);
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
        if (e is null) { _session?.SetPlaying(null); return; }
        var show = Store.ShowOf(e);
        var art = await Store.ArtAsync(e.Image ?? show?.ArtworkUrl);
        if (_player.Episode != e) return;
        _session?.SetEpisode(e, show, art);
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
        _session?.SetPlaying(_player.Episode is null ? null : playing);
        if (!playing) SavePosition();
        UpdateNowPlayingState();
    }

    void OnPosition()
    {
        var e = _player.Episode;
        if (e is null) return;
        double pos = _player.Position, dur = _player.Duration;
        _miniProgress.Width = dur > 0 ? Math.Max(0, (_mini.ActualWidth - 36 - 17) * Math.Clamp(pos / dur, 0, 1)) : 0;
        // The engine's length is better than the feed's.
        if (dur > 0 && Math.Abs(e.Duration - dur) > 2 && !_player.IsBuffering) { e.Duration = dur; Store.MarkDirty(e.PodcastId); }
        if (_player.IsPlaying && (DateTime.UtcNow - _lastSave).TotalSeconds >= 5) SavePosition();
        var now = DateTimeOffset.Now;
        if (_sleep.IsOn)
        {
            if (_sleep.Due(now, false)) { _player.Pause(); _player.Volume = Store.Settings.Volume; Toast("Sleep timer: paused"); UpdateNowPlayingState(); }
            else _player.Volume = Store.Settings.Volume * _sleep.FadeFactor(now);
        }
        UpdateNowPlayingPosition();
        if (_player.IsPlaying) _session?.SetTimeline(pos, dur);
    }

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
        var next = stop ? null : Store.Episode(_queue.Next(id => Store.Episode(id) is not null));
        if (next is not null) Play(next);
        else
        {
            _player.Stop();
            Store.Settings.NowPlaying = null;
            OnTrackChanged();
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

    static void Reveal(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Info("Open folder: " + ex.Message); }
    }

    static void CopyText(string text)
    {
        try { Clipboard.SetText(text); } catch (Exception ex) { Log.Info("Copy: " + ex.Message); }
    }

    // ───────── keyboard ─────────

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool typing = Keyboard.FocusedElement is TextBox;
        if (key == Key.Escape && NowPlayingOpen) { HideNowPlaying(); e.Handled = true; return; }
        if (key == Key.Space && !typing) { TogglePlay(); e.Handled = true; return; }
        if (key == Key.F5) { _ = RefreshAll(quiet: false); e.Handled = true; }
        else if (ctrl && key == Key.Right) { _player.SkipBy(Playback.SkipForward); e.Handled = true; }
        else if (ctrl && key == Key.Left) { _player.SkipBy(-Playback.SkipBack); e.Handled = true; }
        else if (ctrl && key == Key.P) { if (NowPlayingOpen) HideNowPlaying(); else ShowNowPlaying(); e.Handled = true; }
        else if (ctrl && key == Key.F) { SelectTab(2); e.Handled = true; }
        else if (ctrl && key == Key.OemPeriod) { SetSpeed(Playback.NextSpeed(_player.Speed)); e.Handled = true; }
        else if (key == Key.B && !typing && Keyboard.Modifiers == ModifierKeys.None) { AddBookmark(); e.Handled = true; }
        else if (((key == Key.Back && !typing) || (key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt)) && _stack.Count > 1 && !NowPlayingOpen) { GoBack(); e.Handled = true; }
    }
}
