using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// 3.17: tells the accent clock and the glows when nobody can see them, by events (no polling): the display turning off
/// or on (GUID_CONSOLE_DISPLAY_STATE), the PC locking (session switch), Windows' battery saver / energy saver
/// (GUID_POWER_SAVING_STATUS, GUID_ENERGY_SAVER_STATUS, PowerManager), the power source, Arctolite windows being
/// minimized, hidden, shown or moved to another virtual desktop (DWM cloaking, from the shared WinEventHub, filtered to this
/// process). Each change raises <see cref="Changed"/> on the UI thread; the clock then looks again.
/// <para>
/// If anything here fails to install, <see cref="Installed"/> stays false and the clock keeps 3.16.3's 1 s watchdog.
/// </para>
/// </summary>
internal static class GlowWatch
{
    // 3.17 review: the display, lock and battery/energy-saver state come from Seen.Presence's one message-only window
    // and power registrations (no second listener).
    /// <summary>The display is on (or dimmed). False only after Windows said it's off.</summary>
    /// Compatibility rendering: always on (nothing pauses, as in 3.16.3).
    public static bool DisplayOn => Seen.Presence.Compatibility || !Seen.Presence.DisplayOff;
    /// <summary>The PC is locked (or switched to another user). Compatibility rendering: never (nothing pauses).</summary>
    public static bool SessionLocked => !Seen.Presence.Compatibility && Seen.Presence.SessionLocked;
    /// <summary>Windows' battery saver or energy saver is on (from Windows' notifications, beside GetSystemPowerStatus).</summary>
    public static bool SaverOn => Seen.Presence.EnergySaver || _energySaver;
    /// <summary>All the events are wired (otherwise the clock polls once a second, like 3.16.3).</summary>
    public static bool Installed { get; private set; }
    /// <summary>Raised on the UI thread when anything above, or an Arctolite window's state, changed.</summary>
    public static event Action? Changed;

    static bool _tried, _energySaver;
    static Dispatcher? _dispatcher;
    static DispatcherTimer? _late;
    static readonly ConditionalWeakTable<Window, object> Hooked = new();

    /// <summary>Wires the events once (on the UI thread). Safe to call again.</summary>
    public static void EnsureInstalled()
    {
        if (_tried) return;
        _tried = true;
        try
        {
            _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            // Display, lock, battery/energy saver and power source: Presence's single listener (one message-only window).
            Seen.Presence.EnsureGlobalInstalled();
            Seen.Presence.SystemChanged += () => Post(Raise);
            try
            {
                _energySaver = Windows.System.Power.PowerManager.EnergySaverStatus == Windows.System.Power.EnergySaverStatus.On;
                Windows.System.Power.PowerManager.EnergySaverStatusChanged += (_, _) =>
                {
                    bool on = false;
                    try { on = Windows.System.Power.PowerManager.EnergySaverStatus == Windows.System.Power.EnergySaverStatus.On; } catch { }
                    Post(() => { _energySaver = on; Raise(); });
                };
            }
            catch (Exception ex) { Log.Info("Glow watch: energy saver status: " + ex.Message); }
            // High contrast, Windows' animation effects … (3.16.3's 1 s watchdog noticed these too).
            SystemParameters.StaticPropertyChanged += (_, _) => Post(Raise);
            // 3.18: cloak/uncloak of our windows from the app's shared WinEvent hooks (no hook of our own).
            Platform.WinEventHub.EnsureInstalled();
            Platform.WinEventHub.Event += OnWinEvent;
            // Every Arctolite window: minimized, restored, shown, hidden, resized or closed → look again.
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => { if (s is Window w) Watch(w); }));
            if (Application.Current is { } app) foreach (Window w in app.Windows) Watch(w);
            Installed = Seen.Presence.PowerEventsInstalled && Platform.WinEventHub.Installed;
            if (!Installed) Log.Note("Glow watch: Windows' notifications aren't available; the accent clock checks once a second instead.");
        }
        catch (Exception ex)
        {
            Installed = false;
            Log.Note("Glow watch: " + ex.Message + " (the accent clock checks once a second instead)");
        }
    }

    /// <summary>Looks again whenever this window is minimized, restored, shown, hidden, resized or closed.</summary>
    public static void Watch(Window? w)
    {
        if (w is null || Hooked.TryGetValue(w, out _)) return;
        Hooked.Add(w, new object());
        w.StateChanged += (_, _) => RaiseWithLateLook();
        w.IsVisibleChanged += (_, _) => RaiseWithLateLook();
        w.SizeChanged += (_, _) => Raise();
        w.Closed += (_, _) => Raise();
        // 3.22.2: covered or uncovered by other windows: look again (a covered window's glows stand still).
        try { Seen.Presence.For(w).Changed += (_, _) => Raise(); } catch { }
    }

    /// <summary>The window is cloaked by DWM (on another virtual desktop, or hidden by the shell).</summary>
    public static bool Cloaked(Window? w)
    {
        if (w is null) return false;
        try
        {
            var h = new WindowInteropHelper(w).Handle;
            return h != IntPtr.Zero && DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out int c, sizeof(int)) == 0 && c != 0;
        }
        catch { return false; }
    }

    static void Raise()
    {
        try { Changed?.Invoke(); } catch (Exception ex) { Log.Note("Glow watch: " + ex.Message); }
    }

    /// <summary>Looks now and once more a moment later (a window fading in from transparent counts only once it's visible).</summary>
    static void RaiseWithLateLook()
    {
        Raise();
        if (_dispatcher is null) return;
        if (_late is null)
        {
            _late = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMilliseconds(800) };
            _late.Tick += (_, _) => { _late!.Stop(); Raise(); };
        }
        _late.Stop();
        _late.Start();
    }

    static void Post(Action a)
    {
        var d = _dispatcher;
        if (d is null || d.HasShutdownStarted) return;
        if (d.CheckAccess()) a();
        else d.BeginInvoke(DispatcherPriority.Background, a);
    }

    static void OnWinEvent(uint ev, IntPtr hwnd, int idObject, int idChild)
    {
        if (ev is not (EVENT_OBJECT_CLOAKED or EVENT_OBJECT_UNCLOAKED) || idObject != 0 /* OBJID_WINDOW */) return;
        // (3.17 hooked these for this process only; the shared hook sees every process's, so filter here.)
        if (Platform.WinEventHub.ProcessOf(hwnd) != OwnPid) return;
        Post(Raise);
    }

    static readonly int OwnPid = Environment.ProcessId;
    const uint EVENT_OBJECT_CLOAKED = 0x8017, EVENT_OBJECT_UNCLOAKED = 0x8018;
    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
}
