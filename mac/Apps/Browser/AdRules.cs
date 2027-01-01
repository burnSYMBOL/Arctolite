using System.Text;

namespace Arctolite.Services.Browser;

/// <summary>
/// Turns filter lists (EasyList's language, as uBlock Origin and AdGuard use it) into WebKit's content rules. WebKit
/// blocks by itself then, without this app seeing a single address. What its rules can't say is left out and counted.
/// </summary>
public sealed class AdRules
{
    /// <summary>WebKit takes 150,000 rules in one list.</summary>
    public const int Most = 145_000;
    public int Used { get; private set; } public int Skipped { get; private set; }
    readonly List<string> _block = new(), _important = new(), _allow = new(), _popups = new(); readonly HashSet<string> _seen = new();
    readonly Dictionary<string, HashSet<string>> _except = new(); readonly List<string> _generic = new(); readonly Dictionary<string, List<string>> _sites = new(); readonly HashSet<string> _noHide = new(), _noGeneric = new();
    int _most = Most; internal AdRules(int most) => _most = most; public AdRules() { }

    /// <summary>Reads lists and gives WebKit's JSON, in as many lists as needed ("Name", "Json").</summary>
    public List<(string Name, string Json)> Convert(IEnumerable<string> lines)
    {
        foreach (var raw in lines) { var l = raw.Trim(); if (l.Length < 3 || l[0] is '!' or '[' || l.StartsWith("# ", StringComparison.Ordinal)) continue; if (!_seen.Add(l)) continue; if (Read(l)) Used++; else Skipped++; }
        _seen.Clear(); var all = new List<(string, string)>();
        // Blocking: what is allowed must follow what it takes back, in every list; the page itself is never blocked.
        const string page = "{\"trigger\":{\"url-filter\":\".*\",\"resource-type\":[\"document\"],\"load-context\":[\"top-frame\"]},\"action\":{\"type\":\"ignore-previous-rules\"}}";
        var tail = _allow.Concat(_important).Append(page).Concat(_popups).ToList(); int room = Math.Max(1, _most - tail.Count), n = 0;
        if (_block.Count + _important.Count + _popups.Count > 0) foreach (var part in _block.Count == 0 ? [[]] : _block.Chunk(room)) all.Add(("block-" + ++n, Json(part.Concat(tail))));
        // Hiding: everywhere → not on sites that don't want that → on some sites → not where nothing may be hidden.
        var css = new List<string>(); foreach (var g in _generic.Where(s => !_except.ContainsKey(s)).Chunk(25)) css.Add(Hide(string.Join(",", g), null, null)); foreach (var s in _generic.Where(_except.ContainsKey)) if (!_except[s].Contains("")) css.Add(Hide(s, null, _except[s]));
        if (_noGeneric.Count > 0 && css.Count > 0) css.Add(Ignore(_noGeneric));
        foreach (var (where, sel) in _sites) foreach (var part in sel.Chunk(25)) css.Add(Hide(string.Join(",", part), where.Split(','), null));
        var end = _noHide.Count > 0 ? new[] { Ignore(_noHide) } : []; n = 0; foreach (var part in css.Chunk(_most - 1)) all.Add(("hide-" + ++n, Json(part.Concat(end)))); return all;
    }
    static string Json(IEnumerable<string> rules) => "[" + string.Join(",\n", rules) + "]";
    static string Q(string s) { var b = new StringBuilder("\""); foreach (var c in s) if (c is '"' or '\\') b.Append('\\').Append(c); else if (c < 32) b.Append(' '); else b.Append(c); return b.Append('"').ToString(); }
    static string Sites(IEnumerable<string> d) => "[" + string.Join(",", d.Select(x => Q("*" + x))) + "]";
    static string Hide(string selector, IEnumerable<string>? on, IEnumerable<string>? but) => "{\"trigger\":{\"url-filter\":\".*\"" + (on is null ? "" : ",\"if-domain\":" + Sites(on)) + (but is null ? "" : ",\"unless-domain\":" + Sites(but)) + "},\"action\":{\"type\":\"css-display-none\",\"selector\":" + Q(selector) + "}}";
    static string Ignore(IEnumerable<string> on) => "{\"trigger\":{\"url-filter\":\".*\",\"if-domain\":" + Sites(on) + "},\"action\":{\"type\":\"ignore-previous-rules\"}}";

