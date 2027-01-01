using System.Windows.Input;
using Avalonia.Animation.Easings;

// WPF's names on Avalonia's types (extension properties and small stand-ins), so the Windows apps' source compiles here
// with few changes. Only what the seven apps use. New Mac code may use Avalonia's own names.

namespace Arctolite.Wpf
{
    public enum Visibility { Visible, Hidden, Collapsed }
    public enum PanningMode { None, VerticalOnly, HorizontalOnly, Both, VerticalFirst, HorizontalFirst }
    public enum Duration0 { }

    public static class FontWeights
    {
        public static readonly FontWeight Thin = FontWeight.Thin, Light = FontWeight.Light, Normal = FontWeight.Normal, Regular = FontWeight.Normal, Medium = FontWeight.Medium,
            SemiBold = FontWeight.SemiBold, Bold = FontWeight.Bold, ExtraBold = FontWeight.ExtraBold, Black = FontWeight.Black;
    }
    public static class FontStyles { public static readonly FontStyle Normal = FontStyle.Normal, Italic = FontStyle.Italic; }
    public static class Cursors
    {
        static Cursor C(StandardCursorType t) => new(t);
        public static readonly Cursor Hand = C(StandardCursorType.Hand), Arrow = C(StandardCursorType.Arrow), IBeam = C(StandardCursorType.Ibeam), None = C(StandardCursorType.None),
            SizeAll = C(StandardCursorType.SizeAll), SizeWE = C(StandardCursorType.SizeWestEast), SizeNS = C(StandardCursorType.SizeNorthSouth), Cross = C(StandardCursorType.Cross), Wait = C(StandardCursorType.Wait);
    }
    /// <summary>The modifier keys held right now (kept by the app's windows).</summary>
    public static class Keyboard { public static KeyModifiers Modifiers { get; internal set; } }

    public static class WpfNames
    {
        // Hidden keeps its place in the layout, like in WPF.
        static readonly AttachedProperty<bool> HiddenProperty = AvaloniaProperty.RegisterAttached<Control, bool>("WpfHidden", typeof(WpfNames));
        static readonly AttachedProperty<double> HiddenOpacityProperty = AvaloniaProperty.RegisterAttached<Control, double>("WpfHiddenOpacity", typeof(WpfNames), 1);

