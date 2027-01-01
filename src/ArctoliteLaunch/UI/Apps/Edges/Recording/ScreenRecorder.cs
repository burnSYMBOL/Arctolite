using System.Windows;
using System.Windows.Interop;
using Arctolite.Core.Apps.Recording;
using Arctolite.Core.Persistence;
using Arctolite.Services;
using Arctolite.UI.Apps.Edges.Input;
using static Arctolite.UI.Apps.Edges.Input.InputNative;

namespace Arctolite.UI.Apps.Edges.Recording;

/// <summary>
/// Screen recording: the whole screen, a window or a region, with system audio and the microphone, to an MP4 in
/// Videos\Captures. Init() registers its SystemActions ("record.toggle", "record.screen", "record.window",
/// "record.region", "record.pause"), its FeatureHub page and the hotkey (Ctrl+Alt+R by default). Arctolite Center's
/// capture button uses <see cref="IsRecording"/>, <see cref="Elapsed"/>, <see cref="StateChanged"/> and
/// <see cref="Toggle"/>.
/// </summary>
public static class ScreenRecorder
{
    static bool _done;
    static RecordingSession? _session;
    static RecordingControl? _control;
    static RegionOutline? _outline;
    static CaptureTarget? _target;
    static bool _busy;
    static CancellationTokenSource? _countdown;

    /// <summary>Recording (or counting down to it).</summary>
    public static bool IsRecording => _session is not null;
    public static bool IsBusy => _busy;
    public static bool IsPaused => _session?.Paused == true;
    public static bool MicMuted => _session?.MicMuted == true;
    public static TimeSpan Elapsed => _session?.Elapsed ?? TimeSpan.Zero;

    /// <summary>Raised (UI thread) when a recording starts, pauses, resumes or stops.</summary>
    public static event Action? StateChanged;

    public static void Init()
    {
        if (_done) return;
        _done = true;
        SystemActions.Register(new SystemAction("record.toggle", "Screen recording", "Capture", "", Toggle));
        SystemActions.Register(new SystemAction("record.screen", "Record the screen", "Capture", "", () => Choose(RecordTarget.Screen, null)));
        SystemActions.Register(new SystemAction("record.window", "Record a window", "Capture", "", () => Choose(RecordTarget.Window, null)));
        SystemActions.Register(new SystemAction("record.region", "Record part of the screen", "Capture", "", () => Choose(RecordTarget.Region, null)));
        SystemActions.Register(new SystemAction("record.pause", "Pause or resume recording", "Capture", "", TogglePause) { IsAvailable = () => IsRecording });
        FeatureHub.AddPage(new FeatureHub.Page("recording", "Screen recording", "", "Record the screen, a window or a region, with sound.", RecordingPage.Build));
        EdgesApp.AddOwnedResident("record.hotkey", StartHotkey, StopHotkey);
        RecordingStore.Changed += ApplyHotkey;
    }

    // ───────── hotkey ─────────

    static HwndSource? _hotkeySource;
    static HotkeyService? _hotkey;

