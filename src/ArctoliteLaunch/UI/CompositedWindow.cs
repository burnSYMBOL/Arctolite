using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// 3.17 performance: see-through windows (the AI island, Edges' overlays, banners, Notification Center…) drawn by DWM on
/// the GPU instead of as WPF per-pixel layered windows. A layered window (AllowsTransparency) is presented with
/// UpdateLayeredWindow, which reads every frame back from the GPU; our see-through windows animate (the island's glow at
/// 30 fps, fades, slides), so that read-back was a steady cost.
/// <para>
/// The composited path: an ordinary borderless window (AllowsTransparency off), its non-client frame removed and its
/// "glass" extended over the whole client area (WindowChrome with GlassFrameThickness -1, DwmExtendFrameIntoClientArea
/// with margins -1) and a transparent composition background, so DWM blends WPF's per-pixel alpha (soft glows, shadows)
/// over the desktop exactly as before. DWM's own rounded corners and border are turned off so nothing is added.
/// The same recipe has drawn the launcher and Arctolite Center since 3.x.
/// </para>
/// <para>
/// One difference: the whole window rectangle takes input (a layered window lets clicks through where it's fully
/// transparent). Windows that relied on that are sized to their content on this path; windows that need WS_EX_TRANSPARENT
/// click-through keep the layered path (see <see cref="TransparencyPolicy"/>).
/// </para>
/// <para>
/// Fallback to the 3.16.3 path (AllowsTransparency, decided in the constructor because it can't change once the window
/// has a handle): Settings › Advanced › Compatibility rendering, safe start, DWM composition off, software rendering or
/// graphics tier below 2, a remote session, a failed start-up probe (a hidden window that extends its frame), or an
/// earlier window whose frame couldn't be extended. Each window kind logs its path once.
/// </para>
/// </summary>
internal static class CompositedWindow
{
    /// <summary>Settings › Advanced › Compatibility rendering (set by <see cref="DataService"/>).</summary>
    public static bool Compatibility { get; set; }

    static bool? _probe;
    static bool _failed;
    /// <summary>The DWM path failed somewhere (a window that took it may be showing an opaque background).</summary>
    internal static bool Failed => _failed;
    static readonly HashSet<string> Logged = new(StringComparer.Ordinal);

    /// <summary>
    /// Call from a see-through window's constructor (before it has a handle) in place of <c>AllowsTransparency = true</c>.
    /// Sets the window up for the path it gets and returns it. <paramref name="kind"/> names the window in the log.
    /// </summary>
    public static TransparencyPath Setup(Window w, string kind, bool needsClickThrough = false)
    {
        TransparencyPath path;
        string? reason;
        try
        {
            reason = TransparencyPolicy.Reason(Conditions(needsClickThrough));
            path = reason is null ? TransparencyPath.Composited : TransparencyPath.Layered;
        }
        catch (Exception ex) { path = TransparencyPath.Layered; reason = "decision failed: " + ex.Message; }

        if (path == TransparencyPath.Composited)
        {
            try { Compose(w, kind); }
            catch (Exception ex)
            {
                // Nothing has a handle yet: undo and take the 3.16.3 path for this window (and the rest).
                _failed = true;
                try { WindowChrome.SetWindowChrome(w, null); } catch { }
                path = TransparencyPath.Layered;
                reason = "set-up failed: " + ex.Message;
            }
        }
        if (path == TransparencyPath.Layered)
        {
            w.WindowStyle = WindowStyle.None;
            w.AllowsTransparency = true;
        }
        bool first;
        lock (Logged) first = Logged.Add(kind);
        if (first)
            Log.Note(path == TransparencyPath.Composited ? $"See-through window '{kind}': composited by DWM" : $"See-through window '{kind}': layered (3.16.3 path; {reason})");
        return path;
    }

