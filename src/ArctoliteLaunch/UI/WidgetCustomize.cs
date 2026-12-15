using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>A widget's card look (<see cref="WidgetLook"/>): the usual glass, more solid, or more see-through.</summary>
static class WidgetLooks
{
    public static readonly (WidgetLook look, string name, string hint)[] All =
    {
        (WidgetLook.Standard, "Glass", "The usual frosted glass"),
        (WidgetLook.Solid, "Solid", "Easier to read on busy wallpapers"),
        (WidgetLook.Clear, "See-through", "More of the wallpaper shows"),
    };

    /// <summary>The card's fill for <paramref name="look"/>, made from the fill the widget would have had.</summary>
    public static Brush Apply(Brush fill, WidgetLook look)
    {
        if (look == WidgetLook.Standard) return fill;
        // The theme's own widget fill changes with the theme: follow it live instead of copying today's colour.
        if (ReferenceEquals(fill, Theme.HomeSurfaceStrong))
        {
            var live = new SolidColorBrush();
            BindingOperations.SetBinding(live, SolidColorBrush.ColorProperty, new Binding(nameof(SolidColorBrush.Color))
            {
                Source = Theme.HomeSurfaceStrong, Converter = new AlphaConverter(look),
            });
            return live;
        }
        var b = fill.CloneCurrentValue();
        switch (b)
        {
            case SolidColorBrush sc: sc.Color = Adjust(sc.Color, look); break;
            case GradientBrush gb: foreach (var st in gb.GradientStops) st.Color = Adjust(st.Color, look); break;
            default: if (look == WidgetLook.Clear) b.Opacity *= 0.45; break;
        }
        return b;
    }

    /// <summary>Solid: nearly opaque; see-through: under half as strong as usual.</summary>
    public static Color Adjust(Color c, WidgetLook look) => look switch
    {
        WidgetLook.Solid => Color.FromArgb(Math.Max(c.A, (byte)0xF2), c.R, c.G, c.B),
        WidgetLook.Clear => Color.FromArgb((byte)Math.Round(c.A * 0.42), c.R, c.G, c.B),
        _ => c,
    };

    sealed class AlphaConverter(WidgetLook look) : IValueConverter
    {
        public object Convert(object value, Type t, object p, CultureInfo c) => value is Color col ? Adjust(col, look) : value;
        public object ConvertBack(object value, Type t, object p, CultureInfo c) => value;
    }
}

/// <summary>
/// The sheet that opens when you touch and hold (or right-click) a widget: big, finger-sized choices for its size, its
/// look, its own settings (note colour, clock format, weather place and units, calendar colour…), where it sits, and
/// "Edit Home Screen" / "Remove widget" (what the long press used to lead to).
/// </summary>
static class WidgetCustomize
{
    public static Task Show(WidgetManager m, WidgetView v)
    {
        var env = m.Env;
        var item = v.Item;
        var info = WidgetManager.Info(item.Kind);
        return env.Sheets.Show<bool?>(done =>
        {
            // Every change saves straight away (the widget changes behind the sheet); "Done" just closes it.
            var root = new DockPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var badge = new Border
            {
                Width = 52, Height = 52, CornerRadius = new CornerRadius(16), Background = Theme.AccentBrush, Margin = new Thickness(0, 0, 14, 0),
                Child = Ui.Icon(info.Glyph.Length > 0 ? info.Glyph : Glyph.Apps, 24, Theme.OnAccent),
            };
            DockPanel.SetDock(badge, Dock.Left);
            head.Children.Add(badge);
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titles.Children.Add(Ui.Text(info.Name, 22, Theme.Text, FontWeights.SemiBold));
            titles.Children.Add(Ui.Text("Customize this widget. Changes show right away.", 13.5, Theme.SubText, wrap: true));
            head.Children.Add(titles);
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var close = new GlassButton(null, "Done", accent: true) { MinWidth = 140, MinHeight = 56 };
            close.Click += () => done(true);
            var bottom = SheetHost.Buttons(close);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);

            var body = new StackPanel();
            root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });

