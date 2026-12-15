using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace Arctolite.Core.Apps.Bible;

/// <summary>
/// The Verse of the Day: a deterministic rotation through a curated list of well-loved passages, so every copy of
/// the app (and the share card) shows the same verse on the same date, with no server.
/// </summary>
public static class VerseOfTheDay
{
    public static IReadOnlyList<string> List { get; } = new[]
    {
        "John 3:16", "Psalm 23:1-3", "Philippians 4:6-7", "Jeremiah 29:11", "Proverbs 3:5-6", "Isaiah 40:31", "Romans 8:28", "Joshua 1:9",
        "Matthew 11:28-30", "2 Corinthians 5:17", "Psalm 46:1", "Galatians 5:22-23", "Hebrews 11:1", "Romans 12:2", "1 Corinthians 13:4-7",
        "Philippians 4:13", "Psalm 119:105", "Isaiah 41:10", "Matthew 6:33", "John 14:6", "Romans 5:8", "Ephesians 2:8-9", "Lamentations 3:22-23",
        "Psalm 27:1", "1 John 4:19", "Micah 6:8", "Colossians 3:23", "John 16:33", "Psalm 37:4", "2 Timothy 1:7", "Romans 15:13",
        "Matthew 5:14-16", "Psalm 121:1-2", "Hebrews 12:1-2", "James 1:5", "1 Peter 5:7", "Psalm 34:8", "Zephaniah 3:17", "John 15:5",
        "Deuteronomy 31:6", "Psalm 139:14", "Isaiah 26:3", "Romans 10:9", "Matthew 22:37-39", "John 10:10", "Proverbs 16:3", "Psalm 51:10",
        "2 Corinthians 12:9", "Ephesians 3:20-21", "Psalm 91:1-2", "Galatians 2:20", "John 13:34-35", "Hebrews 13:5", "1 Thessalonians 5:16-18",
        "Psalm 16:11", "Isaiah 43:2", "Romans 8:38-39", "Matthew 28:19-20", "Psalm 103:2-5", "Colossians 3:12-14", "James 1:2-4", "1 John 1:9",
        "Psalm 19:14", "Proverbs 18:10", "Isaiah 53:5", "Ephesians 4:32", "John 1:1", "Psalm 28:7", "2 Chronicles 7:14", "Matthew 7:7",
        "Romans 12:12", "Psalm 62:1-2", "Hebrews 4:16", "1 Corinthians 10:13", "Psalm 145:18", "Nahum 1:7", "Philippians 1:6", "John 11:25-26",
        "Psalm 4:8", "Isaiah 55:8-9", "Ecclesiastes 3:1", "Psalm 118:24", "Matthew 5:3-10", "1 Corinthians 16:14", "Psalm 32:8", "Romans 6:23",
        "Ephesians 6:10-11", "Psalm 73:26", "Isaiah 30:15", "2 Peter 3:9", "Psalm 90:12", "Proverbs 4:23", "John 8:12", "Psalm 147:3",
        "Hebrews 10:23", "1 Peter 2:9", "Psalm 56:3-4", "Revelation 21:4", "Psalm 100:4-5", "Joshua 24:15", "Romans 8:1", "Matthew 6:34",
        "Isaiah 9:6", "Luke 2:10-11", "John 14:27", "Psalm 31:24", "Exodus 14:14", "Ruth 1:16", "Psalm 8:3-4", "Habakkuk 3:17-18",
        "Mark 10:27", "Luke 6:31", "Acts 1:8", "Colossians 3:15", "Titus 3:5", "1 John 3:1", "Psalm 130:5", "Genesis 1:1",
    };

    /// <summary>The verse for a date: the list in order, one a day, round and round.</summary>
    public static BibleReference For(DateOnly date)
    {
        int i = (int)((uint)date.DayNumber % (uint)List.Count);
        return BibleReference.Parse(List[i])!;
    }
}

