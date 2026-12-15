using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// Transcripts: made on request or (when turned on in Settings) for every new recording, one at a time in the
/// background; shown word by word (tap a word to play from there; the word being played is marked) with a guess at
/// who's speaking; searchable from the list.
/// </summary>
public sealed partial class MemosWindow
{
    readonly CancellationTokenSource _transcribeCts = new();
    readonly List<string> _transcribeQueue = new();
    /// <summary>Word-timed transcripts read from disk (null: the memo has none on disk).</summary>
    readonly Dictionary<string, MemoTranscript?> _transcripts = new();
    string? _transcribingId;
    double _transcribeProgress;
    TextBlock? _transcribeStatus;
    Run[]? _wordRuns;
    List<TranscriptWord>? _shownWords;
    int _shownWord = -1;
    Brush? _wordMark;

    /// <summary>Adds a memo to the transcription queue (again if it was transcribed before).</summary>
    void QueueTranscript(Memo m, bool quiet)
    {
        if (!MemoTranscriber.Available) { if (!quiet) Toast(MemoTranscriber.Unavailable); return; }
        if (_transcribingId == m.Id || _transcribeQueue.Contains(m.Id)) return;
        _transcribeQueue.Add(m.Id);
        if (!quiet) Toast(_transcribingId is null ? "Transcribing… (this stays on your PC)" : "Waiting to transcribe…");
        if (_expanded == m.Id) KeepPlayingRebuild();
        if (_transcribingId is null) _ = RunTranscripts();
    }

    async Task RunTranscripts()
    {
        while (_transcribeQueue.Count > 0 && !_transcribeCts.IsCancellationRequested)
        {
            var id = _transcribeQueue[0];
            _transcribeQueue.RemoveAt(0);
            if (Find(id) is not { Deleted: null } m) continue;
            _transcribingId = id;
            _transcribeProgress = 0;
            using var live = Arctolite.UI.Notifications.LiveActivities.Job("memos.transcribe", "memos", "Transcribing", m.Title);
            var progress = new Progress<double>(p =>
            {
                live.Report(p);
                _transcribeProgress = p;
                if (_transcribeStatus is not null && _expanded == id) _transcribeStatus.Text = $"Transcribing… {(int)(p * 100)}%";
            });
            try
            {
                var t = await MemoTranscriber.TranscribeWordsAsync(PathOf(m), progress, _transcribeCts.Token);
                await Task.Run(() => MemoTranscriber.Save(m, t));
                _transcripts[m.Id] = t;
                m.Transcript = t.Words.Count > 0 ? TranscriptText.Plain(t.Words, t.Speakers > 1) : "(No speech was recognised.)";
                SaveData();
                if (!IsActive) Arctolite.UI.Notifications.NotificationHub.PostSimple("memos", "Transcript ready", m.Title, tag: "transcript-" + m.Id, kind: "transcript");
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Log.Error("Voice Memos transcribe", ex);
                Toast("Couldn't transcribe “" + m.Title + "”: " + ex.Message);
            }
            finally { _transcribingId = null; }
            if (IsLoaded) KeepPlayingRebuild();
        }
        _transcribingId = null;
    }

    /// <summary>The audio changed or the memo is gone: its word times no longer fit.</summary>
    void ForgetTranscript(Memo m)
    {
        _transcripts.Remove(m.Id);
        MemoTranscriber.Delete(m);
    }

