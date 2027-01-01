namespace Arctolite.UI.Apps.Maps;

/// <summary>A saved place's own sheet (notes, photos, lists), lists of places, and GeoJSON in and out.</summary>
public sealed partial class MapsWindow
{
    static string PhotoDir(string id) => Path.Combine(AppHost.DataDir(MapsApp.Info), "Photos", Path.GetFileName(id));

    internal async Task ShowPlace(SavedPlace p)
    {
        if (Sheets.IsOpen) return; EndSearch(); Action? then = null; var notes = new TextBox { Text = p.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, MaxHeight = 200, FontSize = 14.5, Padding = new Thickness(11, 9), PlaceholderText = "Opening times, who recommended it…", Foreground = Skin.Text }; AutomationProperties.SetName(notes, "Notes");
        await Sheets.Show<bool?>(done =>
        {
            void After(Action a) { then = a; done(true); } var s = new StackPanel(); var acts = new WrapPanel(); void Act(string icon, string text, Action a) { var b = Button(icon, text, () => After(a)); b.Margin = new Thickness(0, 0, 8, 8); acts.Children.Add(b); }
            Act("sf:map", "Show on map", () => GoSaved(p)); Act("sf:arrow.triangle.turn.up.right.diamond", "Directions", () => _ = Directions(p.RouteText)); Act("sf:mappin.and.ellipse", "Nearby", () => { if (p.HasPoint) _ = ShowNearby(p.Latitude, p.Longitude); else Toast("This place has no position yet: open it on the map first"); }); Act("sf:link", "Copy link", () => Copy(p.HasPoint ? PlaceLinks.GoogleMaps(p.Latitude!.Value, p.Longitude!.Value) : MapsUrls.Search(p.Query), "Google Maps link copied")); s.Children.Add(acts); s.Children.Add(Caption("Notes")); s.Children.Add(notes); s.Children.Add(Caption("Photos")); var photos = new WrapPanel(); s.Children.Add(photos);
            void Photos()
            {
                photos.Children.Clear(); foreach (var f in p.Photos.ToList())
                {
                    var path = Path.Combine(PhotoDir(p.Id), Path.GetFileName(f)); var img = new Image { Stretch = Stretch.UniformToFill }; var t = new GlassButton(null) { Child = new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = img }, Width = 116, Height = 88, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 8, 8) }; AutomationProperties.SetName(t, "Photo"); _ = Thumb(img, path);
                    t.Click += async () => { switch (await Sheets.Pick("Photo", [(Glyph.Open, "Open"), (Glyph.Delete, "Move to the Trash")])) { case 0: Mac.OpenFile(path); break; case 1: p.Photos.Remove(f); MapsApp.Save(); if (!await Task.Run(() => Mac.Trash(path)) && !Mac.Quiet && File.Exists(path)) Toast("The photo left the place, but it couldn't be moved to the Trash."); Photos(); break; } }; photos.Children.Add(t);
                }
                var add = Button(Glyph.Add, "Add photos", async () => { if (await AddPhotos(p)) Photos(); }); add.Height = 88; add.Margin = new Thickness(0, 0, 8, 8); photos.Children.Add(add);
            }
            Photos(); s.Children.Add(Caption("Lists")); var lists = new WrapPanel(); s.Children.Add(lists);
            void Lists()
            {
                lists.Children.Clear(); foreach (var l in Lib.Lists.ToList()) { bool on = p.ListIds.Contains(l.Id); var b = Button(on ? Glyph.Check : null, Short(l.Name), () => { Lib.SetInList(p, l.Id, !on); MapsApp.Save(); Lists(); }); b.SetAccent(on); b.Margin = new Thickness(0, 0, 8, 8); lists.Children.Add(b); }
                var add = Button(Glyph.Add, "New list", async () => { if (await Sheets.Prompt("New list", "Name", "", "Create") is not { } n || string.IsNullOrWhiteSpace(n)) return; Lib.SetInList(p, Lib.CreateList(Plain(n)).Id, true); MapsApp.Save(); Lists(); }); add.Margin = new Thickness(0, 0, 8, 8); lists.Children.Add(add);
            }
            Lists(); return Frame(p.Name, p.Detail.Length > 0 ? p.Detail : null, s, Button(Glyph.More, "More", async () => { switch (await Sheets.Pick(p.Name, [(Glyph.Rename, "Rename"), (Glyph.Copy, "Copy OpenStreetMap link"), (Glyph.Upload, "Export as GeoJSON"), (Glyph.Delete, "Remove from Saved")])) { case 0: After(() => _ = Rename(p)); break; case 1: After(() => { if (p.HasPoint) Copy(PlaceLinks.OpenStreetMap(p.Latitude!.Value, p.Longitude!.Value), "OpenStreetMap link copied"); else Toast("This place has no position yet"); }); break; case 2: After(() => _ = Export([p], p.Name)); break; case 3: After(() => Forget(p)); break; } }), Button(null, "Done", () => done(true), true));
        }, 640);
        var text = (notes.Text ?? "").TrimEnd(); if (text != p.Notes) { p.Notes = text; MapsApp.Save(); } then?.Invoke();
    }
    static async Task Thumb(Image img, string path) { if (await Task.Run(() => { try { return Ui.Decode(path, 240); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }) is { } b) img.Source = b; }
    /// <summary>Copies pictures into the place's own folder; the originals stay where they are.</summary>
    async Task<bool> AddPhotos(SavedPlace p)
    {
        var files = await Pick.Files(this, "Add photos to " + p.Name, "Pictures", true, "jpg", "jpeg", "png", "heic", "webp", "bmp", "gif", "tif", "tiff"); if (files.Count == 0) return false; var dir = PhotoDir(p.Id); int bad = 0;
        var added = await Task.Run(() => { var l = new List<string>(); foreach (var f in files.Take(50)) try { Directory.CreateDirectory(dir); var n = Guid.NewGuid().ToString("N")[..12] + Path.GetExtension(f).ToLowerInvariant(); File.Copy(f, Path.Combine(dir, n)); l.Add(n); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { bad++; Log.Info("Photo: " + e.Message); } return l; });
        if (bad > 0) Toast(bad == 1 ? "One picture couldn't be copied" : $"{bad} pictures couldn't be copied"); if (added.Count == 0) return false; p.Photos.AddRange(added); MapsApp.Save(); return true;
    }

    // ───────── lists ─────────
    async Task ShowList(PlaceList list)
    {
        if (Sheets.IsOpen) return; Action? then = null; var places = Lib.PlacesIn(list.Id).ToList();
        await Sheets.Show<bool?>(done =>
        {
            void After(Action a) { then = a; done(true); } var s = new StackPanel(); if (places.Count == 0) s.Children.Add(Note("No places yet. Open a saved place and press this list's name to add it.")); if (places.Count > 200) s.Children.Add(Note("The first 200 are listed; all of them are on the map.")); foreach (var p in places.Take(200)) s.Children.Add(PlaceRow(Glyph.StarFill, p.Name, p.Notes.Length > 0 ? p.Notes.Split('\n')[0] : p.Detail, () => After(() => _ = ShowPlace(p))));
            var tools = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) }; void Tool(string icon, string text, Action a, bool on = true) { var b = Button(icon, text, () => After(a)); b.IsEnabled = on; b.Opacity = on ? 1 : 0.45; b.Margin = new Thickness(0, 0, 8, 8); tools.Children.Add(b); }
            Tool("sf:map", "Show all on map", () => ShowAll(places), places.Any(p => p.HasPoint)); Tool("sf:arrow.triangle.turn.up.right.diamond", "Route through all", () => _ = Directions(null, new() { Stops = [MapsArgument.MyLocation, .. places.Take(MostStops - 1).Select(p => { if (p.HasPoint) _known[p.Name] = (p.Latitude!.Value, p.Longitude!.Value); return p.HasPoint ? p.Name : p.RouteText; })], Mode = D.Mode }), places.Count > 0); Tool("sf:square.and.arrow.up", "Share…", () => { var text = PlacesGeoJson.ShareText(places, list.Name); if (!ShareMenu.Text(this, text)) Copy(text, "The list is copied"); }, places.Count > 0); Tool(Glyph.Upload, "Export GPX", () => _ = SaveGpx(list.Name, places, []), places.Any(p => p.HasPoint)); Tool(Glyph.Upload, "Export GeoJSON", () => _ = Export(places, list.Name), places.Count > 0); Tool(Glyph.Copy, "Copy links", () => Copy(PlacesGeoJson.ShareText(places, list.Name), "Links copied: paste them in a message"), places.Count > 0); Tool(Glyph.Edit, list.Note.Length > 0 ? "Change the note" : "Add a note", async () => { if (await Sheets.Prompt(list.Name, "What this list is about", list.Note) is { } t) { list.Note = Plain(t, 500); MapsApp.Save(); } _ = ShowList(list); }); Tool(Glyph.Rename, "Rename", () => _ = RenameList(list)); Tool(Glyph.Delete, "Delete list", () => _ = DeleteList(list)); s.Children.Add(tools); return Frame(list.Name, Places(places.Count) + (list.Note.Length > 0 ? " · " + list.Note : ""), s, Button(null, "Done", () => done(null), true));
        }, 620);
        then?.Invoke();
    }
    async Task RenameList(PlaceList l) { if (await Sheets.Prompt("Rename list", "Name", l.Name) is { } n && !string.IsNullOrWhiteSpace(n)) { Lib.RenameList(l.Id, Plain(n)); Saved(); } }
    async Task DeleteList(PlaceList l) { if (!await Sheets.Confirm($"Delete “{l.Name}”?", "The places in it stay in Saved.", "Delete", danger: true)) return; Lib.DeleteList(l.Id); Saved(); }
    void ShowAll(IReadOnlyCollection<SavedPlace> places) { var l = places.Where(p => p.HasPoint).ToList(); if (l.Count == 0) { Toast("None of these places has a position"); return; } FitTo(l.Min(p => p.Longitude!.Value), l.Min(p => p.Latitude!.Value), l.Max(p => p.Longitude!.Value), l.Max(p => p.Latitude!.Value), 0.002); }

    // ───────── GeoJSON ─────────
    async Task Export(IReadOnlyCollection<SavedPlace> places, string name)
    {
        if (await Pick.Save(this, "Export places", FileName(name) + ".geojson", "geojson", "json") is not { } path) return;
        try { var json = System.Text.Encoding.UTF8.GetBytes(PlacesGeoJson.Export(places, name)); await Task.Run(() => Storage.Put(path, json)); Toast($"Exported {Places(places.Count)}", "Show in Finder", () => Mac.Reveal(path)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("Couldn't save: " + e.Message); }
    }
    async Task Import() { if (Sheets.IsOpen) return; EndSearch(); if ((await Pick.Files(this, "Import places or tracks", "GPX, KML and GeoJSON", false, "gpx", "kml", "kmz", "geojson", "json")).FirstOrDefault() is { } f) await ImportFile(f); }
    /// <summary>A file opened with the app: asks first, it may be anyone's.</summary>
    internal async Task OfferImport(string path) { if (!Sheets.IsOpen && await Sheets.Confirm("Import places?", $"The places in “{Plain(Path.GetFileName(path))}” go into a new list in Saved." + (IsLines(path) ? " Tracks in it are kept in Saved too." : ""), "Import")) await ImportFile(path); }
    internal async Task ImportFile(string path)
    {
        if (IsLines(path)) { await ImportLines(path); return; }
        try
        {
            if (new FileInfo(path).Length > 30_000_000) { Toast("That file is too big to import"); return; } var (name, places) = await Task.Run(() => PlacesGeoJson.Import(File.ReadAllText(path))); if (places.Count == 0) { Toast("There are no places with a position or an address in that file"); return; }
            places = places.Select(p => p with { Name = Plain(p.Name), Address = Plain(p.Address, 500) }).ToList(); var (list, added) = PlacesGeoJson.ImportInto(Lib, name is null ? null : Plain(name, 100), places, Plain(Path.GetFileNameWithoutExtension(path), 100)); Saved(); Toast($"Imported {Places(places.Count)} into “{list.Name}”" + (added < places.Count ? $" ({places.Count - added} already saved)" : ""), "Open", () => _ = ShowList(list));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException or InvalidOperationException or FormatException) { Toast("That file couldn't be read as places"); Log.Info("Import: " + e.Message); }
    }
}
