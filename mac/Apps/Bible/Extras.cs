using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Arctolite.Core.Apps.Bible;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Bible;

/// <summary>A verse (or a few) to know by heart: how far along it is and when it should come up again.</summary>
public sealed class MemoryVerse
{
    public int Book { get; set; } public int Chapter { get; set; } public int Verse { get; set; } public int? EndVerse { get; set; }
    /// <summary>Times in a row that it was known; decides how long until it comes up again.</summary>
    public int Known { get; set; }
    public DateOnly Due { get; set; } = DateOnly.FromDateTime(DateTime.Now); public DateTime Added { get; set; } = DateTime.Now;
    [System.Text.Json.Serialization.JsonIgnore] public BibleReference Reference => new(Book, Chapter, Verse, null, EndVerse is { } e && e != Verse ? e : null);
    static readonly int[] Days = [1, 3, 7, 14, 30, 60, 120];
    public void Answer(bool knew, DateOnly today) { Known = knew ? Known + 1 : 0; Due = today.AddDays(knew ? Days[Math.Min(Known, Days.Length) - 1] : 1); }
}

public sealed class Prayer { public string Text { get; set; } = ""; public DateTime Added { get; set; } = DateTime.Now; public DateTime? Answered { get; set; } }

/// <summary>A plan the reader made: its passages, read in order over a number of days.</summary>
public sealed class OwnPlan { public string Id { get; set; } = "own-" + Guid.NewGuid().ToString("N")[..8]; public string Name { get; set; } = ""; public string Passages { get; set; } = ""; public int Days { get; set; } = 30; }

/// <summary>What this Mac's app keeps besides the library it shares with Arctolite on Windows (extras.json).</summary>
public sealed class BibleExtras
{
    public List<OwnPlan> Plans { get; set; } = new(); public List<MemoryVerse> Memory { get; set; } = new(); public List<Prayer> Prayers { get; set; } = new();
    /// <summary>The days something was read on, for "5 days in a row".</summary>
    public List<DateOnly> Days { get; set; } = new();
    /// <summary>Days in a row up to today (yesterday counts while today isn't read yet).</summary>
    public int InARow(DateOnly today) { var d = Days.ToHashSet(); int n = 0; var at = d.Contains(today) ? today : today.AddDays(-1); while (d.Contains(at)) { n++; at = at.AddDays(-1); } return n; }
}

/// <summary>All plans: the ones shared with Windows, more of the Bible, plans on a topic, and the reader's own.</summary>
static class BiblePlans
{
    static BibleReference R(string s) => BibleReference.Parse(s) ?? throw new FormatException("Not a passage: " + s);
    static ReadingPlan Topic(string id, string name, string about, params string[] days) => new(id, name, about, days.Select((d, i) => new PlanDay(i + 1, d.Split(';').Select(x => R(x.Trim())).ToList())).ToList());
    static IEnumerable<BibleBook> Books(int a, int b) => BibleBooks.All.Where(x => x.Number >= a && x.Number <= b);

    static readonly Lazy<IReadOnlyList<ReadingPlan>> More = new(() =>
    [
        new("both-year", "Old and New Together in a Year", "Every day a part of the Old Testament and a part of the New Testament or the Psalms and Proverbs, so there's always some of each.", Side(ReadingPlans.Balanced(Books(1, 39).Where(b => b.Number is not (19 or 20)), 365), ReadingPlans.Balanced(Books(40, 66).Concat(Books(19, 20)), 365))),
        new("bible-2-years", "The Bible in Two Years", "Genesis to Revelation at half the pace: one or two chapters a day.", ReadingPlans.Balanced(BibleBooks.All, 730)),
        new("gospels-40", "The Four Gospels in 40 Days", "Matthew, Mark, Luke and John: about two chapters a day.", ReadingPlans.Balanced(Books(40, 43), 40)),
        new("acts-letters-60", "Acts and the Letters in 60 Days", "The first churches and what was written to them, Acts to Jude.", ReadingPlans.Balanced(Books(44, 65), 60)),
        new("torah-60", "The Five Books of Moses in 60 Days", "Genesis to Deuteronomy, three or so chapters a day.", ReadingPlans.Balanced(Books(1, 5), 60)),
        new("prophets-75", "The Prophets in 75 Days", "Isaiah to Malachi.", ReadingPlans.Balanced(Books(23, 39), 75)),
        new("psalms-150", "A Psalm a Day", "One psalm each day for 150 days.", ReadingPlans.Balanced(Books(19, 19), 150)),
        new("proverbs-31", "Proverbs in a Month", "One chapter for each day of the month.", ReadingPlans.Balanced(Books(20, 20), 31)),
    ]);

