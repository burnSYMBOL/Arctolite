using System.Globalization;

namespace Arctolite.UI.Apps.Maps;

/// <summary>Offline maps: the area on screen from OpenFreeMap (within its limits, started by the user), and what is kept.</summary>
public sealed partial class MapsWindow
{
    TextBlock? _loadText; Border? _loadBar; object? _loading;
    void OnDownload()
    {
        var d = MapsApp.Downloading; _downloadBar.IsVisible = d is not null; if (d is null) { _downloadBar.Child = null; _loading = null; return; } _downloadBar.Background = P.Card; double part = d.Progress.Total > 0 ? Math.Clamp((double)d.Progress.Done / d.Progress.Total, 0, 1) : 0;
        if (_loading != d || _downloadBar.Child is null)
        {
            _loading = d; var row = new DockPanel(); var no = Button(null, "Cancel", () => MapsApp.Downloading?.Cancel.Cancel()); no.Margin = new Thickness(12, 0, 0, 0); DockPanel.SetDock(no, Dock.Right); row.Children.Add(no); var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Ui.Text($"Downloading “{Plain(d.Name)}”", 14, P.Text, FontWeight.SemiBold)); _loadText = Ui.Text("", 12.5, P.SubText); s.Children.Add(_loadText); var track = new Grid { Height = 4, Margin = new Thickness(0, 6, 0, 0) }; track.Children.Add(new Border { Background = P.Line, CornerRadius = new CornerRadius(2) }); _loadBar = new Border { Background = P.AccentInk, CornerRadius = new CornerRadius(2), RenderTransformOrigin = RelativePoint.TopLeft }; track.Children.Add(_loadBar); s.Children.Add(track); row.Children.Add(s); _downloadBar.Child = row;
        }
        _loadText!.Text = d.Progress.Total > 0 ? $"{part:P0} · {OfflinePlan.Size(d.Progress.Bytes)}" : "Starting…"; _loadBar!.RenderTransform = new ScaleTransform(part, 1);
    }

    GeoBounds? OnScreen() => _osm ? _osmView?.Bounds : MapsUrls.ParseView(Source) is { } v ? TileMath.Viewport(v.Latitude, v.Longitude, v.Zoom, Math.Max(200, _mapCell.Bounds.Width), Math.Max(200, _mapCell.Bounds.Height)) : null;
    async Task DownloadHere()
    {
        if (Sheets.IsOpen) return; if (MapsApp.Downloading is not null) { Toast("An area is already downloading"); return; } if (!Online) { Toast("Connect to the internet to download maps"); return; } if (OnScreen() is not { IsValid: true } seen) { Toast("Move the map to the area you want first"); return; }
        var name = !_osm && MapsUrls.Describe(Source) is { IsDirections: false, Title: { Length: > 0 } t } ? Plain(t, 80) : OfflinePlan.DefaultName(seen); double factor = 1; GeoBounds Chosen() => OfflinePlan.FitToLimit(TileMath.Scale(seen, factor));
        var r = await Sheets.Show<(GeoBounds, string)?>(done =>
        {
            var s = new StackPanel(); var info = Ui.Text("", 15, weight: FontWeight.SemiBold, wrap: true); var note = Ui.Text("", 12.5, Skin.SubText, wrap: true); note.Margin = new Thickness(0, 6, 0, 0); void Update() { var b = Chosen(); info.Text = OfflinePlan.Estimate(b).Describe(); note.Text = (Math.Abs(b.East - TileMath.Scale(seen, factor).East) > 1e-9 ? "Made smaller to fit one download (3,000 tiles). Download the parts around it separately. " : "") + "Maps from OpenFreeMap, © OpenMapTiles, © OpenStreetMap contributors. A download stops at 50 MB; very dense cities may lose the closest zoom."; ShowPick(b); }
            s.Children.Add(Segment("Area", [(0.5, "Smaller"), (1.0, "On screen"), (2.0, "Larger"), (4.0, "Much larger")], () => factor, v => { factor = v; Update(); })); var card = new StackPanel(); card.Children.Add(info); card.Children.Add(note); s.Children.Add(new Border { Background = Skin.GlassFill, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12), Margin = new Thickness(0, 12, 0, 0), Child = card }); s.Children.Add(Caption("Name")); var box = new GlassTextBox("Name", name, 15); box.Box.MinHeight = 44; AutomationProperties.SetName(box.Box, "Name"); s.Children.Add(box); Update();
            return Frame("Download this area", "An OpenStreetMap map to use without the internet: streets, places, paths and labels, as close as you like.", s, Button(null, "Cancel", () => done(null)), Button(Glyph.Download, "Download", () => done((Chosen(), string.IsNullOrWhiteSpace(box.Text) ? name : Plain(box.Text, 80))), true));
        }, 600);
        ShowPick(null); if (r is { } x) await Download(x.Item1, x.Item2, null);
    }
    async Task Download(GeoBounds b, string name, string? update)
    {
        try
        {
            if (await MapsApp.DownloadArea(b, name, update) is not { } a) { if (!_closed) Toast("Download cancelled"); return; } if (_closed) return; SendAreas(); if (!IsActive && !MacApp.Headless) Mac.Notify("Offline map ready", $"“{a.Name}” is on this Mac.");
            Toast($"“{a.Name}” is ready offline ({OfflinePlan.Size(a.Bytes)})" + (a.Trimmed ? "; it stopped at 50 MB, so the closest zoom is drawn from the one before" : ""), "Show", () => ShowArea(a));
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException or System.Data.Common.DbException) { Log.Info("Offline download: " + e.Message); if (!_closed) Toast("The download didn't finish: " + (e is OperationCanceledException ? "OpenFreeMap didn't answer." : e.Message)); }
    }
    void ShowArea(OfflineArea a) { if (!_osm) OpenOsm(at: (a.Bounds.CenterLat, a.Bounds.CenterLon, 11)); FitTo(a.West, a.South, a.East, a.North, 0); }

    async Task ShowOfflineMaps()
    {
        if (Sheets.IsOpen) return; EndSearch(); Action? then = null; bool only = D.OfflineOnly;
        await Sheets.Show<bool?>(done =>
        {
            void After(Action a) { then = a; done(true); } var s = new StackPanel(); var l = new StackPanel(); void Fill()
            {
                l.Children.Clear(); var cat = MapsApp.Offline.Snapshot(); l.Children.Add(Note(cat.Areas.Count == 0 ? "Nothing downloaded yet." : $"{cat.Areas.Count} area{(cat.Areas.Count == 1 ? "" : "s")} · {OfflinePlan.Size(cat.TotalBytes)} on this Mac"));
                foreach (var a in cat.Areas)
                {
                    var detail = $"{OfflinePlan.Size(a.Bytes)} · {a.Downloaded.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture)}" + (cat.UpdateAvailable(a) ? " · update available" : "") + (a.Trimmed ? " · less detail" : ""); l.Children.Add(PlaceRow("sf:map", a.Name, detail, () => After(() => ShowArea(a)), async () =>
                    {
                        switch (await Sheets.Pick(a.Name, [("sf:map", "Show on the map"), (Glyph.Refresh, "Update"), (Glyph.Rename, "Rename"), (Glyph.Delete, "Delete")], detail))
                        {
                            case 0: After(() => ShowArea(a)); return; case 1: After(() => { if (Online) _ = Download(a.Bounds, a.Name, a.Id); else Toast("Connect to the internet to update maps"); }); return; case 2: if (await Sheets.Prompt("Rename", "Name", a.Name) is { } n && !string.IsNullOrWhiteSpace(n)) MapsApp.Offline.Rename(a.Id, Plain(n, 80)); break;
                            case 3: if (await Sheets.Confirm($"Delete “{a.Name}”?", $"Its {OfflinePlan.Size(a.Bytes)} of maps go from this Mac for good. You can download it again later.", "Delete", danger: true)) { MapsApp.Offline.Delete(a.Id); SendAreas(); } break;
                        }
                        Fill();
                    }));
                }
            }
            Fill(); s.Children.Add(Button(Glyph.Download, "Download the area on screen…", () => After(() => _ = DownloadHere()))); l.Margin = new Thickness(0, 14, 0, 0); s.Children.Add(l); s.Children.Add(Segment("The OpenStreetMap map uses", [(false, "Internet and downloads"), (true, "Downloads only")], () => D.OfflineOnly, v => { D.OfflineOnly = v; MapsApp.Save(); }));
            return Frame("Offline maps", "OpenStreetMap areas kept on this Mac. Maps shows them by itself when there's no internet.", s, Button(_osm ? "sf:globe" : "sf:map", _osm ? "Google Maps" : "OpenStreetMap map", () => After(() => SetEngine(_osm ? MapEngine.Google : MapEngine.OpenStreetMap))), Button(null, "Done", () => done(null), true));
        }, 640);
        bool was = _osm; then?.Invoke(); if (was && _osm && D.OfflineOnly != only) OpenOsm(_autoOffline); // (tiles from the internet or not: the style is another)
    }
}
