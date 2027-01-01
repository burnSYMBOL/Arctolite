using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

// What comes from outside the window: the quick-ask bar and the menu bar item, and questions from other apps
// ("Ask Arctolite AI" in News and Bible, "arctolite-ai:" addresses). None of it is ever asked by itself.
internal sealed partial class AIWindow
{
    internal bool IsLocked => _locked || Prefs.LockEnabled && !_opened;
    internal void LockForChecks() => LockNow(ask: false);
    internal void WhenOpen(Action act) => WhenUnlocked(act);
    internal void HistoryChanged() { if (!_sheetsCts.IsCancellationRequested) RefreshHistory(); }

    void InitQuick()
    {
        Opened += (_, _) => { QuickAsk.Apply(); if (QuickAsk.Trouble is { } t) Toast(t, "Change…", () => _ = ShowSettings("quick")); };
        Closing += (_, e) =>
        {
            if (e.CloseReason is not (WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) && Prefs is { StayInMenuBar: false, QuickAsk: true, QuickUsed: true, CloseAsked: false } && !_locked) { e.Cancel = true; Dispatcher.UIThread.Post(() => _ = AskAboutClosing()); return; }
            if (!Prefs.StayInMenuBar || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
            e.Cancel = true; Dispatcher.UIThread.Post(HideToMenuBar);
        };
        Closed += (_, _) => QuickAsk.ShutDown();
    }

    /// <summary>Once, for someone who uses the bar: closing the window would end it too.</summary>
    async Task AskAboutClosing()
    {
        if (Sheets.IsOpen) return; var a = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Keep the quick-ask bar?", $"Without its window Arctolite AI quits, and {QuickAsk.KeyLabel} stops working. It can stay as a small icon in the menu bar instead: no processor while it waits, and the model's memory is given back a few minutes after the last question."));
            var quit = new GlassButton(null, "Quit"); var stay = new GlassButton(null, "Stay in the menu bar", accent: true); quit.Click += () => done(false); stay.Click += () => done(true); s.Children.Add(SheetHost.Buttons(quit, stay)); s.Children.Add(SettingsNote("Asked once. You can change it in Settings › Quick questions.")); return s;
        }, 500);
        if (a is null) return; Prefs.CloseAsked = true; Prefs.StayInMenuBar = a.Value; AIApp.SavePrefs(); QuickAsk.Apply(); Close();
    }

    /// <summary>"Stay in the menu bar": the window goes, nothing of it works on, and the model is let go when it's idle.</summary>
    void HideToMenuBar()
    {
        if (WindowState == WindowState.FullScreen) WindowState = WindowState.Normal;
        ToolServers.CloseAll(); Hide(); StopVoice(); UpdateInUseHold(); UpdateUsageTimer(); AIApp.SavePrefs();
        if (Prefs.LockEnabled) LockNow(ask: false);
        Front.InDock(false); QuickAsk.BarHidden();
    }

    /// <summary>A chat from the quick-ask bar, with what was said there.</summary>
    internal async Task OpenChat(long id)
    {
        var store = _engine.Store;
        try
        {
            var c = await Task.Run(() => store.Conversations(10_000).FirstOrDefault(c => c.Id == id));
            if (c is null) { Toast("That chat isn't there any more."); return; }
            if (_conversationId == id) { Stop(); _turns.Clear(); } // it may have grown in the bar: read it again
            await LoadConversation(c); RefreshHistory(); FocusComposer();
        }
        catch (Exception ex) { Log.Warn("Quick question: " + ex.Message); Toast("That chat couldn't be opened."); }
    }

    internal void TakeDraft(string text) { if (!_engine.IsInstalled) { _ = ShowSetup(); return; } if (_input.Text.Trim().Length == 0) _input.Text = text; FocusComposer(); }

    // ───────── from other apps ─────────

    /// <summary>An "arctolite-ai:" address: any app or web page can open one, so it only ever fills the question box.</summary>
    internal async void TakeLink(string address)
    {
        AskAbout? about = null;
        try { about = await Task.Run(() => AskAI.Read(address)); } catch (Exception ex) { Log.Warn("Link: " + ex.GetType().Name); }
        AIApp.ShowWindow();
        if (about is null) { if (!IsLocked) Toast("There was nothing to ask about in what was handed over."); return; }
        WhenUnlocked(() => Attach(about));
    }

    void Attach(AskAbout a)
    {
        if (_voiceState != VoiceChatState.Off) _ = EndVoiceChat(keyboard: true);
        CancelDictation();
        // A chat of its own, unless something would be lost: an answer being written, a private chat, a draft.
        bool draft = _input.Text.Trim().Length > 0 || _attachments.Any(x => !x.Asked) || _images.Count > 0 || _url is not null;
        if (!draft && !_incognito && _turns.Count > 0 && !_turns.Any(t => t.Streaming)) NewChat();
        if (a.Text.Length > 0)
        {
            var path = a.Url ?? DocName.Scheme + a.Title.Replace('/', '∕'); // where it came from: a click on its citation leads there
            _attachments.RemoveAll(x => x.Path == path);
            if (_attachments.Count >= 5) { Toast("Up to 5 files per question."); return; }
            _attachments.Add(new Attachment { Path = path, Title = a.Title, Reading = Task.FromResult<AIDocument?>(new AIDocument(path, a.Title, a.Text)) });
            RenderAttachments(); UpdateSendButton(); UpdatePlaceholder();
        }
        else SetUrlChip(a.Url);
        if (_input.Text.Trim().Length == 0) _input.Text = a.Question;
        FocusComposer();
    }

    // ───────── settings ─────────

    void BuildQuickSettings(StackPanel body, SettingsSession ss)
    {
        var bar = SettingsSection(body, "Quick-ask bar", "A small bar that opens over whatever you're doing: type a question, read the answer, press Esc. The model is only loaded when you ask something. These questions are kept in the folder “Quick questions”.");
        var problem = SettingsNote("", warn: true); problem.IsVisible = false;
        void Again() { QuickAsk.Apply(); problem.Text = QuickAsk.Trouble ?? ""; problem.IsVisible = QuickAsk.Trouble is not null; }
        SettingsLine(bar, "Quick-ask bar", "Works in every app while Arctolite AI is open.", SettingsToggle(Prefs.QuickAsk, v => { Prefs.QuickAsk = v; Again(); }));
        var keys = SmallButton(null, QuickAsk.KeyLabel, "Change the shortcut, now " + QuickAsk.KeyLabel);
        keys.Click += async () => { if (await RecordKeys() is { } k) { Prefs.QuickKey = k.Keys.Code; Prefs.QuickMods = k.Keys.Mods; Prefs.QuickKeyName = k.Name; AIApp.SavePrefs(); } Again(); keys.Text = QuickAsk.KeyLabel; AutomationProperties.SetName(keys, "Change the shortcut, now " + QuickAsk.KeyLabel); };
        SettingsLine(bar, "Shortcut", "Click to choose other keys.", keys); bar.Children.Add(problem);
        if (QuickAsk.Trouble is { } t) { problem.Text = t; problem.IsVisible = true; }

        var stay = SettingsSection(body, "Menu bar", "Off: closing the window quits Arctolite AI, and the shortcut stops working.");
        SettingsLine(stay, "Stay in the menu bar for quick questions", "Closing the window leaves a small icon in the menu bar. It uses no processor while it waits, and the model's memory is given back a few minutes after the last question.", SettingsToggle(Prefs.StayInMenuBar, v => { Prefs.StayInMenuBar = v; QuickAsk.Apply(); }));
    }

    /// <summary>Waits for the new keys. Null: cancelled.</summary>
    Task<(KeyCombo Keys, string Name)?> RecordKeys()
    {
        QuickKeys.Release(); // so the old keys can be pressed here
        return Sheets.Show<(KeyCombo Keys, string Name)?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Press the new keys", "Hold ⌃, ⌥, ⇧ or ⌘ and press a key."));
            var shown = Ui.Text(QuickAsk.KeyLabel, 24, Skin.SubText, FontWeights.SemiBold); shown.HorizontalAlignment = HorizontalAlignment.Center;
            var field = new Border { Child = shown, Focusable = true, Background = Skin.GlassFill, BorderBrush = Skin.AccentInk, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(14), Padding = new Thickness(20, 18) }; AutomationProperties.SetName(field, "New shortcut");
            var why = SettingsNote("", warn: true); why.IsVisible = false; s.Children.Add(field); s.Children.Add(why);
            (KeyCombo Keys, string Name)? now = null; var use = new GlassButton(null, "Use these keys", accent: true) { IsEnabled = false }; use.Click += () => done(now);
            var usual = new GlassButton(null, "Default (" + QuickKeys.Label(QuickKeys.Usual, "") + ")"); usual.Click += () => done((QuickKeys.Usual, "")); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null);
            field.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Tab || QuickKeys.From(e) is not { } k) return; e.Handled = true;
                var trouble = QuickKeys.Problem(k.Keys, k.Name); shown.Text = QuickKeys.Label(k.Keys, k.Name); shown.Foreground = trouble is null ? Skin.Text : Skin.SubText; why.Text = trouble ?? ""; why.IsVisible = trouble is not null; now = trouble is null ? k : null; use.IsEnabled = now is not null;
            };
            s.Children.Add(SheetHost.Buttons(usual, no, use)); field.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => field.Focus(), DispatcherPriority.Input); return s;
        }, 480);
    }
}

/// <summary>Names for what a chat's documents came from: files, but also text handed over by another app.</summary>
internal static class DocName
{
    /// <summary>In place of a path for text that has no file and no address.</summary>
    public const string Scheme = "arctolite:";
    public static string Of(string path) => path.StartsWith(Scheme, StringComparison.Ordinal) ? path[Scheme.Length..] : AIWindow.IsWebUrl(path) ? new Uri(path).Host : Path.GetFileName(path);
}