            void Section(string title)
            {
                var t = Ui.Text(title, 15, Theme.SubText, FontWeights.SemiBold);
                t.Margin = new Thickness(2, body.Children.Count == 0 ? 0 : 18, 0, 8);
                body.Children.Add(t);
            }

            // ── Size ──
            if (info.Sizes.Length > 1)
            {
                Section("Size");
                var sizeTiles = new List<(WidgetSize size, GlassButton b, TextBlock label)>();
                var row = new CellGrid(info.Sizes.Length);
                foreach (var size in info.Sizes)
                {
                    var sz = size;
                    var (w, h) = sz switch { WidgetSize.Small => (26.0, 26.0), WidgetSize.Medium => (56.0, 26.0), _ => (56.0, 56.0) };
                    var art = new Grid { Height = 60 };
                    art.Children.Add(new Rectangle { Width = w, Height = h, RadiusX = 8, RadiusY = 8, Fill = Theme.Track, Stroke = Theme.GlassStroke, StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center });
                    var label = Ui.Text(sz switch { WidgetSize.Small => "Small", WidgetSize.Medium => "Wide", _ => "Large" }, 15, Theme.Text, FontWeights.SemiBold);
                    var b = Tile(art, label, () =>
                    {
                        item.Size = sz;
                        env.Save();
                        foreach (var t in sizeTiles) Mark(t.b, t.label, t.size == item.Size);
                    });
                    AutomationProperties.SetName(b, "Size: " + label.Text);
                    sizeTiles.Add((sz, b, label));
                    row.Children.Add(b);
                }
                foreach (var t in sizeTiles) Mark(t.b, t.label, t.size == item.Size);
                body.Children.Add(row);
            }

            Options(m, v, item, body, Section, draft: false, runExtra: act => { done(true); act(); });

            // ── Where it sits ──
            Section("Place");
            var place = new CellGrid(2);
            if (m.TwoColumns || item.Side == WidgetSide.Right)
                place.Children.Add(Big(item.Side == WidgetSide.Left ? "" : "", item.Side == WidgetSide.Left ? "Move to the right" : "Move to the left", () =>
                {
                    item.Side = item.Side == WidgetSide.Left ? WidgetSide.Right : WidgetSide.Left;
                    env.Save();
                    done(true);
                }));
            int page = m.CurrentPage;
            place.Children.Add(Big(Glyph.Page, item.Page is null ? $"Only on page {page + 1}" : "On every page", () =>
            {
                item.Page = item.Page is null ? page : null;
                env.Save();
                done(true);
            }));
            if (m.PageCount > 1)
                place.Children.Add(Big(Glyph.Page, "Another page…", async () =>
                {
                    done(true);
                    int n = m.PageCount;
                    var opts = Enumerable.Range(0, n).Select(p => (Glyph.Page, $"Page {p + 1}")).Prepend((Glyph.Apps, "Every page")).ToList();
                    int pick = await env.Sheets.Pick("Show this widget on", opts);
                    if (pick < 0) return;
                    item.Page = pick == 0 ? null : pick - 1;
                    env.Save();
                }));
            int idx = m.W.Items.FindIndex(x => x.Id == item.Id);
            if (idx > 0) place.Children.Add(Big("", "Move up", () => { m.MoveBy(item, -1); done(true); }));
            if (idx >= 0 && idx < m.W.Items.Count - 1) place.Children.Add(Big("", "Move down", () => { m.MoveBy(item, 1); done(true); }));
            body.Children.Add(place);

