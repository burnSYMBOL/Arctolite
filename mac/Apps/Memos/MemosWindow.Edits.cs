using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// Editing: trimming, deleting a part, recording more or over a part, splitting, joining, markers. Every edit is a list of
/// stretches written into a new file, a little at a time (hours are fine). The original is only put away (into Recently
/// Deleted, with its transcript and markers) once the new file has been read back; Undo brings it back as it was.
/// </summary>
public sealed partial class MemosWindow
{
    (Memo Memo, double? At)? _onto; readonly List<double> _marks = new(); WrapPanel? _markerRow; TextBlock? _said; ScrollViewer? _saidScroll; string _heard = "";

    void Hear(string text) { if (!_rec.IsRecording || text == _heard) return; _heard = text; if (_said is null) return; _said.Text = text; Dispatcher.UIThread.Post(() => _saidScroll?.ScrollToEnd()); }

    /// <summary>Runs something that can take long: after a moment a sheet shows how far it is, with Cancel. False: cancelled.</summary>
    async Task<bool> Work(string title, Func<IProgress<double>, CancellationToken, Task> job)
    {
        using var stop = new CancellationTokenSource(); double far = 0; TextBlock? shown = null; void Show() { if (shown is not null) shown.Text = far >= 0.999 ? "Checking the new file…" : $"{(int)(far * 100)}%"; }
        var run = job(new Progress<double>(p => { far = p; Show(); }), stop.Token);
        if (await Task.WhenAny(run, Task.Delay(800)) != run)
        {
            Action<bool>? close = null; var sheet = Sheets.Show<bool>(done => { close = done; var s = new StackPanel(); s.Children.Add(SheetHost.Header(title, "Long recordings take a while.")); shown = Ui.Text("", 24, Skin.Text, FontWeight.SemiBold); shown.HorizontalAlignment = HorizontalAlignment.Center; shown.Margin = new Thickness(0, 6, 0, 0); s.Children.Add(shown); Show(); var no = new GlassButton(null, "Cancel"); no.Click += () => done(false); s.Children.Add(SheetHost.Buttons(no)); return s; }, 420);
            if (await Task.WhenAny(run, sheet) == sheet) stop.Cancel(); else { close?.Invoke(true); await sheet; }
        }
        try { await run; return true; } catch (OperationCanceledException) { return false; }
    }

    // ───────── the trim sheet ─────────

