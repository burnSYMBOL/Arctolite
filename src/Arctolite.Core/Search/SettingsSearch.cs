using System.Globalization;
using System.Text;

namespace Arctolite.Core.Search;

/// <summary>What an entry in Arctolite's own Settings is.</summary>
public enum SettingsEntryKind
{
    /// <summary>A page in the list on the left (General, Appearance…).</summary>
    Category,
    /// <summary>A section heading on a page.</summary>
    Section,
    /// <summary>A setting's row (a switch, choices, a slider, a button…).</summary>
    Row,
    /// <summary>A note between rows.</summary>
    Note,
    /// <summary>Something inside a sheet a row opens (Clock and date, Arctolite AI's settings…): <see cref="SettingsEntry.Parent"/> is that row.</summary>
    SheetItem,
}

/// <summary>
/// One searchable thing in Settings, as registered while the page is built. <see cref="Occurrence"/> tells rows with
/// the same title on one page apart (the first is 0), so a result can scroll to the right one. <see cref="Target"/> is
/// an optional key the UI uses to open something other than the row (a sheet section).
/// </summary>
public sealed record SettingsEntry(
    string Category, string? Section, string Title, string? Description, SettingsEntryKind Kind,
    int Occurrence = 0, string? Parent = null, IReadOnlyList<string>? Keywords = null, string? Target = null);

/// <summary>A match: the entry, its score, and where to highlight the matched words in its title and description.</summary>
public sealed record SettingsHit(SettingsEntry Entry, double Score, IReadOnlyList<TextSpan> TitleSpans, IReadOnlyList<TextSpan> DescriptionSpans);

/// <summary>A run of characters to highlight.</summary>
public readonly record struct TextSpan(int Start, int Length);

/// <summary>Search results for one Settings page, in the order of the pages.</summary>
public sealed record SettingsHitGroup(string Category, IReadOnlyList<SettingsHit> Hits);

/// <summary>
/// Search in Arctolite's Settings: "ai" finds Arctolite AI's rows (and the model, voice and island ones), "wifi" finds
/// Arctolite Center, "dark" finds the looks. Every word of the query must match (the title, the description, the
/// section, extra keywords, or a synonym of the word); titles count most. Words of one or two letters match whole
/// words only (so "ai" isn't found inside "maintain"), or the start of a title word. Pure logic, no WPF.
/// </summary>
public static class SettingsSearch
{
    /// <summary>
    /// What people type, and the words Settings uses for it. Looked up by each query word (and the whole query).
    /// Keys and values are matched after <see cref="Normalize"/> (lower case, no accents, hyphens dropped).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> Synonyms = BuildSynonyms();

