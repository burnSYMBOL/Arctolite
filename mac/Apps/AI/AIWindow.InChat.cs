using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>The open chat: finding words in it, taking one question out of it, and what of it the model still knows (pictures, and how far back).</summary>
internal sealed partial class AIWindow
{
    // ───────── find in this chat (⌘F) ─────────

    Border? _findBar; bool _findAgain; GlassTextBox? _findBox; TextBlock? _findCount; readonly List<(SelectableTextBlock Block, int At, int Length)> _hits = []; int _hit = -1; string _chatWords = "";
    internal (int Now, int Of) FindState => (_hit + 1, _hits.Count);

    internal void FindInChat()
    {
        if (_turns.Count == 0) { FocusHistorySearch(); return; } if (_findBar is not null) { _findBox!.Box.Focus(); _findBox.Box.SelectAll(); return; }
        var box = _findBox = new GlassTextBox("Find in this chat", _chatWords, 14) { Width = 230 }; AutomationProperties.SetName(box.Box, "Find in this chat"); box.Box.Foreground = P.Text; box.Box.CaretBrush = P.Text;
        _findCount = Ui.Text("", 12.5, P.SubText); _findCount.MinWidth = 62; _findCount.TextAlignment = TextAlignment.Center; _findCount.VerticalAlignment = VerticalAlignment.Center; AutomationProperties.SetLiveSetting(_findCount, AutomationLiveSetting.Polite);
        GlassButton B(string icon, string name, Action act) { var b = new GlassButton(icon, null, circle: true, glyphSize: 13) { Width = 36, Height = 36, MinWidth = 36, MinHeight = 36 }; b.SetRest(Brushes.Transparent); b.BorderThickness = new(0); b.SetForeground(P.Text); b.ToolTip = name; AutomationProperties.SetName(b, name); b.Click += act; return b; }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 }; foreach (var c in new Control[] { box, _findCount, B("sf:chevron.up", "Previous match", () => FindGo(-1)), B("sf:chevron.down", "Next match", () => FindGo(1)), B(Glyph.Close, "Close find", CloseFind) }) row.Children.Add(c);
        _findBar = new Border { Child = row, Background = P.Bar, BorderBrush = P.Line, BorderThickness = new(1), CornerRadius = new(18), Padding = new(8, 6), Margin = new(12, 8, 20, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, BoxShadow = new(new BoxShadow { Blur = 18, OffsetY = 4, Color = Color.FromArgb(0x38, 0, 0, 0) }) };
        box.Box.TextChanged += (_, _) => { _chatWords = box.Text; FindAll(); };
        box.Box.OnPreviewKeyDown((_, e) => { if (e.Key == Key.Escape) { e.Handled = true; CloseFind(); } else if (e.Key == Key.Enter) { e.Handled = true; FindGo(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1); } });
        _main.Children.Add(_findBar); Dispatcher.UIThread.Post(() => { box.Box.Focus(); box.Box.SelectAll(); }); if (_chatWords.Length > 0) FindAll();
    }
    void CloseFind() { if (_findBar is null) return; Unmark(); _main.Children.Remove(_findBar); _findBar = null; _findBox = null; _hits.Clear(); _hit = -1; FocusComposer(); }
    void Unmark() { if (_hit >= 0 && _hit < _hits.Count) _hits[_hit].Block.ClearSelection(); }

    /// <summary>Every place with these words, in the order they are on screen. Starts with the first one in view.</summary>
    void FindAll()
    {
        Unmark(); _hits.Clear(); _hit = -1; var words = _chatWords.Trim(); if (words.Length == 0) { _findCount!.Text = ""; return; }
        foreach (var t in _chat.GetVisualDescendants().OfType<SelectableTextBlock>().Where(t => t.IsEffectivelyVisible))
        {
            var s = Words(t); for (int at = 0; (at = ChatFind.Next(s, words, at, out int n)) >= 0; at += Math.Max(1, n)) { _hits.Add((t, at, n)); if (_hits.Count >= 5000) break; }
        }
        double top = _chatScroll.VerticalOffset; int first = _hits.FindIndex(h => Top(h) >= top); FindShow(_hits.Count == 0 ? -1 : Math.Max(0, first));
    }
    /// <summary>A text as its positions count: a chip in it takes one.</summary>
    static string Words(SelectableTextBlock t) => t.Inlines is { Count: > 0 } l ? string.Concat(l.Select(i => i is Run r ? r.Text : "\uFFFC")) : t.Text ?? "";
    double Top((SelectableTextBlock Block, int At, int Length) h) { if (h.Block.TranslatePoint(default, _chat) is not { } p) return 0; var r = h.Block.TextLayout.HitTestTextPosition(h.At); return p.Y + r.Y; }
    void FindGo(int by)
    {
        if (_chatWords.Trim().Length == 0) return; if (_hits.Count == 0 || _hits.Any(h => !h.Block.IsAttachedToVisualTree() || h.At + h.Length > Words(h.Block).Length)) { int was = _hit; FindAll(); if (_hits.Count == 0 || was < 0) return; _hit = Math.Min(was, _hits.Count - 1); } // (the chat went on meanwhile)
        FindShow(((_hit < 0 ? 0 : _hit + by) + _hits.Count) % _hits.Count);
    }
    void FindShow(int i)
    {
        Unmark(); _hit = i; _findCount!.Text = _hits.Count == 0 ? "Not found" : $"{i + 1:N0} of {_hits.Count:N0}"; if (i < 0) return; var h = _hits[i]; h.Block.SelectionStart = h.At; h.Block.SelectionEnd = h.At + h.Length;
        double y = Top(h), view = _chatScroll.Viewport.Height; if (y < _chatScroll.VerticalOffset + 70 || y > _chatScroll.VerticalOffset + view - 200) { _stick = false; _chatScroll.ScrollToVerticalOffset(Math.Max(0, y - view / 3)); }
        if (h.Block.FindAncestorOfType<ScrollViewer>() is { } side && side != _chatScroll) { var r = h.Block.TextLayout.HitTestTextPosition(h.At); if (r.X < side.Offset.X || r.X > side.Offset.X + side.Viewport.Width - 60) side.Offset = new(Math.Max(0, r.X - 60), side.Offset.Y); } // wide code and tables
    }

