using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Privacy: the network log, deleting history (now and automatically), caches, locking the window behind Windows
/// Hello or the app-lock PIN, and the local API. Also what the sheets need when the window opens (preload, lock,
/// library refresh, auto-delete).
/// </summary>
internal sealed partial class AIWindow
{
    // ───────── when the window opens ─────────

    readonly CancellationTokenSource _sheetsCts = new();

    /// <summary>Called once from the constructor: the window hooks for these sheets.</summary>
    void InitSheets()
    {
        // The lock's own sheet layer (PIN pad) sits above everything, the lock cover just below it.
        Grid.SetRowSpan(_lockSheets, 2);
        Root.Children.Add(_lockSheets);
        Loaded += (_, _) => OnSheetsLoaded();
        Activated += (_, _) => OnActivatedForLock();
        Deactivated += (_, _) => OnDeactivatedForLock();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) OnDeactivatedForLock(); };
        SizeChanged += (_, _) => UpdateModelChip();
        Closed += (_, _) =>
        {
            _sheetsCts.Cancel();
            _indexCts?.Cancel();
            _lockTimer.Stop();
            foreach (var d in _modelDownloads.Values) d.Cts.Cancel();
        };
    }

    void OnSheetsLoaded()
    {
        var s = AIApp.Settings;
        if (Prefs.LockEnabled) LockNow(ask: true);
        if (s.AutoDeleteDays > 0) RunAutoDelete(s.AutoDeleteDays, quiet: true);
        if (s.LibraryFolders.Count > 0)
        {
            // New and changed files only; after the model has had time to load.
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            t.Tick += (_, _) => { t.Stop(); if (!_sheetsCts.IsCancellationRequested) StartLibraryIndex(quiet: true); };
            t.Start();
        }
    }

    /// <summary>Whether the model should be loaded when the window opens (Settings › Performance › Load the model when Arctolite AI opens).</summary>
    static bool PreloadWanted => AIApp.Settings.PreloadOnOpen;

    // ───────── privacy settings ─────────

    internal Task ShowPrivacy() => EditSettingsSheet("Privacy", "Everything stays on this PC. Here's what goes online, and how to clear or lock what's kept.", BuildPrivacySection, 700);

    void BuildPrivacySection(StackPanel body, SettingsSession ss)
    {
        var s = ss.S;

        // Network log
        var net = SettingsSection(body, "What goes online", "Every request Arctolite AI makes is listed (since it opened): searches, pages read, tools, downloads.");
        int count = 0;
        try { count = _engine.NetworkLog.Count; } catch (Exception ex) { Log.Warn("AI network log: " + ex.Message); }
        var showLog = new GlassButton(Glyph.Network, "Show network log");
        showLog.Click += () => _ = ShowNetworkLog();
        SettingsLine(net, count == 0 ? "Nothing has gone online yet" : count == 1 ? "1 request so far" : $"{count:#,0} requests so far", s.Offline ? "Offline is on: nothing goes online." : null, showLog);

        // History
        var hist = SettingsSection(body, "History", "Chats are saved on this PC only. Pinned chats are never deleted automatically.");
        var days = new[] { 0, 7, 30, 90, 365 };
        SettingsLine(hist, "Delete chats automatically", "Chats you haven't touched for this long are deleted.", SettingsChips(new[] { "Never", "After 7 days", "30 days", "90 days", "1 year" }, Nearest(days.Select(x => (double)x).ToArray(), s.AutoDeleteDays), i => s.AutoDeleteDays = days[i]), below: true);
        var delAll = new GlassButton(Glyph.Delete, "Delete all", danger: true);
        delAll.Click += async () =>
        {
            if (!await Sheets.Confirm("Delete all chats?", "Every conversation is removed from this PC. This can't be undone.", "Delete all", danger: true)) return;
            var store = _engine.Store;
            try
            {
                foreach (var t in _pendingDeletes.Values) t.Stop();
                _pendingDeletes.Clear();
                await Task.Run(store.DeleteAll);
                NewChat();
                RefreshHistory();
                Toast("All chats deleted");
            }
            catch (Exception ex) { Toast(ex.Message); }
        };
        SettingsLine(hist, "Delete all history", null, delAll);
        var clear = new GlassButton(Glyph.Delete, "Clear");
        clear.Click += () => _ = ClearCaches();
        SettingsLine(hist, "Saved searches and pages", "Searches and pages kept to answer repeated questions faster.", clear);

        // Lock
        var lk = SettingsSection(body, "Lock Arctolite AI", "Uses Windows Hello (face, fingerprint or your Windows PIN) or the app-lock PIN you set in Arctolite › Settings › Privacy.");
        var minutes = new[] { 0, 1, 5, 15, 60 };
        var after = SettingsChips(new[] { "Right away", "1 min", "5 min", "15 min", "1 hour" }, Nearest(minutes.Select(x => (double)x).ToArray(), Prefs.LockAfterMinutes), i => { Prefs.LockAfterMinutes = minutes[i]; AIApp.SavePrefs(); });
        after.IsEnabled = Prefs.LockEnabled;
        after.Opacity = Prefs.LockEnabled ? 1 : 0.4;
        ToggleSwitch? lockToggle = null;
        lockToggle = SettingsToggle(Prefs.LockEnabled, async v =>
        {
            if (v)
            {
                var appLock = MakeLock();
                if (!await appLock.CanLockAsync())
                {
                    lockToggle!.IsOn = false;
                    await Sheets.Confirm("Nothing to unlock with yet", "Set up Windows Hello in Windows Settings › Accounts › Sign-in options, or set an app-lock PIN in Arctolite › Settings › Privacy. Then turn this on.", "OK");
                    return;
                }
                // Make sure it can be unlocked before locking anything.
                if (!await VerifyUser(appLock, "Turn on the lock for Arctolite AI")) { lockToggle!.IsOn = false; return; }
            }
            else if (Prefs.LockEnabled && !await VerifyUser(MakeLock(), "Turn off the lock for Arctolite AI")) { lockToggle!.IsOn = true; return; }
            Prefs.LockEnabled = v;
            AIApp.SavePrefs();
            after.IsEnabled = v;
            after.Opacity = v ? 1 : 0.4;
            Toast(v ? "Arctolite AI asks to unlock when it opens" : "Arctolite AI isn't locked any more");
        });
        SettingsLine(lk, "Lock when it opens and after a while away", "Chats are hidden until you unlock.", lockToggle);
        SettingsLine(lk, "Lock again after it's been in the background for", null, after, below: true);

        BuildLocalApi(body, s);
    }

    /// <summary>The network log: time, purpose, host, status and size of each request; filter by purpose; copy.</summary>
    async Task ShowNetworkLog()
    {
        await Sheets.Show<bool?>(done =>
        {
            IReadOnlyList<NetworkLogEntry> all;
            try { all = _engine.NetworkLog; } catch (Exception) { all = Array.Empty<NetworkLogEntry>(); }
            string? purpose = null;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.Height = Math.Max(240, Math.Min(760, (Sheets.ActualHeight > 0 ? Sheets.ActualHeight : ActualHeight) - 120));
            root.Children.Add(SheetHost.Header("Network log", "Addresses are shown without their query (what was searched stays private here too)."));
            var rows = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            var purposes = NetworkLogView.Purposes(all);
            var filters = SettingsChips(new[] { "All" }.Concat(purposes.Select(PurposeName)).ToArray(), 0, i => { purpose = i == 0 ? null : purposes[i - 1]; Render(); });
            AutomationProperties.SetName(filters, "Show requests for");
            filters.Margin = new Thickness(0, 0, 0, 10);
            Grid.SetRow(filters, 1);
            root.Children.Add(filters);
            var scroll = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Focusable = false };
            scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
            Grid.SetRow(scroll, 2);
            root.Children.Add(scroll);

            List<NetworkLogEntry> shown = new();
            void Render()
            {
                rows.Children.Clear();
                shown = NetworkLogView.Filter(all, purpose);
                if (shown.Count == 0) { rows.Children.Add(SettingsNote("Nothing has gone online" + (purpose is null ? "" : " for this") + " since Arctolite AI opened.")); return; }
                foreach (var e in shown.Take(300))
                {
                    var g = new Grid { Margin = new Thickness(0, 6, 0, 6), MinHeight = 32 };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
                    g.ColumnDefinitions.Add(new ColumnDefinition());
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
                    bool failed = e.Status is null or >= 400;
                    var cells = new (string text, Brush fg)[]
                    {
                        (e.Time.ToLocalTime().ToString("HH:mm:ss"), Theme.SubText), (PurposeName(e.Purpose), Theme.Text), (e.Host, Theme.Text),
                        (NetworkLogView.Status(e), failed ? WarnBrush : Theme.SubText), (SheetFormat.Bytes(e.Bytes), Theme.SubText),
                    };
                    for (int i = 0; i < cells.Length; i++)
                    {
                        var t = Ui.Text(cells[i].text, 13, cells[i].fg);
                        t.TextTrimming = TextTrimming.CharacterEllipsis;
                        t.VerticalAlignment = VerticalAlignment.Center;
                        t.Margin = new Thickness(0, 0, 8, 0);
                        if (i == 2) t.ToolTip = e.Url;
                        Grid.SetColumn(t, i);
                        g.Children.Add(t);
                    }
                    AutomationProperties.SetName(g, $"{e.Time.ToLocalTime():T}, {PurposeName(e.Purpose)}, {e.Host}, status {NetworkLogView.Status(e)}, {SheetFormat.Bytes(e.Bytes)}");
                    if (rows.Children.Count > 0) rows.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke });
                    rows.Children.Add(g);
                }
                if (shown.Count > 300) rows.Children.Add(SettingsNote($"And {shown.Count - 300:#,0} older ones (Copy includes them all)."));
            }
            Render();
            var copy = new GlassButton(Glyph.Copy, "Copy");
            copy.Click += () => Copy(NetworkLogView.Format(shown), shown.Count == 1 ? "1 request copied" : $"{shown.Count:#,0} requests copied");
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            var buttons = SheetHost.Buttons(copy, ok);
            buttons.Margin = new Thickness(0, 14, 0, 0);
            Grid.SetRow(buttons, 3);
            root.Children.Add(buttons);
            return root;
        }, 760);
    }

    static string PurposeName(string purpose) => purpose.ToLowerInvariant() switch
    {
        "search" => "Search",
        "page" => "Page read",
        "tool" => "Tool",
        "download" => "Download",
        "icon" => "Site icon",
        "image" => "Picture",
        _ => purpose.Length > 0 ? char.ToUpperInvariant(purpose[0]) + purpose[1..] : "Other",
    };

    /// <summary>Deletes chats not touched for <paramref name="days"/> days (pinned ones stay), in the background.</summary>
    async void RunAutoDelete(int days, bool quiet = false)
    {
        if (days <= 0) return;
        var store = _engine.Store;
        try
        {
            int n = await Task.Run(() => store.DeleteOlderThan(days));
            if (n > 0)
            {
                if (_conversationId != 0 && !(await Task.Run(() => store.Conversations(1000))).Any(c => c.Id == _conversationId)) NewChat();
                RefreshHistory();
                if (!quiet) Toast(n == 1 ? "1 old chat deleted" : $"{n:#,0} old chats deleted");
            }
        }
        catch (Exception ex) { Log.Warn("AI auto-delete: " + ex.Message); }
    }

    // ───────── local API ─────────

    void BuildLocalApi(StackPanel body, AISettings s)
    {
        var api = SettingsSection(body, "Local API", "Lets other programs on this PC use the model, like an OpenAI-compatible server on 127.0.0.1. Nothing outside this PC can reach it.");
        var details = new StackPanel { Visibility = s.LocalApi ? Visibility.Visible : Visibility.Collapsed };
        void EnsureKey() { if (string.IsNullOrWhiteSpace(s.LocalApiKey)) s.LocalApiKey = LocalApiInfo.NewKey(); }
        SettingsLine(api, "Let other apps use the model", "Works while the model is loaded.", SettingsToggle(s.LocalApi, v =>
        {
            s.LocalApi = v;
            if (v) EnsureKey();
            details.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
            RenderDetails();
        }));
        api.Children.Add(details);

        void RenderDetails()
        {
            details.Children.Clear();
            if (!s.LocalApi) return;
            Uri? live = null;
            try { live = _engine.LocalApiAddress; } catch (Exception) { }
            bool showKey = false;
            var mono = new FontFamily("Cascadia Mono, Consolas");
            var address = Ui.Text("", 14, Theme.Text, wrap: true);
            address.FontFamily = mono;
            var curl = Ui.Text("", 12.5, Theme.SubText, wrap: true);
            curl.FontFamily = mono;
            curl.Margin = new Thickness(0, 8, 0, 0);
            var warn = Ui.Text("Any program on this PC that has the key can use the model. Only give the key to apps you trust.", 13, WarnBrush, wrap: true);
            warn.Margin = new Thickness(0, 4, 0, 8);
            details.Children.Add(warn);

            var port = new GlassTextBox("8790", s.LocalApiPort.ToString(), 14) { Width = 120 };
            AutomationProperties.SetName(port.Box, "Port");
            var portNote = Ui.Text("", 12.5, WarnBrush);
            port.Box.TextChanged += (_, _) =>
            {
                bool ok = int.TryParse(port.Text.Trim(), out var p) && LocalApiInfo.ValidPort(p);
                if (ok) s.LocalApiPort = p;
                portNote.Text = ok ? "" : "Use a number from 1024 to 65535.";
                Curl();
            };
            var portStack = new StackPanel();
            portStack.Children.Add(port);
            portStack.Children.Add(portNote);
            var portRow = new StackPanel();
            details.Children.Add(portRow);
            SettingsLine(portRow, "Port", null, portStack);

            var keyText = Ui.Text(Mask(s.LocalApiKey), 14, Theme.Text);
            keyText.FontFamily = mono;
            var show = SmallButton(Glyph.View, null, "Show the key");
            var copyKey = SmallButton(Glyph.Copy, null, "Copy the key");
            var regen = SmallButton(Glyph.Refresh, "New key", "Make a new key");
            show.Click += () => { showKey = !showKey; keyText.Text = showKey ? s.LocalApiKey : Mask(s.LocalApiKey); };
            copyKey.Click += () => Copy(s.LocalApiKey, "Key copied");
            regen.Click += async () =>
            {
                if (!await Sheets.Confirm("Make a new key?", "Apps using the old key stop working until you give them the new one.", "New key")) return;
                s.LocalApiKey = LocalApiInfo.NewKey();
                keyText.Text = showKey ? s.LocalApiKey : Mask(s.LocalApiKey);
                Curl();
                Toast("New key made. It's used once you close settings.");
            };
            var keyButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var b in new[] { show, copyKey, regen }) { b.Margin = new Thickness(0, 0, 8, 0); keyButtons.Children.Add(b); }
            var keyStack = new StackPanel();
            keyStack.Children.Add(keyText);
            keyStack.Children.Add(keyButtons);
            SettingsLine(portRow, "Key", "Apps send it as “Authorization: Bearer key”.", keyStack, below: true);

            var addrNote = Ui.Text(live is null ? "Available once the model is loaded with these settings." : "Running now.", 12.5, live is null ? Theme.SubText : GoodBrush);
            var copyAddr = SmallButton(Glyph.Copy, "Copy address", "Copy the address");
            var copyCurl = SmallButton(Glyph.Copy, "Copy example", "Copy the curl example");
            copyCurl.HorizontalAlignment = HorizontalAlignment.Left;
            void Curl()
            {
                var a = LocalApiInfo.Address(live, s.LocalApiPort);
                address.Text = a.ToString();
                curl.Text = LocalApiInfo.Curl(a, showKey ? s.LocalApiKey : "YOUR-KEY");
            }
            copyAddr.Click += () => Copy(address.Text, "Address copied");
            copyCurl.Click += () => Copy(LocalApiInfo.Curl(LocalApiInfo.Address(live, s.LocalApiPort), s.LocalApiKey), "Example copied (with your key)");
            show.Click += Curl;
            Curl();
            var addrStack = new StackPanel();
            addrStack.Children.Add(address);
            addrStack.Children.Add(addrNote);
            copyAddr.Margin = new Thickness(0, 6, 0, 0);
            copyAddr.HorizontalAlignment = HorizontalAlignment.Left;
            addrStack.Children.Add(copyAddr);
            addrStack.Children.Add(curl);
            copyCurl.Margin = new Thickness(0, 6, 0, 0);
            addrStack.Children.Add(copyCurl);
            SettingsLine(portRow, "Address", "Use it as the “base URL” in apps that speak the OpenAI API. Example:", addrStack, below: true);
        }
        RenderDetails();
    }

    static string Mask(string key) => string.IsNullOrEmpty(key) ? "" : key.Length <= 8 ? new string('•', key.Length) : key[..4] + new string('•', 16) + key[^4..];

    // ───────── the lock ─────────

    readonly DispatcherTimer _lockTimer = new();
    DateTime? _awaySince;
    bool _locked, _unlocking;
    Border? _lockCover;

    /// <summary>
    /// The launcher's lock (AppLock: Windows Hello, then the app-lock PIN), on this window's own sheets. The PIN and
    /// the Hello switch are read from Arctolite Launch's settings each time; this window never changes them.
    /// </summary>
    AppLock MakeLock() => new(LauncherSettings, () => { }, _lockSheets, () => new WindowInteropHelper(this).Handle, m => Toast(m));

    readonly SheetHost _lockSheets = new();

    /// <summary>Arctolite Launch's settings, read only for the lock (a fresh copy, so a PIN set meanwhile counts).</summary>
    static AppSettings LauncherSettings()
    {
        var s = new AppSettings();
        try
        {
            var path = Storage.SettingsFile;
            if (!File.Exists(path)) return s;
            var node = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var privacy = node?.AsObject().FirstOrDefault(kv => string.Equals(kv.Key, nameof(AppSettings.Privacy), StringComparison.OrdinalIgnoreCase)).Value;
            if (privacy?.Deserialize<PrivacySettings>(Arctolite.Core.Persistence.Json.Options) is { } p) s.Privacy = p;
        }
        catch (Exception ex) { Log.Warn("AI lock settings: " + ex.Message); }
        return s;
    }

    /// <summary>Asks for Windows Hello or the PIN without the window locking itself while Hello's window is in front.</summary>
    async Task<bool> VerifyUser(AppLock appLock, string reason)
    {
        _unlocking = true;
        try { return await appLock.UnlockAsync(reason); }
        finally { _unlocking = false; _awaySince = null; _lockTimer.Stop(); }
    }

    void OnDeactivatedForLock()
    {
        if (!Prefs.LockEnabled || _locked || _unlocking) return;
        _awaySince ??= DateTime.Now;
        _lockTimer.Stop();
        _lockTimer.Interval = TimeSpan.FromMinutes(Math.Max(0.05, Prefs.LockAfterMinutes));
        _lockTimer.Tick -= OnLockTimer;
        _lockTimer.Tick += OnLockTimer;
        _lockTimer.Start();
    }

    void OnLockTimer(object? sender, EventArgs e)
    {
        _lockTimer.Stop();
        if (Prefs.LockEnabled && !IsActive) LockNow(ask: false);
    }

    void OnActivatedForLock()
    {
        _lockTimer.Stop();
        if (_unlocking) return;
        if (Prefs.LockEnabled && !_locked && LockTimer.ShouldLock(_awaySince, DateTime.Now, Prefs.LockAfterMinutes)) LockNow(ask: true);
        else if (_locked) _ = Unlock();
        _awaySince = null;
    }

    /// <summary>Hides the chats behind a cover; with <paramref name="ask"/> it asks to unlock straight away.</summary>
    void LockNow(bool ask)
    {
        if (!_locked)
        {
            _locked = true;
            Menu.Close();
            for (int i = 0; i < 8 && Sheets.CancelTop(); i++) { } // dismissable sheets close (their changes are kept)
            _lockCover = BuildLockCover();
            Grid.SetRowSpan(_lockCover, 2); // above the chat, the top bar and any sheet; only the PIN pad is above it
            int at = Root.Children.IndexOf(_lockSheets);
            Root.Children.Insert(at < 0 ? Root.Children.Count : at, _lockCover);
            Body.IsEnabled = false;
            Actions.IsEnabled = false;
            Leading.IsEnabled = false;
            // Nothing listens, speaks or asks behind the cover: voice chat ends, dictation is dropped (not sent),
            // reading aloud stops.
            _ = EndVoiceChat();
            _dictationCts?.Cancel();
            _speaker.Stop();
        }
        if (ask) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => _ = Unlock());
    }

    async Task Unlock()
    {
        if (!_locked || _unlocking || !IsActive) return;
        _unlocking = true;
        try
        {
            var appLock = MakeLock();
            if (!await appLock.CanLockAsync())
            {
                // Hello was switched off and the PIN removed meanwhile: nothing can unlock, so the lock stops.
                Prefs.LockEnabled = false;
                AIApp.SavePrefs();
                Unlocked();
                Toast("The lock was turned off: there's no Windows Hello or app-lock PIN any more.");
                return;
            }
            if (await appLock.UnlockAsync("Unlock Arctolite AI")) Unlocked();
        }
        catch (Exception ex) { Log.Warn("AI unlock: " + ex.Message); }
        finally { _unlocking = false; }
    }

    void Unlocked()
    {
        _locked = false;
        _awaySince = null;
        if (_lockCover is not null) Root.Children.Remove(_lockCover);
        _lockCover = null;
        Body.IsEnabled = true;
        Actions.IsEnabled = true;
        Leading.IsEnabled = true;
        FocusComposer();
        // What another app sent while it was locked ("ask:", "voice", a chat to open).
        if (_afterUnlock is { } next)
        {
            _afterUnlock = null;
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, next);
        }
    }

    Border BuildLockCover()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420 };
        var icon = Ui.Icon(Glyph.Lock, 44, P.Text);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(icon);
        var title = Ui.Text("Arctolite AI is locked", 24, P.Text, FontWeights.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(0, 16, 0, 6);
        s.Children.Add(title);
        var sub = Ui.Text("Unlock with Windows Hello or your app-lock PIN.", 15, P.SubText, wrap: true);
        sub.TextAlignment = TextAlignment.Center;
        s.Children.Add(sub);
        var unlock = new GlassButton(Glyph.Lock, "Unlock", accent: true) { HorizontalAlignment = HorizontalAlignment.Center, MinHeight = 52, MinWidth = 180, Margin = new Thickness(0, 24, 0, 0) };
        unlock.Click += () => _ = Unlock();
        s.Children.Add(unlock);
        // Its own minimise and close buttons (the top bar is covered); drag anywhere to move the window.
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 14, 0) };
        var min = IconButton("\uE921", "Minimize", () => WindowState = WindowState.Minimized, 42);
        var close = IconButton(Glyph.Close, "Close", Close, 42);
        buttons.Children.Add(min);
        buttons.Children.Add(close);
        var grid = new Grid();
        grid.Children.Add(s);
        grid.Children.Add(buttons);
        var cover = new Border { Background = P.Solid, Child = grid, Focusable = false };
        AutomationProperties.SetName(cover, "Arctolite AI is locked");
        cover.MouseLeftButtonDown += (_, e) =>
        {
            if (e.Handled) return;
            for (var d = e.OriginalSource as DependencyObject; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d is GlassButton) return; // a button: let it be clicked
            e.Handled = true;
            if (WindowState == WindowState.Normal && !IsFullScreen) try { DragMove(); } catch (InvalidOperationException) { }
        };
        cover.TouchDown += (_, e) => e.Handled = true;
        return cover;
    }
}
