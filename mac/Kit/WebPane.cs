using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Arctolite.Services;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Arctolite.UI;

/// <summary>What a page wants to open, and how it was asked for. Set <see cref="Cancel"/> to stay, or <see cref="Save"/> to download it instead.</summary>
public sealed class WebGoing(string url, string how)
{
    public string Url => url; public bool Main => how.Contains("main"); public bool NewWindow => how.Contains("new"); public bool Clicked => how.Contains("click"); public bool Reload => how.Contains("reload");
    /// <summary>⌘-click or the middle button: a new tab. With ⇧ as well: in front.</summary>
    public bool WantsTab => how.Contains("tab"); public bool Shift => how.Contains("shift");
    public bool Cancel { get; set; } public bool Save { get; set; }
    /// <summary>Opens the page without the content rules (a site where ads are allowed).</summary>
    public bool NoRules { get; set; }
}
/// <summary>A question from a page (alert, confirm, prompt) or a site's sign-in or permission request. Call one answer; closing the page answers no.</summary>
public sealed class WebAsk(Action<string?> answer) { public string Kind { get; init; } = ""; public string Text { get; init; } = ""; public string Default { get; init; } = ""; public string Site { get; init; } = ""; public void Yes(string text = "") => answer(text); public void No() => answer(null); }
/// <summary>A message from a script outside the page's own world (<see cref="WebPane.AddScript(string, WebPane.World, bool, bool)"/>): pages can neither send nor see these. Answer once (JSON), now or later; the script waits.</summary>
public sealed class WebInside(Action<string?> answer) { public string Json { get; init; } = "null"; public string Site { get; init; } = ""; public bool Main { get; init; } public bool FromUserScript { get; init; } public void Reply(string? json = null) => answer(json); }
/// <summary>A file a page wants to save. Call <see cref="To"/> with a path (nothing may be there yet) or <see cref="Cancel"/>.</summary>
public sealed class WebDownload
{
    internal WebPane? Pane; internal long Id; public string Name { get; init; } = ""; public string Url { get; init; } = ""; public string Mime { get; init; } = ""; public long Size { get; init; } public string? Path { get; private set; }
    public string? Error { get; internal set; } public bool Ended { get; internal set; } public event Action? Done; internal void End(string? why) { Error = why; Ended = true; Pane = null; Done?.Invoke(); }
    public void To(string path) { Path = path; Pane?.Answer(Id, path); }
    public void Cancel() { if (Path is null) { Pane?.Answer(Id, null); End("cancelled"); } else if (Paused) { Pane?.ForgetDownload(Id); End("cancelled"); } else Pane?.StopDownload(Id); }
    /// <summary>Stopped where it can go on: by <see cref="Pause"/>, or because the connection broke (then <see cref="Error"/> says why). <see cref="Held"/> tells.</summary>
    public bool Paused { get; private set; } public event Action? Held; (long, long) _at; internal void Hold(string? why) { Paused = true; Error = why; Held?.Invoke(); }
    public void Pause() { if (Path is null || Paused || Ended || Pane is not { } p) return; _at = Progress; Paused = true; p.PauseDownload(Id); }
    public bool Resume() { if (!Paused || Pane?.ResumeDownload(Id) != true) return false; Paused = false; Error = null; return true; }
    /// <summary>How far it is (ask only while somebody looks).</summary>
    public (long Got, long All) Progress => Pane?.DownloadAt(Id) ?? (Paused ? _at : (Size, Size));
}
/// <summary>What's under the pointer at a right click.</summary>
public sealed record WebSpot(string Link, string Image, string Media, string Selection, bool Editable);

/// <summary>
/// A web page in an Arctolite app: Apple's WebKit, made in Kit/Native/ArctoliteWeb.m. The app needs <c>after() { Kit/Native/build.sh "$1/Frameworks"; }</c>
/// in its bundle.sh (and its checks <c>WebPane.Library</c>, see Shots/Web).
/// <para>The page lies under the window, and this control cuts a hole for it: menus, sheets and toasts simply go on top, and get
/// their clicks. The window has to allow see-through parts: <c>TransparencyLevelHint = [WindowTransparencyLevel.Transparent]</c>.</para>
/// <para>Off-screen (checks) the page is real as well; <see cref="Draw"/> puts its picture into the pane.</para>
/// </summary>
public sealed unsafe partial class WebPane : Control
{
    [Flags] public enum Kind { Normal = 0, Private = 1, NoScripts = 2, Autoplay = 4, Inspector = 8, SeeThrough = 16, Extensions = 32 }
    /// <summary>Where a script runs: with the page's own, or apart from them (the app's, the user's), sharing only the page itself.</summary>
    public enum World { Page, Inside, User }
    const string Lib = "arctolite_web";
    /// <summary>Where the library is (for checks and tools; the app finds its own).</summary>
    public static string? Library { get; set; } = Environment.GetEnvironmentVariable("ARCTOLITE_WEB");
    /// <summary>The library is there, so pages can be shown.</summary>
    public static bool Available => File.Exists(Where); static string Where => Library ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Frameworks", "libarctoliteweb.dylib"));

