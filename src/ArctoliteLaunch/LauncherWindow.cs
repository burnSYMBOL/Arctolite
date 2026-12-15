using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Arctolite.Core.Models;
using Arctolite.Core.Settings;
using Arctolite.Platform;
using Arctolite.Services;
using Arctolite.Services.Discovery;
using Arctolite.UI;
using Arctolite.ViewModels;
using Microsoft.Win32;

namespace Arctolite;

/// <summary>The full-screen launcher. Created once and kept alive (hidden) so it reopens instantly.</summary>
public sealed partial class LauncherWindow : Window, ILauncherHost
{
    readonly App _app;
    readonly DataService _data;
    readonly AppLibrary _lib;
    readonly LauncherViewModel _vm;

    readonly Grid _root = new();
    readonly BackgroundHost _bg = new();
    readonly Grid _content = new();
    readonly ScaleTransform _contentScale = new(1, 1);
    readonly TopBar _top = new();
    WidgetManager _widgets = null!;
    string? _gridSig;
    readonly Grid _widgetLayer = new();

    /// <summary>Widgets run from under the top bar down to the window bar; the dock stays between them.</summary>
    /// <summary>The window bar along the bottom (default), the top, or down a side: it takes the whole edge.</summary>
    void PlaceTaskStrip()
    {
        var side = S.Layout.TaskStripSide;
        _taskStrip.SetSide(side);
        if (_taskStrip.Parent is DockPanel dp)
        {
            DockPanel.SetDock(_taskStrip, side switch { WindowBarSide.Top => Dock.Top, WindowBarSide.Left => Dock.Left, WindowBarSide.Right => Dock.Right, _ => Dock.Bottom });
            if (dp.Children.IndexOf(_taskStrip) != 0) { dp.Children.Remove(_taskStrip); dp.Children.Insert(0, _taskStrip); }
        }
        PlaceWidgetLayer();
    }

    void PlaceWidgetLayer()
    {
        double top = _top.ActualHeight + _top.Margin.Top + _top.Margin.Bottom;
        double strip = _taskStrip.IsVisible ? (S.Layout.TaskStripSide is WindowBarSide.Left or WindowBarSide.Right
            ? _taskStrip.ActualWidth + _taskStrip.Margin.Left + _taskStrip.Margin.Right
            : _taskStrip.ActualHeight + _taskStrip.Margin.Top + _taskStrip.Margin.Bottom) : 0;
        var side = S.Layout.TaskStripSide;
        // 3.20.1: the layer only keeps clear of the window bar (it takes a whole edge). Each column then stops above the
        // dock or the bottom search bar only where they really overlap it sideways (QueueColumnBottoms), so beside a
        // small centred dock the widgets use the whole height; past that they scroll (UI/ElasticColumn.cs).
        _widgetLayer.Margin = new Thickness(
            side == WindowBarSide.Left ? strip : 0,
            top + (side == WindowBarSide.Top ? strip : 0),
            side == WindowBarSide.Right ? strip : 0,
            Arctolite.Core.Layout.WidgetColumnSpace.Base(side == WindowBarSide.Bottom ? strip : 0));
        QueueColumnBottoms();
        // The dock is centred, so it keeps clear of the wider side on both sides.
        double reserved = 2 * Math.Max(_widgets.LeftWidth + _widgets.FreeLeft, _widgets.RightWidth + _widgets.FreeRight);
        if (Math.Abs(_dockView.ReservedSides - reserved) > 0.5) { _dockView.ReservedSides = reserved; _dockView.Rebuild(); }
    }
    public WidgetManager Widgets => _widgets;

    // 3.20.1: per-column bottoms from the real geometry, debounced so the widgets don't follow the dock's animations
    // frame by frame (and wait while the pointer or a finger is on the dock, as magnified icons widen it).
    readonly Debouncer _columnBottoms = new(TimeSpan.FromMilliseconds(100));
    int _columnBottomsWaits;

    void QueueColumnBottoms() => _columnBottoms.Run(UpdateColumnBottoms);

    void UpdateColumnBottoms()
    {
        try
        {
            if (_widgets is null || !IsLoaded) return;
            if (_dockView.IsBusy && _columnBottomsWaits++ < 30) { QueueColumnBottoms(); return; } // at most ~3 s
            _columnBottomsWaits = 0;
            double h = _widgetLayer.ActualHeight;
            var obstacles = new List<Arctolite.Core.Layout.LayoutBox>(2);
            void Add(Rect? r) { if (r is { } b && !b.IsEmpty) obstacles.Add(new(b.Left, b.Top, b.Right, b.Bottom)); }
            if (S.Layout.ShowDock) Add(_dockView.BarBounds(_widgetLayer));
            if (_bottomSearch.IsVisible && _bottomSearch.Child is FrameworkElement sb && sb.IsVisible && sb.ActualWidth > 1)
            {
                try { Add(sb.TransformToAncestor(_widgetLayer).TransformBounds(new Rect(sb.RenderSize))); }
                catch (InvalidOperationException) { }
            }
            double Inset(ElasticColumn col) => _widgets.CardSpan(col, _widgetLayer) is { } span
                ? Arctolite.Core.Layout.WidgetColumnSpace.BottomInset(span.Left, span.Right, h, obstacles) : 0;
            _widgets.SetBottomInsets(Inset(_widgets.Left), Inset(_widgets.Right));
        }
        catch (Exception ex) { Log.Warn("Widget column bottoms: " + ex.Message); }
    }

