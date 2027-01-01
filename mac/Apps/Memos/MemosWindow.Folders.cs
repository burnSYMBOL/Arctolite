using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Memos;

/// <summary>Folders, favourites, sorting, and doing something with several recordings at once.</summary>
public sealed partial class MemosWindow
{
    static readonly string[] SortNames = ["Newest First", "By Name", "Longest First"];
    readonly WrapPanel _folderRow = new() { Margin = new Thickness(20, 0, 20, 6) };
    /// <summary>What the list shows: null everything, "*" favourites, else a folder.</summary>
    string? _place; HashSet<string>? _picked;
    /// <summary>Where a new recording goes.</summary>
    string? InFolder => _place is null or "*" ? null : _place;
    bool InPlace(Memo m) => _place is null || (_place == "*" ? m.Favorite : m.Folder == _place);
    List<string> Folders => _data.Folders ??= new();
    void NameTitle() => TitleText.Text = _deletedView ? "Recently Deleted" : _place is null ? "All Recordings" : _place == "*" ? "Favourites" : _place;

    void BuildFolders()
    {
        _folderRow.Children.Clear(); if (InFolder is { } f0 && !Folders.Contains(f0)) _place = null; _folderRow.IsVisible = !_deletedView; NameTitle(); if (_deletedView) return;
        void Chip(string? id, string name, string? glyph)
        {
            bool on = _place == id, own = id is not null and not "*"; var b = new GlassButton(glyph, on && own ? name + " ▾" : name, glyphSize: 13) { Height = 38, Margin = new Thickness(0, 0, 8, 6) }; b.SetAccent(on); AutomationProperties.SetName(b, own ? "Folder " + name : name); AutomationProperties.SetItemStatus(b, on ? "Selected" : "");
            b.Click += () => { if (on && own) { ShowMenu(FolderMenu(id!), b, id); return; } if (on) return; _place = id; if (Find(_expanded) is { } m && !InPlace(m)) { _player.Close(); _expanded = null; } _picked?.Clear(); BuildPanel(); KeepPlayingRebuild(); }; if (own) b.OnRightClick(() => ShowMenu(FolderMenu(id!), b, id)); _folderRow.Children.Add(b);
        }
        Chip(null, "All", null); Chip("*", "Favourites", StarFill); foreach (var f in Folders) Chip(f, f, G.Folder); var add = IconButton("sf:folder.badge.plus", "New folder", () => _ = NewFolder([]), 38); add.Margin = new Thickness(0, 0, 0, 6); _folderRow.Children.Add(add);
    }
    List<MenuItemSpec> FolderMenu(string f) => [new(G.Rename, "Rename Folder…", () => _ = RenameFolder(f)), new(Trash, "Remove Folder", () =>
    {
        var inside = _data.Memos.Where(m => m.Folder == f).ToList(); Folders.Remove(f); foreach (var m in inside) m.Folder = null; _place = null; SaveData(); KeepPlayingRebuild(); Toast("The folder is gone; its recordings are under All.", "Undo", () => { if (!Folders.Contains(f)) { Folders.Add(f); Folders.Sort(StringComparer.CurrentCultureIgnoreCase); } foreach (var m in inside) m.Folder ??= f; SaveData(); KeepPlayingRebuild(); });
    })];
    bool Free(string n, string? but = null) { if (n != "*" && !Folders.Any(x => x != but && x.Equals(n, StringComparison.CurrentCultureIgnoreCase))) return true; Toast("There's already a folder with that name."); return false; }
    async Task NewFolder(IReadOnlyList<Memo> into)
    {
        var n = (await Sheets.Prompt("New Folder", "Folder name", "", "Make"))?.Trim(); if (string.IsNullOrEmpty(n) || !Free(n)) return; Folders.Add(n); Folders.Sort(StringComparer.CurrentCultureIgnoreCase); if (into.Count > 0) { PutIn(into, n); return; } _place = n; if (Find(_expanded) is { } m && !InPlace(m)) { _player.Close(); _expanded = null; } SaveData(); KeepPlayingRebuild();
    }
    async Task RenameFolder(string f)
    {
        var n = (await Sheets.Prompt("Rename Folder", "Folder name", f))?.Trim(); if (string.IsNullOrEmpty(n) || n == f || !Free(n, f) || Folders.IndexOf(f) is < 0 and var _) return; Folders[Folders.IndexOf(f)] = n; Folders.Sort(StringComparer.CurrentCultureIgnoreCase); foreach (var m in _data.Memos) if (m.Folder == f) m.Folder = n; _place = n; SaveData(); KeepPlayingRebuild();
    }
    void MoveMenu(IReadOnlyList<Memo> memos, Control at)
    {
        var now = memos.Select(m => m.Folder).Distinct().ToList(); string Mark(string? f) => now.Count == 1 && now[0] == f ? G.Check : f is null ? "" : G.Folder; var l = new List<MenuItemSpec> { new(Mark(null), "No Folder", () => PutIn(memos, null)) }; foreach (var f in Folders) l.Add(new(Mark(f), f, () => PutIn(memos, f))); l.Add(new(G.Add, "New Folder…", () => _ = NewFolder(memos)));
        Dispatcher.UIThread.Post(() => ShowMenu(l, at.IsEffectivelyVisible && at != this ? at : null, "Move to"));
    }
    void PutIn(IReadOnlyList<Memo> memos, string? f)
    {
        var was = memos.Select(m => (m, m.Folder)).ToList(); foreach (var m in memos) m.Folder = f; SaveData(); if (_picked is not null) EndPick(); if (Find(_expanded) is { } o && !InPlace(o)) { _player.Close(); _expanded = null; } KeepPlayingRebuild(); Toast((memos.Count == 1 ? "Moved" : $"{memos.Count} moved") + (f is null ? " out of its folder" : " to " + f), "Undo", () => { foreach (var (m, x) in was) m.Folder = x; SaveData(); KeepPlayingRebuild(); });
    }

