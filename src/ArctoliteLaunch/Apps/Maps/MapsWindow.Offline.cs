using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Arctolite.Core.Apps.Maps;
using Arctolite.Core.Apps.Maps.Offline;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Maps;

/// <summary>
/// Offline maps: download the area on screen (OpenFreeMap tiles, within its per-download limits), and the storage
/// manager (size, update, rename, delete, "downloaded only").
/// </summary>
public sealed partial class MapsWindow
{
    readonly Border _downloadBar = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(16, 0, 16, 10), CornerRadius = new CornerRadius(18), Padding = new Thickness(18, 8, 8, 8), MinHeight = 56 };

    void OnDownloadChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnDownloadChanged); return; }
        var d = MapsApp.Downloading;
        if (d is null) { _downloadBar.Visibility = Visibility.Collapsed; _downloadBar.Child = null; return; }
        _downloadBar.Background = P.Card;
        var row = new DockPanel { LastChildFill = true };
        var cancel = new GlassButton(null, "Cancel") { Height = 44, Margin = new Thickness(10, 0, 0, 0) };
        cancel.Click += MapsApp.CancelDownload;
        DockPanel.SetDock(cancel, Dock.Right);
        row.Children.Add(cancel);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var p = d.Progress;
        double frac = p.Total > 0 ? (double)p.Done / p.Total : 0;
        texts.Children.Add(Text($"Downloading “{d.Name}”", 15, weight: FontWeights.SemiBold));
        texts.Children.Add(Text(p.Total > 0 ? $"{frac:P0} · {OfflinePlan.Size(p.Bytes)}" : "Starting…", 13, sub: true));
        var bar = new ProgressBar { Height = 6, Minimum = 0, Maximum = 1, Value = frac, Margin = new Thickness(0, 6, 0, 0), Foreground = Theme.AccentBrush, Background = P.Line, BorderThickness = new Thickness(0) };
        texts.Children.Add(bar);
        row.Children.Add(texts);
        _downloadBar.Child = row;
        _downloadBar.Visibility = Visibility.Visible;
    }

    /// <summary>The box on screen now: the OpenStreetMap map's, or Google's (from its address and the view's size).</summary>
    GeoBounds? VisibleBounds()
    {
        if (_osm) return _osmView?.Bounds;
        if (MapsUrls.ParseView(Source) is not { } v) return null;
        double w = Math.Max(200, _mapCell.ActualWidth), h = Math.Max(200, _mapCell.ActualHeight);
        return TileMath.Viewport(v.Latitude, v.Longitude, v.Zoom, w, h);
    }

    // ───────── downloading the area on screen ─────────

    async Task DownloadThisArea()
    {
        EndSearch();
        if (MapsApp.Downloading is not null) { Toast("An area is already downloading"); return; }
        if (!Online) { Toast("Connect to the internet to download maps"); return; }
        if (VisibleBounds() is not { IsValid: true } visible) { Toast("Move the map to the area you want first"); return; }
        string suggested = _osm ? OfflinePlan.DefaultName(visible) : MapsUrls.Describe(Source).Title is { Length: > 0 } t ? t : OfflinePlan.DefaultName(visible);
        double factor = 1;
        GeoBounds Chosen() => OfflinePlan.FitToLimit(TileMath.Scale(visible, factor));
        ShowPick(Chosen());
        await Task.Delay(150); // let the outline draw before the picture is taken
        var result = await Sheet<(GeoBounds, string)?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Download this area", "OpenStreetMap maps you can use without the internet: streets, places, paths and labels, zoomed in as far as you like."));
            var info = Ui.Text("", 15, Theme.Text, wrap: true);
            var note = Ui.Text("", 13, Theme.SubText, wrap: true);
            note.Margin = new Thickness(0, 4, 0, 0);
            void Update()
            {
                var b = Chosen();
                var est = OfflinePlan.Estimate(b);
                info.Text = est.Describe();
                bool cut = Math.Abs(b.East - TileMath.Scale(visible, factor).East) > 1e-9;
                note.Text = (cut ? "Made smaller to fit one download (3,000 tiles). Download the parts around it separately. " : "")
                    + "Maps from OpenFreeMap, © OpenMapTiles, © OpenStreetMap contributors. The download stops at 50 MB; very dense cities may lose the closest zoom.";
                ShowPick(b);
            }
            s.Children.Add(Segment("Area", new[] { (0.5, "Smaller"), (1.0, "On screen"), (2.0, "Larger"), (4.0, "Much larger") }, () => factor, v => { factor = v; Update(); }));
            var card = new Border { Background = Theme.GlassFill, CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 8, 0, 8) };
            var inner = new StackPanel();
            inner.Children.Add(info);
            inner.Children.Add(note);
            card.Child = inner;
            s.Children.Add(card);
            var nameLabel = Ui.Text("Name", 14, Theme.SubText, FontWeights.SemiBold);
            nameLabel.Margin = new Thickness(2, 6, 0, 6);
            s.Children.Add(nameLabel);
            var name = new TextBox { Text = suggested, FontSize = Theme.Fs(17), Padding = new Thickness(12, 10, 12, 10), MinHeight = 52, FontFamily = Theme.UiFont };
            s.Children.Add(name);
            Update();
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var go = new GlassButton("", "Download", accent: true);
            go.Click += () => done((Chosen(), name.Text));
            s.Children.Add(SheetHost.Buttons(cancel, go));
            return s;
        }, 620);
        ShowPick(null);
        if (result is not { } r) return;
        await RunDownload(r.Item1, r.Item2, null);
    }

    async Task RunDownload(GeoBounds bounds, string name, string? updateId)
    {
        try
        {
            var area = await MapsApp.DownloadArea(bounds, name, updateId);
            if (area is null) { Toast("Download cancelled"); return; }
            Toast(area.Trimmed
                ? $"“{area.Name}” is ready offline ({OfflinePlan.Size(area.Bytes)}); it stopped at 50 MB, so the closest zoom is drawn from the one below"
                : $"“{area.Name}” is ready offline ({OfflinePlan.Size(area.Bytes)})",
                "Show", () => { if (!_osm) OpenOsm(); PostMap(new { cmd = "fit", bounds = new[] { area.West, area.South, area.East, area.North } }); });
        }
        catch (Exception ex)
        {
            Log.Info("Maps offline download: " + ex.Message);
            Toast("The download didn't finish: " + ex.Message);
        }
    }

    // ───────── the storage manager ─────────

    async Task ShowOfflineMaps()
    {
        EndSearch();
        string? action = null;
        OfflineArea? target = null;
        bool onlyBefore = D.OfflineOnly;
        await Sheet<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Offline maps", "OpenStreetMap areas kept on this PC. Maps shows them by itself when there's no internet."));
            var list = new StackPanel();
            Brush fg = Theme.Text, sub = Theme.SubText, rest = Theme.GlassFill;

            void Rebuild()
            {
                list.Children.Clear();
                var cat = MapsApp.Offline.Snapshot();
                var total = Ui.Text(cat.Areas.Count == 0 ? "Nothing downloaded yet." : $"{cat.Areas.Count} area{(cat.Areas.Count == 1 ? "" : "s")} · {OfflinePlan.Size(cat.TotalBytes)} on this PC", 14, sub, FontWeights.SemiBold);
                total.Margin = new Thickness(4, 4, 0, 10);
                list.Children.Add(total);
                foreach (var a in cat.Areas)
                {
                    var detail = $"{OfflinePlan.Size(a.Bytes)} · {a.Downloaded.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture)}"
                        + (cat.UpdateAvailable(a) ? " · update available" : "") + (a.Trimmed ? " · less detail" : "");
                    list.Children.Add(PlaceRow("", a.Name, detail, () => { target = a; action = "show"; done(true); }, fg, sub, rest, more: async () =>
                    {
                        int i = await Sheets.Pick(a.Name, new[] { ("", "Show on the map"), (Glyph.Refresh, "Update"), (Glyph.Rename, "Rename"), (Glyph.Delete, "Delete") }, detail);
                        switch (i)
                        {
                            case 0: target = a; action = "show"; done(true); return;
                            case 1: target = a; action = "update"; done(true); return;
                            case 2:
                                var n = await Sheets.Prompt("Rename", "Name", a.Name);
                                if (!string.IsNullOrWhiteSpace(n)) MapsApp.Offline.Rename(a.Id, n);
                                break;
                            case 3:
                                if (await Sheets.Confirm("Delete “" + a.Name + "”?", $"Its {OfflinePlan.Size(a.Bytes)} of maps are removed from this PC. You can download it again later.", "Delete", danger: true))
                                    MapsApp.Offline.Delete(a.Id);
                                break;
                        }
                        Rebuild();
                    }));
                }
            }

            Rebuild();
            root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            bool offlineOnly = D.OfflineOnly;
            onlyBefore = offlineOnly;
            root.Children.Add(Segment("OpenStreetMap map uses", new[] { (false, "Internet + downloads"), (true, "Downloads only") }, () => offlineOnly, v =>
            {
                offlineOnly = v;
                MapsApp.Reload();
                D.OfflineOnly = v;
                MapsApp.Save();
            }));
            var download = new GlassButton("", "Download the area on screen", accent: true);
            download.Click += () => { action = "download"; done(true); };
            var osm = new GlassButton("", _osm ? "Google Maps" : "Show the map");
            osm.Click += () => { action = _osm ? "google" : "osm"; done(true); };
            var close = new GlassButton(null, "Done");
            close.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(close, osm, download));
            return root;
        }, 680);

        switch (action)
        {
            case "download": await DownloadThisArea(); break;
            case "osm": SetEngine(MapEngine.OpenStreetMap); break;
            case "google": SetEngine(MapEngine.Google); break;
            case "show" when target is not null:
                if (!_osm) OpenOsm(at: (target.Bounds.CenterLat, target.Bounds.CenterLon, 11));
                else PostMap(new { cmd = "fit", bounds = new[] { target.West, target.South, target.East, target.North } });
                break;
            case "update" when target is not null:
                if (!Online) { Toast("Connect to the internet to update maps"); break; }
                await RunDownload(target.Bounds, target.Name, target.Id);
                break;
        }
        if (_osm && D.OfflineOnly != onlyBefore) OpenOsm(_autoOffline); // tiles from the internet or not: reload the style
    }
}