    bool Read(string l)
    {
        int at = l.IndexOf('#'); if (at >= 0 && at + 1 < l.Length && l[at + 1] is '#' or '@' or '?' or '$' or '%') { if (l.AsSpan(at).StartsWith("##")) return Hiding(l[..at], l[(at + 2)..], false); if (l.AsSpan(at).StartsWith("#@#")) return Hiding(l[..at], l[(at + 3)..], true); if (at == 0 || l[at + 1] is '?' or '$' or '%') return false; }
        if (l.StartsWith("127.0.0.1 ", StringComparison.Ordinal) || l.StartsWith("0.0.0.0 ", StringComparison.Ordinal)) { var h = l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]; if (Domain(h) is not { } d || !d.Contains('.')) return false; l = "||" + d + "^"; }
        return Network(l);
    }

    static readonly string[] Extended = [":-abp-", ":has-text(", ":contains(", ":xpath(", ":upward(", ":remove", ":style(", ":matches-", ":min-text-length(", ":watch-attr(", ":nth-ancestor(", ":others(", "{", "}"];
    bool Hiding(string where, string sel, bool not)
    {
        sel = sel.Trim(); if (sel.Length == 0 || sel[0] is '+' or '^' || sel.Any(c => c > 126) || Extended.Any(sel.Contains)) return false;
        var on = new List<string>(); var but = new List<string>(); foreach (var x in where.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) { bool no = x[0] == '~'; if (Domain(no ? x[1..] : x) is { } d) (no ? but : on).Add(d); else if (no) return false; }
        if (where.Length > 0 && on.Count + but.Count == 0) return false;
        if (not) { var s = _except.TryGetValue(sel, out var e) ? e : _except[sel] = new(); if (where.Length == 0) s.Add(""); foreach (var d in on) s.Add(d); return true; }
        if (on.Count == 0) { _generic.Add(sel); if (but.Count > 0) { var s = _except.TryGetValue(sel, out var e) ? e : _except[sel] = new(); s.UnionWith(but); } return true; }
        if (but.Count > 0) return false; var key = string.Join(',', on.Order()); (_sites.TryGetValue(key, out var list) ? list : _sites[key] = new()).Add(sel); return true;
    }

    static readonly Dictionary<string, string> Types = new() { ["script"] = "script", ["image"] = "image", ["stylesheet"] = "style-sheet", ["css"] = "style-sheet", ["font"] = "font", ["media"] = "media", ["xmlhttprequest"] = "fetch", ["xhr"] = "fetch", ["websocket"] = "websocket", ["ping"] = "ping", ["beacon"] = "ping", ["other"] = "other", ["subdocument"] = "document", ["frame"] = "document" };
    bool Network(string l)
    {
        bool allow = l.StartsWith("@@", StringComparison.Ordinal); if (allow) l = l[2..]; string opts = ""; int dollar = l.Length > 1 && l[0] == '/' && l.LastIndexOf('/') is var slash and > 0 && slash > l.LastIndexOf('$') ? -1 : l.LastIndexOf('$'); if (dollar >= 0 && dollar + 1 < l.Length && (char.IsAsciiLetterOrDigit(l[dollar + 1]) || l[dollar + 1] == '~')) { opts = l[(dollar + 1)..]; l = l[..dollar]; }
        var types = new HashSet<string>(); var not = new HashSet<string>(); var on = new List<string>(); var but = new List<string>(); string load = ""; bool sharp = false, important = false, popup = false, whole = false, noHide = false, noGeneric = false;
        foreach (var o in opts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            bool no = o[0] == '~'; var k = (no ? o[1..] : o).ToLowerInvariant(); if (Types.TryGetValue(k, out var t)) { (no ? not : types).Add(t); continue; }
            switch (k)
            {
                case "third-party" or "3p": load = no ? "first-party" : "third-party"; break; case "first-party" or "1p": load = no ? "third-party" : "first-party"; break;
                case "match-case": sharp = !no; break; case "important": important = true; break; case "popup" when !no: popup = true; break; case "popup" or "document" or "doc" or "object" or "elemhide" or "ehide" when no: break; case "all" when !allow: popup = true; break;
                case "document" or "doc": if (!allow) return false; whole = true; break; case "elemhide" or "ehide" when allow: noHide = true; break; case "generichide" or "ghide" when allow: noGeneric = true; break; case "object": if (types.Count == 0 && opts.IndexOf(',') < 0) return false; break;
                case var d when d.StartsWith("domain=", StringComparison.Ordinal) || d.StartsWith("from=", StringComparison.Ordinal): foreach (var x in d[(d.IndexOf('=') + 1)..].Split('|', StringSplitOptions.RemoveEmptyEntries)) { bool n = x[0] == '~'; if (Domain(n ? x[1..] : x) is { } v) (n ? but : on).Add(v); else if (n) return false; } if (on.Count + but.Count == 0) return false; break;
                default: return false; // (csp, redirect, removeparam, badfilter…: nothing WebKit's rules can do)
            }
        }
        if (on.Count > 0 && but.Count > 0) { if (but.Any(b => on.Any(x => b.EndsWith("." + x, StringComparison.Ordinal)))) return false; but.Clear(); }
        if (whole || noHide || noGeneric) { if (HostOf(l) is not { } host) return false; if (whole) { _allow.Add(Ignore([host])); _noHide.Add(host); } if (noHide) _noHide.Add(host); if (noGeneric) _noGeneric.Add(host); return true; }
        if (Pattern(l) is not { } rx) return false; if (not.Count > 0 && types.Count == 0) { types = Types.Values.ToHashSet(); types.ExceptWith(not); }
        var b = new StringBuilder("{\"trigger\":{\"url-filter\":").Append(Q(rx)); if (sharp) b.Append(",\"url-filter-is-case-sensitive\":true"); if (load.Length > 0) b.Append(",\"load-type\":[\"").Append(load).Append("\"]"); if (on.Count > 0) b.Append(",\"if-domain\":").Append(Sites(on)); else if (but.Count > 0) b.Append(",\"unless-domain\":").Append(Sites(but)); var head = b.ToString();
        string Rule(IEnumerable<string>? t, string action) => head + (t is null ? "" : ",\"resource-type\":[" + string.Join(",", t.Order().Select(Q)) + "]") + "},\"action\":{\"type\":\"" + action + "\"}}";
        if (popup) { (allow ? _allow : _popups).Add(Rule(["popup"], allow ? "ignore-previous-rules" : "block")); if (types.Count == 0) return true; }
        (allow ? _allow : important ? _important : _block).Add(Rule(types.Count == 0 ? null : types, allow ? "ignore-previous-rules" : "block")); return true;
    }

    /// <summary>"||example.com^" → example.com.</summary>
    static string? HostOf(string p) { if (p.StartsWith("||", StringComparison.Ordinal)) p = p[2..]; else if (p.StartsWith("|https://", StringComparison.Ordinal)) p = p[9..]; else return null; return Domain(p.TrimEnd('^', '/', '|')); }
    static string? Domain(string d)
    {
        d = d.Trim().ToLowerInvariant(); if (d.StartsWith("www.", StringComparison.Ordinal) && d.Count(c => c == '.') > 1) d = d[4..]; if (d.Length is 0 or > 253 || d.EndsWith(".*", StringComparison.Ordinal)) return null;
        if (d.Any(c => c > 127)) try { d = new System.Globalization.IdnMapping().GetAscii(d); } catch (ArgumentException) { return null; } return d.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') ? d : null;
    }
    /// <summary>A filter's address pattern as the small regular expressions WebKit knows (no "or", no counts, no classes by name).</summary>
    internal static string? Pattern(string p)
    {
        if (p.Any(c => c > 126 || c < 33)) return null;
        if (p.Length > 2 && p[0] == '/' && p[^1] == '/') { var r = p[1..^1].Replace("\\/", "/").Replace("\\d", "[0-9]").Replace("\\w", "[a-zA-Z0-9_]"); if (r.IndexOfAny(['|', '{', '}']) >= 0 || r.Contains("(?") || r.Contains("*?") || r.Contains("+?") || r.Contains("[[") || System.Text.RegularExpressions.Regex.IsMatch(r, @"\\[a-zA-Z0-9]")) return null; return r; }
        var b = new StringBuilder(); bool end = false; if (p.StartsWith("||", StringComparison.Ordinal)) { b.Append("^[^:]+://([^/:]+\\.)?"); p = p[2..]; } else if (p.StartsWith('|')) { b.Append('^'); p = p[1..]; } if (p.EndsWith('|')) { end = true; p = p[..^1]; }
        p = p.Trim('*'); if (p.Length == 0) return b.Length == 0 ? ".*" : null;
        for (int i = 0; i < p.Length; i++) { var c = p[i]; if (c == '*') { if (i == 0 || p[i - 1] != '*') b.Append(".*"); } else if (c == '^') b.Append(i == p.Length - 1 && !p.Contains('/') && b.ToString().StartsWith("^[^:]+://", StringComparison.Ordinal) ? "[/:]" : "[^a-zA-Z0-9_.%-]"); else if (c is '.' or '+' or '?' or '$' or '(' or ')' or '[' or ']' or '{' or '}' or '|' or '\\') b.Append('\\').Append(c); else b.Append(c); }
        if (end) b.Append('$'); return b.ToString();
    }
}
