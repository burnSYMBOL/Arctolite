using System.Text;
using Arctolite.Core.Apps.Photos;
using Arctolite.Services;

namespace Arctolite.UI.Photos;

/// <summary>What is known about one file. Read once, then kept (index.bin in the app's data folder).</summary>
public sealed class PhotoFacts
{
    public long Bytes, Stamp;
    /// <summary>When it was taken, by the file's own note; 0: it has none.</summary>
    public long Taken; public double Lat = double.NaN, Lon = double.NaN; public int W, H; public float Seconds;
    /// <summary>Looked at with Vision (only when "search by what's in the pictures" is on). <see cref="Labels"/> as "|dog|beach|".</summary>
    public bool Seen; public string Labels = "", Text = ""; public byte Faces;
    /// <summary>The picture's rough shapes in 64 bits, for finding look-alikes; 0: not made yet.</summary>
    public ulong Hash;
    public bool HasPlace => !double.IsNaN(Lat);
}

/// <summary>
/// The library's memory: when and where each picture was taken, and, if wanted, what it shows. Filled beside the UI at the
/// lowest priority, only for files that are new or changed, and written down now and then. A file that is only in iCloud is left alone.
/// </summary>
public static class PhotoIndex
{
    static readonly Dictionary<string, PhotoFacts> All = new(StringComparer.Ordinal); static bool _read, _dirty; static readonly Lock One = new(); const int Version = 1;
    static string At => Path.Combine(AppHost.DataDir(PhotosApp.Info), "index.bin");
    internal static int FilesRead, Looked;

    public static PhotoFacts? Get(PhotoItem i) { lock (One) { Read(); return All.TryGetValue(i.Path, out var f) && f.Bytes == i.Bytes && f.Stamp == i.Stamp ? f : null; } }
    /// <summary>A photo under this path was read before (whatever it looked like).</summary>
    public static bool Knows(string path) { lock (One) { Read(); return All.ContainsKey(path); } }
    public static void Moved(string from, string to) { lock (One) { Read(); if (All.Remove(from, out var f)) { All[to] = f; _dirty = true; } } }
    internal static void Forget() { lock (One) { All.Clear(); _read = false; _dirty = false; } }

