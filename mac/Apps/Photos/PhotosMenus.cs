using System.Globalization;
using Arctolite.Core.Apps.Photos;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Photos;

// The Mac's menu bar, stars, and knowing photos again after they were renamed or moved in Finder.
public sealed partial class PhotosWindow
{
    // ───────── the menu bar ─────────

    /// <summary>File, Edit, Image and View. What has a key does the same as the key, so there's one way for each thing; while you type, the Edit menu is about the text.</summary>
    internal void FillMenuBar(NativeMenu bar)
    {
        const KeyModifiers C = KeyModifiers.Meta, SC = KeyModifiers.Meta | KeyModifiers.Shift; static KeyGesture K(Key k, KeyModifiers m = C) => new(k, m);
        NativeMenu Menu_(params (string Text, Action? Do, KeyGesture? Key)[] items)
        {
            var m = new NativeMenu(); foreach (var (text, act, key) in items) { if (act is null) { m.Items.Add(new NativeMenuItemSeparator()); continue; } var i = new NativeMenuItem(text); if (key is not null) i.Gesture = key; i.Click += (_, _) => act(); m.Items.Add(i); } return m;
        }
        NativeMenuItem Add(string title, NativeMenu m) { var i = new NativeMenuItem(title) { Menu = m }; bar.Items.Add(i); return i; } (string, Action?, KeyGesture?) Line = ("-", null, null);
        Action Press(Key k, KeyModifiers m = C) => () => SendKey(k, m); Action Free(Action a) => () => { if (!Sheets.IsOpen && !Editing()) a(); }; Action With(Action<List<PhotoItem>> a) => Free(() => { if (MenuPhotos() is { Count: > 0 } t) a(t); });

        Add("File", Menu_(("Open…", Press(Key.O), K(Key.O)), ("Add a Folder to the Library…", Free(() => _ = AddFolder()), null), ("Import Photos…", Free(() => _ = Import()), K(Key.I, SC)), ("New Album…", Free(() => _ = NewAlbum([])), K(Key.N)), Line,
            ("Share…", With(t => _ = Share(t, _viewer.IsOpen ? _viewer.TopRow : _tools)), null), ("Export…", With(t => _ = Export(t)), K(Key.E, SC)), ("Print…", With(t => _ = PrintSheet(t)), K(Key.P)), Line,
            ("Rename…", With(t => { if (t is [{ ReadOnly: false } one]) _ = Rename(one); else Toast(t.Count > 1 ? "Select one photo to rename it." : "This photo belongs to Apple Photos, so it stays as it is."); }), null), ("Move to a Folder…", With(t => { if (t.All(i => !i.ReadOnly)) _ = MoveTo(t); else Toast("Photos in Apple Photos' library stay where they are."); }), null), ("Show in Finder", With(t => Mac.Reveal(t[0].Path)), null), Line,
            ("Move to the Trash", () => { if (FocusManager?.GetFocusedElement() is TextBox) SendKey(Key.Back, KeyModifiers.Meta); else With(t => _ = _viewer.IsOpen ? DeleteInViewer() : Trash(t))(); }, K(Key.Back))));
        Add("Edit", Menu_(("Undo", Press(Key.Z), K(Key.Z)), ("Redo", Press(Key.Z, SC), K(Key.Z, SC)), Line, ("Cut", Press(Key.X), K(Key.X)), ("Copy", Press(Key.C), K(Key.C)), ("Paste", Press(Key.V), K(Key.V)), ("Select All", Press(Key.A), K(Key.A)), Line, ("Copy Edits", Press(Key.C, SC), K(Key.C, SC)), ("Paste Edits", Press(Key.V, SC), K(Key.V, SC)), Line, ("Find…", Free(() => { if (_viewer.IsOpen) _viewer.Close(); ToggleSearch(); }), K(Key.F))));
        var image = Menu_(("Crop, Light and Colour…", With(t => _ = EditOne(t[0], false)), null), ("Markup: Draw, Arrows, Text…", With(t => _ = EditOne(t[0], true)), null), ("Rotate Right", With(t => _ = TurnAll(t, 1)), K(Key.OemCloseBrackets)), ("Rotate Left", With(t => _ = TurnAll(t, -1)), K(Key.OemOpenBrackets)), ("Flip", With(t => _ = TurnAll(t, 0)), null), Line,
            ("Favorite", With(t => { bool on = t.Any(i => !IsFavorite(i.Path)); foreach (var i in t) if (IsFavorite(i.Path) != on && !AppleHeart(i.Path)) ToggleFavorite(i.Path); _grid.RefreshBadges(); _viewer.RefreshMarks(); Toast(on ? "Added to favorites" : "Removed from favorites"); }), null));
        var stars = Menu_(Enumerable.Range(1, 5).Select(n => (new string('★', n), (Action?)With(t => Rate(t, n, true)), (KeyGesture?)null)).Append(("No Stars", With(t => Rate(t, 0, true)), null)).ToArray()); image.Items.Add(new NativeMenuItem("Stars") { Menu = stars });
        foreach (var i in Menu_(("Caption and Tags…", With(t => _ = Words(t)), null), ("Add to an Album…", With(t => _ = AddToAlbum(t)), null), ("Hide, or Show Again", With(t => Hide(t, !t.Any(i => PhotoShelf.Now.Hidden.Contains(i.Path)))), null), ("Change the Date…", With(t => _ = ChangeDate(t)), null), Line,
            ("Compare Two Photos", Free(() => { if (_viewer is { IsOpen: true, Current: { IsVideo: false } c }) { _viewer.Close(); StartPick(true, c); } else if (_sel is { Count: 2 }) CompareChosen(); else StartPick(true); }), null), ("Find Duplicates…", Free(() => _ = Duplicates()), null)).Items.ToList()) { (i.Parent as NativeMenu)?.Items.Remove(i); image.Items.Add(i); }
        Add("Image", image);
        var view = Menu_(("Library", Free(() => { Home(); ShowLibrary(false); }), K(Key.D1)), ("Albums", Free(() => { Home(); ShowAlbums(); }), K(Key.D2)), ("Go to a Month…", Free(() => { Home(); _ = GoToMonth(); }), null), Line, ("Zoom In", Press(Key.OemPlus), K(Key.OemPlus)), ("Zoom Out", Press(Key.OemMinus), K(Key.OemMinus)), ("Whole Photo", Press(Key.D0), K(Key.D0)), Line,
            ("Info", Free(() => { if (_viewer.IsOpen) _viewer.ShowInfo(); else Toast("Open a photo first."); }), K(Key.I)), ("Small Pictures under the Photo", Free(() => ShowStrip(!S.Strip)), null), Line);
        view.Items.Add(new NativeMenuItem("Order") { Menu = Menu_(Sorts.Select((t, i) => (t, (Action?)Free(() => Sort(i)), (KeyGesture?)null)).ToArray()) }); view.Items.Add(new NativeMenuItem("Show") { Menu = Menu_(Filters.Select((t, i) => (t, (Action?)Free(() => Filter(i)), (KeyGesture?)null)).ToArray()) });
        foreach (var i in Menu_(Line, ("Slideshow", Free(() => { if (!_viewer.IsOpen) SlideshowHere(); else if (_viewer.SlideshowOn) _viewer.StopSlideshow(); else _viewer.StartSlideshow(); }), null), ("Full Screen", ToggleFullScreen, K(Key.F, KeyModifiers.Meta | KeyModifiers.Control)), ("Look for New Photos", Free(() => Reload()), K(Key.R))).Items.ToList()) { (i.Parent as NativeMenu)?.Items.Remove(i); view.Items.Add(i); }
        Add("View", view);
    }
    void Home() { if (_compare.IsOpen) _compare.Close(); if (_viewer.IsOpen) _viewer.Close(); }
    bool Editing() { if (!_viewer.Editor.IsOpen) return false; Toast("Finish or cancel the edit first."); return true; }
    /// <summary>The same as pressing the keys: for the text being typed, the editor, the open photo or the library.</summary>
    void SendKey(Key k, KeyModifiers m)
    {
        if (FocusManager?.GetFocusedElement() is TextBox t && m == KeyModifiers.Meta) switch (k) { case Key.A: t.SelectAll(); return; case Key.X: t.Cut(); return; case Key.C: t.Copy(); return; case Key.V: t.Paste(); return; case Key.Z: t.Undo(); return; }
        (FocusManager?.GetFocusedElement() as InputElement ?? this).RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = k, KeyModifiers = m });
    }
    /// <summary>What a menu is about: the open photo, the selected ones, or the one the arrow keys are on. None: says so.</summary>
    List<PhotoItem> MenuPhotos() { var t = _viewer.IsOpen ? _viewer.Current is { } c ? [c] : [] : Targets(); if (t.Count == 0) Toast("Select a photo first."); return t; }

    async Task EditOne(PhotoItem i, bool draw)
    {
        if (i.IsVideo || i.InCloud) { Toast(i.IsVideo ? "Videos can be trimmed: open one and choose ⋯ › Trim." : "This photo is in iCloud: open it once to download it."); return; }
        if (!_viewer.IsOpen) { int at = _grid.IndexOf(i.Path); if (_sel is not null) EndPick(); _openedAlone = false; if (at >= 0) _viewer.Open(_grid.Items, at); else _viewer.Open([i], 0); }
        for (int n = 0; n < 200 && !_viewer.Ready; n++) await Task.Delay(30); if (_viewer.Current?.Path == i.Path) _viewer.EditNow(draw);
    }
    async Task TurnAll(List<PhotoItem> t, int turns)
    {
        if (_viewer.IsOpen) { await _viewer.Turn(turns); return; } var pics = t.Where(i => !i.IsVideo && !i.InCloud).ToList(); if (pics.Count == 0) { Toast("Videos can't be rotated."); return; } await EditMany(pics, turns == 0 ? "Flipped" : "Turned", (_, r) => turns == 0 ? r.FlipHorizontalOnScreen() : r.RotateOnScreen(turns));
    }
    void Sort(int i) { S.Sort = i; PhotosApp.Save(); if (_albumsView.IsVisible) ShowLibrary(); else Show(i != 1); if (i == 1) _grid.ScrollToHome(); }
    void Filter(int i) { S.Filter = i; PhotosApp.Save(); ShowLibrary(); }
    void ShowStrip(bool on) { S.Strip = _viewer.StripOn = on; PhotosApp.Save(); if (!_viewer.IsOpen) Toast(on ? "Small pictures show under an open photo." : "No small pictures under an open photo."); }

    // ───────── stars ─────────

    /// <summary>Gives photos 1 to 5 stars. The same number again takes them away, unless <paramref name="exactly"/>.</summary>
    void Rate(IReadOnlyList<PhotoItem> items, int stars, bool exactly = false)
    {
        if (items.Count == 0) return; if (!exactly && items.All(i => PhotoShelf.Stars(i.Path) == stars)) stars = 0; foreach (var i in items) if (stars == 0) PhotoShelf.Now.Ratings.Remove(i.Path); else PhotoShelf.Now.Ratings[i.Path] = stars;
        PhotoShelf.Save(); _grid.RefreshBadges(); _viewer.RefreshMarks(); Toast(stars == 0 ? "No stars" : new string('★', stars) + (items.Count > 1 ? $"  for {items.Count:N0} photos" : ""));
    }
    void StarsMenu(IReadOnlyList<PhotoItem> items, Control? at) { int now = items.Count == 1 ? PhotoShelf.Stars(items[0].Path) : -1; ShowMenu(Enumerable.Range(1, 5).Reverse().Append(0).Select(n => new MenuItemSpec(n == now ? Glyph.Check : n == 0 ? "sf:star.slash" : "sf:star", n == 0 ? "No stars" : new string('★', n), () => Rate(items, n, true), Hint: n == 0 || items.Count > 1 ? null : n.ToString(CultureInfo.InvariantCulture))).ToList(), at, "Stars"); }

    // ───────── the same photo under another name ─────────

    bool _remembering, _rememberAgain; internal bool Remembering => _remembering; internal bool SheetOpen => Sheets.IsOpen;
    /// <summary>Notes what the files look like that something was just kept about, so they're known again later. In the background; nothing is read twice.</summary>
    void Remember()
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(Remember); return; } if (_gone_) return; if (_remembering) { _rememberAgain = true; return; } _remembering = true; var carriers = PhotoMarks.Carriers(S); var marks = new Dictionary<string, PhotoMark>(PhotoMarks.Now);
        Task.Run(() => PhotoMarks.Missing(carriers, marks, q => Dispatcher.UIThread.Post(() => PhotoMarks.Take(q, false)), _ended.Token)).ContinueWith(t => { _remembering = false; if (t.Status == TaskStatus.RanToCompletion) PhotoMarks.Take(t.Result.Where(m => PhotoMarks.Now.TryGetValue(m.Key, out var now) && now.File == m.Value.File && now.Changed == m.Value.Changed).ToDictionary(), false); if (_rememberAgain) { _rememberAgain = false; Remember(); } }, TaskScheduler.FromCurrentSynchronizationContext());
    }
    readonly CancellationTokenSource _ended = new(); bool _gone_;

    /// <summary>After a look at the folders: photos that were renamed or moved in Finder keep everything. Before anything is shown, so that a hidden one never appears.</summary>
    List<PhotoItem> Adopt(PhotoMarks.Result r, List<PhotoItem> items)
    {
        PhotoMarks.Take(r.Marks, true); if (r.Moves.Count == 0 && r.AlsoHide.Count == 0) return items; if (r.Moves.Count > 0) MovedAll(r.Moves);
        foreach (var (from, all) in r.AlsoHide) { PhotoShelf.Now.Hidden.Remove(from); PhotoShelf.Now.Hidden.UnionWith(all); } if (r.AlsoHide.Count > 0) PhotoShelf.Save(); PhotosApp.Save(); return PhotoIndex.Dated(items, PhotoShelf.Now.Dates);
    }
    /// <summary>Photos have other paths now: hearts and everything else go along, and the viewer keeps showing the same one.</summary>
    void MovedAll(IReadOnlyList<(string From, string To)> moves)
    {
        var hearts = moves.Where(m => Fav.Remove(m.From)).Select(m => (m, At: S.Favorites.IndexOf(m.From))).ToList(); foreach (var (m, at) in hearts) if (at >= 0) S.Favorites[at] = m.To; if (hearts.Count > 0) { Fav.UnionWith(hearts.Select(h => h.m.To)); S.Favorites = S.Favorites.Distinct(StringComparer.Ordinal).ToList(); } PhotoShelf.Moved(moves); foreach (var (from, to) in moves) { Thumbs.Forget(from); Thumbs.Forget(to); }
        if (_viewer is { IsOpen: true, Current: { } c } && moves.FirstOrDefault(m => m.From == c.Path) is { To: { } now } && PhotoLibrary.Item(now) is { } item && !_viewer.Editor.IsOpen) _viewer.Renamed(item.With(c.Motion is null ? null : MotionPhoto.PairedVideo(now)));
    }
}
