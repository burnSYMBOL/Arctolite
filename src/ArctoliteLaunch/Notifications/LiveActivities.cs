using System.Windows;
using Arctolite.Core.Notifications;
using Arctolite.Services;

namespace Arctolite.UI.Notifications;

/// <summary>
/// Live Activities: persistent, updating cards for things going on now — a timer, the stopwatch, a screen or voice
/// recording, a download, what's playing, the AI island answering. They show at the top of the notification column,
/// beside Arctolite Center (3.12: no longer as a pill at the top of the screen or on Home).
/// <code>
/// LiveActivities.Start("clock.timer.3", "clock", "Pasta", countdownTo: endsUtc, actions: new[] { new LiveAction("stop", "Stop") }, onAction: id => …);
/// LiveActivities.Update("clock.timer.3", a => a.Paused = true);
/// LiveActivities.End("clock.timer.3");
/// </code>
/// Callable from any thread. The board itself (Core, unit-tested) is <see cref="NotificationHub.Live"/>.
/// </summary>
public static class LiveActivities
{
    static readonly Dictionary<string, Action<string>> Handlers = new();

    static LiveActivityBoard Board => NotificationHub.Live;

    /// <summary>Starts (or replaces) an activity.</summary>
    /// <param name="progress">0–1 for a progress bar (null with <paramref name="indeterminate"/>: a busy bar).</param>
    /// <param name="countdownTo">A countdown to this time (UTC).</param>
    /// <param name="elapsedFrom">Time counting up from this time (UTC).</param>
    public static void Start(string id, string app, string title, string subtitle = "", double? progress = null, bool indeterminate = false,
        DateTime? countdownTo = null, DateTime? elapsedFrom = null, IEnumerable<LiveAction>? actions = null, Action<string>? onAction = null,
        string link = "", bool alert = false)
    {
        try
        {
            var info = ArctoliteApps.All.FirstOrDefault(a => a.Key == app);
            var kind = countdownTo is not null ? LiveKind.Countdown : elapsedFrom is not null ? LiveKind.Elapsed
                : progress is not null || indeterminate ? LiveKind.Progress : LiveKind.Plain;
            lock (Handlers)
            {
                if (onAction is not null) Handlers[id] = onAction;
                else Handlers.Remove(id);
            }
            Board.Start(new LiveActivity
            {
                Id = id, App = app, AppName = info?.Name ?? app, Title = title, Subtitle = subtitle, Kind = kind, Progress = progress,
                EndsUtc = countdownTo, StartedUtc = elapsedFrom, Actions = actions?.ToList() ?? new(), Link = link, Alert = alert,
            });
        }
        catch (Exception ex) { Log.Warn("Live Activity start: " + ex.Message); }
    }

    /// <summary>Changes a running activity (false when it already ended).</summary>
    public static bool Update(string id, Action<LiveActivity> change)
    {
        try { return Board.Update(id, change); }
        catch (Exception ex) { Log.Warn("Live Activity update: " + ex.Message); return false; }
    }

    /// <summary>Sets a progress activity's progress (0–1) and, optionally, its subtitle.</summary>
    public static void Progress(string id, double progress, string? subtitle = null) =>
        Update(id, a => { a.Progress = progress; if (subtitle is not null) a.Subtitle = subtitle; });

    public static void End(string id)
    {
        lock (Handlers) Handlers.Remove(id);
        Board.End(id);
    }

    public static bool Running(string id) => Board.Get(id) is not null;

    /// <summary>A button on an activity was pressed (UI thread).</summary>
    internal static void Invoke(string id, string action)
    {
        Action<string>? h;
        lock (Handlers) Handlers.TryGetValue(id, out h);
        try { h?.Invoke(action); }
        catch (Exception ex) { Log.Warn("Live Activity action: " + ex.Message); }
    }

    /// <summary>Runs <paramref name="change"/> on the UI thread when the board changes (every surface uses this).</summary>
    internal static void Subscribe(Action changed)
    {
        Board.Changed += () =>
        {
            var ui = Application.Current?.Dispatcher;
            if (ui is null) return;
            if (ui.CheckAccess()) changed(); else ui.BeginInvoke(changed);
        };
    }

    /// <summary>
    /// A download (or other job with progress) as a Live Activity, ended for you: <c>using var live = LiveActivities.Job(…); live.Report(0.4);</c>.
    /// Reports are throttled to a few a second.
    /// </summary>
    public static LiveJob Job(string id, string app, string title, string subtitle = "") => new(id, app, title, subtitle);
}

/// <summary>A progress Live Activity that ends when disposed (see <see cref="LiveActivities.Job"/>).</summary>
public sealed class LiveJob : IDisposable
{
    readonly string _id;
    DateTime _last;
    public LiveJob(string id, string app, string title, string subtitle)
    {
        _id = id;
        LiveActivities.Start(id, app, title, subtitle, indeterminate: true);
    }

    public void Report(double progress, string? subtitle = null)
    {
        var now = DateTime.UtcNow;
        if ((now - _last).TotalMilliseconds < 250 && progress < 1) return;
        _last = now;
        LiveActivities.Progress(_id, progress, subtitle);
    }

    public void Dispose() => LiveActivities.End(_id);
}
