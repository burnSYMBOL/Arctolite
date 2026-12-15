using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Layout;
using Arctolite.Core.Models;
using Arctolite.Core.Tutorial;
using Arctolite.Services;
using Arctolite.UI;

namespace Arctolite;

/// <summary>
/// The interactive tutorial (<see cref="CoachTutorial"/>): once right after first-run setup, offered once to people who
/// set up before it existed ("Take a quick tour of what's new?"), and from Settings › General › Interactive tutorial. This part tells it what Home has, where each thing is, what's open, and what the user did.
/// <para>
/// 3.14: it also does each step's demo for real (swipes the pages, makes a folder, opens a widget's sheet and changes
/// it…) and puts Home back afterwards: a snapshot of the settings, layout and user data is taken when the tour starts
/// (and kept in a file while it runs, <see cref="TutorialRecovery"/>), and restored when it ends, however it ends.
/// </para>
/// </summary>
public sealed partial class LauncherWindow
{
    bool _tutorialWired, _tutorialAsked;
    // Last states seen by the poll: a signal is raised only when something opens (not when it was already open).
    bool _tutFolder, _tutSearch, _tutSettings, _tutCenter, _tutIsland;
    int _tutFolders = -1;
    // The tour's snapshot (null when none runs), and what the demos are using.
    TutorialSnapshot? _tutSnapshot;
    LayoutDoc? _demoFolderBefore;
    string? _demoAppId;
    WidgetView? _demoWidget;
    bool _demoIsland;

    /// <summary>Settings › General › Interactive tutorial.</summary>
    public async Task ShowTutorial()
    {
        Log.Note("Tutorial: started from Settings");
        if (CoachTutorial.Current is not null) { Log.Note("Tutorial: one is already running"); return; }
        if (_introShowing) { Log.Note("Tutorial: not now, the intro is open"); return; }
        MarkTutorialOffered();
        if (_settings.IsOpen) _settings.Close();
        if (!IsLauncherVisible) ShowLauncher();
        // Settings slides away first. Its animation follows the animation speed, so wait for it to be gone rather than
        // a fixed time (else the tutorial began "paused" behind Settings).
        for (int i = 0; i < 40 && _settings.IsOpen; i++) await Task.Delay(100);
        if (_settings.IsOpen) { Log.Note("Tutorial: Settings didn't close, hiding it"); _settings.Visibility = Visibility.Collapsed; }
        await Task.Delay(120);
        _ = RunTutorial();
    }

    void MarkTutorialOffered()
    {
        if (S.General.TutorialOffered) return;
        S.General.TutorialOffered = true;
        _data.SettingsUpdated();
    }

