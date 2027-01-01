using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.News;
using Arctolite.Core.Tints;
using Arctolite.Services;
using MimeKit;

namespace Arctolite.UI.Apps.Mail;

/// <summary>A message taken apart for showing. Made away from the UI thread: a mail can be huge, broken or both.</summary>
sealed record MailParts(string Subject, MailboxAddress? From, string? Odd, string To, string Cc, string? Html, string Text, IReadOnlyList<MimeEntity> Files, IReadOnlyDictionary<string, string> Pictures)
{
    public MailInvite? Invite { get; init; } public MailUnsubscribe? List { get; init; } public string Headers { get; init; } = "";
}
/// <summary>The page made of it: whether it would like to load something from the internet, and the words on each link.</summary>
sealed record MailPage(string Body, bool Recolored, bool WantsInternet, IReadOnlyDictionary<string, string> Links);

/// <summary>
/// Turns a stranger's message into a page that can do nothing: Windows' sanitizer drops scripts, forms, frames and
/// redirects; a policy in the page and WebKit's own content rules then block every request but the pictures inside the
/// message, until the reader asks for more. Three walls, none relying on the others.
/// </summary>
static partial class MailBody
{
    /// <summary>More text than anyone reads; the rest is left out, and said so.</summary>
    const int MostHtml = 3_000_000, MostText = 1_000_000; const long MostPicture = 15_000_000, MostPictures = 40_000_000;

    /// <summary>Nothing at all may be loaded: every address is blocked, pictures inside the message ("data:") aren't requests.</summary>
    public const string ClosedName = "arctolite-mail-closed-1", ClosedRules = """[{"trigger":{"url-filter":".*"},"action":{"type":"block"}},{"trigger":{"url-filter":"^data:image/"},"action":{"type":"ignore-previous-rules"}},{"trigger":{"url-filter":"^about:"},"action":{"type":"ignore-previous-rules"}}]""";
    /// <summary>Only pictures may be loaded, and without cookies.</summary>
    public const string PicturesName = "arctolite-mail-pictures-1", PicturesRules = """[{"trigger":{"url-filter":".*"},"action":{"type":"block"}},{"trigger":{"url-filter":"^https?://","resource-type":["image"]},"action":{"type":"ignore-previous-rules"}},{"trigger":{"url-filter":"^data:image/"},"action":{"type":"ignore-previous-rules"}},{"trigger":{"url-filter":"^about:"},"action":{"type":"ignore-previous-rules"}},{"trigger":{"url-filter":"^https?://"},"action":{"type":"block-cookies"}}]""";

