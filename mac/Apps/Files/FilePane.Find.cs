using Arctolite.Core.Files;
using Arctolite.Core.Settings;
using Arctolite.Files;
using Arctolite.UI.Apps;

namespace Arctolite.UI;

/// <summary>
/// Looking for things: the typed words filter this folder at once; Return looks through the folders inside too, or everywhere,
/// in names or in what the files say. Kind, date and size narrow it down, and a search can be kept as a smart folder. In the
/// Trash the same row holds what can be done with it.
/// </summary>
public sealed partial class FilePane
{
    SmartFolder _sieve = new(); bool _text, _open;
    /// <summary>Only some of what's here is shown.</summary>
    bool Sifting => _filter.Length > 0 || _tags != 0 || Finding.Asks(_sieve);
    public bool InTrash => At == Place.Trash;

    void ClearSearch() { bool had = _filter.Length > 0; _filter = ""; _deep = false; _everywhere = false; _note = ""; _sieve = new(); _text = _open = false; Under(); if (had) _w.SearchCleared(this); }
    /// <summary>What was typed in the search box: filters this folder at once.</summary>
    public void Type(string text) { text = text.Trim(); if (text == _filter) return; bool was = _deep; _filter = text; _deep = false; if (text.Length == 0) _note = ""; Under(); if (text.Length == 0 && was && !Finding.Asks(_sieve)) { _ = Load(false); return; } if (was) _ = Load(false); else Arrange(); }
    /// <summary>Return: looks through the folders inside too, or everywhere.</summary>
    public async Task Deep(bool everywhere)
    {
        if (_filter.Length == 0 && !Finding.Asks(_sieve)) return; if (InArchive || InTrash) return; _everywhere = everywhere || !Place.IsFolder(At); _deep = true; Under(); _run.Cancel(); var run = _run = new(); _all = []; bool text = _text && _filter.Length > 0;
        _empty = text ? "Nothing was found with these words in it.\nSpotlight knows what's in documents, PDFs and mails on this Mac, but not on every drive." : _filter.Length == 0 ? "Nothing like that was found." : _everywhere ? "Nothing on this Mac has a name like that." : "Nothing in this folder has a name like that."; Say("sf:magnifyingglass", "Looking…", _everywhere ? "Everywhere on this Mac" : $"In “{Place.Title(At)}” and everything in it"); var typed = _filter; bool any = false;
        var note = await Finding.Search(typed, _everywhere ? null : At, FilesApp.Settings.Files.ShowHidden, l => Dispatcher.UIThread.Post(() => { if (run != _run || run.IsCancellationRequested) return; _all.AddRange(l); Arrange(!any); any = true; }), run.Token, _sieve, text);
        if (run != _run || run.IsCancellationRequested) return; await Task.Delay(1); _note = note; Arrange(!any);
    }
    /// <summary>Opens the row with the filters (without words, too).</summary>
    public void OpenFilters() { if (InArchive || InTrash) { _w.Toast("Filters work in folders."); return; } _open = true; Under(); }
    /// <summary>A filter was changed: shown at once here, and looked for again when more than this folder is searched.</summary>
    void Sieved() { Under(); if (_deep) { if (_filter.Length > 0 || Finding.Asks(_sieve)) _ = Deep(_everywhere); else { _deep = false; _ = Load(false); } } else Arrange(); }

    static readonly (string Name, FileKind Kind, string Icon)[] KindNames = [("Pictures", FileKind.Pictures, "sf:photo"), ("Films", FileKind.Video, "sf:film"), ("Music and sound", FileKind.Music, "sf:music.note"), ("Documents", FileKind.Documents, "sf:doc.text"), ("Archives", FileKind.Archives, "sf:doc.zipper"), ("Apps and code", FileKind.Apps, "sf:chevron.left.forwardslash.chevron.right")];
    static readonly (string Name, SmartDate Date)[] DateNames = [("Any time", SmartDate.Any), ("Today", SmartDate.Today), ("This week", SmartDate.ThisWeek), ("This month", SmartDate.ThisMonth), ("Last 30 days", SmartDate.Last30Days), ("This year", SmartDate.ThisYear)];
    static readonly (string Name, long Min, long Max)[] SizeNames = [("Any size", 0, 0), ("Under 100 KB", 0, 100_000), ("Under 1 MB", 0, 1_000_000), ("Over 1 MB", 1_000_000, 0), ("Over 10 MB", 10_000_000, 0), ("Over 100 MB", 100_000_000, 0), ("Over 1 GB", 1_000_000_000, 0)];

