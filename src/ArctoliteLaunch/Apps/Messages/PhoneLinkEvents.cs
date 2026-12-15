using System.Collections.Concurrent;
using System.Windows.Automation;
using Arctolite.Core.Apps.Messages;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Messages;

/// <summary>
/// Listens to Phone Link's window with UI Automation events, so a new message shows up in Arctolite Messages within
/// about a second instead of at the next poll: structure changes (items added to the conversation or message list),
/// name/value changes (a preview or time that changed in place) and notification events, all over the window's
/// subtree. Everything runs on one background MTA thread of its own (subscribing and unsubscribing included, which can
/// block); the handlers only note the time. A burst of events becomes one read (<see cref="EventDebounce"/>: 300 ms
/// after the last, at most 1.5 s after the first, at least 1 s apart), handed to the callback given to
/// <see cref="Attach"/> (on a thread-pool thread). Changes our own automation makes (selecting the Messages page or a
/// conversation, realising items) are ignored for a moment. Nothing here reads names or text, and nothing is logged
/// but counts and states. Polling stays as the safety net: Phone Link doesn't always raise events (minimised, say).
/// </summary>
internal static class PhoneLinkEvents
{
    static readonly object Gate = new();
    static readonly EventDebounce Debounce = new();
    static BlockingCollection<Action>? _work;
    static Timer? _timer;
    static Action? _onChange;
    static AutomationElement? _window;
    static int _hwnd;
    static StructureChangedEventHandler? _structure;
    static AutomationPropertyChangedEventHandler? _property;
    static AutomationEventHandler? _notification;
    static long _events;

    /// <summary>For the diagnostics: subscribed or not, and how many events came in (no contents).</summary>
    public static string Status { get; private set; } = "not listening";

    /// <summary>Listening to a Phone Link window now.</summary>
    public static bool Attached { get { lock (Gate) return _window is not null; } }

    /// <summary>
    /// Listens to <paramref name="window"/> (does nothing when that window is already listened to; switches when Phone
    /// Link was restarted). <paramref name="onChange"/> is called, debounced, when it changed. Never blocks.
    /// </summary>
    public static void Attach(AutomationElement window, int hwnd, Action onChange)
    {
        lock (Gate)
        {
            _onChange = onChange;
            if (hwnd != 0 && hwnd == _hwnd) return;
            _hwnd = hwnd;
        }
        Post(() =>
        {
            Unsubscribe();
            Subscribe(window);
        });
    }