        extension(Control c)
        {
            public Visibility Visibility
            {
                get => !c.IsVisible ? Visibility.Collapsed : c.GetValue(HiddenProperty) ? Visibility.Hidden : Visibility.Visible;
                set
                {
                    bool was = c.GetValue(HiddenProperty), hide = value == Visibility.Hidden;
                    if (hide && !was) { c.SetValue(HiddenOpacityProperty, c.Opacity); c.Opacity = 0; c.IsHitTestVisible = false; }
                    else if (!hide && was) { c.Opacity = c.GetValue(HiddenOpacityProperty); c.IsHitTestVisible = true; }
                    c.SetValue(HiddenProperty, hide);
                    c.IsVisible = value != Visibility.Collapsed;
                }
            }
            public double ActualWidth => c.Bounds.Width;
            public double ActualHeight => c.Bounds.Height;
            public Size RenderSize => c.Bounds.Size;
            public object? ToolTip { get => Avalonia.Controls.ToolTip.GetTip(c); set => Avalonia.Controls.ToolTip.SetTip(c, value); }
            public object? FocusVisualStyle { get => null; set { } }
            public bool SnapsToDevicePixels { get => true; set { } }
            public bool IsManipulationEnabled { get => false; set { } }
            public bool IsKeyboardFocused => c.IsFocused;
            public bool IsMouseOver => c.IsPointerOver;
            /// <summary>A point in this control as one in <paramref name="to"/> (0,0 when they aren't on screen together).</summary>
            public Point PointTo(Point p, Visual to) => c.TranslatePoint(p, to) ?? default;
            /// <summary>A left click or tap that ends on the control.</summary>
            public void OnClick(Action act) => c.PointerReleased += (_, e) =>
            {
                if (e.Handled || e.InitialPressMouseButton != MouseButton.Left) return;
                var p = e.GetPosition(c);
                if (p.X < 0 || p.Y < 0 || p.X > c.Bounds.Width || p.Y > c.Bounds.Height) return;
                e.Handled = true; act();
            };
            public void OnRightClick(Action act) => c.PointerReleased += (_, e) => { if (!e.Handled && e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; act(); } };
            /// <summary>Sees keys before the control's children do (WPF's PreviewKeyDown).</summary>
            public void OnPreviewKeyDown(EventHandler<KeyEventArgs> h) => c.AddHandler(InputElement.KeyDownEvent, h, RoutingStrategies.Tunnel);
            public void OnPreviewPointerPressed(EventHandler<PointerPressedEventArgs> h) => c.AddHandler(InputElement.PointerPressedEvent, h, RoutingStrategies.Tunnel);
        }
        extension(ScrollViewer s)
        {
            public PanningMode PanningMode { get => PanningMode.Both; set { } }
            public bool CanContentScroll { get => false; set { } }
            public double VerticalOffset => s.Offset.Y;
            public double HorizontalOffset => s.Offset.X;
            public double ViewportHeight => s.Viewport.Height;
            public double ViewportWidth => s.Viewport.Width;
            public double ExtentHeight => s.Extent.Height;
            public double ExtentWidth => s.Extent.Width;
            public double ScrollableHeight => Math.Max(0, s.Extent.Height - s.Viewport.Height);
            public double ScrollableWidth => Math.Max(0, s.Extent.Width - s.Viewport.Width);
            public void ScrollToVerticalOffset(double y) => s.Offset = new Vector(s.Offset.X, Math.Clamp(y, 0, Math.Max(0, s.Extent.Height - s.Viewport.Height)));
            public void ScrollToHorizontalOffset(double x) => s.Offset = new Vector(Math.Clamp(x, 0, Math.Max(0, s.Extent.Width - s.Viewport.Width)), s.Offset.Y);
            public void ScrollToTop() => s.Offset = new Vector(s.Offset.X, 0);
            public void ScrollToBottom() => s.Offset = new Vector(s.Offset.X, Math.Max(0, s.Extent.Height - s.Viewport.Height));
        }
        extension(Dispatcher d)
        {
            public void BeginInvoke(Action a) => d.Post(a);
            public void BeginInvoke(DispatcherPriority p, Action a) => d.Post(a, p);
            public void BeginInvoke(Action a, DispatcherPriority p) => d.Post(a, p);
        }
        extension(Bitmap b)
        {
            public int PixelWidth => b.PixelSize.Width;
            public int PixelHeight => b.PixelSize.Height;
            public void Freeze() { }
        }
        extension(AvaloniaObject o) { public void Freeze() { } public bool IsFrozen => false; }
        extension(Rect r)
        {
            public double Left => r.X; public double Top => r.Y;
        }
        extension(DrawingContext dc)
        {
            public void DrawRoundedRectangle(IBrush? fill, IPen? pen, Rect r, double rx, double ry) => dc.DrawRectangle(fill, pen, r, rx, ry);
        }
        extension(Window w)
        {
            public double Left { get => w.Position.X; set => w.Position = new PixelPoint((int)value, w.Position.Y); }
            public double Top { get => w.Position.Y; set => w.Position = new PixelPoint(w.Position.X, (int)value); }
        }
        extension(TextBox t)
        {
            public bool AcceptsReturn2 { get => t.AcceptsReturn; set => t.AcceptsReturn = value; }
            public void ScrollToEnd() => t.CaretIndex = t.Text?.Length ?? 0;
        }
    }

    /// <summary>Attached settings WPF has and Avalonia doesn't need.</summary>
    public static class RenderOptions2
    {
        public static void HighQuality(Control c) => Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(c, BitmapInterpolationMode.HighQuality);
    }
}

namespace Arctolite.UI
{
    /// <summary>Damped-spring easing with a slight overshoot (iPadOS-like), as on Windows.</summary>
    public sealed class SpringEase : Easing
    {
        public override double Ease(double t) { const double z = 6.5, w = 2 * Math.PI * 1.35; return t >= 1 ? 1 : (1 - Math.Exp(-z * t) * Math.Cos(w * t)) / (1 - Math.Exp(-z) * Math.Cos(w)); }
    }

