using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Memos;

/// <summary>Copies of recordings under their own titles, for sharing: they're thrown away a day later (at a start).</summary>
static class MemoShare
{
    static string Root => Path.Combine(MemoAudio.CacheDir, "Shared");
    public static string NewFolder() { var d = Path.Combine(Root, Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(d); return d; }
    public static void Tidy() { try { foreach (var d in Directory.Exists(Root) ? Directory.GetDirectories(Root) : []) if (Directory.GetCreationTimeUtc(d) < DateTime.UtcNow.AddDays(-1)) Directory.Delete(d, true); foreach (var f in Directory.GetFiles(MemoAudio.CacheDir, "tmp-*")) if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1)) File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info("Voice Memos tidy: " + ex.Message); } }
}

public sealed partial class MemosWindow
{
    /// <summary>A copy as a listener gets it: enhanced when that's on. Written beside its place first, so a half-made file never stands there.</summary>
    async Task MakeCopy(Memo m, string to, SoundKind kind, bool enhance, IProgress<double> p, CancellationToken ct)
    {
        var src = PathOf(m); if (!enhance && Path.GetExtension(src).Equals(Ext(kind), StringComparison.OrdinalIgnoreCase)) { await Task.Run(() => File.Copy(src, to, true), ct); return; }
        var made = Path.Combine(Path.GetDirectoryName(to)!, "~" + Guid.NewGuid().ToString("N")[..8] + Ext(kind));
        try { var gains = enhance ? await MemoAudio.GainsAsync(src, ct) : null; await MemoAudio.JoinAsync([(src, 0, 0)], made, kind, m.Title, gains, p, ct); await Task.Run(() => File.Move(made, to, true), ct); } finally { try { File.Delete(made); } catch (IOException) { } }
    }
    SoundKind Own(Memo m) => Path.GetExtension(m.File).ToLowerInvariant() switch { ".wav" => SoundKind.Wav, ".mp3" => SoundKind.Mp3, _ => SoundKind.M4a };
    /// <summary>Copies under the recordings' titles in a temporary folder (null: cancelled or failed, and said so).</summary>
    async Task<List<string>?> Finished(IReadOnlyList<Memo> memos)
    {
        try
        {
            var l = new List<string>(); var dir = MemoShare.NewFolder();
            bool ok = await Work("Getting it ready…", async (p, ct) => { foreach (var m in memos) { var to = Path.Combine(dir, UniqueIn(dir, MemoNames.SafeFileName(m.Title) + (m.Enhance ? Ext(Own(m)) : Path.GetExtension(m.File)))); if (m.Enhance) await MakeCopy(m, to, Own(m), true, p, ct); else await Task.Run(() => File.Copy(PathOf(m), to), ct); l.Add(to); } }); return ok ? l : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast("Couldn't get it ready: " + ex.Message); return null; }
    }