/// <summary>A day's reading in a plan: one or more chapter ranges.</summary>
public sealed record PlanDay(int Day, IReadOnlyList<BibleReference> Readings)
{
    public string Title => string.Join(", ", Readings.Select(r => r.ToString()));
}

public sealed record ReadingPlan(string Id, string Name, string Description, IReadOnlyList<PlanDay> Days)
{
    public int Length => Days.Count;
}

/// <summary>The built-in reading plans.</summary>
public static class ReadingPlans
{
    public static ReadingPlan WholeBible { get; } = new("bible-year", "The Bible in a Year",
        "Genesis to Revelation in 365 days: about 85 verses (3–4 chapters) a day, split by length so each day takes a similar time.",
        Balanced(BibleBooks.All, 365));

    public static ReadingPlan NewTestament90 { get; } = new("nt-90", "New Testament in 90 Days",
        "Matthew to Revelation in three months: about three chapters a day, balanced by length.",
        Balanced(BibleBooks.NewTestament, 90));

    public static ReadingPlan PsalmsProverbs { get; } = new("ps-prov-31", "Psalms & Proverbs in 31 Days",
        "Five psalms and one chapter of Proverbs a day: on day n, Psalms n, n+30, n+60, n+90, n+120 and Proverbs n (the 31st: Proverbs 31). Read it every month.",
        PsalmsAndProverbs());

    public static IReadOnlyList<ReadingPlan> All { get; } = new[] { WholeBible, NewTestament90, PsalmsProverbs };

    public static ReadingPlan? Get(string id) => All.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// Splits books into <paramref name="days"/> days of whole chapters with about the same number of verses each:
    /// day i ends at the chapter where the running total first reaches i/days of all verses (every day gets at least
    /// one chapter). Consecutive chapters of one book are joined ("Genesis 1–3").
    /// </summary>
    public static List<PlanDay> Balanced(IEnumerable<BibleBook> books, int days)
    {
        var chapters = books.SelectMany(b => Enumerable.Range(1, b.Chapters).Select(c => (Book: b.Number, Chapter: c, Verses: b.Verses(c)))).ToList();
        if (chapters.Count < days) throw new ArgumentException("More days than chapters", nameof(days));
        long total = chapters.Sum(c => c.Verses);
        var result = new List<PlanDay>(days);
        int next = 0;
        long running = 0;
        for (int d = 1; d <= days; d++)
        {
            long target = total * d / days;
            int remainingDays = days - d;
            var today = new List<(int Book, int Chapter)>();
            // At least one chapter, and leave at least one for each remaining day.
            do
            {
                today.Add((chapters[next].Book, chapters[next].Chapter));
                running += chapters[next].Verses;
                next++;
            }
            while (next < chapters.Count - remainingDays && running + chapters[next].Verses / 2 <= target);
            if (d == days)
                while (next < chapters.Count) { today.Add((chapters[next].Book, chapters[next].Chapter)); next++; }
            result.Add(new PlanDay(d, Join(today)));
        }
        return result;
    }

    static List<BibleReference> Join(List<(int Book, int Chapter)> chapters)
    {
        var list = new List<BibleReference>();
        foreach (var g in chapters.GroupBy(c => c.Book))
        {
            var cs = g.Select(c => c.Chapter).ToList();
            int start = cs[0], prev = cs[0];
            foreach (var c in cs.Skip(1))
            {
                if (c == prev + 1) { prev = c; continue; }
                list.Add(new BibleReference(g.Key, start, null, prev == start ? null : prev));
                start = prev = c;
            }
            list.Add(new BibleReference(g.Key, start, null, prev == start ? null : prev));
        }
        return list;
    }

    static List<PlanDay> PsalmsAndProverbs()
    {
        var days = new List<PlanDay>();
        for (int d = 1; d <= 31; d++)
        {
            var r = new List<BibleReference>();
            // Days 1–30 cover the 150 psalms; the 31st is Proverbs 31 on its own.
            if (d <= 30) for (int p = d; p <= 150; p += 30) r.Add(new BibleReference(19, p));
            r.Add(new BibleReference(20, d));
            days.Add(new PlanDay(d, r));
        }
        return days;
    }
}

