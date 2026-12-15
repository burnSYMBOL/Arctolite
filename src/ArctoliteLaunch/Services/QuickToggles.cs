using Windows.Devices.Radios;
using Windows.Media.Control;

namespace Arctolite.Services;

/// <summary>Wi-Fi, Bluetooth and airplane mode through Windows' radio API (falls back to Settings when not allowed).</summary>
public static class RadioToggles
{
    static async Task<Radio?> Find(RadioKind kind)
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            return radios.FirstOrDefault(r => r.Kind == kind);
        }
        catch (Exception ex) { Log.Info("Radios: " + ex.Message); return null; }
    }

    /// <summary>On/off, or null when there's no such radio (or Windows won't tell).</summary>
    public static async Task<bool?> GetAsync(RadioKind kind) => await Find(kind) is { } r ? r.State == RadioState.On : null;

    /// <summary>Turns a radio on or off. Returns false when Windows doesn't allow it (open Settings instead).</summary>
    public static async Task<bool> SetAsync(RadioKind kind, bool on)
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return false;
            var r = await Find(kind);
            if (r is null) return false;
            return await r.SetStateAsync(on ? RadioState.On : RadioState.Off) == RadioAccessStatus.Allowed;
        }
        catch (Exception ex) { Log.Info("Radio toggle: " + ex.Message); return false; }
    }

    /// <summary>Wi-Fi, Bluetooth and airplane mode from one read of the radios (Arctolite Center's tiles).</summary>
    public static async Task<(bool? WiFi, bool? Bluetooth, bool? Airplane)> SnapshotAsync()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            bool? State(RadioKind k) => radios.FirstOrDefault(r => r.Kind == k) is { } r ? r.State == RadioState.On : null;
            bool? air;
            if (radios.Count == 0) air = null;
            else if (_beforeAirplane is null) air = false;
            else
            {
                bool allOff = radios.All(r => r.State != RadioState.On);
                if (!allOff) _beforeAirplane = null; // something was turned back on elsewhere
                air = allOff;
            }
            return (State(RadioKind.WiFi), State(RadioKind.Bluetooth), air);
        }
        catch (Exception ex) { Log.Info("Radios: " + ex.Message); return (null, null, null); }
    }

    // Radio states from before airplane mode was turned on here, so turning it off restores exactly those.
    static Dictionary<RadioKind, RadioState>? _beforeAirplane;

    /// <summary>
    /// Airplane mode as Arctolite Launch set it: on while the radios it switched off are still off. (A PC that simply has
    /// Bluetooth off and no Wi-Fi isn't "in airplane mode".)
    /// </summary>
    public static async Task<bool?> GetAirplaneAsync()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            if (radios.Count == 0) return null;
            if (_beforeAirplane is null) return false;
            bool allOff = radios.All(r => r.State != RadioState.On);
            if (!allOff) _beforeAirplane = null; // something was turned back on elsewhere
            return allOff;
        }
        catch { return null; }
    }

    public static async Task<bool> SetAirplaneAsync(bool on)
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return false;
            var radios = await Radio.GetRadiosAsync();
            bool ok = true;
            if (on)
            {
                _beforeAirplane = radios.GroupBy(r => r.Kind).ToDictionary(g => g.Key, g => g.First().State);
                foreach (var r in radios) ok &= await r.SetStateAsync(RadioState.Off) == RadioAccessStatus.Allowed;
            }
            else
            {
                var restore = _beforeAirplane;
                _beforeAirplane = null;
                foreach (var r in radios)
                {
                    var target = restore is not null && restore.TryGetValue(r.Kind, out var st) ? st : RadioState.On;
                    if (target == RadioState.On) ok &= await r.SetStateAsync(RadioState.On) == RadioAccessStatus.Allowed;
                }
            }
            return ok;
        }
        catch { return false; }
    }
}

/// <summary>What's playing (Netflix, Spotify, YouTube, any app that reports to Windows' media controls) and play/pause/skip.</summary>
public static class NowPlaying
{
    public sealed record Info(string Title, string Artist, string App, bool Playing, bool CanPrev, bool CanNext, byte[]? Artwork, bool CanStop = true);

    static string? _artKey;
    static byte[]? _art;
    static DateTime _artAt;

    static GlobalSystemMediaTransportControlsSessionManager? _manager;

