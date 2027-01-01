using System.Globalization;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>Editing a song's info, cover and lyrics (one or several), and moving songs to the Trash.</summary>
public sealed partial class MusicWindow
{
    public async void EditInfo(IReadOnlyList<string> songs)
    {
        if (Sheets.IsOpen) return; var tracks = songs.Select(Library.Find).OfType<Track>().DistinctBy(t => t.Path).ToList(); if (tracks.Count > 0 && tracks.All(t => t.Cue is not null)) { Toast("This is part of one file with the whole album. Its names come from the cue sheet and can't be changed here."); return; } tracks.RemoveAll(t => t.Cue is not null); if (tracks.Count == 0) { Toast("These songs aren't in the library."); return; } bool one = tracks.Count == 1; var first = tracks[0];
        var edit = await Sheets.Show<SongEdit>(done =>
        {
            var s = new StackPanel { Margin = new Thickness(4, 0, 18, 4) }; var boxes = new Dictionary<string, (GlassTextBox Box, string Was)>(); byte[]? cover = null;
            void Field(Panel to, string name, Func<Track, string> of, int column = -1) { var was = of(first); bool same = tracks.All(t => of(t) == was); var box = new GlassTextBox(same ? "" : "Different: leave empty to keep them", same ? was : "") { HorizontalAlignment = HorizontalAlignment.Stretch }; AutomationProperties.SetName(box.Box, name); boxes[name] = (box, same ? was : ""); var f = new StackPanel { Margin = new Thickness(0, 0, column >= 0 ? 10 : 0, 10) }; var l = Ui.Text(name, 12, Skin.SubText); l.Margin = new Thickness(2, 0, 0, 4); f.Children.Add(l); f.Children.Add(box); if (column >= 0) Grid.SetColumn(f, column); to.Children.Add(f); }
            static string N(int n) => n > 0 ? n.ToString() : ""; var top = new Grid(); top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) }); top.ColumnDefinitions.Add(new ColumnDefinition());
            var art = Kit.ArtBox(P, 12, G.Album, 40); art.Width = art.Height = 150; art.HorizontalAlignment = HorizontalAlignment.Left; Kit.SetArt(art, tracks.Select(t => t.Art).Distinct().Count() == 1 ? first.Art : null, 320); var left = new StackPanel(); left.Children.Add(art);
            void Small(string text, Action act) { var b = new GlassButton(null, text) { MinHeight = 36, Width = 150, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) }; b.Click += act; left.Children.Add(b); }
            var note = Ui.Text("", 12, Skin.SubText, wrap: true); note.Margin = new Thickness(0, 6, 14, 0);
            Small("Choose a Cover…", async () => { if ((await Pick.Files(this, "Choose a cover", "Pictures", false, ".jpg", ".jpeg", ".png")).FirstOrDefault() is not { } f) return; try { var b = await File.ReadAllBytesAsync(f); if (b.Length > 15_000_000 || Ui.Decode(b, 64) is null) { note.Text = "This picture can't be used."; return; } cover = b; Kit.SetArt(art, null, 320, b); note.Text = "New cover"; } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { note.Text = "Couldn't read the picture."; } });
            Small("Remove the Cover", () => { cover = []; art.Child = Ui.Icon(G.Album, 40, P.SubText); note.Text = "The cover will be taken out of the file."; }); left.Children.Add(note); top.Children.Add(left);
            var right = new StackPanel(); Grid.SetColumn(right, 1); if (one) Field(right, "Title", t => t.Title); Field(right, "Artist", t => t.Artist); Field(right, "Album", t => t.Album); Field(right, "Album artist", t => t.AlbumArtist); Field(right, "Composer", t => t.Composer); Field(right, "Genre", t => t.Genre); var numbers = Columns(one ? [0, 0, 0] : [0, 0]); int c = 0; if (one) Field(numbers, "Track number", t => N(t.Number), c++); Field(numbers, "Disc", t => N(t.Disc), c++); Field(numbers, "Year", t => N(t.Year), c++); right.Children.Add(numbers); Field(right, "Comment", t => t.Comment); var long_ = boxes["Comment"].Box.Box; long_.AcceptsReturn = true; long_.TextWrapping = TextWrapping.Wrap; long_.MaxHeight = 110; top.Children.Add(right); s.Children.Add(top);
            if (one) { var n = Notes.Of(first.Path); var about = Ui.Text($"{SmartRules.Kind(first.Path)} · {QueueMath.Time(first.Duration)} · {Ui_Size(first.Size)} · played {n.Plays:N0} time{(n.Plays == 1 ? "" : "s")}\n{Short(first.Path)}", 12, Skin.SubText, wrap: true); about.Margin = new Thickness(0, 4, 0, 0); s.Children.Add(about); }
            var root = new DockPanel(); var head = SheetHost.Header(one ? "Edit Info" : $"Edit {Songs(tracks.Count)}", one ? "The changes are written into the song's file." : "Only what you change here is written, into all of these files."); DockPanel.SetDock(head, Dock.Top); root.Children.Add(head); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var ok = new GlassButton(null, "Save", accent: true); var foot = SheetHost.Buttons(no, ok); DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot); root.Children.Add(Kit.Scroller(s));
            ok.Click += () =>
            {
                string? T(string n) => boxes.TryGetValue(n, out var b) && b.Box.Text.Trim() is var x && x != b.Was ? x : null; int? I(string n) => T(n) is { } x ? x.Length == 0 ? 0 : int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v <= 9999 ? v : -1 : null; if (one && boxes["Title"].Box.Text.Trim().Length == 0) { note.Text = "The song needs a title."; return; }
                var e = new SongEdit { Title = T("Title"), Artist = T("Artist"), Album = T("Album"), AlbumArtist = T("Album artist"), Genre = T("Genre"), Composer = T("Composer"), Comment = T("Comment"), Number = I("Track number"), Disc = I("Disc"), Year = I("Year"), Art = cover }; if (e.Number == -1 || e.Disc == -1 || e.Year == -1) { note.Text = "Track, disc and year are numbers."; return; } done(e);
            };
            return root;
        }, 660);
        if (edit is { Any: true }) await WriteTags(tracks.Select(t => t.Path).ToList(), edit);
    }
    static string Ui_Size(long n) => n >= 1_000_000 ? $"{n / 1e6:0.0} MB" : $"{Math.Max(1, n / 1000):N0} KB";

    bool _writing;
    /// <summary>Writes the change into every file, one after the other, and offers to take it back.</summary>
    async Task WriteTags(IReadOnlyList<string> paths, SongEdit edit)
    {
        if (_writing) { Toast("Still writing the change before."); return; } _writing = true; var undo = new List<(string, SongEdit)>(); var failed = new List<string>(); int n = 0;
        try
        {
            foreach (var p in paths)
            {
                if (paths.Count > 3) SetSubtitle($"Writing {++n:N0} of {paths.Count:N0}…");
                try { undo.Add((p, await Task.Run(() => { var was = Before(p, edit); TagEdit.Write(p, edit); return was; }))); } catch (IOException e) { failed.Add($"“{Library.Find(p)?.Title ?? Path.GetFileName(p)}”: {e.Message}"); }
            }
            await Library.RereadAsync(undo.Select(u => u.Item1).ToList(), edit.Art is not null);
        }
        finally { _writing = false; if (!_closed) SetSubtitle(null); }
        if (_closed) return; Reshow(); if (failed.Count == 0) Toast(paths.Count == 1 ? "Saved" : $"Saved in {Songs(paths.Count)}", "Undo", async () => { foreach (var (p, was) in undo) try { await Task.Run(() => TagEdit.Write(p, was)); } catch (IOException e) { Toast("Couldn't take it back: " + e.Message); } await Library.RereadAsync(undo.Select(u => u.Item1).ToList(), edit.Art is not null); if (!_closed) Reshow(); });
        else { Toast(undo.Count > 0 ? $"Saved in {Songs(undo.Count)}, not in {failed.Count:N0}." : "Nothing was changed."); await Sheets.Confirm(undo.Count > 0 ? "Some songs couldn't be changed" : "Couldn't change it", string.Join("\n", failed.Take(8)) + (failed.Count > 8 ? $"\nand {failed.Count - 8:N0} more" : "") + "\n\nThese files are exactly as they were.", "OK", cancel: "Close"); }
    }
    /// <summary>What the file says now about everything the change touches.</summary>
    static SongEdit Before(string path, SongEdit e)
    {
        try { using var f = TagLib.File.Create(path); var t = f.Tag; return new() { Title = e.Title is null ? null : t.Title ?? "", Artist = e.Artist is null ? null : t.JoinedPerformers ?? "", Album = e.Album is null ? null : t.Album ?? "", AlbumArtist = e.AlbumArtist is null ? null : t.JoinedAlbumArtists ?? "", Genre = e.Genre is null ? null : t.JoinedGenres ?? "", Composer = e.Composer is null ? null : t.JoinedComposers ?? "", Comment = e.Comment is null ? null : MusicLibrary.CommentOf(f), Lyrics = e.Lyrics is null ? null : MusicLibrary.LoadLyrics(path) ?? "", Number = e.Number is null ? null : (int)t.Track, Disc = e.Disc is null ? null : (int)t.Disc, Year = e.Year is null ? null : (int)t.Year, Art = e.Art is null ? null : MusicLibrary.EmbeddedArt(path) ?? [] }; }
        catch (Exception x) when (x is not OutOfMemoryException) { throw new IOException(File.Exists(path) ? "its tags can't be read. It may be damaged" : "the file isn't there any more"); }
    }
    /// <summary>Shows the page, the player and Now Playing again after songs changed.</summary>
    void Reshow() { if (_picking) EndPick(false); if (_refreshSearch is { } r) r(); else KeepScroll(); _np.Invalidate(); _miniShown = null; OnTrack(); }

    public async void EditLyrics(string path)
    {
        if (Cue.IsPart(path)) { Toast("This is part of one file with the whole album, which can't keep lyrics for each song."); return; }
        if (Sheets.IsOpen) return; var beside = await Task.Run(() => MusicLibrary.LyricsFile(path)); var now = await Task.Run(() => MusicLibrary.LoadLyrics(path)) ?? ""; if (_closed || Sheets.IsOpen) return; var song = Library.Find(path);
        var text = await Sheets.Show<string>(done =>
        {
            var root = new DockPanel(); var head = SheetHost.Header("Lyrics", (song?.Title ?? Path.GetFileNameWithoutExtension(path)) + (beside is null ? ". They are saved in the song's file." : $". They are saved in “{Path.GetFileName(beside)}”.")); DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
            var box = new TextBox { Text = now.ReplaceLineEndings("\n"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = Skin.UiFont, FontSize = Skin.Fs(15), Height = 300, PlaceholderText = "Type or paste the words here", CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 9), VerticalContentAlignment = VerticalAlignment.Top }; AutomationProperties.SetName(box, "Lyrics text"); ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
            var tools = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) }; void B(string t, Action act) { var b = new GlassButton(null, t) { MinHeight = 36, Margin = new Thickness(0, 0, 8, 6) }; b.Click += act; tools.Children.Add(b); }
            B("Open a File…", async () => { if ((await Pick.Files(this, "Open lyrics", "Lyrics", false, ".lrc", ".txt")).FirstOrDefault() is { } f) try { box.Text = (await Task.Run(() => MusicLibrary.ReadText(f))).ReplaceLineEndings("\n"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("Couldn't read that file."); } });
            if (Words.Same(_player.Current ?? "", path)) { B("Play or Pause", _player.TogglePlay); B("Set This Line's Time", () => Stamp(box, _player.Position)); } B("Remove All Times", () => box.Text = string.Join('\n', (box.Text ?? "").Split('\n').Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"^(\s*\[\d+:\d+([.:]\d+)?\])+", ""))));
            var tip = Ui.Text(Words.Same(_player.Current ?? "", path) ? "To make the lines light up with the music: play the song, put the cursor in the first line and click “Set This Line's Time” whenever a line begins." : "Play this song first if you want to give the lines their times.", 12, Skin.SubText, wrap: true); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var ok = new GlassButton(null, "Save", accent: true); ok.Click += () => done(box.Text ?? "");
            var foot = SheetHost.Buttons(no, ok); DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot); var s = new StackPanel { Margin = new Thickness(0, 0, 14, 0) }; s.Children.Add(box); s.Children.Add(tools); s.Children.Add(tip); root.Children.Add(Kit.Scroller(s)); box.Loaded += (_, _) => box.Focus(); return root;
        }, 620);
        if (text is null || text.Trim() == now.ReplaceLineEndings("\n").Trim()) return; text = text.Trim();
        if (beside is null) { await WriteTags([path], new SongEdit { Lyrics = text }); return; }
        try { await Task.Run(() => { if (text.Length == 0) { Mac.Trash(beside, out _); return; } var to = File.ResolveLinkTarget(beside, true)?.FullName ?? beside; var t = to + ".new"; File.WriteAllText(t, text + "\n"); File.Move(t, to, true); }); Toast("Saved"); _np.Invalidate(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("Couldn't save the lyrics: " + e.Message); }
    }
    /// <summary>Puts the time at the start of the line with the cursor (replacing one that's there) and goes to the next line.</summary>
    static void Stamp(TextBox box, TimeSpan at)
    {
        var text = box.Text ?? ""; int caret = Math.Clamp(box.CaretIndex, 0, text.Length), from = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1, to = text.IndexOf('\n', from); if (to < 0) to = text.Length; var line = System.Text.RegularExpressions.Regex.Replace(text[from..to], @"^(\s*\[\d+:\d+([.:]\d+)?\])+", ""); line = string.Create(CultureInfo.InvariantCulture, $"[{(int)at.TotalMinutes:00}:{at.Seconds:00}.{at.Milliseconds / 10:00}]{line}");
        box.Text = text[..from] + line + text[to..]; box.CaretIndex = Math.Min(box.Text.Length, from + line.Length + 1); box.Focus();
    }

    async void TrashSongs(IReadOnlyList<string> paths)
    {
        // A song that is a part of a file goes only with all the others in it.
        var parts = paths.Where(Cue.IsPart).GroupBy(Cue.Real, StringComparer.OrdinalIgnoreCase).Where(g => Library.Tracks.Any(t => t.Cue is not null && Words.Same(Words.Key(Cue.Real(t.Path)), Words.Key(g.Key)) && !g.Contains(t.Path, StringComparer.OrdinalIgnoreCase))).SelectMany(g => g).ToHashSet();
        if (parts.Count > 0) { Toast("This is part of one file with the whole album. Choose all of the album's songs to move that file."); paths = paths.Where(p => !parts.Contains(p)).ToList(); if (paths.Count == 0) return; }
        if (Sheets.IsOpen || !await Sheets.Confirm(paths.Count == 1 ? $"Move “{Library.Find(paths[0])?.Title ?? Path.GetFileName(paths[0])}” to the Trash?" : $"Move {Songs(paths.Count)} to the Trash?", "The files leave your music folder and your playlists. You can get them back from the Trash.", "Move to Trash", danger: true)) return; await ToTrash(paths, null);
    }
    /// <summary>Moves files to the Trash; playlists get the song kept instead (<paramref name="instead"/>), or lose it.</summary>
    async Task ToTrash(IReadOnlyList<string> paths, Func<string, string?>? instead)
    {
        if (_player.Current is { } now && paths.Contains(now, StringComparer.OrdinalIgnoreCase)) _player.Pause(); var gone = await Task.Run(() => paths.GroupBy(Cue.Real).Where(g => Mac.Trash(g.Key, out _)).SelectMany(g => g).ToList()); if (_closed) return; var set = gone.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in Settings.Playlists.Where(p => p.Paths.Any(set.Contains))) pl.Paths = pl.Paths.Select(p => set.Contains(p) ? instead?.Invoke(p) : p).OfType<string>().ToList(); for (int i = _player.Queue.Count - 1; i >= 0; i--) if (i != _player.Index && set.Contains(_player.Queue[i].Path)) _player.RemoveAt(i);
        await Library.DropAsync(gone); SaveSoon(); if (_closed) return; Reshow(); Toast(gone.Count == paths.Count ? $"{Songs(gone.Count)} moved to the Trash" : $"{Songs(gone.Count)} moved to the Trash, {paths.Count - gone.Count:N0} couldn't be moved");
    }
}
