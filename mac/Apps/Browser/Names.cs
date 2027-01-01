using System.Globalization;
using System.Text;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;

namespace Arctolite.Services.Browser;

/// <summary>
/// How addresses, titles and file names from the web are shown. All of them are written by strangers: look-alike
/// letters, names that read backwards and endless ones must not fool anyone.
/// </summary>
public static class Names
{
    static readonly IdnMapping Idn = new() { UseStd3AsciiRules = true };
    /// <summary>Letters of other alphabets that look like Latin ones.</summary>
    const string LookAlike = "асеорхуіјѕһԁԛԝӏвкмнтгпαορνικτυχωϲϳ";

    /// <summary>A site's name for the address bar: with its own letters when they can't be mistaken, else as "xn--…".</summary>
    public static string Host(string host)
    {
        host = host.ToLowerInvariant(); if (!host.Contains("xn--")) return host.All(c => c < 128) ? host : Ascii(host);
        try { var parts = host.Split('.').Select(l => l.StartsWith("xn--", StringComparison.Ordinal) ? Idn.GetUnicode(l) : l).ToArray(); return parts.All(p => Clear(p, parts[^1])) ? string.Join('.', parts) : host; } catch (ArgumentException) { return host; }
    }
    static string Ascii(string h) { try { return Host(Idn.GetAscii(h)); } catch (ArgumentException) { return Uri.EscapeDataString(h); } }
    static bool Clear(string label, string top)
    {
        if (label.All(c => c < 128)) return true; int script = 0; bool plain = false;
        foreach (var r in label.EnumerateRunes())
        {
            if (r.Value is '-' or >= '0' and <= '9') continue; var u = Rune.GetUnicodeCategory(r); int s = r.Value switch { < 0x250 => 1, >= 0x370 and < 0x400 => 2, >= 0x400 and < 0x530 => 3, >= 0x590 and < 0x600 => 4, >= 0x600 and < 0x700 => 5, >= 0x900 and < 0x980 => 6, >= 0xE00 and < 0xE80 => 7, >= 0x3040 and < 0x3100 or >= 0x4E00 and < 0xA000 or 0x3005 or 0x30FC => 8, >= 0xAC00 and < 0xD7B0 => 9, _ => 0 };
            if (s == 0 || u is not (UnicodeCategory.LowercaseLetter or UnicodeCategory.OtherLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark) || s == 1 && u == UnicodeCategory.OtherLetter || script != 0 && script != s) return false;
            script = s; if (!LookAlike.Contains(r.ToString())) plain = true;
        }
        return script is not (2 or 3) || plain && (top.Any(c => c > 127) || top is "ru" or "ua" or "by" or "bg" or "kz" or "rs" or "mk" or "mn" or "gr" or "cy" or "eu");
    }

    /// <summary>An address as (scheme and such, site, rest) for the bar; nothing in it can pretend to be another site.</summary>
    public static (string Site, string After) Address(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return ("", Clean(url, 400)); if (u.Scheme is not ("http" or "https")) return ("", Clean(url, 400));
        var h = Host(u.IdnHost); if (h.StartsWith("www.", StringComparison.Ordinal)) h = h[4..]; if (!u.IsDefaultPort) h += ":" + u.Port;
        var rest = u.PathAndQuery + u.Fragment; if (rest == "/") rest = ""; try { rest = Uri.UnescapeDataString(rest); } catch (UriFormatException) { } return (h, Clean(rest, 300).Replace(' ', '␣'));
    }
    public static string Site(string url) => Address(url) is var a && a.Site.Length > 0 ? a.Site : Clean(url, 60);

    /// <summary>One line without control characters, marks that turn the reading direction, or endless length.</summary>
    public static string Clean(string? s, int max = 200)
    {
        if (string.IsNullOrEmpty(s)) return ""; var b = new StringBuilder(); foreach (var c in s) { if (b.Length >= max) { b.Append('…'); break; } if (c is '\n' or '\r' or '\t') { if (b.Length > 0 && b[^1] != ' ') b.Append(' '); } else if (char.IsControl(c) || c is >= '\u200B' and <= '\u200F' or >= '\u202A' and <= '\u202E' or >= '\u2060' and <= '\u206F' or '\uFEFF' or '\u061C') continue; else b.Append(c); }
        return b.ToString().Trim();
    }
    /// <summary>A file name to save under: no folders, no hidden files, no tricks with reading direction, not too long.</summary>
    public static string File(string? name)
    {
        var n = Clean(name, 400).TrimEnd('…'); n = string.Concat(n.Select(c => c is '/' or ':' or '\\' ? '_' : c)).TrimStart('.', ' ').TrimEnd('.', ' '); if (n.Length == 0) n = "download";
        var ext = Path.GetExtension(n); if (ext.Length > 20) ext = ""; var stem = n[..(n.Length - ext.Length)]; while (Encoding.UTF8.GetByteCount(stem) > 180) stem = stem[..^1]; return stem.TrimEnd() + ext;
    }
    /// <summary>A path in the folder that isn't there yet: "a.pdf", "a 2.pdf"…</summary>
    public static string Free(string folder, string name)
    {
        var p = Path.Combine(folder, name); var ext = Path.GetExtension(name); if (name.EndsWith(".tar" + ext, StringComparison.OrdinalIgnoreCase)) ext = name[^(4 + ext.Length)..]; var stem = name[..^ext.Length];
        for (int i = 2; System.IO.File.Exists(p) || Directory.Exists(p); i++) p = Path.Combine(folder, $"{stem} {i}{ext}"); return p;
    }
    /// <summary>What the address bar opens: web addresses, about:blank and files the user names. Never javascript: or data: (a trick to make people run things).</summary>
    public static string? Typed(string text, SearchEngine engine, bool keywords, Func<string, string>? open = null)
    {
        var t = text.Trim(); if (t.Length == 0) return null; if (t.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return t; while (true) { var low = t.ToLowerInvariant(); if (low.StartsWith("javascript:") || low.StartsWith("data:") || low.StartsWith("vbscript:")) t = t[(t.IndexOf(':') + 1)..].Trim(); else break; }
        if (t.Length == 0) return null; if (t.StartsWith('/') && System.IO.File.Exists(t)) return new Uri(t).AbsoluteUri; return open is not null ? open(t) : Omnibox.Resolve(t, engine, keywords ? null : []);
    }
}
