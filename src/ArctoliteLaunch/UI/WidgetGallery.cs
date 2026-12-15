using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Arctolite.Core.Settings;

namespace Arctolite.UI;

/// <summary>
/// Home's "+" (3.9): first a choice — add a widget (the default, focused) or add an app — then the widget gallery:
/// every widget with a preview and its sizes drawn to scale. The list's previews are drawn here from plain shapes (no
/// live widgets, so nothing scans or loads while you browse). Picking one (3.10) shows it live with all its customise
/// options (the customize sheet's own, applied to a draft) plus where it goes; "Add widget" adds it as configured.
/// Every brush is the gallery's own apart from the shared accent and text brushes assigned as plain values.
/// </summary>
static class WidgetGallery
{
    public enum Choice { None, Widget, App }

    /// <summary>"Add a widget" or "Add an app".</summary>
    public static async Task<Choice> Chooser(SheetHost sheets)
    {
        var pick = await sheets.Show<string>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Add to Home", "Widgets show live information beside your apps."));
            var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 14, 0, 0) };
            // The widget choice comes first, so it has the focus when the sheet opens (Enter adds a widget).
            grid.Children.Add(Big("", "Add a widget", "Clock, weather, calendar, batteries…", true, () => done("widget")));
            grid.Children.Add(Big(Glyph.Apps, "Add an app", "Programs, files, folders and websites", false, () => done("app")));
            root.Children.Add(grid);
            var cancel = new GlassButton(null, "Cancel") { MinHeight = 52, MinWidth = 120 };
            cancel.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(cancel));
            return root;
        }, 600);
        return pick switch { "widget" => Choice.Widget, "app" => Choice.App, _ => Choice.None };
    }

    static GlassButton Big(string glyph, string title, string hint, bool accent, Action click)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var icon = Ui.Icon(glyph, 34, accent ? Theme.OnAccent : Theme.Text);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        sp.Children.Add(icon);
        var t = Ui.Text(title, 18, accent ? Theme.OnAccent : Theme.Text, FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.Margin = new Thickness(0, 10, 0, 2);
        sp.Children.Add(t);
        var h = Ui.Text(hint, 13, accent ? Theme.OnAccent : Theme.SubText, wrap: true);
        h.TextAlignment = TextAlignment.Center;
        sp.Children.Add(h);
        var b = new GlassButton(null, accent: accent) { MinHeight = 150, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(14), Child = sp };
        AutomationProperties.SetName(b, title + ". " + hint);
        b.Click += click;
        return b;
    }

    /// <summary>The gallery. Returns the widget to add (with its size, side and page) or null.</summary>
    public static Task<WidgetItem?> Show(WidgetManager m)
    {
        var w = m.W;
        var defaultSide = m.TwoColumns && w.Items.Count(x => x.Side == WidgetSide.Left) > w.Items.Count(x => x.Side == WidgetSide.Right) ? WidgetSide.Right : WidgetSide.Left;
        return m.Env.Sheets.Show<WidgetItem>(done =>
        {
            var host = new ContentControl { Focusable = false };
            void ShowList()
            {
                var root = new DockPanel();
                var head = SheetHost.Header("Add a widget", "Pick one to customise it before you add it: its size, look and settings.");
                DockPanel.SetDock(head, Dock.Top);
                root.Children.Add(head);
                var cancel = new GlassButton(null, "Cancel") { MinHeight = 52, MinWidth = 120 };
                cancel.Click += () => done(null);
                var bottom = SheetHost.Buttons(cancel);
                DockPanel.SetDock(bottom, Dock.Bottom);
                root.Children.Add(bottom);
                var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 12, 0, 0) };
                foreach (var k in WidgetManager.Catalogue)
                {
                    var kind = k;
                    var sp = new StackPanel();
                    var art = new Grid { Height = 112 };
                    var prev = Preview(kind.Id, kind.DefaultSize, kind.DefaultSize == WidgetSize.Small ? 0.72 : 0.36);
                    prev.HorizontalAlignment = HorizontalAlignment.Center;
                    prev.VerticalAlignment = VerticalAlignment.Center;
                    art.Children.Add(prev);
                    sp.Children.Add(art);
                    var name = Ui.Text(kind.Name, 15, Theme.Text, FontWeights.SemiBold);
                    name.Margin = new Thickness(0, 8, 0, 2);
                    sp.Children.Add(name);
                    var desc = Ui.Text(kind.Description, 12, Theme.SubText, wrap: true);
                    desc.MaxHeight = 34;
                    sp.Children.Add(desc);
                    var b = new GlassButton(null) { Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(12), Child = sp, MinHeight = 200 };
                    b.HorizontalContentAlignmentLeft = true;
                    AutomationProperties.SetName(b, kind.Name + ". " + kind.Description);
                    b.Click += () => ShowDetail(kind);
                    grid.Children.Add(b);
                }
                root.Children.Add(new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, MaxHeight = 560 });
                host.Content = root;
            }

            void ShowDetail(WidgetManager.Kind kind)
            {
                // 3.10: customise before adding. A draft item shaped by the same choices as the customize sheet, shown
                // live; "Add widget" adds it as it is (nothing is saved until then).
                var draft = WidgetItem.Make(kind.Id, kind.DefaultSize, defaultSide);
                var preview = m.CreatePreview(draft);
                var root = new DockPanel();
                var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                var back = new GlassButton(Glyph.Back, null, circle: true) { Width = 52, Height = 52, MinWidth = 52, Margin = new Thickness(0, 0, 12, 0) };
                AutomationProperties.SetName(back, "All widgets");
                back.ToolTip = "All widgets";
                back.Click += ShowList;
                DockPanel.SetDock(back, Dock.Left);
                head.Children.Add(back);
                var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                titles.Children.Add(Ui.Text(kind.Name, 22, Theme.Text, FontWeights.SemiBold));
                titles.Children.Add(Ui.Text(kind.Description + ". Customise it here, then add it.", 13.5, Theme.SubText, wrap: true));
                head.Children.Add(titles);
                DockPanel.SetDock(head, Dock.Top);
                root.Children.Add(head);

                var cancel = new GlassButton(null, "Cancel") { MinHeight = 56, MinWidth = 120 };
                cancel.Click += () => done(null);
                var add = new GlassButton(Glyph.Add, "Add widget", accent: true) { MinHeight = 56, MinWidth = 170 };
                add.Click += () => done(draft);
                var bottom = SheetHost.Buttons(cancel, add);
                DockPanel.SetDock(bottom, Dock.Bottom);
                root.Children.Add(bottom);

                // The live preview, on a little wallpaper of its own so it reads as it will on Home.
                var stage = new Border
                {
                    Height = 250, CornerRadius = new CornerRadius(22), Margin = new Thickness(0, 0, 0, 4), ClipToBounds = true,
                    Background = new LinearGradientBrush(Color.FromRgb(0x3B, 0x4A, 0x6B), Color.FromRgb(0x1C, 0x22, 0x30), 60),
                };
                AutomationProperties.SetName(stage, "Preview of the " + kind.Name + " widget");
                stage.Child = new Viewbox
                {
                    Child = preview, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                    Margin = new Thickness(16, 16, 16 - WidgetManager.Gap, 16 - WidgetManager.Gap), // the widget's own gap is on its right and bottom
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                };
                DockPanel.SetDock(stage, Dock.Top);
                root.Children.Add(stage);

                var body = new StackPanel();
                root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, MaxHeight = 420 });

                // Clocks, monitors and the like keep moving while you choose (Home doesn't tick a widget it doesn't have).
                var tick = new Ticker(Arctolite.Core.Power.TickKind.Clock) { Interval = TimeSpan.FromSeconds(1) }; // 3.18: flips with the second
                tick.Tick += (_, _) => { try { preview.Tick(DateTime.Now); } catch (Exception ex) { Arctolite.Services.Log.Warn("Widget preview: " + ex.Message); } };
                // 3.17: only while the preview can be seen; catches up at once when it can again.
                Arctolite.UI.Seen.PresenceWatch.Attach(root, seen =>
                {
                    if (!seen) { tick.Stop(); return; }
                    try { preview.Tick(DateTime.Now); } catch (Exception ex) { Arctolite.Services.Log.Warn("Widget preview: " + ex.Message); }
                    tick.Start();
                });
                root.Unloaded += (_, _) => { tick.Stop(); try { preview.Removed(); } catch { } };

                // Sizes, drawn to scale.
                if (kind.Sizes.Length > 1)
                {
                    body.Children.Add(Label("Size"));
                    var sizes = new WrapPanel();
                    var tiles = new List<(WidgetSize s, GlassButton b, TextBlock l)>();
                    foreach (var sz in kind.Sizes)
                    {
                        var s = sz;
                        var sp = new StackPanel();
                        var art = new Grid { Height = 92 };
                        var prev = Preview(kind.Id, s, 0.3);
                        prev.HorizontalAlignment = HorizontalAlignment.Center;
                        prev.VerticalAlignment = VerticalAlignment.Bottom;
                        art.Children.Add(prev);
                        sp.Children.Add(art);
                        var l = Ui.Text(s switch { WidgetSize.Small => "Small", WidgetSize.Medium => "Wide", _ => "Large" }, 15, Theme.Text, FontWeights.SemiBold);
                        l.HorizontalAlignment = HorizontalAlignment.Center;
                        l.Margin = new Thickness(0, 8, 0, 0);
                        sp.Children.Add(l);
                        var b = new GlassButton(null) { Width = 140, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(8, 10, 8, 10), Child = sp };
                        AutomationProperties.SetName(b, "Size: " + l.Text);
                        b.Click += () =>
                        {
                            draft.Size = s;
                            preview.Refresh();
                            foreach (var t in tiles) Mark(t.b, t.l, t.s == draft.Size);
                        };
                        tiles.Add((s, b, l));
                        sizes.Children.Add(b);
                    }
                    foreach (var t in tiles) Mark(t.b, t.l, t.s == draft.Size);
                    body.Children.Add(sizes);
                }

                // Where it goes.
                if (m.TwoColumns)
                {
                    body.Children.Add(Label("Column"));
                    var sideChips = new ChoiceChips(new[] { "Left of the apps", "Right of the apps" }, draft.Side == WidgetSide.Left ? 0 : 1);
                    foreach (var b in sideChips.Children.OfType<GlassButton>()) b.MinHeight = 52;
                    sideChips.SelectionChanged += i => draft.Side = i == 0 ? WidgetSide.Left : WidgetSide.Right;
                    body.Children.Add(sideChips);
                }
                int current = m.CurrentPage;
                body.Children.Add(Label("Pages"));
                var pageChips = new ChoiceChips(new[] { "Every page", $"Only page {current + 1}" }, 0);
                foreach (var b in pageChips.Children.OfType<GlassButton>()) b.MinHeight = 52;
                pageChips.SelectionChanged += i => draft.Page = i == 0 ? null : current;
                body.Children.Add(pageChips);

                // Its own choices: style, colours, face, devices, settings (the same as the customize sheet).
                try { WidgetCustomize.Options(m, preview, draft, body, t => body.Children.Add(Label(t)), draft: true, runExtra: act => act()); }
                catch (Exception ex) { Arctolite.Services.Log.Warn("Widget gallery options: " + ex.Message); }

                host.Content = root;
                FocusLater(add);
            }

            ShowList();
            return host;
        }, 780);
    }

    /// <summary>Moves the focus to the Add button once the detail view is on screen (keyboard: Enter adds).</summary>
    static void FocusLater(GlassButton add) =>
        add.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => add.Focus());

    static TextBlock Label(string text)
    {
        var t = Ui.Text(text, 15, Theme.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(2, 12, 0, 8);
        return t;
    }

    static void Mark(GlassButton b, TextBlock label, bool on)
    {
        b.SetAccent(on);
        label.Foreground = on ? Theme.OnAccent : Theme.Text;
        AutomationProperties.SetItemStatus(b, on ? "Selected" : "");
    }

    // ───────── previews ─────────

    static readonly Color Ink = Colors.White, Dim = Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF);

    /// <summary>A small picture of a widget at a size: a dark glass card (its own brush) with a sketch of its content.</summary>
    internal static FrameworkElement Preview(WidgetKind kind, WidgetSize size, double scale)
    {
        double cw = size == WidgetSize.Small ? WidgetManager.Unit : WidgetManager.ColumnWidth;
        double ch = size == WidgetSize.Large ? WidgetManager.ColumnWidth : WidgetManager.Unit;
        var card = new Border
        {
            Width = cw, Height = ch, CornerRadius = new CornerRadius(26), Padding = new Thickness(14),
            Background = new LinearGradientBrush(Color.FromArgb(0xE6, 0x2A, 0x30, 0x3C), Color.FromArgb(0xE6, 0x16, 0x1A, 0x22), 90),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            Child = Content(kind, size),
        };
        return new Viewbox { Width = cw * scale, Height = ch * scale, Child = card, Stretch = Stretch.Uniform };
    }

    static TextBlock Txt(string s, double size, Color c, FontWeight? w = null)
    {
        var t = Ui.Text(s, size, new SolidColorBrush(c), w);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        return t;
    }

    static UIElement Content(WidgetKind kind, WidgetSize size)
    {
        var now = DateTime.Now;
        bool small = size == WidgetSize.Small;
        switch (kind)
        {
            case WidgetKind.Clock:
            {
                double d = size == WidgetSize.Large ? 212 : 112;
                var h = new RotateTransform(); var mi = new RotateTransform(); var se = new RotateTransform();
                var face = ClockWidget.Face(d, ClockFaces.Get(ClockFace.Classic), h, mi, se, accentSeconds: true);
                ClockWidget.Set(now, h, mi, se);
                face.HorizontalAlignment = HorizontalAlignment.Center;
                face.VerticalAlignment = VerticalAlignment.Center;
                if (size != WidgetSize.Medium) return face;
                var row = new DockPanel();
                DockPanel.SetDock(face, Dock.Left);
                row.Children.Add(face);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
                sp.Children.Add(Txt(now.ToString("t", CultureInfo.CurrentCulture), 34, Ink, FontWeights.Light));
                sp.Children.Add(Txt(now.ToString("dddd", CultureInfo.CurrentCulture), 13, Dim, FontWeights.SemiBold));
                row.Children.Add(sp);
                return row;
            }
            case WidgetKind.Calendar:
            {
                var sp = new StackPanel();
                sp.Children.Add(Txt(now.ToString("dddd", CultureInfo.CurrentCulture).ToUpperInvariant(), 13, Color.FromRgb(0xFF, 0x45, 0x3A), FontWeights.SemiBold));
                sp.Children.Add(Txt(now.Day.ToString(CultureInfo.CurrentCulture), small ? 52 : 44, Ink, FontWeights.Light));
                if (!small)
                {
                    var g = new UniformGrid { Columns = 7, Margin = new Thickness(0, 6, 0, 0) };
                    int days = size == WidgetSize.Large ? 35 : 14;
                    for (int i = 1; i <= days; i++)
                    {
                        var t = Txt(((i - 1) % 31 + 1).ToString(CultureInfo.InvariantCulture), 12, i == now.Day ? Ink : Dim, i == now.Day ? FontWeights.Bold : null);
                        t.HorizontalAlignment = HorizontalAlignment.Center;
                        t.Margin = new Thickness(0, 2, 0, 2);
                        g.Children.Add(t);
                    }
                    sp.Children.Add(g);
                }
                return sp;
            }
            case WidgetKind.Weather:
            {
                var sp = new StackPanel();
                sp.Children.Add(Txt("My place", 14, Ink, FontWeights.SemiBold));
                sp.Children.Add(Txt("21°", small ? 44 : 40, Ink, FontWeights.Light));
                var sun = Ui.Icon("", 22, new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x0A)));
                sun.HorizontalAlignment = HorizontalAlignment.Left;
                sp.Children.Add(sun);
                sp.Children.Add(Txt("Sunny  H:24° L:13°", 12, Dim));
                return sp;
            }
            case WidgetKind.BluetoothBattery:
            case WidgetKind.Battery:
            {
                int n = kind == WidgetKind.Battery ? 1 : small ? 4 : size == WidgetSize.Medium ? 4 : 4;
                var levels = new[] { 82, 45, 16, 64 };
                var glyphs = new[] { "", "", "", "" };
                if (kind == WidgetKind.Battery) glyphs[0] = Glyph.Battery;
                var g = new UniformGrid { Columns = small ? Math.Min(2, n) : n, Rows = small && n > 1 ? 2 : 1 };
                double d = small ? (n > 1 ? 48 : 92) : size == WidgetSize.Medium ? 60 : 64;
                for (int i = 0; i < n; i++)
                {
                    var tone = BluetoothWidget.Tone(levels[i], BtLevelColor.Automatic);
                    var ring = WidgetArt.Ring(d, levels[i] / 100.0, BtArt.LevelBrush(tone, null), Ui.Icon(glyphs[i], d * 0.36, new SolidColorBrush(Ink)), Math.Max(4, d / 11));
                    ring.Margin = new Thickness(3);
                    g.Children.Add(ring);
                }
                return g;
            }
            case WidgetKind.Charging:
            {
                // A sketch, not live numbers (the list scans nothing): 42 W, 78 %, full in 1 h 12 min.
                var green = Color.FromRgb(0x30, 0xD1, 0x58);
                var left = new StackPanel { Width = 118, HorizontalAlignment = HorizontalAlignment.Left };
                var top = new DockPanel();
                var bolt = Ui.Icon(Glyph.Charging, 18, new SolidColorBrush(green));
                DockPanel.SetDock(bolt, Dock.Left);
                top.Children.Add(bolt);
                var pct = Txt("78%", 14, Ink, FontWeights.SemiBold);
                pct.HorizontalAlignment = HorizontalAlignment.Right;
                top.Children.Add(pct);
                left.Children.Add(top);
                left.Children.Add(Txt("42 W", 30, Ink, FontWeights.SemiBold));
                left.Children.Add(Txt("Charging", 11.5, Dim, FontWeights.SemiBold));
                left.Children.Add(Txt("Full in 1 h 12 min", 12.5, Ink));
                if (small) return left;
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(138) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.Children.Add(left);
                var line = new System.Windows.Shapes.Polyline { Stroke = new SolidColorBrush(green), StrokeThickness = 2, Margin = new Thickness(10, 20, 0, 0) };
                foreach (var (x, y) in new[] { (0.0, 30.0), (20, 28), (40, 32), (60, 22), (80, 26), (100, 40), (124, 46) }) line.Points.Add(new Point(x, 92 - y));
                Grid.SetColumn(line, 1);
                g.Children.Add(line);
                return g;
            }
            case WidgetKind.Notes:
            {
                var sp = new StackPanel();
                sp.Children.Add(Txt("Buy milk", 16, Ink, FontWeights.SemiBold));
                sp.Children.Add(Txt("Call Sam back", 14, Dim));
                sp.Children.Add(Txt("Book the trip", 14, Dim));
                return sp;
            }
            default:
            {
                var info = WidgetManager.Info(kind);
                var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var icon = Ui.Icon(info.Glyph.Length > 0 ? info.Glyph : Glyph.Apps, small ? 46 : 52, new SolidColorBrush(Ink));
                icon.HorizontalAlignment = HorizontalAlignment.Center;
                sp.Children.Add(icon);
                var t = Txt(info.Name, 14, Dim, FontWeights.SemiBold);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.Margin = new Thickness(0, 10, 0, 0);
                sp.Children.Add(t);
                return sp;
            }
        }
    }
}
