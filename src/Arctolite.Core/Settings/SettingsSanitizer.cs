using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Settings;

/// <summary>
/// Clamps every value into its valid range and repairs nulls. Runs after every load and every import,
/// so a hand-edited or corrupted file can never put the launcher into a broken state.
/// </summary>
public static partial class SettingsSanitizer
{
    [GeneratedRegex("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex HexColor();

    public static bool IsColor(string? s) => s is not null && HexColor().IsMatch(s);

    static string Color(string? s, string fallback) => IsColor(s) ? s!.ToUpperInvariant() : fallback;

    static double C(double v, double min, double max, double fallback) =>
        double.IsNaN(v) || double.IsInfinity(v) ? fallback : Math.Clamp(v, min, max);

    static int C(int v, int min, int max) => Math.Clamp(v, min, max);

    static T E<T>(T v, T fallback) where T : struct, Enum => Enum.IsDefined(v) ? v : fallback;

    [GeneratedRegex("^[a-z]{2,3}(-[A-Za-z]{2,4})?$")]
    private static partial Regex LanguageCode();

    /// <summary>Arctolite Browser's downloads, translation and tabs (groups, pins, recently closed).</summary>
    static void SanitizeBrowserTabs(BrowserSettings b, Func<string?, bool> web)
    {
        b.DownloadFolder = (b.DownloadFolder ?? "").Trim();
        if (b.DownloadFolder.Length > 0 && (!Path.IsPathFullyQualified(b.DownloadFolder) || b.DownloadFolder.IndexOfAny(Path.GetInvalidPathChars()) >= 0)) b.DownloadFolder = "";
        b.AutoOpenTypes = Arctolite.Core.Apps.Browser.DownloadOpenRules.Clean(b.AutoOpenTypes); // 3.20: never programs
        b.TranslateTo = (b.TranslateTo ?? "").Trim();
        if (b.TranslateTo.Length > 0 && !LanguageCode().IsMatch(b.TranslateTo)) b.TranslateTo = "";
        b.SleepTabsMinutes = Math.Clamp(b.SleepTabsMinutes, 0, 1440);
        b.CloseTabsAfter = E(b.CloseTabsAfter, CloseOldTabs.Never);
        b.TabGroups = (b.TabGroups ?? new()).Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).Select(g => g.Length > 40 ? g[..40] : g)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(30).ToList();
        var groups = new HashSet<string>(b.TabGroups, StringComparer.OrdinalIgnoreCase);
        b.CurrentGroup = groups.Contains(b.CurrentGroup ?? "") ? b.CurrentGroup! : "";
        var now = DateTime.Now;
        List<SavedTab> Clean(List<SavedTab>? list, int max) => (list ?? new()).Where(t => t is not null && web(t.Url)).Select(t =>
        {
            t.Title = (t.Title ?? "").Length > 300 ? t.Title![..300] : t.Title ?? "";
            t.Group = groups.Contains(t.Group ?? "") ? t.Group! : "";
            if (t.LastUsed > now || t.LastUsed.Year < 2000) t.LastUsed = now;
            return t;
        }).Take(max).ToList();
        b.Tabs = Clean(b.Tabs, 100);
        b.RecentlyClosed = Clean(b.RecentlyClosed, 25);
        foreach (var t in b.RecentlyClosed) t.Pinned = false;
        foreach (var t in b.Tabs.Concat(b.RecentlyClosed))
        {
            t.Position = Math.Clamp(t.Position, -1, 1000);
            t.BackUrls = (t.BackUrls ?? new()).Where(u => web(u)).TakeLast(Arctolite.Core.Apps.Browser.TabHistory.MaxBack).ToList();
        }
        b.TabLayout = E(b.TabLayout, BrowserTabLayout.Strip);
        b.MutedSites = (b.MutedSites ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim().ToLowerInvariant()).Distinct().Take(500).ToList();
        SanitizeBrowserFeatures(b, web);
    }

    /// <summary>3.20 browser features: zoom table, site permissions, pop-up list, start-up pages and choices.</summary>
    public static void SanitizeBrowserFeatures(BrowserSettings b, Func<string?, bool> web)
    {
        if (b.ShowInspect) { b.DevTools = true; b.ShowInspect = false; } // one switch: Developer tools (Inspect comes with it)
        b.SiteZoom = Arctolite.Core.Apps.Browser.SiteZoom.Sanitize(b.SiteZoom);
        b.DefaultZoom = Arctolite.Core.Apps.Browser.SiteZoom.Clamp(b.DefaultZoom);
        b.SitePermissions = Arctolite.Core.Apps.Browser.SitePermissions.Sanitize(b.SitePermissions);
        b.Toolbar = Arctolite.Core.Apps.Browser.ToolbarLayout.Sanitize(b.Toolbar); // 3.20.1: unknown items out, new ones in their default spot
        b.PopupsAllowedOn = (b.PopupsAllowedOn ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim().ToLowerInvariant()).Distinct().Take(500).ToList();
        b.Startup = E(b.Startup, BrowserStartup.Continue);
        if (!b.StartupMigrated) { b.Startup = b.RestoreTabs ? BrowserStartup.Continue : BrowserStartup.NewTab; b.StartupMigrated = true; }
        b.RestoreTabs = b.Startup == BrowserStartup.Continue;
        b.StartupPages = (b.StartupPages ?? new()).Where(web).Distinct().Take(20).ToList();
        b.ReaderFontSize = double.IsFinite(b.ReaderFontSize) ? Math.Clamp(b.ReaderFontSize, 12, 40) : 20;
        b.ClearRange = E(b.ClearRange, Arctolite.Core.Apps.Browser.ClearRange.AllTime);
        b.ClearKinds &= (Arctolite.Core.Apps.Browser.ClearKinds)255;
    }

    /// <summary>
    /// 2.5's one-time switch: settings still following Windows' accent (the old default, which nobody had to pick) move
    /// to Arctolite's light blue. A custom colour stays; picking "Windows accent" again later sticks.
    /// </summary>
    public static void MigrateAccent(GeneralSettings g)
    {
        if (g.AccentMigrated) return;
        g.AccentMigrated = true;
        if (g.AccentMode == AccentMode.System) g.AccentMode = AccentMode.Arctolite;
    }

    /// <summary>
    /// 3.11's one-time switch: settings still on Arctolite blue (the old default) move to black. Windows' accent and a
    /// custom colour stay; picking Arctolite blue again later sticks. Runs after <see cref="MigrateAccent"/>, so a very
    /// old setup still following Windows (the 2.x default) ends on black too.
    /// </summary>
    public static void MigrateAccentBlack(GeneralSettings g)
    {
        if (g.AccentBlackMigrated) return;
        g.AccentBlackMigrated = true;
        if (g.AccentMode == AccentMode.Arctolite) g.AccentMode = AccentMode.Black;
    }

    /// <summary>
    /// 3.14's one-time switch: "Include accent colour" in the accent glow goes off for everyone (3.13 had it on by
    /// default, which lightened a black accent to near-white in the glow). Turning it on again later sticks.
    /// </summary>
    public static void MigrateGlowIncludeAccent(GeneralSettings g)
    {
        if (g.AccentGlowIncludeAccentOffMigrated) return;
        g.AccentGlowIncludeAccentOffMigrated = true;
        g.AccentGlowIncludeAccent = false;
    }

    /// <summary>
    /// 3.3's one-time switches: Home icons glow under the mouse (the old default, Grow, becomes Glow) and the glass tint
    /// is 15% (the old default, 45%, becomes 15%). Something picked on purpose stays, and a later choice sticks.
    /// </summary>
    public static void MigrateGlowAndTint(LayoutSettings l)
    {
        if (!l.TileGlowMigrated)
        {
            l.TileGlowMigrated = true;
            if (l.TileHoverEffect == TileHover.Grow) l.TileHoverEffect = TileHover.Glow;
        }
        if (!l.GlassTintMigrated)
        {
            l.GlassTintMigrated = true;
            if (Math.Abs(l.GlassOpacity - LayoutSettings.OldDefaultGlassTint) < 0.005) l.GlassOpacity = LayoutSettings.DefaultGlassTint;
        }
    }

    /// <summary>
    /// 3.9's one-time switches: Home's columns become automatic (they fill the width a missing widget column leaves)
    /// unless the column counts differ from the old defaults (7 landscape, 4 portrait), which means you picked them;
    /// and the App Library page is on. A later choice sticks.
    /// </summary>
    public static void MigrateGridV39(LayoutSettings l)
    {
        if (!l.AutoColumnsMigrated)
        {
            l.AutoColumnsMigrated = true;
            var d = new LayoutSettings();
            if (l.LandscapeColumns != d.LandscapeColumns || l.PortraitColumns != d.PortraitColumns) l.FixedColumns = true;
        }
        if (!l.AppLibraryMigrated)
        {
            l.AppLibraryMigrated = true;
            l.AppLibrary = true;
        }
    }

    /// <summary>The "match Windows" look as saved by Arctolite Photos and Player (Arctolite.UI.Apps.AppLook.Auto).</summary>
    public const int LookAuto = 5;

#pragma warning disable CS0618 // the removed looks and the see-through background are only read here, to move them on
    /// <summary>
    /// 3.0 removed the Frosted and Gray looks and the see-through blur background. Saved ones move on (every load:
    /// what they become is always valid, so running it again changes nothing): Frosted and Gray (and anything
    /// unknown) become "match Windows" (Auto) in the launcher, Arctolite Files, Browser, Photos and Player; the
    /// see-through blur background becomes the blurred Windows wallpaper (2.4's default).
    /// </summary>
    public static void MigrateLooks(AppSettings s)
    {
        if (s.General.Theme is not (ThemeMode.Auto or ThemeMode.Light or ThemeMode.Dark or ThemeMode.Oled)) s.General.Theme = ThemeMode.Auto;
        if (s.Files.Look is not (FilesLook.Dark or FilesLook.Light or FilesLook.Oled or FilesLook.Auto)) s.Files.Look = FilesLook.Auto;
        if (s.Browser.Look is not (BrowserLook.Dark or BrowserLook.Light or BrowserLook.Oled or BrowserLook.Auto)) s.Browser.Look = BrowserLook.Auto;
        s.Photos.Look = LookNumber(s.Photos.Look);
        s.Player.Look = LookNumber(s.Player.Look);
        if (s.Wallpaper.Mode == WallpaperMode.LiveBlur || !Enum.IsDefined(s.Wallpaper.Mode)) s.Wallpaper.Mode = WallpaperMode.BlurredWindowsWallpaper;
    }
#pragma warning restore CS0618

    /// <summary>A look saved as a number: Dark 0, Light 1, OLED 2 and Auto 5 stay; Frosted 3, Gray 4 and unknown are Auto.</summary>
    public static int LookNumber(int look) => look is 0 or 1 or 2 or LookAuto ? look : LookAuto;

    public static AppSettings Sanitize(AppSettings? s)
    {
        s ??= new AppSettings();
        s.General ??= new(); s.Layout ??= new(); s.Profiles ??= new(); s.Wallpaper ??= new(); s.Animations ??= new();
        s.Gestures ??= new(); s.Keyboard ??= new(); s.Activation ??= new(); s.Startup ??= new(); s.Display ??= new();
        s.Performance ??= new(); s.Accessibility ??= new(); s.Search ??= new(); s.Advanced ??= new(); s.Files ??= new();
        s.Photos ??= new();
        s.Search.OffSources = (s.Search.OffSources ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList();
        s.Library ??= new();
        s.Library.Order = E(s.Library.Order, Arctolite.Core.Discovery.LibraryOrder.Categories);
        s.Library.Filter = E(s.Library.Filter, Arctolite.Core.Discovery.LibraryFilter.All);
        s.HomeClock = TopClock.Sanitize(s.HomeClock);
        s.Privacy ??= new();
        if (!PinHasher.IsWellFormed(s.Privacy.PinHash)) s.Privacy.PinHash = null;
        s.Privacy.LockedApps = (s.Privacy.LockedApps ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).Take(500).ToList();
        if (!s.Layout.HoverDotsMigrated)
        {
            // New defaults: the dock grows the icon under the pointer like Home does; page dots are smaller and quieter.
            s.Layout.HoverDotsMigrated = true;
            if (s.Layout.DockHoverEffect == DockHover.Magnify) s.Layout.DockHoverEffect = DockHover.Grow;
            if (Math.Abs(s.Layout.PageDotSize - 7) < 0.01) s.Layout.PageDotSize = 5.5;
        }
        s.Layout.PageDotOpacity = double.IsFinite(s.Layout.PageDotOpacity) ? Math.Clamp(s.Layout.PageDotOpacity, 0, 1) : 0.6;
        s.Layout.PlateGlass = double.IsFinite(s.Layout.PlateGlass) ? Math.Clamp(s.Layout.PlateGlass, 0, 1) : 1;
        s.Layout.PageDots = E(s.Layout.PageDots, PageDotStyle.Glass);
        s.Layout.PageDotSize = double.IsFinite(s.Layout.PageDotSize) ? Math.Clamp(s.Layout.PageDotSize, 3, 14) : 5.5;
        s.Layout.DockHoverEffect = E(s.Layout.DockHoverEffect, DockHover.Grow);
        s.Layout.TileHoverEffect = E(s.Layout.TileHoverEffect, TileHover.Glow);
        s.Layout.FlatOpacity = double.IsFinite(s.Layout.FlatOpacity) ? Math.Clamp(s.Layout.FlatOpacity, 0, 1) : 1;
        s.Layout.NativeSymbolScale = double.IsFinite(s.Layout.NativeSymbolScale) ? Math.Clamp(s.Layout.NativeSymbolScale, 0.5, 1.0) : 1.0;
        s.Browser ??= new();
        s.Browser.Search = E(s.Browser.Search, SearchEngine.Google);
        MigrateDarkPages(s.Browser);
        s.Browser.HiddenExtensionButtons = (s.Browser.HiddenExtensionButtons ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Take(200).ToList();
        s.Browser.NewTab = E(s.Browser.NewTab, NewTabPage.Favorites);
        static bool Web(string? u) => Uri.TryCreate(u, UriKind.Absolute, out var x) && (x.Scheme == "https" || x.Scheme == "http");
        if (!Web(s.Browser.HomePage)) s.Browser.HomePage = "https://www.google.com/";
        if (!Web(s.Browser.NewTabUrl)) s.Browser.NewTabUrl = "";
        s.Browser.AllowAdsOn = (s.Browser.AllowAdsOn ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim().ToLowerInvariant()).Distinct().Take(500).ToList();
        s.Browser.OpenTabs = (s.Browser.OpenTabs ?? new()).Where(x => Uri.TryCreate(x, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http")).Take(50).ToList();
        SanitizeBrowserTabs(s.Browser, Web);
        {
            // Every top bar item exactly once, in one of the two groups.
            var lay = s.Layout;
            var left = (lay.TopBarLeft ?? new()).Where(x => TopBarKeys.All.Contains(x)).Distinct().ToList();
            var right = (lay.TopBarRight ?? new()).Where(x => TopBarKeys.All.Contains(x) && !left.Contains(x)).Distinct().ToList();
            foreach (var key in TopBarKeys.All)
                if (!left.Contains(key) && !right.Contains(key)) (TopBarKeys.DefaultLeft.Contains(key) ? left : right).Add(key);
            lay.TopBarLeft = left; lay.TopBarRight = right;
            lay.TaskStripSide = E(lay.TaskStripSide, WindowBarSide.Bottom);
        }
        s.Photos.Folders = (s.Photos.Folders ?? new()).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList();
        s.Photos.Favorites = (s.Photos.Favorites ?? new()).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).TakeLast(5000).ToList();
        s.Photos.Columns = Math.Clamp(s.Photos.Columns, 2, 14);
        s.Photos.SlideSeconds = Math.Clamp(s.Photos.SlideSeconds, 2, 30);
        s.Photos.ViewMode = Arctolite.Core.Apps.Photos.PhotoFit.Normalize(s.Photos.ViewMode);
        s.Player ??= new();
        s.Player.Loop = E(s.Player.Loop, PlayerLoop.One);
        s.Player.Aspect = E(s.Player.Aspect, PlayerAspect.Fit);
        s.Player.Volume = Math.Clamp(s.Player.Volume, 0, 125);
        s.Player.HideAfterSeconds = Math.Clamp(s.Player.HideAfterSeconds, 0, 60);
        s.Player.SkipSeconds = Math.Clamp(s.Player.SkipSeconds, 3, 120);
        if (!string.IsNullOrEmpty(s.Player.AccentColor) && !IsColor(s.Player.AccentColor)) s.Player.AccentColor = "";
        s.Player.AccentColor ??= "";
        s.Player.Positions ??= new();
        s.Player.Watched ??= new();
        s.Player.SubtitleDelays ??= new();
        s.Player.LibraryFolders = (s.Player.LibraryFolders ?? new()).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList();
        s.Player.LibraryTab = Math.Clamp(s.Player.LibraryTab, 0, 1);
        if (s.Player.SubtitleOutline is not (0 or 2 or 4 or 6)) s.Player.SubtitleOutline = 4;
        if (s.Player.SubtitleDelays.Count > 2000) s.Player.SubtitleDelays = s.Player.SubtitleDelays.Take(2000).ToDictionary(p => p.Key, p => p.Value);
        s.Player.PipBounds ??= "";
        if (s.Player.Positions.Count > 500 || s.Player.Positions.Values.Any(v => v is null))
            s.Player.Positions = s.Player.Positions.Where(p => p.Value is not null).OrderByDescending(p => p.Value.Used).Take(500).ToDictionary(p => p.Key, p => p.Value);
        SanitizePlayerExtras(s.Player);
        s.Widgets ??= new();
        var wd = s.Widgets;
        wd.Items ??= new();
        if (!wd.VerticalGapMigrated)
        {
            // Once (2.4): calendar and weather sat too close; the old 20 px default becomes 36 px. A gap picked later sticks.
            wd.VerticalGapMigrated = true;
            if (Math.Abs(wd.VerticalGap - WidgetSettings.OldVerticalGap) < 0.01) wd.VerticalGap = WidgetSettings.DefaultVerticalGap;
        }
        if (!wd.VerticalGapV38Migrated)
        {
            // Once (3.8): 2.4's 36 px looked too airy; the untouched default becomes 22 px. A gap picked by hand stays.
            wd.VerticalGapV38Migrated = true;
            wd.VerticalGap = WidgetDefaults.MigrateVerticalGap(wd.VerticalGap);
        }
        wd.VerticalGap = double.IsFinite(wd.VerticalGap) ? Math.Clamp(wd.VerticalGap, 0, 60) : WidgetSettings.DefaultVerticalGap;
        wd.IconGap = double.IsFinite(wd.IconGap) ? Math.Clamp(wd.IconGap, 0, 160) : WidgetSettings.DefaultIconGap;
        if (!wd.CalendarGrayMigrated)
        {
            wd.CalendarGrayMigrated = true;
            if (string.Equals(wd.CalendarColor, "#FFFF453A", StringComparison.OrdinalIgnoreCase)) wd.CalendarColor = "#FF8E8E93"; // red was never picked by hand
        }
        static double Pad(double v, double d) => double.IsFinite(v) ? Math.Clamp(v, 0, 240) : d;
        wd.LeftTop = Pad(wd.LeftTop, 26); wd.LeftBottom = Pad(wd.LeftBottom, 10);
        wd.RightTop = Pad(wd.RightTop, 26); wd.RightBottom = Pad(wd.RightBottom, 10);
        if (!wd.DefaultsAdded)
        {
            // First run (or coming from 1.5/1.6): date, weather and now playing in the left column (3.8; no sticky
            // note by default). Someone who had switched both old widgets off doesn't get new ones pushed on them.
            if (wd.Items.Count == 0 && (wd.ShowCalendar || wd.ShowWeather))
                wd.Items.AddRange(WidgetDefaults.NewSet(wd.ShowCalendar, wd.ShowWeather));
            wd.DefaultsAdded = true;
            wd.RightSideMigrated = true; // 1.11's move to the right is history: the new set stays on the left
            wd.DefaultsV38Migrated = true;
        }
        if (!wd.RightSideMigrated)
        {
            foreach (var i in wd.Items.Where(i => i is not null && i.Kind is WidgetKind.NowPlaying or WidgetKind.Notes)) i.Side = WidgetSide.Right;
            wd.RightSideMigrated = true;
        }
        if (!wd.DefaultsV38Migrated)
        {
            // Once (3.8): still on the old default set (untouched)? The empty note goes and now playing joins the left
            // column under weather. A set changed by hand stays as it is.
            wd.DefaultsV38Migrated = true;
            WidgetDefaults.MigrateOldDefaults(wd);
        }
        var seen = new HashSet<string>();
        wd.Items = wd.Items.Where(i => i is not null).Take(40).ToList();
        foreach (var i in wd.Items)
        {
            if (string.IsNullOrWhiteSpace(i.Id) || !seen.Add(i.Id)) { i.Id = Guid.NewGuid().ToString("N")[..10]; seen.Add(i.Id); }
            i.Kind = E(i.Kind, WidgetKind.Notes);
            i.Size = E(i.Size, WidgetSize.Medium);
            i.Side = E(i.Side, WidgetSide.Left);
            if (i.Page is < 0 or > 200) i.Page = null;
            if (i.Text is { Length: > 20000 }) i.Text = i.Text[..20000];
            if (i.Color is not null && i.Color != "none" && i.Color != WidgetItem.FrostNote && i.Color != WidgetItem.DarkNote && !IsColor(i.Color)) i.Color = null; // "none" = plain glass note
            i.Look = E(i.Look, WidgetLook.Standard);
            i.Zones = i.Zones?.Where(z => !string.IsNullOrWhiteSpace(z)).Take(8).ToList();
            i.Countdowns = i.Countdowns?.Where(c => c is not null).Take(12).ToList();
            if (i.Countdowns is not null)
                foreach (var c in i.Countdowns)
                {
                    c.Title = (c.Title ?? "").Trim();
                    if (c.Title.Length > 80) c.Title = c.Title[..80];
                    if (c.When.Year is < 1900 or > 9000) c.When = DateTime.Today.AddDays(7);
                }
            if (i.SkinPath is { } sp && (sp.Length > 1024 || sp.IndexOfAny(Path.GetInvalidPathChars()) >= 0)) i.SkinPath = null;
            i.ClockFace = E(i.ClockFace, ClockFace.Classic);
            i.SecondHand = E(i.SecondHand, SecondHand.Auto);
            if (i.Bluetooth is not null) BluetoothWidget.Sanitize(i.Bluetooth);
        }
        if (!wd.NotesFrostMigrated)
        {
            // Once (2.4): notes on the old default (no colour picked = yellow) become frosted blue. A colour picked by hand stays.
            foreach (var i in wd.Items.Where(i => i.Kind == WidgetKind.Notes && i.Color is null)) i.Color = WidgetItem.FrostNote;
            wd.NotesFrostMigrated = true;
        }
        if (!wd.NotesDarkMigrated)
        {
            // Once (2.5): frosted blue read as a white card on light wallpapers. Notes on it (or on no colour) take the
            // new default, dark smoked glass (null). Yellow, pink, plain glass and the rest were picked by hand and stay.
            foreach (var i in wd.Items.Where(i => i.Kind == WidgetKind.Notes && i.Color is null or WidgetItem.FrostNote)) i.Color = null;
            wd.NotesDarkMigrated = true;
        }
        wd.Scale = C(wd.Scale, 0.8, 1.4, 1);
        if (!IsColor(wd.CalendarColor)) wd.CalendarColor = "#FF8E8E93";
        s.Widgets.WeatherMode = E(s.Widgets.WeatherMode, WeatherLocationMode.Network);
        s.Widgets.Unit = E(s.Widgets.Unit, TemperatureUnit.Auto);
        if (s.Widgets.Latitude is { } la && (!double.IsFinite(la) || la < -90 || la > 90)) s.Widgets.Latitude = null;
        if (s.Widgets.Longitude is { } lo && (!double.IsFinite(lo) || lo < -180 || lo > 180)) s.Widgets.Longitude = null;
        if (s.Widgets.City is { Length: > 120 }) s.Widgets.City = s.Widgets.City[..120];
        s.Files.TileSize = double.IsFinite(s.Files.TileSize) ? Math.Clamp(s.Files.TileSize, 100, 220) : 132;
        s.Files.View = E(s.Files.View, FilesView.Tiles);
        s.Files.Sort = E(s.Files.Sort, FilesSort.Name);
        {
            var names = s.Files.TagNames ?? new();
            s.Files.TagNames = Enumerable.Range(0, FilesSavedTab.DefaultTagNames.Length)
                .Select(i => i < names.Count && !string.IsNullOrWhiteSpace(names[i]) ? names[i].Trim()[..Math.Min(40, names[i].Trim().Length)] : FilesSavedTab.DefaultTagNames[i]).ToList();
            s.Files.SavedTabs = (s.Files.SavedTabs ?? new()).Where(t => t is not null && t.Path is not null && t.Path.Length < 2000).Take(40).ToList();
            foreach (var t in s.Files.SavedTabs) { t.Pane = C(t.Pane, 0, 1); t.View = E(t.View, FilesView.Tiles); }
        }

        var g = s.General;
        g.Theme = E(g.Theme, ThemeMode.Auto);
        g.AccentMode = E(g.AccentMode, AccentMode.Black);
        g.AccentColor = Color(g.AccentColor, GeneralSettings.ArctoliteAccent);
        g.RecentColors = Arctolite.Core.Tints.ColorMath.AddRecent(g.RecentColors, "");
        MigrateAccent(g);
        MigrateAccentBlack(g);
        MigrateGlowIncludeAccent(g);
        g.AccentAnimation = E(g.AccentAnimation, AccentAnimation.Off);
        g.AccentPalette = E(g.AccentPalette, AccentPalette.Gemini);
        g.AccentAnimationSpeed = C(g.AccentAnimationSpeed, 0.25, 3, 1);
        g.AccentCustomPalette = Arctolite.Core.Tints.AccentMotion.CleanPalette(g.AccentCustomPalette);
        g.AccentGlowColors = E(g.AccentGlowColors, AccentGlowColors.Island);
        g.AccentGlowStrength = E(g.AccentGlowStrength, AccentGlowStrength.Normal);
        g.AccentGlowSpeed = C(g.AccentGlowSpeed, 0.25, 3, 1);
        g.SelectionHighlight = E(g.SelectionHighlight, SelectionHighlight.Glow);

        s.Layout = SanitizeLayout(s.Layout);
        // One time only, and only the live setup (saved profiles keep their own icon shape).
        // (1.5's one-time switch to squircles is superseded by 2.4's switch to native icons below.)
        s.Layout.SquircleMigrated = true;
        // Once (2.4): native icons become the look. Picking another shape later sticks.
        if (!s.Layout.NativeMigrated) { s.Layout.IconStyle = IconStyle.Native; s.Layout.NativeMigrated = true; }
        // Once: the old default font (Windows' own) becomes the iOS font. Picking it again later sticks.
        MigrateGlowAndTint(s.Layout);
        MigrateGridV39(s.Layout);
        if (!s.Layout.LabelFontMigrated) { if (s.Layout.LabelFont == "Segoe UI Variable Text") s.Layout.LabelFont = "iOS (San Francisco)"; s.Layout.LabelFontMigrated = true; }
        // Once (2.3): open full screen at sign-in, like a desktop replacement. Turning it off later sticks.
        s.Startup ??= new StartupSettings();
        if (!s.Startup.ShowAtLoginMigrated) { s.Startup.ShowAtLogin = true; s.Startup.ShowAtLoginMigrated = true; }
        s.Profiles = s.Profiles.Where(p => p is not null).Take(32).ToList();
        foreach (var p in s.Profiles)
        {
            p.Name = string.IsNullOrWhiteSpace(p.Name) ? "Profile" : p.Name.Trim()[..Math.Min(p.Name.Trim().Length, 60)];
            p.Layout = SanitizeLayout(p.Layout);
            MigrateGridV39(p.Layout);
            p.Layout.SquircleMigrated = true; p.Layout.NativeMigrated = true; p.Layout.LabelFontMigrated = true; p.Layout.HoverDotsMigrated = true; p.Layout.TileGlowMigrated = true; p.Layout.GlassTintMigrated = true; // a saved profile keeps its own look
        }

        var w = s.Wallpaper;
        MigrateLooks(s);
        w.SlideshowIntervalSeconds = C(w.SlideshowIntervalSeconds, 5, 3600);
        w.SolidColor = Color(w.SolidColor, "#FF101522");
        w.GradientStart = Color(w.GradientStart, "#FF1B2A6B");
        w.GradientEnd = Color(w.GradientEnd, "#FF6B2A5E");
        w.GradientAngle = C(w.GradientAngle, 0, 360, 135);
        w.Blur = C(w.Blur, 0, 100, 40);
        w.Opacity = C(w.Opacity, 0, 1, 1);
        w.Brightness = C(w.Brightness, 0.2, 1.5, 0.85);
        w.Contrast = C(w.Contrast, 0.5, 1.5, 1);
        w.Saturation = C(w.Saturation, 0, 2, 1.15);
        w.Scaling = E(w.Scaling, WallpaperScaling.Fill);
        w.Anchor = E(w.Anchor, WallpaperAnchor.Center);
        w.AnimationSpeed = C(w.AnimationSpeed, 0.1, 4, 1);
        w.ImagePath = CleanPath(w.ImagePath); w.VideoPath = CleanPath(w.VideoPath); w.SlideshowFolder = CleanPath(w.SlideshowFolder);

        var a = s.Animations;
        a.Speed = C(a.Speed, 0.25, 3, 1);
        a.Intensity = C(a.Intensity, 0, 2, 1);

        var ge = s.Gestures;
        ge.LongPressMs = C(ge.LongPressMs, 200, 1500);
        ge.DragThreshold = C(ge.DragThreshold, 4, 40, 12);
        ge.TouchpadSensitivity = C(ge.TouchpadSensitivity, 0.3, 3, 1);
        if (!ge.VerticalMigrated)
        {
            // Someone who had turned off "swipe down to search" / "swipe up to close" keeps that direction quiet.
            if (!ge.SwipeDownForSearch) ge.DownAction = VerticalAction.Nothing;
            if (!ge.SwipeUpToDismiss) ge.UpAction = VerticalAction.Nothing;
            ge.VerticalMigrated = true;
        }
        ge.EdgeFlipDelayMs = C(ge.EdgeFlipDelayMs, 150, 2000);
        ge.EdgeHandle = E(ge.EdgeHandle, EdgeHandle.Off);

        var k = s.Keyboard;
        k.HotkeyModifiers = C(k.HotkeyModifiers, 0, 15);
        k.HotkeyKey = C(k.HotkeyKey, 0, 0xFE);
        k.SwitcherHotkeyModifiers = C(k.SwitcherHotkeyModifiers, 0, 15);
        k.SwitcherHotkeyKey = C(k.SwitcherHotkeyKey, 0, 0xFE);
        k.CenterHotkeyModifiers = C(k.CenterHotkeyModifiers, 0, 15);
        k.CenterHotkeyKey = C(k.CenterHotkeyKey, 0, 0xFE);
        if (k.HotkeyModifiers == 0) k.HotkeyEnabled = false; // never grab a bare key

        var act = s.Activation;
        act.HotCorner = E(act.HotCorner, HotCorner.None);
        act.HotCornerDelayMs = C(act.HotCornerDelayMs, 0, 2000);

        s.Display.Target = E(s.Display.Target, DisplayTarget.Primary);
        s.Performance.BatterySaver = E(s.Performance.BatterySaver, BatterySaver.Auto);

        var ac = s.Accessibility;
        ac.TextScale = C(ac.TextScale, 0.75, 2.0, 1);
        ac.MinTouchTarget = C(ac.MinTouchTarget, 32, 96, 48);
        ac.HighContrast = E(ac.HighContrast, HighContrastMode.FollowSystem);

        var adv = s.Advanced;
        adv.UpdateRepository = (adv.UpdateRepository ?? "").Trim();
        if (adv.UpdateRepository.Length > 0 && !Regex.IsMatch(adv.UpdateRepository, "^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$"))
            adv.UpdateRepository = "";
        adv.LastSort = E(adv.LastSort, SortMode.Manual);
        adv.DeviceClass = E(adv.DeviceClass, DeviceClassSetting.Auto);

        s.Version = AppSettings.CurrentVersion;
        return s;
    }

    public static LayoutSettings SanitizeLayout(LayoutSettings? l)
    {
        l ??= new LayoutSettings();
        l.LandscapeRows = C(l.LandscapeRows, 1, 12);
        l.LandscapeColumns = C(l.LandscapeColumns, 1, 16);
        l.PortraitRows = C(l.PortraitRows, 1, 16);
        l.PortraitColumns = C(l.PortraitColumns, 1, 12);
        l.IconSize = C(l.IconSize, 40, 220, 96);
        l.HorizontalSpacing = C(l.HorizontalSpacing, 0, 200, 56);
        l.VerticalSpacing = C(l.VerticalSpacing, 0, 200, 40);
        l.MarginHorizontal = C(l.MarginHorizontal, 0, 600, 96);
        l.MarginVertical = C(l.MarginVertical, 0, 400, 32);
        l.GridAlignment = E(l.GridAlignment, GridAlignment.Center);
        l.PageIndicator = E(l.PageIndicator, IndicatorPosition.Bottom);
        l.SearchBar = E(l.SearchBar, BarPosition.Top);
        l.SearchBarWidth = C(l.SearchBarWidth, 240, 1400, 520);
        l.IconCornerRadius = C(l.IconCornerRadius, 0, 50, 22);
        l.IconStyle = E(l.IconStyle, IconStyle.Native);
        l.IconGlass = C(l.IconGlass, 0, 0.8, 0.45);
        l.LabelLines = Math.Clamp(l.LabelLines, 1, 3);
        l.SquircleFill = E(l.SquircleFill, SquircleFill.IconColor);
        l.SymbolScale = C(l.SymbolScale, 0.4, 0.9, 0.64);
        if (l.HomeSources is not null)
        {
            l.HomeSources = l.HomeSources.Where(x => HomeSource.All.Contains(x)).Distinct().ToList();
            if (l.HomeSources.Count == HomeSource.All.Length) l.HomeSources = null; // everything = no filter
        }
        l.IconColor = E(l.IconColor, IconColorMode.Original);
        // The old default (Windows' font) moves to the iOS look; a font someone picked stays.
        l.LabelFont = string.IsNullOrWhiteSpace(l.LabelFont) ? "iOS (San Francisco)" : l.LabelFont.Trim();
        l.LabelSize = C(l.LabelSize, 8, 32, 14);
        l.LabelColorMode = E(l.LabelColorMode, LabelColorMode.Auto);
        l.LabelColor = Color(l.LabelColor, "#FFFFFFFF");
        l.FolderColumns = C(l.FolderColumns, 2, 8);
        l.FolderRows = C(l.FolderRows, 1, 6);
        l.FolderColor = Color(l.FolderColor, "#FF2A2F3A");
        l.FolderOpacity = C(l.FolderOpacity, 0.1, 1, 0.55);
        l.FolderBlur = C(l.FolderBlur, 0, 60, 18);
        l.GlassOpacity = C(l.GlassOpacity, 0, 1, LayoutSettings.DefaultGlassTint);
        l.HoverGlow = E(l.HoverGlow, GlowMotion.Solid);
        l.HoverGlowAnimation = E(l.HoverGlowAnimation, AccentAnimation.Off);
        l.DockIconSize = C(l.DockIconSize, 36, 128, 64);
        l.DockMagnification = C(l.DockMagnification, 1, 2.5, 1.6);
        l.DockRecentCount = C(l.DockRecentCount, 1, 8);
        l.StackMaxFiles = C(l.StackMaxFiles, 10, 200);
        l.TaskStripHeight = C(l.TaskStripHeight, 40, 110, 58);
        l.TaskStripButtonWidth = C(l.TaskStripButtonWidth, 120, 420, 230);
        return l;
    }

    static string? CleanPath(string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return null;
        p = p.Trim();
        if (p.Length > 1024 || p.Any(char.IsControl)) return null;
        return p;
    }

    public static string FormatHotkey(int mods, int vk)
    {
        if (vk == 0) return "None";
        var parts = new List<string>();
        if ((mods & 2) != 0) parts.Add("Ctrl");
        if ((mods & 1) != 0) parts.Add("Alt");
        if ((mods & 4) != 0) parts.Add("Shift");
        if ((mods & 8) != 0) parts.Add("Win");
        parts.Add(VirtualKeyName(vk));
        return string.Join(" + ", parts);
    }

    static string VirtualKeyName(int vk) => vk switch
    {
        0x20 => "Space",
        0x0D => "Enter",
        0x09 => "Tab",
        0xC0 => "`",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F).ToString(CultureInfo.InvariantCulture),
        _ => "Key " + vk.ToString("X2", CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// 3.6: the built-in dark page mode is off by default (it was on, and darkened pages people didn't ask for). Setups
    /// from before are switched off once; turning it back on (the moon button) sticks.
    /// </summary>
    public static void MigrateDarkPages(BrowserSettings b)
    {
        if (b.DarkPagesOffMigrated) return;
        b.DarkPagesOffMigrated = true;
        b.DarkPages = false;
    }

    /// <summary>Arctolite Player's resume, gesture, subtitle, sound, picture and intro settings.</summary>
    static void SanitizePlayerExtras(PlayerSettings p)
    {
        if (!p.ResumeModeMigrated)
        {
            p.ResumeModeMigrated = true;
            if (!p.Resume) p.ResumeMode = PlayerResume.Never; // the old switch was off
        }
        p.ResumeMode = E(p.ResumeMode, PlayerResume.Always);
        p.Resume = p.ResumeMode != PlayerResume.Never;
        p.SubtitleSize = Math.Clamp(p.SubtitleSize, 50, 300);
        p.SubtitleColor = Color(p.SubtitleColor, "#FFFFFFFF");
        p.SubtitleBackground = Math.Clamp(p.SubtitleBackground, 0, 100);
        p.SubtitleMargin = Math.Clamp(p.SubtitleMargin, 0, 400);
        p.SubtitleEncoding = (p.SubtitleEncoding ?? "").Trim();
        if (p.SubtitleEncoding.Length > 40 || p.SubtitleEncoding.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))) p.SubtitleEncoding = "";
        p.OpenSubtitlesKey = (p.OpenSubtitlesKey ?? "").Trim();
        if (p.OpenSubtitlesKey.Length > 200) p.OpenSubtitlesKey = "";
        p.OpenSubtitlesUser = (p.OpenSubtitlesUser ?? "").Trim();
        p.OpenSubtitlesPassword ??= "";
        var langs = (p.SubtitleLanguages ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.ToLowerInvariant()).Where(l => l.Length is >= 2 and <= 7 && l.All(ch => char.IsAsciiLetter(ch) || ch == '-')).Distinct().Take(8).ToList();
        p.SubtitleLanguages = langs.Count == 0 ? "en" : string.Join(",", langs);
        p.EqualizerPreset = Math.Clamp(p.EqualizerPreset, -1, 17);
        p.EqualizerBands = (p.EqualizerBands ?? new()).Select(b => C(b, -20, 20, 0)).Take(10).ToList();
        while (p.EqualizerBands.Count < 10) p.EqualizerBands.Add(0);
        p.EqualizerPreamp = C(p.EqualizerPreamp, -20, 20, 0);
        p.VideoBrightness = C(p.VideoBrightness, 0, 2, 1);
        p.VideoContrast = C(p.VideoContrast, 0, 2, 1);
        p.VideoSaturation = C(p.VideoSaturation, 0, 3, 1);
        p.VideoHue = C(p.VideoHue, -180, 180, 0);
        p.VideoGamma = C(p.VideoGamma, 0.01, 10, 1);
        p.Deinterlace = E(p.Deinterlace, PlayerDeinterlace.Auto);
        p.Intros = (p.Intros ?? new()).Where(x => !string.IsNullOrWhiteSpace(x.Key) && x.Value is not null && x.Value.StartMs >= 0 && x.Value.EndMs > x.Value.StartMs && x.Value.EndMs - x.Value.StartMs <= 15 * 60_000)
            .OrderByDescending(x => x.Value.Used).GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).Take(300)
            .ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
    }
}
