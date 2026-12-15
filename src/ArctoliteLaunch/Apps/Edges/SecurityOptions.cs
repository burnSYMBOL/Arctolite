using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Apps.Edges;
using Arctolite.Services;
using Microsoft.Win32;

namespace Arctolite.UI.Apps.Edges;

/// <summary>
/// The "Ctrl+Alt+Delete" action. Windows reserves the real secure attention sequence for itself: an ordinary app can't
/// send it (SendInput's Ctrl+Alt+Del is ignored). sas.dll's SendSAS works only when the SoftwareSASGeneration policy
/// allows apps to and the calling app has UI access (an accessibility app signed and installed in Program Files) —
/// that's tried first. Otherwise Arctolite shows its own security options with the same choices: Lock, Switch user,
/// Sign out, Change password and Task Manager.
/// </summary>
internal static class SecurityOptions
{
    [DllImport("sas.dll")] static extern void SendSAS([MarshalAs(UnmanagedType.Bool)] bool asUser);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int retLen);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSDisconnectSession(IntPtr server, int sessionId, bool wait);

    const int TokenUIAccess = 26, WTS_CURRENT_SESSION = -1;
    const uint TOKEN_QUERY = 0x8;

    /// <summary>Ctrl+Alt+Delete: the real one if Windows lets this app send it, otherwise Arctolite's security options.</summary>
    public static void Run()
    {
        if (TrySendSas()) return;
        Show();
    }

    /// <summary>
    /// Whether the policy (HKLM…\Policies\System › SoftwareSASGeneration = 2 or 3: "Ease of Access applications") and
    /// this process (UI access) allow SendSAS. SendSAS itself returns nothing, so both are checked first.
    /// </summary>
    static bool TrySendSas()
    {
        try
        {
            var v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "SoftwareSASGeneration", 0);
            if (v is not int policy || policy is not (2 or 3)) return false;
            if (!HasUiAccess()) return false;
            SendSAS(asUser: true);
            return true;
        }
        catch (Exception ex) { Log.Warn("Ctrl+Alt+Delete: " + ex.Message); return false; }
    }

    static bool HasUiAccess()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, out var token)) return false;
        try { return GetTokenInformation(token, TokenUIAccess, out var ui, sizeof(int), out _) && ui != 0; }
        finally { CloseHandle(token); }
    }

    /// <summary>Arctolite's security options sheet on the monitor with the pointer.</summary>
    public static void Show()
    {
        var (x, y) = EdgesWin32.Cursor();
        var mon = HandleGeometry.MonitorAt(EdgesWin32.Monitors(), x, y);
        if (mon is null) return;
        new SecurityOptionsOverlay(mon).ShowAt(mon.Bounds);
    }

    public static void SwitchUser()
    {
        // Back to the sign-in screen with this session kept running (what "Switch user" does).
        try { if (WTSDisconnectSession(IntPtr.Zero, WTS_CURRENT_SESSION, false)) return; }
        catch (Exception ex) { Log.Warn("Switch user: " + ex.Message); }
        EdgesApp.Shell("tsdiscon.exe"); // (not on Windows Home)
    }

    public static void SignOut() => ConfirmOverlay.Ask("Sign out? Unsaved work in open apps may be lost.", "Sign out", () =>
    {
        var err = PowerService.Run(PowerAction.SignOut);
        if (err is not null) EdgesService.Current?.Flash(err);
    });

    public static void ChangePassword() => EdgesApp.Shell("ms-settings:signinoptions");

    public static void TaskManager() => EdgesApp.Shell("taskmgr.exe");
}

/// <summary>Arctolite's stand-in for the Ctrl+Alt+Delete screen: big buttons over a dimmed screen. Never takes focus.</summary>
internal sealed class SecurityOptionsOverlay : EdgesOverlay
{
    public SecurityOptionsOverlay(MonitorInfo mon) : base(false, "Arctolite security options")
    {
        Monitor = mon;
        var root = new Grid { Background = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)) };
        root.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == root) Close(); };
        root.TouchUp += (_, e) => { if (e.OriginalSource == root) Close(); };
        var card = new Border
        {
            Background = EdgesUi.Glass, BorderBrush = EdgesUi.Rim, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(26),
            Padding = new Thickness(28, 22, 28, 22), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = 380,
        };
        var stack = new StackPanel();
        stack.Children.Add(Ui.Text("Security options", 22, EdgesUi.White, FontWeights.SemiBold));
        var note = Ui.Text("Windows only lets itself open the real Ctrl+Alt+Delete screen. These are the same choices.", 13, EdgesUi.Soft, wrap: true);
        note.Margin = new Thickness(0, 6, 0, 14);
        stack.Children.Add(note);
        void Item(string glyph, string text, Action run)
        {
            var b = new GlassButton(glyph, text) { Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Stretch, Height = 52 };
            b.Click += () => { Close(); run(); };
            stack.Children.Add(b);
        }
        Item("", "Lock", () => EdgesWin32.LockWorkStation());
        Item("", "Switch user", SecurityOptions.SwitchUser);
        Item("", "Sign out", SecurityOptions.SignOut);
        Item("", "Change a password", SecurityOptions.ChangePassword);
        Item("", "Task Manager", SecurityOptions.TaskManager);
        var cancel = new GlassButton(null, "Cancel", accent: true) { Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        cancel.Click += Close;
        stack.Children.Add(cancel);
        card.Child = stack;
        root.Children.Add(card);
        Content = root;
    }
}
