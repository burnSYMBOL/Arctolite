using System.Windows.Media;
using Arctolite.Platform;
using Arctolite.Services;

namespace Arctolite;

/// <summary>
/// Making sure the launcher always reaches the screen: if something at start-up fails, it still shows, and says why in
/// the log.
/// </summary>
public sealed partial class LauncherWindow
{
    /// <summary>
    /// Safe start (--safe, or after a start that never reached the screen or hung): the newer extras stay off this
    /// session — search bar placement over the grid, coming back to the last page/folder, the what's-new offer and
    /// Arctolite Edges — so the launcher itself always comes up.
    /// </summary>
    public static bool SafeMode { get; set; }

    /// <summary>The launcher has drawn at least one frame on screen.</summary>
    public bool HasRendered { get; private set; }

    public event Action? FirstRendered;

    public void WatchFirstRender()
    {
        ContentRendered += (_, _) =>
        {
            if (HasRendered) return;
            HasRendered = true;
            FirstRendered?.Invoke();
        };
    }

    /// <summary>Puts the launcher on screen the plainest way: background drawn again, fully faded in, in front.</summary>
    public void ForceVisible(string why)
    {
        Log.Note("Showing the launcher the safe way: " + why);
        try
        {
            try { ApplyBackground(); } catch (Exception ex) { Log.Warn("Safe background: " + ex.Message); }
            if (WindowState == System.Windows.WindowState.Minimized) WindowState = System.Windows.WindowState.Normal;
            if (!IsVisible) Show();
            try { PositionOnTargetScreen(); } catch (Exception ex) { Log.Warn("Safe position: " + ex.Message); }
            if (!IsOnAScreen)
            {
                // No window handle yet, or the target screen couldn't be found: the whole primary screen (the window
                // starts parked at -32000).
                Log.Note("The launcher wasn't on any screen: moved to the primary screen");
                Left = 0; Top = 0;
                Width = System.Windows.SystemParameters.PrimaryScreenWidth;
                Height = System.Windows.SystemParameters.PrimaryScreenHeight;
            }
            Opacity = 1;
            UI.Anim.Set(_content, OpacityProperty, 1);
            UI.Anim.Set(_bg, OpacityProperty, 1);
            UI.Anim.Set(_contentScale, System.Windows.Media.ScaleTransform.ScaleXProperty, 1);
            UI.Anim.Set(_contentScale, System.Windows.Media.ScaleTransform.ScaleYProperty, 1);
            if (Background is SolidColorBrush { Color.A: < 0xFF }) Background = Brushes.Black;
            Activate();
            if (_hwnd is not null) Native.SetForegroundWindow(_hwnd.Handle);
        }
        catch (Exception ex) { Log.Error("Safe show", ex); }
    }

    /// <summary>Most of the window lies on one of the screens (not parked off-screen at -32000, not on a monitor that's gone).</summary>
    public bool IsOnAScreen
    {
        get
        {
            try
            {
                var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                if (h == IntPtr.Zero || !GetWindowRect(h, out var r)) return false;
                var win = System.Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                long area = (long)win.Width * win.Height;
                if (area <= 0) return false;
                long seen = 0;
                foreach (var screen in System.Windows.Forms.Screen.AllScreens)
                {
                    var i = System.Drawing.Rectangle.Intersect(win, screen.Bounds);
                    if (!i.IsEmpty) seen += (long)i.Width * i.Height;
                }
                return seen * 2 >= area;
            }
            catch { return true; } // can't tell: don't move it
        }
    }

    /// <summary>The window in front belongs to another program (the user is working in another app; not the desktop or taskbar).</summary>
    public bool AnotherAppInFront
    {
        get
        {
            try
            {
                var fg = Native.GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                Native.GetWindowThreadProcessId(fg, out var pid);
                if (pid == 0 || pid == Environment.ProcessId) return false;
                // The desktop and the taskbar aren't an app the user opened.
                var cls = new System.Text.StringBuilder(64);
                _ = GetClassName(fg, cls, cls.Capacity);
                return cls.ToString() is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW");
            }
            catch { return false; }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hWnd, out Native.RECT rect);
}
