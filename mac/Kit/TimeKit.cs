using System.Globalization;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>
/// Small touch-first building blocks shared by Arctolite Calendar, Reminders and Clock: an iOS segmented control,
/// grouped form rows, colour swatches, and big date and time pickers shown as sheets.
/// </summary>
public static partial class TimeKit
{
    /// <summary>The iOS system colours offered for calendars, lists and events.</summary>
    public static readonly string[] Colors =
        { "#FF3B30", "#FF9500", "#FFCC00", "#34C759", "#00C7BE", "#30B0C7", "#32ADE6", "#007AFF", "#5856D6", "#AF52DE", "#FF2D55", "#A2845E", "#8E8E93" };

    public static SolidColorBrush Brush(string? hex, Color? fallback = null)
    {
        var b = new SolidColorBrush(Skin.Parse(hex, fallback ?? Color.FromRgb(0x00, 0x7A, 0xFF)));
        b.Freeze();
        return b;
    }

    public static SolidColorBrush Brush(string? hex, byte alpha)
    {
        var c = Skin.Parse(hex, Color.FromRgb(0x00, 0x7A, 0xFF));
        var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    public static readonly SolidColorBrush Red = Frozen(Color.FromRgb(0xFF, 0x3B, 0x30));
    public static readonly SolidColorBrush Green = Frozen(Color.FromRgb(0x34, 0xC7, 0x59));
    public static readonly SolidColorBrush Orange = Frozen(Color.FromRgb(0xFF, 0x95, 0x00));

    static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static bool Use24h => !CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('t');
    public static string Time(DateTime t, bool? h24 = null) => t.ToString(h24 ?? Use24h ? "HH:mm" : "h:mm tt", CultureInfo.CurrentCulture);
    public static string Time(TimeSpan t, bool? h24 = null) => Time(DateTime.Today + t, h24);

    /// <summary>Monday or Sunday, as the region prefers.</summary>
    public static DayOfWeek FirstDay => CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
    public static DateTime WeekStart(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek - (int)FirstDay + 7) % 7));

    /// <summary>A transparent, pressable row (a GlassButton holding any content).</summary>
    public static GlassButton Pressable(UIElement content, Action act, string name, Brush? rest = null)
    {
        var b = new GlassButton(null) { Child = content, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0), CornerRadius = new CornerRadius(12) };
        b.SetRest(rest ?? Brushes.Transparent);
        b.BorderThickness = new Thickness(0);
        AutomationProperties.SetName(b, name);
        b.Click += act;
        return b;
    }

    /// <summary>A form row inside a sheet: label at the left, value (or a control) at the right.</summary>
    public static FrameworkElement Row(string label, UIElement? right, Action? tap = null, string? glyph = null, Brush? glyphColor = null)
    {
        var g = new Grid { MinHeight = 52 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (glyph is not null)
        {
            var ic = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = glyphColor ?? Skin.AccentBrush, Margin = new Thickness(0, 0, 12, 0), Child = Ui.Icon(glyph, 15, Brushes.White) };
            left.Children.Add(ic);
        }
        left.Children.Add(Ui.Text(label, 16));
        g.Children.Add(left);
        if (right is not null)
        {
            if (right is FrameworkElement fe) { fe.HorizontalAlignment = HorizontalAlignment.Right; fe.VerticalAlignment = VerticalAlignment.Center; }
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
        }
        if (tap is not null)
        {
            var chev = Ui.Icon(Glyph.ChevronRight, 12, Skin.SubText);
            chev.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(chev, 2);
            g.Children.Add(chev);
            var b = Pressable(g, tap, label);
            b.Padding = new Thickness(14, 0, 12, 0);
            return b;
        }
        return new Border { Child = g, Padding = new Thickness(14, 0, 14, 0) };
    }

    /// <summary>Rows grouped on a rounded card with hairlines between them (iOS grouped list).</summary>
    public static Border Group(params UIElement[] rows)
    {
        var s = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) s.Children.Add(new Rectangle { Height = 1, Fill = Skin.GlassStroke, Margin = new Thickness(14, 0, 0, 0) });
            s.Children.Add(rows[i]);
        }
        return new Border { Child = s, CornerRadius = new CornerRadius(14), Background = Skin.GlassFill, BorderBrush = Skin.GlassStroke, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 14) };
    }

    public static TextBlock Caption(string text)
    {
        var t = Ui.Text(text.ToUpper(CultureInfo.CurrentCulture), 12, Skin.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(14, 4, 0, 6);
        return t;
    }

    /// <summary>A sheet's content that scrolls when it's too tall, with its row of buttons (the last child) always in view below.</summary>
    public static Control Sheet(StackPanel content, double maxHeight = 620)
    {
        if (content.Children.LastOrDefault() is not StackPanel { Orientation: Orientation.Horizontal } buttons) return Scroll(content, maxHeight);
        content.Children.Remove(buttons);
        var d = new DockPanel { MaxHeight = maxHeight };
        DockPanel.SetDock(buttons, Dock.Bottom);
        d.Children.Add(buttons);
        d.Children.Add(Scroll(content, maxHeight));
        return d;
    }

    /// <summary>A sheet body that scrolls when it's taller than the window.</summary>
    public static ScrollViewer Scroll(UIElement content, double maxHeight = 620) => new()
    {
        Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = maxHeight,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 14, 0), // room for the scroll bar
    };

    /// <summary>A row of big round colour swatches; the chosen one gets a ring.</summary>
    public static WrapPanel Swatches(string current, Action<string> picked, bool allowNone = false)
    {
        var wrap = new WrapPanel();
        var all = new List<(Border ring, string hex)>();
        void Select(string hex)
        {
            foreach (var (ring, h) in all) ring.BorderBrush = string.Equals(h, hex, StringComparison.OrdinalIgnoreCase) ? Skin.Text : Brushes.Transparent;
        }
        IEnumerable<string> options = allowNone ? new[] { "" }.Concat(Colors) : Colors;
        foreach (var hex in options)
        {
            var dot = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = hex == "" ? Skin.Track : Brush(hex) };
            if (hex == "") dot.Child = Ui.Icon("", 12, Skin.SubText);
            var ring = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), BorderThickness = new Thickness(3), Child = dot, Background = Brushes.Transparent };
            var b = Pressable(ring, () => { Select(hex); picked(hex); }, hex == "" ? "Calendar colour" : "Colour " + hex);
            b.Width = 52; b.Height = 52; b.MinWidth = 52; b.CornerRadius = new CornerRadius(26);
            b.Margin = new Thickness(0, 0, 4, 4);
            wrap.Children.Add(b);
            all.Add((ring, hex));
        }
        Select(current);
        return wrap;
    }

    /// <summary>A small coloured circle (calendar or list colour).</summary>
    public static Ellipse Dot(string hex, double size = 12) => new() { Width = size, Height = size, Fill = Brush(hex), VerticalAlignment = VerticalAlignment.Center };
}
