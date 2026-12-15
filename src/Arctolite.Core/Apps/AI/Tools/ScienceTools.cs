using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Almanac;

namespace Arctolite.Core.Apps.AI.Tools;

// ==================================================================================================== the elements

/// <summary>A chemical element (IUPAC standard atomic weights, abridged; [n] = mass number of the most stable isotope).</summary>
public sealed record Element(int Number, string Symbol, string Name, string Mass, string Category, int Group, int Period, string State);

/// <summary>The periodic table, built in (no internet): every element's number, symbol, mass, category, group, period and state.</summary>
public static class PeriodicTable
{
    // Z|symbol|name|mass|category|group (0 = f-block)|period|state at 20 °C (g, l, s, ? = unknown)
    const string Data =
        "1|H|Hydrogen|1.008|nonmetal|1|1|g;2|He|Helium|4.0026|noble gas|18|1|g;3|Li|Lithium|6.94|alkali metal|1|2|s;4|Be|Beryllium|9.0122|alkaline earth metal|2|2|s;" +
        "5|B|Boron|10.81|metalloid|13|2|s;6|C|Carbon|12.011|nonmetal|14|2|s;7|N|Nitrogen|14.007|nonmetal|15|2|g;8|O|Oxygen|15.999|nonmetal|16|2|g;9|F|Fluorine|18.998|halogen|17|2|g;" +
        "10|Ne|Neon|20.180|noble gas|18|2|g;11|Na|Sodium|22.990|alkali metal|1|3|s;12|Mg|Magnesium|24.305|alkaline earth metal|2|3|s;13|Al|Aluminium|26.982|post-transition metal|13|3|s;" +
        "14|Si|Silicon|28.085|metalloid|14|3|s;15|P|Phosphorus|30.974|nonmetal|15|3|s;16|S|Sulfur|32.06|nonmetal|16|3|s;17|Cl|Chlorine|35.45|halogen|17|3|g;18|Ar|Argon|39.95|noble gas|18|3|g;" +
        "19|K|Potassium|39.098|alkali metal|1|4|s;20|Ca|Calcium|40.078|alkaline earth metal|2|4|s;21|Sc|Scandium|44.956|transition metal|3|4|s;22|Ti|Titanium|47.867|transition metal|4|4|s;" +
        "23|V|Vanadium|50.942|transition metal|5|4|s;24|Cr|Chromium|51.996|transition metal|6|4|s;25|Mn|Manganese|54.938|transition metal|7|4|s;26|Fe|Iron|55.845|transition metal|8|4|s;" +
        "27|Co|Cobalt|58.933|transition metal|9|4|s;28|Ni|Nickel|58.693|transition metal|10|4|s;29|Cu|Copper|63.546|transition metal|11|4|s;30|Zn|Zinc|65.38|transition metal|12|4|s;" +
        "31|Ga|Gallium|69.723|post-transition metal|13|4|s;32|Ge|Germanium|72.630|metalloid|14|4|s;33|As|Arsenic|74.922|metalloid|15|4|s;34|Se|Selenium|78.971|nonmetal|16|4|s;" +
        "35|Br|Bromine|79.904|halogen|17|4|l;36|Kr|Krypton|83.798|noble gas|18|4|g;37|Rb|Rubidium|85.468|alkali metal|1|5|s;38|Sr|Strontium|87.62|alkaline earth metal|2|5|s;" +
        "39|Y|Yttrium|88.906|transition metal|3|5|s;40|Zr|Zirconium|91.224|transition metal|4|5|s;41|Nb|Niobium|92.906|transition metal|5|5|s;42|Mo|Molybdenum|95.95|transition metal|6|5|s;" +
        "43|Tc|Technetium|[98]|transition metal|7|5|s;44|Ru|Ruthenium|101.07|transition metal|8|5|s;45|Rh|Rhodium|102.91|transition metal|9|5|s;46|Pd|Palladium|106.42|transition metal|10|5|s;" +
        "47|Ag|Silver|107.87|transition metal|11|5|s;48|Cd|Cadmium|112.41|transition metal|12|5|s;49|In|Indium|114.82|post-transition metal|13|5|s;50|Sn|Tin|118.71|post-transition metal|14|5|s;" +
        "51|Sb|Antimony|121.76|metalloid|15|5|s;52|Te|Tellurium|127.60|metalloid|16|5|s;53|I|Iodine|126.90|halogen|17|5|s;54|Xe|Xenon|131.29|noble gas|18|5|g;" +
        "55|Cs|Caesium|132.91|alkali metal|1|6|s;56|Ba|Barium|137.33|alkaline earth metal|2|6|s;57|La|Lanthanum|138.91|lanthanide|0|6|s;58|Ce|Cerium|140.12|lanthanide|0|6|s;" +
        "59|Pr|Praseodymium|140.91|lanthanide|0|6|s;60|Nd|Neodymium|144.24|lanthanide|0|6|s;61|Pm|Promethium|[145]|lanthanide|0|6|s;62|Sm|Samarium|150.36|lanthanide|0|6|s;" +
        "63|Eu|Europium|151.96|lanthanide|0|6|s;64|Gd|Gadolinium|157.25|lanthanide|0|6|s;65|Tb|Terbium|158.93|lanthanide|0|6|s;66|Dy|Dysprosium|162.50|lanthanide|0|6|s;" +
        "67|Ho|Holmium|164.93|lanthanide|0|6|s;68|Er|Erbium|167.26|lanthanide|0|6|s;69|Tm|Thulium|168.93|lanthanide|0|6|s;70|Yb|Ytterbium|173.05|lanthanide|0|6|s;" +
        "71|Lu|Lutetium|174.97|lanthanide|3|6|s;72|Hf|Hafnium|178.49|transition metal|4|6|s;73|Ta|Tantalum|180.95|transition metal|5|6|s;74|W|Tungsten|183.84|transition metal|6|6|s;" +
        "75|Re|Rhenium|186.21|transition metal|7|6|s;76|Os|Osmium|190.23|transition metal|8|6|s;77|Ir|Iridium|192.22|transition metal|9|6|s;78|Pt|Platinum|195.08|transition metal|10|6|s;" +
        "79|Au|Gold|196.97|transition metal|11|6|s;80|Hg|Mercury|200.59|transition metal|12|6|l;81|Tl|Thallium|204.38|post-transition metal|13|6|s;82|Pb|Lead|207.2|post-transition metal|14|6|s;" +
        "83|Bi|Bismuth|208.98|post-transition metal|15|6|s;84|Po|Polonium|[209]|post-transition metal|16|6|s;85|At|Astatine|[210]|halogen|17|6|s;86|Rn|Radon|[222]|noble gas|18|6|g;" +
        "87|Fr|Francium|[223]|alkali metal|1|7|s;88|Ra|Radium|[226]|alkaline earth metal|2|7|s;89|Ac|Actinium|[227]|actinide|0|7|s;90|Th|Thorium|232.04|actinide|0|7|s;" +
        "91|Pa|Protactinium|231.04|actinide|0|7|s;92|U|Uranium|238.03|actinide|0|7|s;93|Np|Neptunium|[237]|actinide|0|7|s;94|Pu|Plutonium|[244]|actinide|0|7|s;" +
        "95|Am|Americium|[243]|actinide|0|7|s;96|Cm|Curium|[247]|actinide|0|7|s;97|Bk|Berkelium|[247]|actinide|0|7|s;98|Cf|Californium|[251]|actinide|0|7|s;" +
        "99|Es|Einsteinium|[252]|actinide|0|7|s;100|Fm|Fermium|[257]|actinide|0|7|?;101|Md|Mendelevium|[258]|actinide|0|7|?;102|No|Nobelium|[259]|actinide|0|7|?;" +
        "103|Lr|Lawrencium|[266]|actinide|3|7|?;104|Rf|Rutherfordium|[267]|transition metal|4|7|?;105|Db|Dubnium|[268]|transition metal|5|7|?;106|Sg|Seaborgium|[269]|transition metal|6|7|?;" +
        "107|Bh|Bohrium|[270]|transition metal|7|7|?;108|Hs|Hassium|[269]|transition metal|8|7|?;109|Mt|Meitnerium|[278]|transition metal|9|7|?;110|Ds|Darmstadtium|[281]|transition metal|10|7|?;" +
        "111|Rg|Roentgenium|[282]|transition metal|11|7|?;112|Cn|Copernicium|[285]|transition metal|12|7|?;113|Nh|Nihonium|[286]|post-transition metal|13|7|?;114|Fl|Flerovium|[289]|post-transition metal|14|7|?;" +
        "115|Mc|Moscovium|[290]|post-transition metal|15|7|?;116|Lv|Livermorium|[293]|post-transition metal|16|7|?;117|Ts|Tennessine|[294]|halogen|17|7|?;118|Og|Oganesson|[294]|noble gas|18|7|?";

