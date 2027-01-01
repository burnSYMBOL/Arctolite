namespace Arctolite.Core.Apps.Calculator;

/// <summary>The everyday calculations: a bill shared with a tip, percentages, tax, a loan, savings, the days between two dates.</summary>
public static class CalcTools
{
    public sealed record Bill(decimal Tip, decimal Total, decimal Each, decimal TipEach);
    /// <summary>A bill with a tip, shared. Rounded up to whole money per person when asked.</summary>
    public static Bill Split(decimal bill, decimal tipPercent, int people, bool roundUp = false)
    {
        people = Math.Max(1, people); decimal tip = Cents(bill * tipPercent / 100), total = bill + tip, each = roundUp ? Math.Ceiling(total / people) : Math.Ceiling(total / people * 100) / 100;
        if (roundUp) { total = each * people; tip = total - bill; } return new(tip, total, each, Cents(tip / people));
    }
    static decimal Cents(decimal d) => Math.Round(d, 2, MidpointRounding.AwayFromZero);

    /// <summary>What was added to or taken off <paramref name="from"/> to get <paramref name="to"/>, in percent; null from nothing.</summary>
    public static decimal? Change(decimal from, decimal to) => from == 0 ? null : (to - from) / Math.Abs(from) * 100;
    public static (decimal Tax, decimal Gross) AddTax(decimal net, decimal rate) { var t = Cents(net * rate / 100); return (t, net + t); }
    /// <summary>A price that has its tax in it, without.</summary>
    public static (decimal Tax, decimal Net) TakeTax(decimal gross, decimal rate) { var net = Cents(gross / (1 + rate / 100)); return (gross - net, net); }

    public sealed record Loan(decimal Monthly, decimal Paid, decimal Interest, IReadOnlyList<LoanYear> Years);
    public sealed record LoanYear(int Year, decimal Interest, decimal Repaid, decimal Left);
    /// <summary>A loan paid back in equal months, and how it goes down year by year.</summary>
    public static Loan? Repay(decimal amount, decimal yearlyPercent, int months, decimal extra = 0)
    {
        if (amount <= 0 || months is < 1 or > 1200 || yearlyPercent is < 0 or > 1000 || extra < 0) return null; double r = (double)yearlyPercent / 1200;
        decimal pay = Cents(r == 0 ? amount / months : (decimal)((double)amount * r / (1 - Math.Pow(1 + r, -months)))), left = amount, paid = 0, interest = 0, yi = 0, yr = 0; var years = new List<LoanYear>();
        for (int m = 1; m <= months && left > 0; m++)
        {
            var i = Cents(left * yearlyPercent / 1200); var p = m == months ? left + i : Math.Min(pay + extra, left + i); left -= p - i; paid += p; interest += i; yi += i; yr += p - i;
            if (m % 12 == 0 || left <= 0 || m == months) { years.Add(new(years.Count + 1, yi, yr, left)); yi = yr = 0; }
        }
        return new(pay, paid, interest, years);
    }
    /// <summary>What savings grow to: a start, the same put in every month, interest every month.</summary>
    public static (decimal End, decimal PutIn)? Save(decimal start, decimal monthly, decimal yearlyPercent, int months)
    {
        if (months is < 1 or > 1200 || yearlyPercent is < -100 or > 1000) return null; try { decimal v = start; for (int i = 0; i < months; i++) v = v * (1 + yearlyPercent / 1200) + monthly; return (Cents(v), start + monthly * months); } catch (OverflowException) { return null; }
    }

    public sealed record DateGap(int Days, int Workdays, int Years, int Months, int RestDays);
    public static DateGap Between(DateTime a, DateTime b)
    {
        a = a.Date; b = b.Date; if (b < a) (a, b) = (b, a); int m = (b.Year - a.Year) * 12 + b.Month - a.Month; if (a.AddMonths(m) > b) m--;
        return new((b - a).Days, (int)NoteOps.Workdays(NoteValue.Day(a), NoteValue.Day(b)).N.ToDouble(), m / 12, m % 12, (b - a.AddMonths(m)).Days);
    }
    public static DateTime? Add(DateTime d, int years, int months, int days) { try { return d.Date.AddYears(years).AddMonths(months).AddDays(days); } catch (ArgumentOutOfRangeException) { return null; } }
}
