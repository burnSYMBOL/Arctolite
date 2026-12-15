using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Icons;
using Arctolite.Services;
using Arctolite.ViewModels;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Arctolite.UI;

/// <summary>What the web icon sheets need from the launcher.</summary>
public sealed record WebIconsContext(LauncherViewModel Vm, SheetHost Sheets, Window Owner, Action<string> Toast);

/// <summary>
/// Icons from iOS Icon Gallery and AppIcons.co: a one-time notice, "Find an icon online" for one app (search iOS
/// Icon Gallery's own list, or browse either site in an in-app browser and tap "Use this icon"), and the "iOS look"
/// sheet that goes through every Arctolite app with the matching iOS icon (Apply / Skip, or Apply all found).
/// Everything happens only when the person asks; requests are spaced a second apart (<see cref="WebIconService"/>).
/// </summary>
public static class WebIconsUi
{
    // ----- the notice -----

    /// <summary>Shown once, before the first search: whose icons these are and that they're for personal use.</summary>
    public static async Task<bool> EnsureNoticeAsync(WebIconsContext cx)
    {
        if (WebIconService.Store.NoticeAccepted) return true;
        bool ok = await cx.Sheets.Show<bool>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Icons from the web", "iOS Icon Gallery and AppIcons.co"));
            s.Children.Add(Para("These sites show the icons of App Store apps. The icons belong to the apps' developers and designers, and Apple's to Apple. Arctolite doesn't include any of them: it downloads only the icon you choose, from the site, for your own personal use on this PC."));
            s.Children.Add(Para("Each icon keeps a note of where it came from (Settings › Icons). They aren't part of backups and aren't shared with anyone. You can go back to Arctolite's own icons at any time."));
            var no = new GlassButton(null, "Not now");
            no.Click += () => done(false);
            var yes = new GlassButton(Glyph.Check, "I understand", accent: true);
            yes.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(no, yes));
            return s;
        }, 560);
        if (!ok) return false;
        WebIconService.Store.NoticeAccepted = true;
        WebIconService.SaveStore();
        return true;
    }

    static TextBlock Para(string text)
    {
        var t = Ui.Text(text, 14, Theme.SubText, wrap: true);
        t.Margin = new Thickness(0, 0, 0, 12);
        return t;
    }

    static string ShortName(LauncherViewModel vm, string appId) =>
        vm.Library.Get(appId) is { } app ? vm.Library.DisplayName(app) : ArctoliteApps.Describe(appId)?.Label ?? appId;

    static string AppKey(string appId) => ArctoliteApps.FromShortcutId(appId)?.Key ?? "";

    // ----- one app -----

    /// <summary>"Find an icon online" for one app. Returns true when the app got a new icon.</summary>
    public static async Task<bool> FindForAppAsync(WebIconsContext cx, string appId, string? query = null)
    {
        if (cx.Vm.Library.Get(appId) is not { } app) return false;
        if (!await EnsureNoticeAsync(cx)) return false;
        var name = cx.Vm.Library.DisplayName(app);
        var key = AppKey(appId);
        var suggestions = WebIcons.Suggestions(key).ToList();
        if (suggestions.Count == 0) suggestions.Add(name);
        query ??= suggestions[0];
        using var cts = new CancellationTokenSource();

        // 0: a gallery icon picked (in `picked`), 1: browse iOS Icon Gallery, 2: browse AppIcons.co.
        GalleryEntry? picked = null;
        string lastQuery = query;
        int? choice = await cx.Sheets.Show<int?>(done =>
        {
            var s = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var cur = new Image { Width = 56, Height = 56, Source = cx.Vm.Icons.Get(app, name), Margin = new Thickness(0, 0, 14, 0) };
            RenderOptions.SetBitmapScalingMode(cur, BitmapScalingMode.HighQuality);
            DockPanel.SetDock(cur, Dock.Left);
            head.Children.Add(cur);
            var titles = SheetHost.Header("Find an icon online", $"For {name} · iOS Icon Gallery");
            titles.Margin = new Thickness(0);
            titles.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(titles);
            s.Children.Add(head);

            var box = new GlassTextBox("Search icons (Safari, Spotify, Photos …)", query);
            var go = new GlassButton(Glyph.Search, "Search", accent: true) { Margin = new Thickness(8, 0, 0, 0) };
            var row = new DockPanel();
            DockPanel.SetDock(go, Dock.Right);
            row.Children.Add(go);
            row.Children.Add(box);
            s.Children.Add(row);

            // The other suggestions as one-tap searches (Music: Apple Music, Music, Spotify).
            Action<string>? runSearch = null;
            var chips = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
            foreach (var sug in suggestions)
            {
                var chip = new GlassButton(null, sug, glyphSize: 14) { Margin = new Thickness(0, 0, 8, 8) };
                var q = sug;
                chip.Click += () => { box.Text = q; runSearch?.Invoke(q); };
                chips.Children.Add(chip);
            }
            s.Children.Add(chips);

            var status = Ui.Text("Loading iOS Icon Gallery's list…", 13, Theme.SubText, wrap: true);
            status.Margin = new Thickness(0, 4, 0, 8);
            s.Children.Add(status);
            var results = new WrapPanel();
            s.Children.Add(new ScrollViewer { Content = results, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly });

            var credit = Ui.Text("Icons belong to their developers and designers. For personal use.", 12, Theme.SubText, wrap: true);
            credit.Margin = new Thickness(0, 10, 0, 0);
            s.Children.Add(credit);

            var browseGallery = new GlassButton(Glyph.Globe, "Browse iOS Icon Gallery");
            browseGallery.Click += () => { lastQuery = box.Text.Trim(); done(1); };
            var browseAppIcons = new GlassButton(Glyph.Globe, "Browse AppIcons.co");
            browseAppIcons.Click += () => { lastQuery = box.Text.Trim(); done(2); };
            var close = new GlassButton(null, "Cancel");
            close.Click += () => done(null);
            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            foreach (var b in new[] { browseGallery, browseAppIcons, close }) { b.Margin = new Thickness(8, 0, 0, 8); buttons.Children.Add(b); }
            s.Children.Add(buttons);

            int generation = 0;
            async void Run(string q)
            {
                int gen = ++generation;
                results.Children.Clear();
                try
                {
                    var all = await WebIconService.GalleryIndexAsync(cts.Token);
                    if (gen != generation) return;
                    if (all.Count == 0) { status.Text = "iOS Icon Gallery couldn't be reached. Check the connection, or browse AppIcons.co."; return; }
                    var hits = WebIcons.Search(all, q, 12);
                    status.Text = hits.Count == 0 ? $"Nothing called \"{q}\" in iOS Icon Gallery. Try another name, or browse AppIcons.co." : $"{hits.Count} icon{(hits.Count == 1 ? "" : "s")} for \"{q}\". Tap one to use it.";
                    var images = new List<(Image img, GalleryEntry e)>();
                    foreach (var e in hits)
                    {
                        var (tile, img) = ResultTile(e);
                        tile.Click += () => { picked = e; done(0); };
                        results.Children.Add(tile);
                        images.Add((img, e));
                    }
                    // Thumbnails one after another (the requests are spaced out).
                    foreach (var (img, e) in images)
                    {
                        if (gen != generation || cts.IsCancellationRequested) return;
                        img.Source = await WebIconService.PreviewAsync(e.ThumbUrl, 128, cts.Token);
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Log.Info("Web icon search: " + ex.Message); if (gen == generation) status.Text = "The search didn't work. Try again."; }
            }
            runSearch = Run;
            go.Click += () => { if (box.Text.Trim().Length > 0) Run(box.Text.Trim()); };
            box.Box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && box.Text.Trim().Length > 0) { e.Handled = true; Run(box.Text.Trim()); } };
            s.Loaded += (_, _) => Run(query);
            return s;
        }, 640);
        cts.Cancel();

        switch (choice)
        {
            case 0 when picked is not null:
            {
                var page = new WebIconPage(IconSite.IosIconGallery, picked.PageUrl, picked.ImageUrl, picked.Name, picked.Designer, picked.Developer);
                cx.Toast($"Downloading {picked.Name}…");
                bool ok = await WebIconService.ApplyAsync(cx.Vm, appId, page);
                cx.Toast(ok ? $"{name} now uses the {picked.Name} icon" : "That icon couldn't be downloaded. Try again later.");
                return ok;
            }
            case 1:
            case 2:
                IconBrowserWindow.Open(cx, appId, choice == 1 ? IconSite.IosIconGallery : IconSite.AppIconsCo, lastQuery.Length > 0 ? lastQuery : query);
                return false;
            default:
                return false;
        }
    }

    /// <summary>
    /// "Use the iOS icon" in an Arctolite app's Change icon sheet: after the one-time notice, that app's mapped iOS icon
    /// (<paramref name="choice"/> when the sheet already found it) is downloaded and applied. Returns true when applied.
    /// </summary>
    public static async Task<bool> UseIosIconAsync(WebIconsContext cx, string appId, IosIconChoice? choice = null)
    {
        if (WebIconService.IosKey(appId) is not { } key) return false;
        if (!await EnsureNoticeAsync(cx)) return false;
        var name = ShortName(cx.Vm, appId);
        try
        {
            choice ??= await WebIconService.IosChoiceAsync(key);
            if (choice is null) { cx.Toast($"No iOS icon was found for {name}. Try Find one online."); return false; }
            cx.Toast($"Downloading {choice.Name}…");
            bool ok = await WebIconService.ApplyIosIconAsync(cx.Vm, appId, choice);
            cx.Toast(ok ? $"{name} now uses the {choice.Name} icon" : "That icon couldn't be downloaded. Try again later.");
            return ok;
        }
        catch (Exception ex) { Log.Warn("iOS icon for " + name + ": " + ex.Message); cx.Toast("That icon couldn't be downloaded. Try again later."); return false; }
    }

    static (GlassButton tile, Image img) ResultTile(GalleryEntry e)
    {
        var img = new Image { Width = 72, Height = 72, Margin = new Thickness(0, 4, 0, 6) };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var label = Ui.Text(e.Name, 12.5, Theme.Text);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.MaxWidth = 120;
        var sub = Ui.Text((e.Developer ?? "") + (e.Date.Length >= 4 ? " · " + e.Date[..4] : ""), 11, Theme.SubText);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        sub.MaxWidth = 120;
        var stack = new StackPanel { Width = 124 };
        stack.Children.Add(img);
        stack.Children.Add(label);
        stack.Children.Add(sub);
        var tile = new GlassButton(null, null) { Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(6, 8, 6, 8) };
        tile.Child = stack;
        System.Windows.Automation.AutomationProperties.SetName(tile, $"{e.Name}, {e.Developer}");
        return (tile, img);
    }

    // ----- iOS-style icons for every Arctolite app (one switch) -----

    /// <summary>
    /// Settings › Icons › "Use iOS-style icons for Arctolite apps" switched on: after the one-time notice, every
    /// Arctolite app gets its iOS Icon Gallery icon (or a close stand-in) one by one, a second apart, with progress and
    /// Stop. Apps whose icon the person chose keep it. Returns whether the switch ends up on (false: the notice was
    /// declined, or the gallery couldn't be reached and nothing was applied).
    /// </summary>
    public static async Task<bool> TurnOnIosStyleAsync(WebIconsContext cx)
    {
        bool wasOn = WebIconService.Store.IosStyle; // "Get missing icons": already on
        if (!await EnsureNoticeAsync(cx)) return wasOn;
        using var cts = new CancellationTokenSource();
        WebIconService.IosStyleResult? result = null;
        await cx.Sheets.Show<bool>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("iOS-style icons", "Each Arctolite app gets the icon of its iPhone app from iOS Icon Gallery, or a close one where there's no exact match. Icons you picked yourself stay."));
            var status = Ui.Text("Loading iOS Icon Gallery's list…", 14, Theme.Text, wrap: true);
            status.Margin = new Thickness(0, 4, 0, 10);
            s.Children.Add(status);
            // Progress: a track and a fill (plain property values; no shared brush is frozen or animated).
            var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Theme.Track, Margin = new Thickness(0, 0, 0, 8) };
            var fill = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Theme.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            track.Child = fill;
            s.Children.Add(track);
            var note = Ui.Text("About a second per icon, so the site isn't overloaded. Icons belong to their developers and designers; for personal use.", 12, Theme.SubText, wrap: true);
            note.Margin = new Thickness(0, 0, 0, 4);
            s.Children.Add(note);
            var stop = new GlassButton(null, "Stop");
            var close = new GlassButton(Glyph.Check, "Done", accent: true) { Visibility = Visibility.Collapsed };
            stop.Click += () => { cts.Cancel(); stop.IsEnabled = false; status.Text = "Stopping…"; };
            close.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(stop, close));
            var progress = new Progress<(int Done, int Total, string Label)>(p =>
            {
                if (p.Total <= 0) return;
                fill.Width = Math.Max(0, track.ActualWidth * p.Done / p.Total);
                if (p.Label.Length > 0) status.Text = $"{p.Label}: {p.Done + 1} of {p.Total}…";
            });
            async void Run()
            {
                try { result = await WebIconService.ApplyIosStyleAsync(cx.Vm, progress, cts.Token); }
                catch (Exception ex) { Log.Warn("iOS-style icons: " + ex.Message); }
                var r = result;
                status.Text = r is null ? "Something went wrong getting the icons."
                    : r.Offline ? "iOS Icon Gallery couldn't be reached. Check the connection and try again."
                    : Summary(r);
                if (r is { Offline: false }) fill.Width = track.ActualWidth;
                stop.Visibility = Visibility.Collapsed;
                close.Visibility = Visibility.Visible;
            }
            s.Loaded += (_, _) => Run();
            return s;
        }, 560);
        cts.Cancel(); // closed early (tapped outside): stop, keep what's done
        if (wasOn) return true;
        if (!wasOn && (result is { Offline: true } || result is null && WebIconService.Store.Credits.Values.All(c => !c.Auto)))
        {
            // Nothing could be done: leave the switch off rather than on with no icons.
            WebIconService.RemoveIosStyle(cx.Vm);
            return false;
        }
        return true;
    }

    static string Summary(WebIconService.IosStyleResult r)
    {
        var parts = new List<string>();
        if (r.Applied > 0) parts.Add($"{r.Applied} new icon{(r.Applied == 1 ? "" : "s")}");
        if (r.Already > 0) parts.Add($"{r.Already} already set");
        if (r.Kept > 0) parts.Add($"{r.Kept} kept your own icon");
        if (r.NoMatch > 0) parts.Add($"{r.NoMatch} with no match");
        if (r.Failed > 0) parts.Add($"{r.Failed} couldn't be downloaded (try \"Get missing icons\" later)");
        var text = parts.Count == 0 ? "Nothing to change." : string.Join(", ", parts) + ".";
        return r.Cancelled ? "Stopped: " + text : "Done: " + text;
    }

    /// <summary>The switch turned off: apps with an icon it put there get their Arctolite icons back (per-app choices stay).</summary>
    public static void TurnOffIosStyle(WebIconsContext cx)
    {
        int n = WebIconService.RemoveIosStyle(cx.Vm);
        cx.Toast(n == 0 ? "iOS-style icons are off" : $"{n} app{(n == 1 ? " is" : "s are")} back to {(n == 1 ? "its" : "their")} Arctolite icon{(n == 1 ? "" : "s")}");
    }

    // ----- the iOS look -----

    enum RowState { Waiting, Applied, Skipped, NoMatch }

    /// <summary>
    /// Goes through every Arctolite app on this PC with the iOS icon that matches it (Browser → Safari, Music → Apple
    /// Music …): Apply or Skip each, search for another, or Apply all found. Reset puts back Arctolite's icons.
    /// </summary>
    public static async Task IosLookAsync(WebIconsContext cx)
    {
        if (!await EnsureNoticeAsync(cx)) return;
        var apps = ArctoliteApps.All.Where(a => cx.Vm.Library.Get(a.ShortcutId) is not null).ToList();
        if (apps.Count == 0) { cx.Toast("No Arctolite apps are on Home."); return; }
        string? searchFor; // an app to search for by hand (the sheet closes, the search opens, then this comes back)

        while (true)
        {
            searchFor = null;
            // Previews and downloads stop when the sheet closes.
            using var cts = new CancellationTokenSource();
            await cx.Sheets.Show<bool>(done =>
            {
                var s = new StackPanel();
                s.Children.Add(SheetHost.Header("iOS look", "Each Arctolite app with the icon of its iPhone app, from iOS Icon Gallery (a few from AppIcons.co). Apply or skip each one."));
                var status = Ui.Text("Loading iOS Icon Gallery's list…", 13, Theme.SubText, wrap: true);
                status.Margin = new Thickness(0, 0, 0, 8);
                s.Children.Add(status);
                var applyAll = new GlassButton(Glyph.Check, "Apply all found", accent: true) { IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
                var reset = new GlassButton(Glyph.Refresh, "Reset to Arctolite icons");
                var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
                top.Children.Add(applyAll);
                top.Children.Add(reset);
                s.Children.Add(top);
                var list = new StackPanel();
                s.Children.Add(new ScrollViewer { Content = list, MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
                var foot = Ui.Text("Icons belong to their developers and designers; for personal use. Each one keeps a note of where it came from.", 12, Theme.SubText, wrap: true);
                foot.Margin = new Thickness(0, 10, 0, 0);
                s.Children.Add(foot);
                var close = new GlassButton(null, "Done");
                close.Click += () => done(true);
                s.Children.Add(SheetHost.Buttons(close));

                var rows = new List<(ArctoliteAppInfo app, IosIconChoice? match, Action<RowState, string?> set, Image after)>();
                var states = new Dictionary<string, RowState>();
                bool busy = false;

                async Task<bool> Apply(ArctoliteAppInfo a, IosIconChoice m, Action<RowState, string?> set)
                {
                    set(RowState.Waiting, "Downloading…");
                    bool ok;
                    try { ok = await WebIconService.ResolveAsync(m, cts.Token) is { } page && await WebIconService.ApplyAsync(cx.Vm, a.ShortcutId, page, cts.Token, auto: true); }
                    catch (OperationCanceledException) { return false; } // the sheet was closed
                    catch (Exception ex) { Log.Warn("iOS look apply: " + ex.Message); ok = false; }
                    set(ok ? RowState.Applied : RowState.Waiting, ok ? null : "Couldn't download. Try again.");
                    return ok;
                }

                async void Build()
                {
                    try
                    {
                        var all = await WebIconService.GalleryIndexAsync(cts.Token);
                        if (all.Count == 0) { status.Text = "iOS Icon Gallery couldn't be reached. Check the connection and try again."; return; }
                        foreach (var a in apps)
                        {
                            var m = WebIcons.Choose(all, a.Key);
                            var label = ShortName(cx.Vm, a.ShortcutId);
                            var r = new DockPanel { Margin = new Thickness(0, 0, 0, 8), MinHeight = 64 };
                            var before = new Image { Width = 48, Height = 48, Margin = new Thickness(0, 0, 8, 0) };
                            if (cx.Vm.Library.Get(a.ShortcutId) is { } e) before.Source = cx.Vm.Icons.Get(e, label);
                            var arrow = Ui.Icon(Glyph.ChevronRight, 14, Theme.SubText);
                            var after = new Image { Width = 48, Height = 48, Margin = new Thickness(8, 0, 12, 0) };
                            RenderOptions.SetBitmapScalingMode(before, BitmapScalingMode.HighQuality);
                            RenderOptions.SetBitmapScalingMode(after, BitmapScalingMode.HighQuality);
                            foreach (var x in new UIElement[] { before, arrow, after }) { DockPanel.SetDock(x, Dock.Left); r.Children.Add(x); }
                            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                            DockPanel.SetDock(btns, Dock.Right);
                            var apply = new GlassButton(Glyph.Check, "Apply", glyphSize: 14) { Margin = new Thickness(6, 0, 0, 0), IsEnabled = m is not null };
                            var skip = new GlassButton(null, "Skip", glyphSize: 14) { Margin = new Thickness(6, 0, 0, 0) };
                            var find = new GlassButton(Glyph.Search, null, glyphSize: 14) { Margin = new Thickness(6, 0, 0, 0) };
                            System.Windows.Automation.AutomationProperties.SetName(find, "Search for another icon for " + label);
                            btns.Children.Add(apply); btns.Children.Add(skip); btns.Children.Add(find);
                            r.Children.Add(btns);
                            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                            texts.Children.Add(Ui.Text(label, 15, Theme.Text, FontWeights.SemiBold));
                            var note = Ui.Text(m is null ? "No exact match: search for one" : m.Line, 12.5, Theme.SubText);
                            texts.Children.Add(note);
                            r.Children.Add(texts);
                            list.Children.Add(r);
                            states[a.Key] = m is null ? RowState.NoMatch : RowState.Waiting;
                            void Set(RowState st, string? msg)
                            {
                                states[a.Key] = st;
                                apply.IsEnabled = m is not null && st != RowState.Applied;
                                skip.IsEnabled = st != RowState.Skipped;
                                r.Opacity = st == RowState.Skipped ? 0.5 : 1;
                                note.Text = msg ?? st switch
                                {
                                    RowState.Applied => $"Applied: {m?.Name}",
                                    RowState.Skipped => "Skipped",
                                    RowState.NoMatch => "No exact match: search for one",
                                    _ => m!.Line,
                                };
                            }
                            // Already showing this very icon: applied.
                            if (m is not null && WebIconService.CreditFor(a.ShortcutId) is { } c && c.PageUrl == m.PageUrl && cx.Vm.Data.User.Find(a.ShortcutId)?.CustomIconPath == c.File) Set(RowState.Applied, null);
                            var app = a;
                            apply.Click += async () => { if (busy || m is null) return; busy = true; try { await Apply(app, m, Set); before.Source = after.Source; } finally { busy = false; } };
                            skip.Click += () => Set(RowState.Skipped, null);
                            find.Click += () => { searchFor = app.ShortcutId; done(false); };
                            rows.Add((a, m, Set, after));
                        }
                        int found = rows.Count(x => x.match is not null);
                        status.Text = $"{found} of {rows.Count} apps have a matching iOS icon. The pictures load one by one.";
                        applyAll.IsEnabled = found > 0;
                        // Previews one after another (spaced out).
                        foreach (var (_, m, _, after) in rows)
                        {
                            if (cts.IsCancellationRequested) return;
                            if (m is not null) after.Source = await WebIconService.ChoicePreviewAsync(m, 128, cts.Token);
                        }
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex) { Log.Warn("iOS look: " + ex.Message); status.Text = "Something went wrong loading the icons."; }
                }

                applyAll.Click += async () =>
                {
                    if (busy) return;
                    busy = true;
                    applyAll.IsEnabled = false;
                    int done2 = 0, failed = 0;
                    var todo = rows.Where(x => x.match is not null && states.GetValueOrDefault(x.app.Key) is not (RowState.Applied or RowState.Skipped)).ToList();
                    try
                    {
                        // Skipped rows stay skipped.
                        foreach (var (a, m, set, _) in todo)
                        {
                            if (states.GetValueOrDefault(a.Key) == RowState.Skipped) continue;
                            status.Text = $"Applying {done2 + failed + 1} of {todo.Count}…";
                            if (await Apply(a, m!, set)) done2++; else failed++;
                        }
                        status.Text = failed == 0 ? $"Done: {done2} new icon{(done2 == 1 ? "" : "s")}." : $"{done2} applied, {failed} couldn't be downloaded.";
                    }
                    catch (OperationCanceledException) { }
                    finally { busy = false; applyAll.IsEnabled = true; }
                };
                reset.Click += async () =>
                {
                    if (busy) return;
                    if (!await cx.Sheets.Confirm("Reset to Arctolite icons?", "Every Arctolite app gets its own Arctolite icon back.", "Reset")) return;
                    int n = WebIconService.ResetArctoliteApps(cx.Vm);
                    foreach (var (_, m, set, _) in rows) set(m is null ? RowState.NoMatch : RowState.Waiting, null);
                    status.Text = n == 0 ? "All apps already have their Arctolite icons." : $"{n} app{(n == 1 ? "" : "s")} back to Arctolite's icons.";
                };
                s.Loaded += (_, _) => Build();
                return s;
            }, 720);
            cts.Cancel();
            if (searchFor is null) break;
            // The search for one app, then back to the list.
            await FindForAppAsync(cx, searchFor);
        }
    }
}

/// <summary>
/// iOS Icon Gallery or AppIcons.co in an in-app browser (the Edge engine in Windows): the person browses and searches
/// the site as usual; on an icon's page "Use this icon for …" reads that page and downloads just its picture. Only the
/// two sites open here; downloads, pop-ups and permissions are refused.
/// </summary>
public sealed class IconBrowserWindow : Window
{
    static IconBrowserWindow? _open;
    static Task<CoreWebView2Environment>? _env;

    readonly WebIconsContext _cx;
    readonly string _appId;
    readonly string _appName;
    IconSite _site;
    string? _prefill;
    readonly WebView2 _view = new();
    readonly GlassButton _use;
    readonly TextBlock _status;
    bool _busy, _closed;

    public static void Open(WebIconsContext cx, string appId, IconSite site, string query)
    {
        try { _open?.Close(); } catch { }
        var w = new IconBrowserWindow(cx, appId, site, query);
        _open = w;
        w.Show();
    }

    IconBrowserWindow(WebIconsContext cx, string appId, IconSite site, string query)
    {
        _cx = cx;
        _appId = appId;
        _appName = cx.Vm.Library.Get(appId) is { } a ? cx.Vm.Library.DisplayName(a) : appId;
        _site = site;
        _prefill = query;
        Title = $"Icons for {_appName}";
        Owner = cx.Owner;
        Width = 1100;
        Height = 820;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Theme.Surface;
        Icon = AppIcons.Window("Launch");

        var root = new DockPanel();
        var bar = new DockPanel { Margin = new Thickness(12, 10, 12, 10) };
        var back = new GlassButton(Glyph.Back, null);
        System.Windows.Automation.AutomationProperties.SetName(back, "Back");
        back.Click += () => { if (_view.CoreWebView2?.CanGoBack == true) _view.CoreWebView2.GoBack(); };
        DockPanel.SetDock(back, Dock.Left);
        bar.Children.Add(back);
        var gallery = new GlassButton(null, "iOS Icon Gallery") { Margin = new Thickness(8, 0, 0, 0) };
        gallery.Click += () => Go(IconSite.IosIconGallery, WebIcons.SuggestedQuery(AppKeyOf(), _appName));
        var appicons = new GlassButton(null, "AppIcons.co") { Margin = new Thickness(8, 0, 0, 0) };
        appicons.Click += () => Go(IconSite.AppIconsCo, WebIcons.SuggestedQuery(AppKeyOf(), _appName));
        DockPanel.SetDock(gallery, Dock.Left);
        DockPanel.SetDock(appicons, Dock.Left);
        bar.Children.Add(gallery);
        bar.Children.Add(appicons);
        _use = new GlassButton(Glyph.Download, $"Use this icon for {_appName}", accent: true) { IsEnabled = false, Margin = new Thickness(8, 0, 0, 0) };
        _use.Click += () => _ = UseAsync();
        DockPanel.SetDock(_use, Dock.Right);
        bar.Children.Add(_use);
        _status = Ui.Text("Open an icon's page, then tap \"Use this icon\".", 13, Theme.SubText);
        _status.Margin = new Thickness(14, 0, 8, 0);
        bar.Children.Add(_status);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        var foot = Ui.Text("Icons belong to their developers and designers. Downloaded only when you tap \"Use this icon\", for personal use.", 12, Theme.SubText);
        foot.Margin = new Thickness(14, 6, 14, 8);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);
        root.Children.Add(_view);
        Content = root;

        Loaded += async (_, _) => await InitAsync();
        Closed += (_, _) => { _closed = true; if (_open == this) _open = null; try { _view.Dispose(); } catch { } };
    }

    string AppKeyOf() => ArctoliteApps.FromShortcutId(_appId)?.Key ?? "";

    static Task<CoreWebView2Environment> Env()
    {
        if (_env is { IsFaulted: true } or { IsCanceled: true }) _env = null;
        return _env ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(Storage.DataDir, "WebView2-Icons"));
    }

    async Task InitAsync()
    {
        try
        {
            await _view.EnsureCoreWebView2Async(await Env());
            var core = _view.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            // The sites' own "Download PNG": not here (the icon comes through "Use this icon").
            core.DownloadStarting += (_, e) => { e.Cancel = true; _status.Text = "Use \"Use this icon\" to take an icon."; };
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (WebIcons.IsSiteAddress(e.Uri)) core.Navigate(e.Uri);
            };
            core.NavigationStarting += (_, e) =>
            {
                if (WebIcons.IsSiteAddress(e.Uri) || e.Uri.StartsWith("about:", StringComparison.Ordinal)) return;
                e.Cancel = true;
                _status.Text = "Only iOS Icon Gallery and AppIcons.co open here.";
            };
            core.SourceChanged += (_, _) => Update();
            core.HistoryChanged += (_, _) => Update();
            core.NavigationCompleted += async (_, e) =>
            {
                Update();
                if (_prefill is { Length: > 0 } q && e.IsSuccess && !WebIcons.TryParseIconPageUrl(core.Source, out var _s, out var _i))
                {
                    _prefill = null;
                    try { await core.ExecuteScriptAsync(WebIcons.PrefillSearchScript(_site, q)); } catch (Exception ex) { Log.Info("Icon search prefill: " + ex.Message); }
                }
            };
            core.Navigate(WebIcons.Info(_site).SearchPage);
        }
        catch (Exception ex)
        {
            Log.Warn("Icon browser: " + ex.Message);
            _status.Text = "The web view couldn't start (Microsoft Edge WebView2 is needed).";
        }
    }

    void Go(IconSite site, string query)
    {
        _site = site;
        _prefill = query;
        try { _view.CoreWebView2?.Navigate(WebIcons.Info(site).SearchPage); } catch { }
    }

    void Update()
    {
        if (_closed) return;
        var src = _view.CoreWebView2?.Source;
        bool icon = WebIcons.TryParseIconPageUrl(src, out var site, out _);
        if (icon) _site = site;
        _use.IsEnabled = icon && !_busy;
        if (!_busy) _status.Text = icon ? $"Tap \"Use this icon\" to give {_appName} this icon." : "Search, then open an icon's page.";
    }

    async Task UseAsync()
    {
        var core = _view.CoreWebView2;
        if (_busy || core is null) return;
        var url = core.Source;
        if (!WebIcons.TryParseIconPageUrl(url, out var site, out _)) return;
        _busy = true;
        _use.IsEnabled = false;
        _status.Text = "Downloading the icon…";
        try
        {
            var json = await core.ExecuteScriptAsync(WebIcons.ReadPageScript);
            var html = JsonSerializer.Deserialize<string>(json) ?? "";
            var page = await Task.Run(() => WebIcons.ParseIconPage(site, html, url));
            if (page is null) { _status.Text = "No icon was found on this page."; return; }
            if (await WebIconService.ApplyAsync(_cx.Vm, _appId, page))
            {
                _cx.Toast($"{_appName} now uses the {page.Name} icon");
                Close();
            }
            else _status.Text = "That icon couldn't be downloaded. Try again later.";
        }
        catch (Exception ex)
        {
            Log.Warn("Use this icon: " + ex.Message);
            _status.Text = "That didn't work. Try again.";
        }
        finally
        {
            _busy = false;
            Update();
        }
    }
}