    public static readonly IReadOnlyList<Element> All = Data.Split(';').Select(r => r.Split('|')).Select(f => new Element(
        int.Parse(f[0], CultureInfo.InvariantCulture), f[1], f[2], f[3], f[4], int.Parse(f[5], CultureInfo.InvariantCulture), int.Parse(f[6], CultureInfo.InvariantCulture),
        f[7] switch { "g" => "Gas", "l" => "Liquid", "s" => "Solid", _ => "Unknown (made only a few atoms at a time)" })).ToList();

    static readonly Dictionary<string, Element> ByName = All.ToDictionary(e => e.Name.ToLowerInvariant())
        .Concat(new[] { ("aluminum", 13), ("cesium", 55), ("sulphur", 16) }.Select(x => KeyValuePair.Create(x.Item1, All[x.Item2 - 1])))
        .ToDictionary(kv => kv.Key, kv => kv.Value);
    static readonly Dictionary<string, Element> BySymbol = All.ToDictionary(e => e.Symbol, StringComparer.Ordinal);

    public static Element? Number(int z) => z is >= 1 and <= 118 ? All[z - 1] : null;
    public static Element? Name(string name) => ByName.TryGetValue(name.Trim().ToLowerInvariant(), out var e) ? e : null;
    /// <summary>By symbol, case-sensitive as written ("Fe", "He"); "fe" counts only when <paramref name="loose"/>.</summary>
    public static Element? Symbol(string s, bool loose = false)
    {
        s = s.Trim();
        if (BySymbol.TryGetValue(s, out var e)) return e;
        if (!loose || s.Length is < 1 or > 2) return null;
        return BySymbol.TryGetValue(char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant(), out e) ? e : null;
    }

