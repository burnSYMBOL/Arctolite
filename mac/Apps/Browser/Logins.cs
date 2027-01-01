using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.Browser;

namespace Arctolite.Services.Browser;

/// <summary>One saved sign-in. <see cref="Site"/> is the exact origin ("https://accounts.example.com"): it's offered there and nowhere else.</summary>
public sealed class SavedLogin
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Site { get; set; } = ""; public string User { get; set; } = ""; public string Word { get; set; } = ""; public string Note { get; set; } = "";
    public DateTime Made { get; set; } = DateTime.Now; public DateTime Changed { get; set; } = DateTime.Now; public DateTime Used { get; set; }
}
/// <summary>Everything about passwords, as it lies in the Keychain.</summary>
public sealed class LoginBook { public int Version { get; set; } = 1; public List<SavedLogin> Logins { get; set; } = new(); /// <summary>Sites where the user said "Never".</summary>
    public List<string> Never { get; set; } = new(); }

/// <summary>
/// Saved passwords: one item in the Mac's Keychain, and nowhere else (no file, no log, no sync). One item rather than one
/// per site because the app is signed ad hoc: after an update macOS takes it for another program and asks before it hands an
/// item over. So that's asked once per update, and only when passwords are first needed (the book is opened by a click, never at the start).
/// </summary>
static class Vault
{
    public const string Service = "Arctolite Browser", Name = "Passwords"; public enum State { Closed, Open, Refused, Broken }
    static LoginBook _book = new(); static Task<bool>? _opening; static readonly SemaphoreSlim Gate = new(1, 1);
    public static State Now { get; private set; } public static LoginBook Book => _book; public static event Action? Changed;
    internal static void Forget() { _book = new(); _opening = null; Now = State.Closed; }

    /// <summary>Opens the book once. macOS may ask the user first; after a "no" it stays closed until <paramref name="again"/>.</summary>
    public static Task<bool> Open(bool again = false)
    {
        if (Now == State.Open) return Task.FromResult(true); if (_opening is { IsCompleted: false } o) return o; if (Now != State.Closed && !again) return Task.FromResult(false); return _opening = Read();
        static async Task<bool> Read()
        {
            var (b, e) = await Task.Run(() => { var d = Keychain.Get(Service, Name); return (d, Keychain.LastError); }); if (b is null) { Now = e == 0 ? State.Open : State.Refused; if (e == 0) _book = new(); return e == 0; } // (none yet is an empty book; a refusal isn't: saving then would wipe what's there)
            try { _book = JsonSerializer.Deserialize<LoginBook>(b) ?? new(); _book.Logins = (_book.Logins ?? []).Where(l => l?.Site is { Length: > 0 } && l.Word is not null).ToList(); _book.Never ??= []; Now = State.Open; return true; } catch (JsonException) { Log.Warn("The saved passwords can't be read"); Now = State.Broken; return false; } finally { CryptographicOperations.ZeroMemory(b); }
        }
    }
    /// <summary>Writes the book back. False when macOS refused (it stays in memory).</summary>
    public static async Task<bool> Save()
    {
        if (Now != State.Open) return false; await Gate.WaitAsync(); try { var b = JsonSerializer.SerializeToUtf8Bytes(_book); try { bool ok = await Task.Run(() => Keychain.Set(Service, Name, b, "Arctolite Browser: saved passwords")); if (ok && !BrowserEngine.Prefs.PasswordsUsed) { BrowserEngine.Prefs.PasswordsUsed = true; BrowserEngine.Save(); } Changed?.Invoke(); return ok; } finally { CryptographicOperations.ZeroMemory(b); } } finally { Gate.Release(); }
    }
    /// <summary>For this exact site, the last used first.</summary>
    public static List<SavedLogin> For(string site) => site.Length == 0 ? [] : _book.Logins.Where(l => l.Site == site).OrderByDescending(l => l.Used).ThenByDescending(l => l.Changed).ToList();
    public static SavedLogin? Find(string site, string user) => _book.Logins.FirstOrDefault(l => l.Site == site && l.User.Equals(user, StringComparison.OrdinalIgnoreCase));
    /// <summary>Adds a sign-in, or gives a known one its new password.</summary>
    public static SavedLogin Put(string site, string user, string word, string note = "") { if (Find(site, user) is { } l) { if (l.Word != word) { l.Word = word; l.Changed = DateTime.Now; } if (note.Length > 0) l.Note = note; return l; } l = new() { Site = site, User = user, Word = word, Note = note }; _book.Logins.Add(l); return l; }

