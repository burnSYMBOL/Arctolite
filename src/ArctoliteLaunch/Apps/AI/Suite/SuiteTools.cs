using System.Globalization;
using System.Text;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Core.Apps.Weather;

namespace Arctolite.UI.Apps.AI.Suite;

// NO WPF in this file: it's compiled into the tests too.

/// <summary>What Arctolite Music is playing (set by the window side when Music runs in this process).</summary>
public sealed record NowPlayingInfo(string Title, string? Artist, string? Album, bool Playing, TimeSpan Position, TimeSpan Length);

/// <summary>
/// Arctolite AI's tools for the user's own apps (category "Suite"). They read the apps' saved files only — never
/// signing in or downloading anything (except a fresh forecast for the saved home place when the saved one is old) —
/// and their output goes only to the model on this PC. Registered with <see cref="IAIEngine.AddTool"/> when the
/// engine is made (see AIApp).
/// </summary>
public static class SuiteTools
{
    /// <summary>Arctolite Music's current song (null: not exposed / nothing playing). Called on a worker thread.</summary>
    public static Func<NowPlayingInfo?>? NowPlaying { get; set; }

    public static IReadOnlyList<IAITool> Create(SuiteData? data = null)
    {
        data ??= SuiteData.Default;
        return new IAITool[]
        {
            new QuickAddTool(data), new CalendarTool(data), new RemindersTool(data), new MailTool(data),
            new NotesTool(data), new NewsTool(data), new HomeWeatherTool(data), new MusicTool(), new PhotosTool(data),
        };
    }

    internal static DateTime LocalNow(ToolContext ctx) => ctx.Now.LocalDateTime;

    internal static string Time(DateTime t) => SuiteTime.Time(t);

    internal static string Ago(DateTimeOffset t, DateTimeOffset now)
    {
        var d = now - t;
        if (d < TimeSpan.FromMinutes(1)) return "just now";
        if (d < TimeSpan.FromHours(1)) return $"{(int)d.TotalMinutes} min ago";
        if (d < TimeSpan.FromDays(1)) return $"{(int)d.TotalHours} h ago";
        if (d < TimeSpan.FromDays(7)) return $"{(int)d.TotalDays} d ago";
        return t.LocalDateTime.ToString("d MMM", CultureInfo.CurrentCulture);
    }

    /// <summary>Text safe inside a Markdown card line.</summary>
    internal static string Md(string? s) => (s ?? "").Replace("\r", " ").Replace("\n", " ").Replace("*", "\\*").Replace("_", "\\_").Replace("[", "\\[").Replace("]", "\\]").Replace("#", "\\#").Trim();

    internal static string Cut(string? s, int max)
    {
        s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        while (s.Contains("  ", StringComparison.Ordinal)) s = s.Replace("  ", " ");
        return s.Length <= max ? s : s[..max].TrimEnd() + "…";
    }
}

/// <summary>Shared parts of the suite tools.</summary>
public abstract class SuiteTool : IAITool
{
    protected readonly SuiteData Data;
    protected SuiteTool(SuiteData data) => Data = data;
    public abstract string Key { get; }
    public abstract string Name { get; }
    public string Category => "Suite";
    public abstract string Description { get; }
    public abstract string Example { get; }
    public virtual bool UsesInternet => false;
    public bool OnByDefault => true;
    public abstract double Match(string question);
    public Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct) => Task.Run(() => Run(question, ctx, ct), ct);
    protected abstract Task<ToolOutput?> Run(string question, ToolContext ctx, CancellationToken ct);
}

/// <summary>"Remind me to…", "add … to my calendar", "note to self…": a card with a button the user must tap.</summary>
public sealed class QuickAddTool : SuiteTool
{
    public QuickAddTool(SuiteData data) : base(data) { }
    public override string Key => "quickadd";
    public override string Name => "Add to my apps";
    public override string Description => "Adds a reminder, event or note when you ask (after you tap the button)";
    public override string Example => "remind me to call mum at 6";
    public override double Match(string question) => SuiteRequests.LooksLikeAction(question) ? 0.97 : AppTools.MightBeRequest(question) ? 0.6 : 0;

    /// <summary>The tool key of the hidden output that hands the model the app tools (not shown as a card).</summary>
    public const string HintKey = "quickadd-tools";

