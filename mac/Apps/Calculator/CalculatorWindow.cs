using System.Globalization;
using System.Net.Http;
using Arctolite.Core.Apps.Calculator;
using CurrencyRates = Arctolite.Core.Apps.Calculator.CurrencyRates;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>
/// The calculator window. The iPhone layout: the number at the top right, big round keys below (grey digits, light
/// grey AC ± %, operators in the accent colour). Wide windows get the scientific keys on the left; the history tape slides in at the
/// right; the converter swaps the display for two unit rows that follow what you type. Keyboard: digits and
/// + − * / ^ % ( ) !, Return, Esc (clear), Delete (last digit), ⌦ (C), ⌘C / ⌘V, ⌥− or F9 (±), ⌘Y (history), ⌘E (write the sum), ⌘1–8 (the pages).
/// </summary>
public sealed partial class CalculatorWindow : AppWindow
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    /// <summary>For the off-screen checks: answers instead of the internet.</summary>
    internal static Func<Task<string>>? FetchRates { get; set; }
    const string CurrencyId = "currency";
    const double HistoryWidth = CalcKeypadLayout.HistoryWidth;

    /// <summary>One key on the keypad: what it says, how it looks and what it does.</summary>
    sealed record KeyDef(string Label, KeyStyle Style, Action Act, int Span = 1, string? Name = null, Func<bool>? Selected = null,
        Func<string>? Text = null, string? Hot = null);

    readonly CalculatorSettings _s;
    readonly List<HistoryItem> _history;
    readonly CalculatorBrain _brain = new();
    bool _second;
    bool? _scientificShown;

    readonly Grid _main = new();
    readonly Grid _keypad = new();
    readonly List<(CalcKey key, KeyDef def)> _keys = new();
    int _keyRows, _keyCols;

    // Calculator display.
    readonly TextBlock _display = new();
    readonly TextBlock _expression = new();
    readonly TextBlock _indicators = new();

    // Converter.
    // The categories as a grid of equal chips (columns from CalcConverterLayout), the from/to panels, the swap button.
    readonly UniformGrid _categoryGrid = new();
    readonly List<(Border chip, TextBlock label)> _chips = new();
    readonly Grid _panels = new();
    Border? _categoryMenu;
    Grid? _convHost;
    FrameworkElement? _swap;
    readonly List<(Grid row, FrameworkElement pill, FrameworkElement value)> _unitRows = new();
    CalcConverterLayout.Decision? _convShown;
    readonly TextBlock _fromValue = new(), _toValue = new(), _fromUnit = new(), _toUnit = new(), _fromName = new(), _toName = new();
    readonly TextBlock _rateStatus = new();
    CurrencyRates? _rates;
    DateTimeOffset _ratesFetched;
    bool _ratesLoading, _ratesFailed;

    // History.
    readonly Border _historyPanel = new();
    readonly StackPanel _historyList = new();
    bool _historyDocked;

    GlassButton? _modeButton, _historyButton, _moreButton;

    public CalculatorWindow() : base(CalculatorApp.Info, LoadLook(), 460, 780)
    {
        _s = AppHost.Load<CalculatorSettings>(CalculatorApp.Info);
        _history = AppHost.Load<List<HistoryItem>>(CalculatorApp.Info, "history.json");
        _brain.Radians = _s.Radians;
        _brain.Memory = CalcValue.TryParseInvariant(_s.Memory);
        _brain.Computed += OnComputed;
        MinWidth = 340;
        MinHeight = 480;

        _pagesButton = AddAction("sf:square.grid.2x2", "Kinds of calculator", ShowPages);
        _modeButton = AddAction("", "Converter", ToggleConverter);
        _historyButton = AddAction(Glyph.History, "History", () => ShowHistory(!_s.ShowHistory));
        _moreButton = AddAction(Glyph.More, "More", ShowMoreMenu);

        Body.ColumnDefinitions.Add(new ColumnDefinition());
        Body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Body.Children.Add(_main);
        Body.Children.Add(_historyPanel);
        Body.SizeChanged += (_, _) => Responsive();
        _keypad.SizeChanged += (_, _) => LayoutKeys();
        _keypad.Margin = new Thickness(14, 4, 14, 16);

        BuildAll();
        LookChanged += BuildAll;
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnText, RoutingStrategies.Tunnel);
        Bar = new MenuBar(() => Sheets.IsOpen)
            .Add("View", new("Basic", () => Keypad(CalcLayout.Basic), Key.D1), new("Scientific", () => Keypad(CalcLayout.Scientific), Key.D2), new("Automatic Keypad", () => Keypad(CalcLayout.Auto)),
                new("Convert Units and Currencies", () => SetConverter(true), Key.D3), new("Notepad", () => Go(CalcPage.Notepad), Key.D4), new("Programmer", () => Go(CalcPage.Programmer), Key.D5), new("Reverse Polish", () => Go(CalcPage.Rpn), Key.D6), new("Graph", () => Go(CalcPage.Graph), Key.D7), new("Everyday Sums", () => Go(CalcPage.Tools), Key.D8), new("-"),
                new("Write the Sum by Hand", () => StartEdit(), Key.E), new("Constants…", ShowConstants, Key.K), new("Quick Sum…", QuickSum), new("Keep on Top", () => KeepOnTop(!_s.OnTop), Key.T, KeyModifiers.Meta | KeyModifiers.Alt), new("-"),
                new("Show or Hide History", () => ShowHistory(!_s.ShowHistory), Key.Y), new("Search the History", FindInHistory, Key.F));
        Sheets.AllClosed += () => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => FocusManager?.Focus(null));
        Closed += (_, _) => { _view?.Leave(); Save(); };
        Topmost = _s.OnTop && !MacApp.Headless;
        if (_s.Converter || _s.Page == CalcPage.Notepad) _ = LoadRatesAsync(false);
        WireEverywhere();
    }

    /// <summary>The menu bar and its ⌘ keys.</summary>
    public MenuBar Bar { get; }

    /// <summary>A keypad from the menu bar: out of the converter, and that one.</summary>
    void Keypad(CalcLayout l)
    {
        SetConverter(false);
        SetLayout(l);
    }

    void FindInHistory()
    {
        if (!HasTape) return;
        if (!_s.ShowHistory) ShowHistory(true);
        Dispatcher.BeginInvoke(() => _historySearch.Focus());
    }

    /// <summary>The operator keys' colour from the "Button colour" setting (null: the live accent).</summary>
    internal Color? OperatorFill => CalcKeyPaint.Fill(_s.KeyColour, _s.KeyCustomColour) is { } c ? Color.FromRgb(c.R, c.G, c.B) : null;

    void SetKeyColour(CalcKeyColour c, string? custom = null)
    {
        _s.KeyColour = c;
        if (custom is not null) _s.KeyCustomColour = custom;
        Save();
        Refresh();
    }

    async Task PickKeyColour()
    {
        var before = (_s.KeyColour, _s.KeyCustomColour);
        var ok = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Button colour", "The colour of ÷ × − + ="));
            var pick = new ColorPicker(Hex(_s.KeyCustomColour));
            pick.ColorChanged += c => SetKeyColour(CalcKeyColour.Custom, c);
            s.Children.Add(pick);
            var no = new GlassButton(null, "Cancel");
            var go = new GlassButton(null, "Done", accent: true);
            no.Click += () => done(null);
            go.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(no, go));
            return s;
        }, 460);
        if (ok != true) { (_s.KeyColour, _s.KeyCustomColour) = before; Save(); Refresh(); }
        else SetKeyColour(CalcKeyColour.Custom, Hex(_s.KeyCustomColour));
    }

    static AppLook LoadLook() => AppHost.Load<CalculatorSettings>(CalculatorApp.Info).Look;

    void Save()
    {
        _s.Memory = _brain.Memory?.ToString();
        _s.Radians = _brain.Radians;
        AppHost.Save(CalculatorApp.Info, _s);
    }

    // ───────── building ─────────

    /// <summary>Builds (or rebuilds after a look change) the display, keypad and history in the current colours.</summary>
    void BuildAll()
    {
        foreach (var b in new[] { _pagesButton, _modeButton, _historyButton, _moreButton }) b?.SetForeground(P.Text);
        TitleText.Text = PageName;
        StopEdit();
        _view?.Leave();
        _view = null;
        bool away = _s.Converter || _s.Page != CalcPage.Keys;
        if (_modeButton is not null)
        {
            _modeButton.GlyphText = away ? "sf:plus.forwardslash.minus" : "";
            _modeButton.ToolTip = away ? "Calculator" : "Converter";
            AutomationProperties.SetName(_modeButton, away ? "Calculator" : "Unit and currency converter");
        }

        _main.Children.Clear();
        _main.RowDefinitions.Clear();
        _main.ColumnDefinitions.Clear();
        _convHost = null;
        _convShown = null;
        _keypad.Margin = new Thickness(14, 4, 14, 16);
        Grid.SetColumn(_keypad, 0);
        if (_s.Page != CalcPage.Keys)
        {
            _main.Children.Add(_view = MakePage());
            BuildHistoryPanel();
            Responsive();
            return;
        }
        _main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_s.Converter ? 1.25 : 1, GridUnitType.Star) });
        _main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2.2, GridUnitType.Star) });
        // The keys first: even if building the display/converter ever failed, the keypad would still be there.
        Grid.SetRow(_keypad, 1);
        _main.Children.Add(_keypad);
        try
        {
            if (_s.Converter) _main.Children.Add(_convHost = BuildConverter());
            else _main.Children.Add(BuildDisplay());
        }
        catch (Exception ex) { Log.Error("Arctolite Calculator", ex); }

        BuildHistoryPanel();
        // Every rebuild (switching Calculator ⇄ Converter, a new look) lays the keypad out again for the window's size.
        _scientificShown = null;
        Responsive();
        Refresh();
        // …and once more after layout, in case the size wasn't known yet.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { Responsive(); LayoutKeys(); });
    }

    FrameworkElement BuildDisplay()
    {
        var host = new Grid { Background = Brushes.Transparent, Margin = new Thickness(26, 0, 26, 0), ClipToBounds = true };
        host.RowDefinitions.Add(new RowDefinition());
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // These are reused from the last display (Calculator → Converter → Calculator, or a look change): take them out
        // of the old one first, or adding them throws and leaves the window with no display and no keys.
        Detach(_indicators);
        Detach(_expression);
        _indicators.FontFamily = Skin.UiFont;
        _indicators.FontSize = Skin.Fs(14);
        _indicators.FontWeight = FontWeights.SemiBold;
        _indicators.Foreground = P.SubText;
        _indicators.VerticalAlignment = VerticalAlignment.Top;
        _indicators.Margin = new Thickness(0, 6, 0, 0);
        host.Children.Add(_indicators);

        _expression.FontFamily = Skin.UiFont;
        _expression.FontSize = Skin.Fs(20);
        _expression.Foreground = P.SubText;
        _expression.HorizontalAlignment = HorizontalAlignment.Right;
        _expression.TextAlignment = TextAlignment.Right;
        _expression.TextTrimming = TextTrimming.None;
        var sum = new DockPanel { MinHeight = 36 };
        var pencil = IconButton(Glyph.Edit, "Write the sum by hand", () => StartEdit());
        pencil.Margin = new Thickness(-10, 0, 6, 0);
        pencil.ToolTip = "Write or change the sum (⌘E)";
        DockPanel.SetDock(pencil, Dock.Left);
        sum.Children.Add(pencil);
        _expression.VerticalAlignment = VerticalAlignment.Center;
        _expression.Background = Brushes.Transparent;
        sum.Children.Add(_expression);
        _sumRow = sum;
        Grid.SetRow(sum, 1);
        host.Children.Add(sum);

        _display.FontFamily = Skin.DisplayFont;
        _display.FontWeight = FontWeights.Light;
        _display.Foreground = P.Text;
        Detach(_display);
        var box = new Viewbox { Child = _display, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetRow(box, 2);
        host.Children.Add(box);
        AutomationProperties.SetName(host, "Display");
        AutomationProperties.SetLiveSetting(_display, AutomationLiveSetting.Polite);

        host.SizeChanged += (_, _) => _display.FontSize = Math.Clamp(host.ActualHeight * 0.5, 40, 128);
        Gestures(host, () => CopyValue(_brain.Value));
        return host;
    }

    /// <summary>Takes an element out of its old parent (they're reused when the window is rebuilt).</summary>
    static void Detach(FrameworkElement e)
    {
        switch (e.Parent)
        {
            case Panel p: p.Children.Remove(e); break;
            case Decorator d: d.Child = null; break;
            case Viewbox v: v.Child = null; break;
            case ContentControl c: c.Content = null; break;
        }
    }

    /// <summary>A click copies the number; a right-click opens Copy / Paste; a sideways drag deletes the last digit (like on an iPhone).</summary>
    internal void Gestures(FrameworkElement area, Action tap, Action? swipe = null)
    {
        Point? start = null; UI.Touch.SetDrags(area, true);
        area.Cursor = Cursors.Hand;
        area.PointerPressed += (_, e) => { if (e.GetCurrentPoint(area).Properties.IsLeftButtonPressed) { start = e.GetPosition(area); e.Handled = true; } };
        area.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; DisplayMenu(null); return; }
            if (start is not { } s) return;
            start = null;
            e.Handled = true;
            double dx = e.GetPosition(area).X - s.X, dy = e.GetPosition(area).Y - s.Y;
            if (Math.Abs(dx) > 36 && Math.Abs(dx) > Math.Abs(dy) * 1.5) { if (swipe is not null) swipe(); else if (_editing is null && _brain.Back()) Refresh(); }
            else if (_editing is null && ReferenceEquals(e.Source, _expression) && Math.Abs(dx) < 12) StartEdit();
            else if (Math.Abs(dx) < 12 && Math.Abs(dy) < 12) tap();
        };
    }

    void DisplayMenu(FrameworkElement? anchor) => ShowMenu(new MenuItemSpec[]
    {
        new(Glyph.Copy, "Copy", CopyCurrent, !_brain.IsError),
        new("", "Paste", Paste),
        new(Glyph.Edit, "Write the sum by hand", () => StartEdit(), _s.Page == CalcPage.Keys && !_s.Converter, Hint: "⌘E"),
    }, anchor);

    // ───────── keypad ─────────

    /// <summary>Picks the keypad and history placement that suit the window's size (see <see cref="CalcKeypadLayout"/>).</summary>
    void Responsive()
    {
        if (_modeButton is not null) _modeButton.IsVisible = Body.ActualWidth is <= 0 or >= 380;
        if (_view is not null) { _historyDocked = Body.ActualWidth >= CalcKeypadLayout.DockHistoryMinWidth; PlaceHistory(); _main.MaxWidth = double.PositiveInfinity; return; }
        if (Body.ActualWidth <= 0) { if (_scientificShown is null) BuildKeypad(false); return; }
        bool? forced = _s.Layout == CalcLayout.Auto ? null : _s.Layout == CalcLayout.Scientific;
        var d = CalcKeypadLayout.Decide(Body.ActualWidth, Body.ActualHeight, _s.Converter, forced, _s.ShowHistory);
        _historyDocked = d.HistoryDocked;
        PlaceHistory();
        if (d.Scientific != _scientificShown) BuildKeypad(d.Scientific);
        // The basic keypad stays a comfortable column on wide windows (round keys, not stretched ones); the converter
        // spreads across the whole window.
        _main.MaxWidth = d.MaxWidth;
        if (_s.Converter) ArrangeConverter(Body.ActualWidth - (d.HistoryDocked ? HistoryWidth : 0), Body.ActualHeight);
    }

    void BuildKeypad(bool scientific)
    {
        _scientificShown = scientific;
        _brain.EntryLimit = scientific ? 16 : 12;
        _brain.MaxDigits = scientific ? 16 : 12;
        _keypad.Children.Clear();
        _keypad.RowDefinitions.Clear();
        _keypad.ColumnDefinitions.Clear();
        _keys.Clear();
        var rows = scientific ? ScientificRows() : BasicRows();
        _keyRows = rows.Count;
        _keyCols = rows[0].Sum(k => k.Span);
        for (int c = 0; c < _keyCols; c++) _keypad.ColumnDefinitions.Add(new ColumnDefinition());
        for (int r = 0; r < _keyRows; r++) _keypad.RowDefinitions.Add(new RowDefinition());
        for (int r = 0; r < rows.Count; r++)
        {
            int c = 0;
            foreach (var def in rows[r])
            {
                var key = new CalcKey(def.Label, def.Style, KeyColors.For(def.Style, P.IsLight, false, OperatorFill), def.Name) { Wide = def.Span > 1 };
                key.Click += () => { if (_editing is not null) EditKey(def); else { def.Act(); Refresh(); } };
                Grid.SetRow(key, r);
                Grid.SetColumn(key, c);
                Grid.SetColumnSpan(key, def.Span);
                _keypad.Children.Add(key);
                _keys.Add((key, def));
                c += def.Span;
            }
        }
        LayoutKeys();
        Refresh();
    }

    /// <summary>Sizes the keys: circles on the basic keypad, capsules on the scientific one, with even gaps.</summary>
    void LayoutKeys()
    {
        if (_keyCols == 0 || _keypad.ActualWidth <= 0 || _keypad.ActualHeight <= 0) return;
        double cellW = _keypad.ActualWidth / _keyCols, cellH = _keypad.ActualHeight / _keyRows;
        bool sci = _scientificShown == true;
        double gap = Math.Clamp(Math.Min(cellW, cellH) * (sci ? 0.14 : 0.12), 4, 18);
        foreach (var (key, def) in _keys)
        {
            double h = Math.Max(0, cellH - gap);
            double w = sci ? cellW * def.Span - gap : Math.Min(h, cellW - gap) + cellW * (def.Span - 1);
            if (!sci) h = Math.Min(h, cellW - gap);
            key.Width = Math.Max(0, w);
            key.Height = Math.Max(0, h);
            key.HorizontalAlignment = HorizontalAlignment.Center;
            key.VerticalAlignment = VerticalAlignment.Center;
        }
    }

    KeyDef Digit(int d) => new(d.ToString(CultureInfo.InvariantCulture), KeyStyle.Digit, () => _brain.Digit(d), Hot: d.ToString(CultureInfo.InvariantCulture));
    KeyDef Op(string label, CalcOp op, string name, string hot) => new(label, KeyStyle.Operator, () => _brain.Binary(op), Name: name, Selected: () => _brain.HighlightedOp == op, Hot: hot);

    List<KeyDef[]> BasicRows() => new()
    {
        new[]
        {
            new KeyDef("AC", KeyStyle.Function, _brain.Clear, Name: "Clear", Text: () => _brain.ShowsAllClear ? "AC" : "C"),
            new KeyDef("±", KeyStyle.Function, _brain.ToggleSign, Name: "Plus minus"),
            new KeyDef("%", KeyStyle.Function, _brain.Percent, Name: "Percent", Hot: "%"),
            Op("÷", CalcOp.Divide, "Divide", "/÷"),
        },
        new[] { Digit(7), Digit(8), Digit(9), Op("×", CalcOp.Multiply, "Multiply", "*×xX") },
        new[] { Digit(4), Digit(5), Digit(6), Op("−", CalcOp.Subtract, "Minus", "-−") },
        new[] { Digit(1), Digit(2), Digit(3), Op("+", CalcOp.Add, "Plus", "+") },
        new[]
        {
            Digit(0) with { Span = 2 },
            new KeyDef(".", KeyStyle.Digit, _brain.Point, Name: "Decimal point", Hot: ".,"),
            new KeyDef("=", KeyStyle.Operator, _brain.Equals, Name: "Equals", Hot: "="),
        },
    };

    List<KeyDef[]> ScientificRows()
    {
        var basic = BasicRows();
        KeyDef F(string label, CalcFunc f, string? name = null, string? hot = null) => new(label, KeyStyle.Science, () => _brain.Apply(f), Name: name ?? label, Hot: hot);
        KeyDef S(string label, Action act, string? name = null, Func<bool>? selected = null, string? hot = null) => new(label, KeyStyle.Science, act, Name: name ?? label, Selected: selected, Hot: hot);
        KeyDef B(string label, CalcOp op, string name, string? hot = null) => new(label, KeyStyle.Science, () => _brain.Binary(op), Name: name, Selected: () => _brain.HighlightedOp == op, Hot: hot);
        bool inv = _second;
        var sci = new List<KeyDef[]>
        {
            new[]
            {
                S("(", _brain.OpenParen, "Open bracket", hot: "("), S(")", _brain.CloseParen, "Close bracket", hot: ")"),
                S("mc", () => { _brain.MemoryClear(); Save(); }, "Memory clear"),
                S("m+", () => { _brain.MemoryAdd(); Save(); }, "Memory add"),
                S("m−", () => { _brain.MemorySubtract(); Save(); }, "Memory subtract"),
                S("mr", _brain.MemoryRecall, "Memory recall", () => _brain.Memory is not null),
            },
            new[]
            {
                S("2nd", () => { _second = !_second; BuildKeypad(true); }, "Second functions", () => _second),
                F("x²", CalcFunc.Square, "Square"), F("x³", CalcFunc.Cube, "Cube"), B("xʸ", CalcOp.Power, "Power", "^"),
                inv ? F("2ˣ", CalcFunc.Pow2, "Two to the power") : F("eˣ", CalcFunc.Exp, "e to the power"),
                inv ? F("|x|", CalcFunc.Abs, "Absolute value") : F("10ˣ", CalcFunc.Pow10, "Ten to the power"),
            },
            new[]
            {
                F("1/x", CalcFunc.Reciprocal, "Reciprocal"), F("²√x", CalcFunc.Sqrt, "Square root"), F("³√x", CalcFunc.Cbrt, "Cube root"),
                B("ʸ√x", CalcOp.Root, "Y-th root"),
                inv ? B("logᵧ", CalcOp.LogBase, "Log base y") : F("ln", CalcFunc.Ln, "Natural log"),
                inv ? F("log₂", CalcFunc.Log2, "Log base 2") : F("log₁₀", CalcFunc.Log10, "Log base 10"),
            },
            new[]
            {
                F("x!", CalcFunc.Factorial, "Factorial", "!"),
                inv ? F("sin⁻¹", CalcFunc.Asin, "Arc sine") : F("sin", CalcFunc.Sin, "Sine"),
                inv ? F("cos⁻¹", CalcFunc.Acos, "Arc cosine") : F("cos", CalcFunc.Cos, "Cosine"),
                inv ? F("tan⁻¹", CalcFunc.Atan, "Arc tangent") : F("tan", CalcFunc.Tan, "Tangent"),
                S("e", () => _brain.Enter(CalcMath.E, "e"), "e"),
                B("EE", CalcOp.EE, "Times ten to the power"),
            },
            new[]
            {
                new KeyDef("Rad", KeyStyle.Science, () => { _brain.Radians = !_brain.Radians; Save(); }, Name: "Radians or degrees",
                    Text: () => _brain.Radians ? "Deg" : "Rad"),
                inv ? F("sinh⁻¹", CalcFunc.Asinh, "Inverse hyperbolic sine") : F("sinh", CalcFunc.Sinh, "Hyperbolic sine"),
                inv ? F("cosh⁻¹", CalcFunc.Acosh, "Inverse hyperbolic cosine") : F("cosh", CalcFunc.Cosh, "Hyperbolic cosine"),
                inv ? F("tanh⁻¹", CalcFunc.Atanh, "Inverse hyperbolic tangent") : F("tanh", CalcFunc.Tanh, "Hyperbolic tangent"),
                S("π", () => _brain.Enter(CalcMath.Pi, "π"), "Pi"),
                S("Rand", () => _brain.Enter(CalcMath.Random()), "Random number"),
            },
        };
        for (int i = 0; i < sci.Count; i++) sci[i] = sci[i].Concat(basic[i]).ToArray();
        return sci;
    }

    // ───────── state → screen ─────────

    /// <summary>Shows the brain's state: the number, the expression, the keys' labels and highlights, the conversion.</summary>
    void Refresh()
    {
        if (_view is not null) return;
        _display.Text = _editing is not null ? LiveAnswer() : Tidy(_brain.Display);
        AutomationProperties.SetName(_display, _display.Text);
        var expr = _brain.Expression;
        int max = Math.Max(12, (int)(Math.Max(200, _main.ActualWidth - 100) / (Skin.Fs(20) * 0.55)));
        _expression.Text = expr.Length > max ? "…" + expr[^(max - 1)..] : expr;
        var ind = new List<string>();
        if (_brain.Radians && _scientificShown == true) ind.Add("Rad");
        if (_brain.Memory is not null) ind.Add("M");
        if (_brain.OpenParens > 0) ind.Add(new string('(', Math.Min(_brain.OpenParens, 5)));
        _indicators.Text = string.Join("   ", ind);
        foreach (var (key, def) in _keys)
        {
            if (def.Text is not null) key.Label = def.Text();
            key.SetColors(KeyColors.For(def.Style, P.IsLight, def.Selected?.Invoke() ?? false, OperatorFill));
            // A dark accent would melt into the dark window.
            if (def.Style == KeyStyle.Operator) { key.BorderThickness = new Thickness(1); key.BorderBrush = OperatorFill is null ? P.AccentOutline : null; }
        }
        if (_s.Converter) RefreshConversion();
    }

    void OnComputed(string expression, CalcValue result)
    {
        Tape(new HistoryItem { Expression = expression, Result = result.ToString() });
    }

    static readonly object HistoryFileGate = new();

    /// <summary>Writes history.json in the background (a copy of the list; one write at a time).</summary>
    void SaveHistory()
    {
        ShowStatus();
        var copy = _history.Select(h => new HistoryItem { Expression = h.Expression, Result = h.Result, When = h.When, Shown = h.Shown }).ToList();
        _ = Task.Run(() => { lock (HistoryFileGate) AppHost.Save(CalculatorApp.Info, copy, "history.json"); });
    }

    // ───────── keyboard ─────────

    bool Busy => Sheets.IsOpen || Menu.IsOpen;

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Busy) return;
        if (e.Source is TextBox && e.Source == _editing && e.KeyModifiers == KeyModifiers.Meta && e.Key == Key.E) { StopEdit(); Refresh(); e.Handled = true; return; }
        if (Bar.Handle(e)) return;
        bool cmd = e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        // Typing in a box (the history search): its keys are its own; Esc clears the search, then leaves it.
        if (e.Source is TextBox box)
        {
            if (box == _editing) { EditBoxKey(e); return; }
            if (e.Key == Key.Escape && box == _historySearch)
            {
                e.Handled = true;
                if (box.Text is { Length: > 0 }) box.Text = "";
                else FocusManager?.Focus(null);
            }
            else if (cmd && _view is not null && e.Key is Key.N or Key.P or Key.F) e.Handled = _view!.Press(e);
            return;
        }
        if (_view is not null)
        {
            if (cmd && e.Key == Key.V) { Paste(); e.Handled = true; }
            else if (_view.Press(e)) e.Handled = true;
            else if (cmd && e.Key == Key.C && _view.CopyText is { Length: > 0 } text) { CopyText(text); e.Handled = true; }
            return;
        }
        Action? act = null;
        string? flash = null;
        switch (e.Key)
        {
            case Key.Enter: act = _brain.Equals; flash = "="; break;
            case Key.Escape: act = _brain.ResetAll; break;
            case Key.Back: act = () => _brain.Back(); break;
            case Key.Delete or Key.Clear: act = () => { if (!_brain.ShowsAllClear) _brain.Clear(); else _brain.ResetAll(); }; break;
            case Key.F9: act = _brain.ToggleSign; break;
            case Key.OemMinus when e.KeyModifiers == KeyModifiers.Alt: act = _brain.ToggleSign; break;
            case Key.C when cmd: CopyCurrent(); e.Handled = true; return;
            case Key.V when cmd: Paste(); e.Handled = true; return;
        }
        if (act is null) return;
        e.Handled = true;
        FlashKey(flash);
        act();
        Refresh();
    }

    void OnText(object? sender, TextInputEventArgs e)
    {
        if (e.Handled || Busy || string.IsNullOrEmpty(e.Text) || e.Source is TextBox) return;
        if (Keyboard.Modifiers.HasFlag(KeyModifiers.Meta) || Keyboard.Modifiers.HasFlag(KeyModifiers.Control)) return;
        if (_view is not null) { e.Handled = _view.Write(e.Text); return; }
        bool any = false;
        foreach (var ch in e.Text)
        {
            Action? act = ch switch
            {
                >= '0' and <= '9' => () => _brain.Digit(ch - '0'),
                '.' or ',' => _brain.Point,
                '+' => () => _brain.Binary(CalcOp.Add),
                '-' or '−' => () => _brain.Binary(CalcOp.Subtract),
                '*' or 'x' or 'X' or '×' => () => _brain.Binary(CalcOp.Multiply),
                '/' or '÷' => () => _brain.Binary(CalcOp.Divide),
                '^' when !_s.Converter => () => _brain.Binary(CalcOp.Power),
                '%' => _brain.Percent,
                '(' when !_s.Converter => _brain.OpenParen,
                ')' when !_s.Converter => _brain.CloseParen,
                '!' when !_s.Converter => () => _brain.Apply(CalcFunc.Factorial),
                '=' => _brain.Equals,
                'p' when !_s.Converter => () => _brain.Enter(CalcMath.Pi, "π"),
                _ => null,
            };
            if (act is null) continue;
            FlashKey(ch.ToString());
            act();
            any = true;
        }
        if (!any) return;
        e.Handled = true;
        Refresh();
    }

    void FlashKey(string? hot)
    {
        if (hot is null) return;
        foreach (var (key, def) in _keys)
            if (def.Hot is not null && def.Hot.Contains(hot, StringComparison.Ordinal)) { key.Flash(fire: false); return; }
    }

    // ───────── clipboard ─────────

    void CopyCurrent()
    {
        if (_view is not null) { if (_view.CopyText is { Length: > 0 } t) CopyText(t); return; }
        if (_s.Converter && ConvertedValue() is { } c) CopyValue(c);
        else CopyValue(_brain.Value);
    }

    void CopyValue(CalcValue v)
    {
        if (_brain.IsError) return;
        var text = CalcFormat.Format(v, 16, grouping: false);
        _ = Ui.Copy(this, text);
        Toast("Copied " + text);
    }

    /// <summary>Pastes a number, or works out a pasted expression ("12*(3+4)").</summary>
    async void Paste()
    {
        string text = "";
        try { if (Clipboard is { } c) text = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c) ?? ""; }
        catch (Exception ex) { Log.Warn("Calculator paste: " + ex.Message); }
        text = text.Trim();
        if (_view is not null && text.Length is > 0 and < 100_000) { _view.Paste(text); return; }
        if (text.Length is 0 or > 400) { Toast("There's no number to paste"); return; }
        if (CalcFormat.ParseNumber(text) is { } number) { _brain.Enter(number); Refresh(); return; }
        if (!TakeSum(text)) Toast("That isn't a number or a sum");
    }

    // ───────── menu and settings ─────────

    void ShowMoreMenu()
    {
        string Check(bool on) => on ? Glyph.Check : "";
        var items = new List<MenuItemSpec>();
        if (_s.Page != CalcPage.Keys) { }
        else if (!_s.Converter)
        {
            items.Add(new(Check(_s.Layout == CalcLayout.Auto), "Automatic keypad", () => SetLayout(CalcLayout.Auto), Hint: "Scientific when wide"));
            items.Add(new(Check(_s.Layout == CalcLayout.Basic), "Basic", () => SetLayout(CalcLayout.Basic)));
            items.Add(new(Check(_s.Layout == CalcLayout.Scientific), "Scientific", () => SetLayout(CalcLayout.Scientific)));
            items.Add(new(Check(!_brain.Radians), "Degrees", () => { _brain.Radians = false; Save(); Refresh(); }));
            items.Add(new(Check(_brain.Radians), "Radians", () => { _brain.Radians = true; Save(); Refresh(); }));
        }
        else if (_s.Category == CurrencyId)
        {
            items.Add(new(Glyph.Refresh, "Update exchange rates", () => _ = LoadRatesAsync(true)));
            items.Add(new(Check(_s.OnlineRates), "Update rates once a day", () => SetOnline(!_s.OnlineRates)));
        }
        if (_s.Page is CalcPage.Keys or CalcPage.Programmer or CalcPage.Rpn)
        {
            items.Add(new(Glyph.Copy, "Copy", CopyCurrent));
            items.Add(new("", "Paste", Paste));
        }
        if (_s.Page == CalcPage.Keys && !_s.Converter) items.Add(new(Glyph.Edit, "Write the sum by hand", () => StartEdit(), Hint: "⌘E"));
        items.Add(new(Check(_s.OnTop), "Keep on top", () => KeepOnTop(!_s.OnTop)));
        if (HasTape)
        {
            items.Add(new(Check(_s.KeyColour == CalcKeyColour.Orange), "Button colour: Orange (default)", () => SetKeyColour(CalcKeyColour.Orange)));
            items.Add(new(Check(_s.KeyColour == CalcKeyColour.Accent), "Button colour: Accent", () => SetKeyColour(CalcKeyColour.Accent)));
            items.Add(new(Check(_s.KeyColour == CalcKeyColour.Custom), "Button colour: Custom…", () => Dispatcher.BeginInvoke(() => _ = PickKeyColour())));
        }
        items.AddRange(LookMenuItems(_s.Look, SetAppLook));
        items.Add(new(Glyph.Settings, "Settings…", ShowSettings, Hint: "⌘,"));
        if (HasTape || _s.Converter)
        {
            items.Add(new(Glyph.Download, "Save the history…", () => _ = SaveTape(), _history.Count > 0));
            items.Add(new(Glyph.Delete, "Clear history", ClearHistory, _history.Count > 0, Danger: true));
        }
        ShowMenu(items, _moreButton);
    }

    public void ShowSettings() => _ = SettingsSheet(_s.Look, l => { _s.Look = l; Save(); }, s =>
    {
        s.Children.Add(SettingsCaption("Keypad"));
        var layout = new ChoiceChips(["Automatic", "Basic", "Scientific"], (int)_s.Layout);
        layout.SelectionChanged += i => SetLayout((CalcLayout)i);
        s.Children.Add(layout);
        s.Children.Add(SettingsCaption("Decimals in answers"));
        int?[] places = [null, 0, 2, 3, 4, 6];
        var decimals = new ChoiceChips(["All", "0", "2", "3", "4", "6"], Math.Max(0, Array.IndexOf(places, _s.Places)));
        decimals.SelectionChanged += i => { _s.Places = places[i]; Save(); Refresh(); };
        s.Children.Add(decimals);
        s.Children.Add(SwitchRow("Thousands separators", "1,234,567 instead of 1234567", _s.Separators, on => { _s.Separators = on; Save(); Refresh(); (_view as NotepadView)?.Again(); FillHistory(); }));
        s.Children.Add(SwitchRow("Keep the window on top", "Above the windows of other apps", _s.OnTop, KeepOnTop));
        s.Children.Add(SettingsCaption("Colour of ÷ × − + ="));
        var colour = new ChoiceChips(["Orange", "Accent", "Custom"], (int)_s.KeyColour);
        var own = new ColorPicker(Hex(_s.KeyCustomColour)) { IsVisible = _s.KeyColour == CalcKeyColour.Custom, Margin = new Thickness(0, 8, 0, 0) };
        own.ColorChanged += c => SetKeyColour(CalcKeyColour.Custom, c);
        colour.SelectionChanged += i => { own.IsVisible = i == 2; SetKeyColour((CalcKeyColour)i); };
        s.Children.Add(colour);
        s.Children.Add(own);
        EverywhereSettings(s);
        s.Children.Add(SettingsCaption("Going online"));
        s.Children.Add(SwitchRow("Exchange rates from the internet", "Once a day while you convert currencies, from open.er-api.com. Nothing about you is sent.", _s.OnlineRates, SetOnline));
    });

    static string Hex(string? c) { var x = Skin.Parse(c ?? CalcKeyPaint.OrangeHex, Color.FromRgb(0xFF, 0x9F, 0x0A)); return $"#{x.R:X2}{x.G:X2}{x.B:X2}"; }

    void SetOnline(bool on)
    {
        _s.OnlineRates = on;
        Save();
        if (on && _s.Page == CalcPage.Notepad) _ = LoadRatesAsync(false);
        if (on && _s.Converter && _s.Category == CurrencyId) _ = LoadRatesAsync(false);
        Refresh();
    }

    void SetLayout(CalcLayout layout)
    {
        _s.Layout = layout;
        Save();
        Responsive();
    }

    void SetAppLook(AppLook look)
    {
        _s.Look = look;
        Save();
        SetLook(look);
    }

    // ───────── history ─────────

    void ShowHistory(bool show)
    {
        if (!HasTape && !_s.Converter) { Toast("The history belongs to the keypads"); return; }
        _s.ShowHistory = show;
        Save();
        Responsive();
    }

    void PlaceHistory()
    {
        bool tape = HasTape || _s.Converter;
        if (_historyButton is not null) _historyButton.IsVisible = tape;
        _historyPanel.Visibility = _s.ShowHistory && tape ? Visibility.Visible : Visibility.Collapsed;
        _historyButton?.SetAccent(_s.ShowHistory);
        if (_historyButton is not null && !_s.ShowHistory) { _historyButton.SetRest(Brushes.Transparent); _historyButton.SetForeground(P.Text); }
        if (_historyDocked)
        {
            Grid.SetColumn(_historyPanel, 1);
            Grid.SetColumnSpan(_historyPanel, 1);
            _historyPanel.Margin = new Thickness(0, 0, 14, 16);
            _historyPanel.BoxShadow = default;
            _historyPanel.Background = P.Card;
        }
        else
        {
            // A narrow window: the tape floats over the keypad's right side.
            Grid.SetColumn(_historyPanel, 0);
            Grid.SetColumnSpan(_historyPanel, 2);
            _historyPanel.Margin = new Thickness(0, 0, 10, 12);
            _historyPanel.BoxShadow = Ui.Shadow(30, 6, 0x59);
            _historyPanel.Background = P.Card; // solid, over the keys
        }
        _historyPanel.Width = Math.Min(HistoryWidth, Math.Max(260, Body.ActualWidth - 20));
    }

    void BuildHistoryPanel()
    {
        _historyPanel.Background = P.Card;
        _historyPanel.CornerRadius = new CornerRadius(22);
        _historyPanel.HorizontalAlignment = HorizontalAlignment.Right;
        _historyPanel.Width = HistoryWidth;
        var dock = new DockPanel();
        var header = new DockPanel { Margin = new Thickness(18, 12, 8, 6) };
        var close = IconButton(Glyph.Close, "Close history", () => ShowHistory(false));
        var clear = IconButton(Glyph.Delete, "Clear history", ClearHistory);
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(clear, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(clear);
        header.Children.Add(Text("History", 20, weight: FontWeights.SemiBold));
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        var search = SearchBox();
        DockPanel.SetDock(search, Dock.Top);
        dock.Children.Add(search);
        Detach(_historyList);
        var scroll = new ScrollViewer { Content = _historyList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8, 0, 8, 12) };
        dock.Children.Add(scroll);
        _historyPanel.Child = dock;
        FillHistory();
        PlaceHistory();
    }

    readonly TextBox _historySearch = new() { Text = "", BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0), MinHeight = 40, FontSize = 15 };
    TextBlock? _historyHint;

    /// <summary>The search field over the tape (Ctrl+F): finds calculations by numbers or symbols, as you type.</summary>
    FrameworkElement SearchBox()
    {
        Detach(_historySearch);
        if (!_historySearch.Classes.Contains("plain")) _historySearch.Classes.Add("plain");
        _historySearch.Foreground = P.Text;
        _historySearch.CaretBrush = P.Text;
        _historySearch.FontFamily = Skin.UiFont;
        _historySearch.SelectionBrush = Skin.AccentBrush;
        AutomationProperties.SetName(_historySearch, "Search the history");
        _historyHint = Text("Search (numbers, + − × ÷)", 15, sub: true);
        _historyHint.IsHitTestVisible = false;
        _historyHint.Margin = new Thickness(8, 0, 0, 0);
        _historyHint.Visibility = _historySearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var icon = Ui.Icon(Glyph.Search, 15, P.SubText);
        icon.Margin = new Thickness(12, 0, 2, 0);
        var clear = IconButton(Glyph.Close, "Clear the search", () => { _historySearch.Text = ""; _historySearch.Focus(); }, 40);
        clear.Visibility = _historySearch.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var field = new Grid();
        field.Children.Add(_historyHint);
        field.Children.Add(_historySearch);
        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(clear, Dock.Right);
        row.Children.Add(icon);
        row.Children.Add(clear);
        row.Children.Add(field);
        var frame = new Border { Child = row, Margin = new Thickness(14, 0, 14, 6), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), BorderBrush = P.Line, MinHeight = Skin.MinTarget };
        _historySearch.TextChanged -= OnHistorySearch;
        _historySearch.TextChanged += OnHistorySearch;
        void Clear(object? _, TextChangedEventArgs __) => clear.Visibility = _historySearch.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _historySearch.TextChanged += Clear;
        frame.Unloaded += (_, _) => _historySearch.TextChanged -= Clear;
        _historySearch.GotFocus += (_, _) => frame.BorderBrush = Skin.AccentBrush;
        _historySearch.LostFocus += (_, _) => frame.BorderBrush = P.Line;
        return frame;
    }

    void OnHistorySearch(object? sender, TextChangedEventArgs e)
    {
        if (_historyHint is not null) _historyHint.Visibility = _historySearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        FillHistory();
    }

    void FillHistory()
    {
        _historyList.Children.Clear();
        var query = _historySearch.Text.Trim();
        if (query.Length > 0 && _history.Count > 0)
        {
            var found = CalcHistory.Filter(_history, h => h.Expression, h => CalcFormat.Format(CalcValue.TryParseInvariant(h.Result) ?? CalcValue.Zero, 16), query);
            if (found.Count == 0)
            {
                var none = Text("No calculations match “" + query + "”", 15, sub: true, wrap: true);
                none.Margin = new Thickness(16, 24, 16, 0);
                none.TextAlignment = TextAlignment.Center;
                _historyList.Children.Add(none);
                return;
            }
            var count = Text(found.Count == 1 ? "1 calculation" : $"{found.Count} calculations", 13, sub: true, weight: FontWeights.SemiBold);
            count.Margin = new Thickness(10, 8, 10, 4);
            _historyList.Children.Add(count);
            foreach (var item in found) _historyList.Children.Add(HistoryRow(item));
            return;
        }
        if (_history.Count == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(16, 48, 16, 0), HorizontalAlignment = HorizontalAlignment.Center };
            var icon = Ui.Icon(Glyph.History, 40, P.SubText);
            empty.Children.Add(icon);
            var t = Text("No calculations yet", 17, sub: true);
            t.Margin = new Thickness(0, 14, 0, 4);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(t);
            var t2 = Text("Your answers appear here. Click one to use it again.", 14, sub: true, wrap: true);
            t2.TextAlignment = TextAlignment.Center;
            empty.Children.Add(t2);
            _historyList.Children.Add(empty);
            return;
        }
        DateTime? day = null;
        foreach (var item in _history.Take(CalcHistory.MaxItems))
        {
            if (day != item.When.Date)
            {
                day = item.When.Date;
                var label = day == DateTime.Today ? "Today" : day == DateTime.Today.AddDays(-1) ? "Yesterday" : day.Value.ToString("d MMMM yyyy", CultureInfo.CurrentCulture);
                var h = Text(label, 13, sub: true, weight: FontWeights.SemiBold);
                h.Margin = new Thickness(10, 14, 10, 4);
                _historyList.Children.Add(h);
            }
            _historyList.Children.Add(HistoryRow(item));
        }
    }

    FrameworkElement HistoryRow(HistoryItem item)
    {
        var value = CalcValue.TryParseInvariant(item.Result) ?? CalcValue.Zero;
        var resultText = item.Shown ?? Tidy(CalcFormat.Format(value, 16));
        var row = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 10, 12, 10), Background = Brushes.Transparent, Cursor = Cursors.Hand, MinHeight = 56 };
        var stack = new StackPanel();
        var expr = Text(item.Expression, 15, sub: true, wrap: true);
        expr.TextAlignment = TextAlignment.Right;
        expr.HorizontalAlignment = HorizontalAlignment.Right;
        stack.Children.Add(expr);
        var res = Text("= " + resultText, 24);
        res.HorizontalAlignment = HorizontalAlignment.Right;
        stack.Children.Add(res);
        row.Child = stack;
        AutomationProperties.SetName(row, $"{item.Expression} equals {resultText}");
        row.PointerEntered += (_, _) => row.Background = P.CardHover;
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        row.OnClick(() => UseHistory(item, value, asCalculation: false));
        // Right-click or the ⋯ button: everything you can do with it.
        void Menu(FrameworkElement anchor) => ShowMenu(new MenuItemSpec[]
        {
            new(Glyph.Forward, "Use the answer", () => UseHistory(item, value, asCalculation: false)),
            new("\uE8EF", "Use the calculation", () => UseHistory(item, value, asCalculation: true)),
            new(Glyph.Edit, "Change the calculation", () => { StartEdit(item.Expression); if (!_historyDocked) ShowHistory(false); }, item.Shown is null),
            new(Glyph.Copy, "Copy answer", () => CopyText(item.Shown ?? CalcFormat.Format(value, 16, grouping: false))),
            new(Glyph.Copy, "Copy calculation", () => { _ = Ui.Copy(this, item.Expression + " = " + resultText); Toast("Copied"); }),
            new(Glyph.Delete, "Delete", () => DeleteHistory(item), Danger: true),
        }, anchor);
        row.OnRightClick(() => Menu(row));
        var more = IconButton(Glyph.More, "More for this calculation", () => { }, 40);
        more.Click += () => Menu(more);
        more.VerticalAlignment = VerticalAlignment.Top;
        // The expression line is a button of its own: it brings back the whole calculation.
        expr.Cursor = Cursors.Hand;
        expr.ToolTip = "Click to use the calculation";
        expr.OnClick(() => UseHistory(item, value, asCalculation: true));
        var grid = new DockPanel();
        DockPanel.SetDock(more, Dock.Left);
        row.Child = null;
        grid.Children.Add(more);
        grid.Children.Add(stack);
        row.Child = grid;
        return row;
    }

    /// <summary>
    /// Brings a calculation back: its answer as the number on the display, or — "use the calculation" — the answer
    /// standing for its whole calculation in brackets, so you can go on from it ("(12 × 3) + 4").
    /// </summary>
    void UseHistory(HistoryItem item, CalcValue value, bool asCalculation)
    {
        if (_view is not null) { _view.Paste(item.Shown is { } sh ? sh.Split(" (")[0] : item.Result); if (!_historyDocked) ShowHistory(false); return; }
        StopEdit();
        if (asCalculation && item.Shown is null && item.Expression.Length > 0) _brain.Enter(value, "(" + item.Expression + ")");
        else _brain.Enter(value);
        Refresh();
        if (!_historyDocked) ShowHistory(false);
    }

    void DeleteHistory(HistoryItem item)
    {
        int at = _history.IndexOf(item);
        if (at < 0) return;
        _history.RemoveAt(at);
        SaveHistory();
        FillHistory();
        Toast("Calculation deleted", "Undo", () => { _history.Insert(Math.Min(at, _history.Count), item); SaveHistory(); FillHistory(); });
    }

    async void ClearHistory()
    {
        if (_history.Count == 0) return;
        if (!await Sheets.Confirm("Clear history?", "All past calculations will be removed.", "Clear", danger: true)) return;
        _history.Clear();
        SaveHistory();
        FillHistory();
    }

    // ───────── converter ─────────

    void ToggleConverter()
    {
        if (_s.Page != CalcPage.Keys) SetConverter(false);
        else SetConverter(!_s.Converter);
    }

    /// <summary>The keypad page, as a calculator or a converter.</summary>
    void SetConverter(bool on)
    {
        if (_s.Page == CalcPage.Keys && _s.Converter == on) return;
        _s.Page = CalcPage.Keys;
        _s.Converter = on;
        Save();
        BuildAll();
        if (_s.Converter && _s.Category == CurrencyId) _ = LoadRatesAsync(false);
    }

    IEnumerable<(string id, string name)> CategoryList() =>
        UnitsPlus.All.Select(c => (c.Id, c.Name)).Prepend((CurrencyId, "Currency"));

    (string from, string to) Pair()
    {
        if (_s.Pairs.TryGetValue(_s.Category, out var p) && p.Length == 2) return (p[0], p[1]);
        if (_s.Category == CurrencyId) return ("USD", "EUR");
        var c = UnitsPlus.Category(_s.Category) ?? UnitsPlus.All[0];
        return (c.DefaultFrom, c.DefaultTo);
    }

    Grid BuildConverter()
    {
        if (_s.Category != CurrencyId && UnitsPlus.Category(_s.Category) is null) _s.Category = "length";
        var host = new Grid { Margin = new Thickness(CalcConverterLayout.SideMargin, 0, CalcConverterLayout.SideMargin, 0) };
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        host.RowDefinitions.Add(new RowDefinition());
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Category chips: an even grid that fills the converter's width (never a scrolling strip that cuts a name off).
        _categoryGrid.Children.Clear();
        _chips.Clear();
        double em = 0;
        var face = new Typeface(Skin.UiFont, FontStyle.Normal, FontWeight.SemiBold);
        foreach (var (id, name) in CategoryList())
        {
            bool on = id == _s.Category;
            var ft = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 100, Brushes.Black);
            em = Math.Max(em, ft.WidthIncludingTrailingWhitespace / 100);
            var label = Ui.Text(name, 15, on ? Skin.OnAccent : P.Text, FontWeights.SemiBold);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.TextAlignment = TextAlignment.Center;
            label.TextTrimming = TextTrimming.None;
            var chip = new Border
            {
                CornerRadius = new CornerRadius(22), Height = 44, Padding = new Thickness(CalcConverterLayout.ChipPadding, 0, CalcConverterLayout.ChipPadding, 0),
                Margin = new Thickness(0, 0, CalcConverterLayout.ChipGap, CalcConverterLayout.ChipGap),
                Background = on ? Skin.AccentBrush : P.Card, Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1), BorderBrush = on ? P.AccentOutline : null,
                Child = label, ToolTip = name,
            };
            AutomationProperties.SetName(chip, name);
            var cat = id;
            Tap(chip, () => SelectCategory(cat));
            _categoryGrid.Children.Add(chip);
            _chips.Add((chip, label));
        }
        _labelEm = Math.Max(1, em);
        Detach(_categoryGrid);
        // The last column's gap is taken back so the grid's edges line up with the panels below.
        _categoryGrid.Margin = new Thickness(0, 6, -CalcConverterLayout.ChipGap, 6);
        host.Children.Add(_categoryGrid);

        // A small portrait window: one full-width button naming the category, which opens the list.
        var current = CategoryList().FirstOrDefault(c => c.id == _s.Category).name ?? "Length";
        var menuRow = new DockPanel { LastChildFill = true };
        var chevron = Ui.Icon("\uE70D", 13, P.SubText);
        chevron.Margin = new Thickness(10, 2, 0, 0);
        DockPanel.SetDock(chevron, Dock.Right);
        menuRow.Children.Add(chevron);
        var menuLabel = Ui.Text(current, 16, P.Text, FontWeights.SemiBold);
        menuLabel.TextWrapping = TextWrapping.Wrap;
        menuLabel.VerticalAlignment = VerticalAlignment.Center;
        menuRow.Children.Add(menuLabel);
        _categoryMenu = new Border
        {
            Child = menuRow, Background = P.Card, CornerRadius = new CornerRadius(22), MinHeight = 44, Padding = new Thickness(18, 6, 16, 6),
            Margin = new Thickness(0, 6, 0, 8), Cursor = Cursors.Hand, Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(_categoryMenu, "Category: " + current);
        Tap(_categoryMenu, () => _ = PickCategory());
        host.Children.Add(_categoryMenu);

        _unitRows.Clear();
        _panels.Children.Clear();
        var fromRow = UnitRow(true);
        var swapButton = IconButton("\uE8CB", "Swap units", SwapUnits, 48);
        swapButton.SetRest(P.Card);
        _swap = swapButton;
        var toRow = UnitRow(false);
        _panels.Children.Add(fromRow);
        _panels.Children.Add(swapButton);
        _panels.Children.Add(toRow);
        Detach(_panels);
        Grid.SetRow(_panels, 1);
        host.Children.Add(_panels);

        _rateStatus.FontFamily = Skin.UiFont;
        _rateStatus.FontSize = Skin.Fs(13);
        _rateStatus.Foreground = P.SubText;
        _rateStatus.TextWrapping = TextWrapping.Wrap;
        _rateStatus.Margin = new Thickness(4, 2, 4, 4);
        _rateStatus.Cursor = Cursors.Hand;
        Detach(_rateStatus);
        var status = new Border { Child = _rateStatus, Background = Brushes.Transparent, MinHeight = 36 };
        Tap(status, () => { if (_s.Category == CurrencyId && !_ratesLoading) _ = LoadRatesAsync(true); });
        Grid.SetRow(status, 2);
        host.Children.Add(status);
        return host;
    }

    double _labelEm = 6;

    /// <summary>
    /// Places the converter for the window's size (see <see cref="CalcConverterLayout"/>): landscape puts the keypad in a
    /// full-height column at the right and the categories grid over side-by-side panels at the left; portrait stacks
    /// everything with the keypad below.
    /// </summary>
    void ArrangeConverter(double width, double height)
    {
        if (_convHost is null || width <= 0 || height <= 0) return;
        var d = CalcConverterLayout.Decide(width, height, _chips.Count, _labelEm, Skin.Fs(15));
        if (_convShown == d) return;
        _convShown = d;

        _main.RowDefinitions.Clear();
        _main.ColumnDefinitions.Clear();
        if (d.Landscape)
        {
            _main.ColumnDefinitions.Add(new ColumnDefinition());
            _main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(d.KeypadWidth + CalcConverterLayout.KeypadGap + 14) });
            Grid.SetRow(_convHost, 0);
            Grid.SetColumn(_convHost, 0);
            _convHost.Margin = new Thickness(CalcConverterLayout.SideMargin, 0, 0, 12);
            Grid.SetRow(_keypad, 0);
            Grid.SetColumn(_keypad, 1);
            _keypad.Margin = new Thickness(CalcConverterLayout.KeypadGap, 4, 14, 16);
        }
        else
        {
            // Stacked panels need room for two unit buttons and the swap button between them, also in a small window.
            _main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.25, GridUnitType.Star), MinHeight = d.PanelsSideBySide ? 0 : Math.Min(276, height * 0.5) });
            _main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2.2, GridUnitType.Star) });
            Grid.SetRow(_convHost, 0);
            Grid.SetColumn(_convHost, 0);
            _convHost.Margin = new Thickness(CalcConverterLayout.SideMargin, 0, CalcConverterLayout.SideMargin, 0);
            Grid.SetRow(_keypad, 1);
            Grid.SetColumn(_keypad, 0);
            _keypad.Margin = new Thickness(14, 4, 14, 16);
        }

        _categoryGrid.Visibility = d.CategoriesAsMenu ? Visibility.Collapsed : Visibility.Visible;
        if (_categoryMenu is not null) _categoryMenu.Visibility = d.CategoriesAsMenu ? Visibility.Visible : Visibility.Collapsed;
        _categoryGrid.Columns = d.CategoryColumns;
        _categoryGrid.Rows = d.CategoryRows;
        foreach (var (chip, label) in _chips)
        {
            chip.Height = d.ChipHeight;
            chip.CornerRadius = new CornerRadius(Math.Min(22, d.ChipHeight / 2));
            label.FontSize = d.ChipFontSize;
            label.TextWrapping = d.ChipWraps ? TextWrapping.Wrap : TextWrapping.NoWrap;
        }

        // From | swap | to side by side when there's room; else stacked with the swap button between.
        _panels.RowDefinitions.Clear();
        _panels.ColumnDefinitions.Clear();
        if (_unitRows.Count != 2 || _swap is null) return;
        var (fromGrid, _, _) = _unitRows[0];
        var (toGrid, _, _) = _unitRows[1];
        if (d.PanelsSideBySide)
        {
            _panels.ColumnDefinitions.Add(new ColumnDefinition());
            _panels.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _panels.ColumnDefinitions.Add(new ColumnDefinition());
            Place(fromGrid, 0, 0); Place(_swap, 0, 1); Place(toGrid, 0, 2);
            _swap.Margin = new Thickness(12, 0, 12, 0);
            _swap.HorizontalAlignment = HorizontalAlignment.Center;
            _swap.VerticalAlignment = VerticalAlignment.Center;
            if (_swap is GlassButton gb) gb.GlyphText = "\uE8AB"; // ⇄
        }
        else
        {
            _panels.RowDefinitions.Add(new RowDefinition());
            _panels.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _panels.RowDefinitions.Add(new RowDefinition());
            Place(fromGrid, 0, 0); Place(_swap, 1, 0); Place(toGrid, 2, 0);
            _swap.Margin = new Thickness(4, 0, 0, 0);
            _swap.HorizontalAlignment = HorizontalAlignment.Left;
            _swap.VerticalAlignment = VerticalAlignment.Center;
            if (_swap is GlassButton gb) gb.GlyphText = "\uE8CB"; // ⇅
        }
        // Under its unit button the number needs height; a low window keeps it beside the button.
        bool under = d.PanelsSideBySide && (d.Landscape || height * 1.25 / 3.45 > 230);
        foreach (var (row, pill, value) in _unitRows) ArrangeUnitRow(row, pill, value, under);

        static void Place(UIElement e, int r, int c) { Grid.SetRow(e, r); Grid.SetColumn(e, c); }
    }

    /// <summary>A unit row: the unit button left of its value (stacked panels), or above it (side-by-side panels).</summary>
    static void ArrangeUnitRow(Grid grid, FrameworkElement pill, FrameworkElement value, bool vertical)
    {
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();
        if (vertical)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            Grid.SetRow(pill, 0); Grid.SetColumn(pill, 0);
            Grid.SetRow(value, 1); Grid.SetColumn(value, 0);
            pill.HorizontalAlignment = HorizontalAlignment.Left;
            pill.VerticalAlignment = VerticalAlignment.Top;
            pill.Margin = new Thickness(0, 8, 0, 0);
            value.Margin = new Thickness(0, 4, 0, 0);
        }
        else
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetRow(pill, 0); Grid.SetColumn(pill, 0);
            Grid.SetRow(value, 0); Grid.SetColumn(value, 1);
            pill.HorizontalAlignment = HorizontalAlignment.Stretch;
            pill.VerticalAlignment = VerticalAlignment.Center;
            pill.Margin = new Thickness(0);
            value.Margin = new Thickness(0);
        }
    }

    /// <summary>A unit button and its value. The "from" row shows what you type.</summary>
    FrameworkElement UnitRow(bool from)
    {
        var unit = from ? _fromUnit : _toUnit;
        var name = from ? _fromName : _toName;
        var value = from ? _fromValue : _toValue;
        var grid = new Grid { Background = Brushes.Transparent };

        unit.FontFamily = Skin.UiFont;
        unit.FontSize = Skin.Fs(18);
        unit.FontWeight = FontWeights.SemiBold;
        unit.Foreground = P.Text;
        name.FontFamily = Skin.UiFont;
        name.FontSize = Skin.Fs(12);
        name.Foreground = P.SubText;
        name.MaxWidth = 220;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        Detach(unit);
        Detach(name);
        var unitStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(unit);
        top.Children.Add(Ui.Icon("\uE70D", 12, P.SubText));
        ((TextBlock)top.Children[1]).Margin = new Thickness(8, 2, 0, 0);
        unitStack.Children.Add(top);
        unitStack.Children.Add(name);
        var pill = new Border
        {
            Child = unitStack, Background = P.Card, CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 8, 14, 8), MinHeight = 56, MinWidth = 96,
            VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand,
        };
        AutomationProperties.SetName(pill, from ? "Convert from" : "Convert to");
        Tap(pill, () => _ = PickUnit(from));
        grid.Children.Add(pill);

        value.FontFamily = Skin.DisplayFont;
        value.FontWeight = FontWeights.Light;
        value.FontSize = 56;
        value.Foreground = from ? P.Text : P.SubText;
        Detach(value);
        var box = new Viewbox { Child = value, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 6, 0) };
        var valueHost = new Border { Child = box, Background = Brushes.Transparent };
        grid.Children.Add(valueHost);
        // The number's size follows the space it has (a row's height, or the panel's height under its unit button).
        valueHost.SizeChanged += (_, _) => value.FontSize = Math.Clamp(valueHost.ActualHeight * 0.62, 30, 110);
        if (from) Gestures(valueHost, () => CopyValue(_brain.Value));
        else Gestures(valueHost, () => { if (ConvertedValue() is { } c) CopyValue(c); });
        _unitRows.Add((grid, pill, valueHost));
        ArrangeUnitRow(grid, pill, valueHost, false);
        return grid;
    }

    static void Tap(FrameworkElement e, Action act) => Arctolite.UI.Apps.Music.Kit.Pressable(e, act);

    async Task PickCategory()
    {
        var picked = await PickSheet("Convert", CategoryList().Select(c => (c.id, c.name)).ToList(), _s.Category);
        if (picked is not null) SelectCategory(picked);
    }

    void SelectCategory(string id)
    {
        if (id == _s.Category) return;
        _s.Category = id;
        Save();
        BuildAll();
        if (id == CurrencyId) _ = LoadRatesAsync(false);
    }

    void SwapUnits()
    {
        var (f, t) = Pair();
        _s.Pairs[_s.Category] = new[] { t, f };
        Save();
        Refresh();
    }

    async Task PickUnit(bool from)
    {
        var (f, t) = Pair();
        List<(string id, string label)> items;
        if (_s.Category == CurrencyId)
        {
            if (_rates is null) { Toast(_s.OnlineRates ? "Exchange rates aren't loaded yet" : "Get the exchange rates first: click the line below"); if (_s.OnlineRates) _ = LoadRatesAsync(true); return; }
            items = _rates.Codes.Select(c => (c, CurrencyRates.Name(c) == c ? c : $"{c} · {CurrencyRates.Name(c)}")).ToList();
        }
        else
        {
            var cat = UnitsPlus.Category(_s.Category)!;
            items = cat.Units.Select(u => (u.Id, $"{u.Name} ({u.Symbol})")).ToList();
        }
        var picked = await PickSheet(from ? "Convert from" : "Convert to", items, from ? f : t);
        if (picked is null) return;
        _s.Pairs[_s.Category] = from ? new[] { picked, t } : new[] { f, picked };
        Save();
        Refresh();
    }

    /// <summary>A list sheet with a search box when the list is long (there are about 160 currencies).</summary>
    Task<string?> PickSheet(string title, IReadOnlyList<(string id, string label)> items, string current) =>
        Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(title));
            var list = new StackPanel();
            GlassTextBox? search = items.Count > 12 ? new GlassTextBox("Search", "", 16) { Margin = new Thickness(0, 0, 0, 12) } : null;
            List<(string id, string label)> shown = new();
            void Fill(string q)
            {
                list.Children.Clear();
                shown = items.Where(i => q.Length == 0 || i.label.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
                foreach (var (id, label) in shown)
                {
                    var b = new GlassButton(id == current ? Glyph.Check : null, label) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 8) };
                    var pick = id;
                    b.Click += () => done(pick);
                    list.Children.Add(b);
                }
                if (shown.Count == 0) list.Children.Add(Ui.Text("Nothing matches", 15, Skin.SubText));
            }
            Fill("");
            if (search is not null)
            {
                search.Box.TextChanged += (_, _) => Fill(search.Text.Trim());
                search.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && shown.Count > 0) { e.Handled = true; done(shown[0].id); } };
                s.Children.Add(search);
                search.Loaded += (_, _) => search.Box.Focus();
            }
            s.Children.Add(new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(cancel));
            return s;
        }, 480);

    CalcValue? ConvertedValue()
    {
        if (_brain.IsError) return null;
        var (f, t) = Pair();
        try
        {
            if (_s.Category == CurrencyId)
                return _rates is not null && _rates.Has(f) && _rates.Has(t) ? _rates.Convert(_brain.Value, f, t) : null;
            var cat = UnitsPlus.Category(_s.Category);
            if (cat?.Find(f) is not { } uf || cat.Find(t) is not { } ut) return null;
            return UnitsPlus.Convert(_brain.Value, cat.Id, uf, ut);
        }
        catch (CalcException) { return null; }
    }

    void RefreshConversion()
    {
        var (f, t) = Pair();
        if (_s.Category == CurrencyId)
        {
            _fromUnit.Text = f;
            _toUnit.Text = t;
            _fromName.Text = CurrencyRates.Name(f);
            _toName.Text = CurrencyRates.Name(t);
            _rateStatus.Text = _ratesLoading ? "Updating exchange rates…"
                : _rates is null && !_s.OnlineRates ? "Click here to get exchange rates from open.er-api.com, then once a day while you use them. Nothing about you is sent."
                : _rates is null ? "Exchange rates couldn't be loaded. Click to try again."
                : (_ratesFailed ? "Couldn't update: showing" : "Exchange rates from") + " " + _rates.Updated.LocalDateTime.ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture)
                    + (_ratesFailed ? " rates. Click to try again." : " · open.er-api.com");
        }
        else
        {
            var cat = UnitsPlus.Category(_s.Category);
            var uf = cat?.Find(f);
            var ut = cat?.Find(t);
            _fromUnit.Text = uf?.Symbol ?? f;
            _toUnit.Text = ut?.Symbol ?? t;
            _fromName.Text = uf?.Name ?? "";
            _toName.Text = ut?.Name ?? "";
            _rateStatus.Text = "";
        }
        _fromValue.Text = _brain.Display;
        _toValue.Text = ConvertedValue() is { } c ? Show(c, 12) : "—";
        AutomationProperties.SetName(_toValue, _toValue.Text + " " + _toName.Text);
    }

    /// <summary>
    /// Loads the exchange rates: the copy saved on disk, then a fresh one from the internet when it's a day old (or
    /// when asked). Runs on the window's thread; the download itself doesn't block it.
    /// </summary>
    async Task LoadRatesAsync(bool force)
    {
        if (_ratesLoading) return;
        if (_rates is null)
        {
            var cache = AppHost.Load<RatesCache>(CalculatorApp.Info, "rates.json");
            if (cache.Json.Length > 0 && CurrencyRates.Parse(cache.Json) is { } cached) { _rates = cached; _ratesFetched = cache.Fetched; (_view as NotepadView)?.Again(); }
        }
        if (!force && !_s.OnlineRates) { Refresh(); return; } // online only once asked for
        if (force && !_s.OnlineRates && _rates is null) { _s.OnlineRates = true; Save(); }
        if (!force && _rates is not null && !CurrencyRates.IsStale(_ratesFetched, DateTimeOffset.UtcNow)) { Refresh(); return; }
        _ratesLoading = true;
        Refresh();
        try
        {
            var json = await (FetchRates?.Invoke() ?? Http.GetStringAsync(CurrencyRates.Url));
            if (CurrencyRates.Parse(json) is { } fresh)
            {
                _rates = fresh;
                _ratesFetched = DateTimeOffset.UtcNow;
                _ratesFailed = false;
                AppHost.Save(CalculatorApp.Info, new RatesCache { Fetched = _ratesFetched, Json = json }, "rates.json");
            }
            else _ratesFailed = true;
        }
        catch (Exception ex)
        {
            Log.Warn("Calculator rates: " + ex.Message);
            _ratesFailed = true;
        }
        finally { _ratesLoading = false; }
        if (!IsLoaded) return;
        Refresh();
        (_view as NotepadView)?.Again();
        if (_ratesFailed && force) Toast("Couldn't update the exchange rates. Check your connection.");
    }
}
