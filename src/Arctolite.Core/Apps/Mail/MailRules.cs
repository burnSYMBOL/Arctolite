using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Mail;

/// <summary>
/// What's typed into the search box: plain words, "exact words", and narrower wishes like from:anna, to:ben, subject:trip,
/// has:file, is:unread, is:flagged, after:2026-03-01, before:…, on:today; a minus in front leaves something out.
/// </summary>
public sealed partial class MailQuery
{
    public enum Kind { Words, From, To, Subject, File, Unread, Read, Flagged, Answered, After, Before }
    public sealed record Term(Kind Kind, string Text, bool Not = false, DateTime Day = default);
    public List<Term> Terms { get; } = new();
    public bool Empty => Terms.Count == 0;

    [GeneratedRegex(@"(?<not>-)?(?:(?<key>[\p{L}]+):)?(?:""(?<q>[^""]*)""?|(?<w>\S+))")] private static partial Regex Piece();

    public static MailQuery Parse(string? text, DateTime today)
    {
        var r = new MailQuery();
        foreach (Match m in Piece().Matches(text ?? ""))
        {
            bool not = m.Groups["not"].Success; var key = m.Groups["key"].Value.ToLowerInvariant(); var word = m.Groups["q"].Success ? m.Groups["q"].Value.Trim() : m.Groups["w"].Value; if (word.Length == 0) continue; var low = word.ToLowerInvariant();
            Term? t = key switch
            {
                "from" => new(Kind.From, word, not), "to" or "cc" => new(Kind.To, word, not), "subject" => new(Kind.Subject, word, not),
                "has" or "with" => low is "file" or "files" or "attachment" or "attachments" ? new(Kind.File, "", not) : low is "flag" ? new(Kind.Flagged, "", not) : null,
                "is" => low switch { "unread" or "new" => new(Kind.Unread, "", not), "read" => new(Kind.Read, "", not), "flagged" or "starred" => new(Kind.Flagged, "", not), "answered" or "replied" => new(Kind.Answered, "", not), _ => null },
                "after" or "since" => Day(low, today) is { } a ? new(Kind.After, "", not, a) : null, "before" => Day(low, today) is { } b ? new(Kind.Before, "", not, b) : null,
                "on" => null, _ => null,
            };
            if (key == "on" && Day(low, today) is { } on) { r.Terms.Add(new(Kind.After, "", false, on)); r.Terms.Add(new(Kind.Before, "", false, on.AddDays(1))); continue; }
            r.Terms.Add(t ?? new Term(Kind.Words, key.Length > 0 ? key + ":" + word : word, not));
        }
        return r;
    }
    static DateTime? Day(string s, DateTime today) => s switch
    {
        "today" => today.Date, "yesterday" => today.Date.AddDays(-1), "week" => today.Date.AddDays(-7), "month" => today.Date.AddMonths(-1), "year" => today.Date.AddYears(-1),
        _ when DateTime.TryParseExact(s, ["yyyy-M-d", "yyyy-M", "yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d,
        _ when DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out var d) => d.Date, _ => null,
    };

    static bool In(string? where, string what) => where?.Contains(what, StringComparison.CurrentCultureIgnoreCase) == true;
    public bool Match(MailHeader h) => Terms.All(t => t.Not != t.Kind switch
    {
        Kind.From => In(h.FromName, t.Text) || In(h.FromAddress, t.Text), Kind.To => In(h.To, t.Text) || In(h.ToAddresses, t.Text), Kind.Subject => In(h.Subject, t.Text),
        Kind.File => h.HasAttachments, Kind.Unread => !h.Seen, Kind.Read => h.Seen, Kind.Flagged => h.Flagged, Kind.Answered => h.Answered,
        Kind.After => h.Date.LocalDateTime >= t.Day, Kind.Before => h.Date.LocalDateTime < t.Day,
        _ => In(h.Subject, t.Text) || In(h.FromName, t.Text) || In(h.FromAddress, t.Text) || In(h.To, t.Text) || In(h.Preview, t.Text),
    });
}

public enum MailRulePart { From, To, Subject, Words }

/// <summary>What Mail does by itself with new messages of a kind.</summary>
public sealed class MailRule
{
    public sealed class Condition { public MailRulePart Part { get; set; } public string Text { get; set; } = ""; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "";
    public bool On { get; set; } = true;
    /// <summary>The account it's for; empty: all of them.</summary>
    public string AccountId { get; set; } = "";
    /// <summary>Every condition has to be met (off: one is enough).</summary>
    public bool All { get; set; } = true;
    public List<Condition> Conditions { get; set; } = new();
    public bool OnlyWithFiles { get; set; }
    /// <summary>The folder to move to (its full name on the server); empty: it stays.</summary>
    public string MoveTo { get; set; } = "";
    public bool Trash { get; set; }
    public bool MarkRead { get; set; }
    public bool Flag { get; set; }
    /// <summary>No notification.</summary>
    public bool Quiet { get; set; }

