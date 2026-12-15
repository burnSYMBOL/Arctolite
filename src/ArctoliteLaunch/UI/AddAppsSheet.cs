using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Models;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// The quickest way to put apps on Home: a touch-friendly grid of every app that isn't there yet.
/// Tap to select several, then Add. Also one-tap entry points for a program file, website or other shortcut.
/// </summary>
public static class AddAppsSheet
{
    public static Task<bool?> Show(ILauncherHost host)
    {
        var vm = host.Vm;
        Action<string>? iconHook = null;
        var task = host.Sheets.Show<bool?>(done =>
        {
            var selected = new List<string>();
            var images = new Dictionary<string, Image>();
            var root = new DockPanel();

            var head = SheetHost.Header("Add apps to Home", "Tap the apps you want, then Add. Everything else stays in search.");
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            // Quick actions for things that aren't installed apps.
            var quick = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            GlassButton Q(string glyph, string text, Func<Task> act)
            {
                var b = new GlassButton(glyph, text, glyphSize: 14) { Margin = new Thickness(0, 0, 8, 8) };
                b.Click += async () => await act();
                quick.Children.Add(b);
                return b;
            }
            Q(Glyph.FolderOpen, "Browse for a program…", async () =>
            {
                var p = await host.PickFile("Programs and shortcuts|*.exe;*.lnk;*.url;*.appref-ms;*.bat;*.cmd;*.ps1;*.vbs|All files|*.*", "Choose a program");
                if (p is null) return;
                done(true);
                AddFile(host, p);
            });
            Q(Glyph.Pin, "Website, folder or other…", () => { done(true); return host.EditShortcut(null); });
            Q(Glyph.Library, "Manage all apps…", () => { done(true); return host.BrowseLibrary(); });
            DockPanel.SetDock(quick, Dock.Top);
            root.Children.Add(quick);

            var tools = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var sort = new ChoiceChips(new[] { "A–Z", "Newest first" }, 0) { VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(sort, Dock.Right);
            tools.Children.Add(sort);
            var filter = new GlassTextBox("Search apps", "") { Margin = new Thickness(0, 0, 12, 0) };
            tools.Children.Add(filter);
            DockPanel.SetDock(tools, Dock.Top);
            root.Children.Add(tools);

            var cancel = new GlassButton(null, "Cancel");
            var add = new GlassButton(Glyph.Add, "Add", accent: true) { IsEnabled = false };
            var selectAll = new GlassButton(null, "Select all shown");
            cancel.Click += () => done(false);
            add.Click += () =>
            {
                var ids = selected.ToList();
                done(true);
                vm.AddManyToHome(ids);
            };
            var buttons = SheetHost.Buttons(selectAll, cancel, add);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);

            var grid = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
            var empty = Ui.Text("", 15, Theme.SubText, wrap: true);
            empty.Margin = new Thickness(4, 20, 4, 20);
            var body = new StackPanel();
            body.Children.Add(empty);
            body.Children.Add(grid);
            var scroll = new ScrollViewer
            {
                Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly,
                Height = Math.Max(280, host.OwnerWindow.ActualHeight * 0.5),
            };
            root.Children.Add(scroll);

            void UpdateButton()
            {
                add.IsEnabled = selected.Count > 0;
                add.Text = selected.Count switch { 0 => "Add", 1 => "Add 1 app", var n => $"Add {n} apps" };
            }

            List<AppEntry> shown = new();
            var tiles = new Dictionary<string, Border>();

            void Paint(string id)
            {
                if (!tiles.TryGetValue(id, out var t)) return;
                bool on = selected.Contains(id);
                t.Background = on ? Theme.AccentSoft : Brushes.Transparent;
                t.BorderBrush = on ? Theme.AccentBrush : Brushes.Transparent;
                if (t.Tag is TextBlock check) check.Visibility = on ? Visibility.Visible : Visibility.Hidden;
                AutomationProperties.SetItemStatus(t, on ? "Selected" : "");
            }

            void Toggle(string id)
            {
                if (!selected.Remove(id)) selected.Add(id);
                Paint(id);
                UpdateButton();
            }

            Border Tile(AppEntry a)
            {
                var name = vm.Library.DisplayName(a);
                var img = new Image { Width = 56, Height = 56, Source = vm.Icons.Get(a, name), HorizontalAlignment = HorizontalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                images[a.Id] = img;
                var check = new TextBlock
                {
                    Text = Glyph.Check, FontFamily = Theme.IconFont, FontSize = 14, Foreground = Theme.OnAccent, Background = Theme.AccentBrush,
                    Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Visibility = Visibility.Hidden,
                };
                var label = new TextBlock
                {
                    Text = name, FontSize = Theme.Fs(12.5), Foreground = Theme.Text, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = Theme.Fs(12.5) * 2.7, Margin = new Thickness(0, 6, 0, 0),
                };
                var stack = new StackPanel();
                stack.Children.Add(img);
                stack.Children.Add(label);
                var g = new Grid();
                g.Children.Add(stack);
                g.Children.Add(check);
                var b = new Border
                {
                    Width = 116, Padding = new Thickness(8, 10, 8, 8), Margin = new Thickness(3), CornerRadius = new CornerRadius(16),
                    BorderThickness = new Thickness(2), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                    Child = g, Tag = check, Focusable = true, Cursor = Cursors.Hand,
                };
                AutomationProperties.SetName(b, name);
                var id = a.Id;
                b.MouseLeftButtonUp += (_, e) => { e.Handled = true; Toggle(id); };
                b.KeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) { e.Handled = true; Toggle(id); } };
                return b;
            }

            void Fill()
            {
                grid.Children.Clear();
                tiles.Clear();
                images.Clear();
                var q = filter.Text.Trim();
                var apps = vm.Library.SearchableApps()
                    .Where(a => !vm.IsOnHome(a.Id))
                    .Where(a => q.Length == 0 || vm.Library.DisplayName(a).Contains(q, StringComparison.CurrentCultureIgnoreCase)
                                || (a.Publisher?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false));
                apps = sort.Selected == 1
                    ? apps.OrderByDescending(a => vm.Data.User.Find(a.Id)?.FirstSeen ?? a.InstalledAt ?? DateTime.MinValue)
                    : apps.OrderBy(a => vm.Library.DisplayName(a), StringComparer.CurrentCultureIgnoreCase);
                shown = apps.Take(400).ToList();
                foreach (var a in shown)
                {
                    var t = Tile(a);
                    tiles[a.Id] = t;
                    grid.Children.Add(t);
                    Paint(a.Id);
                }
                empty.Text = shown.Count == 0
                    ? (q.Length > 0 ? $"No apps match \"{q}\" that aren't already on Home." : "Every app is already on your Home screen. Use Browse for a program to add something else.")
                    : "";
                empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            selectAll.Click += () =>
            {
                bool all = shown.Count > 0 && shown.All(a => selected.Contains(a.Id));
                foreach (var a in shown)
                {
                    if (all) selected.Remove(a.Id);
                    else if (!selected.Contains(a.Id)) selected.Add(a.Id);
                    Paint(a.Id);
                }
                UpdateButton();
            };

            iconHook = id =>
            {
                if (images.TryGetValue(id, out var img) && vm.Library.Get(id) is { } a)
                    img.Source = vm.Icons.Get(a, vm.Library.DisplayName(a));
            };
            vm.Icons.IconReady += iconHook;

            var debounce = new Debouncer(TimeSpan.FromMilliseconds(150));
            filter.Box.TextChanged += (_, _) => debounce.Run(Fill);
            sort.SelectionChanged += _ => Fill();
            Fill();
            UpdateButton();
            return root;
        }, 820);
        task.ContinueWith(_ => { if (iconHook is not null) vm.Icons.IconReady -= iconHook; }, TaskScheduler.FromCurrentSynchronizationContext());
        return task;
    }