    static Dictionary<string, string[]> BuildSynonyms()
    {
        var d = new Dictionary<string, string[]>(StringComparer.Ordinal);
        void Add(string[] keys, params string[] words)
        {
            foreach (var k in keys)
            {
                var nk = Normalize(k);
                d[nk] = d.TryGetValue(nk, out var old) ? old.Concat(words).Distinct().ToArray() : words;
            }
        }
        Add(new[] { "ai", "artificial intelligence", "assistant", "chatbot", "llm", "copilot", "gpt" }, "arctolite ai", "ai", "model", "island", "voice", "ask ai", "assistant", "chat");
        Add(new[] { "wifi", "wi-fi", "wireless", "internet", "network", "wlan" }, "wi-fi", "center", "network", "internet");
        Add(new[] { "bluetooth", "airplane", "flight mode" }, "bluetooth", "center", "airplane");
        Add(new[] { "dark", "dark mode", "night", "light mode", "black" }, "appearance", "look", "looks", "theme", "dark", "oled", "light");
        Add(new[] { "theme", "themes", "look", "looks", "mode" }, "appearance", "theme", "look", "looks", "dark", "light", "oled");
        Add(new[] { "oled" }, "oled", "black", "appearance", "look");
        Add(new[] { "color", "colour", "colors", "colours", "tint" }, "colour", "color", "accent", "tint");
        Add(new[] { "accent" }, "accent", "colour", "color", "glow");
        Add(new[] { "glow", "glows", "glowing", "halo", "shine", "shiny", "aura", "accent glow", "outline" }, "glow", "accent glow", "halo", "shine");
        Add(new[] { "highlight", "selection", "selected", "focus ring" }, "selected app highlight", "highlight", "glow");
        Add(new[] { "brightness", "screen brightness" }, "brightness", "center", "display");
        Add(new[] { "volume", "sound", "audio", "speaker", "speakers", "mute" }, "sound", "volume", "center", "speakers");
        Add(new[] { "mic", "microphone", "dictation" }, "microphone", "privacy", "dictation");
        Add(new[] { "password", "pin", "lock", "passcode", "security", "hello", "fingerprint", "face" }, "pin", "lock", "windows hello", "privacy", "hidden apps");
        Add(new[] { "privacy", "private" }, "privacy", "microphone", "lock", "hidden");
        Add(new[] { "startup", "boot", "login", "log in", "sign in", "autostart", "start up" }, "startup", "sign-in", "start", "windows starts");
        Add(new[] { "hotkey", "hotkeys", "shortcut", "shortcuts", "keybinding", "keys" }, "shortcut", "keyboard", "hotkey");
        Add(new[] { "taskbar" }, "taskbar", "window bar", "dock");
        Add(new[] { "wallpaper", "background", "backdrop" }, "wallpaper", "background", "blur");
        Add(new[] { "notification", "notifications", "alert", "alerts", "banner", "banners", "toast" }, "notifications", "banners", "notification center", "do not disturb");
        Add(new[] { "dnd", "quiet", "focus", "silence" }, "do not disturb", "quiet", "notifications");
        Add(new[] { "font", "fonts", "text", "typeface", "bigger", "larger" }, "font", "text size", "label", "text");
        Add(new[] { "uninstall", "remove arctolite" }, "uninstall");
        Add(new[] { "backup", "back up", "export", "import", "restore" }, "backup", "export", "import", "restore");
        Add(new[] { "update", "updates", "upgrade", "version" }, "updates", "check", "version", "about");
        Add(new[] { "speed", "fast", "faster", "slow", "lag", "laggy", "battery", "power" }, "performance", "animations", "battery", "power");
        Add(new[] { "motion", "animation", "animations", "animate" }, "animations", "reduce motion", "motion");
        Add(new[] { "touch", "gesture", "gestures", "swipe", "finger", "pen", "touchpad", "trackpad" }, "touch", "gesture", "swipe", "edge", "touchpad");
        Add(new[] { "icon", "icons", "icon pack" }, "icons", "icon", "icon pack", "squircle");
        Add(new[] { "ios", "iphone", "apple", "ipad" }, "ios", "iphone", "ipados");
        Add(new[] { "glass", "blur", "transparent", "transparency", "frosted", "opacity" }, "glass", "blur", "opacity", "flat");
        Add(new[] { "clock", "time", "date", "24 hour", "seconds" }, "clock", "date", "time");
        Add(new[] { "default", "defaults", "open with", "associations", "file types" }, "default apps", "default", "open with");
        Add(new[] { "scale", "scaling", "dpi", "zoom", "resolution", "monitor", "screen", "display" }, "scaling", "display", "screen");
        Add(new[] { "accessibility", "a11y", "narrator", "screen reader", "contrast", "blind", "vision" }, "accessibility", "narrator", "high contrast", "text size", "screen reader");
        Add(new[] { "search", "find", "spotlight" }, "search", "search bar");
        Add(new[] { "widget", "widgets", "weather" }, "widgets", "widget", "weather");
        Add(new[] { "grid", "columns", "rows", "spacing", "layout" }, "grid", "columns", "rows", "layout", "spacing");
        Add(new[] { "center", "control center", "quick settings", "action center" }, "arctolite center", "center", "control center");
        Add(new[] { "edge", "edges", "orbit", "assist" }, "edge", "orbit", "assist", "edges");
        Add(new[] { "reset", "factory", "default settings" }, "reset", "restore default", "start over");
        Add(new[] { "voice", "speech", "tts", "read aloud" }, "voice", "speech", "arctolite ai");
        Add(new[] { "model", "models", "download model" }, "model", "arctolite ai");
        Add(new[] { "island", "dynamic island" }, "island", "ai island", "arctolite ai");
        return d;
    }

