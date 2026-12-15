using System.Globalization;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.AI.Tools;

namespace Arctolite.Core.Apps.AI.Offline;

public enum OfflinePackKind { Places, Encyclopedia }

/// <summary>
/// Something the user can download so Arctolite AI answers more without the internet: the places list (GeoNames) or an
/// offline Wikipedia (a Kiwix ZIM). Kiwix files are pinned by name, size and SHA-256 (from the .sha256 file Kiwix
/// publishes next to each); when Kiwix has replaced the pinned month with a newer one, the newest file with the same
/// name is found in their listing and checked against its own .sha256 instead.
/// </summary>
public sealed record OfflinePackInfo(string Key, string Name, string Description, OfflinePackKind Kind, long Size, string License, string LicenseUrl, string Credit)
{
    /// <summary>The pinned Kiwix file (encyclopedias).</summary>
    public AIAsset? File { get; init; }
    /// <summary>"wikipedia_en_top_mini_" — the file name without its date, to find a newer month.</summary>
    public string? KiwixPrefix { get; init; }
    /// <summary>The one to suggest first.</summary>
    public bool Recommended { get; init; }
    /// <summary>Roughly how many articles (for the description).</summary>
    public string? Articles { get; init; }
}

public static partial class OfflinePacks
{
    public const string KiwixFolder = "https://download.kiwix.org/zim/wikipedia/";
    public const string GeoNamesCities = "https://download.geonames.org/export/dump/cities15000.zip";
    public const string GeoNamesAdmin1 = "https://download.geonames.org/export/dump/admin1CodesASCII.txt";
    const string WikiLicense = "CC BY-SA 4.0";
    const string WikiLicenseUrl = "https://creativecommons.org/licenses/by-sa/4.0/";
    const string WikiCredit = "Text from Wikipedia (CC BY-SA 4.0), packaged by Kiwix";

    static AIAsset Kiwix(string file, long size, string sha) => new(file, KiwixFolder + file, size, sha, "offline");

    public static readonly IReadOnlyList<OfflinePackInfo> All = new OfflinePackInfo[]
    {
        new("places", "Places", "Every town of 15,000+ people worldwide, so sunrise, eclipses and other place questions work offline for any sizeable town (US states, countries and ~250 big cities are built in).",
            OfflinePackKind.Places, 3_400_000, "CC BY 4.0", "https://creativecommons.org/licenses/by/4.0/", Gazetteer.Credit) { Recommended = true },
        new("wiki-top", "Wikipedia: top articles", "The introductions of the most-read English Wikipedia articles. Small and quick; covers most everyday questions.",
            OfflinePackKind.Encyclopedia, 296_858_160, WikiLicense, WikiLicenseUrl, WikiCredit)
        {
            File = Kiwix("wikipedia_en_top_mini_2026-09.zim", 296_858_160, "9e75b5f03b4ff61864772d811bd9715c9cdc27a429229abb779aaa3cc3aa8e05"),
            KiwixPrefix = "wikipedia_en_top_mini_", Recommended = true, Articles = "about 50,000 articles",
        },
        new("wiki-simple", "Simple English Wikipedia", "Every article of the Simple English Wikipedia (plain words, short sentences), introductions only.",
            OfflinePackKind.Encyclopedia, 530_482_005, WikiLicense, WikiLicenseUrl, WikiCredit)
        {
            File = Kiwix("wikipedia_en-simple_all_mini_2026-09.zim", 530_482_005, "a6a56861f8dedca2e2434d921c61c74e552c80310623173b1ec31e80ce1a692e"),
            KiwixPrefix = "wikipedia_en-simple_all_mini_", Articles = "every Simple English article",
        },
        new("wiki-top1m", "Wikipedia: top million", "The introductions of the million most-read English Wikipedia articles.",
            OfflinePackKind.Encyclopedia, 5_217_311_577, WikiLicense, WikiLicenseUrl, WikiCredit)
        {
            File = Kiwix("wikipedia_en_top1m_mini_2026-11.zim", 5_217_311_577, "5b1e992139023362715de9eedbb366a23d95849c513c53e955a943b7f5efc517"),
            KiwixPrefix = "wikipedia_en_top1m_mini_", Articles = "1,000,000 articles",
        },
        new("wiki-all", "Wikipedia: everything", "The introduction of every English Wikipedia article. Very large; looked up by exact title only.",
            OfflinePackKind.Encyclopedia, 14_386_799_064, WikiLicense, WikiLicenseUrl, WikiCredit)
        {
            File = Kiwix("wikipedia_en_all_mini_2026-09.zim", 14_386_799_064, "350d8956ee3d7abe2839c464c3a983f93d6934a16c7f04b10715b49439dfd349"),
            KiwixPrefix = "wikipedia_en_all_mini_", Articles = "over 6 million articles",
        },
    };

