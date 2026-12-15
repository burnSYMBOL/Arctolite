using System.Text.Json;
using System.Text.Json.Serialization;

namespace Arctolite.Core.Apps.Edges;

/// <summary>The keys of the actions Arctolite Edges registers (saved in settings, so they never change).</summary>
public static class EdgeActions
{
    public const string Start = "sys.start", TaskView = "sys.taskview", Desktop = "sys.desktop", QuickSettings = "sys.quicksettings",
        Notifications = "sys.notifications", Search = "sys.search", Snip = "capture.snip", Back = "sys.back", PreviousApp = "sys.prevapp",
        Minimize = "win.minimize", Close = "win.close", Maximize = "win.maximize", Lock = "sys.lock", Sleep = "sys.sleep",
        VolumeUp = "media.volup", VolumeDown = "media.voldown", Mute = "media.mute", Brighter = "display.brighter", Dimmer = "display.dimmer",
        PlayPause = "media.playpause", Next = "media.next", Previous = "media.prev", Settings = "sys.settings",
        Center = "arctolite.center", Launcher = "arctolite.launcher",
        Orbit = "edges.orbit", GesturePad = "edges.gesturepad", AssistToggle = "edges.assist", Hub = "edges.hub", AssistPanel = "edges.assistpanel";

    /// <summary>
    /// 3.21: volume and brightness as sliders. On a swipe or slide, the level follows the finger along the edge for as
    /// long as it stays down; on a tap, a hold or from a menu, a slider card opens.
    /// </summary>
    public const string VolumeSlider = "media.volslider", BrightnessSlider = "display.brightslider";

    /// <summary>3.16: Task Manager, Ctrl+Alt+Delete (or Arctolite's security options) and Arctolite's own Task view (the window switcher).</summary>
    public const string TaskManager = "sys.taskmgr", CtrlAltDel = "sys.ctrlaltdel", ArctoliteTaskView = "arctolite.taskview";

    /// <summary>Arctolite's AI island (registered by the AI island, not by Edges).</summary>
    public const string AIIsland = "ai.island";

    /// <summary>Registered by the keyboard and dictation feature (not by Edges itself).</summary>
    public const string Keyboard = "keyboard.show", Dictation = "dictation.toggle";
}

/// <summary>One edge handle.</summary>
public sealed class HandleConfig
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public EdgeSide Side { get; set; } = EdgeSide.Right;
    /// <summary>"primary", "all" or a display's device name ("\\.\DISPLAY2").</summary>
    public string Monitor { get; set; } = "primary";
    /// <summary>Where the middle of the handle is along the edge (0–100 %).</summary>
    public double Position { get; set; } = 50;
    /// <summary>Length as a share of the edge (5–100 %).</summary>
    public double Length { get; set; } = 100;
    /// <summary>The visible bar's thickness (DIPs, 2–12).</summary>
    public double Thickness { get; set; } = 8.5;
    /// <summary>The touch area's width (DIPs, 6–40): wider is easier to hit but covers more of the app underneath.</summary>
    public double TouchWidth { get; set; } = 27;
    /// <summary>
    /// Gap from the screen edge (DIPs, 0–24). 3.21: 0 by default. A gap gave a swipe starting at the very edge to the app
    /// there (its scroll bar, a window's resize border) instead of the handle, because Windows gives a touch to the window
    /// under its first point.
    /// </summary>
    public double Inset { get; set; } = 0;
    /// <summary>"#RRGGBB".</summary>
    public string Color { get; set; } = "#FFFFFF";
    /// <summary>0–1 (0 = invisible: the touch area still works).</summary>
    public double Opacity { get; set; }
    /// <summary>
    /// 0–1: how visible the bar is while it's being touched (fades in on touch-down, stays during the gesture and fades
    /// back to <see cref="Opacity"/> shortly after letting go; see <see cref="HandleOpacity"/>). Never below
    /// <see cref="Opacity"/> while touched. Version 4 on; older settings get <see cref="HandleOpacity.DefaultInteraction"/>.
    /// </summary>
    public double InteractionOpacity { get; set; } = HandleOpacity.DefaultInteraction;
    /// <summary>Steps aside while a game runs in exclusive full screen (Arctolite's own windows and the launcher never count).</summary>
    public bool AutoHideFullScreen { get; set; }
    /// <summary>Shapes drawn from this handle run Arctolite Gestures (only while Gestures itself is on: <see cref="EdgesConfig.DrawingOn"/>).</summary>
    public bool DrawGestures { get; set; } = true;
    /// <summary>
    /// Touch and pen only: the mouse passes through to the app underneath (the top and bottom bands, which lie over
    /// title bars and tabs). A touch tap with nothing set for it is passed on to the app as a click.
    /// </summary>
    public bool TouchOnly { get; set; }
    /// <summary>
    /// Sliding along the handle sets volume or brightness continuously (live, proportional to the distance) when the
    /// slides are set to volume or brightness, instead of one step per slide.
    /// </summary>
    public bool ContinuousSlides { get; set; } = true;
    /// <summary>Gesture name (<see cref="EdgeGesture"/>) → action key.</summary>
    public Dictionary<string, string> Actions { get; set; } = new();

    public string? ActionFor(EdgeGesture g) => Actions.TryGetValue(g.ToString(), out var a) && !string.IsNullOrWhiteSpace(a) ? a : null;
    public void SetAction(EdgeGesture g, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) Actions.Remove(g.ToString());
        else Actions[g.ToString()] = key;
    }
}

