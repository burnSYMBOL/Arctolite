using System.Text.RegularExpressions;

namespace Arctolite.Core.Files;

/// <summary>Reads what somebody typed as a server's address: "nas", "\\nas\films", "smb://nas/films", "https://cloud.example/dav".</summary>
public static partial class ServerAddress
{
    static readonly string[] Known = ["smb", "afp", "nfs", "ftp", "http", "https"];
    [GeneratedRegex("^([a-zA-Z][a-zA-Z0-9+.-]*)://(.*)$")] private static partial Regex Scheme();

    /// <summary>The address as macOS wants it, and the name of the person when one was in it; or why it can't be one.</summary>
    public static (string? Url, string? Problem) Read(string typed)
    {
        var t = typed.Trim(); if (t.Length == 0) return (null, "Type the server's address."); if (t.Any(char.IsControl)) return (null, "That doesn't look like an address.");
        if (t.StartsWith(@"\\")) t = "smb://" + t[2..].Replace('\\', '/'); else if (t.StartsWith("//")) t = "smb:" + t;
        string scheme = "smb", rest = t; if (Scheme().Match(t) is { Success: true } m) { scheme = m.Groups[1].Value.ToLowerInvariant(); rest = m.Groups[2].Value; }
        scheme = scheme switch { "cifs" => "smb", "webdav" or "dav" => "http", "webdavs" or "davs" => "https", _ => scheme };
        if (scheme is "sftp" or "ssh" or "ftps" or "ftpes") return (null, $"macOS can't connect to {(scheme == "ssh" ? "SFTP" : scheme.ToUpperInvariant())} servers as a drive. SMB, AFP, NFS, WebDAV (https://) and FTP work."); if (!Known.Contains(scheme)) return (null, $"“{scheme}://” isn't a kind of server Files knows. SMB, AFP, NFS, WebDAV (https://) and FTP work.");
        int slash = rest.IndexOf('/'); var host = slash < 0 ? rest : rest[..slash]; var path = slash < 0 ? "" : rest[slash..]; int at = host.LastIndexOf('@'); var user = at < 0 ? "" : host[..at]; host = host[(at + 1)..];
        if (user.Contains(':')) user = user[..user.IndexOf(':')]; // a password doesn't belong in an address: macOS asks for it and keeps it in the Keychain
        var name = host; string port = ""; if (host.StartsWith('[')) { int end = host.IndexOf(']'); if (end < 0) return (null, "That doesn't look like an address."); name = host[..(end + 1)]; port = host[(end + 1)..]; } else if (host.IndexOf(':') is >= 0 and var c) { name = host[..c]; port = host[c..]; }
        if (port.Length > 0 && !(port[0] == ':' && int.TryParse(port[1..], out var n) && n is > 0 and < 65536)) return (null, "The number after the colon has to be a port, like :445."); if (name.Length == 0 || name.Any(char.IsWhiteSpace) || !name.StartsWith('[') && name.Any(x => !(char.IsLetterOrDigit(x) || x is '.' or '-' or '_'))) return (null, "That doesn't look like an address.");
        path = string.Join('/', path.Split('/').Select(p => Uri.EscapeDataString(Uri.UnescapeDataString(p)))); if (path == "/") path = "";
        return ($"{scheme}://{(user.Length > 0 ? Uri.EscapeDataString(Uri.UnescapeDataString(user)) + "@" : "")}{name}{port}{path}", null);
    }
    /// <summary>What to call it: "films on nas".</summary>
    public static string Title(string url) { if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url; var last = Uri.UnescapeDataString(u.AbsolutePath.Trim('/')); if (last.Contains('/')) last = last[(last.LastIndexOf('/') + 1)..]; return last.Length > 0 ? $"{last} on {u.Host}" : u.Host; }
}
