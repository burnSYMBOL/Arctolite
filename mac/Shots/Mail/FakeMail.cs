using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;

/// <summary>A small IMAP and SMTP server on 127.0.0.1 for the checks. It knows just what Mail asks for, and can misbehave on request.</summary>
sealed partial class FakeMail : IDisposable
{
    public sealed class Msg { public uint Uid; public byte[] Raw = []; public HashSet<string> Flags = new(StringComparer.OrdinalIgnoreCase); public DateTimeOffset At; public ulong Mod; MimeMessage? _m; public MimeMessage M { get { if (_m is null) try { _m = MimeMessage.Load(new MemoryStream(Raw)); } catch (FormatException) { _m = new MimeMessage(); _m.Headers.Clear(); } return _m; } } }
    public sealed class Box { public string Name = "", Use = ""; public uint Validity = 1000, Next = 1; public List<Msg> All = new(); public ulong Mod = 1; }
    readonly TcpListener _imap = new(IPAddress.Loopback, 0), _smtp = new(IPAddress.Loopback, 0); readonly CancellationTokenSource _stop = new(); readonly ConcurrentDictionary<Session, byte> _open = new(); readonly object _gate = new();
    public int Port => ((IPEndPoint)_imap.LocalEndpoint).Port; public int SmtpPort => ((IPEndPoint)_smtp.LocalEndpoint).Port;
    public string User = "me@example.com", Password = "right-pw"; public bool Idle = true, Move = true, UidPlus = true, CondStore = true, Refuse, DropNextSmtpData, FailSmtp, LaterSmtp, FailAppend, HangBody, RefuseAfterCut; /// <summary>The line breaks before this command is done ("MOVE"), or after it, before the answer ("MOVE!").</summary>
    public string? CutAt; /// <summary>Messages with this in their subject can't be moved; flags can't be set at all.</summary>
    public string? NoMove; public bool NoStore; public readonly List<Box> Boxes = new(); public readonly ConcurrentQueue<string> Log = new(); public readonly ConcurrentQueue<(string From, string[] To, byte[] Raw)> Sent = new(); public int Logins;
    public int Idling => _open.Keys.Count(s => s.Idling); public int Connections => _open.Count;

