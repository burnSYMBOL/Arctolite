using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Discovery;
using Arctolite.Core.Models;
using Arctolite.ViewModels;

namespace Arctolite.UI;

/// <summary>
/// The App Library (like iOS 14): the page after the last Home page (3.10). 3.9: one page of smart folders (Productivity,
/// Internet, Communication, Media, Games …) holding every app found in the Start menu (yours and all users'), on the
/// desktop (yours and the public one), on the taskbar and among installed programs (App Paths, Store packages), each
/// listed once (<see cref="AppDedupe"/>). The folder cards are sized so they fill exactly one page
/// (<see cref="Arctolite.Core.Layout.LibraryFolderGrid"/>); each shows as many big icons as fit (tap to open the app)
/// and a cluster of small ones (tap, or tap the card, to open the whole folder, which scrolls). The search field at the
/// top lists every app A–Z. Hidden apps have a card of their own that asks to unlock first. Chips under the search
/// field switch to one list sorted A–Z, by most used or by recently added, and filter to Arctolite's apps or Windows
/// apps (remembered in the settings). Settings › Layout › Home › "Show App Library page" removes the page.
/// <para>Touch input is driven by the Home view (so swiping back to the pages works anywhere): it calls
/// <see cref="TapAt"/>, <see cref="HoldAt"/> and <see cref="ScrollBy"/>; the search field and buttons take their own input.</para>
/// </summary>
public sealed class AppLibraryView : Grid
{
    /// <summary>What a tap or hold on part of the library does.</summary>
    sealed record Hit(Action? Tap, string? AppId);

