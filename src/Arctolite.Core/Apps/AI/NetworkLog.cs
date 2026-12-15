namespace Arctolite.Core.Apps.AI;

/// <summary>
/// The last <see cref="Capacity"/> requests Arctolite AI made to the internet (for the network log in settings):
/// what for, the host, the address without its query string (queries can hold the question), the status and size.
/// </summary>
public sealed class NetworkLogBook
{
    public const int Capacity = 500;
    readonly NetworkLogEntry[] _ring = new NetworkLogEntry[Capacity];
    int _next, _count;
    readonly object _gate = new();

    public void Add(NetworkLogEntry e)
    {
        lock (_gate)
        {
            _ring[_next] = e;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity) _count++;
        }
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<NetworkLogEntry> Entries()
    {
        lock (_gate)
        {
            var list = new List<NetworkLogEntry>(_count);
            int start = (_next - _count + Capacity) % Capacity;
            for (int i = 0; i < _count; i++) list.Add(_ring[(start + i) % Capacity]);
            return list;
        }
    }

    public void Clear() { lock (_gate) { _next = 0; _count = 0; } }

    /// <summary>"https://host/path" without the query string or fragment.</summary>
    public static string Redact(Uri? u) => u is null ? "" : u.GetLeftPart(UriPartial.Path);
}

/// <summary>
/// Records every request through an engine HttpClient in a <see cref="NetworkLogBook"/> and refuses them all while
/// <see cref="AISettings.Offline"/> is on (a safety net under the engine's own offline checks). The purpose is the
/// client's (search, page, download) unless a request names its own with <see cref="PurposeKey"/> (tool, image).
/// </summary>
public sealed class NetworkLogHandler : DelegatingHandler
{
    public static readonly HttpRequestOptionsKey<string> PurposeKey = new("arctolite.purpose");
    readonly NetworkLogBook _log;
    readonly string _purpose;
    readonly Func<bool> _offline;

    public NetworkLogHandler(HttpMessageHandler inner, NetworkLogBook log, string purpose, Func<bool>? offline = null) : base(inner)
    {
        _log = log;
        _purpose = purpose;
        _offline = offline ?? (() => false);
    }

    /// <summary>Tags a request with its purpose ("tool", "image"…) for the log.</summary>
    public static HttpRequestMessage Tag(HttpRequestMessage req, string purpose)
    {
        req.Options.Set(PurposeKey, purpose);
        return req;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var purpose = request.Options.TryGetValue(PurposeKey, out var p) ? p : _purpose;
        var uri = request.RequestUri;
        if (_offline())
        {
            _log.Add(new NetworkLogEntry(DateTimeOffset.Now, purpose, uri?.Host ?? "", NetworkLogBook.Redact(uri), null, 0));
            throw new HttpRequestException(HttpRequestError.ConnectionError, "Arctolite AI is set to work offline.");
        }
        try
        {
            var resp = await base.SendAsync(request, ct).ConfigureAwait(false);
            var final = resp.RequestMessage?.RequestUri ?? uri;
            var time = DateTimeOffset.Now;
            int status = (int)resp.StatusCode;
            // The body is still to come: the entry is written once it has been read (or the response is disposed).
            resp.Content = new CountingContent(resp.Content, bytes => _log.Add(new NetworkLogEntry(time, purpose, final?.Host ?? "", NetworkLogBook.Redact(final), status, bytes)));
            return resp;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            _log.Add(new NetworkLogEntry(DateTimeOffset.Now, purpose, uri?.Host ?? "", NetworkLogBook.Redact(uri), null, 0));
            throw;
        }
    }
}

/// <summary>Passes a response body through, counting its bytes; reports the count once (when read or disposed).</summary>
sealed class CountingContent : HttpContent
{
    readonly HttpContent _inner;
    readonly Action<long> _done;
    long _bytes;
    int _reported;

    public CountingContent(HttpContent inner, Action<long> done)
    {
        _inner = inner;
        _done = done;
        foreach (var h in inner.Headers) Headers.TryAddWithoutValidation(h.Key, h.Value);
    }

    void Report() { if (Interlocked.Exchange(ref _reported, 1) == 0) _done(Interlocked.Read(ref _bytes)); }

    protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => await SerializeToStreamAsync(stream, context, CancellationToken.None).ConfigureAwait(false);

    protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context, CancellationToken ct)
    {
        await using var s = await CreateContentReadStreamAsync(ct).ConfigureAwait(false);
        await s.CopyToAsync(stream, ct).ConfigureAwait(false);
    }

    protected override Task<Stream> CreateContentReadStreamAsync() => CreateContentReadStreamAsync(CancellationToken.None);

    protected override async Task<Stream> CreateContentReadStreamAsync(CancellationToken ct) =>
        new CountingStream(await _inner.ReadAsStreamAsync(ct).ConfigureAwait(false), this);

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Report(); _inner.Dispose(); }
        base.Dispose(disposing);
    }

    sealed class CountingStream(Stream inner, CountingContent owner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        int Count(int n)
        {
            if (n > 0) Interlocked.Add(ref owner._bytes, n);
            else owner.Report();
            return n;
        }

        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
        public override int Read(Span<byte> buffer) => Count(inner.Read(buffer));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => Count(await inner.ReadAsync(buffer, ct).ConfigureAwait(false));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

        protected override void Dispose(bool disposing)
        {
            if (disposing) { owner.Report(); inner.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
