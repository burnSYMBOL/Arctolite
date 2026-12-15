using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Arctolite.UI.Apps.Messages;

/// <summary>
/// Keeps Phone Link in the background while Messages selects something in its window (a conversation, its Messages
/// page). Selecting a WinUI list item through UI Automation can make Phone Link activate itself; this
/// <list type="bullet">
/// <item>remembers the window in front (Arctolite's) and Phone Link's placement (minimised, normal, maximised) first;</item>
/// <item>while it's held, locks foreground changes (LockSetForegroundWindow, allowed only while our process is in
/// front, which it is after the user tapped a conversation), so Phone Link's own attempt to come forward fails;</item>
/// <item>when disposed, gives the remembered window the foreground back if Phone Link got it anyway (a few tries) and
/// puts Phone Link back the way it was (minimised again without activating it). It never moves, hides or resizes
/// Phone Link's window beyond restoring its own earlier state.</item>
/// </list>
/// Use on the automation worker thread: Dispose waits briefly (up to ~1 s) for Phone Link to settle.
/// </summary>
internal sealed class ForegroundKeeper : IDisposable
{
    readonly IntPtr _phoneLink, _front;
    readonly bool _wasMinimised, _locked;
    public string Note { get; private set; } = "";

    ForegroundKeeper(IntPtr phoneLink)
    {
        _phoneLink = phoneLink;
        var fg = GetForegroundWindow();
        _front = fg == IntPtr.Zero ? IntPtr.Zero : GetAncestor(fg, GA_ROOT);
        if (_front == _phoneLink) _front = IntPtr.Zero; // Phone Link is the user's window in front: leave it be
        _wasMinimised = IsIconic(_phoneLink);
        if (_front != IntPtr.Zero)
        {
            try { _locked = LockSetForegroundWindow(LSFW_LOCK); } catch (Exception) { }
        }
    }

    /// <summary>A keeper for Phone Link's window (null when it has no handle; then there's nothing to keep).</summary>
    public static ForegroundKeeper? For(AutomationElement phoneLinkWindow)
    {
        IntPtr h;
        try { h = new IntPtr(phoneLinkWindow.Current.NativeWindowHandle); } catch (Exception) { return null; }
        return h == IntPtr.Zero ? null : new ForegroundKeeper(h);
    }

    /// <summary>Un-minimises Phone Link's window without activating it (it stays behind). False when it can't.</summary>
    public static bool RestoreWithoutActivating(AutomationElement window)
    {
        try
        {
            var h = new IntPtr(window.Current.NativeWindowHandle);
            if (h == IntPtr.Zero || !IsIconic(h)) return false;
            ShowWindow(h, SW_SHOWNOACTIVATE);
            return !IsIconic(h);
        }
        catch (Exception) { return false; }
    }

    public void Dispose()
    {
        var notes = new List<string>();
        try
        {
            // Phone Link activates (if it does) a moment after the selection: wait while the lock still holds.
            // The unlock is in a finally: a lock left behind would block every app's foreground changes.
            try { Thread.Sleep(220); }
            finally { if (_locked) { try { LockSetForegroundWindow(LSFW_UNLOCK); } catch (Exception) { } } }
            for (int i = 0; i < 6; i++)
            {
                bool changed = false;
                if (_front != IntPtr.Zero && IsWindow(_front) && Root(GetForegroundWindow()) == _phoneLink)
                {
                    ForceForeground(_front);
                    changed = true;
                    if (i == 0) notes.Add("Phone Link came forward: gave the foreground back");
                }
                if (_wasMinimised && IsWindow(_phoneLink) && !IsIconic(_phoneLink))
                {
                    ShowWindow(_phoneLink, SW_SHOWMINNOACTIVATE);
                    changed = true;
                    if (!notes.Contains("minimised Phone Link again")) notes.Add("minimised Phone Link again");
                }
                if (!changed && i > 0) break;
                Thread.Sleep(i == 0 ? 120 : 90);
            }
        }
        catch (Exception ex) { notes.Add("restore failed: " + ex.GetType().Name); }
        Note = string.Join("; ", notes);
        if (Note.Length > 0) PhoneLinkSender.Note("background", Note);
    }

    static IntPtr Root(IntPtr h) => h == IntPtr.Zero ? IntPtr.Zero : GetAncestor(h, GA_ROOT);

    /// <summary>
    /// Puts <paramref name="h"/> in front even though another process (Phone Link) now has the foreground: attaches
    /// to the foreground thread's input for the call, the documented way a background thread may hand focus back.
    /// </summary>
    internal static void ForceForeground(IntPtr h)
    {
        if (h == IntPtr.Zero || !IsWindow(h)) return;
        if (SetForegroundWindow(h) && Root(GetForegroundWindow()) == h) return;
        uint me = GetCurrentThreadId();
        uint fgThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        uint target = GetWindowThreadProcessId(h, out _);
        bool a1 = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        bool a2 = target != 0 && target != me && target != fgThread && AttachThreadInput(me, target, true);
        try
        {
            BringWindowToTop(h);
            SetForegroundWindow(h);
        }
        finally
        {
            if (a2) AttachThreadInput(me, target, false);
            if (a1) AttachThreadInput(me, fgThread, false);
        }
    }

    const uint GA_ROOT = 2, LSFW_LOCK = 1, LSFW_UNLOCK = 2;
    const int SW_SHOWMINNOACTIVATE = 7, SW_SHOWNOACTIVATE = 4;

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] static extern bool LockSetForegroundWindow(uint code);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
