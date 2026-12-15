using System.Windows;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Microsoft.Win32;

namespace Arctolite.UI;

/// <summary>
/// Windows' light/dark app setting, for looks that match Windows (<see cref="AppLook.Auto"/>): what it is now, and an
/// event when it changes (raised on the UI thread), so those windows switch between Light and Dark live.
/// </summary>
public static class SystemTheme
{
    /// <summary>Windows' apps are set to light (Settings › Personalization › Colors).</summary>
    public static bool IsLight => Looks.WindowsLight;

    /// <summary>Windows switched between light and dark.</summary>
    public static event Action? Changed;

    static bool _hooked, _last;

    /// <summary>Starts listening for Windows' setting (once per process; needs the WPF application).</summary>
    public static void Hook()
    {
        if (_hooked) return;
        var ui = Application.Current?.Dispatcher;
        if (ui is null) return;
        _hooked = true;
        _last = IsLight;
        try
        {
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                    ui.BeginInvoke(Check);
            };
        }
        catch (Exception ex) { Log.Warn("Windows theme: " + ex.Message); }
    }

    /// <summary>Windows' own frame and resize border in dark or light, to match the window's look.</summary>
    public static void SetDarkFrame(Window w, bool dark)
    {
        var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return;
        int v = dark ? 1 : 0;
        try { Arctolite.Platform.Native.DwmSetWindowAttribute(h, Arctolite.Platform.Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref v, sizeof(int)); }
        catch (Exception ex) { Log.Warn("Dark frame: " + ex.Message); }
    }

    static void Check()
    {
        var now = IsLight;
        if (now == _last) return;
        _last = now;
        Changed?.Invoke();
    }
}
