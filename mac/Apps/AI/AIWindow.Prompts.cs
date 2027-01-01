using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>The prompt library: ready ideas by subject and one's own prompts, with a search and blanks to fill in.</summary>
internal sealed partial class AIWindow
{
    /// <summary>Asks for a prompt's blanks, all in one form. Null: cancelled.</summary>
    Task<Dictionary<string, string>?> FillBlanks(PromptPreset p)
    {
        var blanks = PromptPresets.Arguments(p); if (blanks.Count == 0) return Task.FromResult<Dictionary<string, string>?>(new());
        return Sheets.Show<Dictionary<string, string>?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(p.Name, blanks.Count == 1 ? null : "Leave out what doesn't matter.")); var boxes = new List<(string Key, GlassTextBox Box)>(); var go = new GlassButton(null, p.Alone ? "Put in the box" : "Apply", accent: true) { IsEnabled = false };
            void Done() { if (go.IsEnabled) done(boxes.ToDictionary(b => b.Key, b => b.Box.Text.Trim(), StringComparer.OrdinalIgnoreCase)); }
            foreach (var b in blanks) { var name = char.ToUpperInvariant(b[0]) + b[1..]; var box = new GlassTextBox(name, "", 15) { Margin = new Thickness(0, 0, 0, 10) }; AutomationProperties.SetName(box.Box, name); box.Box.TextChanged += (_, _) => go.IsEnabled = boxes[0].Box.Text.Trim().Length > 0; box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Done(); } }; boxes.Add((b, box)); s.Children.Add(box); }
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); go.Click += Done; s.Children.Add(SheetHost.Buttons(no, go)); s.Loaded += (_, _) => boxes[0].Box.Box.Focus(); return s;
        }, 480);
    }

    /// <summary>A prompt that stands alone goes into the box, to be looked over and sent; the others work on what was typed or on the last answer.</summary>
    async Task UsePrompt(PromptPreset p)
    {
        if (!p.Alone) { if (_input.Text.Trim().Length == 0 && _turns.All(t => t.IsUser || t.Text.Length == 0)) { _input.Text = p.Instruction.Contains('{') && await FillBlanks(p) is { } f ? PromptPresets.Compose(p, "", f) : PromptPresets.Compose(p, "", new Dictionary<string, string>()); FocusComposer(); Toast("Type or paste the text it's about after it."); return; } ApplyPreset(p); return; }
        if (await FillBlanks(p) is not { } fill) return; _input.Text = PromptPresets.Compose(p, "", fill).Trim(); FocusComposer();
    }

    internal async Task ShowPrompts()
    {
        if (Sheets.IsOpen) return; PromptPreset? chosen = null; bool settings = false;
        await Sheets.Show<bool?>(done =>
        {
            var s = new DockPanel { Height = Math.Clamp(ActualHeight - 150, 260, 640) }; var head = new StackPanel(); head.Children.Add(SheetHost.Header("Prompts", "Pick one: it's put in the question box, ready to change and send.")); var find = new GlassTextBox("Search prompts", "", 15) { Margin = new Thickness(0, 0, 0, 10) }; AutomationProperties.SetName(find.Box, "Search prompts"); head.Children.Add(find); DockPanel.SetDock(head, Dock.Top); s.Children.Add(head);
            var add = new GlassButton(Glyph.Add, "New prompt…"); var mine = new GlassButton(Glyph.Edit, "Change yours…"); var close = new GlassButton(null, "Close"); mine.Click += () => { settings = true; done(null); }; close.Click += () => done(null); var buttons = SheetHost.Buttons(add, mine, close); DockPanel.SetDock(buttons, Dock.Bottom); s.Children.Add(buttons);
            var list = new StackPanel { Margin = new Thickness(2, 0, 12, 0) }; s.Children.Add(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            void Fill()
            {
                list.Children.Clear(); var q = find.Text.Trim(); bool Fits(PromptPreset p) => q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => (p.Name + " " + p.Instruction + " " + p.Group).Contains(w, StringComparison.CurrentCultureIgnoreCase));
                foreach (var (group, all) in new[] { ("Yours", Presets) }.Concat(PromptPresets.Library.GroupBy(p => p.Group).Select(g => (g.Key, (IReadOnlyList<PromptPreset>)g.ToList()))))
                {
                    var l = all.Where(Fits).ToList(); if (l.Count == 0) continue; var h = Ui.Text(group, 13, Skin.SubText, FontWeights.SemiBold); h.Margin = new Thickness(4, list.Children.Count == 0 ? 0 : 14, 0, 6); AutomationProperties.SetHeadingLevel(h, 3); list.Children.Add(h);
                    foreach (var p in l)
                    {
                        var b = new GlassButton(null) { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 44, Padding = new Thickness(12, 7), Margin = new Thickness(0, 0, 0, 6) }; var row = new DockPanel(); var i = Ui.Icon(p.Glyph, 16, Skin.AccentText); i.Width = 28; i.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(i, Dock.Left); row.Children.Add(i);
                        var t = new StackPanel(); t.Children.Add(Ui.Text(p.Name, 14.5, Skin.Text, FontWeights.SemiBold)); var d = Ui.Text(p.Instruction.ReplaceLineEndings(" "), 12.5, Skin.SubText); d.TextTrimming = TextTrimming.CharacterEllipsis; t.Children.Add(d); row.Children.Add(t); b.Child = row; AutomationProperties.SetName(b, "Prompt: " + p.Name); var pick = p; b.Click += () => { chosen = pick; done(true); }; list.Children.Add(b);
                    }
                }
                if (list.Children.Count == 0) list.Children.Add(Ui.Text($"No prompt with “{q}”.", 14, Skin.SubText));
            }
            find.Box.TextChanged += (_, _) => Fill(); add.Click += async () => { if (await EditPreset(-1)) Fill(); }; Fill(); s.Loaded += (_, _) => find.Box.Focus(); return s;
        }, 680);
        if (settings) { await ShowSettings("answers"); return; } if (chosen is not null) await UsePrompt(chosen);
    }

    /// <summary>A question that worked well, kept for the next time.</summary>
    public void SaveAsPrompt(ChatTurn turn) => _ = EditPreset(-1, new PromptPreset("", turn.Text.ToString(), PromptPresets.DefaultGlyph) { Alone = true });
}