    static readonly Lazy<IReadOnlyList<ReadingPlan>> Topical = new(() =>
    [
        Topic("on-peace", "Peace When You Worry", "Seven days for anxious times.", "Matthew 6:25-34", "Philippians 4:4-9", "Psalm 23", "John 14:25-27; Isaiah 26:3-4", "1 Peter 5:6-11", "Psalm 46", "Psalm 121; Romans 8:31-39"),
        Topic("on-hope", "Hope", "Seven days on hope in hard times.", "Romans 5:1-11", "Lamentations 3:19-33", "Psalm 42", "Isaiah 40:27-31", "Romans 8:18-30", "1 Peter 1:3-9", "Revelation 21:1-7"),
        Topic("on-love", "Love", "Seven days on loving God and one another.", "1 Corinthians 13", "1 John 4:7-21", "John 15:9-17", "Matthew 22:34-40", "Luke 10:25-37", "Romans 12:9-21", "Ephesians 3:14-21"),
        Topic("on-forgiveness", "Forgiveness", "Six days on being forgiven and forgiving.", "Psalm 51", "Luke 15:11-32", "Matthew 18:21-35", "Psalm 103:1-14", "Colossians 3:12-17; Ephesians 4:31-32", "1 John 1:5-10"),
        Topic("on-grief", "Comfort in Grief", "Seven days for those who mourn.", "Psalm 34:15-22", "John 11:17-44", "2 Corinthians 1:3-7", "Psalm 116", "1 Thessalonians 4:13-18", "John 14:1-7", "Revelation 21:1-5; Psalm 147:1-6"),
        Topic("on-prayer", "Learning to Pray", "Seven days with prayers of the Bible.", "Matthew 6:5-15", "Luke 11:1-13", "Psalm 5", "1 Samuel 2:1-10", "Daniel 9:4-19", "John 17", "Ephesians 1:15-23; Philippians 1:3-11"),
        Topic("on-wisdom", "Wisdom for Every Day", "Seven days of good sense.", "Proverbs 3:1-26", "James 1:1-18", "Proverbs 15:1-18", "James 3", "Ecclesiastes 3:1-15", "Proverbs 27:1-12", "Matthew 7:1-12; Matthew 7:24-29"),
        Topic("on-courage", "Courage", "Six days for when you're afraid.", "Joshua 1:1-9", "1 Samuel 17:32-50", "Psalm 27", "Daniel 3:8-30", "Isaiah 41:8-14", "Matthew 14:22-33; 2 Timothy 1:6-10"),
        Topic("on-thanks", "Thankfulness", "Five days of thanks.", "Psalm 100; Psalm 136:1-9", "Luke 17:11-19", "Psalm 103", "1 Thessalonians 5:12-24", "Psalm 145"),
        Topic("on-faith", "Faith", "Seven days on trusting God.", "Hebrews 11:1-16", "Hebrews 11:17-40", "Genesis 15:1-6; Romans 4:18-25", "Mark 9:14-29", "Ephesians 2:1-10", "James 2:14-26", "Hebrews 12:1-13"),
        Topic("easter-week", "Easter Week", "Eight days from Palm Sunday to Easter Day. Start it on Palm Sunday.", "Matthew 21:1-11; Luke 19:28-44", "Mark 11:12-19", "Matthew 22:15-46", "Matthew 26:1-16", "John 13:1-17; Luke 22:7-38", "John 18; John 19:1-37", "Matthew 27:57-66", "John 20:1-18; Luke 24:13-35"),
        Topic("advent-24", "Luke Before Christmas", "The 24 chapters of Luke, one a day from the 1st of December: the whole story by Christmas Eve.", [.. Enumerable.Range(1, 24).Select(c => "Luke " + c)]),
    ]);

    /// <summary>Two plans of the same length read side by side.</summary>
    static List<PlanDay> Side(List<PlanDay> a, List<PlanDay> b) => a.Zip(b, (x, y) => new PlanDay(x.Day, [.. x.Readings, .. y.Readings])).ToList();

