using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>All songs as a table: columns to choose, a click on a heading sorts. A narrow window shows the simpler rows.</summary>
public sealed partial class MusicWindow
{
    sealed record Column(string Id, string Name, double Width, Func<Track, Note, string> Show, Func<Track, Note, object> Key, bool Right = false);
    static string Day(DateTime? d) => d is { } x && x.Year > 1 ? x.ToString("d") : "";
    static readonly Column[] AllColumns =
    [
        new("title", "Title", 0, (t, _) => t.Title, (t, _) => Words.Sort(t.Title)), new("artist", "Artist", 170, (t, _) => t.ShownArtist, (t, _) => Words.Sort(t.ShownArtist)), new("album", "Album", 170, (t, _) => t.Album, (t, _) => Words.Sort(t.Album)), new("genre", "Genre", 110, (t, _) => t.Genre, (t, _) => Words.Sort(t.Genre)),
        new("composer", "Composer", 150, (t, _) => t.Composer, (t, _) => Words.Sort(t.Composer)), new("comment", "Comment", 170, (t, _) => t.Comment.ReplaceLineEndings(" "), (t, _) => Words.Sort(t.Comment)),
        new("year", "Year", 60, (t, _) => t.Year > 0 ? t.Year.ToString() : "", (t, _) => t.Year, true), new("number", "Track", 64, (t, _) => t.Number > 0 ? t.Number.ToString() : "", (t, _) => t.Disc * 10000 + t.Number, true), new("plays", "Plays", 66, (_, n) => n.Plays > 0 ? n.Plays.ToString("N0") : "", (_, n) => n.Plays, true), new("stars", "Rating", 84, (_, n) => new string('★', n.Stars), (_, n) => n.Stars),
        new("added", "Added", 92, (t, _) => Day(t.Added), (t, _) => t.Added, true), new("played", "Last Played", 104, (_, n) => Day(n.Last), (_, n) => n.Last ?? default, true), new("kind", "Kind", 84, (t, _) => Path.GetExtension(t.Path).TrimStart('.').ToUpperInvariant(), (t, _) => Path.GetExtension(t.Path).ToUpperInvariant()), new("time", "Time", 66, (t, _) => t.DurationMs > 0 ? QueueMath.Time(t.Duration) : "", (t, _) => t.DurationMs, true),
    ];
    readonly Debouncer _pageFit = new(TimeSpan.FromMilliseconds(120)); string? _fitted;
    double PageWidth => _pageHost.Bounds.Width > 0 ? _pageHost.Bounds.Width : Width;
    /// <summary>The chosen columns that have room, or none when the simple rows are better.</summary>
    List<Column> Fitting() { double room = PageWidth - 48 - 34 - 44 - 220; if (PageWidth < 720) return []; var l = new List<Column>(); foreach (var c in Settings.Columns.Distinct().Select(id => AllColumns.FirstOrDefault(c => c.Id == id)).OfType<Column>().Where(c => c.Width > 0)) if (c.Width <= room) { l.Add(c); room -= c.Width; } return l.OrderBy(c => Array.IndexOf(AllColumns, c)).ToList(); }
    void FitPage() { if (_fitted is null || _stack.Count != 1 || _searchTab || Settings.Section != 2) return; if (_fitted != string.Join(',', Fitting().Select(c => c.Id))) _pageFit.Run(() => { if (!_closed) KeepScroll(); }); }

    IReadOnlyList<Track> Sorted()
    {
        var by = AllColumns.FirstOrDefault(c => c.Id == Settings.SongSort) ?? AllColumns[0]; bool down = Settings.SongSortDown; if (by.Id == "title") return down ? Library.ByTitle.Reverse().ToList() : Library.ByTitle; var keyed = Library.ByTitle.Select(t => (Song: t, Key: by.Key(t, Notes.Of(t.Path)))).ToList(); // (by title within the same)
        var order = Comparer<object>.Create((a, b) => a is string s ? string.CompareOrdinal(s, (string)b) : ((IComparable)a).CompareTo(b)); var rows = down ? keyed.OrderByDescending(k => k.Key, order) : keyed.OrderBy(k => k.Key is "" ? 1 : 0).ThenBy(k => k.Key, order); var l = by.Id is "artist" or "album" ? rows.ThenBy(k => Words.Sort(k.Song.Album), StringComparer.Ordinal).ThenBy(k => k.Song.Disc).ThenBy(k => k.Song.Number) : rows; return l.Select(k => k.Song).ToList();
    }
    void SortBy(string id) { if (Settings.SongSort == id) Settings.SongSortDown = !Settings.SongSortDown; else { Settings.SongSort = id; Settings.SongSortDown = id is "plays" or "stars" or "added" or "played"; } SaveSoon(); ShowRoot(); }

