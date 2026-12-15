using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Interop;
using Arctolite.Platform;

namespace Arctolite.UI;

/// <summary>
/// Every open Arctolite app window (the apps built on <see cref="Apps.AppWindow"/>, and Files, Player, Photos and
/// Browser windows): registered by <see cref="WindowButtons.KeepAboveTaskbarWhileActive"/>, which all of them call.
/// The launcher uses it to come back when you close the app you were in, to list these windows in the window
/// switcher, and to keep its edge panels (Arctolite Center, open windows) above a full-screen app.
/// </summary>
public static class ArctoliteWindows
{
    sealed class Entry
    {
        public required Window Window;
        public required string App;
        public IntPtr Handle;
        public bool WasActive;
    }

    static readonly List<Entry> Open_ = new();
    static readonly ConcurrentDictionary<IntPtr, byte> Handles = new();
    static int _handOff, _handOffAt;

    /// <summary>An app window was activated (it may just have gone topmost: anything that must stay above it re-raises).</summary>
    public static event Action<Window>? Activated;

    /// <summary>
    /// An app window closed. <c>wasForeground</c>: it was the window you were using (closed with its X, Alt+F4…), not
    /// one closed in the background; <c>sameAppLeft</c>: another window of the same app is still open (a second
    /// browser window, Mail behind its compose window); <c>handOff</c>: the app is opening another Arctolite app in
    /// its place (<see cref="HandOff"/>).
    /// </summary>
    public static event Action<Window, bool, bool, bool>? Closed;

    /// <summary>Is this one of the Arctolite app windows? (Any thread.)</summary>
    public static bool IsAppWindow(IntPtr hwnd) => hwnd != IntPtr.Zero && Handles.ContainsKey(hwnd);

    /// <summary>The Arctolite app windows open right now (UI thread).</summary>
    public static IReadOnlyList<Window> OpenWindows => Open_.Select(e => e.Window).ToList();

    /// <summary>
    /// Call just before closing an app window to switch to another Arctolite app (Browser's "back to News"): the
    /// launcher then doesn't come forward over the app you're going to.
    /// </summary>
    public static void HandOff() => _handOff = _handOffAt = Environment.TickCount | 1;

    /// <summary>
    /// An app handed over to another Arctolite app moments ago (<see cref="HandOff"/>): the launcher, waiting behind,
    /// stays there even if Windows briefly activates it between the two windows.
    /// </summary>
    public static bool HandingOff => _handOffAt != 0 && unchecked(Environment.TickCount - _handOffAt) < 2500;

    /// <summary>Is the window in front one of the Arctolite app windows? (Any thread.)</summary>
    public static bool AppInFront => IsAppWindow(Native.GetForegroundWindow());

    public static void Register(Window w)
    {
        if (Open_.Any(e => e.Window == w)) return;
        var entry = new Entry { Window = w, App = w is Apps.AppWindow aw ? aw.App.Key : w.GetType().Name };
        Open_.Add(entry);
        void Track()
        {
            var h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            entry.Handle = h;
            Handles[h] = 0;
        }
        Track();
        w.SourceInitialized += (_, _) => Track();
        w.Activated += (_, _) =>
        {
            if (entry.Handle == IntPtr.Zero) Track();
            try { Activated?.Invoke(w); } catch (Exception ex) { Services.Log.Warn("App window activated: " + ex.Message); }
        };
        // Whether it was the window in use is read as it starts closing: by Closed, Windows has already moved
        // activation on to the next window.
        w.Closing += (_, _) => entry.WasActive = w.IsActive || (entry.Handle != IntPtr.Zero && Native.GetForegroundWindow() == entry.Handle);
        w.Closed += (_, _) =>
        {
            Open_.Remove(entry);
            if (entry.Handle != IntPtr.Zero) Handles.TryRemove(entry.Handle, out _);
            bool sameApp = Open_.Any(e => e.App == entry.App && e.Window.IsVisible);
            bool handOff = _handOff != 0 && unchecked(Environment.TickCount - _handOff) < 3000;
            if (handOff) _handOff = 0;
            try { Closed?.Invoke(w, entry.WasActive, sameApp, handOff); }
            catch (Exception ex) { Services.Log.Warn("App window closed: " + ex.Message); }
        };
    }
}
