using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Input;

namespace Arctolite.UI.Apps.Edges.Input;

internal sealed partial class KeyboardWindow
{
    static readonly FontFamily EmojiFont = new("Segoe UI Emoji");

    /// <summary>
    /// The emoji page: categories along the top (with recents first), a search field (tap it and the letter keys type
    /// the search; results appear in the strip above them), the emoji in a scrolling grid, and ABC / space / delete.
    /// </summary>
    void BuildEmojiPage()
    {
        _emojiHost.Children.Clear();
        _emojiHost.RowDefinitions.Clear();
        _emojiHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _emojiHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _emojiHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var cats = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        var search = new Border { CornerRadius = new CornerRadius(12), Background = Theme.GlassFill, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 2, 8, 2), Cursor = Cursors.IBeam, MinWidth = 150 };
        search.Child = new TextBlock { Text = "🔍 Search emoji", Foreground = Theme.SubText, FontSize = 14 };
        AutomationProperties.SetName(search, "Search emoji");
        Tap(search, () => { _emojiSearch = true; _emojiQuery = ""; Relayout(); FillStrip(); });
        cats.Children.Add(search);
        void Cat(string key, string icon, string name)
        {
            var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(2), Background = key == _emojiCategory ? Theme.AccentSoft : Brushes.Transparent, Cursor = Cursors.Hand };
            b.Child = new TextBlock { Text = icon, FontFamily = EmojiFont, FontSize = 20 };
            b.ToolTip = name;
            AutomationProperties.SetName(b, name);
            Tap(b, () => { _emojiCategory = key; BuildEmojiPage(); });
            cats.Children.Add(b);
        }
        Cat("recent", "🕘", "Recently used");
        foreach (var c in EmojiCatalog.Categories) Cat(c.Key, c.Icon, c.Name);
        var catScroll = new ScrollViewer { Content = cats, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly, Focusable = false };
        Grid.SetRow(catScroll, 0);
        _emojiHost.Children.Add(catScroll);

        IEnumerable<string> items = _emojiCategory == "recent"
            ? (InputStore.S.Keyboard.RecentEmoji.Count > 0 ? InputStore.S.Keyboard.RecentEmoji : EmojiCatalog.InCategory("smileys").Take(24).Select(e => e.Char))
            : EmojiCatalog.InCategory(_emojiCategory).Select(e => e.Char);
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        double cell = Math.Clamp(_emojiHost.ActualHeight / 4.2, 40, 64);
        if (double.IsNaN(cell) || cell <= 0) cell = 48;
        foreach (var e in items)
        {
            var ch = e;
            var b = new Border { Width = cell, Height = cell, CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            b.Child = new TextBlock { Text = ch, FontFamily = EmojiFont, FontSize = cell * 0.55, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(b, EmojiCatalog.All.FirstOrDefault(x => x.Char == ch)?.Words.FirstOrDefault() ?? ch);
            Tap(b, () => TypeEmoji(ch));
            wrap.Children.Add(b);
        }
        var grid = new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly, Focusable = false };
        Grid.SetRow(grid, 1);
        _emojiHost.Children.Add(grid);

        var bottom = new Grid { Height = 52, Margin = new Thickness(0, 4, 0, 0) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6, GridUnitType.Star) });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) });
        Border Key(string text, Action act, int col)
        {
            var b = new Border { CornerRadius = new CornerRadius(10), Margin = new Thickness(3), Background = Theme.GlassFill, Cursor = Cursors.Hand };
            b.Child = new TextBlock { Text = text, Foreground = Theme.Text, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(b, text.Trim().Length == 0 ? "space" : text);
            Tap(b, act);
            Grid.SetColumn(b, col);
            bottom.Children.Add(b);
            return b;
        }
        Key("ABC", () => SetLayer(KeyLayer.Letters), 0);
        Key(" ", () => KeyInjector.Type(" "), 1);
        Key("⌫", () => KeyInjector.Press(KeyInjector.VK_BACK), 2);
        Grid.SetRow(bottom, 2);
        _emojiHost.Children.Add(bottom);
        Unfocusable(_emojiHost);
    }

    Border? _grip;

    /// <summary>The floating keyboard's resize corner.</summary>
    void EnsureGrip()
    {
        if (_grip is not null) { _grip.Visibility = InputStore.S.Keyboard.Mode == KeyboardMode.Floating ? Visibility.Visible : Visibility.Collapsed; return; }
        _grip = new Border
        {
            Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Background = Brushes.Transparent, Cursor = Cursors.SizeNWSE,
            Child = new TextBlock { Text = "◢", Foreground = Theme.SubText, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 4, 2) },
        };
        AutomationProperties.SetName(_grip, "Resize keyboard");
        Grid.SetRow(_grip, 1);
        _grip.MouseLeftButtonDown += (_, e) => { if (Ui.FromTouch(e)) return; e.Handled = true; _grip.CaptureMouse(); StartMove(-1, true); };
        _grip.MouseMove += (_, e) => { if (!Ui.FromTouch(e)) DragMove(-1); };
        _grip.MouseLeftButtonUp += (_, _) => { _grip.ReleaseMouseCapture(); _presses.Remove(-2); };
        _grip.TouchDown += (_, e) => { e.Handled = true; _grip.CaptureTouch(e.TouchDevice); StartMove(e.TouchDevice.Id, true); };
        _grip.TouchMove += (_, e) => { e.Handled = true; DragMove(e.TouchDevice.Id); };
        _grip.TouchUp += (_, e) => { e.Handled = true; _grip.ReleaseTouchCapture(e.TouchDevice); _presses.Remove(-1000 - e.TouchDevice.Id); };
        _layoutRoot.Children.Add(_grip);
        EnsureGrip();
    }
}

