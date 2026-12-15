using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.AI;

namespace Arctolite.UI.Apps.AI;

// The settings sheets' pure logic (no WPF): presets, tool switches, history filters, memory checks, speed-test advice,
// site lists, the network log's text, the local API and the lock timer. Linked into Arctolite.Tests.

/// <summary>A ready-made instruction for the composer's presets menu ("Summarise", "Translate to…").</summary>
/// <param name="Instruction">What's put before the user's text. "{language}" (or any "{word}") asks for a value first.</param>
public sealed record PromptPreset(string Name, string Instruction, string Glyph);

public static partial class PromptPresets
{
    public const string DefaultGlyph = "";

    public static readonly IReadOnlyList<PromptPreset> BuiltIn = new PromptPreset[]
    {
        new("Summarise", "Summarise this in a few sentences:", ""),
        new("Explain simply", "Explain this simply, as if to someone new to the subject:", ""),
        new("Rewrite", "Rewrite this to be clearer and better written, keeping its meaning:", ""),
        new("Translate to…", "Translate this into {language}:", ""),
        new("Email reply", "Write a polite, concise reply to this email:", ""),
        new("Key points", "List the key points of this as short bullet points:", ""),
        new("Pros and cons", "List the pros and cons of this:", ""),
    };

    /// <summary>The presets in use: the saved list, or the built-in ones when nothing was ever changed (null).</summary>
    public static IReadOnlyList<PromptPreset> Effective(IReadOnlyList<PromptPreset>? saved) =>
        saved is null ? BuiltIn : saved.Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(p.Instruction))
            .Select(p => p with { Name = p.Name.Trim(), Instruction = p.Instruction.Trim(), Glyph = string.IsNullOrEmpty(p.Glyph) ? DefaultGlyph : p.Glyph }).ToList();

    /// <summary>Null when the preset can be saved, else what's wrong. <paramref name="replacing"/> is the index being edited (-1 = new).</summary>
    public static string? Validate(PromptPreset p, IReadOnlyList<PromptPreset> list, int replacing = -1)
    {
        if (string.IsNullOrWhiteSpace(p.Name)) return "Give the preset a name.";
        if (string.IsNullOrWhiteSpace(p.Instruction)) return "Write what the preset should ask for.";
        if (p.Name.Trim().Length > 40) return "Use a shorter name (40 characters at most).";
        for (int i = 0; i < list.Count; i++)
            if (i != replacing && string.Equals(list[i].Name.Trim(), p.Name.Trim(), StringComparison.CurrentCultureIgnoreCase))
                return $"There's already a preset called “{list[i].Name}”.";
        return null;
    }

    /// <summary>Adds (index -1) or replaces a preset; returns the new list.</summary>
    public static List<PromptPreset> Save(IReadOnlyList<PromptPreset> list, PromptPreset p, int index = -1)
    {
        var copy = list.ToList();
        var clean = p with { Name = p.Name.Trim(), Instruction = p.Instruction.Trim(), Glyph = string.IsNullOrEmpty(p.Glyph) ? DefaultGlyph : p.Glyph };
        if (index >= 0 && index < copy.Count) copy[index] = clean; else copy.Add(clean);
        return copy;
    }

    public static List<PromptPreset> Remove(IReadOnlyList<PromptPreset> list, int index)
    {
        var copy = list.ToList();
        if (index >= 0 && index < copy.Count) copy.RemoveAt(index);
        return copy;
    }

    /// <summary>Moves a preset up (-1) or down (+1).</summary>
    public static List<PromptPreset> Move(IReadOnlyList<PromptPreset> list, int index, int delta)
    {
        var copy = list.ToList();
        int to = index + delta;
        if (index < 0 || index >= copy.Count || to < 0 || to >= copy.Count) return copy;
        (copy[index], copy[to]) = (copy[to], copy[index]);
        return copy;
    }

    [GeneratedRegex(@"\{(?<k>[A-Za-z][A-Za-z ]{0,30})\}")] private static partial Regex Placeholder();

    /// <summary>The value the preset asks for first ("language"), or null.</summary>
    public static string? Argument(PromptPreset p) => Placeholder().Match(p.Instruction) is { Success: true } m ? m.Groups["k"].Value : null;

    /// <summary>The question to send: the instruction (with its value filled in) and then the text.</summary>
    public static string Compose(PromptPreset p, string text, string? argument = null)
    {
        var instruction = Placeholder().Replace(p.Instruction.Trim(), _ => string.IsNullOrWhiteSpace(argument) ? "English" : argument.Trim());
        text = (text ?? "").Trim();
        return text.Length == 0 ? instruction + "\n\n" : instruction + "\n\n" + text;
    }
}

