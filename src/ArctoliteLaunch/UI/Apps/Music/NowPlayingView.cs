using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Arctolite.UI.Apps.Music;

/// <summary>
/// The full-screen Now Playing page (like Apple Music's): huge artwork over a blurred wash of its colours, the
/// scrubber, transport and volume, and — beside the artwork on a wide window, instead of it on a narrow one — synced
/// lyrics or the Up Next queue. Swipe down (or the chevron, or Esc) to close.
/// </summary>
public sealed class NowPlayingView : Grid
{
    static readonly Brush White = Brushes.White;
    static readonly Brush Soft = new SolidColorBrush(Color.FromArgb(0xB4, 0xFF, 0xFF, 0xFF));
    static readonly Brush Faint = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));

    readonly MusicWindow _w;
    readonly MusicPlayer _player;
    readonly TranslateTransform _slide = new();
    readonly SolidColorBrush _top = new(Color.FromRgb(0x3A, 0x30, 0x40)), _bottom = new(Color.FromRgb(0x10, 0x0C, 0x14));
    readonly Image _blur = new() { Stretch = Stretch.UniformToFill, Opacity = 0.6 };
    readonly Border _art;
    readonly ScaleTransform _artScale = new(1, 1);
    readonly TextBlock _title, _artist, _elapsed, _remaining;
    readonly GlassSlider _scrub, _volume;
    readonly GlassButton _play, _shuffle, _repeat, _lyricsBtn, _queueBtn;
    readonly Grid _main = new();
    readonly StackPanel _controls = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Border _side = new();
    readonly StackPanel _lyricsPanel = new() { Margin = new Thickness(0, 40, 0, 240) };
    readonly ScrollViewer _lyricsScroll;
    readonly StackPanel _queuePanel = new();
    readonly ScrollViewer _queueScroll;
    readonly Grid _queueView = new();
    List<LrcLine>? _synced;
    int _lyricLine = -2;
    DateTime _userScrolled = DateTime.MinValue;
    string? _shownPath;
    bool _scrubbing;
    /// <summary>What shows beside (or instead of) the artwork: nothing, lyrics or the queue.</summary>
    int _panel;
    int _lyricsVersion;

    public bool IsOpen { get; private set; }

    public NowPlayingView(MusicWindow w, MusicPlayer player)
    {
        _w = w;
        _player = player;
        Visibility = Visibility.Collapsed;
        ClipToBounds = true;
        RenderTransform = _slide;
        Focusable = false;

        // Background: the artwork's colour as a gradient, the artwork itself heavily blurred on top, then a shade.
        var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.3, 1) };
        grad.GradientStops.Add(new GradientStop(_top.Color, 0));
        grad.GradientStops.Add(new GradientStop(_bottom.Color, 1));
        Children.Add(new Border { Background = grad });
        _gradient = grad;
        _blur.Effect = new BlurEffect { Radius = 90, RenderingBias = RenderingBias.Performance, KernelType = KernelType.Gaussian };
        _blur.RenderTransformOrigin = new Point(0.5, 0.5);
        _blur.RenderTransform = new ScaleTransform(1.4, 1.4);
        Children.Add(_blur);
        Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0x30, 0, 0, 0), Color.FromArgb(0x90, 0, 0, 0), 90) });

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        Children.Add(layout);

        // Top: grabber, close chevron, more menu.
        // (The window buttons stay on top at the right, so the More button sits left of them.)
        var top = new Grid { Margin = new Thickness(18, 8, AppWindow.WindowControlsInset, 0), Background = Brushes.Transparent };
        var grabber = new Border { Width = 44, Height = 5, CornerRadius = new CornerRadius(3), Background = Faint, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) };
        top.Children.Add(grabber);
        var close = Button(G.Down, "Close Now Playing", Hide, 46);
        close.HorizontalAlignment = HorizontalAlignment.Left;
        top.Children.Add(close);
        var more = Button(G.More, "More", () => { if (_player.Current is { } p) _w.SongMenu(p, null, nowPlaying: true); }, 46);
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(more);
        top.Children.Add(right);
        layout.Children.Add(top);
        SwipeDownToClose(top);

        _main.ColumnDefinitions.Add(new ColumnDefinition());
        _main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        Grid.SetRow(_main, 1);
        layout.Children.Add(_main);

        // Artwork.
        _art = new Border { CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _artScale };
        _art.Effect = new DropShadowEffect { BlurRadius = 50, ShadowDepth = 18, Direction = 270, Opacity = 0.5, RenderingBias = RenderingBias.Performance };
        _art.Child = Ui.Icon(G.Note, 80, Faint);
        SwipeDownToClose(_art);
        _controls.Children.Add(_art);

        // Title, artist.
        var info = new Grid { Margin = new Thickness(0, 26, 0, 6) };
        var names = new StackPanel();
        _title = Ui.Text("Not Playing", 22, White, FontWeights.Bold);
        _artist = Ui.Text("", 18, Soft);
        _artist.Cursor = Cursors.Hand;
        _artist.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_player.Current is { } p && _w.Library.Find(p) is { } t) { Hide(); _w.ShowArtist(t.ShownArtist); } };
        names.Children.Add(_title);
        names.Children.Add(_artist);
        info.Children.Add(names);
        _controls.Children.Add(info);

        // Scrubber and times.
        _scrub = new GlassSlider(0, 1, 0, 0) { Margin = new Thickness(-14, 4, -14, 0) };
        // The shared accent brush itself (not a copy): Theme.Apply recolours it in place, so a changed accent shows here too.
        _scrub.SetFill(Theme.AccentBrush);
        _scrub.GlowWithCustomFill = true; // the accent glow round the played part and the thumb
        AutomationProperties.SetName(_scrub, "Position");
        _scrub.ValueChanged += v => { _scrubbing = true; ShowTimes(TimeSpan.FromSeconds(v * _player.Duration.TotalSeconds), _player.Duration); };
        _scrub.Committed += v => { _scrubbing = false; _player.Seek(TimeSpan.FromSeconds(v * _player.Duration.TotalSeconds)); };
        _scrub.LostMouseCapture += (_, _) => _scrubbing = false;
        _scrub.LostTouchCapture += (_, _) => _scrubbing = false;
        _controls.Children.Add(_scrub);
        var times = new Grid { Margin = new Thickness(0, -6, 0, 0) };
        _elapsed = Ui.Text("0:00", 12, Soft, FontWeights.SemiBold);
        _remaining = Ui.Text("-0:00", 12, Soft, FontWeights.SemiBold);
        _remaining.HorizontalAlignment = HorizontalAlignment.Right;
        times.Children.Add(_elapsed);
        times.Children.Add(_remaining);
        _controls.Children.Add(times);

        // Transport.
        var transport = new UniformGridRow(new FrameworkElement[]
        {
            Button(G.Prev, "Previous", _player.Previous, 72, 30),
            _play = Button(G.Play, "Play", _player.TogglePlay, 92, 44),
            Button(G.Next, "Next", _player.Next, 72, 30),
        }) { Margin = new Thickness(0, 14, 0, 14) };
        _controls.Children.Add(transport);

        // Volume.
        var vol = new Grid();
        vol.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        vol.ColumnDefinitions.Add(new ColumnDefinition());
        vol.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var quiet = Button(G.VolumeLow, "Mute", () => { _player.IsMuted = !_player.IsMuted; UpdateVolumeIcon(); }, 40, 16);
        _quiet = quiet;
        vol.Children.Add(quiet);
        _volume = new GlassSlider(0, 1, player.Volume, 0);
        _volume.SetFill(Theme.AccentBrush);
        _volume.SetThumb(Theme.AccentBrush);
        _volume.GlowWithCustomFill = true;
        AutomationProperties.SetName(_volume, "Volume");
        _volume.ValueChanged += v => { _player.Volume = v; _player.IsMuted = false; UpdateVolumeIcon(); };
        _volume.Committed += _ => _w.SaveSoon();
        Grid.SetColumn(_volume, 1);
        vol.Children.Add(_volume);
        var loud = Button(G.Volume, "Louder", () => { _volume.Value = Math.Min(1, _volume.Value + 0.1); _player.Volume = _volume.Value; _w.SaveSoon(); }, 40, 16);
        Grid.SetColumn(loud, 2);
        vol.Children.Add(loud);
        _controls.Children.Add(vol);

        // Bottom row: lyrics, shuffle, repeat, up next.
        var bottom = new UniformGridRow(new FrameworkElement[]
        {
            _lyricsBtn = Button(G.Lyrics, "Lyrics", () => SetPanel(_panel == 1 ? 0 : 1), 50, 20),
            _shuffle = Button(G.Shuffle, "Shuffle", () => { _player.Shuffle = !_player.Shuffle; _w.Settings.Shuffle = _player.Shuffle; _w.SaveSoon(); UpdateModes(); }, 50, 20),
            _repeat = Button(G.Repeat, "Repeat", () => { _player.Repeat = (RepeatMode)(((int)_player.Repeat + 1) % 3); _w.Settings.Repeat = _player.Repeat; _w.SaveSoon(); UpdateModes(); }, 50, 20),
            _queueBtn = Button(G.List, "Up Next", () => SetPanel(_panel == 2 ? 0 : 2), 50, 20),
        }) { Margin = new Thickness(0, 12, 0, 0) };
        _controls.Children.Add(bottom);

        // Lyrics.
        _lyricsScroll = Kit.Scroller(_lyricsPanel);
        _lyricsScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        _lyricsScroll.PreviewMouseWheel += (_, _) => _userScrolled = DateTime.Now;
        _lyricsScroll.PreviewTouchDown += (_, _) => _userScrolled = DateTime.Now;
        _lyricsScroll.OpacityMask = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Transparent, 0), new(Colors.Black, 0.12), new(Colors.Black, 0.82), new(Colors.Transparent, 1),
        }, 90);

        // Up Next.
        _queueView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _queueView.RowDefinitions.Add(new RowDefinition());
        var qHead = new DockPanel { Margin = new Thickness(4, 8, 4, 8) };
        var clear = new GlassButton(null, "Clear") { MinHeight = 40 };
        clear.SetRest(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)));
        clear.SetForeground(White);
        clear.Click += () => _player.ClearUpNext();
        DockPanel.SetDock(clear, Dock.Right);
        qHead.Children.Add(clear);
        qHead.Children.Add(Ui.Text("Up Next", 22, White, FontWeights.Bold));
        _queueView.Children.Add(qHead);
        _queueScroll = Kit.Scroller(_queuePanel);
        Grid.SetRow(_queueScroll, 1);
        _queueView.Children.Add(_queueScroll);

        _main.Children.Add(_controls);
        Grid.SetColumn(_side, 1);
        _main.Children.Add(_side);
        _main.SizeChanged += (_, _) => Arrange_();

        _player.TrackChanged += OnTrack;
        _player.StateChanged += OnState;
        _player.PositionChanged += OnPosition;
        // 3.17: the scrubber, times and lyrics don't update while nobody can see them; they jump to the right place when seen.
        _seen = Seen.PresenceWatch.Attach(this, seen => { if (seen) OnPosition(); });
        _player.QueueChanged += () => { if (_panel == 2) BuildQueue(); };
        UpdateModes();
        UpdateVolumeIcon();
    }

    readonly LinearGradientBrush _gradient;
    readonly GlassButton _quiet;

    /// <summary>A row of equally wide cells (transport and bottom buttons).</summary>
    sealed class UniformGridRow : System.Windows.Controls.Primitives.UniformGrid
    {
        public UniformGridRow(IEnumerable<FrameworkElement> items)
        {
            Rows = 1;
            foreach (var i in items) { i.HorizontalAlignment = HorizontalAlignment.Center; Children.Add(i); }
        }
    }

    static GlassButton Button(string glyph, string name, Action act, double size, double glyphSize = 20)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: glyphSize) { Width = size, Height = size, MinWidth = size, MinHeight = size, CornerRadius = new CornerRadius(size / 2) };
        b.SetRest(Brushes.Transparent);
        b.SetForeground(White);
        b.BorderThickness = new Thickness(0);
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    /// <summary>Drag down on the artwork or the top bar to pull the page away.</summary>
    void SwipeDownToClose(FrameworkElement e)
    {
        Point start = default;
        bool dragging = false;
        e.MouseLeftButtonDown += (_, a) => { start = a.GetPosition(this); dragging = true; e.CaptureMouse(); };
        e.MouseMove += (_, a) =>
        {
            if (!dragging) return;
            double dy = a.GetPosition(this).Y - start.Y;
            Anim.Set(_slide, TranslateTransform.YProperty, Math.Max(0, dy));
        };
        e.MouseLeftButtonUp += (_, a) =>
        {
            if (!dragging) return;
            dragging = false;
            e.ReleaseMouseCapture();
            double dy = a.GetPosition(this).Y - start.Y;
            if (dy > 140) Hide();
            else Anim.To(_slide, TranslateTransform.YProperty, 0, 260, Anim.Spring);
        };
        e.LostMouseCapture += (_, _) => { if (dragging) { dragging = false; Anim.To(_slide, TranslateTransform.YProperty, 0, 260, Anim.Spring); } };
    }

    public void Show(int panel = -1)
    {
        if (panel >= 0) _panel = panel;
        IsOpen = true;
        Visibility = Visibility.Visible;
        OnTrack();
        OnState();
        SetPanel(_panel);
        Anim.To(_slide, TranslateTransform.YProperty, 0, 380, Anim.Decelerate, from: Math.Max(400, ActualHeight > 0 ? ActualHeight : 800));
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _play.Focus());
    }

    public void Hide()
    {
        if (!IsOpen) return;
        IsOpen = false;
        Anim.To(_slide, TranslateTransform.YProperty, Math.Max(400, ActualHeight), 300, Anim.EaseIn, () => { if (!IsOpen) Visibility = Visibility.Collapsed; });
        _w.NowPlayingClosed();
    }

    /// <summary>0 = artwork only, 1 = lyrics, 2 = Up Next.</summary>
    public void SetPanel(int panel)
    {
        _panel = panel;
        _lyricsBtn.SetRest(panel == 1 ? new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent);
        _queueBtn.SetRest(panel == 2 ? new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent);
        _side.Child = panel switch { 1 => _lyricsScroll, 2 => _queueView, _ => null };
        if (panel == 1) { _lyricLine = -2; LoadLyrics(); }
        if (panel == 2) BuildQueue();
        Arrange_();
    }

    /// <summary>
    /// Wide: artwork and controls left, lyrics/queue right. Narrow: lyrics/queue take the artwork's place.
    /// The controls under the artwork are measured (not guessed), and the artwork gets only what's left, so the bottom
    /// row (lyrics, shuffle, repeat, up next) is never cut off — maximized, full screen or a short window. If even the
    /// controls alone don't fit, the artwork goes and the controls shrink to fit.
    /// </summary>
    void Arrange_()
    {
        double w = _main.ActualWidth, h = _main.ActualHeight;
        if (w <= 0 || h <= 0) return;
        bool wide = w >= 940;
        bool side = _panel != 0;
        double colW = wide && side ? Math.Min(520, w * 0.42) : Math.Min(560, Math.Max(200, w - 48));
        _main.ColumnDefinitions[0].Width = wide && side ? new GridLength(Math.Min(w * 0.5, colW + 120)) : new GridLength(1, GridUnitType.Star);
        _main.ColumnDefinitions[1].Width = wide && side ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(_side, wide ? 1 : 0);
        _side.Margin = wide ? new Thickness(20, 10, 40, 30) : new Thickness(24, 0, 24, 0);
        _controls.Width = colW;
        bool narrowSide = !wide && side;
        _controls.Margin = narrowSide ? new Thickness(0, 0, 0, 24) : new Thickness(0, 8, 0, 20);
        double below = ControlsHeight(colW) + _controls.Margin.Top + _controls.Margin.Bottom;
        // Shrink the controls themselves only when they can't fit even without artwork.
        double scale = below > h ? Math.Max(0.5, h / below) : 1;
        _controls.LayoutTransform = scale < 1 ? new ScaleTransform(scale, scale) : Transform.Identity;
        below *= scale;
        double room = h - below - 8; // what's left above the controls
        double artSize = Math.Min(colW, room);
        bool artHidden = narrowSide || artSize < 90;
        _art.Visibility = artHidden ? Visibility.Collapsed : Visibility.Visible;
        _art.Width = _art.Height = Math.Max(90, artSize);
        if (narrowSide)
        {
            // Narrow: the panel sits above the controls in the art's space.
            _side.VerticalAlignment = VerticalAlignment.Top;
            _side.Height = Math.Max(0, room - 8);
            _controls.VerticalAlignment = VerticalAlignment.Bottom;
        }
        else
        {
            _side.VerticalAlignment = VerticalAlignment.Stretch;
            _side.Height = double.NaN;
            _controls.VerticalAlignment = VerticalAlignment.Center;
        }
        _side.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The height (margins included) of everything in the controls column except the artwork, at a width.</summary>
    double ControlsHeight(double width)
    {
        double sum = 0;
        foreach (UIElement c in _controls.Children)
        {
            if (c == _art || c.Visibility == Visibility.Collapsed) continue;
            c.Measure(new Size(width, double.PositiveInfinity));
            sum += c.DesiredSize.Height;
        }
        return sum;
    }

    async void OnTrack()
    {
        var path = _player.Current;
        var t = path is null ? null : _w.Library.Find(path);
        _title.Text = t?.Title ?? (path is null ? "Not Playing" : System.IO.Path.GetFileNameWithoutExtension(path));
        _artist.Text = t is null ? "" : t.ShownArtist + (t.Album.Length > 0 ? " — " + t.Album : "");
        AutomationProperties.SetName(_art, "Artwork: " + _title.Text);
        if (!IsOpen) return; // Show() catches up
        if (_panel == 2) BuildQueue();
        if (path == _shownPath) return;
        _shownPath = path;
        _lyricLine = -2;
        _synced = null;
        if (_panel == 1) LoadLyrics();
        BitmapSource? img = null;
        if (t?.Art is { } art) img = await Images.LoadAsync(art, 900);
        else if (path is not null) { var bytes = await Task.Run(() => MusicLibrary.EmbeddedArt(path)); if (bytes is not null) img = await Images.LoadAsync(null, 900, bytes); }
        if (path != _player.Current) return;
        if (img is null)
        {
            _art.Child = Ui.Icon(G.Note, 80, Faint);
            _blur.Source = null;
            SetColors(Color.FromRgb(0x3A, 0x30, 0x40));
            return;
        }
        var image = new Image { Source = img, Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var holder = new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, Child = image };
        holder.SizeChanged += (_, _) => holder.Clip = new RectangleGeometry(new Rect(holder.RenderSize), 14, 14);
        _art.Child = holder;
        _blur.Source = img;
        SetColors(Images.MainColor(img));
    }

    /// <summary>Refreshes the artwork the next time the page opens (after the library changed).</summary>
    public void Invalidate() => _shownPath = null;

    void SetColors(Color c)
    {
        // Darken enough for white text, keep the hue.
        double l = Theme.Luma(c);
        double k = l > 0.45 ? 0.45 / l : 1;
        var top = Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));
        var bottom = Color.FromRgb((byte)(top.R * 0.35), (byte)(top.G * 0.35), (byte)(top.B * 0.35));
        var dur = Anim.D(600);
        _gradient.GradientStops[0].BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(top, dur));
        _gradient.GradientStops[1].BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(bottom, dur));
    }

    void OnState()
    {
        bool playing = _player.IsPlaying;
        _play.GlyphText = playing ? G.Pause : G.Play;
        AutomationProperties.SetName(_play, playing ? "Pause" : "Play");
        // Like iOS: the artwork shrinks a little while paused.
        Anim.Scale(_artScale, playing || _player.Current is null ? 1 : 0.86, 420, Anim.Spring);
    }

    void UpdateModes()
    {
        var on = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        _shuffle.SetRest(_player.Shuffle ? on : Brushes.Transparent);
        _repeat.SetRest(_player.Repeat != RepeatMode.Off ? on : Brushes.Transparent);
        _repeat.GlyphText = _player.Repeat == RepeatMode.One ? G.RepeatOne : G.Repeat;
        AutomationProperties.SetName(_shuffle, _player.Shuffle ? "Shuffle on" : "Shuffle off");
        AutomationProperties.SetName(_repeat, _player.Repeat switch { RepeatMode.All => "Repeat all", RepeatMode.One => "Repeat one", _ => "Repeat off" });
    }

    /// <summary>Called when shuffle or repeat change elsewhere (keyboard shortcuts).</summary>
    public void Refresh() { UpdateModes(); _volume.Value = _player.Volume; UpdateVolumeIcon(); }

    void UpdateVolumeIcon() => _quiet.GlyphText = _player.IsMuted || _player.Volume <= 0.001 ? G.Mute : G.VolumeLow;

    readonly Seen.PresenceWatch _seen;

    void OnPosition()
    {
        if (!IsOpen || _seen?.IsSeen == false) return;
        var pos = _player.Position;
        var dur = _player.Duration;
        if (!_scrubbing)
        {
            _scrub.Value = dur.TotalSeconds > 0 ? pos.TotalSeconds / dur.TotalSeconds : 0;
            ShowTimes(pos, dur);
        }
        if (_panel == 1 && _synced is { Count: > 0 }) HighlightLyric(pos);
    }

    void ShowTimes(TimeSpan pos, TimeSpan dur)
    {
        _elapsed.Text = QueueMath.Time(pos);
        _remaining.Text = "-" + QueueMath.Time(dur - pos);
    }

    // ───────── lyrics ─────────

    async void LoadLyrics()
    {
        int version = ++_lyricsVersion;
        _lyricsPanel.Children.Clear();
        var path = _player.Current;
        if (path is null) { LyricsMessage("Nothing is playing."); return; }
        var text = await Task.Run(() => MusicLibrary.LoadLyrics(path));
        if (version != _lyricsVersion) return;
        _lyricsPanel.Children.Clear();
        _synced = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            LyricsMessage("No lyrics for this song.\n\nPut a .lrc file with the same name next to the song (or in a \"Lyrics\" folder there), or add lyrics to the song's tags.");
            return;
        }
        if (Lyrics.LooksSynced(text))
        {
            _synced = Lyrics.ParseLrc(text);
            for (int i = 0; i < _synced.Count; i++)
            {
                var line = _synced[i];
                var tb = Ui.Text(line.Text.Length == 0 ? "♪" : line.Text, 30, White, FontWeights.Bold, wrap: true);
                tb.Margin = new Thickness(0, 10, 0, 10);
                tb.Opacity = 0.35;
                tb.Cursor = Cursors.Hand;
                var at = line.Time;
                tb.MouseLeftButtonUp += (_, e) => { e.Handled = true; _player.Seek(at); _userScrolled = DateTime.MinValue; };
                _lyricsPanel.Children.Add(tb);
            }
            _lyricLine = -2;
            HighlightLyric(_player.Position);
        }
        else
        {
            var tb = Ui.Text(text.Trim(), 22, White, FontWeights.SemiBold, wrap: true);
            tb.LineHeight = 36;
            _lyricsPanel.Children.Add(tb);
        }
    }

    void LyricsMessage(string text)
    {
        var tb = Ui.Text(text, 18, Soft, FontWeights.SemiBold, wrap: true);
        tb.Margin = new Thickness(0, 40, 0, 0);
        _lyricsPanel.Children.Add(tb);
    }

    void HighlightLyric(TimeSpan pos)
    {
        if (_synced is null) return;
        int i = Lyrics.IndexAt(_synced, pos + TimeSpan.FromMilliseconds(150));
        if (i == _lyricLine) return;
        int old = _lyricLine;
        _lyricLine = i;
        if (old >= 0 && old < _lyricsPanel.Children.Count) Anim.Fade((UIElement)_lyricsPanel.Children[old], 0.35, 300);
        if (i < 0 || i >= _lyricsPanel.Children.Count) return;
        var el = (FrameworkElement)_lyricsPanel.Children[i];
        Anim.Fade(el, 1, 300);
        if ((DateTime.Now - _userScrolled).TotalSeconds < 4) return;
        // Keep the line being sung about a third of the way down.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            try
            {
                var p = el.TranslatePoint(new Point(0, 0), _lyricsPanel);
                ScrollSmooth(_lyricsScroll, Math.Max(0, p.Y - _lyricsScroll.ViewportHeight * 0.32));
            }
            catch { }
        });
    }

    DispatcherTimer? _scrollTimer;

    /// <summary>Glides a scroller to an offset (ScrollViewer's offset can't be animated directly).</summary>
    void ScrollSmooth(ScrollViewer sv, double to)
    {
        _scrollTimer?.Stop();
        if (!Anim.Enabled || Anim.Reduced) { sv.ScrollToVerticalOffset(to); return; }
        double from = sv.VerticalOffset;
        var start = DateTime.Now;
        _scrollTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        _scrollTimer.Tick += (_, _) =>
        {
            double t = Math.Min(1, (DateTime.Now - start).TotalMilliseconds / 450);
            double e = 1 - Math.Pow(1 - t, 3);
            sv.ScrollToVerticalOffset(from + (to - from) * e);
            if (t >= 1) _scrollTimer?.Stop();
        };
        _scrollTimer.Start();
    }

    // ───────── up next ─────────

    void BuildQueue()
    {
        _queuePanel.Children.Clear();
        var q = _player.Queue;
        int start = _player.Index + 1;
        if (start >= q.Count)
        {
            var tb = Ui.Text(_player.Repeat == RepeatMode.All && q.Count > 0 ? "The queue starts again after this song." : "Nothing up next.\n\nUse “Play Next” or “Add to Queue” on any song or album.", 16, Soft, FontWeights.SemiBold, wrap: true);
            tb.Margin = new Thickness(4, 16, 4, 0);
            _queuePanel.Children.Add(tb);
            return;
        }
        for (int i = start; i < Math.Min(q.Count, start + 300); i++)
        {
            int idx = i;
            var path = q[i].Path;
            var t = _w.Library.Find(path);
            var row = new Grid { Height = 62, Background = Brushes.Transparent };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var art = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Left };
            Kit.SetArt(art, t?.Art, 96);
            row.Children.Add(art);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(Ui.Text(t?.Title ?? System.IO.Path.GetFileNameWithoutExtension(path), 16, White, FontWeights.SemiBold));
            names.Children.Add(Ui.Text(t?.ShownArtist ?? "", 14, Soft));
            Grid.SetColumn(names, 1);
            row.Children.Add(names);
            var up = Button(G.MoveUp, "Move up", () => _player.Move(idx, Math.Max(_player.Index + 1, idx - 1)), 44, 16);
            var del = Button(G.Close, "Remove from queue", () => _player.RemoveAt(idx), 44, 14);
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            if (idx > start) tools.Children.Add(up);
            tools.Children.Add(del);
            Grid.SetColumn(tools, 2);
            row.Children.Add(tools);
            AutomationProperties.SetName(row, (t?.Title ?? path) + ", " + (t?.ShownArtist ?? ""));
            Kit.Pressable(row, () => _player.PlayAt(idx), () => _w.ShowMenu(new List<MenuItemSpec>
            {
                new(G.Play, "Play Now", () => _player.PlayAt(idx)),
                new(G.Next, "Play Next", () => _player.Move(idx, _player.Index + 1), Enabled: idx > _player.Index + 1),
                new(G.MoveUp, "Move Up", () => _player.Move(idx, idx - 1), Enabled: idx > start),
                new(G.MoveDown, "Move Down", () => _player.Move(idx, idx + 1), Enabled: idx + 1 < _player.Queue.Count),
                new(G.Delete, "Remove from Queue", () => _player.RemoveAt(idx), Danger: true),
            }, row, t?.Title));
            _queuePanel.Children.Add(row);
        }
        if (q.Count - start > 300) _queuePanel.Children.Add(Ui.Text($"and {q.Count - start - 300} more", 14, Soft));
    }
}
