using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI.Apps.AI.Suite;

namespace Arctolite.UI.Apps.AI;

/// <summary>The Tools sheet (built-in tools on/off, examples, home place) and "Search my files" (the library).</summary>
internal sealed partial class AIWindow
{
    // ───────── for the chat screen ─────────

    /// <summary>
    /// Hook: asks a question picked in a sheet (a tool's example). The chat screen sets this to ask it its own way;
    /// while it's null the question is simply sent.
    /// </summary>
    internal Action<string>? AskFromSheet { get; set; }

    void AskQuestionFromSheet(string question)
    {
        if (string.IsNullOrWhiteSpace(question)) return;
        if (AskFromSheet is { } ask) ask(question);
        else Send(question);
    }

    // ───────── tools ─────────

    /// <summary>The Tools sheet (More menu).</summary>
    internal Task ShowTools() => EditSettingsSheet("Tools", "Quick, exact answers the model uses when they fit: maths, time, weather, conversions and more. Type /name to use one directly.", BuildToolsSection, 720);

    void BuildToolsSection(StackPanel body, SettingsSession ss)
    {
        var s = ss.S;
        IReadOnlyList<IAITool> tools;
        try { tools = _engine.Tools; }
        catch (Exception ex) { Log.Warn("AI tools list: " + ex.Message); tools = Array.Empty<IAITool>(); }

        var master = SettingsSection(body, "Tools", s.Offline ? "Offline is on: tools that need the internet are skipped." : null);
        var groups = new StackPanel();
        SettingsLine(master, "Use built-in tools", "Off: every answer comes from the model (and web search) alone.", SettingsToggle(s.ToolsEnabled, v =>
        {
            s.ToolsEnabled = v;
            groups.Opacity = v ? 1 : 0.45;
        }));

        BuildHomePlace(body, s);

        if (tools.Count == 0)
        {
            body.Children.Add(SettingsNote("No tools are available in this version."));
            return;
        }
        var filter = new GlassTextBox("Find a tool", "", 14) { Margin = new Thickness(0, 22, 0, 0) };
        AutomationProperties.SetName(filter.Box, "Find a tool");
        body.Children.Add(filter);
        body.Children.Add(groups);
        groups.Opacity = s.ToolsEnabled ? 1 : 0.45;
        var debounce = new Debouncer(TimeSpan.FromMilliseconds(200));
        filter.Box.TextChanged += (_, _) => debounce.Run(() => Render(filter.Text));

        void Render(string query)
        {
            groups.Children.Clear();
            var shown = tools.Where(t => ToolSwitches.Matches(query, t.Key, t.Name, t.Description, t.Category, t.Example)).ToList();
            if (shown.Count == 0) { groups.Children.Add(SettingsNote($"No tool matches “{query.Trim()}”.")); return; }
            foreach (var category in ToolSwitches.OrderCategories(shown.Select(t => t.Category)))
            {
                var card = SettingsSection(groups, CategoryName(category));
                foreach (var t in shown.Where(t => string.Equals(t.Category, category, StringComparison.OrdinalIgnoreCase)).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    if (card.Children.Count > 0) card.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke });
                    card.Children.Add(ToolRow(t, ss));
                }
            }
        }
        Render("");
    }

    static string CategoryName(string category) => category switch
    {
        "Suite" => "Your apps",
        "Developer" => "For developers",
        _ => category,
    };

    FrameworkElement ToolRow(IAITool t, SettingsSession ss)
    {
        var s = ss.S;
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 8), MinHeight = 44 };
        var toggle = SettingsToggle(ToolSwitches.IsOn(t.Key, t.OnByDefault, s), v => ToolSwitches.Set(s, t.Key, t.OnByDefault, v));
        AutomationProperties.SetName(toggle, "Use " + t.Name);
        toggle.VerticalAlignment = VerticalAlignment.Top;
        toggle.Margin = new Thickness(16, 0, 0, 0);
        DockPanel.SetDock(toggle, Dock.Right);
        row.Children.Add(toggle);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new WrapPanel();
        var name = Ui.Text(t.Name, 15, Theme.Text, FontWeights.SemiBold);
        name.Margin = new Thickness(0, 0, 10, 4);
        name.VerticalAlignment = VerticalAlignment.Center;
        title.Children.Add(name);
        title.Children.Add(Badge(ToolSwitches.SlashCommand(t.Key), null));
        if (t.UsesInternet) title.Children.Add(Badge("Online", null, Glyph.Globe));
        if (!t.OnByDefault) title.Children.Add(Badge("Off unless you turn it on", null));
        text.Children.Add(title);
        if (!string.IsNullOrWhiteSpace(t.Description)) text.Children.Add(Ui.Text(t.Description, 13, Theme.SubText, wrap: true));
        if (!string.IsNullOrWhiteSpace(t.Example))
        {
            var example = t.Example.Trim();
            var tryIt = new GlassButton(Glyph.Play, "Try: " + example, glyphSize: 11) { HorizontalAlignment = HorizontalAlignment.Left, MinHeight = 44, Margin = new Thickness(0, 6, 0, 0) };
            tryIt.SetRest(Brushes.Transparent);
            tryIt.SetForeground(P.AccentText);
            AutomationProperties.SetName(tryIt, "Ask the example: " + example);
            tryIt.ToolTip = "Closes this and asks it";
            tryIt.Click += () =>
            {
                ss.AfterClose = () => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => AskQuestionFromSheet(example));
                ss.Close();
            };
            text.Children.Add(tryIt);
        }
        row.Children.Add(text);
        AutomationProperties.SetName(row, $"{t.Name}, {ToolSwitches.SlashCommand(t.Key)}{(t.UsesInternet ? ", uses the internet" : "")}. {t.Description}");
        return row;
    }

    /// <summary>The weather tool's home place: typed, or one of Arctolite Weather's places ("Name|lat|lon").</summary>
    void BuildHomePlace(StackPanel body, AISettings s)
    {
        var card = SettingsSection(body, "Home place", "Where “weather”, “sunrise” and similar questions look when you don't name a place.");
        bool setting = false;
        var box = new GlassTextBox("A town or city", HomePlaceText.Display(s.HomePlace), 14);
        AutomationProperties.SetName(box.Box, "Home place");
        box.Box.TextChanged += (_, _) => { if (!setting) s.HomePlace = box.Text.Trim(); };
        var places = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var stack = new StackPanel();
        stack.Children.Add(box);
        stack.Children.Add(places);
        SettingsLine(card, "Home place", null, stack, below: true);
        _ = LoadWeatherPlaces();

        async Task LoadWeatherPlaces()
        {
            List<Arctolite.Core.Apps.Weather.WeatherLocation> list;
            try { list = await Task.Run(() => SuiteData.Default.WeatherPlaces()); }
            catch (Exception ex) { Log.Warn("AI weather places: " + ex.Message); return; }
            if (list.Count == 0) return;
            var first = list[0];
            if (string.IsNullOrWhiteSpace(s.HomePlace))
            {
                // Filled by default from Arctolite Weather's place.
                s.HomePlace = HomePlaceText.Format(first.Name, first.Latitude, first.Longitude);
                setting = true;
                box.Text = first.Name;
                setting = false;
            }
            var label = Ui.Text("From Arctolite Weather:", 12.5, Theme.SubText);
            label.Margin = new Thickness(0, 0, 8, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            places.Children.Add(label);
            foreach (var p in list.Take(6))
            {
                var place = p;
                var b = new GlassButton(place.IsCurrent ? "" : null, place.IsCurrent ? "My location" : place.Name) { MinHeight = 44, Margin = new Thickness(0, 4, 8, 4) };
                AutomationProperties.SetName(b, "Use " + (place.IsCurrent ? "my location" : place.Name) + " as the home place");
                b.Click += () =>
                {
                    s.HomePlace = HomePlaceText.Format(place.Name, place.Latitude, place.Longitude);
                    setting = true;
                    box.Text = place.Name;
                    setting = false;
                };
                places.Children.Add(b);
            }
        }
    }

    // ───────── search my files ─────────

    CancellationTokenSource? _indexCts;
    (int Done, int Total)? _indexProgress;
    /// <summary>Redraws the open library page when indexing moves on.</summary>
    Action? _indexChanged;

    internal Task ShowLibrary() => EditSettingsSheet("Search my files", "Ask about the documents in your folders. They're read on this PC and never leave it.", BuildLibrarySection, 640);

    void BuildLibrarySection(StackPanel body, SettingsSession ss)
    {
        var s = ss.S;
        var card = SettingsSection(body, "Folders", "PDF, Word, Excel, text, Markdown, CSV and web pages are read (up to 5,000 files). Turn on “My files” in the question box to search them.");
        var list = new StackPanel();
        card.Children.Add(list);
        var countText = Ui.Text("", 14, Theme.Text, wrap: true);
        var meterFill = new ScaleTransform(0, 1);
        var meter = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Theme.Track, Margin = new Thickness(0, 10, 0, 6), Visibility = Visibility.Collapsed };
        meter.Child = new Border { CornerRadius = new CornerRadius(4), Background = Theme.AccentBrush, RenderTransform = meterFill, RenderTransformOrigin = new Point(0, 0.5) };
        var progressText = Ui.Text("", 13, Theme.SubText, wrap: true);
        AutomationProperties.SetLiveSetting(progressText, AutomationLiveSetting.Polite);
        var index = new GlassButton(Glyph.Refresh, "Index now", accent: true) { Margin = new Thickness(0, 0, 8, 0) };
        var stop = new GlassButton(Glyph.Close, "Stop");

        void RenderFolders()
        {
            list.Children.Clear();
            foreach (var f in s.LibraryFolders.ToList())
            {
                var folder = f;
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6), MinHeight = 44 };
                var remove = SmallButton(Glyph.Delete, null, "Stop searching " + folder);
                remove.Width = 44;
                remove.Click += () => { s.LibraryFolders.Remove(folder); RenderFolders(); };
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                var icon = Ui.Icon(Glyph.Folder, 16, P.AccentText);
                icon.Margin = new Thickness(0, 0, 12, 0);
                icon.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(Ui.Text(Path.GetFileName(folder.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : folder, 15, Theme.Text));
                var full = Ui.Text(folder, 12.5, Directory.Exists(folder) ? Theme.SubText : WarnBrush);
                full.TextTrimming = TextTrimming.CharacterEllipsis;
                if (!Directory.Exists(folder)) full.Text = folder + " (not found)";
                text.Children.Add(full);
                row.Children.Add(text);
                if (list.Children.Count > 0) list.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke });
                list.Children.Add(row);
            }
            if (s.LibraryFolders.Count == 0) list.Children.Add(new Border { Padding = new Thickness(0, 10, 0, 6), Child = Ui.Text("No folders yet.", 13.5, Theme.SubText) });
            var add = new GlassButton(Glyph.Add, "Add a folder…") { Margin = new Thickness(0, 8, 0, 8), HorizontalAlignment = HorizontalAlignment.Left };
            add.Click += () =>
            {
                var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "Choose a folder to search", Multiselect = true };
                if (dlg.ShowDialog(this) != true) return;
                foreach (var f in dlg.FolderNames)
                    if (!s.LibraryFolders.Contains(f, StringComparer.OrdinalIgnoreCase)) s.LibraryFolders.Add(f);
                RenderFolders();
            };
            list.Children.Add(add);
            UpdateIndex();
        }

        async void UpdateIndex()
        {
            bool running = _indexCts is not null;
            index.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
            stop.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            index.IsEnabled = s.LibraryFolders.Count > 0;
            index.Opacity = index.IsEnabled ? 1 : 0.5;
            meter.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            if (running && _indexProgress is { } p)
            {
                meterFill.ScaleX = p.Total > 0 ? Math.Clamp(p.Done / (double)p.Total, 0, 1) : 0;
                progressText.Text = p.Total > 0 ? $"Reading files: {p.Done:#,0} of {p.Total:#,0}" : "Looking for files…";
            }
            else progressText.Text = running ? "Looking for files…" : "";
            progressText.Visibility = progressText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            var n = await LibraryCountAsync();
            countText.Text = n is { } c ? (c == 1 ? "1 document is ready to search." : $"{c:#,0} documents are ready to search.") : "";
            countText.Visibility = countText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        index.Click += async () =>
        {
            await CommitSettings(ss); // the engine indexes the folders in its settings
            StartLibraryIndex(quiet: false);
        };
        stop.Click += () => _indexCts?.Cancel();

        var idx = SettingsSection(body, "Index", "New and changed files are picked up each time Arctolite AI opens.");
        var stack = new StackPanel();
        stack.Children.Add(countText);
        stack.Children.Add(meter);
        stack.Children.Add(progressText);
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(index);
        buttons.Children.Add(stop);
        stack.Children.Add(buttons);
        SettingsLine(idx, "Documents", null, stack, below: true);

        Action changed = UpdateIndex;
        _indexChanged = changed;
        body.Unloaded += (_, _) => { if (_indexChanged == changed) _indexChanged = null; };
        RenderFolders();
    }

    async Task<int?> LibraryCountAsync()
    {
        if (_engine.Store is not AIStore store) return null;
        try { return await Task.Run(store.LibraryCount); }
        catch (Exception ex) { Log.Warn("AI library count: " + ex.Message); return null; }
    }

    /// <summary>Indexes the library folders in the background (new and changed files only). Quiet: no toast at the end.</summary>
    async void StartLibraryIndex(bool quiet)
    {
        if (_indexCts is not null || AIApp.Settings.LibraryFolders.Count == 0) return;
        var cts = _indexCts = new CancellationTokenSource();
        _indexProgress = null;
        _indexChanged?.Invoke();
        var progress = new Progress<(int Done, int Total)>(p => { _indexProgress = p; _indexChanged?.Invoke(); });
        try
        {
            await _engine.IndexLibraryAsync(progress, cts.Token);
            if (!quiet && await LibraryCountAsync() is { } n) Toast(n == 1 ? "1 document is ready to search" : $"{n:#,0} documents are ready to search");
        }
        catch (OperationCanceledException) { if (!quiet) Toast("Indexing stopped. Files read so far can be searched."); }
        catch (Exception ex)
        {
            Log.Warn("AI library index: " + ex);
            if (!quiet) Toast("Indexing didn't finish: " + ex.Message);
        }
        finally
        {
            if (_indexCts == cts) _indexCts = null;
            cts.Dispose();
            _indexProgress = null;
            _indexChanged?.Invoke();
        }
    }
}
