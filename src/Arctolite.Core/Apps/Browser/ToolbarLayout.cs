namespace Arctolite.Core.Apps.Browser;

/// <summary>Where a toolbar item sits. Saved as a number: only append.</summary>
public enum ToolbarZone
{
    /// <summary>Left of the address bar.</summary>
    Left = 0,
    /// <summary>Inside the address bar, at its start (before the site button).</summary>
    AddressStart = 1,
    /// <summary>Inside the address bar, at its end.</summary>
    AddressEnd = 2,
    /// <summary>Right of the address bar.</summary>
    Right = 3,
}

/// <summary>One toolbar item in the user's layout (settings JSON: keep the property names).</summary>
public sealed class ToolbarSlot
{
    public string Id { get; set; } = "";
    public ToolbarZone Zone { get; set; }
    public bool Visible { get; set; } = true;

    public ToolbarSlot Copy() => new() { Id = Id, Zone = Zone, Visible = Visible };
    public override string ToString() => Id + "@" + Zone + (Visible ? "" : "(hidden)");
}

/// <summary>An item the toolbar can show, and where it goes by default.</summary>
public sealed record ToolbarItemInfo(string Id, string Name, ToolbarZone DefaultZone, bool DefaultVisible, bool Removable = true);

/// <summary>
/// 3.20.1: Arctolite Browser's customisable toolbar. The layout is a flat, ordered list of every known item with its
/// zone and whether it shows; order within a zone is the list order. Unknown ids (from a newer or older version) are
/// dropped; items this version knows but the saved list lacks (added in a later version) go to their default spot,
/// next to their default neighbour. The ⋯ menu can move but never hide, so the user can't lock themselves out.
/// (No WPF here: unit-tested.)
/// </summary>
public static class ToolbarLayout
{
    public const string Back = "back", Forward = "forward", Tabs = "tabs", Home = "home", Menu = "menu",
        Translate = "translate", Reader = "reader", Keyboard = "keyboard", Pip = "pip", Star = "star", Zoom = "zoom", Reload = "reload",
        ExtensionButtons = "extbar", Passwords = "passwords", DarkMode = "moon", Downloads = "downloads", Extensions = "extensions",
        Share = "share", AI = "ai", Library = "library";

    /// <summary>Every item, in default order (the defaults reproduce the 3.20 bar exactly).</summary>
    public static readonly IReadOnlyList<ToolbarItemInfo> Catalog = new ToolbarItemInfo[]
    {
        new(Back, "Back", ToolbarZone.Left, true),
        new(Forward, "Forward", ToolbarZone.Left, true),
        new(Tabs, "Tabs (grid)", ToolbarZone.Left, true),
        new(Home, "Home", ToolbarZone.Left, false),
        new(Menu, "Menu ⋯", ToolbarZone.AddressStart, true, Removable: false),
        new(Translate, "Translate", ToolbarZone.AddressEnd, false),
        new(Reader, "Reader view", ToolbarZone.AddressEnd, false),
        new(Keyboard, "Touch keyboard", ToolbarZone.AddressEnd, true),
        new(Pip, "Picture in picture", ToolbarZone.AddressEnd, true),
        new(Star, "Bookmark star", ToolbarZone.AddressEnd, true),
        new(Zoom, "Zoom indicator", ToolbarZone.AddressEnd, true),
        new(Reload, "Reload", ToolbarZone.AddressEnd, true),
        new(ExtensionButtons, "Pinned extension buttons", ToolbarZone.Right, true),
        new(Passwords, "Passwords", ToolbarZone.Right, true),
        new(DarkMode, "Dark websites", ToolbarZone.Right, true),
        new(Downloads, "Downloads", ToolbarZone.Right, true),
        new(Extensions, "Extensions (puzzle)", ToolbarZone.Right, true),
        new(Share, "Share", ToolbarZone.Right, true),
        new(AI, "Ask Arctolite AI", ToolbarZone.Right, false),
        new(Library, "Bookmarks and history", ToolbarZone.Right, true),
    };