/// <summary>Per-tool switches: tools on by default are listed in DisabledTools when off; optional ones in EnabledOptionalTools when on.</summary>
public static class ToolSwitches
{
    public static bool IsOn(string key, bool onByDefault, AISettings s) =>
        !s.DisabledTools.Contains(key, StringComparer.OrdinalIgnoreCase) && (onByDefault || s.EnabledOptionalTools.Contains(key, StringComparer.OrdinalIgnoreCase));

    public static void Set(AISettings s, string key, bool onByDefault, bool on)
    {
        s.DisabledTools.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        s.EnabledOptionalTools.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        if (onByDefault) { if (!on) s.DisabledTools.Add(key); }
        else if (on) s.EnabledOptionalTools.Add(key);
    }

    public static string SlashCommand(string key) => "/" + key.Trim().TrimStart('/');

    /// <summary>Categories in a sensible order (the usual ones first, then any others alphabetically).</summary>
    public static IReadOnlyList<string> OrderCategories(IEnumerable<string> categories)
    {
        string[] order = { "Suite", "Weather", "Time", "Math", "Money", "Places", "Reference", "Science", "Text", "Data", "Developer" };
        return categories.Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => Array.FindIndex(order, o => string.Equals(o, c, StringComparison.OrdinalIgnoreCase)) is var i and >= 0 ? i : order.Length)
            .ThenBy(c => c, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Does a tool match the filter box (name, key, description, category or example)?</summary>
    public static bool Matches(string filter, string key, string name, string description, string category, string example)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        var f = filter.Trim().TrimStart('/');
        return new[] { key, name, description, category, example }.Any(x => x?.Contains(f, StringComparison.CurrentCultureIgnoreCase) == true);
    }
}

/// <summary>Filtering the history by folder and tag.</summary>
public static class HistoryFilter
{
    /// <summary><paramref name="folder"/> / <paramref name="tag"/> null = any.</summary>
    public static List<AIConversation> Apply(IEnumerable<AIConversation> list, string? folder, string? tag) =>
        list.Where(c => (folder is null || string.Equals(c.Folder ?? "", folder, StringComparison.CurrentCultureIgnoreCase))
                     && (tag is null || (c.Tags ?? Array.Empty<string>()).Contains(tag, StringComparer.CurrentCultureIgnoreCase))).ToList();

    public static List<string> Folders(IEnumerable<AIConversation> list, IEnumerable<string>? known = null) =>
        list.Select(c => c.Folder ?? "").Concat(known ?? Array.Empty<string>()).Where(f => f.Trim().Length > 0).Select(f => f.Trim())
            .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToList();

    public static List<string> Tags(IEnumerable<AIConversation> list) =>
        list.SelectMany(c => c.Tags ?? Array.Empty<string>()).Where(t => t.Trim().Length > 0).Select(t => t.Trim())
            .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>"work, travel" or "#work #travel" → [work, travel]. "big project" stays one tag.</summary>
    public static List<string> ParseTags(string? text)
    {
        text ??= "";
        IEnumerable<string> parts = text.IndexOfAny(new[] { ',', ';' }) >= 0 ? text.Split(',', ';')
            : text.Contains('#') ? text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) : new[] { text };
        var list = new List<string>();
        foreach (var p in parts)
        {
            var t = p.Trim().TrimStart('#').Trim();
            if (t.Length > 0 && !list.Contains(t, StringComparer.CurrentCultureIgnoreCase)) list.Add(t.Length > 40 ? t[..40] : t);
        }
        return list;
    }

    public static string TagsText(IReadOnlyList<string>? tags) => tags is { Count: > 0 } ? string.Join(", ", tags) : "";

    /// <summary>"Work · #recipes #travel" under a chat's title ("" when it has neither).</summary>
    public static string Label(AIConversation c)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(c.Folder)) parts.Add(c.Folder.Trim());
        if (c.Tags is { Count: > 0 } tags) parts.Add(string.Join(" ", tags.Select(t => "#" + t)));
        return string.Join(" · ", parts);
    }

    /// <summary>A file name for an exported chat ("Trip to Lisbon.md").</summary>
    public static string FileName(string title, string ext)
    {
        var name = string.IsNullOrWhiteSpace(title) ? "Chat" : title.Trim();
        foreach (var ch in Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' })) name = name.Replace(ch, ' ');
        name = Regex.Replace(name, @"\s+", " ").Trim().TrimEnd('.');
        if (name.Length > 80) name = name[..80].Trim();
        return (name.Length == 0 ? "Chat" : name) + ext;
    }
}