    /// <summary>Stops listening (when no window is on screen and notifications are off, or Messages stops). Never blocks.</summary>
    public static void Detach()
    {
        lock (Gate)
        {
            if (_hwnd == 0 && _window is null) return;
            _hwnd = 0;
            _onChange = null;
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
        Post(Unsubscribe);
    }

    /// <summary>Our own automation is about to change (or just changed) Phone Link's window: ignore its events for a moment.</summary>
    public static void IgnoreOwnChanges()
    {
        lock (Gate) Debounce.IgnoreUntil(DateTime.UtcNow.AddMilliseconds(900));
    }

    static void Subscribe(AutomationElement window)
    {
        var done = new List<string>();
        _structure = (_, _) => Noted();
        _property = (_, _) => Noted();
        _notification = (_, _) => Noted();
        try { Automation.AddStructureChangedEventHandler(window, TreeScope.Subtree, _structure); done.Add("structure"); }
        catch (Exception ex) { _structure = null; PhoneLinkSender.Note("events", "structure: " + ex.GetType().Name); }
        try
        {
            Automation.AddAutomationPropertyChangedEventHandler(window, TreeScope.Subtree, _property,
                AutomationElement.NameProperty, ValuePattern.ValueProperty, SelectionItemPattern.IsSelectedProperty);
            done.Add("names");
        }
        catch (Exception ex) { _property = null; PhoneLinkSender.Note("events", "names: " + ex.GetType().Name); }
        try { Automation.AddAutomationEventHandler(AutomationElement.NotificationEvent, window, TreeScope.Subtree, _notification); done.Add("notifications"); }
        catch (Exception ex) { _notification = null; PhoneLinkSender.Note("events", "notifications: " + ex.GetType().Name); }
        lock (Gate)
        {
            _window = done.Count > 0 ? window : null;
            if (done.Count == 0) _hwnd = 0; // try again at the next Attach
        }
        Status = done.Count > 0 ? "listening (" + string.Join(", ", done) + ")" : "couldn't listen";
        Log.Info("[Messages] Phone Link events: " + Status);
    }

    static void Unsubscribe()
    {
        AutomationElement? w;
        lock (Gate) { w = _window; _window = null; }
        if (w is null) return;
        try { if (_structure is { } s) Automation.RemoveStructureChangedEventHandler(w, s); } catch (Exception) { }
        try { if (_property is { } p) Automation.RemoveAutomationPropertyChangedEventHandler(w, p); } catch (Exception) { }
        try { if (_notification is { } n) Automation.RemoveAutomationEventHandler(AutomationElement.NotificationEvent, w, n); } catch (Exception) { }
        _structure = null; _property = null; _notification = null;
        Status = "not listening";
    }

    /// <summary>An event (on UI Automation's own thread): note the time, arm the timer. Cheap: no cross-process calls.</summary>
    static void Noted()
    {
        lock (Gate)
        {
            if (_window is null) return;
            _events++;
            Debounce.Note(DateTime.UtcNow);
            Arm();
        }
    }

    static void Arm()
    {
        if (Debounce.DueAt is not { } due) return;
        _timer ??= new Timer(_ => Tick());
        var wait = due - DateTime.UtcNow;
        _timer.Change(wait < TimeSpan.Zero ? TimeSpan.Zero : wait, Timeout.InfiniteTimeSpan);
    }

    static void Tick()
    {
        Action? fire = null;
        lock (Gate)
        {
            if (Debounce.TryFire(DateTime.UtcNow)) fire = _onChange;
            else if (Debounce.Pending) Arm();
            if (_window is not null) Status = Status.Split(';')[0] + "; " + _events + " event(s)";
        }
        try { fire?.Invoke(); } catch (Exception ex) { Log.Warn("[Messages] events: " + ex.GetType().Name); }
    }

    static bool _exitHooked;

    /// <summary>Arctolite is quitting: the UIA handlers are removed on the events thread (waits at most a second).</summary>
    static void OnExit()
    {
        try
        {
            lock (Gate) { _hwnd = 0; _onChange = null; _timer?.Dispose(); _timer = null; if (_window is null) return; }
            using var removed = new ManualResetEventSlim();
            Post(() => { try { Unsubscribe(); } finally { removed.Set(); } });
            removed.Wait(1000);
        }
        catch (Exception ex) { Log.Info("[Messages] events at exit: " + ex.GetType().Name); }
    }

    static void HookExit()
    {
        if (_exitHooked || System.Windows.Application.Current is not { } app) return;
        _exitHooked = true;
        app.Dispatcher.BeginInvoke(() => { try { app.Exit += (_, _) => OnExit(); } catch { } });
    }

    /// <summary>Runs work on the events thread (MTA; started on first use and kept: subscriptions live on it).</summary>
    static void Post(Action a)
    {
        lock (Gate)
        {
            HookExit();
            if (_work is null)
            {
                _work = new BlockingCollection<Action>();
                var queue = _work;
                var t = new Thread(() =>
                {
                    foreach (var job in queue.GetConsumingEnumerable())
                        try { job(); } catch (Exception ex) { PhoneLinkSender.Note("events", ex.GetType().Name); }
                }) { IsBackground = true, Name = "Messages: Phone Link events" };
                t.SetApartmentState(ApartmentState.MTA);
                t.Start();
            }
            _work.Add(a);
        }
    }
}
