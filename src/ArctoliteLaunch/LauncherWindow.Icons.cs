using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Icons;
using Arctolite.Services;
using Arctolite.UI;

namespace Arctolite;

/// <summary>
/// "Change icon…" for an app on Home, in a folder or in the dock: an icon from iOS Icon Gallery or AppIcons.co
/// (WebIconsUi), a picture or icon file of your own (PNG, ICO, WebP, GIF, JPG … transparency kept end to end), an icon pack folder, "Keep as is (no shape)" so a transparent
/// PNG shows exactly as drawn, and Reset.
/// </summary>
public sealed partial class LauncherWindow
{
    const string IconFileFilter = "Pictures and icons (transparency is kept)|*.png;*.ico;*.webp;*.gif;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.exe;*.dll|All files|*.*";

    /// <param name="demo">The tutorial's demo: the same sheet, but its iOS preview only uses what's cached or bundled (nothing is downloaded).</param>
    async Task ChangeIconSheet(string appId, bool demo = false)
    {
        if (_lib.Get(appId) is not { } app) return;
        CoachTutorial.Report(TutorialSignal.IconSheetOpened);
        var name = _lib.DisplayName(app);
        var o = _data.User.Find(appId);
        bool hasCustom = o?.CustomIconPath is not null;
        bool asIs = o?.CustomIconAsIs == true;
        // An Arctolite app (or the Center tile) has a mapped iOS icon: offered first, with a preview.
        var iosKey = WebIconService.IosKey(appId);
        IosIconChoice? iosChoice = null;
        using var previewCts = new CancellationTokenSource();
        int choice = await _sheets.Show<int?>(done =>
        {
            var s = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
            var preview = new Image { Width = 72, Height = 72, Source = _vm.Icons.Get(app, name), Margin = new Thickness(0, 0, 16, 0) };
            RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.HighQuality);
            DockPanel.SetDock(preview, Dock.Left);
            head.Children.Add(preview);
            var titles = SheetHost.Header("Change icon", name);
            titles.Margin = new Thickness(0);
            titles.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(titles);
            s.Children.Add(head);
            // Where a downloaded icon came from.
            if (WebIconService.CreditFor(appId) is { } credit && o?.CustomIconPath == credit.File)
            {
                var line = Ui.Text("Icon: " + credit.Line, 12.5, Theme.SubText, wrap: true);
                line.Margin = new Thickness(0, -6, 0, 12);
                s.Children.Add(line);
            }
            GlassButton Option(string glyph, string text, int result)
            {
                var b = new GlassButton(glyph, text) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 8) };
                b.Click += () => done(result);
                s.Children.Add(b);
                return b;
            }
            if (iosKey is not null) IosOptions(s, done);
            else Option(Glyph.Globe, "Find an iOS icon…", 7);
            Option(Glyph.Globe, "Find one online (iOS Icon Gallery, AppIcons.co)…", 3);
            Option(Glyph.Picture, "Choose a picture or icon file…", 0);
            Option(Glyph.FolderOpen, "Use an icon pack folder…", 1);
            // Keep as is: a switch, applied right away to the icon you have (and to the next one you pick).
            var row = new DockPanel { Margin = new Thickness(4, 8, 0, 4) };
            var toggle = new ToggleSwitch(asIs);
            DockPanel.SetDock(toggle, Dock.Right);
            row.Children.Add(toggle);
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(Ui.Text("Keep as is (no shape)", 15, Theme.Text));
            label.Children.Add(Ui.Text("Shows your picture exactly as drawn, transparent parts too: no squircle, plate or rounded corners.", 12.5, Theme.SubText, wrap: true));
            row.Children.Add(label);
            System.Windows.Automation.AutomationProperties.SetName(toggle, "Keep as is (no shape)");
            toggle.Toggled += v =>
            {
                asIs = v;
                var cur = _data.User.Find(appId)?.CustomIconPath;
                if (cur is not null)
                {
                    _vm.SetCustomIcon(appId, cur, v);
                    preview.Source = _vm.Icons.Get(app, name);
                }
            };
            s.Children.Add(row);
            if (hasCustom) Option(Glyph.Refresh, "Reset icon", 2);
            var close = new GlassButton(null, "Done");
            close.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(close));
            return s;

            // "Use the iOS icon" (its picture and name load once the notice was accepted) and "Change all icons to iOS".
            void IosOptions(StackPanel s, Action<int?> done)
            {
                var store = WebIconService.Store;
                var img = new Image { Width = 44, Height = 44, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                var title = Ui.Text("Use the iOS icon", 15, Theme.Text);
                var sub = Ui.Text(store.NoticeAccepted ? "Finding it…" : "The icon of its iPhone app, from iOS Icon Gallery or AppIcons.co", 12.5, Theme.SubText, wrap: true);
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(title);
                texts.Children.Add(sub);
                var row = new DockPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
                DockPanel.SetDock(img, Dock.Left);
                row.Children.Add(img);
                row.Children.Add(texts);
                var use = new GlassButton(null, null) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(12, 8, 12, 8), MinHeight = 64 };
                use.Child = row;
                System.Windows.Automation.AutomationProperties.SetName(use, "Use the iOS icon");
                use.Click += () => done(store.NoticeAccepted ? 4 : 6);
                s.Children.Add(use);
                var all = new GlassButton(Glyph.Apps, store.IosStyle ? "Get missing iOS icons for all apps" : "Change all icons to iOS")
                { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 8) };
                System.Windows.Automation.AutomationProperties.SetHelpText(all, "Every Arctolite app gets the icon of its iPhone app (Settings › Icons › Use iOS-style icons). Icons you picked yourself stay.");
                all.Click += () => done(5);
                s.Children.Add(all);
                if (!store.NoticeAccepted) return; // nothing is downloaded before the notice
                async void Load()
                {
                    try
                    {
                        if (demo) WebIconService.UseCacheOnly(); // the tutorial: a cached or bundled preview, never a download
                        var c = await WebIconService.IosChoiceAsync(iosKey!, previewCts.Token);
                        if (c is null) { sub.Text = demo ? "The icon of its iPhone app (tap to see it)" : "No iOS icon found: try Find one online"; return; }
                        iosChoice = c;
                        bool showing = WebIcons.ShowsIcon(store, appId, _data.User.Find(appId)?.CustomIconPath, c.PageUrl);
                        sub.Text = (showing ? "In use: " : "") + c.Line + (c.IsFallback ? " (a close match)" : "");
                        img.Source = await WebIconService.ChoicePreviewAsync(c, 96, previewCts.Token) ?? (demo ? _vm.Icons.Get(app, name) : null);
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex) { Log.Info("iOS icon preview: " + ex.Message); sub.Text = "Couldn't load the preview"; }
                }
                s.Loaded += (_, _) => Load();
            }
        }, 520) ?? -1;
        previewCts.Cancel();

        switch (choice)
        {
            case 0:
            {
                var p = await PickFile(IconFileFilter, "Choose an icon");
                if (p is null) return;
                var copy = _vm.Icons.ImportCustomIcon(p);
                if (copy is null) { _toast.Show("That file doesn't contain a usable picture."); return; }
                _vm.SetCustomIcon(appId, copy, asIs);
                WebIconService.Prune(_vm);
                break;
            }
            case 1:
                await UseIconPack(appId);
                WebIconService.Prune(_vm);
                break;
            case 2:
                WebIconService.Reset(_vm, appId);
                _toast.Show("Original icon restored");
                break;
            case 3:
                await WebIconsUi.FindForAppAsync(WebIconsCx, appId);
                break;
            case 4:
                await WebIconsUi.UseIosIconAsync(WebIconsCx, appId, iosChoice);
                break;
            case 5:
                await WebIconsUi.TurnOnIosStyleAsync(WebIconsCx);
                break;
            case 6:
                // First time: the notice, then this sheet again with the iOS icon's preview.
                if (await WebIconsUi.EnsureNoticeAsync(WebIconsCx)) await ChangeIconSheet(appId);
                break;
            case 7:
                await WebIconsUi.FindForAppAsync(WebIconsCx, appId, name);
                break;
        }
    }

    WebIconsContext WebIconsCx => new(_vm, _sheets, this, m => _toast.Show(m));

    /// <summary>An icon pack folder: for this app, or every app on Home and in the dock that has a picture in it.</summary>
    async Task UseIconPack(string? appId)
    {
        var folder = await PickFolder("Icon pack folder (pictures named like the apps)");
        if (folder is null) return;
        var pack = IconPacks.Index(folder);
        if (pack.Count == 0) { _toast.Show("No pictures were found in that folder."); return; }
        int scope = 1;
        if (appId is not null && _lib.Get(appId) is { } app)
        {
            var own = IconPacks.Match(pack, app, _lib.DisplayName(app));
            scope = await _sheets.Pick("Use the icon pack for", new[]
            {
                (Glyph.Picture, own is null ? $"{_lib.DisplayName(app)} (no matching picture: choose one…)" : $"Only {_lib.DisplayName(app)}"),
                (Glyph.Apps, "Every app on Home and in the dock"),
            }, $"{pack.Count} pictures found. Pictures match an app's name or its program's name (chrome.png).");
            if (scope < 0) return;
            if (scope == 0)
            {
                var file = own ?? await PickFile(IconFileFilter.Split("|All files")[0], "Choose a picture from the pack");
                if (file is null) return;
                var copy = _vm.Icons.ImportCustomIcon(file);
                if (copy is null) { _toast.Show("That file doesn't contain a usable picture."); return; }
                _vm.SetCustomIcon(appId, copy, asIs: true);
                return;
            }
        }
        int n = IconPacks.Apply(_vm, folder, IconPacks.HomeAndDock(_vm));
        _toast.Show(n == 0 ? "None of the pictures matched an app on Home." : $"New icons for {n} app{(n == 1 ? "" : "s")}");
    }
}
