using System.Security.Cryptography;
using System.Text;
using Arctolite.Services;
using LibVLCSharp.Shared;

namespace Arctolite.UI.Player;

/// <summary>
/// Pictures of files for the library, Continue watching and music: a picture file as it is; for films macOS' own
/// preview, and for the kinds macOS doesn't know (MKV, AVI, WebM…) a frame VLC takes a tenth of the way in; for songs their
/// cover. Made once and kept in the player's data folder; two at a time, so a big library doesn't slow the Mac down.
/// </summary>
static class Pictures
{
    static readonly SemaphoreSlim Slots = new(2, 2), OneVlc = new(1, 1);
    static readonly HashSet<string> Tried = new(); // files without a picture: not again until the app restarts
    static string Folder => Path.Combine(PlayerApp.DataDir, "Pictures");
    const int Keep = 3000;

    public static async Task<Bitmap?> Load(string path, int px)
    {
        await Slots.WaitAsync();
        try { return await Task.Run(() => Make(path, px)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or VLCException) { Log.Info("Picture: " + e.Message); return null; }
        finally { Slots.Release(); }
    }

    static async Task<Bitmap?> Make(string path, int px)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length == 0) return null;
        if (Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp" or ".heic") return Ui.Decode(path, px);
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{path}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{px}")), 0, 16) + ".jpg";
        var at = Path.Combine(Folder, name);
        if (File.Exists(at)) return Ui.Decode(at);
        lock (Tried) if (Tried.Contains(name)) return null;
        Directory.CreateDirectory(Folder);
        if (PlayerEngine.IsAudio(path))
        {
            // The cover inside the song, else one beside it. (macOS' preview of a song without one is a grey note: not that.)
            if (await Cover(path, at)) { Trim(); return Ui.Decode(at, px); }
            if (Beside(path) is { } cover) return Ui.Decode(cover, px);
        }
        else if (Preview(path, px) is { } jpeg) { Storage.Put(at, jpeg); Trim(); return Ui.Decode(jpeg); }
        else if (await Frame(path, px, at)) { Trim(); return Ui.Decode(at, px); }
        lock (Tried) Tried.Add(name);
        return null;
    }

    static unsafe byte[]? Preview(string path, int px)
    {
        PlayerEngine.Ready(); int n; var p = Native.arc_preview(path, px, &n); if (p is null) return null;
        try { return new ReadOnlySpan<byte>(p, n).ToArray(); } finally { Native.arc_free(p); }
    }

    /// <summary>A cover beside a song.</summary>
    static string? Beside(string path)
    {
        if (!PlayerEngine.IsAudio(path) || Path.GetDirectoryName(path) is not { } dir) return null;
        return new[] { "cover", "folder", "front", "album" }.SelectMany(n => new[] { ".jpg", ".jpeg", ".png" }.Select(e => Path.Combine(dir, n + e))).FirstOrDefault(File.Exists);
    }

    /// <summary>The cover inside a song, as VLC finds it.</summary>
    static async Task<bool> Cover(string path, string to)
    {
        using var m = new Media(await PlayerEngine.GetAsync(), path, FromType.FromPath);
        var read = await m.Parse(MediaParseOptions.ParseLocal | MediaParseOptions.FetchLocal, 5000).ConfigureAwait(false);
        await Settled(m);
        if (read != MediaParsedStatus.Done || m.Meta(MetadataType.ArtworkURL) is not { } art || !Uri.TryCreate(art, UriKind.Absolute, out var u) || !u.IsFile || !File.Exists(u.LocalPath)) return false;
        File.Copy(u.LocalPath, to, true); return true;
    }

    /// <summary>
    /// VLC says "read" from inside its own list of listeners: letting go of the file right then takes that list away under
    /// it (a crash). Taking a listener off waits until VLC is through with the list.
    /// </summary>
    static async Task Settled(Media m) { EventHandler<MediaParsedChangedEventArgs> none = (_, _) => { }; await Task.Delay(60).ConfigureAwait(false); m.ParsedChanged += none; m.ParsedChanged -= none; await Task.Delay(20).ConfigureAwait(false); }

    /// <summary>One frame, by VLC: silent, without a window, and not longer than a few seconds.</summary>
    static async Task<bool> Frame(string path, int px, string to)
    {
        await OneVlc.WaitAsync();
        try
        {
            var vlc = await PlayerEngine.GetAsync();
            using var screen = new VideoScreen(view: false); using var m = new Media(vlc, path, FromType.FromPath, ":no-audio", ":no-spu", ":no-sub-autodetect-file"); using var p = new MediaPlayer(vlc) { NsObject = screen.Handle };
            bool failed = false; p.EncounteredError += (_, _) => failed = true; p.EndReached += (_, _) => failed = true; p.Play(m);
            async Task<bool> New(long after, int ms) { for (int t = 0; t < ms && !failed; t += 30) { if (screen.Facts.Frames > after) return true; await Task.Delay(30); } return screen.Facts.Frames > after; }
            bool any = await New(0, 5000);
            if (any && p.Length > 20_000) { long n = screen.Facts.Frames; p.Time = p.Length / 10; await Task.Delay(120); await New(Math.Max(n, screen.Facts.Frames), 2500); }
            bool ok = any && screen.Save(to, px, subtitles: false, jpeg: true); p.Stop(); return ok;
        }
        finally { OneVlc.Release(); }
    }

    /// <summary>The newest few thousand are kept.</summary>
    static void Trim()
    {
        var all = new DirectoryInfo(Folder).GetFiles("*.jpg"); if (all.Length <= Keep) return;
        foreach (var f in all.OrderByDescending(f => f.LastWriteTimeUtc).Skip(Keep * 9 / 10)) try { f.Delete(); } catch (IOException) { } // (our own copies, made again when needed)
    }
}
