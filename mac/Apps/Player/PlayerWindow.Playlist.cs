using System.Text;
using Arctolite.Services;
using LibVLCSharp.Shared;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player's playlist: the playing order (the folder's files, or the files you opened) and your own
/// Up next queue, which always plays first. "Play next" / "Add to Up next" from the list, or when you drop or open
/// files while something plays. Drag the handle to reorder the queue; shuffle; save and open .m3u / .m3u8 playlists.
/// </summary>
public sealed partial class PlayerWindow
{
    readonly List<string> _upNext = new();

    /// <summary>Moves to the first file of your queue (adding it to the playing order). False when the queue is empty.</summary>
    bool TakeFromQueue()
    {
        while (_upNext.Count > 0)
        {
            var f = _upNext[0];
            _upNext.RemoveAt(0);
            if (!Links.There(f)) continue;
            int at = _list.FindIndex(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                at = _list.Count == 0 ? 0 : Math.Min(_index + 1, _list.Count);
                _list.Insert(at, f);
            }
            _index = at;
            return true;
        }
        return false;
    }

    /// <summary>Playlists (.m3u / .m3u8) become the files they list; everything else stays as it is.</summary>
    static List<string> ExpandPlaylists(IEnumerable<string> files)
    {
        var all = new List<string>();
        foreach (var f in files)
        {
            if (!PlayerEngine.IsPlaylist(f) || !File.Exists(f)) { all.Add(f); continue; }
            try { all.AddRange(ReadPlaylist(f)); }
            catch (Exception ex) { Log.Warn("Playlist: " + ex.Message); }
        }
        return all;
    }