/// <summary>Where someone is in a plan they started.</summary>
public sealed class PlanProgress
{
    public string PlanId { get; set; } = "";
    public DateOnly Start { get; set; }
    /// <summary>Days (1-based) marked as read.</summary>
    public List<int> Done { get; set; } = new();
    /// <summary>A daily reminder at this local time (null: none).</summary>
    public TimeOnly? Reminder { get; set; }

    /// <summary>The plan day that's scheduled for <paramref name="today"/> (1… length; past the end stays at the end).</summary>
    public int ScheduledDay(DateOnly today, int length) => Math.Clamp(today.DayNumber - Start.DayNumber + 1, 1, length);

    /// <summary>The first unread day (or the last day when all are read).</summary>
    public int NextDay(int length) => Enumerable.Range(1, length).FirstOrDefault(d => !Done.Contains(d)) is var d && d > 0 ? d : length;

    /// <summary>How many scheduled days up to today are still unread.</summary>
    public int Behind(DateOnly today, int length) => Enumerable.Range(1, ScheduledDay(today, length) - 1).Count(d => !Done.Contains(d));

    public double Fraction(int length) => length == 0 ? 0 : Done.Distinct().Count(d => d >= 1 && d <= length) / (double)length;

    public bool Finished(int length) => Fraction(length) >= 1;

    /// <summary>Ticks a day on or off.</summary>
    public void Toggle(int day)
    {
        if (!Done.Remove(day)) { Done.Add(day); Done.Sort(); }
    }

    /// <summary>The local times of the next reminders (one a day, starting today if it's still ahead) while the plan runs.</summary>
    public IEnumerable<(DateTime Local, int Day)> Reminders(DateTime nowLocal, int length, int count)
    {
        if (Reminder is not { } time) yield break;
        var date = DateOnly.FromDateTime(nowLocal);
        int made = 0;
        for (int i = 0; i < count + 1 && made < count; i++, date = date.AddDays(1))
        {
            var at = date.ToDateTime(time);
            if (at <= nowLocal) continue;
            int day = date.DayNumber - Start.DayNumber + 1;
            if (day > length) yield break;
            if (day < 1) continue;
            made++;
            yield return (at, day);
        }
    }
}

/// <summary>A highlight colour on a verse.</summary>
public sealed class Highlight
{
    public int Book { get; set; }
    public int Chapter { get; set; }
    public int Verse { get; set; }
    /// <summary>"#RRGGBB".</summary>
    public string Color { get; set; } = "#FFD60A";
    public DateTime Created { get; set; } = DateTime.Now;
    [JsonIgnore] public BibleReference Reference => new(Book, Chapter, Verse);
}

/// <summary>A note on one verse or a range in a chapter.</summary>
public sealed class VerseNote
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public int Book { get; set; }
    public int Chapter { get; set; }
    public int Verse { get; set; }
    public int? EndVerse { get; set; }
    public string Text { get; set; } = "";
    /// <summary>The verse's words when the note was made (and in which translation), for the export.</summary>
    public string Quote { get; set; } = "";
    public string Translation { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Updated { get; set; } = DateTime.Now;
    [JsonIgnore] public BibleReference Reference => new(Book, Chapter, Verse, null, EndVerse is { } e && e != Verse ? e : null);
}

public sealed class Bookmark
{
    public int Book { get; set; }
    public int Chapter { get; set; }
    public int Verse { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    [JsonIgnore] public BibleReference Reference => new(Book, Chapter, Verse);
}

/// <summary>Everything a reader makes in Arctolite Bible (library.json): highlights, notes, bookmarks, plans.</summary>
public sealed class BibleLibrary
{
    public List<Highlight> Highlights { get; set; } = new();
    public List<VerseNote> Notes { get; set; } = new();
    public List<Bookmark> Bookmarks { get; set; } = new();
    public List<PlanProgress> Plans { get; set; } = new();

