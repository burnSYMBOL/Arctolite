using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Files;

public enum RenameMode { Replace, AddText, Number, Case, Pattern }
public enum RenameCase { Lower, Upper, Title, Sentence }

/// <summary>What the batch rename sheet asks for. Only the fields for the chosen <see cref="Mode"/> are used.</summary>
public sealed class RenameOptions
{
    public RenameMode Mode { get; set; } = RenameMode.Replace;
    public string Find { get; set; } = "";
    public string ReplaceWith { get; set; } = "";
    public bool UseRegex { get; set; }
    public bool MatchCase { get; set; }
    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";
    /// <summary>Numbering: the new name before the number. Empty keeps each item's own name.</summary>
    public string NumberBase { get; set; } = "";
    public int NumberStart { get; set; } = 1;
    public int NumberStep { get; set; } = 1;
    /// <summary>Digits, with leading zeros (3 → 001).</summary>
    public int NumberPadding { get; set; } = 2;
    public RenameCase Case { get; set; } = RenameCase.Title;
    /// <summary>Leave ".jpg" and friends alone (folders never have one).</summary>
    public bool KeepExtension { get; set; } = true;
    /// <summary>
    /// Pattern mode: the whole new name from tokens — {name}, {ext}, {n} or {n:000}, {parent}, {modified}, {created},
    /// {taken} (date taken from the photo, else modified) and {today}, each date with an optional .NET format
    /// ({taken:yyyy-MM-dd HH.mm}). {{ and }} are literal braces. Tokens work in the other modes' text boxes too.
    /// </summary>
    public string Pattern { get; set; } = "{name}";
    /// <summary>Give files a new extension (with or without the dot; empty = keep). Applies in every mode; never to folders.</summary>
    public bool ChangeExtension { get; set; }
    public string NewExtension { get; set; } = "";
    /// <summary>Does the batch need dates (so the sheet should read them, photos' date taken included)?</summary>
    public bool UsesDates => Texts().Any(t => t.Contains("{modified", StringComparison.OrdinalIgnoreCase) || t.Contains("{created", StringComparison.OrdinalIgnoreCase) || t.Contains("{taken", StringComparison.OrdinalIgnoreCase));
    public bool UsesDateTaken => Texts().Any(t => t.Contains("{taken", StringComparison.OrdinalIgnoreCase));

    IEnumerable<string> Texts() => Mode switch
    {
        RenameMode.Replace => new[] { ReplaceWith },
        RenameMode.AddText => new[] { Prefix, Suffix },
        RenameMode.Number => new[] { NumberBase },
        RenameMode.Pattern => new[] { Pattern },
        _ => Array.Empty<string>(),
    };
}

/// <summary>What the date tokens need to know about one item (read in the background by the sheet).</summary>
public sealed record RenameMeta(DateTime Modified, DateTime Created, DateTime? Taken = null);

/// <summary>One planned rename: the full old path, the new name (or why it can't happen).</summary>
public sealed record RenamePlan(string From, string NewName, string? Error)
{
    public string To => Path.Combine(Path.GetDirectoryName(From.TrimEnd('\\', '/')) ?? "", NewName);
    public bool Changes => Error is null && !string.Equals(Path.GetFileName(From.TrimEnd('\\', '/')), NewName, StringComparison.Ordinal);
}

/// <summary>
/// Batch rename: works out every new name first (so the sheet can show a live preview), then renames in two steps
/// (everything to a temporary name, then to the final one) so names can swap places — "a" → "b" and "b" → "a" — and
/// a failure part way puts the finished ones back.
/// </summary>
public static class BatchRename
{
    static readonly char[] Bad = { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };

    /// <summary>
    /// The new name for one item (no checks). <paramref name="index"/> counts from 0 in the batch's order;
    /// <paramref name="meta"/> gives the dates for date tokens (without it they're left as they are);
    /// <paramref name="parent"/> is the folder name for {parent}.
    /// </summary>
    public static string NewName(string name, bool isFolder, int index, RenameOptions o, RenameMeta? meta = null, string parent = "")
    {
        string stem = name, ext = "";
        int dot = name.LastIndexOf('.');
        bool hasExt = !isFolder && dot > 0;
        string origExt = hasExt ? name[dot..] : "";
        // With "keep the extension" off, the other modes change the whole name; a pattern drops it ({ext} puts it back).
        if (hasExt && (o.KeepExtension || o.Mode == RenameMode.Pattern || o.ChangeExtension)) { stem = name[..dot]; ext = origExt; }
        if (o.Mode == RenameMode.Pattern && !o.KeepExtension) ext = "";
        var ctx = new TokenContext(hasExt ? name[..dot] : name, origExt, index, o, meta, parent);
        stem = o.Mode switch
        {
            RenameMode.Replace => ReplaceText(stem, o, ctx),
            RenameMode.AddText => Expand(o.Prefix, ctx) + stem + Expand(o.Suffix, ctx),
            RenameMode.Number => (o.NumberBase.Length > 0 ? Expand(o.NumberBase, ctx) : stem) + " " + Number(index, o, o.NumberPadding),
            RenameMode.Case => ChangeCase(stem, o.Case),
            RenameMode.Pattern => Expand(o.Pattern, ctx),
            _ => stem,
        };
        if (!isFolder && o.ChangeExtension)
        {
            var e = o.NewExtension.Trim().TrimStart('.');
            ext = e.Length == 0 ? "" : "." + e;
        }
        return stem + ext;
    }

    static string Number(int index, RenameOptions o, int padding)
    {
        long n = o.NumberStart + (long)index * o.NumberStep;
        var digits = Math.Abs(n).ToString(CultureInfo.InvariantCulture).PadLeft(Math.Clamp(padding, 1, 9), '0');
        return n < 0 ? "-" + digits : digits;
    }

