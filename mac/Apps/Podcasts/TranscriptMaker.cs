using System.Globalization;
using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>
/// Writes down what's said in a downloaded episode, with Apple's speech recognition and only on this Mac. The sound is read
/// bit by bit and cut at its quietest places into pieces of up to 50 seconds; every word keeps its time. One episode after
/// the other, and only when asked. It belongs to the window, not to a page, so pages can come and go.
/// </summary>
sealed class TranscriptMaker(PodcastStore store)
{
    internal sealed class Job { public required Episode Episode; public required string Language; public double Done, Length; public bool Running; public readonly CancellationTokenSource Stop = new(); }
    /// <summary>The checks: recognises in place of macOS, and what macOS would say about permission (0 not asked, 1 no, 2 yes) and languages.</summary>
    internal static Func<short[], string?>? StandIn { get; set; }
    internal static Func<int>? AccessStandIn { get; set; } internal static List<string>? LanguagesStandIn { get; set; } internal static int Asked { get; set; }
    readonly List<Job> _jobs = new(); bool _going; static List<string>? _languages;
    public bool Busy => _jobs.Count > 0;
    public Job? Of(Episode e) => _jobs.FirstOrDefault(j => j.Episode.Id == e.Id);
    /// <summary>A bit further (on the UI thread).</summary>
    public event Action<Job>? Moved;
    /// <summary>Done, or why not (null: fine, "": cancelled).</summary>
    public event Action<Episode, string?>? Ended;

    /// <summary>Languages this Mac can recognise without the internet, by their names.</summary>
    public static async Task<List<string>> LanguagesAsync() => LanguagesStandIn ?? (_languages is { Count: > 0 } l ? l : _languages = (await Task.Run(Pod.SpeechLanguages)).OrderBy(NameOf, StringComparer.CurrentCulture).ToList());
    public static string NameOf(string language) { try { return CultureInfo.GetCultureInfo(language).DisplayName; } catch (CultureNotFoundException) { return language; } }
    /// <summary>The one to start with: the show's, the Mac's, the Mac's in another country, else English.</summary>
    public static string? Best(IReadOnlyList<string> all, string? want)
    {
        foreach (var w in new[] { want, CultureInfo.CurrentUICulture.Name, CultureInfo.CurrentCulture.Name, "en-US" }) { if (string.IsNullOrEmpty(w)) continue; if (all.FirstOrDefault(l => l.Equals(w, StringComparison.OrdinalIgnoreCase)) is { } same) return same; if (all.FirstOrDefault(l => l.StartsWith(w.Split('-')[0] + "-", StringComparison.OrdinalIgnoreCase)) is { } near) return near; } return all.FirstOrDefault();
    }
    /// <summary>May it? macOS asks the first time.</summary>
    public static async Task<bool> AllowedAsync() { int a = AccessStandIn?.Invoke() ?? Pod.pod_speech_access(); if (a == 0) { Asked++; a = AccessStandIn?.Invoke() ?? await Pod.AskSpeech(); } return a == 2; }

    public void Start(Episode e, string language) { if (Of(e) is not null || e.File is null) return; _jobs.Add(new() { Episode = e, Language = language, Length = e.Duration }); if (!_going) _ = Go(); }
    public void Cancel(Episode e) { if (Of(e) is not { } j) return; j.Stop.Cancel(); if (j.Running) return; _jobs.Remove(j); Ended?.Invoke(e, ""); }
    public void CancelAll() { foreach (var j in _jobs) j.Stop.Cancel(); }

