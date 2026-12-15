using System.Buffers.Binary;
using System.Text;

namespace Arctolite.Core.Apps.AI.Offline;

/// <summary>One directory entry of a ZIM file.</summary>
/// <param name="Index">Its place in the path-ordered list.</param>
/// <param name="RedirectIndex">For redirects, the entry it points to (else -1).</param>
public sealed record ZimEntry(int Index, char Namespace, string Path, string Title, string? MimeType, int Cluster, int Blob, int RedirectIndex)
{
    public bool IsRedirect => RedirectIndex >= 0;
    public bool IsArticle => MimeType is not null && MimeType.StartsWith("text/html", StringComparison.Ordinal);
}

/// <summary>
/// A read-only reader for Kiwix ZIM files (https://wiki.openzim.org/wiki/ZIM_file_format): the header, the MIME list,
/// the path- and title-ordered entry lists, directory entries (content, redirects) and clusters (uncompressed or
/// Zstandard; old XZ files are refused with a clear message). Thread-safe: every read opens its own view of the file.
/// Entries are looked up by binary search; recently used clusters are kept decompressed.
/// </summary>
public sealed class ZimArchive : IDisposable
{
    public const uint Magic = 72173914; // 0x044D495A, "ZIM\x04"

    readonly string _path;
    readonly FileStream _file;
    readonly object _io = new();
    readonly List<string> _mimes = new();
    readonly long _pathPtrPos, _titlePtrPos, _clusterPtrPos, _checksumPos;
    readonly int[]? _titleOrder;
    readonly Dictionary<int, ClusterData> _clusterCache = new();
    readonly LinkedList<int> _clusterLru = new();
    const int CachedClusters = 8;

    public int EntryCount { get; }
    public int ClusterCount { get; }
    public ushort MajorVersion { get; }
    public ushort MinorVersion { get; }
    public uint MainPage { get; }
    public long FileSize { get; }
    /// <summary>Where articles live: 'C' in the new namespace scheme (minor version ≥ 1), 'A' in older files.</summary>
    public char ContentNamespace { get; }

