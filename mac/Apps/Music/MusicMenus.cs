using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>The menus, the playlist sheets, the sleep timer, the equalizer and the settings.</summary>
public sealed partial class MusicWindow
{
    void ShowMore() => ShowMenu(new List<MenuItemSpec>
    {
        new(G.Open, "Open Songs…", OpenFiles, Hint: "⌘O"),
        new("sf:folder.badge.plus", "Add a Folder to the Library…", AddFolder),
        new(G.Refresh, "Rescan the Library", () => Rescan(quiet: false)),
        new("-", "-", null),
        new(G.Add, "New Playlist…", () => NewPlaylist(null), Hint: "⌘N"),
        new("sf:gearshape", "New Smart Playlist…", () => EditSmart(null)),
        new(G.Import, "Import a Playlist (.m3u8)…", ImportPlaylist),
        new("sf:square.and.arrow.down.on.square", "Import from Apple Music…", ImportApple),
        new("sf:doc.on.doc", "Find Duplicates", ShowDuplicates),
        new("-", "-", null),
        new("sf:pip", "Small Window", () => SetSmall(true), Hint: "⇧⌘M"),
        new("sf:hifispeaker", OutputLabel, ShowOutputs),
        new("sf:slider.vertical.3", "Equalizer…", ShowEqualizer),
        new("sf:moon.zzz", SleepLabel, ShowSleepTimer),
        new("-", "-", null),
        new(G.Settings, "Settings…", ShowSettings, Hint: "⌘,"),
    }, _more);

    /// <summary>The menu for one song (right-click or its "…" button).</summary>
    public void SongMenu(string path, Control? anchor, bool nowPlaying = false, Action<List<MenuItemSpec>>? extra = null)
    {
        var t = Library.Find(path);
        var one = new[] { path };
        var items = new List<MenuItemSpec>();
        if (!nowPlaying)
        {
            items.Add(new(G.Play, "Play", () => _player.PlayList(one, 0)));
            items.Add(new(G.Next, "Play Next", () => { _player.PlayNext(one); Toast("Plays next"); }));
            items.Add(new(G.Queue, "Add to Queue", () => { _player.AddToQueue(one); Toast("Added to the queue"); }));
        }
        items.Add(new(G.Add, "Add to a Playlist…", () => AddToPlaylist(one)));
        if (t is not null)
        {
            items.Add(new(G.Album, "Go to Album", () => { if (Library.FindAlbum(t.AlbumKey) is { } al) ShowAlbum(al); }));
            items.Add(new(G.Artist, "Go to Artist", () => ShowArtist(MusicLibrary.ArtistOf(t))));
        }
        var note = Notes.Of(path); items.Add(new(note.Favourite ? "sf:heart.slash" : "sf:heart", note.Favourite ? "Not a Favourite Any More" : "Favourite", () => SetFavourite(one, !note.Favourite))); items.Add(new("sf:star", "Rating: " + (note.Stars == 0 ? "none" : new string('★', note.Stars)), () => RateMenu(one, anchor)));
        items.Add(new("sf:pencil", "Edit Info and Cover…", () => EditInfo(one))); items.Add(new(G.Lyrics, "Edit Lyrics…", () => EditLyrics(path)));
        items.Add(new(G.Folder, "Show in Finder", () => Mac.Reveal(Cue.Real(path))));
        if (nowPlaying)
        {
            items.Add(new("-", "-", null));
            items.Add(new("sf:hifispeaker", OutputLabel, ShowOutputs));
            items.Add(new("sf:slider.vertical.3", "Equalizer…", ShowEqualizer));
            items.Add(new("sf:moon.zzz", SleepLabel, ShowSleepTimer));
        }
        if (!nowPlaying) items.Add(new("sf:checkmark.circle", "Select", () => Pick_(path)));
        extra?.Invoke(items);
        if (!nowPlaying) items.Add(new(G.Delete, "Move the File to the Trash…", () => TrashSongs(one), Danger: true));
        ShowMenu(items, anchor, t?.Title ?? Path.GetFileNameWithoutExtension(path));
    }

