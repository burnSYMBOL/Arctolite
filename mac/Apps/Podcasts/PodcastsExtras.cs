using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>What 1.2.0 added around listening: trimmed pauses and louder voices, pictures of video episodes, notifications, staying on with the window closed, sharing.</summary>
public sealed partial class PodcastsWindow
{
    // ───────── skipping ─────────

    static readonly int[] SkipChoices = [5, 10, 15, 30, 45, 60, 75, 90];
    string SkipGlyph(bool back) { int n = back ? Store.Settings.SkipBack : Store.Settings.SkipForward; return (back ? "sf:gobackward" : "sf:goforward") + (SkipChoices.Contains(n) ? "." + n : ""); }
    string SkipName(bool back) => back ? $"Back {Store.Settings.SkipBack} seconds" : $"Forward {Store.Settings.SkipForward} seconds";
    void Skip(bool back) => _player.SkipBy(back ? -Store.Settings.SkipBack : Store.Settings.SkipForward);
    void SkipsChanged() { Store.SaveSettingsSoon(); _session.Skips(Store.Settings.SkipBack, Store.Settings.SkipForward); _miniSkip.GlyphText = SkipGlyph(false); AutomationProperties.SetName(_miniSkip, SkipName(false)); _miniSkip.ToolTip = SkipName(false); if (NowPlayingOpen) BuildNowPlaying(); }

    void Queue(Episode e, bool next)
    {
        Store.Keep(e); if (next) _queue.PlayNext(e.Id); else _queue.Add(e.Id); SaveState(); RefreshPage(); UpdateMini(); if (NowPlayingOpen) BuildNowPlaying(); Toast(next ? "Plays next" : "Added to Up Next");
    }
    /// <summary>The show's next episode in the order it's meant to be heard: the next newer one not played.</summary>
    Episode? NextInShow(Episode e) => Store.EpisodesOf(e.PodcastId).Where(x => !x.Played && x.Published > e.Published).MinBy(x => x.Published);

    // ───────── pauses and voices ─────────

    CancellationTokenSource? _pauseStop; DateTime _heard = DateTime.UtcNow; GlassButton? _npDownload; string? _npFor;
    bool TrimOn(Episode? e) => e is not null && Store.Extra(e.PodcastId).TrimSilence is { } own ? own : Store.Settings.TrimSilence;
    bool BoostOn(Episode? e) => e is not null && Store.Extra(e.PodcastId).VoiceBoost is { } own ? own : Store.Settings.VoiceBoost;

