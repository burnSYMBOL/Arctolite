using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
using Avalonia.Input.Platform;

namespace Arctolite.UI.Apps.Translate;

/// <summary>Translating from any app: the shortcut, the small window it opens, the Services menu and, if wanted, the menu bar item that keeps them while the window is closed.</summary>
static class QuickTranslate
{
    static TranslateSettings S => TranslateApp.Settings; static TranslateWindow? _main; static QuickCard? _card; internal static QuickCard? Card => _card;
    /// <summary>⌃⇧T.</summary>
    public static readonly KeyCombo Usual = new(17, QuickKeys.Usual.Mods); public const string UsualName = "T";
    internal static KeyCombo Keys => S.QuickKey < 0 ? Usual : new(S.QuickKey, S.QuickMods); internal static string KeyLabel => S.QuickKey < 0 ? QuickKeys.Label(Usual, UsualName) : QuickKeys.Label(Keys, S.QuickKeyName);
    /// <summary>Why the shortcut doesn't work now.</summary>
    internal static string? Trouble { get; private set; }

    public static void Wire(TranslateWindow main)
    {
        _main = main; Linger.Wire(main, () => S.StayInMenuBar, Status, main.Resting); main.Opened += (_, _) => { Apply(); Selection.Serve(); }; main.Closed += (_, _) => { if (_main != main) return; _main = null; QuickKeys.Release(); _card?.Discard(); _card = null; };
    }
    public static void Apply()
    {
        Trouble = null; if (!S.QuickKeys) QuickKeys.Release(); else if (!QuickKeys.Take(Keys, () => _ = Pressed())) Trouble = $"{KeyLabel} is taken by another app. Choose other keys."; if (S.StayInMenuBar) Status(); else StatusItem.Remove();
    }
    static void Status() => StatusItem.Set("character.bubble", null, [new("Translate the Selection or Clipboard" + (S.QuickKeys && Trouble is null ? "   " + KeyLabel : ""), () => _ = Pressed()), new("Part of the Screen…", () => { if (_main is { } m) _ = ScreenTranslate.Start(m); }), new("-"), new("Open Arctolite Translate", Linger.Show)]);

    /// <summary>The shortcut: what is selected, or else what is on the clipboard.</summary>
    internal static async Task Pressed()
    {
        if (_card is { IsVisible: true }) { _card.HideCard(); return; } if (_main is not { } m) return; int app = Front.App(); var t = S.ReadSelection ? await Selection.Read(app) : null; bool picked = t is not null; if (t is null) try { t = await (m.Clipboard?.TryGetTextAsync() ?? Task.FromResult<string?>(null)); } catch (Exception e) { Log.Info("Clipboard: " + e.GetType().Name); } Open(t ?? "", app, picked);
    }
    /// <summary>A text handed over by another app (the Services menu).</summary>
    public static void Show(string text) => Open(text, Front.App(), true);
    static void Open(string text, int app, bool picked)
    {
        if (_main is not { } m) return; if (_card is { } old && old.Stale) { old.Discard(); _card = null; } (_card ??= new QuickCard(m)).ShowCard(text, app, picked);
    }
}

