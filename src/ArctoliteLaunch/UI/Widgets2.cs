using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.Platform;
using Arctolite.Services;
using ShapePath = System.Windows.Shapes.Path;

namespace Arctolite.UI;

// ───────────────────────────── Sticky note ─────────────────────────────

/// <summary>A sticky note: tap and type. Saved as you go. Touch and hold (or right-click) to customize it.</summary>
public sealed class NotesWidget : WidgetView
{
    internal static readonly (string name, string color)[] Colors_ =
    {
        ("Dark", WidgetItem.DarkNote), ("Frosted blue", WidgetItem.FrostNote), ("Yellow", "#D9FFD54F"), ("Pink", "#D9FF8FB1"), ("Green", "#D9A5E887"),
        ("Blue", "#D98EC5FF"), ("Purple", "#D9C3A6FF"), ("White", "#F2FFFFFF"), ("Black", "#EB111114"), ("Glass", "none"),
    };
    readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(700) };
    TextBox? _box;

    public NotesWidget(WidgetManager m, WidgetItem item) : base(m, item)
    {
        _save.Tick += (_, _) => { _save.Stop(); Env.SaveQuietly(); };
    }

    /// <summary>No colour picked (null) or "dark": the default dark smoked glass.</summary>
    bool Dark => Item.Color is null or WidgetItem.DarkNote;
    bool Frost => Item.Color == WidgetItem.FrostNote;
    /// <summary>The colour shown as picked in the customize sheet ("dark" for the default).</summary>
    internal string PickedColor => Item.Color ?? WidgetItem.DarkNote;
    Color? NoteColor => Item.Color == "none" || Frost || Dark ? null : Theme.Parse(Item.Color, Colors.Gold);

    /// <summary>
    /// Frosted blue: an icy blue to pale teal tint at 75% over the blurred wallpaper the glass card samples, so the frost
    /// shows through but the tint stays light enough for dark ink on any wallpaper (about 9:1 over black, more over white).
    /// </summary>
    static readonly Brush FrostFill = Freeze(new LinearGradientBrush(
        new GradientStopCollection { new(Color.FromArgb(0xC0, 0xDC, 0xEE, 0xFF), 0), new(Color.FromArgb(0xC0, 0xB4, 0xE8, 0xE4), 1) },
        new Point(0, 0), new Point(1, 1)));
    static readonly Brush FrostInk = Freeze(new SolidColorBrush(Color.FromRgb(0x0E, 0x2A, 0x47))); // deep navy
    /// <summary>
    /// Dark (the default since 2.5): graphite with a hint of blue at about 80%, so the blurred wallpaper still glows
    /// through but light ink reads well on any wallpaper, light ones included (over 11:1 even over white).
    /// </summary>
    internal static readonly Brush DarkFill = Freeze(new LinearGradientBrush(
        new GradientStopCollection { new(Color.FromArgb(0xD0, 0x24, 0x2A, 0x36), 0), new(Color.FromArgb(0xD0, 0x14, 0x18, 0x22), 1) },
        new Point(0, 0), new Point(1, 1)));
    static readonly Brush DarkInk = Freeze(new SolidColorBrush(Color.FromRgb(0xF2, 0xF4, 0xF8)));
    static Brush Freeze(Brush b) { b.Freeze(); return b; }

    protected override UIElement Build(WidgetSize size)
    {
        var c = NoteColor;
        // Paper colour over the glass; dark ink on light paper, light ink on plain glass.
        Card.Background = Dark ? DarkFill : Frost ? FrostFill : c is { } col ? new SolidColorBrush(col) : Theme.HomeSurfaceStrong;
        // Dark ink on light paper (white included), white ink on dark paper (black), the theme's text on plain glass.
        Brush ink = Dark ? DarkInk : Frost ? FrostInk : c is not { } col2 ? Theme.Text
            : Theme.Luma(col2) > 0.55 ? new SolidColorBrush(Item.Color == "#F2FFFFFF" ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Color.FromRgb(0x2A, 0x24, 0x10))
            : Brushes.White;
        var grid = new Grid();
        _box = new TextBox
        {
            Text = Item.Text ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Foreground = ink, CaretBrush = ink, FontFamily = Theme.UiFont, FontSize = Theme.Fs(size == WidgetSize.Small ? 14 : 15.5),
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Padding = new Thickness(0),
            // The accent ink for the paper under it (light paper: the on-light ink, whatever Home's look).
            SelectionBrush = !Dark && !Frost && c is { } paper ? (Theme.Luma(paper) > 0.55 ? Theme.AccentInkOnLight : Theme.AccentInkOnDark) : Dark ? Theme.AccentInkOnDark : Theme.AccentInk,
        };
        AutomationProperties.SetName(_box, "Sticky note");
        var hint = Ui.Text("Tap to write a note…", size == WidgetSize.Small ? 14 : 15.5, ink);
        hint.Opacity = 0.55;
        hint.IsHitTestVisible = false;
        hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _box.TextChanged += (_, _) =>
        {
            hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Item.Text = _box.Text;
            _save.Stop(); _save.Start();
        };
        grid.Children.Add(_box);
        grid.Children.Add(hint);
        return grid;
    }

    /// <summary>The customize sheet's colour swatches pick this.</summary>
    internal void SetColor(string color)
    {
        Item.Color = color; // "dark" picked by hand is kept as such (null stays "the default")
        Env.Save();
        Refresh();
    }

    public override IEnumerable<(string, string, Action)> Extras()
    {
        yield return (Glyph.Delete, "Clear note", () => { Item.Text = ""; Env.SaveQuietly(); Refresh(); });
    }

    public override void Removed() { _save.Stop(); }
}

// ───────────────────────────── Now playing ─────────────────────────────

/// <summary>What's playing in Spotify, YouTube (any browser), Netflix and other apps: artwork, title, play/pause, next, previous, stop.</summary>
public sealed class NowPlayingWidget : WidgetView
{
    NowPlaying.Info? _info;
    string? _key;
    ImageSource? _art;
    bool _busy;
    DateTime _lastPoll;

    public NowPlayingWidget(WidgetManager m, WidgetItem item) : base(m, item)
    {
        Loaded += (_, _) => _ = Poll();
    }

    public override void Tick(DateTime now)
    {
        if ((now - _lastPoll).TotalSeconds < 1.5) return;
        _lastPoll = now;
        _ = Poll();
    }

