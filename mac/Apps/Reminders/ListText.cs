using Arctolite.Core.Apps.Reminders;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>Reminders as text to share, and on paper.</summary>
static class ListText
{
    static string Details(Reminder r) => string.Join(" · ", new[] { r.Due is null ? "" : ReminderLogic.DueText(r, DateTime.Now, TimeKit.Use24h), string.IsNullOrEmpty(r.RRule) ? "" : RepeatPicker.Describe(r.RRule, r.Due ?? DateTime.Today) + (r.FromDone == true ? ", from when it's done" : ""), string.Join(" ", (r.Tags ?? []).Select(t => "#" + t)) }.Where(x => x.Length > 0));
    static IEnumerable<Reminder> Subs(Reminder r) => RemindersApp.Data.Items.Where(x => x.ParentId == r.Id).OrderBy(x => x.Order);
    public static string Of(IEnumerable<Reminder> all, string? title = null)
    {
        var s = new System.Text.StringBuilder(); if (title is not null) s.Append(title).Append("\n\n");
        void Add(Reminder r, string indent) { s.Append(indent).Append(r.Completed ? "☑ " : "☐ ").Append(r.Title); if (Details(r) is { Length: > 0 } d) s.Append(" (").Append(d).Append(')'); s.Append('\n'); if (!string.IsNullOrWhiteSpace(r.Notes)) foreach (var l in r.Notes.Split('\n')) s.Append(indent).Append("   ").Append(l.TrimEnd()).Append('\n'); if (!string.IsNullOrWhiteSpace(r.Url)) s.Append(indent).Append("   ").Append(r.Url).Append('\n'); }
        foreach (var r in all) { Add(r, ""); foreach (var x in Subs(r)) Add(x, "   "); } return s.ToString().TrimEnd();
    }
    /// <param name="heading">The heading each stands under; "" none.</param>
    public static byte[] Pdf(string title, IEnumerable<Reminder> all, Func<Reminder, string> heading)
    {
        var p = new Paper().Title(title); string last = "";
        foreach (var r in all)
        {
            if (heading(r) is var h && h != last) { last = h; if (h != "") p.Heading(h); } p.Line((r.Priority > 0 ? new string('!', (int)r.Priority) + " " : "") + r.Title, r.Completed ? "done" : "box");
            if (Details(r) is { Length: > 0 } d) p.Small(d, 1); if (!string.IsNullOrWhiteSpace(r.Notes)) p.Small(r.Notes.Trim(), 1); if (!string.IsNullOrWhiteSpace(r.Url)) p.Small(r.Url, 1); foreach (var x in Subs(r)) p.Line(x.Title, x.Completed ? "done" : "box", 1);
        }
        return p.Pdf(title);
    }
}
