namespace Arctolite.Core.Settings;

/// <summary>
/// The launcher's appearance. Auto matches Windows' light/dark app setting (the default). The numbers are saved, so
/// they never move: Gray (3) was removed in 3.0 and loads as Auto.
/// </summary>
public enum ThemeMode
{
    Auto,
    Light,
    Dark,
    [Obsolete("Gray was removed in 3.0; SettingsSanitizer turns it into Auto.")] Gray,
    Oled,
}
/// <summary>AllApps: every app is on Home unless removed. Manual: Home only holds apps you add.</summary>
public enum HomeContents { AllApps, Manual }

/// <summary>Where apps on Home come from (for "All my apps").</summary>
public static class HomeSource
{
    public const string StartMenu = "StartMenu", Store = "Store", Desktop = "Desktop", Games = "Games";
    public static readonly string[] All = { StartMenu, Store, Desktop, Games };

    /// <summary>
    /// Which choice a discovered app belongs to (null = always included: apps you added yourself and Arctolite's own).
    /// Any other discovered program (App Paths, a source an older version saved without a name) counts as a Start
    /// menu app, so unticking "Start menu apps" really leaves every program off Home.
    /// </summary>
    public static string? Of(string discoverySource) => discoverySource switch
    {
        "Custom" => null,
        "Store" => Store,
        "Desktop" => Desktop,
        "Steam" or "Epic" => Games,
        _ => StartMenu,
    };
}
/// <summary>What dropping files onto a folder (stack, Explorer button) does. Auto: move on the same drive, copy to another — like File Explorer.</summary>
public enum FolderDropMode { Auto, Move, Copy }
/// <summary>Where the Arctolite Center pull-down handle sits on the top edge.</summary>
public enum CenterHandlePosition { TopCenter, TopLeft, TopRight, Off }
/// <summary>
/// The accent colour of every Arctolite app. Black (the default since 3.11) is <see cref="GeneralSettings.BlackAccent"/>;
/// Arctolite is <see cref="GeneralSettings.ArctoliteAccent"/>, a light blue (the default before 3.11); System follows
/// Windows' accent; Custom is <see cref="GeneralSettings.AccentColor"/>. New values go at the end (saved by name, but
/// older builds read numbers too).
/// </summary>
public enum AccentMode { System, Custom, Arctolite, Black }
public enum GridAlignment { Top, Center, Bottom }
public enum BarPosition { Top, Bottom, Hidden }
public enum WindowBarSide { Bottom, Top, Left, Right }

/// <summary>The items the top bar can show.</summary>
public static class TopBarKeys
{
    public const string Clock = "clock", Explorer = "explorer", Volume = "volume", Brightness = "brightness", Center = "center", Search = "search",
        Status = "status", Windows = "windows", Add = "add", Settings = "settings", Power = "power", Close = "close";
    public static readonly string[] DefaultLeft = { Clock, Explorer, Volume, Brightness, Center, Search };
    public static readonly string[] DefaultRight = { Status, Windows, Add, Settings, Power, Close };
    public static readonly string[] All = DefaultLeft.Concat(DefaultRight).ToArray();
}
public enum IndicatorPosition { Bottom, Top, Hidden }
/// <summary>Page dots: hollow liquid-glass rings, solid dots, or the current page as a wide pill.</summary>
public enum PageDotStyle { Glass, Solid, Pill }
public enum DockHover { Magnify, Lift, None, Grow }
public enum TileHover { Grow, Lift, Glow, None }
/// <summary>
/// How the accent colour moves (Settings › Appearance › Accent animation). Off is the one solid colour. Gemini, Sunset
/// and Ocean are ready-made looks: a flowing wave in their own palette. New values go at the end.
/// </summary>
public enum AccentAnimation { Off, Rainbow, Wave, Pulse, Breathe, Aurora, Shimmer, Heartbeat, Flicker, Gemini, Sunset, Ocean }
/// <summary>The colours an accent animation moves through. Accent is shades of your own accent; Custom is 2–5 colours you pick.</summary>
public enum AccentPalette { Accent, Gemini, Aurora, Sunset, Ocean, Neon, Forest, Candy, Fire, Ice, Pastel, Custom }
/// <summary>A glow (the one behind the icon under the mouse): one solid accent colour, or animated.</summary>
public enum GlowMotion { Solid, Animated }
/// <summary>3.10: the colours of the glow around accent buttons and switches (Settings › Appearance › Accent glow). Saved: only append.</summary>
public enum AccentGlowColors { Island, Gemini, Aurora, Sunset, Ocean, Neon, Accent, Custom }
/// <summary>3.10: how strong the accent glow is.</summary>
public enum AccentGlowStrength { Subtle, Normal, Strong }
/// <summary>3.15: how a selected (keyboard-focused) app is highlighted on Home, in folders, the dock and the App Library. Saved: only append.</summary>
public enum SelectionHighlight { Glow, White, Accent, None }
public enum IconStyle { Native, Plate, RoundedClip, Squircle }
/// <summary>Squircle icons: tinted with each icon's main colour, or plain frosted glass.</summary>
public enum SquircleFill { IconColor, ClearGlass }
public enum WeatherLocationMode { Network, Device, Manual }
public enum TemperatureUnit { Auto, Celsius, Fahrenheit }

public enum WidgetKind { Calendar, Weather, Notes, NowPlaying, Clock, WorldClock, Calculator, SystemMonitor, Battery, Photos, Puzzle, Timer, BluetoothBattery, Countdown, Rainmeter, WindowsWidgets, Charging }
/// <summary>Like iOS: small (square), medium (wide) and large (big square).</summary>
public enum WidgetSize { Small, Medium, Large }
public enum WidgetSide { Left, Right }
/// <summary>A widget's card: the usual glass, more solid, or more see-through.</summary>
public enum WidgetLook { Standard, Solid, Clear }

/// <summary>One widget on Home.</summary>
public sealed class WidgetItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public WidgetKind Kind { get; set; }
    public WidgetSize Size { get; set; } = WidgetSize.Medium;
    public WidgetSide Side { get; set; } = WidgetSide.Left;
    /// <summary>Only on this Home page (0-based); null = on every page.</summary>
    public int? Page { get; set; }
    /// <summary>Sticky note text.</summary>
    public string? Text { get; set; }
    /// <summary>
    /// Sticky note colour (#AARRGGBB), "none" = plain glass, "frost" = frosted blue glass, "dark" = dark smoked glass
    /// picked by hand; null = the default (dark smoked glass since 2.5).
    /// </summary>
    public string? Color { get; set; }
    /// <summary>2.4's default note look: translucent icy blue to teal over the frosted glass (still a choice).</summary>
    public const string FrostNote = "frost";
    /// <summary>The sticky note's default look since 2.5: dark translucent smoked glass with light ink (stored when picked by hand).</summary>
    public const string DarkNote = "dark";
    /// <summary>The card behind the widget: the usual glass, more solid, or more see-through.</summary>
    public WidgetLook Look { get; set; } = WidgetLook.Standard;
    /// <summary>Clock widget: 24-hour time (true), 12-hour (false) or the Windows setting (null).</summary>
    public bool? Hour24 { get; set; }
    /// <summary>World clock: Windows time zone ids.</summary>
    public List<string>? Zones { get; set; }
    /// <summary>Photo frame folder.</summary>
    public string? Folder { get; set; }
    /// <summary>Countdown: the dates counted down to (one in small and medium, several in large).</summary>
    public List<CountdownItem>? Countdowns { get; set; }
    /// <summary>Rainmeter skin: the .ini file shown.</summary>
    public string? SkinPath { get; set; }
    /// <summary>Analog clock: the face (3.9; 0 = the classic white face).</summary>
    public ClockFace ClockFace { get; set; }
    /// <summary>Analog clock: the second hand (the face's choice, off, the face's colour, or the accent).</summary>
    public SecondHand SecondHand { get; set; }
    /// <summary>Bluetooth batteries: names, icons, order, colours and layout (3.9); null = the defaults.</summary>
    public BluetoothWidgetOptions? Bluetooth { get; set; }
    /// <summary>Charging (3.19): which lines it shows; null = all.</summary>
    public ChargingWidgetOptions? Charging { get; set; }
    /// <summary>3.13: this widget's accent glow: on, off, or (null) like all widgets (<see cref="GeneralSettings.AccentGlowWidgets"/>).</summary>
    public bool? AccentGlow { get; set; }

    public static WidgetItem Make(WidgetKind kind, WidgetSize size, WidgetSide side) => new() { Kind = kind, Size = size, Side = side };
}

/// <summary>One countdown: "Vacation" on a date (and time).</summary>
public sealed class CountdownItem
{
    public string Title { get; set; } = "";
    public DateTime When { get; set; }
}