    async Task Poll()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var info = await NowPlaying.GetAsync();
            var key = info is null ? "" : $"{info.Title}|{info.Artist}|{info.App}|{info.Playing}|{info.CanPrev}|{info.CanNext}|{info.Artwork?.Length}";
            if (key == _key) return;
            if (info?.Artwork is { Length: > 0 } bytes && (_info?.Artwork != info.Artwork))
            {
                double dpi = ImageDecode.DpiScale(this); // on the UI thread, before going to the background
                _art = await Task.Run(() => Decode(bytes, dpi));
            }
            else if (info?.Artwork is null) _art = null;
            _info = info;
            _key = key;
            Refresh();
        }
        catch (Exception ex) { Log.Info("Now playing widget: " + ex.Message); }
        finally { _busy = false; }
    }

    /// <summary>
    /// The largest the art is ever shown: the Large box (128) at the largest widget scale (Settings › Widgets › Size,
    /// up to 1.4×). Smaller boxes and scales use the same decode.
    /// </summary>
    const double ArtMax = 128 * 1.4;

    /// <summary>
    /// 3.18: decoded for the art box (UniformToFill, at the screen's DPI) off the UI thread, not at a fixed 400 px on
    /// it. Wide video thumbnails get the width the fill needs; never below what the box shows.
    /// </summary>
    static ImageSource? Decode(byte[] bytes, double dpi) => ImageDecode.Bytes(bytes, ArtMax, ArtMax, dpi, Arctolite.Core.Imaging.FitMode.Fill);

    async Task Act(Func<Task> a) { try { await a(); } catch { } await Task.Delay(250); _key = null; await Poll(); }

    protected override double? CompactHeight => _info is null ? 58 : null;

    FrameworkElement Art(double size, double radius)
    {
        // The album art, or plain glass when the app gives none (never a made-up cover).
        var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = Theme.GlassFill, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
        if (_art is not null && _info is not null) { b.Background = new ImageBrush(_art) { Stretch = Stretch.UniformToFill }; b.BorderThickness = new Thickness(0); }
        return b;
    }

    /// <summary>Previous, play/pause, next: plain glass, no colour.</summary>
    StackPanel Controls(double btn, double gap = 6)
    {
        var i = _info ?? new NowPlaying.Info("", "", "", false, true, true, null, CanStop: false);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        GlassButton B(string glyph, string name, bool on, Func<Task> act, bool last = false)
        {
            var b = RoundButton(glyph, name, () => _ = Act(act), btn);
            b.Margin = new Thickness(0, 0, last ? 0 : gap, 0);
            b.IsEnabled = on;
            b.Opacity = on ? 1 : 0.4;
            return b;
        }
        row.Children.Add(B("\uE892", "Previous", i.CanPrev, NowPlaying.PreviousAsync));
        row.Children.Add(B(i.Playing ? "\uE769" : "\uE768", i.Playing ? "Pause" : "Play", true, NowPlaying.PlayPauseAsync));
        row.Children.Add(B("\uE893", "Next", i.CanNext, NowPlaying.NextAsync, last: true));
        return row;
    }

    protected override UIElement Build(WidgetSize size)
    {
        if (_info is null)
        {
            // Nothing playing: no pane at all, just the three buttons (they resume whatever played last).
            AutomationProperties.SetName(this, "Now playing: nothing");
            var c0 = size == WidgetSize.Small ? Controls(40, 5) : Controls(44, 10); // fits the small square too
            c0.HorizontalAlignment = HorizontalAlignment.Center;
            c0.VerticalAlignment = VerticalAlignment.Center;
            return c0;
        }
        var info = _info;
        var app = NowPlaying.Friendly(info.App);
        AutomationProperties.SetName(this, $"Now playing: {info.Title}{(info.Artist.Length > 0 ? " by " + info.Artist : "")} in {app}");
        // The album art on the side; the title and the buttons beside it.
        double art = size switch { WidgetSize.Small => 50, WidgetSize.Medium => 116, _ => 128 };
        double btn = size switch { WidgetSize.Small => 32, WidgetSize.Medium => 38, _ => 40 };
        var row = new DockPanel { VerticalAlignment = size == WidgetSize.Large ? VerticalAlignment.Center : VerticalAlignment.Stretch };
        var cover = Art(art, size == WidgetSize.Small ? 10 : 16);
        cover.Margin = new Thickness(0, 0, size == WidgetSize.Small ? 8 : 12, 0);
        cover.VerticalAlignment = size == WidgetSize.Small ? VerticalAlignment.Top : VerticalAlignment.Center;
        DockPanel.SetDock(cover, Dock.Left);
        row.Children.Add(cover);
        var right = new DockPanel();
        var ctl = Controls(btn, size == WidgetSize.Small ? 2 : 6);
        ctl.HorizontalAlignment = HorizontalAlignment.Left;
        ctl.Margin = new Thickness(0, 6, 0, 0);
        DockPanel.SetDock(ctl, Dock.Bottom);
        var text = new StackPanel { VerticalAlignment = size == WidgetSize.Large ? VerticalAlignment.Bottom : VerticalAlignment.Top };
        var title = Ui.Text(info.Title, size == WidgetSize.Small ? 13 : 15, Theme.Text, FontWeights.SemiBold, wrap: size != WidgetSize.Small);
        title.MaxHeight = Theme.Fs(size == WidgetSize.Small ? 13 : 15) * (size == WidgetSize.Large ? 4 : 2.7);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(title);
        if (info.Artist.Length > 0) text.Children.Add(T(info.Artist, size == WidgetSize.Small ? 11.5 : 13, Theme.SubText));
        if (size == WidgetSize.Small)
        {
            // Small: the cover and the title side by side, the buttons along the bottom.
            var g = new DockPanel();
            ctl.HorizontalAlignment = HorizontalAlignment.Center;
            DockPanel.SetDock(ctl, Dock.Bottom);
            g.Children.Add(ctl);
            row.Children.Add(text);
            g.Children.Add(row);
            return g;
        }
        right.Children.Add(ctl);
        right.Children.Add(text);
        row.Children.Add(right);
        if (size == WidgetSize.Large) row.Height = Math.Max(art, 150);
        return row;
    }
}

// ───────────────────────────── Clock ─────────────────────────────

/// <summary>A clock face with a sweeping orange second hand.</summary>
public sealed class ClockWidget : WidgetView
{
    readonly RotateTransform _h = new(), _m = new(), _s = new();
    TextBlock? _digital, _date;
    Canvas? _face;

    public ClockWidget(WidgetManager m, WidgetItem item) : base(m, item) { }

    /// <summary>The classic face (white by day, dark at night): what the world clock draws.</summary>
    internal static Canvas Face(double d, RotateTransform hour, RotateTransform minute, RotateTransform? second, bool night = false)
    {
        var spec = ClockFaces.Get(ClockFace.Classic);
        if (night) spec = spec with { Dial = "#FF1C1C1E", Ink = "#FFFFFFFF" };
        return Face(d, spec, hour, minute, second, accentSeconds: true);
    }

    static SolidColorBrush B(string hex) => new(Theme.Parse(hex, Colors.White));

    /// <summary>
    /// Draws a clock face from its spec (<see cref="ClockFaces"/>). Every brush is the face's own except the accent
    /// (assigned as a plain value, never frozen). A neon face keeps its glow in <see cref="FrameworkElement.Tag"/> so
    /// <see cref="FollowAccent"/> can recolour it as the accent changes.
    /// </summary>
    internal static Canvas Face(double d, ClockFaceSpec f, RotateTransform hour, RotateTransform minute, RotateTransform? second, bool accentSeconds)
    {
        var c = new Canvas { Width = d, Height = d };
        double r = d / 2;
        var ink = B(f.Ink);
        var minor = B(f.MinorInk);
        // Accent ticks and rim: the live accent ink for the dial's darkness (a black accent on a dark dial turns light).
        var accentInk = Theme.Luma(Theme.Parse(f.Dial, Colors.White)) < 0.5 ? Theme.AccentInkOnDark : Theme.AccentInkOnLight;
        Brush tickInk = f.AccentInk ? accentInk : ink;

        // Dial (flat or shaded towards the edge) and its rim.
        Brush dial = f.DialEdge is null ? B(f.Dial) : new RadialGradientBrush(Theme.Parse(f.Dial, Colors.White), Theme.Parse(f.DialEdge, Colors.White));
        c.Children.Add(new Ellipse { Width = d, Height = d, Fill = dial });
        if (f.Translucent)
            c.Children.Add(new Ellipse
            {
                Width = d, Height = d,
                Fill = new LinearGradientBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 90),
            });
        var rimColor = Theme.Parse(f.Rim, Colors.Transparent);
        if (f.AccentInk || rimColor.A > 0)
        {
            double t = Math.Max(1, d / 60);
            var rim = new Ellipse { Width = d - t, Height = d - t, StrokeThickness = t, Stroke = f.AccentInk ? accentInk : new SolidColorBrush(rimColor) };
            Canvas.SetLeft(rim, t / 2); Canvas.SetTop(rim, t / 2);
            c.Children.Add(rim);
        }

