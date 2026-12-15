using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Arctolite.Platform;
using Arctolite.Services;
using Arctolite.Core.Apps.Center;
using Arctolite.Core.Apps.Recording;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Edges.Recording;
using Windows.Devices.Radios;

namespace Arctolite.UI;

/// <summary>
/// Arctolite Center: a control center you can pull down over any app — brightness, volume and sound output, Wi-Fi,
/// Bluetooth, airplane mode, what's playing, and quick actions. A solid card in the launcher's appearance (Light,
/// Dark or OLED black). Swipe up, tap outside or press Esc to close.
/// The tiles are the user's (Edit: add, remove, reorder, resize; saved in center.json). Parts:
/// GlassCenterWindow.Tiles.cs (each tile), GlassCenterWindow.Sheets.cs (Wi-Fi, Bluetooth, sound output, the volume
/// mixer and Arctolite AI, opened from their tiles).
/// </summary>
public sealed partial class GlassCenterWindow : Window
{
    readonly Border _card = new() { CornerRadius = new CornerRadius(26), Padding = new Thickness(16, 14, 16, 12) }; // CenterPanelLayout.CardPaddingX / CardPaddingY
    readonly StackPanel _body = new();
    /// <summary>
    /// A safety net only: the panel is sized so every tile fits without scrolling (<see cref="CenterPanelLayout.Fit"/>);
    /// it scrolls only for an absurd layout (logged), in edit mode, or in a sheet.
    /// </summary>
    readonly ScrollViewer _scroll = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        PanningMode = PanningMode.None, Focusable = false,
    };
    /// <summary>The panel's size, columns and tile/text sizes for the screen it's on (<see cref="CenterPanelLayout"/>).</summary>
    CenterPanelMetrics _metrics = CenterPanelLayout.Compute(1280, 720);
    double _dpiScale = 1;
    /// <summary>The first plan to try (raised when the real panel still overflowed the estimate; reset on open).</summary>
    int _fitStep;
    bool _scrollLogged, _refitPending;
    DateTime _builtAt;
    /// <summary>How many screens the brightness tile had last time (so the next open plans for them).</summary>
    static int s_brightnessScreens = 1;
    readonly TranslateTransform _slide = new();
    DisplayBrightness? _displays;
    bool _closing;
    Point _down;
    bool _dragging;

    // Host actions (wired by the launcher).
    public Action? OpenLauncher { get; set; }
    public Action? OpenSwitcher { get; set; }
    public Action? OpenArctoliteSettings { get; set; }
    public Action? LockPc { get; set; }

    public bool IsOpen => IsVisible && !_closing;
    /// <summary>Raised after the panel is put away.</summary>
    public event Action? Hidden;
    public event Action? Shown;
    DateTime _closedAt;
    /// <summary>Open, closing, or closed a moment ago (tapping the button that opened it shouldn't reopen it).</summary>
    public bool IsOpenOrJustClosed => IsVisible || (DateTime.UtcNow - _closedAt).TotalMilliseconds < 400;

    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    public GlassCenterWindow()
    {
        Title = "Arctolite Center";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Transparent;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0), UseAeroCaptionButtons = false });
        Stylus.SetIsPressAndHoldEnabled(this, false);

        _card.Background = Theme.Surface;
        Theme.Changed += () => { if (new WindowInteropHelper(this).Handle != IntPtr.Zero) ApplyGlass(); };
        _card.BorderBrush = LiquidBrushes.Rim;
        _card.BorderThickness = new Thickness(1.2);
        _card.RenderTransform = _slide;
        _scroll.Content = _body;
        // Touch panning only while there's something to scroll (otherwise a swipe up still puts the panel away).
        _scroll.ScrollChanged += (_, _) =>
        {
            _scroll.PanningMode = _scroll.ScrollableHeight > 0.5 ? PanningMode.VerticalOnly : PanningMode.None;
            if (_scroll.ScrollableHeight > 0.5) Overflowed();
        };
        _card.Child = _scroll;
        Content = _card;
        AutomationProperties.SetName(this, "Arctolite Center");

        SourceInitialized += (_, _) => ApplyGlass();
        DpiChanged += (_, e) =>
        {
            if (!IsVisible) return;
            // Moved to a screen with other scaling: size the panel for it again.
            if (_workArea.Width > 0 && ApplyMetrics(e.NewDpi.DpiScaleX)) Rebuild();
            Dispatcher.BeginInvoke(CenterOnScreen, DispatcherPriority.Loaded);
        };
        Deactivated += (_, _) => Close(animate: true);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(animate: true); } };
        Closing += (_, e) => { if (!_reallyClosing && Application.Current is not Arctolite.App { IsExiting: true }) { e.Cancel = true; Close(animate: true); } };
        // 3.17: no refresh timer; Windows' change events drive the tiles (GlassCenterWindow.Live.cs). The mixer's
        // one-second refresh only runs as a fallback when its events failed.
        _mixerTick.Tick += (_, _) => _ = Apply(CenterSources.Mixer);

        // Swipe up anywhere on the panel's background to put it away. When the panel scrolls (it doesn't fit the screen),
        // a drag scrolls it instead, and a swipe up from the bottom of it puts it away.
        PreviewMouseLeftButtonDown += (_, e) => { _down = e.GetPosition(this); _dragging = false; _scrollDrag = false; _scrollFrom = _scroll.VerticalOffset; };
        PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || e.OriginalSource is GlassSlider || IsInside<GlassSlider>(e.OriginalSource)
                || IsInside<TextBox>(e.OriginalSource) || IsInsideInnerScroller(e.OriginalSource)) return; // sliders, typing and scrolling lists aren't swipes
            var d = e.GetPosition(this) - _down;
            if (!_dragging && !_scrollDrag && Math.Abs(d.Y) > 14 && Math.Abs(d.Y) > Math.Abs(d.X))
            {
                bool canScroll = _scroll.ScrollableHeight > 0.5;
                bool atBottom = _scrollFrom >= _scroll.ScrollableHeight - 0.5;
                if (canScroll && !(d.Y < 0 && atBottom))
                {
                    _scrollDrag = true;
                    _card.CaptureMouse(); // the tile under the finger lets go, so it doesn't fire when the drag ends
                }
                else if (d.Y < -14)
                {
                    _dragging = true;
                    Anim.Set(_slide, TranslateTransform.YProperty, 0); // release the open animation's hold so the panel follows the finger
                }
            }
            if (_scrollDrag) { _scroll.ScrollToVerticalOffset(_scrollFrom - d.Y); return; }
            if (_dragging) Anim.Set(_slide, TranslateTransform.YProperty, Math.Min(0, d.Y));
        };
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (_scrollDrag) { _scrollDrag = false; _card.ReleaseMouseCapture(); e.Handled = true; return; }
            if (!_dragging) return;
            _dragging = false;
            if ((e.GetPosition(this) - _down).Y < -60) Close(animate: true);
            else Anim.To(_slide, TranslateTransform.YProperty, 0, 220, Anim.Spring);
        };
    }

    bool _reallyClosing;
    public void Shutdown() { _reallyClosing = true; if (Live) StopLive(); _displays?.Dispose(); base.Close(); }

    static bool IsInside<T>(object source) where T : DependencyObject
    {
        for (var d = source as DependencyObject; d is not null; d = Parent(d)) if (d is T) return true;
        return false;
    }

    /// <summary>In one of the panel's own lists (not the scroller around the whole panel).</summary>
    bool IsInsideInnerScroller(object source)
    {
        for (var d = source as DependencyObject; d is not null && d != _scroll; d = Parent(d)) if (d is ScrollViewer) return true;
        return false;
    }

    // Text runs aren't Visuals: walk their logical parent.
    static DependencyObject? Parent(DependencyObject d) => d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    bool _scrollDrag;
    double _scrollFrom;

    /// <summary>
    /// Sizes the panel for its screen (<see cref="_workArea"/> in physical pixels at <paramref name="dpiScale"/>): width,
    /// the most it may be tall (then it scrolls), grid columns, tile and text sizes. True when anything changed.
    /// </summary>
    bool ApplyMetrics(double dpiScale)
    {
        _dpiScale = dpiScale;
        var (w, h) = CenterPanelLayout.ToDip(_workArea.Width, _workArea.Height, dpiScale);
        var m = CenterPanelLayout.Fit(w, h, GridTiles(), Theme.FontScale, s_brightnessScreens, _fitStep);
        bool changed = m != _metrics;
        _metrics = m;
        Width = m.Width;
        MaxHeight = m.MaxHeight;
        if (m.NeedsScroll && !_editing && !_scrollLogged)
        {
            _scrollLogged = true;
            Log.Note($"Center: {GridTiles().Count} tiles don't fit {w:0}×{h:0} even at {m.Columns} columns, {m.Width:0} wide, scale {m.FontScale} (needs {m.ContentHeight:0} of {m.MaxHeight:0}); it scrolls");
        }
        return changed;
    }

    /// <summary>The tiles the grid shows ("Use AI features" off: Ask AI and the AI island are left out, except in edit mode).</summary>
    List<CenterTile> GridTiles() => _editing || Arctolite.Core.Settings.AIGate.Enabled
        ? _layout.Tiles : _layout.Tiles.Where(t => Arctolite.Core.Settings.AIGate.CenterTileAllowed(t.Kind)).ToList();

    /// <summary>Sizes the panel again for its tiles (after an edit); re-centres it when its width changed.</summary>
    void Refit()
    {
        if (_workArea.Width == 0 || _sheet is not null) return;
        double before = Width;
        ApplyMetrics(_dpiScale);
        if (IsVisible && Math.Abs(Width - before) > 0.5) Dispatcher.BeginInvoke(CenterOnScreen, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// The tiles came out taller than estimated and the panel scrolls: soon after building, try the next (wider, then
    /// smaller) plan; otherwise, or when there's none left, keep the scroller as the safety net and log it once.
    /// </summary>
    void Overflowed()
    {
        if (!IsVisible || _closing || _editing || _sheet is not null || _refitPending) return;
        bool early = (DateTime.UtcNow - _builtAt).TotalSeconds < 3 && Keyboard.FocusedElement is not TextBox;
        if (early && _metrics.Step < _metrics.Steps - 1)
        {
            _refitPending = true;
            _fitStep = _metrics.Step + 1;
            Dispatcher.BeginInvoke(() => { _refitPending = false; if (IsVisible && _sheet is null && !_editing) { Rebuild(); _builtAt = DateTime.UtcNow; } }, DispatcherPriority.Background);
            return;
        }
        if (_scrollLogged) return;
        _scrollLogged = true;
        Log.Note($"Center: the tiles need scrolling ({_scroll.ExtentHeight:0} of {_scroll.ViewportHeight:0} tall, {_metrics.Columns} columns, {_metrics.Width:0} wide, plan {_metrics.Step + 1} of {_metrics.Steps})");
    }

    void ApplyGlass()
    {
        var h = new WindowInteropHelper(this).Handle;
        var src = HwndSource.FromHwnd(h);
        if (src?.CompositionTarget is not null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
        int round = 2 /* DWMWCP_ROUND */;
        Native.DwmSetWindowAttribute(h, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        int dark = Theme.IsDark ? 1 : 0;
        Native.DwmSetWindowAttribute(h, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        // The frame stays extended (the window's rounded corners and shadow come from it); the card itself is solid
        // (or the colour, opacity and frost chosen in Settings › Control Center › Colours).
        var margins = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        Native.DwmExtendFrameIntoClientArea(h, ref margins);
        _card.Background = _paint.Panel;
        _paint.ApplyBackdrop(this);
    }

    /// <summary>Opens at the top of the screen that contains <paramref name="pointPx"/> (physical pixels).</summary>
    public void Open(System.Drawing.Point pointPx)
    {
        if (IsOpen) { BringAboveEverything(); return; }
        _closing = false;
        _mediaKey = null;
        _sheet = null;
        _editing = false;
        _selected = -1;
        var screen = System.Windows.Forms.Screen.FromPoint(pointPx);
        var wa = screen.WorkingArea;
        double scale = 1;
        try
        {
            var mon = Native.MonitorFromPoint(new Native.POINT { X = pointPx.X, Y = pointPx.Y }, 2 /* MONITOR_DEFAULTTONEAREST */);
            if (GetDpiForMonitor(mon, 0, out var dx, out _) == 0) scale = dx / 96.0;
        }
        catch { }
        _workArea = wa;
        _fitStep = 0;
        _scrollLogged = false;
        ApplyMetrics(scale);
        StartLive(); // before building: tiles show the last known values at once and update from events from now on
        Build();
        _scroll.ScrollToTop();
        Left = wa.X / scale + (wa.Width / scale - Width) / 2;
        Top = wa.Y / scale + 10;
        Anim.Set(_slide, TranslateTransform.YProperty, -40);
        Anim.Set(_card, OpacityProperty, 0); // invisible until placed, so a move between screens never shows
        Show();
        CenterOnScreen();
        BringAboveEverything();
        Anim.To(_slide, TranslateTransform.YProperty, 0, 380, Anim.Spring);
        Anim.Fade(_card, 1, 160);
        _ = RefreshLive(); // everything read once in the background (cached values are already showing)
        Shown?.Invoke();
    }

    /// <summary>
    /// On top of everything and focused, also over a full-screen Arctolite app (topmost while it's active: re-asserting
    /// topmost here puts Center above it; once Center has focus the app lets go of topmost by itself).
    /// </summary>
    void BringAboveEverything()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h != IntPtr.Zero) Native.SetWindowPos(h, Native.HWND_TOPMOST, 0, 0, 0, 0, 0x0001 /* SWP_NOSIZE */ | 0x0002 /* SWP_NOMOVE */);
        Activate();
        if (h == IntPtr.Zero) return;
        Native.SetForegroundWindow(h);
        if (Native.GetForegroundWindow() != h) WindowService.ActivateFromBackground(h); // opened from an edge panel that doesn't take focus
    }

    System.Drawing.Rectangle _workArea;

    /// <summary>Centers the panel at the top of its screen in physical pixels (exact on any mix of display scaling).</summary>
    void CenterOnScreen()
    {
        if (_workArea.Width == 0) return;
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)Math.Round(ActualWidth * dpi);
        Native.SetWindowPos(h, IntPtr.Zero, _workArea.X + (_workArea.Width - w) / 2, _workArea.Y + (int)Math.Round(10 * dpi), 0, 0,
            0x0001 /* SWP_NOSIZE */ | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    public void Close(bool animate)
    {
        if (!IsVisible || _closing) return;
        _closing = true;
        _closedAt = DateTime.UtcNow;
        StopLive(); // no updates, timers or subscriptions while it's put away
        void Done()
        {
            Hide();
            if (Live) StopLive(); // reopened during the close animation and hidden after all: still nothing runs while hidden
            _closing = false;
            _ask.Release();
            _dictation?.Stop();
            _speechDownload?.Cancel();
            _mixerTick.Stop();
            _sheet = null;
            _editing = false;
            _displays?.Dispose();
            _displays = null;
            Hidden?.Invoke();
        }
        if (!animate || !Anim.Active) { Done(); return; }
        Anim.To(_slide, TranslateTransform.YProperty, -50, 180, Anim.EaseIn);
        Anim.Fade(_card, 0, 170, Done);
    }

    public void Toggle(System.Drawing.Point pointPx) { if (IsOpenOrJustClosed) Close(animate: true); else Open(pointPx); }


    // ───────── content ─────────

    FitText? _clock, _battery;
    readonly Dictionary<string, GlassButton> _toggles = new();
    CenterLayout _layout = CenterStore.Load();
    /// <summary>Edit mode: tiles can be added, removed, moved and resized.</summary>
    bool _editing;
    int _selected = -1;
    bool _confirmReset;
    /// <summary>The open sheet ("wifi", "bluetooth", "output", "mixer", "ai"), or null for the tiles.</summary>
    string? _sheet;

    static void OpenUri(string uri)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Open " + uri + ": " + ex.Message); }
    }

    /// <summary>Closes the panel and opens a Settings page (or anything Windows opens by URI).</summary>
    void CloseAndOpen(string uri) { Close(animate: false); OpenUri(uri); }

    /// <summary>Builds the panel again (after an edit, or to show or leave a sheet) and refreshes what's live.</summary>
    void Rebuild()
    {
        Build();
        _ = RefreshLive();
    }

    void ShowSheet(string? sheet)
    {
        _sheet = sheet;
        _mixerTick.Stop();
        Rebuild();
    }

    void Build()
    {
        LoadColors();
        try { BuildContent(); }
        finally { try { _paint.PaintTree(_body); } catch (Exception ex) { Log.Warn("Center colours: " + ex.Message); } }
        try
        {
            ApplyCached();
            SetMixerWatch(_mixerHost is not null);
        }
        catch (Exception ex) { Log.Warn("Center cached state: " + ex.Message); }
    }

    void BuildContent()
    {
        _body.Children.Clear();
        _toggles.Clear();
        _volume = null; _mute = null; _volPct = null; _mediaCard = null; _mediaKey = null; _mediaSeek = null;
        _batteryCard = null; _netCard = null; _recordButton = null;
        _outputCard = null; _outputWide = null; _outputSheetFill = null; _builtInSlider = null; _builtInTarget = null;
        _timeline = null; _seekTick.Stop(); _tileShown.Clear();
        _mixerHost = null; _mixerRows.Clear(); _mixerSignature = null; _masterSlider = null; _masterMute = null; _mixerTick.Stop();
        _aiAnswer = null; _aiStatus = null; _aiChat = null; _aiActions = null;
        _tileParts.Clear();
        Refit();
        _builtAt = DateTime.UtcNow;

        _body.Children.Add(Header());
        if (_sheet is not null)
        {
            try { BuildSheet(_sheet); }
            catch (Exception ex) { Log.Warn("Center sheet: " + ex.Message); _body.Children.Add(Ui.Text("This couldn't be shown: " + ex.Message, 13, Theme.SubText, wrap: true)); }
            return;
        }
        _body.Children.Add(TileGrid());
        if (_editing) { _body.Children.Add(EditTools()); return; }
        if (!_metrics.ShowHint) return; // no room: every tile matters more
        var hint = Ui.Text("Swipe up or tap outside to close", _metrics.Scale(11), Theme.SubText);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.Margin = new Thickness(0, 8, 0, 0);
        hint.Opacity = 0.7;
        _body.Children.Add(hint);
    }

    /// <summary>Time and battery, and the Edit, launcher and settings buttons.</summary>
    FrameworkElement Header()
    {
        var head = new DockPanel { Margin = new Thickness(2, 0, 0, CenterPanelLayout.HeaderGap) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        GlassButton Small(string glyph, string name, Action act, bool closes = true)
        {
            double size = Math.Max(40, _metrics.Scale(40));
            var b = new GlassButton(glyph, null, circle: true, glyphSize: _metrics.Scale(15)) { Width = size, Height = size, MinWidth = size, MinHeight = size, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            AutomationProperties.SetName(b, name);
            b.ToolTip = name;
            b.Click += () => { if (closes) Close(animate: false); act(); };
            return b;
        }
        if (_sheet is null)
        {
            if (_editing)
            {
                var done = new GlassButton(Glyph.Check, "Done", accent: true, glyphSize: 14) { MinHeight = 40, Margin = new Thickness(6, 0, 0, 0) };
                done.Click += () => { _editing = false; _selected = -1; Rebuild(); };
                actions.Children.Add(done);
            }
            else actions.Children.Add(Small(Glyph.Edit, "Edit tiles", () => { _editing = true; _selected = -1; _confirmReset = false; Rebuild(); }, closes: false));
        }
        actions.Children.Add(Small(Glyph.Apps, $"Open {Brand.Name}", () => OpenLauncher?.Invoke()));
        actions.Children.Add(Small(Glyph.Settings, $"{Brand.Name} settings", () => OpenArctoliteSettings?.Invoke()));
        DockPanel.SetDock(actions, Dock.Right);
        head.Children.Add(actions);
        var hs = new StackPanel();
        _clock = Fit("", _metrics.Scale(22), 15, Theme.Text, FontWeights.SemiBold);
        _clock.FontFamily = Theme.DisplayFont;
        _battery = Fit(_editing ? "Tap a tile to move, resize or remove it" : "", _metrics.Scale(12), 10, Theme.SubText);
        hs.Children.Add(_clock);
        hs.Children.Add(_battery);
        head.Children.Add(hs);
        return head;
    }

    // ───────── the tile grid ─────────

    /// <summary>A small tile's height for this screen (icon over a label of up to two lines).</summary>
    double SmallTileHeight => _metrics.TileHeight;
    /// <summary>A half- or full-width tile's height (icon beside a title and a state line).</summary>
    double CardTileHeight => _metrics.CardHeight;

    FrameworkElement TileGrid()
    {
        var g = new Grid();
        int columns = _metrics.Columns;
        for (int c = 0; c < columns; c++) g.ColumnDefinitions.Add(new ColumnDefinition());
        // "Use AI features" off: the Ask AI and AI island tiles are left out (still there to edit, and back when it's on).
        var tiles = GridTiles();
        var places = CenterLayoutLogic.Place(tiles, columns);
        int rows = places.Count == 0 ? 0 : places.Max(p => p.Row) + 1;
        for (int r = 0; r < rows; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var p in places)
        {
            var tile = tiles[p.Index];
            FrameworkElement el;
            try { el = BuildTile(tile); }
            catch (Exception ex)
            {
                Log.Warn($"Center tile {tile.Kind}: " + ex.Message);
                el = TileButton("", CenterTiles.Get(tile.Kind)?.Name ?? tile.Kind, "Unavailable", tile.Size);
            }
            if (_editing) el = EditFrame(el, p.Index);
            Grid.SetRow(el, p.Row);
            Grid.SetColumn(el, p.Column);
            Grid.SetColumnSpan(el, p.Span);
            g.Children.Add(el);
        }
        if (places.Count == 0)
        {
            var empty = Ui.Text("No tiles. Tap Edit (the pencil) to add some.", 13, Theme.SubText, wrap: true);
            empty.Margin = new Thickness(4, 8, 4, 8);
            return empty;
        }
        return g;
    }

    /// <summary>A tile in edit mode: it doesn't work, a tap selects it, and a minus badge removes it.</summary>
    FrameworkElement EditFrame(FrameworkElement tile, int index)
    {
        tile.IsHitTestVisible = false;
        tile.Opacity = 0.75;
        var frame = new Grid();
        frame.Children.Add(tile);
        bool selected = index == _selected;
        var cover = new GlassButton(null, null) { Margin = new Thickness(4), CornerRadius = new CornerRadius(18), Background = Brushes.Transparent };
        cover.SetRest(Brushes.Transparent);
        // The outline is its own layer (the button resets its border when focus moves).
        var outline = new Border
        {
            Margin = new Thickness(4), CornerRadius = new CornerRadius(18), IsHitTestVisible = false,
            BorderBrush = selected ? Theme.AccentBrush : Theme.GlassStroke, BorderThickness = new Thickness(selected ? 3 : 1.5),
        };
        var name = CenterTiles.Get(_layout.Tiles[index].Kind)?.Name ?? "";
        AutomationProperties.SetName(cover, (selected ? "Selected: " : "Select ") + name);
        cover.Click += () => { _selected = selected ? -1 : index; _confirmReset = false; Rebuild(); };
        frame.Children.Add(cover);
        frame.Children.Add(outline);
        var remove = new GlassButton(Glyph.Minus, null, circle: true, danger: true, glyphSize: 12)
        {
            Width = 30, Height = 30, MinWidth = 30, MinHeight = 30, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -2, 0, 0),
        };
        AutomationProperties.SetName(remove, "Remove " + name);
        remove.Click += () => RemoveTile(index);
        frame.Children.Add(remove);
        return frame;
    }

    void ChangeLayout(Action change)
    {
        change();
        CenterStore.Save(_layout);
        _confirmReset = false;
        Rebuild();
    }

    void RemoveTile(int index) => ChangeLayout(() =>
    {
        CenterLayoutLogic.Remove(_layout, index);
        _selected = -1;
    });

    /// <summary>Edit mode's tools: move, resize or remove the selected tile; add tiles; reset; done.</summary>
    FrameworkElement EditTools()
    {
        var root = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        if (_selected >= 0 && _selected < _layout.Tiles.Count)
        {
            var tile = _layout.Tiles[_selected];
            var info = CenterTiles.Get(tile.Kind);
            root.Children.Add(SectionLabel($"{info?.Name ?? tile.Kind} · {SizeName(tile.Size)}"));
            var bar = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
            int i = _selected;
            bar.Children.Add(EditButton(Glyph.ChevronLeft, "Earlier", i > 0, () => ChangeLayout(() => { if (CenterLayoutLogic.Move(_layout, i, i - 1)) _selected = i - 1; })));
            bar.Children.Add(EditButton(Glyph.ChevronRight, "Later", i < _layout.Tiles.Count - 1, () => ChangeLayout(() => { if (CenterLayoutLogic.Move(_layout, i, i + 1)) _selected = i + 1; })));
            bar.Children.Add(EditButton("", "Size", info is { Sizes.Count: > 1 }, () => ChangeLayout(() => CenterLayoutLogic.CycleSize(_layout, i))));
            bar.Children.Add(EditButton(Glyph.Delete, "Remove", true, () => RemoveTile(i)));
            root.Children.Add(bar);
        }

        var available = CenterLayoutLogic.Available(_layout);
        if (available.Count > 0)
        {
            root.Children.Add(SectionLabel("Add tiles"));
            var wrap = new WrapPanel();
            foreach (var info in available)
            {
                var kind = info.Kind;
                var b = new GlassButton(Glyph.Add, info.Name, glyphSize: 12) { MinHeight = 44, Margin = new Thickness(0, 0, 6, 6) };
                b.ToolTip = info.Description;
                AutomationProperties.SetName(b, "Add " + info.Name);
                b.Click += () => ChangeLayout(() =>
                {
                    int at = _selected >= 0 ? _selected + 1 : _layout.Tiles.Count;
                    if (CenterLayoutLogic.Add(_layout, kind, at)) _selected = at;
                });
                wrap.Children.Add(b);
            }
            root.Children.Add(wrap);
        }

        var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        var reset = new GlassButton(Glyph.Undo, _confirmReset ? "Tap again to reset" : "Reset tiles", danger: _confirmReset, glyphSize: 13) { MinHeight = 44 };
        reset.Click += () =>
        {
            if (!_confirmReset) { _confirmReset = true; Rebuild(); return; }
            _layout = CenterTiles.Default();
            _selected = -1;
            ChangeLayout(() => { });
        };
        foot.Children.Add(reset);
        var done = new GlassButton(Glyph.Check, "Done", accent: true, glyphSize: 13) { MinHeight = 44 };
        done.Click += () => { _editing = false; _selected = -1; Rebuild(); };
        DockPanel.SetDock(done, Dock.Right);
        foot.Children.Add(done);
        root.Children.Add(foot);
        return root;
    }

    static string SizeName(CenterTileSize s) => s switch { CenterTileSize.Small => "small", CenterTileSize.Medium => "half width", _ => "full width" };

    GlassButton EditButton(string glyph, string label, bool enabled, Action act)
    {
        var b = new GlassButton(null, null) { MinHeight = 60, Padding = new Thickness(4), Margin = new Thickness(4), CornerRadius = new CornerRadius(16), IsEnabled = enabled, Opacity = enabled ? 1 : 0.4 };
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(Ui.Icon(glyph, 18));
        var t = Fit(label, _metrics.Scale(11), 9, Theme.Text);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.TextAlignment = TextAlignment.Center;
        t.Margin = new Thickness(0, 4, 0, 0);
        sp.Children.Add(t);
        b.Child = sp;
        AutomationProperties.SetName(b, label);
        b.Click += act;
        return b;
    }

    // ───────── shared building blocks ─────────

    static TextBlock SectionLabel(string text)
    {
        var t = Ui.Text(text, 13, Theme.SubText, FontWeights.SemiBold, wrap: true);
        t.Margin = new Thickness(2, 4, 0, 6);
        return t;
    }

    /// <summary>A label that shrinks to fit and wraps, never truncated (<see cref="FitText"/>). Sizes are already scaled.</summary>
    static FitText Fit(string text, double size, double minSize, Brush fg, FontWeight? weight = null) => new(text, Theme.Fs(size), Theme.Fs(minSize))
    {
        FontFamily = Theme.UiFont, Foreground = fg, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
    };

    static string Pct(double v) => Math.Round(v).ToString("0", CultureInfo.CurrentCulture) + "%";

    FrameworkElement SliderRow(string glyph, string name, double value, Action<double> set, out GlassSlider slider) =>
        SliderRow(glyph, name, value, set, out slider, out _);

    FrameworkElement SliderRow(string glyph, string name, double value, Action<double> set, out GlassSlider slider, out GlassButton iconButton)
    {
        var row = new DockPanel();
        double ib = _metrics.SliderHeight;
        iconButton = new GlassButton(glyph, null, circle: true, glyphSize: _metrics.Scale(15)) { Width = ib, Height = ib, MinWidth = ib, MinHeight = ib, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(iconButton, name);
        DockPanel.SetDock(iconButton, Dock.Left);
        row.Children.Add(iconButton);
        slider = new GlassSlider(0, 100, value, 1) { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, Height = ib };
        AutomationProperties.SetName(slider, name);
        slider.ValueChanged += set;
        row.Children.Add(slider);
        return row;
    }

    GlassButton? _batteryCard, _netCard;

    /// <summary>A wide card with an icon, a title and a detail line.</summary>
    GlassButton DetailCard(string glyph, string title, string detail, Action tap)
    {
        var b = new GlassButton(null, null) { Height = CardTileHeight, MinHeight = 0, Margin = new Thickness(4), Padding = new Thickness(12, 4, 10, 4), CornerRadius = new CornerRadius(16) };
        var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        var icon = Ui.Icon(glyph, _metrics.Scale(20));
        icon.Margin = new Thickness(0, 0, 10, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var t = Fit(title, _metrics.Scale(13), 10, Theme.Text, FontWeights.SemiBold);
        var d = Fit(detail, _metrics.Scale(11), 9, Theme.SubText);
        OneLine(t);
        OneLine(d);
        text.Children.Add(t);
        text.Children.Add(d);
        row.Children.Add(text);
        b.Child = row;
        AutomationProperties.SetName(b, title);
        b.Click += tap;
        return b;
    }

    static void SetDetail(GlassButton? card, string glyph, string title, string detail)
    {
        if (card?.Child is not DockPanel row || row.Children.Count < 2) return;
        if (row.Children[0] is TextBlock icon) icon.Text = glyph;
        if (row.Children[1] is StackPanel sp && sp.Children.Count > 1) { FitText.TrySet(sp.Children[0], title); FitText.TrySet(sp.Children[1], detail); }
        AutomationProperties.SetName(card, title + ", " + detail);
    }

    static string SignalGlyph(int bars) => bars switch { >= 4 => "", 3 => "", 2 => "", 1 => "", _ => "" };

    /// <summary>A tile's icon, label and state line (what <see cref="SetTileState"/> recolours).</summary>
    readonly Dictionary<GlassButton, (TextBlock Icon, FitText Label, FitText State)> _tileParts = new();

    /// <summary>A card-type tile's text stays on one line (it's cut with "…" rather than making the tile taller).</summary>
    static void OneLine(FitText t) { t.Block.TextWrapping = TextWrapping.NoWrap; t.Block.TextTrimming = TextTrimming.CharacterEllipsis; }

    /// <summary>
    /// A compact tile. Small: the icon over its label (up to two lines). Half or full width: the icon beside the label and
    /// a state line, like a Windows quick setting. Its height is fixed by the panel's plan, so the panel never scrolls.
    /// </summary>
    GlassButton TileButton(string glyph, string label, string state, CenterTileSize size)
    {
        bool small = size == CenterTileSize.Small;
        var b = new GlassButton(null, null)
        {
            Height = small ? SmallTileHeight : CardTileHeight, MinHeight = 0, Margin = new Thickness(4),
            Padding = small ? new Thickness(8, 5, 6, 5) : new Thickness(12, 4, 10, 4), CornerRadius = new CornerRadius(16),
        };
        var icon = Ui.Icon(glyph, _metrics.Scale(small ? 18 : 20));
        var l = Fit(label, _metrics.Scale(small ? 11 : 13), 9, Theme.Text, FontWeights.SemiBold);
        var st = Fit(state, _metrics.Scale(11), 9, Theme.SubText);
        if (small)
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            sp.Children.Add(icon);
            l.Margin = new Thickness(0, 3, 0, 0);
            sp.Children.Add(l);
            st.Visibility = Visibility.Collapsed;
            sp.Children.Add(st);
            b.Child = sp;
        }
        else
        {
            var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            icon.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            OneLine(l);
            OneLine(st);
            text.Children.Add(l);
            text.Children.Add(st);
            row.Children.Add(text);
            b.Child = row;
        }
        _tileParts[b] = (icon, l, st);
        AutomationProperties.SetName(b, label);
        b.ToolTip = label;
        return b;
    }

    void SetTileState(GlassButton b, bool? on, string? detail = null)
    {
        b.Tag = on;
        var state = on switch { true => "On", false => "Off", _ => "Unavailable" };
        bool hasParts = _tileParts.TryGetValue(b, out var parts);
        if (hasParts) parts.State.Text = on == true && !string.IsNullOrEmpty(detail) ? detail : state;
        // Custom tile colours (Settings › Control Center › Colours), else the look's accent.
        if (!_paint.PaintTile(b, on == true, hasParts ? parts.Icon : null, hasParts ? parts.Label : null, hasParts ? parts.State : null))
        {
            b.SetAccent(on == true);
            if (hasParts)
            {
                parts.Icon.Foreground = on == true ? Theme.OnAccent : Theme.Text;
                parts.Label.Foreground = on == true ? Theme.OnAccent : Theme.Text;
                parts.State.Foreground = on == true ? Theme.OnAccent : Theme.SubText;
            }
        }
        AutomationProperties.SetItemStatus(b, on == true && !string.IsNullOrEmpty(detail) ? state + ", " + detail : state);
    }

    // ───────── live state: GlassCenterWindow.Live.cs ─────────
}

/// <summary>
/// A label that is never cut off: if its widest word doesn't fit the room it gets, the font shrinks (down to a minimum),
/// and it wraps between words (<see cref="CenterPanelLayout.FitFontSize"/>). Arctolite Center's tiles use it.
/// (A decorator around a TextBlock: TextBlock's own MeasureOverride can't be overridden.)
/// </summary>
internal sealed class FitText : Decorator
{
    public TextBlock Block { get; } = new() { TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None };
    public double BaseSize { get; }
    public double MinSize { get; }

    public FitText(string text, double baseSize, double minSize)
    {
        BaseSize = baseSize;
        MinSize = Math.Min(minSize, baseSize);
        Block.Text = text;
        Block.FontSize = baseSize;
        Child = Block;
    }

    public string Text { get => Block.Text; set { if (Block.Text == value) return; Block.Text = value; InvalidateMeasure(); } }
    public Brush Foreground { get => Block.Foreground; set => Block.Foreground = value; }
    public FontFamily FontFamily { get => Block.FontFamily; set { Block.FontFamily = value; InvalidateMeasure(); } }
    public FontWeight FontWeight { get => Block.FontWeight; set { Block.FontWeight = value; InvalidateMeasure(); } }
    public TextAlignment TextAlignment { get => Block.TextAlignment; set => Block.TextAlignment = value; }

    protected override Size MeasureOverride(Size constraint)
    {
        double room = constraint.Width - 1;
        double size = BaseSize;
        if (!double.IsInfinity(constraint.Width) && room > 0 && !string.IsNullOrEmpty(Block.Text))
        {
            double widest = 0, ppd = 1;
            try { ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch { }
            var face = new Typeface(Block.FontFamily, Block.FontStyle, Block.FontWeight, Block.FontStretch);
            foreach (var word in CenterPanelLayout.Words(Block.Text))
            {
                var ft = new FormattedText(word, CultureInfo.CurrentCulture, Block.FlowDirection, face, BaseSize, Brushes.Black, ppd);
                widest = Math.Max(widest, ft.WidthIncludingTrailingWhitespace);
            }
            size = CenterPanelLayout.FitFontSize(BaseSize, MinSize, widest, room);
        }
        if (Math.Abs(Block.FontSize - size) > 0.01) Block.FontSize = size;
        Block.Measure(constraint);
        return Block.DesiredSize;
    }

    /// <summary>Sets the text of a label that is a TextBlock or a FitText.</summary>
    public static bool TrySet(object? label, string text)
    {
        switch (label) { case FitText f: f.Text = text; return true; case TextBlock t: t.Text = text; return true; default: return false; }
    }

    public static void SetForeground(object? label, Brush brush)
    {
        if (label is FitText f) f.Foreground = brush; else if (label is TextBlock t) t.Foreground = brush;
    }
}
