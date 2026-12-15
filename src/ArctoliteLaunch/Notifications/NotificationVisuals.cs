using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Arctolite.Core.Notifications;
using Arctolite.Services;

namespace Arctolite.UI.Notifications;

/// <summary>
/// The notification surfaces' own brushes (banners, the column, Live Activities). Never shared Theme brushes: these
/// are recoloured in place when the theme or accent changes (<see cref="Refresh"/>), and the accent is copied.
/// </summary>
internal static class NoteBrushes
{
    public static readonly SolidColorBrush Card = new(Color.FromArgb(0xF0, 0x26, 0x26, 0x2B));
    public static readonly SolidColorBrush CardHover = new(Color.FromArgb(0xF8, 0x30, 0x30, 0x36));
    public static readonly SolidColorBrush Text = new(Colors.White);
    public static readonly SolidColorBrush SubText = new(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
    public static readonly SolidColorBrush Line = new(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
    public static readonly SolidColorBrush Button = new(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
    public static readonly SolidColorBrush Accent = new(Theme.Accent);
    /// <summary>Accent text and thin bars on the cards: readable on this look even with a black accent.</summary>
    public static readonly SolidColorBrush AccentInk = new(Theme.AccentInk.Color);
    /// <summary>Accent text on the black pill (always the dark-surface ink).</summary>
    public static readonly SolidColorBrush PillInk = new(Theme.AccentInkOnDark.Color);
    public static readonly SolidColorBrush Track = new(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
    public static readonly SolidColorBrush Alert = new(Color.FromRgb(0xFF, 0x45, 0x3A));
    /// <summary>The Live Activities pill: black like a phone's island in every look.</summary>
    public static readonly SolidColorBrush Pill = new(Color.FromRgb(0, 0, 0));
    public static readonly SolidColorBrush PillText = new(Colors.White);

    static bool _hooked;

    public static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        Refresh();
        Theme.Changed += Refresh;
    }

    public static void Refresh()
    {
        bool dark = Theme.IsDark;
        bool oled = Theme.IsOled;
        Card.Color = oled ? Color.FromArgb(0xF4, 0x0E, 0x0E, 0x10) : dark ? Color.FromArgb(0xF0, 0x26, 0x26, 0x2B) : Color.FromArgb(0xF2, 0xF7, 0xF7, 0xF9);
        CardHover.Color = dark ? Color.FromArgb(0xF8, 0x33, 0x33, 0x39) : Color.FromArgb(0xFA, 0xEC, 0xEC, 0xF0);
        Text.Color = dark ? Colors.White : Color.FromRgb(0x14, 0x14, 0x18);
        SubText.Color = dark ? Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xB0, 0x14, 0x14, 0x18);
        Line.Color = dark ? Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1E, 0, 0, 0);
        Button.Color = dark ? Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x16, 0, 0, 0);
        Track.Color = dark ? Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x22, 0, 0, 0);
        Accent.Color = Theme.Accent;
        AccentInk.Color = Theme.AccentInk.Color;
        PillInk.Color = Theme.AccentInkOnDark.Color;
    }
}

/// <summary>Builds the notification and Live Activity cards the banner, the column, the pill and Home share.</summary>
internal static class NoteUi
{
    public const string BellGlyph = "", MoonGlyph = "", CloseGlyph = "", ClearGlyph = "";

