using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Arctolite.Core.Apps.Photos;
using Arctolite.Core.Install;
using Arctolite.Services;
using Arctolite.UI.Apps.Whiteboard;
using Arctolite.UI.Photos;

namespace Arctolite.UI;

/// <summary>
/// "Export my data": one sheet that finds what the person made in Arctolite's apps (<see cref="DataExport.Plan"/>,
/// off the UI thread), shows what will go in, lets them choose where the zip goes (the Desktop unless they change
/// it), then writes it with progress and Cancel. Offered by Uninstall, Reset everything (the confirmation sheet) and
/// Settings › Backup.
/// </summary>
public static class DataExportUi
{
    /// <summary>Shows the export sheet. True when a zip was saved.</summary>
    public static async Task<bool> RunAsync(SheetHost sheets, Func<string, Task<string?>> pickFolder, Action<string> toast)
    {
        using var cts = new CancellationTokenSource();
        using var renderer = new DataExportRenderer();
        string? saved = null;
        await sheets.Show<bool>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Export my data", "One zip with what you made in Arctolite's apps, in files any PC or phone opens: notes and transcripts as text, voice memos as recorded, boards as PNG and PDF, edited photos as JPG, highlights, calendars and reminders (.ics, .csv), saved places, podcasts, feeds and bookmarks."));
            var status = Ui.Text("Looking for your data…", 14, Theme.Text, wrap: true);
            status.Margin = new Thickness(0, 4, 0, 8);
            s.Children.Add(status);
            var list = new StackPanel();
            s.Children.Add(new ScrollViewer { Content = list, MaxHeight = 200, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Margin = new Thickness(0, 0, 0, 8) });

            // Options: off by default, so the zip holds only everyday formats.
            var options = ExportOptions.Default;
            var mdSwitch = new ToggleSwitch(false) { IsEnabled = false };
            var ownSwitch = new ToggleSwitch(false) { IsEnabled = false };
            s.Children.Add(OptionRow("Also include Markdown", "Notes, highlights and bookmarks as .md too, beside the .txt files.", mdSwitch));
            s.Children.Add(OptionRow("Also include Arctolite's own files", "To restore into Arctolite later: boards (.arcboard), photo edit recipes and the apps' lists. Other apps don't open these.", ownSwitch));

            // Where it goes: the Desktop unless changed.
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(folder)) folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var where = new DockPanel { Margin = new Thickness(0, 4, 0, 10) };
            var change = new GlassButton(Glyph.FolderOpen, "Change…", glyphSize: 14);
            DockPanel.SetDock(change, Dock.Right);
            where.Children.Add(change);
            var whereText = Ui.Text("", 13.5, Theme.SubText, wrap: true);
            whereText.VerticalAlignment = VerticalAlignment.Center;
            where.Children.Add(whereText);
            void ShowWhere() => whereText.Text = "Save to: " + folder;
            ShowWhere();
            s.Children.Add(where);

            // Progress: a track and a fill (plain property values; no shared brush is frozen or animated).
            var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Theme.Track, Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
            var fill = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Theme.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            track.Child = fill;
            s.Children.Add(track);
            var foot = Ui.Text("Not included: caches, downloaded AI models, voices, offline maps, mail (it stays on your mail server), browser history, passwords and keys. A README.txt in the zip explains each part.", 12, Theme.SubText, wrap: true);
            foot.Margin = new Thickness(0, 0, 0, 4);
            s.Children.Add(foot);

            var cancel = new GlassButton(null, "Cancel");
            var export = new GlassButton(Glyph.Upload, "Export", accent: true) { IsEnabled = false };
            var show = new GlassButton(Glyph.FolderOpen, "Show in File Explorer") { Visibility = Visibility.Collapsed };
            var close = new GlassButton(Glyph.Check, "Done", accent: true) { Visibility = Visibility.Collapsed };
            s.Children.Add(SheetHost.Buttons(cancel, show, export, close));

            ExportPlan? plan = null;
            bool running = false;