    protected override Task<ToolOutput?> Run(string question, ToolContext ctx, CancellationToken ct)
    {
        var now = SuiteTools.LocalNow(ctx);
        var lists = Data.Reminders()?.Lists.Select(l => l.Name).ToList();
        var action = SuiteRequests.Parse(question, now, lists) ?? AppRequests.Parse(question, now);
        if (action is not null) return Task.FromResult<ToolOutput?>(SuiteRequests.Card(action, now));
        // Not understood here but it looks like a request to act: the model gets the app tools and may answer with a
        // call, which the chat shows as a button that asks for confirmation.
        return Task.FromResult(AppTools.MightBeRequest(question) ? new ToolOutput(HintKey, "Arctolite apps", AppTools.PromptText(), Markdown: "") : null);
    }
}

/// <summary>"What's on tomorrow?", "Am I free Friday afternoon?", "When is my next meeting?"</summary>
public sealed class CalendarTool : SuiteTool
{
    public CalendarTool(SuiteData data) : base(data) { }
    /// <summary>At most this many events are listed for the model and in the card.</summary>
    public const int MaxListed = 60;
    public override string Key => "calendar";
    public override string Name => "My calendar";
    public override string Description => "Your events from Arctolite Calendar, including subscribed Outlook and Google calendars";
    public override string Example => "am I free Friday afternoon?";
    public override double Match(string question) => SuiteIntent.Calendar(question);

    protected override Task<ToolOutput?> Run(string question, ToolContext ctx, CancellationToken ct)
    {
        var now = SuiteTools.LocalNow(ctx);
        if (Data.Calendars() is null)
            return Task.FromResult<ToolOutput?>(new ToolOutput(Key, "Your calendar", "The user has no events in Arctolite Calendar (it hasn't been used on this PC yet).", "Arctolite Calendar has no events yet."));
        return Task.FromResult<ToolOutput?>(Answer(question, now));
    }

    /// <summary>The card and the model's text for a question (public for the morning briefing and tests).</summary>
    public ToolOutput Answer(string question, DateTime now)
    {
        bool free = SuiteIntent.AsksFree(question);
        if (SuiteIntent.AsksNext(question))
        {
            var next = Data.Occurrences(now, now.AddDays(60)).Where(x => !x.Occ.AllDay && x.Occ.Start >= now).Take(1).ToList();
            if (next.Count == 0) return new ToolOutput(Key, "Your next event", "There are no timed events in the user's calendar in the next 60 days.", "Nothing in the next 60 days.");
            var (o, cal) = next[0];
            var line = $"{SuiteTime.Label(o.Start, now)} {SuiteTools.Time(o.Start)}–{SuiteTools.Time(o.End)}: {o.Event.Title}" + (o.Event.Location is { Length: > 0 } l ? $" at {l}" : "") + $" ({cal})";
            return new ToolOutput(Key, "Your next event", "The user's next calendar event (Arctolite Calendar): " + line,
                $"**{SuiteTools.Md(o.Event.Title)}**  \n{Cap(SuiteTime.Label(o.Start, now))}, {SuiteTools.Time(o.Start)}–{SuiteTools.Time(o.End)}" + (o.Event.Location is { Length: > 0 } loc ? " · " + SuiteTools.Md(loc) : "") + " · " + SuiteTools.Md(cal));
        }
        bool mine = !free && System.Text.RegularExpressions.Regex.IsMatch(question, @"\bmy\s+(?:calendar|schedule|agenda|week|diary)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var win = SuiteTime.Parse(question, now, fallbackDays: mine ? 7 : 1);
        var occ = Data.Occurrences(win.From, win.To);
        return Compose(win, occ, now, free);
    }

    ToolOutput Compose(TimeWindow win, List<(Occurrence Occ, string Calendar)> occ, DateTime now, bool free)
    {
        var text = new StringBuilder();
        var md = new StringBuilder();
        string range = win.To - win.From <= TimeSpan.FromDays(1) ? win.From.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture)
            : $"{win.From:dddd d MMMM} to {win.To.AddTicks(-1):dddd d MMMM yyyy}";
        text.Append($"The user's calendar (Arctolite Calendar) for {win.Label} ({range}). The time now is {now:dddd d MMMM yyyy HH:mm}.\n");
        md.Append($"**{Cap(win.Label)}** · ").Append(occ.Count == 0 ? "no events" : occ.Count == 1 ? "1 event" : $"{occ.Count} events").Append("\n\n");
        if (occ.Count == 0) text.Append("No events.\n");
        bool multiDay = win.To - win.From > TimeSpan.FromDays(1);
        DateTime? lastDay = null;
        // "Next month" in a busy calendar: the first ones only (the model's input is small).
        foreach (var (o, cal) in occ.Take(MaxListed))
        {
            var e = o.Event;
            if (multiDay && o.Start.Date != lastDay)
            {
                lastDay = o.Start.Date;
                md.Append($"\n**{Cap(SuiteTime.Label(o.Start < win.From ? win.From : o.Start, now))}**\n\n");
            }
            string when = o.AllDay ? "all day" : $"{SuiteTools.Time(o.Start)}–{SuiteTools.Time(o.End)}";
            text.Append($"- {o.Start:ddd d MMM} {when}: {e.Title}");
            if (e.Location is { Length: > 0 } loc) text.Append($" at {loc}");
            if (e.Tentative) text.Append(" (tentative)");
            text.Append($" [calendar: {cal}]");
            if (e.Notes is { Length: > 0 } n) text.Append(" — notes: ").Append(SuiteTools.Cut(n, 160));
            text.Append('\n');
            md.Append($"- **{when}** {SuiteTools.Md(e.Title)}");
            if (e.Location is { Length: > 0 } l2) md.Append(" · ").Append(SuiteTools.Md(l2));
            md.Append(" · _").Append(SuiteTools.Md(cal)).Append("_\n");
        }
        if (occ.Count > MaxListed)
        {
            text.Append($"- …and {occ.Count - MaxListed} more events not listed\n");
            md.Append($"- …and {occ.Count - MaxListed} more\n");
        }
        if (free)
        {
            var gaps = FreeTime(win, occ.Select(x => x.Occ).ToList());
            var gapText = gaps.Count == 0 ? "no free time" : string.Join(", ", gaps.Select(g => $"{SuiteTools.Time(g.From)}–{SuiteTools.Time(g.To)}" + (win.To - win.From > TimeSpan.FromDays(1) ? $" ({g.From:ddd})" : "")));
            bool clear = occ.All(x => x.Occ.AllDay) && occ.Count == 0;
            text.Append(clear ? $"The user is free for all of {win.Label}.\n" : $"Free time in {win.Label} (between 08:00 and 20:00 unless the question names a part of the day): {gapText}.\n");
            md.Append('\n').Append(clear ? $"You're free {win.Label}." : gaps.Count == 0 ? "No free time then." : "**Free:** " + gapText).Append('\n');
        }
        return new ToolOutput(Key, "Your calendar", text.ToString().TrimEnd(), md.ToString().TrimEnd());
    }