        // Ticks (on their own layer, which glows on the neon face).
        var ticks = new Canvas { Width = d, Height = d, IsHitTestVisible = false };
        c.Children.Add(ticks);
        bool numbers = f.Numerals != DialNumerals.None;
        for (int i = 0; i < 60; i++)
        {
            double a = i * Math.PI / 30;
            bool hourMark = i % 5 == 0;
            int h = i / 5 == 0 ? 12 : i / 5;
            if (!hourMark && !f.MinuteTicks) continue;
            if (hourMark && ClockFaces.Numeral(h, f.Numerals).Length > 0) continue; // a number stands there instead
            if (hourMark && f.SubDials && h is 3 or 9) continue;
            bool major = hourMark && h % 3 == 0;
            double inner, outer = r * 0.93, width;
            PenLineCap cap = PenLineCap.Round;
            Brush b;
            if (!hourMark) { inner = r * 0.88; width = Math.Max(0.8, d / 140); b = minor; }
            else if (f.Hands == HandShape.Railway) { inner = r * 0.74; width = d / 28; cap = PenLineCap.Flat; b = tickInk; }
            else { inner = r * (major && !numbers ? 0.76 : 0.83); width = major ? d / 40 : d / 70; b = tickInk; }
            ticks.Children.Add(new Line
            {
                X1 = r + Math.Sin(a) * inner, Y1 = r - Math.Cos(a) * inner, X2 = r + Math.Sin(a) * outer, Y2 = r - Math.Cos(a) * outer,
                Stroke = b, StrokeThickness = width, StrokeStartLineCap = cap, StrokeEndLineCap = cap,
            });
        }

        // Numerals.
        if (numbers && d >= 40)
        {
            bool roman = f.Numerals == DialNumerals.Roman;
            double fs = d * (roman ? 0.085 : f.Numerals == DialNumerals.Quarters ? 0.12 : 0.105);
            double at = r * (f.MinuteTicks ? 0.70 : 0.74);
            for (int h = 1; h <= 12; h++)
            {
                var text = ClockFaces.Numeral(h, f.Numerals);
                if (text.Length == 0 || (f.SubDials && h is 3 or 9)) continue;
                double a = h * Math.PI / 6;
                var tb = new TextBlock
                {
                    Text = text, FontSize = fs, Foreground = ink, Width = d * 0.3, TextAlignment = TextAlignment.Center,
                    FontWeight = roman ? FontWeights.Normal : FontWeights.SemiBold,
                    FontFamily = roman ? new FontFamily("Georgia, Times New Roman") : Theme.DisplayFont,
                };
                Canvas.SetLeft(tb, r + Math.Sin(a) * at - d * 0.15);
                Canvas.SetTop(tb, r - Math.Cos(a) * at - fs * 0.68);
                c.Children.Add(tb);
            }
        }

        // Chronograph sub-dials at 3 and 9.
        if (f.SubDials && d >= 40)
        {
            foreach (int side in new[] { -1, 1 })
            {
                double sr = r * 0.2, cx = r + side * r * 0.5, cy = r;
                var sub = new Ellipse { Width = sr * 2, Height = sr * 2, Stroke = minor, StrokeThickness = Math.Max(0.8, d / 160), Fill = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)) };
                Canvas.SetLeft(sub, cx - sr); Canvas.SetTop(sub, cy - sr);
                c.Children.Add(sub);
                for (int k = 0; k < 12; k += 3)
                {
                    double a = k * Math.PI / 6;
                    c.Children.Add(new Line { X1 = cx + Math.Sin(a) * sr * 0.6, Y1 = cy - Math.Cos(a) * sr * 0.6, X2 = cx + Math.Sin(a) * sr * 0.92, Y2 = cy - Math.Cos(a) * sr * 0.92, Stroke = minor, StrokeThickness = Math.Max(0.8, d / 160) });
                }
            }
        }

        // Hands: each one a layer the size of the face, turned round the middle.
        Canvas HandLayer(RotateTransform rt)
        {
            rt.CenterX = r; rt.CenterY = r;
            return new Canvas { Width = d, Height = d, RenderTransform = rt, IsHitTestVisible = false };
        }
        Line Bar(double length, double width, Brush b, double tail, PenLineCap cap = PenLineCap.Round) => new()
        {
            X1 = r, Y1 = r + r * tail, X2 = r, Y2 = r - r * length, Stroke = b, StrokeThickness = width, StrokeStartLineCap = cap, StrokeEndLineCap = cap,
        };
        Canvas Hand(RotateTransform rt, double length, bool isHour)
        {
            var layer = HandLayer(rt);
            switch (f.Hands)
            {
                case HandShape.Thin:
                    layer.Children.Add(Bar(length, isHour ? d / 30 : d / 46, ink, 0));
                    break;
                case HandShape.Baton:
                    layer.Children.Add(Bar(length, isHour ? d / 15 : d / 21, ink, 0.08, PenLineCap.Flat));
                    layer.Children.Add(Bar(length * 0.9, isHour ? d / 40 : d / 56, B(f.Dial), -0.25, PenLineCap.Flat)); // a lume window down the middle
                    break;
                case HandShape.Railway:
                    layer.Children.Add(Bar(length, isHour ? d / 14 : d / 20, ink, 0.12, PenLineCap.Flat));
                    break;
                default:
                    layer.Children.Add(Bar(length, isHour ? d / 22 : d / 30, ink, 0));
                    break;
            }
            if (f.Luminous && d >= 40)
                layer.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Theme.Parse(f.Ink, Colors.White), BlurRadius = d / 12, ShadowDepth = 0, Opacity = 0.75 };
            return layer;
        }
        c.Children.Add(Hand(hour, f.Hands == HandShape.Railway ? 0.55 : 0.5, true));
        c.Children.Add(Hand(minute, f.Hands == HandShape.Railway ? 0.86 : 0.74, false));
        Brush secondsBrush = accentSeconds ? Theme.AccentBrush : B(f.Seconds);
        if (second is not null)
        {
            var layer = HandLayer(second);
            layer.Children.Add(Bar(0.82, Math.Max(1, d / 90), secondsBrush, 0.2));
            if (f.Hands == HandShape.Railway)
            {
                // The railway clock's red disc near the tip.
                double dr = d / 13;
                var disc = new Ellipse { Width = dr, Height = dr, Fill = secondsBrush };
                Canvas.SetLeft(disc, r - dr / 2); Canvas.SetTop(disc, r - r * 0.62 - dr / 2);
                layer.Children.Add(disc);
            }
            c.Children.Add(layer);
        }
        var dot = new Ellipse { Width = d / 16, Height = d / 16, Fill = second is null ? ink : secondsBrush };
        Canvas.SetLeft(dot, r - d / 32); Canvas.SetTop(dot, r - d / 32);
        c.Children.Add(dot);

        if (f.AccentInk && d >= 40)
        {
            var glow = new System.Windows.Media.Effects.DropShadowEffect { Color = Theme.AccentBrush.Color, BlurRadius = d / 10, ShadowDepth = 0, Opacity = 0.9 };
            ticks.Effect = glow;
            c.Tag = glow;
        }
        return c;
    }

    /// <summary>A neon face's glow follows the (possibly animated) accent.</summary>
    internal static void FollowAccent(Canvas? face)
    {
        if (face?.Tag is System.Windows.Media.Effects.DropShadowEffect glow && glow.Color != Theme.AccentBrush.Color) glow.Color = Theme.AccentBrush.Color;
    }

    /// <summary>The digital time: 24-hour, 12-hour, or as Windows shows it (null).</summary>
    internal static string TimeText(DateTime now, bool? hour24) => hour24 switch
    {
        true => now.ToString("HH:mm", CultureInfo.CurrentCulture),
        false => now.ToString("h:mm", CultureInfo.CurrentCulture) + (CultureInfo.CurrentCulture.DateTimeFormat.AMDesignator.Length > 0 ? now.ToString(" tt", CultureInfo.CurrentCulture) : now.Hour < 12 ? " AM" : " PM"),
        _ => now.ToString("t", CultureInfo.CurrentCulture),
    };

    internal static void Set(DateTime t, RotateTransform h, RotateTransform m, RotateTransform? s)
    {
        var (ha, ma, sa) = ClockFaces.Angles(t);
        h.Angle = ha;
        m.Angle = ma;
        if (s is not null) s.Angle = sa;
    }

    protected override UIElement Build(WidgetSize size)
    {
        double d = size == WidgetSize.Large ? 212 : 116;
        var spec = ClockFaces.Get(Item.ClockFace);
        var (showSeconds, accentSeconds) = ClockFaces.Seconds(spec, Item.SecondHand);
        var face = Face(d, spec, _h, _m, showSeconds ? _s : null, accentSeconds);
        _face = face;
        Set(DateTime.Now, _h, _m, _s);
        face.HorizontalAlignment = HorizontalAlignment.Center;
        face.VerticalAlignment = VerticalAlignment.Center;
        _digital = _date = null;
        if (size == WidgetSize.Small) return face;
        var g = new DockPanel();
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(size == WidgetSize.Medium ? 18 : 0, size == WidgetSize.Large ? 12 : 0, 0, 0) };
        _digital = T("", size == WidgetSize.Large ? 30 : 36, Theme.Text, FontWeights.Light);
        _digital.FontFamily = Theme.DisplayFont;
        _date = T("", 13, Theme.SubText, FontWeights.SemiBold);
        text.Children.Add(_digital);
        text.Children.Add(_date);
        if (size == WidgetSize.Large) { text.HorizontalAlignment = HorizontalAlignment.Center; _digital.HorizontalAlignment = _date.HorizontalAlignment = HorizontalAlignment.Center; DockPanel.SetDock(text, Dock.Bottom); g.Children.Add(text); g.Children.Add(face); }
        else { DockPanel.SetDock(face, Dock.Left); g.Children.Add(face); g.Children.Add(text); }
        Tick(DateTime.Now);
        return g;
    }

    public override void Tick(DateTime now)
    {
        Set(now, _h, _m, _s);
        FollowAccent(_face);
        string time = TimeText(now, Item.Hour24);
        if (_digital is not null) _digital.Text = time;
        if (_date is not null) _date.Text = now.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
        AutomationProperties.SetName(this, "Clock: " + time);
    }
}

