namespace Arctolite.Core.Apps.Edges;

/// <summary>
/// Commands Arctolite app windows can offer to edge gestures (registered with AppCommands in the app). Saved as action
/// keys "cmd:&lt;id&gt;", so the ids never change.
/// </summary>
public static class AppCommandIds
{
    public const string PageNext = "page.next", PagePrevious = "page.prev",
        SeekForward = "seek.forward", SeekBack = "seek.back",
        TrackNext = "track.next", TrackPrevious = "track.prev", PlayPause = "playpause",
        PhotoNext = "photo.next", PhotoPrevious = "photo.prev",
        Back = "nav.back", Forward = "nav.forward";

    /// <summary>An in-app command: its id, what the user sees, and the keys sent instead to apps that don't offer it.</summary>
    public sealed record Info(string Id, string Name, string FallbackKeys);

    public static readonly IReadOnlyList<Info> All = new Info[]
    {
        new(PageNext, "Next page", "PageDown"),
        new(PagePrevious, "Previous page", "PageUp"),
        new(SeekForward, "Forward 10 seconds", "Right"),
        new(SeekBack, "Back 10 seconds", "Left"),
        new(TrackNext, "Next track or episode", "MediaNext"),
        new(TrackPrevious, "Previous track or episode", "MediaPrev"),
        new(PlayPause, "Play or pause (in the app)", "MediaPlayPause"),
        new(PhotoNext, "Next photo", "Right"),
        new(PhotoPrevious, "Previous photo", "Left"),
        new(Back, "Go back (in the app)", "Alt+Left"),
        new(Forward, "Go forward (in the app)", "Alt+Right"),
    };

    public static Info? Get(string id) => All.FirstOrDefault(c => c.Id == id);
}

/// <summary>The action keys per-app gestures use, on top of every <c>SystemActions</c> key.</summary>
public static class AppActionKeys
{
    /// <summary>"cmd:page.next": the app in front runs its command (or gets the command's fallback keys).</summary>
    public const string CommandPrefix = "cmd:";
    /// <summary>"keys:Alt+Left": these keys are pressed in the app in front.</summary>
    public const string KeysPrefix = "keys:";
    /// <summary>In an app's rule: "do what the handle does everywhere else" (switches a built-in default off).</summary>
    public const string HandleDefault = "edges.handle";

    public static string Command(string id) => CommandPrefix + id;
    public static string Keys(string combo) => KeysPrefix + combo;

    public static bool TryCommand(string? key, out string id)
    {
        id = "";
        if (key is null || !key.StartsWith(CommandPrefix, StringComparison.Ordinal) || key.Length == CommandPrefix.Length) return false;
        id = key[CommandPrefix.Length..];
        return true;
    }

    public static bool TryKeys(string? key, out KeyCombo combo)
    {
        combo = default!;
        if (key is null || !key.StartsWith(KeysPrefix, StringComparison.Ordinal)) return false;
        if (KeyCombo.Parse(key[KeysPrefix.Length..]) is not { } c) return false;
        combo = c;
        return true;
    }
}

/// <summary>A keyboard shortcut ("Ctrl+Shift+Tab") as virtual-key codes: modifiers first, in the order they're pressed.</summary>
public sealed record KeyCombo(IReadOnlyList<ushort> Keys, string Text)
{
    public override string ToString() => Text;

    static readonly (string Name, ushort Vk)[] Modifiers = { ("Ctrl", 0x11), ("Alt", 0x12), ("Shift", 0x10), ("Win", 0x5B) };

    static readonly Dictionary<string, (string Name, ushort Vk)> Named = Build();

