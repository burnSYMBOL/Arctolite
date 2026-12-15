namespace Arctolite.Core.Apps.AI;

/// <summary>
/// "Search my files": indexes the readable documents in <see cref="AISettings.LibraryFolders"/> into the documents
/// FTS table (path, modified time and size kept, so a later run only reads new or changed files and removes deleted
/// ones), on its own below-normal-priority thread so answers never wait for it; and turns the best-matching files
/// into sources for a question.
/// </summary>
public static class Library
{
    /// <summary>Files bigger than this aren't indexed.</summary>
    public const long MaxFileBytes = 20L * 1024 * 1024;
    /// <summary>At most this many files are indexed (the first found, folder by folder).</summary>
    public const int MaxFiles = 5000;
    /// <summary>Text kept per file.</summary>
    public const int MaxCharsPerFile = 300_000;

    static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "bin", "obj", "$RECYCLE.BIN", "System Volume Information", "AppData", "Library", "__pycache__", "venv", ".venv",
    };

    static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>The files that would be indexed (hidden and system files and folders skipped; capped).</summary>
    public static List<FileInfo> Files(IEnumerable<string> folders, CancellationToken ct = default)
    {
        var list = new List<FileInfo>();
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var opts = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        foreach (var root in folders.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => Path.GetFullPath(Environment.ExpandEnvironmentVariables(f.Trim()))).Distinct())
        {
            if (!Directory.Exists(root)) continue;
            var stack = new Stack<(string Dir, int Depth)>();
            stack.Push((root, 0));
            while (stack.Count > 0 && list.Count < MaxFiles)
            {
                ct.ThrowIfCancellationRequested();
                var (dir, depth) = stack.Pop();
                try
                {
                    foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", opts))
                    {
                        if (list.Count >= MaxFiles) break;
                        if (f.Name.StartsWith('.') || f.Name.StartsWith("~$", StringComparison.Ordinal) || !DocumentReader.CanRead(f.Name) || f.Length > MaxFileBytes || f.Length == 0) continue;
                        if (seen.Add(f.FullName)) list.Add(f);
                    }
                    if (depth < 12)
                        foreach (var d in new DirectoryInfo(dir).EnumerateDirectories("*", opts).OrderByDescending(d => d.Name, StringComparer.OrdinalIgnoreCase))
                            if (!d.Name.StartsWith('.') && !SkipDirs.Contains(d.Name)) stack.Push((d.FullName, depth + 1));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
        }
        return list;
    }

    /// <summary>
    /// Brings the index up to date with the folders: new and changed files are read, deleted ones (and ones no
    /// longer in a library folder) removed. Runs on a below-normal-priority thread; one run at a time.
    /// </summary>
    public static Task IndexAsync(AIStore store, IReadOnlyList<string> folders, IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Gate.Wait(ct);
                try { using (Arctolite.Core.Power.BackgroundQos.Enter(Arctolite.Core.Power.EcoWork.Index)) Index(store, folders, progress, ct); }
                finally { Gate.Release(); }
                tcs.TrySetResult();
            }
            catch (OperationCanceledException) { tcs.TrySetCanceled(ct); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Arctolite AI library index" };
        thread.Start();
        return tcs.Task;
    }

    /// <summary>
    /// The indexing itself (synchronous). Returns how many files were (re)read. A file that can't be read for any reason
    /// (a parser bug on a malformed file included) is logged and skipped: one file never stops the rest.
    /// <paramref name="reader"/> replaces <see cref="DocumentReader.Read"/> (tests).
    /// </summary>
    public static int Index(AIStore store, IReadOnlyList<string> folders, IProgress<(int Done, int Total)>? progress, CancellationToken ct, Func<string, AIDocument?>? reader = null)
    {
        reader ??= DocumentReader.Read;
        var files = Files(folders, ct);
        var known = store.LibraryFiles();
        var present = new HashSet<string>(known.Comparer);
        int done = 0, read = 0;
        progress?.Report((0, files.Count));
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            present.Add(f.FullName);
            try
            {
                var modified = f.LastWriteTimeUtc;
                if (!(known.TryGetValue(f.FullName, out var k) && k.ModifiedTicks == modified.Ticks && k.Size == f.Length))
                {
                    var doc = reader(f.FullName) ?? new AIDocument(f.FullName, Path.GetFileNameWithoutExtension(f.Name), "");
                    if (doc.Text.Length > MaxCharsPerFile) doc = doc with { Text = doc.Text[..MaxCharsPerFile] };
                    // Unreadable files are remembered (with no text) so they aren't tried again until they change.
                    store.IndexLibraryDocument(doc, modified, f.Length);
                    read++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Debug.WriteLine($"AI library: skipped {f.FullName}: {ex.GetType().Name}: {ex.Message}");
            }
            progress?.Report((++done, files.Count));
        }
        foreach (var path in known.Keys)
            if (!present.Contains(path)) store.RemoveDocument(path);
        return read;
    }

    /// <summary>
    /// The library files that best match a question, as sources: each file's best passages (in page order, page
    /// markers kept for citations) under a file:/// address.
    /// </summary>
    public static List<(string Url, string Title, string Text)> Search(AIStore store, string question, int maxFiles = 3, int passagesPerFile = 10)
    {
        var result = new List<(string, string, string)>();
        foreach (var doc in store.SearchLibrary(question, maxFiles))
        {
            if (string.IsNullOrWhiteSpace(doc.Text)) continue;
            var passages = AIText.Passages(0, doc.Text);
            if (passages.Count == 0) continue;
            var bm = new Bm25(passages.Select(p => p.Text));
            var scores = bm.ScoreAll(doc.Title + " " + question);
            var best = Enumerable.Range(0, passages.Count).OrderByDescending(i => scores[i]).Take(passagesPerFile).OrderBy(i => i).Select(i => passages[i]).ToList();
            var sb = new System.Text.StringBuilder();
            int? page = null;
            foreach (var p in best)
            {
                if (p.Page is int pg && pg != page) { sb.Append(AIText.PageMarker(pg)).Append('\n'); page = pg; }
                sb.Append(p.Text).Append('\n');
            }
            result.Add((FileUrl(doc.Path), doc.Title, sb.ToString()));
        }
        return result;
    }

    /// <summary>"C:\Docs\a b.pdf" → "file:///C:/Docs/a%20b.pdf" (with "#page=N" when a page is given).</summary>
    public static string FileUrl(string path, int? page = null)
    {
        if (path.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) path = new Uri(path.Split('#')[0]).LocalPath;
        var url = new Uri(Path.GetFullPath(path)).AbsoluteUri;
        return page is int p ? $"{url}#page={p}" : url;
    }
}
