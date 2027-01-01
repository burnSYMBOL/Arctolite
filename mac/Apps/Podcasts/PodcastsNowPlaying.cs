using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>
/// Now Playing: a full-window sheet over the app with the artwork, a scrubber, skip back 15 / play / forward 30,
/// speed, the sleep timer, chapters, Up Next and the show notes. Esc or the chevron closes it.
/// </summary>
public sealed partial class PodcastsWindow
{
    readonly Grid _npLayer = new() { Visibility = Visibility.Collapsed };
    readonly TranslateTransform _npShift = new();
    GlassSlider? _npSlider;
    GlassSlider? _npVolume;
    TextBlock? _npElapsed, _npRemaining, _npChapter;
    GlassButton? _npPlay;
    GlassButton? _npSpeed, _npSleep;
    StackPanel? _npChapterList;
    bool _npScrubbing;
    string _npPanel = "Up Next";
    int _npChapterShown = -2;

    bool NowPlayingOpen => _npLayer.Visibility == Visibility.Visible;

    void BuildNowPlayingLayer()
    {
        _npLayer.RenderTransform = _npShift;
        // Below the window's top bar (row 1), so its minimise / maximise / full-screen / close buttons stay reachable.
        Grid.SetRow(_npLayer, 1);
        Root.Children.Insert(Root.Children.IndexOf(Menu), _npLayer);
    }

    void ShowNowPlaying()
    {
        if (NowPlayingOpen) return;
        BuildNowPlaying();
        _npLayer.Visibility = Visibility.Visible;
        PictureClock();
        _npShift.Y = Math.Max(300, Bounds.Height * 0.6);
        _npLayer.Opacity = 0;
        Anim.Fade(_npLayer, 1, 160);
        Anim.To(_npShift, TranslateTransform.YProperty, 0, 340, Anim.Decelerate);
    }

