using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>The pages: the library's five sections, an album, an artist, a genre, a playlist, and the search.</summary>
public sealed partial class MusicWindow
{
    Control BuildLibrary()
    {
        if (Library.Tracks.Count == 0 && !(Settings.Section == 4 && Settings.Playlists.Count > 0)) return EmptyLibrary();
        int section = Math.Clamp(Settings.Section, 0, Sections.Length - 1);
        var seg = Kit.Segmented(P, Sections, section, i => { Settings.Section = i; SaveSoon(); ShowRoot(); });
        seg.MaxWidth = 620;
        seg.HorizontalAlignment = HorizontalAlignment.Left;
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        header.Children.Add(seg);
        var grid = List(header);
        _liveList = grid;
        switch (section)
        {
            case 0:
                {
                    var albums = SortAlbums(Library.Albums).ToList();
                    var sort = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
                    sort.Children.Add(Text($"{albums.Count:N0} album{(albums.Count == 1 ? "" : "s")}  ·  ", 13, sub: true));
                    var sortBtn = Text("Sort: " + new[] { "Title", "Artist", "Recently Added", "Year" }[Math.Clamp(Settings.AlbumSort, 0, 3)], 13, weight: FontWeights.SemiBold);
                    sortBtn.Foreground = P.AccentText;
                    AutomationProperties.SetName(sortBtn, "Sort albums");
                    Kit.Pressable(sortBtn, () => ShowMenu(new List<MenuItemSpec>
                    {
                        new(G.Album, "Title", () => SetSort(0)), new(G.Artist, "Artist", () => SetSort(1)),
                        new(G.Clock, "Recently Added", () => SetSort(2)), new("sf:calendar", "Year", () => SetSort(3)),
                    }, sortBtn, "Sort albums by"));
                    sort.Children.Add(sortBtn);
                    header.Children.Add(sort);
                    grid.Set(albums.Count, i => AlbumTile(albums[i]), w => w + 58, 170, 18);
                    break;
                }
            case 1:
                {
                    var artists = Library.Artists;
                    header.Children.Add(Count(artists.Count, "artist"));
                    grid.Set(artists.Count, i => ArtistRow(artists[i]), _ => 64);
                    break;
                }
            case 2:
                {
                    return SongsPage(header, grid);
                }
            case 3:
                {
                    var genres = Library.Genres;
                    header.Children.Add(Count(genres.Count, "genre"));
                    grid.Set(genres.Count, i => ListRow(G.Tag, genres[i].Name, Songs(genres[i].Count), () => ShowGenre(genres[i].Name)), _ => 58);
                    break;
                }
            default:
                {
                    var lists = Settings.Playlists.Where(l => !InFolder(l)).ToList(); var folders = Settings.PlaylistFolders;
                    var tools = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
                    var add = Kit.Pill(P, G.Add, "New Playlist", Skin.Accent, () => NewPlaylist(null));
                    add.Margin = new Thickness(0, 0, 10, 8);
                    tools.Children.Add(add);
                    var import = Kit.Pill(P, G.Import, "Import", Skin.Accent, ImportPlaylist);
                    import.Margin = new Thickness(0, 0, 10, 8);
                    tools.Children.Add(import);
                    var smart = Kit.Pill(P, "sf:gearshape", "New Smart Playlist", Skin.Accent, () => EditSmart(null)); smart.Margin = new Thickness(0, 0, 10, 8); tools.Children.Insert(1, smart); var into = Kit.Pill(P, G.Folder, "New Folder", Skin.Accent, () => NewFolder(null)); into.Margin = new Thickness(0, 0, 10, 8); tools.Children.Insert(2, into);
                    header.Children.Add(tools); int ready = SmartRules.Ready.Length;
                    if (Settings.Playlists.Count == 0) header.Children.Add(Text("No playlists yet. Make one here, or right-click any song and choose “Add to a Playlist”.", 14, sub: true, wrap: true));
                    grid.Set(ready + folders.Count + lists.Count, i => { if (i < ready) { var r = SmartRules.Ready[i]; return ListRow(r.Glyph, r.Name, Songs(r.Rules.Songs(Library, Notes).Count), () => ShowReady(i)); } if (i - ready < folders.Count) { var f = folders[i - ready]; int n = InFolder(f).Count; return ListRow(G.Folder, f, $"{n:N0} playlist{(n == 1 ? "" : "s")}", () => ShowFolder(f), () => FolderMenu(f, null)); } var l = lists[i - ready - folders.Count]; return ListRow(l.Smart is null ? G.List : "sf:gearshape", l.Name, Songs(PathsOf(l).Count), () => ShowPlaylist(l), () => PlaylistMenu(l, null)); }, _ => 58);
                    break;
                }
        }
        return grid;
    }

