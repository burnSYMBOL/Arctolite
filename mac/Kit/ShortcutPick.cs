

namespace Arctolite.UI;

/// <summary>Asks for the keys of a shortcut that works in every app (<see cref="QuickKeys"/>), and says why some can't be used.</summary>
public static class ShortcutPick
{
    /// <param name="now">The keys as they are, in words.</param>
    /// <returns>Null: cancelled. The caller takes its keys again (<see cref="QuickKeys.Take"/>) either way: they're let go here, so they can be pressed.</returns>
    public static Task<(KeyCombo Keys, string Name)?> Ask(SheetHost sheets, string now)
    {
        QuickKeys.Release();
        return sheets.Show<(KeyCombo Keys, string Name)?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Press the new keys", "Hold ⌃, ⌥, ⇧ or ⌘ and press a key."));
            var shown = Ui.Text(now, 24, Skin.SubText, FontWeight.SemiBold); shown.HorizontalAlignment = HorizontalAlignment.Center;
            var field = new Border { Child = shown, Focusable = true, Background = Skin.GlassFill, BorderBrush = Skin.AccentInk, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(14), Padding = new Thickness(20, 18) }; AutomationProperties.SetName(field, "New shortcut");
            var why = Ui.Text("", 13, Skin.SubText, wrap: true); why.Margin = new Thickness(0, 10, 0, 0); why.IsVisible = false; s.Children.Add(field); s.Children.Add(why);
            (KeyCombo Keys, string Name)? keys = null; var use = new GlassButton(null, "Use These Keys", accent: true) { IsEnabled = false }; use.Click += () => done(keys); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null);
            field.KeyDown += (_, e) =>
            {
                if (e.Key is Key.Tab or Key.Escape || QuickKeys.From(e) is not { } k) return; e.Handled = true; var trouble = QuickKeys.Problem(k.Keys, k.Name); shown.Text = QuickKeys.Label(k.Keys, k.Name); shown.Foreground = trouble is null ? Skin.Text : Skin.SubText;
                why.Text = trouble ?? ""; why.IsVisible = trouble is not null; keys = trouble is null ? k : null; use.IsEnabled = keys is not null;
            };
            s.Children.Add(SheetHost.Buttons(no, use)); field.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => field.Focus(), DispatcherPriority.Input); return s;
        }, 460);
    }
}
