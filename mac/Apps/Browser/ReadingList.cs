using System.Text.Json;
using Arctolite.Core.Apps.Browser;

namespace Arctolite.Services.Browser;

/// <summary>A profile: sign-ins, history and tabs of its own. "" is the first one, called Personal.</summary>
public sealed class BrowserProfile { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Colour { get; set; } = "#0A84FF"; }

/// <summary>A page to read later. <see cref="Copy"/>: the file with its text ("" when there's none).</summary>
public sealed class LaterPage { public string Url { get; set; } = ""; public string Title { get; set; } = ""; public DateTime Added { get; set; } = DateTime.Now; public bool Read { get; set; } public string Copy { get; set; } = ""; public int Minutes { get; set; } }
/// <summary>The reading list (reading.json, and the kept texts in the folder Reading).</summary>
public sealed class LaterList
{
    public List<LaterPage> Pages { get; set; } = new(); static LaterList? _now; static string Dir => Path.Combine(BrowserEngine.DataDir, "Reading");
    public static LaterList Now { get { if (_now is null) { _now = AppHost.Load<LaterList>(BrowserEngine.Info, "reading.json"); _now.Pages = Once((_now.Pages ?? []).Where(p => p?.Url is { Length: > 0 })); } return _now; } }
    /// <summary>Each address once; the one with a kept text stays.</summary>
    internal static List<LaterPage> Once(IEnumerable<LaterPage> l) => l.GroupBy(p => p.Url).Select(g => g.FirstOrDefault(p => p.Copy is { Length: > 0 }) ?? g.First()).ToList();
    public static void Save() { AppHost.Save(BrowserEngine.Info, Now, "reading.json"); SyncFile.Soon(); } internal static void Forget() => _now = null;
    /// <summary>Keeps an article's text (its pictures stay on the web).</summary>
    public static bool Keep(LaterPage p, ReaderArticle a) { try { Directory.CreateDirectory(Dir); var name = Guid.NewGuid().ToString("N") + ".json"; Storage.Put(Path.Combine(Dir, name), JsonSerializer.SerializeToUtf8Bytes(a)); p.Copy = name; p.Minutes = a.Minutes; return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Reading list: " + e.Message); return false; } }
    public static ReaderArticle? Copy(LaterPage p) { try { return p.Copy.Length == 0 || p.Copy != Path.GetFileName(p.Copy) ? null : JsonSerializer.Deserialize<ReaderArticle>(File.ReadAllBytes(Path.Combine(Dir, p.Copy))); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return null; } }
    public static void Remove(LaterPage p) { Now.Pages.Remove(p); if (p.Copy.Length > 0 && p.Copy == Path.GetFileName(p.Copy)) try { File.Delete(Path.Combine(Dir, p.Copy)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}