    /// <summary>Adds a program/file the user picked. If it's an app Arctolite Launch already knows, that app is added instead of a duplicate.</summary>
    /// <summary>The app Arctolite Launch already knows for a file (its exe, its target, or what a shortcut points to).</summary>
    public static Core.Models.AppEntry? KnownApp(ILauncherHost host, string path)
    {
        var all = host.Vm.Library.All;
        var hit = all.FirstOrDefault(a => string.Equals(a.ExecutablePath, path, StringComparison.OrdinalIgnoreCase) || string.Equals(a.Target, path, StringComparison.OrdinalIgnoreCase));
        if (hit is null && path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && Platform.Shell.ReadLink(path)?.Target is { } t)
            hit = all.FirstOrDefault(a => string.Equals(a.ExecutablePath, t, StringComparison.OrdinalIgnoreCase));
        return hit;
    }

    /// <summary>Adds a dropped or picked file to Home and returns the app id (an existing app when Arctolite Launch knows it).</summary>
    public static string? AddFile(ILauncherHost host, string path)
    {
        var vm = host.Vm;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var known = KnownApp(host, path);
        if (known is not null)
        {
            if (vm.IsOnHome(known.Id)) host.Toast($"{vm.Library.DisplayName(known)} is already on Home");
            else vm.AddToHome(known.Id);
            return known.Id;
        }
        string name = Path.GetFileNameWithoutExtension(path);
        if (ext == ".exe")
        {
            try { var d = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); if (!string.IsNullOrEmpty(d) && d.Length <= 60) name = d; } catch { }
        }
        var entry = new AppEntry
        {
            Name = name,
            Target = path,
            Kind = ext switch
            {
                ".exe" or ".lnk" or ".appref-ms" or ".url" => EntryKind.Executable,
                ".bat" or ".cmd" or ".ps1" or ".vbs" => EntryKind.Script,
                _ => EntryKind.File,
            },
        };
        if (ext == ".exe" || entry.Kind == EntryKind.Script) entry.ExecutablePath = path;
        var added = vm.AddCustom(entry, vm.CurrentPage);
        host.Toast($"Added {name}");
        return added.Id;
    }
}
