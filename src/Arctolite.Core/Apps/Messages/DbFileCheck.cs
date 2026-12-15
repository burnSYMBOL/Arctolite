namespace Arctolite.Core.Apps.Messages;

/// <summary>What the first bytes of a database file say it is.</summary>
public enum DbHeader
{
    /// <summary>"SQLite format 3\0": an ordinary SQLite database.</summary>
    Sqlite,
    /// <summary>No bytes (a placeholder; SQLite would create a database in it).</summary>
    Empty,
    /// <summary>The header is all zero bytes (a pre-allocated or half-written file).</summary>
    Zeroed,
    /// <summary>No SQLite header and the bytes look random: an encrypted database (SQLCipher-style page encryption).</summary>
    Encrypted,
    /// <summary>Some other kind of file.</summary>
    Other,
}

/// <summary>
/// Tells apart why SQLite says "file is not a database" (error 26, SQLITE_NOTADB) without opening the file with SQLite:
/// a plain SQLite file always starts with "SQLite format 3\0", while an encrypted one (SQLCipher and similar encrypt
/// every page, the header included) starts with bytes that look random. Newer Phone Link builds keep their
/// per-phone databases like that, so they can't be read; the window reader is used instead. Reads only the first
/// 4 KB, with full sharing (Phone Link keeps the files open), and never anything of their contents leaves here.
/// </summary>
public static class DbFileCheck
{
    static readonly byte[] Magic = "SQLite format 3\0"u8.ToArray();
    public const int SampleBytes = 4096;

    /// <summary>Classifies a file's first bytes (pure: tested with made-up bytes).</summary>
    public static DbHeader Classify(ReadOnlySpan<byte> head)
    {
        if (head.Length == 0) return DbHeader.Empty;
        if (head.Length >= Magic.Length && head[..Magic.Length].SequenceEqual(Magic)) return DbHeader.Sqlite;
        int zeros = 0;
        foreach (var b in head) if (b == 0) zeros++;
        if (zeros == head.Length) return DbHeader.Zeroed;
        // Random-looking: high entropy over the sample. 4 KB of random bytes give ≈ 7.95 bits per byte; a text, JSON or
        // ordinary binary header far less. Short samples can't reach the same entropy, so the bar is lower for them.
        double bar = head.Length >= 1024 ? 7.2 : head.Length >= 256 ? 6.5 : 4.0;
        return head.Length >= 64 && Entropy(head) >= bar ? DbHeader.Encrypted : DbHeader.Other;
    }

    /// <summary>Shannon entropy in bits per byte (0–8).</summary>
    public static double Entropy(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return 0;
        Span<int> counts = stackalloc int[256];
        foreach (var b in data) counts[b]++;
        double h = 0;
        foreach (var c in counts)
        {
            if (c == 0) continue;
            double p = (double)c / data.Length;
            h -= p * Math.Log2(p);
        }
        return h;
    }

    /// <summary>Classifies a file on disk (null: it couldn't be read at all).</summary>
    public static DbHeader? Inspect(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buf = new byte[SampleBytes];
            int n = 0;
            while (n < buf.Length)
            {
                int r = fs.Read(buf, n, buf.Length - n);
                if (r <= 0) break;
                n += r;
            }
            return Classify(buf.AsSpan(0, n));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The diagnostics' words for a header that isn't SQLite's (null for SQLite).</summary>
    public static string? Describe(DbHeader h) => h switch
    {
        DbHeader.Sqlite => null,
        DbHeader.Empty => "empty file",
        DbHeader.Zeroed => "no SQLite header (zero-filled)",
        DbHeader.Encrypted => "encrypted (no SQLite header, random-looking bytes)",
        _ => "not a SQLite file (unknown header)",
    };
}
