#pragma warning disable CA1416 // file permissions: this only ever runs on macOS
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Mail;
using Arctolite.Services;
using MimeKit;

namespace Arctolite.UI.Apps.Mail;

/// <summary>What a stranger wrote, made safe to show or to use as a file name; and what is odd about it. Nothing here goes online.</summary>
static partial class MailSafe
{
    /// <summary>Characters that turn text around, hide it or aren't visible at all.</summary>
    static bool Tricky(char c) => char.IsControl(c) || c is '\u00AD' or '\u034F' or '\u061C' or '\u115F' or '\u1160' or '\u3164' or '\uFEFF' or '\uFFA0' or (>= '\u200B' and <= '\u200F') or (>= '\u2028' and <= '\u202E') or (>= '\u2060' and <= '\u206F') or (>= '\uFFF9' and <= '\uFFFB');

    /// <summary>A name or subject on one line, without anything that could make it look like something else.</summary>
    public static string Line(string? s, int max = 500)
    {
        if (string.IsNullOrEmpty(s)) return ""; var b = new StringBuilder(Math.Min(s.Length, max));
        foreach (var c in s) { if (b.Length >= max) { b.Append('…'); break; } if (c is '\t' or '\r' or '\n' or '\u2028' or '\u2029') { if (b.Length > 0 && b[^1] != ' ') b.Append(' '); } else if (c == '\u200D' || !Tricky(c)) b.Append(c); } // (the joiner holds emoji families together)
        return b.ToString().Trim();
    }

    /// <summary>A file name without folders, hidden characters or a leading dot. Its real ending always stays.</summary>
    public static string FileName(string? name)
    {
        var s = (name ?? "").Normalize(NormalizationForm.FormC); s = s[(s.LastIndexOfAny(['/', '\\']) + 1)..]; var b = new StringBuilder();
        foreach (var c in s) if (c != '\u200D' && !Tricky(c)) b.Append(c is ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : c); // (names other systems and shared folders can keep, too)
        s = b.ToString().Trim().TrimStart('.', ' ').TrimEnd('.', ' '); if (s.Length == 0) return "attachment"; var ext = Path.GetExtension(s); if (ext.Length > 20) ext = ""; var stem = s[..^ext.Length];
        while (stem.Length > 1 && Encoding.UTF8.GetByteCount(stem) + ext.Length * 3 > 200) stem = stem[..^(char.IsLowSurrogate(stem[^1]) ? 2 : 1)]; return stem.TrimEnd() + ext;
    }
    public static string FileName(MimeEntity e) => e is MessagePart mp ? FileName((Line(mp.Message?.Subject, 100) is { Length: > 0 } s ? s.Replace('/', '-').Replace('\\', '-') : "message") + ".eml") : FileName(e.ContentDisposition?.FileName ?? e.ContentType?.Name ?? (e.ContentType is { } t && MimeTypes.TryGetExtension(t.MimeType, out var x) ? "attachment" + x : "attachment"));
    /// <summary>A path in the folder that nothing has yet.</summary>
    public static string Free(string folder, string name) { var p = Path.Combine(folder, name); for (int i = 2; Path.Exists(p); i++) p = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} {i}{Path.GetExtension(name)}"); return p; }