    static readonly Regex NameRx = new(@"\b(" + string.Join("|", ByName.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)) + @")\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The elements named in a text ("iron", "Fe" after "symbol"/"element"), in order.</summary>
    public static List<Element> Named(string text)
    {
        var list = new List<Element>();
        foreach (Match m in NameRx.Matches(text))
            if (Name(m.Value) is { } e && !list.Contains(e)) list.Add(e);
        return list;
    }
}

public sealed partial class ElementTool : AITool
{
    public override string Key => "element";
    public override string Name => "Periodic table";
    public override string Category => "Science";
    public override string Description => "Any element's atomic number, symbol, mass, group, period and state — built in, works offline.";
    public override string Example => "what's the atomic number of iron";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "element " + input;
    public override string Busy => "Looking at the periodic table…";

    [GeneratedRegex(@"\b(?:atomic\s+(?:number|mass|weight)|proton(?:s|\s+number)?|electrons?|element(?:s)?|periodic\s+table|chemical\s+symbol|symbol|molar\s+mass|which\s+group|what\s+group|what\s+period|noble\s+gas|metalloid|halogen)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Words();
    [GeneratedRegex(@"\b(?:atomic\s+number|element(?:\s+number)?|number|proton(?:s)?|z\s*=)\s*(?<n>\d{1,3})\b|\b(?<n>\d{1,3})(?:st|nd|rd|th)\s+element\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumberRx();
    [GeneratedRegex(@"\b(?:symbol|element)\s+(?<s>[A-Z][a-z]?)\b|\b(?<s>[A-Z][a-z]?)\s+(?:element|symbol)\b|^(?:what\s+is|what's)\s+(?<s>[A-Z][a-z]?)\s*\??$")]
    private static partial Regex SymbolRx();

    /// <summary>The element a question is about, or null.</summary>
    public static Element? Find(string question)
    {
        if (question.Length > 200) return null;
        var named = PeriodicTable.Named(question);
        bool words = Words().IsMatch(question);
        if (named.Count > 0 && words) return named[0];
        if (words && NumberRx().Match(question) is { Success: true } n && int.TryParse(n.Groups["n"].Value, out var z) && PeriodicTable.Number(z) is { } byNumber) return byNumber;
        if (SymbolRx().Match(question) is { Success: true } s && PeriodicTable.Symbol(s.Groups["s"].Value) is { } bySymbol && (words || question.TrimStart().StartsWith("what", StringComparison.OrdinalIgnoreCase))) return bySymbol;
        return null;
    }

    public override double Match(string question) => Find(question) is null ? 0 : 0.93;

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (Find(question) is not { } e) return Task.FromResult<ToolOutput?>(null);
        string group = e.Group == 0 ? (e.Category == "lanthanide" ? "f-block (lanthanides)" : "f-block (actinides)") : e.Group.ToString(CultureInfo.InvariantCulture);
        string mass = e.Mass.StartsWith('[') ? $"{e.Mass} (mass number of its most stable isotope)" : e.Mass + " u";
        var rows = new List<(string, string)>
        {
            ("Atomic number", e.Number.ToString(CultureInfo.InvariantCulture)), ("Symbol", e.Symbol), ("Atomic mass", mass),
            ("Category", char.ToUpperInvariant(e.Category[0]) + e.Category[1..]), ("Group", group), ("Period", e.Period.ToString(CultureInfo.InvariantCulture)),
            ("State at room temperature", e.State), ("Protons (and electrons when neutral)", e.Number.ToString(CultureInfo.InvariantCulture)),
        };
        var text = $"{e.Name} ({e.Symbol}): atomic number {e.Number}.\n" + ToolText.Lines(rows);
        var md = $"⚛️ **{e.Name}** ({e.Symbol}) — atomic number **{e.Number}**\n\n" + ToolText.Table(rows.Skip(2), "", "") + "\n\nFrom the built-in periodic table (IUPAC standard atomic weights).";
        return Task.FromResult<ToolOutput?>(Instant(e.Name, text, md));
    }
}

// ==================================================================================================== eclipses

/// <summary>
/// The next solar or lunar eclipses — seen from a place when one is named (or the home place): whether it's partial,
/// total or annular there, when it starts, peaks and ends in local time and how much of the Sun is covered. Computed
/// with the Almanac's Meeus engine, so it works offline.
/// </summary>
public sealed partial class EclipseTool : AITool
{
    public override string Key => "eclipse";
    public override string Name => "Eclipses";
    public override string Category => "Science";
    public override string Description => "The next solar and lunar eclipses, and which ones you can see from a place (computed offline).";
    public override string Example => "when is the next solar eclipse visible in Ohio";
    public override string? AsQuestion(string input) => input.Length == 0 ? "next eclipses" : "next eclipse visible in " + input;
    public override string Busy => "Working out the eclipses…";

    [GeneratedRegex(@"\beclipses?\b", RegexOptions.IgnoreCase)] private static partial Regex Words();
    [GeneratedRegex(@"\b(?:from|over)\s+(?<p>[\p{L}][\p{L}\p{M} .,'’-]{1,50}?)\s*(?:$|[?!.]|\s+(?:in|on|this|next|and)\b)", RegexOptions.IgnoreCase)] private static partial Regex FromPlace();

    public override double Match(string question) => question.Length < 200 && Words().IsMatch(question) ? 0.93 : 0;

    /// <summary>The place named after "in"/"from"/"over", if any (not years: "in 2027").</summary>
    public static string? PlaceOf(string question)
    {
        var q = Regex.Replace(question, @"\b(?:in|by|before|after|until)\s+\d{4}\b", " ");
        var p = Places.PlaceIn(q);
        if (p is null && FromPlace().Match(q) is { Success: true } m) p = m.Groups["p"].Value.Trim();
        if (p is null) return null;
        p = Regex.Replace(p, @"^(?:the\s+)?(?:sky\s+)?(?:above|over)\s+", "", RegexOptions.IgnoreCase).Trim();
        return p.Length >= 2 && !Regex.IsMatch(p, @"^(?:the\s+)?(?:future|world|sky|next|coming|years?|decade)\b", RegexOptions.IgnoreCase) ? p : null;
    }

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        bool solar = Regex.IsMatch(question, @"\b(?:solar|sun)\b", RegexOptions.IgnoreCase);
        bool lunar = Regex.IsMatch(question, @"\b(?:lunar|moon|blood\s+moon)\b", RegexOptions.IgnoreCase);
        if (!solar && !lunar) solar = lunar = true;
        bool totalOnly = Regex.IsMatch(question, @"\btotal(?:ity)?\b", RegexOptions.IgnoreCase);
        bool annularOnly = Regex.IsMatch(question, @"\bannular|ring\s+of\s+fire\b", RegexOptions.IgnoreCase);
        var named = PlaceOf(question);
        var place = await Places.PlaceOrHomeAsync(named, ctx, ct).ConfigureAwait(false);
        var now = ctx.Now.UtcDateTime;
        var sb = new StringBuilder();
        var md = new StringBuilder();
        if (place is null)
        {
            if (named is not null) return null; // a place we can't find: better no card than a wrong one
            var list = Eclipses.Between(now, now.AddYears(3), solar, lunar).Where(e => (!totalOnly || e.Type is EclipseType.Total) && (!annularOnly || e.Type is EclipseType.Annular)).Take(6).ToList();
            md.Append("🌘 **Next eclipses** (worldwide)\n\n| Date (UTC) | Eclipse | Seen from |\n|---|---|---|\n");
            foreach (var e in list)
            {
                var regions = e.Nasa?.Regions ?? "";
                md.Append($"| {e.GreatestUtc:d MMM yyyy} | {e.TypeName} | {regions} |\n");
                sb.Append($"{e.GreatestUtc:yyyy-MM-dd}: {e.TypeName}{(regions.Length > 0 ? " — visible from " + regions : "")}\n");
            }
            md.Append("\nName a place (\"…visible in Ohio\") to see which ones you can watch from there. Eclipse regions: NASA/GSFC (Fred Espenak).");
            return Instant("Eclipses", "Next eclipses (worldwide):\n" + sb, md.ToString());
        }

        var zone = place.TimeZone is { } tz ? Calendar.TimeZoneMap.Find(tz) ?? TimeZoneInfo.Local : TimeZoneInfo.Local;
        string L(DateTime? utc, string fmt = "HH:mm") => utc is { } u ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(u, DateTimeKind.Utc), zone).ToString(fmt, CultureInfo.InvariantCulture) : "—";
        var at = new GeoPoint(place.Latitude, place.Longitude);
        string zoneLabel = LocalDay.OffsetLabel(zone, now);
        md.Append($"🌘 **Eclipses seen from {place.Label}**\n\n");
        sb.Append($"Eclipses visible from {place.Label} (local time, {zone.Id}):\n");

        if (solar)
        {
            var found = new List<(Eclipse E, Eclipses.LocalSolar L)>();
            foreach (var e in Eclipses.Between(now, now.AddYears(80), solar: true, lunar: false))
            {
                ct.ThrowIfCancellationRequested();
                var local = Eclipses.SolarFromPlace(e, at);
                if (!local.Visible || local.Magnitude < 0.01) continue;
                bool totalHere = local.Central && e.Type is EclipseType.Total or EclipseType.Hybrid && local.Magnitude >= 1;
                bool annularHere = local.Central && !totalHere;
                if (totalOnly && !totalHere || annularOnly && !annularHere) continue;
                found.Add((e, local));
                if (found.Count >= (totalOnly || annularOnly ? 1 : 3)) break;
            }
            if (found.Count == 0)
            {
                md.Append($"No {(totalOnly ? "total " : annularOnly ? "annular " : "")}solar eclipse is visible from there in the next 80 years.\n\n");
                sb.Append("Solar: none visible in the next 80 years.\n");
            }
            else
            {
                var (e, l) = found[0];
                string kind = l.Central ? (e.Type is EclipseType.Annular ? "annular (a ring of fire)" : "total") : "partial";
                md.Append($"**Next solar eclipse: {L(l.MaxUtc, "dddd d MMMM yyyy")}** — {kind} there, {l.Obscuration * 100:0}% of the Sun covered at its peak.\n\n");
                md.Append($"| Solar eclipse | Starts | Peak | Ends | Sun covered |\n|---|---|---|---|---|\n");
                foreach (var (fe, fl) in found)
                {
                    string k = fl.Central ? (fe.Type is EclipseType.Annular ? "Annular" : "Total") : "Partial";
                    md.Append($"| {L(fl.MaxUtc, "d MMM yyyy")} ({k}) | {L(fl.StartUtc)} | {L(fl.MaxUtc)} | {L(fl.EndUtc)} | {fl.Obscuration * 100:0}% |\n");
                    sb.Append($"Solar eclipse {L(fl.MaxUtc, "yyyy-MM-dd")}: {k.ToLowerInvariant()} from there; starts {L(fl.StartUtc)}, peak {L(fl.MaxUtc)} ({fl.Obscuration * 100:0}% of the Sun covered, Sun {fl.SunAltitudeAtMax:0}° up), ends {L(fl.EndUtc)}.\n");
                }
                md.Append('\n');
            }
        }
        if (lunar)
        {
            var found = new List<(Eclipse E, Eclipses.Visibility V)>();
            bool penumbralToo = Regex.IsMatch(question, @"\bpenumbral\b", RegexOptions.IgnoreCase);
            foreach (var e in Eclipses.Between(now, now.AddYears(30), solar: false, lunar: true))
            {
                if (e.Type == EclipseType.Penumbral && !penumbralToo) continue; // hard to notice
                if (totalOnly && e.Type != EclipseType.Total) continue;
                var (v, _) = Eclipses.LunarVisibility(e, at);
                if (v == Eclipses.Visibility.No) continue;
                found.Add((e, v));
                if (found.Count >= (totalOnly ? 1 : 3)) break;
            }
            if (found.Count > 0)
            {
                var (e, v) = found[0];
                md.Append($"**Next lunar eclipse: {L(e.GreatestUtc, "dddd d MMMM yyyy")}** — {e.TypeName.ToLowerInvariant()}{(v == Eclipses.Visibility.Partly ? ", with the Moon rising or setting during it" : "")}.\n\n");
                md.Append("| Lunar eclipse | Peak | Seen |\n|---|---|---|\n");
                foreach (var (fe, fv) in found)
                {
                    md.Append($"| {L(fe.GreatestUtc, "d MMM yyyy")} ({fe.TypeName.Replace(" lunar eclipse", "")}) | {L(fe.GreatestUtc)} | {(fv == Eclipses.Visibility.Yes ? "Yes" : "Partly (Moon low)")} |\n");
                    sb.Append($"Lunar eclipse {L(fe.GreatestUtc, "yyyy-MM-dd")}: {fe.TypeName.ToLowerInvariant()}, peak {L(fe.GreatestUtc)}{(fv == Eclipses.Visibility.Partly ? " (only partly: the Moon rises or sets during it)" : "")}.\n");
                }
                md.Append('\n');
            }
            else sb.Append("Lunar: none visible in the next 30 years.\n");
        }
        md.Append($"Times are local ({zoneLabel}). Computed on this PC from the Sun's and Moon's positions (Meeus); within a few minutes. Never look at the Sun without eclipse glasses.");
        if (place.LookupCredit.Length > 0) md.Append("\n\n" + place.LookupCredit);
        return Instant("Eclipses", sb.ToString(), md.ToString());
    }
}
