using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Models;
using Arctolite.Platform;

namespace Arctolite.Services;

/// <summary>
/// Extracts high-resolution app icons via the shell, caches them as PNGs on disk and as frozen bitmaps in memory.
/// Icons load asynchronously: callers get a cached bitmap immediately when available, otherwise a monogram placeholder
/// and an <see cref="IconReady"/> notification when the real icon arrives.
/// </summary>
public sealed class IconService
{
    public const int IconPixels = 256;

    readonly StaWorker _sta;
    readonly DataService _data;
    readonly Dictionary<string, ImageSource> _memory = new();
    readonly HashSet<string> _pending = new();

    /// <summary>Raised on the UI thread with the app id whose icon became available.</summary>
    public event Action<string>? IconReady;

    public IconService(StaWorker sta, DataService data)
    {
        _sta = sta;
        _data = data;
    }

    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..24];

    string CacheKey(AppEntry e)
    {
        var custom = _data.User.Find(e.Id)?.CustomIconPath;
        if (custom is not null) return "custom|" + custom;
        long stamp = 0;
        try
        {
            var f = e.IconSource ?? e.ExecutablePath ?? (e.Kind is EntryKind.Executable or EntryKind.File or EntryKind.Script ? e.Target : null);
            if (f is not null && File.Exists(f)) stamp = File.GetLastWriteTimeUtc(f).Ticks;
        }
        catch { }
        // Arctolite's own apps: the icon version is part of the key, so new icons replace the cached old ones.
        var own = ArctoliteApps.FromShortcutId(e.Id) is not null ? $"|arcicon{UI.AppIcons.Version}" : "";
        return $"{e.Id}|{e.Target}|{e.IconSource}|{stamp}{own}";
    }

    /// <summary>The app is one of Arctolite's own and shows the icon drawn for it (no custom icon picked).</summary>
    public bool ShowsOwnIcon(string? appId) => appId is not null && ArctoliteApps.FromShortcutId(appId) is not null && _data.User.Find(appId)?.CustomIconPath is null;

    /// <summary>
    /// The app has its own icon set to "Keep as is (no shape)": it's shown exactly as drawn, transparency and all —
    /// no squircle, plate, accent stripping or rounded clip, whatever the icon style.
    /// </summary>
    public bool ShowsAsIs(string? appId) => appId is not null && _data.User.Find(appId) is { CustomIconPath: not null, CustomIconAsIs: true } o && File.Exists(o.CustomIconPath);

    /// <summary>Returns the icon if cached (memory or disk), otherwise a placeholder, and queues extraction.</summary>
    public ImageSource Get(AppEntry e, string displayName) => Get(e, displayName, 0);

    /// <summary>
    /// 3.18: the icon decoded at <paramref name="pixels"/> (from <see cref="Core.Icons.IconDiskCache.Pixels"/>; 0 = the
    /// full 256 px). Home asks for its tile size, so it keeps a ~100 px bitmap per app instead of a 256 px one; the sized
    /// PNG is cached on disk beside the full one. Same look: never smaller than shown (headroom for press/drag).
    /// </summary>
    public ImageSource Get(AppEntry e, string displayName, int pixels)
    {
        if (LiveIcon(e) is { } live) return live;
        if (ShowsAsIs(e.Id)) return GetAsIs(e, displayName);
        // An Arctolite app's own icon is already a finished flat tile: shown as drawn, never re-shaped.
        bool ownIcon = ArctoliteApps.FromShortcutId(e.Id) is not null && _data.User.Find(e.Id)?.CustomIconPath is null;
        bool squircle = Squircles && !ownIcon;
        // Other shapes: Store icons lose the Windows accent-colour plate (Settings › Icons), unless turned off.
        bool strip = !squircle && !ownIcon && _data.Settings.Layout.RemoveAccentPlates && (e.IsPackaged || e.Kind == Core.Models.EntryKind.ShellApp && e.Target.Contains('!'));
        var accent = squircle || strip ? CurrentAccent() : null;
        var shades = strip ? Shades() : null;
        // The accent is part of the key: icons drawn on the old accent plate are redone when it changes.
        var lay = _data.Settings.Layout;
        double glass = Math.Round(lay.IconGlass, 2), symbol = Math.Round(lay.SymbolScale, 2);
        bool clear = lay.SquircleFill == Core.Settings.SquircleFill.ClearGlass;
        bool sharp = lay.SharpIcons;
        bool flat = UI.Theme.Flat;
        // The package folder is part of the key: an updated Store app (new folder) gets its new logo.
        var key = CacheKey(e) + (sharp ? "|sharp3|" + e.InstallPath : "") + (squircle ? $"|squircle4|{accent}|{glass:0.00}|{symbol:0.00}|{(clear ? "clear" : "tint")}{(flat ? "|flat" : "")}" : strip ? $"|noplate2|{accent}" : "");
        var file = Path.Combine(Storage.IconCacheDir, Core.Icons.IconDiskCache.FullName(key));
        if (pixels > 0 && pixels < IconPixels && SizedFromCache(key, file, pixels) is { } sized) return sized;
        if (_memory.TryGetValue(key, out var img)) return img;

        if (File.Exists(file))
        {
            var bmp = LoadPng(file);
            if (bmp is not null) { _memory[key] = bmp; Used(file); return bmp; }
        }

        if (_pending.Add(key))
        {
            var entry = e.Clone();
            var custom = _data.User.Find(e.Id)?.CustomIconPath;
            bool styleFailed = false;
            _ = _sta.Run(() =>
            {
                var raw = Extract(entry, custom, displayName, sharp, out bool fromPackage);
                // Store apps whose package folder isn't known yet (before the first scan): shown, not saved.
                if (sharp && entry.IsPackaged && entry.InstallPath is null) styleFailed = true;
                // Small icons (and Store logos with lots of empty room around them) are trimmed and enlarged.
                if (raw is not null && sharp && custom is null && !ownIcon)
                {
                    try { raw = IconUpscaler.Sharpen(raw, sharpen: !fromPackage); } catch (Exception ex) { Log.Info("Icon sharpen: " + ex.Message); }
                }
                if (raw is null) return raw;
                if (strip && shades is { Count: > 0 })
                {
                    try { return IconStyler.StripAccentPlate(raw, shades); }
                    catch (Exception ex) { Log.Warn("Icon plate: " + ex.Message); styleFailed = true; return raw; }
                }
                if (!squircle) return raw;
                try { return IconStyler.Squircle(raw, accent, glass, symbol, clear, flat); }
                catch (Exception ex) { Log.Warn("Squircle icon: " + ex.Message); styleFailed = true; return raw; }
            }).ContinueWith(t =>
            {
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    _pending.Remove(key);
                    if (t.Status == TaskStatus.RanToCompletion && t.Result is null)
                    {
                        // No real icon: keep the letter icon for this session only (retried on next start, never written to disk).
                        _memory[key] = Monogram(displayName);
                        IconReady?.Invoke(e.Id);
                    }
                    else if (t.Status == TaskStatus.RanToCompletion && t.Result is { } src)
                    {
                        _memory[key] = src;
                        if (!styleFailed) { Used(file); _ = Task.Run(() => SavePng(src, file)); } // a failed squircle is retried next start
                        IconReady?.Invoke(e.Id);
                    }
                });
            });
        }
        return Monogram(displayName);
    }

    // ───────── 3.18: sized cache, prefetch and LRU cleanup ─────────

    static string SizedKey(string key, int pixels) => key + "|" + pixels + "px";
    static int Dpi => (int)Math.Round(UI.ImageDecode.SystemScale * 96);

    /// <summary>
    /// The sized icon from memory, its own PNG, or decoded small from the full PNG (then saved sized, in the
    /// background). Null when there's no full icon on disk yet (the normal path extracts it).
    /// </summary>
    ImageSource? SizedFromCache(string key, string fullFile, int pixels)
    {
        var sk = SizedKey(key, pixels);
        if (_memory.TryGetValue(sk, out var hit)) return hit;
        var sizedFile = Path.Combine(Storage.IconCacheDir, Core.Icons.IconDiskCache.SizedName(key, pixels, Dpi));
        if (File.Exists(sizedFile) && LoadPng(sizedFile) is { } small && small.PixelWidth == pixels)
        {
            _memory[sk] = small;
            Used(sizedFile);
            return small;
        }
        if (!File.Exists(fullFile) || LoadPng(fullFile, pixels) is not { } made) return null;
        _memory[sk] = made;
        Used(fullFile);
        Used(sizedFile);
        _ = Task.Run(() => SavePng(made, sizedFile));
        return made;
    }

    /// <summary>
    /// Decodes the cached icons of <paramref name="apps"/> at <paramref name="pixels"/> on a worker thread, so swiping
    /// to another Home page later finds them in memory (no decoding on the UI thread). Icons that aren't cached yet are
    /// left to the normal extraction. Raises <see cref="IconReady"/> for each one loaded. Call on the UI thread.
    /// </summary>
    public void Prefetch(IEnumerable<AppEntry> apps, int pixels)
    {
        if (pixels <= 0 || pixels >= IconPixels) return;
        var jobs = new List<(string Id, string Key, string Full, string Sized)>();
        try
        {
            foreach (var e in apps)
            {
                if (LiveIcon(e) is not null || ShowsAsIs(e.Id)) continue;
                var key = StyledKey(e);
                if (key is null || _memory.ContainsKey(SizedKey(key, pixels))) continue;
                jobs.Add((e.Id, key, Path.Combine(Storage.IconCacheDir, Core.Icons.IconDiskCache.FullName(key)),
                    Path.Combine(Storage.IconCacheDir, Core.Icons.IconDiskCache.SizedName(key, pixels, Dpi))));
            }
        }
        catch (Exception ex) { Log.Info("Icon prefetch: " + ex.Message); return; }
        if (jobs.Count == 0) return;
        var dispatcher = Application.Current?.Dispatcher;
        _ = Task.Run(() =>
        {
            foreach (var j in jobs)
            {
                BitmapSource? bmp = null;
                bool save = false;
                if (File.Exists(j.Sized)) { bmp = LoadPng(j.Sized); if (bmp is not null && bmp.PixelWidth != pixels) bmp = null; }
                if (bmp is null && File.Exists(j.Full)) { bmp = LoadPng(j.Full, pixels); save = bmp is not null; }
                if (bmp is null) continue;
                Used(j.Full); Used(j.Sized);
                if (save) SavePng(bmp, j.Sized);
                var done = bmp;
                dispatcher?.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
                {
                    var sk = SizedKey(j.Key, pixels);
                    if (_memory.ContainsKey(sk)) return;
                    _memory[sk] = done;
                    IconReady?.Invoke(j.Id);
                });
            }
        });
    }

    /// <summary>Lets go of sized icons of other sizes (the tile size changed): only the current size stays in memory.</summary>
    public void KeepOnlySize(int pixels)
    {
        var suffix = "|" + pixels + "px";
        foreach (var k in _memory.Keys.Where(k => k.EndsWith("px", StringComparison.Ordinal) && !k.EndsWith(suffix, StringComparison.Ordinal)
                                                   && System.Text.RegularExpressions.Regex.IsMatch(k, @"\|\d+px$")).ToList())
            _memory.Remove(k);
    }

    /// <summary>The same key <see cref="Get(AppEntry, string, int)"/> builds (style included), or null.</summary>
    string? StyledKey(AppEntry e)
    {
        bool ownIcon = ArctoliteApps.FromShortcutId(e.Id) is not null && _data.User.Find(e.Id)?.CustomIconPath is null;
        bool squircle = Squircles && !ownIcon;
        bool strip = !squircle && !ownIcon && _data.Settings.Layout.RemoveAccentPlates && (e.IsPackaged || e.Kind == Core.Models.EntryKind.ShellApp && e.Target.Contains('!'));
        var accent = squircle || strip ? CurrentAccent() : null;
        var lay = _data.Settings.Layout;
        double glass = Math.Round(lay.IconGlass, 2), symbol = Math.Round(lay.SymbolScale, 2);
        bool clear = lay.SquircleFill == Core.Settings.SquircleFill.ClearGlass;
        bool sharp = lay.SharpIcons;
        bool flat = UI.Theme.Flat;
        return CacheKey(e) + (sharp ? "|sharp3|" + e.InstallPath : "") + (squircle ? $"|squircle4|{accent}|{glass:0.00}|{symbol:0.00}|{(clear ? "clear" : "tint")}{(flat ? "|flat" : "")}" : strip ? $"|noplate2|{accent}" : "");
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> UsedFiles = new(StringComparer.OrdinalIgnoreCase);
    static int _cleanupScheduled;

    /// <summary>Notes a cache file as used this session (never evicted; touched for LRU at cleanup).</summary>
    static void Used(string file)
    {
        UsedFiles[Path.GetFileName(file)] = 0;
        if (Interlocked.Exchange(ref _cleanupScheduled, 1) == 0)
            _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromMinutes(3)).ConfigureAwait(false); CleanupCache(); });
    }

    /// <summary>
    /// Keeps the icon cache under its budget (<see cref="Core.Icons.IconDiskCache"/>): files used this session get a
    /// fresh time (the LRU order), then the least recently used others go. Worker thread.
    /// </summary>
    static void CleanupCache()
    {
        try
        {
            var dir = new DirectoryInfo(Storage.IconCacheDir);
            if (!dir.Exists) return;
            var now = DateTime.UtcNow;
            var files = dir.GetFiles("*.png");
            var used = new HashSet<string>(UsedFiles.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var f in files)
                if (used.Contains(f.Name) && now - f.LastWriteTimeUtc > TimeSpan.FromDays(1))
                    try { f.LastWriteTimeUtc = now; } catch (Exception) { }
            var gone = Core.Icons.IconDiskCache.Evict(files.Select(f => new Core.Icons.IconDiskCache.Entry(f.Name, f.Length, f.LastWriteTimeUtc)), used);
            foreach (var name in gone)
                try { File.Delete(Path.Combine(dir.FullName, name)); } catch (Exception) { }
            if (gone.Count > 0) Log.Info($"Icon cache: {gone.Count} unused icons removed (kept under {Core.Icons.IconDiskCache.MaxBytes / (1024 * 1024)} MB)");
        }
        catch (Exception ex) { Log.Info("Icon cache cleanup: " + ex.Message); }
    }

    static readonly string CalendarId = ArctoliteApps.Get("calendar").ShortcutId;
    bool _clock;

    /// <summary>
    /// The Calendar app's live icon with today's date (3.11), drawn here instead of a picture: in Arctolite's own style
    /// when it shows its own icon, in iOS's look when the iOS look put its Calendar icon there (drawn, or downloaded by
    /// 3.10). A picture the person chose stays. Null for every other app.
    /// </summary>
    ImageSource? LiveIcon(AppEntry e)
    {
        if (!string.Equals(e.Id, CalendarId, StringComparison.OrdinalIgnoreCase)) return null;
        var custom = _data.User.Find(e.Id)?.CustomIconPath;
        bool ios;
        if (custom is null) ios = false;
        else if (WebIconService.CreditFor(e.Id) is { } c && string.Equals(c.File, custom, StringComparison.OrdinalIgnoreCase)
                 && (c.Auto || c.Site == Core.Icons.IconSite.Arctolite || c.IconName == "Calendar" && c.Developer == "Apple")) ios = true;
        else return null;
        if (!_clock)
        {
            _clock = true;
            UI.CalendarIconClock.DayChanged += () => IconReady?.Invoke(CalendarId);
            UI.CalendarIconClock.Start();
        }
        try { return UI.DrawnIcons.CalendarToday(ios); }
        catch (Exception ex) { Log.Warn("Calendar icon: " + ex.Message); return null; }
    }

    /// <summary>A custom icon shown exactly as drawn (straight from the imported PNG, which keeps its alpha).</summary>
    ImageSource GetAsIs(AppEntry e, string displayName)
    {
        var path = _data.User.Find(e.Id)!.CustomIconPath!;
        var key = "custom|" + path + "|asis";
        if (_memory.TryGetValue(key, out var img)) return img;
        var bmp = LoadCustom(path);
        if (bmp is null) return Monogram(displayName);
        _memory[key] = bmp;
        return bmp;
    }

    public void Invalidate(string appId)
    {
        foreach (var k in _memory.Keys.Where(k => k.StartsWith(appId + "|", StringComparison.OrdinalIgnoreCase) || k.StartsWith("custom|")).ToList())
            _memory.Remove(k);
    }

    public void ClearCache()
    {
        _memory.Clear();
        try { foreach (var f in Directory.GetFiles(Storage.IconCacheDir, "*.png")) File.Delete(f); } catch { }
    }

    public long CacheBytes()
    {
        try { return new DirectoryInfo(Storage.IconCacheDir).GetFiles("*.png").Sum(f => f.Length); } catch { return 0; }
    }

    /// <summary>Runs on the STA worker.</summary>
    static BitmapSource? Extract(AppEntry e, string? customIcon, string displayName, bool sharp, out bool fromPackage)
    {
        fromPackage = false;
        if (customIcon is not null && File.Exists(customIcon)) return LoadCustom(customIcon);
        // Store apps: their own big logo (crisp, and without Windows' accent-colour square), unless it's a white glyph
        // that would vanish on a light background.
        bool light = !UI.Theme.IsDark;
        if (sharp && e.Kind == EntryKind.ShellApp && e.InstallPath is { } dir && IconUpscaler.PackageLogo(dir, e.Target, light) is { } logo
            && LoadAny(logo) is { } big && !(light && IconUpscaler.MostlyWhite(big)))
        {
            fromPackage = true;
            return big;
        }

        // An Arctolite app's shortcut: its icon straight from this build (IconGen's own 256 px drawing).
        if (ArctoliteApps.FromShortcutId(e.Id) is { } arc && UI.AppIcons.Get(arc.Pascal, IconPixels) is { } own) return own;

        BitmapSource? img = null;
        if (e.IconSource is { } src)
        {
            var path = src.Split(',')[0].Trim('"');
            // A picture picked in the shortcut editor (copied into CustomIcons) keeps its transparency and isn't cropped.
            if (File.Exists(path)) img = path.StartsWith(Storage.CustomIconDir, StringComparison.OrdinalIgnoreCase) ? LoadCustom(path) : LoadAny(path);
        }
        if (img is null)
        {
            img = e.Kind switch
            {
                EntryKind.ShellApp => Shell.GetImage("shell:AppsFolder\\" + e.Target, IconPixels),
                EntryKind.Executable or EntryKind.File or EntryKind.Folder or EntryKind.Script or EntryKind.NetworkLocation
                    => SafeShellImage(e.Target) ?? (e.ExecutablePath is { } x ? SafeShellImage(x) : null),
                EntryKind.RemoteDesktop => SafeShellImage(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\mstsc.exe")),
                EntryKind.ControlPanel => SafeShellImage(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\control.exe")),
                _ => e.ExecutablePath is { } p ? SafeShellImage(p) : null,
            };
        }
        return img; // null = try again next time; the monogram placeholder is shown meanwhile but never cached
    }

    static BitmapSource? SafeShellImage(string path)
    {
        try { return File.Exists(path) || Directory.Exists(path) || path.StartsWith(@"\\") ? Shell.GetImage(path, IconPixels) : null; }
        catch { return null; }
    }

    /// <summary>Images decode directly; .exe/.dll/.ico and anything else go through the shell.</summary>
    public static BitmapSource? LoadAny(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp" or ".tif" or ".tiff")
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.DecodePixelWidth = IconPixels;
                bi.UriSource = new Uri(path);
                bi.EndInit();
                bi.Freeze();
                return SquareCrop(bi);
            }
            catch { return null; }
        }
        return SafeShellImage(path);
    }

    static BitmapSource SquareCrop(BitmapSource b)
    {
        if (Math.Abs(b.PixelWidth - b.PixelHeight) <= 2) return b;
        int s = Math.Min(b.PixelWidth, b.PixelHeight);
        var c = new CroppedBitmap(b, new Int32Rect((b.PixelWidth - s) / 2, (b.PixelHeight - s) / 2, s, s));
        c.Freeze();
        return c;
    }

    static BitmapSource? LoadPng(string file, int pixels = 0)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            if (pixels > 0) bi.DecodePixelWidth = pixels; // 3.18: Home's tile size (square icons)
            bi.UriSource = new Uri(file);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { try { File.Delete(file); } catch { } return null; }
    }

    static void SavePng(BitmapSource src, string file)
    {
        try
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            var tmp = file + ".tmp";
            using (var fs = File.Create(tmp)) enc.Save(fs);
            File.Move(tmp, file, true);
        }
        catch (Exception ex) { Log.Warn("Icon cache write failed: " + ex.Message); }
    }

    /// <summary>
    /// A picture chosen as an app's icon, keeping its transparency and the whole drawing: .ico files give their
    /// largest frame, pictures that aren't square are centred on a transparent square (never cropped), and big
    /// pictures are scaled down to the icon size with high quality. Anything else (an .exe, .dll …) goes through the shell.
    /// </summary>
    public static BitmapSource? LoadCustom(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            BitmapSource? src = null;
            if (ext == ".ico")
            {
                using var fs = File.OpenRead(path);
                var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                src = dec.Frames.OrderByDescending(f => f.PixelWidth * f.PixelHeight).ThenByDescending(f => f.Format.BitsPerPixel).FirstOrDefault();
            }
            else if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp" or ".tif" or ".tiff")
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat;
                bi.UriSource = new Uri(path);
                bi.EndInit();
                src = bi;
            }
            if (src is null) return SafeShellImage(path);
            return FitSquare(src, IconPixels);
        }
        catch (Exception ex) { Log.Info("Custom icon: " + ex.Message); return null; }
    }

    /// <summary>Scales a picture to fit a transparent square of <paramref name="size"/> pixels (premultiplied BGRA, alpha kept).</summary>
    static BitmapSource FitSquare(BitmapSource src, int size)
    {
        if (src.Format != PixelFormats.Pbgra32 && src.Format != PixelFormats.Bgra32)
        {
            var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            conv.Freeze();
            src = conv;
        }
        int w = src.PixelWidth, h = src.PixelHeight;
        double scale = Math.Min((double)size / w, (double)size / h);
        double dw = w * scale, dh = h * scale;
        var dv = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
        using (var dc = dv.RenderOpen())
            dc.DrawImage(src, new Rect((size - dw) / 2, (size - dh) / 2, dw, dh));
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>Copies a user-chosen icon into the data folder as a PNG so it survives the original being moved.</summary>
    public string? ImportCustomIcon(string sourcePath)
    {
        var img = LoadCustom(sourcePath);
        if (img is null) return null;
        var dest = Path.Combine(Storage.CustomIconDir, Guid.NewGuid().ToString("N") + ".png");
        SavePng(img, dest);
        return File.Exists(dest) ? dest : null;
    }

    readonly Dictionary<string, ImageSource> _monograms = new();

    /// <summary>The cached letter icon for a name (cheap; never re-rendered for the same name).</summary>
    public ImageSource Placeholder(string name) => Monogram(name);

    /// <summary>iOS-style filled squircle icons (Settings › Appearance › Icon shape).</summary>
    bool Squircles => _data.Settings.Layout.IconStyle == Core.Settings.IconStyle.Squircle;
    Color? _accent;
    long _accentAt;

    /// <summary>Windows' accent colour, re-read every few seconds (it can change while Arctolite Launch runs).</summary>
    List<Color>? _shades;
    long _shadesAt;
    List<Color> Shades()
    {
        long now = Environment.TickCount64;
        if (_shades is null || now - _shadesAt > 5000) { _shades = Services.SystemStatus.AccentShades(); _shadesAt = now; }
        return _shades;
    }

    Color? CurrentAccent()
    {
        long now = Environment.TickCount64;
        if (now - _accentAt > 5000) { _accent = Services.SystemStatus.SystemAccent(); _accentAt = now; }
        return _accent;
    }

    ImageSource Monogram(string name)
    {
        bool sq = Squircles;
        var mk = (sq ? "sq|" : "") + name;
        if (_monograms.TryGetValue(mk, out var m)) return m;
        var r = sq ? RenderSquircleMonogram(name) : RenderMonogram(name);
        _monograms[mk] = r;
        return r;
    }

    static readonly (Color a, Color b)[] Palettes =
    {
        (Color.FromRgb(0x4F, 0x8D, 0xFF), Color.FromRgb(0x7B, 0x4D, 0xFF)),
        (Color.FromRgb(0xFF, 0x7A, 0x59), Color.FromRgb(0xFF, 0x3D, 0x7F)),
        (Color.FromRgb(0x2E, 0xC4, 0x8D), Color.FromRgb(0x1E, 0x8E, 0xC9)),
        (Color.FromRgb(0xF7, 0xB7, 0x31), Color.FromRgb(0xF0, 0x6B, 0x2A)),
        (Color.FromRgb(0x9B, 0x59, 0xFF), Color.FromRgb(0xE0, 0x4F, 0xC8)),
        (Color.FromRgb(0x3A, 0x47, 0x5C), Color.FromRgb(0x1C, 0x23, 0x30)),
    };

    static BitmapSource RenderSquircleMonogram(string name)
    {
        var words = name.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
        var letters = words.Length >= 2 ? $"{char.ToUpper(words[0][0])}{char.ToUpper(words[1][0])}" : name.Length > 0 ? char.ToUpper(name[0]).ToString() : "?";
        int h = 0; foreach (var c in name) h = h * 31 + c;
        var (a, b) = Palettes[Math.Abs(h % Palettes.Length)];
        return IconStyler.Monogram(letters, a, b);
    }

    /// <summary>A rounded gradient square with initials, for websites and apps without an icon.</summary>
    public static BitmapSource RenderMonogram(string name)
    {
        const int S = 256;
        var words = name.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
        var letters = words.Length >= 2 ? $"{char.ToUpper(words[0][0])}{char.ToUpper(words[1][0])}" : name.Length > 0 ? char.ToUpper(name[0]).ToString() : "?";
        int h = 0; foreach (var c in name) h = h * 31 + c;
        var (a, b) = Palettes[Math.Abs(h % Palettes.Length)];
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var brush = new LinearGradientBrush(a, b, 45);
            dc.DrawRoundedRectangle(brush, null, new Rect(8, 8, S - 16, S - 16), 56, 56);
            var ft = new FormattedText(letters, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(UI.Theme.DisplayFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                letters.Length > 1 ? 96 : 120, Brushes.White, 1.0);
            dc.DrawText(ft, new Point((S - ft.Width) / 2, (S - ft.Height) / 2));
        }
        var rtb = new RenderTargetBitmap(S, S, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }
}
