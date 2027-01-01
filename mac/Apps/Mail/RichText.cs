using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.News;

namespace Arctolite.UI.Apps.Mail;

/// <summary>How letters look while writing. A quote is a whole line.</summary>
[Flags] enum Ink : byte { None = 0, Bold = 1, Italic = 2, Underline = 4, Quote = 8, Strike = 16, Mark = 32 }
/// <summary>Letters in a row that look the same; <paramref name="Link"/>: where they lead ("pic:…": a picture in the text), <paramref name="Color"/> and <paramref name="Size"/>: places in <see cref="RichText.Colors"/> and <see cref="RichText.Sizes"/>, 0 for none.</summary>
sealed record RichRun(int Length, Ink Ink, string? Link = null, byte Color = 0, byte Size = 0) { public bool Same(RichRun o) => Ink == o.Ink && Link == o.Link && Color == o.Color && Size == o.Size; }

/// <summary>Formatted text as it's written, kept and sent: the letters, and how they look. Lists are lines that begin with "• " or "1. ".</summary>
sealed partial record RichText(string Text, List<RichRun> Runs)
{
    public static RichText Plain(string text, Ink ink = Ink.None) => new(text, text.Length == 0 ? [] : [new(text.Length, ink)]);
    public static RichText operator +(RichText a, RichText b) => new(a.Text + b.Text, [.. a.Runs, .. b.Runs]);
    /// <summary>The colours and sizes there are to choose from. (Only add at the end: drafts keep the numbers.)</summary>
    public static readonly (string Name, string Hex)[] Colors = [("Automatic", ""), ("Red", "#c62828"), ("Orange", "#c25e00"), ("Green", "#2e7d32"), ("Teal", "#00796b"), ("Blue", "#1565c0"), ("Purple", "#7b1fa2"), ("Pink", "#c2185b"), ("Grey", "#757575")];
    public static readonly (string Name, double Times)[] Sizes = [("Normal", 1), ("Small", 0.85), ("Large", 1.3), ("Very large", 1.7)];
    /// <summary>Stands for a picture in the text.</summary>
    public const char Picture = '\uFFFC';
    /// <summary>Lines are quoted from here on.</summary>
    public RichText Quoted() => this with { Runs = Runs.Select(r => r with { Ink = r.Ink | Ink.Quote }).ToList() };

    [GeneratedRegex(@"^(\d{1,4})\. ")] internal static partial Regex Number();
    /// <summary>Every line with the pieces in it.</summary>
    IEnumerable<(string Text, List<(string Text, Ink Ink, string? Link, byte Color, byte Size)> Parts)> Lines()
    {
        int run = 0, used = 0, at = 0;
        foreach (var line in Text.Split('\n'))
        {
            var parts = new List<(string, Ink, string?, byte, byte)>(); int left = line.Length + 1, from = at; // (the line's end carries its look too: an empty quoted line is still a quote)
            while (left > 0 && run < Runs.Count) { var r = Runs[run]; int n = Math.Min(left, r.Length - used); int text = Math.Clamp(at + line.Length - from, 0, n); parts.Add((Text.Substring(from, Math.Min(text, Text.Length - from)), r.Ink, r.Link, r.Color, r.Size)); from += n; left -= n; used += n; if (used >= r.Length) { run++; used = 0; } }
            if (from < at + line.Length) parts.Add((Text[from..(at + line.Length)], Ink.None, null, 0, 0)); yield return (line, parts); at += line.Length + 1;
        }
    }

