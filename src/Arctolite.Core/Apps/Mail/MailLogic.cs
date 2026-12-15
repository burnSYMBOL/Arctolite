using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Mail;

/// <summary>A provider preset: servers, and where to make an app password.</summary>
public sealed record MailProvider(string Key, string Name, string ImapHost, int ImapPort, MailSecurity ImapSecurity, string SmtpHost, int SmtpPort, MailSecurity SmtpSecurity,
    string? AppPasswordUrl, string AppPasswordHelp, bool ServerSavesSent, string[] Domains);

public static class MailProviders
{
    public static readonly IReadOnlyList<MailProvider> All = new MailProvider[]
    {
        new("gmail", "Gmail", "imap.gmail.com", 993, MailSecurity.SslOnConnect, "smtp.gmail.com", 465, MailSecurity.SslOnConnect,
            "https://myaccount.google.com/apppasswords",
            "Turn on 2-Step Verification, then create an app password (Google Account › Security › App passwords) and paste the 16 letters here. IMAP must be on in Gmail's settings (it is by default).",
            true, new[] { "gmail.com", "googlemail.com" }),
        new("outlook", "Outlook.com / Hotmail", "outlook.office365.com", 993, MailSecurity.SslOnConnect, "smtp-mail.outlook.com", 587, MailSecurity.StartTls,
            "https://account.live.com/proofs/AppPassword",
            "Microsoft has switched personal Outlook.com accounts to modern sign-in: if your password is refused, use “Sign in with Microsoft” (needs a client id in Settings). App passwords still work for some accounts with two-step verification (Security › Advanced security options › App passwords).",
            true, new[] { "outlook.com", "hotmail.com", "live.com", "msn.com", "outlook.co.uk", "hotmail.co.uk" }),
        new("yahoo", "Yahoo Mail", "imap.mail.yahoo.com", 993, MailSecurity.SslOnConnect, "smtp.mail.yahoo.com", 465, MailSecurity.SslOnConnect,
            "https://login.yahoo.com/account/security/app-passwords",
            "Yahoo needs an app password: Account info › Account security › Generate app password, then paste it here.",
            true, new[] { "yahoo.com", "ymail.com", "rocketmail.com", "yahoo.co.uk", "yahoo.fr", "yahoo.de" }),
        new("icloud", "iCloud Mail", "imap.mail.me.com", 993, MailSecurity.SslOnConnect, "smtp.mail.me.com", 587, MailSecurity.StartTls,
            "https://account.apple.com/account/manage",
            "iCloud needs an app-specific password: sign in at account.apple.com › Sign-In and Security › App-Specific Passwords. Sign in with your full iCloud address.",
            false, new[] { "icloud.com", "me.com", "mac.com" }),
        new("other", "Other (IMAP)", "", 993, MailSecurity.SslOnConnect, "", 465, MailSecurity.SslOnConnect, null,
            "Enter your provider's IMAP and SMTP servers (they're usually in its help pages). Many providers need an app password instead of your normal one.",
            false, Array.Empty<string>()),
    };

    public static MailProvider Get(string key) => All.FirstOrDefault(p => p.Key == key) ?? All[^1];

    /// <summary>The preset for an address's domain ("anna@gmail.com" → Gmail), or "other".</summary>
    public static MailProvider ForAddress(string email)
    {
        var at = email.LastIndexOf('@');
        if (at < 0) return All[^1];
        var domain = email[(at + 1)..].Trim().ToLowerInvariant();
        return All.FirstOrDefault(p => p.Domains.Contains(domain)) ?? All[^1];
    }

    /// <summary>A sensible guess for an unknown domain: imap.domain / smtp.domain.</summary>
    public static (string imap, string smtp) Guess(string email)
    {
        var at = email.LastIndexOf('@');
        var domain = at < 0 ? "" : email[(at + 1)..].Trim().ToLowerInvariant();
        return domain.Length == 0 ? ("", "") : ("imap." + domain, "smtp." + domain);
    }
}

