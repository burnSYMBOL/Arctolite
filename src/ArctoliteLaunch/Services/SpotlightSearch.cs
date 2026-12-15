using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using Arctolite.Core.Settings;

namespace Arctolite.Services;

/// <summary>A file or folder from the Windows Search index.</summary>
public sealed record FileHit(string Path, string Name, bool IsFolder, DateTime? Modified);

/// <summary>
/// Files and folders for search, from the Windows Search index (the Search.CollatorDSO OLE DB provider and its
/// SystemIndex catalog), queried through ADO so no extra library is needed. Runs on a background thread, returns
/// a handful of results, and quietly gives nothing when the index service is off or missing.
/// </summary>
public static class SpotlightFileSearch
{
    static long _unavailableUntil;
    static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>False for a few minutes after the index couldn't be reached (the Windows Search service is off or missing).</summary>
    public static bool Available => Environment.TickCount64 >= Interlocked.Read(ref _unavailableUntil);

    /// <summary>Up to <paramref name="max"/> files and folders whose names contain the words typed (names that start with them first).</summary>
    public static async Task<IReadOnlyList<FileHit>> QueryAsync(string query, int max, CancellationToken ct)
    {
        query = query.Trim();
        if (query.Length < 2 || Environment.TickCount64 < Interlocked.Read(ref _unavailableUntil)) return Array.Empty<FileHit>();
        // One query at a time: a newer query waits for the older to finish (which is quick), then usually finds it's stale.
        try { await Gate.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return Array.Empty<FileHit>(); }
        try
        {
            if (ct.IsCancellationRequested) return Array.Empty<FileHit>();
            return await OnSta(() => Run(query, max)).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return Array.Empty<FileHit>(); }
        catch (Exception ex)
        {
            // No index service (Windows Search disabled) or no ADO: try again in a few minutes, not on every keystroke.
            Log.Info("File search unavailable: " + ex.Message);
            Interlocked.Exchange(ref _unavailableUntil, Environment.TickCount64 + 5 * 60_000);
            return Array.Empty<FileHit>();
        }
        finally { Gate.Release(); }
    }

    /// <summary>ADO's objects are apartment-threaded: each query runs on its own short-lived STA thread.</summary>
    static Task<T> OnSta<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        }) { IsBackground = true, Name = "File search" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }

    /// <summary>Text for a LIKE pattern: quotes doubled, and the pattern characters % _ [ taken literally.</summary>
    static string Like(string s) => s.Replace("'", "''").Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");

    static IReadOnlyList<FileHit> Run(string query, int max)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5).ToList();
        var where = string.Join(" AND ", words.Select(w => $"System.ItemNameDisplay LIKE '%{Like(w)}%'"));
        // Skip app data, the recycle bin and shortcuts (apps are found by the app search already).
        var sql = $"SELECT TOP {Math.Clamp(max * 4, 10, 80)} System.ItemPathDisplay, System.ItemNameDisplay, System.ItemType, System.DateModified " +
                  $"FROM SystemIndex WHERE SCOPE='file:' AND {where} AND System.ItemType <> '.lnk' AND System.ItemPathDisplay NOT LIKE '%\\AppData\\%' " +
                  "AND System.ItemPathDisplay NOT LIKE '%$Recycle.Bin%' ORDER BY System.DateModified DESC";
        var connType = Type.GetTypeFromProgID("ADODB.Connection") ?? throw new InvalidOperationException("ADO isn't available");
        dynamic? conn = null, rs = null;
        var hits = new List<FileHit>();
        try
        {
            conn = Activator.CreateInstance(connType)!;
            conn.ConnectionTimeout = 3;
            conn.CommandTimeout = 4;
            conn.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            rs = conn.Execute(sql);
            while (!(bool)rs.EOF && hits.Count < max * 4)
            {
                string? path = rs.Fields[0].Value as string;
                string? name = rs.Fields[1].Value as string;
                string? type = rs.Fields[2].Value as string;
                object? mod = rs.Fields[3].Value;
                if (!string.IsNullOrEmpty(path))
                    hits.Add(new FileHit(path, string.IsNullOrEmpty(name) ? System.IO.Path.GetFileName(path) : name,
                        string.Equals(type, "Directory", StringComparison.OrdinalIgnoreCase) || string.Equals(type, "Folder", StringComparison.OrdinalIgnoreCase),
                        mod is DateTime d ? d : null));
                rs.MoveNext();
            }
        }
        finally
        {
            try { rs?.Close(); } catch { }
            try { conn?.Close(); } catch { }
            if (rs is not null) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(rs);
            if (conn is not null) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(conn);
        }
        var first = words[0];
        // Names that start with what was typed come first, then folders, then the most recently changed.
        return hits.OrderByDescending(h => h.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 2 : h.Name.StartsWith(first, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenByDescending(h => h.IsFolder)
            .ThenByDescending(h => h.Modified ?? DateTime.MinValue)
            .Take(max).ToList();
    }
}

