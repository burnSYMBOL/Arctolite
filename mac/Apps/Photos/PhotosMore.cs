using System.Globalization;
using Arctolite.Core.Apps.Photos;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Music;
using Avalonia.Platform.Storage;
using SkiaSharp;

namespace Arctolite.UI.Photos;

// What the library can do beyond showing: your own albums, tags, hiding, many edits at once, export, print, import, duplicates.
public sealed partial class PhotosWindow
{
    List<PhotoItem> _hiddenItems = []; CancellationTokenSource? _learn; string? _looking; EditRecipe? _copiedEdit; internal bool Learning => _learn is not null; internal IReadOnlyList<PhotoItem> HiddenItems => _hiddenItems;
    static readonly string[] Filters = ["Everything", "Photos", "Videos", "Live Photos", "Edited", "Not in an album", "With stars", "★★★ and more", "★★★★★"], Sorts = ["By date, newest at the bottom", "By date, newest at the top", "By name", "By size, biggest at the bottom", "By stars, most at the bottom"];

    /// <summary>What was put away stays out of everything but its own album.</summary>
    void TakeAll(List<PhotoItem> items) { var hidden = PhotoShelf.Now.Hidden; if (hidden.Count == 0) { _all = items; _hiddenItems = []; return; } _hiddenItems = items.Where(i => hidden.Contains(i.Path)).ToList(); _all = _hiddenItems.Count == 0 ? items : items.Where(i => !hidden.Contains(i.Path)).ToList(); }

    // ───────── what is known about the pictures ─────────

