using Arctolite.Services;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Arctolite.UI.Apps
{
    /// <summary>The colours of one look, as on Windows: Light, Dark or OLED black, all solid.</summary>
    public sealed class AppPalette
    {
        static SolidColorBrush B(uint c) => new(Color.FromUInt32(c));
        public SolidColorBrush Background { get; private set; } = B(0xFF0B0B0D); public SolidColorBrush Card { get; private set; } = B(0xFF1C1C20); public SolidColorBrush CardHover { get; private set; } = B(0xFF26262B); public SolidColorBrush Text { get; private set; } = B(0xFFFFFFFF); public SolidColorBrush SubText { get; private set; } = B(0xA8FFFFFF); public SolidColorBrush Line { get; private set; } = B(0x24FFFFFF); public SolidColorBrush Bar { get; private set; } = B(0xFF1E1E22);
        public bool IsLight { get; private set; } public SolidColorBrush Accent => Skin.AccentBrush; public SolidColorBrush AccentInk => IsLight ? Skin.AccentInkOnLight : Skin.AccentInkOnDark; public SolidColorBrush AccentText => IsLight ? Skin.AccentTextOnLight : Skin.AccentTextOnDark; public SolidColorBrush OnAccent => Skin.OnAccent; static readonly SolidColorBrush None = B(0); public SolidColorBrush AccentOutline => IsLight ? None : Skin.AccentOutlineOnDark; public Color AccentColor => Skin.Accent;
        public AppLook Look { get; private set; } = AppLook.Dark; public AppLook Chosen { get; private set; } = AppLook.Dark; public bool FollowsWindows => Chosen == AppLook.Auto; public IBrush Pane => Background; public SolidColorBrush Solid => Background;
        public static AppPalette For(AppLook look) => For(look, Skin.SystemLight);
        public static AppPalette For(AppLook look, bool light)
        {
            var c = Looks.Normalize(look); var p = new AppPalette { Chosen = c, Look = Looks.Resolve(c, light) };
            if (p.Look == AppLook.Light) { p.IsLight = true; p.Background = B(0xFFF2F2F7); p.Card = B(0xFFFFFFFF); p.CardHover = B(0xFFE9E9EE); p.Text = B(0xFF1C1C1E); p.SubText = B(0xFF6C6C70); p.Line = B(0x22000000); p.Bar = B(0xFFF9F9FB); }
            else if (p.Look == AppLook.Oled) { p.Background = B(0xFF000000); p.Card = B(0xFF121214); p.CardHover = B(0xFF1C1C20); p.Bar = B(0xFF000000); }
            return p;
        }
        /// <summary>A warm page for reading, whatever the app's look is.</summary>
        public static AppPalette Paper() => new() { Chosen = AppLook.Light, Look = AppLook.Light, IsLight = true, Background = B(0xFFF6EEDC), Card = B(0xFFFCF6E8), CardHover = B(0xFFECE2CB), Text = B(0xFF3A2F21), SubText = B(0xFF75654F), Line = B(0x263A2F21), Bar = B(0xFFF9F2E2) };
    }

    public static class LookMenus
    {
        public static List<MenuItemSpec> Items(AppLook current, Action<AppLook> choose, string prefix = "") { var c = Looks.Normalize(current); var l = Looks.Order.Select(k => new MenuItemSpec(c == k ? Glyph.Check : "", prefix + Looks.Name(k), () => choose(k))).ToList(); l.Add(new(c == AppLook.Auto ? Glyph.Check : "", "Match macOS", () => choose(AppLook.Auto))); return l; }
    }
    /// <summary>Chips for an app's look, for settings sheets.</summary>
    public sealed class LookChooser : StackPanel
    {
        public event Action<AppLook>? Chosen; public AppLook Look { get; private set; }
        public LookChooser(AppLook current, IBrush? sub = null) { Look = Looks.Normalize(current); AppLook[] all = [AppLook.Auto, AppLook.Light, AppLook.Dark, AppLook.Oled]; var c = new ChoiceChips(["Match macOS", .. all[1..].Select(Looks.Name)], Array.IndexOf(all, Look)); c.SelectionChanged += i => { Look = all[i]; Chosen?.Invoke(Look); }; Children.Add(c); }
    }

    /// <summary>
    /// The window every app is built on: a large title in the top bar with the app's buttons at the right, the Mac's own
    /// window buttons at the left, and layers for menus, sheets and messages. The same members as on Windows.
    /// </summary>
    public class AppWindow : Window
    {
        protected override Type StyleKeyOverride => typeof(Window);
        public ArctoliteAppInfo App { get; } public AppPalette P { get; private set; } public event Action? LookChanged;
        protected readonly Grid Root = new(); public readonly Grid Body = new(); protected readonly SheetHost Sheets = new(); protected readonly ToastHost Toasts = new(); protected readonly ContextMenuLayer Menu = new(); protected readonly TextBlock TitleText, Subtitle;
        protected readonly StackPanel Actions = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }, Leading = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; protected readonly Border TopBar;
        internal SheetHost SheetLayer => Sheets; internal ContextMenuLayer MenuLayer => Menu; internal ToastHost ToastLayer => Toasts;
        public bool IsFullScreen => WindowState == WindowState.FullScreen;
        /// <summary>Room for the Mac's window buttons at the top left (a full-window layer of an app's own keeps its top-left buttons this far in).</summary>
        public const double WindowControlsInset = 84;

        /// <param name="place">Where the window's size and place are remembered: a second kind of window gives its own name, "" remembers nothing.</param>
        public AppWindow(ArctoliteAppInfo app, AppLook look = AppLook.Auto, double width = 1100, double height = 760, string? place = null)
        {
            App = app; P = AppPalette.For(look); Title = app.Name; FontFamily = Skin.UiFont; MinWidth = 420; MinHeight = 340; Width = width; Height = height; ExtendClientAreaToDecorationsHint = true; ExtendClientAreaTitleBarHeightHint = 46; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            TitleText = Ui.Text(app.ShortLabel, 22, P.Text, FontWeight.Bold); Subtitle = Ui.Text("", 12, P.SubText, FontWeight.Medium); Subtitle.IsVisible = false; var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; titles.Children.Add(TitleText); titles.Children.Add(Subtitle);
            var row = new DockPanel { Background = Brushes.Transparent }; DockPanel.SetDock(Leading, Dock.Left); DockPanel.SetDock(Actions, Dock.Right); row.Children.Add(Leading); row.Children.Add(Actions); row.Children.Add(titles); TopBar = new Border { Child = row, Padding = new Thickness(WindowControlsInset, 9, 14, 7), MinHeight = 52, Background = Brushes.Transparent }; EnableDrag(TopBar);
            Root.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); Root.RowDefinitions.Add(new RowDefinition(GridLength.Star)); Root.Children.Add(TopBar); Grid.SetRow(Body, 1); Root.Children.Add(Body); foreach (var l in new Control[] { Menu, Sheets, Toasts }) { Grid.SetRowSpan(l, 2); Root.Children.Add(l); } Content = Root; ApplyColors();
            AddHandler(KeyDownEvent, (_, e) => { Keyboard.Modifiers = e.KeyModifiers; if (e.Key == Key.Escape && Menu.IsOpen) { Menu.Close(); e.Handled = true; } else if (e.Key == Key.Escape && Sheets.IsOpen) { Sheets.CancelTop(); e.Handled = true; } else if (e.Key == Key.W && e.KeyModifiers == KeyModifiers.Meta) { e.Handled = true; if (!CloseTab()) Close(); } }, RoutingStrategies.Tunnel);
            AddHandler(KeyUpEvent, (_, e) => Keyboard.Modifiers = e.KeyModifiers, RoutingStrategies.Tunnel); AddHandler(PointerPressedEvent, (_, e) => Keyboard.Modifiers = e.KeyModifiers, RoutingStrategies.Tunnel);
            PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) TopBar.Padding = new Thickness(IsFullScreen ? 24 : WindowControlsInset, 9, 14, 7); }; if (place != "") Places.Follow(this, place ?? app.Key); MacApp.SystemLookChanged += OnSystemLook; Closed += (_, _) => MacApp.SystemLookChanged -= OnSystemLook;
        }
        /// <summary>⌘W in an app with tabs: closes one and says true; false (the last one, or no tabs): the window closes.</summary>
        protected virtual bool CloseTab() => false;
        /// <summary>Dragging the control moves the window; a double click zooms it.</summary>
        public void EnableDrag(Control c) => c.PointerPressed += (_, e) => { if (e.Handled || !e.GetCurrentPoint(c).Properties.IsLeftButtonPressed) return; if (e.ClickCount == 2) WindowState = WindowState == WindowState.Normal ? WindowState.Maximized : WindowState.Normal; else BeginMoveDrag(e); };
        void OnSystemLook() { if (P.FollowsWindows) SetLook(AppLook.Auto); else ApplyColors(); }
        public void SetLook(AppLook look) { P = AppPalette.For(look); ApplyColors(); LookChanged?.Invoke(); }
        public List<MenuItemSpec> LookMenuItems(AppLook current, Action<AppLook> choose, string prefix = "") => LookMenus.Items(current, choose, prefix);
        protected IBrush WindowBackground => P.Background;
        void ApplyColors() { Skin.Apply(!P.IsLight); Background = P.Background; Menu.Surface = Sheets.Surface = Toasts.Surface = Skin.Surface; TitleText.Foreground = P.Text; Subtitle.Foreground = P.SubText; RequestedThemeVariant = P.IsLight ? ThemeVariant.Light : ThemeVariant.Dark; }
        public void SetSubtitle(string? t) { Subtitle.Text = t ?? ""; Subtitle.IsVisible = !string.IsNullOrEmpty(t); }
        public void ToggleFullScreen() => WindowState = IsFullScreen ? WindowState.Normal : WindowState.FullScreen;
        public GlassButton IconButton(string glyph, string name, Action act, double size = 36) { var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.42) { Width = size, Height = size, MinWidth = size, MinHeight = size, Margin = new Thickness(3, 0, 0, 0) }; b.SetRest(Brushes.Transparent); b.SetForeground(P.Text); AutomationProperties.SetName(b, name); b.ToolTip = name; b.Click += act; return b; }
        public GlassButton AddAction(string glyph, string name, Action act) { var b = IconButton(glyph, name, act); Actions.Children.Add(b); return b; }
        public void ShowMenu(IReadOnlyList<MenuItemSpec> items, Control? anchor, string? title = null) { Rect r; if (anchor is not null && anchor.IsEffectivelyVisible && anchor.TranslatePoint(default, Root) is { } p) r = new Rect(p, anchor.Bounds.Size); else r = new Rect(MacApp.Pointer(this), new Size(1, 1)); Menu.ZIndex = Sheets.IsOpen ? 5 : 0; /* (a menu of a button in a sheet opens above the sheet) */ Menu.Show(title, items, r); }
        static AppWindow() => AppHost.SaveFailed += m => Dispatcher.UIThread.Post(() => { if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d && (d.Windows.OfType<AppWindow>().FirstOrDefault(w => w.IsActive) ?? d.Windows.OfType<AppWindow>().FirstOrDefault(w => w.IsVisible)) is { } w) w.Toast(m); else Failed?.Invoke(m); });
        internal static Action<string>? Failed;
        public void Toast(string message, string? action = null, Action? act = null) => Toasts.Show(message, action, act);
        public Border Card(Control? child = null, double radius = 14, Thickness? padding = null) => new() { Background = P.Card, CornerRadius = new CornerRadius(radius), Padding = padding ?? new Thickness(14), Child = child };
        public TextBlock Text(string text, double size = 14, bool sub = false, FontWeight? weight = null, bool wrap = false) => Ui.Text(text, size, sub ? P.SubText : P.Text, weight, wrap);
        /// <summary>
        /// The app's settings sheet (⌘, and the ⋯ menu): the look, then what <paramref name="add"/> puts in, then what all apps share.
        /// </summary>
        public Task SettingsSheet(AppLook look, Action<AppLook> setLook, Action<StackPanel>? add = null) => Sheets.IsOpen ? Task.CompletedTask : Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel { Margin = new Thickness(10, 0, 22, 8) }; var c = Ui.Text("Appearance", 13, Skin.SubText, FontWeight.SemiBold); c.Margin = new Thickness(0, 0, 0, 4); s.Children.Add(c); var l = new LookChooser(look); l.Chosen += v => { setLook(v); SetLook(v); }; s.Children.Add(l);
            add?.Invoke(s); s.Children.Add(SharedSettingsPanel()); var root = new DockPanel(); var h = SheetHost.Header("Settings"); h.Margin = new Thickness(10, 0, 0, 12); DockPanel.SetDock(h, Dock.Top); root.Children.Add(h);
            var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); var b = SheetHost.Buttons(ok); b.Margin = new Thickness(0, 10, 10, 4); DockPanel.SetDock(b, Dock.Bottom); root.Children.Add(b); root.Children.Add(new ScrollViewer { Content = s, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); return root;
        }, 580);
        /// <summary>A row for a settings sheet: a title, a line of detail and a switch.</summary>
        public static Control SwitchRow(string title, string detail, bool on, Action<bool> set) { var g = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; var sw = new ToggleSwitch(on); sw.Toggled += set; AutomationProperties.SetName(sw, title); DockPanel.SetDock(sw, Dock.Right); g.Children.Add(sw); var x = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) }; x.Children.Add(Ui.Text(title, 14)); if (detail.Length > 0) x.Children.Add(Ui.Text(detail, 12, Skin.SubText, wrap: true)); g.Children.Add(x); return g; }
        /// <summary>A small heading for a settings sheet.</summary>
        public static Control SettingsCaption(string text) { var c = Ui.Text(text, 13, Skin.SubText, FontWeight.SemiBold); c.Margin = new Thickness(0, 16, 0, 4); return c; }

        /// <summary>What every app's settings share: the accent, the glow and motion, and who made it.</summary>
        public Control SharedSettingsPanel()
        {
            var s = SharedSettings.Now; var root = new StackPanel(); void Cap(string t) { var c = Ui.Text(t, 13, Skin.SubText, FontWeight.SemiBold); c.Margin = new Thickness(0, 16, 0, 4); root.Children.Add(c); } void Done() { SharedSettings.Save(); ApplyColors(); LookChanged?.Invoke(); }
            Cap("Accent, in every Arctolite app"); string[] keys = ["black", "blue", "mac"]; int at = Array.IndexOf(keys, s.Accent); var chips = new ChoiceChips(["Black", "Arctolite blue", "From macOS", "My own"], at < 0 ? 3 : at); root.Children.Add(chips); var own = new ColorPicker(at < 0 ? s.Accent : "#15CEEB") { IsVisible = at < 0, Margin = new Thickness(0, 8, 0, 0) }; own.ColorChanged += c => { s.Accent = c; Done(); }; root.Children.Add(own); chips.SelectionChanged += i => { own.IsVisible = i == 3; if (i < 3) { s.Accent = keys[i]; Done(); } };
            void Switch(string t, string d, bool on, Action<bool> set) { var g = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; var sw = new ToggleSwitch(on); sw.Toggled += v => { set(v); Done(); }; DockPanel.SetDock(sw, Dock.Right); g.Children.Add(sw); var x = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) }; x.Children.Add(Ui.Text(t, 14)); x.Children.Add(Ui.Text(d, 12, Skin.SubText, wrap: true)); g.Children.Add(x); root.Children.Add(g); }
            Switch("Accent glow", "The coloured glow around accent buttons and switches. It never moves, so it costs nothing.", s.Glow, v => s.Glow = v); Switch("Motion", "Short movements when things open and change.", s.Motion, v => s.Motion = v);
            Cap("About"); root.Children.Add(Ui.Text($"{App.Name} {Storage.DisplayVersion} for Mac", 13)); root.Children.Add(Ui.Text("created by burnSYMBOL.com", 13, Skin.SubText)); return root;
        }
    }

    /// <summary>Remembers where each app's window was.</summary>
    static class Places
    {
        sealed class Place { public double W { get; set; } public double H { get; set; } public int X { get; set; } public int Y { get; set; } public bool Max { get; set; } }
        static readonly Dictionary<string, Place> All = Read(); static string At => Path.Combine(Storage.AppsRoot, "windows.json");
        static Dictionary<string, Place> Read() { try { return File.Exists(At) ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Place>>(File.ReadAllText(At)) ?? [] : []; } catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { return []; } }
        public static void Follow(Window w, string key)
        {
            if (MacApp.Headless) return; if (All.TryGetValue(key, out var p) && p.W > 200) { w.Width = p.W; w.Height = p.H; if (p.Max) w.WindowState = WindowState.Maximized; w.Opened += (_, _) => { if (!p.Max && w.Screens.All.Any(s => s.WorkingArea.Contains(new PixelPoint(p.X + 60, p.Y + 20)))) w.Position = new PixelPoint(p.X, p.Y); }; }
            w.Closing += (_, _) => { All[key] = new Place { W = w.WindowState == WindowState.Normal ? w.Width : p?.W ?? 1100, H = w.WindowState == WindowState.Normal ? w.Height : p?.H ?? 760, X = w.Position.X, Y = w.Position.Y, Max = w.WindowState == WindowState.Maximized }; try { Storage.Put(At, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(All)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } };
        }
    }
}

