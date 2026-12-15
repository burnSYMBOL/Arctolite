using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Arctolite.Services;

namespace Arctolite.UI.Apps;

/// <summary>
/// Colours for one <see cref="AppLook"/>. Apps use these instead of hard-coded colours. Every surface is solid: Light,
/// Dark and OLED black are opaque looks.
/// </summary>
public sealed class AppPalette
{
    public SolidColorBrush Background { get; private set; } = new(Color.FromRgb(0x0B, 0x0B, 0x0D));
    /// <summary>Cards, rows and panels on the background.</summary>
    public SolidColorBrush Card { get; private set; } = new(Color.FromRgb(0x1C, 0x1C, 0x20));
    public SolidColorBrush CardHover { get; private set; } = new(Color.FromRgb(0x26, 0x26, 0x2B));
    public SolidColorBrush Text { get; private set; } = new(Colors.White);
    public SolidColorBrush SubText { get; private set; } = new(Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF));
    public SolidColorBrush Line { get; private set; } = new(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
    /// <summary>The bars (top, tab bar): solid, a step off the background.</summary>
    public SolidColorBrush Bar { get; private set; } = new(Color.FromRgb(0x1E, 0x1E, 0x22));
    /// <summary>Dark text on light surfaces (Light, and "match Windows" while Windows is set to light).</summary>
    public bool IsLight { get; private set; }
    /// <summary>
    /// The shared Arctolite accent (black #000000 by default; Arctolite Launch's Settings › Appearance ›
    /// Accent color). Every app's buttons, switches and highlights should use this — the same as
    /// <see cref="Theme.AccentBrush"/>, which updates in place.
    /// </summary>
    public SolidColorBrush Accent => Theme.AccentBrush;
    /// <summary>
    /// The accent for text, glyphs, links and thin lines on this look: the accent when it stands out, otherwise near-white
    /// (dark looks) or near-black (light look), so a black accent never writes black on black. Live and shared.
    /// </summary>
    public SolidColorBrush AccentInk => IsLight ? Theme.AccentInkOnLight : Theme.AccentInkOnDark;
    /// <summary>
    /// 3.20.1: the accent for text, links, icons and labels on this look at a readable 3:1 (hue kept, lightened on dark /
    /// darkened on light; black or grey accents become the text colour). Live and shared: assign it, never freeze it.
    /// </summary>
    public SolidColorBrush AccentText => IsLight ? Theme.AccentTextOnLight : Theme.AccentTextOnDark;
    /// <summary>Text and glyphs on an accent fill (<see cref="Accent"/>): white or black for the live accent.</summary>
    public SolidColorBrush OnAccent => Theme.OnAccent;
    /// <summary>
    /// The thin light outline an accent-filled shape needs on this look (black on a dark look); transparent when it
    /// doesn't. Use it as the BorderBrush of a Border filled with <see cref="Accent"/> (see <see cref="Ui.AccentFill"/>).
    /// </summary>
    public SolidColorBrush AccentOutline => IsLight ? TransparentOutline : Theme.AccentOutlineOnDark;
    static readonly SolidColorBrush TransparentOutline = new(Colors.Transparent);
    /// <summary>The shared accent as a colour (see <see cref="Accent"/>).</summary>
    public Color AccentColor => Theme.Accent;
    /// <summary>The look these colours draw: Light, Dark or OLED black (never Auto: that's resolved from Windows).</summary>
    public AppLook Look { get; private set; } = AppLook.Dark;
    /// <summary>The look as chosen: Light, Dark, OLED black, or Auto (match Windows).</summary>
    public AppLook Chosen { get; private set; } = AppLook.Dark;
    /// <summary>The look follows Windows' light/dark setting (and changes with it).</summary>
    public bool FollowsWindows => Chosen == AppLook.Auto;
    /// <summary>For big panels that sit on the window's background: the background itself.</summary>
    public Brush Pane => Background;
    /// <summary>
    /// An opaque version of <see cref="Background"/> (it is opaque in every look): for web pages, drawers over content
    /// and covers that must hide what's under them.
    /// </summary>
    public SolidColorBrush Solid => Background;

    /// <summary>The colours for a look. Auto (match Windows) is Light or Dark from Windows' setting right now.</summary>
    public static AppPalette For(AppLook look) => For(look, Looks.FollowsWindows(look) && SystemTheme.IsLight);

    public static AppPalette For(AppLook look, bool windowsLight)
    {
        var chosen = Looks.Normalize(look);
        var p = new AppPalette { Chosen = chosen, Look = Looks.Resolve(chosen, windowsLight) };
        switch (p.Look)
        {
            case AppLook.Light:
                p.IsLight = true;
                p.Background = new(Color.FromRgb(0xF2, 0xF2, 0xF7));
                p.Card = new(Colors.White);
                p.CardHover = new(Color.FromRgb(0xE9, 0xE9, 0xEE));
                p.Text = new(Color.FromRgb(0x1C, 0x1C, 0x1E));
                p.SubText = new(Color.FromRgb(0x6C, 0x6C, 0x70));
                p.Line = new(Color.FromArgb(0x22, 0, 0, 0));
                p.Bar = new(Color.FromRgb(0xF9, 0xF9, 0xFB));
                break;
            case AppLook.Oled:
                p.Background = new(Colors.Black);
                p.Card = new(Color.FromRgb(0x12, 0x12, 0x14));
                p.CardHover = new(Color.FromRgb(0x1C, 0x1C, 0x20));
                p.Bar = new(Color.FromRgb(0x0C, 0x0C, 0x0E));
                break;
        }
        return p;
    }
}