    /// <summary>The row under the path.</summary>
    void Under()
    {
        _find.Children.Clear(); if (InTrash) { TrashRow(); return; } if (InArchive || !_open && _filter.Length == 0 && !Finding.Asks(_sieve)) return; var row = new WrapPanel { Margin = new(12, 0, 8, 2) }; _find.Children.Add(row);
        var where = new ChoiceChips([Place.IsFolder(At) ? $"In “{Shorter(Place.Title(At))}”" : "In this list", "Everywhere on this Mac"], _everywhere ? 1 : 0); where.SelectionChanged += i => { _everywhere = i == 1; if (_filter.Length == 0 && !Finding.Asks(_sieve)) return; if (i == 1 || Place.IsFolder(At)) _ = Deep(i == 1); }; row.Children.Add(where);
        var what = new ChoiceChips(["Names", "Text in files"], _text ? 1 : 0) { Margin = new(8, 0, 0, 0) }; what.SelectionChanged += i => { _text = i == 1; if (_filter.Length == 0) return; if (_text || _deep) _ = Deep(_everywhere); else Arrange(); }; row.Children.Add(what);
        GlassButton Drop(string icon, string text, bool on, Action<Control> act) { var b = new GlassButton(icon, text, glyphSize: 13) { Margin = new(0, 4, 8, 4) }; b.SetAccent(on); b.Click += () => act(b); row.Children.Add(b); return b; }
        var kinds = KindNames.Where(k => _sieve.Kinds.Contains(k.Kind)).ToList(); Drop("sf:doc.on.doc", kinds.Count == 0 ? "Any kind" : kinds.Count == 1 ? kinds[0].Name : $"{kinds.Count} kinds", kinds.Count > 0, at => _w.ShowMenu([new(kinds.Count == 0 ? "sf:checkmark" : "sf:doc.on.doc", "Any kind", () => { _sieve.Kinds.Clear(); Sieved(); }), .. KindNames.Select(k => new MenuItemSpec(_sieve.Kinds.Contains(k.Kind) ? "sf:checkmark" : k.Icon, k.Name, () => { if (!_sieve.Kinds.Remove(k.Kind)) _sieve.Kinds.Add(k.Kind); Sieved(); }))], at, "Kind"));
        Drop("sf:calendar", DateNames.First(d => d.Date == _sieve.Modified).Name, _sieve.Modified != SmartDate.Any, at => _w.ShowMenu(DateNames.Select(d => new MenuItemSpec(_sieve.Modified == d.Date ? "sf:checkmark" : "sf:calendar", d.Name, () => { _sieve.Modified = d.Date; Sieved(); })).ToList(), at, "Changed"));
        var size = SizeNames.FirstOrDefault(z => z.Min == _sieve.MinSize && z.Max == _sieve.MaxSize); Drop("sf:scalemass", size.Name ?? "Size", _sieve.MinSize + _sieve.MaxSize > 0, at => _w.ShowMenu(SizeNames.Select(z => new MenuItemSpec(z.Min == _sieve.MinSize && z.Max == _sieve.MaxSize ? "sf:checkmark" : "sf:scalemass", z.Name, () => { (_sieve.MinSize, _sieve.MaxSize) = (z.Min, z.Max); Sieved(); })).ToList(), at, "Size"));
        if (_filter.Length > 0 || Finding.Asks(_sieve)) { var keep = new GlassButton("sf:plus", "Save search…", glyphSize: 13) { Margin = new(0, 4, 8, 4) }; keep.Click += () => _ = Keep_(); row.Children.Add(keep); } if (_filter.Length == 0) { var x = _w.IconButton("sf:xmark", "Close the filters", () => { bool was = _deep; ClearSearch(); if (was) _ = Load(false); else Arrange(); }, 36); x.Margin = new(0, 4, 0, 4); row.Children.Add(x); }
        static string Shorter(string s) => s.Length > 26 ? s[..25] + "…" : s;
    }
    /// <summary>The search becomes a smart folder in the side bar.</summary>
    async Task Keep_()
    {
        var f = new SmartFolder { Kinds = [.. _sieve.Kinds], Modified = _sieve.Modified, MinSize = _sieve.MinSize, MaxSize = _sieve.MaxSize, AnyOrder = true, NameContains = _text ? "" : _filter, TextContains = _text ? _filter : "", Folders = _everywhere || !Place.IsFolder(At) ? [] : [At] };
        var name = await _w.Ask("Save this search", "Name in the side bar", _filter.Length > 0 ? _filter : SmartFolders.Describe(f), "Save"); if (string.IsNullOrWhiteSpace(name)) return; var all = FilesApp.Settings.Files.SmartFolders!; name = name.Trim(); var free = name; for (int i = 2; all.Any(x => string.Equals(x.Name, free, StringComparison.CurrentCultureIgnoreCase)); i++) free = name + " " + i; f.Name = free; all.Add(f); FilesApp.Save(); _w.Sidebars(); _w.Toast($"“{free}” is in the side bar now", "Open", () => _ = Go("smart:" + free));
    }

    void TrashRow()
    {
        var d = new DockPanel { Margin = new(14, 0, 10, 4) }; var gone = new GlassButton("sf:trash", "Empty Trash…", danger: true, glyphSize: 14) { VerticalAlignment = VerticalAlignment.Center }; gone.Click += () => _ = _w.EmptyTrash(); DockPanel.SetDock(gone, Dock.Right); d.Children.Add(gone); var t = Ui.Text("Things wait here until you empty the Trash.", 12.5, P.SubText); t.TextTrimming = TextTrimming.CharacterEllipsis; d.Children.Add(t); _find.Children.Add(d);
    }
}