    public FakeMail() { foreach (var (n, u) in new[] { ("INBOX", ""), ("Drafts", "\\Drafts"), ("Sent", "\\Sent"), ("Junk", "\\Junk"), ("Trash", "\\Trash"), ("Archive", "\\Archive"), ("Projects", ""), ("Projects/Boat", "") }) Boxes.Add(new Box { Name = n, Use = u }); _imap.Start(); _smtp.Start(); _ = Accept(_imap, c => new Session(this, c).Run()); _ = Accept(_smtp, Smtp); }
    async Task Accept(TcpListener l, Func<TcpClient, Task> run) { try { while (true) { var c = await l.AcceptTcpClientAsync(_stop.Token); if (Refuse) { c.Close(); continue; } _ = Task.Run(async () => { try { await run(c); } catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException or OperationCanceledException) { } catch (Exception e) { Console.WriteLine("FAIL fake server: " + e); } finally { c.Dispose(); } }); } } catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { } }
    public void Dispose() { _stop.Cancel(); _imap.Stop(); _smtp.Stop(); DropAll(); }
    /// <summary>Cuts every connection, as sleep or a lost network does.</summary>
    public void DropAll() { foreach (var s in _open.Keys) s.Cut(); }
    public Box this[string name] => Boxes.First(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public Msg Put(string box, byte[] raw, DateTimeOffset at, params string[] flags) { Msg m; lock (_gate) { var b = this[box]; m = new Msg { Uid = b.Next++, Raw = raw, At = at, Mod = ++b.Mod }; foreach (var f in flags) m.Flags.Add(f); b.All.Add(m); } foreach (var s in _open.Keys) s.Changed(this[box]); return m; }
    public Msg Put(string box, MimeMessage m, params string[] flags) { using var s = new MemoryStream(); m.WriteTo(s); return Put(box, s.ToArray(), m.Date, flags); }
    public static MimeMessage Mail(string from, string subject, string text, string? html = null, DateTimeOffset? at = null, string to = "Me <me@example.com>") { var m = new MimeMessage(); m.From.Add(MailboxAddress.Parse(from)); m.To.Add(MailboxAddress.Parse(to)); m.Subject = subject; m.Date = at ?? DateTimeOffset.Now; m.MessageId = Guid.NewGuid().ToString("N") + "@example.com"; m.Body = new BodyBuilder { TextBody = text, HtmlBody = html }.ToMessageBody(); return m; }

    // ───────── IMAP ─────────
    sealed partial class Session(FakeMail f, TcpClient c)
    {
        readonly NetworkStream _s = c.GetStream(); readonly SemaphoreSlim _w = new(1); Box? _box; int _known; public volatile bool Idling; readonly byte[] _buf = new byte[65536]; int _at, _len;
        public void Cut() { try { c.Client.Close(0); } catch (Exception) { } }
        async Task Out(string s) => await Out(Encoding.Latin1.GetBytes(s + "\r\n")); async Task Out(byte[] b) { await _w.WaitAsync(); try { await _s.WriteAsync(b); } finally { _w.Release(); } }
        async Task<int> Byte() { if (_at == _len) { _at = 0; _len = await _s.ReadAsync(_buf); if (_len == 0) return -1; } return _buf[_at++]; }
        async Task<string?> Line() { var b = new List<byte>(); while (true) { int x = await Byte(); if (x < 0) return null; if (x == '\n') break; if (x != '\r') b.Add((byte)x); } return Encoding.Latin1.GetString(b.ToArray()); }
        async Task<string?> Command(List<byte[]> lits) { var s = new StringBuilder(); while (true) { var l = await Line(); if (l is null) return null; var m = Lit().Match(l); if (!m.Success) return s.Append(l).ToString(); s.Append(l, 0, m.Index).Append('\u0001'); int n = int.Parse(m.Groups[1].Value); if (!m.Groups[2].Success) await Out("+ go on"); var b = new byte[n]; for (int i = 0; i < n; i++) b[i] = (byte)await Byte(); lits.Add(b); } }
        [GeneratedRegex(@"\{(\d+)(\+)?\}$")] private static partial Regex Lit();
        public async void Changed(Box b) { if (!Idling || b != _box) return; try { int n; lock (f._gate) n = b.All.Count; _known = n; await Out($"* {n} EXISTS"); } catch (Exception) { } }
        string Caps => "IMAP4rev1 NAMESPACE SPECIAL-USE LITERAL+ AUTH=PLAIN" + (f.Idle ? " IDLE" : "") + (f.Move ? " MOVE" : "") + (f.UidPlus ? " UIDPLUS" : "") + (f.CondStore ? " CONDSTORE ENABLE" : "");
        static string Q(string? s) => s is null ? "NIL" : s.Any(ch => ch > 126 || ch < 32 || ch is '"' or '\\') ? "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "") + "\"" : "\"" + s + "\"";

        public async Task Run()
        {
            f._open[this] = 0; try
            {
                await Out($"* OK [CAPABILITY {Caps}] ready"); while (true)
                {
                    var lits = new List<byte[]>(); var line = await Command(lits); if (line is null) return; f.Log.Enqueue(line.StartsWith("A") && line.Contains("AUTHENTICATE") ? "AUTHENTICATE" : line); var p = line.Split(' ', 3); if (p.Length < 2) continue; string tag = p[0], cmd = p[1].ToUpperInvariant(), rest = p.Length > 2 ? p[2] : ""; bool uid = false; if (cmd == "UID") { uid = true; var q = rest.Split(' ', 2); cmd = q[0].ToUpperInvariant(); rest = q[1]; }
                    if (f.CutAt == cmd) { f.CutAt = null; f.Refuse |= f.RefuseAfterCut; Cut(); return; }
                    switch (cmd)
                    {
                        case "CAPABILITY": await Out("* CAPABILITY " + Caps); await Out(tag + " OK done"); break; case "NOOP": case "CHECK": await News(); await Out(tag + " OK done"); break; case "LOGOUT": await Out("* BYE"); await Out(tag + " OK bye"); return; case "ENABLE": await Out("* ENABLED CONDSTORE"); await Out(tag + " OK"); break;
                        case "AUTHENTICATE": { var q = rest.Split(' '); var x = q.Length > 1 ? q[1] : null; if (x is null) { await Out("+ "); x = await Line(); } var who = Encoding.UTF8.GetString(Convert.FromBase64String(x!)).Split('\0'); if (who[^2] == f.User && who[^1] == f.Password) { Interlocked.Increment(ref f.Logins); await Out($"{tag} OK [CAPABILITY {Caps}] in"); } else await Out(tag + " NO [AUTHENTICATIONFAILED] wrong password"); break; }
                        case "NAMESPACE": await Out("* NAMESPACE ((\"\" \"/\")) NIL NIL"); await Out(tag + " OK"); break;
                        case "LIST": case "LSUB": { var pat = Args(rest, lits)[^1].Trim('"'); if (rest.Contains("RETURN", StringComparison.OrdinalIgnoreCase) && Regex.Match(rest, "\"([^\"]*)\" RETURN|\"\" (\\S+) RETURN") is { Success: true } mm) pat = (mm.Groups[1].Value + mm.Groups[2].Value).Trim('"'); if (pat == "") await Out("* LIST (\\NoSelect) \"/\" \"\""); else foreach (var b in f.Boxes.Where(b => pat is "*" or "%" ? pat == "*" || !b.Name.Contains('/') : pat.EndsWith("/%") || pat.EndsWith("/*") ? b.Name.StartsWith(pat[..^1]) : b.Name.Equals(pat, StringComparison.OrdinalIgnoreCase)).ToList()) await Out($"* {cmd} ({(b.Use.Length > 0 ? b.Use + " " : "")}{(f.Boxes.Any(x => x.Name.StartsWith(b.Name + "/")) ? "\\HasChildren" : "\\HasNoChildren")}) \"/\" {Q(b.Name)}"); await Out(tag + " OK"); break; }
                        case "STATUS": { var b = f.Boxes.FirstOrDefault(x => x.Name.Equals(Args(rest, lits)[0], StringComparison.OrdinalIgnoreCase)); if (b is null) { await Out(tag + " NO no such box"); break; } int un, n; lock (f._gate) { n = b.All.Count; un = b.All.Count(m => !m.Flags.Contains("\\Seen")); } await Out($"* STATUS {Q(b.Name)} (MESSAGES {n} UNSEEN {un} UIDNEXT {b.Next} UIDVALIDITY {b.Validity})"); await Out(tag + " OK"); break; }
                        case "SELECT": case "EXAMINE": { _box = f.Boxes.FirstOrDefault(x => x.Name.Equals(Args(rest, lits)[0], StringComparison.OrdinalIgnoreCase)); if (_box is null) { await Out(tag + " NO no such box"); break; } _known = _box.All.Count; await Out("* FLAGS (\\Seen \\Answered \\Flagged \\Deleted \\Draft)"); await Out($"* {_known} EXISTS"); await Out("* 0 RECENT"); await Out($"* OK [UIDVALIDITY {_box.Validity}]"); await Out($"* OK [UIDNEXT {_box.Next}]"); await Out("* OK [PERMANENTFLAGS (\\Seen \\Answered \\Flagged \\Deleted \\Draft \\*)]"); if (f.CondStore) await Out($"* OK [HIGHESTMODSEQ {_box.Mod}]"); await Out($"{tag} OK [{(cmd == "SELECT" ? "READ-WRITE" : "READ-ONLY")}] open"); break; }
                        case "CLOSE": case "UNSELECT": if (cmd == "CLOSE") lock (f._gate) _box?.All.RemoveAll(m => m.Flags.Contains("\\Deleted")); _box = null; await Out(tag + " OK"); break;
                        case "IDLE": Idling = true; await Out("+ idling"); await News(); await Line(); Idling = false; await Out(tag + " OK"); break;
                        case "FETCH": await Fetch(tag, rest, uid); break; case "STORE": if (f.NoStore) { await Out(tag + " NO read only today"); break; } await Store(tag, rest, uid); break; case "SEARCH": await Search(tag, rest, uid, lits); break; case "EXPUNGE": await Expunge(uid ? rest : null); await Out(tag + " OK"); break;
                        case "COPY": case "MOVE": { var q = rest.Split(' ', 2); var to = f.Boxes.FirstOrDefault(x => x.Name.Equals(Args(q[1], lits)[0], StringComparison.OrdinalIgnoreCase)); if (to is null) { await Out(tag + " NO [TRYCREATE] no such box"); break; } var ms = Pick(q[0], uid); if (f.NoMove is { } nm && ms.Any(m => m.M.Subject.Contains(nm))) { await Out(tag + " NO not this one"); break; } var ids = new List<uint>(); lock (f._gate) foreach (var m in ms) { var n = new Msg { Uid = to.Next++, Raw = m.Raw, At = m.At, Mod = ++to.Mod, Flags = new(m.Flags, StringComparer.OrdinalIgnoreCase) }; to.All.Add(n); ids.Add(n.Uid); } var code = f.UidPlus && ms.Count > 0 ? $"[COPYUID {to.Validity} {string.Join(',', ms.Select(m => m.Uid))} {string.Join(',', ids)}] " : ""; if (f.CutAt == cmd + "!") { f.CutAt = null; f.Refuse |= f.RefuseAfterCut; if (cmd == "MOVE") lock (f._gate) _box!.All.RemoveAll(ms.Contains); Cut(); return; } if (cmd == "MOVE") { if (code != "") await Out("* OK " + code + "moved"); foreach (var m in ms) await Gone(m); await Out(tag + " OK done"); } else await Out($"{tag} OK {code}copied"); foreach (var s in f._open.Keys) s.Changed(to); break; }
                        case "CREATE": { var n = Args(rest, lits)[0].TrimEnd('/'); if (f.Boxes.Any(x => x.Name == n)) { await Out(tag + " NO there is one"); break; } f.Boxes.Add(new Box { Name = n }); await Out(tag + " OK"); break; } case "RENAME": { var q = Args(rest, lits); f[q[0]].Name = q[1]; await Out(tag + " OK"); break; } case "DELETE": { f.Boxes.Remove(f[Args(rest, lits)[0]]); await Out(tag + " OK"); break; } case "SUBSCRIBE": case "UNSUBSCRIBE": await Out(tag + " OK"); break;
                        case "APPEND": if (f.FailAppend) { await Out(tag + " NO disk full"); break; } { var name = Args(rest, lits)[0]; var fl = Regex.Match(rest, @"\(([^)]*)\)").Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries); var m = f.Put(name.TrimEnd('\u0001', ' '), lits[^1], DateTimeOffset.Now, fl); await Out(tag + (f.UidPlus ? $" OK [APPENDUID {f[name].Validity} {m.Uid}] kept" : " OK kept")); break; }
                        default: await Out(tag + " BAD what?"); break;
                    }
                }
            }
            finally { Idling = false; f._open.TryRemove(this, out _); }
        }
        static List<string> Args(string s, List<byte[]> lits) { var l = new List<string>(); int k = 0; foreach (Match m in Regex.Matches(s, "\"((?:[^\"\\\\]|\\\\.)*)\"|\u0001|[^\\s]+")) l.Add(m.Value == "\u0001" ? Encoding.UTF8.GetString(lits[k++]) : m.Value.StartsWith('"') ? m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\") : m.Value); return l; }
        async Task News() { if (_box is null) return; int n = _box.All.Count; if (n != _known) { _known = n; await Out($"* {n} EXISTS"); } }
        List<Msg> Pick(string set, bool uid) { lock (f._gate) { var all = _box!.All; uint max = all.Count == 0 ? 0 : uid ? all[^1].Uid : (uint)all.Count; bool In(uint v) { foreach (var part in set.Split(',')) { var r = part.Split(':'); uint a = r[0] == "*" ? max : uint.Parse(r[0]), b = r.Length == 1 ? a : r[1] == "*" ? max : uint.Parse(r[1]); if (a > b) (a, b) = (b, a); if (v >= a && v <= b) return true; } return false; } return all.Where((m, i) => In(uid ? m.Uid : (uint)(i + 1))).ToList(); } }
        async Task Gone(Msg m) { int i; lock (f._gate) { i = _box!.All.IndexOf(m); if (i < 0) return; _box.All.RemoveAt(i); _box.Mod++; } _known--; await Out($"* {i + 1} EXPUNGE"); }
        async Task Expunge(string? set) { var ms = (set is null ? _box!.All.ToList() : Pick(set, true)).Where(m => m.Flags.Contains("\\Deleted")).ToList(); foreach (var m in ms) await Gone(m); }
        async Task Store(string tag, string rest, bool uid)
        {
            var m = Regex.Match(rest, @"^(\S+) (?:\(UNCHANGEDSINCE \d+\) )?([+-]?)FLAGS(\.SILENT)? \(?([^)]*)\)?"); var fl = m.Groups[4].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries); foreach (var x in Pick(m.Groups[1].Value, uid)) { lock (f._gate) { foreach (var y in fl) if (m.Groups[2].Value == "-") x.Flags.Remove(y); else x.Flags.Add(y); x.Mod = ++_box!.Mod; } if (f.CondStore) await Out($"* {_box!.All.IndexOf(x) + 1} FETCH (UID {x.Uid} MODSEQ ({x.Mod}))"); } await Out(tag + " OK");
        }
        async Task Search(string tag, string rest, bool uid, List<byte[]> lits)
        {
            var a = Args(rest, lits); IEnumerable<Msg> r; lock (f._gate) r = _box!.All.ToList(); int i = a.FindIndex(x => x.Equals("HEADER", StringComparison.OrdinalIgnoreCase)); if (i >= 0) r = r.Where(m => m.M.Headers.Any(h => h.Field.Equals(a[i + 1], StringComparison.OrdinalIgnoreCase) && h.Value.Contains(a[i + 2]))); else if (a.FindIndex(x => x.Equals("BODY", StringComparison.OrdinalIgnoreCase)) is var b and >= 0) r = r.Where(m => Encoding.UTF8.GetString(m.Raw).Contains(a[b + 1].TrimEnd(')'), StringComparison.OrdinalIgnoreCase) || m.M.Subject.Contains(a[b + 1].TrimEnd(')'), StringComparison.OrdinalIgnoreCase)); else if (a.Any(x => x is "FROM" or "SUBJECT" or "UNSEEN" or "ALL" or "FLAGGED")) { for (int k = 0; k < a.Count; k++) { var v = k + 1 < a.Count ? a[k + 1].TrimEnd(')') : ""; if (a[k] == "FROM") r = r.Where(m => m.M.From.ToString().Contains(v, StringComparison.OrdinalIgnoreCase)); else if (a[k] == "SUBJECT") r = r.Where(m => m.M.Subject.Contains(v, StringComparison.OrdinalIgnoreCase)); else if (a[k] == "UNSEEN") r = r.Where(m => !m.Flags.Contains("\\Seen")); else if (a[k] == "FLAGGED") r = r.Where(m => m.Flags.Contains("\\Flagged")); } } else if (a.FindIndex(x => x.Equals("UID", StringComparison.OrdinalIgnoreCase)) is var u and >= 0) r = Pick(a[u + 1], true); else if (a.Count > 0 && char.IsDigit(a[^1][0])) r = Pick(a[^1], uid);
            if (a.Any(x => x.Equals("DELETED", StringComparison.OrdinalIgnoreCase))) { var not = a.FindIndex(x => x.Equals("NOT", StringComparison.OrdinalIgnoreCase)); var skip = not >= 0 && a[not + 1].Equals("UID", StringComparison.OrdinalIgnoreCase) ? Pick(a[not + 2], true) : []; lock (f._gate) r = _box!.All.Where(m => m.Flags.Contains("\\Deleted") && !skip.Contains(m)).ToList(); }
            await Out("* SEARCH" + string.Concat(r.Select(m => " " + (uid ? m.Uid : (uint)_box.All.IndexOf(m) + 1)))); await Out(tag + " OK");
        }

        async Task Fetch(string tag, string rest, bool uid)
        {
            var q = rest.Split(' ', 2); var what = q[1]; var since = Regex.Match(what, @"CHANGEDSINCE (\d+)"); foreach (var m in Pick(q[0], uid))
            {
                if (since.Success && m.Mod <= ulong.Parse(since.Groups[1].Value)) continue; var o = new MemoryStream(); void T(string s) => o.Write(Encoding.Latin1.GetBytes(s)); T($"* {_box!.All.IndexOf(m) + 1} FETCH (UID {m.Uid}"); if (what.Contains("FLAGS")) T($" FLAGS ({string.Join(' ', m.Flags)})"); if (since.Success || what.Contains("MODSEQ")) T($" MODSEQ ({m.Mod})"); if (what.Contains("INTERNALDATE")) T(" INTERNALDATE \"" + m.At.ToString("dd-MMM-yyyy HH:mm:ss ", CultureInfo.InvariantCulture) + m.At.ToString("zzz").Replace(":", "") + "\""); if (what.Contains("RFC822.SIZE")) T($" RFC822.SIZE {m.Raw.Length}");
                if (what.Contains("ENVELOPE")) T(" ENVELOPE " + Env(m.M)); if (what.Contains("BODYSTRUCTURE")) T(" BODYSTRUCTURE " + (m.M.Body is { } bd ? Struct(bd) : "(\"TEXT\" \"PLAIN\" NIL NIL NIL \"7BIT\" 0 0 NIL NIL NIL NIL)"));
                foreach (Match b in Regex.Matches(what, @"BODY(?:\.PEEK)?\[([^\]]*)\](?:<(\d+)\.(\d+)>)?")) { if (f.HangBody && b.Groups[1].Value == "") { await Out(o.ToArray().Concat(Encoding.Latin1.GetBytes($" BODY[] {{{m.Raw.Length}}}\r\n")).Concat(m.Raw.Take(20)).ToArray()); await Task.Delay(-1, f._stop.Token); } var d = Section(m, b.Groups[1].Value); var tail = ""; if (b.Groups[2].Success) { int from = int.Parse(b.Groups[2].Value), n = int.Parse(b.Groups[3].Value); d = d.Skip(from).Take(n).ToArray(); tail = $"<{from}>"; } T($" BODY[{b.Groups[1].Value}]{tail} {{{d.Length}}}\r\n"); o.Write(d); }
                T(")\r\n"); await Out(o.ToArray());
            } await Out(tag + " OK");
        }
        static string Env(MimeMessage m)
        {
            string H(string n) => m.Headers.FirstOrDefault(h => h.Field.Equals(n, StringComparison.OrdinalIgnoreCase)) is { } h ? Q(Encoding.Latin1.GetString(h.RawValue).Replace("\r\n", "").Trim()) : "NIL"; string A(InternetAddressList l) => l.Mailboxes.Any() ? "(" + string.Concat(l.Mailboxes.Select(a => { var e = Encoding.ASCII.GetString(Rfc2047(a.Name)); int at = a.Address.LastIndexOf('@'); return $"({(string.IsNullOrEmpty(a.Name) ? "NIL" : Q(e))} NIL {Q(at < 0 ? a.Address : a.Address[..at])} {Q(at < 0 ? "" : a.Address[(at + 1)..])})"; })) + ")" : "NIL"; return $"({H("Date")} {H("Subject")} {A(m.From)} {A(m.From)} {A(m.ReplyTo)} {A(m.To)} {A(m.Cc)} NIL {H("In-Reply-To")} {H("Message-Id")})";
            static byte[] Rfc2047(string? s) => MimeKit.Utils.Rfc2047.EncodePhrase(Encoding.UTF8, s ?? "");
        }
        static string Par(IEnumerable<Parameter> ps) => ps.Any() ? "(" + string.Join(' ', ps.Select(p => Q(p.Name) + " " + Q(Encoding.ASCII.GetString(Encoding.ASCII.GetBytes(p.Value))))) + ")" : "NIL"; static string Disp(MimeEntity e) => e.ContentDisposition is { } d ? $"({Q(d.Disposition)} {Par(d.Parameters)})" : "NIL";
        static string Struct(MimeEntity e, int deep = 0)
        {
            if (e is Multipart mp) return mp.Count == 0 || deep > 40 ? "(\"TEXT\" \"PLAIN\" NIL NIL NIL \"7BIT\" 0 0 NIL NIL NIL NIL)" : "(" + string.Concat(mp.Select(x => Struct(x, deep + 1))) + $" {Q(mp.ContentType.MediaSubtype.ToUpperInvariant())} {Par(mp.ContentType.Parameters)} NIL NIL NIL)"; var p = e as MimePart; long n = p?.Content?.Stream?.Length ?? 100; var enc = p?.ContentTransferEncoding switch { ContentEncoding.Base64 => "BASE64", ContentEncoding.QuotedPrintable => "QUOTED-PRINTABLE", ContentEncoding.EightBit => "8BIT", _ => "7BIT" };
            if (e is MessagePart) return $"(\"APPLICATION\" \"OCTET-STREAM\" NIL NIL NIL \"7BIT\" {n} NIL {Disp(e)} NIL NIL)"; return $"({Q(e.ContentType.MediaType.ToUpperInvariant())} {Q(e.ContentType.MediaSubtype.ToUpperInvariant())} {Par(e.ContentType.Parameters)} {Q(e.ContentId is { } id ? $"<{id}>" : null)} NIL {Q(enc)} {n}{(e.ContentType.IsMimeType("text", "*") ? " " + n / 60 : "")} NIL {Disp(e)} NIL NIL)";
        }
        static byte[] Section(Msg m, string s)
        {
            if (s == "") return m.Raw; if (s.StartsWith("HEADER")) { var o = new MemoryStream(); foreach (var h in m.M.Headers) if (!s.Contains("FIELDS") || s.Contains(h.Field, StringComparison.OrdinalIgnoreCase)) o.Write(Encoding.Latin1.GetBytes($"{h.Field}: {Encoding.Latin1.GetString(h.RawValue).Trim()}\r\n")); o.Write("\r\n"u8); return o.ToArray(); }
            MimeEntity? e = m.M.Body; if (e is not Multipart && s is "1" or "TEXT") { } else foreach (var x in s.Split('.')) { if (!int.TryParse(x, out var n)) break; e = e is Multipart mp && n <= mp.Count ? mp[n - 1] : e; } var r = new MemoryStream(); if (e is MimePart { Content: { } c }) { c.Stream.Position = 0; c.WriteTo(r); } return r.ToArray();
        }
    }

    // ───────── SMTP ─────────
    async Task Smtp(TcpClient c)
    {
        var s = c.GetStream(); var r = new StreamReader(s, Encoding.Latin1); async Task O(string t) => await s.WriteAsync(Encoding.Latin1.GetBytes(t + "\r\n")); await O("220 fake"); string from = ""; var to = new List<string>(); while (await r.ReadLineAsync(_stop.Token) is { } l)
        {
            var u = l.ToUpperInvariant(); if (u.StartsWith("EHLO")) { await O("250-fake\r\n250-8BITMIME\r\n250-SIZE 40000000\r\n250 AUTH PLAIN LOGIN"); } else if (u.StartsWith("AUTH PLAIN")) { var x = l.Length > 11 ? l[11..] : null; if (x is null) { await O("334 "); x = await r.ReadLineAsync(); } var who = Encoding.UTF8.GetString(Convert.FromBase64String(x!)).Split('\0'); await O(who[^2] == User && who[^1] == Password ? "235 in" : "535 5.7.8 wrong password"); }
            else if (u.StartsWith("MAIL FROM")) { from = Regex.Match(l, "<([^>]*)>").Groups[1].Value; await O(FailSmtp ? "550 mailbox full of cats" : LaterSmtp ? "451 come back later" : "250 ok"); } else if (u.StartsWith("RCPT TO")) { to.Add(Regex.Match(l, "<([^>]*)>").Groups[1].Value); await O("250 ok"); } else if (u == "DATA") { await O("354 go"); var b = new StringBuilder(); while (await r.ReadLineAsync() is { } x && x != ".") b.Append(x.StartsWith("..") ? x[1..] : x).Append("\r\n"); Sent.Enqueue((from, to.ToArray(), Encoding.Latin1.GetBytes(b.ToString()))); to.Clear(); if (DropNextSmtpData) { DropNextSmtpData = false; c.Client.Close(0); return; } await O("250 taken"); }
            else if (u == "QUIT") { await O("221 bye"); return; } else await O("250 ok");
        }
    }
}

/// <summary>Counts whatever a message manages to load: nothing may arrive until pictures are allowed.</summary>
sealed class Tracker : IDisposable
{
    readonly TcpListener _l = new(IPAddress.Loopback, 0); public readonly ConcurrentQueue<string> Hits = new(); public string Url => $"http://127.0.0.1:{((IPEndPoint)_l.LocalEndpoint).Port}"; static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
    public Tracker() { _l.Start(); _ = Run(); }
    async Task Run() { try { while (true) { var c = await _l.AcceptTcpClientAsync(); _ = Task.Run(async () => { try { using (c) { var s = c.GetStream(); var r = new StreamReader(s); var first = await r.ReadLineAsync(); var all = first; while (await r.ReadLineAsync() is { Length: > 0 } h) all += "\n" + h; Hits.Enqueue(all ?? ""); await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nSet-Cookie: id=1\r\nContent-Length: {Png.Length}\r\nConnection: close\r\n\r\n")); await s.WriteAsync(Png); } } catch (IOException) { } }); } } catch (Exception e) when (e is ObjectDisposedException or SocketException) { } }
    public void Dispose() => _l.Stop();
}
