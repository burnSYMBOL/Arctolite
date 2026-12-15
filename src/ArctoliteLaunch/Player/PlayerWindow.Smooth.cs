using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Arctolite.UI.Player;

/// <summary>
/// Smooth video under the controls. The picture is a WPF bitmap that changes every frame, so WPF redraws everything
/// that lies over it every frame. While a video is actually playing:
/// <list type="bullet">
/// <item>the Player's glows stand still (same look, no turning), so they don't ask for 30 more redraws a second;</item>
/// <item>3.21.1: the drop shadows on the bars, the floating cards, the flash label and an open menu are taken off (a
/// blurred shadow is re-blurred on every video frame) and put back when the video stops;</item>
/// <item>3.21.1: hidden controls are hidden for real (<see cref="Visibility.Hidden"/> once faded out), not just fully
/// transparent: WPF still draws a transparent element.</item>
/// </list>
/// <item>3.21.2: the two bars and an open menu are kept as ready-made pictures (a <see cref="BitmapCache"/> at the
/// screen's scale, so text stays sharp): a video frame then only blends them instead of redrawing every glow ring,
/// slider and button on them. Only those small layers: 3.20.2 also cached a window-sized layer, and blending a
/// full-screen picture over every frame made all video choppy (3.21.1 removed all caching, and the controls were
/// choppy again).</item>
/// Paused, stopped, music, Home or Compatibility rendering: everything is drawn exactly as before.
/// </summary>
public sealed partial class PlayerWindow
{
    bool _videoBusy;

    /// <summary>Called whenever playing, the kind of file, Home or the window's scale may have changed.</summary>
    void UpdateVideoLoad(bool force = false)
    {
        bool busy = !_closed && _mp is { IsPlaying: true } && !_isAudio && _releasedAt < 0 && !HomeShown
                    && !CompositedWindow.Compatibility;
        if (busy == _videoBusy && !force) return;
        _videoBusy = busy;
        try { AccentGlow.HoldStill(this, busy); } catch (Exception ex) { Services.Log.Note("Player glow hold: " + ex.Message); }
        // 3.22: Smooth video: every animation in Arctolite holds still while the video plays (colours kept).
        try { VideoQuiet.Set(this, busy && _s.SmoothVideo, "video"); } catch (Exception ex) { Services.Log.Note("Smooth video: " + ex.Message); }
        // Never throttled by efficiency mode while a video plays (even a muted one).
        try { Arctolite.Core.Power.Busy.Set(this, "video", busy); } catch { }
        foreach (var e in Layers()) Lighten(e, busy);
        foreach (var e in Cached()) SetCache(e, busy);
    }

    /// <summary>The small layers worth caching while video plays (never anything window-sized).</summary>
    IEnumerable<UIElement> Cached()
    {
        yield return _top;
        yield return _bottom;
        foreach (var c in _menuCanvas.Children.OfType<UIElement>()) yield return c;
    }

    void SetCache(UIElement e, bool on)
    {
        try
        {
            if (!on) { if (e.CacheMode is BitmapCache c && c.GetValue(OwnCacheProperty) is true) e.CacheMode = null; return; }
            if (e.CacheMode is not null) return; // somebody else's: leave it
            double scale = 1;
            try { scale = VisualTreeHelper.GetDpi(this).DpiScaleX; } catch { }
            var cache = new BitmapCache { RenderAtScale = Math.Clamp(scale, 1, 3), SnapsToDevicePixels = true, EnableClearType = false };
            cache.SetValue(OwnCacheProperty, true);
            e.CacheMode = cache;
        }
        catch (Exception ex) { Services.Log.Note("Player layer cache: " + ex.Message); }
    }

    static readonly DependencyProperty OwnCacheProperty =
        DependencyProperty.RegisterAttached("PlayerOwnCache", typeof(bool), typeof(PlayerWindow), new PropertyMetadata(false));

    /// <summary>The screen's scale changed: the bars' pictures are made again at the new scale.</summary>
    void RecacheForDpi()
    {
        if (!_videoBusy) return;
        foreach (var e in Cached()) { SetCache(e, false); SetCache(e, true); }
    }

    IEnumerable<DependencyObject> Layers()
    {
        yield return _top;
        yield return _bottom;
        yield return _pipBar;
        yield return _cards;
        yield return _flash;
        foreach (var c in _menuCanvas.Children.OfType<UIElement>()) yield return c;
    }

    /// <summary>Takes the shadows off everything inside <paramref name="root"/> (or puts back the ones this took off).</summary>
    static void Lighten(DependencyObject root, bool on)
    {
        try
        {
            var stack = new Stack<DependencyObject>();
            stack.Push(root);
            int guard = 0;
            while (stack.Count > 0 && guard++ < 5000)
            {
                var d = stack.Pop();
                if (d is UIElement u)
                {
                    if (on && u.Effect is DropShadowEffect fx) { u.SetValue(StashedEffectProperty, fx); u.Effect = null; }
                    else if (!on && u.GetValue(StashedEffectProperty) is Effect back) { u.Effect = back; u.ClearValue(StashedEffectProperty); }
                }
                if (d is Visual)
                {
                    int n = VisualTreeHelper.GetChildrenCount(d);
                    for (int i = 0; i < n; i++) stack.Push(VisualTreeHelper.GetChild(d, i));
                }
            }
        }
        catch (Exception ex) { Services.Log.Note("Player shadows: " + ex.Message); }
    }

    /// <summary>A shadow taken off while a video plays (put back afterwards).</summary>
    static readonly DependencyProperty StashedEffectProperty =
        DependencyProperty.RegisterAttached("PlayerStashedEffect", typeof(Effect), typeof(PlayerWindow), new PropertyMetadata(null));

    /// <summary>A menu that opens while a video plays loses its shadow like the bars (again once laid out).</summary>
    void CacheNewMenu(UIElement card)
    {
        if (!_videoBusy) return;
        Lighten(card, true);
        SetCache(card, true);
        Dispatcher.BeginInvoke(() => { if (_videoBusy) Lighten(card, true); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>3.21.1: once faded out, the bars are hidden for real (they're made visible again before they fade in).</summary>
    void HideFadedSoon(params UIElement[] els)
    {
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(340) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (_controlsShown) return;
            foreach (var e in els) if (e.Visibility == Visibility.Visible && e.Opacity < 0.02) e.Visibility = Visibility.Hidden;
        };
        t.Start();
    }

    System.Windows.Threading.DispatcherTimer? _flashHide;

    /// <summary>3.21.1: the flash label is hidden for real once its fade is over.</summary>
    void HideFlashSoon()
    {
        if (_flashHide is null)
        {
            _flashHide = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1450) };
            _flashHide.Tick += (_, _) => { _flashHide.Stop(); if (_flash.Opacity < 0.02) _flash.Visibility = Visibility.Hidden; };
        }
        _flashHide.Stop();
        _flashHide.Start();
    }
}
