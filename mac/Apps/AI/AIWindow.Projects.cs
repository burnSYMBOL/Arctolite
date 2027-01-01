using System.Text.RegularExpressions;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>A folder of chats with its own instructions and files: every chat in it knows them.</summary>
public sealed class AIProject { public string Folder { get; set; } = ""; public string Instructions { get; set; } = ""; public List<string> Files { get; set; } = []; }

public sealed class AIProjects
{
    public const int MostFiles = 40;
    public List<AIProject> All { get; set; } = [];
    static AIProjects? _now;
    internal static AIProjects Now => _now ??= Load();
    static AIProjects Load() { var p = AppHost.Load<AIProjects>(AIApp.Info, "projects.json"); p.All = (p.All ?? []).Where(x => x is { Folder.Length: > 0 }).ToList(); foreach (var x in p.All) { x.Files ??= []; x.Instructions ??= ""; } return p; }
    internal void Save() => AppHost.Save(AIApp.Info, this, "projects.json");
    internal static void Forget() => _now = null;
    internal AIProject? Of(string folder) => All.FirstOrDefault(p => string.Equals(p.Folder, folder, StringComparison.CurrentCultureIgnoreCase));

    static readonly HashSet<string> Small = new(StringComparer.OrdinalIgnoreCase) { "what", "when", "where", "which", "who", "whom", "does", "with", "that", "this", "these", "those", "have", "from", "about", "there", "their", "would", "could", "should", "please", "tell", "explain", "write", "make", "give", "show", "help", "work", "works", "much", "many", "more", "some", "into", "then", "than", "your", "mine", "need", "want", "like", "just", "also", "were", "been", "will", "can", "how", "the", "and", "for", "are", "was", "our", "you" };
    /// <summary>The project's files a question seems to be about: the ones it names, all of them when it speaks of "the files", else those that share its words.</summary>
    internal static List<AIDocument> For(string question, IReadOnlyList<AIDocument> docs, int most = 8)
    {
        if (docs.Count == 0) return []; bool all = Regex.IsMatch(question, @"\b(files?|documents?|project|attached|notes|pdfs?|spreadsheets?)\b", RegexOptions.IgnoreCase); var words = Regex.Matches(question.ToLowerInvariant(), @"[\p{L}\p{N}]{3,}").Select(m => m.Value).Where(w => !Small.Contains(w)).Distinct().ToList(); var score = new Bm25(docs.Select(d => d.Title + " " + (d.Text.Length > 400_000 ? d.Text[..400_000] : d.Text))).ScoreAll(question);
        bool Fits(AIDocument d) { if (all || question.Contains(Path.GetFileNameWithoutExtension(d.Title), StringComparison.CurrentCultureIgnoreCase)) return true; int hit = words.Count(w => d.Text.Contains(w, StringComparison.CurrentCultureIgnoreCase) || w.EndsWith('s') && w.Length > 4 && d.Text.Contains(w[..^1], StringComparison.CurrentCultureIgnoreCase)); return hit > 0 && hit * 2 >= words.Count; }
        return docs.Select((d, i) => (d, s: score[i])).Where(x => Fits(x.d)).OrderByDescending(x => x.s).Take(most).Select(x => x.d).ToList();
    }
}

internal sealed partial class AIWindow
{
    /// <summary>The folder of the chat on screen ("" = none); a new chat is filed there with its first question.</summary>
    string _chatFolder = "";
    readonly Dictionary<string, (DateTime Changed, Task<AIDocument?> Text)> _projectTexts = new();

    AIProject? ChatProject => _chatFolder.Length == 0 ? null : AIProjects.Now.Of(_chatFolder);
    string? ProjectInstructions() => ChatProject is { Instructions: { } i } p && i.Trim().Length > 0 ? $"This chat belongs to the user's project “{p.Folder}”. Their instructions for it:\n{i.Trim()}" : null;

    async Task<List<AIDocument>?> WithProjectFiles(List<AIDocument>? earlier, string question, CancellationToken ct)
    {
        if (ChatProject is not { Files.Count: > 0 } p) return earlier; var texts = new List<AIDocument>();
        foreach (var f in p.Files.ToList())
        {
            DateTime at; try { at = File.GetLastWriteTimeUtc(f); if (!File.Exists(f)) { _projectTexts.Remove(f); continue; } } catch (Exception) { continue; }
            if (!_projectTexts.TryGetValue(f, out var known) || known.Changed != at) _projectTexts[f] = known = (at, Task.Run(() => { try { return MacEngine.Read(f); } catch (Exception) { return null; } }));
            if (await known.Text.WaitAsync(ct) is { } d) texts.Add(d);
        }
        var fit = await Task.Run(() => AIProjects.For(question, texts), ct); if (fit.Count == 0) return earlier; return [.. earlier ?? [], .. fit.Where(d => earlier?.Any(e => e.Path == d.Path) != true)];
    }

    /// <summary>A chat was put in a folder (or taken out): the one on screen follows.</summary>
    void ChatFolderIs(string folder) { _chatFolder = folder; RenderChips(); }