    static void Read()
    {
        if (_read) return; _read = true;
        try
        {
            if (!File.Exists(At)) return; using var r = new BinaryReader(new BufferedStream(File.OpenRead(At), 1 << 16), Encoding.UTF8); if (r.ReadInt32() != 0x58495041 || r.ReadInt32() != Version) return; int n = r.ReadInt32();
            for (int i = 0; i < n; i++) { var p = r.ReadString(); All[p] = new PhotoFacts { Bytes = r.ReadInt64(), Stamp = r.ReadInt64(), Taken = r.ReadInt64(), Lat = r.ReadDouble(), Lon = r.ReadDouble(), W = r.ReadInt32(), H = r.ReadInt32(), Seconds = r.ReadSingle(), Seen = r.ReadBoolean(), Labels = r.ReadString(), Text = r.ReadString(), Faces = r.ReadByte(), Hash = r.ReadUInt64() }; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or FormatException) { Log.Note("Photo index: " + e.GetType().Name); }
    }
    /// <summary>Writes it down when something is new. <paramref name="alive"/>: everything in the library now; what is gone for good is dropped once there is a lot of it.</summary>
    public static void Save(IReadOnlyList<PhotoItem>? alive = null)
    {
        byte[] file; lock (One)
        {
            if (!_dirty) return; _dirty = false; if (alive is not null && All.Count > alive.Count * 2 + 500) { var keep = alive.Select(i => i.Path).ToHashSet(StringComparer.Ordinal); foreach (var p in All.Keys.Where(p => !keep.Contains(p)).ToList()) All.Remove(p); }
            using var m = new MemoryStream(); using var w = new BinaryWriter(m, Encoding.UTF8); w.Write(0x58495041); w.Write(Version); w.Write(All.Count); foreach (var (p, f) in All) { w.Write(p); w.Write(f.Bytes); w.Write(f.Stamp); w.Write(f.Taken); w.Write(f.Lat); w.Write(f.Lon); w.Write(f.W); w.Write(f.H); w.Write(f.Seconds); w.Write(f.Seen); w.Write(f.Labels); w.Write(f.Text); w.Write(f.Faces); w.Write(f.Hash); } w.Flush(); file = m.ToArray();
        }
        try { Storage.Put(At, file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Note("Photo index: " + e.GetType().Name); }
    }

    /// <summary>The items with the date each was taken, as far as it is known, in order.</summary>
    public static List<PhotoItem> Dated(List<PhotoItem> items, IReadOnlyDictionary<string, long>? byHand = null)
    {
        lock (One) { Read(); for (int i = 0; i < items.Count; i++) { var p = items[i]; if (All.TryGetValue(p.Path, out var f) && f.Taken != 0 && f.Bytes == p.Bytes && f.Stamp == p.Stamp && p.Date.Ticks != f.Taken) items[i] = p.On(new DateTime(f.Taken, DateTimeKind.Local)); } }
        // Apple Photos knows better: a date may have been changed there.
        if (AppleLists.Now is { } l) for (int i = 0; i < items.Count; i++) if (items[i].ReadOnly && AppleLists.IdOf(items[i].Path) is { } id && l.All.TryGetValue(id, out var o)) items[i] = items[i].On(o.At);
        if (byHand is { Count: > 0 }) for (int i = 0; i < items.Count; i++) if (byHand.TryGetValue(items[i].Path, out var t)) items[i] = items[i].On(new DateTime(t, DateTimeKind.Local));
        items.Sort((a, b) => a.Date.CompareTo(b.Date) is var c and not 0 ? c : string.CompareOrdinal(a.Path, b.Path)); return items;
    }

    /// <summary>Reads when and where for every file not read yet. Returns whether anything was new.</summary>
    public static bool Learn(IReadOnlyList<PhotoItem> items, CancellationToken ct, Action<int, int>? told = null)
    {
        var todo = items.Where(i => !i.InCloud && Get(i) is null).ToList(); if (todo.Count == 0) return false; int done = 0;
        Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = 3 }, (i, loop) =>
        {
            if (ct.IsCancellationRequested) { loop.Stop(); return; } Ph.Facts? f = null; try { f = i.IsVideo ? Ph.Video(i.Path) : Ph.Photo(i.Path); } catch (Exception e) when (e is System.Text.Json.JsonException or IOException) { } Interlocked.Increment(ref FilesRead);
            lock (One) { All[i.Path] = new PhotoFacts { Bytes = i.Bytes, Stamp = i.Stamp, Taken = f?.Taken?.Ticks ?? 0, Lat = f?.Lat ?? double.NaN, Lon = f?.Lon ?? double.NaN, W = f?.W ?? 0, H = f?.H ?? 0, Seconds = (float)(f?.Seconds ?? 0) }; _dirty = true; } int n = Interlocked.Increment(ref done); if (n % 500 == 0) told?.Invoke(n, todo.Count);
        });
        Save(items); return true;
    }

