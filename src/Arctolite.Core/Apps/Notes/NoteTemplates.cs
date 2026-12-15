using System.Globalization;
using System.Text;

namespace Arctolite.Core.Apps.Notes;

/// <summary>A quick-note template: built in, or your own (a Markdown file in Notes' Templates folder).</summary>
public sealed record NoteTemplate(string Name, string Text, bool BuiltIn, string? File = null);

/// <summary>
/// Quick-note templates. Placeholders: {date}, {time}, {weekday}, {month}, {year} and {cursor} (where the caret
/// goes; the first one wins, the rest are removed).
/// </summary>
public static class NoteTemplates
{
    public const string Cursor = "{cursor}";

    public static readonly IReadOnlyList<NoteTemplate> BuiltIns = new[]
    {
        new NoteTemplate("Meeting", "# Meeting: {cursor}\n{weekday} {date} · {time}\n\n## Attendees\n- \n\n## Agenda\n1. \n\n## Notes\n\n\n## Decisions\n- \n\n## Action items\n- [ ] \n", true),
        new NoteTemplate("To-do", "# To-do — {weekday} {date}\n\n- [ ] {cursor}\n- [ ] \n- [ ] \n\n## Later\n- [ ] \n", true),
        new NoteTemplate("Journal", "# {weekday}, {date}\n\n## How I'm feeling\n{cursor}\n\n## What happened today\n\n\n## Grateful for\n- \n\n## Tomorrow\n- \n", true),
    };

    /// <summary>The template's text for now, and where the caret goes (an offset into the text).</summary>
    public static (string text, int caret) Expand(string template, DateTime now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var s = template.Replace("\r\n", "\n")
            .Replace("{date}", now.ToString("d MMMM yyyy", culture))
            .Replace("{time}", now.ToString("t", culture))
            .Replace("{weekday}", now.ToString("dddd", culture))
            .Replace("{month}", now.ToString("MMMM", culture))
            .Replace("{year}", now.ToString("yyyy", culture));
        int caret = s.IndexOf(Cursor, StringComparison.Ordinal);
        s = s.Replace(Cursor, "");
        if (caret < 0) caret = s.Length;
        return (s, caret);
    }

    /// <summary>A safe file name for a template called <paramref name="name"/>.</summary>
    public static string FileName(string name)
    {
        var sb = new StringBuilder();
        foreach (var c in name.Trim()) sb.Append(Path.GetInvalidFileNameChars().Contains(c) || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? ' ' : c);
        var n = sb.ToString().Trim();
        if (n.Length == 0) n = "Template";
        if (n.Length > 60) n = n[..60].Trim();
        return n + ".md";
    }

    /// <summary>Your own templates (the .md files in <paramref name="dir"/>), by name.</summary>
    public static IReadOnlyList<NoteTemplate> LoadUser(string dir)
    {
        var list = new List<NoteTemplate>();
        try
        {
            if (!Directory.Exists(dir)) return list;
            foreach (var f in Directory.GetFiles(dir, "*.md").OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase))
            {
                try { list.Add(new NoteTemplate(Path.GetFileNameWithoutExtension(f), File.ReadAllText(f), false, f)); } catch { }
            }
        }
        catch { }
        return list;
    }

    public static string SaveUser(string dir, string name, string text)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, FileName(name));
        File.WriteAllText(path, text.Replace("\r\n", "\n"), new UTF8Encoding(false));
        return path;
    }

    public static bool DeleteUser(NoteTemplate t)
    {
        if (t.BuiltIn || t.File is null) return false;
        try { File.Delete(t.File); return true; } catch { return false; }
    }
}
