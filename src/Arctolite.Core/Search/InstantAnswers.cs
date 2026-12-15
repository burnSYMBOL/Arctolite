using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.AI.Tools;

namespace Arctolite.Core.Search;

/// <summary>What kind of instant answer it is (the card's heading and icon).</summary>
public enum InstantKind { Calculator, Conversion, Currency, Date, Time }

/// <summary>
/// An answer shown as the first card in search. <see cref="Value"/> is the big text, and what Enter copies
/// (<see cref="Copy"/>, when that differs); <see cref="Detail"/> is the line under it.
/// </summary>
public sealed record InstantAnswer(InstantKind Kind, string Value, string Detail, string? CopyText = null)
{
    public string Copy => CopyText ?? Value;
    public string Heading => Kind switch
    {
        InstantKind.Calculator => "Calculator", InstantKind.Conversion => "Conversion", InstantKind.Currency => "Currency",
        InstantKind.Date => "Date", _ => "Time",
    };
}

/// <summary>
/// Instant answers for the search bar, all worked out on this PC: sums ("12*(3+4)", "15% of 80"), unit conversions
/// ("12 mi in km", "350 F to C"), currency with rates already on hand ("100 usd to eur"), date maths ("days until
/// christmas", "100 days from today", "what day is 4 july 2030") and the time elsewhere ("time in Tokyo",
/// "3pm London to New York"). The date and time answers reuse Arctolite AI's date and world-clock tools,
/// offline (their built-in place list; no lookups online).
/// </summary>
public static partial class InstantAnswers
{
    static readonly DateTool Dates = new();
    static readonly TimeZoneTool Times = new();
    static readonly HttpClient NoNetwork = new(new NoNetworkHandler());
    static readonly AISettings Offline = new() { Offline = true };

    /// <summary>
    /// The answers for <paramref name="text"/> (usually one), best first. Currency needs <paramref name="rates"/>
    /// (per 1 USD); without them a currency question gives no answer (the caller can fetch rates and ask again).
    /// </summary>
    public static IReadOnlyList<InstantAnswer> Answer(string text, DateTimeOffset now, IReadOnlyDictionary<string, double>? rates = null,
        bool calculator = true, bool dates = true, CultureInfo? culture = null)
    {
        var list = new List<InstantAnswer>();
        var q = (text ?? "").Trim();
        if (q.Length == 0 || q.Length > 160) return list;
        var c = culture ?? CultureInfo.CurrentCulture;
        if (calculator)
        {
            if (UnitConverter.TryConvert(q, out var conv))
                list.Add(new InstantAnswer(InstantKind.Conversion, conv.ResultText(c), conv.Text(c) + " · " + conv.Category));
            else if (MathExpression.TryEvaluate(q, out var v, out bool calc) && calc)
                list.Add(new InstantAnswer(InstantKind.Calculator, "= " + MathExpression.Format(v, c), q, MathExpression.Format(v, c)));
        }
        if (rates is not null && CurrencyConverter.TryParse(q, out var amount, out var from, out var to)
            && CurrencyConverter.TryConvert(rates, amount, from, to, out var res))
        {
            var value = res.ToString(res >= 100 ? "#,0.00" : "#,0.####", c) + " " + to;
            list.Add(new InstantAnswer(InstantKind.Currency, value, amount.ToString("#,0.##", c) + " " + from));
        }
        if (dates && list.Count == 0 && DateOrTime(q, now) is { } dt) list.Add(dt);
        return list;
    }

    [GeneratedRegex(@"^(?<p>[\p{L}][\p{L}\p{M} .'’\-]{1,40}?)\s+time(?:\s+now)?$", RegexOptions.IgnoreCase)] private static partial Regex PlaceTime();
    [GeneratedRegex(@"\*\*(?<v>.+?)\*\*")] private static partial Regex Bold();

    /// <summary>A date or world-clock answer, or null.</summary>
    public static InstantAnswer? DateOrTime(string q, DateTimeOffset now)
    {
        var s = q.Trim();
        // "tokyo time" reads as "time in tokyo" (only for places the tool knows).
        if (PlaceTime().Match(s) is { Success: true } pt && Places.ZoneFor(pt.Groups["p"].Value, out _) is not null) s = "time in " + pt.Groups["p"].Value;
        // Not "time" alone, or questions that need the model ("what time is it" stays a local-clock answer).
        try
        {
            var ctx = new ToolContext(NoNetwork, Offline, now, Forced: false);
            if (Times.Match(s) >= 0.9 && Run(Times, s, ctx) is { } t) return Card(InstantKind.Time, t);
            if (Dates.Match(s) >= 0.9 && Run(Dates, s, ctx) is { } d) return Card(InstantKind.Date, d);
        }
        catch (ArgumentOutOfRangeException) { }
        return null;
    }

    static ToolOutput? Run(AITool tool, string s, ToolContext ctx)
    {
        // Offline, both tools answer straight away (their tasks are already complete).
        var task = tool.RunAsync(s, ctx, CancellationToken.None);
        return task.IsCompleted ? task.GetAwaiter().GetResult() : null;
    }

    /// <summary>The tool's bold line is the answer; its first sentence is the detail.</summary>
    static InstantAnswer? Card(InstantKind kind, ToolOutput o)
    {
        var md = o.Markdown ?? o.Text;
        var value = Bold().Match(md) is { Success: true } m ? m.Groups["v"].Value.Trim() : null;
        var detail = o.Text.Split('\n')[0].Trim();
        if (string.IsNullOrEmpty(value)) { value = detail; detail = o.Title; }
        if (string.IsNullOrEmpty(value)) return null;
        return new InstantAnswer(kind, value, detail == value ? o.Title : detail);
    }

    /// <summary>Refuses every request: instant answers never go online.</summary>
    sealed class NoNetworkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("Instant answers work offline.");
    }
}