    static TransparencyConditions Conditions(bool needsClickThrough)
    {
        if (needsClickThrough) return new TransparencyConditions { NeedsClickThrough = true };
        if (Compatibility) return new TransparencyConditions { Compatibility = true };
        if (LauncherWindow.SafeMode) return new TransparencyConditions { SafeMode = true };
        bool dwm = DwmIsCompositionEnabled(out bool on) >= 0 && on;
        return new TransparencyConditions
        {
            DwmComposition = dwm,
            RenderTier = RenderCapability.Tier >> 16,
            SoftwareRendering = RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly,
            RemoteSession = SystemParameters.IsRemoteSession,
            ProbeFailed = _failed || dwm && !ProbeOnce(),
        };
    }

    static bool ProbeOnce() { lock (Logged) return _probe ??= Probe(); }

    /// <summary>Once per process: a hidden 1×1 window with a transparent background extends its frame. False if it can't.</summary>
    static bool Probe()
    {
        try
        {
            var p = new HwndSourceParameters("Arctolite DWM probe")
            {
                WindowStyle = unchecked((int)0x80000000), // WS_POPUP, never shown
                ExtendedWindowStyle = 0x80 | 0x08000000, // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                PositionX = -32000, PositionY = -32000, Width = 1, Height = 1,
            };
            using var src = new HwndSource(p);
            if (src.CompositionTarget is not null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
            var m = new Platform.Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            int hr = Platform.Native.DwmExtendFrameIntoClientArea(src.Handle, ref m);
            if (hr < 0) Log.Note($"DWM probe: DwmExtendFrameIntoClientArea failed (0x{hr:X8}); see-through windows use the 3.16.3 path");
            return hr >= 0;
        }
        catch (Exception ex)
        {
            Log.Note("DWM probe failed (see-through windows use the 3.16.3 path): " + ex.Message);
            return false;
        }
    }

    static void Compose(Window w, string kind)
    {
        w.AllowsTransparency = false;
        w.WindowStyle = WindowStyle.None;
        w.ResizeMode = ResizeMode.NoResize;
        // No caption, no resize border, no rounded corners: the client area is the whole window, all of it "glass".
        WindowChrome.SetWindowChrome(w, new WindowChrome
        {
            CaptionHeight = 0, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false, NonClientFrameEdges = NonClientFrameEdges.None,
        });
        w.SourceInitialized += (_, _) => Extend(w, kind);
    }

    /// <summary>On the handle: a transparent composition background, glass over everything, and none of DWM's own frame look.</summary>
    static void Extend(Window w, string kind)
    {
        try
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;
            var src = HwndSource.FromHwnd(hwnd);
            if (src?.CompositionTarget is not null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
            var m = new Platform.Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            int hr = Platform.Native.DwmExtendFrameIntoClientArea(hwnd, ref m);
            // Windows 11 would otherwise round, outline (and so shadow) the window; 3.16.3 drew none of that.
            // (Both attributes are unknown to Windows 10, which draws neither for a borderless window: errors ignored.)
            int dontRound = DWMWCP_DONOTROUND;
            Platform.Native.DwmSetWindowAttribute(hwnd, Platform.Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref dontRound, sizeof(int));
            int noBorder = DWMWA_COLOR_NONE;
            Platform.Native.DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref noBorder, sizeof(int));
            if (hr < 0)
            {
                // This window is already committed (it has a handle); every later one takes the 3.16.3 path.
                _failed = true;
                Log.Error($"See-through window '{kind}': DwmExtendFrameIntoClientArea failed (0x{hr:X8}); later windows use the 3.16.3 path");
            }
        }
        catch (Exception ex)
        {
            _failed = true;
            Log.Error($"See-through window '{kind}': composited set-up failed; later windows use the 3.16.3 path", ex);
        }
    }

    const int DWMWCP_DONOTROUND = 1;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);

    [DllImport("dwmapi.dll")] static extern int DwmIsCompositionEnabled([MarshalAs(UnmanagedType.Bool)] out bool enabled);
}