    async Task Go()
    {
        _going = true;
        while (_jobs.Count > 0)
        {
            var j = _jobs[0]; j.Running = true; string? no = null; Moved?.Invoke(j);
            try { var p = new Progress<double>(x => { if (!j.Stop.IsCancellationRequested && Of(j.Episode) == j) { j.Done = x; Moved?.Invoke(j); } }); var cues = await Task.Run(() => Listen(j, p)); if (j.Stop.IsCancellationRequested || j.Episode.File is null) no = ""; else if (cues.Count == 0) no = "No words were recognised in this episode. Is it in another language, or only music?"; else store.SaveMade(j.Episode, j.Language, cues); }
            catch (OperationCanceledException) { no = ""; } catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidOperationException) { no = x is InvalidOperationException ? x.Message : "The transcript couldn't be saved: " + x.Message; }
            _jobs.Remove(j); if (!store.Closed) Ended?.Invoke(j.Episode, no);
        }
        _going = false;
    }

    /// <summary>The whole episode as paragraphs with their times.</summary>
    static List<Cue> Listen(Job j, IProgress<double> progress)
    {
        const int Rate = 16000, Most = 50 * Rate, Block = Rate / 10; var stop = j.Stop.Token; var ear = Pod.pod_ear_open(j.Episode.File!, out double length); if (ear == 0) throw new InvalidOperationException("This episode's sound can't be read."); if (length > 0) j.Length = length;
        try
        {
            var words = new List<(string Word, double From, double To)>(); var piece = new short[Most]; int have = 0; long start = 0; bool end = false; string? trouble = null; int worked = 0;
            while (!end || have > 0)
            {
                stop.ThrowIfCancellationRequested(); while (!end && have < Most) { int want = Math.Min(Rate * 5, Most - have), n = Pod.Read(ear, piece.AsSpan(have, want)); if (n < 0) throw new InvalidOperationException("The episode's file can't be read to its end. Download it again."); have += n; end = n < want; stop.ThrowIfCancellationRequested(); } if (have == 0) break;
                int cut = have; if (!end) { double least = double.MaxValue; for (int i = Most / 2; i + Block <= have; i += Block / 2) { double sum = 0; for (int k = i; k < i + Block; k += 4) sum += Math.Abs((int)piece[k]); if (sum < least) { least = sum; cut = i + Block / 2; } } } // the quietest tenth of a second in the second half: probably between two sentences
                int loud = 0; for (int i = 0; i < cut; i++) if (Math.Abs((int)piece[i]) > 300) loud++;
                if (loud > 160)
                {
                    string? why = null; var text = StandIn is { } f ? f(piece[..cut]) : Pod.Speech(j.Language, piece.AsSpan(0, cut), out why); stop.ThrowIfCancellationRequested(); double at = start / (double)Rate;
                    if (text is null) { trouble = why; if (worked == 0 && start > 10L * 60 * Rate) break; } else { worked++; foreach (var l in text.Split('\n', StringSplitOptions.RemoveEmptyEntries)) { var p = l.Split('\t'); if (p.Length == 3 && double.TryParse(p[1], CultureInfo.InvariantCulture, out var a) && double.TryParse(p[2], CultureInfo.InvariantCulture, out var d)) words.Add((p[0], at + a, at + a + d)); } }
                }
                start += cut; have -= cut; Array.Copy(piece, cut, piece, 0, have); progress.Report(start / (double)Rate);
            }
            if (words.Count == 0 && trouble is not null) throw new InvalidOperationException("macOS couldn't recognise it: " + trouble); return Paragraphs(words);
        }
        finally { Pod.pod_ear_close(ear); }
    }

    /// <summary>Words become pieces to read: up to a pause or a sentence's end, short enough to follow along.</summary>
    internal static List<Cue> Paragraphs(List<(string Word, double From, double To)> words)
    {
        var all = new List<Cue>(); var text = new System.Text.StringBuilder(); double from = 0, to = 0; void Flush() { if (text.Length > 0) all.Add(new(from, Math.Max(from, to), null, text.ToString())); text.Clear(); }
        foreach (var w in words) { if (text.Length > 0) { char last = text[^1]; bool sentence = last is '.' or '?' or '!' or '…' or '。' or '？' or '！'; if (w.From - to > 2 || text.Length > 60 && w.From - to > 0.9 || sentence && text.Length > 110 || text.Length > 260) Flush(); } if (text.Length == 0) from = w.From; else if (w.Word[0] < 0x2E80) text.Append(' '); text.Append(w.Word); to = w.To; }
        Flush(); return all;
    }
}

public sealed partial class PodcastsWindow
{
    /// <summary>How far something is: a thin bar.</summary>
    sealed class Line : Border
    {
        readonly Border _done; double _value; public double Value { get => _value; set { _value = value; _done.Width = Math.Round(420 * value); AutomationProperties.SetHelpText(this, $"{value:P0}"); } }
        public Line(AppPalette p) { Height = 6; CornerRadius = new CornerRadius(3); ClipToBounds = true; Background = p.Line; Child = _done = new Border { Background = p.AccentInk, HorizontalAlignment = HorizontalAlignment.Left, Width = 0, CornerRadius = new CornerRadius(3) }; }
    }
    string? _talkShown; TranscriptMaker? _maker; TranscriptMaker Maker => _maker ??= MakeMaker();
    internal TranscriptMaker MakerForChecks => Maker; readonly Dictionary<string, string> _talkNo = new(); (string Id, Line Bar, TextBlock Text)? _making; List<string>? _spoken;
    TranscriptMaker MakeMaker()
    {
        var m = new TranscriptMaker(Store); m.Moved += j => { if (_making is { } s && s.Id == j.Episode.Id) { s.Bar.Value = j.Length > 0 ? Math.Clamp(j.Done / j.Length, 0, 1) : 0; s.Text.Text = Told(j); } }; Store.DownloadGone += e => { m.Cancel(e); _talk.Remove(e.Id); }; Closed += (_, _) => m.CancelAll();
        m.Ended += (e, no) =>
        {
            if (no is { Length: > 0 }) _talkNo[e.Id] = no; else _talkNo.Remove(e.Id); bool open = NowPlayingOpen && _npPanel == "Transcript" && _player.Episode == e || _stack.Count > 0 && _stack[^1].title == "Transcript" && _talkShown == e.Id; if (no is null && Store.HasMade(e)) _ = LoadTranscript(e, true); else ShowTalkAgain(e);
            if (!open && no is not "") Toast(no is null ? $"The transcript of “{e.Title}” is ready" : "The transcript couldn't be made", "Open", () => OpenTranscript(e)); if (Lingering && !m.Busy && !Store.Settings.Background && !_player.IsPlaying) Linger.Done();
        };
        return m;
    }
    /// <summary>What to call the way to an episode's transcript (null: there is none and none can be made without a download).</summary>
    string? TalkName(Episode e) => e.TranscriptUrl is not null || Store.HasMade(e) ? "Transcript" : e.File is not null ? Maker.Of(e) is null ? "Make a Transcript" : "Transcript" : null;
    static string Told(TranscriptMaker.Job j) => !j.Running ? "Waiting until the other transcript is done." : j.Length > 0 ? $"{Playback.Clock(j.Done)} of {Playback.Clock(j.Length)} written down" : $"{Playback.Clock(j.Done)} written down";