    void AddProjectChip()
    {
        if (_chatFolder.Length == 0) return; GlassButton? c = null; var p = ChatProject; var name = _chatFolder.Length > 22 ? _chatFolder[..21] + "…" : _chatFolder;
        c = ChatUi.Chip(P, Glyph.Folder, name + " ▾", p is not null, "Project: " + _chatFolder); c.ToolTip = p is null ? "This chat's folder" : "This chat uses the project's instructions and files"; _optionsRow.Children.Add(c);
        c.Click += () => ShowMenu(new MenuItemSpec[] { new("sf:gearshape", "Instructions and files…", () => _ = EditProject(_chatFolder), Hint: ProjectFacts(p)), new("sf:square.and.pencil", "New chat in this project", () => { var f = _chatFolder; NewChat(); ChatFolderIs(f); }), new(Glyph.Close, "Start outside the project", () => ChatFolderIs(""), Enabled: _turns.Count == 0) }, c, _chatFolder);
    }

    static string ProjectFacts(AIProject? p) => p is null || p.Files.Count == 0 && p.Instructions.Trim().Length == 0 ? "No instructions or files yet" : string.Join(" · ", new[] { p.Instructions.Trim().Length > 0 ? "Instructions" : null, p.Files.Count == 0 ? null : p.Files.Count == 1 ? "1 file" : p.Files.Count + " files" }.OfType<string>());

