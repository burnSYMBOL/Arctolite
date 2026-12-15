using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Services;
using Microsoft.Win32;

namespace Arctolite.UI;

/// <summary>
/// 3.20.3: after the PC wakes, the display comes back on or the session is unlocked, every shown Arctolite window has
/// its picture rebuilt: WPF's graphics surface is dropped for one frame (software) and made again (GPU), then redrawn.
/// Some graphics drivers leave a WPF window's surface dead after a sleep or a lock: the window keeps its last picture,
/// looks frozen and seems to ignore every tap and click, while other apps work. Rebuilding the surface cures that; at
/// worst a window blinks once right after unlocking. Windows already drawn in software are left alone.
/// </summary>
internal static class RedrawKick
{
    static bool _installed, _away;
    static long _lastKick = long.MinValue / 2;

    public static void Install(Dispatcher ui)
    {
        if (_installed) return;
        _installed = true;
        try
        {
            Seen.Presence.EnsureGlobalInstalled();
            Seen.Presence.SystemChanged += () =>
            {
                bool away = Seen.Presence.SessionLocked || Seen.Presence.DisplayOff;
                bool back = _away && !away;
                _away = away;
                if (back) Kick(ui, "the PC is back (unlocked, display on)");
            };
            SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == PowerModes.Resume) Kick(ui, "the PC woke"); };
        }
        catch (Exception ex) { Log.Note("Redraw kick: " + ex.Message); }
    }

    static void Kick(Dispatcher ui, string why)
    {
        try
        {
            ui.BeginInvoke(() =>
            {
                long now = Environment.TickCount64;
                if (now - _lastKick < 3000) return; // a wake brings several events: one rebuild is enough
                _lastKick = now;
                if (RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly) { Log.Note("Redraw kick: " + why + " (software rendering: nothing to rebuild)"); return; }
                var targets = new List<(Window w, HwndTarget t)>();
                foreach (Window w in Application.Current.Windows)
                {
                    try
                    {
                        if (!w.IsVisible) continue;
                        if (PresentationSource.FromVisual(w) is HwndSource { IsDisposed: false, CompositionTarget: { RenderMode: RenderMode.Default } t })
                        {
                            t.RenderMode = RenderMode.SoftwareOnly;
                            targets.Add((w, t));
                        }
                    }
                    catch (Exception ex) { Log.Note("Redraw kick (window): " + ex.Message); }
                }
                if (targets.Count == 0) return;
                // Back to the GPU once the software frame has gone through: a brand-new hardware surface.
                ui.BeginInvoke(() =>
                {
                    foreach (var (w, t) in targets)
                    {
                        try { if (t.RenderMode == RenderMode.SoftwareOnly) t.RenderMode = RenderMode.Default; w.InvalidateVisual(); }
                        catch (Exception ex) { Log.Note("Redraw kick (restore): " + ex.Message); }
                    }
                    Log.Note($"Redraw kick: {why}; rebuilt {targets.Count} window picture(s)");
                }, DispatcherPriority.ContextIdle);
            }, DispatcherPriority.Background);
        }
        catch (Exception ex) { Log.Note("Redraw kick: " + ex.Message); }
    }
}
