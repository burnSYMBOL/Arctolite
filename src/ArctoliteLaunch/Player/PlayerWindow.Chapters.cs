using System.Text.RegularExpressions;
using System.Windows;
using Arctolite.Core.Settings;
using Arctolite.Services;
using LibVLCSharp.Shared.Structures;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player: chapters (marks on the seek bar, a Chapters list, previous / next chapter) and Skip intro.
/// An intro comes from a chapter called Intro / Opening / OP, or from a start and end you mark once in a folder
/// (one season of a series): the same range is then offered for every video in that folder.
/// </summary>
public sealed partial class PlayerWindow
{
    ChapterDescription[] _chapters = Array.Empty<ChapterDescription>();
    (long start, long end)? _introFromChapters;
    long? _pendingIntroStart;
    string? _pendingIntroFolder;

    [GeneratedRegex(@"^\s*(intro(duction)?|opening( credits| theme| song)?|op|title sequence|cold open)\s*\d*\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex IntroName();

    /// <summary>Asks VLC for the chapters (off the UI thread), then marks them on the seek bar.</summary>
    void ReadChapters()
    {
        var mp = _mp;
        if (mp is null) return;
        Vlc(() =>
        {
            ChapterDescription[] list;
            long len;
            try { list = mp.FullChapterDescriptions(-1) ?? Array.Empty<ChapterDescription>(); len = mp.Length; }
            catch { return; }
            Dispatcher.BeginInvoke(() => { if (ReferenceEquals(mp, _mp)) ApplyChapters(list, len); });
        });
    }

    void ApplyChapters(ChapterDescription[] list, long len)
    {
        _chapters = list.OrderBy(c => c.TimeOffset).ToArray();
        bool useful = _chapters.Length >= 2;
        _chaptersBtn.Visibility = useful ? Visibility.Visible : Visibility.Collapsed;
        _seek.SetTicks(useful && len > 0 ? _chapters.Select(c => c.TimeOffset / (double)len).ToArray() : Array.Empty<double>());
        _introFromChapters = null;
        foreach (var c in _chapters)
        {
            if (string.IsNullOrWhiteSpace(c.Name) || !IntroName().IsMatch(c.Name)) continue;
            long dur = c.Duration > 0 ? c.Duration : NextChapterStart(c.TimeOffset, len) - c.TimeOffset;
            if (dur is >= 5_000 and <= 5 * 60_000) { _introFromChapters = (c.TimeOffset, c.TimeOffset + dur); break; }
        }
    }

    long NextChapterStart(long after, long len)
    {
        foreach (var c in _chapters) if (c.TimeOffset > after) return c.TimeOffset;
        return len;
    }

    static string ChapterName(ChapterDescription c, int i) => string.IsNullOrWhiteSpace(c.Name) ? $"Chapter {i + 1}" : c.Name.Trim();

    int CurrentChapter(long t)
    {
        int cur = 0;
        for (int i = 0; i < _chapters.Length; i++) if (_chapters[i].TimeOffset <= t + 250) cur = i;
        return cur;
    }

    void ShowChaptersMenu()
    {
        if (_mp is null || _chapters.Length == 0) { Flash("No chapters in this video"); return; }
        long t = Math.Max(0, _mp.Time);
        int cur = CurrentChapter(t);
        var items = new List<(string, string, Action)>
        {
            ("", "Previous chapter", () => Chapter(-1)),
            ("", "Next chapter", () => Chapter(1)),
        };
        for (int i = 0; i < _chapters.Length; i++)
        {
            var c = _chapters[i];
            long at = c.TimeOffset;
            int n = i;
            items.Add((i == cur ? Glyph.Check : "", $"{ChapterName(c, i)}  ·  {Fmt(at)}", () => { SeekToMs(at); Flash(ChapterName(_chapters.Length > n ? _chapters[n] : c, n)); }));
        }
        ShowMenu(_chaptersBtn.Visibility == Visibility.Visible ? _chaptersBtn : _moreBtn, "Chapters", items);
    }

    /// <summary>Previous / next chapter. "Previous" a few seconds into a chapter goes back to its start first.</summary>
    void Chapter(int delta)
    {
        if (_mp is null || _chapters.Length < 2) return;
        long t = Math.Max(0, _mp.Time);
        int cur = CurrentChapter(t);
        int target = delta > 0 ? cur + 1 : (t - _chapters[cur].TimeOffset > 3000 ? cur : cur - 1);
        if (target < 0) target = 0;
        if (target >= _chapters.Length) { Flash("Last chapter"); return; }
        SeekToMs(_chapters[target].TimeOffset);
        Flash(ChapterName(_chapters[target], target));
    }

    void SeekToMs(long ms)
    {
        if (_mp is null || _mp.Length <= 0) return;
        SeekTo(Math.Clamp(ms / (double)_mp.Length, 0, 0.999));
    }

    // ───────── skip intro ─────────

    string? CurrentFolderKey() => _list.Count == 0 ? null : (Path.GetDirectoryName(_list[_index]) ?? "").ToLowerInvariant();

    IntroRange? FolderIntro()
    {
        var key = CurrentFolderKey();
        if (key is null) return null;
        foreach (var (k, v) in _s.Intros) if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) return v;
        return null;
    }

    (long start, long end)? CurrentIntro()
    {
        if (_introFromChapters is { } c) return c;
        if (FolderIntro() is { } r) return (r.StartMs, r.EndMs);
        return null;
    }

    void UpdateSkipIntro(long t)
    {
        bool show = _s.SkipIntroButton && _mode != "pip" && !_isAudio && CurrentIntro() is { } r && t >= r.start && t < r.end - 1500 && (_mp?.Length ?? 0) > r.end;
        if (show == (_skipIntroBtn.Visibility == Visibility.Visible)) return;
        if (show)
        {
            _skipIntroBtn.Visibility = Visibility.Visible;
            Anim.Set(_skipIntroBtn, OpacityProperty, 0);
            Anim.Fade(_skipIntroBtn, 1, 200);
        }
        else _skipIntroBtn.Visibility = Visibility.Collapsed;
    }

    void SkipIntro()
    {
        if (CurrentIntro() is not { } r) return;
        _skipIntroBtn.Visibility = Visibility.Collapsed;
        SeekToMs(r.end);
        Flash("Skipped the intro");
    }

    /// <summary>"Set intro start / end here": remembered for this folder, so every episode in it gets Skip intro.</summary>
    void MarkIntro(bool start)
    {
        if (_mp is null || CurrentFolderKey() is not { } key) return;
        long t = Math.Max(0, _mp.Time);
        if (start)
        {
            _pendingIntroStart = t;
            _pendingIntroFolder = key;
            Flash("Intro starts at " + Fmt(t) + ". Now find its end: More › Intro ends here");
            return;
        }
        long from = _pendingIntroFolder == key && _pendingIntroStart is { } p ? p : FolderIntro()?.StartMs ?? 0;
        if (t <= from + 3000) { Flash("Set the end after the start (" + Fmt(from) + ")"); return; }
        if (t - from > 15 * 60_000) { Flash("That's longer than an intro (15 minutes at most)"); return; }
        foreach (var k in _s.Intros.Keys.Where(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)).ToList()) _s.Intros.Remove(k);
        _s.Intros[key] = new IntroRange { StartMs = from, EndMs = t, Used = DateTime.UtcNow };
        if (_s.Intros.Count > 300)
            foreach (var old in _s.Intros.OrderByDescending(x => x.Value.Used).Skip(300).Select(x => x.Key).ToList()) _s.Intros.Remove(old);
        _pendingIntroStart = null;
        _saveQuietly();
        Flash($"Intro {Fmt(from)}–{Fmt(t)}: Skip intro shows for every video in this folder");
    }

    void ForgetIntro()
    {
        var key = CurrentFolderKey();
        if (key is null) return;
        foreach (var k in _s.Intros.Keys.Where(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)).ToList()) _s.Intros.Remove(k);
        _saveQuietly();
        _skipIntroBtn.Visibility = Visibility.Collapsed;
        Flash("Forgot this folder's intro");
    }
}
