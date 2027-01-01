using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>
/// Names and passwords for shows that need them (paid and private feeds). Each belongs to one host and is only ever sent to
/// that one, also when it redirects elsewhere. They're kept in the Mac's Keychain once you follow the show; the app's own
/// files only hold which hosts have one, never what it is.
/// </summary>
static class PodcastLogins
{
    const string Service = "Arctolite Podcasts";
    sealed record Login(string Name, string Password, bool Kept);
    static readonly Dictionary<string, Login?> Known = new(StringComparer.OrdinalIgnoreCase); static readonly HashSet<string> Locked = new(StringComparer.OrdinalIgnoreCase); static readonly SemaphoreSlim Asking = new(1, 1);

    /// <summary>What a login belongs to: the host, its port and whether it's encrypted ("https://feeds.example.com:443").</summary>
    public static string Origin(Uri u) => $"{u.Scheme}://{u.IdnHost}:{u.Port}".ToLowerInvariant();
    static string? Origin(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? Origin(u) : null;

    /// <summary>The hosts that have one in the Keychain (from the settings): only for those is it asked.</summary>
    public static void Start(IEnumerable<string> origins) { lock (Known) { Known.Clear(); Locked.Clear(); foreach (var o in origins) Locked.Add(o); } }
    public static bool Has(string url) { if (Origin(url) is not { } o) return false; lock (Known) return Locked.Contains(o) || Known.TryGetValue(o, out var l) && l is not null; }
    /// <summary>To be used from now on; the Keychain gets it with <see cref="Keep"/>.</summary>
    public static void Use(string url, string name, string password) { if (Origin(url) is { } o) lock (Known) Known[o] = new(name, password, false); }

    /// <summary>Puts it in the Keychain. The host when it's there now, null when there's none; <paramref name="refused"/>: macOS said no.</summary>
    public static string? Keep(string url, out bool refused)
    {
        refused = false; if (Origin(url) is not { } o) return null; Login? l; lock (Known) { if (!Known.TryGetValue(o, out l) || l is null) return Locked.Contains(o) ? o : null; if (l.Kept) return o; }
        if (!Keychain.Set(Service, o, Encoding.UTF8.GetBytes(l.Name + "\n" + l.Password), "Arctolite Podcasts: " + new Uri(o).Host)) { refused = true; return null; } lock (Known) { Known[o] = l with { Kept = true }; Locked.Add(o); } return o;
    }
    public static void Forget(string origin) { lock (Known) { Known.Remove(origin); if (!Locked.Remove(origin)) return; } Keychain.Delete(Service, origin); }

    /// <summary>The name and password for an address, if its host has one. macOS may ask for the Keychain: waits elsewhere.</summary>
    public static async Task<(string Name, string Password)?> For(Uri u)
    {
        var o = Origin(u); lock (Known) { if (Known.TryGetValue(o, out var l)) return l is null ? null : (l.Name, l.Password); if (!Locked.Contains(o)) return null; }
        await Asking.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (Known) if (Known.TryGetValue(o, out var l)) return l is null ? null : (l.Name, l.Password);
            var b = await Task.Run(() => Keychain.Get(Service, o)).ConfigureAwait(false); var p = b is null ? null : Encoding.UTF8.GetString(b).Split('\n', 2); var got = p is { Length: 2 } ? new Login(p[0], p[1], true) : null; lock (Known) Known[o] = got; return got is null ? null : (got.Name, got.Password);
        }
        finally { Asking.Release(); }
    }

    /// <summary>Takes a name and password out of an address (https://name:password@host/…). The address without them.</summary>
    public static string Strip(string url, out (string Name, string Password)? had)
    {
        had = null; if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.UserInfo.Length == 0) return url; var p = u.UserInfo.Split(':', 2); had = (Uri.UnescapeDataString(p[0]), p.Length > 1 ? Uri.UnescapeDataString(p[1]) : ""); return new UriBuilder(u) { UserName = "", Password = "" }.Uri.AbsoluteUri;
    }
    /// <summary>The same for an address you gave: what was in it is used for its host.</summary>
    public static string Take(string url) { var clean = Strip(url, out var had); if (had is { } h) Use(clean, h.Name, h.Password); return clean; }
    /// <summary>Addresses inside a feed never keep a name and password.</summary>
    public static void Clean(IEnumerable<Episode> eps) { foreach (var e in eps) { if (e.AudioUrl.Contains('@')) e.AudioUrl = Strip(e.AudioUrl, out _); if (e.TranscriptUrl?.Contains('@') == true) e.TranscriptUrl = Strip(e.TranscriptUrl, out _); } }
}

/// <summary>
/// Follows redirects itself (up to 12, never from https to http, as .NET does), because each new address may only get the
/// name and password of its own host.
/// </summary>
sealed class SignInHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        for (int hop = 0; ; hop++)
        {
            var at = req.RequestUri!; req.Headers.Authorization = await PodcastLogins.For(at).ConfigureAwait(false) is { } l ? new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(l.Name + ":" + l.Password))) : null;
            var resp = await base.SendAsync(req, ct).ConfigureAwait(false); if ((int)resp.StatusCode is not (301 or 302 or 303 or 307 or 308 or 300) || resp.Headers.Location is not { } to || hop >= 12) return resp;
            if (!to.IsAbsoluteUri) to = new Uri(at, to); if (to.Scheme is not ("http" or "https") || at.Scheme == "https" && to.Scheme == "http") return resp; if (to.Fragment.Length == 0 && at.Fragment.Length > 0) to = new UriBuilder(to) { Fragment = at.Fragment }.Uri;
            resp.Dispose(); req.RequestUri = to;
        }
    }
}

public sealed partial class PodcastsWindow
{
    /// <summary>Asks for the name and password of a feed's host. True: there are new ones to try.</summary>
    async Task<bool> SignIn(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false; GlassTextBox? name = null, pass = null;
        var ok = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Sign In to " + u.Host, "Your name and password for this show. They're kept in this Mac's Keychain and only sent to " + u.Host + "." + (u.Scheme == "http" ? " This address isn't encrypted: others on the network could read them." : "")));
            name = new GlassTextBox("Name or e-mail", "", 15) { Margin = new Thickness(0, 0, 0, 10) }; pass = new GlassTextBox("Password", "", 15); pass.Box.PasswordChar = '•'; AutomationProperties.SetName(name.Box, "Name or e-mail"); AutomationProperties.SetName(pass.Box, "Password"); s.Children.Add(name); s.Children.Add(pass);
            void Go() { if (name.Text.Trim().Length > 0) done(true); else name.Box.Focus(); } name.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; pass.Box.Focus(); } }; pass.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Go(); } };
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var go = new GlassButton(null, "Sign In", accent: true); go.Click += Go; s.Children.Add(SheetHost.Buttons(no, go)); name.Loaded += (_, _) => name.Box.Focus(); return s;
        }, 460);
        if (ok != true) return false; PodcastLogins.Use(url, name!.Text.Trim(), pass!.Text); return true;
    }
    /// <summary>A show you follow asks for a name and password (again).</summary>
    async void SignInAgain(Podcast show)
    {
        if (!await SignIn(show.FeedUrl)) return; show.ETag = show.LastModified = null; int n = await Store.RefreshAsync(show); if (show.Error is null) await Store.KeepLogin(show); Store.SaveNow(); if (Store.Closed) return; Toast(show.Error ?? (n > 0 ? $"Signed in. {n} new episode{(n == 1 ? "" : "s")}" : "Signed in")); RefreshPage();
    }
}
