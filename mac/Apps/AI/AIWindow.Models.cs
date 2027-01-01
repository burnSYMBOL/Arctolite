using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Models: the chip in the top bar, the Models sheet (download, use, delete, vision, licences, your own .gguf) and
/// the Performance &amp; battery settings with the speed test.
/// </summary>
internal sealed partial class AIWindow
{
    // ───────── for the chat screen ─────────

    /// <summary>Raised after the model (or its thinking switch) changed, on the UI thread.</summary>
    internal event Action? ModelChanged;

    /// <summary>The model in use can think first when asked (Qwen3 1.7B): show the thinking toggle.</summary>
    internal bool ThinkingAvailable => CurrentModelInfo is { Thinking: ThinkingSupport.Optional };

    /// <summary>Thinking is on for the model in use (always true for models that always think). Setting it saves and applies.</summary>
    internal bool ThinkingOn
    {
        get => CurrentModelInfo is { } m && (m.Thinking == ThinkingSupport.Always || m.Thinking == ThinkingSupport.Optional && AIApp.Settings.Thinking);
        set
        {
            if (!ThinkingAvailable || AIApp.Settings.Thinking == value) return;
            var ss = NewSession();
            ss.S.Thinking = value;
            _ = CommitSettings(ss);
        }
    }

    /// <summary>The catalog model in use (null when a custom .gguf is).</summary>
    static AIModelInfo? CurrentModelInfo => string.IsNullOrWhiteSpace(AIApp.Settings.CustomModelPath) ? ModelCatalog.Find(AIApp.Settings.ModelKey) ?? ModelCatalog.Default : null;

    static string CurrentModelName => CurrentModelInfo?.Name ?? Path.GetFileNameWithoutExtension(AIApp.Settings.CustomModelPath);

    static readonly Lazy<long> _ram = new(() => SystemUsage.Memory().Total);
    static long TotalRam => _ram.Value;

    /// <summary>Apple Silicon's graphics share the Mac's memory: none of its own.</summary>
    internal const long DedicatedVram = 0;

    // ───────── the chip in the top bar ─────────

    GlassButton? _modelChip;

    /// <summary>Adds the model chip to the top bar (called by BuildActions, again when the look changes).</summary>
    void AddModelChip()
    {
        _modelChip = new GlassButton("", "", glyphSize: 14) { MinHeight = 30, Height = 30, MaxWidth = 220, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(14, 0, 12, 0) };
        _modelChip.SetRest(P.Card);
        _modelChip.BorderBrush = P.Line;
        _modelChip.SetForeground(P.Text);
        _modelChip.Click += () => ModelMenu(_modelChip);
        Actions.Children.Add(_modelChip);
        UpdateModelChip();
    }

    void UpdateModelChip()
    {
        if (_modelChip is null) return;
        var name = CurrentModelName;
        bool thinking = ThinkingAvailable && ThinkingOn;
        _modelChip.Text = name + (thinking ? " · thinks" : "");
        _modelChip.Visibility = ActualWidth is > 0 and < 640 ? Visibility.Collapsed : Visibility.Visible;
        _modelChip.ToolTip = "Model: " + name + (thinking ? " (thinks first)" : "") + ". Click to switch.";
        AutomationProperties.SetName(_modelChip, "Model: " + name + (thinking ? ", thinking on" : "") + ". Switch model");
    }

    void ModelMenu(FrameworkElement? anchor)
    {
        var items = new List<MenuItemSpec>();
        var current = CurrentModelInfo;
        foreach (var m in _engine.Models)
        {
            var model = m;
            bool installed = SafeInstalled(m.Key);
            if (!installed && m != current) continue;
            bool isCurrent = m == current;
            items.Add(new MenuItemSpec(isCurrent ? Glyph.Check : (m.Vision ? Glyph.Picture : ""), m.Name, isCurrent ? null : () => _ = UseModel(NewSession(), model, commitOwnSession: true),
                Hint: isCurrent ? "In use" : ModelCatalog.Fitness(m, TotalRam, DedicatedVram) is { Level: not ModelFitLevel.Recommended } f ? f.Label : m.Vision ? "Sees pictures" : null));
        }
        if (!string.IsNullOrWhiteSpace(AIApp.Settings.CustomModelPath))
            items.Add(new MenuItemSpec(Glyph.Check, CurrentModelName, null, Hint: "Your own model"));
        if (ThinkingAvailable)
        {
            items.Add(new MenuItemSpec("-", "-", null));
            items.Add(new MenuItemSpec("", ThinkingOn ? "Turn thinking off" : "Turn thinking on", () => ThinkingOn = !ThinkingOn, Hint: "Thinks step by step first: better, slower"));
        }
        items.Add(new MenuItemSpec("-", "-", null));
        items.Add(new MenuItemSpec(Glyph.Download, "Models…", () => _ = ShowModels(), Hint: "Download, switch, delete"));
        ShowMenu(items, anchor, "Model");
    }

