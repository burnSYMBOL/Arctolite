using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Arctolite.Core.Apps.Edges;
using Arctolite.Platform;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Edges;

/// <summary>Edges › In apps: what handle gestures do in one app ("For this app…").</summary>
internal sealed partial class EdgesWindow
{
    /// <summary>The app whose gestures are shown ("app:reader", "exe:chrome").</summary>
    string? _appMatch;

    const string PickDefault = "__default", PickKeys = "__keys";

    void BuildApps()
    {
        var a = C.Apps;
        _page.Children.Add(Heading("In apps", "Edge gestures can do something else in one app: in Arctolite Reader a swipe turns the page, in Player it skips 10 seconds. Pick an app, then what each gesture does there; anything you leave alone does what the handle does everywhere. In other programs, gestures can press keys (Page Down, Alt+Left…)."));
        _page.Children.Add(Switch("Gestures for each app", "Off: handles do the same everywhere.", a.Enabled, v => { a.Enabled = v; Dispatcher.BeginInvoke(Rebuild); }));
        if (!a.Enabled) return;
        _page.Children.Add(Switch("Built-in gestures for Arctolite apps",
            "Reader: swipe in from the right for the next page, from the left for the previous one. Player, Music and Podcasts: swipe in to skip 10 seconds forward or back, a long swipe for the next or previous track. Photos: next and previous photo. Browser: back and forward.",
            a.BuiltIns, v => { a.BuiltIns = v; Dispatcher.BeginInvoke(Rebuild); }));

        _page.Children.Add(SubHeading("Apps"));
        var apps = new List<(string Match, string Name, bool Off)>();
        if (a.BuiltIns)
            foreach (var key in AppGestures.BuiltInApps)
            {
                var m = AppMatch.ForApp(key);
                var r = AppGestures.Find(a, m);
                apps.Add((m, r?.Name ?? AppGestures.BuiltIn(key)!.Name, false));
            }
        foreach (var r in a.Rules)
            if (!apps.Any(x => x.Match == r.Match)) apps.Add((r.Match, r.Name, !r.Enabled));
        if (_appMatch is not null && !apps.Any(x => x.Match == _appMatch)) _appMatch = null;
        var picker = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        foreach (var (match, name, off) in apps)
        {
            var m = match;
            var b = new GlassButton(m.StartsWith(AppMatch.AppPrefix, StringComparison.Ordinal) ? "" : "", name + (off ? " (off)" : "")) { Margin = new Thickness(0, 4, 8, 4) };
            b.SetAccent(m == _appMatch);
            if (m != _appMatch) b.SetForeground(P.Text);
            b.Click += () => { _appMatch = m == _appMatch ? null : m; Rebuild(); };
            picker.Children.Add(b);
        }
        picker.Children.Add(Button(Glyph.Add, "For this app…", ChooseApp, accent: apps.Count == 0));
        _page.Children.Add(picker);
        if (_appMatch is not null) BuildAppRule(_appMatch);
    }