    /// <summary>Swiping the picture down closes Now Playing (so do the chevron and Esc).</summary>
    void DragToClose(Control on)
    {
        Point? from = null;
        UI.Touch.SetDrags(on, true); on.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { from = e.GetPosition(this); e.Pointer.Capture(on); e.Handled = true; } };
        on.PointerMoved += (_, e) => { if (from is { } f) _npShift.Y = Math.Max(0, e.GetPosition(this).Y - f.Y); };
        void Up() { if (from is null) return; from = null; if (_npShift.Y > 110) HideNowPlaying(); else if (_npShift.Y > 0) Anim.To(_npShift, TranslateTransform.YProperty, 0, 220, Anim.EaseOut); }
        on.PointerReleased += (_, e) => { Up(); e.Pointer.Capture(null); };
        on.PointerCaptureLost += (_, e) => { if (e.Source == on) Up(); };
    }

    void HideNowPlaying()
    {
        if (!NowPlayingOpen) return;
        Anim.To(_npShift, TranslateTransform.YProperty, Math.Max(300, Bounds.Height * 0.6), 220, null, () =>
        {
            _npLayer.Visibility = Visibility.Collapsed;
            _npLayer.Children.Clear();
            _picture = null; _talkNow = null; PictureClock();
            _npSlider = null; _npVolume = null; _npPlay = null; _npElapsed = _npRemaining = _npChapter = null; _npSpeed = _npSleep = null; _npChapterList = null;
        });
        Anim.Fade(_npLayer, 0, 220);
        Dispatcher.UIThread.Post(() => _mini.Focus(), DispatcherPriority.Input);
    }

    void BuildNowPlaying()
    {
        double was = _npLayer.Children.OfType<ScrollViewer>().FirstOrDefault() is { } old && _npFor == _player.Episode?.Id ? old.Offset.Y : 0;
        _npFor = _player.Episode?.Id;
        _npLayer.Children.Clear();
        _picture = null; _talkNow = null;
        _npChapterShown = -2;
        var bg = new Border { Background = P.Solid };
        _npLayer.Children.Add(bg);
        var e = _player.Episode;
        var show = e is null ? null : Store.ShowOf(e);

        var page = new StackPanel { Margin = new Thickness(24, 12, 24, 40), MaxWidth = 620 };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var close = IconButton(G.Down, "Close Now Playing", HideNowPlaying, 46);
        close.Margin = new Thickness(0);
        DockPanel.SetDock(close, Dock.Left);
        top.Children.Add(close);
        if (e is not null)
        {
            GlassButton? more = null;
            more = IconButton(G.More, "More", () => EpisodeMenu(e, more!), 46);
            DockPanel.SetDock(more, Dock.Right);
            top.Children.Add(more);
        }
        top.Children.Add(new Border());
        page.Children.Add(top);

        if (e is null)
        {
            var empty = Text(_queue.Count > 0 ? "Nothing playing. Click play to start Up Next." : "Nothing playing. Pick an episode to listen to.", 18, sub: true, wrap: true);
            empty.Margin = new Thickness(0, 80, 0, 0);
            empty.TextAlignment = TextAlignment.Center;
            page.Children.Add(empty);
            if (_queue.Count > 0)
            {
                var start = Pill(G.Play, "Play Up Next", TogglePlay, filled: true);
                start.HorizontalAlignment = HorizontalAlignment.Center;
                start.Margin = new Thickness(0, 18, 0, 0);
                page.Children.Add(start);
            }
            _npLayer.Children.Add(Kit.Scroller(page));
            return;
        }

        double artSize = Math.Clamp(Math.Min(Bounds.Width - 48, Bounds.Height < 640 ? Bounds.Height - 420 : Bounds.Height * 0.42), 110, 380);
        var art = Kit.ArtBox(P, 18, Podcast, 80);
        art.Width = art.Height = artSize;
        art.HorizontalAlignment = HorizontalAlignment.Center;
        page.Children.Add(art);
        art.Cursor = Cursors.Hand;
        DragToClose(art);
        if (_player.Picture.W > 0) ShowPicture(art, page);
        TintFromArt(_player.Picture.W > 0 ? new Border() : art, bg, e.Image ?? show?.ArtworkUrl);

        var title = Text(e.Title, 22, weight: FontWeights.Bold, wrap: true);
        title.TextAlignment = TextAlignment.Center;
        title.Margin = new Thickness(0, 22, 0, 4);
        page.Children.Add(title);
        if (show is not null)
        {
            var s = Text(show.Title, 16, sub: true, weight: FontWeights.SemiBold, wrap: true);
            s.Cursor = Cursors.Hand;
            s.TextAlignment = TextAlignment.Center;
            s.HorizontalAlignment = HorizontalAlignment.Center;
            s.Padding = new Thickness(16, 7, 16, 7); // room for a finger
            Kit.Pressable(s, () => { HideNowPlaying(); OpenShow(show); });
            page.Children.Add(s);
        }
        _npChapter = Text("", 14, sub: true, wrap: true);
        _npChapter.TextAlignment = TextAlignment.Center;
        _npChapter.Margin = new Thickness(0, 6, 0, 0);
        page.Children.Add(_npChapter);

        double dur = Math.Max(1, _player.Duration);
        _npSlider = new GlassSlider(0, dur, Math.Min(_player.Position, dur), 1) { Margin = new Thickness(-14, 16, -14, 0) };
        // The default fill (the accent, on the accent clock) keeps the slider's accent glow (SetFill would turn it off).
        AutomationProperties.SetName(_npSlider, "Position");
        _npSlider.ValueChanged += v => { _npScrubbing = true; if (_npElapsed is not null) _npElapsed.Text = Playback.Clock(v); };
        _npSlider.Committed += v => { _npScrubbing = false; _player.Seek(v); };
        page.Children.Add(_npSlider);
        var times = new DockPanel();
        _npRemaining = Text("", 13, sub: true);
        DockPanel.SetDock(_npRemaining, Dock.Right);
        times.Children.Add(_npRemaining);
        _npElapsed = Text("", 13, sub: true);
        times.Children.Add(_npElapsed);
        page.Children.Add(times);

        // Volume (shared with the mini player's slider).
        var vol = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        vol.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        vol.ColumnDefinitions.Add(new ColumnDefinition());
        vol.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var quiet = Ui.Icon(G.VolumeLow, 16, P.SubText);
        quiet.VerticalAlignment = VerticalAlignment.Center;
        vol.Children.Add(quiet);
        _npVolume = VolumeSlider();
        _npVolume.Margin = new Thickness(0);
        Grid.SetColumn(_npVolume, 1);
        vol.Children.Add(_npVolume);
        var loud = Ui.Icon(G.Volume, 16, P.SubText);
        loud.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(loud, 2);
        vol.Children.Add(loud);

        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        if (_chapters.Count > 1) controls.Children.Add(IconButton(G.Prev, "Previous chapter", () => JumpChapter(-1), 48));
        controls.Children.Add(SkipButton(true));
        _npPlay = IconButton(G.Play, "Play", TogglePlay, 76);
        _npPlay.Margin = new Thickness(22, 0, 22, 0);
        controls.Children.Add(_npPlay);
        controls.Children.Add(SkipButton(false));
        if (_chapters.Count > 1) controls.Children.Add(IconButton(G.Next, "Next chapter", () => JumpChapter(1), 48));
        page.Children.Add(controls);
        page.Children.Add(vol);

        var options = new WrapPanel { ItemsAlignment = WrapPanelItemsAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) };
        _npSpeed = Pill(Speed, Playback.SpeedLabel(_player.Speed), () => SpeedMenu(_npSpeed!));
        _npSpeed.MinWidth = 110;
        _npSpeed.Margin = new Thickness(6);
        AutomationProperties.SetName(_npSpeed, "Playback speed");
        options.Children.Add(_npSpeed);
        _npSleep = Pill(Sleep, "Sleep", () => SleepMenu(_npSleep!));
        _npSleep.MinWidth = 110;
        _npSleep.Margin = new Thickness(6);
        AutomationProperties.SetName(_npSleep, "Sleep timer");
        options.Children.Add(_npSleep);
        var dl = e.File is not null ? Pill(Downloaded, "Downloaded", () => DownloadedMenu(e)) : Store.IsDownloading(e) ? Pill(Download, "Downloading…", () => Store.CancelDownload(e)) : Pill(Download, "Download", () => { Store.Download(e); BuildNowPlaying(); });
        _npDownload = dl;
        dl.MinWidth = 110;
        dl.Margin = new Thickness(6);
        options.Children.Add(dl);
        var mark = Pill(BookmarkGlyph, "Bookmark", AddBookmark);
        mark.MinWidth = 110;
        mark.Margin = new Thickness(6);
        AutomationProperties.SetName(mark, "Bookmark this moment (B)");
        mark.ToolTip = "Bookmark this moment (B)";
        options.Children.Add(mark);
        bool trim = TrimOn(e), boost = BoostOn(e);
        GlassButton? sound = null;
        sound = Pill("sf:waveform", trim && boost ? "Trim and Boost" : trim ? "Trim Silence" : boost ? "Voice Boost" : "Sound", () => SoundMenu(sound!));
        sound.MinWidth = 110;
        sound.Margin = new Thickness(6);
        AutomationProperties.SetName(sound, "Trim silence and voice boost");
        options.Children.Add(sound);
        GlassButton? share = null;
        share = Pill(ShareGlyph, "Share", () => ShowMenu(new List<MenuItemSpec> { new(ShareGlyph, "Share the Episode…", () => Share(e, null, share)), new(ShareGlyph, "Share from " + Playback.Clock(_player.Position) + "…", () => Share(e, _player.Position, share)) }, share));
        share.MinWidth = 110;
        share.Margin = new Thickness(6);
        options.Children.Add(share);
        page.Children.Add(options);

        // Up Next · Chapters · Show Notes
        var panels = new List<string> { "Up Next" };
        if (_chapters.Count > 0) panels.Add("Chapters");
        int marks = Store.Bookmarks.ForEpisode(e.Id).Count;
        panels.Add(marks > 0 ? $"Bookmarks ({marks})" : "Bookmarks");
        panels.Add("Show Notes");
        if (TalkName(e) is not null) panels.Insert(1, "Transcript");
        int at = panels.FindIndex(p => p.StartsWith(_npPanel, StringComparison.Ordinal));
        if (at < 0) at = 0;
        var seg = Kit.Segmented(P, panels, at, i => { _npPanel = panels[i].Split(" (")[0]; BuildNowPlaying(); if (_npPanel == "Transcript" && _npLayer.Children.OfType<ScrollViewer>().FirstOrDefault() is { } sc) Dispatcher.UIThread.Post(() => sc.ScrollToEnd(), DispatcherPriority.Background); });
        seg.Margin = new Thickness(0, 26, 0, 12);
        page.Children.Add(seg);
        var which = panels[at];
        if (which == "Up Next") page.Children.Add(UpNextPanel());
        else if (which == "Chapters") page.Children.Add(ChapterPanel());
        else if (which == "Transcript") page.Children.Add(TranscriptPanel(e, Math.Clamp(Bounds.Height - 240, 260, 520)));
        else if (which.StartsWith("Bookmarks", StringComparison.Ordinal)) page.Children.Add(EpisodeBookmarksPanel(e));
        else page.Children.Add(Notes(e));

        var scroller = Kit.Scroller(page);
        _npLayer.Children.Add(scroller);
        if (was > 0) scroller.Loaded += (_, _) => scroller.ScrollToVerticalOffset(was); // built again after a change: stay where you were
        PictureClock();
        UpdateNowPlayingState();
        UpdateNowPlayingPosition();
    }

    /// <summary>
    /// A volume slider (Now Playing and the mini player): its default accent fill keeps the accent glow. Moving one
    /// moves the other; the sleep timer's fade still scales it.
    /// </summary>
    GlassSlider VolumeSlider()
    {
        var s = new GlassSlider(0, 1, Math.Clamp(Store.Settings.Volume, 0, 1), 0.01);
        AutomationProperties.SetName(s, "Volume");
        s.ToolTip = "Volume";
        s.ValueChanged += v => SetVolume(v, s);
        s.Committed += _ => Store.SaveSettingsSoon();
        return s;
    }

    void SetVolume(double v, GlassSlider? from)
    {
        v = Math.Clamp(v, 0, 1);
        Store.Settings.Volume = v;
        _player.Volume = _sleep.IsOn ? v * _sleep.FadeFactor(DateTimeOffset.Now) : v;
        if (!ReferenceEquals(from, _miniVolume) && _miniVolume is not null) _miniVolume.Value = v;
        if (!ReferenceEquals(from, _npVolume) && _npVolume is not null) _npVolume.Value = v;
    }

    async void TintFromArt(Border art, Border bg, string? url)
    {
        var path = await Store.ArtAsync(url);
        if (path is null) return;
        Kit.SetArt(art, path, 760);
        var img = await Images.LoadAsync(path, 64);
        if (img is null || !ReferenceEquals(bg.Parent, _npLayer)) return;
        var c = Images.MainColor(img);
        var baseColor = P.Solid.Color;
        // A soft wash of the artwork's colour over the page.
        var wash = Color.FromRgb((byte)((c.R + baseColor.R * 2) / 3), (byte)((c.G + baseColor.G * 2) / 3), (byte)((c.B + baseColor.B * 2) / 3));
        bg.Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(wash, 0), new GradientStop(baseColor, 1) } };
    }

    FrameworkElement SkipButton(bool back)
    {
        var name = SkipName(back);
        var b = IconButton(SkipGlyph(back), name, () => Skip(back), 60);
        b.ToolTip = name + (back ? " (⌘←)" : " (⌘→)");
        return b;
    }

    FrameworkElement UpNextPanel()
    {
        var s = new StackPanel();
        if (_queue.Count == 0)
        {
            s.Children.Add(Text("Up Next is empty. Use “Play Next” or “Add to Up Next” on any episode.", 15, sub: true, wrap: true));
            return s;
        }
        var ids = _queue.Items.ToList();
        for (int i = 0; i < ids.Count; i++)
        {
            if (Store.Episode(ids[i]) is not { } e) continue;
            int idx = i;
            var row = new Grid { Background = Brushes.Transparent, MinHeight = 64 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var art = ArtTile(e.Image ?? Store.ShowOf(e)?.ArtworkUrl, 46, 6);
            art.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(art);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var t = Text(e.Title, 15, weight: FontWeights.SemiBold);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            names.Children.Add(t);
            names.Children.Add(Text((Store.ShowOf(e)?.Title ?? "") + " · " + Playback.LengthOrLeft(e.Position, e.Duration), 13, sub: true));
            Grid.SetColumn(names, 1);
            row.Children.Add(names);
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            if (ids.Count > 1) tools.Children.Add(DragRows.Handle(s, row, idx, ids.Count, (from, to) => { _queue.Move(from, to); SaveState(); BuildNowPlaying(); }, P.SubText));
            if (idx > 0) tools.Children.Add(IconButton(G.MoveUp, "Move up", () => { _queue.Move(idx, idx - 1); SaveState(); BuildNowPlaying(); }, 42));
            if (idx < ids.Count - 1) tools.Children.Add(IconButton(G.MoveDown, "Move down", () => { _queue.Move(idx, idx + 1); SaveState(); BuildNowPlaying(); }, 42));
            tools.Children.Add(IconButton(G.Close, "Remove from Up Next", () => { _queue.Remove(e.Id); SaveState(); BuildNowPlaying(); UpdateMini(); }, 42));
            Grid.SetColumn(tools, 2);
            row.Children.Add(tools);
            var sep = Separator(60);
            Grid.SetColumnSpan(sep, 3);
            row.Children.Add(sep);
            AutomationProperties.SetName(row, e.Title);
            Kit.Pressable(row, () => Play(e));
            s.Children.Add(row);
        }
        return s;
    }

    FrameworkElement ChapterPanel()
    {
        _npChapterList = new StackPanel();
        for (int i = 0; i < _chapters.Count; i++)
        {
            var c = _chapters[i];
            var row = new DockPanel { MinHeight = 48, Margin = new Thickness(12, 0, 6, 0) };
            var hold = new Border { Child = row, Background = Brushes.Transparent, CornerRadius = new CornerRadius(12) };
            var time = Text(Playback.Clock(c.Start), 14, sub: true);
            time.Width = 72;
            time.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(time, Dock.Left);
            row.Children.Add(time);
            if (c.Url is { } url)
            {
                var link = IconButton(G.Link, "Open the chapter's link", () => WebLinks.Open(url), 40);
                DockPanel.SetDock(link, Dock.Right);
                row.Children.Add(link);
            }
            var t = Text(c.Title, 15, wrap: true);
            t.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(t);
            AutomationProperties.SetName(hold, c.Title + " at " + Playback.Clock(c.Start));
            Kit.Pressable(hold, () => _player.Seek(c.Start));
            _npChapterList.Children.Add(hold);
        }
        return _npChapterList;
    }

    void JumpChapter(int dir)
    {
        if (_chapters.Count == 0) return;
        int i = Chapters.IndexAt(_chapters, _player.Position);
        // "Previous" within the first few seconds of a chapter goes to the one before; otherwise to its start.
        if (dir < 0 && i >= 0 && _player.Position - _chapters[i].Start > 4) { _player.Seek(_chapters[i].Start); return; }
        int target = Math.Clamp(i + dir, 0, _chapters.Count - 1);
        _player.Seek(_chapters[target].Start);
    }

    void UpdateNowPlayingState()
    {
        if (!NowPlayingOpen && _npPlay is null) return;
        if (_npPlay is not null)
        {
            bool playing = _player.IsPlaying;
            _npPlay.GlyphText = playing ? G.Pause : G.Play;
            AutomationProperties.SetName(_npPlay, playing ? "Pause" : "Play");
        }
        if (_npSpeed?.Child is StackPanel sp && sp.Children.OfType<TextBlock>().LastOrDefault() is { } speedText) speedText.Text = Playback.SpeedLabel(_player.Speed);
        if (_npSleep?.Child is StackPanel sl && sl.Children.OfType<TextBlock>().LastOrDefault() is { } sleepText)
            sleepText.Text = _sleep.IsOn ? (_sleep.EndOfEpisode ? "End of episode" : _sleep.Left(DateTimeOffset.Now) is { } l ? $"{(int)l.TotalMinutes}:{l.Seconds:00}" : "Sleep") : "Sleep";
    }

    void UpdateNowPlayingPosition()
    {
        if (_npSlider is null || !NowPlayingOpen) return;
        double pos = _player.Position, dur = _player.Duration;
        if (!_npScrubbing)
        {
            if (dur > 0) _npSlider.Value = Math.Min(pos, dur);
            if (_npElapsed is not null) _npElapsed.Text = Playback.Clock(pos);
        }
        if (_npRemaining is not null) _npRemaining.Text = dur > 0 ? "-" + Playback.Clock(Playback.Remaining(pos, dur, _player.Speed)) + (Math.Abs(_player.Speed - 1) > 0.01 ? " at " + Playback.SpeedLabel(_player.Speed) : "") : "";
        int ci = Chapters.IndexAt(_chapters, pos);
        if (ci != _npChapterShown)
        {
            _npChapterShown = ci;
            if (_npChapter is not null) _npChapter.Text = ci >= 0 ? $"Chapter {ci + 1} of {_chapters.Count}: {_chapters[ci].Title}" : "";
            if (_npChapterList is not null)
                for (int i = 0; i < _npChapterList.Children.Count; i++)
                    if (_npChapterList.Children[i] is Border row) row.Background = i == ci ? Skin.AccentSoft : Brushes.Transparent;
        }
        if (_sleep.IsOn) UpdateNowPlayingState();
    }

    void SetSpeed(double s)
    {
        s = Playback.ClampSpeed(s);
        _player.Speed = s;
        if (_player.Episode is { } e && Store.ShowOf(e) is { Speed: not null } show) { show.Speed = s; Store.MarkDirty(show.Id); }
        else Store.Settings.DefaultSpeed = s;
        Store.SaveSettingsSoon();
        Toast("Speed " + Playback.SpeedLabel(s));
        UpdateNowPlayingState();
        UpdateNowPlayingPosition();
    }

    void SpeedMenu(FrameworkElement anchor)
    {
        var items = Playback.Speeds.Select(s => new MenuItemSpec(Math.Abs(s - _player.Speed) < 0.01 ? Check : "", Playback.SpeedLabel(s), () => SetSpeed(s))).ToList();
        if (_player.Episode is { } e && Store.ShowOf(e) is { } show)
        {
            items.Add(new MenuItemSpec("", "-", null));
            items.Add(show.Speed is null
                ? new MenuItemSpec(Speed, "Keep This Speed for " + show.Title, () => { show.Speed = _player.Speed; Store.MarkDirty(show.Id); Toast(show.Title + " plays at " + Playback.SpeedLabel(_player.Speed)); })
                : new MenuItemSpec(Speed, "Use the Default Speed for This Show", () => { show.Speed = null; Store.MarkDirty(show.Id); SetSpeed(Store.Settings.DefaultSpeed); }));
        }
        ShowMenu(items, anchor, "Playback speed");
    }

    void SleepMenu(FrameworkElement anchor)
    {
        var items = new List<MenuItemSpec>();
        if (_sleep.IsOn) items.Add(new MenuItemSpec(G.Close, "Turn Off Sleep Timer", () => { _sleep.Cancel(); _player.Volume = Store.Settings.Volume; UpdateNowPlayingState(); Toast("Sleep timer off"); }));
        foreach (var m in SleepTimer.Choices)
            items.Add(new MenuItemSpec(Sleep, m == 0 ? "End of Episode" : m == 60 ? "1 hour" : $"{m} minutes", () =>
            {
                _sleep.Start(m, DateTimeOffset.Now);
                UpdateNowPlayingState();
                Toast(m == 0 ? "Stops at the end of this episode" : $"Stops in {m} minutes");
            }));
        ShowMenu(items, anchor, _sleep.IsOn ? _sleep.Label(DateTimeOffset.Now) : "Sleep timer");
    }
}
