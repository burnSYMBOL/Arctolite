using Arctolite.Services;
using Arctolite.UI.Apps;

namespace Arctolite.UI;

/// <summary>
/// A small bar over whatever app you're in, for one line of text: what was understood shows under it while you type,
/// Return takes it, Esc or a click elsewhere puts it away. Opened by a shortcut (<see cref="QuickKeys"/>) or a menu.
/// </summary>
public sealed class QuickBar : Window
{
    protected override Type StyleKeyOverride => typeof(Window);
    static QuickBar? _now; int _before; readonly TextBlock _hint; readonly Func<string, string?> _understood; readonly Func<string, string?> _take; readonly string _miss; bool _leaving, _took;
    public static QuickBar? Now => _now;
    public GlassTextBox Field { get; }
    public string Hint => _hint.Text ?? "";

    /// <param name="understood">What a line means, in words (null: nothing to say).</param>
    /// <param name="take">Takes the line; returns what to say about it ("Added to Shopping"), or null when it couldn't.</param>
    /// <param name="verb">What the button does, for VoiceOver.</param>
    /// <param name="miss">Said when a line couldn't be taken.</param>
    public static QuickBar Open(AppLook look, string symbol, string placeholder, Func<string, string?> understood, Func<string, string?> take, string verb = "Add", string miss = "That couldn't be added.")
    {
        if (_now is { } old) { if (old.IsVisible) { old.Activate(); return old; } old.Away(false); }
        var b = _now = new QuickBar(look, symbol, placeholder, understood, take, verb, miss); b.Bring(); return b;
    }
    /// <summary>The shortcut pressed again puts it away.</summary>
    public static bool Dismiss() { if (_now is not { IsVisible: true } b) return false; b.Away(); return true; }

    QuickBar(AppLook look, string symbol, string placeholder, Func<string, string?> understood, Func<string, string?> take, string verb, string miss)
    {
        _understood = understood; _take = take; _miss = miss; var p = AppPalette.For(look); Title = placeholder; WindowDecorations = WindowDecorations.None; Background = Brushes.Transparent; TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; CanResize = false; ShowInTaskbar = false; Topmost = true; ShowActivated = true;
        SizeToContent = SizeToContent.Height; Width = 640; FontFamily = Skin.UiFont; RequestedThemeVariant = p.IsLight ? Avalonia.Styling.ThemeVariant.Light : Avalonia.Styling.ThemeVariant.Dark; WindowStartupLocation = WindowStartupLocation.Manual;
        Field = new GlassTextBox(placeholder); Field.Box.Classes.Add("plain"); Field.Box.FontSize = Skin.Fs(18); Field.Box.Foreground = p.Text; Field.Box.CaretBrush = p.Text; Field.Box.PlaceholderForeground = p.SubText; Field.Box.Padding = new Thickness(4, 8);
        _hint = Ui.Text("", 13, p.SubText, wrap: true); _hint.Margin = new Thickness(46, 0, 12, 8); _hint.IsVisible = false; AutomationProperties.SetLiveSetting(_hint, AutomationLiveSetting.Polite);
        var icon = Ui.Icon("sf:" + symbol, 18, p.AccentText); icon.Margin = new Thickness(12, 0, 8, 0); var row = new DockPanel { MinHeight = 46 }; DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon);
        var add = new GlassButton("sf:arrow.up", null, accent: true, circle: true, glyphSize: 15) { Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(add, verb); add.Click += Take; DockPanel.SetDock(add, Dock.Right); row.Children.Add(add); row.Children.Add(Field);
        var stack = new StackPanel(); stack.Children.Add(row); stack.Children.Add(_hint);
        Content = new Border { CornerRadius = new CornerRadius(20), Background = p.Bar, BorderBrush = p.Line, BorderThickness = new Thickness(1), Padding = new Thickness(6), Margin = new Thickness(30, 16, 30, 44), BoxShadow = Ui.Shadow(30, 10, 0x70), Child = stack };
        Field.Box.TextChanged += (_, _) => { if (Field.Text.Trim() is { Length: > 0 } t) { _took = false; Say(_understood(t)); } else if (!_took) Say(null); }; // comes a moment after the field was emptied: what was said stays
        this.OnPreviewKeyDown((_, e) => { if (e.Key == Key.Escape || e.Key == Key.W && e.KeyModifiers == KeyModifiers.Meta) { e.Handled = true; Away(); } else if (e.Key == Key.Enter) { e.Handled = true; Take(); } });
        Deactivated += (_, _) => { if (IsVisible && !MacApp.Headless) Away(false); }; Closed += (_, _) => { if (_now == this) _now = null; };
    }
    void Say(string? t) { _hint.Text = t ?? ""; _hint.IsVisible = !string.IsNullOrEmpty(t); }
    void Take() { if (Field.Text.Trim() is not { Length: > 0 } t) return; if (_take(t) is not { } said) { Say(_miss); return; } _took = true; Field.Text = ""; Say(said); DispatcherTimer.RunOnce(() => { if (Field.Text.Length == 0) Away(); }, TimeSpan.FromSeconds(1.2)); }
    void Bring()
    {
        _before = Front.App(); if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is { } s) { var a = s.WorkingArea; Position = new PixelPoint(a.X + (int)(a.Width - Width * s.Scaling) / 2, a.Y + (int)(a.Height * 0.16)); }
        Show(); Front.Float(this); Activate(); Field.Box.Focus();
    }
    /// <param name="back">The app you were in gets the keyboard again.</param>
    void Away(bool back = true) { if (_leaving) return; _leaving = true; if (_now == this) _now = null; Close(); if (back) Front.Back(_before); }
}

