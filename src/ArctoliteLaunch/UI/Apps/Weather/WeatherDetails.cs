using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Weather;

/// <summary>Official alert banners and sheets, the hourly strip's wind marks, and a day's detail sheet.</summary>
sealed partial class WeatherWindow
{
    /// <summary>12- or 24-hour times, as Windows is set.</summary>
    static bool Clock24 => !CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('h');

    static string HourLabel(DateTime t) => Clock24 ? t.ToString("HH", CultureInfo.InvariantCulture)
        : t.Hour == 12 ? "Noon" : (t.Hour % 12 == 0 ? 12 : t.Hour % 12) + (t.Hour < 12 ? "am" : "pm");

    /// <summary>A small arrow pointing the way the wind blows, and its speed.</summary>
    static FrameworkElement WindMark(double kmh, double fromDegrees, Units u)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        if (double.IsFinite(fromDegrees))
        {
            var arrow = Ui.Icon("", 10, WeatherCards.Sub); // down arrow: a north wind blows south
            arrow.RenderTransformOrigin = new Point(0.5, 0.5);
            arrow.RenderTransform = new RotateTransform(fromDegrees);
            arrow.VerticalAlignment = VerticalAlignment.Center;
            arrow.Margin = new Thickness(0, 0, 3, 0);
            row.Children.Add(arrow);
        }
        row.Children.Add(WeatherCards.T($"{Math.Round(u.ToWind(kmh)):0}", 12, sub: true, weight: FontWeights.SemiBold));
        return row;
    }

    // ───────── alerts ─────────

    /// <summary>Alerts in force during a local day at the place.</summary>
    static List<WeatherAlert> AlertsOn(WeatherEntry e, Forecast f, DateTime date)
    {
        var from = new DateTimeOffset(DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified), TimeSpan.FromSeconds(f.UtcOffsetSeconds));
        return e.ActiveAlerts.Where(a => a.Overlaps(from, from.AddDays(1))).ToList();
    }

    FrameworkElement AlertBanner(WeatherEntry e, List<WeatherAlert> active, Forecast f)
    {
        var s = new StackPanel { Margin = new Thickness(6, 0, 6, 6) };
        foreach (var a in active.Take(3)) s.Children.Add(AlertRow(a, f, () => _ = ShowAlert(a, f)));
        if (active.Count > 3)
        {
            var more = new GlassButton(null, $"{active.Count - 3} more alert{(active.Count - 3 == 1 ? "" : "s")}") { HorizontalAlignment = HorizontalAlignment.Center };
            more.SetForeground(WeatherCards.Fg);
            more.Click += () => _ = ShowAllAlerts(active, f);
            s.Children.Add(more);
        }
        return s;
    }

    /// <summary>One alert: a strip in its severity colour with the event and when.</summary>
    Border AlertRow(WeatherAlert a, Forecast f, Action open)
    {
        var colour = WeatherAlertService.Colour(a.Severity);
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Ui.Icon("", 20, WeatherCards.Fg);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 12, 0);
        g.Children.Add(icon);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(WeatherCards.T(a.Event, 16, weight: FontWeights.SemiBold, wrap: true));
        var when = AlertFeeds.TimeText(a, f.UtcOffsetSeconds, f.LocalNow, Clock24);
        text.Children.Add(WeatherCards.T(when + (a.Severity >= AlertSeverity.Moderate ? " · " + a.Severity : ""), 13, wrap: true));
        Grid.SetColumn(text, 1);
        g.Children.Add(text);
        var chev = Ui.Icon(Glyph.ChevronRight, 12, WeatherCards.Fg);
        chev.VerticalAlignment = VerticalAlignment.Center;
        chev.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(chev, 2);
        g.Children.Add(chev);
        var b = new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.FromArgb(0xE0, colour.R, colour.G, colour.B)),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 8),
            Cursor = Cursors.Hand,
            Child = g,
            Focusable = true,
        };
        b.MouseLeftButtonUp += (_, ev) => { if (_swiping) return; ev.Handled = true; open(); };
        b.KeyDown += (_, ev) => { if (ev.Key is Key.Enter or Key.Space) { ev.Handled = true; open(); } };
        AutomationProperties.SetName(b, $"{a.Event}, {a.Severity}. {when}. Tap for details.");
        return b;
    }

    async Task ShowAllAlerts(List<WeatherAlert> alerts, Forecast f)
    {
        WeatherAlert? pick = null;
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Weather alerts", Current?.Loc.Name));
            foreach (var a in alerts) s.Children.Add(AlertRow(a, f, () => { pick = a; done(true); }));
            var close = new GlassButton(null, "Close", accent: true);
            close.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(close));
            return new ScrollViewer { Content = s, MaxHeight = 640, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        }, 600);
        if (pick is not null) await ShowAlert(pick, f);
    }

    /// <summary>The whole bulletin: what, where, when, what to do, and who issued it.</summary>
    Task ShowAlert(WeatherAlert a, Forecast f) => Sheets.Show<bool?>(done =>
    {
        var s = new StackPanel();
        s.Children.Add(SheetHost.Header(a.Event, AlertFeeds.TimeText(a, f.UtcOffsetSeconds, f.LocalNow, Clock24)));
        var colour = WeatherAlertService.Colour(a.Severity);
        var sev = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3, 10, 4), HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(colour), Margin = new Thickness(0, 0, 0, 10),
            Child = Ui.Text(a.Severity == AlertSeverity.Unknown ? "Alert" : a.Severity.ToString(), 13, Brushes.White, FontWeights.SemiBold),
        };
        s.Children.Add(sev);
        void Para(string? title, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (title is not null) { var h = Ui.Text(title, 13, Theme.SubText, FontWeights.SemiBold); h.Margin = new Thickness(0, 10, 0, 4); s.Children.Add(h); }
            var t = Ui.Text(text, 15, Theme.Text, wrap: true);
            t.Margin = new Thickness(0, 0, 0, 4);
            s.Children.Add(t);
        }
        if (a.Headline.Length > 0 && !a.Headline.Equals(a.Event, StringComparison.OrdinalIgnoreCase)) Para(null, a.Headline);
        Para("AREA", a.Area);
        Para("DETAILS", a.Description);
        Para("WHAT TO DO", a.Instruction);
        var src = Ui.Text("Issued by " + (a.Sender.Length > 0 ? a.Sender : "the national weather service") + ". Always follow local officials' instructions.", 12, Theme.SubText, wrap: true);
        src.Margin = new Thickness(0, 12, 0, 0);
        s.Children.Add(src);
        var close = new GlassButton(null, "Close", accent: true);
        close.Click += () => done(null);
        var outer = new StackPanel();
        outer.Children.Add(new ScrollViewer { Content = s, MaxHeight = 600, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
        outer.Children.Add(SheetHost.Buttons(close));
        return outer;
    }, 640);

    // ───────── a day's details ─────────

    /// <summary>Tapping a day: the forecaster's paragraph, its alerts, an hour-by-hour chart and the numbers.</summary>
    async Task ShowDay(WeatherEntry e, int index)
    {
        var f = e.Forecast;
        if (f is null || index < 0 || index >= f.Days.Count) return;
        var d = f.Days[index];
        var u = _units;
        bool today = d.Date == f.LocalNow.Date;
        var hours = f.HoursOf(d.Date);
        var story = DayStory.Describe(d, f.AllHours, u, Clock24, today ? f.LocalNow : null);
        var alerts = AlertsOn(e, f, d.Date);
        WeatherAlert? pick = null;
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            string title = today ? "Today" : index == 1 ? "Tomorrow" : d.Date.ToString("dddd", CultureInfo.CurrentCulture);
            s.Children.Add(SheetHost.Header(title, d.Date.ToString("D", CultureInfo.CurrentCulture) + " · " + e.Loc.Name));

            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            var icon = WeatherIcon.Create(WeatherService.Kind(d.Code), true, 44);
            icon.Margin = new Thickness(0, 0, 12, 0);
            top.Children.Add(icon);
            var tt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            tt.Children.Add(Ui.Text(WeatherService.Describe(d.Code, true), 17, Theme.Text, FontWeights.SemiBold));
            tt.Children.Add(Ui.Text($"H:{u.Deg(d.High)}  L:{u.Deg(d.Low)}", 15, Theme.SubText, FontWeights.SemiBold));
            top.Children.Add(tt);
            s.Children.Add(top);

            var para = Ui.Text(story, 16, Theme.Text, wrap: true);
            para.LineHeight = 23;
            para.Margin = new Thickness(0, 0, 0, 12);
            AutomationProperties.SetName(para, story);
            s.Children.Add(para);

            foreach (var a in alerts) s.Children.Add(AlertRow(a, f, () => { pick = a; done(true); }));

            if (hours.Count >= 4)
            {
                var head = Ui.Text("HOUR BY HOUR", 13, Theme.SubText, FontWeights.SemiBold);
                head.Margin = new Thickness(0, 6, 0, 6);
                s.Children.Add(head);
                s.Children.Add(DayChart(hours, u, today ? f.LocalNow : null));
            }

            var stats = new UniformGrid { Columns = 2, Margin = new Thickness(0, 12, 0, 0) };
            void Stat(string label, string value)
            {
                var c = new StackPanel { Margin = new Thickness(0, 0, 12, 10) };
                c.Children.Add(Ui.Text(label, 12, Theme.SubText, FontWeights.SemiBold));
                c.Children.Add(Ui.Text(value, 16, Theme.Text, FontWeights.SemiBold, wrap: true));
                AutomationProperties.SetName(c, label + ": " + value);
                stats.Children.Add(c);
            }
            Stat("Precipitation", u.PrecipText(d.PrecipSum) + (double.IsFinite(d.PrecipChance) ? $" · {d.PrecipChance:0}%" : ""));
            if (double.IsFinite(d.SnowSum) && d.SnowSum > 0)
                Stat("Snowfall", u.Precip == PrecipUnit.Inch ? $"{d.SnowSum / 2.54:0.#} in" : $"{d.SnowSum:0.#} cm");
            Stat("Wind", u.WindText(d.WindMax) + (WeatherText.Compass(d.WindDir) is { Length: > 0 } wd ? " from the " + wd : ""));
            if (double.IsFinite(d.GustMax)) Stat("Gusts", u.WindText(d.GustMax));
            if (double.IsFinite(d.FeelsMin) && double.IsFinite(d.FeelsMax)) Stat("Feels like", $"{u.Deg(d.FeelsMin)} to {u.Deg(d.FeelsMax)}");
            if (double.IsFinite(d.UvMax)) Stat("UV index", $"{Math.Round(d.UvMax):0} · {WeatherText.UvLevel(d.UvMax)}");
            if (d.Sunrise is { } rise) Stat("Sunrise", DayStory.Clock(rise, Clock24));
            if (d.Sunset is { } set) Stat("Sunset", DayStory.Clock(set, Clock24));
            s.Children.Add(stats);

            var close = new GlassButton(null, "Close", accent: true);
            close.Click += () => done(null);
            var outer = new StackPanel();
            var sv = new ScrollViewer { Content = s, MaxHeight = Math.Max(320, ActualHeight - 180), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
            sv.ManipulationBoundaryFeedback += (_, ev) => ev.Handled = true;
            outer.Children.Add(sv);
            outer.Children.Add(SheetHost.Buttons(close));
            return outer;
        }, 680);
        if (pick is not null) await ShowAlert(pick, f);
    }

    /// <summary>The day's temperatures as a line, chance of precipitation as bars, hours along the bottom.</summary>
    static FrameworkElement DayChart(List<HourPoint> hours, Units u, DateTime? now)
    {
        const double H = 150, top = 18, bottom = 22;
        var canvas = new Canvas { Height = H, ClipToBounds = true, Background = Brushes.Transparent };
        var temps = hours.Where(h => double.IsFinite(h.Temp)).Select(h => u.ToTemp(h.Temp)).ToList();
        double lo = temps.Count > 0 ? temps.Min() : 0, hi = temps.Count > 0 ? temps.Max() : 1;
        if (hi - lo < 4) { double mid = (hi + lo) / 2; lo = mid - 2; hi = mid + 2; }
        var rain = new SolidColorBrush(Color.FromArgb(0x70, 0x0A, 0x84, 0xFF));
        var line = new SolidColorBrush(WeatherCards.TempColor(hours.Where(h => double.IsFinite(h.Temp)).Select(h => h.Temp).DefaultIfEmpty(10).Average()));
        var nowBrush = new SolidColorBrush(Color.FromArgb(0x90, 0x8E, 0x8E, 0x93));

        void Draw(double w)
        {
            canvas.Children.Clear();
            if (w < 40) return;
            double step = w / hours.Count;
            double Y(double t) => top + (1 - (t - lo) / (hi - lo)) * (H - top - bottom - 24);
            for (int i = 0; i < hours.Count; i++)
            {
                var h = hours[i];
                if (double.IsFinite(h.PrecipChance) && h.PrecipChance > 0)
                {
                    double bh = (H - bottom - top) * 0.45 * h.PrecipChance / 100;
                    var r = new Rectangle { Width = Math.Max(1, step - 2), Height = bh, Fill = rain, RadiusX = 2, RadiusY = 2 };
                    Canvas.SetLeft(r, i * step + 1);
                    Canvas.SetTop(r, H - bottom - bh);
                    canvas.Children.Add(r);
                }
                if (h.Time.Hour % 3 == 0)
                {
                    var label = Ui.Text(Clock24 ? h.Time.ToString("HH", CultureInfo.InvariantCulture) : HourLabel(h.Time), 11, Theme.SubText);
                    Canvas.SetLeft(label, i * step);
                    Canvas.SetTop(label, H - bottom + 4);
                    canvas.Children.Add(label);
                }
            }
            if (now is { } n && hours.Count > 0 && n >= hours[0].Time && n < hours[^1].Time.AddHours(1))
            {
                double x = (n - hours[0].Time).TotalHours * step;
                var mark = new Rectangle { Width = 1.5, Height = H - bottom - top, Fill = nowBrush };
                Canvas.SetLeft(mark, x);
                Canvas.SetTop(mark, top);
                canvas.Children.Add(mark);
            }
            var pts = new PointCollection();
            for (int i = 0; i < hours.Count; i++)
                if (double.IsFinite(hours[i].Temp)) pts.Add(new Point(i * step + step / 2, Y(u.ToTemp(hours[i].Temp))));
            if (pts.Count > 1) canvas.Children.Add(new Polyline { Points = pts, Stroke = line, StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Round });
            // Warmest and coolest hours labelled.
            var known = hours.Select((h, i) => (h, i)).Where(x => double.IsFinite(x.h.Temp)).ToList();
            if (known.Count > 0)
            {
                foreach (var (h, i) in new[] { known.MaxBy(x => x.h.Temp), known.MinBy(x => x.h.Temp) }.Distinct())
                {
                    var t = Ui.Text(u.Deg(h.Temp), 12, Theme.Text, FontWeights.SemiBold);
                    Canvas.SetLeft(t, Math.Clamp(i * step + step / 2 - 10, 0, Math.Max(0, w - 30)));
                    Canvas.SetTop(t, Y(u.ToTemp(h.Temp)) - 18);
                    canvas.Children.Add(t);
                }
            }
        }
        canvas.SizeChanged += (_, ev) => { if (Math.Abs(ev.NewSize.Width - ev.PreviousSize.Width) > 0.5) Draw(ev.NewSize.Width); };
        var temp = string.Join(", ", hours.Where(h => h.Time.Hour % 3 == 0).Select(h => $"{HourLabel(h.Time)} {u.Deg(h.Temp)}" + (h.PrecipChance >= 10 ? $" ({h.PrecipChance:0}%)" : "")));
        AutomationProperties.SetName(canvas, "Hour by hour: " + temp);
        return canvas;
    }
}
