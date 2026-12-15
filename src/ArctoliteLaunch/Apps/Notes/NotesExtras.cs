using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// The note key for locked notes, while one is open (see <see cref="NoteVault"/>). DPAPI wraps the vault's keys for this
/// Windows account; Windows Hello (UserConsentVerifier) is the check before the Hello copy is unwrapped.
/// </summary>
static class NotesLock
{
    public const string Extension = ".mdlock";
    static readonly byte[] Entropy = System.Text.Encoding.UTF8.GetBytes("Arctolite Notes locked notes");
    static string VaultPath => Path.Combine(NotesStore.Dir, "vault.json");
    static byte[]? _key;
    public static readonly PinThrottle Throttle = new();

    sealed class Dpapi : IKeyProtector
    {
        public byte[] Protect(byte[] d) => ProtectedData.Protect(d, Entropy, DataProtectionScope.CurrentUser);
        public byte[] Unprotect(byte[] d) => ProtectedData.Unprotect(d, Entropy, DataProtectionScope.CurrentUser);
    }
    public static readonly IKeyProtector Protector = new Dpapi();

    public static bool IsLockedFile(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
    public static bool HasKey => _key is not null;
    public static byte[]? Key => _key;

    public static NoteVault? Vault()
    {
        try { return File.Exists(VaultPath) ? NoteVault.FromJson(File.ReadAllText(VaultPath)) : null; }
        catch { return null; }
    }

    public static void Save(NoteVault v)
    {
        var tmp = VaultPath + ".tmp";
        File.WriteAllText(tmp, v.ToJson());
        File.Move(tmp, VaultPath, true);
    }

    public static void Remember(byte[] key) { Forget(); _key = key; }

    /// <summary>Wipes the note key from memory (every locked note is closed).</summary>
    public static void Forget()
    {
        if (_key is not null) CryptographicOperations.ZeroMemory(_key);
        _key = null;
    }

    /// <summary>A note's text as a locked file (throws when no key is open — never falls back to plain text).</summary>
    public static byte[] Seal(string text) =>
        System.Text.Encoding.UTF8.GetBytes(NoteVault.Encrypt(_key ?? throw new InvalidOperationException("The locked note's key isn't open."), text));

    public static string? Open(string file) => _key is null ? null : NoteVault.Decrypt(_key, file);

    public static async Task<bool> HelloAvailable()
    {
        try { return await Windows.Security.Credentials.UI.UserConsentVerifier.CheckAvailabilityAsync() == Windows.Security.Credentials.UI.UserConsentVerifierAvailability.Available; }
        catch { return false; }
    }

    /// <summary>Asks Windows Hello (face, fingerprint or the Windows Hello PIN), with its prompt over <paramref name="owner"/>.</summary>
    public static async Task<bool> HelloVerify(Window owner, string message)
    {
        try
        {
            var hwnd = new WindowInteropHelper(owner).Handle;
            var r = await Windows.Security.Credentials.UI.UserConsentVerifierInterop.RequestVerificationForWindowAsync(hwnd, message);
            return r == Windows.Security.Credentials.UI.UserConsentVerificationResult.Verified;
        }
        catch (Exception ex)
        {
            Log.Info("Windows Hello for the window: " + ex.Message);
            try { return await Windows.Security.Credentials.UI.UserConsentVerifier.RequestVerificationAsync(message) == Windows.Security.Credentials.UI.UserConsentVerificationResult.Verified; }
            catch (Exception ex2) { Log.Warn("Windows Hello: " + ex2.Message); return false; }
        }
    }

    /// <summary>Overwrites a plain-text file before deleting it (best effort: an SSD may still keep old blocks).</summary>
    public static void Shred(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            long n = new FileInfo(path).Length;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                var zeros = new byte[Math.Min(n, 1 << 16)];
                for (long done = 0; done < n; done += zeros.Length) fs.Write(zeros, 0, (int)Math.Min(zeros.Length, n - done));
                fs.Flush(true);
            }
            File.Delete(path);
        }
        catch (Exception ex) { Log.Warn("Notes shred: " + ex.Message); try { File.Delete(path); } catch { } }
    }
}