    /// <summary>Passwords used for more than one site: how many sites each login shares its password with. Compared here, asked nowhere.</summary>
    public static Dictionary<string, int> Reused() => _book.Logins.Where(l => l.Word.Length > 0).GroupBy(l => l.Word, StringComparer.Ordinal).Select(g => (g, n: g.Select(l => l.Site).Distinct().Count())).Where(x => x.n > 1).SelectMany(x => x.g.Select(l => (l.Id, x.n))).ToDictionary(x => x.Id, x => x.n);
    static readonly HashSet<string> Common = new("password passwort 12345678 123456789 1234567890 qwertyui qwerty123 iloveyou letmein1 football baseball princess sunshine superman password1 password123 admin123 welcome1 trustno1 abc12345 11111111 00000000 qwertyuiop 1q2w3e4r starwars computer michelle dragon123 monkey123 changeme passw0rd".Split(' '), StringComparer.OrdinalIgnoreCase);
    public static bool Weak(string w) => w.Length < 8 || Common.Contains(w) || w.Distinct().Count() < 4 || w.Length < 12 && w.All(char.IsDigit);
    /// <summary>A password nobody guesses, easy to read out and type: three groups of six, with a capital and a digit (71 bits).</summary>
    public static string Strong()
    {
        const string c = "bcdfghjkmnpqrstvwxz", v = "aeiouy"; var s = new char[20]; for (int i = 0, k = 0; i < 20; i++) { if (i is 6 or 13) { s[i] = '-'; continue; } var set = k++ % 3 == 1 ? v : c; s[i] = set[RandomNumberGenerator.GetInt32(set.Length)]; }
        int At() { int i; do i = RandomNumberGenerator.GetInt32(20); while (s[i] == '-' || !char.IsAsciiLetterLower(s[i])); return i; } int d = At(); s[d] = (char)('0' + RandomNumberGenerator.GetInt32(2, 10)); int u = At(); s[u] = char.ToUpperInvariant(s[u]); return new(s);
    }
    /// <summary>The origin a login belongs to: "example.com/login" is https://example.com. "" when it's no website.</summary>
    public static string SiteOf(string url) { url = url.Trim(); if (url.Length == 0 || url.Length > 4000) return ""; bool bare = !url.Contains("://"); if (bare) url = "https://" + url; var o = SitePermissions.Origin(url); return bare && o.Length > 0 && !new Uri(o).Host.Contains('.') && new Uri(o).Host != "localhost" ? "" : o; }
}

