using Arctolite.Core.Apps.Calculator;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>Whole numbers for programmers: the value in four bases at once, its bits to click, logic and shifts.</summary>
sealed class ProgrammerView : PageView
{
    readonly CalculatorWindow _w; readonly ProgrammerBrain _b = new(); readonly TextBlock _show, _sum, _char; readonly List<(int Radix, Border Row, TextBlock Name, TextBlock Value)> _bases = []; readonly BitGrid _bits; readonly KeyPad _pad; readonly GlassButton _size, _sign, _bitsButton; readonly Grid _top = new(), _under = new(); bool _wide; bool _showBits;
    CalculatorSettings S => _w.Settings; AppPalette P => _w.P;

    public ProgrammerView(CalculatorWindow w)
    {
        _w = w; _b.SetBits(S.WordSize); _b.SetSigned(S.Signed); _b.SetRadix(S.Radix); _b.Computed += (e, r) => w.Remember($"{e}{Of(_b.Radix)}", null, r + Of(_b.Radix));
        _sum = w.Text("", 16, sub: true); _sum.HorizontalAlignment = HorizontalAlignment.Right; _show = new TextBlock { FontFamily = Skin.DisplayFont, FontWeight = FontWeight.Light, FontSize = 60, Foreground = P.Text }; AutomationProperties.SetLiveSetting(_show, AutomationLiveSetting.Polite);
        var box = new Viewbox { Child = _show, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Right, Height = 66 }; var face = new StackPanel { Margin = new Thickness(12, 0, 12, 4), Background = Brushes.Transparent }; face.Children.Add(_sum); face.Children.Add(box); w.Gestures(face, () => w.CopyText(_b.In(_b.Radix, _b.Raw, false)), () => { if (_b.Back()) Refresh(); }); AutomationProperties.SetName(face, "Display");
        var list = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        foreach (var (radix, name, full) in new[] { (16, "HEX", "Hexadecimal"), (10, "DEC", "Decimal"), (8, "OCT", "Octal"), (2, "BIN", "Binary") })
        {
            var n = w.Text(name, 13, sub: true, weight: FontWeight.SemiBold); n.Width = 46; var v = w.Text("", 15); v.FontFamily = Skin.MonoFont; v.HorizontalAlignment = HorizontalAlignment.Left; var vb = new Viewbox { Child = v, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, MaxHeight = 22 }; var d = new DockPanel(); DockPanel.SetDock(n, Dock.Left); d.Children.Add(n);
            var copy = w.IconButton(Glyph.Copy, "Copy " + full.ToLowerInvariant(), () => w.CopyText(_b.In(radix, _b.Raw, false))); DockPanel.SetDock(copy, Dock.Right); d.Children.Add(copy); d.Children.Add(vb); var row = new Border { Child = d, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 0, 0, 0), Height = 36, Background = Brushes.Transparent }; AutomationProperties.SetName(row, full); Music.Kit.Pressable(row, () => { _b.SetRadix(radix); S.Radix = radix; w.SaveSettings(); Refresh(); }); list.Children.Add(row); _bases.Add((radix, row, n, v));
        }
        _size = Small("64-bit", "Word size", Sizes); _sign = Small("Signed", "Signed or unsigned", () => { _b.SetSigned(!_b.Signed); S.Signed = _b.Signed; w.SaveSettings(); Refresh(); }); _bitsButton = Small("Bits", "Show the bits", () => { _showBits = !_showBits; Arrange(); Refresh(); });
        _char = w.Text("", 14, sub: true); _char.Margin = new Thickness(10, 0, 0, 0); var opts = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) }; opts.Children.Add(_size); opts.Children.Add(_sign); opts.Children.Add(_bitsButton); opts.Children.Add(_char);
        _bits = new BitGrid(_b, () => P, () => Refresh()) { Margin = new Thickness(4, 4, 4, 8) };
        PadKey D(int d) => new("0123456789ABCDEF"[d].ToString(), KeyStyle.Digit, () => _b.Digit(d), Hot: "0123456789ABCDEF"[d].ToString() + "0123456789abcdef"[d], Can: () => _b.Takes(d)); PadKey O(BitOp o, string label, string name, string? hot = null, KeyStyle st = KeyStyle.Science) => new(label, st, () => _b.Operator(o), name, Hot: hot, Lit: () => _b.Waiting == o); PadKey F(string label, string name, Action a) => new(label, KeyStyle.Science, a, name);
        _pad = new KeyPad(w,
        [
            [O(BitOp.And, "AND", "And", "&"), O(BitOp.Or, "OR", "Or", "|"), O(BitOp.Xor, "XOR", "Exclusive or", "^"), F("NOT", "Not: every bit the other way", _b.Not) with { Hot = "~" }, new("AC", KeyStyle.Function, _b.Clear, "Clear")],
            [O(BitOp.ShiftLeft, "<<", "Shift left by", "<"), O(BitOp.ShiftRight, ">>", "Shift right by", ">"), O(BitOp.Nor, "NOR", "Nor"), O(BitOp.Mod, "mod", "Remainder", "%"), new("⌫", KeyStyle.Function, () => _b.Back(), "Delete the last digit")],
            [new("(", KeyStyle.Science, _b.Open, "Open bracket", Hot: "("), D(13), D(14), D(15), O(BitOp.Divide, "÷", "Divide", "/÷", KeyStyle.Operator)],
            [new(")", KeyStyle.Science, _b.Close, "Close bracket", Hot: ")"), D(10), D(11), D(12), O(BitOp.Multiply, "×", "Multiply", "*×", KeyStyle.Operator)],
            [F("RoL", "Rotate left by one bit", () => _b.Rotate(true)), D(7), D(8), D(9), O(BitOp.Subtract, "−", "Minus", "-−", KeyStyle.Operator)],
            [F("RoR", "Rotate right by one bit", () => _b.Rotate(false)), D(4), D(5), D(6), O(BitOp.Add, "+", "Plus", "+", KeyStyle.Operator)],
            [F("Bytes ⇄", "The bytes in the other order", _b.FlipBytes), D(1), D(2), D(3), new("±", KeyStyle.Function, _b.Negate, "Plus minus")],
            [F("Bits ⇄", "The bits in the other order", _b.FlipBits), D(0) with { Span = 2 }, new("00", KeyStyle.Digit, () => { _b.Digit(0); _b.Digit(0); }, "Two zeros"), new("=", KeyStyle.Operator, _b.Equal, "Equals", Hot: "=")],
        ], Refresh);
        _top.RowDefinitions.Add(new(GridLength.Auto)); _top.RowDefinitions.Add(new(GridLength.Auto)); _top.RowDefinitions.Add(new(GridLength.Auto)); _top.RowDefinitions.Add(new(GridLength.Star)); foreach (var (c, r) in new (Control, int)[] { (face, 0), (list, 1), (opts, 2) }) { SetRow(c, r); _top.Children.Add(c); }
        Children.Add(_top); Children.Add(_under); Margin = new Thickness(14, 0, 14, 12); SizeChanged += (_, _) => Arrange(); Arrange(); Refresh();
    }
    static string Of(int radix) => radix switch { 16 => " (hex)", 8 => " (oct)", 2 => " (bin)", _ => "" };
    GlassButton Small(string text, string name, Action a) { var b = new GlassButton(null, text) { Margin = new Thickness(0, 0, 8, 4) }; b.SetRest(P.Card); b.SetForeground(P.Text); AutomationProperties.SetName(b, name); b.ToolTip = name; b.Click += a; return b; }
    void Sizes() => _w.ShowMenu(new[] { 8, 16, 32, 64 }.Select(n => new MenuItemSpec(n == _b.Bits ? Glyph.Check : "", $"{n}-bit", () => { _b.SetBits(n); S.WordSize = n; _w.SaveSettings(); _bits.InvalidateMeasure(); Refresh(); }, Hint: n switch { 8 => "byte", 16 => "word", 32 => "int", _ => "long" })).ToList(), _size);

    void Arrange()
    {
        double w = Bounds.Width, h = Bounds.Height; if (w <= 0) return; _wide = w >= 820 || w >= 640 && h < 620; ColumnDefinitions.Clear(); RowDefinitions.Clear(); foreach (var c in new Control[] { _pad, _bits }) (c.Parent as Panel)?.Children.Remove(c); _bitsButton.IsVisible = !_wide; _bitsButton.SetAccent(_showBits); if (!_showBits) { _bitsButton.SetRest(P.Card); _bitsButton.SetForeground(P.Text); }
        if (_wide) { ColumnDefinitions.Add(new(new GridLength(1.1, GridUnitType.Star))); ColumnDefinitions.Add(new(GridLength.Star)); SetColumn(_under, 1); SetRow(_under, 0); _under.Margin = new Thickness(18, 4, 0, 0); SetRow(_bits, 3); _top.Children.Add(_bits); _under.Children.Add(_pad); _pad.IsVisible = true; }
        else { RowDefinitions.Add(new(GridLength.Auto)); RowDefinitions.Add(new(GridLength.Star)); SetColumn(_under, 0); SetRow(_under, 1); _under.Margin = default; if (_showBits) { SetRow(_bits, 0); _under.Children.Add(_bits); } else _under.Children.Add(_pad); }
        bool low = !_wide && h < 560; foreach (var b in _bases) b.Row.IsVisible = !low || b.Radix is 16 or 10 || b.Radix == _b.Radix;
    }
    void Refresh()
    {
        _show.Text = _b.Display; AutomationProperties.SetName(_show, _b.Display); _sum.Text = _b.Expression + (_b.Waiting is null && _b.Expression.Length > 0 && _b.Error is null ? " …" : ""); if (_b.Expression.Length == 0) _sum.Text = " ";
        foreach (var (r, row, n, v) in _bases) { v.Text = _b.In(r, _b.Raw); bool on = r == _b.Radix; row.Background = on ? P.Card : Brushes.Transparent; n.Foreground = on ? P.Text : P.SubText; AutomationProperties.SetItemStatus(row, on ? "Selected" : ""); }
        _size.Text = $"{_b.Bits}-bit"; AutomationProperties.SetName(_size, "Word size"); _sign.Text = _b.Signed ? "Signed" : "Unsigned"; AutomationProperties.SetName(_sign, "Signed or unsigned"); _char.Text = _b.Character is { Length: > 0 } c ? $"Character “{c}”" : ""; _pad.Refresh(); _bits.InvalidateVisual();
    }
    public override string? CopyText => _b.In(_b.Radix, _b.Raw, false);
    public override void Paste(string text) { if (!_b.Paste(text)) _w.Toast(text.Trim().Length == 0 ? "There's no number to paste" : $"That isn't a whole number that fits in {_b.Bits} bits"); Refresh(); }
    public override bool Press(KeyEventArgs e)
    {
        switch (e.Key) { case Key.Enter: _pad.Flash("="); _b.Equal(); break; case Key.Escape or Key.Delete or Key.Clear: _b.Clear(); break; case Key.Back: _b.Back(); break; case Key.F9: _b.Negate(); break; default: return false; }
        Refresh(); return true;
    }
    public override bool Write(string text)
    {
        bool any = false;
        foreach (var c in text)
        {
            int d = "0123456789ABCDEF".IndexOf(char.ToUpperInvariant(c)); Action? a = d >= 0 ? _b.Takes(d) ? () => _b.Digit(d) : null : c switch { '+' => () => _b.Operator(BitOp.Add), '-' or '−' => () => _b.Operator(BitOp.Subtract), '*' or '×' or 'x' => () => _b.Operator(BitOp.Multiply), '/' or '÷' => () => _b.Operator(BitOp.Divide), '%' => () => _b.Operator(BitOp.Mod), '&' => () => _b.Operator(BitOp.And), '|' => () => _b.Operator(BitOp.Or), '^' => () => _b.Operator(BitOp.Xor), '~' => _b.Not, '<' => () => _b.Operator(BitOp.ShiftLeft), '>' => () => _b.Operator(BitOp.ShiftRight), '(' => _b.Open, ')' => _b.Close, '=' => _b.Equal, _ => null };
            if (a is null) continue; _pad.Flash(c.ToString()); a(); any = true;
        }
        if (any) Refresh(); return any;
    }
}