    static readonly Dictionary<string, int> Index = Catalog.Select((c, i) => (c.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);

    public static ToolbarItemInfo? Info(string? id) => id is not null && Index.TryGetValue(id, out var i) ? Catalog[i] : null;

    public static bool IsKnown(string? id) => Info(id) is not null;

    /// <summary>Zones in the order they're drawn, left to right.</summary>
    public static readonly IReadOnlyList<ToolbarZone> Zones = new[] { ToolbarZone.Left, ToolbarZone.AddressStart, ToolbarZone.AddressEnd, ToolbarZone.Right };

    public static List<ToolbarSlot> Defaults() =>
        Catalog.Select(c => new ToolbarSlot { Id = c.Id, Zone = c.DefaultZone, Visible = c.DefaultVisible }).ToList();

    /// <summary>
    /// A clean layout from whatever was saved (null or empty: the defaults): unknown and repeated ids dropped, unknown
    /// zones back to the item's default, the menu always shown, and items missing from it put in their default spot.
    /// </summary>
    public static List<ToolbarSlot> Sanitize(IEnumerable<ToolbarSlot?>? saved)
    {
        var result = new List<ToolbarSlot>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in saved ?? Enumerable.Empty<ToolbarSlot?>())
        {
            if (s?.Id is not { } id || Info(id) is not { } info || !seen.Add(id)) continue;
            var zone = Enum.IsDefined(s.Zone) ? s.Zone : info.DefaultZone;
            result.Add(new ToolbarSlot { Id = id, Zone = zone, Visible = !info.Removable || s.Visible });
        }
        for (int ci = 0; ci < Catalog.Count; ci++)
        {
            var info = Catalog[ci];
            if (seen.Contains(info.Id)) continue;
            seen.Add(info.Id);
            var slot = new ToolbarSlot { Id = info.Id, Zone = info.DefaultZone, Visible = info.DefaultVisible };
            result.Insert(DefaultSpot(result, ci), slot);
        }
        return result;
    }

    /// <summary>Where a missing item goes: after its nearest default predecessor still in its default zone, else before its nearest follower, else at the end.</summary>
    static int DefaultSpot(List<ToolbarSlot> list, int catalogIndex)
    {
        var zone = Catalog[catalogIndex].DefaultZone;
        for (int p = catalogIndex - 1; p >= 0 && Catalog[p].DefaultZone == zone; p--)
        {
            int at = list.FindIndex(x => x.Id == Catalog[p].Id && x.Zone == zone);
            if (at >= 0) return at + 1;
        }
        for (int n = catalogIndex + 1; n < Catalog.Count && Catalog[n].DefaultZone == zone; n++)
        {
            int at = list.FindIndex(x => x.Id == Catalog[n].Id && x.Zone == zone);
            if (at >= 0) return at;
        }
        int last = list.FindLastIndex(x => x.Zone == zone);
        return last >= 0 ? last + 1 : list.Count;
    }

    /// <summary>Every item in a zone (shown or not), in order.</summary>
    public static List<ToolbarSlot> InZone(IEnumerable<ToolbarSlot> layout, ToolbarZone zone) => layout.Where(s => s.Zone == zone).ToList();

    /// <summary>The ids shown in a zone, in order (left to right).</summary>
    public static List<string> Shown(IEnumerable<ToolbarSlot> layout, ToolbarZone zone) => layout.Where(s => s.Zone == zone && s.Visible).Select(s => s.Id).ToList();

    public static bool IsShown(IEnumerable<ToolbarSlot> layout, string id) => layout.Any(s => s.Id == id && s.Visible);

    /// <summary>
    /// Moves an item to <paramref name="zone"/> at <paramref name="index"/> among that zone's items (counted without the
    /// item itself; past the end = last). Returns a new list; unknown ids leave it as it was.
    /// </summary>
    public static List<ToolbarSlot> Move(IEnumerable<ToolbarSlot> layout, string id, ToolbarZone zone, int index)
    {
        var list = layout.Select(s => s.Copy()).ToList();
        int from = list.FindIndex(s => s.Id == id);
        if (from < 0 || !Enum.IsDefined(zone)) return list;
        var item = list[from];
        list.RemoveAt(from);
        item.Zone = zone;
        var members = list.Where(s => s.Zone == zone).ToList();
        index = Math.Max(0, index);
        int at;
        if (index < members.Count) at = list.IndexOf(members[index]);
        else if (members.Count > 0) at = list.IndexOf(members[^1]) + 1;
        else
        {
            // An empty zone: keep the list grouped in drawing order (after the last item of an earlier zone).
            int z = IndexOfZone(zone);
            int after = list.FindLastIndex(s => IndexOfZone(s.Zone) < z);
            at = after + 1;
        }
        list.Insert(at, item);
        return list;
    }

    static int IndexOfZone(ToolbarZone z) => ((IList<ToolbarZone>)Zones).IndexOf(z);

    /// <summary>Shows or hides an item (the menu always shows). Returns a new list.</summary>
    public static List<ToolbarSlot> SetVisible(IEnumerable<ToolbarSlot> layout, string id, bool visible)
    {
        var list = layout.Select(s => s.Copy()).ToList();
        foreach (var s in list) if (s.Id == id) s.Visible = visible || Info(id)?.Removable == false;
        return list;
    }