    public static IReadOnlyList<ReadingPlan> Whole => [.. ReadingPlans.All, .. More.Value]; public static IReadOnlyList<ReadingPlan> Topics => Topical.Value;
    static readonly Dictionary<string, (string Key, ReadingPlan? Plan)> Made = new();
    public static ReadingPlan? Of(OwnPlan p)
    {
        var key = $"{p.Name}|{p.Passages}|{p.Days}"; if (Made.TryGetValue(p.Id, out var m) && m.Key == key) return m.Plan;
        ReadingPlan? plan = Chapters(p.Passages, out _) is { Count: > 0 } c ? new(p.Id, p.Name, $"Your own plan: {p.Passages}, in {p.Days} day{(p.Days == 1 ? "" : "s")}.", Split(c, Math.Clamp(p.Days, 1, c.Count))) : null; Made[p.Id] = (key, plan); return plan;
    }
    public static IEnumerable<ReadingPlan> Own => BibleApp.Extras.Plans.Select(Of).OfType<ReadingPlan>();
    public static ReadingPlan? Get(string id) => ReadingPlans.Get(id) ?? More.Value.FirstOrDefault(p => p.Id == id) ?? Topical.Value.FirstOrDefault(p => p.Id == id) ?? (BibleApp.Extras.Plans.FirstOrDefault(p => p.Id == id) is { } own ? Of(own) : null);

    /// <summary>"Genesis, Psalms 1-50, John - Acts" as chapters in that order. <paramref name="wrong"/> is the first part that isn't a passage.</summary>
    public static List<(int Book, int Chapter)> Chapters(string text, out string? wrong)
    {
        var list = new List<(int, int)>(); wrong = null; void Add(int b, int from, int to) { for (int c = from; c <= to; c++) if (!list.Contains((b, c))) list.Add((b, c)); }
        foreach (var raw in text.Split([',', ';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.Replace('–', '-').Replace('—', '-'); if (BibleReference.FindBook(part) is { } whole) { Add(whole.Number, 1, whole.Chapters); continue; }
            var ends = part.Split('-', 2, StringSplitOptions.TrimEntries); if (ends.Length == 2 && BibleReference.FindBook(ends[0]) is { } a && BibleReference.FindBook(ends[1]) is { } z && z.Number >= a.Number) { foreach (var b in BibleBooks.All.Where(b => b.Number >= a.Number && b.Number <= z.Number)) Add(b.Number, 1, b.Chapters); continue; }
            if (BibleReference.Parse(part) is { } r) Add(r.Book, r.Chapter, r.LastChapter); else { wrong ??= raw; }
        }
        return list;
    }

    /// <summary>Whole chapters over a number of days, about as many verses each day.</summary>
    internal static List<PlanDay> Split(List<(int Book, int Chapter)> chapters, int days)
    {
        long total = chapters.Sum(c => (long)BibleBooks.Get(c.Book).Verses(c.Chapter)), sum = 0; var all = new List<PlanDay>(); int at = 0;
        for (int d = 1; d <= days; d++)
        {
            var today = new List<BibleReference>();
            do { var (b, c) = chapters[at++]; int v = BibleBooks.Get(b).Verses(c); sum += v; if (today.Count > 0 && today[^1] is var last && last.Book == b && last.LastChapter == c - 1) today[^1] = new(b, last.Chapter, null, c); else today.Add(new(b, c)); }
            while (at < chapters.Count - (days - d) && (d == days || sum + BibleBooks.Get(chapters[at].Book).Verses(chapters[at].Chapter) / 2 <= total * d / days)); all.Add(new(d, today));
        }
        return all;
    }
}

/// <summary>Hiding words of a verse while it's being learnt.</summary>
static class ByHeart
{
    /// <summary>0: everything shows; 1 and 2: a third, then two thirds of the words are gaps; 3: first letters only; 4: only gaps.</summary>
    public static string Hide(string text, int step)
    {
        if (step <= 0) return text; var sb = new StringBuilder(); int i = 0, n = 0;
        while (i < text.Length)
        {
            if (!char.IsLetterOrDigit(text[i])) { sb.Append(text[i++]); continue; } int s = i; while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '\'' or '’' && i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1]))) i++;
            var w = text[s..i]; bool gap = step switch { 1 => n % 3 == 1, 2 => n % 3 != 0, _ => true }; n++; sb.Append(!gap ? w : step == 3 ? w[..1] + new string('_', w.Length - 1) : new string('_', w.Length));
        }
        return sb.ToString();
    }
}
