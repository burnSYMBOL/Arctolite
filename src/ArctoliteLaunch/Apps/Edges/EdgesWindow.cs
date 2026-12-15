using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Arctolite.Core.Apps.Edges;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Edges;

/// <summary>
/// The Arctolite Edges window: Edges (handles and what each swipe does, with a mini screen to drag them around),
/// Gestures, Assist, Orbit, and the pages other features add (keyboard, dictation, handwriting, recording). Every
/// change is saved straight away and the overlays follow, in this process or the other one.
/// </summary>
internal sealed partial class EdgesWindow : AppWindow
{
    readonly EdgesHubSettings _hs;
    readonly WrapPanel _tabs = new() { Margin = new Thickness(20, 0, 20, 6) };
    readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
    readonly StackPanel _page = new() { Margin = new Thickness(24, 6, 24, 40), MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Stretch };
    string _section = "edges";
    string? _handleId;

    static EdgesConfig C => EdgesApp.Config;

    public EdgesWindow() : base(EdgesApp.Info, LoadLook(), 1060, 840)
    {
        _hs = AppHost.Load<EdgesHubSettings>(EdgesApp.Info, "hub.json");
        AddAction("", "Import settings", Import);
        AddAction("", "Export settings", Export);
        AddAction(Glyph.More, "More", ShowMore);
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Body.RowDefinitions.Add(new RowDefinition());
        _scroll.Content = _page;
        Grid.SetRow(_scroll, 1);
        Body.Children.Add(_tabs);
        Body.Children.Add(_scroll);
        Rebuild();
        LookChanged += Rebuild;
        EdgesApp.ConfigReloaded += OnReloaded;
        EdgesService.StateChanged += OnReloaded;
        Closed += (_, _) => { EdgesApp.ConfigReloaded -= OnReloaded; EdgesService.StateChanged -= OnReloaded; };
    }

    static AppLook LoadLook() => AppHost.Load<EdgesHubSettings>(EdgesApp.Info, "hub.json").Look;

    void OnReloaded() => Dispatcher.BeginInvoke(Rebuild);

    void Rebuild()
    {
        double offset = _scroll.VerticalOffset;
        BuildTabs();
        _page.Children.Clear();
        switch (_section)
        {
            case "edges": BuildEdges(); break;
            case "gestures": BuildGestures(); break;
            case "assist": BuildAssist(); break;
            case "orbit": BuildOrbit(); break;
            case "apps": BuildApps(); break;
            case "help": BuildHelp(); break;
            default:
                var page = FeatureHub.Pages.FirstOrDefault(p => p.Key == _section);
                if (page is null) { _section = "edges"; BuildEdges(); break; }
                _page.Children.Add(Heading(page.Title, page.Blurb));
                try { _page.Children.Add(page.Build()); }
                catch (Exception ex) { _page.Children.Add(Text("This page couldn't be shown: " + ex.Message, 15, sub: true, wrap: true)); }
                break;
        }
        _scroll.ScrollToVerticalOffset(offset);
    }

    /// <summary>Shows one of the pages ("edges", "gestures", "assist", "orbit", "help" or a feature page's key).</summary>
    internal void ShowSection(string section) { if (section != _section) Go(section); }

    void Go(string section)
    {
        _section = section;
        _scroll.ScrollToTop();
        Rebuild();
    }

    void BuildTabs()
    {
        _tabs.Children.Clear();
        var items = new List<(string Key, string Glyph, string Title)>
        {
            ("edges", "", "Edges"), ("gestures", "", "Gestures"), ("assist", "", "Assist"), ("orbit", "", "Orbit"), ("apps", "\uE71D", "In apps"),
        };
        items.AddRange(FeatureHub.Pages.Select(p => (p.Key, p.Glyph, p.Title)));
        items.Add(("help", "", "Help"));
        foreach (var (key, glyph, title) in items)
        {
            var b = new GlassButton(glyph, title) { Margin = new Thickness(0, 4, 8, 4) };
            b.SetAccent(key == _section);
            if (key != _section) b.SetForeground(P.Text);
            b.Click += () => Go(key);
            _tabs.Children.Add(b);
        }
    }

    // ───────── building blocks ─────────

    FrameworkElement Heading(string title, string? blurb)
    {
        var s = new StackPanel { Margin = new Thickness(0, 14, 0, 8) };
        var t = Text(title, 24, weight: FontWeights.Bold);
        t.FontFamily = Theme.DisplayFont;
        s.Children.Add(t);
        if (!string.IsNullOrEmpty(blurb)) { var b = Text(blurb, 15, sub: true, wrap: true); b.Margin = new Thickness(0, 4, 0, 0); s.Children.Add(b); }
        return s;
    }

    FrameworkElement SubHeading(string title) { var t = Text(title, 17, weight: FontWeights.SemiBold); t.Margin = new Thickness(4, 18, 0, 6); return t; }

