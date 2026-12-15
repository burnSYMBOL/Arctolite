using System.Globalization;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Core.Apps.Weather;

namespace Arctolite.UI.Apps.AI.Suite;

// NO WPF in this file: it's compiled into the tests too.

/// <summary>
/// Arctolite AI's suite settings (suite.json in its data folder): the morning briefing, the quick-ask bar's hotkeys,
/// Spotlight answers and topic watching.
/// </summary>
public sealed class SuiteSettings
{
    /// <summary>Off until the user turns it on.</summary>
    public bool BriefingEnabled { get; set; }
    /// <summary>"HH:mm" local time.</summary>
    public string BriefingTime { get; set; } = "07:30";
    /// <summary>The day ("yyyy-MM-dd") the briefing was last shown in the window.</summary>
    public string? BriefingShown { get; set; }
    /// <summary>The day the briefing was last built and announced with a notification.</summary>
    public string? BriefingNotified { get; set; }

    public bool QuickAskEnabled { get; set; } = true;
    /// <summary>RegisterHotKey modifiers (1 Alt, 2 Ctrl, 4 Shift, 8 Win) and virtual key: Ctrl+Alt+A (Ctrl+Alt+Space is the launcher's own shortcut).</summary>
    public int QuickAskModifiers { get; set; } = 3;
    public int QuickAskKey { get; set; } = 0x41;
    /// <summary>"Ask about clipboard": Ctrl+Alt+V.</summary>
    public int ClipboardModifiers { get; set; } = 3;
    public int ClipboardKey { get; set; } = 0x56;
    /// <summary>The quick-ask bar searches the web unless switched off.</summary>
    public bool QuickAskWebSearch { get; set; } = true;

    /// <summary>"Ask AI" in every Arctolite app's top bar (3.5).</summary>
    public bool AskAIButton { get; set; } = true;

    /// <summary>Short answers under "Ask Arctolite AI" in the launcher's Spotlight (only while the model is loaded).</summary>
    public bool SpotlightAnswers { get; set; } = true;

    /// <summary>Check watched topics (only while Arctolite Launch or Arctolite AI runs).</summary>
    public bool WatchTopics { get; set; } = true;

    public static SuiteSettings Load(SuiteData data) => SuiteData.ReadJson<SuiteSettings>(Path.Combine(data.AIDir, "suite.json")) ?? new SuiteSettings();

    /// <summary>
    /// Saves. The days the briefing was announced and shown only move forward: a copy loaded earlier (the settings
    /// sheet, the other process) can't undo the background's "announced today" and so announce it twice.
    /// </summary>
    public void Save(SuiteData data)
    {
        if (Load(data) is { } disk)
        {
            BriefingNotified = Later(BriefingNotified, disk.BriefingNotified);
            BriefingShown = Later(BriefingShown, disk.BriefingShown);
        }
        SuiteFile.Write(Path.Combine(data.AIDir, "suite.json"), this);
    }

    static string? Later(string? a, string? b) => a is null ? b : b is null ? a : string.CompareOrdinal(a, b) >= 0 ? a : b;

    public TimeSpan? BriefingAt => TimeSpan.TryParseExact(BriefingTime, @"hh\:mm", CultureInfo.InvariantCulture, out var t) && t < TimeSpan.FromDays(1) ? t : null;
}

/// <summary>Writes Arctolite AI's suite files safely (a temporary file, then a swap).</summary>
public static class SuiteFile
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static bool Write<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
            File.Move(tmp, path, true);
            return true;
        }
        catch (Exception) { return false; }
    }
}

/// <summary>What today's briefing is made of (plain facts, before any summary).</summary>
public sealed record BriefingFacts(DateTime Date, string? Weather, IReadOnlyList<string> Events, IReadOnlyList<string> Reminders,
    IReadOnlyList<BriefingStory> News)
{
    public bool IsEmpty => Weather is null && Events.Count == 0 && Reminders.Count == 0 && News.Count == 0;
}

