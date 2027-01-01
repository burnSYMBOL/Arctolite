using Arctolite.Services;
using Avalonia.Platform;

namespace Arctolite.UI;

/// <summary>Knows whether any of a window can be seen (not minimised, hidden, covered, on another desktop, or with the display asleep). macOS says when that changes; nothing is asked over and over.</summary>
public sealed class Sight
{
    readonly Window _w; nint _ns, _token; bool _covered; public bool Seen => _w.IsVisible && _w.WindowState != WindowState.Minimized && !_covered; public event Action? Changed;
    public Sight(Window w)
    {
        _w = w; w.PropertyChanged += (_, e) => { if (e.Property == Window.WindowStateProperty || e.Property == Visual.IsVisibleProperty) Changed?.Invoke(); };
        w.Opened += (_, _) => { if (_token != 0 || Mac.Quiet || w.TryGetPlatformHandle() is not IMacOSTopLevelPlatformHandle h || (_ns = h.NSWindow) == 0) return; _token = Mac.Listen("NSWindowDidChangeOcclusionStateNotification", _ns, () => Dispatcher.UIThread.Post(Look)); Look(); };
        w.Closed += (_, _) => { Mac.Unlisten(_token); _token = 0; _ns = 0; };
    }
    void Look() { if (_ns == 0) return; bool c = ((long)Mac.Send(_ns, Mac.S("occlusionState")) & 2) == 0; if (c == _covered) return; _covered = c; Changed?.Invoke(); }
    /// <summary>The checks: as if another window covered it.</summary>
    internal void Pretend(bool covered) { _covered = covered; Changed?.Invoke(); }
}