    void BuildAppRule(string match)
    {
        var a = C.Apps;
        var rule = AppGestures.Find(a, match);
        var builtIn = a.BuiltIns && match.StartsWith(AppMatch.AppPrefix, StringComparison.Ordinal) ? AppGestures.BuiltIn(match[AppMatch.AppPrefix.Length..]) : null;
        string name = rule?.Name ?? builtIn?.Name ?? match;
        _page.Children.Add(SubHeading(name));
        if (rule is not null)
            _page.Children.Add(Switch("Your gestures for this app", builtIn is null ? "Off: the handles do what they do everywhere." : "Off: the built-in gestures again.", rule.Enabled, v => { rule.Enabled = v; Dispatcher.BeginInvoke(Rebuild); }));
        if (!match.StartsWith(AppMatch.AppPrefix, StringComparison.Ordinal))
            _page.Children.Add(Text("Tip: pick “Keys” actions (or type a shortcut) to control this program: Page Down to scroll a page, Alt+Left to go back, Ctrl+Tab for the next tab.", 13.5, sub: true, wrap: true));

        var sides = C.Handles.Where(h => h.Enabled).Select(h => h.Side).Distinct().OrderBy(s => s).ToList();
        if (sides.Count == 0) sides = new() { EdgeSide.Left, EdgeSide.Right };
        foreach (var side in sides)
        {
            var handle = C.Handles.FirstOrDefault(h => h.Enabled && h.Side == side);
            var label = Text($"{side} edge", 14, sub: true, weight: FontWeights.SemiBold);
            label.Margin = new Thickness(4, 12, 0, 6);
            _page.Children.Add(label);
            foreach (var g in SwipeClassifier.Mappable)
            {
                var gesture = g;
                var slot = AppGestures.Slot(side, g);
                var (key, source) = Effective(rule, builtIn, side, g);
                bool useHandle = key is null || key == AppActionKeys.HandleDefault;
                var shown = useHandle ? handle?.ActionFor(g) : key;
                string detail = useHandle ? "Same as everywhere" : source == AppGestureSource.User ? "Set for this app" : "Built in";
                _page.Children.Add(Row(SwipeClassifier.Describe(g, side), detail, ActionChip(shown), async () =>
                {
                    var extras = new List<(string, string, string)>
                    {
                        (PickDefault, "Same as everywhere (the handle's own action)", ""),
                        (PickKeys, "Type a keyboard shortcut…", ""),
                    };
                    var pick = await PickAction($"{name}: {SwipeClassifier.Describe(gesture, side)}", useHandle ? PickDefault : key, allowNone: false, extras);
                    if (pick is null) return;
                    if (pick == PickKeys)
                    {
                        var combo = await AskShortcut(key is not null && AppActionKeys.TryKeys(key, out var k) ? k.Text : "");
                        if (combo is null) return;
                        pick = AppActionKeys.Keys(combo);
                        EdgesAppActions.Ensure(pick);
                    }
                    var r = AppGestures.GetOrAdd(C.Apps, match, name);
                    r.Enabled = true;
                    bool builtInHasIt = builtIn is not null && (builtIn.Actions.ContainsKey(slot) || builtIn.Actions.ContainsKey(AppGestures.Slot(null, gesture)));
                    if (pick == PickDefault)
                    {
                        // Back to the handle: only needs saying when a built-in gesture would take over.
                        if (builtInHasIt) r.Actions[slot] = AppActionKeys.HandleDefault; else r.Actions.Remove(slot);
                    }
                    else r.Actions[slot] = pick;
                    EdgesApp.Save();
                    Rebuild();
                }));
            }
        }

        var tools = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        if (rule is not null && builtIn is not null && rule.Actions.Count > 0)
            tools.Children.Add(Button(Glyph.Undo, "Back to the built-in gestures", () => { rule.Actions.Clear(); EdgesApp.Save(); Rebuild(); }));
        if (rule is not null && builtIn is null)
            tools.Children.Add(Button(Glyph.Delete, "Remove this app", async () =>
            {
                if (!await Sheets.Confirm($"Remove “{name}”?", "Gestures in it go back to what the handles do everywhere.", "Remove", danger: true)) return;
                C.Apps.Rules.Remove(rule);
                _appMatch = null;
                EdgesApp.Save();
                Rebuild();
            }));
        if (tools.Children.Count > 0) _page.Children.Add(tools);
    }

    /// <summary>What a slot does in the app and where that comes from (side-specific first, then any side; yours, then built in).</summary>
    static (string? Key, AppGestureSource Source) Effective(AppGestureRule? rule, AppGestureRule? builtIn, EdgeSide side, EdgeGesture g)
    {
        string? Find(AppGestureRule? r)
        {
            if (r is null) return null;
            if (r.Actions.TryGetValue(AppGestures.Slot(side, g), out var v) && !string.IsNullOrWhiteSpace(v)) return v;
            if (r.Actions.TryGetValue(AppGestures.Slot(null, g), out v) && !string.IsNullOrWhiteSpace(v)) return v;
            return null;
        }
        if (rule is { Enabled: true } && Find(rule) is { } u) return (u, AppGestureSource.User);
        if (Find(builtIn) is { } b) return (b, AppGestureSource.BuiltIn);
        return (null, AppGestureSource.None);
    }