    /// <summary>A list that only builds what's on screen; a short one stays at the top.</summary>
    VirtualGrid List(Control header) { var g = new VirtualGrid { Header = header, Pad = new Thickness(24, 4, 24, _picking ? 200 : 130) }; ((Control)g.Content!).VerticalAlignment = VerticalAlignment.Top; return g; }

    static string Songs(int n) => $"{n:N0} song{(n == 1 ? "" : "s")}";
    void SetSort(int s) { Settings.AlbumSort = s; SaveSoon(); ShowRoot(); }

    IEnumerable<Album> SortAlbums(IEnumerable<Album> albums) => Settings.AlbumSort switch
    {
        1 => albums.OrderBy(a => Words.Sort(a.Artist), StringComparer.Ordinal).ThenBy(a => a.Year).ThenBy(a => Words.Sort(a.Title), StringComparer.Ordinal),
        2 => albums.OrderByDescending(a => a.Added),
        3 => albums.OrderByDescending(a => a.Year).ThenBy(a => Words.Sort(a.Title), StringComparer.Ordinal),
        _ => albums.OrderBy(a => Words.Sort(a.Title), StringComparer.Ordinal),
    };

    TextBlock Count(int n, string what)
    {
        var t = Text($"{n:N0} {what}{(n == 1 ? "" : "s")}", 13, sub: true);
        t.Margin = new Thickness(0, 12, 0, 0);
        return t;
    }

