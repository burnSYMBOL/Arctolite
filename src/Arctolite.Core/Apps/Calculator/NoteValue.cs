using System.Globalization;
using System.Text;

namespace Arctolite.Core.Apps.Calculator;

/// <summary>Something in a notepad line that has no answer, said so that anyone understands it.</summary>
public sealed class NoteException(string message) : Exception(message);

public enum NoteKind { Number, Percent, Date, Clock }
/// <summary>How an answer is written: plain, in another number base, or a time as "5 h 30 min".</summary>
public enum NoteForm { Plain, Hex, Binary, Octal, Fraction, Scientific, Span }
/// <summary>A unit and its power: m² is (m, 2), "per hour" is (h, −1).</summary>
public readonly record struct NoteTerm(NoteUnit Unit, int Exp);

/// <summary>An answer: a number with or without units or money, a percentage (10 for 10%), a day or a time of day.</summary>
public sealed record NoteValue(NoteKind Kind, CalcValue N, NoteTerm[] Units, DateTime Date = default, bool HasTime = false, NoteForm Form = NoteForm.Plain, int? Places = null)
{
    public static readonly NoteTerm[] None = [];
    public static NoteValue Number(CalcValue n) => new(NoteKind.Number, n, None);
    public static NoteValue Percent(CalcValue n) => new(NoteKind.Percent, n, None);
    public static NoteValue Of(CalcValue n, NoteUnit u) => new(NoteKind.Number, n, [new(u, 1)]);
    public static NoteValue Day(DateTime d, bool time = false) => new(NoteKind.Date, 0, None, d, time);
    public static NoteValue Clock(DateTime d) => new(NoteKind.Clock, 0, None, d, true);
    public bool IsPlain => Kind == NoteKind.Number && Units.Length == 0;
    public bool IsDay => Kind is NoteKind.Date or NoteKind.Clock;
    /// <summary>The number alone (10% is 0.1), for the calculator and for copying.</summary>
    public CalcValue Bare => Kind == NoteKind.Percent ? N / 100 : N;
}

/// <summary>Arithmetic with units, money, percentages and days.</summary>
public sealed class NoteOps(CurrencyRates? rates)
{
    // ───────── units ─────────

    static Dims DimsOf(NoteTerm[] t) { Dims d = default; foreach (var x in t) d += x.Unit.Dims * x.Exp; return d; }
    CalcValue Factor(NoteUnit u)
    {
        if (!u.IsCurrency) return CalcValue.Exact(u.Factor);
        if (rates is null) throw new NoteException("Exchange rates are needed for this");
        return rates.Rates.TryGetValue(u.Id, out var r) ? CalcValue.One / CalcValue.Exact(r) : throw new NoteException("There is no exchange rate for " + u.Id);
    }
    static CalcValue Pow(CalcValue v, int n) { var r = CalcValue.One; for (int i = 0; i < n; i++) r *= v; return r; }
    /// <summary>How many of <paramref name="to"/> one of <paramref name="from"/> is; units in both cancel first, so no rates are needed for them.</summary>
    CalcValue Scaled(CalcValue v, IEnumerable<NoteTerm> from, IEnumerable<NoteTerm> to)
    {
        var all = new Dictionary<NoteUnit, int>(); foreach (var t in from) all[t.Unit] = all.GetValueOrDefault(t.Unit) + t.Exp; foreach (var t in to) all[t.Unit] = all.GetValueOrDefault(t.Unit) - t.Exp;
        CalcValue up = CalcValue.One, down = CalcValue.One; bool any = false;
        foreach (var (u, e) in all) { if (e == 0) continue; any = true; if (e > 0) up *= Pow(Factor(u), e); else down *= Pow(Factor(u), -e); }
        return any ? UnitsPlus.Tidy(v * up / down) : v;
    }
    /// <summary>The same amount in other units; <see cref="NoteException"/> when they measure different things.</summary>
    public NoteValue Convert(NoteValue v, NoteTerm[] to, bool difference = false)
    {
        if (v.IsDay || v.Kind == NoteKind.Percent) throw new NoteException($"{(v.IsDay ? "A date" : "A percentage")} can't become {NoteFormat.UnitText(to)}");
        if (v.Units.Length == 0) return v with { Units = to, Form = NoteForm.Plain };
        if (!difference && v.Units is [{ Exp: 1, Unit: { Category: "temperature" } a }] && to is [{ Exp: 1, Unit: { Category: "temperature" } b }]) return v with { Form = NoteForm.Plain, Units = to, N = Units.Convert(v.N, new(a.Id, "", "", a.Factor, a.Offset), new(b.Id, "", "", b.Factor, b.Offset)) };
        Dims from = DimsOf(v.Units), want = DimsOf(to);
        if (from == want) return v with { N = Scaled(v.N, v.Units, to), Units = to, Form = NoteForm.Plain };
        // Miles per gallon and liters per 100 km are each other upside down.
        if (from == want * -1 && !from.None) return v with { N = CalcValue.One / Scaled(v.N, v.Units, to.Select(t => t with { Exp = -t.Exp })), Units = to, Form = NoteForm.Plain };
        throw new NoteException($"{NoteFormat.UnitText(v.Units)} can't become {NoteFormat.UnitText(to)}");
    }

