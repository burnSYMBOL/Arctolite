using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Settings;
using Arctolite.UI;
using Arctolite.UI.Apps;

namespace Arctolite.Services;

/// <summary>One Arctolite app: its name, command-line switch ("Arctolite.exe --music"), Home category and icon symbol.</summary>
public sealed record ArctoliteAppInfo(string Key, string Name, string Category, string Blurb, Func<Geometry> Symbol)
{
    /// <summary>"Music" for key "music": its data folder (%LOCALAPPDATA%\Arctolite\Music) and icon.</summary>
    public string Pascal => Key == "ai" ? "AI" : char.ToUpperInvariant(Key[0]) + Key[1..];
    public string Arg => "--" + Key;
    /// <summary>
    /// The short name on tiles ("Player", "Voice Memos"): Home, the dock, folders, the App Library, search results and
    /// "Choose your apps". Window titles, About and the docs keep the full <see cref="Name"/>. (Up to 3.3 it was
    /// "A-Player"; <see cref="SearchAliases"/> still finds that.)
    /// </summary>
    public string ShortLabel => Name.StartsWith("Arctolite ", StringComparison.Ordinal) ? Name[10..] : Name;
    /// <summary>Other names search finds it by: "Arctolite Player" and the old "A-Player".</summary>
    public IEnumerable<string> SearchAliases => new[] { Name, OldLabel };
    /// <summary>The tile name up to 3.3 ("A-Player", "A-Memos").</summary>
    public string OldLabel => "A-" + (Key == "memos" ? "Memos" : ShortLabel);
    /// <summary>The app's own exe up to 2.5 (ArctoliteMusic.exe), replaced by Arctolite.exe --music in 3.0.</summary>
    public string ExeName => "Arctolite" + Pascal;
    /// <summary>The Home and dock shortcut's id (the browser keeps the id it had before the rename).</summary>
    public string ShortcutId => Key == "browser" ? "custom:glassbrowser" : "custom:arctolite" + Key;
    /// <summary>Taskbar and notification identity of the app's windows.</summary>
    public string AppUserModelId => "Arctolite." + Pascal;
}

/// <summary>
/// Every Arctolite app. All are built into Arctolite (each opens in-process with its switch, e.g. "Arctolite.exe
/// --music"); "Choose your apps" decides which appear on Home. Up to 2.5 each was also its own exe (ArctoliteMusic.exe)
/// sharing the same data folder, so notes, mail and so on carry over.
/// </summary>
public static class ArctoliteApps
{
    public static readonly IReadOnlyList<ArctoliteAppInfo> All = new ArctoliteAppInfo[]
    {
        new("files", "Arctolite Files", "Utilities", "Touch-friendly files: copy, move and paste, tabs and two panes", () => GlassAppIcon.Folder),
        new("player", "Arctolite Player", "Entertainment", "Plays every video and song, with big touch controls", () => GlassAppIcon.Play),
        new("photos", "Arctolite Photos", "Photo & Video", "Your photos like on an iPhone: pinch to zoom, swipe through", () => GlassAppIcon.Picture),
        new("browser", "Arctolite Browser", "Internet", "The web like Safari on an iPhone, with extensions", () => GlassAppIcon.Globe),
        new("music", "Arctolite Music", "Entertainment", "Your music library: albums, artists, playlists and lyrics", () => AppSymbols.Music),
        new("notes", "Arctolite Notes", "Productivity", "Notes and code with tabs, syntax colours and a minimap", () => AppSymbols.Notes),
        new("reader", "Arctolite Reader", "Books & Reference", "PDFs and ePub books, with bookmarks and night mode", () => AppSymbols.Reader),
        new("calendar", "Arctolite Calendar", "Productivity", "Your days, weeks and months, with Outlook and Google calendars", () => AppSymbols.Calendar),
        new("calculator", "Arctolite Calculator", "Utilities", "A big calculator: scientific, history and conversions", () => AppSymbols.Calculator),
        new("weather", "Arctolite Weather", "Weather", "Hourly and 10-day forecasts, radar and air quality", () => AppSymbols.Weather),
        new("camera", "Arctolite Camera", "Photo & Video", "Photos and videos from your webcam, with a QR scanner", () => AppSymbols.Camera),
        new("clock", "Arctolite Clock", "Utilities", "World clock, alarms, stopwatch and timers", () => AppSymbols.Clock),
        new("mail", "Arctolite Mail", "Productivity", "A simple inbox for Gmail, Outlook and any IMAP account", () => AppSymbols.Mail),
        new("news", "Arctolite News", "News", "Follow sites and feeds, import your subscriptions in one tap", () => AppSymbols.News),
        new("reminders", "Arctolite Reminders", "Productivity", "Lists, due dates and repeats, with Windows notifications", () => AppSymbols.Reminders),
        new("whiteboard", "Arctolite Whiteboard", "Productivity", "Sketch with a pen or your finger on an endless board", () => AppSymbols.Whiteboard),
        new("ai", "Arctolite AI", "Productivity", "A private AI on your PC, with optional web search and citations", () => AppSymbols.AI),
        new("maps", "Arctolite Maps", "Travel & Navigation", "Google Maps with big touch controls: search, directions and Street View", () => AppSymbols.Maps),
        new("messages", "Arctolite Messages", "Social", "Your phone's texts as chat bubbles, through Phone Link", () => AppSymbols.Messages),
        new("podcasts", "Arctolite Podcasts", "Entertainment", "Find, follow and play podcasts, with downloads and speeds", () => AppSymbols.Podcasts),
        new("translate", "Arctolite Translate", "Utilities", "Translate text and conversations offline, with speech", () => AppSymbols.Translate),
        new("memos", "Arctolite Voice Memos", "Utilities", "Record, trim and play back voice memos", () => AppSymbols.Memos),
        new("bible", "Arctolite Bible", "Books & Reference", "Read, search and highlight the Bible, with reading plans", () => AppSymbols.Bible),
        new("almanac", "Arctolite Almanac", "Weather", "Moon phases, eclipses, sunrise, seasons and the night sky", () => AppSymbols.Almanac),
        new("edges", "Arctolite Edges", "Utilities", "Edge swipes, gestures, a floating button, keyboard and dictation", () => AppSymbols.Edges),
    };

