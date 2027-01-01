using Arctolite.Core.Apps.Photos;

namespace Arctolite.UI.Photos;

// The editor's drawing part: pen, marker, lines, arrows, boxes, circles and text, kept in the recipe like every other change.
public sealed partial class PhotoEditor
{
    static readonly string[] Tools = ["Select", "Pen", "Marker", "Line", "Arrow", "Box", "Circle", "Text"];
    static readonly (string Name, int Rgb)[] InkColours = [("Red", 0xFF3B30), ("Orange", 0xFF9500), ("Yellow", 0xFFD60A), ("Green", 0x30D158), ("Blue", 0x0A84FF), ("Purple", 0xBF5AF2), ("White", 0xFFFFFF), ("Black", 0x000000)];
    readonly InkLayer _ink = new() { IsHitTestVisible = false }; int _tool = 1, _inkColour = 0xFF3B30, _chosen = -1; double _inkSize = 6; bool _inking; long _inks; Point _inkFrom; List<Point> _inkPoints = []; (Point At, Ink Was)? _dragged;
    /// <summary>Asks for words (title, what's there now); null: none.</summary>
    public Func<string, string, Task<string?>>? Ask { get; set; }
    internal int Chosen => _chosen; internal List<Ink> Inks => PhotoDrawing.List(_recipe.Drawing); internal bool Inking => _ink.Now is not null;

    /// <summary>Goes to the drawing part.</summary>
    public void Draw() => _tabs.Select(Drawn, true);

