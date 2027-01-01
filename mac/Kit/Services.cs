using System.Text.Json;
using System.Text.Json.Serialization;
using Arctolite.UI.Apps;

namespace Arctolite.Services
{
    public static class Brand { public const string Name = "Arctolite", Id = "Arctolite", ExeName = "Arctolite"; }

    /// <summary>Where everything is kept: ~/Library/Application Support/Arctolite, one folder per app beside the shared settings.</summary>
    public static class Storage
    {
        /// <summary>Set before anything else runs by the off-screen checks, so they never touch the real settings.</summary>
        public static string AppsRoot { get; set; } = Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is { Length: > 0 } h ? h : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arctolite");
        /// <summary>The user's own Pictures, Music… folder. With throw-away settings (ARCTOLITE_HOME) always "Test …" beside them, and off-screen (MacApp.Headless) one in the temporary folder: never the real one.</summary>
        public static string UserFolder(string name)
        {
            var h = Environment.GetEnvironmentVariable("ARCTOLITE_HOME"); if (h is not { Length: > 0 } && MacApp.Headless) h = Path.Combine(Path.GetTempPath(), "arctolite-checks-home", Environment.ProcessId.ToString());
            return h is { Length: > 0 } ? Directory.CreateDirectory(Path.Combine(h, "Test " + name)).FullName : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name);
        }
        public static string DataDir => AppsRoot;
        public static string LogDir => Path.Combine(AppsRoot, "Logs");
        public static string Version { get; } = typeof(Storage).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        public static string DisplayVersion => Version;
        /// <summary>The app bundle's Resources folder (beside the program when it isn't in a bundle).</summary>
        public static string Resources { get; } = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "..", "Resources")) ? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources")) : AppContext.BaseDirectory;
        /// <summary>Writes a file so that a crash never leaves half of it.</summary>
        public static void Put(string path, byte[] data) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); var t = path + ".new"; File.WriteAllBytes(t, data); File.Move(t, path, true); }
    }

    public static class Log
    {
        public static string File_ { get; set; } = "arctolite";
        public static bool Verbose { get; set; } = Environment.GetEnvironmentVariable("ARCTOLITE_LOG") == "1";
        static readonly Lock Gate = new();
        public static void Info(string m) { if (Verbose) Write("INFO", m); }
        public static void Note(string m) => Write("NOTE", m);
        public static void Warn(string m) => Write("WARN", m);
        public static void Error(string m, Exception? e = null) => Write("ERROR", e is null ? m : m + ": " + e);
        static void Write(string kind, string m)
        {
            lock (Gate) try { Directory.CreateDirectory(Storage.LogDir); var p = Path.Combine(Storage.LogDir, File_ + ".log"); if (File.Exists(p) && new FileInfo(p).Length > 1_000_000) File.Move(p, p + ".old", true); File.AppendAllText(p, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {kind} {m}{Environment.NewLine}"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>One of the apps. Key is also its data folder's name.</summary>
    public sealed record ArctoliteAppInfo(string Key, string Name, string Category, string Blurb)
    {
        public string Pascal => Key == "ai" ? "AI" : char.ToUpperInvariant(Key[0]) + Key[1..];
        public string ShortLabel => Name.Replace("Arctolite ", "");
        public string BundleId => "com.burnsymbol.arctolite." + Key;
    }

    public static class ArctoliteApps
    {
        public static readonly IReadOnlyList<ArctoliteAppInfo> All =
        [
            new("ai", "Arctolite AI", "productivity", "A private AI that runs on your Mac."),
            new("player", "Arctolite Player", "video", "Plays every video and music file."),
            new("photos", "Arctolite Photos", "photography", "Your photo library and viewer."),
            new("music", "Arctolite Music", "music", "Your own music, beautifully laid out."),
            new("news", "Arctolite News", "news", "Follow sites and feeds."),
            new("bible", "Arctolite Bible", "books", "Read, search and highlight the Bible."),
            new("almanac", "Arctolite Almanac", "reference", "The Moon, the Sun, eclipses and the planets."),
            new("files", "Arctolite Files", "utilities", "Files with tabs, columns, colour tags and two panes."),
            new("browser", "Arctolite Browser", "utilities", "The web, calm and private, with an ad blocker and tab groups."),
            new("notes", "Arctolite Notes", "productivity", "Notes and code with tabs, syntax colours and a minimap."),
            new("reader", "Arctolite Reader", "books", "PDFs and ePub books, with bookmarks and night mode."),
            new("calendar", "Arctolite Calendar", "productivity", "Your days, weeks and months, with subscribed calendars."),
            new("calculator", "Arctolite Calculator", "utilities", "Scientific keys, history and conversions."),
            new("weather", "Arctolite Weather", "weather", "Hourly and 10-day forecasts, radar and air quality."),
            new("camera", "Arctolite Camera", "photography", "Photos and videos from your camera, with a QR scanner."),
            new("clock", "Arctolite Clock", "utilities", "World clock, alarms, stopwatch and timers."),
            new("mail", "Arctolite Mail", "productivity", "A simple inbox for Gmail, Outlook and any IMAP account."),
            new("reminders", "Arctolite Reminders", "productivity", "Lists, due dates and repeats, with notifications."),
            new("whiteboard", "Arctolite Whiteboard", "productivity", "Sketch on an endless board."),
            new("maps", "Arctolite Maps", "travel", "Google Maps with big controls: search, directions and Street View."),
            new("podcasts", "Arctolite Podcasts", "entertainment", "Find, follow and play podcasts, with downloads and speeds."),
            new("translate", "Arctolite Translate", "utilities", "Translate text and conversations offline, with speech."),
            new("memos", "Arctolite Voice Memos", "utilities", "Record, trim and play back voice memos."),
        ];
        public static ArctoliteAppInfo Get(string key) => All.First(a => a.Key == key);
        /// <summary>For the off-screen checks: which apps are "installed", and what would have been opened.</summary>
        public static Func<string, bool>? InstalledStandIn { get; set; }
        public static Action<string, string?>? OpenStandIn { get; set; }
        /// <summary>Another Arctolite app is on this Mac.</summary>
        public static bool Installed(string key) => InstalledStandIn?.Invoke(key) ?? !Mac.Quiet && Mac.Pool(() => { Mac.Load("AppKit"); return Mac.Send(Mac.Send(Mac.C("NSWorkspace"), Mac.S("sharedWorkspace")), Mac.S("URLForApplicationWithBundleIdentifier:"), Mac.Str(Get(key).BundleId)) != 0; });
        /// <summary>Opens another Arctolite app if it's installed (its bundle id), optionally with a file or an address of its own.</summary>
        public static void Open(string key, string? file = null) { if (OpenStandIn is { } see) { see(key, file); return; } if (Mac.Quiet) return; var i = new System.Diagnostics.ProcessStartInfo("/usr/bin/open") { UseShellExecute = false }; i.ArgumentList.Add("-b"); i.ArgumentList.Add(Get(key).BundleId); if (file != null) { i.ArgumentList.Add("--"); i.ArgumentList.Add(file); } System.Diagnostics.Process.Start(i)?.Dispose(); }
    }

    public static class AppHost
    {
        public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, Converters = { new JsonStringEnumConverter() } };
        public static string DataDir(ArctoliteAppInfo app) { var d = Path.Combine(Storage.AppsRoot, app.Pascal); Directory.CreateDirectory(d); return d; }
        public static T Load<T>(ArctoliteAppInfo app, string file = "settings.json") where T : new()
        {
            var p = Path.Combine(DataDir(app), file);
            try { if (File.Exists(p)) return JsonSerializer.Deserialize<T>(File.ReadAllText(p), Json) ?? new T(); }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException) { Log.Warn($"{app.Key}/{file}: {e.Message}"); try { File.Copy(p, p + ".broken", true); } catch (IOException) { } }
            return new T();
        }
        /// <summary>Something couldn't be saved (raised on whatever thread it happened on, at most once a minute): the window says so.</summary>
        public static event Action<string>? SaveFailed; static long _told = long.MinValue / 2;
        static void Tell(Exception e) { long now = Environment.TickCount64; if (now - Interlocked.Read(ref _told) < 60_000) return; Interlocked.Exchange(ref _told, now); SaveFailed?.Invoke(e is UnauthorizedAccessException ? "Your last change couldn't be saved: macOS doesn't allow writing to the app's folder." : e.HResult == unchecked((int)0x80070070) || e.Message.Contains("No space", StringComparison.OrdinalIgnoreCase) ? "Your last change couldn't be saved: the disk is full." : "Your last change couldn't be saved."); }
        internal static void ForgetTold() => _told = long.MinValue / 2;
        public static void Save<T>(ArctoliteAppInfo app, T value, string file = "settings.json")
        {
            try { Storage.Put(Path.Combine(DataDir(app), file), JsonSerializer.SerializeToUtf8Bytes(value, Json)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"{app.Key}/{file}: {e.Message}"); Tell(e); }
        }
    }

    /// <summary>Runs an action once things have been quiet for a moment.</summary>
    public sealed class Debouncer
    {
        readonly DispatcherTimer _timer; Action? _action;
        public Debouncer(TimeSpan delay) { _timer = new DispatcherTimer { Interval = delay }; _timer.Tick += (_, _) => Flush(); }
        public void Run(Action a) { _action = a; _timer.Stop(); _timer.Start(); }
        public void Flush() { if (_action is null) return; _timer.Stop(); var a = _action; _action = null; a(); }
        public void Cancel() { _timer.Stop(); _action = null; }
    }

    /// <summary>What all the apps share: the accent, the glow and motion (settings.json beside the apps' folders).</summary>
    public sealed class SharedSettings
    {
        /// <summary>"black" (Arctolite's default), "blue" (Arctolite blue), "mac" (the Mac's own accent) or "#RRGGBB".</summary>
        public string Accent { get; set; } = "black";
        public bool Glow { get; set; } = true;
        public Arctolite.Core.Settings.AccentGlowColors GlowColors { get; set; } = Arctolite.Core.Settings.AccentGlowColors.Island;
        public bool Motion { get; set; } = true;
        public double TextScale { get; set; } = 1;
        public static SharedSettings Now { get; private set; } = new();
        static string At => Path.Combine(Storage.AppsRoot, "settings.json");
        public static void Load() { try { if (File.Exists(At)) Now = JsonSerializer.Deserialize<SharedSettings>(File.ReadAllText(At), AppHost.Json) ?? new(); } catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { Log.Warn("Shared settings: " + e.Message); } }
        public static void Save() { try { Storage.Put(At, JsonSerializer.SerializeToUtf8Bytes(Now, AppHost.Json)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Shared settings: " + e.Message); } }
    }

    /// <summary>File and folder windows (macOS' own).</summary>
    public static class Pick
    {
        /// <summary>For the off-screen checks: answers instead of a window.</summary>
        public static Func<string, string?>? Answer { get; set; }
        static Avalonia.Platform.Storage.FilePickerFileType[]? Types(string name, string[] ext) => ext.Length == 0 ? null : [new(name) { Patterns = ext.Select(e => "*." + e.TrimStart('.', '*')).ToArray() }];
        public static async Task<IReadOnlyList<string>> Files(Window w, string title, string kind = "Files", bool many = true, params string[] ext)
        {
            if (Answer != null) return Answer(title) is { } a ? [a] : [];
            var r = await w.StorageProvider.OpenFilePickerAsync(new() { Title = title, AllowMultiple = many, FileTypeFilter = Types(kind, ext) });
            return r.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().ToList();
        }
        public static async Task<string?> Folder(Window w, string title)
        {
            if (Answer != null) return Answer(title);
            var r = await w.StorageProvider.OpenFolderPickerAsync(new() { Title = title }); return r.Count == 0 ? null : Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(r[0]);
        }
        public static async Task<string?> Save(Window w, string title, string name, params string[] ext)
        {
            if (Answer != null) return Answer(title);
            var r = await w.StorageProvider.SaveFilePickerAsync(new() { Title = title, SuggestedFileName = name, DefaultExtension = ext.FirstOrDefault()?.TrimStart('.'), FileTypeChoices = Types("File", ext), ShowOverwritePrompt = true });
            return r is null ? null : Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(r);
        }
    }
}

namespace Arctolite.UI.Apps.Calendar
{
    /// <summary>One settings file of an app, read once and written whole.</summary>
    public sealed class SharedFile<T> where T : class, new()
    {
        readonly Arctolite.Services.ArctoliteAppInfo _app; readonly string _file; readonly Action<T>? _fix; T? _value; DateTime _stamp;
        public SharedFile(Arctolite.Services.ArctoliteAppInfo app, string file, Action<T>? fix = null) { _app = app; _file = file; _fix = fix; }
        string At => Path.Combine(Arctolite.Services.AppHost.DataDir(_app), _file);
        DateTime Disk() { try { return File.GetLastWriteTimeUtc(At); } catch (IOException) { return default; } }
        T Read() { _stamp = Disk(); var v = Arctolite.Services.AppHost.Load<T>(_app, _file); _fix?.Invoke(v); return v; }
        public T Value => _value ??= Read();
        public bool Stale => _value is not null && Disk() != _stamp;
        public bool Refresh() { if (!Stale) return false; _value = Read(); return true; }
        public void Save() { Arctolite.Services.AppHost.Save(_app, Value, _file); _stamp = Disk(); }
    }
}
