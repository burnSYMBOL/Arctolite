using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Input;
using Arctolite.Services;
using static Arctolite.UI.Apps.Edges.Input.InputNative;

namespace Arctolite.UI.Apps.Edges.Input;

/// <summary>
/// Arctolite's on-screen keyboard: an iPad-style keyboard in a topmost window that never takes focus, typing
/// into whatever app has it (<see cref="KeyInjector"/>). Letters for the Windows input language, numbers, symbols, a
/// searchable emoji page and a number pad; tap Shift for one capital, double-tap for caps lock; hold a key for its
/// accents and slide to one; swipe down on a key for the small character drawn on it; drag on the space bar (or hold
/// it) to move the text cursor; the clipboard row pastes recent copies; Ctrl, Alt and Win are sticky like Shift.
/// Docked at the bottom of the screen, floating (drag the top bar, resize from the corner) or split for thumbs.
/// All pointer input (touch, pen, mouse) goes through one handler that hit-tests the keys itself, so several fingers
/// can type at once and a finger can slide off a key.
/// </summary>
internal sealed partial class KeyboardWindow : NoActivateWindow
{
    static KeyboardWindow? _instance;
    public static KeyboardWindow Instance => _instance ??= new KeyboardWindow();
    public static bool IsShown => _instance is { IsVisible: true };

    /// <summary>Raised when the keyboard is shown or hidden.</summary>
    public static event Action<bool>? VisibilityChanged;

