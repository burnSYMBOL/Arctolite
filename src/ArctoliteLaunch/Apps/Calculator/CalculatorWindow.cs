using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Arctolite.Core.Apps.Calculator;
using CurrencyRates = Arctolite.Core.Apps.Calculator.CurrencyRates;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>
/// The calculator window. The iPhone layout: the number at the top right, big round keys below (grey digits, light
/// grey AC ± %, operators in the accent colour). Wide windows get the scientific keys on the left; the history tape slides in at the
/// right; the converter swaps the display for two unit rows that follow what you type. Keyboard: digits and
/// + − * / ^ % ( ) !, Enter, Esc (clear), Backspace, Delete (C), Ctrl+C / Ctrl+V, F9 (±), Ctrl+H (history).
/// </summary>
public sealed class CalculatorWindow : AppWindow
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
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
        ScrollBars.Apply(this);
        TitleText.FontSize = Theme.Fs(24);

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
        PreviewKeyDown += OnKey;
        TextInput += OnText;
        Sheets.AllClosed += () => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Focus());
        Loaded += (_, _) => Focus();
        Activated += (_, _) => { if (Keyboard.FocusedElement is null) Focus(); };
        Closed += (_, _) => Save();
        if (_s.Converter) _ = LoadRatesAsync(false);
    }

    /// <summary>The operator keys' colour from the "Button colour" setting (null: the live accent).</summary>
    Color? OperatorFill => CalcKeyPaint.Fill(_s.KeyColour, _s.KeyCustomColour) is { } c ? Color.FromRgb(c.R, c.G, c.B) : null;

    void SetKeyColour(CalcKeyColour c, string? custom = null)
    {
        _s.KeyColour = c;
        if (custom is not null) _s.KeyCustomColour = custom;
        Save();
        Refresh();
    }

    async Task PickKeyColour()
    {
        var start = _s.KeyCustomColour ?? CalcKeyPaint.OrangeHex;
        var hex = await ColorPickerSheet.Show(Sheets, start, "Button colour", _s.RecentKeyColours);
        if (hex is null) return;
        _s.RecentKeyColours = Arctolite.Core.Tints.ColorMath.AddRecent(_s.RecentKeyColours, hex);
        SetKeyColour(CalcKeyColour.Custom, hex);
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
        foreach (var b in new[] { _modeButton, _historyButton, _moreButton }) b?.SetForeground(P.Text);
        TitleText.Text = _s.Converter ? "Convert" : "Calculator";
        if (_modeButton is not null)
        {
            _modeButton.GlyphText = _s.Converter ? "" : "";
            _modeButton.ToolTip = _s.Converter ? "Calculator" : "Converter";
            AutomationProperties.SetName(_modeButton, _s.Converter ? "Calculator" : "Unit and currency converter");
        }

        _main.Children.Clear();
        _main.RowDefinitions.Clear();
        _main.ColumnDefinitions.Clear();
        _convHost = null;
        _convShown = null;
        _keypad.Margin = new Thickness(14, 4, 14, 16);
        Grid.SetColumn(_keypad, 0);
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
        _indicators.FontFamily = Theme.UiFont;
        _indicators.FontSize = Theme.Fs(14);
        _indicators.FontWeight = FontWeights.SemiBold;
        _indicators.Foreground = P.SubText;
        _indicators.VerticalAlignment = VerticalAlignment.Top;
        _indicators.Margin = new Thickness(0, 6, 0, 0);
        host.Children.Add(_indicators);

        _expression.FontFamily = Theme.UiFont;
        _expression.FontSize = Theme.Fs(20);
        _expression.Foreground = P.SubText;
        _expression.HorizontalAlignment = HorizontalAlignment.Right;
        _expression.TextAlignment = TextAlignment.Right;
        _expression.TextTrimming = TextTrimming.None;
        Grid.SetRow(_expression, 1);
        host.Children.Add(_expression);

        _display.FontFamily = Theme.DisplayFont;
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
            case ContentControl c: c.Content = null; break;
        }
    }

    /// <summary>
    /// The display's touch moves: tap copies, a sideways swipe deletes the last digit (like on an iPhone), right-click
    /// or a long press opens Copy / Paste.
    /// </summary>
    void Gestures(FrameworkElement area, Action tap)
    {
        Point start = default;
        bool held = false;
        var hold = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        hold.Tick += (_, _) => { hold.Stop(); held = true; DisplayMenu(area); };
        void Up(Point p)
        {
            hold.Stop();
            if (held) { held = false; return; }
            double dx = p.X - start.X, dy = p.Y - start.Y;
            if (Math.Abs(dx) > 36 && Math.Abs(dx) > Math.Abs(dy) * 1.5) { if (_brain.Back()) Refresh(); }
            else if (Math.Abs(dx) < 12 && Math.Abs(dy) < 12) tap();
        }
        area.MouseLeftButtonDown += (_, e) => { if (Ui.FromTouch(e)) return; start = e.GetPosition(area); held = false; area.CaptureMouse(); e.Handled = true; };
        area.MouseLeftButtonUp += (_, e) => { if (!area.IsMouseCaptured) return; area.ReleaseMouseCapture(); Up(e.GetPosition(area)); e.Handled = true; };
        area.MouseRightButtonUp += (_, e) => { if (Ui.FromTouch(e)) return; e.Handled = true; DisplayMenu(null); };
        area.TouchDown += (_, e) => { start = e.GetTouchPoint(area).Position; held = false; area.CaptureTouch(e.TouchDevice); hold.Start(); e.Handled = true; };
        area.TouchMove += (_, e) =>
        {
            if (e.TouchDevice.Captured != area) return;
            var p = e.GetTouchPoint(area).Position;
            if (Math.Abs(p.X - start.X) > 12 || Math.Abs(p.Y - start.Y) > 12) hold.Stop();
            e.Handled = true;
        };
        area.TouchUp += (_, e) =>
        {
            if (e.TouchDevice.Captured != area) return;
            var p = e.GetTouchPoint(area).Position;
            area.ReleaseTouchCapture(e.TouchDevice);
            Up(p);
            e.Handled = true;
        };
    }

    void DisplayMenu(FrameworkElement? anchor) => ShowMenu(new MenuItemSpec[]
    {
        new(Glyph.Copy, "Copy", CopyCurrent, !_brain.IsError),
        new("", "Paste", Paste),
    }, anchor);

    // ───────── keypad ─────────

    /// <summary>Picks the keypad and history placement that suit the window's size (see <see cref="CalcKeypadLayout"/>).</summary>
    void Responsive()
    {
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
                key.Click += () => { def.Act(); Refresh(); };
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
        _display.Text = _brain.Display;
        AutomationProperties.SetName(_display, _brain.Display);
        var expr = _brain.Expression;
        int max = Math.Max(12, (int)(Math.Max(200, _main.ActualWidth - 60) / (Theme.Fs(20) * 0.55)));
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
        }
        if (_s.Converter) RefreshConversion();
    }

    void OnComputed(string expression, CalcValue result)
    {
        _history.Insert(0, new HistoryItem { Expression = expression, Result = result.ToString(), When = DateTime.Now });
        if (_history.Count > CalcHistory.MaxItems) _history.RemoveRange(CalcHistory.MaxItems, _history.Count - CalcHistory.MaxItems);
        SaveHistory();
        FillHistory();
    }

    static readonly object HistoryFileGate = new();

    /// <summary>Writes history.json in the background (a copy of the list; one write at a time).</summary>
    void SaveHistory()
    {
        var copy = _history.Select(h => new HistoryItem { Expression = h.Expression, Result = h.Result, When = h.When }).ToList();
        _ = Task.Run(() => { lock (HistoryFileGate) AppHost.Save(CalculatorApp.Info, copy, "history.json"); });
    }

    // ───────── keyboard ─────────

    bool Busy => Sheets.IsOpen || Menu.IsOpen;

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || Busy) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        bool ctrl = mods.HasFlag(ModifierKeys.Control);
        // Typing in a box (the history search): its keys are its own; Esc clears the search, then leaves it.
        if (e.OriginalSource is TextBox box)
        {
            if (key == Key.Escape && box == _historySearch)
            {
                e.Handled = true;
                if (box.Text.Length > 0) box.Text = "";
                else Keyboard.Focus(this);
            }
            return;
        }
        if (key == Key.F && ctrl) { if (!_s.ShowHistory) ShowHistory(true); Dispatcher.BeginInvoke(() => _historySearch.Focus()); e.Handled = true; return; }
        Action? act = null;
        string? flash = null;
        switch (key)
        {
            case Key.Enter: act = _brain.Equals; flash = "="; break;
            case Key.Escape: act = _brain.ResetAll; break;
            case Key.Back: act = () => _brain.Back(); break;
            case Key.Delete: act = () => { if (!_brain.ShowsAllClear) _brain.Clear(); else _brain.ResetAll(); }; break;
            case Key.F9: act = _brain.ToggleSign; break;
            case Key.C when ctrl: CopyCurrent(); e.Handled = true; return;
            case Key.V when ctrl: Paste(); e.Handled = true; return;
            case Key.H when ctrl: ShowHistory(!_s.ShowHistory); e.Handled = true; return;
        }
        if (act is null) return;
        e.Handled = true;
        FlashKey(flash);
        act();
        Refresh();
    }

    void OnText(object sender, TextCompositionEventArgs e)
    {
        if (Busy || string.IsNullOrEmpty(e.Text)) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return;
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
        if (_s.Converter && ConvertedValue() is { } c) CopyValue(c);
        else CopyValue(_brain.Value);
    }

    void CopyValue(CalcValue v)
    {
        if (_brain.IsError) return;
        var text = CalcFormat.Format(v, 16, grouping: false);
        try
        {
            Clipboard.SetText(text);
            Toast("Copied " + text);
        }
        catch (Exception ex) { Log.Warn("Calculator copy: " + ex.Message); Toast("Couldn't copy: the clipboard is busy"); }
    }

    /// <summary>Pastes a number, or works out a pasted expression ("12*(3+4)").</summary>
    void Paste()
    {
        string text;
        try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch (Exception ex) { Log.Warn("Calculator paste: " + ex.Message); text = ""; }
        text = text.Trim();
        if (text.Length is 0 or > 400) { Toast("There's no number to paste"); return; }
        var v = CalcFormat.ParseNumber(text) ?? Evaluator.TryEvaluate(text, _brain.Radians);
        if (v is null) { Toast("That isn't a number or a sum"); return; }
        _brain.Enter(v.Value);
        Refresh();
    }

    // ───────── menu and settings ─────────

    void ShowMoreMenu()
    {
        string Check(bool on) => on ? Glyph.Check : "";
        var items = new List<MenuItemSpec>();
        if (!_s.Converter)
        {
            items.Add(new(Check(_s.Layout == CalcLayout.Auto), "Automatic keypad", () => SetLayout(CalcLayout.Auto), Hint: "Scientific when the window is wide"));
            items.Add(new(Check(_s.Layout == CalcLayout.Basic), "Basic", () => SetLayout(CalcLayout.Basic)));
            items.Add(new(Check(_s.Layout == CalcLayout.Scientific), "Scientific", () => SetLayout(CalcLayout.Scientific)));
            items.Add(new(Check(!_brain.Radians), "Degrees", () => { _brain.Radians = false; Save(); Refresh(); }));
            items.Add(new(Check(_brain.Radians), "Radians", () => { _brain.Radians = true; Save(); Refresh(); }));
        }
        else if (_s.Category == CurrencyId)
            items.Add(new(Glyph.Refresh, "Update exchange rates", () => _ = LoadRatesAsync(true)));
        items.Add(new(Glyph.Copy, "Copy", CopyCurrent));
        items.Add(new("", "Paste", Paste));
        if (!_s.Converter)
        {
            items.Add(new(Check(_s.KeyColour == CalcKeyColour.Orange), "Button colour: Orange (default)", () => SetKeyColour(CalcKeyColour.Orange), Hint: "Like an iPhone: white text on orange"));
            items.Add(new(Check(_s.KeyColour == CalcKeyColour.Accent), "Button colour: Accent", () => SetKeyColour(CalcKeyColour.Accent), Hint: "Your " + Brand.Name + " accent colour"));
            items.Add(new(Check(_s.KeyColour == CalcKeyColour.Custom), "Button colour: Custom…", () => Dispatcher.BeginInvoke(() => _ = PickKeyColour()), Hint: "Pick any colour for ÷ × − + ="));
        }
        items.AddRange(LookMenuItems(_s.Look, SetAppLook));
        items.Add(new(Glyph.Delete, "Clear history", ClearHistory, _history.Count > 0, Danger: true));
        ShowMenu(items, _moreButton);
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
        _s.ShowHistory = show;
        Save();
        Responsive();
    }

    void PlaceHistory()
    {
        _historyPanel.Visibility = _s.ShowHistory ? Visibility.Visible : Visibility.Collapsed;
        _historyButton?.SetAccent(_s.ShowHistory);
        if (_historyButton is not null && !_s.ShowHistory) { _historyButton.SetRest(Brushes.Transparent); _historyButton.SetForeground(P.Text); }
        if (_historyDocked)
        {
            Grid.SetColumn(_historyPanel, 1);
            Grid.SetColumnSpan(_historyPanel, 1);
            _historyPanel.Margin = new Thickness(0, 0, 14, 16);
            _historyPanel.Effect = null;
            _historyPanel.Background = P.Card;
        }
        else
        {
            // A narrow window: the tape floats over the keypad's right side.
            Grid.SetColumn(_historyPanel, 0);
            Grid.SetColumnSpan(_historyPanel, 2);
            _historyPanel.Margin = new Thickness(0, 0, 10, 12);
            _historyPanel.Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Direction = 270, Opacity = 0.35 };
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
        var scroll = new ScrollViewer { Content = _historyList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Padding = new Thickness(8, 0, 8, 12) };
        dock.Children.Add(scroll);
        _historyPanel.Child = dock;
        FillHistory();
        PlaceHistory();
    }

    readonly TextBox _historySearch = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0), MinHeight = 40, FontSize = 15 };
    TextBlock? _historyHint;

    /// <summary>The search field over the tape (Ctrl+F): finds calculations by numbers or symbols, as you type.</summary>
    FrameworkElement SearchBox()
    {
        Detach(_historySearch);
        _historySearch.Foreground = P.Text;
        _historySearch.CaretBrush = P.Text;
        _historySearch.FontFamily = Theme.UiFont;
        _historySearch.SelectionBrush = Theme.AccentBrush;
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
        var frame = new Border { Child = row, Margin = new Thickness(14, 0, 14, 6), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), BorderBrush = P.Line, MinHeight = Theme.MinTarget };
        _historySearch.TextChanged -= OnHistorySearch;
        _historySearch.TextChanged += OnHistorySearch;
        void Clear(object? _, TextChangedEventArgs __) => clear.Visibility = _historySearch.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _historySearch.TextChanged += Clear;
        frame.Unloaded += (_, _) => _historySearch.TextChanged -= Clear;
        _historySearch.GotKeyboardFocus += (_, _) => frame.BorderBrush = Theme.AccentBrush;
        _historySearch.LostKeyboardFocus += (_, _) => frame.BorderBrush = P.Line;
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
            var t2 = Text("Your answers appear here. Tap one to use it again.", 14, sub: true, wrap: true);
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
        var resultText = CalcFormat.Format(value, 16);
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
        row.MouseEnter += (_, _) => row.Background = P.CardHover;
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        bool down = false;
        row.MouseLeftButtonDown += (_, _) => down = true;
        row.MouseLeave += (_, _) => down = false;
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (!down) return;
            down = false;
            e.Handled = true;
            UseHistory(item, value, asCalculation: false);
        };
        // Right-click, press and hold, or the ⋯ button: everything you can do with it.
        void Menu(FrameworkElement anchor) => ShowMenu(new MenuItemSpec[]
        {
            new(Glyph.Forward, "Use the answer", () => UseHistory(item, value, asCalculation: false)),
            new("\uE8EF", "Use the calculation", () => UseHistory(item, value, asCalculation: true)),
            new(Glyph.Copy, "Copy answer", () => CopyValue(value)),
            new(Glyph.Copy, "Copy calculation", () => { try { Clipboard.SetText(item.Expression + " = " + resultText); Toast("Copied"); } catch { } }),
            new(Glyph.Delete, "Delete", () => DeleteHistory(item), Danger: true),
        }, anchor);
        row.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(row); };
        var hold = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(560) };
        bool held = false;
        Point touchAt = default;
        hold.Tick += (_, _) => { hold.Stop(); held = true; Menu(row); };
        row.PreviewTouchDown += (_, e) => { held = false; touchAt = e.GetTouchPoint(row).Position; hold.Start(); };
        row.PreviewTouchMove += (_, e) => { if ((e.GetTouchPoint(row).Position - touchAt).Length > 12) hold.Stop(); };
        row.PreviewTouchUp += (_, _) => hold.Stop();
        row.PreviewMouseLeftButtonUp += (_, e) => { if (held) { held = false; down = false; e.Handled = true; } };
        var more = IconButton(Glyph.More, "More for this calculation", () => { }, 40);
        more.Click += () => Menu(more);
        more.VerticalAlignment = VerticalAlignment.Top;
        // The expression line is a button of its own: it brings back the whole calculation.
        expr.Cursor = Cursors.Hand;
        expr.ToolTip = "Tap to use the calculation";
        expr.MouseLeftButtonUp += (_, e) => { if (!down) return; down = false; e.Handled = true; UseHistory(item, value, asCalculation: true); };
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
        if (asCalculation && item.Expression.Length > 0) _brain.Enter(value, "(" + item.Expression + ")");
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
        _s.Converter = !_s.Converter;
        Save();
        BuildAll();
        if (_s.Converter && _s.Category == CurrencyId) _ = LoadRatesAsync(false);
    }

    IEnumerable<(string id, string name)> CategoryList() =>
        Units.Categories.Select(c => (c.Id, c.Name)).Prepend((CurrencyId, "Currency"));

    (string from, string to) Pair()
    {
        if (_s.Pairs.TryGetValue(_s.Category, out var p) && p.Length == 2) return (p[0], p[1]);
        if (_s.Category == CurrencyId) return ("USD", "EUR");
        var c = Units.Category(_s.Category) ?? Units.Categories[0];
        return (c.DefaultFrom, c.DefaultTo);
    }

    Grid BuildConverter()
    {
        if (_s.Category != CurrencyId && Units.Category(_s.Category) is null) _s.Category = "length";
        var host = new Grid { Margin = new Thickness(CalcConverterLayout.SideMargin, 0, CalcConverterLayout.SideMargin, 0) };
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        host.RowDefinitions.Add(new RowDefinition());
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Category chips: an even grid that fills the converter's width (never a scrolling strip that cuts a name off).
        _categoryGrid.Children.Clear();
        _chips.Clear();
        double em = 0;
        var face = new Typeface(Theme.UiFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        double dip = 1;
        try { dip = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch { }
        foreach (var (id, name) in CategoryList())
        {
            bool on = id == _s.Category;
            try
            {
                var ft = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 100, Brushes.Black, dip);
                em = Math.Max(em, ft.WidthIncludingTrailingWhitespace / 100);
            }
            catch { em = Math.Max(em, name.Length * 0.62); }
            var label = Ui.Text(name, 15, on ? Theme.OnAccent : P.Text, FontWeights.SemiBold);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.TextAlignment = TextAlignment.Center;
            label.TextTrimming = TextTrimming.None;
            var chip = new Border
            {
                CornerRadius = new CornerRadius(22), Height = 44, Padding = new Thickness(CalcConverterLayout.ChipPadding, 0, CalcConverterLayout.ChipPadding, 0),
                Margin = new Thickness(0, 0, CalcConverterLayout.ChipGap, CalcConverterLayout.ChipGap),
                Background = on ? Theme.AccentBrush : P.Card, Cursor = Cursors.Hand,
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

        _rateStatus.FontFamily = Theme.UiFont;
        _rateStatus.FontSize = Theme.Fs(13);
        _rateStatus.Foreground = P.SubText;
        _rateStatus.TextWrapping = TextWrapping.Wrap;
        _rateStatus.Margin = new Thickness(4, 2, 4, 4);
        _rateStatus.Cursor = Cursors.Hand;
        Detach(_rateStatus);
        var status = new Border { Child = _rateStatus, Background = Brushes.Transparent, MinHeight = 32 };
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
        var d = CalcConverterLayout.Decide(width, height, _chips.Count, _labelEm, Theme.Fs(15));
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
            _main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.25, GridUnitType.Star) });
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
        foreach (var (row, pill, value) in _unitRows) ArrangeUnitRow(row, pill, value, d.PanelsSideBySide);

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

        unit.FontFamily = Theme.UiFont;
        unit.FontSize = Theme.Fs(18);
        unit.FontWeight = FontWeights.SemiBold;
        unit.Foreground = P.Text;
        name.FontFamily = Theme.UiFont;
        name.FontSize = Theme.Fs(12);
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

        value.FontFamily = Theme.DisplayFont;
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

    /// <summary>A tap (finger, pen or mouse) on a simple element.</summary>
    static void Tap(FrameworkElement e, Action act)
    {
        bool down = false;
        e.MouseLeftButtonDown += (_, a) => { down = true; a.Handled = true; };
        e.MouseLeftButtonUp += (_, a) => { if (!down) return; down = false; a.Handled = true; act(); };
        e.MouseLeave += (_, _) => down = false;
    }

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
            if (_rates is null) { Toast("Exchange rates aren't loaded yet"); _ = LoadRatesAsync(true); return; }
            items = _rates.Codes.Select(c => (c, CurrencyRates.Name(c) == c ? c : $"{c} · {CurrencyRates.Name(c)}")).ToList();
        }
        else
        {
            var cat = Units.Category(_s.Category)!;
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
                if (shown.Count == 0) list.Children.Add(Ui.Text("Nothing matches", 15, Theme.SubText));
            }
            Fill("");
            if (search is not null)
            {
                search.Box.TextChanged += (_, _) => Fill(search.Text.Trim());
                search.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && shown.Count > 0) { e.Handled = true; done(shown[0].id); } };
                s.Children.Add(search);
                search.Loaded += (_, _) => search.Box.Focus();
            }
            s.Children.Add(new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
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
            var cat = Units.Category(_s.Category);
            if (cat?.Find(f) is not { } uf || cat.Find(t) is not { } ut) return null;
            return Units.Convert(_brain.Value, uf, ut);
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
                : _rates is null ? "Exchange rates couldn't be loaded. Tap to try again."
                : (_ratesFailed ? "Couldn't update: showing" : "Exchange rates from") + " " + _rates.Updated.LocalDateTime.ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture)
                    + (_ratesFailed ? " rates. Tap to try again." : " · open.er-api.com");
        }
        else
        {
            var cat = Units.Category(_s.Category);
            var uf = cat?.Find(f);
            var ut = cat?.Find(t);
            _fromUnit.Text = uf?.Symbol ?? f;
            _toUnit.Text = ut?.Symbol ?? t;
            _fromName.Text = uf?.Name ?? "";
            _toName.Text = ut?.Name ?? "";
            _rateStatus.Text = "";
        }
        _fromValue.Text = _brain.Display;
        _toValue.Text = ConvertedValue() is { } c ? CalcFormat.Format(c, 12) : "—";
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
            if (cache.Json.Length > 0 && CurrencyRates.Parse(cache.Json) is { } cached) { _rates = cached; _ratesFetched = cache.Fetched; }
        }
        if (!force && _rates is not null && !CurrencyRates.IsStale(_ratesFetched, DateTimeOffset.UtcNow)) { Refresh(); return; }
        _ratesLoading = true;
        Refresh();
        try
        {
            var json = await Http.GetStringAsync(CurrencyRates.Url);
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
        if (_ratesFailed && force) Toast("Couldn't update the exchange rates. Check your connection.");
    }
}
