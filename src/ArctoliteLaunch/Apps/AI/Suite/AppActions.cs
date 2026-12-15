using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.AI;

namespace Arctolite.UI.Apps.AI.Suite;

// NO WPF in this file: it's compiled into the tests too.

/// <summary>The newer kinds of <see cref="ToolAction"/> (3.5): acting in more Arctolite apps.</summary>
public static class AppActionKinds
{
    public const string TimerSet = "clock.timer";
    public const string AppOpen = "app.open";
    public const string MailCompose = "mail.compose";
    public const string MessageCompose = "messages.compose";
    public const string PhotosOpen = "photos.open";
}

/// <summary>A countdown timer to start in Arctolite Clock.</summary>
public sealed record TimerPayload(int Seconds, string? Label = null);
/// <summary>An Arctolite app to open (its key), optionally on an item (a note to look for, a place, a file).</summary>
public sealed record OpenPayload(string App, string? Item = null);
/// <summary>A new e-mail opened in Arctolite Mail's compose window — never sent.</summary>
public sealed record MailPayload(string? To = null, string? Subject = null, string? Body = null, string? Attachment = null);
/// <summary>A text message drafted for Arctolite Messages — never sent.</summary>
public sealed record MessagePayload(string? To, string Text);
/// <summary>Photos to show in Arctolite Photos (the first one opens; the search is described).</summary>
public sealed record PhotosPayload(string Path, string? Query = null, int Count = 1);

