using System.Text;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// An answer as a page beside the chat: to read in peace, change by hand or have changed ("shorter", "in German"), and
/// save. Closing it keeps the changes in the chat.
/// </summary>
internal sealed partial class AIWindow
{
    sealed class PageState { public required ChatTurn Turn; public required string First, Text; public readonly List<string> Before = []; public bool Editing; public string? Step; public CancellationTokenSource? Cts; }
    PageState? _page; Border? _pageView; MarkdownView? _pageText;

    public void OpenPage(ChatTurn turn)
    {
        if (turn.IsUser || turn.Streaming || turn.Text.Length == 0) return; ClosePage(); var t = AIText.StripPageMarkers(CitationTidy.DropUnknown(turn.Text.ToString(), turn.Sources.Count)).Trim();
        _page = new PageState { Turn = turn, First = t, Text = t }; if (_drawerOpen) ShowDrawer(false); ShowPage();
    }

    bool PageBeside => ActualWidth >= 1080;
    void ShowPage()
    {
        if (_pageView?.Parent is Panel old) old.Children.Remove(_pageView); _pageView = null; _pageText = null; while (_layout.ColumnDefinitions.Count < 3) _layout.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(0)));
        _layout.ColumnDefinitions[2].Width = new GridLength(_page is not null && PageBeside ? Math.Clamp(ActualWidth * 0.4, 440, 720) : 0); if (_page is not { } p) return;
        var s = new DockPanel(); var top = new DockPanel { Margin = new Thickness(14, 8, 10, 6) }; var right = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(right, Dock.Right); top.Children.Add(right); GlassButton I(string g, string name, Action a) { var b = ChatUi.SmallAction(P, g, name, a); b.Width = b.Height = b.MinWidth = b.MinHeight = 36; right.Children.Add(b); return b; }
        if (p.Before.Count > 0 && p.Cts is null) I(Glyph.Undo, "Undo the last change", () => { p.Text = p.Before[^1]; p.Before.RemoveAt(p.Before.Count - 1); ShowPage(); });
        if (p.Cts is null) I(p.Editing ? "sf:eye" : Glyph.Edit, p.Editing ? "Show it as a page" : "Edit the page", () => { p.Editing = !p.Editing; if (p.Editing && (p.Before.Count == 0 || p.Before[^1] != p.Text)) p.Before.Add(p.Text); else if (!p.Editing && p.Before.Count > 0 && p.Before[^1] == p.Text) p.Before.RemoveAt(p.Before.Count - 1); ShowPage(); });
        I(Glyph.Copy, "Copy the page", () => Copy(p.Editing ? p.Text : Md.Plain(p.Text, keepCitations: true), "Page copied")); GlassButton? save = null; save = I(Glyph.Upload, "Save the page", () => ShowMenu(new MenuItemSpec[] { new(Glyph.Document, "PDF…", () => _ = SavePage(true)), new("sf:doc.plaintext", "Markdown file…", () => _ = SavePage(false)) }, save!, null)); I(Glyph.Close, "Close the page", () => ClosePage());
        var name = Ui.Text("Page", 16, P.Text, FontWeights.SemiBold); name.VerticalAlignment = VerticalAlignment.Center; top.Children.Add(name); DockPanel.SetDock(top, Dock.Top); s.Children.Add(top);
        var foot = new StackPanel { Margin = new Thickness(14, 8, 14, 14) }; DockPanel.SetDock(foot, Dock.Bottom); s.Children.Add(foot);
        if (p.Cts is { } running) { var bar = new DockPanel(); var stop = new GlassButton(null, "Stop") { MinHeight = 36 }; stop.SetRest(P.Card); stop.SetForeground(P.Text); stop.Click += running.Cancel; DockPanel.SetDock(stop, Dock.Right); bar.Children.Add(stop); var st = Ui.Text(p.Step ?? "Changing it…", 14, P.SubText); st.VerticalAlignment = VerticalAlignment.Center; bar.Children.Add(st); foot.Children.Add(bar); }
        else
        {
            var quick = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) }; foreach (var (t, ask) in new[] { ("Shorter", "Make it shorter, keeping what matters."), ("Longer", "Make it longer, with more detail."), ("Simpler", "Write it in simpler words."), ("Correct", "Correct the spelling and grammar; change nothing else.") }) { var c = ChatUi.Chip(P, null, t, false, t + " page"); c.MinHeight = 36; c.Click += () => _ = ChangePage(ask); quick.Children.Add(c); } foot.Children.Add(quick);
            var line = new DockPanel(); var go = new GlassButton(null, "Change", accent: true) { MinHeight = 38, Margin = new Thickness(8, 0, 0, 0) }; AutomationProperties.SetName(go, "Change the page"); DockPanel.SetDock(go, Dock.Right); line.Children.Add(go); var box = new GlassTextBox("What to change, like “more friendly”", "", 14); box.Box.Foreground = P.Text; AutomationProperties.SetName(box.Box, "What to change"); line.Children.Add(box); foot.Children.Add(line); void Go() { if (box.Text.Trim().Length > 0) _ = ChangePage(box.Text.Trim()); } go.Click += Go; box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Go(); } };
        }
        if (p.Editing && p.Cts is null) { var edit = new GlassTextBox("", p.Text, 14) { Margin = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Stretch }; edit.Box.AcceptsReturn = true; edit.Box.TextWrapping = TextWrapping.Wrap; edit.Box.VerticalContentAlignment = VerticalAlignment.Top; edit.Box.VerticalAlignment = VerticalAlignment.Stretch; edit.Box.Foreground = P.Text; edit.Box.CaretBrush = P.Text; edit.Box.FontFamily = Skin.MonoFont; AutomationProperties.SetName(edit.Box, "Page text"); edit.Box.TextChanged += (_, _) => p.Text = edit.Text; s.Children.Add(edit); }
        else { var v = _pageText = new MarkdownView(MarkdownStyle(p.Turn)) { Margin = new Thickness(18, 4, 18, 18) }; v.SetText(p.Text); s.Children.Add(new ScrollViewer { Content = v, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); }
        _pageView = new Border { Child = s, Background = P.Solid, BorderBrush = P.Line, BorderThickness = new Thickness(PageBeside ? 1 : 0, 0, 0, 0) }; AutomationProperties.SetName(_pageView, "Page"); Grid.SetColumn(_pageView, PageBeside ? 2 : 1); _layout.Children.Insert(_layout.Children.IndexOf(_drawer), _pageView);
    }
    /// <summary>The window's size or look changed.</summary>
    void PlacePage() { if (_page is not null && (_pageView?.Parent != _layout || Grid.GetColumn(_pageView) != (PageBeside ? 2 : 1))) ShowPage(); else if (_page is not null && PageBeside) _layout.ColumnDefinitions[2].Width = new GridLength(Math.Clamp(ActualWidth * 0.4, 440, 720)); }

    async Task ChangePage(string ask)
    {
        if (_page is not { Cts: null } p) return; if (_turns.Any(t => t.Streaming)) { Toast("Finish or stop the current answer first."); return; } if (AIText.EstimateTokens(p.Text) > 5000) { Toast("The page is too long to be changed as a whole. Ask for a part of it in the chat."); return; }
        using var cts = p.Cts = new CancellationTokenSource(); p.Editing = false; var text = new StringBuilder(); string? wrong = null; bool done = false; ShowPage();
        try
        {
            if (_engine.Status.State is not (AIState.Ready or AIState.Busy)) await _engine.StartAsync(cts.Token);
            var o = new AskOptions(false) { Incognito = true, OfflineToolsOnly = true, Length = AnswerLength.Detailed, Instructions = "You edit a text. Reply with the whole changed text only, in Markdown: no introduction, no comment, no code fence around it. Keep its language unless asked for another." };
            await foreach (var e in _engine.AskAsync(0, ask + "\n\nThe text:\n\n" + p.Text, o, cts.Token).WithCancellation(cts.Token)) { if (e is AIToken t) { text.Append(t.Text); if (_page == p) _pageText?.SetText(text.ToString()); } else if (e is AIFailed f) wrong = MacEngine.Say(f.Message); else if (e is AIDone d) { done = true; if (d.AnswerTokens >= AIApp.Settings.MaxAnswerTokens) wrong = "It didn't fit into the longest answer (Settings › Answers), so the page stays as it was."; } }
        }
        catch (OperationCanceledException) { wrong = null; done = false; } catch (Exception ex) { Log.Warn("AI page: " + ex.GetType().Name); wrong = MacEngine.Say(ex.Message.Split('\n')[0]); }
        p.Cts = null; if (_page != p) return; if (done && wrong is null && text.ToString().Trim() is { Length: > 0 } now) { p.Before.Add(p.Text); p.Text = now; } else Toast(wrong ?? "Stopped: the page stays as it was."); ShowPage();
    }

    async Task SavePage(bool pdf)
    {
        if (_page is not { } p) return; var title = p.Text.Split('\n')[0].Trim('#', '*', ' ') is { Length: > 0 } t ? t : "Page"; var ext = pdf ? ".pdf" : ".md"; if (await Pick.Save(this, "Save the page", HistoryFilter.FileName(title.Length > 60 ? title[..60] : title, ext), ext[1..]) is not { } path) return;
        try { if (pdf) await SavePdf(path, p.Text, title); else await File.WriteAllTextAsync(path, p.Text + "\n", new UTF8Encoding(false)); Toast("Saved " + Path.GetFileName(path), "Show", () => Mac.Reveal(path)); } catch (Exception ex) { Log.Warn("AI page: " + ex.GetType().Name); Toast("Couldn't save it: " + ex.Message); }
    }

    /// <summary>Closes the page; what was changed becomes the answer in the chat.</summary>
    void ClosePage(bool quiet = false)
    {
        if (_page is not { } p) return; p.Cts?.Cancel(); _page = null; ShowPage(); if (p.Text.Trim() == p.First || p.Text.Trim().Length == 0) return; var before = p.Turn.Text.ToString();
        if (Put(p.Text.Trim(), before) && !quiet) Toast("The changes are kept in the chat", "Undo", () => Put(before, p.Text.Trim()));
        bool Put(string text, string was)
        {
            int i = _turns.IndexOf(p.Turn); if (i < 0) return false; p.Turn.Text.Clear().Append(text); p.Turn.Versions?.ReplaceCurrent(p.Turn.Snapshot()); if (!quiet) { ReplaceView(p.Turn); RefreshLastActions(); }
            if (_conversationId != 0 && !_incognito) try { var m = _engine.Store.Messages(_conversationId); if (m.LastOrDefault(x => x.Role == "assistant" && x.Text.Trim() == was.Trim()) is { } x) _engine.Store.UpdateMessageText(x.Id, text); } catch (Exception ex) { Log.Warn("AI page: " + ex.Message); }
            return true;
        }
    }
}
