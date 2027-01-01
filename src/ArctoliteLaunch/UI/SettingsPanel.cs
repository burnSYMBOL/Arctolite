using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Icons;
using Arctolite.Core.Install;
using Arctolite.Core.Search;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.ViewModels;

namespace Arctolite.UI;

/// <summary>What the settings panel needs from the launcher window.</summary>
public interface ILauncherHost
{
    LauncherViewModel Vm { get; }
    SheetHost Sheets { get; }
    void OpenArctoliteFiles(string? path);
    void OpenArctolitePlayer(IReadOnlyList<string>? files);
    void OpenArctolitePhotos(string? file);
    void OpenArctoliteBrowser(string? url);
    WidgetManager Widgets { get; }
    Window OwnerWindow { get; }
    string? HotkeyError { get; }
    double LastOpenMs { get; }
    Task RescanAsync();
    void Toast(string message);
    void OpenPath(string path);
    void OpenUri(string uri);
    Task EditShortcut(Core.Models.AppEntry? existing);
    Task BrowseLibrary();
    Task CaptureHotkey();
    Task CaptureSwitcherHotkey();
    Task CaptureCenterHotkey();
    void AddGlassCenterShortcut();
    void OpenSwitcher();
    Task AddDockStack();
    Task QuickCustomize();
    Task ShowPageManager();
    Task SortApps();
    Task<string?> PickFile(string filter, string title);
    Task<string?> PickFolder(string title);
    Task<string?> SaveFile(string filter, string defaultName);
    void InstallForUser();
    void Uninstall();
    Task ResetEverything();
    Task ResetLayout();
    Task AddApps();
    /// <summary>Runs any pending taskbar pin guide (after first run or install).</summary>
    void ContinuePinning();
    Task PinToTaskbar(bool startToo = false);
    /// <summary>Locked and hidden apps (Windows Hello or PIN).</summary>
    AppLock Lock { get; }
}

/// <summary>
/// Touch-friendly settings sheet that slides over the launcher so changes preview live behind it.
/// Every control writes straight to <see cref="AppSettings"/> and calls <see cref="DataService.SettingsUpdated"/>.
/// </summary>
public sealed partial class SettingsPanel : Grid
{
    readonly ILauncherHost _host;
    readonly Border _sheet;
    readonly TranslateTransform _slide = new();
    readonly StackPanel _nav = new() { Margin = new Thickness(10, 12, 10, 12) };
    StackPanel _page = new() { Margin = new Thickness(28, 8, 28, 40) }; // swapped for a scratch panel while the search index is built
    readonly ScrollViewer _pageScroll;
    readonly TextBlock _title;
    readonly Dictionary<string, GlassButton> _navButtons = new();
    string _current = "General";

    public bool IsOpen => Visibility == Visibility.Visible;
    public event Action? Closed;
    /// <summary>The sliding panel itself (the interactive tutorial keeps its bubble beside it).</summary>
    public FrameworkElement Sheet => _sheet;
    /// <summary>A category's button in the list on the left (the tutorial's demo points at it), or null.</summary>
    public FrameworkElement? NavButton(string category) => _navButtons.GetValueOrDefault(category);
    /// <summary>Shows a category, as tapping its button does (the tutorial's demo).</summary>
    public void Show(string category) { if (IsOpen && _navButtons.ContainsKey(category)) ShowCategory(category); }

    DataService Data => _host.Vm.Data;
    AppSettings S => Data.Settings;

    static readonly (string name, string glyph)[] Categories =
    {
        ("General", Glyph.Settings), ("Appearance", Glyph.Personalize), ("Layout", Glyph.Layout), ("Dock and window bar", Glyph.Dock), ("Icons", Glyph.Apps),
        ("Wallpaper", Glyph.Picture), ("Animations", Glyph.Play), ("Touch & touchpad", Glyph.Touch), ("Keyboard shortcuts", Glyph.Keyboard),
        ("Application management", Glyph.Library), ("Display and scaling", Glyph.Monitor), ("Startup behavior", Glyph.Power),
        ("Performance", Glyph.Speed), ("Accessibility", Glyph.Accessibility), ("Notifications", "\uEA8F"), ("Control Center", Glyph.Center), ("Privacy", Glyph.Shield), ("Backup and restore", Glyph.Download), ("Default apps", Glyph.Apps), ("Advanced", Glyph.Repair), ("About", Glyph.Info),
    };