    static void StartHotkey()
    {
        if (_hotkeySource is not null) return;
        _hotkeySource = new HwndSource(new HwndSourceParameters("Arctolite recording hotkey") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 });
        _hotkey = new HotkeyService(_hotkeySource, 0x5243 /* "RC" */);
        _hotkey.Pressed += Toggle;
        ApplyHotkey();
    }

    static void StopHotkey()
    {
        _hotkey?.Dispose();
        _hotkey = null;
        _hotkeySource?.Dispose();
        _hotkeySource = null;
    }

    /// <summary>Why the hotkey couldn't be registered (another app has it), or null.</summary>
    public static string? HotkeyError { get; private set; }

    static void ApplyHotkey()
    {
        if (_hotkey is null) return;
        var s = RecordingStore.S;
        _hotkey.Apply(s.HotkeyEnabled, s.HotkeyModifiers, s.HotkeyKey);
        HotkeyError = _hotkey.LastError;
        if (HotkeyError is not null) Log.Note("Recording hotkey: " + HotkeyError);
    }

    // ───────── starting ─────────

    /// <summary>Starts (asking what to record, unless set to always record one thing) or stops.</summary>
    public static void Toggle()
    {
        if (_countdown is not null) { _countdown.Cancel(); return; }
        if (IsRecording) { _ = Stop(); return; }
        if (_busy) return;
        if (RecordPicker.IsOpen) { RecordPicker.CloseIfOpen(); return; }
        Choose(RecordingStore.S.Target, null);
    }

    internal static void Choose(RecordTarget what, POINT? near)
    {
        if (IsRecording || _busy) return;
        try
        {
            switch (what)
            {
                case RecordTarget.Ask: RecordPicker.ShowPicker(); break;
                case RecordTarget.Window: SelectionOverlay.Pick(SelectionOverlay.Mode.Window, t => { if (t is not null) _ = Start(t); }); break;
                case RecordTarget.Region: SelectionOverlay.Pick(SelectionOverlay.Mode.Region, t => { if (t is not null) _ = Start(t); }); break;
                default:
                    var p = near ?? Cursor();
                    var hmon = MonitorFromPoint(p, 2);
                    var (mon, _, _) = Describe(hmon);
                    _ = Start(new CaptureTarget(CaptureItems.ForMonitor(hmon), null, "screen", hmon, new PixelRect(mon.Left, mon.Top, mon.W, mon.H)));
                    break;
            }
        }
        catch (Exception ex) { Log.Warn("Recording: " + ex.Message); ShowError("Screen recording couldn't start: " + ex.Message); }
    }

    static POINT Cursor() { GetCursorPos(out var p); return p; }

    static async Task Start(CaptureTarget target)
    {
        if (IsRecording || _busy) return;
        _busy = true;
        StateChanged?.Invoke();
        var s = RecordingStore.S;
        try
        {
            _countdown = new CancellationTokenSource();
            bool go = await CountdownWindow.Run(s.CountdownSeconds, target.Monitor, _countdown.Token);
            _countdown = null;
            if (!go) return;
            var folder = RecordingFiles.FolderOrDefault(s.Folder, Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
            var path = RecordingFiles.Unique(folder, RecordingFiles.FileName(DateTime.Now), File.Exists);
            var session = new RecordingSession(target, s, path);
            session.Failed += msg => Application.Current.Dispatcher.BeginInvoke(() => { if (_session == session) _ = Stop(msg); });
            await session.StartAsync();
            _session = session;
            _target = target;
            _control = new RecordingControl(session.RecordsMic);
            _control.PlaceOn(target.Monitor);
            if (s.RegionOutline && target.Crop is not null && target.ScreenRect is { } r) _outline = RegionOutline.Around(r);
            Arctolite.UI.Notifications.LiveActivities.Start(LiveId, "edges", "Screen recording", "Recording", elapsedFrom: DateTime.UtcNow, alert: true,
                actions: new[] { new Arctolite.Core.Notifications.LiveAction("pause", "Pause"), new Arctolite.Core.Notifications.LiveAction("stop", "Stop") },
                onAction: a => { if (a == "stop") _ = Stop(); else TogglePause(); });
        }
        catch (Exception ex)
        {
            Log.Warn("Recording start: " + ex);
            ShowError("Screen recording couldn't start: " + ex.Message);
            _session = null;
        }
        finally
        {
            _countdown = null;
            _busy = false;
            StateChanged?.Invoke();
        }
    }

    public static void TogglePause()
    {
        if (_session is null) return;
        if (_session.Paused) _session.Resume(); else _session.Pause();
        bool paused = _session.Paused;
        Arctolite.UI.Notifications.LiveActivities.Update(LiveId, a =>
        {
            var now = DateTime.UtcNow;
            if (paused) { a.FrozenValue = now - (a.StartedUtc ?? now); a.Paused = true; a.Subtitle = "Paused"; }
            else { a.StartedUtc = now - a.FrozenValue; a.Paused = false; a.Subtitle = "Recording"; }
            a.Actions = new() { new("pause", paused ? "Resume" : "Pause"), new("stop", "Stop") };
        });
        _control?.Refresh();
        StateChanged?.Invoke();
    }

    public static void ToggleMic()
    {
        if (_session is null) return;
        _session.MicMuted = !_session.MicMuted;
        _control?.Refresh();
    }

    /// <summary>The recording's Live Activity (red, with its time, Pause and Stop).</summary>
    const string LiveId = "edges.recording";

    /// <summary>Stops and saves; shows the notification with Open / Show in folder / Share.</summary>
    public static async Task Stop(string? reason = null)
    {
        var session = _session;
        if (session is null || _busy) return;
        Arctolite.UI.Notifications.LiveActivities.End(LiveId);
        _busy = true;
        _control?.Close();
        _control = null;
        _outline?.Close();
        _outline = null;
        StateChanged?.Invoke();
        try
        {
            int frames = await session.StopAsync();
            var notes = new List<string>(session.Warnings);
            if (reason is not null) notes.Insert(0, reason);
            bool ok = frames > 0 && File.Exists(session.Path) && new FileInfo(session.Path).Length > 0;
            if (!ok)
            {
                try { if (File.Exists(session.Path)) File.Delete(session.Path); } catch { }
                RecordingDoneCard.Show("Nothing was recorded", null, notes, _target?.Monitor ?? IntPtr.Zero);
            }
            else
            {
                RecordingDoneCard.Show("Screen recording saved", session.Path, notes, _target?.Monitor ?? IntPtr.Zero);
                // The card is the banner; Notification Center keeps it (tap opens the video).
                Arctolite.UI.Notifications.NotificationHub.PostSimple("edges", "Screen recording saved", Path.GetFileName(session.Path), session.Path,
                    kind: "recording", priority: Arctolite.Core.Notifications.NotificationPriority.Passive);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Recording stop: " + ex);
            ShowError("The recording couldn't be finished: " + ex.Message);
        }
        finally
        {
            _session = null;
            _target = null;
            _busy = false;
            StateChanged?.Invoke();
        }
    }

    internal static void ShowError(string message) => RecordingDoneCard.Show("Screen recording", null, new[] { message }, IntPtr.Zero);
}

/// <summary>The recording settings (recording.json in the data folder).</summary>
internal static class RecordingStore
{
    static readonly JsonStore<RecordingSettings> Store = new(Path.Combine(Storage.DataDir, "recording.json"));
    static RecordingSettings? _s;
    public static RecordingSettings S => _s ??= Load();
    public static event Action? Changed;

    static RecordingSettings Load()
    {
        try { return Store.Load().Value; }
        catch (Exception ex) { Log.Warn("Recording settings: " + ex.Message); return new RecordingSettings(); }
    }

    public static void Update(Action<RecordingSettings> change)
    {
        change(S);
        try { Store.Save(S); } catch (Exception ex) { Log.Warn("Recording settings save: " + ex.Message); }
        Changed?.Invoke();
    }
}

/// <summary>Screen recording's page in the Arctolite Edges hub.</summary>
internal static class RecordingPage
{
    public static FrameworkElement Build()
    {
        var p = new SettingsPageBuilder();
        var s = RecordingStore.S;
        void Set(Action<RecordingSettings> a) => RecordingStore.Update(a);
        p.Section("Screen recording");
        p.Button("Record now", "Choose the whole screen, a window or a region. Stop with the red button, the hotkey or Arctolite Center.", "Record", ScreenRecorder.Toggle);
        p.Choice("When you start", null, new[] { (RecordTarget.Ask, "Ask what to record"), (RecordTarget.Screen, "Whole screen"), (RecordTarget.Window, "A window"), (RecordTarget.Region, "A region") }, s.Target, v => Set(x => x.Target = v));
        p.Toggle("System audio", "What you hear from the PC.", s.SystemAudio, v => Set(x => x.SystemAudio = v));
        p.Toggle("Microphone", "Mute it any time from the recording controls.", s.Microphone, v => Set(x => x.Microphone = v));
        p.Choice("Frame rate", null, new[] { (30, "30 fps"), (60, "60 fps") }, s.Fps, v => Set(x => x.Fps = v));
        p.Choice("Quality", null, new[] { (RecordQuality.Low, "Smaller files"), (RecordQuality.Standard, "Standard"), (RecordQuality.High, "High") }, s.Quality, v => Set(x => x.Quality = v));
        p.Choice("Countdown", null, new[] { (0, "None"), (3, "3 s"), (5, "5 s"), (10, "10 s") }, s.CountdownSeconds, v => Set(x => x.CountdownSeconds = v));
        p.Toggle("Show the pointer", null, s.ShowCursor, v => Set(x => x.ShowCursor = v));
        p.Toggle("Yellow border while recording", "Windows' own border around what's being recorded. Windows 10 always shows it.", s.YellowBorder, v => Set(x => x.YellowBorder = v));
        p.Toggle("Outline a recorded region", "A red outline just outside the region (never in the video).", s.RegionOutline, v => Set(x => x.RegionOutline = v));
        p.Toggle("Hotkey", (ScreenRecorder.HotkeyError ?? $"{Arctolite.Core.Settings.SettingsSanitizer.FormatHotkey(s.HotkeyModifiers, s.HotkeyKey)} starts and stops recording from any app."), s.HotkeyEnabled, v => Set(x => x.HotkeyEnabled = v));
        var folder = RecordingFiles.FolderOrDefault(s.Folder, Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        p.Button("Save to", folder, "Change…", () =>
        {
            var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "Save screen recordings to", InitialDirectory = Directory.Exists(folder) ? folder : null };
            if (dlg.ShowDialog() == true) Set(x => x.Folder = dlg.FolderName);
        });
        p.Choice("Arctolite Center button", "Screenshot, screen recording, or both. Automatic shows both when they fit, otherwise Screenshot (press and hold it to record).",
            new[] { (CenterCaptureButton.Auto, "Automatic"), (CenterCaptureButton.Screenshot, "Screenshot"), (CenterCaptureButton.Recording, "Recording"), (CenterCaptureButton.Both, "Both") }, s.CenterButton, v => Set(x => x.CenterButton = v));
        p.Info("Recordings are MP4 (H.264 video, AAC sound), encoded by Windows (on the graphics card when it can). The recording controls, countdown and outline never appear in the video.");
        return p.Root;
    }
}
