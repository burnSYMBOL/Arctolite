using System.Windows;
using Arctolite.Core.Apps.News;
using Arctolite.Core.Notifications;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Notifications;

/// <summary>
/// The apps' notifications that need more than one line where they happen (digests, Live Activity syncing, planned
/// Almanac alerts). Each goes through <see cref="NotificationHub"/>, so the per-app switch and Do not disturb apply.
/// </summary>
internal static class AppAlerts
{
    /// <summary>An Arctolite window of that type is in front (its own in-window message is enough).</summary>
    public static bool InFront(string windowTypeName) =>
        Application.Current?.Windows.OfType<Window>().Any(w => w.IsActive && w.GetType().Name == windowTypeName) == true;

    // ───────── Podcasts ─────────

    public static void PodcastEpisodes(IReadOnlyList<(string Show, string Episode)> fresh)
    {
        if (fresh.Count == 0 || InFront("PodcastsWindow")) return;
        var (title, body) = NotificationDigest.Stories(fresh, "episode", "episodes");
        NotificationHub.PostSimple("podcasts", title, body, tag: fresh.Count == 1 ? "" : "new-episodes", kind: "episodes");
    }

    public static void PodcastDownloaded(string show, string episode, string id)
    {
        if (InFront("PodcastsWindow")) return;
        NotificationHub.PostSimple("podcasts", "Downloaded", show.Length > 0 ? $"{show}: {episode}" : episode, tag: "dl-" + id, kind: "download",
            priority: NotificationPriority.Passive); // in Notification Center, no banner (auto-downloads come in batches)
    }

    /// <summary>A download or job finished (models, voices, language packs, maps): a quiet notification.</summary>
    public static void Finished(string app, string title, string body, string tag = "", string link = "", bool banner = true) =>
        NotificationHub.PostSimple(app, title, body, link, tag, "download", banner ? NotificationPriority.Normal : NotificationPriority.Passive);

    // ───────── Clock: timers and the stopwatch as Live Activities ─────────

    static readonly Dictionary<string, string> ClockSignatures = new();

    /// <summary>Makes the Clock's Live Activities match its running timers and stopwatch (cheap; only changes are applied).</summary>
    public static void SyncClock(Arctolite.UI.Apps.Clock.ClockData data, Action<string, string> act)
    {
        try
        {
            var now = DateTime.UtcNow;
            var want = new Dictionary<string, (string Sig, Action Start)>();
            foreach (var t in data.Timers)
            {
                if (!t.Running && !t.Paused) continue;
                var id = "clock.timer." + t.Id;
                var title = t.Label.Length > 0 ? t.Label : Arctolite.Core.Apps.Clock.ClockText.Countdown(t.DurationSeconds) + " timer";
                var tid = t.Id;
                if (t.Running)
                {
                    var end = t.EndsUtc!.Value;
                    want[id] = ("r" + end.Ticks + title, () => LiveActivities.Start(id, "clock", title, "Timer", countdownTo: end, link: "arctolite-clock:timer/" + tid,
                        actions: new[] { new LiveAction("pause", "Pause"), new LiveAction("stop", "Cancel") }, onAction: a => act("timer." + a, tid)));
                }
                else
                {
                    var left = TimeSpan.FromSeconds(t.PausedRemaining ?? 0);
                    want[id] = ("p" + left.Ticks + title, () =>
                    {
                        LiveActivities.Start(id, "clock", title, "Paused", countdownTo: now + left, link: "arctolite-clock:timer/" + tid,
                            actions: new[] { new LiveAction("resume", "Resume"), new LiveAction("stop", "Cancel") }, onAction: a => act("timer." + a, tid));
                        LiveActivities.Update(id, a => { a.Paused = true; a.FrozenValue = left; });
                    });
                }
            }
            var sw = data.Stopwatch;
            if (sw.Running || sw.AccumulatedSeconds > 0)
            {
                var elapsed = TimeSpan.FromSeconds(sw.Elapsed(now));
                var from = now - elapsed;
                bool running = sw.Running;
                // A running stopwatch's start only moves when it's paused and resumed: the signature is its start time.
                want["clock.stopwatch"] = ((running ? "r" + (sw.StartedUtc!.Value.Ticks - (long)(sw.AccumulatedSeconds * TimeSpan.TicksPerSecond)) : "p" + sw.AccumulatedSeconds) + "", () =>
                {
                    LiveActivities.Start("clock.stopwatch", "clock", "Stopwatch", running ? (sw.LapMarks.Count > 0 ? $"Lap {sw.LapMarks.Count + 1}" : "") : "Paused",
                        elapsedFrom: from, link: "arctolite-clock:stopwatch",
                        actions: running ? new[] { new LiveAction("pause", "Stop") } : new[] { new LiveAction("resume", "Start"), new LiveAction("stop", "Reset") },
                        onAction: a => act("stopwatch." + a, ""));
                    if (!running) LiveActivities.Update("clock.stopwatch", a => { a.Paused = true; a.FrozenValue = elapsed; });
                });
            }
            foreach (var id in ClockSignatures.Keys.Where(k => !want.ContainsKey(k)).ToList())
            {
                ClockSignatures.Remove(id);
                LiveActivities.End(id);
            }
            foreach (var (id, (sig, start)) in want)
            {
                if (ClockSignatures.TryGetValue(id, out var old) && old == sig && LiveActivities.Running(id)) continue;
                ClockSignatures[id] = sig;
                start();
            }
        }
        catch (Exception ex) { Log.Warn("Clock Live Activities: " + ex.Message); }
    }

