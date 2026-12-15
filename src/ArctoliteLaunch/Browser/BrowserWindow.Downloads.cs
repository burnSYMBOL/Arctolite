using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Install;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.Services.Browser;
using Arctolite.UI.Notifications;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.UI.Browser;

/// <summary>
/// 3.20: Arctolite Browser's downloads, like Chrome's and Firefox's. The engine's own download bubble is hidden; the bar's
/// downloads button shows a progress ring while files download, and when one finishes a small glass card drops from
/// it (Open, Show in folder, ⋯) and goes by itself after a few seconds unless it's touched or under the mouse. The card
/// is a <see cref="Popup"/> (its own window), because anything drawn in the browser window over the page would be
/// hidden behind the page. With the browser not in front, a notification says so too. Ctrl+J or the button opens the
/// full list: progress, speed, time left, pause/resume/cancel, retry, search, clear. The rules are in Core
/// (<see cref="DownloadMachine"/>, <see cref="DownloadHistory"/>, <see cref="DownloadOpenRules"/>).
/// </summary>
public sealed partial class BrowserWindow
{
    static readonly Lazy<StaWorker> DlIconWorker = new(() => new StaWorker("Arctolite Browser download icons"));
    static readonly Dictionary<string, BitmapSource?> DlIcons = new(StringComparer.OrdinalIgnoreCase);

    Popup? _dlCard;
    readonly System.Windows.Threading.DispatcherTimer _dlCardTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    bool _dlCardHeld;
    DownloadItem? _dlCardPending;
    DateTime _dlCardPendingAt;

    /// <summary>Hooked once from the constructor: the card, the notification, and closing the card with the window.</summary>
    void HookDownloads()
    {
        Downloads.Ended += OnDownloadEnded;
        _dlCardTimer.Tick += (_, _) => { if (!_dlCardHeld) CloseDownloadCard(); };
        Closed += (_, _) => { Downloads.Ended -= OnDownloadEnded; CloseDownloadCard(); _dlCardTimer.Stop(); };
        // The card is its own little window: it goes when this one moves, minimizes or loses focus.
        LocationChanged += (_, _) => CloseDownloadCard();
        StateChanged += (_, _) => CloseDownloadCard();
        Deactivated += (_, _) => CloseDownloadCard();
        // Finished while another app was in front: the card shows when you come back (within two minutes).
        Activated += (_, _) =>
        {
            if (_dlCardPending is { } p && DateTime.UtcNow - _dlCardPendingAt < TimeSpan.FromMinutes(2) && Downloads.Items.Contains(p))
                Dispatcher.BeginInvoke(() => ShowDownloadCard(p), System.Windows.Threading.DispatcherPriority.Background);
            _dlCardPending = null;
        };
    }

    // ───────── starting ─────────

