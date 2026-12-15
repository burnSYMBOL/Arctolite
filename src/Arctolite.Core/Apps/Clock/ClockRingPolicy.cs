namespace Arctolite.Core.Apps.Clock;

/// <summary>
/// Who makes an alarm or timer audible (pure, unit-tested).
/// <para>
/// 3.11 rang in the app only while a Clock window was open; otherwise the only sound was Windows' scheduled alarm
/// toast. Windows silences that toast whenever its own quiet rules apply — notably "Do not disturb when using an
/// app in full-screen mode", and Arctolite Home is a full-screen window — and the notification hub only added a
/// silent banner. So a timer started from Home, the AI or the Live Activity, with Clock closed, could end without
/// a sound. Now: while Arctolite runs, its resident Clock engine always rings itself (a looping sound until Stop),
/// whatever the notification settings, Do not disturb or the hub decide; Windows' toast is only the fallback for
/// when Arctolite isn't running, and is taken back just before the app rings so nothing rings twice.
/// </para>
/// </summary>
public static class ClockRingPolicy
{
    /// <summary>How long before it's due the app takes Windows' toast back and rings itself instead.</summary>
    public static readonly TimeSpan HandOver = TimeSpan.FromSeconds(60);

    /// <summary>How late an in-app ring may still be (the PC slept through it): later than this, it's just a notification.</summary>
    public static readonly TimeSpan MaxLate = TimeSpan.FromMinutes(30);

    /// <summary>Keep Windows' scheduled toast for something due in <paramref name="untilDue"/>?</summary>
    /// <param name="appRings">Arctolite is running with its Clock engine (it will ring itself).</param>
    public static bool KeepWindowsToast(bool appRings, TimeSpan untilDue) => !appRings || untilDue >= HandOver;

    /// <summary>
    /// Ring in the app now for something due at <paramref name="due"/>? Only the engine's view counts: notification
    /// switches, Do not disturb, banners and "user is in Arctolite" never silence an alarm or timer.
    /// </summary>
    /// <param name="appRings">The engine is running.</param>
    /// <param name="due">When it was due (local).</param>
    /// <param name="lastCheck">The engine's previous check (local): due after it means it came due while the engine watched.</param>
    /// <param name="now">Now (local).</param>
    public static bool RingInApp(bool appRings, DateTime due, DateTime lastCheck, DateTime now) =>
        appRings && due <= now && due > lastCheck && now - due <= MaxLate;
}