/// <summary>The press-and-hold accent popup above a key (its own non-activating window so it can go above the
/// keyboard's top edge). The finger that opened it keeps sliding on the keyboard; we map its screen position.</summary>
internal sealed class AccentPopup : NoActivateWindow
{
    public IReadOnlyList<string> Items { get; }
    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    readonly List<Border> _cells = new();
    int _leftPx, _cellPx;

    public AccentPopup(IReadOnlyList<string> items, bool dark) : base(framed: false)
    {
        Items = items;
        IsHitTestVisible = false;
        var card = new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(4), Child = _row,
            Background = new SolidColorBrush(dark ? Color.FromArgb(0xF2, 0x2C, 0x2F, 0x38) : Color.FromArgb(0xF8, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(dark ? Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x30, 0, 0, 0)), BorderThickness = new Thickness(1),
        };
        foreach (var s in items)
        {
            var c = new Border { Width = 44, Height = 52, CornerRadius = new CornerRadius(8), Child = new TextBlock { Text = s, FontSize = 24, Foreground = Theme.Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            _cells.Add(c);
            _row.Children.Add(c);
        }
        Content = card;
    }

    /// <summary>Shows it above the key (screen pixels), kept on the key's monitor.</summary>
    public void ShowAbove(Point keyTopLeftPx, Point keyBottomRightPx, double scale)
    {
        _cellPx = (int)Math.Round(44 * scale);
        int pad = (int)Math.Round(5 * scale);
        int w = _cellPx * Items.Count + pad * 2, h = (int)Math.Round(62 * scale);
        double centre = (keyTopLeftPx.X + keyBottomRightPx.X) / 2;
        var (mon, _, _) = InputNative.MonitorAt((int)centre, (int)keyTopLeftPx.Y);
        int left = (int)AccentMap.PopupLeft(centre - mon.Left, _cellPx, Items.Count, mon.W) + mon.Left - pad;
        _leftPx = left + pad;
        int top = (int)keyTopLeftPx.Y - h - (int)(4 * scale);
        if (top < mon.Top) top = (int)keyBottomRightPx.Y + (int)(4 * scale);
        Width = w / scale; Height = h / scale;
        PlacePx(left, top, w, h);
        ShowQuietly();
    }

    public int IndexAtScreen(Point px) => AccentMap.IndexAt(px.X - _leftPx, _cellPx, Items.Count);

    public void Select(int i)
    {
        for (int k = 0; k < _cells.Count; k++)
        {
            _cells[k].Background = k == i ? Theme.AccentBrush : Brushes.Transparent;
            if (_cells[k].Child is TextBlock t) t.Foreground = k == i ? Theme.OnAccent : Theme.Text;
        }
    }
}