            // ── More ──
            Section("More");
            var more = new CellGrid(2);
            if (env.StartEditing is { } edit) more.Children.Add(Big(Glyph.Edit, "Edit Home Screen", () => { done(true); edit(); }));
            more.Children.Add(Big(Glyph.Add, "Add a widget…", () => { done(true); _ = m.AddWidget(); }));
            more.Children.Add(Big(Glyph.Delete, "Remove widget", () => { done(true); m.Remove(item); }, danger: true));
            body.Children.Add(more);
            return root;
        }, 640);
    }

    /// <summary>
    /// A widget's own choices — note colour, style, clock face, Bluetooth devices, its settings and extra actions — for
    /// the customize sheet and (3.10) the widget gallery, where they shape a draft <paramref name="item"/> before it's
    /// added. <paramref name="v"/> is the widget showing the item (the live preview for a draft). A draft isn't saved
    /// (it isn't on Home yet); <paramref name="runExtra"/> runs a widget's extra action (the sheet closes first, or the
    /// gallery stays open under it).
    /// </summary>
    internal static void Options(WidgetManager m, WidgetView v, WidgetItem item, StackPanel body, Action<string> section, bool draft, Action<Action> runExtra)
    {
        var env = m.Env;
        void Save() { if (!draft) env.Save(); }

        // ── Look ──
        if (v is NotesWidget note)
        {
            section("Note colour");
            var swatches = new WrapPanel();
            var picks = new List<(string color, Border ring)>();
            foreach (var (name, color) in NotesWidget.Colors_)
            {
                var c = color;
                var fill = c switch
                {
                    WidgetItem.DarkNote => NotesWidget.DarkFill,
                    WidgetItem.FrostNote => new LinearGradientBrush(Color.FromRgb(0xDC, 0xEE, 0xFF), Color.FromRgb(0xB4, 0xE8, 0xE4), 45),
                    "none" => Theme.GlassFill,
                    _ => new SolidColorBrush(Theme.Parse(c, Colors.Gold)),
                };
                var dot = new Ellipse { Width = 46, Height = 46, Fill = fill, Stroke = Theme.GlassStroke, StrokeThickness = 1 };
                var ring = new Border { Width = 58, Height = 58, CornerRadius = new CornerRadius(29), BorderThickness = new Thickness(3), Child = dot };
                var cell = new StackPanel { Width = 78 };
                cell.Children.Add(ring);
                var lbl = Ui.Text(name, 12.5, Theme.SubText);
                lbl.HorizontalAlignment = HorizontalAlignment.Center;
                lbl.Margin = new Thickness(0, 4, 0, 0);
                cell.Children.Add(lbl);
                var b = new GlassButton(null) { Margin = new Thickness(0, 0, 6, 8), Padding = new Thickness(4, 8, 4, 6), Child = cell };
                b.SetRest(Brushes.Transparent);
                b.BorderThickness = new Thickness(0);
                AutomationProperties.SetName(b, "Note colour: " + name);
                b.Click += () =>
                {
                    item.Color = c; // "dark" picked by hand is kept as such (null stays "the default")
                    Save();
                    v.Refresh();
                    foreach (var p in picks) p.ring.BorderBrush = p.color == note.PickedColor ? Theme.AccentBrush : Brushes.Transparent;
                };
                picks.Add((c, ring));
                swatches.Children.Add(b);
            }
            foreach (var p in picks) p.ring.BorderBrush = p.color == note.PickedColor ? Theme.AccentBrush : Brushes.Transparent;
            body.Children.Add(swatches);
        }
        section(v is NotesWidget ? "Transparency" : "Style");
        {
            var tiles = new List<(WidgetLook look, GlassButton b, TextBlock label)>();
            var row = new CellGrid(WidgetLooks.All.Length);
            foreach (var (look, name, hint) in WidgetLooks.All)
            {
                var lk = look;
                var art = new Grid { Height = 60 };
                // A little card over a striped "wallpaper", as solid or see-through as the choice.
                var paper = new Grid { Width = 64, Height = 44, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
                paper.Children.Add(new Rectangle { RadiusX = 10, RadiusY = 10, Fill = new LinearGradientBrush(Color.FromRgb(0xFF, 0x9F, 0x43), Color.FromRgb(0x4F, 0x8D, 0xFF), 0) });
                paper.Children.Add(new Rectangle { Margin = new Thickness(8, 7, 8, 7), RadiusX = 7, RadiusY = 7, Fill = new SolidColorBrush(WidgetLooks.Adjust(Color.FromArgb(0xC8, 0x1C, 0x20, 0x2A), lk)) });
                art.Children.Add(paper);
                var label = Ui.Text(name, 15, Theme.Text, FontWeights.SemiBold);
                var b = Tile(art, label, () =>
                {
                    item.Look = lk;
                    Save();
                    v.Refresh();
                    foreach (var t in tiles) Mark(t.b, t.label, t.look == item.Look);
                });
                b.ToolTip = hint;
                AutomationProperties.SetName(b, "Style: " + name + ". " + hint);
                tiles.Add((lk, b, label));
                row.Children.Add(b);
            }
            foreach (var t in tiles) Mark(t.b, t.label, t.look == item.Look);
            body.Children.Add(row);
        }
        // ── Accent glow (3.13): like all widgets (Settings › Appearance), or on/off for this one ──
        body.Children.Add(Chips("Accent glow", new[] { "Like all widgets", "On", "Off" }, item.AccentGlow switch { null => 0, true => 1, false => 2 }, i =>
        {
            item.AccentGlow = i switch { 1 => true, 2 => false, _ => null };
            Save();
            v.GlowChanged();
        }));

        // ── Clock face ──
        if (v is ClockWidget)
        {
            section("Clock face");
            body.Children.Add(ClockFacePicker(item, () => { Save(); v.Refresh(); }));
        }

        // ── Bluetooth batteries ──
        if (v is BluetoothBatteryWidget)
            BluetoothSettings(m, v, item, section, body, draft);

        // ── Charging (3.19): which lines it shows ──
        if (v is ChargingWidget)
        {
            section("Show");
            var o = item.Charging ??= new ChargingWidgetOptions();
            void Changed() { Save(); v.Refresh(); }
            body.Children.Add(Switch("Watts", "Charger estimate, battery charge rate or use on battery (labelled)", o.ShowWatts, on => { o.ShowWatts = on; Changed(); }));
            body.Children.Add(Switch("Time", "Time until full, or time left on battery", o.ShowTime, on => { o.ShowTime = on; Changed(); }));
            body.Children.Add(Switch("Charge level", "The battery percentage", o.ShowPercent, on => { o.ShowPercent = on; Changed(); }));
            body.Children.Add(Switch("Graph", "The last 15 minutes of watts (wide size)", o.ShowGraph, on => { o.ShowGraph = on; Changed(); }));
        }

        // ── This widget's own settings ──
        var own = new List<FrameworkElement>();
        if (v is ClockWidget)
            own.Add(Chips("Second hand", new[] { "Automatic", "Off", "Face colour", "Accent colour" }, (int)item.SecondHand, i =>
            {
                item.SecondHand = (SecondHand)i;
                Save();
                v.Refresh();
            }));
        if (v is ClockWidget)
            own.Add(Chips("Time format", new[] { "Like Windows", "12-hour", "24-hour" }, item.Hour24 switch { null => 0, false => 1, true => 2 }, i =>
            {
                item.Hour24 = i switch { 1 => false, 2 => true, _ => null };
                Save();
                v.Refresh();
            }));
        if (v is WeatherWidget)
            own.Add(Chips("Temperature", new[] { "Automatic", "°C", "°F" }, (int)m.W.Unit, i =>
            {
                m.W.Unit = (TemperatureUnit)i; // shared by every weather widget: saved even before this one is added
                env.Save();
                v.Refresh();
            }));
        foreach (var (glyph, text, act) in v.Extras())
            own.Add(Row(glyph, text, () => runExtra(act)));
        if (own.Count > 0)
        {
            section("Settings");
            foreach (var e in own) body.Children.Add(e);
        }
    }

    /// <summary>Every clock face as a little live-looking preview (10:09:30, the watchmaker's time); tap to use it.</summary>
    static FrameworkElement ClockFacePicker(WidgetItem item, Action changed)
    {
        var wrap = new WrapPanel();
        var tiles = new List<(ClockFace face, GlassButton b, TextBlock label)>();
        var at = new DateTime(2000, 1, 1, 10, 9, 30);
        foreach (var spec in ClockFaces.All)
        {
            var f = spec.Id;
            var h = new RotateTransform(); var mi = new RotateTransform(); var se = new RotateTransform();
            var (show, accent) = ClockFaces.Seconds(spec, item.SecondHand);
            var face = ClockWidget.Face(66, spec, h, mi, show ? se : null, accent);
            ClockWidget.Set(at, h, mi, se);
            // A dark tile behind the glass face so it reads like it will on Home.
            var art = new Grid { Width = 82, Height = 76 };
            if (spec.Translucent) art.Children.Add(new Border { Width = 74, Height = 74, CornerRadius = new CornerRadius(37), Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2F, 0x3A)) });
            face.HorizontalAlignment = HorizontalAlignment.Center;
            face.VerticalAlignment = VerticalAlignment.Center;
            art.Children.Add(face);
            var label = Ui.Text(spec.Name, 13, Theme.Text, FontWeights.SemiBold);
            var b = Tile(art, label, () => { });
            b.Width = 112;
            b.MinHeight = 120;
            b.Padding = new Thickness(6, 10, 6, 10);
            b.Click += () =>
            {
                item.ClockFace = f;
                changed();
                foreach (var t in tiles) Mark(t.b, t.label, t.face == item.ClockFace);
            };
            AutomationProperties.SetName(b, "Clock face: " + spec.Name + (spec.Dark ? " (dark)" : ""));
            tiles.Add((f, b, label));
            wrap.Children.Add(b);
        }
        foreach (var t in tiles) Mark(t.b, t.label, t.face == item.ClockFace);
        return wrap;
    }

    /// <summary>
    /// The Bluetooth batteries widget's own choices: level style, colour, layout, and every device it has seen (rename,
    /// icon, show or hide, order). Devices seen now are remembered, so a device that's off keeps its name and icon.
    /// </summary>
    static void BluetoothSettings(WidgetManager m, WidgetView v, WidgetItem item, Action<string> section, StackPanel body, bool draft)
    {
        var env = m.Env;
        var o = item.Bluetooth ??= new BluetoothWidgetOptions();
        var scan = BluetoothBatteryWidget.LastScan ?? Array.Empty<BluetoothBattery>();
        if (BluetoothWidget.Remember(o, scan.Select(b => b.Name)) && !draft) env.SaveQuietly();
        void Changed() { if (!draft) env.SaveQuietly(); v.Refresh(); }

        // Style.
        section("Level style");
        {
            var tiles = new List<(BtStyle style, GlassButton b, TextBlock label)>();
            var row = new CellGrid(4);
            foreach (var (style, name) in new[] { (BtStyle.Ring, "Ring"), (BtStyle.HorizontalBar, "Bar"), (BtStyle.VerticalBar, "Column"), (BtStyle.Percentage, "Percentage") })
            {
                var st = style;
                var green = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58));
                FrameworkElement art = st switch
                {
                    BtStyle.Ring => WidgetArt.Ring(44, 0.7, green, null, 5),
                    BtStyle.HorizontalBar => Sized(BtArt.Bar(0.7, green, false), 56, 9),
                    BtStyle.VerticalBar => Sized(BtArt.Bar(0.7, green, true), 14, 44),
                    _ => Ui.Text("70%", 22, green, FontWeights.SemiBold),
                };
                art.HorizontalAlignment = HorizontalAlignment.Center;
                art.VerticalAlignment = VerticalAlignment.Center;
                var holder = new Grid { Height = 52 };
                holder.Children.Add(art);
                var label = Ui.Text(name, 14, Theme.Text, FontWeights.SemiBold);
                var b = Tile(holder, label, () => { });
                b.Click += () => { o.Style = st; Changed(); foreach (var t in tiles) Mark(t.b, t.label, t.style == o.Style); };
                AutomationProperties.SetName(b, "Level style: " + name);
                tiles.Add((st, b, label));
                row.Children.Add(b);
            }
            foreach (var t in tiles) Mark(t.b, t.label, t.style == o.Style);
            body.Children.Add(row);
        }

        // Colour: automatic by level, accent, green, or any colour (the shared colour picker).
        var custom = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
        void ShowSwatch()
        {
            custom.Visibility = o.Color == BtLevelColor.Custom ? Visibility.Visible : Visibility.Collapsed;
            custom.Background = new SolidColorBrush(Theme.Parse(o.CustomColor, Colors.Gray));
        }
        ShowSwatch();
        ChoiceChips? colorChips = null;
        var colorBlock = Chips("Level colour", new[] { "Automatic (green, amber, red)", "Accent", "Green", "Custom…" }, (int)o.Color, async i =>
        {
            if (i != (int)BtLevelColor.Custom) { o.Color = (BtLevelColor)i; ShowSwatch(); Changed(); return; }
            var host = env.Owner() as ILauncherHost;
            string? picked = null;
            try { if (host is not null) picked = await ColorPickerSheet.Show(host, o.CustomColor ?? "#FF30D158", "Battery level colour"); }
            catch (Exception ex) { Log.Warn("Bluetooth widget colour: " + ex.Message); }
            if (picked is not null) { o.CustomColor = picked; o.Color = BtLevelColor.Custom; Changed(); }
            colorChips?.Select((int)o.Color, false); // cancelled: back to what it was
            ShowSwatch();
        });
        colorChips = colorBlock is Panel pnl ? pnl.Children.OfType<ChoiceChips>().FirstOrDefault() : null;
        if (colorBlock is Panel cp) cp.Children.Add(custom);
        body.Children.Add(colorBlock);

        body.Children.Add(Chips("Layout", new[] { "Large", "Compact (more devices)" }, (int)o.Layout, i => { o.Layout = (BtLayout)i; Changed(); }));
        // Names (3.10): off for a minimalist look, just each device's icon and level.
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 8), MinHeight = Theme.MinTarget };
            var toggle = new ToggleSwitch(o.ShowNames) { VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(toggle, "Show device names");
            toggle.Toggled += on => { o.ShowNames = on; Changed(); };
            DockPanel.SetDock(toggle, Dock.Right);
            row.Children.Add(toggle);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(Ui.Text("Show device names", 15, Theme.Text));
            texts.Children.Add(Ui.Text("Off: just each device's icon and level", 12.5, Theme.SubText, wrap: true));
            row.Children.Add(texts);
            body.Children.Add(row);
        }

        // Devices.
        section("Devices");
        var list = new StackPanel();
        body.Children.Add(list);
        if (o.Devices.Count == 0)
        {
            list.Children.Add(Ui.Text(BluetoothBatteryWidget.LastScan is null ? "Looking for devices… Connected devices with a battery show up here." : "No Bluetooth devices with a battery yet. Connect one and they show up here.", 13.5, Theme.SubText, wrap: true));
            return;
        }
        var kinds = new Dictionary<string, BluetoothBattery>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in scan) kinds.TryAdd(b.Name, b); // two devices can share a name
        void Fill()
        {
            list.Children.Clear();
            for (int i = 0; i < o.Devices.Count; i++)
            {
                var d = o.Devices[i];
                kinds.TryGetValue(d.Key, out var live);
                var autoKind = live?.Kind ?? BluetoothBatteries.KindOf(d.Key);
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Opacity = d.Hidden ? 0.6 : 1 };

                var iconBtn = new GlassButton(null) { Width = 56, Height = 56, MinWidth = 56, Padding = new Thickness(0), Margin = new Thickness(0, 0, 10, 0) };
                iconBtn.Child = BtArt.Icon(d.Icon, autoKind, 24, Theme.Text);
                iconBtn.ToolTip = "Choose an icon";
                AutomationProperties.SetName(iconBtn, "Icon for " + BluetoothWidget.DisplayName(d, d.Key));
                iconBtn.Click += async () =>
                {
                    var pick = await PickIcon(env, d.Icon, autoKind);
                    if (pick is null) return;
                    d.Icon = pick.Value; Changed(); Fill();
                };
                DockPanel.SetDock(iconBtn, Dock.Left);
                row.Children.Add(iconBtn);

                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                GlassButton Small(string glyph, string name, Action act, bool enabled = true)
                {
                    var b = new GlassButton(glyph, null, circle: true, glyphSize: 17) { Width = 48, Height = 48, MinWidth = 48, MinHeight = 48, Margin = new Thickness(4, 0, 0, 0), IsEnabled = enabled };
                    b.ToolTip = name;
                    AutomationProperties.SetName(b, name + ": " + BluetoothWidget.DisplayName(d, d.Key));
                    b.Click += act;
                    return b;
                }
                buttons.Children.Add(Small(Glyph.Rename, "Rename", async () =>
                {
                    var name = await env.Sheets.Prompt("Rename device", "Name (empty = " + d.Key + ")", BluetoothWidget.DisplayName(d, d.Key));
                    if (name is null) return;
                    d.Label = BluetoothWidget.CleanLabel(name, d.Key); Changed(); Fill();
                }));
                buttons.Children.Add(Small(d.Hidden ? Glyph.Hide : Glyph.View, d.Hidden ? "Show" : "Hide", () => { d.Hidden = !d.Hidden; Changed(); Fill(); }));
                int at = i;
                buttons.Children.Add(Small("", "Move up", () => { if (BluetoothWidget.Move(o, d.Key, -1)) { Changed(); Fill(); } }, at > 0));
                buttons.Children.Add(Small("", "Move down", () => { if (BluetoothWidget.Move(o, d.Key, 1)) { Changed(); Fill(); } }, at < o.Devices.Count - 1));
                buttons.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(buttons, Dock.Right);
                row.Children.Add(buttons);

                var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var title = Ui.Text(BluetoothWidget.DisplayName(d, d.Key), 15.5, Theme.Text, FontWeights.SemiBold);
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                names.Children.Add(title);
                var sub = (d.Label is null ? "" : d.Key + " · ") + (live is null ? "Not connected" : live.Percent + "%") + (d.Hidden ? " · Hidden" : "");
                var subText = Ui.Text(sub, 12.5, Theme.SubText);
                subText.TextTrimming = TextTrimming.CharacterEllipsis;
                names.Children.Add(subText);
                row.Children.Add(names);
                list.Children.Add(row);
            }
        }
        Fill();
    }

    static FrameworkElement Sized(FrameworkElement e, double w, double h) { e.Width = w; e.Height = h; return e; }

    /// <summary>A grid of every device icon (the device's own first); null = cancelled.</summary>
    static Task<BtIcon?> PickIcon(WidgetEnv env, BtIcon current, BluetoothBatteries.DeviceKind auto) =>
        env.Sheets.Show<BtIcon?>(done =>
        {
            var root = new DockPanel();
            var head = SheetHost.Header("Choose an icon");
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);
            var cancel = new GlassButton(null, "Cancel") { MinHeight = 52, MinWidth = 120 };
            cancel.Click += () => done(null);
            var bottom = SheetHost.Buttons(cancel);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);
            var grid = new CellGrid(4) { Margin = new Thickness(0, 12, 0, 0) };
            foreach (var (icon, name) in BtArt.Icons)
            {
                var ic = icon;
                var holder = new Grid { Height = 40 };
                var art = BtArt.Icon(ic, auto, 30, Theme.Text);
                if (art is FrameworkElement fe) { fe.HorizontalAlignment = HorizontalAlignment.Center; fe.VerticalAlignment = VerticalAlignment.Center; }
                holder.Children.Add(art);
                var label = Ui.Text(name, 13, Theme.Text, FontWeights.SemiBold);
                var b = Tile(holder, label, () => done(ic));
                b.MinHeight = 96;
                AutomationProperties.SetName(b, "Icon: " + name);
                if (ic == current) Mark(b, label, true);
                grid.Children.Add(b);
            }
            root.Children.Add(new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            return root;
        }, 560);

    /// <summary>A big square-ish choice: a picture over a label.</summary>
    static GlassButton Tile(UIElement art, TextBlock label, Action click)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(art);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.Margin = new Thickness(0, 6, 0, 0);
        sp.Children.Add(label);
        var b = new GlassButton(null) { Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10, 10, 10, 12), MinHeight = 110, Child = sp };
        b.Click += click;
        return b;
    }

    static void Mark(GlassButton b, TextBlock label, bool on)
    {
        b.SetAccent(on);
        label.Foreground = on ? Theme.OnAccent : Theme.Text;
        AutomationProperties.SetItemStatus(b, on ? "Selected" : "");
    }

    /// <summary>A big button with an icon and a label (two to a row).</summary>
    static GlassButton Big(string glyph, string text, Action click, bool danger = false)
    {
        var b = new GlassButton(glyph, text, danger: danger, glyphSize: 18) { Margin = new Thickness(0, 0, 8, 8), MinHeight = 60 };
        b.HorizontalContentAlignmentLeft = true;
        b.Click += click;
        return b;
    }

    /// <summary>A full-width row button for a widget's own settings (opens its own sheet).</summary>
    static GlassButton Row(string glyph, string text, Action click)
    {
        var b = new GlassButton(glyph.Length > 0 ? glyph : Glyph.Settings, text, glyphSize: 18) { Margin = new Thickness(0, 0, 8, 8), MinHeight = 60 };
        b.HorizontalContentAlignmentLeft = true;
        b.Click += click;
        return b;
    }

    /// <summary>A labelled on/off row (big switch on the right, the whole row reachable by touch).</summary>
    static FrameworkElement Switch(string title, string hint, bool on, Action<bool> changed)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 6), MinHeight = Theme.MinTarget };
        var toggle = new ToggleSwitch(on) { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, "Show " + title.ToLowerInvariant());
        toggle.Toggled += changed;
        DockPanel.SetDock(toggle, Dock.Right);
        row.Children.Add(toggle);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(title, 15, Theme.Text));
        texts.Children.Add(Ui.Text(hint, 12.5, Theme.SubText, wrap: true));
        row.Children.Add(texts);
        return row;
    }

    static FrameworkElement Chips(string title, string[] options, int selected, Action<int> changed)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        sp.Children.Add(Ui.Text(title, 15, Theme.Text));
        var chips = new ChoiceChips(options, Math.Clamp(selected, 0, options.Length - 1));
        foreach (var b in chips.Children.OfType<GlassButton>()) { b.MinHeight = 52; b.MinWidth = 110; }
        chips.SelectionChanged += changed;
        sp.Children.Add(chips);
        return sp;
    }
}

/// <summary>A row of equal cells, as many columns as asked (cells wrap onto more rows).</summary>
file sealed class CellGrid : System.Windows.Controls.Primitives.UniformGrid
{
    public CellGrid(int columns) { Columns = Math.Max(1, columns); }
}
