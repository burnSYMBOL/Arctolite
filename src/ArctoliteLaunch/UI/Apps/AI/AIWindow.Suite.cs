using System.Globalization;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI.Apps.AI.Suite;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Arctolite AI and the rest of the suite: what the window does with "url:", "file:", "image:", "translate:",
/// "text:", "briefing" and "voice"; a web page or pictures waiting for the next question; the morning briefing; and the
/// sheet with the suite's own settings (briefing, quick-ask bar, Spotlight answers, watched topics).
/// </summary>
internal sealed partial class AIWindow
{
    /// <summary>A page the next question is about (Browser's "Ask AI about this page"), consumed by the next ask.</summary>
    string? _suiteUrl;
    /// <summary>Pictures the next question is about (Photos, Camera, Files), consumed by the next ask.</summary>
    List<AIImage>? _suiteImages;
    readonly CancellationTokenSource _suiteCts = new();

    /// <summary>What another app sent while the window was locked: done once it's unlocked.</summary>
    Action? _afterUnlock;

    /// <summary>Locked (or about to lock as it opens): nothing another app sends is asked, opened or listened to yet.</summary>
    bool LockedForSuite => _locked || Prefs.LockEnabled && !IsLoaded;

    void HandleSuiteArgument(string raw)
    {
        if (LockedForSuite) { _afterUnlock = () => HandleSuiteArgument(raw); return; }
        var a = AIArgument.Parse(raw, SuiteLink.HandoffDir);
        _ = HandleSuiteArgumentAsync(a);
    }