/// <summary>
/// Currency rates for search ("100 usd to eur"): fetched once a day from open.er-api.com (free, no key) and kept in
/// the data folder, so conversions work offline with the last rates (the row says which day they're from).
/// </summary>
public static class CurrencyRates
{
    sealed class Cache
    {
        public DateTime Fetched { get; set; }
        public DateTime RatesDate { get; set; }
        public Dictionary<string, double> Rates { get; set; } = new();
    }

    static Cache? _cache;
    static Task<bool>? _fetching;
    static DateTime _lastAttempt;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static string File => System.IO.Path.Combine(Storage.DataDir, "currency-rates.json");

    /// <summary>The rates on hand right now (memory or disk), or null.</summary>
    public static (IReadOnlyDictionary<string, double> Rates, DateTime Date)? Current
    {
        get
        {
            if (_cache is null)
            {
                try
                {
                    if (System.IO.File.Exists(File)) _cache = JsonSerializer.Deserialize<Cache>(System.IO.File.ReadAllText(File));
                }
                catch (Exception ex) { Log.Info("Currency cache: " + ex.Message); }
            }
            return _cache is { Rates.Count: > 0 } c ? (c.Rates, c.RatesDate) : null;
        }
    }

    /// <summary>True when the rates on hand are less than a day old.</summary>
    public static bool Fresh => Current is not null && _cache is { } c && DateTime.UtcNow - c.Fetched < TimeSpan.FromDays(1);

    /// <summary>Fetches new rates when they're over a day old (at most one fetch at a time, and not more than once a minute after a failure).</summary>
    public static Task<bool> RefreshAsync()
    {
        if (Fresh) return Task.FromResult(true);
        if (_fetching is { IsCompleted: false } f) return f;
        if (DateTime.UtcNow - _lastAttempt < TimeSpan.FromMinutes(1)) return Task.FromResult(false);
        _lastAttempt = DateTime.UtcNow;
        return _fetching = FetchAsync();
    }

    static async Task<bool> FetchAsync()
    {
        try
        {
            var json = await Http.GetStringAsync("https://open.er-api.com/v6/latest/USD").ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("result", out var r) || r.GetString() != "success" || !root.TryGetProperty("rates", out var rates)) return false;
            var cache = new Cache { Fetched = DateTime.UtcNow, RatesDate = DateTime.UtcNow };
            if (root.TryGetProperty("time_last_update_unix", out var unix) && unix.TryGetInt64(out var secs))
                cache.RatesDate = DateTimeOffset.FromUnixTimeSeconds(secs).UtcDateTime;
            foreach (var p in rates.EnumerateObject())
                if (p.Value.TryGetDouble(out var v) && v > 0) cache.Rates[p.Name.ToUpperInvariant()] = v;
            if (cache.Rates.Count == 0) return false;
            _cache = cache;
            try { System.IO.File.WriteAllText(File, JsonSerializer.Serialize(cache)); } catch (Exception ex) { Log.Info("Currency cache write: " + ex.Message); }
            return true;
        }
        catch (Exception ex)
        {
            Log.Info("Currency rates: " + ex.Message);
            return false;
        }
    }

    /// <summary>"rates from 3 Dec" for the answer row.</summary>
    public static string DateText(DateTime utc) => "Rates from " + utc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture);
}

/// <summary>Web search addresses for the engine chosen in the browser's settings.</summary>
public static class WebSearch
{
    public static string Url(SearchEngine engine, string query) => engine switch
    {
        SearchEngine.Bing => "https://www.bing.com/search?q=",
        SearchEngine.DuckDuckGo => "https://duckduckgo.com/?q=",
        SearchEngine.Brave => "https://search.brave.com/search?q=",
        _ => "https://www.google.com/search?q=",
    } + Uri.EscapeDataString(query);

    public static string Name(SearchEngine engine) => engine switch
    {
        SearchEngine.Bing => "Bing", SearchEngine.DuckDuckGo => "DuckDuckGo", SearchEngine.Brave => "Brave Search", _ => "Google",
    };
}