namespace Arctolite
{
    /// <summary>Starts an app: one program, its window, files opened from Finder, the menu bar.</summary>
    public static class MacApp
    {
        public static bool Headless { get; set; } public static ArctoliteAppInfo Info { get; private set; } = ArctoliteApps.All[0]; public static event Action? SystemLookChanged; internal static void RaiseLook() => SystemLookChanged?.Invoke();
        static Func<Window> _window = () => new Window(); static Action<IReadOnlyList<string>>? _open; static readonly List<string> Waiting = []; static bool _up;
        /// <summary>The app's own menu bar entries (File, Playback…), added after the app's menu.</summary>
        public static Action<NativeMenu>? Menus { get; set; }
        /// <summary>Opens the app's settings (the ⌘, entry); null: no such entry.</summary>
        public static Action? Settings { get; set; }
        /// <summary>Addresses of the app's own kind ("arctolite-ai:…", CFBundleURLTypes in bundle.sh), once the window is there. Anyone may have made them: treat them as such.</summary>
        public static Action<string>? Links { get; set; }
        /// <summary>The app was opened again while it runs (Finder, the Dock) and may have no window on screen.</summary>
        public static Action? Reopened { get; set; }
        static readonly List<string> WaitingLinks = [];
        internal static void OpenLink(string address) { if (Links is null || WaitingLinks.Count >= 5) return; WaitingLinks.Add(address); if (_up) FlushLinks(); }
        static void FlushLinks() { var l = WaitingLinks.ToList(); WaitingLinks.Clear(); foreach (var a in l) Links?.Invoke(a); }
        internal static Point Last; public static Point Pointer(Window w) => Last;

