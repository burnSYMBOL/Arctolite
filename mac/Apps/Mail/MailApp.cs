#pragma warning disable CA1416 // file permissions: this only ever runs on macOS
using System.Text.Json;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.News;
using Arctolite.Services;
using MimeKit;

namespace Arctolite.UI.Apps.Mail;

/// <summary>
/// Arctolite Mail: any account with IMAP, with nothing between the Mac and the mail server. Runs while its window is
/// open, and in the menu bar when that's wanted or a message waits to go out: no helper beside it.
/// </summary>
public static class MailApp
{
    public static readonly ArctoliteAppInfo Info = ArctoliteApps.Get("mail");
    internal static MailWindow? Main; internal static readonly List<ComposeWindow> Writing = new(); internal static readonly List<EmlWindow> Reading = new();

    /// <summary>For the checks: what would have gone to the browser.</summary>
    internal static Action<string>? BrowserStandIn { get; set; }
    /// <summary>Hands a web address to the browser. Always after a click of the user.</summary>
    internal static void Browse(string url) { if (BrowserStandIn is { } b) b(url); else if (!Mac.Quiet) Mac.OpenUrl(url); }

    /// <summary>.eml files from Finder.</summary>
    /// <summary>For the checks: whether Mail is the default, and that it was asked for.</summary>
    internal static Func<bool>? DefaultStandIn { get; set; } internal static int DefaultAsked;
    /// <summary>Mail links open here. Changed only by the user's click.</summary>
    internal static bool IsDefault => DefaultStandIn?.Invoke() ?? !MacApp.Headless && !Mac.Quiet && WebPane.IsDefaultFor("mailto");
    internal static void MakeDefault() { DefaultAsked++; if (!MacApp.Headless && !Mac.Quiet) WebPane.MakeDefaultFor("mailto"); }
    internal static void OpenFiles(IReadOnlyList<string> files) { foreach (var f in files.Where(f => f.EndsWith(".eml", StringComparison.OrdinalIgnoreCase)).Take(10)) _ = EmlWindow.Open(f); foreach (var f in files.Where(f => f.EndsWith(".ics", StringComparison.OrdinalIgnoreCase)).Take(3)) _ = Invitation(f); }
    /// <summary>An invitation written in Calendar: a message to the people in it, for the user to read and send. Nothing goes by itself.</summary>
    static async Task Invitation(string file)
    {
        try { if (Main is null) return; var i = new FileInfo(file).Length > 1_000_000 ? null : Invites.Read(await File.ReadAllTextAsync(file)); if (i is not { Method: "REQUEST", Event.Invitees: { Count: > 0 } people } || i.Event.OrganizerEmail is not null) { Main.Front(null); Main.Toast("That isn't an invitation to send. Event files open in Calendar."); return; }
            var e = i.Event; Main.Compose(new Draft { To = string.Join(", ", people.Where(p => p.Email is not null).Select(p => MailSafe.Line(p.Name.Length > 0 && p.Name != p.Email ? new MailboxAddress(p.Name, p.Email!).ToString(false) : p.Email!, 400))), Subject = "Invitation: " + MailSafe.Line(e.Title, 300), Text = $"You're invited to {MailSafe.Line(e.Title, 300)}.\n\n{Invites.When(e)}{(e.TimeZone is null ? "" : $" ({TimeZoneInfo.Local.StandardName})")}{(e.Location is { Length: > 0 } l ? "\n" + MailSafe.Line(l, 300) : "")}{(e.Url is { Length: > 0 } u ? "\n" + MailSafe.Line(u, 1000) : "")}\n", Calendar = i.Ics }); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Main?.Toast("The invitation couldn't be read: " + x.Message); }
    }
    /// <summary>A "mailto:" link: a new message, filled in. Anyone may have made it: files it names are left out, and sending stays the user's click.</summary>
    internal static void OpenLink(string link)
    {
        if (link.Length > 200_000 || MailtoLink.Parse(link) is not { } m) return; if (Main is null) return;
        Main.Compose(new Draft { To = string.Join(", ", m.To.Select(a => MailSafe.Line(a))), Cc = string.Join(", ", m.Cc.Select(a => MailSafe.Line(a))), Bcc = string.Join(", ", m.Bcc.Select(a => MailSafe.Line(a))), Subject = MailSafe.Line(m.Subject), Text = m.Body ?? "" });
    }
}