    void SetTrim(bool on)
    {
        if (_player.Episode is { } e && Store.Extra(e.PodcastId).TrimSilence is not null) Store.SetExtra(e.PodcastId, x => x.TrimSilence = on); else Store.Settings.TrimSilence = on;
        Store.SaveSettingsSoon(); if (on && _player.Episode is { File: null }) Toast("Pauses are left out once this episode is downloaded"); _ = FindPauses(); if (NowPlayingOpen) BuildNowPlaying();
    }
    void SetBoost(bool on)
    {
        if (_player.Episode is { } e && Store.Extra(e.PodcastId).VoiceBoost is not null) Store.SetExtra(e.PodcastId, x => x.VoiceBoost = on); else Store.Settings.VoiceBoost = on;
        Store.SaveSettingsSoon(); _player.Boost = on; if (NowPlayingOpen) BuildNowPlaying();
    }
    /// <summary>With trimming on: finds the pauses of what's playing. They can only be found in a file, so a stream is downloaded beside (it goes on playing).</summary>
    async Task FindPauses()
    {
        _pauseStop?.Cancel(); var e = _player.Episode; if (e is null || !TrimOn(e)) { _player.Gaps = null; return; }
        if (e.File is null) { if (_player.IsPlaying && !Store.IsDownloading(e)) Store.Download(e); return; }
        var stop = _pauseStop = new CancellationTokenSource(); var found = await Store.PausesAsync(e, stop.Token); if (!stop.IsCancellationRequested && _player.Episode == e && TrimOn(e)) _player.Gaps = found;
    }
    void SoundMenu(Control at)
    {
        var e = _player.Episode; bool trim = TrimOn(e), boost = BoostOn(e); var show = e is null ? null : Store.ShowOf(e); var items = new List<MenuItemSpec> { new(trim ? Check : "", "Trim Silence", () => SetTrim(!trim)), new(boost ? Check : "", "Voice Boost", () => SetBoost(!boost)) };
        if (show is not null)
        {
            var x = Store.Extra(show.Id); bool own = x.TrimSilence is not null || x.VoiceBoost is not null; items.Add(new("-", "-", null));
            items.Add(new(own ? Check : "", "Only for " + show.Title, () => { Store.SetExtra(show.Id, y => { y.TrimSilence = own ? null : trim; y.VoiceBoost = own ? null : boost; }); _player.Boost = BoostOn(e); _ = FindPauses(); Toast(own ? "This show sounds like the others again" : "Kept for this show"); if (NowPlayingOpen) BuildNowPlaying(); }));
        }
        items.Add(new("-", "-", null)); items.Add(new(Speed, "Time Saved: " + LongTime(Store.Settings.Saved), OpenStats)); ShowMenu(items, at, "Sound");
    }
    /// <summary>Adds up what was heard and what speed and trimming saved.</summary>
    void Count()
    {
        var now = DateTime.UtcNow; double real = (now - _heard).TotalSeconds; _heard = now; if (!_player.IsPlaying || _player.IsBuffering || real is <= 0 or > 30) return;
        var st = Store.Settings; st.ListenedSince ??= DateTimeOffset.UtcNow; st.Listened += real; if (_player.Speed > 1) st.Saved += real * (_player.Speed - 1); st.Saved += _player.TakeSaved() / Math.Max(0.5, _player.Speed);
    }
    internal static string LongTime(double s) => s < 60 ? "less than a minute" : s < 3600 ? $"{(int)(s / 60)} min" : s < 360000 ? $"{(int)(s / 3600)} h" + ((int)(s % 3600 / 60) is > 0 and var m ? $" {m} min" : "") : $"{(int)(s / 86400)} days {(int)(s % 86400 / 3600)} h";

    void DownloadedMenu(Episode e) => ShowMenu(new List<MenuItemSpec>
    {
        new(G.Folder, "Show in Finder", () => { if (e.File is { } f) Mac.Reveal(f); }),
        new(ShareGlyph, "Share the File…", () => { if (e.File is { } f && !ShareMenu.Files(_npDownload ?? (Control)this, [f])) Toast("macOS' share menu isn't available."); }),
        new(Trash, "Remove Download", () => { Store.DeleteDownload(e); if (NowPlayingOpen) BuildNowPlaying(); Toast("Download removed. It streams again."); }),
    }, _npDownload, "Downloaded" + (e.AudioBytes > 0 ? " · " + DownloadPlanner.Size(e.AudioBytes) : ""));

    // ───────── sharing ─────────

