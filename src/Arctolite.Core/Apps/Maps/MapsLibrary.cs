namespace Arctolite.Core.Apps.Maps;

public enum PlaceKind { Place = 0, Home = 1, Work = 2 }

/// <summary>A saved place: found again by its search text, or by its coordinates when it has no text.</summary>
public sealed class SavedPlace
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    /// <summary>What to search for (an address or a place's name); may be empty when there are coordinates.</summary>
    public string Query { get; set; } = "";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public PlaceKind Kind { get; set; }
    public DateTime Added { get; set; } = DateTime.UtcNow;
    /// <summary>The user's own notes ("ask for the terrace").</summary>
    public string Notes { get; set; } = "";
    /// <summary>Photo file names, kept in Maps' Photos\&lt;place id&gt; folder.</summary>
    public List<string> Photos { get; set; } = new();
    /// <summary>The lists this place is in (<see cref="PlaceList.Id"/>).</summary>
    public List<string> ListIds { get; set; } = new();

    public bool HasPoint => Latitude is { } a && Longitude is { } b && MapsUrls.ValidLatLng(a, b);

    /// <summary>The Google Maps address that shows it.</summary>
    public string Url => Query.Trim().Length > 0 ? MapsUrls.Search(Query) : HasPoint ? MapsUrls.Pin(Latitude!.Value, Longitude!.Value) : MapsUrls.Home;

    /// <summary>For directions: the address text, or "lat,lng".</summary>
    public string RouteText => Query.Trim().Length > 0 ? Query.Trim() : HasPoint ? MapsUrls.LatLng(Latitude!.Value, Longitude!.Value) : Name;

    /// <summary>The second line in lists.</summary>
    public string Detail => Query.Trim().Length > 0 && !Query.Trim().Equals(Name.Trim(), StringComparison.OrdinalIgnoreCase) ? Query.Trim()
        : HasPoint ? MapsUrls.Coord(Latitude!.Value) + ", " + MapsUrls.Coord(Longitude!.Value) : "";

    public bool Matches(string? query, double? lat, double? lng)
    {
        if (!string.IsNullOrWhiteSpace(query) && Query.Trim().Equals(query.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrWhiteSpace(Query) && HasPoint && lat is { } la && lng is { } lo)
            return Math.Abs(Latitude!.Value - la) < 1e-5 && Math.Abs(Longitude!.Value - lo) < 1e-5;
        return false;
    }
}

/// <summary>A named list of saved places ("Lisbon trip", "Coffee").</summary>
public sealed class PlaceList
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    /// <summary>What the list is about (Mac 1.2; empty elsewhere).</summary>
    public string Note { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
}

public enum SuggestionKind { Home, Work, Saved, Recent }

/// <summary>A row under the search box.</summary>
public sealed record MapsSuggestion(SuggestionKind Kind, string Text, string Detail, SavedPlace? Place)
{
    /// <summary>Where tapping it goes.</summary>
    public string Url => Place?.Url ?? (MapsArgument.Parse(Text)?.ToUrl() ?? MapsUrls.Search(Text));
}

/// <summary>Saved places (with Home and Work) and recent searches, kept in Maps' data file. No WPF.</summary>
public sealed class MapsLibrary
{
    public const int MaxRecent = 30;

    public List<SavedPlace> Places { get; set; } = new();
    public List<string> Recent { get; set; } = new();
    public List<PlaceList> Lists { get; set; } = new();

    public SavedPlace? Home => Places.FirstOrDefault(p => p.Kind == PlaceKind.Home);
    public SavedPlace? Work => Places.FirstOrDefault(p => p.Kind == PlaceKind.Work);
    /// <summary>The ordinary saved places (not Home or Work), newest first.</summary>
    public IEnumerable<SavedPlace> Saved => Places.Where(p => p.Kind == PlaceKind.Place);

