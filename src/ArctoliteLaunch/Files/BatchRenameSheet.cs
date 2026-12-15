using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Files;

namespace Arctolite.UI;

/// <summary>
/// Batch rename: pick a way to change the names (find and replace, add text, numbering, change case, or a pattern of
/// tokens like {taken:yyyy-MM-dd} {name} {n:000}), optionally a new extension, see every new name update as you type,
/// and apply them all at once. Names that can't be used are shown in red and stop Apply. Dates (modified, created and a
/// photo's date taken) are read in the background the first time a date token is used.
/// Returns the (old path, new path) pairs that were renamed, for undo; null when cancelled.
/// </summary>
public static class BatchRenameSheet
{
    public static Task<List<(string from, string to)>?> Show(SheetHost sheets, IReadOnlyList<FileItem> items)
    {
        var opts = new RenameOptions();
        var list = items.Select(i => (i.Path, i.IsFolder)).ToList();
        return sheets.Show<List<(string from, string to)>?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Rename " + FilePane.Count(items.Count), "Choose how the names change. The preview shows the new names before anything happens."));
            var modes = new ChoiceChips(new[] { "Find & replace", "Add text", "Numbers", "Change case", "Pattern" }, 0);
            root.Children.Add(modes);
            var options = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            root.Children.Add(options);
            var preview = new StackPanel();
            var summary = Ui.Text("", 13, Theme.SubText);
            summary.Margin = new Thickness(0, 14, 0, 6);
            root.Children.Add(summary);
            root.Children.Add(new Border
            {
                Child = new ScrollViewer { Content = preview, MaxHeight = 240, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly },
                Background = Theme.GlassFill, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 8, 12, 8),
            });
            var cancel = new GlassButton(null, "Cancel");
            var apply = new GlassButton(Glyph.Check, "Rename", accent: true);
            cancel.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(cancel, apply));

            List<RenamePlan> plans = new();
            // Dates for the date tokens: each item's modified date at first, then the full set (photos' date taken
            // too) once it has been read in the background.
            var meta = items.ToDictionary(i => i.Path, i => new RenameMeta(i.Modified, i.Modified), StringComparer.OrdinalIgnoreCase);
            bool datesRead = false, datesReading = false;
            void ReadDates()
            {
                if (datesRead || datesReading || !opts.UsesDates) return;
                datesReading = true;
                summary.Text = "Reading dates…";
                _ = Task.Run(() =>
                {
                    var read = new Dictionary<string, RenameMeta>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (path, folder) in list)
                    {
                        try
                        {
                            FileSystemInfo fi = folder ? new DirectoryInfo(path) : new FileInfo(path);
                            read[path] = new RenameMeta(fi.LastWriteTime, fi.CreationTime, folder ? null : ExifDate.TryRead(path));
                        }
                        catch { }
                    }
                    return read;
                }).ContinueWith(t =>
                {
                    datesReading = false;
                    datesRead = true;
                    if (t.Status == TaskStatus.RanToCompletion) foreach (var (k, v) in t.Result) meta[k] = v;
                    Update();
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            void Update()
            {
                preview.Children.Clear();
                string? problem = null;
                ReadDates();
                try { plans = BatchRename.Plan(list, opts, p => File.Exists(p) || Directory.Exists(p), p => meta.TryGetValue(p, out var m) ? m : null); }
                catch (ArgumentException ex) { plans = new(); problem = "That pattern isn't valid: " + ex.Message; }
                foreach (var p in plans.Take(300))
                {
                    var row = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
                    var old = Ui.Text(Path.GetFileName(p.From.TrimEnd('\\')), 13, Theme.SubText);
                    old.TextTrimming = TextTrimming.CharacterEllipsis;
                    row.Children.Add(old);
                    var nw = Ui.Text("→ " + p.NewName, 15, p.Error is not null ? Theme.Danger : p.Changes ? Theme.Text : Theme.SubText, p.Changes ? FontWeights.SemiBold : null);
                    nw.TextTrimming = TextTrimming.CharacterEllipsis;
                    row.Children.Add(nw);
                    if (p.Error is not null) row.Children.Add(Ui.Text(p.Error, 12, Theme.Danger));
                    preview.Children.Add(row);
                }
                if (plans.Count > 300) preview.Children.Add(Ui.Text($"…and {plans.Count - 300} more", 13, Theme.SubText));
                int bad = plans.Count(p => p.Error is not null), changes = plans.Count(p => p.Changes);
                summary.Text = problem ?? (bad > 0 ? $"{bad} name{(bad == 1 ? "" : "s")} can't be used — fix them to continue." : changes == 0 ? "Nothing changes yet." : $"{changes} of {plans.Count} will be renamed.");
                summary.Foreground = problem is not null || bad > 0 ? Theme.Danger : Theme.SubText;
                if (datesReading && problem is null) summary.Text = "Reading dates… " + summary.Text;
                bool ok = problem is null && bad == 0 && changes > 0 && !datesReading;
                apply.IsEnabled = ok;
                apply.Opacity = ok ? 1 : 0.5;
            }

            GlassTextBox? lastBox = null;
            GlassTextBox Box(string placeholder, string value, Action<string> set)
            {
                var b = new GlassTextBox(placeholder, value, 15) { Margin = new Thickness(0, 0, 0, 8) };
                b.Box.TextChanged += (_, _) => { set(b.Text); Update(); };
                b.Box.GotKeyboardFocus += (_, _) => lastBox = b;
                lastBox ??= b;
                return b;
            }
            // Tap a token to put it into the box you were typing in (at the cursor).
            FrameworkElement Tokens(params (string label, string token)[] tokens)
            {
                var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                foreach (var (label, token) in tokens)
                {
                    var t = new GlassButton(null, label) { MinHeight = 40, Margin = new Thickness(0, 0, 6, 6) };
                    t.ToolTip = token;
                    t.Click += () =>
                    {
                        if (lastBox is not { } box) return;
                        int at = Math.Clamp(box.Box.CaretIndex, 0, box.Box.Text.Length);
                        box.Box.Text = box.Box.Text.Insert(at, token);
                        box.Box.CaretIndex = at + token.Length;
                        box.Box.Focus();
                    };
                    wrap.Children.Add(t);
                }
                return wrap;
            }
            var dateTokens = new[] { ("Date taken", "{taken:yyyy-MM-dd}"), ("Modified", "{modified:yyyy-MM-dd}"), ("Created", "{created:yyyy-MM-dd}"), ("Today", "{today}") };
            FrameworkElement Switch(string label, bool on, Action<bool> set)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 8) };
                var sw = new ToggleSwitch(on);
                sw.Toggled += v => { set(v); Update(); };
                DockPanel.SetDock(sw, Dock.Right);
                row.Children.Add(sw);
                var t = Ui.Text(label, 15, Theme.Text);
                t.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(t);
                return row;
            }
            int Num(string text, int fallback) => int.TryParse(text.Trim(), out var n) ? n : fallback;
            FrameworkElement NumberRow()
            {
                var g = new UniformGrid3();
                g.Add(Box("Start at (1)", opts.NumberStart.ToString(), v => opts.NumberStart = Num(v, 1)));
                g.Add(Box("Step (1)", opts.NumberStep.ToString(), v => opts.NumberStep = Num(v, 1)));
                g.Add(Box("Digits (2)", opts.NumberPadding.ToString(), v => opts.NumberPadding = Math.Clamp(Num(v, 2), 1, 9)));
                return g;
            }

            void ShowMode(int m)
            {
                opts.Mode = (RenameMode)m;
                options.Children.Clear();
                lastBox = null;
                switch (opts.Mode)
                {
                    case RenameMode.Replace:
                        options.Children.Add(Box("Find", opts.Find, v => opts.Find = v));
                        options.Children.Add(Box("Replace with (empty removes it)", opts.ReplaceWith, v => opts.ReplaceWith = v));
                        options.Children.Add(Switch("Use a regular expression ($1 for groups)", opts.UseRegex, v => opts.UseRegex = v));
                        options.Children.Add(Switch("Match upper and lower case", opts.MatchCase, v => opts.MatchCase = v));
                        break;
                    case RenameMode.AddText:
                        options.Children.Add(Box("Add before the name", opts.Prefix, v => opts.Prefix = v));
                        options.Children.Add(Box("Add after the name", opts.Suffix, v => opts.Suffix = v));
                        options.Children.Add(Tokens(dateTokens));
                        break;
                    case RenameMode.Number:
                        options.Children.Add(Box("New name (empty keeps each name)", opts.NumberBase, v => opts.NumberBase = v));
                        options.Children.Add(Tokens(dateTokens));
                        options.Children.Add(NumberRow());
                        break;
                    case RenameMode.Case:
                        var chips = new ChoiceChips(new[] { "lower case", "UPPER CASE", "Title Case", "Sentence case" }, (int)opts.Case);
                        chips.SelectionChanged += i => { opts.Case = (RenameCase)i; Update(); };
                        options.Children.Add(chips);
                        break;
                    case RenameMode.Pattern:
                        options.Children.Add(Box("Pattern, like {taken:yyyy-MM-dd} {name} {n:000}", opts.Pattern, v => opts.Pattern = v));
                        options.Children.Add(Tokens(new[] { ("Name", "{name}"), ("Number", "{n:000}"), ("Folder", "{parent}"), ("Extension", "{ext}") }.Concat(dateTokens).ToArray()));
                        options.Children.Add(NumberRow());
                        break;
                }
                options.Children.Add(Switch("Keep the file extension (.jpg, .docx…)", opts.KeepExtension, v => opts.KeepExtension = v));
                var extBox = Box("New extension, like jpg (empty removes it)", opts.NewExtension, v => opts.NewExtension = v);
                extBox.Visibility = opts.ChangeExtension ? Visibility.Visible : Visibility.Collapsed;
                options.Children.Add(Switch("Change the extension", opts.ChangeExtension, v => { opts.ChangeExtension = v; extBox.Visibility = v ? Visibility.Visible : Visibility.Collapsed; }));
                options.Children.Add(extBox);
                Update();
            }
            modes.SelectionChanged += ShowMode;
            ShowMode(0);

            apply.Click += () =>
            {
                if (!apply.IsEnabled) return;
                try { done(BatchRename.Apply(plans)); }
                catch (Exception ex)
                {
                    summary.Text = "Couldn't rename (nothing was changed): " + ex.Message;
                    summary.Foreground = Theme.Danger;
                }
            };
            return root;
        }, 640);
    }

    /// <summary>Three boxes side by side.</summary>
    sealed class UniformGrid3 : Grid
    {
        public UniformGrid3() { for (int i = 0; i < 3; i++) ColumnDefinitions.Add(new ColumnDefinition()); }
        public void Add(FrameworkElement e)
        {
            SetColumn(e, Children.Count);
            e.Margin = new Thickness(Children.Count == 0 ? 0 : 8, 0, 0, 8);
            Children.Add(e);
        }
    }
}