/// <summary>
/// Natural-language requests for the newer actions ("set a timer for 10 minutes", "open the weather", "email Sam
/// about Friday", "text mum saying I'm late") and photo searches by words and dates. Like <see cref="SuiteRequests"/>,
/// nothing here changes anything: the result is a card with a button and a confirmation.
/// </summary>
public static class AppRequests
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    const string Lead = @"^\s*(?:(?:hey|ok|okay)\s+)?(?:(?:please|can\s+you|could\s+you|would\s+you|will\s+you)\s+)?";

    /// <summary>Spoken app names → keys (Arctolite's built-in apps).</summary>
    public static readonly IReadOnlyDictionary<string, string> AppNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["files"] = "files", ["file explorer"] = "files", ["player"] = "player", ["video player"] = "player", ["photos"] = "photos", ["pictures"] = "photos",
        ["gallery"] = "photos", ["browser"] = "browser", ["web browser"] = "browser", ["music"] = "music", ["notes"] = "notes", ["reader"] = "reader",
        ["books"] = "reader", ["calendar"] = "calendar", ["calculator"] = "calculator", ["weather"] = "weather", ["forecast"] = "weather",
        ["camera"] = "camera", ["clock"] = "clock", ["alarms"] = "clock", ["timers"] = "clock", ["stopwatch"] = "clock", ["mail"] = "mail",
        ["email"] = "mail", ["e-mail"] = "mail", ["inbox"] = "mail", ["news"] = "news", ["reminders"] = "reminders", ["to-do list"] = "reminders",
        ["todo list"] = "reminders", ["whiteboard"] = "whiteboard", ["maps"] = "maps", ["map"] = "maps", ["messages"] = "messages", ["texts"] = "messages",
        ["podcasts"] = "podcasts", ["translate"] = "translate", ["translator"] = "translate", ["voice memos"] = "memos", ["memos"] = "memos",
        ["recorder"] = "memos", ["bible"] = "bible", ["almanac"] = "almanac", ["moon"] = "almanac", ["edges"] = "edges",
    };

    /// <summary>The display name of an app key ("weather" → "Weather").</summary>
    public static string AppTitle(string key) => key switch
    {
        "memos" => "Voice Memos",
        _ => key.Length == 0 ? key : char.ToUpperInvariant(key[0]) + key[1..],
    };

    static readonly Regex TimerRx = new(Lead + @"(?:set|start|make|create|put\s+on|run)\s+(?:a|an|me\s+a|the)?\s*(?<pre>[\w\s.,-]*?)\s*(?:timer|countdown)\b\s*(?:for|of|:)?\s*(?<rest>.*?)\s*[.!?]*\s*$", O);
    static readonly Regex TimerShortRx = new(@"^\s*(?:timer|countdown)\s*(?:for|of|:)?\s*(?<rest>.+?)\s*[.!?]*\s*$", O);
    static readonly Regex UnitRx = new(@"(?<n>\d+(?:[.,]\d+)?|an?|one|two|three|four|five|six|seven|eight|nine|ten|twelve|fifteen|twenty|thirty|forty|forty-five|ninety|half\s+an?)\s*-?\s*(?<u>hours?|hrs?|h|minutes?|mins?|m|seconds?|secs?|s)\b", O);

    static readonly Regex OpenRx = new(Lead + @"(?:open|launch|start|go\s+to|bring\s+up|switch\s+to)\s+(?:up\s+)?(?:the\s+|my\s+)?(?:arctolite\s+)?(?<app>[\p{L}\s-]{2,30}?)(?:\s+app)?(?:\s+(?:on|at|to|for|with|about)\s+(?<item>.+?))?\s*[.!?]*\s*$", O);
    static readonly Regex OpenNoteRx = new(Lead + @"open\s+(?:my|the)\s+note\s+(?:about|called|named|titled|on)\s+(?<item>.+?)\s*[.!?]*\s*$", O);

    static readonly Regex MailRx = new(Lead + @"(?:compose|write|draft|send|start)\s+(?:a\s+|an\s+|new\s+)?(?:e-?mail|mail)\s*(?:message\s*)?(?:to\s+(?<to>[^\s,]+(?:\s+[^\s,]+)?(?=\s+(?:about|saying|re|regarding|with|that)\b|\s*$|,))?)?\s*,?\s*(?:(?:about|re:?|regarding|with\s+(?:the\s+)?subject)\s+(?<subject>.+?))?\s*(?:(?:saying|that\s+says|with\s+the\s+text|:)\s+(?<body>.+?))?\s*[.!?]*\s*$", O | RegexOptions.Singleline);
    static readonly Regex MailToRx = new(Lead + @"e-?mail\s+(?<to>[^\s,]+(?:\s+(?!about|saying|re\b|regarding)[^\s,]+)?)\s*,?\s*(?:(?:about|re:?|regarding)\s+(?<subject>.+?))?\s*(?:(?:saying|that\s+says|:)\s+(?<body>.+?))?\s*[.!?]*\s*$", O | RegexOptions.Singleline);
    static readonly Regex TextRx = new(Lead + @"(?:(?:send|write|draft|compose)\s+(?:a\s+)?(?:text|message|sms|text\s+message)\s+to|text|message|sms)\s+(?<to>[^\s,]+(?:\s+(?!saying|that|telling)[^\s,]+)?)\s*,?\s*(?:saying|that\s+says|telling\s+(?:them|him|her)|that|:)\s+(?<text>.+?)\s*$", O | RegexOptions.Singleline);

    static readonly Regex PhotosRx = new(Lead + @"(?:find|show|search(?:\s+for)?|look\s+for|get|pull\s+up|where\s+are)\s+(?:me\s+)?(?:all\s+)?(?:my\s+|the\s+)?(?:photos|pictures|pics|images|screenshots|selfies)\b(?<rest>.*?)\s*[.!?]*\s*$", O);

    /// <summary>The action a request asks for, or null.</summary>
    public static ToolAction? Parse(string text, DateTime now)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Length > 2000) return null;
        if ((TimerRx.Match(text) is { Success: true } tm ? tm : TimerShortRx.Match(text)) is { Success: true } t)
        {
            var spec = (t.Groups["pre"].Success ? t.Groups["pre"].Value + " " : "") + t.Groups["rest"].Value;
            if (Duration(spec, out var label) is { } secs) return Timer(new TimerPayload(secs, label));
        }
        if (TextRx.Match(text) is { Success: true } sm && Clean(sm.Groups["text"].Value) is { Length: > 0 } msg)
            return Message(new MessagePayload(Clean(sm.Groups["to"].Value), msg));
        if ((MailRx.Match(text) is { Success: true } mm ? mm : MailToRx.Match(text)) is { Success: true } m)
        {
            var to = Clean(m.Groups["to"].Value);
            if (to.Length > 0 || m.Groups["subject"].Success || m.Groups["body"].Success)
                return Mail(new MailPayload(to.Length > 0 ? to : null, m.Groups["subject"].Success ? Cap(Clean(m.Groups["subject"].Value)) : null, m.Groups["body"].Success ? Clean(m.Groups["body"].Value) : null));
        }
        if (OpenNoteRx.Match(text) is { Success: true } on) return Open(new OpenPayload("notes", Clean(on.Groups["item"].Value)));
        if (OpenRx.Match(text) is { Success: true } om && AppKey(om.Groups["app"].Value) is { } key)
            return Open(new OpenPayload(key, om.Groups["item"].Success ? Clean(om.Groups["item"].Value) : null));
        return null;
    }

    /// <summary>"the weather" → "weather"; null when it isn't an Arctolite app.</summary>
    public static string? AppKey(string name)
    {
        var n = Regex.Replace(name.Trim().ToLowerInvariant(), @"^(?:the|my|arctolite)\s+|\s+app$", "").Trim();
        return AppNames.TryGetValue(n, out var k) ? k : null;
    }

    static string Clean(string s) => s.Trim().Trim('"', '“', '”', '\'').Trim();
    static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..];

    static readonly Dictionary<string, double> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["a"] = 1, ["an"] = 1, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9,
        ["ten"] = 10, ["twelve"] = 12, ["fifteen"] = 15, ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40, ["forty-five"] = 45, ["ninety"] = 90,
    };

    /// <summary>
    /// Seconds in "10 minutes", "1 hour 30 minutes", "90 seconds", "half an hour", "5 min for the eggs" (label "the
    /// eggs"); null when there's no duration or it's over a day.
    /// </summary>
    public static int? Duration(string spec, out string? label)
    {
        label = null;
        double total = 0;
        var rest = spec;
        foreach (Match u in UnitRx.Matches(spec))
        {
            var n = u.Groups["n"].Value.ToLowerInvariant();
            double v = n.StartsWith("half") ? 0.5 : Words.TryGetValue(n, out var w) ? w : double.Parse(n.Replace(',', '.'), CultureInfo.InvariantCulture);
            var unit = u.Groups["u"].Value.ToLowerInvariant();
            total += unit.StartsWith('h') ? v * 3600 : unit.StartsWith('m') ? v * 60 : v;
            rest = rest.Replace(u.Value, " ");
        }
        if (Regex.IsMatch(spec, @"\band\s+a\s+half\b", O)) total += UnitRx.Match(spec) is { Success: true } first && first.Groups["u"].Value.StartsWith('h') ? 1800 : 30;
        if (total < 1 || total > 86400) return null;
        var l = Regex.Replace(rest, @"\b(?:and(?:\s+a\s+half)?|for|called|named|labelled|labeled|to|on|timer|countdown)\b", " ", O);
        l = Regex.Replace(l, @"[\s.,!?-]+", " ").Trim();
        label = l.Length > 0 ? Cap(l) : null;
        return (int)Math.Round(total);
    }

    public static ToolAction Timer(TimerPayload p) => new(AppActionKinds.TimerSet, "Start timer", JsonSerializer.Serialize(p, Json));
    public static ToolAction Open(OpenPayload p) => new(AppActionKinds.AppOpen, "Open " + AppTitle(p.App), JsonSerializer.Serialize(p, Json));
    public static ToolAction Mail(MailPayload p) => new(AppActionKinds.MailCompose, "Draft in Mail", JsonSerializer.Serialize(p, Json));
    public static ToolAction Message(MessagePayload p) => new(AppActionKinds.MessageCompose, "Draft in Messages", JsonSerializer.Serialize(p, Json));
    public static ToolAction Photos(PhotosPayload p) => new(AppActionKinds.PhotosOpen, p.Count > 1 ? "Show in Photos" : "Open in Photos", JsonSerializer.Serialize(p, Json));

    public static T? Payload<T>(ToolAction a) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(a.Json, Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>"1 h 30 min", "10 min", "45 s".</summary>
    public static string DurationText(int seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        var parts = new List<string>();
        if (t.Hours + t.Days * 24 > 0) parts.Add($"{t.Hours + t.Days * 24} h");
        if (t.Minutes > 0) parts.Add($"{t.Minutes} min");
        if (t.Seconds > 0) parts.Add($"{t.Seconds} s");
        return string.Join(" ", parts);
    }

    /// <summary>What Confirm will do, for the newer kinds (null for others).</summary>
    public static string? Describe(ToolAction a)
    {
        switch (a.Kind)
        {
            case AppActionKinds.TimerSet when Payload<TimerPayload>(a) is { } t:
                return $"Start a {DurationText(t.Seconds)} timer{(t.Label is { Length: > 0 } l ? $" “{l}”" : "")} in Arctolite Clock.";
            case AppActionKinds.AppOpen when Payload<OpenPayload>(a) is { } o:
                return o.Item is { Length: > 0 } item
                    ? (o.App == "notes" ? $"Open your note about “{item}” in Arctolite Notes." : $"Open Arctolite {AppTitle(o.App)} on “{item}”.")
                    : $"Open Arctolite {AppTitle(o.App)}.";
            case AppActionKinds.MailCompose when Payload<MailPayload>(a) is { } m:
                {
                    var sb = new StringBuilder("Open a new e-mail in Arctolite Mail");
                    if (m.To is { Length: > 0 } to) sb.Append(" to ").Append(to);
                    if (m.Subject is { Length: > 0 } s) sb.Append(", subject “").Append(s).Append('”');
                    if (m.Attachment is { Length: > 0 } f) sb.Append(", with ").Append(System.IO.Path.GetFileName(f)).Append(" attached");
                    return sb.Append(". It isn't sent: you check it and tap Send.").ToString();
                }
            case AppActionKinds.MessageCompose when Payload<MessagePayload>(a) is { } msg:
                return $"Draft a message{(msg.To is { Length: > 0 } who ? " to " + who : "")}: “{Short(msg.Text, 120)}”. Arctolite Messages opens with it copied, ready to paste into the conversation; it isn't sent.";
            case AppActionKinds.PhotosOpen when Payload<PhotosPayload>(a) is { } p:
                return p.Count > 1 ? $"Open Arctolite Photos at the first of {p.Count} photos{(p.Query is { Length: > 0 } q ? $" matching “{q}”" : "")}." : $"Open {System.IO.Path.GetFileName(p.Path)} in Arctolite Photos.";
        }
        return null;
    }

    static string Short(string s, int max) { s = s.Replace('\n', ' ').Trim(); return s.Length <= max ? s : s[..max].TrimEnd() + "…"; }

    /// <summary>The card for one of the newer actions.</summary>
    public static ToolOutput Card(ToolAction a)
    {
        var what = Describe(a) ?? a.Label;
        var title = a.Kind switch
        {
            AppActionKinds.TimerSet => "New timer",
            AppActionKinds.AppOpen => "Open an app",
            AppActionKinds.MailCompose => "New e-mail",
            AppActionKinds.MessageCompose => "New message",
            _ => "Photos",
        };
        return new ToolOutput("quickadd", title, what, $"**{title}**\n\n{what}\n\nNothing happens until you tap **{a.Label}**.", Instant: true) { Action = a };
    }

    // ───────── photos: words and dates ─────────

    /// <summary>A photo search: words to find in file and folder names, and a date range (local, end exclusive).</summary>
    public sealed record PhotoQuery(IReadOnlyList<string> Words, DateTime? From, DateTime? To, bool Screenshots)
    {
        public bool Matches(string path, DateTime date)
        {
            if (From is { } f && date < f) return false;
            if (To is { } t && date >= t) return false;
            var hay = path.Replace('\\', '/').ToLowerInvariant();
            if (Screenshots && !hay.Contains("screenshot") && !hay.Contains("screen shot") && !hay.Contains("bildschirm")) return false;
            var name = hay[(hay.LastIndexOf('/', Math.Max(0, hay.Length - 1)) + 1)..];
            var folders = hay.Split('/').TakeLast(4);
            return Words.All(w => name.Contains(w) || folders.Any(d => d.Contains(w)));
        }

        public string Describe()
        {
            var parts = new List<string>();
            if (Words.Count > 0) parts.Add(string.Join(" ", Words));
            if (From is { } f && To is { } t) parts.Add(t - f <= TimeSpan.FromDays(1) ? f.ToString("d MMM yyyy") : $"{f:d MMM yyyy}–{t.AddDays(-1):d MMM yyyy}");
            else if (From is { } f2) parts.Add("since " + f2.ToString("d MMM yyyy"));
            if (Screenshots) parts.Add("screenshots");
            return string.Join(", ", parts);
        }
    }

    static readonly string[] Months = { "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december" };
    static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "of", "from", "with", "at", "in", "on", "the", "a", "an", "my", "me", "i", "took", "taken", "that", "which", "where", "we", "were", "was", "and",
        "photos", "pictures", "pics", "images", "photo", "picture", "during", "last", "this", "around", "about", "some", "all", "any", "show", "find",
    };

    /// <summary>"photos of the beach from last summer" → words [beach], June–August last year.</summary>
    public static PhotoQuery ParsePhotoQuery(string rest, DateTime now)
    {
        var s = " " + rest.ToLowerInvariant() + " ";
        DateTime? from = null, to = null;
        void Range(DateTime f, DateTime t, string matched) { from ??= f; to ??= t; s = s.Replace(matched, " "); }
        var today = now.Date;
        Match mt;
        if ((mt = Regex.Match(s, @"\btoday\b")).Success) Range(today, today.AddDays(1), mt.Value);
        else if ((mt = Regex.Match(s, @"\byesterday\b")).Success) Range(today.AddDays(-1), today, mt.Value);
        else if ((mt = Regex.Match(s, @"\b(?:this|last|past)\s+week\b")).Success)
        {
            var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            if (mt.Value.StartsWith("this")) Range(monday, today.AddDays(1), mt.Value); else Range(monday.AddDays(-7), monday, mt.Value);
        }
        else if ((mt = Regex.Match(s, @"\b(?:this|last|past)\s+month\b")).Success)
        {
            var first = new DateTime(today.Year, today.Month, 1);
            if (mt.Value.StartsWith("this")) Range(first, today.AddDays(1), mt.Value); else Range(first.AddMonths(-1), first, mt.Value);
        }
        else if ((mt = Regex.Match(s, @"\b(?:this|last|past)\s+year\b")).Success)
        {
            var first = new DateTime(today.Year, 1, 1);
            if (mt.Value.StartsWith("this")) Range(first, today.AddDays(1), mt.Value); else Range(first.AddYears(-1), first, mt.Value);
        }
        else if ((mt = Regex.Match(s, @"\b(?<w>this|last)\s+(?<season>summer|winter|spring|autumn|fall)\b")).Success)
        {
            int y = today.Year - (mt.Groups["w"].Value == "last" ? 1 : 0);
            var (m0, len) = mt.Groups["season"].Value switch { "summer" => (6, 3), "winter" => (12, 3), "spring" => (3, 3), _ => (9, 3) };
            int startYear = m0 == 12 ? y - 1 : y;
            var start = new DateTime(startYear, m0, 1);
            Range(start, start.AddMonths(len), mt.Value);
        }
        else if ((mt = Regex.Match(s, @"\b(?:in\s+)?(?<m>" + string.Join("|", Months) + @"|jan|feb|mar|apr|jun|jul|aug|sep|sept|oct|nov|dec)\b(?:\s+(?<y>(?:19|20)\d{2}))?")).Success)
        {
            var key = mt.Groups["m"].Value;
            int month = Array.FindIndex(Months, x => x.StartsWith(key[..3], StringComparison.Ordinal)) + 1;
            int year = mt.Groups["y"].Success ? int.Parse(mt.Groups["y"].Value, CultureInfo.InvariantCulture) : (month > today.Month ? today.Year - 1 : today.Year);
            var start = new DateTime(year, month, 1);
            Range(start, start.AddMonths(1), mt.Value);
        }
        else if ((mt = Regex.Match(s, @"\b(?:in\s+)?(?<y>(?:19|20)\d{2})\b")).Success)
        {
            var start = new DateTime(int.Parse(mt.Groups["y"].Value, CultureInfo.InvariantCulture), 1, 1);
            Range(start, start.AddYears(1), mt.Value);
        }
        bool shots = Regex.IsMatch(rest, @"\bscreenshots?\b", O);
        var words = Regex.Split(s, @"[^\p{L}\p{N}]+").Where(w => w.Length > 1 && !Stop.Contains(w) && !w.StartsWith("screenshot")).Distinct().Take(6).ToList();
        return new PhotoQuery(words, from, to, shots);
    }

    /// <summary>The photo library for searches: (path, date) of each picture. Set by the app (Photos' own scan); null = none.</summary>
    public static Func<CancellationToken, IEnumerable<(string Path, DateTime Date)>>? PhotoSource { get; set; }

    /// <summary>"find my photos of Paris from 2023" → the part after "photos" (null when it isn't a photo search).</summary>
    public static string? PhotoSearchText(string question)
    {
        var m = PhotosRx.Match(question.Trim());
        if (!m.Success) return null;
        var rest = m.Groups["rest"].Value;
        if (Regex.IsMatch(question, @"\bscreenshots?\b", O)) rest += " screenshots";
        return rest;
    }
}