    /// <summary>Reads when and where new pictures were taken and, if wanted, looks at them; both beside the UI, at rest when nothing is new.</summary>
    void Learn()
    {
        _learn?.Cancel(); var cts = _learn = new CancellationTokenSource(); var items = _all.Concat(_hiddenItems).ToList(); bool look = S.LookInside; long told = 0;
        new Thread(() =>
        {
            void Told(int n, int of) => Dispatcher.UIThread.Post(() => { if (_learn != cts) return; _looking = n >= of ? null : $"Looking at your pictures: {n:N0} of {of:N0}"; Month(); });
            void Dated() { if (!cts.IsCancellationRequested) Dispatcher.UIThread.Post(() => { if (_learn == cts) Redate(); }); }
            try { if (PhotoIndex.Learn(items, cts.Token, (_, _) => { if (Environment.TickCount64 - told > 1500) { told = Environment.TickCount64; Dated(); } })) Dated(); if (look && !cts.IsCancellationRequested) PhotoIndex.LookAtAll(items, cts.Token, Told); }
            catch (Exception e) { Log.Warn("Photo index: " + e.GetType().Name); }
            Dispatcher.UIThread.Post(() => { if (_learn != cts) return; _learn = null; if (_looking is not null) { _looking = null; Month(); } if (look && _albumsView.IsVisible) ShowAlbums(); });
        }) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "Photo index" }.Start();
    }
    /// <summary>The dates are known (or changed): the same photos in their right order, without moving the view.</summary>
    void Redate()
    {
        var now = PhotoIndex.Dated(_all.ToList(), PhotoShelf.Now.Dates); _hiddenItems = PhotoIndex.Dated(_hiddenItems.ToList(), PhotoShelf.Now.Dates); if (Same(_all, now)) return; _all = now; if (_albumsView.IsVisible) { ShowAlbums(); return; } Show(false); if (_viewer.IsOpen && !_openedAlone && !_viewer.SlideshowOn) _viewer.SetItems(_album is null ? _all : AlbumItems(_album));
    }
    void OfferLooking()
    {
        if (S.LookInside || S.LookAsked || _all.Count == 0) return; S.LookAsked = true; PhotosApp.Save(); Toasts.Show("Also find photos by what's in them, like “dog” or “beach”? Your Mac looks at them by itself, nothing is sent anywhere.", "Turn on", () => { S.LookInside = true; PhotosApp.Save(); Learn(); });
    }

    /// <summary>Turns Apple Photos' library on: macOS asks once, and without its yes there are no albums and dates but the originals may still show.</summary>
    void ShowApple()
    {
        void On() { S.ApplePhotos = true; PhotosApp.Save(); Toast("Your Photos library is shown too. Nothing in it is ever changed."); Reload(false); }
        if (AppleLists.NotAsked) Ph.AskApple(_ => On()); else On();
    }

    // ───────── order and filter ─────────

    internal sealed record Shelf_(Dictionary<string, List<string>> Tags, Dictionary<string, string> Captions, HashSet<string> InAlbums, Dictionary<string, int> Stars);
    static Shelf_ Snap() { var s = PhotoShelf.Now; return new(s.Tags.ToDictionary(), s.Captions.ToDictionary(), s.Albums.SelectMany(a => a.Photos).ToHashSet(StringComparer.Ordinal), s.Ratings.ToDictionary()); }
    static List<PhotoItem> Filtered(IReadOnlyList<PhotoItem> from, int filter, Shelf_ s) => filter switch { 1 => from.Where(i => !i.IsVideo).ToList(), 2 => from.Where(i => i.IsVideo).ToList(), 3 => from.Where(i => i.Motion is not null || !i.IsVideo && MotionPhoto.CanHaveMotion(i.Path) && MotionPhoto.Known(i.Path, out var live) && live).ToList(), 4 => from.Where(i => !i.IsVideo && PhotoEditIo.HasRecipe(i.Path)).ToList(), 5 => from.Where(i => !s.InAlbums.Contains(i.Path)).ToList(), > 5 => from.Where(i => s.Stars.GetValueOrDefault(i.Path) >= (filter == 6 ? 1 : filter == 7 ? 3 : 5)).ToList(), _ => from as List<PhotoItem> ?? [.. from] };
    static List<PhotoItem> Sorted(List<PhotoItem> l, int sort, Shelf_ s) => sort switch { 1 => l.AsEnumerable().Reverse().ToList(), 2 => l.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), 3 => l.OrderBy(i => i.Bytes).ToList(), 4 => l.OrderBy(i => s.Stars.GetValueOrDefault(i.Path)).ToList(), _ => l };

    List<MenuItemSpec> ToolsMenu()
    {
        var m = new List<MenuItemSpec> { new("sf:square.and.arrow.down.on.square", "Import photos…", () => _ = Import()), new("sf:rectangle.stack.badge.plus", "New album…", () => _ = NewAlbum([]), Hint: "⌘N"), new("sf:square.on.square", "Find duplicates…", () => _ = Duplicates()), new("\uE768", "Slideshow", SlideshowHere), new("-", "-", null) };
        if (_album is { } a && PhotoShelf.Album(a) is not null) { m.AddRange(AlbumMenu(a)); m.Add(new("-", "-", null)); }
        m.Add(new("\uE8CB", "Order: " + Sorts[S.Sort] + "…", () => ShowMenu(Sorts.Select((t, i) => new MenuItemSpec(i == S.Sort ? Glyph.Check : "", t, () => Sort(i))).ToList(), _tools)));
        m.Add(new("sf:line.3.horizontal.decrease.circle", "Show: " + Filters[S.Filter] + "…", () => ShowMenu(Filters.Select((t, i) => new MenuItemSpec(i == S.Filter ? Glyph.Check : "", t, () => Filter(i))).ToList(), _tools)));
        m.Add(new("\uE787", "Go to a month…", () => _ = GoToMonth(), _all.Count > 0)); return m;
    }
    async Task GoToMonth()
    {
        if (!_grid.IsVisible) ShowLibrary(); var years = _grid.Items.Select(i => i.Date.Year).Distinct().OrderDescending().ToList(); if (years.Count == 0) return; int y = years.Count == 1 ? 0 : await Sheets.Pick("Which year?", years.Select(x => ("\uE787", x.ToString(CultureInfo.InvariantCulture))).ToList()); if (y < 0) return;
        var months = _grid.Items.Where(i => i.Date.Year == years[y]).GroupBy(i => i.Date.Month).OrderBy(g => g.Key).ToList(); int m = months.Count == 1 ? 0 : await Sheets.Pick($"Which month of {years[y]}?", months.Select(g => ("\uE787", $"{CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(g.Key)}  ·  {g.Count():N0}")).ToList()); if (m < 0) return;
        int at = 0; for (; at < _grid.Items.Count; at++) if (_grid.Items[at].Date.Year == years[y] && _grid.Items[at].Date.Month == months[m].Key) break; _grid.ScrollToRow(at); Month();
    }
    void SlideshowHere() { var items = _albumsView.IsVisible ? _all : _grid.Items; if (_sel is { Count: > 1 }) items = Chosen(); if (items.Count < 2) { Toast("A slideshow needs more than one photo."); return; } if (_sel is not null) EndPick(); _openedAlone = true; _viewer.Open(items.ToList(), 0); _viewer.StartSlideshow(); }
    void SlideRows(StackPanel s)
    {
        s.Children.Add(SwitchRow("Photos melt into each other", "Slideshow: a soft change instead of a jump.", S.SlideFade, v => { S.SlideFade = _viewer.SlideFade = v; PhotosApp.Save(); })); s.Children.Add(SwitchRow("Slideshow in any order", "", S.SlideShuffle, v => { S.SlideShuffle = _viewer.SlideShuffle = v; PhotosApp.Save(); }));
        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) }; GlassButton pick = null!, none = null!; void Label() { pick.Text = S.SlideMusic is { } f ? "Music: " + Path.GetFileNameWithoutExtension(f) : "Slideshow music…"; none.IsVisible = S.SlideMusic is not null; }
        pick = new GlassButton("\uE8D6", "", glyphSize: 13) { Margin = new Thickness(0, 0, 8, 0) }; pick.Click += async () => { var f = await Services.Pick.Files(this, "Choose music for slideshows", "Sound files", false, "mp3", "m4a", "aac", "wav", "aiff", "aif", "flac", "caf"); if (f.Count > 0) { S.SlideMusic = _viewer.SlideMusic = f[0]; PhotosApp.Save(); Label(); } }; none = new GlassButton(null, "No music"); none.Click += () => { S.SlideMusic = _viewer.SlideMusic = null; PhotosApp.Save(); Label(); }; row.Children.Add(pick); row.Children.Add(none); Label(); s.Children.Add(row);
    }

    // ───────── albums, tags, hiding, dates ─────────

    List<PhotoItem> MoreAlbum(string key)
    {
        if (key[0] == '+') { if (PhotoShelf.Album(key) is not { } a) return []; var by = _all.GroupBy(i => i.Path).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal); return a.Photos.Select(p => by.GetValueOrDefault(p)).OfType<PhotoItem>().OrderBy(i => i.Date).ToList(); }
        if (key[0] == '@') { var ids = AppleLists.Now?.Albums.FirstOrDefault(a => a.Name == key[1..]).Ids; return ids is null ? [] : _all.Where(i => i.ReadOnly && AppleLists.IdOf(i.Path) is { } id && ids.Contains(id)).ToList(); }
        if (key.StartsWith(YearKey)) { int y = int.Parse(key[YearKey.Length..], CultureInfo.InvariantCulture); var l = _all.Where(i => i.Date.Year == y && !i.IsVideo && !IsScreenshot(i)).ToList(); var best = l.Where(i => IsFavorite(i.Path)).Take(60).ToHashSet(); foreach (var day in l.GroupBy(i => i.Date.Date).OrderByDescending(g => g.Count())) { if (best.Count >= 60) break; best.Add(day.ElementAt(day.Count() / 2)); } return l.Where(best.Contains).ToList(); }
        var today = Today; return key switch { OnThisDay => _all.Where(i => i.Date.Month == today.Month && i.Date.Day == today.Day && i.Date.Year < today.Year).ToList(), People => _all.Where(i => PhotoIndex.Get(i) is { Faces: > 0 }).ToList(), Places => _all.Where(i => PhotoIndex.Get(i) is { HasPlace: true }).ToList(), HiddenKey => _hiddenItems, _ => [] };
    }
    /// <summary>Today; the checks have their own.</summary>
    internal static DateTime? TodayStandIn; static DateTime Today => TodayStandIn ?? DateTime.Today;

    Control AlbumsHeader()
    {
        var s = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) }; var add = new GlassButton("sf:rectangle.stack.badge.plus", "New album", glyphSize: 13) { Margin = new Thickness(0, 0, 8, 8) }; add.Click += () => _ = NewAlbum([]); s.Children.Add(add);
        void Chip(string glyph, string text, string query) { var b = new GlassButton(glyph, text, glyphSize: 12) { Margin = new Thickness(0, 0, 8, 8) }; b.ToolTip = "Show photos with “" + query + "”"; b.Click += () => { ShowLibrary(); _search.IsVisible = true; _search.Text = query; _typed.Cancel(); Search(query); }; s.Children.Add(b); }
        foreach (var (t, n) in PhotoShelf.AllTags().Take(14)) Chip("sf:tag", $"{t}  {n}", "#" + t.Replace(' ', '-')); if (S.LookInside) foreach (var (l, n) in PhotoIndex.Labels(10)) Chip("sf:eye", $"{l}  {n}", l); return s;
    }
    List<MenuItemSpec> AlbumMenu(string key)
    {
        if (PhotoShelf.Album(key) is not { } a) return []; return [new(Glyph.Rename, "Rename this album…", async () => { if (await Sheets.Prompt("Rename the album", "Name", a.Name, "Rename") is { } n && n.Trim().Length > 0) { a.Name = n.Trim(); PhotoShelf.Save(); if (_albumsView.IsVisible) ShowAlbums(); else TitleText.Text = a.Name; } }),
            new(Glyph.Delete, "Delete this album…", async () => { if (!await Sheets.Confirm($"Delete the album “{a.Name}”?", "Its photos stay in your library and where they are.", "Delete album", danger: true)) return; PhotoShelf.Now.Albums.Remove(a); PhotoShelf.Save(); ShowAlbums(); Toasts.Show("Album deleted", "Undo", () => { PhotoShelf.Now.Albums.Add(a); PhotoShelf.Save(); ShowAlbums(); }); }, Danger: true)];
    }
    async Task<PhotoAlbum?> NewAlbum(IReadOnlyList<PhotoItem> with)
    {
        if (await Sheets.Prompt("New album", "Name", "", "Create") is not { } n || (n = n.Trim()).Length == 0) return null; var a = new PhotoAlbum { Name = n }; PhotoShelf.Now.Albums.Add(a); if (with.Count > 0) PhotoShelf.Add(a, with); else PhotoShelf.Save(); if (with.Count == 0) { ShowAlbums(); Toast($"“{n}” is ready. Select photos in the library and add them."); } return a;
    }
    async Task AddToAlbum(IReadOnlyList<PhotoItem> items)
    {
        if (items.Count == 0) return; var albums = PhotoShelf.Now.Albums; PhotoAlbum? a; int added; if (albums.Count == 0) { a = await NewAlbum(items); added = items.Count; } else { int n = await Sheets.Pick(items.Count == 1 ? "Add the photo to…" : $"Add {items.Count:N0} photos to…", [("\uE710", "New album…"), .. albums.Select(x => ("sf:rectangle.stack", x.Name))]); if (n < 0) return; if (n == 0) { a = await NewAlbum(items); added = items.Count; } else { a = albums[n - 1]; added = PhotoShelf.Add(a, items); } }
        if (a is null) return; if (_sel is not null) EndPick(); Toasts.Show(added == 0 ? $"Already in “{a.Name}”" : added == 1 ? $"Added to “{a.Name}”" : $"{added:N0} added to “{a.Name}”", "Show", () => { if (_viewer.IsOpen) _viewer.Close(); OpenAlbum("+" + a.Id); });
    }
    void FromAlbum(PhotoAlbum a, IReadOnlyList<PhotoItem> items) { var had = a.Photos.ToList(); a.Photos.RemoveAll(items.Select(i => i.Path).ToHashSet().Contains); PhotoShelf.Save(); if (_sel is not null) EndPick(); if (_viewer.IsOpen) _viewer.Close(); Show(false); Toasts.Show("Removed from the album", "Undo", () => { a.Photos = had; PhotoShelf.Save(); Show(false); }); }

    async Task Words(IReadOnlyList<PhotoItem> items)
    {
        if (items.Count == 0 || Sheets.IsOpen) return; bool one = items.Count == 1; var first = items[0].Path; var shelf = PhotoShelf.Now; bool ok = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(one ? "Caption and tags" : $"Tags for {items.Count:N0} photos", one ? "Kept in Arctolite Photos; the file isn't changed. Search finds them." : "These tags are added to each of them.")); GlassTextBox? cap = null; if (one) { cap = new GlassTextBox("Caption", shelf.Captions.GetValueOrDefault(first) ?? "", 15) { Margin = new Thickness(0, 0, 0, 10) }; s.Children.Add(cap); }
            var tags = new GlassTextBox("Tags, with commas between them", one ? string.Join(", ", PhotoShelf.TagsOf(first)) : "", 15); s.Children.Add(tags); var had = PhotoShelf.AllTags().Take(16).ToList(); if (had.Count > 0) { var w = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }; foreach (var (t, _) in had) { var b = new GlassButton("sf:tag", t, glyphSize: 12) { Margin = new Thickness(0, 0, 8, 8) }; b.Click += () => { var now = tags.Text.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList(); if (!now.Remove(t)) now.Add(t); tags.Text = string.Join(", ", now); }; w.Children.Add(b); } s.Children.Add(w); }
            void Save() { if (cap is not null) { var c = cap.Text.Trim(); if (c.Length == 0) shelf.Captions.Remove(first); else shelf.Captions[first] = c; } var l = tags.Text.Split(','); foreach (var i in items) PhotoShelf.SetTags(i.Path, one ? l : PhotoShelf.TagsOf(i.Path).Concat(l)); PhotoShelf.Save(); done(true); }
            foreach (var b in new[] { cap, tags }) if (b is not null) b.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Save(); } }; var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var go = new GlassButton(null, "Save", accent: true); go.Click += Save; s.Children.Add(SheetHost.Buttons(no, go)); (cap ?? tags).Loaded += (_, _) => (cap ?? tags).Box.Focus(); return s;
        }, 480) == true; if (!ok) return; _viewer.RefreshInfo(); if (_sel is not null) EndPick(); Toast("Saved"); if (_query != "") Show(false);
    }
    void Hide(IReadOnlyList<PhotoItem> items, bool on)
    {
        foreach (var i in items) if (on) PhotoShelf.Now.Hidden.Add(i.Path); else PhotoShelf.Now.Hidden.Remove(i.Path); PhotoShelf.Save(); if (_sel is not null) EndPick(); if (_viewer.IsOpen) _viewer.Close(); void Again() { TakeAll(PhotoIndex.Dated(_all.Concat(_hiddenItems).ToList(), PhotoShelf.Now.Dates)); if (_albumsView.IsVisible) ShowAlbums(); else Show(false); } Again();
        Toasts.Show(on ? "Hidden: only in Albums › Hidden now. The file stays where it is." : "Back in the library", "Undo", () => { foreach (var i in items) if (on) PhotoShelf.Now.Hidden.Remove(i.Path); else PhotoShelf.Now.Hidden.Add(i.Path); PhotoShelf.Save(); Again(); });
    }
    async Task ChangeDate(IReadOnlyList<PhotoItem> items)
    {
        if (items.Count == 0) return; var first = items.MinBy(i => i.Date)!; var c = CultureInfo.CurrentCulture; bool set = items.Any(i => PhotoShelf.Now.Dates.ContainsKey(i.Path)); var text = await Sheets.Prompt(items.Count == 1 ? "When was it taken?" : "When was the first of them taken?", set ? "Date and time (empty: as in the file)" : "Date and time", first.Date.ToString("g", c), "Change"); if (text is null) return;
        if (text.Trim().Length == 0) foreach (var i in items) PhotoShelf.Now.Dates.Remove(i.Path); else { if (!DateTime.TryParse(text, c, DateTimeStyles.None, out var d) || d.Year < 1826) { Toast("That isn't a date. Write it like " + first.Date.ToString("g", c) + "."); return; } var by = d - first.Date; if (by.Duration() < TimeSpan.FromMinutes(1)) return; foreach (var i in items) PhotoShelf.Now.Dates[i.Path] = (i.Date + by).Ticks; }
        PhotoShelf.Save(); if (_sel is not null) EndPick(); if (text.Trim().Length == 0) Reload(); else Redate(); Toast("Date changed here. The file itself isn't touched.");
    }

    // ───────── many at once ─────────

    List<MenuItemSpec> ManyMenu(IReadOnlyList<PhotoItem> all)
    {
        var pics = all.Where(i => !i.IsVideo && !i.InCloud).ToList(); bool any = pics.Count > 0; var m = new List<MenuItemSpec> { new("sf:wand.and.stars", "Better light (Auto)", () => _ = EditMany(pics, "Auto", (i, r) => Imaging.Load(i.Path, 1200) is { } p ? PhotoLook.Auto(p.Data, r) : r), any), new("sf:camera.filters", "Filter…", () => _ = FilterMany(pics), any), new("\uE77F", "Paste edits", () => _ = PasteEdit(pics), any && _copiedEdit is not null, Hint: "⇧⌘V"), new("sf:rotate.right", "Rotate right", () => _ = EditMany(pics, "Turned", (_, r) => r.RotateOnScreen(1)), any), new("\uE777", "Remove edits", () => _ = EditMany(pics, "Edits removed", (_, _) => EditRecipe.None), any), new("-", "-", null) };
        m.Add(new("sf:square.and.arrow.up.on.square", "Export…", () => _ = Export(all), any, Hint: "⇧⌘E")); m.Add(new("\uE749", "Print…", () => _ = PrintSheet(pics), any, Hint: "⌘P")); m.Add(new("\uE768", "Slideshow", SlideshowHere, all.Count > 1)); m.Add(new("sf:tag", "Add tags…", () => _ = Words(all), all.Count > 0)); m.Add(new("sf:star", "Stars…", () => StarsMenu(all, null), all.Count > 0)); m.Add(new("\uE787", "Change the date…", () => _ = ChangeDate(all), all.Count > 0)); bool put = all.Any(i => PhotoShelf.Now.Hidden.Contains(i.Path)); m.Add(new(put ? "sf:eye" : "sf:eye.slash", put ? "Show in the library again" : "Hide", () => Hide(all, !put), all.Count > 0));
        if (_album is { } key && PhotoShelf.Album(key) is { } mine) m.Add(new("sf:rectangle.stack.badge.minus", "Remove from this album", () => FromAlbum(mine, all), all.Count > 0)); return m;
    }
    IEnumerable<MenuItemSpec> EditMenu(PhotoItem i) { yield return new("\uE8C8", "Copy edits", () => CopyEdit(i), PhotoEditIo.HasRecipe(i.Path), Hint: "⇧⌘C"); yield return new("\uE77F", "Paste edits", () => _ = PasteEdit([i]), _copiedEdit is not null, Hint: "⇧⌘V"); }
    void CopyEdit(PhotoItem i) { if (i.IsVideo || PhotoEditIo.LoadRecipe(i.Path)?.Style is not { IsIdentity: false } r) { Toast("This photo has no light, colour or filter to copy."); return; } _copiedEdit = r; Toast("Edits copied. Paste them on other photos (⇧⌘V)."); }
    Task PasteEdit(IReadOnlyList<PhotoItem> items) { if (_copiedEdit is not { } c) { Toast("Copy the edits of a photo first (⇧⌘C)."); return Task.CompletedTask; } return EditMany(items.Where(i => !i.IsVideo && !i.InCloud).ToList(), "Edits pasted", (_, r) => r.WithStyle(c)); }
    async Task FilterMany(IReadOnlyList<PhotoItem> items) { int n = await Sheets.Pick("Which filter?", [("", "None"), .. PhotoLook.Filters.Select(f => ("sf:camera.filters", f.Name))]); if (n >= 0) await EditMany(items, n == 0 ? "Filter removed" : PhotoLook.Filters[n - 1].Name, (_, r) => r with { Filter = n == 0 ? null : PhotoLook.Filters[n - 1].Key, FilterLess = 0 }); }

    /// <summary>The same edit for many photos, kept beside each of them like any edit; Undo brings back what each had.</summary>
    async Task EditMany(IReadOnlyList<PhotoItem> items, string what, Func<PhotoItem, EditRecipe, EditRecipe> change)
    {
        if (items.Count == 0) return; var had = new Dictionary<string, EditRecipe?>(); int failed = 0; if (items.Count > 8) Toast($"Working on {items.Count:N0} photos…");
        await Task.Run(() => { foreach (var i in items) try { var was = PhotoEditIo.LoadRecipe(i.Path); var now = change(i, was ?? EditRecipe.None).Sanitized(); if (now == (was ?? EditRecipe.None)) continue; had[i.Path] = was; if (now.IsIdentity) PhotoEditIo.DeleteRecipe(i.Path); else PhotoEditIo.SaveRecipe(i.Path, now); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed++; } });
        foreach (var p in had.Keys) _grid.Refresh(p); if (_viewer.IsOpen) _viewer.Look(); if (_sel is not null) EndPick(); if (failed > 0) { Toast($"{failed:N0} couldn't be changed: macOS doesn't allow it there."); return; } if (had.Count == 0) { Toast("Nothing to change."); return; }
        Toasts.Show(had.Count == 1 ? what : $"{what}: {had.Count:N0} photos", "Undo", async () => { await Task.Run(() => { foreach (var (p, r) in had) try { if (r is null) PhotoEditIo.DeleteRecipe(p); else PhotoEditIo.SaveRecipe(p, r); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Undo edits: " + e.GetType().Name); } }); foreach (var p in had.Keys) _grid.Refresh(p); if (_viewer.IsOpen) _viewer.Look(); });
    }

    async void DragOut(int index, PointerPressedEventArgs from)
    {
        if (index >= _grid.Items.Count) return; var item = _grid.Items[index]; IReadOnlyList<PhotoItem> items = _sel?.Contains(item.Path) == true ? Chosen() : [item]; var files = await Task.Run(() => PhotoEditIo.Finished(items, out _)); if (files.Count == 0) return;
        try { var data = new DataTransfer(); foreach (var f in files) if (await StorageProvider.TryGetFileFromPathAsync(new Uri("file://" + Uri.EscapeDataString(f).Replace("%2F", "/"))) is { } file) { var d = new DataTransferItem(); d.SetFile(file); data.Add(d); } await DragDrop.DoDragDropAsync(from, data, DragDropEffects.Copy); } catch (Exception e) when (e is InvalidOperationException or IOException or NotSupportedException) { Log.Note("Drag: " + e.GetType().Name); }
    }

    // ───────── work that takes a while: a sheet with a bar and Cancel ─────────

    async Task<T?> Busy<T>(string title, Func<CancellationToken, Action<int, int>, T> work) where T : class
    {
        var cts = new CancellationTokenSource(); T? result = null; Exception? bad = null; await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(title)); var text = Ui.Text("Starting…", 13.5, Skin.SubText); var bar = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Skin.Text, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; var track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Skin.GlassFill, Child = bar, Margin = new Thickness(0, 10, 0, 0) }; s.Children.Add(text); s.Children.Add(track); var no = new GlassButton(null, "Cancel"); no.Click += () => { cts.Cancel(); no.IsEnabled = false; no.Text = "Stopping…"; }; s.Children.Add(SheetHost.Buttons(no)); long last = 0;
            void Told(int n, int of) { long now = Environment.TickCount64; if (now - last < 60 && n < of) return; last = now; Dispatcher.UIThread.Post(() => { text.Text = $"{n:N0} of {of:N0}"; bar.Width = track.Bounds.Width * n / Math.Max(1, of); }); }
            Task.Run(() => work(cts.Token, Told)).ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) result = t.Result; else bad = t.Exception?.GetBaseException(); done(true); }, TaskScheduler.FromCurrentSynchronizationContext()); return s;
        }, 420, dismissable: false); if (bad is not null and not OperationCanceledException) { Log.Warn(title + ": " + bad.GetType().Name); Toast(bad is UnauthorizedAccessException ? "macOS doesn't allow that folder." : bad is IOException ? "It stopped: " + bad.Message : "Something went wrong."); } return result;
    }

    // ───────── export ─────────

    static readonly (string Name, string Ext)[] Kinds = [("JPEG", ".jpg"), ("PNG", ".png"), ("HEIC", ".heic"), ("TIFF", ".tif"), ("As they are", "")]; static readonly int[] Sizes = [0, 4096, 2560, 1600, 1080];
    async Task Export(IReadOnlyList<PhotoItem> items)
    {
        items = items.Where(i => !i.InCloud).ToList(); if (items.Count == 0) { Toast("Photos that are only in iCloud have to be downloaded first."); return; } if (await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(items.Count == 1 ? "Export the photo" : $"Export {items.Count:N0} photos", "New files with your edits in them. Videos are copied as they are.")); s.Children.Add(SettingsCaption("Kind of file")); var kind = new ChoiceChips(Kinds.Select(k => k.Name).ToList(), Math.Max(0, Array.FindIndex(Kinds, k => k.Ext == S.ExportKind))); s.Children.Add(kind); var rest = new StackPanel(); s.Children.Add(rest);
            rest.Children.Add(SettingsCaption("Longer side, at most")); var size = new ChoiceChips(["Full size", "4096", "2560", "1600", "1080"], Math.Max(0, Array.IndexOf(Sizes, S.ExportSize))); rest.Children.Add(size); size.SelectionChanged += n => S.ExportSize = Sizes[n]; var q = new StackPanel(); rest.Children.Add(q); var qt = SettingsCaption($"Quality: {S.ExportQuality:0}%"); q.Children.Add(qt); var qs = new GlassSlider(30, 100, S.ExportQuality, 1); AutomationProperties.SetName(qs, "Quality"); qs.ValueChanged += v => { S.ExportQuality = v; ((TextBlock)qt).Text = $"Quality: {v:0}%"; }; q.Children.Add(qs);
            rest.Children.Add(SwitchRow("Leave out where it was taken", "Takes the place out of the new files, for sharing with strangers.", S.ExportNoPlace, v => S.ExportNoPlace = v)); void Fit() { rest.IsVisible = S.ExportKind != ""; q.IsVisible = S.ExportKind is ".jpg" or ".heic"; } kind.SelectionChanged += n => { S.ExportKind = Kinds[n].Ext; Fit(); }; Fit();
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var go = new GlassButton(null, "Choose a folder…", accent: true); go.Click += () => done(true); s.Children.Add(SheetHost.Buttons(no, go)); return new ScrollViewer { Content = s };
        }, 500) != true) return; PhotosApp.Save(); if (await Services.Pick.Folder(this, "Export to…") is not { } dir) return; if (PhotoLibrary.IsInPackage(dir + "/")) { Toast("Photos can't be put into Apple Photos' library from here."); return; }
        string ext = S.ExportKind; int px = S.ExportSize; double quality = S.ExportQuality / 100; bool noPlace = S.ExportNoPlace; var r = await Busy("Exporting", (ct, told) => ExportAll(items, dir, ext, px, quality, noPlace, ct, told)); if (r is null) return; if (_sel is not null) EndPick();
        if (r.Made.Count > 0) Toasts.Show((r.Failed > 0 ? $"{r.Failed:N0} couldn't be exported, " : "") + (r.Made.Count == 1 ? "exported " + Path.GetFileName(r.Made[0]) : $"{r.Made.Count:N0} exported to {Path.GetFileName(dir)}") is var t ? char.ToUpper(t[0], CultureInfo.CurrentCulture) + t[1..] : "", "Show in Finder", () => Mac.Reveal(r.Made[0])); else Toast(r.Failed > 0 ? "Nothing could be exported there. Is the folder writable?" : "Export cancelled");
    }
    internal sealed record Exported(List<string> Made, int Failed);
    internal static Exported ExportAll(IReadOnlyList<PhotoItem> items, string dir, string ext, int px, double quality, bool noPlace, CancellationToken ct, Action<int, int>? told = null)
    {
        var made = new List<string>(); int failed = 0, n = 0; foreach (var i in items)
        {
            if (ct.IsCancellationRequested) break; string? part = null; try
            {
                string Dest(string e) => Path.Combine(dir, PhotoLibrary.UniqueName(dir, Path.GetFileNameWithoutExtension(i.Path) + e)); if (i.IsVideo || ext == "" && PhotoEditIo.LoadRecipe(i.Path) is not { IsIdentity: false }) { var to = Dest(Path.GetExtension(i.Path)); part = to; File.Copy(i.Path, to); made.Add(to); part = null; if (i.Motion is { } mov && ext == "") File.Copy(mov, Path.Combine(dir, PhotoLibrary.UniqueName(dir, Path.GetFileNameWithoutExtension(to) + Path.GetExtension(mov)))); continue; }
                var e = ext == "" ? ".jpg" : ext; var recipe = PhotoEditIo.LoadRecipe(i.Path); var p = Imaging.Load(i.Path, recipe is { IsIdentity: false } || px == 0 ? 0 : px, ownColours: true); if (p is null) { failed++; continue; } if (recipe is not null) p = PhotoEditIo.Apply(p, recipe, ct); if (px > 0 && Math.Max(p.W, p.H) > px) p = Imaging.Shrink(p, px);
                if (Imaging.Encode(p, e, i.Path, quality, noPlace) is not { } file) { failed++; continue; } part = Dest(e); using (var f = new FileStream(part, FileMode.CreateNew)) f.Write(file); try { File.SetLastWriteTime(part, i.Date); File.SetCreationTime(part, i.Date); } catch (IOException) { } made.Add(part); part = null;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OutOfMemoryException) { Log.Warn("Export: " + e.GetType().Name); failed++; if (part is not null) try { File.Delete(part); } catch (IOException) { } }
            finally { told?.Invoke(++n, items.Count); }
        } return new(made, failed);
    }

    // ───────── print ─────────

    /// <summary>The checks' own printer.</summary>
    internal static Action<byte[]>? PrintStandIn;
    async Task PrintSheet(IReadOnlyList<PhotoItem> items)
    {
        items = items.Where(i => !i.IsVideo && !i.InCloud).Take(500).ToList(); if (items.Count == 0) { Toast("Choose photos to print. Videos and photos only in iCloud can't be printed."); return; } int per = 1; bool fill = false, names = false; if (await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(items.Count == 1 ? "Print the photo" : $"Print {items.Count:N0} photos", "Paper, printer and copies are chosen in the next step.")); s.Children.Add(SettingsCaption("Photos on a page")); int[] pers = [1, 2, 4, 9, 20]; var chips = new ChoiceChips(["1", "2", "4", "9", "20 (contact sheet)"], 0); s.Children.Add(chips); var pages = Ui.Text("", 13, Skin.SubText); pages.Margin = new Thickness(0, 4, 0, 0); void Count() { int n = (items.Count + per - 1) / per; pages.Text = n == 1 ? "1 page" : $"{n:N0} pages"; } chips.SelectionChanged += n => { per = pers[n]; Count(); }; Count(); s.Children.Add(pages);
            s.Children.Add(SwitchRow("Fill the space", "Cuts off a little at the edges instead of leaving white.", false, v => fill = v)); s.Children.Add(SwitchRow("Names under the photos", "", false, v => names = v)); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var go = new GlassButton("\uE749", "Print…", accent: true, glyphSize: 13); go.Click += () => done(true); s.Children.Add(SheetHost.Buttons(no, go)); return new ScrollViewer { Content = s };
        }, 460) != true) return; var pdf = await Busy("Getting the pages ready", (ct, told) => Pages(items, per, fill, names, ct, told)); if (pdf is null || pdf.Length == 0) return; if (_sel is not null) EndPick(); if (PrintStandIn is { } p) { p(pdf); return; } if (!Pdf.Print(pdf, items.Count == 1 ? items[0].Name : "Photos", this)) Toast("The print window can't be shown right now.");
    }
    /// <summary>The photos on pages (A4, turned when that suits a single photo better).</summary>
    internal static byte[] Pages(IReadOnlyList<PhotoItem> items, int per, bool fill, bool names, CancellationToken ct, Action<int, int>? told = null)
    {
        using var m = new MemoryStream(); using (var doc = SKDocument.CreatePdf(m)) { const float A = 595, B = 842, M = 28, G = 12; int done = 0; using var font = new SKFont(SKTypeface.FromFamilyName("Helvetica"), 9); using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            foreach (var page in items.Chunk(per))
            {
                if (ct.IsCancellationRequested) return []; var pics = page.Select(i => { var p = Imaging.Load(i.Path, per == 1 ? 3000 : per <= 4 ? 1800 : 1000); return p is not null && PhotoEditIo.LoadRecipe(i.Path) is { IsIdentity: false } r ? PhotoEditIo.Apply(p, r, ct) : p; }).ToArray(); bool wide = per == 1 ? pics[0] is { } one && one.W > one.H : per == 2 && pics.All(p => p is null || p.H >= p.W); float W = wide ? B : A, H = wide ? A : B; var (cols, rows) = per switch { 1 => (1, 1), 2 => wide ? (2, 1) : (1, 2), 4 => (2, 2), 9 => (3, 3), _ => (4, 5) }; var c = doc.BeginPage(W, H); float cw = (W - 2 * M - (cols - 1) * G) / cols, ch = (H - 2 * M - (rows - 1) * G) / rows;
                for (int n = 0; n < page.Length; n++)
                {
                    float x = M + n % cols * (cw + G), y = M + n / cols * (ch + G), h = ch - (names ? 15 : 0); if (pics[n] is { } p) unsafe { fixed (byte* at = p.Data) { using var img = SKImage.FromPixelCopy(new SKImageInfo(p.W, p.H, SKColorType.Bgra8888, p.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul), (nint)at, p.W * 4); using var jpg = p.Opaque ? img.Encode(SKEncodedImageFormat.Jpeg, 92) : null; using var small = jpg is null ? null : SKImage.FromEncodedData(jpg); double k = fill ? Math.Max(cw / p.W, h / p.H) : Math.Min(cw / p.W, h / p.H); float w2 = (float)(p.W * k), h2 = (float)(p.H * k); c.Save(); c.ClipRect(new SKRect(x, y, x + cw, y + h)); c.DrawImage(small ?? img, new SKRect(x + (cw - w2) / 2, y + (h - h2) / 2, x + (cw + w2) / 2, y + (h + h2) / 2), new SKSamplingOptions(SKCubicResampler.Mitchell)); c.Restore(); } }
                    if (names) { var t = page[n].Name; while (t.Length > 4 && font.MeasureText(t) > cw) t = t[..^2] + "…"; c.DrawText(t, x + cw / 2, y + ch - 3, SKTextAlign.Center, font, ink); } told?.Invoke(++done, items.Count);
                } doc.EndPage();
            } doc.Close(); }
        return m.ToArray();
    }

    // ───────── import ─────────

    /// <summary>Cards and drives that hold pictures; the checks have their own.</summary>
    internal static Func<List<string>>? CardsStandIn;
    static List<string> Cards() { if (CardsStandIn is { } s) return s(); if (Mac.Quiet) return []; try { return Directory.GetDirectories("/Volumes").Where(v => new DirectoryInfo(v).LinkTarget is null && Directory.Exists(Path.Combine(v, "DCIM"))).ToList(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; } }
    async Task Import()
    {
        var cards = await Task.Run(Cards); int n = await Sheets.Pick("Import from…", [.. cards.Select(c => ("sf:sdcard", Path.GetFileName(c))), ("\uE8B7", "Choose a folder or card…"), ("sf:iphone", "An iPhone or iPad with its cable…")], "Copies the pictures and videos that aren't in your library yet. What is on the card stays there."); if (n < 0) return; if (n == cards.Count + 1) { Toast("Unlock the iPhone, choose “Pictures” as the place to import to: they show up here by themselves."); OpenIn("Image Capture", ""); return; }
        var from = n < cards.Count ? Path.Combine(cards[n], "DCIM") : await Services.Pick.Folder(this, "Import from…"); if (from is null) return; var have = _all.Concat(_hiddenItems).ToList(); var found = await Busy("Looking at what's there", (ct, told) => Fresh(from, have, ct, told)); if (found is null) return; if (found.New.Count == 0) { Toast(found.All == 0 ? "There are no pictures or videos in there." : $"All {found.All:N0} are in your library already."); return; }
        if (await Sheets.Show<bool?>(done => { var s = new StackPanel(); s.Children.Add(SheetHost.Header(found.New.Count == 1 ? "Import 1 new picture?" : $"Import {found.New.Count:N0} new pictures?", (found.All > found.New.Count ? (found.All - found.New.Count == 1 ? "1 is in your library already. " : $"{found.All - found.New.Count:N0} are in your library already. ") : "") + $"{PhotoLibrary.Size(found.New.Sum(i => i.Bytes))}, copied to “Imported” in your Pictures folder.")); s.Children.Add(SwitchRow("A folder for each month", "Such as “2025-07”, by the day each was taken.", S.ImportMonths, v => { S.ImportMonths = v; PhotosApp.Save(); })); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var go = new GlassButton(null, "Import", accent: true); go.Click += () => done(true); s.Children.Add(SheetHost.Buttons(no, go)); return s; }, 460) != true) return;
        var to = Path.Combine(PhotosApp.Pictures, "Imported"); bool months = S.ImportMonths; var r = await Busy("Importing", (ct, told) => CopyIn(found.New, to, months, ct, told)); if (r is null) return; Reload(); Toasts.Show(r.Failed > 0 ? $"{r.Made.Count:N0} imported, {r.Failed:N0} couldn't be copied" : r.Made.Count == 1 ? "1 imported" : $"{r.Made.Count:N0} imported", "Show", () => { if (r.Made.Count > 0) OpenAlbum(Path.GetDirectoryName(r.Made[^1])!); });
    }
    internal sealed record Newcomers(List<PhotoItem> New, int All);
    /// <summary>What of a card isn't in the library: the same size and the same content count as there.</summary>
    internal static Newcomers Fresh(string from, IReadOnlyList<PhotoItem> have, CancellationToken ct, Action<int, int>? told = null)
    {
        var all = PhotoLibrary.Scan([from], ct).Items; PhotoIndex.Learn(all, ct); PhotoIndex.Dated(all); var by = have.Where(i => !i.InCloud).ToLookup(i => i.Bytes); var fresh = new List<PhotoItem>(); int n = 0; foreach (var i in all) { if (ct.IsCancellationRequested) return new([], all.Count); if (!by[i.Bytes].Any(h => h.Path != i.Path && Alike.SameFile(h.Path, i.Path))) fresh.Add(i); told?.Invoke(++n, all.Count); } return new(fresh, all.Count);
    }
    internal static Exported CopyIn(IReadOnlyList<PhotoItem> items, string to, bool months, CancellationToken ct, Action<int, int>? told = null)
    {
        var made = new List<string>(); int failed = 0, n = 0; foreach (var i in items)
        {
            if (ct.IsCancellationRequested) break; try { var dir = months ? Path.Combine(to, i.Date.ToString("yyyy-MM", CultureInfo.InvariantCulture)) : to; Directory.CreateDirectory(dir); var name = PhotoLibrary.UniqueName(dir, i.Name); foreach (var (a, b) in new[] { (i.Path, name), (i.Motion ?? "", Path.GetFileNameWithoutExtension(name) + Path.GetExtension(i.Motion ?? "")) }) { if (a == "") continue; var dest = Path.Combine(dir, b); if (File.Exists(dest)) continue; var part = Path.Combine(dir, "." + b + ".part"); try { File.Copy(a, part, true); if (new FileInfo(part).Length != new FileInfo(a).Length) throw new IOException("short"); File.Move(part, dest); } finally { if (File.Exists(part)) File.Delete(part); } } made.Add(Path.Combine(dir, name)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Import: " + e.GetType().Name); failed++; } finally { told?.Invoke(++n, items.Count); }
        } return new(made, failed);
    }

    // ───────── duplicates ─────────

    async Task Duplicates()
    {
        var items = _all.ToList(); var groups = await Busy("Looking for duplicates", (ct, told) => { var g = Alike.Find(items, ct, told); return ct.IsCancellationRequested ? null! : g; }); if (groups is null) return; if (groups.Count == 0) { Toast("No duplicates found."); return; } var go_ = new HashSet<string>(groups.Where(g => g.Exact).SelectMany(g => g.Items.Skip(1)).Where(i => !i.ReadOnly).Select(i => i.Path)); var alive = true; var holds = new List<Thumbs.Small>(); const int Most = 150;
        var chosen = await Sheets.Show<List<PhotoItem>>(done =>
        {
            var g = new DockPanel(); var head = SheetHost.Header(groups.Count == 1 ? "1 group of duplicates" : $"{groups.Count:N0} groups of duplicates", "The best of each is first. Those with a red mark go to the Trash; click a picture to change that. Look-alikes aren't marked until you do." + (groups.Count > Most ? $" The first {Most} groups are shown." : "")); DockPanel.SetDock(head, Dock.Top); g.Children.Add(head); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var trash = new GlassButton(Glyph.Delete, "", danger: true, glyphSize: 13); void Label() { trash.Text = go_.Count == 1 ? "Move 1 to the Trash" : $"Move {go_.Count:N0} to the Trash"; trash.IsEnabled = go_.Count > 0; } Label(); trash.Click += () => done(groups.SelectMany(x => x.Items).Where(i => go_.Contains(i.Path)).ToList()); var buttons = SheetHost.Buttons(no, trash); DockPanel.SetDock(buttons, Dock.Bottom); g.Children.Add(buttons);
            var list = new StackPanel(); foreach (var x in groups.Take(Most))
            {
                var t = Ui.Text(x.Exact ? "The same file" : "Look alike", 13, Skin.SubText, FontWeight.SemiBold); t.Margin = new Thickness(0, 10, 0, 6); list.Children.Add(t); var row = new WrapPanel(); foreach (var i in x.Items.Take(24))
                {
                    var img = new Image { Stretch = Stretch.UniformToFill }; Thumbs.Get(i, 200, () => alive, s => { if (s is null) return; if (!alive) { Thumbs.Release(s); return; } holds.Add(s); img.Source = s.Picture; }); var mark = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(5), Background = new SolidColorBrush(Color.FromRgb(0xE0, 0x2D, 0x2D)), Child = Ui.Icon(Glyph.Delete, 12, Brushes.White) }; var pic = new Grid { Width = 120, Height = 96, ClipToBounds = true, Background = Skin.GlassFill }; pic.Children.Add(img); pic.Children.Add(mark);
                    var f = PhotoIndex.Get(i); var name = Ui.Text(i.Name, 11.5, Skin.Text); name.TextTrimming = TextTrimming.CharacterEllipsis; var facts = Ui.Text((f is { W: > 0 } ? $"{f.W}×{f.H} · " : "") + PhotoLibrary.Size(i.Bytes), 11, Skin.SubText); var card = new StackPanel { Width = 120, Margin = new Thickness(0, 0, 10, 8), Background = Brushes.Transparent }; card.Children.Add(pic); card.Children.Add(name); card.Children.Add(facts); card.ToolTip = i.Path;
                    void Paint() { bool on = go_.Contains(i.Path); mark.IsVisible = on; img.Opacity = on ? 0.45 : 1; AutomationProperties.SetName(card, i.Name + (on ? ", goes to the Trash" : ", stays")); } Paint(); Arctolite.UI.Apps.Music.Kit.Pressable(card, () => { if (i.ReadOnly) { Toast("Photos in Apple Photos' library are only shown here."); return; } if (!go_.Remove(i.Path)) { if (x.Items.All(o => o == i || go_.Contains(o.Path))) { Toast("One of each has to stay."); return; } go_.Add(i.Path); } Paint(); Label(); }); row.Children.Add(card);
                } list.Children.Add(row);
            } g.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(160, Bounds.Height - 260) }); return g;
        }, 760); alive = false; Dispatcher.UIThread.Post(() => { foreach (var h in holds) Thumbs.Release(h); }, DispatcherPriority.Background); if (chosen is { Count: > 0 }) await Trash(chosen);
    }
}