    /// <summary>Files that can run something, change the Mac's settings, or pose as a web page asking for a password.</summary>
    [GeneratedRegex(@"\.(app|pkg|mpkg|dmg|command|tool|terminal|sh|bash|zsh|csh|ksh|fish|scpt|scptd|applescript|osax|workflow|action|shortcut|jar|jnlp|webloc|inetloc|fileloc|url|mobileconfig|provisionprofile|prefpane|kext|plugin|bundle|dylib|saver|qlgenerator|py|pyc|rb|pl|php|js|jse|html?|xhtml|shtml|mht|mhtml|webarchive|svg|exe|com|bat|cmd|scr|pif|msi|msp|msix|appx|vbs|vbe|wsf|wsh|ps1|hta|lnk|reg|cpl|dll|iso|img|vhdx?|chm|docm|dotm|xlsm|xltm|xlam|xll|pptm|potm|ppam|one)$", RegexOptions.IgnoreCase)] private static partial Regex RiskyRx();
    public static bool Risky(string name) => RiskyRx().IsMatch(name);
    public static string Size(long n) => n < 1024 ? $"{n} bytes" : n < 1024 * 1024 ? $"{n / 1024.0:0} KB" : $"{n / 1024.0 / 1024.0:0.0} MB";

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)] private static partial int setxattr(string path, string name, byte[] value, nuint size, uint position, int options);
    /// <summary>Writes a file that came by mail: new, never runnable, and marked the way browsers mark downloads, so macOS checks it before it opens.</summary>
    public static async Task Write(string path, Func<Stream, Task> fill)
    {
        var t = Path.Combine(Path.GetDirectoryName(path)!, "." + Guid.NewGuid().ToString("N")[..12] + ".part"); try
        {
            await using (var f = new FileStream(t, new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead })) await fill(f);
            var mark = Encoding.ASCII.GetBytes($"0081;{DateTimeOffset.UtcNow.ToUnixTimeSeconds():x8};Arctolite Mail;"); if (setxattr(t, "com.apple.quarantine", mark, (nuint)mark.Length, 0, 0) != 0) Log.Note("A saved attachment couldn't be marked as downloaded (this disk has no room for marks)."); File.Move(t, path, true);
        }
        catch { try { File.Delete(t); } catch (IOException) { } throw; }
    }
    public static Task Write(string path, MimeEntity e) => Task.Run(() => Write(path, async f => { if (e is MessagePart { Message: { } m }) await m.WriteToAsync(f); else if (e is MimePart { Content: { } c }) await c.DecodeToAsync(f); }));

    [GeneratedRegex(@"[^\s@<>()""',;:]+@[^\s@<>()""',;:]+\.[\p{L}]{2,}")] private static partial Regex AddressIn();
    /// <summary>Who it says it's from. A name that shows another address than the real one isn't used.</summary>
    public static string Sender(string? name, string? address) { var n = Line(name, 120); var a = Line(address, 200); return n.Length == 0 || NameLies(n, a) ? a : n; }
    static bool NameLies(string name, string address) => AddressIn().Match(name.Replace("＠", "@").Replace("﹫", "@")) is { Success: true } m && !m.Value.TrimEnd('.').Equals(address, StringComparison.OrdinalIgnoreCase);

    /// <summary>What the reader should know about the sender, or null.</summary>
    public static string? Odd(MimeMessage m)
    {
        var from = m.From.Mailboxes.FirstOrDefault(); if (from is null) return "This message doesn't say who sent it."; var say = new List<string>(); var a = Line(from.Address, 200);
        if (NameLies(Line(from.Name), a)) say.Add($"The sender's name shows a different address. It really came from {a}."); else if (from.Name is { } n && n.Any(c => c != '\u200D' && Tricky(c))) say.Add("The sender's name has hidden characters in it.");
        if (Host(a) is { } h && h.Any(c => c > 127) || Host(a)?.Contains("xn--") == true) say.Add($"The address uses unusual letters: {Ascii(Host(a)!)}.");
        if (m.From.Mailboxes.Count() > 1) say.Add("It names more than one sender.");
        if (m.ReplyTo.Mailboxes.FirstOrDefault() is { } r && Host(r.Address) is { } rh && Host(a) is { } fh && !Same(rh, fh)) say.Add($"Replies go somewhere else: {Line(r.Address, 200)}."); return say.Count == 0 ? null : string.Join(" ", say);
    }
    static string? Host(string address) { int i = address.LastIndexOf('@'); return i < 0 ? null : address[(i + 1)..].Trim().TrimEnd('.').ToLowerInvariant(); }
    static string Ascii(string host) { try { return new IdnMapping().GetAscii(host); } catch (ArgumentException) { return host; } }
    /// <summary>The same site, going by its last two or three parts.</summary>
    static bool Same(string a, string b) { static string Root(string h) { var p = h.Split('.'); int n = p.Length > 2 && p[^1].Length == 2 && p[^2].Length <= 3 ? 3 : 2; return string.Join('.', p[^Math.Min(n, p.Length)..]); } return Root(a) == Root(b); }

    [GeneratedRegex(@"^\s*(?:https?://)?(?:[^\s/@]*@)?((?:[\p{L}\p{N}-]+\.)+[\p{L}]{2,})(?:[:/?#]\S*)?\s*$", RegexOptions.IgnoreCase)] private static partial Regex LooksLikeAddress();
    /// <summary>Where a link really goes: the whole address with the host in plain letters, the host alone, and a warning when the words on it say something else.</summary>
    public static (string Address, string Host, string? Warning)? Link(string url, string? words)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || u.Host.Length == 0) return null; var host = u.IdnHost; var plain = new UriBuilder(u) { Host = host, UserName = "", Password = "" }.Uri.AbsoluteUri; string? w = null;
        if (words is not null && LooksLikeAddress().Match(Line(words, 300)) is { Success: true } m && !Same(Ascii(m.Groups[1].Value.ToLowerInvariant()), host)) w = $"The link's text says {m.Groups[1].Value}, but it goes to {host}.";
        else if (host.Contains("xn--", StringComparison.Ordinal)) w = "This address uses letters that can look like others."; else if (u.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6) w = "This address is a number instead of a name, which ordinary sites don't use."; else if (u.UserInfo.Length > 0) w = "The address had a name in front of the real site, a common trick. It has been left out.";
        return (plain, host, w);
    }
}

/// <summary>The old character sets (Windows-1252, KOI8-R, Big5, …): .NET must know them before MimeKit looks for them the first time, or such letters come out as wrong signs.</summary>
static class OldLetters
{
#pragma warning disable CA2255
    [System.Runtime.CompilerServices.ModuleInitializer] internal static void Know() => System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
#pragma warning restore CA2255
}
