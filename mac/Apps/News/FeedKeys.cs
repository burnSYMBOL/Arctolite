using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Arctolite.Core.Apps.News;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.News;

/// <summary>A site answered that it wants a name and password. <paramref name="at"/>: the address that said so, after redirects.</summary>
public sealed class NeedsKeyException(Uri at, bool known) : HttpRequestException("The site asks for a name and password.", null, HttpStatusCode.Unauthorized)
{
    public Uri At { get; } = at; /// <summary>One was sent and not taken.</summary>
    public bool Refused { get; } = known;
}

/// <summary>
/// Names and passwords for feeds that ask for them. They belong to one site (scheme, name and port) and are only ever sent
/// there; they're kept in the Mac's Keychain and nowhere else: not with the feeds, in exports, in what Macs share, or the log.
/// </summary>
static class FeedKeys
{
    const string Service = "Arctolite News"; static readonly ConcurrentDictionary<string, string> Now = new(); // (site → "name:password" as it's sent; "": none there)
    public static string Site(Uri u) => $"{u.Scheme}://{u.IdnHost}:{u.Port}".ToLowerInvariant();
    /// <summary>What's already in memory.</summary>
    public static AuthenticationHeaderValue? Ready(Uri u) => Now.TryGetValue(Site(u), out var k) && k.Length > 0 ? new("Basic", k) : null;
    /// <summary>Looks in the Keychain too, once per site. Not on the UI thread: macOS may ask first.</summary>
    public static AuthenticationHeaderValue? Find(Uri u) { if (!Now.ContainsKey(Site(u)) && Keychain.Get(Service, Site(u)) is var b && (b is not null || Keychain.LastError == 0)) Now.TryAdd(Site(u), b is null ? "" : Convert.ToBase64String(b)); return Ready(u); }
    /// <summary>Uses them from now on, without keeping them yet.</summary>
    public static void Try(Uri u, string name, string password) => Now[Site(u)] = Convert.ToBase64String(Encoding.UTF8.GetBytes(name.Replace(":", "") + ":" + password));
    public static Task<bool> Keep(Uri u) => Task.Run(() => Now.TryGetValue(Site(u), out var k) && k.Length > 0 && Keychain.Set(Service, Site(u), Convert.FromBase64String(k), "Arctolite News: " + u.Host));
    /// <summary>Out of memory; the Keychain is asked again next time.</summary>
    public static void Drop(Uri u) => Now.TryRemove(Site(u), out _);
    public static Task<bool> Forget(Uri u) { Now[Site(u)] = ""; return Task.Run(() => Keychain.Delete(Service, Site(u))); }
    public static string? NameFor(Uri u) => Now.TryGetValue(Site(u), out var k) && k.Length > 0 ? Encoding.UTF8.GetString(Convert.FromBase64String(k)).Split(':')[0] : null;
    internal static void Clear() => Now.Clear();

    /// <summary>"https://name:password@site/feed" → the address without them, and them for the site. An address without any stays as it is.</summary>
    public static string Split(string url, out Uri? had)
    {
        had = null; if (!url.Contains('@') || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.UserInfo.Length == 0 || u.Scheme is not ("http" or "https")) return url;
        var p = u.UserInfo.Split(':', 2); var clean = new UriBuilder(u) { UserName = "", Password = "" }.Uri; if (p.Length == 2) { Try(clean, Uri.UnescapeDataString(p[0]), Uri.UnescapeDataString(p[1])); had = clean; } return clean.AbsoluteUri;
    }
}

public sealed partial class NewsWindow
{
    // ───────── feeds with a name and password ─────────

