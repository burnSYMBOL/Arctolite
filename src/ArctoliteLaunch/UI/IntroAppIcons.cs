using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// The intro's Looks page: "App icons" — Arctolite's own icons or iOS-style icons (each Arctolite app with the icon of
/// the iPhone app it stands in for: Browser → Safari, Music → Apple Music…), so the apps feel familiar. A row of six
/// icons in each style shows the difference: Arctolite's are built in; the iOS ones come from the cache when there,
/// otherwise a small sample is fetched on request (after the existing personal-use notice). Choosing iOS runs the same
/// all-apps flow as Settings › Icons (<see cref="WebIconService.ApplyIosStyleAsync"/>) in the background, with
/// progress here; it carries on if you move to another page (<see cref="IosIconsRun"/>).
/// </summary>
internal static class IntroAppIcons
{
    /// <summary>The apps in the preview rows: familiar ones, and Calendar (drawn here, nothing downloaded).</summary>
    static readonly string[] SampleKeys = { "browser", "music", "notes", "calendar", "weather", "photos" };
    const double IconSize = 46;

    public static FrameworkElement Build(ILauncherHost host)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
        var head = new StackPanel();
        head.Children.Add(Ui.Text("App icons", 16, Theme.Text, FontWeights.SemiBold));
        head.Children.Add(Ui.Text("Arctolite's own icons, or the icons of the iPhone apps they stand in for (Browser → Safari, Music → Apple Music), so everything looks familiar. Change it any time in Settings › Icons.", 13, Theme.SubText, wrap: true));
        sp.Children.Add(head);

        bool ios = WebIconService.Store.IosStyle || IosIconsRun.Running;
        var chips = new ChoiceChips(new[] { "Arctolite icons", "iOS-style icons" }, ios ? 1 : 0) { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var b in chips.Children.OfType<GlassButton>()) { b.MinHeight = 52; b.MinWidth = 92; }
        AutomationProperties.SetName(chips, "App icons");
        sp.Children.Add(chips);

        var arcRow = PreviewRow("Arctolite");
        var iosRow = PreviewRow("iOS-style");
        sp.Children.Add(arcRow.Root);
        sp.Children.Add(iosRow.Root);
        void Emphasise(int i) { arcRow.Root.Opacity = i == 0 ? 1 : 0.55; iosRow.Root.Opacity = i == 1 ? 1 : 0.55; }
        Emphasise(chips.Selected);

