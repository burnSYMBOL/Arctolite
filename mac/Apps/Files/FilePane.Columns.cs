using Arctolite.Core.Settings;
using Arctolite.Files;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI;

/// <summary>
/// Column view: the folders on the way here side by side, the current one, and beside it what is in the selected folder or a
/// preview of the selected file.
/// </summary>
public sealed partial class FilePane
{
    const double ColumnWidth = 236; ScrollViewer? _cols; StackPanel? _row; Border? _next; string _shown = "";

    void Columns(bool fresh)
    {
        if (!fresh && _cols is not null && _cols.Parent == _body && _shown == At) { Preview(); return; } _shown = At; (_grid.Parent as Border)?.Child = null; (_grid.Parent as Panel)?.Children.Remove(_grid);
        _row = new StackPanel { Orientation = Orientation.Horizontal }; var way = Place.IsFolder(At) && !_deep ? Place.Way(At) : [At]; for (int i = Math.Max(0, way.Count - 5); i < way.Count - 1; i++) _row.Children.Add(Column(Other(way[i], way[i + 1]))); _row.Children.Add(Column(_grid)); _next = new Border(); _row.Children.Add(_next);
        _cols = new ScrollViewer { Content = _row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }; var cols = _cols; cols.ScrollChanged += (_, e) => { if (e.ExtentDelta.X != 0) cols.Offset = new(Math.Max(0, cols.Extent.Width - cols.Viewport.Width), 0); }; _body.Children.Clear(); _body.Children.Add(cols); Preview();
    }
    Border Column(Control c) => new() { Width = ColumnWidth, Child = c, BorderBrush = P.Line, BorderThickness = new(0, 0, 1, 0) };

    /// <summary>A folder beside the current one. A click in it goes there.</summary>
    FileGrid Other(string folder, string? way)
    {
        var g = new FileGrid(P, GridKind.Column) { Way = way }; bool ready = false; Task? going = null; g.SelectionChanged += () => { if (ready && g.Chosen is [var e, ..]) { ready = false; going = Go(folder, e.Path); } };
        // A right click chooses the thing (or goes to the folder, beside things) and opens the same menu as everywhere.
        g.MenuWanted += async e => { await (going ?? Go(folder, e?.Path)); if (At == folder) _w.ItemMenu(this, e is null ? null : Chosen.FirstOrDefault()); };
        _ = Read(); return g;
        async Task Read() { var s = FilesApp.Settings.Files; try { var (by, down, _) = Sorting; var l = await Task.Run(() => Listing.Sort(Listing.Read(folder, s.ShowHidden), by, down)); g.Show(l); ready = true; if (way is not null) Dispatcher.UIThread.Post(() => g.Reveal(way), DispatcherPriority.Background); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ready = true; } }
    }

    string _previewed = "";
    void Preview()
    {
        if (_next is null || View != FilesView.Columns) return; var one = Chosen is [var x] ? x : null; if (_previewed == one?.Path && _next.Child is not null && one is not null) return; _previewed = one?.Path ?? ""; _next.Child = null; if (one is null) return;
        if (one.IsFolder && !InArchive) { _next.Child = Column(Other(one.Path, null)); return; }
        var pic = new Image { Height = 200, MaxWidth = 240, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }; var s = Facts(one, 256, pic);
        var open = new GlassButton(null, "Open", accent: true) { Margin = new(0, 16, 0, 8) }; open.Click += () => _ = Open(one); s.Children.Add(open); if (!InArchive) { var look = new GlassButton("sf:eye", "Quick Look"); look.Click += () => _w.QuickLook(); s.Children.Add(look); } var here = new Border { Background = Brushes.Transparent, Child = new ScrollViewer { Content = s } }; here.OnRightClick(() => _w.ItemMenu(this, one)); _next.Child = here; Show();
        async void Show() { if (await Pictures.Icon(one, 256) is { } i) pic.Source = i; if (_next?.Child == here && !InArchive && await Pictures.Thumb(one, 512, () => _next?.Child == here) is { } t) pic.Source = t; }
    }
    /// <summary>→ goes into the selected folder, ← out of this one.</summary>
    public bool Sideways(bool right) { if (View != FilesView.Columns || !Place.IsFolder(At)) return false; if (!right) { _ = Up(); return true; } if (Chosen is not [{ IsFolder: true } f]) return false; _ = Into(f.Path); return true; }
    async Task Into(string folder) { await Go(folder); if (_grid.Items.Count > 0) _grid.Select([_grid.Items[0].Path], true); }
}