    void AlbumMenu(Album a, Control? anchor)
    {
        var paths = a.Tracks.Select(t => t.Path).ToList();
        ShowMenu(new List<MenuItemSpec>
        {
            new(G.Play, "Play", () => PlayPaths(paths, 0)),
            new(G.Shuffle, "Shuffle", () => PlayPaths(paths, -1)),
            new(G.Next, "Play Next", () => { _player.PlayNext(paths); Toast("Plays next"); }),
            new(G.Queue, "Add to Queue", () => { _player.AddToQueue(paths); Toast("Added to the queue"); }),
            new(G.Add, "Add to a Playlist…", () => AddToPlaylist(paths)),
            new("sf:heart", "Favourite", () => SetFavourite(paths, true)),
            new("sf:pencil", "Edit Info and Cover…", () => EditInfo(paths)),
            new(G.Artist, "Go to Artist", () => ShowArtist(a.Artist), Enabled: a.Artist != "Various Artists"),
            new(G.Folder, "Show in Finder", () => Mac.Reveal(Cue.Real(paths[0]))),
        }, anchor, a.Title);
    }

    // ───────── playlists ─────────

    void PlaylistMenu(Playlist pl, Control? anchor)
    {
        ShowMenu(new List<MenuItemSpec>
        {
            new(G.Play, "Play", () => PlayPaths(Playable(pl), 0)),
            new(G.Next, "Play Next", () => { _player.PlayNext(Playable(pl)); Toast("Plays next"); }),
            new(G.Queue, "Add to Queue", () => { _player.AddToQueue(Playable(pl)); Toast("Added to the queue"); }),
            pl.Smart is null ? new("sf:arrow.up.arrow.down", "Sort…", () => SortPlaylist(pl, anchor), Enabled: pl.Paths.Count > 1) : new("sf:gearshape", "Change the Rules…", () => EditSmart(pl)),
            new(G.Copy, pl.Smart is null ? "Duplicate" : "Copy as an Ordinary Playlist", () => { var c = new Playlist { Name = pl.Name + " copy", Paths = PathsOf(pl).ToList(), Folder = pl.Folder }; Settings.Playlists.Add(c); SaveSoon(); Toast($"Made “{c.Name}”"); if (_stack.Count == 1) RebuildPage(); }),
            new(G.Folder, "Move to a Folder…", () => MoveToFolder(pl)),
            new(G.Rename, "Rename…", async () =>
            {
                var name = await Sheets.Prompt("Rename Playlist", "Name", pl.Name);
                if (string.IsNullOrWhiteSpace(name)) return;
                pl.Name = name.Trim();
                SaveSoon();
                if (_stack.Count > 1) _stack[^1] = (pl.Name, () => BuildPlaylist(pl));
                RebuildPage();
            }),
            new(G.Share, "Export as .m3u8…", () => ExportPlaylist(pl)),
            new(G.Delete, "Delete Playlist", async () =>
            {
                if (!await Sheets.Confirm("Delete “" + pl.Name + "”?", "The songs stay in your library.", "Delete", danger: true)) return;
                Settings.Playlists.Remove(pl);
                SaveSoon();
                ShowRoot();
            }, Danger: true),
        }, anchor, pl.Name);
    }

    async void AddToPlaylist(IReadOnlyList<string> paths)
    {
        var lists = Settings.Playlists.Where(l => l.Smart is null).ToList();
        var options = new List<(string, string)> { (G.Add, "New Playlist…") };
        options.AddRange(lists.Select(l => (G.List, l.Folder.Length > 0 ? $"{l.Folder} › {l.Name}" : l.Name)));
        int pick = await Sheets.Pick("Add to a Playlist", options, paths.Count == 1 ? null : Songs(paths.Count));
        if (pick < 0) return;
        if (pick == 0) { NewPlaylist(paths); return; }
        var pl = lists[pick - 1];
        pl.Paths.AddRange(paths);
        SaveSoon();
        Toast($"Added to “{pl.Name}”");
    }

    async void NewPlaylist(IReadOnlyList<string>? paths, string folder = "")
    {
        var name = await Sheets.Prompt("New Playlist", "Name", "My Playlist", "Create");
        if (string.IsNullOrWhiteSpace(name)) return;
        var pl = new Playlist { Name = name.Trim(), Folder = folder };
        if (paths is not null) pl.Paths.AddRange(paths);
        Settings.Playlists.Add(pl);
        SaveSoon();
        if (paths is null) ShowPlaylist(pl);
        else Toast($"Added to “{pl.Name}”");
    }

    async void ImportPlaylist()
    {
        foreach (var f in await Pick.Files(this, "Import a playlist", "Playlists", true, ".m3u8", ".m3u")) await ImportPlaylistFile(f, play: false);
    }

