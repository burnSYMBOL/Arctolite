using System.Text;

namespace Arctolite.Core.Apps.Messages;

/// <summary>Matching and showing phone numbers ("+1 (555) 123-4567", "555-123-4567" and "5551234567" are one person).</summary>
public static class PhoneNumbers
{
    /// <summary>The digits of a number.</summary>
    public static string Digits(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) if (c is >= '0' and <= '9') sb.Append(c);
        return sb.ToString();
    }

    /// <summary>
    /// A key for matching: the last 9 digits for full numbers (country codes and trunk zeros differ between how the
    /// phone and the contact store it), all digits for short codes, the lower-case address for e-mail (MMS via e-mail)
    /// and names (alphanumeric senders like "AMAZON").
    /// </summary>
    public static string Key(string? s)
    {
        s = (s ?? "").Trim();
        if (s.Length == 0) return "";
        if (s.Contains('@')) return s.ToLowerInvariant();
        var d = Digits(s);
        if (d.Length == 0 || d.Length * 2 < s.Count(char.IsLetterOrDigit)) return s.ToLowerInvariant(); // mostly letters: a sender name
        return d.Length > 9 ? d[^9..] : d;
    }

    public static bool Same(string? a, string? b)
    {
        var ka = Key(a);
        return ka.Length > 0 && ka == Key(b);
    }

    /// <summary>A number made readable: North American numbers as "(555) 123-4567" / "+1 (555) 123-4567"; others as stored.</summary>
    public static string Display(string? s)
    {
        s = (s ?? "").Trim();
        var d = Digits(s);
        if (s.Contains('@') || d.Length == 0) return s;
        if (s.Any(char.IsLetter)) return s;
        if (d.Length == 10 && !s.StartsWith('+')) return $"({d[..3]}) {d[3..6]}-{d[6..]}";
        if (d.Length == 11 && d[0] == '1') return $"+1 ({d[1..4]}) {d[4..7]}-{d[7..]}";
        return s;
    }

    /// <summary>
    /// A thread's recipient list as Phone Link (or Android) stores it: separated by spaces, semicolons, commas or
    /// pipes. Spaces only split when every piece is a whole number on its own (so "+44 20 7946 0958" stays one).
    /// </summary>
    public static List<string> SplitList(string? s)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(s)) return result;
        foreach (var piece in s.Split(new[] { ';', ',', '|', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var words = piece.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 1 && words.All(w => Digits(w).Length >= 7 || w.Contains('@'))) result.AddRange(words);
            else result.Add(piece);
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Android's placeholder for "me" in MMS address lists.</summary>
    public static bool IsSelfToken(string? s) =>
        string.IsNullOrWhiteSpace(s) || s.Contains("insert-address-token", StringComparison.OrdinalIgnoreCase);
}