// ───────────────────────────── World clock ─────────────────────────────

/// <summary>The time in other cities (iOS style: small clock faces, dark at night).</summary>
public sealed class WorldClockWidget : WidgetView
{
    public static readonly (string city, string zone)[] Cities =
    {
        ("Honolulu", "Hawaiian Standard Time"), ("Anchorage", "Alaskan Standard Time"), ("Los Angeles", "Pacific Standard Time"), ("Denver", "Mountain Standard Time"),
        ("Chicago", "Central Standard Time"), ("New York", "Eastern Standard Time"), ("Toronto", "Eastern Standard Time"), ("Mexico City", "Central Standard Time (Mexico)"),
        ("São Paulo", "E. South America Standard Time"), ("London", "GMT Standard Time"), ("Dublin", "GMT Standard Time"), ("Paris", "Romance Standard Time"),
        ("Madrid", "Romance Standard Time"), ("Berlin", "W. Europe Standard Time"), ("Rome", "W. Europe Standard Time"), ("Amsterdam", "W. Europe Standard Time"),
        ("Athens", "GTB Standard Time"), ("Istanbul", "Turkey Standard Time"), ("Cairo", "Egypt Standard Time"), ("Johannesburg", "South Africa Standard Time"),
        ("Moscow", "Russian Standard Time"), ("Dubai", "Arabian Standard Time"), ("Mumbai", "India Standard Time"), ("Bangkok", "SE Asia Standard Time"),
        ("Singapore", "Singapore Standard Time"), ("Hong Kong", "China Standard Time"), ("Beijing", "China Standard Time"), ("Seoul", "Korea Standard Time"),
        ("Tokyo", "Tokyo Standard Time"), ("Sydney", "AUS Eastern Standard Time"), ("Auckland", "New Zealand Standard Time"),
    };

    readonly List<(RotateTransform h, RotateTransform m, TimeZoneInfo tz, TextBlock? time, TextBlock? sub)> _clocks = new();

    public WorldClockWidget(WidgetManager m, WidgetItem item) : base(m, item) { }

    List<(string city, TimeZoneInfo tz)> Zones()
    {
        var list = new List<(string, TimeZoneInfo)>();
        var zones = Item.Zones ?? new List<string> { "Cupertino|Pacific Standard Time", "New York|Eastern Standard Time", "London|GMT Standard Time", "Tokyo|Tokyo Standard Time" };
        foreach (var z in zones)
        {
            var parts = z.Split('|');
            try { list.Add((parts[0], TimeZoneInfo.FindSystemTimeZoneById(parts.Length > 1 ? parts[1] : parts[0]))); } catch { }
        }
        return list;
    }

    static string Offset(TimeZoneInfo tz, DateTime utc)
    {
        var there = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        var diff = there - DateTime.Now;
        int minutes = (int)Math.Round(diff.TotalMinutes / 15) * 15; // zones are whole, half or quarter hours
        string day = there.Date == DateTime.Today ? "Today" : there.Date > DateTime.Today ? "Tomorrow" : "Yesterday";
        if (minutes == 0) return day;
        int h = Math.Abs(minutes) / 60, m = Math.Abs(minutes) % 60;
        return $"{day}, {(minutes > 0 ? "+" : "−")}{h}{(m > 0 ? ":" + m.ToString("00") : "")}h";
    }

    protected override UIElement Build(WidgetSize size)
    {
        _clocks.Clear();
        var zones = Zones();
        var utc = DateTime.UtcNow;
        if (zones.Count == 0) return Ui.Text("Touch and hold to add a city.", 13, Theme.SubText, wrap: true);
        if (size == WidgetSize.Large)
        {
            var stack = new StackPanel();
            foreach (var (city, tz) in zones.Take(6))
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var time = T("", 26, Theme.Text, FontWeights.Light);
                time.FontFamily = Theme.DisplayFont;
                DockPanel.SetDock(time, Dock.Right);
                row.Children.Add(time);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var sub = T("", 12, Theme.SubText);
                sp.Children.Add(sub);
                sp.Children.Add(T(city, 16, Theme.Text, FontWeights.SemiBold));
                row.Children.Add(sp);
                stack.Children.Add(row);
                _clocks.Add((new RotateTransform(), new RotateTransform(), tz, time, sub));
            }
            Tick(DateTime.Now);
            return stack;
        }
        int count = size == WidgetSize.Small ? 1 : Math.Min(4, zones.Count);
        var grid = new UniformGrid { Columns = count, Rows = 1 };
        foreach (var (city, tz) in zones.Take(count))
        {
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var h = new RotateTransform(); var m = new RotateTransform();
            var there = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
            bool night = there.Hour < 6 || there.Hour >= 18;
            var face = Face(size == WidgetSize.Small ? 80 : 56, h, m, night);
            face.HorizontalAlignment = HorizontalAlignment.Center;
            col.Children.Add(face);
            var name = T(city, 12.5, Theme.Text, FontWeights.SemiBold);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.Margin = new Thickness(0, 6, 0, 0);
            col.Children.Add(name);
            var sub = T("", 11, Theme.SubText);
            sub.HorizontalAlignment = HorizontalAlignment.Center;
            col.Children.Add(sub);
            grid.Children.Add(col);
            _clocks.Add((h, m, tz, null, sub));
        }
        Tick(DateTime.Now);
        return grid;
    }

    static Canvas Face(double d, RotateTransform h, RotateTransform m, bool night) => ClockWidget.Face(d, h, m, null, night);

    public override void Tick(DateTime now)
    {
        var utc = DateTime.UtcNow;
        foreach (var (h, m, tz, time, sub) in _clocks)
        {
            var there = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
            ClockWidget.Set(there, h, m, null);
            if (time is not null) time.Text = there.ToString("t", CultureInfo.CurrentCulture);
            if (sub is not null) sub.Text = Offset(tz, utc);
        }
    }

    public override IEnumerable<(string, string, Action)> Extras()
    {
        yield return (Glyph.Add, "Add a city…", async () =>
        {
            int i = await Env.Sheets.Pick("Add a city", Cities.Select(c => ("", c.city)).ToList());
            if (i < 0) return;
            var list = Item.Zones ?? Zones().Select(z => z.city + "|" + z.tz.Id).ToList();
            list.Add(Cities[i].city + "|" + Cities[i].zone);
            Item.Zones = list.Distinct().Take(8).ToList();
            Env.Save();
            Refresh();
        });
        yield return (Glyph.Minus, "Remove a city…", async () =>
        {
            var zones = Zones();
            int i = await Env.Sheets.Pick("Remove a city", zones.Select(z => (Glyph.Minus, z.city)).ToList());
            if (i < 0) return;
            zones.RemoveAt(i);
            Item.Zones = zones.Select(z => z.city + "|" + z.tz.Id).ToList();
            Env.Save();
            Refresh();
        });
    }
}