public enum RamFit { Ok, Tight, Short }

/// <summary>Will a model fit in this PC's memory? And other memory advice.</summary>
public static class ModelFit
{
    const long GB = 1L << 30;

    /// <summary>Short: less than 2 GB would be left for Windows and other apps. Tight: it takes more than half the memory.</summary>
    public static RamFit Check(long needBytes, long totalBytes)
    {
        if (totalBytes <= 0 || needBytes <= 0) return RamFit.Ok;
        if (needBytes > totalBytes - 2 * GB) return RamFit.Short;
        if (needBytes > totalBytes / 2) return RamFit.Tight;
        return RamFit.Ok;
    }

    public static string Text(long needBytes, long totalBytes) => Check(needBytes, totalBytes) switch
    {
        RamFit.Short => $"Needs about {SheetFormat.Bytes(needBytes)} of memory; this PC has {SheetFormat.Bytes(totalBytes)}. It may not run, or run very slowly.",
        RamFit.Tight => $"Needs about {SheetFormat.Bytes(needBytes)} of memory of this PC's {SheetFormat.Bytes(totalBytes)}. Other apps may slow down while it answers.",
        _ => $"Needs about {SheetFormat.Bytes(needBytes)} of memory (this PC has {SheetFormat.Bytes(totalBytes)}).",
    };

    /// <summary>A rough memory need for a .gguf file of this size (weights plus working memory at 4K context).</summary>
    public static long ForFile(long fileBytes) => fileBytes <= 0 ? 0 : (long)(fileBytes * 1.15) + 400L * 1024 * 1024;

    /// <summary>8K context without compact memory needs a PC with 12 GB or more.</summary>
    public static bool ContextTooBig(int context, bool compactMemory, long totalBytes) => context > 4096 && !compactMemory && totalBytes > 0 && totalBytes < 12 * GB;
}

/// <summary>What the speed test suggests.</summary>
public static class BenchmarkAdvice
{
    /// <summary>True: turn the graphics chip on (clearly faster). False: turn it off (clearly slower). Null: leave it.</summary>
    public static bool? SuggestGpu(IReadOnlyList<BenchmarkResult> results, bool usingGpu)
    {
        var cpu = results.FirstOrDefault(r => !r.Gpu && r.Error is null && r.TokensPerSecond > 0);
        var gpu = results.FirstOrDefault(r => r.Gpu && r.Error is null && r.TokensPerSecond > 0);
        if (cpu is null || gpu is null) return null;
        if (!usingGpu && gpu.TokensPerSecond >= cpu.TokensPerSecond * 1.2) return true;
        if (usingGpu && gpu.TokensPerSecond <= cpu.TokensPerSecond * 0.85) return false;
        return null;
    }
}

/// <summary>Preferred and blocked sites: "https://www.example.com/page" → "example.com".</summary>
public static class SiteList
{
    public static string? Normalize(string? input)
    {
        var s = (input ?? "").Trim().ToLowerInvariant();
        if (s.Length == 0) return null;
        if (!s.Contains("://")) s = "http://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host) || !u.Host.Contains('.')) return null;
        var host = u.Host.TrimEnd('.');
        if (host.StartsWith("www.")) host = host[4..];
        return host.Length == 0 || host.Contains(' ') ? null : host;
    }

