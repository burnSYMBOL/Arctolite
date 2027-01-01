using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.Mail;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Mail;

/// <summary>What's kept secret for an account: its password, or its sign-in tokens.</summary>
public sealed class MailSecret
{
    public string? Password { get; set; }
    public string? RefreshToken { get; set; }
    public string? AccessToken { get; set; }
    public DateTimeOffset AccessTokenExpires { get; set; }
}

/// <summary>
/// Passwords and sign-in tokens, kept only in the Mac's Keychain (one item per account), never in a file or the log.
/// macOS may ask before it hands them out (after an update of the app): none of this runs on the UI thread.
/// </summary>
public static class MailSecrets
{
    const string Service = "Arctolite Mail", Google = "Google client secret";

    public static MailSecret Load(string accountId)
    {
        var plain = Keychain.Get(Service, accountId);
        if (plain is null) return Keychain.LastError == 0 ? new MailSecret() : throw new MailAuthException("macOS didn't give out the password from the Keychain. Try again and click Allow.");
        try { return JsonSerializer.Deserialize<MailSecret>(plain) ?? new MailSecret(); }
        catch (JsonException) { return new MailSecret(); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public static void Save(string accountId, MailSecret secret)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(secret);
        try { if (!Keychain.Set(Service, accountId, plain, "Arctolite Mail account")) throw new MailAuthException("macOS didn't keep the password in the Keychain. Try again and click Allow."); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public static void Delete(string accountId) => Keychain.Delete(Service, accountId);

    /// <summary>What comes with a Google client id. On Windows it's in the settings file; here it's with the other secrets.</summary>
    public static string? GoogleClientSecret
    {
        get => Keychain.Get(Service, Google) is { Length: > 0 } b ? Encoding.UTF8.GetString(b) : null;
        set { if (string.IsNullOrWhiteSpace(value)) Keychain.Delete(Service, Google); else Keychain.Set(Service, Google, Encoding.UTF8.GetBytes(value.Trim()), "Arctolite Mail Google client"); }
    }
}

/// <summary>
/// "Sign in with Google / Microsoft" for IMAP and SMTP (OAuth 2.0 with PKCE, the desktop "loopback" flow): your own
/// browser opens the provider's sign-in page, and the answer comes back to a one-time address on this Mac
/// (http://127.0.0.1:port). It needs an OAuth client id (Settings) because providers only give these to registered
/// apps; without one, accounts use app passwords.
/// </summary>
public static class MailOAuth
{
    public sealed record Provider(string Name, string AuthorizeUrl, string TokenUrl, string Scope, string Host);

    public static readonly Provider Google = new("Google", "https://accounts.google.com/o/oauth2/v2/auth", "https://oauth2.googleapis.com/token",
        "https://mail.google.com/ openid email", "127.0.0.1");
    public static readonly Provider Microsoft = new("Microsoft", "https://login.microsoftonline.com/common/oauth2/v2.0/authorize", "https://login.microsoftonline.com/common/oauth2/v2.0/token",
        "https://outlook.office.com/IMAP.AccessAsUser.All https://outlook.office.com/SMTP.Send offline_access openid email", "localhost");

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    /// <summary>For the checks: a stand-in for the browser.</summary>
    internal static Action<string>? Open { get; set; }

    public static Provider? For(MailAuth auth) => auth switch { MailAuth.GoogleOAuth => Google, MailAuth.MicrosoftOAuth => Microsoft, _ => null };

    /// <summary>The user's own client id (and Google's "secret" to it). Reads the Keychain: not on the UI thread.</summary>
    public static (string id, string? secret) Client(MailSettings s, MailAuth auth) => auth == MailAuth.GoogleOAuth
        ? (s.GoogleClientId.Trim(), MailSecrets.GoogleClientSecret)
        : (s.MicrosoftClientId.Trim(), null);

    static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// Opens the browser to sign in and waits (up to five minutes) for the answer. Returns the tokens to store.
    /// </summary>
    public static async Task<MailSecret> SignIn(Provider p, string clientId, string? clientSecret, string? loginHint, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(clientId)) throw new InvalidOperationException($"Signing in with {p.Name} needs a client id (Mail settings › Sign-in).");
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string redirect = $"http://{p.Host}:{port}/"; // (only this Mac can reach it)
            var verifier = B64Url(RandomNumberGenerator.GetBytes(32));
            var challenge = B64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            var state = B64Url(RandomNumberGenerator.GetBytes(16));
            var url = p.AuthorizeUrl + "?response_type=code" +
                      "&client_id=" + Uri.EscapeDataString(clientId) +
                      "&redirect_uri=" + Uri.EscapeDataString(redirect) +
                      "&scope=" + Uri.EscapeDataString(p.Scope) +
                      "&code_challenge=" + challenge + "&code_challenge_method=S256" +
                      "&state=" + state +
                      (p == Google ? "&access_type=offline&prompt=consent" : "&prompt=select_account") +
                      (string.IsNullOrWhiteSpace(loginHint) ? "" : "&login_hint=" + Uri.EscapeDataString(loginHint));
            (Open ?? (u => Mac.OpenUrl(u)))(url);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            string? code = null, error = null;
            while (code is null && error is null)
            {
                using var tcp = await listener.AcceptTcpClientAsync(timeout.Token);
                using var stream = tcp.GetStream();
                var buf = new byte[8192];
                int n;
                // Browsers open spare connections that never send anything: give each a few seconds, then move on.
                using (var read = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token))
                {
                    read.CancelAfter(TimeSpan.FromSeconds(5));
                    try { n = await stream.ReadAsync(buf, read.Token); }
                    catch (OperationCanceledException) when (!timeout.IsCancellationRequested) { continue; }
                }
                if (n <= 0) continue;
                var request = Encoding.ASCII.GetString(buf, 0, n);
                var line = request.Split('\n')[0];
                var parts = line.Split(' ');
                var query = parts.Length > 1 && parts[1].Contains('?') ? parts[1][(parts[1].IndexOf('?') + 1)..] : "";
                var q = new Dictionary<string, string>();
                foreach (var kv in query.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=', 2)))
                    q.TryAdd(kv[0], kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "");
                bool ours = q.TryGetValue("state", out var st) && st == state;
                if (ours && q.TryGetValue("code", out var c)) code = c;
                else if (ours && q.TryGetValue("error", out var e)) error = q.TryGetValue("error_description", out var d) ? d : e;
                var page = code is not null
                    ? "<h2>Signed in</h2><p>You can close this tab and go back to Arctolite Mail.</p>"
                    : error is not null ? "<h2>Sign-in didn't finish</h2><p>" + WebUtility.HtmlEncode(error) + "</p>" : "<p>Waiting for sign-in…</p>";
                var body = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Arctolite Mail</title><body style=\"font-family:-apple-system,sans-serif;padding:40px\">" + page + "</body>");
                var head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(head, timeout.Token);
                await stream.WriteAsync(body, timeout.Token);
            }
            if (error is not null) throw new InvalidOperationException($"{p.Name} sign-in: {error}");

            var form = new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["code"] = code!, ["redirect_uri"] = redirect, ["client_id"] = clientId, ["code_verifier"] = verifier,
            };
            if (clientSecret is not null) form["client_secret"] = clientSecret;
            if (p == Microsoft) form["scope"] = p.Scope;
            return await Token(p, form, null, ct);
        }
        finally { listener.Stop(); }
    }

    /// <summary>A fresh access token (refreshing it when it's about to expire). Saves new tokens.</summary>
    public static async Task<string> AccessToken(MailAccount account, MailSettings s, CancellationToken ct)
    {
        var p = For(account.Auth) ?? throw new InvalidOperationException("This account uses a password.");
        var secret = MailSecrets.Load(account.Id);
        if (secret.AccessToken is { Length: > 0 } t && secret.AccessTokenExpires > DateTimeOffset.UtcNow.AddMinutes(2)) return t;
        if (string.IsNullOrEmpty(secret.RefreshToken)) throw new MailAuthException($"Sign in to {account.Email} again (Accounts › Sign in).");
        var (id, sec) = Client(s, account.Auth);
        if (string.IsNullOrWhiteSpace(id)) throw new MailAuthException($"The {p.Name} client id is missing in Mail settings, so {account.Email} can't sign in.");
        var form = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = secret.RefreshToken!, ["client_id"] = id };
        if (sec is not null) form["client_secret"] = sec;
        if (p == Microsoft) form["scope"] = p.Scope;
        var fresh = await Token(p, form, secret.RefreshToken, ct);
        MailSecrets.Save(account.Id, fresh);
        return fresh.AccessToken!;
    }

    static async Task<MailSecret> Token(Provider p, Dictionary<string, string> form, string? oldRefresh, CancellationToken ct)
    {
        using var resp = await Http.PostAsync(p.TokenUrl, new FormUrlEncodedContent(form), ct);
        var json = await resp.Content.ReadAsStringAsync(ct);
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); } catch (JsonException) { throw new MailAuthException($"{p.Name} didn't answer as expected ({(int)resp.StatusCode})."); }
        using var _ = doc; var r = doc.RootElement;
        if (!resp.IsSuccessStatusCode || !r.TryGetProperty("access_token", out var at))
        {
            var msg = r.TryGetProperty("error_description", out var d) ? d.GetString() : r.TryGetProperty("error", out var e) ? e.GetString() : resp.StatusCode.ToString();
            throw new MailAuthException($"{p.Name} refused the sign-in: {msg}");
        }
        int expires = r.TryGetProperty("expires_in", out var ex) && ex.TryGetInt32(out var sec) ? sec : 3600;
        return new MailSecret
        {
            AccessToken = at.GetString(),
            AccessTokenExpires = DateTimeOffset.UtcNow.AddSeconds(expires),
            RefreshToken = r.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : oldRefresh,
        };
    }
}

/// <summary>The account's password or sign-in was refused (the message says what to do).</summary>
public sealed class MailAuthException(string message) : Exception(message);
