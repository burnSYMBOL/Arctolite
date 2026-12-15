namespace Arctolite.Core.Apps.Translate;

/// <summary>Why a translation can't run yet.</summary>
public enum PlanProblem { None, SameLanguage, NotOffered, NeedsDownload }

/// <summary>
/// How to translate <see cref="From"/> into <see cref="To"/>: one model (de → en, en → fr), two through English
/// (de → en → fr), or nothing for the same language. <see cref="Missing"/> lists the languages to download first.
/// </summary>
public sealed record TranslationPlan(string From, string To, IReadOnlyList<PairModel> Legs, IReadOnlyList<string> Missing, PlanProblem Problem)
{
    public bool CanRun => Problem == PlanProblem.None;
    public bool Pivots => Legs.Count == 2;

    /// <summary>A short note for the screen ("Download German to translate offline.").</summary>
    public string Message => Problem switch
    {
        PlanProblem.SameLanguage => "Pick two different languages.",
        PlanProblem.NotOffered => $"{TranslateLanguages.Name(From)} to {TranslateLanguages.Name(To)} isn't available.",
        PlanProblem.NeedsDownload => "Download " + JoinNames(Missing) + " to translate offline.",
        _ => "",
    };

    static string JoinNames(IReadOnlyList<string> codes)
    {
        var names = codes.Select(TranslateLanguages.Name).ToList();
        return names.Count switch { 0 => "", 1 => names[0], _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1] };
    }
}

/// <summary>Plans a translation from the model catalog and what's downloaded (English pivot, as Firefox does).</summary>
public static class PairPlanner
{
    /// <param name="installed">Whether a pair's files are on this PC (by <see cref="PairModel.Key"/>).</param>
    public static TranslationPlan Plan(LanguageCatalog catalog, string from, string to, Func<PairModel, bool> installed)
    {
        const string en = TranslateLanguages.Pivot;
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            return new(from, to, Array.Empty<PairModel>(), Array.Empty<string>(), PlanProblem.SameLanguage);

        var legs = new List<PairModel>(2);
        if (catalog.Pair(from, to) is { } direct) legs.Add(direct);
        else if (from != en && to != en && catalog.Pair(from, en) is { } a && catalog.Pair(en, to) is { } b) { legs.Add(a); legs.Add(b); }
        else return new(from, to, Array.Empty<PairModel>(), Array.Empty<string>(), PlanProblem.NotOffered);

        var missing = new List<string>();
        foreach (var leg in legs.Where(l => !installed(l)))
        {
            var lang = leg.From == en ? leg.To : leg.From;
            if (!missing.Contains(lang)) missing.Add(lang);
        }
        return new(from, to, legs, missing, missing.Count > 0 ? PlanProblem.NeedsDownload : PlanProblem.None);
    }

    /// <summary>
    /// The languages <paramref name="from"/> can be translated into with what's offered (whether downloaded or not):
    /// every target for English and any language that reaches English.
    /// </summary>
    public static IEnumerable<string> TargetsFor(LanguageCatalog catalog, string from)
    {
        if (from == TranslateLanguages.Pivot) return catalog.Targets.Where(t => t != from);
        if (catalog.Pair(from, TranslateLanguages.Pivot) is null) return Enumerable.Empty<string>();
        return catalog.Targets.Where(t => t != from);
    }
}
