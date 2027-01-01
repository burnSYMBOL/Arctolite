using System.Globalization;

namespace Arctolite.UI.Apps.Reader;

/// <summary>How much has been read: today's ring on the shelf, and the sheet with the week, the streak and the goals.</summary>
public sealed partial class ReaderWindow
{
    long _readAt; static ReadingLog Read_ => ReadingLog.Shared;
    /// <summary>A page moved while somebody was looking.</summary>
    void CountReading(bool leaving = false)
    {
        if (_book is not { } b) return; long now = Environment.TickCount64; double s = _readAt == 0 ? 0 : ReadingLog.Counts((now - _readAt) / 1000.0); _readAt = leaving ? 0 : now; if (!_sight.Seen && _aloud is not { On: true }) return; b.Seconds += s;
        if (Read_.Add(s)) Toast($"You've read {Read_.Goal} minutes today. That's your goal."); if (_view is { Progress: >= 0.995 } && b.Finished is null) { b.Finished = DateTime.Now; }
    }

    /// <summary>A small ring that fills up over the day.</summary>
    sealed class Ring(double share, IBrush track, IBrush ink, double size, double thick) : Control
    {
        protected override Size MeasureOverride(Size s) => new(size, size);
        public override void Render(DrawingContext dc)
        {
            double r = (size - thick) / 2; var c = new Point(size / 2, size / 2); dc.DrawEllipse(null, new Pen(track, thick), c, r, r); double a = Math.Clamp(share, 0, 1); if (a <= 0.001) return; if (a >= 0.999) { dc.DrawEllipse(null, new Pen(ink, thick), c, r, r); return; }
            var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(new Point(c.X, c.Y - r), false); x.ArcTo(new Point(c.X + r * Math.Sin(2 * Math.PI * a), c.Y - r * Math.Cos(2 * Math.PI * a)), new Size(r, r), 0, a > 0.5, SweepDirection.Clockwise); x.EndFigure(false); } dc.DrawGeometry(null, new Pen(ink, thick, lineCap: PenLineCap.Round), g);
        }
    }
    Control TodayButton()
    {
        int m = Read_.Minutes(DateTime.Now), goal = Read_.Goal; var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Ring(goal > 0 ? m / (double)goal : 0, new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)), AccentBrush, 18, 3.5) { VerticalAlignment = VerticalAlignment.Center }, Text(goal > 0 ? $"{m} of {goal} min today" : $"{m} min today", 13, weight: FontWeight.SemiBold) } };
        row.Children[1].Margin = new Thickness(8, 0, 0, 0); ((TextBlock)row.Children[1]).VerticalAlignment = VerticalAlignment.Center; var b = new GlassButton(null) { Child = row, Padding = new Thickness(12, 0, 14, 0), CornerRadius = new CornerRadius(18), Height = 36, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(b, "Reading time and goals"); ToolTip.SetTip(b, "Reading time and goals"); b.Click += ShowReading; return b;
    }

    public async void ShowReading()
    {
        if (Sheets.IsOpen) return; await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel { Margin = new Thickness(2, 0, 14, 4) }; void Fill()
            {
                s.Children.Clear(); var log = Read_; var now = DateTime.Now; int m = log.Minutes(now); var big = new Grid { Width = 132, Height = 132, Children = { new Ring(log.Goal > 0 ? m / (double)log.Goal : 0, Skin.Track, AccentBrush, 132, 12) } };
                var mid = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; foreach (var (t, z, w) in new[] { (m.ToString(), 34.0, FontWeight.Bold), (log.Goal > 0 ? $"of {log.Goal} min" : "min today", 13.0, FontWeight.Medium) }) { var x = Ui.Text(t, z, Skin.Text, w); x.HorizontalAlignment = HorizontalAlignment.Center; mid.Children.Add(x); } big.Children.Add(mid);
                // The last seven days as bars.
                var week = new Grid { Margin = new Thickness(28, 0, 0, 0), Height = 132 }; double top = Math.Max(Math.Max(1, log.Goal), Enumerable.Range(0, 7).Max(i => log.Minutes(now.AddDays(-i)))); for (int i = 0; i < 7; i++)
                {
                    week.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star)); var day = now.AddDays(i - 6); int v = log.Minutes(day); var bar = new Border { Width = 18, Height = Math.Max(3, 88 * v / top), CornerRadius = new CornerRadius(5), Background = log.Goal > 0 && v >= log.Goal ? AccentBrush : new SolidColorBrush(Color.FromArgb(0x80, Orange.R, Orange.G, Orange.B)), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center };
                    var name = Ui.Text(day.ToString("ddd", CultureInfo.CurrentCulture), 12, i == 6 ? Skin.Text : Skin.SubText, i == 6 ? FontWeight.Bold : FontWeight.Normal); name.HorizontalAlignment = HorizontalAlignment.Center; var num = Ui.Text(v == 0 ? "" : v.ToString(), 11, Skin.SubText); num.HorizontalAlignment = HorizontalAlignment.Center; var col = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { num, bar, name } }; AutomationProperties.SetName(col, $"{day:dddd}: {v} minutes"); Grid.SetColumn(col, i); week.Children.Add(col);
                }
                var head = new DockPanel(); DockPanel.SetDock(big, Dock.Left); head.Children.Add(big); head.Children.Add(week); s.Children.Add(head);
                int year = _lib.Books.Count(b => b.Finished is { } f && f.Year == now.Year), streak = log.Streak; var facts = new Grid { Margin = new Thickness(0, 20, 0, 0) }; var list = new[] { ($"{streak}", streak == 1 ? "day in a row" : "days in a row"), ($"{log.Best}", "best row of days"), ($"{year}", log.YearGoal > 0 ? $"of {log.YearGoal} books in {now.Year}" : $"book{(year == 1 ? "" : "s")} finished in {now.Year}"), (ReadingLog.Say(log.Days.Values.Sum()), "read in all") };
                for (int i = 0; i < list.Length; i++) { facts.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star)); var c = new Border { Background = Skin.GlassFill, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 9), Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0), Child = new StackPanel { Children = { Ui.Text(list[i].Item1, 19, Skin.Text, FontWeight.Bold), Ui.Text(list[i].Item2, 12, Skin.SubText, wrap: true) } } }; Grid.SetColumn(c, i); facts.Children.Add(c); } s.Children.Add(facts);
                void Goal(string title, string say, int now_, int step, int max, Action<int> set) { var less = new GlassButton(null, "−") { Width = 44 }; var more = new GlassButton(null, "+") { Width = 44, Margin = new Thickness(8, 0, 0, 0) }; AutomationProperties.SetName(less, "Less: " + title); AutomationProperties.SetName(more, "More: " + title); void By(int d) { set(Math.Clamp(now_ + d, 0, max)); Read_.Save(); Fill(); } less.Click += () => By(-step); more.Click += () => By(step); var v = Ui.Text(say, 14, Skin.Text, FontWeight.SemiBold); v.VerticalAlignment = VerticalAlignment.Center; v.Margin = new Thickness(0, 0, 12, 0); s.Children.Add(Row(title, new StackPanel { Orientation = Orientation.Horizontal, Children = { v, less, more } })); }
                Goal("Goal for a day", log.Goal > 0 ? $"{log.Goal} min" : "None", log.Goal, 5, 240, v => log.Goal = v); Goal($"Books in {now.Year}", log.YearGoal > 0 ? $"{log.YearGoal}" : "No goal", log.YearGoal, 1, 365, v => log.YearGoal = v);
                var most = _lib.Books.Where(b => b.Seconds >= 60).OrderByDescending(b => b.Seconds).Take(5).ToList(); if (most.Count > 0) { s.Children.Add(Label("Most time with")); foreach (var b in most) { var t = Ui.Text(ReadingLog.Say(b.Seconds), 13, Skin.SubText); DockPanel.SetDock(t, Dock.Right); var n = Ui.Text(b.Title, 14); n.TextTrimming = TextTrimming.CharacterEllipsis; n.Margin = new Thickness(0, 0, 12, 0); s.Children.Add(new DockPanel { Margin = new Thickness(0, 3), Children = { t, n } }); } } s.Children.Add(Hint("Counted on this Mac only, while a book is open and its pages move. Nothing is sent anywhere."));
            }
            Fill(); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); var root = new DockPanel(); var h = SheetHost.Header("Reading"); DockPanel.SetDock(h, Dock.Top); var end = SheetHost.Buttons(ok); DockPanel.SetDock(end, Dock.Bottom); root.Children.Add(h); root.Children.Add(end); root.Children.Add(Kit.Scroller(s)); return root;
        }, 600); if (!IsReading) BuildShelf();
    }
}
