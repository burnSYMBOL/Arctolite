using System.Diagnostics;
using Arctolite;
using Arctolite.Checks;
using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Memos;
using Avalonia.Headless;

if (args.Length < 2) { var part = Environment.GetEnvironmentVariable("PART"); return Drive.Parts(args, "memos", part is { Length: > 0 } ? [part] : ["1", "2", "3"]); }

// The microphone is a file spoken by macOS (made without a sound); the player is muted; speech recognition is a stand-in.
var sound = Path.Combine(Path.GetTempPath(), "arctolite-memo-sound"); Directory.CreateDirectory(sound); var talk = Path.Combine(sound, "talk.wav"); var ogg = Path.Combine(sound, "Street.ogg");
static string Tool(string exe, params string[] a) { var p = Process.Start(new ProcessStartInfo(exe, a) { RedirectStandardError = true, RedirectStandardOutput = true })!; var e = p.StandardError.ReadToEndAsync(); var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return o; }
if (!File.Exists(talk) || !File.Exists(ogg))
{
    var a = Path.Combine(sound, "a.aiff"); Tool("/usr/bin/say", "-o", a, "Remember to water the plants on Friday. [[slnc 2500]] And call the harbour about the boat. [[slnc 1500]] The blue one, not the red one.");
    Tool("/opt/homebrew/bin/ffmpeg", "-y", "-i", a, "-ar", "44100", "-ac", "2", talk); Tool("/opt/homebrew/bin/ffmpeg", "-y", "-i", a, "-c:a", "libopus", "-t", "4", ogg);
}
string disk = ""; bool trashed(string name, string dir) => Directory.Exists(Path.Combine(dir, "trash")) && Directory.EnumerateFiles(Path.Combine(dir, "trash")).Any(f => Path.GetFileName(f).Contains(name));
MemoPlayer.Silent = true; MemoRecorder.StandIn = (talk, 1);
MemoTranscriber.StandIn = s => "Remember\t0.2\t0.4\nto\t0.6\t0.1\nwater\t0.8\t0.3\nthe\t1.1\t0.1\nplants\t1.3\t0.5\n";

if (args[1] != "1") return More.Run(args, talk);