/// <summary>Passwords in a CSV file, as Chrome, Safari, Firefox, Edge, Bitwarden and 1Password write them.</summary>
static class LoginCsv
{
    /// <summary>Rows of a CSV file (quotes, commas and line breaks in quotes, a BOM, ";" between the columns).</summary>
    public static List<string[]> Rows(string text)
    {
        var rows = new List<string[]>(); var row = new List<string>(); var c = new StringBuilder(); bool q = false; text = text.TrimStart('\uFEFF'); var first = text.AsSpan(0, Math.Max(0, text.IndexOf('\n') is var e && e < 0 ? text.Length : e)); char sep = first.Count(';') > first.Count(',') ? ';' : ',';
        void Cell() { row.Add(c.ToString()); c.Clear(); } void Row() { Cell(); if (row.Count > 1 || row[0].Length > 0) rows.Add([.. row]); row.Clear(); }
        for (int i = 0; i < text.Length; i++) { var x = text[i]; if (q) { if (x == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { c.Append('"'); i++; } else q = false; } else c.Append(x); } else if (x == '"' && c.Length == 0) q = true; else if (x == sep) Cell(); else if (x == '\n') Row(); else if (x != '\r') c.Append(x); } if (c.Length > 0 || row.Count > 0) Row(); return rows;
    }
    /// <summary>The logins in it, and how many rows had no website or password. Null: it isn't such a file.</summary>
    public static (List<SavedLogin> Logins, int Skipped)? Read(string text)
    {
        var rows = Rows(text); if (rows.Count == 0) return null; var h = rows[0].Select(x => x.Trim().ToLowerInvariant()).ToList(); int At(params string[] names) => names.Select(n => h.IndexOf(n)).FirstOrDefault(i => i >= 0, -1);
        int url = At("url", "login_uri", "website", "web site", "urls", "hostname", "origin"), user = At("username", "login_username", "user name", "login", "email"), word = At("password", "login_password"), note = At("notes", "note", "extra"); if (url < 0 || word < 0) return null; var l = new List<SavedLogin>(); int bad = 0; string Get(string[] r, int i) => i >= 0 && i < r.Length ? r[i] : "";
        foreach (var r in rows.Skip(1)) { var site = Vault.SiteOf(Get(r, url).Split(',')[0]); var w = Get(r, word); if (site.Length == 0 || w.Length == 0) { bad++; continue; } l.Add(new() { Site = site, User = Get(r, user).Trim(), Word = w, Note = Get(r, note) }); } return (l, bad);
    }
    /// <summary>As Chrome writes it, which every other browser reads.</summary>
    public static string Write(IEnumerable<SavedLogin> l) { var s = new StringBuilder("name,url,username,password,note\r\n"); static string C(string x) => x.AsSpan().IndexOfAny("\",\r\n;") >= 0 || x.Length > 0 && (x[0] == ' ' || x[^1] == ' ') ? "\"" + x.Replace("\"", "\"\"") + "\"" : x; foreach (var x in l) s.Append(C(Names.Site(x.Site))).Append(',').Append(C(x.Site + "/")).Append(',').Append(C(x.User)).Append(',').Append(C(x.Word)).Append(',').Append(C(x.Note)).Append("\r\n"); return s.ToString(); }
}

/// <summary>An address for filling in forms (addresses.json in the browser's folder; no cards, nothing secret).</summary>
public sealed class SavedAddress
{
    public string Name { get; set; } = ""; public string Company { get; set; } = ""; public string Street { get; set; } = ""; public string Street2 { get; set; } = ""; public string City { get; set; } = ""; public string Region { get; set; } = ""; public string Zip { get; set; } = ""; public string Country { get; set; } = ""; public string Phone { get; set; } = ""; public string Email { get; set; } = "";
    public string Line => string.Join(", ", new[] { Street, (Zip + " " + City).Trim(), Country }.Where(x => x.Length > 0)); public string Title => Name.Length > 0 ? Name : Company.Length > 0 ? Company : Email.Length > 0 ? Email : Line;
    public Dictionary<string, string> Parts() { var n = Name.Trim(); int i = n.LastIndexOf(' '); return new() { ["name"] = n, ["given"] = i > 0 ? n[..i] : n, ["family"] = i > 0 ? n[(i + 1)..] : "", ["company"] = Company, ["street"] = Street2.Length > 0 ? Street + "\n" + Street2 : Street, ["street1"] = Street, ["street2"] = Street2, ["city"] = City, ["region"] = Region, ["zip"] = Zip, ["country"] = Country, ["phone"] = Phone, ["email"] = Email }; }
}
public sealed class AddressBook
{
    public List<SavedAddress> Addresses { get; set; } = new(); static AddressBook? _now; public static AddressBook Now => _now ??= Fix(AppHost.Load<AddressBook>(BrowserEngine.Info, "addresses.json")); static AddressBook Fix(AddressBook b) { b.Addresses = (b.Addresses ?? []).Where(a => a is not null).ToList(); return b; }
    public static void Save() => AppHost.Save(BrowserEngine.Info, Now, "addresses.json"); internal static void Forget() => _now = null;
}