    /// <summary>macOS' share menu: AirDrop, Messages, Mail, Notes…</summary>
    async void Share(IReadOnlyList<Memo> memos, Control at)
    {
        if (memos.Count == 0 || await Finished(memos) is not { } files) return; if (!ShareMenu.Files(at.IsEffectivelyVisible ? at : this, files)) Toast("The share menu can't be shown right now. Use Copy the File instead.");
    }
    async void CopyFile(Memo m)
    {
        try
        {
            if (Clipboard is not { } c || await Finished([m]) is not { } files || await StorageProvider.TryGetFileFromPathAsync(new Uri("file://" + Uri.EscapeDataString(files[0]).Replace("%2F", "/"))) is not { } file) return;
            var data = new DataTransfer(); data.Add(DataTransferItem.CreateFile(file)); await c.SetDataAsync(data); Toast("Copied. Paste it into an email, a chat or a folder.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { Toast("Couldn't copy: " + ex.Message); }
    }
    async void SaveCopy(Memo m)
    {
        var src = PathOf(m); var kind = Own(m); var ext = m.Enhance ? Ext(kind) : Path.GetExtension(src); if (await Pick.Save(this, "Save a copy", MemoNames.SafeFileName(m.Title) + ext, ext.TrimStart('.')) is not { } to || to == src) return;
        try { if (await Work("Saving…", (p, ct) => m.Enhance ? MakeCopy(m, to, kind, true, p, ct) : Task.Run(() => File.Copy(src, to, true), ct))) Toast("Saved", "Show", () => Mac.Reveal(to)); else Toast("Cancelled."); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast("Couldn't save: " + ex.Message); }
    }

    // ───────── export: another kind of file, or the text ─────────

    static readonly (string Name, string Ext, string Says)[] Kinds = [("MP3", ".mp3", "Plays everywhere, also on old players."), ("M4A", ".m4a", "Small and clear. What Apple's apps use."), ("WAV", ".wav", "Exact, for editing in other apps. Big files."), ("Text", ".txt", "What was said."), ("Subtitles", ".srt", "What was said with its times, for video apps and players.")]; int _kind;
    async void Export(IReadOnlyList<Memo> memos)
    {
        if (memos.Count == 0 || Sheets.IsOpen) return; bool enhance = memos.Any(m => m.Enhance);
        var go = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Export", memos.Count == 1 ? memos[0].Title : $"{memos.Count} recordings")); var says = Ui.Text("", 14, Skin.SubText, wrap: true); says.Margin = new Thickness(0, 6, 0, 0); var chips = new ChoiceChips(Kinds.Select(k => k.Name).ToList(), _kind);
            var clean = SwitchRow("Enhance Recording", "Less noise between words and an even volume", enhance, on => enhance = on); clean.Margin = new Thickness(0, 12, 0, 0); var save = new GlassButton(null, "Save…", accent: true); save.Click += () => done(true); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null);
            var make = new GlassButton(G.Text, "Transcribe First") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) }; make.Click += () => { done(null); foreach (var m in memos.Where(m => m.Transcript is null)) QueueTranscript(m, quiet: m != memos[0]); };
            void Look() { bool text = _kind > 2; int without = memos.Count(m => m.Transcript is null); says.Text = Kinds[_kind].Says + (text && without > 0 ? memos.Count == 1 ? " This recording has no text yet." : $" {without} of them have no text yet and are left out." : ""); clean.IsVisible = !text; make.IsVisible = text && without > 0; save.IsEnabled = !text || without < memos.Count; }
            chips.SelectionChanged += i => { _kind = i; Look(); }; s.Children.Add(chips); s.Children.Add(says); s.Children.Add(clean); s.Children.Add(make); s.Children.Add(SheetHost.Buttons(no, save)); Look(); return s;
        }, 560);
        if (go is not true) return; var ext = Kinds[_kind].Ext; bool words = _kind > 2, times = _kind == 4; var l = memos.Where(m => !words || m.Transcript is not null).ToList(); string? to, dir = null;
        if (l.Count == 1) { to = await Pick.Save(this, "Export", MemoNames.SafeFileName(l[0].Title) + ext, ext[1..]); if (to is null || to == PathOf(l[0])) return; } else { to = dir = await Pick.Folder(this, $"Export {l.Count} recordings to…"); if (dir is null) return; }
        try
        {
            string last = to!; bool ok = await Work("Exporting…", async (p, ct) =>
            {
                foreach (var m in l)
                {
                    ct.ThrowIfCancellationRequested(); if (dir is not null) last = Path.Combine(dir, UniqueIn(dir, MemoNames.SafeFileName(m.Title) + ext));
                    if (!words) { await MakeCopy(m, last, _kind == 0 ? SoundKind.Mp3 : _kind == 1 ? SoundKind.M4a : SoundKind.Wav, enhance, p, ct); continue; }
                    var t = await Task.Run(() => MemoTranscriber.Load(m), ct); if (times && t is null) throw new IOException("“" + m.Title + "” has text without times. Choose Transcribe Again first."); var text = times ? TranscriptSubtitles.Srt(t!.Words, t.Speakers > 1, m.Duration) : (t is null ? m.Transcript! : TranscriptText.Plain(t.Words, t.Speakers > 1)) + "\n"; await File.WriteAllTextAsync(last, text, ct);
                }
            });
            if (ok) { if (_picked is not null) EndPick(); Toast(l.Count == 1 ? "Exported" : $"{l.Count} exported", "Show", () => Mac.Reveal(last)); } else Toast("Cancelled.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast("Couldn't export: " + ex.Message); }
    }
}