/// <summary>A conversation: messages that reply to each other, newest last.</summary>
public sealed class MailThread
{
    public List<MailHeader> Messages { get; } = new();
    public MailHeader Latest => Messages[^1];
    public bool AnyUnread => Messages.Any(m => !m.Seen);
    public bool AnyFlagged => Messages.Any(m => m.Flagged);
    public bool AnyAttachments => Messages.Any(m => m.HasAttachments);
    public string Subject => MailText.BaseSubject(Messages[0].Subject) is { Length: > 0 } s ? Messages[0].Subject : Latest.Subject;
}

/// <summary>Threading, quoting, addresses and other mail text rules.</summary>
public static partial class MailText
{
    [GeneratedRegex(@"^\s*((re|fw|fwd|aw|wg|sv|vs|antw|tr|rif|r)\s*(\[\d+\])?\s*:\s*)+", RegexOptions.IgnoreCase)] private static partial Regex Prefixes();
    [GeneratedRegex(@"^\s*\[[^\]]{1,40}\]\s*")] private static partial Regex ListTag();

    /// <summary>"Re: Fwd: [list] Lunch" → "lunch" (for grouping by subject).</summary>
    public static string BaseSubject(string? subject)
    {
        var s = subject ?? "";
        for (int i = 0; i < 4; i++)
        {
            var before = s;
            s = Prefixes().Replace(s, "");
            s = ListTag().Replace(s, "");
            if (s == before) break;
        }
        return s.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Groups messages into conversations: by References / In-Reply-To first, then by the same subject (without
    /// "Re:") among messages from the last few weeks. Conversations are returned newest first.
    /// </summary>
    public static List<MailThread> Thread(IEnumerable<MailHeader> headers)
    {
        var list = headers.OrderBy(h => h.Date).ToList();
        var parent = new Dictionary<MailHeader, MailHeader>();
        var byId = new Dictionary<string, MailHeader>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in list) if (!string.IsNullOrEmpty(h.MessageId)) byId.TryAdd(Clean(h.MessageId), h);

        MailHeader Root(MailHeader h)
        {
            int guard = 0;
            while (parent.TryGetValue(h, out var p) && guard++ < 1000) h = p;
            return h;
        }
        void Union(MailHeader a, MailHeader b)
        {
            var ra = Root(a); var rb = Root(b);
            if (ra == rb) return;
            if (ra.Date <= rb.Date) parent[rb] = ra; else parent[ra] = rb;
        }

        foreach (var h in list)
        {
            var refs = new List<string>();
            if (h.References is not null) refs.AddRange(h.References);
            if (!string.IsNullOrEmpty(h.InReplyTo)) refs.Add(h.InReplyTo);
            foreach (var r in refs)
                if (byId.TryGetValue(Clean(r), out var other) && other != h) Union(h, other);
        }

        // Same subject (at least 3 letters) within 30 days of the conversation's last message, and it looks like a reply.
        var lastBySubject = new Dictionary<string, MailHeader>();
        foreach (var h in list)
        {
            var b = BaseSubject(h.Subject);
            if (b.Length < 3) continue;
            bool reply = !string.Equals(b, (h.Subject ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
            if (lastBySubject.TryGetValue(b, out var prev) && (reply || Root(prev) == Root(h)) && (h.Date - prev.Date).TotalDays <= 30) Union(h, prev);
            lastBySubject[b] = h;
        }

        var groups = new Dictionary<MailHeader, MailThread>();
        foreach (var h in list)
        {
            var r = Root(h);
            if (!groups.TryGetValue(r, out var t)) groups[r] = t = new MailThread();
            t.Messages.Add(h);
        }
        return groups.Values.OrderByDescending(t => t.Latest.Date).ToList();
    }

    static string Clean(string id) => id.Trim().Trim('<', '>');

    /// <summary>"Re: subject" without piling up prefixes.</summary>
    public static string ReplySubject(string? subject)
    {
        var s = (subject ?? "").Trim();
        return Regex.IsMatch(s, @"^re\s*:", RegexOptions.IgnoreCase) ? s : "Re: " + s;
    }

    public static string ForwardSubject(string? subject)
    {
        var s = (subject ?? "").Trim();
        return Regex.IsMatch(s, @"^(fwd?|fw)\s*:", RegexOptions.IgnoreCase) ? s : "Fwd: " + s;
    }

    /// <summary>The original as a "> " quoted block under an attribution line.</summary>
    public static string QuotePlain(string? body, string attribution)
    {
        var sb = new StringBuilder();
        sb.Append("\n\n").Append(attribution).Append('\n');
        foreach (var line in (body ?? "").Replace("\r\n", "\n").TrimEnd().Split('\n'))
            sb.Append(line.StartsWith('>') ? ">" : "> ").Append(line).Append('\n');
        return sb.ToString();
    }

    /// <summary>"On 4 Dec 2026, at 09:12, Anna &lt;anna@example.com&gt; wrote:"</summary>
    public static string Attribution(DateTimeOffset date, string fromName, string fromAddress) =>
        $"On {date.LocalDateTime:d MMM yyyy}, at {date.LocalDateTime:HH:mm}, {(fromName.Length > 0 ? $"{fromName} <{fromAddress}>" : fromAddress)} wrote:";

    /// <summary>The header block at the top of a forwarded message.</summary>
    public static string ForwardHeader(string from, string to, string? cc, DateTimeOffset date, string subject)
    {
        var sb = new StringBuilder("\n\nBegin forwarded message:\n\n");
        sb.Append("From: ").Append(from).Append('\n');
        sb.Append("Subject: ").Append(subject).Append('\n');
        sb.Append("Date: ").Append(date.LocalDateTime.ToString("d MMMM yyyy 'at' HH:mm")).Append('\n');
        sb.Append("To: ").Append(to).Append('\n');
        if (!string.IsNullOrWhiteSpace(cc)) sb.Append("Cc: ").Append(cc).Append('\n');
        sb.Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// Who a "Reply all" goes to: the sender (or Reply-To) in To, everyone else from To and Cc in Cc, without your
    /// own addresses and without duplicates.
    /// </summary>
    public static (List<string> To, List<string> Cc) ReplyAll(string replyTo, IEnumerable<string> to, IEnumerable<string> cc, IEnumerable<string> myAddresses)
    {
        var mine = new HashSet<string>(myAddresses.Select(Address), StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var toList = new List<string>();
        var ccList = new List<string>();
        if (!mine.Contains(Address(replyTo)) && seen.Add(Address(replyTo))) toList.Add(replyTo);
        foreach (var a in to.Concat(cc))
        {
            var addr = Address(a);
            if (addr.Length == 0 || mine.Contains(addr) || !seen.Add(addr)) continue;
            ccList.Add(a);
        }
        if (toList.Count == 0 && ccList.Count > 0) { toList.Add(ccList[0]); ccList.RemoveAt(0); }
        return (toList, ccList);
    }

    [GeneratedRegex(@"<([^<>@\s]+@[^<>\s]+)>")] private static partial Regex Angle();
    [GeneratedRegex(@"^[^@\s,;<>]+@[^@\s,;<>]+\.[^@\s,;<>]+$")] private static partial Regex Simple();

    /// <summary>"Anna &lt;anna@x.com&gt;" → "anna@x.com".</summary>
    public static string Address(string text)
    {
        var m = Angle().Match(text);
        return (m.Success ? m.Groups[1].Value : text).Trim().Trim('"', '\'').ToLowerInvariant();
    }

    public static bool IsValidAddress(string text) => Simple().IsMatch(Address(text));

    /// <summary>Splits "a@x.com, Anna &lt;b@y.com&gt;; c@z.com" into addresses (commas inside quotes are kept).</summary>
    public static List<string> SplitAddresses(string? text)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        var sb = new StringBuilder();
        bool quoted = false; int angle = 0;
        foreach (var ch in text)
        {
            if (ch == '"') quoted = !quoted;
            else if (ch == '<') angle++;
            else if (ch == '>') angle = Math.Max(0, angle - 1);
            if ((ch == ',' || ch == ';' || ch == '\n') && !quoted && angle == 0)
            {
                if (sb.ToString().Trim() is { Length: > 0 } s) list.Add(s);
                sb.Clear();
                continue;
            }
            sb.Append(ch);
        }
        if (sb.ToString().Trim() is { Length: > 0 } last) list.Add(last);
        return list;
    }

    /// <summary>The message as the list shows its date: time today, "Yesterday", weekday this week, else the date.</summary>
    public static string ListDate(DateTimeOffset date, DateTime now)
    {
        var d = date.LocalDateTime;
        if (d.Date == now.Date) return d.ToString("HH:mm");
        if (d.Date == now.Date.AddDays(-1)) return "Yesterday";
        if (d > now.Date.AddDays(-6)) return d.ToString("dddd");
        return d.Year == now.Year ? d.ToString("d MMM") : d.ToString("d MMM yyyy");
    }
}

/// <summary>A "mailto:" link taken apart (RFC 6068).</summary>
public sealed record MailtoLink(List<string> To, List<string> Cc, List<string> Bcc, string? Subject, string? Body)
{
    public static MailtoLink? Parse(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri) || !uri.TrimStart().StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = uri.Trim()[7..];
        string query = "";
        int q = rest.IndexOf('?');
        if (q >= 0) { query = rest[(q + 1)..]; rest = rest[..q]; }
        var to = MailText.SplitAddresses(Uri.UnescapeDataString(rest));
        var cc = new List<string>(); var bcc = new List<string>();
        string? subject = null, body = null;
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            var key = (eq < 0 ? pair : pair[..eq]).ToLowerInvariant();
            // RFC 6068: "+" is a plus sign; spaces are %20.
            var value = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..]);
            switch (key)
            {
                case "to": to.AddRange(MailText.SplitAddresses(value)); break;
                case "cc": cc.AddRange(MailText.SplitAddresses(value)); break;
                case "bcc": bcc.AddRange(MailText.SplitAddresses(value)); break;
                case "subject": subject = value; break;
                case "body": body = value.Replace("\r\n", "\n"); break;
            }
        }
        return new MailtoLink(to, cc, bcc, subject, body);
    }
}

