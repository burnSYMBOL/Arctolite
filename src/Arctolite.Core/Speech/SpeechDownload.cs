namespace Arctolite.Core.Speech;

// NO UI here: compiled into the tests.

/// <summary>
/// A speech download that failed, with the address and the host it failed at (after redirects), so the person can
/// see what to allow in a firewall or filter. <see cref="Exception.Message"/> is the sentence shown in the app.
/// </summary>
public sealed class SpeechDownloadException : Exception
{
    public string Url { get; }
    public string Host { get; }
    public int? Status { get; }

    public SpeechDownloadException(string message, string url, string host, int? status, Exception? inner = null) : base(message, inner)
    {
        Url = url;
        Host = host;
        Status = status;
    }
}

/// <summary>How the speech downloader follows redirects and words its failures (pure).</summary>
public static class SpeechDownload
{
    /// <summary>At most this many redirects (GitHub's release links take one, to its asset server).</summary>
    public const int MaxRedirects = 5;

    /// <summary>
    /// The next address after a redirect: absolute or relative to the current one, https only (a redirect to plain
    /// http or anything else is refused: null).
    /// </summary>
    public static Uri? Next(Uri current, Uri? location)
    {
        if (location is null) return null;
        var next = location.IsAbsoluteUri ? location : new Uri(current, location);
        return next.Scheme == Uri.UriSchemeHttps ? next : null;
    }

    /// <summary>
    /// Every host a download from <paramref name="url"/> talks to: a GitHub release asset continues at GitHub's asset
    /// servers (release-assets.githubusercontent.com today, objects.githubusercontent.com before 2025).
    /// </summary>
    public static IReadOnlyList<string> HostsFor(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return Array.Empty<string>();
        var host = u.Host.ToLowerInvariant();
        if (host == "github.com" && u.AbsolutePath.Contains("/releases/download/", StringComparison.Ordinal))
            return new[] { host, "release-assets.githubusercontent.com", "objects.githubusercontent.com" };
        if (host == "huggingface.co") return new[] { host, "us.aws.cdn.hf.co", "cas-bridge.xethub.hf.co", "cdn-lfs.hf.co" };
        return new[] { host };
    }

    /// <summary>
    /// The message for a failed download of <paramref name="file"/>: an HTTP error (<paramref name="status"/>) or a
    /// connection that didn't work (<paramref name="detail"/>), at <paramref name="host"/>; always names the address.
    /// </summary>
    public static string Describe(string file, string url, string host, int? status, string? detail)
    {
        var hosts = HostsFor(url);
        var allow = hosts.Count > 1 ? $" Allow {string.Join(", ", hosts)} in your firewall or web filter." : $" Allow {host} in your firewall or web filter.";
        if (status is int code)
        {
            var why = code switch
            {
                404 or 410 => "the file isn't there any more (the download link may have changed)",
                401 or 403 => "access was refused (a proxy or web filter may be blocking it)",
                407 => "a proxy wants a sign-in",
                429 => "too many downloads right now: try again in a few minutes",
                >= 500 => "the server had a problem: try again later",
                _ => "the server didn't send it",
            };
            return $"Couldn't download {file}: {host} answered HTTP {code}, {why}." + (code is 401 or 403 or 407 ? allow : "") + $" Address: {url}";
        }
        return $"Couldn't reach {host} to download {file}." + allow + (string.IsNullOrWhiteSpace(detail) ? "" : $" ({detail.Trim()})") + $" Address: {url}";
    }
}