/// <summary>A drawn gesture → action.</summary>
public sealed class GestureBinding
{
    /// <summary>A built-in shape (<see cref="BuiltInGestures"/>) or a custom gesture's name.</summary>
    public string Gesture { get; set; } = "";
    public string Action { get; set; } = "";
}

/// <summary>A gesture the user recorded: one or more samples, each a flat list of x, y, stroke triples.</summary>
public sealed class CustomGesture
{
    public string Name { get; set; } = "";
    public List<double[]> Samples { get; set; } = new();

    public static double[] Pack(IReadOnlyList<StrokePoint> pts)
    {
        var a = new double[pts.Count * 3];
        for (int i = 0; i < pts.Count; i++) { a[i * 3] = Math.Round(pts[i].X, 2); a[i * 3 + 1] = Math.Round(pts[i].Y, 2); a[i * 3 + 2] = pts[i].Stroke; }
        return a;
    }

    public static StrokePoint[] Unpack(double[]? a)
    {
        if (a is null || a.Length < 6) return Array.Empty<StrokePoint>();
        var pts = new StrokePoint[a.Length / 3];
        for (int i = 0; i < pts.Length; i++) pts[i] = new StrokePoint(a[i * 3], a[i * 3 + 1], (int)a[i * 3 + 2]);
        return pts;
    }
}

public sealed class GestureSettings
{
    /// <summary>Off by default (version 3 on). Off also switches off drawing from the edge handles.</summary>
    public bool Enabled { get; set; }
    /// <summary>0 = forgiving … 1 = strict.</summary>
    public double Strictness { get; set; } = 0.5;
    public List<GestureBinding> Bindings { get; set; } = new();
    public List<CustomGesture> Custom { get; set; } = new();
}

public sealed class AssistSettings
{
    /// <summary>Off by default (version 2 on): the floating button is something you ask for.</summary>
    public bool Enabled { get; set; }
    /// <summary>The button's size (DIPs, 44–80).</summary>
    public double Size { get; set; } = 58;
    /// <summary>How visible it is when idle (0.15–1).</summary>
    public double IdleOpacity { get; set; } = 0.35;
    /// <summary>Seconds before it fades.</summary>
    public double FadeAfter { get; set; } = 3;
    public bool LongPressOrbit { get; set; } = true;
    public bool AvoidCaret { get; set; } = true;
    public bool HideInFullScreen { get; set; } = true;
    /// <summary>
    /// Every action in the menu, page after page (what versions before <see cref="Pages"/> read; kept matching it by
    /// <see cref="AssistLayout.Normalize"/>).
    /// </summary>
    public List<string> Actions { get; set; } = new();
    /// <summary>The menu's pages and what's on each, in order (see <see cref="AssistLayout"/>). Null in older settings: made from <see cref="Actions"/>.</summary>
    public List<List<string>>? Pages { get; set; }
    /// <summary>The button's spot on each display (by device name).</summary>
    public Dictionary<string, AssistSpot> Spots { get; set; } = new();
    /// <summary>The display it's on ("" = the primary one).</summary>
    public string Monitor { get; set; } = "";
}

public sealed class OrbitSlice
{
    public string Action { get; set; } = "";
    /// <summary>Optional second ring (up to 6 actions) shown when you rest on this slice.</summary>
    public List<string> Children { get; set; } = new();
}