/// <summary>Addresses you've written to or received from, for To/Cc suggestions.</summary>
public sealed class AddressBook
{
    public sealed class Entry
    {
        public string Name { get; set; } = "";
        public string Address { get; set; } = "";
        public int Count { get; set; }
        public DateTimeOffset Last { get; set; }
        public override string ToString() => Name.Length > 0 && !Name.Equals(Address, StringComparison.OrdinalIgnoreCase) ? $"{Name} <{Address}>" : Address;
    }

    public List<Entry> Entries { get; set; } = new();

    /// <summary>Remembers an address (sending to someone counts more than receiving from them).</summary>
    public void Seen(string? name, string? address, DateTimeOffset when, int weight = 1)
    {
        if (string.IsNullOrWhiteSpace(address) || !MailText.IsValidAddress(address)) return;
        var a = address.Trim().ToLowerInvariant();
        if (a.Contains("noreply") || a.Contains("no-reply") || a.Contains("donotreply") || a.StartsWith("bounce", StringComparison.Ordinal)) return;
        var e = Entries.FirstOrDefault(x => x.Address == a);
        if (e is null) Entries.Add(e = new Entry { Address = a });
        if (!string.IsNullOrWhiteSpace(name) && !name.Contains('@')) e.Name = name.Trim().Trim('"');
        e.Count += weight;
        if (when > e.Last) e.Last = when;
    }

    /// <summary>Best matches for what's typed: name or address starts with it (or a word in the name does).</summary>
    public List<Entry> Suggest(string typed, int max = 6)
    {
        var t = typed.Trim();
        if (t.Length == 0) return new();
        bool Hit(Entry e) => e.Address.StartsWith(t, StringComparison.OrdinalIgnoreCase) ||
                             e.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => w.StartsWith(t, StringComparison.CurrentCultureIgnoreCase)) ||
                             e.Name.StartsWith(t, StringComparison.CurrentCultureIgnoreCase);
        return Entries.Where(Hit).OrderByDescending(e => e.Count).ThenByDescending(e => e.Last).Take(max).ToList();
    }

    /// <summary>Keeps the most used addresses only.</summary>
    public void Trim(int max = 3000)
    {
        if (Entries.Count > max) Entries = Entries.OrderByDescending(e => e.Count).ThenByDescending(e => e.Last).Take(max).ToList();
    }
}