/// <summary>
/// The window every newer Arctolite app is built on, so they all look and behave alike: borderless, a large title
/// at the top left (iOS style) with the app's buttons at the right, drag the top bar to move, double-click it to
/// maximize. Small window buttons (full screen, minimize, maximize / restore, close) sit top right on their own layer
/// above everything else (the app's own layers, Now Playing views, sheets), so nothing can cover them. Layers for
/// sheets, menus and toasts sit above <see cref="Body"/>. Opens full screen (covering the taskbar) unless the user
/// left full screen in this app last time; leaving full screen gives a maximized window. F11 toggles full screen,
/// Alt+F4 closes.
/// </summary>
public class AppWindow : Window
{
    public ArctoliteAppInfo App { get; }
    public AppPalette P { get; private set; }
    /// <summary>Raised after <see cref="SetLook"/> changes the palette: rebuild or recolour anything custom.</summary>
    public event Action? LookChanged;

    protected readonly Grid Root = new();
    /// <summary>Where the app puts its content (below the top bar).</summary>
    public readonly Grid Body = new();
    protected readonly SheetHost Sheets = new();
    protected readonly ToastHost Toasts = new();
    protected readonly ContextMenuLayer Menu = new();
    protected readonly TextBlock TitleText;
    protected readonly TextBlock Subtitle;
    /// <summary>The app's own buttons in the top bar, left of the window buttons.</summary>
    protected readonly StackPanel Actions = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    /// <summary>Space left of the title (a back button, for example).</summary>
    protected readonly StackPanel Leading = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    protected readonly Border TopBar;
    protected readonly WindowButtons WindowControls;
    /// <summary>The window buttons' own layer (top right, above everything in <see cref="Root"/>).</summary>
    readonly Border _controlsLayer;
    /// <summary>The shared buttons every app gets ("Send to", "Ask AI"), right of the app's own, left of the window buttons.</summary>
    readonly StackPanel _shared = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    GlassButton? _askAI, _sendTo;
    Func<IAppContext?>? _context;
    /// <summary>Room kept in the top bar under the window buttons, so the app's buttons never sit beneath them.</summary>
    readonly FrameworkElement _controlsSpace = new Border { IsHitTestVisible = false };

    bool _fullScreen;
    public bool IsFullScreen => _fullScreen;
    /// <summary>
    /// Opens full screen (unless the user left full screen in this app last time). Secondary windows (a compose
    /// window) say no.
    /// </summary>
    protected virtual bool OpensFullScreen => true;
    /// <summary>
    /// How much room the window buttons take at the top right (from the window's right edge). A full-window layer of an
    /// app's own (a Now Playing view) keeps its top-right buttons this far in, since the window buttons stay on top.
    /// </summary>
    public const double WindowControlsInset = 190;