    // ───────── one question and its answer out ─────────

    public async void DeleteExchange(ChatTurn question)
    {
        if (StillAnswering()) { Toast("Finish or stop the current answer first."); return; } int i = _turns.IndexOf(question); if (i < 0) return; var words = question.Text.ToString().ReplaceLineEndings(" ").Trim(); if (words.Length > 60) words = words[..57] + "…";
        if (!await Sheets.Confirm("Delete this question and its answer?", $"“{words}” The rest of the chat stays. This can't be undone.", "Delete", danger: true)) return; i = _turns.IndexOf(question); if (i < 0 || StillAnswering()) return;
        int end = i + 1; while (end < _turns.Count && !_turns[end].IsUser) end++; int fromEnd = _turns.Skip(i).Count(t => t.IsUser);
        if (_conversationId != 0) try { _engine.Store.DeleteExchange(_conversationId, fromEnd); } catch (Exception ex) { Log.Warn("AI delete: " + ex.Message); Toast("It couldn't be deleted: " + ex.Message); return; }
        StopVoice(); ClosePage(quiet: true); CloseFind(); var gone = _turns.GetRange(i, end - i); ForgetPrivatePictures(gone.Where(g => !_turns.Except(gone).Any(t => t.ImagePaths.Intersect(g.ImagePaths).Any()))); if (_continueOffer is { } c && gone.Contains(c)) _continueOffer = null;
        // Its files leave the chat with it, unless another question came with them.
        foreach (var a in _attachments.Where(a => a.Asked && gone.Any(g => g.Attachments.Contains(DocName.Of(a.Path)) || g.DocumentPaths.Contains(a.Path)) && !_turns.Except(gone).Any(t => t.Attachments.Contains(DocName.Of(a.Path)) || t.DocumentPaths.Contains(a.Path))).ToList()) _attachments.Remove(a);
        _turns.RemoveRange(i, end - i); double at = _chatScroll.VerticalOffset; RenderChat(); RenderAttachments(); UpdatePlaceholder(); RefreshLastActions(); _stick = false; Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _chatScroll.ScrollToVerticalOffset(at));
        if (_turns.Count == 0 && _conversationId != 0) { var empty = _conversationId; NewChat(); try { _engine.Store.Delete(empty); } catch (Exception ex) { Log.Warn("AI delete: " + ex.Message); } } RefreshHistory(); Toast("Deleted");
    }

    // ───────── what the model still knows of this chat ─────────

    public void OpenContextSettings() => _ = ShowSettings("performance");

    /// <summary>Pictures that stay part of the chat: the newest four. More would take the room (and the memory) the words need.</summary>
    internal const int PicturesKept = 4;
    static readonly Dictionary<string, AIDocument> _pictureTexts = [];

    /// <summary>The pictures of earlier questions: for a model that sees, the pictures; for one that doesn't, the text macOS reads in them.</summary>
    async Task<(List<EarlierPictures>? Seen, List<AIDocument>? Read)> EarlierPicturesAsync(ChatTurn answer, string? modelKey, CancellationToken ct)
    {
        int i = _turns.IndexOf(answer) - 1; if (i <= 0) return (null, null); var l = new List<(int Back, AIImage Image)>(); int back = 0;
        for (int k = i - 1; k >= 0 && l.Count < PicturesKept; k--)
        {
            var t = _turns[k]; if (!t.IsUser) continue; back++; if (t.ImagePaths.Count == 0) continue; var paths = t.ImagePaths.TakeLast(PicturesKept - l.Count).ToList();
            var got = t.Asked.Images is { Count: > 0 } had ? had.TakeLast(paths.Count).ToList() : await Task.Run(() => paths.Where(File.Exists).Select(p => ImagePrep.Shrink(p) is { } d ? new AIImage(p, d, ImagePrep.Mime(d)) : null).OfType<AIImage>().ToList(), ct); foreach (var g in got) l.Add((back, g));
        }
        if (l.Count == 0) return (null, null); if (CanSeePictures(modelKey)) return (l.GroupBy(x => x.Back).Select(g => new EarlierPictures(g.Key, g.Select(x => x.Image).ToList())).ToList(), null);
        var docs = new List<AIDocument>(); foreach (var (_, p) in Enumerable.Reverse(l)) { if (!_pictureTexts.TryGetValue(p.Path, out var d)) { d = (await ImageOcr.AsDocumentsAsync([p], ct))[0]; if (!_incognito) _pictureTexts[p.Path] = d; } docs.Add(d); } return (null, docs);
    }
}