    /// <summary>Gaps of at least 15 minutes between timed events (whole days: 08:00–20:00 each day).</summary>
    public static List<(DateTime From, DateTime To)> FreeTime(TimeWindow win, IReadOnlyList<Occurrence> occ)
    {
        var spans = new List<(DateTime, DateTime)>();
        bool wholeDays = win.From.TimeOfDay == TimeSpan.Zero && win.To.TimeOfDay == TimeSpan.Zero;
        for (var d = win.From.Date; d < win.To; d = d.AddDays(1))
        {
            var a = wholeDays ? d.AddHours(8) : (win.From > d ? win.From : d);
            var b = wholeDays ? d.AddHours(20) : (win.To < d.AddDays(1) ? win.To : d.AddDays(1));
            if (b > a) spans.Add((a, b));
        }
        var busy = occ.Where(o => !o.AllDay && !o.Event.Tentative).Select(o => (o.Start, o.End)).OrderBy(x => x.Start).ToList();
        var result = new List<(DateTime, DateTime)>();
        foreach (var (a, b) in spans)
        {
            var cursor = a;
            foreach (var (s, e) in busy)
            {
                if (e <= cursor || s >= b) continue;
                if (s > cursor && s - cursor >= TimeSpan.FromMinutes(15)) result.Add((cursor, s < b ? s : b));
                if (e > cursor) cursor = e;
                if (cursor >= b) break;
            }
            if (b > cursor && b - cursor >= TimeSpan.FromMinutes(15)) result.Add((cursor, b));
        }
        return result;
    }

    static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}

/// <summary>"What's due today?", "What's overdue?", "My reminders this week".</summary>
public sealed class RemindersTool : SuiteTool
{
    public RemindersTool(SuiteData data) : base(data) { }
    public override string Key => "reminders";
    public override string Name => "My reminders";
    public override string Description => "What's due and overdue in Arctolite Reminders";
    public override string Example => "what's due today?";
    public override double Match(string question) => SuiteIntent.Reminders(question);