    /// <summary>Looks at every picture not looked at yet, one after the other, newest first. Slow on purpose: it may take the evening, nobody should feel it.</summary>
    public static void LookAtAll(IReadOnlyList<PhotoItem> items, CancellationToken ct, Action<int, int> told)
    {
        var todo = items.Where(i => !i.InCloud && Get(i) is not { Seen: true }).Reverse().ToList(); int done = 0; var last = Environment.TickCount64; told(items.Count - todo.Count, items.Count);
        foreach (var i in todo)
        {
            if (ct.IsCancellationRequested) break; if (Get(i) is not { } f) { Learn([i], ct); if (Get(i) is not { } g) continue; f = g; }
            var px = i.IsVideo ? Imaging.VideoPixels(i.Path, 1024) : Imaging.Load(i.Path, 1280); var r = px is null ? null : Ph.Look(px, words: !i.IsVideo); lock (One) { f.Seen = true; if (r is { } x) { f.Labels = x.Labels.Length == 0 ? "" : "|" + string.Join('|', x.Labels) + "|"; f.Text = x.Text.Trim(); f.Faces = (byte)Math.Min(255, x.Faces); } if (px is not null && f.Hash == 0) f.Hash = Alike.Hash(px); _dirty = true; } Looked++;
            done++; if (Environment.TickCount64 - last > 400 || done == todo.Count) { last = Environment.TickCount64; told(items.Count - todo.Count + done, items.Count); } if (done % 400 == 0) Save();
        }
        Save();
    }
    internal static void SetHash(PhotoItem i, ulong h) { lock (One) { if (All.TryGetValue(i.Path, out var f)) { f.Hash = h; _dirty = true; } } }

    /// <summary>What the pictures show most, for suggestions.</summary>
    public static List<(string Label, int Count)> Labels(int most)
    {
        var n = new Dictionary<string, int>(); lock (One) foreach (var f in All.Values) if (f.Labels.Length > 0) foreach (var l in f.Labels.Split('|', StringSplitOptions.RemoveEmptyEntries)) if (!Dull.Contains(l)) n[l] = n.GetValueOrDefault(l) + 1; return n.OrderByDescending(x => x.Value).Take(most).Select(x => (x.Key, x.Value)).ToList();
    }
    static readonly HashSet<string> Dull = ["outdoor", "structure", "material", "conveyance", "adult", "clothing", "machine", "consumer electronics", "document", "printed page", "wood processed", "textile", "land", "liquid", "container", "raw glass", "housewares"];
}