/// <summary>The bits, eight or sixteen in a row, the highest first. A click turns one over.</summary>
sealed class BitGrid : Control
{
    readonly ProgrammerBrain _b; readonly Func<AppPalette> _p; readonly Action _changed; int _over = -1;
    public BitGrid(ProgrammerBrain b, Func<AppPalette> p, Action changed) { _b = b; _p = p; _changed = changed; Cursor = Cursors.Hand; AutomationProperties.SetName(this, "Bits"); PointerMoved += (_, e) => Over(At(e.GetPosition(this))); PointerExited += (_, _) => Over(-1); this.OnClick(() => { if (_over >= 0) { _b.ToggleBit(_over); _changed(); } }); PointerPressed += (_, e) => Over(At(e.GetPosition(this))); }
    void Over(int bit) { if (_over == bit) return; _over = bit; InvalidateVisual(); }
    int Cols => Bounds.Width >= 600 ? 16 : 8; int Rows => Math.Max(1, _b.Bits / Cols); double Row => Math.Clamp(Bounds.Height / Rows, 30, 56);
    protected override Size MeasureOverride(Size a) { int cols = a.Width >= 600 ? 16 : 8; return new(double.IsInfinity(a.Width) ? 400 : a.Width, Math.Min(double.IsInfinity(a.Height) ? 9999 : a.Height, _b.Bits / cols * 44)); }
    /// <summary>Where a bit is (for the checks too).</summary>
    internal Rect Cell(int bit) { int n = _b.Bits - 1 - bit, c = n % Cols; double w = Bounds.Width / Cols; return new(c * w, n / Cols * Row, w, Row); }
    int At(Point p) { for (int i = 0; i < _b.Bits; i++) if (Cell(i).Contains(p)) return i; return -1; }
    public override void Render(DrawingContext dc)
    {
        var p = _p(); dc.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        for (int i = 0; i < _b.Bits; i++)
        {
            var r = Cell(i); bool on = _b.Bit(i); var box = r.Deflate(new Thickness(2 + (i % 8 == 7 && r.X > 0 ? 3 : 0), 2, 2, 2)); dc.DrawRectangle(on ? Skin.AccentBrush : i == _over ? p.CardHover : p.Card, on ? new Pen(p.AccentOutline, 1) : null, box, 7, 7);
            var t = new FormattedText(on ? "1" : "0", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Skin.UiFont, FontStyle.Normal, on ? FontWeight.SemiBold : FontWeight.Normal), Math.Min(17, box.Height * 0.46), on ? Skin.OnAccent : p.Text); dc.DrawText(t, new Point(box.Center.X - t.Width / 2, box.Y + box.Height * 0.06));
            var n = new FormattedText(i.ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Skin.UiFont), Math.Max(8, Math.Min(10, box.Height * 0.27)), on ? Skin.OnAccent : p.SubText); dc.DrawText(n, new Point(box.Center.X - n.Width / 2, box.Bottom - n.Height - 1));
        }
    }
}
