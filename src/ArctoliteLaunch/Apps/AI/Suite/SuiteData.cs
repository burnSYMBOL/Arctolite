using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.News;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Core.Apps.Weather;

namespace Arctolite.UI.Apps.AI.Suite;

// NO WPF in this file: it's compiled into the tests too (tests/Arctolite.Tests links it).

/// <summary>
/// Read-only access to the other Arctolite apps' files (%LOCALAPPDATA%\Arctolite\&lt;App&gt;), for Arctolite AI's suite
/// tools. Works the same inside Arctolite, and on any thread: it never touches the apps'
/// in-memory state, only their files, which it reads with sharing (the app may be writing them) and a short retry.
/// Missing or unreadable files read as "nothing".
/// </summary>
public sealed class SuiteData
{
    /// <summary>%LOCALAPPDATA%\Arctolite (each app's folder is under it, named like "Calendar", "AI").</summary>
    public string Root { get; }

    public SuiteData(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arctolite");
    }

    /// <summary>The shared instance for the real data folders.</summary>
    public static SuiteData Default { get; set; } = new();

    public string AppDir(string pascal) => Path.Combine(Root, pascal);

    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// A file's text, read while another process may be writing it (null when missing, unreadable or larger than
    /// <paramref name="maxBytes"/>).
    /// </summary>
    public static string? ReadText(string path, long maxBytes = DefaultMaxBytes)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length > maxBytes) return null;
                using var r = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                return r.ReadToEnd();
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (IOException) { Thread.Sleep(40 * (attempt + 1)); } // being swapped in by the app's safe save
            catch (UnauthorizedAccessException) { Thread.Sleep(40 * (attempt + 1)); }
        }
        return null;
    }

    /// <summary>Files bigger than this aren't read (an app's file this big is broken, or would swamp the model's input anyway).</summary>
    public const long DefaultMaxBytes = 64L * 1024 * 1024;

    /// <summary>A JSON file as <typeparamref name="T"/> (null when missing, being written, too big or not valid).</summary>
    public static T? ReadJson<T>(string path, long maxBytes = DefaultMaxBytes) where T : class
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var text = ReadText(path, maxBytes);
            if (text is null) return null;
            try { return JsonSerializer.Deserialize<T>(text, Json); }
            catch (JsonException) { Thread.Sleep(60); } // half-written: try once more
            catch (NotSupportedException) { return null; }
            catch (ArgumentException) { return null; }
        }
        return null;
    }

    // ───────── Calendar ─────────

    public CalendarData? Calendars() => ReadJson<CalendarData>(Path.Combine(AppDir("Calendar"), "calendars.json"));

    /// <summary>
    /// Every event of the calendars that are switched on: local ones and the downloaded copies of subscriptions
    /// (Outlook, Google, iCloud, holidays). Windows' own calendars aren't saved by Arctolite Calendar, so they're not here.
    /// </summary>
    public List<CalEvent> CalendarEvents()
    {
        var data = Calendars();
        if (data?.Calendars is null) return new();
        var visible = data.Calendars.Where(c => c is not null && c.Visible).DistinctBy(c => c.Id).ToDictionary(c => c.Id);
        var list = (data.Events ?? new()).Where(e => e is not null && visible.TryGetValue(e.CalendarId, out var c) && c.Kind == CalendarKind.Local).ToList();
        foreach (var c in visible.Values.Where(c => c.Kind == CalendarKind.Subscription))
        {
            var text = ReadText(Path.Combine(AppDir("Calendar"), "subscriptions", c.Id + ".ics"));
            if (text is null) continue;
            try
            {
                var events = IcsParser.Parse(text).Events;
                foreach (var e in events) e.CalendarId = c.Id;
                list.AddRange(events);
            }
            catch (Exception) { /* a broken download: skip that calendar */ }
        }
        return list;
    }

    /// <summary>Occurrences between two local times, with each one's calendar name.</summary>
    public List<(Occurrence Occ, string Calendar)> Occurrences(DateTime from, DateTime to, TimeZoneInfo? viewer = null)
    {
        var names = Calendars()?.Calendars?.Where(c => c is not null).DistinctBy(c => c.Id).ToDictionary(c => c.Id, c => c.Name) ?? new();
        return EventExpander.Expand(CalendarEvents(), from, to, viewer)
            .Select(o => (o, names.TryGetValue(o.Event.CalendarId, out var n) ? n : "Calendar")).ToList();
    }

    // ───────── Reminders ─────────

    public RemindersData? Reminders() => ReadJson<RemindersData>(Path.Combine(AppDir("Reminders"), "reminders.json"));

    // ───────── Mail (the local cache only: never signs in or downloads) ─────────

    /// <summary>The same 16-character folder file name Arctolite Mail uses (SHA-1 of the folder's full name).</summary>
    public static string MailFolderHash(string folder) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(folder))).ToLowerInvariant()[..16];

    /// <summary>A folder's saved headers bigger than this (a huge mailbox after many "load older") aren't read.</summary>
    public const long MaxMailCacheBytes = 32L * 1024 * 1024;

    public MailSettings? MailSettings() => ReadJson<MailSettings>(Path.Combine(AppDir("Mail"), "settings.json"));

    /// <summary>The newest unread messages in every account's inbox, as Arctolite Mail last saw them.</summary>
    public List<(MailHeader Header, string Account)> UnreadMail(int max)
    {
        var settings = MailSettings();
        var result = new List<(MailHeader, string)>();
        if (settings?.Accounts is null) return result;
        foreach (var acc in settings.Accounts.Where(a => a is not null))
        {
            var dir = Path.Combine(AppDir("Mail"), "Cache", acc.Id);
            var folders = ReadJson<List<MailFolderInfo>>(Path.Combine(dir, "folders.json")) ?? new();
            var inboxes = folders.Where(f => f is not null && f.Role == FolderRole.Inbox).Select(f => f.FullName).ToList();
            if (inboxes.Count == 0) inboxes.Add("INBOX");
            foreach (var folder in inboxes.Distinct())
            {
                var cache = ReadJson<FolderCache>(Path.Combine(dir, MailFolderHash(folder) + ".json"), MaxMailCacheBytes);
                if (cache?.Headers is null) continue;
                foreach (var h in cache.Headers.Where(h => h is not null && !h.Seen))
                {
                    if (string.IsNullOrEmpty(h.AccountId)) h.AccountId = acc.Id;
                    if (string.IsNullOrEmpty(h.Folder)) h.Folder = folder;
                    result.Add((h, acc.Name.Length > 0 ? acc.Name : acc.Email));
                }
            }
        }
        return result.OrderByDescending(x => x.Item1.Date).Take(max).ToList();
    }

    // ───────── Notes ─────────

    public sealed record NoteFile(string Path, string Title, string Text, DateTime Modified);

    /// <summary>Quick notes (Notes\*.md in Arctolite Notes' folder), newest first; at most <paramref name="max"/>, each up to 200 KB.</summary>
    public List<NoteFile> Notes(int max = 500)
    {
        var dir = Path.Combine(AppDir("Notes"), "Notes");
        var list = new List<NoteFile>();
        try
        {
            if (!Directory.Exists(dir)) return list;
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.md").OrderByDescending(f => f.LastWriteTimeUtc).Take(max))
            {
                if (f.Length > 200_000) continue;
                var text = ReadText(f.FullName);
                if (string.IsNullOrWhiteSpace(text)) continue;
                list.Add(new NoteFile(f.FullName, NoteTitle(text), text, f.LastWriteTime));
            }
        }
        catch (Exception) { }
        return list;
    }

    /// <summary>A note's title the way Arctolite Notes shows it: its first non-empty line without heading marks.</summary>
    public static string NoteTitle(string text)
    {
        foreach (var line in text.Split('\n').Take(20))
        {
            var t = line.Trim().TrimStart('#', ' ', '-', '*').Trim();
            if (t.Length > 0) return t.Length > 40 ? t[..40] + "…" : t;
        }
        return "New note";
    }

    // ───────── News ─────────

    public List<Subscription> NewsFeeds() => (ReadJson<List<Subscription>>(Path.Combine(AppDir("News"), "subscriptions.json")) ?? new()).Where(f => f is not null).ToList();

    /// <summary>A feed's saved stories bigger than this aren't read.</summary>
    public const long MaxFeedBytes = 16L * 1024 * 1024;

    /// <summary>The newest stories of every followed feed (as last downloaded by Arctolite News).</summary>
    public List<(Article Article, string Feed)> LatestNews(int max, bool unreadFirst = true)
    {
        var all = new List<(Article, string)>();
        foreach (var f in NewsFeeds())
        {
            var list = ReadJson<List<Article>>(Path.Combine(AppDir("News"), "articles", f.Id + ".json"), MaxFeedBytes);
            if (list is null) continue;
            // A feed's newest 500 are plenty (a feed kept for years can hold thousands).
            foreach (var a in list.Where(a => a is not null).OrderByDescending(a => a.Published == default ? a.Fetched : a.Published).Take(500)) all.Add((a, f.Title.Length > 0 ? f.Title : f.Url));
        }
        var ordered = all.OrderByDescending(x => x.Item1.Published == default ? x.Item1.Fetched : x.Item1.Published);
        if (unreadFirst) ordered = ordered.OrderBy(x => x.Item1.Read).ThenByDescending(x => x.Item1.Published == default ? x.Item1.Fetched : x.Item1.Published);
        return ordered.Take(max).ToList();
    }

    // ───────── Weather ─────────

    /// <summary>Arctolite Weather's settings file, only the parts needed here.</summary>
    public sealed class WeatherFile
    {
        public List<WeatherLocation> Locations { get; set; } = new();
        public bool UseCurrentLocation { get; set; } = true;
        public WeatherLocation? LastCurrent { get; set; }
        public string Temperature { get; set; } = "Auto";
    }

    public sealed class WeatherCacheFile
    {
        public string? ForecastJson { get; set; }
        public DateTimeOffset Fetched { get; set; }
    }

    public WeatherFile? Weather() => ReadJson<WeatherFile>(Path.Combine(AppDir("Weather"), "settings.json"));

    /// <summary>The places saved in Arctolite Weather, "home" first (the current location when it's used, else the first city).</summary>
    public List<WeatherLocation> WeatherPlaces()
    {
        var w = Weather();
        var list = new List<WeatherLocation>();
        if (w is null) return list;
        if (w.UseCurrentLocation && w.LastCurrent is { } cur && (cur.Latitude != 0 || cur.Longitude != 0)) list.Add(cur);
        list.AddRange(w.Locations.Where(l => list.All(x => x.Id != l.Id)));
        return list;
    }

    /// <summary>The forecast Arctolite Weather last downloaded for a place (and when), or null.</summary>
    public (Forecast Forecast, DateTimeOffset Fetched)? CachedForecast(WeatherLocation place, DateTime? utcNow = null)
    {
        var c = ReadJson<WeatherCacheFile>(Path.Combine(AppDir("Weather"), "cache", place.Id + ".json"));
        if (c?.ForecastJson is not { Length: > 0 } json) return null;
        try { return (ForecastParser.Parse(json, utcNow), c.Fetched); }
        catch (Exception) { return null; }
    }

    /// <summary>°F when Arctolite Weather says so (or "Auto" in a non-metric region).</summary>
    public bool UsesFahrenheit()
    {
        var t = Weather()?.Temperature ?? "Auto";
        if (t.Equals("F", StringComparison.OrdinalIgnoreCase)) return true;
        if (t.Equals("C", StringComparison.OrdinalIgnoreCase)) return false;
        try { return !System.Globalization.RegionInfo.CurrentRegion.IsMetric; } catch { return false; }
    }

    // ───────── Arctolite AI's own suite files ─────────

    public string AIDir => AppDir("AI");
}
