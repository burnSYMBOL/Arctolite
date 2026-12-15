using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Rainmeter;

/// <summary>One [Section] of a Rainmeter skin: keys are case-insensitive and keep the order they were written in.</summary>
public sealed class IniSection
{
    public string Name { get; }
    readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    readonly List<string> _order = new();

    public IniSection(string name) { Name = name; }

    public IEnumerable<string> Keys => _order;
    public IEnumerable<KeyValuePair<string, string>> Pairs => _order.Select(k => new KeyValuePair<string, string>(k, _values[k]));
    public bool Has(string key) => _values.ContainsKey(key);
    public string? Get(string key) => _values.TryGetValue(key, out var v) ? v : null;

    /// <summary>Later values replace earlier ones (an @Include read later wins, like Rainmeter).</summary>
    public void Set(string key, string value)
    {
        if (!_values.ContainsKey(key)) _order.Add(key);
        _values[key] = value;
    }
}

/// <summary>
/// Reads Rainmeter .ini files: sections, keys, ; comments, surrounding quotes, and @Include / @Include2 … files
/// (relative to the including file, with #@# and #CURRENTPATH# resolved), merged in reading order.
/// </summary>
public sealed class RainmeterIni
{
    readonly Dictionary<string, IniSection> _sections = new(StringComparer.OrdinalIgnoreCase);
    readonly List<IniSection> _order = new();

    public IReadOnlyList<IniSection> Sections => _order;
    public IniSection? this[string name] => _sections.TryGetValue(name, out var s) ? s : null;

    IniSection Section(string name)
    {
        if (!_sections.TryGetValue(name, out var s)) { s = new IniSection(name); _sections[name] = s; _order.Add(s); }
        return s;
    }

    /// <summary>Parses text (no includes). Useful for tests.</summary>
    public static RainmeterIni Parse(string text)
    {
        var ini = new RainmeterIni();
        ini.Read(text, null, null, null, 0);
        return ini;
    }

    /// <summary>Loads a skin file and everything it includes.</summary>
    /// <param name="readFile">Reads a file's text, or null when it can't (defaults to the disk, BOM-aware).</param>
    /// <param name="resourcesDir">The skin's @Resources folder (what #@# means).</param>
    public static RainmeterIni Load(string path, string? resourcesDir, Func<string, string?>? readFile = null)
    {
        readFile ??= ReadDisk;
        var ini = new RainmeterIni();
        var text = readFile(path);
        if (text is not null) ini.Read(text, path, resourcesDir, readFile, 0);
        return ini;
    }

    /// <summary>Reads a file as Rainmeter does: UTF-16 (with BOM, its usual encoding) or UTF-8.</summary>
    public static string? ReadDisk(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null; } // detects a UTF-16/UTF-8 BOM
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    void Read(string text, string? path, string? resources, Func<string, string?>? readFile, int depth)
    {
        IniSection? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r').Trim();
            if (line.Length == 0 || line[0] == ';') continue;
            if (line[0] == '[')
            {
                int end = line.LastIndexOf(']');
                if (end > 1) { current = Section(line[1..end].Trim()); continue; }
            }
            int eq = line.IndexOf('=');
            if (eq <= 0 || current is null) continue;
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"' && value.Count(c => c == '"') == 2) value = value[1..^1];
            if (key.StartsWith("@Include", StringComparison.OrdinalIgnoreCase))
            {
                if (readFile is null || path is null || depth > 8) continue;
                var file = ResolveIncludePath(value, path, resources);
                if (file is not null && readFile(file) is { } inc) Read(inc, file, resources, readFile, depth + 1);
                continue;
            }
            current.Set(key, value);
        }
    }

    string? ResolveIncludePath(string value, string includingFile, string? resources)
    {
        var dir = Path.GetDirectoryName(includingFile) ?? "";
        var v = value.Replace("#@#", resources is null ? "" : resources.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                     .Replace("#CURRENTPATH#", dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        // Other variables in the include path (e.g. #Theme#) come from [Variables] read so far.
        if (this["Variables"] is { } vars)
            v = Regex.Replace(v, "#([^#\\s]+)#", m => vars.Get(m.Groups[1].Value) ?? m.Value);
        if (v.Contains('#')) return null;
        try { return Path.GetFullPath(Path.IsPathRooted(v) ? v : Path.Combine(dir, v)); }
        catch (ArgumentException) { return null; }
        catch (NotSupportedException) { return null; }
    }
}

/// <summary>Rainmeter value helpers: colours, numbers, sizes and the launch targets in mouse actions.</summary>
public static partial class RainmeterValues
{
    /// <summary>"R,G,B[,A]" or hex "RRGGBB[AA]". Returns ARGB as a uint.</summary>
    public static bool TryColor(string? text, out uint argb)
    {
        argb = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.Contains(','))
        {
            var parts = s.Split(',');
            if (parts.Length is < 3 or > 4) return false;
            var n = new int[4] { 0, 0, 0, 255 };
            for (int i = 0; i < parts.Length; i++)
            {
                if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return false;
                n[i] = (int)Math.Clamp(Math.Round(d), 0, 255);
            }
            argb = (uint)(n[3] << 24 | n[0] << 16 | n[1] << 8 | n[2]);
            return true;
        }
        s = s.TrimStart('#');
        if (s.Length is not (6 or 8) || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex)) return false;
        argb = s.Length == 6 ? 0xFF000000 | hex : (hex & 0xFF) << 24 | hex >> 8;
        return true;
    }

    /// <summary>A number, or a (formula) in parentheses.</summary>
    public static double Number(string? text, double fallback = 0, Func<string, double?>? resolve = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        var s = text.Trim();
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return v;
        if (Search.MathExpression.TryEvaluate(s, out v, resolve)) return v;
        return fallback;
    }

    [GeneratedRegex("\"([^\"]+)\"")]
    private static partial Regex Quoted();

    /// <summary>
    /// What a mouse action would open: the quoted targets of plain ["…"] items and [!Execute ["…"]] bangs. Other
    /// bangs (!SetVariable, !Refresh …) aren't run and give nothing.
    /// </summary>
    public static IReadOnlyList<string> LaunchTargets(string? action)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(action)) return list;
        int depth = 0, start = -1;
        for (int i = 0; i < action.Length; i++)
        {
            if (action[i] == '[') { if (depth == 0) start = i; depth++; }
            else if (action[i] == ']' && depth > 0)
            {
                depth--;
                if (depth != 0 || start < 0) continue;
                var item = action[(start + 1)..i].Trim();
                if (item.StartsWith("!Execute", StringComparison.OrdinalIgnoreCase)) list.AddRange(LaunchTargets(item[8..]));
                else if (!item.StartsWith('!'))
                {
                    var m = Quoted().Match(item);
                    var target = m.Success ? m.Groups[1].Value : item;
                    if (target.Length > 0) list.Add(target.Trim());
                }
                start = -1;
            }
        }
        if (list.Count == 0 && !action.TrimStart().StartsWith('[') && !action.TrimStart().StartsWith('!'))
        {
            var m = Quoted().Match(action);
            list.Add(m.Success ? m.Groups[1].Value : action.Trim()); // a bare "https://…" or "notepad.exe"
        }
        return list;
    }
}