/// <summary>Version history, export, templates and locked notes (3.5).</summary>
public sealed partial class NotesWindow
{
    static readonly NoteHistory History = new(Path.Combine(NotesStore.Dir, "History"));
    static readonly object HistoryGate = new();
    static readonly HashSet<string> Seeded = new(StringComparer.OrdinalIgnoreCase);
    static string TemplatesDir => Path.Combine(NotesStore.Dir, "Templates");

    // ───────── version history ─────────

    /// <summary>Before a save overwrites a file for the first time, its old text is kept as the first version.</summary>
    void SeedHistory(NotesTab tab, string path)
    {
        if (tab.IsLocked || NotesLock.IsLockedFile(path) || !Seeded.Add(path)) return;
        lock (HistoryGate) History.Seed(path);
    }

    /// <summary>Keeps a version of what was just saved (throttled; in the background).</summary>
    void RecordHistory(NotesTab tab, bool manual)
    {
        if (tab.IsLocked || tab.Path is not { } path || NotesLock.IsLockedFile(path)) return;
        var text = tab.Document.Text;
        var now = DateTime.Now;
        _ = Task.Run(() => { lock (HistoryGate) History.Record(path, text, manual, now); });
    }

    async Task ShowHistory()
    {
        if (_active is not { } tab) return;
        if (tab.IsLocked) { Toast("Locked notes don't keep a version history (it would be readable)."); return; }
        if (tab.Path is not { } path) { Toast("Save the file first: versions are kept each time it's saved."); return; }
        var list = await Task.Run(() => { lock (HistoryGate) return History.List(path); });
        if (list.Count == 0) { Toast("No earlier versions yet: one is kept when you save (at most every few minutes)."); return; }
        var current = tab.Document.Text;
        var mono = new FontFamily("Cascadia Mono, Cascadia Code, Consolas");
        var addBg = new SolidColorBrush(Color.FromArgb(0x50, 0x34, 0xC7, 0x59));
        var delBg = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0x45, 0x3A));
        string? chosenText = null;
        var restore = await Sheets.Show<string?>(done =>
        {
            var root = new DockPanel();
            var head = SheetHost.Header("Version history", tab.Title + " — a version is kept when you save (at most every few minutes while typing)");
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            var close = new GlassButton(null, "Close");
            var showText = new GlassButton(null, "Show text");
            var copy = new GlassButton(Glyph.Copy, "Copy");
            var doRestore = new GlassButton(Glyph.History, "Restore this version", accent: true);
            foreach (var b in new[] { close, showText, copy, doRestore }) { b.Margin = new Thickness(10, 0, 0, 0); buttons.Children.Add(b); }
            root.Children.Add(buttons);

            var grid = new Grid { Height = 470 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var rows = new StackPanel();
            var left = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Margin = new Thickness(0, 0, 12, 0) };
            grid.Children.Add(left);
            var legend = Ui.Text("Red: only in that version  ·  Green: added since", 12, Theme.SubText);
            var preview = new TextBlock { FontFamily = mono, FontSize = 13, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap };
            var previewScroll = new ScrollViewer { Content = preview, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly };
            var right = new DockPanel();
            DockPanel.SetDock(legend, Dock.Top);
            legend.Margin = new Thickness(0, 0, 0, 6);
            right.Children.Add(legend);
            right.Children.Add(previewScroll);
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
            root.Children.Add(grid);

            bool asText = false;
            NoteSnapshot? chosen = null;
            var rowButtons = new List<GlassButton>();
            void Preview()
            {
                preview.Inlines.Clear();
                if (chosenText is null) return;
                if (asText) { preview.Inlines.Add(new Run(chosenText.Length > 200_000 ? chosenText[..200_000] + "\n…" : chosenText)); legend.Text = "The whole text of that version"; return; }
                legend.Text = "Red: only in that version  ·  Green: added since";
                var diff = LineDiff.Compute(chosenText, current);
                int shown = 0;
                foreach (var l in diff)
                {
                    if (++shown > 4000) { preview.Inlines.Add(new Run("…")); break; }
                    var run = new Run((l.Kind switch { LineDiff.Kind.Added => "+ ", LineDiff.Kind.Removed => "− ", _ => "  " }) + l.Text + "\n");
                    if (l.Kind == LineDiff.Kind.Added) run.Background = addBg;
                    else if (l.Kind == LineDiff.Kind.Removed) run.Background = delBg;
                    else run.Foreground = Theme.SubText;
                    preview.Inlines.Add(run);
                }
            }
            for (int i = 0; i < list.Count; i++)
            {
                var snap = list[i];
                var when = snap.When.Date == DateTime.Today ? "Today " + snap.When.ToString("t", CultureInfo.CurrentCulture)
                    : snap.When.Date == DateTime.Today.AddDays(-1) ? "Yesterday " + snap.When.ToString("t", CultureInfo.CurrentCulture)
                    : snap.When.ToString("d MMM yyyy  HH:mm", CultureInfo.CurrentCulture);
                var b = new GlassButton(Glyph.History, when + "  ·  " + FileOps.Size(snap.Bytes)) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 6) };
                AutomationProperties.SetName(b, "Version from " + snap.When.ToString("F", CultureInfo.CurrentCulture));
                b.Click += () =>
                {
                    chosen = snap;
                    foreach (var rb in rowButtons) rb.SetAccent(rb == b);
                    var s = snap;
                    _ = Task.Run(() => NoteHistory.Read(s)).ContinueWith(t => { if (chosen == s) { chosenText = t.Result; Preview(); } }, TaskScheduler.FromCurrentSynchronizationContext());
                };
                rowButtons.Add(b);
                rows.Children.Add(b);
            }
            close.Click += () => done(null);
            showText.Click += () => { asText = !asText; showText.Text = asText ? "Show changes" : "Show text"; Preview(); };
            copy.Click += () => { if (chosenText is not null) { try { Clipboard.SetText(chosenText); Toast("Version copied"); } catch { } } };
            doRestore.Click += () => { if (chosenText is not null) done(chosenText); };
            // The newest first.
            if (rowButtons.Count > 0) Dispatcher.BeginInvoke(() => rowButtons[0].Raise());
            return root;
        }, 960);
        if (restore is null || _active != tab) return;
        // Keep what's there now as a version first, so the restore can be undone from the history too (or Ctrl+Z).
        var nowText = tab.Document.Text;
        await Task.Run(() => { lock (HistoryGate) History.Record(path, nowText, manual: true, DateTime.Now, force: true); });
        tab.Document.Text = restore;
        if (tab.IsQuickNote) SaveQuiet(tab);
        Toast("Version restored (Ctrl+Z undoes it)");
    }

    // ───────── export ─────────

    async Task ExportMenu()
    {
        int pick = await Sheets.Pick("Export", new[] { (Glyph.Document, "PDF"), (Glyph.Document, "Word document (.docx)"), (Glyph.Code, "Markdown (.md)") });
        if (pick >= 0) await Export(pick switch { 0 => "pdf", 1 => "docx", _ => "md" });
    }

    async Task Export(string kind)
    {
        if (_active is not { } tab) return;
        if (tab.Document.TextLength == 0) { Toast("There's nothing to export yet."); return; }
        if (tab.IsLocked && !await Sheets.Confirm("Export a locked note?", "The exported file isn't locked: anyone who can open it can read it.", "Export")) return;
        var text = tab.Document.Text;
        var title = tab.Title;
        bool isMarkdown = tab.Language.Name == "Markdown" || tab.IsQuickNote || (tab.Path is { } p0 && Path.GetExtension(p0).ToLowerInvariant() is ".md" or ".markdown");
        bool plain = tab.Language.Name == "Plain Text";
        var (ext, filter) = kind switch
        {
            "pdf" => (".pdf", "PDF|*.pdf"),
            "docx" => (".docx", "Word document|*.docx"),
            _ => (".md", "Markdown|*.md"),
        };
        var d = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Title = "Export", FileName = SuggestName(tab) + ext, Filter = filter, AddExtension = true, OverwritePrompt = true, DefaultExt = ext };
        try { d.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); } catch { }
        if (d.ShowDialog(this) != true) return;
        var dest = d.FileName;
        string? language = tab.Language.Name;
        try
        {
            if (kind == "md")
                await Task.Run(() => File.WriteAllText(dest, NoteExport.ToMarkdown(text, title, isMarkdown, language), new System.Text.UTF8Encoding(false)));
            else
            {
                var blocks = await Task.Run(() => isMarkdown ? NoteExport.ParseMarkdown(text) : NoteExport.ParsePlain(text, asCode: !plain));
                if (kind == "docx")
                    await Task.Run(() => { using var fs = File.Create(dest); NoteExport.ToDocx(blocks, fs, title); });
                else
                {
                    var html = await Task.Run(() => NoteExport.ToHtml(blocks, title));
                    Toast("Making the PDF…");
                    if (!await PrintPdf(html, dest)) return;
                }
            }
            Toast("Exported " + Path.GetFileName(dest), "Show", () => Reveal(dest));
        }
        catch (Exception ex) { Log.Warn("Notes export: " + ex.Message); Toast("Couldn't export: " + ex.Message); }
    }

    static Task<CoreWebView2Environment>? _pdfEnv;

    /// <summary>
    /// Prints HTML to a PDF with WebView2 (the Edge engine that's part of Windows — no extra licence), in a hidden view
    /// that may not load anything from the network.
    /// </summary>
    async Task<bool> PrintPdf(string html, string dest)
    {
        CoreWebView2Controller? ctl = null;
        try
        {
            if (_pdfEnv is { IsFaulted: true } or { IsCanceled: true }) _pdfEnv = null;
            var env = await (_pdfEnv ??= Arctolite.UI.WebViewEnvironments.ContentAsync(Path.Combine(NotesStore.Dir, "WebView2"))); // 3.18: shared
            ctl = await env.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(this).EnsureHandle());
            ctl.IsVisible = false;
            ctl.Bounds = new System.Drawing.Rectangle(0, 0, 800, 1000);
            var core = ctl.CoreWebView2;
            core.Settings.IsScriptEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                if (!e.Request.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && !e.Request.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
                    e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
            core.NavigateToString(html);
            if (await Task.WhenAny(loaded.Task, Task.Delay(TimeSpan.FromSeconds(20))) != loaded.Task || !loaded.Task.Result) { Toast("Couldn't lay out the note for the PDF."); return false; }
            var settings = env.CreatePrintSettings();
            settings.ShouldPrintBackgrounds = true;
            settings.ShouldPrintHeaderAndFooter = false;
            settings.Orientation = CoreWebView2PrintOrientation.Portrait;
            if (RegionInfo.CurrentRegion.IsMetric) { settings.PageWidth = 8.27; settings.PageHeight = 11.69; }
            if (!await core.PrintToPdfAsync(dest, settings)) { Toast("Couldn't make the PDF."); return false; }
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Notes PDF: " + ex.Message);
            Toast("Making a PDF needs Microsoft Edge WebView2 (part of Windows 11; on Windows 10 install the free WebView2 Runtime).");
            return false;
        }
        finally { try { ctl?.Close(); } catch { } }
    }

    // ───────── templates ─────────

    async Task NewFromTemplate()
    {
        var user = await Task.Run(() => NoteTemplates.LoadUser(TemplatesDir));
        var all = NoteTemplates.BuiltIns.Concat(user).ToList();
        var options = all.Select(t => (t.BuiltIn ? Glyph.Document : Glyph.Edit, t.Name + (t.BuiltIn ? "" : "  (yours)"))).ToList();
        options.Add((Glyph.Add, "Save this note as a template…"));
        if (user.Count > 0) options.Add((Glyph.Delete, "Delete one of your templates…"));
        int pick = await Sheets.Pick("New note from a template", options, "Dates fill themselves in; add your own from any note.");
        if (pick < 0) return;
        if (pick < all.Count) { NewNoteFrom(all[pick]); return; }
        if (pick == all.Count) { await SaveAsTemplate(); return; }
        int del = await Sheets.Pick("Delete a template", user.Select(t => (Glyph.Delete, t.Name)).ToList());
        if (del < 0 || !await Sheets.Confirm($"Delete the template “{user[del].Name}”?", "Notes made from it stay as they are.", "Delete", danger: true)) return;
        Toast(NoteTemplates.DeleteUser(user[del]) ? "Template deleted" : "Couldn't delete it.");
    }

    void NewNoteFrom(NoteTemplate t)
    {
        var (text, caret) = NoteTemplates.Expand(t.Text, DateTime.Now);
        var path = NotesStore.NewNotePath();
        try { File.WriteAllText(path, text); } catch (Exception ex) { Toast("Couldn't create the note: " + ex.Message); return; }
        OpenPath(path);
        if (_active is null) return;
        _active.Language = NotesSyntax.Get("Markdown");
        _ed.SyntaxHighlighting = NotesSyntax.Definition(_active.Language, _theme);
        _ed.CaretOffset = Math.Clamp(caret, 0, _ed.Document.TextLength);
        _side.Rebuild();
        _ed.TextArea.Focus();
    }

    async Task SaveAsTemplate()
    {
        if (_active is not { } tab || tab.Document.TextLength == 0) { Toast("Write the template in a note first, then save it as a template."); return; }
        if (tab.IsLocked) { Toast("A locked note can't become a template (templates aren't locked)."); return; }
        var name = await Sheets.Prompt("Save as a template", "Template name (use {date}, {time}, {weekday} and {cursor} in the text)", tab.Title, "Save");
        if (string.IsNullOrWhiteSpace(name)) return;
        var text = tab.Document.Text;
        try { await Task.Run(() => NoteTemplates.SaveUser(TemplatesDir, name, text)); Toast("Template saved"); }
        catch (Exception ex) { Toast("Couldn't save the template: " + ex.Message); }
    }

    // ───────── locked notes ─────────

    /// <summary>Opens the note key: Windows Hello when it's set up and available, otherwise (or if you'd rather) the PIN.</summary>
    async Task<bool> UnlockKey(string why)
    {
        if (NotesLock.HasKey) return true;
        var vault = NotesLock.Vault();
        if (vault is null) { Toast("Locked notes aren't set up yet."); return false; }
        if (vault.UsesHello && await NotesLock.HelloAvailable() && await NotesLock.HelloVerify(this, why))
        {
            if (vault.UnlockWithHello(NotesLock.Protector) is { } k) { NotesLock.Remember(k); return true; }
            Toast("Windows Hello's key couldn't be opened: use your PIN.");
        }
        while (true)
        {
            var wait = NotesLock.Throttle.Wait(DateTime.UtcNow);
            if (wait > TimeSpan.Zero) { Toast($"Too many wrong PINs: try again in {Math.Ceiling(wait.TotalSeconds)} seconds."); return false; }
            var pin = await AskPin("Unlock", why, confirm: false);
            if (pin is null) return false;
            var key = await Task.Run(() => vault.UnlockWithPin(pin, NotesLock.Protector));
            if (key is not null) { NotesLock.Throttle.Hit(); NotesLock.Remember(key); return true; }
            NotesLock.Throttle.Miss(DateTime.UtcNow);
            Toast("That PIN isn't right.");
        }
    }

    /// <summary>A PIN sheet (a password box: the PIN never shows). With <paramref name="confirm"/>, it's typed twice.</summary>
    async Task<string?> AskPin(string title, string subtitle, bool confirm, Action<StackPanel>? extra = null)
    {
        return await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(title, subtitle));
            PasswordBox Box(string name)
            {
                var b = new PasswordBox
                {
                    FontSize = 20, MinHeight = Theme.MinTarget, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 0, 10), MaxLength = 64,
                    Background = Brushes.Transparent, Foreground = Theme.Text, CaretBrush = Theme.Text, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1),
                };
                AutomationProperties.SetName(b, name);
                InputMethod.SetIsInputMethodEnabled(b, false);
                return b;
            }
            s.Children.Add(Ui.Text("PIN (at least " + NoteVault.MinPinLength + " characters)", 13, Theme.SubText));
            var first = Box("PIN");
            s.Children.Add(first);
            PasswordBox? second = null;
            if (confirm)
            {
                s.Children.Add(Ui.Text("The same PIN again", 13, Theme.SubText));
                second = Box("Confirm PIN");
                s.Children.Add(second);
            }
            extra?.Invoke(s);
            var error = Ui.Text("", 13, Theme.Danger, wrap: true);
            s.Children.Add(error);
            var cancel = new GlassButton(null, "Cancel");
            var ok = new GlassButton(null, confirm ? "Set PIN" : "Unlock", accent: true);
            void Accept()
            {
                var pin = first.Password;
                if (!NoteVault.IsAcceptablePin(pin)) { error.Text = $"Use at least {NoteVault.MinPinLength} characters, with no spaces at the ends."; return; }
                if (second is not null && second.Password != pin) { error.Text = "The two PINs aren't the same."; return; }
                done(pin);
            }
            cancel.Click += () => done(null);
            ok.Click += Accept;
            first.KeyDown += (_, e) => { if (e.Key == Key.Enter) { if (second is not null) second.Focus(); else Accept(); } };
            if (second is not null) second.KeyDown += (_, e) => { if (e.Key == Key.Enter) Accept(); };
            first.Loaded += (_, _) => first.Focus();
            s.Children.Add(SheetHost.Buttons(cancel, ok));
            return s;
        }, 480);
    }

    /// <summary>The first lock: choose a PIN (and Windows Hello, when this PC has it).</summary>
    async Task<bool> SetUpVault()
    {
        bool hello = await NotesLock.HelloAvailable();
        GlassCheckBox? useHello = null;
        var pin = await AskPin("Set up locked notes",
            "Locked notes are encrypted on disk and hidden from search and previews. Choose a PIN to unlock them" + (hello ? " (Windows Hello works too)." : ".") +
            " If you forget the PIN" + (hello ? " and Windows Hello stops working" : "") + ", locked notes can't be recovered.", confirm: true,
            extra: s =>
            {
                if (!hello) return;
                useHello = new GlassCheckBox("Unlock with Windows Hello", "Face, fingerprint or your Windows PIN; the Notes PIN still works", true) { Margin = new Thickness(0, 4, 0, 10) };
                s.Children.Add(useHello);
            });
        if (pin is null) return false;
        bool withHello = hello && (useHello?.IsChecked ?? false);
        try
        {
            var (vault, key) = await Task.Run(() => NoteVault.Create(pin, NotesLock.Protector, withHello));
            NotesLock.Save(vault);
            NotesLock.Remember(key);
            return true;
        }
        catch (Exception ex) { Log.Warn("Notes vault: " + ex.Message); Toast("Couldn't set up locked notes: " + ex.Message); return false; }
    }

    async Task LockActive()
    {
        if (_active is not { } tab) return;
        if (tab.IsLocked) { Toast("This note is already locked."); return; }
        if (!tab.IsQuickNote || tab.Path is not { } oldPath) { Toast("Only notes in the Notes list can be locked (New note, Ctrl+Alt+N)."); return; }
        if (NotesLock.Vault() is null) { if (!await SetUpVault()) return; }
        else if (!await UnlockKey("Unlock your locked notes to lock this one")) return;
        if (_active != tab) return;
        var lockedPath = Path.ChangeExtension(oldPath, NotesLock.Extension);
        for (int i = 2; File.Exists(lockedPath); i++) lockedPath = Path.Combine(Path.GetDirectoryName(oldPath)!, Path.GetFileNameWithoutExtension(oldPath) + $" ({i})" + NotesLock.Extension);
        try
        {
            var text = tab.Document.Text;
            await Task.Run(() =>
            {
                File.WriteAllBytes(lockedPath, NotesLock.Seal(text));
                NotesLock.Shred(oldPath);
                lock (HistoryGate) History.Delete(oldPath);
            });
            NotesApp.DeleteBuffer(tab);
            _bufferDirty.Remove(tab);
            tab.IsLocked = true;
            tab.SetPath(lockedPath);
            tab.Language = NotesSyntax.Get("Markdown");
            tab.Stamp = File.GetLastWriteTimeUtc(lockedPath).Ticks;
            tab.MarkClean();
            _side.ActivePath = lockedPath;
            _side.Rebuild();
            RebuildTabs();
            UpdateTitle();
            _sessionDirty = true;
            Toast("Note locked. It's hidden from search and previews; Lock now closes every locked note.");
        }
        catch (Exception ex) { Log.Warn("Notes lock: " + ex.Message); Toast("Couldn't lock the note: " + ex.Message); }
    }

    async Task RemoveLock()
    {
        if (_active is not { IsLocked: true, Path: { } lockedPath } tab) { Toast("This note isn't locked."); return; }
        if (!await Sheets.Confirm("Remove the lock?", "The note is saved as plain text again and shows in search and previews.", "Remove lock")) return;
        var plainPath = Path.ChangeExtension(lockedPath, ".md");
        for (int i = 2; File.Exists(plainPath); i++) plainPath = Path.Combine(Path.GetDirectoryName(lockedPath)!, Path.GetFileNameWithoutExtension(lockedPath) + $" ({i}).md");
        try
        {
            var text = tab.Document.Text;
            await Task.Run(() => { File.WriteAllText(plainPath, text); File.Delete(lockedPath); });
            tab.IsLocked = false;
            tab.SetPath(plainPath);
            tab.Language = NotesSyntax.Get("Markdown");
            tab.Stamp = File.GetLastWriteTimeUtc(plainPath).Ticks;
            tab.MarkClean();
            _side.ActivePath = plainPath;
            _side.Rebuild();
            RebuildTabs();
            UpdateTitle();
            ForgetKeyIfNoneOpen();
            Toast("Lock removed");
        }
        catch (Exception ex) { Toast("Couldn't remove the lock: " + ex.Message); }
    }

    /// <summary>Opens a locked note (asks for Windows Hello or the PIN when no locked note is open yet).</summary>
    async Task OpenLocked(string path)
    {
        if (!await UnlockKey("Unlock your locked note")) return;
        string? text;
        try { var file = await Task.Run(() => File.ReadAllText(path)); text = NotesLock.Open(file); }
        catch (Exception ex) { Toast("Couldn't open the locked note: " + ex.Message); return; }
        if (text is null) { Toast("This locked note couldn't be opened (it's damaged, or was locked with another key)."); ForgetKeyIfNoneOpen(); return; }
        foreach (var w in NotesApp.Windows)
            if (w.FindTab(path) is { } open) { w.Activate(open); if (w != this) w.Activate(); return; }
        var tab = new NotesTab(text) { IsLocked = true };
        tab.Document.UndoStack.ClearAll();
        tab.SetPath(path);
        tab.Language = NotesSyntax.Get("Markdown");
        try { tab.Stamp = File.GetLastWriteTimeUtc(path).Ticks; } catch { }
        tab.MarkClean();
        var replace = _active is { Path: null } a && a.Document.TextLength == 0 && !a.IsDirty ? a : null;
        AddTab(tab);
        if (replace is not null) { _tabs.Remove(replace); RebuildTabs(); }
        _ed.TextArea.Focus();
    }

    /// <summary>Saves and closes every locked note in every window, and wipes the key from memory.</summary>
    async Task LockNow()
    {
        foreach (var w in NotesApp.Windows.ToList())
            foreach (var t in w._tabs.Where(t => t.IsLocked).ToList()) await w.CloseTab(t);
        NotesLock.Forget();
        Toast("Locked notes are locked");
    }

    async Task ChangePin()
    {
        if (NotesLock.Vault() is not { } vault) { Toast("Locked notes aren't set up yet: lock a note first."); return; }
        if (!await UnlockKey("Unlock to change the PIN for locked notes") || NotesLock.Key is not { } key) return;
        var pin = await AskPin("New PIN for locked notes", "Type the new PIN twice.", confirm: true);
        if (pin is null) return;
        try
        {
            var k = (byte[])key.Clone();
            await Task.Run(() => vault.ChangePin(pin, k, NotesLock.Protector));
            CryptographicOperations.ZeroMemory(k);
            NotesLock.Save(vault);
            Toast("PIN changed");
        }
        catch (Exception ex) { Toast("Couldn't change the PIN: " + ex.Message); }
        ForgetKeyIfNoneOpen();
    }

    /// <summary>No locked note is open in any window: the key leaves memory.</summary>
    static void ForgetKeyIfNoneOpen()
    {
        if (!NotesApp.Windows.Any(w => w._tabs.Any(t => t.IsLocked))) NotesLock.Forget();
    }
}