/// <summary>Liquid-glass widgets beside the apps on Home, on the left and/or right, on every page or just one.</summary>
public sealed class WidgetSettings
{
    /// <summary>Master switch: off hides every widget (they're kept for later).</summary>
    public bool Enabled { get; set; } = true;
    public List<WidgetItem> Items { get; set; } = new();
    /// <summary>The default set has been put in place once (since 3.8: calendar, weather, now playing on the left; see <see cref="WidgetDefaults"/>).</summary>
    public bool DefaultsAdded { get; set; }
    /// <summary>3.8: a file still on the old default set (now playing and an empty note on the right) got the new one once.</summary>
    public bool DefaultsV38Migrated { get; set; }
    /// <summary>Now Playing and notes moved to the right side once (1.11), so widgets frame the apps on both sides.</summary>
    public bool RightSideMigrated { get; set; }
    /// <summary>Keep the same space on both sides (apps exactly centred) even when one side has no widgets.</summary>
    public bool KeepAppsCentered { get; set; }
    /// <summary>Space between widgets, top to bottom (px).</summary>
    public double VerticalGap { get; set; } = DefaultVerticalGap;
    /// <summary>3.8: tighter again (2.4's 36 px looked too airy; 2.3's 20 px was too close).</summary>
    public const double DefaultVerticalGap = 22, PreviousVerticalGap = 36, OldVerticalGap = 20;
    /// <summary>The old 20 px default became the default of the day once (2.4). A gap picked later sticks.</summary>
    public bool VerticalGapMigrated { get; set; }
    /// <summary>2.4's 36 px default became <see cref="DefaultVerticalGap"/> once (3.8). A gap picked later sticks.</summary>
    public bool VerticalGapV38Migrated { get; set; }
    /// <summary>Space between a widget column and the nearest apps (px), instead of the grid's whole side margin.</summary>
    public double IconGap { get; set; } = DefaultIconGap;
    public const double DefaultIconGap = 24;
    /// <summary>Sticky notes still on the old default (yellow) became frosted blue once (2.4).</summary>
    public bool NotesFrostMigrated { get; set; }
    /// <summary>Sticky notes on the default look (frosted blue, which reads as white on light wallpapers) became dark smoked glass once (2.5).</summary>
    public bool NotesDarkMigrated { get; set; }
    /// <summary>Zoom for all widgets (0.8 – 1.4).</summary>
    public double Scale { get; set; } = 1;
    /// <summary>Space above and below each column of widgets (0 – 240 px), so they can sit lower than the clock or end higher.</summary>
    public double LeftTop { get; set; } = 26;
    public double LeftBottom { get; set; } = 10;
    public double RightTop { get; set; } = 26;
    public double RightBottom { get; set; } = 10;
    /// <summary>The calendar's month name and today circle (iOS red by default).</summary>
    public string CalendarColor { get; set; } = "#FF8E8E93";
    /// <summary>The old red default became gray once (1.15).</summary>
    public bool CalendarGrayMigrated { get; set; }
    /// <summary>Before 1.7: individual switches (carried over once).</summary>
    public bool ShowCalendar { get; set; } = true;
    public bool ShowWeather { get; set; } = true;
    /// <summary>Network = roughly where your internet connection is (Wi-Fi/IP), Device = Windows location, Manual = a city you pick.</summary>
    public WeatherLocationMode WeatherMode { get; set; } = WeatherLocationMode.Network;
    public string? City { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public TemperatureUnit Unit { get; set; } = TemperatureUnit.Auto;
}
public enum IconColorMode { Original, Grayscale, Tinted }
public enum LabelColorMode { Auto, Custom }
/// <summary>The home screen's background. The numbers are saved, so they never move.</summary>
public enum WallpaperMode
{
    WindowsWallpaper, BlurredWindowsWallpaper, Image, SolidColor, Gradient, DynamicGradient, Video, Slideshow, SystemAcrylic, SystemMica, OledBlack,
    /// <summary>2.5's see-through live blur, removed in 3.0: loads as the blurred Windows wallpaper.</summary>
    [Obsolete("The see-through blur was removed in 3.0; SettingsSanitizer turns it into BlurredWindowsWallpaper.")] LiveBlur,
}
public enum WallpaperScaling { Fill, Fit, Stretch, Center }
public enum WallpaperAnchor { Center, Top, Bottom, Left, Right }
public enum HotCorner { None, TopLeft, TopRight, BottomLeft, BottomRight }
/// <summary>
/// The launcher's own edge handle. Top is no longer offered (Arctolite Center lives there): a saved Top is moved off it
/// at start-up (<see cref="LauncherHandleRules.MoveOffTop(EdgeHandle, bool, bool)"/>).
/// </summary>
public enum EdgeHandle { Off, Left, Right, Top }
/// <summary>What a vertical swipe or scroll on the home screen does.</summary>
public enum VerticalAction { GlassCenter, Windows, Search, Close, Pages, Nothing }

public enum PlayerLoop { One, Folder, Off }
public enum PlayerAspect { Fit, Fill, Stretch, R16x9, R4x3, R21x9, R1x1 }

/// <summary>Where a video was stopped, and when (the oldest are forgotten first).</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(PlayPositionConverter))]
public sealed class PlayPosition
{
    public long Ms { get; set; }
    public DateTime Used { get; set; }
    /// <summary>The file as it was opened (the key is lower case); "" in older settings.</summary>
    public string Path { get; set; } = "";
    /// <summary>The video's length when last played (for progress bars); 0 when unknown.</summary>
    public long LengthMs { get; set; }
}

/// <summary>Reads both the current form and 1.9's plain number of milliseconds (so older settings files still load).</summary>
public sealed class PlayPositionConverter : System.Text.Json.Serialization.JsonConverter<PlayPosition>
{
    public override PlayPosition? Read(ref System.Text.Json.Utf8JsonReader r, Type t, System.Text.Json.JsonSerializerOptions o)
    {
        if (r.TokenType == System.Text.Json.JsonTokenType.Number) return new PlayPosition { Ms = r.GetInt64(), Used = DateTime.MinValue };
        if (r.TokenType != System.Text.Json.JsonTokenType.StartObject) { r.Skip(); return null; }
        var p = new PlayPosition();
        while (r.Read() && r.TokenType != System.Text.Json.JsonTokenType.EndObject)
        {
            var name = r.GetString();
            r.Read();
            if (string.Equals(name, "Ms", StringComparison.OrdinalIgnoreCase) && r.TokenType == System.Text.Json.JsonTokenType.Number) p.Ms = r.GetInt64();
            else if (string.Equals(name, "Used", StringComparison.OrdinalIgnoreCase) && r.TokenType == System.Text.Json.JsonTokenType.String && r.TryGetDateTime(out var d)) p.Used = d;
            else if (string.Equals(name, "Path", StringComparison.OrdinalIgnoreCase) && r.TokenType == System.Text.Json.JsonTokenType.String) p.Path = r.GetString() ?? "";
            else if (string.Equals(name, "LengthMs", StringComparison.OrdinalIgnoreCase) && r.TokenType == System.Text.Json.JsonTokenType.Number) p.LengthMs = r.GetInt64();
            else r.Skip();
        }
        return p;
    }

    public override void Write(System.Text.Json.Utf8JsonWriter w, PlayPosition v, System.Text.Json.JsonSerializerOptions o)
    {
        w.WriteStartObject();
        w.WriteNumber("Ms", v.Ms);
        w.WriteString("Used", v.Used);
        if (!string.IsNullOrEmpty(v.Path)) w.WriteString("Path", v.Path);
        if (v.LengthMs > 0) w.WriteNumber("LengthMs", v.LengthMs);
        w.WriteEndObject();
    }
}

/// <summary>Arctolite Player: the touch-first video and music player.</summary>
public sealed class PlayerSettings
{
    /// <summary>Arctolite Files (and the launcher) open videos and music in Arctolite Player.</summary>
    public bool UseForMedia { get; set; } = true;
    /// <summary>
    /// The look of the player's library, menus and panels: a value of Arctolite.UI.Apps.AppLook (Dark 0, Light 1,
    /// OLED 2, match Windows 5; the removed Frosted 3 and Gray 4 load as 5).
    /// </summary>
    public int Look { get; set; } = SettingsSanitizer.LookAuto;
    /// <summary>Repeat this video (default), play the whole folder on repeat, or stop at the end.</summary>
    public PlayerLoop Loop { get; set; } = PlayerLoop.One;
    public int Volume { get; set; } = 80;
    public PlayerAspect Aspect { get; set; } = PlayerAspect.Fit;
    /// <summary>A picture of the spot you're dragging to on the seek bar.</summary>
    public bool SeekPreview { get; set; } = true;
    /// <summary>Colour of the seek bar and play buttons ("" = the Arctolite Launch accent).</summary>
    public string AccentColor { get; set; } = "";
    /// <summary>Controls fade after this many seconds of no touch (0 = never).</summary>
    public int HideAfterSeconds { get; set; } = 5;
    /// <summary>
    /// 3.22: "Smooth video": while a video plays, Arctolite's animations hold still everywhere (the accent gradient and
    /// glows keep their colours, only the motion stops; a moving wallpaper pauses), so nothing competes with the frames.
    /// </summary>
    public bool SmoothVideo { get; set; } = true;
    /// <summary>3.22: the frame rate counter over the video (also Ctrl+Shift+F).</summary>
    public bool ShowFrameRate { get; set; }
    /// <summary>How far the skip buttons jump.</summary>
    public int SkipSeconds { get; set; } = 10;
    public bool StartFullScreen { get; set; }
    /// <summary>Picture in picture's last place and size, "left,top,width,height" in DIPs ("" = bottom-right corner).</summary>
    public string PipBounds { get; set; } = "";
    /// <summary>Pick up where you stopped (per file).</summary>
    public bool Resume { get; set; } = true;
    public Dictionary<string, PlayPosition> Positions { get; set; } = new();
    /// <summary>Videos watched to the end (or marked watched), lower-case path → when.</summary>
    public Dictionary<string, DateTime> Watched { get; set; } = new();
    /// <summary>For TV episodes (S01E02, 1x02, "Episode 2", Season folders): play the next episode at the end, with a countdown card.</summary>
    public bool AutoNextEpisode { get; set; } = true;
    /// <summary>Folders the library shows movies and shows from (empty = the Videos folder).</summary>
    public List<string> LibraryFolders { get; set; } = new();
    /// <summary>Opt-in: look up titles, years and free pictures on Wikipedia for the library (cached).</summary>
    public bool LibraryOnline { get; set; }
    /// <summary>The library tab: 0 movies, 1 shows.</summary>
    public int LibraryTab { get; set; }