    public AppWindow(ArctoliteAppInfo app, AppLook look = Looks.DefaultLook, double width = 1100, double height = 760)
    {
        App = app;
        P = AppPalette.For(look);
        Title = app.Name;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        FontFamily = Theme.UiFont;
        // The whole .ico: Windows picks the 16–32 px drawings for the title bar, taskbar and Alt+Tab.
        Icon = AppIcons.Window(app.Pascal) ?? AppHost.Icon(app);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
        Stylus.SetIsPressAndHoldEnabled(this, false);
        var wa = SystemParameters.WorkArea;
        Width = Math.Min(width, wa.Width);
        Height = Math.Min(height, wa.Height);
        Left = wa.Left + (wa.Width - Width) / 2;
        Top = wa.Top + (wa.Height - Height) / 2;
        MinWidth = 380;
        MinHeight = 320;

        TitleText = Ui.Text(app.Name.Replace("Arctolite ", ""), 30, P.Text, FontWeights.Bold);
        TitleText.FontFamily = Theme.DisplayFont;
        TitleText.TextTrimming = TextTrimming.CharacterEllipsis;
        Subtitle = Ui.Text("", 14, P.SubText, FontWeights.SemiBold);
        Subtitle.Visibility = Visibility.Collapsed;
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(TitleText);
        titles.Children.Add(Subtitle);

        WindowControls = new WindowButtons(this, ToggleFullScreen, () => _fullScreen, 38);
        _controlsLayer = new Border
        {
            Child = WindowControls, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 14, 12, 0), Padding = new Thickness(2), CornerRadius = new CornerRadius(21),
        };
        Grid.SetRowSpan(_controlsLayer, 2);
        Panel.SetZIndex(_controlsLayer, 10000);
        var row = new DockPanel { Background = Brushes.Transparent, LastChildFill = true };
        DockPanel.SetDock(Leading, Dock.Left);
        DockPanel.SetDock(_controlsSpace, Dock.Right);
        DockPanel.SetDock(_shared, Dock.Right);
        DockPanel.SetDock(Actions, Dock.Right);
        row.Children.Add(Leading);
        row.Children.Add(_controlsSpace);
        row.Children.Add(_shared);
        row.Children.Add(Actions);
        row.Children.Add(titles);
        WindowButtons.EnableDrag(row, this, () => !_fullScreen);
        TopBar = new Border { Child = row, Padding = new Thickness(24, 14, 14, 10) };
        _controlsLayer.SizeChanged += (_, _) => PlaceControls();
        TopBar.SizeChanged += (_, _) => PlaceControls();
        TopBar.IsVisibleChanged += (_, _) => PlaceControls();

        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition());
        Root.Children.Add(TopBar);
        Grid.SetRow(Body, 1);
        Root.Children.Add(Body);
        foreach (var layer in new UIElement[] { Menu, Sheets, Toasts }) { Grid.SetRowSpan(layer, 2); Root.Children.Add(layer); }
        Root.Children.Add(_controlsLayer);
        Content = Root;
        ApplyColors();

        PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            // F11 (Shift+F11 is the app's: Notes' distraction-free writing).
            if (key == Key.F11 && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { ToggleFullScreen(); e.Handled = true; }
            else if (key == Key.Escape && Menu.IsOpen) { Menu.Close(); e.Handled = true; }
            else if (key == Key.Escape && Sheets.IsOpen) { Sheets.CancelTop(); e.Handled = true; }
            // (Esc no longer leaves full screen: every app opens full screen, and Esc belongs to the app.)
            else if (key == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt) { Close(); e.Handled = true; }
        };
        SourceInitialized += (_, _) =>
        {
            AppHost.ApplyIdentity(new WindowInteropHelper(this).Handle, app);
            ApplyColors();
            // Full screen by default (covering the taskbar), unless the user left it in this app last time.
            if (OpensFullScreen && WindowButtons.StartsFullScreen(app.Key)) SetFullScreen(true, remember: false);
        };
        WindowButtons.KeepAboveTaskbarWhileActive(this, () => _fullScreen);
        SystemTheme.Hook();
        SystemTheme.Changed += OnWindowsThemeChanged;
        Closed += (_, _) => SystemTheme.Changed -= OnWindowsThemeChanged;
        AppContexts.AskAIButtonChanged += UpdateSharedButtons;
        Action<bool> aiSwitch = _ => UpdateSharedButtons(); // "Use AI features" in Settings
        Arctolite.Core.Settings.AIGate.Changed += aiSwitch;
        Closed += (_, _) => { AppContexts.AskAIButtonChanged -= UpdateSharedButtons; Arctolite.Core.Settings.AIGate.Changed -= aiSwitch; };
        LookChanged += () => { _askAI?.SetForeground(P.Text); _sendTo?.SetForeground(P.Text); };
        UpdateSharedButtons();
    }

    // ───────── shared across apps: Ask AI, Send to ─────────

    /// <summary>
    /// Tells "Ask AI" and "Send to" what this app shows (one line in an app's constructor). The provider runs on the UI
    /// thread when a button is tapped; it may return null when there's nothing in view. Registering shows "Send to".
    /// </summary>
    public void RegisterContext(Func<IAppContext?> provider)
    {
        _context = provider;
        AppContexts.Register(this, provider);
        UpdateSharedButtons();
    }

    /// <summary>What the app shows right now (null when it registered nothing or has nothing in view).</summary>
    public IAppContext? CurrentContext() => _context is null ? null : AppContexts.For(this);

    /// <summary>
    /// For an app whose context needs a moment (the selected text of a web view): used by the Ask AI button instead of
    /// the provider given to <see cref="RegisterContext"/>.
    /// </summary>
    public Func<Task<IAppContext?>>? AskContextAsync { get; set; }

    async Task AskAI()
    {
        IAppContext? ctx = null;
        try { ctx = AskContextAsync is { } f ? await f() : CurrentContext(); }
        catch (Exception ex) { Arctolite.Services.Log.Info("Ask AI context: " + ex.Message); ctx = CurrentContext(); }
        AI.Suite.QuickAskBar.AskAbout(ctx, App.Name);
    }

    /// <summary>Arctolite AI itself (and any window that says no) has no "Ask AI" button.</summary>
    protected virtual bool ShowsAskAI => App.Key != "ai";

    /// <summary>The sheets layer, for shared sheets (Send to).</summary>
    internal SheetHost SheetLayer => Sheets;

    void UpdateSharedButtons()
    {
        bool ask = ShowsAskAI && AppContexts.AskAIButton && Arctolite.Core.Settings.AIGate.Enabled;
        if (ask && _askAI is null)
        {
            // The one Ask AI button: the quick-ask panel with what the app shows as a chip, a question field, Ask and Summarise.
            _askAI = IconButton(Glyph.Smart, "Ask or summarise with Arctolite AI", () => _ = AskAI());
            _shared.Children.Add(_askAI);
        }
        if (_askAI is not null) _askAI.Visibility = ask ? Visibility.Visible : Visibility.Collapsed;
        if (_context is not null && _sendTo is null)
        {
            _sendTo = IconButton("\uE72D", "Send to…", () => _ = SendTo.ShowAsync(this, CurrentContext()));
            _shared.Children.Insert(0, _sendTo);
        }
    }

    /// <summary>Windows switched between light and dark: a window that matches Windows follows.</summary>
    void OnWindowsThemeChanged()
    {
        if (!P.FollowsWindows) return;
        P = AppPalette.For(AppLook.Auto);
        ApplyColors();
        LookChanged?.Invoke();
    }

    /// <summary>Switches Light / Dark / OLED black / match Windows and recolours the frame; the app recolours its own content on <see cref="LookChanged"/>.</summary>
    public void SetLook(AppLook look)
    {
        P = AppPalette.For(look);
        ApplyColors();
        LookChanged?.Invoke();
    }

    /// <summary>
    /// The looks for an app's menu: Light, Dark and OLED black with a check on the one in effect, then "Match Windows"
    /// (checked, with "Matches Windows" as its hint, while <paramref name="current"/> follows Windows).
    /// </summary>
    public List<MenuItemSpec> LookMenuItems(AppLook current, Action<AppLook> choose, string prefix = "") => LookMenus.Items(current, choose, prefix);

    /// <summary>The window's own background for the look (apps that repaint it use this).</summary>
    protected Brush WindowBackground => P.Background;

    void ApplyColors()
    {
        Background = WindowBackground;
        // Menus, sheets and toasts: solid, so they read over any content.
        Menu.Surface = Sheets.Surface = Toasts.Surface = Theme.Surface;
        TitleText.Foreground = P.Text;
        Subtitle.Foreground = P.SubText;
        WindowControls.SetForeground(P.Text);
        // The window buttons keep a faint backing of their own, so they show over any content (artwork, video, maps).
        byte c = P.IsLight ? (byte)0xFF : (byte)0;
        _controlsLayer.Background = new SolidColorBrush(Color.FromArgb(0x30, c, c, c));
        SystemTheme.SetDarkFrame(this, !P.IsLight);
    }

    /// <summary>The window buttons: centred on the top bar's row (or near the top edge when an app hides its top bar), with room kept for them in the bar.</summary>
    void PlaceControls()
    {
        double h = _controlsLayer.ActualHeight;
        double top = 8;
        if (TopBar.IsVisible && TopBar.ActualHeight > 0)
        {
            var pad = TopBar.Padding;
            top = Math.Max(6, pad.Top + (TopBar.ActualHeight - pad.Top - pad.Bottom - h) / 2);
        }
        _controlsLayer.Margin = new Thickness(0, top, 12, 0);
        _controlsSpace.Width = _controlsLayer.ActualWidth + 6;
    }

    public void SetSubtitle(string? text)
    {
        Subtitle.Text = text ?? "";
        Subtitle.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Full screen covers the taskbar too; again: a maximized window. The choice is remembered for this app.</summary>
    public void ToggleFullScreen() => SetFullScreen(!_fullScreen);

    /// <summary>
    /// Full screen (the whole monitor, taskbar too) or a maximized window (the work area). <paramref name="remember"/>:
    /// the app opens this way next time.
    /// </summary>
    public void SetFullScreen(bool on, bool remember = true)
    {
        if (on != _fullScreen)
        {
            _fullScreen = on;
            if (on)
            {
                WindowButtons.Place(this, WindowButtons.ScreenRect(this, work: false));
                Topmost = IsActive || !IsVisible;
            }
            else
            {
                Topmost = false;
                WindowButtons.Place(this, WindowButtons.ScreenRect(this, work: true));
            }
            WindowControls.Refresh();
        }
        if (remember && OpensFullScreen) WindowButtons.RememberFullScreen(App.Key, on);
    }

    /// <summary>A round glass icon button (48 px: comfortable for a finger).</summary>
    public GlassButton IconButton(string glyph, string name, Action act, double size = 46)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.38) { Width = size, Height = size, MinWidth = size, MinHeight = size, Margin = new Thickness(6, 0, 0, 0) };
        b.SetRest(Brushes.Transparent);
        b.SetForeground(P.Text);
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    /// <summary>Adds a round button to the top bar.</summary>
    public GlassButton AddAction(string glyph, string name, Action act)
    {
        var b = IconButton(glyph, name, act);
        Actions.Children.Add(b);
        return b;
    }

    /// <summary>A glass menu popping from an element (or the pointer when it's null).</summary>
    public void ShowMenu(IReadOnlyList<MenuItemSpec> items, FrameworkElement? anchor, string? title = null)
    {
        Rect r;
        if (anchor is not null && anchor.IsVisible)
        {
            var p = anchor.TranslatePoint(new Point(0, 0), Root);
            r = new Rect(p, new Size(anchor.ActualWidth, anchor.ActualHeight));
        }
        else
        {
            var m = Mouse.GetPosition(Root);
            r = new Rect(m, new Size(1, 1));
        }
        Menu.Show(title, items, r);
    }

    public void Toast(string message, string? action = null, Action? act = null) => Toasts.Show(message, action, act);

    /// <summary>A rounded card in the app's colours.</summary>
    public Border Card(UIElement? child = null, double radius = 18, Thickness? padding = null) => new()
    {
        Background = P.Card, CornerRadius = new CornerRadius(radius), Padding = padding ?? new Thickness(16), Child = child,
    };

    public TextBlock Text(string text, double size = 15, bool sub = false, FontWeight? weight = null, bool wrap = false) =>
        Ui.Text(text, size, sub ? P.SubText : P.Text, weight, wrap);
}
