using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Memos;

/// <summary>Arctolite Voice Memos: one window (opening it again brings it forward; an audio file is imported).</summary>
public static class MemosApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("memos");
    static MemosWindow? _window;

    /// <summary>Opens a window (the argument is a file, address or nothing). An audio file is copied in as a new memo.</summary>
    public static void Open(string? arg)
    {
        if (_window is { } w)
        {
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
            if (arg is not null) w.Import(arg);
            return;
        }
        _window = new MemosWindow(arg);
        _window.Closed += (_, _) => _window = null;
        _window.Show();
        _window.Activate();
    }
}

/// <summary>Voice Memos' settings (settings.json): look, microphone, quality and where recordings are kept.</summary>
public sealed class MemoSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>The recordings folder (null: Documents\Arctolite Voice Memos).</summary>
    public string? Folder { get; set; }
    /// <summary>The microphone (null: Windows' default).</summary>
    public string? MicId { get; set; }
    /// <summary>Record lossless WAV instead of AAC (.m4a).</summary>
    public bool Lossless { get; set; }
    /// <summary>Transcribe every new recording (and imported audio) by itself, on this PC. Off by default.</summary>
    public bool AutoTranscribe { get; set; }
}

/// <summary>
/// Arctolite Voice Memos, laid out like Apple's Voice Memos: the list of recordings (newest first), a big red record
/// button at the bottom that opens into a live waveform, timer, pause and Done while recording, and a recording that
/// expands when tapped into a waveform scrubber with play, skip ±15 s, options (speed, skip silence, enhance),
/// trim, rename, duplicate, transcribe, share and delete (to Recently Deleted for 30 days).
/// </summary>
public sealed partial class MemosWindow : AppWindow
{
    /// <summary>Voice Memos' red.</summary>
    static readonly Color Red = Color.FromRgb(0xFF, 0x3B, 0x30);
    static readonly SolidColorBrush RedBrush = Freeze(new SolidColorBrush(Red));
    static SolidColorBrush Freeze(SolidColorBrush b) { b.Freeze(); return b; }
    const string Mic = "", Trash = "", Crop = "", Star = "", StarFill = "", Undo = "", Redo = "";

    readonly MemoSettings _settings;
    readonly MemoData _data;
    readonly MemoRecorder _rec = new();
    readonly MemoPlayer _player = new();
    readonly StackPanel _list = new() { Margin = new Thickness(20, 0, 20, 24) };
    readonly ScrollViewer _scroll;
    readonly GlassTextBox _search = new("Search recordings");
    readonly Border _panel = new() { CornerRadius = new CornerRadius(28, 28, 0, 0) };
    readonly StackPanel _panelContent = new() { Margin = new Thickness(20, 14, 20, 22) };
    readonly GlassButton _back;
    readonly DispatcherTimer _recTick = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    bool _deletedView;
    string? _expanded;
    Exception? _micError;
    volatile float _level;
    string? _pendingArg;

    // The expanded memo's live parts.
    WaveformView? _wave;
    TextBlock? _elapsed, _remaining;
    GlassButton? _playBtn;
    List<(double Start, double End)> _quiet = new();
    float[] _peaks = Array.Empty<float>();
    bool _busy;

    // The recording panel's live parts.
    LiveWaveView? _live;
    LevelMeter? _meter;
    TextBlock? _timer;
    GlassButton? _pauseBtn;

    public MemosWindow(string? arg) : base(MemosApp.Info, AppHost.Load<MemoSettings>(MemosApp.Info).Look, 760, 860)
    {
        _settings = AppHost.Load<MemoSettings>(App);
        _data = AppHost.Load<MemoData>(App, "memos.json");
        _pendingArg = arg;
        TitleText.Text = "All Recordings";

        _back = IconButton(G.Back, "Back", () => ShowDeleted(false));
        _back.Visibility = Visibility.Collapsed;
        _back.Margin = new Thickness(-10, 0, 8, 0);
        Leading.Children.Add(_back);
        AddAction(Trash, "Recently Deleted", () => ShowDeleted(!_deletedView));
        GlassButton? more = null;
        more = AddAction(G.More, "More", () => ShowMenu(new List<MenuItemSpec>
        {
            new(G.Import, "Import Audio…", ImportPick),
            new(G.Folder, "Open Recordings Folder", () => Reveal(Folder, select: false)),
            new("-", "-", null),
            new(G.Settings, "Settings", ShowSettings),
        }, more));

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _search.Margin = new Thickness(20, 0, 20, 10);
        _search.Box.TextChanged += (_, _) => RebuildList();
        var top = new DockPanel();
        DockPanel.SetDock(_search, Dock.Top);
        top.Children.Add(_search);
        _scroll = Kit.Scroller(_list);
        top.Children.Add(_scroll);
        grid.Children.Add(top);
        _panel.Child = _panelContent;
        Grid.SetRow(_panel, 1);
        grid.Children.Add(_panel);
        Body.Children.Add(grid);

        _rec.Level += l => _level = (float)l;
        _rec.Failed += msg => Dispatcher.BeginInvoke(async () => { Toast(msg); if (_rec.IsRecording) await StopRecording(); });
        _recTick.Tick += (_, _) => RecTick();
        // 3.17: the recording's timer and waveform aren't drawn while nobody can see them (recording goes on).
        Seen.PresenceTimers.Pause(_recTick, this, resumed: RecTick, stillWanted: () => _rec.IsRecording);
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveData(); };
        _player.StateChanged += OnPlayerState;
        _player.PositionChanged += OnPlayerPosition;
        _player.Ended += () => { if (_wave is not null && _player.Duration > 0) _wave.Position = _player.Duration; };
        _player.Error += msg => Toast(msg);

