using System.Net.Http;

namespace Arctolite.Services.Browser;

/// <summary>Extensions straight from their page in the Chrome Web Store: Google's public download address, only after a click, without anything about the user.</summary>
static class WebStore
{
    /// <summary>The extension a store page is about: its 32 letters and the name in the address. Null: another page.</summary>
    public static (string Id, string Name)? Page(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https" || u.Host is not ("chromewebstore.google.com" or "chrome.google.com")) return null; var p = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries); int at = Array.IndexOf(p, "detail"); if (at < 0) return null; var id = p.Skip(at + 1).FirstOrDefault(IsId); if (id is null) return null; var name = p.Length > at + 2 && !IsId(p[at + 1]) ? Uri.UnescapeDataString(p[at + 1]).Replace('-', ' ') : ""; return (id, name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : "this extension");
    }
    static bool IsId(string s) => s.Length == 32 && s.All(c => c is >= 'a' and <= 'p');
    public static string Address(string id) => "https://clients2.google.com/service/update2/crx?response=redirect&prodversion=140.0.0.0&acceptformat=crx2,crx3&x=id%3D" + id + "%26uc";
    /// <summary>For the checks: what the store would send.</summary>
    internal static Func<string, byte[]>? StandIn { get; set; }
    static readonly HttpClient Http = new(new SocketsHttpHandler { UseCookies = false }) { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = 200_000_000 };
    /// <summary>Fetches it into a file of its own in <paramref name="dir"/>. Throws with words for the user.</summary>
    public static async Task<string> Fetch(string id, string dir)
    {
        byte[] b; try { b = StandIn is { } s ? s(Address(id)) : await Http.GetByteArrayAsync(Address(id)); } catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new IOException("The store doesn't answer. Try again later."); }
        if (b.Length < 100) throw new IOException("The store has no download for this one. It may be a theme, or only for Chrome."); if (!Is(b, id)) throw new IOException("What came isn't that extension. Nothing was added."); Directory.CreateDirectory(dir); var f = Path.Combine(dir, id + ".crx"); await File.WriteAllBytesAsync(f, b); return f;
    }
    /// <summary>The file says it is this extension (its id, in bytes, stands in the header's signed part).</summary>
    internal static bool Is(byte[] crx, string id)
    {
        if (crx.Length < 16 || !crx.AsSpan(0, 4).SequenceEqual("Cr24"u8) || BitConverter.ToInt32(crx, 4) != 3) return false; long head = BitConverter.ToUInt32(crx, 8); if (head + 12 > crx.Length) return false; var raw = new byte[16]; for (int i = 0; i < 16; i++) raw[i] = (byte)((id[i * 2] - 'a') << 4 | id[i * 2 + 1] - 'a'); return crx.AsSpan(12, (int)head).IndexOf(raw) >= 0;
    }
}
