using System.Globalization;
using Arctolite.Core.Apps.Photos;
using Arctolite.Services;

namespace Arctolite.UI.Photos;

/// <summary>
/// The full-window photo viewer: pinch, double-click or ⌘ + scroll to zoom, drag around (it glides), swipe sideways with two
/// fingers or use the arrow keys for the next photo. A click hides or shows the bars. Buttons at the bottom: copy,
/// favourite, info, edit, rotate and delete. Animated GIFs and WebPs play, and so do videos (<see cref="VideoView"/>). It stays black
/// in every look: photos look best on black.
/// </summary>
public sealed class PhotoViewer : Grid
{
    static IBrush White(byte a) => new SolidColorBrush(Color.FromArgb(a, 255, 255, 255)).ToImmutable();
    static readonly IBrush Gold = new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x33)).ToImmutable();
    static readonly IBrush Faded = White(0xC0), Panel = new SolidColorBrush(Color.FromArgb(0xEE, 0x1C, 0x1C, 0x1E)).ToImmutable();
    /// <summary>The most pixels shown at once (64 million): a bigger picture is shown a little smaller, never edited or saved smaller.</summary>
    const long MostPixels = 64_000_000;

    readonly Canvas _stage = new() { ClipToBounds = true, Background = Brushes.Black };
    readonly Image _image = new() { Stretch = Stretch.Fill, RenderTransformOrigin = RelativePoint.TopLeft };
    /// <summary>A Live Photo's motion, over the picture while you hold it.</summary>
    readonly Image _motion = new() { Stretch = Stretch.UniformToFill, IsVisible = false, IsHitTestVisible = false, RenderTransformOrigin = RelativePoint.TopLeft };
    readonly MatrixTransform _zoom = new(), _zoom2 = new(); readonly TranslateTransform _slide = new();
    readonly VideoView _video = new(); readonly Image _before = new() { Stretch = Stretch.Fill, IsVisible = false, IsHitTestVisible = false };
    readonly Border _live, _top, _bottom, _info; readonly TextBlock _title, _subtitle, _counter; readonly GlassButton _fav, _playVideo, _modeBtn, _zoomPill, _more, _edit, _turn; readonly StackPanel _cloud = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    readonly DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(280) }, _tick = new(), _slideshow = new();
    readonly PhotoEditor _editor = new();
    PhotoViewMode _mode = PhotoViewMode.Fit;
    IReadOnlyList<PhotoItem> _items = Array.Empty<PhotoItem>(); int _index;
    /// <summary>The picture's real size in pixels (what is in memory may be smaller).</summary>
    Size _natural;
    double _s = 1, _x, _y, _w, _h, _left, _topAt, _minZoom = 1;   // the zoom over the mode's size, how far it is moved, the picture's box at zoom 1
    bool _full, _barsShown = true, _held; string? _motionPath, _editedPath; Bitmap? _own; Thumbs.Small? _quick;
    CancellationTokenSource? _loading; MovingPicture? _moving; (Bitmap Picture, int Ms)? _next; MotionClip? _clip;

    public Func<string, bool> IsFavorite { get; set; } = _ => false;
    public Action<string> ToggleFavorite { get; set; } = _ => { };
    public Action<string> PlayVideo { get; set; } = PhotosApp.PlayVideo;
    public Action<string> Toast { get; set; } = _ => { };
    public Action<IReadOnlyList<MenuItemSpec>, Control>? ShowMenu { get; set; }
    /// <summary>Asks before something (title, message, the OK button's text).</summary>
    public Func<string, string, string, Task<bool>>? Confirm { get; set; }
    /// <summary>Moves the photo to the Trash (after asking); true when it went.</summary>
    public Func<PhotoItem, Task<bool>>? DeletePhoto { get; set; }
    /// <summary>Menu entries about the file itself (share, rename, move…), shared with the library.</summary>
    public Func<PhotoItem, Control, IEnumerable<MenuItemSpec>>? FileActions { get; set; }
    public Func<PhotoItem, Task>? Copy { get; set; }
    public Action<PhotoItem>? CompareWith { get; set; }
    public int SlideSeconds { get; set; } = 4;
    public event Action<PhotoViewMode>? ViewModeChanged;
    /// <summary>Opened or closed (with the photo that was showing).</summary>
    public event Action<PhotoItem?>? Closed; public event Action? Opened;
    /// <summary>A photo was changed (turned, edited, saved as): its path; the library should look again.</summary>
    public event Action<string>? Changed;
    public event Action? FavoriteChanged;

    public bool IsOpen { get; private set; }
    public PhotoItem? Current => _index >= 0 && _index < _items.Count ? _items[_index] : null;
    public PhotoEditor Editor => _editor; internal VideoView Video => _video;
    /// <summary>The words that belong to a photo here (caption, tags): shown in the info panel, changed with <see cref="EditWords"/>.</summary>
    public Func<PhotoItem, (string? Caption, IReadOnlyList<string> Tags)>? Words { get; set; } public Action<PhotoItem>? EditWords { get; set; }
    /// <summary>More menu entries about editing (copy and paste edits…).</summary>
    public Func<PhotoItem, IEnumerable<MenuItemSpec>>? EditActions { get; set; }
    /// <summary>Slideshow: one photo melts into the next; in any order; with music (a file); how it was started.</summary>
    public bool SlideFade { get; set; } = true; public bool SlideShuffle { get; set; } public string? SlideMusic { get; set; } internal string? MusicOn { get; private set; }
    /// <summary>Gives a photo stars (the same number again: none).</summary>
    public Action<PhotoItem, int>? Rate { get; set; }
    /// <summary>The row of small pictures under the photo; not in a very low window.</summary>
    public bool StripOn { get => _stripOn; set { _stripOn = value; PlaceStrip(); } } bool _stripOn = true; public event Action<bool>? StripChanged; readonly PhotoStrip _strip = new() { Margin = new Thickness(0, 0, 0, 12) }; internal PhotoStrip Strip => _strip;
    void PlaceStrip() { bool on = _stripOn && _items.Count > 1 && Bounds.Height > 460; _strip.IsVisible = on; double foot = on ? 72 : 0; _video.Foot = 92 + foot; _video.Narrow(Bounds.Width is > 0 and < 760); _info.Margin = new Thickness(16, 0, 16, 100 + foot); if (on) _strip.Show(_items, _index); else _strip.Clear(); UpdateZoomPill(); }
    internal double Zoom => _s; internal Size Natural => _natural; internal Bitmap? Showing => _image.Source as Bitmap; internal bool Ready { get; private set; } internal bool SlideshowOn => _slideshow_; internal bool Animates => _tick.IsEnabled; internal bool FullSize => _full; internal bool HasMotion => _motionPath is not null; internal bool MotionPlaying => _motion.IsVisible; internal bool BarsShown => _barsShown;
    internal Rect Box => new(_left + _x, _topAt + _y, _w * _s, _h * _s); internal bool InfoShown => _info.IsVisible;

    public PhotoViewMode ViewMode { get => _mode; set { _mode = PhotoFit.Normalize(value); UpdateModeButton(); if (IsOpen) { StopZoomMotion(); _s = 1; _x = _y = 0; Fit(); if (_mode != PhotoViewMode.Fit) EnsureFullSize(); } } }

    public PhotoViewer()
    {
        IsVisible = false; Background = Brushes.Black; Focusable = true; FocusAdorner = null; RenderOptions2.HighQuality(_image); RenderOptions2.HighQuality(_motion);
        _image.RenderTransform = _zoom; _motion.RenderTransform = _zoom2; _stage.RenderTransform = _slide; _stage.Children.Add(_image); _stage.Children.Add(_motion); Children.Add(_stage); Children.Add(_before);
        _playVideo = Big("\uE768", "Play video", () => { if (Current is { IsVideo: true } v) StartVideo(); }, 84, accent: true); _playVideo.HorizontalAlignment = HorizontalAlignment.Center; _playVideo.VerticalAlignment = VerticalAlignment.Center; _playVideo.IsVisible = false; Children.Add(_playVideo);

        var ct = Ui.Text("This photo is in iCloud, not on this Mac.", 15, Brushes.White); ct.HorizontalAlignment = HorizontalAlignment.Center; ct.Margin = new Thickness(0, 14, 0, 14); var get = new GlassButton("sf:icloud.and.arrow.down", "Download it", accent: true) { HorizontalAlignment = HorizontalAlignment.Center }; get.Click += Fetch; _cloud.Children.Add(Ui.Icon("sf:icloud", 54, Faded)); _cloud.Children.Add(ct); _cloud.Children.Add(get); Children.Add(_cloud);

        // A video plays in the picture's place: a click pauses it, the bars stay until it runs.
        Children.Add(_video); _video.Toast = m => Toast(m); _video.ShowMenu = (m, at) => ShowMenu?.Invoke(m, at); _video.FullScreen = () => (Win as Apps.AppWindow)?.ToggleFullScreen(); _video.Made += f => Changed?.Invoke(f); _video.Failed += f => { _playVideo.IsVisible = Current?.Path == f; if (_slideshow_) { Go(1, true); Arm(); return; } Toast("Opening it in the video player"); PlayVideo(f); };
        _video.Ended += () => { if (_slideshow_) { Go(1, true); Arm(); } else ShowBars(true); }; _video.PointerPressed += (_, e) => { var pt = e.GetCurrentPoint(_video); if (pt.Properties.IsRightButtonPressed || e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; _ = More(at: true); return; } if (!pt.Properties.IsLeftButtonPressed) return; e.Handled = true; Focus(); if (_slideshow_) { StopSlideshow(); return; } if (e.ClickCount == 2) (Win as Apps.AppWindow)?.ToggleFullScreen(); else if (e.ClickCount == 1) { _video.Toggle(); ShowBars(!_video.Playing); } };
        _video.PointerWheelChanged += OnWheel; _video.PointerMoved += (_, e) => { var p = e.GetPosition(this); if (_barsShown || _slideshow_ || !Far(p, _downAt)) return; _downAt = p; ShowBars(true); if (_video.Playing) Later(); };

        // Top: back, date and time, counter, view size, more.
        _title = Ui.Text("", 15, Brushes.White, FontWeight.SemiBold); _subtitle = Ui.Text("", 12, Faded); _counter = Ui.Text("", 12, Faded); _counter.Margin = new Thickness(10, 0, 4, 0); _title.HorizontalAlignment = _subtitle.HorizontalAlignment = HorizontalAlignment.Center;
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0), IsHitTestVisible = false }; titles.Children.Add(_title); titles.Children.Add(_subtitle);
        var back = Big(Glyph.ChevronLeft, "Back to the library", Close, 36); _more = Big(Glyph.More, "More", () => _ = More(), 36); _more.Margin = new Thickness(8, 0, 0, 0);
        // View size (Fit / Fill / Width / Height / 100%): a click goes to the next one; also in More and the V key.
        _modeBtn = new GlassButton("\uE9A6", "Fit", glyphSize: 13) { Height = 36, Margin = new Thickness(8, 0, 0, 0), CornerRadius = new CornerRadius(18) }; _modeBtn.Click += () => CycleMode(1);
        var row = new DockPanel { Background = Brushes.Transparent }; DockPanel.SetDock(back, Dock.Left); row.Children.Add(back); foreach (var c in new Control[] { _more, _modeBtn, _counter }) { DockPanel.SetDock(c, Dock.Right); row.Children.Add(c); } row.Children.Add(titles);
        _top = new Border { Child = row, Padding = new Thickness(Apps.AppWindow.WindowControlsInset, 9, 14, 26), VerticalAlignment = VerticalAlignment.Top, Background = Fade(0xC0, 0) }; Children.Add(_top);

        // Bottom: the iPhone-style toolbar.
        var bar = new Grid { MaxWidth = 720 }; for (int i = 0; i < 6; i++) bar.ColumnDefinitions.Add(new ColumnDefinition()); GlassButton Add(int col, GlassButton b) { b.HorizontalAlignment = HorizontalAlignment.Center; SetColumn(b, col); bar.Children.Add(b); return b; }
        Add(0, Big("\uE8C8", "Copy the picture (⌘C)", () => _ = CopyIt())); _fav = Add(1, Big("\uEB51", "Favorite", ToggleFav)); Add(2, Big(Glyph.Info, "Info (I)", ToggleInfo)); _edit = Add(3, Big("sf:slider.horizontal.3", "Edit: crop, light, colour (E)", Edit)); _turn = Add(4, Big("\uE7AD", "Rotate (R)", () => _ = Rotate(1))); Add(5, Big(Glyph.Delete, "Move to the Trash (⌫)", () => _ = Delete()));
        _strip.Picked += i => { if (_slideshow_) StopSlideshow(); _index = i; Show(); Focus(); }; var under = new StackPanel(); under.Children.Add(_strip); under.Children.Add(bar);
        _bottom = new Border { Child = under, Padding = new Thickness(18, 30, 18, 16), VerticalAlignment = VerticalAlignment.Bottom, Background = Fade(0, 0xC0) }; Children.Add(_bottom);

        // Zoom indicator: how far in you are while zoomed; click it to go back to the whole photo.
        _zoomPill = new GlassButton("\uE71F", "1×", glyphSize: 13) { MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, IsVisible = false, CornerRadius = new CornerRadius(16) }; _zoomPill.SetRest(Panel); _zoomPill.SetForeground(Brushes.White); _zoomPill.ToolTip = "Reset zoom (0)"; _zoomPill.Click += () => ResetZoom(true); Children.Add(_zoomPill);
        _info = new Border { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 520, MinWidth = 340, Margin = new Thickness(16, 0, 16, 100), CornerRadius = new CornerRadius(20), Padding = new Thickness(20, 16), Background = Panel, BorderBrush = White(0x30), BorderThickness = new Thickness(1), IsVisible = false }; _info.PointerPressed += (_, e) => e.Handled = true; Children.Add(_info);

        // "LIVE" in the top left (like the iPhone): press and hold the photo, or click this, to see it move.
        var lr = new StackPanel { Orientation = Orientation.Horizontal }; var li = Ui.Icon("sf:livephoto", 13, Brushes.White); li.Margin = new Thickness(0, 0, 6, 0); lr.Children.Add(li); lr.Children.Add(Ui.Text("LIVE", 12, Brushes.White, FontWeight.SemiBold));
        _live = new Border { Child = lr, Padding = new Thickness(11, 0, 13, 0), MinHeight = 32, CornerRadius = new CornerRadius(16), Cursor = Cursors.Hand, Background = Panel, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(18, 64, 0, 0), IsVisible = false }; AutomationProperties.SetName(_live, "Live Photo: play its motion"); _live.ToolTip = "Play it (Return), or press and hold the photo"; _live.OnClick(() => PlayMotion()); Children.Add(_live);
        _hold.Tick += (_, _) => { _hold.Stop(); if (_motionPath is not null) { _held = true; PlayMotion(); } };

        _stage.PointerPressed += OnDown; _stage.PointerMoved += OnDrag; _stage.PointerReleased += OnUp; _stage.PointerCaptureLost += (_, _) => { _dragging = false; EndHold(); }; _stage.PointerWheelChanged += OnWheel; _stage.SizeChanged += (_, e) => { Fit(); Dispatcher.UIThread.Post(PlaceStrip); _video.Narrow(e.NewSize.Width < 760); };
        _stage.AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) => { e.Handled = true; if (Current is null or { IsVideo: true }) return; StopZoomMotion(); ZoomAt(1 + (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y), e.GetPosition(_stage)); });

        Children.Add(_editor); _editor.Toast = m => Toast(m); _editor.Confirm = (t, m, ok) => Confirm?.Invoke(t, m, ok) ?? Task.FromResult(true);
        _editor.Finished += written => { if (Current is { } cur) { Thumbs.Forget(cur.Path); if (written is not null) _strip.Forget(cur.Path); if (written is not null) Changed?.Invoke(cur.Path); } if (IsOpen) { Show(); Focus(); } };
        _tick.Tick += (_, _) => NextFrame(); _slideshow.Tick += (_, _) => { _slideshow.Stop(); if (!MacWindow.Seen(Win)) { StopSlideshow(); return; } Go(1, true); Arm(); }; _later.Tick += (_, _) => { _later.Stop(); if (_video.Playing && !_video.Trimming) ShowBars(false); }; UpdateModeButton();
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && !IsVisible) _tick.Stop(); };
    }

    /// <summary>The bars go away by themselves while a video runs.</summary>
    readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromSeconds(2.5) }; void Later() { _later.Stop(); _later.Start(); }
    void StartVideo(bool sound = true) { if (Current is not { IsVideo: true, InCloud: false } v) return; _playVideo.IsVisible = false; _info.IsVisible = false; _video.Open(v.Path, Longest(), sound ? 1 : 0); if (!_slideshow_) Later(); }

    Window? Win => TopLevel.GetTopLevel(this) as Window;
    static IBrush Fade(byte from, byte to) => new LinearGradientBrush { StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative), GradientStops = { new(Color.FromArgb(from, 0, 0, 0), 0), new(Color.FromArgb(to, 0, 0, 0), 1) } }.ToImmutable();
    static GlassButton Big(string glyph, string name, Action act, double size = 46, bool accent = false) { var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.4, accent: accent) { Width = size, Height = size, MinWidth = size, MinHeight = size }; AutomationProperties.SetName(b, name); b.ToolTip = name; b.Click += act; return b; }
    /// <summary>The bar the window can be dragged by.</summary>
    public Control TopRow => _top.Child!;
    /// <summary>Room for the Mac's window buttons, unless the window is full screen.</summary>
    public void Inset(double left) { _video.Narrow(Bounds.Width is > 0 and < 760); _top.Padding = new Thickness(left, 9, 14, 26); _editor.Inset(left); }

    // ───────── open, show, navigate ─────────

    public void Open(IReadOnlyList<PhotoItem> items, int index)
    {
        _items = items; _index = Math.Clamp(index, 0, Math.Max(0, items.Count - 1)); bool was = IsOpen; IsOpen = true; IsVisible = true; if (!was) { Anim.Set(this, OpacityProperty, 0); Opened?.Invoke(); } Anim.Fade(this, 1, 180); ShowBars(true); Show(); Focus();
    }
    /// <summary>The list around the photo changed (its folder was read, or the library was): the same photo stays.</summary>
    public void SetItems(IReadOnlyList<PhotoItem> items)
    {
        if (Current is not { } c) return; int i = -1; for (int n = 0; n < items.Count; n++) if (items[n].Path == c.Path) { i = n; break; } if (i < 0) return; bool look = items[i].Stamp != c.Stamp || items[i].InCloud != c.InCloud; _items = items; _index = i; ShowCounter(); if (look && !_editor.IsOpen) Show();
    }

    public void Close()
    {
        if (!IsOpen) return; var c = Current; IsOpen = false; StopSlideshow(); StopZoomMotion(); _zoomPill.IsVisible = false; Quiet(); _info.IsVisible = false; Anim.Fade(this, 0, 160, () => { if (IsOpen) return; IsVisible = false; SetSource(null, null); _strip.Clear(); }); Closed?.Invoke(c);
    }
    /// <summary>The window is closing: stop everything.</summary>
    public void Shutdown() { IsOpen = false; if (_slideshow_) Mac.StayUp(Mac.Stay.Nothing, ""); _slideshow_ = false; _slideshow.Stop(); Music(false); Quiet(); }
    /// <summary>Stops loading, animations and motion.</summary>
    void Quiet() { _tick.Stop(); _later.Stop(); _video.Close(); _loading?.Cancel(); StopMotion(); var m = _moving; _moving = null; _next?.Picture.Dispose(); _next = null; if (m is not null) Task.Run(m.Dispose); }

    void ShowCounter() { _counter.Text = _items.Count > 1 ? $"{_index + 1:N0} of {_items.Count:N0}" : ""; PlaceStrip(); }
    int Longest() { double l = Math.Max(Bounds.Width, Bounds.Height); if (l < 10) l = 1600; return (int)(l * Scaling * 1.1); }
    double Scaling => TopLevel.GetTopLevel(this)?.RenderScaling ?? 2;

    void Show()
    {
        Quiet(); Ready = false; var cts = _loading = new CancellationTokenSource(); if (Current is not { } item) { Close(); return; } var culture = CultureInfo.CurrentCulture; var path = item.Path;
        _title.Text = item.Date.ToString("D", culture); _subtitle.Text = item.Date.ToString("t", culture) + "  ·  " + item.Name; ShowCounter(); UpdateFav(); if (_info.IsVisible) FillInfo();
        _playVideo.IsVisible = item.IsVideo && !item.InCloud && !_slideshow_; _modeBtn.IsVisible = _edit.IsEnabled = _turn.IsEnabled = !item.IsVideo; _cloud.IsVisible = item.InCloud; _motionPath = null; _live.IsVisible = false; _editedPath = null; AutomationProperties.SetName(this, (item.IsVideo ? "Video: " : "Photo: ") + item.Name);
        // Something right away (the library's thumbnail), then the real picture.
        var quick = Thumbs.Take(item); SetSource(quick?.Picture, quick); _s = 1; _x = _y = 0; StopZoomMotion(); if (quick?.Picture is { } q) { _natural = q.Size; Fit(); } if (item.InCloud) { Ready = true; return; }
        if (!item.IsVideo && (item.Motion is not null || MotionPhoto.CanHaveMotion(path)))
            // A Live Photo: its paired video, or the one inside the file (copied out once, in the background).
            Task.Run(() => item.Motion ?? MotionPhoto.VideoFor(path)).ContinueWith(t => { if (t.Status != TaskStatus.RanToCompletion || t.Result is not { } video || Current?.Path != path || cts.IsCancellationRequested) return; _motionPath = video; _live.IsVisible = true; _live.Opacity = _barsShown ? 1 : 0; _live.IsHitTestVisible = _barsShown; }, TaskScheduler.FromCurrentSynchronizationContext());
        // Any size but Fit can show the picture bigger than the screen-sized copy: load it at full size.
        bool full = _full = _mode != PhotoViewMode.Fit && !item.IsVideo; int px = full ? 0 : Longest();
        Task.Run(() => Decode(item, px, cts.Token)).ContinueWith(t =>
        {
            var r = t.Status == TaskStatus.RanToCompletion ? t.Result : default; if (cts.IsCancellationRequested) { r.Picture?.Dispose(); r.Moving?.Dispose(); return; } Ready = true;
            if (r.Picture is null) { if (!item.IsVideo) Toast(File.Exists(path) ? "This picture couldn't be opened." : "This picture isn't there any more."); return; }
            if (r.Edited) { _editedPath = path; _subtitle.Text += "  ·  Edited"; } _natural = r.Real; SetSource(r.Picture, null); Fit(); if (_s > 1.6) EnsureFullSize();
            if (r.Moving is { } m) { _moving = m; _full = true; _next = null; Prepare(m); _tick.Interval = TimeSpan.FromMilliseconds(r.Ms); _tick.Start(); }
        }, TaskScheduler.FromCurrentSynchronizationContext());
        if (_slideshow_ && item.IsVideo) { StartVideo(MusicOn is null); return; }
        // The neighbours' thumbnails in the background, so going on feels instant.
        foreach (var n in new[] { _index - 1, _index + 1 }) if (n >= 0 && n < _items.Count) Thumbs.Get(_items[n], 720, () => !cts.IsCancellationRequested, Thumbs.Release);
    }

    static (Bitmap? Picture, Size Real, bool Edited, MovingPicture? Moving, int Ms) Decode(PhotoItem item, int px, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return default; var path = item.Path;
        if (item.IsVideo) { var v = Imaging.Video(path, Math.Max(512, px)).Picture; return (v, v?.Size ?? default, false, null, 0); }
        if (MovingPicture.Open(path) is { } m) { if (m.Next() is { } f) return (f.Picture, f.Picture.Size, false, m, f.Ms); m.Dispose(); }
        var (w, h, _, _) = Imaging.Info(path); if (w == 0) return default; long all = (long)w * h; int cap = all > MostPixels ? (int)(Math.Max(w, h) * Math.Sqrt((double)MostPixels / all)) : 0; int want = px == 0 ? cap : cap == 0 ? px : Math.Min(px, cap);
        // A kept edit (the sidecar recipe) is shown; the file itself is untouched.
        if (PhotoEditIo.LoadRecipe(path) is { IsIdentity: false } recipe)
        {
            if (Imaging.Load(path, want) is not { } p) return default; try { p = PhotoEditIo.Apply(p, recipe, ct); } catch (OperationCanceledException) { return default; } var (rw, rh) = recipe.OutputSize(w, h); return (p.ToBitmap(), new Size(rw, rh), true, null, 0);
        }
        return (Imaging.Show(path, want), new Size(w, h), false, null, 0);
    }

    /// <summary>Shows a picture: one of our own (thrown away afterwards) or a thumbnail held from the library.</summary>
    void SetSource(Bitmap? pic, Thumbs.Small? held) { var (own, quick) = (_own, _quick); _own = held is null ? pic : null; _quick = held; _image.Source = pic; if (!ReferenceEquals(own, pic)) own?.Dispose(); Thumbs.Release(quick); }

    void Prepare(MovingPicture m) => Task.Run(m.Next).ContinueWith(t => { if (!ReferenceEquals(_moving, m)) { if (t.Status == TaskStatus.RanToCompletion) t.Result?.Picture.Dispose(); return; } _next = t.Status == TaskStatus.RanToCompletion ? t.Result : null; if (_late) { _late = false; NextFrame(); } }, TaskScheduler.FromCurrentSynchronizationContext());
    bool _late;
    void NextFrame()
    {
        if (_moving is not { } m || !MacWindow.Seen(Win)) { _tick.Stop(); return; } if (_next is not { } n) { _late = true; _tick.Stop(); return; }
        _next = null; SetSource(n.Picture, null); _tick.Interval = TimeSpan.FromMilliseconds(n.Ms); if (!_tick.IsEnabled) _tick.Start(); Prepare(m);
    }
    /// <summary>The window can be seen again: an animation goes on.</summary>
    public void Wake() { if (IsOpen && _moving is not null && !_tick.IsEnabled && !_editor.IsOpen && MacWindow.Seen(Win)) _tick.Start(); }

    void Fetch()
    {
        if (Current is not { InCloud: true } c) return; _cloud.IsVisible = false; Toast("Downloading from iCloud…"); var path = c.Path;
        bool apple = AppleLists.IdOf(path) is not null && !File.Exists(path) && !File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "." + Path.GetFileName(path) + ".icloud"));
        Task.Run(() => apple ? AppleLists.Fetch(path) is { } got ? PhotoLibrary.Item(got)?.On(c.Date) : null : Cloud.Fetch(path) ? PhotoLibrary.Item(path) : null).ContinueWith(t => { if (Current?.Path != path) return; if (t.Result is not { } now) { _cloud.IsVisible = true; Toast("It couldn't be downloaded. Is the Mac online?"); return; } var l = _items.ToList(); l[_index] = now; _items = l; Show(); Changed?.Invoke(path); }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>
    /// The picture sized for the view mode — the whole picture, filling the window, its width or height, or actual size —
    /// and centred (Fit width starts at the top of a tall picture). Zoom then works on top of this.
    /// </summary>
    void Fit()
    {
        double W = _stage.Bounds.Width, H = _stage.Bounds.Height; if (W < 1 || H < 1 || _natural.Width < 1) return; double dpi = Scaling, k = PhotoFit.BaseScale(_mode, _natural.Width, _natural.Height, W, H, dpi); _minZoom = PhotoFit.MinZoom(_mode, _natural.Width, _natural.Height, W, H, dpi);
        _w = _natural.Width * k; _h = _natural.Height * k; _left = (W - _w) / 2; _topAt = _mode == PhotoViewMode.FitWidth && _h > H ? 0 : (H - _h) / 2; foreach (var i in new[] { _image, _motion }) { i.Width = _w; i.Height = _h; Canvas.SetLeft(i, _left); Canvas.SetTop(i, _topAt); } Place();
    }
    bool Zoomed => Math.Abs(_s - 1) > 0.02;
    /// <summary>The picture is bigger than the window (zoomed in, or Fill / Fit width / 100%): a drag moves it.</summary>
    bool Overflows => _w * _s > _stage.Bounds.Width + 0.5 || _h * _s > _stage.Bounds.Height + 0.5;

    // ───────── view size ─────────

    void CycleMode(int step) { SetMode(PhotoFit.Next(_mode, step)); Toast(PhotoFit.Name(_mode)); }
    void SetMode(PhotoViewMode mode) { if (mode == _mode && !Zoomed) return; ViewMode = mode; ViewModeChanged?.Invoke(_mode); }
    void UpdateModeButton() { _modeBtn.Text = PhotoFit.ShortName(_mode); AutomationProperties.SetName(_modeBtn, "View size: " + PhotoFit.Name(_mode)); _modeBtn.ToolTip = "View size: " + PhotoFit.Name(_mode) + ". Click for the next (V)"; }

    /// <summary>Loads the photo at full size (once) when the view mode or zoom can show it bigger than the window-sized copy.</summary>
    void EnsureFullSize()
    {
        if (_full || Current is not { IsVideo: false, InCloud: false } item || !Ready || _loading is not { } cts) return; _full = true;
        Task.Run(() => Decode(item, 0, cts.Token)).ContinueWith(t => { if (t.Status != TaskStatus.RanToCompletion || t.Result.Picture is not { } big) return; if (cts.IsCancellationRequested || Current?.Path != item.Path) { big.Dispose(); return; } SetSource(big, null); if (_mode == PhotoViewMode.Actual) Fit(); }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public void Go(int delta, bool animate)
    {
        int next = _index + delta; if (_items.Count == 0) return; if (_slideshow_ && SlideShuffle && _items.Count > 2) { if (_order.Count == 0) { _order = new(Enumerable.Range(0, _items.Count).Where(i => i != _index).OrderBy(_ => Random.Shared.Next())); } next = _order.Dequeue(); if (next >= _items.Count) next = 0; }
        if (next < 0 || next >= _items.Count) { if (!_slideshow_) return; next = (next + _items.Count) % _items.Count; }   // slideshows go round
        if (_slideshow_ && SlideFade) { Melt(); _index = next; Anim.Set(_slide, TranslateTransform.XProperty, 0); Show(); return; }
        if (!animate || !Anim.Active || Anim.Reduced) { _index = next; Anim.Set(_slide, TranslateTransform.XProperty, 0); Show(); return; }
        // Slide the photo out, swap, slide the next one in.
        double W = Bounds.Width; Anim.To(_slide, TranslateTransform.XProperty, -Math.Sign(delta) * W, 150, Anim.EaseIn, () => { if (!IsOpen) return; _index = Math.Clamp(next, 0, Math.Max(0, _items.Count - 1)); Show(); Anim.Set(_slide, TranslateTransform.XProperty, Math.Sign(delta) * W * 0.4); Anim.To(_slide, TranslateTransform.XProperty, 0, 240, Anim.Decelerate); });
    }

    Queue<int> _order = new(); RenderTargetBitmap? _melting;
    /// <summary>What is on screen now stays over the next photo and fades away.</summary>
    void Melt()
    {
        if (!Anim.Active || _stage.Bounds.Width < 2) return; double k = Scaling; var b = new RenderTargetBitmap(new PixelSize((int)(_stage.Bounds.Width * k), (int)(_stage.Bounds.Height * k)), new Vector(96 * k, 96 * k)); b.Render(_stage); _before.Source = b; _melting?.Dispose(); _melting = b; _before.IsVisible = true; Anim.Set(_before, OpacityProperty, 1);
        Anim.Fade(_before, 0, 900, () => { if (_melting != b) return; _before.IsVisible = false; _before.Source = null; b.Dispose(); _melting = null; });
    }

    // ───────── zoom and glide ─────────

    /// <summary>A picture bigger than the window can't be dragged off it; one smaller than the window sits in the middle.</summary>
    (double X, double Y) Kept(double s, double x, double y)
    {
        double W = _stage.Bounds.Width, H = _stage.Bounds.Height, w = _w * s, h = _h * s; return (w <= W ? (W - w) / 2 - _left : Math.Clamp(x, W - w - _left, -_left), h <= H ? (H - h) / 2 - _topAt : Math.Clamp(y, H - h - _topAt, -_topAt));
    }
    void Place() { (_x, _y) = Kept(_s, _x, _y); _zoom.Matrix = _zoom2.Matrix = new Matrix(_s, 0, 0, _s, _x, _y); UpdateZoomPill(); }

    /// <summary>Zooms by a factor, keeping what is at <paramref name="at"/> (in the window) where it is.</summary>
    void ZoomAt(double factor, Point at)
    {
        if (_animating) StopZoomMotion(); double s = Math.Clamp(_s * factor, _minZoom, PhotoFit.MaxZoom); if (!double.IsFinite(s)) return; double f = s / _s, px = at.X - _left, py = at.Y - _topAt; _x = px - (px - _x) * f; _y = py - (py - _y) * f; _s = s; Place(); if (_s > 1.6) EnsureFullSize();
    }
    Point Middle => new(_stage.Bounds.Width / 2, _stage.Bounds.Height / 2);

    void DoubleClick(Point p)
    {
        if (Math.Abs(_s - 1) > 0.05) { ResetZoom(true); return; } if (_natural.Width < 1 || Current is { IsVideo: true }) return; AnimateZoom(PhotoFit.DoubleTapZoom(_mode, _natural.Width, _natural.Height, _stage.Bounds.Width, _stage.Bounds.Height, Scaling), p);
    }
    void ResetZoom(bool animate) { if (animate) AnimateZoom(1, null); else { StopZoomMotion(); _s = 1; _x = _y = 0; Fit(); } }

    (double S, double X, double Y) _from, _to; long _animStart, _glideLast; bool _animating, _gliding, _framesOn; Vector _glide;
    void AnimateZoom(double zoom, Point? at)
    {
        StopZoomMotion(); double s = Math.Clamp(zoom, _minZoom, PhotoFit.MaxZoom), x = 0, y = 0; if (at is { } p) { double f = s / _s, px = p.X - _left, py = p.Y - _topAt; x = px - (px - _x) * f; y = py - (py - _y) * f; } (x, y) = Kept(s, x, y);
        if (!Anim.Active) { (_s, _x, _y) = (s, x, y); Place(); if (_s > 1.6) EnsureFullSize(); return; } _from = (_s, _x, _y); _to = (s, x, y); _animStart = Environment.TickCount64; _animating = true; NextTick();
    }
    void StartGlide(Vector v) { if (!Anim.Active || Anim.Reduced || v.Length < 0.25) return; _glide = v; _glideLast = Environment.TickCount64; _gliding = true; NextTick(); }
    void StopZoomMotion() { _animating = _gliding = false; _glide = default; }
    void NextTick() { if (_framesOn || TopLevel.GetTopLevel(this) is not { } t) return; _framesOn = true; t.RequestAnimationFrame(_ => { _framesOn = false; Frame(); if (_animating || _gliding) NextTick(); }); }
    void Frame()
    {
        long now = Environment.TickCount64; if (!IsOpen) { StopZoomMotion(); return; }
        if (_animating) { double t = Math.Min(1, (now - _animStart) / 240.0), k = 1 - Math.Pow(1 - t, 3); double L(double a, double b) => a + (b - a) * k; (_s, _x, _y) = t >= 1 ? _to : (L(_from.S, _to.S), L(_from.X, _to.X), L(_from.Y, _to.Y)); _zoom.Matrix = _zoom2.Matrix = new Matrix(_s, 0, 0, _s, _x, _y); UpdateZoomPill(); if (t >= 1) { _animating = false; Place(); if (_s > 1.6) EnsureFullSize(); } }
        if (_gliding) { double dt = Math.Min(50, now - _glideLast); _glideLast = now; if (dt <= 0) return; double x = _x + _glide.X * dt, y = _y + _glide.Y * dt; _x = x; _y = y; Place(); _glide = new Vector(Math.Abs(_x - x) > 0.01 ? 0 : PhotoFit.Glide(_glide.X, dt), Math.Abs(_y - y) > 0.01 ? 0 : PhotoFit.Glide(_glide.Y, dt)); if (_glide == default) _gliding = false; }   // reaching an edge stops that direction
    }
    void UpdateZoomPill() { bool show = IsOpen && Zoomed && !_editor.IsOpen; _zoomPill.IsVisible = show; if (!show) return; _zoomPill.Text = PhotoFit.ZoomLabel(_s); AutomationProperties.SetName(_zoomPill, "Zoom " + _zoomPill.Text + ". Reset zoom"); _zoomPill.Margin = new Thickness(0, 0, 0, (_barsShown ? _bottom.Bounds.Height : 0) + 10); }

    // ───────── mouse, trackpad and keys ─────────

    Point _drag, _downAt; Vector _speed, _stroke; long _dragAt, _strokeAt; bool _dragging, _click, _turned, _toggled;   // _toggled: the first click of a double click hid or showed the bars, so it is taken back

    void OnDown(object? sender, PointerPressedEventArgs e)
    {
        var pt = e.GetCurrentPoint(_stage); if (pt.Properties.IsRightButtonPressed || pt.Properties.IsLeftButtonPressed && e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; _ = More(at: true); return; } if (!pt.Properties.IsLeftButtonPressed) return; e.Handled = true; Focus();
        if (e.ClickCount == 2) { _click = false; if (_toggled) { _toggled = false; ShowBars(!_barsShown); } DoubleClick(pt.Position); return; } _drag = _downAt = pt.Position; StopZoomMotion(); _speed = default; _dragAt = Environment.TickCount64; if (_slideshow_) { StopSlideshow(); return; }
        _dragging = true; e.Pointer.Capture(_stage); _held = false; if (_motionPath is not null) _hold.Start(); _click = true;   // a click shows or hides the bars when you let go, so holding a Live Photo doesn't
    }
    void OnDrag(object? sender, PointerEventArgs e)
    {
        if (!_dragging) return; var p = e.GetPosition(_stage); if (_hold.IsEnabled && Far(p, _downAt)) _hold.Stop(); long now = Environment.TickCount64; double dt = now - _dragAt; if (dt > 0) { _speed = _speed * 0.4 + (p - _drag) / dt * 0.6; _dragAt = now; } _x += p.X - _drag.X; _y += p.Y - _drag.Y; _drag = p; Place();
    }
    static bool Far(Point a, Point b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) > 10;
    void OnUp(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging) return; _dragging = false; e.Pointer.Capture(null); bool held = _held; EndHold(); if (Overflows && Environment.TickCount64 - _dragAt < 60) StartGlide(_speed);   // a flick of a zoomed picture glides on
        if (_click && !held && !Far(e.GetPosition(_stage), _downAt) && Math.Abs(_s - 1) <= 0.02) { ShowBars(!_barsShown); _toggled = true; } else _toggled = false; _click = false;
    }

    void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        e.Handled = true; if (_editor.IsOpen || Current is null) return; StopZoomMotion(); double dx = e.Delta.X, dy = e.Delta.Y; bool smooth = dx != 0 || PhotoFit.IsSmoothWheel((int)Math.Round(dy * 120));   // a trackpad (or Magic Mouse), not a wheel's notches
        // ⌘ (or Ctrl) + scroll zooms at the pointer, and so does a mouse wheel once zoomed in.
        if ((e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0 || Zoomed && !smooth) { if (Current is { IsVideo: false }) ZoomAt(PhotoFit.WheelZoomFactor((int)Math.Round(dy * 120)), e.GetPosition(_stage)); return; }
        // Two fingers move a picture bigger than the window.
        if (Overflows) { if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && dx == 0) (dx, dy) = (dy, 0); _x += dx * 50; _y += dy * 50; Place(); return; }
        // Otherwise a scroll goes to the next / previous picture: a notch each; a trackpad's small steps add up to one, and one stroke (its steps keep coming) moves one picture.
        if (!smooth) { Go(dy < 0 ? 1 : -1, false); return; } long now = Environment.TickCount64; if (now - _strokeAt > 160) { _stroke = default; _turned = false; } _strokeAt = now; if (_turned) return; _stroke += new Vector(dx, dy); double by = Math.Abs(_stroke.X) >= Math.Abs(_stroke.Y) ? _stroke.X : _stroke.Y; if (Math.Abs(by) < 0.8) return; _turned = true; Go(by < 0 ? 1 : -1, Math.Abs(_stroke.X) >= Math.Abs(_stroke.Y));
    }

    // Live Photos: press and hold to see it move.
    void EndHold() { _hold.Stop(); if (_held) { _held = false; StopMotion(); } }
    void PlayMotion()
    {
        if (_motionPath is not { } video || Current is null) return; StopMotion(); Bitmap? last = null;
        _clip = new MotionClip { Frame = b => { _motion.Source = b; _motion.IsVisible = true; last?.Dispose(); last = b; }, Ended = ok => { StopMotion(); if (!ok) { Toast("Playing the Live Photo in the video player"); PlayVideo(video); } } }; _clip.Play(video, sound: true);
    }
    void StopMotion() { _clip?.Dispose(); _clip = null; _motion.IsVisible = false; var b = _motion.Source as Bitmap; _motion.Source = null; b?.Dispose(); }

    /// <summary>A key while the viewer is open (the window sends them here).</summary>
    public void OnKey(KeyEventArgs e)
    {
        if (!IsOpen) return; if (_editor.IsOpen) { _editor.OnKey(e); return; } bool cmd = e.KeyModifiers.HasFlag(KeyModifiers.Meta), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (e.Source is GlassButton && e.Key is Key.Space or Key.Enter && e.Source is GlassButton) return; if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        if (!_slideshow_ && _video.Key_(e.Key, cmd, shift)) { if (e.Key is Key.Space or Key.K or Key.T) { ShowBars(!_video.Playing); } e.Handled = true; return; }
        if (e.Key == Key.Space && Current is { IsVideo: true, InCloud: false } && !_slideshow_) { StartVideo(); e.Handled = true; return; }
        if (e.Key == Key.Enter && _motionPath is not null) { PlayMotion(); e.Handled = true; return; }
        if (Zoomed && !cmd && e.Key is Key.Left or Key.Right or Key.Up or Key.Down && Zoomed && !cmd) { StopZoomMotion(); _x += e.Key == Key.Left ? 90 : e.Key == Key.Right ? -90 : 0; _y += e.Key == Key.Up ? 90 : e.Key == Key.Down ? -90 : 0; Place(); e.Handled = true; return; }   // zoomed in: the arrows look around the picture
        switch (e.Key)
        {
            case Key.Right or Key.Space or Key.PageDown or Key.Down when !cmd: Go(1, false); break;
            case Key.Left or Key.PageUp or Key.Up when !cmd: Go(-1, false); break;
            case Key.Home: _index = 0; Show(); break;
            case Key.End: _index = _items.Count - 1; Show(); break;
            case Key.Escape: if (_slideshow_) StopSlideshow(); else if (_video.Active) { bool play = _video.Playing; Show(); ShowBars(true); } else Close(); break;
            case Key.OemPlus or Key.Add: ZoomAt(1.25, Middle); break;
            case Key.OemMinus or Key.Subtract: ZoomAt(0.8, Middle); break;
            case Key.D0 or Key.NumPad0: ResetZoom(true); break;
            case Key.R: _ = Rotate(shift ? -1 : 1); break;
            case Key.L when !cmd: _ = Rotate(-1); break;
            case Key.Delete or Key.Back: _ = Delete(); break;
            case Key.F when !cmd: ToggleFav(); break;
            case Key.I: ToggleInfo(); break;
            case >= Key.D1 and <= Key.D5 when !cmd && Current is { } r: Rate?.Invoke(r, e.Key - Key.D0); break;
            case Key.E: Edit(); break;
            case Key.C when cmd && !shift: _ = CopyIt(); break;
            case Key.T when !cmd && Current is not null: EditWords?.Invoke(Current); break;
            case Key.V when !cmd: CycleMode(shift ? -1 : 1); break;
            case Key.S when !cmd: if (_slideshow_) StopSlideshow(); else StartSlideshow(); break;
            case Key.Enter when Current is { IsVideo: true }: if (_video.Active) _video.Toggle(); else StartVideo(); break;
            case Key.C when cmd && shift: case Key.V when cmd && shift: return;
            default: return;
        }
        e.Handled = true;
    }

    // ───────── bars, info, favourite ─────────

    void ShowBars(bool on)
    {
        _barsShown = on; _later.Stop(); _video.ShowBar(on); UpdateZoomPill(); foreach (var b in new[] { _top, _bottom, _live }) { if (b.IsVisible) Anim.Fade(b, on ? 1 : 0, 160); b.IsHitTestVisible = on; } if (!on) _info.IsVisible = false;
    }
    void UpdateFav() { bool fav = Current is { } c && IsFavorite(c.Path); _fav.GlyphText = fav ? "\uEB52" : "\uEB51"; _fav.SetAccent(fav, fav ? new SolidColorBrush(Color.FromRgb(0xFF, 0x37, 0x5F)) : null); AutomationProperties.SetName(_fav, fav ? "Remove from favorites" : "Favorite"); _fav.ToolTip = (fav ? "Remove from favorites" : "Favorite") + " (F)"; }
    void ToggleFav() { if (Current is not { } c) return; ToggleFavorite(c.Path); UpdateFav(); FavoriteChanged?.Invoke(); }
    public void ShowInfo() => ToggleInfo();
    void ToggleInfo() { if (_info.IsVisible) { _info.IsVisible = false; return; } FillInfo(); _info.IsVisible = true; Anim.Set(_info, OpacityProperty, 0); Anim.Fade(_info, 1, 160); }

    void FillInfo()
    {
        if (Current is not { } item) return; var stack = new StackPanel(); var path = item.Path; stack.Children.Add(Ui.Text("Loading details…", 14, Brushes.White)); _info.Child = stack;
        Task.Run(() => item.InCloud ? new(item.Name, item.Folder, item.Bytes, 0, 0, null, null, null, null, null, null, 0) : PhotoLibrary.ReadDetails(path)).ContinueWith(t =>
        {
            if (Current?.Path != path || t.Status != TaskStatus.RanToCompletion) return; var d = t.Result; stack.Children.Clear(); var culture = CultureInfo.CurrentCulture; var when = d.Taken ?? item.Date;
            stack.Children.Add(Ui.Text(when.ToString("D", culture) + "  ·  " + when.ToString("t", culture), 15, Brushes.White, FontWeight.SemiBold, wrap: true)); var (caption, tags) = Words?.Invoke(item) ?? (null, []); if (caption is { Length: > 0 }) { var ca = Ui.Text(caption, 14.5, Brushes.White, wrap: true); ca.Margin = new Thickness(0, 6, 0, 2); stack.Children.Add(ca); }
            var file = Ui.Text(d.Name, 12.5, Faded); file.TextTrimming = TextTrimming.CharacterEllipsis; file.Margin = new Thickness(0, 2, 0, 8); stack.Children.Add(file);
            void Line(string glyph, string text) { var row = new DockPanel { Margin = new Thickness(0, 4) }; var g = Ui.Icon(glyph, 14, Brushes.White); g.Margin = new Thickness(0, 0, 11, 0); DockPanel.SetDock(g, Dock.Left); row.Children.Add(g); row.Children.Add(Ui.Text(text, 13.5, Brushes.White, wrap: true)); stack.Children.Add(row); }
            if (d.Camera is { } cam) Line("\uE722", cam + (d.Lens is { } lens ? "  ·  " + lens : "")); if (d.Exposure is { } ex) Line("sf:camera.aperture", ex);
            if (d.Width > 0) Line(Glyph.Picture, $"{d.Width} × {d.Height}  ·  {d.Width * (long)d.Height / 1_000_000.0:0.#} MP  ·  {PhotoLibrary.Size(d.Bytes)}"); else Line(item.IsVideo ? "\uE714" : Glyph.Document, (d.Seconds > 0 ? PhotoLibrary.Length(d.Seconds) + "  ·  " : "") + PhotoLibrary.Size(d.Bytes)); Line(Glyph.Folder, item.ReadOnly ? "Apple Photos (only shown here, never changed)" : Tilde(d.Folder));
            if (tags.Count > 0) Line("sf:tag", string.Join("  ", tags.Select(t => "#" + t))); if (PhotoIndex.Get(item) is { Seen: true } known) { if (known.Labels.Length > 0) Line("sf:eye", string.Join(", ", known.Labels.Split('|', StringSplitOptions.RemoveEmptyEntries).Take(6))); if (known.Text.Length > 0) { var words = known.Text.ReplaceLineEndings(" "); Line("sf:text.viewfinder", words.Length > 160 ? words[..160] + "…" : words); var take = new GlassButton("\uE8C8", "Copy the text in it", glyphSize: 13) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) }; take.Click += async () => { await Ui.Copy(this, known.Text); Toast("Text copied"); }; stack.Children.Add(take); } }
            if (Rate is not null) { var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-9, 6, 0, 0) }; int has = PhotoShelf.Stars(path); for (int k = 1; k <= 5; k++) { int n = k; var star = new GlassButton(n <= has ? "sf:star.fill" : "sf:star", null, circle: true, glyphSize: 16) { Width = 36, Height = 36, MinWidth = 36, MinHeight = 36 }; star.SetRest(Brushes.Transparent); star.SetForeground(n <= has ? Gold : Brushes.White); var name = n == 1 ? "1 star" : n + " stars"; AutomationProperties.SetName(star, name); star.ToolTip = name + $" ({n})" + (n == has ? ". Click again for none" : ""); star.Click += () => Rate(item, n); row.Children.Add(star); } stack.Children.Add(row); }
            if (EditWords is not null) { var write = new GlassButton("sf:tag", caption is null && tags.Count == 0 ? "Add a caption or tags… (T)" : "Caption and tags… (T)", glyphSize: 13) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) }; write.Click += () => EditWords(item); stack.Children.Add(write); }
            if (d.Lat is { } lat && d.Lon is { } lon) { var map = new GlassButton("\uE707", $"Show in Maps ({lat:0.####}, {lon:0.####})") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) }; map.Click += () => Mac.OpenUrl(string.Create(CultureInfo.InvariantCulture, $"maps://?ll={lat:0.######},{lon:0.######}&q=Photo")); stack.Children.Add(map); }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
    static string Tilde(string p) { var h = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); return p.StartsWith(h + "/") ? "~" + p[h.Length..] : p; }

    // ───────── actions ─────────

    async Task CopyIt() { if (Current is { } c && Copy is { } copy) await copy(c); }

    async Task Rotate(int quarterTurns, bool flip = false)
    {
        if (Current is not { IsVideo: false, InCloud: false } c || _turning) return; _turning = true; var path = c.Path; string? problem = null; bool ok; try { ok = await Task.Run(() => PhotoLibrary.Rotate(path, quarterTurns, flip, out problem)); } finally { _turning = false; }
        if (!ok) { Toast(problem ?? "This picture can't be rotated."); return; } Thumbs.Forget(path); Changed?.Invoke(path); Fresh(path);
    }
    bool _turning;
    /// <summary>The photo's edit was changed from outside: shows it as it is now.</summary>
    public void Look() { if (IsOpen && !_editor.IsOpen) Show(); }
    /// <summary>The file was changed here: looks at it again.</summary>
    void Fresh(string path) { _strip.Forget(path); if (Current?.Path != path) return; if (PhotoLibrary.Item(path) is { } now) { var l = _items.ToList(); l[_index] = now.With(l[_index].Motion); _items = l; } Show(); }

    async Task Delete()
    {
        if (Current is not { } c || DeletePhoto is null) return; StopSlideshow(); if (!await DeletePhoto(c)) return; if (!IsOpen) return; var list = _items.Where(i => i.Path != c.Path).ToList(); int at = _index; _items = list; if (list.Count == 0) { Close(); return; } _index = Math.Min(at, list.Count - 1); Show();
    }

    bool _slideshow_;
    /// <summary>The next step of a running slideshow; a video goes on until its end.</summary>
    void Arm() { _slideshow.Stop(); if (!_slideshow_ || _video.Active) return; _slideshow.Interval = TimeSpan.FromSeconds(Math.Max(2, SlideSeconds)); _slideshow.Start(); }
    public void StartSlideshow()
    {
        if (_items.Count < 2) { Toast("A slideshow needs more than one photo."); return; } if (_slideshow_) return; _slideshow_ = true; _order.Clear(); Mac.StayUp(Mac.Stay.Awake, "Showing a slideshow"); _info.IsVisible = false; ResetZoom(false); Music(true); ShowBars(false); Toast(SlideMusic is not null && MusicOn is null ? "Slideshow, without the music: that file can't be played" : "Slideshow: click or press Esc to stop"); if (Current is { IsVideo: true, InCloud: false } && !_video.Active) StartVideo(MusicOn is null); Arm();
    }
    void Music(bool on)
    {
        if (!on) { if (MusicOn is not null && !Mac.Quiet) Ph.ph_music(null); MusicOn = null; return; } if (SlideMusic is not { } f || !File.Exists(f)) return; if (Mac.Quiet || Ph.ph_music(f) != 0) MusicOn = f;
    }
    public void StopSlideshow() { if (!_slideshow_) return; _slideshow_ = false; Mac.StayUp(Mac.Stay.Nothing, ""); _slideshow.Stop(); Music(false); if (_video.Active) _video.Play(false); ShowBars(true); }
    /// <summary>The heart and stars, after they were changed from outside.</summary>
    public void RefreshMarks() { if (!IsOpen) return; UpdateFav(); RefreshInfo(); }
    /// <summary>The photo has another name now (renamed in Finder): it stays open as it is.</summary>
    public void Renamed(PhotoItem now) { if (Current is null) return; var l = _items.ToList(); l[_index] = now; _items = l; if (_editedPath is not null) _editedPath = now.Path; if (_slideshow_) return; if (_video.Active || _moving is not null) { ShowCounter(); return; } Show(); }
    /// <summary>Opens the editor, or its drawing part.</summary>
    public void EditNow(bool draw) { Edit(); if (draw && _editor.IsOpen) _editor.Draw(); }
    /// <summary>A quarter turn to the right (1) or left (−1), or mirrored (0).</summary>
    public Task Turn(int turns) { if (Current is { IsVideo: true }) Toast("Videos can't be rotated."); return Rotate(turns, turns == 0); }
    /// <summary>Shows the words again after they were changed.</summary>
    public void RefreshInfo() { if (_info.IsVisible) FillInfo(); }

    async Task More(bool at = false)
    {
        if (Current is not { } c || ShowMenu is null) return; var path = c.Path; Control where = at ? _pointer : _more; var m = new List<MenuItemSpec>(); void Add(string g, string t, Action a, string? hint = null) => m.Add(new(g, t, a, Hint: hint));
        if (!c.IsVideo && !c.InCloud)
        {
            bool edited = false, saved = false; await Task.Run(() => { edited = PhotoEditIo.HasRecipe(path); saved = PhotoEditIo.HasOriginal(path); }); if (PhotosApp.Has("ai")) Add(Glyph.Smart, "Ask Arctolite AI about this photo", () => ArctoliteApps.Open("ai", path));
            Add("sf:slider.horizontal.3", "Edit", Edit, "E"); Add("sf:pencil.tip.crop.circle", "Draw and write on it…", () => EditNow(true)); if (edited) Add("\uE777", "Remove edits", () => { PhotoEditIo.DeleteRecipe(path); Thumbs.Forget(path); Changed?.Invoke(path); Show(); Toast("Edits removed"); }); if (saved) Add("\uE777", "Revert to original", () => _ = Revert(path)); if (EditActions is { } ea) m.AddRange(ea(c));
            if (_motionPath is not null) Add("sf:livephoto", "Play Live Photo", PlayMotion, "↩"); Add("\uE768", "Slideshow", StartSlideshow, "S"); Add("\uE9A6", "View size: " + PhotoFit.ShortName(_mode) + "…", () => ShowMenu(PhotoFit.Order.Select(x => new MenuItemSpec(x == _mode ? Glyph.Check : "", PhotoFit.Name(x), () => SetMode(x))).ToList(), where), "V"); if (CompareWith is not null) Add("sf:rectangle.split.2x1", "Compare with…", () => CompareWith(c));
            Add("-", "-", () => { }); Add("sf:rotate.right", "Rotate right", () => _ = Rotate(1), "R"); Add("sf:rotate.left", "Rotate left", () => _ = Rotate(-1), "L"); Add("sf:arrow.left.and.right.righttriangle.left.righttriangle.right", "Flip", () => _ = Rotate(0, true)); Add("\uE792", "Save a copy as…", () => SaveAs(where)); Add("sf:menubar.dock.rectangle", "Set as desktop picture", () => _ = Wallpaper(path)); Add("-", "-", () => { });
        }
        if (c.IsVideo && !c.InCloud) { Add(_video.Playing ? "\uE769" : "\uE768", _video.Playing ? "Pause" : "Play", () => { if (_video.Active) _video.Toggle(); else StartVideo(); }, "Space"); Add("sf:scissors", "Trim…", async () => { if (!_video.Active) _video.Open(path, Longest(), 1, play: false); _playVideo.IsVisible = false; for (int i = 0; i < 100 && !_video.Ready; i++) await Task.Delay(40); ShowBars(true); _video.Trim(true); }, "T"); Add("sf:play.rectangle.on.rectangle", "Open in the video player", () => PlayVideo(path)); Add("\uE768", "Slideshow", StartSlideshow, "S"); Add("-", "-", () => { }); }
        Add(_stripOn ? Glyph.Check : "", "Small pictures under the photo", () => { StripOn = !_stripOn; StripChanged?.Invoke(_stripOn); });
        if (FileActions is { } f) m.AddRange(f(c, where)); ShowMenu(m, where);
    }
    /// <summary>Stands for "at the pointer" in <see cref="ShowMenu"/>.</summary>
    readonly Control _pointer = new();

    async Task Wallpaper(string path) => Toast(await Task.Run(() => PhotoLibrary.SetWallpaper(path)) ? "Desktop picture set" : "Couldn't set the desktop picture");
    void Edit() { if (Current is not { IsVideo: false, InCloud: false } c || !Ready) return; if (_moving is not null) { Toast("Moving pictures can't be edited."); return; } StopSlideshow(); StopMotion(); _info.IsVisible = false; _editor.Open(c.Path); _zoomPill.IsVisible = false; }
    async Task Revert(string path)
    {
        if (Confirm is not null && !await Confirm("Revert to the original?", "The saved edits are taken out of the picture.", "Revert")) return; bool ok = await Task.Run(() => PhotoEditIo.RevertToOriginal(path)); Toast(ok ? "Back to the original" : "Couldn't put the original back."); if (!ok) return; Thumbs.Forget(path); Changed?.Invoke(path); Fresh(path);
    }
    void SaveAs(Control where)
    {
        if (Current is not { } c || ShowMenu is null) return; ShowMenu(PhotoLibrary.SaveFormats.Select(f => new MenuItemSpec(Glyph.Picture, $"{f.name} ({f.ext})", async () => { Toast("Saving…"); var dest = await Task.Run(() => PhotoLibrary.SaveAs(c.Path, f.ext)); Toast(dest is null ? "Couldn't save that format." : "Saved " + Path.GetFileName(dest)); if (dest is not null) Changed?.Invoke(dest); })).ToList(), where);
    }
}