        LookChanged += () => { Recolor(); RebuildList(); BuildPanel(); };
        Recolor();
        PreviewKeyDown += OnKey;
        AllowDrop = true;
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) { e.Handled = true; foreach (var f in files) Import(f); }
        };
        Loaded += async (_, _) => await Start();
        Closing += OnClosing;
        // Settings › Privacy › Microphone switched off while recording: the recording stops (and is kept).
        Action<bool> micSwitch = on => { if (!on && _rec.IsRecording) { _ = StopRecording(); Toast(Arctolite.Core.Settings.MicrophoneGate.OffMessage); } };
        Arctolite.Core.Settings.MicrophoneGate.Changed += micSwitch;
        Closed += (_, _) =>
        {
            Arctolite.Core.Settings.MicrophoneGate.Changed -= micSwitch;
            _transcribeCts.Cancel();
            _recTick.Stop();
            _player.Dispose();
            _rec.Dispose();
            SaveData();
        };
    }

    // ───────── data ─────────

    /// <summary>Where recordings are kept (Documents\Arctolite Voice Memos unless changed in Settings).</summary>
    string Folder
    {
        get
        {
            var f = string.IsNullOrWhiteSpace(_settings.Folder)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Arctolite Voice Memos")
                : _settings.Folder!;
            try { Directory.CreateDirectory(f); } catch { }
            return f;
        }
    }

    /// <summary>Deleted recordings wait here (in the app's data folder, out of the way) for 30 days.</summary>
    string DeletedFolder
    {
        get
        {
            var d = Path.Combine(AppHost.DataDir(App), "Recently Deleted");
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }
    }

    string PathOf(Memo m) => Path.IsPathRooted(m.File) ? m.File : Path.Combine(m.Deleted is null ? Folder : DeletedFolder, m.File);

    Memo? Find(string? id) => id is null ? null : _data.Memos.FirstOrDefault(m => m.Id == id);

    void SaveSoon() { _saveTimer.Stop(); _saveTimer.Start(); }
    void SaveData() => AppHost.Save(App, _data, "memos.json");
    void SaveSettings() => AppHost.Save(App, _settings);

    static readonly string[] AudioExts = { ".m4a", ".wav", ".mp3", ".aac", ".wma", ".flac", ".ogg", ".opus", ".3gp", ".amr" };

    async Task Start()
    {
        // Recently Deleted: anything older than 30 days goes for good.
        foreach (var m in RecentlyDeleted.Purge(_data.Memos, DateTimeOffset.Now))
        {
            try { File.Delete(PathOf(m)); } catch { }
            MemoAudio.DropCache(m);
            MemoTranscriber.Delete(m);
        }
        // Recordings whose file was removed outside the app are dropped; audio files put in the folder by hand are added.
        // Only when the folder itself is there: a recordings folder on a drive that isn't plugged in (or a network
        // share that's offline) mustn't wipe every title and transcript.
        _data.Memos.RemoveAll(m => PathOf(m) is var p && !File.Exists(p) && Directory.Exists(Path.GetDirectoryName(p)));
        try
        {
            var known = new HashSet<string>(_data.Memos.Where(m => m.Deleted is null).Select(m => Path.GetFileName(m.File)), StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(Folder))
            {
                var fileName = Path.GetFileName(f);
                if (!AudioExts.Contains(Path.GetExtension(f).ToLowerInvariant()) || known.Contains(fileName) || fileName.StartsWith('~')) continue;
                var created = File.GetCreationTime(f);
                _data.Memos.Add(new Memo { File = fileName, Title = Path.GetFileNameWithoutExtension(f), Created = created, Duration = await MemoAudio.DurationOf(f) });
            }
        }
        catch (Exception ex) { Log.Info("Voice Memos folder: " + ex.Message); }
        SaveData();
        RebuildList();
        BuildPanel();
        if (_pendingArg is { } a) { _pendingArg = null; Import(a); }
    }

    // ───────── colours and the list ─────────

    void Recolor()
    {
        _panel.Background = P.Bar;
        _back.SetForeground(P.Text);
        foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
    }

    void ShowDeleted(bool on)
    {
        if (_rec.IsRecording) return;
        _deletedView = on;
        _player.Close();
        _expanded = null;
        TitleText.Text = on ? "Recently Deleted" : "All Recordings";
        _back.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _panel.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        RebuildList();
    }

    IEnumerable<Memo> Visible()
    {
        var q = _search.Text.Trim();
        var list = _data.Memos.Where(m => (m.Deleted is not null) == _deletedView);
        if (q.Length > 0) list = list.Where(m => m.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) || (m.Transcript?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false));
        return _deletedView ? list.OrderByDescending(m => m.Deleted) : list.OrderByDescending(m => m.Created);
    }

    void RebuildList()
    {
        double offset = _scroll.VerticalOffset;
        _list.Children.Clear();
        _wave = null; _elapsed = _remaining = null; _playBtn = null;
        var memos = Visible().ToList();
        if (_deletedView && memos.Count > 0)
        {
            var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            var rec = Kit.Pill(P, Undo, "Recover All", Red, RecoverAll);
            rec.Margin = new Thickness(0, 0, 10, 0);
            var del = Kit.Pill(P, Trash, "Delete All", Red, DeleteAllForever);
            bar.Children.Add(rec);
            bar.Children.Add(del);
            _list.Children.Add(bar);
            var hint = Text("Recordings are deleted for good after 30 days.", 14, sub: true, wrap: true);
            hint.Margin = new Thickness(2, 0, 0, 10);
            _list.Children.Add(hint);
        }
        if (memos.Count == 0) { _list.Children.Add(Empty()); return; }
        foreach (var m in memos) _list.Children.Add(m.Id == _expanded && !_deletedView ? ExpandedRow(m) : Row(m));
        _scroll.ScrollToVerticalOffset(offset);
    }

    FrameworkElement Empty()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24, 80, 24, 24), MaxWidth = 420 };
        var icon = Ui.Icon(_deletedView ? Trash : Mic, 54, _deletedView ? P.SubText : RedBrush);
        s.Children.Add(icon);
        var h = Text(_search.Text.Length > 0 ? "No Results" : _deletedView ? "No Recently Deleted Recordings" : "No Recordings", 22, weight: FontWeights.Bold);
        h.HorizontalAlignment = HorizontalAlignment.Center;
        h.Margin = new Thickness(0, 16, 0, 6);
        s.Children.Add(h);
        if (!_deletedView && _search.Text.Length == 0)
        {
            var t = Text("Tap the red button to record.", 16, sub: true, wrap: true);
            t.TextAlignment = TextAlignment.Center;
            s.Children.Add(t);
        }
        return s;
    }

    Border Separator() => new() { Height = 1, Background = P.Line, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };

    FrameworkElement Row(Memo m)
    {
        var g = new Grid { Background = Brushes.Transparent, MinHeight = 72 };
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 10, 4, 10) };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        if (m.Favorite) { var star = Ui.Icon(StarFill, 13, RedBrush); star.Margin = new Thickness(0, 0, 6, 0); titleRow.Children.Add(star); }
        var title = Text(m.Title, 17, weight: FontWeights.SemiBold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        titleRow.Children.Add(title);
        names.Children.Add(titleRow);
        var line = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
        var dur = Text(MemoTime.Clock(m.Duration), 14, sub: true);
        DockPanel.SetDock(dur, Dock.Right);
        line.Children.Add(dur);
        line.Children.Add(Text(_deletedView ? RecentlyDeleted.Label(m, DateTimeOffset.Now) : MemoTime.ListDate(m.Created.LocalDateTime, DateTime.Now), 14, sub: true));
        names.Children.Add(line);
        // Searching: the words around a match in the transcript.
        var q = _search.Text.Trim();
        if (q.Length > 0 && !m.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) && TranscriptText.Snippet(m.Transcript, q) is { } snip)
        {
            var sn = Text(snip, 13, sub: true, wrap: true);
            sn.FontStyle = FontStyles.Italic;
            sn.Margin = new Thickness(0, 4, 0, 0);
            sn.MaxHeight = 40;
            names.Children.Add(sn);
        }
        g.Children.Add(names);
        g.Children.Add(Separator());
        AutomationProperties.SetName(g, m.Title + ", " + MemoTime.Clock(m.Duration));
        if (_deletedView) Kit.Pressable(g, () => DeletedMenu(m, g), () => DeletedMenu(m, g));
        else Kit.Pressable(g, () => Expand(m.Id), () => MemoMenu(m, g));
        return g;
    }

    /// <summary>The open recording: title, date, waveform scrubber, times and the controls.</summary>
    FrameworkElement ExpandedRow(Memo m)
    {
        var card = Card(null, 20, new Thickness(18, 14, 18, 14));
        card.Margin = new Thickness(-6, 6, -6, 10);
        var s = new StackPanel();
        var head = new DockPanel();
        GlassButton? moreBtn = null;
        moreBtn = IconButton(G.More, "More actions", () => MemoMenu(m, moreBtn!));
        DockPanel.SetDock(moreBtn, Dock.Right);
        head.Children.Add(moreBtn);
        var names = new StackPanel { Background = Brushes.Transparent };
        var title = Text(m.Title, 20, weight: FontWeights.Bold, wrap: true);
        title.ToolTip = "Tap to rename";
        Kit.Pressable(title, () => Rename(m));
        names.Children.Add(title);
        var when = Text(m.Created.LocalDateTime.ToString("f"), 14, sub: true);
        Kit.Pressable(when, () => Expand(null));
        names.Children.Add(when);
        head.Children.Add(names);
        s.Children.Add(head);

        _wave = new WaveformView { Height = 72, Margin = new Thickness(0, 14, 0, 6) };
        _wave.SetColors(P.Text, P.SubText, RedBrush);
        _wave.SetPeaks(_peaks, m.Duration);
        _wave.Seek += t => _player.Seek(t);
        s.Children.Add(_wave);
        var times = new DockPanel();
        _remaining = Text("-" + MemoTime.Clock(m.Duration), 13, sub: true);
        DockPanel.SetDock(_remaining, Dock.Right);
        times.Children.Add(_remaining);
        _elapsed = Text("0:00", 13, sub: true);
        times.Children.Add(_elapsed);
        s.Children.Add(times);

        var controls = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.ColumnDefinitions.Add(new ColumnDefinition());
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var options = IconButton(" ", "Options: speed, skip silence, enhance", () => Options(m), 48);
        options.SetIcon(Ui.SlidersIcon(20, RedBrush));
        options.Margin = new Thickness(0);
        controls.Children.Add(options);
        var mid = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        mid.Children.Add(SkipButton(true, () => _player.Seek(Math.Max(0, _player.Position - 15))));
        _playBtn = IconButton(G.Play, "Play", () => TogglePlay(m), 64);
        _playBtn.Margin = new Thickness(18, 0, 18, 0);
        mid.Children.Add(_playBtn);
        mid.Children.Add(SkipButton(false, () => _player.Seek(Math.Min(Math.Max(0, _player.Duration - 0.1), _player.Position + 15))));
        Grid.SetColumn(mid, 1);
        controls.Children.Add(mid);
        var del = IconButton(Trash, "Delete", () => Delete(m), 48);
        del.SetForeground(RedBrush);
        del.Margin = new Thickness(0);
        Grid.SetColumn(del, 2);
        controls.Children.Add(del);
        s.Children.Add(controls);

        // What's switched on for this recording.
        var flags = new List<string>();
        if (Math.Abs(m.Speed - 1) > 0.01) flags.Add(m.Speed.ToString("0.##") + "×");
        if (m.SkipSilence) flags.Add("Skip Silence");
        if (m.Enhance) flags.Add("Enhanced");
        if (flags.Count > 0)
        {
            var f = Text(string.Join("  ·  ", flags), 13, sub: true);
            f.HorizontalAlignment = HorizontalAlignment.Center;
            f.Margin = new Thickness(0, 6, 0, 0);
            s.Children.Add(f);
        }
        if (TranscriptPart(m) is { } part) s.Children.Add(part);
        else if (m.Transcript is { Length: > 0 } tr)
        {
            var label = Text("Transcript", 13, sub: true, weight: FontWeights.SemiBold);
            label.Margin = new Thickness(0, 14, 0, 0);
            s.Children.Add(label);
            s.Children.Add(new TextBox
            {
                Text = tr, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = P.Text, FontFamily = Theme.UiFont, FontSize = 15, Margin = new Thickness(0, 4, 0, 0), MaxHeight = 220,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            });
        }
        card.Child = s;
        Dispatcher.BeginInvoke(OnPlayerState);
        return card;
    }

    FrameworkElement SkipButton(bool back, Action act)
    {
        var g = new Grid { Width = 52, Height = 52, Background = Brushes.Transparent };
        g.Children.Add(Ui.Icon(back ? Undo : Redo, 30, P.Text));
        var n = Ui.Text("15", 10, P.Text, FontWeights.Bold);
        n.HorizontalAlignment = HorizontalAlignment.Center;
        n.VerticalAlignment = VerticalAlignment.Center;
        n.Margin = new Thickness(0, 4, 0, 0);
        g.Children.Add(n);
        AutomationProperties.SetName(g, back ? "Back 15 seconds" : "Forward 15 seconds");
        g.ToolTip = back ? "Back 15 seconds" : "Forward 15 seconds";
        Kit.Pressable(g, act);
        return g;
    }

    // ───────── playing ─────────

    async void Expand(string? id)
    {
        if (_rec.IsRecording) return;
        if (_expanded == id) id = null;
        _player.Close();
        _expanded = id;
        _peaks = Array.Empty<float>();
        _quiet = new();
        RebuildList();
        if (Find(id) is not { } m) return;
        await OpenInPlayer(m, play: false);
        try
        {
            var peaks = await MemoAudio.PeaksAsync(m, PathOf(m));
            if (_expanded != m.Id) return;
            _peaks = peaks;
            _quiet = Silence.Find(peaks, Waveform.PerSecond);
            // The file's own length is more accurate than the recording clock.
            if (peaks.Length > 0 && Math.Abs(peaks.Length / (double)Waveform.PerSecond - m.Duration) > 1.5)
            {
                var d = await MemoAudio.DurationOf(PathOf(m));
                if (d > 0) { m.Duration = d; SaveSoon(); }
            }
            _wave?.SetPeaks(peaks, m.Duration);
        }
        catch (Exception ex) { Log.Info("Memo waveform: " + ex.Message); }
    }

    async Task OpenInPlayer(Memo m, bool play, double at = 0)
    {
        var path = PathOf(m);
        if (m.Enhance)
        {
            try { path = await MemoAudio.EnhancedAsync(m, path); }
            catch (Exception ex) { Toast("Enhance isn't available for this recording: " + ex.Message); m.Enhance = false; SaveSoon(); }
            if (_expanded != m.Id) return;
        }
        _player.Speed = m.Speed;
        await _player.OpenAsync(path, play, at);
    }

    void TogglePlay(Memo m)
    {
        if (_player.Path is null) { _ = OpenInPlayer(m, true); return; }
        _player.Toggle();
    }

    void OnPlayerState()
    {
        if (_playBtn is null) return;
        bool playing = _player.IsPlaying;
        _playBtn.GlyphText = playing ? G.Pause : G.Play;
        AutomationProperties.SetName(_playBtn, playing ? "Pause" : "Play");
        OnPlayerPosition();
    }

    void OnPlayerPosition()
    {
        if (Find(_expanded) is not { } m) return;
        double pos = _player.Position, dur = _player.Duration > 0 ? _player.Duration : m.Duration;
        if (m.SkipSilence && _player.IsPlaying && !Sheets.IsOpen && Silence.SkipTarget(_quiet, pos) is { } skip && skip < dur - 0.2)
        {
            _player.Seek(skip);
            pos = skip;
        }
        if (_wave is not null) _wave.Position = pos;
        FollowWord(pos);
        if (_elapsed is not null) _elapsed.Text = MemoTime.Clock(pos);
        if (_remaining is not null) _remaining.Text = "-" + MemoTime.Clock(Math.Max(0, dur - pos));
    }

    // ───────── recording ─────────

    void BuildPanel()
    {
        _panelContent.Children.Clear();
        _live = null; _meter = null; _timer = null; _pauseBtn = null;
        if (_rec.IsRecording)
        {
            var title = Text("New Recording", 18, weight: FontWeights.SemiBold);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            _panelContent.Children.Add(title);
            _timer = Text(MemoTime.Timer(_rec.Elapsed), 34, weight: FontWeights.Light);
            _timer.FontFamily = Theme.DisplayFont;
            _timer.HorizontalAlignment = HorizontalAlignment.Center;
            _timer.Margin = new Thickness(0, 2, 0, 6);
            _panelContent.Children.Add(_timer);
            _live = new LiveWaveView { Height = 110, Margin = new Thickness(0, 0, 0, 8) };
            _live.SetColors(P.Text, RedBrush, P.Line);
            _panelContent.Children.Add(_live);
            _meter = new LevelMeter { Width = 240, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
            _meter.SetTrack(P.Line);
            AutomationProperties.SetName(_meter, "Input level");
            _panelContent.Children.Add(_meter);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var discard = IconButton(Trash, "Discard recording", Discard, 52);
            discard.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(discard);
            var stop = RecordButton(true);
            Grid.SetColumn(stop, 1);
            row.Children.Add(stop);
            _pauseBtn = IconButton(_rec.IsPaused ? Mic : G.Pause, _rec.IsPaused ? "Resume" : "Pause", PauseResume, 52);
            _pauseBtn.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(_pauseBtn, 2);
            row.Children.Add(_pauseBtn);
            _panelContent.Children.Add(row);
            var hint = Text(_rec.IsPaused ? "Paused. Tap the microphone to carry on." : "Tap the red button when you're done.", 13, sub: true);
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            hint.Margin = new Thickness(0, 8, 0, 0);
            _panelContent.Children.Add(hint);
            return;
        }
        if (_micError is MicException mx)
        {
            var box = Card(null, 16, new Thickness(14));
            box.Margin = new Thickness(0, 0, 0, 14);
            var s = new StackPanel();
            s.Children.Add(Text(mx.Problem switch
            {
                MicProblem.Denied => "Voice Memos can't use the microphone",
                MicProblem.NoMicrophone => "No microphone",
                MicProblem.InUse => "The microphone is busy",
                MicProblem.TurnedOff => Arctolite.Core.Settings.MicrophoneGate.OffMessage,
                _ => "Recording didn't start",
            }, 16, weight: FontWeights.SemiBold));
            var msg = Text(mx.Problem == MicProblem.Denied
                ? "Microphone access is off in Windows' privacy settings. Turn on “Microphone access” and “Let desktop apps access your microphone”, then try again."
                : mx.Message, 14, sub: true, wrap: true);
            msg.Margin = new Thickness(0, 4, 0, 10);
            s.Children.Add(msg);
            var buttons = new WrapPanel();
            if (mx.Problem is MicProblem.Denied or MicProblem.NoMicrophone)
            {
                var open = new GlassButton(G.Settings, mx.Problem == MicProblem.Denied ? "Open Microphone Settings" : "Open Sound Settings") { Margin = new Thickness(0, 0, 8, 8) };
                open.Click += () => OpenUri(mx.Problem == MicProblem.Denied ? "ms-settings:privacy-microphone" : "ms-settings:sound");
                buttons.Children.Add(open);
            }
            var again = new GlassButton(Mic, "Try Again") { Margin = new Thickness(0, 0, 8, 8) };
            again.Click += () => { _micError = null; StartRecording(); };
            buttons.Children.Add(again);
            s.Children.Add(buttons);
            box.Child = s;
            _panelContent.Children.Add(box);
        }
        var rb = RecordButton(false);
        rb.HorizontalAlignment = HorizontalAlignment.Center;
        _panelContent.Children.Add(rb);
    }

    /// <summary>The big round button: a red circle in a ring (record) or a red rounded square (stop), with the accent glow round it.</summary>
    FrameworkElement RecordButton(bool stop)
    {
        var inner = new Border
        {
            Background = RedBrush, Width = stop ? 30 : 58, Height = stop ? 30 : 58, CornerRadius = new CornerRadius(stop ? 7 : 29),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var ring = new Border
        {
            Width = 74, Height = 74, CornerRadius = new CornerRadius(37), BorderThickness = new Thickness(4),
            BorderBrush = P.IsLight ? new SolidColorBrush(Color.FromRgb(0xC7, 0xC7, 0xCC)) : new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)),
            Background = Brushes.Transparent, Child = inner,
        };
        AutomationProperties.SetName(ring, stop ? "Stop recording" : "Record");
        ring.ToolTip = stop ? "Stop (Ctrl+R)" : "Record (Ctrl+R)";
        Kit.Pressable(ring, () => { if (stop) _ = StopRecording(); else StartRecording(); });
        // The shared accent glow round the button (Settings › Appearance › Accent glow).
        return new GlowFrame(ring, 37) { Circle = true, VerticalAlignment = VerticalAlignment.Center };
    }

    async void StartRecording()
    {
        if (_rec.IsRecording || _busy || _deletedView) return;
        _player.Close();
        if (_expanded is not null) { _expanded = null; RebuildList(); }
        var ext = _settings.Lossless ? ".wav" : ".m4a";
        var folder = Folder;
        var name = MemoNames.FileName(DateTime.Now, ext, n => File.Exists(Path.Combine(folder, n)));
        _busy = true;
        try
        {
            await _rec.StartAsync(Path.Combine(folder, name), _settings.MicId);
            _micError = null;
            _recTick.Start();
            Arctolite.UI.Notifications.LiveActivities.Start(RecLive, "memos", "Recording", "Voice Memos", elapsedFrom: DateTime.UtcNow, alert: true,
                actions: new[] { new Arctolite.Core.Notifications.LiveAction("stop", "Stop") }, onAction: action => { if (action == "stop") _ = StopRecording(); });
        }
        catch (MicException ex)
        {
            Log.Info("Voice Memos: " + ex.Message + (ex.InnerException is { } i ? " (" + i.Message + ")" : ""));
            _micError = ex;
        }
        finally { _busy = false; }
        BuildPanel();
    }

    void PauseResume()
    {
        if (!_rec.IsRecording) return;
        if (_rec.IsPaused) _rec.Resume(); else _rec.Pause();
        var elapsed = RecElapsed;
        bool paused = _rec.IsPaused;
        Arctolite.UI.Notifications.LiveActivities.Update(RecLive, a => { a.Paused = paused; a.FrozenValue = elapsed; a.StartedUtc = DateTime.UtcNow - elapsed; a.Subtitle = paused ? "Paused" : "Voice Memos"; });
        BuildPanel();
    }

    void RecTick()
    {
        if (!_rec.IsRecording) { _recTick.Stop(); return; }
        if (_timer is not null) _timer.Text = MemoTime.Timer(_rec.Elapsed);
        if (_live is not null && _live.ActualWidth > 0) _live.SetPeaks(_rec.LastPeaks(_live.Capacity));
        if (_meter is not null) _meter.Level = _rec.IsPaused ? 0 : _level;
    }

    /// <summary>The recording's Live Activity (a red pill with its time and a Stop button).</summary>
    const string RecLive = "memos.recording";
    TimeSpan RecElapsed => TimeSpan.FromSeconds(_rec.Elapsed);

    async Task StopRecording()
    {
        if (!_rec.IsRecording || _busy) return;
        Arctolite.UI.Notifications.LiveActivities.End(RecLive);
        _busy = true;
        _recTick.Stop();
        string? open = null;
        try
        {
            var (path, seconds, peaks) = await _rec.StopAsync();
            var length = await MemoAudio.DurationOf(path);
            var now = DateTime.Now;
            var m = new Memo
            {
                File = Path.GetFileName(path), Title = MemoNames.DefaultTitle(now.AddSeconds(-seconds), now),
                Created = DateTimeOffset.Now.AddSeconds(-seconds), Duration = length > 0 ? length : seconds,
            };
            if (peaks.Length > 0) MemoAudio.SavePeaks(m, peaks);
            _data.Memos.Add(m);
            SaveData();
            open = m.Id;
            if (_settings.AutoTranscribe) QueueTranscript(m, quiet: true);
        }
        catch (Exception ex)
        {
            Log.Error("Voice Memos stop", ex);
            Toast("The recording couldn't be saved: " + ex.Message);
        }
        finally { _busy = false; }
        BuildPanel();
        if (open is not null) Expand(open);
    }

    async void Discard()
    {
        if (!_rec.IsRecording) return;
        bool wasPaused = _rec.IsPaused;
        _rec.Pause();
        if (await Sheets.Confirm("Discard this recording?", "It won't be saved.", "Discard", danger: true))
        {
            _recTick.Stop();
            _rec.Abort();
            Arctolite.UI.Notifications.LiveActivities.End(RecLive);
        }
        else if (!wasPaused) _rec.Resume();
        BuildPanel();
    }

    bool _closing;

    async void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_rec.IsRecording) return;
        // Never lose a recording: finish it, then close.
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        try
        {
            // Something else is under way (the recording still starting, stopping, a transcript): let it finish, or
            // StopRecording would return at once and Close() would run inside this Closing event (which throws).
            while (_busy) await Task.Delay(100);
            if (_rec.IsRecording) await StopRecording();
        }
        finally { _closing = false; }
        _ = Dispatcher.BeginInvoke(Close);
    }

    // ───────── actions ─────────

    void MemoMenu(Memo m, FrameworkElement anchor)
    {
        bool canTranscribe = MemoTranscriber.Available;
        ShowMenu(new List<MenuItemSpec>
        {
            new(G.Play, _expanded == m.Id ? "Close" : "Open", () => Expand(m.Id)),
            new(G.Rename, "Rename", () => Rename(m), Hint: "F2"),
            new(m.Favorite ? StarFill : Star, m.Favorite ? "Remove from Favourites" : "Favourite", () => { m.Favorite = !m.Favorite; SaveSoon(); KeepPlayingRebuild(); }),
            new(Crop, "Trim or Delete a Part…", () => Trim(m)),
            new(G.Copy, "Duplicate", () => Duplicate(m)),
            new(G.Text, m.Transcript is null ? "Transcribe" : "Transcribe Again", () => Transcribe(m), canTranscribe, Hint: canTranscribe ? null : "Needs Arctolite AI's speech engine"),
            new("-", "-", null),
            new(G.Share, "Copy the File", () => CopyFile(m)),
            new(G.Save, "Save a Copy As…", () => SaveCopy(m)),
            new(G.Folder, "Show in File Explorer", () => Reveal(PathOf(m), select: true)),
            new("-", "-", null),
            new(Trash, "Delete", () => Delete(m), Danger: true, Hint: "Del"),
        }, anchor, m.Title);
    }

    async void Rename(Memo m)
    {
        var name = await Sheets.Prompt("Rename Recording", "Name", m.Title);
        if (string.IsNullOrWhiteSpace(name)) return;
        m.Title = name.Trim();
        SaveData();
        KeepPlayingRebuild();
    }

    async void Options(Memo m)
    {
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Options", m.Title));
            var speedLabel = Ui.Text("Playback speed: " + m.Speed.ToString("0.##") + "×", 15, Theme.SubText, FontWeights.SemiBold);
            s.Children.Add(speedLabel);
            var slider = new GlassSlider(0.5, 2, m.Speed, 0.05);
            slider.SetFill(RedBrush);
            AutomationProperties.SetName(slider, "Playback speed");
            void SetSpeed(double v)
            {
                v = Math.Round(v * 20) / 20;
                speedLabel.Text = "Playback speed: " + v.ToString("0.##") + "×";
                m.Speed = v;
                if (_expanded == m.Id) _player.Speed = v;
            }
            slider.ValueChanged += SetSpeed;
            s.Children.Add(slider);
            var marks = new DockPanel { Margin = new Thickness(14, 0, 14, 0) };
            var fast = Ui.Text("2×", 12, Theme.SubText);
            DockPanel.SetDock(fast, Dock.Right);
            marks.Children.Add(fast);
            marks.Children.Add(Ui.Text("0.5×", 12, Theme.SubText));
            s.Children.Add(marks);
            var reset = new GlassButton(null, "Normal Speed") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
            reset.Click += () => { slider.Value = 1; SetSpeed(1); };
            s.Children.Add(reset);

            FrameworkElement Toggle(string title, string detail, bool on, Action<bool> set)
            {
                var d = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
                var t = new ToggleSwitch(on);
                t.Toggled += set;
                AutomationProperties.SetName(t, title);
                DockPanel.SetDock(t, Dock.Right);
                d.Children.Add(t);
                var names = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                names.Children.Add(Ui.Text(title, 16, Theme.Text));
                names.Children.Add(Ui.Text(detail, 13, Theme.SubText, wrap: true));
                d.Children.Add(names);
                return d;
            }
            double saved = _expanded == m.Id ? Silence.Saved(_quiet) : 0;
            s.Children.Add(Toggle("Skip Silence", saved > 1 ? $"Jumps over quiet parts while playing (about {MemoTime.Clock(saved)} here)." : "Jumps over quiet parts while playing.", m.SkipSilence, on => m.SkipSilence = on));
            s.Children.Add(Toggle("Enhance Recording", "Turns down background noise between words and evens out the volume.", m.Enhance, async on =>
            {
                m.Enhance = on;
                if (_expanded != m.Id) return;
                double at = _player.Position;
                bool playing = _player.IsPlaying;
                if (on) Toast("Enhancing…");
                await OpenInPlayer(m, playing, at);
            }));
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(ok));
            return s;
        }, 520);
        SaveData();
        if (_expanded == m.Id) KeepPlayingRebuild();
    }

    /// <summary>Rebuilds the list (labels changed) without interrupting playback.</summary>
    void KeepPlayingRebuild()
    {
        RebuildList();
        if (_wave is not null) { _wave.SetPeaks(_peaks, Find(_expanded)?.Duration ?? 0); OnPlayerState(); }
    }

    async void Trim(Memo m)
    {
        if (_busy || m.Deleted is not null) return;
        double duration = m.Duration;
        float[] peaks;
        try { peaks = await MemoAudio.PeaksAsync(m, PathOf(m)); }
        catch (Exception ex) { Toast("This recording can't be trimmed: " + ex.Message); return; }
        if (peaks.Length > 0) duration = Math.Max(0.1, await MemoAudio.DurationOf(PathOf(m)) is var d && d > 0 ? d : duration);
        // Trim previews through the player, from the start handle to the end handle.
        _player.Close();
        _expanded = m.Id;
        _peaks = peaks;
        RebuildList();
        await _player.OpenAsync(PathOf(m), false);
        double stopAt = double.MaxValue;
        WaveformView? tw = null;
        void OnPos()
        {
            if (tw is null) return;
            tw.Position = _player.Position;
            if (_player.IsPlaying && _player.Position >= stopAt) _player.Pause();
        }
        _player.PositionChanged += OnPos;
        int choice;
        try
        {
            choice = await Sheets.Show<int?>(done =>
            {
                var s = new StackPanel();
                s.Children.Add(SheetHost.Header("Trim", "Drag the yellow handles. Trim keeps the part between them; Delete removes it."));
                tw = new WaveformView { Height = 150 };
                tw.SetColors(Theme.Text, Theme.SubText, RedBrush);
                tw.SetPeaks(peaks, duration);
                tw.TrimMode = true;
                tw.Seek += t => _player.Seek(t);
                s.Children.Add(tw);
                var info = Ui.Text("", 14, Theme.SubText, wrap: true);
                info.Margin = new Thickness(0, 10, 0, 0);
                void Info(double a, double b) => info.Text = $"{MemoTime.Clock(a)} – {MemoTime.Clock(b)}   ·   Trim keeps {MemoTime.Clock(b - a)}   ·   Delete leaves {MemoTime.Clock(TrimMath.LengthAfterDelete(a, b, duration))}";
                Info(0, duration);
                tw.TrimChanged += Info;
                s.Children.Add(info);
                var play = new GlassButton(G.Play, "Play Selection") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
                play.Click += () =>
                {
                    if (_player.IsPlaying) { _player.Pause(); return; }
                    stopAt = tw.TrimEnd;
                    _player.Seek(tw.TrimStart);
                    _player.Play();
                };
                s.Children.Add(play);
                var cancel = new GlassButton(null, "Cancel");
                cancel.Click += () => done(0);
                var delete = new GlassButton(Trash, "Delete", danger: true);
                delete.Click += () =>
                {
                    if (TrimMath.IsValid(tw.TrimStart, tw.TrimEnd, duration) && TrimMath.LengthAfterDelete(tw.TrimStart, tw.TrimEnd, duration) >= TrimMath.MinLength) done(2);
                    else Toast("Move the handles around the part to delete.");
                };
                var trim = new GlassButton(Crop, "Trim", accent: true);
                trim.Click += () => { if (TrimMath.IsValid(tw.TrimStart, tw.TrimEnd, duration)) done(1); else Toast("Move a handle to choose the part to keep."); };
                s.Children.Add(SheetHost.Buttons(cancel, delete, trim));
                return s;
            }, 860) ?? 0;
        }
        finally { _player.PositionChanged -= OnPos; }
        double a = tw?.TrimStart ?? 0, b = tw?.TrimEnd ?? duration;
        _player.Close();
        if (choice == 0) { _expanded = null; Expand(m.Id); return; }
        int pa = Math.Clamp((int)(a * Waveform.PerSecond), 0, peaks.Length), pb = Math.Clamp((int)(b * Waveform.PerSecond), pa, peaks.Length);
        var newPeaks = choice == 1 ? TrimMath.TrimPeaks(peaks, Waveform.PerSecond, a, b) : peaks[..pa].Concat(peaks[pb..]).ToArray();
        await ApplyEdit(m, choice == 1 ? "Trimming…" : "Deleting the selection…",
            (src, dst) => choice == 1 ? MemoAudio.TrimAsync(src, dst, a, b) : MemoAudio.DeleteRangeAsync(src, dst, a, b), newPeaks);
    }

    /// <summary>
    /// Writes an edited version beside the recording, keeps the original in Recently Deleted ("before edit") so an
    /// edit can be undone, and swaps the edited file in.
    /// </summary>
    async Task ApplyEdit(Memo m, string working, Func<string, string, Task> edit, float[] newPeaks)
    {
        _busy = true;
        Toast(working);
        var src = PathOf(m);
        var tmp = Path.Combine(Path.GetDirectoryName(src)!, "~" + Path.GetFileNameWithoutExtension(src) + ".editing.m4a");
        string? backupName = null;
        try
        {
            await edit(src, tmp);
            // The original goes to Recently Deleted as its own memo.
            backupName = UniqueIn(DeletedFolder, Path.GetFileName(src));
            MoveRetry(src, Path.Combine(DeletedFolder, backupName));
            _data.Memos.Add(new Memo { File = backupName, Title = m.Title + " (before edit)", Created = m.Created, Duration = m.Duration, Deleted = DateTimeOffset.Now });
            var newName = UniqueIn(Folder, Path.ChangeExtension(Path.GetFileName(src), ".m4a"));
            MoveRetry(tmp, Path.Combine(Folder, newName));
            m.File = newName;
            MemoAudio.DropCache(m);
            var length = await MemoAudio.DurationOf(PathOf(m));
            if (length > 0) m.Duration = length;
            MemoAudio.SavePeaks(m, newPeaks);
            m.Transcript = null;
            ForgetTranscript(m);
            SaveData();
            if (_settings.AutoTranscribe) QueueTranscript(m, quiet: true);
        }
        catch (Exception ex)
        {
            Log.Error("Voice Memos edit", ex);
            try { File.Delete(tmp); } catch { }
            Toast("That didn't work: " + ex.Message);
            backupName = null;
        }
        finally { _busy = false; }
        _expanded = null;
        Expand(m.Id);
        if (backupName is { } bn) Toast("Done. The original is in Recently Deleted.", "Undo", () => UndoEdit(m, bn));
    }

    void UndoEdit(Memo m, string backupName)
    {
        var backup = _data.Memos.FirstOrDefault(x => x.Deleted is not null && x.File == backupName);
        if (backup is null) return;
        _player.Close();
        try
        {
            var edited = PathOf(m);
            var restored = UniqueIn(Folder, backupName);
            MoveRetry(Path.Combine(DeletedFolder, backupName), Path.Combine(Folder, restored));
            try { File.Delete(edited); } catch { }
            m.File = restored;
            m.Duration = backup.Duration;
            MemoAudio.DropCache(m);
            _data.Memos.Remove(backup);
            SaveData();
            _expanded = null;
            Expand(m.Id);
        }
        catch (Exception ex) { Toast("Couldn't undo: " + ex.Message); }
    }

    /// <summary>
    /// Moves a file, retrying briefly: Windows' media engine can hold a recording for a moment after the player lets go.
    /// </summary>
    static void MoveRetry(string from, string to)
    {
        for (int i = 0; ; i++)
        {
            try { File.Move(from, to); return; }
            catch (IOException) when (i < 6) { Thread.Sleep(80 * (i + 1)); }
        }
    }

    static string UniqueIn(string folder, string name)
    {
        var baseName = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        var n = name;
        for (int i = 2; File.Exists(Path.Combine(folder, n)); i++) n = $"{baseName} {i}{ext}";
        return n;
    }

    void Duplicate(Memo m)
    {
        try
        {
            var src = PathOf(m);
            var name = UniqueIn(Folder, Path.GetFileNameWithoutExtension(src) + " copy" + Path.GetExtension(src));
            File.Copy(src, Path.Combine(Folder, name));
            var copy = new Memo
            {
                File = name, Title = MemoNames.CopyTitle(m.Title, _data.Memos.Select(x => x.Title)), Created = DateTimeOffset.Now, Duration = m.Duration,
                Transcript = m.Transcript, Speed = m.Speed, SkipSilence = m.SkipSilence, Enhance = m.Enhance,
            };
            try { if (File.Exists(MemoAudio.PeaksPath(m))) File.Copy(MemoAudio.PeaksPath(m), MemoAudio.PeaksPath(copy), true); } catch { }
            MemoTranscriber.Copy(m, copy);
            _data.Memos.Add(copy);
            SaveData();
            KeepPlayingRebuild();
            Toast("Duplicated as “" + copy.Title + "”");
        }
        catch (Exception ex) { Toast("Couldn't duplicate: " + ex.Message); }
    }

    void Transcribe(Memo m) => QueueTranscript(m, quiet: false);

    void CopyFile(Memo m)
    {
        try
        {
            Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { PathOf(m) });
            Toast("Copied. Paste it into an email, a chat or a folder.");
        }
        catch (Exception ex) { Toast("Couldn't copy: " + ex.Message); }
    }

    void SaveCopy(Memo m)
    {
        var src = PathOf(m);
        var ext = Path.GetExtension(src);
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { FileName = MemoNames.SafeFileName(m.Title) + ext, Filter = $"Audio (*{ext})|*{ext}", Title = "Save a copy" };
        if (dlg.ShowDialog(this) != true) return;
        try { File.Copy(src, dlg.FileName, true); Toast("Saved"); }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }

    void Reveal(string path, bool select)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", select ? $"/select,\"{path}\"" : $"\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Toast("Couldn't open File Explorer: " + ex.Message); }
    }

    static void OpenUri(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Info("Open " + uri + ": " + ex.Message); }
    }

    void Delete(Memo m)
    {
        if (m.Deleted is not null) return;
        if (_expanded == m.Id) { _player.Close(); _expanded = null; }
        try
        {
            var src = PathOf(m);
            var name = UniqueIn(DeletedFolder, Path.GetFileName(src));
            MoveRetry(src, Path.Combine(DeletedFolder, name));
            m.File = name;
            m.Deleted = DateTimeOffset.Now;
            SaveData();
            RebuildList();
            Toast("Moved to Recently Deleted", "Undo", () => Recover(m));
        }
        catch (Exception ex) { Toast("Couldn't delete: " + ex.Message); }
    }

    void Recover(Memo m)
    {
        if (m.Deleted is null) return;
        try
        {
            var src = PathOf(m);
            var name = UniqueIn(Folder, Path.GetFileName(src));
            MoveRetry(src, Path.Combine(Folder, name));
            m.File = name;
            m.Deleted = null;
            SaveData();
            RebuildList();
        }
        catch (Exception ex) { Toast("Couldn't recover: " + ex.Message); }
    }

    void DeletedMenu(Memo m, FrameworkElement anchor) => ShowMenu(new List<MenuItemSpec>
    {
        new(Undo, "Recover", () => Recover(m)),
        new(Trash, "Delete Forever", () => DeleteForever(new[] { m }), Danger: true),
    }, anchor, m.Title + " · " + RecentlyDeleted.Label(m, DateTimeOffset.Now) + " left");

    void RecoverAll()
    {
        foreach (var m in _data.Memos.Where(x => x.Deleted is not null).ToList()) Recover(m);
    }

    void DeleteAllForever() => DeleteForever(_data.Memos.Where(x => x.Deleted is not null).ToList());

    async void DeleteForever(IReadOnlyList<Memo> memos)
    {
        if (memos.Count == 0) return;
        if (!await Sheets.Confirm(memos.Count == 1 ? "Delete “" + memos[0].Title + "” forever?" : $"Delete {memos.Count} recordings forever?", "This can't be undone.", "Delete", danger: true)) return;
        foreach (var m in memos)
        {
            try { File.Delete(PathOf(m)); } catch { }
            MemoAudio.DropCache(m);
            MemoTranscriber.Delete(m);
            ForgetTranscript(m);
            _data.Memos.Remove(m);
        }
        SaveData();
        RebuildList();
    }

    // ───────── import and settings ─────────

    void ImportPick()
    {
        var exts = string.Join(";", AudioExts.Select(e => "*" + e));
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = $"Audio ({exts})|{exts}|All files|*.*", Multiselect = true, Title = "Import audio" };
        if (dlg.ShowDialog(this) != true) return;
        foreach (var f in dlg.FileNames) Import(f);
    }

    /// <summary>Copies an audio file into the recordings folder as a new memo (one already there just opens).</summary>
    public async void Import(string path)
    {
        if (_rec.IsRecording || !File.Exists(path) || !AudioExts.Contains(Path.GetExtension(path).ToLowerInvariant())) return;
        try
        {
            if (_deletedView) ShowDeleted(false);
            if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(Folder), StringComparison.OrdinalIgnoreCase)
                && _data.Memos.FirstOrDefault(x => x.Deleted is null && string.Equals(x.File, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)) is { } existing)
            {
                _expanded = null;
                Expand(existing.Id);
                return;
            }
            var name = UniqueIn(Folder, Path.GetFileName(path));
            File.Copy(path, Path.Combine(Folder, name));
            var m = new Memo { File = name, Title = Path.GetFileNameWithoutExtension(path), Created = DateTimeOffset.Now, Duration = await MemoAudio.DurationOf(Path.Combine(Folder, name)) };
            _data.Memos.Add(m);
            SaveData();
            if (_settings.AutoTranscribe) QueueTranscript(m, quiet: true);
            _expanded = null;
            Expand(m.Id);
        }
        catch (Exception ex) { Toast("Couldn't import: " + ex.Message); }
    }

    async void ShowSettings()
    {
        var mics = await MemoRecorder.ListAsync();
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Voice Memos Settings"));
            s.Children.Add(Ui.Text("Look", 15, Theme.SubText, FontWeights.SemiBold));
            var look = new LookChooser(_settings.Look);
            look.Chosen += l => { _settings.Look = l; SetLook(_settings.Look); SaveSettings(); };
            s.Children.Add(look);

            TextBlock Head(string t)
            {
                var h = Ui.Text(t, 15, Theme.SubText, FontWeights.SemiBold);
                h.Margin = new Thickness(0, 18, 0, 6);
                return h;
            }
            s.Children.Add(Head("Microphone"));
            var names = new List<string> { "Windows default" };
            names.AddRange(mics.Select(m => m.Name + (m.IsDefault ? " (default)" : "")));
            int sel = _settings.MicId is { } id ? Math.Max(0, mics.FindIndex(m => m.Id == id) + 1) : 0;
            var micChips = new ChoiceChips(names, sel);
            micChips.SelectionChanged += i => { _settings.MicId = i <= 0 ? null : mics[i - 1].Id; SaveSettings(); };
            s.Children.Add(micChips);
            if (mics.Count == 0) s.Children.Add(Ui.Text("No microphone found.", 13, Theme.SubText));

            s.Children.Add(Head("Audio quality"));
            var q = new ChoiceChips(new[] { "Compressed (AAC, .m4a)", "Lossless (WAV)" }, _settings.Lossless ? 1 : 0);
            q.SelectionChanged += i => { _settings.Lossless = i == 1; SaveSettings(); };
            s.Children.Add(q);
            s.Children.Add(Ui.Text("Lossless files are about ten times bigger. Trimmed and edited recordings are saved as .m4a.", 13, Theme.SubText, wrap: true));

            TranscriptSettings(s, Head);

            s.Children.Add(Head("Recordings folder"));
            var folderText = Ui.Text(Folder, 14, Theme.Text, wrap: true);
            s.Children.Add(folderText);
            var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            var change = new GlassButton(G.Folder, "Change…") { Margin = new Thickness(0, 0, 8, 0) };
            change.Click += () =>
            {
                var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "Keep recordings in" };
                if (dlg.ShowDialog(this) != true) return;
                MoveFolder(dlg.FolderName);
                folderText.Text = Folder;
            };
            row.Children.Add(change);
            var open = new GlassButton(G.Open, "Open");
            open.Click += () => Reveal(Folder, select: false);
            row.Children.Add(open);
            s.Children.Add(row);
            var note = Ui.Text("Changing the folder moves your recordings there. Their details are kept in the app's data folder.", 13, Theme.SubText, wrap: true);
            note.Margin = new Thickness(0, 6, 0, 0);
            s.Children.Add(note);

            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(ok));
            return Kit.Scroller(s);
        }, 580);
    }

    void MoveFolder(string target)
    {
        var old = Folder;
        if (string.Equals(Path.GetFullPath(old).TrimEnd('\\'), Path.GetFullPath(target).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
        _player.Close();
        _expanded = null;
        int moved = 0, failed = 0;
        foreach (var m in _data.Memos.Where(x => x.Deleted is null && !Path.IsPathRooted(x.File)))
        {
            try
            {
                var name = UniqueIn(target, m.File);
                MoveRetry(Path.Combine(old, m.File), Path.Combine(target, name));
                m.File = name;
                moved++;
            }
            catch (Exception ex) { failed++; Log.Info("Move memo: " + ex.Message); m.File = Path.Combine(old, m.File); }
        }
        _settings.Folder = target;
        SaveSettings();
        SaveData();
        RebuildList();
        Toast(failed == 0 ? $"Moved {moved} recording{(moved == 1 ? "" : "s")}." : $"Moved {moved}; {failed} stayed in the old folder.");
    }

    // ───────── keyboard ─────────

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool typing = Keyboard.FocusedElement is TextBox;
        if (ctrl && key == Key.R) { if (_rec.IsRecording) _ = StopRecording(); else StartRecording(); e.Handled = true; return; }
        if (ctrl && key == Key.F) { _search.Box.Focus(); e.Handled = true; return; }
        if (typing) return;
        var m = Find(_expanded);
        bool onWave = Keyboard.FocusedElement is WaveformView;
        if (key == Key.Space && _rec.IsRecording) { PauseResume(); e.Handled = true; }
        else if (key == Key.Space && m is not null) { TogglePlay(m); e.Handled = true; }
        else if (key == Key.Delete && m is not null) { Delete(m); e.Handled = true; }
        else if (key == Key.F2 && m is not null) { Rename(m); e.Handled = true; }
        else if (key == Key.Escape && m is not null) { Expand(null); e.Handled = true; }
        else if (key == Key.Left && m is not null && !onWave) { _player.Seek(Math.Max(0, _player.Position - 15)); e.Handled = true; }
        else if (key == Key.Right && m is not null && !onWave) { _player.Seek(_player.Position + 15); e.Handled = true; }
        else if (key == Key.Back && _deletedView) { ShowDeleted(false); e.Handled = true; }
    }
}