public sealed class OrbitSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>"Ctrl+Alt+Space", "Off"…</summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+O"; // Ctrl+Alt+Space is Arctolite Launch's own shortcut
    /// <summary>Ring radius (DIPs, 90–170).</summary>
    public double Radius { get; set; } = 118;
    public bool ShowLabels { get; set; } = true;
    public List<OrbitSlice> Slices { get; set; } = new();
}

/// <summary>
/// Arctolite Edges' settings (settings.json in its data folder, shared by Arctolite Launch and ArctoliteEdges.exe).
/// Loading always goes through <see cref="EdgesConfigStore.Parse"/>, which fills in and repairs anything missing.
/// </summary>
public sealed class EdgesConfig
{
    /// <summary>
    /// 2: Assist became off by default (and was switched off once for everyone, see <see cref="EdgesConfigStore.Migrate"/>).
    /// 3: drawn gestures off by default; invisible full-length handles (also over the launcher and full-screen
    /// Arctolite windows); new right/left actions; top (Arctolite Center) and bottom (Task view) edges; new Orbit ring.
    /// 4: each handle's interaction opacity (shown while it's touched), 15 % for everyone.
    /// </summary>
    public const int CurrentVersion = 6;

    public int Version { get; set; }
    /// <summary>The master switch for handles, Assist and Orbit's hotkey.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Hide the handles while Arctolite's home is on screen (off by default from version 3: edges work everywhere).</summary>
    public bool HideWhileLauncherOpen { get; set; }
    public List<HandleConfig> Handles { get; set; } = new();
    public GestureSettings Gestures { get; set; } = new();
    public AssistSettings Assist { get; set; } = new();
    public OrbitSettings Orbit { get; set; } = new();
    /// <summary>Gestures that do something else in one app (Reader turns pages, Player seeks…). Missing in older settings: defaults.</summary>
    public AppGestureSettings Apps { get; set; } = new();

    /// <summary>Settings this version doesn't know (from a newer version): kept as they are when saving.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Whether shapes drawn from this handle run gestures: Gestures on, and drawing on for the handle.</summary>
    public bool DrawingOn(HandleConfig h) => Gestures?.Enabled == true && h.DrawGestures;

    /// <summary>The settings a new user starts with.</summary>
    public static EdgesConfig CreateDefault()
    {
        var c = new EdgesConfig { Version = CurrentVersion };
        c.Handles.Add(DefaultRight());
        c.Handles.Add(DefaultLeft());
        c.Handles.Add(DefaultTop());
        c.Handles.Add(DefaultBottom());
        c.Gestures.Bindings.AddRange(DefaultBindings());
        c.Assist.Actions.AddRange(DefaultAssistActions);
        AssistLayout.Normalize(c.Assist);
        c.Orbit.Slices.AddRange(DefaultOrbit());
        return c;
    }

    /// <summary>
    /// The right edge: swipe in → Arctolite, swipe in and hold → Start, long swipe → Arctolite's Task view, slide
    /// along → volume (continuous), touch and hold → Orbit. Two-finger swipes, taps and double taps do nothing.
    /// </summary>
    public static HandleConfig DefaultRight()
    {
        // Touch and pen only: an invisible, full-height strip must not take the mouse (scroll bars, window edges).
        // 3.21.1: off by default for now (left, top and bottom are on); switch it on in Edges › Handles.
        var h = new HandleConfig { Id = "right", Name = "Right edge", Side = EdgeSide.Right, TouchOnly = true, Enabled = false };
        foreach (var (g, a) in DefaultRightActions) h.SetAction(g, a);
        return h;
    }

    /// <summary>
    /// The left edge: tap → AI island, slide along → brightness (continuous), touch and hold → Orbit; swipe in → Back,
    /// swipe in and hold → previous app, long swipe → Task View. Double taps and two-finger swipes do nothing.
    /// </summary>
    public static HandleConfig DefaultLeft()
    {
        var h = new HandleConfig { Id = "left", Name = "Left edge", Side = EdgeSide.Left, TouchOnly = true };
        foreach (var (g, a) in DefaultLeftActions) h.SetAction(g, a);
        return h;
    }