    static NoteTerm[] Expand(NoteTerm[] t, ref CalcValue n)
    {
        if (t.All(x => x.Unit.Parts is null)) return t; var l = new List<NoteTerm>();
        foreach (var x in t) if (x.Unit.Parts is { } p) { if (x.Unit.PartsScale != 1) { var s = Pow(x.Unit.PartsScale, Math.Abs(x.Exp)); n = x.Exp > 0 ? n * s : n / s; } l.AddRange(p.Select(q => new NoteTerm(q.Unit, q.Exp * x.Exp))); } else l.Add(x);
        return [.. l];
    }
    static NoteTerm[] Flip(NoteTerm[] t) => [.. t.Select(x => x with { Exp = -x.Exp })];
    /// <summary>Units multiplied together: the same kind merges (m × ft), what cancels goes, and "m · m" becomes "m²" where there is a name for it.</summary>
    NoteTerm[] Merge(ref CalcValue n, NoteTerm[] a, NoteTerm[] b)
    {
        if (a.Length == 0) return Compress(ref n, b); if (b.Length == 0) return Compress(ref n, a);
        var l = new List<NoteTerm>();
        // Whole units first: € per kWh × kWh needs nothing taken apart.
        void Join(IEnumerable<NoteTerm> more, ref CalcValue v)
        {
            foreach (var t in more)
            {
                int at = l.FindIndex(x => x.Unit == t.Unit); if (at < 0) at = l.FindIndex(x => x.Unit.Dims == t.Unit.Dims && x.Unit.Category == t.Unit.Category);
                if (at < 0) { l.Add(t); continue; }
                if (l[at].Unit != t.Unit) v = Scaled(v, [t], [new(l[at].Unit, t.Exp)]);
                var e = l[at].Exp + t.Exp; if (e == 0) l.RemoveAt(at); else l[at] = l[at] with { Exp = e };
            }
        }
        Join(a, ref n); Join(b, ref n);
        if (l.Any(x => x.Unit.Parts is not null) && (l.Count > 1 || Math.Abs(l[0].Exp) > 1)) { var x = Expand([.. l], ref n); l.Clear(); Join(x, ref n); }
        return Compress(ref n, [.. l]);
    }
    static readonly string[] ToBase = ["energy", "power", "pressure", "volume", "force"];
    NoteTerm[] Compress(ref CalcValue n, NoteTerm[] t)
    {
        if (t.Length == 0 || t is [{ Exp: 1 }]) return t; var money = t.Where(x => x.Unit.IsCurrency).ToArray(); var rest = t.Where(x => !x.Unit.IsCurrency).ToArray();
        if (rest.Length > 0 && DimsOf(rest).None) { n = Scaled(n, rest, []); return money; }
        if (money.Length > 0) return t; var d = DimsOf(t); NoteUnit? best = null;
        foreach (var u in NoteUnits.Every) { if (u.Dims != d) continue; var r = Scaled(1, t, [new(u, 1)]).ToDouble(); if (Math.Abs(r - 1) > 1e-12) continue; if (best is null || u.Parts is { } p && p.All(q => t.Any(x => x.Unit == q.Unit))) best = u; }
        if (best is not null) return [new(best, 1)];
        if (NoteUnits.Every.FirstOrDefault(u => u.Dims == d && ToBase.Contains(u.Category)) is { } basis) { NoteTerm[] to = [new(basis, 1)]; n = Scaled(n, t, to); return to; }
        return t;
    }

