using Arctolite.Core.Settings;
using Arctolite.Core.Tints;

namespace Arctolite.Core.Apps.Mail;

/// <summary>Which colour the selected email's highlight uses: the shared accent (and glow colours) or one you pick.</summary>
public enum MailHighlightColor { Accent, Custom }

/// <summary>
/// 3.16.2: Mail's "Selected email highlight" (Mail settings): the AI island's accent glow round the open message's row
/// by default, or an accent / white outline, or nothing but the soft fill. Pure logic (no WPF), unit-tested; the UI is
/// <c>MailSelectionHighlight</c> in the Mail app.
/// </summary>
public static class MailHighlightLogic
{
    /// <summary>The choices in the order the settings sheet shows them.</summary>
    public static readonly IReadOnlyList<(SelectionHighlight Value, string Name)> Choices = new[]
    {
        (SelectionHighlight.Glow, "Glow"), (SelectionHighlight.Accent, "Accent"),
        (SelectionHighlight.White, "White"), (SelectionHighlight.None, "None"),
    };

    /// <summary>The custom colour a new setting starts with (#FFRRGGBB): a calm blue.</summary>
    public const string DefaultCustomColor = "#FF0A84FF";

    /// <summary>The chip index for a saved choice (unknown values: Glow).</summary>
    public static int IndexOf(SelectionHighlight h)
    {
        for (int i = 0; i < Choices.Count; i++) if (Choices[i].Value == h) return i;
        return 0;
    }

    /// <summary>The choice behind a chip index (out of range: Glow).</summary>
    public static SelectionHighlight At(int index) => index >= 0 && index < Choices.Count ? Choices[index].Value : SelectionHighlight.Glow;

    /// <summary>Repairs hand-edited or older settings: unknown enum numbers and bad colours go back to the defaults.</summary>
    public static void Sanitize(MailSettings s)
    {
        if (!Enum.IsDefined(s.SelectedHighlight)) s.SelectedHighlight = SelectionHighlight.Glow;
        if (!Enum.IsDefined(s.HighlightColor)) s.HighlightColor = MailHighlightColor.Accent;
        if (!ColorMath.TryParseHex(s.HighlightCustomColor, out _)) s.HighlightCustomColor = DefaultCustomColor;
        s.RecentColors ??= new();
        s.DarkBodies = MailDarkMode.Sanitize(s.DarkBodies);
        if (s.RecentColors.Count > ColorMath.MaxRecent) s.RecentColors = s.RecentColors.Take(ColorMath.MaxRecent).ToList();
    }

    /// <summary>
    /// What the selected row shows. Unlike Home's selected app (which falls back to a white outline), a Glow that can't
    /// show (Accent glow off, Arctolite's animations off) shows nothing extra: the row's soft fill already marks it.
    /// High contrast always gets the system focus outline.
    /// </summary>
    public static SelectionLook Resolve(SelectionHighlight choice, bool glowShows, bool highContrast)
    {
        if (highContrast) return SelectionLook.WhiteOutline;
        return choice switch
        {
            SelectionHighlight.None => SelectionLook.None,
            SelectionHighlight.White => SelectionLook.WhiteOutline,
            SelectionHighlight.Accent => SelectionLook.AccentOutline,
            _ => glowShows ? SelectionLook.Glow : SelectionLook.None,
        };
    }

    /// <summary>The picked colour while "Custom" is chosen (and valid); null: use the accent / the glow's own colours.</summary>
    public static Rgb? CustomColor(MailSettings s) =>
        s.HighlightColor == MailHighlightColor.Custom && ColorMath.TryParseHex(s.HighlightCustomColor, out var c) ? c : null;

    /// <summary>The glow's colours for a custom colour: a gentle flow around it, so the turning gradient still moves.</summary>
    public static IReadOnlyList<Rgb> GlowPalette(Rgb custom) => ColorMath.Flow(custom);
}

/// <summary>
/// 3.16.2: account setup without a name. Only the address, the servers and the password are needed; the name on sent
/// mail is optional (empty: the address alone, as most clients do) and lives in the account's settings.
/// </summary>
public static class MailSetup
{
    /// <summary>Why the account can't be saved yet, or null when it can.</summary>
    public enum Problem { Address, Servers }

    /// <summary>Checks the setup fields. The display name is never required.</summary>
    public static Problem? Validate(string? email, string? imapHost, string? smtpHost)
    {
        if (!MailText.IsValidAddress((email ?? "").Trim())) return Problem.Address;
        if (string.IsNullOrWhiteSpace(imapHost) || string.IsNullOrWhiteSpace(smtpHost)) return Problem.Servers;
        return null;
    }

    /// <summary>
    /// The display name to save: the field's text when the field is shown (account settings), otherwise whatever was
    /// saved before (setup has no name field, so a new account starts without one and existing names are kept).
    /// </summary>
    public static string DisplayName(string saved, string? field) => field is null ? saved ?? "" : field.Trim();

    /// <summary>The From header's parts: the name only when there is one (no name: the address alone).</summary>
    public static (string? Name, string Address) From(MailAccount a) =>
        (string.IsNullOrWhiteSpace(a.DisplayName) ? null : a.DisplayName.Trim(), a.Email);
}