    /// <summary>An app's own pages: gets "arctolite://host/path", gives the bytes and their type, or null (not found). Called on any thread.</summary>
    public static Func<string, (byte[] Data, string Mime)?>? Pages { get; set; }
    /// <summary>For an app that shows strangers' pages: only panes with <see cref="ReadsOwnPages"/> get the app's own pages, so no website can probe for them.</summary>
    public static bool OwnPagesOnlyWhereAllowed { get; set; } public bool ReadsOwnPages { get; init; }

    readonly Kind _kind; readonly string _agent; readonly WebPane? _beside; nint _h; GCHandle _me; bool _attached, _shown; Rect _at; long _next = 1L << 40; double _zoom = 1; TopLevel? _top; Bitmap? _picture; string? _status;
    readonly Dictionary<long, Action<string?, string?>> _answers = new(); readonly Dictionary<long, Action<byte[]?>> _bytes = new(); readonly Dictionary<long, WebDownload> _downloads = new();

    /// <param name="agent">Added after Safari's own name ("Version/18 Safari/605 …"), or a whole one starting with "Mozilla/".</param>
    /// <param name="beside">Shares this private pane's cookies.</param>
    public WebPane(Kind kind = Kind.Normal, string agent = "", WebPane? beside = null) { _kind = Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is { Length: > 0 } || MacApp.Headless ? kind | Kind.Private : kind; _agent = agent; _beside = beside; Focusable = true; ClipToBounds = true; Make(); }
    /// <summary>A panel with cookies and site data of its own, kept under this name (macOS 14 or later; before that, the usual ones).</summary>
    public WebPane(Kind kind, string agent, WebPane? beside, Guid? store) { _kind = Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is { Length: > 0 } || MacApp.Headless ? kind | Kind.Private : kind; _agent = agent; _beside = beside; Focusable = true; ClipToBounds = true; if (store is null || (_kind & Kind.Private) != 0 || !StoresAvailable) { Make(); return; } Start(); web_store(store.Value.ToString("D").ToUpperInvariant()); try { Make(); } finally { web_store(null); } }
    public static bool StoresAvailable => OperatingSystem.IsMacOSVersionAtLeast(14);
    [DllImport(Lib)] static extern void web_store([MarshalAs(UnmanagedType.LPUTF8Str)] string? id); [DllImport(Lib)] static extern void web_store_drop([MarshalAs(UnmanagedType.LPUTF8Str)] string id);
    /// <summary>Nobody listens any more: the panel moves to another window, which listens anew. The page goes on.</summary>
    public void Unhook() { Changed = null; Progressed = null; Going = null; Showing = null; Shown = null; Failed = null; Message = null; Shortcut = null; Inside = null; Distrusted = null; NewWindow = null; Popup = null; CloseAsked = null; FullScreenChanged = null; Dialog = Login = Permission = null; Download = null; Gone = null; MenuItems = null; MenuChosen = null; }
    WebPane(nint made, WebPane from) { _kind = from._kind; _agent = from._agent; Focusable = true; ClipToBounds = true; _h = made; _me = GCHandle.Alloc(this, GCHandleType.Weak); web_adopt(_h, GCHandle.ToIntPtr(_me)); }
    void Make() { Start(); _me = GCHandle.Alloc(this, GCHandleType.Weak); var me = GCHandle.ToIntPtr(_me); int f = (int)_kind; _h = _beside is { _h: not 0 } b && (_kind & Kind.Private) != 0 ? web_beside(b._h, me, f, _agent) : web_new(me, f, _agent); }
    static bool _started; static void Start() { if (_started) return; _started = true; web_setup(&OnTell, &OnBytes, &OnFetch); }
    static WebPane() => NativeLibrary.SetDllImportResolver(typeof(WebPane).Assembly, static (n, _, _) => n == Lib ? NativeLibrary.Load(Where) : 0);