/// <summary>
/// The app actions as named tools the model can call (MCP-style): a catalog with arguments, and the parser that turns
/// a call — {"tool": "set_timer", "args": {"minutes": 10}} in an <c>```arctolite-action</c> block of an answer — into
/// a <see cref="ToolAction"/> the chat shows as a button that asks for confirmation. A call never acts by itself.
/// </summary>
public static class AppTools
{
    public sealed record ToolSpec(string Name, string Description, string Args);

    public const string BlockLanguage = "arctolite-action";

    public static readonly IReadOnlyList<ToolSpec> Catalog = new ToolSpec[]
    {
        new("add_reminder", "Add a reminder to Arctolite Reminders", "title (text), due (optional: \"2026-12-24 18:00\" or words like \"tomorrow at 6pm\"), list (optional)"),
        new("create_event", "Add an event to Arctolite Calendar", "title, start (\"2026-12-24 18:00\" or words), end (optional), all_day (optional true/false), location (optional)"),
        new("create_note", "Save a new note in Arctolite Notes", "text (Markdown), title (optional)"),
        new("set_timer", "Start a countdown timer in Arctolite Clock", "minutes or seconds (number), label (optional)"),
        new("open_app", "Open an Arctolite app", "app (notes, calendar, reminders, mail, messages, photos, music, weather, maps, clock, news, translate, reader, browser…), item (optional)"),
        new("compose_mail", "Open a new e-mail in Arctolite Mail without sending it", "to (optional), subject, body"),
        new("compose_message", "Draft a text message without sending it", "to (optional), text"),
    };