    public bool Does => MoveTo.Length > 0 || Trash || MarkRead || Flag || Quiet;
    /// <summary>A rule without a single condition matches nothing: it could sweep a whole inbox away.</summary>
    public bool Match(MailHeader h)
    {
        var c = Conditions.Where(x => x.Text.Trim().Length > 0).ToList(); if (!On || AccountId.Length > 0 && AccountId != h.AccountId || OnlyWithFiles && !h.HasAttachments || c.Count == 0 && !OnlyWithFiles) return false;
        static bool In(string? where, string what) => where?.Contains(what, StringComparison.CurrentCultureIgnoreCase) == true;
        bool One(Condition x) { var t = x.Text.Trim(); return x.Part switch { MailRulePart.From => In(h.FromName, t) || In(h.FromAddress, t), MailRulePart.To => In(h.To, t) || In(h.ToAddresses, t), MailRulePart.Subject => In(h.Subject, t), _ => In(h.Subject, t) || In(h.Preview, t) || In(h.FromName, t) }; }
        return c.Count == 0 || (All ? c.All(One) : c.Any(One));
    }
}

/// <summary>How to get off a mailing list, as the message's own headers say (RFC 2369, RFC 8058).</summary>
public sealed record MailUnsubscribe(string? Mailto, string? Web, bool OneClick)
{
    /// <summary>Only secure web addresses with a real name, never an address in the own network.</summary>
    public static MailUnsubscribe? Parse(string? header, string? post)
    {
        if (string.IsNullOrWhiteSpace(header) || header.Length > 8000) return null; string? mail = null, web = null;
        foreach (Match m in Regex.Matches(header, @"<\s*([^<>\s]+)\s*>"))
        {
            var u = m.Groups[1].Value; if (mail is null && u.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) && MailtoLink.Parse(u) is { To.Count: 1 } l && MailText.IsValidAddress(l.To[0])) mail = u;
            else if (web is null && Uri.TryCreate(u, UriKind.Absolute, out var x) && x.Scheme == "https" && x.HostNameType == UriHostNameType.Dns && x.Host.Contains('.') && !x.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) && x.UserInfo.Length == 0) web = x.AbsoluteUri;
        }
        return mail is null && web is null ? null : new(mail, web, web is not null && post?.Contains("List-Unsubscribe=One-Click", StringComparison.OrdinalIgnoreCase) == true);
    }
}

/// <summary>Times people put things off to.</summary>
public static class MailTimes
{
    public static List<(string Name, DateTime At)> Options(DateTime now)
    {
        var l = new List<(string, DateTime)> { ("In 3 hours", new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0).AddHours(now.Minute > 0 ? 4 : 3)) }; if (now.Hour < 17) l.Add(("This evening", now.Date.AddHours(18))); l.Add(("Tomorrow morning", now.Date.AddDays(1).AddHours(8)));
        int sat = ((int)DayOfWeek.Saturday - (int)now.DayOfWeek + 7) % 7, mon = ((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7; if (sat > 1) l.Add(("This weekend", now.Date.AddDays(sat).AddHours(9))); if (mon == 0) mon = 7; if (mon > 1) l.Add(("Next week", now.Date.AddDays(mon).AddHours(8))); return l;
    }
    [ThreadStatic] static Regex? _files;
    /// <summary>The text speaks of an attached file.</summary>
    public static bool SpeaksOfFiles(string text) => (_files ??= new(@"\b(attached|attachments?|attaching|enclosed|angehängt|im anhang|anbei|ci-joint|pièce jointe|adjunto|adjunta|allegato)\b", RegexOptions.IgnoreCase)).IsMatch(text);
}