            // What goes in with the options chosen (the plan holds every option's files; nothing is read again).
            void ShowPlan()
            {
                if (plan is null) return;
                plan.Options = options;
                list.Children.Clear();
                var summary = plan.Summary();
                if (summary.Count == 0)
                {
                    status.Text = plan.OnlyOwnFiles ? "Only Arctolite's own files were found: switch them on below to export them." : "There's nothing to export yet: none of the apps has anything saved.";
                    export.IsEnabled = false;
                    return;
                }
                var included = plan.Included;
                status.Text = $"{included.Count} file{(included.Count == 1 ? "" : "s")}, about {Size(plan.TotalBytes)}:";
                foreach (var (app, n) in summary)
                    list.Children.Add(Ui.Text($"•  {app}: {n} file{(n == 1 ? "" : "s")}{Formats(included.Where(e => e.App == app))}", 14, Theme.Text, wrap: true));
                if (plan.LockedNotes > 0)
                {
                    var t = Ui.Text($"{plan.LockedNotes} locked note{(plan.LockedNotes == 1 ? " is" : "s are")} exported still encrypted, as stored: they open only in Arctolite Notes on this PC and Windows account, with your PIN. For a copy anyone can read, export each one from Notes first.", 12.5, Theme.SubText, wrap: true);
                    t.Margin = new Thickness(0, 6, 0, 0);
                    list.Children.Add(t);
                }
                export.IsEnabled = !running;
            }
            mdSwitch.Toggled += on => { options = options with { AlsoMarkdown = on }; ShowPlan(); };
            ownSwitch.Toggled += on => { options = options with { AlsoOwnFiles = on }; ShowPlan(); };
            cancel.Click += () => { if (running) { cts.Cancel(); status.Text = "Cancelling…"; cancel.IsEnabled = false; } else done(false); };
            close.Click += () => done(true);
            show.Click += () => { if (saved is not null) try { Platform.Shell.OpenFolderAndSelect(saved); } catch (Exception ex) { Log.Info("Export reveal: " + ex.Message); } };
            change.Click += async () =>
            {
                if (running) return;
                var f = await pickFolder("Where should the export go?");
                if (f is null) return;
                folder = f;
                ShowWhere();
            };

            async void Plan()
            {
                try
                {
                    var roots = ArctoliteFootprint.ExportRoots(DataReset.Roots(), Storage.AppsRoot);
                    plan = await Task.Run(() => DataExport.Plan(roots, options, renderer, cts.Token), cts.Token);
                    mdSwitch.IsEnabled = ownSwitch.IsEnabled = true;
                    ShowPlan();
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Log.Warn("Export plan: " + ex.Message); status.Text = "Your data couldn't be read: " + ex.Message; }
            }