    /// <summary>The grid's side margins from the widget space: the widgets' icon gap next to a column, else the grid's own margin.</summary>
    void ApplyGridEdges()
    {
        var w = S.Widgets;
        var (l, r) = Arctolite.Core.Layout.HomeGridEdges.Margins(S.Layout.MarginHorizontal, _widgets.LeftWidth > 0.5, _widgets.RightWidth > 0.5,
            w.IconGap, leftInnerGap: WidgetManager.Gap * w.Scale);
        _home.EdgeLeft = _widgets.LeftWidth > 0.5 ? l : -1;
        _home.EdgeRight = _widgets.RightWidth > 0.5 ? r : -1;
    }
    LayoutDoc? _fillAfterEdit;
    readonly SearchBox _search = new();
    readonly Border _bottomSearch = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18) };
    readonly HomeView _home;
    readonly SearchView _searchView = new();
    readonly Border _editBar;
    readonly GlassButton _undoBtn, _redoBtn;
    readonly FolderOverlay _folder;
    readonly Canvas _dragLayer = new() { IsHitTestVisible = false };
    readonly ContextMenuLayer _menu = new();
    readonly SettingsPanel _settings;
    readonly SheetHost _sheets = new();
    readonly ToastHost _toast = new();
    readonly PerfOverlay _perf = new();
    // 3.18: shared ticker — the clock flips right after each second; status shares its wake-ups (UI/Ticker.cs).
    readonly UI.Ticker _clock = new(Arctolite.Core.Power.TickKind.Clock) { Interval = TimeSpan.FromSeconds(1) };
    readonly UI.Ticker _status = new(Arctolite.Core.Power.TickKind.Status) { Interval = TimeSpan.FromSeconds(30) };
    readonly Debouncer _searchDebounce = new(TimeSpan.FromMilliseconds(40));
    readonly Debouncer _bgDebounce = new(TimeSpan.FromMilliseconds(120));
    readonly Debouncer _settingsRefresh = new(TimeSpan.FromMilliseconds(700));
    readonly HotCornerService _corner = new();
    readonly DockView _dockView;
    readonly WindowSwitcher _switcher = new();
    readonly TaskStrip _taskStrip = new();
    readonly StackPopup _stack = new();
    readonly SnapOverlay _snap = new();
    readonly QuickFlyout _quick = new();
    readonly Debouncer _wheelBrightness = new(TimeSpan.FromMilliseconds(120));
    int? _brightnessLevel;
    bool _builtInBrightnessMissing;
    DateTime _lastBrightnessWheel;
    int _volumeWheelAcc, _brightnessWheelAcc;

    /// <summary>Whole "notches" from wheel input: a mouse wheel sends 120 per click, touchpads many small deltas.</summary>
    static int WheelSteps(ref int acc, int delta)
    {
        acc += delta;
        int steps = acc / 120;
        acc -= steps * 120;
        return steps;
    }
    // 3.18: one-shot (a retry after a finger held the task strip, or "look again soon" after closing a window);
    // the list itself follows window events through WindowTracker instead of a 2 s scan.
    readonly DispatcherTimer _windowsTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    IDisposable? _windowsNeed;
    HotkeyService? _switchHotkey;
    HotkeyService? _centerHotkey;
    string _centerSig = "";
    GlassCenterWindow? _center;
    EdgePanelWindow? _centerHandle;
    // 3.18: full-screen detection follows events (foreground changes, Windows' full-screen app-bar notification, display
    // and work-area changes) with this timer only as a slow safety net (30 s); 3 s as before when the panels follow the
    // pointer across screens (no event for that) or when window events aren't available.
    readonly DispatcherTimer _fullscreenWatch = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly DispatcherTimer _fullscreenSoon = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
    IDisposable? _fullscreenNeed;
    bool _fullscreenHooked;
    int _fullscreenLook;
    TopEdgeScroll? _edgeScroll;
    string _switchSig = "";

    HwndSource? _hwnd;
    HotkeyService? _hotkey;
    SystemEventsHook? _sys;
    TouchpadService? _touchpad;
    double _folderScrollAcc;
    DateTime _folderScrollLast;
    EdgeHandleWindow? _edge;
    bool _searchRevealed;
    bool _hiding;
    int _suppressHide;
    Stopwatch? _openWatch;
    double _lastFontScale = 1;
    string _hotkeySig = "";
    (int mode, bool low) _lastBackdrop = (-1, false);
    TileView? _launchedTile;
    bool _welcomeShown;
    /// <summary>3.20.3: Presence's view (one source of truth, healed by a press or by Windows' own answer after a wake).</summary>
    static bool _sessionLocked => UI.Seen.Presence.SessionLocked;
    bool _pinPromptShown;
    PinCoachWindow? _coach;

    public double LastOpenMs { get; private set; }
    public LauncherViewModel Vm => _vm;
    public SheetHost Sheets => _sheets;
    public Window OwnerWindow => this;
    public string? HotkeyError => _hotkey?.LastError;
    /// <summary>On screen (not hidden, not minimized to the taskbar).</summary>
    bool Shown => IsVisible && WindowState != WindowState.Minimized;
    public bool IsLauncherVisible => Shown && !_hiding && !_behindApp;
    /// <summary>
    /// On screen, but waiting behind an Arctolite app opened from it (not topmost, not "put away"): closing the app
    /// finds it already there. Toggles, handles and the hot corner treat it as not open.
    /// </summary>
    public bool IsBehindArctoliteApp => _behindApp && Shown;
    bool _behindApp;
    DateTime _behindSince;
    readonly DispatcherTimer _behindCheck = new() { Interval = TimeSpan.FromSeconds(1) };
    bool _minimizedToTaskbar, _settingState;

    AppSettings S => _data.Settings;

    public LauncherWindow(App app, DataService data, AppLibrary lib, IconService icons, LaunchService launch)
    {
        _app = app; _data = data; _lib = lib;
        _vm = new LauncherViewModel(data, lib, icons, launch);

        Title = $"{Brand.Name}";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanMinimize; // lets a click on its taskbar button tuck it away (no visible caption buttons)
        ShowInTaskbar = data.Settings.General.TaskbarButton;
        try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Arctolite.ico")); } catch { }
        Topmost = true;
        ShowActivated = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Black;
        Left = -32000; Top = -32000; Width = 800; Height = 600;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        Stylus.SetIsPressAndHoldEnabled(this, false);

        TileView.AsIsLookup = _vm.Icons.ShowsAsIs; // custom icons kept exactly as drawn
        AppIcons.OwnIconLookup = _vm.Icons.ShowsOwnIcon; // Arctolite's flat icons: no frosted glass behind them
        // iOS look turned on before 3.11: Calendar and Assist get the icons drawn here (nothing downloaded).
        StartupWork.Add("drawn icons", Arctolite.Core.Startup.StartupStage.Later, async () => { try { await WebIconService.ApplyDrawnAsync(_vm); } catch (Exception ex) { Log.Warn("Drawn icons: " + ex.Message); } });
        _home = new HomeView(_vm) { DragLayer = _dragLayer, Root = _root };
        SetUpAppLibrary(); // LauncherWindow.Library.cs
        _folder = new FolderOverlay(_vm, _home) { DragLayer = _dragLayer, Root = _root };
        _searchView.Root = _root;
        _settings = new SettingsPanel(this);
        _dockView = new DockView(_vm) { Root = _root };
        _taskStrip.Root = _root;
        _stack.Root = _root;
        _quick.Root = _root;
        _stack.MaxFiles = S.Layout.StackMaxFiles;
        _home.DockHitTest = p => S.Layout.ShowDock && _dockView.HitTestRoot(p);

        // Layout
        var dock = new DockPanel();
        DockPanel.SetDock(_top, Dock.Top);
        DockPanel.SetDock(_bottomSearch, Dock.Bottom);
        DockPanel.SetDock(_dockView, Dock.Bottom);
        DockPanel.SetDock(_taskStrip, Dock.Bottom);
        dock.Children.Add(_top);
        // Live Activities (timers, recordings, downloads) under the top bar while something is running.
        var liveStrip = new UI.Notifications.HomeLiveStrip { Margin = new Thickness(0, 2, 0, 0) };
        DockPanel.SetDock(liveStrip, Dock.Top);
        dock.Children.Add(liveStrip);
        dock.Children.Add(_taskStrip); // very bottom: open windows
        dock.Children.Add(_dockView);  // above it: the dock, which stays put while pages change
        dock.Children.Add(_bottomSearch);
        var center = new Grid();
        center.Children.Add(_home);
        center.Children.Add(_searchView);
        // Left of Home, right under the time: the calendar and weather widgets.
        if (Brand.HasCompanions)
        {
            // Alarms, timers, event alerts and reminders are handed to Windows a few weeks ahead; topping them up at
            // every start keeps them ringing even if those apps aren't opened for a while. (Never deferred: as soon as
            // the UI thread is idle, as before 3.18.)
            Dispatcher.BeginInvoke(() =>
            {
                foreach (var top in new Action[] { UI.Apps.Clock.ClockApp.RescheduleAll, UI.Apps.Calendar.CalendarApp.RescheduleAlerts, UI.Apps.Reminders.RemindersApp.Reschedule })
                    try { top(); } catch (Exception ex) { Log.Warn("Rescheduling notifications: " + ex.Message); }
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            // 3.18 "Home first, the rest later" (StartupWork): after the first frame, in this order.
            StartupWork.Add("Arctolite app shortcuts", Arctolite.Core.Startup.StartupStage.FirstFrame, () =>
            {
                try { _vm.EnsureArctoliteShortcuts(PinService.PinTarget); } catch (Exception ex) { Log.Warn("Arctolite app shortcuts: " + ex.Message); }
            });
            // Arctolite Edges: the edge handles and gestures first; its extras (keyboard, dictation, recording hotkeys,
            // the AI island hotkey) a moment later.
            if (!SafeMode)
            {
                StartupWork.Add("Edges handles", Arctolite.Core.Startup.StartupStage.FirstFrame, () =>
                {
                    try
                    {
                        UI.Apps.Edges.EdgesApp.OverlaysChanged += PlaceCenterHandle;
                        UI.Apps.Edges.EdgesApp.StartInLaunch(() => IsLauncherVisible, ToggleGlassCenter, () => ShowLauncher(), () => OpenSwitcher(), () => _center?.IsOpen == true,
                            later: extras => StartupWork.Add("Edges extras", Arctolite.Core.Startup.StartupStage.Soon, extras));
                    }
                    catch (Exception ex) { Log.Warn("Arctolite Edges: " + ex.Message); }
                });
                // New-message notifications from Phone Link (Messages' listener).
                StartupWork.Add("Messages listener", Arctolite.Core.Startup.StartupStage.Soon, () =>
                {
                    try { UI.Apps.Messages.MessagesApp.Init(); } catch (Exception ex) { Log.Warn("Messages notifications: " + ex.Message); }
                });
            }
            // Arctolite AI's quick-ask hotkeys, morning briefing and watched topics (while the launcher runs).
            StartupWork.Add("AI background", Arctolite.Core.Startup.StartupStage.Later, () =>
            {
                try { UI.Apps.AI.Suite.SuiteBackground.Start(); } catch (Exception ex) { Log.Warn("Arctolite AI background: " + ex.Message); }
            });
        }
        // Arctolite Apps: installed apps' Home tiles, the update badge and the daily check (Arctolite Home).
        StartupWork.Add("Arctolite Apps", Arctolite.Core.Startup.StartupStage.Later, () => { try { InitAppManager(); } catch (Exception ex) { Log.Warn("Arctolite Apps: " + ex.Message); } });
        if (!Brand.HasCompanions)
        {
            // Arctolite Home: folders, pictures, videos and music open in Windows' own apps.
            S.Files.UseGlassFiles = false;
            S.Photos.UseForImages = false;
            S.Player.UseForMedia = false;
        }
        UI.FilesWindow.ImageOpener = path => { if (!S.Photos.UseForImages) return false; OpenArctolitePhotos(path); return true; };
        // Explorer's right-click › Open with: Arctolite Photos for pictures, Arctolite Player for videos and music (defaults untouched).
        if (Brand.HasCompanions) _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(8));
            AppIdentity.EnsureIconFile();
            var (pe, pa, pi) = UI.Player.PlayerWindow.Launcher;
            AppAssociations.Player.EnsureOpenWith(pe, pa, pi);
            var (fe, fa, fi) = UI.Photos.PhotosWindow.Launcher;
            AppAssociations.Photos.EnsureOpenWith(fe, fa, fi);
            // Arctolite in Settings › Apps › Default apps (browser, PDFs, pictures, videos, music…), repaired after updates.
            if (Storage.IsInstalledCopy || InstallerService.IsInstalled) DefaultAppRegistration.Ensure(PinService.PinTarget);
        });
        UI.Photos.PhotosWindow.VideoOpener = path => OpenArctolitePlayer(new[] { path });
        UI.ArctolitePicker.SaveSettings = () => _data.SaveSettingsQuietly();
        UI.FilesWindow.MediaOpener = path => { if (!S.Player.UseForMedia) return false; OpenArctolitePlayer(new[] { path }); return true; };
        _widgets = new WidgetManager(new WidgetEnv
        {
            Settings = () => S,
            Save = () => _data.SettingsUpdated(),
            SaveQuietly = () => _data.SaveSettingsQuietly(),
            Sheets = _sheets,
            ShowToast = (m, a, cb) => _toast.Show(m, a, cb),
            Menu = (t, items, r) => _menu.Show(t, items, r),
            Page = () => _vm.CurrentPage,
            PageCount = () => _vm.Engine.PageCount,
            Root = _root,
            Owner = () => this,
            LauncherVisible = () => IsLauncherVisible,
            Notify = (title, text) => { if (IsLauncherVisible) _toast.Show(text); else _app.Tray?.ShowBalloon(title, text); },
            DragLayer = _dragLayer,
            StartEditing = () => _vm.Editing = true,
            HideLauncher = () => HideLauncher(reason: "opened Windows Widgets"),
        });
        // The apps keep clear of the widget columns; the widgets themselves float above, down to the dock (3.19.1).
        DockPanel.SetDock(_widgets.LeftSpace, Dock.Left);
        dock.Children.Add(_widgets.LeftSpace);
        DockPanel.SetDock(_widgets.RightSpace, Dock.Right);
        dock.Children.Add(_widgets.RightSpace);
        _widgetLayer.Children.Add(_widgets.Left);
        _widgetLayer.Children.Add(_widgets.Right);
        _widgets.SpaceChanged += () =>
        {
            ApplyGridEdges();
            // Always lay the grid out again once the new widget space is measured (Loaded runs after layout): the
            // columns follow the width between the widgets right away, whichever side gained or lost widgets.
            if (IsLoaded) Dispatcher.BeginInvoke(() => _home.Rebuild(false), DispatcherPriority.Loaded);
            QueueSearchBand();
        };
        _widgets.SpaceChanged += PlaceWidgetLayer;
        // Widget space changed (a side gained or lost its widgets): the grid gets wider or narrower, so the pages are
        // refilled in order straight away, in edit mode too (Undo in the edit bar puts it back), like changing rows or
        // columns. Only an icon being dragged right now waits until Done.
        _widgets.SpaceChanged += () =>
        {
            if (!IsLoaded) return;
            var before = _vm.Engine.Doc.DeepClone();
            Dispatcher.BeginInvoke(() => { if (!_home.IsDragging) _vm.FillGaps(before, message: null); else _fillAfterEdit = before; }, DispatcherPriority.Background);
        };
        _top.SizeChanged += (_, _) => PlaceWidgetLayer();
        _taskStrip.SizeChanged += (_, _) => PlaceWidgetLayer();
        _taskStrip.IsVisibleChanged += (_, _) => PlaceWidgetLayer();
        // 3.20.1: the columns' bottoms follow the dock's and bottom search bar's real rectangles (size and place).
        _dockView.SizeChanged += (_, _) => QueueColumnBottoms();
        _dockView.BarSizeChanged += QueueColumnBottoms;
        _dockView.IsVisibleChanged += (_, _) => QueueColumnBottoms();
        _bottomSearch.SizeChanged += (_, _) => QueueColumnBottoms();
        _bottomSearch.IsVisibleChanged += (_, _) => QueueColumnBottoms();
        _search.SizeChanged += (_, _) => QueueColumnBottoms();
        _widgetLayer.SizeChanged += (_, _) => QueueColumnBottoms();
        _widgets.Left.SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5) QueueColumnBottoms(); };
        _widgets.Right.SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5) QueueColumnBottoms(); };
        _widgets.Left.IsVisibleChanged += (_, _) => QueueColumnBottoms();
        _widgets.Right.IsVisibleChanged += (_, _) => QueueColumnBottoms();
        dock.Children.Add(center);
        _content.Children.Add(dock);
        _content.Children.Add(_widgetLayer);
        _content.RenderTransformOrigin = new Point(0.5, 0.5);
        _content.RenderTransform = _contentScale;

        (_editBar, _undoBtn, _redoBtn) = BuildEditBar();
        _content.Children.Add(_editBar);

        _root.Children.Add(_bg);
        _root.Children.Add(_content);
        _root.Children.Add(_folder);
        _root.Children.Add(_dragLayer);
        _root.Children.Add(_switcher);
        _root.Children.Add(_stack);
        _root.Children.Add(_snap);
        _root.Children.Add(_quick);
        Panel.SetZIndex(_dockView, 1); // magnified icons and the name bubble rise above the pages
        _root.Children.Add(_toast);
        _root.Children.Add(_menu);
        _root.Children.Add(_settings);
        _root.Children.Add(_sheets);
        _root.Children.Add(_perf);
        Content = _root;
        _perf.Extra = () => $"open {LastOpenMs:0} ms  •  {_lib.Count} apps";

        GlassBackdrop.Host = this;
        Wire();
        Theme.Apply(S);
        // The accent every standalone Arctolite app uses (they read it from the shared accent.json).
        SharedAccent.Save(S.General);
        Anim.Configure(S.Animations);
    }

    // ───────────────────────────── wiring ─────────────────────────────

    void Wire()
    {
        // Where Home was when it was put away last time (also across restarts).
        if (!_data.Layout.ResumeLibraryLast)
        {
            // 3.10 moved the App Library to the last page: remap a position saved with it after page 1, once.
            _data.Layout.ResumePage = Arctolite.Core.Layout.LibraryPagePosition.RemapLegacyResume(_data.Layout.ResumePage, _vm.Engine.PageCount, S.Layout.AppLibrary);
            _data.Layout.ResumeLibraryLast = true;
            _data.LayoutUpdated();
        }
        _resumePage = Math.Max(0, _data.Layout.ResumePage);
        _resumeFolder = _data.Layout.ResumeFolder;
        _resumeFolderPage = Math.Max(0, _data.Layout.ResumeFolderPage);
        _folder.Closed += () => { if (!_keepResumeOnClose) _resumeFolder = null; }; // closed it yourself: not reopened
        _home.MetricsChanged += QueueSearchBand;
        // Automatic columns (3.9): more or fewer columns refill the pages in order, so the new space holds apps.
        _home.ColumnsChanged += () => Dispatcher.BeginInvoke(() => { if (!_vm.Editing && S.Layout.AutoAlign) _vm.FillGaps(message: null); });
        _top.SizeChanged += (_, _) => QueueSearchBand();
        _data.SettingsChanged += () => ApplySettings();
        FeatureGateEffects.Wire();
        AIGate.Changed += OnAIGateChanged;
        _vm.LayoutChanged += animate =>
        {
            _home.Rebuild(animate);
            if (_folder.IsOpen) _folder.Refresh(animate);
            UpdateEditBar();
        };
        _vm.Toast += (m, a, cb) => _toast.Show(m, a, cb);
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LauncherViewModel.Editing))
            {
                UpdateEditBar();
                _home.RefreshEditing();
                if (!_vm.Editing && _fillAfterEdit is { } pending) { _fillAfterEdit = null; Dispatcher.BeginInvoke(() => _vm.FillGaps(pending, message: null), DispatcherPriority.Background); }
                _top.SetEditing(_vm.Editing, S.Animations.Wiggle);
                _widgets.SetEditing(_vm.Editing, S.Animations.Wiggle);
                PlaceSearch(); // the search box comes back after Done
            }
            if (e.PropertyName == nameof(LauncherViewModel.CanUndo)) UpdateEditBar();
            if (e.PropertyName == nameof(LauncherViewModel.CurrentPage)) _widgets.PageChanged();
        };

        _home.AppActivated += v => { if (v.AppId is not null) { _resumeFolder = null; LaunchApp(v.AppId, v); } };
        _home.FolderActivated += v => { _menu.Close(); _folder.Open(v, _home.IconRectInRoot(v)); };
        _home.ContextMenuRequested += (v, r) => { if (v is null) ShowBackgroundMenu(r); else if (v.IsFolder) ShowFolderMenu(v, r); else if (v.AppId is not null) ShowAppMenu(v.AppId, v, r, null); };
        _home.CloseMenuRequested += () => _menu.Close();
        _home.BadgeTapped += v => { if (v.AppId is not null) _ = RemovePrompt(v.AppId); };
        _home.VerticalSwipe += down => RunVerticalAction(down ? S.Gestures.DownAction : S.Gestures.UpAction, down);
        _home.VerticalScroll += down => RunVerticalAction(down ? S.Gestures.DownAction : S.Gestures.UpAction, down);
        _home.PinchResized += size => { S.Layout.IconSize = size; _data.SettingsUpdated(); _toast.Show($"Icon size {size:0}"); };

        _folder.AppActivated += (id, v) =>
        {
            // Opened from a folder: coming back to the launcher reopens it (at this page of it).
            _resumeFolder = _folder.FolderTileId;
            _resumeFolderPage = _folder.Page;
            LaunchApp(id, v);
        };
        _folder.ContextMenuRequested += (v, r, folderId) =>
        {
            if (v.AppId is null) return;
            bool smart = _vm.Engine.FindTile(folderId)?.Tile.Folder?.IsSmart == true;
            ShowAppMenu(v.AppId, v, r, smart ? null : folderId);
        };
        _folder.CloseMenuRequested += () => _menu.Close();

        _searchView.OriginTag = id => _lib.NeedsArctoliteTag(id) ? "Arctolite" : null;
        _searchView.AppActivated += (id, v) => { _vm.RecordSearch(_search.Query); _resumeFolder = null; LaunchApp(id, v); };
        _searchView.ContextRequested += (v, r) => { if (v.AppId is not null) ShowAppMenu(v.AppId, v, r, null); };
        _searchView.SuggestionClicked += q => { _search.Query = q; _search.Box.CaretIndex = q.Length; };
        _searchView.ClearHistory += () => { _data.User.RecentSearches.Clear(); _data.UserUpdated(); UpdateSearch(); };
        _searchView.RowActivated += RunSpotlightRow;

        _search.QueryChanged += _ => _searchDebounce.Run(UpdateSearch);
        _search.KeyboardRequested += () => TouchKeyboard.Toggle(_hwnd?.Handle ?? IntPtr.Zero);
        _search.VoiceRequested += async () =>
        {
            _toast.Show("Listening…");
            var (text, error) = await VoiceSearch.ListenAsync();
            _toast.Hide();
            if (error is not null) _toast.Show(error);
            else if (text is not null) { RevealSearch(); _search.Query = text; }
        };
        _search.Box.PreviewKeyDown += SearchKeys;
        // Search opens only when you tap the box or type — never just because keyboard focus landed there
        // (closing Settings or a sheet can move focus, which used to open search over the icons).
        _search.Tapped += () => { if (!_searchRevealed) RevealSearch(focus: false); };
        _search.CloseRequested += () => { CloseSearch(); _home.Focus(); };
        _searchView.DismissRequested += () => { CloseSearch(); _home.Focus(); };

        _top.AddClicked += () => _ = AddFromPlus();
        _top.WindowsClicked += () => OpenSwitcher();
        _top.ExplorerClicked += OpenExplorerButton;
        _top.CenterRequested += () => ToggleGlassCenter();
        _top.CenterScrolled += down => RunVerticalAction(down ? S.Gestures.DownAction : S.Gestures.UpAction, down);
        _top.VolumeClicked += el =>
        {
            _menu.Close(false);
            _quick.Show(QuickFlyout.SoundPanel(OpenUri, (lvl, muted) => _top.SetVolume(lvl, muted)), BoundsInRoot(el), 400);
        };
        _top.BrightnessClicked += el =>
        {
            _menu.Close(false);
            var displays = new DisplayBrightness();
            _quick.Show(QuickFlyout.BrightnessPanel(displays, OpenUri), BoundsInRoot(el), 380, () => { displays.Dispose(); _brightnessLevel = null; });
        };
        _top.VolumeWheel += delta =>
        {
            int steps = WheelSteps(ref _volumeWheelAcc, delta);
            if (steps == 0) return;
            var v = SystemVolume.Get();
            if (v is null) return;
            float next = Math.Clamp(v.Value.level + steps * 0.02f, 0f, 1f);
            SystemVolume.Set(next);
            _top.SetVolume(next, false);
            _toast.Show($"Volume {(int)Math.Round(next * 100)}%");
        };
        _top.BrightnessWheel += delta =>
        {
            // Built-in screen only (fast path); the brightness panel handles external monitors.
            int steps = WheelSteps(ref _brightnessWheelAcc, delta);
            if (steps == 0 || _builtInBrightnessMissing) return;
            // Re-read after a pause, so changes made elsewhere (keys, the slider) aren't overwritten.
            if (_brightnessLevel is null || (DateTime.UtcNow - _lastBrightnessWheel).TotalSeconds > 1) _brightnessLevel = SystemStatus.GetBrightness();
            _lastBrightnessWheel = DateTime.UtcNow;
            if (_brightnessLevel is null) { _builtInBrightnessMissing = true; _toast.Show("Use the brightness button for this screen."); return; }
            _brightnessLevel = Math.Clamp(_brightnessLevel.Value + steps * 5, 0, 100);
            int target = _brightnessLevel.Value;
            _toast.Show($"Brightness {target}%");
            _wheelBrightness.Run(() => Task.Run(() => SystemStatus.SetBrightness(target)));
        };
        _top.ExplorerMenuRequested += el => ShowExplorerMenu(el);
        _dockView.AppActivated += (id, _) => { LaunchApp(id, null); _dockView.MarkRunning(id); };
        _dockView.ContextRequested += (id, _, r) => { if (LauncherViewModel.IsStack(id)) ShowStackMenu(id, r); else ShowAppMenu(id, null, r, null); };
        _dockView.StackActivated += (path, r) => { _menu.Close(); _stack.Open(path, r); };
        _stack.Opened += () => { if (S.General.CloseAfterLaunch) HideLauncher(); };
        _stack.OpenFolderRequested += path => OpenFolder(path);
        _stack.ItemMenuRequested += (path, r) => _menu.Show(Path.GetFileName(path), new List<MenuItemSpec>
        {
            new(Glyph.Open, "Open", () => { try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); _stack.Close(); if (S.General.CloseAfterLaunch) HideLauncher(); } catch (Exception ex) { _toast.Show(ex.Message); } }),
            new(Glyph.FolderOpen, "Show in folder", () => { _stack.Close(); Platform.Shell.OpenFolderAndSelect(path); HideLauncher(); }),
            new(Glyph.Copy, "Copy path", () => { try { Clipboard.SetText(path); _toast.Show("Path copied"); } catch { } }),
        }, r);
        _dockView.SwitcherRequested += () => OpenSwitcher();
        _dockView.MenuDismissRequested += () => _menu.Close();
        _taskStrip.SwitcherRequested += () => OpenSwitcher();
        _taskStrip.TrayRequested += OpenSystemTray;
        _taskStrip.MenuDismissRequested += () => _menu.Close();
        _taskStrip.WindowChosen += h =>
        {
            if (UI.ArctoliteWindows.IsAppWindow(h)) { StepBehindForApp("switched to an Arctolite app"); WindowService.Activate(h); return; } // (out of the way first, so it lands on top)
            WindowService.Activate(h);
            HideLauncher(immediate: true, reason: "switched to another window");
        };
        _taskStrip.ContextRequested += ShowWindowMenu;
        _taskStrip.GroupRequested += ShowGroupPicker;
        _taskStrip.AppName = w => AppForWindow(w) is { } a ? _lib.DisplayName(a) : null;
        _taskStrip.SnapDragStarted += (w, p) => { _menu.Close(false); _snap.Begin(w, p, _root.ActualWidth); };
        _taskStrip.SnapDragMoved += p => _snap.Move(p);
        _taskStrip.SnapDragEnded += p =>
        {
            var w = _snap.Window;
            var (zone, close) = _snap.End(p);
            if (w is null) return;
            if (close) { WindowService.Close(w.Handle); RefreshWindowsSoon(); return; }
            if (zone is { } z) SnapWindow(w.Handle, z, offerOtherSide: true);
        };
        _windowsTimer.Tick += (_, _) => { _windowsTimer.Stop(); RefreshWindows(); };
        WindowTracker.Changed += () => { if (_windowsNeed is not null) RefreshWindows(); };
        _dockView.Rebuilt += () => { if (IsLauncherVisible && !_presencePaused) RefreshWindows(); }; // new dock apps get their dots; settings changes apply
        SizeChanged += (_, _) => { _widgets.Configure(ActualWidth, ActualHeight); PlaceWidgetLayer(); _dockView.ApplySize(); };
        _home.DroppedOnDock += (id, p) => _vm.AddToDock(id, _dockView.IndexAtRoot(p));
        _home.DockHover += on => _dockView.SetDropHighlight(on);
        _switcher.WindowChosen += h =>
        {
            if (UI.ArctoliteWindows.IsAppWindow(h)) { StepBehindForApp("switched to an Arctolite app"); WindowService.Activate(h); return; } // (out of the way first, so it lands on top)
            WindowService.Activate(h); // while we still own the foreground
            HideLauncher(immediate: true, reason: "switched to another window");
        };
        _switcher.SplitRequested += (h, zone) => SnapWindow(h, zone, offerOtherSide: true);
        _switcher.CloseBlocked += h =>
        {
            // The app asked a question (e.g. "Save changes?") instead of closing: step aside so it can be answered.
            WindowService.Activate(h);
            HideLauncher(immediate: true, reason: "a window asked a question while closing");
        };
        _switcher.Closed += () => { if (IsLauncherVisible) { Keyboard.Focus(this); _home.Focus(); } };
        _top.SettingsClicked += () => OpenSettings();
        // Drag the window bar's edge: bigger or smaller (saved when you let go).
        _taskStrip.Resized += (h, w) =>
        {
            S.Layout.TaskStripHeight = Math.Round(h);
            if (double.IsFinite(w)) S.Layout.TaskStripButtonWidth = Math.Round(w);
            _taskStrip.Configure(S.Gestures.LongPressMs, S.Gestures.DragThreshold, S.Layout.TaskStripHeight, S.Layout.TaskStripButtonWidth, S.Layout.TaskStripShowTitles);
        };
        _taskStrip.ResizeFinished += () => { _data.SaveSettingsQuietly(); PlaceWidgetLayer(); };
        // Edit mode in the top bar: remove items (with Undo) and drag them around, like Home Screen icons.
        _top.EditRequested += () => _vm.Editing = true;
        _top.ClockCustomizeRequested += () => _ = HomeClockSheet.Show(this);
        _top.ItemRemoved += key =>
        {
            // Undo puts back exactly what was on (the time without the date stays that way).
            var l = S.Layout;
            var before = (l.ShowClock, l.ShowDate, l.ShowStatusIcons, l.ShowBattery, l.SearchBar, S.Gestures.GlassCenter);
            TopBar.SetShown(S, key, false);
            ApplyTopBar();
            _toast.Show($"{TopBar.Name(key)} removed. Add it back with “Top bar” while editing.", "Undo", () =>
            {
                TopBar.SetShown(S, key, true);
                (l.ShowClock, l.ShowDate, l.ShowStatusIcons, l.ShowBattery, l.SearchBar, S.Gestures.GlassCenter) = before;
                ApplyTopBar();
            });
        };
        _top.ItemsReordered += (left, right) =>
        {
            S.Layout.TopBarLeft = left;
            S.Layout.TopBarRight = right;
            _data.SaveSettingsQuietly();
        };
        _top.PowerClicked += () => _ = UI.Sheets.PowerMenu(this, RunPower);
        _top.CloseClicked += () => { if (S.General.CloseButtonExits) QuitFromCloseButton(); else HideLauncher(); };
        // 3.15: minimise, left of the X: tucks the launcher away like switching to another window does (minimized with
        // a taskbar button when "Keep on the taskbar" is on, otherwise hidden; the hotkey, tray or gesture brings it back).
        _top.MinimizeClicked += () => HideLauncher(reason: "minimise button");
        _top.StatusClicked += () => { if (S.Gestures.GlassCenter) ToggleGlassCenter(); else _ = UI.Sheets.ControlCenter(this, RunPower); };

        _clock.Tick += (_, _) => { _top.UpdateClock(); _widgets.Tick(); };
        // 3.17: shown but nobody can see it (minimised, covered, other virtual desktop, display off, locked): the clock,
        // widgets, status, window list and wallpaper motion pause, and catch up the moment it's seen again.
        try { UI.Seen.Presence.For(this).Changed += (_, _) => OnPresenceChanged(); }
        catch (Exception ex) { Log.Warn("Presence: " + ex.Message); } // never in the way of start-up: Home just never pauses
        _status.Tick += async (_, _) => await RefreshStatus();
        _corner.Triggered += () => ShowLauncher();
        _bg.Problem += m => { if (IsLauncherVisible) _toast.Show(m); };
        _settings.Closed += () => { Dispatcher.BeginInvoke(CheckFocusLoss, DispatcherPriority.Background); _home.Rebuild(false); _home.FocusFirstTile(); };

        SystemEvents.SessionSwitch += (_, e) =>
        {
            bool locked = e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect;
            if (!locked) Dispatcher.BeginInvoke(() => { if (IsLauncherVisible) { PositionOnTargetScreen(); Activate(); } });
        };
        Deactivated += (_, _) => CheckFocusLoss();
        // Waiting behind an Arctolite app and Windows activates the launcher (the app closed or was minimized, Alt+Tab,
        // its taskbar button): it's the window in use again, so it goes back on top.
        Activated += (_, _) =>
        {
            if (!_behindApp) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (!_behindApp || !IsActive || UI.ArctoliteWindows.HandingOff || UI.ArctoliteWindows.AppInFront) return;
                Log.Note("Launcher in front again: activated from behind an Arctolite app");
                ShowLauncher();
            }, DispatcherPriority.ApplicationIdle);
        };
        _behindCheck.Tick += (_, _) => CheckBehind();
        _sheets.AllClosed += () => Dispatcher.BeginInvoke(CheckFocusLoss, DispatcherPriority.Background);
        AllowDrop = true;
        Drop += OnFilesDropped;
        DragOver += OnFilesDragOver;
        DragLeave += (_, e) =>
        {
            // DragLeave also fires when moving between child elements: only clear when the pointer left the window.
            var p = e.GetPosition(this);
            if (p.X <= 0 || p.Y <= 0 || p.X >= ActualWidth || p.Y >= ActualHeight) { ClearDropHover(); _toast.Hide(); }
        };
        _stack.DragStarting += () => _menu.Close(false);
        _lib.NewAppsInstalled += OnNewAppsInstalled;
        _home.AddAppsRequested += () => _ = AddApps();
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewTextInput += OnPreviewTextInput;
        DpiChanged += (_, _) => { if (Shown) Dispatcher.BeginInvoke(PositionOnTargetScreen, DispatcherPriority.Background); QueueColumnBottoms(); };
        StateChanged += (_, _) =>
        {
            if (_settingState) return;
            if (WindowState == WindowState.Minimized && !_minimizedToTaskbar)
            {
                // Minimized from the taskbar button (or Win+D): finish hiding without animation.
                _hiding = true;
                FinishHide(alreadyMinimized: true, reason: "minimized from the taskbar");
            }
            else if (WindowState != WindowState.Minimized && _minimizedToTaskbar)
            {
                // Restored by clicking Arctolite Launch on the taskbar (or Alt+Tab).
                if (WindowState == WindowState.Maximized) SetState(WindowState.Normal);
                ShowLauncher();
            }
        };
        SizeChanged += (_, _) => _bgDebounce.Run(ApplyBackground);
        Closing += (_, e) =>
        {
            if (_app.IsExiting) return;
            e.Cancel = true;
            // Close from the taskbar button or Alt+F4: quit, like the X (unless set to just tuck away).
            if (S.General.CloseButtonExits) Dispatcher.BeginInvoke(QuitFromCloseButton);
            else HideLauncher();
        };

        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (Shown) PositionOnTargetScreen();
            PlaceEdgeHandle();
            FullScreenLookSoon(); // (the 3 s re-place used to pick this up)
        });
        SystemEvents.PowerModeChanged += (_, e) => Dispatcher.BeginInvoke(() =>
        {
            if (e.Mode == PowerModes.StatusChange) { ApplyLowPower(); _ = RefreshStatus(); }
            if (e.Mode == PowerModes.Resume) { Platform.Efficiency.Wake("resume"); _ = _lib.RescanAsync(); PlaceEdgeHandle(); }
        });
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility)
                Dispatcher.BeginInvoke(() => { Theme.Apply(S); ApplyBackground(); });
        };
    }

    /// <summary>
    /// Hides the launcher when another app took focus. Never while settings or a sheet are open (dialogs, the touch
    /// keyboard and notification center steal focus briefly); re-checked when they close. The decision waits until
    /// things settle, and screen dimming, the lock screen and standby (no foreground window) don't count.
    /// </summary>
    DateTime _shownAt;

    /// <summary>A window's process and class, for the log ("explorer.exe, Shell_TrayWnd").</summary>
    static string WindowInfo(IntPtr h)
    {
        try
        {
            Native.GetWindowThreadProcessId(h, out var pid);
            var cls = new System.Text.StringBuilder(128);
            _ = GetClassName(h, cls, cls.Capacity);
            string name = "?";
            try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; } catch { }
            return $"{name}, {cls}";
        }
        catch { return "unknown window"; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder name, int max);

    void CheckFocusLoss()
    {
        if (!S.General.HideOnFocusLoss || _suppressHide > 0 || !IsLauncherVisible || _home.IsDragging || IsActive || InSetupMode) return;
        if (_settings.IsOpen || _sheets.IsOpen) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (IsActive || !IsLauncherVisible || _sessionLocked || _settings.IsOpen || _sheets.IsOpen || _suppressHide > 0 || InSetupMode) return;
            var fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return;
            if (_hwnd is not null && fg == _hwnd.Handle) return;
            // Our own windows (Arctolite Center, the pin guide) open on top of the launcher; they don't mean "switched away".
            Native.GetWindowThreadProcessId(fg, out var fgPid);
            if (fgPid == Environment.ProcessId && !UI.ArctoliteWindows.IsAppWindow(fg) && !UI.FilesWindow.IsFilesWindow(fg) && !UI.Player.PlayerWindow.IsPlayerWindow(fg) && !UI.Photos.PhotosWindow.IsPhotosWindow(fg) && !UI.Browser.BrowserWindow.IsBrowserWindow(fg)) return;
            if ((DateTime.UtcNow - _shownAt).TotalSeconds < 3)
            {
                Log.Note("Kept the launcher open: " + WindowInfo(fg) + " took focus right after it opened");
                return;
            }
            HideLauncher(reason: "another window took focus (" + WindowInfo(fg) + ")");
        }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Creates the window handle and the services that need it, without showing anything.</summary>
    public void Initialize()
    {
        var helper = new WindowInteropHelper(this);
        helper.EnsureHandle();
        _hwnd = HwndSource.FromHwnd(helper.Handle);
        AppIdentity.ApplyToWindow(helper.Handle);
        _hotkey = new HotkeyService(_hwnd);
        _hotkey.Pressed += () => { if (!S.Activation.Paused) Toggle(); };
        _sys = new SystemEventsHook(_hwnd);
        _sys.PostureChanged += tablet =>
        {
            if (S.Activation.Paused) return;
            if (tablet && S.Activation.OpenOnTabletPosture) ShowLauncher();
            else if (!tablet && S.Activation.DismissOnLaptopPosture) HideLauncher();
        };
        _sys.ThemeChanged += () => { Theme.Apply(S); ApplyBackground(); };
        _centerHotkey = new HotkeyService(_hwnd, 0x4C49);
        _centerHotkey.Pressed += () => { if (!S.Activation.Paused && S.Gestures.GlassCenter) ToggleGlassCenter(); };
        _fullscreenWatch.Tick += (_, _) => PlaceCenterHandle();
        _fullscreenSoon.Tick += (_, _) =>
        {
            // A look right after the event, and one a moment later (a game switches to exclusive mode after activating).
            _fullscreenSoon.Stop();
            PlaceCenterHandle();
            if (++_fullscreenLook == 1 && _fullscreenNeed is not null) { _fullscreenSoon.Interval = TimeSpan.FromSeconds(2); _fullscreenSoon.Start(); }
        };
        _sys.WorkAreaChanged += FullScreenLookSoon;
        _switchHotkey = new HotkeyService(_hwnd, 0x4C48);
        _switchHotkey.Pressed += () => { if (!S.Activation.Paused) OpenSwitcher(); };
        UI.ArctoliteWindows.Closed += OnAppWindowClosed;
        UI.ArctoliteWindows.Activated += _ => Dispatcher.BeginInvoke(RaiseEdgePanels, DispatcherPriority.Background);
        // The launcher never covers an Arctolite app: one that comes to the front some other way (a notification, Alt+Tab,
        // a window that opened late) has the launcher step behind it, rather than be put away.
        UI.ArctoliteWindows.Activated += w => { if (IsLauncherVisible && !_app.IsExiting) StepBehindForApp("an Arctolite app came to the front (" + w.Title + ")"); };
        _touchpad = new TouchpadService(_hwnd);
        _touchpad.HorizontalScroll += OnTouchpadScroll;
        _touchpad.MultiFingerSwipe += OnMultiFingerSwipe;
        ApplySettings(initial: true);
        // Notifications: history, banners, Live Activities; tapping one opens its app at its deep link.
        try { UI.Notifications.NotificationHub.Start((key, arg) => OpenBuiltIn(key, arg)); } catch (Exception ex) { Log.Warn("Notifications: " + ex.Message); }
    }

    // ───────────────────────────── settings application ─────────────────────────────

    /// <summary>
    /// "Use AI features" switched: Arctolite AI's tile leaves Home, the dock, search and the App Library (off), or comes
    /// back (on) — onto Home again unless you'd hidden it or removed it from Home yourself.
    /// </summary>
    void OnAIGateChanged(bool on)
    {
        try
        {
            if (on)
            {
                var id = AIGate.ShortcutId;
                bool exists = _data.User.CustomEntries.Any(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
                var o = _data.User.Find(id);
                if (FeatureGateRules.RestoreAITile(exists, o?.Hidden == true, o?.RemovedFromHome == true))
                {
                    _data.User.Get(id).AddedToHome = true;
                    _data.UserUpdated();
                }
            }
            _lib.RefreshFromUserData(); // the library leaves the AI entry out while AI is off; Home and the dock follow
        }
        catch (Exception ex) { Log.Warn("AI switch: " + ex.Message); }
    }

    void ApplySettings(bool initial = false)
    {
        // The global switches (their effects: FeatureGateEffects and OnAIGateChanged).
        AIGate.Apply(S.General);
        MicrophoneGate.Apply(S.General);
        Arctolite.Core.Settings.DeviceProfile.Apply(S.Advanced.DeviceClass); // Settings › Advanced › Device class
        Theme.Apply(S);
        SharedAccent.Save(S.General);
        Anim.Configure(S.Animations);
        ApplyLowPower();
        _top.Configure(S);
        _widgets.Configure(ActualWidth, ActualHeight);
        ApplyGridEdges(); // the icon gap or grid margin may have changed without the widget space changing
        _search.Configure(S.Search);
        PlaceSearch();
        // You changed the grid (rows, columns, icon size…): every page is refilled in order afterwards, so no
        // near-empty pages are left behind (Undo in the edit bar puts it back).
        var l = S.Layout;
        var gridSig = $"{l.AutoGrid}|{l.FixedColumns}|{l.LandscapeColumns}|{l.LandscapeRows}|{l.PortraitColumns}|{l.PortraitRows}|{l.IconSize}|{l.HorizontalSpacing}|{l.VerticalSpacing}|{l.MarginHorizontal}|{l.MarginVertical}|{l.ShowLabels}|{l.WrapLabels}|{l.LabelLines}|{l.LabelSize}";
        bool gridChanged = !initial && _gridSig is not null && gridSig != _gridSig;
        _gridSig = gridSig;
        var beforeGrid = gridChanged ? _vm.Engine.Doc.DeepClone() : null;
        _home.Rebuild(false);
        if (gridChanged && !_vm.Editing) _vm.FillGaps(beforeGrid, message: null);
        if (_folder.IsOpen) _folder.Refresh(false);
        _bgDebounce.Run(ApplyBackground);

        var sig = $"{S.Keyboard.HotkeyEnabled}|{S.Keyboard.HotkeyModifiers}|{S.Keyboard.HotkeyKey}|{S.Activation.Paused}";
        if (sig != _hotkeySig && _hotkey is not null)
        {
            _hotkeySig = sig;
            if (!_hotkey.Apply(S.Keyboard.HotkeyEnabled && !S.Activation.Paused, S.Keyboard.HotkeyModifiers, S.Keyboard.HotkeyKey) && !initial)
                _toast.Show(_hotkey.LastError ?? "That shortcut is unavailable.");
        }
        var k = S.Keyboard;
        var sig2 = $"{k.SwitcherHotkeyEnabled}|{k.SwitcherHotkeyModifiers}|{k.SwitcherHotkeyKey}|{S.Activation.Paused}";
        if (sig2 != _switchSig && _switchHotkey is not null)
        {
            _switchSig = sig2;
            if (!_switchHotkey.Apply(k.SwitcherHotkeyEnabled && !S.Activation.Paused, k.SwitcherHotkeyModifiers, k.SwitcherHotkeyKey) && !initial)
                _toast.Show(_switchHotkey.LastError ?? "That shortcut is unavailable.");
        }
        var sig3 = $"{k.CenterHotkeyEnabled}|{k.CenterHotkeyModifiers}|{k.CenterHotkeyKey}|{S.Activation.Paused}|{S.Gestures.GlassCenter}";
        if (sig3 != _centerSig && _centerHotkey is not null)
        {
            _centerSig = sig3;
            if (!_centerHotkey.Apply(k.CenterHotkeyEnabled && S.Gestures.GlassCenter && !S.Activation.Paused, k.CenterHotkeyModifiers, k.CenterHotkeyKey) && !initial)
                _toast.Show(_centerHotkey.LastError ?? "That shortcut is unavailable.");
        }
        PlaceCenterHandle();
        // Scroll at the top edge of any screen → Arctolite Center.
        // Edges of any screen, over any app: top (scroll or touch swipe down) → Arctolite Center; bottom (scroll) → open windows.
        bool topEdge = S.Gestures.GlassCenter && S.Gestures.GlassCenterTopEdgeScroll;
        bool bottomEdge = S.Gestures.BottomEdgeScroll;
        bool edgeScroll = (topEdge || bottomEdge) && !S.Activation.Paused;
        if (edgeScroll && _edgeScroll is null)
        {
            _edgeScroll = new TopEdgeScroll(
                p => Dispatcher.BeginInvoke(() => { var c = EnsureGlassCenter(); if (!c.IsOpenOrJustClosed) c.Open(p); }),
                _ => Dispatcher.BeginInvoke(OpenSwitcherFromScroll));
            _edgeScroll.Start();
        }
        else if (!edgeScroll && _edgeScroll is not null) { _edgeScroll.Dispose(); _edgeScroll = null; }
        if (_edgeScroll is not null) { _edgeScroll.TopEnabled = topEdge; _edgeScroll.BottomEnabled = bottomEdge; }
        _dockView.Visibility = S.Layout.ShowDock ? Visibility.Visible : Visibility.Collapsed;
        _dockView.ShowSwitcherButton = !S.Layout.ShowTaskStrip;
        _dockView.Rebuild();
        _taskStrip.Visibility = S.Layout.ShowTaskStrip ? Visibility.Visible : Visibility.Collapsed;
        _taskStrip.Group = S.Layout.GroupWindows;
        _taskStrip.Configure(S.Gestures.LongPressMs, S.Gestures.DragThreshold, S.Layout.TaskStripHeight, S.Layout.TaskStripButtonWidth, S.Layout.TaskStripShowTitles);
        PlaceTaskStrip();
        _stack.MaxFiles = S.Layout.StackMaxFiles;
        _corner.Configure(S.Activation.HotCorner, S.Activation.HotCornerDelayMs, !S.Activation.Paused && !IsLauncherVisible);
        if (_touchpad is not null) { _touchpad.Enabled = true; _touchpad.ThreeFingerEnabled = S.Gestures.TouchpadThreeFinger; }
        _app.Tray?.Sync(S.Activation.Paused, S.Startup.LaunchAtLogin);
        if (_app.Tray is not null) _app.Tray.Visible = S.Activation.TrayIcon;
        if (StartupService.IsEnabled() != S.Startup.LaunchAtLogin) StartupService.Set(S.Startup.LaunchAtLogin);
        PlaceEdgeHandle();
        _perf.SetActive(S.Performance.ShowPerformanceOverlay && IsLauncherVisible);
        if (Shown && !initial) PositionOnTargetScreen();
        if (ShowInTaskbar != S.General.TaskbarButton && !InSetupMode) // (the intro and setup keep a taskbar button: LauncherWindow.Intro.cs)
        {
            ShowInTaskbar = S.General.TaskbarButton;
            if (!IsLauncherVisible && !_behindApp) { if (S.General.TaskbarButton) ParkOnTaskbar(); else { _minimizedToTaskbar = false; Hide(); } }
        }
        UpdateEditBar();
        if (Math.Abs(_lastFontScale - Theme.FontScale) > 0.001)
        {
            _lastFontScale = Theme.FontScale;
            if (!initial) _settingsRefresh.Run(() => _settings.Refresh());
        }
    }

    void ApplyLowPower()
    {
        var bat = SystemStatus.GetBattery();
        Anim.LowPower = S.Performance.BatterySaver switch
        {
            BatterySaver.Always => true,
            BatterySaver.Auto => bat.Present && !bat.OnAc,
            _ => false,
        };
    }

    void ApplyBackground()
    {
        if (_hwnd is null) return;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var w = S.Wallpaper;
        bool supportsBackdrop = Environment.OSVersion.Version.Build >= 22621;
        int backdrop = w.Mode switch { WallpaperMode.SystemAcrylic => 3, WallpaperMode.SystemMica => 2, _ => 1 };
        if (backdrop != 1 && !supportsBackdrop)
        {
            var copy = new WallpaperSettings { Mode = WallpaperMode.BlurredWindowsWallpaper, Blur = Math.Max(30, w.Blur), Brightness = w.Brightness, Contrast = w.Contrast, Saturation = w.Saturation, Opacity = w.Opacity, AutoAppearance = w.AutoAppearance };
            _bg.Apply(copy, ActualWidth * dpi, Anim.LowPower);
            backdrop = 1;
        }
        else _bg.Apply(w, ActualWidth * dpi, Anim.LowPower);
        SetBackdrop(backdrop);
    }

    void SetBackdrop(int type)
    {
        if (_hwnd is null) return;
        var key = (type, Theme.IsDark);
        if (key == _lastBackdrop) return;
        _lastBackdrop = key;
        try
        {
            int dark = Theme.IsDark ? 1 : 0;
            Native.DwmSetWindowAttribute(_hwnd.Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            if (type == 1)
            {
                Background = Brushes.Black;
                if (_hwnd.CompositionTarget is not null) _hwnd.CompositionTarget.BackgroundColor = Colors.Black;
            }
            else
            {
                Background = Brushes.Transparent;
                if (_hwnd.CompositionTarget is not null) _hwnd.CompositionTarget.BackgroundColor = Colors.Transparent;
                var margins = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                Native.DwmExtendFrameIntoClientArea(_hwnd.Handle, ref margins);
            }
            if (Environment.OSVersion.Version.Build >= 22621)
                Native.DwmSetWindowAttribute(_hwnd.Handle, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int));
        }
        catch (Exception ex) { Log.Warn("Backdrop: " + ex.Message); }
    }

    void PlaceSearch()
    {
        _top.SearchSlot.Child = null;
        _bottomSearch.Child = null;
        // In the top bar the search fills its slot (which shrinks so nothing to its right is cut off).
        bool topSearch = S.Layout.SearchBar != BarPosition.Bottom;
        _search.Width = topSearch ? double.NaN : S.Layout.SearchBarWidth;
        _search.HorizontalAlignment = topSearch ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        if (S.Layout.SearchBar == BarPosition.Bottom) _bottomSearch.Child = _search;
        else _top.SearchSlot.Child = _search;
        bool hidden = S.Layout.SearchBar == BarPosition.Hidden && !_searchRevealed && _search.Query.Length == 0;
        _top.SetSearchRevealed(!hidden);
        _search.Visibility = hidden || _vm.Editing ? Visibility.Collapsed : Visibility.Visible;
        _bottomSearch.Visibility = _bottomSearch.Child is null ? Visibility.Collapsed : Visibility.Visible;
        _bottomSearch.HorizontalAlignment = HorizontalAlignment.Center;
        _bottomSearch.Margin = new Thickness(0, 0, 0, 18);
        QueueColumnBottoms();
        PlaceSearchBand();
    }

    bool _bandQueued;

    void QueueSearchBand()
    {
        if (_bandQueued || _bandOff) return;
        _bandQueued = true;
        // Background: below input and rendering, so placing the bar can never starve the window.
        Dispatcher.BeginInvoke(() => { _bandQueued = false; PlaceSearchBand(); }, DispatcherPriority.Background);
    }

    /// <summary>
    /// The search bar is centred over the app grid and exactly as wide as its icons (left edge of the first column
    /// to the right edge of the last), at any size, scale or orientation: in the top bar, or at the bottom. In the top
    /// bar with no widgets on the right it fills the bar's free room instead (Center button to status icons).
    /// </summary>
    bool _bandOff;
    int _bandCount;
    DateTime _bandWindow;

    void PlaceSearchBand()
    {
        if (_bandOff) return;
        if (SafeMode) { _bandOff = true; _top.SetSearchBand(null, null); return; }
        // Placing the bar changes the top bar, which can change the grid: if that ever feeds back on itself, stop.
        var now = DateTime.UtcNow;
        if (now - _bandWindow > TimeSpan.FromSeconds(2)) { _bandWindow = now; _bandCount = 0; }
        if (++_bandCount > 40)
        {
            _bandOff = true;
            Log.Note("Search bar placement kept changing: left in the top bar's own layout for this session");
            try { _top.SetSearchBand(null, null); } catch (Exception ex) { Log.Error("Search bar", ex); }
            return;
        }
        try
        {
            if (_home.IconBand() is not { } band || !_home.IsVisible || !_top.IsVisible)
            {
                if (_home.IconBand() is null) _top.SetSearchBand(null, null);
                return;
            }
            var l = _home.TranslatePoint(new Point(band.Left, 0), _top).X;
            var r = _home.TranslatePoint(new Point(band.Right, 0), _top).X;
            // No widgets on the right (the default): the bar fills the room from the Center button to the status icons.
            _top.SetSearchBand(l, r, fill: !_widgets.HasRightWidgets);
            if (_bottomSearch.Child is not null && _bottomSearch.Parent is UIElement host)
            {
                var bl = _home.TranslatePoint(new Point(band.Left, 0), host).X;
                var br = _home.TranslatePoint(new Point(band.Right, 0), host).X;
                _bottomSearch.HorizontalAlignment = HorizontalAlignment.Left;
                _bottomSearch.Margin = new Thickness(Math.Round(bl), 0, 0, 18);
                _search.Width = Math.Max(160, Math.Round(br - bl));
                QueueColumnBottoms(); // it moved: the widget columns re-check what they overlap
            }
        }
        catch (InvalidOperationException) { } // not in the same visual tree yet
        catch (Exception ex) { _bandOff = true; Log.Error("Search bar placement", ex); try { _top.SetSearchBand(null, null); } catch { } }
    }

    void PlaceEdgeHandle()
    {
        var mode = S.Gestures.EdgeHandle;
        if (mode == EdgeHandle.Top)
        {
            // The top edge is Arctolite Center's: a saved Top moves to a side Arctolite Edges isn't using (or off).
            try { mode = LauncherHandleRules.MoveOffTop(mode, UI.Apps.Edges.EdgesApp.Config); }
            catch (Exception ex) { Log.Warn("Edge handle: " + ex.Message); mode = EdgeHandle.Left; }
            S.Gestures.EdgeHandle = mode;
            Dispatcher.BeginInvoke(() => _data.SettingsUpdated());
        }
        bool want = mode != EdgeHandle.Off && !S.Activation.Paused && !IsLauncherVisible;
        if (!want) { _edge?.Hide(); return; }
        if (_edge is null)
        {
            _edge = new EdgeHandleWindow();
            _edge.Activate += () => ShowLauncher();
        }
        var screen = TargetScreen();
        _edge.Show();
        var dpi = VisualTreeHelper.GetDpi(_edge).DpiScaleX;
        _edge.Place(mode, screen.WorkingArea, dpi);
    }

    // ───────────────────────────── show / hide ─────────────────────────────

    System.Windows.Forms.Screen TargetScreen()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        switch (S.Display.Target)
        {
            case DisplayTarget.UnderCursor:
                Native.GetCursorPos(out var p);
                return System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(p.X, p.Y));
            case DisplayTarget.Specific:
                return screens.FirstOrDefault(s => s.DeviceName == S.Display.DeviceName) ?? System.Windows.Forms.Screen.PrimaryScreen ?? screens[0];
            default:
                return System.Windows.Forms.Screen.PrimaryScreen ?? screens[0];
        }
    }

    void PositionOnTargetScreen()
    {
        if (_hwnd is null) return;
        var b = TargetScreen().Bounds;
        // Waiting behind an Arctolite app: resize/move only, never back on top of it.
        // During the intro and setup it's an ordinary window (not topmost): resize/move only.
        if (_behindApp || InSetupMode) Native.SetWindowPos(_hwnd.Handle, IntPtr.Zero, b.X, b.Y, b.Width, b.Height, Native.SWP_NOACTIVATE | Native.SWP_NOZORDER);
        else Native.SetWindowPos(_hwnd.Handle, Native.HWND_TOPMOST, b.X, b.Y, b.Width, b.Height, Native.SWP_NOACTIVATE);
    }

    public void Toggle()
    {
        // The intro or setup behind another window (it isn't topmost then): the hotkey brings it back in front.
        if (IsLauncherVisible && InSetupMode && !IsActive) ShowLauncher();
        else if (IsLauncherVisible) HideLauncher();
        else ShowLauncher();
    }

    public void ShowLauncher(string? settingsCategory = null)
    {
        bool interruptedHide = _hiding;
        _hiding = false;
        // Back from an Arctolite app it waited behind: it's already there, same page and folder — just on top again
        // and focused, no entrance animation.
        bool fromBehind = _behindApp && Shown;
        if (_behindApp)
        {
            _behindApp = false;
            _behindCheck.Stop();
            Topmost = WantsTopmost;
            if (fromBehind) _bg.OnShown();
        }
        // Coming back from the taskbar the window may already be restored (Normal) — it still needs the full show.
        bool fromTaskbar = _minimizedToTaskbar;
        bool wasVisible = Shown && !interruptedHide && !fromTaskbar;
        _minimizedToTaskbar = false;
        if (WindowState == WindowState.Minimized) SetState(WindowState.Normal);
        if (interruptedHide && _launchedTile is not null)
        {
            Anim.Set(_launchedTile.ScaleT, ScaleTransform.ScaleXProperty, 1);
            Anim.Set(_launchedTile.ScaleT, ScaleTransform.ScaleYProperty, 1);
            Anim.Set(_launchedTile, OpacityProperty, 1);
            _launchedTile = null;
        }
        _openWatch = Stopwatch.StartNew();
        _shownAt = DateTime.UtcNow;
        CompositionTarget.Rendering += MeasureFirstFrame;
        PositionOnTargetScreen();
        if (!wasVisible)
        {
            if (!IsVisible) Show();
            PositionOnTargetScreen();
            _bg.OnShown();
            Anim.Set(_content, OpacityProperty, 0);
            Anim.Set(_contentScale, ScaleTransform.ScaleXProperty, 1.04);
            Anim.Set(_contentScale, ScaleTransform.ScaleYProperty, 1.04);
            Anim.Set(_bg, OpacityProperty, 0);
            Anim.Fade(_bg, 1, 200);
            Anim.Fade(_content, 1, 220);
            Anim.Scale(_contentScale, 1, 360, Anim.Spring);
            RestoreResume();
            QueueSearchBand();
            _home.PlayEntrance();
        }
        Activate();
        if (_hwnd is not null && !Native.SetForegroundWindow(_hwnd.Handle)) WindowService.ActivateFromBackground(_hwnd.Handle); // (from an edge panel, over a full-screen app)
        try { UI.Apps.Edges.EdgesApp.LauncherShown(); } catch (Exception ex) { Log.Warn("Assist raise: " + ex.Message); } // keep the Assist ball above the home screen
        CalendarIconClock.Check(); // the Calendar icon's date (a missed midnight while hidden)
        _top.UpdateClock();
        _clock.Start();
        _status.Start();
        _ = RefreshStatus();
        _corner.Configure(S.Activation.HotCorner, S.Activation.HotCornerDelayMs, false);
        _edge?.Hide();
        PlaceCenterHandle(); // the bottom panel steps aside while the launcher is open; Arctolite Center's handle stays, above it
        _perf.SetActive(S.Performance.ShowPerformanceOverlay);
        if (!_lib.StartupScanPending && (DateTime.Now - _lib.LastScan).TotalMinutes > 5) _ = _lib.RescanAsync();
        if (!wasVisible || fromBehind) _dockView.Rebuild(); // recent apps change as you use the PC
        Dispatcher.BeginInvoke(RefreshWindows, DispatcherPriority.Background); // (starts following window events)
        Keyboard.Focus(this);
        if (settingsCategory is not null) OpenSettings(settingsCategory);
        else if ((!wasVisible || fromBehind) && !InSetupMode) _home.Focus(); // (the intro or setup keeps its focus)

        bool justUpdated = false;
        if (S.General.LastRunVersion != Storage.Version)
        {
            bool updated = justUpdated = S.General.LastRunVersion is not null || S.General.FirstRunDone; // 1.0.0 didn't record its version
            S.General.LastRunVersion = Storage.Version;
            _data.SettingsUpdated();
            if (updated) _toast.Show($"{Brand.Name} updated to version {Storage.Version}. Your apps, layout and settings are just as you left them.");
        }
        else if (_app.CrashedLastTime)
        {
            _app.CrashedLastTime = false;
            _toast.Show($"{Brand.Name} closed unexpectedly last time. Details are in the log (Settings › Advanced).");
        }
        else if (_data.RecoveryNotes.Count > 0)
        {
            _toast.Show(string.Join(" ", _data.RecoveryNotes));
            _data.RecoveryNotes.Clear();
        }
        if (!S.General.FirstRunDone && !_welcomeShown)
        {
            _welcomeShown = true;
            Dispatcher.BeginInvoke(FirstRunFlow, DispatcherPriority.Background); // the paged intro, setup, then Choose your apps
        }
        else if (S.General.FirstRunDone && !_pickerShowing && !_sheets.IsOpen && AppPickerDue())
        {
            // "Choose your apps" (first run after an install relaunch), "New apps" after an update, or Home's app choice.
            Dispatcher.BeginInvoke(async () => await ShowAppPickerIfDue(), DispatcherPriority.Background);
        }
        else if (S.General.FirstRunDone && S.General.PendingTaskbarPin)
        {
            Dispatcher.BeginInvoke(ContinuePinning, DispatcherPriority.Background);
        }
        else if (settingsCategory is null && OfferWhatsNewIfDue(justUpdated)) { } // once, for people who set up before the intro existed
        else if (settingsCategory is null && OfferTutorialIfDue(justUpdated)) { } // once, for people who set up before the tutorial existed
        else if (S.General.FirstRunDone && !S.General.PinPromptDone && !_pinPromptShown && settingsCategory is null)
        {
            _pinPromptShown = true;
            Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(600);
                if (!IsLauncherVisible || _sheets.IsOpen) { _pinPromptShown = false; return; }
                var r = await UI.Sheets.PinPrompt(this);
                if (r is null && !IsLauncherVisible) { _pinPromptShown = false; return; } // dismissed by closing the launcher: ask next time
                S.General.PinPromptDone = true;
                _data.SettingsUpdated();
                if (r is null) { _toast.Show("You can do this any time in Settings › Startup behavior."); return; }
                if (r.Value.start) { S.General.StartMenuShortcut = true; PinService.AddToStartMenu(true); }
                if (r.Value.taskbar) await PinToTaskbar();
                else if (r.Value.start) _toast.Show($"Added to Start. Find it under All apps or type {Brand.Name}.");
            }, DispatcherPriority.Background);
        }
    }

    void MeasureFirstFrame(object? sender, EventArgs e)
    {
        CompositionTarget.Rendering -= MeasureFirstFrame;
        if (_openWatch is null) return;
        LastOpenMs = _openWatch.Elapsed.TotalMilliseconds;
        Log.Info($"Launcher open: {LastOpenMs:0} ms to first frame");
        _openWatch = null;
    }

    void SetState(WindowState state)
    {
        _settingState = true;
        try { WindowState = state; }
        finally { _settingState = false; }
    }

    /// <summary>
    /// With the taskbar button on: the window stays alive minimized, so Arctolite Launch has a taskbar button you can
    /// click (also used at sign-in when the launcher starts hidden).
    /// </summary>
    public void ParkOnTaskbar()
    {
        if (!S.General.TaskbarButton) return;
        _minimizedToTaskbar = true;
        if (!IsVisible)
        {
            ShowActivated = false;
            SetState(WindowState.Minimized);
            Show();
            ShowActivated = true;
        }
        else SetState(WindowState.Minimized);
    }

    public void HideLauncher(bool immediate = false, string? reason = null)
    {
        if (!Shown || _hiding) return;
        if (reason is not null) Log.Note("Launcher hidden: " + reason);
        _hiding = true;
        OnLauncherHiding(); // hidden apps lock again (LauncherWindow.Privacy.cs)
        _quick.Close();
        _brightnessLevel = null;
        _builtInBrightnessMissing = false;
        if (_snap.IsOpen) _snap.End(null);
        _switcher.Close(animate: false);
        _stack.Close();
        _menu.Close(false);
        CloseFolderRemembering();
        _settings.Visibility = Visibility.Collapsed;
        if (!InSetupMode) _sheets.CancelTop(); // the intro and setup stay just as they were, to come back to
        void Done() => FinishHide(alreadyMinimized: false, reason: null);
        if (immediate || !Anim.Active || _behindApp) { Done(); return; } // (behind an app nobody sees it go)
        Anim.Fade(_content, 0, 170);
        Anim.Scale(_contentScale, 1.03, 170, Anim.EaseIn);
        Anim.Fade(_bg, 0, 190, Done);
    }

    /// <summary>Everything that happens once the launcher is out of the way (hidden, or minimized to the taskbar).</summary>
    void FinishHide(bool alreadyMinimized, string? reason)
    {
        {
            if (!_hiding) return; // re-shown during the animation
            _hiding = false;
            if (reason is not null) Log.Note("Launcher hidden: " + reason);
            bool taskbarButton = S.General.TaskbarButton || InSetupMode; // (the intro and setup can always be found again on the taskbar)
            if (alreadyMinimized && taskbarButton) { _minimizedToTaskbar = true; CloseOverlays(); }
            else if (alreadyMinimized) { CloseOverlays(); _minimizedToTaskbar = false; SetState(WindowState.Normal); Hide(); } // no taskbar button: don't leave a stub
            else if (taskbarButton && !_app.IsExiting) { _minimizedToTaskbar = true; SetState(WindowState.Minimized); }
            else { _minimizedToTaskbar = false; Hide(); }
            _bg.OnHidden();
            _clock.Stop();
            _status.Stop();
            StopWindowWatch();
            _perf.SetActive(false);
            if (_vm.Editing) _vm.Editing = false;
            CloseSearch();
            SaveResume(); // the page (and folder) to come back to
            if (_launchedTile is not null)
            {
                Anim.Set(_launchedTile.ScaleT, ScaleTransform.ScaleXProperty, 1);
                Anim.Set(_launchedTile.ScaleT, ScaleTransform.ScaleYProperty, 1);
                Anim.Set(_launchedTile, OpacityProperty, 1);
                _launchedTile = null;
            }
            _corner.Configure(S.Activation.HotCorner, S.Activation.HotCornerDelayMs, !S.Activation.Paused);
            PlaceEdgeHandle();
            PlaceCenterHandle(); // and come back once it's out of the way
            if (_behindApp) { _behindApp = false; _behindCheck.Stop(); }
            if (!Topmost && WantsTopmost) Topmost = true; // (set once hidden or minimized: no flash over the app in front)
            _data.FlushAll();
            if (!S.Activation.KeepResident && _coach is null && !taskbarButton) { Log.Note("Exiting after close (Keep running in the background is off)"); _app.Exit(); }
        }
    }

    /// <summary>Closes menus, panels and pickers (used when the window is minimized from outside).</summary>
    void CloseOverlays()
    {
        _quick.Close();
        if (_snap.IsOpen) _snap.End(null);
        _switcher.Close(animate: false);
        _stack.Close();
        _menu.Close(false);
        CloseFolderRemembering();
        _settings.Visibility = Visibility.Collapsed;
        if (!InSetupMode) _sheets.CancelTop(); // the intro and setup stay where they were
        Anim.Set(_content, OpacityProperty, 1);
        Anim.Set(_bg, OpacityProperty, 1);
    }

    // ───────────────────────────── launching ─────────────────────────────

    void LaunchApp(string appId, TileView? from, bool unlocked = false)
    {
        if (!unlocked && Lock.IsLocked(appId)) { _ = LaunchLockedApp(appId, from); return; } // LauncherWindow.Privacy.cs
        if (Brand.HasCompanions && ArctoliteApps.FromShortcutId(appId) is { } builtIn) { _vm.RecordLaunch(appId); OpenBuiltIn(builtIn.Key, null); return; } // built in: no second process
        if (string.Equals(appId, UI.AppManager.ArctoliteAppChoice.StoreTileId, StringComparison.OrdinalIgnoreCase)) { _vm.RecordLaunch(appId); OpenArctoliteApps(); return; } // Arctolite Apps: in this window
        if (string.Equals(appId, ArctoliteApps.CenterTileId, StringComparison.OrdinalIgnoreCase)) { _vm.RecordLaunch(appId); ToggleGlassCenter(); return; } // Center
        if (string.Equals(appId, ArctoliteApps.AssistTileId, StringComparison.OrdinalIgnoreCase)) { _vm.RecordLaunch(appId); OpenAssistSettings(); return; } // Assist: its settings
        var r = _vm.Launch(appId);
        if (!r.Ok)
        {
            if (!r.Cancelled) _toast.Show(r.Error ?? "That app couldn't be started.");
            return;
        }
        if (_vm.Data.Settings.Accessibility.AnnounceNames && from is not null) Ui.Announce(from, "Opening " + from.Label);
        if (S.General.CloseAfterLaunch)
        {
            if (from is not null && Anim.Active)
            {
                _launchedTile = from;
                Anim.Scale(from.ScaleT, 1.35, 220, Anim.EaseOut);
                Anim.Fade(from, 0, 220);
            }
            HideLauncher();
        }
        else if (_folder.IsOpen && S.Layout.FolderCloseOnLaunch)
        {
            _keepResumeOnClose = true; // closed by opening an app from it: still the folder to come back to
            try { _folder.Close(); } finally { _keepResumeOnClose = false; }
        }
    }

    // ───────────────────────────── coming back where you were ─────────────────────────────

    int _resumePage, _resumeFolderPage;
    string? _resumeFolder;
    bool _keepResumeOnClose;

    /// <summary>Putting the launcher away with a folder open: it's open again next time.</summary>
    void CloseFolderRemembering()
    {
        if (!_folder.IsOpen) return;
        _resumeFolder = _folder.FolderTileId;
        _resumeFolderPage = _folder.Page;
        _keepResumeOnClose = true;
        try { _folder.Close(false); } finally { _keepResumeOnClose = false; }
    }

    void SaveResume()
    {
        _resumePage = _home.CurrentIndex;
        var store = _data.Layout;
        if (store.ResumePage == _resumePage && store.ResumeFolder == _resumeFolder && store.ResumeFolderPage == _resumeFolderPage) return;
        store.ResumePage = _resumePage;
        store.ResumeFolder = _resumeFolder;
        store.ResumeFolderPage = _resumeFolderPage;
        _data.LayoutUpdated();
    }

    /// <summary>
    /// Showing the launcher again: the page it was on, and the folder an app was opened from (or that was open), at
    /// the same page of it. A folder you closed yourself before leaving stays closed.
    /// </summary>
    void RestoreResume()
    {
        if (SafeMode) return;
        int page = _resumePage;
        var folderId = _resumeFolder;
        // The saved position is the strip's (a Home page or the App Library after the last page); a folder is on a Home page.
        if (folderId is not null && _vm.Engine.FindTile(folderId) is { Tile.IsFolder: true } hit) _home.GoToHomePage(hit.Page, animate: false);
        else
        {
            folderId = _resumeFolder = null;
            if (_home.CurrentIndex != page) _home.GoToPage(page, animate: false);
        }
        if (folderId is null || !S.General.FirstRunDone) return;
        int inner = _resumeFolderPage;
        Dispatcher.BeginInvoke(() =>
        {
            if (!IsLauncherVisible || _folder.IsOpen || _vm.Editing || _sheets.IsOpen || _home.FindTile(folderId) is not { } v) return;
            _folder.Open(v, _home.IconRectInRoot(v), inner);
        }, DispatcherPriority.Loaded);
    }

    async Task RunPower(PowerAction a)
    {
        if (S.General.ConfirmPowerActions && a is PowerAction.Restart or PowerAction.Shutdown or PowerAction.SignOut)
        {
            var word = a switch { PowerAction.Restart => "Restart", PowerAction.Shutdown => "Shut down", _ => "Sign out" };
            if (!await _sheets.Confirm($"{word} now?", "Unsaved work in other apps may be lost.", word, danger: true)) return;
        }
        _data.FlushAll();
        HideLauncher(immediate: true);
        var err = PowerService.Run(a);
        if (err is not null) { ShowLauncher(); _toast.Show(err); }
    }

    // ───────────────────────────── menus ─────────────────────────────

    async void ShowAppMenu(string appId, TileView? view, Rect anchor, string? folderId)
    {
        // Recent files touch the disk: fetch them off the UI thread, waiting at most a moment so the menu stays snappy.
        List<RecentFile> recents = new();
        if (S.Layout.MenuRecentsAndActions && _lib.Get(appId) is { } forRecents)
            recents = await AppExtras.RecentFilesAsync(forRecents, 5, TimeSpan.FromMilliseconds(250));
        if (!IsLauncherVisible) return;
        var app = _lib.Get(appId);
        if (app is null) return;
        var o = _data.User.Find(appId);
        bool onHome = _vm.IsOnHome(appId);
        var items = new List<MenuItemSpec>
        {
            new(Glyph.Open, "Open", () => LaunchApp(appId, view)),
            new(Glyph.Admin, "Open as administrator", async () =>
            {
                if (Lock.IsLocked(appId) && !await Lock.UnlockAsync("Unlock " + _lib.DisplayName(appId))) return;
                var r = _vm.Launch(appId, admin: true);
                if (r.Ok) HideLauncher(); else if (!r.Cancelled) _toast.Show(r.Error ?? "Couldn't start as administrator.");
            }, LaunchService.CanRunAsAdmin(app), Hint: LaunchService.CanRunAsAdmin(app) ? null : "Not available for this app"),
        };
        if (S.Layout.MenuRecentsAndActions)
        {
            foreach (var a in AppExtras.Actions(app, _lib.DisplayName(app)))
                items.Add(new(a.Private ? Glyph.Shield : Glyph.NewWindow, a.Title, () => RunAction(a)));
            if (recents.Count > 0)
            {
                items.Add(new("-", "-", null));
                items.Add(new(Glyph.History, "Recent", null, Enabled: false));
                foreach (var r in recents)
                    items.Add(new(Glyph.Document, r.Name, () => OpenRecent(app, r), Hint: Path.GetDirectoryName(r.Path)));
            }
        }
        items.AddRange(new List<MenuItemSpec>
        {
            new("-", "-", null),
            new(Glyph.Rename, "Rename", async () =>
            {
                var n = await _sheets.Prompt("Rename", "Name", _lib.DisplayName(app));
                if (n is not null) _vm.Rename(appId, n);
            }, Hint: o?.CustomName is null ? null : "Original: " + app.Name),
            new(Glyph.Picture, "Change icon…", () => _ = ChangeIcon(appId), Hint: o?.CustomIconPath is null ? null : o.CustomIconAsIs ? "Custom icon, kept as is" : "Custom icon"),
            new(Glyph.Folder, "Move to folder", () => _ = MoveToFolder(appId)),
            new(Glyph.Page, "Move to page", () => _ = MoveToPage(appId)),
            new(o?.Favorite == true ? Glyph.StarFill : Glyph.Star, o?.Favorite == true ? "Remove from favorites" : "Add to favorites", () => _vm.ToggleFavorite(appId)),
            new(Glyph.Dock, _vm.IsInDock(appId) ? "Remove from Dock" : "Add to Dock", () => { if (_vm.IsInDock(appId)) _vm.RemoveFromDock(appId); else _vm.AddToDock(appId); }),
            new(Glyph.Copy, "Duplicate shortcut", () => _vm.Duplicate(appId)),
        });
        if (app.IsCustom) items.Add(new(Glyph.Edit, "Edit shortcut", () => _ = EditShortcut(app)));
        items.Add(new(Glyph.Edit, "Aliases and tags", () => _ = EditAliases(appId), Hint: "Extra words that find this app in search"));
        items.Add(new("-", "-", null));
        var loc = LaunchService.FileLocation(app);
        items.Add(new(Glyph.FolderOpen, "Open file location", () => { if (_vm.Launcher.OpenFileLocation(app)) HideLauncher(); else _toast.Show("The file can't be found."); },
            loc is not null && (File.Exists(loc) || Directory.Exists(loc)), Hint: loc is null ? "Not available for this app" : null));
        items.Add(new(Glyph.Info, "Properties", () => { HideLauncher(); if (!_vm.Launcher.ShowProperties(app, _hwnd?.Handle ?? IntPtr.Zero)) { ShowLauncher(); _toast.Show("No properties are available for this item."); } },
            app.IsPackaged || LaunchService.FileLocation(app) is not null));
        items.Add(new("-", "-", null));
        if (folderId is not null)
            items.Add(new(Glyph.Back, "Remove from folder", () => RemoveFromFolder(folderId, appId)));
        if (!onHome) items.Add(new(Glyph.Home, "Add to Home", () => _vm.AddToHome(appId)));
        items.Add(new(Glyph.Apps, "Edit Home Screen", () => { _vm.Editing = true; }));
        if (onHome) items.Add(new(Glyph.Minus, app.IsCustom ? "Delete shortcut" : "Remove from Home", () => _vm.RemoveFromHome(appId), Hint: app.IsCustom ? null : "Stays in search"));
        items.Add(new(Glyph.Hide, "Hide app", () => _ = HideApp(appId), Hint: "Hidden from Home and search"));
        items.Add(Lock.IsLocked(appId)
            ? new(Glyph.Lock, "Remove lock", () => _ = SetAppLocked(appId, false), Hint: "Opens without Windows Hello or PIN")
            : new(Glyph.Lock, "Lock app…", () => _ = SetAppLocked(appId, true), Hint: "Asks for Windows Hello or your PIN to open"));
        items.Add(new(Glyph.Delete, "Uninstall", () => _ = Uninstall(app), LaunchService.CanUninstall(app), Danger: true,
            Hint: LaunchService.CanUninstall(app) ? null : "No uninstaller was found for this app"));
        _menu.Show(_lib.DisplayName(app), items, anchor);
    }

    void ShowFolderMenu(TileView v, Rect anchor)
    {
        var id = v.TileId;
        if (_vm.Engine.FindTile(id)?.Tile.Folder is { IsSmart: true } sf)
        {
            _menu.Show(v.Label + " (smart)", new List<MenuItemSpec>
            {
                new(Glyph.FolderOpen, "Open", () => _folder.Open(v, _home.IconRectInRoot(v))),
                new(Glyph.Rename, "Rename", async () =>
                {
                    var n = await _sheets.Prompt("Rename smart folder", "Folder name", v.Label);
                    if (n is not null) _vm.Mutate(e => { e.RenameFolder(id, n); return true; }, false);
                }),
                new(Glyph.Smart, "Change what it shows", async () =>
                {
                    var kind = await PickSmartKind("Change smart folder");
                    if (kind is null) return;
                    _vm.Mutate(e => { if (e.FindTile(id)?.Tile.Folder is { } f) { f.Smart = kind.Kind; f.Name = kind.Name; } return true; });
                }),
                new(Glyph.Apps, "Edit Home Screen", () => _vm.Editing = true),
                new(Glyph.Delete, "Remove smart folder", () => _vm.Mutate(e => { e.RemoveTile(id); e.Normalize(); return true; }), Hint: "The apps stay where they are"),
            }, anchor);
            return;
        }
        var items = new List<MenuItemSpec>
        {
            new(Glyph.FolderOpen, "Open", () => _folder.Open(v, _home.IconRectInRoot(v))),
            new(Glyph.Rename, "Rename folder", async () =>
            {
                var n = await _sheets.Prompt("Rename folder", "Folder name", v.Label);
                if (n is not null) _vm.Mutate(e => { e.RenameFolder(id, n); return true; }, false);
            }),
            new(Glyph.Apps, "Edit Home Screen", () => _vm.Editing = true),
            new(Glyph.Back, "Ungroup folder", () => Ungroup(id), Hint: "Puts the apps back on the page"),
        };
        _menu.Show(v.Label, items, anchor);
    }

    void ShowBackgroundMenu(Rect anchor)
    {
        var items = new List<MenuItemSpec>
        {
            new(Glyph.Add, "Add apps", () => _ = AddApps()),
            new(Glyph.Apps, _vm.Editing ? "Done editing" : "Edit Home Screen", () => _vm.Editing = !_vm.Editing),
            new(Glyph.Pin, "Add shortcut", () => _ = EditShortcut(null)),
            new(Glyph.Personalize, "Customize", () => _ = QuickCustomize()),
            new("\uF0E2", "Add a widget", () => _ = _widgets.AddWidget()),
            new(Glyph.Smart, "Add smart folder", () => _ = AddSmartFolder()),
            new(Glyph.Dock, "Add a folder to the dock", () => _ = AddDockStack()),
            new(Glyph.Sort, "Sort apps", () => _ = SortApps()),
            new(Glyph.Page, "Pages", () => _ = ShowPageManager()),
            new(Glyph.Picture, "Change wallpaper", () => OpenSettings("Wallpaper")),
            new(Glyph.Settings, "Settings", () => OpenSettings()),
        };
        _menu.Show(null, items, anchor);
    }

    async Task RemovePrompt(string appId)
    {
        var app = _lib.Get(appId);
        if (app is null) return;
        int i = await _sheets.Pick(_lib.DisplayName(app), new[]
        {
            (Glyph.Minus, app.IsCustom ? "Delete shortcut" : "Remove from Home (keep in search)"),
            (Glyph.Hide, "Hide app"),
        }, "Nothing is uninstalled.");
        if (i == 0) _vm.RemoveFromHome(appId);
        else if (i == 1) _vm.Hide(appId);
    }

    Task ChangeIcon(string appId) => ChangeIconSheet(appId); // LauncherWindow.Icons.cs

    async Task EditAliases(string appId)
    {
        var o = _data.User.Get(appId);
        var current = string.Join(", ", o.Aliases.Concat(o.Tags.Select(t => "#" + t)));
        var text = await _sheets.Prompt("Aliases and tags", "Comma-separated, e.g. browser, web, #work", current);
        if (text is null) return;
        var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(p => p.Length <= 60).Take(20).ToList();
        o.Aliases = parts.Where(p => !p.StartsWith('#')).ToList();
        o.Tags = parts.Where(p => p.StartsWith('#')).Select(p => p[1..]).Where(p => p.Length > 0).ToList();
        _data.UserUpdated();
        _lib.RebuildSearch();
        _toast.Show("Search words saved");
    }

    async Task MoveToFolder(string appId)
    {
        var folders = new List<(string id, string name)>();
        for (int p = 0; p < _vm.Engine.PageCount; p++)
            foreach (var t in _vm.Engine.Page(p).Tiles.Where(t => t.IsFolder && !t.Folder!.IsSmart && !t.Folder!.AppIds.Contains(appId)))
                folders.Add((t.Id, t.Folder!.Name));
        if (folders.Count == 0) { _toast.Show("No folders yet. Drag this app onto another app to make one."); return; }
        int i = await _sheets.Pick("Move to folder", folders.Select(f => (Glyph.Folder, f.name)).ToList());
        if (i < 0) return;
        var folderId = folders[i].id;
        _vm.Mutate(e =>
        {
            var ok = e.AddToFolder(folderId, appId);
            e.Normalize();
            return ok;
        });
    }

    async Task MoveToPage(string appId)
    {
        var options = Enumerable.Range(0, _vm.Engine.PageCount).Select(p => (Glyph.Page, $"Page {p + 1}")).ToList();
        options.Add((Glyph.Add, "New page"));
        int i = await _sheets.Pick("Move to page", options);
        if (i < 0) return;
        _vm.Mutate(e =>
        {
            int page = i >= e.PageCount ? e.AddPage() : i;
            var hit = e.FindApp(appId);
            if (hit is null) { e.PlaceApp(appId, page, e.Capacity - 1); return true; }
            if (hit.Value.Tile.IsFolder) { e.RemoveFromFolder(hit.Value.Tile.Id, appId); e.InsertTile(TileModel.ForApp(appId), page, e.Capacity - 1); }
            else e.MoveTile(hit.Value.Tile.Id, page, e.Capacity - 1);
            e.Normalize();
            return true;
        });
        _home.GoToHomePage(Math.Min(i, _vm.Engine.PageCount - 1));
    }

    void RemoveFromFolder(string folderId, string appId)
    {
        _vm.Mutate(e =>
        {
            if (!e.RemoveFromFolder(folderId, appId)) return false;
            var hit = e.FindTile(folderId);
            int page = hit?.Page ?? _vm.CurrentPage;
            e.InsertTile(TileModel.ForApp(appId), page, (hit?.Tile.Slot ?? 0) + 1);
            e.Normalize();
            return true;
        });
    }

    void Ungroup(string folderTileId)
    {
        _vm.Mutate(e =>
        {
            var hit = e.FindTile(folderTileId);
            if (hit?.Tile.Folder is null) return false;
            var apps = hit.Value.Tile.Folder.AppIds.ToList();
            int page = hit.Value.Page, slot = hit.Value.Tile.Slot;
            e.RemoveTile(folderTileId);
            for (int k = 0; k < apps.Count; k++) e.InsertTile(TileModel.ForApp(apps[k]), page, slot + k);
            e.Normalize();
            return true;
        });
    }

    async Task Uninstall(AppEntry app)
    {
        var name = _lib.DisplayName(app);
        string msg = app.IsPackaged || string.IsNullOrWhiteSpace(app.UninstallCommand)
            ? $"This opens Installed apps in Windows Settings, where you can uninstall {name}."
            : $"This runs {name}'s own uninstaller. Windows may ask for permission. To just remove the icon, use Remove from Home instead.";
        if (!await _sheets.Confirm($"Uninstall {name}?", msg, "Uninstall", danger: true)) return;
        HideLauncher(immediate: true);
        var r = _vm.Launcher.Uninstall(app);
        if (!r.Ok && !r.Cancelled) { ShowLauncher(); _toast.Show(r.Error ?? "The uninstaller couldn't be started."); }
        _ = Task.Delay(TimeSpan.FromSeconds(20)).ContinueWith(_ => Dispatcher.BeginInvoke(() => _ = _lib.RescanAsync()));
    }

    // ───────────────────────────── edit bar ─────────────────────────────

    /// <summary>A top bar item was switched on or off from edit mode.</summary>
    void ApplyTopBar()
    {
        _data.SaveSettingsQuietly();
        _top.Configure(S);
        PlaceSearch();
        PlaceWidgetLayer();
    }

    /// <summary>Edit mode › Top bar: put back items that were removed.</summary>
    async Task AddTopBarItems()
    {
        var hidden = _top.HiddenKeys(S).ToList();
        if (hidden.Count == 0) { _toast.Show("Everything is already in the top bar. Drag items to move them; tap − to remove one."); return; }
        int i = await _sheets.Pick("Add to the top bar", hidden.Select(k => (TopBar.IconOf(k), TopBar.Name(k))).ToList(),
            "Drag items in the top bar to move them, even to the other side. Tap − to remove one.");
        if (i < 0) return;
        TopBar.SetShown(S, hidden[i], true);
        ApplyTopBar();
    }

    (Border, GlassButton, GlassButton) BuildEditBar()
    {
        var bar = Ui.Glass(26);
        bar.HorizontalAlignment = HorizontalAlignment.Center;
        bar.VerticalAlignment = VerticalAlignment.Top;
        bar.Margin = new Thickness(0, 22, 0, 0);
        bar.Padding = new Thickness(8);
        bar.Visibility = Visibility.Collapsed;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        GlassButton B(string g, string? t, Action a, string name)
        {
            var b = new GlassButton(g, t, glyphSize: 16) { Margin = new Thickness(4, 0, 4, 0) };
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.Click += a;
            row.Children.Add(b);
            return b;
        }
        B(Glyph.Add, "Page", () =>
        {
            int idx = -1;
            _vm.Mutate(e => { idx = e.AddPage(); return true; });
            if (idx >= 0) _home.GoToHomePage(idx);
        }, "Add page");
        B(Glyph.Page, "Pages", () => _ = ShowPageManager(), "Manage pages");
        B(Glyph.Sort, "Sort", () => _ = SortApps(), "Sort apps");
        B(Glyph.Add, "Apps", () => _ = AddApps(), "Add apps");
        B(Glyph.Pin, "Shortcut", () => _ = EditShortcut(null), "Add shortcut");
        B(Glyph.Smart, "Smart folder", () => _ = AddSmartFolder(), "Add smart folder");
        B(Glyph.Personalize, "Customize", () => _ = QuickCustomize(), "Customize sizes and layout");
        B("\uF0E2", "Widget", () => _ = _widgets.AddWidget(), "Add a widget");
        B("\uE8A0", "Top bar", () => _ = AddTopBarItems(), "Add items to the top bar");
        var undo = B(Glyph.Undo, null, () => _vm.Undo(), "Undo");
        var redo = B(Glyph.Redo, null, () => _vm.Redo(), "Redo");
        var done = new GlassButton(Glyph.Check, "Done", accent: true) { Margin = new Thickness(10, 0, 4, 0) };
        done.Click += () => _vm.Editing = false;
        row.Children.Add(done);
        bar.Child = row;
        return (bar, undo, redo);
    }

    void UpdateEditBar()
    {
        bool editing = _vm.Editing;
        if (editing && _editBar.Visibility != Visibility.Visible) { _editBar.Opacity = 0; _editBar.Visibility = Visibility.Visible; Anim.Fade(_editBar, 1, 180); }
        else if (!editing && _editBar.Visibility == Visibility.Visible) Anim.FadeOut(_editBar, 140);
        _undoBtn.IsEnabled = _vm.CanUndo;
        _redoBtn.IsEnabled = _vm.CanRedo;
        // Below the top bar, so everything in it can be dragged around.
        double barBottom = _top.ActualHeight + _top.Margin.Top;
        try { if (_top.IsVisible) barBottom = _top.TranslatePoint(new Point(0, _top.ActualHeight), _content).Y; } catch { }
        _editBar.Margin = new Thickness(0, Math.Max(22, barBottom + 12), 0, 0);
        _bottomSearch.Visibility = editing || _bottomSearch.Child is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ───────────────────────────── search ─────────────────────────────

    void RevealSearch(bool focus = true)
    {
        StartupWork.RunNow("app library scan"); // 3.18 review: search before the deferred scan's turn: start it now
        _searchRevealed = true;
        _search.SearchOpen = true;
        PlaceSearch();
        if (focus) { _search.Box.Focus(); Keyboard.Focus(_search.Box); }
        UpdateSearch();
    }

    void CloseSearch()
    {
        _searchRevealed = false;
        _search.SearchOpen = false;
        if (_search.Query.Length > 0) _search.Query = "";
        UpdateSearch();
        PlaceSearch();
    }

    void UpdateSearch()
    {
        var q = _search.Query.Trim();
        bool active = q.Length > 0 || _searchRevealed;
        if (!active)
        {
            if (_searchView.Visibility == Visibility.Visible) Anim.FadeOut(_searchView, 140);
            // Always bring the icons back, even if the search view was already gone.
            _home.IsHitTestVisible = true;
            if (_home.Opacity < 1) Anim.Fade(_home, 1, 200);
            return;
        }
        if (_searchView.Visibility != Visibility.Visible)
        {
            _searchView.Visibility = Visibility.Visible;
            Anim.Fade(_searchView, 1, 180);
            Anim.Fade(_home, 0, 140);
            _home.IsHitTestVisible = false;
        }
        var m = _home.Metrics;
        (string, string, ImageSource) Item(AppEntry a) => (a.Id, _lib.DisplayName(a), _vm.Icons.Get(a, _lib.DisplayName(a)));
        if (q.Length == 0)
        {
            if (!S.Search.ShowSuggestions) { _searchView.ShowSuggestions(Array.Empty<(string, string, ImageSource)>(), Array.Empty<(string, string, ImageSource)>(), Array.Empty<string>(), m, S.Layout); return; }
            var favs = _lib.SearchableApps().Where(a => _data.User.Find(a.Id)?.Favorite == true).OrderBy(a => _lib.DisplayName(a)).Take(16).Select(Item).ToList();
            var freq = S.Search.TrackUsage
                ? _lib.SearchableApps().Select(a => (a, o: _data.User.Find(a.Id))).Where(x => x.o?.LaunchCount > 0).OrderByDescending(x => x.o!.LaunchCount).Take(12).Select(x => Item(x.a)).ToList()
                : new List<(string, string, ImageSource)>();
            _searchView.ShowSuggestions(favs, freq, S.Search.KeepHistory ? _data.User.RecentSearches : new List<string>(), m, S.Layout);
            return;
        }
        var hits = _lib.Search.Search(q, 48);
        var items = hits.Select(h => _lib.Get(h.Id)).Where(a => a is not null).Select(a => Item(a!)).ToList();
        ShowSpotlight(q, items, m); // answers, Settings pages, files and web search around the apps (LauncherFeatures.cs)
    }

    void SearchKeys(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up:
                if (_searchView.MoveSelection(e.Key)) e.Handled = true;
                break;
            case Key.Enter:
                e.Handled = true;
                _searchView.ActivateSelected();
                break;
            case Key.Escape:
                e.Handled = true;
                if (_search.Query.Length > 0) _search.Query = "";
                else { CloseSearch(); _home.Focus(); }
                break;
        }
    }

    // ───────────────────────────── keyboard ─────────────────────────────

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (_switcher.IsOpen) return; // the switcher handles its own keys
        if (e.Key == Key.Escape)
        {
            if (_menu.IsOpen) { _menu.Close(); e.Handled = true; return; }
            if (_stack.IsOpen) { _stack.Close(); e.Handled = true; return; }
            if (_quick.IsOpen) { _quick.Close(); e.Handled = true; return; }
            if (_sheets.IsOpen) { _sheets.CancelTop(); e.Handled = true; return; }
            if (_settings.IsOpen) { _settings.Escape(); e.Handled = true; return; }
            if (_folder.IsOpen) { _folder.Close(); e.Handled = true; return; }
            if (_searchView.Visibility == Visibility.Visible) { CloseSearch(); e.Handled = true; return; }
            if (_vm.Editing) { _vm.Editing = false; e.Handled = true; return; }
            if (S.Keyboard.EscapeCloses) { HideLauncher(); e.Handled = true; }
            return;
        }
        if (_sheets.IsOpen || _settings.IsOpen || _menu.IsOpen) return;
        if (Keyboard.FocusedElement is TextBox && ctrl && e.Key is Key.Z or Key.Y) return; // undo typing in a note, not the Home layout
        if (ctrl && e.Key == Key.Z) { _vm.Undo(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.Y) { _vm.Redo(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.OemComma) { OpenSettings(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.F) { RevealSearch(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.Tab) { OpenSwitcher(); e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBox) return;
        if (e.Key is Key.PageDown or Key.PageUp)
        {
            _home.GoToPage(_home.CurrentIndex + (e.Key == Key.PageDown ? 1 : -1));
            e.Handled = true;
            return;
        }
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            if (Keyboard.FocusedElement is TileView tv)
            {
                bool moved = _folder.IsOpen && _folder.Contains(tv) ? _folder.MoveFocus(tv, e.Key) : _home.MoveFocus(tv, e.Key);
                e.Handled = moved || true;
            }
            else { _home.FocusFirstTile(); e.Handled = true; }
        }
    }

    void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!S.Keyboard.TypeToSearch || Keyboard.FocusedElement is TextBox || _switcher.IsOpen || _sheets.IsOpen || _settings.IsOpen || _menu.IsOpen || _folder.IsOpen) return;
        if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]) || e.Text == " ") return;
        e.Handled = true;
        RevealSearch();
        _search.Query += e.Text;
        _search.Box.CaretIndex = _search.Query.Length;
    }

    // ───────────────────────────── touchpad ─────────────────────────────

    bool OverlayBlocksPaging => _quick.IsOpen || _switcher.IsOpen || _settings.IsOpen || _sheets.IsOpen || _menu.IsOpen || _searchView.Visibility == Visibility.Visible || !IsLauncherVisible;

    void OnTouchpadScroll(int delta)
    {
        if (UI.IntroTour.TakeTouchpad(delta)) return; // the intro turns its pages
        // Over the dock or the window bar, two-finger swipes scroll them instead of the pages.
        if (IsLauncherVisible && !_switcher.IsOpen && !_sheets.IsOpen && !_settings.IsOpen)
        {
            if (S.Layout.ShowDock && _dockView.IsMouseOver) { _dockView.ScrollBy(delta); return; }
            if (S.Layout.ShowTaskStrip && _taskStrip.IsMouseOver) { _taskStrip.ScrollBy(delta); return; }
        }
        if (!S.Gestures.TouchpadTwoFingerPages || OverlayBlocksPaging) return;
        if (_folder.IsOpen)
        {
            var now = DateTime.UtcNow;
            bool fresh = (now - _folderScrollLast).TotalMilliseconds > 180;
            _folderScrollLast = now;
            if (fresh) _folderScrollAcc = 0;
            if (double.IsNaN(_folderScrollAcc)) return; // already flipped during this swipe
            _folderScrollAcc += delta;
            if (Math.Abs(_folderScrollAcc) >= 240) { _folder.Flip(_folderScrollAcc > 0 ? 1 : -1); _folderScrollAcc = double.NaN; }
            return;
        }
        _home.TouchpadScroll(delta);
    }

    void OnMultiFingerSwipe(int dx, int dy)
    {
        if (!S.Gestures.TouchpadThreeFinger || !IsLauncherVisible) return;
        if (_settings.IsOpen || _sheets.IsOpen || _menu.IsOpen) return;
        if (_switcher.IsOpen) { if (dy > 0) _switcher.Close(); else if (dy < 0) HideLauncher(); return; }
        if (dy < 0 && !_folder.IsOpen && _searchView.Visibility != Visibility.Visible) { RunVerticalAction(S.Gestures.UpAction, false); return; } // three fingers up: open windows by default
        if (dx != 0)
        {
            if (_searchView.Visibility == Visibility.Visible) return;
            if (_folder.IsOpen) _folder.Flip(-dx);
            else _home.Flip(-dx); // fingers moving left (dx < 0) shows the next page, like a touch swipe
        }
        else if (dy > 0) { if (_folder.IsOpen) _folder.Close(); RunVerticalAction(S.Gestures.DownAction, true); }
        else if (dy < 0)
        {
            if (_folder.IsOpen) _folder.Close();
            else if (_searchView.Visibility == Visibility.Visible) { CloseSearch(); _home.Focus(); }
            else HideLauncher();
        }
    }

    // ───────────────────────────── status ─────────────────────────────

    bool _presencePaused;

    void OnPresenceChanged()
    {
        bool seen = UI.Seen.Presence.For(this).IsSeen;
        if (!seen)
        {
            if (!IsLauncherVisible) return; // hidden or behind an app: HideLauncher already stopped them
            _presencePaused = true;
            _clock.Stop();
            _status.Stop();
            StopWindowWatch();
            _perf.SetActive(false);
            _bg.SetSeen(false);
            return;
        }
        if (!_presencePaused) return;
        _presencePaused = false;
        if (!IsLauncherVisible) return;
        CalendarIconClock.Check();
        _top.UpdateClock();
        try { _widgets.Tick(); } catch (Exception ex) { Log.Warn("Widgets catch-up: " + ex.Message); }
        _clock.Start();
        _status.Start();
        _ = RefreshStatus();
        _perf.SetActive(S.Performance.ShowPerformanceOverlay);
        _bg.SetSeen(true);
        Dispatcher.BeginInvoke(RefreshWindows, DispatcherPriority.Background); // (starts following window events)
    }

    async Task RefreshStatus()
    {
        // 3.20.2: the adapter list and the audio endpoint are read off the UI thread: right after a wake both can stall
        // while drivers and the audio service come back, and this runs from the power event itself.
        bool wantVolume = S.Layout.ShowVolumeButton;
        var (bat, net, vol) = await Task.Run(() => (SystemStatus.GetBattery(), SystemStatus.GetNetwork(), wantVolume ? SystemVolume.Get() : null));
        var bt = await SystemStatus.GetBluetoothAsync();
        _top.UpdateStatus(bat, net, bt);
        if (wantVolume) _top.SetVolume(vol?.level, vol?.muted ?? false);
    }

    // ───────────────────────────── ILauncherHost ─────────────────────────────

    public void OpenSettings(string? category = null)
    {
        _menu.Close();
        if (_folder.IsOpen) _folder.Close();
        if (!IsLauncherVisible) { ShowLauncher(category ?? "General"); return; }
        _settings.Open(category);
    }

    public Task RescanAsync() => _lib.RescanAsync();
    public void Toast(string message) => _toast.Show(message);

    public void OpenPath(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            HideLauncher();
        }
        catch (Exception ex) { _toast.Show(ex.Message); }
    }

    public void OpenUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            HideLauncher();
        }
        catch (Exception ex) { _toast.Show(ex.Message); }
    }

    public async Task EditShortcut(AppEntry? existing)
    {
        var result = await UI.Sheets.ShortcutEditor(this, existing);
        if (result is null) return;
        _vm.AddCustom(result, existing is null ? _vm.CurrentPage : -1);
        _vm.Icons.Invalidate(result.Id);
        _home.Rebuild(true);
        _toast.Show(existing is null ? $"Added {result.Name}" : "Shortcut saved");
    }

    public async Task BrowseLibrary() => await UI.Sheets.LibraryBrowser(this);

    public void ContinuePinning()
    {
        if (!S.General.PendingTaskbarPin) return;
        if (!S.General.FirstRunDone) return;
        if (_pickerShowing || AppPickerDue()) return; // the app picker comes first; it continues the guide when it's done
        // An install relaunch is about to happen from the first-run sheet: the installed copy continues.
        if (!Storage.IsInstalledCopy && File.Exists(Storage.InstalledExe) && !Storage.IsPortable && _sheets.IsOpen) return;
        S.General.PendingTaskbarPin = false;
        _data.SettingsUpdated();
        _ = PinToTaskbar();
    }

    /// <summary>Pins Arctolite Launch to the taskbar: Windows' own prompt when available, otherwise a guide by the taskbar.</summary>
    public async Task PinToTaskbar(bool startToo = false)
    {
        bool taskbar = !PinService.IsPinnedToTaskbar();
        if (!startToo && !taskbar) { _toast.Show($"{Brand.Name} is already pinned to your taskbar"); return; }
        if (startToo && !PinService.IsInStartMenu) { PinService.AddToStartMenu(true); S.General.StartMenuShortcut = true; _data.SettingsUpdated(); }
        if (taskbar && !startToo)
        {
            var r = await PinService.TryRequestTaskbarPinAsync();
            if (r == true) { _toast.Show($"{Brand.Name} is pinned to your taskbar"); return; }
            if (r == false) return; // the user said no in Windows' own prompt
        }
        if (_coach is not null) { _coach.Activate(); return; }
        // The launcher covers the taskbar, so step aside while the guide is up.
        _coach = new PinCoachWindow(taskbar && !startToo, startToo);
        _coach.Closed += (_, _) =>
        {
            bool ok = _coach?.PinnedToTaskbar == true;
            _coach = null;
            if (_app.IsExiting) return; // closed by app shutdown, not by the user
            ShowLauncher();
            if (ok) _toast.Show($"{Brand.Name} is pinned to your taskbar");
        };
        HideLauncher(immediate: true, reason: "showing the pin guide");
        _coach.Show();
        _coach.Activate();
    }

    // ───────────────────────────── Arctolite Center ─────────────────────────────

    GlassCenterWindow EnsureGlassCenter()
    {
        if (_center is not null) return _center;
        _center = new GlassCenterWindow
        {
            OpenLauncher = () => ShowLauncher(),
            OpenSwitcher = () => OpenSwitcher(),
            OpenArctoliteSettings = () => OpenSettings("Touch & touchpad"),
            LockPc = () => { var err = PowerService.Run(PowerAction.Lock); if (err is not null) _toast.Show(err); },
        };
        _center.Shown += () =>
        {
            if (_edgeScroll is not null) _edgeScroll.CenterOpen = true;
            _centerHandle?.Hide(); // the top-edge handle goes away at once while Center is open (not after its fade timer)
            UI.Apps.Edges.EdgesApp.CenterChanged(); // (and Edges' top and bottom bands)
        };
        UI.Notifications.NotificationColumn.Attach(_center); // Notification Center opens beside it
        _center.Hidden += () =>
        {
            if (_edgeScroll is not null) _edgeScroll.CenterOpen = false;
            PlaceCenterHandle(); // and comes back once Center has closed
            UI.Apps.Edges.EdgesApp.CenterChanged();
            // If the launcher lost focus to Arctolite Center and you then went to another app, tuck the launcher away now.
            Dispatcher.BeginInvoke(CheckFocusLoss, DispatcherPriority.Background);
        };
        return _center;
    }

    /// <summary>Opens or closes Arctolite Center at the top of the screen with the pointer (or the launcher's screen).</summary>
    /// <summary>
    /// The Assist tile: opens Assist's settings (Arctolite Edges › Assist): switch it on or off, choose what's on each
    /// page of its menu. Changes apply to Assist straight away. (Switching it on or off in one go is the
    /// "Show or hide Assist" action, for a handle, gesture or Orbit.)
    /// </summary>
    public void OpenAssistSettings() => OpenBuiltIn("edges", UI.Apps.Edges.EdgesApp.AssistSection);

    public void ToggleGlassCenter()
    {
        var c = EnsureGlassCenter();
        if (c.IsOpenOrJustClosed) { c.Close(animate: true); return; }
        var screen = IsLauncherVisible ? TargetScreen() : (Native.GetCursorPos(out var cp) ? System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(cp.X, cp.Y)) : TargetScreen());
        var b = screen.Bounds;
        c.Open(new System.Drawing.Point(b.X + b.Width / 2, b.Y + 4));
    }

    /// <summary>
    /// Opening an Arctolite app (a window of this process) from the launcher: the launcher isn't put away — it just
    /// stops being topmost so the app opens over it, and stays on screen as it is (page, folder, wallpaper). Closing
    /// the app finds it already there (<see cref="ShowLauncher"/> only puts it back on top). Hidden apps don't lock
    /// again: you haven't left. Not used when the launcher isn't on screen, or when "Show the launcher when an app
    /// closes" is off (then it's put away as before). Other programs still put the launcher away (<see cref="HideLauncher"/>).
    /// </summary>
    void StepBehindForApp(string what)
    {
        if (_behindApp) return; // already behind (one Arctolite app opening another)
        if (!IsLauncherVisible || !S.General.ShowLauncherWhenAppCloses) { HideLauncher(immediate: true, reason: what); return; }
        Log.Note("Launcher behind: " + what);
        _behindApp = true;
        _behindSince = DateTime.UtcNow;
        _quick.Close();
        if (_snap.IsOpen) _snap.End(null);
        _switcher.Close(animate: false);
        _stack.Close();
        _menu.Close(false);
        CloseSearch();
        Topmost = false; // (HWND_NOTOPMOST: stays at the top of the normal windows; the app, activated next, goes above)
        // An app already in front (it came first) goes back above the launcher, which HWND_NOTOPMOST put on top of it.
        var fg = Native.GetForegroundWindow();
        if (UI.ArctoliteWindows.IsAppWindow(fg)) WindowService.BringToTop(fg);
        _bg.OnHidden(); // a video or slideshow wallpaper pauses while covered
        _clock.Stop();
        _status.Stop();
        StopWindowWatch();
        _perf.SetActive(false);
        SaveResume();
        _corner.Configure(S.Activation.HotCorner, S.Activation.HotCornerDelayMs, !S.Activation.Paused);
        PlaceEdgeHandle();
        PlaceCenterHandle(); // handles and gestures work over the app, as when the launcher is put away
        _behindCheck.Start();
    }

    /// <summary>
    /// Every second while behind an Arctolite app: you switched to another program (put the launcher away, as
    /// switching away always did), or the app never came up (the launcher is still the active window: back on top).
    /// </summary>
    void CheckBehind()
    {
        if (!_behindApp) { _behindCheck.Stop(); return; }
        if (!Shown) { _behindApp = false; _behindCheck.Stop(); if (!Topmost && WantsTopmost) Topmost = true; return; }
        if (_sessionLocked || _hiding) return;
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return; // lock screen, standby
        if (_hwnd is not null && fg == _hwnd.Handle)
        {
            if (IsActive && (DateTime.UtcNow - _behindSince).TotalSeconds > 1.5 && !UI.ArctoliteWindows.HandingOff)
            {
                Log.Note("Launcher back in front: no Arctolite app came up over it");
                ShowLauncher();
            }
            return;
        }
        Native.GetWindowThreadProcessId(fg, out var pid);
        if (pid == Environment.ProcessId || IsShellWindow(fg) || IsSystemFlyout(fg)) return; // our own windows; the taskbar, desktop, Start, Alt+Tab, notifications
        if (!S.General.HideOnFocusLoss || _suppressHide > 0 || InSetupMode) return; // (it waits behind, as an open launcher would)
        HideLauncher(immediate: true, reason: "switched from an Arctolite app to another window (" + WindowInfo(fg) + ")");
    }

    /// <summary>
    /// You closed the Arctolite app you were using (or closed it from the taskbar): the launcher comes straight back,
    /// restored and in front, rather than whatever window happened to be behind. Not when another window of that app
    /// is still open, when the app hands over to another Arctolite app, or when the window closed in the background.
    /// </summary>
    void OnAppWindowClosed(Window w, bool wasForeground, bool sameAppLeft, bool handOff)
    {
        if (_app.IsExiting || _sessionLocked || handOff || sameAppLeft || !S.General.ShowLauncherWhenAppCloses) return;
        var fgAtClose = Native.GetForegroundWindow();
        bool fromShell = fgAtClose == IntPtr.Zero || IsShellWindow(fgAtClose);
        if (!wasForeground && !fromShell) return; // closed in the background while you're in another window
        Dispatcher.BeginInvoke(() =>
        {
            if (_app.IsExiting || _sessionLocked || IsLauncherVisible) return;
            var fg = Native.GetForegroundWindow();
            // The app opened another Arctolite app as it closed (it's in front now, and wasn't when this one closed).
            if (fg != fgAtClose && UI.ArctoliteWindows.IsAppWindow(fg)) return;
            // Waiting behind: another Arctolite app is now the one in use — the launcher stays behind that one.
            if (_behindApp && UI.ArctoliteWindows.IsAppWindow(fg)) return;
            Log.Note((_behindApp ? "Launcher back in front: " : "Launcher shown: ") + w.Title + " closed");
            ShowLauncher();
            if (_hwnd is not null && Native.GetForegroundWindow() != _hwnd.Handle) WindowService.ActivateFromBackground(_hwnd.Handle);
        }, DispatcherPriority.Background);
    }

    /// <summary>Start, search, notification centre, Alt+Tab and Task View: passing visits, not "switched to another app".</summary>
    static bool IsSystemFlyout(IntPtr h)
    {
        var cls = new System.Text.StringBuilder(64);
        _ = GetClassName(h, cls, cls.Capacity);
        return cls.ToString() is "Windows.UI.Core.CoreWindow" or "ForegroundStaging" or "MultitaskingViewFrame" or "TaskSwitcherWnd" or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland";
    }

    static bool IsShellWindow(IntPtr h)
    {
        var cls = new System.Text.StringBuilder(64);
        _ = GetClassName(h, cls, cls.Capacity);
        return cls.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW" or "XamlExplorerHostIslandWindow";
    }

    /// <summary>
    /// A full-screen Arctolite app goes topmost while it's active (above the taskbar), which would put it over the edge
    /// panels: they're raised above it again, so Arctolite Center and the open-windows pill stay reachable in every app.
    /// </summary>
    void RaiseEdgePanels()
    {
        foreach (var w in new Window?[] { _centerHandle, _windowsPanel, _edge })
        {
            if (w is null || !w.IsVisible) continue;
            var h = new WindowInteropHelper(w).Handle;
            if (h != IntPtr.Zero) Native.SetWindowPos(h, Native.HWND_TOPMOST, 0, 0, 0, 0, 0x0001 /* SWP_NOSIZE */ | 0x0002 /* SWP_NOMOVE */ | Native.SWP_NOACTIVATE);
        }
        try { UI.Apps.Edges.EdgesApp.LauncherShown(); } catch (Exception ex) { Log.Warn("Assist raise: " + ex.Message); } // the Assist ball too
        if (_center is { IsOpen: true } c) // (Arctolite Center itself, if open, stays on top too)
        {
            var h = new WindowInteropHelper(c).Handle;
            if (h != IntPtr.Zero) Native.SetWindowPos(h, Native.HWND_TOPMOST, 0, 0, 0, 0, 0x0001 | 0x0002 | Native.SWP_NOACTIVATE);
        }
    }

    /// <summary>Arctolite Center's handle above the (topmost) launcher home: now, and again once its show animation has settled.</summary>
    void RaiseCenterHandle()
    {
        void Raise()
        {
            if (_centerHandle is not { IsVisible: true } w) return;
            var h = new WindowInteropHelper(w).Handle;
            if (h != IntPtr.Zero) Native.SetWindowPos(h, Native.HWND_TOPMOST, 0, 0, 0, 0, 0x0001 /* SWP_NOSIZE */ | 0x0002 /* SWP_NOMOVE */ | Native.SWP_NOACTIVATE);
        }
        Raise();
        foreach (var ms in new[] { 150, 600 })
        {
            var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (_, _) => { t.Stop(); if (IsLauncherVisible) Raise(); };
            t.Start();
        }
    }

    /// <summary>Is the window in front one of Arctolite's own app windows (they're never "a game in full screen")?</summary>
    static bool ArctoliteAppInFront() => UI.ArctoliteWindows.IsAppWindow(Native.GetForegroundWindow());

    [System.Runtime.InteropServices.DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    /// <summary>
    /// The slim pull-down handle on the top edge (works over any app). It steps aside during full-screen games so it
    /// never gets in the way, and comes back on its own.
    /// </summary>
    void PlaceCenterHandle()
    {
        // Step aside for exclusive full-screen games (3) and presentation mode (4). Full-screen video and browsers (2)
        // keep the panels on purpose, so Arctolite Center works over Netflix.
        // Arctolite's own full-screen app windows never count: the panels and gestures work over them.
        bool fullscreen = SHQueryUserNotificationState(out var qs) == 0 && qs is 3 or 4 && !ArctoliteAppInFront() && !IsLauncherVisible; // (the launcher home itself is never a game)
        if (_edgeScroll is not null) _edgeScroll.Suppressed = fullscreen; // games that pan at the edges keep their wheel
        var screen = TargetScreen();
        // The launcher has its own window bar, so the bottom panel steps aside while it's on screen. Arctolite Center
        // is available everywhere, the launcher's home included: its handle stays, above the launcher.
        bool active = !S.Activation.Paused && !fullscreen && !IsLauncherVisible;
        bool launcherUp = IsLauncherVisible;

        // Top: Arctolite Center edge panel. Gives way to Arctolite Edges' invisible top band when that's on (3.16: the
        // top edge is an Edges handle, swipe down → Arctolite Center, over every app, the launcher and full screen).
        bool top = !S.Activation.Paused && !UI.Apps.Edges.EdgesApp.OwnsEdge(Arctolite.Core.Apps.Edges.EdgeSide.Top) && !fullscreen && S.Gestures.GlassCenter && S.Gestures.GlassCenterHandle != CenterHandlePosition.Off
            && _center?.IsOpen != true; // hidden while Arctolite Center is open (the periodic re-place mustn't bring it back)
        if (top)
        {
            if (_centerHandle is null)
            {
                _centerHandle = new EdgePanelWindow(EdgePanelWindow.Side.Top, "Arctolite Center: swipe down, tap or scroll");
                _centerHandle.Triggered += () => ToggleGlassCenterAt(PanelPoint(_centerHandle));
                _centerHandle.Scrolled += () => OpenGlassCenterFromScroll(PanelPoint(_centerHandle));
            }
            _centerHandle.AutoFade = S.Gestures.EdgePanelsFade;
            double pos = S.Gestures.GlassCenterHandle switch { CenterHandlePosition.TopLeft => 0.12, CenterHandlePosition.TopRight => 0.88, _ => 0.5 };
            // The launcher's own handle may sit at the top center: keep the two apart so both stay reachable.
            if (S.Gestures.EdgeHandle == EdgeHandle.Top && Math.Abs(pos - 0.5) < 0.01) pos = 0.88;
            _centerHandle.Place(screen.Bounds, screen.WorkingArea, pos);
            // The launcher is topmost too and was shown after it: put the handle back above it.
            if (launcherUp) RaiseCenterHandle();
        }
        else _centerHandle?.Hide();

        // Bottom: open-windows edge panel (a home-bar pill just above the taskbar).
        // (Gives way to Edges' invisible bottom band, swipe up → Task view, when that's on.)
        bool bottom = active && S.Gestures.WindowsEdgePanel && !UI.Apps.Edges.EdgesApp.OwnsEdge(Arctolite.Core.Apps.Edges.EdgeSide.Bottom);
        if (bottom)
        {
            if (_windowsPanel is null)
            {
                _windowsPanel = new EdgePanelWindow(EdgePanelWindow.Side.Bottom, "Open windows: swipe up, tap or scroll");
                _windowsPanel.Triggered += () => OpenSwitcher();
                _windowsPanel.Scrolled += () => OpenSwitcherFromScroll();
                _windowsPanel.SwipedSideways += dir => SwitchAppBySwipe(dir);
            }
            _windowsPanel.SideSwipeEnabled = S.Gestures.PillSwipeSwitchesApps;
            _windowsPanel.AutoFade = S.Gestures.EdgePanelsFade;
            _windowsPanel.Place(screen.Bounds, screen.WorkingArea, 0.5);
        }
        else _windowsPanel?.Hide();

        bool watch = S.Gestures.GlassCenter || S.Gestures.WindowsEdgePanel || _edgeScroll is not null;
        SetFullScreenWatch(watch && !S.Activation.Paused);
    }

    EdgePanelWindow? _windowsPanel;

    /// <summary>Re-places the edge panels when full screen may have changed: events first, the timer as a safety net.</summary>
    void SetFullScreenWatch(bool on)
    {
        if (!on)
        {
            _fullscreenWatch.Stop();
            _fullscreenSoon.Stop();
            _fullscreenNeed?.Dispose();
            _fullscreenNeed = null;
            return;
        }
        try
        {
            if (!_fullscreenHooked)
            {
                _fullscreenHooked = true;
                WinEventHub.EnsureInstalled();
                WinEventHub.Event += (ev, _, idObject, _) => { if (ev == Core.Visibility.WinEventIds.EVENT_SYSTEM_FOREGROUND && idObject == 0) FullScreenLookSoon(); };
                WinEventHub.FullScreenChanged += FullScreenLookSoon;
            }
            _fullscreenNeed ??= WinEventHub.RequireFullScreenNotifications();
        }
        catch (Exception ex) { Log.Warn("Full-screen watch: " + ex.Message); }
        bool poll = !WinEventHub.Installed || UI.Seen.Presence.Compatibility
            || (S.Display.Target == DisplayTarget.UnderCursor && System.Windows.Forms.Screen.AllScreens.Length > 1);
        var every = TimeSpan.FromSeconds(poll ? 3 : 30);
        if (_fullscreenWatch.Interval != every) _fullscreenWatch.Interval = every;
        if (!_fullscreenWatch.IsEnabled) _fullscreenWatch.Start();
    }

    void FullScreenLookSoon()
    {
        if (_fullscreenNeed is null) return;
        _fullscreenLook = 0;
        _fullscreenSoon.Stop();
        _fullscreenSoon.Interval = TimeSpan.FromMilliseconds(250);
        _fullscreenSoon.Start();
    }

    // Sliding along the bottom pill steps through apps in recently-used order. Quick slides in a row keep walking the
    // same list (like a phone), so going back and forth doesn't just flip between the last two.
    List<IntPtr>? _appCycle;
    int _appCycleIndex;
    long _appCycleAt;

    void SwitchAppBySwipe(int dir)
    {
        try
        {
            long now = Environment.TickCount64;
            if (_appCycle is null || now - _appCycleAt > 2500)
            {
                _appCycle = WindowTracker.CurrentOrScan().Select(w => w.Handle).ToList();
                // Starting from the desktop or a window that isn't listed: the first slide goes to the most recent app.
                _appCycleIndex = _appCycle.IndexOf(Native.GetForegroundWindow());
            }
            _appCycleAt = now;
            if (_appCycle.Count == 0) return;
            int next = Math.Clamp(_appCycleIndex + (dir > 0 ? 1 : -1), 0, _appCycle.Count - 1);
            while (next >= 0 && next < _appCycle.Count && next != _appCycleIndex && !WindowService.Exists(_appCycle[next])) next += dir > 0 ? 1 : -1;
            if (next < 0 || next >= _appCycle.Count || next == _appCycleIndex) return;
            _appCycleIndex = next;
            WindowService.ActivateFromBackground(_appCycle[next]);
        }
        catch (Exception ex) { Log.Warn("App switch swipe: " + ex.Message); }
    }

    static System.Drawing.Point PanelPoint(Window w)
    {
        var dpi = VisualTreeHelper.GetDpi(w).DpiScaleX;
        return new System.Drawing.Point((int)((w.Left + w.Width / 2) * dpi), (int)((w.Top + 4) * dpi));
    }

    long _lastSwitcherScroll;

    /// <summary>Scrolling opens the window previews once per gesture.</summary>
    void OpenSwitcherFromScroll()
    {
        long now = Environment.TickCount64;
        if (now - _lastSwitcherScroll < 700) return;
        _lastSwitcherScroll = now;
        if (!_switcher.IsOpen) OpenSwitcher();
    }

    public void AddGlassCenterShortcut()
    {
        var link = GlassCenterShortcuts.Create();
        if (link is null) { _toast.Show("Couldn't create the Arctolite Center shortcut."); return; }
        _toast.Show("Arctolite Center is on your desktop and in Start. Right-click it › Pin to taskbar for a one-click button.");
    }

    /// <summary>Home screen swipe/scroll: Arctolite Center, the window switcher, search, close, or pages.</summary>
    void RunVerticalAction(VerticalAction action, bool down)
    {
        switch (action)
        {
            case VerticalAction.GlassCenter: OpenGlassCenterFromScroll(null); break;
            case VerticalAction.Windows: OpenSwitcher(); break;
            case VerticalAction.Search: RevealSearch(); break;
            case VerticalAction.Close: HideLauncher(); break;
            case VerticalAction.Pages: _home.GoToPage(_home.CurrentIndex + (down ? 1 : -1)); break;
        }
    }

    long _lastScrollOpen;

    /// <summary>Scrolling opens Arctolite Center (never toggles it shut), once per gesture.</summary>
    void OpenGlassCenterFromScroll(System.Drawing.Point? px)
    {
        if (!S.Gestures.GlassCenter) return; // turned off in settings
        long now = Environment.TickCount64;
        if (now - _lastScrollOpen < 700) return;
        _lastScrollOpen = now;
        var c = EnsureGlassCenter();
        if (c.IsOpenOrJustClosed) return;
        if (px is { } p) c.Open(p); else ToggleGlassCenter();
    }

    void ToggleGlassCenterAt(System.Drawing.Point px)
    {
        var c = EnsureGlassCenter();
        if (c.IsOpenOrJustClosed) c.Close(animate: true); else c.Open(px);
    }

    void ShowStackMenu(string id, Rect r)
    {
        var path = LauncherViewModel.StackPath(id);
        _menu.Show(_vm.DockName(id), new List<MenuItemSpec>
        {
            new(Glyph.FolderOpen, "Show newest files", () => _stack.Open(path, r)),
            new(Glyph.Folder, S.Files.UseGlassFiles ? "Open in Arctolite Files" : "Open in File Explorer", () => OpenFolder(path)),
            new(Glyph.Delete, "Remove from Dock", () => _vm.RemoveFromDock(id), Hint: "The folder itself isn't touched"),
        }, r);
    }

    public async Task QuickCustomize()
    {
        _menu.Close();
        if (_sheets.IsOpen) return;
        bool reopenSettings = _settings.IsOpen;
        if (reopenSettings) _settings.Close();
        bool openedAll = false;
        await UI.Sheets.QuickCustomize(this, () => { openedAll = true; OpenSettings("Dock and window bar"); });
        if (reopenSettings && !openedAll && IsLauncherVisible) OpenSettings("Dock and window bar");
    }

    public async Task AddDockStack()
    {
        _menu.Close();
        var presets = ExplorerLocations.Presets().Where(p => !p.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)).ToList();
        var options = presets.Select(p => (Glyph.Folder, p.Name)).ToList();
        options.Add((Glyph.FolderOpen, "Choose a folder…"));
        int i = await _sheets.Pick("Add a folder to the dock", options, "Tap the folder in the dock to fan out its newest files.");
        if (i < 0) return;
        string? path = i < presets.Count ? presets[i].Target : await PickFolder("Choose a folder for the dock");
        if (path is not null) _vm.AddDockStack(path);
    }

    void OpenExplorerButton()
    {
        var loc = ExplorerLocations.Resolve(S.Layout.ExplorerLocation);
        OpenFolder(loc.Target);
    }

    /// <summary>Opens a folder in Arctolite Files (or Windows' File Explorer, if that's the choice in settings).</summary>
    void OpenFolder(string target)
    {
        bool shellPlace = target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
        bool thisPc = target.Equals("shell:MyComputerFolder", StringComparison.OrdinalIgnoreCase) || target.StartsWith("shell:::{f874310e", StringComparison.OrdinalIgnoreCase);
        if (S.Files.UseGlassFiles && (!shellPlace || thisPc))
        {
            OpenArctoliteFiles(thisPc ? null : target);
            return;
        }
        if (ExplorerLocations.Open(target, out var err)) { if (S.General.CloseAfterLaunch) HideLauncher(); }
        else _toast.Show("File Explorer couldn't open: " + err);
    }

    /// <summary>Opens an Arctolite app built into this exe (Arctolite Home: only what it has; the rest do nothing).</summary>
    public void OpenBuiltIn(string key, string? arg)
    {
        switch (key)
        {
            case "files": OpenArctoliteFiles(arg); return;
            case "player": OpenArctolitePlayer(arg is null ? null : new[] { arg }); return;
            case "photos": OpenArctolitePhotos(arg); return;
            case "browser": OpenArctoliteBrowser(arg); return;
        }
        if (!Brand.HasCompanions || !ArctoliteApps.Openers.TryGetValue(key, out var open)) return;
        var info = ArctoliteApps.Get(key);
        try
        {
            // "Mark as completed" on a reminder's notification opens no window: the launcher stays where it is.
            if (arg is null || !arg.Contains(":complete/", StringComparison.OrdinalIgnoreCase))
                StepBehindForApp("opened " + info.Name);
            open(arg);
        }
        catch (Exception ex) { Log.Error(info.Name + " failed to open", ex); _toast.Show(info.Name + " couldn't open: " + ex.Message); }
    }

    /// <summary>Arctolite Browser, built in: a page (or the start page).</summary>
    public void OpenArctoliteBrowser(string? url)
    {
        if (!Brand.HasCompanions) { FileOps.Open(url ?? "https://www.google.com", out _); return; } // Arctolite Home: the usual browser
        try
        {
            StepBehindForApp("opened Arctolite Browser");
            UI.Browser.BrowserWindow.OpenNew(S.Browser, () => _data.SettingsUpdated(), () => _data.SaveSettingsQuietly(), url);
        }
        catch (Exception ex) { Log.Error("Arctolite Browser failed to open", ex); _toast.Show("Arctolite Browser couldn't open: " + ex.Message); }
    }

    /// <summary>Arctolite Photos, built in: the library, or straight to one picture.</summary>
    public void OpenArctolitePhotos(string? file)
    {
        if (!Brand.HasCompanions) { if (file is not null) FileOps.Open(file, out _); return; } // Arctolite Home: Windows' own app
        try
        {
            StepBehindForApp("opened Arctolite Photos");
            UI.Photos.PhotosWindow.OpenNew(S.Photos, () => _data.SettingsUpdated(), () => _data.SaveSettingsQuietly(), file);
        }
        catch (Exception ex) { Log.Error("Arctolite Photos failed to open", ex); _toast.Show("Arctolite Photos couldn't open: " + ex.Message); }
    }

    /// <summary>Arctolite Player, built in: plays the files (or asks for some).</summary>
    public void OpenArctolitePlayer(IReadOnlyList<string>? files)
    {
        if (!Brand.HasCompanions) { foreach (var f in files ?? Array.Empty<string>()) FileOps.Open(f, out _); return; }
        try
        {
            StepBehindForApp("opened Arctolite Player");
            UI.Player.PlayerWindow.OpenNew(S.Player, () => _data.SettingsUpdated(), () => _data.SaveSettingsQuietly(), files ?? Array.Empty<string>());
        }
        catch (Exception ex) { Log.Error("Arctolite Player failed to open", ex); _toast.Show("Arctolite Player couldn't open: " + ex.Message); }
    }

    public void OpenArctoliteFiles(string? path)
    {
        if (!Brand.HasCompanions) { ExplorerLocations.Open(path ?? "shell:MyComputerFolder", out _); return; } // Arctolite Home: File Explorer
        try
        {
            StepBehindForApp("opened Arctolite Files");
            UI.FilesWindow.OpenNew(S.Files, () => _data.SettingsUpdated(), path);
        }
        catch (Exception ex) { Log.Error("Arctolite Files failed to open", ex); _toast.Show("Arctolite Files couldn't open: " + ex.Message); }
    }

    /// <summary>Quick ways to change where the Explorer button opens.</summary>
    void ShowExplorerMenu(FrameworkElement anchor)
    {
        var current = S.Layout.ExplorerLocation;
        var items = ExplorerLocations.Presets().Select(p => new MenuItemSpec(
            p.Key.Equals(current, StringComparison.OrdinalIgnoreCase) ? Glyph.Check : Glyph.Folder, p.Name,
            () => SetExplorerLocation(p.Key))).ToList();
        items.Add(new("-", "-", null));
        items.Add(new(Glyph.FolderOpen, "Choose a folder…", async () =>
        {
            var f = await PickFolder("Where should the Explorer button open?");
            if (f is not null) SetExplorerLocation(f);
        }));
        if (Brand.HasCompanions) items.Add(new(S.Files.UseGlassFiles ? Glyph.Check : Glyph.Folder, "Open in Arctolite Files (touch-friendly)", () => { S.Files.UseGlassFiles = !S.Files.UseGlassFiles; _data.SettingsUpdated(); _toast.Show(S.Files.UseGlassFiles ? "The Explorer button now opens Arctolite Files." : "The Explorer button now opens Windows' File Explorer."); }));
        items.Add(new(Glyph.Hide, "Hide this button", () => { S.Layout.ShowExplorerButton = false; _data.SettingsUpdated(); _toast.Show("Explorer button hidden. Turn it back on in Settings › Appearance."); }));
        Rect r;
        try { r = anchor.TransformToAncestor(_root).TransformBounds(new Rect(anchor.RenderSize)); } catch { r = Rect.Empty; }
        _menu.Show("Explorer button opens…", items, r);
    }

    void SetExplorerLocation(string key)
    {
        S.Layout.ExplorerLocation = key;
        _data.SettingsUpdated();
        _toast.Show("Explorer button now opens " + ExplorerLocations.Resolve(key).Name);
    }

    async Task<LauncherViewModel.SmartKind?> PickSmartKind(string title)
    {
        var kinds = _vm.SmartKinds();
        int i = await _sheets.Pick(title, kinds.Select(k => (k.Glyph, $"{k.Name}  ·  {k.Description}")).ToList(),
            "Smart folders fill themselves and stay up to date. Apps in them also stay on their pages.");
        return i < 0 ? null : kinds[i];
    }

    public async Task AddSmartFolder()
    {
        _menu.Close();
        var kind = await PickSmartKind("Add a smart folder");
        if (kind is not null) _vm.AddSmartFolder(kind);
    }

    /// <summary>Opens the window switcher (showing the launcher first if needed).</summary>
    public void OpenSwitcher()
    {
        if (!IsLauncherVisible) ShowLauncher();
        if (InSetupMode) return; // the intro and setup stay in front (Alt+Tab still switches windows)
        if (_switcher.IsOpen) return;
        _menu.Close(false);
        if (_folder.IsOpen) _folder.Close(false);
        if (_settings.IsOpen) _settings.Close();
        _sheets.CancelTop();
        Dispatcher.BeginInvoke(() => { if (IsLauncherVisible) _switcher.Open(this); }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// One window list feeds both the window bar and the dock's running dots. 3.18: the list is WindowTracker's cache,
    /// kept up to date from window events while the launcher is on screen (it was a full scan every 2 s); this runs when
    /// that list changes, when the launcher comes back and when the dock is rebuilt.
    /// </summary>
    void RefreshWindows()
    {
        if (!IsLauncherVisible) { StopWindowWatch(); return; }
        bool strip = S.Layout.ShowTaskStrip, dots = S.Layout.ShowDock && S.Layout.DockRunningIndicators;
        if (!strip && !dots) { StopWindowWatch(); return; }
        try
        {
            if (_windowsNeed is null)
            {
                // First look after showing: one full scan, as before (the cache may be minutes old: nothing stale may
                // flash up), then window events keep it current.
                _windowsNeed = WindowTracker.Need();
                WindowTracker.Resync();
            }
            var windows = WindowTracker.Current;
            if (strip)
            {
                _taskStrip.Update(windows);
                if (_taskStrip.Holding) { _windowsTimer.Stop(); _windowsTimer.Start(); } // skipped under a finger: again in a moment
            }
            if (!dots) return;
            var exes = new HashSet<string>(windows.Where(w => w.ExePath is not null).Select(w => w.ExePath!), StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<string>(windows.Where(w => w.AppUserModelId is not null).Select(w => w.AppUserModelId!), StringComparer.OrdinalIgnoreCase);
            var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in _vm.Dock)
            {
                var app = _lib.Get(id);
                if (app is null) continue;
                if ((app.ExecutablePath is { } exe && exes.Contains(exe)) || (app.Kind == EntryKind.ShellApp && ids.Contains(app.Target))) running.Add(id);
            }
            _dockView.UpdateRunning(running);
        }
        catch (Exception ex) { Log.Warn("Running apps: " + ex.Message); }
    }

    /// <summary>The launcher is hidden or unseen: stop following window events.</summary>
    void StopWindowWatch()
    {
        _windowsTimer.Stop();
        var n = _windowsNeed;
        _windowsNeed = null;
        n?.Dispose();
    }

    /// <summary>The library app a window belongs to, if Arctolite Launch knows it.</summary>
    AppEntry? AppForWindow(WindowInfo w) => _lib.All.FirstOrDefault(a =>
        (w.ExePath is not null && string.Equals(a.ExecutablePath, w.ExePath, StringComparison.OrdinalIgnoreCase)) ||
        (w.AppUserModelId is not null && a.Kind == EntryKind.ShellApp && string.Equals(a.Target, w.AppUserModelId, StringComparison.OrdinalIgnoreCase)));

    void RefreshWindowsSoon() { _windowsTimer.Stop(); _windowsTimer.Start(); }

    /// <summary>Snaps a window into a zone of the launcher's screen, then (for halves/thirds) offers to fill the other side.</summary>
    void SnapWindow(IntPtr h, SnapZone zone, bool offerOtherSide)
    {
        var wa = TargetScreen().WorkingArea;
        var rect = new Native.RECT { Left = wa.Left, Top = wa.Top, Right = wa.Right, Bottom = wa.Bottom };
        if (offerOtherSide && WindowService.Complement(zone) is { } other && WindowTracker.CurrentOrScan().Count(x => x.Handle != h) > 0)
        {
            // Snap assist: place the first window, then pick what goes beside it.
            // Keep Arctolite Launch in front (no activation) so the second pick can still bring a window forward.
            _suppressHide++;
            _assistHold = true;
            WindowService.Snap(h, zone, rect, activate: false);
            _assistFirst = h;
            _switcher.Open(this, "Pick a window for the other side", h, second =>
            {
                WindowService.Snap(second, other, rect, activate: false);
                WindowService.BringToTop(h);
                WindowService.Activate(second); // both are side by side once the launcher steps away
                HideLauncher(immediate: true, reason: "snapped windows side by side");
            });
            _switcher.Closed += OnSnapAssistClosed;
            return;
        }
        if (!WindowService.Snap(h, zone, rect)) _toast.Show("That window couldn't be moved (it may be running as administrator).");
        else HideLauncher(immediate: true, reason: "snapped a window");
    }

    bool _assistHold;
    IntPtr _assistFirst;

    void OnSnapAssistClosed()
    {
        _switcher.Closed -= OnSnapAssistClosed;
        if (_assistHold) { _assistHold = false; _suppressHide--; }
        var first = _assistFirst;
        _assistFirst = IntPtr.Zero;
        // Skipped the second pick: bring the snapped window forward and step aside.
        Dispatcher.BeginInvoke(() =>
        {
            if (!IsLauncherVisible || _switcher.IsOpen) return;
            if (first != IntPtr.Zero) WindowService.Activate(first);
            HideLauncher(immediate: true, reason: "snapped a window");
        }, DispatcherPriority.Background);
    }

    /// <summary>Tapping a grouped button: pick one of that app's windows.</summary>
    void ShowGroupPicker(IReadOnlyList<WindowInfo> ws, Rect anchor)
    {
        var items = ws.Select(w => new MenuItemSpec(Glyph.Open, w.Title, () => { WindowService.Activate(w.Handle); HideLauncher(immediate: true, reason: "switched to another window"); })).ToList();
        items.Add(new("-", "-", null));
        items.Add(new(Glyph.Close, $"Close all {ws.Count} windows", () => { foreach (var w in ws) WindowService.Close(w.Handle); RefreshWindowsSoon(); }, Danger: true));
        _menu.Show(AppForWindow(ws[0]) is { } a ? _lib.DisplayName(a) : ws[0].Title, items, anchor);
    }

    void ShowWindowMenu(IReadOnlyList<WindowInfo> ws, Rect anchor)
    {
        if (ws.Count > 1) { ShowGroupPicker(ws, anchor); return; }
        var w = ws[0];
        var app = AppForWindow(w);
        var items = new List<MenuItemSpec>
        {
            new(Glyph.Open, "Switch to this window", () => { WindowService.Activate(w.Handle); HideLauncher(immediate: true, reason: "switched to another window"); }),
            new(Glyph.Layout, "Snap left", () => SnapWindow(w.Handle, SnapZone.LeftHalf, true)),
            new(Glyph.Layout, "Snap right", () => SnapWindow(w.Handle, SnapZone.RightHalf, true)),
            new(Glyph.Monitor, "Full screen", () => SnapWindow(w.Handle, SnapZone.Maximize, false)),
            new(Glyph.Minus, "Minimize", () => { WindowService.Minimize(w.Handle); RefreshWindows(); }),
            new(Glyph.TaskView, "All windows with previews", () => OpenSwitcher()),
        };
        if (app is not null)
        {
            items.Add(new("-", "-", null));
            items.Add(new(Glyph.NewWindow, "Open " + _lib.DisplayName(app) + " again", () => LaunchApp(app.Id, null)));
            if (!_vm.IsInDock(app.Id)) items.Add(new(Glyph.Dock, "Add to Dock", () => _vm.AddToDock(app.Id)));
        }
        items.Add(new("-", "-", null));
        items.Add(new(Glyph.Close, "Close window", () => { WindowService.Close(w.Handle); RefreshWindowsSoon(); }, Danger: true, Hint: "The app may ask to save first"));
        _menu.Show(w.Title, items, anchor);
    }

    void RunAction(AppAction a)
    {
        try
        {
            Process.Start(new ProcessStartInfo(a.Exe, a.Args ?? "") { UseShellExecute = true });
            if (S.General.CloseAfterLaunch) HideLauncher();
        }
        catch (Exception ex) { _toast.Show("Couldn't start that: " + ex.Message); }
    }

    void OpenRecent(AppEntry app, RecentFile f)
    {
        try
        {
            if (!File.Exists(f.Path)) { _toast.Show("That file was moved or deleted."); return; }
            var psi = app.ExecutablePath is { } exe && File.Exists(exe)
                ? new ProcessStartInfo(exe, $"\"{f.Path}\"") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(f.Path) ?? "" }
                : new ProcessStartInfo(f.Path) { UseShellExecute = true };
            Process.Start(psi);
            if (S.General.CloseAfterLaunch) HideLauncher();
        }
        catch (Exception ex) { _toast.Show("Couldn't open that file: " + ex.Message); }
    }

    /// <summary>Home's "+": add a widget (the default) or an app.</summary>
    public async Task AddFromPlus()
    {
        _menu.Close();
        if (_folder.IsOpen) _folder.Close();
        if (_sheets.IsOpen) return;
        switch (await WidgetGallery.Chooser(_sheets))
        {
            case WidgetGallery.Choice.Widget: await _widgets.AddWidget(); break;
            case WidgetGallery.Choice.App: await AddApps(); break;
        }
    }

    public async Task AddApps()
    {
        _menu.Close();
        if (_folder.IsOpen) _folder.Close();
        if (_sheets.IsOpen) return;
        await AddAppsSheet.Show(this);
    }

    void OnNewAppsInstalled(List<string> ids)
    {
        if (!IsLauncherVisible) return;
        var names = ids.Select(id => _lib.DisplayName(id)).ToList();
        var label = names.Count == 1 ? names[0] : $"{names.Count} new apps";
        bool onHome = ids.All(_vm.IsOnHome);
        if (onHome) _toast.Show($"{label} installed and added to Home");
        else _toast.Show($"{label} installed", "Add to Home", () => _vm.AddManyToHome(ids.Where(id => !_vm.IsOnHome(id)).ToList()));
    }

    // ───────────────────────────── drag and drop of files ─────────────────────────────

    enum DropKind { None, OpenWith, Folder, AddToDock, Home }
    sealed record DropTarget(DropKind Kind, string? AppId = null, string? Folder = null, string Label = "");

    TileView? _dropTile;
    string _lastDropLabel = "";
    ExplorerLocation? _dragExplorer; // resolved once per drag (it touches the disk)
    bool _dragOverDock;
    TileView? _dragHomeTile;
    int _transfers;

    /// <summary>
    /// What a drop at this point would do: open with a dock/Home app, move/copy into a dock stack or the Explorer
    /// button's folder, add to the dock, or add to Home.
    /// </summary>
    DropTarget ResolveDrop(Point p)
    {
        _dragOverDock = false;
        _dragHomeTile = null;
        if (!IsLauncherVisible || _switcher.IsOpen || _sheets.IsOpen || _settings.IsOpen || _menu.IsOpen) return new(DropKind.None);
        // Over an open stack: the drop goes into that stack's folder, never to what's hidden underneath.
        if (_stack.PanelContains(p)) return new(DropKind.Folder, Folder: _stack.CurrentPath, Label: Path.GetFileName(Path.TrimEndingDirectorySeparator(_stack.CurrentPath)) is { Length: > 0 } sn ? sn : _stack.CurrentPath);
        if (S.Layout.ShowExplorerButton && _top.ExplorerButton.IsVisible && BoundsInRoot(_top.ExplorerButton).Contains(p))
        {
            if (_dragExplorer is null)
            {
                var r = ExplorerLocations.Resolve(S.Layout.ExplorerLocation);
                _dragExplorer = Directory.Exists(r.Target) ? r : new ExplorerLocation("", "", "");
            }
            return _dragExplorer.Target.Length > 0 ? new(DropKind.Folder, Folder: _dragExplorer.Target, Label: _dragExplorer.Name) : new(DropKind.None);
        }
        if (S.Layout.ShowDock)
        {
            var (id, isStack, over) = _dockView.DropTargetAt(p);
            _dragOverDock = over;
            if (id is not null && isStack) return new(DropKind.Folder, AppId: id, Folder: LauncherViewModel.StackPath(id), Label: _vm.DockName(id));
            if (id is not null) return new(DropKind.OpenWith, AppId: id, Label: _lib.DisplayName(id));
            if (over) return new(DropKind.AddToDock, Label: "the dock");
        }
        if (_searchView.Visibility != Visibility.Visible && !_folder.IsOpen && _home.TileAtRoot(p) is { AppId: { } appId } tile && !tile.IsFolder)
        {
            _dragHomeTile = tile;
            return new(DropKind.OpenWith, AppId: appId, Label: _lib.DisplayName(appId));
        }
        return new(DropKind.Home, Label: "Home");
    }

    Rect BoundsInRoot(FrameworkElement el)
    {
        try { return el.TransformToAncestor(_root).TransformBounds(new Rect(el.RenderSize)); } catch { return Rect.Empty; }
    }

    void OnFilesDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) { e.Effects = DragDropEffects.None; return; }
        var t = ResolveDrop(e.GetPosition(_root));
        bool ctrl = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey), shift = e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey);
        e.Effects = t.Kind switch
        {
            DropKind.None => DragDropEffects.None,
            DropKind.Folder => FileDrops.ShouldMove(files, t.Folder!, S.Layout.FolderDrop, ctrl, shift) ? DragDropEffects.Move : DragDropEffects.Copy,
            _ => DragDropEffects.Link,
        };
        // Highlight what's under the pointer.
        _dockView.SetDropHover(t.Kind is DropKind.OpenWith or DropKind.Folder ? t.AppId : null);
        _dockView.SetDropHighlight(t.Kind == DropKind.AddToDock);
        _top.SetExplorerDropHover(t.Kind == DropKind.Folder && t.AppId is null);
        var tile = t.Kind == DropKind.OpenWith && !_dragOverDock ? _dragHomeTile : null; // reuse what ResolveDrop found
        if (tile != _dropTile) { _dropTile?.SetDropTarget(false); _dropTile = tile; _dropTile?.SetDropTarget(true); }
        var label = t.Kind switch
        {
            DropKind.OpenWith => "Drop to open with " + t.Label,
            DropKind.Folder => (e.Effects == DragDropEffects.Move ? "Drop to move to " : "Drop to copy to ") + t.Label + "  (Ctrl copies, Shift moves)",
            DropKind.AddToDock => "Drop to add to the dock",
            DropKind.Home => "Drop to add to Home",
            _ => "",
        };
        if (label != _lastDropLabel) { _lastDropLabel = label; if (label.Length > 0) _toast.Show(label); }
    }

    void ClearDropHover()
    {
        _dockView.SetDropHover(null);
        _dockView.SetDropHighlight(false);
        _top.SetExplorerDropHover(false);
        _dropTile?.SetDropTarget(false);
        _dropTile = null;
        _lastDropLabel = "";
        _dragExplorer = null;
    }

    async void OnFilesDropped(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var p = e.GetPosition(_root);
        bool ctrl = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey), shift = e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey);
        ClearDropHover();
        _toast.Hide();
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] dropped || dropped.Length == 0) return;
        var files = dropped.Take(50).ToList();
        var t = ResolveDrop(p);
        _dragExplorer = null;
        // Tell the source what happened before any await. Folder drops report Copy because Arctolite Launch moves the
        // files itself: a source told "Move" might delete the originals on its own.
        e.Effects = t.Kind switch { DropKind.None => DragDropEffects.None, DropKind.Folder => DragDropEffects.Copy, _ => DragDropEffects.Link };
        try
        {
            switch (t.Kind)
            {
                case DropKind.OpenWith:
                    if (_lib.Get(t.AppId!) is not { } app) return;
                    if (!FileDrops.OpenWith(app, files, out var note)) { _toast.Show("Couldn't open: " + note); return; }
                    if (_vm.IsInDock(app.Id)) { _dockView.Bounce(app.Id); _dockView.MarkRunning(app.Id); }
                    if (note is not null) _toast.Show(note);
                    if (S.General.CloseAfterLaunch && note is null) HideLauncher();
                    break;

                case DropKind.Folder:
                    bool move = FileDrops.ShouldMove(files, t.Folder!, S.Layout.FolderDrop, ctrl, shift);
                    // Windows may show progress or "replace or skip" dialogs: let them appear above the launcher.
                    _transfers++;
                    Topmost = false;
                    _suppressHide++;
                    int n;
                    try { n = await FileDrops.TransferAsync(files, t.Folder!, move); }
                    finally { _suppressHide--; if (--_transfers == 0) Topmost = WantsTopmost; }
                    if (IsLauncherVisible) Activate();
                    _toast.Show(n == 0 ? "Nothing was moved (already there, or cancelled)." : $"{(move ? "Moved" : "Copied")} {n} item{(n == 1 ? "" : "s")} to {t.Label}");
                    break;

                case DropKind.AddToDock:
                    int at = _dockView.IndexAtRoot(p); // where the drop landed; several files go there in order
                    foreach (var f in files.Take(12))
                    {
                        string? id = Directory.Exists(f) ? LauncherViewModel.StackId(f)
                            : AddAppsSheet.KnownApp(this, f)?.Id ?? (File.Exists(f) ? AddAppsSheet.AddFile(this, f) : null);
                        if (id is null || _vm.IsInDock(id)) continue;
                        _vm.AddToDock(id, at < 0 ? -1 : at++);
                    }
                    break;

                case DropKind.Home:
                    foreach (var f in files.Take(20))
                    {
                        if (Directory.Exists(f)) _vm.AddCustom(new AppEntry { Name = Path.GetFileName(f.TrimEnd('\\')) is { Length: > 0 } nm ? nm : f, Target = f, Kind = EntryKind.Folder }, _vm.CurrentPage);
                        else if (File.Exists(f)) AddAppsSheet.AddFile(this, f);
                    }
                    _home.Rebuild(true);
                    break;
            }
        }
        catch (Exception ex) { Log.Error("Drop failed", ex); _toast.Show("That drop didn't work: " + ex.Message); }
    }

    public async Task CaptureHotkey()
    {
        var r = await UI.Sheets.HotkeyCapture(this);
        if (r is null) return;
        S.Keyboard.HotkeyModifiers = r.Value.mods;
        S.Keyboard.HotkeyKey = r.Value.key;
        S.Keyboard.HotkeyEnabled = true;
        _data.SettingsUpdated();
        if (_hotkey?.LastError is null) _toast.Show("Shortcut set to " + SettingsSanitizer.FormatHotkey(r.Value.mods, r.Value.key));
    }

    public async Task CaptureCenterHotkey()
    {
        var r = await UI.Sheets.HotkeyCapture(this);
        if (r is null) return;
        S.Keyboard.CenterHotkeyModifiers = r.Value.mods;
        S.Keyboard.CenterHotkeyKey = r.Value.key;
        S.Keyboard.CenterHotkeyEnabled = true;
        _data.SettingsUpdated();
        if (_centerHotkey?.LastError is null) _toast.Show("Arctolite Center shortcut set to " + SettingsSanitizer.FormatHotkey(r.Value.mods, r.Value.key));
    }

    public async Task CaptureSwitcherHotkey()
    {
        var r = await UI.Sheets.HotkeyCapture(this);
        if (r is null) return;
        S.Keyboard.SwitcherHotkeyModifiers = r.Value.mods;
        S.Keyboard.SwitcherHotkeyKey = r.Value.key;
        S.Keyboard.SwitcherHotkeyEnabled = true;
        _data.SettingsUpdated();
        if (_switchHotkey?.LastError is null) _toast.Show("Window switcher shortcut set to " + SettingsSanitizer.FormatHotkey(r.Value.mods, r.Value.key));
    }

    public async Task ShowPageManager() => await UI.Sheets.PageManager(this, () => _home.Rebuild(true));

    public async Task SortApps()
    {
        var modes = new (SortMode mode, string glyph, string text)[]
        {
            (SortMode.Alphabetical, Glyph.Sort, "Alphabetical"), (SortMode.RecentlyInstalled, Glyph.Download, "Recently installed first"),
            (SortMode.RecentlyUsed, Glyph.History, "Recently used first"), (SortMode.MostUsed, Glyph.StarFill, "Most used first"),
            (SortMode.Category, Glyph.Library, "By category"), (SortMode.CategoryFolders, Glyph.Folder, "Into category folders"),
        };
        int i = await _sheets.Pick("Sort apps", modes.Select(m => (m.glyph, m.text)).ToList(), "Rearranges all pages. Undo is available in edit mode.");
        if (i < 0) return;
        _vm.Sort(modes[i].mode);
        _home.GoToPage(0);
        _toast.Show("Apps sorted", "Undo", () => _vm.Undo());
    }

    T WithDialog<T>(Func<T> f)
    {
        _suppressHide++;
        try { return f(); }
        finally { Dispatcher.BeginInvoke(() => _suppressHide--, DispatcherPriority.Background); }
    }

    public Task<string?> PickFile(string filter, string title) => Task.FromResult(WithDialog(() =>
    {
        var d = new UI.ArctolitePicker.OpenFileDialog { Filter = filter, Title = title, CheckFileExists = true, DereferenceLinks = false };
        return d.ShowDialog(this) == true ? d.FileName : null;
    }));

    public Task<string?> PickFolder(string title) => Task.FromResult(WithDialog(() =>
    {
        var d = new UI.ArctolitePicker.OpenFolderDialog { Title = title };
        return d.ShowDialog(this) == true ? d.FolderName : null;
    }));

    public Task<string?> SaveFile(string filter, string defaultName) => Task.FromResult(WithDialog(() =>
    {
        var d = new UI.ArctolitePicker.SaveFileDialog { Filter = filter, FileName = defaultName, AddExtension = true };
        return d.ShowDialog(this) == true ? d.FileName : null;
    }));

    public void InstallForUser()
    {
        var err = Storage.IsInstalledCopy ? null : InstallerService.Install(InstallerService.HasDesktopShortcut || !S.General.FirstRunDone, S.General.StartMenuShortcut, S.Startup.LaunchAtLogin);
        if (err is not null) { _toast.Show("Install failed: " + err); return; }
        _toast.Show("Installed. Restarting from your programs folder…");
        _app.RelaunchFrom(Storage.InstalledExe, "--show");
    }

    public async void Uninstall()
    {
        int i;
        while (true)
        {
            i = await _sheets.Pick($"Uninstall {Brand.Name}?", new[] { (Glyph.Delete, "Uninstall and keep my settings"), (Glyph.Delete, "Uninstall and delete my settings and data"), (Glyph.Upload, "Export my data first (notes, voice memos …)") },
                Storage.IsInstalledCopy
                    ? $"Your apps are not affected. {Brand.Name}, its shortcuts, its startup entry and its Default apps registration are removed."
                    : $"Your apps are not affected. Shortcuts, the startup entry and the Default apps registration are removed, then File Explorer shows {Brand.ExeName}.exe so you can delete it.");
            if (i != 2) break;
            // A zip of the person's notes, recordings, calendars … first; then back to the choice.
            await DataExportUi.RunAsync(_sheets, PickFolder, m => _toast.Show(m));
        }
        if (i < 0) return;
        bool deleteData = i == 1, deleteDocuments = false;
        if (deleteData)
        {
            var choice = await ConfirmDataRemoval($"Uninstall and delete everything?", "Uninstall and delete");
            if (choice is null) return;
            deleteDocuments = choice.Value;
        }
        bool installed = Storage.IsInstalledCopy;
        var exe = Storage.ExePath;
        Log.Note("Uninstall requested (" + (deleteData ? "delete settings and data" : "keep settings") + ")");
        // A separate copy running next to an installed Arctolite Launch mustn't remove the installed one's shortcuts.
        bool otherInstalled = !installed && File.Exists(Storage.InstalledExe);
        InstallerService.Uninstall(removeUserData: deleteData, systemEntries: !otherInstalled, removeDocuments: deleteDocuments, deferred: true);
        if (!installed)
        {
            // A copy that was never installed (e.g. run from Downloads) can't delete itself while running:
            // show it in File Explorer so it can be deleted with one more click.
            try { Platform.Shell.OpenFolderAndSelect(exe); } catch { }
        }
        _app.Exit(saveData: !deleteData);
    }

    /// <summary>
    /// Settings › Advanced › Reset everything: every setting and all the apps' data go (as with uninstalling and
    /// deleting everything), then Arctolite starts again as on its first day. It stays installed.
    /// </summary>
    public async Task ResetEverything()
    {
        var choice = await ConfirmDataRemoval("Reset everything?", "Reset everything", reset: true);
        if (choice is null) return;
        Log.Note("Reset everything" + (choice.Value ? " (with documents)" : ""));
        var items = Arctolite.Core.Install.ArctoliteFootprint.ForReset(DataReset.Catalog(), deleteDocuments: choice.Value);
        Log.ErrorsEnabled = false; Log.VerboseEnabled = false;
        DataReset.AfterExit = new DataReset.ExitPlan(items, RemoveProgramFolder: false, Relaunch: true);
        _app.Exit(saveData: false);
    }

    /// <summary>
    /// Lists what will be removed (what's actually on this PC) with a tick box for your own documents (off: kept).
    /// Null = cancelled; otherwise whether documents are removed too.
    /// </summary>
    async Task<bool?> ConfirmDataRemoval(string title, string ok, bool reset = false)
    {
        var all = DataReset.Catalog();
        var data = await DataReset.DescribeAsync(all.Where(x => x.Scope == Arctolite.Core.Install.FootprintScope.Data));
        var docs = await DataReset.DescribeAsync(all.Where(x => x.Scope == Arctolite.Core.Install.FootprintScope.Documents));
        var r = await _sheets.Show<int?>(done =>
        {
            var sp = new StackPanel();
            sp.Children.Add(SheetHost.Header(title, reset
                ? $"{Brand.Name} starts again as on its first day. It stays installed; your apps and files elsewhere aren't touched. This removes:"
                : "This can't be undone. Your apps and files elsewhere aren't touched. This removes:"));
            var list = new StackPanel();
            foreach (var line in data.DefaultIfEmpty("Nothing is stored yet."))
                list.Children.Add(Ui.Text("•  " + line, 14, Theme.Text, wrap: true));
            sp.Children.Add(new ScrollViewer { Content = list, MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Margin = new Thickness(0, 4, 0, 8) });
            GlassCheckBox? box = null;
            if (docs.Count > 0)
            {
                box = new GlassCheckBox("Also delete things I made", string.Join(" • ", docs) + ". Off: they're kept.", false);
                sp.Children.Add(box);
            }
            // Keep a copy first: a zip of notes, voice memos, boards, calendars … (opens on top of this sheet).
            var export = new GlassButton(Glyph.Upload, "Export my data first…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 4) };
            export.Click += async () => await DataExportUi.RunAsync(_sheets, PickFolder, m => _toast.Show(m));
            sp.Children.Add(export);
            var cancel = new GlassButton(null, "Cancel");
            var go = new GlassButton(null, ok, danger: true);
            cancel.Click += () => done(null);
            go.Click += () => done(box?.IsChecked == true ? 1 : 0);
            sp.Children.Add(SheetHost.Buttons(cancel, go));
            return sp;
        }, 560);
        return r is null ? null : r == 1;
    }

    public async Task ResetLayout()
    {
        int i = await _sheets.Pick("Start the Home screen over", new[]
        {
            (Glyph.Apps, "With all my apps, A to Z"),
            (Glyph.Page, "Empty: I'll add the apps I want"),
        }, "Folders and arrangement are replaced. Nothing is uninstalled, and Undo is available.");
        if (i < 0) return;
        _vm.ResetHome(blank: i == 1);
        _home.GoToPage(0);
    }

    /// <summary>
    /// The window bar's tray button: step aside so the Windows taskbar is visible, then open its hidden-icons
    /// flyout (the ^ by the clock). If that button can't be found, the notification area gets keyboard focus instead.
    /// </summary>
    void OpenSystemTray()
    {
        HideLauncher(immediate: true, reason: "opened the system tray");
        _ = Task.Run(async () =>
        {
            await Task.Delay(300);
            if (SystemTray.OpenOverflow()) return;
            SystemTray.FocusNotificationArea();
        });
    }

    bool _quitAsking;

    /// <summary>
    /// The X: close Arctolite Launch completely (settings and layout are saved first). Arctolite Files windows live in this
    /// app too, so if one is open (or a copy is running) it asks first instead of closing them out from under you.
    /// </summary>
    async void QuitFromCloseButton()
    {
        if (_quitAsking) return;
        int files = UI.FilesWindow.OpenCount, running = FileOps.Running;
        if (files > 0 || running > 0)
        {
            _quitAsking = true;
            try
            {
                if (!IsLauncherVisible) ShowLauncher();
                var question = running > 0
                    ? "Arctolite Files is still copying or moving files. Quitting now would stop it partway."
                    : $"Arctolite Files is open ({files} window{(files == 1 ? "" : "s")}). Quitting {Brand.Name} closes it too.";
                int i = await _sheets.Pick($"Quit {Brand.Name}?", new[]
                {
                    (Glyph.Hide, $"Just tuck {Brand.Name} away (keep Arctolite Files open)"),
                    (Glyph.Power, running > 0 ? "Quit anyway (stops the file operation)" : "Quit everything"),
                }, question);
                if (i == 0) { HideLauncher(); return; }
                if (i != 1) return;
            }
            finally { _quitAsking = false; }
        }
        Log.Note("Quit from the close button");
        _app.Exit();
    }

    /// <summary>Handles a command line from a second launch (shortcut, taskbar, Start menu).</summary>

    public void HandleArgs(string[] args)
    {
        var a = args.Select(x => x.ToLowerInvariant()).ToList();
        if (a.Contains("--exit")) { _app.Exit(); return; }
        if (a.Contains("--settings")) { ShowLauncher("General"); return; }
        if (a.Contains("--hide")) { HideLauncher(); return; }
        if (a.Contains("--show")) { ShowLauncher(); return; }
        if (a.Contains("--windows")) { OpenSwitcher(); return; }
        if (a.Contains("--center")) { ToggleGlassCenter(); return; }
        if (a.Contains("--assist") && Brand.HasCompanions) { OpenAssistSettings(); return; }
        if (a.Contains("--apps")) { OpenArctoliteApps(); return; }
        if (a.Contains("--choose-apps") && Brand.HasCompanions) { ShowLauncher(); _ = ChooseArctoliteApps(); return; }
        foreach (var app in ArctoliteApps.All.Where(x => ArctoliteApps.Openers.ContainsKey(x.Key)))
        {
            int ai = a.IndexOf(app.Arg);
            if (ai >= 0) { OpenBuiltIn(app.Key, ai + 1 < args.Length && !args[ai + 1].StartsWith("--") ? args[ai + 1] : null); return; }
        }
        int bi = a.IndexOf("--browser");
        if (bi >= 0) { OpenArctoliteBrowser(bi + 1 < args.Length && !args[bi + 1].StartsWith("--") ? Arctolite.Core.Install.DefaultApps.BrowserTarget(args[bi + 1]) : null); return; }
        int phi = a.IndexOf("--photos");
        if (phi >= 0) { OpenArctolitePhotos(phi + 1 < args.Length && !args[phi + 1].StartsWith("--") ? args[phi + 1] : null); return; }
        int pi = a.IndexOf("--player");
        if (pi >= 0) { OpenArctolitePlayer(args.Skip(pi + 1).TakeWhile(x => !x.StartsWith("--")).ToList()); return; }
        int fi = a.IndexOf("--files");
        if (fi >= 0) { OpenArctoliteFiles(fi + 1 < args.Length && !args[fi + 1].StartsWith("--") ? args[fi + 1] : null); return; }
        if (a.Contains("--startup")) return;
        Toggle();
    }
}
