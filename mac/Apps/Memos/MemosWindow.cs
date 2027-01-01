using System.Diagnostics;
using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Memos;

/// <summary>Arctolite Voice Memos: one window (an audio file is imported).</summary>
public static class MemosApp { public static ArctoliteAppInfo Info => ArctoliteApps.Get("memos"); }

/// <summary>Voice Memos' settings (settings.json): look, microphone, quality and where recordings are kept.</summary>
public sealed class MemoSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>The recordings folder (null: Documents/Arctolite Voice Memos).</summary>
    public string? Folder { get; set; }
    /// <summary>The microphone (null: macOS' choice).</summary>
    public string? MicId { get; set; }
    /// <summary>Record lossless WAV instead of AAC (.m4a).</summary>
    public bool Lossless { get; set; }
    /// <summary>Transcribe every new recording (and imported audio) by itself, on this Mac. Off by default.</summary>
    public bool AutoTranscribe { get; set; }
    /// <summary>It was offered once (below the first recording), and turned on or not.</summary>
    public bool AskedTranscribe { get; set; }
    /// <summary>The language that's spoken (null: the Mac's).</summary>
    public string? Language { get; set; }
    /// <summary>Show the words while recording (once speech recognition is allowed).</summary>
    public bool LiveWords { get; set; } = true;
    /// <summary>Two channels, when the microphone has them.</summary>
    public bool Stereo { get; set; }
    /// <summary>How the list is sorted: 0 newest first, 1 by name, 2 longest first.</summary>
    public int Sort { get; set; }
    /// <summary>Recording from the menu bar, and its keys.</summary>
    public bool MenuBar { get; set; }
    public int RecordKey { get; set; } public int RecordMods { get; set; } public string RecordKeyName { get; set; } = "";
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
    const string Mic = "sf:mic.fill", Trash = "sf:trash", Crop = "sf:scissors", Star = "sf:star", StarFill = "sf:star.fill", Undo = "sf:gobackward.15", Redo = "sf:goforward.15", Flag = "sf:flag.fill", Out = "sf:square.and.arrow.down", CheckMark = "sf:checkmark.circle", Recovers = "sf:arrow.uturn.backward";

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
    readonly WindowSight _sight;
    internal MemoPlayer Player => _player; internal MemoRecorder Recorder => _rec; internal MemoData Data => _data; internal WindowSight Sight => _sight; internal WaveformView? Wave => _wave; internal bool RecordingDrawn => _recTick.IsEnabled; internal WaveformView? TrimWave; internal MemoSettings Settings => _settings;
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
    bool _busy; Control? _card;

    // The recording panel's live parts.
    LiveWaveView? _live;
    LevelMeter? _meter;
    TextBlock? _timer;
    GlassButton? _pauseBtn;

    public MemosWindow(string? arg) : base(MemosApp.Info, AppHost.Load<MemoSettings>(MemosApp.Info).Look, 760, 860)
    {
        _settings = AppHost.Load<MemoSettings>(App);
        _data = AppHost.Load<MemoData>(App, "memos.json");
        _pendingArg = arg; MemoTranscriber.Chosen = _settings.Language;
        TitleText.Text = "All Recordings";

        // Messages appear above the record button and what's with it.
        _panel.PropertyChanged += (_, e) => { if (e.Property == BoundsProperty || e.Property == IsVisibleProperty) Toasts.Margin = new Thickness(0, 0, 0, _panel.IsVisible ? _panel.Bounds.Height - 14 : 0); };
        _back = IconButton(G.Back, "Back", () => ShowDeleted(false));
        _back.Visibility = Visibility.Collapsed;
        _back.Margin = new Thickness(-10, 0, 8, 0);
        Leading.Children.Add(_back);
        AddAction("sf:arrow.up.trash", "Recently Deleted", () => ShowDeleted(!_deletedView));
        GlassButton? more = null;
        more = AddAction(G.More, "More", () => ShowMenu(new List<MenuItemSpec>
        {
            new(G.Import, "Import Audio…", ImportPick),
            new(G.Folder, "Show Recordings in Finder", () => Mac.OpenFile(Folder)),
            new("-", "-", null),
            new(CheckMark, "Select Several…", () => StartPick(null)),
            new("sf:arrow.up.arrow.down", "Sort: " + SortNames[Math.Clamp(_settings.Sort, 0, 2)], () => ShowMenu(SortNames.Select((n, i) => new MenuItemSpec(_settings.Sort == i ? G.Check : "", n, () => { _settings.Sort = i; SaveSettings(); KeepPlayingRebuild(); })).ToList(), more, "Sort the list")),
            new("-", "-", null),
            new(G.Settings, "Settings…", ShowSettings),
        }, more));

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _search.Margin = new Thickness(20, 0, 20, 10);
        _search.Box.TextChanged += (_, _) => KeepPlayingRebuild();
        var top = new DockPanel();
        DockPanel.SetDock(_search, Dock.Top);
        top.Children.Add(_search); DockPanel.SetDock(_folderRow, Dock.Top); top.Children.Add(_folderRow);
        _scroll = Kit.Scroller(_list);
        top.Children.Add(_scroll);
        grid.Children.Add(top);
        _panel.Child = _panelContent;
        Grid.SetRow(_panel, 1);
        grid.Children.Add(_panel);
        Body.Children.Add(grid);

        _rec.Level += l => _level = (float)l;
        _rec.Said += t => Dispatcher.UIThread.Post(() => Hear(t));
        _rec.Failed += msg => Dispatcher.UIThread.Post(async () => { if (!_rec.IsRecording) return; await StopRecording(); Toast(msg + " What was recorded until then is kept."); if (Linger.Hidden) Mac.Notify("The recording stopped", msg + " What was recorded until then is kept."); });
        _recTick.Tick += (_, _) => RecTick();
        // The recording's timer and waveform aren't drawn, and the playhead not moved, while nobody can see them.
        _sight = new WindowSight(this);
        _sight.Changed += () => { _player.Seen = _sight.Seen; if (_rec.IsRecording && _sight.Seen && !_rec.IsPaused) { RecTick(); _recTick.Start(); } else _recTick.Stop(); };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveData(); };
        _player.StateChanged += OnPlayerState;
        _player.PositionChanged += OnPlayerPosition;
        _player.Ended += () => { if (_wave is not null && _player.Duration > 0) _wave.Position = _player.Duration; };
        _player.Error += msg => Toast(msg);

        InitNow();

        LookChanged += () => { Recolor(); KeepPlayingRebuild(); BuildPanel(); };
        Recolor();
        this.OnPreviewKeyDown(OnKey);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = DragDropEffects.Copy);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            var files = e.DataTransfer.TryGetFiles()?.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().ToList();
            if (files is { Count: > 0 }) { e.Handled = true; ImportAll(files); }
        });
        Opened += async (_, _) => await Start();
        // Quit from the menu bar while the window is away: what's recorded is finished (and becomes a memo at the next start).
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IControlledApplicationLifetime life) life.Exit += (_, _) => _rec.Dispose();
        Closing += OnClosing;
        // Recording from the menu bar goes on without the window.
        Linger.Wire(this, () => _settings.MenuBar && !_quit, MenuRecord.Status, () => _player.Close());
        Closed += (_, _) =>
        {
            MenuRecord.End(); _transcribeCts.Cancel();
            _recTick.Stop();
            _player.Dispose(); _now.Clear();
            _rec.Dispose();
            _saveTimer.Stop();
            if (_ready) SaveData();
        };
    }

    /// <summary>The app's own menus in the menu bar.</summary>
    internal void FillMenuBar(NativeMenu bar)
    {
        void Add(string title, params (string Text, Action? Do, Key? Key)[] items)
        {
            var m = new NativeMenu();
            foreach (var (text, act, key) in items) { if (act is null) { m.Items.Add(new NativeMenuItemSeparator()); continue; } var i = new NativeMenuItem(text); if (key is { } k) i.Gesture = new KeyGesture(k, KeyModifiers.Meta); i.Click += (_, _) => { if (!Sheets.IsOpen) act(); }; m.Items.Add(i); }
            bar.Items.Add(new NativeMenuItem(title) { Menu = m });
        }
        void On(Action<Memo> f) { if (Find(_expanded) is { } m) f(m); else Toast("Open a recording first."); }
        Add("File", ("Record or Stop", RecordOrStop, Key.R), ("-", null, null), ("Import Audio…", ImportPick, Key.O), ("Save a Copy As…", () => On(SaveCopy), Key.S), ("Export…", () => On(m => Export([m])), Key.E), ("Share…", () => On(m => Share([m], this)), null), ("-", null, null), ("Show Recordings in Finder", () => Mac.OpenFile(Folder), null));
        Add("Recording", ("Play or Pause", () => On(TogglePlay), null), ("Options…", () => On(Options), null), ("Add a Marker", AddMarker, null), ("-", null, null), ("Record More at the End", () => On(m => RecordInto(m, null)), null), ("Record Over from Here", () => On(m => RecordInto(m, _player.Position)), null), ("Trim or Delete a Part…", () => On(Trim), Key.T), ("Split Here", () => On(Split), null), ("-", null, null), ("Rename…", () => On(Rename), null), ("Move to Folder…", () => On(m => MoveMenu([m], this)), null), ("Duplicate", () => On(Duplicate), Key.D), ("Transcribe", () => On(Transcribe), null), ("-", null, null), ("Delete", () => On(Delete), null));
        Add("View", ("All Recordings", () => ShowDeleted(false), Key.D1), ("Recently Deleted", () => ShowDeleted(true), Key.D2), ("-", null, null), ("Search", () => _search.Box.Focus(), Key.F));
    }
    internal void RecordOrStop() { if (_rec.IsRecording) _ = StopRecording(); else StartRecording(); }

    // ───────── data ─────────

    /// <summary>Where recordings are kept (Documents/Arctolite Voice Memos unless changed in Settings).</summary>
    string Folder => string.IsNullOrWhiteSpace(_settings.Folder) ? Path.Combine(Storage.UserFolder("Documents"), "Arctolite Voice Memos") : _settings.Folder!;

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

    static readonly string[] AudioExts = [".m4a", ".wav", ".mp3", ".aac", ".flac", ".aif", ".aiff", ".aifc", ".caf", ".m4b", ".ac3", ".3gp", ".amr", ".ogg", ".oga", ".opus"];
    /// <summary>What Apple's player can't open itself: turned into .m4a when it's imported.</summary>
    static readonly string[] Converted = [".ogg", ".oga", ".opus"];
    bool _ready, _waiting;
    /// <summary>macOS doesn't let the app into the recordings folder.</summary>
    string? _folderError;

    async Task Start()
    {
        // The first look into Documents may have to wait for macOS' question: say so when it takes longer than a moment.
        var folder = Folder; var look = Task.Run(() => { Directory.CreateDirectory(folder); return Directory.GetFiles(folder); }); List<string>? there = null;
        if (await Task.WhenAny(look, Task.Delay(700)) != look) { _waiting = true; RebuildList(); }
        try { there = (await look).ToList(); _folderError = null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info("Voice Memos folder: " + ex.Message); _folderError = _settings.Folder is null ? "macOS doesn't let Voice Memos into Documents, where your recordings are kept. Turn it on in System Settings › Privacy & Security › Files and Folders. Until then new recordings are kept in the app's own folder." : "The recordings folder can't be reached (" + ex.Message.TrimEnd('.') + "). New recordings are kept in the app's own folder."; }
        _waiting = false;
        await Task.Run(MemoShare.Tidy);
        // Recently Deleted: anything older than 30 days goes to the Trash.
        foreach (var m in RecentlyDeleted.Purge(_data.Memos, DateTimeOffset.Now)) { var gone = PathOf(m); await Task.Run(() => { if (File.Exists(gone)) Mac.Trash(gone, out _); }); MemoAudio.DropCache(m); MemoTranscriber.Delete(m); }
        // Recordings whose file was removed outside the app are dropped; audio files put in the folder by hand are added. Only
        // when the folder could be read: one on a drive that isn't plugged in mustn't wipe every title and transcript.
        if (there is not null)
        {
            // (a file iCloud keeps elsewhere for now is there as ".name.icloud")
            var names = there.Select(Path.GetFileName).OfType<string>().Select(n => n.StartsWith('.') && n.EndsWith(".icloud") ? n[1..^7] : n).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _data.Memos.RemoveAll(m => m.Deleted is null && !Path.IsPathRooted(m.File) && !names.Contains(m.File));
            var known = _data.Memos.Where(m => m.Deleted is null).Select(m => Path.GetFileName(m.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in there)
            {
                var name = Path.GetFileName(f);
                if (name.StartsWith('.') || name.StartsWith('~') || known.Contains(name) || !AudioExts.Contains(Path.GetExtension(f).ToLowerInvariant())) continue;
                if (await MemoAudio.DurationOf(f) is > 0 and var length) _data.Memos.Add(new Memo { File = name, Title = Path.GetFileNameWithoutExtension(f), Created = File.GetCreationTime(f), Duration = length });
            }
        }
        _data.Memos.RemoveAll(m => (m.Deleted is not null || Path.IsPathRooted(m.File)) && !File.Exists(PathOf(m)));
        // Recordings that were cut short (the app or the Mac went down) are finished now.
        int saved = 0; string? last = null;
        foreach (var f in await Task.Run(MemoRecorder.Left))
        {
            var length = await MemoAudio.DurationOf(f); if (length < 0.3) { if (new FileInfo(f).Length < 30000) File.Delete(f); continue; }
            try { var began = File.GetCreationTime(f); var m = await Keep(f, length, null, began, null); m.Title += " (recovered)"; saved++; last = m.Id; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Voice Memos recover: " + ex.Message); }
        }
        _ready = true;
        SaveData();
        RebuildList();
        BuildPanel();
        MenuRecord.Apply(this);
        if (saved > 0) { Toast(saved == 1 ? "A recording that was cut short is back." : $"{saved} recordings that were cut short are back."); if (last is not null) Expand(last); }
        if (_pendingArg is { } a) { _pendingArg = null; Import(a); }
    }

    /// <summary>
    /// A recording as it was written (.wav) becomes a memo in the recordings folder: as .m4a, or as it is (Lossless; or when it
    /// can't be converted, on a full disk say). The .wav only goes once that's done.
    /// </summary>
    async Task<Memo> Keep(string wav, double seconds, float[]? peaks, DateTime began, List<double>? marks)
    {
        bool lossless = _settings.Lossless; var folder = Folder;
        var (file, length) = await Task.Run(() =>
        {
            foreach (var to in new[] { folder, OwnFolder })
                try
                {
                    Directory.CreateDirectory(to); string name;
                    if (!lossless)
                    {
                        name = MemoNames.FileName(began, ".m4a", n => File.Exists(Path.Combine(to, n)));
                        try { Mem.Join([(wav, 0, 0)], Path.Combine(to, name), SoundKind.M4a, "", null, null, default); if (Mem.mem_length(Path.Combine(to, name)) is var l && Mem.Reads(Path.Combine(to, name), Mem.mem_length(wav)) is null) { File.Delete(wav); return (to == folder ? name : Path.Combine(to, name), l); } File.Delete(Path.Combine(to, name)); }
                        catch (IOException ex) { Log.Warn("Voice Memos convert: " + ex.Message); }
                    }
                    name = MemoNames.FileName(began, ".wav", n => File.Exists(Path.Combine(to, n))); File.Move(wav, Path.Combine(to, name)); return (to == folder ? name : Path.Combine(to, name), Mem.mem_length(Path.Combine(to, name)));
                }
                catch (Exception ex) when (to == folder && ex is IOException or UnauthorizedAccessException) { Log.Warn("Voice Memos folder: " + ex.Message); }
            throw new IOException("It stays in the app's folder and is tried again at the next start.");
        });
        var m = new Memo { File = file, Title = MemoNames.DefaultTitle(began, DateTime.Now), Created = began, Duration = length > 0 ? length : seconds, Folder = InFolder, Markers = marks is { Count: > 0 } ? marks.Select(t => new MemoMarker { At = t }).ToList() : null };
        if (peaks is { Length: > 0 }) MemoAudio.SavePeaks(m, peaks);
        _data.Memos.Add(m); SaveData(); return m;
    }
    /// <summary>The app's own folder, for when the recordings folder can't be used.</summary>
    string OwnFolder => Path.Combine(AppHost.DataDir(App), "Recordings");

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
        _deletedView = on; _picked = null;
        _player.Close();
        _expanded = null;
        NameTitle();
        _back.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _panel.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        BuildPanel(); RebuildList();
    }

    IEnumerable<Memo> Visible()
    {
        var q = _search.Text.Trim();
        var list = _data.Memos.Where(m => (m.Deleted is not null) == _deletedView);
        if (q.Length > 0) list = list.Where(m => m.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) || (m.Transcript?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false) || m.Markers?.Any(k => k.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)) == true);
        if (_deletedView) return list.OrderByDescending(m => m.Deleted);
        list = list.Where(InPlace); return _settings.Sort switch { 1 => list.OrderBy(m => m.Title, StringComparer.CurrentCultureIgnoreCase), 2 => list.OrderByDescending(m => m.Duration), _ => list.OrderByDescending(m => m.Created) };
    }

    void RebuildList()
    {
        double offset = _scroll.Offset.Y; BuildFolders();
        _list.Children.Clear(); _markerRow = null;
        _wave = null; _elapsed = _remaining = null; _playBtn = null;
        var memos = Visible().ToList();
        if (_deletedView && memos.Count > 0)
        {
            var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            var rec = Kit.Pill(P, Recovers, "Recover All", Red, RecoverAll);
            rec.Margin = new Thickness(0, 0, 10, 0);
            var del = Kit.Pill(P, Trash, "Delete All", Red, DeleteAllForever);
            bar.Children.Add(rec);
            bar.Children.Add(del);
            _list.Children.Add(bar);
            var hint = Text("After 30 days recordings go to the Trash.", 14, sub: true, wrap: true);
            hint.Margin = new Thickness(2, 0, 0, 10);
            _list.Children.Add(hint);
        }
        if (_folderError is { } trouble && !_deletedView)
        {
            var box = Card(null, 16, new Thickness(14)); box.Margin = new Thickness(0, 0, 0, 12); var b = new StackPanel(); b.Children.Add(Text(trouble, 14, wrap: true));
            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }; var set = new GlassButton(G.Settings, "Open System Settings") { Margin = new Thickness(0, 0, 8, 0) }; set.Click += () => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_FilesAndFolders"); if (_settings.Folder is null) row.Children.Add(set);
            var again = new GlassButton(G.Refresh, "Try Again"); again.Click += () => _ = Start(); row.Children.Add(again); b.Children.Add(row); box.Child = b; _list.Children.Add(box);
        }
        if (memos.Count == 0) { _list.Children.Add(Empty()); return; }
        foreach (var m in memos) _list.Children.Add(m.Id == _expanded && !_deletedView && _picked is null ? ExpandedRow(m) : Row(m));
        _scroll.Offset = new Vector(0, offset);
    }

    FrameworkElement Empty()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24, 80, 24, 24), MaxWidth = 420 };
        var icon = Ui.Icon(_deletedView ? Trash : Mic, 54, _deletedView ? P.SubText : RedBrush);
        s.Children.Add(icon);
        var h = Text(_waiting ? "Looking for your recordings…" : _search.Text.Length > 0 ? "No Results" : _deletedView ? "No Recently Deleted Recordings" : _place == "*" ? "No Favourites Yet" : _place is not null ? "Nothing in This Folder" : "No Recordings", 22, weight: FontWeights.Bold);
        h.HorizontalAlignment = HorizontalAlignment.Center;
        h.Margin = new Thickness(0, 16, 0, 6);
        s.Children.Add(h);
        if (!_deletedView && _search.Text.Length == 0)
        {
            var t = Text(_waiting ? "If macOS asks whether Voice Memos may use Documents, click Allow: recordings are kept there." : _place == "*" ? "Choose Favourite in a recording's menu, or swipe it to the right." : _place is not null ? "What you record now goes in here. Others get here with “Move to Folder…” in their menu." : "Click the red button to record.", 16, sub: true, wrap: true);
            t.TextAlignment = TextAlignment.Center;
            s.Children.Add(t);
        }
        return s;
    }

    Border Separator() => new() { Height = 1, Background = P.Line, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };

    Control Row(Memo m)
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
        line.Children.Add(Text(_deletedView ? RecentlyDeleted.Label(m, DateTimeOffset.Now) : MemoTime.ListDate(m.Created.LocalDateTime, DateTime.Now) + (m.Folder is { } inside && _place != inside ? "  ·  " + inside : ""), 14, sub: true));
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
        names.Margin = new Thickness(4, 10, 48, 10);
        g.Children.Add(names);
        GlassButton? rowMore = null;
        rowMore = IconButton(G.More, "More for “" + m.Title + "”", () => { if (_deletedView) DeletedMenu(m, rowMore!); else MemoMenu(m, rowMore!); }, 40);
        rowMore.HorizontalAlignment = HorizontalAlignment.Right;
        rowMore.Margin = new Thickness(0);
        rowMore.Opacity = 0.7;
        if (_picked is null) g.Children.Add(rowMore); else { bool on = _picked.Contains(m.Id); var tick = Ui.Icon(on ? "sf:checkmark.circle.fill" : "sf:circle", 22, on ? RedBrush : P.SubText); tick.HorizontalAlignment = HorizontalAlignment.Right; tick.VerticalAlignment = VerticalAlignment.Center; tick.Margin = new Thickness(0, 0, 9, 0); g.Children.Add(tick); }
        g.Children.Add(Separator());
        AutomationProperties.SetName(g, m.Title + ", " + MemoTime.Clock(m.Duration));
        if (_picked is { } picked) { AutomationProperties.SetItemStatus(g, picked.Contains(m.Id) ? "Selected" : ""); Kit.Pressable(g, () => { if (!picked.Remove(m.Id)) picked.Add(m.Id); RebuildList(); BuildPanel(); }); return CanDrag(g, m); }
        if (_deletedView) Kit.Pressable(g, () => DeletedMenu(m, g), () => DeletedMenu(m, g));
        else Kit.Pressable(g, () => OpenFound(m), () => MemoMenu(m, g));
        // Swiped right: favourite (or recovered). Left: deleted. The menu has the same.
        if (_deletedView) return new SwipeRow(g, P.Background, new(Recovers, "Recover", Color.FromRgb(0x0A, 0x84, 0xFF), () => Recover(m)), null);
        g.ToolTip = "Click to open. Drag it up or down and out of the window for a copy in Finder or Mail"; return CanDrag(new SwipeRow(g, P.Background, new(m.Favorite ? Star : StarFill, m.Favorite ? "Unfavourite" : "Favourite", Color.FromRgb(0xD9, 0x82, 0x00), () => { m.Favorite = !m.Favorite; SaveSoon(); RebuildList(); }), new(Trash, "Delete", Red, () => Delete(m))), m);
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
        title.ToolTip = "Click to rename, or drag it out for a copy in Finder or Mail";
        Kit.Pressable(title, () => Rename(m));
        names.Children.Add(title);
        var when = Text(m.Created.LocalDateTime.ToString("f"), 14, sub: true);
        Kit.Pressable(when, () => Expand(null));
        names.Children.Add(when);
        CanDrag(names, m, true); head.Children.Add(names);
        s.Children.Add(head);

        _wave = new WaveformView { Height = 72, Margin = new Thickness(0, 14, 0, 6) };
        _wave.SetColors(P.Text, P.SubText, RedBrush);
        _wave.SetPeaks(_peaks, m.Duration);
        _wave.Seek += t => _player.Seek(t); _wave.Marks = m.Markers?.Select(k => k.At).ToList() ?? [];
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
        var options = IconButton("sf:slider.horizontal.3", "Options: speed, skip silence, enhance", () => Options(m), 48);
        options.SetForeground(RedBrush);
        options.Margin = new Thickness(0);
        var mark = IconButton(Flag, "Add a marker here (M)", AddMarker, 48); mark.SetForeground(RedBrush); mark.Margin = new Thickness(0); AutomationProperties.SetName(mark, "Add a marker");
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; left.Children.Add(options); left.Children.Add(mark); controls.Children.Add(left);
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
        var share = IconButton(G.Share, "Share", () => Share([m], del), 48); share.SetForeground(RedBrush); share.Margin = new Thickness(0);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; right.Children.Add(share); right.Children.Add(del); Grid.SetColumn(right, 2);
        controls.Children.Add(right);
        s.Children.Add(controls);
        _markerRow = new WrapPanel(); s.Children.Add(_markerRow); FillMarkers(m);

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
        if (OfferTranscripts(m) is { } offer) s.Children.Add(offer);
        if (TranscriptPart(m) is { } part) s.Children.Add(part);
        else if (m.Transcript is { Length: > 0 } tr)
        {
            var label = Text("Transcript", 13, sub: true, weight: FontWeights.SemiBold);
            label.Margin = new Thickness(0, 14, 0, 0);
            s.Children.Add(label);
            s.Children.Add(new ScrollViewer { MaxHeight = 220, Margin = new Thickness(0, 4, 0, 0), Content = new SelectableTextBlock { Text = tr, TextWrapping = TextWrapping.Wrap, Foreground = P.Text, FontFamily = Skin.UiFont, FontSize = 15 } });
        }
        card.Child = s; _card = card;
        Dispatcher.BeginInvoke(OnPlayerState);
        return card;
    }

    FrameworkElement SkipButton(bool back, Action act)
    {
        return IconButton(back ? Undo : Redo, back ? "Back 15 seconds" : "Forward 15 seconds", act, 52);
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
        // Scrolled so that its buttons can be seen, in a small window too.
        Dispatcher.UIThread.Post(() => { if (_card is not { } c || _expanded != id || c.TranslatePoint(default, _list) is not { } p) return; double top = p.Y - 4, end = p.Y + c.Bounds.Height + 12, seen = _scroll.Viewport.Height, at = _scroll.Offset.Y; if (top < at || end - top > seen) at = top; else if (end > at + seen) at = end - seen; _scroll.Offset = new Vector(0, Math.Max(0, at)); }, DispatcherPriority.Background);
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
        _player.Skips = m.SkipSilence;
        _player.Open(path, play, at);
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
        _said = null; MenuRecord.Status(); if (_picked is not null) { PickPanel(); return; }
        if (_rec.IsRecording)
        {
            var title = Text(_onto is { } o ? (o.At is { } from ? $"Recording over “{o.Memo.Title}” from {MemoTime.Clock(from)}" : $"Adding to “{o.Memo.Title}”") : "New Recording", 18, weight: FontWeights.SemiBold); title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.HorizontalAlignment = HorizontalAlignment.Center;
            _panelContent.Children.Add(title);
            _timer = Text(MemoTime.Timer(_rec.Elapsed), 34, weight: FontWeights.Light);
            _timer.FontFamily = Skin.DisplayFont;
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
            if (_rec.Listens) { _said = Text(_heard, 15, wrap: true); _said.TextAlignment = TextAlignment.Center; AutomationProperties.SetName(_said, "What is being said"); _saidScroll = Kit.Scroller(_said); _saidScroll.Height = 44; _saidScroll.Margin = new Thickness(10, -4, 10, 10); _panelContent.Children.Add(_saidScroll); Dispatcher.UIThread.Post(() => _saidScroll?.ScrollToEnd()); }
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var discard = IconButton(Trash, "Discard recording", Discard, 52);
            discard.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(discard);
            var stop = RecordButton(true);
            stop.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(stop, 1);
            row.Children.Add(stop);
            _pauseBtn = IconButton(_rec.IsPaused ? Mic : G.Pause, _rec.IsPaused ? "Resume" : "Pause", PauseResume, 52);
            var flag = IconButton(Flag, "Add a marker (M)", AddMarker, 52); AutomationProperties.SetName(flag, "Add a marker");
            var side = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; side.Children.Add(flag); side.Children.Add(_pauseBtn); Grid.SetColumn(side, 2);
            row.Children.Add(side);
            _panelContent.Children.Add(row);
            var hint = Text(_rec.IsPaused ? "Paused. Click the microphone to carry on." : "Click the red button when you're done." + (_marks.Count > 0 ? $"  ·  {_marks.Count} marker{(_marks.Count == 1 ? "" : "s")}" : ""), 13, sub: true);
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
                _ => "Recording didn't start",
            }, 16, weight: FontWeights.SemiBold));
            var msg = Text(mx.Problem == MicProblem.Denied
                ? "Turn on Arctolite Voice Memos in System Settings › Privacy & Security › Microphone, then try again."
                : mx.Message, 14, sub: true, wrap: true);
            msg.Margin = new Thickness(0, 4, 0, 10);
            s.Children.Add(msg);
            var buttons = new WrapPanel();
            if (mx.Problem is MicProblem.Denied or MicProblem.NoMicrophone)
            {
                var open = new GlassButton(G.Settings, mx.Problem == MicProblem.Denied ? "Open Microphone Settings" : "Open Sound Settings") { Margin = new Thickness(0, 0, 8, 8) };
                open.Click += () => Mac.OpenUrl(mx.Problem == MicProblem.Denied ? "x-apple.systempreferences:com.apple.preference.security?Privacy_Microphone" : "x-apple.systempreferences:com.apple.Sound-Settings.extension");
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
        ring.ToolTip = stop ? "Stop (⌘R)" : "Record (⌘R)";
        Kit.Pressable(ring, () => { if (stop) _ = StopRecording(); else StartRecording(); });
        ring.VerticalAlignment = VerticalAlignment.Center;
        return ring;
    }

    DateTime _began;

    async void StartRecording(Memo? onto = null, double? at = null)
    {
        if (_rec.IsRecording || _busy || !_ready) return; if (_deletedView) { if (!Linger.Hidden) return; ShowDeleted(false); } if (_picked is not null) EndPick();
        _player.Close();
        if (_expanded is not null) { _expanded = null; RebuildList(); }
        _busy = true;
        try
        {
            _marks.Clear(); _heard = ""; _onto = onto is null ? null : (onto, at);
            await _rec.StartAsync(_settings.MicId, _settings.Stereo, _settings.LiveWords && MemoTranscriber.Available && MemoTranscriber.Allowed ? MemoTranscriber.Language : null);
            _began = DateTime.Now;
            _micError = null;
            if (_sight.Seen) _recTick.Start();
        }
        catch (Exception ex) when (ex is MicException or IOException or UnauthorizedAccessException)
        {
            Log.Info("Voice Memos: " + ex.Message);
            _micError = ex as MicException ?? new MicException(MicProblem.Failed, ex.Message); if (Linger.Hidden) Linger.Show();
        }
        finally { _busy = false; }
        BuildPanel();
    }

    internal async void PauseResume()
    {
        if (!_rec.IsRecording || _busy) return;
        _busy = true;
        try { if (_rec.IsPaused) { await _rec.ResumeAsync(); if (_sight.Seen) _recTick.Start(); } else { await _rec.PauseAsync(); _recTick.Stop(); _level = 0; } }
        catch (MicException ex) { Toast(ex.Message); }
        finally { _busy = false; }
        BuildPanel();
        RecTick();
    }

    void RecTick()
    {
        if (!_rec.IsRecording) { _recTick.Stop(); return; }
        if (_timer is not null) _timer.Text = MemoTime.Timer(_rec.Elapsed);
        if (_live is not null && _live.Bounds.Width > 0) _live.SetPeaks(_rec.LastPeaks(_live.Capacity));
        if (_meter is not null) _meter.Level = _rec.IsPaused ? 0 : _level;
    }

    async Task StopRecording()
    {
        if (!_rec.IsRecording || _busy) return;
        _busy = true;
        _recTick.Stop();
        string? open = null; var onto = _onto; _onto = null; var marks = _marks.ToList(); (string Path, double Seconds, float[] Peaks)? made = null;
        try
        {
            var (path, seconds, peaks) = await _rec.StopAsync();
            BuildPanel();
            if (onto is { } o && Find(o.Memo.Id) is { Deleted: null }) made = (path, seconds, peaks);
            else { var m = await Keep(path, seconds, peaks, _began, marks); open = m.Id; if (_settings.AutoTranscribe) QueueTranscript(m, quiet: true); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Voice Memos stop", ex);
            Toast("The recording couldn't be finished. " + ex.Message);
        }
        finally { _busy = false; }
        BuildPanel();
        if (made is { } n) await PutInto(onto!.Value.Memo, onto.Value.At, n.Path, n.Seconds, n.Peaks, marks);
        else if (open is not null && !Linger.Hidden) { if (Find(open) is { } now && !InPlace(now)) _place = null; Expand(open); }
        else if (open is not null) { RebuildList(); Mac.Notify("Recording kept", Find(open)?.Title + ", " + MemoTime.Clock(Find(open)?.Duration ?? 0)); }
    }

    async void Discard()
    {
        if (!_rec.IsRecording || _busy) return;
        bool wasPaused = _rec.IsPaused;
        if (!wasPaused) { await _rec.PauseAsync(); _recTick.Stop(); }
        if (await Sheets.Confirm("Discard this recording?", "It goes to the Trash.", "Discard", danger: true))
        {
            _recTick.Stop(); _onto = null;
            var (path, _, _) = await _rec.StopAsync();
            await Task.Run(() => Mac.Trash(path, out _));
            BuildPanel();
        }
        else if (!wasPaused) PauseResume();
    }

    bool _closing, _quit;

    async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        bool ends = e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown; if (!_rec.IsRecording || _settings.MenuBar && !ends) return;
        // Never lose a recording: finish it, then close.
        e.Cancel = true;
        if (_closing) return;
        _closing = true; _quit = true;
        try
        {
            // Something else is under way (the recording still starting, stopping, a transcript): let it finish, or
            // StopRecording would return at once and Close() would run inside this Closing event (which throws).
            while (_busy) await Task.Delay(100);
            if (_rec.IsRecording) await StopRecording();
        }
        finally { _closing = false; }
        Dispatcher.UIThread.Post(Close);
    }

    // ───────── actions ─────────

    void MemoMenu(Memo m, FrameworkElement anchor)
    {
        bool open = _expanded == m.Id; double at = open ? _player.Position : 0; bool inside = at > 0.3 && at < m.Duration - 0.3; var l = new List<MenuItemSpec>
        {
            new(G.Play, open ? "Close" : "Open", () => Expand(m.Id)),
            new(G.Rename, "Rename…", () => Rename(m), Hint: open ? "↩" : null),
            new(m.Favorite ? StarFill : Star, m.Favorite ? "Remove from Favourites" : "Favourite", () => { m.Favorite = !m.Favorite; SaveSoon(); KeepPlayingRebuild(); }),
            new(G.Folder, "Move to Folder…", () => MoveMenu([m], anchor)),
            new("-", "-", null),
            new(Mic, "Record More at the End", () => RecordInto(m, null)),
        };
        if (open) l.Add(new("sf:mic.badge.plus", inside ? $"Record Over from {MemoTime.Clock(at)}" : "Record Over from the Start", () => RecordInto(m, inside ? at : 0)));
        l.Add(new(Crop, "Trim or Delete a Part…", () => Trim(m), Hint: open ? "⌘T" : null));
        if (open) l.Add(new("sf:square.split.2x1", inside ? $"Split at {MemoTime.Clock(at)}" : "Split (go to a place first)", () => Split(m), inside));
        l.AddRange([
            new(G.Copy, "Duplicate", () => Duplicate(m)),
            new(G.Text, m.Transcript is null ? "Transcribe" : "Transcribe Again…", () => { if (m.Transcript is null) Transcribe(m); else TranscribeAgain(m); }),
            new("-", "-", null),
            new(G.Share, "Share…", () => Share([m], anchor)),
            new(G.Copy, "Copy the File", () => CopyFile(m)),
            new(G.Save, "Save a Copy As…", () => SaveCopy(m)),
            new(Out, "Export as MP3, WAV, Text…", () => Export([m])),
            new(G.Folder, "Show in Finder", () => Mac.Reveal(PathOf(m))),
            new("-", "-", null),
            new(CheckMark, "Select Several…", () => StartPick(m)),
            new(Trash, "Delete", () => Delete(m), Danger: true, Hint: open ? "⌫" : null)]);
        ShowMenu(l, anchor, m.Title);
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
            var speedLabel = Ui.Text("Playback speed: " + m.Speed.ToString("0.##") + "×", 15, Skin.SubText, FontWeights.SemiBold);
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
            var fast = Ui.Text("2×", 12, Skin.SubText);
            DockPanel.SetDock(fast, Dock.Right);
            marks.Children.Add(fast);
            marks.Children.Add(Ui.Text("0.5×", 12, Skin.SubText));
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
                names.Children.Add(Ui.Text(title, 16, Skin.Text));
                names.Children.Add(Ui.Text(detail, 13, Skin.SubText, wrap: true));
                d.Children.Add(names);
                return d;
            }
            double saved = _expanded == m.Id ? Silence.Saved(_quiet) : 0;
            s.Children.Add(Toggle("Skip Silence", saved > 1 ? $"Jumps over quiet parts while playing (about {MemoTime.Clock(saved)} here)." : "Jumps over quiet parts while playing.", m.SkipSilence, on => { m.SkipSilence = on; if (_expanded == m.Id) _player.Skips = on; }));
            s.Children.Add(Toggle("Enhance Recording", "Turns down background noise between words and evens out the volume. Shared and saved copies are enhanced too.", m.Enhance, async on =>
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
                Transcript = m.Transcript, Speed = m.Speed, SkipSilence = m.SkipSilence, Enhance = m.Enhance, Folder = m.Folder, Language = m.Language, Markers = m.Markers?.Select(k => new MemoMarker { At = k.At, Name = k.Name }).ToList(),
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

    void Delete(Memo m)
    {
        if (m.Deleted is not null) return;
        if (_expanded == m.Id) { _player.Close(); _expanded = null; }
        try
        {
            var src = PathOf(m);
            var name = UniqueIn(DeletedFolder, Path.GetFileName(src));
            File.Move(src, Path.Combine(DeletedFolder, name));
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
            File.Move(src, Path.Combine(Folder, name));
            m.File = name;
            m.Deleted = null;
            SaveData();
            RebuildList();
        }
        catch (Exception ex) { Toast("Couldn't recover: " + ex.Message); }
    }

    void DeletedMenu(Memo m, FrameworkElement anchor) => ShowMenu(new List<MenuItemSpec>
    {
        new(Recovers, "Recover", () => Recover(m)),
        new(Trash, "Delete Forever…", () => DeleteForever(new[] { m }), Danger: true),
    }, anchor, m.Title + " · " + RecentlyDeleted.Label(m, DateTimeOffset.Now) + " left");

    void RecoverAll()
    {
        foreach (var m in _data.Memos.Where(x => x.Deleted is not null).ToList()) Recover(m);
    }

    void DeleteAllForever() => DeleteForever(_data.Memos.Where(x => x.Deleted is not null).ToList());

    async void DeleteForever(IReadOnlyList<Memo> memos)
    {
        if (memos.Count == 0) return;
        if (!await Sheets.Confirm(memos.Count == 1 ? "Delete “" + memos[0].Title + "” forever?" : $"Delete {memos.Count} recordings forever?", memos.Count == 1 ? "It goes to the Trash; emptying that deletes it for good." : "They go to the Trash; emptying that deletes them for good.", "Delete", danger: true)) return;
        foreach (var m in memos)
        {
            var path = PathOf(m);
            if (!await Task.Run(() => Mac.Trash(path, out _)) && File.Exists(path)) { Toast("Couldn't move “" + m.Title + "” to the Trash."); continue; }
            MemoAudio.DropCache(m);
            ForgetTranscript(m);
            _data.Memos.Remove(m);
        }
        SaveData();
        RebuildList();
    }

    // ───────── import and settings ─────────

    async void ImportPick() => ImportAll(await Pick.Files(this, "Import audio", "Audio", true, AudioExts.Select(e => e[1..]).ToArray()));

    /// <summary>Copies an audio file into the recordings folder as a new memo (one already there just opens).</summary>
    public void Import(string path) => ImportAll([path]);

    async void ImportAll(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        if (_rec.IsRecording) { Toast("Finish the recording first."); return; }
        if (_deletedView) ShowDeleted(false);
        string? open = null; int added = 0;
        foreach (var path in paths)
        {
            var title = Path.GetFileNameWithoutExtension(path); var ext = Path.GetExtension(path).ToLowerInvariant();
            if (!File.Exists(path) || !AudioExts.Contains(ext)) { Toast("“" + Path.GetFileName(path) + "” isn't a sound file Voice Memos knows."); continue; }
            var folder = Folder;
            if (Path.GetDirectoryName(Path.GetFullPath(path)) == Path.GetFullPath(folder) && _data.Memos.FirstOrDefault(x => x.Deleted is null && x.File == Path.GetFileName(path)) is { } existing) { open = existing.Id; continue; }
            try
            {
                var (name, length) = await Task.Run(() =>
                {
                    double l = Mem.mem_length(path); if (l <= 0) throw new IOException("this Mac can't read it."); Directory.CreateDirectory(folder); bool turn = Converted.Contains(ext); var n = UniqueIn(folder, turn ? title + ".m4a" : Path.GetFileName(path));
                    if (turn) Mem.Convert(path, Path.Combine(folder, n), 0, true, 0, 0, default); else File.Copy(path, Path.Combine(folder, n)); return (n, l);
                });
                var m = new Memo { File = name, Title = title, Created = DateTimeOffset.Now, Duration = length, Folder = InFolder };
                _data.Memos.Add(m); added++; open = m.Id;
                if (_settings.AutoTranscribe) QueueTranscript(m, quiet: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast("Couldn't import “" + title + "”: " + ex.Message); }
        }
        if (added > 0) SaveData();
        if (open is null) return;
        _expanded = null; if (Find(open) is { } first && !InPlace(first)) _place = null;
        Expand(open);
        if (added > 1) Toast($"{added} recordings imported");
    }

    internal async void ShowSettings()
    {
        if (Sheets.IsOpen) return;
        var mics = await MemoRecorder.ListAsync();
        await SettingsSheet(_settings.Look, l => { _settings.Look = l; SaveSettings(); }, s =>
        {
            static Control Head(string t) => SettingsCaption(t);
            s.Children.Add(Head("Microphone"));
            var names = new List<string> { "macOS' choice" };
            names.AddRange(mics.Select(m => m.Name + (m.IsDefault ? " (now)" : "")));
            int sel = _settings.MicId is { } id ? Math.Max(0, mics.FindIndex(m => m.Id == id) + 1) : 0;
            var micChips = new ChoiceChips(names, sel);
            micChips.SelectionChanged += i => { _settings.MicId = i <= 0 ? null : mics[i - 1].Id; SaveSettings(); };
            s.Children.Add(micChips);
            if (mics.Count == 0) s.Children.Add(Ui.Text("No microphone found.", 13, Skin.SubText));
            else if (_settings.MicId is not null && sel == 0) s.Children.Add(Ui.Text("The microphone you chose isn't plugged in: macOS' choice is used.", 13, Skin.SubText, wrap: true));

            s.Children.Add(Head("Audio quality"));
            var q = new ChoiceChips(["Compressed (AAC, .m4a)", "Lossless (WAV)"], _settings.Lossless ? 1 : 0);
            q.SelectionChanged += i => { _settings.Lossless = i == 1; SaveSettings(); };
            s.Children.Add(q);
            s.Children.Add(Ui.Text("Lossless files are about six times bigger. Edited recordings stay what they are: a .wav stays a .wav, anything else becomes .m4a.", 13, Skin.SubText, wrap: true));
            s.Children.Add(Head("Channels"));
            var sides = new ChoiceChips(["Mono", "Stereo"], _settings.Stereo ? 1 : 0); sides.SelectionChanged += i => { _settings.Stereo = i == 1; SaveSettings(); }; s.Children.Add(sides);
            s.Children.Add(Ui.Text("Stereo keeps left and right apart when the microphone has both. The Mac's own microphone and most headsets give one channel.", 13, Skin.SubText, wrap: true));

            TranscriptSettings(s, Head);
            MenuBarSettings(s);

            s.Children.Add(Head("Recordings folder"));
            var folderText = Ui.Text(Tidy(Folder), 14, Skin.Text, wrap: true);
            s.Children.Add(folderText);
            var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            var change = new GlassButton(G.Folder, "Change…") { Margin = new Thickness(0, 0, 8, 0) };
            change.Click += async () => { if (await Pick.Folder(this, "Keep recordings in") is not { } to) return; await MoveFolder(to); folderText.Text = Tidy(Folder); };
            row.Children.Add(change);
            var open = new GlassButton(G.Open, "Show in Finder");
            open.Click += () => Mac.OpenFile(Folder);
            row.Children.Add(open);
            s.Children.Add(row);
            var note = Ui.Text("Changing the folder moves your recordings there. Their details are kept in the app's data folder.", 13, Skin.SubText, wrap: true);
            note.Margin = new Thickness(0, 6, 0, 0);
            s.Children.Add(note);
        });
    }
    static string Tidy(string path) { var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); return path.StartsWith(home + "/") ? "~" + path[home.Length..] : path; }

    async Task MoveFolder(string target)
    {
        var old = Folder;
        if (Path.GetFullPath(old).TrimEnd('/') == Path.GetFullPath(target).TrimEnd('/') || _rec.IsRecording || _busy) return;
        _player.Close();
        _expanded = null; _busy = true; int moved = 0, failed = 0;
        var mine = _data.Memos.Where(x => x.Deleted is null && !Path.IsPathRooted(x.File)).ToList();
        await Task.Run(() =>
        {
            foreach (var m in mine)
                try { var name = UniqueIn(target, m.File); File.Move(Path.Combine(old, m.File), Path.Combine(target, name)); m.File = name; moved++; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed++; Log.Info("Move memo: " + ex.Message); m.File = Path.Combine(old, m.File); }
        });
        _busy = false; _settings.Folder = target; _folderError = null;
        SaveSettings();
        SaveData();
        RebuildList();
        Toast(failed == 0 ? $"Moved {moved} recording{(moved == 1 ? "" : "s")}." : $"Moved {moved}; {failed} stayed in the old folder.");
    }

    // ───────── keyboard ─────────

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        var key = e.Key; bool cmd = e.KeyModifiers == KeyModifiers.Meta, none = e.KeyModifiers == KeyModifiers.None; var at = FocusManager?.GetFocusedElement(); bool typing = at is TextBox;
        if (cmd && key == Key.R) { RecordOrStop(); e.Handled = true; return; }
        if (cmd && key == Key.F) { _search.Box.Focus(); e.Handled = true; return; }
        if (cmd && key == Key.O) { ImportPick(); e.Handled = true; return; }
        if (cmd && key is Key.D1 or Key.D2 && cmd) { ShowDeleted(key == Key.D2); e.Handled = true; return; }
        if (typing) { if (key == Key.Escape && _search.Text.Length > 0) { _search.Text = ""; e.Handled = true; } return; }
        var m = Find(_expanded); bool onWave = at is WaveformView;
        if (key == Key.Space && none && _rec.IsRecording) { PauseResume(); e.Handled = true; }
        else if (key == Key.M && none && (_rec.IsRecording || m is not null)) { AddMarker(); e.Handled = true; }
        else if (key == Key.Escape && _picked is not null) { EndPick(); e.Handled = true; }
        else if (m is not null && !_deletedView)
        {
            if (key == Key.Space && none) TogglePlay(m);
            else if (key is Key.Delete or Key.Back && (none || cmd)) Delete(m);
            else if (key == Key.F2 || key == Key.Enter && none && at is not GlassButton) Rename(m);
            else if (key == Key.Escape) Expand(null);
            else if (cmd && key == Key.T) Trim(m);
            else if (cmd && key == Key.D) Duplicate(m);
            else if (cmd && key == Key.S) SaveCopy(m);
            else if (cmd && key == Key.E) Export([m]);
            else if (key == Key.Left && none && !onWave) _player.Seek(Math.Max(0, _player.Position - 15));
            else if (key == Key.Right && none && !onWave) _player.Seek(_player.Position + 15);
            else return;
            e.Handled = true;
        }
        else if (key is Key.Back or Key.Escape && _deletedView) { ShowDeleted(false); e.Handled = true; }
    }
}