/// <summary>A message being written, as it's kept on this Mac until it's sent, saved with the server or thrown away.</summary>
public sealed class Draft
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string AccountId { get; set; } = "";
    /// <summary>Another of the account's addresses to send from (null: its own).</summary>
    public string? As { get; set; }
    public string To { get; set; } = ""; public string Cc { get; set; } = ""; public string Bcc { get; set; } = ""; public string Subject { get; set; } = "";
    public string Text { get; set; } = ""; public List<DraftRun> Runs { get; set; } = new(); public bool Plain { get; set; }
    public List<DraftFile> Files { get; set; } = new();
    public string? InReplyTo { get; set; } public List<string> References { get; set; } = new();
    /// <summary>The message this answers ("account/folder/number"), to mark it as answered.</summary>
    public string? Answers { get; set; }
    /// <summary>The copy in the server's Drafts folder that this replaces.</summary>
    public uint? ServerUid { get; set; } public uint ServerValidity { get; set; }
    internal MailKit.UniqueId? OnServer { get => ServerUid is { } u ? new MailKit.UniqueId(ServerValidity, u) : null; set { ServerUid = value?.Id; ServerValidity = value?.Validity ?? 0; } }
    /// <summary>Changed since it was last saved with the server (or never saved there).</summary>
    public bool Unsaved { get; set; }
    /// <summary>Its window was open: it opens again with the app.</summary>
    public bool Open { get; set; }
    /// <summary>It was on its way out when it was last kept: it may have been sent.</summary>
    public bool Sending { get; set; }
    public DateTimeOffset Changed { get; set; }
    /// <summary>On its way out (see <see cref="Outbox"/>), when it goes, and what stopped it.</summary>
    public MailOut Out { get; set; } public DateTimeOffset? SendAt { get; set; } public bool Later { get; set; } public string? Why { get; set; }
    /// <summary>Set once, so a copy that already went out can be recognised.</summary>
    public string? MessageId { get; set; }
    /// <summary>Tell me when nobody answered after this many days (0: don't).</summary>
    public int FollowDays { get; set; }
    /// <summary>The answer to an invitation, for the sender's calendar.</summary>
    public string? Calendar { get; set; }
    /// <summary>The original, cleaned, with its own looks, and the line above it; it goes below what's written.</summary>
    public string? QuoteHtml { get; set; } public string QuoteText { get; set; } = ""; public string QuoteHead { get; set; } = ""; public bool QuoteForward { get; set; }
    internal RichText Body { get => new(Text, Runs.Select(r => new RichRun(r.Length, (Ink)r.Ink, r.Link, r.Color, r.Size)).ToList()); set { Text = value.Text; Runs = Keep(value); } }
    internal static List<DraftRun> Keep(RichText t) => t.Runs.Select(r => new DraftRun { Length = r.Length, Ink = (byte)r.Ink, Link = r.Link, Color = r.Color, Size = r.Size }).ToList();
    /// <summary>A redirected message: the original as it came. It goes on unchanged to <see cref="To"/>, with who sent it on and when above it.</summary>
    public DraftFile? Original { get; set; }
    /// <summary>Where the id stands that this copy is recognised by.</summary>
    internal string IdField => Original is null ? "Message-ID" : "Resent-Message-ID";
    internal string About => Original is not null ? "Redirected: " + (Subject.Length > 0 ? Subject : "(no subject)") : Subject.Length > 0 ? Subject : To.Length > 0 ? "To " + To : "(no subject)";
}
public sealed class DraftRun { public int Length { get; set; } public byte Ink { get; set; } public string? Link { get; set; } public byte Color { get; set; } public byte Size { get; set; } }
/// <summary>An attached file: a copy of ours, so it's still there when the original moved.</summary>
public sealed class DraftFile { public string Name { get; set; } = ""; public string Kept { get; set; } = ""; public long Size { get; set; } /// <summary>A picture in the text: the name the text calls it by.</summary>
    public string? Cid { get; set; } }

