using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Discovery;
using Arctolite.Core.Models;
using Arctolite.Core.Settings;
using Arctolite.Platform;
using Arctolite.Services;
using Arctolite.ViewModels;

namespace Arctolite.UI;

/// <summary>The larger in-launcher sheets.</summary>
public static class Sheets
{
    static readonly (string name, string uri)[] SettingsPages =
    {
        ("Display", "ms-settings:display"), ("Bluetooth & devices", "ms-settings:bluetooth"), ("Wi-Fi", "ms-settings:network-wifi"),
        ("Sound", "ms-settings:sound"), ("Personalization", "ms-settings:personalization"), ("Installed apps", "ms-settings:appsfeatures"),
        ("Windows Update", "ms-settings:windowsupdate"), ("Power & battery", "ms-settings:batterysaver"), ("Notifications", "ms-settings:notifications"),
        ("Pen & Windows Ink", "ms-settings:pen"), ("Touch", "ms-settings:devices-touch"), ("Typing", "ms-settings:typing"),
        ("Privacy & security", "ms-settings:privacy"), ("Accounts", "ms-settings:yourinfo"), ("Storage", "ms-settings:storagesense"),
        ("Date & time", "ms-settings:dateandtime"), ("Accessibility", "ms-settings:easeofaccess"), ("Default apps", "ms-settings:defaultapps"),
    };

    static readonly (string name, string cmd)[] ControlPanelItems =
    {
        ("Control Panel", "control.exe"), ("Power Options", "control.exe /name Microsoft.PowerOptions"),
        ("Programs and Features", "control.exe /name Microsoft.ProgramsAndFeatures"), ("Network and Sharing Center", "control.exe /name Microsoft.NetworkAndSharingCenter"),
        ("Devices and Printers", "control.exe /name Microsoft.DevicesAndPrinters"), ("System", "control.exe /name Microsoft.System"),
        ("User Accounts", "control.exe /name Microsoft.UserAccounts"), ("Sound", "control.exe /name Microsoft.Sound"),
        ("Mouse", "control.exe /name Microsoft.Mouse"), ("Windows Tools", "control.exe /name Microsoft.AdministrativeTools"),
        ("Credential Manager", "control.exe /name Microsoft.CredentialManager"), ("Pen and Touch", "control.exe /name Microsoft.PenAndTouch"),
    };

    static readonly (EntryKind? kind, string label, string glyph, string hint)[] Types =
    {
        (EntryKind.Executable, "Program", Glyph.Apps, "An .exe or shortcut, with optional arguments"),
        (EntryKind.Website, "Website", Glyph.Globe, "https://…"),
        (EntryKind.WebApp, "Web app", Glyph.Globe, "Opens the site in its own app window (Microsoft Edge)"),
        (EntryKind.File, "File or document", Glyph.Document, "Opens with its default app"),
        (EntryKind.Folder, "Folder", Glyph.Folder, "Opens in File Explorer"),
        (EntryKind.Script, "Script", Glyph.Code, ".ps1, .bat or .cmd — runs under your normal permissions"),
        (EntryKind.Uri, "Settings page", Glyph.Settings, "A Windows Settings page or any app link (ms-settings:, steam:// …)"),
        (EntryKind.ControlPanel, "Control Panel item", Glyph.Settings, "A classic Control Panel applet"),
        (null, "Steam game", Glyph.Game, "Steam app ID (the number in the store URL)"),
        (null, "Epic Games title", Glyph.Game, "Epic app name from the launcher"),
        (EntryKind.RemoteDesktop, "Remote Desktop", Glyph.Remote, "Computer name, or a saved .rdp file"),
        (EntryKind.NetworkLocation, "Network location", Glyph.Network, @"\\server\share"),
    };