    async void Trim(Memo m)
    {
        if (_busy || m.Deleted is not null) return; double duration = m.Duration; float[] peaks;
        try { peaks = await MemoAudio.PeaksAsync(m, PathOf(m)); } catch (Exception ex) { Toast("This recording can't be trimmed: " + ex.Message); return; }
        if (peaks.Length > 0) duration = Math.Max(0.1, await MemoAudio.DurationOf(PathOf(m)) is var d && d > 0 ? d : duration);
        // Trim previews through the player, from the start handle to the end handle.
        double was = _expanded == m.Id ? _player.Position : 0; _player.Close(); _expanded = m.Id; _peaks = peaks; RebuildList(); _player.Skips = false; _player.Speed = 1; _player.Open(PathOf(m), false, was); double stopAt = double.MaxValue; WaveformView? tw = null; GlassButton? play = null;
        void OnPos() { if (tw is null) return; tw.Position = _player.Position; if (_player.IsPlaying && _player.Position >= stopAt) _player.Pause(); }
        void OnState() { if (play is null) return; play.GlyphText = _player.IsPlaying ? G.Pause : G.Play; }
        _player.PositionChanged += OnPos; _player.StateChanged += OnState; int choice;
        try
        {
            choice = await Sheets.Show<int?>(done =>
            {
                var s = new StackPanel(); s.Children.Add(SheetHost.Header("Trim", "Drag the yellow handles. Trim keeps the part between them; Delete removes it."));
                tw = new WaveformView { Height = 140 }; tw.SetColors(Skin.Text, Skin.SubText, RedBrush); tw.SetPeaks(peaks, duration); tw.TrimMode = true; tw.Position = was; tw.Marks = m.Markers?.Select(k => k.At).ToList() ?? []; TrimWave = tw; tw.Seek += t => { stopAt = double.MaxValue; _player.Seek(t); }; s.Children.Add(tw);
                var info = Ui.Text("", 14, Skin.SubText, wrap: true); info.Margin = new Thickness(0, 10, 0, 4); void Info(double a, double b) => info.Text = $"{MemoTime.Clock(a)} – {MemoTime.Clock(b)}   ·   Trim keeps {MemoTime.Clock(b - a)}   ·   Delete leaves {MemoTime.Clock(TrimMath.LengthAfterDelete(a, b, duration))}"; Info(0, duration); tw.TrimChanged += Info; s.Children.Add(info);
                GlassButton B(string? glyph, string? text, string name, Action act) { var b = new GlassButton(glyph, text) { MinWidth = 40, Height = 40, Margin = new Thickness(0, 6, 6, 0) }; AutomationProperties.SetName(b, name); b.ToolTip = name; b.Click += act; return b; }
                var row = new WrapPanel(); play = B(G.Play, "Play Selection", "Play Selection", () => { if (_player.IsPlaying) { _player.Pause(); return; } stopAt = tw.TrimEnd; _player.Seek(tw.TrimStart); _player.Play(); }); row.Children.Add(play);
                row.Children.Add(B("sf:minus.magnifyingglass", null, "See more of the recording", () => tw.Zoom /= 2)); row.Children.Add(B("sf:plus.magnifyingglass", null, "Look closer", () => tw.Zoom *= 2));
                TextBlock L(string t) { var x = Ui.Text(t, 14, Skin.SubText); x.VerticalAlignment = VerticalAlignment.Center; x.Margin = new Thickness(8, 6, 6, 0); return x; }
                row.Children.Add(L("Start")); row.Children.Add(B("sf:chevron.left", null, "Start a little earlier", () => tw.Nudge(false, -0.1))); row.Children.Add(B("sf:chevron.right", null, "Start a little later", () => tw.Nudge(false, 0.1)));
                row.Children.Add(L("End")); row.Children.Add(B("sf:chevron.left", null, "End a little earlier", () => tw.Nudge(true, -0.1))); row.Children.Add(B("sf:chevron.right", null, "End a little later", () => tw.Nudge(true, 0.1))); s.Children.Add(row);
                var cancel = new GlassButton(null, "Cancel"); cancel.Click += () => done(null); bool Whole() => tw.TrimStart <= 0.001 && tw.TrimEnd >= duration - 0.001;
                var delete = new GlassButton(Trash, "Delete"); delete.SetForeground(RedBrush); delete.Click += () => { if (Whole()) Toast("Move a handle to choose the part to delete."); else done(2); };
                var trim = new GlassButton(null, "Trim", accent: true); trim.Click += () => { if (Whole()) Toast("Move a handle to choose the part to keep."); else done(1); }; s.Children.Add(SheetHost.Buttons(cancel, delete, trim)); return s;
            }, 860) ?? 0;
        }
        finally { _player.PositionChanged -= OnPos; _player.StateChanged -= OnState; }
        double a = tw?.TrimStart ?? 0, b = tw?.TrimEnd ?? duration; _player.Close(); if (choice == 0) { _expanded = null; Expand(m.Id); return; }
        await ApplyEdit(m, choice == 1 ? "Trimming…" : "Deleting the part…", choice == 1 ? MemoEdits.Trim(a, b) : MemoEdits.Delete(a, b, duration), peaks);
    }

    // ───────── an edit ─────────