    // ───────── several at once ─────────

    void StartPick(Memo? first) { if (_rec.IsRecording || _deletedView) return; _player.Close(); _expanded = null; _picked = new(); if (first is not null) _picked.Add(first.Id); RebuildList(); BuildPanel(); }
    void EndPick() { _picked = null; RebuildList(); BuildPanel(); }
    void PickPanel()
    {
        var l = Visible().Where(m => _picked!.Contains(m.Id)).ToList(); int n = l.Count; var head = new DockPanel(); var done = new GlassButton(null, "Done", accent: true) { Height = 40 }; done.Click += EndPick; DockPanel.SetDock(done, Dock.Right); head.Children.Add(done);
        var all = new GlassButton(null, "Select All") { Height = 40, Margin = new Thickness(0, 0, 8, 0) }; all.Click += () => { var v = Visible().ToList(); if (n == v.Count) _picked!.Clear(); else foreach (var m in v) _picked!.Add(m.Id); RebuildList(); BuildPanel(); }; DockPanel.SetDock(all, Dock.Right); head.Children.Add(all);
        var count = Text(n == 0 ? "Click the recordings you want" : $"{n} selected · {MemoTime.Clock(l.Sum(m => m.Duration))}", 16, weight: FontWeights.SemiBold); count.VerticalAlignment = VerticalAlignment.Center; count.TextTrimming = TextTrimming.CharacterEllipsis; head.Children.Add(count); _panelContent.Children.Add(head);
        var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }; void B(string glyph, string text, int least, Action<GlassButton> act, bool red = false) { var b = new GlassButton(glyph, text) { Height = 40, Margin = new Thickness(0, 0, 8, 6), IsEnabled = n >= least }; if (red) b.SetForeground(RedBrush); b.Click += () => act(b); row.Children.Add(b); }
        B(G.Share, "Share…", 1, b => Share(l, b)); B(Out, "Export…", 1, _ => Export(l)); B(G.Folder, "Move…", 1, b => MoveMenu(l, b)); B("sf:link", "Join", 2, _ => JoinThem(l)); B(G.Text, "Transcribe", 1, _ => { foreach (var m in l) QueueTranscript(m, quiet: m != l[0]); EndPick(); }); B(Trash, "Delete", 1, _ => DeleteThem(l), true); _panelContent.Children.Add(row);
    }
    void DeleteThem(IReadOnlyList<Memo> l) { foreach (var m in l) Delete(m); var gone = l.Where(m => m.Deleted is not null).ToList(); EndPick(); if (gone.Count > 1) Toast($"{gone.Count} moved to Recently Deleted", "Undo", () => { foreach (var m in gone) Recover(m); }); }

    // ───────── a found recording opens where the words are ─────────

    async void OpenFound(Memo m)
    {
        var q = _search.Text.Trim(); Expand(m.Id); if (q.Length == 0 || _expanded != m.Id || m.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)) return; double? at = m.Markers?.FirstOrDefault(k => k.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase))?.At;
        if (at is null) { await LoadTranscript(m); if (_transcripts.GetValueOrDefault(m.Id) is { } t) { var b = new System.Text.StringBuilder(); var starts = new List<int>(); foreach (var w in t.Words) { starts.Add(b.Length); b.Append(w.Word).Append(' '); } int i = b.ToString().IndexOf(q, StringComparison.CurrentCultureIgnoreCase); if (i >= 0) { int k = starts.BinarySearch(i); at = t.Words[k < 0 ? ~k - 1 : k].Start; } } }
        for (int i = 0; i < 100 && _expanded == m.Id && _player.Duration <= 0; i++) await Task.Delay(30); if (at is { } go && _expanded == m.Id && !_player.IsPlaying) _player.Seek(go);
    }
}