    // ── the page ──
    public string Url { get; private set; } = ""; public string Title { get; private set; } = ""; public bool Loading { get; private set; } public bool CanGoBack { get; private set; } public bool CanGoForward { get; private set; }
    /// <summary>Everything on the page came over a safe connection.</summary>
    public bool Secure { get; private set; } public double Progress { get; private set; } public bool FullScreen { get; private set; } public bool Closed => _h == 0; public bool IsPrivate => (_kind & Kind.Private) != 0;
    /// <summary>Address, title, loading, back or forward changed.</summary>
    public event Action? Changed; public event Action<double>? Progressed; public event Action<WebGoing>? Going;
    /// <summary>The page has begun to show (its address is certain) / is complete (HTTP status, 0 without one).</summary>
    public event Action<string>? Showing; public event Action<string, int>? Shown;
    /// <summary>It couldn't be opened: address, macOS' words, NSURLError code.</summary>
    public event Action<string, string, int>? Failed;
    /// <summary>JSON a page sent with <c>window.webkit.messageHandlers.arctolite.postMessage(x)</c> (or <c>chrome.webview.postMessage</c> after <see cref="LikeWebView2"/>), and the site it's from. Any site can send: check it.</summary>
    public event Action<string, string, bool>? Message;
    /// <summary>A shortcut (⌘ or ⌃) the page didn't want while it has the keyboard: true when the app did something with it. Shortcuts in the menu bar come through even without this.</summary>
    public Func<Key, KeyModifiers, bool>? Shortcut { get; set; }
    static Key KeyOf(string s) => s.Length != 1 ? Key.None : s[0] switch { >= 'a' and <= 'z' => Key.A + (s[0] - 'a'), >= '0' and <= '9' => Key.D0 + (s[0] - '0'), '\t' or '\u0019' => Key.Tab, '\r' => Key.Enter, '\u001b' => Key.Escape, '\u007f' => Key.Back, '[' => Key.OemOpenBrackets, ']' => Key.OemCloseBrackets, '+' or '=' => Key.OemPlus, '-' => Key.OemMinus, ',' => Key.OemComma, '.' => Key.OemPeriod, '/' => Key.OemQuestion, '\\' => Key.OemPipe, '\uF700' => Key.Up, '\uF701' => Key.Down, '\uF702' => Key.Left, '\uF703' => Key.Right, '\uF728' => Key.Delete, '\uF729' => Key.Home, '\uF72B' => Key.End, '\uF72C' => Key.PageUp, '\uF72D' => Key.PageDown, _ => Key.None };
    /// <summary>From scripts apart from the page's. Without a listener they get null.</summary>
    public event Action<WebInside>? Inside;
    /// <summary>The site's certificate isn't trusted (comes just before <see cref="Failed"/>): a key for <see cref="Accept"/>, and the name in the certificate.</summary>
    public event Action<string, string>? Distrusted;
    /// <summary>Sound is playing.</summary>
    public bool Playing { get; private set; } /// <summary>The size the page asked for in <see cref="NewWindow"/> (0: none).</summary>
    public (int Width, int Height) AskedSize { get; private set; }
    /// <summary>A page asks for a new window: address, and whether a link was clicked. Say what to do with a tab of your own, or return true for a real popup (then <see cref="Popup"/> brings the pane; sign-in windows need that).</summary>
    public Func<string, bool, bool>? NewWindow { get; set; } public event Action<WebPane>? Popup; public event Action? CloseAsked; public event Action<bool>? FullScreenChanged;
    public event Action<WebAsk>? Dialog, Login, Permission; public event Action<WebDownload>? Download;
    /// <summary>The page's process ended (a crash, or memory was short). Reload when it's looked at again.</summary>
    public event Action? Gone;
    /// <summary>Own entries on top of the page's right-click menu: (id, title), ("", "") a line; then what was chosen.</summary>
    public Func<WebSpot, IEnumerable<(string Id, string Title)>>? MenuItems { get; set; } public event Action<string, WebSpot>? MenuChosen;

    /// <summary>Opens an address (for file: addresses, <paramref name="from"/> is the folder it may read; for others, the page it came from).</summary>
    public bool Go(string url, string? from = null) => _h != 0 && web_go(_h, url, from) == 1;
    public void Html(string html, string? address = null) { if (_h != 0) web_html(_h, html, address); }
    public void Stop() => Do(0); public void Reload(bool afresh = false) => Do(afresh ? 2 : 1); public void Back() => Do(3); public void Forward() => Do(4); public void PauseMedia() => Do(5); public void Print() { if (!MacApp.Headless) Do(6); } public void LeaveFullScreen() => Do(7);
    void Do(int what) { if (_h != 0) web_do(_h, what); }
    /// <summary>1 is 100%.</summary>
    public double Zoom { get => _zoom; set { _zoom = Math.Clamp(value, 0.25, 5); if (_h != 0) web_set(_h, 0, _zoom); } }
    public bool Muted { set { if (_h != 0) web_set(_h, 2, value ? 1 : 0); } }
    /// <summary>Pinching magnifies the page and a sideways swipe goes back (as in Safari). Off for pages that do something of their own with both.</summary>
    public bool Gestures { set { if (_h != 0) web_set(_h, 5, value ? 1 : 0); } }
    /// <summary>Pages may open windows that nobody clicked for.</summary>
    public bool MayOpenWindows { set { if (_h != 0) web_set(_h, 4, value ? 1 : 0); } }
    /// <summary>What pages are told about light and dark (null: as the Mac).</summary>
    public bool? Dark { set { if (_h != 0) web_set(_h, 3, value is { } d ? d ? 1 : 0 : 2); } }
    /// <summary>Apple's WKWebView itself, for what only one app needs.</summary>
    public nint Handle => _h == 0 ? 0 : web_view(_h);