    /// <summary>The top edge: an invisible band, touch and pen only; swipe down → Arctolite Center.</summary>
    public static HandleConfig DefaultTop()
    {
        var h = new HandleConfig { Id = "top", Name = "Top edge (Arctolite Center)", Side = EdgeSide.Top, TouchOnly = true, DrawGestures = false };
        h.SetAction(EdgeGesture.SwipeIn, EdgeActions.Center);
        h.SetAction(EdgeGesture.SwipeInHold, EdgeActions.Center);
        h.SetAction(EdgeGesture.LongSwipe, EdgeActions.Center);
        return h;
    }

    /// <summary>The bottom edge: an invisible band at the screen's bottom edge (over the taskbar: <see cref="HandleGeometry.AtScreenEdge"/>), touch and pen only; swipe up → Arctolite's Task view.</summary>
    public static HandleConfig DefaultBottom()
    {
        var h = new HandleConfig { Id = "bottom", Name = "Bottom edge (Task view)", Side = EdgeSide.Bottom, TouchOnly = true, DrawGestures = false };
        h.SetAction(EdgeGesture.SwipeIn, EdgeActions.ArctoliteTaskView);
        h.SetAction(EdgeGesture.SwipeInHold, EdgeActions.ArctoliteTaskView);
        h.SetAction(EdgeGesture.LongSwipe, EdgeActions.ArctoliteTaskView);
        return h;
    }

    public static readonly IReadOnlyList<(EdgeGesture, string)> DefaultRightActions = new[]
    {
        (EdgeGesture.SwipeIn, EdgeActions.Launcher),
        (EdgeGesture.SwipeInHold, EdgeActions.Start),
        (EdgeGesture.LongSwipe, EdgeActions.ArctoliteTaskView),
        (EdgeGesture.SlideUp, EdgeActions.VolumeUp),
        (EdgeGesture.SlideDown, EdgeActions.VolumeDown),
        (EdgeGesture.Hold, EdgeActions.Orbit),
    };

    public static readonly IReadOnlyList<(EdgeGesture, string)> DefaultLeftActions = new[]
    {
        (EdgeGesture.Tap, EdgeActions.AIIsland),
        (EdgeGesture.SwipeIn, EdgeActions.Back),
        (EdgeGesture.SwipeInHold, EdgeActions.PreviousApp),
        (EdgeGesture.LongSwipe, EdgeActions.TaskView),
        (EdgeGesture.SlideUp, EdgeActions.Brighter),
        (EdgeGesture.SlideDown, EdgeActions.Dimmer),
        (EdgeGesture.Hold, EdgeActions.Orbit),
    };

    /// <summary>The right and left handles' actions before version 3 (what the migration recognises as "still the default").</summary>
    public static readonly IReadOnlyDictionary<EdgeGesture, string> V2RightActions = new Dictionary<EdgeGesture, string>
    {
        [EdgeGesture.SwipeIn] = EdgeActions.Keyboard, [EdgeGesture.SwipeInHold] = EdgeActions.Dictation, [EdgeGesture.LongSwipe] = EdgeActions.GesturePad,
        [EdgeGesture.SlideUp] = EdgeActions.VolumeUp, [EdgeGesture.SlideDown] = EdgeActions.VolumeDown, [EdgeGesture.DoubleTap] = EdgeActions.Snip,
        [EdgeGesture.Hold] = EdgeActions.Orbit, [EdgeGesture.TwoFingerSwipe] = EdgeActions.TaskView,
    };

    public static readonly IReadOnlyDictionary<EdgeGesture, string> V2LeftActions = new Dictionary<EdgeGesture, string>
    {
        [EdgeGesture.SwipeIn] = EdgeActions.Back, [EdgeGesture.SwipeInHold] = EdgeActions.PreviousApp, [EdgeGesture.LongSwipe] = EdgeActions.TaskView,
        [EdgeGesture.SlideUp] = EdgeActions.Brighter, [EdgeGesture.SlideDown] = EdgeActions.Dimmer, [EdgeGesture.DoubleTap] = EdgeActions.Desktop,
        [EdgeGesture.Hold] = EdgeActions.Orbit, [EdgeGesture.TwoFingerSwipe] = EdgeActions.Launcher,
    };