        // Progress of the all-apps run (lives on after this page is gone).
        var status = Ui.Text("", 13, Theme.SubText, wrap: true);
        status.Margin = new Thickness(0, 8, 0, 4);
        var track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Theme.Track, Margin = new Thickness(0, 0, 0, 4) };
        var fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Theme.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        track.Child = fill;
        var stop = new GlassButton(null, "Stop", glyphSize: 14) { MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        stop.Click += IosIconsRun.Stop;
        sp.Children.Add(status);
        sp.Children.Add(track);
        sp.Children.Add(stop);
        void ShowRun()
        {
            var r = IosIconsRun.State;
            status.Text = r.Message;
            status.Visibility = r.Message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            track.Visibility = r.Running ? Visibility.Visible : Visibility.Collapsed;
            stop.Visibility = r.Running ? Visibility.Visible : Visibility.Collapsed;
            fill.Width = r.Total > 0 && track.ActualWidth > 0 ? track.ActualWidth * Math.Clamp((double)r.Done / r.Total, 0, 1) : 0;
            if (!r.Running && chips.Selected == 1 && !WebIconService.Store.IosStyle) { chips.Select(0, raise: false); Emphasise(0); }
        }
        track.SizeChanged += (_, _) => ShowRun();
        sp.Loaded += (_, _) => { IosIconsRun.Changed -= ShowRun; IosIconsRun.Changed += ShowRun; ShowRun(); };
        sp.Unloaded += (_, _) => IosIconsRun.Changed -= ShowRun;

        var cx = new WebIconsContext(host.Vm, host.Sheets, host.OwnerWindow, host.Toast);
        chips.SelectionChanged += async i =>
        {
            Emphasise(i);
            try
            {
                if (i == 1)
                {
                    if (!await WebIconsUi.EnsureNoticeAsync(cx)) { chips.Select(0, raise: false); Emphasise(0); return; }
                    IosIconsRun.Start(cx);
                    if (!iosRow.Filled) _ = FillIos(iosRow, cx, online: true);
                }
                else IosIconsRun.TurnOff(cx);
            }
            catch (Exception ex) { Log.Warn("Intro app icons: " + ex.Message); }
        };

        _ = FillArctolite(arcRow);
        _ = FillIos(iosRow, cx, online: false);
        return sp;
    }

    sealed class Row
    {
        public required StackPanel Root;
        public required StackPanel Icons;
        public required StackPanel Extra;
        public bool Filled;
    }

    static Row PreviewRow(string caption)
    {
        var root = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var label = Ui.Text(caption, 12.5, Theme.SubText, FontWeights.SemiBold);
        label.Margin = new Thickness(2, 0, 0, 4);
        root.Children.Add(label);
        var icons = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var _ in SampleKeys) icons.Children.Add(Slot());
        root.Children.Add(icons);
        var extra = new StackPanel();
        root.Children.Add(extra);
        return new Row { Root = root, Icons = icons, Extra = extra };
    }

    /// <summary>A placeholder rounded square (an icon goes in it when it's loaded).</summary>
    static Border Slot() => new()
    {
        Width = IconSize, Height = IconSize, CornerRadius = new CornerRadius(IconSize * 0.225), Margin = new Thickness(0, 0, 10, 0),
        Background = Theme.Track, ClipToBounds = true,
    };

    static void Put(Row row, int i, ImageSource? img, string name)
    {
        if (row.Icons.Children[i] is not Border slot) return;
        AutomationProperties.SetName(slot, name);
        slot.ToolTip = name;
        if (img is null) return;
        slot.Background = Brushes.Transparent;
        slot.Child = new Image { Source = img, Width = IconSize, Height = IconSize, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(slot.Child, BitmapScalingMode.HighQuality);
    }

    static string Name(string key) => ArctoliteApps.All.FirstOrDefault(a => a.Key == key)?.ShortLabel ?? key;

    static async Task FillArctolite(Row row)
    {
        for (int i = 0; i < SampleKeys.Length; i++)
        {
            var app = ArctoliteApps.All.FirstOrDefault(a => a.Key == SampleKeys[i]);
            if (app is null) continue;
            BitmapSource? img = null;
            try { img = await Task.Run(() => AppIcons.Get(app.Pascal, 96)); } // frozen: built off the UI thread
            catch (Exception ex) { Log.Info("Intro icon: " + ex.Message); }
            Put(row, i, img, app.ShortLabel);
        }
        row.Filled = true;
    }

    /// <summary>
    /// The iOS row: from the cache (offline); with <paramref name="online"/>, the missing ones are fetched (paced, after
    /// the notice). Without, a "Show iOS icons" button offers that.
    /// </summary>
    static async Task FillIos(Row row, WebIconsContext cx, bool online)
    {
        int missing = 0;
        for (int i = 0; i < SampleKeys.Length; i++)
        {
            var key = SampleKeys[i];
            if (row.Icons.Children[i] is Border { Child: Image }) continue;
            BitmapSource? img = null;
            try
            {
                img = await WebIconService.CachedIosPreviewAsync(key);
                if (img is null && online && await WebIconService.IosChoiceAsync(key) is { } choice)
                    img = await WebIconService.ChoicePreviewAsync(choice, 96);
            }
            catch (Exception ex) { Log.Info("Intro iOS icon: " + ex.Message); }
            Put(row, i, img, Name(key) + " (iOS style)");
            if (img is null) missing++;
        }
        row.Filled = missing == 0;
        row.Extra.Children.Clear();
        if (missing == 0) return;
        if (online)
        {
            var t = Ui.Text("Some iOS icons couldn't be loaded (offline?).", 12.5, Theme.SubText, wrap: true);
            t.Margin = new Thickness(2, 6, 0, 0);
            row.Extra.Children.Add(t);
            return;
        }
        var show = new GlassButton(Glyph.Globe, "Show iOS icons", glyphSize: 14) { MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetName(show, "Show a sample of the iOS-style icons (downloads six small pictures)");
        show.Click += async () =>
        {
            try
            {
                if (!await WebIconsUi.EnsureNoticeAsync(cx)) return;
                show.IsEnabled = false;
                show.Text = "Loading…";
                await FillIos(row, cx, online: true);
            }
            catch (Exception ex) { Log.Warn("Intro iOS sample: " + ex.Message); }
        };
        row.Extra.Children.Add(show);
        var note = Ui.Text("A small sample from iOS Icon Gallery, about a second apart. Icons belong to their developers and designers; for personal use.", 12, Theme.SubText, wrap: true);
        note.Margin = new Thickness(2, 4, 0, 0);
        row.Extra.Children.Add(note);
    }
}

/// <summary>
/// "iOS-style icons" for every Arctolite app, started from the intro: runs on (on the UI thread's async flow, network
/// awaited, never blocking) whether or not the page that started it is still shown, and reports its progress to
/// whoever listens. Switching back to Arctolite icons while it runs stops it, then puts the Arctolite icons back.
/// </summary>
internal static class IosIconsRun
{
    public sealed record Snapshot(bool Running, int Done, int Total, string Message);

    static CancellationTokenSource? _cts;
    static bool _offAfter;
    public static Snapshot State { get; private set; } = new(false, 0, 0, "");
    public static bool Running => State.Running;
    public static event Action? Changed;

    static void Set(Snapshot s) { State = s; try { Changed?.Invoke(); } catch (Exception ex) { Log.Warn("iOS icons progress: " + ex.Message); } }

    public static async void Start(WebIconsContext cx)
    {
        _offAfter = false;
        if (Running) return;
        bool wasOn = WebIconService.Store.IosStyle;
        var cts = _cts = new CancellationTokenSource();
        Set(new(true, 0, 0, "Getting iOS Icon Gallery's list…"));
        var progress = new Progress<(int Done, int Total, string Label)>(p =>
        {
            if (!Running || p.Total <= 0) return;
            Set(new(true, p.Done, p.Total, p.Label.Length > 0 ? $"Getting iOS icons: {p.Label}, {Math.Min(p.Done + 1, p.Total)} of {p.Total}… You can carry on meanwhile." : "Finishing…"));
        });
        WebIconService.IosStyleResult? r = null;
        try { r = await WebIconService.ApplyIosStyleAsync(cx.Vm, progress, cts.Token); }
        catch (Exception ex) { Log.Warn("iOS-style icons (intro): " + ex.Message); }
        _cts = null;
        if (_offAfter)
        {
            _offAfter = false;
            int n = WebIconService.RemoveIosStyle(cx.Vm);
            Set(new(false, 0, 0, n > 0 ? "Back to Arctolite's icons." : ""));
            return;
        }
        if (!wasOn && (r is null || r.Offline || r.Applied + r.Already == 0 && WebIconService.Store.Credits.Values.All(c => !c.Auto)))
        {
            // Nothing could be done: leave it off rather than on with no icons (as Settings › Icons does).
            WebIconService.RemoveIosStyle(cx.Vm);
            Set(new(false, 0, 0, r is { Offline: true } || r is null
                ? "iOS Icon Gallery couldn't be reached, so the Arctolite icons stay. Try again later in Settings › Icons."
                : "No iOS icons could be downloaded, so the Arctolite icons stay."));
            return;
        }
        Set(new(false, r?.Total ?? 0, r?.Total ?? 0, r is null ? "" : Summary(r)));
    }

    static string Summary(WebIconService.IosStyleResult r)
    {
        var got = r.Applied + r.Already;
        var text = $"iOS-style icons are on: {got} app{(got == 1 ? "" : "s")}";
        if (r.Failed > 0) text += $", {r.Failed} still to get (Settings › Icons › Get missing icons)";
        return (r.Cancelled ? "Stopped. " : "") + text + ".";
    }

    public static void Stop() => _cts?.Cancel();

    /// <summary>Arctolite icons: stops a run first (the icons it put there come back when it has stopped).</summary>
    public static void TurnOff(WebIconsContext cx)
    {
        if (Running) { _offAfter = true; _cts?.Cancel(); Set(State with { Message = "Stopping…" }); return; }
        if (!WebIconService.Store.IosStyle) return;
        WebIconsUi.TurnOffIosStyle(cx);
        Set(new(false, 0, 0, ""));
    }
}
