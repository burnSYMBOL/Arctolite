namespace Arctolite.Core.Search.Universal;

/// <summary>
/// Files by name when the Windows Search index can't answer (the service is off): a list of names under the
/// user's own folders (Desktop, Documents, Downloads, Pictures, Music, Videos), built once in the background with
/// limits on depth and count, and rebuilt after a while. Searches that list, never the disk, per keystroke.
/// </summary>
public sealed class FileNameScan
{
    readonly IReadOnlyList<string> _roots;
    readonly object _gate = new();
    List<(string Path, string Name, string Norm, bool Folder, DateTime Modified)>? _names;
    DateTime _builtUtc;
    Task? _building;

    public int MaxEntries { get; init; } = 60_000;
    public int MaxDepth { get; init; } = 6;
    public TimeSpan MaxAge { get; init; } = TimeSpan.FromMinutes(15);

    public FileNameScan(IEnumerable<string> roots) => _roots = roots.Where(r => !string.IsNullOrEmpty(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Names found so far (the list builds in the background on first use and when it's old).</summary>
    public int Count { get { lock (_gate) return _names?.Count ?? 0; } }

    /// <summary>Starts (or waits for) the background scan, up to <paramref name="wait"/>.</summary>
    public async Task EnsureAsync(TimeSpan wait, CancellationToken ct)
    {
        Task build;
        lock (_gate)
        {
            if (_names is not null && DateTime.UtcNow - _builtUtc < MaxAge) return;
            // 3.18: an index build nobody waits on for long: below normal, EcoQoS (restored after).
            _building ??= Task.Run(() => { using (Arctolite.Core.Power.BackgroundQos.Enter(Arctolite.Core.Power.EcoWork.Index)) Build(); });
            build = _building;
        }
        try { await build.WaitAsync(wait, ct).ConfigureAwait(false); }
        catch (TimeoutException) { }
    }

    void Build()
    {
        var list = new List<(string, string, string, bool, DateTime)>();
        var stack = new Stack<(DirectoryInfo Dir, int Depth)>();
        foreach (var r in _roots) { try { if (Directory.Exists(r)) stack.Push((new DirectoryInfo(r), 0)); } catch (Exception) { } }
        while (stack.Count > 0 && list.Count < MaxEntries)
        {
            var (dir, depth) = stack.Pop();
            IEnumerable<FileSystemInfo> items;
            try { items = dir.EnumerateFileSystemInfos().ToList(); }
            catch (Exception) { continue; } // no access
            foreach (var it in items)
            {
                if (list.Count >= MaxEntries) break;
                try
                {
                    if ((it.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || it.Name.StartsWith('.')) continue;
                    bool folder = (it.Attributes & FileAttributes.Directory) != 0;
                    if (folder && Skip(it.Name)) continue;
                    if (!folder && it.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add((it.FullName, it.Name, SearchIndex.Normalize(it.Name), folder, it.LastWriteTime));
                    if (folder && depth + 1 < MaxDepth && (it.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(((DirectoryInfo)it, depth + 1));
                }
                catch (Exception) { }
            }
        }
        lock (_gate)
        {
            _names = list;
            _builtUtc = DateTime.UtcNow;
            _building = null;
        }
    }

    static bool Skip(string name) => name is "node_modules" or "AppData" or "$RECYCLE.BIN" or "bin" or "obj" or "__pycache__" or "packages" or ".git";

    /// <summary>Names containing every word typed; names starting with the query first, then folders, then the newest.</summary>
    public IReadOnlyList<(string Path, string Name, bool Folder, DateTime Modified)> Find(SearchQuery q, int max)
    {
        List<(string Path, string Name, string Norm, bool Folder, DateTime Modified)>? names;
        lock (_gate) names = _names;
        if (names is null || q.Terms.Count == 0) return Array.Empty<(string, string, bool, DateTime)>();
        return names.Where(n => q.Terms.All(t => n.Norm.Contains(t, StringComparison.Ordinal)))
            .Select(n => (n, Score: SearchText.Score(q, n.Name, null, n.Modified)))
            .OrderByDescending(x => x.Score).ThenByDescending(x => x.n.Folder)
            .Take(max).Select(x => (x.n.Path, x.n.Name, x.n.Folder, x.n.Modified)).ToList();
    }
}
