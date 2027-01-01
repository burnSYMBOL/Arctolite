using Arctolite;
using Arctolite.Checks;
using Arctolite.Core.Apps.News;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.News;
using Avalonia.Controls;
using Avalonia.Input;

/// <summary>List and story side by side, feed: links, and feeds with a name and password.</summary>
static class Beside
{
    static Site _s = null!, _other = null!; static readonly DateTimeOffset Now = DateTimeOffset.UtcNow; static readonly List<string> Sent = new(), Away = new(); static string _word = "s3cret: ü";
    static string Key(string w) => "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("ann:" + w));
    static Site.Answer? Serve(string path, Dictionary<string, string> h)
    {
        lock (Sent) Sent.Add(path + " " + h.GetValueOrDefault("Authorization"));
        if (path.StartsWith("/pic/")) return new(200, "image/png", Site.Png(600, 350, path[5]));
        if (path == "/feed") return Site.Xml(Site.Rss("Harbour Post", _s.At("/"), Enumerable.Range(0, 30).Select(i => Site.Item("i" + i, $"Story number {i} about the harbour", _s.At("/a/" + i), $"<p>Words of story {i}.</p>" + string.Concat(Enumerable.Repeat("<p>The harbour wakes slowly, and the gulls argue over the first catch.</p>", 14)), Now.AddMinutes(-i), _s.At($"/pic/{i % 9}.png")))));
        bool ok = h.GetValueOrDefault("Authorization") == Key(_word); var no = new Site.Answer(401, "text/plain", "no"u8.ToArray(), "WWW-Authenticate: Basic realm=\"members\"\r\n");
        if (path == "/old") return Site.To(_s.At("/members")); if (path == "/away") return Site.To(_other.At("/trap"));
        if (path == "/members") return ok ? Site.Xml(Site.Rss("Members Only", _s.At("/"), [Site.Item("m", "For members", _s.At("/m"), "<p>Hello, member.</p>", Now)])) : no; return null;
    }
    static Site.Answer? Trap(string path, Dictionary<string, string> h) { lock (Away) Away.Add(path + " " + h.GetValueOrDefault("Authorization")); return new(401, "text/plain", "no"u8.ToArray(), "WWW-Authenticate: Basic realm=\"give\"\r\n"); }