    protected override Task<ToolOutput?> Run(string question, ToolContext ctx, CancellationToken ct)
    {
        var now = SuiteTools.LocalNow(ctx);
        var data = Data.Reminders();
        if (data is null)
            return Task.FromResult<ToolOutput?>(new ToolOutput(Key, "Your reminders", "The user has no reminders in Arctolite Reminders.", "Arctolite Reminders has no reminders yet."));
        return Task.FromResult<ToolOutput?>(Answer(data, question, now));
    }

    public ToolOutput Answer(RemindersData data, string question, DateTime now)
    {
        var lists = data.Lists.ToDictionary(l => l.Id, l => l.Name);
        var open = data.Items.Where(r => !r.Completed).ToList();
        var overdue = open.Where(r => r.IsOverdue(now)).OrderBy(r => r.Due).ToList();
        var win = SuiteTime.Parse(question, now, 1);
        List<Reminder> due;
        string label;
        if (SuiteIntent.AsksOverdue(question) && !win.Explicit) { due = new(); label = "overdue"; }
        else
        {
            // Date-only reminders count on their day; a window that includes today also shows what's overdue.
            due = open.Where(r => r.Due is { } d && !r.IsOverdue(now) && (r.HasTime ? win.Contains(d) : d.Date >= win.From.Date && d.Date < (win.To.TimeOfDay == TimeSpan.Zero ? win.To : win.To.Date.AddDays(1))))
                .OrderBy(r => r.Due).ToList();
            label = win.Label;
            if (!win.Contains(now) && win.From > now) overdue = new();
        }
        var text = new StringBuilder($"The user's reminders (Arctolite Reminders). The time now is {now:dddd d MMMM yyyy HH:mm}.\n");
        var md = new StringBuilder();
        void Lines(string heading, List<Reminder> items)
        {
            text.Append(heading).Append(":\n");
            if (items.Count == 0) text.Append("- none\n");
            if (items.Count > 0) md.Append($"**{heading}**\n\n");
            foreach (var r in items.Take(25))
            {
                var when = ReminderLogic.DueText(r, now, use24h: !CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('t'));
                var list = lists.TryGetValue(r.ListId, out var ln) ? ln : "Reminders";
                var bang = r.Priority > 0 ? new string('!', (int)r.Priority) + " " : "";
                text.Append($"- {bang}{r.Title}" + (when.Length > 0 ? $" (due {when})" : "") + $" [list: {list}]" + (r.Flagged ? " [flagged]" : "") + (r.Notes is { Length: > 0 } n ? " — " + SuiteTools.Cut(n, 120) : "") + "\n");
                md.Append($"- {bang}{SuiteTools.Md(r.Title)}" + (when.Length > 0 ? $" · {SuiteTools.Md(when)}" : "") + $" · _{SuiteTools.Md(list)}_\n");
            }
            if (items.Count > 25) { text.Append($"- …and {items.Count - 25} more\n"); md.Append($"- …and {items.Count - 25} more\n"); }
            if (items.Count > 0) md.Append('\n');
        }
        if (overdue.Count > 0 || label == "overdue") Lines("Overdue", overdue);
        if (label != "overdue") Lines("Due " + label, due);
        text.Append($"Open reminders in all: {open.Count} ({open.Count(r => r.Flagged)} flagged).");
        if (md.Length == 0) md.Append(label == "overdue" ? "Nothing is overdue." : $"Nothing due {label}.");
        return new ToolOutput(Key, "Your reminders", text.ToString(), md.ToString().TrimEnd());
    }
}

/// <summary>"Summarise my unread mail": the newest unread messages from Arctolite Mail's saved copy (never signs in).</summary>
public sealed class MailTool : SuiteTool
{
    public const int MaxMessages = 12;
    public MailTool(SuiteData data) : base(data) { }
    public override string Key => "mail";
    public override string Name => "My mail";
    public override string Description => "Your newest unread mail, from what Arctolite Mail has already downloaded (it never signs in)";
    public override string Example => "summarise my unread mail";
    public override double Match(string question) => SuiteIntent.Mail(question);

