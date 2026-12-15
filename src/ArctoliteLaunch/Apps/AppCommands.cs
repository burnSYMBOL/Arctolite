using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Interop;
using Arctolite.Core.Apps.Edges;

namespace Arctolite.UI.Apps;

/// <summary>
/// Commands an Arctolite app window offers to edge gestures ("page.next" in Reader, "seek.forward" in Player…; ids in
/// <see cref="AppCommandIds"/>). An app registers once, usually in its constructor:
/// <code>AppCommands.Register(this, AppCommandIds.PageNext, () => _view?.Next());</code>
/// A swipe that resolves to "cmd:page.next" (Edges › In apps) then runs it when that window is in front; apps that
/// don't offer the command get its fallback keys instead. Registrations go away with the window. UI thread only.
/// </summary>
public static class AppCommands
{
    sealed class Entry
    {
        public string? App;
        public readonly Dictionary<string, Action> Commands = new(StringComparer.Ordinal);
    }

    static readonly ConditionalWeakTable<Window, Entry> Entries = new();

    /// <summary>Offers a command. <paramref name="app"/>: the Arctolite app key, for windows that aren't an <see cref="AppWindow"/>.</summary>
    public static void Register(Window window, string command, Action action, string? app = null)
    {
        var e = Entries.GetOrCreateValue(window);
        if (app is not null) e.App = app;
        e.Commands[command] = action;
    }

    /// <summary>Several at once: <c>AppCommands.Register(this, "player", (AppCommandIds.SeekForward, () => SkipBy(10)), …)</c>.</summary>
    public static void Register(Window window, string? app, params (string Command, Action Run)[] commands)
    {
        foreach (var (c, run) in commands) Register(window, c, run, app);
    }

    public static void Unregister(Window window, string command)
    {
        if (Entries.TryGetValue(window, out var e)) e.Commands.Remove(command);
    }

    /// <summary>The Arctolite app a window belongs to: what it registered as, or its <see cref="AppWindow.App"/>.</summary>
    public static string? AppKeyOf(Window? w)
    {
        if (w is null) return null;
        if (Entries.TryGetValue(w, out var e) && e.App is { Length: > 0 } a) return a;
        if (w is AppWindow aw) return aw.App.Key;
        // Secondary windows (a compose window, a picture-in-picture player) belong to their owner's app.
        return w.Owner is { } owner && owner != w ? AppKeyOf(owner) : null;
    }

    /// <summary>This process's WPF window with that handle, or null.</summary>
    public static Window? WindowFor(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || Application.Current is null) return null;
        foreach (Window w in Application.Current.Windows)
        {
            try { if (new WindowInteropHelper(w).Handle == hwnd) return w; }
            catch (InvalidOperationException) { }
        }
        return null;
    }

    public static bool Offers(Window w, string command) => Entries.TryGetValue(w, out var e) && e.Commands.ContainsKey(command);

    /// <summary>Runs the command in that window. False when it doesn't offer it (send the fallback keys instead).</summary>
    public static bool TryRun(Window? w, string command)
    {
        if (w is null || !Entries.TryGetValue(w, out var e) || !e.Commands.TryGetValue(command, out var run)) return false;
        try { run(); }
        catch (Exception ex) { Services.Log.Warn($"App command {command}: " + ex.Message); }
        return true;
    }
}