    static readonly Dictionary<string, ImageSource?> Icons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The app's icon (Arctolite apps; a bell for Windows apps and unknown ones).</summary>
    public static FrameworkElement AppIcon(string app, double size)
    {
        if (!Icons.TryGetValue(app, out var src))
        {
            src = null;
            try
            {
                if (ArctoliteApps.All.FirstOrDefault(a => string.Equals(a.Key, app, StringComparison.OrdinalIgnoreCase)) is { } info)
                    src = AppHost.Icon(info, 96);
            }
            catch (Exception ex) { Log.Warn("Notification icon: " + ex.Message); }
            Icons[app] = src;
        }
        if (src is not null) return new Image { Source = src, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Top };
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.24), Background = NoteBrushes.Button, VerticalAlignment = VerticalAlignment.Top,
            Child = Glyph(NotificationCatalog.IsWindowsApp(app) ? "" : BellGlyph, size * 0.5, NoteBrushes.Text),
        };
    }

    public static TextBlock Glyph(string g, double size, Brush fg) => new()
    {
        Text = g, FontFamily = Theme.IconFont, FontSize = size, Foreground = fg,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Text(string s, double size, Brush fg, FontWeight? weight = null, int maxLines = 1) => new()
    {
        Text = s, FontSize = Theme.Fs(size), Foreground = fg, FontFamily = Theme.UiFont, FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = maxLines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap,
        MaxHeight = maxLines > 1 ? Theme.Fs(size) * 1.36 * maxLines : double.PositiveInfinity,
    };

    /// <summary>A round, touch-sized (44 px) button with a glyph.</summary>
    public static Border RoundButton(string glyph, string name, Action click, double size = 32)
    {
        var face = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = NoteBrushes.Button, Child = Glyph(glyph, size * 0.4, NoteBrushes.Text) };
        var hit = new Border { Width = Math.Max(44, size), Height = Math.Max(44, size), Background = Brushes.Transparent, Child = face, Cursor = Cursors.Hand, Focusable = true };
        AutomationProperties.SetName(hit, name);
        hit.ToolTip = name;
        hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        hit.TouchUp += (_, e) => { e.Handled = true; click(); };
        hit.MouseLeftButtonDown += (_, e) => e.Handled = true; // not a tap on the card under it
        hit.TouchDown += (_, e) => e.Handled = true;
        hit.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; click(); } };
        return hit;
    }

    /// <summary>A pill-shaped text button ("Clear all", "Pause").</summary>
    public static Border TextButton(string text, Action click, Brush? bg = null, Brush? fg = null)
    {
        var b = new Border
        {
            MinHeight = 36, MinWidth = 44, Padding = new Thickness(14, 6, 14, 6), CornerRadius = new CornerRadius(18), Background = bg ?? NoteBrushes.Button,
            Child = Text(text, 13, fg ?? NoteBrushes.Text, FontWeights.SemiBold), Cursor = Cursors.Hand, Focusable = true, VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(b, text);
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        b.TouchUp += (_, e) => { e.Handled = true; click(); };
        b.MouseLeftButtonDown += (_, e) => e.Handled = true;
        b.TouchDown += (_, e) => e.Handled = true;
        b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; click(); } };
        return b;
    }

    /// <summary>
    /// A deep, dark shadow for text drawn straight over the wallpaper (the column's "Notifications" title, app names):
    /// white text stays readable on a white or light wallpaper. A fresh effect each time (never shared or a Theme brush).
    /// </summary>
    public static Effect TextShadow() => new DropShadowEffect { Color = Colors.Black, BlurRadius = 8, ShadowDepth = 1.5, Direction = 270, Opacity = 0.95, RenderingBias = RenderingBias.Quality };

    public static Effect Shadow() => new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Opacity = 0.32, Color = Colors.Black };

    /// <summary>
    /// A notification card: icon, app name and age, title, text (two lines), and a × button. <paramref name="hideBody"/>:
    /// sensitive content shows the title only.
    /// </summary>
    public static Border NotificationCard(HubNotification n, bool hideBody, Action? close, double width = double.NaN)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = AppIcon(n.App, 38);
        icon.Margin = new Thickness(0, 2, 12, 0);
        grid.Children.Add(icon);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var head = new DockPanel();
        var age = Text(NotificationHistory.Age(n.TimeUtc, DateTime.UtcNow), 11.5, NoteBrushes.SubText);
        DockPanel.SetDock(age, Dock.Right);
        age.Margin = new Thickness(8, 0, 0, 0);
        head.Children.Add(age);
        head.Children.Add(Text(ShortName(n.AppName).ToUpperInvariant(), 11, NoteBrushes.SubText, FontWeights.SemiBold));
        text.Children.Add(head);
        var title = Text(n.Title.Length > 0 ? n.Title : ShortName(n.AppName), 14.5, NoteBrushes.Text, FontWeights.SemiBold);
        title.Margin = new Thickness(0, 2, 0, 0);
        text.Children.Add(title);
        var body = NotificationPrivacy.VisibleBody(n, hideBody);
        if (body.Length > 0) text.Children.Add(Text(body, 13.5, NoteBrushes.Text, maxLines: 2));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        if (close is not null)
        {
            var x = RoundButton(CloseGlyph, "Dismiss", close, 28);
            x.Margin = new Thickness(6, -6, -8, 0);
            x.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(x, 2);
            grid.Children.Add(x);
        }
        var card = new Border
        {
            Background = NoteBrushes.Card, CornerRadius = new CornerRadius(22), Padding = new Thickness(14, 12, 14, 12),
            BorderBrush = NoteBrushes.Line, BorderThickness = new Thickness(1), Child = grid, Width = width, Cursor = Cursors.Hand,
        };
        AutomationProperties.SetName(card, $"{ShortName(n.AppName)}: {n.Title}. {body}");
        return card;
    }

    /// <summary>"Arctolite Mail" → "Mail".</summary>
    public static string ShortName(string name) => name.StartsWith("Arctolite ", StringComparison.Ordinal) ? name[10..] : name;

    /// <summary>
    /// A Live Activity card: icon, title and subtitle, its time or percentage, a progress bar, and its buttons.
    /// <paramref name="value"/> receives the text block to update every second.
    /// </summary>
    public static Border LiveCard(LiveActivity a, out TextBlock value, out Border? bar, double width = double.NaN)
    {
        var root = new StackPanel();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = AppIcon(a.App, 34);
        icon.Margin = new Thickness(0, 0, 12, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Text(a.Title, 14.5, NoteBrushes.Text, FontWeights.SemiBold));
        if (a.Subtitle.Length > 0) text.Children.Add(Text(a.Subtitle, 12.5, NoteBrushes.SubText));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        value = Text(LiveActivityBoard.ValueText(a, DateTime.UtcNow), 22, a.Alert ? NoteBrushes.Alert : NoteBrushes.AccentInk, FontWeights.SemiBold);
        value.FontFamily = Theme.DisplayFont;
        value.Margin = new Thickness(10, 0, 0, 0);
        value.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(value, 2);
        grid.Children.Add(value);
        root.Children.Add(grid);
        bar = null;
        if (a.Kind == LiveKind.Progress)
        {
            var track = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Background = NoteBrushes.Track, Margin = new Thickness(0, 10, 0, 0) };
            bar = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Background = NoteBrushes.AccentInk, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            track.Child = bar;
            var b = bar;
            double p = a.Progress ?? 0;
            track.SizeChanged += (_, _) => b.Width = Math.Max(0, track.ActualWidth * p);
            if (a.Progress is null) b.Opacity = 0.35; // indeterminate: a faint full bar
            if (a.Progress is null) track.SizeChanged += (_, _) => b.Width = track.ActualWidth;
            root.Children.Add(track);
        }
        if (a.Actions.Count > 0)
        {
            var row = new WrapPanel { Margin = new Thickness(46, 10, 0, 0) };
            foreach (var act in a.Actions)
            {
                var id = a.Id;
                var actionId = act.Id;
                var btn = TextButton(act.Label, () => LiveActivities.Invoke(id, actionId), act.Id == "stop" ? NoteBrushes.Alert : null, act.Id == "stop" ? Brushes.White : null);
                btn.Margin = new Thickness(0, 0, 8, 0);
                row.Children.Add(btn);
            }
            root.Children.Add(row);
        }
        var card = new Border
        {
            Background = NoteBrushes.Card, CornerRadius = new CornerRadius(22), Padding = new Thickness(14, 12, 14, 12),
            BorderBrush = NoteBrushes.Line, BorderThickness = new Thickness(1), Child = root, Width = width,
            Cursor = a.Link.Length > 0 || a.App.Length > 0 ? Cursors.Hand : null,
        };
        AutomationProperties.SetName(card, $"{a.Title} {a.Subtitle}");
        var link = a.Link;
        var app = a.App;
        if (app.Length > 0) card.MouseLeftButtonUp += (_, e) => { if (e.Handled) return; e.Handled = true; NotificationHub.OpenLink(app, link); };
        return card;
    }
}

