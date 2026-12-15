using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Arctolite.Services;
using Arctolite.Services.AppManager;
using Arctolite.UI.AppManager;

namespace Arctolite.UI;

/// <summary>
/// The first-run intro: a full-screen, paged, illustrated walkthrough. One topic per page (a large drawing made of
/// vector shapes with a little gentle motion, a title and a sentence or two), page dots, Back / Next / Skip, and a
/// topic list to jump straight to what you want. Pages turn only sideways: a finger, pen or mouse dragged left or
/// right, a touchpad's two-finger swipe left or right (or Shift+wheel), and the Left/Right arrow keys. Up and down (a
/// vertical swipe, the wheel, Up/Down) only scroll the page's words and settings (rules in <see cref="IntroPaging"/>). Replayable from Settings › General. Pages carry their own live settings (see
/// <see cref="IntroSettings"/>), and the last page, "Choose apps on Home", is the picker itself.
/// </summary>
public static class IntroTour
{
    const int WM_MOUSEHWHEEL = 0x020E;

    static TourView? _open;

    /// <summary>
    /// A two-finger touchpad swipe the launcher's own touchpad hook caught (it may see WM_MOUSEHWHEEL before the
    /// tour's hook does): true when the tour took it.
    /// </summary>
    public static bool TakeTouchpad(int delta) => _open is { } t && t.Touchpad(delta);

    /// <summary>
    /// Shows the tour. <paramref name="firstRun"/>: setup comes right after it. The result says which pages were seen
    /// (the setup sheet doesn't ask those settings again) and the answer on the apps page, for the caller to save.
    /// </summary>
    /// <remarks>
    /// First run: only Skip or the last page's button end it (not Escape, a tap outside or a swipe down),
    /// and the launcher keeps it open while minimized or in the background (see LauncherWindow.Intro.cs). First run
    /// saves the page and the topics seen as it goes, so closing Arctolite mid-tour opens it again on that page.
    /// </remarks>
    public static async Task<IntroResult> Show(ILauncherHost host, bool firstRun)
    {
        var pages = IntroPages.All(Brand.Name, chooseApps: Brand.HasCompanions, defaultApps: Brand.HasCompanions && !Storage.IsPortable);
        var g = host.Vm.Data.Settings.General;
        int start = firstRun ? IntroResume.StartPage(pages, g.IntroResumeTopic) : 0;
        var seenBefore = firstRun ? IntroResume.ParseSeen(g.IntroResumeSeen) : new HashSet<IntroTopic>();
        TourView? view = null;
        var r = await host.Sheets.Show<IntroEnd?>(done => view = new TourView(host, pages, firstRun, e => done(e), start, seenBefore), 10000, dismissable: !firstRun);
        var s = host.Vm.Data.Settings;
        if (!s.General.IntroSeen) { s.General.IntroSeen = true; host.Vm.Data.SettingsUpdated(); }
        if (view is null) return IntroResult.NotShown;
        if (firstRun)
        {
            // The tour is over; what it covered stays saved until setup is done (Sheets.Welcome clears it).
            s.General.IntroResumeTopic = null;
            s.General.IntroResumeSeen = IntroResume.SaveSeen(view.Seen);
            host.Vm.Data.SaveSettingsQuietly();
        }
        return new IntroResult(r ?? IntroEnd.Skipped, view.Seen, view.AppsAnswer());
    }

    sealed class TourView : Grid
    {
        readonly ILauncherHost _host;
        readonly IReadOnlyList<IntroPageText> _pages;
        readonly HashSet<IntroTopic> _seen = new();
        readonly bool _firstRun;
        readonly Action<IntroEnd> _done;
        readonly IntroPager _pager;
        readonly IntroWheel _wheel = new();
        readonly Stopwatch _clock = Stopwatch.StartNew();
        readonly Grid _stage = new() { ClipToBounds = true };
        readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly GlassButton _back, _next, _skip, _topicsBtn;
        readonly Grid _topics = new() { Visibility = Visibility.Collapsed };
        Page? _current;
        HwndSource? _hooked;

        public TourView(ILauncherHost host, IReadOnlyList<IntroPageText> pages, bool firstRun, Action<IntroEnd> done, int start = 0, IEnumerable<IntroTopic>? seenBefore = null)
        {
            _host = host;
            _pages = pages;
            _firstRun = firstRun;
            _done = done;
            _pager = new IntroPager(pages.Count, start);
            if (seenBefore is not null) _seen.UnionWith(seenBefore);
            Focusable = false;
            Background = Brushes.Transparent; // the whole sheet takes swipes, gaps included
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top: the topic list on the left, Skip on the right.
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            _topicsBtn = new GlassButton(Glyph.Grid, "All topics", glyphSize: 16) { MinHeight = 52 };
            _topicsBtn.Click += () => ShowTopics(_topics.Visibility != Visibility.Visible);
            AutomationProperties.SetName(_topicsBtn, "All topics: jump to any page");
            _skip = new GlassButton(null, firstRun ? "Skip" : "Close") { MinHeight = 52, MinWidth = 110 };
            _skip.Click += () => _done(IntroEnd.Skipped);
            AutomationProperties.SetName(_skip, firstRun ? "Skip the intro" : "Close the intro");
            // Minimize: go and do something else (allow Arctolite in a firewall, say); the tour waits on this page,
            // downloads carry on, and the taskbar button, Alt+Tab, the hotkey or the tray bring it back.
            var minimize = new GlassButton(Glyph.Minus, "Minimize", glyphSize: 14) { MinHeight = 52, Margin = new Thickness(0, 0, 10, 0) };
            minimize.Click += () => { try { host.OwnerWindow.WindowState = WindowState.Minimized; } catch (Exception ex) { Log.Warn("Intro minimize: " + ex.Message); } };
            AutomationProperties.SetName(minimize, "Minimize: the intro waits on this page");
            minimize.ToolTip = "Minimize. The intro waits on this page; downloads keep going.";
            DockPanel.SetDock(_topicsBtn, Dock.Left);
            DockPanel.SetDock(_skip, Dock.Right);
            DockPanel.SetDock(minimize, Dock.Right);
            top.Children.Add(_topicsBtn);
            top.Children.Add(_skip);
            top.Children.Add(minimize);
            top.Children.Add(new Border());
            Children.Add(top);

            SetRow(_stage, 1);
            Children.Add(_stage);

            // Bottom: Back, the page dots, Next.
            var bottom = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _back = new GlassButton(Glyph.Back, "Back", glyphSize: 16) { MinHeight = 60, MinWidth = 140 };
            _back.Click += () => Go(_pager.Index - 1);
            _next = new GlassButton(null, "Next", accent: true) { MinHeight = 60, MinWidth = 170 };
            _next.Click += () => { if (_pager.IsLast) Finish(); else Go(_pager.Index + 1); };
            SetColumn(_dots, 1);
            SetColumn(_next, 2);
            bottom.Children.Add(_back);
            bottom.Children.Add(_dots);
            bottom.Children.Add(_next);
            SetRow(bottom, 2);
            Children.Add(bottom);

            BuildTopics();
            SetRowSpan(_topics, 3);
            Children.Add(_topics);

            for (int i = 0; i < pages.Count; i++)
            {
                int idx = i;
                var dot = new Border { Height = 10, Width = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(5, 0, 5, 0), Background = Theme.Track };
                // A bigger target than the dot itself.
                var hit = new Border { Background = Brushes.Transparent, Padding = new Thickness(2, 18, 2, 18), Child = dot, Cursor = Cursors.Hand };
                hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; Go(idx); };
                AutomationProperties.SetName(hit, $"Page {i + 1}: {pages[i].Short}");
                _dots.Children.Add(hit);
            }

