using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Services.Browser;

/// <summary>
/// User scripts, like Tampermonkey: install a .user.js (from Greasy Fork, OpenUserJS, any link or a file) and it runs
/// on the pages it names (@match / @include / @exclude), at the time it asks for (@run-at). The usual GM_ functions are
/// there: values, styles, cross-site requests (GM_xmlhttpRequest), open in tab, clipboard.
/// </summary>
public static class UserScripts
{
    public sealed class Script
    {
        public string File { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public string Description { get; set; } = "";
        public string? Source { get; set; }
        public bool Enabled { get; set; } = true;
        /// <summary>Whether it may show notifications (asked when it first wants to).</summary>
        public Arctolite.Core.Apps.Browser.PermissionState Notify { get; set; }
    }

    static string Dir => Path.Combine(BrowserEngine.DataDir, "UserScripts");
    static string IndexFile => Path.Combine(Dir, "scripts.json");

    public static List<Script> All()
    {
        try { if (System.IO.File.Exists(IndexFile)) return JsonSerializer.Deserialize<List<Script>>(System.IO.File.ReadAllText(IndexFile)) ?? new(); } catch { }
        return new();
    }

    static void Save(List<Script> list)
    {
        Directory.CreateDirectory(Dir);
        System.IO.File.WriteAllText(IndexFile, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>The ==UserScript== header as (key, value) pairs.</summary>
    public static List<(string key, string value)> Meta(string code)
    {
        var list = new List<(string, string)>();
        var m = Regex.Match(code, @"//\s*==UserScript==(.*?)//\s*==/UserScript==", RegexOptions.Singleline);
        if (!m.Success) return list;
        foreach (Match l in Regex.Matches(m.Groups[1].Value, @"^\s*//\s*@([\w:\-]+)\s*(.*?)\s*$", RegexOptions.Multiline))
            list.Add((l.Groups[1].Value.ToLowerInvariant(), l.Groups[2].Value));
        return list;
    }

    static readonly HttpClient Http = new(new SocketsHttpHandler { UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 30_000_000 };

    public static async Task<string> Download(string url) => await Http.GetStringAsync(url);

    /// <summary>Installs (or updates, by name) a script. Returns its name.</summary>
    public static string Install(string code, string? source)
    {
        var meta = Meta(code);
        var name = meta.FirstOrDefault(x => x.key == "name").value;
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("That isn't a user script (it has no ==UserScript== header with a @name).");
        var list = All();
        var existing = list.FirstOrDefault(s => s.Name == name);
        var file = existing?.File ?? (Regex.Replace(name, @"[^\w\- ]", "").Trim().Replace(' ', '-') is { Length: > 0 } n ? n : "script") + "-" + Guid.NewGuid().ToString("N")[..6] + ".user.js";
        Directory.CreateDirectory(Dir);
        System.IO.File.WriteAllText(Path.Combine(Dir, file), code);
        var s = existing ?? new Script { File = file };
        s.Name = name;
        s.Version = meta.FirstOrDefault(x => x.key == "version").value ?? "";
        s.Description = meta.FirstOrDefault(x => x.key == "description").value ?? "";
        s.Source = source ?? s.Source;
        if (existing is null) list.Add(s);
        Save(list);
        return name;
    }

    public static void SetEnabled(string file, bool on) { var l = All(); foreach (var s in l.Where(s => s.File == file)) s.Enabled = on; Save(l); }

    public static void LetNotify(string file, Arctolite.Core.Apps.Browser.PermissionState s) { var l = All(); foreach (var x in l.Where(x => x.File == file)) x.Notify = s; Save(l); }

    public static void Remove(string file)
    {
        var l = All();
        l.RemoveAll(s => s.File == file);
        Save(l);
        try { System.IO.File.Delete(Path.Combine(Dir, file)); } catch { }
        try { System.IO.File.Delete(ValuesFile(file)); } catch { }
    }

    // ───────── GM_setValue storage: one JSON file per script, in the browser's folder ─────────

    static string ValuesFile(string file) => Path.Combine(Dir, "values", Path.GetFileName(file) + ".json");
    static readonly object ValuesGate = new();

    static string ValuesJson(string file)
    {
        lock (ValuesGate)
        {
            try { var f = ValuesFile(file); if (System.IO.File.Exists(f)) { var t = System.IO.File.ReadAllText(f); using var _ = JsonDocument.Parse(t); return t; } } catch { }
            return "{}";
        }
    }

    /// <summary>A script stored or deleted a value (only their own channel leads here). True when something changed.</summary>
    public static bool SetValue(string file, string name, string? json)
    {
        if (!All().Any(s => s.File == file) || name.Length > 500 || json is { Length: > 2_000_000 }) return false;
        lock (ValuesGate)
        {
            var dict = new Dictionary<string, JsonElement>();
            try { var f = ValuesFile(file); if (System.IO.File.Exists(f)) dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(System.IO.File.ReadAllText(f)) ?? new(); } catch { }
            if (json is null) dict.Remove(name);
            else { using var doc = JsonDocument.Parse(json); dict[name] = doc.RootElement.Clone(); }
            Directory.CreateDirectory(Path.GetDirectoryName(ValuesFile(file))!);
            System.IO.File.WriteAllText(ValuesFile(file), JsonSerializer.Serialize(dict));
            return true;
        }
    }

    /// <summary>A script that must share the page's own variables: it says so, or asks for nothing special (@grant none), or uses unsafeWindow.</summary>
    static bool WithPage(string code, List<(string key, string value)> meta) => meta.Any(m => m.key == "inject-into" && m.value == "page") || meta.Where(m => m.key == "grant").Select(m => m.value).ToList() is var g && (g.Count == 0 || g.Contains("none") || g.Contains("unsafeWindow") || code.Contains("unsafeWindow")) && !meta.Any(m => m.key == "inject-into" && m.value == "content");

    /// <summary>
    /// One self-contained script per enabled user script (a broken one can't stop the others). They run apart from the
    /// page (the page can't see them or use what they may do), except those that need the page's own variables: these run
    /// in the page, without requests to other sites and without stored values, as the page could take both over.
    /// </summary>
    public static List<(string Code, bool InPage)> Injections()
    {
        var result = new List<(string, bool)>();
        foreach (var s in All().Where(s => s.Enabled))
        {
            string code;
            try { code = System.IO.File.ReadAllText(Path.Combine(Dir, Path.GetFileName(s.File))); } catch (IOException) { continue; }
            var meta = Meta(code); bool page = WithPage(code, meta);
            string J(IEnumerable<string> v) => JsonSerializer.Serialize(v.ToArray());
            var matches = meta.Where(m => m.key == "match").Select(m => m.value);
            var includes = meta.Where(m => m.key == "include").Select(m => m.value);
            var excludes = meta.Where(m => m.key is "exclude" or "exclude-match").Select(m => m.value);
            var runAt = meta.FirstOrDefault(m => m.key == "run-at").value ?? "document-idle";
            bool noframes = meta.Any(m => m.key == "noframes");
            var sb = new StringBuilder();
            sb.Append("(() => {\n");
            sb.Append($"const META = {{ matches: {J(matches)}, includes: {J(includes)}, excludes: {J(excludes)}, runAt: {JsonSerializer.Serialize(runAt)}, noframes: {(noframes ? "true" : "false")}, info: {{ script: {{ name: {JsonSerializer.Serialize(s.Name)}, version: {JsonSerializer.Serialize(s.Version)}, description: {JsonSerializer.Serialize(s.Description)} }}, scriptHandler: 'Arctolite Browser', version: {JsonSerializer.Serialize(Storage.Version)} }}, key: {JsonSerializer.Serialize(s.File)}, values: {(page ? "{}" : ValuesJson(s.File))} }};\n");
            sb.Append(page ? "const post = null;\n" : "const h = window.webkit.messageHandlers.arctolite, post = m => h.postMessage(m);\n");
            sb.Append(Runtime);
            sb.Append("\nconst __run = () => { try { (function(unsafeWindow, GM_info, GM_addStyle, GM_getValue, GM_setValue, GM_deleteValue, GM_listValues, GM_xmlhttpRequest, GM_openInTab, GM_setClipboard, GM_notification, GM_registerMenuCommand, GM_getResourceText, GM) {\n");
            sb.Append(code);
            sb.Append("\n}).call(window, window, META.info, GM_addStyle, GM_getValue, GM_setValue, GM_deleteValue, GM_listValues, GM_xmlhttpRequest, GM_openInTab, GM_setClipboard, GM_notification, GM_registerMenuCommand, () => '', GM); } catch (e) { console.error('[user script ' + META.info.script.name + ']', e); } };\n");
            sb.Append("start(__run);\n})();");
            result.Add((sb.ToString(), page));
        }
        return result;
    }

    /// <summary>The shared part of every script: page matching, run-at timing and the GM_ functions.</summary>
    const string Runtime = """
        if (META.noframes && window.top !== window) return;
        const esc = s => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
        const glob = g => new RegExp('^' + esc(g).replace(/\\\*/g, '.*') + '$');
        const pat = m => {
          if (m === '<all_urls>') return /^(https?|file|ftp):/;
          const x = /^(\*|https?|file|ftp):\/\/([^/]*)(\/.*)?$/.exec(m);
          if (!x) return glob(m);
          const [, sc, host, path] = x;
          let r = '^' + (sc === '*' ? 'https?' : sc) + ':\\/\\/';
          if (host === '*') r += '[^/]*';
          else if (host.startsWith('*.')) r += '([^/]*\\.)?' + esc(host.slice(2));
          else r += esc(host);
          if (!/:\d+$/.test(host) && host !== '*') r += '(:\\d+)?';
          r += esc(path || '/').replace(/\\\*/g, '.*') + '$';
          return new RegExp(r);
        };
        const inc = i => i.length > 2 && i.startsWith('/') && i.endsWith('/') ? new RegExp(i.slice(1, -1)) : glob(i);
        const url = location.href;
        const wanted = META.matches.some(m => pat(m).test(url)) || META.includes.some(i => inc(i).test(url));
        if (!wanted || META.excludes.some(e => inc(e).test(url) || pat(e).test(url))) return;
        // Values live in the browser, not the site's storage: the same on every site, and the site can't read them.
        const VALUES = META.values || {};
        const GM_getValue = (k, d) => Object.prototype.hasOwnProperty.call(VALUES, k) ? VALUES[k] : d;
        const GM_setValue = (k, v) => { VALUES[k] = v; if (post) post({ t: 'gmset', key: META.key, name: String(k), value: JSON.stringify(v === undefined ? null : v) }); };
        const GM_deleteValue = k => { delete VALUES[k]; if (post) post({ t: 'gmdel', key: META.key, name: String(k) }); };
        const GM_listValues = () => Object.keys(VALUES);
        const GM_addStyle = css => { const st = document.createElement('style'); st.textContent = css; (document.head || document.documentElement).appendChild(st); return st; };
        const GM_openInTab = (u) => { if (post) post({ t: 'gmopen', key: META.key, url: new URL(u, location.href).href }); };
        const GM_setClipboard = t => { if (post) post({ t: 'gmcopy', key: META.key, text: String(t) }); };
        const GM_notification = (d, a, image, b) => {
          const o = d && typeof d === 'object' ? { ...d, ondone: d.ondone || (typeof a === 'function' ? a : null) } : { text: d, title: a, onclick: b }, S = v => v === undefined || v === null ? '' : String(v).slice(0, 2000);
          const call = (f, ...x) => { if (typeof f === 'function') try { f.call(o, ...x); } catch (e) { console.error(e); } }; let clicked = false, shut = null;
          const done = () => { call(o.ondone, clicked); }, click = () => { clicked = true; call(o.onclick, { preventDefault() {} }); if (o.url) GM_openInTab(o.url); };
          (async () => {
            if (!post) { if (window.Notification && Notification.permission === 'granted') { const x = new Notification(S(o.title) || META.info.script.name, { body: S(o.text), tag: S(o.tag), silent: !!o.silent }); x.onclick = click; x.onclose = done; shut = () => x.close(); } return; }
            let r = null; try { r = await post({ t: 'gmnote', key: META.key, title: S(o.title) || META.info.script.name, text: S(o.text), tag: S(o.tag), silent: !!o.silent }); } catch {} if (!r || !r.id) { done(); return; } shut = () => post({ t: 'noteclose', id: r.id }).catch(() => {}); if (o.timeout > 0) setTimeout(shut, Number(o.timeout));
            for (;;) { let w = null; try { w = await post({ t: 'notewait', id: r.id }); } catch {} if (!w || !w.what || w.what === 'close') break; click(); } done();
          })(); return { remove: async () => { if (shut) shut(); } };
        };
        const GM_registerMenuCommand = () => 0;
        const GM_xmlhttpRequest = (o) => {
          let aborted = false;
          const done = d => {
            if (!d) d = { error: 'unavailable' };
            if (aborted) return;
            if (d.error) { o.onerror && o.onerror({ error: d.error, status: 0 }); return; }
            let response = d.responseText;
            if (o.responseType === 'json') { try { response = JSON.parse(d.responseText); } catch { response = null; } }
            const r = { status: d.status, statusText: d.statusText, responseText: d.responseText, response, finalUrl: d.finalUrl, responseHeaders: d.responseHeaders, readyState: 4 };
            o.onreadystatechange && o.onreadystatechange(r);
            o.onload && o.onload(r);
            o.onloadend && o.onloadend(r);
          };
          if (post) post({ t: 'gmxhr', key: META.key, method: o.method || 'GET', url: new URL(o.url, location.href).href, headers: o.headers || {}, data: typeof o.data === 'string' ? o.data : (o.data == null ? null : JSON.stringify(o.data)) }).then(done, () => done(null));
          else setTimeout(() => done(null), 0);
          return { abort: () => { aborted = true; o.onabort && o.onabort(); } };
        };
        const GM = {
          info: META.info,
          getValue: async (k, d) => GM_getValue(k, d), setValue: async (k, v) => GM_setValue(k, v),
          deleteValue: async k => GM_deleteValue(k), listValues: async () => GM_listValues(),
          addStyle: async css => GM_addStyle(css), openInTab: async u => GM_openInTab(u),
          setClipboard: async t => GM_setClipboard(t), notification: async d => GM_notification(d),
          registerMenuCommand: async () => 0,
          xmlHttpRequest: o => new Promise((res, rej) => GM_xmlhttpRequest({ ...o, onload: r => { o.onload && o.onload(r); res(r); }, onerror: e => { o.onerror && o.onerror(e); rej(e); } })),
        };
        const start = run => {
          if (META.runAt === 'document-start') run();
          else if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', run, { once: true });
          else run();
        };
        """;

    /// <summary>A GM_xmlhttpRequest from a user script: done here, so other sites can be reached. No cookies go along.</summary>
    public static async Task<string> Fetch(JsonElement msg)
    {
        try
        {
            var url = msg.GetProperty("url").GetString() ?? "";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new InvalidOperationException("Only web addresses can be fetched.");
            var method = msg.TryGetProperty("method", out var mm) ? mm.GetString() ?? "GET" : "GET";
            using var req = new HttpRequestMessage(new HttpMethod(method.ToUpperInvariant()), uri);
            string? contentType = null;
            if (msg.TryGetProperty("headers", out var hs) && hs.ValueKind == JsonValueKind.Object)
                foreach (var h in hs.EnumerateObject())
                {
                    var v = h.Value.ToString();
                    if (h.Name.Equals("content-type", StringComparison.OrdinalIgnoreCase)) { contentType = v; continue; }
                    req.Headers.TryAddWithoutValidation(h.Name, v);
                }
            if (msg.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String)
            {
                req.Content = new StringContent(data.GetString() ?? "");
                if (contentType is not null) req.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
            }
            using var res = await Http.SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();
            var headers = string.Join("\r\n", res.Headers.Concat(res.Content.Headers).Select(h => h.Key.ToLowerInvariant() + ": " + string.Join(", ", h.Value)));
            return new System.Text.Json.Nodes.JsonObject { ["status"] = (int)res.StatusCode, ["statusText"] = res.ReasonPhrase ?? "", ["responseText"] = text, ["finalUrl"] = res.RequestMessage?.RequestUri?.ToString() ?? url, ["responseHeaders"] = headers }.ToJsonString();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or FormatException or ArgumentException or KeyNotFoundException) { return new System.Text.Json.Nodes.JsonObject { ["error"] = ex.Message }.ToJsonString(); }
    }
}
