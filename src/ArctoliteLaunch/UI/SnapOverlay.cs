using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Arctolite.Platform;

namespace Arctolite.UI;

/// <summary>
/// Snap layouts by touch: drag a window button up from the window bar and drop it on a layout — left or right half,
/// a quarter, full screen — or on Close. Big targets, live highlight under the finger.
/// </summary>
public sealed class SnapOverlay : Grid
{
    sealed class Zone : Border
    {
        public SnapZone Kind;
        public bool IsClose;
    }

    readonly GlassPanel _panel = new() { CornerRadius = new CornerRadius(28), Padding = new Thickness(22, 18, 22, 20) };
    readonly TextBlock _title;
    readonly WrapPanel _zones = new() { HorizontalAlignment = HorizontalAlignment.Center };
    readonly Border _ghost;
    readonly TextBlock _ghostText;
    readonly Image _ghostIcon = new() { Width = 26, Height = 26, Margin = new Thickness(0, 0, 8, 0) };
    readonly List<Zone> _all = new();
    Zone? _hover;

    public bool IsOpen => Visibility == Visibility.Visible;
    public WindowInfo? Window { get; private set; }

    public SnapOverlay()
    {
        Visibility = Visibility.Collapsed;
        IsHitTestVisible = false; // the window bar keeps the pointer; we only follow it
        Background = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0));
        _panel.Background = Theme.GlassStrong;
        _panel.BorderBrush = Theme.GlassStroke;
        _panel.BorderThickness = new Thickness(1);
        _panel.HorizontalAlignment = HorizontalAlignment.Center;
        _panel.VerticalAlignment = VerticalAlignment.Top;
        var stack = new StackPanel();
        _title = Ui.Text("Drop to snap", 18, Theme.Text, FontWeights.SemiBold);
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        _title.Margin = new Thickness(0, 0, 0, 14);
        stack.Children.Add(_title);
        stack.Children.Add(_zones);
        _panel.Child = stack;
        Children.Add(_panel);

        Add(SnapZone.LeftHalf, "Left half", new Rect(0, 0, 0.5, 1));
        Add(SnapZone.RightHalf, "Right half", new Rect(0.5, 0, 0.5, 1));
        Add(SnapZone.Maximize, "Full screen", new Rect(0, 0, 1, 1));
        Add(SnapZone.LeftThird, "Left third", new Rect(0, 0, 1 / 3.0, 1));
        Add(SnapZone.RightTwoThirds, "Right two-thirds", new Rect(1 / 3.0, 0, 2 / 3.0, 1));
        Add(SnapZone.TopLeft, "Top left", new Rect(0, 0, 0.5, 0.5));
        Add(SnapZone.TopRight, "Top right", new Rect(0.5, 0, 0.5, 0.5));
        Add(SnapZone.BottomLeft, "Bottom left", new Rect(0, 0.5, 0.5, 0.5));
        Add(SnapZone.BottomRight, "Bottom right", new Rect(0.5, 0.5, 0.5, 0.5));
        Add(default, "Close window", Rect.Empty, close: true);

        _ghostText = Ui.Text("", 14, Theme.Text, FontWeights.SemiBold);
        var gs = new StackPanel { Orientation = Orientation.Horizontal };
        gs.Children.Add(_ghostIcon);
        gs.Children.Add(_ghostText);
        _ghost = Ui.Glass(16);
        _ghost.Padding = new Thickness(12, 8, 14, 8);
        _ghost.MaxWidth = 280;
        _ghost.Child = gs;
        _ghost.HorizontalAlignment = HorizontalAlignment.Left;
        _ghost.VerticalAlignment = VerticalAlignment.Top;
        Children.Add(_ghost);
    }

    void Add(SnapZone kind, string label, Rect region, bool close = false)
    {
        const double W = 150, H = 92;
        var screen = new Grid { Width = W, Height = H };
        screen.Children.Add(new Rectangle { RadiusX = 8, RadiusY = 8, Stroke = Theme.SubText, StrokeThickness = 1.5, Fill = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)) });
        if (close)
        {
            var x = Ui.Icon(Glyph.Close, 30, Theme.Danger);
            screen.Children.Add(x);
        }
        else
        {
            var fill = new Rectangle
            {
                RadiusX = 6, RadiusY = 6, Fill = Theme.AccentBrush, Opacity = 0.85, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Width = Math.Max(4, region.Width * W - 8), Height = Math.Max(4, region.Height * H - 8), Margin = new Thickness(region.X * W + 4, region.Y * H + 4, 0, 0),
            };
            screen.Children.Add(fill);
        }
        var text = Ui.Text(label, 13, close ? Theme.Danger : Theme.Text);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.Margin = new Thickness(0, 6, 0, 0);
        var sp = new StackPanel();
        sp.Children.Add(screen);
        sp.Children.Add(text);
        var z = new Zone { Kind = kind, IsClose = close, Child = sp, Padding = new Thickness(10), Margin = new Thickness(6), CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(3), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent };
        AutomationProperties.SetName(z, label);
        _all.Add(z);
        _zones.Children.Add(z);
    }

    public void Begin(WindowInfo w, Point rootPoint, double hostWidth)
    {
        Window = w;
        _title.Text = "Drop to snap “" + (w.Title.Length > 40 ? w.Title[..40] + "…" : w.Title) + "”";
        _ghostText.Text = w.Title;
        _ghostIcon.Source = WindowService.Icon(w);
        _zones.MaxWidth = Math.Min(hostWidth - 80, 5 * 174);
        _panel.Margin = new Thickness(0, 90, 0, 0);
        Anim.Set(this, OpacityProperty, 0);
        Visibility = Visibility.Visible;
        Anim.Fade(this, 1, 140);
        _hover = null;
        foreach (var z in _all) Paint(z, false);
        Move(rootPoint);
    }

    public void Move(Point rootPoint)
    {
        _ghost.Margin = new Thickness(rootPoint.X - 40, rootPoint.Y - 50, 0, 0);
        Zone? hit = null;
        foreach (var z in _all)
        {
            var p = TranslatePoint(rootPoint, z);
            if (p.X >= 0 && p.Y >= 0 && p.X <= z.ActualWidth && p.Y <= z.ActualHeight) { hit = z; break; }
        }
        if (hit == _hover) return;
        if (_hover is not null) Paint(_hover, false);
        _hover = hit;
        if (hit is not null) Paint(hit, true);
    }

    void Paint(Zone z, bool on)
    {
        z.BorderBrush = on ? (z.IsClose ? Theme.Danger : Theme.AccentBrush) : Brushes.Transparent;
        z.Background = on ? Theme.Hover : Brushes.Transparent;
        Anim.Scale(z.RenderTransform as ScaleTransform ?? SetScale(z), on ? 1.06 : 1, 180, Anim.Spring);
    }

    static ScaleTransform SetScale(Zone z)
    {
        var s = new ScaleTransform(1, 1);
        z.RenderTransformOrigin = new Point(0.5, 0.5);
        z.RenderTransform = s;
        return s;
    }

    /// <summary>Ends the drag. Returns the chosen zone, "close", or nothing (dropped elsewhere / cancelled).</summary>
    public (SnapZone? zone, bool close) End(Point? rootPoint)
    {
        if (rootPoint is { } p) Move(p);
        var hit = rootPoint is null ? null : _hover;
        Anim.FadeOut(this, 120);
        if (hit is null) return (null, false);
        return hit.IsClose ? (null, true) : (hit.Kind, false);
    }
}
