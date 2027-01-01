using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Visibility;
using Arctolite.Services;

namespace Arctolite.UI.Seen;

/// <summary>
/// Whether an element can be seen: loaded, <c>IsVisible</c> (so not on a collapsed page or a closed tab) and its window
/// <see cref="Presence.IsSeen"/>. Calls back on every flip. Unsubscribes from the window when the element unloads, so it
/// never keeps an element alive. Elements in popups (no Window) count their window as seen.
/// </summary>
public sealed class PresenceWatch
{
    readonly FrameworkElement _el;
    readonly Action<bool> _changed;
    Presence? _p;
    bool _seen;

    public bool IsSeen => _seen;

    /// <summary>Watches <paramref name="el"/>; <paramref name="changed"/> gets the new state on each flip.</summary>
    public static PresenceWatch Attach(FrameworkElement el, Action<bool> changed) => new(el, changed);

    PresenceWatch(FrameworkElement el, Action<bool> changed)
    {
        _el = el;
        _changed = changed;
        el.Loaded += (_, _) => Bind();
        el.Unloaded += (_, _) => Unbind();
        el.IsVisibleChanged += (_, _) => Update();
        if (el.IsLoaded) Bind();
        else _seen = false;
    }

    void Bind()
    {
        var p = Window.GetWindow(_el) is { } w ? Presence.For(w) : null;
        if (!ReferenceEquals(p, _p)) { Unhook(); _p = p; if (_p is not null) _p.Changed += OnWindowChanged; }
        Update();
    }

    void Unbind() { Unhook(); Update(); }

    void Unhook() { if (_p is not null) _p.Changed -= OnWindowChanged; _p = null; }

    void OnWindowChanged(object? sender, EventArgs e) => Update();

    void Update()
    {
        bool seen = PresencePolicy.ShouldRun(_el.IsLoaded, _el.IsVisible, _p?.IsSeen ?? true);
        if (seen == _seen) return;
        _seen = seen;
        try { _changed(seen); }
        catch (Exception ex) { Log.Warn("Presence watch: " + ex.Message); }
    }
}

/// <summary>
/// A CompositionTarget.Rendering loop that only runs while its owner is seen, and always unhooks when the owner unloads
/// (a hooked Rendering handler keeps WPF rendering at 60 fps forever). Set <see cref="Running"/> where the code used to
/// += / -= the handler; <paramref name="resumed"/> runs when it starts again after being unseen (catch up there).
/// </summary>
public sealed class FrameLoop
{
    readonly EventHandler _tick;
    readonly Action? _resumed;
    readonly RunLatch _latch = new();
    readonly PresenceWatch _watch;
    bool _hooked;

    public FrameLoop(FrameworkElement owner, EventHandler tick, Action? resumed = null)
    {
        _tick = tick;
        _resumed = resumed;
        _watch = PresenceWatch.Attach(owner, seen =>
        {
            bool was = _latch.Seen;
            _latch.SetSeen(seen);
            if (_latch.IsResume(was)) { try { _resumed?.Invoke(); } catch (Exception ex) { Log.Warn("Frame loop resume: " + ex.Message); } }
            Apply();
        });
        _latch.SetSeen(_watch.IsSeen);
    }

    /// <summary>What the code wants (the loop actually ticks only while the owner is also seen).</summary>
    public bool Running
    {
        get => _latch.Wanted;
        set { _latch.Want(value); Apply(); }
    }

    /// <summary>True while the Rendering handler is hooked.</summary>
    public bool Ticking => _hooked;

    void Apply()
    {
        bool on = _latch.Running;
        if (on == _hooked) return;
        _hooked = on;
        if (on) CompositionTarget.Rendering += _tick;
        else CompositionTarget.Rendering -= _tick;
    }
}

/// <summary>Pauses DispatcherTimers that drive visuals while their owner can't be seen.</summary>
public static class PresenceTimers
{
    /// <summary>
    /// Stops <paramref name="timer"/> while <paramref name="owner"/> is unseen and starts it again when seen, if it was
    /// running when paused (or was started while unseen). <paramref name="resumed"/> runs first on resume, so the visual
    /// can catch up at once (the clock shows the right time immediately). Only for repeating timers the code leaves
    /// running; one-shot and debounce timers don't need it. <paramref name="stillWanted"/> (optional) is asked before a
    /// resume, for timers the code may have meant to stop while it was paused (closed, finished).
    /// </summary>
    public static PresenceWatch Pause(DispatcherTimer timer, FrameworkElement owner, Action? resumed = null, Func<bool>? stillWanted = null)
    {
        bool paused = false;
        PresenceWatch? watch = null;
        watch = PresenceWatch.Attach(owner, seen =>
        {
            if (!seen) { if (timer.IsEnabled) { paused = true; timer.Stop(); } }
            else if (paused)
            {
                paused = false;
                if (stillWanted?.Invoke() == false) return;
                try { resumed?.Invoke(); } catch (Exception ex) { Log.Warn("Timer resume: " + ex.Message); }
                timer.Start();
            }
        });
        // Started by its code while unseen: stop on the first tick and resume with the rest.
        timer.Tick += (_, _) => { if (watch is { IsSeen: false } && timer.IsEnabled) { paused = true; timer.Stop(); } };
        if (!watch.IsSeen && timer.IsEnabled && owner.IsLoaded) { paused = true; timer.Stop(); }
        return watch;
    }
}
