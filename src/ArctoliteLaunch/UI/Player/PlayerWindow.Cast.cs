using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Player;
using Arctolite.Core.Apps.Player.Casting;
using Arctolite.Services;
using LibVLCSharp.Shared;

namespace Arctolite.UI.Player;

/// <summary>
/// Casting: the Cast button opens a sheet that finds Chromecasts (libVLC's own renderer discovery, mDNS
/// _googlecast._tcp through its "microdns" module; VLC streams and converts the video itself) and DLNA / UPnP TVs
/// (SSDP; the file is served from this PC over a small HTTP server at a random-token URL, controlled with UPnP
/// AVTransport). While casting, a remote card replaces the control bar: play/pause, ±10 s, seek, volume, stop.
/// </summary>
public sealed partial class PlayerWindow
{
    sealed class CastSession
    {
        public required string Name;
        public RendererItem? Chromecast;
        public DlnaControl? Dlna;
        public MediaFileServer? Server;
        public string State = "";
        public TimeSpan Position, Duration;
        public bool Busy;
    }

    static readonly HttpClient CastHttp = new() { Timeout = TimeSpan.FromSeconds(8) };
    CastSession? _cast;
    GlassButton _castBtn = null!;
    RendererDiscoverer? _discoverer;
    readonly List<RendererItem> _chromecasts = new();
    event Action? ChromecastsChanged;
    Border _castCard = null!;
    TextBlock _castName = null!, _castTime = null!;
    GlassButton _castPlay = null!;
    GlassSlider _castSeek = null!, _castVolume = null!;
    readonly DispatcherTimer _castPoll = new() { Interval = TimeSpan.FromSeconds(1) };

