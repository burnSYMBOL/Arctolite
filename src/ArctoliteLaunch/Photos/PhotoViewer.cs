using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Photos;
using Arctolite.Services;

namespace Arctolite.UI.Photos;

/// <summary>
/// The full-screen photo viewer, iPhone style: pinch, double-tap or Ctrl+scroll to zoom, drag around (it glides), swipe sideways for the
/// next photo, swipe down to close. Tap to hide or show the bars. Big buttons at the bottom: share (copy),
/// favourite, info, rotate and delete. Animated GIFs play; videos open in the player.
/// </summary>
public sealed class PhotoViewer : Grid
{
    readonly Canvas _stage = new() { ClipToBounds = true, Background = Brushes.Black };
    readonly Image _image = new() { Stretch = Stretch.Fill };
    /// <summary>A Live Photo's motion, over the picture while you hold it.</summary>
    readonly MediaElement _motion = new() { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Stretch = Stretch.Fill, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    readonly Border _live;
    readonly DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(280) };
    string? _motionPath;
    bool _held, _holdFired, _motionOnce, _mouseTap;
    Point _downAt;
    readonly MatrixTransform _zoom = new();
    readonly TranslateTransform _slide = new();
    readonly Border _top, _bottom, _info;
    readonly TextBlock _title, _subtitle, _counter;
    readonly GlassButton _fav, _playVideo, _modeBtn, _zoomPill;
    PhotoViewMode _mode = PhotoViewMode.Fit;
    /// <summary>How far a pinch may zoom out from the mode's size (below 1 in Fill, Fit width…: back to the whole photo).</summary>
    double _minZoom = 1;
    readonly DispatcherTimer _gif = new(), _slideshow = new();
    IReadOnlyList<PhotoItem> _items = Array.Empty<PhotoItem>();
    int _index;
    Size _natural;
    bool _full, _barsShown = true;
    List<BitmapSource>? _frames;
    List<int>? _delays;
    int _frame;
    CancellationTokenSource? _loading;
    readonly PhotoEditor _editor = new();
    /// <summary>Asks before something (title, message, the OK button's text).</summary>
    public Func<string, string, string, Task<bool>>? ConfirmAction { get; set; }

    public Func<string, bool> IsFavorite { get; set; } = _ => false;
    public Action<string> ToggleFavorite { get; set; } = _ => { };
    /// <summary>Opens a video (Arctolite Player when it's built in).</summary>
    public Action<string> PlayVideo { get; set; } = p => FileOps.Open(p, out _);
    public Action<string> Toast { get; set; } = _ => { };
    public Func<IReadOnlyList<(string glyph, string text, Action act)>, FrameworkElement, Task>? ShowMenu { get; set; }
    public Func<string, string, Task<bool>>? Confirm { get; set; }
    public int SlideSeconds { get; set; } = 4;
    /// <summary>The user picked another view size (save it).</summary>
    public event Action<PhotoViewMode>? ViewModeChanged;

    /// <summary>How photos are sized: fit, fill the screen, fit width or height, or actual size. Slideshows use it too.</summary>
    public PhotoViewMode ViewMode
    {
        get => _mode;
        set
        {
            _mode = PhotoFit.Normalize(value);
            UpdateModeButton();
            if (IsOpen) { StopZoomMotion(); _zoom.Matrix = Matrix.Identity; Fit(); EnsureFullSize(); }
        }
    }
    /// <summary>"Compare with…": the library lets you pick a second photo to see side by side.</summary>
    public Action<PhotoItem>? CompareWith { get; set; }
    public bool IsOpen => Visibility == Visibility.Visible;
    public PhotoItem? Current => _index >= 0 && _index < _items.Count ? _items[_index] : null;
    /// <summary>Closed (the library may want to scroll to the photo that was showing).</summary>
    public event Action<int>? Closed;
    /// <summary>A photo was deleted or changed (rotated, saved as): the library should reload.</summary>
    public event Action? Changed;
    /// <summary>A heart was added or removed (the library only redraws its badges).</summary>
    public event Action? FavoriteChanged;

    /// <summary>The window is closing: stop the timers and loading.</summary>
    public void Shutdown()
    {
        _slideshow.Stop();
        _gif.Stop();
        _loading?.Cancel();
        _frames = null;
        _image.Source = null;
        StopMotion();
    }