    /// <summary>Runs in every page from now on (before the page's own scripts, or once it's read).</summary>
    public void AddScript(string js, bool allFrames = false, bool atEnd = false) { if (_h != 0) web_script(_h, js, allFrames ? 1 : 0, atEnd ? 1 : 0); }
    public void AddScript(string js, World world, bool allFrames = false, bool atEnd = false) { if (_h != 0) web_script_in(_h, js, allFrames ? 1 : 0, atEnd ? 1 : 0, (int)world); }
    public void ClearScripts() { if (_h != 0) web_scripts_clear(_h); }
    /// <summary>Pages made for WebView2 work: <c>chrome.webview.postMessage</c> and its "message" event (<see cref="Post"/>).</summary>
    public void LikeWebView2(bool allFrames = false) => AddScript("(()=>{const t=new EventTarget();window.chrome=window.chrome||{};window.chrome.webview={postMessage:m=>window.webkit.messageHandlers.arctolite.postMessage(m),addEventListener:(n,f)=>t.addEventListener(n,f),removeEventListener:(n,f)=>t.removeEventListener(n,f),__got:d=>t.dispatchEvent(new MessageEvent('message',{data:d}))}})()", allFrames);
    public void Post(string json) => _ = Run($"window.chrome?.webview?.__got?.({json})");
    /// <summary>Runs JavaScript and gives its result as JSON ("null" when there's none or it failed; the reason goes to <paramref name="error"/>). <paramref name="inside"/>: apart from the page's own scripts.</summary>
    public Task<string> Run(string js, bool inside = false, Action<string>? error = null) => Ask<string>((id, t) => { _answers[id] = (a, b) => { if (b is not null) error?.Invoke(b); t.TrySetResult(a ?? "null"); }; web_run(_h, js, inside ? 1 : 0, id); }, "null");
    /// <summary>Text for JavaScript, safely quoted.</summary>
    public static string Quote(string s) => "\"" + JsonEncodedText.Encode(s) + "\"";
    public Task<bool> Find(string text, bool back = false, bool exact = false) => Bool(id => web_find(_h, text, back ? 1 : 0, exact ? 1 : 0, id));
    /// <summary>Content rules in WebKit's format (ad blocking). <paramref name="name"/> should change with the rules: they are compiled once per name. Without <paramref name="json"/>: only if already compiled.</summary>
    public Task<bool> Rules(string name, string? json = null) => Bool(id => web_rules(_h, name, json, id)); public void ClearRules() { if (_h != 0) web_rules_clear(_h); } public static void ForgetRules(string name) { Start(); web_rules_forget(name); }
    /// <summary>Forgets cookies and site data and/or the cache of this pane's store, all or since a moment.</summary>
    public Task<bool> Forget(bool data, bool cache, DateTimeOffset? since = null) => Bool(id => web_forget(_h, (data ? 1 : 0) | (cache ? 2 : 0), since?.ToUnixTimeMilliseconds() / 1000.0 ?? 0, id));
    /// <summary>What the page looks like now, as PNG (<paramref name="width"/> in points, 0: as it is).</summary>
    public Task<byte[]?> Picture(double width = 0) => Ask<byte[]?>((id, t) => { _bytes[id] = d => t.TrySetResult(d); web_picture(_h, width, id); }, null);
    /// <summary>The whole page as one long PDF page.</summary>
    public Task<byte[]?> Pdf() => Ask<byte[]?>((id, t) => { _bytes[id] = d => t.TrySetResult(d); web_pdf(_h, id); }, null);
    /// <summary>The page as the server sent it (null when WebKit can't say) / everything on it as a web archive.</summary>
    public Task<byte[]?> Source() => Data(id => web_source(_h, id)); public Task<byte[]?> Archive() => Data(id => web_archive(_h, id));
    /// <summary>The tab with its back and forward pages, and the same put into a new pane (false: nothing in it).</summary>
    public Task<byte[]?> State() => Data(id => web_state(_h, id)); public bool Restore(byte[] state) { fixed (byte* p = state) return _h != 0 && state.Length > 0 && web_state_set(_h, p, state.Length) == 1; }
    Task<byte[]?> Data(Action<long> go) => Ask<byte[]?>((id, t) => { _bytes[id] = d => t.TrySetResult(d); go(id); }, null);
    /// <summary>Forgets one site's cookies and data.</summary>
    public Task<bool> ForgetSite(string host) => Bool(id => web_forget_site(_h, host, id));
    /// <summary>Goes on with a certificate macOS doesn't trust (from <see cref="Distrusted"/>), until the app ends. Only after the user said so.</summary>
    public static void Accept(string key) { Start(); web_accept(key); }
    /// <summary>The page's certificate: whom it's for, who vouches, and whether the user went on with it although macOS doesn't trust it.</summary>
    public (string Name, string Issuer, bool Accepted)? Certificate { get { if (_h == 0) return null; var p = web_certificate(_h); if (p == 0) return null; var t = Marshal.PtrToStringUTF8(p) ?? ""; web_text_free(p); int n = t.IndexOf('\n'); return n < 2 ? null : (t[2..n], t[(n + 1)..], t[0] == '1'); } }
    public void Inspect() { if (_h != 0 && !MacApp.Headless) web_inspect(_h); }
    /// <summary>For an app's Edit menu: "copy:", "paste:", "undo:"… where the keyboard is, when that's a page or a macOS window. False: the app's own controls have it.</summary>
    public static bool Act(string what) { if (MacApp.Headless || !Available) return false; Start(); return web_act(what) == 1; }
    /// <summary>Marks a downloaded file as from the internet, so macOS checks it when it's opened.</summary>
    public static bool Quarantine(string path, string? url, string? page) { Start(); return web_quarantine(path, url, page) == 1; }
    /// <summary>The extensions' controller for panes made with <see cref="Kind.Extensions"/>.</summary>
    public static void UseExtensions(nint controller) { Start(); web_extensions(controller); }
    public static bool IsDefaultFor(string scheme) { Start(); return web_is_default(scheme) == 1; }
    /// <summary>macOS asks the user whether this app shall open such addresses.</summary>
    public static void MakeDefaultFor(string scheme) { if (MacApp.Headless) return; Start(); web_make_default(scheme); }