    public Highlight? HighlightOf(int book, int chapter, int verse) => Highlights.FirstOrDefault(h => h.Book == book && h.Chapter == chapter && h.Verse == verse);

    /// <summary>Colours verses (null colour: removes their highlight).</summary>
    public void SetHighlight(IEnumerable<(int Book, int Chapter, int Verse)> verses, string? color)
    {
        foreach (var (b, c, v) in verses)
        {
            Highlights.RemoveAll(h => h.Book == b && h.Chapter == c && h.Verse == v);
            if (color is not null) Highlights.Add(new Highlight { Book = b, Chapter = c, Verse = v, Color = color });
        }
    }

    public bool IsBookmarked(int book, int chapter, int verse) => Bookmarks.Any(x => x.Book == book && x.Chapter == chapter && x.Verse == verse);

    /// <summary>Adds the bookmark, or removes it when it's there. True when it's now bookmarked.</summary>
    public bool ToggleBookmark(int book, int chapter, int verse)
    {
        if (Bookmarks.RemoveAll(x => x.Book == book && x.Chapter == chapter && x.Verse == verse) > 0) return false;
        Bookmarks.Add(new Bookmark { Book = book, Chapter = chapter, Verse = verse });
        return true;
    }

    public IEnumerable<VerseNote> NotesFor(int book, int chapter) => Notes.Where(n => n.Book == book && n.Chapter == chapter);

    public PlanProgress? Plan(string id) => Plans.FirstOrDefault(p => p.PlanId == id);

    /// <summary>The notes as Markdown, in Bible order: a heading per book, each note under its reference with the quoted verse.</summary>
    public string NotesMarkdown(DateTime? exported = null)
    {
        var sb = new StringBuilder("# Bible notes\n\n");
        sb.Append("Exported from Arctolite Bible on ").Append((exported ?? DateTime.Now).ToString("d MMMM yyyy", CultureInfo.InvariantCulture)).Append(".\n");
        foreach (var book in Notes.OrderBy(n => BibleText.Id(n.Book, n.Chapter, n.Verse)).ThenBy(n => n.Created).GroupBy(n => n.Book))
        {
            sb.Append("\n## ").Append(BibleBooks.Get(book.Key).Name).Append('\n');
            foreach (var n in book)
            {
                sb.Append("\n### ").Append(n.Reference);
                if (n.Translation.Length > 0) sb.Append(" (").Append(n.Translation.ToUpperInvariant()).Append(')');
                sb.Append('\n');
                if (n.Quote.Length > 0) sb.Append('\n').Append(string.Join("\n", n.Quote.Replace("\r\n", "\n").Split('\n').Select(l => "> " + l))).Append('\n');
                if (n.Text.Trim().Length > 0) sb.Append('\n').Append(n.Text.Trim().Replace("\r\n", "\n")).Append('\n');
                sb.Append("\n*").Append(n.Updated.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture)).Append("*\n");
            }
        }
        if (Notes.Count == 0) sb.Append("\nNo notes yet.\n");
        return sb.ToString();
    }

    /// <summary>Plain text for copying or sharing verses: the words, then "— John 3:16 (KJV)".</summary>
    public static string CopyText(IReadOnlyList<Verse> verses, string translation, bool numbers)
    {
        if (verses.Count == 0) return "";
        var text = string.Join(" ", verses.Select(v => (numbers && verses.Count > 1 ? v.Number + " " : "") + v.Text));
        var first = verses[0];
        var last = verses[^1];
        var r = first.Chapter == last.Chapter
            ? new BibleReference(first.Book, first.Chapter, first.Number, null, last.Number != first.Number ? last.Number : null)
            : new BibleReference(first.Book, first.Chapter, first.Number, last.Chapter, last.Number);
        return $"{text}\n— {r} ({translation})";
    }
}