    public static ArctoliteAppInfo Get(string key) => All.First(a => a.Key == key);

    /// <summary>Home tiles that come with Arctolite Edges: Arctolite Center and the Assist on/off switch.</summary>
    public sealed record ExtraTile(string Key, string Id, string Label, string Arg, string Blurb);

    public const string CenterTileId = "custom:arctolitecenter";
    public const string AssistTileId = "custom:arctoliteassist";

    public static readonly IReadOnlyList<ExtraTile> Extras = new ExtraTile[]
    {
        new("center", CenterTileId, "Center", "--center", "Arctolite Center: brightness, sound, Wi-Fi, Bluetooth and media"),
        new("assist", AssistTileId, "Assist", "--assist", "Assist's settings: switch the floating button on or off and choose what's on each page of its menu"),
    };

    /// <summary>The Arctolite item (app or extra tile) behind a Home shortcut id, as (full name, tile label); null for other apps.</summary>
    public static (string Name, string Label)? Describe(string id)
    {
        if (FromShortcutId(id) is { } a) return (a.Name, a.ShortLabel);
        if (Extras.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)) is { } x) return ("Arctolite " + x.Label, x.Label);
        return null;
    }

    /// <summary>Search aliases for any Home shortcut id: "Arctolite Files" and the old "A-Files" (empty for other apps).</summary>
    public static IEnumerable<string> AliasesFor(string id) =>
        FromShortcutId(id) is { } a ? a.SearchAliases
        : Extras.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)) is { } x ? new[] { "Arctolite " + x.Label, "A-" + x.Label }
        : Enumerable.Empty<string>();
    public static ArctoliteAppInfo? FromShortcutId(string id) => All.FirstOrDefault(a => string.Equals(a.ShortcutId, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// How each app opens in this process (the argument is a file, folder, address or nothing). Files, Player, Photos
    /// and Browser are opened by the launcher itself (they share its settings); the rest open themselves here.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, Action<string?>> Openers = new Dictionary<string, Action<string?>>
    {
        ["music"] = Arctolite.UI.Apps.Music.MusicApp.Open,
        ["notes"] = Arctolite.UI.Apps.Notes.NotesApp.Open,
        ["reader"] = Arctolite.UI.Apps.Reader.ReaderApp.Open,
        ["calendar"] = Arctolite.UI.Apps.Calendar.CalendarApp.Open,
        ["calculator"] = Arctolite.UI.Apps.Calculator.CalculatorApp.Open,
        ["weather"] = Arctolite.UI.Apps.Weather.WeatherApp.Open,
        ["camera"] = Arctolite.UI.Apps.Camera.CameraApp.Open,
        ["clock"] = Arctolite.UI.Apps.Clock.ClockApp.Open,
        ["mail"] = Arctolite.UI.Apps.Mail.MailApp.Open,
        ["news"] = Arctolite.UI.Apps.News.NewsApp.Open,
        ["reminders"] = Arctolite.UI.Apps.Reminders.RemindersApp.Open,
        ["whiteboard"] = Arctolite.UI.Apps.Whiteboard.WhiteboardApp.Open,
        ["ai"] = Arctolite.UI.Apps.AI.AIApp.Open,
        ["maps"] = Arctolite.UI.Apps.Maps.MapsApp.Open,
        ["messages"] = Arctolite.UI.Apps.Messages.MessagesApp.Open,
        ["podcasts"] = Arctolite.UI.Apps.Podcasts.PodcastsApp.Open,
        ["translate"] = Arctolite.UI.Apps.Translate.TranslateApp.Open,
        ["memos"] = Arctolite.UI.Apps.Memos.MemosApp.Open,
        ["bible"] = Arctolite.UI.Apps.Bible.BibleApp.Open,
        ["almanac"] = Arctolite.UI.Apps.Almanac.AlmanacApp.Open,
        ["edges"] = Arctolite.UI.Apps.Edges.EdgesApp.Open,
    };
}

/// <summary>
/// Shared plumbing for the Arctolite apps: their data folder, settings files, icon and taskbar identity.
/// </summary>
public static class AppHost
{
    /// <summary>%LOCALAPPDATA%\Arctolite\Music (the same folder the separate app used up to 2.5); ArctoliteLaunchData\Apps\Music beside a portable exe.</summary>
    public static string DataDir(ArctoliteAppInfo app)
    {
        var dir = Path.Combine(Storage.AppsRoot, app.Pascal);
        try { Directory.CreateDirectory(dir); } catch { }
        return dir;
    }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Reads a JSON file from the app's data folder (a fresh object when it's missing or unreadable).</summary>
    public static T Load<T>(ArctoliteAppInfo app, string file = "settings.json") where T : new()
    {
        try
        {
            var path = Path.Combine(DataDir(app), file);
            if (File.Exists(path))
            {
                var v = JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? new T();
                Arctolite.UI.Apps.Looks.Migrate(v); // a saved Frosted or Gray (no longer offered) is "match Windows"
                AllAppLooks.Loaded(v, fresh: false);
                return v;
            }
        }
        catch (Exception ex) { Log.Warn($"{app.Name} {file}: " + ex.Message); }
        var fresh = new T();
        AllAppLooks.Loaded(fresh, fresh: true); // never opened: the look chosen for every app, if one was
        return fresh;
    }

    /// <summary>Writes a JSON file to the app's data folder safely (a temporary file, then a swap).</summary>
    public static void Save<T>(ArctoliteAppInfo app, T value, string file = "settings.json")
    {
        try
        {
            var path = Path.Combine(DataDir(app), file);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
            File.Move(tmp, path, true);
        }
        catch (Exception ex) { Log.Warn($"{app.Name} {file}: " + ex.Message); }
    }

    static readonly Dictionary<string, BitmapSource> Icons = new();

    /// <summary>The app's icon at 256 px (assets/apps; the old drawn glass icon only if the picture is missing).</summary>
    public static BitmapSource Icon(ArctoliteAppInfo app) => Icon(app, 256);

    /// <summary>The app's icon drawn for <paramref name="px"/> device pixels (see <see cref="AppIcons.Get"/>).</summary>
    public static BitmapSource Icon(ArctoliteAppInfo app, int px)
    {
        if (AppIcons.Get(app.Pascal, px) is { } drawn) return drawn;
        lock (Icons)
        {
            if (!Icons.TryGetValue(app.Key, out var icon)) Icons[app.Key] = icon = GlassAppIcon.Make(app.Symbol());
            return icon;
        }
    }

    /// <summary>
    /// The app's .ico (every size, 16–256 px) as a file in its data folder, for Home and dock shortcuts, Start menu
    /// shortcuts and taskbar pins. The file name carries <see cref="AppIcons.Version"/>, so a new icon is a new file.
    /// </summary>
    public static string? IconFile(ArctoliteAppInfo app)
    {
        lock (IconFiles) if (IconFiles.TryGetValue(app.Key, out var done)) return done;
        var made = AppIcons.WriteIco(app.Pascal, DataDir(app)) ?? WriteDrawnIconFile(app);
        if (made is not null) lock (IconFiles) IconFiles[app.Key] = made;
        return made;
    }

    static readonly Dictionary<string, string> IconFiles = new();

    /// <summary>Only when the embedded icon is missing: the drawn 256 px icon as a one-picture .ico.</summary>
    static string? WriteDrawnIconFile(ArctoliteAppInfo app)
    {
        var path = Path.Combine(DataDir(app), app.ExeName + ".ico");
        try
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(Icon(app)));
            using var png = new MemoryStream();
            enc.Save(png);
            var bytes = png.ToArray();
            using var ico = new MemoryStream();
            using (var w = new BinaryWriter(ico, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)1);
                w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32); w.Write(bytes.Length); w.Write(22);
                w.Write(bytes);
            }
            var data = ico.ToArray();
            if (File.Exists(path) && new FileInfo(path).Length == data.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(data)) return path;
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, data);
            File.Move(tmp, path, true);
            return path;
        }
        catch (Exception ex) { Log.Warn($"{app.Name} icon: " + ex.Message); return File.Exists(path) ? path : null; }
    }

    /// <summary>Gives a window the app's own taskbar button, icon and pin target.</summary>
    public static void ApplyIdentity(IntPtr hwnd, ArctoliteAppInfo app)
    {
        try
        {
            AppIdentity.ApplyToWindowRaw(hwnd, app.AppUserModelId, app.Name, $"\"{PinService.PinTarget}\" {app.Arg}", IconFile(app));
        }
        catch (Exception ex) { Log.Warn($"{app.Name} identity: " + ex.Message); }
    }
}