/// <summary>
/// A set of Live Activity cards in a panel that updates in place: a progress report or a ticking clock changes only
/// the value and the bar; the cards are rebuilt only when activities start, end or change their text or buttons.
/// </summary>
internal sealed class LiveCardsView
{
    readonly Panel _panel;
    readonly double _width;
    readonly Thickness _margin;
    readonly bool _shadow;
    readonly int _max;
    readonly List<(LiveActivity A, TextBlock Value, Border? Bar)> _cards = new();
    string _shape = "";

    public LiveCardsView(Panel panel, double width, Thickness margin, bool shadow, int max = int.MaxValue)
    {
        _panel = panel;
        _width = width;
        _margin = margin;
        _shadow = shadow;
        _max = max;
    }

    public int Count => _cards.Count;

    /// <summary>Raised for each card built (to add behaviour, e.g. closing Arctolite Center on tap).</summary>
    public Action<Border, LiveActivity>? Built { get; set; }

    static string Shape(IEnumerable<LiveActivity> items) =>
        string.Join("|", items.Select(a => $"{a.Id}/{a.Kind}/{a.Title}/{a.Subtitle}/{a.Alert}/{a.Paused}/{a.Progress is null}/{string.Join(",", a.Actions.Select(x => x.Id + x.Label))}"));