    // ── resume ──
    /// <summary>Ask (a "Resume from…" pill), Always (jump there, with a "Start over" button), or Never.</summary>
    public PlayerResume ResumeMode { get; set; } = PlayerResume.Always;
    /// <summary>Set once older settings (the Resume on/off switch) have been carried over to <see cref="ResumeMode"/>.</summary>
    public bool ResumeModeMigrated { get; set; }

    // ── touch gestures ──
    /// <summary>Swipe up or down: left half = screen brightness, right half = volume.</summary>
    public bool SwipeBrightnessVolume { get; set; } = true;
    /// <summary>Swipe sideways on the video to seek.</summary>
    public bool SwipeSeek { get; set; } = true;
    /// <summary>Double tap the left or right third to jump back or forward (keep tapping to jump further).</summary>
    public bool DoubleTapSkip { get; set; } = true;
    /// <summary>Touch and hold the video to play at double speed while held.</summary>
    public bool HoldForSpeed { get; set; } = true;

    // ── subtitles ──
    /// <summary>Subtitle text size, percent of normal (50-300).</summary>
    public int SubtitleSize { get; set; } = 100;
    public string SubtitleColor { get; set; } = "#FFFFFFFF";
    /// <summary>Box behind the subtitle text, 0 (none) to 100 (solid black).</summary>
    public int SubtitleBackground { get; set; }
    /// <summary>Distance of subtitles from the bottom of the picture, in pixels of the video (0-400).</summary>
    public int SubtitleMargin { get; set; }
    /// <summary>Outline around the letters: 0 none, 2 thin, 4 normal (VLC's default), 6 thick.</summary>
    public int SubtitleOutline { get; set; } = 4;
    /// <summary>Subtitle timing per video (lower-case path → ms; + = later), kept when you come back to it.</summary>
    public Dictionary<string, long> SubtitleDelays { get; set; } = new();
    /// <summary>Text encoding for subtitle files that aren't Unicode ("" = guess from Windows' language).</summary>
    public string SubtitleEncoding { get; set; } = "";
    /// <summary>OpenSubtitles.com API key (free, from your account's "API consumers" page).</summary>
    public string OpenSubtitlesKey { get; set; } = "";
    /// <summary>Optional OpenSubtitles.com account (more downloads a day). The password is encrypted for this Windows user.</summary>
    public string OpenSubtitlesUser { get; set; } = "";
    public string OpenSubtitlesPassword { get; set; } = "";
    /// <summary>Languages to search for, as ISO 639-1 codes separated by commas (e.g. "en,es").</summary>
    public string SubtitleLanguages { get; set; } = "en";

    // ── sound ──
    public bool EqualizerOn { get; set; }
    /// <summary>VLC's built-in preset (0-17), or -1 for your own bands.</summary>
    public int EqualizerPreset { get; set; } = -1;
    /// <summary>Ten bands in dB (-20 to 20), 60 Hz to 16 kHz.</summary>
    public List<double> EqualizerBands { get; set; } = new();
    public double EqualizerPreamp { get; set; }
    /// <summary>Night mode: quieter bass and clearer voices, for watching quietly.</summary>
    public bool NightMode { get; set; }

    // ── picture ──
    public double VideoBrightness { get; set; } = 1;
    public double VideoContrast { get; set; } = 1;
    public double VideoSaturation { get; set; } = 1;
    public double VideoHue { get; set; }
    public double VideoGamma { get; set; } = 1;
    public PlayerDeinterlace Deinterlace { get; set; } = PlayerDeinterlace.Auto;
    /// <summary>Let the graphics card decode video (applies to the next video opened).</summary>
    public bool HardwareDecoding { get; set; } = true;

    // ── playlist ──
    /// <summary>"Up next" card in the last seconds of a video, with a button to stop it.</summary>
    public bool UpNextCard { get; set; } = true;

    // ── skip intro ──
    /// <summary>Intro start and end, per folder (one series season), marked once by you.</summary>
    public Dictionary<string, IntroRange> Intros { get; set; } = new();
    /// <summary>Show "Skip intro" for chapters called Intro / Opening / OP, and for intros you marked.</summary>
    public bool SkipIntroButton { get; set; } = true;
}

public enum PlayerResume { Ask, Always, Never }
public enum PlayerDeinterlace { Auto, On, Off }

/// <summary>Where the intro of the episodes in one folder starts and ends.</summary>
public sealed class IntroRange
{
    public long StartMs { get; set; }
    public long EndMs { get; set; }
    public DateTime Used { get; set; }
}

/// <summary>Arctolite Photos: an iOS-Photos-style library and viewer.</summary>
public enum SearchEngine { Google, Bing, DuckDuckGo, Brave }
/// <summary>
/// Arctolite Browser's look; Auto matches Windows (the default). Saved as a number, so the numbers never move: Glass
/// (Frosted, 3) and Gray (4) were removed in 3.0 and load as Auto.
/// </summary>
public enum BrowserLook
{
    Dark, Light, Oled,
    [Obsolete("Frosted was removed in 3.0; SettingsSanitizer turns it into Auto.")] Glass,
    [Obsolete("Gray was removed in 3.0; SettingsSanitizer turns it into Auto.")] Gray,
    Auto,
}
/// <summary>What a new tab shows: your favorites, the home page, or an address of your own.</summary>
public enum NewTabPage { Favorites, HomePage, Custom }

/// <summary>Arctolite Browser.</summary>
public sealed class BrowserSettings
{
    public SearchEngine Search { get; set; } = SearchEngine.Google;
    /// <summary>Open covering the whole screen, taskbar too.</summary>
    public bool StartFullScreen { get; set; }
    /// <summary>The built-in ad and tracker blocker (filter lists).</summary>
    public bool BlockAds { get; set; } = true;
    /// <summary>Fast-forward the ads inside YouTube videos.</summary>
    public bool SkipYouTubeAds { get; set; } = true;
    /// <summary>Sites where the blocker is off.</summary>
    public List<string> AllowAdsOn { get; set; } = new();
    /// <summary>Run user scripts (Greasy Fork / Tampermonkey style).</summary>
    public bool UserScripts { get; set; } = true;
    /// <summary>Open the tabs from last time.</summary>
    public bool RestoreTabs { get; set; } = true;
    public List<string> OpenTabs { get; set; } = new();
    /// <summary>
    /// The built-in dark page mode: pages that offer a dark look use it while the browser is dark. Off by default (3.6;
    /// it was on before, see <see cref="DarkPagesOffMigrated"/>); the moon button in the bar switches it.
    /// </summary>
    public bool DarkPages { get; set; }
    /// <summary>3.6 made the built-in dark page mode off by default: switched off once for setups on the old default.</summary>
    public bool DarkPagesOffMigrated { get; set; }
    /// <summary>The bar's look: match Windows (light or dark), light, dark or OLED black.</summary>
    public BrowserLook Look { get; set; } = BrowserLook.Auto;
    /// <summary>Opened when there are no tabs to bring back, and by Home.</summary>
    public string HomePage { get; set; } = "https://www.google.com/";
    public NewTabPage NewTab { get; set; } = NewTabPage.Favorites;
    public string NewTabUrl { get; set; } = "";
    /// <summary>Extensions whose button is hidden from the bar (still installed and working).</summary>
    public List<string> HiddenExtensionButtons { get; set; } = new();
    /// <summary>
    /// Let extensions talk to Windows apps (native messaging, e.g. iCloud Passwords ↔ iCloud for Windows) through
    /// Arctolite's experimental bridge. Its own switch, as it relies on WebView2 behaviour that isn't promised.
    /// </summary>
    public bool NativeAppBridge { get; set; } = true;
    /// <summary>Scroll bars fade away after a few seconds without scrolling.</summary>
    public bool HideScrollBars { get; set; } = true;
    /// <summary>Downloads: ask where to save each file (otherwise they go to <see cref="DownloadFolder"/>).</summary>
    public bool AskWhereToSave { get; set; }
    /// <summary>Where downloads go ("" = your Downloads folder).</summary>
    public string DownloadFolder { get; set; } = "";
    /// <summary>3.20: a small card by the downloads button when a download finishes (Open, Show in folder).</summary>
    public bool DownloadCard { get; set; } = true;
    /// <summary>3.20: downloaded PDFs open in Arctolite Reader (otherwise in Windows' default PDF app).</summary>
    public bool OpenPdfsInReader { get; set; }
    /// <summary>3.20: file types (".pdf") that open by themselves when their download finishes. Never programs.</summary>
    public List<string> AutoOpenTypes { get; set; } = new();
    /// <summary>The language pages and selections are translated to ("" = Windows' display language), e.g. "en", "de", "zh-CN".</summary>
    public string TranslateTo { get; set; } = "";
    /// <summary>On a touchscreen, pull down at the top of a page to reload it.</summary>
    public bool PullToRefresh { get; set; } = true;
    /// <summary>Tabs you haven't looked at for this many minutes go to sleep to save memory (0 = never).</summary>
    public int SleepTabsMinutes { get; set; } = 30;
    /// <summary>Close tabs you haven't looked at for a day, a week or a month (pinned tabs stay).</summary>
    public CloseOldTabs CloseTabsAfter { get; set; } = CloseOldTabs.Never;
    /// <summary>The open tabs with their group, pin and when they were last looked at (newer than <see cref="OpenTabs"/>).</summary>
    public List<SavedTab> Tabs { get; set; } = new();
    /// <summary>Named tab groups (tabs outside any group are in "Tabs").</summary>
    public List<string> TabGroups { get; set; } = new();
    /// <summary>The group showing ("" = Tabs).</summary>
    public string CurrentGroup { get; set; } = "";
    /// <summary>Recently closed tabs, newest first (Ctrl+Shift+T reopens them).</summary>
    public List<SavedTab> RecentlyClosed { get; set; } = new();
    /// <summary>3.20 betas only: "Inspect in right-click menus". Now part of <see cref="DevTools"/> (true → DevTools on; see SettingsSanitizer).</summary>
    public bool ShowInspect { get; set; }
    /// <summary>3.20: tabs in a strip under the address bar (default), or only behind the tabs button (the grid).</summary>
    public BrowserTabLayout TabLayout { get; set; } = BrowserTabLayout.Strip;
    /// <summary>3.20: sites muted from a tab's menu ("Mute site"): their tabs stay silent.</summary>
    public List<string> MutedSites { get; set; } = new();
    /// <summary>3.20.1: the tab strip (and bookmarks bar) tuck away while a page scrolls down, and come back on a scroll up.</summary>
    public bool HideTabsWhileScrolling { get; set; } = true;
    /// <summary>3.20.1: the toolbar's items, where they sit and whether they show (empty = the default bar; see ToolbarLayout).</summary>
    public List<Arctolite.Core.Apps.Browser.ToolbarSlot> Toolbar { get; set; } = new();