    // ───────── Almanac ─────────

    /// <summary>Hands Windows the coming sky events (Almanac's switch is off by default: then nothing is scheduled).</summary>
    public static void RescheduleAlmanac()
    {
        if (!Brand.HasCompanions) return;
        var info = ArctoliteApps.All.FirstOrDefault(a => a.Key == "almanac");
        if (info is null) return;
        bool on = NotificationHub.AppEnabled("almanac");
        Task.Run(() => on ? SkyAlerts.Plan(DateTime.UtcNow, TimeZoneInfo.Local) : new List<SkyAlert>()).ContinueWith(t =>
        {
            if (t.IsFaulted) { Log.Warn("Almanac alerts: " + t.Exception?.GetBaseException().Message); return; }
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    var scheme = AppNotifier.Scheme(info);
                    AppNotifier.Sync(info, "sky", t.Result.Select(a => (a.Key, a.WhenLocal,
                        Arctolite.Core.Notifications.ToastText.Build(a.Title, a.Body, scheme + ":today"))).ToList());
                }
                catch (Exception ex) { Log.Warn("Almanac alerts: " + ex.Message); }
            });
        });
    }
}

/// <summary>Arctolite News: new stories from the sites and topics you follow (a digest, or one per story).</summary>
internal static class NewsAlerts
{
    /// <summary>After a background refresh: the stories that weren't there before (<paramref name="known"/>: ids per feed).</summary>
    public static void Announce(IReadOnlyList<Subscription> feeds, Dictionary<string, HashSet<string>> known, Arctolite.UI.Apps.News.NewsStore store)
    {
        try
        {
            if (!NotificationHub.AppEnabled("news")) return;
            var fresh = new List<(string Source, string Headline)>();
            foreach (var f in feeds)
            {
                var had = known.TryGetValue(f.Id, out var k) ? k : new HashSet<string>();
                foreach (var a in store.ArticlesOf(f.Id).Where(a => !had.Contains(a.Id) && !a.Read).OrderByDescending(a => a.Published))
                    fresh.Add((f.Title, a.Title));
            }
            if (fresh.Count == 0) return;
            if (NotificationHub.Settings.NewsDigest || fresh.Count > 5)
            {
                var (title, body) = NotificationDigest.Stories(fresh);
                NotificationHub.PostSimple("news", title, body, tag: "digest", kind: "stories");
            }
            else
                foreach (var (src, head) in fresh) NotificationHub.PostSimple("news", src, head, kind: "story");
        }
        catch (Exception ex) { Log.Warn("News notification: " + ex.Message); }
    }
}