    Control SongsPage(StackPanel header, VirtualGrid grid)
    {
        var songs = Sorted(); var paths = songs.Select(t => t.Path).ToList(); _page = new(paths, null); var columns = Fitting(); _fitted = string.Join(',', columns.Select(c => c.Id)); var tools = PlayButtons(() => paths, null); var row = (WrapPanel)tools.Children[0]; string count = Songs(songs.Count);
        void Pill(string glyph, string text, Action<GlassButton> act) { GlassButton? b = null; b = Kit.Pill(P, glyph, text, Skin.Accent, () => act(b!)); b.Margin = new Thickness(0, 0, 12, 8); row.Children.Insert(row.Children.Count - 1, b); } Pill("sf:checkmark.circle", _picking ? "Done" : "Select", _ => { if (_picking) EndPick(); else StartPick(); });
        if (columns.Count == 0)
        {
            Pill("sf:arrow.up.arrow.down", "Sort", b => ShowMenu(AllColumns.Select(c => new MenuItemSpec(Settings.SongSort == c.Id ? Settings.SongSortDown ? G.Down : G.Up : "", c.Name, () => SortBy(c.Id))).ToList(), b, "Sort songs by")); tools.Children.Add(Text(count, 13, sub: true)); header.Children.Add(tools);
            grid.Set(songs.Count, i => SongRow(songs[i], () => _player.PlayList(paths, i)), _ => 58); return grid;
        }
        Pill("sf:tablecells", "Columns", ColumnMenu); var caption = Text(count, 13, sub: true); caption.VerticalAlignment = VerticalAlignment.Center; caption.Margin = new Thickness(2, 0, 0, 8); row.Children.Add(caption); header.Children.Add(tools); header.Margin = new Thickness(24, 4, 24, 0); tools.Margin = new Thickness(0, 14, 0, 0);
        var head = TableGrid(columns); head.Margin = new Thickness(0, 0, 12, 0); int at = 1; // (a row's edges reach a little further out)
         foreach (var c in columns.Prepend(AllColumns[0]))
        {
            bool on = Settings.SongSort == c.Id; var s = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = c.Right ? HorizontalAlignment.Right : HorizontalAlignment.Left }; s.Children.Add(Ui.Text(c.Name, 12, on ? P.AccentText : P.SubText, FontWeights.SemiBold)); if (on) { var i = Ui.Icon(Settings.SongSortDown ? G.Down : G.Up, 9, P.AccentInk); i.Margin = new Thickness(4, 0, 0, 0); s.Children.Add(i); }
            var cell = new Border { Height = 36, Child = s, Background = Brushes.Transparent, Padding = new Thickness(0, 0, 10, 0) }; AutomationProperties.SetName(cell, "Sort by " + c.Name); AutomationProperties.SetItemStatus(cell, on ? Settings.SongSortDown ? "Down" : "Up" : ""); Kit.Pressable(cell, () => SortBy(c.Id), () => ColumnMenu(cell)); Grid.SetColumn(cell, at++); head.Children.Add(cell);
        }
        header.Children.Add(head); header.Children.Add(new Border { Height = 1, Background = P.Line }); grid.Header = null; grid.Pad = new Thickness(24, 2, 24, _picking ? 200 : 130); var page = new DockPanel(); DockPanel.SetDock(header, Dock.Top); page.Children.Add(header); page.Children.Add(grid); grid.Set(songs.Count, i => TableRow(songs[i], columns, () => _player.PlayList(paths, i)), _ => 42); return page;
    }
    static Grid TableGrid(List<Column> columns) { var g = Columns([34, 0, .. columns.Select(c => c.Width), 40]); return g; }
    Control TableRow(Track t, List<Column> columns, Action play)
    {
        var n = Notes.Of(t.Path); bool current = IsCurrent(t.Path); var row = TableGrid(columns); Control lead = _picking ? PickMark(t.Path) : current ? Ui.Icon(G.Volume, 13, P.AccentInk) : n.Favourite ? Ui.Icon("sf:heart.fill", 12, P.AccentInk) : new Border(); lead.HorizontalAlignment = HorizontalAlignment.Left; lead.Margin = new Thickness(4, 0, 0, 0); row.Children.Add(lead);
        var title = Text(t.Title, 14, weight: current ? FontWeights.Bold : FontWeights.Normal); if (current) title.Foreground = P.AccentText; title.Margin = new Thickness(0, 0, 12, 0); Grid.SetColumn(title, 1); row.Children.Add(title); int at = 2;
        foreach (var c in columns) { var x = Text(c.Show(t, n), 13, sub: true); x.Margin = new Thickness(0, 0, 10, 0); if (c.Right) x.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(x, at++); row.Children.Add(x); }
        GlassButton? more = null; more = IconButton(G.More, "More for " + t.Title, () => SongMenu(t.Path, more), 36); more.ToolTip = null; more.Margin = new Thickness(0); Grid.SetColumn(more, at); row.Children.Add(more);
        return Row(row, 34, $"{t.Title}, {t.ShownArtist}{(current ? ", now playing" : "")}", () => RowTap(t.Path, play), () => RowMenu(t.Path, null)).With(b => Dress(b, t.Path, -1));
    }
    void ColumnMenu(Control anchor) => ShowMenu(AllColumns.Skip(1).Select(c => new MenuItemSpec(Settings.Columns.Contains(c.Id) ? Glyph.Check : "", c.Name, () => { if (!Settings.Columns.Remove(c.Id)) Settings.Columns.Insert(0, c.Id); if (Settings.Columns.Count == 0) Settings.Columns.Add("time"); SaveSoon(); KeepScroll(); if (Settings.Columns.Contains(c.Id) && !Fitting().Contains(c)) Toast("Make the window wider to see that column."); })).ToList(), anchor, "Columns");
}