    // ── 3.20 page features (address bar, bookmarks, site settings, zoom, start-up, privacy) ──
    /// <summary>Ask the search engine for suggestions as you type (sends what you type to it; off until you turn it on).</summary>
    public bool SearchSuggestions { get; set; }
    /// <summary>Complete addresses you've visited as you type them, with the rest selected.</summary>
    public bool InlineAutocomplete { get; set; } = true;
    /// <summary>Search shortcuts in the address bar ("yt cats", "w Paris").</summary>
    public bool SearchKeywords { get; set; } = true;
    /// <summary>The favorites as a bar under the address bar (Ctrl+Shift+B).</summary>
    public bool ShowBookmarksBar { get; set; }
    /// <summary>Zoom per site (host without "www." → factor); 100 % isn't stored.</summary>
    public Dictionary<string, double> SiteZoom { get; set; } = new();
    /// <summary>The zoom pages open at when their site has none of its own.</summary>
    public double DefaultZoom { get; set; } = 1.0;
    /// <summary>Remembered site permissions (camera, microphone, location…); origin "*" is the default for a kind.</summary>
    public List<Arctolite.Core.Apps.Browser.SitePermissionRule> SitePermissions { get; set; } = new();
    /// <summary>Block pop-ups that no click asked for.</summary>
    public bool BlockPopups { get; set; } = true;
    /// <summary>Sites allowed to open pop-ups by themselves (host without "www.").</summary>
    public List<string> PopupsAllowedOn { get; set; } = new();
    /// <summary>Fill in forms (addresses, names) with what you typed before (the engine's own autofill).</summary>
    public bool AutofillForms { get; set; } = true;
    /// <summary>Offer to save passwords in the engine's own store. Off by default: Bitwarden or iCloud Passwords are better.</summary>
    public bool SavePasswords { get; set; }
    /// <summary>Developer tools (F12, Ctrl+Shift+I, and Inspect in right-click menus).</summary>
    public bool DevTools { get; set; }
    /// <summary>What opens at start: last time's tabs, a new tab, the home page or pages of your own.</summary>
    public BrowserStartup Startup { get; set; } = BrowserStartup.Continue;
    /// <summary>Set once from <see cref="RestoreTabs"/> (which stays in step with <see cref="Startup"/>).</summary>
    public bool StartupMigrated { get; set; }
    /// <summary>The pages for <see cref="BrowserStartup.Pages"/>.</summary>
    public List<string> StartupPages { get; set; } = new();
    /// <summary>True while a browser window is open (left true by a crash: start offers to restore the tabs).</summary>
    public bool SessionOpen { get; set; }
    /// <summary>Reader view's text size in pixels.</summary>
    public double ReaderFontSize { get; set; } = 20;
    /// <summary>Clear browsing data's last choices.</summary>
    public Arctolite.Core.Apps.Browser.ClearRange ClearRange { get; set; } = Arctolite.Core.Apps.Browser.ClearRange.AllTime;
    public Arctolite.Core.Apps.Browser.ClearKinds ClearKinds { get; set; } = Arctolite.Core.Apps.Browser.ClearKinds.History | Arctolite.Core.Apps.Browser.ClearKinds.Cookies | Arctolite.Core.Apps.Browser.ClearKinds.Cache | Arctolite.Core.Apps.Browser.ClearKinds.SiteData;
}

/// <summary>Where Arctolite Browser shows its tabs. Saved as a number: only append.</summary>
public enum BrowserTabLayout { Strip, Grid }

/// <summary>What Arctolite Browser opens at start. Saved as a number: only append.</summary>
public enum BrowserStartup { Continue, NewTab, HomePage, Pages }

public enum CloseOldTabs { Never, AfterOneDay, AfterOneWeek, AfterOneMonth }

/// <summary>One browser tab, kept between runs.</summary>
public sealed class SavedTab
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>Its tab group ("" = none).</summary>
    public string Group { get; set; } = "";
    public bool Pinned { get; set; }
    public DateTime LastUsed { get; set; }
    /// <summary>3.20: where it was in the tab list when it closed (reopened there), -1 unknown.</summary>
    public int Position { get; set; } = -1;
    /// <summary>3.20: the pages before it in the tab (oldest first), so Back still works after reopening it.</summary>
    public List<string> BackUrls { get; set; } = new();
}

public sealed class PhotosSettings
{
    /// <summary>Arctolite Files (and the launcher) open pictures in Arctolite Photos.</summary>
    public bool UseForImages { get; set; } = true;
    /// <summary>Folders in the library besides Pictures (and OneDrive's Pictures).</summary>
    public List<string> Folders { get; set; } = new();
    public List<string> Favorites { get; set; } = new();
    /// <summary>Photos per row in the library (pinch to change).</summary>
    public int Columns { get; set; } = 5;
    /// <summary>Seconds per photo in a slideshow.</summary>
    public int SlideSeconds { get; set; } = 4;
    /// <summary>Comparing two photos: zooming or moving one does the same to the other.</summary>
    public bool CompareLinked { get; set; } = true;
    /// <summary>How the viewer (and slideshows) size a photo: fit, fill the screen, fit width or height, or 100%.</summary>
    public Arctolite.Core.Apps.Photos.PhotoViewMode ViewMode { get; set; } = Arctolite.Core.Apps.Photos.PhotoViewMode.Fit;
    /// <summary>
    /// The app's look: a value of Arctolite.UI.Apps.AppLook (Dark 0, Light 1, OLED 2, match Windows 5; the removed
    /// Frosted 3 and Gray 4 load as 5).
    /// </summary>
    public int Look { get; set; } = SettingsSanitizer.LookAuto;
}