    Control MakingPanel(Episode e, TranscriptMaker.Job j)
    {
        var s = new StackPanel { MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Spacing = 12 }; s.Children.Add(Text("Your Mac is writing down what's said…", 16, weight: FontWeights.SemiBold, wrap: true)); var bar = new Line(P) { Value = j.Length > 0 ? Math.Clamp(j.Done / j.Length, 0, 1) : 0, Width = 420, HorizontalAlignment = HorizontalAlignment.Left }; AutomationProperties.SetName(bar, "Transcript progress"); s.Children.Add(bar); var t = Text(Told(j), 13, sub: true); s.Children.Add(t); _making = (e.Id, bar, t);
        s.Children.Add(Text("You can go on listening and look at other pages meanwhile.", 13, sub: true, wrap: true)); var no = Pill(Glyph.Close, "Cancel", () => Maker.Cancel(e)); AutomationProperties.SetName(no, "Cancel the transcript"); no.HorizontalAlignment = HorizontalAlignment.Left; s.Children.Add(no); return s;
    }
    Control OfferPanel(Episode e)
    {
        var s = new StackPanel { MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Spacing = 12 }; if (e.File is null) { s.Children.Add(Text("There's no transcript. Download the episode and your Mac can make one.", 15, sub: true, wrap: true)); return s; }
        if (_talkNo.GetValueOrDefault(e.Id) is { } no) { s.Children.Add(Text(no, 15, weight: FontWeights.SemiBold, wrap: true)); if (no == Refused) { var open = Pill(G.Settings, "Open System Settings", () => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_SpeechRecognition")); open.HorizontalAlignment = HorizontalAlignment.Left; s.Children.Add(open); } }
        s.Children.Add(Text("Your Mac can listen to this episode and write down what's said. It stays on this Mac, nothing is sent anywhere. It may have mistakes, mostly in names, and with music or several voices at once. Long episodes take a while.", 15, sub: true, wrap: true));
        if (_spoken is not { } all) { s.Children.Add(Text("Checking which languages this Mac knows…", 13, sub: true)); _ = Look(); async Task Look() { await Task.Yield(); _spoken = await TranscriptMaker.LanguagesAsync(); if (!Store.Closed) ShowTalkAgain(e, false); } return s; }
        if (TranscriptMaker.Best(all, Store.Extra(e.PodcastId).Spoken) is not { } language) { s.Children.Add(Text("This Mac has no language it can recognise without the internet yet. Turn on Dictation in System Settings › Keyboard once; macOS then downloads one.", 15, weight: FontWeights.SemiBold, wrap: true)); var again = Pill(G.Refresh, "Look Again", () => { _spoken = null; ShowTalkAgain(e, false); }); again.HorizontalAlignment = HorizontalAlignment.Left; s.Children.Add(again); return s; }
        var row = new WrapPanel(); GlassButton? pick = null; pick = Pill(G.Globe, "Spoken: " + TranscriptMaker.NameOf(language), async () => { int n = await Sheets.Pick("What language is spoken?", all.Select(l => (l == language ? Glyph.Check : "", TranscriptMaker.NameOf(l))).ToList(), "Only languages this Mac can recognise by itself. More appear when you add them under System Settings › Keyboard › Dictation."); if (n < 0) return; Store.SetExtra(e.PodcastId, x => x.Spoken = all[n]); ShowTalkAgain(e, false); }); AutomationProperties.SetName(pick, "Spoken language"); var go = Pill(TalkGlyph, "Make a Transcript", () => _ = Make()); AutomationProperties.SetName(go, "Make a transcript now"); foreach (var b in new[] { go, pick }) { b.Margin = new Thickness(0, 0, 10, 8); row.Children.Add(b); } s.Children.Add(row); return s;
        async Task Make() { if (!await TranscriptMaker.AllowedAsync()) { _talkNo[e.Id] = Refused; if (!Store.Closed) ShowTalkAgain(e, false); return; } if (Store.Closed) return; _talkNo.Remove(e.Id); Maker.Start(e, language); ShowTalkAgain(e, false); }
    }
    const string Refused = "macOS doesn't let Podcasts recognise speech. You can allow it in System Settings under Privacy & Security › Speech Recognition.";
}
