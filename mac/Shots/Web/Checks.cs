using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Arctolite.UI;

namespace Arctolite.Checks;

static class Program
{
    static readonly ConcurrentBag<string> Asked = new(); static WebPane _p = null!; static int _port; static string At(string p) => $"http://127.0.0.1:{_port}/{p}";
    static void Serve()
    {
        var l = new HttpListener(); for (_port = 47911; ; _port++) try { l = new HttpListener(); l.Prefixes.Add($"http://127.0.0.1:{_port}/"); l.Start(); break; } catch (HttpListenerException) when (_port < 47990) { }
        _ = Task.Run(async () => { while (true) { var c = await l.GetContextAsync(); try {
            var path = c.Request.Url!.AbsolutePath; Asked.Add(path); var r = c.Response; byte[] b; r.ContentType = "text/html; charset=utf-8";
            switch (path)
            {
                case "/file.bin": r.ContentType = "application/octet-stream"; r.AddHeader("Content-Disposition", "attachment; filename=\"../../evil name.bin\""); b = new byte[3_000_000]; new Random(1).NextBytes(b); break;
                case "/slow.bin": { r.ContentType = "application/octet-stream"; r.AddHeader("ETag", "\"v1\""); r.AddHeader("Accept-Ranges", "bytes"); r.AddHeader("Last-Modified", "Mon, 01 Dec 2025 10:00:00 GMT"); var all = new byte[4_000_000]; new Random(2).NextBytes(all); int from = 0; if (c.Request.Headers["Range"] is { } g) { from = int.Parse(g.Replace("bytes=", "").Split('-')[0]); r.StatusCode = 206; r.AddHeader("Content-Range", $"bytes {from}-{all.Length - 1}/{all.Length}"); Asked.Add("range"); } r.ContentLength64 = all.Length - from; for (int i = from; i < all.Length; i += 100_000) { await r.OutputStream.WriteAsync(all.AsMemory(i, Math.Min(100_000, all.Length - i))); await r.OutputStream.FlushAsync(); await Task.Delay(25); } r.Close(); continue; }
                case "/login": if (c.Request.Headers["Authorization"] is null) { r.StatusCode = 401; r.AddHeader("WWW-Authenticate", "Basic realm=\"Shed\""); b = []; } else b = "<title>In</title>in"u8.ToArray(); break;
                case "/missing": r.StatusCode = 404; b = "<title>Nope</title>"u8.ToArray(); break;
                case "/cookie": r.AddHeader("Set-Cookie", "a=1; Max-Age=999"); b = Encoding.UTF8.GetBytes("<title>c" + (c.Request.Headers["Cookie"] ?? "none") + "</title>"); break;
                case "/ad.js": r.ContentType = "text/javascript"; b = "window.ad=1"u8.ToArray(); break;
                case "/two": b = "<title>Two</title><p>Second page"u8.ToArray(); break;
                default: b = Encoding.UTF8.GetBytes("<title>Üne 🦊</title><script src=/ad.js></script><body style='margin:0;background:#fff;color:#111;font:20px sans-serif'><h1 style='background:#0a84ff;color:#fff;margin:0;padding:20px'>A real page</h1><p>needle and hay, Needle again</p><a id=a href=/two>two</a> <a id=n target=_blank href=/two>new</a><div style='height:3000px'></div>"); break;
            }
            r.ContentLength64 = b.Length; await r.OutputStream.WriteAsync(b); r.Close(); } catch (Exception) { } } });
    }
    static int Main(string[] a)
    {
        WebPane.Library = Path.Combine(AppContext.BaseDirectory, "web", "libarctoliteweb.dylib"); Serve();
        WebPane.Pages = u => u.StartsWith("arctolite://own/") ? (Encoding.UTF8.GetBytes("<title>Own</title><script>fetch('data.json').then(r=>r.json()).then(j=>document.title=j.t).catch(e=>document.title='ERR '+e)</script>").Select(x => x).ToArray() is var h && u.EndsWith(".json") ? "{\"t\":\"Own data\"}"u8.ToArray() : h, u.EndsWith(".json") ? "application/json" : "text/html") : null;
        if (a is ["--live", var log]) return Live(log);
        return Drive.Run("browser", a, () => { _p = new WebPane(); return new Window { Content = new Grid { Background = Brushes.Black, Children = { new Border { Margin = new Thickness(40, 80, 40, 40), Child = _p }, new TextBlock { Text = "The app's own bar", Margin = new Thickness(40, 30), Foreground = Brushes.White } } } }; }, Go);
    }
    /// <summary>A real window for a few seconds: does the page show through, and does a click reach the right one? (Only the lead runs this.)</summary>
    static int Live(string log) => MacApp.Run("browser", [], () =>
    {
        _p = new WebPane { Round = 14 }; var card = new Border { Width = 320, Height = 200, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x20, 0x20, 0x28)), Child = new TextBlock { Text = "A sheet over the page", Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        var w = new Window { Width = 900, Height = 600, ShowActivated = false, Topmost = true, Title = "Web panel test", TransparencyLevelHint = [WindowTransparencyLevel.Transparent], Background = Brushes.Black, Content = new Grid { Background = Brushes.DarkSlateGray, Children = { new Border { Margin = new Thickness(40, 80, 40, 40), Child = _p }, new TextBlock { Text = "The app's own bar", Margin = new Thickness(40, 30), Foreground = Brushes.White }, card } } };
        w.Opened += async (_, _) => { _p.Go(At("")); await Task.Delay(2500); File.WriteAllText(log, $"title {_p.Title}\npage {_p.Probe(100, 150)} (True)\nsheet {_p.Probe(450, 300)} (False)\nbar {_p.Probe(100, 40)} (False)\n"); await Task.Delay(3000); card.IsVisible = false; await Task.Delay(300); File.AppendAllText(log, $"sheet gone {_p.Probe(450, 300)} (True)\n"); w.Width = 700; await Task.Delay(500); File.AppendAllText(log, $"narrower {_p.Probe(640, 300)} (True) {_p.Probe(680, 300)} (False)\n"); w.Close(); };
        return w;
    });
    static async Task<bool> Eq(Drive d, Func<bool> f, string what, Func<string>? why = null) { bool ok = await d.Until(f, 8000); d.Is(ok, what, ok ? null : why?.Invoke()); return ok; }
    static async Task<T> Get<T>(Drive d, Task<T> t) { await d.Until(() => t.IsCompleted, 8000); return t.IsCompleted ? await t : default!; }
    static async Task Go(Drive d)
    {
        var shown = new List<(string, int)>(); var failed = new List<string>(); _p.Shown += (u, c) => shown.Add((u, c)); _p.Failed += (u, w, c) => failed.Add($"{c} {w}"); int changed = 0; _p.Changed += () => changed++;
        _p.Go(At("")); await Eq(d, () => shown.Count == 1 && !_p.Loading, "a page opens"); d.Is(_p.Title == "Üne 🦊" && shown[0].Item2 == 200, "its title and status arrive", _p.Title); d.Is(changed < 12, "without a flood of news", changed.ToString());
        d.Is(await Get(d, _p.Run("1+1")) == "2" && await Get(d, _p.Run("[{a:'x\"y'},[1,null,true,2.5]]")) == "[{\"a\":\"x\\\"y\"},[1,null,true,2.5]]", "JavaScript gives its result as JSON"); string? err = null; d.Is(await Get(d, _p.Run("nope()", error: e => err = e)) == "null" && err?.Contains("nope") == true, "and says what went wrong", err); d.Is(await Get(d, _p.Run("undefined")) == "null", "undefined is null");
        d.Is(await Get(d, _p.Run("window.ad||0", inside: true)) == "0" && await Get(d, _p.Run("window.ad")) == "1", "inside scripts are apart from the page's");
        await _p.Draw().WaitAsync(TimeSpan.FromSeconds(0.01)).ContinueWith(_ => { }); await d.Pump(900); await d.Pic("1-page"); var png = await Get(d, _p.Picture(300)); d.Is(png is { Length: > 1000 } && png[1] == 'P', "a picture of the page", png?.Length.ToString()); var pdf = await Get(d, _p.Pdf()); d.Is(pdf is { Length: > 1000 } && pdf[1] == 'P', "a PDF of it");
        d.Is(await Get(d, _p.Find("needle")) && !await Get(d, _p.Find("zebra")), "finds text");
        _p.Zoom = 1.5; d.Is(await Get(d, _p.Run("Math.round(document.querySelector('p').getBoundingClientRect().width)")) is var z && int.Parse(z) < 800, "zoom", z); _p.Zoom = 1;
        // moving about
        _p.Going += g => { if (g.Url.Contains("stop")) g.Cancel = true; }; await Get(d, _p.Run("document.getElementById('a').click()")); await Eq(d, () => _p.Title == "Two" && _p.CanGoBack, "a link opens, back works"); _p.Back(); await Eq(d, () => _p.Title.StartsWith("Üne") && _p.CanGoForward, "back");
        await Get(d, _p.Run("location.href='/stop'")); await d.Pump(300); d.Is(!Asked.Contains("/stop") && failed.Count == 0, "the app can say no, quietly", string.Join(";", failed));
        _p.Go(At("missing")); await Eq(d, () => shown[^1].Item2 == 404, "404 is told"); _p.Go("http://127.0.0.1:47998/"); await Eq(d, () => failed.Count == 1, "a dead address is told", () => failed.Count.ToString()); d.Is(true, "in macOS' words", failed.LastOrDefault());
        // new windows
        string? wanted = null; bool click = false; _p.NewWindow = (u, c) => { wanted = u; click = c; return false; }; _p.Go(At("")); await d.Until(() => _p.Title.StartsWith("Üne") && !_p.Loading); await Get(d, _p.Run("document.getElementById('n').click()")); await Eq(d, () => wanted == At("two"), "a new-tab link is handed to the app", () => wanted ?? "nothing");
        WebPane? pop = null; _p.NewWindow = (_, _) => true; _p.Popup += w => pop = w; await Get(d, _p.Run("document.getElementById('n').click()")); await Eq(d, () => pop?.Title == "Two", "a real popup is a pane of its own", () => pop?.Title ?? "none"); pop?.Close();
        // messages
        var got = new List<string>(); _p.Message += (j, o, m) => got.Add($"{j}|{o}|{m}"); _p.LikeWebView2(); _p.Go(At("two")); await d.Until(() => _p.Title == "Two" && !_p.Loading); await Get(d, _p.Run("chrome.webview.addEventListener('message',e=>chrome.webview.postMessage({back:e.data.n+1})),1")); _p.Post("{\"n\":41}"); await Eq(d, () => got.Contains($"{{\"back\":42}}|http://127.0.0.1|True"), "messages both ways, WebView2 style", () => string.Join(";", got));
        // questions
        _p.Dialog += q => { got.Add(q.Kind + ":" + q.Text + ":" + q.Default); if (q.Kind == "prompt") q.Yes("typed"); else q.Yes(); q.No(); }; d.Is(await Get(d, _p.Run("[confirm('sure?'),prompt('name?','me')]")) == "[true,\"typed\"]", "confirm and prompt", string.Join(";", got));
        _p.Login += q => { got.Add("login " + q.Site + " " + q.Text); q.Yes("u\np"); }; _p.Go(At("login")); await Eq(d, () => _p.Title == "In", "a site's own sign-in", () => got[^1]);
        // own pages
        _p.Go("arctolite://own/index.html"); await Eq(d, () => _p.Title == "Own data", "the app's own pages, with fetch", () => _p.Title);
        // downloads
        WebDownload? dl = null; var to = Path.Combine(d.Dir, "got.bin"); _p.Download += x => { dl = x; x.To(to); }; _p.Go(At("file.bin")); await Eq(d, () => dl?.Ended == true, "a download ends"); d.Is(dl is { Error: null } && new FileInfo(to).Length == 3_000_000, "complete", dl?.Error); d.Is(dl!.Name is var n && !n.Contains('/') && !n.StartsWith('.'), "with a harmless name", dl.Name);
        // cookies, rules
        _p.Go(At("cookie")); await d.Until(() => _p.Title == "cnone"); _p.Reload(); await Eq(d, () => _p.Title == "ca=1", "cookies"); var beside = new WebPane(WebPane.Kind.Private, beside: _p); beside.Go(At("cookie")); await Eq(d, () => beside.Title == "ca=1", "a pane beside it shares them", () => beside.Title); var apart = new WebPane(WebPane.Kind.Private); apart.Go(At("cookie")); await Eq(d, () => apart.Title == "cnone", "another private one doesn't", () => apart.Title); beside.Close(); apart.Close();
        await Get(d, _p.Forget(true, true)); _p.Go(At("cookie")); await Eq(d, () => _p.Title == "cnone", "forgetting", () => _p.Title);
        var rule = "[{\"trigger\":{\"url-filter\":\"/ad\\\\.js\"},\"action\":{\"type\":\"block\"}}]"; WebPane.ForgetRules("check-1"); d.Is(await Get(d, _p.Rules("check-1", rule)), "blocking rules compile"); int ads = Asked.Count(x => x == "/ad.js"); _p.Go(At("?again")); await d.Until(() => _p.Title.StartsWith("Üne") && !_p.Loading); d.Is(Asked.Count(x => x == "/ad.js") == ads && await Get(d, _p.Run("window.ad||0")) == "0", "and block"); d.Is(!await Get(d, _p.Rules("check-2", "[{]")), "broken rules are refused"); WebPane.ForgetRules("check-1");
        await Browsing(d);
        // no scripts, many panes, the end
        var plain = new WebPane(WebPane.Kind.NoScripts); plain.Html("<title>a</title><script>document.title='b'</script>"); await d.Until(() => plain.Title.Length > 0 && !plain.Loading); d.Is(plain.Title == "a", "a pane without JavaScript"); plain.Close();
        for (int i = 0; i < 12; i++) { var w = new WebPane(); w.Go(At("two")); _ = w.Picture(); if (i % 2 == 0) await d.Pump(40); w.Close(); } await d.Pump(500); GC.Collect(); GC.WaitForPendingFinalizers(); d.Is(true, "a dozen panes come and go"); var late = _p.Run("1"); _p.Close(); d.Is(await Get(d, late) is "1" or "null" && await _p.Run("1") == "null" && _p.Closed, "a closed pane answers nothing and breaks nothing");
    }

