using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Arctolite.UI;

/// <summary>
/// One side of Arctolite Files: a strip of rounded tabs (Safari / Files-app style) over the folder view of the chosen
/// tab. Each tab is its own <see cref="FilePane"/>, so it keeps its own folder, Back/Forward history, selection, view
/// and scroll position; tabs that aren't showing are only hidden, never rebuilt. With two panes each side has its own
/// tabs — the same as two windows side by side, so "which tab am I in" is always about the side you touched.
/// The strip scrolls sideways; + adds a tab, × (or a middle-click) closes one, and tabs can be dragged to reorder
/// with a mouse or pen (with a finger the strip scrolls instead). A tab's menu (new, duplicate, move, close…) opens
/// with a right-click, a touch and hold on the tab, or the ⋯ button beside +.
/// </summary>
public sealed class FileTabs : Grid
{
    sealed class Tab : GlowBorder
    {
        public required FilePane Pane;
        public readonly TextBlock Title = Ui.Text("", 14, Theme.Text);
        public readonly GlassButton Close = new(Glyph.Close, null, circle: true, glyphSize: 10) { Width = 34, Height = 34, MinWidth = 34, MinHeight = 34 };
    }

    readonly Func<string, FilePane> _make;
    // Room round the tabs for the chosen tab's accent glow (the strip's scroller would cut it off).
    readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(6) };
    readonly ScrollViewer _stripScroll;
    readonly Grid _host = new();
    readonly List<Tab> _tabs = new();
    Tab? _current;

    public IReadOnlyList<FilePane> Panes => _tabs.Select(t => t.Pane).ToList();
    public FilePane Current => _current!.Pane;
    public int Count => _tabs.Count;
    public int CurrentIndex => _current is null ? -1 : _tabs.IndexOf(_current);
    /// <summary>Offer × on the only tab too (closing it closes this side): only when there's another side.</summary>
    public bool AllowCloseLast { get; set; }

    /// <summary>Another tab came to the front.</summary>
    public event Action? CurrentChanged;
    /// <summary>The last tab was closed (the side should go away).</summary>
    public event Action? Emptied;
    /// <summary>Right-click on a tab: the pane and where (in this control).</summary>
    public event Action<FilePane, Point>? TabMenuRequested;
    /// <summary>Tabs were added, closed or reordered.</summary>
    public event Action? TabsChanged;
    /// <summary>A tab was closed (for "reopen closed tab"): its folder and view.</summary>
    public event Action<string, Arctolite.Core.Settings.FilesView>? TabClosed;

    /// <param name="make">Makes (and wires up) a pane opened at a folder.</param>
    public FileTabs(Func<string, FilePane> make)
    {
        _make = make;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        var bar = new DockPanel { Margin = new Thickness(2, -2, 0, 0) };
        var add = new GlassButton(Glyph.Add, null, circle: true, glyphSize: 14) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(add, "New tab");
        add.ToolTip = "New tab (Ctrl+T)";
        add.Click += () => Add(_current?.Pane.Path ?? FilePane.HomePath);
        DockPanel.SetDock(add, Dock.Right);
        bar.Children.Add(add);
        // The tab menu for touch and pen (also right-click or touch and hold on a tab).
        var menu = new GlassButton(Glyph.More, null, circle: true, glyphSize: 14) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(menu, "Tab options");
        menu.ToolTip = "Tab options";
        menu.Click += () => { if (_current is { } t) TabMenuRequested?.Invoke(t.Pane, menu.TranslatePoint(new Point(0, menu.ActualHeight), this)); };
        DockPanel.SetDock(menu, Dock.Right);
        bar.Children.Add(menu);
        _stripScroll = new ScrollViewer { Content = _strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly, Focusable = false };
        // A mouse wheel over the strip scrolls it sideways.
        _stripScroll.PreviewMouseWheel += (_, e) => { _stripScroll.ScrollToHorizontalOffset(_stripScroll.HorizontalOffset - e.Delta); e.Handled = true; };
        HorizontalScroll.Enable(_stripScroll); // touch, touchpad swipes
        bar.Children.Add(_stripScroll);
        SetRow(bar, 0);
        Children.Add(bar);
        SetRow(_host, 1);
        Children.Add(_host);
    }

    /// <summary>Opens a tab at a folder (after the current one), and shows it unless <paramref name="select"/> is false.</summary>
    public FilePane Add(string path, bool select = true)
    {
        var pane = _make(path);
        var tab = new Tab
        {
            Pane = pane, Height = 44, MinWidth = 132, MaxWidth = 240, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 6, 0),
            Padding = new Thickness(14, 0, 5, 0), Cursor = Cursors.Hand, BorderThickness = new Thickness(1), Focusable = true, FocusVisualStyle = null,
        };
        var dock = new DockPanel();
        DockPanel.SetDock(tab.Close, Dock.Right);
        tab.Close.Margin = new Thickness(6, 0, 0, 0);
        tab.Close.Background = Brushes.Transparent;
        tab.Close.BorderThickness = new Thickness(0);
        AutomationProperties.SetName(tab.Close, "Close tab");
        tab.Close.Click += () => Close(pane);
        dock.Children.Add(tab.Close);
        var icon = Ui.Icon(Glyph.Folder, 14, Theme.SubText);
        icon.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        tab.Title.TextTrimming = TextTrimming.CharacterEllipsis;
        tab.Title.VerticalAlignment = VerticalAlignment.Center;
        dock.Children.Add(tab.Title);
        tab.Child = dock;
        WireTab(tab);
        pane.Navigated += () => UpdateTitle(tab);
        int at = _current is null ? _tabs.Count : _tabs.IndexOf(_current) + 1;
        _tabs.Insert(at, tab);
        _strip.Children.Insert(at, tab);
        pane.Visibility = Visibility.Collapsed;
        _host.Children.Add(pane);
        UpdateTitle(tab);
        if (select || _current is null) Select(pane); else Paint();
        TabsChanged?.Invoke();
        return pane;
    }

    void UpdateTitle(Tab tab)
    {
        tab.Title.Text = tab.Pane.DisplayName;
        tab.ToolTip = tab.Pane.IsHome ? "This PC" : tab.Pane.IsSearch ? tab.Pane.DisplayName : tab.Pane.Path;
        AutomationProperties.SetName(tab, "Tab: " + tab.Pane.DisplayName);
    }

    public void Select(FilePane pane)
    {
        var tab = _tabs.FirstOrDefault(t => t.Pane == pane);
        if (tab is null) return;
        bool changed = _current != tab;
        _current = tab;
        foreach (var t in _tabs) t.Pane.Visibility = t == tab ? Visibility.Visible : Visibility.Collapsed;
        Paint();
        tab.BringIntoView();
        if (changed) CurrentChanged?.Invoke();
    }

    /// <summary>Ctrl+Tab / Ctrl+Shift+Tab: the next or previous tab, wrapping round.</summary>
    public void Step(int dir)
    {
        if (_tabs.Count < 2 || _current is null) return;
        int i = (_tabs.IndexOf(_current) + dir + _tabs.Count) % _tabs.Count;
        Select(_tabs[i].Pane);
    }

    public void Close(FilePane pane)
    {
        var tab = _tabs.FirstOrDefault(t => t.Pane == pane);
        if (tab is null || _tabs.Count == 1 && !AllowCloseLast) return;
        int i = _tabs.IndexOf(tab);
        if (!pane.IsSearch) TabClosed?.Invoke(pane.Path, pane.View);
        _tabs.RemoveAt(i);
        _strip.Children.Remove(tab);
        pane.HidePickBar();
        _host.Children.Remove(pane); // unloads it: its folder watch and any search stop
        if (_tabs.Count == 0) { _current = null; TabsChanged?.Invoke(); Emptied?.Invoke(); return; }
        if (_current == tab) { _current = null; Select(_tabs[Math.Min(i, _tabs.Count - 1)].Pane); }
        else Paint();
        TabsChanged?.Invoke();
    }

    /// <summary>A copy of a tab beside it: the same folder, view and Back/Forward history.</summary>
    public FilePane Duplicate(FilePane pane)
    {
        Select(pane);
        var copy = Add(pane.Path);
        copy.CopyStateFrom(pane);
        return copy;
    }

    /// <summary>Ctrl+1…8 picks that tab, Ctrl+9 the last one.</summary>
    public void SelectAt(int index)
    {
        if (_tabs.Count == 0) return;
        Select(_tabs[Math.Clamp(index, 0, _tabs.Count - 1)].Pane);
    }

    /// <summary>Moves a tab one place left (−1) or right (+1): Ctrl+Shift+Page Up / Page Down, or the tab menu.</summary>
    public void Move(FilePane pane, int dir)
    {
        var tab = _tabs.FirstOrDefault(t => t.Pane == pane);
        if (tab is null) return;
        int i = _tabs.IndexOf(tab), j = i + dir;
        if (j < 0 || j >= _tabs.Count) return;
        _tabs.RemoveAt(i); _tabs.Insert(j, tab);
        _strip.Children.Remove(tab); _strip.Children.Insert(j, tab);
        tab.BringIntoView();
        TabsChanged?.Invoke();
    }

    public int IndexOf(FilePane pane) => _tabs.FindIndex(t => t.Pane == pane);

    public void CloseOthers(FilePane keep)
    {
        foreach (var t in _tabs.Where(t => t.Pane != keep).ToList()) Close(t.Pane);
    }

    /// <summary>Redraws the tabs (the chosen one stands out) — also after a theme or look change.</summary>
    public void Paint()
    {
        foreach (var t in _tabs)
        {
            bool on = t == _current;
            t.Background = on ? Theme.AccentSoft : Theme.GlassFill;
            t.BorderBrush = on ? Theme.AccentBrush : Theme.GlassStroke;
            t.Glowing = on;
            t.Title.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            t.Close.Opacity = on ? 1 : 0.6;
            t.Close.Visibility = _tabs.Count > 1 || AllowCloseLast ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(t, on ? "Selected" : "");
        }
    }

    // ───────── pointer: select, middle-click close, drag to reorder ─────────

    Tab? _drag;
    Point _dragStart;
    bool _dragging;

    void WireTab(Tab tab)
    {
        tab.MouseLeftButtonDown += (_, e) =>
        {
            if (Ui.FromTouch(e)) return;
            _drag = tab;
            _dragStart = e.GetPosition(_strip);
            _dragging = false;
            tab.CaptureMouse();
            e.Handled = true;
        };
        tab.MouseMove += (_, e) =>
        {
            if (_drag != tab || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(_strip);
            if (!_dragging && Math.Abs(p.X - _dragStart.X) < 8) return;
            _dragging = true;
            tab.Opacity = 0.8;
            // Swap with a neighbour once the pointer passes its middle.
            int i = _tabs.IndexOf(tab);
            double x = 0;
            for (int k = 0; k < _tabs.Count; k++)
            {
                double w = _tabs[k].ActualWidth + _tabs[k].Margin.Right;
                if (k != i && p.X >= x && p.X < x + w && (k < i ? p.X < x + w / 2 : p.X > x + w / 2))
                {
                    _tabs.RemoveAt(i); _tabs.Insert(k, tab);
                    _strip.Children.Remove(tab); _strip.Children.Insert(k, tab);
                    tab.CaptureMouse();
                    break;
                }
                x += w;
            }
        };
        tab.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (Ui.FromTouch(e)) { Select(tab.Pane); return; }
            if (_drag != tab) return;
            tab.ReleaseMouseCapture();
            tab.Opacity = 1;
            bool dragged = _dragging;
            _drag = null;
            _dragging = false;
            if (dragged) TabsChanged?.Invoke(); else Select(tab.Pane);
        };
        tab.LostMouseCapture += (_, _) => { if (_drag == tab && !_dragging) _drag = null; tab.Opacity = 1; };
        tab.MouseUp += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; Close(tab.Pane); }
        };
        tab.MouseRightButtonUp += (_, e) => { e.Handled = true; TabMenuRequested?.Invoke(tab.Pane, e.GetPosition(this)); };
        // Touch and hold (finger or pen): the same menu; the hold doesn't also count as a tap.
        TouchHold.Attach(tab, () => { Select(tab.Pane); TabMenuRequested?.Invoke(tab.Pane, tab.TranslatePoint(new Point(0, tab.ActualHeight), this)); }, rightClick: false);
        tab.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Select(tab.Pane); }
        };
    }
}
