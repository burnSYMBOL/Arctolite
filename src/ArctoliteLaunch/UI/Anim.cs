using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Arctolite.Core.Settings;

namespace Arctolite.UI;

/// <summary>
/// Damped-spring easing: f(t) = 1 − e^(−ζt)·cos(ωt), normalised to land exactly on 1.
/// Gives the slight overshoot-and-settle of iPadOS icon motion. Intensity scales the overshoot.
/// </summary>
public sealed class SpringEase : EasingFunctionBase
{
    public double Damping { get; set; } = 6.5;
    public double Frequency { get; set; } = 1.35;

    public SpringEase() => EasingMode = EasingMode.EaseIn; // EaseInCore is used as-is

    protected override double EaseInCore(double t)
    {
        double w = 2 * Math.PI * Frequency;
        double end = 1 - Math.Exp(-Damping) * Math.Cos(w);
        double v = 1 - Math.Exp(-Damping * t) * Math.Cos(w * t);
        return v / end;
    }

    protected override Freezable CreateInstanceCore() => new SpringEase();
}

/// <summary>
/// Central animation helper. Every animation goes through here so the global speed, intensity, reduced-motion and
/// "animations off" settings apply everywhere. Animations are render-thread (composition) driven and interruptible:
/// a new animation on a property starts from its current animated value (SnapshotAndReplace).
/// </summary>
public static class Anim
{
    public static bool Enabled { get; private set; } = true;
    public static double Speed { get; private set; } = 1;
    public static double Intensity { get; private set; } = 1;
    public static bool Reduced { get; private set; }
    public static bool LowPower { get; set; }

    public static readonly IEasingFunction EaseOut = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });
    public static readonly IEasingFunction EaseInOut = Frozen(new CubicEase { EasingMode = EasingMode.EaseInOut });
    public static readonly IEasingFunction EaseIn = Frozen(new CubicEase { EasingMode = EasingMode.EaseIn });
    public static readonly IEasingFunction Decelerate = Frozen(new QuinticEase { EasingMode = EasingMode.EaseOut });
    static IEasingFunction _spring = Frozen(new SpringEase());
    public static IEasingFunction Spring => Reduced ? EaseOut : _spring;

    static IEasingFunction Frozen(EasingFunctionBase e) { e.Freeze(); return e; }

    static bool _loggedWindowsSetting;

    public static void Configure(AnimationSettings s)
    {
        Enabled = s.Enabled;
        Speed = s.Speed;
        Intensity = s.Intensity;
        // Only Arctolite's own Reduce motion switch: Windows' "Animation effects" is often off on tablets and in
        // "best performance" mode, and following it silently froze Weather's sky, the accent animation and the comic
        // camera on real PCs. (Windows' setting is logged so it's visible, not obeyed.)
        Reduced = s.ReducedMotion;
        if (!SystemParameters.ClientAreaAnimation && !_loggedWindowsSetting)
        {
            _loggedWindowsSetting = true;
            Arctolite.Services.Log.Note("Windows animation effects are off; Arctolite follows its own Reduce motion setting instead");
        }
        _spring = Frozen(new SpringEase { Damping = 6.5 + (1 - Math.Clamp(Intensity, 0, 2)) * 3, Frequency = 1.35 });
    }

    /// <summary>Scaled duration; zero when animations are off.</summary>
    public static Duration D(double ms)
    {
        if (!Enabled) return new Duration(TimeSpan.Zero);
        double m = ms / Math.Max(0.1, Speed);
        if (Reduced) m = Math.Min(m, 120);
        return new Duration(TimeSpan.FromMilliseconds(m));
    }

    public static bool Active => Enabled;

    /// <summary>Animates a property; when animations are off the value is set immediately and <paramref name="done"/> still runs.</summary>
    public static void To(IAnimatable target, DependencyProperty dp, double to, double ms, IEasingFunction? ease = null, Action? done = null, double? from = null, double delayMs = 0)
    {
        if (!Enabled || ms <= 0)
        {
            target.BeginAnimation(dp, null);
            ((DependencyObject)target).SetValue(dp, to);
            done?.Invoke();
            return;
        }
        var a = new DoubleAnimation
        {
            To = to,
            Duration = D(ms),
            EasingFunction = ease ?? EaseOut,
            FillBehavior = FillBehavior.HoldEnd,
            BeginTime = delayMs > 0 ? TimeSpan.FromMilliseconds(delayMs / Math.Max(0.1, Speed)) : TimeSpan.Zero,
        };
        if (from is not null) a.From = from;
        if (done is not null) a.Completed += (_, _) => done();
        target.BeginAnimation(dp, a, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>Stops any animation and pins the property to a value.</summary>
    public static void Set(IAnimatable target, DependencyProperty dp, double value)
    {
        target.BeginAnimation(dp, null);
        ((DependencyObject)target).SetValue(dp, value);
    }

    public static void Fade(UIElement e, double to, double ms = 180, Action? done = null, double delayMs = 0) =>
        To(e, UIElement.OpacityProperty, to, ms, EaseOut, done, null, delayMs);

    public static void FadeIn(UIElement e, double ms = 180)
    {
        e.Visibility = Visibility.Visible;
        To(e, UIElement.OpacityProperty, 1, ms, EaseOut);
    }

    public static void FadeOut(UIElement e, double ms = 160, bool collapse = true)
    {
        To(e, UIElement.OpacityProperty, 0, ms, EaseOut, () =>
        {
            if (collapse && e.Opacity <= 0.01) e.Visibility = Visibility.Collapsed;
        });
    }

    /// <summary>Uniform scale on an element's ScaleTransform (creates one if needed).</summary>
    public static void Scale(ScaleTransform st, double to, double ms, IEasingFunction? ease = null, Action? done = null)
    {
        To(st, ScaleTransform.ScaleXProperty, to, ms, ease, done);
        To(st, ScaleTransform.ScaleYProperty, to, ms, ease);
    }

    /// <summary>Movement amount multiplier for subtle effects (wiggle, parallax), honouring intensity and reduced motion.</summary>
    public static double Amount(double baseValue) => Reduced || !Enabled ? 0 : baseValue * Intensity;
}