    /// <summary>Adds the site(s) typed (separated by commas or spaces); returns how many were new.</summary>
    public static int Add(List<string> list, string? input)
    {
        int added = 0;
        foreach (var part in (input ?? "").Split(new[] { ',', ' ', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            if (Normalize(part) is { } host && !list.Contains(host, StringComparer.OrdinalIgnoreCase)) { list.Add(host); added++; }
        return added;
    }
}

/// <summary>The network log as rows and text.</summary>
public static class NetworkLogView
{
    public static List<string> Purposes(IEnumerable<NetworkLogEntry> entries) =>
        entries.Select(e => e.Purpose).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Newest first; <paramref name="purpose"/> null = all.</summary>
    public static List<NetworkLogEntry> Filter(IEnumerable<NetworkLogEntry> entries, string? purpose) =>
        entries.Where(e => purpose is null || string.Equals(e.Purpose, purpose, StringComparison.OrdinalIgnoreCase)).OrderByDescending(e => e.Time).ToList();

    public static string Status(NetworkLogEntry e) => e.Status is { } s ? s.ToString(CultureInfo.InvariantCulture) : "failed";

    public static string Format(IEnumerable<NetworkLogEntry> entries)
    {
        var sb = new StringBuilder();
        foreach (var e in entries)
            sb.Append(e.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append('\t').Append(e.Purpose).Append('\t').Append(e.Host)
              .Append('\t').Append(Status(e)).Append('\t').Append(SheetFormat.Bytes(e.Bytes)).Append('\t').Append(e.Url).Append('\n');
        return sb.ToString().TrimEnd('\n');
    }
}

/// <summary>The local OpenAI-compatible API.</summary>
public static class LocalApiInfo
{
    public static string NewKey() => "arc-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant();

    public static bool ValidPort(int port) => port is >= 1024 and <= 65535;

    public static Uri Address(Uri? live, int port) => live ?? new Uri($"http://127.0.0.1:{port}/v1/");

    public static string Curl(Uri address, string key)
    {
        var baseUrl = address.ToString().TrimEnd('/');
        return $"curl {baseUrl}/chat/completions -H \"Authorization: Bearer {key}\" -H \"Content-Type: application/json\" -d \"{{\\\"messages\\\":[{{\\\"role\\\":\\\"user\\\",\\\"content\\\":\\\"Hello\\\"}}]}}\"";
    }
}

/// <summary>When the window locks itself.</summary>
public static class LockTimer
{
    /// <summary>Hidden/inactive since <paramref name="since"/>: lock after <paramref name="minutes"/> (0 = as soon as it's left).</summary>
    public static bool ShouldLock(DateTime? since, DateTime now, int minutes) => since is { } t && now - t >= TimeSpan.FromMinutes(Math.Max(0, minutes));
}

/// <summary>Home place for the weather tool: "Name|lat|lon" (or a name typed by hand).</summary>
public static class HomePlaceText
{
    public static string Format(string name, double lat, double lon) =>
        $"{name.Replace("|", " ").Trim()}|{lat.ToString("0.####", CultureInfo.InvariantCulture)}|{lon.ToString("0.####", CultureInfo.InvariantCulture)}";

    /// <summary>The name part ("Paris|48.85|2.35" → "Paris").</summary>
    public static string Display(string? home)
    {
        var h = (home ?? "").Trim();
        int bar = h.IndexOf('|');
        return bar >= 0 ? h[..bar].Trim() : h;
    }
}

public static class SheetFormat
{
    public static string Bytes(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1L << 20 ? $"{b / (double)(1L << 20):0} MB" : $"{Math.Max(0, b) / 1024.0:0} KB";

    /// <summary>"just now", "5 min ago", "3 h ago", "2 days ago".</summary>
    public static string Ago(DateTimeOffset when, DateTimeOffset now)
    {
        var d = now - when;
        if (d < TimeSpan.FromMinutes(1)) return "just now";
        if (d < TimeSpan.FromHours(1)) return $"{(int)d.TotalMinutes} min ago";
        if (d < TimeSpan.FromDays(1)) return $"{(int)d.TotalHours} h ago";
        int days = (int)d.TotalDays;
        return days == 1 ? "yesterday" : $"{days} days ago";
    }
}

/// <summary>Makes settings files from older versions (or hand-edited ones) safe to use: missing parts get defaults.</summary>
public static class AISettingsMigration
{
    public static AISettings Fix(AISettings? s)
    {
        s ??= new AISettings();
        var d = new AISettings();
        s.Providers ??= d.Providers;
        s.DisabledTools ??= new();
        s.EnabledOptionalTools ??= new();
        s.PreferredSites ??= new();
        s.BlockedSites ??= new();
        s.LibraryFolders ??= new();
        s.CustomModelPath ??= "";
        s.DonSeTchPath ??= "";
        s.WebSearchRsPath ??= "";
        s.Region ??= "";
        s.SystemPrompt ??= "";
        s.LocalApiKey ??= "";
        s.HomePlace ??= "";
        if (string.IsNullOrWhiteSpace(s.ModelKey) || ModelCatalog.Find(s.ModelKey) is null) s.ModelKey = ModelCatalog.DefaultKey;
        if (s.ContextSize < 1024) s.ContextSize = d.ContextSize;
        if (s.Threads < 0) s.Threads = 0;
        if (s.MaxAnswerTokens < 64) s.MaxAnswerTokens = d.MaxAnswerTokens;
        if (double.IsNaN(s.Temperature) || s.Temperature < 0 || s.Temperature > 2) s.Temperature = d.Temperature;
        if (s.PagesToRead < 1) s.PagesToRead = d.PagesToRead;
        if (s.CacheHours < 0) s.CacheHours = d.CacheHours;
        if (s.IdleUnloadMinutes < 1) s.IdleUnloadMinutes = d.IdleUnloadMinutes;
        AIIdlePolicy.Migrate(s); // 3.18: free the model's memory after 5 idle minutes (old default: keep it loaded)
        if (s.AutoDeleteDays < 0) s.AutoDeleteDays = 0;
        if (!LocalApiInfo.ValidPort(s.LocalApiPort)) s.LocalApiPort = d.LocalApiPort;
        if (s.LocalApi && string.IsNullOrWhiteSpace(s.LocalApiKey)) s.LocalApiKey = LocalApiInfo.NewKey();
        if (!Enum.IsDefined(s.Length)) s.Length = AnswerLength.Normal;
        if (!Enum.IsDefined(s.BatterySaver)) s.BatterySaver = BatteryMode.Auto;
        if (!Enum.IsDefined(s.Processor)) s.Processor = AIProcessor.Automatic;
        return s;
    }
}

/// <summary>
/// Saving one settings edit without undoing another: a sheet edits a copy made when it opened, while something else
/// (the model chip, a finished download's "Use it", thinking on/off) may save meanwhile. Only what this edit changed
/// (compared with its copy as it was) is put onto the settings as they are now.
/// </summary>
public static class SettingsMerge
{
    public static AISettings Apply(string beforeJson, AISettings edited, AISettings current)
    {
        var before = System.Text.Json.Nodes.JsonNode.Parse(beforeJson) as System.Text.Json.Nodes.JsonObject;
        var mine = System.Text.Json.JsonSerializer.SerializeToNode(edited) as System.Text.Json.Nodes.JsonObject;
        var now = System.Text.Json.JsonSerializer.SerializeToNode(current) as System.Text.Json.Nodes.JsonObject;
        if (before is null || mine is null || now is null) return Copy(edited);
        foreach (var (name, value) in mine.ToList())
        {
            var was = before.TryGetPropertyValue(name, out var b) ? b : null;
            if (System.Text.Json.Nodes.JsonNode.DeepEquals(was, value)) continue;
            now[name] = value?.DeepClone();
        }
        return System.Text.Json.JsonSerializer.Deserialize<AISettings>(now) ?? Copy(edited);
    }

    static AISettings Copy(AISettings s) => System.Text.Json.JsonSerializer.Deserialize<AISettings>(System.Text.Json.JsonSerializer.Serialize(s)) ?? new AISettings();
}
