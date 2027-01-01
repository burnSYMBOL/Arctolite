using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// Transcripts: made on request or (when turned on in Settings) for every new recording, one at a time in the
/// background; shown word by word (click a word to play from there; the word being played is marked) with a guess at
/// who's speaking; searchable from the list.
/// </summary>
public sealed partial class MemosWindow
{
    readonly CancellationTokenSource _transcribeCts = new();
    readonly List<string> _transcribeQueue = new();
    /// <summary>Word-timed transcripts read from disk (null: the memo has none on disk).</summary>
    readonly Dictionary<string, MemoTranscript?> _transcripts = new();
    readonly Dictionary<string, (double From, double To)> _parts = new();
    string? _transcribingId;
    double _transcribeProgress;
    TextBlock? _transcribeStatus;
    List<TranscriptPiece>? _wordParts;
    List<TranscriptWord>? _shownWords;
    int _shownWord = -1;
    Brush? _wordMark;

    /// <summary>Adds a memo to the transcription queue (again if it was transcribed before). macOS is only asked when you ask.</summary>
    /// <param name="part">Only this stretch is new: the other words stay (they may have been corrected).</param>
    async void QueueTranscript(Memo m, bool quiet, (double From, double To)? part = null)
    {
        if (!MemoTranscriber.Available) { if (!quiet) Toast(MemoTranscriber.Unavailable); return; }
        if (_transcribingId == m.Id || _transcribeQueue.Contains(m.Id)) return;
        if (quiet ? !MemoTranscriber.Allowed : !await MemoTranscriber.AllowedAsync())
        {
            if (!quiet) Toast("Voice Memos may not use speech recognition.", "Settings", () => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_SpeechRecognition"));
            return;
        }
        _transcribeQueue.Add(m.Id); if (part is { } p) _parts[m.Id] = p; else _parts.Remove(m.Id);
        if (!quiet) Toast(_transcribingId is null ? "Transcribing… (this stays on your Mac)" : "Waiting to transcribe…");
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
            _transcribingId = id; var file = m.File; (double From, double To)? part = _parts.Remove(id, out var only) ? only : null; string? temp = null;
            _transcribeProgress = 0;
            var progress = new Progress<double>(p =>
            {
                _transcribeProgress = p;
                if (_transcribeStatus is not null && _expanded == id) _transcribeStatus.Text = $"Transcribing… {(int)(p * 100)}%";
            });
            try
            {
                var from = PathOf(m); if (part is { } p) { temp = MemoAudio.TempFile(".wav"); await MemoAudio.JoinAsync([(from, p.From, p.To)], temp, SoundKind.Wav, ct: _transcribeCts.Token); }
                var t = await MemoTranscriber.TranscribeWordsAsync(temp ?? from, progress, _transcribeCts.Token, m.Language);
                // Edited meanwhile: the times don't fit any more.
                if (Find(id) is not { Deleted: null }) continue; if (m.File != file) { _parts.Remove(id); if (!_transcribeQueue.Contains(id)) _transcribeQueue.Add(id); continue; }
                if (part is { } q && await Task.Run(() => MemoTranscriber.Load(m)) is { } before) { foreach (var w in t.Words) { w.Start += q.From; w.End += q.From; w.Speaker = 1; } before.Words.RemoveAll(w => w.Start >= q.From && w.End <= q.To); before.Words = before.Words.Concat(t.Words).OrderBy(w => w.Start).ToList(); t = before; }
                await Task.Run(() => MemoTranscriber.Save(m, t));
                _transcripts[m.Id] = t;
                m.Transcript = t.Words.Count > 0 ? TranscriptText.Plain(t.Words, t.Speakers > 1) : "(No speech was recognised.)";
                SaveData();
                if (!IsActive) Mac.Notify("Transcript ready", m.Title);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Log.Error("Voice Memos transcribe", ex);
                Toast("Couldn't transcribe “" + m.Title + "”: " + ex.Message);
            }
            finally { _transcribingId = null; if (temp is not null) try { File.Delete(temp); } catch (IOException) { } }
            if (IsVisible) KeepPlayingRebuild(); else if (_transcribeQueue.Count == 0) RebuildList();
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
        _wordParts = null;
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
        copy.Click += () => { _ = Ui.Copy(this, TranscriptText.Plain(t.Words, t.Speakers > 1)); Toast("Transcript copied"); };
        DockPanel.SetDock(copy, Dock.Right);
        head.Children.Add(copy);
        var share = new GlassButton(G.Share, null) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, Margin = new Thickness(0, 0, 6, 0) }; AutomationProperties.SetName(share, "Share the text"); share.ToolTip = "Share the text"; share.Click += () => { var text = TranscriptText.Plain(t.Words, t.Speakers > 1); if (!ShareMenu.Text(share, text)) { _ = Ui.Copy(this, text); Toast("The share menu can't be shown right now: the text is copied."); } }; DockPanel.SetDock(share, Dock.Right); head.Children.Add(share);
        var correct = new GlassButton(G.Rename, null) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, Margin = new Thickness(0, 0, 6, 0) }; AutomationProperties.SetName(correct, "Correct the text"); correct.ToolTip = "Correct the text"; correct.Click += () => Correct(m, t); DockPanel.SetDock(correct, Dock.Right); head.Children.Add(correct);
        var label = Text(t.Speakers > 1 ? "Transcript · 2 speakers (guessed)" : "Transcript", 13, sub: true, weight: FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(label);
        s.Children.Add(head);

        var body = new StackPanel();
        var parts = new List<TranscriptPiece>();
        var speakerBrushes = new[] { RedBrush, new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)) };
        foreach (var (spk, first, last) in TranscriptText.Turns(t.Words))
        {
            if (t.Speakers > 1)
            {
                var who = Ui.Text("Speaker " + spk, 13, speakerBrushes[Math.Clamp(spk - 1, 0, 1)], FontWeights.SemiBold);
                who.Margin = new Thickness(0, body.Children.Count == 0 ? 2 : 10, 0, 2);
                body.Children.Add(who);
            }
            // Long turns are cut into paragraphs, so that marking a word lays out little text.
            for (int from = first; from <= last; from += 120)
            {
                var piece = new TranscriptPiece(t.Words, from, Math.Min(last, from + 119), from == first, from + 119 >= last, w => PlayFrom(m, t.Words[w].Start)) { Foreground = P.Text };
                parts.Add(piece);
                body.Children.Add(piece);
            }
        }
        var scroll = Kit.Scroller(body);
        scroll.MaxHeight = 280;
        scroll.Margin = new Thickness(0, 4, 0, 0);
        s.Children.Add(scroll);
        var hint = Text(t.Speakers > 1
            ? "Click a word to play from there. Speakers are guessed from pauses and how loud and bright each voice is, so they can be wrong."
            : "Click a word to play from there.", 12, sub: true, wrap: true);
        hint.Margin = new Thickness(0, 6, 0, 0);
        s.Children.Add(hint);
        _wordParts = parts;
        _shownWords = t.Words;
        return s;
    }

    /// <summary>Once more, maybe in another language than usual.</summary>
    async void TranscribeAgain(Memo m)
    {
        if (await PickLanguage("Transcribe again: which language is spoken?", m.Language, "The usual one (" + MemoTranscriber.NameOf(MemoTranscriber.Language ?? "en-US") + ")", "The text it has now is replaced, corrections too. ") is not { } l) return; m.Language = l.Length == 0 ? null : l; SaveSoon(); Transcribe(m);
    }

    /// <summary>Null: cancelled. Empty: the usual one.</summary>
    async Task<string?> PickLanguage(string title, string? now, string usual, string note = "")
    {
        var all = MemoTranscriber.Languages(); if (await Task.WhenAny(all, Task.Delay(300)) != all) Toast("Looking which languages this Mac knows…"); var l = (await all).OrderBy(MemoTranscriber.NameOf, StringComparer.CurrentCultureIgnoreCase).ToList();
        int i = await Sheets.Pick(title, [(now is null ? G.Check : "", usual), .. l.Select(x => (x == now ? G.Check : "", MemoTranscriber.NameOf(x)))], note + "These can be recognised on this Mac without the internet. More appear when you add them under Dictation in System Settings › Keyboard."); return i < 0 ? null : i == 0 ? "" : l[i - 1];
    }

    /// <summary>Offered once, below a recording without text: turning every recording into text by itself.</summary>
    FrameworkElement? OfferTranscripts(Memo m)
    {
        if (_settings.AskedTranscribe || _settings.AutoTranscribe || m.Transcript is not null || !MemoTranscriber.Available || _transcribingId == m.Id || _transcribeQueue.Contains(m.Id)) return null;
        var s = new StackPanel(); s.Children.Add(Text("Turn recordings into text by themselves?", 15, weight: FontWeights.SemiBold)); var t = Text("Then you can search what was said and click a word to hear it. It happens on this Mac; nothing is sent anywhere.", 13, sub: true, wrap: true); t.Margin = new Thickness(0, 3, 0, 8); s.Children.Add(t);
        void Asked() { _settings.AskedTranscribe = true; SaveSettings(); } var yes = new GlassButton(null, "Turn On", accent: true) { Margin = new Thickness(0, 0, 8, 0) }; yes.Click += async () => { Asked(); if (await MemoTranscriber.AllowedAsync()) { _settings.AutoTranscribe = true; SaveSettings(); } QueueTranscript(m, quiet: false); KeepPlayingRebuild(); };
        var no = new GlassButton(null, "Not Now"); no.Click += () => { Asked(); KeepPlayingRebuild(); Toast("You can turn it on in Settings, or choose Transcribe for one recording."); }; var row = new WrapPanel(); row.Children.Add(yes); row.Children.Add(no); s.Children.Add(row);
        return new Border { Child = s, Background = P.Bar, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12), Margin = new Thickness(0, 14, 0, 0) };
    }

    /// <summary>Correcting what was heard wrongly: the words keep their times.</summary>
    async void Correct(Memo m, MemoTranscript t)
    {
        var text = string.Join("\n\n", TranscriptText.Turns(t.Words).Select(x => string.Join(' ', t.Words.Skip(x.First).Take(x.Last - x.First + 1).Select(w => w.Word)))); _player.Pause();
        var now = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Correct the Text", "Change what was heard wrongly. Clicking a word still plays it.")); var box = new TextBox { Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = 15, FontFamily = Skin.UiFont, MinHeight = 160, MaxHeight = 380, Padding = new Thickness(12) }; AutomationProperties.SetName(box, "The text"); s.Children.Add(box);
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var ok = new GlassButton(null, "Save", accent: true); ok.Click += () => done(box.Text ?? ""); s.Children.Add(SheetHost.Buttons(no, ok)); box.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Input); return s;
        }, 640);
        if (now is null || now == text) return; var n = new MemoTranscript { Version = t.Version, Speakers = t.Speakers, Words = MemoEdits.Correct(t.Words, now) }; await Task.Run(() => MemoTranscriber.Save(m, n)); _transcripts[m.Id] = n; m.Transcript = n.Words.Count > 0 ? TranscriptText.Plain(n.Words, n.Speakers > 1) : null; SaveData(); KeepPlayingRebuild(); Toast("Corrected");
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
        if (_wordParts is null || _shownWords is null) return;
        int i = TranscriptText.WordAt(_shownWords, pos);
        if (i == _shownWord) return;
        _shownWord = i;
        _wordMark ??= new SolidColorBrush(Color.FromArgb(0x55, Red.R, Red.G, Red.B));
        foreach (var p in _wordParts) p.Mark(i, _wordMark);
    }

    /// <summary>The transcription part of Settings.</summary>
    void TranscriptSettings(StackPanel s, Func<string, Control> head)
    {
        s.Children.Add(head("Transcription"));
        bool available = MemoTranscriber.Available;
        s.Children.Add(SwitchRow("Transcribe new recordings automatically", available
            ? "Each new or imported recording is turned into text on this Mac (nothing is uploaded), so you can search what was said and click a word to hear it. Two speakers are told apart by a simple guess (pauses and voice loudness), which can be wrong."
            : MemoTranscriber.Unavailable, _settings.AutoTranscribe, async on =>
        {
            _settings.AutoTranscribe = on;
            SaveSettings();
            if (on && !available) Toast(MemoTranscriber.Unavailable); else if (on && !await MemoTranscriber.AllowedAsync()) Toast("Voice Memos may not use speech recognition: turn it on in System Settings › Privacy & Security.");
        }));
        if (available)
        {
            s.Children.Add(SwitchRow("Show the words while recording", "They appear above the red button as you speak, also only on this Mac. (Once speech recognition is allowed.)", _settings.LiveWords, on => { _settings.LiveWords = on; SaveSettings(); }));
            string Said() => "Language: " + (_settings.Language is { } l ? MemoTranscriber.NameOf(l) : "the Mac's (" + MemoTranscriber.NameOf(MemoTranscriber.Language ?? "en-US") + ")");
            var tongue = new GlassButton("sf:globe", Said()) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            tongue.Click += async () => { if (await PickLanguage("Which language do you speak?", _settings.Language, "The Mac's language") is not { } l) return; _settings.Language = l.Length == 0 ? null : l; MemoTranscriber.Chosen = _settings.Language; SaveSettings(); tongue.Text = Said(); }; s.Children.Add(tongue);
            var missing = _data.Memos.Count(m => m.Deleted is null && m.Transcript is null);
            if (missing > 0)
            {
                var all = new GlassButton(G.Text, $"Transcribe {missing} recording{(missing == 1 ? "" : "s")} without text") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
                all.Click += () =>
                {
                    foreach (var m in _data.Memos.Where(m => m.Deleted is null && m.Transcript is null).OrderByDescending(m => m.Created).ToList()) QueueTranscript(m, quiet: true);
                    all.IsVisible = false;
                    Toast("Transcribing in the background…");
                };
                s.Children.Add(all);
            }
        }
    }
}