    /// <summary>For checks: stands in for macOS' location.</summary>
    public static Func<(double Lat, double Lon, double Accuracy)?>? WhereStandIn { get; set; }
    static readonly Dictionary<long, TaskCompletionSource<(double, double, double, string?)>> Asking = new(); static long _asks;
    /// <summary>Where this Mac is, once (macOS asks the user the first time; NSLocationUsageDescription in bundle.sh). Trouble is "off" (location is off for the whole Mac), "denied" (for this app) or "unknown".</summary>
    public static Task<(double Lat, double Lon, double Accuracy, string? Trouble)> WhereAmI()
    {
        if (WhereStandIn is { } s) return Task.FromResult(s() is { } w ? (w.Lat, w.Lon, w.Accuracy, (string?)null) : (0, 0, 0, "denied")); if (MacApp.Headless || !Available) return Task.FromResult((0.0, 0.0, 0.0, (string?)"unknown"));
        Start(); var t = new TaskCompletionSource<(double, double, double, string?)>(TaskCreationOptions.RunContinuationsAsynchronously); Asking[++_asks] = t; web_where(_asks, &OnWhere); return t.Task;
    }
    [UnmanagedCallersOnly] static void OnWhere(long id, double lat, double lon, double accuracy, byte* why) { if (Asking.Remove(id, out var t)) t.TrySetResult((lat, lon, accuracy, Marshal.PtrToStringUTF8((nint)why))); }