/// <summary>
/// Messages being written, each in a file of its own beside the settings (only this user can read them). Written a moment
/// after every change, beside and then in place, one after the other, so a crash or an empty battery costs a second of typing at most.
/// </summary>
static class Drafts
{
    static string Folder => Path.Combine(AppHost.DataDir(MailApp.Info), "Drafts"); static string At(string id) => Path.Combine(Folder, id + ".json"); static string Files(string id) => Path.Combine(Folder, id);
    static Task _line = Task.CompletedTask; static readonly HashSet<string> _gone = new(); static readonly object _gate = new();
    /// <summary>A draft came or went.</summary>
    public static event Action? Changed;
    const UnixFileMode Mine = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public static List<Draft> All()
    {
        var l = new List<Draft>(); if (!Directory.Exists(Folder)) return l;
        foreach (var f in Directory.EnumerateFiles(Folder, "*.json")) try { if (JsonSerializer.Deserialize<Draft>(File.ReadAllBytes(f), AppHost.Json) is { } d && d.Id == Path.GetFileNameWithoutExtension(f)) l.Add(d); } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { Log.Warn("Draft: " + e.GetType().Name); try { File.Copy(f, f + ".broken", true); } catch (IOException) { } }
        try { var known = l.Select(d => d.Id).ToHashSet(); foreach (var f in Directory.EnumerateDirectories(Folder)) if (!known.Contains(Path.GetFileName(f)) && !File.Exists(f + ".json") && DateTime.UtcNow - Directory.GetCreationTimeUtc(f) > TimeSpan.FromDays(1)) Directory.Delete(f, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Drafts: " + e.Message); } // files of a message that was never changed
        return l.OrderByDescending(d => d.Changed).ToList();
    }
    static Task Line(Action a) { lock (_gate) return _line = _line.ContinueWith(_ => a(), TaskScheduler.Default); }
    /// <summary>Keeps this state. Fails with the reason (a full disk), so the window can say so.</summary>
    public static async Task Keep(Draft d)
    {
        d.Changed = DateTimeOffset.Now; var data = JsonSerializer.SerializeToUtf8Bytes(d, AppHost.Json); bool first = false;
        await Line(() => { lock (_gone) if (_gone.Contains(d.Id)) return; Directory.CreateDirectory(Folder, Mine | UnixFileMode.UserExecute); var p = At(d.Id); first = !File.Exists(p); var t = p + ".new"; using (var f = new FileStream(t, new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, UnixCreateMode = Mine })) { f.Write(data); f.Flush(true); } File.Move(t, p, true); }); if (first) Changed?.Invoke();
    }
    internal static void Tell() => Changed?.Invoke();
    /// <summary>Waits for what's being written (quitting).</summary>
    public static void Finish() { Task t; lock (_gate) t = _line; try { t.Wait(4000); } catch (AggregateException) { } }
    /// <summary>It's sent, with the server, or thrown away.</summary>
    public static async Task Drop(string id) { lock (_gone) _gone.Add(id); await Line(() => { try { File.Delete(At(id)); if (Directory.Exists(Files(id))) Directory.Delete(Files(id), true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Draft: " + e.Message); } }); Changed?.Invoke(); }
    /// <summary>Takes a copy of a file into the draft.</summary>
    public static async Task<DraftFile> Take(string id, string name, Func<Stream, Task> fill) => await Task.Run(async () =>
    {
        Directory.CreateDirectory(Files(id), Mine | UnixFileMode.UserExecute); var p = Path.Combine(Files(id), Guid.NewGuid().ToString("N")); try { await using (var f = new FileStream(p, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = Mine })) await fill(f); } catch { File.Delete(p); throw; }
        return new DraftFile { Name = name, Kept = p, Size = new FileInfo(p).Length };
    });
    public static void Remove(DraftFile f) => _ = Line(() => { try { File.Delete(f.Kept); } catch (IOException) { } });

    internal const string OriginalMark = "<div class=\"arctolite-original-";
    internal static string NewId(string address) { int at = address.LastIndexOf('@'); return MimeKit.Utils.MimeUtils.GenerateMessageId(at > 0 ? address[(at + 1)..] : "localhost"); }
    /// <summary>The message as it goes out. Reads the attached files: not on the UI thread.</summary>
    public static MimeMessage Build(Draft d, MailAccount a, string? messageId = null)
    {
        if (d.Original is { } original) return Onward(d, a, original.Kept); var m = new MimeMessage(); var (name, address) = Sender(d, a); m.From.Add(new MailboxAddress(name, address)); if ((messageId ?? d.MessageId) is { } known) m.MessageId = known; else m.MessageId = NewId(address); // (never this Mac's name)
        void Add(InternetAddressList l, string s) { foreach (var x in MailText.SplitAddresses(s)) l.Add(One(x)); } Add(m.To, d.To); Add(m.Cc, d.Cc); Add(m.Bcc, d.Bcc); m.Subject = MailSafe.Line(d.Subject, 2000); if (d.InReplyTo is { Length: > 0 } r) m.InReplyTo = r; foreach (var x in d.References.TakeLast(50)) m.References.Add(x);
        var b = new BodyBuilder(); string quote = ""; if (d.QuoteHtml is not null) quote = d.QuoteForward ? d.QuoteHead + "\n" + d.QuoteText.TrimEnd() + "\n" : MailText.QuotePlain(d.QuoteText, d.QuoteHead).TrimStart('\n');
        if (d.Plain) b.TextBody = d.Text + (quote.Length > 0 ? "\n" + quote : ""); else
        {
            b.TextBody = d.Body.ToPlain() + (quote.Length > 0 ? "\n" + quote : ""); var below = d.QuoteHtml is null ? "" : "<div><br></div>" + OriginalMark + (d.QuoteForward ? "forward" : "reply") + "\">" + HtmlText.Escape(d.QuoteHead).Replace("\n", "<br>") + "</div><!--/head-->" + (d.QuoteForward ? "<div>" + d.QuoteHtml + "</div>" : "<blockquote type=\"cite\" style=\"margin:0 0 0 .8ex;border-left:2px solid #ccc;padding-left:1ex\">" + d.QuoteHtml + "</blockquote>");
            b.HtmlBody = "<html><head><meta charset=\"utf-8\"></head><body style=\"font-family:-apple-system,Segoe UI,Helvetica,Arial,sans-serif;font-size:15px\">" + d.Body.ToHtml() + below + "</body></html>";
            foreach (var f in d.Files) if (f.Cid is { } cid && b.HtmlBody.Contains("cid:" + cid, StringComparison.Ordinal)) { var p = b.LinkedResources.Add(f.Name, File.ReadAllBytes(f.Kept), ContentType.Parse(MimeTypes.GetMimeType(f.Name))); p.ContentId = cid; }
        }
        foreach (var f in d.Files) if (f.Cid is null) b.Attachments.Add(f.Name, File.ReadAllBytes(f.Kept), ContentType.Parse(MimeTypes.GetMimeType(f.Name))); m.Body = b.ToMessageBody();
        if (d.Calendar is { } ics)
        {
            // (An invitation goes out in the sender's name, to the people the message goes to now.)
            var asks = ics.Contains("METHOD:REQUEST", StringComparison.Ordinal) && Invites.Read(ics) is { } i ? i.Event : null; if (asks is not null) ics = Arctolite.Core.Apps.Calendar.IcsWriter.Request(asks, address, name, m.To.Mailboxes.Select(x => (x, false)).Concat(m.Cc.Mailboxes.Select(x => (x, true))).DistinctBy(x => x.x.Address.ToLowerInvariant()).Select(x => new Arctolite.Core.Apps.Calendar.Invitee { Email = x.x.Address, Name = x.x.Name ?? "", Optional = x.Item2 }));
            var t = new TextPart("calendar") { Text = ics }; t.ContentType.Charset = "utf-8"; t.ContentType.Parameters["method"] = asks is null ? "REPLY" : "REQUEST"; MimeEntity With(MimeEntity b) { if (b is MultipartAlternative a) { a.Add(t); return a; } return new MultipartAlternative { b, t }; } if (m.Body is Multipart { Count: > 0 } all && all.ContentType.IsMimeType("multipart", "mixed")) { var words = all[0]; all.RemoveAt(0); all.Insert(0, With(words)); } else m.Body = With(m.Body);
        } return m;
    }
    /// <summary>The original with the "Resent" lines on top (RFC 5322, 3.6.6); nothing below them is touched.</summary>
    static MimeMessage Onward(Draft d, MailAccount a, string file)
    {
        MimeMessage m; using (var s = File.OpenRead(file)) m = MimeMessage.Load(s); var (from, to) = Envelope(d, a); int i = 0; void H(string field, string value) => m.Headers.Insert(i++, new Header(System.Text.Encoding.UTF8, field, value));
        H("Resent-Date", MimeKit.Utils.DateUtils.FormatDate(DateTimeOffset.Now)); H("Resent-From", from.ToString()); H("Resent-To", string.Join(", ", to.Select(x => x.ToString()))); H("Resent-Message-ID", "<" + (d.MessageId ??= NewId(from.Address)) + ">"); return m;
    }
    /// <summary>Who a redirected message goes to. Never read from the message: an earlier redirect may stand in it.</summary>
    internal static (MailboxAddress From, List<MailboxAddress> To) Envelope(Draft d, MailAccount a) { var (name, address) = Sender(d, a); return (new MailboxAddress(name, address), MailText.SplitAddresses(d.To).Select(One).ToList()); }
    /// <summary>The account's own address, or the other one chosen for this message (as long as the account still has it).</summary>
    internal static (string? Name, string Address) Sender(Draft d, MailAccount a) { var own = MailSetup.From(a); if (d.As is not { Length: > 0 } alias || MailAlias.Find(a, alias) is not { } s) return own; var m = One(s); return (string.IsNullOrEmpty(m.Name) ? own.Name : m.Name, m.Address); }
    /// <summary>"Anna &lt;anna@example.com&gt;" or the address alone.</summary>
    static MailboxAddress One(string s) { if (MailboxAddress.TryParse(s, out var m) && m.Address.Contains('@')) return m; var a = MailText.Address(s); int lt = s.IndexOf('<'); return new MailboxAddress(lt > 0 ? s[..lt].Trim().Trim('"') : null, a); }
}
