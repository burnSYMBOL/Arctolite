using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Arctolite.Core.Apps.Browser;
using Arctolite.Services.Browser;
using Arctolite.UI.Apps.AI.Suite;

namespace Arctolite.UI.Browser;

/// <summary>
/// 3.20.1: a customisable toolbar. Every button can be hidden (except the ⋯ menu, the way to everything else) and
/// moved, left or right of the address bar or into it, by dragging (mouse, touch, pen) or with the arrow keys in
/// Browser settings › Customize toolbar… (also from right-clicking an empty part of the toolbar). Hidden items stay in
/// the ⋯ menu. The address bar and its site button are fixed. The layout model and its rules (unknown items dropped,
/// new ones in their default spot) are <see cref="ToolbarLayout"/> in Core; this file only places the buttons.
/// </summary>
public sealed partial class BrowserWindow
{
    List<ToolbarSlot> _toolbar = ToolbarLayout.Defaults();
    Dictionary<string, FrameworkElement>? _toolItems;
    DockPanel? _pillRow;
    FrameworkElement? _pillCenter;
    GlassButton? _homeBtn, _translateBtn, _readerBtn, _aiBtn;
    /// <summary>Items moved into the address bar that step aside while an address is typed (and what they were).</summary>
    readonly Dictionary<FrameworkElement, Visibility> _editHidden = new();

    const double PillButton = 40, BarButton = 46;