/// <remarks>Gallery is the Mac app's.</remarks>
public enum FilesView { Tiles, List, Columns, Gallery }
public enum FilesSort { Name, Date, Size, Type }

/// <summary>Arctolite Files, the touch-first file manager.</summary>
public sealed class FilesSettings
{
    /// <summary>The File Explorer button (and dock folders) open Arctolite Files instead of Windows' File Explorer.</summary>
    public bool UseGlassFiles { get; set; } = true;
    /// <summary>After copying or cutting, offer a second pane side by side to drop the files into.</summary>
    public bool OfferSideBySide { get; set; } = true;
    public FilesView View { get; set; } = FilesView.Tiles;
    public FilesSort Sort { get; set; } = FilesSort.Name;
    public bool SortDescending { get; set; }
    public bool ShowHidden { get; set; }
    public bool ShowSidebar { get; set; } = true;
    public double TileSize { get; set; } = 132;
    /// <summary>Match Windows (light or dark, the default), Light, Dark or pure-black OLED.</summary>
    public FilesLook Look { get; set; } = FilesLook.Auto;
    /// <summary>Open the tabs you had last time when Arctolite Files starts without a folder to open.</summary>
    public bool RestoreTabs { get; set; } = true;
    /// <summary>The tabs open when the last window closed (both panes), for <see cref="RestoreTabs"/>.</summary>
    public List<FilesSavedTab> SavedTabs { get; set; } = new();
    /// <summary>Work out folder sizes in the background for the list and column views (and sort by them).</summary>
    public bool FolderSizes { get; set; } = true;
    /// <summary>The names of the seven colour tags (Red, Orange, Yellow, Green, Blue, Purple, Gray), in that order.</summary>
    public List<string> TagNames { get; set; } = FilesSavedTab.DefaultTagNames.ToList();
    /// <summary>
    /// Also keep a file's tags inside the file (an NTFS stream), so they follow it when it's moved by other apps. Tags
    /// always live in Arctolite's own tag database; since 3.5 the streams are off unless turned on.
    /// </summary>
    public bool TagsInStreams { get; set; }
    /// <summary>The side bar's smart folders (saved searches); null = not set up yet (the defaults are added).</summary>
    public List<Arctolite.Core.Files.SmartFolder>? SmartFolders { get; set; }
    /// <summary>Search with Everything (voidtools) when it's running, for instant results.</summary>
    public bool UseEverything { get; set; } = true;
    /// <summary>Search with the Windows Search index when Everything isn't available.</summary>
    public bool UseWindowsSearch { get; set; } = true;
    /// <summary>The accent glow round selected items, the current place in the side bar and the chosen tab (also needs Settings › Appearance › Accent glow on).</summary>
    public bool SelectionGlow { get; set; } = true;
}

/// <summary>One open tab of Arctolite Files, saved so it can come back next time.</summary>
public sealed class FilesSavedTab
{
    public static readonly string[] DefaultTagNames = { "Red", "Orange", "Yellow", "Green", "Blue", "Purple", "Gray" };
    /// <summary>0 = the first pane, 1 = the second.</summary>
    public int Pane { get; set; }
    public string Path { get; set; } = "";
    public FilesView View { get; set; } = FilesView.Tiles;
    /// <summary>The tab that was showing in its pane.</summary>
    public bool Active { get; set; }
}
/// <summary>
/// Arctolite Files' look; Auto matches Windows (the default). Saved as a number, so the numbers never move: Glass
/// (Frosted, 3) and Gray (4) were removed in 3.0 and load as Auto.
/// </summary>
public enum FilesLook
{
    Dark, Oled, Light,
    [Obsolete("Frosted was removed in 3.0; SettingsSanitizer turns it into Auto.")] Glass,
    [Obsolete("Gray was removed in 3.0; SettingsSanitizer turns it into Auto.")] Gray,
    Auto,
}
public enum DisplayTarget { Primary, UnderCursor, Specific }
public enum BatterySaver { Off, Auto, Always }
public enum HighContrastMode { FollowSystem, On, Off }
public enum SortMode { Manual, Alphabetical, RecentlyInstalled, RecentlyUsed, MostUsed, Category, CategoryFolders }

public sealed class GeneralSettings
{
    /// <summary>Auto (the default) matches Windows' light/dark app setting.</summary>
    public ThemeMode Theme { get; set; } = ThemeMode.Auto;
    /// <summary>Arctolite's own light blue (every app's default accent before 3.11; still offered as "Arctolite blue").</summary>
    public const string ArctoliteAccent = "#FF15CEEB";
    /// <summary>Pure black: every app's default accent since 3.11.</summary>
    public const string BlackAccent = "#FF000000";
    public AccentMode AccentMode { get; set; } = AccentMode.Black;
    /// <summary>The custom accent (used when <see cref="AccentMode"/> is Custom).</summary>
    public string AccentColor { get; set; } = ArctoliteAccent;
    /// <summary>Colours picked lately in the colour picker ("#RRGGBB", newest first).</summary>
    public List<string> RecentColors { get; set; } = new();
    /// <summary>2.5's one-time switch: "follow Windows" (the old default) became Arctolite's light blue once.</summary>
    public bool AccentMigrated { get; set; }
    /// <summary>3.11's one-time switch: Arctolite blue (the old default) became black once.</summary>
    public bool AccentBlackMigrated { get; set; }
    /// <summary>How the accent moves across every app (Off: one solid colour, the default).</summary>
    public AccentAnimation AccentAnimation { get; set; } = AccentAnimation.Off;
    /// <summary>The colours the accent animation moves through (Gemini, Sunset and Ocean bring their own).</summary>
    public AccentPalette AccentPalette { get; set; } = AccentPalette.Gemini;
    /// <summary>The Custom palette: 2–5 colours ("#AARRGGBB").</summary>
    public List<string> AccentCustomPalette { get; set; } = new();
    /// <summary>How fast the accent animation runs (0.25 – 3; 1 is normal).</summary>
    public double AccentAnimationSpeed { get; set; } = 1;
    /// <summary>
    /// 3.10: a soft, slowly turning multicolour glow outside accent buttons, selected chips and switches that are on
    /// (like the AI island's). On by default (a new setting, so everyone gets it once); off in Settings › Appearance or
    /// the intro's Looks page.
    /// </summary>
    public bool AccentGlow { get; set; } = true;
    /// <summary>The accent glow's colours (Island: the AI island's Siri-like colours). Custom uses <see cref="AccentCustomPalette"/>.</summary>
    public AccentGlowColors AccentGlowColors { get; set; } = AccentGlowColors.Island;
    public AccentGlowStrength AccentGlowStrength { get; set; } = AccentGlowStrength.Normal;
    /// <summary>How fast the accent glow turns (0.25 – 3; 1 is normal).</summary>
    public double AccentGlowSpeed { get; set; } = 1;
    /// <summary>
    /// 3.13: your accent joins the glow's colours, exactly as it is. Off by default since 3.14 (the default glow is the
    /// AI island's own); 3.13 had it on, so <see cref="AccentGlowIncludeAccentOffMigrated"/> turns it off once.
    /// </summary>
    public bool AccentGlowIncludeAccent { get; set; }
    /// <summary>3.14's one-time switch: "Include accent colour" (on by default in 3.13) went off once.</summary>
    public bool AccentGlowIncludeAccentOffMigrated { get; set; }
    /// <summary>3.13: the accent glow around the time on Home's top bar (off by default).</summary>
    public bool AccentGlowClock { get; set; }
    /// <summary>3.13: the accent glow around widgets (off by default; each widget can choose for itself, see <see cref="WidgetItem.AccentGlow"/>).</summary>
    public bool AccentGlowWidgets { get; set; }
    /// <summary>3.13: the accent glow around the active window's button in Home's window bar (on by default).</summary>
    public bool AccentGlowTaskbar { get; set; } = true;
    /// <summary>3.15: the accent glow around the dock (off by default).</summary>
    public bool AccentGlowDock { get; set; }
    /// <summary>
    /// 3.17: "Pause glow animation in battery saver" (on by default): while Windows' battery saver / energy saver is on
    /// (or Settings › Performance › Battery saver is Always) the glow stays visible but still.
    /// </summary>
    public bool AccentGlowPauseOnSaver { get; set; } = true;
    /// <summary>
    /// 3.22.1: "Keep the accent and glow still": the accent animation's gradient and every glow keep their colours but
    /// never move (no repainting 30 times a second). Off by default.
    /// </summary>
    public bool AccentStillMotion { get; set; }
    /// <summary>
    /// 3.22.1: "Calm busy screens" (on by default): while a screen shows many glowing controls at once (a settings menu),
    /// the accent and glows hold still while it's open, colours kept, so it doesn't lag.
    /// </summary>
    public bool CalmBusyScreens { get; set; } = true;
    /// <summary>
    /// 3.15: how a selected app is highlighted (Settings › Appearance › Selected app highlight): the AI island's glow by
    /// default (a white outline while the accent glow can't show), a white or accent outline, or nothing.
    /// </summary>
    public SelectionHighlight SelectionHighlight { get; set; } = SelectionHighlight.Glow;
    public bool CloseAfterLaunch { get; set; } = true;
    /// <summary>Closing the Arctolite app you're using brings the launcher straight back (instead of whatever window was behind).</summary>
    public bool ShowLauncherWhenAppCloses { get; set; } = true;
    /// <summary>The top bar's X (and Close on the taskbar button) quits Arctolite Launch instead of tucking it away.</summary>
    public bool CloseButtonExits { get; set; } = true;
    public bool HideOnFocusLoss { get; set; } = true;
    public bool ShowCloseButton { get; set; } = true;
    public bool ShowSettingsButton { get; set; } = true;
    public bool ShowAddButton { get; set; } = true;
    public bool ConfirmPowerActions { get; set; } = true;
    public bool FirstRunDone { get; set; }
    /// <summary>Keep an Arctolite Launch button on the Windows taskbar: switching away minimizes instead of hiding.</summary>
    public bool TaskbarButton { get; set; } = true;
    /// <summary>The version that last ran (to say "Updated to …" once after an update).</summary>
    public string? LastRunVersion { get; set; }
    /// <summary>The "add to taskbar / Start menu" question has been answered.</summary>
    public bool PinPromptDone { get; set; }
    /// <summary>The paged intro (2.5) was seen or skipped: it never comes back by itself (Settings › General replays it).</summary>
    public bool IntroSeen { get; set; }
    /// <summary>Someone who set up before 2.5 was offered the new intro once ("See what's new").</summary>
    public bool IntroOffered { get; set; }
    /// <summary>The interactive tutorial (3.12) ran after setup, or was offered once after an update ("Take a quick tour
    /// of what's new?"), or was started from Settings: it's never offered again by itself.</summary>
    public bool TutorialOffered { get; set; }
    /// <summary>
    /// First run in progress: the intro page (its topic name) to come back to when Arctolite closed during the intro,
    /// and the topics seen so far (the setup sheet doesn't ask them again after a restart). Cleared once set up.
    /// </summary>
    public string? IntroResumeTopic { get; set; }
    public List<string>? IntroResumeSeen { get; set; }
    /// <summary>Set before an install relaunch so the installed copy shows the taskbar pin guide.</summary>
    public bool PendingTaskbarPin { get; set; }
    public bool StartMenuShortcut { get; set; } = true;
    /// <summary>"Open" and "Save" in Arctolite apps show Arctolite Files' own picker (off: Windows' File Explorer dialogs).</summary>
    public bool UseArctolitePicker { get; set; } = true;
    /// <summary>"Use AI features" (Settings › General and the intro): off hides every AI feature and stops the model (<see cref="AIGate"/>).</summary>
    public bool AIEnabled { get; set; } = true;
    /// <summary>Settings › Privacy › Microphone: off keeps every Arctolite app away from the microphone (<see cref="MicrophoneGate"/>).</summary>
    public bool MicrophoneEnabled { get; set; } = true;
}