    /// <summary>
    /// Set up before the tutorial existed (it only ran after first-run setup in 3.12, so people who updated never saw
    /// it): ask once, "Take a quick tour of what's new?". Busy (a sheet, Settings, the intro): asked next time.
    /// </summary>
    bool OfferTutorialIfDue(bool justUpdated)
    {
        if (_tutorialAsked || _introShowing || CoachTutorial.Current is not null
            || !TutorialRules.OfferToExisting(S.General.FirstRunDone, S.General.TutorialOffered, SafeMode)) return false;
        _tutorialAsked = true;
        Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                await Task.Delay(justUpdated ? 3000 : 1200); // after the "updated" toast
                if (!IsLauncherVisible || _sheets.IsOpen || _settings.IsOpen || _introShowing || CoachTutorial.Current is not null)
                {
                    _tutorialAsked = false; // busy: ask next time
                    return;
                }
                MarkTutorialOffered();
                Log.Note("Tutorial: offered to an existing user");
                bool go = await _sheets.Confirm("Take a quick tour of what's new?",
                    $"Try {Brand.Name} on your real home screen, step by step: pages and the App Library, folders, app menus, widgets, Arctolite Center, search and more. You can replay it any time from Settings › General.",
                    "Start", cancel: "Not now");
                Log.Note("Tutorial offer: " + (go ? "Start" : "Not now"));
                if (!go) return;
                for (int i = 0; i < 20 && _sheets.IsOpen; i++) await Task.Delay(100); // the sheet slides away first
                if (!IsLauncherVisible) ShowLauncher();
                await RunTutorial();
            }
            catch (Exception ex) { Log.Error("Tutorial offer", ex); }
        }, System.Windows.Threading.DispatcherPriority.Background);
        return true;
    }

    /// <summary>After first-run setup: once the last sheet has gone (and the launcher is on screen).</summary>
    async Task StartTutorialAfterSetup()
    {
        MarkTutorialOffered(); // (not offered again later as "what's new")
        try
        {
            for (int i = 0; i < 40 && (_sheets.IsOpen || _settings.IsOpen || _introShowing); i++) await Task.Delay(250);
            await Task.Delay(700);
            if (_sheets.IsOpen || _introShowing) { Log.Note("Tutorial after setup: something else is open, not started"); return; } // it's in Settings › General
            await RunTutorial();
        }
        catch (Exception ex) { Log.Error("Tutorial after setup", ex); }
    }

    async Task RunTutorial()
    {
        if (CoachTutorial.Current is not null) return;
        Log.Note($"Tutorial: starting (launcher {(IsLauncherVisible ? "on screen" : "not on screen")}, page {_vm.CurrentPage + 1}{(_home.OnLibrary ? ", App Library" : "")})");
        WireTutorial();
        try
        {
            // A clean Home to start from: first page, nothing open.
            _menu.Close();
            if (_folder.IsOpen) _folder.Close();
            if (_searchRevealed || _search.Query.Length > 0) CloseSearch();
            if (_vm.Editing) _vm.Editing = false;
            if (_home.OnLibrary || _vm.CurrentPage != 0) _home.GoToHomePage(0);
            _tutFolder = _tutSearch = _tutSettings = _tutCenter = _tutIsland = false;
            _tutFolders = CountFolders();
            _demoFolderBefore = null;
            // Before anything changes: what Home looks like now (put back when the tour ends), also on disk while it runs.
            _tutSnapshot = TutorialSnapshot.Take(S, _data.Layout, _data.User, DateTime.UtcNow);
            TutorialRecovery.Save(_tutSnapshot);
            await CoachTutorial.Run(TutorialEnvironment(), TutorialFeaturesNow());
        }
        catch (Exception ex) { Log.Error("Tutorial", ex); }
        finally { RestoreAfterTutorial(); } // (already done when the tour closed normally)
    }

    /// <summary>Puts Home back as it was before the tour: settings (widgets too), layout and dock, icons and names.</summary>
    void RestoreAfterTutorial()
    {
        var snap = _tutSnapshot;
        if (snap is null) return;
        _tutSnapshot = null;
        _demoFolderBefore = null;
        _demoWidget = null;
        try
        {
            var plan = TutorialRestore.Plan(snap, S, _data.Layout, _data.User);
            if (plan.Any)
            {
                _data.ReplaceForTutorial(plan.Settings, plan.Layout, plan.User);
                if (plan.Layout is not null || plan.User is not null) _vm.DataReplaced(plan.IconsChanged);
                if (_home.OnLibrary || _vm.CurrentPage >= _vm.Engine.PageCount) _home.GoToHomePage(0, animate: false);
            }
            Log.Note("Tutorial: Home put back" + (plan.Any ? $" ({(plan.Settings is null ? "" : "settings ")}{(plan.Layout is null ? "" : "layout ")}{(plan.User is null ? "" : "icons and names")})".Replace(" )", ")") : " (nothing had changed)"));
        }
        catch (Exception ex) { Log.Error("Tutorial: putting Home back", ex); }
        TutorialRecovery.Delete();
    }

    /// <summary>Arctolite is closing: a tour still running ends now and Home is put back before everything is saved.</summary>
    public void EndTutorialForExit()
    {
        if (_tutSnapshot is null) return;
        try { CoachTutorial.Current?.EndNow(); } catch (Exception ex) { Log.Warn("Tutorial at exit: " + ex.Message); }
        RestoreAfterTutorial();
        try { _data.FlushAll(); } catch { } // the restored files are on disk before the snapshot goes
        TutorialRecovery.DeleteNow();
    }

    TutorialEnv TutorialEnvironment() => new()
    {
        Root = _root,
        Below = _content,
        Target = TutorialTargetElement,
        OpenMenu = () => _menu.IsOpen ? _menu.Panel : null,
        Open = TutorialOverlays,
        Prepare = start =>
        {
            switch (start)
            {
                case TutorialStart.LastHomePage when _home.OnLibrary:
                    _home.GoToHomePage(_vm.Engine.PageCount - 1);
                    break;
                // The apps, folders and widgets: from the App Library (or a page with no apps on it) back to the first page.
                case TutorialStart.HomePage when _home.OnLibrary || TileOnScreen(folder: false) is null:
                    if (_home.OnLibrary || _vm.CurrentPage != 0) _home.GoToHomePage(0);
                    break;
            }
        },
        CloseOverlays = () =>
        {
            _menu.Close();
            if (_folder.IsOpen) _folder.Close();
            if (_searchRevealed || _search.Query.Length > 0) CloseSearch();
            if (_quick.IsOpen) _quick.Close();
            if (_switcher.IsOpen) _switcher.Close();
            if (_stack.IsOpen) _stack.Close();
            if (_center?.IsOpen == true) _center.Close(animate: true);
            if (_settings.IsOpen) _settings.Close();
            if (_vm.Editing) _vm.Editing = false;
        },
        Visible = () => IsLauncherVisible,
        Poll = PollTutorial,
        DemoScript = id => TutorialDemos.For(id, DemoContextNow()),
        DemoWhere = DemoWhere,
        DemoPerform = DemoPerform,
        DemoCleanup = DemoCleanup,
        DemoActive = on => { if (on) _suppressHide++; else Dispatcher.BeginInvoke(() => _suppressHide = Math.Max(0, _suppressHide - 1), System.Windows.Threading.DispatcherPriority.Background); },
        Avoid = () => _sheets.IsOpen ? _sheets.TopCard : _settings.IsOpen ? _settings.Sheet : null,
        EdgeHandle = () =>
        {
            try
            {
                if (UI.Apps.Edges.EdgesApp.Config?.Handles.FirstOrDefault(h => h.Enabled && h.Side is Arctolite.Core.Apps.Edges.EdgeSide.Left or Arctolite.Core.Apps.Edges.EdgeSide.Right) is { } h)
                    return (h.Side == Arctolite.Core.Apps.Edges.EdgeSide.Right, h.Position, h.Length);
            }
            catch (Exception ex) { Log.Info("Tutorial: edge handle: " + ex.Message); }
            return (true, 50, 26);
        },
        Restore = RestoreAfterTutorial,
    };

    /// <summary>What Home has now (steps for anything missing or switched off are left out).</summary>
    TutorialFeatures TutorialFeaturesNow()
    {
        var doc = _vm.Engine.Doc;
        int apps = doc.Pages.Sum(p => p.Tiles.Count(t => !t.IsFolder && t.AppId is not null));
        bool edges = false;
        try { edges = !SafeMode && Brand.HasCompanions && UI.Apps.Edges.EdgesApp.Config is { Enabled: true } c && c.Handles.Count > 0; }
        catch (Exception ex) { Log.Info("Tutorial: edges: " + ex.Message); }
        bool library = S.Layout.AppLibrary && _appLibrary is not null;
        return new TutorialFeatures
        {
            MorePages = _vm.Engine.PageCount > 1 || library,
            AppLibrary = library,
            HasFolder = CountFolders() > 0,
            Apps = apps,
            HasWidgets = _widgets.Views.Any(v => v.IsVisible),
            AddButton = _top.AddButton.IsVisible,
            StatusArea = _top.StatusButton.IsVisible && S.Gestures.GlassCenter, // 3.12: the status area opens Arctolite Center
            Edges = edges,
            AI = Brand.HasCompanions && Arctolite.Core.Settings.AIGate.Enabled,
            SettingsButton = _top.SettingsButton.IsVisible,
        };
    }

    int CountFolders() => _vm.Engine.Doc.Pages.Sum(p => p.Tiles.Count(t => t.IsFolder));

    FrameworkElement? TutorialTargetElement(TutorialTarget t) => t switch
    {
        TutorialTarget.HomePages => _home,
        TutorialTarget.AppTile => TileOnScreen(folder: false),
        TutorialTarget.FolderTile => TileOnScreen(folder: true),
        TutorialTarget.AppMenu => _menu.IsOpen ? _menu.Panel : null,
        TutorialTarget.Widget => _widgets.Views.Where(v => v.IsVisible && v.ActualWidth > 0).OrderBy(v => SafeBounds(v).Y).FirstOrDefault(),
        TutorialTarget.AddButton => _top.AddButton,
        TutorialTarget.StatusArea => _top.StatusButton.IsVisible ? _top.StatusButton : null,
        TutorialTarget.SearchBar => _search.IsVisible ? _search : null,
        TutorialTarget.SettingsButton => _top.SettingsButton,
        _ => null,
    };

    /// <summary>The first app (or folder) on the page showing: top row first, then left to right.</summary>
    TileView? TileOnScreen(bool folder)
    {
        if (!_home.IsVisible || _home.OnLibrary) return null;
        var page = SafeBounds(_home);
        if (page.IsEmpty) return null;
        return _home.Tiles
            .Where(v => v.IsVisible && v.ActualWidth > 0 && (folder ? v.IsFolder : !v.IsFolder && v.AppId is not null))
            .Select(v => (v, r: SafeBounds(v)))
            .Where(x => !x.r.IsEmpty && page.Contains(new Point(x.r.X + x.r.Width / 2, x.r.Y + x.r.Height / 2)))
            .OrderBy(x => Math.Round(x.r.Y / 8)).ThenBy(x => x.r.X)
            .Select(x => x.v)
            .FirstOrDefault();
    }

    Rect SafeBounds(FrameworkElement e)
    {
        try { return BoundsInRoot(e); } catch { return Rect.Empty; }
    }

    TutorialOverlay TutorialOverlays()
    {
        var o = TutorialOverlay.None;
        if (_menu.IsOpen) o |= TutorialOverlay.Menu;
        if (_sheets.IsOpen) o |= TutorialOverlay.Sheet;
        if (_settings.IsOpen) o |= TutorialOverlay.Settings;
        if (_folder.IsOpen) o |= TutorialOverlay.Folder;
        if (_searchRevealed || _search.Query.Length > 0 || _searchView.Visibility == Visibility.Visible) o |= TutorialOverlay.Search;
        if (_center?.IsOpen == true) o |= TutorialOverlay.Center;
        if (_quick.IsOpen || _switcher.IsOpen || _stack.IsOpen) o |= TutorialOverlay.Flyout;
        if (_vm.Editing) o |= TutorialOverlay.Editing;
        return o;
    }

    /// <summary>States without an event of their own: reported when they open.</summary>
    void PollTutorial()
    {
        static bool Opened(ref bool last, bool now) { bool r = now && !last; last = now; return r; }
        if (Opened(ref _tutFolder, _folder.IsOpen)) CoachTutorial.Report(TutorialSignal.FolderOpened);
        if (Opened(ref _tutSearch, _searchRevealed || _search.Query.Length > 0)) CoachTutorial.Report(TutorialSignal.SearchOpened);
        if (Opened(ref _tutSettings, _settings.IsOpen)) CoachTutorial.Report(TutorialSignal.SettingsOpened);
        if (Opened(ref _tutCenter, _center?.IsOpen == true)) CoachTutorial.Report(TutorialSignal.CenterOpened);
        bool island = false;
        try { island = UI.AIIsland.IsOpen; } catch { }
        if (Opened(ref _tutIsland, island)) CoachTutorial.Report(TutorialSignal.AIIslandOpened);
    }

    /// <summary>What the user does, reported to the tutorial (ignored when none is running). Wired once.</summary>
    void WireTutorial()
    {
        if (_tutorialWired) return;
        _tutorialWired = true;
        _home.PageChanged += () =>
        {
            CoachTutorial.Report(TutorialSignal.PageChanged);
            if (_home.OnLibrary) CoachTutorial.Report(TutorialSignal.LibraryShown);
        };
        _home.FolderActivated += _ => CoachTutorial.Report(TutorialSignal.FolderOpened);
        _home.ContextMenuRequested += (v, _) => { if (v is { IsFolder: false, AppId: not null }) CoachTutorial.Report(TutorialSignal.AppMenuOpened); };
        _folder.ContextMenuRequested += (v, _, _) => { if (v.AppId is not null) CoachTutorial.Report(TutorialSignal.AppMenuOpened); };
        _dockView.ContextRequested += (_, _, _) => CoachTutorial.Report(TutorialSignal.AppMenuOpened);
        if (_appLibrary is not null) _appLibrary.AppContextRequested += (_, _) => CoachTutorial.Report(TutorialSignal.AppMenuOpened);
        _widgets.CustomizeOpened += () => CoachTutorial.Report(TutorialSignal.WidgetCustomizeOpened);
        _top.AddClicked += () => CoachTutorial.Report(TutorialSignal.AddOpened);
        _vm.LayoutChanged += _ =>
        {
            int n = CountFolders();
            if (_tutFolders >= 0 && n > _tutFolders) CoachTutorial.Report(TutorialSignal.FolderMade);
            _tutFolders = n;
        };
        SystemActions.Ran += key => Dispatcher.BeginInvoke(() => CoachTutorial.Report(TutorialSignal.EdgeActionRan));
    }

    // ───────────────────────────── the demos ─────────────────────────────

    DemoContext DemoContextNow() => new()
    {
        HomePages = _vm.Engine.PageCount,
        Library = S.Layout.AppLibrary && _appLibrary is not null,
        WidgetHasOwnLook = TutorialTargetElement(TutorialTarget.Widget) is ClockWidget or NotesWidget,
        Island = Brand.HasCompanions && Arctolite.Core.Settings.AIGate.Enabled,
    };

    /// <summary>The first two apps on the page showing, in reading order (the folder demo drops the second on the first).</summary>
    (TileView first, TileView second)? DemoTiles()
    {
        if (!_home.IsVisible || _home.OnLibrary) return null;
        var page = SafeBounds(_home);
        var apps = _home.Tiles
            .Where(v => v.IsVisible && v.ActualWidth > 0 && !v.IsFolder && v.AppId is not null)
            .Select(v => (v, r: SafeBounds(v)))
            .Where(x => !x.r.IsEmpty && page.Contains(new Point(x.r.X + x.r.Width / 2, x.r.Y + x.r.Height / 2)))
            .OrderBy(x => Math.Round(x.r.Y / 8)).ThenBy(x => x.r.X)
            .Select(x => x.v).Take(2).ToList();
        return apps.Count == 2 ? (apps[0], apps[1]) : null;
    }

    /// <summary>The app the menu and icon demos use: one with a bundled iOS-style icon when there's one on the page (no download needed), else the first.</summary>
    TileView? DemoAppTile()
    {
        var first = TileOnScreen(folder: false);
        if (first is null) return null;
        try
        {
            var bundled = _home.Tiles.FirstOrDefault(v => v.IsVisible && v.ActualWidth > 0 && !v.IsFolder && v.AppId is { } id && v.Page == _vm.CurrentPage
                && WebIconService.IosKey(id) is { } key && Arctolite.Core.Icons.WebIcons.Drawn(key) is not null);
            if (bundled is not null && !SafeBounds(bundled).IsEmpty) return bundled;
        }
        catch { }
        return first;
    }

    /// <summary>A button in a sheet (or menu) by its accessible name's start, or by its text.</summary>
    static GlassButton? FindButton(DependencyObject? root, string nameStart, string? text = null)
    {
        if (root is null) return null;
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            if (d is GlassButton b && b.IsVisible)
            {
                var name = AutomationProperties.GetName(b) ?? "";
                if (nameStart.Length > 0 && name.StartsWith(nameStart, StringComparison.OrdinalIgnoreCase)) return b;
                if (text is not null && Texts(b).Any(t => string.Equals(t, text, StringComparison.OrdinalIgnoreCase))) return b;
            }
            int n = d is Visual ? VisualTreeHelper.GetChildrenCount(d) : 0;
            for (int i = n - 1; i >= 0; i--) stack.Push(VisualTreeHelper.GetChild(d, i));
        }
        return null;

        static IEnumerable<string> Texts(DependencyObject d)
        {
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is TextBlock t) yield return t.Text;
                foreach (var x in Texts(c)) yield return x;
            }
        }
    }

    /// <summary>Scrolls a button in a sheet into view (so the finger and the ring find it on screen).</summary>
    GlassButton? ScrolledTo(GlassButton? b)
    {
        if (b is null) return null;
        try { b.BringIntoView(); _root.UpdateLayout(); } catch { }
        return b;
    }

    /// <summary>The widget step's change: its face or note colour ("own"), or its style.</summary>
    GlassButton? DemoWidgetButton(string? which)
    {
        if (_demoWidget is not { } v || _sheets.TopCard is not { } card) return null;
        var item = v.Item;
        if (which == "own")
        {
            if (v is ClockWidget)
            {
                var face = TutorialDemos.ClockFaceFor(item.ClockFace);
                var spec = Arctolite.Core.Settings.ClockFaces.All.FirstOrDefault(f => f.Id == face);
                return spec is null ? null : FindButton(card, "Clock face: " + spec.Name);
            }
            if (v is NotesWidget)
                return TutorialDemos.NoteColourFor(item.Color, NotesWidget.Colors_) is { } colour ? FindButton(card, "Note colour: " + colour) : null;
            return null;
        }
        var look = TutorialDemos.LookFor(item.Look);
        var name = WidgetLooks.All.FirstOrDefault(l => l.look == look).name;
        return name is null ? null : FindButton(card, "Style: " + name);
    }

    DemoPoints DemoWhere(DemoOp op)
    {
        switch (op.Action)
        {
            case DemoAction.GoToPage2 or DemoAction.GoToLibrary or DemoAction.GoToFirstPage:
                return new(_home);
            case DemoAction.MakeFolder:
                return DemoTiles() is { } t ? new(t.second, t.first) : default;
            case DemoAction.OpenFolder:
                return new(TileOnScreen(folder: true));
            case DemoAction.OpenAppMenu:
                return new(DemoAppTile());
            case DemoAction.OpenChangeIcon:
                return new(FindButton(_menu.Panel, "", "Change icon…"));
            case DemoAction.PointIosIcon:
                return new(FindButton(_sheets.TopCard, "Use the iOS icon") ?? FindButton(_sheets.TopCard, "", "Find an iOS icon…"));
            case DemoAction.OpenWidgetCustomize:
                return new(TutorialTargetElement(TutorialTarget.Widget));
            case DemoAction.ChangeWidget:
                return new(ScrolledTo(DemoWidgetButton(op.Arg)));
            case DemoAction.OpenAddChooser:
                return new(_top.AddButton);
            case DemoAction.ChooseAddWidget:
                return new(FindButton(_sheets.TopCard, "Add a widget"));
            case DemoAction.PreviewWidget:
                return new(ScrolledTo(FindButton(_sheets.TopCard, WidgetManager.Info(Arctolite.Core.Settings.WidgetKind.Clock).Name + ".")));
            case DemoAction.OpenCenter:
                return new(_top.StatusButton);
            case DemoAction.OpenSearch:
                return new(_search);
            case DemoAction.OpenSettings:
                return new(_top.SettingsButton);
            case DemoAction.ShowSettingsCategory:
                return new(_settings.NavButton(op.Arg ?? TutorialDemos.SettingsCategory));
            default:
                return default;
        }
    }

    async Task<bool> DemoPerform(DemoOp op, CancellationToken ct)
    {
        switch (op.Action)
        {
            case DemoAction.GoToPage2:
                if (_vm.Engine.PageCount < 2) return false;
                _home.GoToHomePage(1);
                return true;
            case DemoAction.GoToLibrary:
                return _home.GoToLibrary();
            case DemoAction.GoToFirstPage:
                _home.GoToHomePage(0);
                return true;

            case DemoAction.MakeFolder:
            {
                // Replayed (or back to this step): the folder the demo made before goes first.
                if (_demoFolderBefore is { } earlier)
                {
                    _vm.Engine.Replace(earlier.DeepClone());
                    _vm.SaveLayout();
                    _home.Rebuild(false);
                    await Task.Delay(60, ct);
                }
                if (DemoTiles() is not { } t || t.second.AppId is not { } dragged) return false;
                _demoFolderBefore ??= _vm.Engine.Doc.DeepClone();
                // The real drop: the same merge a drag onto another app does (named by the apps' category).
                _vm.Mutate(e => HomeDrop.Merge(e, t.second.TileId, dragged, t.first.TileId, _vm.CategoryFor) is not null);
                return CountFolders() > 0;
            }
            case DemoAction.OpenFolder:
                if (TileOnScreen(folder: true) is not { } f) return false;
                _menu.Close();
                _folder.Open(f, _home.IconRectInRoot(f));
                return true;
            case DemoAction.CloseFolder:
                if (_folder.IsOpen) _folder.Close();
                return true;

            case DemoAction.OpenAppMenu:
            {
                if (DemoAppTile() is not { AppId: { } id } v) return false;
                _demoAppId = id;
                ShowAppMenu(id, v, _home.IconRectInRoot(v), null);
                await Task.Delay(30, ct);
                return true;
            }
            case DemoAction.CloseMenu:
                _menu.Close();
                return true;
            case DemoAction.OpenChangeIcon:
                if (_demoAppId is not { } app) return false;
                _menu.Close();
                _ = ChangeIconSheet(app, demo: true); // the real sheet; its preview never downloads anything
                return true;
            case DemoAction.PointIosIcon:
                return true;

            case DemoAction.OpenWidgetCustomize:
                if (TutorialTargetElement(TutorialTarget.Widget) is not WidgetView w) return false;
                _demoWidget = w;
                _widgets.ShowMenu(w);
                return true;
            case DemoAction.ChangeWidget:
            {
                // Pressing the real choice in the real sheet: the widget behind it changes and it's saved (put back at the end).
                var b = DemoWidgetButton(op.Arg);
                if (b is null) return op.Arg == "own"; // no face or colour to change: the style still shows
                b.Raise();
                return true;
            }

            case DemoAction.OpenAddChooser:
                _ = AddFromPlus();
                return true;
            case DemoAction.ChooseAddWidget:
                if (FindButton(_sheets.TopCard, "Add a widget") is not { } add) return false;
                add.Raise(); // the gallery opens (nothing is added unless "Add widget" is pressed)
                return true;
            case DemoAction.PreviewWidget:
                if (FindButton(_sheets.TopCard, WidgetManager.Info(Arctolite.Core.Settings.WidgetKind.Clock).Name + ".") is not { } clock) return false;
                clock.Raise(); // its live preview
                return true;
            case DemoAction.CloseSheet:
                _sheets.CancelTop();
                return true;

            case DemoAction.OpenCenter:
                if (!S.Gestures.GlassCenter) return false;
                if (_center?.IsOpen != true) ToggleGlassCenter(); // the notifications open beside it
                return true;
            case DemoAction.CloseCenter:
                if (_center?.IsOpen == true) _center.Close(animate: true);
                await Task.Delay(250, ct);
                if (IsLauncherVisible) Activate();
                return true;

            case DemoAction.OpenSearch:
                RevealSearch(focus: false);
                return true;
            case DemoAction.TypeQuery:
            {
                var text = op.Arg ?? TutorialDemos.SampleQuery;
                int each = DemoTiming.TypeMs(Anim.Reduced, Anim.Enabled);
                if (each <= 0) _search.Query = text;
                else
                    for (int i = 1; i <= text.Length; i++)
                    {
                        _search.Query = text[..i];
                        await Task.Delay(each, ct);
                    }
                UpdateSearch(); // the quick answer at once (not after the typing pause)
                return true;
            }
            case DemoAction.ClearSearch:
                CloseSearch();
                return true;

            case DemoAction.OpenIsland:
                // Shown for a moment: never listening, never asking anything.
                _demoIsland = UI.AIIsland.ShowForTour();
                return _demoIsland;
            case DemoAction.CloseIsland:
                if (_demoIsland) UI.AIIsland.HideForTour();
                _demoIsland = false;
                await Task.Delay(200, ct);
                if (IsLauncherVisible) Activate();
                return true;

            case DemoAction.OpenSettings:
                OpenSettings();
                return true;
            case DemoAction.ShowSettingsCategory:
                _settings.Show(op.Arg ?? TutorialDemos.SettingsCategory);
                return true;
            case DemoAction.CloseSettings:
                _settings.Close();
                return true;
        }
        return true;
    }

    /// <summary>Closes whatever a demo may have left open (Next, Back, Replay, the end).</summary>
    void DemoCleanup()
    {
        _menu.Close();
        for (int i = 0; i < 6 && _sheets.IsOpen; i++) _sheets.CancelTop();
        if (_folder.IsOpen) _folder.Close();
        if (_searchRevealed || _search.Query.Length > 0) CloseSearch();
        if (_center?.IsOpen == true) _center.Close(animate: true);
        if (_settings.IsOpen) _settings.Close();
        if (_demoIsland) { try { UI.AIIsland.HideForTour(); } catch { } _demoIsland = false; }
        if (_vm.Editing) _vm.Editing = false;
    }
}