    async Task ImportPlaylistFile(string file, bool play)
    {
        try
        {
            var text = await File.ReadAllTextAsync(file);
            var entries = M3u.Parse(text, Path.GetDirectoryName(file) ?? "");
            var existing = await Task.Run(() => entries.Where(e => File.Exists(e.Path) || Cue.IsPart(e.Path) && File.Exists(Cue.Real(e.Path))).Select(e => e.Path).ToList());
            if (existing.Count == 0) { Toast("None of the songs in this playlist were found."); return; }
            await Library.AddFilesAsync(existing.Where(p => Library.Find(p) is null).ToList()); existing = existing.Where(Cue.Exists).ToList();
            var pl = new Playlist { Name = Path.GetFileNameWithoutExtension(file), Paths = existing };
            Settings.Playlists.Add(pl);
            SaveSoon();
            Toast(existing.Count == entries.Count ? $"Imported “{pl.Name}” ({Songs(existing.Count)})" : $"Imported “{pl.Name}”: {existing.Count:N0} of {Songs(entries.Count)} found");
            if (play) _player.PlayList(existing, 0);
            if (!_searchTab && Settings.Section == 4 && _stack.Count == 1) RebuildPage();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { Toast("Couldn't import the playlist: " + ex.Message); }
    }

    async void ExportPlaylist(Playlist pl)
    {
        // The Mac's save window asks before replacing a file.
        if (await Pick.Save(this, "Export playlist", string.Concat(pl.Name.Split('/', ':')) + ".m3u8", ".m3u8") is not { } to) return;
        try
        {
            var text = M3u.Write(PathsOf(pl).Select(p => Library.Find(p) is { } t ? new M3uEntry(p, $"{t.ShownArtist} - {t.Title}", t.Duration.TotalSeconds) : new M3uEntry(p, null, null)));
            await File.WriteAllTextAsync(to, text, new System.Text.UTF8Encoding(false));
            Toast("Exported “" + Path.GetFileName(to) + "”", "Show in Finder", () => Mac.Reveal(to));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast("Couldn't export: " + ex.Message); }
    }

    // ───────── sleep timer ─────────

    string SleepLabel => _player.SleepAt is { } at ? "Sleep Timer: " + at.ToShortTimeString() : _player.SleepAfterSong ? "Sleep Timer: after this song" : "Sleep Timer…";

    async void ShowSleepTimer()
    {
        if (Sheets.IsOpen) return;
        int[] minutes = [15, 30, 45, 60, 90];
        var options = minutes.Select(m => (G.Clock, $"In {m} minutes")).ToList();
        options.Add((G.Note, "At the end of this song"));
        bool on = _player.SleepAt is not null || _player.SleepAfterSong;
        if (on) options.Add((G.Close, "Turn the sleep timer off"));
        int pick = await Sheets.Pick("Sleep Timer", options, on ? _player.SleepAt is { } at ? $"The music fades out at {at.ToShortTimeString()}." : "The music stops after this song." : "The music fades out and pauses.");
        if (pick < 0) return;
        if (pick < minutes.Length) { _player.SleepIn(TimeSpan.FromMinutes(minutes[pick])); Toast($"The music fades out at {_player.SleepAt?.ToShortTimeString()}"); }
        else if (pick == minutes.Length) { _player.SleepIn(null, afterSong: true); Toast("The music stops after this song"); }
        else { _player.SleepIn(null); Toast("Sleep timer off"); }
    }

    // ───────── equalizer ─────────

    static readonly (string Name, double[] Gains)[] Presets =
    [
        ("Flat", [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), ("Bass Boost", [6, 5, 4, 2, 0, 0, 0, 0, 0, 0]), ("Treble Boost", [0, 0, 0, 0, 0, 1, 2, 4, 5, 6]), ("Vocal", [-2, -2, -1, 1, 3, 4, 3, 2, 0, -1]),
        ("Rock", [5, 4, 2, 0, -1, 0, 2, 3, 4, 4]), ("Pop", [-1, 0, 2, 3, 4, 3, 1, 0, 0, -1]), ("Electronic", [5, 4, 1, 0, -2, 1, 0, 1, 4, 5]), ("Jazz", [4, 3, 1, 2, -1, -1, 0, 1, 3, 4]), ("Classical", [4, 3, 2, 1, -1, -1, 0, 2, 3, 3]),
    ];

    async void ShowEqualizer()
    {
        if (Sheets.IsOpen) return;
        await Sheets.Show<bool?>(done =>
        {
            var root = new DockPanel();
            var s = new StackPanel { Margin = new Thickness(6, 0, 18, 6) };
            var sliders = new List<GlassSlider>(); var values = new List<TextBlock>(); ToggleSwitch? sw = null; ChoiceChips? chips = null; bool filling = false;
            static string Db(double v) => Math.Abs(v) < 0.05 ? "0 dB" : $"{(v > 0 ? "+" : "−")}{Math.Abs(v):0.#} dB";
            void Apply() { _player.SetEqualizer(Settings.Equalizer, Settings.Bands); SaveSoon(); }
            int Match() => Array.FindIndex(Presets, p => p.Gains.SequenceEqual(Settings.Bands));
            void TurnOn() { if (Settings.Equalizer) return; Settings.Equalizer = true; sw!.IsOn = true; }
            s.Children.Add(SwitchRow("Equalizer", "", Settings.Equalizer, v => { Settings.Equalizer = v; Apply(); }));
            sw = ((Panel)s.Children[0]).Children.OfType<ToggleSwitch>().First();
            chips = new ChoiceChips(Presets.Select(p => p.Name).ToList(), Match()) { Margin = new Thickness(0, 8, 0, 8) };
            chips.SelectionChanged += i => { filling = true; Settings.Bands = Presets[i].Gains.ToArray(); for (int b = 0; b < 10; b++) { sliders[b].Value = Settings.Bands[b]; values[b].Text = Db(Settings.Bands[b]); } filling = false; TurnOn(); Apply(); };
            s.Children.Add(chips);
            for (int b = 0; b < 10; b++)
            {
                int n = b; double hz = AudioOut.Bands[b]; var name = hz >= 1000 ? $"{hz / 1000:0} kHz" : $"{hz:0} Hz";
                var row = Columns(64, 0, 64); row.Height = 32;
                row.Children.Add(Ui.Text(name, 13, Skin.SubText));
                var sl = new GlassSlider(-12, 12, Settings.Bands[b], 0.5); Grid.SetColumn(sl, 1); row.Children.Add(sl); sliders.Add(sl); AutomationProperties.SetName(sl, name);
                var v = Ui.Text(Db(Settings.Bands[b]), 13); v.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(v, 2); row.Children.Add(v); values.Add(v);
                sl.ValueChanged += x => { if (filling) return; Settings.Bands[n] = x; v.Text = Db(x); TurnOn(); chips!.Select(Match(), false); Apply(); };
                s.Children.Add(row);
            }
            var head = SheetHost.Header("Equalizer"); DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
            var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); var foot = SheetHost.Buttons(ok); DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot);
            root.Children.Add(Kit.Scroller(s));
            return root;
        }, 560);
    }

