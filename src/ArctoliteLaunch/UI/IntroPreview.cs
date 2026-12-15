using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.Edges;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Edges;

namespace Arctolite.UI;

/// <summary>
/// Live pictures for the intro's setting pages and the setup sheet: a little screen drawn from the current settings
/// (your wallpaper, its blur, the look and accent), redrawn and animated the moment a setting changes, so you see what
/// you're choosing. Home: the search bar, time and date and the window bar. Widgets: the date, weather and Now Playing, and their size. Edges:
/// the Arctolite Edges handles and Arctolite's own handle. Assist and Orbit: on or off. Center: its handle. Looks: the
/// look, accent and wallpaper blur.
/// Every brush here is the preview's own (animated in place); shared Theme brushes are never used, so nothing here can
/// be frozen by WPF or break Theme.Apply.
/// </summary>
internal static class IntroPreview
{
    /// <summary>The live picture for an intro topic, or null when that page has no settings to show.</summary>
    public static FrameworkElement? For(IntroTopic topic, ILauncherHost host)
    {
        try
        {
            LivePreview? p = topic switch
            {
                IntroTopic.Home => new HomePreview(host),
                IntroTopic.Widgets => new WidgetsPreview(host),
                IntroTopic.Edges => new EdgesPreview(host),
                IntroTopic.Assist => new AssistPreview(host),
                IntroTopic.Center => new CenterPreview(host),
                IntroTopic.Looks => new LooksPreview(host),
                _ => null,
            };
            if (p is not null) AutomationProperties.SetName(p, "Preview of your choices");
            return p;
        }
        catch (Exception ex)
        {
            Log.Warn($"Intro preview ({topic}): " + ex.Message);
            return null;
        }
    }

    // ───────────────────────────── the shared screen ─────────────────────────────

    abstract class LivePreview : Viewbox
    {
        protected const double W = 480, H = 320, SX = 40, SY = 24, SW = 400, SH = 260;
        protected const double Ms = 420;

        protected readonly ILauncherHost Host;
        protected readonly Canvas Root = new() { Width = W, Height = H, ClipToBounds = false };
        /// <summary>The screen's inside (400 × 260, rounded and clipped): draw here.</summary>
        protected readonly Canvas Screen = new() { Width = SW, Height = SH, ClipToBounds = true, Clip = new RectangleGeometry(new Rect(0, 0, SW, SH), 18, 18) };

        // The preview's own brushes, recoloured in place (animated) when the look or accent changes.
        protected readonly SolidColorBrush Glass = new(Color.FromArgb(0x55, 0x20, 0x24, 0x30));
        protected readonly SolidColorBrush GlassStrong = new(Color.FromArgb(0xD8, 0x1C, 0x20, 0x2A));
        protected readonly SolidColorBrush Rim = new(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        protected readonly SolidColorBrush Ink = new(Colors.White);
        protected readonly SolidColorBrush InkSoft = new(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF));
        protected readonly SolidColorBrush Accent = new(Color.FromRgb(0x15, 0xCE, 0xEB));
        readonly SolidColorBrush _wallFill = new(Color.FromRgb(0x23, 0x2B, 0x45));
        readonly SolidColorBrush _tint = new(Colors.Transparent);
        readonly Rectangle _wallRect;
        readonly Image _wall = new() { Width = SW + 24, Height = SH + 24, Stretch = Stretch.UniformToFill, Opacity = 0 };
        readonly BlurEffect _blur = new() { Radius = 0, RenderingBias = RenderingBias.Performance, KernelType = KernelType.Gaussian };
        readonly LinearGradientBrush _fallback = new(Color.FromRgb(0x23, 0x2B, 0x45), Color.FromRgb(0x3A, 0x2A, 0x55), 35);
        string? _wallKey;
        bool _ready, _pending, _subscribed;
        readonly List<(IAnimatable t, DependencyProperty dp)> _loops = new();