    /// <summary>Above the chats of a chosen folder: what the project gives them.</summary>
    Control ProjectCard(string folder)
    {
        var s = new StackPanel(); s.Children.Add(Ui.Text(ProjectFacts(AIProjects.Now.Of(folder)), 13, P.SubText, wrap: true)); var b = new GlassButton("sf:gearshape", "Instructions and files…", glyphSize: 13) { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 36, Margin = new Thickness(0, 8, 0, 0) }; b.SetRest(P.Card); b.BorderBrush = P.Line; b.SetForeground(P.Text); b.Click += () => _ = EditProject(folder); s.Children.Add(b);
        return new Border { Child = s, Margin = new Thickness(6, 10, 6, 0), Padding = new Thickness(12, 10), Background = P.Card, BorderBrush = P.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12) };
    }

    void OpenProject(string folder) { _tagFilter = null; NewChat(); _folderFilter = folder; ChatFolderIs(folder); RenderHistory(); if (_narrow) ShowDrawer(false); else if (!Prefs.HistoryOpen) ToggleHistory(); FocusComposer(); }

    internal async Task ShowProjects()
    {
        if (Sheets.IsOpen) return; string? open = null; var store = _engine.Store; Dictionary<string, int> chats; try { chats = await Task.Run(() => store.Conversations(100_000).Where(c => !string.IsNullOrWhiteSpace(c.Folder)).GroupBy(c => c.Folder!, StringComparer.CurrentCultureIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.CurrentCultureIgnoreCase)); } catch (Exception ex) { Toast(ex.Message); return; }
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Projects", "A folder of chats with instructions and files that every chat in it knows.")); var list = new StackPanel { Margin = new Thickness(2, 0, 12, 0) }; s.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(160, ActualHeight - 300), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            void Fill()
            {
                list.Children.Clear(); var names = AIProjects.Now.All.Select(p => p.Folder).Concat(chats.Keys).Concat(_knownFolders).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (names.Count == 0) list.Children.Add(Ui.Text("None yet. Good for anything you come back to: a trip, a course, a job.", 14, Skin.SubText, wrap: true));
                foreach (var n in names)
                {
                    var name = n; int c = chats.GetValueOrDefault(n); var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) }; var gear = SmallButton("sf:gearshape", null, "Instructions and files of " + n); gear.Width = 44; gear.MinHeight = 44; gear.Margin = new Thickness(6, 0, 0, 0); gear.Click += async () => { await EditProject(name); Fill(); }; DockPanel.SetDock(gear, Dock.Right); row.Children.Add(gear);
                    var b = new GlassButton(null) { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 44, Padding = new Thickness(12, 7) }; var g = new DockPanel(); var i = Ui.Icon(Glyph.Folder, 16, Skin.AccentText); i.Width = 28; i.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(i, Dock.Left); g.Children.Add(i); var t = new StackPanel(); t.Children.Add(Ui.Text(n, 14.5, Skin.Text, FontWeights.SemiBold)); t.Children.Add(Ui.Text((c == 1 ? "1 chat" : c + " chats") + " · " + ProjectFacts(AIProjects.Now.Of(n)), 12.5, Skin.SubText)); g.Children.Add(t); b.Child = g;
                    AutomationProperties.SetName(b, "Open project " + n); b.Click += () => { open = name; done(true); }; row.Children.Add(b); list.Children.Add(row);
                }
            }
            Fill(); var close = new GlassButton(null, "Close"); close.Click += () => done(null); var add = new GlassButton(Glyph.Add, "New project…", accent: true);
            add.Click += async () => { if (await Sheets.Prompt("New project", "Name, like “Trip to Japan”", "", "Next") is not { } n || n.Trim().Length == 0) return; n = n.Trim(); if (n.Length > 40) n = n[..40].Trim(); if (AIProjects.Now.Of(n) is null) { AIProjects.Now.All.Add(new AIProject { Folder = n }); AIProjects.Now.Save(); } await EditProject(n); Fill(); };
            s.Children.Add(SheetHost.Buttons(close, add)); return s;
        }, 600);
        RefreshHistory(); if (open is not null) OpenProject(open);
    }

    async Task EditProject(string folder)
    {
        var all = AIProjects.Now; var known = all.Of(folder); var files = known?.Files.ToList() ?? []; string words = known?.Instructions ?? "", name = folder;
        var end = await Sheets.Show<string>(done =>
        {
            var s = new StackPanel(); var body = new StackPanel { Margin = new Thickness(0, 0, 12, 0) }; s.Children.Add(SheetHost.Header(folder, "Used in every chat of this project. The files stay where they are and are read on this Mac.")); s.Children.Add(new ScrollViewer { Content = body, MaxHeight = Math.Max(180, ActualHeight - 290), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            body.Children.Add(SettingsBox("Name", folder, v => name = v)); var ins = SettingsBox("Instructions, like “We're two adults and a child; prices in euros”", words, v => words = v, multiline: true); ins.Margin = new Thickness(0, 10, 0, 0); AutomationProperties.SetName(ins.Box, "Project instructions"); body.Children.Add(ins); var list = new StackPanel { Margin = new Thickness(0, 14, 0, 0) }; body.Children.Add(list);
            void Fill()
            {
                list.Children.Clear(); list.Children.Add(Ui.Text(files.Count == 0 ? "Files: none" : files.Count == 1 ? "1 file" : files.Count + " files", 13, Skin.SubText, FontWeights.SemiBold));
                foreach (var f in files.ToList()) { var path = f; bool there = File.Exists(f); var row = new DockPanel { MinHeight = 40 }; var x = SmallButton(Glyph.Close, null, "Take out " + Path.GetFileName(f)); x.Width = 40; x.MinHeight = 36; x.Click += () => { files.Remove(path); Fill(); }; DockPanel.SetDock(x, Dock.Right); row.Children.Add(x); var i = Ui.Icon(Glyph.Document, 15, there ? Skin.AccentText : WarnBrush); i.Width = 26; i.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(i, Dock.Left); row.Children.Add(i); var t = Ui.Text(Path.GetFileName(f) + (there ? "" : " (isn't there any more)"), 14, there ? Skin.Text : WarnBrush); t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(t); list.Children.Add(row); }
                var add = new GlassButton(Glyph.Add, "Add files…") { HorizontalAlignment = HorizontalAlignment.Left, MinHeight = 36, Margin = new Thickness(0, 8, 0, 0) }; add.Click += async () => { foreach (var f in await Pick.Files(this, "Add files to the project", "Documents", true, [.. DocExts])) { if (files.Count >= AIProjects.MostFiles) { Toast($"Up to {AIProjects.MostFiles} files per project."); break; } if (!files.Contains(f)) files.Add(f); } Fill(); }; list.Children.Add(add);
            }
            Fill(); var del = new GlassButton(Glyph.Delete, "Delete project…", danger: true); del.Click += async () => { if (await Sheets.Confirm($"Delete the project “{folder}”?", "Its chats stay, outside of any project. Its files stay where they are.", "Delete project", danger: true)) done("delete"); };
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(null!); var ok = new GlassButton(null, "Save", accent: true); ok.Click += () => { if (name.Trim().Length == 0) { Toast("Give the project a name."); return; } if (!string.Equals(name.Trim(), folder, StringComparison.CurrentCultureIgnoreCase) && (all.Of(name.Trim()) is not null || _knownFolders.Contains(name.Trim(), StringComparer.CurrentCultureIgnoreCase))) { Toast("There's already a project with that name."); return; } done("save"); };
            s.Children.Add(SheetHost.Buttons(del, no, ok)); return s;
        }, 560);
        if (end is null) return; var store = _engine.Store; string to = end == "delete" ? "" : name.Trim() is { Length: > 40 } l ? l[..40].Trim() : name.Trim();
        try { if (to != folder) await Task.Run(() => { foreach (var c in store.Conversations(1_000_000).Where(c => string.Equals(c.Folder, folder, StringComparison.CurrentCultureIgnoreCase))) store.SetFolder(c.Id, to); }); } catch (Exception ex) { Log.Warn("AI project: " + ex.Message); Toast("The chats couldn't be moved: " + ex.Message); return; }
        all.All.RemoveAll(p => string.Equals(p.Folder, folder, StringComparison.CurrentCultureIgnoreCase)); if (end == "save") all.All.Add(new AIProject { Folder = to, Instructions = words.Trim(), Files = files }); all.Save();
        if (string.Equals(_folderFilter, folder, StringComparison.CurrentCultureIgnoreCase)) _folderFilter = to.Length == 0 ? null : to; if (string.Equals(_chatFolder, folder, StringComparison.CurrentCultureIgnoreCase)) _chatFolder = to; RenderChips(); RefreshHistory(); Toast(end == "delete" ? "Project deleted; its chats are kept" : "Project saved");
    }
}
