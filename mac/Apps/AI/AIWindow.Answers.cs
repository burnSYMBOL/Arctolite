using Arctolite.Core.Apps.AI;

namespace Arctolite.UI.Apps.AI;

/// <summary>The Answers settings: length, follow-ups, style, instructions and the prompt presets.</summary>
internal sealed partial class AIWindow
{
    // ───────── for the chat screen ─────────

    /// <summary>The composer's prompt presets (built-in ones until the user changes the list).</summary>
    internal IReadOnlyList<PromptPreset> Presets => PromptPresets.Effective(Prefs.Presets);

    /// <summary>Raised after the presets were added to, edited, reordered or deleted.</summary>
    internal event Action? PresetsChanged;

    /// <summary>Where new questions search and over what time (Settings › Web search).</summary>
    internal SearchFocus DefaultSearchFocus => Prefs.DefaultFocus;
    internal TimeRange DefaultTimeRange => Prefs.DefaultTime;

    void SavePresets(List<PromptPreset>? list)
    {
        Prefs.Presets = list;
        AIApp.SavePrefs();
        PresetsChanged?.Invoke();
    }

    // ───────── settings ─────────

    void BuildAnswersSection(StackPanel body, SettingsSession ss)
    {
        var s = ss.S;
        var ans = SettingsSection(body, "Answers");
        var lengths = new[] { AnswerLength.Short, AnswerLength.Normal, AnswerLength.Detailed };
        SettingsLine(ans, "Answer length", "How much the model writes, unless you ask otherwise.", SettingsChips(new[] { "Short", "Normal", "Detailed" }, Array.IndexOf(lengths, s.Length), i => s.Length = lengths[i]), below: true);
        var maxTokens = new[] { 384, 768, 1536, 3072 };
        SettingsLine(ans, "Longest answer", "Where an answer is cut off (you can ask it to continue).", SettingsChips(new[] { "Short", "Medium", "Long", "Very long" }, Nearest(maxTokens.Select(x => (double)x).ToArray(), s.MaxAnswerTokens), i => s.MaxAnswerTokens = maxTokens[i]), below: true);
        var temps = new[] { 0.2, 0.4, 0.8 };
        SettingsLine(ans, "Style", "Precise sticks closest to the sources; Creative varies more.", SettingsChips(new[] { "Precise", "Balanced", "Creative" }, Nearest(temps, s.Temperature), i => s.Temperature = temps[i]), below: true);
        SettingsLine(ans, "Suggest follow-up questions", "Up to three questions to click under each answer.", SettingsToggle(s.SuggestFollowUps, v => s.SuggestFollowUps = v));
        SettingsLine(ans, "Instructions", "Optional: how the assistant should always answer.", SettingsBox("Like “Answer briefly, in British English”", s.SystemPrompt, v => s.SystemPrompt = v, multiline: true), below: true);

        var presets = SettingsSection(body, "Prompt presets", "Ready-made requests in the question box's menu, and in Prompts (⇧⌘P) with many more ideas.");
        var list = new StackPanel();
        presets.Children.Add(list);
        void Render()
        {
            list.Children.Clear();
            var items = Presets;
            for (int i = 0; i < items.Count; i++)
            {
                int index = i;
                var p = items[i];
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6), MinHeight = 32 };
                var del = SmallButton(Glyph.Delete, null, "Delete " + p.Name);
                var edit = SmallButton(Glyph.Edit, null, "Edit " + p.Name);
                var down = SmallButton("\uE70D", null, "Move " + p.Name + " down");
                var up = SmallButton("\uE70E", null, "Move " + p.Name + " up");
                foreach (var b in new[] { del, edit, down, up }) { b.Margin = new Thickness(6, 0, 0, 0); b.Width = 44; DockPanel.SetDock(b, Dock.Right); }
                up.IsEnabled = i > 0; up.Opacity = i > 0 ? 1 : 0.3;
                down.IsEnabled = i < items.Count - 1; down.Opacity = i < items.Count - 1 ? 1 : 0.3;
                del.Click += async () =>
                {
                    if (!await Sheets.Confirm($"Delete “{p.Name}”?", "It's removed from the question box's presets menu.", "Delete", danger: true)) return;
                    SavePresets(PromptPresets.Remove(Presets, index));
                    Render();
                };
                edit.Click += async () => { if (await EditPreset(index)) Render(); };
                up.Click += () => { SavePresets(PromptPresets.Move(Presets, index, -1)); Render(); };
                down.Click += () => { SavePresets(PromptPresets.Move(Presets, index, 1)); Render(); };
                row.Children.Add(del);
                row.Children.Add(edit);
                row.Children.Add(down);
                row.Children.Add(up);
                var icon = Ui.Icon(p.Glyph, 16, Skin.AccentText);
                icon.Margin = new Thickness(0, 0, 12, 0);
                icon.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(Ui.Text(p.Name, 15, Skin.Text));
                var ins = Ui.Text(p.Instruction, 12.5, Skin.SubText);
                ins.TextTrimming = TextTrimming.CharacterEllipsis;
                text.Children.Add(ins);
                row.Children.Add(text);
                AutomationProperties.SetName(row, p.Name + ": " + p.Instruction);
                if (list.Children.Count > 0) list.Children.Add(new Border { Height = 1, Background = Skin.GlassStroke });
                list.Children.Add(row);
            }
            if (items.Count == 0) list.Children.Add(new Border { Padding = new Thickness(0, 10, 0, 10), Child = Ui.Text("No presets. Add one, or bring back the built-in ones.", 13.5, Skin.SubText, wrap: true) });
            var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
            var add = new GlassButton(Glyph.Add, "Add a preset") { Margin = new Thickness(0, 0, 8, 0) };
            add.Click += async () => { if (await EditPreset(-1)) Render(); };
            buttons.Children.Add(add);
            if (Prefs.Presets is not null)
            {
                var reset = new GlassButton(Glyph.Undo, "Restore the built-in presets");
                reset.Click += async () =>
                {
                    if (!await Sheets.Confirm("Restore the built-in presets?", "Your own presets and changes are removed.", "Restore")) return;
                    SavePresets(null);
                    Render();
                };
                buttons.Children.Add(reset);
            }
            list.Children.Add(buttons);
        }
        Render();
    }

    /// <summary>Adds (index -1) or edits a preset in a sheet over the settings. True when it was saved.</summary>
    async Task<bool> EditPreset(int index, PromptPreset? seed = null)
    {
        var items = Presets;
        var existing = index >= 0 && index < items.Count ? items[index] : seed;
        string[] glyphs = { PromptPresets.DefaultGlyph, "", "", "", "", "", "", "", "", "" };
        var result = await Sheets.Show<PromptPreset?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(index < 0 ? "New preset" : "Edit preset", "Write {language} (or any {word}) where you want to be asked for something first, like “Translate this into {language}:”."));
            var name = new GlassTextBox("Name, like “Make it formal”", existing?.Name ?? "", 16);
            AutomationProperties.SetName(name.Box, "Preset name");
            s.Children.Add(name);
            var instruction = new GlassTextBox("What to ask for, like “Rewrite this to sound formal:”", existing?.Instruction ?? "", 15) { Margin = new Thickness(0, 10, 0, 0) };
            instruction.Box.AcceptsReturn = true;
            instruction.Box.TextWrapping = TextWrapping.Wrap;
            instruction.Box.MinHeight = 90;
            instruction.Box.VerticalContentAlignment = VerticalAlignment.Top;
            AutomationProperties.SetName(instruction.Box, "Preset instruction");
            s.Children.Add(instruction);
            var iconLabel = Ui.Text("Icon", 13, Skin.SubText, FontWeights.SemiBold);
            iconLabel.Margin = new Thickness(0, 14, 0, 4);
            s.Children.Add(iconLabel);
            bool alone = existing?.Alone ?? false; var self = new DockPanel { Margin = new Thickness(0, 12, 0, 0), MinHeight = 36 }; var sw = SettingsToggle(alone, v => alone = v); AutomationProperties.SetName(sw, "It's a whole question"); sw.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(sw, Dock.Right); self.Children.Add(sw);
            var says = new StackPanel(); says.Children.Add(Ui.Text("It's a whole question", 15, Skin.Text)); says.Children.Add(Ui.Text("Off: it's applied to a text you typed or to the last answer.", 12.5, Skin.SubText, wrap: true)); self.Children.Add(says); s.Children.Insert(s.Children.IndexOf(iconLabel), self);
            string glyph = existing?.Glyph is { Length: > 0 } g ? g : PromptPresets.DefaultGlyph;
            var icons = new WrapPanel();
            var iconButtons = new List<GlassButton>();
            foreach (var gl in glyphs.Contains(glyph) ? glyphs : glyphs.Prepend(glyph))
            {
                var value = gl;
                var b = new GlassButton(gl, null, circle: true, glyphSize: 16) { Width = 34, Height = 34, MinWidth = 34, MinHeight = 34, Margin = new Thickness(0, 0, 8, 8) };
                AutomationProperties.SetName(b, "Icon " + (iconButtons.Count + 1));
                b.SetAccent(gl == glyph);
                b.Click += () => { glyph = value; foreach (var x in iconButtons) x.SetAccent(x == b); };
                iconButtons.Add(b);
                icons.Children.Add(b);
            }
            s.Children.Add(icons);
            var error = Ui.Text("", 13.5, Skin.Danger, wrap: true);
            error.Margin = new Thickness(0, 8, 0, 0);
            AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
            s.Children.Add(error);
            var cancel = new GlassButton(null, "Cancel");
            var save = new GlassButton(null, "Save", accent: true);
            cancel.Click += () => done(null);
            save.Click += () =>
            {
                var p = new PromptPreset(name.Text, instruction.Text, glyph) { Alone = alone };
                if (PromptPresets.Validate(p, Presets, index) is { } problem) { error.Text = problem; return; }
                done(p);
            };
            s.Children.Add(SheetHost.Buttons(cancel, save));
            name.Loaded += (_, _) => name.Box.Focus();
            return s;
        }, 560);
        if (result is null) return false;
        SavePresets(PromptPresets.Save(Presets, result, index));
        return true;
    }
}
