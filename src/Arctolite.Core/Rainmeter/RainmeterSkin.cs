using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Search;

namespace Arctolite.Core.Rainmeter;

/// <summary>What measures read from the PC (supplied by the launcher, so the skin logic stays testable).</summary>
public interface ISkinHost
{
    DateTime Now { get; }
    /// <summary>Total CPU use, 0–100.</summary>
    double CpuPercent { get; }
    (double Total, double Available) PhysicalMemory { get; }
    /// <summary>Commit charge (Rainmeter's "Memory").</summary>
    (double Total, double Available) CommitMemory { get; }
    /// <summary>Total and free bytes of a drive like "C:", or null when it isn't there.</summary>
    (double Total, double Free)? Disk(string drive);
    TimeSpan Uptime { get; }
    /// <summary>Network bytes per second, received and sent.</summary>
    double NetIn { get; }
    double NetOut { get; }
}

/// <summary>A measure: reads one value each update (time, CPU, memory, disk, uptime, a formula or a string).</summary>
public sealed class SkinMeasure
{
    public string Name { get; }
    public string Type { get; }
    internal IniSection Section { get; }
    public double Value { get; internal set; }
    public string Text { get; internal set; } = "";
    public double Min { get; internal set; }
    public double Max { get; internal set; } = 1;
    /// <summary>False for measure types this renderer doesn't know (plugins, web parsers …): they stay at 0 / "".</summary>
    public bool Supported { get; }
    internal int Divider = 1;
    internal double SeenMax;

    internal SkinMeasure(string name, string type, IniSection section)
    {
        Name = name; Type = type; Section = section;
        Supported = Types.Contains(type);
    }

    public static readonly HashSet<string> Types = new(StringComparer.OrdinalIgnoreCase)
    { "Time", "CPU", "PhysicalMemory", "Memory", "SwapMemory", "FreeDiskSpace", "Calc", "Uptime", "String", "NetIn", "NetOut", "NetTotal" };

    /// <summary>Where the value sits between MinValue and MaxValue (0–1), as bars and roundlines draw it.</summary>
    public double Percent
    {
        get
        {
            double max = Max > Min ? Max : Math.Max(SeenMax, Min + 1);
            return max - Min <= 0 ? 0 : Math.Clamp((Value - Min) / (max - Min), 0, 1);
        }
    }
}

/// <summary>A meter: something drawn (text, picture, bar, roundline, rotator, shape). Options are read live from the skin.</summary>
public sealed class SkinMeter
{
    public string Name { get; }
    public string Type { get; }
    internal IniSection Section { get; }
    internal SkinMeter(string name, string type, IniSection section) { Name = name; Type = type; Section = section; }

    public static readonly HashSet<string> Types = new(StringComparer.OrdinalIgnoreCase) { "String", "Image", "Bar", "Roundline", "Rotator", "Shape" };
}

/// <summary>A meter position: a number, relative to the previous meter's start ("10r") or end ("10R").</summary>
public readonly record struct SkinPosition(double Value, char Relative);

/// <summary>One shape of a Shape meter (rectangle, ellipse or line) with its fill and stroke.</summary>
public sealed record SkinShape(string Kind, double[] Args, uint? Fill, uint? Stroke, double StrokeWidth);

/// <summary>
/// A loaded Rainmeter skin: [Rainmeter] options, [Variables] (and @Include files), its measures and meters. A practical
/// subset of Rainmeter is understood (see <see cref="SkinMeasure.Types"/> and <see cref="SkinMeter.Types"/>);
/// anything else is skipped quietly.
/// </summary>
public sealed partial class RainmeterSkin
{
    public RainmeterIni Ini { get; }
    public string? FilePath { get; }
    public string? Folder { get; }
    /// <summary>The skin's @Resources folder (#@#).</summary>
    public string? Resources { get; }
    public int UpdateMs { get; }
    public IReadOnlyList<SkinMeasure> Measures { get; }
    public IReadOnlyList<SkinMeter> Meters { get; }
    /// <summary>[Rainmeter] SolidColor when BackgroundMode=2, else null.</summary>
    public uint? Background { get; }
    readonly Dictionary<string, string> _vars = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, SkinMeasure> _measures = new(StringComparer.OrdinalIgnoreCase);
    long _counter;
    readonly Random _random = new();

