using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Arctolite.Services;
using Arctolite.Services.AppManager;

namespace Arctolite.UI.AppManager;

/// <summary>One app on the picker.</summary>
public sealed record PickerItem(ArctoliteAppInfo App, bool Ticked, string? Detail = null, string? Note = null);

/// <summary>What the picker says and does.</summary>
public sealed record PickerOptions(
    string Title,
    string Subtitle,
    PickerKind Kind,
    // The big button's text for (ticked, total).
    Func<int, int, string> ContinueText,
    // A second, quieter button ("Later"); null for none. Choosing it returns null.
    string? LaterText = null,
    // Shows an Open button on each tile (Arctolite Launch: hidden apps stay one tap away).
    Action<ArctoliteAppInfo>? Open = null,
    // A line under the count, e.g. the total download size of the ticked apps.
    Func<IReadOnlyCollection<string>, string>? Summary = null,
    // Full screen (first run) or a smaller sheet (a few new apps).
    bool FullScreen = true);

/// <summary>
/// "Choose your apps": big icon tiles grouped by category, every one ticked to start with. Tap a tile to untick it
/// (the check animates away and the tile dims); Select all / Select none; a live count; one big button to carry on.
/// Arctolite uses it for which apps appear on Home, in search and in the dock.
/// </summary>
public static class AppPickerSheet
{
    /// <summary>The keys ticked when the big button was tapped, or null for Later / dismissed.</summary>
    public static Task<HashSet<string>?> Show(ILauncherHost host, IReadOnlyList<PickerItem> items, PickerOptions o)
    {
        return host.Sheets.Show<HashSet<string>?>(done =>
        {
            var ticked = new HashSet<string>(items.Where(i => i.Ticked).Select(i => i.App.Key), StringComparer.OrdinalIgnoreCase);
            var tiles = new List<PickerTile>();

            var page = new DockPanel();
            if (o.FullScreen && host.OwnerWindow is { ActualHeight: > 0 } w)
                page.Height = Math.Max(420, w.ActualHeight - 48 - 48); // the card's padding; the card itself fills the screen

            // ── header ──
            var head = new DockPanel { Margin = new Thickness(4, 0, 4, 14) };
            var bulk = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            var all = new GlassButton(Glyph.Check, "Select all", glyphSize: 14) { Margin = new Thickness(8, 0, 0, 0) };
            var none = new GlassButton(Glyph.Minus, "Select none", glyphSize: 14) { Margin = new Thickness(8, 0, 0, 0) };
            bulk.Children.Add(all);
            bulk.Children.Add(none);
            DockPanel.SetDock(bulk, Dock.Right);
            head.Children.Add(bulk);
            var titles = new StackPanel();
            var title = Ui.Text(o.Title, o.FullScreen ? 34 : 26, Theme.Text, FontWeights.SemiBold, wrap: true);
            title.FontFamily = Theme.DisplayFont;
            titles.Children.Add(title);
            var sub = Ui.Text(o.Subtitle, 15, Theme.SubText, wrap: true);
            sub.Margin = new Thickness(0, 6, 0, 0);
            titles.Children.Add(sub);
            head.Children.Add(titles);
            DockPanel.SetDock(head, Dock.Top);
            page.Children.Add(head);

            // ── footer: count, summary, buttons ──
            var foot = new DockPanel { Margin = new Thickness(4, 14, 4, 0) };
            var go = new GlassButton(null, "", accent: true) { MinHeight = 56, MinWidth = 260, Padding = new Thickness(28, 0, 28, 0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (o.LaterText is not null)
            {
                var later = new GlassButton(null, o.LaterText) { MinHeight = 56, Margin = new Thickness(0, 0, 12, 0) };
                later.Click += () => done(null);
                buttons.Children.Add(later);
            }
            buttons.Children.Add(go);
            DockPanel.SetDock(buttons, Dock.Right);
            foot.Children.Add(buttons);
            var countText = Ui.Text("", 17, Theme.Text, FontWeights.SemiBold);
            var summary = Ui.Text("", 13, Theme.SubText, wrap: true);
            var counts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            counts.Children.Add(countText);
            counts.Children.Add(summary);
            AutomationProperties.SetLiveSetting(countText, AutomationLiveSetting.Polite);
            foot.Children.Add(counts);
            DockPanel.SetDock(foot, Dock.Bottom);
            page.Children.Add(foot);

            // ── the tiles, by category ──
            var body = Groups(items, ticked, tiles, Update, o.Open, compact: false);
            var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
            if (!o.FullScreen) scroll.MaxHeight = 520;
            page.Children.Add(scroll);

            void Update()
            {
                countText.Text = $"{ticked.Count} of {items.Count} selected";
                summary.Text = o.Summary?.Invoke(ticked) ?? "";
                summary.Visibility = summary.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                go.Text = o.ContinueText(ticked.Count, items.Count);
                all.IsEnabled = ticked.Count < items.Count;
                none.IsEnabled = ticked.Count > 0;
                all.Opacity = all.IsEnabled ? 1 : 0.45;
                none.Opacity = none.IsEnabled ? 1 : 0.45;
            }
            all.Click += () => { foreach (var t in tiles) t.IsTicked = true; };
            none.Click += () => { foreach (var t in tiles) t.IsTicked = false; };
            go.Click += () => done(new HashSet<string>(ticked, StringComparer.OrdinalIgnoreCase));
            Update();
            page.Loaded += (_, _) => go.Focus();
            return page;
        }, o.FullScreen ? 4000 : 820, dismissable: o.Kind != PickerKind.Full);
    }

    /// <summary>The tiles grouped by category; <paramref name="changed"/> runs after each tap (with <paramref name="ticked"/> updated).</summary>
    static StackPanel Groups(IReadOnlyList<PickerItem> items, HashSet<string> ticked, List<PickerTile> tiles, Action changed, Action<ArctoliteAppInfo>? open, bool compact)
    {
        var body = new StackPanel { Margin = new Thickness(0, 0, 8, 8) };
        var order = new[] { "Productivity", "Internet", "Social", "Entertainment", "Photo & Video", "Books & Reference", "News", "Weather", "Travel & Navigation", "Utilities" };
        foreach (var group in items.GroupBy(i => i.App.Category).OrderBy(g => Array.IndexOf(order, g.Key) is var ix and >= 0 ? ix : 99).ThenBy(g => g.Key))
        {
            var label = Ui.Text(group.Key.ToUpperInvariant(), 12.5, Theme.SubText, FontWeights.SemiBold);
            label.Margin = new Thickness(6, body.Children.Count == 0 ? 2 : 18, 0, 8);
            body.Children.Add(label);
            var wrap = new WrapPanel();
            foreach (var item in group)
            {
                var tile = new PickerTile(item, ticked.Contains(item.App.Key), open, compact);
                tile.Toggled += on => { if (on) ticked.Add(item.App.Key); else ticked.Remove(item.App.Key); changed(); };
                tiles.Add(tile);
                wrap.Children.Add(tile);
            }
            body.Children.Add(wrap);
        }
        return body;
    }

    /// <summary>
    /// The picker without its sheet, for the intro's "Choose your apps" page: a live count, Select all / none and
    /// smaller tiles that scroll. <paramref name="ticked"/> changes as tiles are tapped; <paramref name="changed"/> runs after.
    /// </summary>
    public static FrameworkElement Inline(IReadOnlyList<PickerItem> items, HashSet<string> ticked, Action? changed = null)
    {
        var tiles = new List<PickerTile>();
        var page = new DockPanel();
        var head = new DockPanel { Margin = new Thickness(4, 0, 4, 10) };
        var bulk = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var all = new GlassButton(Glyph.Check, "Select all", glyphSize: 14) { Margin = new Thickness(8, 0, 0, 0), MinHeight = 52 };
        var none = new GlassButton(Glyph.Minus, "Select none", glyphSize: 14) { Margin = new Thickness(8, 0, 0, 0), MinHeight = 52 };
        bulk.Children.Add(all);
        bulk.Children.Add(none);
        DockPanel.SetDock(bulk, Dock.Right);
        head.Children.Add(bulk);
        var count = Ui.Text("", 17, Theme.Text, FontWeights.SemiBold);
        count.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetLiveSetting(count, AutomationLiveSetting.Polite);
        head.Children.Add(count);
        DockPanel.SetDock(head, Dock.Top);
        page.Children.Add(head);
        void Update()
        {
            count.Text = $"{ticked.Count} of {items.Count} selected";
            all.IsEnabled = ticked.Count < items.Count;
            none.IsEnabled = ticked.Count > 0;
            all.Opacity = all.IsEnabled ? 1 : 0.45;
            none.Opacity = none.IsEnabled ? 1 : 0.45;
            changed?.Invoke();
        }
        var body = Groups(items, ticked, tiles, Update, null, compact: true);
        page.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
        all.Click += () => { foreach (var t in tiles) t.IsTicked = true; };
        none.Click += () => { foreach (var t in tiles) t.IsTicked = false; };
        Update();
        return page;
    }

    /// <summary>One big app tile: icon, name, blurb, and a check that animates on and off.</summary>
    sealed class PickerTile : Border
    {
        readonly Border _check;
        readonly TextBlock _tick;
        readonly ScaleTransform _checkScale = new(1, 1);
        readonly ScaleTransform _iconScale = new(1, 1);
        readonly FrameworkElement _content;
        bool _on;
        public event Action<bool>? Toggled;

        public PickerTile(PickerItem item, bool on, Action<ArctoliteAppInfo>? open, bool compact = false)
        {
            _on = on;
            var app = item.App;
            Width = (compact ? 172 : 214) * Math.Max(1, Theme.FontScale * 0.9);
            MinHeight = compact ? 150 : 196;
            Margin = new Thickness(0, 0, 14, 14);
            CornerRadius = new CornerRadius(24);
            BorderThickness = new Thickness(1.5);
            Padding = new Thickness(16, 18, 16, 14);
            Cursor = Cursors.Hand;
            Focusable = true;
            FocusVisualStyle = null;

            var grid = new Grid();
            var stack = new StackPanel();
            double iconSize = compact ? 60 : 76;
            var icon = new Image { Source = AppHost.Icon(app, 128), Width = iconSize, Height = iconSize, HorizontalAlignment = HorizontalAlignment.Left, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _iconScale };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            stack.Children.Add(icon);
            var name = Ui.Text(app.ShortLabel, 17, Theme.Text, FontWeights.SemiBold);
            name.Margin = new Thickness(0, 12, 0, 2);
            stack.Children.Add(name);
            var blurb = Ui.Text(app.Blurb, 12.5, Theme.SubText, wrap: true);
            blurb.MaxHeight = Theme.Fs(12.5) * 1.4 * (compact ? 2 : 3);
            blurb.TextTrimming = TextTrimming.WordEllipsis;
            stack.Children.Add(blurb);
            if (item.Detail is not null || item.Note is not null)
            {
                var detail = Ui.Text(string.Join(" · ", new[] { item.Detail, item.Note }.Where(s => !string.IsNullOrEmpty(s))), 12, Theme.AccentInk, FontWeights.SemiBold);
                detail.Margin = new Thickness(0, 6, 0, 0);
                stack.Children.Add(detail);
            }
            grid.Children.Add(stack);
            _content = stack;

            _tick = Ui.Icon(Glyph.Check, 16, Brushes.White);
            _check = new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _checkScale, Child = _tick, IsHitTestVisible = false,
            };
            grid.Children.Add(_check);

            if (open is not null)
            {
                var openButton = new GlassButton(Glyph.Open, null, glyphSize: 15, circle: true) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -4, -2) };
                AutomationProperties.SetName(openButton, "Open " + app.Name);
                openButton.Click += () => open(app);
                grid.Children.Add(openButton);
            }
            Child = grid;

            AutomationProperties.SetName(this, app.Name);
            AutomationProperties.SetHelpText(this, app.Blurb);
            // Only a press that starts and ends on the tile counts (a scroll that ends here doesn't).
            MouseLeftButtonDown += (_, e) => { e.Handled = true; CaptureMouse(); };
            MouseLeftButtonUp += (_, e) =>
            {
                if (!IsMouseCaptured) return;
                ReleaseMouseCapture();
                e.Handled = true;
                var p = e.GetPosition(this);
                if (p.X >= 0 && p.Y >= 0 && p.X <= ActualWidth && p.Y <= ActualHeight) IsTicked = !IsTicked;
            };
            KeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) { e.Handled = true; IsTicked = !IsTicked; } };
            MouseEnter += (_, _) => Paint(false);
            MouseLeave += (_, _) => Paint(false);
            GotKeyboardFocus += (_, _) => BorderBrush = Theme.Focus;
            LostKeyboardFocus += (_, _) => Paint(false);
            Paint(false);
        }

        public bool IsTicked
        {
            get => _on;
            set { if (_on == value) return; _on = value; Paint(true); Toggled?.Invoke(value); }
        }

        void Paint(bool animate)
        {
            Background = _on ? (IsMouseOver ? Theme.Pressed : Theme.Hover) : (IsMouseOver ? Theme.Hover : Brushes.Transparent);
            BorderBrush = IsKeyboardFocused ? Theme.Focus : _on ? Theme.AccentBrush : Theme.GlassStroke;
            _check.Background = _on ? Theme.AccentBrush : Brushes.Transparent;
            _check.BorderBrush = _on ? Theme.AccentBrush : Theme.SubText;
            _tick.Opacity = _on ? 1 : 0;
            AutomationProperties.SetItemStatus(this, _on ? "Selected" : "Not selected");
            double dim = _on ? 1 : 0.45, iconTo = _on ? 1 : 0.9;
            if (!animate || !Anim.Active)
            {
                _content.Opacity = dim;
                _iconScale.ScaleX = _iconScale.ScaleY = iconTo;
                return;
            }
            Anim.Fade(_content, dim, 200);
            Anim.Scale(_iconScale, iconTo, 260, Anim.Spring);
            // The check pops: a quick squeeze, then springs back to full size.
            _checkScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _checkScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _checkScale.ScaleX = _checkScale.ScaleY = 0.6;
            Anim.Scale(_checkScale, 1, 320, Anim.Spring);
        }
    }
}