    /// <summary>Windows' media session manager (for its change events), or null when it isn't available.</summary>
    public static async Task<GlobalSystemMediaTransportControlsSessionManager?> ManagerAsync()
    {
        try { return _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
        catch (Exception ex) { Log.Info("Media controls: " + ex.Message); return null; }
    }

    static async Task<GlobalSystemMediaTransportControlsSession?> Session()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            return _manager.GetCurrentSession();
        }
        catch (Exception ex) { Log.Info("Media controls: " + ex.Message); return null; }
    }

    public static async Task<Info?> GetAsync()
    {
        var s = await Session();
        if (s is null) return null;
        try
        {
            var props = await s.TryGetMediaPropertiesAsync();
            var pb = s.GetPlaybackInfo();
            byte[]? art = null;
            // Artwork only changes with the song: read it once per song, not on every refresh.
            var artKey = $"{s.SourceAppUserModelId}|{props.Title}|{props.Artist}|{props.AlbumTitle}";
            // Windows can report the new title before the new artwork: keep re-reading for a few seconds after a change.
            if (artKey == _artKey && _art is not null && DateTime.UtcNow - _artAt > TimeSpan.FromSeconds(6)) art = _art;
            else if (props.Thumbnail is { } thumb)
            {
                try
                {
                    using var stream = await thumb.OpenReadAsync();
                    using var ms = new MemoryStream();
                    await stream.AsStreamForRead().CopyToAsync(ms);
                    art = ms.ToArray();
                }
                catch { }
                if (art is not null) { if (artKey != _artKey) _artAt = DateTime.UtcNow; _artKey = artKey; _art = art; } // failures aren't cached
            }
            var app = s.SourceAppUserModelId ?? "";
            app = app.Split('!')[0].Split('_')[0];
            if (app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) app = app[..^4];
            return new Info(
                string.IsNullOrWhiteSpace(props.Title) ? "Playing" : props.Title,
                props.Artist ?? "",
                app,
                pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                pb.Controls.IsPreviousEnabled,
                pb.Controls.IsNextEnabled,
                art,
                pb.Controls.IsStopEnabled || pb.Controls.IsPauseEnabled);
        }
        catch (Exception ex) { Log.Info("Media info: " + ex.Message); return null; }
    }

    public static async Task PlayPauseAsync() { if (await Session() is { } s) await s.TryTogglePlayPauseAsync(); else MediaKey(0xB3); }
    public static async Task NextAsync() { if (await Session() is { } s) await s.TrySkipNextAsync(); else MediaKey(0xB0); }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    /// <summary>Nothing is playing: the media key goes to whichever app played last (Windows resumes it, like the iPhone).</summary>
    static void MediaKey(byte vk)
    {
        try { keybd_event(vk, 0, 1, UIntPtr.Zero); keybd_event(vk, 0, 1 | 2, UIntPtr.Zero); } // KEYEVENTF_EXTENDEDKEY, then key up
        catch (Exception ex) { Log.Info("Media key: " + ex.Message); }
    }
    /// <summary>Stop (apps that can't stop, like most browsers, are paused instead).</summary>
    public static async Task StopAsync()
    {
        if (await Session() is not { } s) return;
        try
        {
            if (s.GetPlaybackInfo().Controls.IsStopEnabled && await s.TryStopAsync()) return;
            await s.TryPauseAsync();
        }
        catch (Exception ex) { Log.Info("Media stop: " + ex.Message); }
    }

    /// <summary>A friendly name for the app that's playing (Spotify, Chrome, Edge…).</summary>
    public static string Friendly(string app)
    {
        var a = app.ToLowerInvariant();
        if (a.Contains("arctoliteplayer") || a.Contains("arctolite")) return "Arctolite Player";
        if (a.Contains("spotify")) return "Spotify";
        if (a.Contains("chrome")) return "Chrome";
        if (a.Contains("msedge") || a.Contains("edge")) return "Edge";
        if (a.Contains("firefox")) return "Firefox";
        if (a.Contains("zunemusic") || a.Contains("media")) return "Media Player";
        if (a.Contains("netflix")) return "Netflix";
        if (a.Contains("vlc")) return "VLC";
        return app;
    }

    /// <summary>Where the current media is (estimated forward since Windows last reported it, while playing).</summary>
    public sealed record Timeline(TimeSpan Position, TimeSpan Duration, bool CanSeek);

    /// <summary>The playing app's position and length, or null when it doesn't report a timeline.</summary>
    public static async Task<Timeline?> GetTimelineAsync()
    {
        if (await Session() is not { } s) return null;
        try
        {
            var t = s.GetTimelineProperties();
            var pb = s.GetPlaybackInfo();
            var duration = t.EndTime - t.StartTime;
            if (duration <= TimeSpan.Zero) return null;
            var pos = t.Position - t.StartTime;
            if (pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing && t.LastUpdatedTime.Year > 2000)
            {
                var since = DateTimeOffset.Now - t.LastUpdatedTime;
                if (since > TimeSpan.Zero && since < TimeSpan.FromHours(6)) pos += since * (pb.PlaybackRate ?? 1.0);
            }
            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
            if (pos > duration) pos = duration;
            return new Timeline(pos, duration, pb.Controls.IsPlaybackPositionEnabled);
        }
        catch (Exception ex) { Log.Info("Media timeline: " + ex.Message); return null; }
    }

    /// <summary>Jumps to a position (apps that allow it: most players, not every browser tab).</summary>
    public static async Task<bool> SeekAsync(TimeSpan position)
    {
        if (await Session() is not { } s) return false;
        try
        {
            var start = s.GetTimelineProperties().StartTime;
            return await s.TryChangePlaybackPositionAsync((start + position).Ticks);
        }
        catch (Exception ex) { Log.Info("Media seek: " + ex.Message); return false; }
    }

    public static async Task PreviousAsync() { if (await Session() is { } s) await s.TrySkipPreviousAsync(); else MediaKey(0xB1); }
}