return Drive.Run("memos", args, Arctolite.Program.Window, async d =>
{
    MemosWindow W() => (MemosWindow)d.W; List<Memo> All() => W().Data.Memos; var docs = Path.Combine(Storage.UserFolder("Documents"), "Arctolite Voice Memos"); string At(Memo m) => Path.Combine(docs, m.File);
    var pump = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) }; pump.Tick += (_, _) => Arctolite.UI.Apps.Podcasts.Pod.pod_pump(); pump.Start(); Mac.TrashStandIn = p => { var t = Path.Combine(d.Dir, "trash", Path.GetFileName(p)); Directory.CreateDirectory(Path.GetDirectoryName(t)!); File.Move(p, t, true); return t; };
    Task Cmd(Key k) => d.Key(k, RawInputModifiers.Meta); async Task Record(int ms) { await d.Click("Record"); await d.Until(() => W().Recorder.IsRecording); await d.Pump(ms); }

    // A recording cut short by a crash lies in the app's folder (put there before the window opened)
    await d.Until(() => All().Count == 1, 8000); await d.Pump(300); var back = All()[0]; d.Is(back.Title.EndsWith("(recovered)") && File.Exists(At(back)) && Math.Abs(back.Duration - 5) < 0.3 && MemoRecorder.Left().Count == 0, "a recording cut short by a crash is finished at the next start", back.Title + $" {back.Duration:0.0} s"); W().Player.Close(); await d.Key(Key.Escape); await d.Pic("01-list");
    // Recording
    MemoRecorder.StandInAccess = 1; await d.Click("Record"); await d.Until(() => d.Sees("can't use the microphone")); await d.Pic("02-no-access"); d.Is(d.Sees("System Settings"), "without permission it says what to do"); MemoRecorder.StandInAccess = 2; await d.Click("Try Again"); await d.Until(() => W().Recorder.IsRecording);
    await d.Pump(2600); await d.Pic("03-recording"); d.Is(d.Sees("New Recording") && W().Recorder.Elapsed > 2 && W().RecordingDrawn, "recording shows its time and waveform", $"{W().Recorder.Elapsed:0.0} s");
    W().Sight.Pretend(true); await d.Pump(100); double hidden = W().Recorder.Elapsed; d.Is(!W().RecordingDrawn, "nothing is drawn while nobody can see it"); await d.Pump(400); d.Is(W().Recorder.Elapsed > hidden + 0.2, "but the recording goes on"); W().Sight.Pretend(false);
    await d.Key(Key.Space); await d.Until(() => W().Recorder.IsPaused); await d.Pump(100); double held = W().Recorder.Elapsed; await d.Pump(500); d.Is(W().Recorder.Elapsed == held && !W().RecordingDrawn && d.Named("Resume") is not null, "Space pauses it, and nothing runs then"); await d.Key(Key.Space); await d.Until(() => W().Recorder.Elapsed > held + 5, 8000);
    await d.Click("Stop recording"); await d.Until(() => All().Count == 2 && W().Wave is { Duration: > 0 }, 8000); await d.Pump(500); var one = All()[1]; d.Is(one.File.EndsWith(".m4a") && File.Exists(At(one)) && one.Duration > 7.5 && MemoRecorder.Left().Count == 0, "Stop keeps it as an .m4a in Documents", $"{one.File} {one.Duration:0.0} s"); await d.Pic("04-open");
    // Playing
    await d.Key(Key.Space); await d.Until(() => W().Player.Position > 0.5, 6000); d.Is(W().Player.IsPlaying && W().Player.Busy, "Space plays it"); W().Sight.Pretend(true); d.Is(!W().Player.Busy, "the playhead isn't moved while nobody can see it"); W().Sight.Pretend(false); await d.Key(Key.Space); d.Is(!W().Player.IsPlaying && !W().Player.Busy, "Space pauses, and nothing runs then");
    var wave = W().Wave!; Point On(WaveformView v, double part) => v.TranslatePoint(new Point(v.Bounds.Width * part, v.Bounds.Height / 2), d.W)!.Value; await d.Drag(On(wave, 0.2), On(wave, 0.5)); await d.Pump(200); d.Is(Math.Abs(W().Player.Position - one.Duration / 2) < 0.2, "dragging the waveform moves to a place", $"{W().Player.Position:0.0} of {one.Duration:0.0}"); await d.Click("Back 15 seconds"); d.Is(W().Player.Position < 0.1, "back 15 seconds"); W().Player.Release(); await d.Key(Key.Space); await d.Until(() => W().Player.Position > 0.3); d.Is(W().Player.IsPlaying, "after the file was let go it still plays"); await d.Key(Key.Space);
    await d.Click("Options: speed, skip silence, enhance"); await d.Until(() => d.App.SheetLayer.IsOpen); await d.Pump(300); await d.Pic("05-options"); await d.Click("Skip Silence"); await d.Click("Enhance Recording"); await d.Pump(900); await d.Click("Done"); await d.Pump(300); d.Is(one.SkipSilence && one.Enhance && File.Exists(MemoAudio.EnhancedPath(one)) && d.Sees("Enhanced"), "Skip Silence and Enhance are remembered; the cleaned copy is made");
    one.SkipSilence = true; W().Player.Skips = true; W().Player.Seek(1.5); await d.Key(Key.Space); var clock = Stopwatch.StartNew(); await d.Until(() => W().Player.Position > 5.2, 6000); d.Is(clock.Elapsed.TotalSeconds < 2.9, "quiet parts are jumped over", $"{clock.Elapsed.TotalSeconds:0.0} s for 3.7 s of sound"); await d.Key(Key.Space);
    // Transcript
    await d.Click("More actions"); await d.Pump(250); await d.Pic("06-menu"); await d.Click("Transcribe"); await d.Until(() => d.Sees("Remember to water")); await d.Pump(300); await d.Pic("07-transcript"); d.Is(one.Transcript!.StartsWith("Remember to water the plants"), "it's turned into text"); var piece = d.All<TranscriptPiece>().First(); W().Player.Seek(4); await d.ClickAt(piece.TranslatePoint(piece.PlaceOf("plants")!.Value, d.W)!.Value); await d.Until(() => W().Player.IsPlaying); d.Is(W().Player.Position is >= 1.2 and < 2.2, "clicking a word plays from there", $"{W().Player.Position:0.0}"); await d.Key(Key.Space);
    await Cmd(Key.F); await d.Type("plants"); await d.Pump(200); d.Is(d.Sees(one.Title) && !d.Sees(back.Title), "searching finds what was said"); await d.Key(Key.Escape); d.W.FocusManager?.Focus(null); await d.Pump(200);
    // Trim, delete a part, undo
    one.Enhance = false; double full = one.Duration; await Cmd(Key.T); await d.Until(() => W().TrimWave is { Duration: > 0 } && d.App.SheetLayer.IsOpen); await d.Pump(400); var tw = W().TrimWave!; await d.Drag(On(tw, 0.004), On(tw, 0.25)); await d.Drag(On(tw, 0.996), On(tw, 0.75)); await d.Pic("08-trim"); d.Is(Math.Abs(tw.TrimStart - full * 0.25) < 0.3 && Math.Abs(tw.TrimEnd - full * 0.75) < 0.3, "the yellow handles are dragged", $"{tw.TrimStart:0.0} to {tw.TrimEnd:0.0}");
    await d.Click("Trim", settle: 100); await d.Until(() => Math.Abs(one.Duration - full / 2) < 0.4, 8000); await d.Pump(500); d.Is(Math.Abs(MemoLength(At(one)) - full / 2) < 0.4 && All().Count(m => m.Deleted is not null && m.Title.EndsWith("(before edit)")) == 1, "Trim keeps the middle, the original waits in Recently Deleted", $"{one.Duration:0.0} s"); await d.Click("Undo"); await d.Until(() => Math.Abs(one.Duration - full) < 0.1); await d.Pump(300); d.Is(File.Exists(At(one)) && All().All(m => m.Deleted is null), "and Undo brings it back");
    await Cmd(Key.T); await d.Until(() => d.App.SheetLayer.IsOpen && W().TrimWave != tw); await d.Pump(400); tw = W().TrimWave!; await d.Drag(On(tw, 0.004), On(tw, 0.5)); await d.Drag(On(tw, 0.996), On(tw, 0.8)); await d.Click(d.All<GlassButton>(b => b.Text == "Delete").Last()); await d.Until(() => Math.Abs(one.Duration - full * 0.7) < 0.4, 8000); await d.Pump(400); d.Is(Math.Abs(MemoLength(At(one)) - full * 0.7) < 0.4, "a part in the middle is deleted", $"{one.Duration:0.0} of {full:0.0} s");
    // Rename, duplicate, copies, import
    d.W.FocusManager?.Focus(null); await d.Key(Key.F2); await d.Until(() => d.App.SheetLayer.IsOpen); await d.Pump(200); await d.Type("Plants and boats"); await d.Key(Key.Enter); await d.Pump(200); d.Is(one.Title == "Plants and boats", "renaming"); await Cmd(Key.D); await d.Until(() => All().Any(m => m.Title == "Plants and boats copy")); d.Is(true, "duplicating"); var to = Path.Combine(d.Dir, "copy.m4a"); Pick.Answer = _ => to; await Cmd(Key.S); await d.Until(() => File.Exists(to)); d.Is(File.Exists(to), "saving a copy");
    var broken = Path.Combine(d.Dir, "broken.mp3"); File.WriteAllText(broken, "nothing"); int n = All().Count; W().Import(broken); await d.Until(() => d.Toast?.StartsWith("Couldn't import") == true); d.Is(All().Count == n, "a broken file isn't imported, and it says so", d.Toast); W().Import(ogg); await d.Until(() => All().Count == n + 1, 6000); await d.Pump(500); d.Is(All()[^1] is { Title: "Street" } o && o.File == "Street.m4a" && W().Player.Duration > 3, "an Ogg file is imported as .m4a and opens");
    // Deleting
    await d.Key(Key.Delete); await d.Pump(200); d.Is(All()[^1].Deleted is not null && d.Toast == "Moved to Recently Deleted", "Delete moves it to Recently Deleted"); var row = d.All<SwipeRow>(r => r.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Plants and boats copy")).First(); var mid = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), d.W)!.Value; await d.Drag(mid, mid + new Vector(170, 0)); await d.Pump(300); d.Is(All().First(m => m.Title.EndsWith("boats copy")).Favorite, "swiping right makes a favourite"); await d.Drag(mid, mid + new Vector(-170, 0)); await d.Pump(400); d.Is(All().First(m => m.Title.EndsWith("boats copy")).Deleted is not null, "swiping left deletes");
    await d.Click("Recently Deleted"); await d.Pic("09-deleted"); d.Is(d.Sees("Street") && d.Sees("30 days"), "Recently Deleted lists them"); await d.Click("Street"); await d.Pump(200); await d.Click("Recover"); await d.Pump(200); d.Is(All().First(m => m.Title == "Street").Deleted is null && File.Exists(Path.Combine(docs, "Street.m4a")), "recovering"); await d.Click("Delete All"); await d.Until(() => d.App.SheetLayer.IsOpen); await d.Pump(250); await d.Click(d.All<GlassButton>(b => b.Text == "Delete").Last()); await d.Until(() => All().All(m => m.Deleted is null)); d.Is(trashed("copy", d.Dir), "deleting for good goes to the Trash"); await d.Key(Key.Escape);
    // Discard, close while recording
    await Record(500); await d.Click("Discard recording"); await d.Until(() => d.App.SheetLayer.IsOpen); await d.Pump(200); await d.Click("Discard"); await d.Until(() => !W().Recorder.IsRecording); await d.Pump(200); d.Is(trashed("Recording 2", d.Dir) && MemoRecorder.Left().Count == 0, "a discarded recording goes to the Trash"); n = All().Count;
    // The disk is nearly full (a small disk image in place of the app's working folder)
    if (disk.Length > 0) { var work = Path.Combine(Storage.AppsRoot!, "Memos", "Recording"); Directory.Delete(work, true); Directory.CreateSymbolicLink(work, disk); await d.Click("Record"); await d.Until(() => All().Count == n + 1, 8000); await d.Pump(300); d.Is(All().Count == n + 1 && d.Toast!.Contains("almost full") && All()[^1].Duration > 0.7, "when the disk is almost full it stops and keeps what there is", d.Toast + $" {All()[^1].Duration:0.0} s"); File.Delete(work); n++; }
    await Record(1200); int files = Directory.GetFiles(docs).Length; var old = W(); old.Close(); await d.Until(() => !old.IsVisible, 5000); d.Is(!old.IsVisible && Directory.GetFiles(docs).Length == files + 1, "closing while recording finishes it first"); await d.Reopen(); await d.Pump(500); d.Is(All().Count == n + 1 && All().First(m => m.Id == one.Id).Title == "Plants and boats", "and everything is there after a restart");
    // Settings and looks
    W().ShowSettings(); await d.Until(() => d.App.SheetLayer.IsOpen); await d.Pic("10-settings"); d.Is(d.Sees("Studio USB") && d.Sees("Lossless") && !d.Sees(Environment.UserName), "Settings"); await d.Click("Lossless (WAV)"); await d.Key(Key.Escape); await d.Pump(300); await Record(900); await d.Click("Stop recording"); await d.Until(() => All()[^1].File.EndsWith(".wav"), 5000); await d.Pump(400); d.Is(All()[^1].File.EndsWith(".wav") && W().Player.Duration > 0.5, "lossless recordings are kept as .wav");
    W().SetLook(AppLook.Oled); W().Recorder.ToString(); d.W.FocusManager?.Focus(null); await d.Pic("11-oled"); await d.Key(Key.Escape); d.W.Width = 700; d.W.Height = 520; W().SetLook(AppLook.Light); await d.Pump(400); await Record(1500); await d.Pic("12-recording-small"); W().SetLook(AppLook.Oled); await d.Pic("13-recording-oled"); await d.Click("Stop recording"); await d.Until(() => W().Wave is not null, 5000); await d.Pic("14-open-small");
    if (disk.Length > 0) Tool("/usr/bin/hdiutil", "detach", disk, "-force");
}, d =>
{
    Environment.SetEnvironmentVariable("ARCTOLITE_HOME", Path.Combine(d.Dir, "home"));
    // What a crash leaves behind: a .wav whose header was last brought up to date a moment before.
    var work = Path.Combine(Storage.AppsRoot!, "Memos", "Recording"); Directory.CreateDirectory(work); var all = File.ReadAllBytes(talk); var wav = Wav.Write(Wav.Resample(Wav.Read(all), 48000)); File.WriteAllBytes(Path.Combine(work, "Recording 2026-12-05 15.42.10.wav"), wav[..(44 + 48000 * 2 * 5 + 1001)]);
    disk = Path.Combine(d.Dir, "disk"); Directory.CreateDirectory(disk); var img = Path.Combine(d.Dir, "small.dmg"); Tool("/usr/bin/hdiutil", "create", "-size", "40m", "-fs", "HFS+", "-volname", "ArctoliteSmall", img); Tool("/usr/bin/hdiutil", "attach", img, "-nobrowse", "-mountpoint", disk); if (new DriveInfo(disk).TotalSize > 100 << 20) disk = "";
}, 760, 860);

static double MemoLength(string path) => Mem.mem_length(path);