    void BuildCast()
    {
        _castBtn = Btn("", "Cast to a TV or Chromecast", () => _ = ShowCastSheet());

        _castName = Ui.Text("", 17, Brushes.White, FontWeights.SemiBold);
        _castName.TextTrimming = TextTrimming.CharacterEllipsis;
        _castTime = Ui.Text("", 14, new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)));
        _castSeek = new GlassSlider(0, 1, 0, 0.001) { Margin = new Thickness(0, 8, 0, 4) };
        AutomationProperties.SetName(_castSeek, "Seek on the TV");
        _castSeek.Committed += f => CastSeekFraction(f);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        var back = TextBtn("‹ 10", "Back 10 seconds on the TV", () => CastSkip(-10));
        _castPlay = Btn(Glyph.Play, "Play or pause on the TV", CastPlayPause, 72);
        var fwd = TextBtn("10 ›", "Forward 10 seconds on the TV", () => CastSkip(10));
        var stop = new GlassButton("", "Stop casting") { MinHeight = 56, Margin = new Thickness(18, 0, 0, 0) };
        stop.Click += () => _ = EndCast(resumeHere: true);
        foreach (var b in new FrameworkElement[] { back, _castPlay, fwd }) { b.Margin = new Thickness(6, 0, 6, 0); row.Children.Add(b); }
        row.Children.Add(stop);
        var volRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var volIcon = Ui.Icon(Glyph.Volume, 18, Brushes.White);
        volIcon.VerticalAlignment = VerticalAlignment.Center;
        volIcon.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(volIcon, Dock.Left);
        volRow.Children.Add(volIcon);
        _castVolume = new GlassSlider(0, 100, Math.Min(100, _s.Volume), 1);
        AutomationProperties.SetName(_castVolume, "Volume on the TV");
        _castVolume.Committed += v => CastVolume((int)v);
        volRow.Children.Add(_castVolume);

        var stack = new StackPanel { Width = 520 };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        var castIcon = Ui.Icon("", 22, Brushes.White);
        castIcon.Margin = new Thickness(0, 0, 12, 0);
        castIcon.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(castIcon);
        head.Children.Add(_castName);
        stack.Children.Add(head);
        stack.Children.Add(_castTime);
        stack.Children.Add(_castSeek);
        stack.Children.Add(row);
        stack.Children.Add(volRow);
        _castCard = GlassCard(stack, 28);
        _castCard.Padding = new Thickness(26, 20, 26, 20);
        _castCard.HorizontalAlignment = HorizontalAlignment.Center;
        _castCard.VerticalAlignment = VerticalAlignment.Bottom;
        _castCard.Margin = new Thickness(0, 0, 0, 40);
        _castCard.Visibility = Visibility.Collapsed;
        _castCard.SetValue(System.Windows.Controls.Panel.ZIndexProperty, 5);
        _castPoll.Tick += (_, _) => _ = PollCast();
    }

    bool Casting => _cast is not null;

    // ───────── device sheet ─────────

    async Task ShowCastSheet()
    {
        CloseMenu();
        if (_vlc is null) return;
        StartChromecastDiscovery();
        var dlna = new List<DlnaRenderer>();
        var cts = new CancellationTokenSource();
        var picked = await _sheets.Show<object?>(done =>
        {
            var page = new StackPanel();
            page.Children.Add(SheetHost.Header("Cast", "TVs, Chromecasts and speakers on this network. The PC stays on while it casts."));
            if (_cast is { } now)
            {
                var stop = new GlassButton("", $"Stop casting to {now.Name}", accent: true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
                stop.Click += () => { done(null); _ = EndCast(resumeHere: true); };
                page.Children.Add(stop);
            }
            var status = Ui.Text("Looking for devices…", 14, Theme.SubText, wrap: true);
            page.Children.Add(status);
            var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            page.Children.Add(list);
            void Fill()
            {
                list.Children.Clear();
                foreach (var cc in _chromecasts.ToList())
                {
                    var item = cc;
                    list.Children.Add(DeviceRow("", item.Name, item.CanRenderVideo ? "Chromecast" : "Chromecast audio", () => done(item)));
                }
                foreach (var d in dlna.ToList())
                {
                    var dev = d;
                    list.Children.Add(DeviceRow("", dev.Name, dev.Model.Length > 0 ? "DLNA · " + dev.Model : "DLNA TV", () => done(dev)));
                }
                status.Text = list.Children.Count == 0 ? "Looking for devices… Make sure the TV is on and on the same Wi-Fi." : "Tap a device to play this video on it.";
            }
            Action refill = () => Dispatcher.BeginInvoke(Fill);
            ChromecastsChanged += refill;
            async Task Search()
            {
                try
                {
                    await Ssdp.DiscoverAsync(CastHttp, TimeSpan.FromSeconds(4), d => Dispatcher.BeginInvoke(() =>
                    {
                        if (dlna.Any(x => x.Usn == d.Usn)) return;
                        dlna.Add(d);
                        Fill();
                    }), cts.Token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn("Cast (SSDP): " + ex.Message); }
                if (!cts.IsCancellationRequested) await Dispatcher.InvokeAsync(() => { if (list.Children.Count == 0) status.Text = "No devices found. Check the TV is on the same network, and that Windows lets Arctolite use private networks."; });
            }
            _ = Task.Run(Search);
            Fill();
            var again = new GlassButton(Glyph.Refresh, "Search again");
            again.Click += () => { dlna.Clear(); Fill(); _ = Task.Run(Search); };
            var cancel = new GlassButton(null, "Close");
            cancel.Click += () => done(null);
            var dock = new DockPanel();
            var buttons = SheetHost.Buttons(again, cancel);
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            dock.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            dock.Unloaded += (_, _) => ChromecastsChanged -= refill;
            return dock;
        }, 560);
        cts.Cancel();
        if (picked is RendererItem cc) CastToChromecast(cc);
        else if (picked is DlnaRenderer d) await CastToDlna(d);
    }

    static FrameworkElement DeviceRow(string glyph, string name, string detail, Action pick)
    {
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        texts.Children.Add(Ui.Text(name, 16, Theme.Text, FontWeights.SemiBold));
        texts.Children.Add(Ui.Text(detail, 12.5, Theme.SubText));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 10, 14, 10) };
        row.Children.Add(Ui.Icon(glyph, 22, Theme.Text));
        row.Children.Add(texts);
        var b = new GlassButton(null) { Child = row, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0), Margin = new Thickness(0, 0, 0, 8), MinHeight = 64 };
        AutomationProperties.SetName(b, "Cast to " + name);
        b.Click += pick;
        return b;
    }

    /// <summary>libVLC 3's renderer discovery for Chromecasts ("microdns_renderer", mDNS _googlecast._tcp).</summary>
    void StartChromecastDiscovery()
    {
        if (_discoverer is not null || _vlc is null) return;
        try
        {
            var name = _vlc.RendererList.Select(r => r.Name).FirstOrDefault(n => n.Contains("microdns", StringComparison.OrdinalIgnoreCase)) ?? "microdns_renderer";
            var d = new RendererDiscoverer(_vlc, name);
            d.ItemAdded += (_, e) => Dispatcher.BeginInvoke(() => { if (!_chromecasts.Any(c => c.Name == e.RendererItem.Name)) _chromecasts.Add(e.RendererItem); ChromecastsChanged?.Invoke(); });
            d.ItemDeleted += (_, e) => Dispatcher.BeginInvoke(() => { _chromecasts.RemoveAll(c => c.Name == e.RendererItem.Name); ChromecastsChanged?.Invoke(); });
            if (d.Start()) _discoverer = d;
            else { d.Dispose(); Log.Warn("Cast: Chromecast discovery didn't start"); }
        }
        catch (Exception ex) { Log.Warn("Cast (Chromecast discovery): " + ex.Message); }
    }

    // ───────── Chromecast (through VLC) ─────────

    /// <summary>VLC sends the video to the Chromecast (converting it when needed). It only takes effect when a file starts, so the file reopens at the same spot.</summary>
    void CastToChromecast(RendererItem item)
    {
        if (_mp is null || _list.Count == 0 || _media is null) { Flash("Open a video first, then cast it"); return; }
        if (_cast is not null) _ = EndCast(resumeHere: false);
        long at = Math.Max(1, _mp.Time);
        bool paused = !_mp.IsPlaying;
        var mp = _mp;
        Vlc(() => mp.SetRenderer(item));
        _cast = new CastSession { Name = item.Name, Chromecast = item };
        ReopenHere(at, paused, _mp.Rate);
        ShowCastCard();
        _toast.Show($"Casting to {item.Name}");
    }

    // ───────── DLNA (our own little server + AVTransport) ─────────

    async Task CastToDlna(DlnaRenderer r)
    {
        if (_mp is null || _list.Count == 0) { Flash("Open a video first, then cast it"); return; }
        if (_cast is not null) await EndCast(resumeHere: false);
        var path = _list[_index];
        long at = Math.Max(0, _mp.Time), len = Math.Max(0, _mp.Length);
        var title = DisplayName(path);
        var session = new CastSession { Name = r.Name, Dlna = new DlnaControl(r, CastHttp) };
        _cast = session;
        if (_mp.IsPlaying) { var mp = _mp; Vlc(() => mp.SetPause(true)); }
        ShowCastCard();
        _castTime.Text = "Connecting…";
        try
        {
            await Task.Run(async () =>
            {
                var local = Ssdp.LocalAddressFor(r.Host) ?? throw new InvalidOperationException("This PC has no address on the TV's network");
                session.Server = new MediaFileServer(path);
                long size = new FileInfo(path).Length;
                await session.Dlna.LoadAsync(session.Server.UrlFor(local), title, session.Server.Mime, size, len > 0 ? TimeSpan.FromMilliseconds(len) : null);
                await session.Dlna.PlayAsync();
                if (at > 5000)
                {
                    // Most TVs only seek once they're playing.
                    for (int i = 0; i < 20; i++)
                    {
                        await Task.Delay(500);
                        try { if ((await session.Dlna.StatusAsync()).State == "PLAYING") break; } catch { }
                    }
                    try { await session.Dlna.SeekAsync(TimeSpan.FromMilliseconds(at)); } catch { }
                }
            });
            if (!ReferenceEquals(_cast, session)) return;
            _toast.Show($"Playing on {r.Name}");
            KeepAwake(true);
        }
        catch (Exception ex)
        {
            Log.Warn("Cast (DLNA): " + ex.Message);
            if (ReferenceEquals(_cast, session)) await EndCast(resumeHere: false);
            _toast.Show($"{r.Name} couldn't play it: {ex.Message}");
        }
    }

    // ───────── remote card ─────────

    void ShowCastCard()
    {
        if (_cast is null) return;
        _castName.Text = $"Casting to {_cast.Name}";
        _castCard.Visibility = Visibility.Visible;
        Arctolite.UI.Notifications.LiveActivities.Start("player.cast", "player", $"Casting to {_cast.Name}", "Arctolite Player",
            actions: new[] { new Arctolite.Core.Notifications.LiveAction("stop", "Stop") }, onAction: action => { _ = EndCast(resumeHere: true); });
        _bottom.Visibility = Visibility.Collapsed;
        _castBtn.SetAccent(true, CustomAccent);
        _status.Text = "";
        _castPoll.Start();
        _ = PollCast();
    }

    async Task PollCast()
    {
        var c = _cast;
        if (c is null) { _castPoll.Stop(); return; }
        if (c.Chromecast is not null)
        {
            long t = Math.Max(0, _mp?.Time ?? 0), len = Math.Max(0, _mp?.Length ?? 0);
            c.Position = TimeSpan.FromMilliseconds(t); c.Duration = TimeSpan.FromMilliseconds(len);
            c.State = _mp?.IsPlaying == true ? "PLAYING" : "PAUSED";
        }
        else if (c.Dlna is { } d && !c.Busy && c.Server is not null)
        {
            c.Busy = true;
            try
            {
                var st = await Task.Run(d.StatusAsync);
                c.State = st.State; c.Position = st.Position;
                if (st.Duration > TimeSpan.Zero) c.Duration = st.Duration;
                else if (_mp is { Length: > 0 } mp) c.Duration = TimeSpan.FromMilliseconds(mp.Length);
                if (st.State == "STOPPED" && c.Duration > TimeSpan.Zero && c.Position == TimeSpan.Zero && c.State != "") { /* finished or stopped on the TV */ }
            }
            catch { c.State = "?"; }
            finally { c.Busy = false; }
        }
        if (!ReferenceEquals(c, _cast)) return;
        _castTime.Text = c.Duration > TimeSpan.Zero ? $"{Fmt((long)c.Position.TotalMilliseconds)} / {Fmt((long)c.Duration.TotalMilliseconds)}" : c.State == "?" ? "Can't reach the TV" : Fmt((long)c.Position.TotalMilliseconds);
        if (c.Duration > TimeSpan.Zero && !_castSeek.IsMouseCaptureWithin) _castSeek.Value = Math.Clamp(c.Position.TotalMilliseconds / c.Duration.TotalMilliseconds, 0, 1);
        bool playing = c.State is "PLAYING" or "TRANSITIONING";
        _castPlay.GlyphText = playing ? "" : Glyph.Play;
        AutomationProperties.SetName(_castPlay, playing ? "Pause on the TV" : "Play on the TV");
    }

    void CastDo(Func<DlnaControl, Task> act, string? flash = null)
    {
        if (_cast?.Dlna is not { } d) return;
        if (flash is not null) Flash(flash);
        _ = Task.Run(() => act(d)).ContinueWith(t =>
        {
            if (t.IsFaulted) _toast.Show("The TV didn't respond: " + t.Exception?.GetBaseException().Message);
            _ = PollCast();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void CastPlayPause()
    {
        if (_cast is null) return;
        if (_cast.Chromecast is not null) { TogglePlay(); _ = PollCast(); return; }
        bool playing = _cast.State is "PLAYING" or "TRANSITIONING";
        _cast.State = playing ? "PAUSED_PLAYBACK" : "PLAYING"; // shows at once; the next poll corrects it
        CastDo(d => playing ? d.PauseAsync() : d.PlayAsync());
        _castPlay.GlyphText = playing ? Glyph.Play : "";
    }

    void CastSkip(int seconds)
    {
        if (_cast is null) return;
        if (_cast.Chromecast is not null) { SkipBy(seconds); return; }
        var to = _cast.Position + TimeSpan.FromSeconds(seconds);
        if (to < TimeSpan.Zero) to = TimeSpan.Zero;
        if (_cast.Duration > TimeSpan.Zero && to > _cast.Duration) to = _cast.Duration - TimeSpan.FromSeconds(1);
        _cast.Position = to;
        CastDo(d => d.SeekAsync(to), (seconds > 0 ? "› " : "‹ ") + Math.Abs(seconds) + " s");
    }

    void CastSeekFraction(double f)
    {
        if (_cast is null) return;
        if (_cast.Chromecast is not null) { SeekTo(f); return; }
        if (_cast.Duration <= TimeSpan.Zero) return;
        var to = TimeSpan.FromMilliseconds(_cast.Duration.TotalMilliseconds * Math.Clamp(f, 0, 0.999));
        _cast.Position = to;
        CastDo(d => d.SeekAsync(to));
    }

    void CastVolume(int v)
    {
        if (_cast is null) return;
        if (_cast.Chromecast is not null) { SetVolume(v); return; }
        CastDo(d => d.SetVolumeAsync(v), $"TV volume {v}%");
    }

    /// <summary>Stops casting. <paramref name="resumeHere"/>: the video carries on in this window from the TV's spot (paused).</summary>
    async Task EndCast(bool resumeHere)
    {
        var c = _cast;
        if (c is null) return;
        _cast = null;
        Arctolite.UI.Notifications.LiveActivities.End("player.cast");
        if (!IsActive) Arctolite.UI.Notifications.NotificationHub.PostSimple("player", "Casting ended", $"Stopped playing on {c.Name}.", tag: "cast", kind: "cast");
        _castPoll.Stop();
        _castCard.Visibility = Visibility.Collapsed;
        if (!HomeShown && _mode != "pip") _bottom.Visibility = Visibility.Visible;
        _castBtn.SetAccent(false, CustomAccent);
        ApplyLook(); // the button's normal colour on the bar
        if (c.Chromecast is not null && _mp is not null)
        {
            long at = Math.Max(1, _mp.Time);
            var mp = _mp;
            Vlc(() => mp.SetRenderer(null));
            if (resumeHere && _media is not null && _list.Count > 0) ReopenHere(at, paused: true, _mp.Rate);
        }
        if (c.Dlna is { } d)
        {
            try { await Task.Run(d.StopAsync).WaitAsync(TimeSpan.FromSeconds(4)); } catch { }
            c.Server?.Dispose();
            if (resumeHere && _mp is not null && c.Position > TimeSpan.Zero && _mp.Length > 0)
            {
                long at = (long)c.Position.TotalMilliseconds;
                var mp = _mp;
                Vlc(() => { if (mp.Length > at) mp.Time = at; });
            }
            UpdatePlayState();
        }
        Flash("Stopped casting");
    }

    /// <summary>A new file while casting to a DLNA TV: send that one too.</summary>
    void CastFollowsNewFile()
    {
        if (_cast?.Dlna is not { } d) return;
        var renderer = d.Renderer;
        Dispatcher.BeginInvoke(async () => { await Task.Delay(400); await CastToDlna(renderer); }, DispatcherPriority.Background);
    }

    void ShutdownCast()
    {
        _castPoll.Stop();
        var c = _cast;
        _cast = null;
        if (c?.Dlna is { } d) _ = Task.Run(async () => { try { await d.StopAsync(); } catch { } c.Server?.Dispose(); });
        var disc = _discoverer;
        _discoverer = null;
        if (disc is not null) Vlc(() => { try { disc.Stop(); disc.Dispose(); } catch { } });
    }
}
