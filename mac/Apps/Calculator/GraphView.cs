using System.Globalization;
using Arctolite.Core.Apps.Calculator;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>Curves of up to six functions of x, to move about in and read off.</summary>
sealed class GraphView : PageView
{
    internal const int Most = 6;
    static readonly string[] OnDark = ["#4DA3FF", "#FF7A6B", "#5FD38D", "#FFC247", "#C08BFF", "#4FD6E0"], OnLight = ["#0A62C9", "#C8321F", "#1C7F45", "#9A6200", "#7A3FD0", "#0B7285"];
    readonly CalculatorWindow _w; readonly StackPanel _rows = new(); readonly Plane _plane; readonly TextBlock _read; readonly StackPanel _spots = new(); readonly ScrollViewer _left; readonly Grid _right = new(); readonly GlassButton _add, _deg; readonly Debouncer _later = new(TimeSpan.FromMilliseconds(250)); AppPalette P => _w.P;
    List<string> Texts => _w.Settings.Graphs;

    public GraphView(CalculatorWindow w)
    {
        _w = w; if (Texts.Count == 0) Texts.Add("x^2 − 3"); _plane = new Plane(() => P) { Degrees = w.Settings.GraphDegrees }; _plane.Moved += () => _later.Run(Spots); _plane.Traced += Read;
        _add = new GlassButton(Glyph.Add, "Another function") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 8, 6) }; _add.Click += () => { if (Texts.Count >= Most) return; Texts.Add(""); Fill(); _rows.Children.OfType<DockPanel>().Last().Children.OfType<GlassTextBox>().First().Box.Focus(); };
        _deg = new GlassButton(null, "") { Margin = new Thickness(0, 6, 0, 6) }; _deg.ToolTip = "Whether sin, cos and tan take radians or degrees"; _deg.Click += () => { w.Settings.GraphDegrees = !w.Settings.GraphDegrees; w.SaveSettings(); _plane.Degrees = w.Settings.GraphDegrees; if (_plane.Degrees && _plane.W < 40) _plane.Look(-360, 360, -2, 2); else if (!_plane.Degrees && _plane.W > 300) _plane.Home(); Fill(); };
        var buttons = new WrapPanel(); buttons.Children.Add(_add); buttons.Children.Add(_deg); var left = new StackPanel { Margin = new Thickness(0, 0, 4, 0) }; left.Children.Add(_rows); left.Children.Add(buttons); var h = w.Text("Points in view", 13, sub: true, weight: FontWeight.SemiBold); h.Margin = new Thickness(2, 10, 0, 4); left.Children.Add(h); left.Children.Add(_spots); _left = new ScrollViewer { Content = left };
        _read = w.Text("", 14); var pill = new Border { Child = _read, Background = P.Card, CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 7, 12, 7), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12), IsHitTestVisible = false, IsVisible = false }; _pill = pill;
        var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10), Spacing = 6 }; foreach (var (g, n, a) in new (string, string, Action)[] { ("sf:plus.magnifyingglass", "Closer", () => _plane.Zoom(0.6)), ("sf:minus.magnifyingglass", "Further away", () => _plane.Zoom(1 / 0.6)), ("sf:arrow.up.left.and.down.right.magnifyingglass", "Fit the curves", _plane.Fit), ("sf:scope", "Back to the middle", _plane.Home), (Glyph.More, "More for the graph", More) }) { var b = w.IconButton(g, n, a); b.SetRest(P.Card); tools.Children.Add(b); if (g == Glyph.More) _more = b; }
        _right.Children.Add(new Border { Child = new Border { Child = _plane, CornerRadius = new CornerRadius(15), ClipToBounds = true }, CornerRadius = new CornerRadius(16), BorderBrush = P.Line, BorderThickness = new Thickness(1) }); _right.Children.Add(pill); _right.Children.Add(tools); Children.Add(_left); Children.Add(_right); Margin = new Thickness(16, 0, 16, 14); SizeChanged += (_, _) => Arrange(); Fill();
    }
    readonly Border _pill; GlassButton? _more;
    void Arrange()
    {
        if (Bounds.Width <= 0) return; bool wide = Bounds.Width >= 640; ColumnDefinitions.Clear(); RowDefinitions.Clear(); if (wide) { ColumnDefinitions.Add(new(new GridLength(Math.Clamp(Bounds.Width * 0.3, 230, 330)))); ColumnDefinitions.Add(new(GridLength.Star)); SetColumn(_right, 1); SetRow(_right, 0); SetRow(_left, 0); _right.Margin = new Thickness(12, 0, 0, 0); }
        else { RowDefinitions.Add(new(GridLength.Star)); RowDefinitions.Add(new(new GridLength(0.75, GridUnitType.Star))); SetColumn(_right, 0); SetRow(_right, 0); SetRow(_left, 1); _right.Margin = new Thickness(0, 0, 0, 8); }
    }
    IBrush Ink(int i) => new SolidColorBrush(Color.Parse((P.IsLight ? OnLight : OnDark)[i % Most]));
    void Fill()
    {
        _rows.Children.Clear(); _deg.Text = _plane.Degrees ? "Degrees" : "Radians"; AutomationProperties.SetName(_deg, "Radians or degrees"); _add.IsVisible = Texts.Count < Most;
        for (int i = 0; i < Texts.Count; i++)
        {
            int at = i; var dot = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Ink(i), Margin = new Thickness(4, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }; var box = new GlassTextBox("y = …", Texts[i], 16); AutomationProperties.SetName(box.Box, $"Function {i + 1}"); var no = _w.IconButton(Glyph.Close, $"Remove function {i + 1}", () => { Texts.RemoveAt(at); if (Texts.Count == 0) Texts.Add(""); _w.SaveSettings(); Fill(); }); var why = _w.Text("", 12, wrap: true); why.Foreground = Skin.Danger; why.Margin = new Thickness(30, 0, 0, 2); why.IsVisible = false;
            box.Box.TextChanged += (_, _) => { Texts[at] = box.Text; Draw(why, at); _later.Run(() => { _w.SaveSettings(); Spots(); }); }; var d = new DockPanel { Margin = new Thickness(0, 3, 0, 3) }; DockPanel.SetDock(dot, Dock.Left); DockPanel.SetDock(no, Dock.Right); d.Children.Add(dot); d.Children.Add(no); d.Children.Add(box); _rows.Children.Add(d); _rows.Children.Add(why); Draw(why, i);
        }
        Spots();
    }
    void Draw(TextBlock why, int at)
    {
        string? error = null; if (at < Texts.Count && Texts[at].Trim().Length > 0) GraphFunction.Read(Texts[at], out error, _plane.Degrees); why.Text = error ?? ""; why.IsVisible = error is not null;
        _plane.Curves = Texts.Select((t, i) => (F: t.Trim().Length == 0 ? null : GraphFunction.Read(t, out _, _plane.Degrees), Ink: Ink(i))).Where(c => c.F is not null).Select(c => (c.F!, c.Ink)).ToList(); _plane.InvalidateVisual();
    }
    static string N(double v, double span) { int d = Math.Clamp(3 - (int)Math.Floor(Math.Log10(Math.Max(span, 1e-12))), 0, 10); var r = Math.Round(v, d); return (r == 0 ? 0 : r).ToString("#,0." + new string('#', d), CultureInfo.CurrentCulture); }
    void Read(double? x) { _pill.IsVisible = x is not null && _plane.Curves.Count > 0; if (x is { } v) _read.Text = $"x = {N(v, _plane.W)}" + string.Concat(_plane.Curves.Select(c => "\n" + Short(c.F.Text) + " = " + (c.F.At(v) is var y && double.IsFinite(y) ? N(y, _plane.H) : "no value"))); }
    static string Short(string s) => s.Length > 22 ? s[..22] + "…" : s;
    void Spots()
    {
        _spots.Children.Clear(); var all = new List<(string What, GraphFunction.Spot S, IBrush Ink)>(); double a = _plane.X, b = _plane.X + _plane.W;
        foreach (var (f, ink) in _plane.Curves) { foreach (var s in f.Spots(a, b).Take(12)) all.Add((s.Kind switch { GraphFunction.Mark.Zero => "Crosses zero", GraphFunction.Mark.Low => "Lowest", _ => "Highest" }, s, ink)); if (f.At(0) is var y && double.IsFinite(y) && a <= 0 && b >= 0) all.Add(("At x = 0", new(GraphFunction.Mark.Crossing, 0, y), ink)); }
        for (int i = 0; i < _plane.Curves.Count; i++) for (int k = i + 1; k < _plane.Curves.Count; k++) foreach (var s in GraphFunction.Crossings(_plane.Curves[i].F, _plane.Curves[k].F, a, b).Take(8)) all.Add(("They meet", s, P.Text)); _plane.Spots = all.Where(s => s.What != "At x = 0").Select(s => (s.S.X, s.S.Y, s.Ink)).ToList(); _plane.InvalidateVisual();
        foreach (var (what, s, ink) in all.Take(40)) { var t = $"({N(s.X, _plane.W)}, {N(s.Y, _plane.H)})"; var d = new DockPanel(); var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = ink, Margin = new Thickness(6, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(dot, Dock.Left); d.Children.Add(dot); var v = _w.Text(t, 13, weight: FontWeight.SemiBold); DockPanel.SetDock(v, Dock.Right); d.Children.Add(v); d.Children.Add(_w.Text(what, 13, sub: true)); var row = new Border { Child = d, MinHeight = 36, CornerRadius = new CornerRadius(9), Padding = new Thickness(0, 0, 8, 0), Background = Brushes.Transparent }; AutomationProperties.SetName(row, $"{what} {t}"); Music.Kit.Pressable(row, () => _w.CopyText(t)); _spots.Children.Add(row); }
        if (all.Count == 0) { var none = _w.Text(_plane.Curves.Count == 0 ? "Type a function of x, like x^2 − 3, 2 sin(x) or e^(−x²)" : "None between these edges", 13, sub: true, wrap: true); none.Margin = new Thickness(2, 2, 0, 0); _spots.Children.Add(none); }
    }
    void More() => _w.ShowMenu([new(Glyph.Copy, "Copy the picture", () => _ = CopyPicture()), new(Glyph.Download, "Save the picture…", () => _ = SavePicture()), new("sf:tablecells", "Copy a table of values", Table), new("sf:arrow.left.and.right", "Set the edges…", () => _ = Edges())], _more);
    internal RenderTargetBitmap Picture() { var size = new PixelSize(Math.Max(2, (int)_plane.Bounds.Width * 2), Math.Max(2, (int)_plane.Bounds.Height * 2)); var b = new RenderTargetBitmap(size, new Vector(192, 192)); b.Render(_plane); return b; }
    async Task CopyPicture() { try { using var b = Picture(); if (_w.Clipboard is { } c) await Avalonia.Input.Platform.ClipboardExtensions.SetBitmapAsync(c, b); _w.Toast("Picture copied"); } catch (Exception e) { Log.Warn("Graph picture: " + e.GetType().Name); _w.Toast("The picture couldn't be copied"); } }
    async Task SavePicture() { if (await Pick.Save(_w, "Save the graph", "Graph.png", "png") is not { } at) return; try { using var b = Picture(); b.Save(at); _w.Toast("Saved", "Show in Finder", () => Mac.Reveal(at)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _w.Toast("It couldn't be saved there: " + e.Message); } }
    void Table()
    {
        if (_plane.Curves.Count == 0) { _w.Toast("There's no function yet"); return; } double step = Plane.Step(_plane.W, 20); var b = new System.Text.StringBuilder("x"); foreach (var c in _plane.Curves) b.Append('\t').Append(c.F.Text); for (double x = Math.Ceiling(_plane.X / step) * step; x <= _plane.X + _plane.W; x += step) { b.Append('\n').Append(N(x, _plane.W)); foreach (var c in _plane.Curves) { var y = c.F.At(x); b.Append('\t').Append(double.IsFinite(y) ? N(y, _plane.H) : ""); } } _w.CopyText(b.ToString(), "Table copied, ready to paste into a spreadsheet");
    }
    async Task Edges()
    {
        double z(string s, double or) => _w.ReadNumber(s)?.ToDouble() ?? or; if (await _w.Ask("The edges of the graph", "x from … to …", $"{N(_plane.X, _plane.W)} to {N(_plane.X + _plane.W, _plane.W)}") is not { } t) return; var p = t.Split(["to", "…", ";"], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries); if (p.Length != 2 || z(p[0], double.NaN) is not (var a and > double.NegativeInfinity) || z(p[1], double.NaN) is not (var b and > double.NegativeInfinity) || !(b - a > 1e-9)) { _w.Toast("Write it like: -5 to 5"); return; } _plane.Look(a, b, _plane.Y, _plane.Y + _plane.H);
    }
    public override void Leave() => _w.SaveSettings();
    public override string? CopyText => null;
    public override bool Press(KeyEventArgs e)
    {
        double s = 0.12; switch (e.Key) { case Key.Left: _plane.Pan(-s, 0); break; case Key.Right: _plane.Pan(s, 0); break; case Key.Up: _plane.Pan(0, s); break; case Key.Down: _plane.Pan(0, -s); break; case Key.OemPlus or Key.Add: _plane.Zoom(0.7); break; case Key.OemMinus or Key.Subtract: _plane.Zoom(1 / 0.7); break; case Key.D0 when e.KeyModifiers != KeyModifiers.Meta: _plane.Home(); break; case Key.C when e.KeyModifiers == KeyModifiers.Meta: _ = CopyPicture(); break; default: return false; }
        return true;
    }
    internal Plane Area => _plane;
}

/// <summary>The squared paper and the curves on it. Drawn only when something changes.</summary>
sealed class Plane : Control
{
    readonly Func<AppPalette> _p; public Plane(Func<AppPalette> p)
    {
        _p = p; ClipToBounds = true; Focusable = false; Cursor = Cursors.Cross; AutomationProperties.SetName(this, "Graph"); Touch.SetDrags(this, true); Point? from = null; bool moved = false;
        PointerPressed += (_, e) => { if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return; if (e.ClickCount == 2) { Zoom(0.5, e.GetPosition(this)); e.Handled = true; return; } from = e.GetPosition(this); moved = false; e.Pointer.Capture(this); e.Handled = true; };
        PointerMoved += (_, e) => { var at = e.GetPosition(this); if (from is { } f) { if (!moved && Point.Distance(f, at) < 4) return; moved = true; X -= (at.X - f.X) / Math.Max(1, Bounds.Width) * W; Y += (at.Y - f.Y) / Math.Max(1, Bounds.Height) * H; from = at; Changed(); } else Trace(at.X); };
        PointerReleased += (_, e) => { if (from is null) return; from = null; e.Pointer.Capture(null); if (!moved) Trace(e.GetPosition(this).X); }; PointerCaptureLost += (_, _) => from = null; PointerExited += (_, _) => { if (from is null) Trace(null); };
        PointerWheelChanged += (_, e) => { e.Handled = true; if (e.KeyModifiers is KeyModifiers.Shift or KeyModifiers.Alt) { Pan(-e.Delta.X * 0.04 - e.Delta.Y * 0.04, 0); return; } Zoom(Math.Pow(1.12, -e.Delta.Y), e.GetPosition(this)); }; AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) => { e.Handled = true; Zoom(1 / Math.Clamp(1 + e.Delta.X, 0.5, 2), e.GetPosition(this)); });
        SizeChanged += (_, e) => { if (e.PreviousSize.Width <= 0) Home(); else if (e.PreviousSize.Height > 0) { double mid = Y + H / 2; if (!Degrees) { H = W * e.NewSize.Height / Math.Max(1, e.NewSize.Width) * (_round); Y = mid - H / 2; } Changed(); } };
    }
    double _round = 1; // (height of a unit against its width: 1 is square paper)
    public double X { get; private set; } = -10; public double Y { get; private set; } = -7; public double W { get; private set; } = 20; public double H { get; private set; } = 14; public bool Degrees { get; set; }
    public List<(GraphFunction F, IBrush Ink)> Curves { get; set; } = []; public List<(double X, double Y, IBrush Ink)> Spots { get; set; } = []; public event Action? Moved; public event Action<double?>? Traced; double? _trace;
    void Changed() { InvalidateVisual(); Moved?.Invoke(); }
    void Trace(double? at) { _trace = at is { } v ? X + v / Math.Max(1, Bounds.Width) * W : null; Traced?.Invoke(_trace); InvalidateVisual(); }
    public void Look(double a, double b, double c, double d) { if (!(b > a) || !(d > c) || b - a < 1e-9 || b - a > 1e12 || d - c > 1e12 || !double.IsFinite(a + b + c + d)) return; X = a; W = b - a; Y = c; H = d - c; _round = H / W * Bounds.Width / Math.Max(1, Bounds.Height); Changed(); }
    public void Home() { if (Degrees) { Look(-360, 360, -2, 2); return; } double h = 20 * Bounds.Height / Math.Max(1, Bounds.Width); Look(-10, 10, -h / 2, h / 2); }
    public void Zoom(double by, Point? at = null) { double fx = at is { } p ? p.X / Math.Max(1, Bounds.Width) : 0.5, fy = at is { } q ? 1 - q.Y / Math.Max(1, Bounds.Height) : 0.5, w = W * by, h = H * by; Look(X + (W - w) * fx, X + (W - w) * fx + w, Y + (H - h) * fy, Y + (H - h) * fy + h); }
    public void Pan(double x, double y) { X += x * W; Y += y * H; Changed(); }
    /// <summary>Makes the height suit what the curves do between the left and right edges.</summary>
    public void Fit() { var v = Curves.SelectMany(c => Enumerable.Range(0, 400).Select(i => c.F.At(X + W * i / 399))).Where(double.IsFinite).Order().ToList(); if (v.Count < 2) return; double lo = v[(int)(v.Count * 0.03)], hi = v[(int)(v.Count * 0.97)]; if (hi - lo < 1e-9) { lo -= 1; hi += 1; } double m = (hi - lo) * 0.12; Look(X, X + W, lo - m, hi + m); }
    /// <summary>A step of 1, 2 or 5 times a power of ten, for about so many lines.</summary>
    internal static double Step(double span, double about) { double raw = span / Math.Max(1, about), p = Math.Pow(10, Math.Floor(Math.Log10(raw))), n = raw / p; return p * (n < 1.5 ? 1 : n < 3.5 ? 2 : n < 7.5 ? 5 : 10); }
    double Sx(double x) => (x - X) / W * Bounds.Width; double Sy(double y) => Bounds.Height - (y - Y) / H * Bounds.Height;
    public override void Render(DrawingContext dc)
    {
        var p = _p(); double w = Bounds.Width, h = Bounds.Height; if (w < 2 || h < 2) return; dc.FillRectangle(p.Background, new Rect(0, 0, w, h)); var line = new Pen(p.Line, 1); var axis = new Pen(p.SubText, 1.4); double sx = Degrees && W is > 200 and < 2000 ? W > 900 ? 180 : 90 : Step(W, w / 90), sy = Step(H, h / 70); var face = new Typeface(Skin.UiFont);
        double ax = Math.Clamp(Sy(0), 0, h), ay = Math.Clamp(Sx(0), 0, w); for (double x = Math.Ceiling(X / sx) * sx; x <= X + W; x += sx) { double q = Math.Round(Sx(x)) + 0.5; dc.DrawLine(line, new(q, 0), new(q, h)); } for (double y = Math.Ceiling(Y / sy) * sy; y <= Y + H; y += sy) { double q = Math.Round(Sy(y)) + 0.5; dc.DrawLine(line, new(0, q), new(w, q)); }
        if (X <= 0 && X + W >= 0) dc.DrawLine(axis, new(ay, 0), new(ay, h)); if (Y <= 0 && Y + H >= 0) dc.DrawLine(axis, new(0, ax), new(w, ax));
        FormattedText T(double v, double step) { double r = Math.Abs(v) < step / 1e6 ? 0 : v; return new(Math.Abs(r) is >= 1e6 or (> 0 and < 1e-4) ? r.ToString("0.##E0", CultureInfo.CurrentCulture) : Math.Round(r, 10).ToString("#,0.######", CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 11, p.SubText); }
        for (double x = Math.Ceiling(X / sx) * sx; x <= X + W; x += sx) { if (Math.Abs(x) < sx / 1e6) continue; var t = T(x, sx); double left = Sx(x) - t.Width / 2; if (left < 2 || left + t.Width > w - 2) continue; dc.DrawText(t, new(left, Math.Clamp(ax + 4, 2, h - t.Height - 2))); }
        for (double y = Math.Ceiling(Y / sy) * sy; y <= Y + H; y += sy) { if (Math.Abs(y) < sy / 1e6) continue; var t = T(y, sy); double top = Sy(y) - t.Height / 2; if (top < 2 || top + t.Height > h - 2) continue; double left = ay - t.Width - 5; if (left < 2) left = ay + 5; dc.DrawText(t, new(Math.Min(left, w - t.Width - 2), top)); }
        foreach (var (f, ink) in Curves)
        {
            var g = new StreamGeometry(); using (var c = g.Open())
            {
                bool open = false; double last = double.NaN; int n = (int)Math.Min(4000, w * 2); for (int i = 0; i <= n; i++) { double x = X + W * i / n, y = f.At(x), q = double.IsFinite(y) ? Math.Clamp(Sy(y), -h * 4, h * 5) : double.NaN; if (double.IsNaN(q)) { if (open) c.EndFigure(false); open = false; last = q; continue; }
                    // A jump over the whole height with the curve broken in between (tan, 1/x): no line across.
                    if (open && Math.Abs(q - last) > h * 0.9 && Broken(f, X + W * (i - 1) / n, x)) { c.EndFigure(false); open = false; } var at = new Point(w * i / n, q); if (!open) { c.BeginFigure(at, false); open = true; } else c.LineTo(at); last = q; } if (open) c.EndFigure(false);
            }
            dc.DrawGeometry(null, new Pen(ink, 2.4) { LineJoin = PenLineJoin.Round }, g);
        }
        foreach (var (x, y, ink) in Spots) if (Sy(y) is var q && q > -5 && q < h + 5) dc.DrawEllipse(p.Background, new Pen(ink, 2), new(Sx(x), q), 4, 4);
        if (_trace is { } tx) { double q = Sx(tx); dc.DrawLine(new Pen(p.SubText, 1, DashStyle.Dash), new(q, 0), new(q, h)); foreach (var (f, ink) in Curves) if (f.At(tx) is var y && double.IsFinite(y)) dc.DrawEllipse(ink, new Pen(p.Background, 1.5), new(q, Sy(y)), 5, 5); }
    }
    static bool Broken(GraphFunction f, double a, double b) { double ya = f.At(a), yb = f.At(b); if (Math.Sign(ya) == Math.Sign(yb)) return double.IsNaN(f.At((a + b) / 2)); for (int i = 0; i < 30; i++) { double m = (a + b) / 2, y = f.At(m); if (!double.IsFinite(y)) return true; if (Math.Sign(y) == Math.Sign(ya)) { a = m; ya = y; } else { b = m; yb = y; } } return Math.Abs(ya - yb) > 1; }
}