    public void Refresh(IReadOnlyList<LiveActivity> all)
    {
        var items = all.Take(_max).ToList();
        var shape = Shape(items);
        if (shape == _shape && items.Count == _cards.Count)
        {
            // Same cards: just the numbers and bars.
            for (int i = 0; i < items.Count; i++)
            {
                var (_, value, bar) = _cards[i];
                _cards[i] = (items[i], value, bar);
                value.Text = LiveActivityBoard.ValueText(items[i], DateTime.UtcNow);
                if (bar is not null && items[i].Progress is { } p && bar.Parent is FrameworkElement track) bar.Width = Math.Max(0, track.ActualWidth * p);
            }
            return;
        }
        _shape = shape;
        foreach (var (_, v, _) in _cards) if (v.Tag is Border old) _panel.Children.Remove(old);
        _cards.Clear();
        int at = 0;
        foreach (var a in items)
        {
            var card = NoteUi.LiveCard(a, out var value, out var bar, _width);
            card.Margin = _margin;
            if (_shadow) card.Effect = NoteUi.Shadow();
            value.Tag = card;
            Built?.Invoke(card, a);
            _panel.Children.Insert(Math.Min(at++, _panel.Children.Count), card);
            _cards.Add((a, value, bar));
        }
    }

    /// <summary>Once a second: running clocks.</summary>
    public void Tick()
    {
        var now = DateTime.UtcNow;
        foreach (var (a, v, _) in _cards) if (LiveActivityBoard.Ticks(a)) v.Text = LiveActivityBoard.ValueText(a, now);
    }

    public void Clear()
    {
        foreach (var (_, v, _) in _cards) if (v.Tag is Border old) _panel.Children.Remove(old);
        _cards.Clear();
        _shape = "";
    }
}
