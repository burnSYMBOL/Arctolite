using System.Globalization;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Weather;

/// <summary>A day hour by hour: a line or bars, a second dashed line if wanted, "now", and what's under the pointer (or the arrow keys) told in words.</summary>
sealed class HourChart : Control
{
    readonly List<(DateTime At, double Value)> _p; readonly List<(DateTime At, double Value)> _second; readonly bool _bars; readonly Color _tint; readonly DateTime? _now; readonly Func<double, string> _say; readonly string? _name2; readonly double _lo, _hi; int _at = -1;
    /// <summary>The hour looked at, in words; null when nothing is.</summary>
    public event Action<string?>? Read;
    const double Top = 12, Bottom = 24, Left = 4, Right = 78;
    public HourChart(IEnumerable<(DateTime, double)> points, Func<double, string> say, Color tint, bool bars = false, DateTime? now = null, IEnumerable<(DateTime, double)>? second = null, string? secondName = null, double? floor = null, double least = 1)
    {
        _p = [.. points]; _second = [.. second ?? []]; _bars = bars; _tint = tint; _now = now; _say = say; _name2 = secondName; Height = 190; Focusable = true; Cursor = new Cursor(StandardCursorType.Cross);
        var all = _p.Concat(_second).Select(x => x.Value).Where(double.IsFinite).DefaultIfEmpty(0).ToList(); double lo = floor ?? all.Min(), hi = all.Max(); if (hi - lo < least) { if (floor is null) { double mid = (hi + lo) / 2; lo = mid - least / 2; hi = mid + least / 2; } else hi = lo + least; } else if (floor is null) { double m = (hi - lo) * 0.08; lo -= m; hi += m; } (_lo, _hi) = (lo, hi);
        AutomationProperties.SetName(this, "Hour by hour: " + string.Join(", ", _p.Where((x, i) => i % 3 == 0 && double.IsFinite(x.Value)).Select(x => $"{DayStory(x.At)} {_say(x.Value)}")));
        PointerMoved += (_, e) => At(Index(e.GetPosition(this).X)); PointerPressed += (_, e) => { Focus(); At(Index(e.GetPosition(this).X)); }; PointerExited += (_, _) => { if (!IsFocused) At(-1); }; LostFocus += (_, _) => At(-1);
        KeyDown += (_, e) => { if (e.Key is not (Key.Left or Key.Right) || _p.Count == 0) return; e.Handled = true; At(Math.Clamp((_at < 0 ? 0 : _at) + (e.Key == Key.Left ? -1 : 1), 0, _p.Count - 1)); };
    }
    static string DayStory(DateTime t) => Core.Apps.Weather.DayStory.Clock(t, TimeKit.Use24h);
    double Step => (Bounds.Width - Left - Right) / Math.Max(1, _p.Count); int Index(double x) => _p.Count == 0 ? -1 : Math.Clamp((int)((x - Left) / Step), 0, _p.Count - 1);
    void At(int i)
    {
        if (i == _at) return; _at = i; InvalidateVisual(); if (i < 0) { Read?.Invoke(null); return; }
        var (t, v) = _p[i]; var other = _second.FirstOrDefault(x => x.At == t); Read?.Invoke($"{DayStory(t)}: {(double.IsFinite(v) ? _say(v) : "not known")}" + (_name2 is not null && other.At == t && double.IsFinite(other.Value) ? $", {_name2} {_say(other.Value)}" : ""));
    }
    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height; if (w < 120 || _p.Count == 0) return; dc.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); double bottom = h - Bottom, range = _hi - _lo;
        double X(int i) => Left + (i + 0.5) * Step; double Y(double v) => bottom - (v - _lo) / range * (bottom - Top); var line = new Pen(Skin.GlassStroke, 1);
        FormattedText T(string s, IBrush b, double size = 11, FontWeight weight = FontWeight.Normal) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, b);
        for (int k = 0; k <= 3; k++) { double v = _lo + range * k / 3, y = Math.Round(Y(v)) + 0.5; dc.DrawLine(line, new Point(Left, y), new Point(w - Right + 4, y)); var t = T(_say(v), Skin.SubText); t.MaxTextWidth = Right - 8; t.MaxLineCount = 1; dc.DrawText(t, new Point(w - Right + 8, y - t.Height / 2)); }
        for (int i = 0; i < _p.Count; i++) if (_p[i].At.Hour % 6 == 0) dc.DrawText(T(TimeKit.Use24h ? _p[i].At.ToString("HH", CultureInfo.InvariantCulture) : _p[i].At.ToString("h tt", CultureInfo.InvariantCulture).ToLowerInvariant(), Skin.SubText), new Point(Left + i * Step, bottom + 6));
        var tint = new SolidColorBrush(_tint);
        if (_bars) { for (int i = 0; i < _p.Count; i++) if (_p[i].Value > _lo) { double y = Math.Min(Y(_p[i].Value), bottom - 2); dc.DrawRectangle(tint, null, new RoundedRect(new Rect(Left + i * Step + 1.5, y, Math.Max(1, Step - 3), bottom - y), 3)); } }
        else
        {
            void Line(List<(DateTime At, double Value)> l, Pen pen, bool fill)
            {
                StreamGeometry g = new(), under = new(); using (var c = g.Open()) using (var u = under.Open())
                {
                    bool open = false; double last = 0; for (int i = 0; i < l.Count; i++) { int at = _p.FindIndex(x => x.At == l[i].At); if (at < 0 || !double.IsFinite(l[i].Value)) { if (open) { c.EndFigure(false); u.LineTo(new Point(last, bottom)); u.EndFigure(true); } open = false; continue; } var q = new Point(X(at), Y(l[i].Value)); last = q.X; if (!open) { c.BeginFigure(q, false); u.BeginFigure(new Point(q.X, bottom), true); u.LineTo(q); open = true; } else { c.LineTo(q); u.LineTo(q); } }
                    if (open) { c.EndFigure(false); u.LineTo(new Point(last, bottom)); u.EndFigure(true); }
                }
                if (fill) dc.DrawGeometry(new SolidColorBrush(_tint, 0.16), null, under); dc.DrawGeometry(null, pen, g);
            }
            if (_second.Count > 0) Line(_second, new Pen(Skin.SubText, 2, new DashStyle([3, 2], 0)), false); Line(_p, new Pen(tint, 3, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), true);
        }
        if (_now is { } n && n >= _p[0].At && n < _p[^1].At.AddHours(1)) { double x = Left + (n - _p[0].At).TotalHours * Step; dc.DrawLine(new Pen(Skin.SubText, 1.5), new Point(x, Top - 6), new Point(x, bottom)); }
        if (_at >= 0) { double x = X(_at); dc.DrawLine(new Pen(Skin.Text, 1), new Point(x, Top - 6), new Point(x, bottom)); if (double.IsFinite(_p[_at].Value) && !_bars) dc.DrawEllipse(tint, new Pen(Skin.Text, 2), new Point(x, Y(_p[_at].Value)), 5, 5); }
    }
}
