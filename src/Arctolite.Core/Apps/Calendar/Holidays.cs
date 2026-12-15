using System.Globalization;
using System.Text.Json;

namespace Arctolite.Core.Apps.Calendar;

/// <summary>Public holidays are days off; regional ones are days off in some states/provinces; observances aren't days off.</summary>
public enum HolidayKind { Public, Regional, Observance }

/// <summary>
/// A holiday on a date. <see cref="Actual"/> is set when the day off is moved (observed) from the real date, e.g.
/// Independence Day on a Saturday is observed on Friday the 3rd.
/// </summary>
public sealed record Holiday(DateOnly Date, string Name, HolidayKind Kind, DateOnly? Actual = null, string? Note = null)
{
    public bool Observed => Actual is { } a && a != Date;
}

/// <summary>
/// Holidays computed on the PC from each country's rules (no internet): the United States (federal holidays and
/// common observances), the United Kingdom (England and Wales, Scotland, Northern Ireland), Canada, Australia,
/// Germany, France, Spain, Mexico and India. Other countries come from Nager.Date (see <see cref="NagerDate"/>).
/// </summary>
public static class Holidays
{
    /// <summary>The countries with built-in rules (ISO 3166 codes) and their names.</summary>
    public static IReadOnlyList<(string Code, string Name)> BuiltIn { get; } = new[]
    {
        ("US", "United States"), ("GB", "United Kingdom"), ("CA", "Canada"), ("AU", "Australia"), ("DE", "Germany"),
        ("FR", "France"), ("ES", "Spain"), ("MX", "Mexico"), ("IN", "India"),
    };

    /// <summary>Regions with their own extra holidays ("" = the whole country).</summary>
    public static IReadOnlyList<(string Code, string Name)> Regions(string country) => country.ToUpperInvariant() switch
    {
        "GB" => new[] { ("ENG", "England and Wales"), ("SCT", "Scotland"), ("NIR", "Northern Ireland") },
        _ => Array.Empty<(string, string)>(),
    };

    public static bool HasRules(string country) => BuiltIn.Any(c => c.Code.Equals(country, StringComparison.OrdinalIgnoreCase));

    /// <summary>"GB" → "United Kingdom" (else .NET's English name, else the code).</summary>
    public static string CountryName(string code)
    {
        var b = BuiltIn.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        if (b.Name is not null) return b.Name;
        try { return new RegionInfo(code).EnglishName; } catch { return code; }
    }

    /// <summary>The Windows region's country ("US" when it can't be read).</summary>
    public static string DefaultCountry()
    {
        try { var r = RegionInfo.CurrentRegion.TwoLetterISORegionName; return r.Length == 2 && r != "IV" ? r.ToUpperInvariant() : "US"; }
        catch { return "US"; }
    }

    // ───────── date helpers ─────────

    /// <summary>Easter Sunday (Gregorian; the anonymous "Meeus/Jones/Butcher" computus).</summary>
    public static DateOnly Easter(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30, i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(year, month, day);
    }

    /// <summary>The <paramref name="n"/>th <paramref name="dow"/> of a month (n = -1: the last).</summary>
    public static DateOnly Nth(int year, int month, DayOfWeek dow, int n)
    {
        if (n < 0)
        {
            var last = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
            return last.AddDays(-(((int)last.DayOfWeek - (int)dow + 7) % 7));
        }
        var first = new DateOnly(year, month, 1);
        return first.AddDays(((int)dow - (int)first.DayOfWeek + 7) % 7 + 7 * (n - 1));
    }

    /// <summary>The last <paramref name="dow"/> strictly before a date.</summary>
    public static DateOnly Before(DateOnly date, DayOfWeek dow)
    {
        var d = date.AddDays(-1);
        return d.AddDays(-(((int)d.DayOfWeek - (int)dow + 7) % 7));
    }

    /// <summary>US federal rule: Saturday → Friday before, Sunday → Monday after.</summary>
    public static DateOnly UsObserved(DateOnly d) => d.DayOfWeek switch { DayOfWeek.Saturday => d.AddDays(-1), DayOfWeek.Sunday => d.AddDays(1), _ => d };