public sealed record BriefingStory(string Title, string Feed, string? Link);

/// <summary>A built briefing, kept in briefing.json so the window can show it when the notification is tapped.</summary>
public sealed class BriefingRecord
{
    public string Day { get; set; } = "";
    /// <summary>The plain facts as Markdown (always there).</summary>
    public string Facts { get; set; } = "";
    /// <summary>The model's short summary (null when the model couldn't run).</summary>
    public string? Summary { get; set; }
    public DateTime Built { get; set; }

    public string Markdown => Summary is { Length: > 0 } s ? s.Trim() + "\n\n---\n\n" + Facts : Facts;

    public static BriefingRecord? Load(SuiteData data) => SuiteData.ReadJson<BriefingRecord>(Path.Combine(data.AIDir, "briefing.json"));
    public void Save(SuiteData data) => SuiteFile.Write(Path.Combine(data.AIDir, "briefing.json"), this);
}

/// <summary>The morning briefing: weather at home, today's events, reminders due, and the top stories of the user's feeds.</summary>
public static class Briefing
{
    public static string Day(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>True when today's briefing should be built now (turned on, past its time, not done today).</summary>
    public static bool IsDue(SuiteSettings s, DateTime now) =>
        s.BriefingEnabled && s.BriefingAt is { } at && now.TimeOfDay >= at && s.BriefingNotified != Day(now) && s.BriefingShown != Day(now)
        // Not in the evening: a briefing is for the morning (until six hours after its time, at most 15:00).
        && now.TimeOfDay < Min(at + TimeSpan.FromHours(6), TimeSpan.FromHours(15));

    /// <summary>True when Arctolite AI should show today's briefing on opening (turned on, past its time, not shown today).</summary>
    public static bool ShouldShowOnOpen(SuiteSettings s, DateTime now) =>
        s.BriefingEnabled && s.BriefingAt is { } at && now.TimeOfDay >= at && s.BriefingShown != Day(now) && now.TimeOfDay < TimeSpan.FromHours(15);

    static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    /// <summary>When the briefing is next due (null when it's off).</summary>
    public static DateTime? Next(SuiteSettings s, DateTime now)
    {
        if (!s.BriefingEnabled || s.BriefingAt is not { } at) return null;
        var today = now.Date + at;
        return now < today && s.BriefingNotified != Day(now) ? today : now.Date.AddDays(1) + at;
    }

    /// <summary>Collects the facts from the apps' files. <paramref name="forecast"/> overrides the saved forecast (fresher).</summary>
    public static BriefingFacts Gather(SuiteData data, DateTime now, Forecast? forecast = null, int stories = 5)
    {
        string? weather = null;
        var places = data.WeatherPlaces();
        if (places.Count > 0)
        {
            var f = forecast ?? data.CachedForecast(places[0])?.Forecast;
            if (f is not null) weather = WeatherLine(places[0], f, data.UsesFahrenheit());
        }

        var events = new List<string>();
        foreach (var (o, cal) in data.Occurrences(now.Date, now.Date.AddDays(1)))
            events.Add((o.AllDay ? "All day" : $"{SuiteTime.Time(o.Start)}–{SuiteTime.Time(o.End)}") + " " + o.Event.Title + (o.Event.Location is { Length: > 0 } l ? $" ({l})" : ""));

        var reminders = new List<string>();
        if (data.Reminders() is { } rd)
        {
            foreach (var r in rd.Items.Where(r => !r.Completed && r.Due is { } d && d.Date <= now.Date).OrderBy(r => r.Due).Take(12))
                reminders.Add(r.Title + (r.IsOverdue(now) && r.Due!.Value.Date < now.Date ? " (overdue)" : r.HasTime ? $" ({SuiteTime.Time(r.Due!.Value)})" : ""));
        }

        var news = data.LatestNews(stories).Select(x => new BriefingStory(x.Article.Title, x.Feed, x.Article.Link)).ToList();
        return new BriefingFacts(now.Date, weather, events, reminders, news);
    }

    public static string WeatherLine(WeatherLocation place, Forecast f, bool fahrenheit)
    {
        string T(double c) => !double.IsFinite(c) ? "?" : (fahrenheit ? Math.Round(c * 9 / 5 + 32) : Math.Round(c)).ToString("0", CultureInfo.InvariantCulture) + "°";
        var today = f.Today;
        var sb = new StringBuilder($"{(place.Name.Length > 0 ? place.Name : "Home")}: {T(f.Temp)} and {WeatherWords.Describe(f.Code)} now");
        if (today is not null)
        {
            sb.Append($"; today {WeatherWords.Describe(today.Code)}, high {T(today.High)}, low {T(today.Low)}");
            if (double.IsFinite(today.PrecipChance) && today.PrecipChance >= 30) sb.Append($", {Math.Round(today.PrecipChance)}% chance of rain");
        }
        return sb.Append('.').ToString();
    }

    /// <summary>The facts as Markdown (shown as they are when the model can't run, and under the summary when it can).</summary>
    public static string Markdown(BriefingFacts f)
    {
        var sb = new StringBuilder();
        sb.Append("## Good morning\n\n").Append(f.Date.ToString("dddd d MMMM", CultureInfo.CurrentCulture)).Append("\n\n");
        if (f.Weather is not null) sb.Append("**Weather** · ").Append(Esc(f.Weather)).Append("\n\n");
        sb.Append("**Today**\n\n");
        if (f.Events.Count == 0) sb.Append("Nothing in your calendar.\n\n");
        else { foreach (var e in f.Events) sb.Append("- ").Append(Esc(e)).Append('\n'); sb.Append('\n'); }
        sb.Append("**Reminders**\n\n");
        if (f.Reminders.Count == 0) sb.Append("Nothing due.\n\n");
        else { foreach (var r in f.Reminders) sb.Append("- ").Append(Esc(r)).Append('\n'); sb.Append('\n'); }
        if (f.News.Count > 0)
        {
            sb.Append("**From your feeds**\n\n");
            foreach (var n in f.News)
                sb.Append("- ").Append(n.Link is { } l && Uri.TryCreate(l, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? $"[{Esc(n.Title)}]({u.AbsoluteUri})" : Esc(n.Title)).Append(" · _").Append(Esc(n.Feed)).Append("_\n");
        }
        return sb.ToString().TrimEnd();
    }

    static string Esc(string s) => s.Replace("\n", " ").Replace("[", "\\[").Replace("]", "\\]").Replace("*", "\\*").Replace("_", "\\_");

    /// <summary>The prompt for a short, friendly summary (engine.GenerateAsync).</summary>
    public static (string System, string User) Prompt(BriefingFacts f)
    {
        var sb = new StringBuilder();
        sb.Append("Date: ").Append(f.Date.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("Weather: ").Append(f.Weather ?? "unknown").Append('\n');
        sb.Append("Calendar today: ").Append(f.Events.Count == 0 ? "nothing" : string.Join("; ", f.Events)).Append('\n');
        sb.Append("Reminders due: ").Append(f.Reminders.Count == 0 ? "none" : string.Join("; ", f.Reminders)).Append('\n');
        sb.Append("Headlines from the user's feeds: ").Append(f.News.Count == 0 ? "none" : string.Join("; ", f.News.Select(n => $"{n.Title} ({n.Feed})"))).Append('\n');
        const string system = "You write a short, warm morning briefing for the user from the facts given. Use 3 to 5 sentences of plain text, "
            + "no headings or lists. Mention the weather, what's on today (times included), anything overdue, and at most two headlines. "
            + "Never invent anything that isn't in the facts.";
        return (system, sb.ToString());
    }
}
