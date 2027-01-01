using System.IO.Compression;
using System.Text;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>What's remembered about the person, in memory.json next to the chats. Never in a log.</summary>
public sealed class AIMemory
{
    public bool On { get; set; } = true;
    /// <summary>Ask "Remember this?" under a question that says something about the person.</summary>
    public bool Offer { get; set; } = true;
    public List<MemoryNote> Notes { get; set; } = [];

    static AIMemory? _now;
    internal static AIMemory Now => _now ??= Load();
    static AIMemory Load() { var m = AppHost.Load<AIMemory>(AIApp.Info, "memory.json"); m.Notes = (m.Notes ?? []).Where(n => n is { Text.Length: > 0, Id.Length: > 0 }).ToList(); return m; }
    internal void Save() => AppHost.Save(AIApp.Info, this, "memory.json");
    internal static void Forget() => _now = null;
}

/// <summary>Memory: "Remember that…", the offer under a question, and its page in the settings. Only the person's own typed words get in.</summary>
internal sealed partial class AIWindow
{
    /// <summary>A typed question was sent: keeps what it asks to be remembered, or offers to. Private chats leave no trace.</summary>
    void NoticeForMemory(ChatTurn user)
    {
        var m = AIMemory.Now; if (!m.On || _incognito) return; var text = user.Text.ToString();
        if (MemoryBook.Asked(text) is { } note) { Keep(note); return; }
        if (m.Offer && user.Attachments.Count == 0 && !_turns.Any(t => t.MemoryOffer is not null)) user.MemoryOffer = MemoryBook.Offer(text, m.Notes);
    }

    void Keep(string note)
    {
        var m = AIMemory.Now; if (MemoryBook.Add(m.Notes, note, DateTimeOffset.Now) is not { } l) { Toast("That's remembered already."); return; }
        var id = l[^1].Id; m.Notes = l; m.Save(); Toast("Remembered: " + note, "Undo", () => { m.Notes = MemoryBook.Remove(m.Notes, id); m.Save(); Toast("Forgotten again"); });
    }

    public void AnswerOffer(ChatTurn turn, bool yes) { var note = turn.MemoryOffer; turn.MemoryOffer = null; if (yes && note is not null) Keep(note); ReplaceView(turn); }

    /// <summary>What goes with every question of this chat: the memory (not in private chats) and the project's instructions.</summary>
    string? StandingInstructions(bool spoken)
    {
        var parts = new[] { _incognito || !AIMemory.Now.On ? null : MemoryBook.Prompt(AIMemory.Now.Notes), ProjectInstructions(), spoken ? SpokenStyle : null }.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return parts.Count == 0 ? null : string.Join("\n\n", parts);
    }

    internal Task ShowMemory() => ShowSettings("memory");