    public static IEnumerable<GestureBinding> DefaultBindings() => new[]
    {
        new GestureBinding { Gesture = BuiltInGestures.C, Action = "app:calendar" },
        new GestureBinding { Gesture = BuiltInGestures.M, Action = "app:maps" },
        new GestureBinding { Gesture = BuiltInGestures.W, Action = "app:weather" },
        new GestureBinding { Gesture = BuiltInGestures.S, Action = EdgeActions.Search },
        new GestureBinding { Gesture = BuiltInGestures.Circle, Action = EdgeActions.Orbit },
        new GestureBinding { Gesture = BuiltInGestures.Zigzag, Action = EdgeActions.Snip },
        new GestureBinding { Gesture = BuiltInGestures.Caret, Action = EdgeActions.TaskView },
        new GestureBinding { Gesture = BuiltInGestures.V, Action = EdgeActions.Desktop },
        new GestureBinding { Gesture = BuiltInGestures.ArrowRight, Action = EdgeActions.Next },
        new GestureBinding { Gesture = BuiltInGestures.ArrowLeft, Action = EdgeActions.Previous },
        new GestureBinding { Gesture = BuiltInGestures.Check, Action = EdgeActions.PlayPause },
        new GestureBinding { Gesture = BuiltInGestures.X, Action = EdgeActions.Close },
    };

    public static readonly IReadOnlyList<string> DefaultAssistActions = new[]
    {
        EdgeActions.Start, EdgeActions.TaskView, EdgeActions.Desktop,
        EdgeActions.Keyboard, EdgeActions.Snip, EdgeActions.Center,
        EdgeActions.Back, EdgeActions.Lock, EdgeActions.Launcher,
        EdgeActions.VolumeUp, EdgeActions.VolumeDown, EdgeActions.Mute,
        EdgeActions.PlayPause, EdgeActions.Brighter, EdgeActions.Dimmer,
        EdgeActions.Notifications, EdgeActions.QuickSettings, EdgeActions.Settings,
    };

    /// <summary>Orbit's ring: Task Manager, Arctolite's Task view and Ctrl+Alt+Delete took Screenshot, Play/Pause (media) and Arctolite Center's places in version 3.</summary>
    public static IEnumerable<OrbitSlice> DefaultOrbit() => new[]
    {
        new OrbitSlice { Action = EdgeActions.Start },
        new OrbitSlice { Action = EdgeActions.TaskView },
        new OrbitSlice { Action = EdgeActions.Keyboard, Children = new() { EdgeActions.Dictation } },
        new OrbitSlice { Action = EdgeActions.TaskManager },
        new OrbitSlice { Action = EdgeActions.ArctoliteTaskView },
        new OrbitSlice { Action = EdgeActions.CtrlAltDel },
        new OrbitSlice { Action = EdgeActions.Desktop },
        new OrbitSlice { Action = EdgeActions.Launcher },
    };

    /// <summary>The ring before version 3 (the slices' actions, in order).</summary>
    public static readonly IReadOnlyList<string> V2OrbitActions = new[]
    {
        EdgeActions.Start, EdgeActions.TaskView, EdgeActions.Keyboard, EdgeActions.Snip, EdgeActions.PlayPause, EdgeActions.Center, EdgeActions.Desktop, EdgeActions.Launcher,
    };
}