    /// <summary>
    /// Every animation goes through here, as on Windows: short, one-off, interruptible, and instant with Reduce motion.
    /// One shared 60-a-second timer runs only while something moves; nothing ticks when idle.
    /// </summary>
    public static class Anim
    {
        public static bool Enabled { get; set; } = true;
        /// <summary>macOS' own "Reduce motion".</summary>
        public static bool Reduced { get; set; }
        public static bool LowPower { get; set; }
        public static bool Active => Enabled;
        public static readonly Easing EaseOut = new CubicEaseOut(), EaseInOut = new CubicEaseInOut(), EaseIn = new CubicEaseIn(), Decelerate = new QuinticEaseOut();
        static readonly Easing _spring = new SpringEase();
        public static Easing Spring => Reduced ? EaseOut : _spring;

        sealed class Run { public required AvaloniaObject O; public required AvaloniaProperty<double> P; public double From, To, Ms, Delay; public required Easing E; public Action? Done; public long At; }
        static readonly List<Run> Runs = new();
        static DispatcherTimer? _timer;

        public static void To(AvaloniaObject target, AvaloniaProperty dp, double to, double ms, Easing? ease = null, Action? done = null, double? from = null, double delayMs = 0)
        {
            var p = (AvaloniaProperty<double>)dp;
            Runs.RemoveAll(r => ReferenceEquals(r.O, target) && r.P == p);
            if (!Enabled || ms <= 0) { target.SetValue(p, to); done?.Invoke(); return; }
            double start = from ?? target.GetValue(p) as double? ?? 0; if (double.IsNaN(start)) start = to;
            if (from is { } f) target.SetValue(p, f);
            Runs.Add(new Run { O = target, P = p, From = start, To = to, Ms = Reduced ? Math.Min(ms, 120) : ms, Delay = delayMs, E = ease ?? EaseOut, Done = done, At = Environment.TickCount64 });
            if (_timer is null) { _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) }; _timer.Tick += (_, _) => Step(); }
            if (!_timer.IsEnabled) _timer.Start();
        }
        static void Step()
        {
            long now = Environment.TickCount64;
            foreach (var r in Runs.ToArray())
            {
                double t = (now - r.At - r.Delay) / r.Ms; if (t < 0) continue;
                if (!Runs.Contains(r)) continue;
                r.O.SetValue(r.P, t >= 1 ? r.To : r.From + (r.To - r.From) * r.E.Ease(t));
                if (t >= 1) { Runs.Remove(r); r.Done?.Invoke(); }
            }
            if (Runs.Count == 0) _timer!.Stop();
        }
        /// <summary>Jumps every running animation to its end (off-screen pictures).</summary>
        internal static void Finish() { foreach (var r in Runs.ToArray()) { Runs.Remove(r); r.O.SetValue(r.P, r.To); r.Done?.Invoke(); } _timer?.Stop(); }
        public static void Set(AvaloniaObject target, AvaloniaProperty dp, double value) { Runs.RemoveAll(r => ReferenceEquals(r.O, target) && r.P == dp); target.SetValue((AvaloniaProperty<double>)dp, value); }
        public static void Fade(Control e, double to, double ms = 180, Action? done = null, double delayMs = 0) => To(e, Visual.OpacityProperty, to, ms, EaseOut, done, null, delayMs);
        public static void FadeIn(Control e, double ms = 180) { e.IsVisible = true; To(e, Visual.OpacityProperty, 1, ms); }
        public static void FadeOut(Control e, double ms = 160, bool collapse = true) => To(e, Visual.OpacityProperty, 0, ms, EaseOut, () => { if (collapse && e.Opacity <= 0.01) e.IsVisible = false; });
        public static void Scale(ScaleTransform st, double to, double ms, Easing? ease = null, Action? done = null) { To(st, ScaleTransform.ScaleXProperty, to, ms, ease, done); To(st, ScaleTransform.ScaleYProperty, to, ms, ease); }
        public static double Amount(double v) => Reduced || !Enabled ? 0 : v;
    }
}