    /// <summary>A kind of file that keeps what the source had: .wav stays (unless it'd get too big for one), all else becomes .m4a.</summary>
    static SoundKind KindFor(string path, double seconds) => path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) && seconds < 5.5 * 3600 ? SoundKind.Wav : SoundKind.M4a;
    static string Ext(SoundKind k) => k switch { SoundKind.Wav => ".wav", SoundKind.Mp3 => ".mp3", _ => ".m4a" };

    /// <summary>Joins, and reads the result back. A bad or cancelled one is thrown away.</summary>
    static async Task<double> Write(IReadOnlyList<(string, double, double)> parts, double seconds, string to, SoundKind kind, IProgress<double> p, CancellationToken ct)
    {
        try { await MemoAudio.JoinAsync(parts, to, kind, progress: p, ct: ct); p.Report(1); if (await Task.Run(() => Mem.Reads(to, seconds), ct) is { } why) throw new IOException(why); return await MemoAudio.DurationOf(to); }
        catch { try { File.Delete(to); } catch (IOException) { } throw; }
    }

    /// <summary>
    /// Swaps in an edited version. The original goes to Recently Deleted ("before edit") with all that belongs to it. False:
    /// nothing was changed.
    /// </summary>
    internal async Task<bool> ApplyEdit(Memo m, string working, List<MemoPiece> pieces, float[] peaks, (string Path, float[] Peaks, List<double> Marks)? added = null)
    {
        _busy = true; var src = PathOf(m); var folder = Path.GetDirectoryName(src)!; double seconds = MemoEdits.Length(pieces); var kind = KindFor(src, seconds); var tmp = Path.Combine(folder, "~" + Path.GetFileNameWithoutExtension(src) + ".editing" + Ext(kind)); Memo? backup = null; bool hadWords = m.Transcript is not null;
        try
        {
            if (File.Exists(tmp)) File.Delete(tmp); if (seconds < 0.05) throw new IOException("Nothing would be left."); double length = 0; Toast(working);
            if (!await Work(working, async (p, ct) => length = await Write(pieces.Select(x => x.From is { } f ? (src, f, f + x.Length) : (added!.Value.Path, 0d, 0d)).ToList(), seconds, tmp, kind, p, ct))) { Toast("Cancelled. Nothing was changed."); return false; }
            var words = await Task.Run(() => MemoTranscriber.Load(m)); var old = new Memo { File = m.File, Title = m.Title + " (before edit)", Created = m.Created, Duration = m.Duration, Transcript = m.Transcript, Markers = m.Markers, Folder = m.Folder, Language = m.Language, Speed = m.Speed, SkipSilence = m.SkipSilence, Enhance = m.Enhance };
            MemoTranscriber.Copy(m, old); MemoAudio.SavePeaks(old, peaks); var name = UniqueIn(DeletedFolder, Path.GetFileName(src)); await Task.Run(() => File.Move(src, Path.Combine(DeletedFolder, name))); old.File = name; old.Deleted = DateTimeOffset.Now;
            // From here on the original is safe where Undo finds it.
            var now = UniqueIn(folder, Path.ChangeExtension(Path.GetFileName(src), Ext(kind)));
            try { File.Move(tmp, Path.Combine(folder, now)); } catch { File.Move(Path.Combine(DeletedFolder, name), src); MemoTranscriber.Delete(old); throw; }
            _data.Memos.Add(old); backup = old; m.File = Path.IsPathRooted(m.File) ? Path.Combine(folder, now) : now; if (length > 0) m.Duration = length; MemoAudio.DropCache(m); MemoAudio.SavePeaks(m, MemoEdits.Peaks(peaks, added?.Peaks ?? [], pieces));
            double at = 0; double? fresh = null; foreach (var x in pieces) { if (x.From is null) fresh = at; at += x.Length; }
            m.Markers = MemoEdits.Markers(m.Markers, pieces); if (fresh is { } start && added is { Marks.Count: > 0 } n) m.Markers = (m.Markers ?? []).Concat(n.Marks.Select(t => new MemoMarker { At = start + t })).OrderBy(k => k.At).ToList();
            if (words is not null) { var moved = MemoEdits.Words(words, pieces); _transcripts[m.Id] = moved; MemoTranscriber.Save(m, moved); m.Transcript = moved.Words.Count > 0 ? TranscriptText.Plain(moved.Words, moved.Speakers > 1) : null; } else { m.Transcript = null; ForgetTranscript(m); }
            SaveData(); if (_parts.Remove(m.Id)) fresh = null;
            if (fresh is { } from && hadWords && words is not null) QueueTranscript(m, quiet: true, (from, from + pieces.First(x => x.From is null).Length)); else if (added is not null && (_settings.AutoTranscribe || hadWords)) QueueTranscript(m, quiet: true);
        }
        catch (Exception ex) { Log.Error("Voice Memos edit", ex); try { File.Delete(tmp); } catch (IOException) { } Toast("That didn't work, and nothing was changed: " + ex.Message); }
        finally { _busy = false; }
        _expanded = null; if (Linger.Hidden) RebuildList(); else Expand(m.Id); if (backup is { } b) Toast("Done. The original is in Recently Deleted.", "Undo", () => UndoEdit(m, b)); return backup is not null;
    }

    void UndoEdit(Memo m, Memo backup)
    {
        if (!_data.Memos.Contains(backup) || backup.Deleted is null || m.Deleted is not null || _busy) return; _player.Close();
        try
        {
            var edited = PathOf(m); var folder = Path.GetDirectoryName(edited)!; var restored = UniqueIn(folder, backup.File); File.Move(Path.Combine(DeletedFolder, backup.File), Path.Combine(folder, restored)); Mac.Trash(edited, out _); m.File = folder == Folder.TrimEnd('/') ? restored : Path.Combine(folder, restored);
            m.Duration = backup.Duration; m.Transcript = backup.Transcript; m.Markers = backup.Markers; MemoAudio.DropCache(m); ForgetTranscript(m); MemoTranscriber.Copy(backup, m); MemoTranscriber.Delete(backup); MemoAudio.DropCache(backup); _data.Memos.Remove(backup); SaveData(); _expanded = null; Expand(m.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast("Couldn't undo: " + ex.Message); }
    }

    // ───────── recording more, or over a part ─────────

    /// <param name="at">Record over what's there from this moment (null: more at the end).</param>
    void RecordInto(Memo m, double? at) { if (_rec.IsRecording || _busy) return; StartRecording(m, at); }

    async Task PutInto(Memo m, double? at, string wav, double seconds, float[] peaks, List<double> marks)
    {
        bool done = false;
        try
        {
            double long_ = await MemoAudio.DurationOf(wav), length = await MemoAudio.DurationOf(PathOf(m)); if (long_ > 0.05 && length > 0) done = await ApplyEdit(m, at is null ? "Adding the new part…" : "Putting the new part in…", MemoEdits.Replace(at ?? length, long_, length), await MemoAudio.PeaksAsync(m, PathOf(m)), (wav, peaks, marks));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Voice Memos add", ex); }
        if (done) { try { File.Delete(wav); } catch (IOException) { } if (Linger.Hidden) Mac.Notify("Recording kept", m.Title + ", " + MemoTime.Clock(m.Duration)); return; }
        // Never lost: it becomes a recording of its own.
        try { var own = await Keep(wav, seconds, peaks, _began, marks); own.Title = m.Title + " (new part)"; own.Folder = m.Folder; SaveData(); _expanded = null; Expand(own.Id); Toast("The new part is kept as its own recording."); } catch (IOException ex) { Toast("The recording couldn't be finished. " + ex.Message); }
    }

    // ───────── splitting and joining ─────────

    async void Split(Memo m)
    {
        double at = _player.Position, length = m.Duration; if (_busy || _expanded != m.Id || at < 0.3 || at > length - 0.3) { Toast("Go to the place where it should be split first."); return; }
        _player.Close(); _busy = true; var src = PathOf(m); var folder = Path.GetDirectoryName(src)!; var kind = KindFor(src, length); var made = new List<Memo>();
        try
        {
            float[] peaks = await MemoAudio.PeaksAsync(m, src); var words = await Task.Run(() => MemoTranscriber.Load(m)); var cuts = new[] { (0d, at), (at, length) }; var files = new List<(string, double)>();
            try { if (!await Work("Splitting…", async (p, ct) => { for (int i = 0; i < 2; i++) { var to = Path.Combine(folder, UniqueIn(folder, Path.GetFileNameWithoutExtension(src) + $" part {i + 1}" + Ext(kind))); files.Add((to, await Write([(src, cuts[i].Item1, cuts[i].Item2)], cuts[i].Item2 - cuts[i].Item1, to, kind, p, ct))); } })) throw new OperationCanceledException(); }
            catch { foreach (var (f, _) in files) File.Delete(f); throw; }
            for (int i = 0; i < 2; i++)
            {
                var piece = MemoEdits.Trim(cuts[i].Item1, cuts[i].Item2); var n = new Memo { File = Path.IsPathRooted(m.File) ? files[i].Item1 : Path.GetFileName(files[i].Item1), Title = $"{m.Title} {i + 1}", Created = m.Created.AddSeconds(i == 0 ? 0 : at), Duration = files[i].Item2, Folder = m.Folder, Language = m.Language, Speed = m.Speed, SkipSilence = m.SkipSilence, Enhance = m.Enhance, Favorite = m.Favorite, Markers = MemoEdits.Markers(m.Markers, piece) };
                MemoAudio.SavePeaks(n, MemoEdits.Peaks(peaks, [], piece)); if (words is not null && MemoEdits.Words(words, piece) is { Words.Count: > 0 } w) { MemoTranscriber.Save(n, w); n.Transcript = TranscriptText.Plain(w.Words, w.Speakers > 1); } made.Add(n);
            }
            _data.Memos.AddRange(made); _busy = false; Delete(m); if (m.Deleted is null) return; _expanded = null; Expand(made[0].Id);
            Toast("Split in two. The original is in Recently Deleted.", "Undo", () => { _player.Close(); _expanded = null; Recover(m); if (m.Deleted is not null) return; foreach (var n in made) if (n.Deleted is null && _data.Memos.Remove(n)) { Mac.Trash(PathOf(n), out _); MemoAudio.DropCache(n); ForgetTranscript(n); } SaveData(); Expand(m.Id); });
        }
        catch (OperationCanceledException) { Toast("Cancelled. Nothing was changed."); Expand(m.Id); if (_expanded is null) Expand(m.Id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Voice Memos split", ex); Toast("Couldn't split it: " + ex.Message); }
        finally { _busy = false; }
    }

    /// <summary>One new recording out of several, the oldest first. They stay as they are.</summary>
    async void JoinThem(IReadOnlyList<Memo> memos)
    {
        if (_busy || memos.Count < 2) return; var l = memos.OrderBy(m => m.Created).ToList(); _player.Close(); _busy = true; string? open = null;
        try
        {
            var lengths = new List<double>(); foreach (var m in l) lengths.Add(await MemoAudio.DurationOf(PathOf(m)) is > 0 and var d ? d : throw new IOException("“" + m.Title + "” can't be read.")); double all = lengths.Sum(); var kind = l.All(m => m.File.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) ? KindFor(".wav", all) : SoundKind.M4a;
            Directory.CreateDirectory(Folder); var file = UniqueIn(Folder, MemoNames.SafeFileName(l[0].Title) + " joined" + Ext(kind)); var to = Path.Combine(Folder, file); double length = 0; Toast("Joining…"); if (!await Work("Joining…", async (p, ct) => length = await Write(l.Select(m => (PathOf(m), 0d, 0d)).ToList(), all, to, kind, p, ct))) { Toast("Cancelled."); return; }
            var n = new Memo { File = file, Title = l[0].Title + " (joined)", Created = DateTimeOffset.Now, Duration = length, Folder = l.All(m => m.Folder == l[0].Folder) ? l[0].Folder : InFolder }; var words = new MemoTranscript(); var marks = new List<MemoMarker>(); double at = 0; bool some = false;
            for (int i = 0; i < l.Count; i++) { marks.Add(new MemoMarker { At = at, Name = l[i].Title }); foreach (var k in l[i].Markers ?? []) marks.Add(new MemoMarker { At = at + k.At, Name = k.Name }); if (await Task.Run(() => MemoTranscriber.Load(l[i])) is { } t) { some = true; words.Speakers = Math.Max(words.Speakers, t.Speakers); foreach (var w in t.Words) words.Words.Add(new TranscriptWord { Word = w.Word, Speaker = w.Speaker, Start = at + w.Start, End = at + w.End }); } at += lengths[i]; }
            n.Markers = marks; if (some) { MemoTranscriber.Save(n, words); n.Transcript = TranscriptText.Plain(words.Words, words.Speakers > 1); } _data.Memos.Add(n); SaveData(); open = n.Id; if (!some && _settings.AutoTranscribe) QueueTranscript(n, quiet: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Voice Memos join", ex); Toast("Couldn't join them: " + ex.Message); }
        finally { _busy = false; }
        if (open is null) return; EndPick(); _expanded = null; Expand(open); Toast("Joined. Where each one begins is marked.");
    }

    // ───────── markers ─────────

    internal void AddMarker()
    {
        if (_rec.IsRecording) { double t = _rec.Elapsed; if (_marks.Count > 0 && t - _marks[^1] < 0.5) return; _marks.Add(t); BuildPanel(); RecTick(); Toast("Marked at " + MemoTime.Clock(t)); return; }
        if (Find(_expanded) is not { Deleted: null } m) { Toast("Open a recording first."); return; } double at = _player.Position; m.Markers ??= new(); if (m.Markers.Any(k => Math.Abs(k.At - at) < 0.5)) { Toast("There's already a marker here."); return; } m.Markers.Add(new MemoMarker { At = at }); Marked(m); Toast("Marked. Click ⋯ beside it to give it a name.");
    }
    void Marked(Memo m) { m.Markers = m.Markers is { Count: > 0 } l ? l.OrderBy(k => k.At).ToList() : null; SaveSoon(); if (_expanded != m.Id) return; if (_wave is not null) _wave.Marks = m.Markers?.Select(k => k.At).ToList() ?? []; FillMarkers(m); }
    void FillMarkers(Memo m)
    {
        if (_markerRow is null) return; _markerRow.Children.Clear(); _markerRow.Margin = new Thickness(0, m.Markers is { Count: > 0 } ? 8 : 0, 0, 0);
        foreach (var k in m.Markers ?? [])
        {
            var name = k.Name.Length > 0 ? k.Name : "Marker"; var go = new GlassButton(Flag, MemoTime.Clock(k.At) + (k.Name.Length > 0 ? "  " + (k.Name.Length > 30 ? k.Name[..29] + "…" : k.Name) : ""), glyphSize: 11) { Height = 36, MinHeight = 36, Padding = new Thickness(10, 0) }; AutomationProperties.SetName(go, $"Go to {name}, {MemoTime.Clock(k.At)}"); go.Click += () => { if (_player.Path is null) _ = OpenInPlayer(m, false, k.At); else _player.Seek(k.At); };
            GlassButton? more = null; more = IconButton(G.More, $"More for {name}, {MemoTime.Clock(k.At)}", () => ShowMenu([new(G.Rename, "Name the Marker…", async () => { if (await Sheets.Prompt("Name the Marker", "Name", k.Name) is not { } n) return; k.Name = n.Trim(); Marked(m); }), new(Trash, "Remove the Marker", () => { m.Markers?.Remove(k); Marked(m); Toast("Marker removed", "Undo", () => { (m.Markers ??= new()).Add(k); Marked(m); }); }, Danger: true)], more, name), 36); more.Margin = new Thickness(0);
            var both = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 6) }; both.Children.Add(go); both.Children.Add(more); _markerRow.Children.Add(both);
        }
    }
}