    bool SafeInstalled(string key, bool vision = false)
    {
        try { return _engine.IsModelInstalled(key, vision); }
        catch (Exception ex) { Log.Warn("AI model installed: " + ex.Message); return false; }
    }

    // ───────── the Models sheet ─────────

    /// <summary>The Models sheet (top-bar chip, More menu).</summary>
    internal Task ShowModels() => EditSettingsSheet("Models", "Every model runs on this Mac. Bigger ones answer better but slower and need more memory.", BuildModelsSection, 720);

    /// <summary>A download that goes on while the sheet is closed.</summary>
    sealed class ModelDownload
    {
        public CancellationTokenSource Cts { get; } = new();
        public DownloadProgress? Last { get; set; }
        public Action<DownloadProgress>? Listener { get; set; }
        public bool Cancelling { get; set; }
    }

    readonly Dictionary<string, ModelDownload> _modelDownloads = new();
    /// <summary>The Models sheet shows every model (false: just the ones you have, see <see cref="ModelShortList"/>).</summary>
    bool _allModelsShown;
    /// <summary>Redraws the open Models page (downloads finishing).</summary>
    Action? _redrawModels;

    void BuildModelsSection(StackPanel body, SettingsSession ss)
    {
        var host = new StackPanel();
        body.Children.Add(host);
        void Redraw()
        {
            host.Children.Clear();
            RenderModels(host, ss, Redraw);
        }
        _redrawModels = Redraw;
        // The model chosen elsewhere meanwhile (a toast's "Use it", the chip): show it as the one in use.
        void OnModelChanged() => Dispatcher.BeginInvoke(() =>
        {
            if (_redrawModels != Redraw) return;
            ss.S.ModelKey = AIApp.Settings.ModelKey;
            ss.S.CustomModelPath = AIApp.Settings.CustomModelPath;
            Redraw();
        });
        ModelChanged += OnModelChanged;
        host.Unloaded += (_, _) => { if (_redrawModels == Redraw) _redrawModels = null; ModelChanged -= OnModelChanged; };
        Redraw();
    }

    void RenderModels(StackPanel body, SettingsSession ss, Action redraw)
    {
        var s = ss.S;
        long ram = TotalRam;
        bool custom = !string.IsNullOrWhiteSpace(s.CustomModelPath);
        var inUse = custom ? null : ModelCatalog.Find(s.ModelKey) ?? ModelCatalog.Default;

        long vram = DedicatedVram;
        var recommended = ModelCatalog.Recommended(ram, vram).OrderByDescending(m => m.Key == MacEngine.ModelKey).ToList(); // the one the app is made for first
        var pcText = $"This Mac has {Bytes(ram)} of memory" + ".";

        // Collapsed (the start): only Gemma 3 1B plus the models in use, downloaded or downloading, so nobody has to
        // scroll past 50-odd models; "Show all models (N)" opens the full lists below.
        int total = _engine.Models.Count;
        GlassButton Expander()
        {
            var b = new GlassButton(_allModelsShown ? "\uE70E" : "\uE70D", ModelShortList.ExpanderText(_allModelsShown, total), glyphSize: 12)
            {
                MinHeight = 38, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0),
            };
            AutomationProperties.SetName(b, _allModelsShown ? "Show fewer models: just the ones you have" : $"Show all {total} models");
            b.Click += () => { _allModelsShown = !_allModelsShown; redraw(); };
            return b;
        }
        if (!_allModelsShown)
        {
            var mine = ModelShortList.Visible(_engine.Models, m => m.Key, expanded: false, query: null, selectedKey: inUse?.Key, defaultKey: MacEngine.ModelKey,
                keep: k => k == MacEngine.ModelKey || FoundModels.Is(k) || _modelDownloads.ContainsKey(k) || SafeInstalled(k));
            var shortList = SettingsSection(body, "Models", pcText + " Gemma 4 E4B is the one to have. Show all models to try others; the tags say how each runs here.");
            foreach (var m in mine)
            {
                if (shortList.Children.Count > 0) shortList.Children.Add(new Border { Height = 1, Background = Skin.GlassStroke });
                shortList.Children.Add(ModelCard(m, m == inUse, ss, ram, redraw, recommendedHere: recommended.Contains(m)));
            }
            shortList.Children.Add(Expander());
        }
        else RenderAllModels(body, ss, redraw, inUse, recommended, ram, vram, pcText, Expander);

        // Thinking (models where it's optional)
        if (inUse is { Thinking: ThinkingSupport.Optional })
        {
            var think = SettingsSection(body, "Thinking");
            SettingsLine(think, "Think before answering", $"{inUse.Name} can reason step by step first: better at puzzles and maths, but slower. You can also switch it for each question.", SettingsToggle(s.Thinking, v => s.Thinking = v));
        }