    /// <summary>Create or edit a custom shortcut.</summary>
    public static Task<AppEntry?> ShortcutEditor(ILauncherHost host, AppEntry? existing)
    {
        return host.Sheets.Show<AppEntry?>(done =>
        {
            var e = existing?.Clone() ?? new AppEntry { Kind = EntryKind.Website };
            int typeIndex = Array.FindIndex(Types, t => t.kind == e.Kind);
            if (e.Kind == EntryKind.Uri && e.Target.StartsWith("steam://rungameid/")) typeIndex = 8;
            if (e.Kind == EntryKind.Uri && e.Target.StartsWith("com.epicgames.launcher://")) typeIndex = 9;
            if (typeIndex < 0) typeIndex = 0;

            var root = new StackPanel();
            root.Children.Add(SheetHost.Header(existing is null ? "New shortcut" : "Edit shortcut"));
            var chips = new ChoiceChips(Types.Select(t => t.label).ToList(), typeIndex);
            root.Children.Add(chips);
            var hint = Ui.Text(Types[typeIndex].hint, 13, Theme.SubText, wrap: true);
            hint.Margin = new Thickness(4, 6, 0, 10);
            root.Children.Add(hint);

            var name = new GlassTextBox("Name", e.Name) { Margin = new Thickness(0, 4, 0, 4) };
            var targetRow = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var target = new GlassTextBox("Target", TargetForEdit(e, typeIndex));
            var browse = new GlassButton(Glyph.FolderOpen, "Browse…", glyphSize: 14) { Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(browse, Dock.Right);
            targetRow.Children.Add(browse);
            targetRow.Children.Add(target);
            var args = new GlassTextBox("Arguments (optional)", e.Arguments ?? "") { Margin = new Thickness(0, 4, 0, 4) };
            var work = new GlassTextBox("Working folder (optional)", e.WorkingDirectory ?? "") { Margin = new Thickness(0, 4, 0, 4) };
            var category = new GlassTextBox("Category (optional)", e.Category ?? "") { Margin = new Thickness(0, 4, 0, 4) };
            var iconRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var iconText = Ui.Text(e.IconSource ?? "Default icon", 13, Theme.SubText);
            var iconBtn = new GlassButton(Glyph.Picture, "Icon…", glyphSize: 14) { Margin = new Thickness(0, 0, 12, 0) };
            iconRow.Children.Add(iconBtn); iconRow.Children.Add(iconText);
            var error = Ui.Text("", 13, Theme.Danger, wrap: true);
            error.Margin = new Thickness(2, 8, 0, 0);
            foreach (var c in new UIElement[] { name, targetRow, args, work, category, iconRow, error }) root.Children.Add(c);

            void UpdateType()
            {
                var t = Types[chips.Selected];
                hint.Text = t.hint;
                bool fileLike = t.kind is EntryKind.Executable or EntryKind.File or EntryKind.Folder or EntryKind.Script || t.kind == EntryKind.RemoteDesktop;
                bool presets = t.kind is EntryKind.Uri or EntryKind.ControlPanel;
                browse.Visibility = fileLike || presets ? Visibility.Visible : Visibility.Collapsed;
                browse.Text = presets ? "Choose…" : "Browse…";
                args.Visibility = t.kind is EntryKind.Executable or EntryKind.Script ? Visibility.Visible : Visibility.Collapsed;
                work.Visibility = args.Visibility;
            }
            chips.SelectionChanged += _ => UpdateType();
            UpdateType();

            browse.Click += async () =>
            {
                var t = Types[chips.Selected];
                if (t.kind == EntryKind.Uri)
                {
                    int i = await host.Sheets.Pick("Settings page", SettingsPages.Select(p => (Glyph.Settings, p.name)).ToList());
                    if (i >= 0) { target.Text = SettingsPages[i].uri; if (name.Text.Length == 0) name.Text = SettingsPages[i].name; }
                    return;
                }
                if (t.kind == EntryKind.ControlPanel)
                {
                    int i = await host.Sheets.Pick("Control Panel item", ControlPanelItems.Select(p => (Glyph.Settings, p.name)).ToList());
                    if (i >= 0) { target.Text = ControlPanelItems[i].cmd; if (name.Text.Length == 0) name.Text = ControlPanelItems[i].name; }
                    return;
                }
                string? p = t.kind == EntryKind.Folder
                    ? await host.PickFolder("Choose a folder")
                    : await host.PickFile(t.kind switch
                    {
                        EntryKind.Script => "Scripts|*.ps1;*.bat;*.cmd;*.vbs",
                        EntryKind.Executable => "Programs|*.exe;*.lnk;*.appref-ms|All files|*.*",
                        EntryKind.RemoteDesktop => "Remote Desktop files|*.rdp",
                        _ => "All files|*.*",
                    }, "Choose");
                if (p is null) return;
                target.Text = p;
                if (name.Text.Length == 0) name.Text = System.IO.Path.GetFileNameWithoutExtension(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p;
            };

            iconBtn.Click += async () =>
            {
                int i = await host.Sheets.Pick("Shortcut icon", new[] { (Glyph.Picture, "Choose a picture or icon file…"), (Glyph.Refresh, "Use the default icon") });
                if (i == 1) { e.IconSource = null; iconText.Text = "Default icon"; }
                if (i != 0) return;
                var p = await host.PickFile("Images and icons (transparency is kept)|*.png;*.ico;*.webp;*.gif;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.exe;*.dll", "Choose an icon");
                if (p is null) return;
                var copy = host.Vm.Icons.ImportCustomIcon(p);
                if (copy is null) { error.Text = "That file doesn't contain a usable image."; return; }
                e.IconSource = copy;
                iconText.Text = p;
            };

            var cancel = new GlassButton(null, "Cancel");
            var save = new GlassButton(null, existing is null ? "Add to Home" : "Save", accent: true);
            cancel.Click += () => done(null);
            save.Click += () =>
            {
                var t = Types[chips.Selected];
                var result = e.Clone();
                result.Name = name.Text.Trim();
                result.Arguments = string.IsNullOrWhiteSpace(args.Text) || args.Visibility != Visibility.Visible ? null : args.Text.Trim();
                result.WorkingDirectory = string.IsNullOrWhiteSpace(work.Text) || work.Visibility != Visibility.Visible ? null : work.Text.Trim().Trim('"');
                result.Category = string.IsNullOrWhiteSpace(category.Text) ? null : category.Text.Trim();
                var raw = target.Text.Trim().Trim('"');
                switch (chips.Selected)
                {
                    case 8:
                        if (!raw.All(char.IsDigit) || raw.Length == 0) { error.Text = "Enter the Steam app ID (digits only)."; return; }
                        result.Kind = EntryKind.Uri; result.Target = "steam://rungameid/" + raw; result.Category ??= "Games"; break;
                    case 9:
                        if (raw.Length == 0 || raw.Any(char.IsWhiteSpace)) { error.Text = "Enter the Epic app name (no spaces)."; return; }
                        result.Kind = EntryKind.Uri; result.Target = $"com.epicgames.launcher://apps/{Uri.EscapeDataString(raw)}?action=launch&silent=true"; result.Category ??= "Games"; break;
                    default:
                        result.Kind = t.kind!.Value;
                        result.Target = raw;
                        if (result.Kind is EntryKind.Website or EntryKind.WebApp && !raw.Contains("://") && raw.Length > 0) result.Target = "https://" + raw;
                        if (result.Kind == EntryKind.Executable && raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) result.ExecutablePath = raw;
                        if (result.Kind == EntryKind.Script) result.ExecutablePath = raw;
                        break;
                }
                if (result.Name.Length == 0) result.Name = result.Target;
                if (!ShortcutValidator.TryValidate(result, out var why)) { error.Text = why; return; }
                if (result.Kind is EntryKind.Executable or EntryKind.File or EntryKind.Script && !File.Exists(result.Target) && !result.Target.StartsWith(@"\\"))
                { error.Text = "That file doesn't exist."; return; }
                if (result.Kind == EntryKind.Folder && !Directory.Exists(result.Target) && !result.Target.StartsWith(@"\\"))
                { error.Text = "That folder doesn't exist."; return; }
                done(result);
            };
            root.Children.Add(SheetHost.Buttons(cancel, save));
            return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        }, 720);
    }

    static string TargetForEdit(AppEntry e, int typeIndex) => typeIndex switch
    {
        8 => e.Target.Replace("steam://rungameid/", ""),
        9 => Uri.UnescapeDataString(e.Target.Replace("com.epicgames.launcher://apps/", "").Split('?')[0]),
        _ => e.Target,
    };

    /// <summary>Every discovered app with an On Home toggle.</summary>
    public static Task<bool?> LibraryBrowser(ILauncherHost host)
    {
        var vm = host.Vm;
        return host.Sheets.Show<bool?>(done =>
        {
            var root = new DockPanel();
            var head = SheetHost.Header("All apps", $"{vm.Library.Count} apps on this PC. Switch apps on or off the home screen; hidden apps stay out of search too.");
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);
            var filter = new GlassTextBox("Filter", "") { Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(filter, Dock.Top);
            root.Children.Add(filter);
            var close = new GlassButton(null, "Done", accent: true) { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            close.Click += () => done(true);
            DockPanel.SetDock(close, Dock.Bottom);
            root.Children.Add(close);
            var list = new StackPanel();
            var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Height = Math.Max(300, host.OwnerWindow.ActualHeight * 0.55) };
            root.Children.Add(scroll);

            void Fill()
            {
                list.Children.Clear();
                var q = filter.Text.Trim();
                var apps = vm.Library.All
                    .Where(a => q.Length == 0 || vm.Library.DisplayName(a).Contains(q, StringComparison.CurrentCultureIgnoreCase))
                    .OrderBy(a => vm.Library.DisplayName(a), StringComparer.CurrentCultureIgnoreCase).Take(600);
                foreach (var a in apps)
                {
                    var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                    var img = new Image { Width = 36, Height = 36, Source = vm.Icons.Get(a, vm.Library.DisplayName(a)), Margin = new Thickness(0, 0, 12, 0) };
                    var hidden = vm.Data.User.Find(a.Id)?.Hidden == true;
                    var on = new ToggleSwitch(vm.IsOnHome(a.Id));
                    var hide = new GlassButton(hidden ? Glyph.View : Glyph.Hide, hidden ? "Unhide" : "Hide", glyphSize: 13) { Margin = new Thickness(10, 0, 0, 0), MinHeight = 40 };
                    var id = a.Id;
                    on.Toggled += v => { if (v) vm.AddToHome(id); else vm.RemoveFromHome(id); };
                    hide.Click += () => { if (vm.Data.User.Find(id)?.Hidden == true) vm.Unhide(id); else vm.Hide(id); Fill(); };
                    AutomationProperties.SetName(on, "On home screen: " + vm.Library.DisplayName(a));
                    DockPanel.SetDock(img, Dock.Left);
                    DockPanel.SetDock(hide, Dock.Right);
                    DockPanel.SetDock(on, Dock.Right);
                    row.Children.Add(img);
                    row.Children.Add(hide);
                    row.Children.Add(on);
                    var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    text.Children.Add(Ui.Text(vm.Library.DisplayName(a), 15));
                    text.Children.Add(Ui.Text($"{a.Source}{(a.Publisher is null ? "" : " • " + a.Publisher)} • {vm.Library.CategoryOf(a)}", 12, Theme.SubText));
                    row.Children.Add(text);
                    list.Children.Add(row);
                }
            }
            var debounce = new Debouncer(TimeSpan.FromMilliseconds(150));
            filter.Box.TextChanged += (_, _) => debounce.Run(Fill);
            Fill();
            return root;
        }, 760);
    }

    /// <summary>Add, delete and reorder pages.</summary>
    public static Task<bool?> PageManager(ILauncherHost host, Action relayout)
    {
        var vm = host.Vm;
        return host.Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Pages", "Move pages left or right, add a new page, or delete one. Apps on a deleted page move to the last page."));
            var list = new StackPanel();
            root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            void Fill()
            {
                list.Children.Clear();
                for (int p = 0; p < vm.Engine.PageCount; p++)
                {
                    int page = p;
                    var tiles = vm.Engine.Page(p).Tiles;
                    var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                    var previews = new StackPanel { Orientation = Orientation.Horizontal, Width = 150 };
                    foreach (var t in tiles.Take(5))
                    {
                        var app = t.AppId is null ? null : vm.Library.Get(t.AppId);
                        var src = app is null ? vm.Icons.Placeholder(t.Folder?.Name ?? "?") : vm.Icons.Get(app, vm.Library.DisplayName(app));
                        previews.Children.Add(new Image { Source = src, Width = 26, Height = 26, Margin = new Thickness(0, 0, 3, 0) });
                    }
                    var left = new GlassButton(Glyph.ChevronLeft, null) { IsEnabled = p > 0 };
                    var right = new GlassButton(Glyph.ChevronRight, null) { IsEnabled = p < vm.Engine.PageCount - 1, Margin = new Thickness(6, 0, 6, 0) };
                    var del = new GlassButton(Glyph.Delete, null, danger: true) { IsEnabled = vm.Engine.PageCount > 1 };
                    AutomationProperties.SetName(left, $"Move page {p + 1} left");
                    AutomationProperties.SetName(right, $"Move page {p + 1} right");
                    AutomationProperties.SetName(del, $"Delete page {p + 1}");
                    left.Click += () => { vm.Mutate(e => { e.MovePage(page, page - 1); return true; }); Fill(); relayout(); };
                    right.Click += () => { vm.Mutate(e => { e.MovePage(page, page + 1); return true; }); Fill(); relayout(); };
                    del.Click += async () =>
                    {
                        if (tiles.Count > 0 && !await host.Sheets.Confirm($"Delete page {page + 1}?", $"Its {tiles.Count} item(s) will move to the last page. Nothing is uninstalled.", "Delete page", danger: true)) return;
                        vm.Mutate(e => { e.DeletePage(page); return true; });
                        Fill(); relayout();
                    };
                    DockPanel.SetDock(del, Dock.Right); DockPanel.SetDock(right, Dock.Right); DockPanel.SetDock(left, Dock.Right);
                    row.Children.Add(del); row.Children.Add(right); row.Children.Add(left);
                    var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    label.Children.Add(Ui.Text($"Page {p + 1}", 16, Theme.Text, FontWeights.SemiBold));
                    label.Children.Add(Ui.Text(tiles.Count == 0 ? "Empty" : $"{tiles.Count} item(s)", 12, Theme.SubText));
                    DockPanel.SetDock(previews, Dock.Right);
                    row.Children.Add(previews);
                    row.Children.Add(label);
                    list.Children.Add(row);
                }
            }
            Fill();
            var add = new GlassButton(Glyph.Add, "Add page");
            add.Click += () => { vm.Mutate(e => { e.AddPage(); return true; }); Fill(); relayout(); };
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            root.Children.Add(SheetHost.Buttons(add, ok));
            return root;
        }, 640);
    }