    readonly LauncherViewModel _vm;
    readonly GlassTextBox _searchBox = new("App Library");
    readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.None, Focusable = false };
    readonly StackPanel _content = new() { Margin = new Thickness(0, 6, 0, 60) };
    readonly GlassButton _back = new(Glyph.Back, "App Library") { HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
    readonly Dictionary<string, List<Image>> _images = new(StringComparer.OrdinalIgnoreCase);
    readonly WrapPanel _chips = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
    readonly List<(GlassButton Button, Func<bool> On)> _chipButtons = new();
    readonly StackPanel _head = new();
    List<AppEntry>? _apps;     // this rebuild's apps (de-duplicated, filtered)
    string? _folder;           // a category opened from its cluster
    bool _showHidden;          // the hidden apps (after unlocking)
    bool _dirty = true;
    FrameworkElement? _pressed;

    /// <summary>Open an app.</summary>
    public event Action<string>? AppActivated;
    /// <summary>Touch and hold (or right-click) an app: its menu, at this rectangle in the library.</summary>
    public event Action<string, FrameworkElement>? AppContextRequested;
    /// <summary>The Hidden card was tapped: unlock, then call <see cref="ShowHidden"/>.</summary>
    public event Action? HiddenRequested;

    public AppLibraryView(LauncherViewModel vm)
    {
        _vm = vm;
        Background = Brushes.Transparent;
        ClipToBounds = true;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        _searchBox.MaxWidth = 560;
        _searchBox.Margin = new Thickness(0, 4, 0, 14);
        _searchBox.Box.TextChanged += (_, _) => { _folder = null; _showHidden = false; Rebuild(); };
        BuildChips();
        _searchBox.Box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _searchBox.Text.Length > 0) { _searchBox.Text = ""; e.Handled = true; }
            else if (e.Key == Key.Enter && FirstListedApp is { } id) { e.Handled = true; AppActivated?.Invoke(id); }
        };
        _head.Children.Add(_searchBox);
        _head.Children.Add(_chips);
        Children.Add(_head);
        var body = new StackPanel();
        body.Children.Add(_back);
        body.Children.Add(_content);
        _scroll.Content = body;
        SetRow(_scroll, 1);
        Children.Add(_scroll);
        _back.Click += () => { _folder = null; _showHidden = false; Rebuild(); };
        AutomationProperties.SetName(this, "App Library");
        _vm.Icons.IconReady += id =>
        {
            if (!_images.TryGetValue(id, out var list) || _vm.Library.Get(id) is not { } app) return;
            var src = _vm.Icons.Get(app, _vm.Library.DisplayName(app));
            foreach (var img in list) img.Source = src;
        };
        _vm.Library.Changed += Invalidate;
        // The folders fill the page below the header, so a new header height (chips wrapping) redraws them too.
        _head.SizeChanged += (s, e) => { if (Math.Abs(e.PreviousSize.Height - e.NewSize.Height) > 4) Invalidate(); };
        // The folders fill the page, so a new height redraws them too.
        SizeChanged += (s, e) => { if (Math.Abs(e.PreviousSize.Width - e.NewSize.Width) > 8 || Math.Abs(e.PreviousSize.Height - e.NewSize.Height) > 8) Invalidate(); };
    }

    /// <summary>The library page is the one showing (set by the Home view): changes redraw it straight away.</summary>
    public bool Active { get; set; }

    /// <summary>About to be seen (a swipe towards it): draw it if anything changed.</summary>
    public void EnsureFresh()
    {
        Arctolite.Services.StartupWork.RunNow("app library scan"); // 3.18 review: opened before the deferred scan's turn
        if (_dirty) Rebuild();
    }

    /// <summary>Back to the folders (and an empty search) — when the library is left.</summary>
    public void Reset()
    {
        bool changed = _folder is not null || _showHidden || _searchBox.Text.Length > 0;
        _folder = null; _showHidden = false;
        if (_searchBox.Text.Length > 0) _searchBox.Text = "";
        _scroll.ScrollToTop();
        if (changed) Rebuild();
    }

    /// <summary>Apps changed (hidden, renamed, new icon): redraw next time it's seen.</summary>
    public void Invalidate() { _dirty = true; if (Active) Rebuild(); }

    /// <summary>After unlocking: the hidden apps, like a folder.</summary>
    public void ShowHidden() { _showHidden = true; _folder = null; Rebuild(); }

    // ───────── input from the Home view ─────────

    /// <summary>True for parts that take their own input (the search field, the Back button).</summary>
    public bool IsInteractive(object source)
    {
        for (var d = source as DependencyObject; d is not null && d != this; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d == _searchBox || d == _back || d == _chips) return true;
        return false;
    }

    FrameworkElement? HitAt(Point p)
    {
        if (InputHitTest(p) is not DependencyObject d) return null;
        for (; d is not null && d != this; d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement { Tag: Hit } fe) return fe;
        return null;
    }

    /// <summary>A finger went down: the icon under it shrinks a little.</summary>
    public void PressAt(Point p)
    {
        Release();
        _pressed = HitAt(p);
        if (_pressed is null) return;
        _pressed.RenderTransformOrigin = new Point(0.5, 0.5);
        _pressed.RenderTransform = new ScaleTransform(0.92, 0.92);
    }

    public void Release()
    {
        if (_pressed is not null) _pressed.RenderTransform = null;
        _pressed = null;
    }

    public void TapAt(Point p)
    {
        Release();
        if (HitAt(p) is { Tag: Hit h } fe)
        {
            if (h.Tap is not null) h.Tap();
            else if (h.AppId is not null) AppActivated?.Invoke(h.AppId);
            Ui.Announce(fe, AutomationProperties.GetName(fe));
        }
        else if (Keyboard.FocusedElement == _searchBox.Box) Keyboard.ClearFocus();
    }

    /// <summary>Touch and hold or right-click: the app's menu. True when there was an app there.</summary>
    public bool HoldAt(Point p)
    {
        Release();
        if (HitAt(p) is not { Tag: Hit { AppId: { } id } } fe) return false;
        AppContextRequested?.Invoke(id, fe);
        return true;
    }

    public void ScrollBy(double dy) => _scroll.ScrollToVerticalOffset(Math.Clamp(_scroll.VerticalOffset + dy, 0, _scroll.ScrollableHeight));

    // ───────── content ─────────

    /// <summary>
    /// Every app the library shows: all found apps (Start menu, desktop, taskbar, installed programs — library-only
    /// ones too), not hidden, each once (<see cref="AppDedupe"/>), through the filter chip.
    /// </summary>
    List<AppEntry> Apps() => _apps ??= Dedupe(_vm.Library.SearchableApps()).Where(e => LibrarySort.Passes(Item(e), View.Filter)).ToList();

    List<AppEntry> Dedupe(IEnumerable<AppEntry> apps)
    {
        var list = apps.ToList();
        var byId = list.ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase);
        var (kept, _) = AppDedupe.Merge(list.Select(e => new DedupeItem(e.Id, _vm.Library.DisplayName(e), e.ExecutablePath, e.Arguments, Aumid(e),
            e.IsCustom ? "Custom" : e.Source, Protected: Arctolite.Services.ArctoliteApps.Describe(e.Id) is not null)));
        return kept.Select(k => byId[k.Id]).ToList();
    }

    /// <summary>The app's AppUserModelID when it has one: a Store app's, or a Win32 Apps-folder entry named by its id rather than a path.</summary>
    static string? Aumid(AppEntry e) =>
        e.Kind == EntryKind.ShellApp && e.Target.Length > 0 && !e.Target.Contains('\\') && !e.Target.Contains(':') ? e.Target : null;

    // ───────── sort and filter chips ─────────

    Core.Settings.LibraryViewSettings View => _vm.Data.Settings.Library ??= new();

    LibraryItem Item(AppEntry e)
    {
        var o = _vm.Data.User.Find(e.Id);
        return new LibraryItem(e.Id, _vm.Library.DisplayName(e), Arctolite.Services.ArctoliteApps.Describe(e.Id) is not null,
            o?.LaunchCount ?? 0, o?.LastLaunched, o?.FirstSeen ?? e.InstalledAt);
    }

    /// <summary>Two groups of big chips: how to list (folders, A–Z, most used, recently added) and which apps.</summary>
    void BuildChips()
    {
        _chips.Children.Clear();
        _chipButtons.Clear();
        foreach (var o in Enum.GetValues<LibraryOrder>())
            Chip(LibrarySort.Label(o), () => View.Order == o, () => View.Order = o);
        _chips.Children.Add(new Border { Width = 1, Height = 28, Margin = new Thickness(10, 0, 10, 0), Background = Theme.GlassStroke, VerticalAlignment = VerticalAlignment.Center });
        foreach (var f in Enum.GetValues<LibraryFilter>())
            Chip(LibrarySort.Label(f), () => View.Filter == f, () => View.Filter = f);
        RefreshChips();
    }

    void Chip(string text, Func<bool> on, Action pick)
    {
        var b = new GlassButton(null, text) { Margin = new Thickness(4), MinHeight = Math.Max(44, Theme.MinTarget) };
        b.Click += () =>
        {
            pick();
            _folder = null; _showHidden = false;
            _vm.Data.SaveSettingsQuietly();
            RefreshChips();
            Rebuild();
            _scroll.ScrollToTop();
        };
        _chips.Children.Add(b);
        _chipButtons.Add((b, on));
    }

    void RefreshChips()
    {
        foreach (var (b, on) in _chipButtons)
        {
            bool selected = on();
            if (b.IsAccent != selected) b.SetAccent(selected);
            AutomationProperties.SetItemStatus(b, selected ? "Selected" : "");
        }
    }

    List<AppEntry> HiddenApps() => _vm.Data.User.Apps.Where(kv => kv.Value.Hidden).Select(kv => _vm.Library.Get(kv.Key)).OfType<AppEntry>().ToList();

    string CategoryOf(AppEntry e)
    {
        var o = _vm.Data.User.Find(e.Id);
        return LibraryCategories.Of(_vm.Library.DisplayName(e), e.Category, e.Publisher, e.ExecutablePath ?? e.InstallPath ?? e.Target, o?.Category, e.Source,
            e.Description, e.StartMenuFolder);
    }

    /// <summary>Most used first, then A–Z: what shows big on a folder card.</summary>
    IEnumerable<AppEntry> ByUse(IEnumerable<AppEntry> apps) => apps
        .OrderByDescending(a => _vm.Data.User.Find(a.Id)?.LaunchCount ?? 0)
        .ThenByDescending(a => _vm.Data.User.Find(a.Id)?.LastLaunched ?? DateTime.MinValue)
        .ThenBy(a => _vm.Library.DisplayName(a), StringComparer.CurrentCultureIgnoreCase);

    string? FirstListedApp { get; set; }

    public void Rebuild()
    {
        _dirty = false;
        _apps = null;
        _content.Children.Clear();
        _content.Margin = new Thickness(0, 6, 0, 60);
        _images.Clear();
        FirstListedApp = null;
        double w = Math.Max(320, ActualWidth > 0 ? ActualWidth : 900);
        var q = _searchBox.Text.Trim();
        _back.Visibility = _folder is not null || _showHidden ? Visibility.Visible : Visibility.Collapsed;
        if (q.Length > 0) { BuildList(Apps().Where(a => Matches(a, q)).ToList(), w, q); return; }
        if (_showHidden) { BuildFolder("Hidden", HiddenApps(), w); return; }
        if (_folder is not null) { BuildFolder(_folder, Apps().Where(a => CategoryOf(a) == _folder).ToList(), w); return; }
        if (View.Order != LibraryOrder.Categories)
        {
            // One list in the chosen order.
            var apps = Apps().ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
            var sorted = LibrarySort.Apply(apps.Values.Select(Item), View.Order, LibraryFilter.All).Select(i => apps[i.Id]).ToList();
            BuildFolder(LibrarySort.Label(View.Order), sorted, w, keepOrder: true);
            return;
        }
        BuildCards(w);
    }

    bool Matches(AppEntry a, string q)
    {
        var name = _vm.Library.DisplayName(a);
        return name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || Core.Search.SearchIndex.Normalize(name).Contains(Core.Search.SearchIndex.Normalize(q), StringComparison.Ordinal)
            // "Arctolite Files" and the old "A-Files" find Files.
            || Arctolite.Services.ArctoliteApps.AliasesFor(a.Id).Any(x => x.Contains(q, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>The folders: one page, no scrolling. The cards share out the page between the header and the bottom.</summary>
    void BuildCards(double width)
    {
        var groups = Apps().GroupBy(CategoryOf).ToDictionary(g => g.Key, g => ByUse(g).ToList());
        var cards = new List<(string Title, Func<double, double, FrameworkElement> Make)>();
        foreach (var cat in LibraryCategories.Order.Concat(groups.Keys.Except(LibraryCategories.Order)))
        {
            if (!groups.TryGetValue(cat, out var apps) || apps.Count == 0) continue;
            var c = cat;
            cards.Add((c, (w, h) => Card(c, apps, w, h, () => { _folder = c; Rebuild(); _scroll.ScrollToTop(); })));
        }
        var hidden = View.Filter == LibraryFilter.All ? HiddenApps() : new List<AppEntry>();
        if (hidden.Count > 0) cards.Add(("Hidden", (w, h) => HiddenCard(hidden.Count, w, h)));
        if (cards.Count == 0)
        {
            var t = Ui.Text("Your apps appear here once they're found.", 16, Theme.SubText);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            _content.Children.Add(t);
            return;
        }
        // The page below the search field and chips, less a little room at the bottom.
        double headH = _head.ActualHeight > 0 ? _head.ActualHeight + _head.Margin.Top + _head.Margin.Bottom : 130;
        double height = Math.Max(240, (ActualHeight > 0 ? ActualHeight : 760) - headH - 6 - 14);
        double gap = Math.Clamp(Math.Min(width, height) * 0.03, 12, 26);
        double labelH = Math.Ceiling(14 * Theme.FontScale * 1.45) + 10;
        double side = Math.Clamp(width * 0.03, 8, 40);
        var (cols, rows, cw, ch) = Arctolite.Core.Layout.LibraryFolderGrid.Fit(cards.Count, width - 2 * side, height, gap, labelH);
        _content.Margin = new Thickness(0, 6, 0, 0);
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        for (int c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cw + (c < cols - 1 ? gap : 0)) });
        for (int r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ch + labelH + (r < rows - 1 ? gap : 0)) });
        for (int i = 0; i < cards.Count; i++)
        {
            var el = cards[i].Make(cw, ch);
            el.HorizontalAlignment = HorizontalAlignment.Left;
            el.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(el, i % cols); Grid.SetRow(el, i / cols);
            grid.Children.Add(el);
        }
        _content.Children.Add(grid);
    }

    /// <summary>
    /// A folder card: as many big icons as fit (they open their apps) and, when there are more apps, a cluster of four
    /// small ones in the last place (it opens the folder, as does the card itself and its name).
    /// </summary>
    FrameworkElement Card(string title, List<AppEntry> apps, double w, double h, Action open)
    {
        var outer = new StackPanel { Width = w };
        var glass = Ui.Glass(Math.Min(w, h) * 0.16, strong: false, shadow: false);
        glass.Background = Theme.HomeSurface;
        glass.Width = w; glass.Height = h;
        glass.Tag = new Hit(open, null);
        AutomationProperties.SetName(glass, $"{title}, {apps.Count} app{(apps.Count == 1 ? "" : "s")}");
        var (ic, ir) = Arctolite.Core.Layout.LibraryFolderGrid.Inner(w, h);
        double pad = Math.Min(w, h) * 0.07;
        double cell = Math.Max(8, Math.Min((w - pad * (ic + 1)) / ic, (h - pad * (ir + 1)) / ir));
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (int c = 0; c < ic; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cell + pad) });
        for (int r = 0; r < ir; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(cell + pad) });
        int slots = ic * ir;
        bool cluster = apps.Count > slots;
        int big = cluster ? slots - 1 : apps.Count;
        for (int i = 0; i < big; i++)
        {
            var icon = AppIcon(apps[i], cell);
            icon.Margin = new Thickness(pad / 2);
            SetRow(icon, i / ic); SetColumn(icon, i % ic);
            grid.Children.Add(icon);
        }
        if (cluster)
        {
            var mini = new UniformGrid4(cell);
            foreach (var a in apps.Skip(big).Take(4)) mini.Add(Img(a, cell * 0.44));
            mini.Margin = new Thickness(pad / 2);
            mini.Tag = new Hit(open, null);
            AutomationProperties.SetName(mini, $"{title}: all {apps.Count} apps");
            SetRow(mini, ir - 1); SetColumn(mini, ic - 1);
            grid.Children.Add(mini);
        }
        glass.Child = grid;
        outer.Children.Add(glass);
        var label = Ui.Text(title, 14, Theme.Label, FontWeights.SemiBold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.Margin = new Thickness(0, 8, 0, 0);
        label.Tag = new Hit(open, null);
        outer.Children.Add(label);
        return outer;
    }

    FrameworkElement HiddenCard(int count, double w, double h)
    {
        var outer = new StackPanel { Width = w };
        var glass = Ui.Glass(Math.Min(w, h) * 0.16, strong: false, shadow: false);
        glass.Background = Theme.HomeSurface;
        glass.Width = w; glass.Height = h;
        var inner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var lockIcon = Ui.Icon(Glyph.Lock, Math.Min(w, h) * 0.22);
        lockIcon.HorizontalAlignment = HorizontalAlignment.Center;
        inner.Children.Add(lockIcon);
        var n = Ui.Text($"{count} app{(count == 1 ? "" : "s")}", 13, Theme.SubText);
        n.HorizontalAlignment = HorizontalAlignment.Center;
        n.Margin = new Thickness(0, 10, 0, 0);
        inner.Children.Add(n);
        glass.Child = inner;
        glass.Tag = new Hit(() => HiddenRequested?.Invoke(), null);
        AutomationProperties.SetName(glass, $"Hidden apps, {count}. Unlock to see them.");
        outer.Children.Add(glass);
        var label = Ui.Text("Hidden", 14, Theme.Label, FontWeights.SemiBold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.Margin = new Thickness(0, 8, 0, 0);
        outer.Children.Add(label);
        return outer;
    }

    /// <summary>An opened folder (or the hidden apps): every app in it as a big icon with its name.</summary>
    void BuildFolder(string title, List<AppEntry> apps, double width, bool keepOrder = false)
    {
        var head = Ui.Text(title, 28, Theme.Text, FontWeights.SemiBold);
        head.FontFamily = Theme.DisplayFont;
        head.Margin = new Thickness(6, 0, 0, 14);
        _content.Children.Add(head);
        double icon = Math.Clamp(_vm.Data.Settings.Layout.IconSize * 0.85, 56, 110);
        double tile = Math.Max(icon * 1.35, Theme.MinTarget);
        var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Width = Math.Floor(width / (tile + 12)) * (tile + 12) };
        foreach (var a in keepOrder ? apps : apps.OrderBy(a => _vm.Library.DisplayName(a), StringComparer.CurrentCultureIgnoreCase).ToList())
        {
            var sp = new StackPanel { Width = tile, Margin = new Thickness(6, 6, 6, 14), Background = Brushes.Transparent };
            var (frame, ring) = Framed(Img(a, icon), icon);
            frame.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(frame);
            var name = Ui.Text(_vm.Library.DisplayName(a), 13, Theme.Label);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.TextAlignment = TextAlignment.Center;
            name.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(name);
            if (_vm.Library.NeedsArctoliteTag(a.Id))
            {
                var tag = Ui.Text("Arctolite", 10.5, Theme.SubText);
                tag.TextAlignment = TextAlignment.Center;
                sp.Children.Add(tag);
            }
            sp.Tag = new Hit(null, a.Id);
            Selectable(sp, ring);
            AutomationProperties.SetName(sp, _vm.Library.DisplayName(a));
            wrap.Children.Add(sp);
            FirstListedApp ??= a.Id;
        }
        if (apps.Count == 0)
        {
            var t = Ui.Text("Nothing here.", 16, Theme.SubText);
            t.Margin = new Thickness(6, 0, 0, 0);
            _content.Children.Add(t);
        }
        _content.Children.Add(wrap);
    }

    /// <summary>Search: every matching app A–Z in big rows, with letter headings.</summary>
    void BuildList(List<AppEntry> apps, double width, string q)
    {
        var list = new StackPanel { MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Center, Width = Math.Min(640, width - 20) };
        char? letter = null;
        foreach (var a in apps.OrderBy(a => _vm.Library.DisplayName(a), StringComparer.CurrentCultureIgnoreCase))
        {
            var name = _vm.Library.DisplayName(a);
            char first = name.Length > 0 && char.IsLetter(name[0]) ? char.ToUpper(name[0], CultureInfo.CurrentCulture) : '#';
            if (first != letter)
            {
                letter = first;
                var h = Ui.Text(first.ToString(), 14, Theme.SubText, FontWeights.SemiBold);
                h.Margin = new Thickness(8, 12, 0, 4);
                list.Children.Add(h);
            }
            var row = new DockPanel { MinHeight = Math.Max(58, Theme.MinTarget), Background = Brushes.Transparent, Margin = new Thickness(0, 1, 0, 1) };
            var (img, rowRing) = Framed(Img(a, 44), 44);
            img.Margin = new Thickness(8, 6, 14, 6);
            DockPanel.SetDock(img, Dock.Left);
            row.Children.Add(img);
            var t = Ui.Text(name, 17, Theme.Text);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            if (_vm.Library.NeedsArctoliteTag(a.Id))
            {
                // Same name as another app here ("Photos"): a quiet "Arctolite" under it tells them apart.
                var both = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                t.VerticalAlignment = VerticalAlignment.Top;
                both.Children.Add(t);
                both.Children.Add(Ui.Text("Arctolite", 12.5, Theme.SubText));
                row.Children.Add(both);
            }
            else row.Children.Add(t);
            row.Tag = new Hit(null, a.Id);
            Selectable(row, rowRing);
            AutomationProperties.SetName(row, name);
            list.Children.Add(row);
            list.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke, Margin = new Thickness(66, 0, 0, 0), IsHitTestVisible = false });
            FirstListedApp ??= a.Id;
        }
        if (apps.Count == 0)
        {
            var none = Ui.Text($"No apps match “{q}”", 16, Theme.SubText);
            none.HorizontalAlignment = HorizontalAlignment.Center;
            none.Margin = new Thickness(0, 30, 0, 0);
            list.Children.Add(none);
        }
        _content.Children.Add(list);
    }

    /// <summary>A big icon on a card that opens its app.</summary>
    FrameworkElement AppIcon(AppEntry a, double size)
    {
        var (frame, ring) = Framed(Img(a, size), size);
        frame.Tag = new Hit(null, a.Id);
        Selectable(frame, ring);
        AutomationProperties.SetName(frame, _vm.Library.DisplayName(a) + (_vm.Library.NeedsArctoliteTag(a.Id) ? " (Arctolite)" : ""));
        return frame;
    }

    /// <summary>
    /// 3.15: an app's icon in a frame with its selection highlight behind it (Settings › Appearance › Selected app
    /// highlight; the island's glow by default), shown while its tile has keyboard focus.
    /// </summary>
    (Grid Frame, SelectionRing Ring) Framed(Image img, double size)
    {
        double r = Math.Clamp(_vm.Data.Settings.Layout.IconCornerRadius * size / 96, 0, size / 2);
        var ring = new SelectionRing { Radius = r };
        var frame = new Grid { Width = size, Height = size, Background = Brushes.Transparent };
        frame.Children.Add(ring);
        img.HorizontalAlignment = HorizontalAlignment.Stretch;
        img.VerticalAlignment = VerticalAlignment.Stretch;
        frame.Children.Add(img);
        return (frame, ring);
    }

    /// <summary>A tile you can reach with Tab: its highlight shows while focused, Enter or Space opens it, the menu key shows its menu.</summary>
    void Selectable(FrameworkElement host, SelectionRing ring)
    {
        host.Focusable = true;
        host.FocusVisualStyle = null;
        host.IsKeyboardFocusedChanged += (_, e) => ring.IsOn = (bool)e.NewValue;
        host.KeyDown += (_, e) =>
        {
            if (host.Tag is not Hit h) return;
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                if (h.Tap is not null) h.Tap();
                else if (h.AppId is not null) AppActivated?.Invoke(h.AppId);
            }
            else if (h.AppId is { } id && (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)))
            {
                e.Handled = true;
                AppContextRequested?.Invoke(id, host);
            }
        };
    }

    Image Img(AppEntry a, double size)
    {
        var img = new Image { Width = size, Height = size, Stretch = Stretch.Uniform, Source = _vm.Icons.Get(a, _vm.Library.DisplayName(a)) };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        if (!_images.TryGetValue(a.Id, out var list)) _images[a.Id] = list = new List<Image>();
        list.Add(img);
        return img;
    }

    /// <summary>Four small icons in a square (the folder's "more" cluster).</summary>
    sealed class UniformGrid4 : System.Windows.Controls.Primitives.UniformGrid
    {
        public UniformGrid4(double size) { Rows = 2; Columns = 2; Width = Height = size; Background = Brushes.Transparent; }
        public void Add(FrameworkElement e) { e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Center; Children.Add(e); }
    }
}