// ───────────────────────────── Calculator ─────────────────────────────

/// <summary>A pocket calculator with iOS-style round keys (orange operators).</summary>
public sealed class CalculatorWidget : WidgetView
{
    TextBlock? _display;
    double _acc;
    string _entry = "0";
    char? _op;
    bool _fresh = true;

    public CalculatorWidget(WidgetManager m, WidgetItem item) : base(m, item) { }

    protected override UIElement Build(WidgetSize size)
    {
        var dock = new DockPanel();
        _display = T(_entry, 40, Theme.Text, FontWeights.Light);
        _display.FontFamily = Theme.DisplayFont;
        _display.TextAlignment = TextAlignment.Right;
        _display.Margin = new Thickness(0, 0, 6, 4);
        DockPanel.SetDock(_display, Dock.Top);
        dock.Children.Add(_display);
        var keys = new UniformGrid { Columns = 4, Rows = 5 };
        var orange = Theme.AccentBrush; // operator keys: the shared, live accent
        var gray = new SolidColorBrush(Color.FromArgb(0xC0, 0xA5, 0xA5, 0xA5));
        string[] labels = { "AC", "±", "%", "÷", "7", "8", "9", "×", "4", "5", "6", "−", "1", "2", "3", "+", "0", ".", "⌫", "=" };
        foreach (var k in labels)
        {
            bool op = k is "÷" or "×" or "−" or "+" or "=";
            bool fn = k is "AC" or "±" or "%" or "⌫";
            var b = new Border
            {
                CornerRadius = new CornerRadius(22), Margin = new Thickness(3), Cursor = Cursors.Hand,
                Background = op ? orange : fn ? gray : new SolidColorBrush(Color.FromArgb(Theme.Flat ? (byte)0xFF : (byte)0x90, 0x33, 0x33, 0x38)),
                Child = new TextBlock { Text = k, FontSize = 20, FontFamily = Theme.UiFont, FontWeight = FontWeights.Medium, Foreground = fn ? Brushes.Black : op ? Theme.OnAccent : Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            AutomationProperties.SetName(b, k switch { "÷" => "divide", "×" => "times", "−" => "minus", "⌫" => "delete", "±" => "plus or minus", _ => k });
            var key = k;
            ElasticColumn.SetInteractive(b, true); // a drag on a key never scrolls the column
            b.MouseLeftButtonUp += (_, e) => { if (e.Handled) return; e.Handled = true; Press(key); };
            b.MouseLeftButtonDown += (_, _) => b.Opacity = 0.7;
            b.MouseLeave += (_, _) => b.Opacity = 1;
            b.MouseLeftButtonUp += (_, _) => b.Opacity = 1;
            keys.Children.Add(b);
        }
        dock.Children.Add(keys);
        return dock;
    }

    void Press(string k)
    {
        switch (k)
        {
            case "AC": _acc = 0; _entry = "0"; _op = null; _fresh = true; break;
            case "⌫": if (!_fresh) _entry = _entry.Length > 1 ? _entry[..^1] : "0"; break;
            case "±": _entry = _entry.StartsWith('-') ? _entry[1..] : _entry == "0" ? "0" : "-" + _entry; break;
            case "%": _entry = Fmt(Val() / 100); break;
            case ".": if (_fresh) { _entry = "0."; _fresh = false; } else if (!_entry.Contains('.')) _entry += "."; break;
            case "+" or "−" or "×" or "÷":
                if (_op is not null && !_fresh) _entry = Fmt(Apply(_acc, Val(), _op.Value));
                _acc = Val(); _op = k[0]; _fresh = true; break;
            case "=":
                if (_op is null) break;
                _entry = Fmt(Apply(_acc, Val(), _op.Value)); _op = null; _fresh = true; break;
            default:
                if (_fresh) { _entry = k; _fresh = false; }
                else if (_entry.Length < 12) _entry = _entry == "0" ? k : _entry + k;
                break;
        }
        if (_display is not null) { _display.Text = _entry; AutomationProperties.SetName(_display, _entry); }
    }

    double Val() => double.TryParse(_entry, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    static double Apply(double a, double b, char op) => op switch { '+' => a + b, '−' => a - b, '×' => a * b, '÷' => b == 0 ? double.NaN : a / b, _ => b };

    static string Fmt(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return "Error";
        var s = v.ToString("0.##########", CultureInfo.InvariantCulture);
        return s.Length > 12 ? v.ToString("0.#####E+0", CultureInfo.InvariantCulture) : s;
    }
}

// ───────────────────────────── CPU & memory ─────────────────────────────

/// <summary>
/// System monitor: CPU (with a sparkline of the last minute), memory, free space on each drive, network speed and,
/// when Windows reports it, GPU use. Readings come from the background sampler, which only runs while a monitor is on
/// screen; this widget just shows the latest ones each second.
/// </summary>
public sealed class SystemMonitorWidget : WidgetView
{
    Gauge? _cpuGauge, _memGauge;
    TextBlock? _cpuText, _net;
    Polyline? _spark;
    double _sparkW, _sparkH;
    readonly List<(ProgressLine bar, Func<SystemSampler.Snapshot, (double frac, string text)> read)> _bars = new();

    static readonly SolidColorBrush Green = new(Color.FromRgb(0x30, 0xD1, 0x58)), Blue = new(Color.FromRgb(0x0A, 0x84, 0xFF)),
        Orange = new(Color.FromRgb(0xFF, 0x9F, 0x0A)), Purple = new(Color.FromRgb(0xBF, 0x5A, 0xF2));

    public SystemMonitorWidget(WidgetManager m, WidgetItem item) : base(m, item) { SystemSampler.Touch(); }

    sealed class Gauge : Grid
    {
        readonly ShapePath _arc = new() { StrokeThickness = 9, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        readonly TextBlock _value;
        readonly double _d;
        public Gauge(double d, string label, Brush color)
        {
            _d = d;
            Width = Height = d;
            Children.Add(new Ellipse { Stroke = Theme.Track, StrokeThickness = 9 });
            _arc.Stroke = color;
            Children.Add(_arc);
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _value = Ui.Text("0%", d / 4.6, Theme.Text, FontWeights.SemiBold);
            _value.HorizontalAlignment = HorizontalAlignment.Center;
            var l = Ui.Text(label, Math.Max(10, d / 9), Theme.SubText, FontWeights.SemiBold);
            l.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(_value);
            sp.Children.Add(l);
            Children.Add(sp);
        }
        public void Set(double pct)
        {
            pct = Math.Clamp(pct, 0, 100);
            _value.Text = Math.Round(pct) + "%";
            double r = _d / 2 - 4.5, a = Math.Min(359.9, pct * 3.6) * Math.PI / 180;
            var start = new Point(_d / 2, 4.5);
            var end = new Point(_d / 2 + r * Math.Sin(a), _d / 2 - r * Math.Cos(a));
            _arc.Data = pct < 0.5 ? null : new PathGeometry(new[] { new PathFigure(start, new[] { new ArcSegment(end, new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true) }, false) });
        }
    }

    /// <summary>A label, a value on the right and a thin rounded bar under them.</summary>
    sealed class ProgressLine : StackPanel
    {
        readonly TextBlock _value;
        readonly Border _fill;
        readonly Grid _track;
        public ProgressLine(string label, Brush color)
        {
            Margin = new Thickness(0, 0, 0, 7);
            var top = new DockPanel();
            _value = Ui.Text("", 12, Theme.SubText);
            DockPanel.SetDock(_value, Dock.Right);
            top.Children.Add(_value);
            var l = Ui.Text(label, 12.5, Theme.Text, FontWeights.SemiBold);
            l.TextTrimming = TextTrimming.CharacterEllipsis;
            top.Children.Add(l);
            Children.Add(top);
            _track = new Grid { Height = 6, Margin = new Thickness(0, 3, 0, 0) };
            _track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Theme.Track });
            _fill = new Border { CornerRadius = new CornerRadius(3), Background = color, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            _track.Children.Add(_fill);
            Children.Add(_track);
        }
        public void Set(double frac, string text)
        {
            _value.Text = text;
            _fill.Width = Math.Max(0, Math.Clamp(frac, 0, 1) * Math.Max(0, _track.ActualWidth));
        }
    }

    protected override UIElement Build(WidgetSize size)
    {
        _bars.Clear();
        _spark = null; _cpuText = _net = null; _cpuGauge = _memGauge = null;
        FrameworkElement result;
        if (size == WidgetSize.Small)
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _cpuGauge = new Gauge(54, "CPU", Green) { Margin = new Thickness(0, 0, 0, 6) };
            _memGauge = new Gauge(54, "Memory", Blue);
            sp.Children.Add(_cpuGauge);
            sp.Children.Add(_memGauge);
            result = sp;
        }
        else
        {
            bool large = size == WidgetSize.Large;
            var root = new DockPanel();
            // CPU: the number and a sparkline of the last minute.
            var cpu = new Grid { Margin = new Thickness(0, 0, 0, large ? 12 : 0) };
            var head = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            head.Children.Add(T("CPU ", 12.5, Green, FontWeights.Bold));
            _cpuText = T("0%", 12.5, Theme.Text, FontWeights.SemiBold);
            head.Children.Add(_cpuText);
            _sparkW = large ? 270 : 118; _sparkH = large ? 70 : 64;
            var chart = new Canvas { Width = _sparkW, Height = _sparkH, Margin = new Thickness(0, 18, 0, 0), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left };
            _spark = new Polyline { Stroke = Green, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
            chart.Children.Add(new Line { X1 = 0, X2 = _sparkW, Y1 = _sparkH - 1, Y2 = _sparkH - 1, Stroke = Theme.Track, StrokeThickness = 1 });
            chart.Children.Add(_spark);
            cpu.Children.Add(chart);
            cpu.Children.Add(head);
            if (large)
            {
                DockPanel.SetDock(cpu, Dock.Top);
                root.Children.Add(cpu);
                var list = new StackPanel();
                AddBar(list, "Memory", Blue, x => (x.MemUsedPercent / 100, $"{(x.MemTotal - x.MemAvail) / 1073741824.0:0.0} of {x.MemTotal / 1073741824.0:0} GB"));
                var gpuBar = AddBar(list, "GPU", Purple, x => ((x.Gpu ?? 0) / 100, x.Gpu is { } g ? Math.Round(g) + "%" : "n/a"));
                foreach (var d in SystemSampler.Current.Drives.Take(3))
                {
                    var name = d.Name;
                    AddBar(list, $"{d.Name} {d.Label}", Orange, x => x.Drives.FirstOrDefault(v => v.Name == name) is { } v && v.Total > 0
                        ? (1 - v.Free / v.Total, SystemSampler.Bytes(v.Free) + " free") : (0, ""));
                }
                _net = T("", 12.5, Theme.SubText);
                list.Children.Add(_net);
                root.Children.Add(list);
                gpuBar.Tag = "gpu";
            }
            else
            {
                var cols = new Grid();
                cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_sparkW + 12) });
                cols.ColumnDefinitions.Add(new ColumnDefinition());
                cols.Children.Add(cpu);
                var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                AddBar(right, "Memory", Blue, x => (x.MemUsedPercent / 100, $"{(x.MemTotal - x.MemAvail) / 1073741824.0:0.0}/{x.MemTotal / 1073741824.0:0} GB"));
                var sys = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";
                AddBar(right, sys, Orange, x => x.Drives.FirstOrDefault(v => v.Name.Equals(sys, StringComparison.OrdinalIgnoreCase)) is { } v && v.Total > 0
                    ? (1 - v.Free / v.Total, SystemSampler.Bytes(v.Free) + " free") : (0, ""));
                _net = T("", 11.5, Theme.SubText);
                right.Children.Add(_net);
                Grid.SetColumn(right, 1);
                cols.Children.Add(right);
                root.Children.Add(cols);
            }
            result = root;
        }
        result.Loaded += (_, _) => Tick(DateTime.Now);
        Tick(DateTime.Now);
        return result;
    }