    public string ToHtml()
    {
        var b = new StringBuilder(); string open = ""; bool quote = false; void Close() { if (open.Length > 0) b.Append("</").Append(open).Append('>'); open = ""; }
        foreach (var (text, parts) in Lines())
        {
            bool q = parts.Any(p => p.Ink.HasFlag(Ink.Quote)); if (q != quote) { Close(); b.Append(q ? "<blockquote type=\"cite\" style=\"margin:0 0 0 .8ex;border-left:2px solid #ccc;padding-left:1ex;color:#555\">" : "</blockquote>"); quote = q; }
            var n = Number().Match(text); int skip = q ? 0 : text.StartsWith("• ", StringComparison.Ordinal) ? 2 : n.Length; var list = skip == 0 ? "" : n.Success ? "ol" : "ul"; if (list != open) { Close(); if (list.Length > 0) b.Append(list == "ol" && n.Groups[1].Value != "1" ? $"<ol start=\"{n.Groups[1].Value}\">" : $"<{list}>"); open = list; }
            var s = new StringBuilder(); foreach (var (t0, ink, link, color, size) in parts) { var t = t0; if (skip > 0) { int c = Math.Min(skip, t.Length); t = t[c..]; skip -= c; } if (t.Length == 0) continue; if (link?.StartsWith("pic:", StringComparison.Ordinal) == true) { s.Append($"<img src=\"cid:{HtmlText.Escape(link[4..])}\" alt=\"\" style=\"max-width:100%;height:auto\">"); continue; } var x = HtmlText.Escape(t).Replace("  ", " &nbsp;"); if (ink.HasFlag(Ink.Bold)) x = $"<b>{x}</b>"; if (ink.HasFlag(Ink.Italic)) x = $"<i>{x}</i>"; if (ink.HasFlag(Ink.Underline) && link is null) x = $"<u>{x}</u>"; if (ink.HasFlag(Ink.Strike)) x = $"<s>{x}</s>"; var css = (color > 0 && color < Colors.Length ? "color:" + Colors[color].Hex + ";" : "") + (size > 0 && size < Sizes.Length ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"font-size:{Sizes[size].Times}em;") : "") + (ink.HasFlag(Ink.Mark) ? "background-color:#fff3a3;color:#1c1c1e;" : ""); if (css.Length > 0) x = $"<span style=\"{css}\">{x}</span>"; if (link is not null) x = $"<a href=\"{HtmlText.Escape(link)}\">{x}</a>"; s.Append(x); }
            b.Append(list.Length > 0 ? "<li>" : "<div>").Append(s.Length == 0 ? "<br>" : s.ToString()).Append(list.Length > 0 ? "</li>" : "</div>");
        }
        Close(); if (quote) b.Append("</blockquote>"); return b.ToString();
    }

    /// <summary>For the plain half of a message: quotes get "> ", links their address.</summary>
    public string ToPlain()
    {
        var b = new StringBuilder();
        foreach (var (text, parts) in Lines()) { var line = string.Concat(parts.Select(p => p.Link?.StartsWith("pic:", StringComparison.Ordinal) == true ? "[picture]" : p.Link is { } l && p.Text.Length > 0 && !l.Contains(p.Text.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase) ? $"{p.Text} <{l}>" : p.Text)); if (parts.Any(p => p.Ink.HasFlag(Ink.Quote))) b.Append(text.StartsWith('>') ? ">" : "> "); b.Append(line).Append('\n'); }
        return b.ToString().TrimEnd() + "\n";
    }

    /// <summary>Reads simple HTML (a draft written here or elsewhere). What this box can't show (pictures, tables, colours) becomes plain text.</summary>
    public static RichText FromHtml(string html)
    {
        var text = new StringBuilder(); var runs = new List<RichRun>(); bool space = true;
        byte color = 0, size = 0; void Put(string s, Ink ink, string? link) { if (s.Length == 0) return; text.Append(s); var r = new RichRun(s.Length, ink, link, color, size); if (runs.Count > 0 && runs[^1].Same(r)) runs[^1] = r with { Length = runs[^1].Length + s.Length }; else runs.Add(r); }
        void Fresh(Ink ink) { if (text.Length > 0 && text[^1] != '\n') Put("\n", ink & Ink.Quote, null); space = true; }
        void Walk(HtmlNode n, Ink ink, string? link, bool pre)
        {
            int item = int.TryParse(n.Attr("start"), out var from) ? from : 1;
            foreach (var c in n.Children)
            {
                if (c.IsText)
                {
                    if (pre) { Put(c.Text.Replace("\r\n", "\n"), ink, link); continue; }
                    var b = new StringBuilder(); foreach (var ch in c.Text) if (ch is ' ' or '\t' or '\r' or '\n') { if (!space) b.Append(' '); space = true; } else { b.Append(ch == '\u00A0' ? ' ' : ch); space = false; } Put(b.ToString(), ink, link); continue;
                }
                switch (c.Tag)
                {
                    case "script" or "style" or "head" or "title" or "noscript" or "template": continue; case "br": Put("\n", ink & Ink.Quote, null); space = true; continue; case "hr": Fresh(ink); Put("―――", ink, null); Fresh(ink); continue;
                    case "b" or "strong": Walk(c, ink | Ink.Bold, link, pre); continue; case "i" or "em": Walk(c, ink | Ink.Italic, link, pre); continue; case "u" or "ins": Walk(c, ink | Ink.Underline, link, pre); continue; case "s" or "strike" or "del": Walk(c, ink | Ink.Strike, link, pre); continue; case "mark": Walk(c, ink | Ink.Mark, link, pre); continue;
                    case "img": if (c.Attr("src") is { } src && src.StartsWith("cid:", StringComparison.OrdinalIgnoreCase) && src.Length < 300) { Put(Picture.ToString(), ink & Ink.Quote, "pic:" + src[4..]); space = false; } continue;
                    case "span" or "font":
                    {
                        var (hadColor, hadSize) = (color, size); var css = (c.Attr("style") ?? "").Replace(" ", "").ToLowerInvariant(); var more = ink; if (css.Contains("background-color:#fff3a3")) more |= Ink.Mark; else for (byte i = 1; i < Colors.Length; i++) if (css.StartsWith("color:" + Colors[i].Hex) || css.Contains(";color:" + Colors[i].Hex) || string.Equals(c.Attr("color"), Colors[i].Hex, StringComparison.OrdinalIgnoreCase)) color = i;
                        for (byte i = 1; i < Sizes.Length; i++) if (css.Contains(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"font-size:{Sizes[i].Times}em"))) size = i; Walk(c, more, link, pre); (color, size) = (hadColor, hadSize); continue;
                    }
                    case "a": Walk(c, ink, HtmlSanitizer.SafeUrl(c.Attr("href"), null) is { } u && (u.StartsWith("http", StringComparison.OrdinalIgnoreCase) || u.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) ? u : link, pre); continue;
                    case "li": Fresh(ink); Put(n.Tag == "ol" ? item++ + ". " : "• ", ink, null); Walk(c, ink, link, pre); Fresh(ink); continue; case "td" or "th": Walk(c, ink, link, pre); if (!space) { Put(" ", ink, null); space = true; } continue;
                    case "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6": Fresh(ink); if (text.Length > 1 && text[^2] != '\n') Put("\n", ink & Ink.Quote, null); Walk(c, c.Tag == "p" ? ink : ink | Ink.Bold, link, pre); Fresh(ink); if (c.Children.Count > 0) Put("\n", ink & Ink.Quote, null); continue;
                    case "blockquote": Fresh(ink); Walk(c, ink | Ink.Quote, link, pre); Fresh(ink | Ink.Quote); continue; case "pre": Fresh(ink); Walk(c, ink, link, true); Fresh(ink); continue;
                }
                if (!HtmlDom.IsBlock(c.Tag)) { Walk(c, ink, link, pre); continue; }
                // An empty line written as <div><br></div> is one line, not two.
                Fresh(ink); if (c.Children is [{ Tag: "br" }]) { Put("\n", ink & Ink.Quote, null); continue; } Walk(c, ink, link, pre); Fresh(ink);
            }
        }
        Walk(HtmlDom.Parse(MailBody.Tame(html)), Ink.None, null, false); var t = new RichText(text.ToString(), runs); return t.Text.EndsWith('\n') ? t.Cut(t.Text.Length - 1) : t;
    }
    /// <summary>The first letters of it.</summary>
    public RichText Cut(int length) { var r = new List<RichRun>(); int n = 0; foreach (var x in Runs) { if (n >= length) break; int k = Math.Min(x.Length, length - n); r.Add(x with { Length = k }); n += k; } return new(Text[..length], r); }
}
