using System.Globalization;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>Keeping lists the same in Apple Reminders: choosing them, what was changed in both places, and the questions about deletions.</summary>
public sealed partial class RemindersWindow
{
    bool _askingApple;
    internal async Task AppleSheet()
    {
        var store = AppleSync.Store; if (!await store.Allowed(false))
        {
            if (!await Sheets.Confirm("Use Apple Reminders?", "Lists you choose are then the same here, in Apple Reminders and, through your iCloud, on your iPhone. macOS asks for permission first. Nothing is changed before you have chosen lists.", "Continue")) return;
            if (!await store.Allowed(true)) { if (await Sheets.Confirm("macOS doesn't allow it", "Switch on Arctolite Reminders in System Settings › Privacy & Security › Reminders, then try again.", "Open Settings")) Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_Reminders"); return; }
        }
        if (await store.Read(DateTime.Now, []) is not { } snap) { await Sheets.Confirm("Apple Reminders can't be read now", "Open Apple Reminders once, then try again.", "OK"); return; }
        var st = AppleSync.State; var apple = new HashSet<string>(st.On ? st.Lists.Select(l => l.Apple) : snap.Lists.Where(l => l.Writable).Select(l => l.Id)); var own = new HashSet<string>(st.Lists.Select(l => l.Ours)); bool tells = st.AppleTells;
        var r = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Apple Reminders", "Lists that are switched on are kept the same in both apps, whichever you change.")); if (AppleSync.Trouble is { } t) s.Children.Add(Ui.Text(t, 13, TimeKit.Red, wrap: true));
            Control Row(string name, string color, string detail, bool on, Action<bool> set, bool can = true) { var d = new DockPanel { MinHeight = 48, Margin = new Thickness(14, 0) }; var sw = new ToggleSwitch(on) { IsEnabled = can }; AutomationProperties.SetName(sw, name); sw.Toggled += set; DockPanel.SetDock(sw, Dock.Right); d.Children.Add(sw); var dot = TimeKit.Dot(color); dot.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(dot, Dock.Left); d.Children.Add(dot); var x = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; x.Children.Add(Ui.Text(name, 15)); if (detail != "") x.Children.Add(Ui.Text(detail, 12, Skin.SubText)); d.Children.Add(x); return d; }
            s.Children.Add(TimeKit.Caption("In Apple Reminders")); s.Children.Add(TimeKit.Group(snap.Lists.Select(l => { int n = snap.Items.Count(i => i.ListId == l.Id && !i.Completed); return (UIElement)Row(l.Name, l.Color, l.Writable ? n == 1 ? "1 reminder" : $"{n} reminders" : "Can't be changed by other apps", apple.Contains(l.Id), on => { if (on) apple.Add(l.Id); else apple.Remove(l.Id); }, l.Writable); }).ToArray()));
            var mine = RemindersApp.Lists.Where(l => !st.Lists.Any(p => p.Ours == l.Id) && (st.On || !snap.Lists.Any(a => a.Name.Equals(l.Name, StringComparison.CurrentCultureIgnoreCase)))).ToList(); if (mine.Count > 0) { s.Children.Add(TimeKit.Caption("Only in this app so far: also put them into Apple Reminders?")); s.Children.Add(TimeKit.Group(mine.Select(l => (UIElement)Row(l.Name, l.Color, "", false, on => { if (on) own.Add(l.Id); else own.Remove(l.Id); })).ToArray())); }
            s.Children.Add(TimeKit.Caption("Who tells you when one is due")); var who = new ChoiceChips(["Apple Reminders", "This app"], tells ? 0 : 1); var say = Ui.Text("", 12, Skin.SubText, wrap: true); void Say() => say.Text = tells ? "So nothing rings twice. Early reminders set here are passed on; snoozing is done in Apple's notification." : "Apple Reminders rings too, unless you switch its notifications off in System Settings › Notifications."; who.SelectionChanged += i => { tells = i == 0; Say(); }; Say(); s.Children.Add(who); s.Children.Add(say);
            var note = Ui.Text("Flags, tags, sections, subtasks and pictures stay in this app: macOS doesn't let other apps read or write those. If the same thing was changed in both places, the newer one counts and the other is kept here.", 12, Skin.SubText, wrap: true); note.Margin = new Thickness(0, 12, 0, 0); s.Children.Add(note);
            if (st.Kept.Count > 0) { var k = new GlassButton("sf:arrow.triangle.branch", $"Changed in both places ({st.Kept.Count})…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) }; k.Click += () => _ = KeptSheet(); s.Children.Add(k); } if (st is { On: true, Last: { } last }) s.Children.Add(new Border { Padding = new Thickness(0, 10, 0, 0), Child = Ui.Text("Last compared " + last.ToString(last.Date == DateTime.Today ? "t" : "g", CultureInfo.CurrentCulture), 12, Skin.SubText) });
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var go = new GlassButton(null, st.On ? "Done" : "Connect", accent: true); go.Click += () => done("go"); if (st.On) { var off = new GlassButton(null, "Stop"); AutomationProperties.SetName(off, "Stop using Apple Reminders"); off.Click += () => done("off"); s.Children.Add(SheetHost.Buttons(off, no, go)); } else s.Children.Add(SheetHost.Buttons(no, go)); return TimeKit.Sheet(s, 720);
        }, 560);
        if (r == "off") { AppleSync.Disconnect(); Toast("Every list stays as it is, in both apps. They no longer follow each other."); return; } if (r != "go") return;
        AppleSync.State.AppleTells = tells; await AppleSync.Connect(snap.Lists.Where(l => apple.Contains(l.Id)).ToList(), RemindersApp.Lists.Where(l => own.Contains(l.Id)).ToList()); if (AppleSync.Trouble is { } bad) Toast(bad); else Toast(AppleSync.State.On ? "Connected with Apple Reminders" : "No list is shared with Apple Reminders");
    }

    Task KeptSheet() => Sheets.Show<bool?>(done =>
    {
        var s = new StackPanel(); s.Children.Add(SheetHost.Header("Changed in both places", "The newer change was taken. This is the other one, if you'd rather have it.")); var l = new StackPanel(); void Fill()
        {
            l.Children.Clear(); if (AppleSync.State.Kept.Count == 0) l.Children.Add(Ui.Text("Nothing is left to decide.", 14, Skin.SubText));
            foreach (var k in AppleSync.State.Kept.Take(60)) { var c = new StackPanel { Margin = new Thickness(14, 10) }; c.Children.Add(Ui.Text(k.Title, 15, weight: FontWeights.SemiBold, wrap: true)); c.Children.Add(Ui.Text($"{AppleSync.FieldName(k.Field)} from {(k.FromApple ? "Apple Reminders" : "this app")}, {k.At:d MMM}: {AppleSync.Say(k)}", 13, Skin.SubText, wrap: true)); var b = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) }; var use = new GlassButton(null, "Use this", accent: true); use.Click += () => { AppleSync.UseKept(k); Fill(); }; var drop = new GlassButton(null, "Forget") { Margin = new Thickness(8, 0, 0, 0) }; drop.Click += () => { AppleSync.State.Kept.Remove(k); AppleSync.Save(); Fill(); }; b.Children.Add(use); b.Children.Add(drop); c.Children.Add(b); l.Children.Add(TimeKit.Group(c)); }
        } Fill(); s.Children.Add(l); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(ok)); return TimeKit.Sheet(s, 680);
    }, 520);

    /// <summary>More than a few reminders are gone on one side: nothing happens to the other before the person has decided.</summary>
    async void AskApple()
    {
        if (_askingApple || AppleSync.Question is not { } q || Sheets.IsOpen || !IsVisible) return; _askingApple = true;
        try
        {
            string where = q.InApple ? "in Apple Reminders" : "in this app", other = q.InApple ? "here" : "in Apple Reminders"; var some = string.Join("\n", q.Titles.Take(6).Select(t => "• " + t)) + (q.Titles.Count > 6 ? $"\n…and {q.Titles.Count - 6} more" : "");
            int i = await Sheets.Pick(q.List is { } l ? $"“{l}” is gone {where}" : $"{q.Titles.Count} reminders are gone {where}", [(Glyph.Delete, q.List is null ? $"Delete them {other} too" : $"Delete it {other} too"), ("sf:arrow.uturn.backward", q.List is null ? "Keep them, and put them back " + where : "Keep it, no longer shared")], some + (q.InApple ? "\n\nWhat is deleted here stays in Recently Deleted for 30 days." : ""));
            await AppleSync.Answer(i == 0 ? AppleAnswer.Delete : i == 1 ? AppleAnswer.Keep : AppleAnswer.Later);
        }
        finally { _askingApple = false; }
    }
    /// <summary>Says so when Apple Reminders can't be reached, or something was changed in both places.</summary>
    FrameworkElement? AppleNote()
    {
        if (!AppleSync.State.On || AppleSync.Trouble is null && AppleSync.State.Kept.Count == 0) return null; var row = new DockPanel(); var b = new GlassButton(null, AppleSync.Trouble is null ? "Look…" : "Try again") { Margin = new Thickness(14, 0, 0, 0) }; b.Click += () => { if (AppleSync.Trouble is null) _ = KeptSheet(); else _ = AppleSync.Run(); }; DockPanel.SetDock(b, Dock.Right); row.Children.Add(b);
        row.Children.Add(Text(AppleSync.Trouble ?? (AppleSync.State.Kept.Count == 1 ? "One reminder was changed here and in Apple Reminders. The newer change was taken, the other is kept." : $"{AppleSync.State.Kept.Count} things were changed here and in Apple Reminders. The newer ones were taken, the others are kept."), 14, wrap: true)); var card = Card(row, 14, new Thickness(16, 12, 12, 12)); card.Margin = new Thickness(8, 0, 0, 10); return card;
    }
}
