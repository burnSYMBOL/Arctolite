using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Arctolite.Core.Power;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI;

// ───────────────────────────── Charging ─────────────────────────────

/// <summary>
/// The Charging widget (3.19): the watts the laptop takes while charging and the time until it's full (or, on battery,
/// what it uses and the time left), with an optional 15-minute sparkline. It says what each number measures: with a
/// platform power meter it's an estimate of the charger's output (PC use + battery charge); otherwise it's only the
/// power going into the battery. Reads happen on a worker thread (<see cref="ChargingMonitor"/>), driven by Home's
/// widget tick, so nothing runs while Home or the widget is hidden. Brushes are its own (the shared Theme text brushes
/// are only assigned as plain values).
/// </summary>
public sealed class ChargingWidget : WidgetView
{
    static readonly SolidColorBrush Green = Frozen(0x30, 0xD1, 0x58), Amber = Frozen(0xFF, 0x9F, 0x0A), Red = Frozen(0xFF, 0x45, 0x3A),
        GraphFill = Frozen(0x30, 0xD1, 0x58, 0x30), AmberFill = Frozen(0xFF, 0x9F, 0x0A, 0x30);

    static SolidColorBrush Frozen(byte r, byte g, byte b, byte a = 0xFF)
    {
        var x = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        x.Freeze();
        return x;
    }

    TextBlock? _icon, _pct, _big, _unit, _time, _headline, _note, _contract, _graphCaption;
    Canvas? _graph;
    Polyline? _line;
    Polygon? _area;
    double _gw, _gh;
    int _shown = -1;

    public ChargingWidget(WidgetManager m, WidgetItem item) : base(m, item) { }

    ChargingWidgetOptions O => Item.Charging ?? new ChargingWidgetOptions();

    protected override UIElement Build(WidgetSize size)
    {
        _icon = _pct = _big = _unit = _time = _headline = _note = _contract = _graphCaption = null;
        _graph = null; _line = null; _area = null;
        _shown = -1;
        var o = O;
        FrameworkElement result;

        // Top row: the plug/bolt and the charge level.
        var top = new DockPanel();
        _icon = Ui.Icon(Glyph.Charging, 18, Green);
        _icon.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(_icon, Dock.Left);
        top.Children.Add(_icon);
        if (o.ShowPercent)
        {
            _pct = T("", 14, Theme.Text, FontWeights.SemiBold);
            _pct.HorizontalAlignment = HorizontalAlignment.Right;
            _pct.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(_pct);
        }
        else top.Children.Add(new Border());

        if (size == WidgetSize.Small)
        {
            var sp = new StackPanel();
            sp.Children.Add(top);
            _big = T("…", 30, Theme.Text, FontWeights.SemiBold);
            _big.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(_big);
            _unit = T("", 11.5, Theme.SubText, FontWeights.SemiBold);
            sp.Children.Add(_unit);
            if (o.ShowTime)
            {
                _time = Ui.Text("", 12.5, Theme.Text, wrap: true);
                _time.MaxHeight = 36;
                _time.TextTrimming = TextTrimming.CharacterEllipsis;
                _time.Margin = new Thickness(0, 6, 0, 0);
                sp.Children.Add(_time);
            }
            result = sp;
        }
        else
        {
            var cols = new Grid();
            bool graph = o.ShowGraph;
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = graph ? new GridLength(138) : new GridLength(1, GridUnitType.Star) });
            if (graph) cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var left = new StackPanel();
            left.Children.Add(top);
            _headline = Ui.Text("…", 15.5, Theme.Text, FontWeights.SemiBold, wrap: true);
            _headline.MaxHeight = 42;
            _headline.TextTrimming = TextTrimming.CharacterEllipsis;
            _headline.Margin = new Thickness(0, 6, 0, 0);
            left.Children.Add(_headline);
            if (o.ShowTime)
            {
                _time = T("", 12.5, Theme.Text);
                _time.Margin = new Thickness(0, 3, 0, 0);
                left.Children.Add(_time);
            }
            _contract = T("", 11.5, Theme.SubText);
            _contract.Visibility = Visibility.Collapsed;
            left.Children.Add(_contract);
            _note = Ui.Text("", 11, Theme.SubText, wrap: true);
            _note.MaxHeight = 30;
            _note.TextTrimming = TextTrimming.CharacterEllipsis;
            _note.Margin = new Thickness(0, 3, 0, 0);
            left.Children.Add(_note);
            cols.Children.Add(left);
            if (graph)
            {
                var right = new DockPanel { Margin = new Thickness(10, 0, 0, 0) };
                _graphCaption = T("Last 15 min", 11, Theme.SubText, FontWeights.SemiBold);
                DockPanel.SetDock(_graphCaption, Dock.Bottom);
                _graphCaption.Margin = new Thickness(0, 4, 0, 0);
                right.Children.Add(_graphCaption);
                _gw = 124; _gh = 92;
                _graph = new Canvas { Width = _gw, Height = _gh, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
                _graph.Children.Add(new Line { X1 = 0, X2 = _gw, Y1 = _gh - 0.5, Y2 = _gh - 0.5, Stroke = Theme.Track, StrokeThickness = 1 });
                _area = new Polygon { Fill = GraphFill };
                _line = new Polyline { Stroke = Green, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
                _graph.Children.Add(_area);
                _graph.Children.Add(_line);
                right.Children.Add(_graph);
                Grid.SetColumn(right, 1);
                cols.Children.Add(right);
            }
            result = cols;
        }
        result.Loaded += (_, _) => Tick(DateTime.Now);
        Tick(DateTime.Now);
        return result;
    }