    // ───────── + − × ÷ ─────────

    public NoteValue Add(NoteValue a, NoteValue b, bool minus = false)
    {
        if (a.IsDay || b.IsDay) return AddDays(a, b, minus);
        if (b.Kind == NoteKind.Percent)
        {
            if (a.Kind == NoteKind.Percent) return a with { N = minus ? a.N - b.N : a.N + b.N };
            var part = a.N * b.N / 100; return a with { N = minus ? a.N - part : a.N + part }; // 200 + 10% = 220
        }
        if (a.Kind == NoteKind.Percent) a = NoteValue.Number(a.Bare);
        if (a.Units.Length == 0 && b.Units.Length > 0) a = a with { Units = b.Units, Form = b.Form }; else if (b.Units.Length == 0) b = b with { Units = a.Units };
        b = SameKind(b, a); bool span = a.Form == NoteForm.Span || b.Form == NoteForm.Span;
        return new(NoteKind.Number, minus ? a.N - b.N : a.N + b.N, a.Units, Form: span ? NoteForm.Span : NoteForm.Plain, Places: a.Places);
    }
    NoteValue SameKind(NoteValue b, NoteValue a)
    {
        if (DimsOf(a.Units) != DimsOf(b.Units)) throw new NoteException(a.Units.Length == 0 || b.Units.Length == 0 ? $"{NoteFormat.UnitText(a.Units.Length == 0 ? b.Units : a.Units)} doesn't go with a plain number" : $"{NoteFormat.UnitText(a.Units)} and {NoteFormat.UnitText(b.Units)} don't go together");
        var f = b.Form; return Convert(b, a.Units, true) with { Form = f == NoteForm.Span ? f : NoteForm.Plain };
    }
    static NoteUnit T(string id) => NoteUnits.Get("time", id);
    NoteValue AddDays(NoteValue a, NoteValue b, bool minus)
    {
        if (a.IsDay && b.IsDay)
        {
            if (!minus) throw new NoteException("Two dates can't be added");
            return Between(b, a);
        }
        if (!a.IsDay) { if (minus) throw new NoteException("A date can't be taken away from that"); (a, b) = (b, a); }
        if (b.Kind == NoteKind.Percent) throw new NoteException("A percentage doesn't go with a date");
        if (b.Units.Length == 0) b = b with { Units = [new(T("d"), 1)] }; // today + 3
        if (b.Units is not [{ Exp: 1, Unit: { Category: "time" } u }]) throw new NoteException($"{NoteFormat.UnitText(b.Units)} doesn't go with a date");
        var n = minus ? b.N.Negate() : b.N;
        try
        {
            if (u.Id is "mo" or "yr" && (u.Id == "yr" ? n * 12 : n) is { IsInteger: true } months) return a with { Date = a.Date.AddMonths((int)months.ToDouble()) };
            double secs = Scaled(n, b.Units, [new(T("s"), 1)]).ToDouble(); var d = a.Date.AddTicks((long)Math.Round(secs * 1e7)); bool time = a.HasTime || d.TimeOfDay != TimeSpan.Zero;
            return a with { Date = d, HasTime = time };
        }
        catch (ArgumentOutOfRangeException) { throw new NoteException("That date is too far away"); }
        catch (OverflowException) { throw new NoteException("That date is too far away"); }
    }
    /// <summary>The time from one day (or time of day) to another: days between dates, hours and minutes when a time is involved.</summary>
    public static NoteValue Between(NoteValue from, NoteValue to)
    {
        if (!from.HasTime && !to.HasTime) return NoteValue.Of((to.Date.Date - from.Date.Date).Days, T("d"));
        var s = to.Date - from.Date; return new(NoteKind.Number, UnitsPlus.Tidy(CalcValue.Exact(s.Ticks) / 36000000000m), [new(T("h"), 1)], Form: NoteForm.Span);
    }
    /// <summary>Days, weeks, months… from one date to another; months and years by the calendar.</summary>
    public NoteValue BetweenIn(NoteValue from, NoteValue to, NoteUnit unit)
    {
        if (unit.Id is not ("mo" or "yr")) return Convert(Between(from, to), [new(unit, 1)]) with { Form = NoteForm.Plain };
        var (a, b) = (from.Date, to.Date); bool back = b < a; if (back) (a, b) = (b, a);
        int m = (b.Year - a.Year) * 12 + b.Month - a.Month; if (a.AddMonths(m) > b) m--; var at = a.AddMonths(m); var next = a.AddMonths(m + 1);
        CalcValue n = CalcValue.Exact(m) + CalcValue.Exact((b - at).Ticks) / CalcValue.Exact((next - at).Ticks); if (unit.Id == "yr") n /= 12; return NoteValue.Of(back ? n.Negate() : n, unit);
    }
    /// <summary>Mondays to Fridays from one date to another, the last day not counted (as with plain days).</summary>
    public static NoteValue Workdays(NoteValue from, NoteValue to)
    {
        var (a, b) = (from.Date.Date, to.Date.Date); bool back = b < a; if (back) (a, b) = (b, a); int days = (b - a).Days, n = days / 7 * 5;
        for (var d = a.AddDays(days / 7 * 7); d < b; d = d.AddDays(1)) if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) n++;
        return NoteValue.Of(back ? -n : n, T("d"));
    }

    public NoteValue Multiply(NoteValue a, NoteValue b)
    {
        NoDays(a, b); if (a.Kind == NoteKind.Percent && b.Kind == NoteKind.Percent) return NoteValue.Percent(a.N * b.N / 100);
        var n = a.Bare * b.Bare; var u = Merge(ref n, a.Units, b.Units); return new(NoteKind.Number, n, u, Form: Keeps(a, b, u), Places: a.Places ?? b.Places);
    }
    public NoteValue Divide(NoteValue a, NoteValue b)
    {
        NoDays(a, b); if (b.N.IsZero) throw new NoteException("Can't divide by zero");
        if (a.Kind == NoteKind.Percent && b.IsPlain) return a with { N = a.N / b.N };
        var n = a.Bare / b.Bare; var u = Merge(ref n, a.Units, Flip(b.Units)); return new(NoteKind.Number, n, u, Form: Keeps(a, b, u), Places: a.Places);
    }
    static NoteForm Keeps(NoteValue a, NoteValue b, NoteTerm[] u) => u.Length == 1 && (a.Form == NoteForm.Span || b.Form == NoteForm.Span) && u[0] is { Exp: 1, Unit.Category: "time" } ? NoteForm.Span : NoteForm.Plain;
    static void NoDays(NoteValue a, NoteValue b) { if (a.IsDay || b.IsDay) throw new NoteException("Dates can only be added to and taken away from"); }
    public NoteValue Mod(NoteValue a, NoteValue b)
    {
        NoDays(a, b); if (b.N.IsZero) throw new NoteException("Can't divide by zero"); if (b.Units.Length > 0) b = SameKind(b, a);
        var x = a.Bare; var y = b.Bare; if (x.ToDecimal() is { } p && y.ToDecimal() is { } q) { var r = p % q; if (r != 0 && r < 0 != q < 0) r += q; return a with { Kind = NoteKind.Number, N = r }; }
        return a with { Kind = NoteKind.Number, N = CalcValue.Approx(x.ToDouble() - y.ToDouble() * Math.Floor(x.ToDouble() / y.ToDouble())) };
    }
    public NoteValue Power(NoteValue a, NoteValue b)
    {
        NoDays(a, b); if (b.Units.Length > 0) throw new NoteException("A power has to be a plain number"); if (a.Units.Length == 0) return NoteValue.Number(CalcMath.Pow(a.Bare, b.Bare));
        if (!b.N.IsInteger || Math.Abs(b.N.ToDouble()) is > 9 or 0) throw new NoteException("Units can only have small whole powers"); int e = (int)b.N.ToDouble(); var n = CalcMath.Pow(a.N, b.N); var u = Merge(ref n, Expand([.. a.Units.Select(t => t with { Exp = t.Exp * e })], ref n), []); return new(NoteKind.Number, n, u);
    }
    /// <summary>Which of two is more (for min and max), after bringing them to the same units.</summary>
    public int Compare(NoteValue a, NoteValue b) { if (a.IsDay && b.IsDay) return a.Date.CompareTo(b.Date); if (a.IsDay || b.IsDay) throw new NoteException("Dates and numbers can't be compared"); if (a.Units.Length + b.Units.Length > 0) b = SameKind(b, a); return a.Bare.ToDouble().CompareTo(b.Bare.ToDouble()); }
}