    public ZimArchive(string path)
    {
        _path = path;
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        try
        {
        FileSize = _file.Length;
        Span<byte> h = stackalloc byte[80];
        ReadExactly(0, h);
        if (BinaryPrimitives.ReadUInt32LittleEndian(h) != Magic) throw new InvalidDataException(System.IO.Path.GetFileName(path) + " isn't a ZIM file.");
        MajorVersion = BinaryPrimitives.ReadUInt16LittleEndian(h[4..]);
        MinorVersion = BinaryPrimitives.ReadUInt16LittleEndian(h[6..]);
        EntryCount = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(h[24..]));
        ClusterCount = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(h[28..]));
        _pathPtrPos = (long)BinaryPrimitives.ReadUInt64LittleEndian(h[32..]);
        _titlePtrPos = (long)BinaryPrimitives.ReadUInt64LittleEndian(h[40..]);
        _clusterPtrPos = (long)BinaryPrimitives.ReadUInt64LittleEndian(h[48..]);
        long mimePos = (long)BinaryPrimitives.ReadUInt64LittleEndian(h[56..]);
        MainPage = BinaryPrimitives.ReadUInt32LittleEndian(h[64..]);
        _checksumPos = (long)BinaryPrimitives.ReadUInt64LittleEndian(h[72..]);
        if (MajorVersion is not (5 or 6)) throw new InvalidDataException($"ZIM version {MajorVersion} isn't supported.");
        if (_pathPtrPos <= 0 || _pathPtrPos + 8L * EntryCount > FileSize || _clusterPtrPos <= 0 || _clusterPtrPos + 8L * ClusterCount > FileSize)
            throw new InvalidDataException("The ZIM file is damaged (its entry lists point outside the file).");
        ReadMimes(mimePos);
        ContentNamespace = MinorVersion >= 1 ? 'C' : 'A';
        // The title-ordered list: the header's (older files), else X/listing/titleOrdered/v0 (every entry) or v1 (front articles only, as Kiwix ships).
        if (_titlePtrPos > 0 && _titlePtrPos != -1 && _titlePtrPos + 4L * EntryCount <= FileSize)
            _titleOrder = null; // read on demand from the file
        else if ((FindByPath('X', "listing/titleOrdered/v0") ?? FindByPath('X', "listing/titleOrdered/v1")) is { } listing && ReadBlob(listing) is { } data)
            _titleOrder = Enumerable.Range(0, data.Length / 4).Select(i => (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i * 4))).ToArray();
        else _titlePtrPos = 0;
        }
        catch (Exception ex)
        {
            // Don't leave the file open (and locked on Windows) when it can't be read; damaged numbers become one clear error.
            _file.Dispose();
            if (ex is OverflowException or ArgumentException or IndexOutOfRangeException) throw new InvalidDataException("The ZIM file is damaged.", ex);
            throw;
        }
    }

    public string FilePath => _path;
    public bool HasTitleIndex => _titleOrder is not null || _titlePtrPos > 0;
    int TitleCount => _titleOrder?.Length ?? (_titlePtrPos > 0 ? EntryCount : 0);

    void ReadMimes(long pos)
    {
        var buf = new byte[4096];
        int n = ReadAt(pos, buf);
        var sb = new List<byte>();
        int i = 0;
        while (true)
        {
            if (i >= n) { pos += n; n = ReadAt(pos, buf); i = 0; if (n == 0) break; }
            byte b = buf[i++];
            if (b == 0)
            {
                if (sb.Count == 0) break;
                _mimes.Add(Encoding.UTF8.GetString(sb.ToArray()));
                sb.Clear();
                if (_mimes.Count > 1000) throw new InvalidDataException("The ZIM file's MIME list is damaged.");
            }
            else sb.Add(b);
        }
    }

    int ReadAt(long pos, Span<byte> into)
    {
        lock (_io)
        {
            _file.Position = pos;
            int total = 0;
            while (total < into.Length)
            {
                int r = _file.Read(into[total..]);
                if (r == 0) break;
                total += r;
            }
            return total;
        }
    }

    void ReadExactly(long pos, Span<byte> into)
    {
        if (ReadAt(pos, into) != into.Length) throw new EndOfStreamException("The ZIM file ended early.");
    }

    long ReadU64(long pos) { Span<byte> b = stackalloc byte[8]; ReadExactly(pos, b); return (long)BinaryPrimitives.ReadUInt64LittleEndian(b); }
    uint ReadU32(long pos) { Span<byte> b = stackalloc byte[4]; ReadExactly(pos, b); return BinaryPrimitives.ReadUInt32LittleEndian(b); }

    // ───────── entries ─────────

    /// <summary>The entry at <paramref name="index"/> in path order.</summary>
    public ZimEntry Entry(int index)
    {
        if ((uint)index >= (uint)EntryCount) throw new ArgumentOutOfRangeException(nameof(index));
        long pos = ReadU64(_pathPtrPos + 8L * index);
        // A directory entry is small: fixed fields plus two short strings (a long title needs a second read).
        var buf = new byte[512];
        int n = ReadAt(pos, buf);
        if (n < 12) throw new InvalidDataException("A ZIM directory entry is cut off.");
        ushort mime = BinaryPrimitives.ReadUInt16LittleEndian(buf);
        char ns = (char)buf[3];
        int cluster = -1, blob = -1, redirect = -1;
        int off;
        if (mime == 0xFFFF) { redirect = (int)BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(8)); off = 12; }
        else if (mime is 0xFFFE or 0xFFFD) off = 8; // link target / deleted (old files)
        else
        {
            if (n < 16) throw new InvalidDataException("A ZIM directory entry is cut off.");
            cluster = (int)BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(8));
            blob = (int)BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(12));
            off = 16;
        }
        string path = ZString(ref buf, ref n, pos, ref off);
        string title = ZString(ref buf, ref n, pos, ref off);
        string? mimeName = mime < _mimes.Count ? _mimes[mime] : null;
        return new ZimEntry(index, ns, path, title.Length == 0 ? path : title, mimeName, cluster, blob, redirect);
    }

    string ZString(ref byte[] buf, ref int n, long pos, ref int off)
    {
        while (true)
        {
            int end = Array.IndexOf(buf, (byte)0, off, Math.Max(0, n - off));
            if (end >= 0)
            {
                var s = Encoding.UTF8.GetString(buf, off, end - off);
                off = end + 1;
                return s;
            }
            if (n < buf.Length || buf.Length >= 1 << 16) throw new InvalidDataException("A ZIM directory entry has no end.");
            Array.Resize(ref buf, buf.Length * 4);
            n = ReadAt(pos, buf);
        }
    }

    /// <summary>The entry a redirect leads to (following up to 8 hops), or the entry itself.</summary>
    public ZimEntry Resolve(ZimEntry e)
    {
        for (int hop = 0; e.IsRedirect && hop < 8; hop++) e = Entry(e.RedirectIndex);
        return e;
    }

    static int CompareKey(char ns, byte[] key, char ns2, byte[] key2)
    {
        if (ns != ns2) return ns.CompareTo(ns2);
        return key.AsSpan().SequenceCompareTo(key2);
    }

    /// <summary>An entry by namespace and path ("C", "Crocodile"), or null.</summary>
    public ZimEntry? FindByPath(char ns, string path)
    {
        var key = Encoding.UTF8.GetBytes(path);
        int lo = 0, hi = EntryCount - 1;
        while (lo <= hi)
        {
            int mid = (int)(((uint)lo + (uint)hi) >> 1);
            var e = Entry(mid);
            int c = CompareKey(e.Namespace, Encoding.UTF8.GetBytes(e.Path), ns, key);
            if (c == 0) return e;
            if (c < 0) lo = mid + 1; else hi = mid - 1;
        }
        return null;
    }

    /// <summary>The entry index at position <paramref name="i"/> of the title-ordered list.</summary>
    int TitleAt(int i) => _titleOrder is { } t ? t[i] : (int)ReadU32(_titlePtrPos + 4L * i);

    /// <summary>The first position in title order whose (namespace, title) is ≥ the key.</summary>
    int LowerBoundTitle(char ns, byte[] key)
    {
        int lo = 0, hi = TitleCount;
        while (lo < hi)
        {
            int mid = (int)(((uint)lo + (uint)hi) >> 1);
            var e = Entry(TitleAt(mid));
            if (CompareKey(e.Namespace, Encoding.UTF8.GetBytes(e.Title), ns, key) < 0) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    /// <summary>An article by its exact title (case-sensitive, as Wikipedia writes it), redirects followed; or null.</summary>
    public ZimEntry? FindByTitle(string title)
    {
        if (!HasTitleIndex) return FindByPath(ContentNamespace, title.Replace(' ', '_')) is { } p ? Resolve(p) : null;
        var key = Encoding.UTF8.GetBytes(title);
        int i = LowerBoundTitle(ContentNamespace, key);
        if (i < TitleCount)
        {
            var e = Entry(TitleAt(i));
            if (e.Namespace == ContentNamespace && e.Title == title) return Resolve(e);
        }
        // Some files title entries by path only ("Crocodile" vs "Crocodile_(disambiguation)").
        return FindByPath(ContentNamespace, title.Replace(' ', '_')) is { } byPath ? Resolve(byPath) : null;
    }

    /// <summary>Up to <paramref name="max"/> articles whose title starts with <paramref name="prefix"/> (case-sensitive).</summary>
    public IReadOnlyList<ZimEntry> TitlesStartingWith(string prefix, int max = 10)
    {
        var list = new List<ZimEntry>();
        if (!HasTitleIndex || prefix.Length == 0) return list;
        int i = LowerBoundTitle(ContentNamespace, Encoding.UTF8.GetBytes(prefix));
        for (; i < TitleCount && list.Count < max; i++)
        {
            var e = Entry(TitleAt(i));
            if (e.Namespace != ContentNamespace || !e.Title.StartsWith(prefix, StringComparison.Ordinal)) break;
            list.Add(e);
        }
        return list;
    }

    /// <summary>Every entry in the content namespace, in path order (for building a search index).</summary>
    public IEnumerable<ZimEntry> ContentEntries()
    {
        // The namespaces are contiguous in path order: find where the content namespace starts.
        int lo = 0, hi = EntryCount;
        while (lo < hi)
        {
            int mid = (int)(((uint)lo + (uint)hi) >> 1);
            if (Entry(mid).Namespace < ContentNamespace) lo = mid + 1; else hi = mid;
        }
        for (int i = lo; i < EntryCount; i++)
        {
            var e = Entry(i);
            if (e.Namespace != ContentNamespace) yield break;
            yield return e;
        }
    }

    /// <summary>The main page (W/mainPage or the header's), or null.</summary>
    public ZimEntry? MainEntry()
    {
        if (MainPage != uint.MaxValue && MainPage < EntryCount) return Resolve(Entry((int)MainPage));
        return FindByPath('W', "mainPage") is { } w ? Resolve(w) : null;
    }

    /// <summary>A metadata value (M/Title, M/Date, M/Language, M/Description…), or null.</summary>
    public string? Metadata(string name) => FindByPath('M', name) is { } e && ReadBlob(e) is { } b ? Encoding.UTF8.GetString(b) : null;

    // ───────── content ─────────

    /// <summary>The content of an entry (redirects followed), or null for entries without content.</summary>
    public byte[]? ReadBlob(ZimEntry e)
    {
        e = Resolve(e);
        if (e.Cluster < 0 || e.Cluster >= ClusterCount) return null;
        var cluster = Cluster(e.Cluster);
        // The decompressed cluster: [info byte stripped] offsets (4 or 8 bytes each; the first = size of the list), then blobs.
        bool extended = cluster.Extended;
        int size = extended ? 8 : 4;
        var d = cluster.Data;
        if (d.Length < size) throw new InvalidDataException("A ZIM cluster is damaged.");
        long first = extended ? (long)BinaryPrimitives.ReadUInt64LittleEndian(d) : BinaryPrimitives.ReadUInt32LittleEndian(d);
        if (first < size || first > d.Length) throw new InvalidDataException("A ZIM cluster is damaged.");
        int blobs = (int)(first / size) - 1;
        if (e.Blob < 0 || e.Blob >= blobs) return null;
        long Offset(int k) => extended ? (long)BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(k * 8)) : BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(k * 4));
        long start = Offset(e.Blob), end = Offset(e.Blob + 1);
        if (start < 0 || end > d.Length || end < start) throw new InvalidDataException("A ZIM cluster is damaged.");
        return d.AsSpan((int)start, (int)(end - start)).ToArray();
    }

    /// <summary>The text of an entry as UTF-8 (HTML for articles).</summary>
    public string? ReadText(ZimEntry e) => ReadBlob(e) is { } b ? Encoding.UTF8.GetString(b) : null;

    readonly record struct ClusterData(byte[] Data, bool Extended);

    ClusterData Cluster(int index)
    {
        lock (_clusterCache)
        {
            if (_clusterCache.TryGetValue(index, out var hit))
            {
                _clusterLru.Remove(index);
                _clusterLru.AddFirst(index);
                return hit;
            }
        }
        long pos = ReadU64(_clusterPtrPos + 8L * index);
        long end = index + 1 < ClusterCount ? ReadU64(_clusterPtrPos + 8L * (index + 1)) : (_checksumPos > 0 ? _checksumPos : FileSize);
        if (pos <= 0 || end > FileSize || end <= pos || end - pos > MaxClusterBytes) throw new InvalidDataException("A ZIM cluster is out of place.");
        var raw = new byte[end - pos];
        ReadExactly(pos, raw);
        byte info = raw[0];
        int compression = info & 0x0F;
        byte[] data = compression switch
        {
            0 or 1 => raw[1..],
            5 => Zstd(raw.AsSpan(1)),
            4 => throw new NotSupportedException("This ZIM file uses XZ compression (files from before 2021). Please download a newer one."),
            _ => throw new NotSupportedException($"ZIM compression type {compression} isn't supported."),
        };
        var cd = new ClusterData(data, (info & 0x10) != 0);
        lock (_clusterCache)
        {
            if (_clusterCache.TryAdd(index, cd)) _clusterLru.AddFirst(index);
            while (_clusterLru.Count > CachedClusters) { _clusterCache.Remove(_clusterLru.Last!.Value); _clusterLru.RemoveLast(); }
        }
        return cd;
    }

    /// <summary>The most a cluster may take, compressed or unpacked (Kiwix writes ~2 MB clusters; a damaged or hostile file mustn't exhaust memory).</summary>
    const long MaxClusterBytes = 256L << 20;

    static byte[] Zstd(ReadOnlySpan<byte> compressed)
    {
        using var input = new MemoryStream(compressed.ToArray(), writable: false);
        using var z = new ZstdSharp.DecompressionStream(input);
        using var output = new MemoryStream((int)Math.Min(compressed.Length * 4L, 16L << 20));
        var buf = new byte[1 << 16];
        int n;
        try
        {
            while ((n = z.Read(buf, 0, buf.Length)) > 0)
            {
                if (output.Length + n > MaxClusterBytes) throw new InvalidDataException("A ZIM cluster unpacks to more than it should.");
                output.Write(buf, 0, n);
            }
        }
        catch (Exception ex) when (ex is not InvalidDataException) { throw new InvalidDataException("A ZIM cluster couldn't be unpacked.", ex); }
        return output.ToArray();
    }

    public void Dispose() => _file.Dispose();
}
