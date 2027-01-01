using Arctolite.Services;

namespace Arctolite.UI.Player;

/// <summary>
/// Two subtitles at once: VLC draws one, this draws the other over the video, at the top or right above the first. It wakes
/// only when a line comes or goes, never while paused.
/// </summary>
public sealed partial class PlayerWindow
{
    string _secondFace = "";
    readonly TextBlock _secondText = new() { Foreground = Brushes.White, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false };
    readonly Border _secondBox = new() { Background = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 4), IsHitTestVisible = false, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center };
    readonly DispatcherTimer _secondTimer = new(); List<Cue> _second = []; string _secondKey = "", _secondFor = ""; List<WordTrack> _secondTracks = [];
    internal string SecondShown => _secondBox.IsVisible ? _secondText.Text ?? "" : ""; internal bool SecondWaits => _secondTimer.IsEnabled;
    internal static string LanguageName(string code) => Language(code);

    void BuildSecond() { _secondText.FontFamily = Skin.UiFont; _secondText.FontWeight = FontWeights.SemiBold; _secondBox.Child = _secondText; _secondTimer.Tick += (_, _) => { _secondTimer.Stop(); ShowSecond(); }; }
    /// <summary>Another file: its own second subtitles.</summary>
    void NewSecond(string path)
    {
        _second = []; _secondKey = ""; _secondTracks = []; _secondFor = path; ShowSecond(); if (_isAudio || Links.Is(path)) return;
        _ = Task.Run(() => SubtitleText.Inside(path).Concat(Beside(path)).ToList()).ContinueWith(t => { if (!_closed && _secondFor == path && t.IsCompletedSuccessfully) _secondTracks = t.Result; }, TaskScheduler.FromCurrentSynchronizationContext());
        static List<WordTrack> Beside(string path)
        {
            try { var name = Path.GetFileNameWithoutExtension(path); return Directory.EnumerateFiles(Path.GetDirectoryName(path)!).Where(f => SubtitleText.Files.Contains(Path.GetExtension(f).ToLowerInvariant()) && Path.GetFileName(f).StartsWith(name, StringComparison.OrdinalIgnoreCase)).Order(NaturalOrder).Select(FromFile).ToList(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        }
    }
    static WordTrack FromFile(string f) => new(Path.GetFileName(f), () => SubtitleText.Read(f)) { Key = f };

    void ShowSecondMenu()
    {
        var items = new List<(string, string, Action)> { (_secondKey.Length == 0 ? Glyph.Check : "", "Off", () => _ = UseSecond(null)) }; var all = _secondTracks.Concat(_runtimeSubs.Where(f => _secondTracks.All(t => t.Key != f) && SubtitleText.Files.Contains(Path.GetExtension(f).ToLowerInvariant())).Select(FromFile)).ToList();
        foreach (var t in all) items.Add((t.Key == _secondKey ? Glyph.Check : "", t.Name, () => _ = UseSecond(t)));
        items.Add(("\uE8E5", "Load a subtitle file…", async () => { var f = await Pick.Files(this, "Choose the second subtitles", "Subtitles", many: false, ".srt", ".vtt", ".ass", ".ssa"); if (f.Count > 0) { var t = FromFile(f[0]); _secondTracks.Add(t); await UseSecond(t); } }));
        items.Add(("", "-", () => { })); var more = PlayerMore.Value; items.Add((more.SecondBelow ? "" : Glyph.Check, "At the top", () => Place(false))); items.Add((more.SecondBelow ? Glyph.Check : "", "Above the first subtitles", () => Place(true)));
        items.Add((Glyph.Add, "Larger", () => Size(0.15))); items.Add(("\uE738", "Smaller", () => Size(-0.15))); ShowMenu(_cc.IsVisible ? _cc : _moreBtn, "Second subtitles", items);
        void Place(bool below) { more.SecondBelow = below; PlayerMore.Save(); PlaceSecond(); } void Size(double by) { more.SecondSize = Math.Clamp(Math.Round(more.SecondSize + by, 2), 0.55, 2.2); PlayerMore.Save(); PlaceSecond(); Flash($"Second subtitles {more.SecondSize * 100:0}%"); }
    }

    async Task UseSecond(WordTrack? t)
    {
        if (t is null) { _second = []; _secondKey = ""; ShowSecond(); Flash("Second subtitles off"); return; } var path = _secondFor; Flash("Reading subtitles…");
        try { var cues = await Task.Run(t.Read); if (_closed || path != _secondFor) return; if (cues.Count == 0) { Flash("There are no lines in those subtitles"); return; } _second = cues; _secondKey = t.Key; ShowSecond(); Flash("Second subtitles: " + t.Name); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or ArgumentException) { Log.Info("Second subtitles: " + e.GetType().Name); if (!_closed) Flash("Those subtitles couldn't be read"); }
    }

    /// <summary>The line for this moment, and a wake-up for the next change.</summary>
    void ShowSecond()
    {
        _secondTimer.Stop(); if (_second.Count == 0 || _mp is not { } mp || HomeShown || _isAudio) { _secondBox.IsVisible = false; return; } long now = SmoothTime() - _spuDelayMs, next = long.MaxValue; List<string>? lines = null;
        foreach (var c in _second) { if (c.From > now) { next = Math.Min(next, c.From); break; } if (c.To > now) { (lines ??= []).Add(c.Text); next = Math.Min(next, c.To); } }
        var text = lines is null ? "" : string.Join('\n', lines); if (_secondText.Text != text) _secondText.Text = text; _secondBox.IsVisible = text.Length > 0; if (text.Length > 0) PlaceSecond();
        if (mp.IsPlaying && next != long.MaxValue) { _secondTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp((next - now) / Math.Max(0.1, mp.Rate) + 8, 15, 60_000)); _secondTimer.Start(); }
    }
    // VLC says where it is only about four times a second: counted on in between.
    long _timeSaid = -1, _timeAt, _timeLast;
    long SmoothTime() { long t = Counted(); if (_mp?.IsPlaying != true && _timeLast > t && _timeLast - t < 450) return _timeLast; /* (paused: what VLC says is a little old) */ return _timeLast = t; }
    long Counted() { if (_mp is not { } mp) return 0; long t = Math.Max(0, mp.Time), now = Environment.TickCount64; if (t != _timeSaid) { _timeSaid = t; _timeAt = now; return t; } return mp.IsPlaying ? t + Math.Min(400, (long)((now - _timeAt) * mp.Rate)) : t; }
    void PlaceSecond()
    {
        var p = _subArea; double size = Math.Clamp(p.Height * 0.045, 11, 54) * PlayerMore.Value.SecondSize; _secondText.FontSize = size; var face = PlayerMore.Value.SubtitleFont is { Length: > 0 } own ? own : ""; if (face != _secondFace) { _secondFace = face; _secondText.FontFamily = face.Length > 0 ? new FontFamily(face) : Skin.UiFont; } _secondBox.MaxWidth = Math.Max(160, p.Width * 0.92); bool below = PlayerMore.Value.SecondBelow; double bar = _controlsShown && _bottom.IsVisible ? _bottom.ActualHeight + 24 : 0, H = _host.ActualHeight;
        _secondBox.VerticalAlignment = below ? VerticalAlignment.Bottom : VerticalAlignment.Top; _secondBox.Margin = below ? new Thickness(8, 0, 8, Math.Max(bar, H - p.Bottom) + p.Height * 0.17) : new Thickness(8, Math.Max(_controlsShown && _top.IsVisible ? 62 : 8, p.Y + p.Height * 0.03), 8, 0);
    }

    /// <summary>V: the next subtitles, then off.</summary>
    void NextSubtitles()
    {
        if (_mp is null || _isAudio) return; var all = _mp.SpuDescription.Select(t => (t.Id, t.Name)).Where(t => t.Id != -1).ToList(); if (all.Count == 0) { Flash("No subtitles in this video"); return; }
        int at = all.FindIndex(t => t.Id == _mp.Spu); if (at == all.Count - 1) { _mp.SetSpu(-1); Flash("Subtitles off"); } else { _mp.SetSpu(all[at + 1].Id); Flash("Subtitles: " + all[at + 1].Name); }
    }
}