    public static OfflinePackInfo? Find(string? key) => All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>&lt;data&gt;/offline.</summary>
    public static string Folder(string dataDir) => Path.Combine(dataDir, "offline");

    /// <summary>The installed file of a pack (an encyclopedia's .zim, any month; the places list), or null.</summary>
    public static string? InstalledFile(string folder, OfflinePackInfo p)
    {
        if (p.Kind == OfflinePackKind.Places) return Gazetteer.PackInstalled(folder) ? Path.Combine(folder, Gazetteer.CitiesFile) : null;
        if (!Directory.Exists(folder)) return null;
        if (p.File is { } f && File.Exists(Path.Combine(folder, f.Name))) return Path.Combine(folder, f.Name);
        return p.KiwixPrefix is { } prefix
            ? Directory.EnumerateFiles(folder, prefix + "*.zim").OrderByDescending(x => x, StringComparer.Ordinal).FirstOrDefault()
            : null;
    }

    public static bool IsInstalled(string folder, OfflinePackInfo p) => InstalledFile(folder, p) is not null;

    /// <summary>Bytes on disk (finished files, a partial download and the search index).</summary>
    public static long BytesOnDisk(string folder, OfflinePackInfo p)
    {
        long total = 0;
        foreach (var f in Files(folder, p, includePartial: true))
            try { total += new FileInfo(f).Length; } catch (IOException) { }
        return total;
    }

    static IEnumerable<string> Files(string folder, OfflinePackInfo p, bool includePartial)
    {
        if (!Directory.Exists(folder)) yield break;
        if (p.Kind == OfflinePackKind.Places)
        {
            foreach (var n in new[] { Gazetteer.CitiesFile, Gazetteer.Admin1File, "cities15000.zip.part" })
                if (File.Exists(Path.Combine(folder, n))) yield return Path.Combine(folder, n);
            yield break;
        }
        if (p.KiwixPrefix is not { } prefix) yield break;
        foreach (var f in Directory.EnumerateFiles(folder, prefix + "*"))
            if (includePartial || !f.EndsWith(".part", StringComparison.Ordinal)) yield return f;
    }

