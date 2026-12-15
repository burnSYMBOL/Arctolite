using System.Text.Json;

namespace Arctolite.Core.Files;

/// <summary>
/// Colour tags by path: each path maps to a set of the seven tags, kept as bits (bit 0 = Red … bit 6 = Gray).
/// Paths compare without regard to case, like Windows. Renaming or moving a folder carries the tags of everything
/// inside it along. Not thread-safe on its own (the app's tag store locks around it).
/// </summary>
public sealed class TagMap
{
    public const int Count = 7;
    readonly Dictionary<string, int> _map = new(StringComparer.OrdinalIgnoreCase);

    static string Key(string path) => path.Length > 3 ? path.TrimEnd('\\', '/') : path;

    public int Get(string path) => _map.TryGetValue(Key(path), out var t) ? t : 0;

    public bool Has(string path, int tag) => (Get(path) & (1 << tag)) != 0;

    /// <summary>Sets the tags of a path (0 removes it). True when something changed.</summary>
    public bool Set(string path, int tags)
    {
        tags &= (1 << Count) - 1;
        var k = Key(path);
        if (tags == 0) return _map.Remove(k);
        if (_map.TryGetValue(k, out var old) && old == tags) return false;
        _map[k] = tags;
        return true;
    }

    /// <summary>Moves the tags of a path, and of everything inside it, to a new path. True when something moved.</summary>
    public bool Remap(string from, string to)
    {
        from = Key(from); to = Key(to);
        if (string.Equals(from, to, StringComparison.Ordinal)) return false;
        var moves = _map.Where(kv => string.Equals(kv.Key, from, StringComparison.OrdinalIgnoreCase) || IsUnder(kv.Key, from)).ToList();
        foreach (var (k, v) in moves)
        {
            _map.Remove(k);
            _map[to + k[from.Length..]] = v;
        }
        return moves.Count > 0;
    }

    /// <summary>Copies tags (of a path and everything inside it) to a copy's path.</summary>
    public bool CopyTo(string from, string to)
    {
        from = Key(from); to = Key(to);
        var copies = _map.Where(kv => string.Equals(kv.Key, from, StringComparison.OrdinalIgnoreCase) || IsUnder(kv.Key, from)).ToList();
        foreach (var (k, v) in copies) _map[to + k[from.Length..]] = v;
        return copies.Count > 0;
    }

    static bool IsUnder(string path, string folder) =>
        path.Length > folder.Length + 1 && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (path[folder.Length] is '\\' or '/' || folder.EndsWith('\\') || folder.EndsWith('/'));

    public IEnumerable<string> PathsWith(int tag) => _map.Where(kv => (kv.Value & (1 << tag)) != 0).Select(kv => kv.Key);

    public IReadOnlyDictionary<string, int> All => _map;

    /// <summary>Drops paths for which <paramref name="gone"/> says yes (things deleted outside the app).</summary>
    public int Prune(Func<string, bool> gone)
    {
        var dead = _map.Keys.Where(gone).ToList();
        foreach (var k in dead) _map.Remove(k);
        return dead.Count;
    }

    public string ToJson() => JsonSerializer.Serialize(new Dictionary<string, int>(_map));

    public static TagMap FromJson(string? json)
    {
        var m = new TagMap();
        if (string.IsNullOrWhiteSpace(json)) return m;
        try
        {
            var d = JsonSerializer.Deserialize<Dictionary<string, int>>(json);
            if (d is not null) foreach (var (k, v) in d) if (!string.IsNullOrWhiteSpace(k)) m.Set(k, v);
        }
        catch (JsonException) { }
        return m;
    }

    /// <summary>"0,4" ↔ bits (the text kept in a file's NTFS stream).</summary>
    public static string ToText(int tags) => string.Join(",", Enumerable.Range(0, Count).Where(i => (tags & (1 << i)) != 0));

    public static int FromText(string? text)
    {
        int t = 0;
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (int.TryParse(part, out var i) && i is >= 0 and < Count) t |= 1 << i;
        return t;
    }
}