    void BuildMemorySection(StackPanel body, SettingsSession ss)
    {
        var m = AIMemory.Now; var top = SettingsSection(body, "Memory", "Kept in Arctolite AI's folder on this Mac and given to the model with each question. Answers, web pages, files and tools can't add anything. Private chats neither use nor change it.");
        SettingsLine(top, "Use what it remembers", "Off: nothing below is used, and nothing is added.", SettingsToggle(m.On, v => { m.On = v; m.Save(); }));
        SettingsLine(top, "Offer to remember", "When you mention something about yourself, a line under your question asks. Nothing is kept without a click, unless you write “Remember that…”.", SettingsToggle(m.Offer, v => { m.Offer = v; m.Save(); }));
        var card = SettingsSection(body, "What it remembers"); var list = new StackPanel(); card.Children.Add(list);
        void Render()
        {
            list.Children.Clear(); m.Notes = m.Notes.ToList();
            if (m.Notes.Count == 0) list.Children.Add(new Border { Padding = new Thickness(0, 10), Child = Ui.Text("Nothing yet. Write “Remember that I'm vegetarian” in a chat, or add something here.", 14, Skin.SubText, wrap: true) });
            foreach (var n in m.Notes.AsEnumerable().Reverse())
            {
                var note = n; if (list.Children.Count > 0) list.Children.Add(new Border { Height = 1, Background = Skin.GlassStroke });
                var row = new DockPanel { Margin = new Thickness(0, 6), MinHeight = 36 }; var del = SmallButton(Glyph.Delete, null, "Forget: " + n.Text); var edit = SmallButton(Glyph.Edit, null, "Change: " + n.Text);
                foreach (var b in new[] { del, edit }) { b.Width = 44; b.MinHeight = 36; b.Margin = new Thickness(6, 0, 0, 0); b.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); }
                del.Click += () => { m.Notes = MemoryBook.Remove(m.Notes, note.Id); m.Save(); Render(); Toast("Forgotten", "Undo", () => { m.Notes = [.. m.Notes, note]; m.Notes = m.Notes.OrderBy(x => x.Added).ToList(); m.Save(); Render(); }); };
                edit.Click += async () => { if (await Sheets.Prompt("Change what's remembered", "In your words", note.Text) is not { } t) return; m.Notes = MemoryBook.Change(m.Notes, note.Id, t); m.Save(); Render(); };
                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; words.Children.Add(Ui.Text(n.Text, 14.5, Skin.Text, wrap: true)); words.Children.Add(Ui.Text(n.Added.LocalDateTime.ToString("d MMMM yyyy"), 12, Skin.SubText)); row.Children.Add(words); list.Children.Add(row);
            }
            var buttons = new WrapPanel { Margin = new Thickness(0, 8) }; var add = new GlassButton(Glyph.Add, "Add…") { Margin = new Thickness(0, 0, 8, 0) }; add.Click += async () => { if (await Sheets.Prompt("Remember", "Like “I'm vegetarian”", "", "Remember") is not { } t) return; if (MemoryBook.Add(m.Notes, t, DateTimeOffset.Now) is { } l) { m.Notes = l; m.Save(); Render(); } }; buttons.Children.Add(add);
            if (m.Notes.Count > 1) { var all = new GlassButton(Glyph.Delete, "Forget everything…", danger: true); all.Click += async () => { if (!await Sheets.Confirm($"Forget all {m.Notes.Count} things?", "They're deleted from this Mac. This can't be undone.", "Forget everything", danger: true)) return; m.Notes = []; m.Save(); Render(); }; buttons.Children.Add(all); }
            list.Children.Add(buttons);
        }
        Render();
    }

    // ───────── a question changed in its place ─────────

    public void StartEdit(ChatTurn turn)
    {
        if (StillAnswering()) { Toast("Finish or stop the current answer first."); return; }
        foreach (var t in _turns.Where(t => t.Editing).ToList()) { t.Editing = false; ReplaceView(t); } turn.Editing = true; ReplaceView(turn);
    }
    public void EndEdit(ChatTurn turn, string? text, bool asNew)
    {
        if (text is null || text.Trim().Length == 0) { turn.Editing = false; ReplaceView(turn); FocusComposer(); return; } if (StillAnswering()) return; turn.Editing = false;
        if (asNew) { BranchFrom(turn); Send(text, turn.WebSearch); return; }
        int i = _turns.IndexOf(turn); if (i < 0) return; if (!_engine.IsInstalled) { ReplaceView(turn); _ = ShowSetup(); return; } StopVoice(); ClosePage(quiet: true); var before = _turns.Skip(i + 1).FirstOrDefault(t => !t.IsUser); int gone = _turns.Skip(i).Count(t => t.IsUser);
        if (_conversationId != 0) { try { for (int k = 0; k < gone; k++) _engine.Store.DeleteLastExchange(_conversationId); } catch (Exception ex) { Log.Warn("AI edit: " + ex.Message); ReplaceView(turn); Toast("The chat couldn't be changed: " + ex.Message); return; } }
        ForgetPrivatePictures(_turns.Skip(i + 2)); _turns.RemoveRange(i, _turns.Count - i); _continueOffer = null; RenderChat(); var asked = turn.Asked with { ModelKey = null };
        var user = new ChatTurn { IsUser = true, Attachments = turn.Attachments, DocumentPaths = turn.DocumentPaths, Asked = asked, WebSearch = turn.WebSearch, ImagePaths = turn.ImagePaths }; user.Text.Append(text.Trim());
        var answer = new ChatTurn { Question = text.Trim(), WebSearch = turn.WebSearch, Asked = asked, ImagePaths = turn.ImagePaths.ToList(), Documents = before?.Documents, EarlierDocuments = before?.EarlierDocuments, DocumentPaths = before?.DocumentPaths ?? [] };
        AddTurn(user); AddTurn(answer); NoticeForMemory(user); if (user.MemoryOffer is not null) ReplaceView(user); RefreshLastActions(); _stick = true; ScrollToEnd(false); FocusComposer(); _ = RunAsync(answer, DocumentsFor(answer), regenerate: false);
    }

    // ───────── every chat in one file ─────────

    /// <summary>All chats as Markdown files in one zip, in their folders.</summary>
    internal async Task ExportAll()
    {
        var store = _engine.Store; if (await Pick.Save(this, "Save all chats", "Arctolite AI chats.zip", "zip") is not { } path) return; int n = 0;
        try
        {
            await Task.Run(() =>
            {
                var t = path + ".new"; var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var z = ZipFile.Open(t, ZipArchiveMode.Create)) foreach (var c in store.Conversations(1_000_000))
                {
                    var md = store.ExportMarkdown(c.Id); if (string.IsNullOrWhiteSpace(md)) continue; var name = (string.IsNullOrWhiteSpace(c.Folder) ? "" : HistoryFilter.FileName(c.Folder, "") + "/") + c.Updated.LocalDateTime.ToString("yyyy-MM-dd ") + HistoryFilter.FileName(c.Title, ""); var whole = name + ".md"; for (int k = 2; !used.Add(whole); k++) whole = $"{name} {k}.md";
                    using var w = new StreamWriter(z.CreateEntry(whole).Open(), new UTF8Encoding(false)); w.Write(md); n++;
                }
                File.Move(t, path, true);
            });
            Toast(n == 1 ? "1 chat saved" : $"{n:#,0} chats saved", "Show", () => Mac.Reveal(path));
        }
        catch (Exception ex) { Log.Warn("AI export: " + ex.GetType().Name); try { File.Delete(path + ".new"); } catch (IOException) { } Toast("Couldn't save them: " + ex.Message); }
    }

    // ───────── seeing pictures, in one click ─────────

    /// <summary>The model that gets eyes: the one in use if it can have them.</summary>
    AIModelInfo? EyesFor(AIModelInfo? current) => current is { Vision: true } ? current : ModelCatalog.VisionModel;
    static string EyesFacts(AIModelInfo m) => $"{Bytes(m.Projector!.Size)}, from Hugging Face, licence: {m.License}";
    void GetEyes(AIModelInfo m) { _ = DownloadModel(m, true, UpdateVisionHint); UpdateVisionHint(); }
}
