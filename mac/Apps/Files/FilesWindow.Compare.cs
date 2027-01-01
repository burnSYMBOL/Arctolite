using Arctolite.Services;
using Arctolite.Files;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI;

/// <summary>Arctolite Files: two folders compared, and made alike.</summary>
public sealed partial class FilesWindow
{
    /// <summary>Compares two folders (asks for what isn't given), shows what differs and does what is chosen.</summary>
    async Task Compare(string? left, string? right)
    {
        left ??= _active.Folder; if (left is null) { if ((left = await Pick.Folder(this, "The first folder")) is null) return; } if (right is null || right == left) { if (await Pick.Folder(this, $"Compare “{Place.Title(left)}” with…") is not { } p) return; right = p.Length > 1 ? p.TrimEnd('/') : p; }
        if (left == right) { Toast("That's the same folder twice."); return; } var a = Disk.Look(left); if (Transfer.Inside(right, a) || Transfer.Inside(left, Disk.Look(right))) { Toast("One of these folders is inside the other."); return; } bool contents = false, tidy = false; int how = 0; var stop = new CancellationTokenSource(); List<Difference> found = []; Dictionary<Difference, Way> plan = [];
        var go = await Sheets.Show<bool?>(done =>
        {
            var all = new DockPanel(); void Top(Control c) { DockPanel.SetDock(c, Dock.Top); all.Children.Add(c); } Top(SheetHost.Header("Compare folders", $"Left: {Names.Shown(Spots.Short(left))}\nRight: {Names.Shown(Spots.Short(right))}"));
            var ways = new ChoiceChips(["Both ways, the newer wins", "Make the right like the left", "Make the left like the right"], 0); Top(ways); var also = new GlassCheckBox("Move to the Trash what's only on the side being changed", null, false) { IsVisible = false, Margin = new(0, 2, 0, 2) }; Top(also); var deep = new GlassCheckBox("Compare what's in the files, not only size and date (slower)", null, false) { Margin = new(0, 2, 0, 6) }; Top(deep); var say = Ui.Text("Looking…", 13, Skin.SubText, wrap: true); say.Margin = new(2, 0, 0, 8); Top(say);
            var no = new GlassButton(null, "Close"); no.Click += () => done(null); var ok = new GlassButton(null, "Sync", accent: true) { IsEnabled = false }; ok.Click += () => done(true); var foot = SheetHost.Buttons(no, ok); DockPanel.SetDock(foot, Dock.Bottom); all.Children.Add(foot); var rows = new VirtualGrid { Pad = new(0, 0, 8, 8), Height = 280 }; all.Children.Add(rows);
            void Fresh() { plan = found.ToDictionary(d => d, d => FolderCompare.Plan(d, how, tidy)); Count(); rows.Set(found.Count, Row, _ => 44); }
            void Count() { int n = plan.Values.Count(v => v != Way.Leave), t = plan.Values.Count(v => v is Way.TrashLeft or Way.TrashRight); ok.IsEnabled = n > 0; ok.Text = n == 0 ? "Sync" : $"Sync {n:N0}"; if (found.Count > 0) say.Text = $"{Words.Count(found.Count)} differ, {_same:N0} are the same." + (t > 0 ? $" {Words.Count(t)} will go to the Trash." : "") + (_left_out.Count > 0 ? " " + _left_out[0] : ""); }
            Control Row(int i)
            {
                var d = found[i]; var g = new Grid { ColumnDefinitions = new("*,Auto,150") }; var name = Ui.Text((d.IsFolder ? "▸ " : "") + Names.Shown(d.Inside), 13); name.TextTrimming = TextTrimming.PrefixCharacterEllipsis; name.Margin = new(4, 0, 8, 0); g.Children.Add(name); var act = new GlassButton(Glyph(plan[d]), null, glyphSize: 15) { Width = 40, MinHeight = 36, Height = 36 }; void Name() { act.GlyphText = Glyph(plan[d]); AutomationProperties.SetName(act, Say(plan[d]) + ": " + Names.Shown(d.Inside)); act.ToolTip = Say(plan[d]); act.SetAccent(plan[d] != Way.Leave); } Name();
                act.Click += () => { Way[] turn = d.How switch { Differs.OnlyLeft => [Way.ToRight, Way.TrashLeft, Way.Leave], Differs.OnlyRight => [Way.ToLeft, Way.TrashRight, Way.Leave], _ => [Way.ToRight, Way.ToLeft, Way.Leave] }; plan[d] = turn[(Array.IndexOf(turn, plan[d]) + 1) % turn.Length]; Name(); Count(); }; Grid.SetColumn(act, 1); g.Children.Add(act); var why = Ui.Text(d.How switch { Differs.OnlyLeft => "only on the left", Differs.OnlyRight => "only on the right", Differs.LeftNewer => "newer on the left", Differs.RightNewer => "newer on the right", _ => "not alike" }, 12, Skin.SubText); why.Margin = new(10, 0, 0, 0); Grid.SetColumn(why, 2); g.Children.Add(why); return new Border { Child = g, BorderBrush = P.Line, BorderThickness = new(0, 0, 0, 1) };
            }
            ways.SelectionChanged += i => { how = i; also.IsVisible = i > 0; Fresh(); }; also.Changed += v => { tidy = v; Fresh(); }; deep.Changed += v => { contents = v; Look(); }; Look(); return all;
            async void Look()
            {
                stop.Cancel(); var mine = stop = new CancellationTokenSource(); ok.IsEnabled = false; say.Text = "Looking…"; found = []; rows.Set(0, Row, _ => 44); var tell = new Progress<Going>(g => { if (stop == mine && !mine.IsCancellationRequested && ok.IsEnabled == false && found.Count == 0) say.Text = $"Looking… {g.Items:N0}"; });
                try { var (f, same, bad) = await Task.Run(() => FolderCompare.Compare(left, right, contents, S.ShowHidden, tell, mine.Token)); if (stop != mine) return; found = f; _same = same; _left_out = bad; Fresh(); if (f.Count == 0) say.Text = bad.Count > 0 ? bad[0] : $"The two are alike: {Words.Count(same)} on both sides."; mine.Cancel(); } catch (OperationCanceledException) { } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { say.Text = e.Message; }
            }
        }, 680); stop.Cancel(); if (go != true) return;
        var work = found.Select(d => (d, plan[d])).ToList(); List<Step> copied = [], gone = []; var o = await Job("Syncing", (_, tell, x) => { (var came, copied, gone) = FolderCompare.Sync(left, right, work, tell, x); return came; }, pause: true); if (gone.Count > 0) FilesApp.History.Add(Did.Trash, Many(gone.Select(d => d with { To = "" }).ToList(), "moved to the Trash"), gone); if (copied.Count > 0) FilesApp.History.Add(Did.Copy, Many(copied, "copied by syncing"), copied); await Tell(o, $"Synced: {copied.Count:N0} copied" + (gone.Count > 0 ? $", {gone.Count:N0} to the Trash" : ""));
    }
    int _same; List<string> _left_out = [];
    static string Glyph(Way w) => w switch { Way.ToRight => "sf:arrow.right", Way.ToLeft => "sf:arrow.left", Way.Leave => "sf:minus", _ => "sf:trash" };
    static string Say(Way w) => w switch { Way.ToRight => "Copy to the right", Way.ToLeft => "Copy to the left", Way.TrashLeft => "Move the left one to the Trash", Way.TrashRight => "Move the right one to the Trash", _ => "Leave it" };
}
