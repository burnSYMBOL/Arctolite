namespace Arctolite.UI.Apps.Calculator;

/// <summary>What the calculator's window shows.</summary>
public enum CalcPage { Keys, Notepad, Programmer, Rpn, Graph, Tools }

/// <summary>One of the window's pages besides the keypad. It gets the keys that no text box wants.</summary>
abstract class PageView : Grid
{
    /// <summary>True when the page did something with the key.</summary>
    public virtual bool Press(KeyEventArgs e) => false;
    public virtual bool Write(string text) => false;
    /// <summary>The page is about to go (or the window to close): keep what it holds.</summary>
    public virtual void Leave() { }
    /// <summary>⌘C with nothing selected, ⌘V outside a text box.</summary>
    public virtual string? CopyText => null;
    public virtual void Paste(string text) { }
    public virtual void Print() { }
}

/// <summary>A key of a <see cref="KeyPad"/>: what it says and does, whether it's lit, whether it can be used.</summary>
sealed record PadKey(string Label, KeyStyle Style, Action Act, string? Name = null, int Span = 1, string? Hot = null, Func<bool>? Lit = null, Func<bool>? Can = null, Func<string>? Says = null);

/// <summary>Rows of round keys that share the room there is.</summary>
sealed class KeyPad : Grid
{
    readonly List<(CalcKey Key, PadKey Def)> _keys = []; readonly CalculatorWindow _w; readonly int _cols, _rows;
    public KeyPad(CalculatorWindow w, PadKey[][] rows, Action after)
    {
        _w = w; _rows = rows.Length; _cols = rows[0].Sum(k => k.Span); for (int i = 0; i < _cols; i++) ColumnDefinitions.Add(new(GridLength.Star)); for (int i = 0; i < _rows; i++) RowDefinitions.Add(new(GridLength.Star));
        for (int r = 0; r < rows.Length; r++) { int c = 0; foreach (var d in rows[r]) { var k = new CalcKey(d.Label, d.Style, KeyColors.For(d.Style, w.P.IsLight, false, w.OperatorFill), d.Name) { ToolTip = d.Name }; k.Click += () => { d.Act(); after(); }; SetRow(k, r); SetColumn(k, c); SetColumnSpan(k, d.Span); Children.Add(k); _keys.Add((k, d)); c += d.Span; } }
        SizeChanged += (_, _) => Fit(); Refresh();
    }
    void Fit() { double w = Bounds.Width / _cols, h = Bounds.Height / _rows, gap = Math.Clamp(Math.Min(w, h) * 0.12, 3, 12); foreach (var (k, d) in _keys) { k.Width = Math.Max(0, w * d.Span - gap); k.Height = Math.Max(0, h - gap); k.HorizontalAlignment = HorizontalAlignment.Center; k.VerticalAlignment = VerticalAlignment.Center; } }
    public void Refresh()
    {
        foreach (var (k, d) in _keys)
        {
            if (d.Says is { } s && k.Label != s()) { k.Label = s(); if (d.Name is not null) AutomationProperties.SetName(k, d.Name); } bool can = d.Can?.Invoke() ?? true; k.IsEnabled = can; k.Opacity = can ? 1 : 0.28; bool lit = d.Lit?.Invoke() ?? false;
            k.SetColors(KeyColors.For(d.Style, _w.P.IsLight, lit, _w.OperatorFill)); AutomationProperties.SetItemStatus(k, lit ? "On" : ""); if (d.Style == KeyStyle.Operator) { k.BorderThickness = new Thickness(1); k.BorderBrush = _w.OperatorFill is null ? _w.P.AccentOutline : null; }
        }
    }
    /// <summary>Lights the key a typed character stands for.</summary>
    public void Flash(string hot) { foreach (var (k, d) in _keys) if (d.Hot is { } h && h.Contains(hot, StringComparison.Ordinal)) { k.Flash(false); return; } }
}