    protected override Task<ToolOutput?> Run(string question, ToolContext ctx, CancellationToken ct)
    {
        var now = ctx.Now;
        var settings = Data.MailSettings();
        if (settings is null || settings.Accounts.Count == 0)
            return Task.FromResult<ToolOutput?>(new ToolOutput(Key, "Your mail", "Arctolite Mail has no accounts on this PC.", "Arctolite Mail isn't set up yet."));
        var unread = Data.UnreadMail(MaxMessages);
        var text = new StringBuilder($"The user's newest unread emails in their inbox ({unread.Count} shown, newest first), from Arctolite Mail's copy on this PC (it may be a little out of date):\n");
        var md = new StringBuilder(unread.Count == 0 ? "No unread mail in your inbox." : $"**{unread.Count} unread**" + (unread.Count == MaxMessages ? " (newest)" : "") + "\n\n");
        int i = 1;
        foreach (var (h, acc) in unread)
        {
            text.Append($"{i++}. From {h.Sender}" + (h.FromAddress.Length > 0 && h.FromName.Length > 0 ? $" <{h.FromAddress}>" : "") + $", {h.Date.LocalDateTime:ddd d MMM HH:mm}"
                + (settings.Accounts.Count > 1 ? $", account {acc}" : "") + $": “{h.Subject}”" + (h.HasAttachments ? " (attachment)" : "") + (h.Preview.Length > 0 ? " — " + SuiteTools.Cut(h.Preview, 200) : "") + "\n");
            md.Append($"- **{SuiteTools.Md(h.Sender)}** — {SuiteTools.Md(SuiteTools.Cut(h.Subject, 80))} · {SuiteTools.Ago(h.Date, now)}\n");
        }
        if (unread.Count == 0) text.Append("None.\n");
        return Task.FromResult<ToolOutput?>(new ToolOutput(Key, "Your mail", text.ToString().TrimEnd(), md.ToString().TrimEnd()));
    }
}

/// <summary>"Find my note about the boiler": searches Arctolite Notes' notes.</summary>
public sealed class NotesTool : SuiteTool
{
    public NotesTool(SuiteData data) : base(data) { }
    public override string Key => "notes";
    public override string Name => "My notes";
    public override string Description => "Finds things in your Arctolite Notes notes";
    public override string Example => "find my note about the boiler";
    public override double Match(string question) => SuiteIntent.Notes(question);

    protected override Task<ToolOutput?> Run(string question, ToolContext ctx, CancellationToken ct)
    {
        var notes = Data.Notes();
        if (notes.Count == 0)
            return Task.FromResult<ToolOutput?>(new ToolOutput(Key, "Your notes", "The user has no notes in Arctolite Notes.", "Arctolite Notes has no notes yet."));
        var query = ctx.Forced ? question : SuiteIntent.NotesQuery(question);
        return Task.FromResult<ToolOutput?>(Search(notes, query, ctx.Now.LocalDateTime));
    }

    public ToolOutput Search(IReadOnlyList<SuiteData.NoteFile> notes, string query, DateTime now)
    {
        var terms = AIText.Terms(query);
        List<(SuiteData.NoteFile Note, double Score)> hits;
        if (terms.Count == 0) hits = notes.Take(8).Select(n => (n, 0.0)).ToList();
        else
        {
            var bm = new Bm25(notes.Select(n => n.Title + "\n" + n.Text));
            var scores = bm.ScoreAll(query);
            hits = notes.Select((n, i) => (n, scores[i] + (AIText.Terms(n.Title).Intersect(terms).Any() ? 1.5 : 0))).Where(x => x.Item2 > 0).OrderByDescending(x => x.Item2).Take(3).ToList();
        }
        var text = new StringBuilder(terms.Count == 0 ? "The user's most recent notes (Arctolite Notes):\n" : $"The user's notes (Arctolite Notes) that best match “{query}”:\n");
        var md = new StringBuilder();
        if (hits.Count == 0)
        {
            text.Append("No note matches.");
            md.Append($"No note mentions “{SuiteTools.Md(query)}”.");
        }
        foreach (var (n, _) in hits)
        {
            var excerpt = terms.Count == 0 ? SuiteTools.Cut(n.Text, 300) : Excerpt(n.Text, terms, 1400);
            text.Append($"--- Note “{n.Title}” (last changed {n.Modified:d MMM yyyy}):\n{excerpt}\n");
            md.Append($"- **{SuiteTools.Md(n.Title)}** · {SuiteTools.Ago(new DateTimeOffset(n.Modified), new DateTimeOffset(now))}\n  {SuiteTools.Md(SuiteTools.Cut(Excerpt(n.Text, terms, 160), 160))}\n");
        }
        return new ToolOutput(Key, "Your notes", text.ToString().TrimEnd(), md.ToString().TrimEnd());
    }