    /// <summary>Deletes a pack's files. False when nothing was there (or a file is in use).</summary>
    public static bool Delete(string folder, OfflinePackInfo p)
    {
        bool any = false;
        foreach (var f in Files(folder, p, includePartial: true).ToList())
        {
            try { File.Delete(f); any = true; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        if (p.Kind == OfflinePackKind.Places) Gazetteer.Forget(folder);
        return any;
    }

    // ───────── downloading ─────────

    /// <summary>Downloads (resuming) and checks a pack; the places list is unpacked and checked row by row.</summary>
    public static async Task DownloadAsync(HttpClient http, string folder, OfflinePackInfo p, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        if (p.Kind == OfflinePackKind.Places)
        {
            // GeoNames updates these files every day, so they can't be pinned: they're size-capped, unpacked and parsed instead.
            var zip = Path.Combine(folder, "cities15000.zip.part");
            await FetchAsync(http, GeoNamesCities, zip, 60_000_000, progress, p.Name, ct).ConfigureAwait(false);
            try { Gazetteer.InstallCitiesZip(zip, folder); }
            finally { try { File.Delete(zip); } catch (IOException) { } }
            var admin = Path.Combine(folder, Gazetteer.Admin1File + ".part");
            await FetchAsync(http, GeoNamesAdmin1, admin, 10_000_000, null, p.Name, ct).ConfigureAwait(false);
            File.Move(admin, Path.Combine(folder, Gazetteer.Admin1File), overwrite: true);
            Gazetteer.Forget(folder);
            return;
        }
        var asset = p.File ?? throw new InvalidOperationException("Nothing to download for " + p.Name);
        // The pinned month, or (when Kiwix has removed it) the newest one with its own .sha256.
        if (!File.Exists(Path.Combine(folder, asset.Name + ".part")) && !await ExistsAsync(http, asset.Url, ct).ConfigureAwait(false) && p.KiwixPrefix is { } prefix)
            asset = await LatestKiwixAsync(http, prefix, ct).ConfigureAwait(false) ?? asset;
        await AIDownloads.DownloadAsync(http, asset, Path.Combine(folder, asset.Name), progress, p.Name, ct).ConfigureAwait(false);
        // Older months of the same pack go (a new one replaces them).
        if (p.KiwixPrefix is { } pf)
            foreach (var old in Directory.EnumerateFiles(folder, pf + "*").Where(f => !Path.GetFileName(f).StartsWith(asset.Name, StringComparison.Ordinal)).ToList())
                try { File.Delete(old); } catch (IOException) { }
    }

    static async Task<bool> ExistsAsync(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            req.Headers.TryAddWithoutValidation("User-Agent", ToolHttp.UserAgent);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch (HttpRequestException) { return true; } // let the download itself report the problem
    }

    static async Task FetchAsync(HttpClient http, string url, string path, long maxBytes, IProgress<DownloadProgress>? progress, string what, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", ToolHttp.UserAgent);
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? 0;
        if (total > maxBytes) throw new InvalidDataException($"{what}: the download is unexpectedly large.");
        await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        var buf = new byte[1 << 16];
        long done = 0;
        int n;
        while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            done += n;
            if (done > maxBytes) throw new InvalidDataException($"{what}: the download is unexpectedly large.");
            progress?.Report(new DownloadProgress(what, done, Math.Max(total, done)));
        }
    }

    [GeneratedRegex(@"href=""(?<f>[A-Za-z0-9_.-]+_(?<d>\d{4}-\d{2})\.zim)""")] private static partial Regex ListingRx();

    /// <summary>The newest file in Kiwix's folder listing that starts with <paramref name="prefix"/> ("…_2026-09.zim"), or null.</summary>
    public static string? NewestInListing(string html, string prefix) =>
        ListingRx().Matches(html).Select(m => m.Groups["f"].Value)
            .Where(f => f.StartsWith(prefix, StringComparison.Ordinal) && Regex.IsMatch(f[prefix.Length..], @"^\d{4}-\d{2}\.zim$"))
            .OrderByDescending(f => f, StringComparer.Ordinal).FirstOrDefault();

    /// <summary>The hash in a ".sha256" file ("&lt;64 hex&gt;  name"), or null.</summary>
    public static string? ParseSha256(string text)
    {
        var m = Regex.Match(text, @"^\s*([0-9a-fA-F]{64})\b");
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
    }

    /// <summary>The newest Kiwix file for a pack, with its size (HEAD) and SHA-256 (its .sha256 file); null when it can't be found.</summary>
    public static async Task<AIAsset?> LatestKiwixAsync(HttpClient http, string prefix, CancellationToken ct)
    {
        try
        {
            var html = await GetStringAsync(http, KiwixFolder, ct).ConfigureAwait(false);
            if (NewestInListing(html, prefix) is not { } name) return null;
            var sha = ParseSha256(await GetStringAsync(http, KiwixFolder + name + ".sha256", ct).ConfigureAwait(false));
            if (sha is null) return null;
            using var req = new HttpRequestMessage(HttpMethod.Head, KiwixFolder + name);
            req.Headers.TryAddWithoutValidation("User-Agent", ToolHttp.UserAgent);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength is not long size || size <= 0) return null;
            return new AIAsset(name, KiwixFolder + name, size, sha, "offline");
        }
        catch (HttpRequestException) { return null; }
    }

    static async Task<string> GetStringAsync(HttpClient http, string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", ToolHttp.UserAgent);
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// <summary>"1.2 GB" / "297 MB" (for messages).</summary>
    public static string SizeText(long bytes) => bytes >= 1_000_000_000 ? (bytes / 1e9).ToString("0.#", CultureInfo.InvariantCulture) + " GB" : (bytes / 1e6).ToString("0", CultureInfo.InvariantCulture) + " MB";
}