    static Dictionary<string, (string, ushort)> Build()
    {
        var d = new Dictionary<string, (string, ushort)>(StringComparer.OrdinalIgnoreCase);
        void Add(string name, ushort vk, params string[] aliases)
        {
            d[name] = (name, vk);
            foreach (var a in aliases) d[a] = (name, vk);
        }
        for (char c = 'A'; c <= 'Z'; c++) Add(c.ToString(), c);
        for (char c = '0'; c <= '9'; c++) Add(c.ToString(), c);
        for (int i = 1; i <= 24; i++) Add("F" + i, (ushort)(0x6F + i));
        Add("Left", 0x25, "ArrowLeft"); Add("Up", 0x26, "ArrowUp"); Add("Right", 0x27, "ArrowRight"); Add("Down", 0x28, "ArrowDown");
        Add("PageUp", 0x21, "PgUp", "Prior"); Add("PageDown", 0x22, "PgDn", "Next");
        Add("End", 0x23); Add("Home", 0x24); Add("Insert", 0x2D, "Ins"); Add("Delete", 0x2E, "Del");
        Add("Enter", 0x0D, "Return"); Add("Escape", 0x1B, "Esc"); Add("Tab", 0x09); Add("Space", 0x20, "Spacebar"); Add("Backspace", 0x08);
        Add("Plus", 0xBB, "="); Add("Minus", 0xBD, "-"); Add("Comma", 0xBC, ","); Add("Period", 0xBE, ".");
        Add("BrowserBack", 0xA6); Add("BrowserForward", 0xA7);
        Add("VolumeMute", 0xAD, "Mute"); Add("VolumeDown", 0xAE); Add("VolumeUp", 0xAF);
        Add("MediaNext", 0xB0); Add("MediaPrev", 0xB1, "MediaPrevious"); Add("MediaStop", 0xB2); Add("MediaPlayPause", 0xB3, "PlayPause");
        return d;
    }

    /// <summary>"ctrl + shift + tab", "Alt+Left", "PageDown" → the combo (modifiers in a fixed order); null if it isn't one.</summary>
    public static KeyCombo? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        // "Ctrl++" (the plus key): empty parts at the end are the key itself.
        if (parts.Length > 1 && parts[^1].Length == 0) { parts = parts.Where(p => p.Length > 0).Append("Plus").ToArray(); }
        var mods = new HashSet<string>();
        (string Name, ushort Vk)? key = null;
        foreach (var raw in parts)
        {
            if (raw.Length == 0) return null;
            var p = raw.ToLowerInvariant() switch { "control" => "ctrl", "menu" or "option" => "alt", "windows" or "meta" or "cmd" => "win", var x => x };
            var mod = Modifiers.FirstOrDefault(m => m.Name.Equals(p, StringComparison.OrdinalIgnoreCase));
            if (mod.Name is not null) { mods.Add(mod.Name); continue; }
            if (key is not null) return null; // two non-modifier keys
            if (!Named.TryGetValue(raw, out var k)) return null;
            key = k;
        }
        if (key is null) return null;
        var vks = new List<ushort>();
        var names = new List<string>();
        foreach (var m in Modifiers) if (mods.Contains(m.Name)) { vks.Add(m.Vk); names.Add(m.Name); }
        vks.Add(key.Value.Vk);
        names.Add(key.Value.Name);
        return new KeyCombo(vks, string.Join("+", names));
    }

    /// <summary>Shortcuts offered in the action picker for apps that aren't Arctolite's.</summary>
    public static readonly IReadOnlyList<(string Combo, string Name)> Presets = new[]
    {
        ("PageDown", "Page Down"), ("PageUp", "Page Up"), ("Alt+Left", "Back (Alt+Left)"), ("Alt+Right", "Forward (Alt+Right)"),
        ("Left", "Left arrow"), ("Right", "Right arrow"), ("Up", "Up arrow"), ("Down", "Down arrow"), ("Space", "Space"),
        ("Home", "Home"), ("End", "End"), ("Ctrl+Tab", "Next tab (Ctrl+Tab)"), ("Ctrl+Shift+Tab", "Previous tab (Ctrl+Shift+Tab)"),
        ("Ctrl+W", "Close tab (Ctrl+W)"), ("Ctrl+T", "New tab (Ctrl+T)"), ("F5", "Refresh (F5)"), ("F11", "Full screen (F11)"),
        ("Ctrl+Plus", "Zoom in (Ctrl+Plus)"), ("Ctrl+Minus", "Zoom out (Ctrl+Minus)"), ("Escape", "Escape"),
    };
}

/// <summary>The app in front when a gesture runs: an Arctolite app's key, and/or the process's exe name (lower case, no ".exe").</summary>
public sealed record ForegroundApp(string? AppKey, string? Exe)
{
    public static ForegroundApp FromExe(string? exePathOrName) => new(null, AppMatch.ExeName(exePathOrName));
    public static ForegroundApp FromArctolite(string appKey, string? exe = "arctolite") => new(appKey.Trim().ToLowerInvariant(), AppMatch.ExeName(exe));
}

/// <summary>Which app a rule is for: "app:reader" (an Arctolite app) or "exe:chrome" (any program, by exe name).</summary>
public static class AppMatch
{
    public const string AppPrefix = "app:", ExePrefix = "exe:";