public sealed class LayoutSettings
{
    public int LandscapeRows { get; set; } = 4;
    public int LandscapeColumns { get; set; } = 7;
    public int PortraitRows { get; set; } = 6;
    public int PortraitColumns { get; set; } = 4;
    /// <summary>Compute rows/columns from the screen size and icon size instead of using the fixed numbers.</summary>
    public bool AutoGrid { get; set; }
    /// <summary>
    /// 3.9: you set a column count yourself (Settings › Layout › Columns). Otherwise Home fits as many columns as the width
    /// between the widgets and the screen edge allows (<see cref="Layout.HomeGridGeometry"/>); the rows stay as set.
    /// </summary>
    public bool FixedColumns { get; set; }
    /// <summary>3.9's one-time switch to automatic columns: a column count that isn't the old default counts as yours.</summary>
    public bool AutoColumnsMigrated { get; set; }
    public double IconSize { get; set; } = 96;
    public double HorizontalSpacing { get; set; } = 56;
    public double VerticalSpacing { get; set; } = 40;
    public double MarginHorizontal { get; set; } = 96;
    public double MarginVertical { get; set; } = 32;
    public GridAlignment GridAlignment { get; set; } = GridAlignment.Center;
    public IndicatorPosition PageIndicator { get; set; } = IndicatorPosition.Bottom;
    public PageDotStyle PageDots { get; set; } = PageDotStyle.Glass;
    /// <summary>Page dot size in px (4 – 14).</summary>
    public double PageDotSize { get; set; } = 5.5;
    /// <summary>What a dock icon does under the mouse pointer.</summary>
    public DockHover DockHoverEffect { get; set; } = DockHover.Grow;
    /// <summary>One-time moves to new defaults (1.21): dock hover Grow, smaller page dots.</summary>
    public bool HoverDotsMigrated { get; set; }
    /// <summary>Page dots' opacity (0 – 1).</summary>
    public double PageDotOpacity { get; set; } = 0.6;
    /// <summary>The glass plate behind each icon (Glass plate shape): 0 = none, 1 = full glass.</summary>
    public double PlateGlass { get; set; } = 1;
    /// <summary>What a Home icon does under the mouse pointer.</summary>
    public TileHover TileHoverEffect { get; set; } = TileHover.Glow;
    /// <summary>3.3's one-time switch: the old default hover (Grow) became the soft accent Glow once. A later choice sticks.</summary>
    public bool TileGlowMigrated { get; set; }
    /// <summary>The Glow hover: one solid accent colour (the default) or animated.</summary>
    public GlowMotion HoverGlow { get; set; } = GlowMotion.Solid;
    /// <summary>An animated glow's motion: Off follows the accent animation (or a gentle Breathe when that's off).</summary>
    public AccentAnimation HoverGlowAnimation { get; set; } = AccentAnimation.Off;
    public BarPosition SearchBar { get; set; } = BarPosition.Top;
    public double SearchBarWidth { get; set; } = 520;
    public double IconCornerRadius { get; set; } = 22;
    public IconStyle IconStyle { get; set; } = IconStyle.Native;
    /// <summary>Squircle icons became the look in 1.5.0: switched on once for existing setups (superseded by <see cref="NativeMigrated"/>).</summary>
    public bool SquircleMigrated { get; set; }
    /// <summary>Native icons became the default in 2.4: switched on once for existing setups. A later choice sticks.</summary>
    public bool NativeMigrated { get; set; }
    /// <summary>Squircle icons: how see-through the coloured glass is (0 = solid, 0.8 = very clear).</summary>
    public double IconGlass { get; set; } = 0.45;
    public SquircleFill SquircleFill { get; set; } = SquircleFill.IconColor;
    /// <summary>How big the app's symbol is inside its squircle (share of the squircle).</summary>
    public double SymbolScale { get; set; } = 0.64;
    /// <summary>How big the icon is in its space for the other shapes (Native, glass plate, rounded): 0.5 – 1.0.</summary>
    public double NativeSymbolScale { get; set; } = 1.0;
    /// <summary>Small icons are cropped to their content and upscaled with sharpening, and Store apps use their large logos.</summary>
    public bool SharpIcons { get; set; } = true;
    /// <summary>Long app names wrap onto a second line instead of being cut off.</summary>
    public bool WrapLabels { get; set; } = true;
    /// <summary>Most lines a wrapped name can use (1–3).</summary>
    public int LabelLines { get; set; } = 3;
    /// <summary>A soft white-to-silver gradient on labels and the clock, like iOS.</summary>
    public bool LabelGradient { get; set; } = true;
    public IconColorMode IconColor { get; set; } = IconColorMode.Original;
    public bool ShowLabels { get; set; } = true;
    /// <summary>"iOS (San Francisco)" = SF Pro if installed, else Inter, else Segoe UI Variable. Or any installed font.</summary>
    public string LabelFont { get; set; } = "iOS (San Francisco)";
    public bool LabelFontMigrated { get; set; }
    public double LabelSize { get; set; } = 14;
    public LabelColorMode LabelColorMode { get; set; } = LabelColorMode.Auto;
    /// <summary>Swaps light and dark text (and the glass behind it): dark text for very light wallpapers.</summary>
    public bool InvertText { get; set; }
    public string LabelColor { get; set; } = "#FFFFFFFF";
    public int FolderColumns { get; set; } = 4;
    public int FolderRows { get; set; } = 3;
    public string FolderColor { get; set; } = "#FF2A2F3A";
    public double FolderOpacity { get; set; } = 0.55;
    public double FolderBlur { get; set; } = 18;
    /// <summary>Glass tint (0 – 1): 15% by default (3.3; it was 45%).</summary>
    public double GlassOpacity { get; set; } = DefaultGlassTint;
    public const double DefaultGlassTint = 0.15, OldDefaultGlassTint = 0.45;
    /// <summary>3.3's one-time switch: the old default glass tint (45%) became 15% once. A later choice sticks.</summary>
    public bool GlassTintMigrated { get; set; }
    /// <summary>Liquid glass: panels show a blurred, magnified slice of the wallpaper with a specular rim and sheen.</summary>
    public bool LiquidGlass { get; set; } = true;
    /// <summary>Flat: no glass anywhere (no see-through panels, rims or sheen), solid surfaces like Material design.</summary>
    public bool FlatSurfaces { get; set; }
    /// <summary>Flat look: how solid Home's surfaces are (widgets, search bar, dock, window bar, top bar buttons), 0 – 1.</summary>
    public double FlatOpacity { get; set; } = 1;
    public bool ShowDock { get; set; } = true;
    /// <summary>The big touch-friendly window bar along the very bottom of the launcher.</summary>
    public bool ShowTaskStrip { get; set; } = true;
    /// <summary>Group a program's windows into one button on the window bar.</summary>
    public bool GroupWindows { get; set; }
    /// <summary>Show the last few apps you opened at the end of the dock.</summary>
    public bool DockRecentApps { get; set; } = true;
    public int DockRecentCount { get; set; } = 3;
    /// <summary>Newest files shown when a dock folder stack opens.</summary>
    public int StackMaxFiles { get; set; } = 40;
    public double TaskStripHeight { get; set; } = 58;
    public double TaskStripButtonWidth { get; set; } = 230;
    public bool TaskStripShowTitles { get; set; } = true;
    public FolderDropMode FolderDrop { get; set; } = FolderDropMode.Auto;
    /// <summary>The File Explorer button in the top bar, on every page.</summary>
    public bool ShowExplorerButton { get; set; } = true;
    /// <summary>Sound button beside the search bar: volume slider, mute and output device switching.</summary>
    public bool ShowVolumeButton { get; set; } = true;
    /// <summary>Brightness button beside the search bar: built-in screen and external monitors.</summary>
    public bool ShowBrightnessButton { get; set; } = true;
    /// <summary>Where it opens: a preset key (thispc, home, downloads, documents…) or a folder path.</summary>
    public string ExplorerLocation { get; set; } = "thispc";
    public double DockIconSize { get; set; } = 64;
    /// <summary>macOS-style magnification under the mouse pointer (1 = off).</summary>
    public double DockMagnification { get; set; } = 1.6;
    /// <summary>Show a dot under docked apps that are running.</summary>
    public bool DockRunningIndicators { get; set; } = true;
    /// <summary>Recent files and app actions (New window, Private window…) in app menus.</summary>
    public bool MenuRecentsAndActions { get; set; } = true;
    public bool ShowClock { get; set; } = true;
    public bool ShowDate { get; set; } = true;
    public bool ShowBattery { get; set; } = true;
    public bool ShowStatusIcons { get; set; } = true;
    public bool ShowPowerButton { get; set; } = true;
    /// <summary>The top bar's items, in order, in its left and right groups (edit mode drags them around).</summary>
    public List<string> TopBarLeft { get; set; } = new(TopBarKeys.DefaultLeft);
    public List<string> TopBarRight { get; set; } = new(TopBarKeys.DefaultRight);
    /// <summary>The Arctolite Center button in the top bar (Arctolite Center itself stays on its gestures).</summary>
    public bool ShowCenterButton { get; set; } = true;
    /// <summary>Store-app icons lose the Windows accent-colour square Windows draws behind them (any icon shape).</summary>
    public bool RemoveAccentPlates { get; set; } = true;
    /// <summary>The open-windows button in the top bar (only shown when there's no dock or window bar).</summary>
    public bool ShowWindowsButton { get; set; } = true;
    /// <summary>Which edge of the screen the window bar runs along.</summary>
    public WindowBarSide TaskStripSide { get; set; } = WindowBarSide.Bottom;
    public bool AutoAlign { get; set; } = true;
    public bool SeparatePortraitLayout { get; set; }
    public bool CleanupEmptyPages { get; set; } = true;
    public HomeContents HomeMode { get; set; } = HomeContents.AllApps;
    /// <summary>"All my apps" only from these places (see <see cref="HomeSource"/>). Null = everywhere.</summary>
    public List<string>? HomeSources { get; set; }
    /// <summary>Put apps installed after setup on the Home screen automatically.</summary>
    public bool NewAppsToHome { get; set; } = true;
    public bool FolderCloseOnLaunch { get; set; } = true;
    /// <summary>An iOS-style App Library after the last Home page (3.10; after page 1 in 3.8–3.9): every app sorted into category folders. On by default since 3.9.</summary>
    public bool AppLibrary { get; set; } = true;
    /// <summary>3.9's one-time switch: the App Library page is on (3.8 had it off by default). Turning it off later sticks.</summary>
    public bool AppLibraryMigrated { get; set; }