    // ───────── settings ─────────

    public async void ShowSettings()
    {
        if (Sheets.IsOpen) return;
        var before = string.Join('\n', MusicLibrary.Roots(Settings));
        await SettingsSheet(Settings.Look, l => { Settings.Look = l; SaveSoon(); }, s =>
        {
            s.Children.Add(SettingsCaption("Library folders"));
            s.Children.Add(SwitchRow("Your Music folder", "Songs you have in the Music app are found here too. They are never changed unless you edit a song yourself.", Settings.IncludeMusicFolder, on => { Settings.IncludeMusicFolder = on; SaveSoon(); }));
            var folders = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            void Fill()
            {
                folders.Children.Clear();
                foreach (var f in Settings.Folders.ToList())
                {
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                    var remove = new GlassButton(G.Close, null, glyphSize: 12) { Width = 36, Height = 36, MinWidth = 36, MinHeight = 36 };
                    AutomationProperties.SetName(remove, "Remove " + Path.GetFileName(f)); remove.ToolTip = "Take this folder out of the library (nothing is deleted)";
                    remove.Click += () => { Settings.Folders.Remove(f); SaveSoon(); Fill(); };
                    DockPanel.SetDock(remove, Dock.Right);
                    row.Children.Add(remove);
                    var t = Ui.Text(Short(f), 13);
                    t.ToolTip = f;
                    row.Children.Add(t);
                    folders.Children.Add(row);
                }
            }
            Fill();
            s.Children.Add(folders);
            var add = new GlassButton(G.Folder, "Add a Folder…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
            add.Click += async () => { if (await Pick.Folder(this, "Add a folder of music") is { } f) { AddFolderPath(f); Fill(); } };
            s.Children.Add(add);
            PlaybackSettings(s);
            s.Children.Add(SettingsCaption("Lyrics"));
            s.Children.Add(SwitchRow("Open Now Playing with lyrics", "Lyrics come from a .lrc file with the same name as the song (synced, highlighted as it plays) or from the song's own tags.", Settings.AutoLyrics, on => { Settings.AutoLyrics = on; SaveSoon(); }));
        });
        if (!_closed && before != string.Join('\n', MusicLibrary.Roots(Settings))) Rescan(quiet: false);
    }
    static string Short(string path) { var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); return path.StartsWith(home + "/") ? "~" + path[home.Length..] : path; }
}