    public static int Run(string[] args) { _s = new Site(Serve); _other = new Site(Trap); var keys = new Dictionary<string, byte[]>(); Keychain.StandIn = keys; return Drive.Run("news", args, Arctolite.Program.Window, async d =>
    {
        NewsWindow W() => d.News(); var S = Help.Store; async Task Width(double w) { d.W.Width = w; await d.Pump(300); }
        // ── a feed: link ──
        W().OpenLink("feed:" + _s.At("/feed")); await d.Until(() => d.App.SheetLayer.IsOpen); await d.Pump(300); d.Is(d.All<TextBox>().Any(b => b.Text == _s.At("/feed")) && S.Feeds.Count == 0, "a feed: link is shown, not followed by itself"); await d.Pic("b1-link"); await d.Click("Add"); await d.Until(() => S.Feeds.Count == 1); await d.Idle(); await d.Pump(300); d.Is(S.Feeds.Count == 1 && S.Feeds[0].Url == _s.At("/feed"), "and followed with a click");
        W().OpenLink("feed:" + _s.At("/feed")); await d.Pump(300); d.Is(d.Toast?.StartsWith("You already follow") == true && !d.App.SheetLayer.IsOpen, "one you have is shown", d.Toast); foreach (var bad in new[] { "feed:file:///etc/passwd", "feed:javascript:alert(1)", "feed:", "feed://" }) { W().OpenLink(bad); await d.Pump(150); d.Is(!d.App.SheetLayer.IsOpen, "nothing happens with " + bad, d.Toast); if (d.App.SheetLayer.IsOpen) await d.Key(Avalonia.Input.Key.Escape); }
        // ── side by side ──
        await Width(1280); d.Is(!W().IsBeside, "the story over the list, as before"); await d.Click("More"); await d.Pump(200); await d.Menu("List and story side by side"); await d.Pump(300); d.Is(W().IsBeside && d.Sees("Click a story to read it here"), "side by side, as a choice"); await d.Pic("b2-empty"); S.Settings.Compact = true; S.Settings.Look = AppLook.Dark; W().SetLook(AppLook.Dark); S.Tell(); await d.Pump(300); await d.Click("Story number 2 about the harbour"); await d.Pump(500); d.Is(W().Reader.Texts.Any(t => t.Plain == "Words of story 2.") && d.Sees("Story number 5 about the harbour"), "the story is beside the list"); await d.Pic("b3-beside");
        await d.Key(Avalonia.Input.Key.Down); await d.Pump(300); d.Is(W().Reader.Texts.Any(t => t.Plain == "Words of story 3.") && W().Chosen == "Story number 3 about the harbour", "↓ goes to the next story"); await d.Key(Avalonia.Input.Key.K); await d.Pump(300); d.Is(W().Chosen == "Story number 2 about the harbour", "K goes back");
        await d.Click("Unread"); await d.Pump(300); await d.Click("Story number 4 about the harbour"); await d.Pump(300); S.Tell(); await d.Pump(300); await d.Key(Avalonia.Input.Key.J); await d.Pump(300); d.Is(W().Chosen == "Story number 5 about the harbour", "among the unread the open one keeps its place", W().Chosen); S.Settings.Look = AppLook.Light; W().SetLook(AppLook.Light); await d.Pump(400); await d.Pic("b4-light"); S.Settings.Look = AppLook.Dark; W().SetLook(AppLook.Dark); await d.Pump(300);
        await Width(900); d.Is(!W().IsBeside && !d.Sees("Story number 7 about the harbour") && W().Reader.IsEffectivelyVisible, "a narrower window shows the story alone"); await d.Pic("b5-narrow"); await Width(1280); d.Is(W().IsBeside && W().Reader.IsEffectivelyVisible && d.Sees("Story number 7 about the harbour"), "and both again when there's room"); await d.Key(Avalonia.Input.Key.Escape); await d.Pump(200); d.Is(d.Sees("Click a story to read it here"), "Esc closes the story"); await Width(700); d.Is(d.Sees("Story number 7 about the harbour"), "the list alone in a small window"); await Width(1280);
        await d.Restart(1280); S = Help.Store; await d.Idle(); d.Is(W().IsBeside, "chosen for next time too"); await d.Key(Avalonia.Input.Key.OemComma, RawInputModifiers.Meta); await d.Pump(300); await d.Click("List and story side by side"); await d.Key(Avalonia.Input.Key.Escape); await d.Pump(300); d.Is(!W().IsBeside, "off again in the settings");
        // ── a name and password ──
        lock (Sent) Sent.Clear(); await d.Follow(_s.At("/old")); await d.Until(() => d.Sees("Name and password for localhost")); d.Is(d.Sees("Name and password for localhost") && d.Texts.Contains("isn’t encrypted"), "a feed that asks gets a question, with a warning without https"); await d.Pic("b6-key"); await d.Type("ann"); await d.Key(Avalonia.Input.Key.Enter); await d.Type("wrong"); await d.Key(Avalonia.Input.Key.Enter); await d.Until(() => d.Texts.Contains("didn’t accept")); d.Is(d.Texts.Contains("didn’t accept") && keys.Count == 0, "a wrong one is said, and not kept");
        await d.Type(_word); await d.Key(Avalonia.Input.Key.Enter); await d.Until(() => S.Feeds.Count == 2); await d.Idle(); await d.Pump(300); d.Is(S.Feeds.Count == 2 && S.AllArticles.Any(a => a.Title == "For members"), "the right one brings the stories"); d.Is(keys.Count == 1 && keys.Keys.First().EndsWith($"/http://localhost:{_s.Port}"), "kept in the Keychain, for that site", string.Join(";", keys.Keys));
        S.SaveNow(); var all = Directory.GetFiles(AppHost.DataDir(NewsApp.Info), "*", SearchOption.AllDirectories).Where(f => !f.Contains("/images/")).Select(File.ReadAllText).ToList(); d.Is(all.Count > 2 && !all.Any(t => t.Contains("s3cret") || t.Contains(Key(_word)[6..])), "and in no file");
        FeedKeys.Clear(); lock (Sent) Sent.Clear(); await d.Do(S.Refresh(S.Feeds.ToList())); d.Is(S.Feeds[1].Error is null && Sent.Contains("/members " + Key(_word)), "the next start finds it in the Keychain", S.Feeds[1].Error); lock (Sent) Sent.Clear(); S.Feeds[1].Url = _s.At("/old"); await d.Do(S.Refresh([S.Feeds[1]])); d.Is(S.Feeds[1].Error is null, "a redirect on the same site works", string.Join(" | ", Sent));
        var away = S.Add(_s.At("/away"), "Away", null, null); await d.Do(S.Refresh([away])); d.Is(Away.Count > 0 && !Away.Any(a => a.Contains("Basic")), "another site never gets it", string.Join(" | ", Away)); S.Remove(away); d.Is(keys.Count == 1, "it stays while a feed of the site does"); lock (Sent) Sent.Clear(); await RemoteImages.Load(_s.At("/pic/zz.png"), 100); d.Is(Sent.Any(a => a.StartsWith("/pic/zz")) && !Sent.Any(a => a.Contains("Basic")), "pictures are asked for without it");
        _word = "new one"; await d.Do(S.Refresh([S.Feeds[1]])); d.Is(S.Feeds[1].Error == "This feed asks for a name and password.", "a changed password is said", S.Feeds[1].Error); await d.Click("Members Only", MouseButton.Right); await d.Pump(300); await d.Pic("b7-menu"); await d.Click("Name and password…"); await d.Pump(300); await d.Click("Change them…"); await d.Pump(300); await d.Type("new one"); await d.Key(Avalonia.Input.Key.Enter); await d.Until(() => d.Toast?.Contains("works") == true); d.Is(S.Feeds[1].Error is null && System.Text.Encoding.UTF8.GetString(keys.Values.First()) == "ann:new one", "and a new one put in from the feed's menu", d.Toast);
        var inUrl = S.Add($"http://bob:pa%3Ass@127.0.0.1:{_s.Port}/feed2", "In the address", null, null); await d.Until(() => keys.Count == 2); d.Is(inUrl.Url == $"http://127.0.0.1:{_s.Port}/feed2" && keys.Values.Any(v => System.Text.Encoding.UTF8.GetString(v) == "bob:pa:ss"), "a password inside an address moves to the Keychain", inUrl.Url); S.Remove(inUrl); await d.Until(() => keys.Count == 1); d.Is(keys.Count == 1, "unfollowing the site's last feed removes it");
    }); }
    static async Task Do(this Drive d, Task t) { await d.Until(() => t.IsCompleted, 15000); await t; await d.Pump(100); }
}