/// <summary>Finds pictures that are the same or nearly: the same file twice, a smaller copy, two shots of one moment.</summary>
public static class Alike
{
    /// <summary>Which of 8 × 8 parts is lighter than its right neighbour: hardly changed by size, format or a little light.</summary>
    public static ulong Hash(Pixels p)
    {
        var l = new double[72]; for (int y = 0; y < 8; y++) for (int x = 0; x < 9; x++) { int x0 = x * p.W / 9, x1 = Math.Max(x0 + 1, (x + 1) * p.W / 9), y0 = y * p.H / 8, y1 = Math.Max(y0 + 1, (y + 1) * p.H / 8), sx = Math.Max(1, (x1 - x0) / 8), sy = Math.Max(1, (y1 - y0) / 8), n = 0; double s = 0; for (int j = y0; j < y1 && j < p.H; j += sy) for (int i = x0; i < x1 && i < p.W; i += sx) { int o = (j * p.W + i) * 4; s += p.Data[o] * 0.11 + p.Data[o + 1] * 0.59 + p.Data[o + 2] * 0.3; n++; } l[y * 9 + x] = n == 0 ? 0 : s / n; }
        ulong h = 0; for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) if (l[y * 9 + x] > l[y * 9 + x + 1] + 0.4) h |= 1UL << (y * 8 + x); return h == 0 ? 1 : h;
    }
    public sealed record Group(List<PhotoItem> Items, bool Exact);

    /// <summary>Groups of look-alikes, each with the one worth keeping first (the biggest picture, then the biggest file, then the oldest).</summary>
    public static List<Group> Find(IReadOnlyList<PhotoItem> items, CancellationToken ct, Action<int, int>? told = null)
    {
        var all = items.Where(i => !i.InCloud).ToList(); var group = new Dictionary<string, int>(); var groups = new List<List<PhotoItem>>(); var exact = new List<bool>();
        // The same file: the same size, then the same content.
        foreach (var same in all.GroupBy(i => (i.Bytes, i.IsVideo)).Where(g => g.Count() > 1 && g.Key.Bytes > 0)) { if (ct.IsCancellationRequested) return []; foreach (var g in same.GroupBy(i => Sum(i.Path)).Where(g => g.Key is not null && g.Count() > 1)) { foreach (var i in g) group[i.Path] = groups.Count; groups.Add([.. g]); exact.Add(true); } }
        // The same picture: one small look at each, kept for the next time.
        var pics = all.Where(i => !i.IsVideo).ToList(); PhotoIndex.Learn(pics, ct); int done = 0; var hash = new ulong[pics.Count]; Parallel.For(0, pics.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, (n, loop) => { if (ct.IsCancellationRequested) { loop.Stop(); return; } var i = pics[n]; var f = PhotoIndex.Get(i); ulong h = f?.Hash ?? 0; if (h == 0 && Imaging.Load(i.Path, 200) is { } p) { h = Hash(p); PhotoIndex.SetHash(i, h); } hash[n] = h; int d = Interlocked.Increment(ref done); if (d % 100 == 0) told?.Invoke(d, pics.Count); }); if (ct.IsCancellationRequested) return [];
        double Shape(PhotoItem i) => PhotoIndex.Get(i) is { W: > 0, H: > 0 } f ? (double)f.W / f.H : 0; void Join(int a, int b) { var (x, y) = (pics[a], pics[b]); if (Math.Abs(Shape(x) - Shape(y)) > 0.03) return; int gx = group.GetValueOrDefault(x.Path, -1), gy = group.GetValueOrDefault(y.Path, -1); if (gx >= 0 && gx == gy) return; if (gx < 0 && gy < 0) { group[x.Path] = group[y.Path] = groups.Count; groups.Add([x, y]); exact.Add(false); } else if (gx >= 0 && gy >= 0) { groups[gx].AddRange(groups[gy]); foreach (var i in groups[gy]) group[i.Path] = gx; groups[gy] = []; exact[gx] = false; } else { int g = Math.Max(gx, gy); var one = gx < 0 ? x : y; group[one.Path] = g; groups[g].Add(one); exact[g] = false; } }
        // Nearly the same: at most 5 of 64 parts differ, so at least one of 8 bytes is the same or one bit off; looked up byte by byte.
        var table = new Dictionary<(int, byte), List<int>>(); static bool Plain(ulong h) => System.Numerics.BitOperations.PopCount(h) is < 6 or > 58; // (a blank page or a black frame looks like every other)
        for (int n = 0; n < pics.Count; n++) { if (hash[n] == 0) continue; var tried = new HashSet<int>(); bool plain = Plain(hash[n]); for (int k = 0; k < 8; k++) { byte v = (byte)(hash[n] >> (k * 8)); if (table.TryGetValue((k, v), out var l)) foreach (var o in l) if (tried.Add(o) && System.Numerics.BitOperations.PopCount(hash[n] ^ hash[o]) <= (plain ? 0 : 4) && (!plain || pics[n].Bytes == pics[o].Bytes)) Join(o, n); } for (int k = 0; k < 8; k++) { byte v = (byte)(hash[n] >> (k * 8)); if (!table.TryGetValue((k, v), out var l)) table[(k, v)] = l = []; if (l.Count < 3000) l.Add(n); } }
        PhotoIndex.Save(); long Area(PhotoItem i) => PhotoIndex.Get(i) is { } f ? (long)f.W * f.H : 0; return groups.Select((g, n) => (g, n)).Where(x => x.g.Count > 1).Select(x => new Group(x.g.OrderByDescending(i => i.ReadOnly).ThenByDescending(Area).ThenByDescending(i => i.Bytes).ThenBy(i => i.Name.Contains(" (") || i.Name.Contains(" copy") ? 1 : 0).ThenBy(i => i.Date).ToList(), exact[x.n])).OrderByDescending(g => g.Exact).ThenByDescending(g => g.Items[0].Date).ToList();
    }
    public static bool SameFile(string a, string b) => Sum(a) is { } x && x == Sum(b);
    static string? Sum(string path) { try { using var f = File.OpenRead(path); return Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(f)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }
}