    /// <summary>The expanded memo's transcript: status while it's being made, the words once there (null: none to show).</summary>
    FrameworkElement? TranscriptPart(Memo m)
    {
        _wordRuns = null;
        _shownWords = null;
        _shownWord = -1;
        _transcribeStatus = null;
        bool waiting = _transcribeQueue.Contains(m.Id);
        if (_transcribingId == m.Id || waiting)
        {
            _transcribeStatus = Text(waiting ? "Waiting to transcribe…" : $"Transcribing… {(int)(_transcribeProgress * 100)}%", 13, sub: true, weight: FontWeights.SemiBold);
            _transcribeStatus.Margin = new Thickness(0, 14, 0, 0);
            return _transcribeStatus;
        }
        if (!_transcripts.TryGetValue(m.Id, out var t))
        {
            // Read in the background; the plain text shows meanwhile.
            if (m.Transcript is not null) _ = LoadTranscript(m);
            return null;
        }
        if (t is null || t.Words.Count == 0) return null;

        var s = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        var head = new DockPanel();
        var copy = new GlassButton(G.Copy, null) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 };
        AutomationProperties.SetName(copy, "Copy the transcript");
        copy.Click += () => { try { Clipboard.SetText(TranscriptText.Plain(t.Words, t.Speakers > 1)); Toast("Transcript copied"); } catch { } };
        DockPanel.SetDock(copy, Dock.Right);
        head.Children.Add(copy);
        var label = Text(t.Speakers > 1 ? "Transcript · 2 speakers (guessed)" : "Transcript", 13, sub: true, weight: FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(label);
        s.Children.Add(head);

        var body = new StackPanel();
        var runs = new Run[t.Words.Count];
        var speakerBrushes = new[] { RedBrush, new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)) };
        foreach (var (spk, first, last) in TranscriptText.Turns(t.Words))
        {
            if (t.Speakers > 1)
            {
                var who = Ui.Text("Speaker " + spk, 13, speakerBrushes[Math.Clamp(spk - 1, 0, 1)], FontWeights.SemiBold);
                who.Margin = new Thickness(0, body.Children.Count == 0 ? 2 : 10, 0, 2);
                body.Children.Add(who);
            }
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = Theme.UiFont, FontSize = 15, Foreground = P.Text, LineHeight = 23 };
            for (int i = first; i <= last; i++)
            {
                var w = t.Words[i].Word;
                if (i == first && w.Length > 0) w = w == "i" ? "I" : char.ToUpper(w[0]) + w[1..];
                else if (w == "i" || w.StartsWith("i'", StringComparison.Ordinal)) w = "I" + w[1..];
                if (i == last) w += ".";
                var run = new Run(w + (i == last ? "" : " ")) { Cursor = Cursors.Hand };
                var at = t.Words[i].Start;
                run.MouseLeftButtonUp += (_, e) => { e.Handled = true; PlayFrom(m, at); };
                runs[i] = run;
                tb.Inlines.Add(run);
            }
            body.Children.Add(tb);
        }
        var scroll = Kit.Scroller(body);
        scroll.MaxHeight = 280;
        scroll.Margin = new Thickness(0, 4, 0, 0);
        s.Children.Add(scroll);
        var hint = Text(t.Speakers > 1
            ? "Tap a word to play from there. Speakers are guessed from pauses and how loud and bright each voice is, so they can be wrong."
            : "Tap a word to play from there.", 12, sub: true, wrap: true);
        hint.Margin = new Thickness(0, 6, 0, 0);
        s.Children.Add(hint);
        _wordRuns = runs;
        _shownWords = t.Words;
        return s;
    }

    async Task LoadTranscript(Memo m)
    {
        if (_transcripts.ContainsKey(m.Id)) return;
        var t = await Task.Run(() => MemoTranscriber.Load(m));
        _transcripts[m.Id] = t;
        if (t is not null && _expanded == m.Id) KeepPlayingRebuild();
    }

    async void PlayFrom(Memo m, double at)
    {
        if (_expanded != m.Id) return;
        if (_player.Path is null) { await OpenInPlayer(m, true, at); return; }
        _player.Seek(at);
        if (!_player.IsPlaying) _player.Play();
    }

    /// <summary>Marks the word being played.</summary>
    void FollowWord(double pos)
    {
        if (_wordRuns is null || _shownWords is null) return;
        int i = TranscriptText.WordAt(_shownWords, pos);
        if (i == _shownWord) return;
        if (_shownWord >= 0 && _shownWord < _wordRuns.Length) _wordRuns[_shownWord].Background = null;
        _shownWord = i;
        if (i < 0 || i >= _wordRuns.Length) return;
        var a = Theme.Accent;
        _wordMark ??= new SolidColorBrush(Color.FromArgb(0x55, a.R, a.G, a.B));
        _wordRuns[i].Background = _wordMark;
    }

    /// <summary>The transcription part of Settings.</summary>
    void TranscriptSettings(StackPanel s, Func<string, TextBlock> head)
    {
        s.Children.Add(head("Transcription"));
        var row = new DockPanel();
        var toggle = new ToggleSwitch(_settings.AutoTranscribe);
        DockPanel.SetDock(toggle, Dock.Right);
        row.Children.Add(toggle);
        row.Children.Add(Ui.Text("Transcribe new recordings automatically", 16, Theme.Text, wrap: true));
        s.Children.Add(row);
        bool available = MemoTranscriber.Available;
        var note = Ui.Text(available
            ? "Each new or imported recording is turned into text on this PC (English, nothing is uploaded), so you can search what was said and tap a word to hear it. Two speakers are told apart by a simple guess (pauses and voice loudness), which can be wrong."
            : MemoTranscriber.Unavailable, 13, Theme.SubText, wrap: true);
        note.Margin = new Thickness(0, 6, 0, 0);
        s.Children.Add(note);
        toggle.Toggled += on =>
        {
            _settings.AutoTranscribe = on;
            AppHost.Save(App, _settings);
            if (on && !available) Toast(MemoTranscriber.Unavailable);
        };
        if (available)
        {
            var missing = _data.Memos.Count(m => m.Deleted is null && m.Transcript is null);
            if (missing > 0)
            {
                var all = new GlassButton(G.Text, $"Transcribe {missing} recording{(missing == 1 ? "" : "s")} without text") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
                all.Click += () =>
                {
                    foreach (var m in _data.Memos.Where(m => m.Deleted is null && m.Transcript is null).OrderByDescending(m => m.Created).ToList()) QueueTranscript(m, quiet: true);
                    all.Visibility = Visibility.Collapsed;
                    Toast("Transcribing in the background…");
                };
                s.Children.Add(all);
            }
        }
    }
}
