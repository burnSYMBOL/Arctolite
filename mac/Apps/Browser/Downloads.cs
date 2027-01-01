using System.Text.Json;
using System.Text.Json.Serialization;
using Arctolite.Core.Apps.Browser;

namespace Arctolite.Services.Browser;

/// <summary>One download in the list: the saved record plus, while it runs, WebKit's own.</summary>
public sealed class DownloadItem : DownloadRecord
{
    [JsonIgnore] public WebDownload? Live { get; set; }
    /// <summary>Speed and time left (this session only).</summary>
    [JsonIgnore] public DownloadRate Rate { get; } = new();
    /// <summary>From a private tab: never saved, no address in the file's mark.</summary>
    [JsonIgnore] public bool Private { get; set; }
    /// <summary>Written here until it is whole.</summary>
    [JsonIgnore] public string Part { get; set; } = "";
    /// <summary>The page it came from.</summary>
    [JsonIgnore] public string From { get; set; } = "";
    public bool There => File.Exists(FilePath);
}

/// <summary>
/// The browser's downloads. A file is written beside its place under a name of its own ("….part"), marked as from the
/// internet (macOS checks it when it is opened, as with Safari's) and only then gets its name, one that isn't taken.
/// Nothing here ever opens a file by itself. The rules for states, text and the saved list are Core's.
/// </summary>
public static class Downloads
{
    static List<DownloadItem>? _items; static string FilePath => Path.Combine(BrowserEngine.DataDir, "downloads.json");
    [System.Runtime.InteropServices.DllImport("libSystem")] static extern nint getxattr([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string name, byte[] value, nuint size, uint position, int options);
    /// <summary>A web archive marked as from the internet, that the user hasn't approved: WebKit ignores it without a word.</summary>
    internal static bool WontOpen(string path) { if (!path.EndsWith(".webarchive", StringComparison.OrdinalIgnoreCase)) return false; var b = new byte[256]; int n = (int)getxattr(path, "com.apple.quarantine", b, 256, 0, 0); return n > 3 && int.TryParse(System.Text.Encoding.ASCII.GetString(b, 0, n).Split(';')[0], System.Globalization.NumberStyles.HexNumber, null, out var f) && (f & 0x40) == 0; }
    public static List<DownloadItem> Items { get { if (_items is null) { string? j = null; try { if (File.Exists(FilePath)) j = File.ReadAllText(FilePath); } catch (IOException) { } _items = DownloadHistory.Load<DownloadItem>(j); } return _items; } }
    /// <summary>The list, a state or (a few times a second, only while something runs) the progress changed.</summary>
    public static event Action? Changed; public static event Action<DownloadItem>? Finished;
    static readonly DispatcherTimer Tick = Timer(); static DispatcherTimer Timer() { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }; t.Tick += (_, _) => Look(); return t; }
    internal static bool Ticking => Tick.IsEnabled; internal static void Forget() { Tick.Stop(); _items = null; }
    public static string Folder => BrowserEngine.S.DownloadFolder is { Length: > 0 } f && Directory.Exists(f) ? f : Storage.UserFolder("Downloads");
    static void Save() { var keep = Items.Where(i => !i.Private).ToList(); try { Storage.Put(FilePath, System.Text.Encoding.UTF8.GetBytes(DownloadHistory.Save(keep))); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Downloads: " + e.Message); } }
    static void Say(bool save = true) { if (save) Save(); Changed?.Invoke(); }

    /// <param name="ask">Asks where to save (null: the usual folder; an empty answer: not at all).</param>
    public static async Task Take(WebDownload d, bool isPrivate, string from, Func<string, Task<string?>>? ask)
    {
        var name = Names.File(d.Name); var item = new DownloadItem { Name = name, Url = d.Url.Length > 4000 ? "" : d.Url, Total = Math.Max(0, d.Size), Mime = d.Mime, State = DownloadState.Downloading, Live = d, Private = isPrivate, From = from };
        string folder = Folder; bool replace = false; if (ask is not null) { var p = await ask(name); if (string.IsNullOrEmpty(p)) { d.Cancel(); return; } folder = Path.GetDirectoryName(p)!; item.Name = name = Path.GetFileName(p); replace = true; }
        item.FilePath = Path.Combine(folder, name); DownloadHistory.Add(Items, item); d.Done += () => _ = End(item, folder, replace); d.Held += () => { item.State = DownloadState.Paused; item.Reason = d.Error ?? ""; Say(); }; Say();
        // The first look into Downloads can wait for macOS' question ("If macOS asks, click Allow").
        string? trouble = await Task.Run(() => { try { Directory.CreateDirectory(folder); item.Part = Names.Free(folder, name + ".part"); using (File.Create(item.Part)) { } File.Delete(item.Part); return null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "It can't be saved in “" + Path.GetFileName(folder) + "”. " + e.Message; } });
        if (trouble is not null) { d.Cancel(); item.State = DownloadState.Failed; item.Reason = trouble; Say(); Finished?.Invoke(item); return; }
        if (item.State == DownloadState.Cancelled) { d.Cancel(); return; } d.To(item.Part); Tick.Start();
    }
    static async Task End(DownloadItem i, string folder, bool replace)
    {
        var d = i.Live; i.Live = null; if (i.State == DownloadState.Cancelled || i.Part.Length == 0) { await Remove(i.Part); Say(); return; }
        if (d?.Error is { } why) { i.State = why == "cancelled" ? DownloadState.Cancelled : DownloadState.Failed; i.Reason = why == "cancelled" ? "" : Names.Clean(why); await Remove(i.Part); Say(); if (i.State == DownloadState.Failed) Finished?.Invoke(i); return; }
        var trouble = await Task.Run(() =>
        {
            try
            {
                if (!File.Exists(i.Part)) return "The file has gone."; WebPane.Quarantine(i.Part, i.Private ? null : i.Url, i.Private ? null : i.From); var to = Path.Combine(folder, i.Name); if (replace && File.Exists(to)) Mac.Trash(to); // (macOS' save window asked "Replace?")
                for (int n = 0; n < 50; n++) { to = Names.Free(folder, i.Name); try { File.Move(i.Part, to, false); i.FilePath = to; i.Name = Path.GetFileName(to); i.Received = i.Total = new FileInfo(to).Length; return null; } catch (IOException) when (File.Exists(to) && File.Exists(i.Part)) { } } return "Its name is taken.";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
        });
        i.State = trouble is null ? DownloadState.Done : DownloadState.Failed; i.Reason = trouble ?? ""; i.Finished = DateTime.Now; Say(); Finished?.Invoke(i);
    }
    static Task Remove(string part) => part.Length == 0 ? Task.CompletedTask : Task.Run(() => { try { File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } });
    static void Look()
    {
        bool any = false; foreach (var i in Items) if (i.Live is { } d && i.State == DownloadState.Downloading) { any = true; var (got, all) = d.Progress; DownloadMachine.Progress(i, got, all > 0 ? all : null); i.Rate.Add(got, DateTime.Now); }
        if (!any) Tick.Stop(); Changed?.Invoke();
    }
    public static bool AnyRunning => _items?.Any(i => i.Live is not null) == true;
    public static void Pause(DownloadItem i) { if (i.Live is not { } d || i.State != DownloadState.Downloading) return; d.Pause(); i.State = DownloadState.Paused; i.Rate.Reset(); Say(); }
    public static bool Resume(DownloadItem i) { if (i.Live?.Resume() != true) return false; i.State = DownloadState.Downloading; i.Reason = ""; Tick.Start(); Say(); return true; }
    public static void Cancel(DownloadItem i) { if (i.Live is not { } d) return; i.State = DownloadState.Cancelled; Say(); d.Cancel(); }
    public static void Drop(DownloadItem i) { if (i.Live is not null) Cancel(i); Items.Remove(i); Say(); }
    public static void Clear(DateTime? since = null) { Items.RemoveAll(i => i.Live is null && (since is null || i.When >= since)); Say(); }
    public static void ForgetPrivate() { if (_items?.RemoveAll(i => i.Private && i.Live is null) > 0) Changed?.Invoke(); }

    /// <summary>Kinds of file that run as programs when opened: these get a question of their own first.</summary>
    static readonly HashSet<string> Runs = new(StringComparer.OrdinalIgnoreCase) { ".app", ".command", ".tool", ".sh", ".zsh", ".bash", ".csh", ".pkg", ".mpkg", ".dmg", ".iso", ".terminal", ".workflow", ".action", ".scpt", ".scptd", ".applescript", ".jar", ".jnlp", ".py", ".rb", ".pl", ".php", ".prefpane", ".kext", ".plugin", ".saver", ".mobileconfig", ".inetloc", ".fileloc", ".webloc", ".url", ".osax", ".wflow", ".shortcut", ".exe", ".msi", ".vbs" };
    public static bool CanRun(string name) => Runs.Contains(Path.GetExtension(name)) || Path.GetExtension(name).Length == 0;
}
