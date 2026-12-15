using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Arctolite.Services;

/// <summary>Opens the Windows notification area ("system tray") from the launcher's window bar.</summary>
public static class SystemTray
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);

    /// <summary>
    /// Clicks the taskbar's "Show hidden icons" (^) button through UI Automation. Only the notification area is
    /// searched (never the app buttons), and only by the chevron's fixed IDs, not by its (translated) name.
    /// False if there isn't one (for example when Windows shows every icon on the taskbar).
    /// </summary>
    public static bool OpenOverflow()
    {
        try
        {
            var tray = FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero) return false;
            // Windows 10: the notification area is its own window, and the chevron's control id is 1502.
            var notify = FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);
            if (notify != IntPtr.Zero)
            {
                var b = AutomationElement.FromHandle(notify).FindFirst(TreeScope.Descendants, new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                    new OrCondition(new PropertyCondition(AutomationElement.AutomationIdProperty, "1502"), new PropertyCondition(AutomationElement.NameProperty, "Notification Chevron"))));
                if (b is not null && Press(b)) return true;
            }
            // Windows 11: one XAML taskbar; the chevron's AutomationId is "SystemTrayIcon".
            var chevron = AutomationElement.FromHandle(tray).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon"));
            return chevron is not null && Press(chevron);
        }
        catch (Exception ex) { Log.Info("System tray: " + ex.Message); }
        return false;
    }

    static bool Press(AutomationElement b)
    {
        if (b.TryGetCurrentPattern(InvokePattern.Pattern, out var p)) { ((InvokePattern)p).Invoke(); return true; }
        if (b.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var x)) { ((ExpandCollapsePattern)x).Expand(); return true; }
        if (b.TryGetCurrentPattern(TogglePattern.Pattern, out var t)) { ((TogglePattern)t).Toggle(); return true; }
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public KEYBDINPUT ki; public long pad; }
    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);

    /// <summary>Windows + B: moves keyboard focus to the notification area (the icons are then a Tab / arrow away).</summary>
    public static void FocusNotificationArea()
    {
        const ushort VK_LWIN = 0x5B, VK_B = 0x42;
        const uint KEYUP = 0x0002;
        INPUT K(ushort vk, uint flags) => new() { type = 1, ki = new KEYBDINPUT { vk = vk, flags = flags } };
        var seq = new[] { K(VK_LWIN, 0), K(VK_B, 0), K(VK_B, KEYUP), K(VK_LWIN, KEYUP) };
        try { SendInput((uint)seq.Length, seq, Marshal.SizeOf<INPUT>()); } catch (Exception ex) { Log.Info("Win+B: " + ex.Message); }
    }
}