        protected LivePreview(ILauncherHost host)
        {
            Host = host;
            Stretch = Stretch.Uniform;
            Child = Root;
            Margin = new Thickness(12);
            MaxWidth = 760;
            MaxHeight = 520;
            IsHitTestVisible = false;
            // The frame, then the screen: wallpaper (a colour or gradient under the picture), its tint, then the page's drawing.
            Root.Children.Add(At(Box(SW + 12, SH + 12, 24, new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x0E, 0x16)), new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF))), SX - 6, SY - 6));
            _wallRect = new Rectangle { Width = SW, Height = SH, Fill = _wallFill };
            Screen.Children.Add(_wallRect);
            Screen.Children.Add(At(_wall, -12, -12)); // its blur (_blur) only while there is one: UpdateWallpaper
            Screen.Children.Add(new Rectangle { Width = SW, Height = SH, Fill = _tint });
            Root.Children.Add(At(Screen, SX, SY));
            Loaded += (_, _) =>
            {
                if (!_subscribed)
                {
                    _subscribed = true;
                    Host.Vm.Data.SettingsChanged += Soon;
                    EdgesApp.ConfigChanged += Soon;
                    EdgesApp.ConfigReloaded += Soon;
                }
                Soon();
                StartLoops();
            };
            Unloaded += (_, _) =>
            {
                if (_subscribed)
                {
                    _subscribed = false;
                    Host.Vm.Data.SettingsChanged -= Soon;
                    EdgesApp.ConfigChanged -= Soon;
                    EdgesApp.ConfigReloaded -= Soon;
                }
                StopLoops();
            };
            // 3.17: the endless motion stops while nobody can see it (minimised, covered, another page) and starts again when seen.
            Seen.PresenceWatch.Attach(this, seen => { if (seen) StartLoops(); else StopLoops(); });
        }

        protected AppSettings S => Host.Vm.Data.Settings;

        /// <summary>Redraws a moment after a change (several settings changed at once redraw once).</summary>
        void Soon()
        {
            if (_pending) return;
            _pending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                _pending = false;
                Refresh();
            });
        }

        /// <summary>Shows the current settings: instantly the first time, animated after that.</summary>
        protected void Refresh()
        {
            bool animate = _ready && Anim.Enabled;
            try
            {
                UpdateLook(animate);
                Update(animate);
            }
            catch (Exception ex) { Log.Warn("Intro preview: " + ex.Message); }
            _ready = true;
        }

        protected abstract void Update(bool animate);

        /// <summary>Gentle endless motion while on screen (only with full motion allowed).</summary>
        protected virtual void Loops() { }

        void StartLoops()
        {
            StopLoops();
            if (Anim.Enabled && !Anim.Reduced && !Anim.LowPower) Loops();
        }

        void StopLoops()
        {
            foreach (var (t, dp) in _loops) t.BeginAnimation(dp, null);
            _loops.Clear();
        }

        protected void Loop(IAnimatable t, DependencyProperty dp, AnimationTimeline a)
        {
            Timeline.SetDesiredFrameRate(a, 30);
            t.BeginAnimation(dp, a);
            _loops.Add((t, dp));
        }

        // ───────── look, accent and wallpaper ─────────

        /// <summary>The look actually drawn (Light, Dark or OLED black).</summary>
        protected AppLook Look => Looks.Resolve(LookForAll.Current(S));
        protected bool Dark => Look != AppLook.Light;

        void UpdateLook(bool animate)
        {
            var look = Look;
            bool oled = look == AppLook.Oled || S.Wallpaper.Mode == WallpaperMode.OledBlack;
            bool light = look == AppLook.Light;
            Tint(Glass, light ? Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF) : oled ? Color.FromArgb(0xE0, 0x0A, 0x0A, 0x0C) : Color.FromArgb(0x66, 0x20, 0x24, 0x30), animate);
            Tint(GlassStrong, light ? Color.FromArgb(0xEE, 0xF7, 0xF7, 0xFA) : oled ? Color.FromRgb(0x0E, 0x0E, 0x10) : Color.FromArgb(0xE6, 0x22, 0x26, 0x30), animate);
            Tint(Rim, light ? Color.FromArgb(0x40, 0x00, 0x00, 0x00) : Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF), animate);
            Tint(Ink, light ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Colors.White, animate);
            Tint(InkSoft, light ? Color.FromArgb(0xA0, 0x1C, 0x1C, 0x1E) : Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF), animate);
            Tint(Accent, Theme.ResolveAccent(S.General), animate);
            Tint(_tint, light ? Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x30, 0, 0, 0), animate);
            UpdateWallpaper(animate, oled);
        }

        void UpdateWallpaper(bool animate, bool oled)
        {
            var w = S.Wallpaper;
            string? path = null;
            Brush fill = _fallback;
            if (oled) { Tint(_wallFill, Colors.Black, animate); fill = _wallFill; }
            else switch (w.Mode)
            {
                case WallpaperMode.SolidColor:
                    Tint(_wallFill, Theme.Parse(w.SolidColor, Colors.Black), animate);
                    fill = _wallFill;
                    break;
                case WallpaperMode.Gradient:
                case WallpaperMode.DynamicGradient:
                    fill = new LinearGradientBrush(Theme.Parse(w.GradientStart, Colors.Navy), Theme.Parse(w.GradientEnd, Colors.Purple), w.GradientAngle);
                    break;
                case WallpaperMode.Video:
                    Tint(_wallFill, Color.FromRgb(0x18, 0x1C, 0x28), animate);
                    fill = _wallFill;
                    break;
                case WallpaperMode.Image when !string.IsNullOrEmpty(w.ImagePath) && System.IO.File.Exists(w.ImagePath):
                    path = w.ImagePath;
                    break;
                default: // the Windows wallpaper (sharp or blurred), a slideshow, Acrylic or Mica
                    path = SafeWallpaperPath();
                    break;
            }
            _wallRect.Fill = fill;
            if (path is null)
            {
                _wallKey = null;
                Fade(_wall, 0, animate);
            }
            else if (path != _wallKey)
            {
                _wallKey = path;
                _ = LoadWallpaper(path);
            }
            else Fade(_wall, 1, animate);
            // Blur scaled to the little screen (the real one is about five times wider).
            double blur = AccentUi.CanBlur(w) && w.Mode != WallpaperMode.WindowsWallpaper ? w.Blur : 0;
            double r = blur * SW / 1920 * 1.6;
            // No blur: no effect at all (even at radius 0 an effect re-renders the picture off screen on every frame the
            // preview's loops or the accent glows redraw around it).
            if (r > 0.05) _wall.Effect = _blur;
            if (animate) Anim.To(_blur, BlurEffect.RadiusProperty, r, 380, Anim.EaseOut, done: DropIdleBlur);
            else { Anim.Set(_blur, BlurEffect.RadiusProperty, r); DropIdleBlur(); }
        }

        void DropIdleBlur() { if (_blur.Radius <= 0.05) _wall.Effect = null; }

        static string? SafeWallpaperPath()
        {
            try { return SystemStatus.WindowsWallpaperPath(); }
            catch { return null; }
        }

        static readonly Dictionary<string, BitmapSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

        async Task LoadWallpaper(string path)
        {
            BitmapSource? img;
            if (!Cache.TryGetValue(path, out img))
            {
                img = await Task.Run(() =>
                {
                    try
                    {
                        var b = new BitmapImage();
                        b.BeginInit();
                        b.UriSource = new Uri(path);
                        b.DecodePixelWidth = 640; // a small screen: no need for more
                        b.CacheOption = BitmapCacheOption.OnLoad;
                        b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                        b.EndInit();
                        b.Freeze(); // its own bitmap, made on another thread
                        return (BitmapSource?)b;
                    }
                    catch (Exception ex) { Log.Info("Preview wallpaper: " + ex.Message); return null; }
                });
                Cache[path] = img;
            }
            if (_wallKey != path) return;
            _wall.Source = img;
            Fade(_wall, img is null ? 0 : 1, true);
        }

        // ───────── drawing and motion helpers ─────────

        protected static T At<T>(T e, double x, double y) where T : UIElement { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); return e; }

        protected static Rectangle Box(double w, double h, double r, Brush fill, Brush? stroke = null) =>
            new() { Width = w, Height = h, RadiusX = r, RadiusY = r, Fill = fill, Stroke = stroke, StrokeThickness = stroke is null ? 0 : 1.2 };

        protected static Ellipse Dot(double d, Brush fill, Brush? stroke = null) => new() { Width = d, Height = d, Fill = fill, Stroke = stroke, StrokeThickness = stroke is null ? 0 : 2 };

        protected TextBlock Label(string text, double size, Brush? fg = null, FontWeight? weight = null) => new()
        {
            Text = text, FontFamily = Theme.UiFont, FontSize = size, Foreground = fg ?? Ink, FontWeight = weight ?? FontWeights.SemiBold,
        };

        protected static TextBlock Glyphs(string glyph, double size, Brush fg) => new()
        {
            Text = glyph, FontFamily = Theme.IconFont, FontSize = size, Foreground = fg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };

        protected static readonly Color[] TileColors =
        {
            Color.FromRgb(0x4F, 0x8D, 0xFF), Color.FromRgb(0x34, 0xC7, 0x59), Color.FromRgb(0xFF, 0x95, 0x00), Color.FromRgb(0xFF, 0x2D, 0x55),
            Color.FromRgb(0xAF, 0x52, 0xDE), Color.FromRgb(0x00, 0xC7, 0xBE), Color.FromRgb(0xFF, 0xCC, 0x00), Color.FromRgb(0x5E, 0x5C, 0xE6),
        };

        protected static Grid Tile(double s, Color c)
        {
            var g = new Grid { Width = s, Height = s };
            var hi = Color.FromRgb((byte)(c.R + (255 - c.R) * 0.18), (byte)(c.G + (255 - c.G) * 0.18), (byte)(c.B + (255 - c.B) * 0.18));
            g.Children.Add(Box(s, s, s * 0.26, new LinearGradientBrush(hi, c, 90)));
            return g;
        }

        /// <summary>A grid of app tiles (columns × rows) in a canvas of its own.</summary>
        protected static Canvas Tiles(int cols, int rows, double size, double step, int seed = 0)
        {
            var c = new Canvas { Width = size + (cols - 1) * step, Height = size + (rows - 1) * step };
            for (int r = 0; r < rows; r++)
                for (int col = 0; col < cols; col++)
                    c.Children.Add(At(Tile(size, TileColors[(seed + r * cols + col) % TileColors.Length]), col * step, r * step));
            return c;
        }

        protected static void Move(UIElement e, double x, double y, bool animate)
        {
            if (animate)
            {
                Anim.To(e, Canvas.LeftProperty, x, Ms, Anim.Spring);
                Anim.To(e, Canvas.TopProperty, y, Ms, Anim.Spring);
            }
            else
            {
                Anim.Set(e, Canvas.LeftProperty, x);
                Anim.Set(e, Canvas.TopProperty, y);
            }
        }

        protected static void Resize(FrameworkElement e, double w, double h, bool animate)
        {
            if (animate)
            {
                Anim.To(e, WidthProperty, w, Ms, Anim.Spring);
                Anim.To(e, HeightProperty, h, Ms, Anim.Spring);
            }
            else
            {
                Anim.Set(e, WidthProperty, w);
                Anim.Set(e, HeightProperty, h);
            }
        }

        protected static void Fade(UIElement e, double to, bool animate)
        {
            if (animate) Anim.To(e, OpacityProperty, to, 260, Anim.EaseOut);
            else Anim.Set(e, OpacityProperty, to);
        }

        protected static void Scale(ScaleTransform st, double to, bool animate)
        {
            if (animate) Anim.Scale(st, to, Ms, Anim.Spring);
            else { Anim.Set(st, ScaleTransform.ScaleXProperty, to); Anim.Set(st, ScaleTransform.ScaleYProperty, to); }
        }

        /// <summary>Recolours one of the preview's own brushes (a short colour animation).</summary>
        protected static void Tint(SolidColorBrush b, Color c, bool animate)
        {
            if (b.Color == c && !b.HasAnimatedProperties) return;
            if (animate && Anim.Enabled)
                b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(c, Anim.D(320)) { EasingFunction = Anim.EaseOut }, HandoffBehavior.SnapshotAndReplace);
            else
            {
                b.BeginAnimation(SolidColorBrush.ColorProperty, null);
                b.Color = c;
            }
        }

        /// <summary>A rounded "Off" chip, shown over something that's switched off.</summary>
        protected Border OffChip(string text = "Off")
        {
            var t = Label(text, 11, Ink);
            t.Margin = new Thickness(10, 3, 10, 3);
            return new Border { CornerRadius = new CornerRadius(10), Background = GlassStrong, BorderBrush = Rim, BorderThickness = new Thickness(1), Child = t, Opacity = 0 };
        }
    }

    // ───────────────────────────── Home screen ─────────────────────────────

    sealed class HomePreview : LivePreview
    {
        readonly StackPanel _clock = new();
        readonly TextBlock _time, _date;
        readonly Grid _search = new() { Width = 170, Height = 24 };
        readonly Border _bar;
        readonly WrapPanel _barItems = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly Canvas _tiles = Tiles(5, 3, 36, 52);
        readonly ScaleTransform _tilesScale = new(1, 1);

        public HomePreview(ILauncherHost host) : base(host)
        {
            _time = Label("9:41", 22, Ink, FontWeights.Light);
            _date = Label("Tuesday 12 May", 9, InkSoft, FontWeights.Normal);
            _clock.Children.Add(_time);
            _clock.Children.Add(_date);
            Screen.Children.Add(At(_clock, 14, 8));
            _search.Children.Add(Box(170, 24, 12, Glass, Rim));
            var g = Glyphs(Glyph.Search, 11, InkSoft);
            g.HorizontalAlignment = HorizontalAlignment.Left;
            g.Margin = new Thickness(9, 0, 0, 0);
            _search.Children.Add(g);
            var sl = Label("Search", 10, InkSoft, FontWeights.Normal);
            sl.VerticalAlignment = VerticalAlignment.Center;
            sl.Margin = new Thickness(28, 0, 0, 0);
            _search.Children.Add(sl);
            Screen.Children.Add(At(_search, 115, 12));
            _tiles.RenderTransform = _tilesScale;
            Screen.Children.Add(At(_tiles, 70, 60));
            for (int i = 0; i < 3; i++)
            {
                var b = Box(20, 14, 4, new SolidColorBrush(TileColors[i * 2 % TileColors.Length]));
                b.Margin = new Thickness(3);
                _barItems.Children.Add(b);
            }
            _bar = new Border { CornerRadius = new CornerRadius(10), Background = Glass, BorderBrush = Rim, BorderThickness = new Thickness(1), Child = _barItems, Width = 110, Height = 26 };
            Screen.Children.Add(At(_bar, 145, 226));
            Refresh();
        }

        protected override void Update(bool animate)
        {
            var l = S.Layout;
            Fade(_time, l.ShowClock ? 1 : 0, animate);
            Fade(_date, l.ShowDate ? 1 : 0, animate);
            bool clock = l.ShowClock || l.ShowDate;
            bool bar = l.ShowTaskStrip;
            var side = l.TaskStripSide;
            bool barTop = bar && side == WindowBarSide.Top, barBottom = bar && side == WindowBarSide.Bottom;
            bool barLeft = bar && side == WindowBarSide.Left, barRight = bar && side == WindowBarSide.Right;

            // The window bar along its edge.
            double bw, bh, bx, by;
            if (barLeft || barRight) { bw = 30; bh = 110; bx = barLeft ? 6 : SW - 36; by = (SH - bh) / 2 + 6; }
            else { bw = 110; bh = 28; bx = (SW - bw) / 2; by = barTop ? 6 : SH - 34; }
            Resize(_bar, bw, bh, animate);
            Move(_bar, bx, by, animate);
            Fade(_bar, bar ? 1 : 0, animate);
            _barItems.Width = bw - 4;

            // The search bar at the top (under a top window bar) or the bottom (above a bottom one), or hidden.
            double sTop = 12 + (barTop ? 34 : 0), sBottom = SH - 24 - 12 - (barBottom ? 34 : 0);
            double sLeft = (SW - 170) / 2 + (clock && !barTop ? 30 : 0) + (barLeft ? 14 : 0) - (barRight ? 14 : 0);
            Move(_search, sLeft, l.SearchBar == BarPosition.Bottom ? sBottom : sTop, animate);
            Fade(_search, l.SearchBar == BarPosition.Hidden ? 0 : 1, animate);
            Move(_clock, 14 + (barLeft ? 36 : 0), 8 + (barTop ? 34 : 0), animate);

            // The apps fill what's left.
            double top = 12 + (barTop ? 34 : 0) + (clock || l.SearchBar == BarPosition.Top ? 40 : 0);
            double bottom = SH - 14 - (barBottom ? 34 : 0) - (l.SearchBar == BarPosition.Bottom ? 34 : 0);
            double left = 14 + (barLeft ? 36 : 0), right = SW - 14 - (barRight ? 36 : 0);
            double s = Math.Min(1.1, Math.Min((right - left) / _tiles.Width, (bottom - top) / _tiles.Height));
            Scale(_tilesScale, s, animate);
            Move(_tiles, left + (right - left - _tiles.Width * s) / 2, top + (bottom - top - _tiles.Height * s) / 2, animate);
        }
    }

    // ───────────────────────────── Widgets ─────────────────────────────

    sealed class WidgetsPreview : LivePreview
    {
        readonly Canvas _widgets = new() { Width = 120, Height = 196 };
        readonly ScaleTransform _scale = new(1, 1);
        readonly Canvas _tiles = Tiles(4, 3, 38, 56, 3);
        readonly Border _off;
        readonly TextBlock _size;
        readonly Grid _cal, _wx;
        readonly Border _np;

        public WidgetsPreview(ILauncherHost host) : base(host)
        {
            // Calendar and weather, stacked on the left; they grow and shrink together from their top-left corner.
            var cal = _cal = new Grid { Width = 120, Height = 112 };
            cal.Children.Add(Box(120, 112, 18, Glass, Rim));
            var ct = new StackPanel { Margin = new Thickness(12, 10, 0, 0) };
            ct.Children.Add(Label("TUESDAY", 9, new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A))));
            ct.Children.Add(Label("12", 40, Ink, FontWeights.Light));
            ct.Children.Add(Label("No events today", 9, InkSoft, FontWeights.Normal));
            cal.Children.Add(ct);
            _widgets.Children.Add(cal);
            var wx = _wx = new Grid { Width = 120, Height = 74 };
            wx.Children.Add(Box(120, 74, 18, new LinearGradientBrush(Color.FromRgb(0x3E, 0x8E, 0xF0), Color.FromRgb(0x2A, 0x5C, 0xC8), 90)));
            wx.Children.Add(new Canvas { Children = { At(Dot(22, new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00))), 86, 10) } });
            var wt = new StackPanel { Margin = new Thickness(12, 8, 0, 0) };
            wt.Children.Add(Label("Oslo", 10, Brushes.White));
            wt.Children.Add(Label("21°", 24, Brushes.White, FontWeights.Light));
            wx.Children.Add(wt);
            _widgets.Children.Add(At(wx, 0, 122));
            _widgets.RenderTransform = _scale;
            Screen.Children.Add(At(_widgets, 16, 18));
            Screen.Children.Add(At(_tiles, 170, 40));
            // Now Playing: a little player in the top-right corner.
            var np = new StackPanel { Orientation = Orientation.Horizontal };
            np.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.FromRgb(0x1D, 0xB9, 0x54)), Margin = new Thickness(0, 0, 8, 0) });
            np.Children.Add(Label("Now Playing", 10, Ink));
            np.Children.Add(Label("  ▶  ⏭", 10, Ink));
            _np = new Border { CornerRadius = new CornerRadius(13), Background = GlassStrong, BorderBrush = Rim, BorderThickness = new Thickness(1), Padding = new Thickness(6, 4, 10, 4), Child = np };
            Screen.Children.Add(At(_np, SW - 166, 8));
            _off = OffChip("Widgets off");
            Screen.Children.Add(At(_off, 30, 112));
            _size = Label("", 11, Ink);
            var sizeChip = new Border { CornerRadius = new CornerRadius(10), Background = GlassStrong, BorderBrush = Rim, BorderThickness = new Thickness(1), Child = _size, Padding = new Thickness(10, 3, 10, 3) };
            Screen.Children.Add(At(sizeChip, SW - 110, SH - 30));
            Refresh();
        }

        protected override void Update(bool animate)
        {
            var w = S.Widgets;
            // Exaggerated a little so Smaller and Larger are easy to tell apart on a small picture.
            double s = Math.Clamp(1 + (w.Scale - 1) * 1.6, 0.7, 1.35);
            Scale(_scale, w.Enabled ? s : 0.85, animate);
            bool cal = IntroWidgets.IsOn(w, WidgetKind.Calendar), wx = IntroWidgets.IsOn(w, WidgetKind.Weather);
            bool any = w.Enabled && w.Items.Count > 0;
            Fade(_widgets, any ? 1 : 0.0, animate);
            Fade(_cal, cal ? 1 : 0.15, animate);
            Fade(_wx, wx ? 1 : 0.15, animate);
            Fade(_np, IntroWidgets.IsOn(w, WidgetKind.NowPlaying) ? 1 : 0, animate);
            Fade(_off, any ? 0 : 1, animate);
            // The apps make room for the widgets, or take the whole screen without them.
            double x = w.Enabled ? 16 + 120 * s + 22 : (SW - _tiles.Width) / 2;
            Move(_tiles, Math.Min(x, SW - _tiles.Width - 8), 40, animate);
            _size.Text = !w.Enabled ? "Off" : w.Scale < 0.95 ? "Smaller" : w.Scale > 1.05 ? "Larger" : "Normal";
        }
    }

    // ───────────────────────────── Edges ─────────────────────────────

    sealed class EdgesPreview : LivePreview
    {
        readonly Dictionary<EdgeSide, Rectangle> _bars = new();
        readonly Rectangle _launcher;
        readonly Border _tag, _off;

        public EdgesPreview(ILauncherHost host) : base(host)
        {
            try { EdgesApp.Init(); } catch (Exception ex) { Log.Info("Edges preview: " + ex.Message); }
            // Any app in the middle.
            var win = new Canvas { Width = 210, Height = 150 };
            win.Children.Add(Box(210, 150, 12, Glass, Rim));
            win.Children.Add(Box(210, 22, 12, GlassStrong));
            for (int i = 0; i < 4; i++) win.Children.Add(At(Box(150 - i * 22, 6, 3, InkSoft), 16, 40 + i * 20));
            Screen.Children.Add(At(win, 95, 55));
            foreach (var side in new[] { EdgeSide.Left, EdgeSide.Right, EdgeSide.Top, EdgeSide.Bottom })
            {
                var r = new Rectangle { RadiusX = 3, RadiusY = 3, Fill = Ink, Opacity = 0, Width = 6, Height = 6 };
                _bars[side] = r;
                Screen.Children.Add(r);
            }
            // Arctolite's own handle: in the accent colour, so it's easy to tell from the Edges handles.
            _launcher = new Rectangle { Width = 8, Height = 56, RadiusX = 4, RadiusY = 4, Fill = Accent, Opacity = 0 };
            Screen.Children.Add(At(_launcher, 2, 102));
            _tag = new Border { CornerRadius = new CornerRadius(8), Background = GlassStrong, Padding = new Thickness(7, 2, 7, 2), Child = Label(Brand.Name, 10, Ink), Opacity = 0 };
            Screen.Children.Add(At(_tag, 14, 120));
            _off = OffChip("Edge handles off");
            Screen.Children.Add(At(_off, 145, 18));
            Refresh();
        }

        protected override void Update(bool animate)
        {
            var c = EdgesApp.Config;
            bool on = c.Enabled && c.Handles.Any(h => h.Enabled);
            foreach (var (side, bar) in _bars)
            {
                var h = on ? c.Handles.FirstOrDefault(x => x.Enabled && x.Side == side) : null;
                if (h is null) { Fade(bar, 0, animate); continue; }
                bool vertical = side is EdgeSide.Left or EdgeSide.Right;
                double edge = vertical ? SH : SW;
                double len = Math.Clamp(h.Length, 5, 100) / 100 * edge, mid = Math.Clamp(h.Position, 0, 100) / 100 * edge;
                double start = Math.Clamp(mid - len / 2, 4, edge - len - 4);
                Resize(bar, vertical ? 6 : len, vertical ? len : 6, animate);
                Move(bar, side switch { EdgeSide.Left => 3, EdgeSide.Right => SW - 9, _ => start }, side switch { EdgeSide.Top => 3, EdgeSide.Bottom => SH - 9, _ => start }, animate);
                Fade(bar, 0.85, animate);
            }
            Fade(_off, on ? 0 : 1, animate);
            // Arctolite's handle: a little inside the Edges handle on the same side, so both show.
            var spot = S.Gestures.EdgeHandle;
            bool shown = spot is EdgeHandle.Left or EdgeHandle.Right or EdgeHandle.Top;
            bool right = spot == EdgeHandle.Right;
            Move(_launcher, right ? SW - 22 : 14, (SH - 56) / 2, animate);
            Fade(_launcher, shown ? 1 : 0, animate);
            Move(_tag, right ? SW - 100 : 28, (SH - 20) / 2, animate);
            Fade(_tag, shown ? 1 : 0, animate);
        }
    }

    // ───────────────────────────── Assist and Orbit ─────────────────────────────

    sealed class AssistPreview : LivePreview
    {
        readonly Canvas _orbit = new() { Width = 0, Height = 0 };
        readonly RotateTransform _spin = new();
        readonly Grid _assist = new() { Width = 50, Height = 50 };
        readonly Border _orbitOff, _assistOff;
        const double Cx = 160, Cy = 132, R = 72;

        public AssistPreview(ILauncherHost host) : base(host)
        {
            _orbit.RenderTransform = _spin;
            string[] glyphs = { Glyph.Search, Glyph.Picture, Glyph.Volume, Glyph.Settings, Glyph.Home, Glyph.Center };
            for (int i = 0; i < glyphs.Length; i++)
            {
                double a = i * Math.PI * 2 / glyphs.Length - Math.PI / 2;
                var slice = new Grid { Width = 40, Height = 40 };
                slice.Children.Add(Dot(40, new SolidColorBrush(TileColors[i]), Rim));
                slice.Children.Add(Glyphs(glyphs[i], 16, Brushes.White));
                _orbit.Children.Add(At(slice, Math.Cos(a) * R - 20, Math.Sin(a) * R - 20));
            }
            Screen.Children.Add(At(Dot(R * 2 + 8, Brushes.Transparent, Rim), Cx - R - 4, Cy - R - 4));
            Screen.Children.Add(At(_orbit, Cx, Cy));
            var finger = new Grid { Width = 34, Height = 34 };
            finger.Children.Add(Dot(34, new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)), new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF))));
            Screen.Children.Add(At(finger, Cx - 17, Cy - 17));
            _assist.Children.Add(Dot(50, Glass, Rim));
            var core = Dot(22, Accent);
            core.HorizontalAlignment = HorizontalAlignment.Center;
            core.VerticalAlignment = VerticalAlignment.Center;
            _assist.Children.Add(core);
            Screen.Children.Add(At(_assist, 318, 150));
            Screen.Children.Add(At(Label("Orbit", 12, Ink), Cx - 16, Cy + R + 26));
            Screen.Children.Add(At(Label("Assist", 12, Ink), 322, 206));
            _orbitOff = OffChip();
            _assistOff = OffChip();
            Screen.Children.Add(At(_orbitOff, Cx - 18, Cy - 11));
            Screen.Children.Add(At(_assistOff, 324, 165));
            Refresh();
        }

        protected override void Update(bool animate)
        {
            var c = EdgesApp.Config;
            bool orbit = c.Enabled && c.Orbit.Enabled, assist = c.Enabled && c.Assist.Enabled;
            Fade(_orbit, orbit ? 1 : 0.18, animate);
            Fade(_assist, assist ? 1 : 0.18, animate);
            Fade(_orbitOff, orbit ? 0 : 1, animate);
            Fade(_assistOff, assist ? 0 : 1, animate);
        }

        protected override void Loops()
        {
            Loop(_spin, RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(24)) { RepeatBehavior = RepeatBehavior.Forever });
        }
    }

    // ───────────────────────────── Arctolite Center ─────────────────────────────

    sealed class CenterPreview : LivePreview
    {
        readonly Rectangle _handle = new() { Width = 64, Height = 7, RadiusX = 3.5, RadiusY = 3.5 };
        readonly Canvas _panel = new() { Width = 200, Height = 150 };
        readonly Border _off;

        public CenterPreview(ILauncherHost host) : base(host)
        {
            _handle.Fill = Ink;
            Screen.Children.Add(At(_handle, (SW - 64) / 2, 4));
            _panel.Children.Add(Box(200, 150, 20, GlassStrong, Rim));
            (string g, bool on)[] toggles = { (Glyph.Wifi, true), (Glyph.Bluetooth, true), (Glyph.Sleep, false), (Glyph.Brightness, false) };
            for (int i = 0; i < toggles.Length; i++)
            {
                var t = new Grid { Width = 38, Height = 38 };
                t.Children.Add(Dot(38, toggles[i].on ? Accent : Glass, Rim));
                t.Children.Add(Glyphs(toggles[i].g, 15, toggles[i].on ? Brushes.White : Ink));
                _panel.Children.Add(At(t, 14 + i * 46, 14));
            }
            for (int i = 0; i < 2; i++)
            {
                _panel.Children.Add(At(Box(172, 24, 12, Glass), 14, 66 + i * 34));
                _panel.Children.Add(At(Box(i == 0 ? 110 : 76, 24, 12, Ink), 14, 66 + i * 34));
            }
            Screen.Children.Add(At(_panel, (SW - 200) / 2, 18));
            _off = OffChip("Arctolite Center off");
            Screen.Children.Add(At(_off, 140, 110));
            Refresh();
        }

        protected override void Update(bool animate)
        {
            var g = S.Gestures;
            bool on = g.GlassCenter;
            bool handle = on && g.GlassCenterHandle != CenterHandlePosition.Off;
            double f = g.GlassCenterHandle switch { CenterHandlePosition.TopLeft => 0.12, CenterHandlePosition.TopRight => 0.88, _ => 0.5 };
            double hx = Math.Clamp(f * SW - 32, 8, SW - 72);
            Move(_handle, hx, 4, animate);
            Fade(_handle, handle ? 1 : 0, animate);
            // The panel comes down under its handle.
            double px = Math.Clamp(hx + 32 - 100, 10, SW - 210);
            Move(_panel, px, on ? 18 : -170, animate);
            Fade(_panel, on ? 1 : 0, animate);
            Fade(_off, on ? 0 : 1, animate);
        }
    }

    // ───────────────────────────── Looks ─────────────────────────────

    sealed class LooksPreview : LivePreview
    {
        readonly TextBlock _lookName, _blurName;
        readonly Ellipse _knob;
        readonly Rectangle _fill;

        public LooksPreview(ILauncherHost host) : base(host)
        {
            // A settings-like card: a switch, a slider and a button in the accent, on the look's own surface.
            var card = new Canvas { Width = 250, Height = 176 };
            card.Children.Add(Box(250, 176, 20, GlassStrong, Rim));
            _lookName = Label("", 15, Ink);
            card.Children.Add(At(_lookName, 18, 14));
            card.Children.Add(At(Label("Wi-Fi", 12, Ink, FontWeights.Normal), 18, 50));
            card.Children.Add(At(Box(48, 28, 14, Accent), 182, 46));
            _knob = Dot(22, Brushes.White);
            card.Children.Add(At(_knob, 205, 49));
            card.Children.Add(At(Label("Brightness", 12, Ink, FontWeights.Normal), 18, 88));
            card.Children.Add(At(Box(214, 6, 3, Glass), 18, 112));
            _fill = Box(140, 6, 3, Accent);
            card.Children.Add(At(_fill, 18, 112));
            card.Children.Add(At(Dot(16, Brushes.White), 150, 107));
            var button = new Grid { Width = 214, Height = 32 };
            button.Children.Add(Box(214, 32, 16, Accent));
            var bt = Label("Done", 12, Brushes.White);
            bt.HorizontalAlignment = HorizontalAlignment.Center;
            bt.VerticalAlignment = VerticalAlignment.Center;
            button.Children.Add(bt);
            card.Children.Add(At(button, 18, 132));
            Screen.Children.Add(At(card, 24, 42));
            // Apps on the right, and the blur amount.
            Screen.Children.Add(At(Tiles(2, 3, 40, 54, 2), 300, 40));
            _blurName = Label("", 11, Ink);
            var chip = new Border { CornerRadius = new CornerRadius(10), Background = GlassStrong, BorderBrush = Rim, BorderThickness = new Thickness(1), Child = _blurName, Padding = new Thickness(10, 3, 10, 3) };
            Screen.Children.Add(At(chip, 24, 14));
            Refresh();
        }

        protected override void Update(bool animate)
        {
            var look = LookForAll.Current(S);
            var resolved = Look;
            _lookName.Text = Looks.Name(look) + (Looks.FollowsWindows(look) ? $" ({Looks.Name(resolved)})" : "");
            var w = S.Wallpaper;
            double blur = AccentUi.CanBlur(w) && w.Mode != WallpaperMode.WindowsWallpaper ? w.Blur : 0;
            _blurName.Text = !AccentUi.CanBlur(w) || resolved == AppLook.Oled || w.Mode == WallpaperMode.OledBlack ? "Wallpaper" : blur < 0.5 ? "Wallpaper: sharp" : $"Wallpaper blur: {blur:0}";
        }

        protected override void Loops()
        {
            // The switch flips and the slider moves now and then, in the accent colour.
            var flip = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(5), RepeatBehavior = RepeatBehavior.Forever };
            flip.KeyFrames.Add(new EasingDoubleKeyFrame(205, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2))));
            flip.KeyFrames.Add(new EasingDoubleKeyFrame(185, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.3)), Anim.EaseInOut));
            flip.KeyFrames.Add(new EasingDoubleKeyFrame(185, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.2))));
            flip.KeyFrames.Add(new EasingDoubleKeyFrame(205, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.5)), Anim.EaseInOut));
            Loop(_knob, Canvas.LeftProperty, flip);
            Loop(_fill, WidthProperty, new DoubleAnimation(140, 190, TimeSpan.FromSeconds(2.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Anim.EaseInOut });
        }
    }
}
