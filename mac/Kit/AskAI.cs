#pragma warning disable CA1416 // file permissions: this only ever runs on macOS
using System.Text;
using System.Text.Json;

namespace Arctolite.Services;

/// <summary>What another app (or an "arctolite-ai:" address) wants to ask about. Everything is cleaned and cut to size.</summary>
public sealed record AskAbout(string Title, string Text, string Question, string? Url);

/// <summary>
/// "Ask Arctolite AI" from the other apps. The text goes through a small file in Arctolite's own folder, which Arctolite AI
/// deletes as soon as it has read it; the address only names that file. Nothing is asked by itself: it's put into the
/// question box, and the user sends it.
/// </summary>
public static class AskAI
{
    public const string Scheme = "arctolite-ai";
    /// <summary>Longest text, handed over in a file and in an address.</summary>
    public const int MaxText = 400_000, MaxInAddress = 8_000;
    static string Folder => Path.Combine(Storage.AppsRoot, "Handed over");

    /// <summary>Arctolite AI is on this Mac: only then the buttons show.</summary>
    public static bool Available => ArctoliteApps.Installed("ai");

    /// <summary>Opens Arctolite AI with this text attached and the question in its box. False when it couldn't be handed over.</summary>
    public static bool Ask(string title, string text, string question, string? url = null)
    {
        var id = Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            using (var f = new FileStream(Path.Combine(Folder, id + ".json"), new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite }))
            using (var w = new Utf8JsonWriter(f)) { w.WriteStartObject(); w.WriteString("title", title); w.WriteString("text", text.Length > MaxText ? text[..MaxText] : text); w.WriteString("question", question); if (url is not null) w.WriteString("url", url); w.WriteEndObject(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Ask Arctolite AI: " + e.Message); return false; }
        ArctoliteApps.Open("ai", $"{Scheme}:ask?file={id}"); return true;
    }

    /// <summary>
    /// Reads an address: <c>arctolite-ai:ask?file=…</c> (from <see cref="Ask"/>), <c>?text=…&amp;title=…&amp;question=…</c> or
    /// <c>?url=…</c>. Null when there's nothing usable in it. Any app or web page can open one, so nothing in it is trusted.
    /// Reads a file: not on the UI thread.
    /// </summary>
    public static AskAbout? Read(string address)
    {
        if (address.Length > 64_000 || !Uri.TryCreate(address, UriKind.Absolute, out var u) || !u.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase)) return null;
        int q = address.IndexOf('?'); var what = address[(Scheme.Length + 1)..(q < 0 ? address.Length : q)].Trim('/'); if (q < 0 || !what.Equals("ask", StringComparison.OrdinalIgnoreCase)) return null;
        var v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in address[(q + 1)..].Split('#')[0].Split('&')) { int e = pair.IndexOf('='); if (e > 0) v.TryAdd(pair[..e], Uri.UnescapeDataString(pair[(e + 1)..].Replace('+', ' '))); }
        if (v.TryGetValue("file", out var id)) return ReadFile(id);
        return Make(v.GetValueOrDefault("title"), v.GetValueOrDefault("text"), v.GetValueOrDefault("question"), v.GetValueOrDefault("url"), MaxInAddress);
    }

    static AskAbout? ReadFile(string id)
    {
        if (id.Length != 32 || !id.All(char.IsAsciiHexDigitLower)) return null; // a name of ours, never a path
        var p = Path.Combine(Folder, id + ".json");
        try
        {
            var i = new FileInfo(p); if (!i.Exists || i.LinkTarget is not null || i.Length > MaxText * 7L) return null;
            byte[] bytes; try { bytes = File.ReadAllBytes(p); } finally { File.Delete(p); }
            using var d = JsonDocument.Parse(bytes); if (d.RootElement.ValueKind != JsonValueKind.Object) return null;
            string? S(string n) => d.RootElement.TryGetProperty(n, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() : null;
            return Make(S("title"), S("text"), S("question"), S("url"), MaxText);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Log.Warn("Handed over: " + e.Message); return null; }
        finally { Tidy(); }
    }
    /// <summary>Files nobody came for (Arctolite AI was removed, or crashed) don't stay.</summary>
    static void Tidy() { try { foreach (var f in new DirectoryInfo(Folder).EnumerateFiles("*.json")) if (DateTime.UtcNow - f.LastWriteTimeUtc > TimeSpan.FromHours(1)) f.Delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    static AskAbout? Make(string? title, string? text, string? question, string? url, int max)
    {
        var x = Clean(text, max, lines: true); var link = Web(url); if (x.Length == 0 && link is null) return null;
        var t = Clean(title, 160, lines: false); return new AskAbout(t.Length > 0 ? t : link is not null ? new Uri(link).Host : "Text", x, Clean(question, 500, lines: false), link);
    }
    /// <summary>A plain web address, or null.</summary>
    static string? Web(string? url) => url is { Length: > 0 and <= 2048 } && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.UserInfo.Length == 0 && u.Host.Length > 0 ? u.AbsoluteUri : null;
    /// <summary>No control characters, nothing invisible that turns text around, and no longer than allowed.</summary>
    static string Clean(string? s, int max, bool lines)
    {
        if (string.IsNullOrWhiteSpace(s)) return ""; var b = new StringBuilder(Math.Min(s.Length, max));
        foreach (var c in s.Replace("\r\n", "\n"))
        {
            if (b.Length >= max) break;
            if (c is '\n' or '\t') b.Append(lines ? c : ' '); else if (!char.IsControl(c) && c is not (>= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' or '\u200B' or '\uFEFF')) b.Append(c);
        }
        if (b.Length > 0 && char.IsHighSurrogate(b[^1])) b.Length--; return b.ToString().Trim();
    }
}
