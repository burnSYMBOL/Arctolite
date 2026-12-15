using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Apps.Maps;
using Arctolite.Core.Apps.Maps.Offline;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Maps;

/// <summary>
/// A saved place's own sheet (notes, photos, lists, share links), place lists, and GeoJSON import and export.
/// </summary>
public sealed partial class MapsWindow
{
    static string PhotoDir(string placeId) => Path.Combine(AppHost.DataDir(MapsApp.Info), "Photos", placeId);

    // ───────── one place ─────────

    async Task ShowPlace(SavedPlace p)
    {
        EndSearch();
        MapsApp.Reload();
        string? action = null;
        var notesBox = new TextBox
        {
            Text = p.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 96, MaxHeight = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = Theme.Fs(16), Padding = new Thickness(12, 10, 12, 10), FontFamily = Theme.UiFont,
        };
        AutomationProperties.SetName(notesBox, "Notes");
        await Sheet<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header(p.Name, p.Detail.Length > 0 ? p.Detail : null));

            // Actions: big buttons in a wrapping row.
            var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            void Act(string glyph, string label, string key)
            {
                var b = new GlassButton(glyph, label) { Height = 52, Margin = new Thickness(0, 0, 8, 8) };
                b.Click += () => { action = key; done(true); };
                actions.Children.Add(b);
            }
            Act("", "Show on map", "show");
            Act("", "Directions", "directions");
            Act(Glyph.Search, "Nearby", "nearby");
            Act(Glyph.Copy, "Copy link", "share");
            root.Children.Add(actions);

            root.Children.Add(Label("NOTES"));
            root.Children.Add(notesBox);

            // Photos.
            root.Children.Add(Label("PHOTOS"));
            var photos = new WrapPanel();
            void FillPhotos()
            {
                photos.Children.Clear();
                foreach (var file in p.Photos.ToList())
                {
                    var path = Path.Combine(PhotoDir(p.Id), file);
                    var img = new Image { Width = 120, Height = 90, Stretch = Stretch.UniformToFill };
                    var frame = new Border { Width = 120, Height = 90, CornerRadius = new CornerRadius(12), ClipToBounds = true, Background = Theme.GlassFill, Child = img };
                    var tile = new GlassButton(null) { Child = frame, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(12) };
                    AutomationProperties.SetName(tile, "Photo, tap for options");
                    tile.Click += async () =>
                    {
                        int i = await Sheets.Pick("Photo", new[] { (Glyph.Open, "Open"), (Glyph.Delete, "Remove from this place") });
                        if (i == 0) { try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { } }
                        else if (i == 1)
                        {
                            p.Photos.Remove(file);
                            MapsApp.Save();
                            try { File.Delete(path); } catch { }
                            FillPhotos();
                        }
                    };
                    photos.Children.Add(tile);
                    _ = LoadThumb(img, path);
                }
                var add = new GlassButton("", "Add photos") { Height = 90, Width = 120, Margin = new Thickness(0, 0, 8, 8) };
                add.Click += async () => { if (await AddPhotos(p)) FillPhotos(); };
                photos.Children.Add(add);
            }
            FillPhotos();
            root.Children.Add(photos);

            // Lists.
            root.Children.Add(Label("LISTS"));
            var lists = new WrapPanel();
            void FillLists()
            {
                lists.Children.Clear();
                foreach (var l in Lib.Lists)
                {
                    var b = new GlassButton(null, l.Name) { Height = 48, CornerRadius = new CornerRadius(24), Margin = new Thickness(0, 0, 8, 8) };
                    b.SetAccent(p.ListIds.Contains(l.Id));
                    b.Click += () => { Lib.SetInList(p, l.Id, !p.ListIds.Contains(l.Id)); MapsApp.Save(); FillLists(); };
                    lists.Children.Add(b);
                }
                var add = new GlassButton(Glyph.Add, "New list") { Height = 48, CornerRadius = new CornerRadius(24), Margin = new Thickness(0, 0, 8, 8) };
                add.Click += async () =>
                {
                    var n = await Sheets.Prompt("New list", "Name", "", "Create");
                    if (string.IsNullOrWhiteSpace(n)) return;
                    var l = Lib.CreateList(n);
                    Lib.SetInList(p, l.Id, true);
                    MapsApp.Save();
                    FillLists();
                };
                lists.Children.Add(add);
            }
            FillLists();
            root.Children.Add(lists);

