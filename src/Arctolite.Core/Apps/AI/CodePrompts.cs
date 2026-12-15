namespace Arctolite.Core.Apps.AI;

/// <summary>Code mode's follow-up questions for a code block (Explain, Fix, Fix after a failed run).</summary>
public static class CodePrompts
{
    public const int MaxCode = 24_000;

    /// <summary>The code in a Markdown fence long enough not to be closed by fences inside it.</summary>
    public static string Fence(string language, string code)
    {
        code = code.Length > MaxCode ? code[..MaxCode] + "\n# … (cut)" : code;
        int run = 0, longest = 0;
        foreach (var c in code) { run = c == '`' ? run + 1 : 0; longest = Math.Max(longest, run); }
        var fence = new string('`', Math.Max(3, longest + 1));
        var lang = new string((language ?? "").Trim().TakeWhile(ch => char.IsLetterOrDigit(ch) || ch is '+' or '#' or '-' or '_').ToArray());
        return $"{fence}{lang}\n{code.TrimEnd('\n')}\n{fence}";
    }

    public static string Explain(string language, string code) =>
        "Explain what this code does, step by step, in plain language. Point out anything surprising or risky.\n\n" + Fence(language, code);

    public static string Fix(string language, string code, string? error)
    {
        var s = "Find and fix the bugs in this code. Show the corrected code in one code block, then list briefly what you changed and why.\n\n" + Fence(language, code);
        if (!string.IsNullOrWhiteSpace(error))
        {
            var e = error.Trim();
            if (e.Length > 6000) e = "…" + e[^6000..];
            s += "\n\nRunning it gave this error:\n\n" + Fence("text", e);
        }
        return s;
    }
}
