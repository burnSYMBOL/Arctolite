using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.AI.Suite;

/// <summary>
/// What Arctolite AI does in the background while Arctolite runs: the quick-ask hotkeys
/// (RegisterHotKey, never a keyboard hook), the morning briefing at its time, and checking watched topics. Nothing
/// here runs when neither is running; the briefing then waits until Arctolite AI is next opened.
/// <para>Started by the launcher (LauncherWindow, at idle after start-up) and by ArctoliteAI.exe's first window.</para>
/// </summary>
public static class SuiteBackground
{
    static HwndSource? _source;
    static HotkeyService? _askKey, _clipKey;
    static Ticker? _timer;
    static bool _started, _busy;

    /// <summary>Why a shortcut couldn't be registered ("… is already used by another app"), or null.</summary>
    public static string? HotkeyProblem { get; private set; }

    public static void Start()
    {
        if (_started || Application.Current is null || !Arctolite.Core.Settings.AIGate.Enabled) return; // AI features off: no shortcuts, briefing or watches
        _started = true;
        try
        {
            // A message-only window to receive WM_HOTKEY.
            _source = new HwndSource(new HwndSourceParameters("Arctolite AI suite") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 });
            _askKey = new HotkeyService(_source, 0x4151 /* "AQ" */);
            _clipKey = new HotkeyService(_source, 0x4156 /* "AV" */);
            _askKey.Pressed += () => QuickAskBar.Toggle();
            _clipKey.Pressed += () => QuickAskBar.AskAboutClipboard();
        }
        catch (Exception ex) { Log.Warn("AI hotkeys: " + ex.Message); }
        ApplySettings();
        // 3.18: shared ticker — first check within 90 s as before, then every 5 min (×2 on battery).
        _timer = new Ticker(Arctolite.Core.Power.TickKind.Refresh) { Interval = TimeSpan.FromSeconds(90) };
        _timer.Tick += (_, _) => { if (_timer.Interval != TimeSpan.FromMinutes(5)) _timer.Interval = TimeSpan.FromMinutes(5); Tick(); };
        _timer.Start();
    }

    public static void Stop()
    {
        _timer?.Stop();
        _timer = null;
        _askKey?.Dispose();
        _clipKey?.Dispose();
        _askKey = _clipKey = null;
        try { _source?.Dispose(); } catch { }
        _source = null;
        _started = false;
    }

    /// <summary>Registers the shortcuts again after the settings changed.</summary>
    public static void ApplySettings()
    {
        if (!_started || _askKey is null || _clipKey is null) return;
        var s = SuiteSettings.Load(SuiteData.Default);
        bool on = Arctolite.Core.Settings.AIGate.HotkeyActive(s.QuickAskEnabled);
        _askKey.Apply(on, s.QuickAskModifiers, s.QuickAskKey);
        _clipKey.Apply(on, s.ClipboardModifiers, s.ClipboardKey);
        HotkeyProblem = _askKey.LastError ?? _clipKey.LastError;
    }

    static async void Tick()
    {
        if (_busy || !Arctolite.Core.Settings.AIGate.Enabled) return;
        _busy = true;
        // A shortcut the other process held (Arctolite Launch and ArctoliteAI.exe both running) is free once it quits.
        if (HotkeyProblem is not null) { try { ApplySettings(); } catch (Exception ex) { Log.Info("AI hotkeys: " + ex.Message); } }
        try
        {
            await BriefingIfDue();
            await WatchTopics();
        }
        catch (Exception ex) { Log.Warn("AI background: " + ex.Message); }
        finally { _busy = false; }
    }

    /// <summary>Held while one process (Launch or ArctoliteAI.exe) does a background job, so the other one doesn't do it too.</summary>
    static FileStream? TryLock(string name)
    {
        try { return new FileStream(Path.Combine(SuiteData.Default.AIDir, name + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    static bool SavingBattery(AISettings ai) => ai.BatterySaver switch
    {
        BatteryMode.Always => true,
        BatteryMode.Auto => SystemParameters.PowerLineStatus == PowerLineStatus.Offline,
        _ => false,
    };

    // ───────── morning briefing ─────────

    static async Task BriefingIfDue()
    {
        var data = SuiteData.Default;
        var s = SuiteSettings.Load(data);
        var now = DateTime.Now;
        if (!Briefing.IsDue(s, now)) return;
        using var held = TryLock("briefing");
        if (held is null) return;
        s = SuiteSettings.Load(data);
        if (!Briefing.IsDue(s, now)) return;
        s.BriefingNotified = Briefing.Day(now);
        s.Save(data);

        var ai = AIApp.Settings;
        Forecast? fresh = ai.Offline ? null : await FreshForecast(data);
        var facts = await Task.Run(() => Briefing.Gather(data, now, fresh));
        var record = new BriefingRecord { Day = Briefing.Day(now), Facts = Briefing.Markdown(facts), Built = now };
        record.Save(data);
        if (!facts.IsEmpty && !SavingBattery(ai)) record.Summary = await Summarise(facts);
        if (record.Summary is not null) record.Save(data);

        var line = record.Summary is { } sum ? Cut(sum, 120) : facts.Events.Count > 0 ? $"{facts.Events.Count} event{(facts.Events.Count == 1 ? "" : "s")} today" + (facts.Weather is { } w ? " · " + Cut(w, 70) : "") : facts.Weather ?? "Tap to see your day.";
        var xml = "<toast activationType=\"protocol\" launch=\"" + AppNotifier.X(AIArgument.Scheme + "briefing") + "\"><visual><binding template=\"ToastGeneric\">"
            + "<text>Your morning briefing is ready</text><text>" + AppNotifier.X(line) + "</text></binding></visual></toast>";
        AppNotifier.Show(AIApp.Info, "briefing", "today", xml);
    }

    static string Cut(string s, int max) { s = s.Replace('\n', ' ').Trim(); return s.Length <= max ? s : s[..max].TrimEnd() + "…"; }

    static async Task<Forecast?> FreshForecast(SuiteData data)
    {
        var places = data.WeatherPlaces();
        if (places.Count == 0) return null;
        var cached = data.CachedForecast(places[0]);
        if (cached is { } c && DateTimeOffset.UtcNow - c.Fetched < TimeSpan.FromHours(2)) return c.Forecast;
        try
        {
            // 3.18: Weather's shared, compressed connection with conditional requests (no client per briefing).
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var json = await WeatherService.GetTextAsync(ForecastParser.ForecastUrl(places[0].Latitude, places[0].Longitude), cts.Token);
            return ForecastParser.Parse(json);
        }
        catch (Exception ex) { Log.Info("Briefing weather: " + ex.Message); return cached?.Forecast; }
    }

    /// <summary>A short summary by the model when it's installed and can load (null otherwise). The model is unloaded after, unless something else uses it.</summary>
    static async Task<string?> Summarise(BriefingFacts facts)
    {
        try
        {
            var engine = AIApp.Engine;
            if (!engine.IsInstalled || engine.SavingBattery) return null;
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            if (engine.Status.State is not (AIState.Ready or AIState.Busy)) await engine.StartAsync(cts.Token);
            var (system, user) = Briefing.Prompt(facts);
            var sb = new StringBuilder();
            await foreach (var piece in engine.GenerateAsync(system, user, 260, cts.Token).WithCancellation(cts.Token)) sb.Append(piece);
            var text = sb.ToString().Trim();
            return text.Length > 0 ? text : null;
        }
        catch (Exception ex) { Log.Info("Briefing summary: " + ex.Message); return null; }
        finally { AIApp.ReleaseEngineIfUnused(); }
    }

    // ───────── watched topics ─────────

    static HttpClient? _http;
    static AIStore? _watchStore;
    static WebSearcher? _searcher;

    static async Task WatchTopics()
    {
        var data = SuiteData.Default;
        if (!SuiteSettings.Load(data).WatchTopics) return;
        var ai = AIApp.Settings;
        if (ai.Offline || SavingBattery(ai)) return;
        var utcNow = DateTime.UtcNow;
        var due = TopicWatch.Load(data).Where(t => TopicWatch.IsDue(t, utcNow)).Take(2).ToList();
        if (due.Count == 0) return;
        using var held = TryLock("topics");
        if (held is null) return;
        foreach (var topic in due)
        {
            List<WatchHit>? hits = null;
            string? problem = null;
            try { hits = await Search(topic.Query, ai); }
            catch (Exception ex) { problem = "the search didn't work"; Log.Info("Watch search: " + ex.Message); }
            // Re-read: the settings sheet may have changed the list meanwhile.
            var all = TopicWatch.Load(data);
            var t = all.FirstOrDefault(x => x.Id == topic.Id);
            if (t is null) continue;
            List<WatchHit> fresh = new();
            if (hits is { Count: > 0 }) fresh = TopicWatch.Update(t, hits, DateTime.UtcNow);
            else
            {
                // Nothing came back (offline, every provider refused): try again in an hour.
                t.LastProblem = problem ?? "no results";
                t.LastRunUtc = DateTime.UtcNow - TimeSpan.FromHours(Math.Max(1, t.IntervalHours - 1));
            }
            TopicWatch.Save(data, all);
            if (fresh.Count > 0)
            {
                var launch = AIArgument.Scheme + "ask:" + Uri.EscapeDataString(t.Query);
                var xml = "<toast activationType=\"protocol\" launch=\"" + AppNotifier.X(launch) + "\"><visual><binding template=\"ToastGeneric\">"
                    + "<text>" + AppNotifier.X(TopicWatch.NotificationText(t, fresh.Count)) + "</text><text>" + AppNotifier.X(fresh[0].Title) + "</text></binding></visual></toast>";
                AppNotifier.Show(AIApp.Info, "watch", t.Id, xml);
            }
        }
    }

    static async Task<List<WatchHit>> Search(string query, AISettings ai)
    {
        // The engine's own search (same providers, fallback and settings), without loading the model.
        _http ??= new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All, UseCookies = true, CookieContainer = new CookieContainer(),
            ConnectTimeout = TimeSpan.FromSeconds(5), PooledConnectionIdleTimeout = TimeSpan.FromSeconds(60),
        }) { Timeout = TimeSpan.FromSeconds(30) };
        _watchStore ??= new AIStore(Path.Combine(SuiteData.Default.AIDir, "watch.db"));
        _searcher ??= new WebSearcher(_watchStore, WebSearcher.DefaultProviders(_http, () => AIApp.Settings));
        var ctx = new SearchContext(ai.SafeSearch, SearchContext.RegionFrom(ai.Region));
        var order = ai.Providers is { Count: > 0 } p ? p : new AISettings().Providers;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var r = await _searcher.SearchAsync(query, 8, order, ctx, null, null, cts.Token);
        return r.Hits.Select(h => new WatchHit(h.Title, h.Url)).ToList();
    }
}
