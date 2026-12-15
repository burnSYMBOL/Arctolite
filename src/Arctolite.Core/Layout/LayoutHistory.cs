using Arctolite.Core.Models;
using Arctolite.Core.Persistence;
using Arctolite.Core.Settings;

namespace Arctolite.Core.Layout;

/// <summary>Side effects outside the layout (e.g. which apps belong on Home) that undo/redo must also restore.</summary>
public sealed record HistoryEffect(Action Undo, Action Redo);

/// <summary>Snapshot-based undo/redo for layout edits (bounded).</summary>
public sealed class LayoutHistory
{
    readonly Stack<(string doc, HistoryEffect? fx)> _undo = new();
    readonly Stack<(string doc, HistoryEffect? fx)> _redo = new();
    readonly int _limit;

    public LayoutHistory(int limit = 60) => _limit = limit;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Call with the layout as it was BEFORE a change.</summary>
    public void Record(LayoutDoc before, HistoryEffect? effect = null)
    {
        _undo.Push((Json.Serialize(before), effect));
        _redo.Clear();
        if (_undo.Count > _limit)
        {
            var keep = _undo.Take(_limit).Reverse().ToList();
            _undo.Clear();
            foreach (var k in keep) _undo.Push(k);
        }
    }

    public LayoutDoc? Undo(LayoutDoc current) => Undo(current, out _);

    public LayoutDoc? Undo(LayoutDoc current, out HistoryEffect? effect)
    {
        effect = null;
        if (_undo.Count == 0) return null;
        var (doc, fx) = _undo.Pop();
        _redo.Push((Json.Serialize(current), fx));
        effect = fx;
        return Json.Deserialize<LayoutDoc>(doc);
    }

    public LayoutDoc? Redo(LayoutDoc current) => Redo(current, out _);

    public LayoutDoc? Redo(LayoutDoc current, out HistoryEffect? effect)
    {
        effect = null;
        if (_redo.Count == 0) return null;
        var (doc, fx) = _redo.Pop();
        _undo.Push((Json.Serialize(current), fx));
        effect = fx;
        return Json.Deserialize<LayoutDoc>(doc);
    }

    /// <summary>The effect attached to the most recent undo step (to check a toast's Undo still refers to it).</summary>
    public HistoryEffect? TopEffect => _undo.Count > 0 ? _undo.Peek().fx : null;

    public void Clear() { _undo.Clear(); _redo.Clear(); }
}

/// <summary>The facts about an app that sorting needs.</summary>
public readonly record struct SortInfo(string Name, string Category, DateTime? InstalledAt, DateTime? LastUsed, int LaunchCount);

public static class LayoutSorter
{
    /// <summary>
    /// Produces a new tile order for the whole home screen. Folders are kept (sorted by their name) except in
    /// CategoryFolders mode, which rebuilds folders from categories.
    /// </summary>
    public static List<TileModel> Sort(IEnumerable<TileModel> tiles, SortMode mode, Func<string, SortInfo> info)
    {
        var list = tiles.ToList();
        var cmp = StringComparer.CurrentCultureIgnoreCase;

        if (mode == SortMode.CategoryFolders)
        {
            var apps = list.Where(t => t.Folder?.IsSmart != true).SelectMany(t => t.IsFolder ? t.Folder!.AppIds : new List<string> { t.AppId! }).ToList();
            // Smart folders fill themselves: keep them, first.
            var result = list.Where(t => t.Folder?.IsSmart == true).ToList();
            foreach (var g in apps.GroupBy(a => info(a).Category).OrderBy(g => g.Key, cmp))
            {
                var members = g.OrderBy(a => info(a).Name, cmp).ToList();
                if (members.Count == 1) result.Add(TileModel.ForApp(members[0]));
                else result.Add(new TileModel { Folder = new FolderModel { Name = g.Key, AppIds = members } });
            }
            return result;
        }

        string Name(TileModel t) => t.IsFolder ? t.Folder!.Name : info(t.AppId!).Name;
        IEnumerable<string> Ids(TileModel t) => t.IsFolder ? t.Folder!.AppIds : new[] { t.AppId! };
        DateTime MaxDate(TileModel t, Func<SortInfo, DateTime?> f) => Ids(t).Select(i => f(info(i)) ?? DateTime.MinValue).DefaultIfEmpty(DateTime.MinValue).Max();

        return mode switch
        {
            SortMode.Alphabetical => list.OrderBy(Name, cmp).ToList(),
            SortMode.RecentlyInstalled => list.OrderByDescending(t => MaxDate(t, i => i.InstalledAt)).ThenBy(Name, cmp).ToList(),
            SortMode.RecentlyUsed => list.OrderByDescending(t => MaxDate(t, i => i.LastUsed)).ThenBy(Name, cmp).ToList(),
            SortMode.MostUsed => list.OrderByDescending(t => Ids(t).Sum(i => info(i).LaunchCount)).ThenBy(Name, cmp).ToList(),
            SortMode.Category => list.OrderBy(t => t.IsFolder ? t.Folder!.Name : info(t.AppId!).Category, cmp).ThenBy(Name, cmp).ToList(),
            _ => list,
        };
    }
}