    public static MailParts Take(MimeMessage m)
    {
        string? Try(Func<string?> f) { try { return f(); } catch (Exception e) when (e is not OutOfMemoryException) { Log.Info("Mail part: " + e.GetType().Name); return null; } }
        var html = Try(() => m.HtmlBody); var text = Try(() => m.TextBody) ?? ""; if (html is { Length: > MostHtml }) html = html[..MostHtml] + "</a></b></i><p><i>The message is very long and stops here. Save it as a file to read all of it.</i></p>"; if (text.Length > MostText) text = text[..MostText] + "\n\n(The message is very long and stops here. Save it as a file to read all of it.)";
        // Pictures inside the message, by the name the HTML calls them.
        var pictures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var files = new List<MimeEntity>(); long all = 0; int parts = 0;
        foreach (var e in m.BodyParts)
        {
            if (++parts > 2000) break; var id = e.ContentId?.Trim('<', '>'); bool named = !string.IsNullOrEmpty(id) && html?.Contains("cid:" + id, StringComparison.OrdinalIgnoreCase) == true;
            if (named && e is MimePart { Content: { } c } p && p.ContentType.IsMimeType("image", "*") && !p.ContentType.MediaSubtype.Contains("svg", StringComparison.OrdinalIgnoreCase) && (c.Stream?.Length ?? 0) <= MostPicture * 4 / 3 && all < MostPictures)
                try { using var b = new MemoryStream(); c.DecodeTo(b); all += b.Length; pictures.TryAdd(id!, $"data:image/{Subtype(p.ContentType.MediaSubtype)};base64,{Convert.ToBase64String(b.GetBuffer(), 0, (int)b.Length)}"); if (!e.IsAttachment) continue; } catch (Exception x) when (x is not OutOfMemoryException) { Log.Info("Mail picture: " + x.GetType().Name); }
            // Everything that isn't shown as the text is listed, so nothing in a message stays hidden.
            if (e.IsAttachment || e is MessagePart || e is not TextPart || e.ContentDisposition?.FileName is not null || !(e.ContentType.IsMimeType("text", "plain") || e.ContentType.IsMimeType("text", "html"))) files.Add(e);
        }
        string List(InternetAddressList l) => MailSafe.Line(string.Join(", ", l.Mailboxes.Take(100).Select(a => MailSafe.Sender(a.Name, a.Address) is var n && n != a.Address ? $"{n} <{MailSafe.Line(a.Address, 200)}>" : n)), 4000);
        return new(MailSafe.Line(Try(() => m.Subject), 1000), m.From.Mailboxes.FirstOrDefault(), MailSafe.Odd(m), List(m.To), List(m.Cc), html, text, files, pictures)
        {
            Invite = Try2(() => m.BodyParts.OfType<TextPart>().Take(200).FirstOrDefault(t => t.ContentType.IsMimeType("text", "calendar")) is { } c ? Invites.Read(c.Text) : null), List = Try2(() => MailUnsubscribe.Parse(m.Headers["List-Unsubscribe"], m.Headers["List-Unsubscribe-Post"])),
            Headers = Try(() => string.Join("\n", m.Headers.Take(300).Select(h => h.Field + ": " + MailSafe.Line(h.Value, 1500)))) ?? "",
        };
        static T? Try2<T>(Func<T?> f) where T : class { try { return f(); } catch (Exception e) when (e is not OutOfMemoryException) { Log.Info("Mail part: " + e.GetType().Name); return null; } }
    }
    static string Subtype(string s) => s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '+' or '.') ? s.ToLowerInvariant() : "png";

    /// <summary>The cleaned body. <paramref name="dark"/>: recoloured for a dark window.</summary>
    public static MailPage Make(MailParts m, MailDarkMode? dark)
    {
        if (m.Html is not { } html) return new(PlainBody(m.Text), false, false, new Dictionary<string, string>()); html = Tame(html); string? body = null; bool recolored = false;
        if (dark is not null && html.Length < 1_500_000) try { body = HtmlSanitizer.Clean(html, new SanitizeOptions { KeepStyles = true, KeepLayout = true, Recolor = dark }); recolored = true; } catch (Exception e) when (e is not OutOfMemoryException) { Log.Info("Mail dark colours (showing the original): " + e.GetType().Name); }
        body ??= HtmlSanitizer.Clean(html, SanitizeOptions.Mail); bool wants = Outside().IsMatch(body); var links = new Dictionary<string, string>();
        var tree = HtmlDom.Parse(body);
        // A page of so many pieces isn't a letter; WebKit would be busy with it for minutes. Its words are shown instead.
        if (Count(tree) > 40_000) return new("<p class=\"meta\">This message's layout is broken or far too big. These are its words.</p>" + PlainBody(m.Text.Trim().Length > 0 ? m.Text : tree.InnerText()), false, false, links);
        foreach (var a in tree.Elements("a")) if (links.Count < 5000 && a.Attr("href") is { Length: > 0 } h) { var u = Uri.TryCreate(h, UriKind.Absolute, out var x) ? x.AbsoluteUri : h; var t = a.InnerText(); if (!links.TryAdd(u, t) && t.Length > 0 && MailSafe.Link(u, t)?.Warning is not null) links[u] = t; } // (of several links to one place the lying one counts)
        if (m.Pictures.Count > 0) body = Inside().Replace(body, x => m.Pictures.TryGetValue(Uri.UnescapeDataString(WebUtility.HtmlDecode(x.Groups[2].Value)), out var d) ? x.Groups[1].Value + d : x.Value);
        if (body.AsSpan().Trim().Length == 0) body = PlainBody(m.Text); return new(body, recolored, wants, links);
    }
    static int Count(HtmlNode n) { int c = 0; var open = new Stack<HtmlNode>(); open.Push(n); while (open.Count > 0) foreach (var x in open.Pop().Children) { c++; if (x.Children.Count > 0) open.Push(x); } return c; }
    [GeneratedRegex(@"(?:\s(?:src|srcset|background|poster)=""|url\(\s*(?:&quot;|&#39;|[""'])?|image-set\([^)]{0,200}?(?:&quot;|&#39;|[""']))\s*(?:https?:)?//", RegexOptions.IgnoreCase)] private static partial Regex Outside();
    [GeneratedRegex(@"(\s(?:src|background)=""|url\(\s*(?:&quot;|&#39;|[""'])?)cid:([^""'&\)\s]+)", RegexOptions.IgnoreCase)] private static partial Regex Inside();

    /// <summary>
    /// The HTML reader looks for the end of every tag; thousands of tags that never end would keep it busy for hours. Those
    /// "&lt;" become plain text here, in one pass, with a limit on how much looking ahead is done in all.
    /// </summary>
    internal static string Tame(string s)
    {
        var b = new StringBuilder(s.Length + 64); long budget = 8_000_000L + s.Length;
        for (int i = 0; i < s.Length;)
        {
            int lt = s.IndexOf('<', i); if (lt < 0) { b.Append(s, i, s.Length - i); break; } b.Append(s, i, lt - i); i = lt; if (i + 1 >= s.Length) { b.Append("&lt;"); break; } char n = s[i + 1]; int end = -1;
            if (n == '!' && string.CompareOrdinal(s, i, "<!--", 0, 4) == 0) { int e = s.IndexOf("-->", i + 4, StringComparison.Ordinal); i = e < 0 ? s.Length : e + 3; continue; } // comments go
            if (n is '!' or '?' or '/') { int e = s.IndexOf('>', i); end = e < 0 ? -1 : e; if (e < 0) { i = s.Length; continue; } }
            else if (char.IsAsciiLetter(n))
            {
                if (budget > 0) { char q = '\0'; int j = i + 1; for (; j < s.Length; j++) { char c = s[j]; if (q != 0) { if (c == q) q = '\0'; } else if (c is '"' or '\'') q = c; else if (c == '>') { end = j; break; } } if (end < 0) budget -= j - i; }
            }
            if (end < 0) { b.Append("&lt;"); i++; continue; } b.Append(s, i, end + 1 - i); i = end + 1;
        }
        return b.ToString();
    }

    /// <summary>Plain text as it was typed, quotes set off, web addresses to click.</summary>
    public static string PlainBody(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "<p class=\"meta\">This message has no text.</p>"; var sb = new StringBuilder("<div style=\"white-space:pre-wrap\">"); int depth = 0;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            int d = 0; var line = raw; while (line.StartsWith('>') && d < 20) { d++; line = line[1..].TrimStart(' '); } while (depth < d) { sb.Append("<blockquote>"); depth++; } while (depth > d) { sb.Append("</blockquote>"); depth--; } sb.Append(HtmlText.Linkify(HtmlText.Escape(line))).Append('\n');
        }
        while (depth-- > 0) sb.Append("</blockquote>"); return sb.Append("</div>").ToString();
    }

    /// <summary>The whole page. <paramref name="paper"/>: the sender's own colours, on white.</summary>
    public static string Document(MailPage m, bool html, AppPalette p, bool paper, bool pictures, string? css)
    {
        static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}"; static string Soft(Color c) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"rgba({c.R},{c.G},{c.B},{c.A / 255.0:0.##})");
        string bg = paper ? "#FFFFFF" : Hex(p.Solid.Color), fg = paper ? "#1C1C1E" : Hex(p.Text.Color), sub = paper ? "#6C6C70" : Soft(p.SubText.Color), line = paper ? "rgba(0,0,0,.13)" : Soft(p.Line.Color), card = paper ? "#F2F2F7" : Hex(p.Card.Color), link = paper || p.IsLight ? "#0A63C9" : "#7CC4FF";
        var img = pictures ? "data: https: http:" : "data:"; var sb = new StringBuilder(m.Body.Length + 3000);
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; img-src ").Append(img).Append("; form-action 'none'; base-uri 'none'\"><meta name=\"referrer\" content=\"no-referrer\"><meta http-equiv=\"x-dns-prefetch-control\" content=\"off\"><style>");
        sb.Append($"html{{color-scheme:{(paper || p.IsLight ? "light" : "dark")};background:{bg}}}body{{margin:0;padding:18px 24px 48px;background:{bg};color:{fg};font:15.5px/1.55 -apple-system,system-ui,sans-serif;overflow-wrap:anywhere}}a{{color:{link}}}img,video{{max-width:100%;height:auto}}pre,code{{font-family:ui-monospace,Menlo,monospace;font-size:.9em}}pre{{background:{card};padding:12px 14px;border-radius:10px;white-space:pre-wrap}}blockquote{{margin:.6em 0;padding:0 0 0 14px;border-left:3px solid {line};color:{sub}}}table{{border-collapse:collapse;max-width:100%}}hr{{border:0;border-top:1px solid {line}}}h1,h2,h3{{line-height:1.25}}.meta{{color:{sub};font-size:.9em}}");
        if (html) sb.Append("body{padding:16px 20px 40px}"); sb.Append(css).Append("</style></head><body>").Append(m.Body).Append("</body></html>"); return sb.ToString();
    }

    /// <summary>The text of a message for a reply, for Arctolite AI or for editing a draft: its plain part, else its HTML as text.</summary>
    public static string Plain(MimeMessage m)
    {
        try { if (m.TextBody is { } t && (t.Trim().Length > 0 || m.HtmlBody is null)) return t.Length > MostText ? t[..MostText] : t; var h = m.HtmlBody ?? ""; return RichText.FromHtml(h.Length > MostHtml ? h[..MostHtml] : h).Text.Trim('\n', ' '); }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Info("Mail text: " + e.GetType().Name); return ""; }
    }
}