    public SettingsPanel(ILauncherHost host)
    {
        _host = host;
        Visibility = Visibility.Collapsed;
        var catcher = new System.Windows.Shapes.Rectangle { Fill = Brushes.Transparent };
        catcher.MouseDown += (_, e) => { e.Handled = true; Close(); };
        catcher.TouchDown += (_, e) => { e.Handled = true; Close(); };
        Children.Add(catcher);

        _sheet = Ui.Glass(0);
        _sheet.CornerRadius = new CornerRadius(28, 0, 0, 28);
        _sheet.HorizontalAlignment = HorizontalAlignment.Right;
        _sheet.RenderTransform = _slide;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var navScroll = new ScrollViewer { Content = _nav, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningMode = PanningMode.VerticalOnly };
        // Search at the top of the list of pages (SettingsPanel.Search.cs).
        var left = new DockPanel();
        var searchBox = BuildSearchBox();
        DockPanel.SetDock(searchBox, Dock.Top);
        left.Children.Add(searchBox);
        left.Children.Add(navScroll);
        grid.Children.Add(left);
        var head = new DockPanel { Margin = new Thickness(28, 22, 18, 6) };
        var close = new GlassButton(Glyph.Close, null, circle: true);
        AutomationProperties.SetName(close, "Close settings");
        close.Click += Close;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        _title = Ui.Text("Settings", 28, Theme.Text, FontWeights.SemiBold);
        _title.FontFamily = Theme.DisplayFont;
        head.Children.Add(_title);
        _pageScroll = new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        var right = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        right.Children.Add(head);
        right.Children.Add(_pageScroll);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        _sheet.Child = grid;
        Children.Add(_sheet);

        foreach (var (name, glyph) in Categories)
        {
            var b = new GlassButton(glyph, name, glyphSize: 16) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 2, 0, 2), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            var n = name;
            b.Click += () => { if (Searching) ClearSearch(show: false); ShowCategory(n); };
            _navButtons[name] = b;
            _nav.Children.Add(b);
        }
        SizeChanged += (_, _) => Size();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _host.Sheets.IsOpen) return;
            e.Handled = true;
            if (Searching) ClearSearch(); else Close();
        };
    }

    void Size()
    {
        double host = (Parent as FrameworkElement)?.ActualWidth is > 0 and var pw ? pw : ActualWidth;
        double w = host < 1000 ? host : Math.Min(900, Math.Max(760, host * 0.6));
        _sheet.Width = w;
        _sheet.CornerRadius = host < 1000 ? new CornerRadius(0) : new CornerRadius(28, 0, 0, 28);
    }

    public void Open(string? category = null)
    {
        Visibility = Visibility.Visible;
        Size();
        if (Searching) ClearSearch(show: false);
        ShowCategory(category ?? _current);
        UpdateLayout();
        Anim.Set(_slide, TranslateTransform.XProperty, _sheet.ActualWidth > 0 ? _sheet.ActualWidth : 800);
        Anim.To(_slide, TranslateTransform.XProperty, 0, 340, Anim.Decelerate);
        _navButtons[_current].Focus();
    }

    public void Close()
    {
        if (!IsOpen) return;
        Anim.To(_slide, TranslateTransform.XProperty, Math.Max(400, _sheet.ActualWidth), 240, Anim.EaseIn, () =>
        {
            Visibility = Visibility.Collapsed;
            Closed?.Invoke();
        });
    }

    public void Refresh()
    {
        if (!IsOpen) return;
        if (Searching) { InvalidateIndex(); ShowResults(); return; }
        ShowCategory(_current, keepScroll: true);
    }

    void ShowCategory(string name, bool keepScroll = false)
    {
        double offset = keepScroll ? _pageScroll.VerticalOffset : 0;
        _current = name;
        _title.Text = name;
        foreach (var kv in _navButtons) kv.Value.SetAccent(kv.Key == name);
        _page.Children.Clear();
        _targets.Clear();
        InvalidateIndex(); // the page may show other rows now (a switch shows or hides some)
        BuildCategory(name);
        _pageScroll.ScrollToVerticalOffset(offset);
    }

    /// <summary>Builds a page's rows into <see cref="_page"/> (the real page, or the scratch one while indexing).</summary>
    void BuildCategory(string name)
    {
        switch (name)
        {
            case "General": General(); break;
            case "Appearance": Appearance(); break;
            case "Dock and window bar": DockAndBar(); break;
            case "Layout": LayoutPage(); break;
            case "Icons": Icons(); break;
            case "Wallpaper": Wallpaper(); break;
            case "Animations": Animations(); break;
            case "Touch & touchpad": Gestures(); break;
            case "Keyboard shortcuts": KeyboardPage(); break;
            case "Application management": Apps(); break;
            case "Display and scaling": Display(); break;
            case "Startup behavior": Startup(); break;
            case "Performance": Performance(); break;
            case "Accessibility": Accessibility(); break;
            case "Notifications": NotificationsPage(); break;
            case "Control Center": CenterColorsPage(); break;
            case "Privacy": Privacy(); break;
            case "Backup and restore": Backup(); break;
            case "Default apps": DefaultAppsPage(); break;
            case "Advanced": Advanced(); break;
            case "About": About(); break;
        }
    }

    // ───────────────────────────── builders ─────────────────────────────

    void Changed() => Data.SettingsUpdated();

    /// <summary>What a look chooser's choices are called, for search.</summary>
    static readonly string[] LookKeywords = { "Light", "Dark", "OLED black", "Auto", "Match Windows", "theme", "look" };

    void Section(string title)
    {
        var t = Ui.Text(title.ToUpperInvariant(), 12, Theme.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(4, _page.Children.Count == 0 ? 6 : 26, 0, 8);
        _page.Children.Add(t);
        Register(SettingsEntryKind.Section, title, null, t);
    }

    Grid Row(string label, string? description, FrameworkElement control, bool stacked = false, IReadOnlyList<string>? keywords = null)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        var card = new GlassPanel { SampleBackdrop = false, Background = Theme.GlassFill, CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 10, 14, 10), BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1) };
        var inner = new Grid();
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text(label, 15, Theme.Text, wrap: true));
        if (description is not null)
        {
            var d = Ui.Text(description, 12.5, Theme.SubText, wrap: true);
            d.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(d);
        }
        AutomationProperties.SetName(control, label);
        if (stacked)
        {
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            control.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(control, 1);
        }
        else
        {
            inner.ColumnDefinitions.Add(new ColumnDefinition());
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(control, 1);
            control.VerticalAlignment = VerticalAlignment.Center;
            control.Margin = new Thickness(16, 0, 0, 0);
        }
        inner.Children.Add(text);
        inner.Children.Add(control);
        card.Child = inner;
        g.Children.Add(card);
        _page.Children.Add(g);
        Register(SettingsEntryKind.Row, label, description, g, keywords);
        return g;
    }

    void Toggle(string label, string? desc, Func<bool> get, Action<bool> set)
    {
        var t = new ToggleSwitch(get());
        t.Toggled += v => { set(v); Changed(); };
        Row(label, desc, t);
    }

    void Slider(string label, double min, double max, double step, Func<double> get, Action<double> set, Func<double, string> fmt, string? desc = null)
    {
        var panel = new DockPanel();
        var value = Ui.Text(fmt(get()), 14, Theme.SubText);
        value.Width = 70;
        value.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(value, Dock.Right);
        var s = new GlassSlider(min, max, get(), step);
        s.ValueChanged += v => { value.Text = fmt(v); set(v); Changed(); };
        panel.Children.Add(value);
        panel.Children.Add(s);
        Row(label, desc, panel, stacked: true);
    }

    void Choice<T>(string label, string? desc, (T value, string text)[] options, Func<T> get, Action<T> set, bool rerender = false, IReadOnlyList<string>? keywords = null) where T : struct
    {
        var cur = Array.FindIndex(options, o => EqualityComparer<T>.Default.Equals(o.value, get()));
        var chips = new ChoiceChips(options.Select(o => o.text).ToList(), Math.Max(0, cur));
        chips.SelectionChanged += i =>
        {
            set(options[i].value);
            Changed();
            if (rerender) Dispatcher.BeginInvoke(() => Refresh());
        };
        // The choices' names are searchable too ("OLED", "Pill", "Glow").
        Row(label, desc, chips, stacked: true, keywords: options.Select(o => o.text).Concat(keywords ?? Array.Empty<string>()).ToList());
    }

    void ColorRow(string label, Func<string> get, Action<string> set)
    {
        var p = new ColorPicker(get());
        p.ColorChanged += c => { set(c); Changed(); };
        Row(label, null, p, stacked: true);
    }

    void Button(string label, string? desc, string glyph, string buttonText, Func<Task> action, bool danger = false, IReadOnlyList<string>? keywords = null)
    {
        var b = new GlassButton(glyph, buttonText, danger: danger, glyphSize: 15);
        b.Click += async () =>
        {
            try { await action(); }
            catch (Exception ex) { Log.Error("Settings action failed", ex); _host.Toast("That didn't work: " + ex.Message); }
        };
        Row(label, desc, b, keywords: keywords);
    }

    void PathRow(string label, Func<string?> get, Action<string?> set, bool folder, string filter)
    {
        var dock = new DockPanel();
        var text = Ui.Text(get() ?? "Not set", 13, Theme.SubText);
        var b = new GlassButton(folder ? Glyph.FolderOpen : Glyph.Document, "Choose…", glyphSize: 14);
        b.Click += async () =>
        {
            var p = folder ? await _host.PickFolder(label) : await _host.PickFile(filter, label);
            if (p is null) return;
            set(p);
            text.Text = p;
            Changed();
        };
        DockPanel.SetDock(b, Dock.Right);
        dock.Children.Add(b);
        text.Margin = new Thickness(0, 0, 12, 0);
        dock.Children.Add(text);
        Row(label, null, dock, stacked: true);
    }

    void Info(string text)
    {
        var t = Ui.Text(text, 13, Theme.SubText, wrap: true);
        t.Margin = new Thickness(6, 6, 6, 4);
        _page.Children.Add(t);
        Register(SettingsEntryKind.Note, text, null, t);
    }

    static string Px(double v) => v.ToString("0", CultureInfo.CurrentCulture);
    static string Pct(double v) => (v * 100).ToString("0", CultureInfo.CurrentCulture) + "%";
    static string X(double v) => v.ToString("0.0#", CultureInfo.CurrentCulture) + "×";
    static string Ms(double v) => v.ToString("0", CultureInfo.CurrentCulture) + " ms";

    // ───────────────────────────── pages ─────────────────────────────

    void General()
    {
        if (_host is Arctolite.LauncherWindow launcher)
        {
            Section("Intro");
            Button("Show the intro again", "The illustrated tour: home screen, widgets, edges, Assist and Orbit, Arctolite Center, looks. Go page by page or jump to a topic.", Glyph.Play, "Show intro", launcher.ShowIntro);
            Button("Interactive tutorial", "Try it on your real home screen, step by step: swipe pages and the App Library, folders, app menus and icons, widgets, Arctolite Center, search, edges, Ask AI and Settings.", Glyph.Touch, "Start", launcher.ShowTutorial);
        }
        Section("Taskbar");
        Toggle($"Keep {Brand.Name} on the taskbar", $"When you switch to another app, {Brand.Name} tucks away to the taskbar instead of disappearing. Click it there to come back. (To quit completely, use Exit in the notification-area icon's menu.)", () => S.General.TaskbarButton, v => S.General.TaskbarButton = v);
        Section("Theme");
        {
            var looks = new LookChooser(Looks.FromTheme(S.General.Theme));
            looks.Chosen += l =>
            {
                var v = Looks.ToTheme(l);
                // OLED black is the black wallpaper too; leaving it brings the default (blurred Windows wallpaper) back.
                if (v == ThemeMode.Oled) S.Wallpaper.Mode = WallpaperMode.OledBlack;
                else if (S.General.Theme == ThemeMode.Oled && S.Wallpaper.Mode == WallpaperMode.OledBlack) S.Wallpaper.Mode = WallpaperMode.BlurredWindowsWallpaper;
                S.General.Theme = v;
                Changed();
            };
            Row("Appearance", "Light, Dark or OLED black (which also turns the wallpaper black). Until you pick one, it matches Windows' light or dark setting.", looks, stacked: true, keywords: LookKeywords);
        }
        Info("Accent color is in Appearance, right under Liquid glass.");
        Section("Behavior");
        Toggle($"The X button quits {Brand.Name}", $"On: the X in the top bar (and Close on its taskbar button) closes {Brand.Name} completely. Off: it just tucks away and stays ready.", () => S.General.CloseButtonExits, v => S.General.CloseButtonExits = v);
        Toggle("Close after launching an app", null, () => S.General.CloseAfterLaunch, v => S.General.CloseAfterLaunch = v);
        if (Brand.HasCompanions)
            Toggle($"Show {Brand.Name} when an app closes", $"Closing the Arctolite app you're in (Browser, Notes…) brings {Brand.Name} straight back, instead of the window that was behind it.", () => S.General.ShowLauncherWhenAppCloses, v => S.General.ShowLauncherWhenAppCloses = v);
        Toggle("Close when another window is activated", "Clicking or switching outside the launcher hides it.", () => S.General.HideOnFocusLoss, v => S.General.HideOnFocusLoss = v);
        Toggle("Show minimise and close buttons", "The two round buttons at the right of the top bar: minimise (left) and close (X).", () => S.General.ShowCloseButton, v => S.General.ShowCloseButton = v);
        Toggle("Show add apps button", "The + button at the top. Adding apps is also in the background menu and edit mode.", () => S.General.ShowAddButton, v => S.General.ShowAddButton = v);
        Toggle("Show settings button", "Settings stay reachable from the tray icon and by right-clicking the background.", () => S.General.ShowSettingsButton, v => S.General.ShowSettingsButton = v);
        Toggle("Confirm restart, shut down and sign out", null, () => S.General.ConfirmPowerActions, v => S.General.ConfirmPowerActions = v);
        if (Brand.HasCompanions)
        {
            Section("AI");
            Toggle("Use AI features", "Arctolite AI, Ask AI in every app, Send to › Ask AI, the AI island, Arctolite Center's AI tiles, the quick-ask shortcuts, answers in search, the morning briefing and watched topics. Off: they're all hidden and the AI model is stopped. Your chats are kept for when you turn it back on.",
                () => S.General.AIEnabled, v => S.General.AIEnabled = v);
            // 3.18: llama-server's model (1–4 GB) is let go after this long unused; it reloads by itself when needed.
            Choice("Free memory when the AI is idle", "After this long without questions the AI model is unloaded and its memory freed. It loads again by itself when you open the island, type or ask.",
                Arctolite.Core.Apps.AI.AIIdlePolicy.Choices.Select((m, i) => (m, Arctolite.Core.Apps.AI.AIIdlePolicy.Labels[i])).ToArray(),
                () => Arctolite.Core.Apps.AI.AIIdlePolicy.Choices[Arctolite.Core.Apps.AI.AIIdlePolicy.ChoiceIndex(Arctolite.UI.Apps.AI.AIApp.Settings)],
                v =>
                {
                    var copy = Arctolite.UI.Apps.AI.AIApp.Clone(Arctolite.UI.Apps.AI.AIApp.Settings);
                    Arctolite.Core.Apps.AI.AIIdlePolicy.Choose(copy, v);
                    try { Arctolite.UI.Apps.AI.AIApp.SaveSettings(copy); } catch (Exception ex) { Log.Warn("AI idle setting: " + ex.Message); }
                    if (Arctolite.UI.Apps.AI.AIApp.ExistingEngine is { } engine) _ = engine.ApplySettingsAsync(Arctolite.UI.Apps.AI.AIApp.Settings);
                }, keywords: new[] { "unload", "memory", "RAM", "model", "idle" });
            Button("Arctolite AI settings", "The model, voices and speech, answers, web search, offline features, tools, privacy and history, and the look: in Arctolite AI's own settings.", Glyph.Settings, "Open…",
                () => { OpenAISettings(null); return Task.CompletedTask; }, keywords: new[] { "model", "voice", "assistant", "chat" });
            Inside("Arctolite AI settings", Arctolite.UI.Apps.AI.AIWindow.SettingsSectionTitles.Select(t => (t.Title, (string?)("ai:" + t.Key))));
        }
        Section("Files");
        Toggle("Use Arctolite Files to pick files", $"Add books, Open, Save, Import and Export in {Brand.Name}'s apps show Arctolite Files' touch-friendly picker: big tiles, type chips, tap to choose. Off: Windows' own File Explorer dialogs.", () => S.General.UseArctolitePicker, v => S.General.UseArctolitePicker = v);
        Section("Uninstall");
        Button($"Uninstall {Brand.Name}", Storage.IsInstalledCopy
                ? $"Removes {Brand.Name}, its shortcuts and its startup entry. You choose whether to keep your settings."
                : $"Removes the shortcuts, startup entry and (if you like) your settings. Then delete {Brand.ExeName}.exe from its folder.",
            Glyph.Delete, "Uninstall…", () => { _host.Uninstall(); return Task.CompletedTask; }, danger: true);
    }

    void Appearance()
    {
        Section("Glass");
        Toggle("Flat (no glass)", "A clean, solid look like Material design: no see-through panels, glass edges or sheen on widgets, the search bar, the dock, the window bar, menus and buttons.", () => S.Layout.FlatSurfaces, v => { S.Layout.FlatSurfaces = v; Dispatcher.BeginInvoke(new Action(Refresh)); });
        if (S.Layout.FlatSurfaces) Slider("Surface opacity", 0, 1, 0.05, () => S.Layout.FlatOpacity, v => S.Layout.FlatOpacity = v, Pct, "How solid widgets, the search bar, the dock, the window bar and the top bar buttons are. 0%: no background at all.");
        if (!S.Layout.FlatSurfaces) Toggle("Liquid glass", "Panels, menus and buttons show a blurred, slightly magnified view of the wallpaper behind them, with a bright glass edge and sheen.", () => S.Layout.LiquidGlass, v => S.Layout.LiquidGlass = v);
        Row(SettingsExtras.AccentColorRow, "Buttons, switches, highlights and selections in every app. Any colour… opens a colour picker (square, hue, RGB and hex).", AccentUi.Picker(_host), stacked: true);
        Inside(SettingsExtras.AccentColorRow, SettingsExtras.AccentColor);
        Row(SettingsExtras.AccentAnimationRow, "Solid keeps one colour. Or let the accent move across every app: rainbow, wave, pulse, breathe, aurora, shimmer and more, in a palette you choose (or 2–5 colours of your own). It pauses by itself while Arctolite is hidden or minimized, on battery saver while on battery, and when Arctolite's animations or Reduce motion are off. The line under the choices says whether it's running right now, and why not.", AccentUi.AnimationPicker(_host), stacked: true);
        Inside(SettingsExtras.AccentAnimationRow, SettingsExtras.AccentAnimation);
        Row(SettingsExtras.AccentGlowRow, "The AI island's glow, slowly turning, outside accent buttons, selected choices, switches that are on and sliders — and, if you like, round the time, widgets, the dock and the active window in the window bar. Pick its colours (Island, Gemini, Aurora, Sunset, Ocean, Neon, your accent, or 2–5 colours of your own), how strong it is and how fast it turns. It stays still with Reduce motion or battery saver, and hides when Arctolite's animations are off.", AccentUi.GlowPicker(_host), stacked: true);
        Inside(SettingsExtras.AccentGlowRow, SettingsExtras.AccentGlow);
        Choice("Selected app highlight", "How an app you've selected (with Tab or the arrow keys) stands out on Home, in folders, the dock and the App Library. Glow: the AI island's glow round it (a white outline while the accent glow is off or can't show). High contrast always uses its own outline.",
            Arctolite.Core.Tints.SelectionHighlightLogic.Choices.Select(c => (c.Value, c.Name)).ToArray(), () => S.General.SelectionHighlight, v => S.General.SelectionHighlight = v);
        if (AccentUi.CanBlur(S.Wallpaper))
            Row("Wallpaper blur", "How soft the wallpaper behind Home is. All the way left is the sharp wallpaper.", AccentUi.BlurSlider(_host), stacked: true);
        if (!S.Layout.FlatSurfaces) Slider("Glass tint", 0, 1, 0.01, () => S.Layout.GlassOpacity, v => S.Layout.GlassOpacity = v, Pct, "Lower is clearer glass; higher is easier to read on busy wallpapers. Below 30% the glass behind widgets, the search bar, the dock and the window bar fades away completely (0%: none at all).");
        Section("Top bar");
        Toggle("Sound button", "Beside the search bar: volume slider, mute, and switching between speakers, headphones and Bluetooth devices. Scroll over it to change the volume.", () => S.Layout.ShowVolumeButton, v => S.Layout.ShowVolumeButton = v);
        Toggle("Brightness button", "Beside the search bar: brightness for the built-in screen and for external monitors that support DDC/CI.", () => S.Layout.ShowBrightnessButton, v => S.Layout.ShowBrightnessButton = v);
        Toggle("Show clock", null, () => S.Layout.ShowClock, v => S.Layout.ShowClock = v);
        Toggle("Show date", null, () => S.Layout.ShowDate, v => S.Layout.ShowDate = v);
        Toggle("Show battery", null, () => S.Layout.ShowBattery, v => S.Layout.ShowBattery = v);
        Toggle("Show Wi-Fi and Bluetooth status", null, () => S.Layout.ShowStatusIcons, v => S.Layout.ShowStatusIcons = v);
        Toggle("Show power button", null, () => S.Layout.ShowPowerButton, v => S.Layout.ShowPowerButton = v);
        Choice("Page dots", null, new[] { (IndicatorPosition.Bottom, "Bottom"), (IndicatorPosition.Top, "Top"), (IndicatorPosition.Hidden, "Hidden") }, () => S.Layout.PageIndicator, v => S.Layout.PageIndicator = v);
        Choice("Page dot style", "Glass: small hollow rings (the page you're on is filled). Solid: filled dots. Pill: the page you're on is a wide pill.", new[] { (PageDotStyle.Glass, "Glass"), (PageDotStyle.Solid, "Solid"), (PageDotStyle.Pill, "Pill") }, () => S.Layout.PageDots, v => S.Layout.PageDots = v);
        Slider("Page dot size", 3, 14, 0.5, () => S.Layout.PageDotSize, v => S.Layout.PageDotSize = v, Px);
        Slider("Page dot opacity", 0, 1, 0.05, () => S.Layout.PageDotOpacity, v => S.Layout.PageDotOpacity = v, Pct, "0%: invisible (to remove them completely, set Page dots to Hidden).");
        Choice("Icons under the mouse", "What an app icon on Home does when the pointer is over it. Glow: a soft accent glow behind it.", new[] { (TileHover.Grow, "Grow"), (TileHover.Lift, "Lift"), (TileHover.Glow, "Glow"), (TileHover.None, "Nothing") }, () => S.Layout.TileHoverEffect, v => S.Layout.TileHoverEffect = v, rerender: true);
        if (S.Layout.TileHoverEffect == TileHover.Glow)
        {
            Choice("Glow", "Solid: a soft glow in your accent colour. Animated: the glow moves (with the accent animation, or one of its own).", new[] { (GlowMotion.Solid, "Solid"), (GlowMotion.Animated, "Animated") }, () => S.Layout.HoverGlow, v => S.Layout.HoverGlow = v, rerender: true);
            if (S.Layout.HoverGlow == GlowMotion.Animated)
                Choice("Glow animation", "Same as accent follows Accent animation (a gentle breathe while that's Solid).", AccentUi.GlowAnimations, () => S.Layout.HoverGlowAnimation, v => S.Layout.HoverGlowAnimation = v);
        }
        Section("Widgets");
        Toggle("Show widgets", "Calendar, weather, sticky notes, now playing and more beside your apps. Off hides them all (they're kept for later).", () => S.Widgets.Enabled, v => { S.Widgets.Enabled = v; Dispatcher.BeginInvoke(new Action(Refresh)); });
        if (S.Widgets.Enabled)
        {
            Button("Add a widget", "Calendar, Weather, Sticky Note, Now Playing, Clock, World Clock, Calculator, CPU & Memory, Battery, Photos, Tile Puzzle, Timer.", "\uF0E2", "Add…", async () => { await _host.Widgets.AddWidget(); Refresh(); });
            foreach (var item in S.Widgets.Items.ToList())
            {
                var info = WidgetManager.Info(item.Kind);
                var it = item;
                Button(info.Name, $"{item.Size} · {(item.Side == WidgetSide.Left ? "left" : "right")} side · {(item.Page is { } p ? "page " + (p + 1) : "every page")}", info.Glyph, "Edit…", async () => { await _host.Widgets.EditInSheet(it); Refresh(); });
            }
            Info("Or touch and hold (or right-click) a widget on Home: size (small, medium, large), left or right side, every page or one page, move up or down, remove.");
            Slider("Space between widgets", 0, 60, 2, () => S.Widgets.VerticalGap, v => S.Widgets.VerticalGap = v, Px, "Room between widgets, top to bottom.");
            Slider("Space between widgets and apps", 0, 160, 2, () => S.Widgets.IconGap, v => S.Widgets.IconGap = v, Px, "Room between a column of widgets and the nearest apps.");
            Toggle("Keep space on both sides", "On: the apps stay exactly in the middle, with room kept on a side that has no widgets. Off: apps spread into a side without widgets.", () => S.Widgets.KeepAppsCentered, v => S.Widgets.KeepAppsCentered = v);
            Slider("Widget size", 0.8, 1.4, 0.05, () => S.Widgets.Scale, v => S.Widgets.Scale = v, v => Math.Round(v * 100) + "%", "Makes every widget bigger or smaller.");
            static string Px(double v) => Math.Round(v) + " px";
            Slider("Left widgets: space above", 0, 240, 2, () => S.Widgets.LeftTop, v => S.Widgets.LeftTop = v, Px, "Room between the clock and the first widget.");
            Slider("Left widgets: space below", 0, 240, 2, () => S.Widgets.LeftBottom, v => S.Widgets.LeftBottom = v, Px);
            Slider("Right widgets: space above", 0, 240, 2, () => S.Widgets.RightTop, v => S.Widgets.RightTop = v, Px);
            Slider("Right widgets: space below", 0, 240, 2, () => S.Widgets.RightBottom, v => S.Widgets.RightBottom = v, Px);
            ColorRow("Calendar color", () => S.Widgets.CalendarColor, v => { S.Widgets.CalendarColor = v; _host.Widgets.RefreshAll(); });
            Choice("Weather location", "Wi-Fi / internet: about where you are, no permission needed. My location: precise, uses Windows location. City: the place you choose (tap the weather widget to pick it).",
                new[] { (WeatherLocationMode.Network, "Wi-Fi / internet"), (WeatherLocationMode.Device, "My location"), (WeatherLocationMode.Manual, "A city") }, () => S.Widgets.WeatherMode, v => S.Widgets.WeatherMode = v);
            Choice("Temperature", null, new[] { (TemperatureUnit.Auto, "Automatic"), (TemperatureUnit.Celsius, "°C"), (TemperatureUnit.Fahrenheit, "°F") }, () => S.Widgets.Unit, v => S.Widgets.Unit = v);
            Info("Widgets step aside on narrow or short screens; with less room, everything moves to the left side.");
        }
        Section("Folders");
        ColorRow("Folder color", () => S.Layout.FolderColor, v => S.Layout.FolderColor = v);
        Slider("Folder opacity", 0.1, 1, 0.05, () => S.Layout.FolderOpacity, v => S.Layout.FolderOpacity = v, Pct);
        Slider("Background blur behind open folders", 0, 60, 1, () => S.Layout.FolderBlur, v => S.Layout.FolderBlur = v, Px);
    }

    void DockAndBar()
    {
        Button("Quick customize", "The most-used sizes and switches on one sheet, previewed live.", Glyph.Personalize, "Open…", () => _host.QuickCustomize());
        Section("File Explorer button");
        Toggle("Show the File Explorer button", "In the top bar on every page. Touch and hold it (or right-click) to change where it opens.", () => S.Layout.ShowExplorerButton, v => S.Layout.ShowExplorerButton = v);
        var presets = Services.ExplorerLocations.Presets();
        var cur = Services.ExplorerLocations.Resolve(S.Layout.ExplorerLocation);
        bool custom = !presets.Any(p => p.Key.Equals(S.Layout.ExplorerLocation, StringComparison.OrdinalIgnoreCase));
        var chips = new ChoiceChips(presets.Select(p => p.Name).Append(custom ? cur.Name : "Other folder…").ToList(),
            custom ? presets.Count : Math.Max(0, presets.ToList().FindIndex(p => p.Key.Equals(cur.Key, StringComparison.OrdinalIgnoreCase))));
        chips.SelectionChanged += async i =>
        {
            if (i < presets.Count) { S.Layout.ExplorerLocation = presets[i].Key; Changed(); return; }
            var f = await _host.PickFolder("Where should the Explorer button open?");
            if (f is not null) { S.Layout.ExplorerLocation = f; Changed(); }
            Refresh();
        };
        Row("Opens", custom ? cur.Target : null, chips, stacked: true);
        if (Brand.HasCompanions) GlassApps();
        Section("Window bar");
        WindowBarRest();
    }

    void GlassApps()
    {
        Section("Arctolite Files");
        Toggle("Open folders in Arctolite Files", "The touch-friendly file manager: big tiles, tap to open, touch and hold to select, big buttons for copy, cut, paste, move, rename and delete. Off: the Explorer button and dock folders open Windows' File Explorer.", () => S.Files.UseGlassFiles, v => S.Files.UseGlassFiles = v);
        Toggle("Offer two panes when copying", "After you copy or cut, a Side by side button opens a second pane to drop the files into — like a two-panel file commander, but only when you want it.", () => S.Files.OfferSideBySide, v => S.Files.OfferSideBySide = v);
        Toggle("Show hidden files", null, () => S.Files.ShowHidden, v => S.Files.ShowHidden = v);
        {
            var files = new LookChooser(Looks.FromFiles(S.Files.Look));
            files.Chosen += l => { S.Files.Look = Looks.ToFiles(l); Changed(); };
            Row("Arctolite Files look", "Light, dark or OLED black, or matching Windows. Menus are always solid and easy to read.", files, stacked: true, keywords: LookKeywords);
        }
        Button("Arctolite Files", $"Also in {Brand.Name}'s taskbar menu (right-click the icon) and with “{Brand.ExeName}.exe --files”.", Glyph.FolderOpen, "Open", () => { _host.OpenArctoliteFiles(null); return Task.CompletedTask; });
        Section("Arctolite Photos");
        Toggle("Open pictures in Arctolite Photos", "Opening a picture in Arctolite Files shows it in Arctolite Photos: pinch to zoom, swipe through the folder, favorites, rotate, slideshow. Off: Windows' usual app.", () => S.Photos.UseForImages, v => S.Photos.UseForImages = v);
        Button("Make Arctolite Photos the default", "Adds it to “Open with” for every picture type, then opens Windows' Default apps page to choose it (Windows asks you to confirm there).", Glyph.Picture, "Set up…", () =>
        {
            AppIdentity.EnsureIconFile();
            var (exe, args, icon) = UI.Photos.PhotosWindow.Launcher;
            if (AppAssociations.Photos.Register(exe, args, icon)) AppAssociations.Photos.OpenDefaultAppsSettings();
            else _host.Toast("Couldn't register the picture types.");
            return Task.CompletedTask;
        });
        Button("Arctolite Photos", $"Your library like on an iPhone. Also in {Brand.Name}'s taskbar menu and the tray, or “{Brand.ExeName}.exe --photos”.", Glyph.Picture, "Open", () => { _host.OpenArctolitePhotos(null); return Task.CompletedTask; });
        Section("Arctolite Browser");
        Button("Arctolite Browser", "The web like Safari on an iPhone: the bars tuck away as you scroll, full screen over the taskbar, Chrome and Edge extensions, a built-in ad blocker and user scripts. Also in the tray and taskbar menus.", "\uE774", "Open", () => { _host.OpenArctoliteBrowser(null); return Task.CompletedTask; });
        Section("Arctolite Player");
        Toggle("Play videos and music in Arctolite Player", "Opening a video or song in Arctolite Files plays it in Arctolite Player: big touch controls, every format VLC plays, subtitles, picture in picture, repeat. Off: Windows' usual app.", () => S.Player.UseForMedia, v => S.Player.UseForMedia = v);
        Toggle("Seek preview pictures", "While you drag along the seek bar, a picture shows where you'll land.", () => S.Player.SeekPreview, v => S.Player.SeekPreview = v);
        Choice("Repeat", "Arctolite Player starts with this; tap the repeat button to change it any time.",
            new[] { (PlayerLoop.One, "This video"), (PlayerLoop.Folder, "Whole folder"), (PlayerLoop.Off, "Off") }, () => S.Player.Loop, v => S.Player.Loop = v);
        Button("Make Arctolite Player the default", "Adds it to “Open with” for every video and music type, then opens Windows' Default apps page to choose it (Windows asks you to confirm there).", "\uE768", "Set up…", () =>
        {
            AppIdentity.EnsureIconFile();
            var (exe, args, icon) = UI.Player.PlayerWindow.Launcher;
            if (AppAssociations.Player.Register(exe, args, icon)) AppAssociations.Player.OpenDefaultAppsSettings();
            else _host.Toast("Couldn't register the file types.");
            return Task.CompletedTask;
        });
        Button("Arctolite Player", $"Also in {Brand.Name}'s taskbar menu and the tray, or “{Brand.ExeName}.exe --player <file>”. The first start unpacks the video engine (a few seconds, once).", "\uE768", "Open", () => { _host.OpenArctolitePlayer(null); return Task.CompletedTask; });
    }

    void WindowBarRest()
    {
        Toggle("Group windows from the same app", "One button per app. Tap it to pick one of its windows.", () => S.Layout.GroupWindows, v => S.Layout.GroupWindows = v);
        Toggle("Window bar", "A large, touch-friendly taskbar inside the launcher. Tap a window to switch, swipe along it for more, drag one into the screen to snap it (left, right, quarters, full screen) or drop it on Close.", () => S.Layout.ShowTaskStrip, v => S.Layout.ShowTaskStrip = v);
        Choice("Window bar position", null, new[] { (WindowBarSide.Bottom, "Bottom"), (WindowBarSide.Top, "Top"), (WindowBarSide.Left, "Left"), (WindowBarSide.Right, "Right") }, () => S.Layout.TaskStripSide, v => S.Layout.TaskStripSide = v);
        Slider("Window bar height", 40, 110, 2, () => S.Layout.TaskStripHeight, v => S.Layout.TaskStripHeight = v, Px);
        Toggle("Show window titles", "Off: compact icon-only buttons.", () => S.Layout.TaskStripShowTitles, v => S.Layout.TaskStripShowTitles = v);
        Slider("Button width", 120, 420, 5, () => S.Layout.TaskStripButtonWidth, v => S.Layout.TaskStripButtonWidth = v, Px);
        Section("Dock");
        Toggle("Show the dock", "A glass shelf of favourite apps along the bottom. Drag apps onto it; drag one up and away to remove it.", () => S.Layout.ShowDock, v => S.Layout.ShowDock = v);
        Slider("Dock icon size", 36, 128, 2, () => S.Layout.DockIconSize, v => S.Layout.DockIconSize = v, Px);
        Choice("Dock icons under the mouse", "Grow: the icon gets a little bigger, like on Home. Magnify: icons swell like the Mac's dock as the pointer passes. Lift: the icon rises a little.", new[] { (DockHover.Grow, "Grow"), (DockHover.Magnify, "Magnify"), (DockHover.Lift, "Lift"), (DockHover.None, "Nothing") }, () => S.Layout.DockHoverEffect, v => S.Layout.DockHoverEffect = v, rerender: true);
        if (S.Layout.DockHoverEffect == DockHover.Magnify)
            Slider("Magnification", 1.1, 2.5, 0.05, () => Math.Max(1.1, S.Layout.DockMagnification), v => S.Layout.DockMagnification = v, v => v.ToString("0.0#", CultureInfo.CurrentCulture) + "×", "How big icons get under the mouse pointer.");
        Toggle("Show dots under open apps", null, () => S.Layout.DockRunningIndicators, v => S.Layout.DockRunningIndicators = v);
        Toggle("Show recent apps in the dock", "The last few apps you opened appear after a divider at the end of the dock.", () => S.Layout.DockRecentApps, v => S.Layout.DockRecentApps = v);
        Slider("Recent apps shown", 1, 8, 1, () => S.Layout.DockRecentCount, v => S.Layout.DockRecentCount = (int)v, Px);
        Slider("Files shown in a folder stack", 10, 200, 5, () => S.Layout.StackMaxFiles, v => S.Layout.StackMaxFiles = (int)v, Px);
        Button("Add a folder to the dock", "A stack: tap it to fan out the newest files, like on a Mac. Downloads is a great one.", Glyph.Folder, "Add…", () => _host.AddDockStack());
        Section("Dropping files");
        Info("Drag files from a dock stack, or from File Explorer on another screen:\n• onto a dock app or a Home app to open them with it\n• onto a dock folder stack or the File Explorer button to move or copy them there\n• onto an empty part of the dock to add them to the dock (folders become stacks)\n• anywhere else on Home to add shortcuts");
        Choice("Dropping onto a folder", "Automatic moves within the same drive and copies to another drive, like File Explorer. Hold Ctrl to copy or Shift to move.",
            new[] { (FolderDropMode.Auto, "Automatic"), (FolderDropMode.Move, "Always move"), (FolderDropMode.Copy, "Always copy") }, () => S.Layout.FolderDrop, v => S.Layout.FolderDrop = v);
    }

    void LayoutPage()
    {
        Section("Grid");
        Button("Fill empty spaces", "Moves icons up so every page is full (their order stays the same). Changing the rows or columns does this by itself.", "\uE8CB", "Fill", () => { _host.Vm.FillGaps(); return Task.CompletedTask; });
        Button("Reset layout", "Puts the grid back to the original rows, columns, icon size and spacing, and fills every page.", Glyph.Refresh, "Reset…", async () =>
        {
            if (!await _host.Sheets.Confirm("Reset the layout?", "Rows, columns, icon size, spacing and margins go back to how they started, and icons fill every page in their current order. Your apps and folders stay.", "Reset")) return;
            var d = new LayoutSettings();
            var before = _host.Vm.Engine.Doc.DeepClone();
            var oldCols = S.Layout.FixedColumns;
            S.Layout.FixedColumns = d.FixedColumns;
            var old = (S.Layout.AutoGrid, S.Layout.LandscapeColumns, S.Layout.LandscapeRows, S.Layout.PortraitColumns, S.Layout.PortraitRows, S.Layout.IconSize,
                S.Layout.HorizontalSpacing, S.Layout.VerticalSpacing, S.Layout.MarginHorizontal, S.Layout.MarginVertical, S.Layout.GridAlignment);
            S.Layout.AutoGrid = d.AutoGrid; S.Layout.LandscapeColumns = d.LandscapeColumns; S.Layout.LandscapeRows = d.LandscapeRows;
            S.Layout.PortraitColumns = d.PortraitColumns; S.Layout.PortraitRows = d.PortraitRows; S.Layout.IconSize = d.IconSize;
            S.Layout.HorizontalSpacing = d.HorizontalSpacing; S.Layout.VerticalSpacing = d.VerticalSpacing;
            S.Layout.MarginHorizontal = d.MarginHorizontal; S.Layout.MarginVertical = d.MarginVertical; S.Layout.GridAlignment = d.GridAlignment;
            Changed(); // applies the grid and refills the pages
            _host.Vm.FillGaps(before, "Layout reset", () =>
            {
                var L = S.Layout;
                (L.AutoGrid, L.LandscapeColumns, L.LandscapeRows, L.PortraitColumns, L.PortraitRows, L.IconSize, L.HorizontalSpacing, L.VerticalSpacing, L.MarginHorizontal, L.MarginVertical, L.GridAlignment) = old;
                L.FixedColumns = oldCols;
                Changed();
            });
            Refresh();
        });
        Toggle("Automatic grid", "Fit as many columns and rows as the screen and icon size allow.", () => S.Layout.AutoGrid, v => S.Layout.AutoGrid = v);
        Toggle("Automatic columns", "Fit as many columns as the width allows, so the space beside the widgets is filled and the icons stay centred. Moving a Columns slider sets a fixed number.", () => !S.Layout.FixedColumns, v => S.Layout.FixedColumns = !v);
        Slider("Columns (landscape)", 1, 16, 1, () => S.Layout.LandscapeColumns, v => { S.Layout.LandscapeColumns = (int)v; S.Layout.FixedColumns = true; }, Px);
        Slider("Rows (landscape)", 1, 12, 1, () => S.Layout.LandscapeRows, v => S.Layout.LandscapeRows = (int)v, Px);
        Slider("Columns (portrait)", 1, 12, 1, () => S.Layout.PortraitColumns, v => { S.Layout.PortraitColumns = (int)v; S.Layout.FixedColumns = true; }, Px);
        Slider("Rows (portrait)", 1, 16, 1, () => S.Layout.PortraitRows, v => S.Layout.PortraitRows = (int)v, Px);
        Slider("Horizontal spacing", 0, 200, 2, () => S.Layout.HorizontalSpacing, v => S.Layout.HorizontalSpacing = v, Px);
        Slider("Vertical spacing", 0, 200, 2, () => S.Layout.VerticalSpacing, v => S.Layout.VerticalSpacing = v, Px);
        Slider("Side margins", 0, 600, 4, () => S.Layout.MarginHorizontal, v => S.Layout.MarginHorizontal = v, Px);
        Slider("Top and bottom margins", 0, 400, 4, () => S.Layout.MarginVertical, v => S.Layout.MarginVertical = v, Px);
        Choice("Grid alignment", null, new[] { (GridAlignment.Top, "Top"), (GridAlignment.Center, "Center"), (GridAlignment.Bottom, "Bottom") }, () => S.Layout.GridAlignment, v => S.Layout.GridAlignment = v);
        Toggle("Automatic alignment", "On: icons pack together like iPadOS. Off: place icons in any free spot.", () => S.Layout.AutoAlign, v => S.Layout.AutoAlign = v);
        Toggle("Separate portrait layout", "Keep a different arrangement when the screen is rotated.", () => S.Layout.SeparatePortraitLayout, v => S.Layout.SeparatePortraitLayout = v);
        Toggle("Remove empty pages", "Empty pages are cleaned up when you finish editing.", () => S.Layout.CleanupEmptyPages, v => S.Layout.CleanupEmptyPages = v);
        Section("Home");
        Button("Clock and date", "The clock in the top bar: show or hide the time and date, 12 or 24 hours, seconds, date format (or your own pattern), font, weight, size, colour, shadow and where it sits. Also: right-click or touch and hold the clock on Home.", "\uE823", "Customise…", () => HomeClockSheet.Show(_host));
        Inside("Clock and date", new (string, string?)[] { ("Show the time and date", "clock"), ("12 or 24 hours", "clock"), ("Seconds", "clock"), ("Date format", "clock"), ("Clock font and weight", "clock"), ("Clock size and colour", "clock"), ("Clock shadow", "clock"), ("Where the clock sits", "clock") });
        Toggle("Show App Library page", "A page right after your first one with every app (Start menu, desktop, taskbar and installed programs, no duplicates) in smart folders: Productivity, Internet, Media, Games … with a search field that lists them all A–Z. Off removes the page.", () => S.Layout.AppLibrary, v => S.Layout.AppLibrary = v);
        Section("Search bar");
        Choice("Search bar position", null, new[] { (BarPosition.Top, "Top"), (BarPosition.Bottom, "Bottom"), (BarPosition.Hidden, "Hidden until typing") }, () => S.Layout.SearchBar, v => S.Layout.SearchBar = v);
        Slider("Search bar width", 240, 1400, 10, () => S.Layout.SearchBarWidth, v => S.Layout.SearchBarWidth = v, Px);
        Section("Folders");
        Slider("Folder columns", 2, 8, 1, () => S.Layout.FolderColumns, v => S.Layout.FolderColumns = (int)v, Px);
        Slider("Folder rows", 1, 6, 1, () => S.Layout.FolderRows, v => S.Layout.FolderRows = (int)v, Px);
        Toggle("Close folder after launching an app", null, () => S.Layout.FolderCloseOnLaunch, v => S.Layout.FolderCloseOnLaunch = v);
        Section("Organize");
        Button("Sort apps", "Arrange the home screen alphabetically, by use, by install date or by category (undo is available).", Glyph.Sort, "Sort…", () => _host.SortApps());
        Button("Pages", "Add, delete and reorder pages.", Glyph.Page, "Manage…", () => _host.ShowPageManager());
        Section("Layout profiles");
        Info("A profile saves all grid, icon, label and folder settings so you can switch between setups.");
        Button("Save current layout as a profile", null, Glyph.Add, "Save…", async () =>
        {
            var name = await _host.Sheets.Prompt("Save layout profile", "Profile name", $"Profile {S.Profiles.Count + 1}");
            if (string.IsNullOrWhiteSpace(name)) return;
            S.Profiles.RemoveAll(p => p.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
            S.Profiles.Add(new LayoutProfile { Name = name.Trim(), Layout = S.Layout.Clone() });
            Changed();
            Refresh();
        });
        foreach (var p in S.Profiles.ToList())
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var apply = new GlassButton(Glyph.Check, "Apply", glyphSize: 14) { Margin = new Thickness(0, 0, 8, 0) };
            var del = new GlassButton(Glyph.Delete, null, danger: true, glyphSize: 14);
            AutomationProperties.SetName(del, "Delete profile " + p.Name);
            var profile = p;
            apply.Click += () => { S.Layout = profile.Layout.Clone(); Changed(); _host.Toast($"Applied \"{profile.Name}\""); Refresh(); };
            del.Click += () => { S.Profiles.Remove(profile); Changed(); Refresh(); };
            row.Children.Add(apply); row.Children.Add(del);
            Row(p.Name, $"{p.Layout.LandscapeColumns}×{p.Layout.LandscapeRows}, icons {p.Layout.IconSize:0}px", row);
        }
    }

    void Icons()
    {
        Section("Icons");
        Slider("Icon size", 40, 220, 2, () => S.Layout.IconSize, v => S.Layout.IconSize = v, Px, "Tip: pinch the home screen with two fingers to resize icons.");
        Button("Icon pack", "A folder of pictures named like your apps (\"Google Chrome.png\" or \"chrome.png\"): every app on Home and in the dock with a match gets that picture, kept exactly as drawn. One app: touch and hold it › Change icon.", Glyph.FolderOpen, "Choose folder…", async () =>
        {
            var f = await _host.PickFolder("Icon pack folder");
            if (f is null) return;
            int n = IconPacks.Apply(_host.Vm, f, IconPacks.HomeAndDock(_host.Vm));
            _host.Toast(n == 0 ? "None of the pictures matched an app on Home." : $"New icons for {n} app{(n == 1 ? "" : "s")}");
        });
        // Icons from iOS Icon Gallery and AppIcons.co (only on your own action; WebIconsUi).
        var webCx = new WebIconsContext(_host.Vm, _host.Sheets, _host.OwnerWindow, _host.Toast);
        // One switch: every Arctolite app with the icon of its iPhone app, so they're recognisable at a glance.
        var iosStyle = new ToggleSwitch(WebIconService.Store.IosStyle);
        bool iosBusy = false;
        iosStyle.Toggled += async on =>
        {
            if (iosBusy) { iosStyle.IsOn = !on; return; }
            iosBusy = true;
            try
            {
                if (on) iosStyle.IsOn = await WebIconsUi.TurnOnIosStyleAsync(webCx);
                else WebIconsUi.TurnOffIosStyle(webCx);
            }
            catch (Exception ex) { Log.Error("iOS-style icons", ex); }
            finally { iosBusy = false; }
            Refresh();
        };
        Row("Use iOS-style icons for Arctolite apps", "Every Arctolite app gets the icon of its iPhone app from iOS Icon Gallery or AppIcons.co (Browser → Safari, Notes → Notes, Voice Memos → Voice Memos), downloaded once, about a second apart. Icons you picked for an app yourself stay. Off: Arctolite's own icons come back. Icons belong to their developers and designers; for personal use.", iosStyle);
        if (WebIconService.Store.IosStyle)
            Button("Get missing icons", "Downloads icons for apps that don't have one yet (a download failed, or a new app).", Glyph.Download, "Get", async () =>
            {
                await WebIconsUi.TurnOnIosStyleAsync(webCx);
                Refresh();
            });
        Button("iOS look, one by one", "See each Arctolite app's iOS icon first and apply or skip each one. Another icon for one app (Spotify for Music …): touch and hold it › Change icon › Find one online.", Glyph.Globe, "Start…", async () =>
        {
            await WebIconsUi.IosLookAsync(webCx);
            Refresh();
        });
        var arcCustom = ArctoliteApps.All.Count(a => Data.User.Find(a.ShortcutId)?.CustomIconPath is not null);
        if (arcCustom > 0)
            Button("Arctolite icons", $"{arcCustom} Arctolite app{(arcCustom == 1 ? " has" : "s have")} another icon.", Glyph.Refresh, "Reset to Arctolite icons", () =>
            {
                int n = WebIconService.ResetArctoliteApps(_host.Vm);
                _host.Toast(n == 1 ? "1 app is back to its Arctolite icon" : $"{n} apps are back to their Arctolite icons");
                Refresh();
                return Task.CompletedTask;
            });
        var credits = WebIconService.Store.Credits.Values.Where(c => Data.User.Find(c.AppId)?.CustomIconPath == c.File).ToList();
        if (credits.Count > 0)
            Button("Icons from the web", $"{credits.Count} icon{(credits.Count == 1 ? "" : "s")} from iOS Icon Gallery and AppIcons.co. They stay on this PC: never in backups or shared.", Glyph.Info, "Credits", async () =>
            {
                var items = credits.OrderBy(c => _host.Vm.Library.DisplayName(c.AppId)).ToList();
                int i = await _host.Sheets.Pick("Icon credits", items.Select(c => (Glyph.Globe, $"{_host.Vm.Library.DisplayName(c.AppId)}: {c.Line}")).ToList(), "Icons belong to their developers and designers. Tap one to open its page.");
                if (i >= 0 && WebIcons.IsSiteAddress(items[i].PageUrl)) _host.OpenUri(items[i].PageUrl);
            });
        var customCount = Data.User.Apps.Count(kv => kv.Value.CustomIconPath is not null);
        if (customCount > 0)
            Button("Custom icons", $"{customCount} app{(customCount == 1 ? " has its" : "s have their")} own icon.", Glyph.Refresh, "Reset all", async () =>
            {
                if (!await _host.Sheets.Confirm("Reset all custom icons?", "Every app gets its original icon back.", "Reset", danger: true)) return;
                foreach (var id in Data.User.Apps.Where(kv => kv.Value.CustomIconPath is not null).Select(kv => kv.Key).ToList()) _host.Vm.SetCustomIcon(id, null);
                WebIconService.Prune(_host.Vm);
                Refresh();
            });
        Choice("Icon shape", null, new[] { (IconStyle.Squircle, "Squircle (iOS)"), (IconStyle.Native, "Native"), (IconStyle.Plate, "Glass plate"), (IconStyle.RoundedClip, "Rounded square") }, () => S.Layout.IconStyle, v => S.Layout.IconStyle = v, rerender: true);
        if (S.Layout.IconStyle == IconStyle.Squircle)
        {
            Choice("Squircle fill", "Icon color: tinted with the main color of each icon. Clear glass: no color, just frosted glass behind every icon.",
                new[] { (SquircleFill.IconColor, "Icon color"), (SquircleFill.ClearGlass, "Clear glass") }, () => S.Layout.SquircleFill, v => S.Layout.SquircleFill = v);
            Slider("Symbol size", 0.4, 0.9, 0.05, () => S.Layout.SymbolScale, v => S.Layout.SymbolScale = v, v => Math.Round(v * 100) + "%", "How big each app's own symbol is inside its squircle.");
        }
        if (S.Layout.IconStyle == IconStyle.Squircle)
            Slider("Glass", 0, 0.8, 0.05, () => S.Layout.IconGlass, v => S.Layout.IconGlass = v, v => v < 0.05 ? "None" : Math.Round(v * 100) + "%", "How much glass each icon has: see-through colour, frost, sheen and rim. None: plain solid icons.");
        if (S.Layout.IconStyle == IconStyle.Plate)
            Slider("Plate glass", 0, 1, 0.05, () => S.Layout.PlateGlass, v => S.Layout.PlateGlass = v, v => v < 0.01 ? "None" : Math.Round(v * 100) + "%", "How much of the glass plate shows behind each icon. None: just the icons.");
        if (S.Layout.IconStyle != IconStyle.Squircle)
            Slider("Symbol size", 0.5, 1.0, 0.05, () => S.Layout.NativeSymbolScale, v => S.Layout.NativeSymbolScale = v, v => Math.Round(v * 100) + "%", "How big each app's icon is in its space.");
        Toggle("Sharper icons", "Small icons are trimmed and enlarged with sharpening, and Store apps use their large logos, so icons look crisp at big sizes.", () => S.Layout.SharpIcons, v => S.Layout.SharpIcons = v);
        if (S.Layout.IconStyle != IconStyle.Squircle)
            Toggle("Remove Windows' color behind Store apps", "Windows draws some Store app icons (like Microsoft Store) on a square of your accent color. On: just the app's own symbol.", () => S.Layout.RemoveAccentPlates, v => S.Layout.RemoveAccentPlates = v);
        Slider("Corner radius", 0, 50, 1, () => S.Layout.IconCornerRadius, v => S.Layout.IconCornerRadius = v, Px, "Used by the glass plate, rounded squares and folders.");
        Choice("Icon color", null, new[] { (IconColorMode.Original, "Original"), (IconColorMode.Grayscale, "Monochrome"), (IconColorMode.Tinted, "Tinted") }, () => S.Layout.IconColor, v => S.Layout.IconColor = v);
        Section("Labels");
        Toggle("Show app names", "Off: just the icons, like a clean iPhone Home Screen.", () => S.Layout.ShowLabels, v => S.Layout.ShowLabels = v);
        Toggle("Wrap long names", "Names that don't fit continue on the next line instead of being cut off.", () => S.Layout.WrapLabels, v => S.Layout.WrapLabels = v);
        if (S.Layout.WrapLabels)
            Choice("Lines for a name", "More lines show longer names in full; rows get a little taller.", new[] { (2, "Up to 2"), (3, "Up to 3") }, () => S.Layout.LabelLines < 2 ? 2 : S.Layout.LabelLines, v => S.Layout.LabelLines = v);
        Toggle("Silver gradient", "App names and the clock shade from white to soft silver, like iOS.", () => S.Layout.LabelGradient, v => S.Layout.LabelGradient = v);
        Button("Label font", S.Layout.LabelFont, Glyph.Edit, "Choose…", async () =>
        {
            var fonts = Fonts.SystemFontFamilies.Select(f => f.Source).Where(n => !n.Contains("Icons") && !n.Contains("Assets")).OrderBy(n => n).Take(400).ToList();
            fonts.Insert(0, Theme.SystemLabelFont);
            int i = await _host.Sheets.Pick("Label font", fonts.Select(f => (Glyph.Edit, f)).ToList());
            if (i < 0) return;
            S.Layout.LabelFont = fonts[i];
            Changed();
            Refresh();
        });
        Slider("Label size", 8, 32, 0.5, () => S.Layout.LabelSize, v => S.Layout.LabelSize = v, Px);
        Toggle("Invert text color", "Dark text on light glass for a very light wallpaper (or light text on dark glass): the time, widgets, app names, everything.", () => S.Layout.InvertText, v => S.Layout.InvertText = v);
        Choice("Label color", null, new[] { (LabelColorMode.Auto, "Automatic"), (LabelColorMode.Custom, "Custom") }, () => S.Layout.LabelColorMode, v => S.Layout.LabelColorMode = v, rerender: true);
        if (S.Layout.LabelColorMode == LabelColorMode.Custom) ColorRow("Label color", () => S.Layout.LabelColor, v => S.Layout.LabelColor = v);
    }

    void Wallpaper()
    {
        var w = S.Wallpaper;
        Section("Background");
        Choice("Background", null, new[]
        {
            (WallpaperMode.BlurredWindowsWallpaper, "Blurred Windows wallpaper"), (WallpaperMode.WindowsWallpaper, "Windows wallpaper"),
            (WallpaperMode.SystemAcrylic, "See-through (Acrylic)"), (WallpaperMode.SystemMica, "Mica"), (WallpaperMode.Image, "Picture"),
            (WallpaperMode.Slideshow, "Slideshow"), (WallpaperMode.Video, "Video"), (WallpaperMode.SolidColor, "Solid color"), (WallpaperMode.OledBlack, "OLED black"),
            (WallpaperMode.Gradient, "Gradient"), (WallpaperMode.DynamicGradient, "Animated gradient"),
        }, () => w.Mode, v => w.Mode = v, rerender: true);
        if (w.Mode == WallpaperMode.OledBlack)
            Info("Pure black behind everything, and black glass, so an OLED screen's pixels stay off: deep blacks and less battery.");
        if (w.Mode is WallpaperMode.SystemAcrylic or WallpaperMode.SystemMica)
            Info("See-through modes use Windows 11's own Acrylic/Mica material (live blur of what's behind). They need Windows 11 22H2 or later; on older systems the blurred wallpaper is used instead.");

        switch (w.Mode)
        {
            case WallpaperMode.Image:
                PathRow("Picture", () => w.ImagePath, v => w.ImagePath = v, false, "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif;*.tif;*.tiff");
                break;
            case WallpaperMode.Video:
                PathRow("Video", () => w.VideoPath, v => w.VideoPath = v, false, "Videos|*.mp4;*.wmv;*.mov;*.m4v;*.avi;*.mkv");
                Info("Videos play muted and pause whenever the launcher is hidden or battery saver is active.");
                break;
            case WallpaperMode.Slideshow:
                PathRow("Pictures folder", () => w.SlideshowFolder, v => w.SlideshowFolder = v, true, "");
                Slider("Change picture every", 5, 3600, 5, () => w.SlideshowIntervalSeconds, v => w.SlideshowIntervalSeconds = (int)v, v => v < 60 ? $"{v:0} s" : $"{v / 60:0.#} min");
                break;
            case WallpaperMode.SolidColor:
                ColorRow("Color", () => w.SolidColor, v => w.SolidColor = v);
                break;
            case WallpaperMode.Gradient:
            case WallpaperMode.DynamicGradient:
                ColorRow("Gradient start", () => w.GradientStart, v => w.GradientStart = v);
                ColorRow("Gradient end", () => w.GradientEnd, v => w.GradientEnd = v);
                Slider("Gradient angle", 0, 360, 5, () => w.GradientAngle, v => w.GradientAngle = v, v => $"{v:0}°");
                if (w.Mode == WallpaperMode.DynamicGradient)
                    Slider("Animation speed", 0.1, 4, 0.1, () => w.AnimationSpeed, v => w.AnimationSpeed = v, X);
                break;
        }

        bool image = w.Mode is WallpaperMode.WindowsWallpaper or WallpaperMode.BlurredWindowsWallpaper or WallpaperMode.Image or WallpaperMode.Slideshow;
        if (image || w.Mode is WallpaperMode.Video or WallpaperMode.SolidColor or WallpaperMode.Gradient or WallpaperMode.DynamicGradient)
        {
            Section("Adjustments");
            // 0 is the sharp wallpaper; blurring the plain Windows wallpaper switches to the blurred one.
            if (image) Row("Blur", "0 is the sharp wallpaper.", AccentUi.BlurSlider(_host), stacked: true);
            Slider("Opacity", 0, 1, 0.05, () => w.Opacity, v => w.Opacity = v, Pct, "Lower values let the theme color show through.");
            if (image)
            {
                Slider("Brightness", 0.2, 1.5, 0.05, () => w.Brightness, v => w.Brightness = v, Pct);
                Slider("Contrast", 0.5, 1.5, 0.05, () => w.Contrast, v => w.Contrast = v, Pct);
                Slider("Saturation", 0, 2, 0.05, () => w.Saturation, v => w.Saturation = v, Pct);
            }
            if (image || w.Mode == WallpaperMode.Video)
            {
                Choice("Scaling", null, new[] { (WallpaperScaling.Fill, "Fill"), (WallpaperScaling.Fit, "Fit"), (WallpaperScaling.Stretch, "Stretch"), (WallpaperScaling.Center, "Center") }, () => w.Scaling, v => w.Scaling = v);
                Choice("Position", null, new[] { (WallpaperAnchor.Center, "Center"), (WallpaperAnchor.Top, "Top"), (WallpaperAnchor.Bottom, "Bottom"), (WallpaperAnchor.Left, "Left"), (WallpaperAnchor.Right, "Right") }, () => w.Anchor, v => w.Anchor = v);
            }
            Toggle("Automatic light and dark appearance", "Dims the background slightly in dark theme and lifts it in light theme for readable labels.", () => w.AutoAppearance, v => w.AutoAppearance = v);
        }
    }

    void Animations()
    {
        var a = S.Animations;
        Toggle("Animations", "Turn off for instant transitions everywhere.", () => a.Enabled, v => a.Enabled = v);
        Slider("Animation speed", 0.25, 3, 0.05, () => a.Speed, v => a.Speed = v, X, "Higher is faster.");
        Slider("Animation intensity", 0, 2, 0.05, () => a.Intensity, v => a.Intensity = v, X, "How springy and pronounced motion feels.");
        Toggle("Wiggle icons while editing", null, () => a.Wiggle, v => a.Wiggle = v);
        Toggle("Staggered icon entrance", "Icons pop in one after another when the launcher opens.", () => a.StaggeredEntrance, v => a.StaggeredEntrance = v);
        Toggle("Reduce motion", "Replaces springs and large movement with short fades. Also follows Windows' animation setting.", () => a.ReducedMotion, v => a.ReducedMotion = v);
    }

    void Gestures()
    {
        var g = S.Gestures;
        Section("Home screen");
        var actions = new[] { (VerticalAction.GlassCenter, "Arctolite Center"), (VerticalAction.Windows, "Open windows"), (VerticalAction.Search, "Search"), (VerticalAction.Close, "Close launcher"), (VerticalAction.Pages, "Change page"), (VerticalAction.Nothing, "Nothing") };
        Choice("Swipe or scroll down", "Touch swipe, mouse wheel or two fingers, wherever the pointer is. Shift + scroll always changes pages.", actions, () => g.DownAction, v => g.DownAction = v);
        Choice("Swipe or scroll up", null, actions, () => g.UpAction, v => g.UpAction = v);
        Toggle("Pinch to resize icons", null, () => g.PinchToResize, v => g.PinchToResize = v);
        Slider("Touch and hold duration", 200, 1500, 25, () => g.LongPressMs, v => g.LongPressMs = (int)v, Ms);
        Slider("Drag start distance", 4, 40, 1, () => g.DragThreshold, v => g.DragThreshold = v, Px, "How far a finger must move before a tap becomes a swipe or drag. Prevents accidental launches.");
        Slider("Edge page-flip delay while dragging", 150, 2000, 25, () => g.EdgeFlipDelayMs, v => g.EdgeFlipDelayMs = (int)v, Ms);
        Toggle("Palm rejection", "Ignores very large contacts such as a resting palm.", () => g.PalmRejection, v => g.PalmRejection = v);
        Section("Opening the launcher by touch");
        // Not the top edge: Arctolite Center lives there (a saved Top is moved to the side at start-up).
        Choice("Edge handle", $"A slim handle on the left or right edge of the screen. Tap it or swipe it inward to open {Brand.Name}. (The top edge is Arctolite Center's.)",
            new[] { (EdgeHandle.Off, "Off"), (EdgeHandle.Left, "Left edge"), (EdgeHandle.Right, "Right edge") }, () => g.EdgeHandle == EdgeHandle.Top ? EdgeHandle.Left : g.EdgeHandle, v => g.EdgeHandle = v);
        Info($"Windows reserves edge swipes from the screen border for itself, so {Brand.Name} offers the edge handle, a pinned taskbar shortcut, the tray icon, a hot corner and tablet posture instead.");

        Section("Arctolite Center");
        Toggle("Arctolite Center", "Pull down from the top edge over any app (Netflix, games, anything) for brightness, volume and sound output, Wi-Fi, Bluetooth, airplane mode, what's playing and quick actions.", () => g.GlassCenter, v => g.GlassCenter = v);
        Choice("Top edge panel", "A glass tab at the top of the screen. Swipe it down (or tap it). It steps aside for exclusive full-screen games and presentations, and stays available over full-screen video like Netflix.",
            new[] { (CenterHandlePosition.TopCenter, "Top center"), (CenterHandlePosition.TopLeft, "Top left"), (CenterHandlePosition.TopRight, "Top right"), (CenterHandlePosition.Off, "Off") }, () => g.GlassCenterHandle, v => g.GlassCenterHandle = v);
        Toggle("Top edge: scroll or swipe down to open", "Over any app: push the pointer against the very top of the screen and scroll (mouse wheel or two fingers), or swipe down from the top edge with a finger.", () => g.GlassCenterTopEdgeScroll, v => g.GlassCenterTopEdgeScroll = v);
        Choice("Capture button", "Screenshot, screen recording, or both in Arctolite Center's quick actions. Automatic shows both when they fit, otherwise Screenshot (press and hold it to record).",
            new[] { (Arctolite.Core.Apps.Recording.CenterCaptureButton.Auto, "Automatic"), (Arctolite.Core.Apps.Recording.CenterCaptureButton.Screenshot, "Screenshot"), (Arctolite.Core.Apps.Recording.CenterCaptureButton.Recording, "Screen recording"), (Arctolite.Core.Apps.Recording.CenterCaptureButton.Both, "Both") },
            () => Arctolite.UI.Apps.Edges.Recording.RecordingStore.S.CenterButton, v => Arctolite.UI.Apps.Edges.Recording.RecordingStore.Update(r => r.CenterButton = v));
        Section("Open windows from the bottom edge");
        Toggle("Bottom edge panel", "A home-bar pill just above the taskbar: swipe it up (or tap it) for every open window with live previews.", () => g.WindowsEdgePanel, v => g.WindowsEdgePanel = v);
        Toggle("Slide along the bottom pill to switch apps", "Slide right for the app you used before, keep going for older ones, slide left to come back — like the home bar on a phone.", () => g.PillSwipeSwitchesApps, v => g.PillSwipeSwitchesApps = v);
        Toggle("Bottom edge: scroll to open", "Push the pointer against the very bottom of the screen and scroll, over any app.", () => g.BottomEdgeScroll, v => g.BottomEdgeScroll = v);
        Section("Edge panels");
        Toggle("Fade out after 10 seconds", "The top and bottom panels disappear completely when you're not using them but keep working: swipe in from anywhere along the middle of that edge. Move the mouse onto the edge to see them again.", () => g.EdgePanelsFade, v => g.EdgePanelsFade = v);
        Button("Arctolite Center shortcut", GlassCenterShortcuts.Exists ? "On your desktop and in Start. Right-click it › Pin to taskbar for a one-click taskbar button." : "Adds Arctolite Center to your desktop and Start menu. Pin it to the taskbar for a one-click button.",
            Glyph.Pin, GlassCenterShortcuts.Exists ? "Show" : "Add", () => { _host.AddGlassCenterShortcut(); Refresh(); return Task.CompletedTask; });
        Info("Choose its tiles in Arctolite Center itself: tap the pencil to add, remove, move or resize them (Wi-Fi, Bluetooth, sound output, the volume mixer, now playing, Ask AI and more).");
        Info("Its colours (panel, tiles, sliders, corners) are in Settings › Control Center.");
        Info($"Also opens with Ctrl+Alt+C, the Wi-Fi and battery status in the launcher's top bar, scrolling over the top bar, the tray icon menu, or right-clicking {Brand.Name} on the taskbar.");
        Section("Touchpad and mouse");
        Toggle("Two-finger swipe changes pages", "Swipe sideways with two fingers on the touchpad. The pages follow your fingers.", () => g.TouchpadTwoFingerPages, v => g.TouchpadTwoFingerPages = v);
        Toggle("Three-finger swipes", "Three or four fingers: sideways changes page, down opens search, up opens the window switcher (up again closes the launcher).", () => g.TouchpadThreeFinger, v => g.TouchpadThreeFinger = v);
        Info("Pages: swipe sideways (touch or two fingers), Shift + scroll, the page dots, or Page Up / Page Down.");
        Toggle("Touchpad pinch resizes icons", "Also Ctrl + mouse wheel.", () => g.TouchpadPinchToResize, v => g.TouchpadPinchToResize = v);
        Slider("Two-finger swipe sensitivity", 0.3, 3, 0.1, () => g.TouchpadSensitivity, v => g.TouchpadSensitivity = v, v => v.ToString("0.0", CultureInfo.CurrentCulture) + "×");
        Info($"Windows uses three-finger swipes for itself by default (switching apps), which can close the launcher. To give them to {Brand.Name}, open Touchpad settings › Three-finger gestures and set Swipes to Nothing.");
        Button("Windows touchpad settings", "Bluetooth & devices › Touchpad", Glyph.Settings, "Open", () => { _host.OpenUri("ms-settings:devices-touchpad"); return Task.CompletedTask; });
    }

    void KeyboardPage()
    {
        var k = S.Keyboard;
        Section("Global shortcut");
        Toggle("Open with a keyboard shortcut", "Registered with Windows; never replaces system shortcuts.", () => k.HotkeyEnabled, v => k.HotkeyEnabled = v);
        Button("Shortcut", _host.HotkeyError ?? SettingsSanitizer.FormatHotkey(k.HotkeyModifiers, k.HotkeyKey), Glyph.Keyboard, "Change…", async () => { await _host.CaptureHotkey(); Refresh(); });
        Section("Window switcher");
        Toggle("Open the window switcher with a shortcut", "Shows every open window with a live preview. Tap one to switch; swipe it up to close it.", () => k.SwitcherHotkeyEnabled, v => k.SwitcherHotkeyEnabled = v);
        Button("Switcher shortcut", SettingsSanitizer.FormatHotkey(k.SwitcherHotkeyModifiers, k.SwitcherHotkeyKey), Glyph.TaskView, "Change…", async () => { await _host.CaptureSwitcherHotkey(); Refresh(); });
        Button("Try it", "Also: the button at the end of the dock, three fingers up on the touchpad, or Ctrl+Tab in the launcher.", Glyph.TaskView, "Open", () => { _host.OpenSwitcher(); return Task.CompletedTask; });
        Section("Arctolite Center");
        Toggle("Open Arctolite Center with a shortcut", null, () => k.CenterHotkeyEnabled, v => k.CenterHotkeyEnabled = v);
        Button("Arctolite Center shortcut", SettingsSanitizer.FormatHotkey(k.CenterHotkeyModifiers, k.CenterHotkeyKey), Glyph.Brightness, "Change…", async () => { await _host.CaptureCenterHotkey(); Refresh(); });
        Section("Inside the launcher");
        Toggle("Escape closes the launcher", null, () => k.EscapeCloses, v => k.EscapeCloses = v);
        Toggle("Type anywhere to search", null, () => k.TypeToSearch, v => k.TypeToSearch = v);
        Info("Arrow keys move between apps • Enter opens • Shift+F10 or the Menu key opens the app menu • Page Up/Down change pages • Ctrl+Z / Ctrl+Y undo and redo while editing • Ctrl+, opens settings.");
    }

    void Apps()
    {
        var lib = _host.Vm.Library;
        var lay = S.Layout;
        Section("Arctolite apps");
        if (Brand.HasCompanions)
        {
            int hidden = _host.Vm.Data.Layout.HiddenApps.Count(k => ArctoliteApps.All.Any(a => a.Key == k));
            Button("Choose Arctolite apps", hidden == 0 ? "Every built-in Arctolite app is on Home, in search and in the dock. Untick the ones you don't use."
                    : $"{hidden} built-in app{(hidden == 1 ? " is" : "s are")} hidden from Home, search and the dock. Open them, or show them again, here.",
                Glyph.Apps, "Choose…", async () =>
                {
                    Close();
                    await AppManager.ArctoliteAppChoice.ShowLaunchPicker(_host, Services.AppManager.PickerKind.None, ArctoliteApps.All.Select(a => a.Key).ToList());
                });
        }
        Section("Home screen");
        Choice("What's on the Home screen", lay.HomeMode == HomeContents.AllApps
                ? "Every app on this PC appears on Home. Remove the ones you don't want."
                : "Only the apps you add. Everything else is still one search away.",
            new[] { (HomeContents.AllApps, "All my apps"), (HomeContents.Manual, "Only apps I add") }, () => lay.HomeMode, v => _host.Vm.SetHomeMode(v), rerender: true);
        if (lay.HomeMode == HomeContents.AllApps)
        {
            Info("Which apps count as “all my apps” (changing this rebuilds Home A to Z; Undo is offered):");
            foreach (var (key, text, detail) in new[]
            {
                (HomeSource.StartMenu, "Start menu apps", "Programs installed on this PC"),
                (HomeSource.Store, "Microsoft Store apps", "Photos, Calculator, Netflix, Spotify…"),
                (HomeSource.Desktop, "Desktop shortcuts", "Everything on your desktop"),
                (HomeSource.Games, "Games", "Steam and Epic Games libraries"),
            })
            {
                var k = key;
                var box = new GlassCheckBox(text, detail, lay.HomeSources is null || lay.HomeSources.Contains(k)) { Margin = new Thickness(0, 0, 0, 2) };
                box.Changed += on =>
                {
                    var before = lay.HomeSources?.ToList();
                    var list = lay.HomeSources?.ToList() ?? HomeSource.All.ToList();
                    if (on) { if (!list.Contains(k)) list.Add(k); } else list.Remove(k);
                    if (list.Count == 0)
                    {
                        // Nothing left: an empty Home (choosing "All my apps" later means all of them again).
                        lay.HomeSources = null;
                        _host.Vm.ResetHome(blank: true, before, sourcesChanged: true);
                        Refresh();
                        return;
                    }
                    lay.HomeSources = list.Count == HomeSource.All.Length ? null : list;
                    _host.Vm.ResetHome(blank: false, before, sourcesChanged: true);
                };
                _page.Children.Add(box);
            }
        }
        Toggle("Add newly installed apps to Home", lay.HomeMode == HomeContents.Manual
                ? "Programs installed after setup go on Home by themselves (next free spot), even though Home otherwise holds only apps you add. Off: a notice offers Add to Home."
                : "Programs installed after setup go on Home by themselves (next free spot). Off: a notice offers Add to Home instead.",
            () => lay.NewAppsToHome, v => lay.NewAppsToHome = v);
        Button("Add apps", "Pick apps from a grid, browse for a program, or add a website or folder. You can also drop files onto the launcher.", Glyph.Add, "Add…", () => _host.AddApps());
        Button("Start over", "Rebuild Home with all your apps A to Z, or start empty and add only what you want.", Glyph.Refresh, "Start over…", () => _host.ResetLayout());
        Toggle("Recent files and quick actions in app menus", "Touch and hold or right-click an app to see its recent files and actions like New window or New private window.", () => S.Layout.MenuRecentsAndActions, v => S.Layout.MenuRecentsAndActions = v);
        Section("Library");
        Button("Refresh app library", $"{lib.Count} apps found" + (lib.LastScan == default ? "" : $" • last scan took {lib.LastScanDuration.TotalMilliseconds:0} ms"), Glyph.Refresh, "Refresh", async () =>
        {
            await _host.RescanAsync();
            Refresh();
        });
        Button("All apps", $"See every app {Brand.Name} found and choose which are on the home screen.", Glyph.Library, "Browse…", () => _host.BrowseLibrary());
        Section("Add");
        Button("Add a program", "Pick an .exe, shortcut or script.", Glyph.Add, "Choose…", async () =>
        {
            var p = await _host.PickFile("Programs and shortcuts|*.exe;*.lnk;*.bat;*.cmd;*.ps1;*.appref-ms|All files|*.*", "Add a program");
            if (p is null) return;
            var ext = System.IO.Path.GetExtension(p).ToLowerInvariant();
            var name = System.IO.Path.GetFileNameWithoutExtension(p);
            try { if (ext == ".exe") name = System.Diagnostics.FileVersionInfo.GetVersionInfo(p).FileDescription is { Length: > 0 } d ? d : name; } catch { }
            _host.Vm.AddCustom(new Core.Models.AppEntry
            {
                Name = name, Target = p, ExecutablePath = ext == ".exe" ? p : null, WorkingDirectory = System.IO.Path.GetDirectoryName(p),
                Kind = ext is ".bat" or ".cmd" or ".ps1" ? Core.Models.EntryKind.Script : Core.Models.EntryKind.Executable,
            });
            _host.Toast($"Added {name}");
        });
        Button("Add a shortcut", "Website, web app, file, folder, Settings page, Control Panel item, script, game, Remote Desktop…", Glyph.Pin, "Create…", () => _host.EditShortcut(null));
        Button("Add a portable apps folder", "Programs inside this folder (and one level of subfolders) are added to the library.", Glyph.FolderOpen, "Choose…", async () =>
        {
            var f = await _host.PickFolder("Portable apps folder");
            if (f is null) return;
            if (!_host.Vm.Data.User.PortableFolders.Contains(f, StringComparer.OrdinalIgnoreCase)) _host.Vm.Data.User.PortableFolders.Add(f);
            _host.Vm.Data.UserUpdated();
            await _host.RescanAsync();
            Refresh();
        });
        foreach (var f in _host.Vm.Data.User.PortableFolders.ToList())
        {
            var del = new GlassButton(Glyph.Delete, "Remove", danger: true, glyphSize: 14);
            var folder = f;
            del.Click += async () => { _host.Vm.Data.User.PortableFolders.Remove(folder); _host.Vm.Data.UserUpdated(); await _host.RescanAsync(); Refresh(); };
            Row(f, "Portable apps folder", del);
        }
        HiddenApps(); // SettingsPanel.Privacy.cs: behind Windows Hello or the PIN
        var removed = _host.Vm.Data.User.Apps.Where(kv => kv.Value.RemovedFromHome && !kv.Value.Hidden && lib.Get(kv.Key) is not null).ToList();
        Section($"Removed from Home ({removed.Count})");
        if (removed.Count == 0) Info("Apps removed from the home screen stay searchable and appear here.");
        foreach (var (id, _) in removed)
        {
            var b = new GlassButton(Glyph.Add, "Add to Home", glyphSize: 14);
            var appId = id;
            b.Click += () => { _host.Vm.AddToHome(appId); Refresh(); };
            Row(lib.DisplayName(appId), null, b);
        }
    }

    void Display()
    {
        var d = S.Display;
        Section("Display");
        Choice("Show the launcher on", null, new[] { (DisplayTarget.Primary, "Main display"), (DisplayTarget.UnderCursor, "Display with the pointer"), (DisplayTarget.Specific, "A specific display") }, () => d.Target, v => d.Target = v, rerender: true);
        if (d.Target == DisplayTarget.Specific)
        {
            var screens = System.Windows.Forms.Screen.AllScreens;
            var opts = screens.Select((s, i) => (s.DeviceName, $"Display {i + 1} ({s.Bounds.Width}×{s.Bounds.Height}{(s.Primary ? ", main" : "")})")).ToArray();
            Choice("Display", "If this display is disconnected, the main display is used.", opts.Select(o => (o.DeviceName.GetHashCode(), o.Item2)).ToArray(),
                () => (d.DeviceName ?? screens.First(s => s.Primary).DeviceName).GetHashCode(),
                v => d.DeviceName = screens.FirstOrDefault(s => s.DeviceName.GetHashCode() == v)?.DeviceName);
        }
        Section("Scaling");
        Info($"{Brand.Name} is per-monitor DPI aware: icons stay sharp on 4K and OLED panels and the grid is recalculated when you rotate the screen, change resolution or move between displays. Use Layout › Automatic grid to fit the grid to each screen, or Accessibility › Text size to scale text.");
        Slider("Icon size", 40, 220, 2, () => S.Layout.IconSize, v => S.Layout.IconSize = v, Px);
        Toggle("Automatic grid", null, () => S.Layout.AutoGrid, v => S.Layout.AutoGrid = v);
    }

    void Startup()
    {
        var st = S.Startup; var act = S.Activation;
        Section("Sign-in");
        Toggle($"Start {Brand.Name} when I sign in", "Runs quietly in the background so it opens instantly.", () => st.LaunchAtLogin, v => st.LaunchAtLogin = v);
        Toggle("Open full screen right after sign-in", "Like a desktop: the launcher is the first thing you see. Off: it waits on the taskbar.", () => st.ShowAtLogin, v => st.ShowAtLogin = v);
        Toggle("Keep running in the background", $"Off: {Brand.Name} exits when the launcher closes (slower to reopen).", () => act.KeepResident, v => act.KeepResident = v);
        Section("Ways to open");
        Toggle("Show icon in the notification area", null, () => act.TrayIcon, v => act.TrayIcon = v);
        Choice("Hot corner", "Rest the pointer in a screen corner to open the launcher.", new[] { (HotCorner.None, "Off"), (HotCorner.TopLeft, "Top left"), (HotCorner.TopRight, "Top right"), (HotCorner.BottomLeft, "Bottom left"), (HotCorner.BottomRight, "Bottom right") }, () => act.HotCorner, v => act.HotCorner = v);
        Slider("Hot corner delay", 0, 2000, 50, () => act.HotCornerDelayMs, v => act.HotCornerDelayMs = (int)v, Ms);
        Toggle("Open when the PC enters tablet posture", "When a 2-in-1 is folded back or its keyboard is detached.", () => act.OpenOnTabletPosture, v => act.OpenOnTabletPosture = v);
        Toggle("Close when returning to laptop posture", null, () => act.DismissOnLaptopPosture, v => act.DismissOnLaptopPosture = v);
        Section("Taskbar, Start menu and desktop");
        bool pinned = PinService.IsPinnedToTaskbar();
        Button("Taskbar", pinned ? $"{Brand.Name} is pinned to your taskbar." : $"Pin {Brand.Name} for one-tap access. {Brand.Name} shows you the one right-click it takes.",
            Glyph.Pin, pinned ? "Pinned" : "Pin…", () => pinned ? Task.CompletedTask : _host.PinToTaskbar());
        var start = new ToggleSwitch(InstallerService.HasStartMenuShortcut);
        start.Toggled += v => { S.General.StartMenuShortcut = v; PinService.AddToStartMenu(v); Changed(); };
        Row("Start menu", "Shows under All apps and in Start search.", start);
        Button("Pin to Start", $"Adds {Brand.Name} to the pinned apps at the top of Start.", Glyph.Apps, "Show me…", () => _host.PinToTaskbar(startToo: true));
        var desk = new ToggleSwitch(InstallerService.HasDesktopShortcut);
        desk.Toggled += v => InstallerService.SetDesktopShortcut(v);
        Row("Desktop shortcut", null, desk);
        if (!Storage.IsInstalledCopy && !Storage.IsPortable)
            Button("Install for this user", $"Copies {Brand.Name} to your user programs folder and adds it to Settings › Apps. No administrator rights needed.", Glyph.Download, "Install", () => { _host.InstallForUser(); return Task.CompletedTask; });
    }

    void Performance()
    {
        var p = S.Performance;
        Section("Power");
        Choice("Battery saver", "Auto pauses video and animated backgrounds, folder blur and shadows when running on battery.", new[] { (BatterySaver.Off, "Off"), (BatterySaver.Auto, "On battery"), (BatterySaver.Always, "Always") }, () => p.BatterySaver, v => p.BatterySaver = v);
        Toggle("Efficiency mode in the background", $"When no {Brand.Name} window is on screen and nothing is playing, recording, downloading or syncing, {Brand.Name} runs at low power after 10 seconds (Windows' efficiency mode, like Edge's). Anything you do with it — a window, Edges, a shortcut, an alarm or a notification — brings it back at once. Off with Compatibility rendering.", () => p.EfficiencyMode, v => p.EfficiencyMode = v);
        Section("Measurements");
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        Info($"Last open: {(_host.LastOpenMs > 0 ? $"{_host.LastOpenMs:0} ms to first frame" : "not measured yet")}\n" +
             $"Library: {_host.Vm.Library.Count} apps, scanned in {_host.Vm.Library.LastScanDuration.TotalMilliseconds:0} ms\n" +
             $"Memory: {proc.WorkingSet64 / 1048576.0:0} MB working set, {proc.PrivateMemorySize64 / 1048576.0:0} MB private\n" +
             $"Icon cache: {(_host.Vm.Icons.CacheBytes() + WebIconService.CacheBytes()) / 1024.0 / 1024.0:0.0} MB");
        Toggle("Show performance overlay", "Frame rate, open time and memory, measured live.", () => p.ShowPerformanceOverlay, v => p.ShowPerformanceOverlay = v);
        Button("Icon cache", "Icons are re-extracted in the background after clearing.", Glyph.Delete, "Clear", () =>
        {
            _host.Vm.Icons.ClearCache();
            WebIconService.ClearCache(); // web icon previews and iOS Icon Gallery's list (the icons in use stay)
            _host.Toast("Icon cache cleared");
            Refresh();
            return Task.CompletedTask;
        });
    }

    void Accessibility()
    {
        var a = S.Accessibility;
        Slider("Text size", 0.75, 2, 0.05, () => a.TextScale, v => a.TextScale = v, Pct);
        Slider("Minimum touch target", 32, 96, 2, () => a.MinTouchTarget, v => a.MinTouchTarget = v, Px, "Buttons and tiles are never smaller than this.");
        Choice("High contrast", null, new[] { (HighContrastMode.FollowSystem, "Follow Windows"), (HighContrastMode.On, "On"), (HighContrastMode.Off, "Off") }, () => a.HighContrast, v => a.HighContrast = v);
        Toggle("Bold focus indicators", null, () => a.ThickFocus, v => a.ThickFocus = v);
        Toggle("Announce app names", "Screen readers announce each app as you move between them.", () => a.AnnounceNames, v => a.AnnounceNames = v);
        Toggle("Reduce motion", null, () => S.Animations.ReducedMotion, v => S.Animations.ReducedMotion = v);
        Info("Every control works with Narrator and other UI Automation screen readers, and the whole launcher can be used with the keyboard alone.");
    }

    void Backup()
    {
        Section("Backup");
        Button("Export a backup", "Settings, layout, folders, custom shortcuts and icons choices in one file.", Glyph.Upload, "Export…", async () =>
        {
            var file = await _host.SaveFile($"{Brand.Name} backup|*.lgbackup", $"{Brand.Name} {DateTime.Now:yyyy-MM-dd}.lgbackup");
            if (file is null) return;
            File.WriteAllText(file, Data.ExportJson());
            _host.Toast("Backup saved");
        });
        Button("Import a backup", "Replaces your current settings and layout. A safety copy is made first.", Glyph.Download, "Import…", async () =>
        {
            var file = await _host.PickFile($"{Brand.Name} backup|*.lgbackup;*.json", "Import a backup");
            if (file is null) return;
            await Import(File.ReadAllText(file));
        });
        Section("Your data");
        Button("Export my data", "A zip of what you made in the apps: notes, voice memos and transcripts, boards, highlights, Bible notes, calendars (.ics), reminders, photo edits, saved places (GeoJSON), podcasts and feeds (OPML) and browser bookmarks. Not caches, models, voices or passwords.", Glyph.Upload, "Export…",
            () => DataExportUi.RunAsync(_host.Sheets, _host.PickFolder, _host.Toast));
        Section("Automatic backups");
        Info($"{Brand.Name} keeps the previous version of every file and a daily snapshot of the last 10 days.");
        try
        {
            foreach (var f in new DirectoryInfo(Storage.BackupDir).GetFiles("*.lgbackup").OrderByDescending(f => f.LastWriteTime).Take(6))
            {
                var b = new GlassButton(Glyph.Refresh, "Restore", glyphSize: 14);
                var file = f.FullName;
                b.Click += async () => await Import(File.ReadAllText(file));
                Row(f.LastWriteTime.ToString("f", CultureInfo.CurrentCulture), f.Name, b);
            }
        }
        catch { }
        Button("Backups folder", null, Glyph.FolderOpen, "Open", () => { _host.OpenPath(Storage.BackupDir); return Task.CompletedTask; });
        Section("Reset");
        Button("Restore default settings", "Your layout, folders and shortcuts are kept.", Glyph.Refresh, "Restore…", async () =>
        {
            if (!await _host.Sheets.Confirm("Restore default settings?", "All settings return to their defaults. Your home screen layout and shortcuts are not changed.", "Restore", danger: true)) return;
            Data.ResetSettings();
            _host.Toast("Settings restored to defaults");
            Refresh();
        }, danger: true);
    }

    async Task Import(string json)
    {
        if (!await _host.Sheets.Confirm("Restore this backup?", "Your current settings and layout will be replaced. A safety copy is saved first.", "Restore")) return;
        if (Data.Import(json, out var msg))
        {
            _host.Vm.Library.RefreshFromUserData();
            await _host.RescanAsync();
        }
        _host.Toast(msg);
        Refresh();
    }

    /// <summary>
    /// Settings › Default apps: each kind of file or link Arctolite can open, whether it's the default now (Windows'
    /// own choice, read from UserChoice), and "Make default…", which opens Windows' Default apps page for Arctolite
    /// (Windows only lets you choose defaults yourself there).
    /// </summary>
    void DefaultAppsPage()
    {
        Section("Default apps");
        if (Storage.IsPortable)
        {
            Info($"A portable {Brand.Name} doesn't register with Windows. Install it (Settings › About) to make its apps your defaults.");
            return;
        }
        Info("Make Arctolite's apps the ones Windows uses: the browser for web links, Reader for PDFs, e-books and comics, Photos for pictures, and so on. Each app below lists every file type and link it opens, so you know what to pick on Windows' page.");
        _page.Children.Add(new DefaultAppsChecklist(_host) { Margin = new Thickness(0, 0, 0, 8) });
        Button("Repair registration", "Registers Arctolite with Windows again (done by itself after every update).", Glyph.Refresh, "Repair", async () =>
        {
            await Task.Run(() => DefaultAppRegistration.Ensure(PinService.PinTarget));
            _host.Toast("Arctolite is registered with Windows' Default apps");
            Refresh();
        });
        Info("Windows keeps the final say: when another app asks to become the default, Windows may ask you again.");
    }

    void Advanced()
    {
        var se = S.Search; var adv = S.Advanced;
        Section("Search");
        Toggle("Remember recent searches", null, () => se.KeepHistory, v => { se.KeepHistory = v; if (!v) { Data.User.RecentSearches.Clear(); Data.UserUpdated(); } });
        Toggle("Use launch history to rank results", "Counts launches on this PC only.", () => se.TrackUsage, v => se.TrackUsage = v);
        Button("Usage history", null, Glyph.Delete, "Clear", () =>
        {
            foreach (var o in Data.User.Apps.Values) { o.LaunchCount = 0; o.LastLaunched = null; }
            Data.User.RecentSearches.Clear();
            Data.UserUpdated();
            _host.Vm.Library.RebuildSearch();
            _host.Toast("Usage history cleared");
            return Task.CompletedTask;
        });
        Toggle("Show suggestions when search is empty", null, () => se.ShowSuggestions, v => se.ShowSuggestions = v);
        Toggle("Files and folders", "From the Windows Search index (Documents, Desktop, Pictures and the other indexed places).", () => se.Files, v => se.Files = v);
        Toggle("Windows Settings pages", "Type \"bluetooth\" or \"wallpaper\" to open that page of Windows Settings.", () => se.SettingsPages, v => se.SettingsPages = v);
        Toggle("Calculator and conversions", "Answers like 12*(3+4) = 84 or 5 km in miles, right in search. Enter copies the answer.", () => se.QuickAnswers, v => se.QuickAnswers = v);
        Toggle("Dates and world clock", "Answers like days until christmas, 100 days from today or time in Tokyo, worked out on this PC.", () => se.DateAnswers, v => se.DateAnswers = v);
        if (Brand.HasCompanions)
        {
            // Search inside the Arctolite apps: each source can be left out. Hidden and locked apps always are.
            Info("Search inside apps: what's stored on this PC by each app. Hidden and locked apps are always left out.");
            foreach (var (key, name, what) in new[]
            {
                ("notes", "Notes", "Quick notes and recent text files"),
                ("mail", "Mail", "Subjects, senders and previews of downloaded mail"),
                ("messages", "Messages", "Texts from your phone through Phone Link"),
                ("calendar", "Calendar", "Your events, their places and notes"),
                ("reminders", "Reminders", "Reminders and their notes"),
                ("ai", "Arctolite AI chats", "Chat titles and what was said"),
                ("bible", "Bible verses", "References like John 3:16, and words in the translation you read"),
            })
                Toggle(name, what, () => se.SourceOn(key), v => se.SetSource(key, v));
        }
        Toggle("Currency conversion", "100 usd to eur. Downloads the day's exchange rates from open.er-api.com (no account, nothing personal is sent).", () => se.Currency, v => se.Currency = v);
        Toggle("Search the web", $"A row that searches {WebSearch.Name(S.Browser.Search)} (the search engine set for the browser).", () => se.WebSearch, v => se.WebSearch = v);
        Toggle("Touch keyboard button in the search bar", null, () => se.TouchKeyboardButton, v => se.TouchKeyboardButton = v);
        Toggle("Voice search", "Uses Windows speech recognition. Needs a microphone and Online speech recognition turned on in Windows privacy settings.", () => se.VoiceSearch, v => se.VoiceSearch = v);
        Section("Diagnostics");
        Toggle("Save error logs", "Stored only on this PC.", () => adv.ErrorLogging, v => adv.ErrorLogging = v);
        Toggle("Detailed logging", "For troubleshooting. Records timings and discovery details.", () => adv.VerboseLogging, v => adv.VerboseLogging = v);
        Toggle("Compatibility rendering", $"Draws and animates everything the 3.16.3 way: see-through windows (the AI island, Edges, banners, Notification Center), the accent glow's shared clock, no image caching, animations keep running while their window can't be seen, start-up work runs without waiting for Home's first frame, and no memory is given back while idle. Turn on only if something looks or behaves wrong on this PC; applies to windows opened from now on, restart {Brand.Name} to apply it everywhere.", () => adv.CompatibilityRendering, v => adv.CompatibilityRendering = v);
        Choice("Device class", $"Light saves work this PC may struggle with, without changing how anything looks: fewer accent glows turn at once, more start-up work waits until Home is on screen, and idle AI and speech models may be unloaded sooner. Auto picks Light for PCs with an older graphics card or software rendering, less than 8 GB of memory, or 4 logical processors or fewer (this PC: {Arctolite.Core.Settings.DeviceProfile.Detected}).",
            new[] { (Arctolite.Core.Settings.DeviceClassSetting.Auto, "Auto"), (Arctolite.Core.Settings.DeviceClassSetting.Standard, "Standard"), (Arctolite.Core.Settings.DeviceClassSetting.Light, "Light") },
            () => adv.DeviceClass, v => adv.DeviceClass = v);
        Button("Log files", null, Glyph.FolderOpen, "Open", () => { _host.OpenPath(Storage.LogDir); return Task.CompletedTask; });
        Button("Data folder", Storage.DataDir, Glyph.FolderOpen, "Open", () => { _host.OpenPath(Storage.DataDir); return Task.CompletedTask; });
        Info($"{Brand.Name} collects no telemetry and needs no account. Nothing leaves this PC unless you turn on update checks.");
        Section("Updates");
        Toggle("Check for updates automatically", "Once a day, from the GitHub repository below.", () => adv.CheckForUpdates, v => adv.CheckForUpdates = v);
        var repo = new GlassTextBox("owner/repository", adv.UpdateRepository) { Width = 260 };
        repo.Box.LostFocus += (_, _) => { adv.UpdateRepository = repo.Text.Trim(); Changed(); };
        Row("Update source (GitHub)", "Releases from this repository are offered as updates.", repo);
        Button("Check now", null, Glyph.Refresh, "Check", async () =>
        {
            var (info, message) = await UpdateService.CheckAsync(adv.UpdateRepository);
            adv.LastUpdateCheck = DateTime.Now;
            Changed();
            if (info is not null && await _host.Sheets.Confirm($"Update available: {info.Version}", string.IsNullOrWhiteSpace(info.Notes) ? message : info.Notes[..Math.Min(600, info.Notes.Length)], "Open download page"))
                _host.Vm.Launcher.OpenUri(info.Url);
            else if (info is null) _host.Toast(message);
        });
        Section("Reset everything");
        Info($"Like uninstalling and deleting everything, but {Brand.Name} stays installed and starts again as on its first day. Your apps, and files you keep elsewhere, aren't touched.");
        Button("Export my data first", "Keep a zip of your notes, voice memos, boards, calendars and the rest before resetting (also offered when you reset).", Glyph.Upload, "Export…",
            () => DataExportUi.RunAsync(_host.Sheets, _host.PickFolder, _host.Toast));
        Button("Reset everything", "Deletes every setting and all the apps' data (notes, mail, weather places, Player's history, browser data, caches), then starts again as new. Shows the list first.", Glyph.Delete, "Reset…", () => _host.ResetEverything(), danger: true);
    }

    void About()
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 10, 0, 18) };
        try
        {
            // The drawing made for this size (72 at up to 200 % scaling: the 96, 128 or 256 px one), not the .ico's first frame.
            var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var img = new Image { Width = 72, Height = 72, Source = AppIcons.Launcher((int)Math.Ceiling(72 * Math.Max(1, dpi))), SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            head.Children.Add(img);
        }
        catch { }
        var t = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        t.Children.Add(Ui.Text($"{Brand.Name}", 26, Theme.Text, FontWeights.SemiBold));
        string install = Storage.IsPortable ? "Portable" : Storage.IsInstalledCopy ? "Installed for this user" : "Not installed";
        string arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture switch
        {
            System.Runtime.InteropServices.Architecture.X64 => "x64",
            System.Runtime.InteropServices.Architecture.Arm64 => "ARM64",
            var a => a.ToString(),
        };
        t.Children.Add(Ui.Text($"Version {Storage.DisplayVersion} • {install} • {arch}", 14, Theme.SubText));
        if (Storage.BuildDate is { } built)
            t.Children.Add(Ui.Text("Built " + built.ToString("D", CultureInfo.CurrentCulture), 13, Theme.SubText));
        head.Children.Add(t);
        _page.Children.Add(head);
        Info("A full-screen, touch-first app launcher for Windows 10 and 11, with its apps built in. It doesn't replace Explorer, the taskbar or the Start menu, inject into other processes, or need administrator rights.");
        Section("This copy");
        Info($"Version: {Storage.Version}\n" +
             $"Built: {(Storage.BuildDate is { } b ? b.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "unknown")}\n" +
             $"Processor: {arch}\n" +
             $"Mode: {install}\n" +
             $"Program: {Storage.ExePath}\n" +
             $"Data folder: {Storage.DataDir}");
        Button("Copy version info", "For reporting a problem: the version, build, processor and mode.", Glyph.Copy, "Copy", () =>
        {
            try { Clipboard.SetText($"{Brand.Name} {Storage.Version} ({arch}, {install}{(Storage.BuildDate is { } d ? ", built " + d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "")})"); } catch { }
            return Task.CompletedTask;
        });
        Section("Highlights");
        Info("• Paged home screen with folders, a dock, widgets, edit mode, undo and redo\n" +
             "• Built-in apps: Browser, Files, Photos, Player, Music, Mail, Messages, Calendar, Notes, Reader, Maps, Weather, Translate, Arctolite AI and more\n" +
             "• Arctolite Center, the AI island and Edges, all touch-first\n" +
             "• Finds Start menu, Microsoft Store, desktop, Steam, Epic and portable apps, with typo-tolerant search\n" +
             "• Wallpapers, Light, Dark and OLED looks and one shared accent colour\n" +
             "• Backups, profiles, accessibility and privacy switches for the microphone and AI");
        Section("Updating");
        Info($"You have version {Storage.DisplayVersion}. To update, just open a newer {Brand.Name} exe (for example from Downloads): it closes this one, replaces it and starts again. Your apps, layout and settings stay as they are, and there's no need to uninstall first.");
        Section("Credits"); // 3.22.3
        Info("created by burnSYMBOL.com");
        if (Storage.IsInstalledCopy)
        {
            Section("Uninstall");
            Button($"Uninstall {Brand.Name}", "Removes the program, its shortcuts and startup entry. You can keep or delete your settings.", Glyph.Delete, "Uninstall…", () => { _host.Uninstall(); return Task.CompletedTask; }, danger: true);
        }
    }
}