            Loaded += (_, _) => { FillSheet(); Hook(); _open = this; };
            Unloaded += (_, _) => { Unhook(); _current?.Stop(); if (_open == this) _open = null; };
            // 3.17: the page's endless motion stops while nobody can see the tour and starts again when seen.
            Arctolite.UI.Seen.PresenceWatch.Attach(this, visible => { if (visible) { _current?.Stop(); _current?.Start(); } else _current?.Stop(); });
            _stage.SizeChanged += (_, _) => _current?.Arrange(_stage.ActualWidth, _stage.ActualHeight);
            PreviewKeyDown += OnKey;
            PreviewMouseWheel += (_, e) =>
            {
                if (_topics.Visibility == Visibility.Visible) return;
                // Shift+wheel is a sideways scroll: it turns the page like a touchpad's two-finger swipe left or right.
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && IntroPaging.WheelTurnsPage(sideways: true))
                {
                    e.Handled = true;
                    Turn(_wheel.Add(-e.Delta, _clock.Elapsed.TotalMilliseconds));
                    return;
                }
                if (ScrollsHere(e.OriginalSource as DependencyObject, e.Delta)) return; // a page's settings or the app picker scroll
                // Up and down never turn the page (IntroPaging.WheelTurnsPage(false)): they scroll the page's words and settings.
                e.Handled = true;
                _current?.ScrollBy(-e.Delta);
            };
            SetupSwipe();
            Show(_pager.Index, 0);
        }

        /// <summary>The sheet's card fills the window (less a small margin), with a slimmer edge.</summary>
        void FillSheet()
        {
            if (Parent is not Border card) return;
            card.Padding = new Thickness(24, 18, 24, 18);
            if (card.MaxHeight > 0 && double.IsFinite(card.MaxHeight)) card.Height = card.MaxHeight;
        }

        // ───────── paging ─────────

        void Turn(int dir) { if (dir != 0) Go(_pager.Index + dir); }

        bool _aiReminded, _leavingAI;

        void Go(int index)
        {
            // Going on from the Arctolite AI page: the HD voice starts downloading with the model, and (once) a
            // reminder when AI is on but the model isn't downloaded. Going on is always allowed.
            if (index > _pager.Index && _pages[_pager.Index].Topic == IntroTopic.AI && !_leavingAI)
            {
                _leavingAI = true;
                SpringBack();
                _ = LeaveAI(index);
                return;
            }
            int from = _pager.Index;
            if (!_pager.GoTo(index)) { SpringBack(); return; }
            ShowTopics(false);
            Show(_pager.Index, Math.Sign(_pager.Index - from));
        }

        void Show(int index, int dir)
        {
            var old = _current;
            _seen.Add(_pages[index].Topic);
            SaveProgress(index);
            var page = new Page(_pages[index], index, _pages.Count, _firstRun, this);
            _current = page;
            page.Arrange(_stage.ActualWidth, _stage.ActualHeight);
            _stage.Children.Add(page.Root);
            double w = Math.Max(300, _stage.ActualWidth);
            if (old is not null)
            {
                old.Stop();
                old.Root.IsHitTestVisible = false;
                if (Anim.Enabled && dir != 0)
                {
                    Anim.To(old.Slide, TranslateTransform.XProperty, -dir * w * 0.35, 260, Anim.EaseOut);
                    Anim.Fade(old.Root, 0, 200, () => _stage.Children.Remove(old.Root));
                }
                else _stage.Children.Remove(old.Root);
            }
            if (Anim.Enabled && dir != 0)
            {
                // After a swipe the new page comes in right beside the old one; after a button or key, from a little way off.
                double oldX = old?.Slide.X ?? 0;
                double startX = Math.Abs(oldX) > 1 ? oldX + dir * w : dir * w * 0.3;
                page.Root.Opacity = 0;
                Anim.To(page.Slide, TranslateTransform.XProperty, 0, 420, Anim.Spring, from: Math.Clamp(startX, -w, w));
                Anim.Fade(page.Root, 1, 260);
            }
            page.Start();
            // Chrome follows the page.
            _back.Visibility = _pager.IsFirst ? Visibility.Hidden : Visibility.Visible;
            _next.Text = _pager.IsLast ? (_firstRun ? "Set up" : "Done") : "Next";
            AutomationProperties.SetName(_next, _pager.IsLast ? (_firstRun ? $"Set up {Brand.Name}" : "Finish the intro") : "Next page");
            _skip.Visibility = _pager.IsLast ? Visibility.Hidden : Visibility.Visible;
            for (int i = 0; i < _dots.Children.Count; i++)
            {
                var dot = (Border)((Border)_dots.Children[i]).Child;
                bool on = i == index;
                dot.Background = on ? Theme.AccentBrush : Theme.Track;
                Anim.To(dot, WidthProperty, on ? 30 : 10, 260, Anim.EaseOut);
                AutomationProperties.SetItemStatus(_dots.Children[i], on ? "Current page" : "");
            }
            Ui.Announce(page.Root, $"{_pages[index].Title}. Page {index + 1} of {_pages.Count}. {_pages[index].Body}");
        }

        /// <summary>First run: the page and what's been seen, so a restart comes back here (saved off the UI thread, debounced).</summary>
        void SaveProgress(int index)
        {
            if (!_firstRun) return;
            try
            {
                var g = _host.Vm.Data.Settings.General;
                g.IntroResumeTopic = _pages[index].Topic.ToString();
                g.IntroResumeSeen = IntroResume.SaveSeen(_seen);
                _host.Vm.Data.SaveSettingsQuietly();
            }
            catch (Exception ex) { Log.Warn("Intro progress: " + ex.Message); }
        }

        void SpringBack()
        {
            if (_current is { } p && Math.Abs(p.Slide.X) > 0.5) Anim.To(p.Slide, TranslateTransform.XProperty, 0, 320, Anim.Spring);
        }

        async Task LeaveAI(int index)
        {
            try
            {
                if (await IntroSettings.LeavingAI(_host, _aiReminded)) _aiReminded = true;
            }
            catch (Exception ex) { Log.Warn("Intro AI: " + ex.Message); }
            Go(index);
            _leavingAI = false;
        }

        internal void Finish() => _done(IntroEnd.Done);
        internal void JumpTo(IntroTopic t) { int i = _pages.ToList().FindIndex(p => p.Topic == t); if (i >= 0) Go(i); }
        internal IReadOnlyList<IntroPageText> Pages => _pages;
        internal ILauncherHost Host => _host;
        internal IReadOnlySet<IntroTopic> Seen => _seen;

        /// <summary>True when the wheel should scroll something under the pointer (a page's settings, the app picker) instead of turning the page.</summary>
        bool ScrollsHere(DependencyObject? d, int delta)
        {
            while (d is not null && d != this)
            {
                // Nested lists (the AI page's model list inside the page's own scrolling): any that can still scroll that way.
                if (d is ScrollViewer sv && sv.ScrollableHeight > 0.5 && (delta > 0 ? sv.VerticalOffset > 0.5 : sv.VerticalOffset < sv.ScrollableHeight - 0.5))
                    return true;
                d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        // ───────── the apps page: "Choose your apps" ─────────

        List<PickerItem>? _appItems;
        HashSet<string>? _appsTicked, _appsBefore;
        bool _appsFirstRun;

        /// <summary>The picker's apps and ticks, kept while pages come and go (made the first time the page shows).</summary>
        internal (List<PickerItem> items, HashSet<string> ticked)? Apps()
        {
            if (_appItems is null)
            {
                try
                {
                    var (kind, _) = _host.Vm.ArctolitePickerPending();
                    // First run (never answered): every app, all ticked, saved after setup. Otherwise what's shown today.
                    _appsFirstRun = kind == PickerKind.Full;
                    var keys = ArctoliteApps.All.Select(a => a.Key).ToList();
                    _appItems = ArctoliteAppChoice.Items(_host, _appsFirstRun ? PickerKind.Full : PickerKind.None, keys);
                    _appsTicked = new HashSet<string>(_appItems.Where(i => i.Ticked).Select(i => i.App.Key), StringComparer.OrdinalIgnoreCase);
                    _appsBefore = new HashSet<string>(_appsTicked, StringComparer.OrdinalIgnoreCase);
                }
                catch (Exception ex) { Log.Warn("Intro apps: " + ex.Message); _appItems = new(); _appsTicked = new(); _appsBefore = new(); }
            }
            return _appItems.Count == 0 ? null : (_appItems, _appsTicked!);
        }

        internal IntroAppsChoice? AppsAnswer() => _appItems is null || _appsTicked is null || _appsBefore is null ? null
            : IntroCoverage.AppsAnswer(_seen.Contains(IntroTopic.Apps), _appsFirstRun, _appItems.Select(i => i.App.Key).ToList(), _appsBefore, _appsTicked);

        /// <summary>Left/Right turn the page; Up/Down, Page Up/Down, Home/End scroll the page's content (never turn it).</summary>
        void OnKey(object sender, KeyEventArgs e)
        {
            // A text box or a slider has its own use for the arrow keys.
            if (Keyboard.FocusedElement is TextBox or PasswordBox or GlassSlider || _topics.Visibility == Visibility.Visible) return;
            var key = e.Key switch
            {
                Key.Left => IntroKey.Left, Key.Right => IntroKey.Right, Key.Up => IntroKey.Up, Key.Down => IntroKey.Down,
                Key.PageUp => IntroKey.PageUp, Key.PageDown => IntroKey.PageDown, Key.Home => IntroKey.Home, Key.End => IntroKey.End,
                _ => IntroKey.Other,
            };
            if (IntroPaging.KeyTurn(key) is int dir and not 0) { Go(_pager.Index + dir); e.Handled = true; return; }
            double lines = IntroPaging.KeyScroll(key);
            if (lines == 0 || _current is null) return;
            // Focus in a nested list (the AI page's models): that list scrolls itself.
            if (Keyboard.FocusedElement is DependencyObject f && NestedScroller(f)) return;
            _current.ScrollLines(lines);
            e.Handled = true;
        }

        /// <summary>Whether <paramref name="d"/> sits in a scrolling list inside the page's own scrolling (it handles its own keys).</summary>
        bool NestedScroller(DependencyObject? d)
        {
            int scrollers = 0;
            while (d is not null && d != this)
            {
                if (d is ScrollViewer sv && sv.ScrollableHeight > 0.5) scrollers++;
                d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return scrollers > 1;
        }

        // ───────── the topic list ─────────

        void BuildTopics()
        {
            var panel = new GlassPanel
            {
                CornerRadius = new CornerRadius(22), Background = Theme.GlassStrong, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1),
                Padding = new Thickness(22), Margin = new Thickness(0, 60, 0, 70), MaxWidth = 900, VerticalAlignment = VerticalAlignment.Top,
            };
            var sp = new StackPanel();
            sp.Children.Add(Ui.Text("Jump to a topic", 22, Theme.Text, FontWeights.SemiBold));
            var sub = Ui.Text("Pick what you want to know about. You can always go page by page with Next.", 14, Theme.SubText, wrap: true);
            sub.Margin = new Thickness(0, 4, 0, 14);
            sp.Children.Add(sub);
            sp.Children.Add(TopicGrid(_pages, i => Go(i), 3));
            panel.Child = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
            var dim = new Border { Background = Brushes.Transparent };
            dim.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == dim) { e.Handled = true; ShowTopics(false); } };
            _topics.Children.Add(dim);
            _topics.Children.Add(panel);
        }

        /// <summary>Big tiles, one per topic: its number, icon and name.</summary>
        internal static FrameworkElement TopicGrid(IReadOnlyList<IntroPageText> pages, Action<int> pick, int columns, int firstNumber = 1)
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = columns };
            for (int i = 0; i < pages.Count; i++)
            {
                int idx = i;
                var row = new DockPanel();
                var badge = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Background = TopicColor(pages[i].Topic), Margin = new Thickness(0, 0, 12, 0) };
                badge.Child = Ui.Icon(TopicGlyph(pages[i].Topic), 18, Brushes.White);
                DockPanel.SetDock(badge, Dock.Left);
                row.Children.Add(badge);
                var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                t.Children.Add(Ui.Text($"{i + firstNumber}", 12, Theme.SubText, FontWeights.SemiBold));
                t.Children.Add(Ui.Text(pages[i].Short, 15.5, Theme.Text, FontWeights.SemiBold));
                row.Children.Add(t);
                var b = new GlassButton(null) { Margin = new Thickness(0, 0, 10, 10), MinHeight = 64, Padding = new Thickness(12, 8, 12, 8), Child = row };
                b.Click += () => pick(idx);
                AutomationProperties.SetName(b, $"Go to page {i + firstNumber}: {pages[i].Short}");
                grid.Children.Add(b);
            }
            return grid;
        }

        void ShowTopics(bool on)
        {
            if (on == (_topics.Visibility == Visibility.Visible)) return;
            if (on)
            {
                _topics.Opacity = 0;
                _topics.Visibility = Visibility.Visible;
                Anim.Fade(_topics, 1, 160);
                Dispatcher.BeginInvoke(() => _topics.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)), System.Windows.Threading.DispatcherPriority.Input);
            }
            else Anim.Fade(_topics, 0, 120, () => _topics.Visibility = Visibility.Collapsed);
            _topicsBtn.SetAccent(on);
        }

        // ───────── a finger swipe ─────────

        void SetupSwipe()
        {
            int id = -1;
            Point start = default;
            bool sliding = false, swallowUp = false;
            var samples = new List<(double t, double x)>();
            AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, e) =>
            {
                if (!swallowUp || e.StylusDevice is null) return;
                swallowUp = false;
                e.Handled = true;
            }), true);
            // Up and down outside any scrolling list (on the picture): the finger scrolls the page's words instead.
            bool scrolling = false, inScroller = false;
            double lastY = 0;
            PreviewTouchDown += (_, e) =>
            {
                swallowUp = false;
                if (id >= 0 && sliding || _topics.Visibility == Visibility.Visible || _current is null) return;
                id = e.TouchDevice.Id;
                start = e.GetTouchPoint(this).Position;
                sliding = scrolling = false;
                inScroller = InScroller(e.OriginalSource as DependencyObject);
                samples.Clear();
            };
            PreviewTouchMove += (_, e) =>
            {
                if (e.TouchDevice.Id != id || _current is not { } page) return;
                var p = e.GetTouchPoint(this).Position;
                double dx = p.X - start.X, dy = p.Y - start.Y;
                if (scrolling) { page.ScrollBy(lastY - p.Y); lastY = p.Y; e.Handled = true; return; }
                if (!sliding)
                {
                    switch (IntroPaging.Axis(dx, dy))
                    {
                        case IntroAxis.Undecided: return;
                        case IntroAxis.Vertical:
                            // Up and down never turn the page: a list under the finger pans itself; elsewhere the page's words scroll.
                            if (inScroller) { id = -1; return; }
                            scrolling = true;
                            lastY = p.Y;
                            return;
                    }
                    sliding = true;
                    swallowUp = true;
                    // The button the swipe started on lets go: lifting the finger mustn't press it.
                    if (Mouse.Captured is DependencyObject c && IsAncestorOf(c)) Mouse.Capture(null);
                    CaptureTouch(e.TouchDevice);
                    page.Slide.BeginAnimation(TranslateTransform.XProperty, null);
                }
                samples.Add((_clock.Elapsed.TotalMilliseconds, dx));
                if (samples.Count > 8) samples.RemoveAt(0);
                page.Slide.X = _pager.Follow(dx);
                e.Handled = true;
            };
            void End(TouchEventArgs? e)
            {
                if (id < 0) return;
                id = -1;
                scrolling = false;
                if (e is not null) ReleaseTouchCapture(e.TouchDevice);
                if (!sliding) return;
                sliding = false;
                Release(samples);
            }
            PreviewTouchUp += (_, e) => { if (e.TouchDevice.Id == id) End(e); };
            LostTouchCapture += (_, e) => { if (e.TouchDevice.Id == id) End(null); };

            // ── a mouse or pen dragged sideways (a pen's strokes arrive as mouse events; a finger's are handled above) ──
            bool mDown = false, mSliding = false;
            Point mStart = default;
            var mSamples = new List<(double t, double x)>();
            AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, e) =>
            {
                mDown = mSliding = false;
                if (Ui.FromTouch(e) || _topics.Visibility == Visibility.Visible || _current is null) return;
                if (!DragCanStart(e.OriginalSource as DependencyObject)) return;
                mDown = true;
                mStart = e.GetPosition(this);
                mSamples.Clear();
            }), true);
            PreviewMouseMove += (_, e) =>
            {
                if (!mDown || _current is not { } page || Ui.FromTouch(e)) return;
                if (e.LeftButton != MouseButtonState.Pressed) { MouseEnd(); return; }
                var p = e.GetPosition(this);
                double dx = p.X - mStart.X, dy = p.Y - mStart.Y;
                if (!mSliding)
                {
                    switch (IntroPaging.Axis(dx, dy))
                    {
                        case IntroAxis.Undecided: return;
                        case IntroAxis.Vertical: mDown = false; return; // up and down: never a page turn
                    }
                    mSliding = true;
                    // Taking the mouse makes the button the drag started on let go: releasing won't press it.
                    CaptureMouse();
                    page.Slide.BeginAnimation(TranslateTransform.XProperty, null);
                }
                mSamples.Add((_clock.Elapsed.TotalMilliseconds, dx));
                if (mSamples.Count > 8) mSamples.RemoveAt(0);
                page.Slide.X = _pager.Follow(dx);
                e.Handled = true;
            };
            AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, e) =>
            {
                if (Ui.FromTouch(e)) return;
                if (mSliding) e.Handled = true;
                MouseEnd();
            }), true);
            LostMouseCapture += (_, _) => { if (mSliding && Mouse.Captured != this) MouseEnd(); };
            void MouseEnd()
            {
                bool was = mSliding;
                mDown = mSliding = false;
                if (!was) return;
                if (IsMouseCaptured) ReleaseMouseCapture();
                Release(mSamples);
            }
        }

        /// <summary>A sideways drag let go: the page turns if it went far or fast enough, otherwise it springs back.</summary>
        void Release(List<(double t, double x)> samples)
        {
            double dx = samples.Count > 0 ? samples[^1].x : 0, v = 0;
            if (samples.Count >= 2)
            {
                var a = samples[0]; var b = samples[^1];
                if (b.t - a.t > 1) v = (b.x - a.x) / (b.t - a.t);
            }
            int dir = _pager.SwipeResult(dx, v, Math.Max(1, _stage.ActualWidth));
            if (dir != 0) Go(_pager.Index + dir);
            else SpringBack();
        }

        /// <summary>Whether a press inside a scrolling list (it pans itself up and down with a finger).</summary>
        bool InScroller(DependencyObject? d)
        {
            while (d is not null && d != this)
            {
                if (d is ScrollViewer sv && sv.ScrollableHeight > 0.5) return true;
                d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        /// <summary>A mouse or pen drag may turn the page unless it starts on something dragged sideways itself (a slider, text, a colour area, a scroll bar).</summary>
        bool DragCanStart(DependencyObject? d)
        {
            while (d is not null && d != this)
            {
                if (d is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox or System.Windows.Controls.Primitives.RangeBase
                    or System.Windows.Controls.Primitives.Thumb or GlassSlider or ColorPicker or GlassTextBox)
                    return false;
                d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return true;
        }

        // ───────── a touchpad's two-finger swipe (WM_MOUSEHWHEEL, which WPF ignores) ─────────

        void Hook()
        {
            if (_hooked is not null || PresentationSource.FromVisual(this) is not HwndSource hs) return;
            _hooked = hs;
            hs.AddHook(WndProc);
        }

        void Unhook()
        {
            _hooked?.RemoveHook(WndProc);
            _hooked = null;
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_MOUSEHWHEEL) return IntPtr.Zero;
            try { if (Touchpad(WheelScroll.DeltaFromWParam(wParam.ToInt64()))) handled = true; }
            catch (Exception ex) { Log.Info("Intro sideways scroll: " + ex.Message); }
            return IntPtr.Zero;
        }

        /// <summary>A sideways touchpad swipe or wheel tilt: scrolling right (fingers moving left) is the next page.</summary>
        internal bool Touchpad(int delta)
        {
            if (!IsVisible || _topics.Visibility == Visibility.Visible) return false;
            // Only while the tour is the sheet on top (a sheet over it keeps its own sideways scrolling).
            if (Parent is not Border card || card.Parent is not Panel host || host.Children.Count == 0 || host.Children[^1] != card) return false;
            Turn(_wheel.Add(delta, _clock.Elapsed.TotalMilliseconds));
            return true;
        }
    }

    static Brush TopicColor(IntroTopic t) => new SolidColorBrush(t switch
    {
        IntroTopic.Welcome => Color.FromRgb(0x4F, 0x8D, 0xFF),
        IntroTopic.Home => Color.FromRgb(0x34, 0xC7, 0x59),
        IntroTopic.Widgets => Color.FromRgb(0xFF, 0x95, 0x00),
        IntroTopic.Edges => Color.FromRgb(0x5E, 0x5C, 0xE6),
        IntroTopic.Assist => Color.FromRgb(0xAF, 0x52, 0xDE),
        IntroTopic.Center => Color.FromRgb(0x00, 0xA7, 0xC4),
        IntroTopic.Looks => Color.FromRgb(0xFF, 0x2D, 0x55),
        IntroTopic.AI => Color.FromRgb(0x7D, 0x5B, 0xF0),
        IntroTopic.DefaultApps => Color.FromRgb(0x0A, 0x84, 0xFF),
        IntroTopic.Apps => Color.FromRgb(0x30, 0xB0, 0x60),
        _ => Color.FromRgb(0x8E, 0x8E, 0x93),
    });

    static string TopicGlyph(IntroTopic t) => t switch
    {
        IntroTopic.Welcome => Glyph.Star,
        IntroTopic.Home => Glyph.Home,
        IntroTopic.Widgets => Glyph.Layout,
        IntroTopic.Edges => Glyph.Touch,
        IntroTopic.Assist => Glyph.Smart,
        IntroTopic.Center => Glyph.Center,
        IntroTopic.Looks => Glyph.Personalize,
        IntroTopic.AI => Glyph.Smart,
        IntroTopic.DefaultApps => Glyph.Check,
        IntroTopic.Apps => Glyph.Apps,
        _ => Glyph.Check,
    };

    // ───────────────────────────── one page ─────────────────────────────

    sealed class Page
    {
        public readonly Grid Root = new();
        public readonly TranslateTransform Slide = new();
        readonly FrameworkElement _art;
        readonly StackPanel _text = new() { VerticalAlignment = VerticalAlignment.Center };
        // The words and the page's settings scroll when they don't fit.
        readonly ScrollViewer _side = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Focusable = false };
        // The apps page shows the picker where the picture would be, and gives it more room.
        readonly bool _wideArt;
        readonly List<(IAnimatable target, DependencyProperty dp)> _loops = new();
        readonly List<Action> _starts = new();
        bool _wide = true, _arranged;

        public Page(IntroPageText p, int index, int count, bool firstRun, TourView tour)
        {
            Root.RenderTransform = Slide;
            Root.Background = Brushes.Transparent;
            if (p.Topic == IntroTopic.Apps && tour.Apps() is { } apps)
            {
                _art = AppPickerSheet.Inline(apps.items, apps.ticked);
                _art.Margin = new Thickness(4, 8, 12, 8);
                AutomationProperties.SetName(_art, "Choose your apps");
                _wideArt = true;
            }
            else if (IntroPreview.For(p.Topic, tour.Host) is { } live)
            {
                // A page with settings: a live picture of them that changes (animated) as they're changed.
                _art = live;
                AutomationProperties.SetName(_art, p.Title + " (live preview of your choices)");
            }
            else
            {
                var canvas = Draw(p.Topic);
                _art = new Viewbox { Stretch = Stretch.Uniform, Child = canvas, Margin = new Thickness(12), MaxWidth = 760, MaxHeight = 520 };
                AutomationProperties.SetName(_art, p.Title + " (illustration)");
            }

            var step = Ui.Text($"{index + 1} of {count}  ·  {p.Short}", 14, Theme.AccentInk, FontWeights.SemiBold);
            _text.Children.Add(step);
            var title = Ui.Text(p.Title, 36, Theme.Text, FontWeights.SemiBold, wrap: true);
            title.FontFamily = Theme.DisplayFont;
            title.Margin = new Thickness(0, 6, 0, 10);
            _text.Children.Add(title);
            var body = Ui.Text(p.Body, 18, Theme.SubText, wrap: true);
            body.LineHeight = Theme.Fs(18) * 1.4;
            _text.Children.Add(body);
            _text.MaxWidth = 560;

            // Page extras: the topic list on the welcome page; the page's own settings; on the last page, what's next.
            switch (p.Topic)
            {
                case IntroTopic.Welcome:
                    // Light, Dark or OLED black first: the rest of the intro (and every app) is shown in it.
                    try { _text.Children.Add(IntroSettings.WelcomeLook(tour.Host)); }
                    catch (Exception ex) { Log.Warn("Intro welcome look: " + ex.Message); }
                    var g = TourView.TopicGrid(tour.Pages.Skip(1).ToList(), i => tour.JumpTo(tour.Pages[i + 1].Topic), 2, firstNumber: 2);
                    g.Margin = new Thickness(0, 20, 0, 0);
                    _text.Children.Add(g);
                    break;
                case IntroTopic.Apps:
                    // The last page: it also says what comes next (no separate "All set" page after it).
                    var tip = Ui.Text(firstRun ? "Saved when you finish setting up. Change it any time in Settings › Application management." : "Saved when you close the intro.", 13, Theme.SubText, wrap: true);
                    tip.Margin = new Thickness(0, 12, 0, 0);
                    _text.Children.Add(tip);
                    var next = Ui.Text(firstRun ? "Tap Set up for the last few choices: install, start with Windows, the taskbar and which Windows apps go on Home. You can see this tour again any time from Settings › General."
                        : "Everything else you changed here is already saved. You can see this tour again any time from Settings › General.", 14, Theme.SubText, wrap: true);
                    next.Margin = new Thickness(0, 12, 0, 0);
                    _text.Children.Add(next);
                    break;
                case IntroTopic.Done:
                    var note = Ui.Text(firstRun ? "Tap Set up for the last few choices: install, start with Windows, the taskbar and what goes on Home." : "Everything you changed here is already saved.", 14, Theme.SubText, wrap: true);
                    note.Margin = new Thickness(0, 12, 0, 0);
                    _text.Children.Add(note);
                    break;
                default:
                    if (IntroSettings.For(p.Topic, tour.Host) is { } settings)
                        _text.Children.Add(settings);
                    break;
            }
            _side.Content = _text;
            Root.Children.Add(_art);
            Root.Children.Add(_side);
        }

        /// <summary>Scrolls the page's words and settings by <paramref name="dy"/> px (+ = down). Never turns the page.</summary>
        public void ScrollBy(double dy)
        {
            if (!double.IsFinite(dy) || dy == 0) return;
            _side.ScrollToVerticalOffset(Math.Clamp(_side.VerticalOffset + dy, 0, _side.ScrollableHeight));
        }

        /// <summary>Up/Down (a line), Page Up/Down (several), Home/End (to the top or bottom).</summary>
        public void ScrollLines(double lines)
        {
            if (double.IsPositiveInfinity(lines)) _side.ScrollToBottom();
            else if (double.IsNegativeInfinity(lines)) _side.ScrollToTop();
            else ScrollBy(lines * 48);
        }

        /// <summary>Side by side on a wide screen; the picture above the words on a narrow or upright one.</summary>
        public void Arrange(double w, double h)
        {
            bool wide = w <= 0 || w >= 860 && w > h * 1.15;
            if (_arranged && wide == _wide) return;
            _arranged = true;
            _wide = wide;
            Root.ColumnDefinitions.Clear();
            Root.RowDefinitions.Clear();
            if (wide)
            {
                Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_wideArt ? 1.8 : 1.15, GridUnitType.Star) });
                Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetRow(_art, 0); Grid.SetColumn(_art, 0);
                Grid.SetRow(_side, 0); Grid.SetColumn(_side, 1);
                _text.Margin = new Thickness(24, 8, 24, 8);
                _text.HorizontalAlignment = HorizontalAlignment.Left;
            }
            else
            {
                // Upright: the picture shrinks to make room for the words and settings (which scroll); the app picker gets the most room.
                Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_wideArt ? 2.2 : 0.8, GridUnitType.Star) });
                Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                Grid.SetRow(_art, 0); Grid.SetColumn(_art, 0);
                Grid.SetRow(_side, 1); Grid.SetColumn(_side, 0);
                _text.Margin = new Thickness(16, 8, 16, 8);
                _text.HorizontalAlignment = HorizontalAlignment.Center;
            }
        }

        public void Start() { if (Anim.Enabled && !Anim.Reduced && !Anim.LowPower) foreach (var s in _starts) s(); }

        public void Stop()
        {
            foreach (var (t, dp) in _loops) t.BeginAnimation(dp, null);
            _loops.Clear();
        }

        // ───────── drawing kit (a 480 × 320 canvas) ─────────

        const double W = 480, H = 320;

        static readonly Color Ink = Color.FromRgb(0xF4, 0xF6, 0xFA);
        static SolidColorBrush B(byte r, byte g, byte b, byte a = 0xFF) => new(Color.FromArgb(a, r, g, b));
        static readonly Brush ScreenFill = new LinearGradientBrush(Color.FromRgb(0x23, 0x2B, 0x45), Color.FromRgb(0x3A, 0x2A, 0x55), 35);
        static readonly Brush Glassy = B(0xFF, 0xFF, 0xFF, 0x2A);
        static readonly Brush Rim = B(0xFF, 0xFF, 0xFF, 0x55);
        static readonly Color[] TileColors =
        {
            Color.FromRgb(0x4F, 0x8D, 0xFF), Color.FromRgb(0x34, 0xC7, 0x59), Color.FromRgb(0xFF, 0x95, 0x00), Color.FromRgb(0xFF, 0x2D, 0x55),
            Color.FromRgb(0xAF, 0x52, 0xDE), Color.FromRgb(0x00, 0xC7, 0xBE), Color.FromRgb(0xFF, 0xCC, 0x00), Color.FromRgb(0x5E, 0x5C, 0xE6),
        };

        static T At<T>(T e, double x, double y) where T : UIElement { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); return e; }

        static Rectangle Box(double w, double h, double r, Brush fill, Brush? stroke = null) =>
            new() { Width = w, Height = h, RadiusX = r, RadiusY = r, Fill = fill, Stroke = stroke, StrokeThickness = stroke is null ? 0 : 1.2 };

        static Ellipse Dot(double d, Brush fill, Brush? stroke = null) => new() { Width = d, Height = d, Fill = fill, Stroke = stroke, StrokeThickness = stroke is null ? 0 : 2 };

        static TextBlock Icon(string glyph, double size, Brush? fg = null) => new()
        {
            Text = glyph, FontFamily = Theme.IconFont, FontSize = size, Foreground = fg ?? Brushes.White, Width = size * 1.4, TextAlignment = TextAlignment.Center,
        };

        static TextBlock Label(string text, double size, Brush? fg = null, FontWeight? weight = null) => new()
        {
            Text = text, FontFamily = Theme.UiFont, FontSize = size, Foreground = fg ?? new SolidColorBrush(Ink), FontWeight = weight ?? FontWeights.SemiBold,
        };

        /// <summary>An app tile: a coloured rounded square with a soft top shine.</summary>
        static Grid Tile(double s, Color c, string? glyph = null)
        {
            var g = new Grid { Width = s, Height = s };
            g.Children.Add(Box(s, s, s * 0.26, new LinearGradientBrush(Lighten(c, 0.18), c, 90)));
            if (glyph is not null) g.Children.Add(new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = s * 0.42, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            return g;
        }

        static Color Lighten(Color c, double f) => Color.FromRgb((byte)(c.R + (255 - c.R) * f), (byte)(c.G + (255 - c.G) * f), (byte)(c.B + (255 - c.B) * f));

        /// <summary>A screen: a rounded dark panel with a gradient "wallpaper".</summary>
        static Canvas Screen(Canvas c, double x, double y, double w, double h)
        {
            c.Children.Add(At(Box(w + 12, h + 12, 24, B(0x0B, 0x0E, 0x16, 0xE6), Rim), x - 6, y - 6));
            var inner = new Canvas { Width = w, Height = h, ClipToBounds = true, Clip = new RectangleGeometry(new Rect(0, 0, w, h), 18, 18) };
            inner.Children.Add(Box(w, h, 18, ScreenFill));
            c.Children.Add(At(inner, x, y));
            return inner;
        }

        /// <summary>A fingertip: a soft white circle with a ring.</summary>
        static Grid Finger(double d = 38)
        {
            var g = new Grid { Width = d, Height = d, IsHitTestVisible = false };
            g.Children.Add(Dot(d, B(0xFF, 0xFF, 0xFF, 0x66), B(0xFF, 0xFF, 0xFF, 0xD0)));
            g.Children.Add(new Ellipse { Width = d * 0.45, Height = d * 0.45, Fill = B(0xFF, 0xFF, 0xFF, 0xE6) });
            return g;
        }

        // ───────── gentle motion (loops forever while the page shows; off with reduced motion) ─────────

        /// <summary>
        /// The endless loops run at 30 fps (like the live previews'), not WPF's default 60: gentle motion doesn't need
        /// more, and it leaves the UI thread room for the accent clock and input during setup.
        /// </summary>
        const int LoopFps = 30;

        /// <summary>Moves a value back and forth.</summary>
        void Swing(IAnimatable t, DependencyProperty dp, double from, double to, double ms, double delayMs = 0)
        {
            _starts.Add(() =>
            {
                var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Anim.EaseInOut, BeginTime = TimeSpan.FromMilliseconds(delayMs) };
                Timeline.SetDesiredFrameRate(a, LoopFps);
                t.BeginAnimation(dp, a);
                _loops.Add((t, dp));
            });
        }

        /// <summary>A cycle through key values: (time ms, value) pairs over <paramref name="cycleMs"/>, again and again.</summary>
        void Keys(IAnimatable t, DependencyProperty dp, double cycleMs, params (double ms, double v)[] keys)
        {
            _starts.Add(() =>
            {
                var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(cycleMs), RepeatBehavior = RepeatBehavior.Forever };
                foreach (var (ms, v) in keys)
                    a.KeyFrames.Add(new EasingDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), Anim.EaseInOut));
                Timeline.SetDesiredFrameRate(a, LoopFps);
                t.BeginAnimation(dp, a);
                _loops.Add((t, dp));
            });
        }

        void Spin(RotateTransform r, double ms)
        {
            _starts.Add(() =>
            {
                var a = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(ms)) { RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(a, LoopFps);
                r.BeginAnimation(RotateTransform.AngleProperty, a);
                _loops.Add((r, RotateTransform.AngleProperty));
            });
        }

        static TranslateTransform Move(UIElement e) { var t = new TranslateTransform(); e.RenderTransform = t; return t; }

        static ScaleTransform Grow(FrameworkElement e)
        {
            var s = new ScaleTransform(1, 1);
            e.RenderTransformOrigin = new Point(0.5, 0.5);
            e.RenderTransform = s;
            return s;
        }

        // ───────── the pictures ─────────

        Canvas Draw(IntroTopic t)
        {
            var c = new Canvas { Width = W, Height = H, ClipToBounds = false };
            switch (t)
            {
                case IntroTopic.Welcome: DrawWelcome(c); break;
                case IntroTopic.Home: DrawHome(c); break;
                case IntroTopic.Widgets: DrawWidgets(c); break;
                case IntroTopic.Edges: DrawEdges(c); break;
                case IntroTopic.Assist: DrawAssist(c); break;
                case IntroTopic.Center: DrawCenter(c); break;
                case IntroTopic.Looks: DrawLooks(c); break;
                case IntroTopic.AI: DrawAI(c); break;
                case IntroTopic.Apps: DrawApps(c); break;
                case IntroTopic.DefaultApps: DrawDefaultApps(c); break;
                default: DrawDone(c); break;
            }
            return c;
        }

        void DrawWelcome(Canvas c)
        {
            // Little app tiles floating around the app's own icon.
            var spots = new (double x, double y, double s)[] { (70, 60, 50), (380, 50, 44), (40, 200, 40), (400, 200, 54), (150, 250, 36), (300, 255, 40), (120, 130, 30), (350, 130, 28) };
            for (int i = 0; i < spots.Length; i++)
            {
                var (x, y, s) = spots[i];
                var tile = Tile(s, TileColors[i % TileColors.Length]);
                tile.Opacity = 0.9;
                c.Children.Add(At(tile, x, y));
                Swing(Move(tile), TranslateTransform.YProperty, -6, 6, 1800 + i * 230, i * 150);
            }
            var glow = Dot(220, new RadialGradientBrush(Color.FromArgb(0x70, 0x4F, 0x8D, 0xFF), Color.FromArgb(0, 0x4F, 0x8D, 0xFF)));
            c.Children.Add(At(glow, W / 2 - 110, H / 2 - 110));
            Swing(Grow(glow), ScaleTransform.ScaleXProperty, 0.92, 1.08, 2200);
            if (glow.RenderTransform is ScaleTransform gs) Swing(gs, ScaleTransform.ScaleYProperty, 0.92, 1.08, 2200);
            FrameworkElement logo;
            ImageSource? img = null;
            try { img = AppIcons.Launcher(256); } catch { }
            if (img is not null) logo = new Image { Source = img, Width = 128, Height = 128 };
            else logo = Tile(128, Color.FromRgb(0x4F, 0x8D, 0xFF), Glyph.Home);
            c.Children.Add(At(logo, W / 2 - 64, H / 2 - 64));
            var s2 = Grow(logo);
            Swing(s2, ScaleTransform.ScaleXProperty, 0.97, 1.03, 2200);
            Swing(s2, ScaleTransform.ScaleYProperty, 0.97, 1.03, 2200);
        }

        void DrawHome(Canvas c)
        {
            var s = Screen(c, 60, 24, 360, 260);
            // Search bar.
            var search = new Grid { Width = 170, Height = 26 };
            search.Children.Add(Box(170, 26, 13, Glassy, Rim));
            var st = Icon(Glyph.Search, 12);
            st.HorizontalAlignment = HorizontalAlignment.Left; st.VerticalAlignment = VerticalAlignment.Center; st.Margin = new Thickness(6, 0, 0, 0);
            search.Children.Add(st);
            var sl = Label("Search", 11, B(0xFF, 0xFF, 0xFF, 0xA0), FontWeights.Normal);
            sl.VerticalAlignment = VerticalAlignment.Center; sl.Margin = new Thickness(30, 0, 0, 0);
            search.Children.Add(sl);
            s.Children.Add(At(search, 95, 14));
            // Two pages of apps side by side; the strip swings as if swiped.
            var strip = new Canvas { Width = 720, Height = 200 };
            for (int pg = 0; pg < 2; pg++)
                for (int r = 0; r < 3; r++)
                    for (int col = 0; col < 5; col++)
                    {
                        int n = pg * 15 + r * 5 + col;
                        double x = pg * 360 + 34 + col * 62, y = 8 + r * 60;
                        if (pg == 0 && r == 1 && col == 3)
                        {
                            // A folder: a glass tile with four tiny apps.
                            var f = new Grid { Width = 44, Height = 44 };
                            f.Children.Add(Box(44, 44, 12, Glassy, Rim));
                            var mini = new Canvas();
                            for (int k = 0; k < 4; k++) mini.Children.Add(At(Box(14, 14, 4, new SolidColorBrush(TileColors[(k + 3) % 8])), 6 + k % 2 * 18, 6 + k / 2 * 18));
                            f.Children.Add(mini);
                            strip.Children.Add(At(f, x, y));
                            var fl = Label("Folder", 9, null, FontWeights.Normal);
                            strip.Children.Add(At(fl, x + 6, y + 46));
                            continue;
                        }
                        strip.Children.Add(At(Tile(44, TileColors[n % 8]), x, y));
                    }
            s.Children.Add(At(strip, 0, 52));
            var stripMove = Move(strip);
            Keys(stripMove, TranslateTransform.XProperty, 5200, (0, 0), (1400, 0), (2200, -360), (3600, -360), (4400, 0), (5200, 0));
            // Page dots.
            s.Children.Add(At(Box(16, 6, 3, Brushes.White), 164, 240));
            s.Children.Add(At(Dot(6, B(0xFF, 0xFF, 0xFF, 0x70)), 186, 240));
            // A finger swiping left, then back.
            var finger = Finger();
            c.Children.Add(At(finger, 330, 160));
            var fm = Move(finger);
            Keys(fm, TranslateTransform.XProperty, 5200, (0, 0), (1400, 0), (2200, -200), (2300, -200), (3500, -200), (3600, -200), (4400, 0), (5200, 0));
            Keys(finger, UIElement.OpacityProperty, 5200, (0, 0), (1200, 1), (2200, 1), (2500, 0), (3500, 0), (3700, 1), (4400, 1), (4700, 0), (5200, 0));
        }

        void DrawWidgets(Canvas c)
        {
            var s = Screen(c, 40, 24, 400, 260);
            // Calendar (left, big).
            var cal = new Grid { Width = 130, Height = 130 };
            cal.Children.Add(Box(130, 130, 18, B(0x1C, 0x20, 0x2A, 0xC8), Rim));
            var calText = new StackPanel { Margin = new Thickness(12) };
            calText.Children.Add(Label("TUESDAY", 10, B(0xFF, 0x8E, 0x8E, 0x93)));
            calText.Children.Add(Label("12", 44, null, FontWeights.Light));
            calText.Children.Add(Label("No events today", 10, B(0xFF, 0xFF, 0xFF, 0xA0), FontWeights.Normal));
            cal.Children.Add(calText);
            s.Children.Add(At(cal, 16, 18));
            // Weather.
            var wx = new Grid { Width = 130, Height = 70 };
            wx.Children.Add(Box(130, 70, 18, new LinearGradientBrush(Color.FromRgb(0x3E, 0x8E, 0xF0), Color.FromRgb(0x2A, 0x5C, 0xC8), 90)));
            var sun = Dot(26, B(0xFF, 0xCC, 0x00));
            wx.Children.Add(new Canvas { Children = { At(sun, 92, 10) } });
            var wt = new StackPanel { Margin = new Thickness(12, 8, 0, 0) };
            wt.Children.Add(Label("Oslo", 10));
            wt.Children.Add(Label("21°", 26, null, FontWeights.Light));
            wx.Children.Add(wt);
            s.Children.Add(At(wx, 16, 160));
            // App tiles in the middle.
            for (int r = 0; r < 3; r++)
                for (int col = 0; col < 2; col++)
                    s.Children.Add(At(Tile(40, TileColors[(r * 2 + col) % 8]), 172 + col * 54, 24 + r * 56));
            // The dark sticky note (right), held by a finger.
            var note = new Grid { Width = 120, Height = 120 };
            note.Children.Add(Box(120, 120, 18, new LinearGradientBrush(Color.FromArgb(0xE0, 0x24, 0x2A, 0x36), Color.FromArgb(0xE0, 0x14, 0x18, 0x22), 45), Rim));
            var lines = new StackPanel { Margin = new Thickness(12) };
            lines.Children.Add(Label("Groceries", 12));
            foreach (var w in new[] { 70.0, 84, 56 }) lines.Children.Add(new Rectangle { Width = w, Height = 5, RadiusX = 2.5, RadiusY = 2.5, Fill = B(0xFF, 0xFF, 0xFF, 0x70), Margin = new Thickness(0, 9, 0, 0), HorizontalAlignment = HorizontalAlignment.Left });
            note.Children.Add(lines);
            s.Children.Add(At(note, 268, 22));
            var noteGrow = Grow(note);
            Keys(noteGrow, ScaleTransform.ScaleXProperty, 4400, (0, 1), (600, 1), (1200, 1.06), (3400, 1.06), (3900, 1), (4400, 1));
            Keys(noteGrow, ScaleTransform.ScaleYProperty, 4400, (0, 1), (600, 1), (1200, 1.06), (3400, 1.06), (3900, 1), (4400, 1));
            // Hold: a ring spreading out from the finger.
            var ring = Dot(40, Brushes.Transparent, B(0xFF, 0xFF, 0xFF, 0xD0));
            s.Children.Add(At(ring, 308, 62));
            var rg = Grow(ring);
            Keys(rg, ScaleTransform.ScaleXProperty, 4400, (0, 0.6), (300, 0.6), (1100, 2.2), (4400, 2.2));
            Keys(rg, ScaleTransform.ScaleYProperty, 4400, (0, 0.6), (300, 0.6), (1100, 2.2), (4400, 2.2));
            Keys(ring, UIElement.OpacityProperty, 4400, (0, 0), (300, 0.9), (1100, 0), (4400, 0));
            var finger = Finger(34);
            s.Children.Add(At(finger, 311, 65));
            Keys(finger, UIElement.OpacityProperty, 4400, (0, 0), (200, 1), (1300, 1), (1600, 0), (4400, 0));
            // The customize sheet rising from the bottom: size choices and colours.
            var sheet = new Canvas { Width = 220, Height = 96 };
            sheet.Children.Add(Box(220, 96, 18, B(0x2A, 0x30, 0x40, 0xF2), Rim));
            sheet.Children.Add(At(Label("Customize", 11), 14, 10));
            for (int i = 0; i < 3; i++)
            {
                var (w, h) = i switch { 0 => (16.0, 16.0), 1 => (32.0, 16.0), _ => (32.0, 32.0) };
                sheet.Children.Add(At(Box(56, 40, 10, i == 1 ? Theme.AccentBrush : Glassy), 14 + i * 66, 30));
                sheet.Children.Add(At(Box(w, h, 4, B(0xFF, 0xFF, 0xFF, 0xC0)), 14 + i * 66 + 28 - w / 2, 50 - h / 2));
            }
            for (int i = 0; i < 6; i++) sheet.Children.Add(At(Dot(10, new SolidColorBrush(i == 0 ? Color.FromRgb(0x1A, 0x1F, 0x2B) : TileColors[i])), 16 + i * 18, 78));
            s.Children.Add(At(sheet, 170, 260));
            var sm = Move(sheet);
            Keys(sm, TranslateTransform.YProperty, 4400, (0, 0), (1200, 0), (1700, -110), (3500, -110), (4000, 0), (4400, 0));
        }

        void DrawEdges(Canvas c)
        {
            var s = Screen(c, 60, 24, 360, 260);
            // A window in the middle (any app).
            var win = new Canvas { Width = 200, Height = 150 };
            win.Children.Add(Box(200, 150, 12, B(0xFF, 0xFF, 0xFF, 0x22), Rim));
            win.Children.Add(Box(200, 22, 12, B(0xFF, 0xFF, 0xFF, 0x26)));
            for (int i = 0; i < 4; i++) win.Children.Add(At(Box(140 - i * 20, 6, 3, B(0xFF, 0xFF, 0xFF, 0x50)), 16, 40 + i * 20));
            s.Children.Add(At(win, 80, 50));
            // Edge handles.
            s.Children.Add(At(Box(6, 70, 3, B(0xFF, 0xFF, 0xFF, 0xB0)), 2, 95));
            s.Children.Add(At(Box(6, 70, 3, B(0xFF, 0xFF, 0xFF, 0xB0)), 352, 95));
            s.Children.Add(At(Box(70, 6, 3, B(0xFF, 0xFF, 0xFF, 0xB0)), 145, 2));
            // A panel of apps slides in from the left edge.
            var panel = new Canvas { Width = 76, Height = 230 };
            panel.Children.Add(Box(76, 230, 16, B(0x1C, 0x20, 0x2A, 0xE6), Rim));
            for (int i = 0; i < 4; i++) panel.Children.Add(At(Tile(40, TileColors[(i + 1) % 8]), 18, 16 + i * 52));
            s.Children.Add(At(panel, 10, 15));
            var pm = Move(panel);
            Keys(pm, TranslateTransform.XProperty, 6000, (0, -100), (600, -100), (1300, 0), (2600, 0), (3100, -100), (6000, -100));
            // The finger: in from the left, later in from the right.
            var f1 = Finger(34);
            c.Children.Add(At(f1, 52, 150));
            var f1m = Move(f1);
            Keys(f1m, TranslateTransform.XProperty, 6000, (0, 0), (600, 0), (1300, 80), (6000, 80));
            Keys(f1, UIElement.OpacityProperty, 6000, (0, 0), (300, 1), (1300, 1), (1600, 0), (6000, 0));
            var f2 = Finger(34);
            c.Children.Add(At(f2, 396, 150));
            var f2m = Move(f2);
            Keys(f2m, TranslateTransform.XProperty, 6000, (0, 0), (3300, 0), (4100, -80), (6000, -80));
            Keys(f2, UIElement.OpacityProperty, 6000, (0, 0), (3000, 0), (3300, 1), (4100, 1), (4400, 0), (6000, 0));
            // Open windows slide in from the right edge.
            var cards = new Canvas { Width = 90, Height = 200 };
            for (int i = 0; i < 3; i++) cards.Children.Add(At(Box(84, 56, 10, B(0xFF, 0xFF, 0xFF, (byte)(0x40 + i * 0x18)), Rim), 3, 10 + i * 66));
            s.Children.Add(At(cards, 266, 30));
            var cm = Move(cards);
            Keys(cm, TranslateTransform.XProperty, 6000, (0, 110), (3300, 110), (4100, 0), (5400, 0), (5900, 110), (6000, 110));
        }

        void DrawAssist(Canvas c)
        {
            var s = Screen(c, 60, 24, 360, 260);
            // The Orbit ring around a fingertip.
            double cx = 170, cy = 130, r = 74;
            var ring = new Canvas { Width = 0, Height = 0 };
            var rot = new RotateTransform();
            ring.RenderTransform = rot;
            string[] glyphs = { Glyph.Search, Glyph.Picture, Glyph.Volume, Glyph.Settings, Glyph.Home, Glyph.Center };
            for (int i = 0; i < glyphs.Length; i++)
            {
                double a = i * Math.PI * 2 / glyphs.Length - Math.PI / 2;
                var slice = new Grid { Width = 42, Height = 42 };
                slice.Children.Add(Dot(42, new SolidColorBrush(TileColors[i]), Rim));
                slice.Children.Add(new TextBlock { Text = glyphs[i], FontFamily = Theme.IconFont, FontSize = 17, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                ring.Children.Add(At(slice, Math.Cos(a) * r - 21, Math.Sin(a) * r - 21));
            }
            s.Children.Add(At(Dot(r * 2 + 8, Brushes.Transparent, B(0xFF, 0xFF, 0xFF, 0x30)), cx - r - 4, cy - r - 4));
            s.Children.Add(At(ring, cx, cy));
            Spin(rot, 24000);
            s.Children.Add(At(Finger(36), cx - 18, cy - 18));
            // The floating Assist button on the right edge, breathing.
            var assist = new Grid { Width = 50, Height = 50 };
            assist.Children.Add(Dot(50, B(0xFF, 0xFF, 0xFF, 0x40), Rim));
            assist.Children.Add(Dot(22, B(0xFF, 0xFF, 0xFF, 0xD0)));
            ((Ellipse)assist.Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
            s.Children.Add(At(assist, 296, 150));
            Keys(assist, UIElement.OpacityProperty, 3000, (0, 1), (1500, 0.45), (3000, 1));
            // "Off to start": a switch that flips on.
            var sw = new Canvas { Width = 64, Height = 34 };
            var track = new SolidColorBrush(Color.FromRgb(0x5A, 0x5E, 0x6A));
            sw.Children.Add(Box(64, 34, 17, track));
            var knob = Dot(28, Brushes.White);
            sw.Children.Add(At(knob, 3, 3));
            c.Children.Add(At(sw, 392, 270));
            var km = Move(knob);
            Keys(km, TranslateTransform.XProperty, 4000, (0, 0), (1600, 0), (2000, 30), (3600, 30), (4000, 0));
            _starts.Add(() =>
            {
                var on = ((SolidColorBrush)Theme.AccentBrush).Color;
                var ca = new ColorAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(4000), RepeatBehavior = RepeatBehavior.Forever };
                ca.KeyFrames.Add(new LinearColorKeyFrame(Color.FromRgb(0x5A, 0x5E, 0x6A), KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1600))));
                ca.KeyFrames.Add(new LinearColorKeyFrame(on, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(2000))));
                ca.KeyFrames.Add(new LinearColorKeyFrame(on, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(3600))));
                ca.KeyFrames.Add(new LinearColorKeyFrame(Color.FromRgb(0x5A, 0x5E, 0x6A), KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(4000))));
                track.BeginAnimation(SolidColorBrush.ColorProperty, ca);
                _loops.Add((track, SolidColorBrush.ColorProperty));
            });
            c.Children.Add(At(Label("Off to start", 12, Theme.SubText, FontWeights.Normal), 306, 278));
        }

        void DrawCenter(Canvas c)
        {
            var s = Screen(c, 60, 24, 360, 260);
            // Arctolite Center pulled down from the top.
            var panel = new Canvas { Width = 250, Height = 220 };
            panel.Children.Add(Box(250, 220, 22, B(0x1C, 0x20, 0x2A, 0xE6), Rim));
            (string g, bool on)[] toggles = { (Glyph.Wifi, true), (Glyph.Bluetooth, true), (Glyph.Sleep, false), (Glyph.Brightness, false) };
            for (int i = 0; i < toggles.Length; i++)
            {
                var t = new Grid { Width = 50, Height = 50 };
                t.Children.Add(Dot(50, toggles[i].on ? Theme.AccentBrush : Glassy, Rim));
                t.Children.Add(new TextBlock { Text = toggles[i].g, FontFamily = Theme.IconFont, FontSize = 20, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                panel.Children.Add(At(t, 16 + i * 58, 16));
            }
            // Brightness and volume sliders.
            for (int i = 0; i < 2; i++)
            {
                panel.Children.Add(At(Box(218, 30, 15, Glassy), 16, 82 + i * 40));
                var fill = Box(i == 0 ? 140 : 96, 30, 15, B(0xFF, 0xFF, 0xFF, 0xD8));
                panel.Children.Add(At(fill, 16, 82 + i * 40));
                panel.Children.Add(At(Icon(i == 0 ? Glyph.Brightness : Glyph.Volume, 13, B(0xFF, 0x30, 0x30, 0x38)), 22, 89 + i * 40));
                if (i == 1) Keys(fill, FrameworkElement.WidthProperty, 4000, (0, 96), (1600, 96), (2400, 170), (3300, 170), (4000, 96));
            }
            // Screenshot and screen recording.
            var shot = new Grid { Width = 104, Height = 40 };
            shot.Children.Add(Box(104, 40, 14, Glassy, Rim));
            var shotRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            shotRow.Children.Add(Icon("", 14));
            shotRow.Children.Add(Label("Screenshot", 10));
            shot.Children.Add(shotRow);
            panel.Children.Add(At(shot, 16, 166));
            var rec = new Grid { Width = 104, Height = 40 };
            rec.Children.Add(Box(104, 40, 14, Glassy, Rim));
            var recRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var redDot = Dot(12, B(0xFF, 0x3B, 0x30));
            redDot.Margin = new Thickness(0, 0, 6, 0);
            recRow.Children.Add(redDot);
            recRow.Children.Add(Label("Record", 10));
            rec.Children.Add(recRow);
            panel.Children.Add(At(rec, 130, 166));
            Keys(redDot, UIElement.OpacityProperty, 1600, (0, 1), (800, 0.25), (1600, 1));
            s.Children.Add(At(panel, 55, 20));
            var pm = Move(panel);
            Keys(pm, TranslateTransform.YProperty, 7000, (0, -250), (500, -250), (1300, 0), (6200, 0), (6800, -250), (7000, -250));
            // The finger pulling down from the top edge.
            var f = Finger(34);
            c.Children.Add(At(f, 223, 20));
            var fm = Move(f);
            Keys(fm, TranslateTransform.YProperty, 7000, (0, 0), (500, 0), (1300, 120), (7000, 120));
            Keys(f, UIElement.OpacityProperty, 7000, (0, 0), (300, 1), (1300, 1), (1600, 0), (7000, 0));
        }

        void DrawLooks(Canvas c)
        {
            (string name, Brush bg, Brush bar, Brush text)[] looks =
            {
                ("Light", B(0xF2, 0xF2, 0xF7), B(0xFF, 0xFF, 0xFF), B(0x1C, 0x1C, 0x1E)),
                ("Dark", B(0x1C, 0x1C, 0x1E), B(0x2C, 0x2C, 0x2E), B(0xF2, 0xF2, 0xF7)),
                ("OLED", B(0x00, 0x00, 0x00), B(0x16, 0x16, 0x18), B(0xF2, 0xF2, 0xF7)),
            };
            for (int i = 0; i < looks.Length; i++)
            {
                var (name, bg, bar, text) = looks[i];
                var card = new Canvas { Width = 96, Height = 150 };
                card.Children.Add(Box(96, 150, 16, bg, Rim));
                card.Children.Add(At(Box(72, 14, 7, bar), 12, 12));
                for (int k = 0; k < 4; k++) card.Children.Add(At(Box(28, 28, 8, new SolidColorBrush(TileColors[(i + k) % 8])), 12 + k % 2 * 44, 38 + k / 2 * 40));
                card.Children.Add(At(Label(name, 12, text), 12, 124));
                double x = 108 + i * 90, y = 80 + Math.Abs(i - 1) * 14;
                c.Children.Add(At(card, x, y));
                var tg = new TransformGroup();
                var lift = new TranslateTransform();
                card.RenderTransformOrigin = new Point(0.5, 1);
                tg.Children.Add(new RotateTransform((i - 1) * 6, 48, 150));
                tg.Children.Add(lift);
                card.RenderTransform = tg;
                // Each card rises in turn, like being picked.
                double t0 = i * 1400;
                Keys(lift, TranslateTransform.YProperty, 4500, (0, 0), (t0, 0), (t0 + 350, -22), (t0 + 750, -22), (t0 + 1100, 0), (4500, 0));
            }
        }

        void DrawAI(Canvas c)
        {
            // A chat: a question, an answer being written, and the voice reading it (bars that move).
            var q = Box(210, 44, 22, B(0x4F, 0x8D, 0xFF));
            c.Children.Add(At(q, 220, 40));
            c.Children.Add(At(Label("What's on today?", 15, Brushes.White), 240, 52));
            var a = Box(280, 92, 22, Glassy, Rim);
            c.Children.Add(At(a, 50, 104));
            for (int i = 0; i < 3; i++)
            {
                var line = Box(i == 2 ? 140 : 236, 10, 5, B(0xFF, 0xFF, 0xFF, 0x90));
                c.Children.Add(At(line, 72, 124 + i * 20));
                Keys(line, UIElement.OpacityProperty, 5000, (0, 0), (400 + i * 500, 0), (700 + i * 500, 1), (4600, 1), (5000, 0));
            }
            for (int i = 0; i < 9; i++)
            {
                double h = 18 + (i * 37 % 5) * 9;
                var bar = Box(10, h, 5, B(0x7D, 0x5B, 0xF0));
                var g = new ScaleTransform(1, 0.4, 5, h / 2);
                bar.RenderTransform = g;
                c.Children.Add(At(bar, 92 + i * 18, 250 - h / 2));
                Keys(g, ScaleTransform.ScaleYProperty, 900 + i * 70, (0, 0.4), (300 + i * 20, 1), (900 + i * 70, 0.4));
            }
            var speaker = Icon(Glyph.Volume, 30, B(0xFF, 0xFF, 0xFF, 0xE0));
            c.Children.Add(At(speaker, 46, 234));
            var chip = Tile(64, Color.FromRgb(0x7D, 0x5B, 0xF0), Glyph.Smart);
            c.Children.Add(At(chip, 370, 210));
        }

        void DrawApps(Canvas c)
        {
            // The picker: app tiles, every one ticked; one is unticked and ticked again.
            string[] glyphs = { Glyph.Folder, Glyph.Play, Glyph.Picture, Glyph.Globe, Glyph.Document, Glyph.Game, Glyph.Mic, Glyph.Code };
            for (int i = 0; i < 8; i++)
            {
                double x = 52 + i % 4 * 100, y = 50 + i / 4 * 116;
                var tile = Tile(72, TileColors[i], glyphs[i]);
                c.Children.Add(At(tile, x, y));
                var check = new Grid { Width = 26, Height = 26 };
                check.Children.Add(Dot(26, new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59)), B(0xFF, 0xFF, 0xFF, 0xF0)));
                check.Children.Add(new TextBlock { Text = Glyph.Check, FontFamily = Theme.IconFont, FontSize = 12, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                c.Children.Add(At(check, x + 54, y - 8));
                var name = Label(new[] { "Files", "Player", "Photos", "Browser", "Reader", "Games", "Memos", "Code" }[i], 12, Theme.Text, FontWeights.Normal);
                c.Children.Add(At(name, x + 4, y + 78));
                if (i == 5)
                {
                    Keys(tile, UIElement.OpacityProperty, 4200, (0, 1), (1200, 1), (1500, 0.4), (2900, 0.4), (3200, 1), (4200, 1));
                    Keys(check, UIElement.OpacityProperty, 4200, (0, 1), (1200, 1), (1400, 0), (3000, 0), (3200, 1), (4200, 1));
                    var f = Finger(34);
                    c.Children.Add(At(f, x + 19, y + 19));
                    Keys(f, UIElement.OpacityProperty, 4200, (0, 0), (900, 0), (1100, 1), (1500, 0), (2700, 0), (2900, 1), (3300, 0), (4200, 0));
                }
            }
        }

        void DrawDefaultApps(Canvas c)
        {
            // Files and links (a web page, a PDF, a photo, a film, a song) gliding into Arctolite, one after another.
            var kinds = new (string glyph, string label, Color color)[]
            {
                (Glyph.Globe, "https://", TileColors[0]), (Glyph.Document, "PDF", TileColors[3]), (Glyph.Picture, "JPG", TileColors[1]),
                (Glyph.Play, "MP4", TileColors[4]), ("\uE8D6", "MP3", TileColors[2]),
            };
            double cx = W - 120, cy = H / 2;
            FrameworkElement logo;
            ImageSource? img = null;
            try { img = AppIcons.Launcher(256); } catch { }
            if (img is not null) logo = new Image { Source = img, Width = 112, Height = 112 };
            else logo = Tile(112, Color.FromRgb(0x4F, 0x8D, 0xFF), Glyph.Home);
            var glow = Dot(200, new RadialGradientBrush(Color.FromArgb(0x60, 0x0A, 0x84, 0xFF), Color.FromArgb(0, 0x0A, 0x84, 0xFF)));
            c.Children.Add(At(glow, cx - 100, cy - 100));
            for (int i = 0; i < kinds.Length; i++)
            {
                var (glyph, label, color) = kinds[i];
                double y = 28 + i * 56;
                var chip = new Grid { Width = 150, Height = 44 };
                chip.Children.Add(Box(150, 44, 14, Glassy, Rim));
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(Tile(30, color, glyph));
                var t = Label(label, 14);
                t.Margin = new Thickness(10, 0, 0, 0);
                t.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(t);
                chip.Children.Add(row);
                c.Children.Add(At(chip, 30, y));
                // A dot travelling from each chip to the icon, in turn.
                var dot = Dot(12, new SolidColorBrush(color));
                c.Children.Add(At(dot, 186, y + 16));
                var mv = Move(dot);
                double start = i * 700;
                Keys(mv, TranslateTransform.XProperty, 3500, (0, 0), (start, 0), (start + 650, cx - 196 - 6), (3500, cx - 196 - 6));
                Keys(mv, TranslateTransform.YProperty, 3500, (0, 0), (start, 0), (start + 650, cy - y - 22), (3500, cy - y - 22));
                Keys(dot, UIElement.OpacityProperty, 3500, (0, 0), (start, 0), (start + 80, 1), (start + 600, 1), (start + 700, 0), (3500, 0));
            }
            c.Children.Add(At(logo, cx - 56, cy - 56));
            var g = Grow(logo);
            Swing(g, ScaleTransform.ScaleXProperty, 0.97, 1.04, 700);
            Swing(g, ScaleTransform.ScaleYProperty, 0.97, 1.04, 700);
            var check = new Grid { Width = 34, Height = 34 };
            check.Children.Add(Dot(34, new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59)), B(0xFF, 0xFF, 0xFF, 0xF0)));
            check.Children.Add(new TextBlock { Text = Glyph.Check, FontFamily = Theme.IconFont, FontSize = 15, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            c.Children.Add(At(check, cx + 34, cy - 66));
        }

        void DrawDone(Canvas c)
        {
            var ring = new Canvas();
            var rot = new RotateTransform();
            ring.RenderTransform = rot;
            for (int i = 0; i < 14; i++)
            {
                double a = i * Math.PI * 2 / 14, r = 118 + (i % 3) * 12;
                ring.Children.Add(At(Dot(8 + i % 3 * 3, new SolidColorBrush(TileColors[i % 8])), Math.Cos(a) * r - 5, Math.Sin(a) * r - 5));
            }
            c.Children.Add(At(ring, W / 2, H / 2));
            Spin(rot, 30000);
            var badge = new Grid { Width = 150, Height = 150 };
            // A dark accent (black) stays exactly that colour, with a thin light ring on a dark background; others get a soft shine.
            var ac = Theme.Accent;
            badge.Children.Add(Dot(150, Theme.AccentIsDark ? new SolidColorBrush(ac) : new LinearGradientBrush(Lighten(ac, 0.25), ac, 90),
                Theme.AccentNeedsOutline ? new SolidColorBrush(Color.FromArgb(Arctolite.Core.Tints.AccentContrast.OutlineAlpha, 0xFF, 0xFF, 0xFF)) : null));
            badge.Children.Add(new TextBlock { Text = Glyph.Check, FontFamily = Theme.IconFont, FontSize = 64, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            c.Children.Add(At(badge, W / 2 - 75, H / 2 - 75));
            var g = Grow(badge);
            Swing(g, ScaleTransform.ScaleXProperty, 0.96, 1.04, 1600);
            Swing(g, ScaleTransform.ScaleYProperty, 0.96, 1.04, 1600);
        }
    }
}