    /// <summary>UK/Commonwealth "substitute day": a weekend holiday moves to the next weekday not already taken.</summary>
    static DateOnly Substitute(DateOnly d, ICollection<DateOnly> taken)
    {
        if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) return d;
        var x = d;
        do x = x.AddDays(1); while (x.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || taken.Contains(x));
        return x;
    }

    // ───────── the rules ─────────

    /// <summary>
    /// The holidays of a year for a country (and region), in date order. <paramref name="observances"/> adds the days
    /// that aren't days off (Valentine's Day, Mother's Day, Halloween…). Unknown countries give an empty list.
    /// </summary>
    public static List<Holiday> For(string country, int year, string? region = null, bool observances = true)
    {
        var list = new List<Holiday>();
        void Add(DateOnly d, string name, HolidayKind kind = HolidayKind.Public, string? note = null) => list.Add(new Holiday(d, name, kind, null, note));
        void Obs(DateOnly d, string name) { if (observances) list.Add(new Holiday(d, name, HolidayKind.Observance)); }
        DateOnly D(int m, int d) => new(year, m, d);
        var easter = Easter(year);
        switch (country.ToUpperInvariant())
        {
            case "US":
            {
                void Fed(DateOnly actual, string name)
                {
                    var o = UsObserved(actual);
                    if (o.Year != year) return; // 1 January on a Saturday: listed as 31 December of the year before
                    list.Add(new Holiday(o, name + (o != actual ? " (observed)" : ""), HolidayKind.Public, actual));
                }
                Fed(D(1, 1), "New Year's Day");
                // New Year's Day of next year on a Saturday is observed on 31 December of this year.
                if (D(12, 31).DayOfWeek == DayOfWeek.Friday) list.Add(new Holiday(D(12, 31), "New Year's Day (observed)", HolidayKind.Public, new DateOnly(year + 1, 1, 1)));
                Add(Nth(year, 1, DayOfWeek.Monday, 3), "Martin Luther King Jr. Day");
                if (year >= 1965 && year % 4 == 1) Add(UsInauguration(year), "Inauguration Day", HolidayKind.Regional, "Washington, D.C. area");
                Add(Nth(year, 2, DayOfWeek.Monday, 3), "Washington's Birthday (Presidents' Day)");
                Add(Nth(year, 5, DayOfWeek.Monday, -1), "Memorial Day");
                if (year >= 2021) Fed(D(6, 19), "Juneteenth");
                Fed(D(7, 4), "Independence Day");
                Add(Nth(year, 9, DayOfWeek.Monday, 1), "Labor Day");
                Add(Nth(year, 10, DayOfWeek.Monday, 2), "Columbus Day / Indigenous Peoples' Day");
                Fed(D(11, 11), "Veterans Day");
                var thanksgiving = Nth(year, 11, DayOfWeek.Thursday, 4);
                Add(thanksgiving, "Thanksgiving Day");
                Fed(D(12, 25), "Christmas Day");
                Obs(D(2, 2), "Groundhog Day");
                Obs(D(2, 14), "Valentine's Day");
                Obs(D(3, 17), "St. Patrick's Day");
                Obs(easter.AddDays(-2), "Good Friday");
                Obs(easter, "Easter Sunday");
                Obs(D(4, 22), "Earth Day");
                Obs(D(5, 5), "Cinco de Mayo");
                Obs(Nth(year, 5, DayOfWeek.Sunday, 2), "Mother's Day");
                Obs(Nth(year, 6, DayOfWeek.Sunday, 3), "Father's Day");
                Obs(D(10, 31), "Halloween");
                Obs(thanksgiving.AddDays(1), "Black Friday");
                Obs(D(12, 24), "Christmas Eve");
                Obs(D(12, 31), "New Year's Eve");
                break;
            }
            case "GB":
            {
                var r = (region ?? "ENG").ToUpperInvariant();
                var taken = new List<DateOnly>();
                void Bank(DateOnly actual, string name, string? note = null)
                {
                    var o = Substitute(actual, taken);
                    taken.Add(o);
                    list.Add(new Holiday(o, name + (o != actual ? " (substitute day)" : ""), HolidayKind.Public, actual, note));
                }
                Bank(D(1, 1), "New Year's Day");
                if (r == "SCT") Bank(D(1, 2), "2nd January");
                if (r == "NIR") Bank(D(3, 17), "St Patrick's Day");
                Add(easter.AddDays(-2), "Good Friday");
                if (r != "SCT") Add(easter.AddDays(1), "Easter Monday");
                Add(year == 2020 ? D(5, 8) : year == 1995 ? D(5, 8) : Nth(year, 5, DayOfWeek.Monday, 1), "Early May bank holiday");
                Add(year == 2022 ? D(6, 2) : year == 2012 ? D(6, 4) : year == 2002 ? D(6, 4) : Nth(year, 5, DayOfWeek.Monday, -1), "Spring bank holiday");
                if (year == 2022) Add(D(6, 3), "Platinum Jubilee bank holiday");
                if (r == "NIR") Bank(D(7, 12), "Battle of the Boyne (Orangemen's Day)");
                Add(r == "SCT" ? Nth(year, 8, DayOfWeek.Monday, 1) : Nth(year, 8, DayOfWeek.Monday, -1), "Summer bank holiday");
                if (r == "SCT") Bank(D(11, 30), "St Andrew's Day");
                // Christmas on a Sunday: Boxing Day keeps Monday and Christmas's day off is Tuesday.
                if (D(12, 26).DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) taken.Add(D(12, 26));
                Bank(D(12, 25), "Christmas Day");
                Bank(D(12, 26), "Boxing Day");
                Obs(D(2, 14), "Valentine's Day");
                Obs(easter.AddDays(-47), "Shrove Tuesday (Pancake Day)");
                Obs(easter.AddDays(-21), "Mothering Sunday");
                if (r != "NIR") Obs(D(3, 17), "St Patrick's Day");
                Obs(D(3, 1), "St David's Day");
                Obs(D(4, 23), "St George's Day");
                Obs(easter, "Easter Sunday");
                Obs(Nth(year, 6, DayOfWeek.Sunday, 3), "Father's Day");
                Obs(D(10, 31), "Halloween");
                Obs(D(11, 5), "Bonfire Night");
                Obs(Nth(year, 11, DayOfWeek.Sunday, 2), "Remembrance Sunday");
                if (r != "SCT") Obs(D(11, 30), "St Andrew's Day");
                Obs(D(12, 24), "Christmas Eve");
                Obs(D(12, 31), "New Year's Eve");
                break;
            }
            case "CA":
            {
                var taken = new List<DateOnly>();
                void Stat(DateOnly actual, string name, HolidayKind kind = HolidayKind.Public, string? note = null)
                {
                    var o = Substitute(actual, taken);
                    taken.Add(o);
                    list.Add(new Holiday(o, name + (o != actual ? " (observed)" : ""), kind, actual, note));
                }
                Stat(D(1, 1), "New Year's Day");
                Add(Nth(year, 2, DayOfWeek.Monday, 3), "Family Day", HolidayKind.Regional, "Most provinces (Louis Riel Day in Manitoba, Islander Day in PEI)");
                Add(easter.AddDays(-2), "Good Friday");
                Add(easter.AddDays(1), "Easter Monday", HolidayKind.Regional, "Federal employees and Quebec");
                Add(Before(D(5, 25), DayOfWeek.Monday), "Victoria Day");
                Add(D(6, 24), "Saint-Jean-Baptiste Day", HolidayKind.Regional, "Quebec");
                // Canada Day on a Sunday moves to Monday the 2nd (a Saturday stays a day off on the Monday too).
                Stat(D(7, 1), "Canada Day");
                Add(Nth(year, 8, DayOfWeek.Monday, 1), "Civic Holiday", HolidayKind.Regional, "Most provinces");
                Add(Nth(year, 9, DayOfWeek.Monday, 1), "Labour Day");
                if (year >= 2021) Add(D(9, 30), "National Day for Truth and Reconciliation", HolidayKind.Public, "Federal");
                Add(Nth(year, 10, DayOfWeek.Monday, 2), "Thanksgiving");
                Add(D(11, 11), "Remembrance Day", HolidayKind.Public, "Federal and most provinces");
                if (D(12, 26).DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) taken.Add(D(12, 26));
                Stat(D(12, 25), "Christmas Day");
                Stat(D(12, 26), "Boxing Day");
                Obs(D(2, 14), "Valentine's Day");
                Obs(D(3, 17), "St. Patrick's Day");
                Obs(easter, "Easter Sunday");
                Obs(Nth(year, 5, DayOfWeek.Sunday, 2), "Mother's Day");
                Obs(Nth(year, 6, DayOfWeek.Sunday, 3), "Father's Day");
                Obs(D(10, 31), "Halloween");
                Obs(D(12, 24), "Christmas Eve");
                Obs(D(12, 31), "New Year's Eve");
                break;
            }
            case "AU":
            {
                var taken = new List<DateOnly>();
                void Nat(DateOnly actual, string name)
                {
                    var o = Substitute(actual, taken);
                    taken.Add(o);
                    list.Add(new Holiday(o, name + (o != actual ? " (additional day)" : ""), HolidayKind.Public, actual));
                }
                Nat(D(1, 1), "New Year's Day");
                Nat(D(1, 26), "Australia Day");
                Add(easter.AddDays(-2), "Good Friday");
                Add(easter.AddDays(-1), "Easter Saturday", HolidayKind.Regional, "Most states");
                Add(easter.AddDays(1), "Easter Monday");
                Add(D(4, 25), "Anzac Day");
                Add(Nth(year, 6, DayOfWeek.Monday, 2), year >= 2023 ? "King's Birthday" : "Queen's Birthday", HolidayKind.Regional, "Most states (QLD and WA differ)");
                if (D(12, 26).DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) taken.Add(D(12, 26));
                Nat(D(12, 25), "Christmas Day");
                Nat(D(12, 26), "Boxing Day");
                Obs(D(2, 14), "Valentine's Day");
                Obs(easter, "Easter Sunday");
                Obs(Nth(year, 5, DayOfWeek.Sunday, 2), "Mother's Day");
                Obs(Nth(year, 9, DayOfWeek.Sunday, 1), "Father's Day");
                Obs(D(10, 31), "Halloween");
                Obs(D(12, 24), "Christmas Eve");
                Obs(D(12, 31), "New Year's Eve");
                break;
            }
            case "DE":
                Add(D(1, 1), "New Year's Day (Neujahr)");
                Add(D(1, 6), "Epiphany (Heilige Drei Könige)", HolidayKind.Regional, "BW, BY, ST");
                Add(D(3, 8), "International Women's Day (Frauentag)", HolidayKind.Regional, "BE, MV");
                Add(easter.AddDays(-2), "Good Friday (Karfreitag)");
                Add(easter.AddDays(1), "Easter Monday (Ostermontag)");
                Add(D(5, 1), "Labour Day (Tag der Arbeit)");
                Add(easter.AddDays(39), "Ascension Day (Christi Himmelfahrt)");
                Add(easter.AddDays(50), "Whit Monday (Pfingstmontag)");
                Add(easter.AddDays(60), "Corpus Christi (Fronleichnam)", HolidayKind.Regional, "BW, BY, HE, NW, RP, SL");
                Add(D(8, 15), "Assumption Day (Mariä Himmelfahrt)", HolidayKind.Regional, "SL, parts of BY");
                Add(D(9, 20), "World Children's Day (Weltkindertag)", HolidayKind.Regional, "TH");
                Add(D(10, 3), "German Unity Day (Tag der Deutschen Einheit)");
                Add(D(10, 31), "Reformation Day (Reformationstag)", HolidayKind.Regional, "BB, HB, HH, MV, NI, SN, ST, SH, TH");
                Add(D(11, 1), "All Saints' Day (Allerheiligen)", HolidayKind.Regional, "BW, BY, NW, RP, SL");
                Add(Before(D(11, 23), DayOfWeek.Wednesday), "Repentance and Prayer Day (Buß- und Bettag)", HolidayKind.Regional, "SN");
                Add(D(12, 25), "Christmas Day (1. Weihnachtstag)");
                Add(D(12, 26), "St Stephen's Day (2. Weihnachtstag)");
                Obs(D(2, 14), "Valentine's Day");
                Obs(easter.AddDays(-48), "Rose Monday (Rosenmontag)");
                Obs(easter, "Easter Sunday (Ostersonntag)");
                Obs(Nth(year, 5, DayOfWeek.Sunday, 2), "Mother's Day (Muttertag)");
                Obs(D(11, 11), "St Martin's Day (Martinstag)");
                Obs(D(12, 24), "Christmas Eve (Heiligabend)");
                Obs(D(12, 31), "New Year's Eve (Silvester)");
                break;
            case "FR":
            {
                Add(D(1, 1), "New Year's Day (Jour de l'an)");
                Add(easter.AddDays(1), "Easter Monday (Lundi de Pâques)");
                Add(D(5, 1), "Labour Day (Fête du Travail)");
                Add(D(5, 8), "Victory in Europe Day (Victoire 1945)");
                Add(easter.AddDays(39), "Ascension Day (Ascension)");
                Add(easter.AddDays(50), "Whit Monday (Lundi de Pentecôte)");
                Add(D(7, 14), "Bastille Day (Fête nationale)");
                Add(D(8, 15), "Assumption Day (Assomption)");
                Add(D(11, 1), "All Saints' Day (Toussaint)");
                Add(D(11, 11), "Armistice Day (Armistice 1918)");
                Add(D(12, 25), "Christmas Day (Noël)");
                Add(easter.AddDays(-2), "Good Friday (Vendredi saint)", HolidayKind.Regional, "Alsace-Moselle");
                Add(D(12, 26), "St Stephen's Day (Saint-Étienne)", HolidayKind.Regional, "Alsace-Moselle");
                // Fête des mères: the last Sunday of May, or the first of June when that's Pentecost.
                var mothers = Nth(year, 5, DayOfWeek.Sunday, -1);
                if (mothers == easter.AddDays(49)) mothers = mothers.AddDays(7);
                Obs(D(1, 6), "Epiphany (Épiphanie)");
                Obs(D(2, 2), "Candlemas (Chandeleur)");
                Obs(D(2, 14), "Valentine's Day (Saint-Valentin)");
                Obs(easter, "Easter Sunday (Pâques)");
                Obs(mothers, "Mother's Day (Fête des mères)");
                Obs(Nth(year, 6, DayOfWeek.Sunday, 3), "Father's Day (Fête des pères)");
                Obs(D(6, 21), "Music Day (Fête de la musique)");
                Obs(D(12, 31), "New Year's Eve (Saint-Sylvestre)");
                break;
            }
            case "ES":
                Add(D(1, 1), "New Year's Day (Año Nuevo)");
                Add(D(1, 6), "Epiphany (Día de Reyes)");
                Add(easter.AddDays(-3), "Maundy Thursday (Jueves Santo)", HolidayKind.Regional, "All regions except Catalonia and Valencia");
                Add(easter.AddDays(-2), "Good Friday (Viernes Santo)");
                Add(easter.AddDays(1), "Easter Monday (Lunes de Pascua)", HolidayKind.Regional, "Catalonia, Valencia, Balearics, Basque Country, Navarre, La Rioja");
                Add(D(5, 1), "Labour Day (Fiesta del Trabajo)");
                Add(D(8, 15), "Assumption Day (Asunción)");
                Add(D(10, 12), "National Day (Fiesta Nacional de España)");
                Add(D(11, 1), "All Saints' Day (Todos los Santos)");
                Add(D(12, 6), "Constitution Day (Día de la Constitución)");
                Add(D(12, 8), "Immaculate Conception (Inmaculada Concepción)");
                Add(D(12, 25), "Christmas Day (Navidad)");
                Obs(D(2, 14), "Valentine's Day (San Valentín)");
                Obs(D(3, 19), "Father's Day (Día del Padre)");
                Obs(easter, "Easter Sunday (Domingo de Resurrección)");
                Obs(Nth(year, 5, DayOfWeek.Sunday, 1), "Mother's Day (Día de la Madre)");
                Obs(D(12, 24), "Christmas Eve (Nochebuena)");
                Obs(D(12, 28), "Holy Innocents' Day (Día de los Inocentes)");
                Obs(D(12, 31), "New Year's Eve (Nochevieja)");
                break;
            case "MX":
                Add(D(1, 1), "New Year's Day (Año Nuevo)");
                Add(Nth(year, 2, DayOfWeek.Monday, 1), "Constitution Day (Día de la Constitución)");
                Add(Nth(year, 3, DayOfWeek.Monday, 3), "Benito Juárez's Birthday");
                Add(D(5, 1), "Labour Day (Día del Trabajo)");
                Add(D(9, 16), "Independence Day (Día de la Independencia)");
                if (year >= 2024 && (year - 2024) % 6 == 0) Add(D(10, 1), "Presidential Inauguration (Transmisión del Poder Ejecutivo)");
                Add(Nth(year, 11, DayOfWeek.Monday, 3), "Revolution Day (Día de la Revolución)");
                Add(D(12, 25), "Christmas Day (Navidad)");
                Obs(D(1, 6), "Epiphany (Día de Reyes)");
                Obs(D(2, 14), "Valentine's Day (Día del Amor y la Amistad)");
                Obs(easter.AddDays(-3), "Maundy Thursday (Jueves Santo)");
                Obs(easter.AddDays(-2), "Good Friday (Viernes Santo)");
                Obs(D(4, 30), "Children's Day (Día del Niño)");
                Obs(D(5, 5), "Battle of Puebla (Cinco de Mayo)");
                Obs(D(5, 10), "Mother's Day (Día de las Madres)");
                Obs(Nth(year, 6, DayOfWeek.Sunday, 3), "Father's Day (Día del Padre)");
                Obs(D(11, 1), "All Saints' Day (Día de Todos los Santos)");
                Obs(D(11, 2), "Day of the Dead (Día de Muertos)");
                Obs(D(12, 12), "Day of the Virgin of Guadalupe");
                Obs(D(12, 24), "Christmas Eve (Nochebuena)");
                Obs(D(12, 31), "New Year's Eve (Nochevieja)");
                break;
            case "IN":
                // The three national holidays and the fixed gazetted ones. Festivals on the Hindu, Islamic and other
                // lunar calendars (Diwali, Holi, Eid…) are announced each year and aren't computed here.
                Add(D(1, 26), "Republic Day");
                Add(D(8, 15), "Independence Day");
                Add(D(10, 2), "Gandhi Jayanti");
                Add(easter.AddDays(-2), "Good Friday");
                Add(D(12, 25), "Christmas Day");
                Add(D(4, 14), "Ambedkar Jayanti", HolidayKind.Regional, "Most states");
                Add(D(5, 1), "Labour Day (Maharashtra Day)", HolidayKind.Regional, "Some states");
                Obs(D(1, 1), "New Year's Day");
                Obs(D(1, 12), "National Youth Day");
                Obs(D(2, 14), "Valentine's Day");
                Obs(Nth(year, 5, DayOfWeek.Sunday, 2), "Mother's Day");
                Obs(D(11, 14), "Children's Day");
                Obs(D(12, 31), "New Year's Eve");
                break;
        }
        return list.OrderBy(h => h.Date).ThenBy(h => h.Kind).ToList();
    }

    /// <summary>20 January, or 21 January when the 20th is a Sunday.</summary>
    static DateOnly UsInauguration(int year)
    {
        var d = new DateOnly(year, 1, 20);
        return d.DayOfWeek == DayOfWeek.Sunday ? d.AddDays(1) : d;
    }

    /// <summary>Every holiday from <paramref name="from"/> up to (not including) <paramref name="to"/>.</summary>
    public static List<Holiday> Between(string country, DateOnly from, DateOnly to, string? region = null, bool observances = true)
    {
        var list = new List<Holiday>();
        for (int y = from.Year; y <= to.Year; y++)
            list.AddRange(For(country, y, region, observances).Where(h => h.Date >= from && h.Date < to));
        return list;
    }
}