    /// <summary>Whether the layout is the default one (Reset has nothing to do).</summary>
    public static bool IsDefault(IEnumerable<ToolbarSlot?>? layout)
    {
        var a = Sanitize(layout);
        var d = Defaults();
        return a.Count == d.Count && a.Zip(d).All(p => p.First.Id == p.Second.Id && p.First.Zone == p.Second.Zone && p.First.Visible == p.Second.Visible);
    }
}

/// <summary>
/// 3.20.1: when to tuck the tab strip (and bookmarks bar) away while a page scrolls, like Chrome on phones and Edge:
/// hide after a real scroll down, show again after a scroll up or at the top of the page. Small jitter (touchpads,
/// smooth-scroll overshoot, a page nudging its own scroll position) is ignored, and the two directions need different
/// distances (hysteresis) so the strip doesn't flicker. (No WPF here: unit-tested.)
/// </summary>
public sealed class ScrollAutoHide
{
    /// <summary>Downward scroll (px, accumulated) before the strip hides.</summary>
    public double HideAfter { get; init; } = 48;
    /// <summary>Upward scroll (px, accumulated) before it shows again.</summary>
    public double ShowAfter { get; init; } = 24;
    /// <summary>At or above this scroll position it always shows (the top of the page).</summary>
    public double TopZone { get; init; } = 8;
    /// <summary>Moves smaller than this are ignored (they don't reset what's accumulated either).</summary>
    public double Jitter { get; init; } = 3;

    double _down, _up;

    public bool Hidden { get; private set; }

    /// <summary>A scroll report: <paramref name="delta"/> px since the last one (positive = down), now at <paramref name="y"/>. True if <see cref="Hidden"/> changed.</summary>
    public bool Feed(double delta, double y)
    {
        if (double.IsNaN(delta) || double.IsNaN(y)) return false;
        if (y <= TopZone) { _down = _up = 0; return Set(false); }
        if (Math.Abs(delta) < Jitter) return false;
        if (delta > 0)
        {
            _up = 0;
            _down += delta;
            if (_down >= HideAfter) { _down = 0; return Set(true); }
        }
        else
        {
            _down = 0;
            _up -= delta;
            if (_up >= ShowAfter) { _up = 0; return Set(false); }
        }
        return false;
    }

    /// <summary>
    /// Reads a page's scroll report, exactly <c>{"t":"scrolldir","d":number,"y":number}</c> (the injected script's
    /// message). Any page can post anything, so everything else — other shapes, extra fields, strings, huge or
    /// non-finite numbers, long messages — is ignored. Distances are clamped to a sane range.
    /// </summary>
    public static bool TryReadReport(string? json, out double delta, out double y)
    {
        delta = y = 0;
        if (json is null || json.Length > 160 || !json.Contains("\"scrolldir\"", StringComparison.Ordinal)) return false;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var m = doc.RootElement;
            if (m.ValueKind != System.Text.Json.JsonValueKind.Object) return false;
            int n = 0;
            bool t = false, hasD = false, hasY = false;
            foreach (var p in m.EnumerateObject())
            {
                n++;
                switch (p.Name)
                {
                    case "t": t = p.Value.ValueKind == System.Text.Json.JsonValueKind.String && p.Value.GetString() == "scrolldir"; break;
                    case "d": hasD = p.Value.ValueKind == System.Text.Json.JsonValueKind.Number && p.Value.TryGetDouble(out delta); break;
                    case "y": hasY = p.Value.ValueKind == System.Text.Json.JsonValueKind.Number && p.Value.TryGetDouble(out y); break;
                    default: delta = y = 0; return false;
                }
            }
            if (n != 3 || !t || !hasD || !hasY || !double.IsFinite(delta) || !double.IsFinite(y)) { delta = y = 0; return false; }
            delta = Math.Clamp(delta, -1_000_000, 1_000_000);
            y = Math.Clamp(y, 0, 100_000_000);
            return true;
        }
        catch (System.Text.Json.JsonException) { delta = y = 0; return false; }
    }

    /// <summary>Forget the distances (a new page, a tab switch) and show or hide. True if <see cref="Hidden"/> changed.</summary>
    public bool Reset(bool hidden = false)
    {
        _down = _up = 0;
        return Set(hidden);
    }

    bool Set(bool hidden)
    {
        if (Hidden == hidden) return false;
        Hidden = hidden;
        return true;
    }
}
