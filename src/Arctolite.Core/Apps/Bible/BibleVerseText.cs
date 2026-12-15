using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Arctolite.Core.Apps.Bible;

// NO UI here: compiled into the tests.

/// <summary>
/// Cleans verse text: the verse number (or "chapter:verse" label, or the chapter's drop-cap number at verse 1) left at
/// the start of a verse by an EPUB whose markup the importer didn't recognise as a number ("35Again, the next day…",
/// "35 35Again…", "1In the beginning…", "3 1There was a man…"), and the note markers read-aloud must not speak.
/// Only a leading number that IS the verse's number (or its chapter's, at verse 1) is removed, so numbers that belong
/// to the text ("12 tribes" in verse 5, "5,000 men", "1st") stay.
/// </summary>
public static class BibleVerseText
{
    /// <summary>The meta key (and version) set on an imported translation once its stored text has been cleaned.</summary>
    public const string CleanKey = "text-clean";
    public const string CleanVersion = "1";
    /// <summary>The meta key (and version) set once red-letter ranges broken by supplied words have been joined.</summary>
    public const string RedKey = "red-merge";
    public const string RedVersion = "1";

    static readonly HashSet<string> SpeechWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "said", "says", "saying", "say", "answered", "answering", "asked", "replied", "spoke", "cried", "told", "tells", "jesus", "he",
    };

    /// <summary>
    /// Joins the red-letter ranges ("start:length,…") of a verse where the words of Jesus are broken only by a gap that
    /// still belongs to the quotation: spaces; supplied words the EPUB set in italics outside the red span
    /// (<paramref name="italic"/>, when known); or, with nothing else to go on (an already-imported Bible), at most
    /// two short plain words with no punctuation, no quotation marks and no "said"/"He" (NKJV John 2:8: "Draw
    /// <i>some</i> out now, and take <i>it</i> to the master of the feast.").
    /// </summary>
    public static string MergeRed(string text, string red, Func<int, bool>? italic = null)
    {
        if (string.IsNullOrEmpty(red) || string.IsNullOrEmpty(text)) return red ?? "";
        var ranges = BibleText.ParseRed(red).OrderBy(r => r.Start).ToList();
        if (ranges.Count < 2) return red;
        var merged = new List<(int Start, int Length)> { ranges[0] };
        for (int k = 1; k < ranges.Count; k++)
        {
            var (s0, l0) = merged[^1];
            int end = s0 + l0;
            var (s1, l1) = ranges[k];
            if (s1 <= end || JoinGap(text, end, s1, italic)) merged[^1] = (s0, Math.Max(end, s1 + l1) - s0);
            else merged.Add((s1, l1));
        }
        return merged.Count == ranges.Count && merged.SequenceEqual(ranges) ? red : string.Join(",", merged.Select(x => x.Start + ":" + x.Length));
    }

    static bool JoinGap(string text, int from, int to, Func<int, bool>? italic)
    {
        if (from <= 0 || to >= text.Length || to <= from) return false;
        var gap = text[from..to];
        if (gap.Trim().Length == 0) return true;
        // Only words: punctuation or a quotation mark in the gap means the quotation ended ("… feast,” He said, “…").
        if (!gap.All(c => char.IsLetter(c) || c == ' ' || c is '’' or '\'' or '-')) return false;
        var words = gap.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        char before = text[from - 1], after = text[to];
        bool closed = before is '"' or '”' or '’' or '\'' || after is '"' or '“' or '‘';
        // Every letter of the gap set in italics: supplied words inside the words of Jesus.
        if (italic is not null && words.Length <= 4 && !closed)
        {
            bool all = true;
            for (int i = from; i < to && all; i++) if (!char.IsWhiteSpace(text[i]) && !italic(i)) all = false;
            if (all) return true;
        }
        if (closed || before is '.' or '!' or '?' or ';' or ':' or ',' or ')' or ']' or '—' or '–') return false;
        if (words.Any(w => SpeechWords.Contains(w.Trim('’', '\'')))) return false;
        return words.Length <= 2 && words.All(w => w.Length <= 6) && gap.StartsWith(' ') && gap.EndsWith(' ');
    }

    public static string StripLeadingNumber(string text, int chapter, int verse) => StripLeadingNumber(text, chapter, verse, out _);

    /// <param name="removed">How many characters were taken off the start (to move red-letter ranges).</param>
    public static string StripLeadingNumber(string text, int chapter, int verse, out int removed)
    {
        removed = 0;
        if (string.IsNullOrEmpty(text) || verse <= 0) return text ?? "";
        int pos = 0;
        bool verseSeen = false, chapterSeen = false;
        for (int guard = 0; guard < 4; guard++)
        {
            int end = Marker(text, pos, chapter, verse, ref verseSeen, ref chapterSeen);
            if (end < 0) break;
            pos = end;
        }
        if (pos == 0) return text;
        while (pos < text.Length && (char.IsWhiteSpace(text[pos]) || text[pos] == ' ')) pos++;
        if (pos >= text.Length) return text; // nothing but the number: leave it be
        removed = pos;
        return text[pos..];
    }

    /// <summary>The end of a verse-number marker at <paramref name="pos"/> (after leading spaces), or -1.</summary>
    static int Marker(string s, int pos, int chapter, int verse, ref bool verseSeen, ref bool chapterSeen)
    {
        int n = s.Length, i = pos;
        while (i < n && (char.IsWhiteSpace(s[i]) || s[i] == ' ')) i++;
        bool bracket = i < n && s[i] is '(' or '[';
        if (bracket) i++;
        int a = Digits(s, ref i, out int first);
        if (a == 0) return -1;
        int value = first;
        bool chapterVerse = false;
        // "1:35" / "1.35"
        if (i + 1 < n && s[i] is ':' or '.' && char.IsAsciiDigit(s[i + 1]))
        {
            int j = i + 1;
            if (Digits(s, ref j, out int second) == 0) return -1;
            if (first != chapter || second != verse) return -1; // a reference to somewhere else, or a decimal
            i = j;
            chapterVerse = true;
        }
        // "35-36": a verse range
        if (i + 1 < n && s[i] is '-' or '–' or '—' && char.IsAsciiDigit(s[i + 1]))
        {
            int j = i + 1;
            if (Digits(s, ref j, out int last) > 0 && last > (chapterVerse ? verse : value)) i = j;
        }
        if (bracket)
        {
            if (i < n && s[i] is ')' or ']') i++;
            else return -1;
        }
        // "35." before a space
        if (i + 1 < n && s[i] == '.' && char.IsWhiteSpace(s[i + 1])) i++;
        if (i >= n) return -1;
        char next = s[i];
        if (char.IsAsciiDigit(next) || next is '%' or '/') return -1;
        if (next is ',' or '.' or ':' && i + 1 < n && char.IsAsciiDigit(s[i + 1])) return -1; // "5,000", "1.5"
        if (char.IsLetter(next) && Ordinal(s, i)) return -1; // "1st", "2nd"

        if (chapterVerse) { verseSeen = true; return i; }
        if (value == verse) { verseSeen = true; return i; } // twice ("35 35Again") is the number and its copy
        if (verse == 1 && value == chapter && !chapterSeen) { chapterSeen = true; return i; }
        return -1;
    }

    static int Digits(string s, ref int i, out int value)
    {
        value = 0;
        int start = i;
        while (i < s.Length && char.IsAsciiDigit(s[i]) && i - start < 4) { value = value * 10 + (s[i] - '0'); i++; }
        int count = i - start;
        if (count > 3 || i < s.Length && char.IsAsciiDigit(s[i])) { i = start; return 0; } // a long number is never a verse number
        return count;
    }

    static bool Ordinal(string s, int i)
    {
        if (i + 2 > s.Length) return false;
        var two = s.Substring(i, 2).ToLowerInvariant();
        return two is "st" or "nd" or "rd" or "th" && (i + 2 == s.Length || !char.IsLetter(s[i + 2]));
    }

    static readonly Regex NoteMarks = new(@"\[(?:[a-z]{1,2}|\d{1,3}|[*†‡§])\]|[*†‡§¶]+|[¹²³⁰-₟ᴬ-ᵪ]+", RegexOptions.CultureInvariant);
    static readonly Regex GluedNumber = new(@"(?<=^|[\s.;:!?,""“”‘’)\]])\d{1,3}(?=\p{Lu}\p{Ll})", RegexOptions.CultureInvariant);

    /// <summary>
    /// The text to read aloud for a verse: no verse number at the start, no verse numbers glued to a word inside it
    /// ("…said.36And"), and no note markers ("[a]", "*", "†", superscript letters and digits).
    /// </summary>
    public static string ForSpeech(string text, int chapter, int verse)
    {
        var s = StripLeadingNumber(text ?? "", chapter, verse);
        s = NoteMarks.Replace(s, "");
        s = GluedNumber.Replace(s, " ");
        return HtmlLite.Collapse(s).Trim();
    }

    /// <summary>Moves red-letter ranges ("start:length,…") left by <paramref name="removed"/> characters.</summary>
    public static string ShiftRed(string red, int removed)
    {
        if (removed <= 0 || string.IsNullOrEmpty(red)) return red ?? "";
        var parts = new List<string>();
        foreach (var r in BibleText.ParseRed(red))
        {
            int start = r.Start - removed, end = r.Start + r.Length - removed;
            if (end <= 0) continue;
            if (start < 0) start = 0;
            parts.Add(start + ":" + (end - start));
        }
        return string.Join(",", parts);
    }

    /// <summary>
    /// Cleans the stored text of a translation imported before the importer removed verse numbers (once: the file is
    /// marked with <see cref="CleanKey"/>). The EPUB itself isn't kept, so the same rule as a new import is applied to
    /// each stored verse. Returns how many verses changed (0 when already clean or not an imported file).
    /// </summary>
    public static int RepairImportedFile(string path)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        db.Open();
        string? Meta(string key)
        {
            using var c = db.CreateCommand();
            c.CommandText = "SELECT value FROM meta WHERE key = $k";
            c.Parameters.AddWithValue("$k", key);
            return c.ExecuteScalar() as string;
        }
        bool clean = Meta(CleanKey) == CleanVersion, redDone = Meta(RedKey) == RedVersion;
        if (Meta("imported-epub") != "1" || clean && redDone) return 0;
        var changes = new List<(long Id, string Text, string Red)>();
        bool textChanged = false;
        using (var c = db.CreateCommand())
        {
            c.CommandText = "SELECT id, chapter, verse, text, red FROM verses";
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                var text = r.GetString(3);
                var red = r.GetString(4);
                int removed = 0;
                var fixedText = clean ? text : StripLeadingNumber(text, r.GetInt32(1), r.GetInt32(2), out removed);
                var fixedRed = removed > 0 ? ShiftRed(red, removed) : red;
                // The EPUB isn't kept: red ranges broken by supplied words are joined from the text alone.
                if (!redDone) fixedRed = MergeRed(fixedText, fixedRed);
                if (removed > 0) textChanged = true;
                if (removed > 0 || fixedRed != red) changes.Add((r.GetInt64(0), fixedText, fixedRed));
            }
        }
        using (var tx = db.BeginTransaction())
        {
            using var u = db.CreateCommand();
            u.Transaction = tx;
            u.CommandText = "UPDATE verses SET text = $t, red = $r WHERE id = $id";
            var pt = u.Parameters.Add("$t", SqliteType.Text);
            var pr = u.Parameters.Add("$r", SqliteType.Text);
            var pid = u.Parameters.Add("$id", SqliteType.Integer);
            foreach (var (id, text, red) in changes)
            {
                pt.Value = text; pr.Value = red; pid.Value = id;
                u.ExecuteNonQuery();
            }
            using var m = db.CreateCommand();
            m.Transaction = tx;
            m.CommandText = "INSERT OR REPLACE INTO meta(key, value) VALUES ($k, $v)";
            var pk = m.Parameters.Add("$k", SqliteType.Text);
            var pv = m.Parameters.Add("$v", SqliteType.Text);
            foreach (var (k, v) in new[] { (CleanKey, CleanVersion), (RedKey, RedVersion) })
            {
                pk.Value = k; pv.Value = v;
                m.ExecuteNonQuery();
            }
            tx.Commit();
        }
        if (textChanged)
        {
            using var f = db.CreateCommand();
            f.CommandText = "INSERT INTO verses_fts(verses_fts) VALUES('rebuild'); INSERT INTO verses_fts(verses_fts) VALUES('optimize');";
            f.ExecuteNonQuery();
        }
        return changes.Count;
    }
}