/// <summary>A sheet that waits for the keys of a new shortcut.</summary>
public static class ShortcutSheet
{
    /// <summary>The keys and the last one's name, or null when cancelled. Give the old shortcut back first (<see cref="QuickKeys.Release"/>), and take one again afterwards.</summary>
    public static Task<(KeyCombo Keys, string Name)?> Ask(SheetHost sheets, KeyCombo now, string name, KeyCombo usual, string usualName) => sheets.Show<(KeyCombo Keys, string Name)?>(done =>
    {
        var s = new StackPanel(); s.Children.Add(SheetHost.Header("Press the new keys", "Hold ⌃, ⌥, ⇧ or ⌘ and press a key.")); var shown = Ui.Text(QuickKeys.Label(now, name), 24, Skin.SubText, FontWeight.SemiBold); shown.HorizontalAlignment = HorizontalAlignment.Center;
        var field = new Border { Child = shown, Focusable = true, Background = Skin.GlassFill, BorderBrush = Skin.AccentInk, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(14), Padding = new Thickness(20, 18) }; AutomationProperties.SetName(field, "New shortcut");
        var why = Ui.Text("", 13, Skin.Danger, wrap: true); why.Margin = new Thickness(2, 8, 0, 0); why.IsVisible = false; s.Children.Add(field); s.Children.Add(why); (KeyCombo Keys, string Name)? got = null;
        var use = new GlassButton(null, "Use these keys", accent: true) { IsEnabled = false }; use.Click += () => done(got); var std = new GlassButton(null, "Default (" + QuickKeys.Label(usual, usualName) + ")"); std.Click += () => done((usual, usualName)); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null);
        field.KeyDown += (_, e) => { if (e.Key is Key.Tab or Key.Escape || QuickKeys.From(e) is not { } k) return; e.Handled = true; var bad = QuickKeys.Problem(k.Keys, k.Name); shown.Text = QuickKeys.Label(k.Keys, k.Name); shown.Foreground = bad is null ? Skin.Text : Skin.SubText; why.Text = bad ?? ""; why.IsVisible = bad is not null; got = bad is null ? k : null; use.IsEnabled = got is not null; };
        s.Children.Add(SheetHost.Buttons(std, no, use)); field.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => field.Focus(), DispatcherPriority.Input); return s;
    }, 480);
}