    /// <summary>Volume, brightness, connectivity, battery and power controls.</summary>
    public static Task<bool?> ControlCenter(ILauncherHost host, Func<PowerAction, Task> power)
    {
        return host.Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Quick settings"));

            FrameworkElement SliderRow(string glyph, string label, double? value, Action<double> set, string unavailable)
            {
                var dock = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var icon = Ui.Icon(glyph, 20);
                icon.Width = 36;
                DockPanel.SetDock(icon, Dock.Left);
                dock.Children.Add(icon);
                if (value is null)
                {
                    dock.Children.Add(Ui.Text(unavailable, 14, Theme.SubText));
                    AutomationProperties.SetName(dock, label + ": " + unavailable);
                    return dock;
                }
                var s = new GlassSlider(0, 100, value.Value, 1);
                AutomationProperties.SetName(s, label);
                var debounce = new Debouncer(TimeSpan.FromMilliseconds(60));
                s.ValueChanged += v => debounce.Run(() => set(v));
                dock.Children.Add(s);
                return dock;
            }

            var vol = SystemVolume.Get();
            root.Children.Add(SliderRow(vol?.muted == true ? Glyph.Mute : Glyph.Volume, "Volume", vol is null ? null : vol.Value.level * 100, v => SystemVolume.Set((float)(v / 100)), "No audio output device"));
            var bright = SystemStatus.GetBrightness();
            root.Children.Add(SliderRow(Glyph.Brightness, "Brightness", bright, v => SystemStatus.SetBrightness((int)v), "Brightness can't be changed for this display"));

            var tiles = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            var net = SystemStatus.GetNetwork();
            var bat = SystemStatus.GetBattery();
            GlassButton Tile(string glyph, string text, string sub, string uri)
            {
                var b = new GlassButton(null, null) { Width = 200, Height = 76, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(14, 8, 14, 8) };
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(Ui.Icon(glyph, 22));
                var t = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                t.Children.Add(Ui.Text(text, 15, Theme.Text, FontWeights.SemiBold));
                t.Children.Add(Ui.Text(sub, 12, Theme.SubText));
                sp.Children.Add(t);
                b.Child = sp;
                AutomationProperties.SetName(b, $"{text}: {sub}");
                b.Click += () => { host.Vm.Launcher.OpenUri(uri); done(true); };
                return b;
            }
            tiles.Children.Add(Tile(net == SystemStatus.NetState.Ethernet ? Glyph.Ethernet : Glyph.Wifi, net == SystemStatus.NetState.Ethernet ? "Ethernet" : "Wi-Fi",
                net switch { SystemStatus.NetState.Wifi or SystemStatus.NetState.Ethernet or SystemStatus.NetState.Other => "Connected", SystemStatus.NetState.Disconnected => "Not connected", _ => "Unknown" }, "ms-settings:network"));
            var btTile = Tile(Glyph.Bluetooth, "Bluetooth", "Checking…", "ms-settings:bluetooth");
            tiles.Children.Add(btTile);
            _ = SystemStatus.GetBluetoothAsync().ContinueWith(t =>
            {
                var sub = t.Result switch { true => "On", false => "Off", _ => "Not available" };
                if (((StackPanel)((StackPanel)btTile.Child).Children[1]).Children[1] is TextBlock tb) tb.Text = sub;
            }, TaskScheduler.FromCurrentSynchronizationContext());
            tiles.Children.Add(Tile(Glyph.BatteryLevel(bat.Percent, bat.Charging), "Battery",
                bat.Present ? $"{bat.Percent}% • {(bat.Charging ? "Charging" : bat.OnAc ? "Plugged in" : "On battery")}" : "No battery", "ms-settings:batterysaver"));
            tiles.Children.Add(Tile(Glyph.Settings, "Settings", "Windows Settings", "ms-settings:"));
            root.Children.Add(tiles);

            root.Children.Add(PowerRow(power, done));
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            root.Children.Add(SheetHost.Buttons(ok));
            return root;
        }, 660);
    }

    static FrameworkElement PowerRow(Func<PowerAction, Task> power, Action<bool?> done)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var items = new List<(PowerAction a, string glyph, string text)>
        {
            (PowerAction.Lock, Glyph.Lock, "Lock"), (PowerAction.Sleep, Glyph.Sleep, "Sleep"),
        };
        if (PowerService.HibernateAvailable) items.Add((PowerAction.Hibernate, Glyph.Hibernate, "Hibernate"));
        items.Add((PowerAction.SignOut, Glyph.SignOut, "Sign out"));
        items.Add((PowerAction.Restart, Glyph.Restart, "Restart"));
        items.Add((PowerAction.Shutdown, Glyph.Power, "Shut down"));
        foreach (var (a, glyph, text) in items)
        {
            var b = new GlassButton(glyph, text, glyphSize: 16) { Margin = new Thickness(0, 0, 8, 8) };
            var action = a;
            b.Click += async () => { done(true); await power(action); };
            row.Children.Add(b);
        }
        if (!PowerService.HibernateAvailable)
        {
            var note = Ui.Text("Hibernate is turned off on this PC.", 12, Theme.SubText);
            note.Margin = new Thickness(2, 4, 0, 0);
            var s = new StackPanel();
            s.Children.Add(row);
            s.Children.Add(note);
            return s;
        }
        return row;
    }

    public static Task<bool?> PowerMenu(ILauncherHost host, Func<PowerAction, Task> power) =>
        host.Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Power"));
            root.Children.Add(PowerRow(power, done));
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(cancel));
            return root;
        }, 560);

    /// <summary>Captures a new global shortcut (needs at least one modifier).</summary>
    public static Task<(int mods, int key)?> HotkeyCapture(ILauncherHost host)
    {
        return host.Sheets.Show<(int mods, int key)?>(done =>
        {
            var root = new StackPanel { Focusable = true };
            root.Children.Add(SheetHost.Header("Press the new shortcut", "Use Ctrl, Alt, Shift or Win with another key. Windows' own shortcuts can't be taken over."));
            var shown = Ui.Text("Waiting…", 26, Theme.Text, FontWeights.SemiBold);
            shown.HorizontalAlignment = HorizontalAlignment.Center;
            shown.Margin = new Thickness(0, 10, 0, 10);
            root.Children.Add(shown);
            (int, int)? captured = null;
            root.PreviewKeyDown += (_, e) =>
            {
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
                if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) return;
                e.Handled = true;
                int mods = 0;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= 1;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= 2;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= 4;
                if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) mods |= 8;
                int vk = KeyInterop.VirtualKeyFromKey(key);
                if (mods == 0) { shown.Text = "Add Ctrl, Alt, Shift or Win"; return; }
                captured = (mods, vk);
                shown.Text = SettingsSanitizer.FormatHotkey(mods, vk);
            };
            var cancel = new GlassButton(null, "Cancel");
            var save = new GlassButton(null, "Use this shortcut", accent: true);
            cancel.Click += () => done(null);
            save.Click += () => done(captured);
            root.Children.Add(SheetHost.Buttons(cancel, save));
            root.Loaded += (_, _) => root.Focus();
            return root;
        }, 560);
    }

    /// <summary>
    /// One sheet with the sizes and switches people change most — grid, icons, dock, window bar — applied live so
    /// the launcher behind it updates as you drag.
    /// </summary>
    public static Task<bool?> QuickCustomize(ILauncherHost host, Action openAll)
    {
        var data = host.Vm.Data;
        var l = data.Settings.Layout;
        bool portrait = host.Vm.IsPortrait;
        return host.Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Customize", "Changes apply right away. Everything else is in Settings."));
            var body = new StackPanel();
            var debounce = new Debouncer(TimeSpan.FromMilliseconds(60));
            void Changed() => debounce.Run(data.SettingsUpdated);

            void Slider(string label, double min, double max, double step, Func<double> get, Action<double> set, Func<double, string> fmt)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var name = Ui.Text(label, 14);
                name.Width = 170;
                var value = Ui.Text(fmt(get()), 13, Theme.SubText);
                value.Width = 56;
                value.TextAlignment = TextAlignment.Right;
                var s = new GlassSlider(min, max, get(), step);
                s.ValueChanged += v => { value.Text = fmt(v); set(v); Changed(); };
                AutomationProperties.SetName(s, label);
                DockPanel.SetDock(name, Dock.Left);
                DockPanel.SetDock(value, Dock.Right);
                row.Children.Add(name);
                row.Children.Add(value);
                row.Children.Add(s);
                body.Children.Add(row);
            }
            var toggles = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
            void Toggle(string label, Func<bool> get, Action<bool> set)
            {
                var b = new GlassButton(Glyph.Check, label, glyphSize: 14) { Margin = new Thickness(0, 0, 8, 8) };
                b.SetAccent(get());
                b.GlyphText = get() ? Glyph.Check : "";
                b.Click += () => { set(!get()); b.SetAccent(get()); b.GlyphText = get() ? Glyph.Check : ""; data.SettingsUpdated(); };
                toggles.Children.Add(b);
            }
            static string N(double v) => v.ToString("0");

            Toggle("Dock", () => l.ShowDock, v => l.ShowDock = v);
            Toggle("Window bar", () => l.ShowTaskStrip, v => l.ShowTaskStrip = v);
            Toggle("App names", () => l.ShowLabels, v => l.ShowLabels = v);
            Toggle("Automatic grid", () => l.AutoGrid, v => l.AutoGrid = v);
            Toggle("File Explorer button", () => l.ShowExplorerButton, v => l.ShowExplorerButton = v);
            Toggle("Recent apps in dock", () => l.DockRecentApps, v => l.DockRecentApps = v);
            body.Children.Add(toggles);

            if (portrait)
            {
                Slider("Columns", 1, 12, 1, () => l.PortraitColumns, v => { l.PortraitColumns = (int)v; l.FixedColumns = true; }, N);
                Slider("Rows", 1, 16, 1, () => l.PortraitRows, v => l.PortraitRows = (int)v, N);
            }
            else
            {
                Slider("Columns", 1, 16, 1, () => l.LandscapeColumns, v => { l.LandscapeColumns = (int)v; l.FixedColumns = true; }, N);
                Slider("Rows", 1, 12, 1, () => l.LandscapeRows, v => l.LandscapeRows = (int)v, N);
            }
            Slider("Icon size", 40, 220, 2, () => l.IconSize, v => l.IconSize = v, N);
            Slider("App name size", 8, 32, 0.5, () => l.LabelSize, v => l.LabelSize = v, v => v.ToString("0.#"));
            Slider("Icon spacing", 0, 200, 2, () => l.HorizontalSpacing, v => { l.HorizontalSpacing = v; l.VerticalSpacing = Math.Round(v * 0.7); }, N);
            Slider("Dock icon size", 36, 128, 2, () => l.DockIconSize, v => l.DockIconSize = v, N);
            Slider("Dock magnification", 1, 2.5, 0.05, () => l.DockMagnification, v => l.DockMagnification = v, v => v <= 1.01 ? "Off" : v.ToString("0.0#") + "×");
            Slider("Window bar height", 40, 110, 2, () => l.TaskStripHeight, v => l.TaskStripHeight = v, N);
            Slider("Window button width", 120, 420, 5, () => l.TaskStripButtonWidth, v => l.TaskStripButtonWidth = v, N);
            var note = Ui.Text("Rows and columns are ignored while Automatic grid is on.", 12, Theme.SubText, wrap: true);
            note.Margin = new Thickness(0, 6, 0, 0);
            body.Children.Add(note);

            root.Children.Add(new ScrollViewer { Content = body, MaxHeight = Math.Max(300, host.OwnerWindow.ActualHeight * 0.62), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var all = new GlassButton(Glyph.Settings, "All settings");
            all.Click += () => { done(true); openAll(); };
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => { debounce.Flush(); done(true); };
            root.Children.Add(SheetHost.Buttons(all, ok));
            return root;
        }, 640);
    }

    /// <summary>Asks once whether to put Arctolite Launch on the taskbar and in the Start menu (both on by default).</summary>
    public static Task<(bool taskbar, bool start)?> PinPrompt(ILauncherHost host)
    {
        return host.Sheets.Show<(bool, bool)?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header($"Add {Brand.Name} to your taskbar and Start menu?", "Then it's one tap away from anywhere, even when the launcher is closed."));
            bool pinned = PinService.IsPinnedToTaskbar();
            var taskbar = new ToggleSwitch(!pinned) { IsEnabled = !pinned };
            var start = new ToggleSwitch(true);
            root.Children.Add(PinRow("Pin to taskbar", pinned ? "Already pinned." : $"Windows asks you to confirm with one right-click. {Brand.Name} shows you where.", taskbar));
            root.Children.Add(PinRow("Add to Start menu", "Shows under All apps and in Start search. You can pin it to Start from there.", start));
            var later = new GlassButton(null, "Not now");
            var ok = new GlassButton(null, "Add", accent: true);
            later.Click += () => done(null);
            ok.Click += () => done((taskbar.IsOn && !pinned, start.IsOn));
            root.Children.Add(SheetHost.Buttons(later, ok));
            return root;
        }, 600);
    }

    static FrameworkElement PinRow(string text, string sub, ToggleSwitch t)
    {
        var d = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
        DockPanel.SetDock(t, Dock.Right);
        d.Children.Add(t);
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(Ui.Text(text, 15));
        sp.Children.Add(Ui.Text(sub, 12, Theme.SubText, wrap: true));
        d.Children.Add(sp);
        AutomationProperties.SetName(t, text);
        return d;
    }

    /// <summary>
    /// First run: install (or stay portable), sign-in start, desktop shortcut, taskbar and Start, then the Home screen,
    /// widgets, edge handles and look for every app (each only when its intro page wasn't seen: nothing is asked
    /// twice), and what goes on Home. <paramref name="intro"/>: what the intro showed and the apps chosen there
    /// (saved here, after Home is set up and before an install restarts).
    /// </summary>
    public static Task<bool?> Welcome(ILauncherHost host, IntroResult? intro = null)
    {
        var s = host.Vm.Data.Settings;
        var seen = intro?.Seen;
        return host.Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header($"Set up {Brand.Name}", "A few quick choices. You can change all of them later in Settings (and see the intro again under Settings › General)."));
            bool canInstall = !Storage.IsInstalledCopy && !Storage.IsPortable;
            ToggleSwitch? install = null;
            FrameworkElement Opt(string text, string sub, ToggleSwitch t)
            {
                var d = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                DockPanel.SetDock(t, Dock.Right);
                d.Children.Add(t);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(Ui.Text(text, 15));
                sp.Children.Add(Ui.Text(sub, 12, Theme.SubText, wrap: true));
                d.Children.Add(sp);
                AutomationProperties.SetName(t, text);
                return d;
            }
            if (canInstall)
            {
                install = new ToggleSwitch(true);
                root.Children.Add(Opt("Install for me", $"Copies {Brand.Name} to your user programs folder and adds it to Settings › Apps (no admin needed). Off keeps it portable.", install));
            }
            var login = new ToggleSwitch(s.Startup.LaunchAtLogin);
            root.Children.Add(Opt("Start when I sign in", "Stays ready in the background so it opens instantly.", login));
            var desktop = new ToggleSwitch(!InstallerService.HasDesktopShortcut);
            root.Children.Add(Opt("Desktop shortcut", "Also handy to pin to the taskbar for one-tap access.", desktop));
            bool alreadyPinned = PinService.IsPinnedToTaskbar();
            var pinTaskbar = new ToggleSwitch(!alreadyPinned) { IsEnabled = !alreadyPinned };
            root.Children.Add(Opt("Pin to taskbar", alreadyPinned ? "Already pinned." : $"One-tap access from the taskbar. Windows asks you to confirm with a right-click; {Brand.Name} shows you where.", pinTaskbar));
            var startMenu = new ToggleSwitch(true);
            root.Children.Add(Opt("Add to Start menu", $"Find it under All apps or by typing {Brand.Name} in Start.", startMenu));
            // The settings the intro's pages offer, for any page that wasn't seen (applied live, like there).
            foreach (var section in IntroCoverage.SetupSections(seen))
                if (IntroSettings.ForSetup(section, host) is { } part) root.Children.Add(part);
            var homeLabel = Ui.Text("Put these on my Home screen", 15, Theme.Text, FontWeights.SemiBold);
            homeLabel.Margin = new Thickness(0, 12, 0, 2);
            root.Children.Add(homeLabel);
            var picked = s.Layout.HomeMode == HomeContents.Manual ? new List<string>() : s.Layout.HomeSources ?? HomeSource.All.ToList();
            var checks = new (string key, GlassCheckBox box)[]
            {
                (HomeSource.StartMenu, new GlassCheckBox("Start menu apps", "Programs installed on this PC", picked.Contains(HomeSource.StartMenu))),
                (HomeSource.Store, new GlassCheckBox("Microsoft Store apps", "Apps like Photos, Calculator, Netflix, Spotify", picked.Contains(HomeSource.Store))),
                (HomeSource.Desktop, new GlassCheckBox("Desktop shortcuts", "Everything on your desktop", picked.Contains(HomeSource.Desktop))),
                (HomeSource.Games, new GlassCheckBox("Games", "Steam and Epic Games libraries", picked.Contains(HomeSource.Games))),
            };
            foreach (var (_, box) in checks) root.Children.Add(box);
            var emptyNote = Ui.Text("Nothing checked: Home starts empty and you add only the apps you want (tap +).", 12, Theme.SubText, wrap: true);
            emptyNote.Margin = new Thickness(46, 2, 0, 0);
            root.Children.Add(emptyNote);
            var hint = Ui.Text($"Keyboard shortcut: {SettingsSanitizer.FormatHotkey(s.Keyboard.HotkeyModifiers, s.Keyboard.HotkeyKey)} • You can change everything later in Settings.", 13, Theme.SubText, wrap: true);
            hint.Margin = new Thickness(0, 12, 0, 0);
            root.Children.Add(hint);
            var go = new GlassButton(null, "Get started", accent: true);
            go.Click += () =>
            {
                s.Startup.LaunchAtLogin = login.IsOn;
                s.General.FirstRunDone = true;
                s.General.IntroResumeTopic = null; // set up: nothing to come back to after a restart
                s.General.IntroResumeSeen = null;
                s.General.PinPromptDone = true;
                s.General.StartMenuShortcut = startMenu.IsOn;
                s.General.PendingTaskbarPin = pinTaskbar.IsOn && !alreadyPinned;
                host.Vm.Data.SettingsUpdated();
                var chosen = checks.Where(c => c.box.IsChecked).Select(c => c.key).ToList();
                var sourcesBefore = s.Layout.HomeSources?.ToList();
                // The choice is kept for good (HomeAdmission): nothing ticked = "only apps I add", and later scans,
                // restarts and new installs only ever add to the App Library. Home is rebuilt now whenever it holds
                // apps the choice leaves out (the first scan may have filled it while the intro was showing).
                var (mode, sources, rebuild) = HomeAdmission.FromSetupChoice(chosen, s.Layout.HomeMode, s.Layout.HomeSources, host.Vm.HomeHasDiscoveredApps());
                s.Layout.HomeSources = sources;
                // The apps here now are the baseline: only programs installed after this go to Home by themselves
                // ("Add newly installed apps to Home").
                host.Vm.Data.User.KnownAtSetup = HomeAdmission.Baseline(host.Vm.Library.All.Where(e => !e.IsCustom).Select(e => e.Id));
                host.Vm.Data.User.SetupAt = DateTime.Now;
                host.Vm.Data.UserUpdated();
                if (rebuild) host.Vm.ResetHome(blank: mode == HomeContents.Manual, sourcesBefore, sourcesChanged: true);
                // The intro's "Choose your apps" page answered it: saved now (the picker then isn't shown again).
                if (intro?.Apps is { } apps)
                {
                    try { AppManager.ArctoliteAppChoice.Apply(host, apps.Shown, apps.Ticked); }
                    catch (Exception ex) { Log.Error("Intro apps", ex); }
                }
                host.Vm.Data.FlushAll();
                if (install?.IsOn == true)
                {
                    var err = InstallerService.Install(desktop.IsOn, startMenu.IsOn, login.IsOn);
                    if (err is not null) { host.Toast("Install failed: " + err); done(true); return; }
                    done(true);
                    host.InstallForUser();
                    return;
                }
                if (desktop.IsOn) InstallerService.SetDesktopShortcut(true);
                PinService.AddToStartMenu(startMenu.IsOn);
                done(true);
                host.ContinuePinning();
            };
            // The options scroll on short screens; "Get started" always stays in view.
            var page = new DockPanel();
            // Minimize: setup waits just as it is (the launcher keeps it open; LauncherWindow.Intro.cs).
            var minimize = new GlassButton(Glyph.Minus, "Minimize", glyphSize: 14);
            minimize.Click += () => { try { host.OwnerWindow.WindowState = WindowState.Minimized; } catch (Exception ex) { Log.Warn("Setup minimize: " + ex.Message); } };
            AutomationProperties.SetName(minimize, "Minimize: setup waits as it is");
            var buttons = SheetHost.Buttons(minimize, go);
            DockPanel.SetDock(buttons, Dock.Bottom);
            page.Children.Add(buttons);
            page.Children.Add(new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            return page;
        }, 640, dismissable: false);
    }
}