    static IEnumerable<string> ReadPlaylist(string path)
    {
        var dir = Path.GetDirectoryName(path) ?? ""; var name = "";
        foreach (var raw in File.ReadLines(path, Encoding.UTF8).Take(20_000))
        {
            var line = raw.Trim().TrimStart('﻿');
            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase) && line.IndexOf(',') is > 0 and var comma) name = line[(comma + 1)..].Trim(); if (line.Length == 0 || line.StartsWith('#')) continue;
            string? file = null;
            if (path.EndsWith(".pls", StringComparison.OrdinalIgnoreCase)) { if (line.StartsWith("File", StringComparison.OrdinalIgnoreCase) && line.IndexOf('=') is > 0 and var eq) line = line[(eq + 1)..].Trim(); else continue; }
            if (Links.Is(line)) { if (name.Length > 0) Links.Named(line, name); name = ""; yield return line; continue; }
            if (Uri.TryCreate(line, UriKind.Absolute, out var u) && u.IsFile) file = u.LocalPath;
            else if (!line.Contains("://", StringComparison.Ordinal))
            {
                try { file = Path.GetFullPath(Path.IsPathRooted(line) ? line : Path.Combine(dir, line)); } catch { }
            }
            if (file is not null && PlayerEngine.IsMedia(file)) yield return file;
        }
    }

    /// <summary>Dropped or opened while something plays: play now, play next, or add to Up next.</summary>
    async Task OpenOrQueue(IReadOnlyList<string> files)
    {
        var media = ExpandPlaylists(files.SelectMany(f => !Links.Is(f) && Directory.Exists(f) ? InFolder(f) : [f])).Where(f => Links.There(f) && !PlayerEngine.IsSubtitle(f)).ToList();
        bool busy = _mp is not null && _list.Count > 0 && _mp.State is VLCState.Playing or VLCState.Paused or VLCState.Buffering or VLCState.Opening;
        if (media.Count == 0 || !busy || HomeShown) { Open(files); return; }
        string what = media.Count == 1 ? Links.Name(media[0]) : $"{media.Count} files";
        int choice = await Sheets.Pick(what, new[] { (Glyph.Play, "Play now"), ("\uE893", "Play next"), (Glyph.Add, "Add to Up next") });
        switch (choice)
        {
            case 0: Open(files); break;
            case 1: _upNext.InsertRange(0, media); Flash(media.Count == 1 ? "Plays next" : $"{media.Count} play next"); UpdateNextButton(); break;
            case 2: _upNext.AddRange(media); Flash(media.Count == 1 ? "Added to Up next" : $"{media.Count} added to Up next"); UpdateNextButton(); break;
        }
    }

    void UpdateNextButton() => _next.Opacity = _list.Count > 1 || _upNext.Count > 0 ? 1 : 0.45;

    void UpdateListText()
    {
        if (_list.Count == 0) return;
        _sub.Text = _list.Count > 1 ? $"{_index + 1} of {_list.Count} · {(IsLink ? new Uri(_list[_index]).Host : Path.GetFileName(Path.GetDirectoryName(_list[_index])))}" : "";
        _sub.IsVisible = _sub.Text.Length > 0;
        UpdateNextButton();
    }

    void Shuffle()
    {
        if (_list.Count < 2) return;
        var current = _list[_index];
        var rest = _list.Where((_, i) => i != _index).OrderBy(_ => Random.Shared.Next()).ToList();
        _list.Clear();
        _list.Add(current);
        _list.AddRange(rest);
        _index = 0;
        UpdateListText();
        Flash("Shuffled");
    }

    async void SavePlaylist()
    {
        var items = _list.Concat(_upNext.Where(q => !_list.Contains(q, StringComparer.OrdinalIgnoreCase))).ToList();
        if (items.Count == 0) { Flash("Nothing to save"); return; }
        if (await Pick.Save(this, "Save playlist", "Playlist.m3u8", "m3u8", "m3u") is not { } to) return;
        try
        {
            var sb = new StringBuilder("#EXTM3U\n");
            foreach (var f in items) sb.Append("#EXTINF:-1,").Append(Links.Name(f)).Append('\n').Append(f).Append('\n');
            File.WriteAllText(to, sb.ToString(), new UTF8Encoding(false));
            Flash("Playlist saved");
        }
        catch (Exception ex) { Log.Warn("Save playlist: " + ex.Message); Flash("Couldn't save the playlist"); }
    }

    async void OpenPlaylistDialog()
    {
        var picked = await Pick.Files(this, "Open a playlist", "Playlists", many: false, "m3u", "m3u8", "pls");
        if (picked.Count == 0) return;
        var files = ExpandPlaylists(picked).Where(Links.There).ToList();
        if (files.Count == 0) { Flash("No videos or songs found in that playlist"); return; }
        _pendingSubs.Clear(); _pendingSounds.Clear();
        _list.Clear();
        _list.AddRange(files);
        _index = 0;
        _openedAt = Environment.TickCount64; _errorsInARow = 0;
        Load();
    }

    // ───────── the Playlist sheet ─────────

    async Task ShowPlaylist()
    {
        CloseMenu();
        await Sheets.Show<bool?>(done =>
        {
            var page = new StackPanel { Margin = new Thickness(8, 0, 18, 6) };
            var header = SheetHost.Header("Playlist");
            page.Children.Add(header);
            var tools = new WrapPanel();
            GlassButton Tool(string glyph, string text, Action act)
            {
                var b = new GlassButton(glyph, text) { Margin = new Thickness(0, 0, 8, 8) };
                b.Click += act;
                tools.Children.Add(b);
                return b;
            }
            var queuePanel = new StackPanel();
            var listPanel = new StackPanel();
            Action render = null!;
            Tool("\uE8B1", "Shuffle", () => { Shuffle(); render(); });
            Tool("sf:textformat.abc", "Sort by name", () => { if (_list.Count < 2) return; var now = _list[_index]; _list.Sort((a, b) => NaturalOrder.Compare(Links.Name(a), Links.Name(b))); _index = _list.IndexOf(now); UpdateListText(); render(); });
            var repeat = Tool("\uE8EE", RepeatWords(), () => { }); repeat.Click += () => { CycleLoop(); repeat.Text = RepeatWords(); }; string RepeatWords() => "Repeat: " + _s.Loop switch { Arctolite.Core.Settings.PlayerLoop.One => "this one", Arctolite.Core.Settings.PlayerLoop.Folder => "all", _ => "off" };
            Tool("\uE74E", "Save…", SavePlaylist);
            Tool("\uE8E5", "Open playlist…", () => { done(true); OpenPlaylistDialog(); });
            Tool(Glyph.Add, "Add files…", () => { done(true); AddFilesDialog(); });
            page.Children.Add(tools);

            var qTitle = Ui.Text("Up next", 14, Skin.Text, FontWeights.SemiBold);
            qTitle.Margin = new Thickness(0, 12, 0, 4);
            page.Children.Add(qTitle);
            page.Children.Add(queuePanel);
            var lTitle = Ui.Text("Playing order", 14, Skin.Text, FontWeights.SemiBold);
            lTitle.Margin = new Thickness(0, 16, 0, 4);
            page.Children.Add(lTitle);
            page.Children.Add(listPanel);

            render = () =>
            {
                ((TextBlock)header.Children[0]).Text = $"Playlist · {_list.Count} file{(_list.Count == 1 ? "" : "s")}";
                queuePanel.Children.Clear();
                if (_upNext.Count == 0)
                    queuePanel.Children.Add(Ui.Text("Nothing queued. Choose “Play next” or “Add” on a file below, or drop files on the player.", 12.5, Skin.SubText, wrap: true));
                for (int i = 0; i < _upNext.Count; i++) queuePanel.Children.Add(QueueRow(i, queuePanel, render));
                if (_upNext.Count > 1)
                {
                    var clear = new GlassButton(Glyph.Delete, "Clear Up next") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
                    clear.Click += () => { _upNext.Clear(); UpdateNextButton(); render(); };
                    queuePanel.Children.Add(clear);
                }
                listPanel.Children.Clear();
                for (int i = 0; i < _list.Count && i < 2000; i++) listPanel.Children.Add(ListRow(i, listPanel, () => { done(true); }, render));
            };
            render();

            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            var dock = new DockPanel();
            var buttons = SheetHost.Buttons(ok);
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            var scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            dock.Children.Add(scroll);
            // Start with the playing file in view.
            scroll.Loaded += (_, _) =>
            {
                if (_index >= 0 && _index < listPanel.Children.Count && listPanel.Children[_index] is FrameworkElement row)
                    try { row.BringIntoView(); } catch { }
            };
            return dock;
        }, 640);
        ShowControls();
    }

    async void AddFilesDialog()
    {
        var media = ExpandPlaylists(await Pick.Files(this, "Add to Up next", "Videos and music", many: true, PlayerEngine.Pickable)).Where(f => File.Exists(f) && PlayerEngine.IsMedia(f)).ToList();
        if (media.Count == 0) return;
        if (_list.Count == 0) { Open(media); return; }
        _upNext.AddRange(media);
        UpdateNextButton();
        Flash(media.Count == 1 ? "Added to Up next" : $"{media.Count} added to Up next");
    }

    static TextBlock RowName(string path, bool current)
    {
        var t = Ui.Text(Links.Name(path), 15, current ? Skin.AccentInk : Skin.Text, current ? FontWeights.SemiBold : FontWeights.Normal);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        t.VerticalAlignment = VerticalAlignment.Center;
        return t;
    }

    static GlassButton RowButton(string glyph, string name, Action act, double size = 36)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: 13) { Width = size, Height = size, MinWidth = size, MinHeight = size, Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    /// <summary>A file in the playing order: click to play it; Play next; Add to Up next.</summary>
    FrameworkElement ListRow(int i, Panel panel, Action closeSheet, Action render)
    {
        var path = _list[i];
        bool current = i == _index;
        var row = new DockPanel { MinHeight = 38, Margin = new Thickness(0, 0, 0, 4) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (!current)
        {
            actions.Children.Add(RowButton("\uE893", "Play next", () => { _upNext.Insert(0, path); UpdateNextButton(); Flash("Plays next"); render(); }));
            actions.Children.Add(RowButton(Glyph.Add, "Add to Up next", () => { _upNext.Add(path); UpdateNextButton(); Flash("Added to Up next"); render(); }));
        }
        if (!current) actions.Children.Add(RowButton(Glyph.Close, "Take off the list", () => { if (i < _list.Count && _list[i] == path) { _list.RemoveAt(i); if (i < _index) _index--; } UpdateListText(); render(); }));
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        if (_list.Count > 1) { var grip = DragRows.Handle(panel, row, i, Math.Min(_list.Count, 2000), MoveInList, Skin.SubText); DockPanel.SetDock(grip, Dock.Left); row.Children.Add(grip); }
        void MoveInList(int from, int to) { if (from < 0 || from >= _list.Count) return; var now = _list[_index]; var item = _list[from]; _list.RemoveAt(from); _list.Insert(Math.Clamp(to, 0, _list.Count), item); _index = Math.Max(0, _list.IndexOf(now)); UpdateListText(); render(); }
        var play = new GlassButton(current ? Glyph.Play : null, null) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 36, Padding = new Thickness(12, 0, 12, 0) };
        play.SetRest(current ? Skin.GlassFill : Brushes.Transparent);
        var name = RowName(path, current);
        if (play.Child is StackPanel content) { name.Margin = new Thickness(current ? 10 : 0, 0, 0, 0); content.Children.Add(name); }
        AutomationProperties.SetName(play, (current ? "Playing: " : "Play ") + name.Text);
        play.Click += () =>
        {
            if (current) return;
            _index = i;
            closeSheet();
            Load();
        };
        row.Children.Add(play);
        return row;
    }

    /// <summary>A queued file: drag the handle to reorder, click ✕ to remove.</summary>
    FrameworkElement QueueRow(int i, StackPanel panel, Action render)
    {
        var path = _upNext[i];
        var row = new DockPanel { MinHeight = 38, Margin = new Thickness(0, 0, 0, 4), Background = Brushes.Transparent };
        var move = new TranslateTransform();
        row.RenderTransform = move;
        var grip = new Border { Width = 34, Height = 34, Background = Brushes.Transparent, Cursor = Cursors.SizeNS, Child = Ui.Icon("\uE700", 18, Skin.SubText) };
        ((TextBlock)grip.Child).HorizontalAlignment = HorizontalAlignment.Center;
        ((TextBlock)grip.Child).VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(grip, "Drag to reorder");
        DockPanel.SetDock(grip, Dock.Left);
        row.Children.Add(grip);
        var remove = RowButton(Glyph.Close, "Remove from Up next", () => { if (i < _upNext.Count) _upNext.RemoveAt(i); UpdateNextButton(); render(); });
        DockPanel.SetDock(remove, Dock.Right);
        row.Children.Add(remove);
        var name = RowName(path, false);
        name.Margin = new Thickness(6, 0, 0, 0);
        row.Children.Add(name);

        // Dragging: the row follows the pointer; on release it moves to the slot it was dropped on.
        double startY = 0, rowH = 56;
        bool dragging = false;
        void Begin() { dragging = true; rowH = Math.Max(40, row.ActualHeight + 4); row.ZIndex = 10; row.Opacity = 0.9; }
        void MoveTo(double dy) { if (dragging) move.Y = dy; }
        void End(double dy)
        {
            if (!dragging) return;
            dragging = false;
            move.Y = 0;
            row.Opacity = 1;
            row.ZIndex = 0;
            int to = Math.Clamp(i + (int)Math.Round(dy / rowH), 0, _upNext.Count - 1);
            if (to != i && i < _upNext.Count) { var item = _upNext[i]; _upNext.RemoveAt(i); _upNext.Insert(to, item); }
            render();
        }
        UI.Touch.SetDrags(grip, true); grip.PointerPressed += (_, e) => { if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return; e.Handled = true; startY = e.GetPosition(panel).Y; Begin(); e.Pointer.Capture(grip); };
        grip.PointerMoved += (_, e) => MoveTo(e.GetPosition(panel).Y - startY);
        grip.PointerReleased += (_, e) => End(e.GetPosition(panel).Y - startY);
        grip.PointerCaptureLost += (_, _) => End(move.Y); // taken away (another window)
        return row;
    }
}
