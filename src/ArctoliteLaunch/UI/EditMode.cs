using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Arctolite.UI;

/// <summary>Bits shared by everything that can be rearranged in edit mode (top bar items, widgets): the jiggle and the minus badge.</summary>
public static class EditMode
{
    public static void Jiggle(RotateTransform rt, bool on, bool wiggle, double amplitude = 1.2)
    {
        if (on && wiggle && Anim.Active && !Anim.Reduced)
        {
            double amp = Anim.Amount(amplitude);
            rt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-amp, amp, TimeSpan.FromMilliseconds(130 + Random.Shared.Next(40)))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Anim.EaseInOut,
                BeginTime = TimeSpan.FromMilliseconds(Random.Shared.Next(120)),
            });
        }
        else
        {
            rt.BeginAnimation(RotateTransform.AngleProperty, null);
            rt.Angle = 0;
        }
    }

    /// <summary>The round "−" badge in the top-left corner; tapping it calls <paramref name="remove"/>.</summary>
    public static GlassPanel MinusBadge(string name, Action remove, double size = 26)
    {
        var b = new GlassPanel
        {
            SampleBackdrop = false, Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
            Background = Theme.GlassStrong, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(-size * 0.35, -size * 0.35, 0, 0), Visibility = Visibility.Collapsed,
            Child = Ui.Icon(Glyph.Minus, size * 0.46), Cursor = Cursors.Hand,
        };
        AutomationProperties.SetName(b, "Remove " + name);
        b.MouseLeftButtonDown += (_, e) => e.Handled = true;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; remove(); };
        System.Windows.Controls.Panel.SetZIndex(b, 10);
        return b;
    }

    /// <summary>A see-through picture of an element that follows the finger while it's dragged.</summary>
    public static FrameworkElement Ghost(FrameworkElement of, double scale = 1.06)
    {
        var r = new System.Windows.Shapes.Rectangle
        {
            Width = Math.Max(1, of.ActualWidth), Height = Math.Max(1, of.ActualHeight),
            Fill = new VisualBrush(of) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
            Opacity = 0.92, IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(scale, scale),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.35 },
        };
        return r;
    }
}
