using System.Net.Http;
using System.Security.Cryptography;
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
    }

    static string Dir => Path.Combine(BrowserEngine.DataDir, "UserScripts");
    static string IndexFile => Path.Combine(Dir, "scripts.json");
    /// <summary>A secret for this run, so only the user scripts (not the pages) can ask for cross-site requests.</summary>
    public static readonly string Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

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

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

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

    /// <summary>A script stored or deleted a value (only scripts know the token). True when something changed.</summary>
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

    /// <summary>One self-contained script per enabled user script (a broken one can't stop the others).</summary>
    public static List<string> Injections()
    {
        var result = new List<string>();
        foreach (var s in All().Where(s => s.Enabled))
        {
            string code;
            try { code = System.IO.File.ReadAllText(Path.Combine(Dir, s.File)); } catch { continue; }
            var meta = Meta(code);
            string J(IEnumerable<string> v) => JsonSerializer.Serialize(v.ToArray());
            var matches = meta.Where(m => m.key == "match").Select(m => m.value);
            var includes = meta.Where(m => m.key == "include").Select(m => m.value);
            var excludes = meta.Where(m => m.key is "exclude" or "exclude-match").Select(m => m.value);
            var runAt = meta.FirstOrDefault(m => m.key == "run-at").value ?? "document-idle";
            bool noframes = meta.Any(m => m.key == "noframes");
            var info = JsonSerializer.Serialize(new { script = new { name = s.Name, version = s.Version, description = s.Description }, scriptHandler = "Arctolite Browser", version = Storage.Version });
            var sb = new StringBuilder();
            sb.Append("(() => {\n");
            sb.Append($"const META = {{ matches: {J(matches)}, includes: {J(includes)}, excludes: {J(excludes)}, runAt: {JsonSerializer.Serialize(runAt)}, noframes: {(noframes ? "true" : "false")}, info: {info}, key: {JsonSerializer.Serialize(s.File)}, values: {ValuesJson(s.File)} }};\n");
            sb.Append($"const TOKEN = {JsonSerializer.Serialize(Token)};\n");
            sb.Append(Runtime);
            sb.Append("\nconst __run = () => { try { (function(unsafeWindow, GM_info, GM_addStyle, GM_getValue, GM_setValue, GM_deleteValue, GM_listValues, GM_xmlhttpRequest, GM_openInTab, GM_setClipboard, GM_notification, GM_registerMenuCommand, GM_getResourceText, GM) {\n");
            sb.Append(code);
            sb.Append("\n}).call(window, window, META.info, GM_addStyle, GM_getValue, GM_setValue, GM_deleteValue, GM_listValues, GM_xmlhttpRequest, GM_openInTab, GM_setClipboard, GM_notification, GM_registerMenuCommand, () => '', GM); } catch (e) { console.error('[user script ' + META.info.script.name + ']', e); } };\n");
            sb.Append("start(__run);\n})();");
            result.Add(sb.ToString());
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
          r += esc(path || '/').replace(/\\\*/g, '.*') + '$';
          return new RegExp(r);
        };
        const inc = i => i.length > 2 && i.startsWith('/') && i.endsWith('/') ? new RegExp(i.slice(1, -1)) : glob(i);
        const url = location.href;
        const wanted = META.matches.some(m => pat(m).test(url)) || META.includes.some(i => inc(i).test(url));
        if (!wanted || META.excludes.some(e => inc(e).test(url) || pat(e).test(url))) return;
        // Values live in the browser, not the site's storage: the same on every site, and the site can't read them.
        const VALUES = META.values || {};
        const wv0 = window.chrome && window.chrome.webview;
        const send0 = wv0 ? wv0.postMessage.bind(wv0) : null;
        const GM_getValue = (k, d) => Object.prototype.hasOwnProperty.call(VALUES, k) ? VALUES[k] : d;
        const GM_setValue = (k, v) => { VALUES[k] = v; if (send0) send0({ t: 'gmset', token: TOKEN, key: META.key, name: String(k), value: JSON.stringify(v === undefined ? null : v) }); };
        const GM_deleteValue = k => { delete VALUES[k]; if (send0) send0({ t: 'gmdel', token: TOKEN, key: META.key, name: String(k) }); };
        const GM_listValues = () => Object.keys(VALUES);
        const GM_addStyle = css => { const st = document.createElement('style'); st.textContent = css; (document.head || document.documentElement).appendChild(st); return st; };
        const GM_openInTab = (u) => window.open(u, '_blank');
        const GM_setClipboard = t => { try { navigator.clipboard.writeText(String(t)); } catch {} };
        const GM_notification = (d) => { try { console.info('[notification]', typeof d === 'string' ? d : d.text); } catch {} };
        const GM_registerMenuCommand = () => 0;
        const wv = window.chrome && window.chrome.webview;
        const send = wv ? wv.postMessage.bind(wv) : null;
        const pending = {};
        // Replies are scrambled with a key only this script knows (the page can see the message but not read it).
        const unseal = (b64, key) => { const b = Uint8Array.from(atob(b64), c => c.charCodeAt(0)); for (let i = 0; i < b.length; i++) b[i] ^= key[i % key.length]; return JSON.parse(new TextDecoder().decode(b)); };
        if (wv) wv.addEventListener('message', e => { const d = e.data; if (d && d.t === 'gmxhr' && pending[d.id]) { const f = pending[d.id]; delete pending[d.id]; f(d); } });
        const GM_xmlhttpRequest = (o) => {
          const id = Math.random().toString(36).slice(2);
          const keyBytes = crypto.getRandomValues(new Uint8Array(32));
          const keyHex = Array.from(keyBytes, x => x.toString(16).padStart(2, '0')).join('');
          let aborted = false;
          pending[id] = sealed => {
            let d;
            try { d = unseal(sealed.enc, keyBytes); } catch { d = { error: 'unreadable reply' }; }
            if (aborted) return;
            if (d.error) { o.onerror && o.onerror({ error: d.error, status: 0 }); return; }
            let response = d.responseText;
            if (o.responseType === 'json') { try { response = JSON.parse(d.responseText); } catch { response = null; } }
            const r = { status: d.status, statusText: d.statusText, responseText: d.responseText, response, finalUrl: d.finalUrl, responseHeaders: d.responseHeaders, readyState: 4 };
            o.onreadystatechange && o.onreadystatechange(r);
            o.onload && o.onload(r);
            o.onloadend && o.onloadend(r);
          };
          if (send) send({ t: 'gmxhr', token: TOKEN, id, key: keyHex, method: o.method || 'GET', url: new URL(o.url, location.href).href, headers: o.headers || {}, data: typeof o.data === 'string' ? o.data : (o.data == null ? null : JSON.stringify(o.data)) });
          else setTimeout(() => o.onerror && o.onerror({ error: 'unavailable' }), 0);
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

    /// <summary>A GM_xmlhttpRequest from a user script (checked by token): done here, so other sites can be reached.</summary>
    public static async Task<object> Fetch(JsonElement msg)
    {
        string id = msg.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
        byte[] key;
        try { key = Convert.FromHexString(msg.GetProperty("key").GetString() ?? ""); } catch { key = Array.Empty<byte>(); }
        if (key.Length < 16) return new { t = "gmxhr", id, enc = "" };
        return new { t = "gmxhr", id, enc = Seal(await FetchPlain(msg, id), key) };
    }

    static string Seal(object reply, byte[] key)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(reply));
        for (int n = 0; n < bytes.Length; n++) bytes[n] ^= key[n % key.Length];
        return Convert.ToBase64String(bytes);
    }

    static async Task<object> FetchPlain(JsonElement msg, string id)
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
            return new { t = "gmxhr", id, status = (int)res.StatusCode, statusText = res.ReasonPhrase ?? "", responseText = text, finalUrl = res.RequestMessage?.RequestUri?.ToString() ?? url, responseHeaders = headers };
        }
        catch (Exception ex) { return new { t = "gmxhr", id, error = ex.Message }; }
    }
}