    /// <summary>Constructor hook (after the other bar buttons exist): the extra buttons, then the saved layout.</summary>
    void BuildToolbar()
    {
        try
        {
            _pillCenter = _address.Parent as FrameworkElement;
            _pillRow = _pillCenter?.Parent as DockPanel;
            if (_pillRow is null || _pillCenter is null) return;
            _homeBtn = Round(Glyph.Home, "Home page", () => Go(_s.HomePage), BarButton);
            _translateBtn = Round("", "Translate page", () => { if (_cur is { } t && Translator.IsTranslated(t.Url)) ShowOriginal(); else TranslatePage(); }, PillButton);
            _readerBtn = Round("", "Reader view", () => _ = ToggleReader(), PillButton);
            _aiBtn = Round(Glyph.Smart, "Ask Arctolite AI about this page", () => { if (_cur is { Private: false } t && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) SuiteLink.AskAboutUrl(t.Url); }, BarButton);
            var items = new Dictionary<string, FrameworkElement?>
            {
                [ToolbarLayout.Back] = _back, [ToolbarLayout.Forward] = _forward, [ToolbarLayout.Tabs] = _tabsBtn, [ToolbarLayout.Home] = _homeBtn,
                [ToolbarLayout.Menu] = _aa, [ToolbarLayout.Translate] = _translateBtn, [ToolbarLayout.Reader] = _readerBtn,
                [ToolbarLayout.Keyboard] = _keys, [ToolbarLayout.Pip] = _pipBtn, [ToolbarLayout.Star] = _star, [ToolbarLayout.Zoom] = _zoomBtn,
                [ToolbarLayout.Reload] = _reload, [ToolbarLayout.ExtensionButtons] = _extBar, [ToolbarLayout.Passwords] = _pwBtn,
                [ToolbarLayout.DarkMode] = _moon, [ToolbarLayout.Downloads] = _dlBtn, [ToolbarLayout.Extensions] = _extMore,
                [ToolbarLayout.Share] = _share, [ToolbarLayout.AI] = _aiBtn, [ToolbarLayout.Library] = _books,
            };
            _toolItems = items.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value!);
            _toolbar = ToolbarLayout.Sanitize(_s.Toolbar);
            ApplyToolbar();
            ApplyToolbarLook();
            _address.IsVisibleChanged += (_, _) => OnAddressEditing();
            // Right-click (or press and hold) on an empty part of the bar: Customize toolbar.
            _expanded.MouseRightButtonUp += (_, e) =>
            {
                if (e.Handled || e.OriginalSource is not DependencyObject d || InsideControl(d)) return;
                e.Handled = true;
                var p = e.GetPosition(_root);
                _ = MenuAt(p, new List<MenuItemSpec> { new("", "Customize toolbar…", () => _ = CustomizeToolbarSheet()) });
            };
        }
        catch (Exception ex) { Arctolite.Services.Log.Warn("Browser toolbar: " + ex.Message); }
    }

    static bool InsideControl(DependencyObject d)
    {
        for (var x = d; x is not null; x = x is Visual ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x is GlassButton or TextBox or WindowButtons) return true;
        return false;
    }

    async Task MenuAt(Point p, List<MenuItemSpec> items)
    {
        await Freeze();
        _menu.Show(null, items, new Rect(p.X, p.Y, 1, 1));
    }

    /// <summary>Puts every item where the layout says (hidden ones out of the bar altogether, so nothing else can show them).</summary>
    void ApplyToolbar()
    {
        if (_toolItems is null || _pillRow is null || _pillCenter is null) return;
        _editHidden.Clear();
        foreach (var el in _toolItems.Values)
            if (el.Parent is Panel p) p.Children.Remove(el);
        foreach (var zone in ToolbarLayout.Zones)
        {
            var ids = ToolbarLayout.Shown(_toolbar, zone).Where(_toolItems.ContainsKey).ToList();
            bool inPill = zone is ToolbarZone.AddressStart or ToolbarZone.AddressEnd;
            foreach (var id in ids)
            {
                var el = _toolItems[id];
                if (el is GlassButton b) { double s = inPill ? PillButton : BarButton; b.Width = b.Height = b.MinWidth = b.MinHeight = s; }
            }
            switch (zone)
            {
                case ToolbarZone.Left: foreach (var id in ids) _left.Children.Add(_toolItems[id]); break; // after the "‹ News" pill
                case ToolbarZone.Right: foreach (var id in ids) _right.Children.Add(_toolItems[id]); break;
                case ToolbarZone.AddressStart:
                    for (int i = 0; i < ids.Count; i++) { var el = _toolItems[ids[i]]; DockPanel.SetDock(el, Dock.Left); _pillRow.Children.Insert(i, el); } // before the site button
                    break;
                case ToolbarZone.AddressEnd:
                    // Right-docked items fill from the right: the rightmost goes in first, all before the address itself (the last child fills).
                    for (int i = ids.Count - 1; i >= 0; i--) { var el = _toolItems[ids[i]]; DockPanel.SetDock(el, Dock.Right); _pillRow.Children.Insert(_pillRow.Children.IndexOf(_pillCenter), el); }
                    break;
            }
        }
        if (_editing) OnAddressEditing();
        UpdateToolbarChrome();
    }

    /// <summary>While an address is typed, the address bar is just the address: items moved into it step aside too.</summary>
    void OnAddressEditing()
    {
        if (_toolItems is null) return;
        if (_address.IsVisible)
        {
            foreach (var slot in _toolbar.Where(s => s.Visible && s.Zone is ToolbarZone.AddressStart or ToolbarZone.AddressEnd))
            {
                if (!_toolItems.TryGetValue(slot.Id, out var el) || el == _aa || el == _reload || el == _star || el == _pipBtn || el == _zoomBtn || el == _keys) continue; // the bar's own editing rules
                if (_editHidden.ContainsKey(el)) continue;
                _editHidden[el] = el.Visibility;
                el.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            foreach (var (el, v) in _editHidden) el.Visibility = v;
            _editHidden.Clear();
            UpdateToolbarChrome();
        }
    }

    /// <summary>The new buttons follow the page (end of UpdateChrome).</summary>
    void UpdateToolbarChrome()
    {
        if (_translateBtn is null || _readerBtn is null || _aiBtn is null) return;
        var t = _cur;
        bool web = t is not null && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        void Show(FrameworkElement el, bool on) { if (_editHidden.ContainsKey(el)) _editHidden[el] = on ? Visibility.Visible : Visibility.Collapsed; else el.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        bool translated = t is not null && Translator.IsTranslated(t.Url);
        Show(_translateBtn, web || translated);
        var tip = translated ? "Show original" : "Translate to " + Translator.NameOf(Translator.Target(_s.TranslateTo));
        _translateBtn.ToolTip = tip;
        AutomationProperties.SetName(_translateBtn, tip);
        Show(_readerBtn, web);
        Show(_aiBtn, web && t is { Private: false } && SuiteLink.Available && !translated);
    }

    /// <summary>The new buttons take the bar's look (end of ApplyLook).</summary>
    void ApplyToolbarLook()
    {
        foreach (var b in new[] { _homeBtn, _translateBtn, _readerBtn, _aiBtn })
        {
            if (b is null) continue;
            b.SetRest(Brushes.Transparent);
            b.BorderThickness = new Thickness(0);
            b.SetForeground(_fg);
        }
    }

    /// <summary>The layout changed: saved, and every browser window shows it.</summary>
    void CommitToolbar(List<ToolbarSlot> layout)
    {
        _toolbar = ToolbarLayout.Sanitize(layout);
        _s.Toolbar = _toolbar.Select(s => s.Copy()).ToList();
        _saveQuietly();
        foreach (var w in Open_)
        {
            if (w != this) w._toolbar = ToolbarLayout.Sanitize(_s.Toolbar);
            w.ApplyToolbar();
        }
    }

    // ───────── items taken off the bar stay in the ⋯ menu ─────────

    /// <summary>Page menu hook: a way to everything the toolbar no longer shows, and Customize toolbar.</summary>
    void AddHiddenToolbarItems(List<MenuItemSpec> items, Tab? t)
    {
        bool Off(string id) => _toolItems is not null && _toolItems.ContainsKey(id) && !ToolbarLayout.IsShown(_toolbar, id);
        bool page = t?.Core is not null && t.Url.Length > 0;
        var added = new List<MenuItemSpec>();
        if (Off(ToolbarLayout.Back)) added.Add(new(Glyph.Back, "Back", () => _back.Raise(), t?.Core?.CanGoBack == true || HasRestoredBack(t) || t?.Return is not null, Hint: "Alt+Left"));
        if (Off(ToolbarLayout.Forward)) added.Add(new(Glyph.Forward, "Forward", () => _forward.Raise(), t?.Core?.CanGoForward == true, Hint: "Alt+Right"));
        if (Off(ToolbarLayout.Reload) && page) added.Add(new(Glyph.Refresh, t!.Loading ? "Stop" : "Reload", () => _reload.Raise(), Hint: "F5"));
        if (Off(ToolbarLayout.Star) && page && t!.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) added.Add(new(Glyph.Star, "Bookmark this page…", () => _star.Raise(), Hint: "Ctrl+D"));
        if (Off(ToolbarLayout.Share) && page) added.Add(new("", "Share…", () => Dispatcher.BeginInvoke(() => _ = ShareMenu())));
        if (Off(ToolbarLayout.Tabs) && !StripMode) added.Add(new(Glyph.Grid, "All tabs", () => _ = ShowOverview()));
        if (Off(ToolbarLayout.DarkMode)) added.Add(new("", _darkReader is not null ? "Dark Reader…" : _s.DarkPages ? "Dark websites: on" : "Dark websites: off", () => Dispatcher.BeginInvoke(() => _ = MoonTapped())));
        if (Off(ToolbarLayout.Passwords) && _pwBtn is { Visibility: Visibility.Visible }) added.Add(new("", "Passwords…", () => Dispatcher.BeginInvoke(() => _ = PasswordsMenu())));
        if (Off(ToolbarLayout.Library) && !page) added.Add(new(Glyph.Library, "Bookmarks and history", () => _ = ShowBookmarks()));
        if (Off(ToolbarLayout.Keyboard)) added.Add(new(Glyph.Keyboard, "Touch keyboard", () => _ = ShowKeyboard()));
        // (Home page, downloads, extensions, translate, reader view, picture in picture, zoom and Ask AI are in the menu anyway.)
        items.AddRange(added);
        items.Add(new("", "Customize toolbar…", () => _ = CustomizeToolbarSheet()));
    }

    // ───────── settings ─────────

    /// <summary>Browser settings hook (after Tab layout): hide tabs while scrolling, and Customize toolbar.</summary>
    void ToolbarSettings(Panel body, Action<Func<Task>?> done)
    {
        var d = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
        var sw = new ToggleSwitch(_s.HideTabsWhileScrolling);
        sw.Toggled += SetHideTabsWhileScrolling;
        AutomationProperties.SetName(sw, "Hide tabs while scrolling");
        DockPanel.SetDock(sw, Dock.Right);
        d.Children.Add(sw);
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(Ui.Text("Hide tabs while scrolling", 15));
        sp.Children.Add(Ui.Text("The tabs (and the bookmarks bar) tuck away as you scroll down a page, so more of it shows. Scroll up, reach the top or point at the toolbar to bring them back. The address bar stays.", 12, Theme.SubText, wrap: true));
        d.Children.Add(sp);
        body.Children.Add(d);
        var b = new GlassButton("", "Customize toolbar…", glyphSize: 14) { Margin = new Thickness(0, 4, 0, 8), MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += () => done(() => CustomizeToolbarSheet());
        body.Children.Add(b);
    }

    // ───────── the Customize toolbar sheet ─────────

    static string ZoneName(ToolbarZone z) => z switch
    {
        ToolbarZone.Left => "Left of the address bar",
        ToolbarZone.AddressStart => "In the address bar, at the start",
        ToolbarZone.AddressEnd => "In the address bar, at the end",
        _ => "Right of the address bar",
    };

    string ItemGlyph(string id) => id switch
    {
        ToolbarLayout.Tabs => Glyph.Grid,
        ToolbarLayout.ExtensionButtons or ToolbarLayout.Extensions => "",
        ToolbarLayout.Library => Glyph.Library,
        _ => _toolItems?.GetValueOrDefault(id) is GlassButton { GlyphText: { Length: > 0 } g } && !string.IsNullOrWhiteSpace(g) ? g : Glyph.More,
    };

    Task CustomizeToolbarSheet() => Sheet<object?>(() => Sheets.Show<object?>(done => BuildCustomizer(done), 560));

    FrameworkElement BuildCustomizer(Action<object?> done)
    {
        var root = new StackPanel();
        root.Children.Add(SheetHost.Header("Customize toolbar", "Drag ≡ to move a button (or select it and use the arrow keys); switch one off to take it off the bar. Buttons you take off stay in the ⋯ menu. The address bar and its site button always stay."));
        var list = new StackPanel();
        var scroll = new ScrollViewer { Content = list, MaxHeight = Math.Max(260, ActualHeight * 0.58), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        root.Children.Add(scroll);
        GlassButton? reset = null;

        // Drag state (one row at a time).
        FrameworkElement? dragRow = null;
        string dragId = "";
        double startY = 0, lastY = 0;
        TranslateTransform? shift = null;

        void Fill(string? focusId = null)
        {
            list.Children.Clear();
            FrameworkElement? focus = null;
            foreach (var zone in ToolbarLayout.Zones)
            {
                var h = Ui.Text(ZoneName(zone), 13, Theme.SubText, FontWeights.SemiBold);
                h.Margin = new Thickness(4, list.Children.Count == 0 ? 0 : 14, 0, 6);
                h.Tag = zone;
                list.Children.Add(h);
                var slots = ToolbarLayout.InZone(_toolbar, zone).Where(s => _toolItems?.ContainsKey(s.Id) == true).ToList();
                if (slots.Count == 0)
                {
                    var empty = new Border { MinHeight = 44, CornerRadius = new CornerRadius(12), BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), Tag = zone };
                    var et = Ui.Text("Drag a button here", 13, Theme.SubText);
                    et.HorizontalAlignment = HorizontalAlignment.Center;
                    et.VerticalAlignment = VerticalAlignment.Center;
                    empty.Child = et;
                    list.Children.Add(empty);
                }
                foreach (var slot in slots)
                {
                    var row = Row(slot);
                    list.Children.Add(row);
                    if (slot.Id == focusId) focus = row;
                }
            }
            if (reset is not null) reset.IsEnabled = !ToolbarLayout.IsDefault(_toolbar);
            if (focus is not null) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => { focus.Focus(); focus.BringIntoView(); });
        }

        FrameworkElement Row(ToolbarSlot slot)
        {
            var info = ToolbarLayout.Info(slot.Id)!;
            var row = new Border { MinHeight = 52, CornerRadius = new CornerRadius(12), Padding = new Thickness(4, 2, 8, 2), Margin = new Thickness(0, 0, 0, 4), Background = Theme.GlassFill, Tag = slot.Id, Focusable = true, FocusVisualStyle = null };
            AutomationProperties.SetName(row, info.Name + (slot.Visible ? ", shown" : ", off") + ". Arrow keys move it.");
            var dock = new DockPanel { LastChildFill = true };
            var grip = new Border { Width = 48, MinHeight = 48, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, IsManipulationEnabled = true, ToolTip = "Drag to move" };
            grip.Child = new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = 18, Foreground = Theme.SubText, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(grip, Dock.Left);
            dock.Children.Add(grip);
            if (info.Removable)
            {
                var sw = new ToggleSwitch(slot.Visible) { VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(sw, "Show " + info.Name);
                sw.Toggled += on => { CommitToolbar(ToolbarLayout.SetVisible(_toolbar, slot.Id, on)); Fill(); };
                DockPanel.SetDock(sw, Dock.Right);
                dock.Children.Add(sw);
            }
            else
            {
                var always = Ui.Text("Always shown", 12.5, Theme.SubText);
                always.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(always, Dock.Right);
                dock.Children.Add(always);
            }
            var icon = Ui.Icon(ItemGlyph(slot.Id), 18, Theme.Text);
            icon.Margin = new Thickness(2, 0, 12, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(icon, Dock.Left);
            dock.Children.Add(icon);
            var name = Ui.Text(info.Name, 15, slot.Visible ? Theme.Text : Theme.SubText);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            dock.Children.Add(name);
            row.Child = dock;

            // Keyboard: Up/Down move it one place (across zones too).
            row.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Up or Key.Down)) return;
                e.Handled = true;
                MoveBy(slot.Id, e.Key == Key.Down ? 1 : -1);
            };
            row.MouseLeftButtonDown += (_, _) => row.Focus();

            // Mouse and pen: drag the grip.
            grip.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.StylusDevice?.TabletDevice?.Type == TabletDeviceType.Touch) return; // a finger: the manipulation below
                e.Handled = true;
                if (grip.CaptureMouse()) StartDrag(row, slot.Id, e.GetPosition(list).Y);
            };
            grip.MouseMove += (_, e) => { if (dragRow == row && grip.IsMouseCaptured) MoveDrag(e.GetPosition(list).Y); };
            grip.MouseLeftButtonUp += (_, e) => { if (dragRow != row) return; e.Handled = true; lastY = e.GetPosition(list).Y; grip.ReleaseMouseCapture(); EndDrag(lastY); };
            grip.LostMouseCapture += (_, _) => { if (dragRow == row && !grip.IsMouseCaptured) EndDrag(lastY); };
            // Touch: the grip takes the finger (the list doesn't scroll, the sheet doesn't slide).
            double touchStart = 0;
            grip.ManipulationStarting += (_, e) => { e.ManipulationContainer = list; e.Mode = ManipulationModes.TranslateY; e.Handled = true; };
            grip.ManipulationStarted += (_, e) => { touchStart = e.ManipulationOrigin.Y; StartDrag(row, slot.Id, touchStart); e.Handled = true; };
            grip.ManipulationDelta += (_, e) => { if (dragRow == row) MoveDrag(touchStart + e.CumulativeManipulation.Translation.Y); e.Handled = true; };
            grip.ManipulationCompleted += (_, e) => { if (dragRow == row) EndDrag(touchStart + e.TotalManipulation.Translation.Y); e.Handled = true; };
            grip.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
            return row;
        }

        void StartDrag(FrameworkElement row, string id, double y)
        {
            dragRow = row;
            dragId = id;
            startY = lastY = y;
            shift = new TranslateTransform();
            row.RenderTransform = shift;
            Panel.SetZIndex(row, 10);
            row.Opacity = 0.92;
            if (row is Border rb) { rb.BorderBrush = Theme.AccentBrush; rb.BorderThickness = new Thickness(2); } // plain property value (never in a style)
        }

        void MoveDrag(double y)
        {
            if (dragRow is null || shift is null) return;
            lastY = y;
            shift.Y = y - startY;
            // Near the top or bottom of the list: scroll it along.
            try
            {
                double inView = list.TranslatePoint(new Point(0, y), scroll).Y;
                if (inView < 36) scroll.ScrollToVerticalOffset(scroll.VerticalOffset - 18);
                else if (inView > scroll.ActualHeight - 36) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + 18);
            }
            catch { }
        }

        void EndDrag(double y)
        {
            if (dragRow is null) return;
            var row = dragRow;
            dragRow = null;
            var (zone, index) = DropTarget(list, row, y);
            var moved = ToolbarLayout.Move(_toolbar, dragId, zone, index);
            CommitToolbar(moved);
            Fill(dragId);
        }

        void MoveBy(string id, int step)
        {
            var slot = _toolbar.FirstOrDefault(s => s.Id == id);
            if (slot is null) return;
            var zones = ToolbarLayout.Zones.ToList();
            var inZone = ToolbarLayout.InZone(_toolbar, slot.Zone).Where(s => _toolItems?.ContainsKey(s.Id) == true).ToList();
            int i = inZone.FindIndex(s => s.Id == id), z = zones.IndexOf(slot.Zone);
            ToolbarZone toZone = slot.Zone;
            int to = i + step;
            if (to < 0)
            {
                if (z == 0) return;
                toZone = zones[z - 1];
                to = int.MaxValue; // the end of the zone before
            }
            else if (to >= inZone.Count)
            {
                if (z == zones.Count - 1) return;
                toZone = zones[z + 1];
                to = 0;
            }
            CommitToolbar(ToolbarLayout.Move(_toolbar, id, toZone, to));
            Fill(id);
        }

        reset = new GlassButton(Glyph.Restart, "Reset to default");
        reset.Click += () => { CommitToolbar(ToolbarLayout.Defaults()); Fill(); Toast("Toolbar reset"); };
        var ok = new GlassButton(null, "Done", accent: true);
        ok.Click += () => done(null);
        root.Children.Add(SheetHost.Buttons(reset, ok));
        Fill();
        return root;
    }

    /// <summary>Where a dragged row lands: the zone and the place in it, from the pointer's height in the list.</summary>
    static (ToolbarZone zone, int index) DropTarget(StackPanel list, FrameworkElement dragged, double y)
    {
        var zone = ToolbarZone.Left;
        int index = 0;
        foreach (FrameworkElement c in list.Children)
        {
            if (c == dragged) continue;
            double top = c.TranslatePoint(new Point(0, 0), list).Y, mid = top + c.ActualHeight / 2;
            switch (c.Tag)
            {
                case ToolbarZone z when c is TextBlock:
                    if (y < mid) return (zone, index); // above a heading: the end of the zone before it
                    zone = z;
                    index = 0;
                    break;
                case ToolbarZone:
                    // An empty zone's drop area.
                    if (y < top + c.ActualHeight) return (zone, 0);
                    break;
                case string:
                    if (y < mid) return (zone, index);
                    index++;
                    break;
            }
        }
        return (zone, index);
    }
}