    /// <summary>Puts a search first in the recent list (once, whatever its case), keeping <see cref="MaxRecent"/>.</summary>
    public void AddRecent(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        text = text.Trim();
        if (text.Length > 300) text = text[..300];
        Recent.RemoveAll(r => r.Equals(text, StringComparison.OrdinalIgnoreCase));
        Recent.Insert(0, text);
        if (Recent.Count > MaxRecent) Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);
    }

    public bool RemoveRecent(string text) => Recent.RemoveAll(r => r.Equals(text, StringComparison.OrdinalIgnoreCase)) > 0;

    public void ClearRecent() => Recent.Clear();

    public SavedPlace? Find(string? query, double? lat, double? lng) => Places.FirstOrDefault(p => p.Kind == PlaceKind.Place && p.Matches(query, lat, lng));

    public bool IsSaved(string? query, double? lat, double? lng) => Find(query, lat, lng) is not null;

    /// <summary>Saves a place (or renames the one already saved for the same search or point). Newest first.</summary>
    public SavedPlace Save(string name, string? query, double? lat = null, double? lng = null)
    {
        if (Find(query, lat, lng) is { } existing)
        {
            if (!string.IsNullOrWhiteSpace(name)) existing.Name = name.Trim();
            return existing;
        }
        var p = Make(name, query, lat, lng, PlaceKind.Place);
        Places.Insert(0, p);
        return p;
    }

    /// <summary>Sets Home or Work (replacing the old one).</summary>
    public SavedPlace SetSpecial(PlaceKind kind, string? query, double? lat = null, double? lng = null)
    {
        if (kind == PlaceKind.Place) throw new ArgumentException("Home or Work", nameof(kind));
        Places.RemoveAll(p => p.Kind == kind);
        var p = Make(kind == PlaceKind.Home ? "Home" : "Work", query, lat, lng, kind);
        Places.Insert(0, p);
        return p;
    }

    static SavedPlace Make(string name, string? query, double? lat, double? lng, PlaceKind kind)
    {
        bool point = lat is { } a && lng is { } b && MapsUrls.ValidLatLng(a, b);
        var q = (query ?? "").Trim();
        string n = name?.Trim() ?? "";
        if (n.Length == 0) n = q.Length > 0 ? q : point ? MapsUrls.Coord(lat!.Value) + ", " + MapsUrls.Coord(lng!.Value) : "Place";
        return new SavedPlace { Name = n, Query = q, Latitude = point ? lat : null, Longitude = point ? lng : null, Kind = kind };
    }

    public bool Remove(string id) => Places.RemoveAll(p => p.Id == id) > 0;

    public bool Rename(string id, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || Places.FirstOrDefault(p => p.Id == id) is not { } p) return false;
        p.Name = name.Trim();
        return true;
    }

    /// <summary>
    /// Rows for the search box. Empty text: Home, Work, then recent searches and saved places. Otherwise the saved
    /// places and recent searches containing the text (name or address), saved first, without repeats.
    /// </summary>
    public List<MapsSuggestion> Suggest(string? text, int max = 10)
    {
        var list = new List<MapsSuggestion>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(MapsSuggestion s) { if (list.Count < max && seen.Add(s.Kind + "|" + s.Text + "|" + s.Detail)) list.Add(s); }
        MapsSuggestion Row(SavedPlace p) => new(p.Kind switch { PlaceKind.Home => SuggestionKind.Home, PlaceKind.Work => SuggestionKind.Work, _ => SuggestionKind.Saved }, p.Name, p.Detail, p);
        text = text?.Trim() ?? "";
        if (text.Length == 0)
        {
            if (Home is { } h) Add(Row(h));
            if (Work is { } w) Add(Row(w));
            foreach (var r in Recent.Take(Math.Max(0, max - list.Count - Math.Min(3, Saved.Count())))) Add(new(SuggestionKind.Recent, r, "", null));
            foreach (var p in Saved) Add(Row(p));
            return list;
        }
        bool Has(string s) => s.Contains(text, StringComparison.CurrentCultureIgnoreCase);
        foreach (var p in Places.OrderBy(p => p.Kind == PlaceKind.Place ? 1 : 0).Where(p => Has(p.Name) || Has(p.Query))) Add(Row(p));
        foreach (var r in Recent.Where(Has)) Add(new(SuggestionKind.Recent, r, "", null));
        return list;
    }

    // ───────── lists ─────────

    /// <summary>A plain file name (no folders, no "..").</summary>
    public static bool IsSafeFileName(string? f) => !string.IsNullOrWhiteSpace(f) && f.IndexOfAny(new[] { '/', '\\', ':' }) < 0 && f.Trim('.').Length > 0 && f.Length <= 120;

    public PlaceList? GetList(string id) => Lists.FirstOrDefault(l => l.Id == id);

    /// <summary>A new list; a name already used gets " 2", " 3"…</summary>
    public PlaceList CreateList(string name)
    {
        var l = new PlaceList { Name = UniqueListName(name) };
        Lists.Add(l);
        return l;
    }

    public string UniqueListName(string name)
    {
        name = string.IsNullOrWhiteSpace(name) ? "List" : name.Trim();
        if (name.Length > 80) name = name[..80];
        var n = name;
        for (int i = 2; Lists.Any(l => l.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)); i++) n = $"{name} {i}";
        return n;
    }

    public bool RenameList(string id, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || GetList(id) is not { } l) return false;
        l.Name = name.Trim();
        return true;
    }

    /// <summary>Deletes a list; its places stay saved.</summary>
    public bool DeleteList(string id)
    {
        foreach (var p in Places) p.ListIds.Remove(id);
        return Lists.RemoveAll(l => l.Id == id) > 0;
    }

    public void SetInList(SavedPlace p, string listId, bool on)
    {
        if (GetList(listId) is null) return;
        p.ListIds.Remove(listId);
        if (on) p.ListIds.Add(listId);
    }

    public IEnumerable<SavedPlace> PlacesIn(string listId) => Places.Where(p => p.ListIds.Contains(listId));

    /// <summary>Tidies a loaded file: blank and broken entries go, one Home and one Work, ids filled in, recent list trimmed.</summary>
    public void Normalize()
    {
        Places ??= new();
        Recent ??= new();
        Lists ??= new();
        Lists.RemoveAll(l => l is null);
        var listIds = new HashSet<string>();
        foreach (var l in Lists)
        {
            if (string.IsNullOrWhiteSpace(l.Id) || !listIds.Add(l.Id)) { l.Id = Guid.NewGuid().ToString("N"); listIds.Add(l.Id); }
            if (string.IsNullOrWhiteSpace(l.Name)) l.Name = "List";
            l.Note ??= "";
        }
        Places.RemoveAll(p => p is null || p.Query.Trim().Length == 0 && !p.HasPoint);
        foreach (var p in Places)
        {
            if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString("N");
            if (!Enum.IsDefined(p.Kind)) p.Kind = PlaceKind.Place;
            if (!p.HasPoint) { p.Latitude = null; p.Longitude = null; }
            p.Notes ??= "";
            p.Photos = (p.Photos ?? new()).Where(IsSafeFileName).Distinct().ToList();
            p.ListIds = (p.ListIds ?? new()).Where(listIds.Contains).Distinct().ToList();
            if (string.IsNullOrWhiteSpace(p.Name)) p.Name = p.Kind == PlaceKind.Home ? "Home" : p.Kind == PlaceKind.Work ? "Work" : p.Query.Trim().Length > 0 ? p.Query.Trim() : p.Detail;
        }
        foreach (var kind in new[] { PlaceKind.Home, PlaceKind.Work })
        {
            var extra = Places.Where(p => p.Kind == kind).Skip(1).ToList();
            foreach (var p in extra) Places.Remove(p);
        }
        var ids = new HashSet<string>();
        foreach (var p in Places) if (!ids.Add(p.Id)) { p.Id = Guid.NewGuid().ToString("N"); ids.Add(p.Id); }
        var recent = Recent.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).ToList();
        Recent = new();
        for (int i = recent.Count - 1; i >= 0; i--) AddRecent(recent[i]);
    }
}