    Control EmptyLibrary()
    {
        bool scanning = _scan is not null, refused = !scanning && Library.Refused.Count > 0;
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 480, Margin = new Thickness(24, 0, 24, 90) };
        s.Children.Add(Ui.Icon(G.Note, 56, P.AccentInk));
        var h = Text(scanning ? "Looking for music…" : refused ? "macOS is keeping the folder closed" : "No music yet", 24, weight: FontWeights.Bold, wrap: true);
        h.HorizontalAlignment = HorizontalAlignment.Center;
        h.TextAlignment = TextAlignment.Center;
        h.Margin = new Thickness(0, 18, 0, 8);
        s.Children.Add(h);
        var t = Text(scanning ? "Arctolite Music is reading your Music folder. Songs appear as soon as it's done. If macOS asks whether it may, click Allow." :
            refused ? "Arctolite Music needs your permission to look into “" + Path.GetFileName(Library.Refused[0]) + "”. Turn it on under Privacy & Security › Files and Folders, then rescan. Your songs are never changed unless you edit them yourself." :
            "Songs in your Music folder appear here. Add another folder (an external drive, your Downloads), or open some songs.", 15, sub: true, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        s.Children.Add(t);
        if (scanning) return s;
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0) };
        void Add(string glyph, string text, Action act) { var b = Kit.Pill(P, glyph, text, Skin.Accent, act, filled: true, onAccent: Skin.OnAccent); b.Margin = new Thickness(7); row.Children.Add(b); }
        if (refused) { Add(G.Settings, "Open System Settings", () => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_FilesAndFolders")); Add(G.Refresh, "Rescan", () => Rescan(quiet: false)); }
        else { Add(G.Folder, "Add a Folder", AddFolder); Add(G.Open, "Open Songs", OpenFiles); }
        s.Children.Add(row);
        return s;
    }

    // ───────── tiles and rows ─────────

    Control AlbumTile(Album a)
    {
        var g = new Grid { Background = Brushes.Transparent };
        g.RowDefinitions.Add(new RowDefinition());
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });
        var art = Kit.ArtBox(P, 10, G.Album, 40);
        Kit.SetArt(art, a.Art, 360);
        g.Children.Add(art);
        var names = new StackPanel { Margin = new Thickness(2, 6, 2, 0) };
        names.Children.Add(Text(a.Title, 14, weight: FontWeights.SemiBold));
        names.Children.Add(Text(a.Artist, 13, sub: true));
        Grid.SetRow(names, 1);
        g.Children.Add(names);
        Draggable(g, () => a.Tracks.Select(t => t.Path).ToList()); g.PointerEntered += (_, _) => art.Opacity = 0.85; g.PointerExited += (_, _) => art.Opacity = 1;
        AutomationProperties.SetName(g, a.Title + ", " + a.Artist);
        Kit.Pressable(g, () => ShowAlbum(a), () => AlbumMenu(a, null));
        return g;
    }

    /// <summary>A pressable row that lights up under the pointer, with a hairline below.</summary>
    Border Row(Grid content, double lineFrom, string name, Action tap, Action? hold)
    {
        var line = new Border { Height = 1, Background = P.Line, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(lineFrom, 0, 0, 0), IsHitTestVisible = false };
        Grid.SetColumnSpan(line, Math.Max(1, content.ColumnDefinitions.Count));
        content.Children.Add(line);
        var b = new Border { Child = content, Background = Brushes.Transparent, CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0), Margin = new Thickness(-6, 0) };
        AutomationProperties.SetName(b, name);
        Kit.Pressable(b, tap, hold, P.CardHover);
        return b;
    }

    static Grid Columns(params double[] widths)
    {
        var g = new Grid();
        foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w > 0 ? new GridLength(w) : w == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        return g;
    }

    Control ArtistRow(Artist a)
    {
        var row = Columns(62, 0);
        var art = Kit.ArtBox(P, 24, G.Artist, 20);
        art.Width = art.Height = 48;
        art.HorizontalAlignment = HorizontalAlignment.Left;
        Kit.SetArt(art, a.Albums.Select(x => x.Art).FirstOrDefault(x => x is not null), 120);
        row.Children.Add(art);
        var t = Text(a.Name, 15, weight: FontWeights.SemiBold);
        Grid.SetColumn(t, 1);
        row.Children.Add(t);
        return Row(row, 62, a.Name, () => ShowArtist(a.Name), () => PageMenu(ArtistTracks(a.Name), null, a.Name)).With(b => Draggable(b, () => ArtistTracks(a.Name)));
    }

    Control ListRow(string glyph, string title, string detail, Action open, Action? hold = null)
    {
        var row = Columns(54, 0, -1);
        var icon = Kit.ArtBox(P, 8, glyph, 17);
        icon.Width = icon.Height = 40;
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        row.Children.Add(icon);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Text(title, 15, weight: FontWeights.SemiBold));
        names.Children.Add(Text(detail, 12, sub: true));
        Grid.SetColumn(names, 1);
        row.Children.Add(names);
        var chevron = Ui.Icon(Glyph.ChevronRight, 11, P.SubText);
        chevron.Margin = new Thickness(8, 0, 8, 0);
        Grid.SetColumn(chevron, 2);
        row.Children.Add(chevron);
        return Row(row, 54, title, open, hold);
    }

    bool IsCurrent(string path) => _player.Current is { } c && Words.Same(c, path);

    /// <summary>A song row: artwork (or track number in an album), title, artist, length and a "…" button.</summary>
    Control SongRow(Track t, Action play, bool number = false, bool showArtist = true, Action<List<MenuItemSpec>>? extra = null, int at = -1)
    {
        bool current = IsCurrent(t.Path);
        var row = Columns(number ? 40 : 54, 0, -1, -1);
        if (_picking) { var c = PickMark(t.Path); c.Margin = new Thickness(number ? 2 : 10, 0, 0, 0); row.Children.Add(c); }
        else if (number)
        {
            Control n = current ? Ui.Icon(G.Volume, 13, P.AccentInk) : Text(t.Number > 0 ? t.Number.ToString() : "·", 14, sub: true);
            n.HorizontalAlignment = HorizontalAlignment.Left;
            n.Margin = new Thickness(4, 0, 0, 0);
            row.Children.Add(n);
        }
        else
        {
            var art = Kit.ArtBox(P, 6, G.Note, 16);
            art.Width = art.Height = 42;
            art.HorizontalAlignment = HorizontalAlignment.Left;
            Kit.SetArt(art, t.Art, 96);
            row.Children.Add(art);
        }
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Text(t.Title, 14, weight: current ? FontWeights.Bold : FontWeights.Normal);
        if (current) title.Foreground = P.AccentText;
        names.Children.Add(title);
        if (showArtist) names.Children.Add(Text(t.ShownArtist + (t.Album.Length > 0 && !number ? " · " + t.Album : ""), 12, sub: true));
        Grid.SetColumn(names, 1);
        row.Children.Add(names);
        var note = Notes.Of(t.Path); var len = Text((note.Favourite ? "♥  " : "") + (t.DurationMs > 0 ? QueueMath.Time(t.Duration) : ""), 13, sub: true);
        len.Margin = new Thickness(10, 0, 4, 0);
        Grid.SetColumn(len, 2);
        row.Children.Add(len);
        GlassButton? more = null;
        more = IconButton(G.More, "More for " + t.Title, () => SongMenu(t.Path, more, extra: extra), 36);
        more.ToolTip = null;
        more.Margin = new Thickness(0);
        Grid.SetColumn(more, 3);
        row.Children.Add(more);
        return Row(row, number ? 40 : 54, $"{t.Title}, {t.ShownArtist}{(current ? ", now playing" : "")}", () => RowTap(t.Path, play), () => RowMenu(t.Path, extra)).With(b => Dress(b, t.Path, at));
    }

    StackPanel PlayButtons(Func<IReadOnlyList<string>> paths, string? caption)
    {
        var s = new StackPanel { Margin = new Thickness(0, 14, 0, 6) };
        var row = new WrapPanel();
        var play = Kit.Pill(P, G.Play, "Play", Skin.Accent, () => PlayPaths(paths(), 0));
        play.Margin = new Thickness(0, 0, 12, 8);
        var shuffle = Kit.Pill(P, G.Shuffle, "Shuffle", Skin.Accent, () => PlayPaths(paths(), -1));
        shuffle.Margin = new Thickness(0, 0, 12, 8);
        row.Children.Add(play);
        row.Children.Add(shuffle);
        GlassButton? more = null; more = IconButton(G.More, "More for this page", () => PageMenu(paths(), more), 38); more.ToolTip = "Play Next, Queue, Playlist and more"; more.SetRest(P.Card); more.Margin = new Thickness(0, 0, 12, 8); row.Children.Add(more);
        s.Children.Add(row);
        if (caption is not null) s.Children.Add(Text(caption, 13, sub: true));
        return s;
    }

    /// <summary>Plays songs from <paramref name="start"/>; -1 shuffles them.</summary>
    void PlayPaths(IReadOnlyList<string> paths, int start)
    {
        if (paths.Count == 0) return;
        if (start < 0) { _player.Shuffle = true; _player.PlayList(paths, Random.Shared.Next(paths.Count)); _np.Refresh(); }
        else _player.PlayList(paths, start);
        SaveSoon();
    }

    void ShuffleAll()
    {
        if (Library.Tracks.Count == 0) { Toast("Your library is empty."); return; }
        PlayPaths(Library.Tracks.Select(t => t.Path).ToList(), -1);
    }

    List<string> ArtistTracks(string name)
    {
        bool Match(Track t) => Words.Same(MusicLibrary.ArtistOf(t), name) || Words.Same(t.ShownArtist, name);
        return Library.Albums.Where(a => a.Tracks.Any(Match)).OrderBy(a => a.Year).SelectMany(a => a.Tracks.Where(Match)).Select(t => t.Path).ToList();
    }

    // ───────── album, artist, genre, playlist pages ─────────

    public void ShowAlbum(Album a) { var at = new AlbumAt { Key = a.Key, First = a.Tracks[0].Path }; Push(a.Title, () => BuildAlbum(at.Now(Library))); }
    /// <summary>An album stays open while its songs are renamed.</summary>
    sealed class AlbumAt { public string Key = "", First = ""; public string Now(MusicLibrary l) { if (l.FindAlbum(Key) is null && l.Find(First) is { } t) Key = t.AlbumKey; return Key; } }

    Control BuildAlbum(string key)
    {
        var a = Library.FindAlbum(key);
        if (a is null) { var gone = Text("This album is no longer in your library.", 15, sub: true); gone.Margin = new Thickness(24, 0); gone.VerticalAlignment = VerticalAlignment.Top; return gone; }
        TitleText.Text = a.Title; var head = new Grid { Margin = new Thickness(0, 6, 0, 18) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var art = Kit.ArtBox(P, 14, G.Album, 64);
        Kit.SetArt(art, a.Art, 600);
        var shade = new Border { Width = 230, Height = 230, CornerRadius = new CornerRadius(14), Child = art, BoxShadow = Ui.Shadow(30, 8, P.IsLight ? (byte)0x33 : (byte)0x80), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
        head.Children.Add(shade);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 0, 0) };
        info.Children.Add(Text(a.Title, 26, weight: FontWeights.Bold, wrap: true));
        var artist = Text(a.Artist, 19, wrap: true);
        artist.Foreground = P.AccentText;
        artist.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(artist, "Artist: " + a.Artist);
        if (a.Artist != "Various Artists") Kit.Pressable(artist, () => ShowArtist(a.Artist));
        info.Children.Add(artist);
        var meta = string.Join(" · ", new[] { a.Genre, a.Year > 0 ? a.Year.ToString() : "", Songs(a.Tracks.Count), Minutes(a.Duration) }.Where(x => x.Length > 0));
        info.Children.Add(Text(meta, 13, sub: true, wrap: true));
        var paths = a.Tracks.Select(t => t.Path).ToList();
        info.Children.Add(PlayButtons(() => paths, null)); _page = new(paths, null);
        Grid.SetColumn(info, 1);
        head.Children.Add(info);
        // Narrow windows: artwork on top, centred.
        head.PropertyChanged += (_, e) =>
        {
            if (e.Property != WidthProperty || !(head.Width > 0)) return; // the list sets it before it measures
            bool narrow = head.Width < 520;
            Grid.SetColumn(info, narrow ? 0 : 1);
            Grid.SetRow(info, narrow ? 1 : 0);
            Grid.SetColumnSpan(info, narrow ? 2 : 1);
            info.Margin = narrow ? new Thickness(0, 18, 0, 0) : new Thickness(24, 0, 0, 0);
            shade.HorizontalAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            Grid.SetColumnSpan(shade, narrow ? 2 : 1);
        };
        // Rows: the songs, with a "Disc 2" line where a disc begins.
        bool discs = a.Tracks.Select(t => t.Disc).Distinct().Count() > 1;
        var rows = new List<(Track? Song, int Index)>();
        int last = -1;
        for (int i = 0; i < a.Tracks.Count; i++) { if (discs && a.Tracks[i].Disc != last) { last = a.Tracks[i].Disc; rows.Add((null, last)); } rows.Add((a.Tracks[i], i)); }
        var list = List(head);
        list.Set(rows.Count, i =>
        {
            var (t, n) = rows[i];
            if (t is not null) return SongRow(t, () => _player.PlayList(paths, n), number: true, showArtist: !Words.Same(t.ShownArtist, a.Artist));
            var d = Text("Disc " + Math.Max(1, n), 14, sub: true, weight: FontWeights.SemiBold);
            d.VerticalAlignment = VerticalAlignment.Bottom;
            return new Border { Child = d, Padding = new Thickness(0, 0, 0, 7) };
        }, _ => 50);
        _liveList = list;
        return list;
    }

    static string Minutes(TimeSpan t) => t.TotalMinutes < 1 ? $"{(int)t.TotalSeconds} seconds" : t.TotalHours >= 2 ? $"{(int)t.TotalHours} hours {t.Minutes} minutes" : (int)Math.Round(t.TotalMinutes) is var m && m == 1 ? "1 minute" : $"{m} minutes";

    public void ShowArtist(string name) => Push(name, () =>
    {
        var albums = Library.Albums.Where(a => Words.Same(a.Artist, name) || a.Tracks.Any(t => Words.Same(t.ShownArtist, name))).OrderByDescending(a => a.Year).ToList();
        return AlbumsAndSongs(albums, ArtistTracks(name), songs: true);
    });

    void ShowGenre(string genre) => Push(genre, () =>
    {
        bool Match(Track t) => genre == "Unknown Genre" ? t.Genre.Length == 0 : Words.Same(t.Genre, genre);
        var albums = Library.Albums.Where(a => a.Tracks.Any(Match)).OrderBy(a => Words.Sort(a.Artist), StringComparer.Ordinal).ToList();
        return AlbumsAndSongs(albums, albums.SelectMany(a => a.Tracks.Where(Match)).Select(t => t.Path).ToList(), songs: false);
    });

    /// <summary>Albums as tiles, for an artist with the songs below. Many albums (a genre) build only what's on screen.</summary>
    Control AlbumsAndSongs(List<Album> albums, List<string> paths, bool songs)
    {
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(PlayButtons(() => paths, $"{albums.Count:N0} album{(albums.Count == 1 ? "" : "s")}, {Songs(paths.Count)}"));
        _page = new(paths, null); var list = List(head);
        _liveList = list;
        if (!songs || albums.Count > 60) { list.Set(albums.Count, i => AlbumTile(albums[i]), w => w + 58, 170, 18); return list; }
        head.Children.Add(Tiles(albums));
        head.Children.Add(Text("Songs", 20, weight: FontWeights.Bold));
        list.Set(paths.Count, i => SongRow(Library.Find(paths[i]) ?? Missing(paths[i]), () => _player.PlayList(paths, i)), _ => 58);
        return list;
    }

    WrapPanel Tiles(IEnumerable<Album> albums)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 10, -18, 0) };
        foreach (var a in albums) { var tile = AlbumTile(a); tile.Width = 170; tile.Height = 228; tile.Margin = new Thickness(0, 0, 18, 14); wrap.Children.Add(tile); }
        return wrap;
    }

    static Track Missing(string path) => new() { Path = path, Title = Path.GetFileNameWithoutExtension(path), Artist = Cue.Exists(path) ? "" : path.StartsWith("/Volumes/") ? "On a drive that isn't connected" : "Missing file" };

    void ShowPlaylist(Playlist pl) => Push(pl.Name, () => BuildPlaylist(pl));

    Control BuildPlaylist(Playlist pl)
    {
        if (pl.Smart is not null) return BuildSmart(pl.Smart, "No song fits the rules yet. Click “Edit” to change them.", pl);
        var paths = pl.Paths.ToList(); _page = new(paths, pl);
        var length = TimeSpan.FromMilliseconds(paths.Sum(p => Library.Find(p)?.DurationMs ?? 0));
        var head = PlayButtons(() => Playable(pl), Songs(paths.Count) + (length > TimeSpan.Zero ? ", " + Minutes(length) : ""));
        GlassButton? edit = null;
        edit = Kit.Pill(P, "sf:pencil", "Edit", Skin.Accent, () => PlaylistMenu(pl, edit));
        edit.Margin = new Thickness(0, 0, 12, 8);
        ((WrapPanel)head.Children[0]).Children.Add(edit);
        if (paths.Count == 0) head.Children.Add(Text("This playlist is empty. Right-click a song (or use its “…” button) and choose “Add to a Playlist”.", 14, sub: true, wrap: true));
        var list = List(head);
        list.Set(paths.Count, idx => SongRow(Library.Find(paths[idx]) ?? Missing(paths[idx]), () => _player.PlayList(Playable(pl), Math.Max(0, pl.Paths.Take(idx).Count(Cue.Exists))), extra: items =>
        {
            items.Add(new("-", "-", null));
            items.Add(new(G.MoveUp, "Move Up", () => MoveInPlaylist(pl, idx, idx - 1), Enabled: idx > 0));
            items.Add(new(G.MoveDown, "Move Down", () => MoveInPlaylist(pl, idx, idx + 1), Enabled: idx + 1 < pl.Paths.Count));
            items.Add(new("sf:arrow.up.to.line", "Move to the Top", () => MoveInPlaylist(pl, idx, 0), Enabled: idx > 0));
            items.Add(new(G.Delete, "Remove from Playlist", () =>
            {
                if (idx >= pl.Paths.Count) return; var was = pl.Paths[idx]; pl.Paths.RemoveAt(idx); SaveSoon(); KeepScroll();
                Toast("Removed from the playlist", "Undo", () => { pl.Paths.Insert(Math.Min(idx, pl.Paths.Count), was); SaveSoon(); KeepScroll(); });
            }, Danger: true));
        }, at: idx), _ => 58);
        _liveList = list;
        return list;
    }
    List<string> Playable(Playlist pl) => PathsOf(pl).Where(Cue.Exists).ToList();
    /// <summary>The songs of a playlist; a smart one is worked out now.</summary>
    internal List<string> PathsOf(Playlist pl) => pl.Smart is { } r ? r.Songs(Library, Notes).Select(t => t.Path).ToList() : pl.Paths;

    void MoveInPlaylist(Playlist pl, int from, int to)
    {
        if (from < 0 || to < 0 || from >= pl.Paths.Count || to >= pl.Paths.Count) return;
        var p = pl.Paths[from];
        pl.Paths.RemoveAt(from);
        pl.Paths.Insert(to, p);
        SaveSoon();
        KeepScroll();
    }

    // ───────── search ─────────

    Control BuildSearch()
    {
        var page = new StackPanel { MaxWidth = 980, Margin = new Thickness(24, 4, 24, 130) };
        var box = new GlassTextBox("Artists, albums and songs", _query, 16);
        page.Children.Add(box);
        var results = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        page.Children.Add(results);
        var debounce = new Debouncer(TimeSpan.FromMilliseconds(180));
        box.Box.TextChanged += (_, _) => { if (_query == box.Text) return; _query = box.Text; debounce.Run(() => FillSearch(results, box.Text.Trim())); };
        box.Box.KeyDown += (_, e) => { if (e.Key == Key.Escape && box.Text.Length > 0) { box.Text = ""; e.Handled = true; } };
        box.Loaded += (_, _) => { box.Box.Focus(); box.Box.CaretIndex = box.Text.Length; };
        _refreshSearch = () => FillSearch(results, _query.Trim());
        FillSearch(results, _query.Trim());
        return Kit.Scroller(page);
    }

    void FillSearch(StackPanel results, string q)
    {
        results.Children.Clear();
        if (q.Length == 0)
        {
            results.Children.Add(Text(Library.Tracks.Count == 0 ? "Your library is empty." : $"Search {Songs(Library.Tracks.Count)} by title, artist, album, composer or genre.", 14, sub: true, wrap: true));
            return;
        }
        // Every word has to be somewhere: "beatles help" finds Help! by The Beatles.
        var folded = Words.Fold(q); var words = folded.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Has(string s) => words.All(w => s.Contains(w, StringComparison.Ordinal));
        var artists = Library.Artists.Where(a => Has(Words.Fold(a.Name))).Take(6).ToList();
        var albums = Library.Albums.Where(a => Has(Words.Fold(a.Title + " " + a.Artist))).Take(12).ToList();
        var songs = Library.Tracks.Where(t => Has(t.Findable)).OrderByDescending(t => t.Findable.StartsWith(folded, StringComparison.Ordinal)).ThenByDescending(t => Has(Words.Fold(t.Title))).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).Take(60).ToList();
        if (artists.Count + albums.Count + songs.Count == 0)
        {
            results.Children.Add(Text($"Nothing found for “{q}”.", 15, sub: true, wrap: true));
            return;
        }
        void Heading(string s)
        {
            var h = Text(s, 20, weight: FontWeights.Bold);
            h.Margin = new Thickness(0, 14, 0, 6);
            results.Children.Add(h);
        }
        if (artists.Count > 0)
        {
            Heading("Artists");
            foreach (var a in artists) { var r = ArtistRow(a); r.Height = 64; results.Children.Add(r); }
        }
        if (albums.Count > 0) { Heading("Albums"); results.Children.Add(Tiles(albums)); }
        _page = null; if (songs.Count > 0)
        {
            Heading("Songs");
            var paths = songs.Select(s => s.Path).ToList(); _page = new(paths, null);
            for (int i = 0; i < songs.Count; i++)
            {
                int idx = i;
                var r = SongRow(songs[i], () => _player.PlayList(paths, idx));
                r.Height = 58;
                results.Children.Add(r);
            }
        }
    }
}
