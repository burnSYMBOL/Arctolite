using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;

namespace Arctolite.Core.Install;

/// <summary>
/// Turns a failed download into words someone can act on. A connection that never got an answer (refused, reset,
/// timed out, access denied by a firewall such as simplewall or Windows Firewall, TLS cut by a security app) reads
/// as "blocked" with what to do; an answer from the server (404, 503 …) says so.
/// </summary>
public static class DownloadFailure
{
    /// <summary>True when nothing came back from the server: most often a firewall or security app blocking the app.</summary>
    public static bool IsBlocked(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case HttpRequestException h when h.StatusCode is not null: return false; // the server answered
                case SocketException: return true;
                case AuthenticationException: return true; // TLS cut short (a filtering proxy or security app)
                case TimeoutException: return true;
                case TaskCanceledException: return true; // HttpClient's timeout (the caller handles a real cancel first)
                case HttpRequestException h when h.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError
                    or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError: return true;
            }
        }
        return false;
    }

    /// <summary>The message for a failed download of <paramref name="what"/> by <paramref name="app"/>.</summary>
    public static string Describe(Exception ex, string app, string what = "The download")
    {
        // A speech download already says which address and host failed (what to allow in a firewall).
        for (Exception? e = ex; e is not null; e = e.InnerException)
            if (e is Arctolite.Core.Speech.SpeechDownloadException sd) return sd.Message;
        if (IsBlocked(ex)) return BlockedMessage(app);
        for (Exception? e = ex; e is not null; e = e.InnerException)
            if (e is HttpRequestException { StatusCode: { } code })
                return $"{what} didn't finish: the server answered {(int)code} ({code}). Try again in a little while, then Retry.";
        if (ex is IOException io && io.Message.Contains("space", StringComparison.OrdinalIgnoreCase))
            return $"{what} didn't finish: there isn't enough free disk space. Free some up, then Retry.";
        var why = ex.Message.Trim().TrimEnd('.');
        return $"{what} didn't finish: {why}. Check your connection, then Retry.";
    }

    public static string BlockedMessage(string app) =>
        $"Download blocked — check your firewall (e.g. simplewall) and allow {app}, then Retry.";
}
