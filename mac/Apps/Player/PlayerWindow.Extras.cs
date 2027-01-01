using System.Globalization;
using Arctolite.Core.Settings;
using Arctolite.Services;
using LibVLCSharp.Shared;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player: the engine options, resume ("Resume from 12:34 · Start over"), the floating cards (resume,
/// Skip intro, Up next), the More menu and what happens on every new file.
/// </summary>
public sealed partial class PlayerWindow
{
    bool _ownVlc, _closed, _rebuilding;
    IReadOnlyList<string> _engineArgs = Array.Empty<string>();
    int _rotation;                 // 0, 90, 180 or 270 (turns the picture for phone videos filmed sideways)
    bool _flipX, _flipY;           // left and right, top and bottom swapped, as it's seen on screen (after turning)
    double _shownW, _shownH;       // the picture's size on screen (after turning)
    long _spuDelayMs, _audioDelayMs;
    bool _upNextCancelled;

    // ───────── engine and media options ─────────

    /// <summary>
    /// Options VLC only reads when its engine starts: the subtitle look (size, colour, box, position).
    /// Empty = the shared default engine.
    /// </summary>
    List<string> EngineArgs()
    {
        var a = new List<string>();
        if (_s.SubtitleSize != 100) a.Add("--sub-text-scale=" + _s.SubtitleSize);
        var c = Skin.Parse(_s.SubtitleColor, Colors.White);
        if (c.R != 255 || c.G != 255 || c.B != 255) a.Add("--freetype-color=" + ((c.R << 16) | (c.G << 8) | c.B).ToString(CultureInfo.InvariantCulture));
        if (c.A != 255) a.Add("--freetype-opacity=" + c.A);
        if (_s.SubtitleBackground > 0)
        {
            a.Add("--freetype-background-color=0");
            a.Add("--freetype-background-opacity=" + (int)Math.Round(_s.SubtitleBackground * 2.55));
        }
        if (_s.SubtitleMargin > 0) a.Add("--sub-margin=" + _s.SubtitleMargin);
        if (_s.SubtitleOutline != 4) a.Add("--freetype-outline-thickness=" + _s.SubtitleOutline.ToString(CultureInfo.InvariantCulture));
        if (PlayerMore.Value.SubtitleFont.Length > 0) a.Add("--freetype-font=" + PlayerMore.Value.SubtitleFont);
        if (PlayerMore.Value.SubtitleBold) a.Add("--freetype-bold");
        return a;
    }

    /// <summary>Options read when each file opens: hardware decoding and the text encoding of subtitle files.</summary>
    IEnumerable<string> MediaOptions()
    {
        if (!_s.HardwareDecoding) yield return ":codec=avcodec,any"; // (VideoToolbox is a decoder of its own)
        if (SubtitleEncodingOption() is { } enc) yield return ":subsdec-encoding=" + enc;
    }

    /// <summary>
    /// Subtitle files that aren't Unicode: the encoding picked in settings, or a guess from the Mac's language
    /// (VLC on its own guesses Western European). VLC still recognises UTF-8 files first either way.
    /// </summary>
    string? SubtitleEncodingOption()
    {
        if (_s.SubtitleEncoding.Length > 0) return _s.SubtitleEncoding;
        try
        {
            int cp = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
            return cp switch
            {
                1252 or 65001 or 0 => null,
                932 => "Shift_JIS", 936 => "GB18030", 949 => "EUC-KR", 950 => "Big5", 874 => "CP874",
                _ => "CP" + cp.ToString(CultureInfo.InvariantCulture),
            };
        }
        catch { return null; }
    }

    /// <summary>
    /// Starts a new engine when its options changed (subtitle look) and carries on playing the same file at the same
    /// spot, paused or playing, with the same subtitles and picture size. <paramref name="force"/>: a fresh player
    /// even with the same engine (deinterlacing back to automatic can only be done that way).
    /// </summary>
    async Task RebuildEngine(bool force = false)
    {
        if (_rebuilding || _vlc is null || _closed) return;
        if (_cast?.Chromecast is not null) await EndCast(resumeHere: false); // the Chromecast belongs to the old engine
        var args = EngineArgs();
        bool sameEngine = args.SequenceEqual(_engineArgs);
        if (sameEngine && !force) return;
        _rebuilding = true;
        try
        {
            LibVLC next;
            if (sameEngine) next = _vlc;
            else
            {
                try { next = args.Count == 0 ? await PlayerEngine.GetAsync() : await PlayerEngine.CreateAsync(args); }
                catch (Exception ex) { Log.Warn("Player engine: " + ex.Message); Flash("Couldn't apply that"); return; }
                if (_closed) { if (args.Count > 0) PlayerEngine.Dispose(next); return; }
            }
            bool had = _mp is not null && _list.Count > 0 && _media is not null && _mp.State is not (VLCState.Ended or VLCState.Stopped or VLCState.Error or VLCState.NothingSpecial);
            long at = _mp is null ? 0 : Math.Max(1, _mp.Time);
            bool paused = _mp is not null && !_mp.IsPlaying;
            float rate = _mp?.Rate ?? 1;
            RememberPosition();
            var oldMp = _mp; var oldPv = _pv; var oldPvScreen = _pvScreen; var oldMedia = _media; var oldPvMedia = _pvMedia;
            var oldEngine = _ownVlc && !sameEngine ? _vlc : null;
            _mp = null; _pv = null; _pvScreen = null; _media = null; _pvMedia = null; _pvReady = false;
            Vlc(() =>
            {
                try { oldMp?.Stop(); oldPv?.Stop(); } catch { }
                try { oldMp?.Dispose(); oldPv?.Dispose(); oldMedia?.Dispose(); oldPvMedia?.Dispose(); } catch { }
                oldPvScreen?.Dispose();
                try { PlayerEngine.Dispose(oldEngine); } catch { }
            });
            _vlc = next;
            _ownVlc = args.Count > 0;
            _engineArgs = args;
            CreatePlayers();
            if (had) ReopenHere(at, paused, rate);
        }
        finally { _rebuilding = false; }
    }

    /// <summary>Opens the current file again and goes back to the same spot (no "resumed" message).</summary>
    void ReopenHere(long at, bool paused, float rate = 1)
    {
        var aspect = _aspectMode;
        double zoom = _zoom;
        _pendingSubs.AddRange(_runtimeSubs); _pendingSounds.AddRange(_runtimeSounds);
        Load(show: false);
        _aspectMode = aspect; _zoom = zoom;
        UpdateAspectButton();
        LayoutVideo();
        _resumeAt = 0;
        _reopenAt = at;
        _pauseOnPlay = paused;
        if (Math.Abs(rate - 1) > 0.01) _rateOnPlay = rate;
    }

    float _rateOnPlay;

    // ───────── every file ─────────

    /// <summary>A different file: its own delays, chapters, intro and Up next state.</summary>
    void NewFileState()
    {
        _spuDelayMs = 0;
        _audioDelayMs = 0;
        _upNextCancelled = false;
        _chapters = Array.Empty<LibVLCSharp.Shared.Structures.ChapterDescription>();
        _seek.SetTicks(Array.Empty<double>());
        _chaptersBtn.Visibility = Visibility.Collapsed;
        _introFromChapters = null;
        HideUpNext();
        HideResumePill();
        _skipIntroBtn.Visibility = Visibility.Collapsed;
        _ab.Clear();
        UpdateAB();
    }

    /// <summary>Once a file plays: delays (VLC forgets them per file), speed after a reopen, chapters.</summary>
    void OnPlayingExtras()
    {
        long spu = _spuDelayMs, audio = _audioDelayMs;
        Vlc(() =>
        {
            if (_mp is null) return;
            if (spu != 0) _mp.SetSpuDelay(spu * 1000);
            if (audio != 0) _mp.SetAudioDelay((audio + PlayerEngine.Ahead) * 1000);
        });
        ReadTags();
        if (_rateOnPlay > 0) { float r = _rateOnPlay; _rateOnPlay = 0; SetRate(r); }
        ReadChapters();
    }

    void ShutdownExtras()
    {
        _upNextTimer.Stop();
        _resumeTimer.Stop();
    }

    static string FmtDelay(long ms) =>
        ms == 0 ? "0 ms" : (ms > 0 ? "+" : "−") + (Math.Abs(ms) >= 1000 ? (Math.Abs(ms) / 1000.0).ToString("0.00", CultureInfo.CurrentCulture) + " s" : Math.Abs(ms) + " ms");

    // ───────── floating cards: resume, Skip intro, Up next ─────────

    readonly Grid _cards = new();
    readonly StackPanel _rightCards = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 24, 130) };
    Border _resumePill = null!;
    TextBlock _resumeText = null!;
    GlassButton _resumeGo = null!, _resumeStartOver = null!;
    GlassButton _skipIntroBtn = null!;
    Border _upNextCard = null!;
    TextBlock _upNextTitle = null!, _upNextWhen = null!;
    readonly DispatcherTimer _resumeTimer = new();
    readonly DispatcherTimer _upNextTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    long _resumeOffered;

    static Border GlassCard(UIElement child, double radius = 24) => new()
    {
        Child = child, Padding = new Thickness(18, 10, 10, 10), CornerRadius = new CornerRadius(radius),
        Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x16, 0x18, 0x1E)), BorderBrush = Rim, BorderThickness = new Thickness(1),
        BoxShadow = Ui.Shadow(18, 2, 0x70),
    };

    void BuildFloatingCards()
    {
        // Resume pill, bottom centre.
        _resumeText = Ui.Text("", 16, Brushes.White, FontWeights.SemiBold);
        _resumeText.VerticalAlignment = VerticalAlignment.Center;
        _resumeText.Margin = new Thickness(4, 0, 14, 0);
        _resumeGo = new GlassButton(Glyph.Play, "Resume", accent: true) { MinHeight = 36 };
        _resumeGo.Click += () => { long at = _resumeOffered; HideResumePill(); Vlc(() => { if (_mp is not null && _mp.Length > at) _mp.Time = at; }); Flash("Resumed at " + Fmt(at)); };
        _resumeStartOver = new GlassButton(Glyph.Refresh, "Start over") { MinHeight = 36, Margin = new Thickness(8, 0, 0, 0) };
        _resumeStartOver.Click += () => { bool jumped = _resumeGo.Visibility != Visibility.Visible; HideResumePill(); if (jumped) SeekTo(0); };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_resumeText);
        row.Children.Add(_resumeGo);
        row.Children.Add(_resumeStartOver);
        _resumePill = GlassCard(row, 30);
        _resumePill.HorizontalAlignment = HorizontalAlignment.Center;
        _resumePill.VerticalAlignment = VerticalAlignment.Bottom;
        _resumePill.Margin = new Thickness(0, 0, 0, 130);
        _resumePill.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_resumePill, AutomationLiveSetting.Polite);
        _resumeTimer.Tick += (_, _) => HideResumePill();

        // Skip intro.
        _skipIntroBtn = new GlassButton("\uE893", "Skip intro") { MinHeight = 38, Padding = new Thickness(22, 0, 24, 0), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        _skipIntroBtn.Click += SkipIntro;

        // Up next.
        _upNextTitle = Ui.Text("", 16, Brushes.White, FontWeights.SemiBold);
        _upNextTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        _upNextTitle.MaxWidth = 320;
        _upNextWhen = Ui.Text("Up next", 13, new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)));
        var texts = new StackPanel { Margin = new Thickness(4, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(_upNextWhen);
        texts.Children.Add(_upNextTitle);
        var now = new GlassButton(Glyph.Play, "Play now", accent: true) { MinHeight = 36 };
        now.Click += () => { HideUpNext(); Step(1); };
        var cancel = new GlassButton(Glyph.Close, "Cancel") { MinHeight = 36, Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += () => { _upNextCancelled = true; HideUpNext(); Flash("Stops at the end"); };
        var upRow = new StackPanel { Orientation = Orientation.Horizontal };
        upRow.Children.Add(texts);
        upRow.Children.Add(now);
        upRow.Children.Add(cancel);
        _upNextCard = GlassCard(upRow);
        _upNextCard.Visibility = Visibility.Collapsed;
        _upNextCard.Margin = new Thickness(0, 10, 0, 0);
        AutomationProperties.SetLiveSetting(_upNextCard, AutomationLiveSetting.Polite);

        _rightCards.Children.Add(_skipIntroBtn);
        _rightCards.Children.Add(_upNextCard);
        _cards.Children.Add(_resumePill);
        _cards.Children.Add(_rightCards);
        _root.Children.Add(_cards);
    }

    /// <summary>Called four times a second while something plays.</summary>
    void PollExtras(long t, long len)
    {
        bool pip = _mode == "pip";
        _cards.Visibility = pip || HomeShown ? Visibility.Collapsed : Visibility.Visible;
        // Above the control bar while it shows; lower when it's hidden.
        double bottom = _controlsShown && _bottom.IsVisible ? _bottom.ActualHeight + 30 : 24;
        _rightCards.Margin = new Thickness(0, 0, 24, bottom);
        _resumePill.Margin = new Thickness(0, 0, 0, bottom);
        UpdateSkipIntro(t);
        UpdateUpNext(t, len);
    }

    // ───────── resume ─────────

    string? _resumeKeyPath, _resumeKey;

    /// <summary>Path + size + date: a file replaced by another of the same name starts from the beginning.</summary>
    string ResumeKey(string path)
    {
        if (string.Equals(path, _resumeKeyPath, StringComparison.OrdinalIgnoreCase) && _resumeKey is not null) return _resumeKey;
        string key;
        try
        {
            var fi = new FileInfo(path);
            key = path.ToLowerInvariant() + "|" + fi.Length.ToString(CultureInfo.InvariantCulture) + "|" + fi.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
        }
        catch { key = path.ToLowerInvariant(); }
        _resumeKeyPath = path;
        _resumeKey = key;
        return key;
    }

    long LookUpResume(string path)
    {
        if (_s.ResumeMode == PlayerResume.Never) return 0;
        if (_s.Positions.TryGetValue(ResumeKey(path), out var p) && p is not null) return p.Ms;
        return _s.Positions.TryGetValue(path, out var old) && old is not null ? old.Ms : 0; // saved by an older version
    }

    /// <summary>Always: jump there and offer "Start over" for 5 seconds. Ask: keep playing from the start and offer "Resume".</summary>
    void OfferResume(long at)
    {
        long len = _mp?.Length ?? 0;
        if (at < 10_000 || (len > 0 && at >= len * 0.95)) return;
        _resumeOffered = at;
        if (_s.ResumeMode == PlayerResume.Always)
        {
            Vlc(() => { if (_mp is not null && _mp.Length > at + 5000) _mp.Time = at; });
            ShowResumePill("Resumed at " + Fmt(at), ask: false, TimeSpan.FromSeconds(5));
        }
        else ShowResumePill("Resume from " + Fmt(at) + "?", ask: true, TimeSpan.FromSeconds(10));
    }

    void ShowResumePill(string text, bool ask, TimeSpan for_)
    {
        _resumeText.Text = text;
        _resumeGo.Text = "Resume";
        _resumeGo.Visibility = ask ? Visibility.Visible : Visibility.Collapsed;
        _resumeStartOver.Margin = new Thickness(ask ? 8 : 0, 0, 0, 0);
        AutomationProperties.SetName(_resumePill, text);
        _resumePill.Visibility = Visibility.Visible;
        Anim.Set(_resumePill, OpacityProperty, 0);
        Anim.Fade(_resumePill, 1, 180);
        Ui.Announce(_resumePill, text);
        _resumeTimer.Stop();
        _resumeTimer.Interval = for_;
        _resumeTimer.Start();
    }

    void HideResumePill()
    {
        _resumeTimer.Stop();
        if (_resumePill is null || _resumePill.Visibility != Visibility.Visible) return;
        Anim.Fade(_resumePill, 0, 200, () => { if (!_resumeTimer.IsEnabled) _resumePill.Visibility = Visibility.Collapsed; });
    }

    // ───────── Up next ─────────

    /// <summary>What plays after this one: your queue first, then the folder (or playlist).</summary>
    string? NextUp()
    {
        if (_upNext.Count > 0) return _upNext[0];
        if (_episodeMode)
        {
            if (_nextEpisode is { } ne) return ne;
            if (_s.Loop == PlayerLoop.One) return null; // the last episode found: it repeats, as asked
        }
        if (_index < _list.Count - 1) return _list[_index + 1];
        if (_s.Loop == PlayerLoop.Folder && _list.Count > 1) return _list[0];
        return null;
    }

    void UpdateUpNext(long t, long len)
    {
        bool show = _s.UpNextCard && !_isAudio && _mp is not null && _mp.IsPlaying && (_s.Loop != PlayerLoop.One || _episodeMode) && !_upNextCancelled
                    && len > 30_000 && len - t <= 10_000 && len - t > 300 && _mode != "pip" && !Sheets.IsOpen;
        string? next = show ? NextUp() : null;
        if (next is null)
        {
            if (_upNextCard.Visibility == Visibility.Visible) HideUpNext();
            return;
        }
        int secs = (int)Math.Ceiling((len - t) / 1000.0);
        bool episode = _episodeMode && _upNext.Count == 0 && string.Equals(next, _nextEpisode, StringComparison.OrdinalIgnoreCase);
        _upNextWhen.Text = episode ? $"Next episode in {secs} s" : $"Up next in {secs} s";
        _upNextTitle.Text = episode ? DisplayName(next) : Links.Name(next);
        if (_upNextCard.Visibility != Visibility.Visible)
        {
            _upNextCard.Visibility = Visibility.Visible;
            Anim.Set(_upNextCard, OpacityProperty, 0);
            Anim.Fade(_upNextCard, 1, 200);
            AutomationProperties.SetName(_upNextCard, "Up next: " + _upNextTitle.Text);
        }
    }

    void HideUpNext()
    {
        if (_upNextCard is null || _upNextCard.Visibility != Visibility.Visible) return;
        _upNextCard.Visibility = Visibility.Collapsed;
    }

    // ───────── More menu ─────────

    void ShowMoreMenu()
    {
        var items = new List<(string, string, Action)>();
        // What a narrow window has no room for.
        if (_tighter) { items.Add(("\uE892", "Previous", () => Step(-1))); items.Add(("\uE893", "Next", () => Step(1))); items.Add(("sf:gauge.with.dots.needle.67percent", "Speed…", ShowSpeedMenu)); items.Add(("\uE90F", "Video tools…", ShowToolsMenu)); }
        if (_tight) { items.Add(("sf:waveform", "Audio track…", ShowAudioMenu)); items.Add(("sf:aspectratio", "Picture size…", ShowAspectMenu)); items.Add(("sf:tv.badge.wifi", "Cast to a TV…", () => _ = ShowCastSheet())); items.Add(("", "-", () => { })); }
        if (_chapters.Length > 0) items.Add(("sf:list.bullet.rectangle", $"Chapters ({_chapters.Length})…", ShowChaptersMenu));
        items.Add(("\uE8FD", "Playlist and Up next…", () => _ = ShowPlaylist()));
        items.Add(("\uE7F0", $"Subtitles… ({FmtDelay(_spuDelayMs)})", () => _ = ShowSubtitleSheet()));
        items.Add(("\uE8D6", $"Sound and equalizer… ({FmtDelay(_audioDelayMs)})", () => _ = ShowSoundSheet()));
        items.Add(("\uE790", "Picture adjustments…", () => _ = ShowPictureSheet()));
        items.Add(("sf:crop", "Crop…", ShowCropMenu)); items.Add(("sf:text.viewfinder", "Text in the picture…", () => _ = ShowPictureText())); items.Add(("sf:captions.bubble", "Second subtitles…", ShowSecondMenu));
        items.Add(("\uE7AD", TurnedNow == 0 ? "Rotate 90°" : $"Rotate 90° (now {TurnedNow}°)", RotatePicture)); items.Add((_flipX ? Glyph.Check : "sf:arrow.left.and.right.righttriangle.left.righttriangle.right", "Flip left and right", () => FlipPicture(false))); items.Add((_flipY ? Glyph.Check : "sf:arrow.up.and.down.righttriangle.up.righttriangle.down", "Flip upside down", () => FlipPicture(true)));
        if (_mp is not null && _mp.Length > 0 && _list.Count > 0)
        {
            long t = Math.Max(0, _mp.Time);
            items.Add(("sf:arrow.right.to.line", $"Intro starts here ({Fmt(t)})", () => MarkIntro(start: true)));
            items.Add(("sf:arrow.left.to.line", $"Intro ends here ({Fmt(t)})", () => MarkIntro(start: false)));
            if (FolderIntro() is { } r) items.Add((Glyph.Delete, $"Forget intro {Fmt(r.StartMs)}–{Fmt(r.EndMs)}", ForgetIntro));
        }
        items.Add(("sf:clock.arrow.trianglehead.counterclockwise.rotate.90", "Jump to a time…", () => _ = JumpToTime())); items.Add((Glyph.Info, "Information…", () => _ = ShowInfo())); items.Add(("sf:pin", _onTop ? "Don't keep on top" : "Keep on top", ToggleOnTop));
        items.Add(("sf:link", "Open a link…", () => _ = OpenLinkSheet())); items.Add(("\uE81C", "History…", () => _ = ShowHistory())); items.Add(("sf:keyboard", "Keyboard shortcuts…", () => _ = ShowKeys())); if (_list.Count > 0 && !IsLink) items.Add((Glyph.Delete, "Move to the Trash…", () => _ = TrashNow()));
        ShowMenu(_moreBtn, "More", items);
    }
}