    /// <summary>A card row: title (and detail) on the left, a control on the right, the whole row tappable when <paramref name="tap"/> is set.</summary>
    FrameworkElement Row(string title, string? detail, UIElement? right, Action? tap = null, FrameworkElement? leading = null)
    {
        var g = new Grid { MinHeight = 56 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (leading is not null) { leading.Margin = new Thickness(0, 0, 14, 0); g.Children.Add(leading); }
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Text(title, 16, weight: FontWeights.SemiBold, wrap: true));
        if (!string.IsNullOrEmpty(detail)) { var d = Text(detail, 13.5, sub: true, wrap: true); d.Margin = new Thickness(0, 2, 0, 0); texts.Children.Add(d); }
        Grid.SetColumn(texts, 1);
        g.Children.Add(texts);
        if (right is not null) { Grid.SetColumn(right, 2); g.Children.Add(right); if (right is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; fe.Margin = new Thickness(12, 0, 0, 0); } }
        var card = Card(g, 16, new Thickness(16, 8, 14, 8));
        card.Margin = new Thickness(0, 0, 0, 8);
        if (tap is not null)
        {
            card.Cursor = Cursors.Hand;
            AutomationProperties.SetName(card, title);
            card.MouseLeftButtonUp += (_, e) => { if (e.StylusDevice is null || !TouchMoved) tap(); };
            card.MouseEnter += (_, _) => card.Background = P.CardHover;
            card.MouseLeave += (_, _) => card.Background = P.Card;
            card.PreviewTouchDown += (_, e) => { _touchStart = e.GetTouchPoint(this).Position; TouchMoved = false; };
            card.PreviewTouchMove += (_, e) => { if ((e.GetTouchPoint(this).Position - _touchStart).Length > 12) TouchMoved = true; };
        }
        return card;
    }

    Point _touchStart;
    bool TouchMoved;

    FrameworkElement Switch(string title, string? detail, bool on, Action<bool> set)
    {
        var t = new ToggleSwitch(on);
        AutomationProperties.SetName(t, title);
        t.Toggled += v => { set(v); EdgesApp.Save(); };
        return Row(title, detail, t);
    }

    FrameworkElement Slider(string title, double min, double max, double value, double step, Func<double, string> format, Action<double> set)
    {
        var label = Text(format(value), 14, sub: true);
        label.MinWidth = 64;
        label.TextAlignment = TextAlignment.Right;
        var s = new GlassSlider(min, max, value, step) { MinWidth = 240 };
        AutomationProperties.SetName(s, title);
        s.ValueChanged += v => { label.Text = format(v); set(v); EdgesApp.SaveSoon(); };
        s.Committed += _ => EdgesApp.Save();
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(s);
        right.Children.Add(label);
        return Row(title, null, right);
    }

    FrameworkElement Chips(string title, string? detail, IReadOnlyList<string> options, int selected, Action<int> pick)
    {
        var chips = new ChoiceChips(options, selected);
        chips.SelectionChanged += i => { pick(i); EdgesApp.Save(); Rebuild(); };
        foreach (var b in chips.Children.OfType<GlassButton>()) if (!b.IsAccent) b.SetForeground(P.Text);
        var s = new StackPanel();
        s.Children.Add(Text(title, 16, weight: FontWeights.SemiBold));
        if (detail is not null) s.Children.Add(Text(detail, 13.5, sub: true, wrap: true));
        chips.Margin = new Thickness(0, 6, 0, 0);
        s.Children.Add(chips);
        var card = Card(s, 16, new Thickness(16, 12, 14, 10));
        card.Margin = new Thickness(0, 0, 0, 8);
        return card;
    }

    GlassButton Button(string glyph, string text, Action act, bool accent = false)
    {
        var b = new GlassButton(glyph, text, accent: accent) { Margin = new Thickness(0, 4, 8, 4) };
        if (!accent) b.SetForeground(P.Text);
        b.Click += act;
        return b;
    }