    /// <summary>macOS' share menu with the episode's page, or with the place in it too.</summary>
    void Share(Episode e, double? at, Control? anchor)
    {
        var show = Store.ShowOf(e); var url = e.Link is { Length: > 0 } l && Uri.TryCreate(l, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? e.Link : e.AudioUrl; if (at is { } t && url == e.AudioUrl) url += "#t=" + (int)t; // (the web's own way to say from where)
        var text = e.Title + (show is null ? "" : " – " + show.Title) + (at is { } s ? ", from " + Playback.Clock(s) : ""); if (ShareMenu.Address(anchor is { IsEffectivelyVisible: true } ? anchor : this, url, text)) return; _ = Ui.Copy(this, text + "\n" + url); Toast("Copied");
    }

    // ───────── video episodes ─────────

    readonly DispatcherTimer _frames = new() { Interval = TimeSpan.FromMilliseconds(33) }; Image? _picture; WriteableBitmap? _frame; bool _framesWired;
    (int, int, bool) _shownPicture;
    void OnPicture() { var now = (_player.Picture.W, _player.Picture.H, _player.Apart); if (NowPlayingOpen && now != _shownPicture) BuildNowPlaying(); _shownPicture = now; PictureClock(); }
    /// <summary>The episode's picture in the artwork's place, and a button for a window of its own.</summary>
    void ShowPicture(Border art, StackPanel page)
    {
        var (pw, ph) = _player.Picture; double w = Math.Min(620, Math.Max(200, Bounds.Width - 48)), h = w * ph / pw, most = Math.Max(160, Bounds.Height * 0.5); if (h > most) { h = most; w = h * pw / ph; } art.Width = w; art.Height = h; art.Background = Brushes.Black;
        if (_player.Apart) { art.Child = new TextBlock { Text = "The video is in its own window.", Foreground = Brushes.White, FontSize = 15, FontFamily = Skin.UiFont, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
        else
        {
            double k = Math.Min(2, pw / w); int fw = Math.Max(16, (int)(w * k) & ~1), fh = Math.Max(16, (int)(h * k) & ~1); if (_frame is null || _frame.PixelSize != new PixelSize(fw, fh)) { _frame?.Dispose(); _frame = new WriteableBitmap(new PixelSize(fw, fh), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque); }
            _picture = new Image { Source = _frame, Stretch = Stretch.Uniform }; AutomationProperties.SetName(_picture, "Video"); art.Child = _picture;
        }
        var big = Pill(_player.Apart ? "sf:pip.enter" : "sf:pip.exit", _player.Apart ? "Bring the Video Back" : "Video in Its Own Window", () => { if (_player.Apart) _player.Unwatch(); else _player.Watch(); }); big.HorizontalAlignment = HorizontalAlignment.Center; big.Margin = new Thickness(0, 12, 0, 0); page.Children.Add(big);
        if (_framesWired) return; _framesWired = true; _frames.Tick += (_, _) => { if (_picture is { } p && _frame is { } f && _player.Frame(f)) { p.InvalidateVisual(); FramesShown++; } };
    }
    internal void PictureClockForChecks() => PictureClock();
    internal int FramesShown { get; private set; }
    /// <summary>Pictures are only fetched while one plays where somebody can see it (and a moment after a jump).</summary>
    void PictureClock()
    {
        StayLit();
        bool run = _picture is not null && NowPlayingOpen && _sight.Seen && _player.IsPlaying && !_player.Apart; if (run == _frames.IsEnabled) return; if (run) _frames.Start(); else { _frames.Stop(); if (_picture is null) _player.NoFrames(); }
    }

    /// <summary>The display stays on while an episode's picture plays where it can be seen; not for sound alone, while paused, or behind other windows.</summary>
    void StayLit()
    {
        bool seen = _player.Picture.W > 0 && (_player.Apart ? _player.ApartSeen : _picture is not null && NowPlayingOpen && _sight.Seen); Mac.StayUp(seen && _player.IsPlaying ? Mac.Stay.Awake : Mac.Stay.Nothing, "Playing a video episode");
    }

    // ───────── new episodes: telling, Up Next ─────────

    /// <summary>What just arrived: into Up Next where the show is set to, and a notification where it's wanted.</summary>
    void Arrivals()
    {
        var came = Store.Arrived.Where(e => Store.Episode(e.Id) is not null).ToList(); Store.Arrived.Clear(); if (came.Count == 0) return; bool queued = false;
        foreach (var e in came.Where(e => Store.Extra(e.PodcastId).UpNext).OrderBy(e => e.Published)) { _queue.Add(e.Id); queued = true; } if (queued) { SaveState(); UpdateMini(); }
        var tell = came.Where(e => Store.Extra(e.PodcastId).Notify).OrderByDescending(e => e.Published).ToList(); if (tell.Count == 0 || IsActive && _sight.Seen) return; var at = DateTime.Now.AddSeconds(2);
        Notices.Set(tell.Count <= 3 ? tell.Select((e, i) => new Notice("episode:" + e.Id, at.AddSeconds(i), Store.ShowOf(e)?.Title ?? "New episode", e.Title) { Moment = true, Kind = "episode" }).ToList()
            : [new Notice("episodes", at, $"{tell.Count} new episodes", string.Join(", ", tell.Select(e => Store.ShowOf(e)?.Title).Distinct().Take(5))) { Moment = true }]);
    }
    async void NotifyAbout(Podcast show, bool on)
    {
        Store.SetExtra(show.Id, x => x.Notify = on); if (!on) { Toast("No notifications for " + show.Title); RefreshPage(); return; }
        Notices.AskOnce(); RefreshPage(); if (Notices.Leave == NoticeLeave.Refused) { Toast("macOS doesn't let Podcasts notify you.", "Settings", Notices.OpenSettings); return; }
        if (Store.Settings.Background) { Toast("You'll hear about new episodes of " + show.Title); return; }
        if (await Sheets.Confirm("Look for new episodes with the window closed?", "Podcasts can only tell you while it runs. It can stay on after you close its window, with an icon in the menu bar, and look about once an hour.", "Stay On", cancel: "Only While Open")) { Store.Settings.Background = true; Store.SaveSettingsSoon(); }
        Toast("You'll hear about new episodes of " + show.Title);
    }
    /// <summary>A notification was clicked.</summary>
    internal void NoticeAnswered(string id, string button)
    {
        Linger.Show(); if (id == "episodes") { SelectTab(0); return; } if (!id.StartsWith("episode:", StringComparison.Ordinal)) return;
        void Go() { if (Store.Episode(id["episode:".Length..]) is not { } e) return; if (button == "play") Play(e); else if (button == "queue") Queue(e, false); else OpenEpisode(e); } if (Store.Loaded) Go(); else Store.Changed += Once; void Once() { if (!Store.Loaded) return; Store.Changed -= Once; Go(); }
    }

    // ───────── the menu bar, with the window closed ─────────

    bool Lingering => Linger.Hidden && !Store.Closed;
    void StayOn() => Linger.Wire(this, () => Store.Settings.Background && Store.Shows.Count > 0 || _player.IsPlaying || Maker.Busy, () => UpdateStatus(true), () => { if (NowPlayingOpen) HideNowPlaying(); _ = PlanRefresh(); });
    void UpdateStatus(bool now = false)
    {
        if (!now && !Lingering) { if (StatusItem.Shown && IsVisible) StatusItem.Remove(); return; } var e = _player.Episode; var items = new List<BarItem>();
        if (e is not null) { items.Add(new(e.Title.Length > 60 ? e.Title[..58] + "…" : e.Title)); items.Add(new(_player.IsPlaying ? "Pause" : "Play", TogglePlay)); items.Add(new(SkipName(false), () => Skip(false))); items.Add(new(SkipName(true), () => Skip(true))); items.Add(new("-")); }
        else if (_queue.Count > 0) { items.Add(new("Play Up Next", TogglePlay)); items.Add(new("-")); }
        items.Add(new("Check for New Episodes", () => _ = RefreshAll(quiet: true))); items.Add(new("Open Podcasts", Linger.Show)); StatusItem.Set(_player.IsPlaying ? "waveform" : "antenna.radiowaves.left.and.right", null, items);
    }

    // ───────── settings ─────────

    void ExtraSettings(StackPanel s)
    {
        var st = Store.Settings;
        s.Children.Add(SettingsCaption("Playing"));
        s.Children.Add(SwitchRow("Trim silence", "Leaves out the pauses in the talk. It works on downloaded episodes; one you stream is downloaded beside.", st.TrimSilence, on => { st.TrimSilence = on; Store.SaveSettingsSoon(); _ = FindPauses(); }));
        s.Children.Add(SwitchRow("Voice boost", "Quiet voices become louder, loud ones don't.", st.VoiceBoost, on => { st.VoiceBoost = on; Store.SaveSettingsSoon(); _player.Boost = BoostOn(_player.Episode); }));
        s.Children.Add(SwitchRow("Go on with the show", "When Up Next is empty, the show's next episode plays.", st.ContinueShow, on => { st.ContinueShow = on; Store.SaveSettingsSoon(); }));
        Control Skips(string title, bool back) { var p = new StackPanel { Margin = new Thickness(0, 10, 0, 0) }; p.Children.Add(Ui.Text(title, 14)); int now = Array.IndexOf(SkipChoices, back ? st.SkipBack : st.SkipForward); var c = new ChoiceChips(SkipChoices.Take(6).Select(n => n + " s").ToList(), now); c.SelectionChanged += i => { if (back) st.SkipBack = SkipChoices[i]; else st.SkipForward = SkipChoices[i]; SkipsChanged(); }; p.Children.Add(c); return p; }
        s.Children.Add(Skips("Skip back", true)); s.Children.Add(Skips("Skip forward", false));
        s.Children.Add(SettingsCaption("With the window closed"));
        s.Children.Add(SwitchRow("Look for new episodes", "Podcasts stays on after you close the window, with an icon in the menu bar, and looks about once an hour (less often on battery). Off: it only stays while something plays.", st.Background, on => { st.Background = on; Store.SaveSettingsSoon(); }));
        s.Children.Add(Ui.Text("Which shows tell you about new episodes is set in each show's ⋯ menu.", 13, Skin.SubText, wrap: true));
    }

    /// <summary>Everything that's set for one show, in one place.</summary>
    async void ShowSettingsFor(Podcast show)
    {
        var x = Store.Extra(show.Id);
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel { Margin = new Thickness(4, 0, 18, 0) };
            s.Children.Add(SwitchRow("Tell me about new episodes", "A notification when one appears.", x.Notify, on => { Store.SetExtra(show.Id, y => y.Notify = on); if (on) Notices.AskOnce(); }));
            s.Children.Add(SwitchRow("Put new episodes in Up Next", "", x.UpNext, on => Store.SetExtra(show.Id, y => y.UpNext = on)));
            s.Children.Add(SwitchRow("Download new episodes", "As set in Settings.", show.AutoDownload, on => { show.AutoDownload = on; Store.MarkDirty(show.Id); }));
            s.Children.Add(SwitchRow("Oldest episodes first", "", !show.NewestFirst, on => { show.NewestFirst = !on; Store.MarkDirty(show.Id); }));
            Control Secs(string title, string what, double now, Action<double> set) { var p = new StackPanel { Margin = new Thickness(0, 14, 0, 0) }; p.Children.Add(Ui.Text(title, 14)); p.Children.Add(Ui.Text(what, 12, Skin.SubText, wrap: true)); int[] n = [0, 15, 30, 45, 60, 90, 120]; var c = new ChoiceChips(n.Select(v => v == 0 ? "Off" : v + " s").ToList(), Array.IndexOf(n, (int)now)); c.SelectionChanged += i => set(n[i]); p.Children.Add(c); return p; }
            s.Children.Add(Secs("Skip the start", "An intro that's always the same.", x.SkipStart, v => Store.SetExtra(show.Id, y => y.SkipStart = v)));
            s.Children.Add(Secs("Skip the end", "Credits and the like: the episode counts as played there.", x.SkipEnd, v => Store.SetExtra(show.Id, y => y.SkipEnd = v)));
            var root = new DockPanel(); var h = SheetHost.Header(show.Title, "Settings for this show"); DockPanel.SetDock(h, Dock.Top); root.Children.Add(h); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); var b = SheetHost.Buttons(ok); DockPanel.SetDock(b, Dock.Bottom); root.Children.Add(b); root.Children.Add(Kit.Scroller(s)); return root;
        }, 540);
        Store.SaveNow(); RefreshPage();
    }
}