/// <summary>Answers as text.</summary>
public static class NoteFormat
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string Sup(int e) => string.Concat(Math.Abs(e).ToString(Inv).Select(c => "⁰¹²³⁴⁵⁶⁷⁸⁹"[c - '0']));
    public static string UnitText(NoteTerm[] t)
    {
        if (t.Length == 0) return "a plain number"; string One(NoteTerm x) => x.Unit.Symbol + (Math.Abs(x.Exp) > 1 ? Sup(x.Exp) : ""); var up = t.Where(x => x.Exp > 0).ToList(); var down = t.Where(x => x.Exp < 0).ToList();
        return (up.Count == 0 ? "1" : string.Join("·", up.Select(One))) + string.Concat(down.Select(x => "/" + One(x)));
    }

    /// <param name="places">Decimals for every plain answer (null: as many as it has, up to <paramref name="digits"/> digits).</param>
    public static string Text(NoteValue v, int? places = null, bool grouping = true, int digits = 12)
    {
        places = v.Places ?? places;
        switch (v.Kind)
        {
            case NoteKind.Date: return v.Date.ToString(v.HasTime ? "ddd d MMM yyyy, HH:mm" : "ddd d MMM yyyy", CultureInfo.CurrentCulture);
            case NoteKind.Clock: return v.Date.ToString("HH:mm" + (v.Date.Second != 0 ? ":ss" : ""), Inv);
            case NoteKind.Percent: return Num(v.N, places, grouping, digits) + "%";
        }
        if (v.Form == NoteForm.Span && v.Units is [{ Exp: 1, Unit.Category: "time" } t]) return Span(v.N * CalcValue.Exact(t.Unit.Factor));
        var n = v.Form switch { NoteForm.Hex => Base(v.N, 16, "0x"), NoteForm.Binary => Base(v.N, 2, "0b"), NoteForm.Octal => Base(v.N, 8, "0o"), NoteForm.Fraction => Fraction(v.N), NoteForm.Scientific => CalcFormat.Scientific(v.N.ToDouble()), _ => null };
        if (v.Units.Length == 0) return n ?? Num(v.N, places, grouping, digits);
        if (v.Units.FirstOrDefault(x => x is { Exp: 1, Unit.IsCurrency: true }) is { Unit: { } money })
        {
            var rest = v.Units.Where(x => x.Unit != money).ToArray(); n ??= Num(v.N, places ?? (money.Id is "JPY" or "KRW" or "VND" or "HUF" or "CLP" or "ISK" or "IDR" && v.N.Abs().ToDouble() >= 100 ? 0 : SmallMoney(v.N) ? null : 2), grouping, digits, places is null);
            var per = rest.Length == 0 ? "" : UnitText(rest) is var u && u.StartsWith("1/") ? u[1..] : "·" + u;
            return (NoteUnits.Sign(money.Id) is { } sign ? n.StartsWith('-') ? "-" + sign + n[1..] : sign + n : n + " " + money.Symbol) + per;
        }
        if (places > 0 && v.Units is [{ Exp: 1, Unit.Category: "time" }] && v.N.IsInteger && v.Places is null) places = 0; // whole days stay whole
        n ??= Num(v.N, places, grouping, digits); return v.Units is [{ Exp: 1, Unit: { Category: "angle", Id: "deg" or "arcmin" or "arcsec" } a }] ? n + a.Symbol : n + " " + UnitText(v.Units);
    }
    /// <summary>A price of a fraction of a cent keeps its digits.</summary>
    static bool SmallMoney(CalcValue n) => !n.IsZero && n.Abs().ToDouble() < 0.01;
    static string Num(CalcValue v, int? places, bool grouping, int digits, bool full = false)
    {
        if (places is not { } p || v.ToDecimal() is not { } d || Math.Abs(d) >= 1e15m) return CalcFormat.Format(v, digits, grouping);
        d = Math.Round(d, Math.Clamp(p, 0, 15), MidpointRounding.AwayFromZero); if (d == 0) d = 0m; return d.ToString((grouping ? "#,0" : "0") + (p > 0 ? "." + new string('0', Math.Min(p, 15)) : ""), Inv);
    }
    static string Base(CalcValue v, int b, string prefix)
    {
        if (!v.IsInteger || v.ToDecimal() is not { } d || Math.Abs(d) > long.MaxValue) throw new NoteException("Only whole numbers can be shown that way");
        var s = System.Convert.ToString((long)Math.Abs(d), b).ToUpperInvariant(); if (b == 2) { var g = new StringBuilder(); s = s.PadLeft((s.Length + 3) / 4 * 4, '0'); for (int i = 0; i < s.Length; i += 4) g.Append(i > 0 ? " " : "").Append(s, i, 4); s = g.ToString(); }
        return (d < 0 ? "-" : "") + prefix + s;
    }
    /// <summary>"3 1/8"; a number that isn't close to a simple fraction stays as it is.</summary>
    static string Fraction(CalcValue v)
    {
        double x = Math.Abs(v.ToDouble()), whole = Math.Floor(x), f = x - whole; if (f < 1e-12) return CalcFormat.Format(v);
        long h0 = 0, h1 = 1, k0 = 1, k1 = 0; double r = f; for (int i = 0; i < 24; i++) { long a = (long)Math.Floor(r); (h0, h1) = (h1, a * h1 + h0); (k0, k1) = (k1, a * k1 + k0); if (k1 > 100000) return CalcFormat.Format(v); if (Math.Abs((double)h1 / k1 - f) < 1e-11) break; r = 1 / (r - a); }
        return (v.IsNegative ? "-" : "") + (whole > 0 ? whole.ToString("0", Inv) + " " : "") + h1 + "/" + k1;
    }
    /// <summary>Seconds as "2 d 3 h 15 min".</summary>
    public static string Span(CalcValue seconds)
    {
        var s = Math.Round(Math.Abs(seconds.ToDouble())); if (s > 1e13) return CalcFormat.Format(seconds) + " s"; long t = (long)s; var l = new List<string>(); void Put(long n, string u) { if (n > 0) l.Add(n.ToString("#,0", Inv) + " " + u); }
        Put(t / 86400, "d"); Put(t % 86400 / 3600, "h"); Put(t % 3600 / 60, "min"); Put(t % 60, "s"); return l.Count == 0 ? "0 min" : (seconds.IsNegative ? "-" : "") + string.Join(" ", l);
    }
}