    /// <summary>An action's icon and name for the right side of a row.</summary>
    FrameworkElement ActionChip(string? key)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal };
        if (!string.IsNullOrWhiteSpace(key))
        {
            var icon = EdgesUi.Icon(key, 18, P.Text);
            icon.Margin = new Thickness(0, 0, 8, 0);
            s.Children.Add(icon);
        }
        var t = Text(string.IsNullOrWhiteSpace(key) ? "Nothing" : EdgesUi.Name(key) + (EdgesUi.Action(key) is null ? " (not installed)" : ""), 15, sub: string.IsNullOrWhiteSpace(key));
        s.Children.Add(t);
        s.Children.Add(Ui.Icon("", 12, P.SubText));
        ((FrameworkElement)s.Children[^1]).Margin = new Thickness(10, 0, 0, 0);
        return s;
    }

    // ───────── the action picker ─────────

    /// <summary>
    /// A big, searchable list of every action (apps, Windows, media, input, capture…) with icons. Returns the chosen
    /// key, "" for "Nothing", or null when cancelled.
    /// </summary>
    internal Task<string?> PickAction(string title, string? current, bool allowNone = true, IReadOnlyList<(string Key, string Name, string Glyph)>? extras = null)
    {
        return Sheets.Show<string>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header(title, "Search, or scroll through every action."));
            var search = new GlassTextBox("Search actions");
            search.Margin = new Thickness(0, 10, 0, 10);
            root.Children.Add(search);
            var list = new StackPanel();
            var scroll = new ScrollViewer { Content = list, MaxHeight = 470, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
            root.Children.Add(scroll);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(cancel));
            void Fill()
            {
                list.Children.Clear();
                var q = search.Text.Trim();
                if (allowNone && q.Length == 0) list.Children.Add(PickRow(null, "Nothing", "", current is null or "", () => done("")));
                if (extras is not null && q.Length == 0)
                    foreach (var (k, n, gl) in extras) { var key0 = k; list.Children.Add(PickRow(null, n, "", k == current, () => done(key0), gl)); }
                // Everything, even what can't run right now (Orbit while the other Arctolite app shows the handles,
                // dictation without a microphone): it's a setting, not a button.
                var all = SystemActions.All
                    .Select(a => (a, score: ActionSearch.Score(q, a.Name, a.Category, a.Key)))
                    .Where(x => x.score >= 0)
                    .ToList();
                var ordered = q.Length > 0
                    ? all.OrderByDescending(x => x.score).ThenBy(x => x.a.Name).Select(x => x.a)
                    : all.Select(x => x.a).OrderBy(a => CategoryOrder(a.Category)).ThenBy(a => a.Name);
                string? lastCat = null;
                foreach (var a in ordered)
                {
                    if (q.Length == 0 && a.Category != lastCat)
                    {
                        lastCat = a.Category;
                        var h = Text(a.Category, 13, sub: true, weight: FontWeights.SemiBold);
                        h.Margin = new Thickness(6, 12, 0, 4);
                        list.Children.Add(h);
                    }
                    var key = a.Key;
                    list.Children.Add(PickRow(key, a.Name, a.Category, key == current, () => done(key)));
                }
                if (list.Children.Count == 0) list.Children.Add(Text("No actions match.", 15, sub: true));
            }
            search.Box.TextChanged += (_, _) => Fill();
            Fill();
            return root;
        }, 600);
    }

    static int CategoryOrder(string c) => c switch { "Apps" => 0, "Windows" => 1, "System" => 2, "Input" => 3, "Capture" => 4, "Media" => 5, EdgesAppActions.CategoryInApps => 6, EdgesAppActions.CategoryKeys => 7, _ => 8 };

    FrameworkElement PickRow(string? key, string name, string category, bool selected, Action pick, string? glyph = null)
    {
        var g = new Grid { MinHeight = 52 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = key is null ? (FrameworkElement)Ui.Icon(glyph ?? "", 18, P.SubText) : EdgesUi.Icon(key, 20, P.Text);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        g.Children.Add(icon);
        var t = Text(name, 16);
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        if (selected) { var c = Ui.Icon(Glyph.Check, 16, P.AccentInk); Grid.SetColumn(c, 2); g.Children.Add(c); }
        var b = new GlassButton(null, null) { Child = g, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(6, 0, 12, 0) };
        b.SetRest(selected ? P.CardHover : Brushes.Transparent);
        AutomationProperties.SetName(b, name + (category.Length > 0 ? ", " + category : ""));
        b.Click += pick;
        return b;
    }

    // ───────── import, export, more ─────────

    void Export()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { FileName = "Arctolite Edges settings.json", Filter = "Settings (*.json)|*.json" };
        if (dlg.ShowDialog(this) != true) return;
        try { File.WriteAllText(dlg.FileName, EdgesConfigStore.Serialize(C)); Toast("Settings exported."); }
        catch (Exception ex) { Toast("Couldn't export: " + ex.Message); }
    }

    async void Import()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = "Settings (*.json)|*.json|All files|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        string json;
        try { json = File.ReadAllText(dlg.FileName); }
        catch (Exception ex) { Toast("Couldn't read it: " + ex.Message); return; }
        var notes = new List<string>();
        var c = EdgesConfigStore.Parse(json, notes);
        if (notes.Any(n => n.StartsWith("unreadable", StringComparison.Ordinal))) { Toast("That file isn't Arctolite Edges settings."); return; }
        if (!await Sheets.Confirm("Import these settings?", "Your handles, gestures, Assist and Orbit settings will be replaced.", "Import")) return;
        EdgesApp.Replace(c);
        Toast("Settings imported.");
    }

    void ShowMore()
    {
        var items = LookMenuItems(_hs.Look, l => { _hs.Look = l; AppHost.Save(EdgesApp.Info, _hs, "hub.json"); SetLook(l); });
        items.Add(new MenuItemSpec("", "-", null));
        items.Add(new MenuItemSpec("", "Reset everything…", async () =>
        {
            if (await Sheets.Confirm("Reset Arctolite Edges?", "Handles, gestures (including recorded ones), Assist and Orbit go back to how they started.", "Reset", danger: true))
                EdgesApp.Replace(EdgesConfig.CreateDefault());
        }, Danger: true));
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault());
    }
}
