namespace Arctolite.Core.Apps.Whiteboard;

/// <summary>
/// How a pen's pressure and tilt shape ink. Pressures are 0–1 as Windows reports them (0.5 when a device has no
/// pressure); WPF draws a point at 0.25×–1.75× the stroke's width for pressures 0–1 (0.5 = the chosen width).
/// </summary>
public static class PenDynamics
{
    /// <summary>The sensitivity slider's range: 0 = firm (press hard for thick lines), 50 = linear, 100 = light.</summary>
    public const double MinSensitivity = 0, MaxSensitivity = 100, DefaultSensitivity = 50;

    /// <summary>The curve's exponent for a sensitivity: 50 → 1 (linear), 100 → 0.4 (light touch is enough), 0 → 2.5.</summary>
    public static double Gamma(double sensitivity)
    {
        var s = Math.Clamp(double.IsFinite(sensitivity) ? sensitivity : DefaultSensitivity, MinSensitivity, MaxSensitivity);
        return Math.Pow(2.5, (DefaultSensitivity - s) / 50.0);
    }

    /// <summary>A raw pen pressure through the sensitivity curve (kept between 0.02 and 1).</summary>
    public static float Curve(float pressure, double sensitivity)
    {
        double p = float.IsFinite(pressure) ? Math.Clamp(pressure, 0f, 1f) : 0.5;
        return (float)Math.Clamp(Math.Pow(p, Gamma(sensitivity)), 0.02, 1);
    }

    /// <summary>
    /// How tilted a pen is, 0 (upright, within 15°) to 1 (laid over 60° or more), from its X and Y tilt angles
    /// (degrees from vertical along each axis, as digitizers report them).
    /// </summary>
    public static double TiltFromXY(double xDegrees, double yDegrees)
    {
        if (!double.IsFinite(xDegrees) || !double.IsFinite(yDegrees)) return 0;
        double tx = Math.Tan(Math.Clamp(Math.Abs(xDegrees), 0, 89.9) * Math.PI / 180);
        double ty = Math.Tan(Math.Clamp(Math.Abs(yDegrees), 0, 89.9) * Math.PI / 180);
        double fromVertical = Math.Atan(Math.Sqrt(tx * tx + ty * ty)) * 180 / Math.PI;
        return Amount(fromVertical);
    }

    /// <summary>The same from an altitude angle (90° = upright, 0° = flat on the screen).</summary>
    public static double TiltFromAltitude(double altitudeDegrees) =>
        double.IsFinite(altitudeDegrees) ? Amount(90 - Math.Clamp(Math.Abs(altitudeDegrees), 0, 90)) : 0;

    static double Amount(double fromVertical) => Math.Clamp((fromVertical - 15) / 45, 0, 1);

    /// <summary>A pen point's pressure for the ink: the curved pressure, widened as the pen tilts (like a pencil's side).</summary>
    public static float PenPoint(float pressure, double sensitivity, double tilt, bool usePressure, bool useTilt)
    {
        float p = usePressure ? Curve(pressure, sensitivity) : 0.5f;
        if (useTilt && tilt > 0) p += (float)(Math.Clamp(tilt, 0, 1) * 0.4);
        return Math.Clamp(p, 0.02f, 1f);
    }

    /// <summary>A highlighter point: chisel tip, so tilting it lays down a broader band (0.5 upright → 1 flat).</summary>
    public static float HighlighterPoint(double tilt) => (float)(0.5 + Math.Clamp(tilt, 0, 1) * 0.5);

    /// <summary>
    /// Pencil shading: a stroke begun with the pen tilted well over is drawn lighter (opacity 1 upright, down to
    /// 0.45 laid flat).
    /// </summary>
    public static double ShadeOpacity(double tilt) => tilt <= 0.4 ? 1 : 1 - (Math.Clamp(tilt, 0, 1) - 0.4) / 0.6 * 0.55;
}