    /// <summary>The part of a note around its first matching word.</summary>
    public static string Excerpt(string text, IReadOnlyList<string> terms, int max)
    {
        if (text.Length <= max) return text.Trim();
        int best = -1;
        foreach (var t in terms)
        {
            int at = text.IndexOf(t, StringComparison.OrdinalIgnoreCase);
            if (at >= 0 && (best < 0 || at < best)) best = at;
        }
        if (best < 0) return text[..max].TrimEnd() + "…";
        int start = Math.Max(0, best - max / 3);
        int nl = text.LastIndexOf('\n', best, Math.Min(best, 200));
        if (nl > start) start = nl + 1;
        int len = Math.Min(max, text.Length - start);
        return (start > 0 ? "…" : "") + text.Substring(start, len).Trim() + (start + len < text.Length ? "…" : "");
    }
}

/// <summary>"What's new in my feeds?": the latest stories Arctolite News has downloaded.</summary>
public sealed class NewsTool : SuiteTool
{
    public NewsTool(SuiteData data) : base(data) { }
    public override string Key => "feeds";
    public override string Name => "My feeds";
    public override string Description => "The latest stories from the sites you follow in Arctolite News";
    public override string Example => "what's new in my feeds?";
    public override double Match(string question) => SuiteIntent.News(question);

    protected override Task<ToolOutput?> Run(string question, ToolContext ctx, CancellationToken ct)
    {
        if (Data.NewsFeeds().Count == 0)
            return Task.FromResult<ToolOutput?>(new ToolOutput(Key, "Your feeds", "The user doesn't follow any feeds in Arctolite News.", "You don't follow any feeds in Arctolite News yet."));
        return Task.FromResult<ToolOutput?>(Answer(ctx.Forced ? question : SuiteIntent.NewsTopic(question), ctx.Now, 8));
    }

    public ToolOutput Answer(string? topic, DateTimeOffset now, int count)
    {
        var all = Data.LatestNews(topic is null ? count : 400);
        if (topic is not null)
        {
            var terms = AIText.Terms(topic).ToHashSet();
            all = all.Where(x => AIText.Terms(x.Article.Title + " " + x.Article.Preview).Any(terms.Contains)).Take(count).ToList();
        }
        var text = new StringBuilder(topic is null ? "The newest stories from the feeds the user follows (Arctolite News), unread first:\n" : $"Stories about “{topic}” from the feeds the user follows (Arctolite News):\n");
        var md = new StringBuilder();
        if (all.Count == 0) { text.Append("None."); md.Append(topic is null ? "No stories yet." : $"Nothing about “{SuiteTools.Md(topic)}” in your feeds."); }
        int i = 1;
        foreach (var (a, feed) in all)
        {
            var when = a.Published == default ? a.Fetched : a.Published;
            text.Append($"{i++}. {a.Title} — {feed}, {when.LocalDateTime:ddd d MMM HH:mm}" + (a.Read ? " (read)" : "") + (a.Preview.Length > 0 ? ": " + SuiteTools.Cut(a.Preview, 220) : "") + (a.Link is { Length: > 0 } l ? $" <{l}>" : "") + "\n");
            var title = SuiteTools.Md(SuiteTools.Cut(a.Title, 110));
            md.Append(a.Link is { Length: > 0 } link && Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? $"- [{title}]({u.AbsoluteUri})" : $"- {title}");
            md.Append($" · _{SuiteTools.Md(feed)}_ · {SuiteTools.Ago(when, now)}\n");
        }
        return new ToolOutput(Key, "Your feeds", text.ToString().TrimEnd(), md.ToString().TrimEnd());
    }
}

/// <summary>The weather "here": the place saved in Arctolite Weather (its last download, refreshed when it's old).</summary>
public sealed class HomeWeatherTool : SuiteTool
{
    public HomeWeatherTool(SuiteData data) : base(data) { }
    public override string Key => "myweather";
    public override string Name => "Weather here";
    public override string Description => "The forecast for your place saved in Arctolite Weather";
    public override string Example => "will it rain here tomorrow?";
    public override bool UsesInternet => true;
    public override double Match(string question) => SuiteIntent.Weather(question);