    void InkPanel(StackPanel stack)
    {
        var tools = new ChoiceChips(Tools, _tool) { HorizontalAlignment = HorizontalAlignment.Center }; tools.SelectionChanged += i => { _tool = i; _chosen = -1; BuildPanel(); _ink.InvalidateVisual(); }; stack.Children.Add(tools); var mine = Inks; if (_chosen >= mine.Count) _chosen = -1; int colour = _chosen >= 0 ? mine[_chosen].Colour : _inkColour;
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 2) };
        foreach (var (name, rgb) in InkColours)
        {
            bool on = rgb == colour; var dot = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromUInt32(0xFF000000u | (uint)rgb)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var b = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(19), BorderThickness = new Thickness(2.5), BorderBrush = on ? White : Brushes.Transparent, Background = Brushes.Transparent, Child = dot, Cursor = Cursors.Hand, Margin = new Thickness(1, 0) }; AutomationProperties.SetName(b, name); AutomationProperties.SetItemStatus(b, on ? "Selected" : ""); b.ToolTip = name;
            Apps.Music.Kit.Pressable(b, () => { _inkColour = rgb; if (_chosen >= 0) Replace("colour", i => i with { Colour = rgb }); BuildPanel(); }); row.Children.Add(b);
        }
        void Button(string glyph, string text, Action act) { var b = new GlassButton(glyph, text, glyphSize: 13) { MinHeight = 36, Margin = new Thickness(10, 1, 0, 1) }; b.Click += act; row.Children.Add(b); }
        if (_chosen >= 0) { if (mine[_chosen].Kind == InkKind.Text) Button("sf:character.cursor.ibeam", "Change the text…", () => _ = Reword(_chosen)); Button(Glyph.Delete, "Delete it", TakeAway); } else if (mine.Count > 0) Button("\uE777", "Take all drawings off", () => { Step("ink" + ++_inks); _recipe = _recipe with { Drawing = null }; All(); });
        stack.Children.Add(row); var value = Ui.Text("", 13, White); double now = _chosen >= 0 ? OnScreen(mine[_chosen]) : _inkSize; value.Text = now.ToString("0"); var s = new GlassSlider(1, 40, Math.Clamp(now, 1, 40), 1); s.ValueChanged += v => { value.Text = v.ToString("0"); _inkSize = v; if (_chosen >= 0) Replace("size", i => Sized(i, v)); };
        var size = Row("Size", s, value, () => s.Value = 6, "How thick, or how big the letters are. Click to put it back"); foreach (var b in ((Panel)size).Children.OfType<GlassButton>()) b.MinHeight = 36; stack.Children.Add(size);
        var hint = Ui.Text(_tool == 0 ? _chosen >= 0 ? "Drag it somewhere else, or change its colour and size." : mine.Count == 0 ? "Nothing is drawn yet: choose a pen, an arrow or text above." : "Click something you drew to move, change or delete it." : _tool == 7 ? "Click where the words should begin." : _tool < 3 ? "Draw on the picture." : "Drag on the picture.", 12.5, Soft, wrap: true); hint.HorizontalAlignment = HorizontalAlignment.Center; hint.Margin = new Thickness(0, 2, 0, 0); stack.Children.Add(hint);
    }

    // Places: on the window ↔ parts of the upright original (a drawing isn't bent by "Upright" and "Sideways").
    double Side => Math.Max(_pw, _ph);
    (double X, double Y) Place(Point p) => PhotoRepair.Source(_recipe with { PerspectiveX = 0, PerspectiveY = 0 }, _pw, _ph, (p.X - _shown.X) / Math.Max(1, _shown.Width), (p.Y - _shown.Y) / Math.Max(1, _shown.Height));
    Point Window((double X, double Y) a) { var m = PhotoDrawing.ToPicture(_recipe, _pw, _ph); var (w, h) = _recipe.OutputSize(_pw, _ph); return new(_shown.X + (m.A * a.X + m.C * a.Y + m.E) / w * _shown.Width, _shown.Y + (m.B * a.X + m.D * a.Y + m.F) / h * _shown.Height); }
    double Thick(double v, InkKind k) => Math.Clamp(v * (k == InkKind.Marker ? 3 : 1) / Math.Max(0.001, _k) / Side, 0.0003, 0.3);
    double OnScreen(Ink i) => Math.Round(i.Size * Side * _k / (i.Kind == InkKind.Marker ? 3 : 1)); const double Letter = 5;   // (letters are five times as high as a line of that size is thick)
    Ink Sized(Ink i, double v) { double to = Thick(v, i.Kind), by = to / i.Size; if (i.Kind != InkKind.Text) return i with { Size = to }; var o = i.Points[0]; return i with { Size = to, Points = i.Points.Select(p => (o.X + (p.X - o.X) * by, o.Y + (p.Y - o.Y) * by)).ToList() }; }

    int InkAt(Point p) { var at = Place(p); var all = Inks; for (int i = all.Count - 1; i >= 0; i--) if (PhotoDrawing.Distance(all[i], at.X, at.Y, _pw, _ph) * Side * _k < 9) return i; return -1; }
    void Keep(List<Ink> all) => _recipe = _recipe with { Drawing = PhotoDrawing.Text(all) };
    void Replace(string what, Func<Ink, Ink> change) { var all = Inks; if (_chosen < 0 || _chosen >= all.Count) return; Step("ink " + what + _chosen); all[_chosen] = change(all[_chosen]); Keep(all); Render(); _ink.InvalidateVisual(); }
    void TakeAway() { var all = Inks; if (_chosen < 0 || _chosen >= all.Count) return; Step("ink" + ++_inks); all.RemoveAt(_chosen); _chosen = -1; Keep(all); All(); }

    bool InkStart(Point p)
    {
        if (_proxyPx is null || !_shown.Contains(p)) return false; if (_tool == 0) { int i = InkAt(p); if (i != _chosen) { _chosen = i; BuildPanel(); } _ink.InvalidateVisual(); if (i < 0) return _zoom > 1.001; _dragged = (p, Inks[i]); Step("ink" + ++_inks); return true; }
        if (Inks.Count >= PhotoDrawing.Most) { Toast("That's as much as one photo can keep."); return false; } if (_tool == 7) { _ = Write(p); return false; } _inking = true; _inkFrom = p; _inkPoints = [p]; _ink.Now = Made(p); _ink.InvalidateVisual(); return true;
    }
    void InkMove(Point p)
    {
        p = new(Math.Clamp(p.X, _shown.X, _shown.Right), Math.Clamp(p.Y, _shown.Y, _shown.Bottom));
        if (_dragged is { } d) { var (a, b) = (Place(d.At), Place(p)); var all = Inks; if (_chosen < 0 || _chosen >= all.Count) return; all[_chosen] = d.Was.Moved(b.X - a.X, b.Y - a.Y); Keep(all); Render(); _ink.InvalidateVisual(); return; }
        if (_tool < 3) { if (((Vector)(p - _inkPoints[^1])).Length < 1.5) return; if (_inkPoints.Count >= PhotoDrawing.MostPoints) return; _inkPoints.Add(p); } _ink.Now = Made(p); _ink.InvalidateVisual();
    }
    /// <summary>What is being drawn, from where the mouse went down to here.</summary>
    Ink Made(Point p)
    {
        var (a, kind) = (_inkFrom, (InkKind)(_tool - 1)); List<Point> at = kind switch { InkKind.Pen or InkKind.Marker => _inkPoints, InkKind.Line or InkKind.Arrow => [a, p], _ => [a, new(p.X, a.Y), p, new(a.X, p.Y)] }; return new(kind, _inkColour, Thick(_inkSize, kind), at.Select(Place).ToList());
    }
    void InkDone()
    {
        if (_dragged is { } d) { _dragged = null; var l = Inks; if (_chosen >= 0 && _chosen < l.Count && PhotoDrawing.Text([l[_chosen]]) == PhotoDrawing.Text([d.Was]) && _undo.Count > 0 && _undo[^1] == _recipe) { _undo.RemoveAt(_undo.Count - 1); Steps_(); } _lastStep = ""; return; }
        if (!_inking) return; _inking = false; if (_ink.Now is not { } i) return; if (_tool > 2 && Far(i) < 4) { _ink.Now = null; _ink.InvalidateVisual(); return; } var all = Inks; Step("ink" + ++_inks); all.Add(i); Keep(all); BuildPanel(); Render();
    }
    double Far(Ink i) { var w = i.Points.Select(Window).ToList(); return Math.Max(w.Max(p => p.X) - w.Min(p => p.X), w.Max(p => p.Y) - w.Min(p => p.Y)); }

    async Task Write(Point p)
    {
        if (Ask is null) return; var words = await Ask("Write on the photo", ""); if (words is null || words.Trim().Length == 0 || !IsOpen || _tab != Drawn) return; double px = _inkSize * Letter; var i = new Ink(InkKind.Text, _inkColour, Thick(_inkSize, InkKind.Text), new[] { p, p + new Point(px, 0), p + new Point(0, px) }.Select(Place).ToList(), words.Trim());
        var all = Inks; Step("ink" + ++_inks); all.Add(i); Keep(all); _tool = 0; _chosen = all.Count - 1; All(); Focus();
    }
    Task ChangeWords(Point p) { int i = InkAt(p); if (i < 0 || Inks[i].Kind != InkKind.Text) return Task.CompletedTask; _chosen = i; return Reword(i); }
    async Task Reword(int i)
    {
        if (Ask is null || i >= Inks.Count) return; var words = await Ask("Change the text", Inks[i].Text); if (words is null || !IsOpen || i >= Inks.Count) return; if (words.Trim().Length == 0) { _chosen = i; TakeAway(); return; } var all = Inks; Step("ink" + ++_inks); all[i] = all[i] with { Text = words.Trim() }; Keep(all); All(); Focus();
    }

    /// <summary>What is being drawn right now (the finished picture follows a moment later), and a frame around the chosen one.</summary>
    sealed class InkLayer : Control
    {
        static readonly IPen Frame = new Pen(Brushes.White, 1.5, new DashStyle([4, 3], 0)).ToImmutable(), Under = new Pen(Brushes.Black, 1.5).ToImmutable(); public Ink? Now;
        public override void Render(DrawingContext dc)
        {
            if (this.FindAncestorOfType<PhotoEditor>() is not { } e || e._tab != Drawn || e._before || e._shown.Width < 1) return; if (Now is { } n) Draw(dc, n, n.Points.Select(e.Window).ToList(), n.Size * e.Side * e._k);
            if (e._chosen >= 0 && e.Inks is var all && e._chosen < all.Count)
            {
                var i = all[e._chosen]; var p = i.Points.Select(e.Window).ToList(); if (i.Kind == InkKind.Text) { double wide = Math.Max(1, i.Text.Split('\n').Max(l => l.Length) * 0.56), tall = i.Text.Split('\n').Length * 1.25; Point a = p[1] - p[0], d = p[2] - p[0]; p = [p[0], p[0] + a * wide, p[0] + d * tall, p[0] + a * wide + d * tall]; }
                double x = p.Min(q => q.X), y = p.Min(q => q.Y), g = 6 + (i.Kind == InkKind.Text ? 0 : i.Size * e.Side * e._k / 2); var r = new Rect(x, y, p.Max(q => q.X) - x, p.Max(q => q.Y) - y).Inflate(g); dc.DrawRectangle(null, Under, r, 4, 4); dc.DrawRectangle(null, Frame, r, 4, 4);
            }
        }
        static void Draw(DrawingContext dc, Ink i, List<Point> p, double thick)
        {
            var b = new SolidColorBrush(Color.FromUInt32((i.Kind == InkKind.Marker ? 0x66000000u : 0xFF000000u) | (uint)i.Colour)); var pen = new Pen(b, Math.Max(0.5, thick), lineCap: i.Kind == InkKind.Marker ? PenLineCap.Flat : PenLineCap.Round, lineJoin: PenLineJoin.Round);
            if (p.Count == 1) { dc.DrawEllipse(b, null, p[0], thick / 2, thick / 2); return; } if (i.Kind == InkKind.Oval) { dc.DrawEllipse(null, pen, new Rect(p[0], p[2])); return; } if (i.Kind == InkKind.Box) { dc.DrawRectangle(null, pen, new Rect(p[0], p[2])); return; }
            if (i.Kind is InkKind.Pen or InkKind.Marker) { var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(p[0], false); for (int k = 1; k < p.Count - 1; k++) c.QuadraticBezierTo(p[k], new Point((p[k].X + p[k + 1].X) / 2, (p[k].Y + p[k + 1].Y) / 2)); c.LineTo(p[^1]); c.EndFigure(false); } dc.DrawGeometry(null, pen, g); return; }
            dc.DrawLine(pen, p[0], p[1]); if (i.Kind != InkKind.Arrow) return; Vector v = p[1] - p[0]; double l = v.Length; if (l < 1) return; v /= l; double head = Math.Min(l * 0.7, thick * 4.2); var n = p[1] - v * head; var s = new Vector(-v.Y, v.X) * head * 0.5; var t = new StreamGeometry(); using (var c = t.Open()) { c.BeginFigure(p[1], true); c.LineTo(n + s); c.LineTo(n - s); c.EndFigure(true); } dc.DrawGeometry(b, null, t);
        }
    }
}