    ProgressLine AddBar(Panel into, string label, Brush color, Func<SystemSampler.Snapshot, (double, string)> read)
    {
        var bar = new ProgressLine(label, color);
        into.Children.Add(bar);
        _bars.Add((bar, read));
        return bar;
    }

    public override void Tick(DateTime now)
    {
        var x = SystemSampler.Current; // keeps the background sampler running while this is on screen
        _cpuGauge?.Set(x.Cpu);
        _memGauge?.Set(x.MemUsedPercent);
        if (_cpuText is not null) _cpuText.Text = Math.Round(x.Cpu) + "%";
        foreach (var (bar, read) in _bars)
        {
            if (bar.Tag as string == "gpu" && x.Gpu is null) { bar.Visibility = Visibility.Collapsed; continue; }
            bar.Visibility = Visibility.Visible;
            var (f, t) = read(x);
            bar.Set(f, t);
        }
        if (_net is not null) _net.Text = $"↓ {SystemSampler.Rate(x.NetIn)}   ↑ {SystemSampler.Rate(x.NetOut)}";
        if (_spark is not null)
        {
            var h = SystemSampler.CpuHistory;
            var pts = new PointCollection(h.Length);
            double step = _sparkW / (SystemSampler.HistoryLength - 1);
            double x0 = _sparkW - (h.Length - 1) * step;
            for (int i = 0; i < h.Length; i++) pts.Add(new Point(x0 + i * step, _sparkH - 2 - (_sparkH - 4) * h[i] / 100));
            _spark.Points = pts;
        }
        AutomationProperties.SetName(this, $"CPU {Math.Round(x.Cpu)}%, memory {Math.Round(x.MemUsedPercent)}%" + (x.Gpu is { } g ? $", GPU {Math.Round(g)}%" : ""));
    }
}

// ───────────────────────────── Battery ─────────────────────────────

/// <summary>iOS batteries widget: a ring with the charge level.</summary>
public sealed class BatteryWidget : WidgetView
{
    ShapePath? _ring;
    TextBlock? _pct, _state, _glyph;
    DateTime _last;

    public BatteryWidget(WidgetManager m, WidgetItem item) : base(m, item) { }

    protected override UIElement Build(WidgetSize size)
    {
        double d = 100;
        var g = new Grid { Width = d, Height = d };
        g.Children.Add(new Ellipse { Stroke = Theme.Track, StrokeThickness = 10 });
        _ring = new ShapePath { StrokeThickness = 10, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        g.Children.Add(_ring);
        var inner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _glyph = Ui.Icon(Glyph.Battery, 22);
        _glyph.HorizontalAlignment = HorizontalAlignment.Center;
        _pct = T("", 20, Theme.Text, FontWeights.SemiBold);
        _pct.HorizontalAlignment = HorizontalAlignment.Center;
        inner.Children.Add(_glyph);
        inner.Children.Add(_pct);
        g.Children.Add(inner);
        _state = null;
        _last = default;
        if (size == WidgetSize.Small) { g.HorizontalAlignment = HorizontalAlignment.Center; g.VerticalAlignment = VerticalAlignment.Center; Tick(DateTime.Now); return g; }
        var row = new DockPanel();
        DockPanel.SetDock(g, Dock.Left);
        row.Children.Add(g);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
        text.Children.Add(T("This PC", 16, Theme.Text, FontWeights.SemiBold));
        _state = Ui.Text("", 13, Theme.SubText, wrap: true);
        text.Children.Add(_state);
        row.Children.Add(text);
        Tick(DateTime.Now);
        return row;
    }

    public override void Tick(DateTime now)
    {
        if ((now - _last).TotalSeconds < 10) return;
        _last = now;
        var b = DeviceStatus.GetBattery();
        double pct = b.Present ? b.Percent : 100;
        var color = !b.Present || b.Charging || b.OnAc ? Color.FromRgb(0x30, 0xD1, 0x58) : pct <= 20 ? Color.FromRgb(0xFF, 0x45, 0x3A) : Color.FromRgb(0x30, 0xD1, 0x58);
        if (_ring is not null)
        {
            double d = 100, r = d / 2 - 5, a = Math.Min(359.9, pct * 3.6) * Math.PI / 180;
            _ring.Stroke = new SolidColorBrush(color);
            _ring.Data = new PathGeometry(new[] { new PathFigure(new Point(d / 2, 5), new[] { new ArcSegment(new Point(d / 2 + r * Math.Sin(a), d / 2 - r * Math.Cos(a)), new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true) }, false) });
        }
        if (_pct is not null) _pct.Text = b.Present ? b.Percent + "%" : "AC";
        if (_glyph is not null) _glyph.Text = b.Present ? Glyph.BatteryLevel(b.Percent, b.Charging || b.OnAc) : Glyph.Power;
        if (_state is not null) _state.Text = DeviceStatus.Describe(b);
        AutomationProperties.SetName(this, "Battery: " + DeviceStatus.Describe(b) + (b.Present ? $", {b.Percent}%" : ""));
    }
}

// ───────────────────────────── Photos ─────────────────────────────

/// <summary>A slideshow from your Pictures (or any folder). Tap for the next photo.</summary>
public sealed class PhotosWidget : WidgetView
{
    static readonly string[] Exts = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".heic", ".tif", ".tiff" };
    List<string>? _files;
    string? _folderLoaded;
    int _index;
    DateTime _next = DateTime.MinValue;
    Border? _frame;
    bool _loading;
    DateTime _scanned;