    protected override async Task<ToolOutput?> Run(string question, ToolContext ctx, CancellationToken ct)
    {
        var places = Data.WeatherPlaces();
        if (places.Count == 0) return null; // the built-in weather tool asks for a place instead
        var place = places[0];
        var cached = Data.CachedForecast(place);
        Forecast? f = cached?.Forecast;
        if ((cached is null || ctx.Now - cached.Value.Fetched > TimeSpan.FromHours(3)) && !ctx.Settings.Offline)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(6));
                var json = await ctx.Http.GetStringAsync(ForecastParser.ForecastUrl(place.Latitude, place.Longitude), cts.Token).ConfigureAwait(false);
                f = ForecastParser.Parse(json);
            }
            catch (Exception) when (!ct.IsCancellationRequested) { /* keep the saved forecast */ }
        }
        if (f is null) return null;
        return Describe(place, f, Data.UsesFahrenheit(), question);
    }

    /// <summary>The card and text for a forecast (public for the morning briefing and tests).</summary>
    public static ToolOutput Describe(WeatherLocation place, Forecast f, bool fahrenheit, string question = "")
    {
        string T(double c) => !double.IsFinite(c) ? "?" : (fahrenheit ? Math.Round(c * 9 / 5 + 32) : Math.Round(c)).ToString("0", CultureInfo.InvariantCulture) + "°";
        var name = place.Name.Length > 0 ? place.Name : "your place";
        var text = new StringBuilder($"Weather for {name}" + (place.Detail.Length > 0 ? $" ({place.Detail})" : "") + $", the user's place saved in Arctolite Weather (temperatures in °{(fahrenheit ? "F" : "C")}):\n");
        text.Append($"Now: {T(f.Temp)}, {WeatherWords.Describe(f.Code)}" + (double.IsFinite(f.FeelsLike) ? $", feels like {T(f.FeelsLike)}" : "") + (double.IsFinite(f.WindSpeed) ? $", wind {Math.Round(f.WindSpeed)} km/h" : "") + ".\n");
        foreach (var d in f.Days.Take(3))
        {
            var day = d.Date.Date == f.LocalNow.Date ? "Today" : d.Date.Date == f.LocalNow.Date.AddDays(1) ? "Tomorrow" : d.Date.ToString("dddd", CultureInfo.InvariantCulture);
            text.Append($"{day}: {WeatherWords.Describe(d.Code)}, high {T(d.High)}, low {T(d.Low)}" + (double.IsFinite(d.PrecipChance) ? $", {Math.Round(d.PrecipChance)}% chance of rain/snow" : "") + (double.IsFinite(d.PrecipSum) && d.PrecipSum > 0 ? $" ({d.PrecipSum:0.#} mm)" : "") + ".\n");
        }
        var today = f.Today;
        var md = $"**{SuiteTools.Md(name)}** · {T(f.Temp)} {WeatherWords.Describe(f.Code)}"
            + (today is not null ? $"  \nH {T(today.High)} · L {T(today.Low)}" + (double.IsFinite(today.PrecipChance) && today.PrecipChance >= 20 ? $" · {Math.Round(today.PrecipChance)}% rain" : "") : "");
        if (f.Days.Count > 1 && question.Contains("tomorrow", StringComparison.OrdinalIgnoreCase))
        {
            var t = f.Days[1];
            md += $"  \nTomorrow: {WeatherWords.Describe(t.Code)}, H {T(t.High)} · L {T(t.Low)}" + (double.IsFinite(t.PrecipChance) ? $" · {Math.Round(t.PrecipChance)}% rain" : "");
        }
        md += "\n\n" + ForecastParser.AttributionMarkdown;
        return new ToolOutput("myweather", "Weather here", text.ToString().TrimEnd(), md);
    }
}

/// <summary>WMO weather codes (Open-Meteo) in words.</summary>
public static class WeatherWords
{
    public static string Describe(int code) => code switch
    {
        0 => "clear",
        1 => "mainly clear",
        2 => "partly cloudy",
        3 => "overcast",
        45 or 48 => "fog",
        51 or 53 or 55 => "drizzle",
        56 or 57 => "freezing drizzle",
        61 => "light rain",
        63 => "rain",
        65 => "heavy rain",
        66 or 67 => "freezing rain",
        71 => "light snow",
        73 => "snow",
        75 => "heavy snow",
        77 => "snow grains",
        80 or 81 => "rain showers",
        82 => "violent rain showers",
        85 or 86 => "snow showers",
        95 => "thunderstorm",
        96 or 99 => "thunderstorm with hail",
        _ => "mixed weather",
    };
}

