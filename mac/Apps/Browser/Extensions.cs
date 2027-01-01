using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Arctolite.Services.Browser;

/// <summary>One extension while the browser runs.</summary>
public sealed class ExtensionItem
{
    public required ExtensionRecord Record { get; init; } public string Id => Record.Folder; public string Name { get; set; } = ""; public string Version = "", About = "", Trouble = ""; public bool Loaded, HasOptions; public string[] Permissions = [], Sites = [], Errors = [];
    /// <summary>Its button in the bar (null: it has none), for the tab in front.</summary>
    public ExtensionButton? Button; public Bitmap? Icon;
}
public sealed record ExtensionButton(string Label, string Badge, bool On, bool Popup);

/// <summary>
/// Browser extensions with Apple's WKWebExtension (macOS 15.4 and later): content scripts, background pages, storage,
/// popups, blocking rules, tabs. They come from a folder, a .zip or a .crx the user picks, are unpacked into the
/// browser's own data, and get what their manifest asks for once the user has read and accepted it. Never in private tabs.
/// </summary>
public static class Extensions
{
    const string Lib = "arctoliteextensions"; static nint _controller; static bool _started; static long _n; static readonly Dictionary<long, Action<string>> Waiting = new(); static readonly Dictionary<long, Action<byte[]?>> Pictures = new();
    static string Where => new[] { Path.Combine(AppContext.BaseDirectory, "..", "Frameworks", "libarctoliteextensions.dylib"), Path.Combine(AppContext.BaseDirectory, "web", "libarctoliteextensions.dylib") }.FirstOrDefault(File.Exists) ?? "";
    [ModuleInitializer] internal static void Register() => NativeLibrary.SetDllImportResolver(typeof(Extensions).Assembly, static (n, _, _) => n == Lib && Where is { Length: > 0 } p ? NativeLibrary.Load(p) : 0);
    public static bool Available => OperatingSystem.IsMacOSVersionAtLeast(15, 4) && WebPane.Available && Where.Length > 0;
    static string Dir => Path.Combine(BrowserEngine.DataDir, "Extensions"); static string FolderOf(string id) => Path.Combine(Dir, Path.GetFileName(id));
    public static List<ExtensionItem> Items { get; } = new(); public static bool Any => Items.Any(i => i.Loaded);
    /// <summary>The list or a button changed.</summary>
    public static event Action? Changed;
    /// <summary>What an extension wants from the browser: what, which one, the tab's number, a text. The last answers a question (yes or no).</summary>
    public static event Action<Wish, ExtensionItem?, long, string, Action<bool>?>? Wished;
    public enum Wish { Changed = 1, OpenTab, OpenOptions, AskPermission, CloseTab, ChooseTab, GoTo, Reload, Mute, Pin, NoPopup, Zoom, Back, Forward }