    /// <summary>"C:\\x\\Chrome.EXE" → "chrome"; null when empty.</summary>
    public static string? ExeName(string? exe)
    {
        if (string.IsNullOrWhiteSpace(exe)) return null;
        var s = exe.Trim().Trim('"');
        int slash = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
        if (slash >= 0) s = s[(slash + 1)..];
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        s = s.Trim().ToLowerInvariant();
        return s.Length == 0 ? null : s;
    }

    /// <summary>
    /// The canonical form of a match: "app:reader", "exe:chrome". A bare "chrome.exe" or path is an exe; a bare word
    /// that isn't an exe file name is taken as an exe too. Null when there's nothing to match.
    /// </summary>
    public static string? Normalize(string? match)
    {
        if (string.IsNullOrWhiteSpace(match)) return null;
        var m = match.Trim();
        if (m.StartsWith(AppPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var key = m[AppPrefix.Length..].Trim().ToLowerInvariant();
            return key.Length == 0 || key.Any(char.IsWhiteSpace) ? null : AppPrefix + key;
        }
        if (m.StartsWith(ExePrefix, StringComparison.OrdinalIgnoreCase)) m = m[ExePrefix.Length..];
        return ExeName(m) is { } exe ? ExePrefix + exe : null;
    }

    public static string ForApp(string appKey) => AppPrefix + appKey.Trim().ToLowerInvariant();
    public static string ForExe(string exe) => ExePrefix + (ExeName(exe) ?? exe);

    /// <summary>How well <paramref name="match"/> fits the app: 2 = its Arctolite app key, 1 = its exe, 0 = not at all.</summary>
    public static int Score(string? match, ForegroundApp fg)
    {
        var m = Normalize(match);
        if (m is null) return 0;
        if (m.StartsWith(AppPrefix, StringComparison.Ordinal))
            return fg.AppKey is { Length: > 0 } k && string.Equals(m[AppPrefix.Length..], k, StringComparison.OrdinalIgnoreCase) ? 2 : 0;
        var exe = m[ExePrefix.Length..];
        return fg.Exe is { Length: > 0 } e && string.Equals(exe, e, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }
}

/// <summary>Gestures that do something else in one app: "in Arctolite Reader, swiping in from the right turns the page".</summary>
public sealed class AppGestureRule
{
    /// <summary>"app:reader" or "exe:chrome" (see <see cref="AppMatch"/>).</summary>
    public string Match { get; set; } = "";
    /// <summary>What the user sees ("Arctolite Reader", "Chrome").</summary>
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>
    /// Slot (<see cref="AppGestures.Slot"/>: "SwipeIn" for every handle, "Right.SwipeIn" for handles on that side)
    /// → action key (a SystemActions key, "cmd:…", "keys:…", or <see cref="AppActionKeys.HandleDefault"/>).
    /// </summary>
    public Dictionary<string, string> Actions { get; set; } = new();
}

public sealed class AppGestureSettings
{
    /// <summary>Per-app gestures at all (built-in and the user's).</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>The built-in ones for Arctolite apps (Reader turns pages, Player seeks…).</summary>
    public bool BuiltIns { get; set; } = true;
    public List<AppGestureRule> Rules { get; set; } = new();
}

/// <summary>Where a resolved per-app action came from.</summary>
public enum AppGestureSource { None, BuiltIn, User }

/// <summary>Per-app gesture logic: slots, built-in defaults, resolving and repairing (pure).</summary>
public static class AppGestures
{
    public const int MaxRules = 64;

    /// <summary>The gestures a rule can change (every handle gesture except drawing).</summary>
    public static IReadOnlyList<EdgeGesture> Gestures => SwipeClassifier.Mappable;

    /// <summary>"SwipeIn" (any side) or "Right.SwipeIn" (handles on the right).</summary>
    public static string Slot(EdgeSide? side, EdgeGesture g) => side is null ? g.ToString() : side + "." + g;

    public static bool TryParseSlot(string? slot, out EdgeSide? side, out EdgeGesture gesture)
    {
        side = null;
        gesture = EdgeGesture.None;
        if (string.IsNullOrWhiteSpace(slot)) return false;
        var parts = slot.Trim().Split('.');
        if (parts.Length > 2) return false;
        if (parts.Length == 2)
        {
            if (!Enum.TryParse<EdgeSide>(parts[0], true, out var s) || !Enum.IsDefined(s) || int.TryParse(parts[0], out _)) return false;
            side = s;
        }
        var gs = parts[^1];
        if (int.TryParse(gs, out _) || !Enum.TryParse(gs, true, out gesture) || !Enum.IsDefined(gesture) || gesture is EdgeGesture.None or EdgeGesture.Draw) return false;
        return true;
    }

    // ───────── built-in defaults for Arctolite apps ─────────

    static readonly Dictionary<string, AppGestureRule> BuiltInRules = new(StringComparer.OrdinalIgnoreCase)
    {
        ["reader"] = Rule("reader", "Arctolite Reader",
            (EdgeSide.Right, EdgeGesture.SwipeIn, AppCommandIds.PageNext), (EdgeSide.Left, EdgeGesture.SwipeIn, AppCommandIds.PagePrevious),
            (EdgeSide.Bottom, EdgeGesture.SwipeIn, AppCommandIds.PageNext), (EdgeSide.Top, EdgeGesture.SwipeIn, AppCommandIds.PagePrevious)),
        ["player"] = Media("player", "Arctolite Player"),
        ["music"] = Media("music", "Arctolite Music"),
        ["podcasts"] = Media("podcasts", "Arctolite Podcasts"),
        ["photos"] = Rule("photos", "Arctolite Photos",
            (EdgeSide.Right, EdgeGesture.SwipeIn, AppCommandIds.PhotoNext), (EdgeSide.Left, EdgeGesture.SwipeIn, AppCommandIds.PhotoPrevious)),
        ["browser"] = Rule("browser", "Arctolite Browser",
            (EdgeSide.Left, EdgeGesture.SwipeIn, AppCommandIds.Back), (EdgeSide.Right, EdgeGesture.SwipeIn, AppCommandIds.Forward)),
    };

    static AppGestureRule Media(string key, string name) => Rule(key, name,
        (EdgeSide.Right, EdgeGesture.SwipeIn, AppCommandIds.SeekForward), (EdgeSide.Left, EdgeGesture.SwipeIn, AppCommandIds.SeekBack),
        (EdgeSide.Right, EdgeGesture.LongSwipe, AppCommandIds.TrackNext), (EdgeSide.Left, EdgeGesture.LongSwipe, AppCommandIds.TrackPrevious));

    static AppGestureRule Rule(string key, string name, params (EdgeSide Side, EdgeGesture G, string Cmd)[] slots)
    {
        var r = new AppGestureRule { Match = AppMatch.ForApp(key), Name = name };
        foreach (var (side, g, cmd) in slots) r.Actions[Slot(side, g)] = AppActionKeys.Command(cmd);
        return r;
    }

    /// <summary>The Arctolite apps that come with per-app gestures.</summary>
    public static IReadOnlyCollection<string> BuiltInApps => BuiltInRules.Keys;

    /// <summary>A copy of the built-in rule for an Arctolite app, or null.</summary>
    public static AppGestureRule? BuiltIn(string? appKey)
    {
        if (appKey is null || !BuiltInRules.TryGetValue(appKey, out var r)) return null;
        return new AppGestureRule { Match = r.Match, Name = r.Name, Enabled = true, Actions = new Dictionary<string, string>(r.Actions) };
    }

    static AppGestureRule? BuiltInFor(string? match) =>
        AppMatch.Normalize(match) is { } m && m.StartsWith(AppMatch.AppPrefix, StringComparison.Ordinal) ? BuiltIn(m[AppMatch.AppPrefix.Length..]) : null;

    // ───────── finding and resolving ─────────

    /// <summary>The user's rule for the app in front (an Arctolite app key beats an exe match; the first of equals wins).</summary>
    public static AppGestureRule? RuleFor(AppGestureSettings s, ForegroundApp fg)
    {
        AppGestureRule? best = null;
        int bestScore = 0;
        foreach (var r in s.Rules)
        {
            if (r is null || !r.Enabled) continue;
            int sc = AppMatch.Score(r.Match, fg);
            if (sc > bestScore) { best = r; bestScore = sc; }
        }
        return best;
    }

    /// <summary>The user's rule with exactly this match (enabled or not), or null.</summary>
    public static AppGestureRule? Find(AppGestureSettings s, string match)
    {
        var m = AppMatch.Normalize(match);
        return m is null ? null : s.Rules.FirstOrDefault(r => r is not null && AppMatch.Normalize(r.Match) == m);
    }

    /// <summary>The user's rule for <paramref name="match"/>, made (empty, so built-ins still apply) when there's none.</summary>
    public static AppGestureRule GetOrAdd(AppGestureSettings s, string match, string name)
    {
        var m = AppMatch.Normalize(match) ?? throw new ArgumentException("Not an app: " + match, nameof(match));
        if (Find(s, m) is { } r) return r;
        r = new AppGestureRule { Match = m, Name = string.IsNullOrWhiteSpace(name) ? m : name.Trim() };
        s.Rules.Add(r);
        return r;
    }

    static string? Lookup(Dictionary<string, string> actions, EdgeSide side, EdgeGesture g)
    {
        if (actions.TryGetValue(Slot(side, g), out var a) && !string.IsNullOrWhiteSpace(a)) return a;
        if (actions.TryGetValue(Slot(null, g), out a) && !string.IsNullOrWhiteSpace(a)) return a;
        return null;
    }

    /// <summary>
    /// What a handle gesture does in the app in front: the user's rule for the app (its side-specific slot, then its
    /// any-side slot), else the built-in default for an Arctolite app. Null means "what the handle does everywhere"
    /// (no per-app action, or the rule says <see cref="AppActionKeys.HandleDefault"/>).
    /// </summary>
    public static string? Resolve(AppGestureSettings? s, ForegroundApp? fg, EdgeSide side, EdgeGesture g, out AppGestureSource source)
    {
        source = AppGestureSource.None;
        if (s is null || fg is null || !s.Enabled || g is EdgeGesture.None or EdgeGesture.Draw) return null;
        if (RuleFor(s, fg) is { } rule && Lookup(rule.Actions, side, g) is { } user)
        {
            if (user == AppActionKeys.HandleDefault) return null;
            source = AppGestureSource.User;
            return user;
        }
        if (s.BuiltIns && BuiltIn(fg.AppKey) is { } b && Lookup(b.Actions, side, g) is { } builtIn)
        {
            source = AppGestureSource.BuiltIn;
            return builtIn;
        }
        return null;
    }

    public static string? Resolve(AppGestureSettings? s, ForegroundApp? fg, EdgeSide side, EdgeGesture g) => Resolve(s, fg, side, g, out _);

    /// <summary>
    /// For the settings page: what each slot does in an app (the user's setting over the built-in one), in a stable
    /// order. <see cref="AppActionKeys.HandleDefault"/> entries are listed (they switch a built-in off).
    /// </summary>
    public static List<(string Slot, string Action, AppGestureSource Source)> Effective(AppGestureSettings s, string match)
    {
        var list = new List<(string, string, AppGestureSource)>();
        var user = Find(s, match);
        var builtIn = s.BuiltIns ? BuiltInFor(match) : null;
        var slots = new List<string>();
        if (builtIn is not null) slots.AddRange(builtIn.Actions.Keys);
        if (user is not null) slots.AddRange(user.Actions.Keys);
        foreach (var slot in slots.Distinct().OrderBy(SlotOrder))
        {
            if (user is not null && user.Actions.TryGetValue(slot, out var u) && !string.IsNullOrWhiteSpace(u)) list.Add((slot, u, AppGestureSource.User));
            else if (builtIn is not null && builtIn.Actions.TryGetValue(slot, out var b)) list.Add((slot, b, AppGestureSource.BuiltIn));
        }
        return list;
    }

    static int SlotOrder(string slot)
    {
        if (!TryParseSlot(slot, out var side, out var g)) return int.MaxValue;
        return (int)g * 10 + (side is null ? 0 : 1 + (int)side);
    }

    // ───────── repair ─────────

    /// <summary>Cleans hand-edited or older settings: valid matches, one rule per app, only known slots.</summary>
    public static AppGestureSettings Repair(AppGestureSettings? s, List<string>? notes = null)
    {
        s ??= new AppGestureSettings();
        s.Rules ??= new();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var kept = new List<AppGestureRule>();
        foreach (var r in s.Rules)
        {
            if (r is null) continue;
            var m = AppMatch.Normalize(r.Match);
            if (m is null || !seen.Add(m)) { notes?.Add("app rule dropped: " + r.Match); continue; }
            r.Match = m;
            r.Name = string.IsNullOrWhiteSpace(r.Name) ? m[(m.IndexOf(':') + 1)..] : r.Name.Trim();
            var actions = new Dictionary<string, string>();
            foreach (var (slot, action) in r.Actions ?? new())
            {
                if (string.IsNullOrWhiteSpace(action) || !TryParseSlot(slot, out var side, out var g)) continue;
                actions[Slot(side, g)] = action.Trim();
            }
            r.Actions = actions;
            kept.Add(r);
            if (kept.Count == MaxRules) break;
        }
        s.Rules = kept;
        return s;
    }
}