    /// <summary>The text the model gets when a question looks like a request to act in an app.</summary>
    public static string PromptText()
    {
        var sb = new StringBuilder();
        sb.Append("Arctolite can act in the user's apps, but only after the user taps Confirm. If (and only if) the user asks you to do one of these things, ")
          .Append("reply with one short sentence and then exactly one fenced block whose language is ").Append(BlockLanguage)
          .Append(", containing JSON like {\"tool\": \"set_timer\", \"args\": {\"minutes\": 10}}. Never claim it's done. Tools:\n");
        foreach (var t in Catalog) sb.Append("- ").Append(t.Name).Append(": ").Append(t.Description).Append(". Args: ").Append(t.Args).Append('\n');
        return sb.ToString();
    }

    static readonly Regex Hint = new(@"\b(?:remind|reminder|schedule|calendar|appointment|meeting|note|timer|countdown|open|launch|e-?mail|compose|draft|text|message|sms)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Might be a request to act in an app that the patterns didn't understand (the model then gets <see cref="PromptText"/>).</summary>
    public static bool MightBeRequest(string question)
    {
        var q = question.Trim();
        if (q.Length is < 6 or > 400 || q.EndsWith('?') && !Regex.IsMatch(q, @"^(?:can|could|would|will)\s+you\b", RegexOptions.IgnoreCase)) return false;
        return Hint.IsMatch(q) && Regex.IsMatch(q, @"^\s*(?:(?:hey|ok|okay)\s+)?(?:please\s+|can\s+you\s+|could\s+you\s+|would\s+you\s+|will\s+you\s+|i\s+(?:want|need)\s+(?:you\s+)?to\s+)?(?:remind|add|put|schedule|book|create|make|set|start|open|launch|write|compose|draft|send|text|message|note|jot|save|email|e-mail)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>A block's JSON (or a bare call) → the action, or null when it isn't a valid call.</summary>
    public static ToolAction? ParseBlock(string json, DateTime now)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.Trim(), new JsonDocumentOptions { MaxDepth = 8, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var name = Str(root, "tool") ?? Str(root, "name") ?? Str(root, "function");
            var args = root.TryGetProperty("args", out var a) ? a : root.TryGetProperty("arguments", out var b) ? b : root.TryGetProperty("parameters", out var c) ? c : default;
            if (args.ValueKind == JsonValueKind.String) { using var inner = JsonDocument.Parse(args.GetString()!); return name is null ? null : ParseCall(name, inner.RootElement.Clone(), now); }
            return name is null ? null : ParseCall(name, args.ValueKind == JsonValueKind.Object ? args : default, now);
        }
        catch (JsonException) { return null; }
    }

    static string? Str(JsonElement o, string key)
    {
        if (o.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in o.EnumerateObject())
            if (string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase))
                return p.Value.ValueKind switch { JsonValueKind.String => p.Value.GetString()?.Trim() is { Length: > 0 } s ? s : null, JsonValueKind.Number => p.Value.GetRawText(), JsonValueKind.True => "true", JsonValueKind.False => "false", _ => null };
        return null;
    }

    static double? Num(JsonElement o, string key) =>
        Str(o, key) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    static DateTime? When(string? s, DateTime now, out bool hasTime)
    {
        hasTime = false;
        if (s is null) return null;
        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d))
        {
            hasTime = d.TimeOfDay != TimeSpan.Zero || Regex.IsMatch(s, @"\d:\d|T\d");
            return DateTime.SpecifyKind(d, DateTimeKind.Unspecified);
        }
        var r = SuiteRequests.ParseReminder("x " + s, now);
        hasTime = r.HasTime;
        return r.Due;
    }

    /// <summary>A named call with its arguments → the action (validated), or null.</summary>
    public static ToolAction? ParseCall(string name, JsonElement args, DateTime now)
    {
        switch (name.Trim().ToLowerInvariant().Replace('-', '_'))
        {
            case "add_reminder" or "create_reminder" or "reminder":
                {
                    if (Str(args, "title") is not { } title) return null;
                    var due = When(Str(args, "due") ?? Str(args, "when") ?? Str(args, "time"), now, out var hasTime);
                    return SuiteRequests.Reminder(new ReminderPayload(Limit(title, 200), due, hasTime && due is not null, List: Str(args, "list")));
                }
            case "create_event" or "add_event" or "event":
                {
                    if (Str(args, "title") is not { } title) return null;
                    var start = When(Str(args, "start") ?? Str(args, "when"), now, out var hasTime);
                    if (start is null) return null;
                    bool allDay = Str(args, "all_day") == "true" || !hasTime;
                    var end = When(Str(args, "end"), now, out _) is { } e && e > start ? e : allDay ? start.Value.Date.AddDays(1) : start.Value.AddHours(1);
                    return SuiteRequests.Event(new EventPayload(Limit(title, 200), allDay ? start.Value.Date : start.Value, end, allDay, Str(args, "location")));
                }
            case "create_note" or "add_note" or "note":
                {
                    if ((Str(args, "text") ?? Str(args, "body")) is not { } text) return null;
                    return SuiteRequests.Note(new NotePayload(Limit(text, 100_000), Str(args, "title")));
                }
            case "set_timer" or "start_timer" or "timer":
                {
                    double secs = (Num(args, "seconds") ?? 0) + (Num(args, "minutes") ?? 0) * 60 + (Num(args, "hours") ?? 0) * 3600;
                    if (secs < 1 || secs > 86400) return null;
                    return AppRequests.Timer(new TimerPayload((int)Math.Round(secs), Str(args, "label")));
                }
            case "open_app" or "open":
                {
                    if (Str(args, "app") is not { } app || (AppRequests.AppKey(app) ?? (AppRequests.AppNames.Values.Contains(app.ToLowerInvariant()) ? app.ToLowerInvariant() : null)) is not { } key) return null;
                    return AppRequests.Open(new OpenPayload(key, Str(args, "item")));
                }
            case "compose_mail" or "compose_email" or "draft_email" or "send_email":
                return AppRequests.Mail(new MailPayload(Str(args, "to"), Str(args, "subject"), Str(args, "body") ?? Str(args, "text")));
            case "compose_message" or "draft_message" or "send_message" or "text":
                {
                    if ((Str(args, "text") ?? Str(args, "body") ?? Str(args, "message")) is not { } text) return null;
                    return AppRequests.Message(new MessagePayload(Str(args, "to"), Limit(text, 2000)));
                }
        }
        return null;
    }

    static string Limit(string s, int max) => s.Length <= max ? s : s[..max];
}