        RenderFind(body, ss, redraw);
        RenderOwnModel(body, ss, redraw, ram);
    }

    /// <summary>The expanded Models sheet: recommended for this Mac, then every other model by family.</summary>
    void RenderAllModels(StackPanel body, SettingsSession ss, Action redraw, AIModelInfo? inUse, IReadOnlyList<AIModelInfo> recommended, long ram, long vram, string pcText, Func<GlassButton> expander)
    {
        // Recommended for this Mac.
        var top = SettingsSection(body, "Recommended for this Mac", pcText + " Recommended models fit comfortably and answer at a good speed here.");
        foreach (var m in recommended)
        {
            if (top.Children.Count > 0) top.Children.Add(new Border { Height = 1, Background = Skin.GlassStroke });
            top.Children.Add(ModelCard(m, m == inUse, ss, ram, redraw, recommendedHere: true));
        }
        if (recommended.Count == 0) top.Children.Add(Line("None of the models fits this Mac comfortably; the smallest ones below may still work.", Skin.SubText));

        // Every other model by family. Large, chat-only and limited (no tools) ones only when asked for, or when they're
        // already downloaded or in use (ModelCatalog.ShownInList).
        FrameworkElement ShowRow(string label, string detail, bool on, Action<bool> set)
        {
            var row = new DockPanel { Margin = new Thickness(0, 14, 0, 0), MinHeight = 32 };
            var toggle = SettingsToggle(on, v => { set(v); AIApp.SavePrefs(); redraw(); });
            AutomationProperties.SetName(toggle, label);
            toggle.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(toggle, Dock.Right);
            row.Children.Add(toggle);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            text.Children.Add(Ui.Text(label, 15, Skin.Text));
            text.Children.Add(Ui.Text(detail, 12.5, Skin.SubText, wrap: true));
            row.Children.Add(text);
            return row;
        }
        body.Children.Add(ShowRow("Show large models",
            "20B and bigger, or over 12 GB to download. They need a Mac with 24–48 GB of memory or more, but you can still download and use them.",
            Prefs.ShowLargeModels, v => Prefs.ShowLargeModels = v));
        body.Children.Add(ShowRow("Show chat-only and limited models",
            "Small or older models that can't use web results or Arctolite AI's tools (weather, maths…) well. Fine for chat and rewording.",
            Prefs.ShowBasicModels, v => Prefs.ShowBasicModels = v));

        var showKinds = (Prefs.ShowLargeModels ? ModelListKinds.Large : ModelListKinds.None)
            | (Prefs.ShowBasicModels ? ModelListKinds.ChatOnly | ModelListKinds.Limited : ModelListKinds.None);
        var others = _engine.Models.Where(m => !recommended.Contains(m)).ToList();
        bool Shown(AIModelInfo m) => ModelCatalog.ShownInList(m, showKinds, ram, vram, m == inUse || SafeInstalled(m.Key));
        var hiddenModels = others.Where(m => !Shown(m)).ToList();
        int hiddenLarge = hiddenModels.Count(m => m.Large), hiddenBasic = hiddenModels.Count - hiddenLarge;
        string? hiddenNote = hiddenModels.Count == 0 ? null
            : $"{hiddenModels.Count} model{(hiddenModels.Count == 1 ? " is" : "s are")} hidden"
              + (hiddenLarge > 0 && hiddenBasic > 0 ? $" ({hiddenLarge} large, {hiddenBasic} chat-only or limited)"
                 : hiddenLarge > 0 ? " (large)" : " (chat-only or limited)")
              + "; switch on the options above to see " + (hiddenModels.Count == 1 ? "it." : "them.");
        var list = SettingsSection(body, "All models", hiddenNote);
        foreach (var family in others.Select(m => m.Family).Distinct())
        {
            var members = others.Where(m => m.Family == family && Shown(m)).OrderBy(m => m.RamBytes).ToList();
            if (members.Count == 0) continue;
            var head = Ui.Text(family.Length > 0 ? family : "Other", 13, Skin.SubText, FontWeights.SemiBold);
            head.Margin = new Thickness(0, list.Children.Count == 0 ? 8 : 14, 0, 0);
            AutomationProperties.SetHeadingLevel(head, 3);
            list.Children.Add(head);
            foreach (var m in members)
            {
                list.Children.Add(new Border { Height = 1, Background = Skin.GlassStroke });
                list.Children.Add(ModelCard(m, m == inUse, ss, ram, redraw));
            }
        }
        list.Children.Add(expander());
    }

    /// <summary>"Your own model": any GGUF file instead of the catalogue's.</summary>
    void RenderOwnModel(StackPanel body, SettingsSession ss, Action redraw, long ram)
    {
        var s = ss.S;
        bool custom = !string.IsNullOrWhiteSpace(s.CustomModelPath);
        // Your own model
        var own = SettingsSection(body, "Your own model", "Any chat model in GGUF format. Small ones (1–8 B) run best with 16 GB of memory.");
        var path = Ui.Text(custom ? s.CustomModelPath : "Not used", 13.5, custom ? Skin.Text : Skin.SubText, wrap: true);
        var warn = Ui.Text("", 12.5, WarnBrush, wrap: true);
        warn.Margin = new Thickness(0, 6, 0, 0);
        void Warn()
        {
            warn.Visibility = Visibility.Collapsed;
            if (string.IsNullOrWhiteSpace(s.CustomModelPath)) return;
            try
            {
                long size = new FileInfo(s.CustomModelPath).Length;
                long need = ModelFit.ForFile(size);
                warn.Text = ModelFit.Text(need, ram);
                warn.Foreground = ModelFit.Check(need, ram) == RamFit.Ok ? Skin.SubText : WarnBrush;
                warn.Visibility = Visibility.Visible;
            }
            catch (Exception) { warn.Text = "The file isn't there any more."; warn.Foreground = WarnBrush; warn.Visibility = Visibility.Visible; }
        }
        Warn();
        var choose = new GlassButton(Glyph.FolderOpen, custom ? "Choose another…" : "Choose a .gguf file…");
        var stop = new GlassButton(null, "Stop using it") { Margin = new Thickness(8, 0, 0, 0), Visibility = custom ? Visibility.Visible : Visibility.Collapsed };
        choose.Click += async () =>
        {
            if (await PickModel() is not { } p) return;
            s.CustomModelPath = p;
            await CommitSettings(ss);
            Toast("Now using " + Path.GetFileName(p));
            redraw();
        };
        stop.Click += async () =>
        {
            s.CustomModelPath = "";
            await CommitSettings(ss);
            Toast("Now using " + CurrentModelName);
            redraw();
        };
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(choose);
        buttons.Children.Add(stop);
        var stack = new StackPanel();
        stack.Children.Add(path);
        stack.Children.Add(warn);
        stack.Children.Add(buttons);
        SettingsLine(own, custom ? "In use instead of the models above" : "Model file", null, stack, below: true);
    }

    FrameworkElement ModelCard(AIModelInfo m, bool inUse, SettingsSession ss, long ram, Action redraw, bool recommendedHere = false)
    {
        var s = ss.S;
        bool installed = SafeInstalled(m.Key);
        bool visionInstalled = m.Vision && SafeInstalled(m.Key, vision: true);
        _modelDownloads.TryGetValue(m.Key, out var dl);

        var card = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
        AutomationProperties.SetName(card, m.Name + (inUse ? ", in use" : installed ? ", downloaded" : ""));

        // Name and badges
        var title = new WrapPanel();
        var name = Ui.Text(m.Name, 17, Skin.Text, FontWeights.SemiBold);
        name.Margin = new Thickness(0, 0, 10, 4);
        title.Children.Add(name);
        if (inUse) title.Children.Add(Badge("In use", Skin.AccentBrush));
        else if (installed) title.Children.Add(Badge("Downloaded", GoodBrush));
        // One colour-coded tag for this Mac (green / yellow / red), its reason on the card below.
        var fitness = ModelCatalog.Fitness(m, ram, DedicatedVram);
        var (fitFill, fitText, fitGlyph) = fitness.Level switch
        {
            ModelFitLevel.Recommended => (GoodBrush, (IBrush)Brushes.White, fitness.Label == "Recommended" ? Glyph.StarFill : null),
            ModelFitLevel.Caution => (CautionBrush, (IBrush)CautionTextBrush, (string?)null),
            _ => (BadBrush, (IBrush)Brushes.White, (string?)null),
        };
        title.Children.Add(Badge(fitness.Label, fitFill, fitGlyph, fitText));
        if (m.Large) title.Children.Add(Badge("Large", null));
        if (m.Vision) title.Children.Add(Badge("Sees pictures", null, Glyph.Picture));
        if (m.Thinking == ThinkingSupport.Always) title.Children.Add(Badge("Always thinks", null, ""));
        else if (m.Thinking == ThinkingSupport.Optional) title.Children.Add(Badge("Can think", null, ""));
        if (m.ChatOnly) title.Children.Add(Badge("Chat only", null));
        else if (m.Tools == ToolCalling.Good) title.Children.Add(Badge("Good with tools", null));
        card.Children.Add(title);

        card.Children.Add(Line(MacEngine.Say(m.Blurb), Skin.Text, 14));
        var why = Line(fitness.Label + ": " + MacEngine.Say(fitness.Reason), fitness.Level switch { ModelFitLevel.Recommended => Skin.SubText, ModelFitLevel.Caution => WarnBrush, _ => BadBrush });
        AutomationProperties.SetName(why, (fitness.Level == ModelFitLevel.NotRecommended ? "Warning: " : "") + why.Text);
        card.Children.Add(why);

        // Size and memory
        var fit = ModelFit.Check(m.RamBytes, ram);
        string parameters = m.ParamsB >= 1 ? $"{m.ParamsB:0.#}B" : $"{m.ParamsB * 1000:0}M";
        card.Children.Add(Line($"{m.Family} · {parameters} parameters · remembers up to {m.MaxContext / 1024}K tokens" + (m.ChatOnly ? " · too small to use web results and tools well" : ""), Skin.SubText));
        card.Children.Add(Line($"Download: {Bytes(m.File.Size)}" + (m.Projector is { } pj ? $" (+ {Bytes(pj.Size)} to see pictures)" : ""), Skin.SubText));
        var mem = Line(ModelFit.Text(m.RamBytes, ram), fit == RamFit.Ok ? Skin.SubText : WarnBrush);
        if (fit != RamFit.Ok) AutomationProperties.SetName(mem, "Warning: " + mem.Text);
        card.Children.Add(mem);
        if (installed)
        {
            long onDisk = 0;
            try { onDisk = _engine.ModelBytesOnDisk(m.Key); } catch (Exception ex) { Log.Warn("AI model size: " + ex.Message); }
            if (onDisk > 0) card.Children.Add(Line("On this Mac: " + Bytes(onDisk) + (m.Vision ? visionInstalled ? " (with pictures)" : " (without pictures)" : ""), Skin.SubText));
        }

        // Licence
        var licence = LinkLine("Licence: ", m.License, m.LicenseUrl, "", 12.5);
        card.Children.Add(licence);

        if (MacEngine.IsShared(m)) card.Children.Add(Line(installed ? "Shared with DiskBloom and Leafwright: one copy for all of them." : "Kept where DiskBloom and Leafwright look too, so it's downloaded only once.", Skin.SubText));

        // Vision part
        if (m.Vision)
        {
            var vrow = new DockPanel { Margin = new Thickness(0, 8, 0, 0), MinHeight = 32 };
            var vt = SettingsToggle(Prefs.IncludeVision, v => { Prefs.IncludeVision = v; AIApp.SavePrefs(); redraw(); });
            AutomationProperties.SetName(vt, "Include vision for " + m.Name);
            vt.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(vt, Dock.Right);
            vrow.Children.Add(vt);
            var vtext = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            vtext.Children.Add(Ui.Text("Include vision", 15, Skin.Text));
            vtext.Children.Add(Ui.Text($"Lets it look at pictures you attach ({Bytes(m.Projector!.Size)} more).", 12.5, Skin.SubText, wrap: true));
            vrow.Children.Add(vtext);
            card.Children.Add(vrow);
        }

        // Buttons, or the download's progress
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        card.Children.Add(actions);
        if (dl is not null)
        {
            var meter = new DownloadMeter { Margin = new Thickness(0, 10, 0, 4) };
            if (dl.Last is { } last) meter.Report(last); else meter.SetText("Starting the download…", "Resumes where it stopped if it's interrupted.");
            dl.Listener = p => meter.Report(p);
            card.Children.Insert(card.Children.Count - 1, meter);
            var pause = new GlassButton("", "Pause");
            var cancel = new GlassButton(Glyph.Close, "Cancel") { Margin = new Thickness(8, 0, 0, 0) };
            pause.Click += () => dl.Cts.Cancel();
            cancel.Click += () => { dl.Cancelling = true; dl.Cts.Cancel(); };
            actions.Children.Add(pause);
            actions.Children.Add(cancel);
            return card;
        }
        if (!installed)
        {
            long size = m.File.Size + (m.Vision && Prefs.IncludeVision ? m.Projector!.Size : 0);
            var download = new GlassButton(Glyph.Download, $"Download ({Bytes(size)})", accent: !s.Offline);
            if (s.Offline) { download.IsEnabled = false; download.Opacity = 0.5; download.ToolTip = "Offline is on (Settings › Web search)"; }
            download.Click += () => _ = DownloadModel(m, m.Vision && Prefs.IncludeVision, redraw);
            actions.Children.Add(download);
        }
        else
        {
            if (m.Vision && Prefs.IncludeVision && !visionInstalled)
            {
                var getVision = new GlassButton(Glyph.Download, $"Download vision ({Bytes(m.Projector!.Size)})") { Margin = new Thickness(0, 0, 8, 0) };
                getVision.Click += () => _ = DownloadModel(m, true, redraw);
                actions.Children.Add(getVision);
            }
            if (!inUse)
            {
                var use = new GlassButton(Glyph.Check, "Use", accent: true) { Margin = new Thickness(0, 0, 8, 0) };
                use.Click += async () => { await UseModel(ss, m, commitOwnSession: false); redraw(); };
                AutomationProperties.SetName(use, "Use " + m.Name);
                actions.Children.Add(use);
                var del = new GlassButton(Glyph.Delete, "Delete", danger: true);
                AutomationProperties.SetName(del, "Delete " + m.Name);
                del.Click += async () =>
                {
                    if (!await Sheets.Confirm($"Delete {m.Name}?", MacEngine.IsShared(m) ? "DiskBloom and Leafwright use this same file: their AI stops working too until it's downloaded again. It goes to the Trash, and its space is free once you empty that." : "Its files are removed from this Mac. You can download it again later.", "Delete", danger: true)) return;
                    bool ok = false;
                    try { ok = await Task.Run(() => _engine.DeleteModel(m.Key)); }
                    catch (Exception ex) { Log.Warn("AI delete model: " + ex.Message); }
                    if (ok && FoundModels.Is(m.Key)) FoundModels.Remove(m.Key);
                    Toast(ok ? m.Name + " deleted" : "It couldn't be deleted (it may be in use).");
                    redraw();
                };
                actions.Children.Add(del);
            }
        }
        return card;
    }

    static TextBlock Line(string text, Brush fg, double size = 13)
    {
        var t = Ui.Text(text, size, fg, wrap: true);
        t.Margin = new Thickness(0, 2, 0, 2);
        return t;
    }

    /// <summary>Yellow ("Might be slow", "Chat only") with dark text; red ("Not recommended"). </summary>
    static readonly SolidColorBrush CautionBrush = Frozen(Color.FromRgb(0xFF, 0xD6, 0x0A));
    static readonly SolidColorBrush CautionTextBrush = Frozen(Color.FromRgb(0x1C, 0x1C, 0x1E));
    static readonly SolidColorBrush BadBrush = Frozen(Color.FromRgb(0xFF, 0x45, 0x3A));

    static Border Badge(string text, Brush? fill, string? glyph = null, Brush? foreground = null)
    {
        var fg = foreground ?? (fill is null ? Skin.Text : ReferenceEquals(fill, Skin.AccentBrush) ? Skin.OnAccent : Brushes.White);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph is not null)
        {
            var i = Ui.Icon(glyph, 11, fg);
            i.Margin = new Thickness(0, 0, 5, 0);
            row.Children.Add(i);
        }
        row.Children.Add(Ui.Text(text, 11.5, fg, FontWeights.SemiBold));
        return new Border
        {
            Child = row, Background = fill ?? Skin.GlassFill, BorderBrush = Skin.GlassStroke, BorderThickness = new Thickness(fill is null ? 1 : 0),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 4), VerticalAlignment = VerticalAlignment.Center,
        };
    }

    /// <summary>Switches to a downloaded model: sets ModelKey (and stops using a custom file) and applies it.</summary>
    async Task UseModel(SettingsSession ss, AIModelInfo m, bool commitOwnSession)
    {
        if (!SafeInstalled(m.Key)) { Toast(m.Name + " isn't downloaded yet."); return; }
        ss.S.ModelKey = m.Key;
        ss.S.CustomModelPath = "";
        await CommitSettings(ss);
        Toast("Now using " + m.Name + (m.RamBytes > TotalRam - (2L << 30) ? ". It may not fit in this Mac's memory." : ""));
    }

    async Task DownloadModel(AIModelInfo m, bool vision, Action redraw)
    {
        if (_modelDownloads.ContainsKey(m.Key)) return;
        // Large, or more than this Mac can hold: say so once more (it still downloads if they want it).
        if (m.Large || ModelFit.Check(m.RamBytes, TotalRam) == RamFit.Short)
        {
            var why = ModelFit.Check(m.RamBytes, TotalRam) == RamFit.Short
                ? $"It needs about {Bytes(m.RamBytes)} of memory and this Mac has {Bytes(TotalRam)}, so it may not start, or answer very slowly."
                : $"It needs about {Bytes(m.RamBytes)} of memory and answers slowly on most Macs.";
            if (!await Sheets.Confirm($"Download {m.Name}?", $"{m.Name} is a {Bytes(m.DownloadBytes)} download. {why}", "Download")) return;
        }
        if (IsGemma(m) && !Prefs.GemmaTermsAccepted)
        {
            if (!await AcceptGemmaTerms(m)) return;
            Prefs.GemmaTermsAccepted = true;
            AIApp.SavePrefs();
        }
        var dl = new ModelDownload();
        _modelDownloads[m.Key] = dl;
        redraw();
        var progress = new Progress<DownloadProgress>(p => { dl.Last = p; dl.Listener?.Invoke(p); });
        try
        {
            await _engine.DownloadModelAsync(m.Key, vision, progress, dl.Cts.Token);
            _modelDownloads.Remove(m.Key);
            if (CurrentModelInfo?.Key == m.Key) { ModelChanged?.Invoke(); Toast(m.Name + " is ready."); }
            else Toast(m.Name + " is downloaded.", "Use it", () => _ = UseModel(NewSession(), m, commitOwnSession: true));
        }
        catch (OperationCanceledException)
        {
            _modelDownloads.Remove(m.Key);
            if (dl.Cancelling)
            {
                try { await Task.Run(() => _engine.DeletePartialDownload(m.Key)); } catch (Exception ex) { Log.Warn("AI cancel download: " + ex.Message); }
                if (FoundModels.Is(m.Key) && !SafeInstalled(m.Key)) FoundModels.Remove(m.Key);
                Toast("Download cancelled");
            }
            else Toast("Download paused. Download again to continue where it stopped.");
        }
        catch (NotSupportedException)
        {
            _modelDownloads.Remove(m.Key);
            Toast("This version can't download other models yet.");
        }
        catch (Exception ex)
        {
            _modelDownloads.Remove(m.Key);
            Log.Warn("AI model download: " + ex);
            Toast("The download didn't finish: " + ex.Message);
        }
        finally { dl.Cts.Dispose(); }
        (_redrawModels ?? redraw)();
    }

    static bool IsGemma(AIModelInfo m) => m.License.Contains("Gemma", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gemma's terms, shown and accepted before a Gemma model is downloaded (as in the first-run setup).</summary>
    async Task<bool> AcceptGemmaTerms(AIModelInfo m)
    {
        var r = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Gemma Terms of Use", $"{m.Name} is made by Google and comes with its own terms."));
            var terms = LinkLine("By downloading you agree to the ", "Gemma Terms of Use", m.LicenseUrl, " and Google's Gemma Prohibited Use Policy. Read them before you accept.", 14, Skin.Text);
            s.Children.Add(terms);
            var cancel = new GlassButton(null, "Cancel");
            var ok = new GlassButton(null, "Accept and download", accent: true);
            cancel.Click += () => done(false);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(cancel, ok));
            return s;
        }, 520);
        return r == true;
    }

    // ───────── performance & battery ─────────

    void BuildPerformanceSection(StackPanel body, SettingsSession ss)
    {
        var s = ss.S;
        long ram = TotalRam;
        var model = custom(s) ? null : ModelCatalog.Find(s.ModelKey) ?? ModelCatalog.Default;
        static bool custom(AISettings x) => !string.IsNullOrWhiteSpace(x.CustomModelPath);

        // Memory
        var mem = SettingsSection(body, "Memory");
        var ctxValues = new[] { 4096, 8192, 16384, 32768 };
        var ctxNote = Ui.Text("", 12.5, Skin.SubText, wrap: true);
        ctxNote.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetLiveSetting(ctxNote, AutomationLiveSetting.Polite);
        void CtxNote()
        {
            bool tooBig = ram > 0 && ram < 12L << 30 && s.ContextSize > 8192;
            ctxNote.Text = s.ContextSize switch
            {
                <= 4096 => "4K: least memory. Fine for short questions; long documents are read in parts.",
                > 16384 => "32K: whole reports and long chats. Takes the most memory.",
                > 8192 => "16K (recommended): room for a long chat, a document of 15 pages or so, and a full answer.",
                _ => "8K: five web sources and a full answer.",
            } + (tooBig ? " That's a lot for this Mac's memory with the model in use; other apps may slow down." : "");
            ctxNote.Foreground = tooBig ? WarnBrush : Skin.SubText;
        }
        CtxNote();
        var ctxStack = new StackPanel();
        ctxStack.Children.Add(SettingsChips(new[] { "4K", "8K", "16K", "32K" }, Nearest(ctxValues.Select(x => (double)x).ToArray(), s.ContextSize), i => { s.ContextSize = ctxValues[i]; CtxNote(); }));
        ctxStack.Children.Add(ctxNote);
        SettingsLine(mem, "Context size", "How much text the model can look at at once.", ctxStack, below: true);
        SettingsLine(mem, "Compact memory", "Keeps the model's working memory smaller, a little slower. For Macs with 8 GB.", SettingsToggle(s.CompactMemory, v => { s.CompactMemory = v; CtxNote(); }));
        // 3.18: "Free memory when the AI is idle" — After 2 / 5 / 15 / 30 min / Never (Never = keep the model loaded).
        var idleChips = SettingsChips(AIIdlePolicy.Labels, AIIdlePolicy.ChoiceIndex(s), i => AIIdlePolicy.Choose(s, AIIdlePolicy.Choices[i]));
        SettingsLine(mem, "Free memory when the AI is idle", "After this long without questions the model is unloaded and its memory freed. It loads again by itself when you type or ask (the first answer takes a moment longer)." + (s.LocalApi ? " Kept loaded while the local API is on." : ""), idleChips, below: true);
        SettingsLine(mem, "Load the model when Arctolite AI opens", "The first answer doesn't wait for it. Off: it loads when you first ask.", SettingsToggle(s.PreloadOnOpen, v => s.PreloadOnOpen = v));
        if (model?.Vision == true)
            SettingsLine(mem, "Keep vision loaded", $"Loads {model.Name}'s picture part with it, so the first picture is answered sooner (about {Bytes(model.Projector!.Size)} more memory).", SettingsToggle(s.KeepVisionLoaded, v => s.KeepVisionLoaded = v));

        // Speed
        var speed = SettingsSection(body, "Speed");
        SettingsLine(speed, "Fast mode", "Reads 3 web pages instead of more, and less of each. Quicker answers with web search.", SettingsToggle(s.FastMode, v => s.FastMode = v));
        // Battery
        var battery = SettingsSection(body, "Battery");
        var modes = new[] { BatteryMode.Off, BatteryMode.Auto, BatteryMode.Always };
        var saving = Ui.Text("", 12.5, GoodBrush, FontWeights.SemiBold);
        saving.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetLiveSetting(saving, AutomationLiveSetting.Polite);
        void Saving()
        {
            bool now = false;
            try { now = _engine.SavingBattery; } catch (Exception) { }
            saving.Text = now ? "● Saving battery now" : s.BatterySaver == BatteryMode.Off ? "" : "Not saving battery right now";
            saving.Foreground = now ? GoodBrush : Skin.SubText;
            saving.Visibility = saving.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        var batStack = new StackPanel();
        batStack.Children.Add(SettingsChips(new[] { "Off", "On battery", "Always" }, Array.IndexOf(modes, s.BatterySaver), i => { s.BatterySaver = modes[i]; Saving(); }));
        batStack.Children.Add(saving);
        Saving();
        SettingsLine(battery, "Battery saver", "Reads fewer web pages and doesn't suggest follow-up questions. “On battery” only while the Mac isn't plugged in.", batStack, below: true);

        // Speed test
        var test = SettingsSection(body, "Speed test", "Asks the model something short and measures how fast it reads and writes. It always runs on this Mac's graphics (Metal), which is fastest on Apple Silicon.");
        var results = new StackPanel();
        var run = new GlassButton(Glyph.Speed, "Test speed");
        var testStack = new StackPanel();
        testStack.Children.Add(run);
        testStack.Children.Add(results);
        run.Click += async () =>
        {
            if (!_engine.IsInstalled) { Toast("Set up Arctolite AI first."); return; }
            run.IsEnabled = false;
            run.Text = "Testing…";
            results.Children.Clear();
            results.Children.Add(Line("Testing… answers wait until it's done.", Skin.SubText));
            try
            {
                await CommitSettings(ss); // test what's chosen now
                var r = await _engine.BenchmarkAsync(CancellationToken.None);
                ShowBenchmark(results, r);
            }
            catch (Exception ex)
            {
                Log.Warn("AI benchmark: " + ex);
                results.Children.Clear();
                results.Children.Add(Line("The test didn't finish: " + ex.Message, WarnBrush));
            }
            finally { run.IsEnabled = true; run.Text = "Test again"; }
        };
        SettingsLine(test, "Test speed", null, testStack, below: true);
    }

    void ShowBenchmark(StackPanel results, IReadOnlyList<BenchmarkResult> r)
    {
        results.Children.Clear();
        if (r.Count == 0) { results.Children.Add(Line("Nothing to show: the model needs to be set up and loaded.", Skin.SubText)); return; }
        var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var w in new[] { 1.4, 1.0, 1.0 }) grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(w, GridUnitType.Star)));
        void Cell(string text, int row, int col, bool head = false, Brush? fg = null)
        {
            var t = Ui.Text(text, head ? 12.5 : 14, fg ?? (head ? Skin.SubText : Skin.Text), head ? FontWeights.SemiBold : FontWeights.Normal, wrap: true);
            t.Margin = new Thickness(0, 4, 8, 4);
            Grid.SetRow(t, row);
            Grid.SetColumn(t, col);
            grid.Children.Add(t);
        }
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Cell("Model", 0, 0, head: true);
        Cell("Reading (tokens/s)", 0, 1, head: true);
        Cell("Writing (tokens/s)", 0, 2, head: true);
        for (int i = 0; i < r.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var x = r[i];
            Cell(CurrentModelName, i + 1, 0);
            if (x.Error is not null) { var e = Ui.Text(x.Error, 13, WarnBrush, wrap: true); e.Margin = new Thickness(0, 4, 0, 4); Grid.SetRow(e, i + 1); Grid.SetColumn(e, 1); Grid.SetColumnSpan(e, 2); grid.Children.Add(e); continue; }
            Cell($"{x.PromptTokensPerSecond:0.0}", i + 1, 1);
            Cell($"{x.TokensPerSecond:0.0}", i + 1, 2);
        }
        AutomationProperties.SetName(grid, "Speed test results: " + string.Join("; ", r.Select(x => (x.Error ?? $"{x.TokensPerSecond:0.0} tokens per second writing"))));
        results.Children.Add(grid);

        if (r.FirstOrDefault(x => x.Error is null) is { } ok) results.Children.Add(Line($"That's about {ok.TokensPerSecond * 0.75 * 60:#,0} words a minute.", Skin.SubText));
    }
}