    public PhotosWidget(WidgetManager m, WidgetItem item) : base(m, item)
    {
        Cursor = Cursors.Hand;
        MouseLeftButtonUp += (_, e) => { if (e.Handled) return; e.Handled = true; _next = DateTime.MinValue; Tick(DateTime.Now); };
    }

    string Folder => Item.Folder is { } f && Directory.Exists(f) ? f : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    protected override UIElement Build(WidgetSize size)
    {
        Card.Padding = new Thickness(0);
        _frame = new Border { CornerRadius = new CornerRadius(26), ClipToBounds = true, Background = Theme.GlassFill };
        _frame.Child = Ui.Text("Loading photos…", 13, Theme.SubText);
        ((TextBlock)_frame.Child).HorizontalAlignment = HorizontalAlignment.Center;
        ((TextBlock)_frame.Child).VerticalAlignment = VerticalAlignment.Center;
        _next = DateTime.MinValue;
        Tick(DateTime.Now);
        return _frame;
    }

    public override void Tick(DateTime now)
    {
        if (_loading || now < _next) return;
        _next = now.AddSeconds(12);
        _ = ShowNext();
    }

    async Task ShowNext()
    {
        _loading = true;
        try
        {
            var folder = Folder;
            if (_files is null || _folderLoaded != folder || (_files.Count == 0 && DateTime.Now - _scanned > TimeSpan.FromMinutes(3)) || DateTime.Now - _scanned > TimeSpan.FromMinutes(30))
            {
                _scanned = DateTime.Now;
                _files = await Task.Run(() =>
                {
                    try
                    {
                        var opts = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true };
                        // Skip OneDrive files that are only in the cloud (showing them would download every one).
                        const FileAttributes cloudOnly = FileAttributes.Offline | (FileAttributes)0x00400000 /* RECALL_ON_DATA_ACCESS */ | (FileAttributes)0x00040000 /* RECALL_ON_OPEN */;
                        return new DirectoryInfo(folder).EnumerateFiles("*", opts)
                            .Where(f => Exts.Contains(f.Extension.ToLowerInvariant()) && (f.Attributes & cloudOnly) == 0)
                            .Select(f => f.FullName).Take(800).OrderBy(_ => Random.Shared.Next()).ToList();
                    }
                    catch { return new List<string>(); }
                });
                _folderLoaded = folder;
                _index = 0;
            }
            if (_frame is null) return;
            if (_files.Count == 0) { _frame.Child = Centered("No photos in " + System.IO.Path.GetFileName(folder.TrimEnd('\\')) + ". Touch and hold to pick a folder."); return; }
            var file = _files[_index++ % _files.Count];
            var px = (int)(WidgetManager.ColumnWidth * 1.6);
            var img = await Task.Run(() =>
            {
                try
                {
                    var b = new BitmapImage();
                    b.BeginInit();
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.DecodePixelWidth = px;
                    b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    b.UriSource = new Uri(file);
                    b.EndInit();
                    b.Freeze();
                    return Upright(b, file);
                }
                catch { return Shell.GetImage(file, px, iconOnly: false); }
            });
            if (img is null || _frame is null) return;
            var view = new Border { Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill }, Opacity = 0 };
            var host = new Grid();
            if (_frame.Child is UIElement old && old is not TextBlock) host.Children.Add(old is Grid g && g.Children.Count > 0 ? Detach(g) : old);
            _frame.Child = null;
            host.Children.Add(view);
            _frame.Child = host;
            Anim.Fade(view, 1, 600, () => { if (host.Children.Count > 1) host.Children.RemoveRange(0, host.Children.Count - 1); });
            AutomationProperties.SetName(this, "Photo: " + System.IO.Path.GetFileNameWithoutExtension(file));
        }
        finally { _loading = false; }
    }

    /// <summary>Phone photos are often stored sideways with an "orientation" note: turn them upright.</summary>
    static BitmapSource? Upright(BitmapSource img, string file)
    {
        try
        {
            using var fs = File.OpenRead(file);
            var frame = BitmapFrame.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (frame.Metadata is BitmapMetadata md && md.GetQuery("System.Photo.Orientation") is ushort o)
            {
                double angle = o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
                if (angle != 0)
                {
                    var t = new TransformedBitmap(img, new RotateTransform(angle));
                    t.Freeze();
                    return t;
                }
            }
        }
        catch { }
        return img;
    }

    static UIElement Detach(Grid g)
    {
        var last = g.Children[^1];
        g.Children.Remove(last);
        return last;
    }

    static TextBlock Centered(string text)
    {
        var t = Ui.Text(text, 13, Theme.SubText, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        t.Margin = new Thickness(16);
        t.VerticalAlignment = VerticalAlignment.Center;
        return t;
    }

    public override IEnumerable<(string, string, Action)> Extras()
    {
        yield return (Glyph.FolderOpen, "Choose a photo folder…", () =>
        {
            var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "Photos for the widget", InitialDirectory = Folder };
            if (dlg.ShowDialog(Env.Owner()) != true) return;
            Item.Folder = dlg.FolderName;
            _files = null;
            Env.Save();
            _next = DateTime.MinValue;
        });
        yield return (Glyph.Forward, "Next photo", () => { _next = DateTime.MinValue; Tick(DateTime.Now); });
    }
}

// ───────────────────────────── Tile puzzle ─────────────────────────────

/// <summary>The sliding tile puzzle (Windows Vista's Picture Puzzle, the Mac's Tile Game): tap a tile next to the gap.</summary>
public sealed class PuzzleWidget : WidgetView
{
    int[] _tiles = Array.Empty<int>();
    int _n, _moves;
    UniformGrid? _grid;
    TextBlock? _status;

    public PuzzleWidget(WidgetManager m, WidgetItem item) : base(m, item) { }

    void NewGame(int n)
    {
        _n = n;
        _tiles = Enumerable.Range(1, n * n).Select(i => i % (n * n)).ToArray(); // solved: 1..n²-1 then the gap (0)
        int gap = n * n - 1;
        // Shuffle by random legal moves, so it's always solvable.
        for (int k = 0; k < 300; k++)
        {
            var options = Neighbours(gap).ToList();
            int t = options[Random.Shared.Next(options.Count)];
            (_tiles[gap], _tiles[t]) = (_tiles[t], _tiles[gap]);
            gap = t;
        }
        _moves = 0;
    }

