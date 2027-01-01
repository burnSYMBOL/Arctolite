using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AvaloniaEdit.Document;

namespace Arctolite.UI.Apps.Notes;

/// <summary>What a search found, in one version of the text. After typing, the places move along with the text until the next search.</summary>
sealed class Hits(ITextSourceVersion version, string text, Regex pattern, int[] at, int[] length, bool slow)
{
    public const int Most = 200_000;
    public int Count => at.Length; public bool Slow => slow; public bool Capped => at.Length >= Most; public string Text => text; public Regex Pattern => pattern; public (int At, int Length) this[int i] => (at[i], length[i]);
    public bool For(TextDocument d) => d.Version.BelongsToSameDocumentAs(version);
    public bool Now(TextDocument d) => For(d) && d.Version.CompareAge(version) == 0;
    /// <summary>The first match at or after an offset; <see cref="Count"/> when there's none.</summary>
    public int From(int offset) { int i = Array.BinarySearch(at, offset); return i < 0 ? ~i : i; }
    public IEnumerable<(int At, int Length)> Between(TextDocument d, int from, int to)
    {
        bool now = Now(d); if (!now) { from = d.Version.MoveOffsetTo(version, from, AnchorMovementType.BeforeInsertion); to = d.Version.MoveOffsetTo(version, to, AnchorMovementType.AfterInsertion); }
        int i = From(from); if (i > 0 && at[i - 1] + length[i - 1] > from) i--;
        for (; i < at.Length && at[i] <= to; i++) { if (now) { yield return (at[i], length[i]); continue; } int a = version.MoveOffsetTo(d.Version, at[i], AnchorMovementType.AfterInsertion), b = version.MoveOffsetTo(d.Version, at[i] + length[i], AnchorMovementType.BeforeInsertion); if (b > a) yield return (a, b - a); }
    }
}

/// <summary>Searching and replacing on a copy of the text, away from the window's thread and never longer than a few seconds.</summary>
static class Finder
{
    static readonly TimeSpan Once = TimeSpan.FromSeconds(1), Longest = TimeSpan.FromSeconds(4);
    public static Regex? Pattern(string text, bool regex, bool sameCase, bool word, out string? why)
    {
        why = null; if (text.Length == 0) return null; var p = regex ? text : Regex.Escape(text); if (word) p = @"(?<!\w)(?:" + p + @")(?!\w)"; var o = RegexOptions.Multiline | RegexOptions.CultureInvariant; if (!sameCase) o |= RegexOptions.IgnoreCase;
        try { return new Regex(p, o, Once); } catch (ArgumentException e) { why = e.Message; return null; }
    }
    static readonly Lock Gate = new(); static WeakReference<string>? _text; static ITextSourceVersion? _of;
    /// <summary>The whole text; asked for again unchanged, the same copy.</summary>
    static string Text(ITextSource s) { lock (Gate) { if (_text is not null && _text.TryGetTarget(out var t) && ReferenceEquals(_of, s.Version)) return t; t = s.Text; _text = new(t); _of = s.Version; return t; } }

    public static Hits Find(ITextSource source, Regex re, CancellationToken stop)
    {
        var text = Text(source); var at = new List<int>(); var length = new List<int>(); bool slow = false; var t = Stopwatch.StartNew(); int from = 0;
        try
        {
            while (from <= text.Length && at.Count < Hits.Most)
            {
                stop.ThrowIfCancellationRequested(); if (t.Elapsed > Longest) { slow = true; break; } var m = re.Match(text, from); if (!m.Success) break;
                if (m.Length > 0) { at.Add(m.Index); length.Add(m.Length); from = m.Index + m.Length; } else from = m.Index + 1;
            }
        }
        catch (RegexMatchTimeoutException) { slow = true; }
        return new Hits(source.Version, text, re, at.ToArray(), length.ToArray(), slow);
    }

    /// <summary>Everything from the first to the last match with the replacements in it: one change, however many there are.</summary>
    public static (int At, int Length, string With) Replace(Hits h, string with, bool regex, CancellationToken stop)
    {
        var (first, _) = h[0]; var (l, ln) = h[h.Count - 1]; var b = new StringBuilder(); int at = first; var t = Stopwatch.StartNew();
        for (int i = 0; i < h.Count; i++)
        {
            var (o, n) = h[i]; if ((i & 1023) == 0) { stop.ThrowIfCancellationRequested(); if (t.Elapsed > TimeSpan.FromSeconds(20)) throw new RegexMatchTimeoutException(); }
            b.Append(h.Text, at, o - at).Append(regex ? h.Pattern.Match(h.Text, o).Result(with) : with); at = o + n;
        }
        return (first, l + ln - first, b.ToString());
    }
}
