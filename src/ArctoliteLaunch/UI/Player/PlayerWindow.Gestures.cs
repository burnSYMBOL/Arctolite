using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Platform;
using Arctolite.Services;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player's touch gestures, the way phone players do them. On the video, with a finger:
/// swipe up/down on the left half for screen brightness and on the right half for volume (a big level shows),
/// swipe sideways to seek ("+0:35"), double tap the left or right third to jump back or forward (keep tapping to jump
/// further), double tap the middle for full screen, and touch and hold for double speed while held.
/// Only touch: the mouse keeps click to pause, double-click for full screen and dragging the picture-in-picture window.
/// </summary>
public sealed partial class PlayerWindow
{
    enum Swipe { None, Brightness, Volume, Seek, Blocked }

    Swipe _swipe;
    Point _gStart;
    double _maxMove, _swipeStartLevel;
    long _seekFromMs, _seekToMs;
    readonly HashSet<int> _touchIds = new();
    bool _holding, _suppressTap, _controlsBeforeTap;
    float _rateBeforeHold = 1;
    readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(550) };
    readonly DispatcherTimer _skipTapTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };
    int _skipSide;
    double _skipTotal;

    // Screen brightness: the built-in screen through Windows, or external monitors over DDC/CI; when neither can
    // be changed, the picture is dimmed instead.
    DisplayBrightness? _brightness;
    List<BrightnessTarget> _brightTargets = new();
    double _softBrightness = 100;

    // On-screen pieces (built on first use).
    Border? _levelCard, _seekCard, _holdPill;
    Border? _levelFill;
    TextBlock? _levelGlyph, _levelText, _seekDelta, _seekAt;
    Canvas? _skipGroup;
    System.Windows.Shapes.Path? _skipBulge;
    Ellipse? _skipRipple;
    StackPanel? _skipLabel;
    TextBlock? _skipArrows, _skipText;

    bool GesturesAllowed => _mode != "pip" && _mp is not null && !_sheets.IsOpen && _menuLayer.Visibility != Visibility.Visible;

    // ───────── finger down / up ─────────

    void OnHostTouchDown(object? sender, TouchEventArgs e)
    {
        _touchIds.Add(e.TouchDevice.Id);
        if (_brightness is null && _s.SwipeBrightnessVolume && !_closed) StartBrightnessDiscovery(); // only for people who use touch
        if (_touchIds.Count == 1)
        {
            _maxMove = 0;
            if (_s.HoldForSpeed && GesturesAllowed && _mp!.IsPlaying) { _holdTimer.Stop(); _holdTimer.Start(); }
        }
        else _holdTimer.Stop(); // two fingers: a pinch, not a hold
    }

    void OnHostTouchUp(object? sender, TouchEventArgs e)
    {
        _touchIds.Remove(e.TouchDevice.Id);
        if (_touchIds.Count > 0) return;
        _holdTimer.Stop();
        if (_holding) EndHold();
    }

    void OnTouchStarted(object? sender, ManipulationStartedEventArgs e)
    {
        _gStart = e.ManipulationOrigin;
        _swipe = Swipe.None;
        _maxMove = 0;
    }

    // ───────── touch and hold: 2× ─────────

    void OnHoldTick()
    {
        _holdTimer.Stop();
        if (_touchIds.Count != 1 || _maxMove > 12 || _swipe != Swipe.None || !GesturesAllowed || _mp is null || !_mp.IsPlaying) return;
        _holding = true;
        _rateBeforeHold = _mp.Rate;
        float fast = Math.Max(2f, _rateBeforeHold);
        Vlc(() => _mp?.SetRate(fast));
        ShowHoldPill(fast);
    }

    void EndHold()
    {
        _holding = false;
        _suppressTap = true; // letting go isn't a tap
        float back = _rateBeforeHold <= 0 ? 1 : _rateBeforeHold;
        Vlc(() => _mp?.SetRate(back));
        if (_holdPill is not null) Anim.Fade(_holdPill, 0, 200);
    }

    void ShowHoldPill(float rate)
    {
        if (_holdPill is null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Text("2×", 20, Brushes.White, FontWeights.SemiBold));
            var arrows = Ui.Text("▶▶", 16, Brushes.White);
            arrows.Margin = new Thickness(10, 2, 0, 0);
            arrows.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(arrows);
            _holdPill = GlassCard(row, 26);
            _holdPill.Padding = new Thickness(22, 10, 22, 10);
            _gestureLayer.Children.Add(_holdPill);
        }
        ((TextBlock)((StackPanel)_holdPill.Child).Children[0]).Text = rate.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + "×";
        _holdPill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_holdPill, (_root.ActualWidth - _holdPill.DesiredSize.Width) / 2);
        Canvas.SetTop(_holdPill, 96);
        Anim.Set(_holdPill, OpacityProperty, 0);
        Anim.Fade(_holdPill, 1, 150);
        AutomationProperties.SetName(_holdPill, "Playing at double speed");
    }

    // ───────── swipes ─────────

    /// <summary>A move of the fingers on the video. True when a swipe gesture took it (no pan or pinch then).</summary>
    bool GestureDelta(ManipulationDeltaEventArgs e)
    {
        var tot = e.CumulativeManipulation.Translation;
        _maxMove = Math.Max(_maxMove, tot.Length);
        if (_maxMove > 12) _holdTimer.Stop();
        if (_holding) return true; // moving a little while holding keeps double speed, nothing else
        int fingers = e.Manipulators.Count();
        if (_swipe is Swipe.Brightness or Swipe.Volume or Swipe.Seek) { UpdateSwipe(tot); return true; } // a second finger doesn't turn it into a pinch
        if (_swipe == Swipe.Blocked) return false;
        if (fingers >= 2 || _zoom > 1.001 || !GesturesAllowed) { _swipe = Swipe.Blocked; return false; } // pinch, or panning a zoomed picture
        if (tot.Length < 28) return false;
        double ax = Math.Abs(tot.X), ay = Math.Abs(tot.Y);
        if (ax > ay * 1.4 && _s.SwipeSeek && _mp!.Length > 0)
        {
            _swipe = Swipe.Seek;
            _seekFromMs = Math.Max(0, _mp.Time);
        }
        else if (ay > ax * 1.4 && _s.SwipeBrightnessVolume)
        {
            _swipe = _gStart.X < _host.ActualWidth / 2 ? Swipe.Brightness : Swipe.Volume;
            _swipeStartLevel = _swipe == Swipe.Volume ? _volume.Value : CurrentBrightness();
        }
        else { if (tot.Length > 70) _swipe = Swipe.Blocked; return false; }
        ShowControlsQuietlyOff();
        UpdateSwipe(tot);
        return true;
    }

    /// <summary>Swiping shouldn't also bring up the control bar over the level.</summary>
    void ShowControlsQuietlyOff() { if (_controlsShown && _mp is { IsPlaying: true }) HideControls(); }

    void UpdateSwipe(Vector tot)
    {
        double H = Math.Max(200, _host.ActualHeight), W = Math.Max(200, _host.ActualWidth);
        switch (_swipe)
        {
            case Swipe.Volume:
            {
                // Two-thirds of the screen's height = the whole range.
                double v = Math.Clamp(_swipeStartLevel - tot.Y / (H * 0.66) * 100, 0, 125);
                SetVolume(Math.Round(v));
                ShowLevel(volume: true, v / 125.0, $"{(int)Math.Round(v)}%");
                break;
            }
            case Swipe.Brightness:
            {
                double b = Math.Clamp(_swipeStartLevel - tot.Y / (H * 0.66) * 100, 0, 100);
                SetBrightness((int)Math.Round(b));
                ShowLevel(volume: false, b / 100.0, $"{(int)Math.Round(b)}%");
                break;
            }
            case Swipe.Seek:
            {
                long len = _mp?.Length ?? 0;
                if (len <= 0) return;
                // The whole width = 90 seconds (or the whole video if it's shorter); long swipes speed up.
                double f = tot.X / W;
                double span = Math.Min(len, 90_000);
                double ms = Math.Sign(f) * Math.Pow(Math.Abs(f), 1.4) * span * 1.6;
                _seekToMs = (long)Math.Clamp(_seekFromMs + ms, 0, Math.Max(0, len - 1000));
                long d = _seekToMs - _seekFromMs;
                ShowSeekCard((d >= 0 ? "+" : "−") + Fmt(Math.Abs(d)), $"{Fmt(_seekToMs)} / {Fmt(len)}");
                break;
            }
        }
    }

    /// <summary>The fingers lifted. True when that ended a swipe or a hold (so it isn't a tap).</summary>
    bool GestureDone()
    {
        _touchIds.Clear();
        _holdTimer.Stop();
        if (_holding) EndHold();
        var swipe = _swipe;
        _swipe = Swipe.None;
        if (_suppressTap) { _suppressTap = false; return true; }
        switch (swipe)
        {
            case Swipe.Seek:
                long to = _seekToMs;
                if (_mp is not null && _mp.Length > 0) SeekTo(to / (double)_mp.Length);
                FadeGesture(_seekCard);
                return true;
            case Swipe.Brightness:
            case Swipe.Volume:
                FadeGesture(_levelCard);
                return true;
        }
        return false;
    }

    static void FadeGesture(UIElement? e) { if (e is not null) Anim.Fade(e, 0, 350, delayMs: 350); }

    void ShowLevel(bool volume, double fraction, string text)
    {
        if (_levelCard is null)
        {
            _levelFill = new Border { VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(18), Background = Brushes.White };
            var track = new Border { Width = 52, Height = 180, CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), ClipToBounds = true, Child = _levelFill };
            _levelGlyph = Ui.Icon(Glyph.Volume, 22, Brushes.White);
            _levelGlyph.HorizontalAlignment = HorizontalAlignment.Center;
            _levelGlyph.Margin = new Thickness(0, 0, 0, 10);
            _levelText = Ui.Text("", 16, Brushes.White, FontWeights.SemiBold);
            _levelText.HorizontalAlignment = HorizontalAlignment.Center;
            _levelText.Margin = new Thickness(0, 10, 0, 0);
            var stack = new StackPanel();
            stack.Children.Add(_levelGlyph);
            stack.Children.Add(track);
            stack.Children.Add(_levelText);
            _levelCard = GlassCard(stack, 30);
            _levelCard.Padding = new Thickness(14, 16, 14, 14);
            _gestureLayer.Children.Add(_levelCard);
        }
        _levelGlyph!.Text = volume ? (fraction <= 0 ? Glyph.Mute : Glyph.Volume) : Glyph.Brightness;
        _levelFill!.Height = Math.Clamp(fraction, 0, 1) * 180;
        _levelFill.Background = volume ? (CustomAccent ?? Theme.AccentBrush) : Brushes.White;
        _levelText!.Text = text;
        AutomationProperties.SetName(_levelCard, (volume ? "Volume " : "Brightness ") + text);
        _levelCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = _levelCard.DesiredSize.Width, h = _levelCard.DesiredSize.Height;
        Canvas.SetLeft(_levelCard, volume ? _root.ActualWidth - w - 56 : 56);
        Canvas.SetTop(_levelCard, (_root.ActualHeight - h) / 2);
        Anim.Set(_levelCard, OpacityProperty, 1);
    }

    void ShowSeekCard(string delta, string at)
    {
        if (_seekCard is null)
        {
            _seekDelta = Ui.Text("", 40, Brushes.White, FontWeights.SemiBold);
            _seekDelta.HorizontalAlignment = HorizontalAlignment.Center;
            _seekAt = Ui.Text("", 16, new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)));
            _seekAt.HorizontalAlignment = HorizontalAlignment.Center;
            var stack = new StackPanel();
            stack.Children.Add(_seekDelta);
            stack.Children.Add(_seekAt);
            _seekCard = GlassCard(stack, 26);
            _seekCard.Padding = new Thickness(28, 12, 28, 14);
            _gestureLayer.Children.Add(_seekCard);
        }
        _seekDelta!.Text = delta;
        _seekAt!.Text = at;
        AutomationProperties.SetName(_seekCard, "Seek " + delta);
        _seekCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_seekCard, (_root.ActualWidth - _seekCard.DesiredSize.Width) / 2);
        Canvas.SetTop(_seekCard, (_root.ActualHeight - _seekCard.DesiredSize.Height) / 2);
        Anim.Set(_seekCard, OpacityProperty, 1);
    }

    // ───────── brightness ─────────

    /// <summary>Finds the screens whose brightness can be changed, in the background (it takes a moment).</summary>
    void StartBrightnessDiscovery()
    {
        var b = new DisplayBrightness();
        _brightness = b;
        _ = Task.Run(() => { try { return b.Discover(); } catch { return new List<BrightnessTarget>(); } }).ContinueWith(t =>
        {
            if (_closed || !ReferenceEquals(b, _brightness)) return;
            var all = t.Result;
            // The built-in screen if this window is on it (the main screen of a laptop); otherwise external monitors.
            bool onPrimary = true;
            try { onPrimary = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).Primary; } catch { }
            var builtIn = all.Where(x => x.BuiltIn).ToList();
            var external = all.Where(x => !x.BuiltIn).ToList();
            _brightTargets = builtIn.Count > 0 && (onPrimary || external.Count == 0) ? builtIn : external;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    double CurrentBrightness() => _brightTargets.Count > 0 ? _brightTargets[0].Percent : _softBrightness;

    void SetBrightness(int percent)
    {
        if (_brightTargets.Count > 0 && _brightness is { } b)
        {
            foreach (var t in _brightTargets) b.Set(t, percent); // applied in the background, newest value only
            return;
        }
        // No screen brightness to change (a desktop monitor without DDC/CI): dim the picture instead.
        _softBrightness = percent;
        _dim.Opacity = (100 - percent) / 100.0 * 0.85;
    }

    // ───────── double tap the sides: jump back / forward ─────────

    /// <summary>A double tap on the left or right third. False for the middle (full screen) or when it's off.</summary>
    bool TrySideSkip(Point p)
    {
        if (!_s.DoubleTapSkip || _mp is null || _mp.Length <= 0 || _zoom > 1.001) return false;
        double third = _host.ActualWidth / 3;
        int side = p.X < third ? -1 : p.X > third * 2 ? 1 : 0;
        if (side == 0) return false;
        // The first tap of the pair showed or hid the controls: put them back as they were.
        if (_controlsBeforeTap != _controlsShown) { if (_controlsBeforeTap) ShowControls(); else HideControls(); }
        _skipSide = side;
        _skipTotal = 0;
        AddSideSkip(p);
        return true;
    }

    /// <summary>After a side double tap, each further single tap on that side jumps again (−10, −20, −30…).</summary>
    bool ContinueSkipTaps(Point p)
    {
        if (!_skipTapTimer.IsEnabled) return false;
        double third = _host.ActualWidth / 3;
        int side = p.X < third ? -1 : p.X > third * 2 ? 1 : 0;
        if (side != _skipSide) { _skipTapTimer.Stop(); HideSkipRipple(); return false; }
        AddSideSkip(p);
        return true;
    }

    void AddSideSkip(Point p)
    {
        _skipTotal += _s.SkipSeconds;
        SkipBy(_skipSide * _s.SkipSeconds, flash: false);
        ShowSkipRipple(p);
        _skipTapTimer.Stop();
        _skipTapTimer.Start();
        _lastTap = default; // the next tap is a new one, not the second half of a double tap
    }

    void ShowSkipRipple(Point p)
    {
        double W = _host.ActualWidth, H = _host.ActualHeight;
        if (W < 1 || H < 1) return;
        if (_skipGroup is null)
        {
            _skipBulge = new System.Windows.Shapes.Path { Fill = new SolidColorBrush(Color.FromArgb(0x2C, 0xFF, 0xFF, 0xFF)) };
            _skipRipple = new Ellipse { Fill = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0, 0) };
            _skipArrows = Ui.Text("", 26, Brushes.White, FontWeights.SemiBold);
            _skipArrows.HorizontalAlignment = HorizontalAlignment.Center;
            _skipText = Ui.Text("", 17, Brushes.White, FontWeights.SemiBold);
            _skipText.HorizontalAlignment = HorizontalAlignment.Center;
            _skipText.Margin = new Thickness(0, 6, 0, 0);
            _skipLabel = new StackPanel();
            _skipLabel.Children.Add(_skipArrows);
            _skipLabel.Children.Add(_skipText);
            _skipLabel.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Opacity = 0.7 };
            _skipGroup = new Canvas { ClipToBounds = true };
            _skipGroup.Children.Add(_skipBulge);
            _skipGroup.Children.Add(_skipRipple);
            _skipGroup.Children.Add(_skipLabel);
            _gestureLayer.Children.Add(_skipGroup);
        }
        double third = W / 3;
        bool left = _skipSide < 0;
        _skipGroup.Width = W; _skipGroup.Height = H;
        // A soft half-circle bulging from the screen's edge, like phone players.
        _skipBulge!.Data = new EllipseGeometry(new Point(left ? -third * 0.25 : W + third * 0.25, H / 2), third * 1.25, H * 0.8);
        // A ripple from the finger.
        const double r = 150;
        _skipRipple!.Width = _skipRipple.Height = r * 2;
        Canvas.SetLeft(_skipRipple, p.X - r);
        Canvas.SetTop(_skipRipple, p.Y - r);
        var st = (ScaleTransform)_skipRipple.RenderTransform;
        Anim.To(st, ScaleTransform.ScaleXProperty, 1, 420, from: 0.1);
        Anim.To(st, ScaleTransform.ScaleYProperty, 1, 420, from: 0.1);
        Anim.To(_skipRipple, OpacityProperty, 0, 420, from: 1);
        _skipArrows!.Text = left ? "◀◀◀" : "▶▶▶";
        _skipText!.Text = $"{(int)_skipTotal} seconds";
        AutomationProperties.SetName(_skipGroup, (left ? "Back " : "Forward ") + _skipText.Text);
        Ui.Announce(_skipGroup, (left ? "Back " : "Forward ") + _skipText.Text);
        _skipLabel!.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double cx = left ? third / 2 : W - third / 2;
        Canvas.SetLeft(_skipLabel, cx - _skipLabel.DesiredSize.Width / 2);
        Canvas.SetTop(_skipLabel, H / 2 - _skipLabel.DesiredSize.Height / 2);
        Anim.To(_skipArrows, OpacityProperty, 1, 300, from: 0.35);
        Anim.Set(_skipGroup, OpacityProperty, 1);
    }

    void HideSkipRipple() { if (_skipGroup is not null) Anim.Fade(_skipGroup, 0, 250); }
}