    /// <summary>"For this app…": an app that's open now, any Arctolite app, or a program by its exe name.</summary>
    async void ChooseApp()
    {
        var open = await Task.Run(OpenApps);
        var pick = await Sheets.Show<(string Match, string Name)?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("For this app…", "Pick an app; then choose what each gesture does in it."));
            var list = new StackPanel();
            void Section(string title)
            {
                var h = Text(title, 13, sub: true, weight: FontWeights.SemiBold);
                h.Margin = new Thickness(6, 12, 0, 4);
                list.Children.Add(h);
            }
            if (open.Count > 0)
            {
                Section("Open now");
                foreach (var (m, n) in open) { var mm = m; var nn = n; list.Children.Add(PickRow(null, n, "", false, () => done((mm, nn)), mm.StartsWith(AppMatch.AppPrefix, StringComparison.Ordinal) ? "" : "")); }
            }
            Section($"{Brand.Name} apps");
            foreach (var app in ArctoliteApps.All)
            {
                var m = AppMatch.ForApp(app.Key);
                var n = app.Name;
                list.Children.Add(PickRow("app:" + app.Key, n, "", false, () => done((m, n))));
            }
            root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var exeRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var exe = new GlassTextBox("Any program: its exe name, e.g. chrome.exe");
            var add = new GlassButton(Glyph.Add, "Add", accent: true) { Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(add, Dock.Right);
            exeRow.Children.Add(add);
            exeRow.Children.Add(exe);
            add.Click += () =>
            {
                if (AppMatch.Normalize(AppMatch.ForExe(exe.Text)) is { } m && exe.Text.Trim().Length > 0) done((m, MixerName(exe.Text)));
            };
            root.Children.Add(exeRow);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(cancel));
            return root;
        }, 600);
        if (pick is not { } p) return;
        AppGestures.GetOrAdd(C.Apps, p.Match, p.Name);
        _appMatch = AppMatch.Normalize(p.Match);
        EdgesApp.Save();
        Rebuild();
    }

    static string MixerName(string exe) => Core.Apps.Center.MixerLogic.Pretty(AppMatch.ExeName(exe) ?? exe);

    /// <summary>Apps with a window open now (Arctolite apps by their key, other programs by exe), each once.</summary>
    static List<(string Match, string Name)> OpenApps()
    {
        var list = new List<(string, string)>();
        var seen = new HashSet<string>();
        try
        {
            foreach (var w in WindowService.Enumerate())
            {
                string? match = null, name = null;
                if (w.ProcessId == Environment.ProcessId)
                {
                    var key = Application.Current.Dispatcher.Invoke(() => AppCommands.AppKeyOf(AppCommands.WindowFor(w.Handle)));
                    if (key is null) continue;
                    match = AppMatch.ForApp(key);
                    name = ArctoliteApps.All.FirstOrDefault(x => x.Key == key)?.Name ?? key;
                }
                else if (w.ExePath is { Length: > 0 } path)
                {
                    match = AppMatch.Normalize(path);
                    try { name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); } catch { }
                    if (string.IsNullOrWhiteSpace(name) || name.Length > 40) name = MixerName(path);
                }
                if (match is null || !seen.Add(match)) continue;
                list.Add((match, name!));
            }
        }
        catch (Exception ex) { Log.Info("Edges: open apps: " + ex.Message); }
        return list.OrderBy(x => x.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Asks for a keyboard shortcut ("Alt+Left", "Ctrl+Shift+Tab", "PageDown"); null when cancelled.</summary>
    Task<string?> AskShortcut(string current) => Sheets.Show<string>(done =>
    {
        var root = new StackPanel();
        root.Children.Add(SheetHost.Header("Keyboard shortcut", "Keys joined with +, like Alt+Left, Ctrl+Shift+Tab, PageDown, F5 or Space."));
        var box = new GlassTextBox("Alt+Left", current) { Margin = new Thickness(0, 10, 0, 6) };
        var error = Text("", 13, sub: true, wrap: true);
        root.Children.Add(box);
        root.Children.Add(error);
        var cancel = new GlassButton(null, "Cancel");
        cancel.Click += () => done(null);
        var ok = new GlassButton(null, "Use it", accent: true);
        ok.Click += () =>
        {
            if (KeyCombo.Parse(box.Text) is { } k) done(k.Text);
            else error.Text = "That isn't a shortcut Arctolite knows. Try Alt+Left or Ctrl+W.";
        };
        root.Children.Add(SheetHost.Buttons(cancel, ok));
        Dispatcher.BeginInvoke(() => box.Box.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        return root;
    }, 520);
}