    public LayoutSettings Clone() => (LayoutSettings)MemberwiseClone();
}

public sealed class LayoutProfile
{
    public string Name { get; set; } = "Profile";
    public LayoutSettings Layout { get; set; } = new();
}

public sealed class WallpaperSettings
{
    public WallpaperMode Mode { get; set; } = WallpaperMode.BlurredWindowsWallpaper;
    public string? ImagePath { get; set; }
    public string? VideoPath { get; set; }
    public string? SlideshowFolder { get; set; }
    public int SlideshowIntervalSeconds { get; set; } = 30;
    public string SolidColor { get; set; } = "#FF101522";
    public string GradientStart { get; set; } = "#FF1B2A6B";
    public string GradientEnd { get; set; } = "#FF6B2A5E";
    public double GradientAngle { get; set; } = 135;
    public double Blur { get; set; } = 40;
    /// <summary>Opacity of the wallpaper itself (the rest is the theme tint).</summary>
    public double Opacity { get; set; } = 1.0;
    public double Brightness { get; set; } = 0.85;
    public double Contrast { get; set; } = 1.0;
    public double Saturation { get; set; } = 1.15;
    public WallpaperScaling Scaling { get; set; } = WallpaperScaling.Fill;
    public WallpaperAnchor Anchor { get; set; } = WallpaperAnchor.Center;
    public double AnimationSpeed { get; set; } = 1.0;
    /// <summary>Dim the wallpaper a little more in dark theme and lift it in light theme.</summary>
    public bool AutoAppearance { get; set; } = true;
}

public sealed class AnimationSettings
{
    public bool Enabled { get; set; } = true;
    public double Speed { get; set; } = 1.0;
    public double Intensity { get; set; } = 1.0;
    public bool Wiggle { get; set; } = true;
    public bool StaggeredEntrance { get; set; } = true;
    public bool ReducedMotion { get; set; }
}

public sealed class GestureSettings
{
    public bool SwipeDownForSearch { get; set; } = true;
    public bool SwipeUpToDismiss { get; set; } = true;
    public bool PinchToResize { get; set; } = true;
    public int LongPressMs { get; set; } = 450;
    public double DragThreshold { get; set; } = 12;
    public int EdgeFlipDelayMs { get; set; } = 550;
    public bool PalmRejection { get; set; } = true;
    public EdgeHandle EdgeHandle { get; set; } = EdgeHandle.Off;
    /// <summary>Two-finger sideways swipe on a precision touchpad moves between pages.</summary>
    public bool TouchpadTwoFingerPages { get; set; } = true;
    /// <summary>Three- or four-finger swipes on the touchpad: sideways changes page, down opens search, up closes.</summary>
    public bool TouchpadThreeFinger { get; set; } = true;
    /// <summary>Home screen: swipe or scroll down / up (wherever the pointer is).</summary>
    public VerticalAction DownAction { get; set; } = VerticalAction.GlassCenter;
    public VerticalAction UpAction { get; set; } = VerticalAction.Windows;
    /// <summary>Old swipe settings have been carried over to Down/UpAction (once).</summary>
    public bool VerticalMigrated { get; set; }
    /// <summary>Auto-fading edge panels over other apps: top = Arctolite Center, bottom = open windows.</summary>
    public bool WindowsEdgePanel { get; set; } = true;
    public bool EdgePanelsFade { get; set; } = true;
    /// <summary>Slide sideways along the bottom pill to switch to the previous / next app.</summary>
    public bool PillSwipeSwitchesApps { get; set; } = true;
    /// <summary>Scroll at the bottom edge of a screen (over any app) opens the window previews.</summary>
    public bool BottomEdgeScroll { get; set; } = true;
    /// <summary>Arctolite Center: pull down from the top edge over any app for brightness, sound, Wi-Fi, Bluetooth, media.</summary>
    public bool GlassCenter { get; set; } = true;
    public CenterHandlePosition GlassCenterHandle { get; set; } = CenterHandlePosition.TopCenter;
    /// <summary>Show the handle as a round glass button (easy to see and tap) instead of a slim pill.</summary>
    public bool GlassCenterButtonHandle { get; set; } = true;
    /// <summary>Scrolling with the pointer at the very top edge of a screen opens Arctolite Center (any app).</summary>
    public bool GlassCenterTopEdgeScroll { get; set; } = true;
    /// <summary>Mouse wheel / two-finger up-down scroll moves between pages.</summary>
    public bool WheelChangesPages { get; set; } = true;
    /// <summary>Touchpad pinch (and Ctrl + mouse wheel) resizes icons.</summary>
    public bool TouchpadPinchToResize { get; set; } = true;
    public double TouchpadSensitivity { get; set; } = 1.0;
}