    // ───────── normalising ─────────

    /// <summary>
    /// Lower case, accents removed, hyphens and apostrophes dropped ("Wi-Fi" → "wifi"), other punctuation as spaces.
    /// </summary>
    public static string Normalize(string? s) => NormalizeWithMap(s, out _);

    /// <summary><see cref="Normalize"/>, with the original index of each character of the result.</summary>
    public static string NormalizeWithMap(string? s, out int[] map)
    {
        if (string.IsNullOrEmpty(s)) { map = Array.Empty<int>(); return ""; }
        var sb = new StringBuilder(s.Length);
        var m = new List<int>(s.Length);
        bool lastSpace = true;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is '-' or '\'' or '’' or '‐' or '‑')
            {
                // Inside a word it joins ("wi-fi"); elsewhere it's a gap.
                bool inWord = i > 0 && i + 1 < s.Length && char.IsLetterOrDigit(s[i - 1]) && char.IsLetterOrDigit(s[i + 1]);
                if (inWord) continue;
                c = ' ';
            }
            if (char.IsLetterOrDigit(c))
            {
                var baseChar = StripAccent(char.ToLowerInvariant(c));
                sb.Append(baseChar);
                m.Add(i);
                lastSpace = false;
            }
            else if (!lastSpace)
            {
                sb.Append(' ');
                m.Add(i);
                lastSpace = true;
            }
        }
        if (sb.Length > 0 && sb[^1] == ' ') { sb.Length--; m.RemoveAt(m.Count - 1); }
        map = m.ToArray();
        return sb.ToString();
    }

    static char StripAccent(char c)
    {
        if (c < 128) return c;
        var d = c.ToString().Normalize(NormalizationForm.FormD);
        foreach (var x in d) if (CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.NonSpacingMark) return x;
        return c;
    }

    /// <summary>The words of a query (normalised), duplicates removed.</summary>
    public static IReadOnlyList<string> Terms(string? query) =>
        Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();

    // ───────── matching ─────────

    enum Where { None, Inside, WordStart, Word, Whole }

    /// <summary>
    /// How <paramref name="phrase"/> (normalised, may be several words) occurs in <paramref name="text"/> (normalised):
    /// the whole text, a whole word/phrase, the start of a word, or inside a word. Short phrases (one or two letters)
    /// never match inside a word.
    /// </summary>
    static Where Find(string text, string phrase, out int at)
    {
        at = -1;
        if (text.Length == 0 || phrase.Length == 0) return Where.None;
        if (text == phrase) { at = 0; return Where.Whole; }
        var best = Where.None;
        int idx = 0;
        while ((idx = text.IndexOf(phrase, idx, StringComparison.Ordinal)) >= 0)
        {
            bool start = idx == 0 || text[idx - 1] == ' ';
            int end = idx + phrase.Length;
            bool endOk = end == text.Length || text[end] == ' ';
            var w = start && endOk ? Where.Word : start ? Where.WordStart : Where.Inside;
            if (w == Where.Inside && phrase.Length <= 2) w = Where.None;
            if (w > best) { best = w; at = idx; }
            if (best == Where.Word) break;
            idx++;
        }
        return best;
    }

    static double TitleScore(Where w) => w switch { Where.Whole => 100, Where.Word => 70, Where.WordStart => 55, Where.Inside => 30, _ => 0 };
    static double OtherScore(Where w, double weight) => w switch { Where.Whole or Where.Word => weight, Where.WordStart => weight * 0.75, Where.Inside => weight * 0.35, _ => 0 };

    /// <summary>The phrases a query word stands for: itself first, then its synonyms.</summary>
    public static IReadOnlyList<string> Expand(string term)
    {
        var list = new List<string> { term };
        if (Synonyms.TryGetValue(term, out var syn))
            foreach (var s in syn) { var n = Normalize(s); if (n.Length > 0 && !list.Contains(n)) list.Add(n); }
        return list;
    }

    sealed class Prepared
    {
        public required SettingsEntry Entry;
        public required string Title, Desc, Section, Category, Parent, Keywords;
    }

    /// <summary>
    /// Searches <paramref name="entries"/> for <paramref name="query"/>, best first (at most <paramref name="max"/>).
    /// An empty query finds nothing.
    /// </summary>
    public static IReadOnlyList<SettingsHit> Search(IEnumerable<SettingsEntry> entries, string? query, int max = 80)
    {
        var terms = Terms(query);
        if (terms.Count == 0) return Array.Empty<SettingsHit>();
        // The whole query as one phrase ("do not disturb", "dark mode") also expands to its synonyms.
        var whole = Normalize(query);
        var wholeSyn = terms.Count > 1 && Synonyms.TryGetValue(whole, out var ws) ? ws.Select(Normalize).ToList() : null;
        var expansions = terms.Select(Expand).ToList();
        var hits = new List<SettingsHit>();
        int order = 0;
        var orderOf = new Dictionary<SettingsHit, int>(ReferenceEqualityComparer.Instance);
        foreach (var e in entries)
        {
            var p = new Prepared
            {
                Entry = e, Title = Normalize(e.Title), Desc = Normalize(e.Description), Section = Normalize(e.Section),
                Category = Normalize(e.Category), Parent = Normalize(e.Parent),
                Keywords = e.Keywords is { Count: > 0 } k ? Normalize(string.Join(" , ", k)) : "",
            };
            double total = 0;
            bool all = true;
            var used = new List<string>();
            for (int t = 0; t < expansions.Count && all; t++)
            {
                double best = 0;
                for (int x = 0; x < expansions[t].Count; x++)
                {
                    var phrase = expansions[t][x];
                    double s = ScorePhrase(p, phrase);
                    if (x > 0) s *= 0.6; // a synonym counts less than the word itself
                    if (s > 0) used.Add(phrase); // every phrase that matched is highlighted
                    if (s > best) best = s;
                }
                if (best <= 0) all = false;
                else total += best;
            }
            if (!all && wholeSyn is not null)
            {
                // "dark mode": no row has both words, but the phrase means Appearance.
                double best = 0;
                string? bestPhrase = null;
                foreach (var phrase in wholeSyn) { var s = ScorePhrase(p, phrase) * 0.6; if (s > best) { best = s; bestPhrase = phrase; } }
                if (best > 0) { all = true; total = best * terms.Count; used = new List<string> { bestPhrase! }; }
            }
            if (!all) continue;
            // Pages and sections rank a little above a row with the same score; long descriptions don't drown titles.
            total += e.Kind switch { SettingsEntryKind.Category => 8, SettingsEntryKind.Section => 3, SettingsEntryKind.Note => -6, _ => 0 };
            var hit = new SettingsHit(e, Math.Round(total / terms.Count, 2), Spans(e.Title, used), Spans(e.Description, used));
            orderOf[hit] = order++;
            hits.Add(hit);
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => orderOf[h]).Take(Math.Max(0, max)).ToList();
    }

    static double ScorePhrase(Prepared p, string phrase)
    {
        bool shortWord = phrase.Length <= 2;
        // One or two letters: the start of a title word still counts (typing "wi"), elsewhere only whole words.
        Where F(string text) { var w = Find(text, phrase, out _); return shortWord && w == Where.WordStart ? Where.None : w; }
        double best = TitleScore(Find(p.Title, phrase, out _));
        best = Math.Max(best, OtherScore(F(p.Keywords), 45));
        best = Math.Max(best, OtherScore(F(p.Parent), 35));
        best = Math.Max(best, OtherScore(F(p.Section), 25));
        best = Math.Max(best, OtherScore(F(p.Desc), 18));
        // The page's name matches only its own entry (so "notifications" doesn't list every row on that page first).
        if (p.Entry.Kind == SettingsEntryKind.Category) best = Math.Max(best, TitleScore(Find(p.Category, phrase, out _)));
        else best = Math.Max(best, OtherScore(F(p.Category), 8));
        return best;
    }

    /// <summary>
    /// Where the (normalised) phrases occur in <paramref name="text"/>, as spans of the original text, merged and in order.
    /// </summary>
    public static IReadOnlyList<TextSpan> Spans(string? text, IEnumerable<string> phrases)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<TextSpan>();
        var norm = NormalizeWithMap(text, out var map);
        var raw = new List<(int s, int e)>();
        foreach (var phrase in phrases.Where(p => p.Length > 0).Distinct())
        {
            int idx = 0;
            while ((idx = norm.IndexOf(phrase, idx, StringComparison.Ordinal)) >= 0)
            {
                bool start = idx == 0 || norm[idx - 1] == ' ';
                int end = idx + phrase.Length;
                bool whole = start && (end == norm.Length || norm[end] == ' ');
                if (phrase.Length > 2 || whole)
                {
                    int s = map[idx], e = map[idx + phrase.Length - 1] + 1;
                    raw.Add((s, e));
                }
                idx += phrase.Length;
            }
        }
        if (raw.Count == 0) return Array.Empty<TextSpan>();
        raw.Sort((a, b) => a.s.CompareTo(b.s));
        var merged = new List<TextSpan>();
        int cs = raw[0].s, ce = raw[0].e;
        foreach (var (s, e) in raw.Skip(1))
        {
            if (s <= ce) { ce = Math.Max(ce, e); continue; }
            merged.Add(new TextSpan(cs, ce - cs));
            (cs, ce) = (s, e);
        }
        merged.Add(new TextSpan(cs, ce - cs));
        return merged;
    }

    /// <summary>
    /// Results grouped by page, pages in <paramref name="categoryOrder"/> (unknown ones last), best page first when
    /// <paramref name="bestFirst"/> (by its best hit), hits within a page best first.
    /// </summary>
    public static IReadOnlyList<SettingsHitGroup> Group(IReadOnlyList<SettingsHit> hits, IReadOnlyList<string> categoryOrder, bool bestFirst = true)
    {
        int Rank(string c) { int i = -1; for (int k = 0; k < categoryOrder.Count; k++) if (categoryOrder[k] == c) { i = k; break; } return i < 0 ? int.MaxValue : i; }
        var groups = hits.GroupBy(h => h.Entry.Category)
            .Select(g => new SettingsHitGroup(g.Key, g.OrderByDescending(h => h.Score).ToList()));
        return (bestFirst
            ? groups.OrderByDescending(g => g.Hits[0].Score).ThenBy(g => Rank(g.Category))
            : groups.OrderBy(g => Rank(g.Category))).ToList();
    }

    /// <summary>
    /// Numbers entries with the same title on the same page (0, 1, 2…) in the order they were added: the UI finds the
    /// row to scroll to by (title, occurrence).
    /// </summary>
    public sealed class Builder
    {
        readonly List<SettingsEntry> _entries = new();
        readonly Dictionary<(string, string, SettingsEntryKind), int> _seen = new();
        public string Category { get; private set; } = "";
        public string? Section { get; private set; }

        public void BeginCategory(string category)
        {
            Category = category;
            Section = null;
            _entries.Add(new SettingsEntry(category, null, category, null, SettingsEntryKind.Category));
        }

        public SettingsEntry Add(string title, string? description, SettingsEntryKind kind, string? parent = null, IReadOnlyList<string>? keywords = null, string? target = null)
        {
            if (kind == SettingsEntryKind.Section) Section = title;
            var key = (Category, title, kind);
            _seen.TryGetValue(key, out int n);
            _seen[key] = n + 1;
            var e = new SettingsEntry(Category, kind == SettingsEntryKind.Section ? null : Section, title, description, kind, n, parent, keywords, target);
            _entries.Add(e);
            return e;
        }

        public IReadOnlyList<SettingsEntry> Entries => _entries;
    }
}