/// <summary>"What's playing?": Arctolite Music's current song, when it runs in this process.</summary>
public sealed class MusicTool : IAITool
{
    public string Key => "nowplaying";
    public string Name => "Now playing";
    public string Category => "Suite";
    public string Description => "What Arctolite Music is playing";
    public string Example => "what's playing?";
    public bool UsesInternet => false;
    public bool OnByDefault => true;
    public double Match(string question) => SuiteTools.NowPlaying is null ? 0 : SuiteIntent.Music(question);

    public Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        NowPlayingInfo? np = null;
        try { np = SuiteTools.NowPlaying?.Invoke(); } catch (Exception) { }
        if (np is null) return Task.FromResult<ToolOutput?>(new ToolOutput(Key, "Now playing", "Nothing is playing in Arctolite Music.", "Nothing is playing in Arctolite Music.", Instant: true));
        var who = np.Artist is { Length: > 0 } a ? " by " + a : "";
        var album = np.Album is { Length: > 0 } al ? $" (from {al})" : "";
        var state = np.Playing ? "Playing" : "Paused";
        var text = $"{state} in Arctolite Music: “{np.Title}”{who}{album}.";
        var md = $"**{SuiteTools.Md(np.Title)}**" + (np.Artist is { Length: > 0 } ar ? $"  \n{SuiteTools.Md(ar)}" : "") + (np.Album is { Length: > 0 } alb ? $" · _{SuiteTools.Md(alb)}_" : "") + $"  \n{state}";
        return Task.FromResult<ToolOutput?>(new ToolOutput(Key, "Now playing", text, md));
    }
}

/// <summary>"Find my photos of the beach from last summer": file and folder names and dates (Photos' own library scan).</summary>
public sealed class PhotosTool : SuiteTool
{
    public const int MaxListed = 12;
    public PhotosTool(SuiteData data) : base(data) { }
    public override string Key => "photos";
    public override string Name => "My photos";
    public override string Description => "Finds pictures in your Photos library by words in their names or folders and by date";
    public override string Example => "find my photos from last summer";
    public override double Match(string question) => AppRequests.PhotoSearchText(question) is not null ? 0.95 : 0;

    protected override Task<ToolOutput?> Run(string question, ToolContext ctx, CancellationToken ct)
    {
        if (AppRequests.PhotoSearchText(question) is not { } rest || AppRequests.PhotoSource is not { } source) return Task.FromResult<ToolOutput?>(null);
        var q = AppRequests.ParsePhotoQuery(rest, SuiteTools.LocalNow(ctx));
        var hits = source(ct).Where(p => q.Matches(p.Path, p.Date)).OrderByDescending(p => p.Date).Take(500).ToList();
        return Task.FromResult<ToolOutput?>(Answer(q, hits));
    }

    /// <summary>The card (public for tests).</summary>
    public static ToolOutput Answer(AppRequests.PhotoQuery q, IReadOnlyList<(string Path, DateTime Date)> hits)
    {
        var what = q.Describe();
        if (hits.Count == 0)
        {
            var none = $"No photos found{(what.Length > 0 ? " for " + what : "")}. Photos are matched by their file and folder names and dates (the pictures themselves aren't looked at).";
            return new ToolOutput("photos", "My photos", none, none, Instant: true);
        }
        var sb = new System.Text.StringBuilder();
        sb.Append($"**{hits.Count}{(hits.Count >= 500 ? "+" : "")} photo{(hits.Count == 1 ? "" : "s")}**{(what.Length > 0 ? " · " + SuiteTools.Md(what) : "")}\n\n");
        foreach (var (path, date) in hits.Take(MaxListed))
            sb.Append("- [").Append(SuiteTools.Md(Path.GetFileName(path))).Append("](").Append(new Uri(path).AbsoluteUri).Append(") · ").Append(date.ToString("d MMM yyyy")).Append('\n');
        if (hits.Count > MaxListed) sb.Append($"\n…and {hits.Count - MaxListed} more.");
        var text = $"Found {hits.Count} photos ({what}): " + string.Join("; ", hits.Take(MaxListed).Select(h => $"{Path.GetFileName(h.Path)} ({h.Date:yyyy-MM-dd})"));
        return new ToolOutput("photos", "My photos", text, sb.ToString().TrimEnd(), Instant: true) { Action = AppRequests.Photos(new PhotosPayload(hits[0].Path, what, hits.Count)) };
    }
}