    /// <summary>Before the first page: pages made later can carry extensions.</summary>
    public static void Start()
    {
        if (_started || !Available) return; _started = true; _controller = Native.Start(MacApp.Headless || Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is { Length: > 0 } ? 0 : 1); if (_controller == 0) return; WebPane.UseExtensions(_controller); foreach (var r in BrowserEngine.Prefs.Extensions.ToList()) { var i = new ExtensionItem { Record = r, Name = r.Name }; Items.Add(i); if (r.On) _ = Load(i); }
    }
    static Task<string> Call(Action<long> go) { var t = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously); long n = ++_n; Waiting[n] = s => t.TrySetResult(s); go(n); return t.Task; }
    public static async Task Load(ExtensionItem i) { var j = await Call(n => Native.Load(FolderOf(i.Id), i.Id, BrowserEngine.S.DevTools ? 1 : 0, n)); Read(i, j); i.Loaded = i.Trouble.Length == 0; await Refresh(i); }
    static void Read(ExtensionItem i, string json)
    {
        try { using var d = JsonDocument.Parse(json); var r = d.RootElement; if (r.TryGetProperty("error", out var e)) { i.Trouble = e.GetString() ?? "?"; return; } string S(string n) => r.GetProperty(n).GetString() ?? ""; string[] L(string n) => r.GetProperty(n).EnumerateArray().Select(x => x.GetString() ?? "").ToArray(); i.Trouble = ""; i.Name = Names.Clean(S("name"), 80) is { Length: > 0 } nn ? nn : "Extension"; i.Version = Names.Clean(S("version"), 30); i.About = Names.Clean(S("about"), 300); i.Permissions = L("permissions"); i.Sites = L("sites"); i.Errors = L("errors"); i.HasOptions = r.GetProperty("options").GetBoolean(); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { i.Trouble = "It couldn't be read."; }
    }
    static long _front; /// <summary>The tab in front changed or an extension changed its button.</summary>
    public static async Task Refresh(ExtensionItem i)
    {
        if (!i.Loaded) { i.Button = null; Changed?.Invoke(); return; } var j = await Call(n => Native.Button(i.Id, _front, n)); ExtensionButton? b = null; try { using var d = JsonDocument.Parse(j); if (d.RootElement.ValueKind == JsonValueKind.Object) { var r = d.RootElement; b = new(Names.Clean(r.GetProperty("label").GetString(), 80), Names.Clean(r.GetProperty("badge").GetString(), 6), r.GetProperty("on").GetBoolean(), r.GetProperty("popup").GetBoolean()); } } catch (JsonException) { }
        var t = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously); long m = ++_n; Pictures[m] = x => t.TrySetResult(x); Native.Icon(i.Id, _front, 36, m); if (await t.Task is { } png) i.Icon = Ui.Decode(png); if (b != i.Button || i.Icon is not null) { i.Button = b; Changed?.Invoke(); }
    }
    public static void Click(ExtensionItem i, long tab, nint view, Rect at) { if (i.Loaded) Native.ext_click(i.Id, tab, view, at.X, at.Y, at.Width, at.Height); }
    /// <summary>An entry an extension adds to a menu (sub-entries stand after their heading, further in).</summary>
    public sealed record Entry(int Number, string Text, bool On, bool Checked, int Depth, bool Line = false);
    /// <summary>What extensions add to a tab's right-click menu, or (with one named) to the menu of its button. Entries for pages WebKit puts into the page's own menu by itself.</summary>
    public static async Task<List<(ExtensionItem From, List<Entry> Entries)>> Menu(long tab, ExtensionItem? only = null)
    {
        var all = new List<(ExtensionItem, List<Entry>)>(); if (_controller == 0 || !Any) return all; try { using var d = JsonDocument.Parse(await Call(n => Native.Menu(tab, only?.Id ?? "", n))); foreach (var x in d.RootElement.EnumerateArray()) { var id = x.GetProperty("ext").GetString(); if (Items.FirstOrDefault(i => i.Id == id && i.Loaded) is not { } i) continue; var l = new List<Entry>(); Read(x.GetProperty("items"), 0); while (l.Count > 0 && l[^1].Line) l.RemoveAt(l.Count - 1); if (l.Count > 0) all.Add((i, l)); void Read(JsonElement a, int depth) { foreach (var e in a.EnumerateArray()) { if (e.TryGetProperty("line", out _)) { if (l.Count > 0 && !l[^1].Line) l.Add(new(-1, "", false, false, depth, true)); continue; } var sub = e.TryGetProperty("sub", out var s); l.Add(new(sub ? -1 : e.GetProperty("n").GetInt32(), Names.Clean(e.GetProperty("text").GetString(), 80), !sub && e.GetProperty("on").GetBoolean(), e.GetProperty("checked").GetBoolean(), depth)); if (sub) Read(s, depth + 1); } } } } catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { } return all;
    }
    /// <summary>Right after <see cref="Menu"/>: does the entry with this number.</summary>
    public static void Choose(Entry e) { if (e.Number >= 0) Native.ext_menu_do(e.Number); }
    public static void Options(ExtensionItem i, nint view) { if (i.Loaded) Native.ext_options(i.Id, view); }
    public static async Task Switch(ExtensionItem i, bool on) { i.Record.On = on; BrowserEngine.Save(); if (on && !i.Loaded) await Load(i); else if (!on && i.Loaded) { Native.ext_unload(i.Id); i.Loaded = false; await Refresh(i); } }
    /// <summary>Gone with everything it stored.</summary>
    public static async Task Remove(ExtensionItem i) { if (i.Loaded) { await Call(n => Native.Forget(i.Id, n)); Native.ext_unload(i.Id); i.Loaded = false; } Items.Remove(i); BrowserEngine.Prefs.Extensions.Remove(i.Record); BrowserEngine.Save(); var f = FolderOf(i.Id); await Task.Run(() => { try { if (f.StartsWith(Dir) && Directory.Exists(f)) Directory.Delete(f, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }); Changed?.Invoke(); }

    // ───────── adding ─────────

    /// <summary>Copies or unpacks what the user picked and reads its manifest. Nothing runs before <see cref="Keep"/>; otherwise call <see cref="Discard"/>.</summary>
    public static async Task<ExtensionItem> Prepare(string path)
    {
        var id = Guid.NewGuid().ToString("N"); var to = FolderOf(id); var i = new ExtensionItem { Record = new ExtensionRecord { Folder = id } }; try { await Task.Run(() => Unpack(path, to)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException) { i.Trouble = e.Message; Discard(i); return i; } Read(i, await Call(n => Native.Read(to, n))); if (i.Trouble.Length > 0) Discard(i); else i.Record.Name = i.Name; return i;
    }
    public static void Discard(ExtensionItem i) { var f = FolderOf(i.Id); try { if (Directory.Exists(f)) Directory.Delete(f, true); } catch (IOException) { } }
    public static async Task Keep(ExtensionItem i) { Items.Add(i); BrowserEngine.Prefs.Extensions.Add(i.Record); BrowserEngine.Save(); await Load(i); }

    const long Most = 300_000_000; const int MostFiles = 20_000;
    /// <summary>A folder is copied, an archive unpacked. Names that lead elsewhere, links and huge archives are refused.</summary>
    internal static void Unpack(string from, string to)
    {
        Directory.CreateDirectory(to); if (Directory.Exists(from))
        {
            if (!File.Exists(Path.Combine(from, "manifest.json"))) throw new InvalidDataException("There's no manifest.json in that folder. Choose the folder that has it."); long size = 0; int n = 0; void Copy(DirectoryInfo d, string into) { Directory.CreateDirectory(into); foreach (var e in d.EnumerateFileSystemInfos()) { if (e.LinkTarget is not null || e.Name is ".git" or ".DS_Store" or "node_modules") continue; if (e is DirectoryInfo s) Copy(s, Path.Combine(into, e.Name)); else { if ((size += ((FileInfo)e).Length) > Most || ++n > MostFiles) throw new InvalidDataException("That's too big for an extension."); File.Copy(e.FullName, Path.Combine(into, e.Name)); } } } Copy(new DirectoryInfo(from), to); return;
        }
        using var f = File.OpenRead(from); if (f.Length > Most) throw new InvalidDataException("That's too big for an extension."); Stream zip = f; var h = new byte[16]; if (f.ReadAtLeast(h, 16, false) == 16 && h[0] == 'C' && h[1] == 'r' && h[2] == '2' && h[3] == '4') { long skip = BitConverter.ToInt32(h, 4) switch { 2 => 16L + BitConverter.ToUInt32(h, 8) + BitConverter.ToUInt32(h, 12), 3 => 12L + BitConverter.ToUInt32(h, 8), _ => throw new InvalidDataException("This kind of .crx isn't known.") }; if (skip >= f.Length) throw new InvalidDataException("The .crx is damaged."); f.Position = skip; var m = new MemoryStream(); f.CopyTo(m); zip = m; } zip.Position = 0;
        using var a = new ZipArchive(zip, ZipArchiveMode.Read); if (a.Entries.Count > MostFiles) throw new InvalidDataException("That's too big for an extension."); var man = a.Entries.Where(e => e.Name == "manifest.json").OrderBy(e => e.FullName.Length).FirstOrDefault() ?? throw new InvalidDataException("There's no manifest.json in it, so it isn't an extension."); var top = man.FullName[..^"manifest.json".Length]; var root = Path.GetFullPath(to) + "/"; long all = 0; var buf = new byte[81920];
        foreach (var e in a.Entries) { if (!e.FullName.StartsWith(top, StringComparison.Ordinal) || e.Name.Length == 0 || (e.ExternalAttributes >> 16 & 0xF000) == 0xA000) continue; var p = Path.GetFullPath(Path.Combine(to, e.FullName[top.Length..])); if (!p.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException("It holds a file with a dangerous name."); Directory.CreateDirectory(Path.GetDirectoryName(p)!); using var i = e.Open(); using var o = File.Create(p); int n; while ((n = i.Read(buf)) > 0) { if ((all += n) > Most) throw new InvalidDataException("That's too big for an extension."); o.Write(buf, 0, n); } }
    }

    // ───────── what the browser tells ─────────

    public readonly record struct TabFacts(long Id, long Window, nint Web, string Url, string Title, bool Front, bool Pinned, bool Muted, bool Playing, bool Loading, int Place);
    static Dictionary<long, TabFacts> _told = new(); static Dictionary<long, (Rect, bool)> _windows = new();
    /// <summary>All windows and tabs as they are (private ones left out): only what changed is passed on.</summary>
    public static void Tell(IReadOnlyList<(long Id, Rect At, bool Front)> windows, IReadOnlyList<TabFacts> tabs)
    {
        if (_controller == 0 || !Any) return; foreach (var (id, at, front) in windows) if (!_windows.TryGetValue(id, out var w) || w != (at, front)) { _windows[id] = (at, front); Native.ext_window(id, at.X, at.Y, at.Width, at.Height, front ? 1 : 0); } var now = new Dictionary<long, TabFacts>(); foreach (var t in tabs) { now[t.Id] = t; if (!_told.TryGetValue(t.Id, out var o) || o != t) Native.ext_tab(t.Id, t.Window, t.Web, t.Url, t.Title, (t.Front ? 1 : 0) | (t.Pinned ? 2 : 0) | (t.Muted ? 4 : 0) | (t.Playing ? 8 : 0) | (t.Loading ? 16 : 0), t.Place); }
        foreach (var id in _told.Keys) if (!now.ContainsKey(id)) Native.ext_tab_gone(id); foreach (var id in _windows.Keys.ToList()) if (windows.All(w => w.Id != id)) { _windows.Remove(id); Native.ext_window_gone(id); } _told = now; var f = windows.FirstOrDefault(w => w.Front).Id; long front2 = tabs.FirstOrDefault(t => t.Front && t.Window == f).Id; if (front2 != _front) { _front = front2; foreach (var i in Items.Where(i => i.Loaded).ToList()) _ = Refresh(i); }
    }
    internal static async Task<string> InPopup(ExtensionItem i, long tab, string js) => await Call(n => Native.PopupRun(i.Id, tab, js, n)); internal static async Task<string> Errors(ExtensionItem i) => await Call(n => Native.Errors(i.Id, n));
    internal static bool SelfCheck() => !OperatingSystem.IsMacOSVersionAtLeast(15, 4) || Available && Native.Start(0) != 0;
    /// <summary>What a permission means, for people.</summary>
    public static string Words(string p) => p switch { "tabs" => "See the addresses and titles of your tabs", "storage" or "unlimitedStorage" => "Keep its own settings on this Mac", "cookies" => "Read and change cookies of its websites (they keep you signed in)", "webRequest" => "Watch what its websites load", "declarativeNetRequest" or "declarativeNetRequestWithHostAccess" => "Block or change what websites load", "declarativeNetRequestFeedback" => "See what was blocked", "scripting" => "Run its code in its websites", "activeTab" => "Use the page in front when you click it", "clipboardWrite" => "Copy to the clipboard", "nativeMessaging" => "Talk to an app on this Mac (not possible here)", "webNavigation" => "See when pages open", "alarms" => "Do things at set times", "contextMenus" or "menus" => "Add to right-click menus", _ => Names.Clean(p, 60) };

    /// <summary>The library's side: its functions, and the three it calls.</summary>
    static unsafe class Native
    {
        public static nint Start(int keep) => ext_start(&OnWish, keep); public static void Read(string folder, long n) => ext_read(folder, n, &OnDone); public static void Load(string folder, string name, int inspect, long n) => ext_load(folder, name, inspect, n, &OnDone); public static void Forget(string name, long n) => ext_forget(name, n, &OnDone);
        public static void Button(string name, long tab, long n) => ext_button(name, tab, n, &OnDone); public static void Menu(long tab, string only, long n) => ext_menu(tab, only, n, &OnDone); public static void Icon(string name, long tab, double size, long n) => ext_icon(name, tab, size, n, &OnBytes); public static void Errors(string name, long n) => ext_errors(name, n, &OnDone); public static void PopupRun(string name, long tab, string js, long n) => ext_popup_run(name, tab, js, n, &OnDone);
        [UnmanagedCallersOnly] static void OnWish(int what, byte* ext, long tab, byte* text, long ask) { var e = Marshal.PtrToStringUTF8((nint)ext); var s = Marshal.PtrToStringUTF8((nint)text) ?? ""; Dispatcher.UIThread.Post(() => { var i = Extensions.Items.FirstOrDefault(i => i.Id == e); if (what == (int)Wish.Changed) { if (i is not null) _ = Refresh(i); return; } Action<bool>? answer = ask == 0 ? null : yes => ext_answer(ask, yes ? 1 : 0); if (Wished is null) answer?.Invoke(false); else Wished((Wish)what, i, tab, s, answer); }); }
        [UnmanagedCallersOnly] static void OnDone(long n, byte* json) { var s = Marshal.PtrToStringUTF8((nint)json) ?? ""; Dispatcher.UIThread.Post(() => { if (Waiting.Remove(n, out var f)) f(s); }); }
        [UnmanagedCallersOnly] static void OnBytes(long n, byte* p, long size) { var b = p == null || size is <= 0 or > 20_000_000 ? null : new ReadOnlySpan<byte>(p, (int)size).ToArray(); Dispatcher.UIThread.Post(() => { if (Pictures.Remove(n, out var f)) f(b); }); }
        const UnmanagedType U = UnmanagedType.LPUTF8Str;
        [DllImport(Lib)] static extern nint ext_start(delegate* unmanaged<int, byte*, long, byte*, long, void> say, int keep); [DllImport(Lib)] static extern void ext_read([MarshalAs(U)] string folder, long n, delegate* unmanaged<long, byte*, void> done); [DllImport(Lib)] public static extern void ext_load([MarshalAs(U)] string folder, [MarshalAs(U)] string name, int inspect, long n, delegate* unmanaged<long, byte*, void> done);
        [DllImport(Lib)] public static extern void ext_unload([MarshalAs(U)] string name); [DllImport(Lib)] public static extern void ext_forget([MarshalAs(U)] string name, long n, delegate* unmanaged<long, byte*, void> done); [DllImport(Lib)] public static extern void ext_window(long n, double x, double y, double w, double h, int front); [DllImport(Lib)] public static extern void ext_window_gone(long n);
        [DllImport(Lib)] public static extern void ext_tab(long n, long window, nint web, [MarshalAs(U)] string url, [MarshalAs(U)] string title, int flags, int place); [DllImport(Lib)] public static extern void ext_tab_gone(long n); [DllImport(Lib)] public static extern void ext_button([MarshalAs(U)] string name, long tab, long n, delegate* unmanaged<long, byte*, void> done); [DllImport(Lib)] public static extern void ext_icon([MarshalAs(U)] string name, long tab, double size, long n, delegate* unmanaged<long, byte*, long, void> done);
        [DllImport(Lib)] public static extern void ext_click([MarshalAs(U)] string name, long tab, nint view, double x, double y, double w, double h); [DllImport(Lib)] public static extern void ext_options([MarshalAs(U)] string name, nint view); [DllImport(Lib)] static extern void ext_menu(long tab, [MarshalAs(U)] string only, long n, delegate* unmanaged<long, byte*, void> done); [DllImport(Lib)] public static extern void ext_menu_do(int n); [DllImport(Lib)] public static extern void ext_answer(long ask, int yes); [DllImport(Lib)] public static extern void ext_errors([MarshalAs(U)] string name, long n, delegate* unmanaged<long, byte*, void> done); [DllImport(Lib)] public static extern void ext_popup_run([MarshalAs(U)] string name, long tab, [MarshalAs(U)] string js, long n, delegate* unmanaged<long, byte*, void> done);
    }
}