/// <summary>A paragraph of a transcript: click a word to hear it; the word being said is marked.</summary>
sealed class TranscriptPiece : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);
    readonly int _first, _last; readonly int[] _at; readonly string _text; int _marked = -1; IBrush? _mark; int _down = -1;
    public TranscriptPiece(IReadOnlyList<TranscriptWord> words, int first, int last, bool begins, bool ends, Action<int> click)
    {
        _first = first; _last = last; _at = new int[last - first + 2]; var b = new System.Text.StringBuilder(); TextWrapping = TextWrapping.Wrap; FontFamily = Skin.UiFont; FontSize = 15; LineHeight = 23; Background = Brushes.Transparent; Cursor = Cursors.Hand;
        for (int i = first; i <= last; i++) { _at[i - first] = b.Length; var w = words[i].Word; if (i == first && begins && w.Length > 0) w = char.ToUpper(w[0]) + w[1..]; b.Append(w); if (i < last) b.Append(' '); else if (ends && w.Length > 0 && !".?!…".Contains(w[^1])) b.Append('.'); }
        _at[^1] = b.Length + 1; Text = _text = b.ToString();
        PointerPressed += (_, e) => _down = WordAt(e.GetPosition(this)); PointerReleased += (_, e) => { if (_down >= 0 && WordAt(e.GetPosition(this)) == _down) { e.Handled = true; click(_down); } _down = -1; };
    }
    int WordAt(Point p) { var h = TextLayout.HitTestPoint(p); if (!h.IsInside) return -1; int i = Array.BinarySearch(_at, h.TextPosition); if (i < 0) i = ~i - 1; return i < 0 || i > _last - _first ? -1 : _first + i; }
    public void Mark(int word, IBrush brush) { int i = word >= _first && word <= _last ? word - _first : -1; if (i == _marked) return; _marked = i; _mark = brush; InvalidateVisual(); }
    protected override void RenderTextLayout(DrawingContext c, Point o) { if (_marked >= 0) foreach (var r in TextLayout.HitTestTextRange(_at[_marked], Math.Max(1, _at[_marked + 1] - 1 - _at[_marked]))) c.DrawRectangle(_mark, null, new RoundedRect(r.Translate(o).Inflate(new Thickness(2, 0)), 4)); base.RenderTextLayout(c, o); }
    /// <summary>The middle of a word (the checks).</summary>
    internal Point? PlaceOf(string word) { int i = _text.IndexOf(word, StringComparison.OrdinalIgnoreCase); return i < 0 ? null : TextLayout.HitTestTextRange(i, word.Length).First().Center; }
}
