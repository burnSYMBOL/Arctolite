using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Arctolite.Core.Apps.Reader;

namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// The page curl, without shaders: a picture of the page as it was is laid over the new one, and a fold line moves
/// across it; past the fold the page's back (a faint mirror of it under paper colour) lies over it, with soft shadows
/// at the fold. A backward turn is the same thing in a mirror. Everything is this class's own brushes.
/// </summary>
public static class PageTurner
{
    const double DurationMs = 560;

    /// <summary>A picture of an element as it looks now (null when it isn't laid out).</summary>
    public static BitmapSource? Capture(FrameworkElement e)
    {
        if (e.ActualWidth < 2 || e.ActualHeight < 2) return null;
        var dpi = VisualTreeHelper.GetDpi(e);
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(e.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(e.ActualHeight * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawRectangle(new VisualBrush(e), null, new Rect(0, 0, e.ActualWidth, e.ActualHeight));
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>
    /// Whether curls (and the comic camera) should move: Arctolite's own Animations and Reduce motion switches decide,
    /// not Windows' "Animation effects" (which <see cref="Anim.Reduced"/> also follows and many laptops have off).
    /// </summary>
    public static bool CanAnimate => GuidedCamera.MotionFor(Anim.Enabled, ReduceMotion) == GuidedMotion.Glide;

    /// <summary>Arctolite's own Reduce motion switch (Settings › Animations).</summary>
    public static bool ReduceMotion => Theme.Last?.Animations.ReducedMotion ?? false;

    /// <summary>
    /// Shows <paramref name="old"/> over <paramref name="host"/> at once (call before the page underneath changes),
    /// and returns a function that starts the curl (forward when <paramref name="dir"/> &gt; 0).
    /// </summary>
    public static Action Cover(Grid host, BitmapSource old, int dir, Color paper)
    {
        double w = host.ActualWidth, h = host.ActualHeight;
        var layer = new Canvas { IsHitTestVisible = false, Width = w, Height = h, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true };
        Panel.SetZIndex(layer, 50);
        Grid.SetRowSpan(layer, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(layer, Math.Max(1, host.ColumnDefinitions.Count));

        // The flat front of the old page.
        var front = new Image { Source = old, Width = w, Height = h, Stretch = Stretch.Fill };
        var frontClip = new RectangleGeometry(new Rect(0, 0, w, h));
        front.Clip = frontClip;
        // The shadow the turning page casts on the next one (just past the fold).
        var shadowBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        var shadowStop = new GradientStop(Color.FromArgb(0, 0, 0, 0), 0);
        shadowBrush.GradientStops.Add(shadowStop);
        shadowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
        var shadow = new Rectangle { Height = h, Width = 60, Fill = shadowBrush };
        // The back of the turned part: the page mirrored at the fold, under paper colour, darker near the fold.
        var backImg = new Image { Source = old, Width = w, Height = h, Stretch = Stretch.Fill, Opacity = 0.18 };
        var paperRect = new Rectangle { Width = w, Height = h, Fill = new SolidColorBrush(paper), Opacity = 0.9 };
        var foldShade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        foldShade.GradientStops.Add(new GradientStop(Color.FromArgb(0x55, 0, 0, 0), 0));
        foldShade.GradientStops.Add(new GradientStop(Color.FromArgb(0x10, 0, 0, 0), 0.25));
        foldShade.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 0.6));
        foldShade.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, 0, 0, 0), 1));
        var shadeRect = new Rectangle { Width = w, Height = h, Fill = foldShade };
        var back = new Canvas { Width = w, Height = h };
        back.Children.Add(paperRect);
        back.Children.Add(backImg);
        back.Children.Add(shadeRect);
        var backClip = new RectangleGeometry(new Rect(0, 0, 0, h));
        back.Clip = backClip;
        var mirror = new MatrixTransform(-1, 0, 0, 1, 2 * w, 0);
        back.RenderTransform = mirror;

        layer.Children.Add(shadow);
        layer.Children.Add(front);
        layer.Children.Add(back);
        if (dir < 0)
        {
            // Backward: the whole thing in a mirror, with the page itself the right way round.
            layer.RenderTransform = new ScaleTransform(-1, 1, w / 2, 0);
            front.RenderTransform = new ScaleTransform(-1, 1, w / 2, 0);
        }
        host.Children.Add(layer);

        void Frame(double t)
        {
            var (fold, flat, dark) = PageCurlMath.At(t, w);
            // (Backward, the picture is mirrored back the right way round, so its flat part is on its right.)
            frontClip.Rect = dir < 0 ? new Rect(w - Math.Max(0, flat), 0, Math.Max(0, flat), h) : new Rect(0, 0, Math.Max(0, flat), h);
            // The back covers flat..fold on screen: in the mirrored canvas that's fold..(2·fold − flat).
            mirror.Matrix = new Matrix(-1, 0, 0, 1, 2 * fold, 0);
            backClip.Rect = new Rect(fold, 0, Math.Max(0, fold - flat), h);
            foldShade.StartPoint = new Point(fold / w, 0);
            foldShade.EndPoint = new Point(Math.Min(1, (2 * fold - flat) / w) + 0.0001, 0);
            foldShade.MappingMode = BrushMappingMode.RelativeToBoundingBox;
            Canvas.SetLeft(shadow, fold);
            shadow.Width = Math.Max(1, Math.Min(80, w - fold));
            shadowStop.Color = Color.FromArgb((byte)(dark * 255), 0, 0, 0);
        }
        Frame(0);

        return () =>
        {
            var sw = Stopwatch.StartNew();
            void Tick(object? s, EventArgs e)
            {
                double t = sw.Elapsed.TotalMilliseconds / (DurationMs / Math.Max(0.25, Anim.Speed));
                if (t >= 1 || !layer.IsLoaded && sw.ElapsedMilliseconds > 100)
                {
                    CompositionTarget.Rendering -= Tick;
                    host.Children.Remove(layer);
                    return;
                }
                Frame(t);
            }
            CompositionTarget.Rendering += Tick;
        };
    }

    /// <summary>Curls an element's current look away while <paramref name="change"/> puts the new page underneath.</summary>
    public static void Curl(Grid host, FrameworkElement page, int dir, Color paper, Action change)
    {
        var old = CanAnimate ? Capture(page) : null;
        if (old is null) { change(); return; }
        var start = Cover(host, old, dir, paper);
        change();
        // Let the new page lay out before the old one curls off it.
        host.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, start);
    }
}