            export.Click += async () =>
            {
                if (running || plan is null) return;
                running = true;
                export.IsEnabled = false;
                change.IsEnabled = false;
                mdSwitch.IsEnabled = ownSwitch.IsEnabled = false;
                plan.Options = options;
                track.Visibility = Visibility.Visible;
                var target = UniquePath(Path.Combine(folder, DataExport.DefaultFileName(DateTime.Now)));
                var partial = target + ".partial";
                var ui = new Progress<ExportProgress>(p =>
                {
                    fill.Width = track.ActualWidth * Math.Clamp(p.TotalBytes <= 0 ? 0 : (double)p.Bytes / p.TotalBytes, 0, 1);
                    if (p.Current.Length > 0 && !cts.IsCancellationRequested) status.Text = $"{(IsDrawn(p.Current) ? "Drawing" : "Exporting")} {p.Files + 1} of {p.TotalFiles}: {p.Current}";
                });
                var throttled = new Throttled(ui);
                var p0 = plan;
                try
                {
                    await Task.Run(() =>
                    {
                        Directory.CreateDirectory(folder);
                        using (var fs = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
                            DataExport.Write(p0, fs, DateTime.Now, Storage.Version, throttled, cts.Token);
                        File.Move(partial, target, overwrite: false);
                    }, cts.Token);
                    saved = target;
                    fill.Width = track.ActualWidth;
                    status.Text = "Saved: " + Path.GetFileName(target);
                    list.Children.Clear();
                    list.Children.Add(Ui.Text(target, 13, Theme.SubText, wrap: true));
                    cancel.Visibility = Visibility.Collapsed;
                    show.Visibility = Visibility.Visible;
                    close.Visibility = Visibility.Visible;
                    Log.Note($"Data exported ({p0.Included.Count} files; Markdown {p0.Options.AlsoMarkdown}, own files {p0.Options.AlsoOwnFiles})");
                }
                catch (Exception ex)
                {
                    _ = Task.Run(() => { try { File.Delete(partial); } catch { } });
                    bool cancelled = ex is OperationCanceledException;
                    if (!cancelled) Log.Warn("Export: " + ex.Message);
                    status.Text = cancelled ? "Cancelled. Nothing was saved." : "The export couldn't be saved: " + ex.Message;
                    track.Visibility = Visibility.Collapsed;
                    cancel.IsEnabled = true;
                    cancel.Visibility = Visibility.Collapsed;
                    close.Visibility = Visibility.Visible;
                }
                finally { running = false; }
            };
            s.Loaded += (_, _) => Plan();
            return s;
        }, 600);
        cts.Cancel(); // closed while working (tapped outside): stop; the partial file is removed above
        if (saved is not null) toast("Your data was exported");
        return saved is not null;
    }

    static FrameworkElement OptionRow(string text, string sub, ToggleSwitch t)
    {
        var d = new DockPanel { Margin = new Thickness(0, 2, 0, 6) };
        DockPanel.SetDock(t, Dock.Right);
        d.Children.Add(t);
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        sp.Children.Add(Ui.Text(text, 15, Theme.Text));
        sp.Children.Add(Ui.Text(sub, 12, Theme.SubText, wrap: true));
        d.Children.Add(sp);
        System.Windows.Automation.AutomationProperties.SetName(t, text);
        return d;
    }

    /// <summary>" (.txt, .pdf, .png)": the kinds of file an app's part of the zip has.</summary>
    static string Formats(IEnumerable<ExportEntry> entries)
    {
        var kinds = entries.Select(e => e.Part == ExportPart.Own ? "Arctolite files" : Path.GetExtension(e.ZipPath).ToLowerInvariant())
            .Where(x => x.Length > 0).Distinct().Take(5).ToList();
        return kinds.Count == 0 ? "" : " (" + string.Join(", ", kinds) + ")";
    }

    static bool IsDrawn(string zipPath) => !zipPath.StartsWith(DataExport.OwnFolder + "/", StringComparison.Ordinal) &&
        (zipPath.StartsWith("Whiteboard/", StringComparison.Ordinal) || zipPath.StartsWith("Photos/Edited photos/", StringComparison.Ordinal));

    static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            var p = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(p)) return p;
        }
    }

    static string Size(long bytes) => bytes switch
    {
        < 1024 * 1024 => $"{Math.Max(1, bytes / 1024)} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.#} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.##} GB",
    };

    /// <summary>Passes progress on at most ten times a second (a big recording reports every 64 KB), and always the last one.</summary>
    sealed class Throttled(IProgress<ExportProgress> inner) : IProgress<ExportProgress>
    {
        readonly Stopwatch _clock = Stopwatch.StartNew();
        long _last = -1000;

        public void Report(ExportProgress value)
        {
            long now = _clock.ElapsedMilliseconds;
            if (now - Interlocked.Read(ref _last) < 100 && value.Files < value.TotalFiles) return;
            Interlocked.Exchange(ref _last, now);
            inner.Report(value);
        }
    }
}

/// <summary>
/// Draws boards and edited photos for "Export my data" on a background STA thread of its own (WPF drawing needs one;
/// the UI thread is never used). The export's writer thread waits for each drawing. A drawing that fails is logged and
/// returns null, and the export puts that board's or photo's Arctolite file in instead.
/// </summary>
public sealed class DataExportRenderer : IExportRenderer, IDisposable
{
    readonly StaWorker _sta = new("Export drawing");

    public DataExportRenderer()
    {
        // Theme's shared brushes belong to the UI thread: make sure they're made there (not first on the drawing
        // thread). Outside the app (the uninstaller) there's no UI thread and no "pack:" scheme yet: register it so
        // the built-in fonts resolve.
        if (!UriParser.IsKnownScheme("pack"))
            try { UriParser.Register(new GenericUriParser(GenericUriParserOptions.GenericAuthority), "pack", -1); } catch { }
        try { _ = Theme.UiFont; } catch (Exception ex) { Log.Info("Export drawing fonts: " + ex.Message); }
    }

    public BoardPictures? RenderBoard(string boardFile, CancellationToken ct) =>
        Wait(() => BoardFileRender.Render(boardFile, ct), "board " + Path.GetFileName(boardFile), ct);

    public byte[]? RenderEditedPhoto(string photo, string recipeFile, CancellationToken ct) =>
        Wait(() =>
        {
            using var fs = new FileStream(recipeFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(fs);
            return EditRecipe.FromJson(r.ReadToEnd()) is { } recipe ? PhotoEditIo.RenderJpeg(photo, recipe, ct) : null;
        }, "photo " + Path.GetFileName(photo), ct);

    T? Wait<T>(Func<T?> draw, string what, CancellationToken ct) where T : class
    {
        var task = _sta.Run(() =>
        {
            try { return draw(); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Log.Warn($"Export drawing {what}: {ex.Message}"); return null; }
        });
        return task.WaitAsync(ct).GetAwaiter().GetResult();
    }

    public void Dispose() => _sta.Dispose();
}
