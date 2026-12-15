namespace Arctolite.Core.Power;

/// <summary>
/// HTTP conditional requests for text resources fetched again and again (forecasts, alerts, radar frame lists): keeps
/// each URL's last body with its validators (ETag, Last-Modified), adds If-None-Match / If-Modified-Since to the next
/// request, and turns a "304 Not Modified" back into the cached body. Bounded (least recently used goes first),
/// thread-safe, no I/O, so it's unit-tested; the caller does the HTTP.
/// </summary>
public sealed class ConditionalCache
{
    sealed class Item
    {
        public required string Body;
        public string? ETag;
        public string? LastModified;
        public long Used;
    }

    readonly Dictionary<string, Item> _items = new(StringComparer.Ordinal);
    readonly object _gate = new();
    readonly int _capacity;
    readonly int _maxBodyChars;
    long _clock;

    public ConditionalCache(int capacity = 64, int maxBodyChars = 4_000_000)
    {
        _capacity = Math.Max(1, capacity);
        _maxBodyChars = maxBodyChars;
    }

    public int Count { get { lock (_gate) return _items.Count; } }

    /// <summary>The request headers to add for <paramref name="url"/> (none when nothing usable is cached).</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Validators(string url)
    {
        lock (_gate)
        {
            if (!_items.TryGetValue(url, out var it)) return Array.Empty<KeyValuePair<string, string>>();
            var list = new List<KeyValuePair<string, string>>(2);
            if (!string.IsNullOrEmpty(it.ETag)) list.Add(new("If-None-Match", it.ETag));
            if (!string.IsNullOrEmpty(it.LastModified)) list.Add(new("If-Modified-Since", it.LastModified));
            return list;
        }
    }

    /// <summary>
    /// Records an answer and returns the body to use. 304: the cached body (null if it was evicted meanwhile: fetch
    /// again without validators). 2xx: stores the body when the server gave a validator, else forgets the URL.
    /// Other statuses: null (the caller handles the error as before).
    /// </summary>
    public string? Resolve(string url, int status, string? etag, string? lastModified, string? body)
    {
        lock (_gate)
        {
            if (status == 304)
            {
                if (!_items.TryGetValue(url, out var hit)) return null;
                hit.Used = ++_clock;
                if (!string.IsNullOrEmpty(etag)) hit.ETag = etag;
                if (!string.IsNullOrEmpty(lastModified)) hit.LastModified = lastModified;
                return hit.Body;
            }
            if (status is < 200 or > 299) return null;
            body ??= "";
            if ((string.IsNullOrEmpty(etag) && string.IsNullOrEmpty(lastModified)) || body.Length > _maxBodyChars)
            {
                _items.Remove(url);
                return body;
            }
            _items[url] = new Item { Body = body, ETag = etag, LastModified = lastModified, Used = ++_clock };
            while (_items.Count > _capacity)
            {
                string? oldest = null;
                long min = long.MaxValue;
                foreach (var (k, v) in _items) if (v.Used < min) { min = v.Used; oldest = k; }
                if (oldest is null) break;
                _items.Remove(oldest);
            }
            return body;
        }
    }

    public void Forget(string url) { lock (_gate) _items.Remove(url); }
}