            var more = new GlassButton(Glyph.More, "More");
            more.Click += async () =>
            {
                int i = await Sheets.Pick(p.Name, new[] { (Glyph.Rename, "Rename"), (Glyph.Copy, "Copy OpenStreetMap link"), (Glyph.Upload, "Export as GeoJSON"), (Glyph.Delete, "Remove from Saved") });
                if (i == 0) { action = "rename"; done(true); }
                else if (i == 1) { action = "osm"; done(true); }
                else if (i == 2) { action = "export"; done(true); }
                else if (i == 3) { action = "remove"; done(true); }
            };
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            root.Children.Add(SheetHost.Buttons(more, ok));
            return new ScrollViewer { Content = root, MaxHeight = 720, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        }, 680);

        if (notesBox.Text != p.Notes) { p.Notes = notesBox.Text.TrimEnd(); MapsApp.Save(); }
        switch (action)
        {
            case "show":
                if (_osm && p.HasPoint) OsmGo(p.Latitude!.Value, p.Longitude!.Value, 16); else GoSaved(p);
                break;
            case "directions": await Directions(p.RouteText); break;
            case "nearby":
                if (p.HasPoint) await ShowNearby(p.Latitude!.Value, p.Longitude!.Value);
                else Toast("This place has no map position saved; open it on the map first");
                break;
            case "share": Copy(p.HasPoint ? PlaceLinks.GoogleMaps(p.Latitude!.Value, p.Longitude!.Value) : MapsUrls.Search(p.Query), "Google Maps link copied"); break;
            case "osm":
                if (p.HasPoint) Copy(PlaceLinks.OpenStreetMap(p.Latitude!.Value, p.Longitude!.Value), "OpenStreetMap link copied");
                else Toast("This place has no map position saved");
                break;
            case "export": await ExportGeoJson(new[] { p }, p.Name); break;
            case "rename":
                await Freeze();
                var n = await Sheets.Prompt("Rename", "Name", p.Name);
                if (!string.IsNullOrWhiteSpace(n)) { Lib.Rename(p.Id, n); MapsApp.Save(); }
                break;
            case "remove":
                int index = Lib.Places.IndexOf(p);
                Lib.Remove(p.Id);
                MapsApp.Save();
                Toast($"Removed “{p.Name}”", "Undo", () => { Lib.Places.Insert(Math.Clamp(index, 0, Lib.Places.Count), p); MapsApp.Save(); });
                break;
        }
    }

    static TextBlock Label(string text)
    {
        var t = Ui.Text(text, 13, Theme.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(2, 12, 0, 8);
        return t;
    }

    void Copy(string text, string done)
    {
        try { Clipboard.SetText(text); Toast(done); } catch { Toast("Couldn't copy"); }
    }

    static async Task LoadThumb(Image img, string path)
    {
        var bmp = await Task.Run(() =>
        {
            try
            {
                var b = new BitmapImage();
                using var fs = File.OpenRead(path);
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.DecodePixelWidth = 240;
                b.StreamSource = fs;
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch { return null; }
        });
        if (bmp is not null) img.Source = bmp;
    }

    /// <summary>Copies pictures into the place's photo folder. True when any were added.</summary>
    async Task<bool> AddPhotos(SavedPlace p)
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog
        {
            Title = "Add photos to " + p.Name,
            Filter = "Pictures|*.jpg;*.jpeg;*.png;*.heic;*.webp;*.bmp;*.gif|All files|*.*",
            Multiselect = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dlg.ShowDialog(this) != true) return false;
        var dir = PhotoDir(p.Id);
        var added = await Task.Run(() =>
        {
            var names = new List<string>();
            Directory.CreateDirectory(dir);
            foreach (var src in dlg.FileNames.Take(50))
            {
                try
                {
                    var name = Guid.NewGuid().ToString("N")[..12] + Path.GetExtension(src).ToLowerInvariant();
                    File.Copy(src, Path.Combine(dir, name));
                    names.Add(name);
                }
                catch (Exception ex) { Log.Info("Maps photo: " + ex.Message); }
            }
            return names;
        });
        if (added.Count == 0) return false;
        MapsApp.Reload();
        if (Lib.Places.FirstOrDefault(x => x.Id == p.Id) is { } live && !ReferenceEquals(live, p)) live.Photos.AddRange(added);
        p.Photos.AddRange(added);
        MapsApp.Save();
        return true;
    }

    // ───────── lists ─────────

    async Task ShowList(PlaceList list)
    {
        string? action = null;
        SavedPlace? pick = null;
        await Sheet<bool?>(done =>
        {
            var root = new StackPanel();
            var places = Lib.PlacesIn(list.Id).ToList();
            root.Children.Add(SheetHost.Header(list.Name, places.Count == 1 ? "1 place" : $"{places.Count} places"));
            var rows = new StackPanel();
            if (places.Count == 0)
            {
                var none = Ui.Text("No places yet. Open a saved place and tap this list's name to add it.", 15, Theme.SubText, wrap: true);
                none.Margin = new Thickness(4, 0, 4, 8);
                rows.Children.Add(none);
            }
            foreach (var p in places)
                rows.Children.Add(PlaceRow(Glyph.StarFill, p.Name, p.Notes.Length > 0 ? p.Notes.Split('\n')[0] : p.Detail, () => { pick = p; action = "place"; done(true); }, Theme.Text, Theme.SubText, Theme.GlassFill));
            root.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var tools = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            void Tool(string glyph, string label, string key, bool enabled = true)
            {
                var b = new GlassButton(glyph, label) { Height = 52, Margin = new Thickness(0, 0, 8, 8), IsEnabled = enabled };
                b.Click += () => { action = key; done(true); };
                tools.Children.Add(b);
            }
            Tool("", "Show all on map", "map", places.Any(p => p.HasPoint));
            Tool(Glyph.Upload, "Export GeoJSON", "export", places.Count > 0);
            Tool(Glyph.Copy, "Copy links", "copy", places.Count > 0);
            Tool(Glyph.Rename, "Rename", "rename");
            Tool(Glyph.Delete, "Delete list", "delete");
            root.Children.Add(tools);
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(ok));
            return root;
        }, 640);

        var inList = Lib.PlacesIn(list.Id).ToList();
        switch (action)
        {
            case "place" when pick is not null: await ShowPlace(pick); break;
            case "map": ShowOnOsm(inList); break;
            case "export": await ExportGeoJson(inList, list.Name); break;
            case "copy": Copy(PlacesGeoJson.ShareText(inList, list.Name), "Links copied: paste them in a message"); break;
            case "rename":
                await Freeze();
                var n = await Sheets.Prompt("Rename list", "Name", list.Name);
                if (!string.IsNullOrWhiteSpace(n)) { Lib.RenameList(list.Id, n); MapsApp.Save(); }
                break;
            case "delete":
                await Freeze();
                if (await Sheets.Confirm($"Delete “{list.Name}”?", "The places in it stay in Saved.", "Delete", danger: true))
                {
                    Lib.DeleteList(list.Id);
                    MapsApp.Save();
                }
                break;
        }
    }

    /// <summary>The OpenStreetMap map, fitted around these places' pins.</summary>
    void ShowOnOsm(IReadOnlyCollection<SavedPlace> places)
    {
        var pts = places.Where(p => p.HasPoint).ToList();
        if (pts.Count == 0) { Toast("None of these places has a map position"); return; }
        double w = pts.Min(p => p.Longitude!.Value), e = pts.Max(p => p.Longitude!.Value), s = pts.Min(p => p.Latitude!.Value), n = pts.Max(p => p.Latitude!.Value);
        var box = new[] { w - 0.002, s - 0.002, e + 0.002, n + 0.002 };
        if (!_osm)
        {
            OpenOsm(at: ((s + n) / 2, (w + e) / 2, 12));
            _fitWhenReady = box;
        }
        else PostMap(new { cmd = "fit", bounds = box });
    }

    double[]? _fitWhenReady;

    // ───────── GeoJSON ─────────

    async Task ExportGeoJson(IReadOnlyCollection<SavedPlace> places, string name)
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog
        {
            Title = "Export places",
            FileName = string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim() is { Length: > 0 } f ? f : "Places",
            DefaultExt = ".geojson",
            Filter = "GeoJSON|*.geojson|JSON|*.json",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != true) return;
        var json = PlacesGeoJson.Export(places, name);
        try
        {
            await File.WriteAllTextAsync(dlg.FileName, json);
            Toast($"Exported {places.Count} place{(places.Count == 1 ? "" : "s")}", "Show", () =>
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + dlg.FileName + "\"") { UseShellExecute = true }); } catch { }
            });
        }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }

    async Task ImportGeoJson()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog
        {
            Title = "Import places",
            Filter = "GeoJSON|*.geojson;*.json|All files|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var info = new FileInfo(dlg.FileName);
            if (info.Length > 30_000_000) { Toast("That file is too big to import"); return; }
            var (name, places) = await Task.Run(() => PlacesGeoJson.Import(File.ReadAllText(dlg.FileName)));
            if (places.Count == 0) { Toast("No places with a position or an address in that file"); return; }
            MapsApp.Reload();
            var (list, added) = PlacesGeoJson.ImportInto(Lib, name, places, Path.GetFileNameWithoutExtension(dlg.FileName));
            MapsApp.Save();
            Toast($"Imported {places.Count} place{(places.Count == 1 ? "" : "s")} into “{list.Name}”" + (added < places.Count ? $" ({places.Count - added} already saved)" : ""), "Open", () => _ = ShowList(list));
        }
        catch (Exception ex) { Toast("Couldn't import: " + ex.Message); }
    }
}