    public PhotoViewer()
    {
        Visibility = Visibility.Collapsed;
        Background = Brushes.Black;
        Focusable = true;
        Loaded += (_, _) => { if (Window.GetWindow(this) is { } w) Arctolite.UI.Apps.AppCommands.Register(w, "photos", (Core.Apps.Edges.AppCommandIds.PhotoNext, () => { if (IsVisible) Go(1, true); }), (Core.Apps.Edges.AppCommandIds.PhotoPrevious, () => { if (IsVisible) Go(-1, true); })); }; // edge swipes
        Stylus.SetIsPressAndHoldEnabled(this, false);
        _image.RenderTransform = _zoom;
        _stage.RenderTransform = _slide;
        _stage.Children.Add(_image);
        _motion.RenderTransform = _zoom;
        _stage.Children.Add(_motion);
        _stage.IsManipulationEnabled = true;
        Children.Add(_stage);

        _playVideo = Big("", "Play video", () => { if (Current is { IsVideo: true } v) PlayVideo(v.Path); }, 110, accent: true);
        _playVideo.HorizontalAlignment = HorizontalAlignment.Center;
        _playVideo.VerticalAlignment = VerticalAlignment.Center;
        _playVideo.Visibility = Visibility.Collapsed;
        Children.Add(_playVideo);

        // Top: back, date and time, counter.
        _title = Ui.Text("", 18, Brushes.White, FontWeights.SemiBold);
        _subtitle = Ui.Text("", 13, new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)));
        _counter = Ui.Text("", 13, new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)));
        _counter.VerticalAlignment = VerticalAlignment.Center;
        var titles = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _title.HorizontalAlignment = _subtitle.HorizontalAlignment = HorizontalAlignment.Center;
        titles.Children.Add(_title);
        titles.Children.Add(_subtitle);
        var back = Big(Glyph.ChevronLeft, "Back to the library", Close, 52);
        var more = Big(Glyph.More, "More", () => _ = More(), 52);
        // View size (Fit / Fill / Width / Height / 100%): a tap goes to the next one; also in More and the V key.
        _modeBtn = new GlassButton("\uE9A6", "Fit", glyphSize: 17) { Height = 52, MinHeight = 52, MinWidth = 52, Margin = new Thickness(10, 0, 0, 0), CornerRadius = new CornerRadius(26) };
        _modeBtn.Click += () => CycleMode(1);
        DockPanel.SetDock(_modeBtn, Dock.Right);
        // Top right: a big glass × that closes Arctolite Photos straight from a picture.
        // Top right: full screen, minimize, maximize and close (the window puts its buttons here).
        _winSlot.Margin = new Thickness(10, 0, 0, 0);
        more.Margin = new Thickness(10, 0, 0, 0);
        var topRow = new DockPanel();
        DockPanel.SetDock(back, Dock.Left);
        DockPanel.SetDock(_winSlot, Dock.Right);
        DockPanel.SetDock(more, Dock.Right);
        topRow.Children.Add(back);
        topRow.Children.Add(_winSlot);
        topRow.Children.Add(more);
        topRow.Children.Add(_modeBtn);
        _counter.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(_counter, Dock.Right);
        topRow.Children.Add(_counter);
        topRow.Children.Add(titles);
        _top = new Border { Child = topRow, Padding = new Thickness(18, 14, 18, 30), VerticalAlignment = VerticalAlignment.Top, Background = new LinearGradientBrush(Color.FromArgb(0xB0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90) };
        Children.Add(_top);

        // Bottom: the big iPhone-style toolbar.
        var bar = new Grid();
        for (int i = 0; i < 6; i++) bar.ColumnDefinitions.Add(new ColumnDefinition());
        void Add(int col, GlassButton b) { b.HorizontalAlignment = HorizontalAlignment.Center; Grid.SetColumn(b, col); bar.Children.Add(b); }
        Add(0, Big("", "Copy the picture", CopyImage));
        _fav = Big("", "Favorite", ToggleFav);
        Add(1, _fav);
        Add(2, Big(Glyph.Info, "Info", ToggleInfo));
        Add(3, Big(Glyph.Edit, "Edit (crop, light, colour) — E", Edit));
        Add(4, Big("", "Rotate", () => _ = Rotate(1)));
        Add(5, Big(Glyph.Delete, "Delete", () => _ = Delete()));
        _bottom = new Border { Child = bar, Padding = new Thickness(18, 34, 18, 22), VerticalAlignment = VerticalAlignment.Bottom, Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xB0, 0, 0, 0), 90) };
        Children.Add(_bottom);

        // Zoom indicator: shows how far in you are while zoomed; tap it to go back to the whole photo.
        _zoomPill = new GlassButton("\uE71F", "1×", glyphSize: 14)
        {
            MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = Visibility.Collapsed, Padding = new Thickness(14, 0, 16, 0),
        };
        _zoomPill.SetRest(new SolidColorBrush(Color.FromArgb(0xA0, 0x10, 0x10, 0x12)));
        _zoomPill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        _zoomPill.SetForeground(Brushes.White);
        _zoomPill.ToolTip = "Reset zoom (0)";
        AutomationProperties.SetName(_zoomPill, "Reset zoom");
        _zoomPill.Click += () => ResetZoom(animate: true);
        Children.Add(_zoomPill);

        // Info card (slides up over the photo).
        _info = new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Width = 520, Margin = new Thickness(0, 0, 0, 120),
            CornerRadius = new CornerRadius(26), Padding = new Thickness(22, 18, 22, 18), Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1C, 0x1C, 0x1E)),
            BorderBrush = LiquidBrushes.Rim, BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
        };
        Children.Add(_info);

        // "LIVE" in the top left (like the iPhone): press and hold the photo, or tap this, to see it move.
        var liveRow = new StackPanel { Orientation = Orientation.Horizontal };
        liveRow.Children.Add(new TextBlock { FontFamily = Theme.IconFont, Text = "\uE7C8", FontSize = 13, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        liveRow.Children.Add(new TextBlock { Text = "LIVE", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, FontFamily = Theme.UiFont, VerticalAlignment = VerticalAlignment.Center });
        _live = new Border
        {
            Child = liveRow, Padding = new Thickness(12, 0, 14, 0), MinHeight = 44, CornerRadius = new CornerRadius(22), Cursor = Cursors.Hand,
            Background = new SolidColorBrush(Color.FromArgb(0x80, 0x1C, 0x1C, 0x1E)), BorderBrush = LiquidBrushes.Rim, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(22, 100, 0, 0), Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(_live, "Live Photo: play its motion");
        _live.MouseLeftButtonUp += (_, e) => { e.Handled = true; PlayMotion(once: true); };
        _live.TouchUp += (_, e) => { e.Handled = true; PlayMotion(once: true); };
        Children.Add(_live);
        _motion.MediaEnded += (_, _) => StopMotion();
        _motion.MediaFailed += (_, _) =>
        {
            // Windows couldn't play it (an iPhone's HEVC video without the HEVC extension): the player can.
            var p = _motionPath;
            StopMotion();
            if (p is not null) { Toast("Playing the Live Photo in the video player"); PlayVideo(p); }
        };
        _hold.Tick += (_, _) => { _hold.Stop(); if (_motionPath is not null) { _held = _holdFired = true; PlayMotion(once: false); } };
        _stage.PreviewTouchDown += (_, _) => StartHold();
        _stage.PreviewTouchUp += (_, _) => EndHold();

        _stage.ManipulationStarting += (_, e) => { e.ManipulationContainer = this; e.Mode = ManipulationModes.All; StopZoomMotion(); _releaseVelocity = null; };
        _stage.ManipulationInertiaStarting += OnInertiaStarting;
        _stage.ManipulationDelta += OnManipulation;
        _stage.ManipulationCompleted += OnManipulationDone;
        _stage.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2 && !Ui.FromTouch(e)) { e.Handled = true; DoubleTap(e.GetPosition(this)); } };
        _stage.MouseLeftButtonDown += OnMouseDown;
        _stage.MouseMove += OnMouseDrag;
        _stage.MouseLeftButtonUp += OnMouseUp;
        _stage.MouseWheel += OnWheel;
        _stage.SizeChanged += (_, _) => Fit();
        // The editor, over everything else.
        Children.Add(_editor);
        _editor.Toast = m => Toast(m);
        _editor.Confirm = (t, m, ok) => ConfirmAction?.Invoke(t, m, ok) ?? Task.FromResult(true);
        _editor.Finished += written =>
        {
            if (Current is { } cur) PhotoGrid.Forget(cur.Path);
            if (written is not null) Changed?.Invoke();
            Show();
            Focus();
        };
        PreviewKeyDown += OnKey;
        _gif.Tick += (_, _) => NextGifFrame();
        _slideshow.Tick += (_, _) => Go(1, animate: true);
        UpdateModeButton();
        // 3.17: GIF frames and zoom/glide frames stop while nobody can see the viewer (and when it unloads).
        Seen.PresenceTimers.Pause(_gif, this, stillWanted: () => _frames is { Count: > 1 }); // only while a GIF still shows
        _seen = Seen.PresenceWatch.Attach(this, seen =>
        {
            if (!_framesOn) return;
            if (seen) { _glideLast = DateTime.UtcNow; CompositionTarget.Rendering += OnFrame; }
            else CompositionTarget.Rendering -= OnFrame;
        });
    }

    readonly Seen.PresenceWatch _seen;

    static GlassButton Big(string glyph, string name, Action act, double size = 60, bool accent = false)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.36, accent: accent) { Width = size, Height = size, MinWidth = size, MinHeight = size };
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    // ───────── open, show, navigate ─────────

    public void Open(IReadOnlyList<PhotoItem> items, int index)
    {
        _items = items;
        _index = Math.Clamp(index, 0, Math.Max(0, items.Count - 1));
        Visibility = Visibility.Visible;
        Anim.Set(this, OpacityProperty, 0);
        Anim.Fade(this, 1, 180);
        ShowBars(true);
        Show();
        Focus();
    }

    /// <summary>The × in the top right: closes the whole Arctolite Photos window.</summary>
    public Action? CloseApp { get; set; }
    readonly Border _winSlot = new() { VerticalAlignment = VerticalAlignment.Center };
    /// <summary>The window's buttons (full screen, minimize, maximize, close), shown in the viewer's top right.</summary>
    public FrameworkElement? WindowControls { set => _winSlot.Child = value; }

    public void Close()
    {
        if (!IsOpen) return;
        StopSlideshow();
        StopZoomMotion();
        _zoomPill.Visibility = Visibility.Collapsed;
        _gif.Stop();
        _loading?.Cancel();
        StopMotion();
        _info.Visibility = Visibility.Collapsed;
        Anim.Fade(this, 0, 160, () => { Visibility = Visibility.Collapsed; _image.Source = null; _frames = null; });
        Closed?.Invoke(_index);
    }

    void Show()
    {
        _gif.Stop();
        _frames = null;
        _loading?.Cancel();
        var cts = _loading = new CancellationTokenSource();
        var item = Current;
        if (item is null) { Close(); return; }
        // Any size but Fit can show the picture bigger than the screen-sized copy: load it at full size.
        _full = _mode != PhotoViewMode.Fit && !item.IsVideo;
        _title.Text = item.Date.ToString("D", CultureInfo.CurrentCulture);
        _subtitle.Text = item.Date.ToString("t", CultureInfo.CurrentCulture) + "  ·  " + System.IO.Path.GetFileName(item.Path);
        _counter.Text = _items.Count > 1 ? $"{_index + 1} of {_items.Count}" : "";
        UpdateFav();
        if (_info.Visibility == Visibility.Visible) FillInfo();
        _playVideo.Visibility = item.IsVideo ? Visibility.Visible : Visibility.Collapsed;
        StopMotion();
        _motionPath = null;
        _live.Visibility = Visibility.Collapsed;
        if (!item.IsVideo && (item.Motion is not null || MotionPhoto.CanHaveMotion(item.Path)))
        {
            // A Live Photo: its paired video, or the one inside the file (copied out once, in the background).
            var still = item.Path;
            Task.Run(() => item.Motion ?? MotionPhoto.VideoFor(still)).ContinueWith(t =>
            {
                if (t.Status != TaskStatus.RanToCompletion || t.Result is not { } video || Current?.Path != still) return;
                _motionPath = video;
                _live.Visibility = Visibility.Visible;
                _live.Opacity = _barsShown ? 1 : 0;
                _live.IsHitTestVisible = _barsShown;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        // Something right away (the library's thumbnail), then the real picture.
        _editedPath = null;
        var quick = PhotoGrid.Cached(item.Path);
        SetImage(quick, resetZoom: true);
        AutomationProperties.SetName(this, (item.IsVideo ? "Video: " : "Photo: ") + _title.Text);
        var path = item.Path;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double longest = Math.Max(ActualWidth, ActualHeight);
        if (longest < 10) longest = Math.Max(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight); // just opened: not laid out yet
        int px = (int)(longest * dpi * 1.1);
        int loadPx = _full ? 0 : px;
        Task.Run(() =>
        {
            if (cts.IsCancellationRequested) return (null, null);
            if (item.IsVideo) return ((BitmapSource?)Platform.Shell.GetImage(path, Math.Max(512, px), iconOnly: false), null);
            if (PhotoLibrary.IsAnimatedGif(path) && PhotoLibrary.GifFrames(path) is { } gif) return ((BitmapSource?)gif.frames[0], gif);
            if (PhotoLibrary.IsWebP(path) && WebPFrames.Read(path) is { } anim) return ((BitmapSource?)anim.frames[0], anim);
            var still = PhotoLibrary.Load(path, loadPx);
            // A kept edit (the sidecar recipe) is shown; the file itself is untouched.
            if (still is not null && PhotoEditIo.LoadRecipe(path) is { IsIdentity: false } recipe)
            {
                try { still = PhotoEditIo.Apply(still, recipe, cts.Token); _editedPath = path; } catch (OperationCanceledException) { }
            }
            return (still, ((List<BitmapSource>, List<int>)?)null);
        }, cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || t.Status != TaskStatus.RanToCompletion) return;
            var (img, gif) = t.Result;
            if (_editedPath == path && !_subtitle.Text.EndsWith("Edited", StringComparison.Ordinal)) _subtitle.Text += "  ·  Edited";
            if (img is null) { if (quick is null) Toast("This picture couldn't be opened."); return; }
            SetImage(img, resetZoom: quick is null);
            if (gif is { } g) { _frames = g.Item1; _delays = g.Item2; _frame = 0; _gif.Interval = TimeSpan.FromMilliseconds(_delays[0]); _gif.Start(); }
        }, TaskScheduler.FromCurrentSynchronizationContext());
        // Load the neighbours' thumbnails in the background so swiping feels instant.
        foreach (var n in new[] { _index - 1, _index + 1 })
            if (n >= 0 && n < _items.Count && PhotoGrid.Cached(_items[n].Path) is null)
            {
                var np = _items[n].Path;
                _ = PhotoLibrary.ThumbnailAsync(np, 512, () => true).ContinueWith(t => { if (t.Result is { } b) PhotoGrid.Remember(np, b); }, TaskScheduler.FromCurrentSynchronizationContext());
            }
    }

    /// <summary>The photo showing has a kept edit (set in the background when it's loaded).</summary>
    volatile string? _editedPath;

    void SetImage(BitmapSource? img, bool resetZoom)
    {
        _image.Source = img;
        if (img is null) return;
        _natural = new Size(img.PixelWidth, img.PixelHeight);
        if (resetZoom) { StopZoomMotion(); _zoom.Matrix = Matrix.Identity; }
        Fit();
    }

    void NextGifFrame()
    {
        if (_frames is null || _delays is null || _frames.Count == 0) { _gif.Stop(); return; }
        _frame = (_frame + 1) % _frames.Count;
        _image.Source = _frames[_frame];
        _gif.Interval = TimeSpan.FromMilliseconds(_delays[_frame]);
    }

    /// <summary>
    /// The picture sized for the view mode — the whole picture, filling the screen, the screen's width or height, or
    /// actual size — and centred (Fit width starts at the top of a tall picture). Zoom then works on top of this.
    /// </summary>
    void Fit()
    {
        double W = _stage.ActualWidth, H = _stage.ActualHeight;
        if (W < 1 || H < 1 || _natural.Width < 1) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double k = PhotoFit.BaseScale(_mode, _natural.Width, _natural.Height, W, H, dpi);
        _minZoom = PhotoFit.MinZoom(_mode, _natural.Width, _natural.Height, W, H, dpi);
        double w = _natural.Width * k, h = _natural.Height * k;
        double left = (W - w) / 2, top = _mode == PhotoViewMode.FitWidth && h > H ? 0 : (H - h) / 2;
        _image.Width = w; _image.Height = h;
        Canvas.SetLeft(_image, left);
        Canvas.SetTop(_image, top);
        _motion.Width = w; _motion.Height = h;
        Canvas.SetLeft(_motion, left);
        Canvas.SetTop(_motion, top);
        Clamp();
    }

    double Scale => _zoom.Matrix.M11;
    /// <summary>Pinched in or out from the view mode's size.</summary>
    bool Zoomed => Math.Abs(Scale - 1) > 0.02;
    /// <summary>The picture is bigger than the screen (zoomed in, or Fill / Fit width / 100%): a drag moves it.</summary>
    bool Overflows => OverflowsAt(Scale);
    bool OverflowsAt(double scale) => _image.Width * scale > _stage.ActualWidth + 0.5 || _image.Height * scale > _stage.ActualHeight + 0.5;

    // ───────── view size ─────────

    void CycleMode(int step)
    {
        SetMode(PhotoFit.Next(_mode, step));
        Toast(PhotoFit.Name(_mode));
    }

    void SetMode(PhotoViewMode mode)
    {
        if (mode == _mode && !Zoomed) return;
        ViewMode = mode;
        ViewModeChanged?.Invoke(_mode);
    }

    void UpdateModeButton()
    {
        _modeBtn.Text = PhotoFit.ShortName(_mode);
        AutomationProperties.SetName(_modeBtn, "View size: " + PhotoFit.Name(_mode) + " (V for the next)");
        _modeBtn.ToolTip = "View size: " + PhotoFit.Name(_mode) + " — tap for the next (V)";
    }

    async Task ChooseMode()
    {
        if (ShowMenu is null) return;
        var items = PhotoFit.Order.Select(m => (m == _mode ? Glyph.Check : "", PhotoFit.Name(m), (Action)(() => SetMode(m)))).ToList();
        await ShowMenu(items, _top);
    }

    /// <summary>Loads the photo at full size (once) when the view mode or zoom can show it bigger than the screen-sized copy.</summary>
    void EnsureFullSize()
    {
        if (_full || Current is not { IsVideo: false } item || _frames is not null) return;
        _full = true;
        var path = item.Path;
        Task.Run(() =>
        {
            var big = PhotoLibrary.Load(path, 0);
            if (big is not null && PhotoEditIo.LoadRecipe(path) is { IsIdentity: false } recipe) big = PhotoEditIo.Apply(big, recipe);
            return big;
        }).ContinueWith(t =>
        {
            if (t.Status != TaskStatus.RanToCompletion || t.Result is not { } big || Current?.Path != path) return;
            _image.Source = big;
            _natural = new Size(big.PixelWidth, big.PixelHeight);
            // Every mode but actual size takes its on-screen size from the screen, not the pixels; 100% needs the real pixels.
            if (_mode == PhotoViewMode.Actual) Fit();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void Go(int delta, bool animate)
    {
        int next = _index + delta;
        if (next < 0 || next >= _items.Count)
        {
            if (_slideshow.IsEnabled) next = (next + _items.Count) % _items.Count; // slideshows go round
            else { Anim.To(_slide, TranslateTransform.XProperty, 0, 220, Anim.Spring); return; }
        }
        if (!animate || !Anim.Active)
        {
            _index = next;
            Anim.Set(_slide, TranslateTransform.XProperty, 0);
            Show();
            return;
        }
        // Slide the photo out, swap, slide the next one in.
        double W = ActualWidth;
        Anim.To(_slide, TranslateTransform.XProperty, -Math.Sign(delta) * W, 160, Anim.EaseIn, () =>
        {
            _index = next;
            Show();
            Anim.Set(_slide, TranslateTransform.XProperty, Math.Sign(delta) * W * 0.4);
            Anim.To(_slide, TranslateTransform.XProperty, 0, 260, Anim.Spring);
        });
    }

    // ───────── touch: pinch, pan, swipe ─────────

    Vector _swipe;
    bool _pinched;
    DateTime _lastTap;
    Point _lastTapAt;

    void OnManipulation(object? sender, ManipulationDeltaEventArgs e)
    {
        e.Handled = true;
        var d = e.DeltaManipulation;
        if (e.IsInertial)
        {
            // After the fingers lift only a zoomed (or bigger than the screen) picture glides on; a swipe or a pinch
            // that ended at the whole photo finishes at once (next / previous / close is decided by the release speed).
            if (_held || _pinched && !Zoomed || _swipe != default || !Zoomed && !Overflows) { e.Complete(); return; }
            var mi = _zoom.Matrix;
            mi.Translate(d.Translation.X, d.Translation.Y);
            _zoom.Matrix = mi;
            Clamp();
            return;
        }
        double s = (d.Scale.X + d.Scale.Y) / 2;
        var origin = e.ManipulationOrigin;
        if (_hold.IsEnabled && (e.CumulativeManipulation.Translation.Length > 10 || Math.Abs(e.CumulativeManipulation.Scale.X - 1) > 0.03)) _hold.Stop();
        if (_held) return; // holding a Live Photo: the finger isn't moving the picture
        if (double.IsFinite(s) && Math.Abs(s - 1) > 0.001)
        {
            if (!_pinched) { _pinched = true; _swipe = default; Anim.Set(_slide, TranslateTransform.XProperty, 0); Anim.Set(_slide, TranslateTransform.YProperty, 0); Opacity = 1; }
            ZoomAt(s, TranslatePoint(origin, _image));
        }
        bool zoomed = Zoomed;
        if (zoomed || (!_pinched && Overflows))
        {
            double dx = d.Translation.X, dy = d.Translation.Y;
            // Bigger than the screen at the mode's own size (Fill, Fit width, 100%): the finger moves the picture,
            // and once it reaches an edge the rest of the drag is a swipe (like the iPhone). A swipe already under
            // way unwinds first when the finger turns back.
            bool edgeSwipes = !zoomed && !_pinched;
            if (edgeSwipes) { (dx, _swipe.X) = Unwind(dx, _swipe.X); (dy, _swipe.Y) = Unwind(dy, _swipe.Y); }
            var before = _zoom.Matrix;
            var m = before;
            m.Translate(dx, dy);
            _zoom.Matrix = m;
            Clamp();
            if (edgeSwipes)
            {
                var after = _zoom.Matrix;
                _swipe.X += dx - (after.OffsetX - before.OffsetX);
                _swipe.Y += dy - (after.OffsetY - before.OffsetY);
                ShowSwipe();
            }
        }
        else if (!_pinched)
        {
            // Not zoomed: the finger moves the photo for a swipe (sideways = next / previous, down = close).
            _swipe += d.Translation;
            ShowSwipe();
        }
    }

    /// <summary>The fingers lifted: a zoomed picture glides on and slows down; anything else stops (see the delta).</summary>
    void OnInertiaStarting(object? sender, ManipulationInertiaStartingEventArgs e)
    {
        _releaseVelocity = e.InitialVelocities.LinearVelocity;
        if (Zoomed || Overflows && _swipe == default && !_pinched)
            e.TranslationBehavior.DesiredDeceleration = 0.0025; // device-independent units per ms²
        e.Handled = true;
    }

    /// <summary>How fast the finger was moving when it lifted (units per ms), for the swipe.</summary>
    Vector? _releaseVelocity;

    void ShowSwipe()
    {
        if (Math.Abs(_swipe.X) >= Math.Abs(_swipe.Y)) Anim.Set(_slide, TranslateTransform.XProperty, _swipe.X);
        else if (_swipe.Y > 0) { Anim.Set(_slide, TranslateTransform.YProperty, _swipe.Y); Opacity = Math.Max(0.4, 1 - _swipe.Y / 600); }
    }

    /// <summary>A move against a swipe in progress takes the swipe back first; what's left over moves the picture.</summary>
    static (double rest, double swipe) Unwind(double move, double swipe)
    {
        if (swipe == 0 || move == 0 || Math.Sign(move) == Math.Sign(swipe)) return (move, swipe);
        if (Math.Abs(move) <= Math.Abs(swipe)) return (0, swipe + move);
        return (move + swipe, 0);
    }

    void OnManipulationDone(object? sender, ManipulationCompletedEventArgs e)
    {
        var total = e.TotalManipulation;
        if (_held || _holdFired)
        {
            _holdFired = false;
            // The end of a press and hold on a Live Photo: back to the still picture.
            EndHold();
            _swipe = default;
            Anim.Set(_slide, TranslateTransform.XProperty, 0);
            Anim.Set(_slide, TranslateTransform.YProperty, 0);
            return;
        }
        _hold.Stop();
        bool tap = total.Translation.Length < 10 && Math.Abs(total.Scale.X - 1) < 0.03;
        var sw = _swipe;
        _swipe = default;
        if (tap)
        {
            var p = e.ManipulationOrigin;
            if ((DateTime.UtcNow - _lastTap).TotalMilliseconds < 320 && (p - _lastTapAt).Length < 60) { _lastTap = default; DoubleTap(p); }
            else if (_slideshow.IsEnabled) StopSlideshow();
            else { _lastTap = DateTime.UtcNow; _lastTapAt = p; ShowBars(!_barsShown); }
            return;
        }
        Opacity = 1;
        if (Zoomed || _pinched)
        {
            // It became a zoom: whatever the finger moved before that isn't a swipe.
            _pinched = false;
            Anim.Set(_slide, TranslateTransform.XProperty, 0);
            Anim.Set(_slide, TranslateTransform.YProperty, 0);
            return;
        }
        double vx = (_releaseVelocity ?? e.FinalVelocities.LinearVelocity).X;
        _releaseVelocity = null;
        if (Math.Abs(sw.X) >= Math.Abs(sw.Y))
        {
            if (sw.X < -ActualWidth * 0.2 || vx < -0.8) Go(1, true);
            else if (sw.X > ActualWidth * 0.2 || vx > 0.8) Go(-1, true);
            else Anim.To(_slide, TranslateTransform.XProperty, 0, 240, Anim.Spring);
        }
        else
        {
            if (sw.Y > 140) { Anim.Set(_slide, TranslateTransform.YProperty, 0); Close(); }
            else Anim.To(_slide, TranslateTransform.YProperty, 0, 240, Anim.Spring);
        }
    }

    /// <summary>Double tap or double-click: zooms in where you tapped; zoomed in, back to the whole picture.</summary>
    void DoubleTap(Point p)
    {
        if (Math.Abs(Scale - 1) > 0.05) { ResetZoom(animate: true); return; }
        if (_natural.Width < 1 || Current is { IsVideo: true }) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double target = PhotoFit.DoubleTapZoom(_mode, _natural.Width, _natural.Height, _stage.ActualWidth, _stage.ActualHeight, dpi);
        AnimateZoom(target, TranslatePoint(p, _image));
    }

    /// <summary>Back to the view mode's size (the whole photo in Fit).</summary>
    void ResetZoom(bool animate)
    {
        if (!animate || !Anim.Active) { StopZoomMotion(); _zoom.Matrix = Matrix.Identity; Fit(); return; }
        AnimateZoom(1, null);
    }

    // ───────── zoom animation and glide (per frame) ─────────

    Matrix _animFrom, _animTo;
    DateTime _animStart, _glideLast;
    bool _animating, _gliding, _framesOn;
    Vector _glide;

    /// <summary>Zooms smoothly to <paramref name="zoom"/> (relative to the mode's size), keeping <paramref name="onImage"/> where it is.</summary>
    void AnimateZoom(double zoom, Point? onImage)
    {
        StopZoomMotion();
        var from = _zoom.Matrix;
        Matrix to;
        if (Math.Abs(zoom - 1) < 0.001 || onImage is not { } pt) to = Matrix.Identity;
        else
        {
            zoom = Math.Clamp(zoom, _minZoom, PhotoFit.MaxZoom);
            to = from;
            double f = zoom / from.M11;
            to.ScaleAt(f, f, pt.X * from.M11 + from.OffsetX, pt.Y * from.M22 + from.OffsetY);
        }
        to = Clamped(to);
        if (!Anim.Active) { _zoom.Matrix = to; Clamp(); if (Scale > 1.6) EnsureFullSize(); return; }
        _animFrom = from;
        _animTo = to;
        _animStart = DateTime.UtcNow;
        _animating = true;
        StartFrames();
    }

    void StartGlide(Vector velocity)
    {
        if (!Anim.Active || velocity.Length < 0.25) return;
        _glide = velocity;
        _glideLast = DateTime.UtcNow;
        _gliding = true;
        StartFrames();
    }

    void StopZoomMotion()
    {
        _animating = _gliding = false;
        _glide = default;
        StopFrames();
    }

    void StartFrames()
    {
        if (_framesOn) return;
        _framesOn = true;
        if (_seen?.IsSeen != false) CompositionTarget.Rendering += OnFrame;
    }

    void StopFrames()
    {
        if (!_framesOn || _animating || _gliding) return;
        _framesOn = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        if (!IsOpen) { StopZoomMotion(); return; }
        if (_animating)
        {
            double t = Math.Min(1, (now - _animStart).TotalMilliseconds / 240.0);
            double k = 1 - Math.Pow(1 - t, 3);
            var a = _animFrom; var b = _animTo;
            static double L(double x, double y, double k) => x + (y - x) * k;
            _zoom.Matrix = new Matrix(L(a.M11, b.M11, k), 0, 0, L(a.M22, b.M22, k), L(a.OffsetX, b.OffsetX, k), L(a.OffsetY, b.OffsetY, k));
            if (t >= 1)
            {
                _animating = false;
                _zoom.Matrix = _animTo;
                Clamp();
                if (Scale > 1.6) EnsureFullSize();
            }
            else UpdateZoomPill();
        }
        if (_gliding)
        {
            double dt = Math.Min(50, (now - _glideLast).TotalMilliseconds);
            _glideLast = now;
            if (dt > 0)
            {
                var m = _zoom.Matrix;
                m.Translate(_glide.X * dt, _glide.Y * dt);
                var clamped = Clamped(m);
                _zoom.Matrix = clamped;
                UpdateZoomPill();
                // Reaching an edge stops that direction.
                double gx = Math.Abs(clamped.OffsetX - m.OffsetX) > 0.01 ? 0 : PhotoFit.Glide(_glide.X, dt);
                double gy = Math.Abs(clamped.OffsetY - m.OffsetY) > 0.01 ? 0 : PhotoFit.Glide(_glide.Y, dt);
                _glide = new Vector(gx, gy);
                if (gx == 0 && gy == 0) _gliding = false;
            }
        }
        if (!_animating && !_gliding) StopFrames();
    }

    /// <summary>The zoom indicator: shown while zoomed, sitting just above the bottom bar (or the bottom edge when the bars are hidden).</summary>
    void UpdateZoomPill()
    {
        bool show = IsOpen && Zoomed && !_editor.IsOpen;
        _zoomPill.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        _zoomPill.Text = PhotoFit.ZoomLabel(Scale);
        AutomationProperties.SetName(_zoomPill, "Zoom " + _zoomPill.Text + ". Reset zoom");
        double above = _barsShown && _bottom.ActualHeight > 0 ? _bottom.ActualHeight : 0;
        _zoomPill.Margin = new Thickness(0, 0, 0, above + 14);
    }

    void ZoomAt(double factor, Point onImage)
    {
        if (_animating) StopZoomMotion();
        double next = Math.Clamp(Scale * factor, _minZoom, PhotoFit.MaxZoom);
        factor = next / Scale;
        var m = _zoom.Matrix;
        m.ScaleAt(factor, factor, onImage.X * m.M11 + m.OffsetX, onImage.Y * m.M22 + m.OffsetY);
        _zoom.Matrix = m;
        Clamp();
        // Zoomed far in on a picture that was shown smaller than it really is: load it at full size.
        if (Scale > 1.6) EnsureFullSize();
    }

    /// <summary>A picture bigger than the screen can't be dragged off it; one smaller than the screen sits in the middle.</summary>
    void Clamp()
    {
        _zoom.Matrix = Clamped(_zoom.Matrix);
        UpdateZoomPill();
    }

    /// <summary><paramref name="m"/> moved so the picture covers the screen where it's bigger, and is centred where it's smaller.</summary>
    Matrix Clamped(Matrix m)
    {
        if (Math.Abs(m.M11 - 1) < 0.0001 && !OverflowsAt(m.M11)) return Matrix.Identity;
        double W = _stage.ActualWidth, H = _stage.ActualHeight;
        double left = Canvas.GetLeft(_image), top = Canvas.GetTop(_image);
        double w = _image.Width * m.M11, h = _image.Height * m.M22;
        double minX = Math.Min(0, W - w) - left, maxX = Math.Max(0, W - w) - left;
        double minY = Math.Min(0, H - h) - top, maxY = Math.Max(0, H - h) - top;
        if (w <= W) minX = maxX = (W - w) / 2 - left;
        if (h <= H) minY = maxY = (H - h) / 2 - top;
        m.OffsetX = Math.Clamp(m.OffsetX, minX, maxX);
        m.OffsetY = Math.Clamp(m.OffsetY, minY, maxY);
        return m;
    }

    // ───────── mouse and keys (IrfanView habits) ─────────

    Point _drag;
    Vector _dragVelocity;
    DateTime _dragAt;
    int _wheelSum;
    DateTime _wheelNav;

    void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Ui.FromTouch(e)) return;
        if (e.ClickCount == 2) { DoubleTap(e.GetPosition(this)); return; }
        _drag = _downAt = e.GetPosition(this);
        StopZoomMotion();
        _dragVelocity = default;
        _dragAt = DateTime.UtcNow;
        if (_slideshow.IsEnabled) { StopSlideshow(); return; }
        _stage.CaptureMouse();
        StartHold();
        // Not zoomed: a click shows or hides the bars (when you let go, so holding a Live Photo doesn't).
        _mouseTap = !Zoomed;
    }

    void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        bool dragging = _stage.IsMouseCaptured;
        if (_stage.IsMouseCaptured) _stage.ReleaseMouseCapture();
        if (Ui.FromTouch(e)) return;
        // A flick of a zoomed picture glides on (only if the mouse was still moving when it let go).
        if (dragging && (Zoomed || Overflows) && (DateTime.UtcNow - _dragAt).TotalMilliseconds < 60) StartGlide(_dragVelocity);
        bool held = _held || _holdFired;
        _holdFired = false;
        EndHold();
        if (_mouseTap && !held && (e.GetPosition(this) - _downAt).Length < 10) ShowBars(!_barsShown);
        _mouseTap = false;
    }

    // ───────── Live Photos: press and hold to see it move ─────────

    void StartHold()
    {
        if (_held) return; // another finger while the motion plays
        _held = _holdFired = false;
        _hold.Stop();
        if (_motionPath is null || _slideshow.IsEnabled) return;
        _hold.Start();
    }

    void EndHold()
    {
        _hold.Stop();
        if (_held) { _held = false; StopMotion(); }
    }

    void PlayMotion(bool once)
    {
        if (_motionPath is not { } video || Current is null) return;
        try
        {
            _motionOnce = once;
            if (_motion.Source?.LocalPath != video) _motion.Source = new Uri(video);
            _motion.Position = TimeSpan.Zero;
            _motion.Visibility = Visibility.Visible;
            _motion.Play();
        }
        catch { StopMotion(); }
    }

    void StopMotion()
    {
        _motionOnce = false;
        if (_motion.Visibility != Visibility.Visible && _motion.Source is null) return;
        try { _motion.Stop(); } catch { }
        _motion.Visibility = Visibility.Collapsed;
        _motion.Source = null; // lets go of the file
    }

    void OnMouseDrag(object sender, MouseEventArgs e)
    {
        if (!_stage.IsMouseCaptured) return;
        var p = e.GetPosition(this);
        if (_hold.IsEnabled && (p - _downAt).Length > 10) _hold.Stop();
        var m = _zoom.Matrix;
        m.Translate(p.X - _drag.X, p.Y - _drag.Y);
        _zoom.Matrix = m;
        var now = DateTime.UtcNow;
        double dt = (now - _dragAt).TotalMilliseconds;
        if (dt > 0) _dragVelocity = _dragVelocity * 0.4 + (p - _drag) / dt * 0.6; // smoothed, units per ms
        _dragAt = now;
        _drag = p;
        Clamp();
    }

    void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        StopZoomMotion();
        bool smooth = PhotoFit.IsSmoothWheel(e.Delta); // a precision touchpad
        // Ctrl + scroll and a touchpad pinch (Windows sends it as Ctrl + scroll) zoom at the pointer, and so does a
        // mouse wheel once zoomed in.
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Zoomed && !smooth) { ZoomAt(PhotoFit.WheelZoomFactor(e.Delta), e.GetPosition(_image)); return; }
        // Two fingers on a touchpad move a zoomed (or bigger than the screen) picture; Shift moves it sideways.
        if (smooth && (Zoomed || Overflows))
        {
            var m = _zoom.Matrix;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) m.Translate(e.Delta, 0); else m.Translate(0, e.Delta);
            _zoom.Matrix = m;
            Clamp();
            return;
        }
        // Plain scroll goes to the next / previous picture, like IrfanView: a notch each; a touchpad's small steps add up
        // to one, and one stroke (its steps keep coming) moves one picture.
        int delta = e.Delta;
        if (smooth)
        {
            var now = DateTime.UtcNow;
            if ((now - _wheelNav).TotalMilliseconds < 350) { _wheelNav = now; _wheelSum = 0; return; }
            _wheelSum += e.Delta;
            if (Math.Abs(_wheelSum) < 120) return;
            delta = _wheelSum;
            _wheelSum = 0;
            _wheelNav = now;
        }
        Go(delta < 0 ? 1 : -1, animate: false);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (!IsOpen || _editor.IsOpen) return;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (e.Key == Key.Enter && _motionPath is not null && Current is { IsVideo: false }) { PlayMotion(once: true); e.Handled = true; return; }
        if (Zoomed && !ctrl && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            // Zoomed in: the arrows look around the picture.
            StopZoomMotion();
            var m = _zoom.Matrix;
            m.Translate(e.Key == Key.Left ? 90 : e.Key == Key.Right ? -90 : 0, e.Key == Key.Up ? 90 : e.Key == Key.Down ? -90 : 0);
            _zoom.Matrix = m;
            Clamp();
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Right or Key.Space or Key.PageDown or Key.Down when !ctrl: Go(1, false); break;
            case Key.Left or Key.Back or Key.PageUp or Key.Up when !ctrl: Go(-1, false); break;
            case Key.Home: _index = 0; Show(); break;
            case Key.End: _index = _items.Count - 1; Show(); break;
            case Key.Escape: if (_slideshow.IsEnabled) StopSlideshow(); else Close(); break;
            case Key.OemPlus or Key.Add: ZoomAt(1.25, new Point(_image.Width / 2, _image.Height / 2)); break;
            case Key.OemMinus or Key.Subtract: ZoomAt(0.8, new Point(_image.Width / 2, _image.Height / 2)); break;
            case Key.D0 or Key.NumPad0: ResetZoom(animate: true); break;
            case Key.R: _ = Rotate(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1); break;
            case Key.L when !ctrl: _ = Rotate(-1); break;
            case Key.Delete: _ = Delete(); break;
            case Key.F: ToggleFav(); break;
            case Key.I: ToggleInfo(); break;
            case Key.E when !ctrl: Edit(); break;
            case Key.C when ctrl: CopyImage(); break;
            case Key.V when !ctrl: CycleMode(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1); break;
            case Key.S when !ctrl: if (_slideshow.IsEnabled) StopSlideshow(); else StartSlideshow(); break;
            case Key.Enter: if (Current is { IsVideo: true } v) PlayVideo(v.Path); break;
            default: return;
        }
        e.Handled = true;
    }

    // ───────── bars, info, favourite ─────────

    void ShowBars(bool on)
    {
        _barsShown = on;
        UpdateZoomPill();
        Anim.Fade(_top, on ? 1 : 0, 160);
        Anim.Fade(_bottom, on ? 1 : 0, 160);
        if (_live.Visibility == Visibility.Visible) Anim.Fade(_live, on ? 1 : 0, 160);
        _live.IsHitTestVisible = on;
        _top.IsHitTestVisible = _bottom.IsHitTestVisible = on;
        if (!on) _info.Visibility = Visibility.Collapsed;
    }

    void UpdateFav()
    {
        bool fav = Current is { } c && IsFavorite(c.Path);
        _fav.GlyphText = fav ? "" : "";
        _fav.SetAccent(fav, fav ? new SolidColorBrush(Color.FromRgb(0xFF, 0x37, 0x5F)) : null);
        AutomationProperties.SetName(_fav, fav ? "Remove from favorites" : "Favorite");
    }

    void ToggleFav()
    {
        if (Current is not { } c) return;
        ToggleFavorite(c.Path);
        UpdateFav();
        FavoriteChanged?.Invoke();
    }

    void ToggleInfo()
    {
        if (_info.Visibility == Visibility.Visible) { _info.Visibility = Visibility.Collapsed; return; }
        FillInfo();
        _info.Visibility = Visibility.Visible;
        Anim.Set(_info, OpacityProperty, 0);
        Anim.Fade(_info, 1, 160);
    }

    void FillInfo()
    {
        if (Current is not { } item) return;
        var stack = new StackPanel();
        var path = item.Path;
        stack.Children.Add(Ui.Text("Loading details…", 14, Brushes.White));
        _info.Child = stack;
        Task.Run(() => PhotoLibrary.ReadDetails(path)).ContinueWith(t =>
        {
            if (Current?.Path != path || t.Result is not { } d) return;
            stack.Children.Clear();
            var culture = CultureInfo.CurrentCulture;
            var when = d.Taken ?? item.Date;
            stack.Children.Add(Ui.Text(when.ToString("dddd, d MMMM yyyy  ·  HH:mm", culture), 17, Brushes.White, FontWeights.SemiBold));
            var file = Ui.Text(d.Name, 13, new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)));
            file.TextTrimming = TextTrimming.CharacterEllipsis;
            file.Margin = new Thickness(0, 2, 0, 12);
            stack.Children.Add(file);
            void Line(string glyph, string text)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
                var g = Ui.Icon(glyph, 16, Brushes.White);
                g.Margin = new Thickness(0, 0, 12, 0);
                row.Children.Add(g);
                row.Children.Add(Ui.Text(text, 14.5, Brushes.White));
                stack.Children.Add(row);
            }
            if (d.Camera is { } cam) Line("", cam + (d.Lens is { } lens ? "  ·  " + lens : ""));
            if (d.Exposure is { } ex) Line("", ex);
            if (d.Width > 0) Line(Glyph.Picture, $"{d.Width} × {d.Height}  ·  {d.Width * (long)d.Height / 1_000_000.0:0.#} MP  ·  {FileOps.Size(d.Bytes)}");
            else Line(Glyph.Document, FileOps.Size(d.Bytes));
            Line(Glyph.Folder, d.Folder);
            if (d.Lat is { } lat && d.Lon is { } lon)
            {
                var map = new GlassButton("", $"Show on a map ({lat:0.####}, {lon:0.####})") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
                map.Click += () => FileOps.Open(string.Create(CultureInfo.InvariantCulture, $"https://www.openstreetmap.org/?mlat={lat:0.######}&mlon={lon:0.######}#map=16/{lat:0.######}/{lon:0.######}"), out _);
                stack.Children.Add(map);
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ───────── actions ─────────

    void CopyImage()
    {
        if (Current is not { } c) return;
        try
        {
            var data = new DataObject();
            if (_image.Source is BitmapSource b && !c.IsVideo) data.SetImage(b);
            var files = new System.Collections.Specialized.StringCollection { c.Path };
            data.SetFileDropList(files);
            Clipboard.SetDataObject(data, true);
            Toast(c.IsVideo ? "Video copied" : "Picture copied: paste it into a message, a document or a folder");
        }
        catch { Toast("Couldn't use the clipboard right now."); }
    }

    async Task Rotate(int quarterTurns, bool flip = false)
    {
        if (Current is not { IsVideo: false } c) return;
        var path = c.Path;
        // Instantly on screen, then saved to the file.
        bool ok = await Task.Run(() => PhotoLibrary.Rotate(path, quarterTurns, flip));
        if (!ok) { Toast(PhotoLibrary.LastRotateProblem ?? "This picture can't be rotated."); return; }
        PhotoGrid.Forget(path);
        Show();
        Changed?.Invoke();
    }

    async Task Delete()
    {
        if (Current is not { } c) return;
        StopSlideshow();
        if (Confirm is not null && !await Confirm(c.IsVideo ? "Delete this video?" : "Delete this photo?", "It goes to the Recycle Bin, so you can get it back.")) return;
        if (!await FileOps.RecycleAsync(new[] { c.Path }, IntPtr.Zero) && System.IO.File.Exists(c.Path)) { Toast("Couldn't delete it."); return; }
        var gone = c.Path;
        _ = Task.Run(() => PhotoEditIo.DeleteRecipe(gone));
        var list = _items.ToList();
        int at = list.IndexOf(c);
        if (at >= 0) { list.RemoveAt(at); _index = at; }
        _items = list;
        Changed?.Invoke();
        if (_items.Count == 0) { Close(); return; }
        _index = Math.Min(_index, _items.Count - 1);
        Show();
    }

    void StartSlideshow()
    {
        _slideshow.Interval = TimeSpan.FromSeconds(Math.Max(2, SlideSeconds));
        _slideshow.Start();
        ShowBars(false);
        Toast("Slideshow: tap or press Esc to stop");
    }

    void StopSlideshow() { if (_slideshow.IsEnabled) { _slideshow.Stop(); ShowBars(true); } }

    async Task More()
    {
        if (Current is not { } c || ShowMenu is null) return;
        var path = c.Path;
        var items = new List<(string, string, Action)>
        {
            (Glyph.Edit, "Edit", Edit),
            ("", "Slideshow", StartSlideshow),
            ("\uE9A6", "View size: " + PhotoFit.Name(_mode) + "…", () => _ = ChooseMode()),
            ("\uE745", "Compare with…", () => CompareWith?.Invoke(c)),
            ("", "Rotate right", () => _ = Rotate(1)),
            ("", "Rotate left", () => _ = Rotate(-1)),
            ("", "Flip", () => _ = Rotate(0, flip: true)),
            ("", "Save a copy as…", () => _ = SaveAs()),
            (Glyph.Picture, "Set as desktop wallpaper", () => Toast(PhotoLibrary.SetWallpaper(path) ? "Wallpaper set" : "Couldn't set the wallpaper")),
            ("", "Copy file path", () => { try { Clipboard.SetText(path); Toast("Path copied"); } catch { } }),
            (Glyph.Folder, "Show in folder", () => Platform.Shell.OpenFolderAndSelect(path)),
            ("", "Open with…", () => FileOps.OpenWith(path)),
            (Glyph.Info, "Properties", () => FileOps.Properties(path, IntPtr.Zero)),
        };
        bool edited = !c.IsVideo && await Task.Run(() => PhotoEditIo.HasRecipe(path));
        bool saved = !c.IsVideo && await Task.Run(() => PhotoEditIo.HasOriginal(path));
        if (edited) items.Insert(1, ("\uE777", "Remove edits", () => { PhotoEditIo.DeleteRecipe(path); PhotoGrid.Forget(path); Show(); Toast("Edits removed"); }));
        if (saved) items.Insert(1, ("\uE777", "Revert to original", () => _ = RevertOriginal(path)));
        if (c.IsVideo) items.RemoveAll(i => i.Item2 == "Edit" || i.Item2.StartsWith("Rotate") || i.Item2.StartsWith("View size") || i.Item2 is "Flip" or "Save a copy as…" or "Set as desktop wallpaper" or "Slideshow" or "Compare with…");
        if (CompareWith is null) items.RemoveAll(i => i.Item2 == "Compare with…");
        if (_motionPath is not null) items.Insert(1, ("\uE7C8", "Play Live Photo", () => PlayMotion(once: true)));
        if (!c.IsVideo && Arctolite.UI.Apps.AI.Suite.SuiteLink.Available && Arctolite.UI.Apps.AI.Suite.SuiteLink.IsImage(path))
            items.Insert(0, (Glyph.Smart, "Ask Arctolite AI about this photo", () => Arctolite.UI.Apps.AI.Suite.SuiteLink.AskAboutImage(path)));
        await ShowMenu(items, _top);
    }

    /// <summary>Opens the editor on the photo showing.</summary>
    void Edit()
    {
        if (Current is not { IsVideo: false } c) return;
        StopSlideshow();
        _info.Visibility = Visibility.Collapsed;
        _gif.Stop();
        _editor.Open(c.Path);
    }

    async Task RevertOriginal(string path)
    {
        if (ConfirmAction is not null && !await ConfirmAction("Revert to the original?", "The saved edits are taken out of the picture.", "Revert")) return;
        bool ok = await Task.Run(() => PhotoEditIo.RevertToOriginal(path));
        Toast(ok ? "Back to the original" : "Couldn't put the original back.");
        if (!ok) return;
        PhotoGrid.Forget(path);
        Show();
        Changed?.Invoke();
    }

    async Task SaveAs()
    {
        if (Current is not { } c || ShowMenu is null) return;
        var path = c.Path;
        var formats = PhotoLibrary.SaveFormats.Select(f => (Glyph.Picture, f.name + " (" + f.ext + ")", (Action)(async () =>
        {
            var dest = await Task.Run(() => PhotoLibrary.SaveAs(path, f.ext));
            Toast(dest is null ? "Couldn't save that format." : "Saved " + System.IO.Path.GetFileName(dest));
            if (dest is not null) Changed?.Invoke();
        }))).ToList();
        await ShowMenu(formats, _top);
    }
}