/// <summary>
/// Nager.Date (date.nager.at, free, no key): public holidays for about 120 countries, for the ones without built-in
/// rules. One request per country and year; the answers are cached by the app.
/// </summary>
public static class NagerDate
{
    public static string Url(string country, int year) => $"https://date.nager.at/api/v3/PublicHolidays/{year}/{country.ToUpperInvariant()}";
    public const string CountriesUrl = "https://date.nager.at/api/v3/AvailableCountries";

    /// <summary>Reads a PublicHolidays answer. Holidays limited to some counties are marked regional.</summary>
    public static List<Holiday> Parse(string json)
    {
        var list = new List<Holiday>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var h in doc.RootElement.EnumerateArray())
        {
            if (!h.TryGetProperty("date", out var dEl) || !DateOnly.TryParseExact(dEl.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            string name = h.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            string local = h.TryGetProperty("localName", out var l) ? l.GetString() ?? "" : "";
            if (local.Length > 0 && !local.Equals(name, StringComparison.OrdinalIgnoreCase)) name = name.Length > 0 ? $"{name} ({local})" : local;
            bool global = !h.TryGetProperty("global", out var g) || g.ValueKind != JsonValueKind.False;
            string? note = null;
            if (!global && h.TryGetProperty("counties", out var c) && c.ValueKind == JsonValueKind.Array)
                note = string.Join(", ", c.EnumerateArray().Select(x => x.GetString()).Where(x => x is not null).Take(12));
            bool publicDay = !h.TryGetProperty("types", out var t) || t.ValueKind != JsonValueKind.Array || t.EnumerateArray().Any(x => x.GetString() is "Public" or "Bank");
            var kind = !publicDay ? HolidayKind.Observance : global ? HolidayKind.Public : HolidayKind.Regional;
            list.Add(new Holiday(date, name, kind, null, note));
        }
        return list;
    }

    /// <summary>Reads the AvailableCountries answer: (code, name) pairs.</summary>
    public static List<(string Code, string Name)> ParseCountries(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<(string, string)>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var c in doc.RootElement.EnumerateArray())
            if (c.TryGetProperty("countryCode", out var code) && c.TryGetProperty("name", out var name))
                list.Add((code.GetString() ?? "", name.GetString() ?? ""));
        return list;
    }
}