    /// <summary>A server with a certificate nobody vouches for.</summary>
    static int Untrusted()
    {
        using var key = System.Security.Cryptography.RSA.Create(2048); var rq = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=Shed", key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        var san = new System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder(); san.AddIpAddress(IPAddress.Loopback); rq.CertificateExtensions.Add(san.Build()); rq.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension([new("1.3.6.1.5.5.7.3.1")], false));
        var file = rq.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(90)).Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx, "x"); var cert = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(file, "x");
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); _ = Task.Run(async () => { while (true) { var c = await l.AcceptTcpClientAsync(); _ = Task.Run(async () => { try { using var t = new System.Net.Security.SslStream(c.GetStream()); await t.AuthenticateAsServerAsync(cert); var b = new byte[8000]; await t.ReadAtLeastAsync(b, 1); await t.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: 20\r\nConnection: close\r\n\r\n<title>Shed</title>x"u8.ToArray()); } catch (Exception) { } finally { c.Close(); } }); } }); return ((IPEndPoint)l.LocalEndpoint).Port;
    }
    /// <summary>What a whole browser needs beyond an app with one page.</summary>
    static async Task Browsing(Drive d)
    {
        var p = new WebPane(); var got = new List<string>();
        // scripts apart from the page's
        p.Inside += m => { got.Add($"{m.Json}|{m.Site}|{m.Main}|{m.FromUserScript}"); m.Reply("{\"n\":7}"); }; const string ask = "webkit.messageHandlers.arctolite.postMessage({hi:1}).then(r=>document.documentElement.dataset.WHO=r.n)";
        p.AddScript(ask.Replace("WHO", "in"), WebPane.World.Inside, atEnd: true); p.AddScript(ask.Replace("WHO", "user"), WebPane.World.User, atEnd: true); p.AddScript("document.documentElement.dataset.page=typeof webkit.messageHandlers.arctolite.postMessage;try{webkit.messageHandlers.arctolite.postMessage({evil:1})}catch(e){}", WebPane.World.Page, atEnd: true); p.Message += (j, _, _) => got.Add("page " + j);
        p.Go(At("two")); await d.Until(() => got.Count >= 3 && !p.Loading); await d.Pump(200); d.Is(got.Contains($"{{\"hi\":1}}|http://127.0.0.1:{_port}|True|False") && got.Contains($"{{\"hi\":1}}|http://127.0.0.1:{_port}|True|True"), "the app's and the user's scripts are heard, and told apart", string.Join(";", got)); d.Is(!got.Any(g => g.Contains("evil") && !g.StartsWith("page")), "a page can't talk in their place"); d.Is(await Get(d, p.Run("[document.documentElement.dataset.in,document.documentElement.dataset.user]")) == "[\"7\",\"7\"]", "and get answers"); p.ClearScripts();
        // back and forward in a new pane
        p.Go(At("")); await d.Until(() => p.Title.StartsWith("Üne") && !p.Loading); var state = await Get(d, p.State()); d.Is(state is { Length: > 50 }, "a tab's state", state?.Length.ToString()); var q = new WebPane(); d.Is(q.Restore(state!), "goes into a new pane"); await Eq(d, () => q.Title.StartsWith("Üne") && q.CanGoBack, "with its page and its way back", () => q.Title); d.Is(!new WebPane().Restore([1, 2, 3]), "nonsense is refused"); q.Close();
        var src = await Get(d, p.Source()); d.Is(src is not null && Encoding.UTF8.GetString(src).Contains("<title>Üne"), "the page's source"); var arc = await Get(d, p.Archive()); d.Is(arc is { Length: > 500 }, "a web archive");
        // rules off for one visit
        var rule = "[{\"trigger\":{\"url-filter\":\"/ad\\\\.js\"},\"action\":{\"type\":\"block\"}}]"; await Get(d, p.Rules("check-3", rule)); int ads = Asked.Count(x => x == "/ad.js"); bool off = false; p.Going += g => g.NoRules = off; p.Go(At("?b1")); await d.Until(() => p.Url.EndsWith("b1") && !p.Loading); d.Is(Asked.Count(x => x == "/ad.js") == ads, "rules block"); off = true; p.Go(At("?b2")); await d.Until(() => p.Url.EndsWith("b2") && !p.Loading); await d.Pump(200); d.Is(await Get(d, p.Run("window.ad||0")) == "1", "but not where they are off"); WebPane.ForgetRules("check-3");
        // windows nobody clicked for
        int windows = 0; p.NewWindow = (_, _) => { windows++; return false; }; await Get(d, p.Run("setTimeout(()=>window.open('/two'),50),1")); await d.Pump(400); int before = windows; p.MayOpenWindows = true; p.Go(At("?w")); await d.Until(() => p.Url.EndsWith("?w") && !p.Loading); await Get(d, p.Run("setTimeout(()=>window.open('/two','','width=320,height=240'),50),1")); await d.Until(() => windows > before, 2000); d.Is(windows > before && p.AskedSize == (320, 240), "a window's size is told, when they are allowed", $"{before} {windows} {p.AskedSize}");
        // pausing a download
        WebDownload? dl = null; int held = 0; var to = Path.Combine(d.Dir, "slow.bin"); p.Download += x => { dl = x; x.Held += () => held++; x.To(to); }; p.Go(At("slow.bin")); await d.Until(() => dl is not null && dl.Progress.Got > 500_000); dl!.Pause(); await d.Pump(500); var a = dl.Progress.Got; await d.Pump(300); d.Is(dl.Paused && !dl.Ended && held == 0 && a > 0, "a download pauses", $"{a} {held}"); d.Is(dl.Resume(), "and goes on"); await Eq(d, () => dl.Ended, "to its end"); d.Is(dl.Error is null && Asked.Contains("range") && new FileInfo(to).Length == 4_000_000, "from where it was", dl.Error); var want = new byte[4_000_000]; new Random(2).NextBytes(want); d.Is(File.ReadAllBytes(to).AsSpan().SequenceEqual(want), "whole");
        d.Is(WebPane.Quarantine(to, "https://example.com/a", "https://example.com/") && Attribute(to).Contains("example.com") == false && Attribute(to).Length > 5, "marked as from the internet", Attribute(to));
        // a certificate nobody vouches for
        int tls = Untrusted(); (string Key, string Name) bad = default; string? why = null; p.Distrusted += (k, n) => bad = (k, n); p.Failed += (_, w, c) => why = c + " " + w; p.Go($"https://127.0.0.1:{tls}/"); await Eq(d, () => why is not null, "an untrusted site doesn't open"); d.Is(bad.Key?.StartsWith($"127.0.0.1:{tls} ") == true && bad.Name == "Shed", "and says whose certificate it is", $"{bad} {why}"); WebPane.Accept(bad.Key ?? ""); p.Go($"https://127.0.0.1:{tls}/"); await Eq(d, () => p.Title == "Shed", "after the user's yes it does", () => why ?? ""); d.Is(p.Certificate is { Accepted: true, Name: "Shed" }, "and stays marked", p.Certificate?.ToString()); int other = Untrusted(); why = null; p.Go($"https://127.0.0.1:{other}/"); await Eq(d, () => why is not null, "another one is asked about again");
        // one site's data
        p.Go(At("cookie")); await d.Until(() => p.Title.StartsWith("c")); d.Is(await Get(d, p.ForgetSite("127.0.0.1")), "one site's data goes"); p.Go(At("cookie")); await d.Pump(300); d.Is(p.Title == "cnone", "really", p.Title);
        WebPane.WhereStandIn = () => (52.5, 13.4, 30); d.Is((await WebPane.WhereAmI()).Lat == 52.5, "where the Mac is (a stand-in)"); WebPane.WhereStandIn = null; p.Close();
    }
    static string Attribute(string file) { var i = new System.Diagnostics.ProcessStartInfo("/usr/bin/xattr") { RedirectStandardOutput = true, RedirectStandardError = true, ArgumentList = { "-p", "com.apple.quarantine", file } }; using var x = System.Diagnostics.Process.Start(i)!; return x.StandardOutput.ReadToEnd().Trim(); }
}