/// <summary>Reads, repairs and writes <see cref="EdgesConfig"/> (pure: strings in, strings out).</summary>
public static class EdgesConfigStore
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public const int MaxHandles = 16, MinSlices = 2, MaxSlices = 8, MaxChildren = 6, MaxAssistActions = AssistLayout.MaxPages * AssistLayout.PerPage;

    /// <summary>
    /// Settings from JSON (a missing, empty or broken file gives the defaults), migrated to
    /// <see cref="EdgesConfig.CurrentVersion"/> and repaired. <paramref name="notes"/> lists what was changed.
    /// </summary>
    public static EdgesConfig Parse(string? json, List<string>? notes = null)
    {
        notes ??= new List<string>();
        if (string.IsNullOrWhiteSpace(json)) { notes.Add("new"); return EdgesConfig.CreateDefault(); }
        EdgesConfig? c;
        try { c = JsonSerializer.Deserialize<EdgesConfig>(json, Json); }
        catch (JsonException) { notes.Add("unreadable: defaults"); return EdgesConfig.CreateDefault(); }
        if (c is null) { notes.Add("empty: defaults"); return EdgesConfig.CreateDefault(); }
        Migrate(c, notes);
        return c;
    }

    public static string Serialize(EdgesConfig c) => JsonSerializer.Serialize(c, Json);

    /// <summary>Brings older (or hand-edited) settings up to date and clamps every value into its range.</summary>
    public static void Migrate(EdgesConfig c, List<string>? notes = null)
    {
        notes ??= new List<string>();
        int from = c.Version;
        if (from > EdgesConfig.CurrentVersion) notes.Add($"from a newer version ({from}): kept");
        if (from <= 0)
        {
            // Unversioned (hand-written or from an import): anything left out gets the defaults.
            var d = EdgesConfig.CreateDefault();
            if (c.Handles is null || c.Handles.Count == 0) { c.Handles = d.Handles; notes.Add("handles: defaults"); }
            if (c.Gestures?.Bindings is null || c.Gestures.Bindings.Count == 0) { (c.Gestures ??= new()).Bindings = d.Gestures.Bindings; notes.Add("gestures: defaults"); }
            if (c.Assist?.Actions is null || c.Assist.Actions.Count == 0) { (c.Assist ??= new()).Actions = d.Assist.Actions; notes.Add("assist: defaults"); }
            if (c.Orbit?.Slices is null || c.Orbit.Slices.Count == 0) { (c.Orbit ??= new()).Slices = d.Orbit.Slices; notes.Add("orbit: defaults"); }
        }
        if (from < 2)
        {
            // Assist used to be on by default, and the file doesn't say whether it was switched on on purpose: as
            // asked, it's switched off once. Anyone who wants it turns it back on (Edges › Assist, or the Launch tile).
            (c.Assist ??= new()).Enabled = false;
            notes.Add("assist: off by default");
        }
        if (from < 3) MigrateTo3(c, notes);
        if (from < 4) MigrateTo4(c, from, notes);
        if (from < 5) MigrateTo5(c, notes);
        if (from < 6) MigrateTo6(c, notes);
        if (c.Version < EdgesConfig.CurrentVersion) c.Version = EdgesConfig.CurrentVersion;
        Repair(c, notes);
    }

    /// <summary>
    /// Version 5 (3.21): handles touch the screen's edge. The old default 3 DIP gap (where it was still the default) goes
    /// to 0: a swipe starting in the gap went to the app underneath (the right edge's scroll bars, the bottom edge's
    /// resize borders), which was most of "half the time they don't work".
    /// </summary>
    static void MigrateTo5(EdgesConfig c, List<string> notes)
    {
        foreach (var h in c.Handles ?? new())
        {
            if (h is null || h.Inset != 3) continue;
            h.Inset = 0;
            notes.Add($"{h.Id} handle: no gap at the edge");
        }
    }

    /// <summary>Version 6 (3.21.1): the right edge handle is off by default for now: switched off once (it can be switched back on).</summary>
    static void MigrateTo6(EdgesConfig c, List<string> notes)
    {
        foreach (var h in c.Handles ?? new())
        {
            if (h is null || h.Id != "right" || !h.Enabled) continue;
            h.Enabled = false;
            notes.Add("right handle: off by default");
        }
    }

    // The version 2 defaults of a handle's look.
    const double V2Length = 26, V2Thickness = 4, V2TouchWidth = 14, V2Opacity = 0.35;

    /// <summary>
    /// The "version" a settings file was written with (0: none), or -1 when it can't be read. Used to write a migrated
    /// file back once, so the migration doesn't run again at every start.
    /// </summary>
    public static int FileVersion(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return -1;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return -1;
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Name.Equals("version", StringComparison.OrdinalIgnoreCase))
                    return p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out var v) ? v : 0;
            return 0;
        }
        catch (JsonException) { return -1; }
    }

    /// <summary>
    /// Version 3, once for everyone (changes made afterwards are kept): drawn gestures off; handles also over the
    /// launcher and Arctolite's full-screen windows; the right and left handles invisible, full length, 8.5 px bar and
    /// 27 px touch area (each only where it was still the version 2 default; invisible ones touch and pen only), with the new actions wherever a gesture still had its old default; the top (Arctolite Center)
    /// and bottom (Task view) edges added; Orbit's new ring if it was still the old default ring.
    /// </summary>
    static void MigrateTo3(EdgesConfig c, List<string> notes)
    {
        (c.Gestures ??= new()).Enabled = false;
        c.HideWhileLauncherOpen = false;
        c.Handles ??= new();
        foreach (var h in c.Handles)
        {
            if (h is null) continue;
            var (oldActions, newActions) = h.Id switch
            {
                "right" => (EdgesConfig.V2RightActions, EdgesConfig.DefaultRightActions),
                "left" => (EdgesConfig.V2LeftActions, EdgesConfig.DefaultLeftActions),
                _ => (null, null),
            };
            if (oldActions is null || newActions is null) continue;
            // The look changes only where it was still the old default (a handle the user resized, moved or made
            // more visible keeps that).
            if (h.Length == V2Length) h.Length = 100;
            if (h.Thickness == V2Thickness) h.Thickness = 8.5;
            if (h.TouchWidth == V2TouchWidth) h.TouchWidth = 27;
            if (h.Opacity == V2Opacity) h.Opacity = 0;
            h.AutoHideFullScreen = false;
            h.ContinuousSlides = true;
            // An invisible handle lets the mouse through (it would otherwise eat clicks and drags on scroll bars).
            if (h.Opacity <= 0) h.TouchOnly = true;
            h.Actions ??= new();
            var wanted = newActions.ToDictionary(x => x.Item1, x => x.Item2);
            foreach (var g in SwipeClassifier.Mappable)
            {
                var cur = h.ActionFor(g);
                bool wasDefault = oldActions.TryGetValue(g, out var old) ? cur == old : cur is null;
                if (wasDefault) h.SetAction(g, wanted.TryGetValue(g, out var a) ? a : null);
            }
            notes.Add($"{h.Id} handle: version 3 defaults");
        }
        if (!c.Handles.Any(h => h?.Id == "top")) { c.Handles.Add(EdgesConfig.DefaultTop()); notes.Add("top edge added"); }
        if (!c.Handles.Any(h => h?.Id == "bottom")) { c.Handles.Add(EdgesConfig.DefaultBottom()); notes.Add("bottom edge added"); }
        var o = c.Orbit ??= new();
        if (o.Slices is { } sl && sl.Select(s => s?.Action ?? "").SequenceEqual(EdgesConfig.V2OrbitActions))
        {
            var fresh = EdgesConfig.DefaultOrbit().ToList();
            for (int i = 0; i < sl.Count; i++)
                if (sl[i].Action is EdgeActions.Snip or EdgeActions.PlayPause or EdgeActions.Center) sl[i] = fresh[i];
            notes.Add("orbit: version 3 ring");
        }
    }

    /// <summary>
    /// Version 4: every handle shows at 15 % while it's touched (its resting opacity is left as it was). Versions 1–3
    /// never had the field, so they all get 15 %; an unversioned file (hand-written, imported) that does carry a usable
    /// value keeps it.
    /// </summary>
    static void MigrateTo4(EdgesConfig c, int from, List<string> notes)
    {
        if (c.Handles is null) return;
        foreach (var h in c.Handles)
        {
            if (h is null) continue;
            bool usable = double.IsFinite(h.InteractionOpacity) && h.InteractionOpacity is >= 0 and <= 1;
            if (from > 0 || !usable) h.InteractionOpacity = HandleOpacity.DefaultInteraction;
        }
        notes.Add("handles: interaction opacity 15 %");
    }

    static void Repair(EdgesConfig c, List<string> notes)
    {
        c.Handles ??= new();
        c.Gestures ??= new();
        c.Assist ??= new();
        c.Orbit ??= new();
        c.Apps = AppGestures.Repair(c.Apps, notes);
        c.Handles.RemoveAll(h => h is null);
        if (c.Handles.Count > MaxHandles) { c.Handles.RemoveRange(MaxHandles, c.Handles.Count - MaxHandles); notes.Add("too many handles"); }
        var ids = new HashSet<string>();
        int n = 0;
        foreach (var h in c.Handles)
        {
            n++;
            if (string.IsNullOrWhiteSpace(h.Id) || !ids.Add(h.Id))
            {
                string id;
                int k = n;
                do id = "h" + k++; while (!ids.Add(id));
                h.Id = id;
                notes.Add("handle id fixed");
            }
            if (!Enum.IsDefined(h.Side)) h.Side = EdgeSide.Right;
            h.Name = string.IsNullOrWhiteSpace(h.Name) ? h.Side + " edge" : h.Name.Trim();
            h.Monitor = string.IsNullOrWhiteSpace(h.Monitor) ? "primary" : h.Monitor.Trim();
            h.Position = Clamp(h.Position, 0, 100, 50);
            h.Length = Clamp(h.Length, 5, 100, 100);
            h.Thickness = Clamp(h.Thickness, 2, 12, 8.5);
            h.TouchWidth = Clamp(h.TouchWidth, 6, 40, 27);
            h.Inset = Clamp(h.Inset, 0, 24, 0);
            h.Opacity = Clamp(h.Opacity, 0, 1, 0);
            h.InteractionOpacity = Clamp(h.InteractionOpacity, 0, 1, HandleOpacity.DefaultInteraction);
            h.Color = NormalizeColor(h.Color) ?? "#FFFFFF";
            h.Actions ??= new();
            // Only gestures this version knows; unknown ones are dropped unless the file came from a newer version.
            if (c.Version <= EdgesConfig.CurrentVersion)
                foreach (var key in h.Actions.Keys.ToList())
                    if (!Enum.TryParse<EdgeGesture>(key, true, out var g) || g is EdgeGesture.None or EdgeGesture.Draw || string.IsNullOrWhiteSpace(h.Actions[key]))
                        h.Actions.Remove(key);
                    else if (key != g.ToString()) { var v = h.Actions[key]; h.Actions.Remove(key); h.Actions[g.ToString()] = v; }
        }

        var gs = c.Gestures;
        gs.Strictness = Clamp(gs.Strictness, 0, 1, 0.5);
        gs.Bindings ??= new();
        gs.Custom ??= new();
        gs.Custom.RemoveAll(x => x is null || string.IsNullOrWhiteSpace(x.Name));
        foreach (var cg in gs.Custom)
        {
            cg.Name = cg.Name.Trim();
            cg.Samples = (cg.Samples ?? new()).Where(s => s is { Length: >= 6 } && s.Length % 3 == 0 && s.All(double.IsFinite)).Take(5).ToList();
        }
        gs.Custom.RemoveAll(x => x.Samples.Count == 0);
        // One binding per gesture (the first wins).
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        gs.Bindings = gs.Bindings.Where(b => b is not null && !string.IsNullOrWhiteSpace(b.Gesture) && seen.Add(b.Gesture.Trim())).ToList();
        foreach (var b in gs.Bindings) { b.Gesture = b.Gesture.Trim(); b.Action ??= ""; }

        var a = c.Assist;
        a.Size = Clamp(a.Size, 44, 80, 58);
        a.IdleOpacity = Clamp(a.IdleOpacity, 0.15, 1, 0.35);
        a.FadeAfter = Clamp(a.FadeAfter, 1, 30, 3);
        a.Actions = (a.Actions ?? new()).Select(x => x ?? "").Take(MaxAssistActions).ToList();
        AssistLayout.Normalize(a); // the pages (made from Actions the first time), and Actions to match
        a.Spots ??= new();
        foreach (var k in a.Spots.Keys.ToList())
        {
            var s = a.Spots[k];
            if (s is null || !Enum.IsDefined(s.Side)) { a.Spots.Remove(k); continue; }
            s.Along = Clamp(s.Along, 0, 1, 0.5);
        }
        a.Monitor ??= "";

        var o = c.Orbit;
        o.Radius = Clamp(o.Radius, 90, 170, 118);
        o.Hotkey = string.IsNullOrWhiteSpace(o.Hotkey) ? "Off" : Hotkey.Parse(o.Hotkey)?.ToString() ?? "Off";
        o.Slices = (o.Slices ?? new()).Where(s => s is not null).Take(MaxSlices).ToList();
        foreach (var s in o.Slices)
        {
            s.Action ??= "";
            s.Children = (s.Children ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Take(MaxChildren).ToList();
        }
        if (o.Slices.Count < MinSlices) { o.Slices = EdgesConfig.DefaultOrbit().ToList(); notes.Add("orbit: defaults"); }
    }

    static double Clamp(double v, double min, double max, double fallback) => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

    /// <summary>"#RGB", "#RRGGBB" or "#AARRGGBB" (alpha dropped; opacity is its own setting) → "#RRGGBB"; null if not a colour.</summary>
    public static string? NormalizeColor(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim().TrimStart('#');
        if (!s.All(Uri.IsHexDigit)) return null;
        if (s.Length == 3) s = string.Concat(s.Select(ch => new string(ch, 2)));
        else if (s.Length == 8) s = s[2..];
        return s.Length == 6 ? "#" + s.ToUpperInvariant() : null;
    }
}