    void OnDownloadStarting(Tab t, CoreWebView2DownloadStartingEventArgs e)
    {
        try
        {
            e.Handled = true; // our own downloads button, card and list, not the engine's bubble
            var op = e.DownloadOperation;
            if (!_s.AskWhereToSave) { Started(op, e.ResultFilePath); return; }
            // Asked where to save: the dialog opens after this event returns (the engine waits for the answer).
            var deferral = e.GetDeferral();
            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    var suggested = e.ResultFilePath;
                    var ext = System.IO.Path.GetExtension(suggested);
                    var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog
                    {
                        Title = "Save download", FileName = System.IO.Path.GetFileName(suggested), InitialDirectory = System.IO.Path.GetDirectoryName(suggested) ?? Downloads.Folder(_s.DownloadFolder),
                        Filter = (ext.Length > 1 ? $"{ext.TrimStart('.').ToUpperInvariant()} file (*{ext})|*{ext}|" : "") + "All files|*.*", OverwritePrompt = true,
                    };
                    if (dlg.ShowDialog(this) == true) { e.ResultFilePath = dlg.FileName; Started(op, dlg.FileName); }
                    else e.Cancel = true;
                }
                catch (Exception ex) { Log.Info("Download: " + ex.Message); }
                finally { deferral.Complete(); }
            });
        }
        catch (Exception ex) { Log.Warn("Download: " + ex.Message); }

        void Started(CoreWebView2DownloadOperation op, string path)
        {
            Downloads.Track(op, path, t.Private, this, t.Core);
            UpdateDownloadsButton();
            Toast("Downloading " + System.IO.Path.GetFileName(path));
        }
    }

    /// <summary>The bar's downloads button: shown with recent downloads, with a ring for the progress of the running ones.</summary>
    void UpdateDownloadsButton()
    {
        _dlBtn.Visibility = DownloadHistory.ShowButton(Downloads.Items, DateTime.Now) ? Visibility.Visible : Visibility.Collapsed;
        _dlRing.Progress = Downloads.RunningProgress;
        AutomationProperties.SetName(_dlBtn, Downloads.AnyRunning ? $"Downloads, {Downloads.RunningProgress * 100:0}% done" : "Downloads");
    }

    /// <summary>The download folder changed in Settings: the engine saves there from now on.</summary>
    void ApplyDownloadFolder()
    {
        var folder = Downloads.Folder(_s.DownloadFolder);
        foreach (var t in _tabs)
            if (t.Core is { } core) { try { core.Profile.DefaultDownloadFolderPath = folder; } catch { } }
    }

    // ───────── finished: open by itself, the card, the notification ─────────

    void OnDownloadEnded(DownloadItem item)
    {
        // The window that started it handles it (or, when that one closed, the newest browser window).
        if (item.Owner is BrowserWindow w && w != this && Open_.Contains(w)) return;
        if (item.Owner is not BrowserWindow { } o || !Open_.Contains(o)) { if (Open_.LastOrDefault() != this) return; }
        UpdateDownloadsButton();
        bool inFront = (IsActive || OverlayActive) && WindowState != WindowState.Minimized;
        bool autoOpened = false;
        if (item.State == DownloadState.Done && DownloadOpenRules.ShouldAutoOpen(item, _s.AutoOpenTypes))
        {
            OpenDownload(item);
            autoOpened = true;
        }
        if (DownloadOpenRules.Notify(item, inFront)) PostDownloadNotification(item);
        if (item.State == DownloadState.Failed) { if (inFront) Toast("Download didn't finish: " + item.Name); return; }
        if (!DownloadOpenRules.ShowCard(_s.DownloadCard, autoOpened)) return;
        if (inFront) ShowDownloadCard(item);
        else { _dlCardPending = item; _dlCardPendingAt = DateTime.UtcNow; }
    }

    void PostDownloadNotification(DownloadItem item)
    {
        try
        {
            bool done = item.State == DownloadState.Done;
            // Tapping opens the file, except programs (never opened from a notification: open them from the list).
            string link = done && !DownloadOpenRules.IsExecutable(item.Name) ? item.FilePath : "";
            string title = item.State switch { DownloadState.Done => "Download complete", DownloadState.Blocked => "Download blocked", _ => "Download didn't finish" };
            string body = done ? item.Name + (link.Length > 0 ? "  ·  Tap to open" : "") : item.Name + "  ·  " + DownloadMachine.ReasonText(item.Reason);
            NotificationHub.PostSimple("browser", title, body, link, tag: "download:" + item.Id, kind: "download", sensitive: item.Private);
        }
        catch (Exception ex) { Log.Info("Download notification: " + ex.Message); }
    }

    void CloseDownloadCard()
    {
        _dlCardTimer.Stop();
        if (_dlCard is { } p) { p.IsOpen = false; p.Child = null; }
        _dlCard = null;
    }

    /// <summary>The card dropped from the downloads button: the file, Open, Show in folder and ⋯ (or, if blocked, why).</summary>
    void ShowDownloadCard(DownloadItem item)
    {
        CloseDownloadCard();
        if (Sheets.IsOpen || !IsVisible || WindowState == WindowState.Minimized) return;
        try
        {
            SetBars(true);
            bool dark = LookDark;
            var look = ShownLook;
            var glass = new SolidColorBrush(look switch
            {
                BrowserLook.Light => Color.FromArgb(0xF0, 0xFA, 0xFA, 0xFC),
                BrowserLook.Oled => Color.FromArgb(0xF2, 0x0A, 0x0A, 0x0C),
                _ => Color.FromArgb(0xEC, 0x26, 0x26, 0x29),
            });
            var line = new SolidColorBrush(dark ? Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x24, 0, 0, 0));
            const double cardW = 380, pad = 22; // pad: room for the shadow and the Open button's glow

            var stack = new StackPanel();
            // ── the file: icon, name, size or what happened, ✕ ──
            var head = new DockPanel();
            var close = CardButton(Glyph.Close, "Close", CloseDownloadCard, circle: true);
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            var icon = new Image { Width = 40, Height = 40, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var iconHost = new Grid { Width = 40, Height = 40, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var fallback = Ui.Icon(item.State == DownloadState.Blocked ? Glyph.Shield : Glyph.Document, 28, item.State == DownloadState.Blocked ? Theme.Danger : _fg);
            fallback.HorizontalAlignment = HorizontalAlignment.Center;
            fallback.VerticalAlignment = VerticalAlignment.Center;
            iconHost.Children.Add(fallback);
            icon.Margin = new Thickness(0);
            iconHost.Children.Add(icon);
            DockPanel.SetDock(iconHost, Dock.Left);
            head.Children.Add(iconHost);
            if (item.State != DownloadState.Blocked) LoadFileIcon(item, icon, fallback);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = Ui.Text(item.Name, 15, _fg, FontWeights.SemiBold);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.ToolTip = item.Name;
            text.Children.Add(name);
            var sub = Ui.Text(item.State == DownloadState.Blocked ? DownloadMachine.ReasonText(item.Reason)
                : DownloadText.Size(item.Total > 0 ? item.Total : item.Received) + "  ·  Download complete", 12.5, item.State == DownloadState.Blocked ? Theme.Danger : _sub, wrap: item.State == DownloadState.Blocked);
            if (item.State != DownloadState.Blocked) sub.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(sub);
            head.Children.Add(text);
            stack.Children.Add(head);

            var more = new WrapPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
            var row = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            if (item.State == DownloadState.Blocked)
            {
                // The engine has already removed the file and offers no way to keep it: Discard is the only answer.
                stack.Children.Add(Note("Arctolite Browser's engine (Microsoft Edge WebView2) blocked it and removed the file. It can't be kept."));
                row.Children.Add(CardButton(Glyph.Delete, "Discard", () => { Downloads.Remove(item); CloseDownloadCard(); }, danger: true, text: "Discard"));
                row.Children.Add(CardButton(Glyph.Download, "All downloads", () => { CloseDownloadCard(); _ = DownloadsSheet(); }, text: "All downloads"));
            }
            else
            {
                if (DownloadOpenRules.IsExecutable(item.Name) && !item.Kept)
                    stack.Children.Add(Note("This kind of file runs programs and can harm your PC. Only open it if you trust " + DownloadHostOf(item.Url) + "."));
                row.Children.Add(CardButton(Glyph.Open, "Open " + item.Name, () => { CloseDownloadCard(); OpenDownload(item); }, accent: true, text: "Open"));
                row.Children.Add(CardButton(Glyph.FolderOpen, "Show in folder", () => { CloseDownloadCard(); ShowInFolder(item); }, text: "Show in folder"));
                var dots = CardButton(Glyph.More, "More", () => { }, circle: true);
                dots.Click += () =>
                {
                    _dlCardHeld = true; // looking at the menu: stay
                    _dlCardTimer.Stop();
                    more.Visibility = more.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                };
                row.Children.Add(dots);
                foreach (var (glyph, label, act) in MoreActions(item, () => CloseDownloadCard()))
                    more.Children.Add(CardButton(glyph, label, act, text: label, small: true));
            }
            stack.Children.Add(row);
            stack.Children.Add(more);

            var card = new Border
            {
                Width = cardW, Background = glass, BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20),
                Padding = new Thickness(16, 14, 12, 14), Child = stack,
                Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = dark ? 0.55 : 0.22, Color = Colors.Black },
            };
            // A thin accent line along the top edge: the accent glow's colour, without a glow on a big area.
            var accentLine = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = Theme.AccentBrush, Margin = new Thickness(22, 0, 22, 0), VerticalAlignment = VerticalAlignment.Top };
            var holder = new Grid { Margin = new Thickness(pad), Background = Brushes.Transparent };
            holder.Children.Add(card);
            holder.Children.Add(accentLine);
            AutomationProperties.SetName(holder, item.State == DownloadState.Blocked ? "Download blocked: " + item.Name : "Download complete: " + item.Name);
            // Under the mouse, touched or held by a pen: it stays.
            holder.MouseEnter += (_, _) => _dlCardTimer.Stop();
            holder.MouseLeave += (_, _) => { if (!_dlCardHeld) { _dlCardTimer.Stop(); _dlCardTimer.Start(); } };
            holder.PreviewTouchDown += (_, _) => { _dlCardHeld = true; _dlCardTimer.Stop(); };
            holder.PreviewStylusDown += (_, _) => { _dlCardHeld = true; _dlCardTimer.Stop(); };

            var popup = new Popup { AllowsTransparency = true, StaysOpen = true, Child = holder, PopupAnimation = Anim.Enabled && !Anim.Reduced ? PopupAnimation.Fade : PopupAnimation.None, Focusable = false };
            if (_dlBtn.IsVisible)
            {
                popup.PlacementTarget = _dlBtn;
                popup.Placement = PlacementMode.Bottom;
                popup.HorizontalOffset = _dlBtn.ActualWidth - (cardW + pad * 2) + pad;
                popup.VerticalOffset = -pad + 6;
            }
            else
            {
                popup.PlacementTarget = _root;
                popup.Placement = PlacementMode.Relative;
                popup.HorizontalOffset = Math.Max(0, _root.ActualWidth - (cardW + pad * 2));
                popup.VerticalOffset = ExpandedH - pad + 6;
            }
            _dlCard = popup;
            _dlCardHeld = false;
            popup.IsOpen = true;
            _dlCardTimer.Stop();
            _dlCardTimer.Start();
        }
        catch (Exception ex) { Log.Warn("Download card: " + ex.Message); CloseDownloadCard(); }

        TextBlock Note(string s)
        {
            var t = Ui.Text(s, 12.5, _sub, wrap: true);
            t.Margin = new Thickness(0, 10, 0, 0);
            return t;
        }
    }

    /// <summary>A button for the card, in the bar's colours (the card follows the browser's look, not the app's).</summary>
    GlassButton CardButton(string glyph, string name, Action act, bool accent = false, bool danger = false, bool circle = false, string? text = null, bool small = false)
    {
        var b = circle
            ? new GlassButton(glyph, null, circle: true, glyphSize: 14) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44 }
            : new GlassButton(glyph, text, accent: accent, danger: danger, glyphSize: small ? 13 : 15) { MinHeight = small ? 40 : 44, Margin = new Thickness(0, 0, 8, 8) };
        if (circle) b.Margin = new Thickness(0, 0, 0, 8);
        if (!accent && !danger) { b.SetForeground(_fg); b.SetRest(_pillFill); }
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    static string DownloadHostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.Length > 0 ? u.Host : "where it came from";

    /// <summary>The ⋯ actions for a finished download (the card and the list share them).</summary>
    List<(string glyph, string label, Action act)> MoreActions(DownloadItem item, Action after)
    {
        var list = new List<(string, string, Action)>
        {
            (Glyph.Open, "Open with…", () => { after(); if (File.Exists(item.FilePath)) FileOps.OpenWith(item.FilePath); else Toast("The file isn't there any more."); }),
            (Glyph.Copy, "Copy", () => { after(); if (File.Exists(item.FilePath) && FileOps.SetClipboard(new[] { item.FilePath }, cut: false)) Toast("Copied: paste it in Files or anywhere"); else Toast("The file isn't there any more."); }),
        };
        if (item.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            list.Add(("", "Copy download link", () => { after(); try { Clipboard.SetText(item.Url); Toast("Link copied"); } catch { } }));
        if (DownloadOpenRules.CanAlwaysOpen(item.Name))
        {
            var ext = DownloadOpenRules.Extension(item.Name);
            bool on = _s.AutoOpenTypes.Contains(ext, StringComparer.OrdinalIgnoreCase);
            list.Add((on ? Glyph.Check : Glyph.Download, on ? $"Stop opening {ext} files by themselves" : $"Always open {ext} files", () =>
            {
                after();
                if (on) _s.AutoOpenTypes.RemoveAll(t => string.Equals(t, ext, StringComparison.OrdinalIgnoreCase));
                else _s.AutoOpenTypes.Add(ext);
                _s.AutoOpenTypes = DownloadOpenRules.Clean(_s.AutoOpenTypes);
                _saveQuietly();
                Toast(on ? $"{ext} files won't open by themselves" : $"{ext} files open by themselves when they finish");
            }));
        }
        list.Add((Glyph.Delete, "Delete file", () =>
        {
            after();
            _ = DeleteDownload(item);
        }));
        return list;
    }

    async Task DeleteDownload(DownloadItem item)
    {
        var h = new WindowInteropHelper(this).Handle;
        bool ok = await Downloads.DeleteFileAsync(item, h);
        Toast(ok ? "Moved to the Recycle Bin: " + item.Name : "Couldn't delete it.");
    }

    /// <summary>The file type's icon (or the file's own, for programs and pictures), from the shell, off the UI thread.</summary>
    static void LoadFileIcon(DownloadItem item, Image target, UIElement fallback)
    {
        var ext = DownloadOpenRules.Extension(item.Name);
        bool perFile = ext is ".exe" or ".ico" or ".lnk" or ".msi" || ext.Length == 0;
        string key = perFile ? item.FilePath : ext;
        if (DlIcons.TryGetValue(key, out var cached))
        {
            if (cached is not null) { target.Source = cached; fallback.Visibility = Visibility.Collapsed; }
            return;
        }
        var path = item.FilePath;
        if (string.IsNullOrEmpty(path)) return;
        DlIconWorker.Value.Run(() => File.Exists(path) ? Platform.Shell.GetImage(path, 64) : null).ContinueWith(t =>
        {
            var bmp = t.IsCompletedSuccessfully ? t.Result : null;
            target.Dispatcher.BeginInvoke(() =>
            {
                if (DlIcons.Count > 200) DlIcons.Clear();
                DlIcons[key] = bmp;
                if (bmp is not null) { target.Source = bmp; fallback.Visibility = Visibility.Collapsed; }
            });
        }, TaskScheduler.Default);
    }

    // ───────── opening ─────────

    /// <summary>
    /// Opens a finished download: PDFs in Arctolite Reader when that's on; a type whose Windows default is an Arctolite
    /// app opens in that app here (no second start); anything else in Windows' default app. Blocked files never.
    /// </summary>
    void OpenDownload(DownloadItem item)
    {
        if (item.State == DownloadState.Blocked) return;
        if (!File.Exists(item.FilePath)) { Toast("The file isn't there any more."); return; }
        var path = item.FilePath;
        if (DownloadOpenRules.OwnApp(item.Name, _s.OpenPdfsInReader && Brand.HasCompanions) is { } own && ArctoliteApps.Openers.TryGetValue(own, out var opener))
        {
            try { opener(path); return; } catch (Exception ex) { Log.Info("Open download in " + own + ": " + ex.Message); }
        }
        var ext = DownloadOpenRules.Extension(item.Name);
        // Asking Windows which app is the default reads the registry: off the UI thread.
        Task.Run(() => OurDefaultFor(ext)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            var key = t.IsCompletedSuccessfully ? t.Result : null;
            if (key is not null && ArctoliteApps.Openers.TryGetValue(key, out var open))
            {
                try { open(path); return; } catch (Exception ex) { Log.Info("Open download in " + key + ": " + ex.Message); }
            }
            if (!FileOps.Open(path, out var problem)) Toast(problem ?? "Couldn't open it.");
        }), TaskScheduler.Default);
    }

    /// <summary>The Arctolite app Windows opens this type with (its key, e.g. "reader"), or null.</summary>
    static string? OurDefaultFor(string ext)
    {
        if (ext.Length == 0 || !Brand.HasCompanions || Storage.IsPortable) return null;
        try
        {
            var type = DefaultAppRegistration.Types().FirstOrDefault(t => t.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase));
            return type is not null && DefaultApps.IsArctoliteChoice(DefaultAppRegistration.CurrentChoice(ext), type) ? type.AppKey : null;
        }
        catch { return null; }
    }

    /// <summary>Shows the file in its folder: in Arctolite Files when folders open there, else File Explorer with it selected.</summary>
    void ShowInFolder(DownloadItem item)
    {
        if (!File.Exists(item.FilePath)) { Toast("The file isn't there any more."); return; }
        try
        {
            if (Brand.HasCompanions && Theme.Last?.Files.UseGlassFiles == true && System.IO.Path.GetDirectoryName(item.FilePath) is { Length: > 0 } dir)
            {
                NotificationHub.OpenLink("files", dir);
                return;
            }
            Platform.Shell.OpenFolderAndSelect(item.FilePath);
        }
        catch (Exception ex) { Log.Info("Show in folder: " + ex.Message); Toast("Couldn't show it."); }
    }

    /// <summary>Downloads it again (the page that started it isn't needed: the address starts the download).</summary>
    void Retry(DownloadItem item)
    {
        Downloads.Remove(item);
        var t = _cur is { Private: false, Core: not null } c ? c : _tabs.FirstOrDefault(x => !x.Private && x.Core is not null) ?? NewTab(null);
        Navigate(t, item.Url);
    }

    // ───────── the list (Ctrl+J) ─────────

    async Task DownloadsSheet()
    {
        CloseDownloadCard();
        var action = await Sheet<Func<Task>?>(() => Sheets.Show<Func<Task>?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Downloads", _s.AskWhereToSave ? "You choose where each file goes." : "Saved to " + Downloads.Folder(_s.DownloadFolder)));
            var search = new GlassTextBox("Search downloads") { Margin = new Thickness(0, 0, 0, 10) };
            root.Children.Add(search);
            var list = new StackPanel();
            var updates = new List<Action>();
            void Fill()
            {
                list.Children.Clear();
                updates.Clear();
                var shown = DownloadHistory.Search(Downloads.Items, search.Text).ToList();
                foreach (var item in shown) list.Children.Add(DownloadRow(item, updates, done));
                if (shown.Count == 0)
                    list.Children.Add(Ui.Text(Downloads.Items.Count == 0 ? "Nothing downloaded yet." : "No downloads match.", 14, Theme.SubText));
            }
            void Update() { foreach (var u in updates.ToList()) u(); }
            Fill();
            search.Box.TextChanged += (_, _) => Fill();
            // Speed and time left move even when no bytes arrive (a stall): a slow tick while the list is open and something runs.
            var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            tick.Tick += (_, _) => { if (Downloads.AnyRunning) { foreach (var i in Downloads.Items.Where(i => i.State == DownloadState.Downloading)) i.Rate.Add(i.Received, DateTime.UtcNow); Update(); } };
            root.Loaded += (_, _) => { Downloads.Changed += Update; Downloads.ListChanged += Fill; tick.Start(); };
            root.Unloaded += (_, _) => { Downloads.Changed -= Update; Downloads.ListChanged -= Fill; tick.Stop(); };
            root.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(240, ActualHeight * 0.55), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var folder = new GlassButton(Glyph.FolderOpen, "Open folder");
            folder.Click += () => FileOps.Open(Downloads.Folder(_s.DownloadFolder), out _);
            var clear = new GlassButton(Glyph.Delete, "Clear all");
            AutomationProperties.SetName(clear, "Clear all finished downloads from the list (the files stay)");
            clear.ToolTip = "Takes finished downloads off the list. The files stay.";
            clear.Click += Downloads.ClearFinished;
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(folder, clear, ok));
            return root;
        }, 680));
        if (action is not null) await action();
    }

    /// <summary>One download: icon, name, progress and its buttons (which change as it runs, pauses or finishes).</summary>
    FrameworkElement DownloadRow(DownloadItem item, List<Action> updates, Action<Func<Task>?> done)
    {
        var outer = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var row = new DockPanel();
        outer.Children.Add(row);
        var more = new WrapPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(46, 6, 0, 0) };
        outer.Children.Add(more);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        var iconHost = new Grid { Width = 32, Height = 32, Margin = new Thickness(2, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        var icon = Ui.Icon(Glyph.Document, 22, Theme.Text);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var image = new Image { Width = 32, Height = 32 };
        iconHost.Children.Add(icon);
        iconHost.Children.Add(image);
        DockPanel.SetDock(iconHost, Dock.Left);
        row.Children.Add(iconHost);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        var name = Ui.Text(item.Name, 15, Theme.Text, FontWeights.SemiBold);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var sub = Ui.Text("", 12.5, Theme.SubText);
        sub.TextTrimming = TextTrimming.CharacterEllipsis;
        var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.Track, Margin = new Thickness(0, 5, 0, 0) };
        var fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left };
        track.Child = fill;
        info.Children.Add(name);
        info.Children.Add(sub);
        info.Children.Add(track);
        info.MouseLeftButtonUp += (_, _) => { if (item.State == DownloadState.Done) OpenDownload(item); };
        row.Children.Add(info);

        GlassButton Small(string glyph, string label, Action act, bool danger = false)
        {
            var b = new GlassButton(glyph, null, circle: true, danger: danger, glyphSize: 14) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(6, 0, 0, 0) };
            AutomationProperties.SetName(b, label + " " + item.Name);
            b.ToolTip = label;
            b.Click += act;
            return b;
        }
        (DownloadState, DownloadPhase)? shown = null;
        bool iconAsked = false;
        void Update()
        {
            name.Text = item.Name;
            sub.Text = Downloads.Describe(item);
            sub.Foreground = item.State == DownloadState.Blocked ? Theme.Danger : Theme.SubText;
            bool running = item.Running;
            track.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            double p = item.Progress;
            fill.Width = Math.Max(0, (track.ActualWidth > 0 ? track.ActualWidth : 300) * (p < 0 ? 0.1 : p));
            fill.Opacity = item.State == DownloadState.Paused ? 0.45 : 1;
            icon.Text = item.State switch { DownloadState.Done => Glyph.Document, DownloadState.Blocked => Glyph.Shield, DownloadState.Failed or DownloadState.Cancelled => "", _ => Glyph.Download };
            icon.Foreground = item.State == DownloadState.Blocked ? Theme.Danger : Theme.Text;
            if (item.State == DownloadState.Done && !iconAsked) { iconAsked = true; LoadFileIcon(item, image, icon); }
            if (shown == (item.State, item.Phase)) return;
            shown = (item.State, item.Phase);
            buttons.Children.Clear();
            more.Children.Clear();
            more.Visibility = Visibility.Collapsed;
            switch (item.State)
            {
                case DownloadState.Downloading:
                    // 3.20.4: every byte is in but the engine hasn't finished: its own panel shows what it's waiting on.
                    if (item.Phase == DownloadPhase.Finishing && item.Core is not null)
                        buttons.Children.Add(Small(Glyph.Info, "Details", () => { if (!Downloads.OpenEnginePanel(item)) Toast("The details aren't available for this download"); }));
                    buttons.Children.Add(Small("", "Pause", () => Downloads.Pause(item)));
                    buttons.Children.Add(Small(Glyph.Close, "Cancel", () => Downloads.Cancel(item)));
                    break;
                case DownloadState.Paused:
                    if (item.Operation is not null) buttons.Children.Add(Small("", "Resume", () => { if (Downloads.CanResume(item)) Downloads.Resume(item); else done(() => { Retry(item); return Task.CompletedTask; }); }));
                    buttons.Children.Add(Small(Glyph.Close, "Cancel", () => Downloads.Cancel(item)));
                    break;
                case DownloadState.Done:
                    buttons.Children.Add(Small(Glyph.Open, "Open", () => OpenDownload(item)));
                    buttons.Children.Add(Small(Glyph.FolderOpen, "Show in folder", () => ShowInFolder(item)));
                    buttons.Children.Add(Small(Glyph.More, "More", () => more.Visibility = more.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible));
                    foreach (var (glyph, label, act) in MoreActions(item, () => more.Visibility = Visibility.Collapsed))
                    {
                        var b = new GlassButton(glyph, label, glyphSize: 13) { MinHeight = 40, Margin = new Thickness(0, 0, 8, 8) };
                        b.Click += act;
                        more.Children.Add(b);
                    }
                    break;
                case DownloadState.Blocked:
                    // WebView2 has removed the file and has no "keep anyway": Discard takes it off the list.
                    buttons.Children.Add(Small(Glyph.Delete, "Discard", () => Downloads.Remove(item), danger: true));
                    break;
                default:
                    if (DownloadMachine.CanRetry(item))
                        buttons.Children.Add(Small(Glyph.Refresh, "Download again", () => done(() => { Retry(item); return Task.CompletedTask; })));
                    break;
            }
            if (!running && item.State != DownloadState.Blocked) buttons.Children.Add(Small(Glyph.Close, "Remove from the list", () => Downloads.Remove(item)));
        }
        track.SizeChanged += (_, _) => Update();
        updates.Add(Update);
        Update();
        return outer;
    }

    // ───────── Settings › Downloads ─────────

    /// <summary>The Downloads part of the browser's settings sheet.</summary>
    void DownloadSettings(StackPanel body, Action<string> label, Action<string, string?, bool, Action<bool>> toggle, Action<Func<Task>?> done)
    {
        label("Downloads");
        body.Children.Add(Ui.Text("Save to", 13, Theme.SubText));
        var folderText = Ui.Text(Downloads.Folder(_s.DownloadFolder), 13.5, Theme.Text);
        folderText.TextTrimming = TextTrimming.CharacterEllipsis;
        body.Children.Add(folderText);
        var folderRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var pickFolder = new GlassButton(Glyph.FolderOpen, "Change folder…") { Margin = new Thickness(0, 0, 8, 8), MinHeight = 42 };
        pickFolder.Click += () =>
        {
            var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "Save downloads in", InitialDirectory = Downloads.Folder(_s.DownloadFolder) };
            if (dlg.ShowDialog(this) != true) return;
            _s.DownloadFolder = dlg.FolderName;
            folderText.Text = dlg.FolderName;
            _saveQuietly();
            ApplyDownloadFolder();
        };
        var resetFolder = new GlassButton(null, "Downloads folder") { Margin = new Thickness(0, 0, 8, 8), MinHeight = 42 };
        resetFolder.Click += () => { _s.DownloadFolder = ""; folderText.Text = Downloads.Folder(""); _saveQuietly(); ApplyDownloadFolder(); };
        folderRow.Children.Add(pickFolder);
        folderRow.Children.Add(resetFolder);
        body.Children.Add(folderRow);
        toggle("Ask where to save each file", null, _s.AskWhereToSave, v => _s.AskWhereToSave = v);
        toggle("Open the download card when a download finishes", "A small card by the downloads button with Open and Show in folder. It goes by itself after a few seconds.", _s.DownloadCard, v => _s.DownloadCard = v);
        if (Brand.HasCompanions)
            toggle("Open PDFs in Arctolite Reader", "Downloaded PDFs open in Arctolite Reader instead of Windows' default PDF app.", _s.OpenPdfsInReader, v => _s.OpenPdfsInReader = v);

        var head = Ui.Text("Always open files of these types", 15);
        head.Margin = new Thickness(0, 10, 0, 2);
        body.Children.Add(head);
        body.Children.Add(Ui.Text("They open by themselves when their download finishes. Programs never do.", 12, Theme.SubText, wrap: true));
        var types = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        body.Children.Add(types);
        void FillTypes()
        {
            types.Children.Clear();
            foreach (var t in _s.AutoOpenTypes.ToList())
            {
                var chip = new GlassButton(Glyph.Close, t, glyphSize: 11) { MinHeight = 40, Margin = new Thickness(0, 0, 8, 8) };
                AutomationProperties.SetName(chip, "Stop opening " + t + " files by themselves");
                chip.ToolTip = "Remove";
                chip.Click += () => { _s.AutoOpenTypes.RemoveAll(x => x == t); _saveQuietly(); FillTypes(); };
                types.Children.Add(chip);
            }
            var add = new GlassButton(Glyph.Add, "Add a type…", glyphSize: 13) { MinHeight = 40, Margin = new Thickness(0, 0, 8, 8) };
            add.Click += () => done(async () =>
            {
                var typed = await Sheet(() => Sheets.Prompt("Always open files of this type", "File type, e.g. pdf or .txt", "", "Add"));
                if (typed is null) return;
                var n = DownloadOpenRules.NormalizeType(typed);
                if (n is null) { Toast("That type can't open by itself (programs never do)."); return; }
                if (!_s.AutoOpenTypes.Contains(n)) _s.AutoOpenTypes.Add(n);
                _s.AutoOpenTypes = DownloadOpenRules.Clean(_s.AutoOpenTypes);
                _saveQuietly();
                Toast(n + " files open by themselves when they finish");
            });
            types.Children.Add(add);
        }
        FillTypes();
    }
}
