using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>
/// The full-window Now Playing page (like Apple Music's): huge artwork over a blurred wash of its colours, the
/// scrubber, transport and volume, and, beside the artwork on a wide window, instead of it on a narrow one, synced
/// lyrics or the Up Next queue. The chevron or Esc closes it.
/// </summary>
public sealed class NowPlayingView : Grid
{
    static readonly IBrush White = Brushes.White;
    static readonly IBrush Soft = new SolidColorBrush(Color.FromArgb(0xB4, 0xFF, 0xFF, 0xFF));
    static readonly IBrush Faint = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
    static readonly IBrush Lit = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));

    readonly MusicWindow _w;
    readonly MusicPlayer _player;
    readonly TranslateTransform _slide = new();
    readonly GradientStop _from = new(Color.FromRgb(0x3A, 0x30, 0x40), 0), _to = new(Color.FromRgb(0x10, 0x0C, 0x14), 1);
    readonly Image _blur = new() { Stretch = Stretch.Fill, Opacity = 0.6 };
    readonly Border _art;
    readonly ScaleTransform _artScale = new(1, 1);
    readonly TextBlock _title, _artist, _elapsed, _remaining;
    readonly GlassSlider _scrub, _volume;
    readonly GlassButton _heart, _play, _shuffle, _repeat, _lyricsBtn, _queueBtn, _quiet;
    readonly Grid _main = new();
    readonly StackPanel _controls = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly LayoutTransformControl _controlsHost;
    readonly Border _side = new();
    readonly StackPanel _lyricsPanel = new() { Margin = new Thickness(0, 40, 0, 240) };
    readonly ScrollViewer _lyricsScroll;
    readonly VirtualGrid _queueList = new() { Pad = new Thickness(4, 0, 12, 24) };
    readonly TextBlock _queueEmpty;
    readonly Grid _queueView = new();
    readonly DispatcherTimer _lineTimer = new();
    List<LrcLine>? _synced;
    int _lyricLine = -2;
    DateTime _userScrolled = DateTime.MinValue;
    string? _shownPath;
    /// <summary>What shows beside (or instead of) the artwork: nothing, lyrics or the queue.</summary>
    int _panel;
    int _lyricsVersion;

    public bool IsOpen { get; private set; }
    internal int LyricLine => _lyricLine;

    public NowPlayingView(MusicWindow w, MusicPlayer player)
    {
        _w = w;
        _player = player;
        IsVisible = false;
        ClipToBounds = true;
        RenderTransform = _slide;
        Background = Brushes.Black;

        // Background: the artwork's colour as a gradient, the artwork itself heavily blurred on top, then a shade.
        Children.Add(new Border { Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0.3, 1, RelativeUnit.Relative), GradientStops = { _from, _to } } });
        RenderOptions2.HighQuality(_blur);
        Children.Add(_blur);
        Children.Add(new Border { Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.FromArgb(0x38, 0, 0, 0), 0), new GradientStop(Color.FromArgb(0x90, 0, 0, 0), 1) } } });

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        Children.Add(layout);

        // Top: the close chevron beside the Mac's window buttons, the more menu at the right. Dragging it moves the window.
        var top = new Grid { Margin = new Thickness(AppWindow.WindowControlsInset, 6, 14, 0), Height = 42, Background = Brushes.Transparent };
        w.EnableDrag(top);
        var close = Button(G.Down, "Close Now Playing", Hide, 36, 16);
        close.HorizontalAlignment = HorizontalAlignment.Left;
        top.Children.Add(close);
        GlassButton? more = null;
        more = Button(G.More, "Song menu", () => { if (_player.Current is { } p) _w.SongMenu(p, more, nowPlaying: true); }, 36, 16);
        more.HorizontalAlignment = HorizontalAlignment.Right;
        top.Children.Add(more);
        layout.Children.Add(top);

        _main.ColumnDefinitions.Add(new ColumnDefinition());
        _main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        Grid.SetRow(_main, 1);
        layout.Children.Add(_main);

        // Artwork.
        _art = new Border { CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center, RenderTransformOrigin = RelativePoint.Center, RenderTransform = _artScale, BoxShadow = Ui.Shadow(50, 18, 0x80) };
        _art.Child = Ui.Icon(G.Note, 80, Faint);
        _controls.Children.Add(_art);

        // Title, artist.
        var names = new StackPanel { Margin = new Thickness(0, 24, 0, 6) };
        _title = Ui.Text("Not Playing", 21, White, FontWeights.Bold);
        _artist = Ui.Text("", 16, Soft);
        _artist.HorizontalAlignment = HorizontalAlignment.Left;
        _artist.Cursor = Cursors.Hand;
        _artist.OnClick(() => { if (_player.Current is { } p && _w.Library.Find(p) is { } t) _w.ShowArtist(t.ShownArtist); });
        names.Children.Add(_title);
        names.Children.Add(_artist);
        _heart = Button("sf:heart", "Favourite", () => { if (_player.Current is { } p) _w.SetFavourite([p], !_w.Notes.Of(p).Favourite); }, 42, 17); _heart.VerticalAlignment = VerticalAlignment.Bottom; _heart.HorizontalAlignment = HorizontalAlignment.Right; _heart.Margin = new Thickness(0, 0, -10, 8); names.Margin = new Thickness(0, 24, 44, 6); var titles = new Grid(); titles.Children.Add(names); titles.Children.Add(_heart);
        _controls.Children.Add(titles);

        // Scrubber and times.
        var track = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        // The shared accent brush itself (not a copy): it is recoloured in place, so a changed accent shows here too.
        _scrub = new GlassSlider(0, 1, 0, 0) { Margin = new Thickness(-10, 4, -10, 0), GlowWithCustomFill = true };
        _scrub.SetFill(Skin.AccentInkOnDark); _scrub.SetTrack(track);
        AutomationProperties.SetName(_scrub, "Position");
        _scrub.ValueChanged += v => ShowTimes(v * _player.Duration, _player.Duration);
        _scrub.Committed += v => _player.Seek(v * _player.Duration);
        _controls.Children.Add(_scrub);
        var times = new Grid { Margin = new Thickness(0, -4, 0, 0) };
        _elapsed = Ui.Text("0:00", 12, Soft, FontWeights.SemiBold);
        _remaining = Ui.Text("-0:00", 12, Soft, FontWeights.SemiBold);
        _elapsed.HorizontalAlignment = HorizontalAlignment.Left;
        _remaining.HorizontalAlignment = HorizontalAlignment.Right;
        times.Children.Add(_elapsed);
        times.Children.Add(_remaining);
        _controls.Children.Add(times);

        // Transport.
        _controls.Children.Add(Even(new Thickness(0, 10, 0, 10),
            Button(G.Prev, "Previous", _player.Previous, 60, 26),
            _play = Button(G.Play, "Play", _player.TogglePlay, 76, 38),
            Button(G.Next, "Next", _player.Next, 60, 26)));

        // Volume.
        var vol = new Grid();
        vol.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        vol.ColumnDefinitions.Add(new ColumnDefinition());
        vol.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _quiet = Button(G.VolumeLow, "Mute", () => { _player.IsMuted = !_player.IsMuted; UpdateVolumeIcon(); }, 36, 14);
        vol.Children.Add(_quiet);
        _volume = new GlassSlider(0, 1, player.Volume, 0) { GlowWithCustomFill = true };
        _volume.SetFill(Skin.AccentInkOnDark); _volume.SetTrack(track);
        AutomationProperties.SetName(_volume, "Volume");
        _volume.ValueChanged += v => { _player.Volume = v; _player.IsMuted = false; UpdateVolumeIcon(); };
        _volume.Committed += _ => _w.SaveSoon();
        Grid.SetColumn(_volume, 1);
        vol.Children.Add(_volume);
        var loud = Button(G.Volume, "Louder", () => { _player.Volume += 0.1; _player.IsMuted = false; Refresh(); _w.SaveSoon(); }, 36, 14);
        Grid.SetColumn(loud, 2);
        vol.Children.Add(loud);
        _controls.Children.Add(vol);

        // Bottom row: lyrics, shuffle, repeat, up next.
        _controls.Children.Add(Even(new Thickness(0, 10, 0, 0),
            _lyricsBtn = Button(G.Lyrics, "Lyrics", () => TogglePanel(1), 42, 17),
            _shuffle = Button(G.Shuffle, "Shuffle", () => { _player.Shuffle = !_player.Shuffle; _w.SaveSoon(); UpdateModes(); }, 42, 17),
            _repeat = Button(G.Repeat, "Repeat", () => { _player.Repeat = (RepeatMode)(((int)_player.Repeat + 1) % 3); _w.SaveSoon(); UpdateModes(); }, 42, 17),
            _queueBtn = Button(G.List, "Up Next", () => TogglePanel(2), 42, 17)));

        // Lyrics.
        _lyricsScroll = Kit.Scroller(_lyricsPanel);
        _lyricsScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        _lyricsScroll.AddHandler(PointerWheelChangedEvent, (_, _) => _userScrolled = DateTime.Now, RoutingStrategies.Tunnel);
        _lyricsScroll.OpacityMask = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new(Colors.Transparent, 0), new(Colors.Black, 0.12), new(Colors.Black, 0.82), new(Colors.Transparent, 1) } };
        _lineTimer.Tick += (_, _) => { _lineTimer.Stop(); if (_panel == 1 && IsOpen) HighlightLyric(_player.Position); };

        // Up Next.
        _queueView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _queueView.RowDefinitions.Add(new RowDefinition());
        var qHead = new DockPanel { Margin = new Thickness(4, 8, 12, 8) };
        var clear = new GlassButton(null, "Clear") { MinHeight = 36 };
        clear.SetRest(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)));
        clear.SetForeground(White);
        clear.Click += () => _player.ClearUpNext();
        DockPanel.SetDock(clear, Dock.Right);
        qHead.Children.Add(clear);
        var keep = new GlassButton(null, "Save as Playlist…") { MinHeight = 36, Margin = new Thickness(0, 0, 8, 0) }; keep.SetRest(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF))); keep.SetForeground(White); keep.Click += () => _w.KeepQueue(); DockPanel.SetDock(keep, Dock.Right); qHead.Children.Add(keep);
        qHead.Children.Add(Ui.Text("Up Next", 20, White, FontWeights.Bold));
        _queueView.Children.Add(qHead);
        ((Control)_queueList.Content!).VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRow(_queueList, 1);
        _queueView.Children.Add(_queueList);
        _queueEmpty = Ui.Text("", 15, Soft, FontWeights.SemiBold, wrap: true);
        _queueEmpty.Margin = new Thickness(4, 16, 4, 0); _queueEmpty.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRow(_queueEmpty, 1);
        _queueView.Children.Add(_queueEmpty);

        _controlsHost = new LayoutTransformControl { Child = _controls, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = false };
        _controls.ClipToBounds = false;
        _main.Children.Add(_controlsHost);
        Grid.SetColumn(_side, 1);
        _main.Children.Add(_side);
        _main.SizeChanged += (_, _) => Arrange_();

        _player.TrackChanged += OnTrack;
        _player.StateChanged += OnState;
        _player.PositionChanged += OnPosition;
        _player.QueueChanged += () => { if (_panel == 2 && IsOpen) BuildQueue(); };
        UpdateModes();
        UpdateVolumeIcon();
    }

    /// <summary>A row of equally wide cells (transport and bottom buttons).</summary>
    static UniformGrid Even(Thickness margin, params Control[] items)
    {
        var g = new UniformGrid { Rows = 1, Margin = margin };
        foreach (var i in items) { i.HorizontalAlignment = HorizontalAlignment.Center; g.Children.Add(i); }
        return g;
    }

    static GlassButton Button(string glyph, string name, Action act, double size, double glyphSize = 20)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: glyphSize) { Width = size, Height = size, MinWidth = size, MinHeight = size, CornerRadius = new CornerRadius(size / 2) };
        b.SetRest(Brushes.Transparent);
        b.SetForeground(White);
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    public void Show(int panel = -1)
    {
        if (panel >= 0) _panel = panel; else if (_w.Settings.AutoLyrics && _panel == 0) _panel = 1;
        IsOpen = true;
        IsVisible = true;
        OnTrack();
        OnState();
        SetPanel(_panel);
        Refresh();
        OnPosition();
        Anim.To(_slide, TranslateTransform.YProperty, 0, 380, Anim.Decelerate, from: Math.Max(400, Bounds.Height > 0 ? Bounds.Height : 800));
        Dispatcher.UIThread.Post(() => _play.Focus(), DispatcherPriority.Input);
    }

    public void Hide()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _lineTimer.Stop();
        Anim.To(_slide, TranslateTransform.YProperty, Math.Max(400, Bounds.Height), 260, Anim.EaseIn, () => { if (!IsOpen) IsVisible = false; });
    }

    /// <summary>Shows a side panel, or puts it away when it's there.</summary>
    public void TogglePanel(int panel) => SetPanel(_panel == panel ? 0 : panel);

    /// <summary>0 = artwork only, 1 = lyrics, 2 = Up Next.</summary>
    public void SetPanel(int panel)
    {
        _panel = panel; _lineTimer.Stop();
        _lyricsBtn.SetRest(panel == 1 ? Lit : Brushes.Transparent);
        _queueBtn.SetRest(panel == 2 ? Lit : Brushes.Transparent);
        _side.Child = panel switch { 1 => _lyricsScroll, 2 => _queueView, _ => null };
        if (panel == 1) { _lyricLine = -2; LoadLyrics(); }
        if (panel == 2) BuildQueue();
        Arrange_();
    }

    /// <summary>
    /// Wide: artwork and controls left, lyrics/queue right. Narrow: lyrics/queue take the artwork's place.
    /// The controls under the artwork are measured (not guessed), and the artwork gets only what's left, so the bottom
    /// row (lyrics, shuffle, repeat, up next) is never cut off. If even the controls alone don't fit, the artwork goes and
    /// the controls shrink to fit.
    /// </summary>
    void Arrange_()
    {
        double w = _main.Bounds.Width, h = _main.Bounds.Height;
        if (w <= 0 || h <= 0) return;
        bool wide = w >= 860, side = _panel != 0, narrowSide = !wide && side;
        double colW = wide && side ? Math.Min(520, w * 0.42) : Math.Min(560, Math.Max(200, w - 48));
        _main.ColumnDefinitions[0].Width = wide && side ? new GridLength(Math.Min(w * 0.5, colW + 100)) : new GridLength(1, GridUnitType.Star);
        _main.ColumnDefinitions[1].Width = wide && side ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(_side, wide ? 1 : 0);
        _side.Margin = wide ? new Thickness(20, 10, 40, 24) : new Thickness(24, 0, 24, 0);
        _side.MaxWidth = wide ? 760 : 560;
        _controlsHost.Margin = narrowSide ? new Thickness(0, 0, 0, 18) : new Thickness(0, 6, 0, 18);
        double Below(double width) { double sum = 0; foreach (var c in _controls.Children) { if (c == _art || !c.IsVisible) continue; c.Measure(new Size(width, double.PositiveInfinity)); sum += c.DesiredSize.Height; } return sum + _controlsHost.Margin.Top + _controlsHost.Margin.Bottom; }
        double below = Below(colW), room = h - below - 8, art = Math.Min(colW, room);
        // Without lyrics, a wide column of controls under a small picture looks lost: they are never much wider than it.
        if (!narrowSide && art is >= 90 && art < colW - 60) { colW = Math.Max(Math.Min(colW, 360), art); below = Below(colW); room = h - below - 8; art = Math.Min(colW, room); }
        double scale = below > h ? Math.Max(0.5, h / below) : 1;
        _controlsHost.LayoutTransform = scale < 1 ? new ScaleTransform(scale, scale) : null;
        _controls.Width = colW;
        _art.IsVisible = !narrowSide && art >= 90;
        _art.Width = _art.Height = Math.Max(90, art);
        _side.VerticalAlignment = narrowSide ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        _side.Height = narrowSide ? Math.Max(0, h - below * scale - 12) : double.NaN;
        _controlsHost.VerticalAlignment = narrowSide ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        _side.IsVisible = side;
    }

    async void OnTrack()
    {
        ShowHeart();
        var path = _player.Current;
        var t = path is null ? null : _w.Library.Find(path);
        _title.Text = t?.Title ?? (path is null ? "Not Playing" : Path.GetFileNameWithoutExtension(path));
        _artist.Text = t is null ? "" : t.ShownArtist + (t.Album.Length > 0 ? " · " + t.Album : "");
        ToolTip.SetTip(_title, _title.Text);
        AutomationProperties.SetName(_art, "Artwork: " + _title.Text);
        if (!IsOpen) return; // Show() catches up
        if (_panel == 2) BuildQueue();
        if (path == _shownPath) return;
        _shownPath = path;
        _lyricLine = -2;
        _synced = null;
        if (_panel == 1) LoadLyrics();
        Bitmap? img = null;
        if (t?.Art is { } art) img = await Images.LoadAsync(art, 1000);
        else if (path is not null) { var bytes = await Task.Run(() => MusicLibrary.EmbeddedArt(path)); if (bytes is not null) img = await Images.LoadAsync(null, 1000, bytes); }
        if (path != _player.Current) return;
        if (img is null)
        {
            _art.Child = Ui.Icon(G.Note, 80, Faint);
            _blur.Source = null;
            SetColors(Color.FromRgb(0x4A, 0x40, 0x58));
            return;
        }
        var image = new Image { Source = img, Stretch = Stretch.UniformToFill };
        RenderOptions2.HighQuality(image);
        _art.Child = new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, Child = image };
        _blur.Source = Blur(img);
        SetColors(Images.MainColor(img));
    }

    /// <summary>Refreshes the artwork the next time the page opens (after the library changed).</summary>
    public void Invalidate() { _shownPath = null; if (IsOpen) OnTrack(); }

    /// <summary>The artwork as a soft wash: shrunk to 32 dots and smoothed once, then stretched. A live blur would be worked out again on every redraw.</summary>
    static unsafe WriteableBitmap? Blur(Bitmap src)
    {
        const int n = 32; var px = new byte[n * n * 4]; using var s = src.CreateScaledBitmap(new PixelSize(n, n)); fixed (byte* p = px) s.CopyPixels(new PixelRect(0, 0, n, n), (nint)p, px.Length, n * 4);
        for (int pass = 0; pass < 6; pass++) // three times each way, five dots wide
        {
            int step = pass % 2 == 0 ? 1 : n; var o = new byte[px.Length];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) for (int c = 0; c < 4; c++) { int sum = 0; for (int k = -3; k <= 3; k++) { int at = Math.Clamp((step == 1 ? x : y) + k, 0, n - 1); sum += px[(step == 1 ? y * n + at : at * n + x) * 4 + c]; } o[(y * n + x) * 4 + c] = (byte)(sum / 7); }
            px = o;
        }
        var w = new WriteableBitmap(new PixelSize(n, n), new Vector(96, 96), s.Format ?? Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul); using (var f = w.Lock()) for (int y = 0; y < n; y++) System.Runtime.InteropServices.Marshal.Copy(px, y * n * 4, f.Address + y * f.RowBytes, n * 4); return w;
    }

    void SetColors(Color c)
    {
        // Darken enough for white text, keep the hue.
        double l = Skin.Luma(c), k = l > 0.4 ? 0.4 / l : 1;
        var top = Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));
        _from.Color = top; _to.Color = Color.FromRgb((byte)(top.R * 0.35), (byte)(top.G * 0.35), (byte)(top.B * 0.35));
        _blur.Opacity = l > 0.55 ? 0.35 : 0.6; Children[2].Opacity = 1;
        ((Border)Children[2]).Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.FromArgb((byte)(l > 0.55 ? 0x60 : 0x38), 0, 0, 0), 0), new GradientStop(Color.FromArgb(0x90, 0, 0, 0), 1) } };
    }

    void OnState()
    {
        bool playing = _player.IsPlaying;
        _play.GlyphText = playing ? G.Pause : G.Play;
        AutomationProperties.SetName(_play, playing ? "Pause" : "Play");
        _play.ToolTip = playing ? "Pause" : "Play";
        if (!playing) _lineTimer.Stop();
        if (!IsOpen) return;
        // Like iOS: the artwork shrinks a little while paused.
        Anim.Scale(_artScale, playing || _player.Current is null ? 1 : 0.88, 420, Anim.Spring);
    }

    void UpdateModes()
    {
        _shuffle.SetRest(_player.Shuffle ? Lit : Brushes.Transparent);
        _repeat.SetRest(_player.Repeat != RepeatMode.Off ? Lit : Brushes.Transparent);
        _repeat.GlyphText = _player.Repeat == RepeatMode.One ? G.RepeatOne : G.Repeat;
        var s = _player.Shuffle ? "Shuffle on" : "Shuffle off"; AutomationProperties.SetName(_shuffle, s); _shuffle.ToolTip = s;
        var r = _player.Repeat switch { RepeatMode.All => "Repeat all", RepeatMode.One => "Repeat one", _ => "Repeat off" }; AutomationProperties.SetName(_repeat, r); _repeat.ToolTip = r;
    }

    /// <summary>Called when shuffle, repeat or the volume change elsewhere (keyboard shortcuts).</summary>
    /// <summary>The heart shows whether the song playing is a favourite.</summary>
    public void ShowHeart() { bool on = _player.Current is { } p && _w.Notes.Of(p).Favourite; _heart.GlyphText = on ? "sf:heart.fill" : "sf:heart"; AutomationProperties.SetName(_heart, on ? "Not a favourite any more" : "Favourite"); _heart.ToolTip = on ? "Not a favourite any more" : "Favourite"; _heart.SetRest(on ? Lit : Brushes.Transparent); }
    public void Refresh() { ShowHeart(); UpdateModes(); _volume.Value = _player.Volume; UpdateVolumeIcon(); }

    void UpdateVolumeIcon()
    {
        bool mute = _player.IsMuted || _player.Volume <= 0.001; _quiet.GlyphText = mute ? G.Mute : G.VolumeLow;
        AutomationProperties.SetName(_quiet, _player.IsMuted ? "Unmute" : "Mute"); _quiet.ToolTip = _player.IsMuted ? "Unmute" : "Mute";
    }

    void OnPosition()
    {
        if (!IsOpen) return;
        var pos = _player.Position;
        var dur = _player.Duration;
        if (!_scrub.IsDragging)
        {
            _scrub.Value = dur > TimeSpan.Zero ? pos / dur : 0;
            ShowTimes(pos, dur);
        }
        if (_panel == 1 && _synced is { Count: > 0 }) HighlightLyric(pos);
    }

    void ShowTimes(TimeSpan pos, TimeSpan dur)
    {
        _elapsed.Text = QueueMath.Time(pos);
        _remaining.Text = "-" + QueueMath.Time(TimeSpan.FromSeconds(Math.Max(0, Math.Floor(dur.TotalSeconds) - Math.Floor(pos.TotalSeconds))));
    }

    // ───────── lyrics ─────────

    async void LoadLyrics()
    {
        int version = ++_lyricsVersion;
        _synced = null; _lineTimer.Stop();
        var path = _player.Current;
        var text = path is null ? null : await Task.Run(() => MusicLibrary.LoadLyrics(path));
        if (version != _lyricsVersion) return;
        _lyricsPanel.Children.Clear();
        _lyricsScroll.ScrollToTop(); _userScrolled = DateTime.MinValue;
        if (path is null) { LyricsMessage("Nothing is playing."); return; }
        if (string.IsNullOrWhiteSpace(text))
        {
            LyricsMessage("No lyrics for this song.\n\nAdd them here, or put a .lrc file with the same name next to the song (or in a “Lyrics” folder there)."); var add = new GlassButton(null, "Add Lyrics…") { MinHeight = 38, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0) }; add.SetRest(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF))); add.SetForeground(White); add.Click += () => _w.EditLyrics(path); _lyricsPanel.Children.Add(add);
            return;
        }
        if (Lyrics.LooksSynced(text))
        {
            _synced = Lyrics.ParseLrc(text);
            foreach (var line in _synced)
            {
                var tb = Ui.Text(line.Text.Length == 0 ? "♪" : line.Text, 26, White, FontWeights.Bold, wrap: true);
                tb.Margin = new Thickness(0, 9);
                tb.Opacity = 0.35;
                tb.Cursor = Cursors.Hand;
                var at = line.Time;
                tb.OnClick(() => { _userScrolled = DateTime.MinValue; _player.Seek(at); });
                _lyricsPanel.Children.Add(tb);
            }
            _lyricLine = -2;
            HighlightLyric(_player.Position);
        }
        else
        {
            var tb = Ui.Text(text.Trim(), 19, White, FontWeights.SemiBold, wrap: true);
            tb.LineHeight = 31;
            tb.Margin = new Thickness(0, 36, 0, 0);
            _lyricsPanel.Children.Add(tb);
        }
    }

    void LyricsMessage(string text)
    {
        var tb = Ui.Text(text, 16, Soft, FontWeights.SemiBold, wrap: true);
        tb.Margin = new Thickness(0, 30, 0, 0);
        _lyricsPanel.Children.Add(tb);
    }

    void HighlightLyric(TimeSpan pos)
    {
        if (_synced is null) return;
        int i = Lyrics.IndexAt(_synced, pos + TimeSpan.FromMilliseconds(100));
        // The position comes twice a second; a line that begins before the next time gets its own moment.
        if (_player.IsPlaying && _player.Seen && !_lineTimer.IsEnabled && i + 1 < _synced.Count && (_synced[i + 1].Time - pos).TotalMilliseconds - 100 is > 0 and < 550 and var wait) { _lineTimer.Interval = TimeSpan.FromMilliseconds(wait + 5); _lineTimer.Start(); }
        if (i == _lyricLine) return;
        int old = _lyricLine;
        _lyricLine = i;
        if (old >= 0 && old < _lyricsPanel.Children.Count) Anim.Fade(_lyricsPanel.Children[old], 0.35, 300);
        if (i < 0 || i >= _lyricsPanel.Children.Count) return;
        var el = _lyricsPanel.Children[i];
        Anim.Fade(el, 1, 300);
        if ((DateTime.Now - _userScrolled).TotalSeconds < 4) return;
        // Keep the line being sung about a third of the way down.
        Dispatcher.UIThread.Post(() =>
        {
            if (_lyricLine != i || _lyricsScroll.Viewport.Height <= 0) return;
            double to = Math.Clamp(el.Bounds.Y + _lyricsPanel.Margin.Top - _lyricsScroll.Viewport.Height * 0.32, 0, Math.Max(0, _lyricsScroll.Extent.Height - _lyricsScroll.Viewport.Height));
            _glide.Y = _lyricsScroll.Offset.Y; _glide.To = _lyricsScroll; Anim.To(_glide, Glide.YProperty, to, 450, Anim.EaseOut);
        }, DispatcherPriority.Background);
    }

    /// <summary>Glides a scroller to an offset (through the one shared animation clock).</summary>
    sealed class Glide : AvaloniaObject
    {
        public static readonly StyledProperty<double> YProperty = AvaloniaProperty.Register<Glide, double>("Y"); public double Y { get => GetValue(YProperty); set => SetValue(YProperty, value); } public ScrollViewer? To;
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == YProperty) To?.ScrollToVerticalOffset(Y); }
    }
    readonly Glide _glide = new();

    // ───────── up next ─────────

    void BuildQueue()
    {
        var q = _player.Queue;
        int start = _player.Index + 1, n = Math.Max(0, q.Count - start);
        _queueEmpty.IsVisible = n == 0; _queueList.IsVisible = n > 0;
        _queueEmpty.Text = _player.Repeat == RepeatMode.All && q.Count > 0 ? "The queue starts again after this song." : "Nothing up next.\n\nUse “Play Next” or “Add to Queue” on any song or album.";
        double at = _queueList.Offset.Y;
        _queueList.Set(n, i => QueueRow(start + i, start), _ => 56);
        if (at > 0) _queueList.ScrollToVerticalOffset(at);
    }

    Control QueueRow(int idx, int start)
    {
        var path = _player.Queue[idx].Path;
        var t = _w.Library.Find(path);
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var art = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(6), ClipToBounds = true, Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Left, Child = Ui.Icon(G.Note, 16, Faint) };
        Kit.SetArt(art, t?.Art, 96);
        row.Children.Add(art);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Ui.Text(t?.Title ?? Path.GetFileNameWithoutExtension(path), 14, White, FontWeights.SemiBold));
        names.Children.Add(Ui.Text(t?.ShownArtist ?? "", 12, Soft));
        Grid.SetColumn(names, 1);
        row.Children.Add(names);
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        if (idx > start) tools.Children.Add(Button(G.MoveUp, "Move up", () => _player.Move(idx, Math.Max(_player.Index + 1, idx - 1)), 36, 13));
        tools.Children.Add(Button(G.Close, "Remove from queue", () => _player.RemoveAt(idx), 36, 12));
        Grid.SetColumn(tools, 2);
        row.Children.Add(tools);
        var b = new Border { Child = row, Background = Brushes.Transparent, CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 0) };
        _w.Draggable(b, () => [path], idx - start, (_queueList, Math.Max(0, _player.Queue.Count - start), (from, to) => _player.Move(start + from[0], start + to)), tray: false);
        AutomationProperties.SetName(b, (t?.Title ?? Path.GetFileNameWithoutExtension(path)) + ", " + (t?.ShownArtist ?? ""));
        Kit.Pressable(b, () => _player.PlayAt(idx), () => _w.ShowMenu(new List<MenuItemSpec>
        {
            new(G.Play, "Play Now", () => _player.PlayAt(idx)),
            new(G.Next, "Play Next", () => _player.Move(idx, _player.Index + 1), Enabled: idx > _player.Index + 1),
            new(G.MoveUp, "Move Up", () => _player.Move(idx, idx - 1), Enabled: idx > start),
            new(G.MoveDown, "Move Down", () => _player.Move(idx, idx + 1), Enabled: idx + 1 < _player.Queue.Count),
            new(G.Delete, "Remove from Queue", () => _player.RemoveAt(idx), Danger: true),
        }, null, t?.Title), new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)));
        return b;
    }
}
