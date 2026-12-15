using System.Globalization;

namespace Arctolite.Core.Apps.Player;

/// <summary>
/// A-B repeat: mark a start (A) and an end (B); playback jumps back to A whenever it passes B.
/// Marking B before A swaps them; a loop shorter than <see cref="MinLengthMs"/> isn't kept.
/// </summary>
public sealed class ABLoop
{
    public const long MinLengthMs = 300;
    public long? A { get; private set; }
    public long? B { get; private set; }
    public bool IsActive => A is { } a && B is { } b && b - a >= MinLengthMs;

    public void SetA(long t)
    {
        A = Math.Max(0, t);
        if (B is { } b && b <= A) B = null; // an end before the new start no longer makes sense
    }

    /// <returns>False when B would make a loop too short to use (B is then left unset).</returns>
    public bool SetB(long t)
    {
        t = Math.Max(0, t);
        if (A is not { } a) { A = 0; a = 0; }
        if (t < a) { B = a; A = t; } else B = t;
        if (B - A < MinLengthMs) { B = null; return false; }
        return true;
    }

    public void Clear() { A = null; B = null; }

    /// <summary>The next step for one button: set A, then B, then clear.</summary>
    public ABStep Next(long t)
    {
        if (A is null) { SetA(t); return ABStep.SetA; }
        if (B is null) return SetB(t) ? ABStep.SetB : ABStep.TooShort;
        Clear();
        return ABStep.Cleared;
    }

    /// <summary>Where to jump now, if playback at <paramref name="t"/> has reached B (null = carry on).</summary>
    public long? JumpFor(long t) => IsActive && t >= B!.Value ? A : null;
}

public enum ABStep { SetA, SetB, TooShort, Cleared }

/// <summary>Playback speeds offered in the speed menu and stepped by the [ and ] keys (pitch stays natural).</summary>
public static class PlaybackRates
{
    public const float Min = 0.25f, Max = 4f;
    public static readonly float[] Menu = { 0.25f, 0.5f, 0.75f, 1f, 1.25f, 1.5f, 1.75f, 2f, 2.5f, 3f, 4f };

    public static float Clamp(float r) => float.IsFinite(r) ? Math.Clamp(r, Min, Max) : 1f;

    /// <summary>The next menu speed up (+1) or down (-1) from the current one.</summary>
    public static float Step(float current, int dir)
    {
        current = Clamp(current);
        if (dir > 0) { foreach (var r in Menu) if (r > current + 0.001f) return r; return Max; }
        for (int i = Menu.Length - 1; i >= 0; i--) if (Menu[i] < current - 0.001f) return Menu[i];
        return Min;
    }

    public static string Label(float r) => Math.Abs(r - 1) < 0.001 ? "1×" : r.ToString("0.##", CultureInfo.CurrentCulture) + "×";
}

/// <summary>Stepping one frame: forward is VLC's own next-frame; back is a small seek of one frame's length.</summary>
public static class FrameStep
{
    /// <summary>One frame at <paramref name="fps"/> (25 fps when unknown), at least 10 ms.</summary>
    public static long FrameMs(double fps) => (long)Math.Max(10, Math.Round(1000 / (fps is > 1 and < 1000 && double.IsFinite(fps) ? fps : 25)));

    public static long BackTarget(long now, double fps) => Math.Max(0, now - FrameMs(fps));
}

/// <summary>File names for screenshots: "Film name 1-02-03.png" (or "0-12.png" style for short videos), never overwriting.</summary>
public static class ScreenshotNames
{
    public static string For(string videoPath, long timeMs, string folder, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        var name = Path.GetFileNameWithoutExtension(videoPath);
        if (string.IsNullOrWhiteSpace(name)) name = "Screenshot";
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        if (name.Length > 120) name = name[..120];
        var t = TimeSpan.FromMilliseconds(Math.Max(0, timeMs));
        string stamp = t.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours}-{t.Minutes:00}-{t.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{t.Minutes}-{t.Seconds:00}");
        var path = Path.Combine(folder, $"{name} {stamp}.png");
        for (int i = 2; exists(path) && i < 10_000; i++) path = Path.Combine(folder, $"{name} {stamp} ({i}).png");
        return path;
    }
}