    public override void Tick(DateTime now)
    {
        ChargingMonitor.Touch(); // reads on a worker thread when due; this only draws what's there
        var v = ChargingMonitor.Current;
        if (v is null || v.Version == _shown) return;
        _shown = v.Version;
        Show(v);
    }

    void Show(ChargingMonitor.View v)
    {
        var o = O;
        bool charging = v.State is ChargeState.Charging or ChargeState.Full or ChargeState.PluggedNotCharging;
        var tone = v.State == ChargeState.Discharging ? (v.Percent is <= 20 ? Red : Amber) : Green;
        if (_icon is not null)
        {
            _icon.Text = v.State == ChargeState.NoBattery ? Glyph.Power
                : v.Percent is { } p ? Glyph.BatteryLevel(p, charging) : Glyph.Charging;
            _icon.Foreground = tone;
        }
        if (_pct is not null) _pct.Text = v.Percent is { } pc ? pc + "%" : "";
        bool watts = o.ShowWatts && v.Source != WattSource.None;
        string timeLine = Charging.TimeLine(v.State, v.Estimate) ?? "";

        if (_big is not null)
        {
            if (watts)
            {
                _big.Text = (v.Source == WattSource.ChargeLevelEstimate ? "≈ " : "") + Charging.FormatWatts(v.Watts);
                if (_unit is not null) _unit.Text = v.Source switch
                {
                    WattSource.AdapterEstimate => v.State == ChargeState.Charging ? "Charging (estimated)" : "From the charger (est.)",
                    WattSource.BatteryOnly => "Into the battery",
                    WattSource.BatteryDischarge => "From the battery",
                    WattSource.ChargeLevelEstimate => "Into the battery (est. from charge level)",
                    _ => "PC using",
                };
            }
            else
            {
                _big.Text = v.Percent is { } p ? p + "%" : "—";
                if (_unit is not null) _unit.Text = Charging.Headline(v.State, WattSource.None, 0);
            }
            // The small size has room for one sentence under the number; avoid repeating "Fully charged".
            if (_time is not null) _time.Text = timeLine == _unit?.Text ? "" : timeLine;
        }
        else
        {
            if (_headline is not null) _headline.Text = watts ? Charging.Headline(v.State, v.Source, v.Watts) : Charging.Headline(v.State, WattSource.None, 0);
            if (_time is not null) _time.Text = timeLine == _headline?.Text ? "" : timeLine;
            if (_note is not null) _note.Text = watts ? Charging.SourceNote(v.Source) : o.ShowWatts && v.Source == WattSource.None ? Charging.PendingNote(v.State) : "";
            if (_contract is not null)
            {
                _contract.Visibility = v.Reading.Contract is null ? Visibility.Collapsed : Visibility.Visible;
                if (v.Reading.Contract is { } c) _contract.Text = Charging.ContractLine(c);
            }
        }

        if (_line is not null && _area is not null)
        {
            var pts = ChargingMonitor.Graph(_gw, _gh - 2);
            var line = new PointCollection(pts.Count);
            foreach (var (x, y) in pts) line.Add(new Point(x, y + 1));
            _line.Points = line;
            _line.Stroke = tone;
            var area = new PointCollection(pts.Count + 2);
            if (pts.Count > 1)
            {
                area.Add(new Point(pts[0].X, _gh));
                foreach (var p in line) area.Add(p);
                area.Add(new Point(pts[^1].X, _gh));
            }
            _area.Points = area;
            _area.Fill = tone == Green ? GraphFill : AmberFill;
            if (_graphCaption is not null) _graphCaption.Text = pts.Count > 1 ? "Last 15 min" : "Graph fills in as it runs";
        }

        string name = watts ? Charging.Headline(v.State, v.Source, v.Watts) : Charging.Headline(v.State, WattSource.None, 0);
        AutomationProperties.SetName(this, "Charging: " + name + (v.Percent is { } pp ? $", {pp}%" : "") + (timeLine.Length > 0 ? ", " + timeLine : "")
            + (watts ? ". " + Charging.SourceNote(v.Source) : ""));
    }
}