/// <summary>The small window: the text, its translation, and what to do with it. It closes when you click elsewhere or press Esc.</summary>
sealed class QuickCard : Window
{
    protected override Type StyleKeyOverride => typeof(Window); static TranslateSettings S => TranslateApp.Settings;
    readonly TranslateWindow _main; readonly AppPalette P = AppPalette.For(S.Look); readonly TextBox _in, _out; readonly TextBlock _title, _status; readonly WrapPanel _to = new() { Margin = new Thickness(4, 0, 0, 2) }; readonly GlassButton _replace, _speak, _get, _open, _copy; readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(400) }; readonly LongText _long = new();
    int _app, _run; bool _picked, _closing; string _target = "", _from = ""; internal string Result => _out.Text ?? ""; internal string Said => _status.Text ?? "";
    internal bool Stale => P.Look != AppPalette.For(S.Look).Look;

    public QuickCard(TranslateWindow main)
    {
        _main = main; Title = "Quick translation"; WindowDecorations = WindowDecorations.None; Background = Brushes.Transparent; TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; CanResize = false; ShowInTaskbar = false; Topmost = true; SizeToContent = SizeToContent.Height; Width = 690; FontFamily = Skin.UiFont; WindowStartupLocation = WindowStartupLocation.Manual; RequestedThemeVariant = P.IsLight ? Avalonia.Styling.ThemeVariant.Light : Avalonia.Styling.ThemeVariant.Dark;
        var s = new StackPanel(); Content = new Border { CornerRadius = new CornerRadius(20), Background = P.Bar, BorderBrush = P.IsLight ? new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), Padding = new Thickness(14, 10), Margin = new Thickness(30, 16, 30, 44), BoxShadow = Ui.Shadow(30, 10, 0x70), Child = s };
        var head = new DockPanel(); var x = Round(Glyph.Close, "Close", () => HideCard()); DockPanel.SetDock(x, Dock.Right); head.Children.Add(x); _title = Ui.Text("", 13, P.SubText, FontWeight.SemiBold); _title.VerticalAlignment = VerticalAlignment.Center; _title.Margin = new Thickness(4, 0, 0, 0); head.Children.Add(_title); s.Children.Add(head);
        _in = Box("Type or paste a text", 15, P.Text, 110); AutomationProperties.SetName(_in, "Text to translate"); s.Children.Add(_in); s.Children.Add(new Border { Height = 1, Background = P.Line, Margin = new Thickness(4, 8, 4, 6) }); s.Children.Add(_to);
        _out = Box("", 18, P.AccentInk, 300); _out.IsReadOnly = true; AutomationProperties.SetName(_out, "Translation"); s.Children.Add(_out); _status = Ui.Text("", 13, P.SubText, wrap: true); _status.Margin = new Thickness(6, 4, 6, 2); AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite); s.Children.Add(_status);
        var b = new WrapPanel { Margin = new Thickness(2, 8, 0, 2) }; GlassButton Wide(string g, string t, Action act, bool accent = false) { var n = new GlassButton(g, t, accent: accent, glyphSize: 13) { Margin = new Thickness(0, 0, 8, 4), MinHeight = 36 }; if (!accent) { n.SetRest(P.Card); n.SetForeground(P.Text); } n.Click += act; b.Children.Add(n); return n; }
        _replace = Wide("sf:arrow.left.arrow.right", "Replace", () => _ = Replace(), true); _copy = Wide(Glyph.Copy, "Copy", () => _ = Copy()); _speak = Wide(Glyph.Volume, "Read aloud", () => _main.SayQuick(Result, _target)); _get = Wide(Glyph.Download, "Get the language", OpenMain); _open = Wide("sf:macwindow", "Open in Translate", OpenMain); s.Children.Add(b);
        _in.TextChanged += (_, _) => { _soon.Stop(); _soon.Start(); }; _soon.Tick += (_, _) => { _soon.Stop(); _ = Run(); };
        this.OnPreviewKeyDown((_, e) => { if (e.Key == Key.Escape || e.Key == Key.W && e.KeyModifiers == KeyModifiers.Meta) { e.Handled = true; HideCard(); } else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Meta) { e.Handled = true; _ = Replace(); } });
        Deactivated += (_, _) => { if (IsVisible && !MacApp.Headless) HideCard(back: false); }; Closing += (_, e) => { if (!_closing && e.CloseReason is not (WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)) { e.Cancel = true; HideCard(); } }; Closed += (_, _) => _soon.Stop();
    }
    TextBox Box(string hint, double size, IBrush ink, double most) => new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Classes = { "plain" }, Foreground = ink, CaretBrush = P.Text, PlaceholderText = hint, PlaceholderForeground = P.SubText, FontFamily = Skin.UiFont, FontSize = Skin.Fs(size), SelectionBrush = Skin.AccentSoft, Padding = new Thickness(4, 6), MaxHeight = most, MaxLength = LongText.Most, MinHeight = 0 };
    GlassButton Round(string g, string name, Action act) { var b = new GlassButton(g, null, circle: true, glyphSize: 13) { Width = 36, Height = 36, MinWidth = 36, MinHeight = 36 }; b.SetRest(Brushes.Transparent); b.SetForeground(P.SubText); b.ToolTip = name; AutomationProperties.SetName(b, name); b.Click += act; return b; }

    internal void ShowCard(string text, int app, bool picked)
    {
        _app = app; _picked = picked; _target = S.To; _from = ""; _out.Text = ""; if (text.Length > LongText.Most) text = text[..LongText.Most]; _in.Text = text.Trim(); _soon.Stop(); _replace.IsVisible = picked; bool can = Selection.Allowed(); _replace.Text = can ? "Replace" : "Copy and go back"; _replace.ToolTip = can ? "Puts the translation in place of the selection (⌘Return)" : "The other app comes back with the translation on the clipboard: press ⌘V there. In Settings, Translate can be allowed to do that itself.";
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is { } sc) { var a = sc.WorkingArea; Position = new PixelPoint(a.X + (int)(a.Width - Width * sc.Scaling) / 2, a.Y + (int)(a.Height * 0.14)); } if (!IsVisible) { Show(); Front.Float(this); } Activate(); _in.Focus(); _in.CaretIndex = _in.Text!.Length; _ = Run();
    }
    internal void HideCard(bool back = true) { if (!IsVisible) return; _run++; _main.HushQuick(); Hide(); _in.Text = ""; _out.Text = ""; _soon.Stop(); if (back) Front.Back(_app); }
    internal void Discard() { _closing = true; _run++; Close(); }

    /// <summary>The languages one click away: what was used lately and is downloaded.</summary>
    void ShowTargets()
    {
        _to.Children.Clear(); var here = TranslateApp.Store.InstalledLanguages().Append(TranslateLanguages.Pivot).ToHashSet(); foreach (var c in new[] { _target, S.To }.Concat(S.Recent).Append(TranslateLanguages.Pivot).Concat(here.OrderBy(TranslateLanguages.Name)).Where(c => c is { Length: > 0 } && c != _from && (here.Contains(c) || c == _target)).Distinct().Take(5).OrderBy(TranslateLanguages.Name)) { var b = new GlassButton(null, TranslateLanguages.Name(c)) { MinHeight = 36, Margin = new Thickness(0, 0, 6, 4) }; if (c == _target) { b.SetRest(Skin.AccentSoft); AutomationProperties.SetItemStatus(b, "Selected"); } else b.SetRest(Brushes.Transparent); b.SetForeground(P.Text); AutomationProperties.SetName(b, "Into " + TranslateLanguages.Name(c)); b.Click += () => { _target = c; S.To = c; TranslateApp.Remember(c); TranslateApp.SaveSettings(); _ = Run(); }; _to.Children.Add(b); }
    }
    void Say(string t, bool get = false) { _status.Text = t; _status.IsVisible = t.Length > 0; _get.IsVisible = get; _open.IsVisible = !get; _replace.IsEnabled = _copy.IsEnabled = _speak.IsEnabled = Result.Length > 0; _out.IsVisible = Result.Length > 0; }

    async Task Run()
    {
        int run = ++_run; var text = (_in.Text ?? "").Trim(); if (text.Length == 0) { _title.Text = "Quick translation"; _out.Text = ""; _from = ""; ShowTargets(); Say(_picked ? "" : "There's no text on the clipboard. Copy something first, or type it here."); return; }
        var from = TranslateRunner.SourceFor(text, TranslateApp.Detect); if (from is null) { _title.Text = "Quick translation"; _out.Text = ""; ShowTargets(); Say("Couldn't tell which language this is. Open it in Translate and choose there."); return; }
        // A text that is in your language already goes the other way.
        if (from == _target) _target = new[] { TranslateApp.HomeLanguage }.Concat(S.Recent).Append(TranslateLanguages.Pivot).Concat(TranslateApp.Store.InstalledLanguages()).FirstOrDefault(c => c != from) ?? _target; _from = from; _title.Text = TranslateLanguages.Name(from) + " → " + TranslateLanguages.Name(_target) + (_picked ? "" : " · from the clipboard"); ShowTargets(); if (from == _target) { _out.Text = text; Say(""); return; }
        var plan = PairPlanner.Plan(TranslateApp.Catalog, from, _target, TranslateApp.IsInstalled); if (!plan.CanRun) { _out.Text = ""; Say(TranslateApp.Catalog.IsEmpty ? "No languages are downloaded yet." : plan.Message, true); return; } var legs = plan.Legs.Select(l => TranslateApp.Store.Installed(l.Key)).ToList(); if (legs.Any(l => l is null)) { _out.Text = ""; Say(plan.Message, true); return; }
        Say("Translating…"); try { var r = await _long.Translate(text, from + _target + Glossary.Version, t => _main.Translate(legs!, t), (sofar, k) => { if (run != _run) return false; _out.Text = sofar; if (k < 1) Say($"Translating… {k:P0}"); return true; }); if (run != _run || r is null) return; _out.FlowDirection = TextFlow.Of(r); _out.Text = r; Say(""); TranslateApp.Remember(_target); if (S.KeepQuick && text.Length <= TranslateHistory.MaxText) { TranslateApp.History.Add(from, _target, text, r, DateTime.Now); TranslateApp.SaveHistory(); } }
        catch (Exception e) when (run == _run) { Log.Warn("Quick translation: " + e.GetType().Name); _out.Text = ""; Say("Couldn't translate this. " + (e is TranslateEngineException ? e.Message : "Try again.")); } catch (Exception) { }
    }
    async Task Copy() { if (Result.Length == 0) return; try { await Ui.Copy(this, Result); Say("Copied."); } catch (Exception e) { Say("Couldn't copy: " + e.Message); } }
    async Task Replace()
    {
        var r = Result; if (r.Length == 0) return; if (!_picked) { await Copy(); return; } if (Selection.Allowed()) { HideCard(back: false); await Selection.Paste(_app, r); } else { await Copy(); HideCard(); }
    }
    void OpenMain() { var t = _in.Text ?? ""; HideCard(back: false); Linger.Show(); _main.Activate(); _main.TranslateText(t); }
}
