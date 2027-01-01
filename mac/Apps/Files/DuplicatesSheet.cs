using Arctolite.Core.Files;
using Arctolite.Files;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Duplicate finder: looks through a folder (and everything in it) in the background for files with exactly the same
/// contents (size, then a quick hash of the start and end, then SHA-256 of the whole file), with progress and Cancel.
/// Results come in groups; "Keep newest" / "Keep oldest" tick every copy but one in each group, and the ticked
/// files go to the Trash (so they can be restored, or undone with ⌘Z).
/// </summary>
public static class DuplicatesSheet
{
    /// <param name="trash">Sends files to the Trash; returns the ones that are gone.</param>
    /// <param name="reveal">Shows a file in Arctolite Files.</param>
    public static async Task Show(Window owner, SheetHost sheets, string folder, bool hidden, Func<IReadOnlyList<DupFile>, Task<List<string>>> trash, Action<string> reveal)
    {
        CancellationTokenSource? cts = null;
        await sheets.Show<bool?>(done =>
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var top = new StackPanel();
            var header = SheetHost.Header("Find duplicate files", Names.Shown(Spots.Short(folder)));
            top.Children.Add(header);
            var subtitle = header.Children.OfType<TextBlock>().Skip(1).FirstOrDefault();
            var controls = new WrapPanel();
            var pick = new GlassButton("sf:folder", "Choose folder…") { Margin = new Thickness(0, 0, 8, 8) };
            var hiddenBox = new GlassCheckBox("Include hidden files", null, hidden) { Margin = new Thickness(0, 0, 8, 8) };
            var start = new GlassButton("sf:magnifyingglass", "Find duplicates", accent: true) { Margin = new Thickness(0, 0, 8, 8) };
            controls.Children.Add(pick);
            controls.Children.Add(hiddenBox);
            controls.Children.Add(start);
            top.Children.Add(controls);
            var status = Ui.Text("", 14, Skin.SubText, wrap: true);
            top.Children.Add(status);
            var fill = new Border { Background = Skin.AccentBrush, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            var track = new Grid { Height = 8, Margin = new Thickness(0, 8, 0, 8), Visibility = Visibility.Collapsed };
            track.Children.Add(new Border { Background = Skin.Track, CornerRadius = new CornerRadius(4) });
            track.Children.Add(fill);
            top.Children.Add(track);
            var quick = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
            top.Children.Add(quick);
            Grid.SetRow(top, 0);
            root.Children.Add(top);

            var results = new StackPanel();
            var scroll = new ScrollViewer { Content = results, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 120 };
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            var close = new GlassButton(null, "Close");
            close.Click += () => done(true);
            var delete = new GlassButton("sf:trash", "Move ticked to the Trash", danger: true) { IsEnabled = false, Opacity = 0.5 };
            var buttons = SheetHost.Buttons(delete, close);
            Grid.SetRow(buttons, 2);
            root.Children.Add(buttons);
            root.Height = Math.Max(420, (sheets.ActualHeight > 0 ? sheets.ActualHeight : 800) - 120);

            var checks = new List<(GlassCheckBox box, DupFile file, DuplicateGroup group)>();
            void Count()
            {
                var ticked = checks.Where(c => c.box.IsChecked).ToList();
                long bytes = ticked.Sum(c => c.file.Size);
                delete.Text = ticked.Count == 0 ? "Move ticked to the Trash" : $"Move {Words.Count(ticked.Count)} ({Words.Size(bytes)}) to the Trash";
                delete.IsEnabled = ticked.Count > 0;
                delete.Opacity = ticked.Count > 0 ? 1 : 0.5;
            }
            void Keep(Func<DuplicateGroup, DupFile> keeper)
            {
                foreach (var g in checks.GroupBy(c => c.group))
                {
                    var keep = keeper(g.Key);
                    foreach (var c in g) c.box.IsChecked = c.file != keep;
                }
                Count();
            }
            GlassButton Quick(string text, Action act)
            {
                var b = new GlassButton(null, text) { Margin = new Thickness(0, 0, 8, 8) };
                b.Click += act;
                quick.Children.Add(b);
                return b;
            }
            Quick("Keep newest", () => Keep(g => g.Files.MaxBy(f => f.Modified)!));
            Quick("Keep oldest", () => Keep(g => g.Files.MinBy(f => f.Modified)!));
            Quick("Untick all", () => { foreach (var c in checks) c.box.IsChecked = false; Count(); });

            void ShowResults(List<DuplicateGroup> groups)
            {
                results.Children.Clear();
                checks.Clear();
                long wasted = groups.Sum(g => g.Wasted);
                status.Text = groups.Count == 0 ? "No duplicates found." : $"{(groups.Count == 1 ? "1 group" : $"{groups.Count:N0} groups")} of identical files · {Words.Size(wasted)} could be freed";
                quick.Visibility = groups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                foreach (var g in groups.Take(300))
                {
                    var head = Ui.Text($"{Words.Size(g.Size)} × {g.Files.Count}", 14, Skin.SubText, FontWeights.SemiBold);
                    head.Margin = new Thickness(4, 14, 0, 4);
                    results.Children.Add(head);
                    foreach (var f in g.Files.OrderByDescending(f => f.Modified))
                    {
                        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
                        var show = new GlassButton("sf:folder", null, circle: true, glyphSize: 14) { Width = 46, Height = 46, MinWidth = 46, MinHeight = 46 };
                        AutomationProperties.SetName(show, "Show in Files");
                        show.ToolTip = "Show in Files";
                        var path = f.Path;
                        show.Click += () => reveal(path);
                        DockPanel.SetDock(show, Dock.Right);
                        row.Children.Add(show);
                        var box = new GlassCheckBox(Names.Shown(Disk.Name(f.Path)), $"{Names.Shown(Spots.Short(Disk.Parent(f.Path)))} · {Words.Date(f.Modified.ToLocalTime())}", false);
                        box.Changed += _ => Count();
                        row.Children.Add(box);
                        results.Children.Add(row);
                        checks.Add((box, f, g));
                    }
                }
                if (groups.Count > 300) results.Children.Add(Ui.Text($"…and {groups.Count - 300} more groups (the biggest are shown).", 13, Skin.SubText));
                Count();
            }

            async void Run()
            {
                cts?.Cancel();
                var my = cts = new CancellationTokenSource();
                results.Children.Clear();
                checks.Clear();
                quick.Visibility = Visibility.Collapsed;
                Count();
                track.Visibility = Visibility.Visible;
                fill.Width = 0;
                start.Text = "Cancel";
                status.Text = "Looking at files…";
                var progress = new Progress<DupProgress>(p =>
                {
                    if (my.IsCancellationRequested) return;
                    status.Text = p.Fraction >= 0 ? $"{p.Phase} {p.Fraction:P0}" : p.Phase;
                    fill.Width = p.Fraction >= 0 ? track.ActualWidth * p.Fraction : 0;
                });
                bool withHidden = hiddenBox.IsChecked;
                var dir = folder;
                try
                {
                    var groups = await Task.Run(() => DuplicateFinder.Find(dir, withHidden, progress, my.Token), my.Token);
                    if (my != cts) return;
                    // What's inside apps, libraries and other packages belongs to them. Links aren't copies, and two names of one file are one file.
                    groups = groups.Select(g => g with { Files = g.Files.Where(f => !Packages.Within(f.Path, dir) && !f.Path.Contains("/.git/")).Select(f => (f, Is: Disk.Peek(f.Path))).Where(x => x.Is.Kind == Kind.File).DistinctBy(x => (x.Is.Dev, x.Is.Ino)).Select(x => x.f).ToList() }).Where(g => g.Files.Count > 1).ToList();
                    ShowResults(groups);
                }
                catch (OperationCanceledException) { if (my == cts) status.Text = "Stopped."; }
                catch (Exception ex) { if (my == cts) status.Text = "Couldn't finish: " + ex.Message; }
                finally
                {
                    if (my == cts) { track.Visibility = Visibility.Collapsed; start.Text = "Find duplicates"; cts = null; }
                }
            }
            start.Click += () => { if (cts is not null) cts.Cancel(); else Run(); };
            pick.Click += async () =>
            {
                if (await Pick.Folder(owner, "Look for duplicates in…") is not { } chosen) return;
                folder = chosen;
                if (subtitle is not null) subtitle.Text = Names.Shown(Spots.Short(folder));
                results.Children.Clear();
                checks.Clear();
                status.Text = "";
                Count();
            };
            delete.Click += async () =>
            {
                var ticked = checks.Where(c => c.box.IsChecked).ToList();
                if (ticked.Count == 0) return;
                // Never every copy of a group by accident.
                if (ticked.GroupBy(c => c.group).Any(g => g.Count() == g.Key.Files.Count)
                    && !await sheets.Confirm("Delete every copy?", "For some files you've ticked all the copies, so none would be left outside the Trash.", "Delete them all", danger: true)) return;
                // The ones that stay must still be what they were: otherwise the "copy" could be the last one.
                bool Same(DupFile f) => Disk.Peek(f.Path) is { Kind: Kind.File } s && s.Size == f.Size && Math.Abs((s.Modified - f.Modified.ToLocalTime()).TotalSeconds) < 1;
                var unsafe_ = ticked.GroupBy(c => c.group).Where(g => g.Count() < g.Key.Files.Count && !g.Key.Files.Except(g.Select(c => c.file)).Any(Same)).Select(g => g.Key).ToHashSet();
                if (unsafe_.Count > 0) { status.Text = "Some files changed since they were compared. Look for duplicates again."; ticked.RemoveAll(c => unsafe_.Contains(c.group)); if (ticked.Count == 0) return; }
                var gone = await trash(ticked.Select(c => c.file).ToList());
                var goneSet = new HashSet<string>(gone, StringComparer.Ordinal);
                var left = checks.Select(c => c.group).Distinct()
                    .Select(g => g with { Files = g.Files.Where(f => !goneSet.Contains(f.Path)).ToList() })
                    .Where(g => g.Files.Count > 1).ToList();
                ShowResults(left);
                status.Text = $"Moved {Words.Count(gone.Count)} to the Trash. " + status.Text;
            };
            return root;
        }, 860);
        cts?.Cancel();
    }
}