    RainmeterSkin(RainmeterIni ini, string? file, string? resources, IDictionary<string, string>? builtIns)
    {
        Ini = ini;
        FilePath = file;
        Folder = file is null ? null : Path.GetDirectoryName(file);
        Resources = resources;
        if (builtIns is not null) foreach (var kv in builtIns) _vars[kv.Key] = kv.Value;
        if (Folder is not null)
        {
            _vars["CURRENTPATH"] = Folder + Path.DirectorySeparatorChar;
            _vars["CURRENTFILE"] = Path.GetFileName(file!);
            _vars["CURRENTCONFIG"] = Path.GetFileName(Folder);
        }
        if (resources is not null)
        {
            _vars["@"] = resources.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            var root = Path.GetDirectoryName(resources.TrimEnd('\\', '/'));
            if (root is not null) _vars["ROOTCONFIGPATH"] = root + Path.DirectorySeparatorChar;
            var skins = root is null ? null : Path.GetDirectoryName(root);
            if (skins is not null) _vars["SKINSPATH"] = skins + Path.DirectorySeparatorChar;
        }
        if (ini["Variables"] is { } v) foreach (var kv in v.Pairs) _vars[kv.Key] = kv.Value;

        var rm = ini["Rainmeter"];
        var update = RainmeterValues.Number(Sub(rm?.Get("Update")), 1000);
        UpdateMs = update < 0 ? -1 : (int)Math.Clamp(update, 16, 60_000);
        if (rm is not null && Sub(rm.Get("BackgroundMode")) == "2" && RainmeterValues.TryColor(Sub(rm.Get("SolidColor")), out var bg)) Background = bg;

        var measures = new List<SkinMeasure>();
        var meters = new List<SkinMeter>();
        foreach (var s in ini.Sections)
        {
            if (s.Name.Equals("Rainmeter", StringComparison.OrdinalIgnoreCase) || s.Name.Equals("Variables", StringComparison.OrdinalIgnoreCase) || s.Name.Equals("Metadata", StringComparison.OrdinalIgnoreCase)) continue;
            if (s.Get("Measure") is { } mt)
            {
                var m = new SkinMeasure(s.Name, Sub(mt).Trim(), s);
                m.Divider = Math.Max(1, (int)RainmeterValues.Number(Sub(s.Get("UpdateDivider")), 1));
                measures.Add(m);
                _measures[s.Name] = m;
            }
            else if (s.Get("Meter") is { } kind)
            {
                var k = Sub(kind).Trim();
                if (SkinMeter.Types.Contains(k)) meters.Add(new SkinMeter(s.Name, k, s));
            }
        }
        Measures = measures;
        Meters = meters;
    }

    /// <summary>Loads a skin file. The @Resources folder is found next to the skin's root config folder.</summary>
    public static RainmeterSkin Load(string file, Func<string, string?>? readFile = null, IDictionary<string, string>? builtIns = null)
    {
        var resources = FindResources(file);
        var ini = RainmeterIni.Load(file, resources, readFile);
        return new RainmeterSkin(ini, file, resources, builtIns);
    }

    /// <summary>A skin from text (tests, or a skin without files).</summary>
    public static RainmeterSkin FromText(string text, IDictionary<string, string>? builtIns = null) => new(RainmeterIni.Parse(text), null, null, builtIns);