    public void StartDownload(string url) { if (_h != 0) web_download(_h, url); }
    Task<bool> Bool(Action<long> go) => Ask<bool>((id, t) => { _answers[id] = (a, _) => t.TrySetResult(a == "true"); go(id); }, false);
    Task<T> Ask<T>(Action<long, TaskCompletionSource<T>> go, T none) { if (_h == 0) return Task.FromResult(none); var t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously); _open.Add(() => t.TrySetResult(none)); if (_open.Count > 200) _open.RemoveRange(0, 100); go(++_next, t); return t.Task; }
    readonly List<Action> _open = new(); // (a closed page still answers, with nothing)
    internal void Answer(long id, string? text) { if (_h != 0) web_answer(_h, id, text); } internal void StopDownload(long id) { if (_h != 0) web_download_stop(_h, id); } internal void PauseDownload(long id) { if (_h != 0) web_download_pause(_h, id); } internal void ForgetDownload(long id) { if (_h != 0) web_download_forget(_h, id); _downloads.Remove(id); } internal bool ResumeDownload(long id) => _h != 0 && web_download_resume(_h, id) == 1;
    internal (long, long)? DownloadAt(long id) { long g = 0, a = 0; return _h != 0 && web_download_at(_h, id, &g, &a) == 1 ? (g, a) : null; }

    /// <summary>Ends the page (its films stop, its memory goes). A pane out of its window only hides: tabs in the background live on.</summary>
    public void Close() { if (_h == 0) return; var h = _h; _h = 0; web_free(h); _me.Free(); foreach (var o in _open) o(); _open.Clear(); foreach (var d in _downloads.Values.ToList()) d.End("cancelled"); _downloads.Clear(); _picture?.Dispose(); _picture = null; }

    // ── its place in the window ──
    /// <summary>Rounded corners of the page.</summary>
    public double Round { get => _round; set { _round = value; _at = default; Place(); } } double _round;
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); LayoutUpdated += Moved; _top = TopLevel.GetTopLevel(this); if (_top is { } t) { if (_home is not null && _home != t) { _attached = false; _shown = false; } _home = t; t.PropertyChanged += WindowChanged; } Place(); } TopLevel? _home;
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); LayoutUpdated -= Moved; if (_top is { } t) t.PropertyChanged -= WindowChanged; _top = null; Hide(); }
    void Moved(object? s, EventArgs e) => Place(); void WindowChanged(object? s, AvaloniaPropertyChangedEventArgs e) { if (e.Property == TopLevel.ClientSizeProperty) Place(); }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == IsVisibleProperty) Place(); }
    /// <summary>A size for a page that is never shown (for its picture).</summary>
    public void Size(double width, double height) { if (_h != 0 && !_attached) web_place(_h, 0, 0, width, height, 0, 0); }
    void Hide() { if (_h != 0 && _shown) { _shown = false; web_back(_h); web_place(_h, _at.X, _at.Y, Math.Max(1, _at.Width), Math.Max(1, _at.Height), _round, 0); } }
    void Place()
    {
        if (_h == 0) return; if (TopLevel.GetTopLevel(this) is not { } top || !IsEffectivelyVisible || Bounds.Width < 1 || Bounds.Height < 1) { Hide(); return; }
        if (!_attached && top.TryGetPlatformHandle() is IMacOSTopLevelPlatformHandle { NSView: not 0 } n) _attached = web_attach(_h, n.NSView) == 1;
        if (this.TranslatePoint(default, top) is not { } p) return; var r = new Rect(p, Bounds.Size); if (_shown && r == _at) return; _at = r; _shown = true; web_place(_h, r.X, r.Y, r.Width, r.Height, _round, 1);
    }
    /// <summary>The keyboard goes to the page / back to the app.</summary>
    public void FocusPage() { if (_h != 0) web_front(_h); } public void LeavePage() { if (_h != 0) web_back(_h); } public bool PageHasFocus => _h != 0 && web_focused(_h) == 1;
    protected override void OnGotFocus(FocusChangedEventArgs e) { base.OnGotFocus(e); FocusPage(); }

    public override void Render(DrawingContext c)
    {
        var r = new Rect(Bounds.Size); if (_picture is { } p) { c.DrawImage(p, new Rect(p.Size), r); return; }
        c.FillRectangle(Brushes.Transparent, r); if (!MacApp.Headless && _h != 0) c.Custom(new Hole(r, (float)_round));
    }
    /// <summary>Clears what the window painted here, so the page underneath shows.</summary>
    sealed class Hole(Rect r, float round) : ICustomDrawOperation
    {
        public Rect Bounds => r; public bool HitTest(Point p) => r.Contains(p); public bool Equals(ICustomDrawOperation? o) => o is Hole h && h.Bounds == r; public void Dispose() { }
        public void Render(ImmediateDrawingContext c) { if (c.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } f) return; using var l = f.Lease(); using var p = new SKPaint { BlendMode = SKBlendMode.Clear, IsAntialias = true }; l.SkCanvas.DrawRoundRect(new SKRect(0, 0, (float)r.Width, (float)r.Height), round, round, p); }
    }
    /// <summary>For checks (Drive.Pump calls it): lets WebKit work without a real window.</summary>
    public static void Pump() { if (_started) web_pump(); }

    // ── from WebKit ──
    static WebPane? Who(nint me) => me != 0 && GCHandle.FromIntPtr(me).Target is WebPane { _h: not 0 } p ? p : null;
    [UnmanagedCallersOnly] static byte* OnTell(nint me, int what, byte* a, byte* b, double n)
    {
        try { return Who(me) is { } p && p.On(what, Marshal.PtrToStringUTF8((nint)a), Marshal.PtrToStringUTF8((nint)b), n) is { } r ? Copy(r) : null; } catch (Exception e) { Log.Error("Web page: " + e.GetType().Name, e); return null; }
    }
    static byte* Copy(string s) { int n = Encoding.UTF8.GetByteCount(s); var p = (byte*)NativeMemory.Alloc((nuint)n + 1); Encoding.UTF8.GetBytes(s, new Span<byte>(p, n)); p[n] = 0; return p; }
    [UnmanagedCallersOnly] static void OnBytes(nint me, long id, void* d, long n) { try { if (Who(me) is { } p && p._bytes.Remove(id, out var f)) f(n > 0 ? new ReadOnlySpan<byte>(d, checked((int)n)).ToArray() : null); } catch (Exception e) { Log.Error("Web picture", e); } }
    [UnmanagedCallersOnly] static int OnFetch(nint me, byte* url, void** d, long* n, byte** mime)
    {
        try { if (OwnPagesOnlyWhereAllowed && Who(me) is not { ReadsOwnPages: true }) return 404; if (Pages?.Invoke(Marshal.PtrToStringUTF8((nint)url) ?? "") is not { } r) return 404; *d = NativeMemory.Alloc((nuint)Math.Max(1, r.Data.Length)); r.Data.CopyTo(new Span<byte>(*d, r.Data.Length)); *n = r.Data.Length; *mime = Copy(r.Mime); return 200; } catch (Exception e) { Log.Error("Own page", e); return 500; }
    }
    static WebSpot Spot(string? json)
    {
        try { if (json is null or "null") return new("", "", "", "", false); using var d = JsonDocument.Parse(json); var r = d.RootElement; string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : ""; return new(S("link"), S("image"), S("media"), S("text"), r.TryGetProperty("edit", out var e) && e.ValueKind == JsonValueKind.True); } catch (JsonException) { return new("", "", "", "", false); }
    }
    const string SpotScript = "addEventListener('contextmenu',e=>{const p=e.composedPath(),f=s=>p.find(x=>x.matches?.(s));const a=f('a[href]'),i=f('img'),m=f('video,audio');webkit.messageHandlers.arcContext.postMessage({link:a?String(a.href.baseVal??a.href):'',image:i?i.currentSrc||i.src:'',media:m?m.currentSrc||m.src:'',text:String(getSelection()).slice(0,20000),edit:!!f('input,textarea,[contenteditable=\"\"],[contenteditable=true]')})},true)";
    /// <summary>Turns on what <see cref="MenuItems"/> needs to know (a small script in every page).</summary>
    public void WatchMenu() => AddScript(SpotScript, allFrames: true);

    string? On(int what, string? a, string? b, double n)
    {
        long id = (long)n; WebAsk Asked(string kind, string text, string def = "", string site = "") => new(s => Answer(id, s)) { Kind = kind, Text = text, Default = def, Site = site };
        switch (what)
        {
            case 1: { var g = new WebGoing(a ?? "", b ?? ""); Going?.Invoke(g); return g.Cancel ? "no" : g.Save ? "save" : g.NoRules ? "norules" : null; }
            case 2: Url = a ?? ""; _picture?.Dispose(); _picture = null; Showing?.Invoke(Url); break;
            case 3: Shown?.Invoke(a ?? "", (int)n); break;
            case 4: Failed?.Invoke(a ?? "", b ?? "", (int)n); break;
            case 5: { int f = (int)n; var s = $"{a}\n{b}\n{f}"; if (s == _status) break; _status = s; Url = a ?? ""; Title = b ?? ""; Loading = (f & 1) != 0; CanGoBack = (f & 2) != 0; CanGoForward = (f & 4) != 0; Secure = (f & 8) != 0; Playing = (f & 16) != 0; Changed?.Invoke(); break; }
            case 6: Progress = n; Progressed?.Invoke(n); break;
            case 7: Message?.Invoke(a ?? "null", b ?? "", n != 0); break;
            case 8: { var z = (b ?? "").Split(' '); AskedSize = z.Length == 3 && int.TryParse(z[1], out var zw) && int.TryParse(z[2], out var zh) ? (zw, zh) : (0, 0); } return NewWindow?.Invoke(a ?? "", b?.StartsWith('1') == true) == true ? "popup" : "";
            case 9: { var p = new WebPane((nint)long.Parse(a!), this); if (Popup is null) p.Close(); else Popup(p); break; }
            case 10: CloseAsked?.Invoke(); break;
            case 11: { int i = b!.IndexOf('\n'); var q = Asked(b[..i], a ?? "", b[(i + 1)..], Url); if (Dialog is null) q.No(); else Dialog(q); break; }
            case 12: { var p = b!.Split('\n'); var q = Asked("login", p[^1], p[1], $"{p[0]}://{a}"); if (Login is null) q.No(); else Login(q); break; }
            case 13: { var q = Asked("permission", b ?? "", site: a ?? ""); if (Permission is null) q.No(); else Permission(q); break; }
            case 14: { var p = b!.Split('\n'); var d = new WebDownload { Pane = this, Id = id, Name = SafeName(a), Url = p[0], Size = long.TryParse(p[1], out var l) ? l : -1, Mime = p[2] }; if (Download is null) d.Cancel(); else { _downloads[id] = d; Download(d); } break; }
            case 15: if (_downloads.TryGetValue(id, out var held)) held.Hold(a); break;
            case 16: if (_downloads.Remove(id, out var w)) w.End(a); break;
            case 17: Gone?.Invoke(); break;
            case 18: return MenuItems is null ? null : string.Join('\n', MenuItems(Spot(a)).Select(i => i.Id.Length == 0 ? "-" : i.Id + "\t" + i.Title.Replace('\t', ' ').Replace('\n', ' ')));
            case 19: MenuChosen?.Invoke(a ?? "", Spot(b)); break;
            case 20: { bool on = n != 0; if (on != FullScreen) { FullScreen = on; FullScreenChanged?.Invoke(on); } break; }
            case 21: return TopLevel.GetTopLevel(this) is { } t && ReferenceEquals(t.InputHitTest(new Point(n, double.Parse(b!, System.Globalization.CultureInfo.InvariantCulture))), this) ? "page" : null;
            case 23: { var k = KeyOf(a ?? ""); return k != Key.None && Shortcut?.Invoke(k, (KeyModifiers)id) == true ? "yes" : null; }
            case 24: { var p = b!.Split(' ', 3); var m = new WebInside(s => Answer(id, s)) { Json = a ?? "null", Site = p[2], Main = p[1] != "0", FromUserScript = p[0] == "2" }; if (Inside is null) m.Reply(); else Inside(m); break; }
            case 25: Distrusted?.Invoke(a ?? "", b ?? ""); break;
            case 22: if (_answers.Remove(id, out var then)) then(a, b); break;
        }
        return null;
    }
    /// <summary>A download's name without anything that could leave its folder or hide.</summary>
    internal static string SafeName(string? s) { s = new string((s ?? "").Where(c => !char.IsControl(c) && c is not ('/' or ':' or '\\') && c is not (>= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069')).ToArray()).Trim().TrimStart('.'); return s.Length == 0 ? "Download" : s.Length > 200 ? s[..150] + Path.GetExtension(s)[..Math.Min(20, Path.GetExtension(s).Length)] : s; }

    [DllImport(Lib)] static extern void web_setup(delegate* unmanaged<nint, int, byte*, byte*, double, byte*> t, delegate* unmanaged<nint, long, void*, long, void> b, delegate* unmanaged<nint, byte*, void**, long*, byte**, int> f);
    [DllImport(Lib)] static extern nint web_new(nint me, int flags, [MarshalAs(UnmanagedType.LPUTF8Str)] string agent);
    [DllImport(Lib)] static extern nint web_beside(nint h, nint me, int flags, [MarshalAs(UnmanagedType.LPUTF8Str)] string agent);
    [DllImport(Lib)] static extern void web_adopt(nint h, nint me); [DllImport(Lib)] static extern void web_free(nint h); [DllImport(Lib)] static extern nint web_view(nint h); [DllImport(Lib)] static extern int web_attach(nint h, nint app);
    [DllImport(Lib)] static extern void web_place(nint h, double x, double y, double w, double ht, double round, int shown); [DllImport(Lib)] static extern void web_front(nint h); [DllImport(Lib)] static extern void web_back(nint h); [DllImport(Lib)] static extern int web_focused(nint h);
    [DllImport(Lib)] static extern int web_go(nint h, [MarshalAs(UnmanagedType.LPUTF8Str)] string url, [MarshalAs(UnmanagedType.LPUTF8Str)] string? from); [DllImport(Lib)] static extern void web_html(nint h, [MarshalAs(UnmanagedType.LPUTF8Str)] string html, [MarshalAs(UnmanagedType.LPUTF8Str)] string? at);
    [DllImport(Lib)] static extern void web_do(nint h, int what); [DllImport(Lib)] static extern void web_set(nint h, int what, double n); [DllImport(Lib)] static extern void web_script(nint h, [MarshalAs(UnmanagedType.LPUTF8Str)] string js, int all, int end); [DllImport(Lib)] static extern void web_scripts_clear(nint h);
    [DllImport(Lib)] static extern void web_run(nint h, [MarshalAs(UnmanagedType.LPUTF8Str)] string js, int inside, long id); [DllImport(Lib)] static extern void web_answer(nint h, long id, [MarshalAs(UnmanagedType.LPUTF8Str)] string? text);
    [DllImport(Lib)] static extern void web_picture(nint h, double width, long id); [DllImport(Lib)] static extern void web_pdf(nint h, long id); [DllImport(Lib)] static extern void web_find(nint h, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, int back, int exact, long id);
    [DllImport(Lib)] static extern void web_download(nint h, [MarshalAs(UnmanagedType.LPUTF8Str)] string url); [DllImport(Lib)] static extern int web_download_at(nint h, long id, long* got, long* all); [DllImport(Lib)] static extern void web_download_stop(nint h, long id);
    [DllImport(Lib)] static extern void web_rules(nint h, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string? json, long id); [DllImport(Lib)] static extern void web_rules_clear(nint h); [DllImport(Lib)] static extern void web_rules_forget([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] static extern void web_forget(nint h, int kinds, double since, long id); [DllImport(Lib)] static extern void web_pump(); [DllImport(Lib)] static extern void web_extensions(nint controller); [DllImport(Lib)] static extern void web_script_in(nint h, [MarshalAs(UnmanagedType.LPUTF8Str)] string js, int all, int end, int world); [DllImport(Lib)] static extern void web_accept([MarshalAs(UnmanagedType.LPUTF8Str)] string key); [DllImport(Lib)] static extern nint web_certificate(nint h); [DllImport(Lib)] static extern void web_text_free(nint s);
    [DllImport(Lib)] static extern void web_state(nint h, long id); [DllImport(Lib)] static extern int web_state_set(nint h, byte* d, long n); [DllImport(Lib)] static extern void web_download_pause(nint h, long id); [DllImport(Lib)] static extern int web_download_resume(nint h, long id); [DllImport(Lib)] static extern void web_download_forget(nint h, long id); [DllImport(Lib)] static extern void web_source(nint h, long id); [DllImport(Lib)] static extern void web_archive(nint h, long id);
    [DllImport(Lib)] static extern void web_forget_site(nint h, [MarshalAs(UnmanagedType.LPUTF8Str)] string host, long id); [DllImport(Lib)] static extern void web_inspect(nint h); [DllImport(Lib)] static extern int web_act([MarshalAs(UnmanagedType.LPUTF8Str)] string what); [DllImport(Lib)] static extern int web_quarantine([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string? url, [MarshalAs(UnmanagedType.LPUTF8Str)] string? page);
    [DllImport(Lib)] static extern void web_where(long id, delegate* unmanaged<long, double, double, double, byte*, void> say); [DllImport(Lib)] static extern int web_is_default([MarshalAs(UnmanagedType.LPUTF8Str)] string scheme); [DllImport(Lib)] static extern void web_make_default([MarshalAs(UnmanagedType.LPUTF8Str)] string scheme);
    [DllImport(Lib)] static extern int web_probe(nint app, double x, double y);
    /// <summary>For live tests: whether a click there would reach the page.</summary>
    public bool Probe(double x, double y) => TopLevel.GetTopLevel(this)?.TryGetPlatformHandle() is IMacOSTopLevelPlatformHandle { NSView: not 0 } n && web_probe(n.NSView, x, y) == 1;
}

public sealed partial class WebPane // (C# doesn't wait inside unsafe code)
{
    /// <summary>Deletes such a store (after its panels have closed).</summary>
    public static async Task DropStore(Guid store) { if (!StoresAvailable || !Available || MacApp.Headless) return; await Task.Delay(1500); Start(); web_store_drop(store.ToString("D").ToUpperInvariant()); }
    /// <summary>For checks: puts a picture of the page as it is now into the pane.</summary>
    public async Task Draw() { if (await Picture() is not { } d) return; using var m = new MemoryStream(d); _picture?.Dispose(); _picture = new Bitmap(m); InvalidateVisual(); }
}
