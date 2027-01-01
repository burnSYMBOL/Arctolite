namespace Arctolite.UI;

/// <summary>"Press the new keys": the sheet that asks for a shortcut for <see cref="QuickKeys"/>.</summary>
public static class KeySheet
{
    /// <summary>Null: cancelled. Release the old keys first, and take them again afterwards.</summary>
    public static Task<(KeyCombo Keys, string Name)?> Ask(SheetHost sheets, string now, KeyCombo usual, string usualName) => sheets.Show<(KeyCombo Keys, string Name)?>(done =>
    {
        var s = new StackPanel(); s.Children.Add(SheetHost.Header("Press the new keys", "Hold ⌃, ⌥, ⇧ or ⌘ and press a key.")); var shown = Ui.Text(now, 24, Skin.SubText, FontWeight.SemiBold); shown.HorizontalAlignment = HorizontalAlignment.Center;
        var field = new Border { Child = shown, Focusable = true, Background = Skin.GlassFill, BorderBrush = Skin.AccentInk, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(14), Padding = new Thickness(20, 18) }; AutomationProperties.SetName(field, "New shortcut"); var why = Ui.Text("", 13, Skin.SubText, wrap: true); why.Margin = new Thickness(0, 10, 0, 0); why.IsVisible = false; s.Children.Add(field); s.Children.Add(why);
        (KeyCombo Keys, string Name)? got = null; var use = new GlassButton(null, "Use these keys", accent: true) { IsEnabled = false }; use.Click += () => done(got); var std = new GlassButton(null, "Default (" + QuickKeys.Label(usual, usualName) + ")"); std.Click += () => done((usual, usualName)); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null);
        field.KeyDown += (_, e) => { if (e.Key == Key.Tab || QuickKeys.From(e) is not { } k) return; e.Handled = true; var trouble = QuickKeys.Problem(k.Keys, k.Name); shown.Text = QuickKeys.Label(k.Keys, k.Name); shown.Foreground = trouble is null ? Skin.Text : Skin.SubText; why.Text = trouble ?? ""; why.IsVisible = trouble is not null; got = trouble is null ? k : null; use.IsEnabled = got is not null; };
        s.Children.Add(SheetHost.Buttons(std, no, use)); field.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => field.Focus(), DispatcherPriority.Input); return s;
    }, 480);
}