    /// <summary>Asks for a site's name and password. False: cancelled.</summary>
    async Task<bool> AskKey(Uri at, bool refused)
    {
        var got = await Sheets.Show<(string Name, string Word)?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Name and password for " + at.Host, (refused ? "The site didn’t accept them. " : "") + "They’re kept in this Mac’s Keychain and sent to this site only."));
            if (at.Scheme == "http") { var open = Ui.Text("This address isn’t encrypted (http): others on the network could read the password.", 13, Skin.Danger, wrap: true); open.Margin = new Thickness(2, 0, 0, 10); s.Children.Add(open); }
            var name = new GlassTextBox("Name", FeedKeys.NameFor(at) ?? "", 16); AutomationProperties.SetName(name.Box, "Name"); var word = new GlassTextBox("Password", "", 16) { Margin = new Thickness(0, 10, 0, 0) }; word.Box.PasswordChar = '•'; AutomationProperties.SetName(word.Box, "Password"); s.Children.Add(name); s.Children.Add(word);
            void Use() { if (name.Text.Trim().Length == 0) { name.Box.Focus(); return; } done((name.Text.Trim(), word.Text)); } name.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; word.Box.Focus(); } }; word.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Use(); } };
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var go = new GlassButton(null, "Use them", accent: true); go.Click += Use; s.Children.Add(SheetHost.Buttons(no, go)); name.Loaded += (_, _) => (name.Text.Length > 0 ? word : name).Box.Focus(); return s;
        }, 480);
        if (got is not { } g) return false; FeedKeys.Try(at, g.Name, g.Word); return true;
    }
    async Task Keep(Uri at) { if (!await FeedKeys.Keep(at)) Toast("macOS didn’t keep the password in the Keychain: News asks again next time."); }

    /// <summary>From a feed's menu: other ones, or none.</summary>
    async Task ChangeKey(Subscription f)
    {
        if (!Uri.TryCreate(f.Url, UriKind.Absolute, out var at)) return; bool has = await Task.Run(() => FeedKeys.Find(at)) is not null;
        if (has) { int i = await Sheets.Pick("Name and password for " + at.Host, [("sf:key", "Change them…"), ("sf:trash", "Remove them from the Keychain")], "You’re signed in as “" + FeedKeys.NameFor(at) + "”."); if (i < 0) return; if (i == 1) { await FeedKeys.Forget(at); Toast("Removed from the Keychain"); return; } }
        bool refused = false; while (await AskKey(at, refused)) { await S.Refresh([f]); refused = f.Error == FeedClient.NeedsKey; if (refused) continue; await Keep(at); Toast(f.Error is null ? $"{f.DisplayName} works" : f.Error); return; }
        if (!has || refused) FeedKeys.Drop(at);
    }
    bool MayNeedKey(Subscription f) => !f.IsLocal && (f.Error == FeedClient.NeedsKey || Uri.TryCreate(f.Url, UriKind.Absolute, out var u) && FeedKeys.Ready(u) is not null);

    // ───────── feed: links ─────────

    /// <summary>A "feed:" link clicked in a browser. Any page can have one, so it's shown in Add feeds and nothing is followed yet.</summary>
    internal void OpenLink(string link)
    {
        if (link.StartsWith("feeds:", StringComparison.OrdinalIgnoreCase)) link = "feed:" + link[6..]; link = new string(link.Where(c => !char.IsControl(c)).Take(2000).ToArray()); var url = Opml.Normalize(link); if (!url.Contains("://")) url = "https://" + url.TrimStart('/');
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || u.Host.Length == 0) { Toast("That link doesn’t lead to a feed."); return; }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; if (!MacApp.Headless) Activate(); if (S.FindByUrl(url) is { } f) { if (!Sheets.IsOpen) Select(ViewKind.Feed, f.Id); Toast($"You already follow {f.DisplayName}"); return; } Go(AddSheet(url));
    }

    // ───────── list and story side by side ─────────

    const double BesideFrom = 1040; readonly Border _readerSide = new() { BorderThickness = new Thickness(0) }; readonly Border _pick = new() { IsVisible = false }; bool _beside;
    internal bool IsBeside => _beside;
    void BuildBeside() { _readerSide.Child = _reader; Body.Children.Add(_readerSide); Grid.SetColumn(_pick, 2); _layout.Children.Add(_pick); }
    /// <summary>The story goes beside the list when that's chosen and there's room, else over it.</summary>
    void Arrange()
    {
        bool beside = Cfg.Beside && S.Feeds.Count > 0 && Bounds.Width >= BesideFrom; if (beside != _beside)
        {
            _beside = beside; ((Panel)_readerSide.Parent!).Children.Remove(_readerSide); if (beside) { Grid.SetColumn(_readerSide, 2); _layout.Children.Add(_readerSide); } else { Grid.SetColumn(_readerSide, 0); Body.Children.Add(_readerSide); if (_listStale && _open is null) { _listStale = false; RenderList(); } }
            _layout.IsVisible = beside || _open is null; BuildReaderTools(); if (beside && _listStale) { _listStale = false; RenderList(); } if (_open is not null && _items.IndexOf(_open) is >= 0 and var at) Dispatcher.UIThread.Post(() => Choose(at), DispatcherPriority.Background);
        }
        _layout.ColumnDefinitions[1].Width = beside ? new GridLength(Math.Clamp(Bounds.Width * .29, 320, 440)) : GridLength.Star; _layout.ColumnDefinitions[2].Width = beside ? GridLength.Star : new GridLength(0);
        _readerSide.BorderThickness = new Thickness(beside ? 1 : 0, 0, 0, 0); _readerSide.BorderBrush = P.Line; _pick.BorderThickness = new Thickness(1, 0, 0, 0); _pick.BorderBrush = P.Line; _pick.IsVisible = beside && _open is null;
        if (_pick.IsVisible) { var t = Ui.Text("Click a story to read it here", 15, P.SubText); t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; _pick.Child = t; }
    }
    void SetBeside(bool on)
    {
        Cfg.Beside = on; S.MarkDirty(settings: true); Arrange(); if (on && !_beside && S.Feeds.Count > 0) Toast("Side by side needs a wider window: it starts when there’s room.");
    }
}
