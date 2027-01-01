namespace Arctolite.UI.Apps.Music;

/// <summary>Folders for playlists: one level, by name. Taking a folder away never takes its playlists.</summary>
public sealed partial class MusicWindow
{
    bool InFolder(Playlist l) => l.Folder.Length > 0 && Settings.PlaylistFolders.Contains(l.Folder);
    List<Playlist> InFolder(string name) => Settings.Playlists.Where(l => l.Folder == name).ToList();
    void ShowFolder(string name) => Push(name, () => BuildFolder(name));

    Control BuildFolder(string name)
    {
        var lists = InFolder(name); _page = null; var songs = lists.SelectMany(PathsOf).Distinct(StringComparer.OrdinalIgnoreCase).Where(Cue.Exists).ToList(); var tools = PlayButtons(() => songs, $"{lists.Count:N0} playlist{(lists.Count == 1 ? "" : "s")}, {Songs(songs.Count)}"); var row = (WrapPanel)tools.Children[0];
        void Add(string glyph, string text, Action<GlassButton> act) { GlassButton? b = null; b = Kit.Pill(P, glyph, text, Skin.Accent, () => act(b!)); b.Margin = new Thickness(0, 0, 12, 8); row.Children.Add(b); } Add(G.Add, "New Playlist", _ => NewPlaylist(null, name)); Add("sf:pencil", "Edit Folder", b => FolderMenu(name, b));
        if (lists.Count == 0) tools.Children.Add(Text("This folder is empty. Make a playlist here, or choose “Move to a Folder” in a playlist's menu.", 14, sub: true, wrap: true));
        var list = List(tools); _liveList = list; list.Set(lists.Count, i => { var l = lists[i]; return ListRow(l.Smart is null ? G.List : "sf:gearshape", l.Name, Songs(PathsOf(l).Count), () => ShowPlaylist(l), () => PlaylistMenu(l, null)); }, _ => 58); return list;
    }

    /// <summary>Asks for a new folder's name; <paramref name="first"/> goes into it.</summary>
    async void NewFolder(Playlist? first)
    {
        if (await FolderName("New Folder", "My Folder", "Create", null) is not { } n) return; Settings.PlaylistFolders.Add(n); SortFolders(); if (first is not null) first.Folder = n; SaveSoon(); RebuildPage(); Toast(first is null ? $"Made “{n}”" : $"“{first.Name}” is in “{n}” now");
    }
    async Task<string?> FolderName(string title, string now, string ok, string? own)
    {
        var n = (await Sheets.Prompt(title, "Name", now, ok))?.Trim(); if (string.IsNullOrEmpty(n) || n == own) return null; if (Settings.PlaylistFolders.Any(f => f != own && Words.Same(f, n))) { Toast($"There is a folder called “{n}” already."); return null; } return n;
    }
    void SortFolders() => Settings.PlaylistFolders.Sort((a, b) => string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase));

    async void MoveToFolder(Playlist pl)
    {
        var all = Settings.PlaylistFolders.ToList(); var options = new List<(string, string)> { (G.Add, "New Folder…") }; options.AddRange(all.Select(f => (f == pl.Folder ? Glyph.Check : G.Folder, f))); if (InFolder(pl)) options.Add((G.Close, "No Folder"));
        int i = await Sheets.Pick("Move to a Folder", options, pl.Name); if (i < 0) return; if (i == 0) { NewFolder(pl); return; } pl.Folder = i <= all.Count ? all[i - 1] : ""; SaveSoon(); RebuildPage(); Toast(pl.Folder.Length > 0 ? $"“{pl.Name}” is in “{pl.Folder}” now" : $"“{pl.Name}” is in no folder now");
    }

    void FolderMenu(string name, Control? anchor)
    {
        var paths = InFolder(name).SelectMany(PathsOf).Distinct(StringComparer.OrdinalIgnoreCase).Where(Cue.Exists).ToList();
        ShowMenu(new List<MenuItemSpec>
        {
            new(G.Play, "Play", () => PlayPaths(paths, 0), Enabled: paths.Count > 0), new(G.Shuffle, "Shuffle", () => PlayPaths(paths, -1), Enabled: paths.Count > 0), new(G.Add, "New Playlist in Here…", () => NewPlaylist(null, name)),
            new(G.Rename, "Rename Folder…", async () =>
            {
                if (await FolderName("Rename Folder", name, "OK", name) is not { } n) return; foreach (var l in InFolder(name)) l.Folder = n; Settings.PlaylistFolders.Remove(name); Settings.PlaylistFolders.Add(n); SortFolders(); SaveSoon(); if (_stack.Count > 1) _stack[^1] = (n, () => BuildFolder(n)); RebuildPage();
            }),
            new(G.Delete, "Remove Folder", () =>
            {
                var had = InFolder(name); foreach (var l in had) l.Folder = ""; Settings.PlaylistFolders.Remove(name); SaveSoon(); ShowRoot(); Toast(had.Count == 0 ? $"Removed “{name}”" : $"Removed “{name}”. Its playlists are still here.", "Undo", () => { Settings.PlaylistFolders.Add(name); SortFolders(); foreach (var l in had) l.Folder = name; SaveSoon(); RebuildPage(); });
            }, Danger: true),
        }, anchor, name);
    }
}