    async Task HandleSuiteArgumentAsync(AIArgument a)
    {
        try
        {
            switch (a.Kind)
            {
                case AIArgumentKind.None:
                    FocusComposer();
                    return;
                case AIArgumentKind.Ask:
                    if (a.Value.Length == 0) { FocusComposer(); return; }
                    if (a.FromLink) { _input.Text = a.Value; FocusComposer(); return; } // an address (any web page can open one): the user sends it
                    AskNow(a.Value, fresh: true);
                    return;
                case AIArgumentKind.Url:
                case AIArgumentKind.Translate:
                    if (!IsWebUrl(a.Value)) { Toast("That isn't a web address Arctolite AI can read."); FocusComposer(); return; }
                    if (!Fresh()) return;
                    SetUrlChip(a.Value); // the composer's page chip (AIWindow.Chat.cs / Composer.cs)
                    if (a.Kind == AIArgumentKind.Translate) AskNow(a.TranslatePrompt(CultureInfo.CurrentUICulture.Parent.EnglishName is { Length: > 0 } lang && lang != "Invariant Language" ? lang : "English"), fresh: false);
                    else if (a.Instruction is { } i) AskNow(i, fresh: false);
                    else FocusComposer();
                    return;
                case AIArgumentKind.Image:
                case AIArgumentKind.File:
                case AIArgumentKind.Path:
                    await AttachFromArgument(a);
                    return;
                case AIArgumentKind.Text:
                    if (a.Value.Trim().Length == 0) { FocusComposer(); return; }
                    // The text is the subject: no web search, unless the instruction asks for it.
                    AskNow(a.TextPrompt(), fresh: true, web: false);
                    return;
                case AIArgumentKind.Briefing:
                    await ShowBriefing();
                    return;
                case AIArgumentKind.Voice:
                    StartVoice();
                    return;
                case AIArgumentKind.Conversation:
                    if (long.TryParse(a.Value, out var cid)) ShowConversation(cid);
                    return;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("AI argument: " + ex);
            Toast("That couldn't be opened: " + ex.Message);
        }
    }

    /// <summary>A new chat for what another app sent (unless an answer is being written: then it waits in the box).</summary>
    bool Fresh()
    {
        if (StillAnswering()) { Toast("Finish or stop the current answer first."); return false; } // follow-ups being written don't count
        NewChat();
        return true;
    }

    /// <summary>Asks now (or leaves the question in the box while an answer streams or before setup).</summary>
    void AskNow(string question, bool fresh, bool? web = null)
    {
        if (StillAnswering()) { _input.Text = question; FocusComposer(); return; }
        if (fresh) NewChat();
        if (!_engine.IsInstalled) { _input.Text = question; _input.Box.CaretIndex = question.Length; return; }
        var keep = _web;
        if (web is { } w) _web = w;
        try { Send(question); }
        finally { _web = keep; }
    }

    static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? (u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host) : url;

    async Task AttachFromArgument(AIArgument a)
    {
        var path = a.Value;
        if (!File.Exists(path)) { Toast(Directory.Exists(path) ? "Folders can't be attached; pick files inside it." : "That file isn't there any more."); FocusComposer(); return; }
        if (!Fresh()) return;
        if (a.Kind == AIArgumentKind.Image || SuiteLink.IsImage(path))
        {
            // The composer's picture chips (scaled down, shown, removable; Composer.cs).
            if (!await AddImageFile(path)) { FocusComposer(); return; }
            Toast("Picture attached: " + Path.GetFileName(path));
        }
        else AttachFiles(new[] { path });
        if (a.Instruction is { } i) AskNow(i, fresh: false);
        else FocusComposer();
    }

    static AIImage? ReadImage(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length is 0 or > 25L * 1024 * 1024) return null;
            var mime = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".png" => "image/png", ".gif" => "image/gif", ".bmp" => "image/bmp", ".webp" => "image/webp",
                ".tif" or ".tiff" => "image/tiff", ".heic" or ".heif" => "image/heic", _ => "image/jpeg",
            };
            return new AIImage(path, File.ReadAllBytes(path), mime);
        }
        catch (Exception ex) { Log.Info("AI image: " + ex.Message); return null; }
    }

    /// <summary>Adds the waiting page or pictures to the question being asked (once; not to regenerated answers).</summary>
    AskOptions WithSuiteContext(AskOptions options, bool regenerate)
    {
        if (regenerate || _suiteUrl is null && _suiteImages is null) return options;
        var url = _suiteUrl;
        var images = _suiteImages;
        _suiteUrl = null;
        _suiteImages = null;
        Dispatcher.BeginInvoke(UpdatePlaceholder);
        return options with { Url = options.Url ?? url, Images = options.Images ?? images };
    }

    /// <summary>A new chat forgets a page or pictures that were waiting for a question.</summary>
    void ClearSuiteContext()
    {
        if (_suiteUrl is null && _suiteImages is null) return;
        _suiteUrl = null;
        _suiteImages = null;
        UpdatePlaceholder();
    }

    /// <summary>Called when the window has opened: shows the morning briefing if it's due and wasn't seen today.</summary>
    internal void SuiteOpened(bool hasArgument)
    {
        Closed += (_, _) => _suiteCts.Cancel();
        if (hasArgument) return;
        try
        {
            var s = SuiteSettings.Load(SuiteData.Default);
            if (Briefing.ShouldShowOnOpen(s, DateTime.Now)) _ = ShowBriefing();
        }
        catch (Exception ex) { Log.Warn("Briefing on open: " + ex.Message); }
    }

    /// <summary>Opens a stored conversation by its id (the quick-ask bar's "Open in Arctolite AI").</summary>
    internal async void ShowConversation(long id)
    {
        if (LockedForSuite) { _afterUnlock = () => ShowConversation(id); return; }
        try
        {
            var store = _engine.Store;
            var c = await Task.Run(() => store.Conversations().FirstOrDefault(x => x.Id == id));
            if (c is null) { Toast("That chat isn't there any more."); return; }
            await LoadConversation(c);
        }
        catch (Exception ex) { Log.Warn("Open chat: " + ex.Message); }
    }

    /// <summary>"voice": the voice chat mode.</summary>
    void StartVoice()
    {
        _ = StartVoiceChat();
    }

    // ───────── morning briefing ─────────

    /// <summary>Shows today's briefing in a new chat (built now if the launcher hasn't), summarised when the model can run.</summary>
    async Task ShowBriefing()
    {
        if (!Fresh()) return;
        var data = SuiteData.Default;
        var now = DateTime.Now;
        var today = Briefing.Day(now);
        var record = BriefingRecord.Load(data);
        BriefingFacts? facts = null;
        if (record?.Day != today)
        {
            facts = await Task.Run(() => Briefing.Gather(data, now));
            record = new BriefingRecord { Day = today, Facts = Briefing.Markdown(facts), Built = now };
            record.Save(data);
        }
        var turn = new ChatTurn { Question = "" };
        turn.Text.Append(record.Markdown);
        AddTurn(turn);
        SetSubtitle("Morning briefing");
        Render(turn);
        var s = SuiteSettings.Load(data);
        s.BriefingShown = today;
        s.Save(data);

        if (record.Summary is not null || !_engine.IsInstalled || _engine.SavingBattery) return;
        facts ??= await Task.Run(() => Briefing.Gather(data, now));
        if (facts.IsEmpty) return;
        var ct = _suiteCts.Token;
        turn.Streaming = true;
        turn.Step = "Writing your briefing…";
        Render(turn);
        var summary = new StringBuilder();
        try
        {
            if (_engine.Status.State is not (AIState.Ready or AIState.Busy)) await _engine.StartAsync(ct);
            var (system, user) = Briefing.Prompt(facts);
            await foreach (var piece in _engine.GenerateAsync(system, user, 260, ct).WithCancellation(ct))
            {
                summary.Append(piece);
                turn.Step = null;
                turn.Text.Clear();
                turn.Text.Append(summary).Append("\n\n---\n\n").Append(record.Facts);
                Render(turn);
            }
            if (summary.ToString().Trim().Length > 0) { record.Summary = summary.ToString().Trim(); record.Save(data); }
        }
        catch (OperationCanceledException) { }
        catch (NotSupportedException) { } // an engine without plain generation: the facts stay as they are
        catch (Exception ex) { Log.Warn("Briefing summary: " + ex.Message); }
        finally
        {
            turn.Streaming = false;
            turn.Step = null;
            if (record.Summary is null) { turn.Text.Clear(); turn.Text.Append(record.Facts); }
            if (IsLoaded) Render(turn);
        }
    }

    // ───────── the suite's settings ─────────

    static readonly (string Label, int Mods, int Key)[] QuickKeys =
    {
        ("Ctrl+Alt+A", 3, 0x41), ("Ctrl+Shift+Space", 6, 0x20), ("Win+Alt+Space", 9, 0x20), ("Ctrl+Alt+Space", 3, 0x20),
    };
    static readonly string[] BriefingTimes = { "06:30", "07:00", "07:30", "08:00", "08:30", "09:00" };

    async Task ShowSuiteSettings()
    {
        if (Sheets.IsOpen) return;
        var data = SuiteData.Default;
        var s = SuiteSettings.Load(data);
        var topics = TopicWatch.Load(data);
        bool topicsChanged = false;
        bool showBriefing = false;
        await Sheets.Show<bool?>(done =>
        {
            var body = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Your apps", "Arctolite AI can read your calendar, reminders, mail, notes and feeds on this PC when you ask about them. Nothing is changed until you tap Confirm."));

            StackPanel Section(string title, string? note = null)
            {
                var t = Ui.Text(title, 13, Theme.SubText, FontWeights.SemiBold);
                t.Margin = new Thickness(0, body.Children.Count == 0 ? 4 : 22, 0, 8);
                body.Children.Add(t);
                var card = new StackPanel();
                body.Children.Add(new Border { Child = card, Background = Theme.GlassFill, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 6, 16, 6) });
                if (note is not null) { var n = Ui.Text(note, 12.5, Theme.SubText, wrap: true); n.Margin = new Thickness(4, 6, 4, 0); body.Children.Add(n); }
                return card;
            }
            void Line(StackPanel card, string label, string? detail, FrameworkElement? control, bool below = false)
            {
                var g = new DockPanel { Margin = new Thickness(0, 8, 0, 8), MinHeight = 44 };
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(Ui.Text(label, 15, Theme.Text, wrap: true));
                if (detail is not null) { var d = Ui.Text(detail, 12.5, Theme.SubText, wrap: true); d.Margin = new Thickness(0, 3, 0, 0); text.Children.Add(d); }
                if (control is not null && !below) { control.VerticalAlignment = VerticalAlignment.Center; control.Margin = new Thickness(16, 0, 0, 0); DockPanel.SetDock(control, Dock.Right); g.Children.Add(control); }
                g.Children.Add(text);
                if (card.Children.Count > 0) card.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke });
                card.Children.Add(g);
                if (control is not null && below) { control.Margin = new Thickness(0, 0, 0, 10); card.Children.Add(control); }
            }
            ToggleSwitch Toggle(bool on, Action<bool> set) { var t = new ToggleSwitch(on); t.Toggled += v => set(v); return t; }

            var brief = Section("Morning briefing", "Weather at your place in Arctolite Weather, today's events, reminders due and the top stories of your feeds. Arctolite must be running at that time; otherwise you get it when you next open Arctolite AI.");
            Line(brief, "Morning briefing", "A notification when it's ready.", Toggle(s.BriefingEnabled, v => s.BriefingEnabled = v));
            int bt = Array.IndexOf(BriefingTimes, s.BriefingTime);
            var times = new ChoiceChips(BriefingTimes, bt < 0 ? 2 : bt);
            times.SelectionChanged += i => s.BriefingTime = BriefingTimes[i];
            Line(brief, "Time", null, times, below: true);
            var now = new GlassButton(Glyph.Smart, "Show today's briefing");
            now.Click += () => { showBriefing = true; done(true); };
            Line(brief, "Today", null, now);

            var quick = Section("Quick-ask bar", "A small bar at the top of the screen that answers right there. Ctrl+Alt+V asks about what's on the clipboard. Questions are kept in a chat called “Quick questions”.");
            Line(quick, "Quick-ask bar", null, Toggle(s.QuickAskEnabled, v => s.QuickAskEnabled = v));
            int sel = Array.FindIndex(QuickKeys, k => k.Mods == s.QuickAskModifiers && k.Key == s.QuickAskKey);
            var keys = new ChoiceChips(QuickKeys.Select(k => k.Label).ToList(), sel < 0 ? 0 : sel);
            keys.SelectionChanged += i => { s.QuickAskModifiers = QuickKeys[i].Mods; s.QuickAskKey = QuickKeys[i].Key; };
            Line(quick, "Shortcut", SuiteBackground.HotkeyProblem, keys, below: true);
            Line(quick, "Search the web", "For questions in the bar.", Toggle(s.QuickAskWebSearch, v => s.QuickAskWebSearch = v));

            var launcher = Section("Arctolite");
            Line(launcher, "Answers in search", "A short answer under “Ask Arctolite AI” when you type a question, only while the model is already loaded.", Toggle(s.SpotlightAnswers, v => s.SpotlightAnswers = v));
            Line(launcher, "Ask AI in every app", "A button in each Arctolite app's top bar that opens the quick-ask bar about what the app shows (this note, page, photo or e-mail). Nothing is sent until you ask.",
                Toggle(s.AskAIButton, v => { s.AskAIButton = v; Arctolite.UI.Apps.AppContexts.AskAIButton = v; }));

            var watch = Section("Watched topics", "Searched on the web on their schedule while Arctolite runs (not when offline or saving battery); you get a notification when new pages turn up.");
            Line(watch, "Watch topics", null, Toggle(s.WatchTopics, v => s.WatchTopics = v));
            var list = new StackPanel();
            void RenderTopics()
            {
                list.Children.Clear();
                foreach (var t in topics.ToList())
                {
                    var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                    var remove = new GlassButton(Glyph.Delete, null, circle: true, glyphSize: 14) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 };
                    remove.ToolTip = "Stop watching";
                    remove.Click += () => { topics.Remove(t); topicsChanged = true; RenderTopics(); };
                    DockPanel.SetDock(remove, Dock.Right);
                    row.Children.Add(remove);
                    var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    info.Children.Add(Ui.Text(t.Query, 15, Theme.Text, wrap: true));
                    var when = t.IntervalHours >= 168 ? "Weekly" : t.IntervalHours >= 24 ? "Daily" : $"Every {t.IntervalHours} hours";
                    var last = t.LastRunUtc is { } lr ? " · checked " + lr.ToLocalTime().ToString("ddd HH:mm", CultureInfo.CurrentCulture) : " · not checked yet";
                    info.Children.Add(Ui.Text(when + last + (t.LastProblem is { } p ? " · " + p : ""), 12.5, Theme.SubText, wrap: true));
                    row.Children.Add(info);
                    list.Children.Add(row);
                }
                if (topics.Count == 0) list.Children.Add(Ui.Text("No topics yet.", 13, Theme.SubText));
            }
            RenderTopics();
            Line(watch, "Topics", null, list, below: true);
            var add = new GlassTextBox("A topic to watch, like “Mars sample return”") { MinWidth = 260 };
            var every = new ChoiceChips(new[] { "Every 6 hours", "Daily", "Weekly" }, 1);
            var addButton = new GlassButton(Glyph.Add, "Watch");
            void AddTopic()
            {
                var q = add.Text.Trim();
                if (q.Length < 2) return;
                if (topics.Count >= TopicWatch.MaxTopics) { Toast($"Up to {TopicWatch.MaxTopics} topics."); return; }
                if (topics.Any(x => string.Equals(x.Query, q, StringComparison.CurrentCultureIgnoreCase))) return;
                topics.Add(new WatchedTopic { Query = q, IntervalHours = every.Selected switch { 0 => 6, 2 => 168, _ => 24 } });
                topicsChanged = true;
                add.Text = "";
                RenderTopics();
            }
            addButton.Click += AddTopic;
            add.Box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; AddTopic(); } };
            var adder = new StackPanel();
            adder.Children.Add(add);
            var addRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(addButton, Dock.Right);
            addRow.Children.Add(addButton);
            addRow.Children.Add(every);
            adder.Children.Add(addRow);
            Line(watch, "Add a topic", null, adder, below: true);

            var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(320, ActualHeight - 260), PanningMode = PanningMode.VerticalOnly };
            root.Children.Add(scroll);
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            root.Children.Add(SheetHost.Buttons(ok));
            return root;
        }, 620);
        s.Save(data);
        if (topicsChanged)
        {
            // Merge with what the background check saved meanwhile (its run times and seen pages).
            var saved = TopicWatch.Load(data).ToDictionary(t => t.Id);
            TopicWatch.Save(data, topics.Select(t => saved.TryGetValue(t.Id, out var x) ? x : t).ToList());
        }
        SuiteBackground.ApplySettings();
        if (showBriefing) await ShowBriefing();
    }
}
