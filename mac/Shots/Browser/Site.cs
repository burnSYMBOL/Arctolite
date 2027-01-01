using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace Arctolite.Checks;

/// <summary>A small website on this Mac (127.0.0.1 only), good and bad pages.</summary>
static class Site
{
    public static readonly ConcurrentQueue<string> Asked = new(); static int _port; /// <summary>More pages, from the checks (path to HTML); what was posted to them.</summary>
    public static readonly ConcurrentDictionary<string, Func<HttpListenerRequest, string>> More = new(); public static readonly ConcurrentQueue<string> Posted = new(); public static string At(string p = "") => $"http://127.0.0.1:{_port}/{p}"; public static string Local(string p = "") => $"http://127.0.0.1:{_port + 100}/{p}";
    static string Article => "<!doctype html><title>How bread rises</title><style>body{font:17px Georgia;margin:0;background:#fbf7f0;color:#222}header{background:#8b4a2b;color:#fff;padding:26px 60px;font-size:30px}main{max-width:760px;margin:30px auto;padding:0 20px;line-height:1.6}</style><header>The Baker's Page</header><main><article><h1>How bread rises</h1><p class=byline>By Ada Crumb</p>" + string.Concat(Enumerable.Range(1, 14).Select(i => $"<p>Paragraph {i}: yeast eats the sugar in the dough, and gives off gas, which the gluten holds in small bubbles, so the loaf grows. A warm kitchen helps, a cold one slows it down, and salt keeps it in check, as every baker knows.</p>")) + "<script>document.title='How bread rises'</script></article></main>";
    public static string Plain(string title, string body) => $"<!doctype html><title>{title}</title><link rel=icon href=/icon.png><body style='margin:0;font:18px -apple-system'><div style='background:linear-gradient(120deg,#0a84ff,#5e5ce6);color:#fff;padding:34px 40px;font-size:30px;font-weight:700'>{title}</div><div style='padding:24px 40px;line-height:1.7'>{body}</div>";
    static int _tls; public static string Safe(string p = "") => $"https://127.0.0.1:{_tls}/{p}";
    /// <summary>The same over HTTPS with a certificate nobody vouches for (made here, in memory).</summary>
    public static void StartTls(string name = "wrong.example")
    {
        using var key = System.Security.Cryptography.RSA.Create(2048); var q = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=" + name, key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1); using var made = q.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(30));
        var cert = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(made.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx, "x"), "x"); var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); _tls = ((IPEndPoint)l.LocalEndpoint).Port;
        _ = Task.Run(async () => { while (true) { var c = await l.AcceptTcpClientAsync(); _ = Task.Run(async () => { try { using (c) { using var s = new System.Net.Security.SslStream(c.GetStream()); await s.AuthenticateAsServerAsync(cert); var r = new StreamReader(s, Encoding.ASCII); var first = await r.ReadLineAsync(); while (await r.ReadLineAsync() is { Length: > 0 }) { } if (first is null) return; Asked.Enqueue("tls " + first.Split(' ')[1]); var b = Encoding.UTF8.GetBytes(Plain("Over TLS", "<p>Private words.</p>")); await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {b.Length}\r\nConnection: close\r\n\r\n")); await s.WriteAsync(b); } } catch (Exception e) when (e is IOException or System.Security.Authentication.AuthenticationException or System.Net.Sockets.SocketException) { } }); } });
    }
    public static void Start(byte[] icon)
    {
        HttpListener l = null!; for (_port = 48010; ; _port++) try { l = new HttpListener(); l.Prefixes.Add($"http://127.0.0.1:{_port}/"); l.Prefixes.Add($"http://127.0.0.1:{_port + 100}/"); l.Start(); break; } catch (HttpListenerException) when (_port < 48090) { }
        _ = Task.Run(async () => { while (true) { var c = await l.GetContextAsync(); _ = Task.Run(() => Answer(c)); } });
        async Task Answer(HttpListenerContext c)
        {
            try
            {
                var path = c.Request.Url!.PathAndQuery; Asked.Enqueue(path); var r = c.Response; r.ContentType = "text/html; charset=utf-8"; byte[] T(string s) => Encoding.UTF8.GetBytes(s); byte[] b; if (c.Request.HttpMethod == "POST") Posted.Enqueue(await new StreamReader(c.Request.InputStream).ReadToEndAsync()); if (More.TryGetValue(c.Request.Url.AbsolutePath, out var made)) { if (c.Request.Url.AbsolutePath.EndsWith(".js")) r.ContentType = "text/javascript"; b = T(made(c.Request)); } else switch (c.Request.Url.AbsolutePath)
                {
                    case "/icon.png": r.ContentType = "image/png"; b = icon; break; case "/article": b = T(Article); break; case "/ads.js": r.ContentType = "text/javascript"; b = T("document.getElementById('ad').textContent='AD LOADED'"); break;
                    case "/ads": b = T(Plain("With an ad", "<p id=ad>no ad</p><p class=sponsored id=sp>Sponsored box</p><script src=/ads.js></script>")); break; case "/two": b = T(Plain("Second page", "<p>Back is over there. <a href=/three>three</a></p>")); break; case "/three": b = T(Plain("Third page", "<p>Three.</p>")); break;
                    case "/file": r.ContentType = "application/octet-stream"; r.AddHeader("Content-Disposition", "attachment; filename=\"Report ‮fdp.command\""); b = new byte[400_000]; break; case "/pdf": r.ContentType = "application/zip"; r.AddHeader("Content-Disposition", "attachment; filename=\"Holiday pictures.zip\""); b = new byte[1_200_000]; break;
                    case "/slow": { r.ContentType = "application/octet-stream"; r.AddHeader("Content-Disposition", "attachment; filename=\"Big film.bin\""); r.ContentLength64 = 40_000_000; var part = new byte[200_000]; for (int i = 0; i < 200; i++) { await r.OutputStream.WriteAsync(part); await Task.Delay(60); } r.Close(); return; }
                    case "/dialogs": b = T(Plain("Nag", "<script>setTimeout(()=>{for(let i=0;i<9;i++)alert('Your Mac is infected! '+i);document.title='Nag over'},50)</script>")); break; case "/ask": b = T(Plain("Questions", "<button id=c onclick=\"document.title='c:'+confirm('Delete everything?')\">confirm</button><button id=p onclick=\"document.title='p:'+prompt('Your name?','Ada')\">prompt</button>")); break;
                    case "/form": b = T(Plain("A form", "<input id=i> <textarea id=t></textarea>")); break; case "/where": b = T(Plain("Where", "<script>navigator.geolocation.getCurrentPosition(p=>document.title='at '+p.coords.latitude,e=>document.title='no '+e.code)</script>")); break;
                    case "/pop": b = T(Plain("Pop", "<a id=n target=_blank href=/two>new tab</a> <button id=w onclick=\"window.open('/three','x','width=420,height=300')\">window</button><script>window.open('/two?auto')</script>")); break;
                    case "/bad": b = T(Plain("Links", "<a id=j href=\"javascript:document.title='js ran'\">js</a><a id=d href=\"data:text/html,<title>Bank</title>\">data</a><a id=f href=\"file:///etc/hosts\">file</a><a id=m href=\"mailto:a@example.com\">mail</a><a id=z href=\"zoommtg://x\">zoom</a>")); break; case "/evil": b = T("<title>🔒 https://bank.example — ‮gnp.exe" + new string('x', 500) + "</title><p>spoof"); break;
                    case "/script.user.js": r.ContentType = "text/javascript"; b = T("// ==UserScript==\n// @name Green titles\n// @description Paints headings green\n// @match http://127.0.0.1/*\n// @grant GM_setValue\n// @grant GM_getValue\n// @grant GM_addStyle\n// ==/UserScript==\nGM_addStyle('body{outline:3px solid green}');GM_setValue('n',(GM_getValue('n',0))+1);document.documentElement.dataset.gm=GM_getValue('n');"); break;
                    case "/themed": b = T("<!doctype html><title>Themed</title><style>:root{color-scheme:light dark}body{margin:0;padding:40px;font:20px -apple-system;background:#fff;color:#111}@media(prefers-color-scheme:dark){body{background:#101014;color:#eee}}</style><h1>Themed</h1><p>Follows the look.</p>"); break;
                    case "/login": b = T(Plain("Login", "<button id=y onclick=\"opener.document.title='back: '+confirm('Sure?');window.close()\">finish</button><a id=o href=/two target=_blank>more</a>")); break; case "/opener": b = T(Plain("Opener", "<button id=w onclick=\"window.open('/login','x','width=420,height=300')\">sign in</button>")); break;
                    case "/basic": if (c.Request.Headers["Authorization"] == "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("gate:open-sesame-9"))) b = T(Plain("Behind the gate", "<p>In.</p>")); else { r.StatusCode = 401; r.AddHeader("WWW-Authenticate", "Basic realm=\"Gate\""); b = T(Plain("No", "401")); } break;
                    case "/missing": r.StatusCode = 404; b = T(Plain("Not here", "404")); break; case "/iframe": b = T(Plain("Frame", $"<iframe src='{Local("where")}'></iframe>")); break;
                    default: b = T(Plain(path == "/" ? "Front page" : "Page " + path[1..], "<p>needle in hay. Another Needle, and a needle.</p><p><a id=two href=/two>Second page</a></p>" + string.Concat(Enumerable.Repeat("<p>Plenty of words to scroll past, so the page is long enough to look like one.</p>", 30)))); break;
                }
                r.ContentLength64 = b.Length; await r.OutputStream.WriteAsync(b); r.Close();
            }
            catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException) { }
        }
    }
}