    /// <summary>
    /// #@# is the @Resources folder of the skin's root config: Skins\Root\@Resources. Walk up from the file until a
    /// folder holds one (stopping at the "Skins" folder).
    /// </summary>
    public static string? FindResources(string file)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(file));
            for (int i = 0; dir is not null && i < 8; i++)
            {
                var res = Path.Combine(dir, "@Resources");
                if (Directory.Exists(res)) return res;
                var parent = Path.GetDirectoryName(dir);
                if (parent is null || Path.GetFileName(parent).Equals("Skins", StringComparison.OrdinalIgnoreCase)) return Path.Combine(dir, "@Resources");
                dir = parent;
            }
        }
        catch (ArgumentException) { }
        catch (IOException) { }
        return null;
    }

    public SkinMeasure? Measure(string name) => _measures.TryGetValue(name, out var m) ? m : null;
    public string? Variable(string name) => _vars.TryGetValue(name, out var v) ? v : null;

    // ───────── variables ─────────

    [GeneratedRegex("#([^#\\s\\[\\]\"]+)#")]
    private static partial Regex VarRef();

    [GeneratedRegex(@"\[([^\[\]""!][^\[\]""]*?)\]")]
    private static partial Regex SectionRef();

    /// <summary>Replaces #Variables# (nested ones too).</summary>
    public string Sub(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        var s = text;
        for (int pass = 0; pass < 8 && s.Contains('#'); pass++)
        {
            var next = VarRef().Replace(s, m => _vars.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
            if (next == s) break;
            s = next;
        }
        return s;
    }

    /// <summary>
    /// #Variables# and section variables: [Measure] (its text), [Measure:] (number), [Measure:%] (percent),
    /// [Measure:2] (number with decimals), and anything <paramref name="extra"/> knows ([Meter:X], [Meter:W] …).
    /// </summary>
    public string Resolve(string? text, Func<string, string?>? extra = null)
    {
        var s = Sub(text);
        if (!s.Contains('[')) return s;
        return SectionRef().Replace(s, m =>
        {
            var inner = m.Groups[1].Value;
            int colon = inner.IndexOf(':');
            var name = colon < 0 ? inner : inner[..colon];
            var arg = colon < 0 ? null : inner[(colon + 1)..];
            if (_measures.TryGetValue(name, out var ms))
            {
                if (arg is null) return ms.Text;
                if (arg == "") return ms.Value.ToString(CultureInfo.InvariantCulture);
                if (arg == "%") return Math.Round(ms.Percent * 100).ToString(CultureInfo.InvariantCulture);
                if (int.TryParse(arg, out var dec)) return Math.Round(ms.Value, Math.Clamp(dec, 0, 10)).ToString("F" + Math.Clamp(dec, 0, 10), CultureInfo.InvariantCulture);
                return ms.Text;
            }
            return extra?.Invoke(inner) ?? m.Value;
        });
    }

    // ───────── options (with MeterStyle) ─────────

    /// <summary>A meter or measure option, falling back to its MeterStyle sections (later styles win), with variables resolved.</summary>
    public string? Option(SkinMeter meter, string key, Func<string, string?>? extra = null) => Option(meter.Section, key, extra);

    internal string? Option(IniSection section, string key, Func<string, string?>? extra = null)
    {
        var raw = section.Get(key);
        if (raw is null && section.Get("MeterStyle") is { } styles)
            foreach (var st in Sub(styles).Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Reverse())
                if (Ini[st]?.Get(key) is { } v) { raw = v; break; }
        return raw is null ? null : Resolve(raw, extra);
    }

    public double Number(SkinMeter meter, string key, double fallback, Func<string, string?>? extra = null) =>
        RainmeterValues.Number(Option(meter, key, extra), fallback, Formula);

    public uint? Color(SkinMeter meter, string key, Func<string, string?>? extra = null) =>
        RainmeterValues.TryColor(Option(meter, key, extra), out var c) ? c : null;

    /// <summary>X or Y: "12", "12r" (from the previous meter's start), "12R" (from its end), or "(formula)".</summary>
    public SkinPosition Position(SkinMeter meter, string key, Func<string, string?>? extra = null)
    {
        var s = Option(meter, key, extra)?.Trim();
        if (string.IsNullOrEmpty(s)) return new SkinPosition(0, '\0');
        char rel = '\0';
        if (s.EndsWith('r') || s.EndsWith('R')) { rel = s[^1]; s = s[..^1]; }
        return new SkinPosition(RainmeterValues.Number(s, 0, Formula), rel);
    }

    /// <summary>The measures a meter shows: MeasureName, MeasureName2, MeasureName3 …</summary>
    public IReadOnlyList<SkinMeasure> MeterMeasures(SkinMeter meter)
    {
        var list = new List<SkinMeasure>();
        for (int i = 1; i <= 16; i++)
        {
            var n = Option(meter, i == 1 ? "MeasureName" : "MeasureName" + i);
            if (n is null) { if (i > 1) break; continue; }
            if (_measures.TryGetValue(n.Trim(), out var m)) list.Add(m);
        }
        return list;
    }

    /// <summary>Names in formulas: measures (their numbers), Counter and Random.</summary>
    double? Formula(string name)
    {
        if (_measures.TryGetValue(name, out var m)) return m.Value;
        if (name.Equals("Counter", StringComparison.OrdinalIgnoreCase)) return _counter;
        if (name.Equals("Random", StringComparison.OrdinalIgnoreCase)) return _random.NextDouble();
        return null;
    }

    // ───────── updating ─────────

    /// <summary>One update tick: every measure whose UpdateDivider is due reads its value.</summary>
    public void Update(ISkinHost host)
    {
        _counter++;
        foreach (var m in Measures)
        {
            if (m.Divider > 1 && (_counter - 1) % m.Divider != 0) continue;
            try { UpdateMeasure(m, host); }
            catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException or InvalidOperationException) { m.Value = 0; m.Text = ""; }
        }
    }

    void UpdateMeasure(SkinMeasure m, ISkinHost host)
    {
        var s = m.Section;
        string? O(string k) => Option(s, k);
        double N(string k, double d) => RainmeterValues.Number(O(k), d, Formula);
        if (O("Disabled") == "1") { m.Value = 0; m.Text = "0"; return; }
        bool invert = O("InvertMeasure") == "1";
        bool total = O("Total") == "1";
        double min = N("MinValue", 0), max = N("MaxValue", double.NaN);
        double v = 0;
        string? text = null;
        switch (m.Type.ToLowerInvariant())
        {
            case "time":
            {
                var now = host.Now;
                if (O("TimeZone") is { } tz && !tz.Equals("local", StringComparison.OrdinalIgnoreCase) && double.TryParse(tz, NumberStyles.Float, CultureInfo.InvariantCulture, out var off))
                    now = now.ToUniversalTime().AddHours(off);
                v = (now - new DateTime(1601, 1, 1)).TotalSeconds;
                text = O("Format") is { } f ? StrFTime(f, now) : now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                break;
            }
            case "cpu":
                v = host.CpuPercent; if (double.IsNaN(max)) max = 100;
                break;
            case "physicalmemory":
            case "memory":
            case "swapmemory":
            {
                var (t, a) = m.Type.Equals("PhysicalMemory", StringComparison.OrdinalIgnoreCase) ? host.PhysicalMemory : host.CommitMemory;
                if (m.Type.Equals("SwapMemory", StringComparison.OrdinalIgnoreCase))
                {
                    var (pt, pa) = host.PhysicalMemory;
                    t = Math.Max(0, t - pt); a = Math.Max(0, Math.Min(t, a - pa));
                }
                v = total ? t : invert ? a : t - a;
                if (double.IsNaN(max)) max = t;
                invert = false;
                break;
            }
            case "freediskspace":
            {
                var drive = (O("Drive") ?? "C:").Trim().TrimEnd('\\');
                if (host.Disk(drive) is { } d)
                {
                    v = total ? d.Total : invert ? d.Total - d.Free : d.Free;
                    if (double.IsNaN(max)) max = d.Total;
                }
                invert = false;
                break;
            }
            case "uptime":
            {
                var up = host.Uptime;
                v = up.TotalSeconds;
                bool addDays = O("AddDaysToHours") == "1";
                text = PrintfFormat(O("Format") ?? "%4!i!d %3!i!:%2!02i!", up, addDays);
                break;
            }
            case "calc":
            {
                if (!MathExpression.TryEvaluate(O("Formula") ?? "0", out v, Formula)) v = 0;
                if (O("UpdateRandom") == "1" || (O("Formula") ?? "").Contains("Random", StringComparison.OrdinalIgnoreCase))
                {
                    double lo = N("LowBound", 0), hi = N("HighBound", 100);
                    if ((O("Formula") ?? "").Trim().Equals("Random", StringComparison.OrdinalIgnoreCase)) v = Math.Round(lo + _random.NextDouble() * (hi - lo));
                }
                break;
            }
            case "string":
                text = O("String") ?? "";
                v = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var sv) ? sv : 0;
                break;
            case "netin": v = host.NetIn; break;
            case "netout": v = host.NetOut; break;
            case "nettotal": v = host.NetIn + host.NetOut; break;
            default:
                m.Value = 0; m.Text = ""; return; // unsupported: plugins, web parsers, scripts …
        }
        if (invert && !double.IsNaN(max)) v = max - v + min;
        m.Min = min;
        m.Max = double.IsNaN(max) ? 0 : max;
        if (v > m.SeenMax) m.SeenMax = v;
        m.Value = v;
        text ??= MathExpression.Format(Math.Round(v, 6), CultureInfo.InvariantCulture).Replace(",", "");
        m.Text = Substitute(text, O("Substitute"), O("RegExpSubstitute") == "1");
    }

    /// <summary>Substitute="old":"new","x":"y" — plain text (or regular expressions with RegExpSubstitute=1).</summary>
    public static string Substitute(string text, string? rules, bool regex = false)
    {
        if (string.IsNullOrWhiteSpace(rules)) return text;
        var parts = Regex.Matches(rules, "(\"[^\"]*\"|'[^']*')\\s*:\\s*(\"[^\"]*\"|'[^']*')");
        foreach (Match p in parts)
        {
            var from = p.Groups[1].Value[1..^1];
            var to = p.Groups[2].Value[1..^1];
            if (from.Length == 0) { if (text.Length == 0) text = to; continue; }
            if (regex)
            {
                try { text = Regex.Replace(text, from, to.Replace("\\", "$"), RegexOptions.None, TimeSpan.FromMilliseconds(50)); } catch (ArgumentException) { } catch (RegexMatchTimeoutException) { }
            }
            else text = text.Replace(from, to, StringComparison.Ordinal);
        }
        return text;
    }

    // ───────── text formatting ─────────

    /// <summary>
    /// A String meter's text: Text with %1, %2 … replaced by its measures (formatted with NumOfDecimals, AutoScale,
    /// Percentual and Scale), or the first measure alone; Prefix and Postfix around it; StringCase applied.
    /// </summary>
    public string MeterText(SkinMeter meter, Func<string, string?>? extra = null)
    {
        var measures = MeterMeasures(meter);
        int decimals = (int)Math.Clamp(Number(meter, "NumOfDecimals", 0, extra), 0, 10);
        int autoScale = (int)Number(meter, "AutoScale", 0, extra);
        bool percent = Option(meter, "Percentual", extra) == "1";
        double scale = Number(meter, "Scale", 1, extra);
        string Show(SkinMeasure m)
        {
            bool numeric = !m.Type.Equals("Time", StringComparison.OrdinalIgnoreCase) && !m.Type.Equals("String", StringComparison.OrdinalIgnoreCase)
                && !m.Type.Equals("Uptime", StringComparison.OrdinalIgnoreCase) && m.Section.Get("Substitute") is null;
            if (!numeric) return m.Text;
            double v = percent ? m.Percent * 100 : m.Value / (scale == 0 ? 1 : scale);
            return FormatNumber(v, decimals, autoScale);
        }
        var text = Option(meter, "Text", extra);
        string result;
        if (text is null) result = measures.Count > 0 ? Show(measures[0]) : "";
        else
        {
            result = text;
            for (int i = measures.Count; i >= 1; i--) result = result.Replace("%" + i, Show(measures[i - 1]));
        }
        result = (Option(meter, "Prefix", extra) ?? "") + result + (Option(meter, "Postfix", extra) ?? "");
        result = result.Replace("#CRLF#", "\n", StringComparison.OrdinalIgnoreCase);
        return (Option(meter, "StringCase", extra) ?? "").ToUpperInvariant() switch
        {
            "UPPER" => result.ToUpper(CultureInfo.CurrentCulture),
            "LOWER" => result.ToLower(CultureInfo.CurrentCulture),
            "PROPER" => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(result.ToLower(CultureInfo.CurrentCulture)),
            _ => result,
        };
    }

    /// <summary>AutoScale 1/1k = 1024 steps (k, M, G, T), 2/2k = 1000 steps.</summary>
    public static string FormatNumber(double v, int decimals, int autoScale)
    {
        string suffix = "";
        if (autoScale is 1 or 2)
        {
            double step = autoScale == 1 ? 1024 : 1000;
            string[] units = { "", "k", "M", "G", "T" };
            int i = 0;
            while (Math.Abs(v) >= step && i < units.Length - 1) { v /= step; i++; }
            suffix = units[i];
            if (i > 0 && decimals == 0) decimals = 1;
            suffix = i > 0 ? " " + suffix : "";
        }
        return v.ToString("F" + decimals, CultureInfo.InvariantCulture) + suffix;
    }

    /// <summary>C strftime as Rainmeter's Time measure uses it (%#d drops the leading zero).</summary>
    public static string StrFTime(string format, DateTime t)
    {
        var c = CultureInfo.CurrentCulture;
        var sb = new StringBuilder();
        for (int i = 0; i < format.Length; i++)
        {
            if (format[i] != '%' || i + 1 >= format.Length) { sb.Append(format[i]); continue; }
            bool noPad = false;
            char f = format[++i];
            if (f == '#' && i + 1 < format.Length) { noPad = true; f = format[++i]; }
            string P(int n) => noPad ? n.ToString(CultureInfo.InvariantCulture) : n.ToString("00", CultureInfo.InvariantCulture);
            sb.Append(f switch
            {
                'a' => t.ToString("ddd", c),
                'A' => t.ToString("dddd", c),
                'b' or 'h' => t.ToString("MMM", c),
                'B' => t.ToString("MMMM", c),
                'c' => t.ToString("g", c),
                'd' => P(t.Day),
                'e' => t.Day.ToString(CultureInfo.InvariantCulture).PadLeft(2),
                'H' => P(t.Hour),
                'I' => P(t.Hour % 12 == 0 ? 12 : t.Hour % 12),
                'j' => noPad ? t.DayOfYear.ToString(CultureInfo.InvariantCulture) : t.DayOfYear.ToString("000", CultureInfo.InvariantCulture),
                'm' => P(t.Month),
                'M' => P(t.Minute),
                'p' => t.Hour < 12 ? "AM" : "PM",
                'S' => P(t.Second),
                'u' => ((int)t.DayOfWeek == 0 ? 7 : (int)t.DayOfWeek).ToString(CultureInfo.InvariantCulture),
                'w' => ((int)t.DayOfWeek).ToString(CultureInfo.InvariantCulture),
                'x' => t.ToString("d", c),
                'X' => t.ToString("T", c),
                'y' => P(t.Year % 100),
                'Y' => t.Year.ToString(CultureInfo.InvariantCulture),
                'z' or 'Z' => TimeZoneInfo.Local.StandardName,
                '%' => "%",
                _ => "%" + f,
            });
        }
        return sb.ToString();
    }

    /// <summary>The Uptime measure's printf-style format: %1 seconds, %2 minutes, %3 hours, %4 days; !02i! pads.</summary>
    public static string PrintfFormat(string format, TimeSpan up, bool addDaysToHours)
    {
        long days = (long)up.TotalDays;
        long hours = addDaysToHours ? (long)up.TotalHours : up.Hours;
        long[] values = { up.Seconds, up.Minutes, hours, days };
        return Regex.Replace(format, @"%([1-4])(?:!([^!]*)!)?", m =>
        {
            var v = values[m.Groups[1].Value[0] - '1'];
            var spec = m.Groups[2].Success ? m.Groups[2].Value : "i";
            var pad = Regex.Match(spec, @"^0?(\d+)");
            int width = pad.Success ? int.Parse(pad.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            var s = v.ToString(CultureInfo.InvariantCulture);
            return spec.StartsWith('0') ? s.PadLeft(width, '0') : s.PadLeft(width);
        });
    }

    // ───────── shapes ─────────

    /// <summary>A Shape meter's Shape, Shape2 … definitions (Rectangle, Ellipse, Line with Fill Color / Stroke Color / StrokeWidth).</summary>
    public IReadOnlyList<SkinShape> Shapes(SkinMeter meter, Func<string, string?>? extra = null)
    {
        var list = new List<SkinShape>();
        for (int i = 1; i <= 32; i++)
        {
            var def = Option(meter, i == 1 ? "Shape" : "Shape" + i, extra);
            if (def is null) { if (i > 1) break; continue; }
            var parts = SplitTop(def, '|');
            if (parts.Count == 0) continue;
            var head = parts[0].Trim();
            int sp = head.IndexOf(' ');
            if (sp < 0) continue;
            var kind = head[..sp];
            if (!kind.Equals("Rectangle", StringComparison.OrdinalIgnoreCase) && !kind.Equals("Ellipse", StringComparison.OrdinalIgnoreCase) && !kind.Equals("Line", StringComparison.OrdinalIgnoreCase)) continue;
            var args = SplitTop(head[(sp + 1)..], ',').Select(a => RainmeterValues.Number(a, 0, Formula)).ToArray();
            uint? fill = 0xFFFFFFFF, stroke = 0xFF000000;
            double width = 1;
            foreach (var mod in parts.Skip(1).Select(p => p.Trim()))
            {
                if (mod.StartsWith("Fill Color", StringComparison.OrdinalIgnoreCase)) fill = RainmeterValues.TryColor(mod[10..].Trim(), out var c) ? c : fill;
                else if (mod.StartsWith("Stroke Color", StringComparison.OrdinalIgnoreCase)) stroke = RainmeterValues.TryColor(mod[12..].Trim(), out var c) ? c : stroke;
                else if (mod.StartsWith("StrokeWidth", StringComparison.OrdinalIgnoreCase)) width = RainmeterValues.Number(mod[11..].Trim(), 1, Formula);
            }
            list.Add(new SkinShape(kind.ToLowerInvariant(), args, fill, stroke, width));
        }
        return list;
    }

    /// <summary>Splits on a separator outside parentheses.</summary>
    static List<string> SplitTop(string s, char sep)
    {
        var list = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')') depth = Math.Max(0, depth - 1);
            else if (s[i] == sep && depth == 0) { list.Add(s[start..i]); start = i + 1; }
        }
        list.Add(s[start..]);
        return list;
    }
}
