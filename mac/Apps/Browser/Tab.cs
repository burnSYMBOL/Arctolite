using Arctolite.Core.Settings;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>A tab as it is kept between runs: with its back and forward pages, as WebKit wrote them down.</summary>
public sealed class KeptTab : BrowserSavedTab { public string Profile { get; set; } = ""; public byte[]? State { get; set; } /// <summary>Opened again since it was closed.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Back { get; set; } /// <summary>Shown side by side: 1 on the left, 2 on the right.</summary>
    public int Half { get; set; } }
/// <summary>Core's <see cref="SavedTab"/> (sealed there), the same fields.</summary>
public class BrowserSavedTab { public string Url { get; set; } = ""; public string Title { get; set; } = ""; public string Group { get; set; } = ""; public bool Pinned { get; set; } public DateTime LastUsed { get; set; } public int Position { get; set; } = -1; public bool Current { get; set; } }
/// <summary>The open and the recently closed tabs (tabs.json).</summary>
public sealed class KeptSession { public List<KeptTab> Tabs { get; set; } = new(); public List<KeptTab> Closed { get; set; } = new(); /// <summary>Tabs of profiles that have no window now.</summary>
    public List<KeptTab> Parked { get; set; } = new(); /// <summary>A window is open (still true at the start: the browser didn't close properly).</summary>
    public bool Open { get; set; } }

/// <summary>Why a page isn't there, in words for the user.</summary>
public sealed record Problem(string Icon, string Title, string Text, string Url, string? Key = null, string? Certificate = null);

/// <summary>One tab. Its web panel exists only while it's needed: a tab at rest is an address, a title and a picture.</summary>
public sealed class Tab
{
    static int _ids; public int Id { get; } = ++_ids;
    public WebPane? Pane; public WebPane? Reader; public Task Ready = Task.CompletedTask;
    /// <summary>What the bar shows: the page that is really there, or one the user is waiting for.</summary>
    public string Url = ""; public string Title = ""; public string Group = "", Profile = ""; public bool Private, Pinned, Loading, Muted; public double Progress;
    /// <summary>The page WebKit is showing. A page on its way that nobody typed doesn't change the bar before it is there.</summary>
    public string Committed = "", Going = ""; public bool Waiting; public int Values;
    public byte[]? State; public Bitmap? Shot, Icon; public string IconHost = ""; public DateTime LastUsed = DateTime.Now; public Problem? Problem; public Arctolite.Core.Apps.Browser.ReaderArticle? Article;
    /// <summary>Something was typed into the page: it stays in memory, whatever its age.</summary>
    public bool Typed; public bool Video; public Tab? Opener; public bool Special; /* (not a page from the web: how it is shown again) */ public Action? Again; public int Downloads;
    // Questions pages ask: one at a time, only from the tab in front, and not without end.
    public readonly Queue<WebAsk> Asks = new(); public int Asked; public bool Silenced; public bool External; /* notifications: what its scripts started with, how often the user waved the question away, when it showed some */ public string NoteStart = ""; public int NoteNo; public readonly Queue<long> NoteTimes = new();
    public (string Key, string Name) Distrust;
    /// <summary>The page in another language, and the language one could be translated from.</summary>
    internal SentLogin? Sent; internal (string Site, string User, DateTime When) NameSent; internal PageTranslation? Words, WordsBefore; internal string WordsOffer = "";
    public bool Playing => Pane?.Playing == true; public bool Asleep => Pane is null && Url.Length > 0;
    public string Host => Uri.TryCreate(Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u!.IdnHost.ToLowerInvariant() : "";
    public bool IsWeb => Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    public string Name => Names.Clean(Title, 120) is { Length: > 0 } t ? t : Url.Length == 0 ? "New tab" : Names.Site(Url);
    public KeptTab Keep(int position, bool current = false) => new() { Url = Url, Title = Names.Clean(Title, 300), Group = Group, Pinned = Pinned, Profile = Profile, LastUsed = LastUsed, Position = position, State = State is { Length: < 300_000 } ? State : null, Current = current };
}

/// <summary>What is open, across windows, on disk.</summary>
static class Session
{
    static KeptSession? _now; public static KeptSession Now => _now ??= Read(); static readonly Debouncer Later = new(TimeSpan.FromSeconds(2)); internal static void Forget() { Later.Cancel(); _now = null; }
    static KeptSession Read() { var s = AppHost.Load<KeptSession>(BrowserEngine.Info, "tabs.json"); s.Tabs = (s.Tabs ?? []).Where(t => t?.Url is { Length: > 0 }).ToList(); s.Closed = (s.Closed ?? []).Where(t => t?.Url is { Length: > 0 }).Take(25).ToList(); s.Parked = (s.Parked ?? []).Where(t => t?.Url is { Length: > 0 }).ToList(); return s; }
    /// <summary>Gathers the tabs of all windows; null while none is left.</summary>
    public static Func<List<KeptTab>?>? Gather { get; set; }
    public static void Save() => Later.Run(SaveNow);
    public static void SaveNow() { Later.Cancel(); if (Gather?.Invoke() is { } t) Now.Tabs = t; AppHost.Save(BrowserEngine.Info, Now, "tabs.json"); }
}