    IEnumerable<int> Neighbours(int i)
    {
        int r = i / _n, c = i % _n;
        if (r > 0) yield return i - _n;
        if (r < _n - 1) yield return i + _n;
        if (c > 0) yield return i - 1;
        if (c < _n - 1) yield return i + 1;
    }

    bool Solved => _tiles.Take(_n * _n - 1).Select((v, i) => v == i + 1).All(x => x);

    protected override UIElement Build(WidgetSize size)
    {
        int n = size == WidgetSize.Small ? 3 : 4;
        if (_n != n) NewGame(n);
        var dock = new DockPanel();
        _status = T("", 12, Theme.SubText, FontWeights.SemiBold);
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        _status.Margin = new Thickness(0, 4, 0, 0);
        if (size != WidgetSize.Small) { DockPanel.SetDock(_status, Dock.Bottom); dock.Children.Add(_status); }
        _grid = new UniformGrid { Columns = n, Rows = n };
        dock.Children.Add(_grid);
        Draw();
        return dock;
    }

    void Draw()
    {
        if (_grid is null) return;
        _grid.Children.Clear();
        bool solved = Solved;
        for (int i = 0; i < _tiles.Length; i++)
        {
            int v = _tiles[i], idx = i;
            if (v == 0) { _grid.Children.Add(new Border()); continue; }
            var tile = new Border
            {
                Margin = new Thickness(3), CornerRadius = new CornerRadius(10), Cursor = Cursors.Hand,
                Background = solved ? new SolidColorBrush(Color.FromArgb(0xD0, 0x30, 0xD1, 0x58)) : new LinearGradientBrush(Color.FromArgb(0xE0, 0x5E, 0x9B, 0xFF), Color.FromArgb(0xE0, 0x7B, 0x4D, 0xFF), 45),
                Child = new TextBlock { Text = v.ToString(CultureInfo.CurrentCulture), Foreground = Brushes.White, FontFamily = Theme.DisplayFont, FontWeight = FontWeights.SemiBold, FontSize = _n == 3 ? 18 : 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            AutomationProperties.SetName(tile, "Tile " + v);
            ElasticColumn.SetInteractive(tile, true); // a drag on a tile never scrolls the column
            tile.MouseLeftButtonUp += (_, e) => { if (e.Handled) return; e.Handled = true; Move(idx); };
            _grid.Children.Add(tile);
        }
        if (_status is not null) _status.Text = solved ? $"Solved in {_moves} moves! Touch and hold for a new game." : $"{_moves} moves";
    }

    void Move(int i)
    {
        int gap = Array.IndexOf(_tiles, 0);
        if (!Neighbours(gap).Contains(i) || Solved) return;
        (_tiles[gap], _tiles[i]) = (_tiles[i], _tiles[gap]);
        _moves++;
        Draw();
    }

    public override IEnumerable<(string, string, Action)> Extras()
    {
        yield return (Glyph.Refresh, "New game", () => { NewGame(_n == 0 ? 4 : _n); Draw(); });
    }
}

// ───────────────────────────── Timer ─────────────────────────────

/// <summary>A countdown timer with quick presets; rings and shows a message when it's done.</summary>
public sealed class TimerWidget : WidgetView
{
    TimeSpan _length = TimeSpan.FromMinutes(5), _left = TimeSpan.FromMinutes(5);
    DateTime? _endsAt;
    TextBlock? _time;
    GlassButton? _go;
    ShapePath? _ring;
    double _ringD;

    public TimerWidget(WidgetManager m, WidgetItem item) : base(m, item) { }

    bool Running => _endsAt is not null;
    public bool IsRunning => Running;

    protected override UIElement Build(WidgetSize size)
    {
        _time = T("", size == WidgetSize.Small ? 30 : 44, Theme.Text, FontWeights.Light);
        _time.FontFamily = Theme.DisplayFont;
        _time.HorizontalAlignment = HorizontalAlignment.Center;
        _go = RoundButton("", "Start", Toggle, size == WidgetSize.Small ? 40 : 48, accent: true);
        var reset = RoundButton("", "Reset", Reset, size == WidgetSize.Small ? 40 : 48);
        reset.Margin = new Thickness(8, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        buttons.Children.Add(_go);
        buttons.Children.Add(reset);
        _ringD = size == WidgetSize.Large ? 180 : size == WidgetSize.Medium ? 104 : 0;
        var presets = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var min in new[] { 1, 3, 5, 10, 15, 25, 30, 60 })
        {
            if (size == WidgetSize.Medium && min > 25) break;
            var b = new GlassButton(null, min < 60 ? min + "m" : "1h") { MinHeight = 34, MinWidth = 44, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(3) };
            var m = min;
            b.Click += () => { _length = _left = TimeSpan.FromMinutes(m); _endsAt = null; Update(); };
            presets.Children.Add(b);
        }
        FrameworkElement result;
        if (size == WidgetSize.Small)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(T("TIMER", 11, Theme.AccentBrush, FontWeights.Bold));
            sp.Children.Add(_time);
            buttons.Margin = new Thickness(0, 8, 0, 0);
            sp.Children.Add(buttons);
            _ring = null;
            result = sp;
        }
        else
        {
            var ringHost = new Grid { Width = _ringD, Height = _ringD };
            ringHost.Children.Add(new Ellipse { Stroke = Theme.Track, StrokeThickness = 8 });
            _ring = new ShapePath { StrokeThickness = 8, Stroke = Theme.AccentInk, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            ringHost.Children.Add(_ring);
            ringHost.Children.Add(_time);
            _time.VerticalAlignment = VerticalAlignment.Center;
            _time.FontSize = Theme.Fs(size == WidgetSize.Large ? 40 : 26);
            if (size == WidgetSize.Medium)
            {
                var row = new DockPanel();
                DockPanel.SetDock(ringHost, Dock.Left);
                row.Children.Add(ringHost);
                var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                right.Children.Add(buttons);
                right.Children.Add(presets);
                row.Children.Add(right);
                result = row;
            }
            else
            {
                var sp = new StackPanel();
                ringHost.HorizontalAlignment = HorizontalAlignment.Center;
                sp.Children.Add(ringHost);
                buttons.Margin = new Thickness(0, 10, 0, 0);
                sp.Children.Add(buttons);
                sp.Children.Add(presets);
                result = sp;
            }
        }
        Update();
        return result;
    }

    void Toggle()
    {
        if (Running) { _left = _endsAt!.Value - DateTime.Now; _endsAt = null; }
        else { if (_left <= TimeSpan.Zero) _left = _length; _endsAt = DateTime.Now + _left; }
        Update();
    }

    void Reset() { _endsAt = null; _left = _length; Update(); }

    public override void Tick(DateTime now)
    {
        if (!Running) return;
        _left = _endsAt!.Value - now;
        if (_left <= TimeSpan.Zero)
        {
            _left = TimeSpan.Zero;
            _endsAt = null;
            System.Media.SystemSounds.Exclamation.Play();
            Env.Notify("Timer done", $"Your {(_length.TotalMinutes >= 1 ? _length.TotalMinutes + "-minute" : _length.TotalSeconds + "-second")} timer is up.");
        }
        Update();
    }

    void Update()
    {
        var t = _left < TimeSpan.Zero ? TimeSpan.Zero : _left;
        if (_time is not null) _time.Text = t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        if (_go is not null) { _go.GlyphText = Running ? "" : ""; AutomationProperties.SetName(_go, Running ? "Pause" : "Start"); }
        if (_ring is not null && _ringD > 0)
        {
            double frac = _length.TotalSeconds <= 0 ? 0 : t.TotalSeconds / _length.TotalSeconds;
            double d = _ringD, r = d / 2 - 4, a = Math.Min(359.9, frac * 360) * Math.PI / 180;
            _ring.Data = frac <= 0.001 ? null : new PathGeometry(new[] { new PathFigure(new Point(d / 2, 4), new[] { new ArcSegment(new Point(d / 2 + r * Math.Sin(a), d / 2 - r * Math.Cos(a)), new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true) }, false) });
        }
        AutomationProperties.SetName(this, $"Timer: {(_time?.Text ?? "")}{(Running ? ", running" : "")}");
    }
}
