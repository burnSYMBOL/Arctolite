using System.Security.Cryptography;

namespace Arctolite.Core.Files;

public sealed record DupFile(string Path, long Size, DateTime Modified);

/// <summary>Files with exactly the same contents.</summary>
public sealed record DuplicateGroup(long Size, string Hash, List<DupFile> Files)
{
    /// <summary>Space that deleting all but one would free.</summary>
    public long Wasted => Size * (Files.Count - 1);
}

/// <summary>Where a duplicate search is: <paramref name="Phase"/> in words, and 0–1 done (−1 = can't tell yet).</summary>
public readonly record struct DupProgress(string Phase, double Fraction, long Files);

/// <summary>
/// Finds files with identical contents, cheaply: first by size (only same-size files can match), then by a hash of
/// the first and last 64 KB, and only then by a SHA-256 of the whole file. Links aren't followed.
/// </summary>
public static class DuplicateFinder
{
    const int Partial = 64 * 1024;

    public static List<DuplicateGroup> Find(string root, bool includeHidden, IProgress<DupProgress>? progress, CancellationToken ct, long minSize = 1)
    {
        var opts = new EnumerationOptions
        {
            IgnoreInaccessible = true, RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint | (includeHidden ? 0 : FileAttributes.Hidden | FileAttributes.System),
        };
        var bySize = new Dictionary<long, List<DupFile>>();
        long count = 0;
        var tick = Environment.TickCount64;
        foreach (var fi in new DirectoryInfo(root).EnumerateFiles("*", opts))
        {
            if ((++count & 255) == 0)
            {
                ct.ThrowIfCancellationRequested();
                if (Environment.TickCount64 - tick > 150) { tick = Environment.TickCount64; progress?.Report(new DupProgress($"Looking at files… {count:N0}", -1, count)); }
            }
            long len;
            DateTime mod;
            try { len = fi.Length; mod = fi.LastWriteTime; } catch { continue; }
            if (len < minSize) continue;
            if (!bySize.TryGetValue(len, out var list)) bySize[len] = list = new List<DupFile>(2);
            list.Add(new DupFile(fi.FullName, len, mod));
        }

        var candidates = bySize.Values.Where(l => l.Count > 1).ToList();
        // Bytes to read: the partial pass reads up to 128 KB per file, the full pass whole files (estimated as all of them).
        double totalWork = candidates.Sum(l => l.Count * (double)Math.Min(l[0].Size, 2L * Partial)) + candidates.Sum(l => l.Count * (double)l[0].Size);
        double done = 0;
        void Step(double bytes, string phase)
        {
            done += bytes;
            if (Environment.TickCount64 - tick > 120) { tick = Environment.TickCount64; progress?.Report(new DupProgress(phase, totalWork > 0 ? Math.Min(1, done / totalWork) : 1, count)); }
        }

        var groups = new List<DuplicateGroup>();
        foreach (var same in candidates)
        {
            ct.ThrowIfCancellationRequested();
            long size = same[0].Size;
            var byPartial = new Dictionary<string, List<DupFile>>();
            foreach (var f in same)
            {
                var h = TryHash(f.Path, partial: true, ct, b => Step(b, "Comparing the start and end of files…"));
                if (h is null) continue;
                if (!byPartial.TryGetValue(h, out var l)) byPartial[h] = l = new();
                l.Add(f);
            }
            // Files that didn't match on the quick hash won't be fully read: count them as done.
            done += same.Count * (double)size - byPartial.Values.Where(l => l.Count > 1).Sum(l => l.Count * (double)size);
            foreach (var (quick, part) in byPartial)
            {
                if (part.Count < 2) continue;
                if (size <= 2L * Partial)
                {
                    // The quick hash already covered the whole file.
                    groups.Add(new DuplicateGroup(size, quick, part));
                    done += part.Count * (double)size;
                    continue;
                }
                var byFull = new Dictionary<string, List<DupFile>>();
                foreach (var f in part)
                {
                    var h = TryHash(f.Path, partial: false, ct, b => Step(b, "Checking whole files…"));
                    if (h is null) continue;
                    if (!byFull.TryGetValue(h, out var l)) byFull[h] = l = new();
                    l.Add(f);
                }
                foreach (var (hash, files) in byFull) if (files.Count > 1) groups.Add(new DuplicateGroup(size, hash, files));
            }
        }
        progress?.Report(new DupProgress("Done", 1, count));
        groups.Sort((a, b) => b.Wasted.CompareTo(a.Wasted));
        return groups;
    }

    static string? TryHash(string path, bool partial, CancellationToken ct, Action<double> step)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buf = new byte[1 << 16];
            if (partial)
            {
                int n = fs.ReadAtLeast(buf, Math.Min(buf.Length, (int)Math.Min(fs.Length, Partial)), throwOnEndOfStream: false);
                sha.AppendData(buf, 0, n);
                step(n);
                if (fs.Length > 2L * Partial)
                {
                    fs.Seek(-Partial, SeekOrigin.End);
                    n = fs.ReadAtLeast(buf, Partial, throwOnEndOfStream: false);
                    sha.AppendData(buf, 0, n);
                    step(n);
                }
                else if (fs.Length > Partial)
                {
                    n = fs.ReadAtLeast(buf, (int)(fs.Length - Partial), throwOnEndOfStream: false);
                    sha.AppendData(buf, 0, n);
                    step(n);
                }
            }
            else
            {
                int n;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    sha.AppendData(buf, 0, n);
                    step(n);
                }
            }
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }
}