public sealed class KeyboardSettings
{
    public bool SwitcherHotkeyEnabled { get; set; } = true;
    public bool CenterHotkeyEnabled { get; set; } = true;
    public int CenterHotkeyModifiers { get; set; } = 3; // Ctrl+Alt
    public int CenterHotkeyKey { get; set; } = 0x43; // C
    public int SwitcherHotkeyModifiers { get; set; } = 3; // Ctrl+Alt
    public int SwitcherHotkeyKey { get; set; } = 0x57; // W
    public bool HotkeyEnabled { get; set; } = true;
    /// <summary>Win32 MOD_* flags (Alt=1, Ctrl=2, Shift=4, Win=8).</summary>
    public int HotkeyModifiers { get; set; } = 3; // Ctrl+Alt
    /// <summary>Win32 virtual-key code.</summary>
    public int HotkeyKey { get; set; } = 0x20; // Space
    public bool EscapeCloses { get; set; } = true;
    public bool TypeToSearch { get; set; } = true;
}

public sealed class ActivationSettings
{
    public HotCorner HotCorner { get; set; } = HotCorner.None;
    public int HotCornerDelayMs { get; set; } = 250;
    public bool OpenOnTabletPosture { get; set; }
    public bool DismissOnLaptopPosture { get; set; }
    public bool TrayIcon { get; set; } = true;
    /// <summary>Stay running in the background after the launcher closes, so it reopens instantly.</summary>
    public bool KeepResident { get; set; } = true;
    public bool Paused { get; set; }
}

public sealed class StartupSettings
{
    public bool LaunchAtLogin { get; set; } = true;
    /// <summary>Open full screen right after sign-in, like a desktop (2.3: the default).</summary>
    public bool ShowAtLogin { get; set; } = true;
    /// <summary>2.3 turned <see cref="ShowAtLogin"/> on once for everyone; turning it off afterwards sticks.</summary>
    public bool ShowAtLoginMigrated { get; set; }
}

public sealed class DisplaySettings
{
    public DisplayTarget Target { get; set; } = DisplayTarget.Primary;
    public string? DeviceName { get; set; }
}

public sealed class PerformanceSettings
{
    public BatterySaver BatterySaver { get; set; } = BatterySaver.Auto;
    public bool ShowPerformanceOverlay { get; set; }
    /// <summary>
    /// 3.19: Settings › Performance › "Efficiency mode in the background" (on): while no Arctolite window can be seen
    /// and nothing plays, records, downloads, syncs or rings, the whole process runs under EcoQoS, below-normal priority
    /// and low memory priority (like Edge's efficiency mode). Off under Compatibility rendering.
    /// </summary>
    public bool EfficiencyMode { get; set; } = true;
}

public sealed class AccessibilitySettings
{
    public double TextScale { get; set; } = 1.0;
    public double MinTouchTarget { get; set; } = 48;
    public HighContrastMode HighContrast { get; set; } = HighContrastMode.FollowSystem;
    public bool AnnounceNames { get; set; } = true;
    public bool ThickFocus { get; set; } = true;
}

public sealed class SearchSettings
{
    public bool KeepHistory { get; set; } = true;
    public bool TrackUsage { get; set; } = true;
    public bool TouchKeyboardButton { get; set; } = true;
    public bool VoiceSearch { get; set; }
    public bool ShowSuggestions { get; set; } = true;
    /// <summary>Files and folders from the Windows Search index.</summary>
    public bool Files { get; set; } = true;
    /// <summary>Windows Settings pages ("bluetooth", "wallpaper" …).</summary>
    public bool SettingsPages { get; set; } = true;
    /// <summary>Calculator and unit conversions ("12*(3+4)", "5 km in miles").</summary>
    public bool QuickAnswers { get; set; } = true;
    /// <summary>Currency conversion ("100 usd to eur"): fetches daily rates from open.er-api.com.</summary>
    public bool Currency { get; set; } = true;
    /// <summary>A "Search the web for …" row.</summary>
    public bool WebSearch { get; set; } = true;
    /// <summary>Dates and world clock ("days until christmas", "time in Tokyo"), worked out on this PC.</summary>
    public bool DateAnswers { get; set; } = true;
    /// <summary>
    /// App content sources switched off for search (provider keys: "notes", "mail", "messages", "calendar", "ai",
    /// "reminders", "bible"). All are on by default; hidden or locked apps are always left out.
    /// </summary>
    public List<string> OffSources { get; set; } = new();

    public bool SourceOn(string key) => !OffSources.Contains(key, StringComparer.OrdinalIgnoreCase);
    public void SetSource(string key, bool on)
    {
        OffSources.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        if (!on) OffSources.Add(key);
    }
}

/// <summary>The App Library's sort and filter chips (remembered).</summary>
public sealed class LibraryViewSettings
{
    public Arctolite.Core.Discovery.LibraryOrder Order { get; set; } = Arctolite.Core.Discovery.LibraryOrder.Categories;
    public Arctolite.Core.Discovery.LibraryFilter Filter { get; set; } = Arctolite.Core.Discovery.LibraryFilter.All;
}

/// <summary>Hidden and locked apps (Settings › Privacy).</summary>
public sealed class PrivacySettings
{
    /// <summary>The app-lock PIN as a salted PBKDF2 hash (see PinHasher), never the PIN itself. Null = no PIN set.</summary>
    public string? PinHash { get; set; }
    /// <summary>Ask Windows Hello (face, fingerprint or the Windows PIN) first, when the PC has it.</summary>
    public bool UseWindowsHello { get; set; } = true;
    /// <summary>Apps that ask to unlock before they open.</summary>
    public List<string> LockedApps { get; set; } = new();
    /// <summary>Seeing the list of hidden apps (App Library, Settings) needs unlocking too.</summary>
    public bool HiddenNeedsUnlock { get; set; } = true;
}

public sealed class AdvancedSettings
{
    public bool ErrorLogging { get; set; } = true;
    public bool VerboseLogging { get; set; }
    public bool CheckForUpdates { get; set; }
    public string UpdateRepository { get; set; } = "";
    public DateTime? LastUpdateCheck { get; set; }
    public SortMode LastSort { get; set; } = SortMode.Manual;
    /// <summary>
    /// 3.17: Settings › Advanced › "Compatibility rendering" (off): forces every 3.16.3 rendering path, in case a new
    /// path misbehaves on a PC: see-through windows as per-pixel layered windows (AllowsTransparency, TransparencyPolicy),
    /// the accent glow turned by the shared UI-thread clock instead of its own animations, no cached glow/tile bitmaps
    /// (glow and Arctolite Center), and no pausing of windows that can't be seen (Presence).
    /// </summary>
    public bool CompatibilityRendering { get; set; }
    /// <summary>
    /// 3.18: Settings › Advanced › "Device class": Auto (detected at start), or forced Standard / Light. Light only
    /// changes invisible things (fewer glows turning at once, more start-up work deferred, idle models unloaded sooner).
    /// </summary>
    public DeviceClassSetting DeviceClass { get; set; } = DeviceClassSetting.Auto;
}

public sealed class AppSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public GeneralSettings General { get; set; } = new();
    public LayoutSettings Layout { get; set; } = new();
    public List<LayoutProfile> Profiles { get; set; } = new();
    public WallpaperSettings Wallpaper { get; set; } = new();
    public AnimationSettings Animations { get; set; } = new();
    public GestureSettings Gestures { get; set; } = new();
    public KeyboardSettings Keyboard { get; set; } = new();
    public ActivationSettings Activation { get; set; } = new();
    public StartupSettings Startup { get; set; } = new();
    public DisplaySettings Display { get; set; } = new();
    public PerformanceSettings Performance { get; set; } = new();
    public AccessibilitySettings Accessibility { get; set; } = new();
    public SearchSettings Search { get; set; } = new();
    /// <summary>The App Library's sort and filter.</summary>
    public LibraryViewSettings Library { get; set; } = new();
    public AdvancedSettings Advanced { get; set; } = new();
    public FilesSettings Files { get; set; } = new();
    public WidgetSettings Widgets { get; set; } = new();
    public PlayerSettings Player { get; set; } = new();
    public PhotosSettings Photos { get; set; } = new();
    public BrowserSettings Browser { get; set; } = new();
    public PrivacySettings Privacy { get; set; } = new();
    /// <summary>3.12: the Home top bar clock's look (fonts, formats, colour, place).</summary>
    public TopClockSettings HomeClock { get; set; } = new();
}
