using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.AI;

/// <summary>Something the person wants the assistant to know in every chat.</summary>
public sealed record MemoryNote(string Id, string Text, DateTimeOffset Added);

/// <summary>
/// What Arctolite AI remembers about the person: short notes they can see, change and delete. Only the person's own typed
/// words ever become one ("Remember that …" at once, "I'm vegetarian" after a yes); answers, pages, files and tools can't.
/// </summary>
public static partial class MemoryBook
{
    public const int MaxNotes = 200, MaxLength = 400;

    [GeneratedRegex(@"^\s*(?:please\s+|can you\s+|could you\s+)?(?:(?:remember|note|keep in mind|don'?t forget|do not forget)(?:\s+that|\s*:)|remember(?=\s+(?:i|i'm|i’m|my|we|our|to)\b))\s*(?<w>.+?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex AskRx();
    [GeneratedRegex(@"^(?:my name is|i'?m called|call me|i(?:'m| am) (?:a |an )?(?:vegetarian|vegan|allergic|diabetic|coeliac|celiac|colou?r-?blind|left-handed|a beginner|learning|studying|working|based|retired|married)|i (?:live|work) (?:in|at|as|for|near)|i(?:'m| am) from|i (?:always |usually )?prefer|i (?:don'?t|do not|never) (?:eat|drink)|i speak|i have (?:a|an|two|three|four) (?:dog|cat|son|daughter|child|children|kids|sons|daughters|dogs|cats)|my (?:wife|husband|partner|son|daughter|dog|cat|birthday|job|company|car|native language|first language)(?:'s name)? is)\b", RegexOptions.IgnoreCase)] private static partial Regex AboutRx();

    static string Tidy(string s) { s = Regex.Replace(s.Replace('’', '\''), @"\s+", " ").Trim().TrimEnd('.', '!', ';', ','); return s.Length > MaxLength ? s[..MaxLength].TrimEnd() + "…" : s; }

    /// <summary>What the message itself asks to be remembered ("Remember that I'm vegetarian" → "I'm vegetarian"); null when it asks for nothing of the kind.</summary>
    public static string? Asked(string message)
    {
        if (message.Length > 600 || AskRx().Match(message.Replace('’', '\'')) is not { Success: true } m) return null;
        var w = Tidy(m.Groups["w"].Value); return w.Length < 3 || message.TrimEnd().EndsWith('?') ? null : char.ToUpperInvariant(w[0]) + w[1..];
    }

    /// <summary>A sentence about the person worth offering to remember (never kept without their yes); null when there's none.</summary>
    public static string? Offer(string message, IReadOnlyList<MemoryNote> known)
    {
        if (message.Length > 1500 || Asked(message) is not null) return null;
        foreach (Match s in Regex.Matches(message.Replace('’', '\''), @"[^.!?\n]+[.!?]?"))
        {
            var t = s.Value.Trim(); if (t.EndsWith('?') || t.Length > 200) continue; t = Regex.Replace(t, @"^(?:hi|hello|hey|well|so|and|also|by the way|btw|fyi)[,!]?\s+", "", RegexOptions.IgnoreCase);
            if (!AboutRx().IsMatch(t)) continue; var note = Tidy(t); note = char.ToUpperInvariant(note[0]) + note[1..]; if (!Known(note, known)) return note;
        }
        return null;
    }

    static bool Known(string t, IReadOnlyList<MemoryNote> notes) => notes.Any(n => string.Equals(n.Text, t, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>The list with the note in it (the same one twice stays one; the oldest go when there are too many). Null: nothing to add.</summary>
    public static List<MemoryNote>? Add(IReadOnlyList<MemoryNote> notes, string text, DateTimeOffset now)
    {
        text = Tidy(text); if (text.Length == 0 || Known(text, notes)) return null;
        return [.. notes.Skip(Math.Max(0, notes.Count + 1 - MaxNotes)), new(Guid.NewGuid().ToString("n")[..12], text, now)];
    }
    public static List<MemoryNote> Change(IReadOnlyList<MemoryNote> notes, string id, string text) => Tidy(text) is { Length: > 0 } t ? notes.Select(n => n.Id == id ? n with { Text = t } : n).ToList() : Remove(notes, id);
    public static List<MemoryNote> Remove(IReadOnlyList<MemoryNote> notes, string id) => notes.Where(n => n.Id != id).ToList();

    /// <summary>For the system prompt: the newest notes that fit. Null when there are none.</summary>
    public static string? Prompt(IReadOnlyList<MemoryNote> notes, int budget = 600)
    {
        var l = new List<string>(); int used = 0;
        foreach (var n in notes.Reverse()) { int t = AIText.EstimateTokens(n.Text) + 3; if (used + t > budget) break; used += t; l.Add("- " + n.Text.Replace("\n", " ")); }
        if (l.Count == 0) return null; l.Reverse();
        return "What the user told you about themselves in earlier chats (their words, \"I\" is the user). Use it only where it helps, and don't mention that you were told:\n" + string.Join("\n", l);
    }
}