    static string ReplaceText(string s, RenameOptions o, TokenContext ctx)
    {
        if (o.Find.Length == 0) return s;
        var with = Expand(o.ReplaceWith, ctx);
        if (o.UseRegex)
            return Regex.Replace(s, o.Find, with, (o.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
        return s.Replace(o.Find, with, o.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
    }

    readonly record struct TokenContext(string Stem, string Ext, int Index, RenameOptions O, RenameMeta? Meta, string Parent);

    /// <summary>Fills in {tokens} (see <see cref="RenameOptions.Pattern"/>). Unknown tokens, and dates without meta, stay as typed.</summary>
    static string Expand(string text, TokenContext c)
    {
        if (text.IndexOf('{') < 0 && text.IndexOf('}') < 0) return text;
        var sb = new System.Text.StringBuilder(text.Length + 16);
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '{' && i + 1 < text.Length && text[i + 1] == '{') { sb.Append('{'); i++; continue; }
            if (ch == '}' && i + 1 < text.Length && text[i + 1] == '}') { sb.Append('}'); i++; continue; }
            int end = ch == '{' ? text.IndexOf('}', i + 1) : -1;
            if (end < 0) { sb.Append(ch); continue; }
            var token = text[(i + 1)..end];
            var value = Token(token, c);
            sb.Append(value ?? text[i..(end + 1)]);
            i = end;
        }
        return sb.ToString();
    }

    static string? Token(string token, TokenContext c)
    {
        int colon = token.IndexOf(':');
        var key = (colon < 0 ? token : token[..colon]).Trim().ToLowerInvariant();
        var fmt = colon < 0 ? null : token[(colon + 1)..];
        string Date(DateTime d)
        {
            try { return d.ToString(string.IsNullOrWhiteSpace(fmt) ? "yyyy-MM-dd" : fmt, CultureInfo.InvariantCulture).Replace(':', '.').Replace('/', '-'); }
            catch (FormatException) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
        }
        return key switch
        {
            "name" => c.Stem,
            "ext" => c.Ext.TrimStart('.'),
            "n" or "num" => Number(c.Index, c.O, fmt is { Length: > 0 } && fmt.All(ch => ch == '0') ? fmt.Length : fmt is { Length: > 0 } && int.TryParse(fmt, out var d) ? d : c.O.NumberPadding),
            "parent" => c.Parent,
            "today" or "date" => Date(DateTime.Now),
            "modified" => c.Meta is null ? null : Date(c.Meta.Modified),
            "created" => c.Meta is null ? null : Date(c.Meta.Created),
            "taken" => c.Meta is null ? null : Date(c.Meta.Taken ?? c.Meta.Modified),
            _ => null,
        };
    }

    static string ChangeCase(string s, RenameCase c)
    {
        var ti = CultureInfo.CurrentCulture.TextInfo;
        return c switch
        {
            RenameCase.Lower => ti.ToLower(s),
            RenameCase.Upper => ti.ToUpper(s),
            RenameCase.Title => ti.ToTitleCase(ti.ToLower(s)),
            RenameCase.Sentence => s.Length == 0 ? s : ti.ToUpper(s[..1]) + ti.ToLower(s[1..]),
            _ => s,
        };
    }

    /// <summary>
    /// Plans the whole batch. Each entry gets an error when its new name is empty or has a forbidden character, when two
    /// items would end up with the same name, or when something else (not in the batch) already has that name.
    /// <paramref name="exists"/> answers "is there already something at this path?" (the disk, or a test double).
    /// A bad regex throws <see cref="ArgumentException"/>.
    /// </summary>
    public static List<RenamePlan> Plan(IReadOnlyList<(string path, bool isFolder)> items, RenameOptions o, Func<string, bool> exists, Func<string, RenameMeta?>? meta = null)
    {
        var plans = new List<RenamePlan>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            var (path, folder) = items[i];
            var name = Path.GetFileName(path.TrimEnd('\\', '/'));
            var parent = Path.GetFileName(Path.GetDirectoryName(path.TrimEnd('\\', '/'))?.TrimEnd('\\', '/') ?? "") ?? "";
            string next;
            try { next = NewName(name, folder, i, o, meta?.Invoke(path), parent).Trim(); }
            catch (RegexMatchTimeoutException) { plans.Add(new RenamePlan(path, name, "The pattern took too long.")); continue; }
            string? err = next.Length == 0 ? "The new name is empty."
                : next.IndexOfAny(Bad) >= 0 || next.Any(ch => ch < 32) ? "The new name has a character that isn't allowed."
                : next is "." or ".." || next.EndsWith('.') ? "That name isn't allowed."
                : null;
            plans.Add(new RenamePlan(path, next, err));
        }
        var from = new HashSet<string>(items.Select(i => Norm(i.path)), StringComparer.OrdinalIgnoreCase);
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < plans.Count; i++)
        {
            var p = plans[i];
            if (p.Error is not null) continue;
            var to = Norm(p.To);
            if (seen.TryGetValue(to, out int first))
            {
                plans[i] = p with { Error = "Two items would get this name." };
                if (plans[first].Error is null) plans[first] = plans[first] with { Error = "Two items would get this name." };
                continue;
            }
            seen[to] = i;
            if (p.Changes && !from.Contains(to) && exists(p.To)) plans[i] = p with { Error = "Something with this name is already there." };
        }
        return plans;
    }

    static string Norm(string p) => p.TrimEnd('\\', '/');

    /// <summary>
    /// Renames every planned item that changes (all must be error-free). Returns the (old, new) pairs done, for undo.
    /// On a failure the finished ones are put back and the exception is rethrown.
    /// </summary>
    public static List<(string from, string to)> Apply(IReadOnlyList<RenamePlan> plans)
    {
        var work = plans.Where(p => p.Changes).ToList();
        if (plans.Any(p => p.Error is not null)) throw new InvalidOperationException("Fix the names marked in red first.");
        var temps = new List<(string from, string temp, string to)>();
        try
        {
            foreach (var p in work)
            {
                var dir = Path.GetDirectoryName(Norm(p.From)) ?? "";
                var temp = Path.Combine(dir, ".arctolite-rename-" + Guid.NewGuid().ToString("N")[..12]);
                Move(Norm(p.From), temp);
                temps.Add((Norm(p.From), temp, p.To));
            }
            var done = new List<(string from, string to)>();
            try
            {
                foreach (var (f, temp, to) in temps) { Move(temp, to); done.Add((f, to)); }
            }
            catch
            {
                foreach (var (f, to) in done) TryMove(to, temps.First(t => t.from == f).temp);
                throw;
            }
            return done;
        }
        catch
        {
            foreach (var (f, temp, _) in temps) if (Exists(temp)) TryMove(temp, f);
            throw;
        }
    }

    /// <summary>Puts a batch back: each (old, new) pair is renamed new → old, again in two steps.</summary>
    public static void Undo(IReadOnlyList<(string from, string to)> done)
    {
        var plans = done.Select(d => new RenamePlan(d.to, Path.GetFileName(d.from), null)).ToList();
        Apply(plans);
    }

    static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);
    static void Move(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
    }
    static void TryMove(string from, string to) { try { Move(from, to); } catch { } }
}