        /// <param name="open">Files opened with the app, once the window is there.</param>
        public static int Run(string key, string[] args, Func<Window> window, Action<IReadOnlyList<string>>? open = null)
        {
            // A check must never become a real window (and with it a camera, a library or somebody's mail): an app that doesn't know the flag says so and ends.
            if (args.Any(a => a is "--check" or "--self-test")) { Console.Error.WriteLine("This app has no such check, or it was asked for in another way. Nothing was opened."); return 2; }
            Setup(key, window, open); Waiting.AddRange(args.Where(a => File.Exists(a) || Directory.Exists(a)).Select(Path.GetFullPath)); AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Crash", e.ExceptionObject as Exception); TaskScheduler.UnobservedTaskException += (_, e) => { Log.Warn("Task: " + e.Exception.GetBaseException().Message); e.SetObserved(); };
            try { return Builder().StartWithClassicDesktopLifetime(args); } catch (Exception e) { Log.Error("Start-up failed", e); return 1; }
        }
        internal static void Setup(string key, Func<Window> window, Action<IReadOnlyList<string>>? open = null) { Info = ArctoliteApps.Get(key); Log.File_ = key; _window = window; _open = open; }
        // Avalonia keeps 28 MB on the graphics chip; one sharp full window is 14, so pictures were sent again for every frame.
        public static AppBuilder Builder() => AppBuilder.Configure<ArctoliteApplication>().UsePlatformDetect().With(new SkiaOptions { MaxGpuResourceSizeBytes = 160L << 20 }).WithInterFont().LogToTrace();
        internal static void Open(IEnumerable<string> files) { Waiting.AddRange(files); if (_up && Waiting.Count > 0) { var l = Waiting.ToList(); Waiting.Clear(); _open?.Invoke(l); } }
        internal static Window Make() => Wire(_window());
        static Window Wire(Window w) { UI.Touch.Watch(w); if (Environment.GetEnvironmentVariable("ARCTOLITE_ONTOP") is not null) w.Topmost = true; /* live tests: seen, though not in front */ w.Deactivated += (_, _) => CalmCaret.Still(); w.AddHandler(InputElement.PointerPressedEvent, (_, e) => Last = e.GetPosition(w), RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true); return w; }
        /// <summary>The app's own menus and, as in every Mac app, one for the window at the end (added to the app's own "Window" when it has one).</summary>
        internal static NativeMenu Bar(Window w)
        {
            var m = new NativeMenu(); Menus?.Invoke(m); var own = m.Items.OfType<NativeMenuItem>().FirstOrDefault(i => i.Header == "Window"); if (own is null) m.Items.Add(own = new NativeMenuItem("Window") { Menu = new NativeMenu() });
            var small = new NativeMenuItem("Minimize") { Gesture = new KeyGesture(Key.M, KeyModifiers.Meta) }; small.Click += (_, _) => w.WindowState = WindowState.Minimized; var zoom = new NativeMenuItem("Zoom"); zoom.Click += (_, _) => { if (w.CanResize) w.WindowState = w.WindowState == WindowState.Normal ? WindowState.Maximized : WindowState.Normal; };
            own.Menu!.Items.Insert(0, small); own.Menu.Items.Insert(1, zoom); if (own.Menu.Items.Count > 2) own.Menu.Items.Insert(2, new NativeMenuItemSeparator()); return m;
        }
        /// <summary>A second window of an app that has several (⌘N). The app then ends with its last window.</summary>
        public static Window Another()
        {
            var w = Make(); if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d) d.ShutdownMode = ShutdownMode.OnLastWindowClose; if (!Headless) NativeMenu.SetMenu(w, Bar(w)); w.Show(); return w;
        }
        /// <summary>Shows a window of another kind beside the main one (Mail's message being written). The app then ends with its last window.</summary>
        public static void Beside(Window w)
        {
            Wire(w); if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d) d.ShutdownMode = ShutdownMode.OnLastWindowClose; if (!Headless) NativeMenu.SetMenu(w, Bar(w)); w.Show();
        }
        /// <summary>The window system is there. Before this nothing may touch Dispatcher.UIThread, least of all an answer from macOS on another thread: the first to touch it becomes "the UI thread", and the start fails.</summary>
        internal static event Action? Ready; internal static void RaiseReady() { var r = Ready; Ready = null; r?.Invoke(); }
        internal static void Up() { _up = true; Open([]); FlushLinks(); }
    }

    /// <summary>
    /// The text cursor blinks only for a few seconds after typing or clicking, in the window in front, then stays solid:
    /// every blink wakes the screen's drawing clock, some fifteen times a second while nothing happens.
    /// </summary>
    static class CalmCaret
    {
        static readonly DispatcherTimer Rest = new() { Interval = TimeSpan.FromSeconds(8) }; static WeakReference<TextBox>? _box; static bool _hooked;
        public static void Hook()
        {
            if (_hooked) return; _hooked = true; Rest.Tick += (_, _) => Still();
            InputElement.GotFocusEvent.AddClassHandler<TextBox>((t, _) => Blink(t), handledEventsToo: true); InputElement.KeyDownEvent.AddClassHandler<TextBox>((t, _) => Blink(t), handledEventsToo: true); InputElement.PointerPressedEvent.AddClassHandler<TextBox>((t, _) => Blink(t), RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
        }
        static void Blink(TextBox t) { if (TopLevel.GetTopLevel(t) is Window { IsActive: false }) { t.CaretBlinkInterval = TimeSpan.Zero; return; } if (_box is null || !_box.TryGetTarget(out var o) || o != t) { Still(); _box = new(t); } if (t.CaretBlinkInterval == TimeSpan.Zero) t.CaretBlinkInterval = TimeSpan.FromMilliseconds(530); Rest.Stop(); Rest.Start(); }
        /// <summary>Stops the blinking (also when the window goes behind others).</summary>
        public static void Still() { Rest.Stop(); if (_box is not null && _box.TryGetTarget(out var t)) t.CaretBlinkInterval = TimeSpan.Zero; }
    }

    public sealed class ArctoliteApplication : Application
    {
        public override void Initialize()
        {
            SharedSettings.Load(); CalmCaret.Hook(); Name = MacApp.Info.Name; Styles.Add(new FluentTheme()); Styles.Add(Look()); if (!MacApp.Headless) Arctolite.UI.Anim.Reduced = Mac.ReduceMotion; Arctolite.UI.Apps.Looks.ReadWindowsLight = () => Arctolite.UI.Skin.SystemLight; Arctolite.UI.Skin.Apply(!Arctolite.UI.Skin.SystemLight);
            if (!MacApp.Headless) { var m = new NativeMenu(); var about = new NativeMenuItem("About " + Name); about.Click += (_, _) => (((IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!).MainWindow as Arctolite.UI.Apps.AppWindow)?.Toast($"{Name} {Storage.DisplayVersion} · created by burnSYMBOL.com"); m.Items.Add(about); if (MacApp.Settings is not null) { m.Items.Add(new NativeMenuItemSeparator()); var s = new NativeMenuItem("Settings…") { Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta) }; s.Click += (_, _) => MacApp.Settings?.Invoke(); m.Items.Add(s); } NativeMenu.SetMenu(this, m); }
        }
        static Styles Look()
        {
            var s = new Styles(); void St(Func<Selector?, Selector> sel, params (AvaloniaProperty P, object? V)[] set) { var st = new Style(sel); foreach (var (p, v) in set) st.Setters.Add(new Setter(p, v)); s.Add(st); }
            St(x => x.OfType<TextBox>(), (TemplatedControl.BorderThicknessProperty, new Thickness(1)), (TemplatedControl.CornerRadiusProperty, new CornerRadius(10)), (TemplatedControl.BorderBrushProperty, UI.Skin.GlassStroke), (TemplatedControl.BackgroundProperty, UI.Skin.GlassFill)); // on the box itself: its template takes them from there at rest
            St(x => x.OfType<TextBox>().Class("plain"), (TemplatedControl.BorderBrushProperty, Brushes.Transparent), (TemplatedControl.BackgroundProperty, Brushes.Transparent));
            foreach (var st in new[] { "", ":pointerover", ":focus" }) St(x => { var t = x.OfType<TextBox>(); if (st != "") t = t.Class(st); return t.Template().OfType<Border>().Name("PART_BorderElement"); }, (Border.BackgroundProperty, UI.Skin.GlassFill), (Border.BorderBrushProperty, st == ":focus" ? UI.Skin.AccentInk : UI.Skin.GlassStroke), (Border.BorderThicknessProperty, new Thickness(1)));
            St(x => x.OfType<TextBox>().Class("plain").Template().OfType<Border>().Name("PART_BorderElement"), (Border.BackgroundProperty, Brushes.Transparent), (Border.BorderThicknessProperty, new Thickness(0))); St(x => x.OfType<TextBox>().Class("plain").Class(":focus").Template().OfType<Border>().Name("PART_BorderElement"), (Border.BackgroundProperty, Brushes.Transparent), (Border.BorderThicknessProperty, new Thickness(0))); St(x => x.OfType<TextBox>().Class("plain").Class(":pointerover").Template().OfType<Border>().Name("PART_BorderElement"), (Border.BackgroundProperty, Brushes.Transparent), (Border.BorderThicknessProperty, new Thickness(0)));
            return s;
        }
        public override void OnFrameworkInitializationCompleted()
        {
            MacApp.RaiseReady();
            Dispatcher.UIThread.UnhandledException += (_, e) => { Log.Error("UI error", e.Exception); if (!MacApp.Headless) { e.Handled = true; ((ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as Arctolite.UI.Apps.AppWindow)?.Toast("Something went wrong: " + e.Exception.Message); } };
            if (PlatformSettings is { } ps) ps.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(MacApp.RaiseLook);
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
            {
                d.ShutdownMode = ShutdownMode.OnMainWindowClose; var w = MacApp.Make(); d.MainWindow = w; if (!MacApp.Headless) NativeMenu.SetMenu(w, MacApp.Bar(w)); w.Opened += (_, _) => MacApp.Up();
                if (this.TryGetFeature<IActivatableLifetime>() is { } act) act.Activated += (_, e) => { if (e is FileActivatedEventArgs f) MacApp.Open(f.Files.Select(i => i.TryGetLocalPath()).OfType<string>()); else if (e is ProtocolActivatedEventArgs u) MacApp.OpenLink(u.Uri.OriginalString); else if (e.Kind == ActivationKind.Reopen) MacApp.Reopened?.Invoke(); };
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}
