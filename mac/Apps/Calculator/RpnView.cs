using System.Globalization;
using Arctolite.Core.Apps.Calculator;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>Reverse Polish notation: the stack in view, a keypad that works on its top.</summary>
sealed class RpnView : PageView
{
    readonly CalculatorWindow _w; readonly RpnStack _r = new(); readonly StackPanel _list = new() { VerticalAlignment = VerticalAlignment.Bottom }; readonly ScrollViewer _scroll; readonly TextBlock _entry, _error; readonly KeyPad _pad; bool _inv; AppPalette P => _w.P;
    public RpnView(CalculatorWindow w)
    {
        _w = w; _r.Radians = w.Settings.Radians; _r.Load(w.Settings.RpnStack.Select(CalcValue.TryParseInvariant).OfType<CalcValue>()); _r.Computed += (e, v) => w.Remember(e, v); Margin = new Thickness(14, 0, 14, 12); RowDefinitions.Add(new(GridLength.Star) { MinHeight = 96 }); RowDefinitions.Add(new(GridLength.Auto)); RowDefinitions.Add(new(new GridLength(2.6, GridUnitType.Star)));
        _scroll = new ScrollViewer { Content = _list, Margin = new Thickness(6, 0, 6, 2) }; Children.Add(_scroll); _entry = new TextBlock { FontFamily = Skin.DisplayFont, FontWeight = FontWeight.Light, FontSize = 46, Foreground = P.Text, HorizontalAlignment = HorizontalAlignment.Right }; _error = w.Text("", 13, sub: true); _error.VerticalAlignment = VerticalAlignment.Center;
        var face = new DockPanel { Margin = new Thickness(12, 0, 12, 4), Height = 58, Background = Brushes.Transparent }; DockPanel.SetDock(_error, Dock.Left); face.Children.Add(_error); face.Children.Add(new Viewbox { Child = _entry, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Right }); SetRow(face, 1); Children.Add(face); w.Gestures(face, () => w.CopyText(CopyText ?? "0"), () => { _r.Back(); Refresh(); }); AutomationProperties.SetName(face, "Display");
        PadKey D(int d) => new(d.ToString(), KeyStyle.Digit, () => _r.Digit(d), Hot: d.ToString()); PadKey B(string l, CalcOp o, string name, string? hot = null, KeyStyle s = KeyStyle.Science) => new(l, s, () => _r.Binary(o), name, Hot: hot); PadKey F(string l, CalcFunc f, string name, string? inv = null, CalcFunc g = 0, string? iname = null) => new(l, KeyStyle.Science, () => _r.Apply(_inv && inv is not null ? g : f), name, Says: inv is null ? null : () => _inv ? inv : l); PadKey S(string l, string name, Action a, KeyStyle s = KeyStyle.Function) => new(l, s, a, name);
        _pad = new KeyPad(w,
        [
            [S("Undo", "Undo the last step", _r.Undo), S("Swap", "Swap the top two", _r.Swap), S("Drop", "Throw away the top", _r.Drop), S("Roll", "The top goes to the bottom", () => _r.Roll(true)), S("Clear", "Empty the stack", _r.Clear)],
            [F("sin", CalcFunc.Sin, "Sine", "sin⁻¹", CalcFunc.Asin), F("cos", CalcFunc.Cos, "Cosine", "cos⁻¹", CalcFunc.Acos), F("tan", CalcFunc.Tan, "Tangent", "tan⁻¹", CalcFunc.Atan), new("yˣ", KeyStyle.Science, () => _r.Binary(_inv ? CalcOp.Root : CalcOp.Power), "Power", Hot: "^", Says: () => _inv ? "ˣ√y" : "yˣ"), new("Inv", KeyStyle.Science, () => _inv = !_inv, "Inverse functions", Lit: () => _inv)],
            [F("ln", CalcFunc.Ln, "Natural log", "eˣ", CalcFunc.Exp), F("log", CalcFunc.Log10, "Log base 10", "10ˣ", CalcFunc.Pow10), F("√x", CalcFunc.Sqrt, "Square root", "x²", CalcFunc.Square), F("1/x", CalcFunc.Reciprocal, "Reciprocal"), new("Deg", KeyStyle.Science, () => { _r.Radians = !_r.Radians; w.Settings.Radians = _r.Radians; w.SaveSettings(); }, "Degrees or radians", Says: () => _r.Radians ? "Rad" : "Deg")],
            [D(7), D(8), D(9), B("÷", CalcOp.Divide, "Divide", "/÷", KeyStyle.Operator), new("π", KeyStyle.Science, () => _r.Push(_inv ? CalcMath.E : CalcMath.Pi), "Pi", Says: () => _inv ? "e" : "π", Hot: "p")],
            [D(4), D(5), D(6), B("×", CalcOp.Multiply, "Multiply", "*×", KeyStyle.Operator), new("x!", KeyStyle.Science, () => _r.Apply(CalcFunc.Factorial), "Factorial", Hot: "!")],
            [D(1), D(2), D(3), B("−", CalcOp.Subtract, "Minus", "-−", KeyStyle.Operator), new("%", KeyStyle.Science, _r.Percent, "Percent of the one below", Hot: "%")],
            [D(0), new(".", KeyStyle.Digit, _r.Point, "Decimal point", Hot: ".,"), S("±", "Plus minus", _r.Sign), B("+", CalcOp.Add, "Plus", "+", KeyStyle.Operator), new("Enter", KeyStyle.Operator, _r.Enter, "Enter", Hot: "\n")],
        ], Refresh); SetRow(_pad, 2); Children.Add(_pad); Refresh();
    }
    void Refresh()
    {
        _list.Children.Clear(); bool typing = _r.Entry is not null; int n = _r.Items.Count, shown = typing ? n : n - 1; // the top is the big number unless something is being typed
        if (n == 0 && !typing) { var hint = _w.Text("Type a number, then Enter. 3 Enter 4 + makes 7.", 14, sub: true, wrap: true); hint.HorizontalAlignment = HorizontalAlignment.Center; hint.TextAlignment = TextAlignment.Center; hint.Margin = new Thickness(0, 0, 0, 18); _list.Children.Add(hint); }
        for (int i = 0; i < shown; i++)
        {
            int at = i; var row = new DockPanel { MinHeight = 36, Background = Brushes.Transparent }; var no = _w.Text((n - i).ToString(CultureInfo.InvariantCulture), 12, sub: true); no.Width = 28; DockPanel.SetDock(no, Dock.Left); row.Children.Add(no); var more = _w.IconButton(Glyph.More, "More for number " + (n - i), () => { }); more.Click += () => Menu(at, more); DockPanel.SetDock(more, Dock.Right); row.Children.Add(more); var v = _w.Text(_w.Show(_r.Items[i]), 22); v.HorizontalAlignment = HorizontalAlignment.Right; v.Margin = new Thickness(0, 0, 6, 0); row.Children.Add(v); row.OnRightClick(() => Menu(at, row)); _list.Children.Add(row);
        }
        _entry.Text = typing ? CalcFormat.FormatEntry(_r.Entry!) : n > 0 ? _w.Show(_r.Items[^1]) : "0"; AutomationProperties.SetName(_entry, _entry.Text); _error.Text = _r.Error ?? ""; _error.Foreground = Skin.Danger; _pad.Refresh(); Dispatcher.BeginInvoke(DispatcherPriority.Loaded, _scroll.ScrollToBottom); _w.Settings.RpnStack = _r.Items.Select(v => v.ToString()).ToList();
    }
    void Menu(int at, Control where) => _w.ShowMenu([new(Glyph.Copy, "Copy", () => _w.CopyText(CalcFormat.Format(_r.Items[at], 16, false))), new(Glyph.Add, "Put a copy on top", () => { _r.Push(_r.Items[at]); Refresh(); }), new(Glyph.Delete, "Take it out", () => { _r.Remove(at); Refresh(); }, Danger: true)], where);
    public override void Leave() => _w.SaveSettings();
    public override string? CopyText => _r.Entry?.TrimEnd('.') ?? (_r.Items.Count > 0 ? CalcFormat.Format(_r.Items[^1], 16, false) : null);
    public override void Paste(string text) { if (_w.ReadNumber(text) is { } v) { _r.Push(v); Refresh(); } else _w.Toast("That isn't a number or a sum"); }
    public override bool Press(KeyEventArgs e)
    {
        switch (e.Key) { case Key.Enter: _pad.Flash("\n"); _r.Enter(); break; case Key.Escape or Key.Clear: _r.Clear(); break; case Key.Back: _r.Back(); break; case Key.Delete: _r.Drop(); break; case Key.F9: _r.Sign(); break; case Key.Up or Key.Down: _r.Roll(e.Key == Key.Down); break; case Key.Left or Key.Right: _r.Swap(); break; case Key.Z when e.KeyModifiers == KeyModifiers.Meta: _r.Undo(); break; default: return false; }
        Refresh(); return true;
    }
    public override bool Write(string text)
    {
        bool any = false;
        foreach (var c in text) { Action? a = c switch { >= '0' and <= '9' => () => _r.Digit(c - '0'), '.' or ',' => _r.Point, '+' => () => _r.Binary(CalcOp.Add), '-' or '−' => () => _r.Binary(CalcOp.Subtract), '*' or 'x' or '×' => () => _r.Binary(CalcOp.Multiply), '/' or '÷' => () => _r.Binary(CalcOp.Divide), '^' => () => _r.Binary(CalcOp.Power), '%' => _r.Percent, '!' => () => _r.Apply(CalcFunc.Factorial), 'p' => () => _r.Push(CalcMath.Pi), _ => null }; if (a is null) continue; _pad.Flash(c.ToString()); a(); any = true; }
        if (any) Refresh(); return any;
    }
}
