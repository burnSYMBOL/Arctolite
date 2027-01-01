using Arctolite.Core.Apps.Mail;

namespace Arctolite.UI.Apps.Mail;

/// <summary>The other addresses an account may send from. Kept in this app's own settings, beside the account.</summary>
static class MailAlias
{
    public static IReadOnlyList<string> Saved(MailAccount a) => MailStore.Shared.Extra.Aliases.GetValueOrDefault(a.Id) ?? [];
    /// <summary>The account's own address first, then the others (the addresses alone).</summary>
    public static IEnumerable<string> Of(MailAccount a) => Saved(a).Select(MailText.Address).Prepend(a.Email);
    /// <summary>"Name &lt;address&gt;" as it was typed; null when the account doesn't have it (any more).</summary>
    public static string? Find(MailAccount a, string address) => Saved(a).FirstOrDefault(x => MailText.Address(x).Equals(address, StringComparison.OrdinalIgnoreCase));
}