    readonly Border _card = new() { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1) };
    readonly Grid _layoutRoot = new();
    readonly DockPanel _topBar = new() { Height = 40, LastChildFill = true, Background = Brushes.Transparent };
    readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _note = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 0, 0) };
    readonly Canvas _keys = new() { Background = Brushes.Transparent, ClipToBounds = false };
    readonly Grid _emojiHost = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _tools = new() { Orientation = Orientation.Horizontal };

    KeyLayer _layer = KeyLayer.Letters;
    string _letters = KeyboardLayouts.Qwerty;
    readonly StickyKey _shift = new(), _ctrl = new(), _alt = new(), _win = new();
    readonly TypingAssist _assist = new();
    readonly List<KeyVisual> _visuals = new();
    readonly Dictionary<int, Press> _presses = new();
    bool _typedOnNumbers;
    bool _emojiSearch;
    string _emojiQuery = "";
    string _emojiCategory = "recent";
    readonly DispatcherTimer _noteTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    IntPtr _warnedFor;

    sealed class KeyVisual
    {
        public required KeyDef Key;
        public Rect Rect;
        public required Border Box;
        public required TextBlock Face;
        public TextBlock? Small;
    }

    sealed class Press
    {
        public required KeyVisual Key;
        public Point Start, Last;
        public long T0;
        public bool Flick, Trackpad, Repeating, Done;
        public DispatcherTimer? Hold;
        public AccentPopup? Accents;
        public int AccentIndex = -1;
        public int Repeats;
        // Moving / resizing the floating keyboard.
        public bool Moving, Resizing;
        public RECT StartRect;
        public Point StartScreen;
    }

    KeyboardWindow() : base(framed: true)
    {
        Title = "Arctolite Keyboard";
        AutomationProperties.SetName(this, "Arctolite keyboard");
        _card.BorderBrush = LiquidBrushes.Rim;
        _card.Child = _layoutRoot;
        _layoutRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layoutRoot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        BuildTopBar();
        Grid.SetRow(_topBar, 0);
        _layoutRoot.Children.Add(_topBar);
        var keyArea = new Grid { Margin = new Thickness(6, 0, 6, 6) };
        keyArea.Children.Add(_keys);
        keyArea.Children.Add(_emojiHost);
        Grid.SetRow(keyArea, 1);
        _layoutRoot.Children.Add(keyArea);
        Content = _card;

        _keys.SizeChanged += (_, _) => Relayout();
        _keys.TouchDown += (_, e) => { e.Handled = true; _keys.CaptureTouch(e.TouchDevice); Down(e.TouchDevice.Id, e.GetTouchPoint(_keys).Position); };
        _keys.TouchMove += (_, e) => { e.Handled = true; Move(e.TouchDevice.Id, e.GetTouchPoint(_keys).Position); };
        _keys.TouchUp += (_, e) => { e.Handled = true; _keys.ReleaseTouchCapture(e.TouchDevice); Up(e.TouchDevice.Id, e.GetTouchPoint(_keys).Position); };
        _keys.LostTouchCapture += (_, e) => Cancel(e.TouchDevice.Id);
        _keys.MouseLeftButtonDown += (_, e) => { if (Ui.FromTouch(e)) return; e.Handled = true; _keys.CaptureMouse(); Down(-1, e.GetPosition(_keys)); };
        _keys.MouseMove += (_, e) => { if (Ui.FromTouch(e) || !_presses.ContainsKey(-1)) return; Move(-1, e.GetPosition(_keys)); };
        _keys.MouseLeftButtonUp += (_, e) => { if (Ui.FromTouch(e)) return; e.Handled = true; _keys.ReleaseMouseCapture(); Up(-1, e.GetPosition(_keys)); };

        // The top bar moves the floating keyboard; its corner grip resizes it.
        _topBar.MouseLeftButtonDown += (_, e) => { if (Ui.FromTouch(e) || OnControl(e.OriginalSource)) return; _topBar.CaptureMouse(); StartMove(-1, false); };
        _topBar.MouseMove += (_, e) => { if (!Ui.FromTouch(e)) DragMove(-1); };
        _topBar.MouseLeftButtonUp += (_, _) => { _topBar.ReleaseMouseCapture(); _presses.Remove(-2); };
        _topBar.TouchDown += (_, e) => { if (OnControl(e.OriginalSource) || InputStore.S.Keyboard.Mode != KeyboardMode.Floating) return; e.Handled = true; _topBar.CaptureTouch(e.TouchDevice); StartMove(e.TouchDevice.Id, false); };
        _topBar.TouchMove += (_, e) => { e.Handled = true; DragMove(e.TouchDevice.Id); };
        _topBar.TouchUp += (_, e) => { e.Handled = true; _topBar.ReleaseTouchCapture(e.TouchDevice); _presses.Remove(-1000 - e.TouchDevice.Id); };

        _noteTimer.Tick += (_, _) => { _noteTimer.Stop(); _note.Text = ""; };
        ClipboardRecents.Changed += () => { if (IsVisible) FillStrip(); };
        InputStore.Changed += () => { if (IsVisible) { ApplyAssistSettings(); Relayout(); FillStrip(); } };
        Theme.Changed += () => { if (IsVisible) { Paint(); Relayout(); } };
        IsVisibleChanged += (_, _) => VisibilityChanged?.Invoke(IsVisible);
        ApplyAssistSettings();
    }

    void ApplyAssistSettings()
    {
        _assist.AutoCapitalize = InputStore.S.Keyboard.AutoCapitalize;
        _assist.DoubleSpacePeriod = InputStore.S.Keyboard.DoubleSpacePeriod;
    }

    protected override void GlassChanged() => Paint();

    void Paint()
    {
        _card.Background = CardTint();
        _note.Foreground = Theme.SubText;
        foreach (var v in _visuals) PaintKey(v, false);
    }

    // ───────── showing ─────────

    /// <summary>Shows the keyboard on the screen where typing is going (the focused field's).</summary>
    public static void ShowKeyboard(FocusedField? field = null)
    {
        // 3.21.1: Arctolite's keyboard is off by default: the Windows touch keyboard instead.
        if (!InputStore.OwnKeyboard) { WindowsTouchKeyboard.Show(); return; }
        // Ours is on: it comes first. Windows' own (above every app, so above ours too) is closed.
        if (WindowsTouchKeyboard.IsVisible()) WindowsTouchKeyboard.Hide();
        var k = Instance;
        k._assist.Reset(startOfField: field?.Value is { Length: 0 });
        k._letters = k.LetterLayout();
        if (k._layer is KeyLayer.Emoji) k.SetLayer(KeyLayer.Letters);
        k.ClearModifiers();
        if (InputStore.S.Keyboard.ClipboardRow) ClipboardRecents.Start();
        k.Place(field?.BoundsPx);
        k.ShowQuietly();
        k.Relayout();
        k.FillStrip();
        k.AutoShift();
        InputFeatures.KeyboardShown();
    }

    public static void HideKeyboard()
    {
        if (!InputStore.OwnKeyboard) { WindowsTouchKeyboard.Hide(); return; }
        if (_instance is null || !_instance.IsVisible) return;
        _instance.CancelAll();
        _instance.Hide();
    }

    /// <summary>3.21.1: closes Arctolite's own keyboard whatever the setting says (it was just switched off).</summary>
    internal static void HideOwn()
    {
        if (_instance is null || !_instance.IsVisible) return;
        _instance.CancelAll();
        _instance.Hide();
    }

    public static void Toggle(FocusedField? field = null)
    {
        if (!InputStore.OwnKeyboard) { WindowsTouchKeyboard.Toggle(); return; }
        if (IsShown) HideKeyboard(); else ShowKeyboard(field ?? FocusTracker.Instance.Current);
    }

    /// <summary>The letter layout: the chosen one, else the foreground app's Windows input language.</summary>
    string LetterLayout()
    {
        var chosen = InputStore.S.Keyboard.Layout;
        if (!string.IsNullOrEmpty(chosen)) return chosen;
        return KeyboardLayouts.ForCulture(ForegroundCulture()?.Name);
    }

    static CultureInfo? ForegroundCulture()
    {
        try
        {
            var hkl = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out _));
            return CultureInfo.GetCultureInfo((int)((long)hkl & 0xFFFF));
        }
        catch { return null; }
    }

    /// <summary>The letter layouts of the user's installed Windows input languages (for the layout button).</summary>
    static List<string> InstalledLayouts()
    {
        var list = new List<string>();
        try
        {
            int n = GetKeyboardLayoutList(0, null);
            var hkls = new IntPtr[Math.Max(n, 0)];
            if (n > 0) GetKeyboardLayoutList(n, hkls);
            foreach (var h in hkls)
            {
                try { var id = KeyboardLayouts.ForCulture(CultureInfo.GetCultureInfo((int)((long)h & 0xFFFF)).Name); if (!list.Contains(id)) list.Add(id); }
                catch { }
            }
        }
        catch { }
        if (list.Count <= 1) list = KeyboardLayouts.LetterLayouts.Select(l => l.Id).ToList();
        return list;
    }

    /// <summary>Puts the window where the mode says, on the monitor of <paramref name="fieldPx"/>.</summary>
    void Place(Rect? fieldPx)
    {
        var (mon, work, scale) = TargetMonitor(fieldPx);
        var s = InputStore.S.Keyboard;
        if (s.Mode == KeyboardMode.Floating)
        {
            int w = (int)(760 * s.FloatScale * scale), h = (int)(320 * s.FloatScale * scale);
            int x = double.IsNaN(s.FloatX) ? work.Left + (work.W - w) / 2 : (int)s.FloatX;
            int y = double.IsNaN(s.FloatY) ? work.Bottom - h - (int)(24 * scale) : (int)s.FloatY;
            // Keep it on the screen (the saved place may be from another monitor setup).
            var (_, w2, _) = MonitorAt(x + w / 2, y + h / 2);
            x = Math.Clamp(x, w2.Left, Math.Max(w2.Left, w2.Right - w));
            y = Math.Clamp(y, w2.Top, Math.Max(w2.Top, w2.Bottom - h));
            _card.CornerRadius = new CornerRadius(18);
            PlacePx(x, y, w, h);
        }
        else
        {
            int h = (int)Math.Clamp(mon.H * s.DockedHeight, 230 * scale, 470 * scale);
            _card.CornerRadius = new CornerRadius(16, 16, 0, 0);
            PlacePx(work.Left, work.Bottom - h, work.W, h);
        }
    }

    // ───────── top bar ─────────

    /// <summary>Whether a press in the top bar is on a button or a chip (not the empty bar that moves the keyboard).</summary>
    bool OnControl(object source)
    {
        for (var d = source as DependencyObject; d is not null && d != _topBar; d = VisualTreeHelper.GetParent(d))
            if (d is GlassButton || d is Border { Cursor: { } c } && c == Cursors.Hand) return true;
        return false;
    }

    GlassButton ToolButton(string glyph, string name, Action act, bool text = false)
    {
        var b = text ? new GlassButton(null, glyph) : new GlassButton(glyph, null, circle: true, glyphSize: 14);
        b.Width = text ? double.NaN : 34; b.Height = 34; b.MinWidth = 34; b.MinHeight = 34;
        b.Margin = new Thickness(4, 3, 0, 3);
        b.Focusable = false;
        b.ToolTip = name;
        AutomationProperties.SetName(b, name);
        b.Click += act;
        return b;
    }

    GlassButton? _layoutButton;

    void BuildTopBar()
    {
        _tools.Margin = new Thickness(0, 0, 6, 0);
        _layoutButton = ToolButton("EN", "Keyboard layout", CycleLayout, text: true);
        _tools.Children.Add(_layoutButton);
        _tools.Children.Add(ToolButton("", "Dictate", () => _ = DictationController.Toggle()));
        _tools.Children.Add(ToolButton("", "Handwriting", () => HandwritingWindow.ShowPad(FocusTracker.Instance.Current)));
        _tools.Children.Add(ToolButton("", "Dock, float or split", CycleMode));
        _tools.Children.Add(ToolButton("", "Hide keyboard", () => { InputFeatures.KeyboardDismissed(); HideKeyboard(); }));
        DockPanel.SetDock(_tools, Dock.Right);
        _topBar.Children.Add(_tools);
        var sv = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly, Focusable = false };
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(_strip);
        line.Children.Add(_note);
        sv.Content = line;
        _topBar.Children.Add(sv);
    }

    void CycleMode()
    {
        InputStore.Update(s => s.Keyboard.Mode = s.Keyboard.Mode switch
        {
            KeyboardMode.Docked => KeyboardMode.Floating,
            KeyboardMode.Floating => KeyboardMode.Split,
            _ => KeyboardMode.Docked,
        });
        Place(FocusTracker.Instance.Current?.BoundsPx);
        Relayout();
        Note(InputStore.S.Keyboard.Mode switch { KeyboardMode.Floating => "Floating: drag the top bar to move it, the corner to resize it", KeyboardMode.Split => "Split keyboard", _ => "Docked" });
    }

    void CycleLayout()
    {
        var list = InstalledLayouts();
        int i = list.IndexOf(_letters);
        _letters = list[(i + 1) % list.Count];
        InputStore.Update(s => s.Keyboard.Layout = _letters);
        SetLayer(KeyLayer.Letters);
        Note(KeyboardLayouts.NameOf(_letters));
    }

    void Note(string text)
    {
        _note.Text = text;
        _noteTimer.Stop();
        _noteTimer.Start();
    }

    /// <summary>The strip above the keys: recent clipboard text (tap to paste), or emoji search results.</summary>
    void FillStrip()
    {
        _strip.Children.Clear();
        if (_layoutButton is not null) _layoutButton.Text = _letters switch { KeyboardLayouts.Azerty => "FR", KeyboardLayouts.Qwertz => "DE", KeyboardLayouts.Spanish => "ES", KeyboardLayouts.Nordic => "SV", KeyboardLayouts.DanishNorwegian => "DA", KeyboardLayouts.Russian => "RU", _ => "EN" };
        if (_emojiSearch)
        {
            var query = Chip("🔍 " + (_emojiQuery.Length == 0 ? "Search emoji" : _emojiQuery), null);
            _strip.Children.Add(query);
            foreach (var e in EmojiCatalog.Search(_emojiQuery, 30)) _strip.Children.Add(Chip(e.Char, () => TypeEmoji(e.Char), emoji: true));
            _strip.Children.Add(Chip("Done", () => { _emojiSearch = false; SetLayer(KeyLayer.Emoji); }));
            return;
        }
        if (!InputStore.S.Keyboard.ClipboardRow) return;
        foreach (var t in ClipboardRecents.Recent.Take(6))
        {
            var text = t;
            var oneLine = text.Replace("\r", " ").Replace("\n", " ");
            _strip.Children.Add(Chip("📋 " + (oneLine.Length > 28 ? oneLine[..28] + "…" : oneLine), () => ClipboardRecents.Paste(text)));
        }
    }

    FrameworkElement Chip(string text, Action? act, bool emoji = false)
    {
        var tb = new TextBlock { Text = text, FontSize = emoji ? 20 : 13, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center };
        if (emoji) tb.FontFamily = new FontFamily("Segoe UI Emoji");
        var b = new Border { Child = tb, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(6, 4, 0, 4), CornerRadius = new CornerRadius(12), Background = Theme.GlassFill, Cursor = Cursors.Hand };
        AutomationProperties.SetName(b, text);
        if (act is not null) Tap(b, act);
        return b;
    }

    /// <summary>A tap (mouse, pen or touch) that doesn't fire when the finger moved to scroll.</summary>
    static void Tap(UIElement el, Action act)
    {
        Point down = default;
        el.PreviewTouchDown += (_, e) => down = e.GetTouchPoint(null).Position;
        el.PreviewTouchUp += (_, e) => { if ((e.GetTouchPoint(null).Position - down).Length < 12) { e.Handled = true; act(); } };
        el.MouseLeftButtonDown += (_, e) => { if (!Ui.FromTouch(e)) { down = e.GetPosition(null); e.Handled = true; } };
        el.MouseLeftButtonUp += (_, e) => { if (!Ui.FromTouch(e) && (e.GetPosition(null) - down).Length < 12) { e.Handled = true; act(); } };
    }

    // ───────── layout ─────────

    void SetLayer(KeyLayer layer)
    {
        _layer = layer;
        _typedOnNumbers = false;
        if (layer != KeyLayer.Emoji) _emojiSearch = false;
        Relayout();
        FillStrip();
    }

    void Relayout()
    {
        if (!IsLoaded && !IsVisible) return;
        EnsureGrip();
        foreach (var p in _presses.Values) { p.Hold?.Stop(); p.Accents?.Close(); }
        _presses.Clear();
        _keys.Children.Clear();
        _visuals.Clear();
        bool emojiPage = _layer == KeyLayer.Emoji && !_emojiSearch;
        _emojiHost.Visibility = emojiPage ? Visibility.Visible : Visibility.Collapsed;
        _keys.Visibility = emojiPage ? Visibility.Collapsed : Visibility.Visible;
        if (emojiPage) { BuildEmojiPage(); return; }
        double W = _keys.ActualWidth, H = _keys.ActualHeight;
        if (W < 50 || H < 50) return;
        var layout = KeyboardLayouts.For(_layer == KeyLayer.Emoji ? KeyLayer.Letters : _layer, _letters);
        int rows = layout.Rows.Count;
        double gap = Math.Clamp(W / 160, 4, 8);
        double rowH = H / rows;
        bool split = InputStore.S.Keyboard.Mode == KeyboardMode.Split && _layer != KeyLayer.NumPad && W > 700;
        double numpadW = _layer == KeyLayer.NumPad ? Math.Min(W, H * 1.6) : W;
        double x0 = (W - numpadW) / 2;
        for (int r = 0; r < rows; r++)
        {
            double y = r * rowH;
            if (split)
            {
                var (left, right) = KeyboardLayouts.SplitRow(layout.Rows[r]);
                double half = W * 0.36;
                PlaceRow(left, 0, y, half, rowH, gap);
                PlaceRow(right, W - half, y, half, rowH, gap);
            }
            else PlaceRow(layout.Rows[r], x0, y, numpadW, rowH, gap);
        }
        RefreshFaces();
    }

    void PlaceRow(IReadOnlyList<KeyDef> row, double x, double y, double width, double height, double gap)
    {
        double units = row.Sum(k => k.Width);
        if (units <= 0) return;
        double unit = width / units;
        foreach (var k in row)
        {
            var rect = new Rect(x + gap / 2, y + gap / 2, Math.Max(4, k.Width * unit - gap), Math.Max(4, height - gap));
            x += k.Width * unit;
            var face = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Text, TextAlignment = TextAlignment.Center };
            var grid = new Grid();
            grid.Children.Add(face);
            TextBlock? small = null;
            if (k.Secondary is not null && _layer == KeyLayer.Letters)
            {
                small = new TextBlock { Text = k.Secondary, FontSize = Math.Max(9, rect.Height * 0.2), Foreground = Theme.SubText, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) };
                grid.Children.Add(small);
            }
            var box = new Border { Width = rect.Width, Height = rect.Height, CornerRadius = new CornerRadius(Math.Min(10, rect.Height / 5)), Child = grid, IsHitTestVisible = false };
            Canvas.SetLeft(box, rect.X);
            Canvas.SetTop(box, rect.Y);
            AutomationProperties.SetName(box, k.Kind == KeyKind.Char ? k.Text : k.Kind.ToString());
            var v = new KeyVisual { Key = k, Rect = rect, Box = box, Face = face, Small = small };
            PaintKey(v, false);
            _visuals.Add(v);
            _keys.Children.Add(box);
        }
    }

    bool ShiftOn => _shift.Active;

    void RefreshFaces()
    {
        var culture = CultureInfo.CurrentCulture;
        foreach (var v in _visuals)
        {
            var k = v.Key;
            double size = v.Rect.Height * (k.Kind == KeyKind.Char ? 0.42 : 0.3);
            v.Face.FontSize = Math.Clamp(size, 11, 30);
            v.Face.Text = k.Kind switch
            {
                KeyKind.Char => k.Face(ShiftOn, culture),
                KeyKind.Shift => _shift.State == StickyState.Locked ? "⇪" : "⇧",
                KeyKind.Space => _presses.Values.Any(p => p.Trackpad) ? "◀  ▶" : KeyboardLayouts.NameOf(_letters).Split(' ')[0],
                _ => k.Label,
            };
            if (k.Kind == KeyKind.Space) v.Face.FontSize = Math.Clamp(v.Rect.Height * 0.24, 10, 15);
            bool lit = k.Kind switch
            {
                KeyKind.Shift => _shift.State != StickyState.Off,
                KeyKind.Ctrl => _ctrl.Active,
                KeyKind.Alt => _alt.Active,
                KeyKind.Win => _win.Active,
                _ => false,
            };
            PaintKey(v, lit);
        }
    }

    void PaintKey(KeyVisual v, bool lit, bool pressed = false)
    {
        bool special = v.Key.Kind != KeyKind.Char && v.Key.Kind != KeyKind.Space;
        bool light = !Theme.IsDark;
        Color fill = lit ? Theme.Accent
            : pressed ? (light ? Color.FromArgb(0xFF, 0xC8, 0xCC, 0xD4) : Color.FromArgb(0xC0, 0x6A, 0x6F, 0x7A))
            : special ? (light ? Color.FromArgb(0x90, 0xB4, 0xBA, 0xC6) : Color.FromArgb(0x70, 0x30, 0x34, 0x3E))
            : (light ? Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x88, 0x5A, 0x5E, 0x6A));
        v.Box.Background = new SolidColorBrush(fill);
        v.Box.BorderBrush = new SolidColorBrush(light ? Color.FromArgb(0x30, 0, 0, 0) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
        v.Box.BorderThickness = new Thickness(0, 0, 0, 1);
        v.Face.Foreground = lit ? Theme.OnAccent : Theme.Text;
        bool dim = _presses.Values.Any(p => p.Trackpad) && v.Key.Kind != KeyKind.Space;
        v.Box.Opacity = dim ? 0.35 : 1;
    }

    KeyVisual? HitTest(Point p)
    {
        foreach (var v in _visuals) if (v.Rect.Contains(p)) return v;
        // In a gap: the nearest key (fingers land between keys).
        KeyVisual? best = null;
        double bestD = 14;
        foreach (var v in _visuals)
        {
            double dx = Math.Max(0, Math.Max(v.Rect.Left - p.X, p.X - v.Rect.Right));
            double dy = Math.Max(0, Math.Max(v.Rect.Top - p.Y, p.Y - v.Rect.Bottom));
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d < bestD) { bestD = d; best = v; }
        }
        return best;
    }

    // ───────── pointer handling ─────────

    static long Now => Environment.TickCount64;

    void Down(int id, Point p)
    {
        var v = HitTest(p);
        if (v is null) return;
        if (_presses.TryGetValue(id, out var old)) Finish(old, p, commit: false);
        var press = new Press { Key = v, Start = p, Last = p, T0 = Now };
        _presses[id] = press;
        if (InputStore.S.Keyboard.Sounds) KeySound.Play();
        var k = v.Key;
        switch (k.Kind)
        {
            case KeyKind.Shift: _shift.Press(Now); RefreshFaces(); press.Done = true; return;
            case KeyKind.Ctrl: _ctrl.Press(Now); RefreshFaces(); press.Done = true; return;
            case KeyKind.Alt: _alt.Press(Now); RefreshFaces(); press.Done = true; return;
            case KeyKind.Win: _win.Press(Now); RefreshFaces(); press.Done = true; return;
        }
        PaintKey(v, false, pressed: true);
        bool repeats = k.Kind is KeyKind.Backspace or KeyKind.Left or KeyKind.Right or KeyKind.Up or KeyKind.Down;
        bool accents = k.Kind == KeyKind.Char && AccentMap.Has(k.Text);
        if (repeats || accents || k.Kind == KeyKind.Space)
        {
            press.Hold = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(k.Kind == KeyKind.Space ? CursorTrackpad.HoldMs : 430) };
            press.Hold.Tick += (_, _) => Held(press);
            press.Hold.Start();
        }
    }

    void Held(Press press)
    {
        var k = press.Key.Key;
        if (press.Done) { press.Hold?.Stop(); return; }
        if (k.Kind == KeyKind.Space)
        {
            press.Hold?.Stop();
            if (!press.Flick && CursorTrackpad.ShouldStart(press.Last.X - press.Start.X, press.Last.Y - press.Start.Y, Now - press.T0)) StartTrackpad(press);
            return;
        }
        if (k.Kind == KeyKind.Char)
        {
            press.Hold?.Stop();
            if (press.Flick) return;
            var list = AccentMap.For(k.Text, ShiftOn, CultureInfo.CurrentCulture);
            if (list.Count == 0) return;
            press.Accents = new AccentPopup(list, Theme.IsDark);
            var tl = _keys.PointToScreen(press.Key.Rect.TopLeft);
            var br = _keys.PointToScreen(press.Key.Rect.BottomRight);
            press.Accents.ShowAbove(tl, br, Scale);
            press.AccentIndex = press.Accents.IndexAtScreen(_keys.PointToScreen(press.Last));
            press.Accents.Select(press.AccentIndex);
            return;
        }
        // Auto-repeat (backspace and arrows): faster after the first, whole words after a while.
        press.Repeating = true;
        press.Hold!.Interval = TimeSpan.FromMilliseconds(65);
        press.Repeats++;
        bool words = k.Kind == KeyKind.Backspace && press.Repeats > 22;
        Activate(k, wordWise: words);
    }

    void StartTrackpad(Press press)
    {
        press.Trackpad = true;
        _trackpad.Reset();
        RefreshFaces();
    }

    readonly CursorTrackpad _trackpad = new();

    void Move(int id, Point p)
    {
        if (!_presses.TryGetValue(id, out var press) || press.Done) return;
        var delta = p - press.Last;
        press.Last = p;
        var k = press.Key.Key;
        if (press.Accents is not null)
        {
            int i = press.Accents.IndexAtScreen(_keys.PointToScreen(p));
            if (i != press.AccentIndex) { press.AccentIndex = i; press.Accents.Select(i); }
            return;
        }
        if (k.Kind == KeyKind.Space)
        {
            if (!press.Trackpad && CursorTrackpad.ShouldStart(p.X - press.Start.X, p.Y - press.Start.Y, 0)) { press.Hold?.Stop(); StartTrackpad(press); }
            if (press.Trackpad)
            {
                var (sx, sy) = _trackpad.Feed(delta.X, delta.Y);
                var mods = _shift.Active ? Mods.Shift : Mods.None; // shift + trackpad selects
                if (sx != 0) KeyInjector.Press(sx > 0 ? KeyInjector.VK_RIGHT : KeyInjector.VK_LEFT, mods, Math.Abs(sx));
                if (sy != 0) KeyInjector.Press(sy > 0 ? KeyInjector.VK_DOWN : KeyInjector.VK_UP, mods, Math.Abs(sy));
                if (sx != 0 || sy != 0) _assist.Reset();
            }
            return;
        }
        // Swipe down on a key with a small character → that character.
        if (k.Kind == KeyKind.Char && k.Secondary is not null && _layer == KeyLayer.Letters)
        {
            bool flick = p.Y - press.Start.Y > Math.Max(16, press.Key.Rect.Height * 0.35) && Math.Abs(p.X - press.Start.X) < press.Key.Rect.Width;
            if (flick != press.Flick)
            {
                press.Flick = flick;
                press.Key.Face.Text = flick ? k.Secondary : k.Face(ShiftOn, CultureInfo.CurrentCulture);
                if (flick) press.Hold?.Stop();
            }
        }
    }

    void Up(int id, Point p)
    {
        if (!_presses.TryGetValue(id, out var press)) return;
        _presses.Remove(id);
        Finish(press, p, commit: true);
    }

    void Cancel(int id)
    {
        if (!_presses.TryGetValue(id, out var press)) return;
        _presses.Remove(id);
        Finish(press, press.Last, commit: false);
    }

    void CancelAll()
    {
        foreach (var id in _presses.Keys.ToList()) Cancel(id);
    }

    void Finish(Press press, Point p, bool commit)
    {
        press.Hold?.Stop();
        var k = press.Key.Key;
        switch (k.Kind)
        {
            case KeyKind.Shift: _shift.Release(); RefreshFaces(); return;
            case KeyKind.Ctrl: _ctrl.Release(); RefreshFaces(); return;
            case KeyKind.Alt: _alt.Release(); RefreshFaces(); return;
            case KeyKind.Win: _win.Release(); RefreshFaces(); return;
        }
        PaintKey(press.Key, false);
        if (press.Accents is not null)
        {
            var pick = press.AccentIndex >= 0 ? press.Accents.Items[press.AccentIndex] : null;
            press.Accents.Close();
            if (commit && pick is not null) TypeText(pick);
            RefreshFaces();
            return;
        }
        if (press.Trackpad) { RefreshFaces(); return; }
        if (!commit || press.Repeating) return;
        if (press.Flick && k.Secondary is not null) { TypeText(k.Secondary, literal: true); RefreshFaces(); return; }
        Activate(k);
    }

    // ───────── what keys do ─────────

    Mods HeldMods(bool includeShift)
    {
        var m = Mods.None;
        if (includeShift && _shift.Active) m |= Mods.Shift;
        if (_ctrl.Active) m |= Mods.Ctrl;
        if (_alt.Active) m |= Mods.Alt;
        if (_win.Active) m |= Mods.Win;
        return m;
    }

    void ConsumeModifiers()
    {
        _shift.Consume(); _ctrl.Consume(); _alt.Consume(); _win.Consume();
    }

    void ClearModifiers()
    {
        _shift.Set(StickyState.Off); _ctrl.Set(StickyState.Off); _alt.Set(StickyState.Off); _win.Set(StickyState.Off);
    }

    void Activate(KeyDef k, bool wordWise = false)
    {
        WarnIfElevated();
        switch (k.Kind)
        {
            case KeyKind.Char:
                TypeText(k.Output(ShiftOn, CultureInfo.CurrentCulture));
                break;
            case KeyKind.Space:
                if (_emojiSearch) { _emojiQuery += " "; FillStrip(); break; }
                if (HeldMods(false) != Mods.None) { KeyInjector.Press(KeyInjector.VK_SPACE, HeldMods(true)); ConsumeModifiers(); break; }
                if (_assist.Space(Now) == AssistAction.PeriodForDoubleSpace) { KeyInjector.Press(KeyInjector.VK_BACK); KeyInjector.Type(". "); }
                else KeyInjector.Type(" ");
                if (_layer is KeyLayer.Numbers or KeyLayer.Symbols && _typedOnNumbers) { SetLayer(KeyLayer.Letters); }
                ConsumeModifiers();
                break;
            case KeyKind.Backspace:
                if (_emojiSearch) { if (_emojiQuery.Length > 0) _emojiQuery = _emojiQuery[..^1]; FillStrip(); break; }
                KeyInjector.Press(KeyInjector.VK_BACK, HeldMods(true) | (wordWise ? Mods.Ctrl : Mods.None));
                _assist.Backspace();
                ConsumeModifiers();
                break;
            case KeyKind.Enter:
                if (_emojiSearch) { _emojiSearch = false; SetLayer(KeyLayer.Emoji); break; }
                bool submit = HeldMods(false) == Mods.None; // Ctrl/Alt+Enter are commands, not "done" (Shift may be the automatic capital)
                KeyInjector.Press(KeyInjector.VK_RETURN, HeldMods(true));
                _assist.Typed("\n");
                ConsumeModifiers();
                if (submit) InputFeatures.FieldSubmitted();
                break;
            case KeyKind.Tab: KeyInjector.Press(KeyInjector.VK_TAB, HeldMods(true)); _assist.Reset(); ConsumeModifiers(); break;
            case KeyKind.Esc: KeyInjector.Press(KeyInjector.VK_ESCAPE, HeldMods(true)); ConsumeModifiers(); break;
            case KeyKind.Left: Arrow(KeyInjector.VK_LEFT); break;
            case KeyKind.Right: Arrow(KeyInjector.VK_RIGHT); break;
            case KeyKind.Up: Arrow(KeyInjector.VK_UP); break;
            case KeyKind.Down: Arrow(KeyInjector.VK_DOWN); break;
            case KeyKind.Layer when k.Target is { } t: SetLayer(t); return;
            case KeyKind.Globe: CycleLayout(); return;
            case KeyKind.Hide: InputFeatures.KeyboardDismissed(); HideKeyboard(); return;
            case KeyKind.Clipboard:
                if (ClipboardRecents.Recent.Count > 0) ClipboardRecents.Paste(ClipboardRecents.Recent[0]);
                else KeyInjector.Chord(Mods.Ctrl, 'v');
                Note(ClipboardRecents.Recent.Count > 0 ? "Pasted. Your recent copies are above the keys." : "Pasted");
                break;
        }
        AutoShift();
        RefreshFaces();
    }

    void Arrow(ushort vk)
    {
        KeyInjector.Press(vk, HeldMods(true));
        _assist.Reset();
        // Arrows keep a held (locked) shift for selecting; a one-tap shift selects once.
        _ctrl.Consume(); _alt.Consume(); _win.Consume(); _shift.Consume();
    }

    void TypeText(string s, bool literal = false)
    {
        if (_emojiSearch) { _emojiQuery += s.ToLowerInvariant(); FillStrip(); ConsumeModifiers(); RefreshFaces(); return; }
        var mods = HeldMods(false);
        if (mods != Mods.None && s.Length == 1)
        {
            if (_shift.Active) mods |= Mods.Shift;
            KeyInjector.Chord(mods, char.ToLowerInvariant(s[0]));
            _assist.Reset();
        }
        else
        {
            KeyInjector.Type(s);
            _assist.Typed(s);
        }
        if (_layer is KeyLayer.Numbers or KeyLayer.Symbols) _typedOnNumbers = true;
        ConsumeModifiers();
        // On the numbers page an apostrophe goes back to letters (as on the iPad).
        if (!literal && s == "'" && _layer == KeyLayer.Numbers) SetLayer(KeyLayer.Letters);
        AutoShift();
        RefreshFaces();
    }

    void TypeEmoji(string e)
    {
        KeyInjector.Type(e);
        InputStore.S.Keyboard.RecentEmoji = EmojiCatalog.AddRecent(InputStore.S.Keyboard.RecentEmoji, e);
        InputStore.SaveQuietly();
    }

    /// <summary>Capital at the start of a sentence: lights Shift for one letter.</summary>
    void AutoShift()
    {
        if (_layer == KeyLayer.Letters && _shift.State == StickyState.Off && _assist.WantsCapital) _shift.Set(StickyState.Once);
    }

    void WarnIfElevated()
    {
        var fg = GetForegroundWindow();
        if (fg == _warnedFor) return;
        _warnedFor = fg;
        if (ForegroundIsElevatedOverUs()) Note("This app runs as administrator, so Windows doesn't let the keyboard type into it.");
    }

    // ───────── floating: move and resize ─────────

    void StartMove(int id, bool resize)
    {
        if (InputStore.S.Keyboard.Mode != KeyboardMode.Floating) return;
        GetCursorPos(out var c);
        _presses[id < 0 ? -2 : -1000 - id] = new Press { Key = _visuals.FirstOrDefault() ?? new KeyVisual { Key = KeyDef.Char(" "), Box = new Border(), Face = new TextBlock() }, Moving = !resize, Resizing = resize, StartRect = RectPx, StartScreen = new Point(c.X, c.Y), Done = true };
    }

    void DragMove(int id)
    {
        if (!_presses.TryGetValue(id < 0 ? -2 : -1000 - id, out var p) || !(p.Moving || p.Resizing)) return;
        GetCursorPos(out var c);
        int dx = (int)(c.X - p.StartScreen.X), dy = (int)(c.Y - p.StartScreen.Y);
        var r = p.StartRect;
        if (p.Moving)
        {
            MovePx(r.Left + dx, r.Top + dy);
            InputStore.S.Keyboard.FloatX = r.Left + dx;
            InputStore.S.Keyboard.FloatY = r.Top + dy;
        }
        else
        {
            double scale = Math.Clamp((r.W + dx) / (760.0 * Scale), 0.6, 1.5);
            int w = (int)(760 * scale * Scale), h = (int)(320 * scale * Scale);
            PlacePx(r.Left, r.Top, w, h);
            InputStore.S.Keyboard.FloatScale = scale;
        }
        _saveSoon ??= new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, (_, _) => { _saveSoon?.Stop(); InputStore.SaveQuietly(); }, Dispatcher);
        _saveSoon.Stop();
        _saveSoon.Start();
    }

    DispatcherTimer? _saveSoon;
}
